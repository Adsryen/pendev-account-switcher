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
    string? AgentId = null)
{
    internal string Display => $"[{Timestamp.LocalDateTime:HH:mm:ss}] {RemoteAddress,-15}  {Method,-6} {Path}  {StatusCode}  {DurationMs} ms" +
        (AgentId == null ? "" : $"  agent={AgentId}");
}

internal sealed class McpBridge : IAsyncDisposable
{
    internal const string TargetToolName = "pendev_proxy_target";
    internal const string AgentArgumentName = "pendev_agent_id";
    internal const string AgentHeaderName = "X-Pen-Agent-Id";
    internal const int MaxParallelAgents = 6;
    private const string AgentItemKey = "PenAccounts.McpAgentId";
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
        catalog = new AgentConnection(command, arguments, "catalog");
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
                if (!string.Equals(req.Host.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(req.Host.Host, "localhost", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(req.Host.Host, advertised?.Host, StringComparison.OrdinalIgnoreCase))
                { http.Response.StatusCode = statusCode = StatusCodes.Status403Forbidden; return; }
                if (req.Headers.TryGetValue("Origin", out var origin) && !string.Equals(origin, "http://" + req.Host, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(origin, advertised?.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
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
                string? agentId = http.Items.TryGetValue(AgentItemKey, out object? value) ? value as string : null;
                try { this.requestLog?.Invoke(new(DateTimeOffset.Now, remote, req.Method, req.Path.Value ?? "/", statusCode, timer.ElapsedMilliseconds, agentId)); }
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
        Volatile.Write(ref published, value);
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
            result.Tools = result.Tools.Where(tool => tool.Name != TargetToolName).Select(AddAgentRouting).Append(TargetTool(target)).ToList();
            return result;
        }, lifetime.Token).ConfigureAwait(false);
    }

    private ValueTask<CallToolResult> CallTool(CallToolRequestParams request, CancellationToken ct)
    {
        string agentId = TakeAgentId(request, Header(AgentHeaderName), Header("Mcp-Session-Id"));
        if (httpContext.HttpContext != null) httpContext.HttpContext.Items[AgentItemKey] = agentId;
        if (request.Name == TargetToolName) return ValueTask.FromResult(TargetResult(TargetUri, agentId));
        return Forward(agentId, async (client, token) =>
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
        }, ct);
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
        tool.InputSchema = JsonSerializer.SerializeToElement(schema);
        tool.Description = (tool.Description?.TrimEnd() + Environment.NewLine + Environment.NewLine +
            $"并行模式：每个 Agent 在所有工具调用中传入稳定且不同的 {AgentArgumentName}，代理会为其保持独立 Pencil 连接。").TrimStart();
        return tool;
    }

    internal static string TakeAgentId(CallToolRequestParams request, string? headerAgentId = null, string? sessionId = null)
    {
        string? argumentAgentId = null;
        if (request.Arguments != null && request.Arguments.Remove(AgentArgumentName, out JsonElement value))
        {
            if (value.ValueKind != JsonValueKind.String) throw new ArgumentException($"{AgentArgumentName} 必须是字符串。");
            argumentAgentId = value.GetString();
        }
        return NormalizeAgentId(argumentAgentId ?? headerAgentId ?? sessionId ?? "default");
    }

    internal static string NormalizeAgentId(string value)
    {
        value = value.Trim();
        if (value.Length is < 1 or > 64 || value.Any(c => !char.IsLetterOrDigit(c) && c is not '-' and not '_' and not '.' and not ':'))
            throw new ArgumentException("Agent 标识需为 1–64 个字母、数字、点、短横线、下划线或冒号。");
        return value;
    }

    internal static string[] AgentArguments(IReadOnlyList<string> arguments, string agentId)
    {
        string name = "PenAccountSwitcher-" + NormalizeAgentId(agentId);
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

    internal static Tool TargetTool(string? targetUri) => new()
    {
        Name = TargetToolName,
        Title = "查看 Pen 目标文件",
        Description = targetUri == null
            ? "开始编辑前调用此工具。当前代理跟随 Pen 桌面端的当前文档；随后调用 get_app_state 获取活动文档 URI，并把该 URI 用于后续工具。"
            : $"开始编辑前调用此工具。当前代理固定到 {targetUri}，所有包含 uri 参数的工具都会由代理锁定到该文件。",
        InputSchema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new Dictionary<string, object>
            {
                [AgentArgumentName] = new { type = "string", maxLength = 64, description = "并行调用时使用稳定且不同的 Agent 标识，例如 lane-1。" }
            },
            additionalProperties = false
        })
    };

    internal static CallToolResult TargetResult(string? targetUri, string agentId = "default")
    {
        var payload = new
        {
            mode = targetUri == null ? "follow-current" : "fixed",
            uri = targetUri,
            agentId,
            maxParallelAgents = MaxParallelAgents,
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

    private async ValueTask<T> Forward<T>(string agentId, Func<McpClient, CancellationToken, ValueTask<T>> action, CancellationToken ct)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(4));
        AgentConnection agent;
        lock (agentsSync)
        {
            if (!agents.TryGetValue(agentId, out agent!))
            {
                if (agents.Count >= MaxParallelAgents)
                    throw new InvalidOperationException($"MCP 代理最多同时保持 {MaxParallelAgents} 个 Agent 连接，请复用已有 {AgentArgumentName}。");
                agent = new AgentConnection(command, arguments, agentId);
                agents.Add(agentId, agent);
            }
        }
        return await agent.Invoke(action, lifetime.Token).ConfigureAwait(false);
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

    private sealed class AgentConnection(string command, IReadOnlyList<string> arguments, string agentId) : IAsyncDisposable
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        private McpClient? client;

        internal async ValueTask<T> Invoke<T>(Func<McpClient, CancellationToken, ValueTask<T>> action, CancellationToken ct)
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                client ??= await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
                {
                    Command = command,
                    Arguments = AgentArguments(arguments, agentId),
                    Name = "pencil-" + agentId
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
