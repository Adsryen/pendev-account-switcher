using System.Drawing.Drawing2D;

namespace PenAccounts;

internal sealed class SwitcherForm : Form
{
    private readonly ProfileStore store;
    private readonly Func<bool> running;
    private readonly Action launch;
    private readonly Func<Task<bool>> closePen;
    private readonly bool closeToTray;
    private readonly NotifyIcon trayIcon;
    private readonly ContextMenuStrip trayMenu;
    private readonly Panel rail = new RoundedPanel(), main = new RoundedPanel(), cards = new RoundedPanel() { AccessibleName = "账号卡片" };
    private readonly Label title = LabelOf(24, true), subtitle = LabelOf(9), section = LabelOf(11, true), feedback = LabelOf(9),
        status = LabelOf(9), brand = LabelOf(13, true), railTitle = LabelOf(8), build = LabelOf(8), current = LabelOf(11, true), currentCaption = LabelOf(8);
    private readonly ActionButton settings = new("设置与关于", "sliders") { Fill = Look.Rail, Ink = Look.RailInk, AlignLeft = true, Stroke = null };
    private readonly RoundedPanel bar = new();
    private readonly ActionButton mcp = new("MCP", "plug") { Fill = Look.Rail, Ink = Look.RailInk, AlignLeft = true, Stroke = null };
    private readonly ActionButton registration = new("自动注册", "register") { Fill = Look.Rail, Ink = Look.RailInk, AlignLeft = true, Stroke = null };
    private readonly ActionButton gateway = new("模拟网关", "swap") { Fill = Look.Rail, Ink = Look.RailInk, AlignLeft = true, Stroke = null };
    private McpPage? mcpPage;
    private SettingsPage? settingsPage;
    private RegistrationPage? registrationPage;
    private GatewayPage? gatewayPage;
    private enum View { Accounts, Mcp, Gateway, Registration, Settings }
    private View view;
    private bool closeAfterStop;
    private bool cardsDirty = true;
    private readonly SnapshotLayer snapshot = new();
    private readonly Dictionary<View, Bitmap> snapshots = new();
    private bool? lastPenRunning;
    private bool exitRequested;
    private readonly Panel deck = new();
    private readonly SlimScrollBar scroll = new() { Visible = false };
    private readonly Label shortcut = LabelOf(8);
    private readonly Label searchHint = LabelOf(9.5f);
    private readonly ProductTextBox search = new() { PlaceholderText = "名称或邮箱", AccessibleName = "搜索账号" };
    private readonly ProductToggle autoSwitch = new() {
        Text = "MCP 用满自动切换", AccessibleName = "MCP 用满自动切换账号", MinimumSize = new Size(220, 34), Dock = DockStyle.None };
    private readonly ActionButton all = new("账号库", "users"), record = new("记录当前账号", "save"),
        refreshUsage = new("刷新用量", "refresh"), add = new("新建配置", "plus"), back = new("切回上一个", "history"), repair = new("恢复切换", "history"),
        transfer = new("迁移", "archive");
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 2200 };
    private Catalog? state;
    private bool busy, usageRefreshPending, autoSwitchInProgress;
    private Guid? autoSwitchAttemptedFor;
    private string? poolSignature;
    private readonly McpUsageClient mcpUsageClient;
    private readonly bool ownsMcpUsageClient;
    private readonly Func<Guid, CancellationToken, Task<McpUsageDisplay>> usageLoader;
    private readonly Dictionary<Guid, McpUsageDisplay> usage = [];
    private readonly Dictionary<Guid, DateTimeOffset> usageUpdated = [];
    private readonly HashSet<Guid> usageLoading = [];
    private readonly CancellationTokenSource usageCancellation = new();
    private int usageRevision;
    private static Label LabelOf(float size, bool bold = false) => new() { Font = Look.Font(size, bold), AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Look.Ink };

    private readonly string windowPlacementFile;
    private readonly string mcpProxySettingsFile;
    private readonly string accountPoolSettingsFile;
    private readonly string gatewaySettingsFile;
    private readonly string syncSettingsFile;
    private readonly Func<LocalMcpConfig> mcpDetect;

    public SwitcherForm(ProfileStore store, Func<bool> running, Action launch, Func<Task<bool>>? closePen = null, string? windowPlacementFile = null,
        McpUsageClient? mcpUsageClient = null, Func<Guid, CancellationToken, Task<McpUsageDisplay>>? usageLoader = null,
        string? mcpProxySettingsFile = null, Func<LocalMcpConfig>? mcpDetect = null, string? accountPoolSettingsFile = null, bool closeToTray = true, string? gatewaySettingsFile = null,
        string? syncSettingsFile = null)
    {
        this.store = store; this.running = running; this.launch = launch; this.closePen = closePen ?? PenClient.CloseGracefully;
        this.closeToTray = closeToTray;
        this.mcpUsageClient = mcpUsageClient ?? new McpUsageClient(); ownsMcpUsageClient = mcpUsageClient == null;
        this.usageLoader = usageLoader ?? LoadUsageAsync;
        this.windowPlacementFile = windowPlacementFile ?? WindowPlacementStore.DefaultPath;
        this.mcpProxySettingsFile = mcpProxySettingsFile ?? McpProxySettings.DefaultPath;
        this.accountPoolSettingsFile = accountPoolSettingsFile ?? AccountPoolSettings.DefaultPath;
        // 没显式指定时跟随 MCP 配置所在目录，避免测试或子进程读到真实用户的网关配置。
        this.gatewaySettingsFile = gatewaySettingsFile
            ?? (mcpProxySettingsFile == null ? GatewaySettings.DefaultPath : Path.Combine(Path.GetDirectoryName(mcpProxySettingsFile)!, "model-gateway.json"));
        // 同网关配置的处理：跟着 MCP 配置目录走，测试和子进程都不会读到真实用户的同步配置。
        this.syncSettingsFile = syncSettingsFile
            ?? (mcpProxySettingsFile == null ? SyncSettings.DefaultPath : Path.Combine(Path.GetDirectoryName(mcpProxySettingsFile)!, "webdav-sync.json"));
        this.mcpDetect = mcpDetect ?? LocalMcpConfig.Detect;
        Text = "Pen 账号切换器"; Font = Look.Font(9); StartPosition = FormStartPosition.CenterScreen; BackColor = Look.Canvas;
        AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96, 96); ClientSize = new Size(974, 600); MinimumSize = new Size(750, 500);
        WindowPlacementStore.Restore(this, this.windowPlacementFile);
        rail.BackColor = Look.Rail; main.BackColor = Look.Canvas; cards.BackColor = Look.Canvas; bar.BackColor = Look.Canvas;
        brand.Text = "Pen / 账号库"; brand.ForeColor = Look.RailInk;
        build.Text = BuildInfo.Text; build.ForeColor = Look.RailMuted;
        railTitle.Text = "工作区"; railTitle.ForeColor = Look.RailMuted;
        currentCaption.Text = "当前配置"; currentCaption.ForeColor = railTitle.ForeColor; current.ForeColor = Look.RailInk;
        foreach (var button in new[] { all, back }) { button.AlignLeft = true; button.Stroke = null; }
        back.Fill = Look.Rail; back.Ink = Look.RailInk;
        record.Fill = Look.Purple; record.Stroke = null; record.Ink = Color.White;
        subtitle.ForeColor = Look.Muted; status.ForeColor = Look.Muted; feedback.ForeColor = Look.Muted;
        status.TextAlign = ContentAlignment.MiddleRight; search.Font = Look.Font(10); search.BackColor = Color.White;
        rail.Controls.AddRange([brand, build, railTitle, all, gateway, mcp, registration, settings, currentCaption, current, back]);
        main.Controls.AddRange([title, subtitle, refreshUsage, record, bar, section, autoSwitch, add, transfer, cards, feedback, status, repair]);
        shortcut.Text = "Ctrl + F"; shortcut.ForeColor = Look.Muted; shortcut.BackColor = Color.White;
        searchHint.Text = "搜索"; searchHint.ForeColor = Look.Muted; searchHint.BackColor = Color.White;
        shortcut.Click += (_, _) => search.Focus(); searchHint.Click += (_, _) => search.Focus();
        bar.Controls.AddRange([searchHint, search, shortcut]);
        cards.Controls.AddRange([deck,scroll]);
        scroll.ValueChanged += (_,_) => deck.Top = -scroll.Value;
        cards.MouseWheel += ScrollCards; deck.MouseWheel += ScrollCards; Controls.AddRange([rail, main]);
        rail.Paint += (_, e) => PaintRail(e.Graphics);
        bar.Paint += (_, e) => { var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; var b = bar.ClientRectangle; b.Inflate(-1, -1); Look.Surface(g, b, bar.U(9), Color.White, search.Focused ? Look.Purple : Look.Edge); Look.Glyph(g, "search", bar.R(14, 11, 18, 18), Look.Muted); };
        all.Click += (_, _) => Navigate(View.Accounts);
        settings.Click += (_, _) => Navigate(View.Settings);
        mcp.Click += (_, _) => Navigate(View.Mcp);
        gateway.Click += (_, _) => Navigate(View.Gateway);
        registration.Click += (_, _) => Navigate(View.Registration);
        search.TextChanged += (_,_) => RenderCards();
        search.GotFocus += (_,_) => bar.Invalidate();
        search.LostFocus += (_,_) => bar.Invalidate();
        add.Click += (_, _) => EditName(null); record.Click += (_, _) => Record(); refreshUsage.Click += (_, _) => RefreshAllUsage();
        transfer.Click += (_, _) => ShowTransfer(null);
        autoSwitch.Checked = AccountPoolSettings.Load(this.accountPoolSettingsFile).AutoSwitchWhenExhausted;
        autoSwitch.CheckedChanged += (_, _) => UpdateAutoSwitch();
        back.Click += async (_, _) => await SwitchSelected(state?.Previous);
        repair.Click += async (_, _) => await SwitchSelected(null, true);
        clock.Tick += (_, _) => {
            bool nowRunning = running();
            if (lastPenRunning != nowRunning) { lastPenRunning = nowRunning; UpdateState(); }
            QueueUsage(autoSwitch.Checked && state != null ? state.Slots : deck.Controls.OfType<AccountCard>().Select(card => card.Account));
            EvaluateAutoSwitch();
        };
        Shown += async (_, _) => {
            Appearance.Apply(this); clock.Start();
            if (McpProxySettings.Load(this.mcpProxySettingsFile).AutoStart)
            {
                SetMcpBadge(true, false);
                var page = EnsureMcpPage();
                await page.StartAutomatically();
                SetMcpBadge(false, page.ProxyRunning);
            }
            if (GatewaySettings.Load(this.gatewaySettingsFile).AutoStart)
            {
                if (gatewayPage == null) gatewayPage = Mount(new GatewayPage(Clipboard.SetText, this.gatewaySettingsFile, mcpProxySettingsFile));
                await gatewayPage.AutoStartAsync();
                SetGatewayBadge(gatewayPage.Running);
            }
        };
        using (var resource = typeof(SwitcherForm).Assembly.GetManifestResourceStream("PenAccounts.pen.ico")!)
        using (var icon = new Icon(resource)) Icon = (Icon)icon.Clone();
        trayMenu = new ContextMenuStrip();
        var restoreFromTray = new ToolStripMenuItem("打开 Pen 账号切换器");
        var exitFromTray = new ToolStripMenuItem("退出");
        trayMenu.Items.AddRange([restoreFromTray, new ToolStripSeparator(), exitFromTray]);
        trayIcon = new NotifyIcon { Icon = (Icon)Icon.Clone(), Text = "Pen 账号切换器", ContextMenuStrip = trayMenu, Visible = false };
        restoreFromTray.Click += (_, _) => RestoreFromTray();
        trayIcon.DoubleClick += (_, _) => RestoreFromTray();
        exitFromTray.Click += (_, _) => { exitRequested = true; Close(); };
        FormClosed += (_, _) => {
            trayIcon.Visible = false; trayIcon.Dispose(); trayMenu.Dispose();
            clock.Dispose(); usageCancellation.Cancel(); usageCancellation.Dispose(); if (ownsMcpUsageClient) this.mcpUsageClient.Dispose();
        };
        FormClosing += (_, e) => {
            if (e.CloseReason == CloseReason.UserClosing && closeToTray && !exitRequested)
            {
                e.Cancel = true; HideToTray(); return;
            }
            if (busy && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true; exitRequested = false; trayIcon.Visible = closeToTray;
            }
        };
        FormClosing += async (_, e) => {
            if (e.Cancel || closeAfterStop || (mcpPage?.NeedsShutdown != true && registrationPage?.NeedsShutdown != true && gatewayPage?.NeedsShutdown != true)) return;
            e.Cancel = true;
            if (!Enabled) return;
            Enabled = false;
            try
            {
                if (mcpPage?.NeedsShutdown == true) await mcpPage.Shutdown();
                if (registrationPage?.NeedsShutdown == true) await registrationPage.Shutdown();
                if (gatewayPage?.NeedsShutdown == true) await gatewayPage.Shutdown();
            }
            finally { closeAfterStop = true; BeginInvoke(Close); }
        };
        Resize += (_, _) => Arrange(); ResizeEnd += (_, _) => SaveWindowPlacement();
        FormClosing += (_, e) => {
            if (e.Cancel) return;
            SaveWindowPlacement();
            try { gatewayPage?.Persist(); settingsPage?.Persist(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException) { }
        };
        DpiChanged += (_, _) => BeginInvoke(Arrange); cards.SizeChanged += (_, _) => PositionCards();
        KeyPreview = true; KeyDown += (_, e) => { if (main.Visible && e.Control && e.KeyCode == Keys.F) { search.Focus(); search.SelectAll(); e.SuppressKeyPress = true; } };
        Arrange();
        // 侧栏页面在这里一次建好：切换只切 Visible，不再有首次点击的构造延迟。
        EnsureMcpPage();
        gatewayPage = Mount(new GatewayPage(Clipboard.SetText, this.gatewaySettingsFile, mcpProxySettingsFile));
        gatewayPage.RunningChanged += SetGatewayBadge;
        settingsPage = Mount(new SettingsPage(store, Reload, syncSettingsFile));
        registrationPage = Mount(new RegistrationPage(store, running, Reload));
        mcpPage?.LoadContent();
        // 句柄与首绘一次性做完：之后切页只改可见性，不再创建控件、不再首绘。
        CreateControl();
        gatewayPage?.CreateControl(); mcpPage?.CreateControl(); settingsPage?.CreateControl(); registrationPage?.CreateControl();
        // 首帧内容一起前置：先读账号库、先渲染卡片，窗口出现时就是完整的，不再"先空壳后填充"。
        Reload();
        Arrange();
        Controls.Add(snapshot); snapshot.Bounds = main.Bounds; snapshot.BringToFront();
        CaptureSnapshots();
    }
    /// <summary>在窗口出现前把四个页面各画一遍存成位图，切页时先贴这张图。</summary>
    private void CaptureSnapshots()
    {
        var pages = new (View View, WorkspacePage? Page)[]
        {
            (View.Mcp, mcpPage), (View.Gateway, gatewayPage),
            (View.Registration, registrationPage), (View.Settings, settingsPage)
        };
        foreach (var (view, page) in pages)
        {
            if (page == null || page.Width < 2 || page.Height < 2) continue;
            try
            {
                page.Visible = true;
                page.Update();
                var image = new Bitmap(page.Width, page.Height);
                page.DrawToBitmap(image, new Rectangle(0, 0, page.Width, page.Height));
                snapshots[view] = image;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException) { }
            finally { page.Visible = false; }
        }
        snapshot.Visible = false;
    }

    private void HideToTray()
    {
        SaveWindowPlacement();
        ShowInTaskbar = false;
        trayIcon.Visible = true;
        Hide();
    }
    private void RestoreFromTray()
    {
        trayIcon.Visible = false;
        ShowInTaskbar = true;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }
    internal bool MinimizedToTray => trayIcon.Visible && !Visible && !ShowInTaskbar;
    private void SaveWindowPlacement()
    {
        try { WindowPlacementStore.Save(this, windowPlacementFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    private void UpdateNavigation()
    {
        foreach (var (button, selected) in new[] { (mcp, view == View.Mcp), (gateway, view == View.Gateway), (registration, view == View.Registration), (settings, view == View.Settings), (all, view == View.Accounts) })
        {
            button.SelectedTab = selected;
            button.Fill = selected ? Look.RailSelected : Look.Rail;
            button.Ink = selected ? Look.Purple : Look.RailInk;
            button.Invalidate();
        }
    }
    private void PaintRail(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Look.Surface(g, rail.R(19, 27, 34, 34), rail.U(9), Look.Purple);
        Look.Glyph(g, "pen", rail.R(26, 34, 20, 20), Color.White);
        using var line = new Pen(Appearance.Fill(Look.RailLine));
        g.DrawLine(line, rail.U(18), rail.Height - rail.U(135), rail.Width - rail.U(18), rail.Height - rail.U(135));
    }
    private void Arrange()
    {
        int w = this.LogicalWidth(), h = this.LogicalHeight(), rw = w < 850 ? 168 : 193;
        rail.Bounds = this.R(0, 0, rw, h); main.Bounds = this.R(rw, 0, w - rw, h);
        brand.Text = rw < 180 ? "Pen" : "Pen 账号库"; brand.Bounds = rail.R(64, 20, rw - 67, 34); build.Bounds = rail.R(64, 56, rw - 67, 18); railTitle.Bounds = rail.R(21, 95, 100, 20);
        all.Bounds = rail.R(12, 116, rw - 24, 37);
        gateway.Bounds = rail.R(12, 156, rw - 24, 37);
        mcp.Bounds = rail.R(12, 196, rw - 24, 37);
        registration.Bounds = rail.R(12, 236, rw - 24, 37);
        settings.Bounds = rail.R(12, 276, rw - 24, 37);
        if (mcpPage != null) mcpPage.Bounds = main.Bounds;
        if (gatewayPage != null) gatewayPage.Bounds = main.Bounds;
        if (registrationPage != null) registrationPage.Bounds = main.Bounds;
        if (settingsPage != null) settingsPage.Bounds = main.Bounds;
        snapshot.Bounds = main.Bounds; snapshot.BringToFront();
        currentCaption.Bounds = rail.R(22, h - 125, rw - 40, 19); current.Bounds = rail.R(22, h - 102, rw - 42, 31); back.Bounds = rail.R(10, h - 57, rw - 20, 38);
        int mw = w - rw, pad = 26, inner = mw - pad * 2;
        title.Bounds = main.R(pad, 18, inner - 264, 46); subtitle.Bounds = main.R(pad, 67, inner, 23);
        refreshUsage.Bounds = main.R(mw - pad - 258, 28, 111, 38);
        record.Bounds = main.R(mw - pad - 139, 28, 139, 38);
        bar.Bounds = main.R(pad, 112, inner - 236, 40);
        search.SetBounds(bar.U(83), Math.Max(1, (bar.Height - search.PreferredHeight) / 2), Math.Max(1, bar.Width - bar.U(150)), search.PreferredHeight);
        searchHint.Bounds = bar.R(42, 2, 37, 36); shortcut.Bounds = bar.R(bar.LogicalWidth() - 55, 2, 48, 36);
        transfer.Bounds = main.R(mw - pad - 225, 112, 100, 40);
        add.Bounds = repair.Bounds = main.R(mw - pad - 114, 112, 114, 40);
        section.Bounds = main.R(pad, 170, Math.Max(1, inner - 230), 30);
        autoSwitch.Bounds = main.R(mw - pad - 220, 168, 220, 34);
        cards.Bounds = main.R(pad, 209, inner, Math.Max(42, h - 259));
        feedback.Bounds = main.R(pad, h - 43, inner - 144, 33); status.Bounds = main.R(mw - pad - 137, h - 43, 137, 33);
        rail.Invalidate(); PositionCards();
    }
    private void Navigate(View next)
    {
        view = next;
        if (next == View.Mcp) EnsureMcpPage();
        if (next == View.Gateway && gatewayPage == null) gatewayPage = Mount(new GatewayPage(Clipboard.SetText, this.gatewaySettingsFile, mcpProxySettingsFile));
        if (next == View.Registration && registrationPage == null) registrationPage = Mount(new RegistrationPage(store, running, Reload));
        if (next == View.Settings && settingsPage == null) settingsPage = Mount(new SettingsPage(store, Reload, syncSettingsFile));
        // 切页期间冻结重绘：布局与控件全部就位后一次性刷出，避免分块出现。
        WorkspacePage? target = next switch
        {
            View.Mcp => mcpPage,
            View.Gateway => gatewayPage,
            View.Registration => registrationPage,
            View.Settings => settingsPage,
            _ => null
        };
        bool frozen = target != null && !target.Visible;
        bool showSnapshot = frozen && snapshots.TryGetValue(next, out _);
        if (showSnapshot)
        {
            snapshot.Image = snapshots[next];
            snapshot.Bounds = main.Bounds;
            snapshot.Visible = true;
            snapshot.BringToFront();
            snapshot.Update();
        }
        if (frozen) target!.FreezeRedraw();
        try
        {
            main.Visible = next == View.Accounts;
            if (mcpPage != null) mcpPage.Visible = next == View.Mcp;
            if (next == View.Mcp) mcpPage?.LoadContent();
            if (gatewayPage != null) gatewayPage.Visible = next == View.Gateway;
            if (registrationPage != null) registrationPage.Visible = next == View.Registration;
            if (settingsPage != null) settingsPage.Visible = next == View.Settings;
        }
        finally
        {
            if (frozen) target!.ThawRedraw();
            if (showSnapshot) snapshot.Visible = false;
        }
        if (main.Visible && cardsDirty) RenderCards();
        UpdateNavigation();
    }
    private McpPage EnsureMcpPage()
    {
        if (mcpPage != null) return mcpPage;
        mcpPage = Mount(new McpPage(mcpDetect, Clipboard.SetText, mcpProxySettingsFile));
        mcpPage.ProxyRunningChanged += running => SetMcpBadge(false, running);
        return mcpPage;
    }
    private void SetGatewayBadge(bool running)
    {
        gateway.BadgeText = running ? "运行中" : "";
        gateway.AccessibleDescription = running ? "模拟网关运行中" : "模拟网关已停止";
    }
    private void SetMcpBadge(bool starting, bool running)
    {
        mcp.BadgeText = McpBadge(starting, running);
        mcp.AccessibleDescription = running ? "MCP 代理运行中" : starting ? "MCP 代理正在启动" : "MCP 代理已停止";
    }
    internal static string McpBadge(bool starting, bool running) => running ? "运行中" : starting ? "启动中" : "";
    private T Mount<T>(T page) where T : WorkspacePage
    {
        page.Visible = false; Controls.Add(page); page.Bounds = main.Bounds; Appearance.Apply(page);
        return page;
    }
    private void PositionCards()
    {
        int contentWidth = cards.LogicalWidth() - 2;
        if (contentWidth < 1 || cards.Height < 1) return;
        bool empty = deck.Controls.Count == 0 || deck.Controls[0] is not AccountCard;
        const int itemHeight = 148, gap = 15;
        int HeightFor(int columns) => empty ? 115 : (deck.Controls.Count + columns - 1) / columns * (itemHeight + gap) - gap;
        int ColumnCount() => contentWidth >= 515 ? 2 : 1;
        int columns = ColumnCount();
        bool overflow = HeightFor(columns) > cards.LogicalHeight();
        if (overflow) contentWidth -= 16;
        columns = ColumnCount();
        int height = HeightFor(columns);
        int width = (contentWidth - (columns - 1) * 14) / columns;
        scroll.Visible = overflow;
        scroll.Bounds = new Rectangle(cards.Width - cards.U(11), cards.U(4), cards.U(9), Math.Max(1, cards.Height - cards.U(8)));
        scroll.LargeChange = cards.Height;
        scroll.Maximum = Math.Max(0, cards.U(height) - cards.Height);
        scroll.Value = overflow ? Math.Min(scroll.Value, scroll.Maximum) : 0;
        deck.SetBounds(0, -scroll.Value, cards.U(contentWidth), Math.Max(cards.Height, cards.U(height)));
        for (int i = 0; i < deck.Controls.Count; i++)
            deck.Controls[i].Bounds = empty ? cards.R(0, 0, contentWidth, 115) : cards.R(i % columns * (width + 14), i / columns * (itemHeight + gap), width, itemHeight);
    }
    private void ScrollCards(object? sender, MouseEventArgs e)
    {
        if (!scroll.Visible) return;
        scroll.Value = Math.Clamp(scroll.Value - Math.Sign(e.Delta) * cards.U(54), 0, scroll.Maximum);
        if (e is HandledMouseEventArgs wheel) wheel.Handled = true;
    }
    private void RevealCard(AccountCard card)
    {
        int offset = scroll.Value;
        if (card.Top < offset) offset = card.Top;
        else if (card.Bottom > offset + cards.Height) offset = card.Bottom - cards.Height;
        scroll.Value = Math.Clamp(offset, 0, scroll.Maximum);
    }
    private void RenderCards()
    {
        cardsDirty = false;
        deck.SuspendLayout(); scroll.Value = 0;

        try
        {
            while (deck.Controls.Count > 0) deck.Controls[0].Dispose();
            title.Text = "账号库";
            subtitle.Text = "管理本地配置与已保存会话，并查看每个账号的 MCP 用量。";
            UpdateNavigation();
            if (state == null) return;
            current.Text = state.Pending != null ? "等待恢复" : state.Slots.First(s => s.Id == state.Active).Name;
            string query = search.Text.Trim();
            var found = state.Slots.Where(s => s.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                (s.Email?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                .OrderByDescending(s => s.Id == state.Active).ThenByDescending(s => s.Id == state.Previous).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            section.Text = (query.Length > 0 ? "搜索结果" : "账号") + "  ·  " + found.Count;
            foreach (var slot in found)
            {
                bool active = slot.Id == state.Active;
                var initialUsage = usage.TryGetValue(slot.Id, out var knownUsage) ? knownUsage :
                    (slot.Email != null || slot.Snapshot.HasValue || active ? McpUsageDisplay.Loading : McpUsageDisplay.Unavailable);
                var card = new AccountCard(slot, active, slot.Id == state.Previous,
                    async () => { if (active) { try { launch(); } catch (Exception e) { ShowFailure(e); } } else await SwitchSelected(slot.Id); }, () => EditName(slot), false);
                card.SetUsage(initialUsage);
                card.MouseWheel += ScrollCards;
                foreach (Control action in card.Controls) action.Enter += (_,_) => RevealCard(card);
                deck.Controls.Add(card);
            }
            if (found.Count == 0) deck.Controls.Add(new EmptyAccounts(query.Length > 0));
            PositionCards();
            QueueUsage(autoSwitch.Checked ? state.Slots : found);
        }
        finally { Appearance.Apply(deck); deck.ResumeLayout(); }
        UpdateState();
    }

    private void QueueUsage(IEnumerable<Slot> slots)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var slot in slots)
        {
            TimeSpan lifetime = usage.TryGetValue(slot.Id, out var current) ? current.State switch
            {
                McpUsageState.Failed => TimeSpan.FromSeconds(15),
                McpUsageState.Unavailable => TimeSpan.FromMinutes(1),
                _ => TimeSpan.FromMinutes(5)
            } : TimeSpan.Zero;
            if (usageLoading.Contains(slot.Id) || usageUpdated.TryGetValue(slot.Id, out var updated) && now - updated < lifetime) continue;
            usageLoading.Add(slot.Id);
            bool hasValue = usage.TryGetValue(slot.Id, out var shown) && shown.State != McpUsageState.Loading;
            usage[slot.Id] = McpUsageDisplay.Loading;
            if (!hasValue) deck.Controls.OfType<AccountCard>().FirstOrDefault(item => item.Account.Id == slot.Id)?.SetUsage(McpUsageDisplay.Loading);
            _ = RefreshUsageAsync(slot.Id, usageRevision);
        }
        if (usageRefreshPending && usageLoading.Count == 0) usageRefreshPending = false;
        UpdateState();
    }

    private void RefreshAllUsage()
    {
        if (state == null || busy || usageRefreshPending) return;
        usageRefreshPending = true;
        autoSwitchAttemptedFor = null;
        usageRevision++;
        usage.Clear(); usageUpdated.Clear(); usageLoading.Clear();
        var visible = state.Slots.ToList();
        foreach (var card in deck.Controls.OfType<AccountCard>()) card.SetUsage(McpUsageDisplay.Loading);
        feedback.ForeColor = Look.Muted; feedback.Text = "正在重新读取 MCP 用量…";
        QueueUsage(visible);
    }

    private async Task RefreshUsageAsync(Guid account, int revision)
    {
        McpUsageDisplay result;
        try { result = await usageLoader(account, usageCancellation.Token); }
        catch (OperationCanceledException) when (usageCancellation.IsCancellationRequested) { return; }
        catch (Exception e) { result = McpUsageDisplay.Failed(e.Message); }
        if (revision != usageRevision || IsDisposed || Disposing) return;
        void Apply()
        {
            usageLoading.Remove(account); usage[account] = result; usageUpdated[account] = DateTimeOffset.UtcNow;
            // 又出现有额度的账号（例如刚注册完、或周期重置）：允许自动切换再扫一遍号池。
            if (HasQuota(result)) autoSwitchAttemptedFor = null;
            deck.Controls.OfType<AccountCard>().FirstOrDefault(card => card.Account.Id == account)?.SetUsage(result);
            if (usageRefreshPending && usageLoading.Count == 0)
            {
                usageRefreshPending = false;
                bool failed = usage.Values.Any(value => value.State == McpUsageState.Failed);
                feedback.ForeColor = failed ? Appearance.Ink(Color.Firebrick) : Appearance.Ink(Look.Green);
                feedback.Text = failed ? "MCP 用量刷新完成，部分账号仍读取失败。" : "MCP 用量已刷新。";
            }
            EvaluateAutoSwitch();
            UpdateState();
        }
        if (InvokeRequired) BeginInvoke(Apply); else Apply();
    }

    private async Task<McpUsageDisplay> LoadUsageAsync(Guid account, CancellationToken cancellationToken)
    {
        var credential = store.ReadSessionCredential(account);
        return credential == null ? McpUsageDisplay.Unavailable : await mcpUsageClient.LoadAsync(credential.Token, cancellationToken);
    }

    private void UpdateAutoSwitch()
    {
        try { AccountPoolSettings.Save(new(autoSwitch.Checked), accountPoolSettingsFile); }
        catch (Exception e) { ShowFailure(e); autoSwitch.Checked = false; return; }
        autoSwitchAttemptedFor = null;
        if (autoSwitch.Checked)
        {
            feedback.ForeColor = Appearance.Ink(Look.Green);
            feedback.Text = "号池自动轮换已开启，正在刷新全部账号用量。";
            RefreshAllUsage();
        }
        else
        {
            feedback.ForeColor = Look.Muted;
            feedback.Text = "号池自动轮换已关闭。";
        }
    }

    private void EvaluateAutoSwitch()
    {
        if (!autoSwitch.Checked || autoSwitchInProgress || busy || state?.Pending != null || registrationPage?.RegistrationRunning == true) return;
        var active = state!.Slots.Single(slot => slot.Id == state.Active);
        if (!usage.TryGetValue(active.Id, out var activeUsage) || !IsExhausted(activeUsage) || autoSwitchAttemptedFor == active.Id) return;
        Guid? target = SelectPoolTarget(state, usage);
        if (target.HasValue)
        {
            autoSwitchAttemptedFor = active.Id;
            _ = AutoSwitchAsync(target.Value);
            return;
        }
        bool waiting = state.Slots.Any(slot => slot.Id != state.Active &&
            (!usage.TryGetValue(slot.Id, out var candidate) || candidate.State == McpUsageState.Loading));
        if (waiting)
        {
            // 用量还在读（刚注册的账号也会走这里）：别停在「暂无可用账号」上。
            feedback.ForeColor = Look.Muted;
            feedback.Text = "号池里有账号正在读取 MCP 用量，读完后会自动切换。";
            return;
        }
        autoSwitchAttemptedFor = active.Id;
        feedback.ForeColor = Appearance.Ink(Color.FromArgb(178, 82, 64));
        feedback.Text = "当前账号 MCP 天数已用满，号池中暂无可用账号。";
    }

    private async Task AutoSwitchAsync(Guid target)
    {
        if (state == null || busy || autoSwitchInProgress) return;
        string targetName = state.Slots.Single(slot => slot.Id == target).Name;
        autoSwitchInProgress = true; busy = true; UpdateState();
        try
        {
            feedback.ForeColor = Look.Muted;
            feedback.Text = $"当前账号 MCP 天数已用满，正在切换到 {targetName}…";
            if (running())
            {
                status.Text = "正在等待 Pen 退出…";
                if (!await closePen()) throw new IOException("Pen 仍在运行，请处理未保存内容后手动刷新 MCP 用量。");
            }
            store.Switch(target);
            try { launch(); }
            catch (Exception e) { throw new IOException("账号已切换，启动 Pen 失败：" + e.Message, e); }
            feedback.ForeColor = Appearance.Ink(Look.Green);
            feedback.Text = $"MCP 天数已用满，已自动切换到 {targetName}。";
        }
        catch (Exception e) { ShowFailure(e); }
        finally
        {
            autoSwitchInProgress = false; busy = false; Reload();
        }
    }

    internal static bool IsExhausted(McpUsageDisplay value) =>
        value.State == McpUsageState.Available && value.Limit is int limit && value.Used >= limit;

    /// <summary>这个账号还有额度（无限量，或活跃日没到上限）。</summary>
    internal static bool HasQuota(McpUsageDisplay value) =>
        value.State == McpUsageState.Unlimited ||
        value.State == McpUsageState.Available && value.Limit is int limit && value.Used < limit;

    internal static Guid? SelectPoolTarget(Catalog state, IReadOnlyDictionary<Guid, McpUsageDisplay> usage)
    {
        int activeIndex = state.Slots.FindIndex(slot => slot.Id == state.Active);
        for (int offset = 1; offset < state.Slots.Count; offset++)
        {
            var slot = state.Slots[(activeIndex + offset) % state.Slots.Count];
            if (usage.TryGetValue(slot.Id, out var value) && HasQuota(value)) return slot.Id;
        }
        return null;
    }

    private void Reload()
    {
        try
        {
            state = store.Read();
            // 号池成员变了（新建、注册、导入、删除）就重新扫一遍，别让上一次「暂无可用账号」的结论一直卡着。
            string signature = string.Join(",", state.Slots.Select(slot => slot.Id));
            if (!string.Equals(signature, poolSignature, StringComparison.Ordinal))
            {
                poolSignature = signature;
                autoSwitchAttemptedFor = null;
            }
            usageRevision++; usageRefreshPending = false; usage.Clear(); usageUpdated.Clear(); usageLoading.Clear(); cardsDirty = true; RenderCards();
        }
        catch (Exception e) { state = null; current.Text = "读取失败"; RenderCards(); ShowFailure(e); }
        UpdateState();
    }
    private void UpdateState()
    {
        bool ready = state != null && state.Pending == null && !busy;
        cards.Enabled = ready; record.Enabled = ready; refreshUsage.Enabled = ready && !usageRefreshPending; add.Enabled = ready; back.Enabled = ready && state?.Previous != null;
        transfer.Enabled = ready;
        repair.Visible = state?.Pending != null; add.Visible = !repair.Visible; repair.Enabled = !busy;
        if (!busy) status.Text = running() ? "●  Pen 正在运行" : "○  Pen 已关闭";
    }
    private void ShowFailure(Exception e) { feedback.ForeColor = Appearance.Ink(Color.Firebrick); feedback.Text = e.Message; }
    private void ShowTransfer(Slot? slot, IWin32Window? owner = null)
    {
        try
        {
            Slot? selected = null;
            if (slot != null) selected = store.Read().Slots.SingleOrDefault(item => item.Id == slot.Id) ?? throw new ArgumentException("账号不存在。");
            using var dialog = new TransferDialog(store, selected, Reload);
            dialog.ShowDialog(owner ?? this);
        }
        catch (Exception e) { ShowFailure(e); }
        finally { Reload(); }
    }

    private void Record()
    {
        try { store.RecordCurrent(); search.Clear(); Navigate(View.Accounts); Reload(); feedback.ForeColor = Appearance.Ink(Look.Green); feedback.Text = "已保存当前账号的登录会话。"; }
        catch (Exception e) { ShowFailure(e); }
    }
    private void EditName(Slot? slot)
    {
        bool deleted = false;
        using var dialog = new Form
        {
            Text = slot == null ? "新建配置" : "编辑账号",
            Font = Font,
            BackColor = Look.Canvas,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            ClientSize = new Size(430, 290),
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false
        };
        var heading = LabelOf(15, true); heading.Text = slot == null ? "创建本地账号配置" : "编辑账号信息"; heading.SetBounds(22, 16, 380, 30);
        var description = LabelOf(8.5f); description.Text = slot == null ? "创建后可在 Pen 中完成登录，再将会话记录到账号库。" : "修改展示名称，或进入凭据页管理邮箱、密码和开发者密钥。"; description.SetBounds(22, 46, 380, 24);
        var card = new SurfaceCard { Bounds = new(18, 78, 394, 102) };
        var label = LabelOf(8.5f, true); label.Text = "配置名称"; label.SetBounds(16, 10, 350, 22);
        var box = new ProductTextBox { Text = slot?.Name ?? "", MaxLength = 48, AccessibleName = "配置名称" };
        var frame = new InputFrame(box) { Bounds = new(15, 39, 364, 42) };
        card.Controls.AddRange([label, frame]);
        var yes = new ActionButton("保存", "check") { Fill = Look.Purple, Ink = Color.White, Stroke = null, DialogResult = DialogResult.OK, Bounds = new(338, 194, 84, 36) };
        var no = new ActionButton("取消") { DialogResult = DialogResult.Cancel, Bounds = new(250, 194, 80, 36) };
        dialog.Controls.AddRange([heading, description, card, yes, no]); dialog.AcceptButton = yes; dialog.CancelButton = no; dialog.Shown += (_, _) => { box.Select(); box.SelectAll(); };
        if (slot != null)
        {
            var keys = new ActionButton("账号凭据", "open") { Bounds = new(18, 194, 118, 36) };
            keys.Click += (_, _) => {
                try {
                    var selected = store.Read().Slots.Single(s => s.Id == slot.Id);
                    using var editor = new DeveloperKeyDialog(store, selected);
                    editor.ShowDialog(dialog);
                } catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "账号凭据"); }
            };
            var export = new ActionButton("导出账号", "archive") { Bounds = new(142, 194, 96, 36) };
            export.Click += (_, _) => ShowTransfer(slot, dialog);
            dialog.Controls.Add(export);
            dialog.Controls.Add(keys);
            var hint = LabelOf(8); hint.Text = "删除后这个账号保存的会话快照会一起清除，无法恢复。"; hint.ForeColor = Look.Muted;
            hint.SetBounds(148, 244, 264, 20);
            var remove = new ActionButton("删除账号", "close") { Bounds = new(18, 236, 118, 36), Ink = Appearance.Ink(Color.Firebrick) };
            remove.Click += (_, _) =>
            {
                if (MessageBox.Show(dialog, "删除「" + slot.Name + "」？保存的会话快照会一起清除，无法恢复。", "删除账号",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                try
                {
                    store.Delete(slot.Id);
                    deleted = true;
                    dialog.DialogResult = DialogResult.Cancel;
                    dialog.Close();
                }
                catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "删除账号"); }
            };
            dialog.Controls.AddRange([remove, hint]);
        }
        dialog.Shown += (_, _) => Appearance.Apply(dialog);
        var choice = dialog.ShowDialog(this);
        if (deleted)
        {
            Reload();
            feedback.ForeColor = Appearance.Ink(Look.Green);
            feedback.Text = "账号已删除。";
            return;
        }
        if (choice != DialogResult.OK) return;
        try { store.NameSlot(box.Text, slot?.Id); if (slot == null) { Navigate(View.Accounts); search.Clear(); } Reload(); feedback.ForeColor = Appearance.Ink(Look.Green); feedback.Text = slot == null ? "配置已创建。点击卡片上的「切换账号」进入 Pen。" : "名称已保存。"; }
        catch (Exception e) { ShowFailure(e); }
    }
    private async Task SwitchSelected(Guid? target, bool recover = false)
    {
        if (busy || state == null || (!recover && (!target.HasValue || target == state.Active))) return;
        bool requestClose = running();
        if (requestClose && MessageBox.Show(this, "请先保存 Pen 中的文档。现在请求 Pen 正常退出并切换配置？",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        busy = true;
        UpdateState();
        try
        {
            status.Text = "正在等待 Pen 退出…";
            if (requestClose && !await closePen()) throw new IOException("Pen 仍在运行。请保存文档并从 Pen 菜单完全退出后重试。");
            if (recover) store.Recover(); else store.Switch(target!.Value);
            autoSwitchAttemptedFor = null;
            feedback.ForeColor = Appearance.Ink(Color.FromArgb(30, 104, 69));
            feedback.Text = "配置已切换。";
            try { launch(); } catch (Exception e) { ShowFailure(new IOException("配置已切换。启动 Pen 失败：" + e.Message)); }
        }
        catch (Exception e) { ShowFailure(e); }
        finally { busy = false; Reload(); }
    }
}
