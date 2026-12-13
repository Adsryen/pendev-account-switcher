using System.Security.Cryptography;

namespace PenAccounts;

internal sealed class RegistrationPage : WorkspacePage
{
    private readonly ProfileStore store;
    private readonly Func<bool> penRunning;
    private readonly Action completed;
    private readonly ProductTextBox apiBase = Field("临时邮箱 API 地址"), adminKey = Field("管理员密钥（可留空）", true),
        sitePassword = Field("站点密码（可留空）", true), currentEmail = Field("等待创建邮箱"),
        displayName = Field("注册显示名称"), accountPassword = Field("注册账号密码", true);
    private readonly ProductScrollTextBox log = new("注册日志") { Height = 116, Dock = DockStyle.Top, BackColor = Look.Code, ForeColor = Look.Ink, Font = Look.Font(8.75f) };
    private readonly ProductComboBox domains = new() { DropDownStyle = ComboBoxStyle.DropDown, Dock = DockStyle.Top, AccessibleName = "邮箱域名" };
    private readonly CheckBox randomDomain = new() {
        AutoSize = true, Text = "每次注册随机使用一个邮箱后缀", AccessibleName = "随机邮箱后缀", Margin = new Padding(0, 2, 0, 0) };
    private readonly ProductToggle headless = new() { Text = "无头运行 Chrome（后台自动完成注册）", AccessibleName = "无头 Chrome", Margin = new Padding(0, 2, 0, 0), Checked = true };
    private readonly ProductStepper accountCount = new() { Minimum = 1, Maximum = 20, Value = 1, AccessibleName = "注册账号数量" };
    private readonly Label mailHint = Caption("填写兼容 cloudflare_temp_email 的部署地址，密钥会由 Windows 当前用户加密保存。"),
        stage = Caption("尚未开始", 10, true), result = Caption("完成后将会话和登录密码加入账号库；Pen 已关闭时会直接成为当前会话。"),
        chromeHint = Caption("使用本机 Chrome 与独立临时配置。"),
        emailLabel = Caption("当前邮箱", 8.5f, true);
    private readonly ActionButton refresh = Action("检测域名", "refresh", 108), save = Action("保存配置", "save", 108),
        start = Action("开始注册", "register", 116, true), cancel = Action("取消", "close", 86),
        generatePassword = Action("重新生成", "refresh", 104), copyPassword = Action("复制密码", "copy", 104), showPassword = Action("显示", "appearance", 80);
    private CancellationTokenSource? cancellation;
    private ChromeCdpClient? chrome;
    internal bool NeedsShutdown => cancellation != null;
    internal bool RegistrationRunning => cancellation != null;

    internal RegistrationPage(ProfileStore store, Func<bool> penRunning, Action completed)
        : base("自动注册", "使用可配置的临时邮箱和 Chrome，批量完成 pen.dev 设备登录并逐个归档账号。")
    {
        this.store = store; this.penRunning = penRunning; this.completed = completed;
        var mail = Section("临时邮箱", "mail", "Temp");
        Append(mail, mailHint, 10);
        Append(mail, Labeled("API 地址", apiBase), 8);
        var secrets = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        secrets.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); secrets.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var admin = Labeled("管理员密钥", adminKey); var site = Labeled("站点密码", sitePassword);
        admin.Margin = new Padding(0, 0, 8, 0); site.Margin = Padding.Empty; secrets.Controls.Add(admin, 0, 0); secrets.Controls.Add(site, 1, 0);
        Append(mail, secrets, 8);
        Append(mail, Labeled("邮箱后缀候选", domains), 5);
        Append(mail, randomDomain, 8);
        Append(mail, Row(refresh, save), 4);

        var browser = Section("Chrome 注册", "register", "批量");
        Append(browser, chromeHint, 6);
        var options = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72)); options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        headless.Dock = DockStyle.Top; headless.Margin = new Padding(0, 10, 8, 0);
        var countPanel = Labeled("注册账号数量", accountCount); countPanel.Margin = Padding.Empty;
        options.Controls.Add(headless, 0, 0); options.Controls.Add(countPanel, 1, 0); Append(browser, options, 8);
        Append(browser, emailLabel, 3); currentEmail.ReadOnly = true; Append(browser, Frame(currentEmail), 8);
        var account = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        account.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45)); account.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        var namePanel = Labeled("显示名称", displayName); var passwordPanel = Labeled("账号密码", accountPassword);
        namePanel.Margin = new Padding(0, 0, 8, 0); passwordPanel.Margin = Padding.Empty; account.Controls.Add(namePanel, 0, 0); account.Controls.Add(passwordPanel, 1, 0);
        Append(browser, account, 6); Append(browser, Row(generatePassword, copyPassword, showPassword), 8);
        Append(browser, stage, 8); cancel.Enabled = false; Append(browser, Row(start, cancel), 4);

        var finish = Section("过程与完成", "check", "自动归档");
        Append(finish, result, 8);
        var logFrame = Frame(log); logFrame.Height = 130; Append(finish, logFrame, 4);
        refresh.Click += async (_, _) => await RefreshDomains();
        save.Click += (_, _) => SaveSettings(true);
        start.Click += async (_, _) => await Register();
        cancel.Click += (_, _) => cancellation?.Cancel();
        generatePassword.Click += (_, _) => accountPassword.Text = GeneratePassword();
        copyPassword.Click += (_, _) => { Clipboard.SetText(accountPassword.Text); stage.Text = "账号密码已复制"; };
        showPassword.Click += (_, _) => { accountPassword.UseSystemPasswordChar = !accountPassword.UseSystemPasswordChar; showPassword.Text = accountPassword.UseSystemPasswordChar ? "显示" : "隐藏"; };
        headless.CheckedChanged += (_, _) => UpdateChromeHint();
        accountPassword.MaxLength = 256;
        displayName.Text = GenerateDisplayName(); accountPassword.Text = GeneratePassword();
        LoadSettings(); FinishLayout();
    }

    internal async Task Shutdown()
    {
        cancellation?.Cancel();
        if (chrome != null) { await chrome.DisposeAsync(); chrome = null; }
    }

    private void LoadSettings()
    {
        try
        {
            var config = RegistrationSettings.Load();
            apiBase.Text = config.ApiBase; adminKey.Text = config.AdminKey ?? ""; sitePassword.Text = config.SitePassword ?? "";
            if (config.Domain != null) { domains.Items.Add(config.Domain); domains.Text = config.Domain; }
            randomDomain.Checked = config.RandomDomain;
            headless.Checked = config.Headless;
            accountCount.Value = Math.Clamp(config.AccountCount, accountCount.Minimum, accountCount.Maximum);
            UpdateChromeHint();
        }
        catch (Exception e) { AppendLog("配置读取失败：" + e.Message); }
    }

    private RegistrationConfig CurrentConfig() => new(apiBase.Text, domains.Text, adminKey.Text, sitePassword.Text,
        randomDomain.Checked, headless.Checked, accountCount.Value);

    private void UpdateChromeHint() => chromeHint.Text = headless.Checked
        ? "Chrome 将在后台无头运行，注册过程由程序自动完成。"
        : "Chrome 窗口保持可见，可随时接管注册页面。";
    private RegistrationConfig SaveSettings(bool showStatus)
    {
        var config = RegistrationSettings.Normalize(CurrentConfig());
        RegistrationSettings.Save(config);
        if (showStatus) { stage.Text = "临时邮箱配置已保存"; AppendLog("已保存临时邮箱 API、域名和加密凭据。"); }
        return config;
    }

    private async Task RefreshDomains()
    {
        try
        {
            SetBusy(true, false); stage.Text = "正在检测临时邮箱域名…";
            var config = RegistrationSettings.Normalize(CurrentConfig() with { Domain = null });
            using var http = TempMailHttp.CreateClient(TimeSpan.FromSeconds(30));
            var found = await new TempMailClient(http, config).LoadDomainsAsync(CancellationToken.None);
            ReplaceDomains(found, domains.Text);
            if (found.Count > 0 && string.IsNullOrWhiteSpace(domains.Text)) domains.SelectedIndex = 0;
            stage.Text = found.Count > 0 ? $"检测到 {found.Count} 个可用域名" : "接口没有返回可用域名";
            AppendLog(stage.Text);
        }
        catch (Exception e) { ShowError(e); }
        finally { SetBusy(false, false); }
    }

    private async Task Register()
    {
        if (cancellation != null) return;
        int completedCount = 0;
        try
        {
            var config = SaveSettings(false);
            if (!config.RandomDomain && string.IsNullOrWhiteSpace(config.Domain)) throw new ArgumentException("请选择或填写邮箱域名。");
            cancellation = new CancellationTokenSource(); SetBusy(true, true); log.Clear(); currentEmail.Text = "正在创建…";
            using var mailHttp = TempMailHttp.CreateClient(TimeSpan.FromSeconds(40));
            using var penHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
            var mail = new TempMailClient(mailHttp, config);
            IReadOnlyList<string>? candidates = null;
            if (config.RandomDomain)
            {
                SetStage("正在获取邮箱后缀候选");
                var found = await mail.LoadDomainsAsync(cancellation.Token);
                candidates = found.Count > 0 ? found : DomainCandidates(config.Domain);
                if (candidates.Count == 0) throw new InvalidOperationException("临时邮箱服务没有返回可用的邮箱后缀。");
                ReplaceDomains(candidates, domains.Text);
            }
            for (int index = 1; index <= config.AccountCount; index++)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (index > 1)
                {
                    displayName.Text = GenerateDisplayName();
                    accountPassword.Text = GeneratePassword();
                }
                string registrationName = displayName.Text.Trim();
                string registrationPassword = accountPassword.Text;
                ValidateCredentials(registrationName, registrationPassword);
                AppendLog($"开始注册第 {index}/{config.AccountCount} 个账号。");
                await RegisterOneAsync(config, candidates, mail, penHttp, index, config.AccountCount, registrationName, registrationPassword, cancellation.Token);
                completedCount++;
                completed();
                AppendLog($"第 {index}/{config.AccountCount} 个账号已保存。");
            }
            stage.Text = config.AccountCount == 1 ? "注册完成" : $"批量注册完成（{completedCount}/{config.AccountCount}）";
            result.Text = $"本次已保存 {completedCount} 个账号，可在账号库中快速切换。";
            AppendLog($"批量注册完成，共保存 {completedCount} 个账号。");
            PrepareNextCredentials();
        }
        catch (OperationCanceledException) { stage.Text = "已取消"; AppendLog($"注册流程已取消，已保存 {completedCount} 个账号。"); }
        catch (Exception e)
        {
            var detail = completedCount > 0 ? new InvalidOperationException($"后续账号注册中止，前面 {completedCount} 个账号已经保存。{e.Message}", e) : e;
            ShowError(detail);
        }
        finally
        {
            if (chrome != null) { await chrome.DisposeAsync(); chrome = null; }
            cancellation?.Dispose(); cancellation = null; SetBusy(false, true);
        }
    }

    private async Task RegisterOneAsync(RegistrationConfig config, IReadOnlyList<string>? candidates, TempMailClient mail, HttpClient penHttp,
        int index, int total, string registrationName, string registrationPassword, CancellationToken cancellationToken)
    {
        void Progress(string value) => SetStage(total > 1 ? $"第 {index}/{total} 个账号：{value}" : value);
        var accountConfig = config;
        if (config.RandomDomain)
        {
            string selected = candidates![RandomNumberGenerator.GetInt32(candidates.Count)];
            ReplaceDomains(candidates, selected);
            accountConfig = config with { Domain = selected };
            AppendLog($"第 {index}/{total} 个账号随机使用邮箱后缀：{selected}");
        }
        Progress("正在创建临时邮箱");
        var mailbox = await mail.CreateMailboxAsync(accountConfig.Domain!, cancellationToken);
        currentEmail.Text = mailbox.Address; AppendLog("邮箱已创建：" + mailbox.Address);

        var auth = new PenDeviceAuth(penHttp);
        Progress("正在申请 Pen 设备登录码");
        var device = await auth.StartAsync(cancellationToken);
        AppendLog(config.Headless ? "设备码已创建，正在后台启动 Chrome。" : "设备码已创建，正在打开 Chrome。");
        chrome = new ChromeCdpClient();
        try
        {
            await chrome.StartAsync(device.VerificationUri, config.Headless, cancellationToken);
            await chrome.WaitForEmailAsync(cancellationToken);
            var knownMessages = (await mail.GetMessagesAsync(mailbox, cancellationToken))
                .Select(TempMailClient.MessageKey).ToHashSet(StringComparer.Ordinal);
            await chrome.SubmitEmailAsync(mailbox.Address, cancellationToken);
            Progress("正在等待登录邮件");
            TempMailMessage loginMessage;
            try
            {
                loginMessage = await mail.WaitForLoginMessageAsync(mailbox, TimeSpan.FromMinutes(5), Progress, cancellationToken, knownMessages);
            }
            catch (TimeoutException timeout)
            {
                // 附上页面现场：到底是没发出去、卡在发送中，还是地址被重置了，一看就知道。
                throw new TimeoutException(timeout.Message + await chrome.PageStatusAsync(cancellationToken), timeout);
            }
            AppendLog("已收到登录邮件，正在确认登录方式。");
            VerificationCodeResult codeResult = VerificationCodeResult.Expired;
            bool signedInByLink = false;
            string? loginLink = TempMailClient.ExtractLoginLink(loginMessage.Subject + "\n" + loginMessage.Sender + "\n" + loginMessage.Content);
            if (loginLink != null)
            {
                Progress("正在打开邮件中的登录链接");
                try
                {
                    await chrome.OpenLoginLinkAsync(new Uri(loginLink), cancellationToken);
                    AppendLog("已在 Chrome 中打开登录链接。");
                    codeResult = await chrome.WaitForLoginLinkResultAsync(cancellationToken);
                    signedInByLink = codeResult != VerificationCodeResult.Expired;
                    AppendLog(signedInByLink ? "登录链接已生效。" : "登录链接已失效，改用邮件验证码。");
                }
                catch (TimeoutException timeout)
                {
                    AppendLog(timeout.Message);
                    AppendLog("登录链接没有继续，改用邮件验证码。");
                }
            }
            else AppendLog("登录邮件里没有可用的登录链接，改用邮件验证码。");
            if (!signedInByLink)
            {
                Progress("正在切换到验证码输入");
                await chrome.WaitForCodeAsync(cancellationToken, Progress);
                for (int attempt = 1; attempt <= 3 && codeResult == VerificationCodeResult.Expired; attempt++)
                {
                    string? code = attempt == 1 ? TempMailClient.ExtractVerificationCode(loginMessage) : null;
                    if (code == null)
                    {
                        Progress(attempt == 1 ? "正在请求邮件验证码" : $"正在请求第 {attempt} 个新验证码");
                        await chrome.RequestNewCodeAsync(cancellationToken);
                        code = await mail.WaitForCodeAsync(mailbox, TimeSpan.FromMinutes(5), Progress, cancellationToken, knownMessages);
                    }
                    AppendLog($"使用第 {attempt} 个验证码填写 Chrome 页面。");
                    await chrome.SubmitCodeAsync(code, cancellationToken);
                    Progress("正在确认验证码结果");
                    codeResult = await chrome.WaitForCodeResultAsync(cancellationToken);
                }
                if (codeResult == VerificationCodeResult.Expired) throw new InvalidOperationException("登录链接和连续三次验证码都没有通过，请重新开始注册。");
            }
            bool needsProfile = codeResult == VerificationCodeResult.ProfileRequired;
            bool profileSubmitted = false;
            if (needsProfile)
            {
                Progress("正在复检账号创建页面");
                needsProfile = await chrome.ConfirmProfileRequirementAsync(cancellationToken);
                if (!needsProfile) AppendLog("复检确认账号已创建，直接进入设备授权确认。");
            }
            if (needsProfile)
            {
                Progress("正在填写姓名并设置账号密码");
                profileSubmitted = await chrome.SubmitProfileAsync(registrationName, registrationPassword, cancellationToken);
                AppendLog(profileSubmitted
                    ? "姓名和账号密码已提交。"
                    : "资料填写期间账号已自动创建，继续设备授权确认。");
            }
            Progress("账号已创建，正在返回设备授权页");
            string authorizationResult = await chrome.CompleteDeviceAuthorizationAsync(device.VerificationUri, cancellationToken);
            AppendLog(authorizationResult);
            Progress("设备授权页已确认，正在获取 Pen 会话");
            var session = await auth.PollTokenAsync(device, Progress, cancellationToken);
            AppendLog("Pen 设备授权成功，已取得桌面会话。");
            Progress("正在保存 Pen 会话与账号记录");
            bool keptCurrent = penRunning();
            var slot = store.ImportSession(session.Email, session.SessionToken, profileSubmitted ? registrationPassword : null);
            currentEmail.Text = session.Email; result.Text = $"账号 {slot.Name} 已保存，正在继续本次批量任务。";
            AppendLog(keptCurrent ? "账号已归档；当前运行中的 Pen 会话保持不变。" : "账号会话已写入并归档。");
        }
        finally
        {
            if (chrome != null) { await chrome.DisposeAsync(); chrome = null; }
        }
    }

    private static void ValidateCredentials(string registrationName, string registrationPassword)
    {
        if (registrationName.Length is < 1 or > 50) throw new ArgumentException("显示名称需要 1 至 50 个字符。");
        if (registrationPassword.Length is < 8 or > 256 || !registrationPassword.Any(char.IsUpper) ||
            !registrationPassword.Any(char.IsLower) || !registrationPassword.Any(char.IsDigit))
            throw new ArgumentException("账号密码至少 8 个字符，并包含大写字母、小写字母和数字。");
    }

    private void SetStage(string value) { if (InvokeRequired) BeginInvoke(() => SetStage(value)); else { stage.Text = value; AppendLog(value); } }
    private void AppendLog(string value)
    {
        if (InvokeRequired) { BeginInvoke(() => AppendLog(value)); return; }
        log.AppendText($"[{DateTime.Now:HH:mm:ss}] {value}{Environment.NewLine}");
        log.ScrollToEnd();
    }
    private void ShowError(Exception e) { stage.Text = "操作失败"; AppendLog(e.Message); MessageBox.Show(this, e.Message, "自动注册", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    private void SetBusy(bool value, bool registration)
    {
        refresh.Enabled = !value; save.Enabled = !value; start.Enabled = !value; cancel.Enabled = value && registration;
        apiBase.Enabled = !value; adminKey.Enabled = !value; sitePassword.Enabled = !value; domains.Enabled = !value; randomDomain.Enabled = !value;
        displayName.Enabled = !value; accountPassword.Enabled = !value; generatePassword.Enabled = !value; headless.Enabled = !value; accountCount.Enabled = !value;
        copyPassword.Enabled = accountPassword.TextLength > 0; showPassword.Enabled = accountPassword.TextLength > 0;
    }

    internal static string GeneratePassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnopqrstuvwxyz", digits = "23456789", all = upper + lower + digits;
        Span<char> password = stackalloc char[18];
        password[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        password[1] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        password[2] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        for (int i = 3; i < password.Length; i++) password[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
        for (int i = password.Length - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (password[i], password[j]) = (password[j], password[i]);
        }
        return new string(password);
    }

    internal static string GenerateDisplayName() => "Pen User " + Convert.ToHexString(RandomNumberGenerator.GetBytes(3));

    private IReadOnlyList<string> DomainCandidates(string? selected = null)
    {
        var values = domains.Items.Cast<object>().Select(item => domains.GetItemText(item))
            .Append(selected ?? domains.Text).Select(value => (value ?? "").Trim().TrimStart('@').Trim('.'))
            .Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return values;
    }

    private void ReplaceDomains(IEnumerable<string> values, string? selected)
    {
        var candidates = values.Select(value => value.Trim().TrimStart('@').Trim('.'))
            .Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        domains.BeginUpdate();
        try
        {
            domains.Items.Clear(); domains.Items.AddRange(candidates.Cast<object>().ToArray());
            domains.Text = selected ?? "";
        }
        finally { domains.EndUpdate(); }
        if (domains.IsHandleCreated) domains.UpdateDropDownWidth();
    }
    private void PrepareNextCredentials()
    {
        displayName.Text = GenerateDisplayName();
        accountPassword.Text = GeneratePassword();
        AppendLog("已为下一次注册生成新的显示名称和账号密码。");
    }

    private static ProductTextBox Field(string accessibleName, bool secret = false) => new() {
        Dock = DockStyle.Top, Height = 31, Font = Look.Font(9.25f),
        AccessibleName = accessibleName, UseSystemPasswordChar = secret };
    private static InputFrame Frame(Control field) => new(field) { Dock = DockStyle.Top };
    private TableLayoutPanel Labeled(string label, Control field)
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Margin = Padding.Empty };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); Append(panel, Caption(label, 8.5f, true), 4);
        Append(panel, field is TextBoxBase ? Frame(field) : field, 0); return panel;
    }
}
