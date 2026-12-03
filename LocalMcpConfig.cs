using System.Text.Json;

namespace PenAccounts;

internal sealed record LocalMcpConfig(string Message, string? Json, string? Command = null)
{
    internal static readonly string[] Arguments =
        ["--app", "desktop", "-enable_spawn_agents", "-enable_open_canvas", "-enable_start_task"];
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
