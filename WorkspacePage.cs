using System.Drawing.Drawing2D;

namespace PenAccounts;

internal class WorkspacePage : UserControl
{
    private readonly TableLayoutPanel stack = new() { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, Padding = new Padding(26, 22, 26, 14) };
    protected WorkspacePage(string title, string description)
    {
        SuspendLayout();
        AccessibleName = title + " 页面"; BackColor = Look.Canvas; AutoScroll = true;
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(stack);
        Append(stack, Caption(title, 22, true), 3);
        Append(stack, Caption(description), 18);
    }
    protected void FinishLayout()
    {
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);
    }
    protected TableLayoutPanel Section(string title, string icon, string tag = "")
    {
        var card = new SectionPanel { Padding = new Padding(18, 13, 18, 9) };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var head = new TableLayoutPanel { Dock = DockStyle.Top, Height = 32, RowCount = 1, ColumnCount = 3, Margin = Padding.Empty };
        head.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var mark = new Panel { Dock = DockStyle.Left, Size = new Size(31, 30), Margin = Padding.Empty };
        mark.Paint += (_, e) => {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Look.Surface(e.Graphics, mark.R(0, 0, 30, 30), mark.U(9), Look.Lilac);
            Look.Glyph(e.Graphics, icon, mark.R(6, 6, 18, 18), Look.Purple);
        };
        head.Controls.Add(mark, 0, 0); head.Controls.Add(Caption(title, 12, true), 1, 0); head.Controls.Add(Caption(tag, 9), 2, 0);
        Append(card, head, 10); Append(stack, card, 12);
        return card;
    }
    protected static Label Caption(string text = "", float size = 9.25f, bool strong = false) => new() {
        Text = text, Font = Look.Font(size, strong), ForeColor = strong ? Look.Ink : Look.Muted, AutoSize = true,
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty, UseMnemonic = false
    };
    protected static void Append(TableLayoutPanel target, Control child, int gap = 6)
    {
        int row = target.RowCount++;
        target.RowStyles.Add(new RowStyle(SizeType.AutoSize)); child.Margin = new Padding(0, 0, 0, gap); target.Controls.Add(child, 0, row);
    }
    protected static FlowLayoutPanel Row(params Control[] children)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, Margin = Padding.Empty, WrapContents = true };
        foreach (var child in children) { child.Margin = new Padding(0, 2, 8, 2); row.Controls.Add(child); }
        return row;
    }
    protected static ActionButton Action(string text, string glyph, int width, bool primary = false) => new(text, glyph) {
        Size = new Size(width, 33), Fill = primary ? Look.Purple : Color.White, Ink = primary ? Color.White : Look.Ink, Stroke = primary ? null : Look.Edge
    };
    private sealed class SectionPanel : TableLayoutPanel
    {
        internal SectionPanel()
        {
            DoubleBuffered = true; ResizeRedraw = true; ColumnCount = 1; AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink; Dock = DockStyle.Top; BackColor = Color.White;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Appearance.Fill(Look.Canvas)); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Look.Surface(e.Graphics, new Rectangle(1, 1, Width - 3, Height - 3), this.U(12), Color.White, Look.Edge);
        }
    }
}
