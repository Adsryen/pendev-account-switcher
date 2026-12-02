using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace PenAccounts;

internal sealed class ChromeCdpClient : IAsyncDisposable
{
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly ClientWebSocket socket = new();
    private Process? process;
    private string? profile;
    private int nextId;

    internal static string? FindChrome()
    {
        string? local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var path in new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(local, "Google", "Chrome", "Application", "chrome.exe") })
            if (File.Exists(path)) return path;
        return null;
    }

    internal async Task StartAsync(Uri page, CancellationToken cancellationToken)
    {
        string chrome = FindChrome() ?? throw new FileNotFoundException("未找到 Google Chrome，请先安装 Chrome。");
        profile = Path.Combine(Path.GetTempPath(), "PenAccountSwitcher", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);
        var start = new ProcessStartInfo(chrome) { UseShellExecute = false };
        start.ArgumentList.Add("--remote-debugging-port=0");
        start.ArgumentList.Add("--user-data-dir=" + profile);
        start.ArgumentList.Add("--no-first-run");
        start.ArgumentList.Add("--no-default-browser-check");
        start.ArgumentList.Add(page.AbsoluteUri);
        process = Process.Start(start) ?? throw new IOException("Chrome 启动失败。");
        int port = await ReadPortAsync(cancellationToken);
        Uri endpoint = await FindPageSocketAsync(port, cancellationToken);
        await socket.ConnectAsync(endpoint, cancellationToken);
        await CommandAsync("Runtime.enable", null, cancellationToken);
    }

    internal async Task WaitForEmailAsync(CancellationToken cancellationToken) =>
        await WaitForAsync("document.querySelector('#otp-email, input[type=email]')", TimeSpan.FromSeconds(45), "邮箱输入框", cancellationToken);

    internal async Task SubmitEmailAsync(string email, CancellationToken cancellationToken) =>
        await EvaluateAsync(EmailScript(email), cancellationToken);

    internal async Task WaitForCodeAsync(CancellationToken cancellationToken) =>
        await WaitForAsync("document.querySelector('#otp-code, input[autocomplete=\"one-time-code\"], input[inputmode=\"numeric\"], input[maxlength=\"1\"]')", TimeSpan.FromSeconds(35), "验证码输入框", cancellationToken);

    internal async Task SubmitCodeAsync(string code, CancellationToken cancellationToken) =>
        await EvaluateAsync(CodeScript(code), cancellationToken);

    internal async Task<bool> WaitForProfileAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset? codeGone = null;
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(35);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await EvaluateBooleanAsync("document.querySelector('input[autocomplete=\"new-password\"]')", cancellationToken)) return true;
            bool codeVisible = await EvaluateBooleanAsync("document.querySelector('#otp-code, input[autocomplete=\"one-time-code\"], input[inputmode=\"numeric\"], input[maxlength=\"1\"]')", cancellationToken);
            if (!codeVisible)
            {
                codeGone ??= DateTimeOffset.UtcNow;
                if (DateTimeOffset.UtcNow - codeGone > TimeSpan.FromSeconds(12)) return false;
            }
            else codeGone = null;
            await Task.Delay(300, cancellationToken);
        }
        throw new TimeoutException("验证码提交后页面没有继续。" + await PageStatusAsync(cancellationToken));
    }

    internal async Task SubmitProfileAsync(string displayName, string password, CancellationToken cancellationToken)
    {
        await EvaluateAsync(ProfileScript(displayName, password), cancellationToken);
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(45);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (!await EvaluateBooleanAsync("document.querySelector('input[autocomplete=\"new-password\"]')", cancellationToken)) return;
            await Task.Delay(350, cancellationToken);
        }
        throw new TimeoutException("姓名和密码提交后账号创建没有完成。" + await PageStatusAsync(cancellationToken));
    }

    internal static string EmailScript(string email) => "(async() => {" + InputSetter("document.querySelector('#otp-email, input[type=email]')", email) +
        "await new Promise(resolve=>setTimeout(resolve,120)); const form=input.closest('form'); if(form) form.requestSubmit(); return true; })()";

    internal static string CodeScript(string code)
    {
        string quoted = JsonSerializer.Serialize(code);
        return "(async() => { const code=" + quoted + "; const singles=[...document.querySelectorAll('input[maxlength=\"1\"]')];" +
            "if(singles.length>=6){singles.slice(0,6).forEach((input,i)=>{const set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;set.call(input,code[i]);input.dispatchEvent(new Event('input',{bubbles:true}));input.dispatchEvent(new Event('change',{bubbles:true}));}); await new Promise(resolve=>setTimeout(resolve,120)); singles[5].closest('form')?.requestSubmit(); return true;}" +
            InputSetter("document.querySelector('#otp-code, input[autocomplete=\"one-time-code\"], input[inputmode=\"numeric\"]')", code) +
            "await new Promise(resolve=>setTimeout(resolve,120)); input.closest('form')?.requestSubmit(); return true; })()";
    }

    internal static string ProfileScript(string displayName, string password) =>
        "(async() => { const inputs=[...document.querySelectorAll('input')].filter(x=>x.offsetParent!==null&&!x.disabled);" +
        "const name=inputs.find(x=>x.autocomplete==='name'||x.name==='realName'||x.id?.toLowerCase().includes('name'))||inputs.find(x=>x.type!=='password'&&x.type!=='email'&&x.type!=='hidden'&&!x.readOnly); const password=inputs.find(x=>x.autocomplete==='new-password'||x.type==='password');" +
        "if(!name||!password) throw new Error('profile inputs not found'); const set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;" +
        "for(const [input,value] of [[name," + JsonSerializer.Serialize(displayName) + "],[password," + JsonSerializer.Serialize(password) + "]]){set.call(input,value);input.dispatchEvent(new Event('input',{bubbles:true}));input.dispatchEvent(new Event('change',{bubbles:true}));}" +
        "name.blur();password.blur();await new Promise(resolve=>setTimeout(resolve,180)); password.closest('form')?.requestSubmit(); return true; })()";

    private static string InputSetter(string expression, string value) =>
        "const input=" + expression + "; if(!input) throw new Error('input not found');" +
        "const set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;set.call(input," + JsonSerializer.Serialize(value) + ");" +
        "input.dispatchEvent(new Event('input',{bubbles:true}));input.dispatchEvent(new Event('change',{bubbles:true}));";

    private async Task WaitForAsync(string expression, TimeSpan timeout, string target, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await EvaluateBooleanAsync(expression, cancellationToken)) return;
            await Task.Delay(350, cancellationToken);
        }
        throw new TimeoutException("Chrome 页面等待" + target + "超时。" + await PageStatusAsync(cancellationToken));
    }

    private async Task<bool> EvaluateBooleanAsync(string expression, CancellationToken cancellationToken)
    {
        using var result = await CommandAsync("Runtime.evaluate", new { expression = "Boolean(" + expression + ")", returnByValue = true }, cancellationToken);
        return result.RootElement.GetProperty("result").GetProperty("result").TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.True;
    }

    private async Task EvaluateAsync(string expression, CancellationToken cancellationToken)
    {
        using var result = await CommandAsync("Runtime.evaluate", new { expression, awaitPromise = true, returnByValue = true }, cancellationToken);
        if (result.RootElement.TryGetProperty("error", out var error)) throw new InvalidOperationException("Chrome 调试命令失败：" + error.GetRawText());
        var body = result.RootElement.GetProperty("result");
        if (body.TryGetProperty("exceptionDetails", out _)) throw new InvalidOperationException("Chrome 页面自动填写失败，请在浏览器中检查页面状态。");
    }

    private async Task<string> PageStatusAsync(CancellationToken cancellationToken)
    {
        const string expression = "JSON.stringify({url:location.href,heading:document.querySelector('h1')?.innerText||'',error:[...document.querySelectorAll('[role=alert],.text-red-600')].map(x=>x.innerText).filter(Boolean).join(' | ')})";
        using var result = await CommandAsync("Runtime.evaluate", new { expression, returnByValue = true }, cancellationToken);
        var remote = result.RootElement.GetProperty("result").GetProperty("result");
        return remote.TryGetProperty("value", out var value) ? " 页面状态：" + value.GetString() : "";
    }

    private async Task<JsonDocument> CommandAsync(string method, object? parameters, CancellationToken cancellationToken)
    {
        int id = Interlocked.Increment(ref nextId);
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = parameters ?? new { } });
        await socket.SendAsync(payload, WebSocketMessageType.Text, true, cancellationToken);
        var buffer = new byte[64 * 1024];
        while (true)
        {
            using var stream = new MemoryStream();
            WebSocketReceiveResult receive;
            do
            {
                receive = await socket.ReceiveAsync(buffer, cancellationToken);
                if (receive.MessageType == WebSocketMessageType.Close) throw new IOException("Chrome 调试连接已关闭。");
                stream.Write(buffer, 0, receive.Count);
            } while (!receive.EndOfMessage);
            var json = JsonDocument.Parse(stream.ToArray());
            if (json.RootElement.TryGetProperty("id", out var responseId) && responseId.GetInt32() == id) return json;
            json.Dispose();
        }
    }

    private async Task<int> ReadPortAsync(CancellationToken cancellationToken)
    {
        string file = Path.Combine(profile!, "DevToolsActivePort");
        for (int i = 0; i < 100; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(file))
            {
                string? line = File.ReadLines(file).FirstOrDefault();
                if (int.TryParse(line, out int port)) return port;
            }
            if (process?.HasExited == true) throw new IOException("Chrome 在建立自动化连接前退出。");
            await Task.Delay(100, cancellationToken);
        }
        throw new TimeoutException("等待 Chrome 调试端口超时。");
    }

    private async Task<Uri> FindPageSocketAsync(int port, CancellationToken cancellationToken)
    {
        string json = await http.GetStringAsync($"http://127.0.0.1:{port}/json/list", cancellationToken);
        using var doc = JsonDocument.Parse(json);
        foreach (var target in doc.RootElement.EnumerateArray())
            if (target.TryGetProperty("type", out var type) && type.GetString() == "page" &&
                target.TryGetProperty("webSocketDebuggerUrl", out var url) && Uri.TryCreate(url.GetString(), UriKind.Absolute, out var uri)) return uri;
        throw new IOException("Chrome 没有返回可自动化的页面。");
    }

    public async ValueTask DisposeAsync()
    {
        try { if (socket.State == WebSocketState.Open) await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None); } catch { }
        socket.Dispose(); http.Dispose();
        try
        {
            if (process is { HasExited: false })
            {
                process.CloseMainWindow();
                using var exitTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await process.WaitForExitAsync(exitTimeout.Token); }
                catch (OperationCanceledException)
                {
                    process.Kill(true);
                    await process.WaitForExitAsync();
                }
            }
        }
        catch (InvalidOperationException) { }
        process?.Dispose();
        if (profile != null) try { Directory.Delete(profile, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
