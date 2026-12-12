namespace PenAccounts;

/// <summary>
/// 「设置与关于」里的「同步」标签：WebDAV 表单、测试/同步操作与日志。
/// 它嵌在 WorkspacePage 的滚动容器里，所以自己不带滚动条，只负责把内容撑高。
/// </summary>
internal sealed class SyncPage : UserControl
{
    private readonly ProfileStore? store;
    private readonly Action? reload;
    private readonly string settingsFile;
    private readonly SyncEngine? engine;
    private readonly TableLayoutPanel root = new() {
        ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
        Margin = Padding.Empty, BackColor = Look.Canvas, AccessibleName = "同步内容"
    };

    private readonly ProductTextBox server = new() { Dock = DockStyle.Fill, PlaceholderText = "https://dav.example.com/remote.php/dav/files/me", AccessibleName = "服务器地址" };
    private readonly ProductTextBox account = new() { Dock = DockStyle.Fill, PlaceholderText = "WebDAV 用户名", AccessibleName = "用户名" };
    private readonly ProductTextBox password = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, PlaceholderText = "WebDAV 密码", AccessibleName = "密码" };
    private readonly ProductTextBox directory = new() { Dock = DockStyle.Fill, PlaceholderText = SyncFormat.DefaultDirectory, AccessibleName = "远端目录" };
    private readonly ProductTextBox passphrase = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, PlaceholderText = "同步口令", AccessibleName = "同步口令" };
    private readonly ProductComboBox direction = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "同步方向" };
    private readonly ProductComboBox policy = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "冲突处理" };
    private readonly ProductNumericUpDown interval = new() { Minimum = 5, Maximum = 1440, Value = 15, Width = 110, AccessibleName = "同步间隔" };
    private readonly ProductToggle enabled = new() { Text = "启用 WebDAV 同步", AccessibleName = "启用 WebDAV 同步" };
    private readonly ProductToggle autoSync = new() { Text = "按间隔自动同步", AccessibleName = "按间隔自动同步" };
    private readonly ActionButton test = new("测试连接", "refresh") { Size = new Size(108, 33), Fill = Color.White, Ink = Look.Ink, Stroke = Look.Edge, AccessibleName = "测试连接" };
    private readonly ActionButton sync = new("立即同步", "swap") { Size = new Size(108, 33), Fill = Look.Purple, Ink = Color.White, Stroke = null, AccessibleName = "立即同步" };
    private readonly ActionButton showPassword = new("显示", "eye") { Size = new Size(74, 33), Fill = Color.White, Ink = Look.Ink, Stroke = Look.Edge, AccessibleName = "显示密码" };
    private readonly ActionButton showPassphrase = new("显示", "eye") { Size = new Size(74, 33), Fill = Color.White, Ink = Look.Ink, Stroke = Look.Edge, AccessibleName = "显示同步口令" };
    private readonly ActionButton clearLog = new("清空日志", "close") { Size = new Size(102, 33), Fill = Color.White, Ink = Look.Ink, Stroke = Look.Edge, AccessibleName = "清空同步日志" };
    private readonly Label status = Caption();
    private readonly Label lastSync = Caption();
    private readonly ProductScrollTextBox log = new("同步日志") { Dock = DockStyle.Top, Height = 140, BackColor = Look.Code, ForeColor = Look.Ink };
    private readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 600 };
    private readonly System.Windows.Forms.Timer autoTimer = new();
    private readonly CancellationTokenSource lifetime = new();
    private SyncConfig config = SyncConfig.Default;
    private bool applyingFields;
    private bool working;

    internal SyncPage(ProfileStore? store, Action? reload, string? settingsFile = null)
    {
        this.store = store;
        this.reload = reload;
        this.settingsFile = settingsFile ?? SyncSettings.DefaultPath;
        // 不用 AutoSize：UserControl 的自动高度在嵌进 TableLayoutPanel 时不可靠，
        // 改成按内容根表格的实际高度钉住自己，父容器的 AutoSize 行就有一个确定的数可用。
        Dock = DockStyle.Top;
        BackColor = Look.Canvas; AccessibleName = "WebDAV 同步页面";
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        SuspendLayout();
        Controls.Add(root);
        root.SizeChanged += (_, _) => { if (Height != root.Height) Height = root.Height; };
        // 没有账号库就没有可同步的库：表单仍可编辑，但操作按钮保持禁用。
        if (store != null) engine = new SyncEngine(store, AppendLog);
        status.AccessibleName = "同步状态";
        lastSync.AccessibleName = "上次同步时间";

        var serverCard = Card("服务器", "WebDAV");
        var serverGrid = Grid("服务器字段");
        Field(serverGrid, "服务器地址", new InputFrame(server) { Dock = DockStyle.Fill, AccessibleName = "服务器地址输入框" });
        Field(serverGrid, "用户名", new InputFrame(account) { Dock = DockStyle.Fill, AccessibleName = "用户名输入框" });
        Field(serverGrid, "密码", WithButton(new InputFrame(password) { Dock = DockStyle.Fill, AccessibleName = "密码输入框" }, showPassword));
        Field(serverGrid, "远端目录", new InputFrame(directory) { Dock = DockStyle.Fill, AccessibleName = "远端目录输入框" });
        Field(serverGrid, "同步口令", WithButton(new InputFrame(passphrase) { Dock = DockStyle.Fill, AccessibleName = "同步口令输入框" }, showPassphrase));
        Push(serverCard, serverGrid, 2);
        Push(serverCard, Note("口令只存在本机，用于加密上传内容；换机器同步时必须填写同一个口令。", "同步口令说明"), 0);

        var setupCard = Card("同步设置", "策略");
        var setupGrid = Grid("同步设置字段");
        direction.Items.AddRange(new object[] { "双向合并", "只上传本机", "只下载远端" });
        direction.SelectedIndex = 0;
        policy.Items.AddRange(new object[] { "两边都保留", "以本机为准", "以远端为准" });
        policy.SelectedIndex = 0;
        Field(setupGrid, "同步方向", direction);
        Field(setupGrid, "冲突处理", policy);
        Push(setupCard, setupGrid, 2);
        Push(setupCard, Line(interval, Caption("分钟")), 6);
        Push(setupCard, enabled, 4);
        Push(setupCard, autoSync, 0);

        var actionCard = Card("操作", "");
        Push(actionCard, Line(test, sync), 8);
        Push(actionCard, status, 6);
        Push(actionCard, lastSync, 0);

        var logCard = Card("同步日志", "", 0);
        Push(logCard, new InputFrame(log) { Dock = DockStyle.Top, Height = 140, AccessibleName = "同步日志框" }, 4);
        Push(logCard, Line(clearLog), 0);

        Apply(SyncSettings.Load(this.settingsFile));
        Wire();
        ShowLastSync();
        if (engine == null) { test.Enabled = sync.Enabled = false; status.Text = "未接入账号库"; }
        // 构造阶段只按已保存的间隔起计时器，不立刻走一次网络：页面在窗口构造时就建好了。
        UpdateAutoTimer(false);
        root.ResumeLayout(true);
        ResumeLayout(true);
    }

    /// <summary>测试连接只探测可达与鉴权，不改远端内容。</summary>
    private async Task TestAsync()
    {
        if (engine == null) { status.Text = "未接入账号库"; return; }
        if (working) return;
        working = true;
        test.Enabled = sync.Enabled = false;
        status.Text = "正在测试连接…";
        try
        {
            await engine.TestAsync(SyncSettings.Normalize(Collect()), lifetime.Token);
            if (!IsDisposed) { status.Text = "连接成功"; AppendLog("连接成功"); }
        }
        catch (OperationCanceledException) { if (!IsDisposed) status.Text = "连接测试已取消。"; }
        catch (SyncException e) { if (!IsDisposed) { status.Text = e.Message; AppendLog("测试连接失败：" + e.Message); } }
        catch (Exception e) { if (!IsDisposed) status.Text = "连接测试失败：" + e.Message; }
        finally
        {
            working = false;
            if (!IsDisposed) { test.Enabled = sync.Enabled = engine != null; }
        }
    }

    /// <summary>跑一次同步：成功后记下时间、刷新账号库页并写状态行。</summary>
    private async Task SyncNowAsync()
    {
        if (engine == null) { status.Text = "未接入账号库"; return; }
        if (working) return;
        working = true;
        test.Enabled = sync.Enabled = false;
        status.Text = "正在同步…";
        try
        {
            var report = await engine.SyncAsync(SyncSettings.Normalize(Collect()), lifetime.Token);
            if (IsDisposed) return;
            config = config with { LastSyncUtc = DateTimeOffset.Now };
            try { Save(); }
            catch (Exception) { /* 同步本身已经成功，时间戳写不进磁盘不该报成同步失败 */ }
            status.Text = report.Summary;
            ShowLastSync();
            AppendLog(report.Summary);
            reload?.Invoke();
        }
        catch (OperationCanceledException) { if (!IsDisposed) status.Text = "同步已取消。"; }
        catch (SyncException e) { if (!IsDisposed) { status.Text = e.Message; AppendLog("同步失败：" + e.Message); } }
        catch (Exception e) { if (!IsDisposed) status.Text = "同步失败：" + e.Message; }
        finally
        {
            working = false;
            if (!IsDisposed) { test.Enabled = sync.Enabled = engine != null; UpdateAutoTimer(false); }
        }
    }

    private void Wire()
    {
        foreach (var box in new[] { server, account, password, directory, passphrase }) box.TextChanged += Debounced;
        direction.SelectedIndexChanged += Debounced;
        policy.SelectedIndexChanged += Debounced;
        interval.ValueChanged += Debounced;
        enabled.CheckedChanged += SettingChanged;
        autoSync.CheckedChanged += SettingChanged;
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); SaveQuietly(); };
        autoTimer.Tick += (_, _) => AutoSyncTick();
        test.Click += async (_, _) => await TestAsync();
        sync.Click += async (_, _) => await SyncNowAsync();
        showPassword.Click += (_, _) => {
            password.UseSystemPasswordChar = !password.UseSystemPasswordChar;
            showPassword.Text = password.UseSystemPasswordChar ? "显示" : "隐藏";
        };
        showPassphrase.Click += (_, _) => {
            passphrase.UseSystemPasswordChar = !passphrase.UseSystemPasswordChar;
            showPassphrase.Text = passphrase.UseSystemPasswordChar ? "显示" : "隐藏";
        };
        clearLog.Click += (_, _) => log.Clear();
    }

    private SyncConfig Collect() => SyncSettings.Normalize(config with
    {
        Enabled = enabled.Checked,
        ServerUrl = server.Text.Trim(),
        UserName = account.Text.Trim(),
        Password = password.Text,
        RemoteDirectory = directory.Text.Trim(),
        Passphrase = passphrase.Text,
        // 枚举顺序与下拉项顺序一致：0 双向合并、1 只上传本机、2 只下载远端。
        Direction = direction.SelectedIndex == 1 ? SyncDirection.UploadOnly
            : direction.SelectedIndex == 2 ? SyncDirection.DownloadOnly : SyncDirection.TwoWay,
        Policy = policy.SelectedIndex == 1 ? SyncConflictPolicy.LocalWins
            : policy.SelectedIndex == 2 ? SyncConflictPolicy.RemoteWins : SyncConflictPolicy.KeepBoth,
        AutoSync = autoSync.Checked,
        IntervalMinutes = (int)interval.Value
    });

    private void Apply(SyncConfig loaded)
    {
        config = loaded;
        applyingFields = true;
        try
        {
            server.Text = loaded.ServerUrl ?? "";
            account.Text = loaded.UserName ?? "";
            password.Text = loaded.Password ?? "";
            password.UseSystemPasswordChar = true; showPassword.Text = "显示";
            directory.Text = string.IsNullOrWhiteSpace(loaded.RemoteDirectory) ? SyncFormat.DefaultDirectory : loaded.RemoteDirectory;
            passphrase.Text = loaded.Passphrase ?? "";
            passphrase.UseSystemPasswordChar = true; showPassphrase.Text = "显示";
            // 磁盘上的枚举值可能被改坏，先夹到合法下标再赋给下拉框。
            direction.SelectedIndex = Math.Clamp((int)loaded.Direction, 0, direction.Items.Count - 1);
            policy.SelectedIndex = Math.Clamp((int)loaded.Policy, 0, policy.Items.Count - 1);
            interval.Value = Math.Clamp(loaded.IntervalMinutes, (int)interval.Minimum, (int)interval.Maximum);
            enabled.Checked = loaded.Enabled;
            autoSync.Checked = loaded.AutoSync;
            status.Text = loaded.IsConfigured ? "配置已保存，可测试连接或立即同步。" : "填好服务器地址和账号后即可测试连接。";
        }
        finally { applyingFields = false; }
    }

    private void Save()
    {
        config = Collect();
        SyncSettings.Save(config, settingsFile);
    }

    /// <summary>立即把当前表单写入磁盘；关闭程序前调用。</summary>
    internal void Persist()
    {
        // 没有账号库就没有可同步的配置来源：测试里无参构造的页面不该把默认值写进真实配置。
        if (store == null) return;
        try { saveTimer.Stop(); Save(); }
        catch (Exception) { /* 关闭窗口时保存失败不应阻断退出 */ }
    }

    /// <summary>字段一改就安排一次延迟保存，避免用户填完直接关窗口时丢失。</summary>
    private void Debounced(object? sender, EventArgs e)
    {
        if (applyingFields) return;
        saveTimer.Stop(); saveTimer.Start();
    }

    /// <summary>开关类字段除了存盘还要重排自动同步计时器。</summary>
    private void SettingChanged(object? sender, EventArgs e)
    {
        Debounced(sender, e);
        UpdateAutoTimer(true);
    }

    /// <summary>防抖到点后落盘；写失败只写状态行，不打断编辑。</summary>
    private void SaveQuietly()
    {
        try { Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            status.Text = "保存同步配置失败：" + e.Message;
        }
    }

    /// <summary>自动同步到点：先停表再跑一次，跑完由 SyncNowAsync 重新起表。</summary>
    private void AutoSyncTick()
    {
        autoTimer.Stop();
        _ = SyncNowAsync();
    }

    /// <summary>按配置起停自动同步；immediate 表示用户刚打开开关，先跑一次再去等间隔。</summary>
    private void UpdateAutoTimer(bool immediate)
    {
        if (applyingFields) return;
        // 页面还没显示过就不排网络任务：这个标签页在窗口构造时就建好了，用户可能一直不看它。
        if (!Visible) return;
        autoTimer.Stop();
        if (engine == null || store == null) return;
        var current = Collect();
        if (!current.Enabled || !current.AutoSync || !current.IsConfigured) return;
        // Interval 只收 int 毫秒，最长夹到 1 小时，1440 分钟这种跨度直接乘会越界。
        long span = Math.Clamp(current.IntervalMinutes, 1, 1440) * 60_000L;
        autoTimer.Interval = (int)Math.Min(span, 3_600_000L);
        autoTimer.Start();
        if (immediate && !working) _ = SyncNowAsync();
    }

    /// <summary>切到「同步」标签后才按间隔自动同步，离开就停表，不在后台空转。</summary>
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (IsDisposed) return;
        if (Visible) UpdateAutoTimer(false);
        else autoTimer.Stop();
    }

    private void ShowLastSync() => lastSync.Text = config.LastSyncUtc is { } at
        ? "上次同步：" + at.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
        : "上次同步：尚未同步";

    /// <summary>引擎的日志回调来自后台线程，动控件前必须先切回 UI 线程。</summary>
    private void AppendLog(string line)
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired)
        {
            if (!IsHandleCreated) return;
            try { BeginInvoke(new Action(() => AppendLog(line))); }
            catch (InvalidOperationException) { }
            return;
        }
        log.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
        log.ScrollToEnd();
    }

    /// <summary>
    /// WorkspacePage.Section 是 protected，这里用 SurfaceCard 还原同一套卡片：
    /// 圆角 12、白底、内边距 18/13/18/9，标题 12pt 加粗，右侧灰色小字。返回内层表格供调用方继续追加。
    /// </summary>
    private TableLayoutPanel Card(string title, string tag, int gap = 12)
    {
        var card = new SurfaceCard {
            Dock = DockStyle.Top, Padding = new Padding(18, 13, 18, 9),
            Radius = 12, Fill = Color.White, Stroke = Look.Edge, AccessibleName = title + "卡片"
        };
        var body = new TableLayoutPanel {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
            Margin = Padding.Empty, BackColor = Color.White, AccessibleName = title + "内容"
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var head = new TableLayoutPanel {
            ColumnCount = 2, RowCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top, Margin = Padding.Empty, BackColor = Color.White, AccessibleName = title + "标题行"
        };
        head.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var heading = Caption(title, 12, true);
        heading.AccessibleName = title;
        head.Controls.Add(heading, 0, 0);
        if (tag.Length > 0)
        {
            var badge = Caption(tag);
            badge.AccessibleName = title + "说明";
            head.Controls.Add(badge, 1, 0);
        }
        Push(body, head, 4);
        card.Controls.Add(body);
        // SurfaceCard 是 Panel，AutoSize 在嵌套 AutoSize 表格时高度算不准；按内层内容高度把卡片钉住。
        body.SizeChanged += (_, _) => card.Height = body.Height + card.Padding.Vertical;
        Push(root, card, gap);
        return body;
    }

    private static TableLayoutPanel Grid(string accessibleName)
    {
        var grid = new TableLayoutPanel {
            ColumnCount = 2, RowCount = 0, Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, BackColor = Color.White, AccessibleName = accessibleName
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return grid;
    }

    /// <summary>一行「标签 + 输入框」，与 GatewayPage 的表单行同一套列宽与间距。</summary>
    private static void Field(TableLayoutPanel grid, string label, Control editor)
    {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var caption = Caption(label);
        caption.AccessibleName = label + "标签";
        caption.TextAlign = ContentAlignment.MiddleLeft;
        caption.Margin = new Padding(0, 0, 12, 10);
        editor.Margin = new Padding(0, 0, 0, 10);
        editor.Dock = DockStyle.Fill;
        grid.Controls.Add(caption, 0, row);
        grid.Controls.Add(editor, 1, row);
    }

    /// <summary>输入框 + 右侧小按钮的一行，照 GatewayPage 密钥行的做法。</summary>
    private static TableLayoutPanel WithButton(Control editor, Control button)
    {
        var row = new TableLayoutPanel {
            ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, BackColor = Color.White,
            AccessibleName = "输入行"
        };
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        button.Margin = new Padding(8, 0, 0, 0);
        row.Controls.Add(editor, 0, 0);
        row.Controls.Add(button, 1, 0);
        return row;
    }

    /// <summary>把控件追加成表格的一行；WorkspacePage.Append 在这里不可见，逻辑照抄。</summary>
    private static void Push(TableLayoutPanel target, Control child, int gap = 6)
    {
        int row = target.RowCount++;
        target.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        child.Margin = new Padding(0, 0, 0, gap);
        target.Controls.Add(child, 0, row);
    }

    private static FlowLayoutPanel Line(params Control[] children)
    {
        var line = new FlowLayoutPanel {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
            Margin = Padding.Empty, WrapContents = false, BackColor = Color.White, AccessibleName = "按钮行"
        };
        foreach (var child in children) { child.Margin = new Padding(0, 2, 8, 2); line.Controls.Add(child); }
        return line;
    }

    /// <summary>一段灰色说明文字；带最大宽度才会按容器换行，不写死单行。</summary>
    private static Label Note(string text, string accessibleName) => new() {
        Text = text, Font = Look.Font(9.25f), ForeColor = Look.Muted, AutoSize = true, MaximumSize = new Size(460, 0),
        Margin = Padding.Empty, UseMnemonic = false, AccessibleName = accessibleName
    };

    /// <summary>WorkspacePage.Caption 在这里不可见，复制同一套字号、颜色与对齐。</summary>
    private static Label Caption(string text = "", float size = 9.25f, bool strong = false) => new() {
        Text = text, Font = Look.Font(size, strong), ForeColor = strong ? Look.Ink : Look.Muted, AutoSize = true,
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty, UseMnemonic = false
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            // 先取消在跑的测试/同步，再收计时器；配置落盘由设置页在关窗时调 Persist 完成。
            lifetime.Cancel();
            autoTimer.Stop(); autoTimer.Dispose();
            saveTimer.Dispose();
            lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}