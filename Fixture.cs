using System.Security.Cryptography;

namespace PenAccounts;

// This entry point creates its own temporary profile root and never launches Pen.
internal static class Fixture
{
    private const string Modern = "session-desktop.json";
    private const string Legacy = "license-token.json";
    private const string A = "{\"email\":\"a@example.invalid\",\"token\":\"fixture-a\"}";
    private const string B = "{\"email\":\"b@example.invalid\",\"token\":\"fixture-b\",\"currentWorkspace\":\"B\"}";
    private static readonly string LegacyA = "{\"email\":\"a@example.invalid\",\"licenseToken\":\"fixture-old-a\"}";
    private static readonly string LegacyB = "{\"email\":\"b@example.invalid\",\"licenseToken\":\"fixture-old-b\"}";
    private static void Check(bool value, string description) { if (!value) throw new InvalidDataException(description); }
    private static void Expect<T>(Action action, string description) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new InvalidDataException(description);
    }
    internal static int Run(string report)
    {
        if (File.Exists(report)) return 2;
        var logs = new List<string>();
        var temp = Directory.CreateTempSubdirectory("pendev-fixture-");
        try
        {
            var root = temp.CreateSubdirectory("main").FullName;
            var live = Path.Combine(root, Modern);
            var old = Path.Combine(root, Legacy);
            File.WriteAllText(live, A); File.WriteAllText(old, LegacyA);
            var initial = SHA256.HashData(File.ReadAllBytes(live));
            File.WriteAllText(Path.Combine(root, "desktop-tabs.json"), "document sentinel");
            bool running = false;
            var store = new ProfileStore(root, () => running);
            var ai = store.Read().Active;
            var b = store.NameSlot("工作账号");
            Check(ai == Guid.Empty && File.ReadAllText(live) == A, "default adoption");
            logs.Add("PASS default profile adopts existing files in place");
            running = true;
            Expect<IOException>(() => store.Switch(b.Id), "running guard");
            Check(store.Read().Pending == null && File.ReadAllText(live) == A, "running leaves session intact");
            running = false;
            logs.Add("PASS running Pen blocks file switching before any move");
            store.Switch(b.Id);
            Check(!File.Exists(live) && !File.Exists(old), "new slot should be signed out");
            logs.Add("PASS fresh account has an empty session");
            File.WriteAllText(live, B); File.WriteAllText(old, LegacyB);
            store.Switch(ai);
            Check(SHA256.HashData(File.ReadAllBytes(live)).SequenceEqual(initial) && File.ReadAllText(old) == LegacyA, "restore original bytes");
            logs.Add("PASS switch back to A restores both original session files byte-for-byte");
            store.Switch(store.Read().Previous!.Value);
            Check(File.ReadAllText(live) == B && File.ReadAllText(old) == LegacyB, "restore B");
            Check(File.ReadAllText(Path.Combine(root, "desktop-tabs.json")) == "document sentinel", "tabs preserved");
            logs.Add("PASS switch to B restores its latest session and leaves document metadata intact");
            store.NameSlot("个人资料", b.Id);
            Expect<ArgumentException>(() => store.NameSlot("个人资料"), "duplicate accepted");
            Check(store.Read().Slots.Single(s => s.Id == b.Id).Name == "个人资料", "rename failed");
            logs.Add("PASS rename and duplicate checks");
            foreach (string point in new[] { "prepared", "park0", "park1", "loading", "restore0", "restore1" })
            {
                var origin = store.Read().Active;
                var dest = origin == ai ? b.Id : ai;
                var failing = new ProfileStore(root, () => false, stage => { if (stage == point) throw new IOException("simulated interruption"); });
                Expect<IOException>(() => failing.Switch(dest), point);
                Check(store.Read().Pending != null, "journal absent");
                new ProfileStore(root, () => false).Recover();
                Check(store.Read().Pending == null && store.Read().Active == dest, "recovery failed " + point);
                Check(File.ReadAllText(live) == (dest == ai ? A : B) && File.ReadAllText(old) == (dest == ai ? LegacyA : LegacyB), "content mismatch " + point);
                logs.Add("PASS interruption and restart at " + point);
            }
            var uiRoot = temp.CreateSubdirectory("ui").FullName;
            var uiStore = new ProfileStore(uiRoot, () => false);
            var uiB = uiStore.NameSlot("B");
            var uiLive = Path.Combine(uiRoot, Modern);
            File.WriteAllText(uiLive, A);
            int launched = 0;
            using (var form = new SwitcherForm(uiStore, () => false, () => launched++))
            {
                form.Opacity = 0; form.ShowInTaskbar = false;
                form.Show(); Application.DoEvents();
                var components = Descendants(form).ToList();
                var list = components.OfType<ListView>().Single();
                Check(list.Items.Count == 2, "UI startup");
                list.Items[1].Selected = true;
                components.OfType<Button>().Single(x => x.Text == "切换并启动 Pen").PerformClick();
                Check(launched == 1 && uiStore.Read().Active == uiB.Id && !File.Exists(uiLive), "UI switch");
                File.WriteAllText(uiLive, B);
                components.OfType<Button>().Single(x => x.Text == "切回上一个").PerformClick();
                Check(launched == 2 && uiStore.Read().Active == Guid.Empty && File.ReadAllText(uiLive) == A, "UI rollback");
                form.Close();
            }
            logs.Add("PASS WinForms selection, switch-and-launch and previous-account buttons (fixture launcher)");
            var legacyRoot = temp.CreateSubdirectory("legacy").FullName;
            var legacyStore = new ProfileStore(legacyRoot, () => false);
            File.WriteAllText(Path.Combine(legacyRoot, Legacy), LegacyA);
            var empty = legacyStore.NameSlot("empty");
            legacyStore.Switch(empty.Id); legacyStore.Switch(Guid.Empty);
            Check(!File.Exists(Path.Combine(legacyRoot, Modern)) && File.ReadAllText(Path.Combine(legacyRoot, Legacy)) == LegacyA, "legacy-only");
            logs.Add("PASS legacy-only profile round trip");
            var conflict = new ProfileStore(root, () => false, stage => { if (stage == "park0") throw new IOException("interrupted"); });
            var last = store.Read();
            Expect<IOException>(() => conflict.Switch(last.Previous!.Value), "expected interruption");
            File.WriteAllText(live, "conflicting writer");
            Expect<IOException>(() => store.Recover(), "overwrote conflicting file");
            Check(File.ReadAllText(live) == "conflicting writer" && store.Read().Pending != null, "conflict lost");
            logs.Add("PASS conflicting files preserved for inspection");
            logs.Add("RESULT PASS");
            return 0;
        }
        catch (Exception e) { logs.Add(e.ToString()); logs.Add("RESULT FAIL"); return 1; }
        finally
        {
            temp.Delete(true);
            using var file = new FileStream(report, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(file);
            foreach (var line in logs) writer.WriteLine(line);
        }
    }
    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var item in Descendants(child)) yield return item;
        }
    }
}