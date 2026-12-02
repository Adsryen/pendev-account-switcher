namespace PenAccounts;

internal sealed class SettingsDialog : Form
{
    private readonly Label status = new() { Dock = DockStyle.Fill, AutoSize = true, ForeColor = Look.Muted };
    private readonly Button check = new() { Text = "检查更新", AutoSize = true };
    private readonly Button portable = new() { Text = "下载便携 ZIP", AutoSize = true, Enabled = false };
    private readonly Button installer = new() { Text = "下载安装 MSI", AutoSize = true, Enabled = false };
    private readonly CancellationTokenSource lifetime = new();
    private ReleaseInfo? release;

    internal SettingsDialog()
    {
        Text = "设置与关于"; Font = Look.Font(10); AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(538, 345); MinimumSize = new Size(520, 375);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, AutoScroll = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Add(Control control, int bottom = 8)
        {
            var index = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            control.Margin = new Padding(0, 0, 0, bottom);
            grid.Controls.Add(control, 0, index);
        }
        Add(new Label { Text = $"Pen 账号切换器　{Updates.Current}", AutoSize = true, Font = Look.Font(15, true) });
        var links = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        void Link(string caption, string url)
        {
            var link = new LinkLabel { Text = caption, AutoSize = true, Margin = new Padding(0,0,18,0) };
            link.LinkClicked += (_,_) => OpenOfficialPage(new Uri(url)); links.Controls.Add(link);
        }
        Link("作者 " + Updates.Author, "https://github.com/" + Updates.Author);
        Link("开源仓库 ↗", Updates.Repository);
        Link("GitHub Releases ↗", Updates.Repository + "/releases"); Add(links, 21);
        Add(new Label { Text = "外观主题", AutoSize = true, Font = Look.Font(10, true) }, 4);
        var themes = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "外观主题", Width = 210 };
        themes.Items.AddRange(["跟随系统", "浅色", "深色"]); themes.SelectedIndex = (int)Appearance.Choice;
        themes.SelectionChangeCommitted += (_, _) => {
            try { Appearance.Select((ThemeChoice)themes.SelectedIndex); }
            catch (Exception e) { themes.SelectedIndex = (int)Appearance.Choice; status.Text = e.Message; }
        };
        Add(themes, 21);
        Add(new Label { Text = "版本更新", Font = Look.Font(10, true), AutoSize = true }, 4);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        buttons.Controls.AddRange([check, portable, installer]); Add(buttons);
        status.Text = $"当前版本 {Updates.Current}"; Add(status);
        check.Click += async (_, _) => await Check();
        portable.Click += (_,_) => OpenOfficialPage(release?.Portable);
        installer.Click += (_,_) => OpenOfficialPage(release?.Installer);
        Controls.Add(grid); Shown += (_, _) => Appearance.Apply(this);
        FormClosing += (_, _) => lifetime.Cancel(); Disposed += (_, _) => lifetime.Dispose();
    }
    private void OpenOfficialPage(Uri? uri)
    {
        if (uri is null || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com" || !uri.IsDefaultPort) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { status.Text = e.Message; }
    }
    private async Task Check()
    {
        check.Enabled = portable.Enabled = installer.Enabled = false;
        status.Text = "正在检查 GitHub Releases…";
        try {
            release = await Updates.Check(lifetime.Token);
            if (IsDisposed) return;
            if (release == null) status.Text = "仓库暂无公开的稳定发行版。";
            else if (release.Version <= Updates.Current) status.Text = "当前已是最新版本。";
            else {
                portable.Enabled = release.Portable != null; installer.Enabled = release.Installer != null;
                status.Text = portable.Enabled || installer.Enabled ? $"发现新版本 {release.Version}，请选择下载格式。" : $"发现 {release.Version}，请在 GitHub Releases 查看附件。";
            }
        }
        catch (OperationCanceledException) { if (!IsDisposed) status.Text = "请求已取消或超时。"; }
        catch (Exception e) { if (!IsDisposed) status.Text = "检查失败：" + e.GetBaseException().Message; }
        finally { if (!IsDisposed) check.Enabled = true; }
    }
}
