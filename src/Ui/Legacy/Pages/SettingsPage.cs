namespace PenAccounts;

internal sealed class SettingsPage : WorkspacePage
{
    private readonly Label status = Caption();
    private readonly ActionButton check = Action("检查更新", "refresh", 110, true);
    private readonly ActionButton portable = Action("下载便携 ZIP", "download", 132);
    private readonly ActionButton installer = Action("下载安装 MSI", "download", 140);
    private readonly ActionButton appearance = Tab("外观", "appearance", "外观标签");
    private readonly ActionButton syncTab = Tab("同步", "swap", "同步标签");
    private readonly ActionButton about = Tab("版本与关于", "download", "版本与关于标签");
    private readonly TableLayoutPanel appearanceBox = Box("外观内容");
    private readonly TableLayoutPanel syncBox = Box("同步内容");
    private readonly TableLayoutPanel aboutBox = Box("版本与关于内容");
    private readonly SyncPage syncPage;
    private readonly CancellationTokenSource lifetime = new();
    private ReleaseInfo? release;

    internal SettingsPage(ProfileStore? store = null, Action? reload = null, string? syncSettingsFile = null)
        : base("设置与关于", "自定义窗口外观，查看版本和项目信息。")
    {
        var tabs = new FlowLayoutPanel {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
            WrapContents = false, Margin = Padding.Empty, BackColor = Look.Canvas, AccessibleName = "设置分类"
        };
        var strip = new[] { appearance, syncTab, about };
        for (int i = 0; i < strip.Length; i++)
        {
            // 单独取一份下标：for 的 i 是共享变量，直接捕获会让三个按钮都切到最后一个标签。
            int index = i;
            strip[i].Margin = new Padding(0, 0, 8, 0);
            strip[i].Click += (_, _) => ShowTab(index);
            tabs.Controls.Add(strip[i]);
        }
        Append(Root, tabs, 12);
        Append(Root, appearanceBox, 12);
        Append(Root, syncBox, 12);
        Append(Root, aboutBox, 12);

        var theme = Section("外观主题", "appearance");
        var themes = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Top, Height = 78 };
        string[] names = ["跟随系统", "浅色", "深色"];
        foreach (var choice in Enum.GetValues<ThemeChoice>()) {
            themes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
            var tile = new ThemeTile(names[(int)choice], choice) { Dock = DockStyle.Fill, Checked = choice == Appearance.Choice };
            themes.Controls.Add(tile, (int)choice, 0);
            tile.CheckedChanged += (_, _) => {
                if (!tile.Checked || choice == Appearance.Choice) return;
                try { Appearance.Select(choice); }
                catch (Exception e) {
                    themes.Controls.OfType<ThemeTile>().Single(t => t.Choice == Appearance.Choice).Checked = true;
                    status.Text = e.Message;
                }
            };
        }
        Append(theme, themes);
        // 换父级即可把 section 移进「外观」容器：Controls.Add 会自动从页面根部摘除。
        Append(appearanceBox, theme, 0);

        syncPage = new SyncPage(store, reload, syncSettingsFile);
        Append(syncBox, syncPage, 0);

        var updates = Section("版本更新", "download", BuildInfo.Text);
        status.Text = "通过 GitHub Releases 检查稳定版本。";
        Append(updates, status, 8);
        portable.Visible = installer.Visible = false;
        Append(updates, Row(check, portable, installer));
        Append(aboutBox, updates, 12);

        var project = Section("Pen 账号切换器", "pen", "Windows");
        var author = Link("作者 · " + Updates.Author, "https://github.com/" + Updates.Author);
        var repo = Link("开源仓库 ↗", Updates.Repository);
        var releases = Link("发行记录 ↗", Updates.Repository + "/releases");
        Append(project, Row(author, repo, releases));
        Append(aboutBox, project, 0);

        check.Click += async (_, _) => await Check();
        portable.Click += (_, _) => OpenOfficialPage(release?.Portable);
        installer.Click += (_, _) => OpenOfficialPage(release?.Installer);
        ShowTab(0);
        FinishLayout();
    }

    // WorkspacePage 的根 stack 是私有字段，页面级控件只能从 Controls 里取它；页内只有这一个 TableLayoutPanel。
    private TableLayoutPanel Root => Controls.OfType<TableLayoutPanel>().First();

    private static ActionButton Tab(string text, string glyph, string accessibleName) => new(text, glyph) {
        Size = new Size(104, 33), Fill = Color.White, Ink = Look.Ink, Stroke = Look.Edge, AccessibleName = accessibleName
    };

    private static TableLayoutPanel Box(string accessibleName)
    {
        var box = new TableLayoutPanel {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
            Margin = Padding.Empty, BackColor = Look.Canvas, AccessibleName = accessibleName
        };
        box.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return box;
    }

    /// <summary>切换标签：未选中的容器隐藏，内容高度变了要重算滚动条。</summary>
    private void ShowTab(int index)
    {
        var strip = new[] { appearance, syncTab, about };
        for (int i = 0; i < strip.Length; i++)
        {
            strip[i].SelectedTab = i == index;
            strip[i].Invalidate();
        }
        appearanceBox.Visible = index == 0;
        syncBox.Visible = index == 1;
        aboutBox.Visible = index == 2;
        Relayout();
    }

    /// <summary>关闭程序前把同步表单落盘（防抖还没到点就退出时不丢最后一次编辑）。</summary>
    internal void Persist() => syncPage.Persist();

    private LinkLabel Link(string text, string url)
    {
        var link = new LinkLabel { Text = text, AutoSize = true, Padding = new Padding(0, 3, 9, 3), LinkBehavior = LinkBehavior.HoverUnderline };
        link.LinkClicked += (_, _) => OpenOfficialPage(new Uri(url));
        return link;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) { lifetime.Cancel(); lifetime.Dispose(); }
        base.Dispose(disposing);
    }
    private void OpenOfficialPage(Uri? uri)
    {
        if (uri is null || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com" || !uri.IsDefaultPort) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { status.Text = e.Message; }
    }
    private async Task Check()
    {
        check.Enabled = false;
        portable.Visible = installer.Visible = false;
        status.Text = "正在检查 GitHub Releases…";
        try {
            release = await Updates.Check(lifetime.Token);
            if (IsDisposed) return;
            if (release == null) status.Text = "仓库暂无公开的稳定发行版。";
            else if (release.Version <= Updates.Current) status.Text = "当前已是最新版本。";
            else {
                portable.Visible = release.Portable != null; installer.Visible = release.Installer != null;
                status.Text = release.Portable != null || release.Installer != null ? $"发现新版本 {release.Version}，请选择下载格式。" : $"发现 {release.Version}，请在 GitHub Releases 查看附件。";
            }
        }
        catch (OperationCanceledException) { if (!IsDisposed) status.Text = "请求已取消或超时。"; }
        catch (Exception e) { if (!IsDisposed) status.Text = "检查失败：" + e.GetBaseException().Message; }
        finally { if (!IsDisposed) check.Enabled = true; }
    }
}