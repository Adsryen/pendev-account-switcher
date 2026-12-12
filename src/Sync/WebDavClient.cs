using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace PenAccounts;

/// <summary>
/// WebDAV 原语实现：只负责地址拼接、鉴权、超时和状态码判定，不参与合并策略与格式解析。
/// 失败统一翻译成 <see cref="SyncException"/>，消息直接可显示给用户。
/// </summary>
internal sealed class WebDavClient : ISyncTransport
{
    // 只要 resourcetype 的最小合法 PROPFIND 正文，服务器对正文要求不一，多余的属性反而容易被拒。
    private const string ProbeBody =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:resourcetype/></d:prop></d:propfind>";

    private const string AuthFailureMessage = "服务器拒绝了这组账号密码（HTTP 401/403）。";

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    // WebDAV 的扩展方法不是 BCL 常量，复用同一实例，避免每个请求都新建。
    private static readonly HttpMethod PropFindMethod = new("PROPFIND");
    private static readonly HttpMethod MkColMethod = new("MKCOL");

    private readonly HttpClient http;
    // base64(user:pass)。为 null 表示没有用户名，按匿名访问处理。
    private readonly string? credentialToken;

    private bool disposed;

    internal WebDavClient(SyncConfig config, TimeSpan? timeout = null)
    {
        // 先过一遍 Normalize：地址非法、目录越界在这里就挡掉，后面所有拼接都能假定格式正确。
        SyncConfig normalized = config is null ? SyncConfig.Default : SyncSettings.Normalize(config);
        if (normalized.ServerUrl is null)
            throw new SyncException("请先填写可用的 WebDAV 服务器地址。");

        // 显式传空 RemoteDirectory 的调用方（同步引擎建远端目录时）要的是服务器根，
        // 但 Normalize 会把空目录回落成默认目录；这里以调用方原话为准，空即根，否则会拼出「目录/目录」。
        string directory = config is not null && string.IsNullOrWhiteSpace(config.RemoteDirectory)
            ? string.Empty
            : normalized.RemoteDirectory;
        Root = BuildRoot(normalized with { RemoteDirectory = directory });
        var (client, authorization) = CreateClient(normalized, timeout);
        http = client;
        credentialToken = authorization;
    }

    /// <summary>服务器地址 + 远端目录，末尾恒为 '/'，作为所有相对路径的解析基准。</summary>
    internal Uri Root { get; }

    public async Task ProbeAsync(CancellationToken token)
    {
        int status = await PropFindStatusAsync(Root, token).ConfigureAwait(false);
        // 目录的 PROPFIND 绝大多数返回 207 多状态，只有极少数返回 200，两个都算通。
        if (status is 200 or 207) return;
        if (status is 401 or 403) throw new SyncException(AuthFailureMessage);
        if (status == 404) throw new SyncException("远端路径不存在（HTTP 404）：" + Root.AbsoluteUri);
        if (status == 405) throw new SyncException("服务器不支持 WebDAV 的 PROPFIND（HTTP 405）：" + Root.AbsoluteUri);
        throw Unexpected(status, Root);
    }

    public async Task<bool> ExistsAsync(string remotePath, CancellationToken token)
    {
        Uri uri = BuildUri(remotePath);
        int status = await StatusAsync(HttpMethod.Head, uri, token).ConfigureAwait(false);
        if (status is 200 or 204) return true;
        if (status is 404 or 410) return false;
        if (status is 401 or 403) throw new SyncException(AuthFailureMessage);
        // 少数服务器禁用 HEAD（405/501），退回只查属性的 PROPFIND，语义等价。
        if (status is 405 or 501) return await ExistsByPropFindAsync(uri, token).ConfigureAwait(false);
        throw Unexpected(status, uri);
    }

    public async Task EnsureDirectoryAsync(string remotePath, CancellationToken token)
    {
        var segments = SplitRemotePath(remotePath);
        if (segments.Count == 0) return;
        var accumulated = new StringBuilder();
        foreach (string segment in segments)
        {
            if (accumulated.Length > 0) accumulated.Append('/');
            accumulated.Append(segment);
            Uri uri = BuildUri(accumulated.ToString());
            int status = await StatusAsync(MkColMethod, uri, token).ConfigureAwait(false);
            // 405 表示这一级已经存在，多级目录并发创建时必然遇到，按成功处理。
            if (status is 200 or 201 or 204 or 301 or 302 or 405) continue;
            if (status is 401 or 403) throw new SyncException(AuthFailureMessage);
            if (status == 409) throw new SyncException("远端上级目录不存在（HTTP 409）：" + uri.AbsoluteUri);
            throw Unexpected(status, uri);
        }
    }

    public async Task<byte[]?> DownloadAsync(string remotePath, CancellationToken token)
    {
        Uri uri = BuildUri(remotePath);
        using var request = CreateRequest(HttpMethod.Get, uri);
        // ResponseHeadersRead：文件可能有几 MB，别把整包先缓冲进内存再返回。
        using var response = await SendAsync(request, token).ConfigureAwait(false);
        int status = (int)response.StatusCode;
        if (status == 404) return null;
        if (status is 401 or 403) throw new SyncException(AuthFailureMessage);
        if (status != 200) throw Unexpected(status, uri);
        try
        {
            return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or HttpRequestException)
        {
            // 响应头到了但正文断流，属于网络问题，翻译成同一种可显示错误。
            throw new SyncException("无法连接 WebDAV 服务器：" + e.Message, e);
        }
    }

    public async Task UploadAsync(string remotePath, byte[] content, CancellationToken token)
    {
        Uri uri = BuildUri(remotePath);
        using var request = CreateRequest(HttpMethod.Put, uri);
        request.Content = new ByteArrayContent(content);
        using var response = await SendAsync(request, token).ConfigureAwait(false);
        int status = (int)response.StatusCode;
        if (status is 200 or 201 or 204) return;
        if (status is 401 or 403) throw new SyncException(AuthFailureMessage);
        // 这几种是服务器明确说明拒绝原因，单独给可读消息，其余交给通用分支。
        if (status == 409) throw new SyncException("远端目录不存在（HTTP 409）：" + uri.AbsoluteUri);
        if (status == 423) throw new SyncException("远端文件被锁定（HTTP 423）：" + uri.AbsoluteUri);
        if (status == 507) throw new SyncException("远端空间不足（HTTP 507）。");
        throw Unexpected(status, uri);
    }

    public async Task DeleteAsync(string remotePath, CancellationToken token)
    {
        Uri uri = BuildUri(remotePath);
        int status = await StatusAsync(HttpMethod.Delete, uri, token).ConfigureAwait(false);
        // 404 也算成功：调用方要的是「删完之后不存在」，重复删除不该报错。
        if (status is 200 or 202 or 204 or 404) return;
        if (status is 401 or 403) throw new SyncException(AuthFailureMessage);
        throw Unexpected(status, uri);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        http.Dispose();
    }

    private static (HttpClient Client, string? Token) CreateClient(SyncConfig config, TimeSpan? timeout)
    {
        // 用 HttpClientHandler 而不是 SocketsHttpHandler：Credentials / PreAuthenticate 在它上面
        // 从 .NET Framework 起就存在，行为最没有悬念；底层同样走 SocketsHttpHandler。
        var handler = new HttpClientHandler();
        string? credentialToken = null;
        if (!string.IsNullOrEmpty(config.UserName))
        {
            string password = config.Password ?? string.Empty;
            handler.Credentials = new NetworkCredential(config.UserName, password);
            // 有的服务器不接受首次请求就带 Authorization，先靠预鉴权应答挑战。
            handler.PreAuthenticate = true;
            credentialToken = Convert.ToBase64String(Encoding.UTF8.GetBytes(config.UserName + ":" + password));
        }
        return (new HttpClient(handler, disposeHandler: true) { Timeout = timeout ?? DefaultTimeout }, credentialToken);
    }

    private static Uri BuildRoot(SyncConfig config)
    {
        var builder = new StringBuilder(config.ServerUrl!.TrimEnd('/'));
        builder.Append('/');
        foreach (string segment in SplitRemotePath(config.RemoteDirectory))
        {
            builder.Append(Uri.EscapeDataString(segment));
            builder.Append('/');
        }
        return new Uri(builder.ToString(), UriKind.Absolute);
    }

    private Uri BuildUri(string? remotePath)
    {
        var segments = SplitRemotePath(remotePath);
        if (segments.Count == 0) return Root;
        var builder = new StringBuilder();
        foreach (string segment in segments)
        {
            if (builder.Length > 0) builder.Append('/');
            builder.Append(Uri.EscapeDataString(segment));
        }
        // Root 恒以 '/' 结尾，相对地址不会被当成替换最后一段。
        return new Uri(Root, builder.ToString());
    }

    private static List<string> SplitRemotePath(string? remotePath)
    {
        var segments = new List<string>();
        if (string.IsNullOrWhiteSpace(remotePath)) return segments;
        foreach (string raw in remotePath.Split('/'))
        {
            string segment = raw.Trim();
            if (segment.Length == 0) continue;
            // 相对段会让请求跑到远端目录之外，直接拒绝而不是悄悄改写。
            if (segment is "." or "..") throw new SyncException("远端路径不合法：" + remotePath);
            segments.Add(segment);
        }
        return segments;
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, Uri uri)
    {
        var request = new HttpRequestMessage(method, uri);
        // 用强类型属性赋值：同名头是替换而不是追加重写，不会出现两个 Authorization 让服务器判成 401。
        if (credentialToken != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentialToken);
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        try
        {
            return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new SyncException("无法连接 WebDAV 服务器：" + e.Message, e);
        }
        catch (OperationCanceledException e) when (!token.IsCancellationRequested)
        {
            // 用户没取消却拿到取消异常，只可能是 HttpClient.Timeout 到点；主动取消则原样抛给调用方。
            throw new SyncException("无法连接 WebDAV 服务器：" + e.Message, e);
        }
    }

    private async Task<int> StatusAsync(HttpMethod method, Uri uri, CancellationToken token)
    {
        using var request = CreateRequest(method, uri);
        using var response = await SendAsync(request, token).ConfigureAwait(false);
        return (int)response.StatusCode;
    }

    private async Task<int> PropFindStatusAsync(Uri uri, CancellationToken token)
    {
        using var request = CreateRequest(PropFindMethod, uri);
        request.Headers.TryAddWithoutValidation("Depth", "0");
        request.Content = new StringContent(ProbeBody, Encoding.UTF8, "application/xml");
        using var response = await SendAsync(request, token).ConfigureAwait(false);
        return (int)response.StatusCode;
    }

    private async Task<bool> ExistsByPropFindAsync(Uri uri, CancellationToken token)
    {
        int status = await PropFindStatusAsync(uri, token).ConfigureAwait(false);
        if (status is 200 or 207) return true;
        if (status == 404) return false;
        if (status is 401 or 403) throw new SyncException(AuthFailureMessage);
        throw Unexpected(status, uri);
    }

    private static SyncException Unexpected(int status, Uri uri) =>
        new("WebDAV 服务器返回了意外状态码 " + status + "：" + uri.AbsoluteUri);
}
