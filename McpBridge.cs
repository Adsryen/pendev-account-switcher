using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Client;

namespace PenAccounts;

internal sealed record McpProxyCall(DateTimeOffset Timestamp, string RemoteAddress, string Method, string Path, int StatusCode, long DurationMs)
{
    internal string Display => $"[{Timestamp.LocalDateTime:HH:mm:ss}] {RemoteAddress,-15}  {Method,-6} {Path}  {StatusCode}  {DurationMs} ms";
}

internal sealed class McpBridge : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly CancellationTokenSource stopping = new();
    private readonly SemaphoreSlim pen = new(1);
    private readonly string command;
    private readonly IReadOnlyList<string> arguments;
    private readonly Action<McpProxyCall>? requestLog;
    private string token;
    internal string Token => Volatile.Read(ref token);
    internal int ListeningPort => new Uri(app.Urls.Single()).Port;
    internal string Endpoint => Volatile.Read(ref published)?.AbsoluteUri ?? (app.Urls.Single() + "/mcp");
    private Uri? published;

    private McpBridge(string command, IReadOnlyList<string> arguments, int port, string token, Uri? published, Action<McpProxyCall>? requestLog)
    {
        if (!IsValidToken(token)) throw new ArgumentException("MCP 代理令牌格式无效。", nameof(token));
        this.published = published;
        this.command = command;
        this.arguments = arguments;
        this.token = token;
        this.requestLog = requestLog;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => {
            k.Listen(published == null ? IPAddress.Loopback : IPAddress.Any, port);
            k.Limits.MaxRequestBodySize = 4 * 1024 * 1024;
            k.Limits.MaxConcurrentConnections = 32;
        });
        builder.Services.AddMcpServer().WithHttpTransport(o => {
            o.SessionMode = HttpServerSessionMode.Stateless;
        }).WithListToolsHandler((r, ct) => Forward((client, token) => client.ListToolsAsync(r.Params ?? new(), token), ct))
          .WithCallToolHandler((r, ct) => Forward((client, token) => client.CallToolAsync(r.Params!, token), ct));
        app = builder.Build();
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
                try { this.requestLog?.Invoke(new(DateTimeOffset.Now, remote, req.Method, req.Path.Value ?? "/", statusCode, timer.ElapsedMilliseconds)); }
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

    internal static async Task<McpBridge> Start(string command, IReadOnlyList<string> args, int port, string token, Uri? published = null,
        Action<McpProxyCall>? requestLog = null)
    {
        var bridge = new McpBridge(command, args, port, token, published, requestLog);
        try { await bridge.app.StartAsync().ConfigureAwait(false); return bridge; }
        catch { await bridge.DisposeAsync(); throw; }
    }

    private async ValueTask<T> Forward<T>(Func<McpClient, CancellationToken, ValueTask<T>> action, CancellationToken ct)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(4));
        await pen.WaitAsync(lifetime.Token).ConfigureAwait(false);
        try
        {
            var transport = new StdioClientTransport(new StdioClientTransportOptions { Command = command, Arguments = arguments.ToArray(), Name = "pencil" });
            await using var client = await McpClient.CreateAsync(transport, cancellationToken: lifetime.Token).ConfigureAwait(false);
            return await action(client, lifetime.Token).ConfigureAwait(false);
        }
        finally { pen.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        stopping.Cancel();
        try { await app.StopAsync().ConfigureAwait(false); }
        finally { await app.DisposeAsync().ConfigureAwait(false); stopping.Dispose(); pen.Dispose(); }
    }
}
