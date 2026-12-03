using System.Text.Json;

namespace PenAccounts;

/// <summary>
/// 「模拟网关」页：一键把 Pen 内置 agent 的模型出口接管到本机网关，
/// 让远端调用方用自己的模型 API，同时给出可直接复制的接入配置。
/// </summary>
internal sealed class GatewayPage : WorkspacePage
{
    private readonly Action<string> copy;
    private readonly string settingsFile, mcpSettingsFile;
    private readonly ModelGateway gateway;
    private readonly Queue<string> logLines = new();
    private readonly Label hint = Caption(), status = Caption(), takeStatus = Caption(), upstreamHint = Caption();
    private readonly ProductNumericUpDown port = new() { Minimum = 1024, Maximum = 65535, Value = 18777, Width = 96, AccessibleName = "网关端口" };
    private readonly ProductTextBox baseUrl = new() { Dock = DockStyle.Fill, PlaceholderText = "https://api.example.com/v1", AccessibleName = "上游地址" };
    private readonly ProductComboBox model = new() { DropDownStyle = ComboBoxStyle.DropDown, AccessibleName = "上游模型" };
    private readonly ProductTextBox key = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, PlaceholderText = "上游 API 密钥", AccessibleName = "上游密钥" };
    private readonly ProductComboBox api = new() { Dock = DockStyle.Fill, AccessibleName = "协议" };
    private readonly ProductTextBox token = new() { Dock = DockStyle.Fill, ReadOnly = true, UseSystemPasswordChar = true, AccessibleName = "网关令牌" };
    private readonly ProductToggle autoStart = new() { Text = "程序运行后自动启动网关", AccessibleName = "自动启动网关" };
    private readonly ProductScrollTextBox log = new("网关日志") { Dock = DockStyle.Top, Height = 130, BackColor = Look.Code, ForeColor = Look.Ink, Font = new Font("Consolas", 8.5f) };
    private readonly ActionButton start = Action("启动网关", "plug", 108, true), stop = Action("停止", "close", 84), test = Action("测试上游", "refresh", 106),
        takeover = Action("一键接管", "swap", 108), restore = Action("还原", "history", 84),
        rotate = Action("生成令牌", "refresh", 108), copyToken = Action("复制令牌", "copy", 106), showKey = Action("显示", "eye", 80), showToken = Action("显示", "eye", 80),
        copyMcp = Action("复制 MCP 配置", "copy", 140), fetchModels = Action("拉取模型", "refresh", 106), copyCurl = Action("复制 curl", "copy", 108), clearLog = Action("清空日志", "close", 102);
    private GatewayConfig config = GatewayConfig.Default;
    private bool working;
    private bool applyingFields;
    private readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 600 };

    internal GatewayPage(Action<string> copy, string? settingsFile = null, string? mcpSettingsFile = null)
        : base("模拟网关", "把 Pen 内置 agent 的模型出口接到本机网关，远端调用方用自己的模型与额度。")
    {
        this.copy = copy;
        this.settingsFile = settingsFile ?? GatewaySettings.DefaultPath;
        this.mcpSettingsFile = mcpSettingsFile ?? McpProxySettings.DefaultPath;
        AccessibleName = "模拟网关页面";
        gateway = new ModelGateway(AppendLog);

        var upstream = Section("上游模型 API", "swap", "可选默认值");
        upstreamHint.Text = "远端调用方在 MCP 请求头里带模型 API 时优先用它的；这里只是没带时的默认值，两边都没有就沿用 Pen 自己的 provider。网关按原协议原样转发。";
        upstreamHint.ForeColor = Look.Muted;
        api.Items.AddRange(GatewaySettings.Apis);
        var grid = new TableLayoutPanel { ColumnCount = 2, RowCount = 0, Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AppendField(grid, "协议", api);
        AppendField(grid, "上游地址", new InputFrame(baseUrl) { Dock = DockStyle.Fill });
        var keyRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, AutoSize = true, Margin = Padding.Empty };
        keyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        keyRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        showKey.Margin = new Padding(8, 0, 0, 0);
        keyRow.Controls.Add(new InputFrame(key) { Dock = DockStyle.Fill }, 0, 0);
        keyRow.Controls.Add(showKey, 1, 0);
        AppendField(grid, "API 密钥", keyRow);
        var modelRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, AutoSize = true, Margin = Padding.Empty };
        modelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        modelRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fetchModels.Margin = new Padding(8, 0, 0, 0);
        modelRow.Controls.Add(model, 0, 0);
        modelRow.Controls.Add(fetchModels, 1, 0);
        AppendField(grid, "模型", modelRow);
        port.Width = 120;

        Append(upstream, grid, 2);
        Append(upstream, upstreamHint, 8);
        Append(upstream, autoStart, 6);
        Append(upstream, Row(start, stop, test), 8);
        Append(upstream, status, 0);

        var pen = Section("接管 Pen 内置 Agent", "plug", "一键");
        hint.Text = "接管会改写 ~/.pencil/models.json 与 ~/.pencil/agent-auth，指向本机网关；Pen 每次 spawn 都会重新读取，不需要重启。还原即写回接管前的备份。";
        hint.ForeColor = Look.Muted;
        Append(pen, hint, 8);
        Append(pen, Row(takeover, restore));
        Append(pen, takeStatus, 0);

        var access = Section("接入配置", "copy", "本机网关");
        Append(access, Caption("网关端口"), 2);
        Append(access, Row(port), 8);
        Append(access, Caption("网关令牌"), 2);
        Append(access, new InputFrame(token) { Dock = DockStyle.Fill }, 6);
        Append(access, Row(rotate, copyToken, showToken), 8);
        Append(access, Row(copyMcp, copyCurl), 0);

        var logs = Section("运行日志", "terminal", "");
        var logFrame = new InputFrame(log) { Dock = DockStyle.Top, Height = 146 };
        Append(logs, logFrame, 4); Append(logs, Row(clearLog), 0);

        start.Click += async (_, _) => await StartAsync();
        stop.Click += async (_, _) => await StopAsync();
        test.Click += async (_, _) => await TestAsync();
        fetchModels.Click += async (_, _) => await FetchModelsAsync();
        model.Leave += (_, _) => Save();
        baseUrl.Leave += (_, _) => Save();
        key.Leave += (_, _) => Save();
        baseUrl.TextChanged += Debounced;
        key.TextChanged += Debounced;
        model.TextChanged += Debounced;
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Save(); };
        showKey.Click += (_, _) => {
            key.UseSystemPasswordChar = !key.UseSystemPasswordChar;
            showKey.Text = key.UseSystemPasswordChar ? "显示" : "隐藏";
        };
        takeover.Click += (_, _) => Takeover();
        restore.Click += (_, _) => Restore();
        rotate.Click += (_, _) => Rotate();
        copyToken.Click += (_, _) => Copy(token.Text, status, "已复制网关令牌。");
        showToken.Click += (_, _) => {
            token.UseSystemPasswordChar = !token.UseSystemPasswordChar;
            showToken.Text = token.UseSystemPasswordChar ? "显示" : "隐藏";
        };
        copyMcp.Click += (_, _) => Copy(McpConfig(), status, "已复制 MCP 接入配置。");
        copyCurl.Click += (_, _) => Copy(Curl(), status, "已复制 curl 自检命令。");
        clearLog.Click += (_, _) => { logLines.Clear(); log.Clear(); };
        autoStart.CheckedChanged += (_, _) => Save();
        port.ValueChanged += (_, _) => Save();

        Apply(GatewaySettings.Load(this.settingsFile));
        RefreshTakeover();
        FinishLayout();
    }

    internal bool NeedsShutdown => gateway.Running;
    internal bool Running => gateway.Running;
    internal event Action<bool>? RunningChanged;
    internal async Task Shutdown() { GatewayRuntime.Current = null; await gateway.DisposeAsync(); }

    /// <summary>按保存的配置自动启动；已接管时顺带把网关令牌与端口同步到 Pen。</summary>
    internal async Task AutoStartAsync()
    {
        config = Collect();
        if (!config.AutoStart) return;
        await StartAsync();
        if (gateway.Running && PenProviderHandoff.Inspect().TakenOver) Takeover();
    }

    private void Apply(GatewayConfig loaded)
    {
        config = loaded;
        applyingFields = true;
        try
        {
            if (string.IsNullOrEmpty(config.Token)) config = config with { Token = GatewaySettings.NewToken() };
            port.Value = Math.Clamp(config.Port, 1024, 65535);
            baseUrl.Text = config.BaseUrl ?? "";
            key.Text = config.Key ?? "";
            key.UseSystemPasswordChar = true; showKey.Text = "显示";
            api.SelectedIndex = Math.Max(0, Array.IndexOf(GatewaySettings.Apis, config.Api));
            model.Items.Clear();
            if (!string.IsNullOrEmpty(config.Model)) model.Items.Add(config.Model);
            model.Text = config.Model ?? "";
            autoStart.Checked = config.AutoStart;
            token.Text = config.Token!;
            status.Text = "网关已停止";
            start.Enabled = true; stop.Enabled = false;
        }
        finally { applyingFields = false; }
        Save();
    }
    private GatewayConfig Collect() => GatewaySettings.Normalize(config with
    {
        Port = (int)port.Value,
        BaseUrl = baseUrl.Text,
        Model = model.Text,
        Key = key.Text,
        Api = api.SelectedItem as string ?? GatewaySettings.Apis[0],
        AutoStart = autoStart.Checked
    });

    private void Save() => GatewaySettings.Save(Collect(), settingsFile);

    /// <summary>字段一改就安排一次延迟保存，避免用户填完直接关窗口时丢失。</summary>
    private void Debounced(object? sender, EventArgs e)
    {
        if (applyingFields) return;
        saveTimer.Stop(); saveTimer.Start();
    }

    /// <summary>立即把当前表单写入磁盘；关闭程序前调用。</summary>
    internal void Persist()
    {
        try { saveTimer.Stop(); Save(); }
        catch (Exception) { /* 关闭窗口时保存失败不应阻断退出 */ }
    }

    private async Task StartAsync()
    {
        if (working) return;
        working = true;
        try
        {
            config = Collect();
            Save();
            if (!string.IsNullOrEmpty(config.BaseUrl) && string.IsNullOrEmpty(config.Key)) { status.Text = "填了上游地址就要同时填密钥"; return; }
            if (string.IsNullOrEmpty(config.Token)) { config = config with { Token = GatewaySettings.NewToken() }; token.Text = config.Token!; Save(); }
            await gateway.StartAsync(config);
            GatewayRuntime.Current = gateway;
            RunningChanged?.Invoke(true);
            status.Text = string.IsNullOrEmpty(config.BaseUrl)
                ? $"网关运行中 · {gateway.Endpoint} · 未配默认上游，只服务自带模型请求头的调用方"
                : $"网关运行中 · {gateway.Endpoint}";
            start.Enabled = false; stop.Enabled = true;
            RefreshTakeover();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or System.Net.Sockets.SocketException)
        {
            status.Text = "启动失败：" + e.Message;
            AppendLog("启动失败：" + e.Message);
        }
        finally { working = false; }
    }

    private async Task StopAsync()
    {
        if (working) return;
        working = true;
        try
        {
            await gateway.StopAsync();
            GatewayRuntime.Current = null;
            RunningChanged?.Invoke(false);
            status.Text = gateway.Running ? "网关运行中" : "网关已停止";
            start.Enabled = true; stop.Enabled = false;
            RefreshTakeover();
        }
        finally { working = false; }
    }

    private void AppendField(TableLayoutPanel grid, string label, Control editor)
    {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var caption = Caption(label);
        caption.TextAlign = ContentAlignment.MiddleLeft;
        caption.Margin = new Padding(0, 0, 12, 10);
        editor.Margin = new Padding(0, 0, 0, 10);
        editor.Dock = DockStyle.Fill;
        grid.Controls.Add(caption, 0, row);
        grid.Controls.Add(editor, 1, row);
    }

    /// <summary>从上游 /v1/models 拉取模型标识，填充成下拉候选。</summary>
    private async Task FetchModelsAsync()
    {
        var probe = Collect();
        if (string.IsNullOrEmpty(probe.BaseUrl) || string.IsNullOrEmpty(probe.Key))
        {
            status.Text = "先填上游地址和 API 密钥，才能拉取模型列表。";
            return;
        }
        status.Text = "正在拉取模型列表…";
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            using var request = new HttpRequestMessage(HttpMethod.Get, probe.BaseUrl.TrimEnd('/') + "/models");
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + probe.Key);
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                status.Text = $"拉取模型列表失败：HTTP {(int)response.StatusCode}";
                return;
            }
            var ids = ParseModelIds(await response.Content.ReadAsStringAsync());
            if (ids.Count == 0)
            {
                status.Text = "上游没有返回可识别的模型列表。";
                return;
            }
            string current = model.Text;
            model.BeginUpdate();
            model.Items.Clear();
            model.Items.AddRange(ids.Cast<object>().ToArray());
            model.EndUpdate();
            model.Text = string.IsNullOrWhiteSpace(current) ? ids[0] : current;
            status.Text = $"已拉取 {ids.Count} 个模型，可从下拉选择。";
            AppendLog($"拉取模型列表 {probe.BaseUrl}/models → {ids.Count} 个");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException)
        {
            status.Text = "拉取模型列表失败：" + e.Message;
            AppendLog("拉取模型列表失败：" + e.Message);
        }
    }

    /// <summary>兼容 openai（data[].id）、anthropic（data[].id / models[].id）与裸数组三种返回。</summary>
    internal static List<string> ParseModelIds(string json)
    {
        var ids = new List<string>();
        try
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(json);
            var list = node as System.Text.Json.Nodes.JsonArray
                ?? node?["data"] as System.Text.Json.Nodes.JsonArray
                ?? node?["models"] as System.Text.Json.Nodes.JsonArray;
            if (list == null) return ids;
            foreach (var item in list)
            {
                if (item is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text))
                {
                    if (!string.IsNullOrWhiteSpace(text)) ids.Add(text);
                    continue;
                }
                string? id = item?["id"]?.GetValue<string>() ?? item?["name"]?.GetValue<string>() ?? item?["model"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(id) && !ids.Contains(id)) ids.Add(id);
            }
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException) { }
        return ids;
    }

    private async Task TestAsync()
    {
        var probe = Collect();
        if (string.IsNullOrEmpty(probe.BaseUrl) || string.IsNullOrEmpty(probe.Key)) { status.Text = "先填写上游地址与密钥"; return; }
        status.Text = "正在测试上游…";
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            using var request = new HttpRequestMessage(HttpMethod.Get, probe.BaseUrl.TrimEnd('/') + "/models");
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + probe.Key);
            using var response = await client.SendAsync(request);
            status.Text = response.IsSuccessStatusCode
                ? $"上游可用 · HTTP {(int)response.StatusCode}"
                : $"上游返回 HTTP {(int)response.StatusCode}";
            AppendLog($"测试上游 {probe.BaseUrl}/models → {(int)response.StatusCode}");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException)
        {
            status.Text = "上游不可达：" + e.Message;
            AppendLog("测试上游失败：" + e.Message);
        }
    }

    private void Takeover()
    {
        if (!gateway.Running) { takeStatus.Text = "先启动网关，再接管 Pen 的内置 agent。"; return; }
        var (ok, message) = PenProviderHandoff.Takeover(gateway.Endpoint, config.Token!);
        takeStatus.Text = message;
        AppendLog((ok ? "接管成功：" : "接管失败：") + message);
        RefreshTakeover();
    }

    private void Restore()
    {
        var (ok, message) = PenProviderHandoff.Restore();
        takeStatus.Text = message;
        AppendLog((ok ? "还原成功：" : "还原情况：") + message);
        RefreshTakeover();
    }

    private void RefreshTakeover()
    {
        var snapshot = PenProviderHandoff.Inspect();
        takeover.Enabled = gateway.Running && !snapshot.TakenOver;
        restore.Enabled = snapshot.TakenOver;
        takeStatus.Text = snapshot.Detail;
    }

    private void Rotate()
    {
        config = Collect() with { Token = GatewaySettings.NewToken() };
        token.Text = config.Token!;
        Save();
        status.Text = "已生成新的网关令牌；接管时需要重新接管一次。";
    }

    private string McpConfig()
    {
        var proxy = McpProxySettings.Load(mcpSettingsFile);
        string? endpoint = proxy.ClientAddress;
        if (string.IsNullOrEmpty(endpoint))
            endpoint = $"http://127.0.0.1:{(proxy.Port is >= 1024 and <= 65535 ? proxy.Port : 17834)}/mcp";
        return JsonSerializer.Serialize(new
        {
            name = "pencil",
            transport = "streamable-http",
            url = endpoint,
            headers = new Dictionary<string, string> { ["Authorization"] = "Bearer " + (proxy.Token ?? "<代理令牌>") }
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    private string Curl()
    {
        var proxy = McpProxySettings.Load(mcpSettingsFile);
        string endpoint = $"http://127.0.0.1:{(proxy.Port is >= 1024 and <= 65535 ? proxy.Port : 17834)}";
        return $"curl -s {endpoint}/mcp -H \"Authorization: Bearer {proxy.Token ?? "<代理令牌>"}\" " +
               "-H \"Content-Type: application/json\" -d '{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}'";
    }

    private void Copy(string text, Label feedback, string message)
    {
        if (string.IsNullOrEmpty(text)) return;
        copy(text);
        feedback.Text = message;
    }

    private void AppendLog(string line)
    {
        if (log.IsDisposed) return;
        void Append()
        {
            logLines.Enqueue($"[{DateTime.Now:HH:mm:ss}] {line}");
            while (logLines.Count > 400) logLines.Dequeue();
            log.Text = string.Join(Environment.NewLine, logLines);
            log.ScrollToEnd();
        }
        if (log.InvokeRequired) log.BeginInvoke(Append);
        else Append();
    }
}
