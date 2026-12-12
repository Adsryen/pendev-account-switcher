namespace PenAccounts;

/// <summary>账号库同步的数据契约：配置、远端格式常量、传输层接口与结果报告。
/// 传输层（WebDavClient/SyncSettings）、同步引擎（SyncEngine）与界面（SyncPage）都以本文件为准。</summary>
internal enum SyncDirection
{
    /// <summary>双向合并，两边都改过的槽位按冲突策略处理。</summary>
    TwoWay,
    /// <summary>本机为准，只把本地改动推上去。</summary>
    UploadOnly,
    /// <summary>远端为准，只把远端改动拉下来。</summary>
    DownloadOnly
}

/// <summary>同一槽位在两边都改过时的处理方式。</summary>
internal enum SyncConflictPolicy
{
    /// <summary>两边都保留，远端那份另存为后缀「（冲突副本）」的槽位。</summary>
    KeepBoth,
    /// <summary>保留本机版本，覆盖远端。</summary>
    LocalWins,
    /// <summary>保留远端版本，覆盖本机。</summary>
    RemoteWins
}

/// <summary>WebDAV 同步配置。密码与同步口令在磁盘上由 DPAPI 加密，内存中为明文。</summary>
internal sealed record SyncConfig(
    bool Enabled,
    string? ServerUrl,
    string? UserName,
    string? Password,
    string RemoteDirectory,
    string? Passphrase,
    SyncDirection Direction,
    SyncConflictPolicy Policy,
    bool AutoSync,
    int IntervalMinutes,
    DateTimeOffset? LastSyncUtc = null)
{
    internal static SyncConfig Default => new(false, null, null, null, SyncFormat.DefaultDirectory, null,
        SyncDirection.TwoWay, SyncConflictPolicy.KeepBoth, false, 15);

    /// <summary>至少要填服务器地址才算配置过。</summary>
    internal bool IsConfigured => !string.IsNullOrWhiteSpace(ServerUrl);

    /// <summary>配了口令就不能为空。</summary>
    internal bool HasPassphrase => !string.IsNullOrEmpty(Passphrase);
}

/// <summary>远端布局与文件格式的约定常量，传输层与引擎共用，不要在别处重复字面量。</summary>
internal static class SyncFormat
{
    /// <summary>远端容器格式版本；读到更高版本直接报错，不猜结构。</summary>
    internal const int Version = 1;

    /// <summary>远端唯一的容器文件名，整库打包成一个文件。</summary>
    internal const string RemoteFileName = "vault.pendev";

    /// <summary>服务器根下的默认目录名。</summary>
    internal const string DefaultDirectory = "pendev-account-switcher";

    /// <summary>容器内层格式标识。</summary>
    internal const string FormatName = "pendev-vault";

    /// <summary>不带口令时的明文封装标识。</summary>
    internal const string CipherNone = "none";

    /// <summary>带口令时的加密标识。</summary>
    internal const string CipherAesGcm = "aes-gcm";
}

/// <summary>同步过程中的可读失败：网络、鉴权、格式、冲突都以它抛出，界面直接显示 Message。</summary>
internal sealed class SyncException : Exception
{
    internal SyncException(string message) : base(message) { }
    internal SyncException(string message, Exception? inner) : base(message, inner) { }
}

/// <summary>一次同步的结果，界面用来写状态行与日志。</summary>
internal sealed record SyncReport(int Uploaded, int Downloaded, int Conflicts, int Skipped, string Summary, DateTimeOffset CompletedUtc)
{
    internal static SyncReport Empty(string summary) => new(0, 0, 0, 0, summary, DateTimeOffset.Now);
}

/// <summary>
/// WebDAV 原语。只负责地址拼接、鉴权、超时与状态码判定，不参与合并策略与格式解析。
/// 所有 remotePath 都是相对于配置里服务器地址 + 远端目录的路径片段，例如 "vault.pendev"。
/// </summary>
internal interface ISyncTransport : IDisposable
{
    /// <summary>探测服务器可达与鉴权是否通过；失败抛 SyncException，消息要能直接给用户看。</summary>
    Task ProbeAsync(CancellationToken token);

    /// <summary>判断远端文件或目录是否存在。</summary>
    Task<bool> ExistsAsync(string remotePath, CancellationToken token);

    /// <summary>逐级创建目录，已存在视为成功。</summary>
    Task EnsureDirectoryAsync(string remotePath, CancellationToken token);

    /// <summary>下载文件；不存在返回 null。</summary>
    Task<byte[]?> DownloadAsync(string remotePath, CancellationToken token);

    /// <summary>上传文件，覆盖同名文件。</summary>
    Task UploadAsync(string remotePath, byte[] content, CancellationToken token);

    /// <summary>删除文件；不存在视为成功。</summary>
    Task DeleteAsync(string remotePath, CancellationToken token);
}