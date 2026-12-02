using System.Drawing.Drawing2D;

namespace PenAccounts;

// Native radio-button selection and keyboard navigation, with a sample of each palette.
internal sealed class ThemeTile : RadioButton
{
    internal ThemeChoice Choice { get; }
    internal ThemeTile(string label, ThemeChoice choice)
    {
        Text = AccessibleName = label; Choice = choice; Cursor = Cursors.Hand; AutoSize = false;
        DoubleBuffered = true; Margin = new Padding(0, 0, 7, 0);
        SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(PenAccounts.Appearance.Fill(Color.White));
        var r = ClientRectangle; r.Inflate(-1, -1);
        Look.Surface(g, r, this.U(8), Checked ? Look.Lilac : Look.Canvas, Checked ? Look.Purple : Look.Edge);
        var preview = this.R(10, 8, this.LogicalWidth() - 20, 30);
        if (preview.Width < 1) return;
        using var path = Look.Round(preview, this.U(5));
        var old = g.Save(); g.SetClip(path);
        bool dark = Choice == ThemeChoice.Dark;
        using var bg = new SolidBrush(dark ? Color.FromArgb(51, 47, 65) : Color.FromArgb(228, 224, 238));
        g.FillRectangle(bg, preview);
        if (Choice == ThemeChoice.System) {
            using var half = new SolidBrush(Color.FromArgb(51, 47, 65));
            g.FillRectangle(half, preview.X + preview.Width / 2, preview.Y, preview.Width / 2 + 1, preview.Height);
        }
        using var rail = new SolidBrush(dark ? Color.FromArgb(34, 31, 46) : Color.FromArgb(180, 169, 202));
        g.FillRectangle(rail, preview.X, preview.Y, this.U(16), preview.Height);
        using var line = new SolidBrush(dark ? Color.FromArgb(172, 158, 200) : Color.FromArgb(153, 137, 179));
        g.FillRectangle(line, preview.X + this.U(22), preview.Y + this.U(9), this.U(29), this.U(3));
        g.FillRectangle(line, preview.X + this.U(22), preview.Y + this.U(16), this.U(18), this.U(2));
        g.Restore(old);
        Look.Text(g, Text, Font, Look.Ink, this.R(10, 38, this.LogicalWidth() - 38, 32));
        if (Checked) Look.Glyph(g, "check", this.R(this.LogicalWidth() - 24, 47, 14, 14), Look.Purple);
        if (Focused && ShowFocusCues) { r.Inflate(-3, -3); ControlPaint.DrawFocusRectangle(g, r); }
    }
}
