using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PenAccounts;

internal sealed record TempMailbox(string Address, string Token);
internal sealed record TempMailMessage(string Id, string Subject, string Sender, string Content, DateTimeOffset? ReceivedAt = null);

internal static class TempMailHttp
{
    internal static HttpClient CreateClient(TimeSpan timeout) => new(new TlsFallbackHandler(), true) { Timeout = timeout };

    internal static bool IsTlsFailure(HttpRequestException error) => error.HttpRequestError == HttpRequestError.SecureConnectionError;

    private sealed class TlsFallbackHandler : HttpMessageHandler
    {
        private readonly HttpMessageInvoker normal = new(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }, true);
        private readonly HttpMessageInvoker direct = new(new SocketsHttpHandler {
            UseProxy = false,
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            SslOptions = { CertificateRevocationCheckMode = X509RevocationMode.NoCheck }
        }, true);
        private int directMode;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Volatile.Read(ref directMode) == 1) return await direct.SendAsync(request, cancellationToken);
            using var retry = await CloneAsync(request, cancellationToken);
            try { return await normal.SendAsync(request, cancellationToken); }
            catch (HttpRequestException error) when (IsTlsFailure(error))
            {
                Volatile.Write(ref directMode, 1);
                try { return await direct.SendAsync(retry, cancellationToken); }
                catch (HttpRequestException directError) when (IsTlsFailure(directError))
                {
                    throw new HttpRequestException(HttpRequestError.SecureConnectionError,
                        "临时邮箱 API 的 HTTPS 握手失败，已尝试系统网络和直连模式。" + Detail(directError), directError, null);
                }
            }
        }

        private static async Task<HttpRequestMessage> CloneAsync(HttpRequestMessage source, CancellationToken cancellationToken)
        {
            var clone = new HttpRequestMessage(source.Method, source.RequestUri) { Version = source.Version, VersionPolicy = source.VersionPolicy };
            foreach (var header in source.Headers) clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
            if (source.Content != null)
            {
                clone.Content = new ByteArrayContent(await source.Content.ReadAsByteArrayAsync(cancellationToken));
                foreach (var header in source.Content.Headers) clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            return clone;
        }

        private static string Detail(Exception error)
        {
            Exception last = error;
            while (last.InnerException != null) last = last.InnerException;
            return string.IsNullOrWhiteSpace(last.Message) ? "" : " 详情：" + last.Message;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { normal.Dispose(); direct.Dispose(); }
            base.Dispose(disposing);
        }
    }
}

internal sealed class TempMailClient
{
    private static readonly Regex CodePattern = new(@"(?<!\d)\d{6}(?!\d)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex LabeledCodePattern = new(@"(?:code|验证码|verification)[^0-9]{0,32}(?<!\d)(\d{6})(?!\d)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex SpacedCodePattern = new(@"(?<!\d)(\d{3})[\s\u00a0-](\d{3})(?!\d)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex LinkPattern = new(@"https?://[^\s""'<>)]+", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private readonly HttpClient http;
    private readonly RegistrationConfig config;

    internal TempMailClient(HttpClient http, RegistrationConfig config)
    {
        this.http = http;
        this.config = RegistrationSettings.Normalize(config);
    }

    internal async Task<IReadOnlyList<string>> LoadDomainsAsync(CancellationToken cancellationToken)
    {
        foreach (var path in new[] { "/open_api/settings", "/api/settings" })
        {
            using var request = Create(HttpMethod.Get, path, null, false);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) continue;
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            var domains = ParseDomains(json);
            if (domains.Count > 0) return domains;
        }
        return Array.Empty<string>();
    }

    // 临时邮箱接口偶尔 TLS 抖动或超时：建邮箱失败会连带整批注册中止，这里给它两次重试。
    internal async Task<TempMailbox> CreateMailboxAsync(string domain, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return await CreateMailboxOnceAsync(domain, cancellationToken); }
            catch (Exception e) when (attempt < 3 && e is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }

    private async Task<TempMailbox> CreateMailboxOnceAsync(string domain, CancellationToken cancellationToken)
    {
        domain = domain.Trim().TrimStart('@');
        var payload = new { name = "pen" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant(), domain, enablePrefix = false };
        if (!string.IsNullOrWhiteSpace(config.AdminKey))
        {
            using var admin = Create(HttpMethod.Post, "/admin/new_address", payload, true);
            using var response = await http.SendAsync(admin, cancellationToken);
            if (response.IsSuccessStatusCode) return ParseMailbox(await response.Content.ReadAsStringAsync(cancellationToken));
        }
        using var request = Create(HttpMethod.Post, "/api/new_address", payload, false);
        using var fallback = await http.SendAsync(request, cancellationToken);
        var body = await fallback.Content.ReadAsStringAsync(cancellationToken);
        if (!fallback.IsSuccessStatusCode) throw new HttpRequestException($"临时邮箱创建失败（HTTP {(int)fallback.StatusCode}）。");
        return ParseMailbox(body);
    }

    internal async Task<IReadOnlyList<TempMailMessage>> GetMessagesAsync(TempMailbox mailbox, CancellationToken cancellationToken)
    {
        foreach (var path in new[] { "/api/parsed_mails?limit=20&offset=0", "/api/mails?limit=20&offset=0" })
        {
            using var request = Create(HttpMethod.Get, path, null, false, mailbox.Token);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) continue;
            var messages = ParseMessages(await response.Content.ReadAsStringAsync(cancellationToken));
            if (path.Contains("parsed_mails", StringComparison.Ordinal)) return messages;
            var enriched = new List<TempMailMessage>(messages.Count);
            foreach (var message in messages)
            {
                if (message.Content.Length == 0 && message.Id.Length > 0)
                {
                    using var detail = Create(HttpMethod.Get, "/api/mail/" + Uri.EscapeDataString(message.Id), null, false, mailbox.Token);
                    using var detailResponse = await http.SendAsync(detail, cancellationToken);
                    if (detailResponse.IsSuccessStatusCode)
                    {
                        var parsed = ParseMessages(await detailResponse.Content.ReadAsStringAsync(cancellationToken)).FirstOrDefault();
                        if (parsed != null) { enriched.Add(parsed); continue; }
                    }
                }
                enriched.Add(message);
            }
            return enriched;
        }
        return Array.Empty<TempMailMessage>();
    }

    internal async Task<string> WaitForCodeAsync(TempMailbox mailbox, TimeSpan timeout, Action<string>? progress,
        CancellationToken cancellationToken, ISet<string>? ignoredMessages = null)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var messages = await ReceivedAsync(mailbox, progress, cancellationToken);
            foreach (var message in NewestFirst(messages))
            {
                if (ignoredMessages?.Contains(MessageKey(message)) == true) continue;
                string haystack = Haystack(message);
                if (!LooksLikeLoginMail(haystack)) continue;
                string? code = ExtractVerificationCode(haystack);
                if (code == null) continue;
                ignoredMessages?.Add(MessageKey(message));
                return code;
            }
            progress?.Invoke("等待本次请求的新验证码邮件…");
            await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
        }
        throw new TimeoutException("等待邮箱验证码超时。");
    }

    // 登录邮件可能同时带登录链接和验证码，先取整封邮件再决定用链接还是验证码。
    internal async Task<TempMailMessage> WaitForLoginMessageAsync(TempMailbox mailbox, TimeSpan timeout, Action<string>? progress,
        CancellationToken cancellationToken, ISet<string>? ignoredMessages = null)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var messages = await ReceivedAsync(mailbox, progress, cancellationToken);
            foreach (var message in NewestFirst(messages))
            {
                if (ignoredMessages?.Contains(MessageKey(message)) == true) continue;
                if (!LooksLikeLoginMail(Haystack(message))) continue;
                ignoredMessages?.Add(MessageKey(message));
                return message;
            }
            progress?.Invoke("等待 pen.dev 登录邮件…");
            await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
        }
        throw new TimeoutException("等待 pen.dev 登录邮件超时。");
    }

    /// <summary>临时邮箱接口偶尔超时或断开：这类瞬时错误不能中断整批注册，按轮询继续等。</summary>
    private async Task<IReadOnlyList<TempMailMessage>> ReceivedAsync(TempMailbox mailbox, Action<string>? progress,
        CancellationToken cancellationToken)
    {
        try { return await GetMessagesAsync(mailbox, cancellationToken); }
        catch (HttpRequestException e)
        {
            progress?.Invoke("临时邮箱接口暂时不可用（" + e.Message + "），稍后重试…");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            progress?.Invoke("临时邮箱接口响应超时，稍后重试…");
        }
        await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
        return Array.Empty<TempMailMessage>();
    }

    private static IEnumerable<TempMailMessage> NewestFirst(IReadOnlyList<TempMailMessage> messages) => messages
        .Select((value, index) => (value, index))
        .OrderByDescending(item => item.value.ReceivedAt ?? DateTimeOffset.MinValue)
        .ThenBy(item => item.index).Select(item => item.value);

    private static string Haystack(TempMailMessage message) => message.Subject + "\n" + message.Sender + "\n" + message.Content;

    private static bool LooksLikeLoginMail(string haystack) =>
        haystack.Contains("pen.dev", StringComparison.OrdinalIgnoreCase) ||
        haystack.Contains("pencil", StringComparison.OrdinalIgnoreCase) ||
        haystack.Contains("verification", StringComparison.OrdinalIgnoreCase) ||
        haystack.Contains("验证码", StringComparison.OrdinalIgnoreCase) ||
        haystack.Contains("登录链接", StringComparison.OrdinalIgnoreCase);

    // 登录邮件里的链接：pen.dev 域下 /login、/signup 或 /api/auth 路径且带 magic/token 参数的地址，页脚与退订链接会被排除。
    internal static string? ExtractLoginLink(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (Match match in LinkPattern.Matches(WebUtility.HtmlDecode(text)))
        {
            string link = match.Value.TrimEnd('.', ',', ';', ')', ']', '>', '"', '\'', '。', '，');
            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) continue;
            if (!uri.Host.Equals("pen.dev", StringComparison.OrdinalIgnoreCase) &&
                !uri.Host.EndsWith(".pen.dev", StringComparison.OrdinalIgnoreCase)) continue;
            string path = uri.AbsolutePath.TrimEnd('/').ToLowerInvariant();
            if (!(path.StartsWith("/login", StringComparison.Ordinal) || path.StartsWith("/signup", StringComparison.Ordinal) ||
                  path.Contains("/auth", StringComparison.Ordinal))) continue;
            string query = uri.Query.TrimStart('?');
            if (query.Contains("magic=", StringComparison.OrdinalIgnoreCase) || query.Contains("token=", StringComparison.OrdinalIgnoreCase) ||
                query.Contains("code=", StringComparison.OrdinalIgnoreCase))
                return link;
        }
        return null;
    }

    internal static string? ExtractVerificationCode(TempMailMessage message) => ExtractVerificationCode(Haystack(message));

    // 登录邮件同时带登录链接和六位验证码，链接里的长串数字不能当成验证码。
    internal static string? ExtractVerificationCode(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string plain = WebUtility.HtmlDecode(text);
        var labeled = LabeledCodePattern.Match(plain);
        if (labeled.Success) return labeled.Groups[1].Value;
        string body = LinkPattern.Replace(plain, " ");
        var direct = CodePattern.Match(body);
        if (direct.Success) return direct.Value;
        var spaced = SpacedCodePattern.Match(body);
        return spaced.Success ? spaced.Groups[1].Value + spaced.Groups[2].Value : null;
    }

    internal static string MessageKey(TempMailMessage message)
    {
        if (!string.IsNullOrWhiteSpace(message.Id)) return "id:" + message.Id.Trim();
        byte[] content = Encoding.UTF8.GetBytes(message.Subject + "\n" + message.Sender + "\n" + message.Content);
        return "sha256:" + Convert.ToHexString(SHA256.HashData(content));
    }

    internal static IReadOnlyList<string> ParseDomains(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = Unwrap(doc.RootElement);
        if (root.ValueKind != JsonValueKind.Object) return Array.Empty<string>();
        var found = new List<string>();
        foreach (var key in new[] { "defaultDomains", "default_domains", "domains", "randomSubdomainDomains", "random_subdomain_domains" })
        {
            if (!root.TryGetProperty(key, out var value)) continue;
            if (value.ValueKind == JsonValueKind.String) AddDomains(value.GetString()!.Split(','), found);
            else if (value.ValueKind == JsonValueKind.Array)
                foreach (var item in value.EnumerateArray())
                    AddDomains([item.ValueKind == JsonValueKind.String ? item.GetString() : FirstString(item, "domain", "name", "value")], found);
        }
        return found;
    }

    internal static TempMailbox ParseMailbox(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = Unwrap(doc.RootElement);
        string? address = FirstString(root, "address", "email", "mail", "name");
        string? token = FirstString(root, "jwt", "token", "credential", "address_jwt");
        if (string.IsNullOrWhiteSpace(address) || !address.Contains('@') || string.IsNullOrWhiteSpace(token))
            throw new InvalidDataException("临时邮箱接口没有返回完整的邮箱和访问令牌。");
        return new(address.Trim(), token.Trim());
    }

    internal static IReadOnlyList<TempMailMessage> ParseMessages(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = Unwrap(doc.RootElement);
        JsonElement list = root;
        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in new[] { "results", "mails", "messages", "items" })
                if (root.TryGetProperty(key, out var candidate) && candidate.ValueKind == JsonValueKind.Array) { list = candidate; break; }
            if (list.ValueKind == JsonValueKind.Object) return [ParseMessage(list)];
        }
        if (list.ValueKind != JsonValueKind.Array) return Array.Empty<TempMailMessage>();
        var messages = new List<TempMailMessage>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            messages.Add(ParseMessage(item));
        }
        return messages;
    }

    private static TempMailMessage ParseMessage(JsonElement item)
    {
        string id = FirstString(item, "id", "mail_id", "message_id") ?? "";
        string subject = FirstString(item, "subject") ?? "";
        string sender = FirstString(item, "from", "from_address", "sender") ?? "";
        string content = string.Join("\n", new[] { "text", "html", "raw", "content", "message", "html_content" }
            .Select(key => FirstString(item, key)).Where(value => !string.IsNullOrWhiteSpace(value)));
        DateTimeOffset? receivedAt = FirstDate(item, "createdAt", "created_at", "receivedAt", "received_at", "date", "timestamp");
        return new(id, subject, sender, content, receivedAt);
    }

    private HttpRequestMessage Create(HttpMethod method, string path, object? payload, bool admin, string? bearer = null)
    {
        var request = new HttpRequestMessage(method, config.ApiBase + path);
        if (payload != null) request.Content = JsonContent.Create(payload);
        if (admin && config.AdminKey != null) request.Headers.TryAddWithoutValidation("x-admin-auth", config.AdminKey);
        if (config.SitePassword != null) request.Headers.TryAddWithoutValidation("x-custom-auth", config.SitePassword);
        if (bearer != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return request;
    }

    private static JsonElement Unwrap(JsonElement root) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data) ? data : root;
    private static string? FirstString(JsonElement value, params string[] keys)
    {
        if (value.ValueKind != JsonValueKind.Object) return null;
        foreach (var key in keys)
            if (value.TryGetProperty(key, out var item) && item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString())) return item.GetString();
        return null;
    }
    private static DateTimeOffset? FirstDate(JsonElement value, params string[] keys)
    {
        if (value.ValueKind != JsonValueKind.Object) return null;
        foreach (var key in keys)
        {
            if (!value.TryGetProperty(key, out var item)) continue;
            if (item.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(item.GetString(), out var parsed)) return parsed;
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out long epoch))
            {
                try { return epoch > 10_000_000_000 ? DateTimeOffset.FromUnixTimeMilliseconds(epoch) : DateTimeOffset.FromUnixTimeSeconds(epoch); }
                catch (ArgumentOutOfRangeException) { }
            }
        }
        return null;
    }
    private static void AddDomains(IEnumerable<string?> values, List<string> found)
    {
        foreach (var value in values)
        {
            string domain = (value ?? "").Trim().TrimStart('@').Trim('.');
            if (domain.Length > 0 && !found.Contains(domain, StringComparer.OrdinalIgnoreCase)) found.Add(domain);
        }
    }
}
