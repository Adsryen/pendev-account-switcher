using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PenAccounts;

internal sealed record RegistrationConfig(string ApiBase, string? Domain, string? AdminKey, string? SitePassword,
    bool RandomDomain = false, bool Headless = true, int AccountCount = 1)
{
    internal static RegistrationConfig Empty => new("", null, null, null, false, true, 1);
}

internal static class RegistrationSettings
{
    private sealed record StoredConfig(int Version, string ApiBase, string? Domain, string? AdminKey, string? SitePassword,
        bool RandomDomain = false, bool Headless = false, int AccountCount = 1);
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PenAccountSwitcher.registration.v1");
    internal static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PenAccountSwitcher", "registration.json");

    internal static RegistrationConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return RegistrationConfig.Empty;
        var stored = JsonSerializer.Deserialize<StoredConfig>(File.ReadAllBytes(path));
        if (stored is null || stored.Version is < 1 or > 4) throw new InvalidDataException("临时邮箱配置版本无效。");
        return new RegistrationConfig(stored.ApiBase, stored.Domain, Unprotect(stored.AdminKey), Unprotect(stored.SitePassword), stored.RandomDomain,
            stored.Version < 3 || stored.Headless, stored.Version < 4 ? 1 : stored.AccountCount);
    }

    internal static void Save(RegistrationConfig config, string? path = null)
    {
        path ??= DefaultPath;
        var normalized = Normalize(config);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var stored = new StoredConfig(4, normalized.ApiBase, normalized.Domain, Protect(normalized.AdminKey), Protect(normalized.SitePassword),
            normalized.RandomDomain, normalized.Headless, normalized.AccountCount);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(stored, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    internal static RegistrationConfig Normalize(RegistrationConfig config)
    {
        string raw = config.ApiBase.Trim();
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(uri.Host))
            throw new ArgumentException("请输入完整的临时邮箱 API 地址。");
        var origin = new UriBuilder(uri.Scheme, uri.Host, uri.IsDefaultPort ? -1 : uri.Port).Uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        string? domain = Clean(config.Domain);
        if (domain != null)
        {
            domain = domain.TrimStart('@').Trim('.');
            if (domain.Length is < 3 or > 253 || domain.Any(char.IsWhiteSpace) || !domain.Contains('.'))
                throw new ArgumentException("邮箱域名格式无效。");
        }
        return new(origin, domain, Clean(config.AdminKey), Clean(config.SitePassword), config.RandomDomain, config.Headless,
            Math.Clamp(config.AccountCount, 1, 50));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Protect(string? value)
    {
        if (value is null) return null;
        byte[] clear = Encoding.UTF8.GetBytes(value);
        try { return Convert.ToBase64String(ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    private static string? Unprotect(string? value)
    {
        if (value is null) return null;
        byte[] clear = ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(clear); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
}
