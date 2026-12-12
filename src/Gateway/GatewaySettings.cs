using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PenAccounts;

/// <summary>本机模拟网关的配置：上游模型 API、监听端口与对外的网关令牌。</summary>
internal sealed record GatewayConfig(int Port, bool AutoStart, string? BaseUrl, string Api, string? Model, string? Key, string? Token)
{
    internal static GatewayConfig Default => new(18777, false, null, "openai-responses", null, null, null);
}

internal static class GatewaySettings
{
    internal static readonly string[] Apis = ["openai-responses", "openai-completions", "anthropic-messages"];

    private sealed record StoredConfig(int Version, int Port, bool AutoStart, string? BaseUrl, string Api, string? Model,
        string? ProtectedKey, string? ProtectedToken);

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PenAccountSwitcher.model-gateway.v1");

    internal static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PenAccountSwitcher", "model-gateway.json");

    internal static GatewayConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return Normalize(GatewayConfig.Default);
            var stored = JsonSerializer.Deserialize<StoredConfig>(File.ReadAllBytes(path));
            if (stored is null || stored.Version != 1) return Normalize(GatewayConfig.Default);
            return Normalize(new(stored.Port, stored.AutoStart, stored.BaseUrl, stored.Api, stored.Model,
                Unprotect(stored.ProtectedKey), Unprotect(stored.ProtectedToken)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return Normalize(GatewayConfig.Default);
        }
    }

    internal static void Save(GatewayConfig config, string? path = null)
    {
        path ??= DefaultPath;
        config = Normalize(config);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var stored = new StoredConfig(1, config.Port, config.AutoStart, config.BaseUrl, config.Api, config.Model,
                Protect(config.Key), Protect(config.Token));
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(stored, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    internal static GatewayConfig Normalize(GatewayConfig value)
    {
        int port = value.Port is >= 1024 and <= 65535 ? value.Port : 18777;
        string api = Apis.Contains(value.Api) ? value.Api : Apis[0];
        string? baseUrl = string.IsNullOrWhiteSpace(value.BaseUrl) ? null : value.BaseUrl.Trim().TrimEnd('/');
        if (baseUrl != null && (!Uri.TryCreate(baseUrl, UriKind.Absolute, out _) || !baseUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)))
            baseUrl = null;
        string? model = string.IsNullOrWhiteSpace(value.Model) ? null : value.Model.Trim();
        string? token = string.IsNullOrWhiteSpace(value.Token) ? null : value.Token.Trim().ToUpperInvariant();
        return new(port, value.AutoStart, baseUrl, api, model, value.Key, token);
    }

    internal static string NewToken() =>
        "PDG-" + Guid.NewGuid().ToString("N").ToUpperInvariant() + Guid.NewGuid().ToString("N").ToUpperInvariant()[..8];

    internal static string GatewayBaseUrl(int port) => $"http://127.0.0.1:{port}/v1";

    private static string? Protect(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        byte[] clear = Encoding.UTF8.GetBytes(value);
        try { return Convert.ToBase64String(ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    private static string? Unprotect(string? value)
    {
        if (value is null) return null;
        try
        {
            byte[] clear = ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(clear); }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { return null; }
    }
}
