using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PenAccounts;

internal sealed class McpPage : WorkspacePage
{
    private readonly Func<LocalMcpConfig> detect;
    private readonly Action<string> copy;
    private readonly ProductScrollTextBox preview = new("本机配置 JSON") { Dock = DockStyle.Fill, Font = new Font("Consolas", 9f) };
    private readonly Label source = Caption(), status = Caption(), help = Caption(), targetHelp = Caption();
    private readonly ProductComboBox listen = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 126, AccessibleName = "监听地址" };
    private readonly ProductNumericUpDown port = new() { Minimum = 1024, Maximum = 65535, Value = 17834, Width = 80, AccessibleName = "监听端口" };
    private readonly ProductComboBox address = new() { Dock = DockStyle.Fill, AccessibleName = "客户端连接地址" };
    private readonly ProductComboBox targetMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 176, AccessibleName = "目标文件策略" };
    private readonly ProductTextBox targetFile = new() { Dock = DockStyle.Fill, ReadOnly = true, PlaceholderText = "选择一个 .pen 文件", AccessibleName = "固定目标文件" };
    private readonly ProductTextBox token = new() { Dock = DockStyle.Fill, ReadOnly = true, UseSystemPasswordChar = true, PlaceholderText = "尚未生成", AccessibleName = "代理令牌" };
    private readonly ProductScrollTextBox proxyLog = new("MCP 代理调用日志") { Dock = DockStyle.Top, Height = 118, BackColor = Look.Code, ForeColor = Look.Ink, Font = new Font("Consolas", 8.5f) };
    private readonly ProductToggle autoStart = new() { Text = "程序运行后自动启动 MCP 代理", AccessibleName = "自动启动 MCP 代理", Margin = new Padding(0, 2, 0, 0) };
    private readonly ActionButton local = Action("复制配置", "copy", 108, true), toggle = Action("启动代理", "plug", 110, true), remote = Action("复制代理配置", "copy", 146),
        tokenAction = Action("生成令牌", "refresh", 108), copyToken = Action("复制令牌", "copy", 106), showToken = Action("显示", "eye", 80),
        browseTarget = Action("选择文件", "folder", 106), copyGuide = Action("复制 AI 说明", "copy", 128),
        openProxyLog = Action("打开日志目录", "folder", 128), clearProxyLog = Action("清空日志", "close", 102);
    private readonly Queue<string> proxyLogLines = new();
    private readonly string settingsFile, logDirectory;
    private McpBridge? service;
    private string? proxyToken;
    private Task change = Task.CompletedTask;
    private bool applyingSettings, updatingAddress, contentLoaded;
    internal bool NeedsShutdown => service != null || !change.IsCompleted;
    internal bool ProxyRunning => service != null;
    internal string ProxyStatus => status.Text;
    internal event Action<bool>? ProxyRunningChanged;

    internal McpPage(Func<LocalMcpConfig> detect, Action<string> copy, string? settingsFile = null)
        : base("MCP 连接", "复制桌面客户端的配置，或通过 HTTP 连接本机的 Pen。")
    {
        this.detect = detect;
        this.copy = copy;
        this.settingsFile = settingsFile ?? McpProxySettings.DefaultPath;
        logDirectory = settingsFile == null ? McpProxyLog.DefaultDirectory : Path.Combine(Path.GetDirectoryName(this.settingsFile)!, "logs");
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
        Append(proxy, fields, 7); Append(proxy, help, 7);
        targetMode.Items.AddRange(["跟随 Pen 当前文档", "固定 .pen 文件"]);
        var targetFields = new TableLayoutPanel { ColumnCount = 3, RowCount = 2, Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        targetFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        targetFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        targetFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        targetFields.Controls.Add(Caption("目标文件策略"), 0, 0);
        targetFields.Controls.Add(Caption("固定目标文件"), 1, 0);
        targetFields.SetColumnSpan(targetFields.GetControlFromPosition(1, 0)!, 2);
        targetMode.Margin = new Padding(0, 4, 10, 0);
        var targetFrame = new InputFrame(targetFile) { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 8, 0) };
        browseTarget.Margin = new Padding(0, 4, 0, 0);
        targetFields.Controls.Add(targetMode, 0, 1); targetFields.Controls.Add(targetFrame, 1, 1); targetFields.Controls.Add(browseTarget, 2, 1);
        Append(proxy, targetFields, 6); Append(proxy, targetHelp, 7); Append(proxy, autoStart, 8);
        var tokenFields = new TableLayoutPanel { ColumnCount = 4, RowCount = 2, Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        tokenFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        tokenFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tokenFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tokenFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tokenFields.Controls.Add(Caption("访问令牌"), 0, 0); tokenFields.SetColumnSpan(tokenFields.GetControlFromPosition(0, 0)!, 4);
        var tokenFrame = new InputFrame(token) { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 10, 0) };
        tokenAction.Margin = copyToken.Margin = new Padding(0, 4, 8, 0); showToken.Margin = new Padding(0, 4, 0, 0);
        tokenFields.Controls.Add(tokenFrame, 0, 1); tokenFields.Controls.Add(tokenAction, 1, 1); tokenFields.Controls.Add(copyToken, 2, 1); tokenFields.Controls.Add(showToken, 3, 1);
        Append(proxy, tokenFields, 8); Append(proxy, Row(toggle, remote, copyGuide)); Append(proxy, status, 8);
        Append(proxy, Caption("调用日志", 8.5f, true), 5);
        var proxyLogFrame = new InputFrame(proxyLog) { Dock = DockStyle.Top, Height = 132 }; Append(proxy, proxyLogFrame, 4);
        Append(proxy, Row(openProxyLog, clearProxyLog), 0);
        local.Click += (_, _) => Copy(preview.Text, source, "已复制本机配置。");
        refresh.Click += (_, _) => RefreshLocal();
        listen.SelectedIndexChanged += (_, _) => ResetAddress();
        port.ValueChanged += (_, _) => ResetAddress();
        address.DropDown += (_, _) => SetAddressChoices(address.Text, false);
        address.TextChanged += (_, _) => SaveSettings();
        address.SelectionChangeCommitted += (_, _) => ApplyPublishedAddress();
        address.Validated += (_, _) => ApplyPublishedAddress();
        targetMode.SelectedIndexChanged += (_, _) => ApplyTargetSettings();
        targetFile.TextChanged += (_, _) => ApplyTargetSettings();
        browseTarget.Click += (_, _) => SelectTargetFile();
        copyGuide.Click += (_, _) => Copy(TargetGuide(CurrentTargetFile()), status, "已复制 MCPHub / AI 使用说明。");
        autoStart.CheckedChanged += (_, _) => SaveSettings();
        toggle.Click += (_, _) => { if (change.IsCompleted) change = Change(); };
        remote.Click += (_, _) => {
            if (service == null) return;
            Copy(ProxyConfig(service.Endpoint, service.Token), status, "已复制代理配置，含本次代理令牌。");
        };
        copyToken.Click += (_, _) => { if (token.TextLength > 0) Copy(token.Text, status, "已复制代理令牌。"); };
        tokenAction.Click += (_, _) => GenerateOrRotateToken();
        showToken.Click += (_, _) => {
            token.UseSystemPasswordChar = !token.UseSystemPasswordChar;
            showToken.Text = token.UseSystemPasswordChar ? "显示" : "隐藏";
        };
        openProxyLog.Click += (_, _) => OpenProxyLogDirectory();
        clearProxyLog.Click += (_, _) => { McpProxyLog.Clear(logDirectory); proxyLogLines.Clear(); proxyLog.Clear(); };
        remote.Enabled = false;
        status.Text = "代理已停止";
        ApplySettings();
        RefreshLocal();
        FinishLayout();
    }
    /// <summary>首次打开页面时才回载代理日志，避免把几百行 RichTextBox 文本压在启动或首次点击上。</summary>
    internal void LoadContent()
    {
        if (contentLoaded) return;
        contentLoaded = true;
        LoadProxyLog();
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
        SetAddressChoices(address.Text, true);
        help.Text = external ? "所有 IPv4 网卡可接入。客户端地址使用可达的 IPv4；公网映射请使用 HTTPS 反向代理或 VPN。" : "仅本机可连接。远程客户端可通过 SSH 隧道连接。";
        SaveSettings();
    }

    private void SetAddressChoices(string? preferred, bool updatePort)
    {
        bool external = listen.SelectedIndex == 1;
        var candidates = external ? EndpointCandidates(AvailableIPv4(), (int)port.Value).ToList()
            : new List<string> { $"http://127.0.0.1:{port.Value}/mcp" };
        string? selected = null;
        if (external && !string.IsNullOrWhiteSpace(preferred))
        {
            try
            {
                var uri = ClientEndpoint(preferred);
                selected = updatePort ? new UriBuilder(uri) { Port = (int)port.Value }.Uri.AbsoluteUri : uri.AbsoluteUri;
            }
            catch (ArgumentException) { }
        }
        selected ??= candidates.FirstOrDefault() ?? $"http://{DefaultIPv4()}:{port.Value}/mcp";
        if (!candidates.Contains(selected, StringComparer.OrdinalIgnoreCase)) candidates.Insert(0, selected);
        updatingAddress = true;
        try
        {
            address.DropDownStyle = external ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList;
            address.Items.Clear();
            address.Items.AddRange(candidates.Cast<object>().ToArray());
            address.Text = selected;
            if (address.IsHandleCreated) { address.CollapseSelection(); address.UpdateDropDownWidth(); }
        }
        finally { updatingAddress = false; }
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
            SetAddressChoices(saved.ClientAddress, false);
            help.Text = external ? "所有 IPv4 网卡可接入。客户端地址使用可达的 IPv4；公网映射请使用 HTTPS 反向代理或 VPN。" : "仅本机可连接。远程客户端可通过 SSH 隧道连接。";
            autoStart.Checked = saved.AutoStart;
            proxyToken = saved.Token;
            targetFile.Text = saved.TargetFile ?? "";
            targetMode.SelectedIndex = saved.TargetFile == null ? 0 : 1;
            UpdateTargetControls();
            UpdateTokenControls();
        }
        finally { applyingSettings = false; }
    }

    private bool SaveSettings()
    {
        if (applyingSettings || updatingAddress || listen.SelectedIndex < 0) return true;
        try
        {
            McpProxySettings.Save(new(listen.Text, (int)port.Value, listen.SelectedIndex == 1 ? address.Text : null,
                autoStart.Checked, proxyToken, CurrentTargetFile()), settingsFile);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            status.Text = "MCP 代理设置保存失败：" + e.Message;
            return false;
        }
    }

    private string? CurrentTargetFile() => targetMode.SelectedIndex == 1 ? McpProxySettings.NormalizeTargetFile(targetFile.Text) : null;

    private void SelectTargetFile()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择远程 AI 要编辑的 Pen 文件",
            Filter = "Pen 设计文件 (*.pen)|*.pen|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            FileName = targetFile.Text
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        targetFile.Text = Path.GetFullPath(dialog.FileName);
        targetMode.SelectedIndex = 1;
        ApplyTargetSettings();
    }

    private void ApplyTargetSettings()
    {
        if (applyingSettings) return;
        UpdateTargetControls();
        SaveSettings();
        service?.UpdateTargetFile(CurrentTargetFile());
    }

    private void UpdateTargetControls()
    {
        bool fixedTarget = targetMode.SelectedIndex == 1;
        targetFile.Enabled = browseTarget.Enabled = fixedTarget;
        string? selected = CurrentTargetFile();
        targetHelp.Text = selected != null
            ? $"代理已锁定 {Path.GetFileName(selected)}。外部 AI 可调用 {McpBridge.TargetToolName} 获取目标 URI。"
            : $"外部 AI 先调用 {McpBridge.TargetToolName}，再调用 get_app_state 获取 Pen 当前文档 URI。";
    }

    private void GenerateOrRotateToken()
    {
        string? previous = proxyToken;
        bool rotating = previous != null;
        string generated = McpBridge.GenerateToken();
        proxyToken = generated;
        if (!SaveSettings())
        {
            proxyToken = previous;
            UpdateTokenControls();
            return;
        }
        service?.UpdateToken(generated);
        token.UseSystemPasswordChar = true;
        showToken.Text = "显示";
        UpdateTokenControls();
        status.Text = rotating
            ? service == null ? "代理令牌已轮转，下次启动代理时生效。" : "代理令牌已轮转，旧令牌已失效。"
            : "代理令牌已生成并保存。";
    }

    private void ApplyPublishedAddress()
    {
        address.CollapseSelection();
        if (service == null || listen.SelectedIndex != 1 || updatingAddress) return;
        try
        {
            service.UpdatePublished(ClientEndpoint(address.Text));
            SaveSettings();
            status.Text = $"正在监听 {listen.Text}:{port.Value}　·　{service.Endpoint}";
        }
        catch (ArgumentException e) { status.Text = e.Message; }
    }

    private void UpdateTokenControls()
    {
        token.Text = proxyToken ?? "";
        bool available = proxyToken != null;
        tokenAction.Text = available ? "轮转令牌" : "生成令牌";
        tokenAction.Enabled = true;
        copyToken.Enabled = showToken.Enabled = available;
        remote.Enabled = service != null && available;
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
        return AvailableIPv4().FirstOrDefault()?.ToString() ?? IPAddress.Loopback.ToString();
    }

    internal static IReadOnlyList<IPAddress> AvailableIPv4()
    {
        IPAddress? preferred = null;
        try
        {
            using var route = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            route.Connect(IPAddress.Parse("1.1.1.1"), 53);
            if (route.LocalEndPoint is IPEndPoint endpoint && !IPAddress.IsLoopback(endpoint.Address)) preferred = endpoint.Address;
        }
        catch (SocketException) { }
        var addresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(nic => nic.OperationalStatus == OperationalStatus.Up && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(nic => nic.GetIPProperties().UnicastAddresses)
            .Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(address => address.Address);
        return SortIPv4(addresses, preferred);
    }

    internal static string PreferredIPv4(IEnumerable<IPAddress> addresses)
    {
        return SortIPv4(addresses).FirstOrDefault()?.ToString() ?? IPAddress.Loopback.ToString();
    }

    internal static IReadOnlyList<IPAddress> SortIPv4(IEnumerable<IPAddress> addresses, IPAddress? preferred = null) => addresses
        .Where(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address) &&
            !address.GetAddressBytes().Take(2).SequenceEqual(new byte[] { 169, 254 }))
        .Distinct()
        .OrderBy(address => preferred != null && address.Equals(preferred) ? 0 : IsPrivateIPv4(address) ? 1 : 2)
        .ThenBy(address => address.ToString(), StringComparer.Ordinal)
        .ToList();

    internal static IReadOnlyList<string> EndpointCandidates(IEnumerable<IPAddress> addresses, int port, IPAddress? preferred = null) =>
        SortIPv4(addresses, preferred).Select(address => $"http://{address}:{port}/mcp").ToList();

    private static bool IsPrivateIPv4(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        return bytes[0] == 10 || bytes[0] == 192 && bytes[1] == 168 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31;
    }

    internal static string ProxyConfig(string endpoint, string token) => JsonSerializer.Serialize(new {
        name = "pencil", transport = "streamable-http", url = endpoint, headers = new { Authorization = "Bearer " + token }
    }, new JsonSerializerOptions { WriteIndented = true });
    internal static (bool Listen, bool Port, bool Address) ProxyInputAvailability(bool running) => (!running, !running, true);
    private void Copy(string text, Label feedback, string message)
    {
        try { copy(text); feedback.Text = message; }
        catch (ExternalException) { feedback.Text = "剪贴板正忙，请重试。"; }
    }
    private async Task Change()
    {
        toggle.Enabled = remote.Enabled = tokenAction.Enabled = copyToken.Enabled = showToken.Enabled = listen.Enabled = port.Enabled = address.Enabled = false;
        try
        {
            if (service != null) { await Stop(); status.Text = "代理已停止，访问令牌保持不变。"; AppendProxyLog("MCP 代理已停止。"); }
            else
            {
                if (proxyToken == null) { status.Text = "请先生成访问令牌。"; return; }
                var config = detect();
                if (config.Command == null) { status.Text = config.Message; return; }
                Uri? published = listen.SelectedIndex == 1 ? ClientEndpoint(address.Text) : null;
                service = await McpBridge.Start(config.Command, LocalMcpConfig.Arguments, (int)port.Value, proxyToken, published, CurrentTargetFile(),
                    call => AppendProxyLog(call.Display));
                status.Text = $"正在监听 {listen.Text}:{port.Value}　·　{service.Endpoint}";
                AppendProxyLog($"MCP 代理已启动：{service.Endpoint}");
            }
        }
        catch (Exception e) { status.Text = e.GetBaseException().Message; }
        finally
        {
            var availability = ProxyInputAvailability(service != null);
            listen.Enabled = availability.Listen;
            port.Enabled = availability.Port;
            address.Enabled = availability.Address;
            toggle.Enabled = true;
            UpdateTokenControls();
            toggle.Text = service == null ? "启动代理" : "停止代理";
            ProxyRunningChanged?.Invoke(service != null);
        }
    }

    internal static string TargetGuide(string? targetFile)
    {
        string? uri = McpBridge.TargetFileUri(targetFile);
        string target = uri == null
            ? $"连接 Pencil MCP 后，先调用 {McpBridge.TargetToolName}。当前代理跟随 Pen 桌面端的活动文档；继续调用 get_app_state，取得要编辑文档的 uri，并将该 uri 用于 execute、save、browser、comments 等工具。调用方模型负责规划和调用工具。"
            : $"连接 Pencil MCP 后，先调用 {McpBridge.TargetToolName}。当前代理固定目标为 {uri}；代理会将所有接受 uri 的工具锁定到该文件。调用方模型负责规划和调用工具。";
        return target + $" 外部 Agent 连接池最多支持 {McpBridge.MaxParallelAgents} 路；每个 Agent 在所有工具调用中持续传入独立且稳定的 " +
            $"{McpBridge.AgentArgumentName}（例如 lane-1、lane-2），并通过 {McpBridge.AgentNameArgument} 设置路由与日志名称（例如订单导入、营养卡片）。" +
            $"同一标识首次设置名称后需保持一致，代理会为每路保持独立 Pencil 连接。Pen 桌面端通常把这些外部连接合并显示为一个远端客户端指针。" +
            $"需要多个可见指针时调用 {McpBridge.SpawnAgentsToolName}，由 Pen 原生 designer agents 执行各项 config 任务。多个独立 MCP 客户端也可分别设置 " +
            $"{McpBridge.AgentHeaderName} 与 {McpBridge.AgentNameHeader} 请求头。";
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
        if (active != null)
        {
            ProxyRunningChanged?.Invoke(false);
            await active.DisposeAsync();
        }
    }
    internal async Task Shutdown() { await change; await Stop(); }

    private void AppendProxyLog(string value)
    {
        if (IsDisposed || Disposing) return;
        string line = value.StartsWith("[", StringComparison.Ordinal) ? value : $"[{DateTime.Now:HH:mm:ss}] {value}";
        try { McpProxyLog.Append(line, logDirectory); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        AppendProxyLogDisplay(line);
    }

    private void AppendProxyLogDisplay(string line)
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => AppendProxyLogDisplay(line)); } catch (InvalidOperationException) { }
            return;
        }
        proxyLogLines.Enqueue(line);
        if (proxyLogLines.Count > 400)
        {
            proxyLogLines.Dequeue();
            proxyLog.Text = string.Join(Environment.NewLine, proxyLogLines) + Environment.NewLine;
        }
        else proxyLog.AppendText(line + Environment.NewLine);
        proxyLog.ScrollToEnd();
    }

    private void LoadProxyLog()
    {
        foreach (string line in McpProxyLog.LoadRecent(400, logDirectory)) proxyLogLines.Enqueue(line);
        if (proxyLogLines.Count == 0) return;
        proxyLog.Text = string.Join(Environment.NewLine, proxyLogLines) + Environment.NewLine;
        proxyLog.ScrollToEnd();
    }

    private void OpenProxyLogDirectory()
    {
        try
        {
            Directory.CreateDirectory(logDirectory);
            Process.Start(new ProcessStartInfo(logDirectory) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            status.Text = "打开日志目录失败：" + e.Message;
        }
    }
}
