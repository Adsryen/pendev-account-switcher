using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PenAccounts;

/// <summary>
/// WebDAV 同步配置的磁盘读写。密码与同步口令只以 DPAPI 密文落盘；版本号单一，
/// 读到不认识的版本一律当未配置处理，宁可让用户重填也不去猜旧结构。
/// </summary>
internal static class SyncSettings
{
    private const int CurrentVersion = 1;

    private sealed record StoredConfig(int Version, bool Enabled, string? ServerUrl, string? UserName, string? ProtectedPassword,
        string RemoteDirectory, string? ProtectedPassphrase, int Direction, int Policy, bool AutoSync, int IntervalMinutes,
        DateTimeOffset? LastSyncUtc);

    // 和 MCP 代理、模型网关各用一份 entropy：一份配置被解开也不能顺手解开别的配置。
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PenAccountSwitcher.webdav-sync.v1");

    /// <summary>与 GatewaySettings 同目录，卸载时删一个文件夹就干净了。</summary>
    internal static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PenAccountSwitcher", "webdav-sync.json");

    internal static SyncConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return SyncConfig.Default;
            var stored = JsonSerializer.Deserialize<StoredConfig>(File.ReadAllBytes(path));
            if (stored is null || stored.Version != CurrentVersion) return SyncConfig.Default;
            return Normalize(new SyncConfig(
                // 启用开关单独存：用户关掉同步但保留地址和账号是常见状态，不能靠地址猜测意图。
                stored.Enabled,
                stored.ServerUrl,
                stored.UserName,
                Unprotect(stored.ProtectedPassword),
                stored.RemoteDirectory,
                Unprotect(stored.ProtectedPassphrase),
                (SyncDirection)stored.Direction,
                (SyncConflictPolicy)stored.Policy,
                stored.AutoSync,
                stored.IntervalMinutes,
                stored.LastSyncUtc));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException or CryptographicException)
        {
            return SyncConfig.Default;
        }
    }

    internal static void Save(SyncConfig config, string? path = null)
    {
        path ??= DefaultPath;
        config = Normalize(config);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // 先写临时文件再原子替换，断电最坏只丢掉这次改动，不会留下半个配置。
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var stored = new StoredConfig(CurrentVersion, config.Enabled, config.ServerUrl, config.UserName, Protect(config.Password),
                config.RemoteDirectory, Protect(config.Passphrase), (int)config.Direction, (int)config.Policy,
                config.AutoSync, config.IntervalMinutes, config.LastSyncUtc);
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(stored, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    /// <summary>既能清洗界面上手填的值，也能兜住磁盘上被改坏的 JSON。</summary>
    internal static SyncConfig Normalize(SyncConfig value)
    {
        SyncDirection direction = Enum.IsDefined(value.Direction) ? value.Direction : SyncDirection.TwoWay;
        SyncConflictPolicy policy = Enum.IsDefined(value.Policy) ? value.Policy : SyncConflictPolicy.KeepBoth;
        // 间隔只在 5..1440 分钟内可信，越界按默认 15 分钟走，不做静默截断以免用户以为生效了。
        int interval = value.IntervalMinutes is >= 5 and <= 1440 ? value.IntervalMinutes : 15;
        string? userName = string.IsNullOrWhiteSpace(value.UserName) ? null : value.UserName.Trim();
        // 空字符串和 null 对 WebDAV 是一回事，统一成 null，省得下游到处判断。
        string? password = string.IsNullOrEmpty(value.Password) ? null : value.Password;
        string? passphrase = string.IsNullOrEmpty(value.Passphrase) ? null : value.Passphrase;
        return new SyncConfig(value.Enabled, NormalizeServerUrl(value.ServerUrl), userName, password,
            NormalizeRemoteDirectory(value.RemoteDirectory), passphrase, direction, policy, value.AutoSync, interval,
            value.LastSyncUtc);
    }

    private static string? NormalizeServerUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string text = value.Trim().TrimEnd('/');
        if (text.Length == 0) return null;
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        // 返回用户输入本体而不是 AbsoluteUri：后者会给根地址补尾部 '/'，Root 拼接时又要再去一次。
        return text;
    }

    private static string NormalizeRemoteDirectory(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return SyncFormat.DefaultDirectory;
        var segments = new List<string>();
        foreach (string raw in value.Split('/'))
        {
            string segment = raw.Trim();
            if (segment.Length == 0) continue;
            // 目录名不参与路径解析：出现相对段或非法字符就整体退回默认目录，绝不拼出越界路径。
            if (segment is "." or "..") return SyncFormat.DefaultDirectory;
            if (HasIllegalCharacter(segment)) return SyncFormat.DefaultDirectory;
            segments.Add(segment);
        }
        return segments.Count == 0 ? SyncFormat.DefaultDirectory : string.Join('/', segments);
    }

    private static bool HasIllegalCharacter(string segment)
    {
        foreach (char c in segment)
            if (c < ' ' || c is '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' or '\u007f') return true;
        return false;
    }

    // 密码可能含非 ASCII 字符，所以用 UTF8；MCP 令牌那种纯 A-Z0-9 才用 ASCII。
    private static string? Protect(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        byte[] clear = Encoding.UTF8.GetBytes(value);
        try { return Convert.ToBase64String(ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    private static string? Unprotect(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        try
        {
            byte[] clear = ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(clear); }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }
        // 换了 Windows 账户或密文被改坏时只丢这一个字段，其它配置照常可用。
        catch (Exception e) when (e is FormatException or CryptographicException) { return null; }
    }
}
