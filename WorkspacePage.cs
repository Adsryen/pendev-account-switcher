using System.Drawing.Drawing2D;

namespace PenAccounts;

internal class WorkspacePage : UserControl
{
    private readonly TableLayoutPanel stack = new() { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(26, 22, 26, 14) };
    private readonly SlimScrollBar scroll = new() { Visible = false };
    private bool arranging;
    internal static long LastLayoutMilliseconds;
    internal bool HorizontalScrollBarVisible => HorizontalScroll.Visible;
    private int lastLayoutWidth;
    private readonly List<TableLayoutPanel> deferred = new();
    protected WorkspacePage(string title, string description)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.CacheText, true);
        SuspendLayout();
        AccessibleName = title + " 页面"; BackColor = Look.Canvas; AutoScroll = false;
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.AddRange([stack, scroll]);
        stack.SuspendLayout();
        scroll.ValueChanged += (_, _) => stack.Top = -scroll.Value;
        stack.SizeChanged += (_, _) => UpdateScroll();
        Append(stack, Caption(title, 22, true), 3);
        Append(stack, Caption(description), 18);
    }
    protected void FinishLayout()
    {
        var layoutWatch = System.Diagnostics.Stopwatch.StartNew();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        for (int i = deferred.Count - 1; i >= 0; i--) deferred[i].ResumeLayout(true);
        stack.ResumeLayout(true);
        ResumeLayout(true);
        UpdateScroll();
        layoutWatch.Stop();
        LastLayoutMilliseconds = layoutWatch.ElapsedMilliseconds;
    }
    /// <summary>标签页切换后内容高度变了，需要重算滚动条。</summary>
    internal void Relayout() => UpdateScroll();
    protected override void OnResize(EventArgs e) { base.OnResize(e); UpdateScroll(); }
    // 页面在隐藏状态下被改过尺寸时，显示时不会再收到 Resize，需要主动重排一次。
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    private const int WmSetRedraw = 0x000B;

    /// <summary>切页时冻结重绘，避免"先背景后控件"的中间帧，布局完成后一次性刷新。</summary>
    internal void FreezeRedraw()
    {
        if (IsHandleCreated) SendMessage(Handle, WmSetRedraw, IntPtr.Zero, IntPtr.Zero);
    }

    internal void ThawRedraw()
    {
        if (!IsHandleCreated) return;
        SendMessage(Handle, WmSetRedraw, (IntPtr)1, IntPtr.Zero);
        Invalidate(true);
        Update();
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && ClientSize.Width != lastLayoutWidth) { UpdateScroll(); PerformLayout(); }
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (scroll.Visible)
        {
            scroll.ScrollBy(-Math.Sign(e.Delta) * this.U(56));
            if (e is HandledMouseEventArgs handled) handled.Handled = true;
        }
        base.OnMouseWheel(e);
    }
    private void UpdateScroll()
    {
        if (arranging || ClientSize.Width < 1 || ClientSize.Height < 1) return;
        arranging = true;
        try
        {
            int gutter = this.U(16);
            // 始终预留滚动条宽度，各页内容宽度才不会因为有没有滚动条而差 16px。
            int width = Math.Max(1, ClientSize.Width - gutter);
            // AutoSize 的容器会按内容收缩：把最小/最大宽度都钉在容器宽度上，宽度才跟着窗口走。
            stack.MinimumSize = new Size(width, 0);
            stack.MaximumSize = new Size(width, 0);
            stack.PerformLayout();
            int contentHeight = stack.PreferredSize.Height;
            bool needed = contentHeight > ClientSize.Height;
            width = Math.Max(1, ClientSize.Width - gutter);
            // AutoSize 的容器会按内容收缩：把最小/最大宽度都钉在容器宽度上，宽度才跟着窗口走。
            stack.MinimumSize = new Size(width, 0);
            stack.MaximumSize = new Size(width, 0);
            stack.PerformLayout();
            contentHeight = stack.PreferredSize.Height;
            scroll.Visible = needed;
            scroll.Bounds = new Rectangle(ClientSize.Width - this.U(13), this.U(8), this.U(10), Math.Max(1, ClientSize.Height - this.U(16)));
            scroll.LargeChange = ClientSize.Height;
            scroll.Maximum = Math.Max(0, contentHeight - ClientSize.Height);
            stack.SetBounds(0, -scroll.Value, width, contentHeight);
            lastLayoutWidth = ClientSize.Width;
            stack.BringToFront();
            scroll.BringToFront();
        }
        finally { arranging = false; }
    }
    protected TableLayoutPanel Section(string title, string icon, string tag = "")
    {
        var card = new SectionPanel { Padding = new Padding(18, 13, 18, 9) };
        card.SuspendLayout();
        deferred.Add(card);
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
    protected void Append(TableLayoutPanel target, Control child, int gap = 6)
    {
        if (!deferred.Contains(target)) { target.SuspendLayout(); deferred.Add(target); }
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
