using System.Text.Json;

namespace PenAccounts;

internal sealed record WindowPlacement(int Version, int X, int Y, int Width, int Height, bool Maximized)
{
    internal Rectangle Bounds => new(X, Y, Width, Height);
}

internal static class WindowPlacementStore
{
    internal static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PenAccountSwitcher", "window.json");

    internal static WindowPlacement? Read(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var value = JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(file));
            return value is { Version: 1 } ? value : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal static void Write(string file, WindowPlacement value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(value));
            File.Move(temporary, file, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static WindowPlacement Normalize(WindowPlacement value, Size minimum, IReadOnlyList<Rectangle> workAreas, Rectangle fallback)
    {
        int width = Math.Max(minimum.Width, value.Width);
        int height = Math.Max(minimum.Height, value.Height);
        var bounds = new Rectangle(value.X, value.Y, width, height);
        bool visible = workAreas.Any(area => Rectangle.Intersect(area, bounds) is { Width: >= 80, Height: >= 50 });
        if (!visible)
        {
            width = Math.Min(width, fallback.Width);
            height = Math.Min(height, fallback.Height);
            bounds = new Rectangle(
                fallback.Left + Math.Max(0, (fallback.Width - width) / 2),
                fallback.Top + Math.Max(0, (fallback.Height - height) / 2),
                width,
                height);
        }
        return value with { X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height };
    }

    internal static void Restore(Form form, string file)
    {
        var saved = Read(file);
        if (saved == null) return;
        var areas = Screen.AllScreens.Select(screen => screen.WorkingArea).ToArray();
        var normalized = Normalize(saved, form.MinimumSize, areas, Screen.PrimaryScreen?.WorkingArea ?? areas.First());
        form.StartPosition = FormStartPosition.Manual;
        form.Bounds = normalized.Bounds;
        if (normalized.Maximized) form.WindowState = FormWindowState.Maximized;
    }

    internal static void Save(Form form, string file)
    {
        if (form.WindowState == FormWindowState.Minimized) return;
        Rectangle bounds = form.WindowState == FormWindowState.Maximized ? form.RestoreBounds : form.Bounds;
        if (bounds.Width < form.MinimumSize.Width || bounds.Height < form.MinimumSize.Height) return;
        Write(file, new WindowPlacement(1, bounds.X, bounds.Y, bounds.Width, bounds.Height, form.WindowState == FormWindowState.Maximized));
    }
}
