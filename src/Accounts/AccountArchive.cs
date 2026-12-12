using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PenAccounts;

/// <summary>一次导入的结果：新增与更新的账号数。</summary>
internal sealed record TransferReport(int Added, int Updated)
{
    internal string Summary
    {
        get
        {
            var parts = new List<string>(2);
            if (Added > 0) parts.Add($"新增 {Added} 个");
            if (Updated > 0) parts.Add($"更新 {Updated} 个");
            return parts.Count == 0 ? "没有导入任何账号。" : "已导入：" + string.Join("，", parts) + "账号。";
        }
    }
}

/// <summary>一次导出的结果：文件内容、导出的账号数与是否丢弃了开发者密钥。</summary>
internal sealed record ArchiveExport(byte[] Content, int Slots, bool KeysDropped);

/// <summary>
/// 账号迁移文件：把选中的账号（名称、邮箱、登录密码、已保存会话）打包成一个可以拷走的文件，
/// 用于换机或备份。外层信封 + 内层 bundle，口令非空时用 PBKDF2-SHA256 与 AES-GCM 加密，
/// 参数与 WebDAV 同步容器一致，但格式名独立（pendev-archive），两者互不牵连。
/// 开发者密钥由本机 DPAPI 按账号加密，换机器解不开，所以不进文件。
/// </summary>
internal static class AccountArchive
{
    internal const string Extension = ".pendev";
    internal const string FileFilter = "Pen 账号迁移文件 (*.pendev)|*.pendev|所有文件 (*.*)|*.*";

    private const string FormatName = "pendev-archive";
    private const int FormatVersion = 1;
    private const string FieldFormat = "format";
    private const string FieldVersion = "version";
    private const string FieldCipher = "cipher";
    private const string FieldKdf = "kdf";
    private const string FieldIterations = "iterations";
    private const string FieldSalt = "salt";
    private const string FieldNonce = "nonce";
    private const string FieldPayload = "payload";
    private const string CipherNone = "none";
    private const string CipherAesGcm = "aes-gcm";
    private const string KdfName = "pbkdf2-sha256";
    private const int KeyBytes = 32, SaltBytes = 16, NonceBytes = 12, TagBytes = 16;
    private const int DefaultIterations = 100000, MaxIterations = 5000000;
    private const long MaxFileBytes = 64L * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private sealed record ArchiveBundle(int Version, string Format, long SavedTicks, string Catalog,
        Dictionary<string, ArchiveFile> Files);
    private sealed record ArchiveFile(long Ticks, string Data);

    // ────────────────────────────── 导出 ──────────────────────────────

    internal static ArchiveExport Export(ProfileStore store, IReadOnlyCollection<Guid>? slotIds, string? passphrase)
    {
        ArgumentNullException.ThrowIfNull(store);
        var catalog = store.Read();
        if (catalog.Pending != null) throw new IOException("上次切换尚未完成，请先恢复切换再导出。");
        var selected = (slotIds is null ? catalog.Slots : catalog.Slots.Where(slot => slotIds.Contains(slot.Id))).ToList();
        if (selected.Count == 0) throw new InvalidOperationException(slotIds is null ? "账号库还没有可导出的账号。" : "找不到要导出的账号。");
        bool keysDropped = selected.Any(slot => slot.ProtectedKey != null || slot.KeyLabel != null);
        var portable = selected.Select(slot => slot with { ProtectedKey = null, KeyLabel = null, ProtectedPassword = null }).ToList();
        string catalogText = JsonSerializer.Serialize(new Catalog(1, portable[0].Id, null, portable, null), Json);
        byte[] content = Pack(catalogText, CollectFiles(store.VaultPath, portable), passphrase);
        return new ArchiveExport(content, portable.Count, keysDropped);
    }

    private static Dictionary<string, ArchiveFile> CollectFiles(string vault, IReadOnlyList<Slot> slots)
    {
        var result = new Dictionary<string, ArchiveFile>(StringComparer.Ordinal);
        if (!Directory.Exists(vault)) return result;
        // 只收属于这些槽位的目录：saved-<快照> 与槽位目录本身，其余（handoff、锁文件、临时文件）一概不碰。
        var owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in slots)
        {
            owners.Add(slot.Id.ToString("N"));
            if (slot.Snapshot is Guid snapshot) owners.Add("saved-" + snapshot.ToString("N"));
        }
        foreach (string path in Directory.EnumerateFiles(vault, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(vault, path).Replace('\\', '/');
            if (relative.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
            if (!TryHead(relative, out string head) || !owners.Contains(head)) continue;
            if (new FileInfo(path).Length > MaxFileBytes) throw new IOException("账号库文件过大，已停止导出：" + relative);
            try
            {
                // Pen 可能正在使用会话文件：读的时候放开共享，读不到再给出明确提示。
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                result[relative] = new ArchiveFile(File.GetLastWriteTimeUtc(path).Ticks, Convert.ToBase64String(buffer.ToArray()));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new IOException("读取账号库文件失败，请完全退出 Pen 后重新导出：" + relative, e);
            }
        }
        return result;
    }

    // ────────────────────────────── 导入 ──────────────────────────────

    internal static TransferReport Import(ProfileStore store, byte[] content, string? passphrase)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0) throw new InvalidDataException("文件是空的。");
        if (content.Length > MaxFileBytes) throw new InvalidDataException("文件过大，不是账号迁移文件。");
        var (catalogText, files) = Unpack(content, passphrase);
        var incoming = ParseCatalog(catalogText);
        var local = store.Read();
        if (local.Pending != null) throw new IOException("上次切换尚未完成，请先恢复切换再导入。");

        var slots = new List<Slot>(local.Slots);
        var usedNames = new HashSet<string>(slots.Select(slot => slot.Name), StringComparer.OrdinalIgnoreCase);
        var writes = new List<(string Relative, byte[] Content, long Ticks)>();
        int added = 0, updated = 0;
        foreach (var source in incoming.Slots)
        {
            string? email = Clean(source.Email, 320) is string address && address.Contains('@') ? address : null;
            // 同邮箱视为同一个账号：更新它的会话与密码，名称保持本机习惯，避免迁移后出现两个同名账号。
            var match = email is null ? null : slots.FirstOrDefault(slot => string.Equals(slot.Email, email, StringComparison.OrdinalIgnoreCase));
            Guid id;
            string name;
            if (match != null) { id = match.Id; name = match.Name; }
            else
            {
                id = Guid.NewGuid();
                name = UniqueName(DefaultName(source, email), usedNames);
                usedNames.Add(name);
            }
            // 会话文件按槽位归拢后再落到新的快照目录：直接复用文件里的目录名会和本机已有快照撞名。
            var owned = files.Where(pair => Owns(pair.Key, source)).ToList();
            Guid? snapshot = null;
            if (owned.Count > 0)
            {
                snapshot = Guid.NewGuid();
                string directory = "saved-" + snapshot.Value.ToString("N");
                foreach (var pair in owned)
                    writes.Add((directory + "/" + pair.Key[(pair.Key.IndexOf('/') + 1)..], pair.Value.Content, pair.Value.Ticks));
            }
            var slot = new Slot(id, name, email, snapshot, null, null, CleanPassword(source.Password), null);
            if (match != null)
            {
                slots[slots.FindIndex(item => item.Id == id)] = slot;
                updated++;
            }
            else
            {
                slots.Add(slot);
                added++;
            }
        }
        WriteFiles(store.VaultPath, writes);
        store.WriteCatalog(new Catalog(1, local.Active, local.Previous, slots, null));
        return new TransferReport(added, updated);
    }

    private static void WriteFiles(string vault, List<(string Relative, byte[] Content, long Ticks)> writes)
    {
        if (writes.Count == 0) return;
        Directory.CreateDirectory(vault);
        foreach (var (relative, content, ticks) in writes)
        {
            string destination = Path.Combine(vault, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, content);
                File.Move(temp, destination, true);
                if (ticks > 0 && ticks <= DateTime.MaxValue.Ticks)
                    File.SetLastWriteTimeUtc(destination, new DateTime(ticks, DateTimeKind.Utc));
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    private static bool Owns(string relativePath, Slot slot)
    {
        if (!TryHead(relativePath, out string head)) return false;
        if (string.Equals(head, slot.Id.ToString("N"), StringComparison.OrdinalIgnoreCase)) return true;
        return slot.Snapshot is Guid snapshot && string.Equals(head, "saved-" + snapshot.ToString("N"), StringComparison.OrdinalIgnoreCase);
    }

    private static string DefaultName(Slot slot, string? email)
    {
        string name = Clean(slot.Name, 48) is string value && value.Length > 0 ? value
            : email is null ? "导入账号" : email.Split('@')[0];
        return name.Length > 48 ? name[..48] : name;
    }

    private static string UniqueName(string name, HashSet<string> used)
    {
        if (!used.Contains(name)) return name;
        for (int index = 1; index < 1000; index++)
        {
            string suffix = index == 1 ? "（导入）" : $"（导入 {index}）";
            string candidate = name.Length + suffix.Length > 48 ? name[..(48 - suffix.Length)] : name;
            candidate += suffix;
            if (!used.Contains(candidate)) return candidate;
        }
        throw new InvalidOperationException("导入的账号名称重复太多，请先整理账号库。");
    }

    private static string? CleanPassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length > 256 || password.Any(char.IsControl)) return null;
        return password;
    }

    /// <summary>去掉首尾空白与控制字符；超长或为空返回 null。</summary>
    private static string? Clean(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed.Length > maxLength || trimmed.Any(char.IsControl)) return null;
        return trimmed;
    }

    private static Catalog ParseCatalog(string catalogText)
    {
        Catalog? catalog;
        try { catalog = JsonSerializer.Deserialize<Catalog>(catalogText, Json); }
        catch (JsonException) { throw new InvalidDataException("文件里的账号数据无法识别。"); }
        if (catalog is null || catalog.Version != 1 || catalog.Slots is null || catalog.Slots.Count == 0 ||
            catalog.Slots.Any(slot => slot is null || string.IsNullOrWhiteSpace(slot.Name)) ||
            catalog.Slots.Select(slot => slot.Id).Distinct().Count() != catalog.Slots.Count)
            throw new InvalidDataException("文件里的账号数据无法识别。");
        return catalog;
    }

    // ────────────────────────────── 容器：读写 ──────────────────────────────

    private static byte[] Pack(string catalogText, Dictionary<string, ArchiveFile> files, string? passphrase)
    {
        var bundle = new ArchiveBundle(FormatVersion, FormatName, DateTime.UtcNow.Ticks, catalogText, files);
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(bundle, Json);
        try
        {
            return string.IsNullOrEmpty(passphrase) ? PackPlain(plain) : PackEncrypted(plain, passphrase);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static byte[] PackPlain(byte[] plain) => Encoding.UTF8.GetBytes(new JsonObject
    {
        [FieldFormat] = FormatName,
        [FieldVersion] = FormatVersion,
        [FieldCipher] = CipherNone,
        [FieldPayload] = Convert.ToBase64String(plain)
    }.ToJsonString());

    private static byte[] PackEncrypted(byte[] plain, string passphrase)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, DefaultIterations, HashAlgorithmName.SHA256, KeyBytes);
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[TagBytes];
        byte[] payload = new byte[plain.Length + TagBytes];
        try
        {
            using var gcm = new AesGcm(key, TagBytes);
            gcm.Encrypt(nonce, plain, cipher, tag);
            Buffer.BlockCopy(cipher, 0, payload, 0, cipher.Length);
            Buffer.BlockCopy(tag, 0, payload, cipher.Length, tag.Length);
            return Encoding.UTF8.GetBytes(new JsonObject
            {
                [FieldFormat] = FormatName,
                [FieldVersion] = FormatVersion,
                [FieldCipher] = CipherAesGcm,
                [FieldKdf] = KdfName,
                [FieldIterations] = DefaultIterations,
                [FieldSalt] = Convert.ToBase64String(salt),
                [FieldNonce] = Convert.ToBase64String(nonce),
                [FieldPayload] = Convert.ToBase64String(payload)
            }.ToJsonString());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    private static (string Catalog, Dictionary<string, (byte[] Content, long Ticks)> Files) Unpack(byte[] raw, string? passphrase)
    {
        JsonObject envelope;
        try { envelope = JsonNode.Parse(Encoding.UTF8.GetString(raw)) as JsonObject ?? throw new InvalidDataException("文件不是账号迁移文件。"); }
        catch (JsonException) { throw new InvalidDataException("文件不是账号迁移文件。"); }

        if (!string.Equals(Text(envelope, FieldFormat), FormatName, StringComparison.Ordinal))
            throw new InvalidDataException("文件不是账号迁移文件。");
        if (Number(envelope, FieldVersion) > FormatVersion)
            throw new InvalidDataException("文件由更新版本的程序导出，请升级后再导入。");

        string payloadText = Text(envelope, FieldPayload) ?? throw new InvalidDataException("文件里的账号数据无法识别。");
        byte[] plain = string.Equals(Text(envelope, FieldCipher), CipherNone, StringComparison.Ordinal)
            ? DecodeBase64(payloadText)
            : Decrypt(envelope, payloadText, passphrase);

        ArchiveBundle? bundle;
        try { bundle = JsonSerializer.Deserialize<ArchiveBundle>(plain, Json); }
        catch (JsonException) { throw new InvalidDataException("文件里的账号数据无法识别。"); }
        finally { CryptographicOperations.ZeroMemory(plain); }
        if (bundle is null || !string.Equals(bundle.Format, FormatName, StringComparison.Ordinal) ||
            bundle.Version > FormatVersion || string.IsNullOrEmpty(bundle.Catalog) || bundle.Files is null)
            throw new InvalidDataException("文件里的账号数据无法识别。");

        var files = new Dictionary<string, (byte[] Content, long Ticks)>(StringComparer.Ordinal);
        foreach (var pair in bundle.Files)
        {
            if (pair.Value?.Data is null || !IsPlainRelative(pair.Key))
                throw new InvalidDataException("文件里的会话路径无法识别：" + pair.Key);
            byte[] content = DecodeBase64(pair.Value.Data);
            if (content.Length > MaxFileBytes) throw new InvalidDataException("文件里的会话内容过大：" + pair.Key);
            files[pair.Key] = (content, pair.Value.Ticks);
        }
        return (bundle.Catalog, files);
    }

    private static byte[] Decrypt(JsonObject envelope, string payloadText, string? passphrase)
    {
        if (string.IsNullOrEmpty(passphrase)) throw new InvalidDataException("这个文件已加密，请填写导出时设置的口令。");
        if (!string.Equals(Text(envelope, FieldKdf), KdfName, StringComparison.Ordinal))
            throw new InvalidDataException("文件使用了不支持的加密方式。");
        int iterations = Number(envelope, FieldIterations);
        if (iterations < DefaultIterations || iterations > MaxIterations)
            throw new InvalidDataException("文件的加密参数异常。");
        byte[] salt = Field(envelope, FieldSalt, SaltBytes);
        byte[] nonce = Field(envelope, FieldNonce, NonceBytes);
        byte[] payload = DecodeBase64(payloadText);
        if (payload.Length <= TagBytes) throw new InvalidDataException("口令不正确，或文件已损坏。");

        byte[] key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, KeyBytes);
        byte[] cipher = new byte[payload.Length - TagBytes];
        byte[] tag = new byte[TagBytes];
        byte[] plain = new byte[cipher.Length];
        try
        {
            Buffer.BlockCopy(payload, 0, cipher, 0, cipher.Length);
            Buffer.BlockCopy(payload, cipher.Length, tag, 0, TagBytes);
            using var gcm = new AesGcm(key, TagBytes);
            gcm.Decrypt(nonce, cipher, tag, plain);
            return plain;
        }
        catch (CryptographicException e)
        {
            throw new InvalidDataException("口令不正确，或文件已损坏。", e);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    private static byte[] Field(JsonObject envelope, string name, int expectedLength)
    {
        byte[] value = DecodeBase64(Text(envelope, name) ?? throw new InvalidDataException("文件的加密字段缺失。"));
        if (value.Length != expectedLength) throw new InvalidDataException("文件的加密字段长度异常。");
        return value;
    }

    private static byte[] DecodeBase64(string text)
    {
        try { return Convert.FromBase64String(text); }
        catch (FormatException) { throw new InvalidDataException("文件里的账号数据无法识别。"); }
    }

    private static string? Text(JsonObject envelope, string name) =>
        envelope.TryGetPropertyValue(name, out var node) && node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static int Number(JsonObject envelope, string name) =>
        envelope.TryGetPropertyValue(name, out var node) && node is JsonValue value && value.TryGetValue(out int number) ? number : 0;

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
}