using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace PenAccounts;

/// <summary>当前的安装形态：MSI 装进 Program Files，或者解压即用的便携包。</summary>
internal enum InstallKind { Installed, Portable }

/// <summary>
/// 「检查更新 + 自动更新」的状态机。
///
/// 安装版走 msiexec：下载 setup.msi，交给 Windows Installer 覆盖安装；
/// 便携版走解压替换：下载 portable.zip，解到临时目录，再由一个等待脚本在
/// 本进程退出后把文件铺回去并重新拉起界面。
///
/// 两种方式都得先让界面和服务退出，否则 exe 被占着覆盖不了；所以真正的覆盖
/// 交给后台脚本，本进程只负责关窗后退出。
/// </summary>
internal sealed class UpdateRunner
{
    private readonly object gate = new();
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(15) };
    private ReleaseInfo? latest;
    private string stage = "idle";
    private string message = "尚未检查更新。";
    private string? error;
    private int progress;
    private bool busy;

    internal InstallKind Kind { get; } = DetectKind();

    /// <summary>装进 Program Files、或者 MSI 写过自己那枚注册表键，就当安装版。</summary>
    internal static InstallKind DetectKind()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Adsryen\PenAccountSwitcher");
            if (key?.GetValue("FlutterUi") is int flag && flag == 1) return InstallKind.Installed;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        string dir = AppContext.BaseDirectory;
        foreach (string root in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        })
        {
            if (root.Length > 0 &&
                dir.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return InstallKind.Installed;
        }
        return InstallKind.Portable;
    }

    internal object View()
    {
        lock (gate)
        {
            return new
            {
                current = Updates.Current.ToString(),
                kind = Kind == InstallKind.Installed ? "installed" : "portable",
                latest = latest?.Version.ToString(),
                hasUpdate = latest != null && latest.Version > Updates.Current,
                portableUrl = latest?.Portable?.AbsoluteUri,
                installerUrl = latest?.Installer?.AbsoluteUri,
                releaseUrl = latest == null ? null : Updates.ReleasePage(latest.Version),
                stage,
                message,
                progress,
                error,
            };
        }
    }

    internal async Task<object> CheckAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (busy) return View();
            busy = true;
            stage = "checking";
            message = "正在检查 GitHub Releases…";
            error = null;
        }
        try
        {
            ReleaseInfo? release = await Updates.Check(cancellationToken).ConfigureAwait(false);
            lock (gate)
            {
                latest = release;
                stage = "idle";
                message = release == null
                    ? "仓库暂无公开的稳定发行版。"
                    : release.Version > Updates.Current
                        ? $"发现新版本 {release.Version}。"
                        : $"当前已是最新版本（v{Updates.Current}）。";
            }
        }
        catch (OperationCanceledException)
        {
            lock (gate) { stage = "failed"; error = "请求已取消或超时。"; message = error; }
        }
        catch (Exception e) when (e is HttpRequestException or InvalidDataException or JsonException or IOException)
        {
            lock (gate) { stage = "failed"; error = e.Message; message = "检查失败：" + e.Message; }
        }
        finally
        {
            lock (gate) busy = false;
        }
        return View();
    }

    /// <summary>开始下载并安装；立刻返回状态，真正的动作在后台跑。</summary>
    internal object Apply()
    {
        ReleaseInfo release;
        lock (gate)
        {
            if (busy) return View();
            if (latest == null) throw new InvalidOperationException("请先检查更新。");
            if (latest.Version <= Updates.Current) throw new InvalidOperationException("当前已经是最新版本。");
            Uri? target = Kind == InstallKind.Installed ? latest.Installer : latest.Portable;
            if (target == null)
                throw new InvalidOperationException(Kind == InstallKind.Installed
                    ? "这次发布没有提供 MSI 安装包，请到发行记录里手动下载。"
                    : "这次发布没有便携包，请到发行记录里手动下载。");
            release = latest;
            busy = true;
            stage = "downloading";
            progress = 0;
            error = null;
            message = "正在下载 " + Path.GetFileName(target.AbsolutePath) + "…";
        }
        _ = Task.Run(() => RunAsync(release, CancellationToken.None));
        return View();
    }

    private async Task RunAsync(ReleaseInfo release, CancellationToken cancellationToken)
    {
        try
        {
            Uri target = Kind == InstallKind.Installed ? release.Installer! : release.Portable!;
            string work = Path.Combine(Path.GetTempPath(), "pendev-update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            string package = Path.Combine(work, Path.GetFileName(target.AbsolutePath));
            await DownloadAsync(target, package, cancellationToken).ConfigureAwait(false);

            lock (gate)
            {
                stage = "installing";
                message = Kind == InstallKind.Installed ? "正在启动 Windows Installer…" : "正在替换程序文件…";
            }

            if (Kind == InstallKind.Installed) LaunchInstaller(package);
            else LaunchPortableUpdate(package, work);

            lock (gate) message = "更新已就绪，程序即将重启。";

            // 先关界面再退出自己：脚本等这两个进程都消失后才动文件。
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(1.2)).ConfigureAwait(false);
                CloseInterface();
                Environment.Exit(0);
            });
        }
        catch (Exception e)
        {
            lock (gate)
            {
                stage = "failed";
                busy = false;
                error = e.GetBaseException().Message;
                message = "更新失败：" + error;
            }
        }
    }

    private async Task DownloadAsync(Uri uri, string destination, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? 0;
        await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long received = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            received += read;
            if (total <= 0) continue;
            lock (gate) progress = (int)Math.Clamp(received * 100 / total, 0, 100);
        }
        lock (gate) progress = 100;
    }

    /// <summary>安装版：把 MSI 交给 msiexec，装完再把界面拉起来。</summary>
    private void LaunchInstaller(string package)
    {
        string app = Path.Combine(AppContext.BaseDirectory, "ui", "pen_accounts.exe");
        if (!File.Exists(app)) app = Path.Combine(AppContext.BaseDirectory, "pen_accounts.exe");
        string script = WriteScript("""
            param([string]$Config)
            $c = Get-Content -LiteralPath $Config -Raw | ConvertFrom-Json
            $deadline = (Get-Date).AddSeconds(120)
            while ((Get-Date) -lt $deadline -and ($c.Pids | Where-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue })) { Start-Sleep -Milliseconds 400 }
            Start-Sleep -Milliseconds 800
            # Passive MSI upgrade: shows progress, closes the running copy itself.
            Start-Process -FilePath 'msiexec.exe' -ArgumentList '/i', ('"' + $c.Package + '"'), '/passive', '/norestart' -Wait
            if (Test-Path -LiteralPath $c.App) { Start-Process -FilePath $c.App }
            Remove-Item -LiteralPath (Split-Path -Parent $c.Package) -Recurse -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
            """);
        StartScript(script, new Dictionary<string, object?>
        {
            ["Package"] = package,
            ["App"] = app,
            ["Pids"] = InterfaceProcessIds(),
        });
    }

    /// <summary>便携版：解压到临时目录，退出后由脚本把文件铺回程序目录再启动。</summary>
    private void LaunchPortableUpdate(string package, string work)
    {
        string staging = Path.Combine(work, "staging");
        ZipFile.ExtractToDirectory(package, staging, true);
        string source = File.Exists(Path.Combine(staging, "pen_accounts.exe"))
            ? staging
            : Directory.EnumerateFiles(staging, "pen_accounts.exe", SearchOption.AllDirectories)
                .Select(Path.GetDirectoryName)
                .FirstOrDefault(path => path != null)
              ?? throw new InvalidDataException("更新包里找不到 pen_accounts.exe。");
        string target = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        string app = Path.Combine(target, "pen_accounts.exe");
        string script = WriteScript("""
            param([string]$Config)
            $c = Get-Content -LiteralPath $Config -Raw | ConvertFrom-Json
            $deadline = (Get-Date).AddSeconds(120)
            while ((Get-Date) -lt $deadline -and ($c.Pids | Where-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue })) { Start-Sleep -Milliseconds 400 }
            Start-Sleep -Milliseconds 800
            # Copy-only, no purge: anything the user put here stays.
            robocopy $c.Source $c.Target /E /NFL /NDL /NJH /NJS /NP /R:3 /W:1 | Out-Null
            if (Test-Path -LiteralPath $c.App) { Start-Process -FilePath $c.App }
            Remove-Item -LiteralPath (Split-Path -Parent $c.Source) -Recurse -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
            """);
        StartScript(script, new Dictionary<string, object?>
        {
            ["Source"] = source,
            ["Target"] = target,
            ["App"] = app,
            ["Pids"] = InterfaceProcessIds(),
        });
    }

    private static string WriteScript(string body)
    {
        string script = Path.Combine(Path.GetTempPath(), "pendev-update-" + Guid.NewGuid().ToString("N") + ".ps1");
        // 必须带 BOM：Windows PowerShell 5.1 读无 BOM 的脚本会按系统 ANSI 解码，
        // 中文路径/注释会把换行吞掉，后面的命令就整行被当成注释，更新静默失效。
        File.WriteAllText(script, body, new UTF8Encoding(true));
        return script;
    }

    /// <summary>参数走一个临时 JSON：路径里的空格和逗号不用再操心命令行拆分。</summary>
    private static void StartScript(string script, Dictionary<string, object?> values)
    {
        string config = Path.ChangeExtension(script, ".json");
        File.WriteAllText(config, JsonSerializer.Serialize(values), new UTF8Encoding(true));
        var info = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (string argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", script, "-Config", config })
            info.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(info) ?? throw new IOException("无法启动更新脚本。");
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new IOException("无法启动更新脚本：" + e.Message, e);
        }
    }

    /// <summary>界面进程（可能不止一个），更新脚本要等它们和本进程一起退出。</summary>
    private static int[] InterfaceProcessIds()
    {
        var ids = new List<int> { Environment.ProcessId };
        foreach (var process in Process.GetProcessesByName("pen_accounts"))
        {
            try { ids.Add(process.Id); }
            finally { process.Dispose(); }
        }
        return ids.Distinct().ToArray();
    }

    private static void CloseInterface()
    {
        foreach (var process in Process.GetProcessesByName("pen_accounts"))
        {
            try
            {
                if (process.MainWindowHandle != IntPtr.Zero) process.CloseMainWindow();
            }
            catch (InvalidOperationException) { }
            finally { process.Dispose(); }
        }
    }
}
