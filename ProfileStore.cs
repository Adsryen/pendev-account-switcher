using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using System.Security.Principal;
using System.Text.Json;

namespace PenAccounts;

internal sealed record Slot(Guid Id, string Name, string? Email = null, Guid? Snapshot = null, string? KeyLabel = null,
    string? ProtectedKey = null, string? Password = null, string? ProtectedPassword = null);
internal sealed record Handoff(Guid Source, Guid Target, int FromMask, int ToMask, bool Loading);
internal sealed record Catalog(int Version, Guid Active, Guid? Previous, List<Slot> Slots, Handoff? Pending);
internal sealed record PenSessionCredential(string Email, string Token);

// Pen owns both session formats. Only move complete files, on the same volume.
internal sealed class ProfileStore
{
    private static readonly string[] SessionFiles = ["session-desktop.json", "license-token.json"];
    private readonly string root;
    private readonly string vault;
    private readonly Func<bool> penIsRunning;
    private readonly Action<string>? checkpoint;
    private string Index => Path.Combine(vault, "profiles.json");

    public ProfileStore(string penDirectory, Func<bool> penIsRunning, Action<string>? checkpoint = null)
    {
        root = Path.GetFullPath(penDirectory);
        vault = Path.Combine(root, ".pendev-account-switcher");
        this.penIsRunning = penIsRunning;
        this.checkpoint = checkpoint;
    }

    private static FileAttributes? Attributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static bool Exists(string path, bool directory)
    {
        var attr = Attributes(path);
        if (attr is null) return false;
        if (attr.Value.HasFlag(FileAttributes.ReparsePoint) || attr.Value.HasFlag(FileAttributes.Directory) != directory)
            throw new IOException("路径类型异常，已停止操作：" + path);
        return true;
    }

    private FileStream Lock()
    {
        if (!Exists(root, true)) Directory.CreateDirectory(root);
        if (!Exists(vault, true))
        {
            var sid = WindowsIdentity.GetCurrent().User ?? throw new IOException("无法识别 Windows 用户。");
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(vault).Create(acl);
        }
        var path = Path.Combine(vault, "writer.lock");
        Exists(path, false);
        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private string SlotPath(Guid id) => Path.Combine(vault, id.ToString("N"));

    private Catalog Load()
    {
        if (!Exists(Index, false))
        {
            if (Directory.EnumerateFileSystemEntries(vault).Any(p => Path.GetFileName(p) != "writer.lock"))
                throw new IOException("配置目录含已有数据，但缺少索引。请先恢复 profiles.json。");
            var initial = new Catalog(1, Guid.Empty, null, [new(Guid.Empty, "本机默认")], null);
            Save(initial);
            return initial;
        }
        var state = JsonSerializer.Deserialize<Catalog>(File.ReadAllBytes(Index));
        if (state is null || state.Version != 1 || state.Slots is null || state.Slots.Count == 0 ||
            state.Slots.Any(s => s is null || string.IsNullOrWhiteSpace(s.Name)) ||
            state.Slots.Select(s => s.Id).Distinct().Count() != state.Slots.Count ||
            !state.Slots.Any(s => s.Id == state.Active) ||
            (state.Previous is Guid prev && !state.Slots.Any(s => s.Id == prev)) ||
            (state.Pending is Handoff h && (h.Source != state.Active || h.Target == h.Source ||
              !state.Slots.Any(s => s.Id == h.Target) || h.FromMask is < 0 or > 3 || h.ToMask is < 0 or > 3)))
            throw new InvalidDataException("配置索引无效。请先检查 profiles.json。");
        bool migrated = false;
        for (int i = 0; i < state.Slots.Count; i++)
        {
            var slot = state.Slots[i];
            if (slot.Password == null && slot.ProtectedPassword != null)
            {
                state.Slots[i] = slot with { Password = ValidateLoginPassword(UnprotectLegacyPassword(slot.Id, slot.ProtectedPassword)), ProtectedPassword = null };
                migrated = true;
            }
            else if (slot.Password != null && slot.ProtectedPassword != null)
            {
                state.Slots[i] = slot with { ProtectedPassword = null };
                migrated = true;
            }
        }
        if (migrated) Save(state);
        return state;
    }

    private void Save(Catalog state)
    {
        var temp = Path.Combine(vault, "index-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(f, state);
                f.Flush(true);
            }
            File.Move(temp, Index, true);
        }
        finally { File.Delete(temp); }
    }

    public Catalog Read() { using var guard = Lock(); return Load(); }

    /// <summary>账号库目录：同步引擎按槽位、快照目录直接读写其中的会话文件。</summary>
    internal string VaultPath => vault;

    /// <summary>同步合并完成后整体写回索引；只做与 Load 相同的结构校验，不做切换状态检查。</summary>
    internal void WriteCatalog(Catalog state)
    {
        if (state is null || state.Version != 1 || state.Slots is null || state.Slots.Count == 0 ||
            state.Slots.Any(s => s is null || string.IsNullOrWhiteSpace(s.Name)))
            throw new IOException("同步结果不是可用的账号库，已放弃写入。");
        using var guard = Lock();
        Save(state);
    }

    internal PenSessionCredential? ReadSessionCredential(Guid account)
    {
        using var guard = Lock();
        var state = Load();
        var slot = state.Slots.SingleOrDefault(s => s.Id == account);
        if (slot == null) return null;
        var candidates = new List<string>();
        if (state.Active == account) candidates.Add(Path.Combine(root, SessionFiles[0]));
        if (slot.Snapshot is Guid snapshot) candidates.Add(Path.Combine(SnapshotPath(snapshot), SessionFiles[0]));
        else if (state.Active != account) candidates.Add(Path.Combine(SlotPath(account), SessionFiles[0]));
        foreach (var path in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Exists(path, false)) continue;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > 4 * 1024 * 1024) continue;
                using var json = JsonDocument.Parse(stream);
                var rootElement = json.RootElement;
                if (!rootElement.TryGetProperty("email", out var emailValue) || !rootElement.TryGetProperty("token", out var tokenValue)) continue;
                string? email = emailValue.GetString()?.Trim(), token = tokenValue.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(token)) return new(email, token);
            }
            catch (JsonException) { }
            catch (IOException) { }
        }
        return null;
    }

    internal void SetDeveloperKey(Guid account, string? key, string? organization)
    {
        using var guard = Lock();
        var catalog = Load();
        RequireReady(catalog);
        var index = catalog.Slots.FindIndex(s => s.Id == account);
        if (index < 0) throw new ArgumentException("账号不存在。");
        string? encrypted = null;
        if (key != null)
        {
            key = key.Trim();
            if (key.Length is 0 or > 4096 || key.Any(char.IsWhiteSpace) || key.Any(char.IsControl))
                throw new ArgumentException("请输入一串完整的开发者密钥。");
            var clear = Encoding.UTF8.GetBytes(key);
            try { encrypted = Convert.ToBase64String(ProtectedData.Protect(clear, account.ToByteArray(), DataProtectionScope.CurrentUser)); }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }
        catalog.Slots[index] = catalog.Slots[index] with { ProtectedKey = encrypted, KeyLabel = encrypted == null ? null : organization?.Trim() };
        Save(catalog);
    }

    internal static string ReadDeveloperKey(Slot slot)
    {
        var clear = ProtectedData.Unprotect(Convert.FromBase64String(slot.ProtectedKey ?? throw new InvalidOperationException("请先保存密钥。")),
            slot.Id.ToByteArray(), DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(clear); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    internal void SetLoginPassword(Guid account, string? password)
    {
        using var guard = Lock();
        var catalog = Load();
        RequireReady(catalog);
        var index = catalog.Slots.FindIndex(s => s.Id == account);
        if (index < 0) throw new ArgumentException("账号不存在。");
        catalog.Slots[index] = catalog.Slots[index] with { Password = ValidateLoginPassword(password), ProtectedPassword = null };
        Save(catalog);
    }

    internal static bool HasLoginPassword(Slot slot) => slot.Password != null || slot.ProtectedPassword != null;

    /// <summary>删除一个槽位：先写索引，再清理它自己的会话快照，避免留下指向空目录的记录。</summary>
    public void Delete(Guid account)
    {
        using var guard = Lock();
        var state = Load();
        RequireReady(state);
        int index = state.Slots.FindIndex(s => s.Id == account);
        if (index < 0) throw new ArgumentException("账号不存在。");
        if (account == state.Active) throw new IOException("这是当前正在使用的账号。请先切换到其他账号，再删除它。");
        var slot = state.Slots[index];
        // Pen 当前登录的可能就是这个账号（例如手动改过索引）：删掉会连同它唯一的会话副本一起消失。
        string? liveEmail = null;
        try { liveEmail = ReadLogin()?.Email; } catch (InvalidDataException) { }
        if (liveEmail != null && slot.Email != null && SameEmail(liveEmail, slot.Email))
            throw new IOException("Pen 当前登录的就是「" + slot.Name + "」。请先切换到其他账号，再删除这个槽位。");
        state.Slots.RemoveAt(index);
        Save(state with { Previous = state.Previous == account ? null : state.Previous });
        if (slot.Snapshot is Guid snapshot) TryClearOwnedDirectory(SnapshotPath(snapshot));
        TryClearOwnedDirectory(SlotPath(account));
    }

    internal static string ReadLoginPassword(Slot slot) => slot.Password ?? (slot.ProtectedPassword != null
        ? UnprotectLegacyPassword(slot.Id, slot.ProtectedPassword)
        : throw new InvalidOperationException("这个账号尚未保存登录密码。"));

    private static string? ValidateLoginPassword(string? password)
    {
        if (password == null) return null;
        if (password.Length is < 8 or > 256 || !password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit) || password.Any(char.IsControl))
            throw new ArgumentException("密码至少 8 个字符，并包含大写字母、小写字母和数字。");
        return password;
    }

    private static string UnprotectLegacyPassword(Guid account, string protectedValue)
    {
        byte[] clear = ProtectedData.Unprotect(Convert.FromBase64String(protectedValue), PasswordEntropy(account), DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(clear); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    private static byte[] PasswordEntropy(Guid account) => account.ToByteArray().Concat(Encoding.UTF8.GetBytes("pen-login-password-v1")).ToArray();

    public Slot NameSlot(string label, Guid? rename = null)
    {
        using var guard = Lock();
        var state = Load();
        RequireReady(state);
        label = label.Trim();
        if (label.Length is < 1 or > 48 || label.Any(char.IsControl)) throw new ArgumentException("请输入 1 至 48 个可见字符。");
        if (state.Slots.Any(s => s.Id != rename && s.Name.Equals(label, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("该名称已被使用。");
        var slot = new Slot(rename ?? Guid.NewGuid(), label);
        if (rename is null) state.Slots.Add(slot);
        else
        {
            int i = state.Slots.FindIndex(s => s.Id == rename);
            if (i < 0) throw new ArgumentException("配置不存在。");
            slot = state.Slots[i] with { Name = label };
            state.Slots[i] = slot;
        }
        Save(state);
        return slot;
    }

    private static void RequireReady(Catalog state)
    {
        if (state.Pending != null) throw new IOException("上次切换尚未完成，请先选择“恢复中断的切换”。");
    }

    private void RequireClosed()
    {
        if (penIsRunning()) throw new IOException("Pen 正在运行。请保存文档并完全退出 Pen，再继续切换。");
    }

    private static int Mask(string dir)
    {
        int mask = 0;
        for (int i = 0; i < SessionFiles.Length; i++)
            if (Exists(Path.Combine(dir, SessionFiles[i]), false)) mask |= 1 << i;
        return mask;
    }

    private sealed record SessionImage(string Email, Dictionary<string, byte[]> Files);
    private static bool SameEmail(string? first, string? second) => StringComparer.OrdinalIgnoreCase.Equals(first, second);
    private string SnapshotPath(Guid id) => Path.Combine(vault, "saved-" + id.ToString("N"));
    private string Scratch(bool incoming) => Path.Combine(vault, incoming ? "handoff-in" : "handoff-out");

    private SessionImage? ReadLogin()
    {
        var files = new Dictionary<string, byte[]>();
        string? email = null;
        foreach (var name in SessionFiles)
        {
            var path = Path.Combine(root, name);
            if (!Exists(path, false)) continue;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 4 * 1024 * 1024) throw new IOException("会话文件大小异常。");
            var bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
            try
            {
                using var json = JsonDocument.Parse(bytes);
                var entry = json.RootElement;
                if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("email", out var address) ||
                    address.ValueKind != JsonValueKind.String || !entry.TryGetProperty(name == SessionFiles[0] ? "token" : "licenseToken", out var auth) ||
                    auth.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(auth.GetString()))
                    throw new InvalidDataException("请先在 Pen 中完成登录。");
                var found = address.GetString()?.Trim();
                if (string.IsNullOrEmpty(found) || found.Length > 320 || found.Any(char.IsControl))
                    throw new InvalidDataException("Pen 会话中的账号信息不完整。");
                if (email != null && !SameEmail(email, found)) throw new InvalidDataException("两份会话指向不同账号，请重新登录 Pen 后记录。");
                email = found;
            }
            catch (JsonException) { throw new InvalidDataException("Pen 正在更新会话，请稍后重试。"); }
            files.Add(name, bytes);
        }
        return email == null ? null : new(email, files);
    }

    private Slot PersistLogin(Catalog state, SessionImage image, Slot slot, string name, bool activate = true)
    {
        var generation = Guid.NewGuid();
        string dir = SnapshotPath(generation);
        Directory.CreateDirectory(dir);
        foreach (var (file, bytes) in image.Files)
        {
            using var output = new FileStream(Path.Combine(dir, file), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(bytes);
            output.Flush(true);
        }
        var recorded = slot with { Name = name, Email = image.Email, Snapshot = generation };
        int index = state.Slots.FindIndex(s => s.Id == slot.Id);
        if (index < 0) state.Slots.Add(recorded); else state.Slots[index] = recorded;
        Save(activate ? state with { Active = slot.Id, Previous = state.Active == slot.Id ? state.Previous : state.Active } : state);
        if (slot.Snapshot is Guid old) TryClearOwnedDirectory(SnapshotPath(old));
        return recorded;
    }

    private static void ClearOwnedFiles(string dir)
    {
        if (!Exists(dir, true)) return;
        foreach (var name in SessionFiles)
        {
            var file = Path.Combine(dir, name);
            if (Exists(file, false)) File.Delete(file);
        }
    }

    private static void TryClearOwnedDirectory(string dir)
    {
        try { ClearOwnedFiles(dir); if (Exists(dir, true)) Directory.Delete(dir, false); }
        catch (IOException) { /* A locked obsolete copy can be retained safely. */ }
        catch (UnauthorizedAccessException) { }
    }

    public Slot RecordCurrent()
    {
        using var guard = Lock();
        var state = Load();
        RequireReady(state);
        var image = ReadLogin() ?? throw new InvalidOperationException("请先在 Pen 中登录，再点击记录当前账号。");
        var active = state.Slots.Single(s => s.Id == state.Active);
        var known = state.Slots.FirstOrDefault(s => SameEmail(s.Email, image.Email));
        var slot = known ?? (active.Snapshot == null ? active : new Slot(Guid.NewGuid(), image.Email));
        var name = slot.Id == Guid.Empty && slot.Name == "本机默认" ? image.Email : slot.Name;
        return PersistLogin(state, image, slot, name);
    }

    public Slot ImportSession(string email, string token, string? password = null)
    {
        email = email.Trim(); token = token.Trim();
        if (email.Length is < 3 or > 320 || !email.Contains('@') || email.Any(char.IsControl)) throw new ArgumentException("Pen 账号邮箱无效。");
        if (token.Length is < 8 or > 16384 || token.Any(char.IsControl)) throw new ArgumentException("Pen 会话令牌无效。");
        using var guard = Lock();
        var state = Load();
        RequireReady(state);
        var sessionBytes = JsonSerializer.SerializeToUtf8Bytes(new { email, token });
        if (penIsRunning())
        {
            var runningCurrent = state.Slots.Single(s => s.Id == state.Active);
            var runningTarget = state.Slots.FirstOrDefault(s => SameEmail(s.Email, email)) ??
                (runningCurrent.Snapshot == null && ReadLogin() == null ? runningCurrent : new Slot(Guid.NewGuid(), email));
            if (password != null) runningTarget = runningTarget with { Password = ValidateLoginPassword(password), ProtectedPassword = null };
            return PersistLogin(state, new SessionImage(email, new Dictionary<string, byte[]> { [SessionFiles[0]] = sessionBytes }),
                runningTarget, runningTarget.Id == Guid.Empty && runningTarget.Name == "本机默认" ? email : runningTarget.Name, false);
        }
        RequireClosed();
        var existing = ReadLogin();
        if (existing != null)
        {
            var active = state.Slots.Single(s => s.Id == state.Active);
            var known = state.Slots.FirstOrDefault(s => SameEmail(s.Email, existing.Email));
            var slot = known ?? (active.Snapshot == null ? active : new Slot(Guid.NewGuid(), existing.Email));
            var name = slot.Id == Guid.Empty && slot.Name == "本机默认" ? existing.Email : slot.Name;
            PersistLogin(state, existing, slot, name);
            state = Load();
        }
        Directory.CreateDirectory(root);
        string destination = Path.Combine(root, SessionFiles[0]);
        string temp = Path.Combine(root, ".session-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp, sessionBytes);
            File.Move(temp, destination, true);
            string legacy = Path.Combine(root, SessionFiles[1]);
            if (Exists(legacy, false)) File.Delete(legacy);
        }
        finally { File.Delete(temp); }
        var image = ReadLogin() ?? throw new IOException("Pen 会话写入后无法读取。");
        var current = state.Slots.Single(s => s.Id == state.Active);
        var target = state.Slots.FirstOrDefault(s => SameEmail(s.Email, email)) ??
            (current.Snapshot == null ? current : new Slot(Guid.NewGuid(), email));
        if (password != null) target = target with { Password = ValidateLoginPassword(password), ProtectedPassword = null };
        var targetName = target.Id == Guid.Empty && target.Name == "本机默认" ? email : target.Name;
        return PersistLogin(state, image, target, targetName);
    }

    private string TransferPath(Catalog state, Guid id, bool incoming) =>
        state.Slots.Single(s => s.Id == id).Snapshot.HasValue ? Scratch(incoming) : SlotPath(id);

    public void Switch(Guid target)
    {
        using var guard = Lock();
        var state = Load();
        RequireReady(state);
        if (!state.Slots.Any(s => s.Id == target)) throw new ArgumentException("找不到选中的配置。");
        if (state.Active == target) return;
        RequireClosed();
        var current = state.Slots.Single(s => s.Id == state.Active);
        var next = state.Slots.Single(s => s.Id == target);
        if (current.Snapshot.HasValue)
        {
            var live = ReadLogin();
            if (live != null && !SameEmail(current.Email, live.Email))
                throw new IOException("Pen 已登录其他账号。请先点击“记录当前账号”，再切换。");
            if (live != null) PersistLogin(state, live, current, current.Name);
            ClearOwnedFiles(Scratch(false));
        }
        var sourceDir = TransferPath(state, state.Active, false);
        var targetDir = TransferPath(state, target, true);
        if (next.Snapshot is Guid saved)
        {
            var dir = SnapshotPath(saved);
            if (!Exists(dir, true) || Mask(dir) == 0) throw new IOException("找不到保存的会话，请重新登录并记录。");
            ClearOwnedFiles(targetDir);
            Directory.CreateDirectory(targetDir);
            foreach (var name in SessionFiles)
            {
                var file = Path.Combine(dir, name);
                if (Exists(file, false)) File.Copy(file, Path.Combine(targetDir, name));
            }
        }
        foreach (string path in new[] { sourceDir, targetDir })
            if (!Exists(path, true)) Directory.CreateDirectory(path);
        if (Mask(sourceDir) != 0) throw new IOException("当前配置的存档位置已有会话文件，请先检查文件冲突。");
        var pending = new Handoff(state.Active, target, Mask(root), Mask(targetDir), false);
        Save(state with { Pending = pending });
        checkpoint?.Invoke("prepared");
        Finish(state, pending);
    }

    public void Recover()
    {
        using var guard = Lock();
        var state = Load();
        if (state.Pending != null) Finish(state, state.Pending);
    }

    private void MoveSet(string source, string destination, int mask, string stage)
    {
        if (!Exists(source, true) || !Exists(destination, true)) throw new IOException("切换所需的目录缺失。");
        for (int i = 0; i < SessionFiles.Length; i++)
        {
            RequireClosed();
            var from = Path.Combine(source, SessionFiles[i]);
            var to = Path.Combine(destination, SessionFiles[i]);
            bool atSource = Exists(from, false), atDestination = Exists(to, false);
            if ((mask & (1 << i)) == 0 && !atSource && !atDestination) continue;
            if ((mask & (1 << i)) == 0 || atSource == atDestination)
                throw new IOException("会话文件状态出现冲突，已保留现场：" + SessionFiles[i]);
            if (atSource) File.Move(from, to, false);
            checkpoint?.Invoke(stage + i);
        }
        if (Mask(source) != 0 || Mask(destination) != mask) throw new IOException("文件状态已变化，请退出 Pen 后恢复切换。");
    }

    private void Finish(Catalog state, Handoff h)
    {
        RequireClosed();
        if (!h.Loading)
        {
            MoveSet(root, TransferPath(state, h.Source, false), h.FromMask, "park");
            h = h with { Loading = true };
            Save(state with { Pending = h });
            checkpoint?.Invoke("loading");
        }
        MoveSet(TransferPath(state, h.Target, true), root, h.ToMask, "restore");
        Save(state with { Active = h.Target, Previous = h.Source, Pending = null });
        if (state.Slots.Single(s => s.Id == h.Source).Snapshot.HasValue) TryClearOwnedDirectory(Scratch(false));
    }
}
