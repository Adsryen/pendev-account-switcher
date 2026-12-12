namespace PenAccounts;

/// <summary>
/// 联调用的临时 WebDAV 服务：把 127.0.0.1 上的一个临时目录当远端。
/// 只在本地验证同步链路时使用，不监听外部地址，也不接触用户真实服务器。
/// 运行：PenAccountSwitcher.exe --dav-fixture
/// 就绪后把地址写进 %TEMP%\pendev-dav-fixture-url.txt，进程一直存活直到被杀掉。
/// </summary>
internal static class DavFixture
{
    internal static int Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "pendev-dav-" + Guid.NewGuid().ToString("N"));
        using var server = new LocalDavServer(root);
        string urlFile = Path.Combine(Path.GetTempPath(), "pendev-dav-fixture-url.txt");
        File.WriteAllText(urlFile, server.Url + Environment.NewLine + root);
        try
        {
            Thread.Sleep(Timeout.Infinite);
        }
        catch (ThreadInterruptedException)
        {
            // 正常退出
        }
        return 0;
    }
}