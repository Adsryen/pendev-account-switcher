using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PenAccounts;

internal enum VerificationCodeResult { Accepted, ProfileRequired, Expired }

internal sealed class ChromeCdpClient : IAsyncDisposable
{
    private const string DeviceCompletionPattern = "device.{0,24}(authorized|connected|approved|complete|success)|authorization.{0,24}(complete|success)|设备.{0,16}(授权|连接).{0,12}(成功|完成)|已授权|可以关闭";
    private const string DeviceSignedInPattern = "你已登录|已登录|返回\\s*pen\\.dev\\s*app|return\\s+to\\s+pen\\.dev\\s+app|already\\s+signed\\s+in";
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly ClientWebSocket socket = new();
    private Process? process;
    private string? profile;
    private string? pendingEmail;
    private Uri? loginUri;
    private int nextId;

    private const string VisibleElement = "x=>x.getClientRects().length>0&&!x.disabled";
    private const string EmailSelector = "[...document.querySelectorAll('input')].find(x=>(" + VisibleElement + ")(x)&&(x.id==='otp-email'||x.type==='email'||x.autocomplete==='email'||/email/i.test(x.name||'')))";
    private const string CodeSelector = "document.querySelector('#otp-code, input[autocomplete=\"one-time-code\"], input[inputmode=\"numeric\"], input[maxlength=\"1\"]')";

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

    internal async Task StartAsync(Uri page, bool headless, CancellationToken cancellationToken)
    {
        string chrome = FindChrome() ?? throw new FileNotFoundException("未找到 Google Chrome，请先安装 Chrome。");
        loginUri = page;
        profile = Path.Combine(Path.GetTempPath(), "PenAccountSwitcher", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);
        var start = new ProcessStartInfo(chrome) { UseShellExecute = false };
        foreach (string argument in LaunchArguments(page, profile, headless)) start.ArgumentList.Add(argument);
        process = Process.Start(start) ?? throw new IOException("Chrome 启动失败。");
        int port = await ReadPortAsync(cancellationToken);
        Uri endpoint = await FindPageSocketAsync(port, cancellationToken);
        await socket.ConnectAsync(endpoint, cancellationToken);
        await CommandAsync("Runtime.enable", null, cancellationToken);
    }

    internal static IReadOnlyList<string> LaunchArguments(Uri page, string profile, bool headless)
    {
        var arguments = new List<string> {
            "--remote-debugging-port=0", "--user-data-dir=" + profile, "--no-first-run", "--no-default-browser-check"
        };
        if (headless)
        {
            arguments.Add("--headless=new");
            arguments.Add("--window-size=1280,900");
        }
        arguments.Add(page.AbsoluteUri);
        return arguments;
    }

    // 服务端渲染的输入框先出现、React 注水后才接管：太早填写会被随后的重渲染清空，
// 因此这里等输入框出现、尽量等文档就绪，再留一小段稳定期。readyState 迟迟不完成（第三方资源拖尾）也不死等。
    internal async Task WaitForEmailAsync(CancellationToken cancellationToken)
    {
        await WaitForAsync(EmailSelector, TimeSpan.FromSeconds(60), "邮箱输入框", cancellationToken);
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await EvaluateBooleanAsync("document.readyState==='complete'", cancellationToken)) break;
            await Task.Delay(300, cancellationToken);
        }
        await Task.Delay(1200, cancellationToken);
    }

    /// <summary>提交邮箱并确认页面真的进了「已发送」状态；被重置或丢参数就回到登录页重来。</summary>
    internal async Task SubmitEmailAsync(string email, CancellationToken cancellationToken)
    {
        pendingEmail = email;
        await WaitForEmailAsync(cancellationToken);
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            await DismissConsentAsync(cancellationToken);
            await FillEmailAsync(email, cancellationToken);
            if (await EmailAcceptedAsync(cancellationToken)) return;
            if (attempt < 3)
            {
                // 页面可能刚注水就重渲染，或退回了不带设备参数的裸登录页：重新进一次登录页再提交。
                await RecoverLoginPageAsync(cancellationToken);
            }
        }
        throw new TimeoutException("Chrome 页面没有接受邮箱地址。" + await PageStatusAsync(cancellationToken));
    }

    private async Task<bool> EmailAcceptedAsync(CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(20);
        bool refilled = false;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await EvaluateBooleanAsync(EmailSentScript(), cancellationToken)) return true;
            if (!refilled && await EvaluateBooleanAsync(ConsentDismissScript(), cancellationToken))
            {
                // 同意面板晚到时会挡住提交：点掉之后同一轮里补提交一次。
                refilled = true;
                await Task.Delay(300, cancellationToken);
                await FillEmailAsync(pendingEmail!, cancellationToken);
                continue;
            }
            await Task.Delay(400, cancellationToken);
        }
        return false;
    }

    /// <summary>回到设备登录页：邮箱表单被重置或地址丢了 device_user_code 时用。</summary>
    private async Task RecoverLoginPageAsync(CancellationToken cancellationToken)
    {
        if (loginUri == null) return;
        await NavigateAsync(loginUri, cancellationToken);
        await WaitForEmailAsync(cancellationToken);
    }

    private async Task FillEmailAsync(string email, CancellationToken cancellationToken)
    {
        await EvaluateAsync(PrepareEmailScript(), cancellationToken);
        using (await CommandAsync("Input.insertText", new { text = email }, cancellationToken)) { }
        await Task.Delay(250, cancellationToken);
        await EvaluateAsync(SubmitEmailScript(email), cancellationToken);
    }

    /// <summary>提交成功的标志：进入「请查看收件箱」界面，或直接出现验证码输入框。</summary>
    internal static string EmailSentScript() =>
        "(()=>{const text=(document.body?.innerText||'').replace(/\\s+/g,' ');" +
        "if(/请查看收件箱|Check your inbox|改为输入验证码|Enter the code instead|点按邮件中的链接|Tap the link inside/i.test(text))return true;" +
        "return !!document.querySelector('#otp-code, input[autocomplete=\"one-time-code\"]');})()";

    /// <summary>点掉 Cookie 同意面板：优先「拒绝」，只有「接受」时也接受（两种选择都能继续注册）。</summary>
    internal async Task<bool> DismissConsentAsync(CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 7; attempt++)
        {
            if (await EvaluateBooleanAsync(ConsentDismissScript(), cancellationToken))
            {
                await Task.Delay(300, cancellationToken);
                return true;
            }
            await Task.Delay(250, cancellationToken);
        }
        return false;
    }

    // 打开邮件里的登录链接：页面读取 magic 参数完成登录，跳转时必须保留当前设备授权参数。
    internal async Task OpenLoginLinkAsync(Uri link, CancellationToken cancellationToken)
    {
        string? target = await EvaluateStringAsync(LoginLinkTargetScript(link.AbsoluteUri), cancellationToken);
        await NavigateAsync(new Uri(target ?? link.AbsoluteUri), cancellationToken);
    }

    /// <summary>整页跳转，并用页面上的标记确认新文档真的加载了。</summary>
    private async Task NavigateAsync(Uri target, CancellationToken cancellationToken)
    {
        string marker = Guid.NewGuid().ToString("N");
        await EvaluateAsync("window.__penAccountSwitcherNav=" + JsonSerializer.Serialize(marker), cancellationToken);
        using (var navigate = await CommandAsync("Page.navigate", new { url = target.AbsoluteUri }, cancellationToken))
            if (navigate.RootElement.TryGetProperty("error", out var error))
                throw new InvalidOperationException("Chrome 打开页面失败：" + error.GetRawText());
        await WaitForAsync("window.__penAccountSwitcherNav!==" + JsonSerializer.Serialize(marker), TimeSpan.FromSeconds(20),
            "页面跳转", cancellationToken);
    }

    // pen.dev 提交邮箱后默认停在「已发送登录链接」页面，验证码输入框只有点击「改为输入验证码」才会渲染。
    internal async Task WaitForCodeAsync(CancellationToken cancellationToken, Action<string>? progress = null)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(70);
        var retryAt = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(6);
        DateTimeOffset? switchedAt = null;
        bool retried = false, announced = false;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await EvaluateBooleanAsync(CodeSelector, cancellationToken)) return;
            if ((switchedAt == null || DateTimeOffset.UtcNow - switchedAt > TimeSpan.FromSeconds(3)) &&
                await EvaluateBooleanAsync(CodeEntrySwitchScript(), cancellationToken))
            {
                switchedAt = DateTimeOffset.UtcNow;
                if (!announced) { announced = true; progress?.Invoke("登录页默认发送登录链接，已点击改为输入验证码。"); }
                await Task.Delay(400, cancellationToken);
                continue;
            }
            if (!retried && pendingEmail != null && DateTimeOffset.UtcNow >= retryAt &&
                await EvaluateBooleanAsync(EmailSelector, cancellationToken))
            {
                retried = true;
                await SubmitEmailAsync(pendingEmail, cancellationToken);
            }
            await Task.Delay(350, cancellationToken);
        }
        throw new TimeoutException("Chrome 页面等待验证码输入框超时。" + await PageStatusAsync(cancellationToken));
    }

    internal async Task SubmitCodeAsync(string code, CancellationToken cancellationToken) =>
        await EvaluateAsync(CodeScript(code), cancellationToken);

    internal async Task<VerificationCodeResult> WaitForCodeResultAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset? codeGone = null;
        DateTimeOffset? profileSeen = null;
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(35);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await EvaluateBooleanAsync(DeviceAuthorizationReadyScript(), cancellationToken)) return VerificationCodeResult.Accepted;
            if (await EvaluateBooleanAsync(AccountCreatedScript(), cancellationToken)) return VerificationCodeResult.Accepted;
            if (await EvaluateBooleanAsync(ProfileRequiredScript(), cancellationToken))
            {
                profileSeen ??= DateTimeOffset.UtcNow;
                if (DateTimeOffset.UtcNow - profileSeen > TimeSpan.FromSeconds(1.2)) return VerificationCodeResult.ProfileRequired;
            }
            else profileSeen = null;
            if (await EvaluateBooleanAsync(CodeRejectedScript(), cancellationToken)) return VerificationCodeResult.Expired;
            bool codeVisible = await EvaluateBooleanAsync(CodeSelector, cancellationToken);
            if (!codeVisible)
            {
                codeGone ??= DateTimeOffset.UtcNow;
                if (DateTimeOffset.UtcNow - codeGone > TimeSpan.FromSeconds(12)) return VerificationCodeResult.Accepted;
            }
            else codeGone = null;
            await Task.Delay(300, cancellationToken);
        }
        throw new TimeoutException("验证码提交后页面没有继续。" + await PageStatusAsync(cancellationToken));
    }

    // 打开登录链接后的页面走向：新账号进入资料创建页，已有账号直接进入已登录页面。
    internal async Task<VerificationCodeResult> WaitForLoginLinkResultAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset? profileSeen = null;
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(35);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await EvaluateBooleanAsync(DeviceAuthorizationReadyScript(), cancellationToken)) return VerificationCodeResult.Accepted;
            if (await EvaluateBooleanAsync(AccountCreatedScript(), cancellationToken)) return VerificationCodeResult.Accepted;
            if (await EvaluateBooleanAsync(ProfileRequiredScript(), cancellationToken))
            {
                profileSeen ??= DateTimeOffset.UtcNow;
                if (DateTimeOffset.UtcNow - profileSeen > TimeSpan.FromSeconds(1.2)) return VerificationCodeResult.ProfileRequired;
            }
            else profileSeen = null;
            if (await EvaluateBooleanAsync(LoginLinkRejectedScript(), cancellationToken)) return VerificationCodeResult.Expired;
            await Task.Delay(300, cancellationToken);
        }
        throw new TimeoutException("登录链接打开后页面没有继续。" + await PageStatusAsync(cancellationToken));
    }

    internal async Task<bool> ConfirmProfileRequirementAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset? profileSeen = null;
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(8);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await EvaluateBooleanAsync(DeviceAuthorizationReadyScript(), cancellationToken)) return false;
            if (await EvaluateBooleanAsync(ProfileRequiredScript(), cancellationToken))
            {
                profileSeen ??= DateTimeOffset.UtcNow;
                if (DateTimeOffset.UtcNow - profileSeen > TimeSpan.FromSeconds(1.2)) return true;
            }
            else profileSeen = null;
            if (await EvaluateBooleanAsync("!location.pathname.startsWith('/login')", cancellationToken)) return false;
            await Task.Delay(300, cancellationToken);
        }
        throw new TimeoutException("验证码通过后页面状态复检超时。" + await PageStatusAsync(cancellationToken));
    }

    internal async Task RequestNewCodeAsync(CancellationToken cancellationToken)
    {
        // 页面重新发送按钮带 60 秒倒计时，倒计时结束后才会出现，因此需要等满一轮。
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(75);
        DateTimeOffset? switchedAt = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await EvaluateBooleanAsync(ResendCodeScript(), cancellationToken)) return;
            if ((switchedAt == null || DateTimeOffset.UtcNow - switchedAt > TimeSpan.FromSeconds(3)) &&
                await EvaluateBooleanAsync(CodeEntrySwitchScript(), cancellationToken)) switchedAt = DateTimeOffset.UtcNow;
            await Task.Delay(500, cancellationToken);
        }
        throw new TimeoutException("验证码已失效，Chrome 页面没有提供可用的重新获取按钮。" + await PageStatusAsync(cancellationToken));
    }

    internal async Task<bool> SubmitProfileAsync(string displayName, string password, CancellationToken cancellationToken)
    {
        if (await AccountCreationCompletedAsync(cancellationToken)) return false;
        // 提交后按钮会变成「正在创建账号…」并禁用输入：这期间既不能重填，也不能当成失败。
        if (!await EvaluateBooleanAsync(ProfileSubmittingScript(), cancellationToken))
        {
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                if (!await FillProfileFieldAsync(false, displayName, cancellationToken)) return false;
                if (!await FillProfileFieldAsync(true, password, cancellationToken)) return false;
                if (!await EvaluateBooleanAsync(ProfileValueScript(displayName, password), cancellationToken)) continue;
                try
                {
                    await EvaluateAsync(ProfileSubmitScript(displayName, password), cancellationToken, true);
                }
                catch (InvalidOperationException)
                {
                    if (await AccountCreationCompletedAsync(cancellationToken)) return false;
                    throw;
                }
                await Task.Delay(600, cancellationToken);
                if (await EvaluateBooleanAsync(ProfileSubmittingScript(), cancellationToken)) break;
            }
        }
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(45);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await AccountCreationCompletedAsync(cancellationToken)) return true;
            bool formVisible = await EvaluateBooleanAsync("document.querySelector('input[autocomplete=\"new-password\"],input[type=\"password\"]')", cancellationToken);
            bool submitting = await EvaluateBooleanAsync(ProfileSubmittingScript(), cancellationToken);
            if (!formVisible && !submitting) return true;
            await Task.Delay(400, cancellationToken);
        }
        throw new TimeoutException("姓名和密码提交后账号创建没有完成。" + await PageStatusAsync(cancellationToken));
    }

    /// <summary>资料页正在提交：创建按钮已禁用且文案变成「正在创建账号」。</summary>
    internal static string ProfileSubmittingScript() =>
        "(()=>{const buttons=[...document.querySelectorAll('button')].filter(x=>x.getClientRects().length>0);" +
        "return buttons.some(x=>x.disabled&&/(正在创建|创建中|creating)/i.test((x.innerText||'').trim()));})()";

    private async Task<bool> FillProfileFieldAsync(bool password, string value, CancellationToken cancellationToken)
    {
        if (await AccountCreationCompletedAsync(cancellationToken)) return false;
        if (await EvaluateBooleanAsync(ProfileSubmittingScript(), cancellationToken)) return false;
        try
        {
            await EvaluateAsync(ProfileFocusScript(password), cancellationToken, true);
        }
        catch (InvalidOperationException)
        {
            if (await AccountCreationCompletedAsync(cancellationToken)) return false;
            if (await EvaluateBooleanAsync(ProfileSubmittingScript(), cancellationToken)) return false;
            throw;
        }
        if (await AccountCreationCompletedAsync(cancellationToken)) return false;
        using (await CommandAsync("Input.insertText", new { text = value }, cancellationToken)) { }
        await Task.Delay(180, cancellationToken);
        if (await EvaluateBooleanAsync(ProfileFieldValueScript(password, value), cancellationToken)) return true;
        // 有的资料页输入框会吞掉整段输入：退回原生 setter + input/change 事件再填一次。
        await EvaluateAsync(ProfileSetValueScript(password, value), cancellationToken);
        await Task.Delay(200, cancellationToken);
        if (await EvaluateBooleanAsync(ProfileFieldValueScript(password, value), cancellationToken)) return true;
        if (await AccountCreationCompletedAsync(cancellationToken)) return false;
        throw new InvalidOperationException(password ? "Chrome 页面账号密码填充失败。" : "Chrome 页面姓名填充失败。");
    }

    private async Task<bool> DeviceAuthorizationReadyAsync(CancellationToken cancellationToken) =>
        await EvaluateBooleanAsync(DeviceAuthorizationReadyScript(), cancellationToken);

    private async Task<bool> AccountCreationCompletedAsync(CancellationToken cancellationToken) =>
        await DeviceAuthorizationReadyAsync(cancellationToken) || await EvaluateBooleanAsync(AccountCreatedScript(), cancellationToken);

    internal async Task<string> CompleteDeviceAuthorizationAsync(Uri verificationUri, CancellationToken cancellationToken)
    {
        string marker = Guid.NewGuid().ToString("N");
        await EvaluateAsync("window.__penAccountSwitcherNavigation=" + JsonSerializer.Serialize(marker), cancellationToken);
        using (var navigate = await CommandAsync("Page.navigate", new { url = verificationUri.AbsoluteUri }, cancellationToken))
            if (navigate.RootElement.TryGetProperty("error", out var error))
                throw new InvalidOperationException("Chrome 返回设备授权页失败：" + error.GetRawText());
        await WaitForAsync("window.__penAccountSwitcherNavigation!==" + JsonSerializer.Serialize(marker), TimeSpan.FromSeconds(15),
            "设备授权页跳转", cancellationToken);

        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(30);
        bool clicked = false;
        DateTimeOffset? loginSeen = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var state = await EvaluateJsonAsync(DeviceAuthorizationScript(!clicked), cancellationToken);
            var root = state.RootElement;
            string action = root.TryGetProperty("action", out var item) ? item.GetString() ?? "waiting" : "waiting";
            string label = root.TryGetProperty("label", out var labelItem) ? labelItem.GetString() ?? "" : "";
            if (action == "complete") return "设备授权页已完成确认。";
            if (action == "clicked")
            {
                clicked = true;
                await Task.Delay(500, cancellationToken);
                continue;
            }
            if (action == "login")
            {
                loginSeen ??= DateTimeOffset.UtcNow;
                if (DateTimeOffset.UtcNow - loginSeen > TimeSpan.FromSeconds(5))
                    throw new InvalidOperationException("账号已创建，但设备授权页重新要求登录。请检查 Chrome 中的账号状态。" + await PageStatusAsync(cancellationToken));
            }
            else loginSeen = null;
            if (clicked && action == "waiting" && label.Length > 0) return "已点击设备授权按钮：" + label + "。";
            await Task.Delay(350, cancellationToken);
        }
        throw new TimeoutException("账号已创建，但设备授权页没有完成确认。" + await PageStatusAsync(cancellationToken));
    }

    internal static string EmailScript(string email) => "(async() => {" + InputSetter(EmailSelector, email) +
        "input.focus(); input._valueTracker?.setValue(''); input.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText',data:input.value}));" +
        "input.dispatchEvent(new Event('change',{bubbles:true})); await new Promise(resolve=>setTimeout(resolve,300));" +
        SubmitEmailBody(email) + " })()";

    private static string PrepareEmailScript() => "(()=>{const input=" + EmailSelector + ";if(!input)throw new Error('email input not found');" +
        "input.focus();const set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;set.call(input,'');" +
        "input.dispatchEvent(new Event('input',{bubbles:true}));input.dispatchEvent(new Event('change',{bubbles:true}));return true;})()";

    private static string SubmitEmailScript(string email) => "(()=>{const input=" + EmailSelector + ";if(!input)throw new Error('email input not found');" +
        SubmitEmailBody(email) + "})()";

    private static string SubmitEmailBody(string email) =>
        "if(input.value!==" + JsonSerializer.Serialize(email) + ")throw new Error('email value was not entered');" +
        "const form=input.closest('form'); const candidates=[...(form||document).querySelectorAll('button,input[type=submit]')].filter(x=>(" + VisibleElement + ")(x));" +
        "const submit=candidates.find(x=>x.type==='submit')||candidates.find(x=>/^(继续|continue|登录|注册|下一步|next)$/i.test((x.innerText||x.value||'').trim()));" +
        "if(submit){submit.click();return {method:'click',label:(submit.innerText||submit.value||'').trim()};}" +
        "if(form){form.requestSubmit();return {method:'requestSubmit'};} throw new Error('email submit control not found');";

    internal static string CodeScript(string code)
    {
        string quoted = JsonSerializer.Serialize(code);
        return "(async() => { const code=" + quoted + "; const visible=x=>x.getClientRects().length>0&&!x.disabled;" +
            "const codeInput=()=>document.querySelector('#otp-code, input[autocomplete=\"one-time-code\"], input[inputmode=\"numeric\"], input[maxlength=\"1\"]');" +
            "const submit=(anchor)=>{const scope=anchor?.closest?.('form')||document;" +
            "const buttons=[...scope.querySelectorAll('button,input[type=submit],[role=button]')];const enabled=buttons.filter(visible);" +
            "const text=x=>(x.innerText||x.value||x.textContent||'').trim();" +
            "const target=enabled.find(x=>x.type==='submit')||enabled.find(x=>/^(verify|continue|sign in|next|验证|验证并登录|继续|登录)$/i.test(text(x)));" +
            "if(target){target.click();return true;} if(buttons.length===0&&scope.requestSubmit){scope.requestSubmit();return true;} return false;};" +
            "const settle=async()=>{await new Promise(resolve=>setTimeout(resolve,900));if(!codeInput())return 'advanced';" +
            "const text=(document.body?.innerText||'').replace(/\\s+/g,' ');" +
            "if(/(invalid|expired|incorrect).{0,20}code|code.{0,20}(invalid|expired|incorrect)|(无效|失效|过期|错误).{0,12}验证码|验证码.{0,12}(无效|失效|过期|错误)/i.test(text))return 'rejected';return 'pending';};" +
            "const singles=[...document.querySelectorAll('input[maxlength=\"1\"]')].filter(visible);" +
            "if(singles.length>=6){singles.slice(0,6).forEach((input,i)=>{const set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;set.call(input,code[i]);input.dispatchEvent(new Event('input',{bubbles:true}));input.dispatchEvent(new Event('change',{bubbles:true}));});" +
            "if(await settle()==='pending')submit(singles[5]);return true;}" +
            InputSetter("document.querySelector('#otp-code, input[autocomplete=\"one-time-code\"], input[inputmode=\"numeric\"]')", code) +
            "if(await settle()==='pending')submit(input);return true;})()";
    }

    // 发送登录链接的页面只提供「改为输入验证码」入口，点击后才渲染验证码输入框。
    internal static string CodeEntrySwitchScript() =>
        "(()=>{const visible=x=>x.getClientRects().length>0&&!x.disabled;" +
        "const pattern=/(改为输入验证码|输入验证码|使用验证码|改用验证码|enter the code|enter a code|use the code|code instead)/i;" +
        "const controls=[...document.querySelectorAll('button,a,[role=button]')].filter(visible);" +
        "const target=controls.find(x=>{const text=(x.innerText||x.textContent||'').replace(/\\s+/g,' ').trim();return text.length>0&&text.length<=40&&pattern.test(text);});" +
        "if(!target)return false;target.click();return true;})()";

    // 邮件里的登录链接本身就带着本次设备授权的参数：按原样跳转，缺哪个再补哪个，绝不改写它自己的 token 参数。
    internal static string LoginLinkTargetScript(string link) =>
        "(()=>{const link=new URL(" + JsonSerializer.Serialize(link) + ");const current=new URL(location.href);" +
        "for(const key of ['callbackUrl','device_auth','state','device_user_code'])" +
        "if(!link.searchParams.get(key)&&current.searchParams.get(key))link.searchParams.set(key,current.searchParams.get(key));" +
        "return link.href;})()";

    internal static string LoginLinkRejectedScript() =>
        "(()=>{const text=(document.body?.innerText||'').replace(/\\s+/g,' ');" +
        "if(/(verification|login|sign-in)\\s*link.{0,30}(expired|invalid)|(expired|invalid).{0,30}(verification|login|sign-in)\\s*link|登录链接.{0,20}(失效|无效|过期|错误)|(失效|无效|过期).{0,12}登录链接/i.test(text))return true;" +
        "const email=[...document.querySelectorAll('input')].some(x=>x.getClientRects().length>0&&(x.id==='otp-email'||x.type==='email'||x.autocomplete==='email'));" +
        "return email&&!new URLSearchParams(location.search).has('magic');})()";

    // 只在页面出现「Cookie」字样时处理，避免误点页面上其他的「接受 / 拒绝」按钮。
    internal static string ConsentDismissScript() =>
        "(()=>{const text=(document.body?.innerText||'').replace(/\\s+/g,' ');" +
        "if(!/cookie/i.test(text))return false;" +
        "const visible=x=>x.getClientRects().length>0&&!x.disabled;" +
        "const label=x=>(x.innerText||x.textContent||'').replace(/\\s+/g,' ').trim();" +
        "const buttons=[...document.querySelectorAll('button,[role=button]')].filter(visible);" +
        "const reject=buttons.find(x=>/^(拒绝|全部拒绝|仅必要|reject|reject all|decline|necessary only)$/i.test(label(x)));" +
        "const accept=buttons.find(x=>/^(接受|全部接受|接受全部|accept|accept all|allow all|allow)$/i.test(label(x)));" +
        "const target=reject||accept;if(!target)return false;target.click();return true;})()";

    internal static string CodeRejectedScript() =>
        "(()=>{const input=" + CodeSelector + ";if(!input)return false;const text=(document.body?.innerText||'').replace(/\\s+/g,' ');" +
        "return /(invalid|expired|incorrect).{0,20}code|code.{0,20}(invalid|expired|incorrect)|(无效|失效|过期|错误).{0,12}验证码|验证码.{0,12}(无效|失效|过期|错误)/i.test(text);})()";

    internal static string ResendCodeScript() =>
        "(()=>{const visible=x=>x.getClientRects().length>0&&!x.disabled;const controls=[...document.querySelectorAll('button,a,[role=button]')].filter(visible);" +
        "const target=controls.find(x=>/(重新获取|重新发送|再次发送|获取新验证码|resend|send again|get new code)/i.test((x.innerText||x.textContent||'').trim()));" +
        "if(!target)return false;target.click();return true;})()";

    internal static string ProfileRequiredScript() =>
        "(()=>{const visible=x=>x.getClientRects().length>0&&!x.disabled&&!x.readOnly;const inputs=[...document.querySelectorAll('input')].filter(visible);" +
        "const password=inputs.find(x=>x.autocomplete==='new-password'||x.type==='password');" +
        "const name=inputs.find(x=>x.autocomplete==='name'||x.name==='realName'||x.id?.toLowerCase().includes('name'))||inputs.find(x=>x.type!=='password'&&x.type!=='email'&&x.type!=='hidden');" +
        "return !!name&&!!password;})()";

    internal static string DeviceAuthorizationReadyScript() =>
        "(()=>{if(!location.pathname.startsWith('/login/device'))return false;const visible=x=>x.getClientRects().length>0&&!x.disabled;" +
        "if([...document.querySelectorAll('input')].some(visible))return false;const controls=[...document.querySelectorAll('button,a,[role=button]')].filter(visible);" +
        "return controls.some(x=>/(authorize|approve|allow|confirm|connect|continue|授权|批准|允许|确认|连接|继续)/i.test((x.innerText||x.textContent||'').trim()))||" +
        "new RegExp(" + JsonSerializer.Serialize(DeviceCompletionPattern + "|" + DeviceSignedInPattern) + ",'i').test((document.body?.innerText||'').replace(/\\s+/g,' '));})()";

    internal static string AccountCreatedScript() =>
        "(()=>{if(!/(^|\\.)pen\\.dev$/i.test(location.hostname))return false;const path=location.pathname;" +
        "if(path.startsWith('/login'))return false;const text=(document.body?.innerText||'').replace(/\\s+/g,' ');" +
        "return path!=='/'||/(欢迎|我的组织|welcome|my organizations|复制下载链接|copy download link|@pen-)/i.test(text);})()";

    internal static string ProfileFocusScript(bool password) =>
        "(()=>{const inputs=[...document.querySelectorAll('input')].filter(x=>x.getClientRects().length>0&&!x.disabled&&!x.readOnly);" +
        "const input=" + (password
            ? "inputs.find(x=>x.autocomplete==='new-password'||x.type==='password')"
            : "inputs.find(x=>x.autocomplete==='name'||x.name==='realName'||x.id?.toLowerCase().includes('name'))||inputs.find(x=>x.type!=='password'&&x.type!=='email'&&x.type!=='hidden')") + ";" +
        "if(!input)throw new Error('profile input not found');input.focus();input.select();" +
        "const set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;set.call(input,'');" +
        "input.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'deleteContentBackward',data:null}));return true;})()";

    internal static string ProfileFieldValueScript(bool password, string value) =>
        "(()=>{const inputs=[...document.querySelectorAll('input')].filter(x=>x.getClientRects().length>0&&!x.disabled);const input=" +
        (password ? "inputs.find(x=>x.autocomplete==='new-password'||x.type==='password')"
            : "inputs.find(x=>x.autocomplete==='name'||x.name==='realName'||x.id?.toLowerCase().includes('name'))||inputs.find(x=>x.type!=='password'&&x.type!=='email'&&x.type!=='hidden')") +
        ";return !!input&&input.value===" + JsonSerializer.Serialize(value) + ";})()";

    internal static string ProfileValueScript(string displayName, string password) =>
        "(" + ProfileFieldValueScript(false, displayName) + "&&" + ProfileFieldValueScript(true, password) + ")";

    /// <summary>原生 setter + input/change：React 受控输入框只认这条路径，整段输入被吞时用它兜底。</summary>
    internal static string ProfileSetValueScript(bool password, string value) =>
        "(()=>{const inputs=[...document.querySelectorAll('input')].filter(x=>x.getClientRects().length>0&&!x.disabled);const input=" +
        (password ? "inputs.find(x=>x.autocomplete==='new-password'||x.type==='password')"
            : "inputs.find(x=>x.autocomplete==='name'||x.name==='realName'||x.id?.toLowerCase().includes('name'))||inputs.find(x=>x.type!=='password'&&x.type!=='email'&&x.type!=='hidden')") +
        ";if(!input)return false;input.focus();" +
        "const set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;set.call(input," + JsonSerializer.Serialize(value) + ");" +
        "input.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText',data:" + JsonSerializer.Serialize(value) + "}));" +
        "input.dispatchEvent(new Event('change',{bubbles:true}));return true;})()";

    internal static string ProfileSubmitScript(string displayName, string password) =>
        "(()=>{if(!" + ProfileValueScript(displayName, password) + ")throw new Error('profile values missing before submit');" +
        "const password=[...document.querySelectorAll('input')].find(x=>x.getClientRects().length>0&&!x.disabled&&(x.autocomplete==='new-password'||x.type==='password'));" +
        "const form=password?.closest('form');const controls=[...(form||document).querySelectorAll('button,input[type=submit],[role=button]')].filter(x=>x.getClientRects().length>0&&!x.disabled);" +
        "const submit=controls.find(x=>/(创建账号|create account|sign up|完成注册|continue)/i.test((x.innerText||x.value||x.textContent||'').trim()))||controls.find(x=>x.type==='submit');" +
        "if(!submit)throw new Error('profile submit control not found');submit.focus();submit.click();return true;})()";

    internal static string DeviceAuthorizationScript(bool click) =>
        "(()=>{const visible=x=>x.getClientRects().length>0&&!x.disabled;const path=location.pathname;" +
        "const text=(document.body?.innerText||'').replace(/\\s+/g,' ').trim();" +
        "if(path==='/login'||document.querySelector('#otp-email,input[type=email]'))return JSON.stringify({action:'login',url:location.href});" +
        "const explicitComplete=new RegExp(" + JsonSerializer.Serialize(DeviceCompletionPattern) + ",'i').test(text);" +
        "if(!path.startsWith('/login/device'))return JSON.stringify({action:'complete',url:location.href});" +
        "const controls=[...document.querySelectorAll('button,a,[role=button]')].filter(visible);" +
        "const target=controls.find(x=>/(authorize|approve|allow|confirm|connect|continue|授权|批准|允许|确认|连接|继续)/i.test((x.innerText||x.textContent||'').trim()));" +
        "const signedInComplete=![...document.querySelectorAll('input')].some(visible)&&!target&&new RegExp(" + JsonSerializer.Serialize(DeviceSignedInPattern) + ",'i').test(text);" +
        "if(explicitComplete||signedInComplete)return JSON.stringify({action:'complete',url:location.href});" +
        (click ? "if(target){const label=(target.innerText||target.textContent||'').trim();target.click();return JSON.stringify({action:'clicked',label,url:location.href});}" : "") +
        "return JSON.stringify({action:'waiting',label:target?(target.innerText||target.textContent||'').trim():'',url:location.href,text:text.slice(0,240)});})()";

    internal static bool IsDeviceAuthorizationComplete(string path, string text, bool hasInput) =>
        Regex.IsMatch(text, DeviceCompletionPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
        (path.StartsWith("/login/device", StringComparison.Ordinal) && !hasInput &&
         Regex.IsMatch(text, DeviceSignedInPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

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

    private async Task EvaluateAsync(string expression, CancellationToken cancellationToken, bool userGesture = false)
    {
        using var result = await CommandAsync("Runtime.evaluate", new { expression, awaitPromise = true, returnByValue = true, userGesture }, cancellationToken);
        if (result.RootElement.TryGetProperty("error", out var error)) throw new InvalidOperationException("Chrome 调试命令失败：" + error.GetRawText());
        var body = result.RootElement.GetProperty("result");
        if (body.TryGetProperty("exceptionDetails", out var details))
        {
            string message = details.TryGetProperty("exception", out var exception) && exception.TryGetProperty("description", out var description)
                ? description.GetString() ?? details.GetRawText()
                : details.TryGetProperty("text", out var text) ? text.GetString() ?? details.GetRawText() : details.GetRawText();
            throw new InvalidOperationException("Chrome 页面自动填写失败：" + message);
        }
    }

    private async Task<string?> EvaluateStringAsync(string expression, CancellationToken cancellationToken)
    {
        using var result = await CommandAsync("Runtime.evaluate", new { expression, returnByValue = true }, cancellationToken);
        var body = result.RootElement.GetProperty("result");
        if (body.TryGetProperty("exceptionDetails", out var details))
            throw new InvalidOperationException("Chrome 页面状态读取失败：" + details.GetRawText());
        var remote = body.GetProperty("result");
        return remote.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private async Task<JsonDocument> EvaluateJsonAsync(string expression, CancellationToken cancellationToken)
    {
        using var result = await CommandAsync("Runtime.evaluate", new { expression, returnByValue = true }, cancellationToken);
        var body = result.RootElement.GetProperty("result");
        if (body.TryGetProperty("exceptionDetails", out var details))
            throw new InvalidOperationException("Chrome 页面状态读取失败：" + details.GetRawText());
        var remote = body.GetProperty("result");
        if (!remote.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("Chrome 没有返回设备授权页面状态。");
        return JsonDocument.Parse(value.GetString()!);
    }

    internal async Task<string> PageStatusAsync(CancellationToken cancellationToken)
    {
        const string expression = "JSON.stringify({url:location.href,heading:document.querySelector('h1')?.innerText||'',error:[...document.querySelectorAll('[role=alert],.text-red-600')].map(x=>x.innerText).filter(Boolean).join(' | '),inputs:[...document.querySelectorAll('input')].filter(x=>x.getClientRects().length>0).map(x=>({type:x.type,id:x.id,name:x.name,autocomplete:x.autocomplete,valueLength:x.value.length})),buttons:[...document.querySelectorAll('button')].filter(x=>x.getClientRects().length>0).map(x=>(x.innerText||'').trim()).filter(Boolean)})";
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
