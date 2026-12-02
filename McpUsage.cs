using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace PenAccounts;

internal enum McpUsageState { Loading, Available, Unlimited, Unavailable, Failed }

internal sealed record McpUsageDisplay(McpUsageState State, int Used = 0, int? Limit = null, string? Detail = null)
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
        string? organizationId = await LoadPersonalOrganizationAsync(token, cancellationToken);
        using var request = CreateRequest(HttpMethod.Post, "public/usage-status", token);
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            organizationId,
            featureKey = "mcp_usage_days",
            timeZone = LocalTimeZone()
        }), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return McpUsageDisplay.Unavailable;
        if (!response.IsSuccessStatusCode) return McpUsageDisplay.Failed("HTTP " + (int)response.StatusCode);
        return Parse(await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private async Task<string?> LoadPersonalOrganizationAsync(string token, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, "user/workspaces", token);
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        if (!response.IsSuccessStatusCode) return null;
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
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

    private static string LocalTimeZone()
    {
        string id = TimeZoneInfo.Local.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out string? iana) ? iana : id;
    }

    public void Dispose() { if (ownsHttp) http.Dispose(); }
}
