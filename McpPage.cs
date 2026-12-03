using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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
    private readonly ProductTextBox token = new() { Dock = DockStyle.Fill, ReadOnly = true, UseSystemPasswordChar = true, AccessibleName = "代理令牌" };
    private readonly ProductToggle autoStart = new() { Text = "程序运行后自动启动 MCP 代理", AccessibleName = "自动启动 MCP 代理", Margin = new Padding(0, 2, 0, 0) };
    private readonly ActionButton local = Action("复制配置", "copy", 108, true), toggle = Action("启动代理", "plug", 110, true), remote = Action("复制代理配置", "copy", 146),
        copyToken = Action("复制令牌", "copy", 106), showToken = Action("显示", "eye", 80);
    private readonly string settingsFile;
    private McpBridge? service;
    private Task change = Task.CompletedTask;
    private bool applyingSettings;
    internal bool NeedsShutdown => service != null || !change.IsCompleted;
    internal string ProxyStatus => status.Text;

    internal McpPage(Func<LocalMcpConfig> detect, Action<string> copy, string? settingsFile = null)
        : base("MCP 连接", "复制桌面客户端的配置，或通过 HTTP 连接本机的 Pen。")
    {
        this.detect = detect;
        this.copy = copy;
        this.settingsFile = settingsFile ?? McpProxySettings.DefaultPath;
        AccessibleName = "MCP 页面";
        var desktop = Section("本机配置", "terminal", "stdio");
        Append(desktop, source, 7);
        var code = new Panel { Dock = DockStyle.Top, Height = 94, Padding = new Padding(10, 7, 4, 7), BackColor = Look.Code };
        preview.BackColor = Look.Code;
        code.Controls.Add(preview);
        Append(desktop, code, 8);
        var refresh = Action("重新检测", "refresh", 106);
        Append(desktop, Row(local, refresh));
        var proxy = Section("MCP 代理", "plug", "Streamable HTTP");
        listen.Items.AddRange(["127.0.0.1", "0.0.0.0"]);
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
        Append(proxy, fields, 7); Append(proxy, help, 7); Append(proxy, autoStart, 8);
        var tokenFields = new TableLayoutPanel { ColumnCount = 3, RowCount = 2, Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        tokenFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        tokenFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tokenFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tokenFields.Controls.Add(Caption("访问令牌"), 0, 0); tokenFields.SetColumnSpan(tokenFields.GetControlFromPosition(0, 0)!, 3);
        var tokenFrame = new InputFrame(token) { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 10, 0) };
        copyToken.Margin = new Padding(0, 4, 8, 0); showToken.Margin = new Padding(0, 4, 0, 0);
        tokenFields.Controls.Add(tokenFrame, 0, 1); tokenFields.Controls.Add(copyToken, 1, 1); tokenFields.Controls.Add(showToken, 2, 1);
        Append(proxy, tokenFields, 8); Append(proxy, Row(toggle, remote)); Append(proxy, status);
        local.Click += (_, _) => Copy(preview.Text, source, "已复制本机配置。");
        refresh.Click += (_, _) => RefreshLocal();
        listen.SelectedIndexChanged += (_, _) => ResetAddress();
        port.ValueChanged += (_, _) => ResetAddress();
        address.TextChanged += (_, _) => SaveSettings();
        autoStart.CheckedChanged += (_, _) => SaveSettings();
        toggle.Click += (_, _) => { if (change.IsCompleted) change = Change(); };
        remote.Click += (_, _) => {
            if (service == null) return;
            Copy(ProxyConfig(service.Endpoint, service.Token), status, "已复制代理配置，含本次代理令牌。");
        };
        copyToken.Click += (_, _) => { if (token.TextLength > 0) Copy(token.Text, status, "已复制代理令牌。"); };
        showToken.Click += (_, _) => {
            token.UseSystemPasswordChar = !token.UseSystemPasswordChar;
            showToken.Text = token.UseSystemPasswordChar ? "显示" : "隐藏";
        };
        remote.Enabled = copyToken.Enabled = showToken.Enabled = false;
        status.Text = "代理已停止";
        ApplySettings();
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
        string host = external && Uri.TryCreate(address.Text, UriKind.Absolute, out var current) && current.HostNameType == UriHostNameType.IPv4 && !current.IsLoopback && current.Host != "0.0.0.0"
            ? current.Host : external ? DefaultIPv4() : "127.0.0.1";
        address.Text = $"http://{host}:{port.Value}/mcp";
        help.Text = external ? "所有 IPv4 网卡可接入。客户端地址使用可达的 IPv4；公网映射请使用 HTTPS 反向代理或 VPN。" : "仅本机可连接。远程客户端可通过 SSH 隧道连接。";
        SaveSettings();
    }

    private void ApplySettings()
    {
        applyingSettings = true;
        try
        {
            var saved = McpProxySettings.Load(settingsFile);
            listen.SelectedItem = saved.ListenAddress;
            if (listen.SelectedIndex < 0) listen.SelectedIndex = 0;
            port.Value = saved.Port;
            bool external = listen.SelectedIndex == 1;
            address.ReadOnly = !external;
            address.Text = external && saved.ClientAddress != null
                ? saved.ClientAddress
                : $"http://{(external ? DefaultIPv4() : "127.0.0.1")}:{saved.Port}/mcp";
            help.Text = external ? "所有 IPv4 网卡可接入。客户端地址使用可达的 IPv4；公网映射请使用 HTTPS 反向代理或 VPN。" : "仅本机可连接。远程客户端可通过 SSH 隧道连接。";
            autoStart.Checked = saved.AutoStart;
        }
        finally { applyingSettings = false; }
    }

    private void SaveSettings()
    {
        if (applyingSettings || listen.SelectedIndex < 0) return;
        try
        {
            McpProxySettings.Save(new(listen.Text, (int)port.Value, listen.SelectedIndex == 1 ? address.Text : null, autoStart.Checked), settingsFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            status.Text = "MCP 代理设置保存失败：" + e.Message;
        }
    }
    internal static Uri ClientEndpoint(string input)
    {
        if (!Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Port < 1 ||
            uri.HostNameType != UriHostNameType.IPv4 || uri.IsLoopback || uri.Host == "0.0.0.0" ||
            uri.AbsolutePath is not ("/mcp" or "/") || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
            throw new ArgumentException("请输入客户端可达的 IPv4 地址，例如 http://192.168.1.20:17834/mcp。");
        return new UriBuilder(uri) { Path = "/mcp" }.Uri;
    }
    internal static string DefaultIPv4()
    {
        try
        {
            using var route = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            route.Connect(IPAddress.Parse("1.1.1.1"), 53);
            if (route.LocalEndPoint is IPEndPoint endpoint && !IPAddress.IsLoopback(endpoint.Address)) return endpoint.Address.ToString();
        }
        catch (SocketException) { }
        return PreferredIPv4(NetworkInterface.GetAllNetworkInterfaces()
            .Where(nic => nic.OperationalStatus == OperationalStatus.Up && nic.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .SelectMany(nic => nic.GetIPProperties().UnicastAddresses)
            .Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(address => address.Address));
    }

    internal static string PreferredIPv4(IEnumerable<IPAddress> addresses)
    {
        var candidates = addresses.Where(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address) &&
            !address.GetAddressBytes().Take(2).SequenceEqual(new byte[] { 169, 254 })).Distinct().ToList();
        return (candidates.FirstOrDefault(IsPrivateIPv4) ?? candidates.FirstOrDefault() ?? IPAddress.Loopback).ToString();
    }

    private static bool IsPrivateIPv4(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        return bytes[0] == 10 || bytes[0] == 192 && bytes[1] == 168 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31;
    }

    internal static string ProxyConfig(string endpoint, string token) => JsonSerializer.Serialize(new {
        name = "pencil", transport = "streamable-http", url = endpoint, headers = new { Authorization = "Bearer " + token }
    }, new JsonSerializerOptions { WriteIndented = true });
    private void Copy(string text, Label feedback, string message)
    {
        try { copy(text); feedback.Text = message; }
        catch (ExternalException) { feedback.Text = "剪贴板正忙，请重试。"; }
    }
    private async Task Change()
    {
        toggle.Enabled = remote.Enabled = copyToken.Enabled = showToken.Enabled = listen.Enabled = port.Enabled = address.Enabled = false;
        try
        {
            if (service != null) { await Stop(); token.Text = ""; token.UseSystemPasswordChar = true; showToken.Text = "显示"; status.Text = "代理已停止，本次令牌已失效。"; }
            else
            {
                var config = detect();
                if (config.Command == null) { status.Text = config.Message; return; }
                Uri? published = listen.SelectedIndex == 1 ? ClientEndpoint(address.Text) : null;
                service = await McpBridge.Start(config.Command, LocalMcpConfig.Arguments, (int)port.Value, published);
                token.Text = service.Token;
                status.Text = $"正在监听 {listen.Text}:{port.Value}　·　{service.Endpoint}";
            }
        }
        catch (Exception e) { status.Text = e.GetBaseException().Message; }
        finally
        {
            if (service == null) { token.Text = ""; token.UseSystemPasswordChar = true; showToken.Text = "显示"; }
            listen.Enabled = port.Enabled = address.Enabled = service == null;
            toggle.Enabled = true; remote.Enabled = copyToken.Enabled = showToken.Enabled = service != null;
            toggle.Text = service == null ? "启动代理" : "停止代理";
        }
    }
    internal async Task StartAutomatically()
    {
        if (!autoStart.Checked || service != null) return;
        await change;
        if (service != null) return;
        change = Change();
        await change;
    }
    private async Task Stop()
    {
        var active = service;
        service = null;
        if (active != null) await active.DisposeAsync();
    }
    internal async Task Shutdown() { await change; await Stop(); }
}
