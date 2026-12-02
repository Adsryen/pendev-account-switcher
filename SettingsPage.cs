namespace PenAccounts;

internal sealed class SettingsPage : WorkspacePage
{
    private readonly Label status = Caption();
    private readonly ActionButton check = Action("检查更新", "refresh", 110, true);
    private readonly ActionButton portable = Action("下载便携 ZIP", "download", 132);
    private readonly ActionButton installer = Action("下载安装 MSI", "download", 140);
    private readonly CancellationTokenSource lifetime = new();
    private ReleaseInfo? release;

    internal SettingsPage() : base("设置与关于", "自定义窗口外观，查看版本和项目信息。")
    {
        var appearance = Section("外观主题", "appearance");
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
        Append(appearance, themes);
        var updates = Section("版本更新", "download", $"v{Updates.Current}");
        status.Text = "通过 GitHub Releases 检查稳定版本。";
        Append(updates, status, 8);
        portable.Visible = installer.Visible = false;
        Append(updates, Row(check, portable, installer));
        var project = Section("Pen 账号切换器", "pen", "Windows");
        var author = Link("作者 · " + Updates.Author, "https://github.com/" + Updates.Author);
        var repo = Link("开源仓库 ↗", Updates.Repository);
        var releases = Link("发行记录 ↗", Updates.Repository + "/releases");
        Append(project, Row(author, repo, releases));
        check.Click += async (_, _) => await Check();
        portable.Click += (_, _) => OpenOfficialPage(release?.Portable);
        installer.Click += (_, _) => OpenOfficialPage(release?.Installer);
        FinishLayout();
    }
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
