namespace PenAccounts;

/// <summary>
/// 账号迁移对话框：导出全部账号或指定账号，也可以把迁移文件合并回账号库。
/// 文件口令留空时导出明文，填了就用口令加密；导入时按邮箱合并，同邮箱更新、其余新增。
/// </summary>
internal sealed class TransferDialog : Form
{
    private readonly ProfileStore store;
    private readonly Slot? single;
    private readonly Action reload;
    private readonly ProductTextBox passphrase = new()
    {
        UseSystemPasswordChar = true, MaxLength = 256, PlaceholderText = "可留空，留空则文件不加密", AccessibleName = "文件口令"
    };
    private readonly Label message = new()
    {
        Bounds = new Rectangle(22, 208, 476, 42), Font = Look.Font(8.6f), ForeColor = Look.Muted,
        AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft
    };
    private readonly ActionButton exportAll = Button("导出全部账号", 18, 250, 132, "archive", true);
    private readonly ActionButton exportOne = Button("导出此账号", 18, 250, 132, "archive", true);
    private readonly ActionButton importFile = Button("导入账号文件", 158, 250, 132, "open");
    private readonly ActionButton close = Button("关闭", 396, 250, 106, "close");
    private bool busy;

    internal TransferDialog(ProfileStore store, Slot? single, Action reload)
    {
        this.store = store; this.single = single; this.reload = reload;
        Shown += (_, _) => Appearance.Apply(this);
        Text = single == null ? "导入 / 导出账号" : "导出账号 · " + single.Name;
        StartPosition = FormStartPosition.CenterParent; Font = Look.Font(9); AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog; ClientSize = new(520, 300);
        MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; BackColor = Look.Canvas;

        var heading = new Label
        {
            Text = single == null ? "导入 / 导出账号" : "导出账号", Bounds = new(22, 15, 476, 30),
            Font = Look.Font(16, true), ForeColor = Look.Ink, AutoEllipsis = true
        };
        var intro = new Label
        {
            Text = single == null
                ? "导出文件包含账号名称、邮箱、登录密码和已保存会话，可在另一台机器导入继续使用。"
                : "导出「" + single.Name + "」的名称、邮箱、登录密码和已保存会话。",
            Bounds = new(22, 46, 476, 22), Font = Look.Font(8.7f), ForeColor = Look.Muted, AutoEllipsis = true
        };
        var card = new SurfaceCard { Bounds = new(18, 76, 484, 96) };
        var label = new Label
        {
            Text = "文件口令 · 留空导出明文，填写后导入需要同一个口令", Bounds = new(16, 12, 452, 22),
            Font = Look.Font(8.5f, true), ForeColor = Look.Ink, AutoEllipsis = true
        };
        var frame = new InputFrame(passphrase) { Bounds = new(16, 40, 340, 42) };
        var show = Button("显示", 362, 44, 106, "eye");
        card.Controls.AddRange([label, frame, show]);
        var note = new Label
        {
            Text = "导入按邮箱合并：同邮箱账号更新会话与密码，其余新增，重名自动加「（导入）」后缀；开发者密钥需要重新录入。",
            Bounds = new(22, 178, 476, 22), Font = Look.Font(8.4f), ForeColor = Look.Muted, AutoEllipsis = true
        };

        show.Click += (_, _) =>
        {
            passphrase.UseSystemPasswordChar = !passphrase.UseSystemPasswordChar;
            show.Text = passphrase.UseSystemPasswordChar ? "显示" : "隐藏";
        };
        exportAll.Click += (_, _) => Export(null);
        exportOne.Click += (_, _) => { if (single != null) Export(new[] { single.Id }); };
        importFile.Click += (_, _) => Import();
        close.Click += (_, _) => Close();

        if (single == null) Controls.AddRange([heading, intro, card, note, message, exportAll, importFile, close]);
        else Controls.AddRange([heading, intro, card, note, message, exportOne, close]);
        CancelButton = close;
    }

    private void Export(IReadOnlyCollection<Guid>? slotIds)
    {
        if (busy) return;
        Run(() =>
        {
            var catalog = store.Read();
            int available = slotIds is null ? catalog.Slots.Count : catalog.Slots.Count(slot => slotIds.Contains(slot.Id));
            if (available == 0) return "账号库还没有可导出的账号。";
            using var save = new SaveFileDialog
            {
                Title = "导出账号", Filter = AccountArchive.FileFilter, DefaultExt = "pendev", AddExtension = true,
                FileName = FileName() + AccountArchive.Extension,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            if (save.ShowDialog(this) != DialogResult.OK) return null;
            var result = AccountArchive.Export(store, slotIds, passphrase.Text);
            File.WriteAllBytes(save.FileName, result.Content);
            string text = $"已导出 {result.Slots} 个账号到 {Path.GetFileName(save.FileName)}。";
            return result.KeysDropped ? text + "开发者密钥未导出，需要在新机器重新录入。" : text;
        });
    }

    private void Import()
    {
        if (busy) return;
        Run(() =>
        {
            using var open = new OpenFileDialog
            {
                Title = "导入账号文件", Filter = AccountArchive.FileFilter, CheckFileExists = true,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            if (open.ShowDialog(this) != DialogResult.OK) return null;
            var info = new FileInfo(open.FileName);
            if (info.Length > 64L * 1024 * 1024) throw new InvalidDataException("文件过大，不是账号迁移文件。");
            var report = AccountArchive.Import(store, File.ReadAllBytes(open.FileName), passphrase.Text);
            reload();
            return report.Summary;
        });
    }

    private void Run(Func<string?> action)
    {
        busy = true; exportAll.Enabled = exportOne.Enabled = importFile.Enabled = false;
        try
        {
            string? text = action();
            if (text != null) { message.ForeColor = Look.Muted; message.Text = text; }
        }
        catch (Exception e) { message.ForeColor = Appearance.Ink(Color.Firebrick); message.Text = e.Message; }
        finally
        {
            busy = false; exportAll.Enabled = exportOne.Enabled = importFile.Enabled = true;
        }
    }

    private string FileName()
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmm");
        if (single == null) return "pendev-accounts-" + stamp;
        var invalid = Path.GetInvalidFileNameChars();
        string cleaned = new string(single.Name.Select(c => invalid.Contains(c) ? '-' : c).ToArray());
        string name = cleaned.Trim();
        return (name.Length == 0 ? "pendev-account" : name + "-" + stamp);
    }

    private static ActionButton Button(string text, int x, int y, int width, string icon, bool primary = false) => new(text, icon)
    {
        Bounds = new(x, y, width, 34),
        Fill = primary ? Look.Purple : Color.White, Ink = primary ? Color.White : Look.Ink, Stroke = primary ? null : Look.Edge
    };
}