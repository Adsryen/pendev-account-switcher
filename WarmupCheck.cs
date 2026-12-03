using System.Diagnostics;

namespace PenAccounts;

/// <summary>
/// "零运行时构建"自检：页面、控件、句柄、首帧内容都在构造期做完，
/// 这里量化构造耗时与每次切页的耗时，确认切换只改可见性。
/// 运行：PenAccountSwitcher.exe --warmup-check &lt;报告路径&gt;
/// </summary>
internal static class WarmupCheck
{
    internal static int Run(string report)
    {
        var logs = new List<string>();
        var temp = Directory.CreateTempSubdirectory("pendev-warmup-");
        try
        {
            var store = new ProfileStore(temp.CreateSubdirectory("profile").FullName, () => false);
            var build = Stopwatch.StartNew();
            using var form = new SwitcherForm(store, () => false, () => { },
                windowPlacementFile: Path.Combine(temp.FullName, "window.json"),
                mcpProxySettingsFile: Path.Combine(temp.FullName, "mcp.json"), gatewaySettingsFile: Path.Combine(temp.FullName, "gateway.json"),
                accountPoolSettingsFile: Path.Combine(temp.FullName, "pool.json"),
                closeToTray: false);
            build.Stop();
            logs.Add($"构造（四页 + 首帧卡片 + 句柄）{build.ElapsedMilliseconds,5} ms");

            form.Opacity = 0;
            form.ShowInTaskbar = false;
            form.Show();
            Application.DoEvents();

            string[] views = ["MCP", "模拟网关", "自动注册", "设置与关于", "账号库"];
            int baseline = Descendants(form).Count();
            long worst = 0;
            for (int round = 1; round <= 3; round++)
            {
                foreach (string view in views)
                {
                    var button = Descendants(form).OfType<Button>().FirstOrDefault(b => b.Text == view);
                    if (button == null) continue;
                    var watch = Stopwatch.StartNew();
                    button.PerformClick();
                    Application.DoEvents();
                    watch.Stop();
                    if (round == 1) logs.Add($"首轮 {view,-10} {watch.ElapsedMilliseconds,4} ms（首次绘制）");
                    else worst = Math.Max(worst, watch.ElapsedMilliseconds);
                }
            }
            logs.Add($"稳态最慢一次切换 {worst} ms（重绘耗时，不是构建）");
            bool pass = Descendants(form).Count() == baseline;
            logs.Insert(0, pass
                ? $"RESULT PASS 三次往返切换后控件总数恒为 {baseline}，运行期没有新建任何控件"
                : $"RESULT FAIL 运行期控件数从 {baseline} 变成 {Descendants(form).Count()}");
            File.WriteAllLines(report, logs);
            return pass ? 0 : 1;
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

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
