using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AgentHub;

internal sealed class TabChip : Control
{
    // 三态层次：默认无底色 / hover 浅灰 / 选中浅蓝+左侧条 / 分屏浅蓝底+蓝描边
    // 颜色统一由 UiTheme 提供，随系统明暗主题切换（选中态仍统一用蓝色，不按 Agent 的 Accent 区分）

    private AgentState _state = AgentState.Stopped;
    private string _status = "";
    private double _phase;
    private bool _selected;
    private bool _inSplit;
    private bool _hover;

    public string Key = "";
    public Color Accent = Color.Gray;
    public Icon? AppIcon = null;  // 从 exe 提取的应用图标
    public event EventHandler? Activated;
    public event EventHandler? DragStarted;   // 拖拽超过阈值时触发（用于 Dock 重排）
    public event EventHandler? DragMoved;
    public event EventHandler? DragEnded;
    public event EventHandler? HoverEntered;  // 供 Dock 联动放大计算相邻图标缩放
    public event EventHandler? HoverLeft;

    private bool _pressed;
    private bool _dragging;
    private Point _pressScreen;
    private const int DragThresholdPx = 6;

    public TabChip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw, true);
        Size = new Size(52, 52);
        Cursor = Cursors.Hand;
    }

    // 按当前 DPI 应用图标块尺寸与间距（主窗体在 DPI 变化时调用）
    public void ApplyDockMetrics()
    {
        Size = new Size(UiTheme.S(this, 52), UiTheme.S(this, 52));
        Margin = new Padding(0, 0, 0, UiTheme.S(this, 6));
        Invalidate();
    }

    private Font? _letterFont;
    private float _letterFontPt;
    private float _scale = 1.0f;
    private float _targetScale = 1.0f;
    private float _neighborTarget = 1.0f;

    private Font GetLetterFont(int iconSize)
    {
        // 字号按物理像素与当前 DPI 换算成磅值，保证高 DPI 下首字母比例一致
        var pt = Math.Max(1f, iconSize * 0.45f * 72f / DeviceDpi);
        if (_letterFont is null || Math.Abs(_letterFontPt - pt) > 0.05f)
        {
            _letterFont?.Dispose();
            _letterFontPt = pt;
            _letterFont = new Font("Microsoft YaHei UI", pt, FontStyle.Bold);
        }
        return _letterFont;
    }

    private int S(int px) => UiTheme.S(this, px);
    private float F(float px) => UiTheme.F(this, px);

    public void SetSelected(bool value)
    {
        if (_selected == value) return;
        _selected = value;
        Invalidate();
    }

    // 分屏态下标识参与同屏的标签（浅蓝底 + 左侧指示条），离开分屏自动清除
    public void SetSplit(bool value)
    {
        if (_inSplit == value) return;
        _inSplit = value;
        Invalidate();
        if (_hover) ShowTooltip();
    }

    public void SetState(AgentState value)
    {
        if (_state == value) return;
        _state = value;
        Invalidate();
    }

    public void SetStatus(string status)
    {
        if (_status == status) return;
        _status = status;
        // 悬停期间状态变化（启动中 → 已接管 / 失败）时同步刷新 tooltip
        if (_hover) ShowTooltip();
    }

    public void SetPhase(double value)
    {
        _phase = value;
        if (_state is AgentState.Running or AgentState.Starting) Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        // 只有左键点击才进入按下态，右键留给 ContextMenuStrip；点击/激活改到 MouseUp，
        // 以便区分“点击切换”和“按住拖拽重排”（拖拽不误触发打开 Agent）
        if (e.Button == MouseButtons.Left)
        {
            _pressed = true;
            _dragging = false;
            _pressScreen = Cursor.Position;
            HideTooltip();
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_pressed)
        {
            var pos = Cursor.Position;
            if (!_dragging &&
                (Math.Abs(pos.Y - _pressScreen.Y) >= DragThresholdPx ||
                 Math.Abs(pos.X - _pressScreen.X) >= DragThresholdPx))
            {
                _dragging = true;
                Capture = true;
                Cursor = Cursors.SizeAll;
                DragStarted?.Invoke(this, EventArgs.Empty);
            }
            if (_dragging) DragMoved?.Invoke(this, EventArgs.Empty);
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _pressed)
        {
            var wasDragging = _dragging;
            _pressed = false;
            _dragging = false;
            if (Capture) Capture = false;
            Cursor = Cursors.Hand;
            if (wasDragging) DragEnded?.Invoke(this, EventArgs.Empty);
            else Activated?.Invoke(this, EventArgs.Empty);
        }
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        var bgColor = UiTheme.WindowBack;
        using (var bg = new SolidBrush(bgColor))
            g.FillRectangle(bg, ClientRectangle);

        // Mac Dock 风格：缩放变换
        var centerX = Width / 2f;
        var centerY = Height / 2f;
        g.TranslateTransform(centerX, centerY);
        g.ScaleTransform(_scale, _scale);
        g.TranslateTransform(-centerX, -centerY);

        var pillInset = S(6);
        var pill = new Rectangle(pillInset, pillInset, Width - pillInset * 2, Height - pillInset * 2);
        using var pillPath = GdiPaths.Rounded(pill, S(12));

        // 三态层次：选中 > 分屏 > hover；默认不画底色，图标直接落在侧栏背景上
        Color? pillFill = _selected ? UiTheme.ActiveBackground
            : _inSplit ? UiTheme.SplitBackground
            : _hover ? UiTheme.HoverBackground
            : null;
        if (pillFill is Color fill)
        {
            using var fillBrush = new SolidBrush(fill);
            g.FillPath(fillBrush, pillPath);
        }
        if (_inSplit && !_selected)
        {
            using var borderPen = new Pen(UiTheme.SplitBorder, F(1f));
            g.DrawPath(borderPen, pillPath);
        }

        // 选中态：左侧指示条（统一蓝色）
        if (_selected)
        {
            using var bar = new SolidBrush(UiTheme.ActiveAccent);
            var barInset = S(8);
            g.FillRectangle(bar, pill.X, pill.Y + barInset, S(3), pill.Height - barInset * 2);
        }

        // 图标：使用 App 自己的图标（从 exe 提取）
        if (AppIcon != null)
        {
            var maxIcon = Math.Min(S(32), Math.Min(pill.Width, pill.Height) - S(12));
            var iconRect = new Rectangle(
                pill.X + (pill.Width - maxIcon) / 2,
                pill.Y + (pill.Height - maxIcon) / 2,
                maxIcon, maxIcon);

            // 绘制图标（带圆角裁剪）
            var state = g.Save();
            try
            {
                using var clip = GdiPaths.Rounded(iconRect, S(6));
                g.SetClip(clip);
                g.DrawIcon(AppIcon, iconRect);
            }
            finally { g.Restore(state); }
        }
        else
        {
            // fallback：用 Agent 自己的 Accent 做首字母色块，缺图标时也能按品牌色辨认
            var maxIcon = Math.Min(S(34), Math.Min(pill.Width, pill.Height) - S(10));
            var iconRect = new Rectangle(
                pill.X + (pill.Width - maxIcon) / 2,
                pill.Y + (pill.Height - maxIcon) / 2,
                maxIcon, maxIcon);

            var fallbackColor = Accent.A == 0 ? Color.FromArgb(96, 96, 104) : Accent;
            using (var iconPath = GdiPaths.Rounded(iconRect, S(8)))
            using (var iconBrush = new SolidBrush(fallbackColor))
                g.FillPath(iconBrush, iconPath);

            var letter = !string.IsNullOrEmpty(Text) ? Text[0].ToString().ToUpper() : "?";
            using var letterFormat = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            var letterColor = IsLight(fallbackColor) ? Color.FromArgb(40, 40, 48) : Color.White;
            using var letterBrush = new SolidBrush(letterColor);
            g.DrawString(letter, GetLetterFont(maxIcon), letterBrush, iconRect, letterFormat);
        }

        // 状态灯：右上角圆点（带描边环与图标/底色分离，Failed 叠加感叹号，Starting 呼吸）
        var dotColor = _state switch
        {
            AgentState.Attached => Color.FromArgb(52, 199, 89),
            AgentState.Running => Color.FromArgb(
                (int)(65 + 190 * ((Math.Sin(_phase) + 1) / 2.0)), 52, 199, 89),
            AgentState.Starting => Color.FromArgb(
                245, (int)(165 + 33 * ((Math.Sin(_phase) + 1) / 2.0)),
                (int)(36 + 45 * ((Math.Sin(_phase) + 1) / 2.0))),
            AgentState.Failed => UiTheme.Danger,
            _ => UiTheme.IsDark ? Color.FromArgb(140, 140, 150) : Color.FromArgb(120, 120, 128)
        };

        var dotSize = S(10);
        var dotInset = S(1);
        var dotRect = new Rectangle(
            pill.Right - dotSize - dotInset,
            pill.Y + dotInset,
            dotSize, dotSize);

        // 外圈描边：用所在底色（有底色用底色，否则侧栏背景色）隔开图标与状态点
        var ringColor = pillFill ?? bgColor;
        using (var ring = new SolidBrush(ringColor))
            g.FillEllipse(ring, dotRect.X - F(1.5f), dotRect.Y - F(1.5f),
                dotSize + F(3f), dotSize + F(3f));

        if (_state is AgentState.Attached or AgentState.Running or AgentState.Starting)
        {
            var glowAlpha = _state == AgentState.Attached ? 70
                : _state == AgentState.Running ? 40 : 45;
            using var glow = new SolidBrush(Color.FromArgb(glowAlpha, dotColor));
            g.FillEllipse(glow, dotRect.X - F(2.5f), dotRect.Y - F(2.5f),
                dotSize + F(5f), dotSize + F(5f));
        }

        using (var dot = new SolidBrush(dotColor))
            g.FillEllipse(dot, dotRect);

        if (_state == AgentState.Failed)
        {
            // 红色圆点内画白色感叹号，不只靠颜色区分失败态
            var cx = dotRect.X + dotSize / 2f;
            var cy = dotRect.Y + dotSize / 2f;
            using var markPen = new Pen(Color.White, F(1.6f))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawLine(markPen, cx, cy - F(2.8f), cx, cy + F(0.4f));
            using var markDot = new SolidBrush(Color.White);
            g.FillEllipse(markDot, cx - F(0.9f), cy + F(2.6f), F(1.8f), F(1.8f));
        }
    }

    private static bool IsLight(Color c) => (c.R * 0.299 + c.G * 0.587 + c.B * 0.114) > 170;

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        UpdateScaleTarget();
        ShowTooltip();
        Invalidate();
        HoverEntered?.Invoke(this, EventArgs.Empty);
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        UpdateScaleTarget();
        HideTooltip();
        Invalidate();
        HoverLeft?.Invoke(this, EventArgs.Empty);
        base.OnMouseLeave(e);
    }

    // 联动放大：邻居图标传入 1.0~1.15 的目标缩放（悬停自身由 _hover 提供 1.15）
    public void SetNeighborScale(float scale)
    {
        if (Math.Abs(_neighborTarget - scale) < 0.001f) return;
        _neighborTarget = scale;
        UpdateScaleTarget();
    }

    private void UpdateScaleTarget()
    {
        var target = Math.Max(_hover ? 1.15f : 1f, _neighborTarget);
        if (Math.Abs(_targetScale - target) < 0.0001f) return;
        _targetScale = target;
        DockAnimController.Register(this);
    }

    // 返回 true 表示动画仍在进行，false 表示已收敛可从调度器移除
    internal bool TickAnim()
    {
        var diff = _targetScale - _scale;
        if (Math.Abs(diff) < 0.01f)
        {
            if (_scale == _targetScale) return false;
            _scale = _targetScale;
            Invalidate();
            return false;
        }
        _scale += diff * 0.25f;  // 每帧移动 25%
        Invalidate();
        return true;
    }

    private void ShowTooltip()
    {
        if (string.IsNullOrEmpty(Text)) return;
        var text = string.IsNullOrEmpty(_status) ? Text : Text + Environment.NewLine + _status;
        if (_inSplit) text += "（分屏中）";
        DockToolTip.Show(this, text);
    }

    private void HideTooltip() => DockToolTip.Hide(this);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DockAnimController.Unregister(this);
            HideTooltip();
            _letterFont?.Dispose();
            // AppIcon 是从 exe 提取的独立 GDI 图标对象（Icon.ExtractAssociatedIcon 每次返回新实例），
            // 不释放则每移除一个 Agent 泄漏一个图标句柄
            AppIcon?.Dispose();
            AppIcon = null;
        }
        base.Dispose(disposing);
    }
}

// Dock 共享 ToolTip：单个实例 + OwnerDraw 自绘深色卡片，避免每个图标各建一个系统 ToolTip
// （系统 ToolTip 非 OwnerDraw 会忽略 BackColor/ForeColor，且 Active 开关强显容易闪烁）
internal static class DockToolTip
{
    private static readonly Font TipFont = new("Microsoft YaHei UI", 9f);
    private static readonly ToolTip Tip = Create();
    private static string _currentText = "";

    private static ToolTip Create()
    {
        var tip = new ToolTip
        {
            OwnerDraw = true,
            InitialDelay = 250,
            ReshowDelay = 80,
            AutoPopDelay = 5000
        };
        tip.Popup += (_, e) =>
        {
            var text = _currentText;
            var size = TextRenderer.MeasureText(text, TipFont, new Size(300, 0),
                TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
            e.ToolTipSize = new Size(Math.Min(340, size.Width + 22), size.Height + 16);
        };
        tip.Draw += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, e.Bounds.Width, e.Bounds.Height);
            using (var bg = new SolidBrush(UiTheme.ToolTipBack))
                g.FillRectangle(bg, rect);
            using (var border = new Pen(UiTheme.ToolTipBorder))
                g.DrawRectangle(border, 0, 0, rect.Width - 1, rect.Height - 1);
            TextRenderer.DrawText(g, e.ToolTipText ?? "", TipFont,
                new Rectangle(11, 8, rect.Width - 22, rect.Height - 16),
                UiTheme.ToolTipText,
                TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
        };
        return tip;
    }

    public static void Show(Control owner, string text)
    {
        if (string.IsNullOrEmpty(text) || !owner.IsHandleCreated) return;
        try
        {
            // 显示在图标右侧，避免系统 ToolTip 的延迟与 Active 开关闪烁
            _currentText = text;
            Tip.Show(text, owner, new Point(owner.Width + 6, 2), 5000);
        }
        catch { }
    }

    public static void Hide(Control owner)
    {
        try { Tip.Hide(owner); } catch { }
    }
}