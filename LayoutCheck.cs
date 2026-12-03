using System.Diagnostics;

namespace PenAccounts;

/// <summary>
/// 页面布局自检：在多种窗口尺寸下切换每个侧栏页，列出超出视窗或父容器的控件。
/// 运行：PenAccountSwitcher.exe --layout-check &lt;报告路径&gt;
/// </summary>
internal static class LayoutCheck
{
    internal static int Run(string report)
    {
        var logs = new List<string>();
        var temp = Directory.CreateTempSubdirectory("pendev-layout-");
        try
        {
            string root = temp.CreateSubdirectory("profile").FullName;
            var store = new ProfileStore(root, () => false);
            using var form = new SwitcherForm(store, () => false, () => { },
                windowPlacementFile: Path.Combine(temp.FullName, "window.json"),
                mcpProxySettingsFile: Path.Combine(temp.FullName, "mcp.json"), gatewaySettingsFile: Path.Combine(temp.FullName, "gateway.json"),
                accountPoolSettingsFile: Path.Combine(temp.FullName, "pool.json"),
                closeToTray: false);
            form.Opacity = 0;
            form.ShowInTaskbar = false;
            form.Show();
            Application.DoEvents();

            var sizes = new (string Name, Size Value)[]
            {
                ("minimum", form.MinimumSize),
                ("default", new Size(974, 600)),
                ("wide", new Size(1280, 820))
            };
            string[] views = ["MCP", "模拟网关", "自动注册", "设置与关于", "账号库"];
            int problems = 0;
            foreach (var (sizeName, size) in sizes)
            {
                form.Size = size;
                Application.DoEvents();
                foreach (string view in views)
                {
                    var button = Descendants(form).OfType<Button>().FirstOrDefault(b => b.Text == view);
                    button?.PerformClick();
                    Application.DoEvents();
                    Control page = Descendants(form).OfType<WorkspacePage>().FirstOrDefault(p => p.Visible) ?? (Control)form;
                    var stackPanel = Descendants(page).OfType<TableLayoutPanel>().FirstOrDefault();
                    if (stackPanel != null)
                    {
                        var widths = stackPanel.Controls.OfType<Control>().Select(child => $"{child.GetType().Name}:{child.Width}").Distinct();
                        logs.Add($"{sizeName,-8} {size.Width}x{size.Height}  {view,-10} stack w={stackPanel.Width} children -> {string.Join(", ", widths)}");
                    }
                    var overflow = Overflow(page);
                    foreach (var line in overflow) logs.Add($"{sizeName,-8} {size.Width}x{size.Height}  {view,-10} {line}");
                    problems += overflow.Count;

                    if (page is WorkspacePage workspace && workspace.HorizontalScrollBarVisible)
                        logs.Add($"{sizeName,-8} {size.Width}x{size.Height}  {view,-10} 页面出现水平滚动条");
                }
            }
            logs.Insert(0, problems == 0 ? "RESULT PASS 未发现越界控件" : $"RESULT FAIL 共 {problems} 处越界");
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

    private static List<string> Overflow(Control root)
    {
        var found = new List<string>();
        int width = root.ClientSize.Width, height = root.ClientSize.Height;
        if (root is not WorkspacePage) return found;
        foreach (var child in Descendants(root).OfType<Control>())
        {
            if (child is not Control c || !c.Visible || c.Width < 1) continue;
            var bounds = Absolute(c, root);
            if (bounds.Right > width + 1)
                found.Add($"RIGHT   {Describe(c)} right={bounds.Right} > {width}  ({bounds.Right - width}px)");
            if (c is TextBoxBase or ComboBox or Button && c.Width < 40)
                found.Add($"NARROW  {Describe(c)} width={c.Width}");
            if (bounds.Bottom > height + 1 && root is not WorkspacePage)
                found.Add($"BOTTOM  {Describe(c)} bottom={bounds.Bottom} > {height}");
        }
        return found;
    }

    private static Rectangle Absolute(Control control, Control root)
    {
        int x = 0, y = 0;
        for (var current = control; current != null && current != root; current = current.Parent)
        {
            x += current.Left;
            y += current.Top;
        }
        return new Rectangle(x, y, control.Width, control.Height);
    }

    private static string Describe(Control control) =>
        $"{control.GetType().Name}(\"{Trim(control.Text)}\" {control.AccessibleName})";

    private static string Trim(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        value = value.Replace("\r", " ").Replace("\n", " ");
        return value.Length > 24 ? value[..24] : value;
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
