using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PenAccounts;

internal enum ThemeChoice { System, Light, Dark }

internal static class Appearance
{
    private static readonly string Preferences = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PenAccountSwitcher", "appearance.json");
    internal static ThemeChoice Choice { get; private set; } = ThemeChoice.System;
    internal static bool Dark { get; private set; }
    private static readonly (Color Light, Color Dark)[] Fills = [
        (Look.Code, Color.FromArgb(30,29,38)), (Look.Canvas, Color.FromArgb(25,24,31)), (Color.White, Color.FromArgb(38,36,46)),
        (Look.Deep, Color.FromArgb(19,18,25)), (Look.Edge, Color.FromArgb(79,76,92)),
        (Look.Lilac, Color.FromArgb(66,51,87)), (Look.Rail, Color.FromArgb(28,25,38)),
        (Look.RailSelected, Color.FromArgb(69,60,91)), (Look.RailLine, Color.FromArgb(65,60,79)),
        (Color.FromArgb(239,237,244), Color.FromArgb(65,62,75)),
        (Color.FromArgb(229,245,237), Color.FromArgb(35,66,52)), (Look.Purple, Color.FromArgb(110,79,181)) ];
    private static readonly (Color Light, Color Dark)[] Inks = [
        (Look.Ink, Color.FromArgb(240,237,247)), (Look.Muted, Color.FromArgb(191,187,204)),
        (Look.Purple, Color.FromArgb(204,175,255)), (Look.Green, Color.FromArgb(130,221,167)),
        (Look.RailInk, Color.FromArgb(240,237,247)), (Look.RailMuted, Color.FromArgb(191,187,204)),
        (Color.Firebrick, Color.FromArgb(255,157,154)), (Color.FromArgb(30,104,69), Color.FromArgb(140,227,177)) ];
    private static Color Map(Color value, (Color Light, Color Dark)[] pairs)
    {
        foreach (var pair in pairs)
            if (value.ToArgb() == pair.Light.ToArgb() || value.ToArgb() == pair.Dark.ToArgb()) return Dark ? pair.Dark : pair.Light;
        return value;
    }
    internal static Color Fill(Color c) => Map(c, Fills);
    internal static Color Ink(Color c) => Map(c, Inks);
    internal static void Load()
    {
        try { Choice = ReadPreference(Preferences); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Choice = ThemeChoice.System; }
        Refresh();
    }
    internal static ThemeChoice ReadPreference(string file) => File.Exists(file) &&
        Enum.TryParse<ThemeChoice>(JsonSerializer.Deserialize<string>(File.ReadAllText(file)), out var choice) && Enum.IsDefined(choice) ? choice : ThemeChoice.System;
    internal static void SavePreference(string file, ThemeChoice choice)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(tmp, JsonSerializer.Serialize(choice.ToString())); File.Move(tmp, file, true); }
        finally { File.Delete(tmp); }
    }
    internal static void Select(ThemeChoice choice)
    {
        SavePreference(Preferences, choice);
        Choice = choice;
        Refresh();
    }
    internal static bool Resolve(ThemeChoice choice, bool systemDark) => choice == ThemeChoice.Dark || choice == ThemeChoice.System && systemDark;
    internal static void Refresh()
    {
        bool systemDark = false;
        if (Choice == ThemeChoice.System)
        {
            try { systemDark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        bool next = Resolve(Choice, systemDark);
        if (Dark == next) return;
        Dark = next;
        foreach (Form form in Application.OpenForms.Cast<Form>().ToArray()) Apply(form);
    }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    internal static void Apply(Control c)
    {
        switch (c)
        {
            case Form f:
                f.BackColor = Fill(Look.Canvas); f.ForeColor = Ink(Look.Ink);
                if (f.IsHandleCreated) { int value = Dark ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref value, sizeof(int)); }
                break;
            case TextBoxBase box when box.BackColor == Look.Code || box.BackColor == Fill(Look.Code) || box.Parent?.BackColor == Fill(Look.Code):
                c.BackColor = Fill(Look.Code); c.ForeColor = Ink(Look.Ink); break;
            case ProductComboBox combo:
                c.BackColor = Fill(Color.White); c.ForeColor = Ink(Look.Ink); combo.ApplyTheme(); break;
            case ProductNumericUpDown number:
                number.ApplyTheme(); break;
            case TextBoxBase or ComboBox or NumericUpDown:
                c.BackColor = Fill(Color.White); c.ForeColor = Ink(Look.Ink); break;
            case Button b when b is not ActionButton:
                b.UseVisualStyleBackColor = false; b.BackColor = Fill(Color.White); b.ForeColor = Ink(Look.Ink); break;
            default:
                c.BackColor = Fill(c.BackColor);
                c.ForeColor = Ink(c.ForeColor == SystemColors.ControlText ? Look.Ink : c.ForeColor);
                break;
        }
        if (c is LinkLabel link) { link.LinkColor = Ink(Look.Purple); link.ActiveLinkColor = Ink(Look.Purple); }
        foreach (Control child in c.Controls) Apply(child);
        c.Invalidate();
    }
}
