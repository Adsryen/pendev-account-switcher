using System.Security.Cryptography;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol.Protocol;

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
    private static bool ArchiveImportRejects(ProfileStore store, byte[] content, string? passphrase)
    {
        try { AccountArchive.Import(store, content, passphrase); return false; }
        catch (InvalidDataException) { return true; }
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
            var windowFile = Path.Combine(temp.FullName, "window.json");
            var uiMcpFile = Path.Combine(temp.FullName, "ui-mcp-proxy.json");
            var uiPoolFile = Path.Combine(temp.FullName, "ui-account-pool.json");
            File.WriteAllText(uiLive, A);
            int launched = 0;
            int uiUsageCalls = 0;
            using (var form = new SwitcherForm(uiStore, () => false, () => launched++, windowPlacementFile: windowFile,
                usageLoader: (_, _) => { uiUsageCalls++; return Task.FromResult(new McpUsageDisplay(McpUsageState.Available, 2, 5)); },
                mcpProxySettingsFile: uiMcpFile, accountPoolSettingsFile: uiPoolFile, closeToTray: false))
            {
                form.Opacity = 0; form.ShowInTaskbar = false;
                form.Show(); Application.DoEvents();
                // 侧栏页面在启动后预热，切换只切可见性；等它建好再断言，避免把构造耗时算到点击上。
                var preloadDeadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < preloadDeadline && Descendants(form).OfType<WorkspacePage>().Count() < 4)
                { Application.DoEvents(); Thread.Sleep(15); }
                Check(Descendants(form).OfType<WorkspacePage>().Count() == 4 && Descendants(form).OfType<GatewayPage>().Single().Visible == false,
                    "sidebar pages preloaded");
                logs.Add("PASS all four sidebar pages are built at startup and stay hidden");
                var components = Descendants(form).ToList();
                Check(components.OfType<Button>().Count(x => x.Text == "账号库") == 1 &&
                    components.OfType<Button>().All(x => x.Text != "已记录账号"), "single account navigation entry");
                Check(SwitcherForm.McpBadge(true, false) == "启动中" && SwitcherForm.McpBadge(false, true) == "运行中" &&
                    SwitcherForm.McpBadge(false, false) == "", "MCP sidebar badge states");
                logs.Add("PASS single account library navigation entry");
                var nav = components.OfType<Button>().Single(x => x.Text == "MCP");
                nav.PerformClick();
                var page = Descendants(form).OfType<McpPage>().Single();
                var configPreview = Descendants(page).OfType<ProductScrollTextBox>().Single(box => box.AccessibleName == "本机配置 JSON");
                Check(!configPreview.WordWrap && Descendants(configPreview).OfType<SlimScrollBar>().Count() == 2 &&
                    Descendants(configPreview).OfType<SlimScrollBar>().Any(scroll => scroll.Horizontal), "MCP config preview scrolling");
                string originalPreview = configPreview.Text;
                configPreview.Text = string.Join(Environment.NewLine, Enumerable.Range(1, 30).Select(i => $"fixture line {i:00}"));
                Application.DoEvents();
                configPreview.ApplyWheelDelta(-SystemInformation.MouseWheelScrollDelta);
                Check(configPreview.HasVerticalScrollBar && configPreview.VerticalScrollValue > 0, "product scroll text mouse wheel");
                configPreview.Text = originalPreview;
                Check(page.Visible && form.OwnedForms.Length == 0, "inline MCP page");
                var bind = Descendants(page).OfType<ProductComboBox>().Single(combo => combo.AccessibleName == "监听地址");
                var clientAddress = Descendants(page).OfType<ProductComboBox>().Single(combo => combo.AccessibleName == "客户端连接地址");
                var targetMode = Descendants(page).OfType<ProductComboBox>().Single(combo => combo.AccessibleName == "目标文件策略");
                var listenPort = Descendants(page).OfType<ProductNumericUpDown>().Single(number => number.AccessibleName == "监听端口");
                var tokenBox = Descendants(page).OfType<ProductTextBox>().Single(box => box.AccessibleName == "代理令牌");
                var targetBox = Descendants(page).OfType<ProductTextBox>().Single(box => box.AccessibleName == "固定目标文件");
                var tokenButton = Descendants(page).OfType<Button>().Single(button => button.Text == "生成令牌");
                Check(bind.DrawMode == DrawMode.OwnerDrawFixed && bind.FlatStyle == FlatStyle.Flat && !bind.IntegralHeight,
                    "product combo box chrome");
                Check(listenPort.BorderStyle == BorderStyle.FixedSingle, "product numeric input chrome");
                Check(tokenBox.TextLength == 0 &&
                    Descendants(page).OfType<Button>().Any(button => button.Text == "复制令牌") &&
                    Descendants(page).OfType<Button>().Any(button => button.Text == "显示") &&
                    Descendants(page).OfType<CheckBox>().Any(button => button.AccessibleName == "自动启动 MCP 代理"), "proxy token and auto-start controls");
                Check(Descendants(page).OfType<ProductScrollTextBox>().Any(box => box.AccessibleName == "MCP 代理调用日志") &&
                    Descendants(page).OfType<Button>().Any(button => button.Text == "清空日志"), "proxy request log controls");
                Check(targetMode.Text == "跟随 Pen 当前文档" && !targetBox.Enabled &&
                    Descendants(page).OfType<Button>().Any(button => button.Text == "复制 AI 说明"), "proxy target discovery controls");
                tokenButton.PerformClick();
                string firstToken = tokenBox.Text;
                Check(McpBridge.IsValidToken(firstToken) && McpProxySettings.Load(uiMcpFile).Token == firstToken && tokenButton.Text == "轮转令牌", "manual proxy token generation");
                tokenButton.PerformClick();
                Check(McpBridge.IsValidToken(tokenBox.Text) && tokenBox.Text != firstToken && McpProxySettings.Load(uiMcpFile).Token == tokenBox.Text,
                    "manual proxy token rotation");
                Check(bind.Text == "127.0.0.1", "default binding");
                bind.SelectedIndex = 1;
                Check(clientAddress.Items.Count >= 1 && clientAddress.Text.Contains(":17834/mcp"), "client IPv4 choices");
                clientAddress.SelectionStart = 0; clientAddress.SelectionLength = clientAddress.Text.Length; clientAddress.CollapseSelection();
                Check(clientAddress.SelectionLength == 0 && McpPage.ProxyInputAvailability(true) == (false, false, true),
                    "client address selection and running proxy availability");
                components.OfType<Button>().Single(x => x.Text == "账号库").PerformClick();
                Check(!page.Visible, "return to accounts");
                nav.PerformClick();
                Check(page.Visible && bind.Text == "0.0.0.0", "page state survives tab switch");
                var settingsNav = components.OfType<ActionButton>().Single(x => x.Text == "设置与关于");
                settingsNav.PerformClick();
                var settings = Descendants(form).OfType<SettingsPage>().Single();
                Check(form.OwnedForms.Length == 0 && settings.Visible && !page.Visible && settingsNav.SelectedTab && !settings.AutoScroll &&
                    Descendants(settings).OfType<SlimScrollBar>().Any(), "inline settings navigation");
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
                Check(Descendants(settings).OfType<LinkLabel>().Count() == 3 && Descendants(settings).Any(c => c.Text == BuildInfo.Text), "about project and version");
                logs.Add("PASS inline settings, active tab, theme previews and narrow/wide layouts");
                var registrationNav = components.OfType<ActionButton>().Single(x => x.Text == "自动注册");
                registrationNav.PerformClick();
                var registration = Descendants(form).OfType<RegistrationPage>().Single();
                Check(registration.Visible && registrationNav.SelectedTab && form.OwnedForms.Length == 0, "inline registration page");
                var registrationLog = Descendants(registration).OfType<ProductScrollTextBox>().Single(box => box.AccessibleName == "注册日志");
                Check(!registrationLog.WordWrap && Descendants(registrationLog).OfType<SlimScrollBar>().Count() == 2 &&
                    Descendants(registrationLog).OfType<SlimScrollBar>().Any(scroll => scroll.Horizontal), "registration log scrolling");
                int narrowDomainWidth = 0, wideDomainWidth = 0;
                foreach (var size in new[] { form.MinimumSize, new Size(1120, 740) })
                {
                    form.Size = size; Application.DoEvents();
                    Check(!registration.HorizontalScroll.Visible && registration.Right <= form.ClientSize.Width + 1, "registration width after resize");
                    var domainBox = Descendants(registration).OfType<ProductComboBox>().Single(c => c.AccessibleName == "邮箱域名");
                    if (size == form.MinimumSize) narrowDomainWidth = domainBox.Width; else wideDomainWidth = domainBox.Width;
                }
                var domainCombo = Descendants(registration).OfType<ProductComboBox>().Single(c => c.AccessibleName == "邮箱域名");
                domainCombo.Items.Add("a-very-long-candidate-mail-domain-for-adaptive-list.example.invalid");
                domainCombo.UpdateDropDownWidth();
                Check(Descendants(registration).OfType<Button>().Any(b => b.Text == "开始注册"), "registration start control");
                Check(Descendants(registration).OfType<CheckBox>().Any(c => c.AccessibleName == "随机邮箱后缀"), "random domain control");
                Check(Descendants(registration).OfType<ProductToggle>().Single(c => c.AccessibleName == "无头 Chrome").Checked, "headless Chrome default");
                var registrationCount = Descendants(registration).OfType<ProductStepper>().Single(c => c.AccessibleName == "注册账号数量");
                Check(registrationCount.Minimum == 1 && registrationCount.Maximum == 20, "registration account count range");
                Check(wideDomainWidth > narrowDomainWidth, $"adaptive domain field width {narrowDomainWidth}->{wideDomainWidth}");
                Check(domainCombo.DropDownWidth >= domainCombo.Width, $"adaptive domain list width {domainCombo.DropDownWidth}/{domainCombo.Width}");
                Check(Descendants(registration).OfType<ProductTextBox>().Count() >= 6, "registration text controls");
                var runningField = typeof(RegistrationPage).GetField("cancellation", BindingFlags.Instance | BindingFlags.NonPublic)!;
                using (var simulatedRegistration = new CancellationTokenSource())
                {
                    runningField.SetValue(registration, simulatedRegistration);
                    components.OfType<Button>().Single(x => x.Text == "账号库").PerformClick();
                    Check(registration.RegistrationRunning && !simulatedRegistration.IsCancellationRequested && !registration.Visible,
                        "registration continues while another tab is active");
                    registrationNav.PerformClick();
                    Check(ReferenceEquals(registration, Descendants(form).OfType<RegistrationPage>().Single()) && registration.RegistrationRunning,
                        "running registration page reused after tab switch");
                    runningField.SetValue(registration, null);
                }
                logs.Add("PASS batch count control and registration task survives tab navigation");
                components.OfType<Button>().Single(x => x.Text == "账号库").PerformClick();
                logs.Add("PASS MCP tab navigation, default loopback and persistent page state");
                var usageDeadline = DateTime.UtcNow.AddSeconds(3);
                while (DateTime.UtcNow < usageDeadline && !Descendants(form).OfType<AccountCard>().All(card => card.AccessibleDescription == "MCP 活跃日  2 / 5"))
                { Application.DoEvents(); Thread.Sleep(15); }
                var deck = Descendants(form).OfType<AccountCard>().ToList();
                Check(deck.Count == 2, "UI startup");
                Check(deck.All(card => card.AccessibleDescription == "MCP 活跃日  2 / 5"), "account card MCP usage: " + string.Join(" | ", deck.Select(card => card.AccessibleDescription)));
                var autoPool = Descendants(form).OfType<ProductToggle>().Single(toggle => toggle.AccessibleName == "MCP 用满自动切换账号");
                autoPool.Checked = true;
                Check(AccountPoolSettings.Load(uiPoolFile).AutoSwitchWhenExhausted, "account pool auto-switch setting");
                autoPool.Checked = false;
                int usageBeforeRefresh = uiUsageCalls;
                components.OfType<Button>().Single(x => x.Text == "刷新用量").PerformClick();
                Application.DoEvents();
                Check(uiUsageCalls >= usageBeforeRefresh + 2 && Descendants(form).OfType<AccountCard>().All(card => card.AccessibleDescription == "MCP 活跃日  2 / 5"),
                    "manual MCP usage refresh");
                logs.Add("PASS manual MCP usage refresh reloads visible account cards");
                var search = components.OfType<TextBox>().Single(x => x.AccessibleName == "搜索账号");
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
            var savedWindow = WindowPlacementStore.Read(windowFile) ?? throw new InvalidDataException($"window placement was not saved on close (exists={File.Exists(windowFile)}, path={windowFile})");
            Check(savedWindow is { Width: >= 750, Height: >= 500 }, "window placement dimensions");
            using (var trayForm = new SwitcherForm(uiStore, () => false, () => { },
                windowPlacementFile: Path.Combine(temp.FullName, "tray-window.json"),
                usageLoader: (_, _) => Task.FromResult(McpUsageDisplay.Unavailable),
                mcpProxySettingsFile: Path.Combine(temp.FullName, "tray-mcp-proxy.json"), closeToTray: true))
            {
                trayForm.Opacity = 0; trayForm.Show(); Application.DoEvents(); trayForm.Close(); Application.DoEvents();
                Check(trayForm.MinimizedToTray, "window close minimizes to system tray");
            }
            using (var restored = new SwitcherForm(uiStore, () => false, () => { }, windowPlacementFile: windowFile,
                usageLoader: (_, _) => Task.FromResult(McpUsageDisplay.Unavailable), mcpProxySettingsFile: uiMcpFile,
                accountPoolSettingsFile: uiPoolFile, closeToTray: false))
                Check(restored.StartPosition == FormStartPosition.Manual && restored.Bounds.Size == savedWindow.Bounds.Size, "window placement was not restored");
            var area = Screen.PrimaryScreen!.WorkingArea;
            var normalized = WindowPlacementStore.Normalize(new WindowPlacement(1, -50000, -50000, 120, 100, true), new Size(750, 500), [area], area);
            Check(normalized.Width >= 750 && normalized.Height >= 500 && area.IntersectsWith(normalized.Bounds) && normalized.Maximized, "window placement normalization");
            logs.Add("PASS window size, position and maximized state persistence with off-screen recovery");
            logs.Add("PASS close button minimizes to system tray while explicit disposal exits");
            logs.Add("PASS WinForms selection, switch-and-launch and previous-account buttons (fixture launcher)");
            var poolState = uiStore.Read();
            var poolUsage = new Dictionary<Guid, McpUsageDisplay> {
                [poolState.Active] = new(McpUsageState.Available, 5, 5),
                [uiB.Id] = new(McpUsageState.Available, 1, 5)
            };
            Check(SwitcherForm.IsExhausted(poolUsage[poolState.Active]) && SwitcherForm.SelectPoolTarget(poolState, poolUsage) == uiB.Id,
                "account pool target selection");
            Check(!SwitcherForm.HasQuota(poolUsage[poolState.Active]) && SwitcherForm.HasQuota(poolUsage[uiB.Id]) &&
                SwitcherForm.HasQuota(new(McpUsageState.Unlimited, 9, null)) && !SwitcherForm.HasQuota(new(McpUsageState.Failed, 0, null)),
                "account pool quota detection");
            AccountPoolSettings.Save(new(true), uiPoolFile);
            int poolLaunches = 0;
            using (var poolForm = new SwitcherForm(uiStore, () => false, () => poolLaunches++, closePen: () => Task.FromResult(true),
                windowPlacementFile: Path.Combine(temp.FullName, "pool-window.json"),
                usageLoader: (id, _) => Task.FromResult(id == poolState.Active
                    ? new McpUsageDisplay(McpUsageState.Available, 5, 5)
                    : new McpUsageDisplay(McpUsageState.Available, 1, 5)),
                mcpProxySettingsFile: uiMcpFile, accountPoolSettingsFile: uiPoolFile, closeToTray: false))
            {
                poolForm.Opacity = 0; poolForm.ShowInTaskbar = false; poolForm.Show();
                for (int attempt = 0; attempt < 50 && uiStore.Read().Active == poolState.Active; attempt++)
                {
                    Application.DoEvents(); Thread.Sleep(10);
                }
                Check(uiStore.Read().Active == uiB.Id && poolLaunches == 1, "automatic account pool switch");
                poolForm.Close();
            }
            AccountPoolSettings.Save(new(false), uiPoolFile);
            logs.Add("PASS account pool setting, exhausted usage detection and automatic switch");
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
            using (var window = new SwitcherForm(history, () => false, () => opens++, windowPlacementFile: Path.Combine(temp.FullName, "history-window.json"),
                usageLoader: (_, _) => Task.FromResult(new McpUsageDisplay(McpUsageState.Available, 4, 5)),
                mcpProxySettingsFile: Path.Combine(temp.FullName, "history-mcp-proxy.json"), closeToTray: false, gatewaySettingsFile: Path.Combine(temp.FullName, "history-gateway.json")))
            {
                window.Opacity = 0; window.ShowInTaskbar = false; window.Show(); Application.DoEvents();
                var controls = Descendants(window).ToList();
                controls.OfType<Button>().Single(b => b.Text == "记录当前账号").PerformClick();
                var searchBox = controls.OfType<TextBox>().Single(x => x.AccessibleName == "搜索账号");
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
            logs.Add("PASS login recording button, email search and account library switch");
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
                    new[] { "--app", "desktop", "-enable_spawn_agents", "-enable_open_canvas", "-enable_start_task" }), "desktop multi-agent args");
            }
            using (var dialog = new Form())
            {
                dialog.Controls.Add(new McpPage(() => detected, text => copied = text, Path.Combine(temp.FullName, "dialog-mcp-proxy.json")));
                dialog.Opacity = 0; dialog.ShowInTaskbar = false; dialog.Show();
                Descendants(dialog).OfType<Button>().Single(b => b.Text == "复制配置").PerformClick();
                Check(copied == detected.Json && copied == Descendants(dialog).OfType<ProductScrollTextBox>().Single(c => c.AccessibleName == "本机配置 JSON").Text, "copy differs from preview");
            }
            var missing = LocalMcpConfig.Resolve(overrideExe + ".missing", install, install);
            Check(missing.Json == null && missing.Message.Contains("PEN_MCP_EXE"), "missing override");
            using (var dialog = new McpPage(() => missing, _ => throw new Exception("unexpected copy"), Path.Combine(temp.FullName, "missing-mcp-proxy.json")))
            {
                Check(!Descendants(dialog).OfType<Button>().Single(b => b.Text == "复制配置").Enabled, "missing exe copy enabled");
            }
            Check(LocalMcpConfig.Resolve(null, install, install).Json == null, "absent install");
            var installed = Path.Combine(install, @"Programs\Pen\resources\app.asar.unpacked\out\mcp-server-windows-x64.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(installed)!);
            File.WriteAllText(installed, "fixture");
            Check(LocalMcpConfig.Resolve(null, install, install).Json != null, "standard local install");
            logs.Add("PASS MCP discovery, explicit override, JSON escaping and desktop multi-agent arguments");
            logs.Add("PASS MCP copy button matches preview; missing binary disables copy");
            var keyStore = new ProfileStore(temp.CreateSubdirectory("keys").FullName, () => false);
            var keyOwner = keyStore.NameSlot("owner");
            const string sampleKey = "pencil_cli_example_only";
            keyStore.SetDeveloperKey(keyOwner.Id, sampleKey, "test organization");
            keyStore.SetLoginPassword(keyOwner.Id, " FixturePass2468 ");
            var edited = keyStore.NameSlot("new alias", keyOwner.Id);
            Check(edited.KeyLabel == "test organization" && ProfileStore.ReadDeveloperKey(edited) == sampleKey &&
                ProfileStore.ReadLoginPassword(edited) == " FixturePass2468 ", "credentials after rename");
            using (var credentials = new DeveloperKeyDialog(keyStore, edited))
            {
                var credentialControls = Descendants(credentials).ToList();
                Check(credentialControls.OfType<Button>().Any(b => b.Text == "复制邮箱") &&
                    credentialControls.OfType<Button>().Any(b => b.Text == "复制已存密码" && b.Enabled) &&
                    credentialControls.OfType<Button>().Any(b => b.Text == "清除密码" && b.Enabled), "credential editor controls");
            }
            Check(keyStore.Read().Slots.Single(s => s.Id == Guid.Empty).ProtectedKey == null, "cross-account key");
            var index = File.ReadAllText(Path.Combine(temp.FullName, "keys", ".pendev-account-switcher", "profiles.json"));
            Check(!index.Contains(sampleKey) && index.Contains(" FixturePass2468 "), "plaintext password and encrypted developer key persistence");
            keyStore.SetDeveloperKey(keyOwner.Id, "pencil_cli_replaced", "updated");
            Check(ProfileStore.ReadDeveloperKey(keyStore.Read().Slots.Single(s => s.Id == keyOwner.Id)) == "pencil_cli_replaced", "key replacement");
            keyStore.SetDeveloperKey(keyOwner.Id, null, null);
            keyStore.SetLoginPassword(keyOwner.Id, null);
            Check(keyStore.Read().Slots.Single(s => s.Id == keyOwner.Id) is { ProtectedKey: null, Password: null, ProtectedPassword: null }, "credential removal");

            var legacyPasswordRoot = temp.CreateSubdirectory("legacy-password").FullName;
            var legacyPasswordStore = new ProfileStore(legacyPasswordRoot, () => false);
            var legacyOwner = legacyPasswordStore.NameSlot("legacy owner");
            var legacyCatalog = legacyPasswordStore.Read();
            byte[] legacyClear = Encoding.UTF8.GetBytes("LegacyPass2468");
            byte[] legacyEntropy = legacyOwner.Id.ToByteArray().Concat(Encoding.UTF8.GetBytes("pen-login-password-v1")).ToArray();
            string legacyProtected;
            try { legacyProtected = Convert.ToBase64String(ProtectedData.Protect(legacyClear, legacyEntropy, DataProtectionScope.CurrentUser)); }
            finally { CryptographicOperations.ZeroMemory(legacyClear); }
            legacyCatalog = legacyCatalog with { Slots = legacyCatalog.Slots.Select(s => s.Id == legacyOwner.Id ? s with { ProtectedPassword = legacyProtected } : s).ToList() };
            string legacyIndex = Path.Combine(legacyPasswordRoot, ".pendev-account-switcher", "profiles.json");
            File.WriteAllBytes(legacyIndex, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(legacyCatalog));
            var migratedOwner = legacyPasswordStore.Read().Slots.Single(s => s.Id == legacyOwner.Id);
            Check(migratedOwner is { Password: "LegacyPass2468", ProtectedPassword: null } && File.ReadAllText(legacyIndex).Contains("LegacyPass2468"), "legacy password migration");
            logs.Add("PASS login passwords persist as plaintext, legacy DPAPI values migrate, and developer keys remain encrypted");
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
            // 更新流程本身不联网也要能验证：状态视图、发行页地址、以及「没检查就更新」的拒绝。
            var updateRunner = new UpdateRunner();
            string updateView = System.Text.Json.JsonSerializer.Serialize(updateRunner.View());
            Expect<InvalidOperationException>(() => updateRunner.Apply(), "update before check");
            Check(updateView.Contains("\"stage\":\"idle\"", StringComparison.Ordinal) &&
                updateView.Contains("\"hasUpdate\":false", StringComparison.Ordinal) &&
                updateView.Contains("\"kind\":\"", StringComparison.Ordinal) &&
                Updates.ReleasePage(new Version(0, 2, 0)) == Updates.Repository + "/releases/tag/v0.2.0",
                "update runner state view");
            logs.Add("PASS update runner reports install kind, refuses to update before checking, and links the release page");
            Check(McpPage.ClientEndpoint("http://192.168.1.20:17834").AbsoluteUri == "http://192.168.1.20:17834/mcp" &&
                McpPage.PreferredIPv4([IPAddress.Parse("8.8.8.8"), IPAddress.Parse("192.168.1.20")]) == "192.168.1.20" &&
                IPAddress.TryParse(McpPage.DefaultIPv4(), out var detectedIPv4) && detectedIPv4.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork,
                "advertised IPv4 endpoint");
            var endpointChoices = McpPage.EndpointCandidates(
                [IPAddress.Parse("169.254.1.5"), IPAddress.Parse("10.0.0.8"), IPAddress.Parse("192.168.1.20"), IPAddress.Parse("8.8.8.8")],
                18901, IPAddress.Parse("192.168.1.20"));
            Check(endpointChoices.SequenceEqual(["http://192.168.1.20:18901/mcp", "http://10.0.0.8:18901/mcp", "http://8.8.8.8:18901/mcp"]),
                "multiple adapter IPv4 choices");
            Expect<ArgumentException>(() => McpPage.ClientEndpoint("http://0.0.0.0:17834/mcp"), "wildcard copied to client");
            Expect<ArgumentException>(() => McpPage.ClientEndpoint("http://desktop-ryen:17834/mcp"), "host alias copied to client");
            using (var proxyConfig = System.Text.Json.JsonDocument.Parse(McpPage.ProxyConfig("http://192.168.1.20:17834/mcp", "fixture-token")))
                Check(proxyConfig.RootElement.GetProperty("headers").GetProperty("Authorization").GetString() == "Bearer fixture-token", "proxy token config");
            logs.Add("PASS advertised endpoint uses IPv4, rejects aliases and includes proxy token");
            var proxySettingsFile = Path.Combine(temp.FullName, "mcp-proxy.json");
            Check(McpProxySettings.Load(proxySettingsFile) == McpProxyConfig.Default, "proxy settings defaults");
            string stableToken = McpBridge.GenerateToken();
            string targetFile = Path.Combine(temp.FullName, "fixture target.pen");
            File.WriteAllText(targetFile, "fixture");
            var savedProxy = new McpProxyConfig("0.0.0.0", 18901, "http://192.168.1.20:18901/mcp", true, stableToken, targetFile);
            McpProxySettings.Save(savedProxy, proxySettingsFile);
            Check(McpProxySettings.Load(proxySettingsFile) == savedProxy && !File.ReadAllText(proxySettingsFile).Contains(stableToken), "proxy settings and protected token round trip");
            File.WriteAllText(proxySettingsFile, System.Text.Json.JsonSerializer.Serialize(new {
                ListenAddress = "0.0.0.0", Port = 18902, ClientAddress = "http://10.0.0.8:18902/mcp", AutoStart = false
            }));
            Check(McpProxySettings.Load(proxySettingsFile) is { Port: 18902, Token: null }, "legacy proxy settings migration");
            File.WriteAllText(proxySettingsFile, "{broken");
            Check(McpProxySettings.Load(proxySettingsFile) == McpProxyConfig.Default, "proxy settings corrupt fallback");
            McpProxySettings.Save(savedProxy, proxySettingsFile);
            var missingAutoStart = LocalMcpConfig.Resolve(Path.Combine(temp.FullName, "missing-auto-start.exe"), temp.FullName, temp.FullName);
            using (var autoStartForm = new SwitcherForm(uiStore, () => false, () => { },
                windowPlacementFile: Path.Combine(temp.FullName, "auto-start-window.json"),
                usageLoader: (_, _) => Task.FromResult(McpUsageDisplay.Unavailable),
                mcpProxySettingsFile: proxySettingsFile, mcpDetect: () => missingAutoStart, closeToTray: false))
            {
                autoStartForm.Opacity = 0; autoStartForm.ShowInTaskbar = false; autoStartForm.Show(); Application.DoEvents();
                var autoPage = Descendants(autoStartForm).OfType<McpPage>().Single();
                Check(autoPage.ProxyStatus == missingAutoStart.Message, "proxy auto-start attempt");
                autoStartForm.Close();
            }
            Check(McpBridge.IsValidToken(stableToken) && McpBridge.GenerateToken() != stableToken, "proxy token generation");
            string targetUri = McpBridge.TargetFileUri(targetFile)!;
            var uriTool = new Tool
            {
                Name = "execute",
                InputSchema = JsonSerializer.SerializeToElement(new { type = "object", properties = new { uri = new { type = "string" } } })
            };
            var targetResult = McpBridge.TargetResult(targetUri);
            var spawnAgentsTool = McpBridge.SpawnAgentsTool(targetUri);
            var targetRequest = new CallToolRequestParams
            {
                Name = "execute",
                Arguments = new Dictionary<string, JsonElement>
                {
                    ["uri"] = JsonSerializer.SerializeToElement("file:///wrong.pen"),
                    [McpBridge.AgentArgumentName] = JsonSerializer.SerializeToElement("lane-2"),
                    [McpBridge.AgentNameArgument] = JsonSerializer.SerializeToElement("订单导入")
                }
            };
            AgentRoute routedAgent = McpBridge.TakeAgentRoute(targetRequest, "header-lane", "头部名称");
            var routedTool = McpBridge.AddAgentRouting(new Tool
            {
                Name = "execute",
                Description = "Run Pencil code.",
                InputSchema = uriTool.InputSchema
            });
            Check(targetUri.StartsWith("file:///", StringComparison.Ordinal) && McpBridge.ToolAcceptsUri(uriTool) &&
                McpBridge.ApplyTarget(targetRequest, uriTool, targetUri) && targetRequest.Arguments["uri"].GetString() == targetUri &&
                routedAgent == new AgentRoute("lane-2", "订单导入") && !targetRequest.Arguments.ContainsKey(McpBridge.AgentArgumentName) &&
                !targetRequest.Arguments.ContainsKey(McpBridge.AgentNameArgument) &&
                routedTool.InputSchema.GetProperty("properties").TryGetProperty(McpBridge.AgentArgumentName, out _) &&
                routedTool.InputSchema.GetProperty("properties").TryGetProperty(McpBridge.AgentNameArgument, out _) &&
                routedTool.Description!.Contains(McpBridge.AgentArgumentName, StringComparison.Ordinal) &&
                routedTool.Description.Contains(McpBridge.AgentNameArgument, StringComparison.Ordinal) &&
                McpBridge.TargetTool(targetUri).InputSchema.GetProperty("properties").TryGetProperty(McpBridge.AgentNameArgument, out _) &&
                spawnAgentsTool.Name == McpBridge.SpawnAgentsToolName &&
                spawnAgentsTool.InputSchema.GetProperty("properties").TryGetProperty("config", out var spawnConfig) &&
                spawnConfig.GetProperty("maxItems").GetInt32() == McpBridge.MaxBuiltInAgents &&
                spawnAgentsTool.Description!.Contains("多个独立指针", StringComparison.Ordinal) &&
                McpBridge.ForwardToolName(McpBridge.SpawnAgentsToolName) == "spawn_agents" &&
                McpBridge.NormalizeAgentId("lane-10") == "lane-10" && McpBridge.NormalizeAgentName("订单导入") == "订单导入" &&
                McpBridge.MaxParallelAgents == 10 &&
                McpBridge.AgentArguments(["--app", "desktop"], "订单导入").SequenceEqual(["--app", "desktop", "--agent", "订单导入"]) &&
                McpBridge.AgentArguments(LocalMcpConfig.Arguments, "订单导入").SequenceEqual(
                    ["--app", "desktop", "-enable_spawn_agents", "-enable_open_canvas", "-enable_start_task", "--agent", "订单导入"]) &&
                McpBridge.ConnectionArguments(LocalMcpConfig.Arguments, "协调器", false).SequenceEqual(LocalMcpConfig.Arguments) &&
                McpBridge.ConnectionArguments(LocalMcpConfig.Arguments, "订单导入", true).Last() == "订单导入" &&
                McpBridge.TargetTool(targetUri).Description!.Contains(targetUri, StringComparison.Ordinal) &&
                ((TextContentBlock)targetResult.Content.Single()).Text.Contains(targetUri, StringComparison.Ordinal) &&
                McpPage.TargetGuide(targetFile).Contains(McpBridge.TargetToolName, StringComparison.Ordinal) &&
                McpPage.TargetGuide(null).Contains("get_app_state", StringComparison.Ordinal) &&
                McpPage.TargetGuide(null).Contains(McpBridge.AgentArgumentName, StringComparison.Ordinal) &&
                McpPage.TargetGuide(null).Contains(McpBridge.AgentNameArgument, StringComparison.Ordinal) &&
                McpPage.TargetGuide(null).Contains(McpBridge.SpawnAgentsToolName, StringComparison.Ordinal),
                "proxy target discovery, agent routing and fixed URI guidance");
            Expect<ArgumentException>(() => McpBridge.NormalizeAgentId("lane/invalid"), "invalid proxy agent id");
            Expect<ArgumentException>(() => McpBridge.NormalizeAgentName("line\nbreak"), "invalid proxy agent name");
            Expect<InvalidOperationException>(() => McpBridge.EnsureAgentName("lane-2", "订单导入", "营养卡片"), "changed proxy agent name");
            McpBridge.EnsureAgentName("lane-2", "订单导入", "订单导入");
            var logSample = new McpProxyCall(new DateTimeOffset(2026, 12, 3, 10, 20, 30, TimeSpan.FromHours(8)), "192.168.1.20", "POST", "/mcp", 401, 17, "lane-2", "订单导入");
            Check(logSample.Display.Contains("192.168.1.20") && logSample.Display.Contains("POST") && logSample.Display.Contains("401") &&
                logSample.Display.Contains("agent=lane-2") && logSample.Display.Contains("name=订单导入") && !logSample.Display.Contains(stableToken), "proxy request log formatting");
            var localProxyAddresses = new[] { "192.168.0.36", "192.168.16.1", "172.23.64.1" };
            var displayedEndpoint = new Uri("http://192.168.16.1:17834/mcp");
            Check(McpBridge.IsAllowedHost("192.168.0.36", displayedEndpoint, localProxyAddresses) &&
                McpBridge.IsAllowedHost("172.23.64.1", displayedEndpoint, localProxyAddresses) &&
                !McpBridge.IsAllowedHost("203.0.113.20", displayedEndpoint, localProxyAddresses) &&
                McpBridge.IsAllowedOrigin("http://192.168.0.36:17834", "http", new HostString("192.168.0.36", 17834), displayedEndpoint, localProxyAddresses) &&
                !McpBridge.IsAllowedOrigin("http://203.0.113.20:17834", "http", new HostString("192.168.0.36", 17834), displayedEndpoint, localProxyAddresses),
                "proxy accepts every local IPv4 while rejecting non-local hosts and origins");
            string proxyLogDirectory = Path.Combine(temp.FullName, "proxy-logs");
            McpProxyLog.Append("[10:20:30] first", proxyLogDirectory, new DateTimeOffset(2026, 12, 2, 10, 20, 30, TimeSpan.FromHours(8)));
            string proxyLogPath = McpProxyLog.Append("[10:21:30] agent=lane-2", proxyLogDirectory,
                new DateTimeOffset(2026, 12, 2, 10, 21, 30, TimeSpan.FromHours(8)));
            Check(File.Exists(proxyLogPath) && McpProxyLog.LoadRecent(1, proxyLogDirectory).Single().Contains("agent=lane-2", StringComparison.Ordinal),
                "proxy log persistence and recent history");
            McpProxyLog.Clear(proxyLogDirectory);
            Check(!Directory.EnumerateFiles(proxyLogDirectory, "mcp-proxy-*.log").Any(), "proxy log clear");
            logs.Add("PASS MCP proxy settings, stable token, target discovery, external agent routing and built-in multi-pointer guidance");
            var registrationFile = Path.Combine(temp.FullName, "registration.json");
            var registrationConfig = new RegistrationConfig("https://mail.example.invalid/docs", "mail.example.invalid", "admin-fixture", "site-fixture", true, true, 7);
            RegistrationSettings.Save(registrationConfig, registrationFile);
            var loadedRegistration = RegistrationSettings.Load(registrationFile);
            Check(loadedRegistration.ApiBase == "https://mail.example.invalid" && loadedRegistration.Domain == "mail.example.invalid" &&
                loadedRegistration.AdminKey == "admin-fixture" && loadedRegistration.SitePassword == "site-fixture" && loadedRegistration.RandomDomain &&
                loadedRegistration.Headless && loadedRegistration.AccountCount == 7,
                "registration config round trip");
            Check(RegistrationSettings.Normalize(registrationConfig with { AccountCount = 99 }).AccountCount == 50, "registration count normalization");
            Check(!File.ReadAllText(registrationFile).Contains("admin-fixture") && !File.ReadAllText(registrationFile).Contains("site-fixture"), "registration secrets plaintext");
            logs.Add("PASS registration settings, batch count normalization and DPAPI secret storage");

            var mailHandler = new StubHandler(request =>
            {
                string path = request.RequestUri!.AbsolutePath;
                if (path == "/open_api/settings") return Json(HttpStatusCode.OK, "{\"data\":{\"defaultDomains\":[\"mail.example.invalid\"],\"domains\":[{\"name\":\"second.example.invalid\"}]}}");
                if (path == "/admin/new_address") return Json(request.Headers.Contains("x-admin-auth") ? HttpStatusCode.OK : HttpStatusCode.Unauthorized,
                    "{\"data\":{\"address\":\"pen123@mail.example.invalid\",\"jwt\":\"fixture-mail-jwt\"}}");
                if (path == "/api/parsed_mails") return Json(request.Headers.Authorization?.Scheme == "Bearer" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized,
                    "{\"data\":{\"results\":[{\"id\":\"1\",\"created_at\":\"2026-12-02T01:00:00Z\",\"subject\":\"pen.dev verification code 482731\",\"from\":\"login@pen.dev\",\"text\":\"Your verification code is 482731\"},{\"id\":\"2\",\"created_at\":\"2026-12-02T01:01:00Z\",\"subject\":\"pen.dev verification code 593842\",\"from\":\"login@pen.dev\",\"text\":\"Your verification code is 593842\"}]}}");
                return Json(HttpStatusCode.NotFound, "{}");
            });
            using (var mailHttp = new HttpClient(mailHandler))
            {
                var mailClient = new TempMailClient(mailHttp, loadedRegistration);
                var domains = mailClient.LoadDomainsAsync(CancellationToken.None).GetAwaiter().GetResult();
                var mailbox = mailClient.CreateMailboxAsync(domains[0], CancellationToken.None).GetAwaiter().GetResult();
                var messages = mailClient.GetMessagesAsync(mailbox, CancellationToken.None).GetAwaiter().GetResult();
                var ignored = new HashSet<string>(StringComparer.Ordinal) { TempMailClient.MessageKey(messages.Single(message => message.Id == "1")) };
                string newestCode = mailClient.WaitForCodeAsync(mailbox, TimeSpan.FromSeconds(1), null, CancellationToken.None, ignored).GetAwaiter().GetResult();
                Check(domains.SequenceEqual(new[] { "mail.example.invalid", "second.example.invalid" }) && mailbox.Address == "pen123@mail.example.invalid" &&
                    messages.Count == 2 && newestCode == "593842" && ignored.Contains("id:2"), "temp mail flow");
            }
            Check(TempMailHttp.IsTlsFailure(new HttpRequestException(HttpRequestError.SecureConnectionError, "tls", null, null)) &&
                !TempMailHttp.IsTlsFailure(new HttpRequestException(HttpRequestError.ConnectionError, "connect", null, null)), "temp mail TLS fallback classification");
            logs.Add("PASS Temp mail domain discovery, admin mailbox creation, Bearer inbox and code extraction");

            int authPolls = 0;
            var authHandler = new StubHandler(request =>
            {
                string path = request.RequestUri!.AbsolutePath;
                if (path.EndsWith("/device-code", StringComparison.Ordinal))
                    return Json(HttpStatusCode.OK, "{\"deviceCode\":\"device-fixture\",\"userCode\":\"ABCD-EFGH\",\"verificationUriComplete\":\"/login/device?user_code=ABCD-EFGH\",\"expiresIn\":900,\"interval\":1}");
                int poll = Interlocked.Increment(ref authPolls);
                return poll == 1
                    ? Json(HttpStatusCode.BadRequest, "{\"error\":\"authorization_pending\"}")
                    : Json(HttpStatusCode.OK, "{\"sessionToken\":\"fixture-session-token\",\"email\":\"registered@example.invalid\"}");
            });
            using (var authHttp = new HttpClient(authHandler))
            {
                var auth = new PenDeviceAuth(authHttp, PenDeviceAuth.DefaultBase, "00000000000000000000000000000000");
                var device = auth.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                string progress = "";
                var session = auth.PollTokenAsync(device, value => progress = value, CancellationToken.None).GetAwaiter().GetResult();
                Check(device.VerificationUri.AbsoluteUri == "https://www.pen.dev/login/device?user_code=ABCD-EFGH" &&
                    session.Email == "registered@example.invalid" && progress.Contains("第 1 次", StringComparison.Ordinal) &&
                    PenDeviceAuth.ComputeDeviceId("fixture-host").Length == 32, "device auth pending and completion flow");
            }
            Check(ChromeCdpClient.EmailScript("mail+test@example.invalid").Contains("input[type=submit]") &&
                ChromeCdpClient.EmailScript("mail+test@example.invalid").Contains("submit.click()") &&
                ChromeCdpClient.EmailScript("mail+test@example.invalid").Contains("InputEvent") &&
                ChromeCdpClient.DeviceAuthorizationScript(true).Contains("target.click()") &&
                ChromeCdpClient.DeviceAuthorizationScript(true).Contains("/login/device") &&
                ChromeCdpClient.IsDeviceAuthorizationComplete("/login/device", "你已登录 返回 pen.dev app，它会自动完成登录。", false) &&
                !ChromeCdpClient.IsDeviceAuthorizationComplete("/login/device", "你已登录", true) &&
                typeof(ChromeCdpClient).GetMethod("SubmitProfileAsync", BindingFlags.Instance | BindingFlags.NonPublic)?.ReturnType == typeof(Task<bool>) &&
                ChromeCdpClient.LaunchArguments(new Uri("https://www.pen.dev/login/device"), "fixture-profile", true).Contains("--headless=new") &&
                !ChromeCdpClient.LaunchArguments(new Uri("https://www.pen.dev/login/device"), "fixture-profile", false).Contains("--headless=new") &&
                ChromeCdpClient.CodeScript("482731").Contains("maxlength") && ChromeCdpClient.CodeScript("482731").Contains("482731") &&
                ChromeCdpClient.CodeEntrySwitchScript().Contains("改为输入验证码") && ChromeCdpClient.CodeEntrySwitchScript().Contains("code instead") &&
                ChromeCdpClient.LoginLinkTargetScript("https://www.pen.dev/login?magic=abc").Contains("searchParams.set") &&
                ChromeCdpClient.LoginLinkTargetScript("https://www.pen.dev/login?magic=abc").Contains("device_user_code") &&
                ChromeCdpClient.LoginLinkRejectedScript().Contains("登录链接") &&
                ChromeCdpClient.ConsentDismissScript().Contains("cookie") && ChromeCdpClient.ConsentDismissScript().Contains("拒绝") &&
                ChromeCdpClient.EmailSentScript().Contains("Check your inbox") && ChromeCdpClient.EmailSentScript().Contains("otp-code") &&
                ChromeCdpClient.CodeScript("482731").Contains("pending") && ChromeCdpClient.CodeRejectedScript().Contains("expired") && ChromeCdpClient.ResendCodeScript().Contains("重新获取") &&
                ChromeCdpClient.ProfileRequiredScript().Contains("getClientRects") && ChromeCdpClient.DeviceAuthorizationReadyScript().Contains("/login/device") &&
                ChromeCdpClient.AccountCreatedScript().Contains("pen\\.dev") && ChromeCdpClient.AccountCreatedScript().Contains("欢迎") &&
                ChromeCdpClient.ProfileFocusScript(false).Contains("InputEvent") && ChromeCdpClient.ProfileFocusScript(true).Contains("new-password") &&
                ChromeCdpClient.ProfileFieldValueScript(false, "Pen User").Contains("Pen User") &&
                ChromeCdpClient.ProfileSubmitScript("Pen User", "FixturePass2468").Contains("创建账号") &&
                ChromeCdpClient.ProfileSubmitScript("Pen User", "FixturePass2468").Contains("FixturePass2468"), "Chrome scripts");
            Check(TempMailClient.ExtractVerificationCode("Open https://www.pen.dev/api/auth/verify?token=ab123456cd&code=482731 to continue.") == "482731" &&
                TempMailClient.ExtractVerificationCode("Open https://www.pen.dev/login?token=ab123456cd to continue.") == null &&
                TempMailClient.ExtractVerificationCode("We sent a sign-in link and a 6-digit code to pen@example.invalid.\n验证码：482 731") == "482731" &&
                TempMailClient.ExtractVerificationCode("Your verification code is 593842") == "593842", "verification code extraction ignores sign-in links");
            Check(TempMailClient.ExtractLoginLink("<p>Open <a href=\"https://www.pen.dev/login?magic=abc123\">this link</a></p>") == "https://www.pen.dev/login?magic=abc123" &&
                TempMailClient.ExtractLoginLink("继续：https://www.pen.dev/login?callbackUrl=%2Fwork&token=zzz.") != null &&
                TempMailClient.ExtractLoginLink("https://www.pen.dev/unsubscribe?email=pen%40example.invalid&code=1") == null &&
                TempMailClient.ExtractLoginLink("https://www.pen.dev/login") == null &&
                TempMailClient.ExtractLoginLink("https://example.invalid/login?magic=abc") == null, "login link extraction ignores unsubscribe links");
            var generatedPassword = RegistrationPage.GeneratePassword();
            var generatedName = RegistrationPage.GenerateDisplayName();
            Check(generatedPassword.Length == 18 && generatedPassword.Any(char.IsUpper) && generatedPassword.Any(char.IsLower) && generatedPassword.Any(char.IsDigit) &&
                generatedName.StartsWith("Pen User ", StringComparison.Ordinal) && generatedName.Length == 15, "generated registration credentials");
            logs.Add("PASS Pen device authorization parsing, device ID and Chrome email/code scripts");

            int usageCalls = 0;
            string summaryQuery = "";
            var usageHandler = new StubHandler(request =>
            {
                usageCalls++;
                if (usageCalls == 1) throw new HttpRequestException(HttpRequestError.SecureConnectionError, "fixture TLS EOF", null, null);
                if (request.RequestUri!.AbsolutePath == "/user/workspaces")
                    return Json(HttpStatusCode.OK, "{\"organizations\":[{\"id\":\"org-fixture\",\"isPersonal\":true}]}");
                if (request.RequestUri!.AbsolutePath == "/usage/summary")
                {
                    summaryQuery = request.RequestUri.Query;
                    return Json(HttpStatusCode.OK, "{\"billingEnabled\":true,\"periodStart\":\"2026-12-01T00:00:00.000Z\"," +
                        "\"periodEnd\":\"2026-12-31T00:00:00.000Z\",\"resetsAt\":\"2027-01-01T00:00:00.000Z\"," +
                        "\"features\":[{\"key\":\"mcp_usage_days\",\"used\":3,\"limit\":5,\"remaining\":2,\"binary\":false}]}");
                }
                return Json(HttpStatusCode.OK, "{\"allowed\":true,\"isMetered\":true,\"limit\":5,\"remaining\":2}");
            });
            using (var usageHttp = new HttpClient(usageHandler))
            using (var usageClient = new McpUsageClient(usageHttp, "https://api.example.invalid"))
            {
                var usageResult = usageClient.LoadAsync("fixture-session-token", CancellationToken.None).GetAwaiter().GetResult();
                var unlimited = McpUsageClient.Parse("{\"isMetered\":false,\"used\":8}");
                // 重置时间只能从 /usage/summary 拿，顺带确认请求带上个人组织。
                Check(usageCalls == 4 && summaryQuery.Contains("organizationId=org-fixture", StringComparison.Ordinal) &&
                    McpUsageClient.IsTransient(new HttpRequestException(HttpRequestError.SecureConnectionError, "tls", null, null)) &&
                    usageResult is { State: McpUsageState.Available, Used: 3, Limit: 5 } &&
                    usageResult.ResetAt == new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero) &&
                    McpUsageClient.ParseResetAt("{\"resetsAt\":null}") == null &&
                    unlimited is { State: McpUsageState.Unlimited, Used: 8 }, "MCP usage parsing");
            }
            logs.Add("PASS MCP active-day usage request, TLS retry, remaining fallback, reset date and unlimited parsing");

            var importedRoot = temp.CreateSubdirectory("imported").FullName;
            File.WriteAllText(Path.Combine(importedRoot, Modern), A);
            var importedStore = new ProfileStore(importedRoot, () => false);
            var imported = importedStore.ImportSession("registered@example.invalid", "fixture-session-token", "FixturePass2468");
            string importedIndex = File.ReadAllText(Path.Combine(importedRoot, ".pendev-account-switcher", "profiles.json"));
            using (var importedJson = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(importedRoot, Modern))))
                Check(imported.Email == "registered@example.invalid" && importedStore.Read().Slots.Count == 2 &&
                    importedJson.RootElement.GetProperty("token").GetString() == "fixture-session-token" &&
                    ProfileStore.ReadLoginPassword(imported) == "FixturePass2468" && importedIndex.Contains("FixturePass2468"), "session import");
            var runningRoot = temp.CreateSubdirectory("running-import").FullName;
            File.WriteAllText(Path.Combine(runningRoot, Modern), A);
            var runningStore = new ProfileStore(runningRoot, () => true);
            var queued = runningStore.ImportSession("queued@example.invalid", "fixture-queued-token", "QueuedPass2468");
            // 注册归档后必须能在账号库里查到这条记录，光看返回值的快照不够。
            Check(File.ReadAllText(Path.Combine(runningRoot, Modern)) == A && runningStore.Read().Active == Guid.Empty && queued.Snapshot != null &&
                runningStore.Read().Slots.Any(slot => slot.Email == "queued@example.invalid") &&
                ProfileStore.ReadLoginPassword(queued) == "QueuedPass2468", "running import preserves live session");
            logs.Add("PASS imported sessions keep plaintext passwords and preserve a running Pen session");

            var deleteRoot = temp.CreateSubdirectory("delete-check").FullName;
            File.WriteAllText(Path.Combine(deleteRoot, Modern), A);
            var deleteStore = new ProfileStore(deleteRoot, () => false);
            deleteStore.RecordCurrent();
            var drop = deleteStore.ImportSession("drop@example.invalid", "fixture-drop-token", "DropPass2468");
            var keep = deleteStore.Read().Slots.Single(slot => slot.Email == "a@example.invalid");
            string keepSnapshot = Path.Combine(deleteStore.VaultPath, "saved-" + keep.Snapshot!.Value.ToString("N"));
            deleteStore.Delete(keep.Id);
            Expect<IOException>(() => deleteStore.Delete(drop.Id), "active account cannot be deleted");
            Check(deleteStore.Read().Slots.All(slot => slot.Id != keep.Id) && !Directory.Exists(keepSnapshot) &&
                deleteStore.Read().Slots.Any(slot => slot.Id == drop.Id), "account deletion");
            logs.Add("PASS account deletion removes the slot and its snapshot while protecting the active account");

            var archiveRoot = temp.CreateSubdirectory("archive-source").FullName;
            File.WriteAllText(Path.Combine(archiveRoot, Modern), A);
            var archiveStore = new ProfileStore(archiveRoot, () => false);
            archiveStore.RecordCurrent();
            var archived = archiveStore.Read().Slots.Single(slot => slot.Email == "a@example.invalid");
            archiveStore.SetDeveloperKey(archived.Id, "PEN_KEY_FIXTURE_1234", "Fixture Org");
            var portable = AccountArchive.Export(archiveStore, null, null);
            var archiveTarget = new ProfileStore(temp.CreateSubdirectory("archive-target").FullName, () => false);
            var landed = AccountArchive.Import(archiveTarget, portable.Content, null);
            var sealedFile = AccountArchive.Export(archiveStore, [archived.Id], "kite-passphrase");
            var reimported = AccountArchive.Import(archiveTarget, sealedFile.Content, "kite-passphrase");
            var restoredSlot = archiveTarget.Read().Slots.Single(slot => slot.Email == "a@example.invalid");
            Check(portable.Slots == 1 && portable.KeysDropped && landed.Added == 1 && landed.Updated == 0 &&
                ArchiveImportRejects(archiveTarget, sealedFile.Content, null) && reimported.Updated == 1 &&
                restoredSlot.ProtectedKey == null && archiveTarget.ReadSessionCredential(restoredSlot.Id)?.Token == "fixture-a",
                "account archive export and import");
            logs.Add("PASS account archive exports portable slots and merges them back by email");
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

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status) {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply(request));
    }
}
