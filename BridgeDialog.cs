using System.Text.Json;

namespace PenAccounts;

internal sealed class BridgeDialog : Form
{
    private McpBridge? service;
    private bool changing;
    private readonly Button toggle = new() { Text = "启动代理", AutoSize = true };
    private readonly Button copy = new() { Text = "复制远程配置", AutoSize = true, Enabled = false };
    private readonly NumericUpDown port = new() { Minimum = 1024, Maximum = 65535, Value = 17834, Width = 86 };
    private readonly Label status = new() { Text = "已停止", Dock = DockStyle.Fill, AutoSize = true };
    private readonly TextBox how = new() { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill, BackColor = Color.White, ScrollBars = ScrollBars.Vertical };

    internal BridgeDialog()
    {
        Shown += (_, _) => Appearance.Apply(this);
        Text = "远程 MCP 代理"; Font = Look.Font(9); AutoScaleMode = AutoScaleMode.Dpi; StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(590, 265); MinimumSize = new(490, 245); ShowInTaskbar = false;
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16), ColumnCount = 1, RowCount = 3 };
        grid.RowStyles.Add(new(SizeType.AutoSize)); grid.RowStyles.Add(new(SizeType.Percent, 100)); grid.RowStyles.Add(new(SizeType.AutoSize));
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        row.Controls.AddRange([new Label { Text = "本机端口", AutoSize = true, Margin = new(0,6,5,0) }, port, toggle, copy]);
        grid.Controls.Add(row,0,0); grid.Controls.Add(how,0,1); grid.Controls.Add(status,0,2); Controls.Add(grid);
        void Instructions() => how.Text = $"在远程客户端所在的电脑运行（将方括号连同文字替换为实际值）\r\n\r\nssh -N -L 127.0.0.1:{port.Value}:127.0.0.1:{port.Value} [用户名]@[Windows主机]\r\n\r\n需要 Windows 主机已启用 SSH。保持隧道与此窗口打开，然后在客户端导入远程配置。关闭此窗口即停止代理。";
        Instructions(); port.ValueChanged += (_,_) => Instructions();
        toggle.Click += async (_,_) => await Change();
        copy.Click += (_,_) => {
            if (service == null) return;
            var cfg = new { name = "pencil", transport = "streamable-http", url = service.Endpoint, headers = new { Authorization = "Bearer " + service.Token } };
            try { Clipboard.SetText(JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true })); status.Text = "已复制远程配置（含本次代理令牌）。"; }
            catch (System.Runtime.InteropServices.ExternalException) { status.Text = "剪贴板正忙，请重试。"; }
        };
        FormClosing += async (_, e) => {
            if (changing) { e.Cancel = true; return; }
            if (service != null) { e.Cancel = true; await Change(); if (!IsDisposed && service == null) BeginInvoke(Close); }
        };
    }
    private async Task Change()
    {
        changing = true; toggle.Enabled = copy.Enabled = port.Enabled = false;
        try
        {
            if (service == null)
            {
                var config = LocalMcpConfig.Detect();
                if (config.Command == null) { status.Text = config.Message; return; }
                service = await McpBridge.Start(config.Command, LocalMcpConfig.Arguments, (int)port.Value);
                status.Text = "运行中　" + service.Endpoint;
            }
            else { var previous = service; service = null; await previous.DisposeAsync(); status.Text = "已停止，本次令牌已失效。"; }
        }
        catch (Exception e) { status.Text = e.GetBaseException().Message; }
        finally { changing = false; toggle.Enabled = true; port.Enabled = service == null; copy.Enabled = service != null; toggle.Text = service == null ? "启动代理" : "停止代理"; }
    }
}
