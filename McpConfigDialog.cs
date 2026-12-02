using System.Runtime.InteropServices;
using System.Text.Json;

namespace PenAccounts;

internal sealed record LocalMcpConfig(string Message, string? Json, string? Command = null)
{
    internal static readonly string[] Arguments = ["--app", "desktop"];
    internal static LocalMcpConfig Detect() => Resolve(Environment.GetEnvironmentVariable("PEN_MCP_EXE"),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

    internal static LocalMcpConfig Resolve(string? overridePath, string localAppData, string programFiles)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            var path = Environment.ExpandEnvironmentVariables(overridePath.Trim().Trim('"'));
            if (Path.IsPathFullyQualified(path) && File.Exists(path))
                return FromFile(path, "PEN_MCP_EXE");
            return new("请将 PEN_MCP_EXE 设为本机 MCP 程序的有效绝对路径。", null);
        }

        const string server = @"Pen\resources\app.asar.unpacked\out\mcp-server-windows-x64.exe";
        if (!string.IsNullOrEmpty(localAppData))
        {
            var path = Path.Combine(localAppData, "Programs", server);
            if (File.Exists(path)) return FromFile(path, "Pen 桌面版 · 用户安装");
        }
        if (!string.IsNullOrEmpty(programFiles))
        {
            var path = Path.Combine(programFiles, server);
            if (File.Exists(path)) return FromFile(path, "Pen 桌面版 · 系统安装");
        }
        return new("未找到本机 MCP 程序。请安装 Pen 桌面版，或设置 PEN_MCP_EXE 后重新打开切换器。", null);
    }

    private static LocalMcpConfig FromFile(string path, string source)
    {
        var entry = new { name = "pencil", transport = "stdio", command = path, args = Arguments, env = new { } };
        return new(source + "　·　stdio", JsonSerializer.Serialize(entry, new JsonSerializerOptions { WriteIndented = true }), path);
    }
}

internal sealed class McpConfigDialog : Form
{
    internal McpConfigDialog(LocalMcpConfig config, Action<string> copyText)
    {
        Shown += (_, _) => Appearance.Apply(this);
        Text = "本机 MCP 配置";
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(640, 365);
        MinimumSize = new Size(480, 325);
        BackColor = Look.Canvas;
        Font = Look.Font(9);
        ShowInTaskbar = false;
        MinimizeBox = false;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), RowCount = 3, ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var source = new Label { Text = config.Message, Dock = DockStyle.Fill, AutoSize = true, ForeColor = Look.Ink, Margin = new Padding(0, 0, 0, 10) };
        var preview = new TextBox { Text = config.Json ?? string.Empty, ReadOnly = true, Multiline = true, Dock = DockStyle.Fill,
            ScrollBars = ScrollBars.Both, WordWrap = false, BackColor = Color.White, AccessibleName = "MCP 配置 JSON", Margin = Padding.Empty };
        var actions = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
        var copy = new ActionButton("复制配置") { Size = new Size(110, 36), Fill = Look.Purple, Ink = Color.White, Stroke = null, Enabled = config.Json != null };
        var close = new ActionButton("关闭") { Size = new Size(76, 36), DialogResult = DialogResult.Cancel };
        copy.Click += (_, _) =>
        {
            if (config.Json is not string json) return;
            try { copyText(json); copy.Text = "已复制"; }
            catch (ExternalException) { copy.Text = "重试复制"; source.Text = "剪贴板正忙，可重试或选中预览文本并复制。"; }
        };
        actions.Controls.AddRange([copy, close]);
        layout.Controls.Add(source, 0, 0);
        layout.Controls.Add(preview, 0, 1);
        layout.Controls.Add(actions, 0, 2);
        Controls.Add(layout);
        AcceptButton = copy;
        CancelButton = close;
        Shown += (_, _) => { if (copy.Enabled) copy.Focus(); else close.Focus(); };
    }
}
