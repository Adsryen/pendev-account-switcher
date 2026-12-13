namespace PenAccounts;

/// <summary>
/// 切页时先贴一张预渲染快照，真实页面在它背后完成绘制，
/// 这样用户看到的是瞬时的页面切换，而不是逐控件刷出来的过程。
/// </summary>
internal sealed class SnapshotLayer : Control
{
    private Bitmap? image;

    internal SnapshotLayer()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        Visible = false;
        BackColor = Look.Canvas;
    }

    internal Bitmap? Image
    {
        get => image;
        set { image = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (image == null)
        {
            e.Graphics.Clear(Look.Canvas);
            return;
        }
        e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        e.Graphics.DrawImage(image, new Rectangle(0, 0, Width, Height));
    }
}
