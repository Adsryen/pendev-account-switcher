using System.Security.Cryptography;
using System.Text.Json;

namespace PenAccounts;

/// <summary>
/// 无界面的批量注册执行器：把原来嵌在 WinForms 页面里的编排抽出来，
/// 让本地服务（进而 Flutter 前端）能直接跑同一套流程。
///
/// 每个账号的顺序与页面版一致：
/// 建临时邮箱 → 申请设备码 → 起 Chrome → 提邮箱 → 等登录邮件 →
/// 优先点登录链接、退回验证码 →（必要时）填资料 → 设备授权 → 取会话 → 归档。
/// </summary>
internal sealed class RegistrationRunner
{
    private readonly ProfileStore store;
    private readonly Func<bool> penRunning;
    private readonly object gate = new();
    private readonly Queue<string> log = new();
    private CancellationTokenSource? cancellation;
    private Task? current;

    internal RegistrationRunner(ProfileStore store, Func<bool> penRunning)
    {
        this.store = store;
        this.penRunning = penRunning;
    }

    internal bool Running
    {
        get { lock (gate) return current is { IsCompleted: false }; }
    }

    internal string Stage { get; private set; } = "尚未开始";
    internal string? CurrentEmail { get; private set; }
    internal int Total { get; private set; }
    internal int Completed { get; private set; }
    internal string? Result { get; private set; }
    internal string? Error { get; private set; }

    internal object View()
    {
        lock (gate)
        {
            return new
            {
                running = current is { IsCompleted: false },
                stage = Stage,
                currentEmail = CurrentEmail,
                total = Total,
                completed = Completed,
                result = Result,
                error = Error,
                log = log.ToArray(),
            };
        }
    }

    private void Report(string stage)
    {
        Stage = stage;
        Append(stage);
    }

    private void Append(string line)
    {
        lock (gate)
        {
            log.Enqueue(DateTimeOffset.Now.ToString("HH:mm:ss") + "  " + line);
            while (log.Count > 400) log.Dequeue();
        }
    }

    /// <summary>启动一批注册。已在运行时抛错，避免两批同时开 Chrome。</summary>
    internal void Start(RegistrationConfig config)
    {
        lock (gate)
        {
            if (current is { IsCompleted: false }) throw new InvalidOperationException("注册正在进行中。");
            Total = config.AccountCount;
            Completed = 0;
            Result = null;
            Error = null;
            CurrentEmail = null;
            log.Clear();
            cancellation?.Dispose();
            cancellation = new CancellationTokenSource();
            CancellationToken token = cancellation.Token;
            current = Task.Run(() => RunAsync(config, token), token);
        }
    }

    internal void Cancel()
    {
        lock (gate) cancellation?.Cancel();
    }

    private async Task RunAsync(RegistrationConfig config, CancellationToken token)
    {
        try
        {
            Report($"开始注册 · 共 {config.AccountCount} 个账号");
            using HttpClient mailHttp = TempMailHttp.CreateClient(TimeSpan.FromSeconds(40));
            using var penHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
            var mail = new TempMailClient(mailHttp, config);

            IReadOnlyList<string>? candidates = null;
            if (config.RandomDomain)
            {
                Report("正在获取邮箱后缀候选");
                IReadOnlyList<string> found = await mail.LoadDomainsAsync(token);
                candidates = found.Count > 0 ? found : new[] { config.Domain ?? "" }.Where(d => d.Length > 0).ToArray();
                if (candidates.Count == 0) throw new InvalidOperationException("临时邮箱服务没有返回可用的邮箱后缀。");
            }

            var archived = new List<string>();
            for (int index = 1; index <= config.AccountCount; index++)
            {
                token.ThrowIfCancellationRequested();
                string name = RegistrationPage.GenerateDisplayName();
                string password = RegistrationPage.GeneratePassword();
                Append($"开始注册第 {index}/{config.AccountCount} 个账号。");
                archived.Add(await RegisterOneAsync(config, candidates, mail, penHttp, index, config.AccountCount, name, password, token));
                Completed++;
                Append($"第 {index}/{config.AccountCount} 个账号已保存。");
            }

            Stage = config.AccountCount == 1 ? "注册完成" : $"批量注册完成（{Completed}/{config.AccountCount}）";
            Result = VerifyArchived(archived);
            Append(Result);
        }
        catch (OperationCanceledException)
        {
            Stage = "已取消";
            Result = $"注册流程已取消，已保存 {Completed} 个账号。";
            Append(Result!);
        }
        catch (Exception e)
        {
            Stage = "操作失败";
            Error = Completed > 0 ? $"后续账号注册中止，前面 {Completed} 个账号已经保存。{e.Message}" : e.Message;
            Append("失败：" + e.Message);
        }
    }

    /// <summary>
    /// 收尾自检：把账号库重新读一遍，确认这批账号真的落在库里。
    /// 只信 ImportSession 的返回值时，出了问题日志照样显示「已保存」，界面上却看不到。
    /// </summary>
    private string VerifyArchived(IReadOnlyCollection<string> emails)
    {
        if (emails.Count == 0) return "本次没有保存账号。";
        Catalog library;
        try
        {
            library = ReadLibrary();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Append("读取账号库失败，未能核对入库结果：" + e.Message);
            return $"已提交保存 {emails.Count} 个账号，但账号库读取失败，请稍后重试。";
        }
        int missing = emails.Count(email =>
            !library.Slots.Any(slot => StringComparer.OrdinalIgnoreCase.Equals(slot.Email, email)));
        if (missing == 0) return $"本次已保存 {emails.Count} 个账号，账号库现有 {library.Slots.Count} 个。";
        Append($"账号库核对：{missing}/{emails.Count} 个账号缺失。");
        return $"本次提交 {emails.Count} 个账号，其中 {missing} 个没有出现在账号库里，请检查 profiles.json。";
    }

    /// <summary>
    /// 账号库的写锁是排他的，界面恰好在这一刻刷新账号列表时会撞上；退几步重试比直接报错好。
    /// </summary>
    private Catalog ReadLibrary()
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return store.Read(); }
            catch (IOException) when (attempt < 4) { Thread.Sleep(150); }
        }
    }

    private async Task<string> RegisterOneAsync(RegistrationConfig config, IReadOnlyList<string>? candidates, TempMailClient mail,
        HttpClient penHttp, int index, int total, string registrationName, string registrationPassword, CancellationToken token)
    {
        void Progress(string value) => Report(total > 1 ? $"第 {index}/{total} 个账号：{value}" : value);

        RegistrationConfig accountConfig = config;
        if (config.RandomDomain && candidates != null)
        {
            string selected = candidates[RandomNumberGenerator.GetInt32(candidates.Count)];
            accountConfig = config with { Domain = selected };
            Append($"第 {index}/{total} 个账号随机使用邮箱后缀：{selected}");
        }

        Progress("正在创建临时邮箱");
        TempMailbox mailbox = await mail.CreateMailboxAsync(accountConfig.Domain!, token);
        CurrentEmail = mailbox.Address;
        Append("邮箱已创建：" + mailbox.Address);

        var auth = new PenDeviceAuth(penHttp);
        Progress("正在申请 Pen 设备登录码");
        DeviceAuthorization device = await auth.StartAsync(token);
        Append(config.Headless ? "设备码已创建，正在后台启动 Chrome。" : "设备码已创建，正在打开 Chrome。");

        var chrome = new ChromeCdpClient();
        try
        {
            await chrome.StartAsync(device.VerificationUri, config.Headless, token);
            await chrome.WaitForEmailAsync(token);
            HashSet<string> known = (await mail.GetMessagesAsync(mailbox, token))
                .Select(TempMailClient.MessageKey).ToHashSet(StringComparer.Ordinal);
            await chrome.SubmitEmailAsync(mailbox.Address, token);

            Progress("正在等待登录邮件");
            TempMailMessage loginMessage;
            try
            {
                loginMessage = await mail.WaitForLoginMessageAsync(mailbox, TimeSpan.FromMinutes(5), Progress, token, known);
            }
            catch (TimeoutException timeout)
            {
                throw new TimeoutException(timeout.Message + await chrome.PageStatusAsync(token), timeout);
            }

            Append("已收到登录邮件，正在确认登录方式。");
            VerificationCodeResult codeResult = VerificationCodeResult.Expired;
            bool signedInByLink = false;
            string? loginLink = TempMailClient.ExtractLoginLink(
                loginMessage.Subject + "\n" + loginMessage.Sender + "\n" + loginMessage.Content);
            if (loginLink != null)
            {
                Progress("正在打开邮件中的登录链接");
                try
                {
                    await chrome.OpenLoginLinkAsync(new Uri(loginLink), token);
                    Append("已在 Chrome 中打开登录链接。");
                    codeResult = await chrome.WaitForLoginLinkResultAsync(token);
                    signedInByLink = codeResult != VerificationCodeResult.Expired;
                    Append(signedInByLink ? "登录链接已生效。" : "登录链接已失效，改用邮件验证码。");
                }
                catch (TimeoutException timeout)
                {
                    Append(timeout.Message);
                    Append("登录链接没有继续，改用邮件验证码。");
                }
            }
            else Append("登录邮件里没有可用的登录链接，改用邮件验证码。");

            if (!signedInByLink)
            {
                Progress("正在切换到验证码输入");
                await chrome.WaitForCodeAsync(token, Progress);
                for (int attempt = 1; attempt <= 3 && codeResult == VerificationCodeResult.Expired; attempt++)
                {
                    string? code = attempt == 1 ? TempMailClient.ExtractVerificationCode(loginMessage) : null;
                    if (code == null)
                    {
                        Progress(attempt == 1 ? "正在请求邮件验证码" : $"正在请求第 {attempt} 个新验证码");
                        await chrome.RequestNewCodeAsync(token);
                        code = await mail.WaitForCodeAsync(mailbox, TimeSpan.FromMinutes(5), Progress, token, known);
                    }
                    Append($"使用第 {attempt} 个验证码填写 Chrome 页面。");
                    await chrome.SubmitCodeAsync(code, token);
                    Progress("正在确认验证码结果");
                    codeResult = await chrome.WaitForCodeResultAsync(token);
                }
                if (codeResult == VerificationCodeResult.Expired)
                    throw new InvalidOperationException("登录链接和连续三次验证码都没有通过，请重新开始注册。");
            }

            bool needsProfile = codeResult == VerificationCodeResult.ProfileRequired;
            bool profileSubmitted = false;
            if (needsProfile)
            {
                Progress("正在复检账号创建页面");
                needsProfile = await chrome.ConfirmProfileRequirementAsync(token);
                if (!needsProfile) Append("复检确认账号已创建，直接进入设备授权确认。");
            }
            if (needsProfile)
            {
                Progress("正在填写姓名并设置账号密码");
                profileSubmitted = await chrome.SubmitProfileAsync(registrationName, registrationPassword, token);
                Append(profileSubmitted ? "姓名和账号密码已提交。" : "资料填写期间账号已自动创建，继续设备授权确认。");
            }

            Progress("账号已创建，正在返回设备授权页");
            string authorization = await chrome.CompleteDeviceAuthorizationAsync(device.VerificationUri, token);
            Append(authorization);

            Progress("设备授权页已确认，正在获取 Pen 会话");
            PenSession session = await auth.PollTokenAsync(device, Progress, token);
            Append("Pen 设备授权成功，已取得桌面会话。");

            Progress("正在保存 Pen 会话与账号记录");
            bool keptCurrent = penRunning();
            Slot slot = store.ImportSession(session.Email, session.SessionToken, profileSubmitted ? registrationPassword : null);
            CurrentEmail = session.Email;
            Result = $"账号 {slot.Name} 已保存。";
            Append(keptCurrent ? "账号已归档；当前运行中的 Pen 会话保持不变。" : "账号会话已写入并归档。");
            return slot.Email ?? session.Email;
        }
        finally
        {
            await chrome.DisposeAsync();
        }
    }
}