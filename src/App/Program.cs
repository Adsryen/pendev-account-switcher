using System.Diagnostics;

namespace PenAccounts;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        // 本地服务模式：只跑 loopback HTTP API，不开窗口，供 Flutter 前端调用。
        if (args.Length >= 1 && args[0] == "--serve")
        {
            int port = args.Length >= 2 && int.TryParse(args[1], out int parsed) ? parsed : PenService.DefaultPort;
            return PenService.RunAsync(port);
        }
        // 联调用的临时 WebDAV 夹具：把 127.0.0.1 上的临时目录当远端，
        // 只用于验证同步链路，不接触任何真实服务器。
        if (args.Length >= 1 && args[0] == "--dav-fixture") return DavFixture.Run();
        // 诊断与自检入口（内部工具，不对外）：--self-test / --sync-check 等会用到旧界面控件。
        if (args.Length == 2 && args[0] == "--self-test") return Fixture.Run(args[1]);
        if (args.Length == 4 && args[0] == "--gateway-check") return GatewayCheck.Run(int.Parse(args[1]), int.Parse(args[2]), args[3]);
        if (args.Length == 2 && args[0] == "--page-timing") return PageTiming.Run(args[1]);
        if (args.Length == 2 && args[0] == "--layout-check") return LayoutCheck.Run(args[1]);
        if (args.Length == 2 && args[0] == "--warmup-check") return WarmupCheck.Run(args[1]);
        if (args.Length == 2 && args[0] == "--sync-check") return SyncCheck.Run(args[1]);

        // 默认入口只认 Flutter 前端：安装包在 ui 子目录，便携包和本 exe 同层。
        string baseDir = AppContext.BaseDirectory;
        foreach (string candidate in new[] { Path.Combine(baseDir, "pen_accounts.exe"), Path.Combine(baseDir, "ui", "pen_accounts.exe") })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                Process.Start(new ProcessStartInfo(candidate) { WorkingDirectory = Path.GetDirectoryName(candidate)!, UseShellExecute = true });
                return 0;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
            {
                MessageBox.Show($"界面启动失败：{e.Message}。请重新安装。", "Pen 账号切换器", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        // 找不到前端就明确报错：旧界面已经不再随程序启动。
        MessageBox.Show("找不到 ui\\pen_accounts.exe，请重新安装 Pen 账号切换器。", "Pen 账号切换器", MessageBoxButtons.OK, MessageBoxIcon.Error);
        return 1;
    }
}

internal static class PenClient
{
    private static readonly int CurrentSession = GetSessionId();
    private static int GetSessionId() { using var process = Process.GetCurrentProcess(); return process.SessionId; }

    public static bool IsRunning()
    {
        var processes = Process.GetProcessesByName("Pen");
        try
        {
            foreach (var p in processes)
            {
                try { if (p.SessionId == CurrentSession) return true; }
                catch (InvalidOperationException) { /* Already exited. */ }
            }
            return false;
        }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    public static async Task<bool> CloseGracefully()
    {
        var processes = Process.GetProcessesByName("Pen");
        try
        {
            foreach (var p in processes)
            {
                try { if (p.SessionId == CurrentSession && p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow(); }
                catch (InvalidOperationException) { /* Process exited during enumeration. */ }
            }
        }
        finally { foreach (var p in processes) p.Dispose(); }
        var wait = Stopwatch.StartNew();
        while (IsRunning() && wait.Elapsed < TimeSpan.FromSeconds(15)) await Task.Delay(200);
        return !IsRunning();
    }

    public static void Launch()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Pen", "Pen.exe");
        if (!File.Exists(path))
        {
            using var picker = new OpenFileDialog { Title = "选择本机 Pen.exe", Filter = "Pen 桌面程序|Pen.exe", FileName = "Pen.exe" };
            if (picker.ShowDialog() != DialogResult.OK) return;
            path = picker.FileName;
        }
        if (!Path.GetFileName(path).Equals("Pen.exe", StringComparison.OrdinalIgnoreCase)) throw new IOException("请选择 Pen.exe。");
        StartPen(path);
    }

    /// <summary>
    /// 拉起 Pen。必须去掉 ELECTRON_RUN_AS_NODE：如果本程序是从 VS Code / DeepSeek Harness
    /// 这类 Electron 终端启动的，子进程会继承它，Pen 会以纯 Node 模式跑一行就退出。
    /// </summary>
    private static void StartPen(string path)
    {
        var info = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)! };
        info.Environment.Remove("ELECTRON_RUN_AS_NODE");
        Process.Start(info)?.Dispose();
    }

    /// <summary>
    /// 服务端自动切换后重新拉起 Pen：只认标准安装位置，找不到文件就返回原因，
    /// 不能在后台服务里弹文件选择框。
    /// </summary>
    public static bool TryLaunch(out string? error)
    {
        error = null;
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Pen", "Pen.exe");
        if (!File.Exists(path))
        {
            error = "找不到 Pen.exe，请手动打开 Pen。";
            return false;
        }
        try
        {
            StartPen(path);
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            error = e.Message;
            return false;
        }
    }
}
