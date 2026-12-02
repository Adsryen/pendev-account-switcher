using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PenAccounts;

internal sealed class McpPage : WorkspacePage
{
    private readonly Func<LocalMcpConfig> detect;
    private readonly Action<string> copy;
    private readonly ProductTextBox preview = new() { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.None, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, Font = new Font("Consolas", 9f), TabStop = true, AccessibleName = "本机配置 JSON" };
    private readonly Label source = Caption(), status = Caption(), help = Caption();
    private readonly ProductComboBox listen = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 126, AccessibleName = "监听地址" };
    private readonly NumericUpDown port = new() { Minimum = 1024, Maximum = 65535, Value = 17834, Width = 80, AccessibleName = "监听端口" };
    private readonly ProductTextBox address = new() { Dock = DockStyle.Fill, AccessibleName = "客户端连接地址" };
    private readonly ActionButton local = Action("复制配置", "copy", 108, true), toggle = Action("启动代理", "plug", 110, true), remote = Action("复制远程配置", "copy", 146);
    private McpBridge? service;
    private Task change = Task.CompletedTask;
    internal bool NeedsShutdown => service != null || !change.IsCompleted;

    internal McpPage(Func<LocalMcpConfig> detect, Action<string> copy)
        : base("MCP 连接", "复制桌面客户端的配置，或通过 HTTP 连接本机的 Pen。")
    {
        this.detect = detect;
        this.copy = copy;
        AccessibleName = "MCP 页面";
        var desktop = Section("本机配置", "terminal", "stdio");
        Append(desktop, source, 7);
        var code = new Panel { Dock = DockStyle.Top, Height = 94, Padding = new Padding(10, 7, 4, 7), BackColor = Look.Code };
        preview.BackColor = Look.Code;
        code.Controls.Add(preview);
        Append(desktop, code, 8);
        var refresh = Action("重新检测", "refresh", 106);
        Append(desktop, Row(local, refresh));
        var proxy = Section("远程代理", "plug", "Streamable HTTP");
        listen.Items.AddRange(["127.0.0.1", "0.0.0.0"]);
        listen.SelectedIndex = 0;
        var fields = new TableLayoutPanel { ColumnCount = 3, RowCount = 2, Dock = DockStyle.Top, AutoSize = true };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Control[] inputs = [listen, port, address];
        for (int i = 0; i < inputs.Length; i++) {
            var field = inputs[i];
            fields.Controls.Add(Caption(field.AccessibleName!), i, 0);
            var visual = field is TextBoxBase ? new InputFrame(field) { Dock = DockStyle.Fill } : field;
            visual.Margin = new Padding(0, 4, i == 2 ? 0 : 10, 0);
            fields.Controls.Add(visual, i, 1);
        }
        Append(proxy, fields, 7); Append(proxy, help, 7); Append(proxy, Row(toggle, remote)); Append(proxy, status);
        local.Click += (_, _) => Copy(preview.Text, source, "已复制本机配置。");
        refresh.Click += (_, _) => RefreshLocal();
        listen.SelectedIndexChanged += (_, _) => ResetAddress();
        port.ValueChanged += (_, _) => ResetAddress();
        toggle.Click += (_, _) => { if (change.IsCompleted) change = Change(); };
        remote.Click += (_, _) => {
            if (service == null) return;
            var cfg = new { name = "pencil", transport = "streamable-http", url = service.Endpoint, headers = new { Authorization = "Bearer " + service.Token } };
            Copy(JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }), status, "已复制远程配置，含本次代理令牌。");
        };
        remote.Enabled = false;
        status.Text = "代理已停止";
        ResetAddress();
        RefreshLocal();
        FinishLayout();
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
    private void Copy(string text, Label feedback, string message)
    {
        try { copy(text); feedback.Text = message; }
        catch (ExternalException) { feedback.Text = "剪贴板正忙，请重试。"; }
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
