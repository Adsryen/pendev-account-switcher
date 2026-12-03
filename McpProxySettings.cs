using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PenAccounts;

internal sealed record McpProxyConfig(string ListenAddress, int Port, string? ClientAddress, bool AutoStart, string? Token = null)
{
    internal static McpProxyConfig Default => new("127.0.0.1", 17834, null, false, null);
}

internal static class McpProxySettings
{
    private sealed record StoredConfig(int Version, string ListenAddress, int Port, string? ClientAddress, bool AutoStart, string? ProtectedToken);
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PenAccountSwitcher.mcp-proxy-token.v1");
    internal static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PenAccountSwitcher", "mcp-proxy.json");

    internal static McpProxyConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return McpProxyConfig.Default;
            byte[] json = File.ReadAllBytes(path);
            using var document = JsonDocument.Parse(json);
            McpProxyConfig? value;
            if (document.RootElement.TryGetProperty("Version", out _))
            {
                var stored = JsonSerializer.Deserialize<StoredConfig>(json);
                if (stored is null || stored.Version != 1) return McpProxyConfig.Default;
                value = new(stored.ListenAddress, stored.Port, stored.ClientAddress, stored.AutoStart, Unprotect(stored.ProtectedToken));
            }
            else value = JsonSerializer.Deserialize<McpProxyConfig>(json);
            return Normalize(value ?? McpProxyConfig.Default);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return McpProxyConfig.Default;
        }
    }

    internal static void Save(McpProxyConfig config, string? path = null)
    {
        path ??= DefaultPath;
        config = Normalize(config);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var stored = new StoredConfig(1, config.ListenAddress, config.Port, config.ClientAddress, config.AutoStart, Protect(config.Token));
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(stored, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    internal static McpProxyConfig Normalize(McpProxyConfig value)
    {
        string listen = value.ListenAddress == "0.0.0.0" ? "0.0.0.0" : "127.0.0.1";
        int port = value.Port is >= 1024 and <= 65535 ? value.Port : 17834;
        string? client = string.IsNullOrWhiteSpace(value.ClientAddress) ? null : value.ClientAddress.Trim();
        if (listen == "127.0.0.1") client = null;
        else if (client != null)
        {
            try { client = McpPage.ClientEndpoint(client).AbsoluteUri; }
            catch (ArgumentException) { client = null; }
        }
        string? token = McpBridge.IsValidToken(value.Token) ? value.Token!.ToUpperInvariant() : null;
        return new(listen, port, client, value.AutoStart, token);
    }

    private static string? Protect(string? value)
    {
        if (value is null) return null;
        byte[] clear = Encoding.ASCII.GetBytes(value);
        try { return Convert.ToBase64String(ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    private static string? Unprotect(string? value)
    {
        if (value is null) return null;
        try
        {
            byte[] clear = ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser);
            try { return Encoding.ASCII.GetString(clear); }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { return null; }
    }
}
