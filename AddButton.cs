using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AgentHub;

// 侧边栏列表末尾的「+」按钮：Mac Dock 风格，点击打开可添加的 Agent 选择列表
internal sealed class AddButton : Control
{
    private bool _hover;

    public AddButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Size = new Size(52, 52);
    }

    public void ApplyDockMetrics()
    {
        Size = new Size(UiTheme.S(this, 52), UiTheme.S(this, 52));
        Invalidate();
    }

    private int S(int px) => UiTheme.S(this, px);
    private float F(float px) => UiTheme.F(this, px);

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var bg = new SolidBrush(UiTheme.WindowBack))
            g.FillRectangle(bg, ClientRectangle);

        var inset = S(6);
        var pill = new Rectangle(inset, inset, Width - inset * 2, Height - inset * 2);
        using var path = GdiPaths.Rounded(pill, S(12));
        using var brush = new SolidBrush(_hover ? UiTheme.AddButtonHover : UiTheme.AddButtonBack);
        g.FillPath(brush, path);

        // + 号：两条等长线段，圆头
        var cx = pill.X + pill.Width / 2f;
        var cy = pill.Y + pill.Height / 2f;
        using var pen = new Pen(UiTheme.WindowText, F(2.4f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        var arm = F(8f);
        g.DrawLine(pen, cx - arm, cy, cx + arm, cy);
        g.DrawLine(pen, cx, cy - arm, cx, cy + arm);
    }
}
