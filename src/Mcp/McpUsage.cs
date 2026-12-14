using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace PenAccounts;

internal enum McpUsageState { Loading, Available, Unlimited, Unavailable, Failed }

internal sealed record McpUsageDisplay(McpUsageState State, int Used = 0, int? Limit = null, string? Detail = null,
    DateTimeOffset? ResetAt = null)
{
    internal static readonly McpUsageDisplay Loading = new(McpUsageState.Loading);
    internal static readonly McpUsageDisplay Unavailable = new(McpUsageState.Unavailable);
    internal static McpUsageDisplay Failed(string? detail = null) => new(McpUsageState.Failed, Detail: detail);
}

internal sealed class McpUsageClient : IDisposable
{
    internal const string DefaultApiBase = "https://api.pencil.dev";
    private readonly HttpClient http;
    private readonly bool ownsHttp;
    private readonly Uri apiBase;

    internal McpUsageClient(HttpClient? http = null, string apiBase = DefaultApiBase)
    {
        this.http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        ownsHttp = http == null;
        this.apiBase = new Uri(apiBase.TrimEnd('/') + "/", UriKind.Absolute);
    }

    internal async Task<McpUsageDisplay> LoadAsync(string token, CancellationToken cancellationToken)
    {
        string? organizationId = await LoadPersonalOrganizationAsync(token, cancellationToken).ConfigureAwait(false);
        string body = JsonSerializer.Serialize(new
        {
            organizationId,
            featureKey = "mcp_usage_days",
            timeZone = LocalTimeZone()
        });
        using var response = await SendAsync(() =>
        {
            var request = CreateRequest(HttpMethod.Post, "public/usage-status", token);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            return request;
        }, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return McpUsageDisplay.Unavailable;
        if (!response.IsSuccessStatusCode) return McpUsageDisplay.Failed("HTTP " + (int)response.StatusCode);
        McpUsageDisplay display = Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        DateTimeOffset? resetAt = await LoadResetAsync(token, organizationId, cancellationToken).ConfigureAwait(false);
        return resetAt == null ? display : display with { ResetAt = resetAt };
    }

    /// <summary>
    /// 额度重置时间是 /usage/summary 独有的字段，usage-status 里没有。
    /// 这里只做补充：拿不到就把重置时间留空，不影响额度本身的显示。
    /// </summary>
    private async Task<DateTimeOffset?> LoadResetAsync(string token, string? organizationId, CancellationToken cancellationToken)
    {
        string path = organizationId == null
            ? "usage/summary"
            : "usage/summary?organizationId=" + Uri.EscapeDataString(organizationId);
        try
        {
            using var response = await SendAsync(() => CreateRequest(HttpMethod.Get, path, token), cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            return ParseResetAt(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (HttpRequestException) { return null; }
        catch (JsonException) { return null; }
    }

    private async Task<string?> LoadPersonalOrganizationAsync(string token, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(() => CreateRequest(HttpMethod.Get, "user/workspaces", token), cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        if (!response.IsSuccessStatusCode) return null;
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        if (!json.RootElement.TryGetProperty("organizations", out var organizations) || organizations.ValueKind != JsonValueKind.Array) return null;
        string? first = null;
        foreach (var organization in organizations.EnumerateArray())
        {
            if (!organization.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) continue;
            first ??= id.GetString();
            if (organization.TryGetProperty("isPersonal", out var personal) && personal.ValueKind == JsonValueKind.True) return id.GetString();
        }
        return first;
    }

    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> createRequest, CancellationToken cancellationToken)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var request = createRequest();
            try
            {
                var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (attempt < 2 && IsTransient(response.StatusCode))
                {
                    response.Dispose();
                    await Task.Delay(RetryDelay(attempt), cancellationToken).ConfigureAwait(false);
                    continue;
                }
                return response;
            }
            catch (HttpRequestException error) when (attempt < 2 && IsTransient(error))
            {
                await Task.Delay(RetryDelay(attempt), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal static bool IsTransient(HttpRequestException error) => error.HttpRequestError is
        HttpRequestError.SecureConnectionError or HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError;

    private static bool IsTransient(HttpStatusCode status) => status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or
        HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    private static TimeSpan RetryDelay(int attempt) => TimeSpan.FromMilliseconds(250 * (attempt + 1));

    private HttpRequestMessage CreateRequest(HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, new Uri(apiBase, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    internal static McpUsageDisplay Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        int? limit = Integer(root, "limit"), used = Integer(root, "used"), remaining = Integer(root, "remaining");
        if (used == null && limit != null && remaining != null) used = Math.Max(0, limit.Value - remaining.Value);
        used ??= 0;
        bool metered = !root.TryGetProperty("isMetered", out var meteredValue) || meteredValue.ValueKind != JsonValueKind.False;
        return !metered || limit == null
            ? new(McpUsageState.Unlimited, Math.Max(0, used.Value))
            : new(McpUsageState.Available, Math.Max(0, used.Value), Math.Max(0, limit.Value));
    }

    private static int? Integer(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : null;

    /// <summary>
    /// /usage/summary 的 resetsAt：本期额度失效、下一期额度生效的那一刻（UTC ISO 串）。
    /// 服务端给的是 null 时按「没有重置时间」处理。
    /// </summary>
    internal static DateTimeOffset? ParseResetAt(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("resetsAt", out var value) || value.ValueKind != JsonValueKind.String) return null;
        return DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed) ? parsed : null;
    }

    private static string LocalTimeZone()
    {
        string id = TimeZoneInfo.Local.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out string? iana) ? iana : id;
    }

    public void Dispose() { if (ownsHttp) http.Dispose(); }
}
