using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace PenAccounts;

internal sealed record Slot(Guid Id, string Name);
internal sealed record Handoff(Guid Source, Guid Target, int FromMask, int ToMask, bool Loading);
internal sealed record Catalog(int Version, Guid Active, Guid? Previous, List<Slot> Slots, Handoff? Pending);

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

    public void Switch(Guid target)
    {
        using var guard = Lock();
        var state = Load();
        RequireReady(state);
        if (!state.Slots.Any(s => s.Id == target)) throw new ArgumentException("找不到选中的配置。");
        if (state.Active == target) return;
        RequireClosed();
        var sourceDir = SlotPath(state.Active);
        var targetDir = SlotPath(target);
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
            MoveSet(root, SlotPath(h.Source), h.FromMask, "park");
            h = h with { Loading = true };
            Save(state with { Pending = h });
            checkpoint?.Invoke("loading");
        }
        MoveSet(SlotPath(h.Target), root, h.ToMask, "restore");
        Save(state with { Active = h.Target, Previous = h.Source, Pending = null });
    }
}