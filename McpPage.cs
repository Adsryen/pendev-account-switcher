using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PenAccounts;

internal sealed class McpPage : UserControl
{
    private readonly Func<LocalMcpConfig> detect;
    private readonly Action<string> copy;
    private readonly TextBox preview = new() { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Height = 128, AccessibleName = "本机配置 JSON" };
    private readonly Label source = Caption(), status = Caption(), help = Caption();
    private readonly ComboBox listen = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 126, AccessibleName = "监听地址" };
    private readonly NumericUpDown port = new() { Minimum = 1024, Maximum = 65535, Value = 17834, Width = 80, AccessibleName = "监听端口" };
    private readonly TextBox address = new() { Dock = DockStyle.Fill, AccessibleName = "客户端连接地址" };
    private readonly ActionButton local = new("复制配置"), toggle = new("启动代理"), remote = new("复制远程配置");
    private McpBridge? service;
    private Task change = Task.CompletedTask;
    internal bool NeedsShutdown => service != null || !change.IsCompleted;

    internal McpPage(Func<LocalMcpConfig> detect, Action<string> copy)
    {
        this.detect = detect;
        this.copy = copy;
        AccessibleName = "MCP 页面";
        BackColor = Look.Canvas;
        AutoScroll = true;
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(24, 18, 24, 18) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Add(Control control, int gap = 6)
        {
            int row = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            control.Margin = new Padding(0, 0, 0, gap);
            grid.Controls.Add(control, 0, row);
        }
        Add(new Label { Text = "MCP", Font = Look.Font(22, true), AutoSize = true });
        Add(Heading("本机配置 · stdio"));
        Add(source);
        preview.Dock = DockStyle.Top;
        Add(preview);
        var refresh = new ActionButton("重新检测");
        Add(Row(local, refresh), 16);
        Add(Heading("远程代理 · Streamable HTTP"));
        listen.Items.AddRange(["127.0.0.1", "0.0.0.0"]);
        listen.SelectedIndex = 0;
        Add(Row(Field("监听地址"), listen, Field("端口"), port));
        Add(Field("客户端连接地址"), 2);
        Add(address);
        Add(help);
        Add(Row(toggle, remote));
        Add(status);
        Controls.Add(grid);
        local.Click += (_, _) => Copy(preview.Text, "已复制本机配置。");
        refresh.Click += (_, _) => RefreshLocal();
        listen.SelectedIndexChanged += (_, _) => ResetAddress();
        port.ValueChanged += (_, _) => ResetAddress();
        toggle.Click += (_, _) => { if (change.IsCompleted) change = Change(); };
        remote.Click += (_, _) => {
            if (service == null) return;
            var cfg = new { name = "pencil", transport = "streamable-http", url = service.Endpoint, headers = new { Authorization = "Bearer " + service.Token } };
            Copy(JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }), "已复制远程配置，含本次代理令牌。");
        };
        remote.Enabled = false;
        status.Text = "代理已停止";
        ResetAddress();
        RefreshLocal();
    }
    private static Label Caption() => new() { AutoSize = true, ForeColor = Look.Muted, Dock = DockStyle.Fill };
    private static Label Heading(string title) => new() { Text = title, Font = Look.Font(12, true), ForeColor = Look.Ink, AutoSize = true };
    private static Label Field(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(0, 5, 6, 0) };
    private static FlowLayoutPanel Row(params Control[] children)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        foreach (var c in children) { if (c is ActionButton) c.Size = new Size(122, 33); row.Controls.Add(c); }
        return row;
    }
    private void RefreshLocal()
    {
        var cfg = detect();
        source.Text = cfg.Message;
        preview.Text = cfg.Json ?? "";
        local.Enabled = cfg.Json != null;
    }
    private void ResetAddress()
    {
        bool external = listen.SelectedIndex == 1;
        address.ReadOnly = !external;
        address.Text = $"http://{(external ? Environment.MachineName : "127.0.0.1")}:{port.Value}/mcp";
        help.Text = external ? "所有 IPv4 网卡可接入。填入客户端可达的地址；公网映射请使用 HTTPS 反向代理或 VPN。" : "仅本机可连接。远程客户端可通过 SSH 隧道连接。";
    }
    internal static Uri ClientEndpoint(string input)
    {
        if (!Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Port < 1 ||
            uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4) || uri.IsLoopback || uri.Host == "0.0.0.0" ||
            uri.AbsolutePath is not ("/mcp" or "/") || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
            throw new ArgumentException("请输入客户端可达的 HTTP 或 HTTPS 地址，例如 https://pen.example.com/mcp。");
        return new UriBuilder(uri) { Path = "/mcp" }.Uri;
    }
    private void Copy(string text, string message)
    {
        try { copy(text); status.Text = message; }
        catch (ExternalException) { status.Text = "剪贴板正忙，请重试。"; }
    }
    private async Task Change()
    {
        toggle.Enabled = remote.Enabled = listen.Enabled = port.Enabled = address.Enabled = false;
        try
        {
            if (service != null) { await Stop(); status.Text = "代理已停止，本次令牌已失效。"; }
            else
            {
                var config = detect();
                if (config.Command == null) { status.Text = config.Message; return; }
                Uri? published = listen.SelectedIndex == 1 ? ClientEndpoint(address.Text) : null;
                service = await McpBridge.Start(config.Command, LocalMcpConfig.Arguments, (int)port.Value, published);
                status.Text = $"正在监听 {listen.Text}:{port.Value}　·　{service.Endpoint}";
            }
        }
        catch (Exception e) { status.Text = e.GetBaseException().Message; }
        finally
        {
            listen.Enabled = port.Enabled = address.Enabled = service == null;
            toggle.Enabled = true; remote.Enabled = service != null;
            toggle.Text = service == null ? "启动代理" : "停止代理";
        }
    }
    private async Task Stop()
    {
        var active = service;
        service = null;
        if (active != null) await active.DisposeAsync();
    }
    internal async Task Shutdown() { await change; await Stop(); }
}
