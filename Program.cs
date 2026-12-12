using System.Diagnostics;

namespace PenAccounts;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Length == 2 && args[0] == "--self-test") return Fixture.Run(args[1]);
        if (args.Length == 4 && args[0] == "--gateway-check") return GatewayCheck.Run(int.Parse(args[1]), int.Parse(args[2]), args[3]);
        if (args.Length == 2 && args[0] == "--page-timing") return PageTiming.Run(args[1]);
        if (args.Length == 2 && args[0] == "--layout-check") return LayoutCheck.Run(args[1]);
        if (args.Length == 2 && args[0] == "--warmup-check") return WarmupCheck.Run(args[1]);
        if (args.Length == 2 && args[0] == "--sync-check") return SyncCheck.Run(args[1]);
        try
        {
            using var instance = new Mutex(false, @"Local\PenDev.AccountSwitcher.UI.v1");
            bool acquired;
            try { acquired = instance.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) { MessageBox.Show("切换器已经打开。请使用现有窗口。", "Pen 账号切换器"); return 0; }
            Appearance.Load();
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pencil");
            Application.Run(new SwitcherForm(new ProfileStore(root, PenClient.IsRunning), PenClient.IsRunning, PenClient.Launch));
            return 0;
        }
        catch (Exception e) { MessageBox.Show(e.Message, "Pen 账号切换器", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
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
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)! })?.Dispose();
    }
}
