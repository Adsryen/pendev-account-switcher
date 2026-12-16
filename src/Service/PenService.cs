using System.Net;
using System.Security.Cryptography;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PenAccounts;

/// <summary>
/// 本地服务：把账号库状态暴露成 loopback HTTP API，供 Flutter 前端读取与操作。
///
/// 为什么不用 HttpListener/Kestrel：HttpListener 在非管理员下需要 URL ACL，Kestrel 要额外的
/// ASP.NET 框架引用；这里只需要几个 JSON 端点，直接 TcpListener + 最小 HTTP 解析最省事，
/// 也不给用户增加任何系统级前置条件。
/// </summary>
internal static class PenService
{
    internal const int DefaultPort = 18790;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>握手文件：Flutter 端读它拿端口与令牌，避免用户手动配置。</summary>
    internal static string DiscoveryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PenAccountSwitcher", "service.json");

    internal static int RunAsync(int port, CancellationToken token = default)
    {
        try
        {
            return Serve(port, token);
        }
        catch (Exception e)
        {
            Log("启动失败：" + e);
            return 1;
        }
    }

    private static int Serve(int port, CancellationToken token)
    {
        Log("启动：port=" + port);
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pencil");
        var store = new ProfileStore(root, PenClient.IsRunning);
        string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        // 允许复用端口语义：重启时旧连接的 TIME_WAIT 不应该把 18790 挤到随机端口去。
        static TcpListener Bind(int candidate)
        {
            var socketListener = new TcpListener(IPAddress.Loopback, candidate);
            socketListener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socketListener.Start();
            return socketListener;
        }

        TcpListener listener;
        try
        {
            listener = Bind(port <= 0 ? DefaultPort : port);
        }
        catch (SocketException)
        {
            // 端口真的被别的进程占着：退回临时端口，握手文件里写真实端口即可。
            listener = Bind(0);
        }

        int actual = ((IPEndPoint)listener.LocalEndpoint).Port;
        WriteDiscovery(actual, secret);
        Log($"listening 127.0.0.1:{actual}");

        // 界面没连上来之前也要尊重「程序运行后自动启动 MCP 代理」：
        // 端口已就绪就后台试拉一次，失败只记日志，绝不影响主服务。
        _ = Task.Run(AutoStartMcpIfNeeded);

        using var registration = token.Register(() => listener.Stop());
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = listener.AcceptTcpClient();
            }
            catch (Exception) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }
            _ = Task.Run(() => HandleAsync(client, store, secret));
        }

        listener.Stop();
        TryDeleteDiscovery();
        return 0;
    }

    // ── 请求处理 ────────────────────────────────────────────────────────────

    private static async Task HandleAsync(TcpClient client, ProfileStore store, string secret)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                await using NetworkStream stream = client.GetStream();
                var (method, path, headers, body) = await ReadRequestAsync(stream);
                if (method == null) return;

                if (!headers.TryGetValue("X-Pen-Token", out string? supplied) ||
                    !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(supplied), Encoding.ASCII.GetBytes(secret)))
                {
                    await WriteAsync(stream, 401, Error("令牌无效"), "application/json; charset=utf-8");
                    return;
                }

                (int status, object payload) = Route(method, path, body, store);
                await WriteAsync(stream, status, payload, "application/json; charset=utf-8");
            }
            catch (Exception e)
            {
                Log("请求失败：" + e.Message);
                try
                {
                    await using NetworkStream stream = client.GetStream();
                    await WriteAsync(stream, 500, Error(e.Message), "application/json; charset=utf-8");
                }
                catch (Exception)
                {
                    // 连接已经被对端关掉，忽略。
                }
            }
        }
    }

    private static (int, object) Route(string method, string path, string body, ProfileStore store)
    {
        try
        {
            return (method, path) switch
            {
                ("GET", "/api/health") => (200, new { ok = true, version = BuildInfo.Version, pid = Environment.ProcessId }),
                ("GET", "/api/accounts") => (200, Snapshot(store)),
                ("GET", "/api/usage") => (200, UsageAsync(store).GetAwaiter().GetResult()),
                ("POST", "/api/usage/account") => (200, UsageAsync(store, RequireId(body)).GetAwaiter().GetResult()),
                ("POST", "/api/accounts/switch") => Switch(store, body),
                ("POST", "/api/accounts/record") => Record(store),
                ("POST", "/api/accounts/rename") => Rename(store, body),
                ("POST", "/api/accounts/delete") => Delete(store, body),
                ("POST", "/api/accounts/credential") => Credential(store, body),
                ("POST", "/api/accounts/password") => SetPassword(store, body),
                ("POST", "/api/accounts/export") => ExportAccounts(store, body),
                ("POST", "/api/accounts/import") => ImportAccounts(store, body),
                ("POST", "/api/accounts/export/file") => ExportAccountsFile(store, body),
                ("POST", "/api/accounts/import/file") => ImportAccountsFile(store, body),
                ("GET", "/api/settings") => (200, SettingsView()),
                ("POST", "/api/settings") => (200, SaveSettings(body)),
                ("GET", "/api/gateway") => (200, GatewayView()),
                ("POST", "/api/gateway/start") => (200, StartGatewayAsync(body).GetAwaiter().GetResult()),
                ("POST", "/api/gateway/stop") => (200, StopGatewayAsync().GetAwaiter().GetResult()),
                ("POST", "/api/gateway/token") => (200, RotateGatewayToken()),
                ("POST", "/api/gateway/test") => (200, GatewayProbeAsync(body, false).GetAwaiter().GetResult()),
                ("POST", "/api/gateway/models") => (200, GatewayProbeAsync(body, true).GetAwaiter().GetResult()),
                ("GET", "/api/gateway/log") => (200, new { lines = Snapshot(gatewayLog) }),
                ("GET", "/api/mcp") => (200, McpView()),
                ("POST", "/api/mcp/start") => (200, StartMcpAsync(body).GetAwaiter().GetResult()),
                ("POST", "/api/mcp/stop") => (200, StopMcpAsync().GetAwaiter().GetResult()),
                ("POST", "/api/mcp/token") => (200, RotateMcpToken()),
                ("POST", "/api/mcp/config") => (200, SaveMcpConfig(body)),
                ("GET", "/api/mcp/log") => (200, new { lines = Snapshot(mcpLog) }),
                ("GET", "/api/handoff") => (200, HandoffView()),
                ("POST", "/api/handoff/takeover") => (200, Takeover()),
                ("POST", "/api/handoff/restore") => (200, RestoreHandoff()),
                ("GET", "/api/sync") => (200, SyncView()),
                ("POST", "/api/sync") => (200, MergeSyncAndView(body)),
                ("POST", "/api/sync/test") => (200, SyncTestAsync(store, body).GetAwaiter().GetResult()),
                ("POST", "/api/sync/run") => (200, SyncRunAsync(store, body).GetAwaiter().GetResult()),
                ("GET", "/api/sync/log") => (200, new { lines = Snapshot(syncLog) }),
                ("GET", "/api/registration") => (200, RegistrationView(store)),
                ("POST", "/api/registration/config") => (200, SaveRegistration(body)),
                ("POST", "/api/registration/start") => (200, StartRegistration(store, body)),
                ("POST", "/api/registration/cancel") => (200, CancelRegistration(store)),
                ("GET", "/api/registration/domains") => (200, RegistrationDomainsAsync().GetAwaiter().GetResult()),
                ("GET", "/api/update") => (200, UpdateView()),
                ("POST", "/api/update/check") => (200, CheckUpdate()),
                ("POST", "/api/update/apply") => (200, ApplyUpdate()),
                ("POST", "/api/open") => (200, OpenExternal(body)),
                _ => (404, Error("未知接口：" + path)),
            };
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            // 这些是「用户可读」的失败（Pen 在跑、名称重复、账号不存在等），直接回 409。
            return (409, Error(e.Message));
        }
    }

    private static object Snapshot(ProfileStore store)
    {
        Catalog state = store.Read();
        var autoSwitch = AccountPoolSettings.Load().AutoSwitchWhenExhausted;
        return new
        {
            version = BuildInfo.Version,
            rotation = BuildInfo.Rotation,
            penRunning = PenClient.IsRunning(),
            autoSwitchWhenExhausted = autoSwitch,
            activeId = state.Active.ToString(),
            previousId = state.Previous?.ToString(),
            pending = state.Pending != null,
            accounts = state.Slots.Select(slot => new
            {
                id = slot.Id.ToString(),
                name = slot.Name,
                email = slot.Email,
                hasSession = slot.Snapshot != null || slot.Email != null,
                keyLabel = slot.KeyLabel,
                hasPassword = ProfileStore.HasLoginPassword(slot),
                state = slot.Id == state.Active ? "active" : slot.Id == state.Previous ? "previous" : slot.Snapshot != null ? "recorded" : "localOnly",
            }).ToArray(),
        };
    }

    /// <summary>
    /// 逐账号读取 MCP 额度。每个账号用自己保存的会话令牌请求 pen.dev；
    /// 无会话、令牌失效、网络失败都单独降级，不影响其它账号。
    /// </summary>
    private static async Task<object> UsageAsync(ProfileStore store, Guid? only = null)
    {
        Catalog state = store.Read();
        if (only != null && state.Slots.All(slot => slot.Id != only.Value)) throw new ArgumentException("账号不存在。");
        using var client = new McpUsageClient();

        // 逐账号并发请求：单账号超时 8 秒，整体不会因为某个账号卡住而拖慢全部。
        var tasks = state.Slots.Where(slot => only == null || slot.Id == only.Value).Select(async slot =>
        {
            PenSessionCredential? credential = null;
            try
            {
                credential = store.ReadSessionCredential(slot.Id);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or JsonException)
            {
                // 快照损坏就当没有会话，界面显示「暂无数据」。
            }

            if (credential == null || string.IsNullOrWhiteSpace(credential.Token))
                return (object)new { id = slot.Id.ToString(), state = "none", used = 0, limit = 0, resetAt = (string?)null, detail = "无会话" };

            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                McpUsageDisplay display = await client.LoadAsync(credential.Token, timeout.Token);
                return (object)new
                {
                    id = slot.Id.ToString(),
                    state = display.State.ToString().ToLowerInvariant(),
                    used = display.Used,
                    limit = display.Limit ?? 0,
                    resetAt = ResetAt(display.ResetAt),
                    detail = display.Detail,
                };
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                return (object)new { id = slot.Id.ToString(), state = "failed", used = 0, limit = 0, resetAt = (string?)null, detail = e.Message };
            }
        });

        object[] items = await Task.WhenAll(tasks);
        return new { items };
    }

    /// <summary>重置时间统一成 UTC ISO 串（Z 结尾），前端按本地时区显示。</summary>
    private static string? ResetAt(DateTimeOffset? value) =>
        value?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static (int, object) Switch(ProfileStore store, string body)
    {
        Guid id = RequireId(body);
        bool wasRunning = PenClient.IsRunning();
        if (wasRunning && !PenClient.CloseGracefully().GetAwaiter().GetResult())
            throw new IOException("Pen 仍在运行。请保存文档并从 Pen 菜单完全退出后重试。");
        store.Switch(id);
        if (wasRunning && !PenClient.TryLaunch(out string? launchError))
            Log("账号已切换，但重新启动 Pen 失败：" + launchError);
        return (200, Snapshot(store));
    }

    private static (int, object) Record(ProfileStore store)
    {
        Slot slot = store.RecordCurrent();
        return (200, new { recorded = slot.Id.ToString(), name = slot.Name });
    }

    private static (int, object) Rename(ProfileStore store, string body)
    {
        Guid id = RequireId(body);
        string name = RequireString(body, "name");
        Slot slot = store.NameSlot(name, id);
        return (200, new { id = slot.Id.ToString(), name = slot.Name });
    }

    private static (int, object) Delete(ProfileStore store, string body)
    {
        store.Delete(RequireId(body));
        return (200, new { ok = true });
    }

    /// <summary>账号凭据弹窗用：读取邮箱与已保存的登录密码（明文保存在本机账号库）。</summary>
    private static (int, object) Credential(ProfileStore store, string body)
    {
        Guid id = RequireId(body);
        Slot slot = store.Read().Slots.SingleOrDefault(s => s.Id == id) ?? throw new ArgumentException("账号不存在。");
        string? password = null;
        if (ProfileStore.HasLoginPassword(slot))
        {
            try { password = ProfileStore.ReadLoginPassword(slot); }
            catch (CryptographicException) { password = null; }
        }
        return (200, new
        {
            ok = true,
            id = slot.Id.ToString(),
            name = slot.Name,
            email = slot.Email,
            password,
            hasPassword = password != null,
            keyLabel = slot.KeyLabel,
            hasKey = slot.ProtectedKey != null,
        });
    }

    private static (int, object) SetPassword(ProfileStore store, string body)
    {
        Guid id = RequireId(body);
        string? raw = OptionalString(body, "password");
        string? password = string.IsNullOrEmpty(raw) ? null : raw;
        store.SetLoginPassword(id, password);
        return (200, new { ok = true, hasPassword = password != null });
    }

    private static (Guid[]? Ids, string? Passphrase) ParseExportRequest(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return (null, null);
        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement root = document.RootElement;
        string? passphrase = root.TryGetProperty("passphrase", out JsonElement phrase) && phrase.ValueKind == JsonValueKind.String
            ? phrase.GetString() : null;
        Guid[]? ids = null;
        if (root.TryGetProperty("ids", out JsonElement values) && values.ValueKind == JsonValueKind.Array)
        {
            var list = new List<Guid>();
            foreach (JsonElement item in values.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || !Guid.TryParse(item.GetString(), out Guid id))
                    throw new ArgumentException("账号 id 无效。");
                list.Add(id);
            }
            if (list.Count > 0) ids = list.ToArray();
        }
        return (ids, passphrase);
    }

    private static string SafeArchiveName(ProfileStore store, Guid[]? ids)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmm");
        if (ids == null || ids.Length != 1) return "pendev-accounts-" + stamp;
        Slot? slot = store.Read().Slots.FirstOrDefault(item => item.Id == ids[0]);
        if (slot == null) return "pendev-account-" + stamp;
        char[] invalid = Path.GetInvalidFileNameChars();
        string cleaned = new string(slot.Name.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim();
        if (cleaned.Length == 0) cleaned = "pendev-account";
        if (cleaned.Length > 80) cleaned = cleaned[..80];
        return cleaned + "-" + stamp;
    }

    /// <summary>导出到剪贴板文本：内容是 AccountArchive 的完整 JSON 信封，可直接粘贴导入。</summary>
    private static (int, object) ExportAccounts(ProfileStore store, string body)
    {
        var (ids, passphrase) = ParseExportRequest(body);
        ArchiveExport exported = AccountArchive.Export(store, ids, passphrase);
        return (200, new
        {
            ok = true,
            content = Encoding.UTF8.GetString(exported.Content),
            fileName = SafeArchiveName(store, ids) + AccountArchive.Extension,
            slots = exported.Slots,
            keysDropped = exported.KeysDropped,
        });
    }

    private static (int, object) ImportAccounts(ProfileStore store, string body)
    {
        string content = RequireString(body, "content").Trim();
        string? passphrase = OptionalString(body, "passphrase");
        if (content.Length == 0) throw new ArgumentException("请先粘贴要导入的账号配置。");
        TransferReport report = AccountArchive.Import(store, Encoding.UTF8.GetBytes(content), passphrase);
        return (200, new { ok = true, added = report.Added, updated = report.Updated, summary = report.Summary });
    }

    /// <summary>用 WinForms 的文件对话框选导出位置；必须放到 STA 线程，服务本身没有消息循环。</summary>
    private static T OnSta<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var thread = new System.Threading.Thread(() =>
        {
            try { result = action(); }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();
        if (error != null) throw new InvalidOperationException(error.Message, error);
        return result;
    }

    private static (int, object) ExportAccountsFile(ProfileStore store, string body)
    {
        var (ids, passphrase) = ParseExportRequest(body);
        Catalog catalog = store.Read();
        int available = ids == null ? catalog.Slots.Count : catalog.Slots.Count(slot => ids.Contains(slot.Id));
        if (available == 0) throw new InvalidOperationException(ids == null ? "账号库还没有可导出的账号。" : "找不到要导出的账号。");
        string suggested = SafeArchiveName(store, ids) + AccountArchive.Extension;
        string? path = OnSta(() =>
        {
            using var dialog = new System.Windows.Forms.SaveFileDialog
            {
                Title = "导出账号",
                Filter = AccountArchive.FileFilter,
                DefaultExt = "pendev",
                AddExtension = true,
                FileName = suggested,
                OverwritePrompt = true,
                RestoreDirectory = true,
            };
            return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dialog.FileName : null;
        });
        if (path == null) return (200, new { ok = false, canceled = true });
        ArchiveExport exported = AccountArchive.Export(store, ids, passphrase);
        File.WriteAllBytes(path, exported.Content);
        return (200, new
        {
            ok = true,
            canceled = false,
            path,
            fileName = Path.GetFileName(path),
            slots = exported.Slots,
            keysDropped = exported.KeysDropped,
        });
    }

    private static (int, object) ImportAccountsFile(ProfileStore store, string body)
    {
        string? passphrase = OptionalString(body, "passphrase");
        string? path = OnSta(() =>
        {
            using var dialog = new System.Windows.Forms.OpenFileDialog
            {
                Title = "导入账号文件",
                Filter = AccountArchive.FileFilter,
                CheckFileExists = true,
                RestoreDirectory = true,
            };
            return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dialog.FileName : null;
        });
        if (path == null) return (200, new { ok = false, canceled = true, added = 0, updated = 0, summary = "" });
        var info = new FileInfo(path);
        if (info.Length > 64L * 1024 * 1024) throw new InvalidDataException("文件过大，不是账号迁移文件。");
        TransferReport report = AccountArchive.Import(store, File.ReadAllBytes(path), passphrase);
        return (200, new { ok = true, canceled = false, added = report.Added, updated = report.Updated, summary = report.Summary });
    }

    private static object SettingsView() => new
    {
        themePlaceholder = false,
        autoSwitch = AccountPoolSettings.Load().AutoSwitchWhenExhausted,
        mcpPort = McpProxySettings.Load().Port,
        mcpListenAll = McpProxySettings.Load().ListenAddress == "0.0.0.0",
        gatewayPort = GatewaySettings.Load().Port,
    };

    private static object SaveSettings(string body)
    {
        if (OptionalBool(body, "autoSwitch") is bool autoSwitch)
            AccountPoolSettings.Save(new(autoSwitch));
        return SettingsView();
    }

    // ── 报文工具 ────────────────────────────────────────────────────────────

    private static Guid RequireId(string body)
    {
        string raw = RequireString(body, "id");
        return Guid.TryParse(raw, out Guid id) ? id : throw new ArgumentException("账号 id 无效。");
    }

    private static string RequireString(string body, string name)
    {
        using JsonDocument document = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        if (!document.RootElement.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
            throw new ArgumentException("缺少字段：" + name);
        return value.GetString() ?? throw new ArgumentException("字段为空：" + name);
    }

    private static object Error(string message) => new { error = message };

    // ── 版本更新与打开链接 ──────────────────────────────────────────────────

    private static readonly UpdateRunner updates = new();

    private static object UpdateView() => updates.View();

    private static object CheckUpdate() => updates.CheckAsync(CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>界面点「立即更新」：这里只负责起流程，覆盖文件在进程退出后由脚本完成。</summary>
    private static object ApplyUpdate() => updates.Apply();

    /// <summary>关于页里的链接一律交给系统浏览器，只认官方 https 页面。</summary>
    private static object OpenExternal(string body)
    {
        string raw = RequireString(body, "url").Trim();
        if (!Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort)
            throw new ArgumentException("只允许打开 https 链接。");
        if (!uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("只允许打开官方 GitHub 页面。");
        try
        {
            using var process = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new InvalidOperationException("无法打开浏览器：" + e.Message);
        }
        return new { ok = true, url = uri.AbsoluteUri };
    }

    // ── 模拟网关 ────────────────────────────────────────────────────────────

    private static ModelGateway? gateway;
    private static readonly SemaphoreSlim gatewayGate = new(1, 1);
    private static readonly Queue<string> gatewayLog = new();

    private static void GatewayLog(string line)
    {
        lock (gatewayLog)
        {
            gatewayLog.Enqueue(DateTimeOffset.Now.ToString("HH:mm:ss") + "  " + line);
            while (gatewayLog.Count > 200) gatewayLog.Dequeue();
        }
    }

    private static object GatewayView()
    {
        GatewayConfig config = GatewaySettings.Load();
        return new
        {
            running = gateway?.Running == true,
            endpoint = gateway?.Endpoint ?? GatewaySettings.GatewayBaseUrl(config.Port),
            port = config.Port,
            api = config.Api,
            baseUrl = config.BaseUrl,
            model = config.Model,
            hasKey = !string.IsNullOrEmpty(config.Key),
            autoStart = config.AutoStart,
            token = config.Token,
        };
    }

    /// <summary>
    /// 启动网关。请求体可以带界面上的当前值（port/api/baseUrl/model/autoStart），
    /// 先落盘再启动，避免"改了端口却按旧配置启动"。
    /// </summary>
    private static async Task<object> StartGatewayAsync(string body)
    {
        await gatewayGate.WaitAsync();
        try
        {
            if (gateway?.Running == true) return GatewayView();

            GatewayConfig config = GatewaySettings.Load() with
            {
                Port = OptionalInt(body, "port") ?? GatewaySettings.Load().Port,
                Api = OptionalString(body, "api") ?? GatewaySettings.Load().Api,
                BaseUrl = OptionalString(body, "baseUrl") ?? GatewaySettings.Load().BaseUrl,
                Model = OptionalString(body, "model") ?? GatewaySettings.Load().Model,
                AutoStart = OptionalBool(body, "autoStart") ?? GatewaySettings.Load().AutoStart,
            };
            GatewaySettings.Save(config);

            gateway ??= new ModelGateway(GatewayLog);
            await gateway.StartAsync(config);
            GatewayLog("网关已启动 · " + gateway.Endpoint);
            return GatewayView();
        }
        finally
        {
            gatewayGate.Release();
        }
    }

    private static async Task<object> StopGatewayAsync()
    {
        await gatewayGate.WaitAsync();
        try
        {
            if (gateway != null)
            {
                await gateway.StopAsync();
                GatewayLog("网关已停止");
            }
            return GatewayView();
        }
        finally
        {
            gatewayGate.Release();
        }
    }

    /// <summary>
    /// 探测上游：请求 {baseUrl}/models。modelsOnly 为真时把返回的模型 id 一起带回去，供界面下拉用。
    /// 上游地址或密钥可以随请求覆盖（界面上还没保存的值也能直接测）。
    /// </summary>
    private static async Task<object> GatewayProbeAsync(string body, bool modelsOnly)
    {
        GatewayConfig config = GatewaySettings.Load();
        string? baseUrl = OptionalString(body, "baseUrl") ?? config.BaseUrl;
        string? key = OptionalString(body, "key") ?? config.Key;
        if (string.IsNullOrWhiteSpace(baseUrl))
            return new { ok = false, message = "未配置上游地址。", models = Array.Empty<string>() };

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var request = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + "/models");
        if (!string.IsNullOrEmpty(key))
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);

        try
        {
            using HttpResponseMessage response = await http.SendAsync(request);
            string text = await response.Content.ReadAsStringAsync();
            string[] models = ParseModels(text);
            if (!response.IsSuccessStatusCode)
                return new { ok = false, message = $"上游返回 HTTP {(int)response.StatusCode}", models = Array.Empty<string>() };
            return new
            {
                ok = true,
                message = modelsOnly ? $"拉取到 {models.Length} 个模型" : "上游可用 · HTTP 200",
                models,
            };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return new { ok = false, message = "连不上上游：" + e.Message, models = Array.Empty<string>() };
        }
    }

    /// <summary>兼容 OpenAI 风格 {"data":[{"id":...}]} 与纯数组两种响应。</summary>
    private static string[] ParseModels(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<string>();
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out JsonElement data))
                root = data;
            if (root.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
            var ids = new List<string>();
            foreach (JsonElement item in root.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String) ids.Add(item.GetString()!);
                else if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out JsonElement id) &&
                         id.ValueKind == JsonValueKind.String) ids.Add(id.GetString()!);
            }
            return ids.ToArray();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>向临时邮箱服务要一份可用后缀，界面上「检测域名」用它。</summary>
    private static async Task<object> RegistrationDomainsAsync()
    {
        RegistrationConfig config = RegistrationSettings.Load();
        using HttpClient mailHttp = TempMailHttp.CreateClient(TimeSpan.FromSeconds(20));
        var mail = new TempMailClient(mailHttp, config);
        try
        {
            IReadOnlyList<string> domains = await mail.LoadDomainsAsync(CancellationToken.None);
            return new { ok = true, domains = domains.ToArray() };
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return new { ok = false, message = e.Message, domains = Array.Empty<string>() };
        }
    }

    private static object RotateGatewayToken()
    {
        GatewayConfig config = GatewaySettings.Load();
        GatewayConfig updated = config with { Token = GatewaySettings.NewToken() };
        GatewaySettings.Save(updated);
        GatewayLog("已生成新的网关令牌");
        return GatewayView();
    }

    // ── MCP 代理 ────────────────────────────────────────────────────────────

    private static McpBridge? bridge;
    private static readonly SemaphoreSlim bridgeGate = new(1, 1);
    private static readonly Queue<string> mcpLog = new();

    private static void McpLog(string line)
    {
        lock (mcpLog)
        {
            mcpLog.Enqueue(line);
            while (mcpLog.Count > 200) mcpLog.Dequeue();
        }
    }

    private static object McpView()
    {
        McpProxyConfig config = McpProxySettings.Load();
        LocalMcpConfig detect = LocalMcpConfig.Detect();
        return new
        {
            running = bridge != null,
            endpoint = bridge?.Endpoint ?? $"http://{config.ListenAddress}:{config.Port}/mcp",
            listenAll = config.ListenAddress == "0.0.0.0",
            port = config.Port,
            clientAddress = config.ClientAddress,
            autoStart = config.AutoStart,
            token = config.Token,
            targetFile = config.TargetFile,
            available = detect.Command != null,
            message = detect.Message,
            // 本机配置要用它拼 stdio 的启动命令：指向 Pen 自带的 MCP 程序。
            command = detect.Command,
            arguments = detect.Command == null ? Array.Empty<string>() : LocalMcpConfig.Arguments,
        };
    }

    private static async Task<object> StartMcpAsync(string body)
    {
        await bridgeGate.WaitAsync();
        try
        {
            if (bridge != null) return McpView();
            McpProxyConfig loaded = McpProxySettings.Load();
            bool? listenAll = OptionalBool(body, "listenAll");
            McpProxyConfig config = loaded with
            {
                ListenAddress = listenAll == null ? loaded.ListenAddress : (listenAll.Value ? "0.0.0.0" : "127.0.0.1"),
                Port = OptionalInt(body, "port") ?? loaded.Port,
                ClientAddress = OptionalString(body, "clientAddress") ?? loaded.ClientAddress,
                TargetFile = OptionalString(body, "targetFile") ?? loaded.TargetFile,
                AutoStart = OptionalBool(body, "autoStart") ?? loaded.AutoStart,
                Token = loaded.Token ?? McpBridge.GenerateToken(),
            };
            McpProxySettings.Save(config);

            LocalMcpConfig detect = LocalMcpConfig.Detect();
            if (detect.Command == null) throw new InvalidOperationException(detect.Message);

            Uri? published = config.ListenAddress == "0.0.0.0" && config.ClientAddress != null
                ? new Uri(config.ClientAddress)
                : null;
            bridge = await McpBridge.Start(detect.Command, LocalMcpConfig.Arguments, config.Port,
                config.Token!, published, config.TargetFile,
                call => McpLog(call.Display));
            McpLog("代理已启动 · " + bridge.Endpoint);
            return McpView();
        }
        finally
        {
            bridgeGate.Release();
        }
    }

    // 请求体是可选的：只取调用方给了的字段。
    private static string? OptionalString(string body, string name)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int? OptionalInt(string body, string name)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty(name, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int parsed)
                ? parsed
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool? OptionalBool(string body, string name)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty(name, out JsonElement value)) return null;
            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<object> StopMcpAsync()
    {
        await bridgeGate.WaitAsync();
        try
        {
            if (bridge != null)
            {
                McpBridge stopping = bridge;
                bridge = null;
                await stopping.DisposeAsync();
                McpLog("代理已停止");
            }
            return McpView();
        }
        finally
        {
            bridgeGate.Release();
        }
    }

    private static object RotateMcpToken()
    {
        McpProxyConfig config = McpProxySettings.Load();
        string token = McpBridge.GenerateToken();
        McpProxySettings.Save(config with { Token = token });
        bridge?.UpdateToken(token);
        McpLog("令牌已轮转");
        return McpView();
    }

    /// <summary>只落盘配置里的可选字段（目前是自启开关），不影响正在跑的代理。</summary>
    private static object SaveMcpConfig(string body)
    {
        McpProxyConfig loaded = McpProxySettings.Load();
        McpProxyConfig merged = loaded with
        {
            AutoStart = OptionalBool(body, "autoStart") ?? loaded.AutoStart,
        };
        McpProxySettings.Save(merged);
        return McpView();
    }

    /// <summary>
    /// 服务刚起来时按 AutoStart 后台拉起代理。旧进程/更新重启后端口可能还占用几百毫秒，
    /// 所以失败要在后台重试一段时间；这里任何失败都只记日志，不影响主服务。
    /// </summary>
    private static async Task AutoStartMcpIfNeeded()
    {
        const int attempts = 15;
        try
        {
            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                if (bridge != null) return;
                if (!McpProxySettings.Load().AutoStart) return;
                LocalMcpConfig detect = LocalMcpConfig.Detect();
                if (detect.Command == null)
                {
                    McpLog("自动启动跳过：" + detect.Message);
                    Log("MCP 自动启动跳过：" + detect.Message);
                    return;
                }
                try
                {
                    await StartMcpAsync(string.Empty);
                    McpLog("已按设置自动启动 MCP 代理。");
                    Log("MCP 已按设置自动启动：" + bridge?.Endpoint);
                    return;
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    if (attempt == attempts)
                    {
                        McpLog("自动启动失败：" + e.Message);
                        Log("MCP 自动启动失败：" + e.Message);
                        return;
                    }
                    McpLog($"自动启动暂未成功（第 {attempt} 次）：{e.Message}，稍后重试。");
                    await Task.Delay(TimeSpan.FromSeconds(2));
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            McpLog("自动启动失败：" + e.Message);
            Log("MCP 自动启动失败：" + e);
        }
    }

    // ── 自动注册 ────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, RegistrationRunner> runners = new();
    private static readonly object runnersGate = new();

    private static RegistrationRunner Runner(ProfileStore store)
    {
        lock (runnersGate)
        {
            if (!runners.TryGetValue(store.VaultPath, out RegistrationRunner? runner))
            {
                runner = new RegistrationRunner(store, PenClient.IsRunning);
                runners[store.VaultPath] = runner;
            }
            return runner;
        }
    }

    private static object RegistrationView(ProfileStore store)
    {
        RegistrationConfig config = RegistrationSettings.Load();
        return new
        {
            config = new
            {
                apiBase = config.ApiBase,
                domain = config.Domain,
                randomDomain = config.RandomDomain,
                headless = config.Headless,
                accountCount = config.AccountCount,
                hasAdminKey = !string.IsNullOrEmpty(config.AdminKey),
                hasSitePassword = !string.IsNullOrEmpty(config.SitePassword),
            },
            state = Runner(store).View(),
        };
    }

    private static object SaveRegistration(string body)
    {
        RegistrationConfig current = RegistrationSettings.Load();
        RegistrationConfig merged = current with
        {
            ApiBase = OptionalString(body, "apiBase") ?? current.ApiBase,
            Domain = OptionalString(body, "domain") ?? current.Domain,
            AdminKey = OptionalString(body, "adminKey") ?? current.AdminKey,
            SitePassword = OptionalString(body, "sitePassword") ?? current.SitePassword,
            RandomDomain = OptionalBool(body, "randomDomain") ?? current.RandomDomain,
            Headless = OptionalBool(body, "headless") ?? current.Headless,
            AccountCount = OptionalInt(body, "accountCount") ?? current.AccountCount,
        };
        RegistrationSettings.Save(merged);
        return new { ok = true };
    }

    private static object StartRegistration(ProfileStore store, string body)
    {
        RegistrationConfig current = RegistrationSettings.Load();
        RegistrationConfig config = current with
        {
            ApiBase = OptionalString(body, "apiBase") ?? current.ApiBase,
            Domain = OptionalString(body, "domain") ?? current.Domain,
            AdminKey = OptionalString(body, "adminKey") ?? current.AdminKey,
            SitePassword = OptionalString(body, "sitePassword") ?? current.SitePassword,
            RandomDomain = OptionalBool(body, "randomDomain") ?? current.RandomDomain,
            Headless = OptionalBool(body, "headless") ?? current.Headless,
            AccountCount = OptionalInt(body, "accountCount") ?? current.AccountCount,
        };
        config = RegistrationSettings.Normalize(config);
        RegistrationSettings.Save(config);
        Runner(store).Start(config);
        return Runner(store).View();
    }

    private static object CancelRegistration(ProfileStore store)
    {
        Runner(store).Cancel();
        return Runner(store).View();
    }

    private static string[] Snapshot(Queue<string> source)
    {
        lock (source) return source.ToArray();
    }

    // ── 接管 Pen 内置 agent ────────────────────────────────────────────────

    private static object HandoffView()
    {
        PenProviderSnapshot snapshot = PenProviderHandoff.Inspect();
        return new
        {
            takenOver = snapshot.TakenOver,
            providerId = snapshot.ProviderId,
            baseUrl = snapshot.BaseUrl,
            detail = snapshot.Detail,
            modelsPath = PenProviderHandoff.ModelsPath(),
        };
    }

    private static object Takeover()
    {
        GatewayConfig config = GatewaySettings.Load();
        if (string.IsNullOrEmpty(config.Token)) throw new InvalidOperationException("请先生成网关令牌。");
        var (ok, message) = PenProviderHandoff.Takeover(GatewaySettings.GatewayBaseUrl(config.Port), config.Token);
        GatewayLog("接管：" + message);
        return new { ok, message, state = HandoffView() };
    }

    private static object RestoreHandoff()
    {
        var (ok, message) = PenProviderHandoff.Restore();
        GatewayLog("还原：" + message);
        return new { ok, message, state = HandoffView() };
    }

    // ── WebDAV 同步 ────────────────────────────────────────────────────────

    private static readonly Queue<string> syncLog = new();
    private static SyncEngine? syncEngine;
    private static readonly SemaphoreSlim syncGate = new(1, 1);

    private static void SyncLog(string line)
    {
        lock (syncLog)
        {
            syncLog.Enqueue(DateTimeOffset.Now.ToString("HH:mm:ss") + "  " + line);
            while (syncLog.Count > 300) syncLog.Dequeue();
        }
    }

    private static object SyncView()
    {
        SyncConfig config = SyncSettings.Load();
        return new
        {
            enabled = config.Enabled,
            serverUrl = config.ServerUrl,
            userName = config.UserName,
            hasPassword = !string.IsNullOrEmpty(config.Password),
            remoteDirectory = config.RemoteDirectory,
            hasPassphrase = !string.IsNullOrEmpty(config.Passphrase),
            direction = (int)config.Direction,
            policy = (int)config.Policy,
            autoSync = config.AutoSync,
            intervalMinutes = config.IntervalMinutes,
            lastSyncUtc = config.LastSyncUtc,
            configured = config.IsConfigured,
            remoteFile = SyncFormat.RemoteFileName,
        };
    }

    /// <summary>把请求体里的同步字段合并进磁盘配置（只覆盖调用方给了的字段）。</summary>
    private static SyncConfig MergeSync(string body)
    {
        SyncConfig config = SyncSettings.Load();
        if (string.IsNullOrWhiteSpace(body)) return config;
        SyncConfig merged = config with
        {
            Enabled = OptionalBool(body, "enabled") ?? config.Enabled,
            ServerUrl = OptionalString(body, "serverUrl") ?? config.ServerUrl,
            UserName = OptionalString(body, "userName") ?? config.UserName,
            Password = OptionalString(body, "password") ?? config.Password,
            RemoteDirectory = OptionalString(body, "remoteDirectory") ?? config.RemoteDirectory,
            Passphrase = OptionalString(body, "passphrase") ?? config.Passphrase,
            Direction = (SyncDirection)(OptionalInt(body, "direction") ?? (int)config.Direction),
            Policy = (SyncConflictPolicy)(OptionalInt(body, "policy") ?? (int)config.Policy),
            AutoSync = OptionalBool(body, "autoSync") ?? config.AutoSync,
            IntervalMinutes = OptionalInt(body, "intervalMinutes") ?? config.IntervalMinutes,
        };
        SyncSettings.Save(merged);
        return SyncSettings.Load();
    }

    private static object MergeSyncAndView(string body)
    {
        MergeSync(body);
        return SyncView();
    }

    private static SyncEngine Engine(ProfileStore store)
    {
        syncEngine ??= new SyncEngine(store, SyncLog);
        return syncEngine;
    }

    private static async Task<object> SyncTestAsync(ProfileStore store, string body)
    {
        await syncGate.WaitAsync();
        try
        {
            SyncConfig config = MergeSync(body);
            await Engine(store).TestAsync(config, CancellationToken.None);
            SyncLog("连接测试通过");
            return new { ok = true, message = "连接成功" };
        }
        catch (SyncException e)
        {
            SyncLog("连接测试失败：" + e.Message);
            return new { ok = false, message = e.Message };
        }
        finally
        {
            syncGate.Release();
        }
    }

    private static async Task<object> SyncRunAsync(ProfileStore store, string body)
    {
        await syncGate.WaitAsync();
        try
        {
            SyncConfig config = MergeSync(body);
            SyncReport report = await Engine(store).SyncAsync(config, CancellationToken.None);
            SyncLog("同步完成：" + report.Summary);
            return new
            {
                ok = true,
                uploaded = report.Uploaded,
                downloaded = report.Downloaded,
                conflicts = report.Conflicts,
                skipped = report.Skipped,
                summary = report.Summary,
            };
        }
        catch (SyncException e)
        {
            SyncLog("同步失败：" + e.Message);
            return new { ok = false, message = e.Message };
        }
        finally
        {
            syncGate.Release();
        }
    }

    private static async Task<(string? Method, string Path, Dictionary<string, string> Headers, string Body)> ReadRequestAsync(NetworkStream stream)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int headerEnd = -1;
        byte[] separator = Encoding.ASCII.GetBytes("\r\n\r\n");
        while (headerEnd < 0)
        {
            int read = await stream.ReadAsync(chunk);
            if (read <= 0) break;
            buffer.Write(chunk, 0, read);
            if (buffer.Length > 256 * 1024) throw new InvalidDataException("请求头过大。");
            headerEnd = IndexOf(buffer.GetBuffer(), (int)buffer.Length, separator);
        }
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (headerEnd < 0) return (null, "", headers, "");
        string head = Encoding.ASCII.GetString(buffer.GetBuffer(), 0, headerEnd);
        string[] lines = head.Split("\r\n");
        string[] first = lines[0].Split(' ');
        if (first.Length < 2) return (null, "", headers, "");
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
        }

        int length = headers.TryGetValue("Content-Length", out string? rawLength) && int.TryParse(rawLength, out int parsed) ? parsed : 0;
        if (length > 4 * 1024 * 1024) throw new InvalidDataException("请求体过大。");
        var body = new byte[length];
        int start = headerEnd + 4;
        int available = Math.Min(Math.Max(0, (int)buffer.Length - start), length);
        if (available > 0) Array.Copy(buffer.GetBuffer(), start, body, 0, available);
        int copied = available;
        while (copied < length)
        {
            int read = await stream.ReadAsync(body.AsMemory(copied));
            if (read <= 0) break;
            copied += read;
        }

        string target = first[1];
        int query = target.IndexOf('?');
        if (query >= 0) target = target[..query];
        return (first[0].ToUpperInvariant(), target, headers, Encoding.UTF8.GetString(body, 0, copied));
    }

    private static int IndexOf(byte[] haystack, int haystackLength, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= haystackLength; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j]) { match = false; break; }
            }
            if (match) return i;
        }
        return -1;
    }

    private static async Task WriteAsync(NetworkStream stream, int status, object payload, string contentType)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(payload, Json);
        var head = new StringBuilder();
        head.Append("HTTP/1.1 ").Append(status).Append(' ').Append(Reason(status)).Append("\r\n");
        head.Append("Content-Type: ").Append(contentType).Append("\r\n");
        head.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        head.Append("Cache-Control: no-store\r\n");
        head.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()));
        if (body.Length > 0) await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK",
        400 => "Bad Request",
        401 => "Unauthorized",
        404 => "Not Found",
        409 => "Conflict",
        _ => "Internal Server Error",
    };

    // ── 握手文件 ────────────────────────────────────────────────────────────

    private static void WriteDiscovery(int port, string secret)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DiscoveryPath)!);
            var payload = new
            {
                port,
                token = secret,
                pid = Environment.ProcessId,
                version = BuildInfo.Version,
                startedAt = DateTimeOffset.Now,
            };
            string temp = DiscoveryPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(payload, Json));
            File.Move(temp, DiscoveryPath, true);
            Log("握手文件：" + DiscoveryPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log("写握手文件失败：" + e.Message);
        }
    }

    private static void TryDeleteDiscovery()
    {
        try
        {
            if (File.Exists(DiscoveryPath)) File.Delete(DiscoveryPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 退出时删不掉握手文件不影响下次启动（会被覆盖）。
        }
    }

    private static void Log(string message)
    {
        string line = DateTimeOffset.Now.ToString("HH:mm:ss.fff") + "  " + message;
        try { Console.WriteLine("[service] " + message); }
        catch (IOException) { /* WinExe 没有控制台 */ }
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PenAccountSwitcher", "service.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, line + Environment.NewLine);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 日志写不进去不影响服务本身。
        }
    }
}