using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows.Forms;

namespace AgentHub;

internal sealed partial class MainForm : Form
{
    // 单个 Agent 的全部 UI 资源收敛在一处，消除多套并行集合的手工同步
    private sealed record AgentUi(AgentDef Def, AgentHost Host, TabChip Chip, Label Hint, Panel Panel);

    private readonly string _configPath;
    private readonly NotifyIcon _tray = new();
    private readonly ContextMenuStrip _trayMenu = new();
    private readonly ToolStripMenuItem _trayShow = new("显示主窗口");
    private readonly ToolStripMenuItem _trayAutoStart = new("开机自启（登录后在托盘运行）");
    private bool _startHidden;
    private bool _allowVisible;
    private bool _exiting;
    private bool _built;
    private bool _uiInitialized;
    private bool _trayHintShown;
    private UiState? _savedState;
    private readonly Panel _content = new();
    private AddAgentPanel _addPanel = null!;
    private bool _addPanelPinned;
    private readonly Dictionary<string, AgentUi> _agents = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _keys = new();   // 顺序唯一真值源：配置序列化、标签顺序、热键索引均以此为准
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly System.Windows.Forms.Timer _anim = new();
    private readonly System.Windows.Forms.Timer _focusTimer = new();
    private double _phase;

    private Panel _sideBar = null!;
    private readonly Panel _statusBar = new();
    private readonly Label _statusLabel = new();
    private Panel _statusDivider = null!;
    private Panel _sideDivider = null!;
    private FlowLayoutPanel _chipFlow = null!;
    private Panel _chipViewport = null!;
    private Panel _addDock = null!;
    private Panel _dockScrollThumb = null!;
    private AddButton _addButton = null!;
    private readonly ToolTip _addTip = new();
    // Dock 自绘细滚动条状态：_dockScroll 为当前纵向偏移，_dockMaxScroll/_dockThumbTravel 供拖拽换算
    private int _dockScroll;
    private int _dockMaxScroll;
    private int _dockThumbTravel;
    private bool _dockScrollDragging;
    private int _dockDragStartY;
    private int _dockDragStartScroll;
    // Dock 交互：拖拽重排状态 + 当前悬停图标（供相邻联动放大）
    private TabChip? _dragChip;
    private List<string>? _dragOrderBefore;
    private int _dragSelectedBefore;
    private TabChip? _hoverChip;
    private TableLayoutPanel _splitGrid = null!;
    private readonly Panel[] _cells = new Panel[4];
    private readonly Label[] _cellHint = new Label[4];
    private readonly List<string> _splitKeys = new();

    private int _selected;
    private bool _ready;
    private bool _layoutBusy;
    private string? _startupKey;
    private string? _configWarnings;
    // 全局热键注册冲突提示：独立于配置警告（标题与处理方式不同），且只提示一次
    private string? _hotkeyWarning;
    private bool _hotkeyWarningShown;
    // 冲突组合清单：对话框只弹一次，用户可能错过；状态栏常驻显示，保证「按了没反应」有据可查
    private readonly List<string> _hotkeyConflicts = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private const int HotKeyBaseId = 0xA100;
    private readonly HashSet<int> _registeredHotKeys = new();
    private IntPtr _hotKeyHandle;
    private static readonly Font MenuFont = new("Microsoft YaHei UI", 9f);
    private static readonly Font HintFont = new("Microsoft YaHei UI", 10f);

    private long _lastResizeFix;
    private Native.POINT _lastPointer;
    private IntPtr _lastPointerHwnd;
    private bool _pointerChecked;

    public MainForm(bool startHidden = false)
    {
        _configPath = AppPaths.ConfigPath;
        _startHidden = startHidden;
        _allowVisible = !startHidden;
        _savedState = UiState.Load();
        AutoStart.RepairPathIfEnabled();
        AppPaths.MigrateLegacyConfig();

        Text = "AgentHub — 多 Agent 工作台";
        Icon = AppIcon.Load();
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1100, 620);
        Size = new Size(1440, 900);
        if (_savedState is not null) ApplySavedWindow(_savedState);
        // 跟随系统明暗主题（UiTheme 轮询 Theme 变化，Default Control 颜色随主题）
        BackColor = UiTheme.WindowBack;
        ForeColor = UiTheme.WindowText;
        KeyPreview = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        DoubleBuffered = true;

        _content.Dock = DockStyle.Fill;
        _content.BackColor = UiTheme.Surface; // 嵌入窗口未铺满处显示主题内容底色
        _content.Margin = new Padding(0);
        _content.Padding = new Padding(0);

        BuildSideBar();
        BuildStatusBar();

        // Dock 按添加的倒序布局：状态条占底部 → 边栏占左侧 → 内容区填满剩余
        Controls.Add(_content);
        Controls.Add(_sideBar);
        Controls.Add(_statusBar);

        _addPanel = new AddAgentPanel(() => _agents.Values.Select(ui => ui.Def).ToList(), AddNewAgent);
        _content.Controls.Add(_addPanel);

        KeyDown += OnKeyDown;
        Load += (_, _) => EnsureBuilt();
        Shown += OnShownHandler;
        FormClosing += OnClosing;
        DpiChanged += (_, _) => ApplyDockMetrics();
        BuildTray();
        ApplyTheme();
        ApplyDockMetrics();

        _timer.Interval = 2000;
        _timer.Tick += (_, _) =>
        {
            // 关闭竞态：Timer.Stop() 只阻止后续触发，已经入队的 WM_TIMER 消息仍会被处理。
            // 若此时窗体已被 Dispose，回调里访问控件会抛 ObjectDisposedException。
            if (IsDisposed || Disposing) return;
            if (UiTheme.Refresh()) ApplyTheme();
            RefreshAllStates();
        };
        _timer.Start();

        _anim.Interval = 60;
        _anim.Tick += (_, _) =>
        {
            if (IsDisposed || Disposing) return;
            TickBreathing();
        };

        _focusTimer.Interval = 250;
        _focusTimer.Tick += (_, _) =>
        {
            if (IsDisposed || Disposing) return;
            KeepPointerFocus();
        };
        _focusTimer.Start();
    }

    // 开机自启（--autostart）时先不显示窗体，只创建句柄与托盘图标；首次从托盘唤起才真正显示
    protected override void SetVisibleCore(bool value)
    {
        if (!_allowVisible)
        {
            value = false;
            if (!IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    private void EnsureBuilt()
    {
        if (_built) return;
        _built = true;
        BuildAgents();
    }

    /// <summary>
    /// 窗体可见时提示全局热键冲突（若曾发生）。
    /// 独立于初始化流程：开机自启（--autostart）时窗体不显示、初始化不执行，
    /// 提示会一直挂着，直到用户从托盘唤起才有机会看到。
    /// </summary>
    private void ShowHotKeyWarningIfAny()
    {
        if (_hotkeyWarning is null) return;
        var msg = _hotkeyWarning;
        _hotkeyWarning = null;
        try
        {
            MessageBox.Show(this, msg, "AgentHub 全局热键",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch { }
    }

    // 最小化到托盘：不退出进程、不脱离已嵌入的 Agent
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized && _allowVisible && Visible && !_exiting)
            BeginInvoke(new Action(() => HideToTray(showHint: true)));
    }

    private void ApplySavedWindow(UiState state)
    {
        if (state.Width is int w && state.Height is int h &&
            w >= MinimumSize.Width && h >= MinimumSize.Height)
        {
            if (state.X.HasValue && state.Y.HasValue)
            {
                var probe = new Rectangle(state.X.Value, state.Y.Value, w, h);
                if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(probe)))
                {
                    StartPosition = FormStartPosition.Manual;
                    Location = new Point(state.X.Value, state.Y.Value);
                }
            }
            Size = new Size(w, h);
        }
        if (state.Maximized) WindowState = FormWindowState.Maximized;
    }

    private void SaveUiState()
    {
        if (!_built) return;
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        new UiState
        {
            SelectedKey = _selected >= 0 && _selected < _keys.Count ? _keys[_selected] : null,
            SplitKeys = _splitKeys.ToList(),
            InSplit = _splitGrid?.Visible == true,
            X = bounds.X,
            Y = bounds.Y,
            Width = bounds.Width,
            Height = bounds.Height,
            Maximized = WindowState == FormWindowState.Maximized
        }.Save();
    }

    // 窗体关闭后后台异步链仍可能触发 Changed，统一在此拦截，避免 BeginInvoke 抛 ObjectDisposedException
    private void SafeBeginInvoke(Action action)
    {
        if (_shutdownCts.IsCancellationRequested || IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(action); }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    // 按当前显示器 DPI 重算 Dock / 状态栏 / 最小窗口尺寸（PerMonitorV2 下跨屏时由 DpiChanged 触发）
    private void ApplyDockMetrics()
    {
        if (_sideBar is null || _chipFlow is null) return;
        MinimumSize = new Size(UiTheme.S(this, 1100), UiTheme.S(this, 620));
        _sideBar.Width = UiTheme.S(this, 68);
        _chipFlow.Padding = new Padding(
            UiTheme.S(this, 8), UiTheme.S(this, 10), UiTheme.S(this, 8), UiTheme.S(this, 6));
        _addDock.Height = UiTheme.S(this, 66);
        _statusBar.Height = UiTheme.S(this, 26);
        _statusLabel.Padding = new Padding(UiTheme.S(this, 12), 0, UiTheme.S(this, 12), 0);
        _dockScrollThumb.Width = UiTheme.S(this, 4);
        _sideDivider.Width = 1;
        _statusDivider.Height = 1;
        foreach (var ui in _agents.Values)
            ui.Chip.ApplyDockMetrics();
        _addButton?.ApplyDockMetrics();
        _addPanel?.ApplyLayout();
        CenterAddButton();
        UpdateDockScroll();
    }

    private void BuildStatusBar()
    {
        _statusBar.Dock = DockStyle.Bottom;
        _statusBar.Height = 26;
        _statusBar.BackColor = UiTheme.WindowBack;
        _statusBar.Margin = new Padding(0);
        _statusBar.Padding = new Padding(0);

        _statusLabel.Dock = DockStyle.Fill;
        _statusLabel.Font = MenuFont;
        _statusLabel.ForeColor = UiTheme.TextMuted;
        _statusLabel.Padding = new Padding(UiTheme.S(this, 12), 0, UiTheme.S(this, 12), 0);
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        _statusLabel.AutoEllipsis = true;
        _statusBar.Controls.Add(_statusLabel);

        // 顶部分隔线用独立 1px Panel（放在 label 之后添加，Dock 倒序布局时先占顶部），
        // 避免画在 _statusBar.Paint 里被填满的 label 盖住
        _statusDivider = new Panel
        {
            Dock = DockStyle.Top,
            Height = 1,
            BackColor = UiTheme.Border,
            Margin = new Padding(0)
        };
        _statusBar.Controls.Add(_statusDivider);
    }

    // 应用明暗主题到主窗体与全部 Dock/菜单/对话控件
    private void ApplyTheme()
    {
        var back = UiTheme.WindowBack;
        BackColor = back;
        ForeColor = UiTheme.WindowText;
        UiTheme.ApplyTitleBar(Handle);
        _content.BackColor = Color.White;
        _sideBar.BackColor = back;
        _chipViewport.BackColor = back;
        _chipFlow.BackColor = back;
        _addDock.BackColor = back;
        _addDock.Invalidate();
        _dockScrollThumb.BackColor = back;
        _dockScrollThumb.Invalidate();
        _sideDivider.BackColor = UiTheme.Border;
        _statusBar.BackColor = back;
        _statusLabel.ForeColor = UiTheme.TextMuted;
        _statusDivider.BackColor = UiTheme.Border;
        _addPanel?.ApplyTheme();
        foreach (var ui in _agents.Values)
        {
            ui.Panel.BackColor = Color.White;
            ui.Hint.ForeColor = UiTheme.TextMuted;
            ui.Chip.Invalidate();
        }
        if (_splitGrid is not null) _splitGrid.BackColor = back;
        foreach (var c in _cells)
            if (c is not null) c.BackColor = UiTheme.Surface;
        foreach (var h in _cellHint)
            if (h is not null) h.ForeColor = UiTheme.TextMuted;
        // 托盘菜单常驻，需手动同步主题配色与自绘渲染器
        _trayMenu.BackColor = UiTheme.MenuBack;
        _trayMenu.ForeColor = UiTheme.MenuText;
        foreach (ToolStripItem item in _trayMenu.Items)
            item.ForeColor = UiTheme.MenuText;
        _trayMenu.Renderer = new EdgeMenuRenderer();
        UpdateStatus();
        UpdateDockScroll();
    }

    // 单一状态出口：直接渲染 AgentHost.Status，避免硬编码文案与状态真值源漂移
    private void UpdateStatus()
    {
        string text;
        var color = UiTheme.TextMuted;

        if (_keys.Count == 0)
        {
            text = "在右侧点选扫描到的 Agent，或选择快捷方式 / exe，添加第一个";
        }
        else if (_selected >= _keys.Count)
        {
            text = "分屏中：" + string.Join(" / ", _splitKeys.Select(k =>
                _agents.TryGetValue(k, out var ui) ? ui.Def.Title : k));
        }
        else
        {
            var host = _agents[_keys[_selected]].Host;
            text = host.Def.Title + " — " + host.Status;
            if (host.State == AgentState.Failed) color = UiTheme.Danger;
            else if (host.PendingConfirm || host.State == AgentState.Starting)
                color = UiTheme.Warning;
        }

        // 全局热键冲突常驻提示：对话框只弹一次，用户可能当时没注意（开机自启时窗体还不显示），
        // 状态栏是唯一可靠出口 —— 否则热键失效就退化成「按了没反应，且无从排查」。
        // 文案必须短：状态栏 AutoEllipsis，过长会被省略号截掉。
        if (_hotkeyConflicts.Count > 0)
        {
            text += _hotkeyConflicts.Count == 1
                ? "　·　全局热键 " + _hotkeyConflicts[0] + " 被占用"
                : "　·　" + _hotkeyConflicts.Count + " 个全局热键被占用";
            // 只在无其它告警时改色，避免用 Warning 盖掉当前 Agent 的 Danger/Starting 提示
            if (color == UiTheme.TextMuted) color = UiTheme.Warning;
        }

        if (_statusLabel.Text != text) _statusLabel.Text = text;
        if (_statusLabel.ForeColor != color) _statusLabel.ForeColor = color;
    }

    private void ShowAddPanel()
    {
        if (!_ready) return;
        _addPanelPinned = true;
        _addPanel.Visible = true;
        _addPanel.BringToFront();
        _addPanel.RefreshScan();
        UpdateTabHints();
        UpdateStatus();
        _addPanel.FocusPrimary();
    }

    private void AddNewAgent(AgentDef def)
    {
        if (string.IsNullOrWhiteSpace(def.Key) || _agents.ContainsKey(def.Key))
        {
            MessageBox.Show(this, $"「{def.Title}」已经在当前列表中，无需重复添加。",
                "添加 Agent", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // 先加入 UI 再持久化；保存失败则回滚，避免配置与界面脱节
        AddAgentToUi(def);
        try
        {
            SaveAgentDefs();
        }
        catch (Exception ex)
        {
            RemoveAgentUi(def.Key);
            MessageBox.Show(this,
                "保存 agents.json 失败：" + Environment.NewLine + ex.Message + Environment.NewLine +
                "该 Agent 未添加。",
                "添加 Agent", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _addPanelPinned = false;
        RefreshAllStates();
        // 选中新加入的标签，但不自动拉起进程（由用户点「打开」再启动）
        SelectIndex(_keys.Count - 1, autoStart: false);
    }

    private void SaveAgentDefs(IEnumerable<string>? keys = null)
    {
        var list = (keys ?? _keys).Select(k => _agents[k].Def).ToList();
        var json = JsonSerializer.Serialize(list, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        // 原子写 + 主备轮转：tmp→main 一步完成，替换瞬间旧主文件轮转到 .bak（File.Replace 原子替换，
        // 既避免写一半损坏 agents.json，也避免旧做法"先 Copy 轮转"在坏主文件场景下污染唯一好备份）
        ConfigStore.SaveAtomic(_configPath, json + Environment.NewLine);
    }

    // 菜单项闭包捕获所属 host，不依赖 _selected：右键未选中的标签也不会操作错 Agent
    private ContextMenuStrip CreateChipContextMenu(AgentHost host)
    {
        var menu = CreateBaseMenu();

        AddMenuItem(menu, "打开", MakeGlyph("open"), async (_, _) => await host.EnsureStartedAsync(_shutdownCts.Token));
        AddMenuItem(menu, "关闭", MakeGlyph("close"), (_, _) => CloseAgent(host));
        AddMenuItem(menu, "脱离", MakeGlyph("detach"), (_, _) => host.Detach());

        menu.Items.Add(new ToolStripSeparator());

        AddMenuItem(menu, "重启", MakeGlyph("restart"), async (_, _) => await RestartAgentAsync(host));
        AddMenuItem(menu, "重连", MakeGlyph("reconnect"), async (_, _) => await ReattachAsync(host));

        menu.Items.Add(new ToolStripSeparator());

        AddMenuItem(menu, "分屏", MakeGlyph("split"), (_, _) => PromptSplitAsync());
        AddMenuItem(menu, "编辑", MakeGlyph("edit"), (_, _) => EditAgent(host));
        AddMenuItem(menu, "移除", MakeGlyph("remove"), (_, _) => RemoveAgent(host));

        return menu;
    }

    private static ContextMenuStrip CreateBaseMenu()
    {
        var menu = new ContextMenuStrip
        {
            RenderMode = ToolStripRenderMode.Professional,
            BackColor = UiTheme.MenuBack,
            ForeColor = UiTheme.MenuText,
            Font = MenuFont,
            Padding = new Padding(6, 4, 6, 4),           // 菜单四周留白
            AutoSize = true,
            ShowImageMargin = false                     // 关掉默认图标列，避免与渲染器重复绘制
        };
        menu.Renderer = new EdgeMenuRenderer();
        return menu;
    }

    private static ToolStripMenuItem AddMenuItem(ContextMenuStrip menu, string text, Image? icon, EventHandler handler)
    {
        var item = new ToolStripMenuItem(text, icon, handler)
        {
            // 内边距交给渲染器统一控制（图标+文字同行垂直居中）
            Padding = new Padding(0, 8, 24, 8),
            Margin = new Padding(0),
            Font = MenuFont,
            ForeColor = UiTheme.MenuText,
            ImageScaling = ToolStripItemImageScaling.None,
            TextAlign = ContentAlignment.MiddleLeft
        };
        menu.Items.Add(item);
        return item;
    }

    // ===== 线性图标：GDI+ 手绘 16×16 单色线条 =====
    private static readonly Dictionary<string, Image> GlyphCache = new();

    // 菜单关闭时 ToolStripMenuItem.Image 不会被释放，这里按 kind 缓存，进程内只绘制一次
    private static Image? MakeGlyph(string kind)
    {
        lock (GlyphCache)
        {
            // 按主题分键缓存：明/暗各一套图标，主题切换时下次取用即自动换色
            var cacheKey = kind + (UiTheme.IsDark ? ":d" : ":l");
            if (GlyphCache.TryGetValue(cacheKey, out var cached)) return cached;
            var glyph = DrawGlyph(kind);
            if (glyph is not null) GlyphCache[cacheKey] = glyph;
            return glyph;
        }
    }

    private static Image? DrawGlyph(string kind)
    {
        var bmp = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var pen = new Pen(UiTheme.GlyphColor, 1.4f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        switch (kind)
        {
            case "open":   // 进入容器箭头
                g.DrawRectangle(pen, 3, 2, 10, 12);
                g.DrawLine(pen, 6, 8, 12, 8);
                g.DrawLine(pen, 10, 6, 12, 8);
                g.DrawLine(pen, 10, 10, 12, 8);
                break;
            case "close":  // 叉号
                g.DrawLine(pen, 4, 4, 12, 12);
                g.DrawLine(pen, 12, 4, 4, 12);
                break;
            case "detach": // 窗口弹出（方块 + 右上箭头）
                g.DrawRectangle(pen, 2, 5, 9, 9);
                g.DrawLine(pen, 8, 2, 14, 2);
                g.DrawLine(pen, 14, 2, 14, 8);
                g.DrawLine(pen, 14, 2, 8, 8);
                break;
            case "restart": // 循环箭头
                g.DrawArc(pen, 3, 3, 10, 10, -60, 240);
                g.DrawLine(pen, 11, 2, 13, 5);
                g.DrawLine(pen, 13, 5, 10, 6);
                break;
            case "reconnect": // 双弧循环
                g.DrawArc(pen, 3, 3, 10, 10, 120, 240);
                g.DrawLine(pen, 5, 14, 3, 11);
                g.DrawLine(pen, 3, 11, 6, 10);
                break;
            case "split":  // 左右分屏方块
                g.DrawRectangle(pen, 2, 3, 12, 10);
                g.DrawLine(pen, 8, 3, 8, 13);
                break;
            case "edit":   // 铅笔
                g.DrawLine(pen, 3, 12, 10, 5);
                g.DrawLine(pen, 10, 5, 13, 2);
                g.DrawLine(pen, 13, 2, 14, 3);
                g.DrawLine(pen, 14, 3, 11, 6);
                g.DrawLine(pen, 3, 12, 5, 13);
                break;
            case "remove": // 减号圆圈
                g.DrawEllipse(pen, 2, 2, 12, 12);
                g.DrawLine(pen, 5, 8, 11, 8);
                break;
        }

        pen.Dispose();
        return bmp;
    }

    // ===== Edge 风格渲染器：悬浮圆角高亮 + 子菜单箭头 + 分隔线 =====
    private class EdgeMenuRenderer : ToolStripProfessionalRenderer
    {
        private const int IconTextGap = 10;   // 图标与文字间距
        private const int LeftInset = 10;     // 图标左边距

        public EdgeMenuRenderer() : base(new EdgeColorTable()) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var item = e.Item;
            if (!item.Selected && !item.Pressed) return;

            using var path = GdiPaths.Rounded(new Rectangle(4, 1, item.ContentRectangle.Width - 4, item.ContentRectangle.Height - 2), 5);
            using var brush = new SolidBrush(item.Pressed ? UiTheme.MenuPressed : UiTheme.MenuHover);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillPath(brush, path);
        }

        // 整个菜单项（图标 + 文字）统一接管绘制，强制同一行、垂直居中
        // ToolStripProfessionalRenderer 没有 OnRenderItemImage 虚方法，
        // 改在 OnRenderItemText 里统一画图标+文字（菜单项必有文字）
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            DrawItemContent(e.Graphics, e.Item);
        }

        private void DrawItemContent(Graphics g, ToolStripItem item)
        {
            if (string.IsNullOrEmpty(item.Text)) return;

            // 行内容垂直居中基准
            var bounds = item.ContentRectangle;
            var midY = bounds.Y + bounds.Height / 2f;

            // 测量文字
            var textSize = TextRenderer.MeasureText(g, item.Text, item.Font,
                Size.Empty, TextFormatFlags.NoPadding);

            // 图标尺寸与位置
            var icon = item.Image;
            var iconSize = icon?.Size ?? Size.Empty;

            // 整行（图标 + 间距 + 文字）水平起点
            var rowWidth = iconSize.Width + (icon != null ? IconTextGap : 0) + textSize.Width;
            var rowX = bounds.X + LeftInset;

            // 图标：垂直居中
            if (icon != null)
            {
                var iconY = (int)(midY - iconSize.Height / 2f);
                g.DrawImage(icon, new Rectangle(rowX, iconY, iconSize.Width, iconSize.Height));
            }

            // 文字：紧跟图标，垂直居中
            var textX = rowX + iconSize.Width + (icon != null ? IconTextGap : 0);
            var textY = (int)(midY - textSize.Height / 2f);

            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            TextRenderer.DrawText(g, item.Text, item.Font,
                new Rectangle(textX, textY, textSize.Width, textSize.Height),
                UiTheme.MenuText,
                TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var y = e.Item.Height / 2;
            using var pen = new Pen(UiTheme.MenuSep);
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            // 子菜单小箭头（›）
            using var pen = new Pen(UiTheme.GlyphMuted, 1.4f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            var r = e.ArrowRectangle;
            var cx = r.X + r.Width / 2;
            var cy = r.Y + r.Height / 2;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawLine(pen, cx - 2, cy - 3, cx + 2, cy);
            e.Graphics.DrawLine(pen, cx + 2, cy, cx - 2, cy + 3);
        }
    }

    private class EdgeColorTable : ProfessionalColorTable
    {
        private static Color Bg => UiTheme.MenuBack;
        public override Color MenuItemSelected => Color.Transparent;
        public override Color MenuItemSelectedGradientBegin => Color.Transparent;
        public override Color MenuItemSelectedGradientEnd => Color.Transparent;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuStripGradientBegin => Bg;
        public override Color MenuStripGradientEnd => Bg;
        public override Color ToolStripDropDownBackground => Bg;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color SeparatorDark => UiTheme.MenuSep;
        public override Color SeparatorLight => UiTheme.MenuSep;
    }

    private void KeepPointerFocus()
    {
        // 句柄已销毁时访问 Handle 会触发 CreateHandle() 并抛 ObjectDisposedException
        // —— 关闭过程中 Timer 消息与 Dispose 竞争就会命中这里。
        if (!IsHandleCreated) return;
        if (WindowState == FormWindowState.Minimized) return;

        // 容器 Resize 事件已绑定 ResizeChild，这里只做 1s 低频兜底校正
        var now = Environment.TickCount64;
        if (now - _lastResizeFix >= 1000)
        {
            _lastResizeFix = now;
            foreach (var ui in _agents.Values)
                if (ui.Host.Embedded) ui.Host.ResizeChild();
        }

        if (Native.GetForegroundWindow() != Handle) return;
        if (!Native.GetCursorPos(out var pt)) return;

        var hwnd = Native.WindowFromPoint(pt);
        if (hwnd == IntPtr.Zero) return;
        if (!_sideBar.IsHandleCreated) return;
        if (hwnd == _sideBar.Handle || Native.IsChild(_sideBar.Handle, hwnd)) return;

        // 指针位置和命中窗口未变化时跳过焦点校正，避免周期性抢占输入焦点
        if (_pointerChecked && _lastPointer.X == pt.X && _lastPointer.Y == pt.Y && _lastPointerHwnd == hwnd)
            return;
        _pointerChecked = true;
        _lastPointer = pt;
        _lastPointerHwnd = hwnd;

        foreach (var ui in _agents.Values)
        {
            if (!ui.Host.OwnsWindow(hwnd)) continue;
            if (!ui.Host.HasKeyboardFocus()) ui.Host.FocusChild();
            return;
        }
    }

    // 内置默认 agents.json：exe 同目录没有配置时自动生成，首次启动不再空列表
    private void EnsureConfigExists()
    {
        // 主文件缺失但残留 .bak（如上次恢复回写中断）时不生成默认空配置，留给 ConfigStore 从 .bak 恢复
        if (File.Exists(_configPath) || File.Exists(_configPath + ".bak")) return;
        try
        {
            AppPaths.EnsureDir();
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("AgentHub.agents.json");
            if (stream is null) return;
            using var reader = new StreamReader(stream);
            var content = reader.ReadToEnd();
            var tmp = _configPath + ".tmp";
            File.WriteAllText(tmp, content, new System.Text.UTF8Encoding(false));
            if (!File.Exists(_configPath)) File.Move(tmp, _configPath);
            else File.Delete(tmp);
        }
        catch (Exception ex)
        {
            CrashLog.Write("CONFIG", ex);
        }
    }

    private void BuildAgents()
    {
        EnsureConfigExists();
        List<AgentDef> defs;
        try
        {
            // 有界读取 + 内容校验 + 损坏隔离 + 备份恢复（借鉴 Lume store：损坏文件保留证据、恢复来源显式上报）
            var json = ConfigStore.Read(_configPath, IsValidConfigJson, out var readResult);
            if (readResult.Error is not null)
            {
                MessageBox.Show(this, "读取 agents.json 失败：" + Environment.NewLine + readResult.Error,
                    "AgentHub", MessageBoxButtons.OK, MessageBoxIcon.Error);
                BuildSplitSurface();
                return;
            }
            if (readResult.RecoveredFromBackup)
                _configWarnings = "agents.json 主文件读取失败，已从 .bak 备份恢复。" +
                    (readResult.CorruptQuarantined is null ? "" :
                    "损坏文件已隔离为 " + Path.GetFileName(readResult.CorruptQuarantined) + "。") +
                    Environment.NewLine + "请检查配置目录 " + AppPaths.ConfigDir;
            if (readResult.Warning is not null)
                _configWarnings = (_configWarnings is null ? "" : _configWarnings + Environment.NewLine) +
                    readResult.Warning;
            var raw = JsonSerializer.Deserialize<List<AgentDef?>>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            defs = ValidateDefs(raw, out var skipped);
            if (skipped > 0)
                _configWarnings = (_configWarnings is null ? "" : _configWarnings + Environment.NewLine) +
                    $"agents.json 中有 {skipped} 条无效或重复的配置项已忽略。" +
                    Environment.NewLine + "请检查 Key / Title / Launch / ProcessName 是否完整且唯一。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "读取 agents.json 失败：" + Environment.NewLine + ex.Message,
                "AgentHub", MessageBoxButtons.OK, MessageBoxIcon.Error);
            BuildSplitSurface();
            return;
        }

        foreach (var def in defs) AddAgentToUi(def);

        BuildSplitSurface();

        _startupKey = Environment.GetCommandLineArgs()
            .Select(a => a.StartsWith("--tab=", StringComparison.OrdinalIgnoreCase) ? a[6..] : null)
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
    }

    // 内容校验：只有能解析为 JSON 数组的 agents.json 才算健康，否则交给 ConfigStore 走损坏隔离/备份恢复
    private static bool IsValidConfigJson(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<AgentDef?>>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) is not null;
        }
        catch
        {
            return false;
        }
    }

    internal static List<AgentDef> ValidateDefs(List<AgentDef?>? raw, out int skipped)
    {
        var result = new List<AgentDef>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        skipped = 0;
        foreach (var item in raw ?? new List<AgentDef?>())
        {
            if (item is null ||
                string.IsNullOrWhiteSpace(item.Key) ||
                string.IsNullOrWhiteSpace(item.Title) ||
                string.IsNullOrWhiteSpace(item.Launch) ||
                string.IsNullOrWhiteSpace(item.ProcessName))
            {
                skipped++;
                continue;
            }
            item.Key = item.Key.Trim();
            if (!seen.Add(item.Key))
            {
                skipped++;
                continue;
            }
            try
            {
                if (string.IsNullOrWhiteSpace(Environment.ExpandEnvironmentVariables(item.Launch)))
                {
                    skipped++;
                    continue;
                }
            }
            catch
            {
                skipped++;
                continue;
            }
            result.Add(item);
        }
        return result;
    }

    private void AddAgentToUi(AgentDef def)
    {
        var panel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White, // 嵌入窗口未铺满处显示白色底色，避免暗色主题下露出黑边
            Margin = new Padding(0),
            Visible = false
        };
        _content.Controls.Add(panel);

        var hint = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = UiTheme.TextMuted,
            Font = HintFont,
            Text = ""
        };
        _content.Controls.Add(hint);
        panel.BringToFront();

        var host = new AgentHost(def, panel);
        host.Changed += () => SafeBeginInvoke(RefreshAllStates);

        var appIcon = ExtractAppIcon(def.Launch);

        var chip = new TabChip
        {
            Key = def.Key,
            Text = def.Title,
            Accent = ParseColor(def.Accent),
            AppIcon = appIcon,
            Size = new Size(UiTheme.S(this, 52), UiTheme.S(this, 52)),
            Margin = new Padding(0, 0, 0, UiTheme.S(this, 6)),
            ContextMenuStrip = CreateChipContextMenu(host)
        };
        chip.ApplyDockMetrics();
        _chipFlow.Controls.Add(chip);
        chip.MouseWheel += OnDockMouseWheel;
        chip.Activated += (_, _) =>
        {
            var idx = _keys.IndexOf(chip.Key);
            if (idx >= 0) SelectIndex(idx);
        };
        chip.DragStarted += (_, _) => BeginChipDrag(chip);
        chip.DragMoved += (_, _) => MoveChipDrag(chip);
        chip.DragEnded += (_, _) => EndChipDrag(chip);
        chip.HoverEntered += (_, _) => OnChipHoverChanged(chip, true);
        chip.HoverLeft += (_, _) => OnChipHoverChanged(chip, false);

        _agents[def.Key] = new AgentUi(def, host, chip, hint, panel);
        _keys.Add(def.Key);
        UpdateDockScroll();
    }

    private static Icon? ExtractAppIcon(string launch)
    {
        try
        {
            var exePath = Environment.ExpandEnvironmentVariables(launch);
            if (File.Exists(exePath) && Path.GetExtension(exePath).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                return Icon.ExtractAssociatedIcon(exePath);
        }
        catch { /* 图标提取失败就用 fallback */ }
        return null;
    }

    private static void ApplyDef(AgentDef target, AgentDef source)
    {
        target.Title = source.Title;
        target.Launch = source.Launch;
        target.ProcessName = source.ProcessName;
        target.Args = source.Args;
        target.Accent = source.Accent;
    }

    private AgentUi? FindUi(AgentHost host) =>
        _agents.Values.FirstOrDefault(ui => ReferenceEquals(ui.Host, host));

    // 统一释放一个 Agent 的全部 UI 资源，新增失败回滚与移除共用
    private void RemoveAgentUi(string key)
    {
        if (!_agents.Remove(key, out var ui)) return;
        var realKey = ui.Def.Key;
        _keys.Remove(realKey);
        _splitKeys.Remove(realKey);
        // 先取消在途的启动链，再释放 UI：否则等待窗口/嵌入的异步链会在 Panel 被 Dispose
        // 后继续操作窗口句柄，导致嵌入失败后已拉起的进程窗口以顶层窗口形式残留。
        // 该 Agent 即将被移除，允许「下一轮也取消」，覆盖「移除动作先于启动链发起」的时序
        ui.Host.CancelPending(alsoCancelNext: true);
        if (ui.Host.Embedded) ui.Host.Detach();
        if (ReferenceEquals(_hoverChip, ui.Chip)) _hoverChip = null;

        ui.Chip.ContextMenuStrip?.Dispose();
        _chipFlow.Controls.Remove(ui.Chip);
        ui.Chip.Dispose();
        _content.Controls.Remove(ui.Hint);
        ui.Hint.Dispose();
        ui.Panel.Parent?.Controls.Remove(ui.Panel);
        ui.Panel.Dispose();
        UpdateDockScroll();
        ApplyHoverMagnification();
    }

    private void EditAgent(AgentHost host)
    {
        var ui = FindUi(host);
        if (ui is null) return;
        var key = ui.Def.Key;
        var others = _agents.Keys.Where(k => !string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        using var dlg = new AgentEditDialog(ui.Def, others);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result is null) return;

        var backup = new AgentDef
        {
            Key = ui.Def.Key, Title = ui.Def.Title, Launch = ui.Def.Launch,
            ProcessName = ui.Def.ProcessName, Args = ui.Def.Args, Accent = ui.Def.Accent
        };
        // 先记下旧实例信息：ApplyDef 会就地覆盖 Def，旧进程名/PID 必须在改之前取
        var oldLaunch = ui.Def.Launch;
        var oldProcessName = ui.Def.ProcessName;
        var oldPid = host.OwnedPid;

        ApplyDef(ui.Def, dlg.Result);

        try
        {
            SaveAgentDefs();
        }
        catch (Exception ex)
        {
            ApplyDef(ui.Def, backup);
            CrashLog.Write("EDIT", ex);
            MessageBox.Show(this, "保存 agents.json 失败：" + Environment.NewLine + ex.Message,
                "编辑 Agent", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        // 启动目标变了：在途启动链仍按旧参数拉起进程，必须取消；旧窗口先脱离
        var launchChanged =
            !string.Equals(oldLaunch, ui.Def.Launch, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(oldProcessName, ui.Def.ProcessName, StringComparison.OrdinalIgnoreCase);
        if (launchChanged)
        {
            // 只取消当前在途链：该 Agent 编辑后仍会继续使用，不能让「下一轮」被误取消
            host.CancelPending();
            if (host.Embedded) host.Detach();

            // 旧实例是本宿主拉起时：改启动目标后它不会自行退出，会变成用户看不见的游离后台进程。
            // 结束会丢失该实例中未保存的对话，故先确认再结束；
            // 非本宿主拉起的实例（OwnedPid 为空）一律不动，避免误杀用户自己的会话
            if (oldPid is int pid && pid > 0 && AgentHost.IsProcessAlive(pid, oldProcessName))
            {
                if (MessageBox.Show(this,
                        "启动目标已修改，旧的 " + oldProcessName + " 实例仍在运行，是否结束它？" +
                        Environment.NewLine + "结束会丢失该实例中未保存的对话。",
                        "旧实例仍在运行", MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
                    == DialogResult.Yes)
                {
                    AgentHost.KillProcessByPid(pid, oldProcessName);
                }
            }
        }
        else if (host.Embedded) host.Detach();

        ui.Chip.Text = ui.Def.Title;
        ui.Chip.Accent = ParseColor(ui.Def.Accent);
        ui.Chip.AppIcon?.Dispose();
        ui.Chip.AppIcon = ExtractAppIcon(ui.Def.Launch);
        ui.Chip.Invalidate();
        RefreshAllStates();
    }

    private void RemoveAgent(AgentHost host)
    {
        var ui = FindUi(host);
        if (ui is null) return;
        var key = ui.Def.Key;
        if (MessageBox.Show(this, "从列表中移除 " + ui.Def.Title + "？" + Environment.NewLine +
                "仅移除配置，如已接管窗口会先脱离，不会结束进程。", "移除 Agent",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
            return;

        // 先按「移除后的顺序」落盘，成功后再同步内存，保证配置与 UI 同一真值源
        try
        {
            SaveAgentDefs(_keys.Where(k => !string.Equals(k, key, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception ex)
        {
            CrashLog.Write("REMOVE", ex);
            MessageBox.Show(this, "保存 agents.json 失败：" + Environment.NewLine + ex.Message,
                "移除 Agent", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        RemoveAgentUi(key);

        if (_keys.Count == 0)
        {
            _selected = 0;
            _splitGrid.Visible = false;
            RefreshAllStates();
            return;
        }

        if (_selected >= _keys.Count) _selected = _keys.Count - 1;
        SelectIndex(_selected, autoStart: false);
    }

    private void TickBreathing()
    {
        _phase += 0.16;
        var any = false;

        foreach (var ui in _agents.Values)
        {
            if (ui.Host.State is not (AgentState.Running or AgentState.Starting)) continue;
            ui.Chip.SetPhase(_phase);
            any = true;
        }

        if (!any) _anim.Stop();
    }

    // 一次全表遍历匹配全部关心的进程名；按名字逐个 GetProcessesByName 会造成 N 次全表枚举
    private static HashSet<string> SnapshotRunningProcesses(IEnumerable<string> wantedNames)
    {
        var wanted = new HashSet<string>(wantedNames, StringComparer.OrdinalIgnoreCase);
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0) return running;

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (!p.HasExited) running.Add(p.ProcessName); // 与 wanted 求交前先收集，枚举中改名/退出无碍
            }
            catch { }
            finally { p.Dispose(); }
        }
        running.IntersectWith(wanted);
        return running;
    }

    private void RefreshAllStates()
    {
        var breathing = false;
        var running = SnapshotRunningProcesses(_agents.Values.Select(ui => ui.Def.ProcessName));

        foreach (var ui in _agents.Values)
        {
            ui.Host.RefreshState(running.Contains(ui.Def.ProcessName));
            ui.Chip.SetState(ui.Host.State);
            ui.Chip.SetStatus(ui.Host.Status);
            if (ui.Host.State is AgentState.Running or AgentState.Starting) breathing = true;
            _ = ui.Host.CheckIdleBlackFrameAsync(); // 运行期黑帧看门狗（内部自带限频与防抖）
        }

        UpdatePanelVisibility();
        SyncChipSelection();
        UpdateTabHints();
        UpdateCellHints();
        UpdateStatus();
        if (breathing && !_anim.Enabled) _anim.Start();
    }

    // Container.Visible 的唯一决策点：分屏态显示分屏 cell 内的容器，普通态只显示当前选中且已接管的容器
    private void UpdatePanelVisibility()
    {
        var selectedKey = _selected >= 0 && _selected < _keys.Count ? _keys[_selected] : null;
        foreach (var ui in _agents.Values)
        {
            var inSplit = !ReferenceEquals(ui.Panel.Parent, _content);
            ui.Panel.Visible = inSplit
                ? _splitKeys.Any(k => string.Equals(k, ui.Def.Key, StringComparison.OrdinalIgnoreCase))
                : ui.Host.Embedded && selectedKey != null &&
                  string.Equals(selectedKey, ui.Def.Key, StringComparison.OrdinalIgnoreCase);
        }

        // 默认空配置白屏直接显示添加表单；分屏态不显示，其余由「+」随时调出（离开分屏后仍可再次打开）
        _addPanel.Visible = _splitGrid?.Visible != true && (_addPanelPinned || _keys.Count == 0);
        if (_addPanel.Visible) _addPanel.BringToFront();
    }

    private void SyncChipSelection()
    {
        var inSplit = _splitGrid?.Visible == true;
        for (var i = 0; i < _keys.Count; i++)
        {
            var key = _keys[i];
            var chip = _agents[key].Chip;
            chip.SetSelected(!inSplit && i == _selected);
            chip.SetSplit(inSplit && _splitKeys.Contains(key, StringComparer.OrdinalIgnoreCase));
        }
    }

    private void UpdateTabHints()
    {
        for (var i = 0; i < _keys.Count; i++)
        {
            var ui = _agents[_keys[i]];
            var show = !_addPanel.Visible && i == _selected && !ui.Host.Embedded;
            ui.Hint.Visible = show;

            var text = !show ? "" : ui.Def.Title + Environment.NewLine + ui.Host.Status;
            if (ui.Hint.Text != text) ui.Hint.Text = text;
        }
    }

    private void UpdateCellHints()
    {
        if (_splitKeys.Count == 0) return;

        for (var i = 0; i < _splitKeys.Count && i < _cellHint.Length; i++)
        {
            var host = _agents[_splitKeys[i]].Host;
            _cellHint[i].Text = host.Embedded
                ? ""
                : host.Def.Title + " 未启动";
        }
    }

    private void SelectIndex(int idx, bool autoStart = true)
    {
        if (!_ready || _keys.Count == 0) return;
        if (idx < 0 || idx > _keys.Count) return;

        _addPanelPinned = false;
        _selected = idx;
        SyncChipSelection();

        if (idx == _keys.Count)
        {
            UpdateStatus();
            _ = EnterSplitAsync();
            return;
        }

        LeaveSplitLayout();
        _splitGrid.Visible = false;

        var key = _keys[idx];
        foreach (var ui in _agents.Values)
        {
            var on = string.Equals(ui.Def.Key, key, StringComparison.OrdinalIgnoreCase);
            ui.Host.MoveTo(_content);
            ui.Host.Show(on);
        }

        var host = _agents[key].Host;
        host.Container.BringToFront();
        RefreshAllStates();
        host.FocusChild();
        if (autoStart) _ = host.EnsureStartedAsync(_shutdownCts.Token);
        SaveUiState();
    }

    private void CloseAgent(AgentHost host)
    {
        if (MessageBox.Show(this, "关闭 " + host.Def.Title + "？" + Environment.NewLine +
                "仅结束由 AgentHub 启动或已接管的实例，未保存的对话会丢失。", "确认关闭",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
            return;

        host.KillProcess();
        RefreshAllStates();
    }

    private async Task ReattachAsync(AgentHost host)
    {
        host.Detach();
        try
        {
            await Task.Delay(300, _shutdownCts.Token);
            await host.EnsureStartedAsync(_shutdownCts.Token);
        }
        catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested) { }
    }

    private async Task RestartAgentAsync(AgentHost host)
    {
        if (MessageBox.Show(this, "结束并重启 " + host.Def.Title + "？" + Environment.NewLine +
                "仅结束由 AgentHub 启动或已接管的实例，未保存的对话可能丢失。",
                "确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
            return;

        host.KillProcess();
        try
        {
            await Task.Delay(1500, _shutdownCts.Token);
            await host.EnsureStartedAsync(_shutdownCts.Token);
        }
        catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested) { }
    }

    private static Color ParseColor(string hex)
    {
        try { return ColorTranslator.FromHtml(hex); }
        catch { return Color.Gray; }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // Ctrl+Alt+1~4 由全局热键 WM_HOTKEY 处理，这里排除 Alt 避免重复触发
        if (e.Control && !e.Alt && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D9)
        {
            var idx = e.KeyCode - Keys.D1;
            // 边界必须用 < ：idx == _keys.Count 是 SelectIndex 的「进入分屏」哨兵值，
            // 放行会让「切到第 N 个标签」在标签数不足时误弹分屏选择框
            if (idx < _keys.Count) SelectIndex(idx);
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.Tab)
        {
            // 只在真实标签间循环：分屏虚拟位不再作为 Ctrl+Tab 目标，避免误弹分屏选择框
            if (_keys.Count > 0)
            {
                var step = e.Shift ? -1 : 1;
                var current = _selected < _keys.Count ? _selected : _keys.Count - 1;
                SelectIndex((current + step + _keys.Count) % _keys.Count);
            }
            e.Handled = true;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // 句柄重建前必须先反注册旧热键：直接 Clear 掉记录会让系统热键失去反注册依据，
        // 旧热键会一直占用到进程退出（句柄重建的顺序不保证 Destroy 先于 Create）
        UnregisterHotKeys();
        _hotKeyHandle = Handle;
        CrashGuard.Track(Handle); // 交给挂死看门狗探测（句柄销毁时 Clear）
        UiTheme.ApplyTitleBar(Handle);
        ApplyTheme();
        ApplyDockMetrics();

        // 注册全局热键。失败通常是该组合已被其它程序占用（如 QQ/微信截图热键），
        // 必须明确告知用户，否则表现为「按了没反应」且无从排查
        var conflicts = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            var id = HotKeyBaseId + i;
            if (Native.RegisterHotKey(_hotKeyHandle, id,
                    Native.MOD_CONTROL | Native.MOD_ALT, (uint)Keys.D1 + (uint)i))
                _registeredHotKeys.Add(id);
            else
                conflicts.Add("Ctrl+Alt+" + (i + 1));
        }
        // 冲突清单每次重建都重算：占用方退出后应能自动恢复为「无冲突」，
        // 而不能因为之前冲突过就永久挂着提示
        _hotkeyConflicts.Clear();
        _hotkeyConflicts.AddRange(conflicts);
        UpdateStatus(); // 状态栏常驻显示冲突（对话框可能错过，这里不能漏）

        if (conflicts.Count > 0)
        {
            var msg = "全局热键 " + string.Join("、", conflicts) + " 注册失败" +
                       "（已被其它程序占用），该组合无法切换标签。" + Environment.NewLine +
                       "可在系统「设置 → 应用 → 默认应用」中查找占用方，或直接用侧栏点击切换。";
            CrashLog.Write("HOTKEY", "注册失败: " + string.Join(",", conflicts));
            // 只提示一次：句柄重建（如 DPI 变更）会再次注册，重复弹窗会打扰用户
            if (!_hotkeyWarningShown)
            {
                _hotkeyWarningShown = true;
                _hotkeyWarning = msg;
            }
        }
    }

    /// <summary>
    /// 反注册本窗体已注册的全部全局热键。
    /// 返回反注册失败的个数（句柄已失效等）；无论成败都要清空记录，
    /// 否则「记录已丢、热键仍在系统里」会造成热键泄漏（进程退出前无法再释放）。
    /// </summary>
    private int UnregisterHotKeys()
    {
        if (_hotKeyHandle == IntPtr.Zero)
        {
            _registeredHotKeys.Clear();
            return 0;
        }
        var failed = 0;
        foreach (var id in _registeredHotKeys)
        {
            if (!Native.UnregisterHotKey(_hotKeyHandle, id)) failed++;
        }
        _registeredHotKeys.Clear();
        _hotKeyHandle = IntPtr.Zero;
        if (failed > 0)
            CrashLog.Write("HOTKEY", "反注册失败 " + failed + " 个（句柄可能已失效）");
        return failed;
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotKeys();
        CrashGuard.Clear(); // 句柄失效后看门狗自动停止探测，避免探测已销毁窗口
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (Native.WM_AGENTHUB_SHOW != 0 && m.Msg == Native.WM_AGENTHUB_SHOW)
        {
            // 第二实例尝试启动时广播该消息：把已有实例从托盘唤起
            ShowFromTray();
            return;
        }

        if (m.Msg == Native.WM_HOTKEY)
        {
            var id = m.WParam.ToInt64() - HotKeyBaseId;
            // 同 OnKeyDown：必须用 < 排除分屏哨兵值，避免标签数少于热键数时误弹分屏框
            if (id >= 0 && id < _keys.Count)
            {
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
                SelectIndex((int)id);
            }
            return;
        }
        base.WndProc(ref m);
    }

    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        // 用户关闭窗口默认只收进托盘：不退出、不脱离 Agent；真正退出走托盘菜单
        if (!_exiting &&
            e.CloseReason is not (CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing or CloseReason.ApplicationExitCall))
        {
            e.Cancel = true;
            HideToTray(showHint: true);
            return;
        }

        SaveUiState();
        _ready = false;
        _shutdownCts.Cancel();
        _timer.Stop();
        _anim.Stop();
        _focusTimer.Stop();
        foreach (var ui in _agents.Values)
        {
            if (ui.Host.Embedded) ui.Host.Detach();
        }
        try
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        catch { }
    }

    private async void OnShownHandler(object? sender, EventArgs e)
    {
        if (_startHidden && !_allowVisible) return;
        await EnsureUiInitializedAsync();
        ShowHotKeyWarningIfAny();
    }

    private async Task EnsureUiInitializedAsync()
    {
        if (_uiInitialized) return;
        _uiInitialized = true;
        _ready = true;
        EnsureBuilt();
        UpdateDockScroll();

        if (_configWarnings != null)
        {
            var warnings = _configWarnings;
            _configWarnings = null;
            MessageBox.Show(this, warnings, "AgentHub 配置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        if (_keys.Count == 0)
        {
            RefreshAllStates(); // 空配置立即显示内嵌添加表单与状态条引导，不等 2s 定时器首拍
            return;
        }

        var splitArg = Environment.GetCommandLineArgs()
            .Select(a => a.StartsWith("--split=", StringComparison.OrdinalIgnoreCase) ? a[8..] : null)
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

        if (splitArg != null)
        {
            var keys = splitArg.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(k => _agents.ContainsKey(k)).Take(4).ToList();
            if (keys.Count >= 2)
            {
                foreach (var k in keys) _agents[k].Host.AutoAttach = true;
                _splitKeys.Clear();
                _splitKeys.AddRange(keys);
                _selected = _keys.Count;
                _splitGrid.Visible = true;
                _splitGrid.BringToFront();
                SyncChipSelection();
                UpdateStatus();
                await LayoutSplitAsync();
                return;
            }
        }

        if (_startupKey != null && _agents.TryGetValue(_startupKey, out var startUi))
        {
            startUi.Host.AutoAttach = true;
            var idx = _keys.IndexOf(_startupKey);
            if (idx >= 0) SelectIndex(idx);
            return;
        }

        // 恢复上次分屏组合
        if (_savedState is { InSplit: true, SplitKeys.Count: >= 2 })
        {
            var restoredSplit = _savedState.SplitKeys
                .Where(k => _agents.ContainsKey(k))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(4)
                .ToList();
            if (restoredSplit.Count >= 2)
            {
                foreach (var k in restoredSplit) _agents[k].Host.AutoAttach = true;
                _splitKeys.Clear();
                _splitKeys.AddRange(restoredSplit);
                _selected = _keys.Count;
                _splitGrid.Visible = true;
                _splitGrid.BringToFront();
                SyncChipSelection();
                UpdateStatus();
                await LayoutSplitAsync();
                return;
            }
        }

        // 恢复上次选中的标签
        if (_savedState?.SelectedKey is string savedKey && _agents.ContainsKey(savedKey))
        {
            var savedIdx = _keys.IndexOf(savedKey);
            if (savedIdx >= 0)
            {
                SelectIndex(savedIdx);
                return;
            }
        }

        SelectIndex(0);
    }
}
