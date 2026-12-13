namespace PenAccounts;

internal sealed class DeveloperKeyDialog : Form
{
    internal DeveloperKeyDialog(ProfileStore store, Slot initial)
    {
        Shown += (_, _) => Appearance.Apply(this);
        Text = "账号凭据 · " + initial.Name; StartPosition = FormStartPosition.CenterParent;
        Font = Look.Font(9); AutoScaleMode = AutoScaleMode.Dpi; FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new(560, 540); MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; BackColor = Look.Canvas;

        var heading = Heading("账号凭据", 16, true); heading.Bounds = new(22, 15, 510, 31);
        var intro = Heading("集中查看登录信息，并为这个账号保存开发者密钥。", 8.7f); intro.Bounds = new(22, 45, 510, 24);

        var loginCard = new SurfaceCard { Bounds = new(18, 76, 524, 178) };
        var email = new ProductTextBox { ReadOnly = true, Text = initial.Email ?? "尚未记录邮箱" };
        var emailFrame = new InputFrame(email) { Bounds = new(16, 40, 382, 37) };
        var copyEmail = Button("复制邮箱", 408, 41, 100);
        var password = new ProductTextBox { UseSystemPasswordChar = true, MaxLength = 256,
            PlaceholderText = ProfileStore.HasLoginPassword(initial) ? "已保存，点击显示或输入新密码" : "输入账号密码" };
        var passwordFrame = new InputFrame(password) { Bounds = new(16, 105, 382, 37) };
        var showPassword = Button("显示", 408, 106, 100);
        var copyPassword = Button("复制已存密码", 16, 147, 132);
        var clearPassword = Button("清除密码", 156, 147, 104);
        copyPassword.Enabled = clearPassword.Enabled = ProfileStore.HasLoginPassword(initial);

        loginCard.Controls.AddRange([
            Label("登录邮箱", 16, 12), emailFrame, copyEmail,
            Label("登录密码 · 明文保存在本机账号库", 16, 77), passwordFrame, showPassword, copyPassword, clearPassword]);

        var keyCard = new SurfaceCard { Bounds = new(18, 268, 524, 194) };
        var org = new ProductTextBox { MaxLength = 100, Text = initial.KeyLabel };
        var orgFrame = new InputFrame(org) { Bounds = new(16, 40, 492, 37) };
        var key = new ProductTextBox { UseSystemPasswordChar = true, MaxLength = 4096,
            PlaceholderText = initial.ProtectedKey != null ? "已保存，粘贴新密钥可替换" : "粘贴 PEN_CLI_KEY" };
        var keyFrame = new InputFrame(key) { Bounds = new(16, 105, 492, 37) };
        var copyKey = Button("复制已存密钥", 16, 148, 132);
        var clearKey = Button("清除密钥", 156, 148, 104);
        copyKey.Enabled = clearKey.Enabled = initial.ProtectedKey != null;
        keyCard.Controls.AddRange([
            Label("组织名称（可选）", 16, 12), orgFrame,
            Label("开发者密钥", 16, 77), keyFrame, copyKey, clearKey]);

        var msg = new Label { Bounds = new(22, 468, 398, 48), ForeColor = Look.Muted, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        var save = Button("保存凭据", 430, 482, 112, true);

        Slot Current() => store.Read().Slots.Single(s => s.Id == initial.Id);
        copyEmail.Click += (_, _) => { if (initial.Email != null) { Clipboard.SetText(initial.Email); msg.Text = "已复制账号邮箱。"; } };
        showPassword.Click += (_, _) =>
        {
            try
            {
                var current = Current();
                if (password.TextLength == 0 && ProfileStore.HasLoginPassword(current)) password.Text = ProfileStore.ReadLoginPassword(current);
                password.UseSystemPasswordChar = !password.UseSystemPasswordChar;
                showPassword.Text = password.UseSystemPasswordChar ? "显示" : "隐藏";
            }
            catch (Exception e) { msg.Text = e.Message; }
        };
        copyPassword.Click += (_, _) => Copy(() => ProfileStore.ReadLoginPassword(Current()), "已复制账号密码。", msg);
        copyKey.Click += (_, _) => Copy(() => ProfileStore.ReadDeveloperKey(Current()), "已复制开发者密钥。", msg);
        save.Click += (_, _) =>
        {
            try
            {
                var current = Current();
                string? passwordValue = password.Text.Length == 0 && ProfileStore.HasLoginPassword(current) ? ProfileStore.ReadLoginPassword(current) : password.Text;
                string? keyValue = key.Text.Length == 0 && current.ProtectedKey != null ? ProfileStore.ReadDeveloperKey(current) : key.Text;
                store.SetLoginPassword(initial.Id, string.IsNullOrEmpty(passwordValue) ? null : passwordValue);
                store.SetDeveloperKey(initial.Id, string.IsNullOrEmpty(keyValue) ? null : keyValue, org.Text);
                DialogResult = DialogResult.OK;
            }
            catch (Exception e) { msg.Text = e.Message; }
        };
        clearPassword.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "清除这个账号在本机保存的登录密码？", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            try { store.SetLoginPassword(initial.Id, null); password.Clear(); copyPassword.Enabled = clearPassword.Enabled = false; msg.Text = "已清除账号密码。"; }
            catch (Exception e) { msg.Text = e.Message; }
        };
        clearKey.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "清除这个账号在本机保存的密钥？", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            try { store.SetDeveloperKey(initial.Id, null, null); key.Clear(); org.Clear(); copyKey.Enabled = clearKey.Enabled = false; msg.Text = "已清除开发者密钥。"; }
            catch (Exception e) { msg.Text = e.Message; }
        };
        Controls.AddRange([heading, intro, loginCard, keyCard, msg, save]);
        AcceptButton = save;
    }

    private static Label Heading(string text, float size, bool strong = false) => new() {
        Text = text, Font = Look.Font(size, strong), ForeColor = strong ? Look.Ink : Look.Muted, AutoEllipsis = true
    };
    private static Label Label(string text, int x, int y) => new() { Text = text, Bounds = new(x, y, 480, 23), Font = Look.Font(8.5f, true), ForeColor = Look.Ink };
    private static ActionButton Button(string text, int x, int y, int width, bool primary = false) => new(text) {
        Bounds = new(x, y, width, 34), Fill = primary ? Look.Purple : Color.White, Ink = primary ? Color.White : Look.Ink, Stroke = primary ? null : Look.Edge
    };
    private static void Copy(Func<string> value, string success, Label message)
    {
        try { Clipboard.SetText(value()); message.Text = success; }
        catch (Exception) { message.Text = "复制失败，请检查 Windows 用户或剪贴板后重试。"; }
    }
}
