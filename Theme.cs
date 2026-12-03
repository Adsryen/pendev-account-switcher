using System.Drawing.Drawing2D;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace PenAccounts;

internal static class Look
{
    internal static readonly Color Ink = Color.FromArgb(34, 30, 44), Muted = Color.FromArgb(96, 92, 108),
        Code = Color.FromArgb(244, 242, 249), Canvas = Color.FromArgb(248, 247, 251), Edge = Color.FromArgb(222, 219, 230),
        Purple = Color.FromArgb(100, 72, 184), Deep = Color.FromArgb(38, 34, 51),
        Lilac = Color.FromArgb(239, 234, 251), Green = Color.FromArgb(24, 113, 85),
        Rail = Color.FromArgb(237, 231, 248), RailSelected = Color.FromArgb(218, 207, 241),
        RailInk = Color.FromArgb(55, 43, 86), RailMuted = Color.FromArgb(105, 93, 132), RailLine = Color.FromArgb(205, 194, 226);
    internal static Font Font(float size, bool bold = false) => new("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
    internal static int U(this Control c, int n) => (int)Math.Round(n * c.DeviceDpi / 96f);
    internal static Rectangle R(this Control c, int x, int y, int w, int h) => new(c.U(x), c.U(y), c.U(w), c.U(h));
    internal static int LogicalWidth(this Control c) => (int)(c.ClientSize.Width * 96f / c.DeviceDpi);
    internal static int LogicalHeight(this Control c) => (int)(c.ClientSize.Height * 96f / c.DeviceDpi);
    internal static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        if (d <= 1) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90); path.CloseFigure(); return path;
    }
    internal static void Surface(Graphics g, RectangleF r, float radius, Color fill, Color? border = null)
    {
        if (r.Width < 2 || r.Height < 2) return;
        using var shape = Round(r, radius); using var brush = new SolidBrush(Appearance.Fill(fill)); g.FillPath(brush, shape);
        if (border.HasValue) { using var pen = new Pen(Appearance.Fill(border.Value)); g.DrawPath(pen, shape); }
    }
    internal static void Text(Graphics g, string value, Font f, Color color, Rectangle rect, bool center = false)
    {
        TextRenderer.DrawText(g, value, f, rect, Appearance.Ink(color), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | (center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
    }
    internal static void Glyph(Graphics g, string key, Rectangle rect, Color color)
    {
        var save = g.Save(); g.TranslateTransform(rect.X, rect.Y); g.ScaleTransform(rect.Width / 24f, rect.Height / 24f);
        using var p = new Pen(Appearance.Ink(color), 1.7f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        void Line(int x, int y, int xx, int yy) => g.DrawLine(p, x, y, xx, yy);
        switch (key)
        {
            case "users": g.DrawEllipse(p, 5, 3, 8, 8); g.DrawArc(p, 2, 13, 14, 13, 180, 180); g.DrawArc(p, 13, 4, 6, 6, 270, 180); g.DrawArc(p, 12, 13, 10, 11, 270, 90); break;
            case "archive": g.DrawRectangle(p, 3, 4, 18, 5); Line(5, 10, 5, 20); Line(5, 20, 19, 20); Line(19, 20, 19, 10); Line(10, 12, 14, 12); break;
            case "plug": Line(8, 3, 8, 8); Line(16, 3, 16, 8); Line(5, 8, 19, 8); Line(6, 8, 6, 11); Line(18, 8, 18, 11); g.DrawArc(p, 6, 5, 12, 12, 0, 180); Line(12, 17, 12, 21); break;
            case "register": g.DrawRectangle(p, 3, 4, 18, 16); Line(3, 9, 21, 9); Line(8, 12, 8, 18); Line(5, 15, 11, 15); break;
            case "mail": g.DrawRectangle(p, 3, 5, 18, 14); Line(3, 6, 12, 13); Line(21, 6, 12, 13); break;
            case "close": Line(5, 5, 19, 19); Line(19, 5, 5, 19); break;
            case "sliders": Line(3, 7, 6, 7); g.DrawEllipse(p, 6, 4, 6, 6); Line(12, 7, 21, 7); Line(3, 17, 12, 17); g.DrawEllipse(p, 12, 14, 6, 6); Line(18, 17, 21, 17); break;
            case "appearance": g.DrawEllipse(p, 3, 3, 18, 18); using (var ink = new SolidBrush(Appearance.Ink(color))) g.FillPie(ink, 3, 3, 18, 18, -90, 180); break;
            case "eye": g.DrawArc(p, 3, 7, 18, 10, 200, 140); g.DrawArc(p, 3, 7, 18, 10, 20, 140); g.DrawEllipse(p, 9, 7, 6, 6); break;
            case "terminal": g.DrawRectangle(p, 2, 4, 20, 16); Line(6, 8, 10, 12); Line(10, 12, 6, 16); Line(13, 16, 17, 16); break;
            case "copy": g.DrawRectangle(p, 8, 8, 12, 13); Line(4, 16, 4, 3); Line(4, 3, 15, 3); break;
            case "download": Line(12, 3, 12, 15); Line(7, 10, 12, 15); Line(12, 15, 17, 10); Line(4, 16, 4, 20); Line(4, 20, 20, 20); Line(20, 20, 20, 16); break;
            case "refresh": g.DrawArc(p, 4, 4, 16, 16, 5, 304); Line(19, 3, 19, 9); Line(19, 9, 13, 9); break;
            case "history": g.DrawArc(p, 4, 4, 16, 16, 212, 300); Line(3, 4, 3, 10); Line(3, 10, 9, 10); Line(12, 7, 12, 12); Line(12, 12, 16, 14); break;
            case "search": g.DrawEllipse(p, 3, 3, 13, 13); Line(15, 15, 21, 21); break;
            case "save": g.DrawPolygon(p, new Point[] { new(6, 3), new(18, 3), new(18, 21), new(12, 17), new(6, 21) }); break;
            case "plus": Line(12, 5, 12, 19); Line(5, 12, 19, 12); break;
            case "open": Line(5, 18, 19, 5); Line(9, 5, 19, 5); Line(19, 5, 19, 15); break;
            case "swap": Line(3, 8, 20, 8); Line(16, 4, 20, 8); Line(4, 16, 21, 16); Line(4, 16, 8, 20); break;
            case "pen": g.DrawPolygon(p, new Point[] { new(4, 20), new(6, 13), new(15, 4), new(20, 9), new(11, 18) }); Line(13, 6, 18, 11); break;
            case "more": using (var ink = new SolidBrush(Appearance.Ink(color))) foreach (int x in new[] { 5, 11, 17 }) g.FillEllipse(ink, x, 11, 2.7f, 2.7f); break;
            case "check": Line(4, 12, 9, 17); Line(9, 17, 20, 6); break;
        }
        g.Restore(save);
    }
}

internal sealed class ActionButton : Button
{
    private static readonly Font ButtonFont = Look.Font(9.25f);
    private static readonly Font BadgeFont = Look.Font(7.5f, true);
    private readonly string glyph;
    private string badgeText = "";
    internal Color Fill { get; set; } = Color.White;
    internal Color Ink { get; set; } = Look.Ink;
    internal Color? Stroke { get; set; } = Look.Edge;
    internal bool SelectedTab { get; set; }
    internal bool AlignLeft { get; set; }
    internal string BadgeText { get => badgeText; set { badgeText = value ?? ""; Invalidate(); } }
    private bool over;
    internal ActionButton(string text, string glyph = "")
    {
        Text = text; this.glyph = glyph; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        DoubleBuffered = true; UseVisualStyleBackColor = false; Cursor = Cursors.Hand; UseMnemonic = false;
        Font = ButtonFont; SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Look.Canvas);
        var r = ClientRectangle; r.Inflate(-1, -1);
        var normal = Appearance.Fill(Fill);
        var fill = Enabled && over ? (Appearance.Dark || AlignLeft ? ControlPaint.Light(normal, .12f) : ControlPaint.Dark(normal, .055f)) : normal;
        var ink = Enabled ? Ink : Color.FromArgb(142, 138, 153);
        Look.Surface(g, r, this.U(8), fill, Stroke);
        if (SelectedTab) Look.Surface(g, this.R(2, (this.LogicalHeight() - 17) / 2, 3, 17), this.U(2), Look.Purple);
        int icon = glyph.Length == 0 ? 0 : this.U(AlignLeft ? 19 : 16), gap = icon > 0 && Text.Length > 0 ? this.U(7) : 0;
        int tw = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
        int left = AlignLeft ? this.U(13) : Math.Max(this.U(3), (Width - icon - gap - tw) / 2);
        if (icon > 0) Look.Glyph(g, glyph, new Rectangle(left, (Height - icon) / 2, icon, icon), SelectedTab ? Look.Purple : ink);
        int badgeWidth = 0;
        if (AlignLeft && BadgeText.Length > 0)
        {
            badgeWidth = TextRenderer.MeasureText(BadgeText, BadgeFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + this.U(12);
            var badge = new Rectangle(Width - badgeWidth - this.U(10), (Height - this.U(20)) / 2, badgeWidth, this.U(20));
            Look.Surface(g, badge, badge.Height / 2f, Color.FromArgb(229, 245, 237));
            Look.Text(g, BadgeText, BadgeFont, Look.Green, badge, true);
        }
        Look.Text(g, Text, Font, ink, new(left + icon + gap, 0, Math.Max(1, Width - left - icon - gap - badgeWidth - this.U(8)), Height));
        if (Focused && ShowFocusCues) { var f = r; f.Inflate(-this.U(3), -this.U(3)); ControlPaint.DrawFocusRectangle(g, f, ink, fill); }
    }
}

internal sealed class ProductStepper : Control
{
    private static readonly Font ValueFont = Look.Font(9.25f, true);
    private int minimum = 1, maximum = 20, value = 1, hoverPart;
    internal event EventHandler? ValueChanged;
    internal int Minimum { get => minimum; set { minimum = value; Value = this.value; } }
    internal int Maximum { get => maximum; set { maximum = value; Value = this.value; } }
    internal int Value
    {
        get => value;
        set
        {
            int next = Math.Clamp(value, Minimum, Maximum);
            if (this.value == next) return;
            this.value = next; UpdateAccessibleValue(); Invalidate(); ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal ProductStepper()
    {
        Size = new Size(142, 34); MinimumSize = Size; MaximumSize = Size; Dock = DockStyle.Left;
        BackColor = Color.White; ForeColor = Look.Ink; Cursor = Cursors.Hand; TabStop = true; AccessibleRole = AccessibleRole.SpinButton;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        UpdateAccessibleValue();
    }

    private void UpdateAccessibleValue() => AccessibleDescription = $"当前 {Value}，范围 {Minimum} 至 {Maximum}";
    private void Step(int delta) { if (Enabled) Value += delta; }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); int next = e.X < Width / 3 ? -1 : e.X >= Width * 2 / 3 ? 1 : 0;
        if (hoverPart != next) { hoverPart = next; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverPart = 0; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); Focus();
        if (e.Button == MouseButtons.Left) Step(e.X < Width / 3 ? -1 : e.X >= Width * 2 / 3 ? 1 : 0);
    }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Step(Math.Sign(e.Delta)); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Up or Keys.Right) { Step(1); e.Handled = true; }
        else if (e.KeyCode is Keys.Down or Keys.Left) { Step(-1); e.Handled = true; }
        base.OnKeyDown(e);
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Appearance.Fill(Parent?.BackColor ?? Look.Canvas));
        var rect = ClientRectangle; rect.Inflate(-1, -1); Look.Surface(g, rect, this.U(9), Color.White, Look.Edge);
        int third = Width / 3;
        if (Enabled && hoverPart != 0)
        {
            var hover = hoverPart < 0 ? new Rectangle(2, 2, third - 2, Height - 4) : new Rectangle(third * 2, 2, Width - third * 2 - 2, Height - 4);
            Look.Surface(g, hover, this.U(8), Look.Lilac);
        }
        using var line = new Pen(Appearance.Fill(Look.Edge));
        g.DrawLine(line, third, this.U(7), third, Height - this.U(7));
        g.DrawLine(line, third * 2, this.U(7), third * 2, Height - this.U(7));
        var tone = Enabled ? Look.Purple : Look.Muted;
        using var symbol = new Pen(Appearance.Ink(tone), 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        int y = Height / 2, leftCenter = third / 2, rightCenter = third * 2 + (Width - third * 2) / 2, radius = this.U(5);
        g.DrawLine(symbol, leftCenter - radius, y, leftCenter + radius, y);
        g.DrawLine(symbol, rightCenter - radius, y, rightCenter + radius, y); g.DrawLine(symbol, rightCenter, y - radius, rightCenter, y + radius);
        Look.Text(g, Value.ToString(), ValueFont, Enabled ? Look.Ink : Look.Muted, new(third, 0, third, Height), true);
        if (Focused && ShowFocusCues) { var focus = rect; focus.Inflate(-this.U(3), -this.U(3)); ControlPaint.DrawFocusRectangle(g, focus); }
    }
}

internal sealed class ProductToggle : CheckBox
{
    internal ProductToggle()
    {
        AutoSize = false;
        Height = 34;
        MinimumSize = new Size(220, 34);
        Dock = DockStyle.Top;
        Cursor = Cursors.Hand;
        Font = Look.Font(9.25f);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(PenAccounts.Appearance.Fill(Parent?.BackColor ?? Color.White));
        int trackWidth = this.U(42), trackHeight = this.U(23);
        var track = new Rectangle(Width - trackWidth - this.U(1), (Height - trackHeight) / 2, trackWidth, trackHeight);
        Look.Surface(g, track, trackHeight / 2f, Checked ? Look.Purple : Color.FromArgb(202, 198, 211));
        int knob = this.U(17), knobY = track.Y + (track.Height - knob) / 2;
        int knobX = Checked ? track.Right - knob - this.U(3) : track.X + this.U(3);
        using (var brush = new SolidBrush(Color.White)) g.FillEllipse(brush, knobX, knobY, knob, knob);
        Look.Text(g, Text, Font, Enabled ? Look.Ink : Look.Muted, new Rectangle(0, 0, Math.Max(1, track.X - this.U(12)), Height));
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, new Rectangle(0, this.U(4), Math.Max(1, track.X - this.U(9)), Height - this.U(8)));
    }
}

// The rounded outline moves inside the old client area when the width changes.
internal class RoundedPanel : Panel
{
    internal RoundedPanel()
    {
        ResizeRedraw = true;
        DoubleBuffered = true;
    }
}

internal sealed class SurfaceCard : RoundedPanel
{
    internal int Radius { get; set; } = 12;
    internal Color Fill { get; set; } = Color.White;
    internal Color Stroke { get; set; } = Look.Edge;

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Appearance.Fill(Parent?.BackColor ?? Look.Canvas));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Look.Surface(e.Graphics, new Rectangle(1, 1, Width - 3, Height - 3), this.U(Radius), Fill, Stroke);
    }
}

internal sealed class ProductTextBox : TextBox
{
    private const int EmSetMargins = 0x00D3;
    private const int EcLeftMargin = 0x0001;
    private const int EcRightMargin = 0x0002;

    internal ProductTextBox()
    {
        BorderStyle = BorderStyle.None;
        Font = Look.Font(9.25f);
        BackColor = Color.White;
        ForeColor = Look.Ink;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyMargins();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        if (IsHandleCreated) ApplyMargins();
    }

    private void ApplyMargins()
    {
        int margin = this.U(2);
        SendMessage(Handle, EmSetMargins, (IntPtr)(EcLeftMargin | EcRightMargin), (IntPtr)(margin | margin << 16));
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}

internal sealed class ProductScrollTextBox : RoundedPanel
{
    private const int EmGetScrollPos = 0x04DD;
    private const int EmSetScrollPos = 0x04DE;
    private readonly RichTextBox editor;
    private readonly SlimScrollBar vertical = new();
    private readonly SlimScrollBar horizontal = new() { Horizontal = true };
    private bool arranging, syncing;
    private string content = "";

    internal ProductScrollTextBox(string accessibleName)
    {
        AccessibleName = accessibleName;
        BackColor = Look.Code;
        ForeColor = Look.Ink;
        editor = new RichTextBox {
            AccessibleName = accessibleName,
            BorderStyle = BorderStyle.None,
            DetectUrls = false,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = RichTextBoxScrollBars.None,
            WordWrap = false,
            BackColor = Look.Code,
            ForeColor = Look.Ink,
            Font = Look.Font(8.75f),
            TabStop = true
        };
        vertical.AccessibleName = accessibleName + "纵向滚动条";
        horizontal.AccessibleName = accessibleName + "横向滚动条";
        vertical.ValueChanged += (_, _) => ApplyScroll();
        horizontal.ValueChanged += (_, _) => ApplyScroll();
        editor.TextChanged += (_, _) => RefreshMetrics();
        editor.VScroll += (_, _) => SyncScrollBars();
        editor.HScroll += (_, _) => SyncScrollBars();
        editor.SelectionChanged += (_, _) => SyncScrollBars();
        editor.MouseWheel += HandleMouseWheel;
        vertical.MouseWheel += HandleMouseWheel;
        horizontal.MouseWheel += HandleMouseWheel;
        MouseWheel += HandleMouseWheel;
        Controls.Add(editor);
        Controls.Add(vertical);
        Controls.Add(horizontal);
    }

    [AllowNull]
    public override string Text
    {
        get => content;
        set
        {
            content = value ?? "";
            if (editor != null) { editor.Text = content; RefreshMetrics(); }
        }
    }

    internal bool WordWrap => editor.WordWrap;
    internal bool HasVerticalScrollBar => vertical.Visible;
    internal bool HasHorizontalScrollBar => horizontal.Visible;
    internal int VerticalScrollValue => vertical.Value;
    internal void Clear() { content = ""; editor.Clear(); }
    internal void AppendText(string value) { content += value; editor.AppendText(value); }
    internal void ScrollToEnd()
    {
        editor.SelectionStart = editor.TextLength;
        editor.ScrollToCaret();
        SyncScrollBars();
    }

    internal void ApplyWheelDelta(int delta, bool horizontalOnly = false)
    {
        if (delta == 0) return;
        bool useHorizontal = horizontalOnly || !vertical.Visible && horizontal.Visible;
        var target = useHorizontal ? horizontal : vertical;
        if (!target.Visible) return;
        int notches = Math.Max(1, Math.Abs(delta) / Math.Max(1, SystemInformation.MouseWheelScrollDelta));
        int lines = SystemInformation.MouseWheelScrollLines;
        int step = lines < 0
            ? (useHorizontal ? editor.ClientSize.Width : editor.ClientSize.Height)
            : Math.Max(editor.Font.Height, 1) * Math.Max(lines, 1);
        target.ScrollBy(-Math.Sign(delta) * step * notches);
    }

    private void HandleMouseWheel(object? sender, MouseEventArgs e)
    {
        ApplyWheelDelta(e.Delta, (ModifierKeys & Keys.Shift) == Keys.Shift);
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        if (editor != null) { editor.Font = Font; RefreshMetrics(); }
    }

    protected override void OnBackColorChanged(EventArgs e)
    {
        base.OnBackColorChanged(e);
        if (editor != null) editor.BackColor = BackColor;
    }

    protected override void OnForeColorChanged(EventArgs e)
    {
        base.OnForeColorChanged(e);
        if (editor != null) editor.ForeColor = ForeColor;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        RefreshMetrics();
    }

    private void RefreshMetrics()
    {
        if (arranging || editor == null || Width <= 0 || Height <= 0) return;
        arranging = true;
        try
        {
            int bar = this.U(11), gap = this.U(2), contentWidth = this.U(8), lineHeight = Math.Max(1,
                TextRenderer.MeasureText("Ag", editor.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Height);
            foreach (string line in editor.Lines)
                contentWidth = Math.Max(contentWidth, TextRenderer.MeasureText(line.Length == 0 ? " " : line, editor.Font, Size.Empty,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + this.U(8));
            int contentHeight = Math.Max(lineHeight, editor.Lines.Length * lineHeight + this.U(5));
            bool showH = contentWidth > Width;
            bool showV = contentHeight > Height - (showH ? bar + gap : 0);
            showH = contentWidth > Width - (showV ? bar + gap : 0);
            showV = contentHeight > Height - (showH ? bar + gap : 0);
            int editorWidth = Math.Max(1, Width - (showV ? bar + gap : 0));
            int editorHeight = Math.Max(1, Height - (showH ? bar + gap : 0));
            editor.Bounds = new Rectangle(0, 0, editorWidth, editorHeight);
            vertical.Bounds = new Rectangle(editorWidth + gap, 0, bar, editorHeight);
            horizontal.Bounds = new Rectangle(0, editorHeight + gap, editorWidth, bar);
            vertical.Visible = showV;
            horizontal.Visible = showH;
            vertical.LargeChange = editorHeight;
            horizontal.LargeChange = editorWidth;
            vertical.Maximum = Math.Max(0, contentHeight - editorHeight);
            horizontal.Maximum = Math.Max(0, contentWidth - editorWidth);
            SyncScrollBars();
        }
        finally { arranging = false; }
    }

    private void ApplyScroll()
    {
        if (syncing || !editor.IsHandleCreated) return;
        var point = new NativePoint(horizontal.Value, vertical.Value);
        SendMessage(editor.Handle, EmSetScrollPos, IntPtr.Zero, ref point);
        editor.Invalidate();
    }

    private void SyncScrollBars()
    {
        if (!editor.IsHandleCreated || syncing) return;
        syncing = true;
        try
        {
            var point = new NativePoint();
            SendMessage(editor.Handle, EmGetScrollPos, IntPtr.Zero, ref point);
            horizontal.Value = point.X;
            vertical.Value = point.Y;
        }
        finally { syncing = false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { internal int X, Y; internal NativePoint(int x, int y) { X = x; Y = y; } }
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref NativePoint lParam);
}

internal sealed class InputFrame : RoundedPanel
{
    internal Control Editor { get; }
    private bool active;

    internal InputFrame(Control editor)
    {
        Editor = editor;
        Height = 34;
        MinimumSize = new Size(40, 34);
        BackColor = Color.White;
        editor.BackColor = Color.White;
        editor.ForeColor = Look.Ink;
        editor.GotFocus += (_, _) => { active = true; Invalidate(); };
        editor.LostFocus += (_, _) => { active = false; Invalidate(); };
        Controls.Add(editor);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (Editor is TextBoxBase { Multiline: true } || Editor is ProductScrollTextBox)
            Editor.Bounds = new Rectangle(this.U(9), this.U(7), Math.Max(1, Width - this.U(18)), Math.Max(1, Height - this.U(14)));
        else
            Editor.Bounds = new Rectangle(this.U(9), Math.Max(this.U(3), (Height - Editor.PreferredSize.Height) / 2), Math.Max(1, Width - this.U(18)), Editor.PreferredSize.Height);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Appearance.Fill(Parent?.BackColor ?? Look.Canvas));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Look.Surface(e.Graphics, new Rectangle(1, 1, Width - 3, Height - 3), this.U(8), Color.White, active ? Look.Purple : Look.Edge);
    }
}

internal sealed class ProductComboBox : ComboBox
{
    private const int EmSetSel = 0x00B1;
    private const int EmHideSelection = 0x043F;
    private const int WmPaint = 0x000F;
    private const int WmNcPaint = 0x0085;
    private const int WmCtlColorEdit = 0x0133;
    private const int WmCtlColorListBox = 0x0134;
    private const int WmCtlColorStatic = 0x0138;
    private bool arrowHot;
    private IntPtr backgroundBrush;
    private int backgroundBrushColor;

    internal ProductComboBox()
    {
        Font = Look.Font(9.25f);
        FlatStyle = FlatStyle.Flat;
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = 25;
        IntegralHeight = false;
        DropDownHeight = 202;
        BackColor = Color.White;
        ForeColor = Look.Ink;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTheme();
    }

    internal void ApplyTheme()
    {
        if (!IsHandleCreated) return;
        string comboTheme = Appearance.Dark ? "DarkMode_CFD" : "CFD";
        SetWindowTheme(Handle, comboTheme, null);
        var info = new ComboBoxInfo { Size = Marshal.SizeOf<ComboBoxInfo>() };
        if (GetComboBoxInfo(Handle, ref info))
        {
            if (info.EditHandle != IntPtr.Zero) SetWindowTheme(info.EditHandle, "", "");
            if (info.ListHandle != IntPtr.Zero) SetWindowTheme(info.ListHandle, Appearance.Dark ? "DarkMode_Explorer" : "Explorer", null);
        }
        BackColor = Appearance.Fill(Color.White);
        ForeColor = Appearance.Ink(Look.Ink);
        if (DropDownStyle != ComboBoxStyle.DropDownList) BeginInvoke(CollapseSelection);
        Invalidate();
    }

    internal void UpdateDropDownWidth()
    {
        int widest = Width;
        using var graphics = CreateGraphics();
        foreach (var item in Items.Cast<object>())
            widest = Math.Max(widest, (int)Math.Ceiling(graphics.MeasureString(GetItemText(item), Font).Width) + this.U(34));
        DropDownWidth = Math.Min(Math.Max(Width, widest), Screen.FromControl(this).WorkingArea.Width);
    }

    protected override void OnDropDown(EventArgs e)
    {
        UpdateDropDownWidth();
        base.OnDropDown(e);
        ApplyTheme();
        Invalidate();
    }

    protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); CollapseSelection(); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); ShowSelection(); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); CollapseSelection(); Invalidate(); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool next = ButtonBounds().Contains(e.Location);
        if (arrowHot != next) { arrowHot = next; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); arrowHot = false; Invalidate(); }

    internal void CollapseSelection()
    {
        if (DropDownStyle == ComboBoxStyle.DropDownList) return;
        SelectionStart = Text.Length;
        SelectionLength = 0;
        var info = new ComboBoxInfo { Size = Marshal.SizeOf<ComboBoxInfo>() };
        if (IsHandleCreated && GetComboBoxInfo(Handle, ref info) && info.EditHandle != IntPtr.Zero)
        {
            SendMessage(info.EditHandle, EmSetSel, (IntPtr)Text.Length, (IntPtr)Text.Length);
            SendMessage(info.EditHandle, EmHideSelection, (IntPtr)1, IntPtr.Zero);
        }
    }

    private void ShowSelection()
    {
        var info = new ComboBoxInfo { Size = Marshal.SizeOf<ComboBoxInfo>() };
        if (IsHandleCreated && GetComboBoxInfo(Handle, ref info) && info.EditHandle != IntPtr.Zero)
            SendMessage(info.EditHandle, EmHideSelection, IntPtr.Zero, IntPtr.Zero);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using var fill = new SolidBrush(Appearance.Fill(selected ? Look.Lilac : Color.White));
        e.Graphics.FillRectangle(fill, e.Bounds);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font,
            new Rectangle(e.Bounds.X + this.U(8), e.Bounds.Y, e.Bounds.Width - this.U(12), e.Bounds.Height),
            Appearance.Ink(selected ? Look.Purple : Look.Ink), TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        if ((e.State & DrawItemState.Focus) != 0)
        {
            var focus = e.Bounds; focus.Inflate(-this.U(3), -this.U(2));
            ControlPaint.DrawFocusRectangle(e.Graphics, focus, Appearance.Ink(Look.Purple), Appearance.Fill(selected ? Look.Lilac : Color.White));
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is WmCtlColorEdit or WmCtlColorListBox or WmCtlColorStatic)
        {
            Color background = Appearance.Fill(Color.White), foreground = Appearance.Ink(Look.Ink);
            SetBkColor(m.WParam, ColorTranslator.ToWin32(background));
            SetTextColor(m.WParam, ColorTranslator.ToWin32(foreground));
            m.Result = ThemeBrush(background);
            return;
        }
        base.WndProc(ref m);
        if (m.Msg is WmPaint or WmNcPaint && IsHandleCreated && Width > 0 && Height > 0) DrawChrome();
    }

    protected override void Dispose(bool disposing)
    {
        if (backgroundBrush != IntPtr.Zero) { DeleteObject(backgroundBrush); backgroundBrush = IntPtr.Zero; }
        base.Dispose(disposing);
    }

    private IntPtr ThemeBrush(Color color)
    {
        int value = color.ToArgb();
        if (backgroundBrush != IntPtr.Zero && backgroundBrushColor == value) return backgroundBrush;
        if (backgroundBrush != IntPtr.Zero) DeleteObject(backgroundBrush);
        backgroundBrush = CreateSolidBrush(ColorTranslator.ToWin32(color));
        backgroundBrushColor = value;
        return backgroundBrush;
    }

    private Rectangle ButtonBounds()
    {
        int width = Math.Max(this.U(30), SystemInformation.VerticalScrollBarWidth + this.U(8));
        return new Rectangle(Math.Max(0, ClientSize.Width - width), 0, Math.Min(width, ClientSize.Width), ClientSize.Height);
    }

    private void DrawChrome()
    {
        using var graphics = Graphics.FromHwnd(Handle);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var button = ButtonBounds();
        using (var fill = new SolidBrush(Appearance.Fill(DroppedDown || arrowHot ? Look.Lilac : Color.White)))
            graphics.FillRectangle(fill, button);
        using (var divider = new Pen(Appearance.Fill(Look.Edge)))
            graphics.DrawLine(divider, button.Left, this.U(6), button.Left, Math.Max(this.U(6), Height - this.U(6)));
        var border = ClientRectangle; border.Width--; border.Height--;
        using (var outline = new Pen(Appearance.Fill(Focused || DroppedDown ? Look.Purple : Look.Edge)))
            graphics.DrawRectangle(outline, border);
        int cx = button.Left + button.Width / 2, cy = button.Top + button.Height / 2;
        using var arrow = new Pen(Appearance.Ink(DroppedDown ? Look.Purple : Look.Muted), Math.Max(1.4f, DeviceDpi / 96f * 1.4f)) {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        graphics.DrawLines(arrow, new Point[] { new(cx - this.U(4), cy - this.U(2)), new(cx, cy + this.U(2)), new(cx + this.U(4), cy - this.U(2)) });
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComboBoxInfo
    {
        internal int Size;
        internal Rectangle ItemRect;
        internal Rectangle ButtonRect;
        internal int ButtonState;
        internal IntPtr ComboHandle;
        internal IntPtr EditHandle;
        internal IntPtr ListHandle;
    }
    [DllImport("user32.dll")] private static extern bool GetComboBoxInfo(IntPtr hwndCombo, ref ComboBoxInfo info);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(int colorRef);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")] private static extern int SetBkColor(IntPtr hdc, int colorRef);
    [DllImport("gdi32.dll")] private static extern int SetTextColor(IntPtr hdc, int colorRef);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr hwnd, string? subAppName, string? subIdList);
}

internal sealed class ProductNumericUpDown : NumericUpDown
{
    private const int WmCtlColorEdit = 0x0133;
    private const int WmCtlColorStatic = 0x0138;
    private IntPtr backgroundBrush;
    private int backgroundBrushColor;

    internal ProductNumericUpDown()
    {
        Font = Look.Font(9.25f);
        BackColor = Color.White;
        ForeColor = Look.Ink;
        BorderStyle = BorderStyle.FixedSingle;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyTheme(); }

    internal void ApplyTheme()
    {
        BackColor = Appearance.Fill(Color.White);
        ForeColor = Appearance.Ink(Look.Ink);
        string theme = Appearance.Dark ? "DarkMode_CFD" : "CFD";
        if (IsHandleCreated) SetWindowTheme(Handle, theme, null);
        foreach (Control child in Controls)
        {
            child.BackColor = BackColor;
            child.ForeColor = ForeColor;
            if (child.IsHandleCreated) SetWindowTheme(child.Handle, child is TextBoxBase ? "" : theme, child is TextBoxBase ? "" : null);
            child.Invalidate();
        }
        Invalidate();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is WmCtlColorEdit or WmCtlColorStatic)
        {
            SetBkColor(m.WParam, ColorTranslator.ToWin32(BackColor));
            SetTextColor(m.WParam, ColorTranslator.ToWin32(ForeColor));
            m.Result = ThemeBrush(BackColor);
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (backgroundBrush != IntPtr.Zero) { DeleteObject(backgroundBrush); backgroundBrush = IntPtr.Zero; }
        base.Dispose(disposing);
    }

    private IntPtr ThemeBrush(Color color)
    {
        int value = color.ToArgb();
        if (backgroundBrush != IntPtr.Zero && backgroundBrushColor == value) return backgroundBrush;
        if (backgroundBrush != IntPtr.Zero) DeleteObject(backgroundBrush);
        backgroundBrush = CreateSolidBrush(ColorTranslator.ToWin32(color));
        backgroundBrushColor = value;
        return backgroundBrush;
    }

    [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(int colorRef);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")] private static extern int SetBkColor(IntPtr hdc, int colorRef);
    [DllImport("gdi32.dll")] private static extern int SetTextColor(IntPtr hdc, int colorRef);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr hwnd, string? subAppName, string? subIdList);
}

internal sealed class SlimScrollBar : Control
{
    private int maximum, largeChange = 1, value;
    private bool over, dragging;
    private int dragOffset;

    internal event EventHandler? ValueChanged;
    internal bool Horizontal { get; init; }
    internal int Maximum { get => maximum; set { maximum = Math.Max(0, value); Value = this.value; Invalidate(); } }
    internal int LargeChange { get => largeChange; set { largeChange = Math.Max(1, value); Invalidate(); } }
    internal int Value
    {
        get => value;
        set
        {
            int next = Math.Clamp(value, 0, maximum);
            if (this.value == next) return;
            this.value = next;
            ValueChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
    }

    internal SlimScrollBar()
    {
        Width = 11;
        Height = 11;
        Cursor = Cursors.Hand;
        TabStop = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    internal void ScrollBy(int amount) => Value += amount;

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || maximum == 0) return;
        var thumb = Thumb();
        int coordinate = Horizontal ? e.X : e.Y;
        if (thumb.Contains(e.Location)) { dragging = true; dragOffset = coordinate - (Horizontal ? thumb.Left : thumb.Top); Capture = true; }
        else Value = OffsetFrom(coordinate - (Horizontal ? thumb.Width : thumb.Height) / 2);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging) Value = OffsetFrom((Horizontal ? e.X : e.Y) - dragOffset);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        dragging = false;
        Capture = false;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(Appearance.Fill(Parent?.BackColor ?? Look.Canvas));
        if (maximum == 0) return;
        var track = ClientRectangle; track.Inflate(-this.U(2), -this.U(2));
        Look.Surface(e.Graphics, track, Math.Max(2, (Horizontal ? track.Height : track.Width) / 2f),
            Appearance.Dark ? Color.FromArgb(48, 46, 58) : Color.FromArgb(234, 231, 240));
        var thumb = Thumb();
        Look.Surface(e.Graphics, thumb, Math.Max(2, (Horizontal ? thumb.Height : thumb.Width) / 2f),
            over || dragging ? Appearance.Ink(Look.Purple) : Appearance.Fill(Look.Purple));
    }

    private Rectangle Thumb()
    {
        int track = Math.Max(1, (Horizontal ? Width : Height) - this.U(4));
        int thumbLength = Math.Clamp((int)Math.Round(track * (double)largeChange / (maximum + largeChange)), this.U(28), track);
        int travel = Math.Max(0, track - thumbLength);
        int offset = this.U(2) + (maximum == 0 ? 0 : (int)Math.Round(travel * (double)value / maximum));
        return Horizontal
            ? new Rectangle(offset, this.U(2), thumbLength, Math.Max(3, Height - this.U(4)))
            : new Rectangle(this.U(2), offset, Math.Max(3, Width - this.U(4)), thumbLength);
    }

    private int OffsetFrom(int thumbTop)
    {
        int track = Math.Max(1, (Horizontal ? Width : Height) - this.U(4));
        int thumbLength = Horizontal ? Thumb().Width : Thumb().Height;
        int travel = Math.Max(1, track - thumbLength);
        return (int)Math.Round(Math.Clamp(thumbTop - this.U(2), 0, travel) * (double)maximum / travel);
    }
}

internal sealed class AccountCard : RoundedPanel
{
    internal Slot Account { get; }
    private readonly bool active, previous, compact;
    private McpUsageDisplay usage = McpUsageDisplay.Loading;
    internal ActionButton Primary { get; }
    private readonly ActionButton more;
    private static readonly Color[] Colors = [Color.FromArgb(102, 75, 174), Color.FromArgb(34, 113, 135), Color.FromArgb(146, 86, 61), Color.FromArgb(60, 111, 83)];
    private readonly Font nameFont = Look.Font(11, true), subFont = Look.Font(8.6f), badgeFont = Look.Font(8, true);
    internal AccountCard(Slot slot, bool active, bool previous, Action primary, Action rename, bool compact = false)
    {
        this.compact = compact; this.active = active; this.previous = previous; Account = slot; AccessibleName = slot.Name; BackColor = Color.White;
        Primary = new ActionButton(active ? "打开 Pen" : "切换账号", active ? "open" : "swap") { Fill = active ? Look.Lilac : Color.White, Ink = Look.Purple, Stroke = active ? null : Look.Edge, AccessibleName = (active ? "打开 Pen" : "切换至 " + slot.Name) };
        more = new ActionButton("", "more") { AccessibleName = "编辑账号 " + slot.Name, Stroke = null };
        Primary.Click += (_, _) => primary(); more.Click += (_, _) => rename(); Controls.AddRange([Primary, more]);
    }
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e); if (Primary == null || more == null) return;
        int w = this.LogicalWidth();
        Primary.Bounds = compact ? this.R(w - 144, 60, 95, 31) : this.R(w - 111, 111, 95, 31);
        more.Bounds = this.R(w - 42, compact ? 22 : 13, 29, 28);
    }
    internal void SetUsage(McpUsageDisplay value)
    {
        usage = value;
        string text = UsageText(value), detail = value.Detail == null ? text : text + "：" + value.Detail;
        AccessibleDescription = detail;
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Appearance.Fill(Look.Canvas));
        var rect = ClientRectangle; rect.Inflate(-1, -1);
        Look.Surface(g, rect, this.U(12), Color.White, active ? Color.FromArgb(170, 149, 218) : Look.Edge);
        int w = this.LogicalWidth(); var hue = Colors[(uint)Account.Id.GetHashCode() % Colors.Length];
        var tile = Color.FromArgb(230 + hue.R / 12, 230 + hue.G / 12, 230 + hue.B / 12);
        Look.Surface(g, this.R(17, 17, 34, 34), this.U(10), tile);
        string initial = System.Globalization.StringInfo.GetNextTextElement(Account.Name).ToUpperInvariant();
        Look.Text(g, initial, nameFont, hue, this.R(17, 17, 34, 34), true);
        string caption = Account.Email ?? "尚未记录登录";
        string name = Account.Name.Equals(Account.Email, StringComparison.OrdinalIgnoreCase) ? Account.Name.Split('@')[0] : Account.Name;
        Look.Text(g, name, nameFont, Look.Ink, this.R(60, 13, compact ? w - 350 : w - 105, 25));
        Look.Text(g, caption, subFont, Look.Muted, this.R(60, 38, compact ? w - 350 : w - 80, 18));
        if (!compact) {
            using var edge = new Pen(Appearance.Fill(Color.FromArgb(239, 237, 244)));
            g.DrawLine(edge, this.U(17), this.U(66), Width - this.U(17), this.U(66));
        }
        DrawUsage(g, w);
        var tone = active ? Look.Green : (previous ? Look.Purple : Look.Muted); int width = active || previous ? 62 : 73;
        var badge = compact ? this.R(17, 66, width, 21) : this.R(17, 117, width, 21);
        Look.Surface(g, badge, this.U(10), active ? Color.FromArgb(229, 245, 237) : (previous ? Look.Lilac : Look.Canvas));
        Look.Text(g, active ? "使用中" : previous ? "上一个" : Account.Snapshot.HasValue ? "已记录" : "本地配置", badgeFont, tone, badge, true);
    }
    private void DrawUsage(Graphics g, int width)
    {
        int left = compact ? Math.Max(185, width - 330) : 17;
        int top = compact ? 12 : 73;
        int barWidth = compact ? 165 : Math.Max(80, width - 34);
        Look.Text(g, UsageText(usage), subFont, usage.State == McpUsageState.Failed ? Color.FromArgb(178, 82, 64) : Look.Muted,
            this.R(left, top, barWidth, 18));
        var track = this.R(left, top + 23, barWidth, 6);
        Look.Surface(g, track, this.U(3), Color.FromArgb(236, 233, 242));
        if (usage.State == McpUsageState.Available && usage.Limit is int limit)
        {
            double ratio = limit <= 0 ? 1 : Math.Clamp(usage.Used / (double)limit, 0, 1);
            int fill = Math.Max(ratio > 0 ? 3 : 0, (int)Math.Round(track.Width * ratio));
            if (fill > 0) Look.Surface(g, new Rectangle(track.X, track.Y, fill, track.Height), this.U(3),
                ratio >= .8 ? Color.FromArgb(216, 117, 72) : Look.Purple);
        }
        else if (usage.State == McpUsageState.Unlimited)
            Look.Surface(g, track, this.U(3), Color.FromArgb(88, 167, 124));
    }
    private static string UsageText(McpUsageDisplay value) => value.State switch
    {
        McpUsageState.Loading => "MCP 用量读取中…",
        McpUsageState.Available => $"MCP 活跃日  {value.Used} / {value.Limit}",
        McpUsageState.Unlimited => $"MCP 活跃日  {value.Used} 天 · 无限制",
        McpUsageState.Failed => "MCP 用量读取失败",
        _ => "暂无 MCP 用量"
    };
    protected override void Dispose(bool disposing) { if (disposing) { nameFont.Dispose(); subFont.Dispose(); badgeFont.Dispose(); } base.Dispose(disposing); }
}

internal sealed class EmptyAccounts : RoundedPanel
{
    private readonly bool searching;
    internal EmptyAccounts(bool searching)
    {
        this.searching = searching;
        AccessibleName = searching ? "没有匹配的账号" : "还没有已记录的账号";
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Appearance.Fill(Look.Canvas));
        Look.Surface(g, new Rectangle(1, 1, Width - 3, Height - 3), this.U(12), Color.White, Look.Edge);
        int w = this.LogicalWidth();
        Look.Surface(g, this.R(w / 2 - 16, 12, 32, 32), this.U(9), Look.Lilac);
        Look.Glyph(g, searching ? "search" : "archive", this.R(w / 2 - 9, 19, 18, 18), Look.Purple);
        Look.Text(g, AccessibleName!, Font, Look.Ink, this.R(10, 49, w - 20, 24), true);
        Look.Text(g, searching ? "换个名称或邮箱再试试。" : "在 Pen 中登录后，点击「记录当前账号」。", Font, Look.Muted, this.R(10, 75, w - 20, 22), true);
    }
}
