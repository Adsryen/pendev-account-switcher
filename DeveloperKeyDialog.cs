namespace PenAccounts;

internal sealed class DeveloperKeyDialog : Form
{
    internal DeveloperKeyDialog(ProfileStore store, Slot slot)
    {
        Shown += (_, _) => Appearance.Apply(this);
        Text = "开发者密钥 · " + slot.Name; StartPosition = FormStartPosition.CenterParent;
        Font = Look.Font(9); AutoScaleMode = AutoScaleMode.Dpi; FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new(460, 218); MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        var org = new TextBox { Bounds = new(16, 38, 428, 27), MaxLength = 100, Text = slot.KeyLabel };
        var key = new TextBox { Bounds = new(16, 92, 428, 27), UseSystemPasswordChar = true, MaxLength = 4096,
            PlaceholderText = slot.ProtectedKey != null ? "已保存，粘贴新密钥可替换" : "粘贴 PEN_CLI_KEY" };
        var msg = new Label { Bounds = new(16, 124, 428, 32), ForeColor = Look.Muted, AutoEllipsis = true };
        var save = new ActionButton("保存") { Bounds = new(350, 167, 94, 34), Fill = Look.Purple, Ink = Color.White };
        var copy = new ActionButton("复制已存密钥") { Bounds = new(16, 167, 132, 34), Enabled = slot.ProtectedKey != null };
        var remove = new ActionButton("清除密钥") { Bounds = new(156, 167, 100, 34), Enabled = slot.ProtectedKey != null };
        copy.Click += (_,_) => {
            try { Clipboard.SetText(ProfileStore.ReadDeveloperKey(slot)); msg.Text = "已复制开发者密钥。"; }
            catch (Exception) { msg.Text = "复制失败，请检查 Windows 用户或剪贴板后重试。"; }
        };
        save.Click += (_,_) => {
            try {
                string value = key.Text.Length == 0 && slot.ProtectedKey != null ? ProfileStore.ReadDeveloperKey(slot) : key.Text;
                store.SetDeveloperKey(slot.Id, value, org.Text); DialogResult = DialogResult.OK;
            } catch (Exception e) { msg.Text = e.Message; }
        };
        remove.Click += (_,_) => {
            if (MessageBox.Show(this,"清除这个账号在本机保存的密钥？",Text,MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            try { store.SetDeveloperKey(slot.Id, null, null); DialogResult = DialogResult.OK; } catch (Exception e) { msg.Text = e.Message; }
        };
        Controls.AddRange([new Label { Text = "组织名称（可选）", Bounds = new(16, 12, 420, 23) }, org,
            new Label { Text = "开发者密钥", Bounds = new(16, 68, 420, 21) }, key, msg, save, copy, remove]);
        AcceptButton = save;
    }
}
