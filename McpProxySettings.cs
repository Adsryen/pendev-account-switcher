using System.Text.Json;

namespace PenAccounts;

internal sealed record McpProxyConfig(string ListenAddress, int Port, string? ClientAddress, bool AutoStart)
{
    internal static McpProxyConfig Default => new("127.0.0.1", 17834, null, false);
}

internal static class McpProxySettings
{
    internal static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PenAccountSwitcher", "mcp-proxy.json");

    internal static McpProxyConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return McpProxyConfig.Default;
            var value = JsonSerializer.Deserialize<McpProxyConfig>(File.ReadAllBytes(path));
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
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(config, new JsonSerializerOptions { WriteIndented = true }));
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
        return new(listen, port, client, value.AutoStart);
    }
}
