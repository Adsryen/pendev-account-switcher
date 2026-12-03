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
using Microsoft.Extensions.Logging;

namespace PenAccounts;

internal sealed class GatewaySession
{
    internal GatewaySession(string token, GatewayConfig upstream)
    {
        Token = token;
        Upstream = upstream;
    }

    internal string Token { get; }
    internal GatewayConfig Upstream { get; }
    internal DateTimeOffset CreatedAt { get; } = DateTimeOffset.Now;
    internal DateTimeOffset LastUsedAt { get; private set; } = DateTimeOffset.Now;
    internal TaskCompletionSource<bool> FirstUse { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void Touch()
    {
        LastUsedAt = DateTimeOffset.Now;
        FirstUse.TrySetResult(true);
    }
}

/// <summary>
/// 本机模拟网关。Pen 的内置 designer agent 通过 ~/.pencil/models.json 指向这里，
/// 网关把请求按会话语义重写 model 后转发到真正的上游 API，并用上游密钥鉴权。
/// 这样远端调用方用的是自己的模型与额度，而不是 Pen 桌面端里配的那一份。
/// </summary>
internal sealed class ModelGateway : IAsyncDisposable
{
    private readonly HttpClient client = new(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };
    private readonly ConcurrentDictionary<string, GatewaySession> sessions = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim spawnGate = new(1, 1);
    private readonly Action<string>? log;
    private WebApplication? app;
    private volatile GatewayConfig config = GatewayConfig.Default;

    internal ModelGateway(Action<string>? log = null) { this.log = log; }

    internal bool Running => app != null;
    internal int Port => config.Port;
    internal string Endpoint => GatewaySettings.GatewayBaseUrl(config.Port);
    internal GatewayConfig Current => config;

    internal async Task StartAsync(GatewayConfig settings, CancellationToken cancellationToken = default)
    {
        await StopAsync().ConfigureAwait(false);
        config = GatewaySettings.Normalize(settings);
        if (string.IsNullOrEmpty(config.Token)) throw new InvalidOperationException("请先生成网关令牌。");

        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, config.Port);
            k.Limits.MaxRequestBodySize = 32 * 1024 * 1024;
        });
        var application = builder.Build();
        application.Run(context => HandleAsync(context));
        await application.StartAsync(cancellationToken).ConfigureAwait(false);
        app = application;
        Report(config.BaseUrl == null
            ? $"网关已启动 · {Endpoint} · 未配置默认上游，只转发调用方在请求头里带上的模型 API"
            : $"网关已启动 · {Endpoint} · 默认上游 {config.BaseUrl} · 模型 {config.Model ?? "(原样透传)"}");
    }

    internal async Task StopAsync()
    {
        var running = app;
        if (running == null) return;
        app = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await running.StopAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        finally { await running.DisposeAsync().ConfigureAwait(false); }
        sessions.Clear();
        Report("网关已停止");
    }

    /// <summary>
    /// spawn 前切上游：拿到全局锁，登记一条会话，把 Pen 的 provider 指向网关并写入会话令牌。
    /// 调用方在 <see cref="SpawnLease.WaitForPenAsync"/> 之后释放锁，保证 Pen 读走配置前没有第二个调用方插进来。
    /// </summary>
    internal async Task<SpawnLease> BeginSpawnAsync(GatewayConfig? caller, CancellationToken cancellationToken = default)
    {
        await spawnGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            PurgeSessions();
            var upstream = Normalize(caller ?? config);
            if (string.IsNullOrEmpty(upstream.BaseUrl))
            {
                Report("spawn 跳过接管：本次调用方没有带模型 API，Pen 继续用自己的 provider");
                return new SpawnLease(this, new GatewaySession("", upstream), false);
            }
            string token = "PDG-S" + Guid.NewGuid().ToString("N")[..16].ToUpperInvariant();
            var session = new GatewaySession(token, upstream);
            sessions[token] = session;
            var (ok, message) = PenProviderHandoff.Takeover(Endpoint, token);
            Report($"spawn 会话 {token[5..]} · 上游 {upstream.BaseUrl} · 模型 {upstream.Model ?? "(原样)"} · 接管{(ok ? "成功" : "失败：" + message)}");
            return new SpawnLease(this, session, true);
        }
        catch
        {
            spawnGate.Release();
            throw;
        }
    }

    private void ReleaseSpawn() => spawnGate.Release();

    internal sealed class SpawnLease(ModelGateway owner, GatewaySession session, bool installed) : IAsyncDisposable
    {
        private int released;

        internal string Token => session.Token;
        internal GatewayConfig Upstream => session.Upstream;

        /// <summary>等待 Pen 的内置 agent 第一次打到网关，说明它已经读走了这次写入的 provider 配置。</summary>
        internal async Task<bool> WaitForPenAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            if (!installed) return true;
            var finished = await Task.WhenAny(session.FirstUse.Task, Task.Delay(timeout, cancellationToken)).ConfigureAwait(false);
            return finished == session.FirstUse.Task;
        }

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref released, 1) == 0) owner.ReleaseSpawn();
            return ValueTask.CompletedTask;
        }
    }

    private void PurgeSessions()
    {
        var cutoff = DateTimeOffset.Now.AddHours(-2);
        foreach (var (token, session) in sessions)
            if (session.LastUsedAt < cutoff) sessions.TryRemove(token, out _);
    }

    private async Task HandleAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "/";
        if (!path.StartsWith("/v1", StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var authorization = context.Request.Headers.Authorization.ToString();
        var upstream = Resolve(authorization);
        if (upstream == null)
        {
            context.Response.Headers.WWWAuthenticate = "Bearer";
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            Report($"拒绝 {path}：网关令牌不匹配");
            return;
        }

        if (HttpMethods.IsGet(context.Request.Method) && path.TrimEnd('/').EndsWith("/models", StringComparison.Ordinal))
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                @object = "list",
                data = new[] { new { id = upstream.Model ?? "gateway", @object = "model", owned_by = "pendev-account-switcher" } }
            });
            context.Response.ContentType = "application/json";
            await context.Response.Body.WriteAsync(payload, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (upstream.BaseUrl == null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("{\"error\":{\"message\":\"没有可用的上游模型：请在 MCP 请求头里带上 X-Pendev-Upstream-Base-Url 与 X-Pendev-Upstream-Key，或在模拟网关页配置默认上游。\"}}").ConfigureAwait(false);
            Report($"拒绝 {path}：没有可用的上游模型");
            return;
        }

        var timer = Stopwatch.StartNew();
        string tail = path.Length > 3 ? path[3..] : "/";
        var target = new Uri(upstream.BaseUrl!.TrimEnd('/') + tail);
        int status = StatusCodes.Status502BadGateway;
        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), target);
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                byte[] body = await ReadBodyAsync(context.Request).ConfigureAwait(false);
                if (body.Length > 0) body = RewriteModel(body, upstream.Model);
                var content = new ByteArrayContent(body);
                if (context.Request.ContentType is { Length: > 0 } contentType)
                    content.Headers.TryAddWithoutValidation("Content-Type", contentType);
                request.Content = content;
            }
            if (context.Request.Headers.Accept.ToString() is { Length: > 0 } accept)
                request.Headers.TryAddWithoutValidation("Accept", accept);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + upstream.Key);

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted).ConfigureAwait(false);
            status = (int)response.StatusCode;
            context.Response.StatusCode = status;
            foreach (var header in response.Headers)
            {
                if (header.Key is "Transfer-Encoding" or "Connection" or "Content-Length") continue;
                context.Response.Headers[header.Key] = header.Value.ToArray();
            }
            foreach (var header in response.Content.Headers)
            {
                if (header.Key is "Transfer-Encoding" or "Content-Length") continue;
                context.Response.Headers[header.Key] = header.Value.ToArray();
            }
            context.Response.Headers.Remove("transfer-encoding");
            await using var upload = await response.Content.ReadAsStreamAsync(context.RequestAborted).ConfigureAwait(false);
            var buffer = new byte[16 * 1024];
            int read;
            while ((read = await upload.ReadAsync(buffer, context.RequestAborted).ConfigureAwait(false)) > 0)
            {
                await context.Response.Body.WriteAsync(buffer.AsMemory(0, read), context.RequestAborted).ConfigureAwait(false);
                await context.Response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e) when (e is HttpRequestException or UriFormatException or IOException or TaskCanceledException)
        {
            status = StatusCodes.Status502BadGateway;
            if (!context.Response.HasStarted) context.Response.StatusCode = status;
            Report($"上游失败 {path}：{e.Message}");
        }
        finally
        {
            timer.Stop();
            Report($"{context.Request.Method,-4} {path} → {timer.ElapsedMilliseconds} ms · {status} · 上游 {target.Host}");
        }
    }

    /// <summary>会话令牌优先，其次是页面里配置的默认网关令牌。</summary>
    private GatewayConfig? Resolve(string authorization)
    {
        if (!authorization.StartsWith("Bearer ", StringComparison.Ordinal)) return null;
        string token = authorization[7..].Trim();
        if (sessions.TryGetValue(token, out var session))
        {
            session.Touch();
            return session.Upstream;
        }
        byte[] expected = Encoding.ASCII.GetBytes("Bearer " + config.Token);
        byte[] actual = Encoding.ASCII.GetBytes(authorization);
        return actual.Length == expected.Length && CryptographicOperations.FixedTimeEquals(actual, expected) ? config : null;
    }

    private static GatewayConfig Normalize(GatewayConfig value) => GatewaySettings.Normalize(value);

    /// <summary>上游对 max_tokens 的硬上限，超出会直接 400。</summary>
    private const int UpstreamMaxTokens = 393216;
    private static readonly string[] TokenKeys = ["max_tokens", "max_completion_tokens", "max_output_tokens"];

    /// <summary>把模型名换成调用方的模型，并把超出上游上限的 token 数钳回来。</summary>
    private static byte[] RewriteModel(byte[] body, string? model)
    {
        try
        {
            if (JsonNode.Parse(body) is not JsonObject node) return body;
            bool changed = false;
            if (!string.IsNullOrEmpty(model) &&
                (node["model"] is not JsonValue current || !current.TryGetValue<string>(out var name) || name != model))
            {
                node["model"] = model;
                changed = true;
            }
            foreach (var key in TokenKeys)
            {
                if (node[key] is JsonValue value && value.TryGetValue<long>(out var tokens) && tokens > UpstreamMaxTokens)
                {
                    node[key] = UpstreamMaxTokens;
                    changed = true;
                }
            }
            return changed ? JsonSerializer.SerializeToUtf8Bytes(node) : body;
        }
        catch (JsonException) { return body; }
    }

    private static async Task<byte[]> ReadBodyAsync(HttpRequest request)
    {
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, request.HttpContext.RequestAborted).ConfigureAwait(false);
        return buffer.ToArray();
    }

    private void Report(string line) => log?.Invoke(line);

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        spawnGate.Dispose();
        client.Dispose();
    }
}

/// <summary>页面上启动的网关实例，MCP 代理在 spawn 转发时从这里取。</summary>
internal static class GatewayRuntime
{
    internal static ModelGateway? Current { get; set; }
}
