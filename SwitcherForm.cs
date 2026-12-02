namespace PenAccounts;

internal sealed class SwitcherForm : Form
{
    private readonly ProfileStore store;
    private readonly Func<bool> running;
    private readonly Action launch;
    private readonly Func<Task<bool>> closePen;
    private readonly ListView list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
        MultiSelect = false, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, BorderStyle = BorderStyle.FixedSingle,
        AccessibleName = "本机账号配置" };
    private readonly Label active = new() { AutoSize = true, Font = new Font("Microsoft YaHei UI", 16, FontStyle.Bold) };
    private readonly Label info = new() { AutoSize = true, ForeColor = Color.FromArgb(69, 80, 95) };
    private readonly Label feedback = new() { AutoSize = true, ForeColor = Color.FromArgb(48, 81, 111), MaximumSize = new Size(680, 0) };
    private readonly Button add = Btn("添加账号…"), rename = Btn("重命名…"), back = Btn("切回上一个"), start = Btn("打开 Pen"),
        change = Btn("切换并启动 Pen"), repair = Btn("恢复中断的切换");
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 1500 };
    private Catalog? state;
    private bool busy;
    private Guid? SelectedId => list.SelectedItems.Count == 1 ? (Guid)list.SelectedItems[0].Tag! : null;
    private static Button Btn(string text) => new() { Text = text, AutoSize = true, MinimumSize = new Size(90, 34), Padding = new Padding(6, 1, 6, 1) };

    public SwitcherForm(ProfileStore store, Func<bool> running, Action launch, Func<Task<bool>>? closePen = null)
    {
        this.store = store;
        this.running = running;
        this.launch = launch;
        this.closePen = closePen ?? PenClient.CloseGracefully;
        Text = "Pen 账号切换器";
        Font = new Font("Microsoft YaHei UI", 9F);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(740, 460);
        MinimumSize = new Size(680, 470);
        BackColor = Color.White;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22, 18, 22, 16), ColumnCount = 1, RowCount = 6 };
        for (int i = 0; i < 6; i++) layout.RowStyles.Add(i == 2 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.Controls.Add(active, 0, 0);
        info.Margin = new Padding(3, 2, 3, 14);
        layout.Controls.Add(info, 0, 1);
        list.Columns.Add("账号配置", 360);
        list.Columns.Add("状态", 170);
        list.Resize += (_, _) => list.Columns[0].Width = Math.Max(175, list.ClientSize.Width - list.Columns[1].Width - 8);
        layout.Controls.Add(list, 0, 2);
        var tools = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        tools.Controls.AddRange([add, rename, back, repair]);
        layout.Controls.Add(tools, 0, 3);
        feedback.Margin = new Padding(3, 5, 3, 8);
        feedback.Text = "新账号首次在 Pen 内登录，之后可以直接切换。";
        layout.Controls.Add(feedback, 0, 4);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        change.BackColor = Color.FromArgb(32, 89, 145);
        change.ForeColor = Color.White;
        change.FlatStyle = FlatStyle.Flat;
        actions.Controls.AddRange([change, start]);
        layout.Controls.Add(actions, 0, 5);
        Controls.Add(layout);
        list.SelectedIndexChanged += (_, _) => UpdateButtons();
        add.Click += (_, _) => EditName(false);
        rename.Click += (_, _) => EditName(true);
        change.Click += async (_, _) => await SwitchSelected(SelectedId);
        list.DoubleClick += async (_, _) => await SwitchSelected(SelectedId);
        back.Click += async (_, _) => await SwitchSelected(state?.Previous);
        repair.Click += async (_, _) => await SwitchSelected(null, true);
        start.Click += (_, _) => { try { launch(); } catch (Exception e) { ShowFailure(e); } };
        clock.Tick += (_, _) => UpdateButtons();
        FormClosing += (_, e) => { if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        Shown += (_, _) => { Reload(); clock.Start(); };
        FormClosed += (_, _) => clock.Dispose();
    }

    private void ShowFailure(Exception e)
    {
        feedback.Text = e.Message;
        feedback.ForeColor = Color.DarkRed;
    }

    private void Reload(Guid? select = null)
    {
        try
        {
            state = store.Read();
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (var s in state.Slots)
                {
                    string status = s.Id == state.Active ? "当前配置" : s.Id == state.Previous ? "上一个" : "可切换";
                    var row = new ListViewItem([s.Name, status]) { Tag = s.Id };
                    list.Items.Add(row);
                    if (s.Id == (select ?? state.Active)) { row.Selected = true; row.Focused = true; row.EnsureVisible(); }
                }
            }
            finally { list.EndUpdate(); }
            active.Text = state.Pending != null ? "切换等待恢复" : "当前配置 · " + state.Slots.Single(s => s.Id == state.Active).Name;
        }
        catch (Exception e) { state = null; active.Text = "无法读取账号配置"; ShowFailure(e); }
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        bool ready = state != null && state.Pending == null && !busy;
        add.Enabled = ready;
        rename.Enabled = ready && SelectedId.HasValue;
        back.Enabled = ready && state?.Previous != null;
        start.Enabled = ready;
        change.Enabled = ready && SelectedId.HasValue && SelectedId != state?.Active;
        repair.Visible = state?.Pending != null;
        repair.Enabled = !busy;
        if (!busy) info.Text = running() ? "Pen 正在运行 · 切换时会请求正常退出" : "Pen 已关闭";
    }

    private void EditName(bool edit)
    {
        var existing = edit ? state?.Slots.Find(s => s.Id == SelectedId) : null;
        if (edit && existing == null) return;
        using var dialog = new Form { Text = edit ? "重命名账号配置" : "添加账号配置", Font = Font,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            ClientSize = new Size(380, 135), MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false };
        var name = new TextBox { Left = 16, Top = 37, Width = 348, Text = existing?.Name ?? "", MaxLength = 48, AccessibleName = "配置名称" };
        var save = Btn("保存");
        save.Location = new Point(171, 82); save.DialogResult = DialogResult.OK;
        var cancel = Btn("取消");
        cancel.Location = new Point(270, 82); cancel.DialogResult = DialogResult.Cancel;
        dialog.Controls.AddRange([new Label { Text = "配置名称", AutoSize = true, Left = 16, Top = 10 }, name, save, cancel]);
        dialog.AcceptButton = save; dialog.CancelButton = cancel;
        dialog.Shown += (_, _) => { name.Select(); name.SelectAll(); };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { var slot = store.NameSlot(name.Text, existing?.Id); Reload(slot.Id); feedback.ForeColor = SystemColors.ControlText; feedback.Text = edit ? "名称已保存。" : "配置已创建。选择“切换并启动 Pen”完成首次登录。"; }
        catch (Exception e) { ShowFailure(e); }
    }

    private async Task SwitchSelected(Guid? target, bool recover = false)
    {
        if (busy || state == null || (!recover && (!target.HasValue || target == state.Active))) return;
        bool requestClose = running();
        if (requestClose && MessageBox.Show(this, "请先保存 Pen 中的文档。现在请求 Pen 正常退出并切换配置？",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        busy = true;
        UpdateButtons();
        try
        {
            info.Text = "正在等待 Pen 退出…";
            if (requestClose && !await closePen()) throw new IOException("Pen 仍在运行。请保存文档并从 Pen 菜单完全退出后重试。");
            if (recover) store.Recover(); else store.Switch(target!.Value);
            feedback.ForeColor = Color.FromArgb(30, 104, 69);
            feedback.Text = "配置已切换。";
            try { launch(); } catch (Exception e) { ShowFailure(new IOException("配置已切换。启动 Pen 失败：" + e.Message)); }
        }
        catch (Exception e) { ShowFailure(e); }
        finally { busy = false; Reload(); }
    }
}