using System.Diagnostics;

namespace PenAccounts;

/// <summary>
/// 页面构造耗时自检：量化侧栏每个页面首次创建需要多久。
/// 运行：PenAccountSwitcher.exe --page-timing &lt;报告路径&gt;
/// </summary>
internal static class PageTiming
{
    internal static int Run(string report)
    {
        var logs = new List<string>();
        var temp = Directory.CreateTempSubdirectory("pendev-pages-");
        try
        {
            var store = new ProfileStore(temp.CreateSubdirectory("profile").FullName, () => false);
            string mcpSettings = Path.Combine(temp.FullName, "mcp.json");
            string gatewaySettings = Path.Combine(temp.FullName, "gateway.json");
            long total = 0;
            total += Measure(logs, "McpPage", () => new McpPage(
                () => new LocalMcpConfig("fixture", "{\"name\":\"pencil\"}", null), _ => { }, mcpSettings), page => ((McpPage)page).LoadContent());
            total += Measure(logs, "GatewayPage", () => new GatewayPage(_ => { }, gatewaySettings, mcpSettings));
            total += Measure(logs, "SettingsPage", () => new SettingsPage());
            total += Measure(logs, "RegistrationPage", () => new RegistrationPage(store, () => false, () => { }));
            total += Measure(logs, "McpPage(第2次)", () => new McpPage(
                () => new LocalMcpConfig("fixture", "{\"name\":\"pencil\"}", null), _ => { }, mcpSettings));
            total += Measure(logs, "GatewayPage(第2次)", () => new GatewayPage(_ => { }, gatewaySettings, mcpSettings));
            var formWatch = Stopwatch.StartNew();
            using (var form = new SwitcherForm(store, () => false, () => { }, windowPlacementFile: Path.Combine(temp.FullName, "window.json"),
                mcpProxySettingsFile: mcpSettings, accountPoolSettingsFile: Path.Combine(temp.FullName, "pool.json"), closeToTray: false))
            {
                Application.DoEvents();
            }
            formWatch.Stop();
            logs.Add($"SwitcherForm 构造（含四页）{formWatch.ElapsedMilliseconds,5} ms");

            var primitives = Stopwatch.StartNew();
            for (int i = 0; i < 10; i++) using (var box = new ProductTextBox()) { }
            logs.Add($"ProductTextBox x10     {primitives.ElapsedMilliseconds,5} ms");
            primitives.Restart();
            using (var scroll = new ProductScrollTextBox("probe")) { }
            logs.Add($"ProductScrollTextBox   {primitives.ElapsedMilliseconds,5} ms");
            primitives.Restart();
            using (var frame = new InputFrame(new ProductTextBox())) { }
            logs.Add($"InputFrame             {primitives.ElapsedMilliseconds,5} ms");
            primitives.Restart();
            using (var combo = new ProductComboBox()) { combo.UpdateDropDownWidth(); }
            logs.Add($"ProductComboBox        {primitives.ElapsedMilliseconds,5} ms");
            primitives.Restart();
            using (var button = new ActionButton("x", "copy")) { }
            logs.Add($"ActionButton           {primitives.ElapsedMilliseconds,5} ms");
            primitives.Restart();
            for (int i = 0; i < 50; i++) _ = Look.Font(9.25f);
            logs.Add($"Look.Font x50          {primitives.ElapsedMilliseconds,5} ms");

            logs.Add($"TOTAL {total} ms（惰性加载时这笔时间全部落在第一次点击上）");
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

    private static long Measure(List<string> logs, string name, Func<WorkspacePage> factory, Action<WorkspacePage>? extra = null)
    {
        var watch = Stopwatch.StartNew();
        using var page = factory();
        extra?.Invoke(page);
        watch.Stop();
        logs.Add($"{name,-16} {watch.ElapsedMilliseconds,5} ms   (其中布局 {WorkspacePage.LastLayoutMilliseconds} ms)");
        return watch.ElapsedMilliseconds;
    }
}
