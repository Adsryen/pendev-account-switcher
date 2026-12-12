using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PenAccounts;

internal sealed record DeviceAuthorization(string DeviceCode, string UserCode, Uri VerificationUri, int ExpiresIn, int Interval);
internal sealed record PenSession(string Email, string SessionToken);

internal sealed class PenDeviceAuth
{
    internal const string DefaultBase = "https://www.pen.dev";
    private readonly HttpClient http;
    private readonly string apiBase;
    internal string DeviceId { get; }

    internal PenDeviceAuth(HttpClient http, string apiBase = DefaultBase, string? deviceId = null)
    {
        this.http = http;
        this.apiBase = apiBase.TrimEnd('/');
        DeviceId = deviceId ?? ComputeDeviceId();
    }

    internal async Task<DeviceAuthorization> StartAsync(CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync(apiBase + "/api/auth/device-auth/device-code",
            new { deviceId = DeviceId, clientType = "desktop", clientHost = "win32" }, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"Pen 设备登录启动失败（HTTP {(int)response.StatusCode}）。");
        return ParseDeviceAuthorization(body, apiBase);
    }

    internal async Task<PenSession> PollTokenAsync(DeviceAuthorization authorization, Action<string>? progress, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(30, authorization.ExpiresIn));
        var started = DateTimeOffset.UtcNow;
        int interval = Math.Max(1, authorization.Interval);
        int attempt = 0;
        while (DateTimeOffset.UtcNow < deadline)
        {
            attempt++;
            using var response = await http.PostAsJsonAsync(apiBase + "/api/auth/device-auth/device-code/token",
                new { deviceCode = authorization.DeviceCode, deviceId = DeviceId, clientType = "desktop" }, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return ParseSession(body);
            if (response.StatusCode == HttpStatusCode.BadRequest && IsPending(body, out bool slowDown))
            {
                if (slowDown) interval = Math.Min(15, interval + 2);
                int elapsed = Math.Max(1, (int)(DateTimeOffset.UtcNow - started).TotalSeconds);
                progress?.Invoke(slowDown
                    ? $"Pen 要求降低设备确认频率，{interval} 秒后重试（已等待 {elapsed} 秒）"
                    : $"设备授权尚未生效，正在进行第 {attempt} 次确认（已等待 {elapsed} 秒）");
                await Task.Delay(TimeSpan.FromSeconds(interval), cancellationToken).ConfigureAwait(false);
                continue;
            }
            if (response.StatusCode == HttpStatusCode.BadRequest && ErrorCode(body) == "expired_token")
                throw new TimeoutException("Pen 设备登录码已过期，请重新开始注册。");
            throw new HttpRequestException($"Pen 设备登录确认失败（HTTP {(int)response.StatusCode}）：{ErrorMessage(body)}");
        }
        throw new TimeoutException("Pen 设备登录已过期。");
    }

    internal static DeviceAuthorization ParseDeviceAuthorization(string json, string apiBase = DefaultBase)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string deviceCode = Required(root, "deviceCode");
        string userCode = Required(root, "userCode");
        string path = root.TryGetProperty("verificationUriComplete", out var complete) && complete.ValueKind == JsonValueKind.String
            ? complete.GetString()! : Required(root, "verificationUri");
        if (!Uri.TryCreate(path, UriKind.Absolute, out var uri)) uri = new Uri(new Uri(apiBase.TrimEnd('/') + "/"), path.TrimStart('/'));
        int expires = root.TryGetProperty("expiresIn", out var expiry) && expiry.TryGetInt32(out int e) ? e : 900;
        int interval = root.TryGetProperty("interval", out var delay) && delay.TryGetInt32(out int i) ? i : 5;
        return new(deviceCode, userCode, uri, expires, interval);
    }

    internal static PenSession ParseSession(string json)
    {
        using var doc = JsonDocument.Parse(json);
        string email = Required(doc.RootElement, "email").Trim();
        string token = Required(doc.RootElement, "sessionToken").Trim();
        if (!email.Contains('@') || email.Length > 320 || token.Length < 8) throw new InvalidDataException("Pen 返回的会话信息不完整。");
        return new(email, token);
    }

    internal static string ComputeDeviceId(string? machineName = null)
    {
        byte[] input = Encoding.UTF8.GetBytes((machineName ?? Environment.MachineName) + "win32" + "x64");
        return Convert.ToHexString(MD5.HashData(input)).ToLowerInvariant();
    }

    private static bool IsPending(string json, out bool slowDown)
    {
        slowDown = false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            string? error = doc.RootElement.TryGetProperty("error", out var item) ? item.GetString() : null;
            slowDown = error == "slow_down";
            return error is "authorization_pending" or "slow_down";
        }
        catch (JsonException) { return false; }
    }

    private static string? ErrorCode(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String ? error.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static string ErrorMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String) return message.GetString()!;
            if (doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String) return error.GetString()!;
        }
        catch (JsonException) { }
        return json.Length <= 240 ? json : json[..240];
    }

    private static string Required(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()! : throw new InvalidDataException("Pen 设备登录响应缺少 " + name + "。");
}
