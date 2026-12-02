namespace PenAccounts;

internal sealed class DeveloperKeyDialog : Form
{
    internal DeveloperKeyDialog(ProfileStore store, Slot initial)
    {
        Shown += (_, _) => Appearance.Apply(this);
        Text = "账号凭据 · " + initial.Name; StartPosition = FormStartPosition.CenterParent;
        Font = Look.Font(9); AutoScaleMode = AutoScaleMode.Dpi; FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new(500, 410); MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        var email = new TextBox { Bounds = new(16, 36, 376, 27), ReadOnly = true, Text = initial.Email ?? "尚未记录邮箱" };
        var copyEmail = Button("复制邮箱", 400, 35, 84);
        var password = new TextBox { Bounds = new(16, 91, 376, 27), UseSystemPasswordChar = true, MaxLength = 256,
            PlaceholderText = initial.ProtectedPassword != null ? "已保存，输入新密码可替换" : "输入账号密码" };
        var showPassword = Button("显示", 400, 90, 84);
        var copyPassword = Button("复制已存密码", 16, 126, 126);
        var clearPassword = Button("清除密码", 150, 126, 96);
        copyPassword.Enabled = clearPassword.Enabled = initial.ProtectedPassword != null;

        var org = new TextBox { Bounds = new(16, 206, 468, 27), MaxLength = 100, Text = initial.KeyLabel };
        var key = new TextBox { Bounds = new(16, 260, 468, 27), UseSystemPasswordChar = true, MaxLength = 4096,
            PlaceholderText = initial.ProtectedKey != null ? "已保存，粘贴新密钥可替换" : "粘贴 PEN_CLI_KEY" };
        var msg = new Label { Bounds = new(16, 294, 468, 37), ForeColor = Look.Muted, AutoEllipsis = true };
        var save = Button("保存", 390, 354, 94, true);
        var copyKey = Button("复制已存密钥", 16, 354, 132);
        var clearKey = Button("清除密钥", 156, 354, 100);
        copyKey.Enabled = clearKey.Enabled = initial.ProtectedKey != null;

        Slot Current() => store.Read().Slots.Single(s => s.Id == initial.Id);
        copyEmail.Click += (_, _) => { if (initial.Email != null) { Clipboard.SetText(initial.Email); msg.Text = "已复制账号邮箱。"; } };
        showPassword.Click += (_, _) =>
        {
            try
            {
                var current = Current();
                if (password.TextLength == 0 && current.ProtectedPassword != null) password.Text = ProfileStore.ReadLoginPassword(current);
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
                string? passwordValue = password.Text.Length == 0 && current.ProtectedPassword != null ? ProfileStore.ReadLoginPassword(current) : password.Text;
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
        Controls.AddRange([
            Label("登录邮箱", 16, 11), email, copyEmail,
            Label("登录密码（Windows DPAPI 加密保存）", 16, 66), password, showPassword, copyPassword, clearPassword,
            Divider(16, 177, 468), Label("组织名称（可选）", 16, 181), org,
            Label("开发者密钥", 16, 237), key, msg, save, copyKey, clearKey]);
        AcceptButton = save;
    }

    private static Label Label(string text, int x, int y) => new() { Text = text, Bounds = new(x, y, 460, 23) };
    private static Panel Divider(int x, int y, int width) => new() { Bounds = new(x, y, width, 1), BackColor = Look.Edge };
    private static ActionButton Button(string text, int x, int y, int width, bool primary = false) => new(text) {
        Bounds = new(x, y, width, 34), Fill = primary ? Look.Purple : Color.White, Ink = primary ? Color.White : Look.Ink, Stroke = primary ? null : Look.Edge
    };
    private static void Copy(Func<string> value, string success, Label message)
    {
        try { Clipboard.SetText(value()); message.Text = success; }
        catch (Exception) { message.Text = "复制失败，请检查 Windows 用户或剪贴板后重试。"; }
    }
}
