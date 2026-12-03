using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace PenAccounts;

internal sealed record McpProxyCall(DateTimeOffset Timestamp, string RemoteAddress, string Method, string Path, int StatusCode, long DurationMs,
    string? AgentId = null, string? AgentName = null)
{
    internal string Display => $"[{Timestamp.LocalDateTime:HH:mm:ss}] {RemoteAddress,-15}  {Method,-6} {Path}  {StatusCode}  {DurationMs} ms" +
        (AgentId == null ? "" : $"  agent={AgentId}") + (AgentName == null ? "" : $"  name={AgentName}");
}

internal sealed record AgentRoute(string Id, string Name);

internal sealed class McpBridge : IAsyncDisposable
{
    internal const string TargetToolName = "pendev_proxy_target";
    internal const string SpawnAgentsToolName = "pendev_spawn_agents";
    internal const string AgentArgumentName = "pendev_agent_id";
    internal const string AgentNameArgument = "pendev_agent_name";
    internal const string AgentHeaderName = "X-Pen-Agent-Id";
    internal const string AgentNameHeader = "X-Pen-Agent-Name";
    internal const int MaxParallelAgents = 10;
    internal const int MaxBuiltInAgents = 10;
    private const string NativeSpawnAgentsToolName = "spawn_agents";
    private const string AgentRouteItemKey = "PenAccounts.McpAgentRoute";
    private readonly WebApplication app;
    private readonly CancellationTokenSource stopping = new();
    private readonly ConcurrentDictionary<string, bool> uriTools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AgentConnection> agents = new(StringComparer.Ordinal);
    private readonly object agentsSync = new();
    private readonly string command;
    private readonly IReadOnlyList<string> arguments;
    private readonly Action<McpProxyCall>? requestLog;
    private readonly IHttpContextAccessor httpContext;
    private readonly AgentConnection catalog;
    private readonly HashSet<string> localHosts = LocalIpv4Hosts();
    private string token;
    internal string Token => Volatile.Read(ref token);
    internal int ListeningPort => new Uri(app.Urls.Single()).Port;
    internal string Endpoint => Volatile.Read(ref published)?.AbsoluteUri ?? (app.Urls.Single() + "/mcp");
    private Uri? published;
    private string? targetUri;
    internal string? TargetUri => Volatile.Read(ref targetUri);

    private McpBridge(string command, IReadOnlyList<string> arguments, int port, string token, Uri? published, string? targetFile,
        Action<McpProxyCall>? requestLog)
    {
        if (!IsValidToken(token)) throw new ArgumentException("MCP 代理令牌格式无效。", nameof(token));
        this.published = published;
        this.command = command;
        this.arguments = arguments;
        this.token = token;
        catalog = new AgentConnection(command, arguments, new AgentRoute("catalog", "PenAccountSwitcher"), false);
        targetUri = TargetFileUri(targetFile);
        this.requestLog = requestLog;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => {
            k.Listen(published == null ? IPAddress.Loopback : IPAddress.Any, port);
            k.Limits.MaxRequestBodySize = 4 * 1024 * 1024;
            k.Limits.MaxConcurrentConnections = 32;
        });
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddMcpServer().WithHttpTransport(o => {
            o.SessionMode = HttpServerSessionMode.Stateless;
        }).WithListToolsHandler((r, ct) => ListTools(r.Params ?? new(), ct))
          .WithCallToolHandler((r, ct) => CallTool(r.Params!, ct));
        app = builder.Build();
        httpContext = app.Services.GetRequiredService<IHttpContextAccessor>();
        app.Use(async (http, next) => {
            var timer = Stopwatch.StartNew();
            int statusCode = StatusCodes.Status200OK;
            var req = http.Request;
            var advertised = Volatile.Read(ref published);
            try
            {
                if (!IsAllowedHost(req.Host.Host, advertised, localHosts))
                { http.Response.StatusCode = statusCode = StatusCodes.Status403Forbidden; return; }
                if (req.Headers.TryGetValue("Origin", out var origin) && !IsAllowedOrigin(origin.ToString(), req.Scheme, req.Host, advertised, localHosts))
                { http.Response.StatusCode = statusCode = StatusCodes.Status403Forbidden; return; }
                var auth = req.Headers.Authorization.ToString();
                if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(auth), Encoding.ASCII.GetBytes("Bearer " + Token)))
                { http.Response.Headers.WWWAuthenticate = "Bearer"; http.Response.StatusCode = statusCode = StatusCodes.Status401Unauthorized; return; }
                await next(http);
                statusCode = http.Response.StatusCode;
            }
            catch
            {
                statusCode = StatusCodes.Status500InternalServerError;
                throw;
            }
            finally
            {
                timer.Stop();
                string remote = http.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "未知地址";
                var route = http.Items.TryGetValue(AgentRouteItemKey, out object? value) ? value as AgentRoute : null;
                try { this.requestLog?.Invoke(new(DateTimeOffset.Now, remote, req.Method, req.Path.Value ?? "/", statusCode, timer.ElapsedMilliseconds, route?.Id, route?.Name)); }
                catch { }
            }
        });
        app.MapMcp("/mcp");
    }

    internal static string GenerateToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    internal static bool IsValidToken(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    internal void UpdateToken(string value)
    {
        if (!IsValidToken(value)) throw new ArgumentException("MCP 代理令牌格式无效。", nameof(value));
        Volatile.Write(ref token, value.ToUpperInvariant());
    }

    internal void UpdatePublished(Uri value)
    {
        if (value.HostNameType != UriHostNameType.IPv4 || value.IsLoopback || value.Host == "0.0.0.0")
            throw new ArgumentException("MCP 代理客户端地址需要使用可达的 IPv4。", nameof(value));
        lock (localHosts) localHosts.Add(value.Host);
        Volatile.Write(ref published, value);
    }

    private static HashSet<string> LocalIpv4Hosts()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "127.0.0.1", "localhost" };
        try
        {
            foreach (var adapter in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                foreach (var address in adapter.GetIPProperties().UnicastAddresses)
                    if (address.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        result.Add(address.Address.ToString());
            }
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { }
        return result;
    }

    internal static bool IsAllowedHost(string host, Uri? advertised, IEnumerable<string> localAddresses)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(host, advertised?.Host, StringComparison.OrdinalIgnoreCase)) return true;
        return localAddresses.Contains(host, StringComparer.OrdinalIgnoreCase);
    }

    internal static bool IsAllowedOrigin(string origin, string requestScheme, HostString requestHost, Uri? advertised,
        IEnumerable<string> localAddresses)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var value)) return false;
        int requestPort = requestHost.Port ?? (string.Equals(requestScheme, "https", StringComparison.OrdinalIgnoreCase) ? 443 : 80);
        return string.Equals(value.Scheme, requestScheme, StringComparison.OrdinalIgnoreCase) && value.Port == requestPort &&
            IsAllowedHost(value.Host, advertised, localAddresses);
    }

    internal void UpdateTargetFile(string? value) => Volatile.Write(ref targetUri, TargetFileUri(value));

    internal static async Task<McpBridge> Start(string command, IReadOnlyList<string> args, int port, string token, Uri? published = null,
        string? targetFile = null, Action<McpProxyCall>? requestLog = null)
    {
        var bridge = new McpBridge(command, args, port, token, published, targetFile, requestLog);
        try { await bridge.app.StartAsync().ConfigureAwait(false); return bridge; }
        catch { await bridge.DisposeAsync(); throw; }
    }

    private async ValueTask<ListToolsResult> ListTools(ListToolsRequestParams request, CancellationToken ct)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(4));
        return await catalog.Invoke(async (client, token) =>
        {
            var result = await client.ListToolsAsync(request, token).ConfigureAwait(false);
            CacheTools(result.Tools);
            string? target = TargetUri;
            if (target != null)
            {
                foreach (var tool in result.Tools.Where(ToolAcceptsUri))
                    tool.Description = (tool.Description?.TrimEnd() + Environment.NewLine + Environment.NewLine +
                        $"MCP 代理已锁定目标文件：{target}。代理会覆盖本次调用的 uri 参数。").TrimStart();
            }
            var tools = result.Tools.Where(tool => tool.Name != TargetToolName && tool.Name != SpawnAgentsToolName)
                .Select(tool => AddAgentRouting(DescribeNativeSpawnAgents(tool))).ToList();
            if (result.Tools.Any(tool => tool.Name == NativeSpawnAgentsToolName)) tools.Add(SpawnAgentsTool(target));
            tools.Add(TargetTool(target));
            result.Tools = tools;
            return result;
        }, lifetime.Token).ConfigureAwait(false);
    }

    private ValueTask<CallToolResult> CallTool(CallToolRequestParams request, CancellationToken ct)
    {
        AgentRoute route = TakeAgentRoute(request, Header(AgentHeaderName), Header(AgentNameHeader), Header("Mcp-Session-Id"));
        if (httpContext.HttpContext != null) httpContext.HttpContext.Items[AgentRouteItemKey] = route;
        if (request.Name == TargetToolName) return ValueTask.FromResult(TargetResult(TargetUri, route));
        request.Name = ForwardToolName(request.Name);
        Func<McpClient, CancellationToken, ValueTask<CallToolResult>> action = async (client, token) =>
        {
            string? target = TargetUri;
            if (target != null)
            {
                if (!uriTools.TryGetValue(request.Name, out bool acceptsUri))
                {
                    var tools = await client.ListToolsAsync(new ListToolsRequestParams(), token).ConfigureAwait(false);
                    CacheTools(tools.Tools);
                    acceptsUri = uriTools.GetValueOrDefault(request.Name);
                }
                if (acceptsUri) ApplyTarget(request, target);
            }
            return await client.CallToolAsync(request, token).ConfigureAwait(false);
        };
        return request.Name == NativeSpawnAgentsToolName ? SpawnAlongGateway(action, ct) : Forward(route, action, ct);
    }

    private const string UpstreamBaseHeader = "X-Pendev-Upstream-Base-Url";
    private const string UpstreamKeyHeader = "X-Pendev-Upstream-Key";
    private const string UpstreamModelHeader = "X-Pendev-Upstream-Model";
    private const string UpstreamApiHeader = "X-Pendev-Upstream-Api";

    /// <summary>
    /// spawn 转发：网关在跑时先取全局锁，把 Pen 的 provider 指向网关并写入本次会话令牌，
    /// 等 Pen 的内置 agent 真正读到配置（首个请求打到网关）后才放行下一个调用方。
    /// </summary>
    private async ValueTask<CallToolResult> SpawnAlongGateway(Func<McpClient, CancellationToken, ValueTask<CallToolResult>> action, CancellationToken ct)
    {
        var gateway = GatewayRuntime.Current;
        if (gateway is not { Running: true }) return await ForwardCoordinator(action, ct).ConfigureAwait(false);
        await using var lease = await gateway.BeginSpawnAsync(CallerUpstream(gateway.Current), ct).ConfigureAwait(false);
        var result = await ForwardCoordinator(action, ct).ConfigureAwait(false);
        await lease.WaitForPenAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        return result;
    }

    /// <summary>调用方在 MCP 请求头里自带模型 API 时优先使用它，否则回落到页面配置的默认上游。</summary>
    private GatewayConfig? CallerUpstream(GatewayConfig fallback)
    {
        string? baseUrl = Header(UpstreamBaseHeader)?.Trim().TrimEnd('/');
        string? key = Header(UpstreamKeyHeader)?.Trim();
        if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(key)) return null;
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return null;
        string? model = Header(UpstreamModelHeader)?.Trim();
        string? api = Header(UpstreamApiHeader)?.Trim();
        return fallback with
        {
            BaseUrl = baseUrl,
            Key = key,
            Model = string.IsNullOrEmpty(model) ? fallback.Model : model,
            Api = string.IsNullOrEmpty(api) ? fallback.Api : api
        };
    }

    private string? Header(string name)
    {
        var request = httpContext.HttpContext?.Request;
        return request != null && request.Headers.TryGetValue(name, out var values) ? values.FirstOrDefault() : null;
    }

    internal static string? TargetFileUri(string? value)
    {
        string? path = McpProxySettings.NormalizeTargetFile(value);
        return path == null ? null : new Uri(path).AbsoluteUri;
    }

    internal static bool ToolAcceptsUri(Tool tool)
    {
        var schema = tool.InputSchema;
        return schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("properties", out var properties) &&
            properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty("uri", out _);
    }

    internal static bool ApplyTarget(CallToolRequestParams request, Tool tool, string targetUri)
    {
        if (!ToolAcceptsUri(tool)) return false;
        ApplyTarget(request, targetUri);
        return true;
    }

    private static void ApplyTarget(CallToolRequestParams request, string targetUri)
    {
        request.Arguments ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        request.Arguments["uri"] = JsonSerializer.SerializeToElement(targetUri);
    }

    private void CacheTools(IEnumerable<Tool> tools)
    {
        foreach (var tool in tools) uriTools[tool.Name] = ToolAcceptsUri(tool);
    }

    internal static Tool AddAgentRouting(Tool tool)
    {
        JsonObject schema;
        try { schema = JsonNode.Parse(tool.InputSchema.GetRawText()) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { schema = new JsonObject(); }
        schema["type"] ??= "object";
        if (schema["properties"] is not JsonObject properties)
        {
            properties = new JsonObject();
            schema["properties"] = properties;
        }
        properties[AgentArgumentName] = new JsonObject
        {
            ["type"] = "string",
            ["maxLength"] = 64,
            ["description"] = $"并行调用时为每个 Agent 使用稳定且不同的标识，例如 lane-1。代理最多保持 {MaxParallelAgents} 路独立 Pencil 连接。"
        };
        properties[AgentNameArgument] = new JsonObject
        {
            ["type"] = "string",
            ["maxLength"] = 64,
            ["description"] = $"外部 Agent 的路由与日志名称，例如订单导入。该名称会传给 Pen 的 --agent 参数；Pen 桌面端通常把外部连接显示为同一个远端客户端指针。多个可见指针使用 {SpawnAgentsToolName}。"
        };
        tool.InputSchema = JsonSerializer.SerializeToElement(schema);
        tool.Description = (tool.Description?.TrimEnd() + Environment.NewLine + Environment.NewLine +
            $"并行模式：最多 {MaxParallelAgents} 路。每个 Agent 在所有工具调用中持续传入稳定且不同的 {AgentArgumentName}，" +
            $"并通过 {AgentNameArgument} 设置路由与日志名称；同一标识的名称需保持一致。外部连接在 Pen 中通常合并显示为一个远端客户端指针；" +
            $"需要多个可见指针时调用 {SpawnAgentsToolName}。").TrimStart();
        return tool;
    }

    private static Tool DescribeNativeSpawnAgents(Tool tool)
    {
        if (tool.Name != NativeSpawnAgentsToolName) return tool;
        tool.Description = (tool.Description?.TrimEnd() + Environment.NewLine + Environment.NewLine +
            $"此工具调用 Pen 内置 designer agents，并在画布中显示多个独立指针。建议调用代理提供的 {SpawnAgentsToolName}，其参数说明更完整。" +
            "内置 agents 使用 Pen 自身的模型、套餐额度和任务调度。").TrimStart();
        return tool;
    }

    internal static string ForwardToolName(string name) =>
        string.Equals(name, SpawnAgentsToolName, StringComparison.Ordinal) ? NativeSpawnAgentsToolName : name;

    internal static AgentRoute TakeAgentRoute(CallToolRequestParams request, string? headerAgentId = null, string? headerAgentName = null,
        string? sessionId = null)
    {
        string? argumentAgentId = null;
        if (request.Arguments != null && request.Arguments.Remove(AgentArgumentName, out JsonElement value))
        {
            if (value.ValueKind != JsonValueKind.String) throw new ArgumentException($"{AgentArgumentName} 必须是字符串。");
            argumentAgentId = value.GetString();
        }
        string? argumentAgentName = null;
        if (request.Arguments != null && request.Arguments.Remove(AgentNameArgument, out JsonElement nameValue))
        {
            if (nameValue.ValueKind != JsonValueKind.String) throw new ArgumentException($"{AgentNameArgument} 必须是字符串。");
            argumentAgentName = nameValue.GetString();
        }
        string id = NormalizeAgentId(argumentAgentId ?? headerAgentId ?? sessionId ?? "default");
        string name = NormalizeAgentName(argumentAgentName ?? headerAgentName ?? (id == "default" ? "PenAccountSwitcher" : id));
        return new AgentRoute(id, name);
    }

    internal static string NormalizeAgentId(string value)
    {
        value = value.Trim();
        if (value.Length is < 1 or > 64 || value.Any(c => !char.IsLetterOrDigit(c) && c is not '-' and not '_' and not '.' and not ':'))
            throw new ArgumentException("Agent 标识需为 1–64 个字母、数字、点、短横线、下划线或冒号。");
        return value;
    }

    internal static string NormalizeAgentName(string value)
    {
        value = value.Trim();
        if (value.Length is < 1 or > 64 || value.Any(char.IsControl))
            throw new ArgumentException("Agent 路由名称需为 1–64 个可显示字符，且不能包含控制字符。");
        return value;
    }

    internal static string[] AgentArguments(IReadOnlyList<string> arguments, string agentName)
    {
        string name = NormalizeAgentName(agentName);
        var result = arguments.ToList();
        int index = result.FindIndex(value => string.Equals(value, "--agent", StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            if (index + 1 < result.Count) result[index + 1] = name;
            else result.Add(name);
        }
        else
        {
            result.Add("--agent");
            result.Add(name);
        }
        return result.ToArray();
    }

    internal static IList<string> ConnectionArguments(IReadOnlyList<string> arguments, string agentName, bool includeAgentArgument) =>
        includeAgentArgument ? AgentArguments(arguments, agentName) : arguments.ToList();

    internal static Tool TargetTool(string? targetUri) => new()
    {
        Name = TargetToolName,
        Title = "查看 Pen 目标文件",
        Description = targetUri == null
            ? $"开始编辑前调用此工具。当前代理跟随 Pen 桌面端的当前文档；随后调用 get_app_state 获取活动文档 URI，并把该 URI 用于后续工具。" +
              $"外部 Agent 并行最多 {MaxParallelAgents} 路，每路通过 {AgentArgumentName} 设置稳定连接标识，通过 {AgentNameArgument} 设置路由名称。多个 Pen 可见指针使用 {SpawnAgentsToolName}。"
            : $"开始编辑前调用此工具。当前代理固定到 {targetUri}，所有包含 uri 参数的工具都会由代理锁定到该文件。" +
              $"外部 Agent 并行最多 {MaxParallelAgents} 路，每路通过 {AgentArgumentName} 设置稳定连接标识，通过 {AgentNameArgument} 设置路由名称。多个 Pen 可见指针使用 {SpawnAgentsToolName}。",
        InputSchema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new Dictionary<string, object>
            {
                [AgentArgumentName] = new { type = "string", maxLength = 64, description = "并行调用时使用稳定且不同的连接标识，例如 lane-1。" },
                [AgentNameArgument] = new { type = "string", maxLength = 64, description = "外部 Agent 的路由与日志名称，例如订单导入；同一连接标识需保持名称一致。" }
            },
            additionalProperties = false
        })
    };

    internal static Tool SpawnAgentsTool(string? targetUri) => new()
    {
        Name = SpawnAgentsToolName,
        Title = "创建 Pen 内置多指针 Agent",
        Description = $"需要在 Pen 画布中看到多个独立指针时调用。代理会转发到 Pen 原生 {NativeSpawnAgentsToolName}，一次创建最多 {MaxBuiltInAgents} 个 designer agents。" +
            "每个 config 项描述一项独立设计任务，并通过 containerNodes 限定到互不重叠的容器。" +
            "本机模拟网关运行时，代理会在转发前把 Pen 的模型出口切到本次调用方的上游（请求头 X-Pendev-Upstream-Base-Url / -Key / -Model / -Api 优先，否则用页面配置的默认上游），切换期间其他 spawn 会排队。" +
            (targetUri == null ? "传入当前活动 .pen 文件的 uri。" : $"代理已锁定目标文件 {targetUri}，传入的 uri 会被覆盖。"),
        InputSchema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new Dictionary<string, object>
            {
                ["uri"] = new { type = "string", description = "目标 .pen 文件 URI。固定目标模式下由代理覆盖。" },
                ["config"] = new
                {
                    type = "array",
                    minItems = 1,
                    maxItems = MaxBuiltInAgents,
                    description = "Pen 内置 designer agent 任务列表。每项使用独立容器以形成清晰分工。",
                    items = new
                    {
                        type = "object",
                        properties = new Dictionary<string, object>
                        {
                            ["prompt"] = new { type = "string", minLength = 1, description = "该 designer agent 的完整设计任务。" },
                            ["containerNodes"] = new { type = "array", minItems = 1, items = new { type = "string" }, description = "该 agent 独占的容器节点 ID 列表。" }
                        },
                        required = new[] { "prompt", "containerNodes" },
                        additionalProperties = false
                    }
                },
                [AgentArgumentName] = new { type = "string", maxLength = 64, description = "承载本次调用的外部代理连接标识。" },
                [AgentNameArgument] = new { type = "string", maxLength = 64, description = "承载本次调用的外部代理路由与日志名称。" }
            },
            required = targetUri == null ? new[] { "uri", "config" } : new[] { "config" },
            additionalProperties = false
        })
    };

    internal static CallToolResult TargetResult(string? targetUri, AgentRoute? route = null)
    {
        route ??= new AgentRoute("default", "PenAccountSwitcher");
        var payload = new
        {
            mode = targetUri == null ? "follow-current" : "fixed",
            uri = targetUri,
            agentId = route.Id,
            agentName = route.Name,
            maxParallelAgents = MaxParallelAgents,
            concurrency = new
            {
                externalAgents = $"最多 {MaxParallelAgents} 路调用方模型连接；Pen 通常显示一个外部客户端指针。",
                visiblePointers = $"调用 {SpawnAgentsToolName} 创建最多 {MaxBuiltInAgents} 个 Pen 内置 designer agents。"
            },
            next = targetUri == null
                ? "Call get_app_state, select the active document URI, then pass it to tools that require uri."
                : "Use the returned URI. The proxy enforces it for every tool that accepts uri."
        };
        return new CallToolResult
        {
            Content = [new TextContentBlock { Text = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }) }],
            StructuredContent = JsonSerializer.SerializeToElement(payload)
        };
    }

    private async ValueTask<T> Forward<T>(AgentRoute route, Func<McpClient, CancellationToken, ValueTask<T>> action, CancellationToken ct)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(4));
        AgentConnection agent;
        lock (agentsSync)
        {
            if (!agents.TryGetValue(route.Id, out agent!))
            {
                if (agents.Count >= MaxParallelAgents)
                    throw new InvalidOperationException($"MCP 代理最多同时保持 {MaxParallelAgents} 个 Agent 连接，请复用已有 {AgentArgumentName}。");
                agent = new AgentConnection(command, arguments, route);
                agents.Add(route.Id, agent);
            }
            else EnsureAgentName(route.Id, agent.Name, route.Name);
        }
        return await agent.Invoke(action, lifetime.Token).ConfigureAwait(false);
    }

    private async ValueTask<T> ForwardCoordinator<T>(Func<McpClient, CancellationToken, ValueTask<T>> action, CancellationToken ct)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(4));
        await using var client = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = command,
            Arguments = arguments.ToList(),
            Name = "pencil-spawn-coordinator-" + Guid.NewGuid().ToString("N")
        }), cancellationToken: lifetime.Token).ConfigureAwait(false);
        return await action(client, lifetime.Token).ConfigureAwait(false);
    }

    internal static void EnsureAgentName(string agentId, string existingName, string requestedName)
    {
        if (!string.Equals(existingName, requestedName, StringComparison.Ordinal))
            throw new InvalidOperationException($"Agent 标识 {agentId} 已绑定路由名称“{existingName}”，请继续使用该名称或更换 {AgentArgumentName}。");
    }

    public async ValueTask DisposeAsync()
    {
        stopping.Cancel();
        try { await app.StopAsync().ConfigureAwait(false); }
        finally
        {
            AgentConnection[] active;
            lock (agentsSync) { active = agents.Values.ToArray(); agents.Clear(); }
            foreach (var agent in active) await agent.DisposeAsync().ConfigureAwait(false);
            await catalog.DisposeAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
            stopping.Dispose();
        }
    }

    private sealed class AgentConnection(string command, IReadOnlyList<string> arguments, AgentRoute route, bool includeAgentArgument = true) : IAsyncDisposable
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        private McpClient? client;
        internal string Name => route.Name;

        internal async ValueTask<T> Invoke<T>(Func<McpClient, CancellationToken, ValueTask<T>> action, CancellationToken ct)
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                client ??= await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
                {
                    Command = command,
                    Arguments = ConnectionArguments(arguments, route.Name, includeAgentArgument),
                    Name = includeAgentArgument ? "pencil-" + route.Id : "pencil-coordinator"
                }), cancellationToken: ct).ConfigureAwait(false);
                return await action(client, ct).ConfigureAwait(false);
            }
            catch
            {
                var failed = client;
                client = null;
                if (failed != null) try { await failed.DisposeAsync().ConfigureAwait(false); } catch { }
                throw;
            }
            finally { gate.Release(); }
        }

        public async ValueTask DisposeAsync()
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (client != null) await client.DisposeAsync().ConfigureAwait(false);
                client = null;
            }
            finally { gate.Release(); gate.Dispose(); }
        }
    }
}
