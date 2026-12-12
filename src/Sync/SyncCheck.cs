using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace PenAccounts;

/// <summary>
/// WebDAV 同步自检：在本机起一个最小的 WebDAV 服务端，跑两台"机器"的账号库往返同步。
/// 运行：PenAccountSwitcher.exe --sync-check &lt;报告路径&gt;
/// </summary>
internal static class SyncCheck
{
    private static void Check(bool value, string description)
    {
        if (!value) throw new InvalidDataException(description);
    }

    internal static int Run(string report)
    {
        if (File.Exists(report)) return 2;
        var logs = new List<string>();
        var temp = Directory.CreateTempSubdirectory("pendev-sync-");
        try
        {
            string remoteRoot = temp.CreateSubdirectory("remote").FullName;
            using var server = new LocalDavServer(remoteRoot);
            string credentials = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("pen:secret"));
            server.RequiredAuthorization = credentials;

            var config = SyncConfig.Default with
            {
                Enabled = true,
                ServerUrl = server.Url,
                UserName = "pen",
                Password = "secret",
                RemoteDirectory = "sync",
                Passphrase = null
            };
            string remoteFile = Path.Combine(remoteRoot, "sync", SyncFormat.RemoteFileName);

            // 机器 A：建一个带会话的快照槽位，首轮全量上传。
            var storeA = new ProfileStore(temp.CreateSubdirectory("machine-a").FullName, () => false);
            var created = storeA.ImportSession("a@example.invalid", "fixture-session-token-a");
            storeA.NameSlot("甲", created.Id);
            var engineA = new SyncEngine(storeA, line => logs.Add("A·" + line));

            var upload = engineA.SyncAsync(config, CancellationToken.None).GetAwaiter().GetResult();
            logs.Add($"上传结果：{upload.Summary}");
            Check(File.Exists(remoteFile), "首轮同步没有在远端生成容器文件");
            Check(upload.Uploaded > 0, "首轮同步上传计数为 0");

            // 机器 B：空账号库，应该把 A 的槽位连同会话文件拉下来。
            var storeB = new ProfileStore(temp.CreateSubdirectory("machine-b").FullName, () => false);
            var engineB = new SyncEngine(storeB, line => logs.Add("B·" + line));
            var download = engineB.SyncAsync(config, CancellationToken.None).GetAwaiter().GetResult();
            logs.Add($"下载结果：{download.Summary}");
            var pulled = storeB.Read().Slots.SingleOrDefault(s => s.Name == "甲");
            Check(pulled != null, "远端槽位没有同步到新机器");
            Check(pulled!.Snapshot != null, "同步过来的槽位没有会话快照");
            string pulledDir = Path.Combine(storeB.VaultPath, "saved-" + pulled.Snapshot!.Value.ToString("N"));
            Check(Directory.Exists(pulledDir) && File.Exists(Path.Combine(pulledDir, "session-desktop.json")),
                "同步过来的快照目录缺少会话文件");

            // 重命名只动索引，也要能同步出去：B 改名 → 上传 → A 拉取。
            storeB.NameSlot("乙", pulled.Id);
            var renamed = engineB.SyncAsync(config, CancellationToken.None).GetAwaiter().GetResult();
            engineA.SyncAsync(config, CancellationToken.None).GetAwaiter().GetResult();
            Check(storeA.Read().Slots.Any(s => s.Name == "乙"), "重命名没有传播回另一台机器");
            Check(renamed.Conflicts == 0, "只改别名不该被算成冲突：" + renamed.Summary);

            // 冲突：两边各自改了同一个槽位的会话内容，KeepBoth 下应保留两份。
            var slotA = storeA.Read().Slots.Single(s => s.Name == "乙");
            var slotB = storeB.Read().Slots.Single(s => s.Name == "乙");
            string dirA = Path.Combine(storeA.VaultPath, "saved-" + slotA.Snapshot!.Value.ToString("N"));
            string dirB = Path.Combine(storeB.VaultPath, "saved-" + slotB.Snapshot!.Value.ToString("N"));
            File.WriteAllText(Path.Combine(dirA, "session-desktop.json"), "{\"email\":\"a@example.invalid\",\"token\":\"diverged-on-a\"}");
            Thread.Sleep(1100); // 让两边的文件时间戳能分出先后（部分文件系统只有秒级精度）。
            File.WriteAllText(Path.Combine(dirB, "session-desktop.json"), "{\"email\":\"a@example.invalid\",\"token\":\"diverged-on-b\"}");
            storeA.NameSlot("乙A", slotA.Id);
            storeB.NameSlot("乙B", slotB.Id);
            engineA.SyncAsync(config, CancellationToken.None).GetAwaiter().GetResult();
            var conflict = engineB.SyncAsync(config, CancellationToken.None).GetAwaiter().GetResult();
            logs.Add($"冲突结果：{conflict.Summary}");
            var names = storeB.Read().Slots.Select(s => s.Name).ToArray();
            // 冲突不判断谁"对"，但必须两边内容都在、名字不重复：丢内容才是真故障。
            Check(names.Any(n => n.Contains("乙A")), "冲突合并后另一台机器的改名与内容丢了：" + string.Join(" / ", names));
            Check(names.Any(n => n.Contains("乙B")), "冲突合并后本机的改名与内容丢了：" + string.Join(" / ", names));
            Check(names.Any(n => n.Contains("冲突副本")), "两边都改过时没有保留冲突副本：" + string.Join(" / ", names));
            Check(names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Length, "冲突合并产生了重名槽位：" + string.Join(" / ", names));

            // 带口令：远端内容必须是 aes-gcm 信封，且错误口令会被拒绝。
            var secured = config with { Passphrase = "correct-horse-battery-staple" };
            engineA.SyncAsync(secured, CancellationToken.None).GetAwaiter().GetResult();
            using (var envelope = JsonDocument.Parse(File.ReadAllBytes(remoteFile)))
            {
                var root = envelope.RootElement;
                Check(root.GetProperty("cipher").GetString() == SyncFormat.CipherAesGcm, "启用口令后远端没有加密");
                Check(root.GetProperty("kdf").GetString() == "pbkdf2-sha256", "口令派生算法不符合约定");
                Check(root.GetProperty("iterations").GetInt32() >= 100_000, "口令派生迭代次数过低");
                Check(root.TryGetProperty("salt", out _) && root.TryGetProperty("nonce", out _), "信封缺少 salt/nonce");
            }
            bool refused = false;
            try { engineB.SyncAsync(secured with { Passphrase = "wrong-passphrase" }, CancellationToken.None).GetAwaiter().GetResult(); }
            catch (SyncException e) { refused = e.Message.Contains("口令"); }
            Check(refused, "错误同步口令没有被明确拒绝");

            // 正确的口令又能正常合并。
            engineB.SyncAsync(secured, CancellationToken.None).GetAwaiter().GetResult();
            Check(storeB.Read().Slots.Count > 0, "恢复正确口令后同步失败");

            Check(server.Requests >= 8, "自检期间的 WebDAV 请求数偏少，链路没有真正跑起来：" + server.Requests);
            Check(server.LastAuthorization == credentials, "请求没有携带基本身份验证头");

            logs.Add("RESULT PASS WebDAV 同步（上传 / 下载 / 重命名 / 冲突 / 口令加密）");
            logs.Add($"远端请求数 {server.Requests}，远端文件 {new FileInfo(remoteFile).Length} 字节");
            File.WriteAllLines(report, logs);
            return 0;
        }
        catch (Exception e)
        {
            logs.Add("FAIL " + e.GetType().Name + ": " + e.Message);
            try { File.WriteAllLines(report, logs); } catch (IOException) { }
            return 1;
        }
        finally
        {
            try { Directory.Delete(temp.FullName, true); } catch (IOException) { }
        }
    }
}

/// <summary>
/// 自检用的最小 WebDAV 服务端：把 URL 路径映射到本地目录，只实现同步用到的几个方法。
/// 用 TcpListener 而不是 HttpListener，避免 Windows 上注册 URL 前缀需要管理员权限。
/// </summary>
internal sealed class LocalDavServer : IDisposable
{
    private static readonly byte[] HeaderEnd = Encoding.ASCII.GetBytes("\r\n\r\n");
    private readonly TcpListener listener;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Task loop;
    private int requests;
    private string lastAuthorization = "";
    private bool disposed;

    internal string Root { get; }
    internal int Port { get; }
    internal int Requests => Volatile.Read(ref requests);
    internal string LastAuthorization => Volatile.Read(ref lastAuthorization);
    internal string RequiredAuthorization { get; set; } = "";
    internal string Url => $"http://127.0.0.1:{Port}/";

    internal LocalDavServer(string root)
    {
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        loop = AcceptAsync();
    }

    private async Task AcceptAsync()
    {
        while (!lifetime.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(lifetime.Token); }
            catch (Exception) { return; }
            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var stream = client.GetStream();
                var (method, target, headers, body) = await ReadAsync(stream);
                if (method == null) return;
                Interlocked.Increment(ref requests);
                if (headers.TryGetValue("Authorization", out var auth)) Volatile.Write(ref lastAuthorization, auth);
                int status = Dispatch(method, target, headers, body, out byte[] payload, out string contentType);
                await WriteAsync(stream, status, payload, contentType);
            }
            catch (Exception)
            {
                // 自检里单个连接出错不该影响后续步骤，下一轮请求会重新建立连接。
            }
        }
    }

    private static async Task<(string? Method, string Target, Dictionary<string, string> Headers, byte[] Body)> ReadAsync(NetworkStream stream)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int headerEnd = -1;
        while (headerEnd < 0)
        {
            int read = await stream.ReadAsync(chunk);
            if (read <= 0) break;
            buffer.Write(chunk, 0, read);
            if (buffer.Length > 64 * 1024) throw new InvalidDataException("请求头超出预期长度。");
            headerEnd = buffer.GetBuffer().AsSpan(0, (int)buffer.Length).IndexOf(HeaderEnd);
        }
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (headerEnd < 0) return (null, "", headers, Array.Empty<byte>());
        string head = Encoding.ASCII.GetString(buffer.GetBuffer(), 0, headerEnd);
        string[] lines = head.Split("\r\n");
        string[] first = lines[0].Split(' ');
        if (first.Length < 2) return (null, "", headers, Array.Empty<byte>());
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
        }
        int length = headers.TryGetValue("Content-Length", out var value) && int.TryParse(value, out var parsed) ? parsed : 0;
        var body = new byte[length];
        int start = headerEnd + 4;
        int available = (int)buffer.Length - start;
        int copied = Math.Min(Math.Max(0, available), length);
        if (copied > 0) Array.Copy(buffer.GetBuffer(), start, body, 0, copied);
        while (copied < length)
        {
            int read = await stream.ReadAsync(body.AsMemory(copied));
            if (read <= 0) break;
            copied += read;
        }
        return (first[0].ToUpperInvariant(), first[1], headers, body);
    }

    private static async Task WriteAsync(NetworkStream stream, int status, byte[] payload, string contentType)
    {
        var head = new StringBuilder();
        head.Append("HTTP/1.1 ").Append(status).Append(' ').Append(Reason(status)).Append("\r\n");
        head.Append("DAV: 1,2\r\n");
        head.Append("MS-Author-Via: DAV\r\n");
        if (contentType.Length > 0) head.Append("Content-Type: ").Append(contentType).Append("\r\n");
        head.Append("Content-Length: ").Append(payload.Length).Append("\r\n");
        head.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()));
        if (payload.Length > 0) await stream.WriteAsync(payload);
        await stream.FlushAsync();
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK",
        201 => "Created",
        204 => "No Content",
        207 => "Multi-Status",
        400 => "Bad Request",
        401 => "Unauthorized",
        404 => "Not Found",
        405 => "Method Not Allowed",
        409 => "Conflict",
        411 => "Length Required",
        _ => "Internal Server Error"
    };

    private int Dispatch(string method, string target, Dictionary<string, string> headers, byte[] body, out byte[] payload, out string contentType)
    {
        payload = Array.Empty<byte>();
        contentType = "";
        if (RequiredAuthorization.Length > 0 && !string.Equals(LastAuthorization, RequiredAuthorization, StringComparison.Ordinal))
            return 401;
        if (method == "OPTIONS") return 200;
        if (headers.TryGetValue("Transfer-Encoding", out var encoding) && encoding.Contains("chunked", StringComparison.OrdinalIgnoreCase))
            return 411;
        string? path = MapPath(target);
        if (path == null) return 400;
        bool isDirectory = Directory.Exists(path);
        bool isFile = File.Exists(path);
        switch (method)
        {
            case "PROPFIND":
                if (!isDirectory && !isFile)
                {
                    // 远端目录还没建出来是正常状态，传输层要能识别"不存在"而不是"服务器坏了"。
                    return 404;
                }
                payload = Encoding.UTF8.GetBytes(
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:multistatus xmlns:d=\"DAV:\"><d:response><d:href>/</d:href>" +
                    "<d:propstat><d:prop><d:resourcetype>" + (isDirectory ? "<d:collection/>" : "") + "</d:resourcetype></d:prop>" +
                    "<d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response></d:multistatus>");
                contentType = "application/xml; charset=utf-8";
                return 207;
            case "MKCOL":
                if (isDirectory) return 405;
                if (isFile) return 405;
                if (Directory.GetParent(path) is { Exists: false }) return 409;
                Directory.CreateDirectory(path);
                return 201;
            case "PUT":
                if (isDirectory) return 405;
                if (Directory.GetParent(path) is { Exists: false }) return 409;
                File.WriteAllBytes(path, body);
                return 201;
            case "GET":
                if (!isFile) return 404;
                payload = File.ReadAllBytes(path);
                contentType = "application/octet-stream";
                return 200;
            case "HEAD":
                return isFile ? 200 : 404;
            case "DELETE":
                if (isDirectory) { Directory.Delete(path, true); return 204; }
                if (isFile) { File.Delete(path); return 204; }
                return 404;
            default:
                return 405;
        }
    }

    private string? MapPath(string target)
    {
        int query = target.IndexOf('?');
        if (query >= 0) target = target[..query];
        var segments = target.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var parts = new List<string>(segments.Length);
        foreach (var segment in segments)
        {
            string decoded = Uri.UnescapeDataString(segment);
            if (decoded is "." or ".." || decoded.Contains('\\') || decoded.Contains('/')) return null;
            parts.Add(decoded);
        }
        string full = Path.GetFullPath(Path.Combine(Root, string.Join(Path.DirectorySeparatorChar, parts)));
        if (!full.Equals(Root, StringComparison.OrdinalIgnoreCase) && !full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return null;
        return full;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        try { listener.Stop(); } catch (SocketException) { }
        try { loop.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        lifetime.Dispose();
    }
}
