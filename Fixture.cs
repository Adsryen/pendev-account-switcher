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
                var nav = components.OfType<Button>().Single(x => x.Text == "MCP");
                nav.PerformClick();
                var page = Descendants(form).OfType<McpPage>().Single();
                Check(page.Visible && form.OwnedForms.Length == 0, "inline MCP page");
                var bind = Descendants(page).OfType<ComboBox>().Single();
                Check(bind.Text == "127.0.0.1", "default binding");
                bind.SelectedIndex = 1;
                components.OfType<Button>().Single(x => x.Text == "全部账号").PerformClick();
                Check(!page.Visible, "return to accounts");
                nav.PerformClick();
                Check(page.Visible && bind.Text == "0.0.0.0", "page state survives tab switch");
                var settingsNav = components.OfType<ActionButton>().Single(x => x.Text == "设置与关于");
                settingsNav.PerformClick();
                var settings = Descendants(form).OfType<SettingsPage>().Single();
                Check(form.OwnedForms.Length == 0 && settings.Visible && !page.Visible && settingsNav.SelectedTab, "inline settings navigation");
                foreach (var size in new[] { form.MinimumSize, new Size(1120, 740) }) {
                    form.Size = size; Application.DoEvents();
                    Check(!settings.HorizontalScroll.Visible && settings.Right <= form.ClientSize.Width + 1, "settings width after resize");
                    var choices = Descendants(settings).OfType<ThemeTile>().ToArray();
                    Check(choices.Length == 3 && choices.All(x => x.Width >= x.U(65)) && choices.Count(x => x.Checked) == 1, "theme preview layout");
                    nav.PerformClick();
                    Check(!page.HorizontalScroll.Visible && bind.Text == "0.0.0.0", "MCP settings and width after resize");
                    settingsNav.PerformClick();
                    Check(ReferenceEquals(settings, Descendants(form).OfType<SettingsPage>().Single()), "settings page reused");
                }
                Check(Descendants(settings).OfType<LinkLabel>().Count() == 3 && Descendants(settings).Any(c => c.Text == $"v{Updates.Current}"), "about project and version");
                logs.Add("PASS inline settings, active tab, theme previews and narrow/wide layouts");
                components.OfType<Button>().Single(x => x.Text == "全部账号").PerformClick();
                logs.Add("PASS MCP tab navigation, default loopback and persistent page state");
                var deck = components.OfType<AccountCard>().ToList();
                Check(deck.Count == 2, "UI startup");
                var search = components.OfType<TextBox>().Single();
                search.Text = "missing";
                Check(!Descendants(form).OfType<AccountCard>().Any(), "search empty state");
                search.Text = "B";
                Descendants(form).OfType<AccountCard>().Single().Primary.PerformClick();
                Check(launched == 1 && uiStore.Read().Active == uiB.Id && !File.Exists(uiLive), "UI switch");
                File.WriteAllText(uiLive, B);
                components.OfType<Button>().Single(x => x.Text == "切回上一个").PerformClick();
                Check(launched == 2 && uiStore.Read().Active == Guid.Empty && File.ReadAllText(uiLive) == A, "UI rollback");
                form.Close();
            }
            logs.Add("PASS WinForms selection, switch-and-launch and previous-account buttons (fixture launcher)");
            var historyRoot = temp.CreateSubdirectory("history").FullName;
            var history = new ProfileStore(historyRoot, () => false);
            var activeFile = Path.Combine(historyRoot, Modern);
            Expect<InvalidOperationException>(() => history.RecordCurrent(), "signed-out capture");
            File.WriteAllText(activeFile, A);
            var recordedA = history.RecordCurrent();
            File.WriteAllText(activeFile, B);
            var recordedB = history.RecordCurrent();
            Check(recordedA.Id != recordedB.Id && history.Read().Previous == recordedA.Id, "distinct logins");
            Check(history.RecordCurrent().Id == recordedB.Id && history.Read().Slots.Count == 2, "duplicate history");
            logs.Add("PASS record A, then record direct login B; deduplicate by email");
            File.WriteAllText(activeFile, B.Replace("fixture-b", "refreshed-b"));
            history.Switch(recordedA.Id);
            Check(File.ReadAllText(activeFile) == A, "recorded A failed");
            new ProfileStore(historyRoot, () => false).Switch(recordedB.Id);
            Check(File.ReadAllText(activeFile).Contains("refreshed-b"), "latest B after restart");
            logs.Add("PASS recorded history survives restart and preserves refreshed login");
            File.WriteAllText(activeFile, "{broken");
            Expect<InvalidDataException>(() => history.RecordCurrent(), "invalid capture");
            Check(history.Read().Slots.Count == 2, "corrupt input damaged catalog");
            File.WriteAllText(activeFile, A);
            Expect<IOException>(() => history.Switch(recordedA.Id), "unrecorded change would overwrite history");
            history.RecordCurrent();
            File.WriteAllText(activeFile, A.Replace("a@example.invalid", "guest@example.invalid"));
            int opens = 0;
            using (var window = new SwitcherForm(history, () => false, () => opens++))
            {
                window.Opacity = 0; window.ShowInTaskbar = false; window.Show(); Application.DoEvents();
                var controls = Descendants(window).ToList();
                controls.OfType<Button>().Single(b => b.Text == "记录当前账号").PerformClick();
                var searchBox = controls.OfType<TextBox>().Single();
                searchBox.Text = "b@example";
                var match = Descendants(window).OfType<AccountCard>().Single();
                Check(match.Account.Id == recordedB.Id, "UI email search");
                match.Primary.PerformClick();
                Check(opens == 1 && history.Read().Active == recordedB.Id, "history card switch");
                window.Close();
            }
            foreach (string point in new[] { "prepared", "park0", "loading", "restore0" })
            {
                var destination = history.Read().Active == recordedA.Id ? recordedB.Id : recordedA.Id;
                var interrupted = new ProfileStore(historyRoot, () => false, step => { if (step == point) throw new IOException("simulated stop"); });
                Expect<IOException>(() => interrupted.Switch(destination), "snapshot interruption " + point);
                new ProfileStore(historyRoot, () => false).Recover();
                var expected = destination == recordedB.Id ? B.Replace("fixture-b", "refreshed-b") : A;
                Check(File.ReadAllText(activeFile) == expected && history.Read().Pending == null, "snapshot recovery " + point);
            }
            logs.Add("PASS recorded account handoff recovers at four interruption points");
            logs.Add("PASS login recording button, email search, saved account card switch");
            logs.Add("PASS malformed session and external login guards preserve history");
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
            string? copied = null;
            var install = temp.CreateSubdirectory("MCP 测试").FullName;
            var overrideExe = Path.Combine(install, "server with spaces.exe");
            File.WriteAllText(overrideExe, "fixture");
            var detected = LocalMcpConfig.Resolve(overrideExe, install, install);
            using (var info = System.Text.Json.JsonDocument.Parse(detected.Json!))
            {
                var entry = info.RootElement;
                Check(entry.GetProperty("command").GetString() == overrideExe, "override path JSON round trip");
                Check(entry.GetProperty("args").EnumerateArray().Select(s => s.GetString()).SequenceEqual(
                    new[] { "--app", "desktop" }), "desktop args");
            }
            using (var dialog = new Form())
            {
                dialog.Controls.Add(new McpPage(() => detected, text => copied = text));
                dialog.Opacity = 0; dialog.ShowInTaskbar = false; dialog.Show();
                Descendants(dialog).OfType<Button>().Single(b => b.Text == "复制配置").PerformClick();
                Check(copied == detected.Json && copied == Descendants(dialog).OfType<TextBox>().Single(c => c.AccessibleName == "本机配置 JSON").Text, "copy differs from preview");
            }
            var missing = LocalMcpConfig.Resolve(overrideExe + ".missing", install, install);
            Check(missing.Json == null && missing.Message.Contains("PEN_MCP_EXE"), "missing override");
            using (var dialog = new McpPage(() => missing, _ => throw new Exception("unexpected copy")))
            {
                Check(!Descendants(dialog).OfType<Button>().Single(b => b.Text == "复制配置").Enabled, "missing exe copy enabled");
            }
            Check(LocalMcpConfig.Resolve(null, install, install).Json == null, "absent install");
            var installed = Path.Combine(install, @"Programs\Pen\resources\app.asar.unpacked\out\mcp-server-windows-x64.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(installed)!);
            File.WriteAllText(installed, "fixture");
            Check(LocalMcpConfig.Resolve(null, install, install).Json != null, "standard local install");
            logs.Add("PASS MCP discovery, explicit override, JSON escaping and desktop arguments");
            logs.Add("PASS MCP copy button matches preview; missing binary disables copy");
            var keyStore = new ProfileStore(temp.CreateSubdirectory("keys").FullName, () => false);
            var keyOwner = keyStore.NameSlot("owner");
            const string sampleKey = "pencil_cli_example_only";
            keyStore.SetDeveloperKey(keyOwner.Id, sampleKey, "test organization");
            var edited = keyStore.NameSlot("new alias", keyOwner.Id);
            Check(edited.KeyLabel == "test organization" && ProfileStore.ReadDeveloperKey(edited) == sampleKey, "key after rename");
            Check(keyStore.Read().Slots.Single(s => s.Id == Guid.Empty).ProtectedKey == null, "cross-account key");
            var index = File.ReadAllText(Path.Combine(temp.FullName, "keys", ".pendev-account-switcher", "profiles.json"));
            Check(!index.Contains(sampleKey), "plaintext key persisted");
            keyStore.SetDeveloperKey(keyOwner.Id, "pencil_cli_replaced", "updated");
            Check(ProfileStore.ReadDeveloperKey(keyStore.Read().Slots.Single(s => s.Id == keyOwner.Id)) == "pencil_cli_replaced", "key replacement");
            keyStore.SetDeveloperKey(keyOwner.Id, null, null);
            Check(keyStore.Read().Slots.Single(s => s.Id == keyOwner.Id).ProtectedKey == null, "key removal");
            logs.Add("PASS per-profile developer key import, DPAPI at rest, rename, replace and remove");
            var themeFile = Path.Combine(temp.FullName, "appearance.json");
            Check(Appearance.ReadPreference(themeFile) == ThemeChoice.System, "default theme");
            foreach (var choice in Enum.GetValues<ThemeChoice>())
            {
                Appearance.SavePreference(themeFile, choice);
                Check(Appearance.ReadPreference(themeFile) == choice, "theme persistence");
                Check(Appearance.Resolve(choice, true) == (choice != ThemeChoice.Light) &&
                    Appearance.Resolve(choice, false) == (choice == ThemeChoice.Dark), "system theme mapping");
            }
            logs.Add("PASS settings, three theme choices, follow-system and persistence");
            var assets = new[] { new { name = "PenAccountSwitcher-0.10.0-win-x64-portable.zip" }, new { name = "PenAccountSwitcher-0.10.0-win-x64-setup.msi" } };
            var published = System.Text.Json.JsonSerializer.Serialize(new { tag_name = "v0.10.0", draft = false, prerelease = false, assets });
            var available = Updates.Parse(published)!;
            Check(available.Version > new Version(0, 2, 0) && available.Portable!.AbsolutePath.EndsWith(assets[0].name) && available.Installer!.AbsolutePath.EndsWith(assets[1].name), "release asset mapping");
            Check(Updates.Parse(published.Replace("setup.msi", "source.tar"))!.Installer == null && Updates.Parse(published.Replace("false", "true")) == null, "missing or prerelease update");
            logs.Add("PASS stable version comparison and official ZIP/MSI download selection");
            Check(McpPage.ClientEndpoint("https://pen.example.invalid:8443").AbsoluteUri == "https://pen.example.invalid:8443/mcp", "advertised endpoint");
            Expect<ArgumentException>(() => McpPage.ClientEndpoint("http://0.0.0.0:17834/mcp"), "wildcard copied to client");
            logs.Add("PASS advertised endpoint accepts mapped authority and excludes wildcard URL");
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