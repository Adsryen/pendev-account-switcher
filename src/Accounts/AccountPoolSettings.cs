using System.Text.Json;

namespace PenAccounts;

internal sealed record AccountPoolConfig(bool AutoSwitchWhenExhausted = false);

internal static class AccountPoolSettings
{
    private sealed record StoredConfig(int Version, bool AutoSwitchWhenExhausted);
    internal static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PenAccountSwitcher", "account-pool.json");

    internal static AccountPoolConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new();
        try
        {
            var stored = JsonSerializer.Deserialize<StoredConfig>(File.ReadAllBytes(path));
            return stored is { Version: 1 } ? new(stored.AutoSwitchWhenExhausted) : new();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    internal static void Save(AccountPoolConfig config, string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(new StoredConfig(1, config.AutoSwitchWhenExhausted),
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
