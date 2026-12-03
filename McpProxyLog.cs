using System.Text;

namespace PenAccounts;

internal static class McpProxyLog
{
    private const int RetentionDays = 14;
    private static readonly object Sync = new();
    private static DateOnly lastCleanup;

    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PenAccountSwitcher", "logs");

    internal static string Append(string line, string? directory = null, DateTimeOffset? timestamp = null)
    {
        directory ??= DefaultDirectory;
        var now = timestamp ?? DateTimeOffset.Now;
        string path = Path.Combine(directory, $"mcp-proxy-{now:yyyy-MM-dd}.log");
        lock (Sync)
        {
            Directory.CreateDirectory(directory);
            File.AppendAllText(path, line.TrimEnd('\r', '\n') + Environment.NewLine, new UTF8Encoding(false));
            var today = DateOnly.FromDateTime(now.LocalDateTime);
            if (lastCleanup != today)
            {
                Cleanup(directory, now.LocalDateTime.Date.AddDays(-RetentionDays));
                lastCleanup = today;
            }
        }
        return path;
    }

    internal static IReadOnlyList<string> LoadRecent(int maxLines, string? directory = null)
    {
        directory ??= DefaultDirectory;
        if (maxLines <= 0 || !Directory.Exists(directory)) return [];
        lock (Sync)
        {
            try
            {
                return Directory.EnumerateFiles(directory, "mcp-proxy-*.log")
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .SelectMany(path => File.ReadLines(path))
                    .Where(line => !string.IsNullOrWhiteSpace(line))
                    .TakeLast(maxLines)
                    .ToArray();
            }
            catch (IOException) { return []; }
            catch (UnauthorizedAccessException) { return []; }
        }
    }

    internal static void Clear(string? directory = null)
    {
        directory ??= DefaultDirectory;
        if (!Directory.Exists(directory)) return;
        lock (Sync)
        {
            foreach (string path in Directory.EnumerateFiles(directory, "mcp-proxy-*.log"))
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void Cleanup(string directory, DateTime cutoff)
    {
        foreach (string path in Directory.EnumerateFiles(directory, "mcp-proxy-*.log"))
        {
            try { if (File.GetLastWriteTime(path) < cutoff) File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
