using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PenAccounts;

/// <summary>
/// 账号库 WebDAV 同步引擎：把本机账号库（profiles.json + 各槽位会话文件）打包成远端唯一的容器文件，
/// 按槽位粒度双向合并，再把结果写回本机与远端。
/// 只按 ISyncTransport 与 ProfileStore 的既有成员编程，不碰 WebDAV 细节，也不改 ProfileStore 的写入路径，
/// 这样传输层（WebDavClient/SyncSettings）可以并行实现而不与引擎互相牵制。
/// </summary>
internal sealed class SyncEngine
{
    // 外层信封的字段名。读写共用同一组常量，避免两侧字面量不一致导致旧数据读不回来。
    private const string FieldFormat = "format";
    private const string FieldVersion = "version";
    private const string FieldCipher = "cipher";
    private const string FieldKdf = "kdf";
    private const string FieldIterations = "iterations";
    private const string FieldSalt = "salt";
    private const string FieldNonce = "nonce";
    private const string FieldPayload = "payload";

    // AES-GCM 固定参数：口令派生 32 字节密钥，16 字节 tag，12 字节 nonce（GCM 推荐长度）。
    private const int KeyBytes = 32;
    private const int SaltBytes = 16;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int DefaultIterations = 100000;
    // 上下界是为了不把远端给来的迭代次数直接交给 PBKDF2：太小没强度，太大等于自伤（一次同步要算几分钟）。
    private const int MaxIterations = 5000000;
    // 单个会话文件不该这么大；超过就说明账号库被塞了别的东西，宁可报错也不要一次吃掉内存。
    private const long MaxFileBytes = 64L * 1024 * 1024;
    private const string KdfName = "pbkdf2-sha256";

    // 内层 bundle 与 Catalog 共用同一份序列化参数；与 ProfileStore 默认输出一致（紧凑、不缩进）。
    private static readonly JsonSerializerOptions BundleJson = new() { WriteIndented = false };

    private readonly ProfileStore store;
    private readonly Action<string> log;
    private int busy; // 0 = 空闲，1 = 同步中。用 Interlocked 守，后台线程重复触发只会进来一次。

    internal SyncEngine(ProfileStore store, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(log);
        this.store = store;
        this.log = log;
    }

    /// <summary>同步进行中为 true，界面据此禁用按钮。</summary>
    internal bool Running => Volatile.Read(ref busy) != 0;

    /// <summary>只在同步成功结束时触发一次；失败与取消不触发。</summary>
    internal event Action<SyncReport>? Completed;

    private string Vault => store.VaultPath;

    /// <summary>只探测连接与鉴权，并顺带报告远端有没有同步数据；不写任何本地文件。</summary>
    internal async Task TestAsync(SyncConfig config, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!config.IsConfigured) throw new SyncException("请先填写同步服务器地址。");
        SyncConfig normalized = SyncSettings.Normalize(config);
        // Normalize 会把非法地址清成 null；到这里再确认一次，避免把 null 地址带进传输层。
        if (!normalized.IsConfigured) throw new SyncException("服务器地址无效，请填写以 http:// 或 https:// 开头的地址。");
        Log("正在测试同步连接：" + Address(normalized));
        try
        {
            // 测试也走建目录：能建出目录等于顺带证明了账号有写权限。
            await EnsureRemoteDirectoryAsync(normalized, true, token).ConfigureAwait(false);
            using ISyncTransport transport = CreateTransport(normalized);
            await transport.ProbeAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            bool exists = await transport.ExistsAsync(SyncFormat.RemoteFileName, token).ConfigureAwait(false);
            Log(exists ? "连接成功，远端已有同步数据。" : "连接成功，远端还没有同步数据。");
        }
        catch (Exception ex) when (ex is not SyncException and not OperationCanceledException)
        {
            throw Failure(ex, "连接同步服务器失败");
        }
    }

    /// <summary>执行一次完整同步。同一时刻只允许一个实例，重复调用直接抛「同步正在进行中。」。</summary>
    internal async Task<SyncReport> SyncAsync(SyncConfig config, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!config.IsConfigured) throw new SyncException("请先填写同步服务器地址。");
        // 先占位再干活：占不到说明已有一次同步在跑，直接拒绝，避免两个任务同时写 profiles.json。
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) throw new SyncException("同步正在进行中。");
        try
        {
            SyncReport report = await RunAsync(config, token).ConfigureAwait(false);
            Log("同步完成：" + report.Summary);
            // 只有成功才通知界面；界面自己负责切回 UI 线程。
            Completed?.Invoke(report);
            return report;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // 用户取消按约定原样抛出，不包成 SyncException。
            Log("同步已取消。");
            throw;
        }
        catch (Exception ex)
        {
            SyncException failure = Failure(ex, "同步失败");
            Log("同步失败：" + failure.Message);
            throw failure;
        }
        finally
        {
            // 无论成功、失败还是取消，都必须复位，否则界面会永久显示「同步中」。
            Interlocked.Exchange(ref busy, 0);
        }
    }

    private async Task<SyncReport> RunAsync(SyncConfig config, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // 远端目录以 Normalize 的结果为准（用户清空过就回落默认目录），后面所有拼路径的地方都用它。
        SyncConfig normalized = SyncSettings.Normalize(config);
        if (!normalized.IsConfigured) throw new SyncException("服务器地址无效，请填写以 http:// 或 https:// 开头的地址。");
        Log($"开始同步：方向 {DirectionText(normalized.Direction)}，冲突策略 {PolicyText(normalized.Policy)}，远端 {Address(normalized)}");

        // 先把远端目录建出来：正式 client 的 Root 已含该目录，EnsureDirectoryAsync("") 是 no-op，
        // 不先建的话首次上传会拿到 409「远端目录不存在」。
        await EnsureRemoteDirectoryAsync(normalized, normalized.Direction != SyncDirection.DownloadOnly, token)
            .ConfigureAwait(false);
        using ISyncTransport transport = CreateTransport(normalized);
        // 再探测：地址填错、口令错、证书错都在这一步暴露，不必等读完整个账号库。
        await transport.ProbeAsync(token).ConfigureAwait(false);
        Log("连接正常，开始比对数据。");

        Catalog local;
        try
        {
            local = store.Read();
        }
        catch (Exception ex) when (ex is not SyncException and not OperationCanceledException)
        {
            throw new SyncException("读取本机账号库失败：" + ex.Message, ex);
        }

        // profiles.json 的 mtime 也参与槽位时间戳：只重命名不动文件时文件 mtime 不变，靠索引才能把改名同步出去。
        long catalogTicks = IndexTicks();
        Dictionary<string, BundleFile> localFiles = ReadLocalFiles(local, token);
        Log($"本机 {local.Slots.Count} 个槽位，{localFiles.Count} 个会话文件。");

        RemoteState? remote = null;
        if (normalized.Direction == SyncDirection.UploadOnly)
        {
            // 只上传时不需要下载整个容器；但要看一眼远端有没有数据，日志里说清楚「会被覆盖」。
            bool exists = await transport.ExistsAsync(SyncFormat.RemoteFileName, token).ConfigureAwait(false);
            Log(exists ? "远端已有同步数据，本次只上传并覆盖远端。" : "远端还没有同步数据。");
        }
        else
        {
            byte[]? raw = await transport.DownloadAsync(SyncFormat.RemoteFileName, token).ConfigureAwait(false);
            if (raw is null)
            {
                if (normalized.Direction == SyncDirection.DownloadOnly) throw new SyncException("远端还没有同步数据。");
                Log("远端还没有同步数据，按全部新增处理。");
            }
            else
            {
                remote = ReadRemote(raw, normalized, token);
                Log($"远端 {remote.Catalog.Slots.Count} 个槽位，{remote.Files.Count} 个会话文件。");
            }
        }

        MergeResult result = normalized.Direction switch
        {
            SyncDirection.UploadOnly => FromLocal(local, localFiles),
            SyncDirection.DownloadOnly => FromRemote(remote ?? throw new SyncException("远端还没有同步数据。")),
            _ => Merge(local, localFiles, remote, normalized.Policy, catalogTicks, token)
        };

        if (result.Slots.Count == 0) throw new SyncException("同步结果为空，已放弃写入本机账号库。");

        Catalog merged = BuildCatalog(result.Slots, local, remote, normalized.Direction);
        token.ThrowIfCancellationRequested();
        int written = WriteLocal(result.Files, token);
        Log($"写入本机 {written} 个会话文件。");
        WriteCatalog(merged);

        if (normalized.Direction != SyncDirection.DownloadOnly)
        {
            token.ThrowIfCancellationRequested();
            // 索引写完再读回文本：远端 Catalog 保存的就是 profiles.json 的原始字节，避免重新序列化丢字段。
            string catalogText = ReadCatalogText();
            // 索引刚写完，此刻的 mtime 就是「索引比会话文件新」的证据，一并打到容器里。
            byte[] payload = Pack(result.Files, catalogText, IndexTicks(), normalized);
            await transport.UploadAsync(SyncFormat.RemoteFileName, payload, token).ConfigureAwait(false);
            Log($"已上传 {payload.Length} 字节到远端。");
        }

        return new SyncReport(result.Uploaded, result.Downloaded, result.Conflicts, result.Skipped,
            $"上传 {result.Uploaded} 项，下载 {result.Downloaded} 项，冲突 {result.Conflicts} 项",
            DateTimeOffset.Now);
    }

    // ────────────────────────────── 远端容器：读 ──────────────────────────────

    private RemoteState ReadRemote(byte[] raw, SyncConfig config, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        JsonObject envelope = ParseObject(Encoding.UTF8.GetString(raw));

        string format = Text(envelope, FieldFormat) ?? string.Empty;
        if (!string.Equals(format, SyncFormat.FormatName, StringComparison.Ordinal))
            throw new SyncException("远端文件不是本程序的同步数据。");
        if (Number(envelope, FieldVersion) > SyncFormat.Version)
            throw new SyncException("远端数据由更新版本写入，请升级本程序后再同步。");

        string payloadText = Text(envelope, FieldPayload) ?? throw new SyncException("远端同步数据格式无法识别。");
        string cipher = Text(envelope, FieldCipher) ?? string.Empty;
        byte[] plain;
        if (string.Equals(cipher, SyncFormat.CipherNone, StringComparison.Ordinal))
        {
            try { plain = Convert.FromBase64String(payloadText); }
            catch (FormatException) { throw new SyncException("远端同步数据格式无法识别。"); }
        }
        else if (string.Equals(cipher, SyncFormat.CipherAesGcm, StringComparison.Ordinal))
        {
            plain = Decrypt(envelope, payloadText, config);
        }
        else
        {
            throw new SyncException("远端同步数据使用了本程序不支持的加密方式。");
        }

        VaultBundle? bundle;
        try { bundle = JsonSerializer.Deserialize<VaultBundle>(plain, BundleJson); }
        catch (JsonException) { throw new SyncException("远端同步数据格式无法识别。"); }
        finally { CryptographicOperations.ZeroMemory(plain); }

        if (bundle is null) throw new SyncException("远端同步数据格式无法识别。");
        if (!string.Equals(bundle.Format, SyncFormat.FormatName, StringComparison.Ordinal))
            throw new SyncException("远端文件不是本程序的同步数据。");
        if (bundle.Version > SyncFormat.Version)
            throw new SyncException("远端数据由更新版本写入，请升级本程序后再同步。");
        if (string.IsNullOrEmpty(bundle.Catalog) || bundle.Files is null)
            throw new SyncException("远端同步数据格式无法识别。");

        Catalog? catalog;
        try { catalog = JsonSerializer.Deserialize<Catalog>(bundle.Catalog, BundleJson); }
        catch (JsonException) { throw new SyncException("远端同步数据格式无法识别。"); }
        if (catalog is null || catalog.Version != SyncFormat.Version || catalog.Slots is null || catalog.Slots.Count == 0 ||
            catalog.Slots.Any(s => s is null || string.IsNullOrWhiteSpace(s.Name)) ||
            catalog.Slots.Select(s => s.Id).Distinct().Count() != catalog.Slots.Count)
            throw new SyncException("远端同步数据格式无法识别。");

        foreach (var pair in bundle.Files)
        {
            token.ThrowIfCancellationRequested();
            // 远端数据是不可信输入：路径与 base64 一律先验，绝不先写盘再报错。
            if (pair.Value is null || pair.Value.Data is null || !IsPlainRelative(pair.Key) || !LooksLikeBase64(pair.Value.Data))
                throw new SyncException("远端同步数据格式无法识别。");
        }

        // CatalogTicks 是远端索引的写入时间：远端槽位的时间戳同样要以它为底，否则改名永远比不过本机。
        return new RemoteState(catalog, new Dictionary<string, BundleFile>(bundle.Files, StringComparer.Ordinal),
            bundle.CatalogTicks);
    }

    private static byte[] Decrypt(JsonObject envelope, string payloadText, SyncConfig config)
    {
        string? passphrase = config.Passphrase;
        if (string.IsNullOrEmpty(passphrase)) throw new SyncException("远端数据已加密，请先填写同步口令。");
        string kdf = Text(envelope, FieldKdf) ?? string.Empty;
        if (!string.Equals(kdf, KdfName, StringComparison.Ordinal))
            throw new SyncException("远端同步数据使用了本程序不支持的密钥派生方式。");
        int iterations = Number(envelope, FieldIterations);
        if (iterations < DefaultIterations || iterations > MaxIterations)
            throw new SyncException("远端同步数据的加密参数异常。");
        byte[] salt = DecodeField(envelope, FieldSalt, SaltBytes);
        byte[] nonce = DecodeField(envelope, FieldNonce, NonceBytes);
        byte[] payload;
        try { payload = Convert.FromBase64String(payloadText); }
        catch (FormatException) { throw new SyncException("远端同步数据格式无法识别。"); }
        if (payload.Length <= TagBytes) throw new SyncException("同步口令不正确，或远端数据已损坏。");

        byte[] key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, KeyBytes);
        byte[] cipher = new byte[payload.Length - TagBytes];
        byte[] tag = new byte[TagBytes];
        byte[] plain = new byte[cipher.Length];
        try
        {
            // 约定：cipher 在前、tag 在后拼成 payload，解密时按长度切开。
            Buffer.BlockCopy(payload, 0, cipher, 0, cipher.Length);
            Buffer.BlockCopy(payload, cipher.Length, tag, 0, TagBytes);
            using var gcm = new AesGcm(key, TagBytes);
            gcm.Decrypt(nonce, cipher, tag, plain);
            return plain;
        }
        catch (CryptographicException ex)
        {
            // tag 校验失败最常见的两个原因就是口令错和数据损坏，对用户不作区分。
            throw new SyncException("同步口令不正确，或远端数据已损坏。", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    private static byte[] DecodeField(JsonObject envelope, string name, int expectedLength)
    {
        string text = Text(envelope, name) ?? throw new SyncException("远端同步数据的加密字段缺失。");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(text); }
        catch (FormatException) { throw new SyncException("远端同步数据格式无法识别。"); }
        if (bytes.Length != expectedLength) throw new SyncException("远端同步数据的加密字段长度异常。");
        return bytes;
    }

    // ────────────────────────────── 远端容器：写 ──────────────────────────────

    private static byte[] Pack(Dictionary<string, BundleFile> files, string catalogText, long catalogTicks, SyncConfig config)
    {
        long ticks = catalogTicks;
        foreach (var pair in files) if (pair.Value.Ticks > ticks) ticks = pair.Value.Ticks;
        var bundle = new VaultBundle(SyncFormat.Version, SyncFormat.FormatName, ticks, catalogTicks, catalogText, files);

        string? passphrase = config.Passphrase;
        return string.IsNullOrEmpty(passphrase)
            ? PackPlain(bundle)
            : PackEncrypted(bundle, passphrase);
    }

    private static byte[] PackPlain(VaultBundle bundle)
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(bundle, BundleJson);
        var envelope = new JsonObject
        {
            [FieldFormat] = SyncFormat.FormatName,
            [FieldVersion] = SyncFormat.Version,
            [FieldCipher] = SyncFormat.CipherNone,
            [FieldPayload] = Convert.ToBase64String(plain)
        };
        return Encoding.UTF8.GetBytes(envelope.ToJsonString());
    }

    private static byte[] PackEncrypted(VaultBundle bundle, string passphrase)
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(bundle, BundleJson);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        int iterations = DefaultIterations;
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, KeyBytes);
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[TagBytes];
        byte[] payload = new byte[plain.Length + TagBytes];
        try
        {
            // AesGcm(key, 16)：.NET 8 必须显式给出 tag 长度，否则构造重载已标记过时。
            using var gcm = new AesGcm(key, TagBytes);
            gcm.Encrypt(nonce, plain, cipher, tag);
            Buffer.BlockCopy(cipher, 0, payload, 0, cipher.Length);
            Buffer.BlockCopy(tag, 0, payload, cipher.Length, tag.Length);
            var envelope = new JsonObject
            {
                [FieldFormat] = SyncFormat.FormatName,
                [FieldVersion] = SyncFormat.Version,
                [FieldCipher] = SyncFormat.CipherAesGcm,
                [FieldKdf] = KdfName,
                [FieldIterations] = iterations,
                [FieldSalt] = Convert.ToBase64String(salt),
                [FieldNonce] = Convert.ToBase64String(nonce),
                [FieldPayload] = Convert.ToBase64String(payload)
            };
            return Encoding.UTF8.GetBytes(envelope.ToJsonString());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>
    /// 逐级建出远端目录。正式 client 的 Root 已经是「服务器地址 + 远端目录」，
    /// 对它调 EnsureDirectoryAsync("") 是 no-op（空路径直接返回），目录永远建不出来；
    /// 所以借一个「远端子目录为空」的 bootstrap client 到服务器根去建目标目录。
    /// strict=false（只下载）时建不出来只记日志：只读账号也应该能拉数据。
    /// </summary>
    private async Task EnsureRemoteDirectoryAsync(SyncConfig config, bool strict, CancellationToken token)
    {
        string directory = DirectoryLabel(config);
        WebDavClient bootstrap;
        try
        {
            // 空 RemoteDirectory 表示「服务器根」，只为拿到不带远端目录的基准地址。
            bootstrap = new WebDavClient(config with { RemoteDirectory = string.Empty });
        }
        catch (Exception ex) when (ex is not SyncException and not OperationCanceledException)
        {
            throw new SyncException("无法连接同步服务器：" + ex.Message, ex);
        }

        // using 覆盖全部分支：bootstrap 只活在这次调用里，不会漏到下载/上传分支去。
        using (bootstrap)
        {
            if (!TargetsServerRoot(bootstrap, config))
            {
                // 传输层构造函数里又 Normalize 了一次，空目录被回落成默认目录：此时 bootstrap 的根其实还带着目录，
                // 对它 MKCOL「目录名」会造出 <目录>/<目录> 这种嵌套垃圾。宁可跳过，也不能往用户服务器上拉屎。
                Log("远端目录校验跳过：传输层未把空远端目录当成服务器根；若远端目录尚不存在，上传会返回 409。");
                return;
            }

            // 服务器根的可达性与鉴权失败原样抛出：那类消息比「目录无法创建」更准确。
            await bootstrap.ProbeAsync(token).ConfigureAwait(false);
            try
            {
                await bootstrap.EnsureDirectoryAsync(directory, token).ConfigureAwait(false);
                Log("远端目录已就绪：" + directory);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                if (strict) throw new SyncException("远端目录无法创建：" + directory + "（" + ex.Message + "）", ex);
                Log("远端目录无法创建，只下载模式下继续：" + ex.Message);
            }
        }
        token.ThrowIfCancellationRequested();
    }

    /// <summary>确认 bootstrap 的根真的停在服务器根上，而不是「服务器 + 远端目录」。</summary>
    private static bool TargetsServerRoot(WebDavClient bootstrap, SyncConfig config)
    {
        string root = (config.ServerUrl ?? string.Empty).TrimEnd('/') + "/";
        if (!Uri.TryCreate(root, UriKind.Absolute, out Uri? expected)) return false;
        return string.Equals(bootstrap.Root.AbsoluteUri, expected.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
    }

    // ────────────────────────────── 本机读取 ──────────────────────────────

    private Dictionary<string, BundleFile> ReadLocalFiles(Catalog catalog, CancellationToken token)
    {
        var result = new Dictionary<string, BundleFile>(StringComparer.Ordinal);
        string vault = Vault;
        if (!Directory.Exists(vault)) return result;

        // 目录名 → 槽位 Id 的白名单：只有槽位目录与 saved-<快照> 目录才属于账号库，
        // handoff-in/handoff-out、writer.lock、index-*.tmp 之类天然落在白名单外，不会被误同步。
        var owners = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in catalog.Slots)
        {
            owners[slot.Id.ToString("N")] = slot.Id;
            if (slot.Snapshot is Guid snapshot) owners["saved-" + snapshot.ToString("N")] = slot.Id;
        }

        int skipped = 0;
        try
        {
            foreach (string path in Directory.EnumerateFiles(vault, "*", SearchOption.AllDirectories))
            {
                token.ThrowIfCancellationRequested();
                string relative = Path.GetRelativePath(vault, path).Replace('\\', '/');
                if (relative.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                if (!TryHead(relative, out string head) || !owners.ContainsKey(head)) { skipped++; continue; }

                byte[] bytes;
                long ticks;
                try
                {
                    var info = new FileInfo(path);
                    if (info.Length > MaxFileBytes) throw new SyncException("本机账号库文件过大，已停止同步：" + relative);
                    bytes = File.ReadAllBytes(path);
                    ticks = File.GetLastWriteTimeUtc(path).Ticks;
                }
                catch (FileNotFoundException) { continue; }   // 扫描瞬间被 Pen 重写，跳过即可
                catch (DirectoryNotFoundException) { continue; }

                result[relative] = new BundleFile(ticks, Convert.ToBase64String(bytes));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SyncException("读取本机账号库失败：" + ex.Message, ex);
        }

        if (skipped > 0) Log($"跳过 {skipped} 个不属于任何槽位的文件。");
        return result;
    }

    private string ReadCatalogText()
    {
        try { return File.ReadAllText(Path.Combine(Vault, "profiles.json"), Encoding.UTF8); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SyncException("读取本机账号库失败：" + ex.Message, ex);
        }
    }

    /// <summary>索引文件的写入时间。读不到就退回当前时间：时间戳退化成 0 会让任何旧数据都显得更新。</summary>
    private long IndexTicks()
    {
        try
        {
            string path = Path.Combine(Vault, "profiles.json");
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : DateTime.UtcNow.Ticks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.UtcNow.Ticks;
        }
    }

    // ────────────────────────────── 合并 ──────────────────────────────

    private static MergeResult FromLocal(Catalog local, Dictionary<string, BundleFile> localFiles) => new(
        new List<Slot>(local.Slots),
        new Dictionary<string, BundleFile>(localFiles, StringComparer.Ordinal),
        local.Slots.Count, 0, 0, 0);

    private static MergeResult FromRemote(RemoteState remote)
    {
        // 只带能归到某个槽位的文件：远端可能残留历史散落路径，不能凭它往账号库里乱建目录。
        var files = new Dictionary<string, BundleFile>(StringComparer.Ordinal);
        foreach (var bucket in GroupBySlot(remote.Catalog.Slots, remote.Files).Values) AddFiles(files, bucket);
        return new MergeResult(new List<Slot>(remote.Catalog.Slots), files, 0, remote.Catalog.Slots.Count, 0, 0);
    }

    /// <summary>按槽位 Id 取并集；顺序保持「本地原有 → 远端新增 → 冲突副本」。</summary>
    private MergeResult Merge(Catalog local, Dictionary<string, BundleFile> localFiles, RemoteState? remote,
        SyncConflictPolicy policy, long localFloor, CancellationToken token)
    {
        List<Slot> remoteSlots = remote is null ? new List<Slot>() : remote.Catalog.Slots;
        Dictionary<string, BundleFile> remoteFiles = remote is null
            ? new Dictionary<string, BundleFile>(StringComparer.Ordinal)
            : remote.Files;
        long remoteFloor = remote is null ? 0 : remote.CatalogTicks;
        var localBuckets = GroupBySlot(local.Slots, localFiles);
        var remoteBuckets = GroupBySlot(remoteSlots, remoteFiles);
        var remoteById = new Dictionary<Guid, Slot>();
        foreach (var slot in remoteSlots) remoteById[slot.Id] = slot;

        var merged = new List<Slot>(local.Slots.Count + remoteSlots.Count);
        var files = new Dictionary<string, BundleFile>(StringComparer.Ordinal);
        var copies = new List<Slot>();
        // 冲突副本的名字要和两边的现有槽位去重：反复冲突会造出同名的「（冲突副本）」，界面上就分不清了。
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in local.Slots) usedNames.Add(slot.Name);
        foreach (var slot in remoteSlots) usedNames.Add(slot.Name);
        var known = new HashSet<Guid>();
        int uploaded = 0, downloaded = 0, conflicts = 0, skipped = 0;

        foreach (var slot in local.Slots)
        {
            token.ThrowIfCancellationRequested();
            known.Add(slot.Id);
            Dictionary<string, BundleFile> mine = localBuckets[slot.Id];
            if (!remoteById.TryGetValue(slot.Id, out Slot? theirsSlot))
            {
                // 只有本机有：要推上去。
                merged.Add(slot);
                AddFiles(files, mine);
                uploaded++;
                continue;
            }

            Dictionary<string, BundleFile> theirs = remoteBuckets[slot.Id];
            // 索引 mtime 参与打底：只改元数据不动文件，也要能被当成「改过了」。
            long mineTicks = Ticks(mine, localFloor), theirsTicks = Ticks(theirs, remoteFloor);
            if (mine.Count == 0 && theirs.Count > 0)
            {
                // 一侧完全没有会话文件（刚初始化账号库时 Guid.Empty 的「本机默认」占位槽位正是如此）：
                // 有文件的那侧就是真实状态，按下载处理，不算冲突，也不造副本。
                merged.Add(theirsSlot);
                AddFiles(files, theirs);
                downloaded++;
                Log($"槽位「{slot.Name}」本机没有会话文件，采用远端版本。");
                continue;
            }
            if (mine.Count > 0 && theirs.Count == 0)
            {
                merged.Add(slot);
                AddFiles(files, mine);
                uploaded++;
                Log($"槽位「{slot.Name}」远端没有会话文件，采用本机版本。");
                continue;
            }
            if (SameSlot(slot, mine, theirsSlot, theirs))
            {
                // 名称、邮箱、密钥标签、快照、文件键与内容全等：只把更新的那份文件带过来，其余不动。
                bool keepMine = mineTicks >= theirsTicks;
                merged.Add(keepMine ? slot : theirsSlot);
                AddFiles(files, keepMine ? mine : theirs);
                skipped++;
                continue;
            }

            if (policy == SyncConflictPolicy.KeepBoth && SameFiles(mine, theirs))
            {
                // 文件逐字节相同、只有元数据不同（典型是改了个别名）：按 ticks 取一方，不算冲突也不生成副本，
                // 否则每次重命名都会在统计里报一条「冲突」，把真正的会话冲突掩盖掉。
                bool keepMine = mineTicks >= theirsTicks;
                merged.Add(keepMine ? slot : theirsSlot);
                AddFiles(files, keepMine ? mine : theirs);
                if (keepMine) uploaded++; else downloaded++;
                Log($"槽位「{slot.Name}」只有元数据不同：采用{(keepMine ? "本机" : "远端")}版本。");
                continue;
            }
            // 走到这里两边确实各改过：只有这种情况才计入冲突。
            conflicts++;
            switch (policy)
            {
                case SyncConflictPolicy.LocalWins:
                    merged.Add(slot);
                    AddFiles(files, mine);
                    uploaded++;
                    Log($"槽位「{slot.Name}」两边都改过：按策略保留本机版本。");
                    break;
                case SyncConflictPolicy.RemoteWins:
                    merged.Add(theirsSlot);
                    AddFiles(files, theirs);
                    downloaded++;
                    Log($"槽位「{slot.Name}」两边都改过：按策略保留远端版本。");
                    break;
                default:
                    // 两边都保留：较新的一份占住原槽位 Id，另一份换成新 Id/新快照目录名另存。
                    // 走到这里说明文件内容确实不同；ticks 撞车（>=）时以本机为准。
                    bool localNewer = mineTicks >= theirsTicks;
                    merged.Add(localNewer ? slot : theirsSlot);
                    AddFiles(files, localNewer ? mine : theirs);
                    if (localNewer) uploaded++; else downloaded++;
                    var (copySlot, copyFiles) = Duplicate(localNewer ? theirsSlot : slot, localNewer ? theirs : mine);
                    copySlot = copySlot with { Name = UniqueName(copySlot.Name, usedNames) };
                    copies.Add(copySlot);
                    AddFiles(files, copyFiles);
                    // 副本装的是另一侧的内容，方向计数跟着它的来源走。
                    if (localNewer) downloaded++; else uploaded++;
                    Log($"槽位「{slot.Name}」两边都改过：保留{(localNewer ? "本机" : "远端")}版本，另一份另存为「{copySlot.Name}」。");
                    break;
            }
        }

        foreach (var slot in remoteSlots)
        {
            token.ThrowIfCancellationRequested();
            if (!known.Add(slot.Id)) continue;
            merged.Add(slot);
            AddFiles(files, remoteBuckets[slot.Id]);
            downloaded++;
            Log($"槽位「{slot.Name}」只在远端存在：已下载到本机。");
        }

        foreach (var copy in copies) merged.Add(copy);

        return new MergeResult(merged, files, uploaded, downloaded, conflicts, skipped);
    }

    /// <summary>判断两侧的同一个槽位是否完全一致。不看 Ticks，否则每次 mtime 抖动都会算成冲突。</summary>
    private static bool SameSlot(Slot first, Dictionary<string, BundleFile> firstFiles,
        Slot second, Dictionary<string, BundleFile> secondFiles)
    {
        if (!string.Equals(first.Name, second.Name, StringComparison.Ordinal)) return false;
        if (!string.Equals(first.Email, second.Email, StringComparison.Ordinal)) return false;
        if (!string.Equals(first.KeyLabel, second.KeyLabel, StringComparison.Ordinal)) return false;
        if (first.Snapshot != second.Snapshot) return false;
        return SameFiles(firstFiles, secondFiles);
    }

    /// <summary>只比文件键与内容，不比元数据、不比 Ticks：判断「文件本身有没有真的不同」。</summary>
    private static bool SameFiles(Dictionary<string, BundleFile> first, Dictionary<string, BundleFile> second)
    {
        if (first.Count != second.Count) return false;
        foreach (var pair in first)
        {
            if (!second.TryGetValue(pair.Key, out BundleFile? other)) return false;
            if (!string.Equals(pair.Value.Data, other.Data, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    /// <summary>把一份槽位复制成新槽位：换 Id，文件路径前缀同步换掉（含 saved-<快照> 目录）。</summary>
    private static (Slot Slot, Dictionary<string, BundleFile> Files) Duplicate(Slot source,
        Dictionary<string, BundleFile> files)
    {
        Guid id = Guid.NewGuid();
        string oldDirectory = source.Id.ToString("N");
        string newDirectory = id.ToString("N");
        bool hasSnapshotFiles = false;
        foreach (string key in files.Keys)
            if (TryHead(key, out string head) && head.StartsWith("saved-", StringComparison.OrdinalIgnoreCase)) hasSnapshotFiles = true;

        Guid? snapshot = hasSnapshotFiles ? Guid.NewGuid() : null;
        string newSnapshotDirectory = snapshot is Guid created ? "saved-" + created.ToString("N") : string.Empty;

        var remapped = new Dictionary<string, BundleFile>(StringComparer.Ordinal);
        foreach (var pair in files)
        {
            if (!TryHead(pair.Key, out string head)) continue;
            string tail = pair.Key[head.Length..]; // 含前导 '/'
            string mapped = head.StartsWith("saved-", StringComparison.OrdinalIgnoreCase)
                ? newSnapshotDirectory + tail
                : string.Equals(head, oldDirectory, StringComparison.OrdinalIgnoreCase) ? newDirectory + tail : pair.Key;
            remapped[mapped] = pair.Value;
        }

        var copy = source with { Id = id, Name = ConflictName(source.Name), Snapshot = snapshot };
        return (copy, remapped);
    }

    /// <summary>副本名在已用名字里撞车时追加序号；槽位名上限 48 字符，超了就截断原名。</summary>
    private static string UniqueName(string name, HashSet<string> used)
    {
        if (!used.Contains(name)) return name;
        const string suffix = "（冲突副本）";
        for (int index = 2; index < 100; index++)
        {
            string tail = " " + index;
            string head = name.EndsWith(suffix, StringComparison.Ordinal) ? name[..^suffix.Length] : name;
            int room = 48 - suffix.Length - tail.Length;
            if (room < 1) return name;
            string candidate = (head.Length > room ? head[..room] : head) + suffix + tail;
            if (!used.Contains(candidate)) return candidate;
        }
        return name;
    }

    private static string ConflictName(string name)
    {
        const string suffix = "（冲突副本）";
        if (name.Length + suffix.Length <= 48) return name + suffix;
        int keep = Math.Max(1, 48 - suffix.Length);
        return name[..keep] + suffix;
    }

    private static Catalog BuildCatalog(List<Slot> slots, Catalog local, RemoteState? remote, SyncDirection direction)
    {
        // 结果索引只认自己这堆 Id：远端把 Active 指向一个已不存在的槽位时，退回第一个，绝不写出 Load() 会拒收的索引。
        Guid preferredActive = direction == SyncDirection.DownloadOnly && remote is not null ? remote.Catalog.Active : local.Active;
        Guid? preferredPrevious = direction == SyncDirection.DownloadOnly && remote is not null ? remote.Catalog.Previous : local.Previous;

        var ids = new HashSet<Guid>();
        foreach (var slot in slots) ids.Add(slot.Id);
        Guid active = ids.Contains(preferredActive) ? preferredActive : slots[0].Id;
        Guid? previous = null;
        if (preferredPrevious is Guid value && ids.Contains(value)) previous = value;
        // Pending 一律清空：切换中的中间态不该被同步搬运，否则另一台机器会看到半成品状态。
        return new Catalog(SyncFormat.Version, active, previous, slots, null);
    }

    // ────────────────────────────── 本机落盘 ──────────────────────────────

    private int WriteLocal(Dictionary<string, BundleFile> files, CancellationToken token)
    {
        int written = 0;
        foreach (var pair in files)
        {
            token.ThrowIfCancellationRequested();
            byte[] content;
            try { content = Convert.FromBase64String(pair.Value.Data); }
            catch (FormatException) { throw new SyncException("同步数据包含无法识别的文件内容：" + pair.Key); }

            string destination = Resolve(pair.Key);
            try
            {
                if (SameFile(destination, content, pair.Value.Ticks)) continue;
                string? directory = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                // 先写临时文件再原子替换：Pen 正在读会话文件时不会读到半截内容。
                string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temp, content);
                    File.Move(temp, destination, true);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                if (pair.Value.Ticks > 0 && pair.Value.Ticks <= DateTime.MaxValue.Ticks)
                    File.SetLastWriteTimeUtc(destination, new DateTime(pair.Value.Ticks, DateTimeKind.Utc));
                written++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new SyncException("写入本机账号库失败：" + ex.Message, ex);
            }
            catch (ArgumentException ex)
            {
                throw new SyncException("同步数据里的路径无法写入：" + pair.Key, ex);
            }
        }
        return written;
    }

    private void WriteCatalog(Catalog catalog)
    {
        try { store.WriteCatalog(catalog); }
        catch (Exception ex) when (ex is not SyncException and not OperationCanceledException)
        {
            throw new SyncException("写入本机账号库失败：" + ex.Message, ex);
        }
    }

    /// <summary>内容与时间戳都一样就不重写，避免同步把正在使用的会话文件无谓地翻新一遍。</summary>
    private static bool SameFile(string path, byte[] content, long ticks)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != content.Length) return false;
            if (File.GetLastWriteTimeUtc(path).Ticks != ticks) return false;
            return File.ReadAllBytes(path).AsSpan().SequenceEqual(content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>把相对路径换算成 VaultPath 内的绝对路径；越界一律拒绝（防目录穿越）。</summary>
    private string Resolve(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Contains('\\') || relativePath.Contains(':') ||
            !IsPlainRelative(relativePath))
            throw new SyncException("同步数据包含非法路径，已停止写入：" + relativePath);

        string root = Path.GetFullPath(Vault);
        string prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new SyncException("同步数据包含非法路径，已停止写入：" + relativePath, ex);
        }
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            throw new SyncException("同步数据包含越界路径，已停止写入：" + relativePath);
        return full;
    }

    // ────────────────────────────── 小工具 ──────────────────────────────

    private static Dictionary<Guid, Dictionary<string, BundleFile>> GroupBySlot(List<Slot> slots,
        Dictionary<string, BundleFile> files)
    {
        var owners = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var buckets = new Dictionary<Guid, Dictionary<string, BundleFile>>();
        foreach (var slot in slots)
        {
            buckets[slot.Id] = new Dictionary<string, BundleFile>(StringComparer.Ordinal);
            owners[slot.Id.ToString("N")] = slot.Id;
            if (slot.Snapshot is Guid snapshot) owners["saved-" + snapshot.ToString("N")] = slot.Id;
        }
        foreach (var pair in files)
        {
            if (!TryHead(pair.Key, out string head)) continue;
            if (owners.TryGetValue(head, out Guid id)) buckets[id][pair.Key] = pair.Value;
        }
        return buckets;
    }

    private static void AddFiles(Dictionary<string, BundleFile> target, Dictionary<string, BundleFile> source)
    {
        foreach (var pair in source) target[pair.Key] = pair.Value;
    }

    /// <summary>槽位时间戳：该槽位所有文件 mtime 的最大值，并以索引 mtime 打底（索引写入也算这个槽位改过）。</summary>
    private static long Ticks(Dictionary<string, BundleFile> files, long floor)
    {
        long max = floor;
        foreach (var pair in files) if (pair.Value.Ticks > max) max = pair.Value.Ticks;
        return max;
    }

    /// <summary>取相对路径的第一段（槽位目录名 / saved- 目录名）。</summary>
    private static bool TryHead(string relativePath, out string head)
    {
        int slash = relativePath.IndexOf('/');
        head = slash < 0 ? string.Empty : relativePath[..slash];
        return head.Length != 0;
    }

    private static bool IsPlainRelative(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath) || Path.IsPathRooted(relativePath)) return false;
        foreach (string segment in relativePath.Split('/'))
            if (segment is "" or "." or "..") return false;
        return true;
    }

    private static bool LooksLikeBase64(string value)
    {
        if (value.Length % 4 != 0) return false;
        foreach (char c in value)
            if (!char.IsLetterOrDigit(c) && c is not ('+' or '/' or '=')) return false;
        return true;
    }

    private static JsonObject ParseObject(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is JsonObject node) return node;
        }
        catch (JsonException) { }
        throw new SyncException("远端同步数据格式无法识别。");
    }

    private static string? Text(JsonObject node, string name)
    {
        if (!node.TryGetPropertyValue(name, out JsonNode? value) || value is null) return null;
        try { return value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null; }
        catch (InvalidOperationException) { return null; }
        catch (FormatException) { return null; }
    }

    private static int Number(JsonObject node, string name)
    {
        if (!node.TryGetPropertyValue(name, out JsonNode? value) || value is null) return 0;
        if (value.GetValueKind() != JsonValueKind.Number) return 0;
        return value.AsValue().TryGetValue(out int parsed) ? parsed : 0;
    }

    private static ISyncTransport CreateTransport(SyncConfig config)
    {
        try { return new WebDavClient(config); }
        catch (Exception ex) when (ex is not SyncException)
        {
            throw new SyncException("无法连接同步服务器：" + ex.Message, ex);
        }
    }

    private static SyncException Failure(Exception ex, string prefix)
    {
        if (ex is SyncException known) return known;
        if (ex is OperationCanceledException)
            return new SyncException("同步请求超时，请检查网络或服务器地址。", ex);
        if (ex is JsonException or FormatException) return new SyncException("远端同步数据格式无法识别。", ex);
        if (ex is CryptographicException) return new SyncException("同步口令不正确，或远端数据已损坏。", ex);
        return new SyncException(prefix + "：" + ex.Message, ex);
    }

    private static string DirectionText(SyncDirection direction) => direction switch
    {
        SyncDirection.UploadOnly => "只上传",
        SyncDirection.DownloadOnly => "只下载",
        _ => "双向合并"
    };

    private static string PolicyText(SyncConflictPolicy policy) => policy switch
    {
        SyncConflictPolicy.LocalWins => "本机优先",
        SyncConflictPolicy.RemoteWins => "远端优先",
        _ => "两边都保留"
    };

    private static string Address(SyncConfig config)
    {
        string url = (config.ServerUrl ?? string.Empty).Trim();
        if (url.Length == 0) url = "(未填写地址)";
        return url + " / " + DirectoryLabel(config);
    }

    /// <summary>远端目录名。Normalize 之后一般已非空；这里再兜一次默认值，绝不把空串交给 EnsureDirectoryAsync。</summary>
    private static string DirectoryLabel(SyncConfig config)
    {
        string directory = (config.RemoteDirectory ?? string.Empty).Trim();
        return directory.Length == 0 ? SyncFormat.DefaultDirectory : directory;
    }

    /// <summary>日志回调由界面提供，可能抛异常（例如窗体已关闭）；日志失败不该打断同步。</summary>
    private void Log(string message)
    {
        try { log(message); }
        catch (Exception) { }
    }

    // ────────────────────────────── 内部类型 ──────────────────────────────

    private sealed record BundleFile(long Ticks, string Data);

    /// <summary>CatalogTicks = 打包时 profiles.json 的 mtime UtcTicks，远端靠它判断索引是否被改过。</summary>
    private sealed record VaultBundle(int Version, string Format, long SavedTicks, long CatalogTicks, string Catalog,
        Dictionary<string, BundleFile> Files);

    private sealed record RemoteState(Catalog Catalog, Dictionary<string, BundleFile> Files, long CatalogTicks);

    private sealed record MergeResult(List<Slot> Slots, Dictionary<string, BundleFile> Files,
        int Uploaded, int Downloaded, int Conflicts, int Skipped);
}
