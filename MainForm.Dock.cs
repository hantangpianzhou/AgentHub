using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AgentHub;

// Dock 侧栏：图标流构建、细滚动条、拖拽重排、悬停联动放大
internal sealed partial class MainForm
{
    private void BuildSideBar()
    {
        _sideBar = new Panel
        {
            Dock = DockStyle.Left,
            Width = UiTheme.S(this, 68),
            BackColor = UiTheme.WindowBack,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        // 图标列表视口：内部 FlowLayoutPanel 自行按内容高度排布并整体上下偏移，
        // 用右侧 4px 自绘细滚动条替代系统粗滚动条，侧栏宽度固定 68px 不再来回跳变
        _chipViewport = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.WindowBack,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        _chipFlow = new FlowLayoutPanel
        {
            AutoSize = false,
            AutoScroll = false,
            WrapContents = false,
            FlowDirection = FlowDirection.TopDown,
            BackColor = UiTheme.WindowBack,
            Margin = new Padding(0),
            Padding = new Padding(8, 10, 8, 6),
            Location = new Point(0, 0)
        };
        _chipViewport.Controls.Add(_chipFlow);
        _chipViewport.Resize += (_, _) => UpdateDockScroll();
        _chipViewport.MouseWheel += OnDockMouseWheel;
        _chipFlow.MouseWheel += OnDockMouseWheel;

        // 「+」固定在侧栏底部，不随列表滚动，Agent 再多也能直接点开添加面板
        _addDock = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 66,
            BackColor = UiTheme.WindowBack,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        _addDock.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.SubtleBorder);
            var pad = UiTheme.S(_addDock, 10);
            e.Graphics.DrawLine(pen, pad, 0, _addDock.Width - pad, 0);
        };
        _addDock.MouseWheel += OnDockMouseWheel;

        _addButton = new AddButton();
        _addButton.Click += (_, _) => ShowAddPanel();
        _addButton.MouseWheel += OnDockMouseWheel;
        _addDock.Controls.Add(_addButton);
        _addDock.Resize += (_, _) => CenterAddButton();
        _addTip.SetToolTip(_addButton, "添加 Agent");

        // 侧栏右侧分隔线用独立 1px Panel，避免像原来画在父容器 Paint 里被子控件盖住
        _sideDivider = new Panel
        {
            Dock = DockStyle.Right,
            Width = 1,
            BackColor = UiTheme.Border,
            Margin = new Padding(0)
        };

        _sideBar.Controls.Add(_chipViewport);
        _sideBar.Controls.Add(_addDock);
        _sideBar.Controls.Add(_sideDivider);

        // 细滚动条：叠在视口右侧，仅内容超高时显示，支持拖拽
        _dockScrollThumb = new Panel
        {
            Width = 4,
            Visible = false,
            BackColor = UiTheme.WindowBack,
            Margin = new Padding(0)
        };
        _dockScrollThumb.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var thumb = new Rectangle(0, 0, _dockScrollThumb.Width, _dockScrollThumb.Height);
            using var path = GdiPaths.Rounded(thumb, Math.Max(1, UiTheme.S(_dockScrollThumb, 2)));
            using var brush = new SolidBrush(UiTheme.ScrollThumb);
            e.Graphics.FillPath(brush, path);
        };
        _dockScrollThumb.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            _dockScrollDragging = true;
            _dockDragStartY = Cursor.Position.Y;
            _dockDragStartScroll = _dockScroll;
            _dockScrollThumb.Capture = true;
        };
        _dockScrollThumb.MouseMove += (_, _) =>
        {
            if (!_dockScrollDragging || _dockThumbTravel <= 0) return;
            var dy = Cursor.Position.Y - _dockDragStartY;
            var target = _dockDragStartScroll + (int)Math.Round(dy * (_dockMaxScroll / (double)_dockThumbTravel));
            _dockScroll = Math.Clamp(target, 0, _dockMaxScroll);
            UpdateDockScroll();
        };
        _dockScrollThumb.MouseUp += (_, _) =>
        {
            _dockScrollDragging = false;
            _dockScrollThumb.Capture = false;
        };
        _sideBar.Controls.Add(_dockScrollThumb);

        CenterAddButton();
        UpdateDockScroll();
    }

    private void CenterAddButton()
    {
        if (_addDock is null || _addButton is null) return;
        _addButton.Location = new Point(
            Math.Max(0, (_addDock.ClientSize.Width - _addButton.Width) / 2), UiTheme.S(_addDock, 6));
    }

    // Dock 排布与细滚动条同步：侧栏宽固定 68px，内容超高时仅移动 _chipFlow 的 Top
    private void UpdateDockScroll()
    {
        if (_chipFlow is null || _chipViewport is null || _dockScrollThumb is null) return;

        var viewportW = Math.Max(1, _chipViewport.ClientSize.Width);
        var viewportH = Math.Max(0, _chipViewport.ClientSize.Height);

        var contentH = _chipFlow.Padding.Vertical;
        foreach (Control c in _chipFlow.Controls)
            contentH += c.Height + c.Margin.Vertical;
        contentH = Math.Max(viewportH, contentH);

        _chipFlow.SetBounds(0, 0, viewportW, contentH);
        _chipFlow.PerformLayout();

        _dockMaxScroll = Math.Max(0, contentH - viewportH);
        _dockScroll = Math.Clamp(_dockScroll, 0, _dockMaxScroll);
        _chipFlow.Top = -_dockScroll;

        var trackPad = UiTheme.S(this, 6);
        var thumbVisible = _dockMaxScroll > 0 && viewportH - trackPad * 2 > UiTheme.S(this, 8);
        if (!thumbVisible)
        {
            _dockScrollThumb.Visible = false;
            _dockThumbTravel = 0;
            return;
        }

        var track = Math.Max(1, viewportH - trackPad * 2);
        var minThumb = UiTheme.S(this, 28);
        var thumbH = Math.Clamp((int)Math.Round(track * (viewportH / (double)contentH)), minThumb, track);
        _dockThumbTravel = Math.Max(0, track - thumbH);
        var thumbY = trackPad +
            (_dockMaxScroll == 0 ? 0 : (int)Math.Round(_dockThumbTravel * (_dockScroll / (double)_dockMaxScroll)));
        // 分隔线 1px + 右侧留 2px 空隙；4px 宽不压住 52px 图标区
        var thumbX = Math.Max(0, _sideBar.ClientSize.Width - UiTheme.S(this, 1)
            - UiTheme.S(this, 2) - _dockScrollThumb.Width);

        _dockScrollThumb.SetBounds(thumbX, thumbY, _dockScrollThumb.Width, thumbH);
        if (!_dockScrollThumb.Visible)
        {
            _dockScrollThumb.Visible = true;
            _dockScrollThumb.BringToFront();
        }
    }

    // ---- Dock 拖拽重排 ----
    private void BeginChipDrag(TabChip chip)
    {
        _dragChip = chip;
        _dragOrderBefore = _keys.ToList();
        _dragSelectedBefore = _selected;
        DockToolTip.Hide(chip);
    }

    private void MoveChipDrag(TabChip chip)
    {
        if (!ReferenceEquals(_dragChip, chip) || _chipFlow is null || _chipViewport is null) return;

        // 拖到视口上下边缘时自动滚动
        var vp = _chipViewport.PointToClient(Cursor.Position);
        var edge = UiTheme.S(this, 24);
        var scrollStep = UiTheme.S(this, 12);
        if (vp.Y < edge && _dockScroll > 0)
        {
            _dockScroll = Math.Max(0, _dockScroll - scrollStep);
            UpdateDockScroll();
        }
        else if (vp.Y > _chipViewport.ClientSize.Height - edge && _dockScroll < _dockMaxScroll)
        {
            _dockScroll = Math.Min(_dockMaxScroll, _dockScroll + scrollStep);
            UpdateDockScroll();
        }

        var oldIdx = _keys.FindIndex(k => string.Equals(k, chip.Key, StringComparison.OrdinalIgnoreCase));
        if (oldIdx < 0) return;

        // 用鼠标在流内 Y 与其余图标中线比较，得出插入位
        var p = _chipFlow.PointToClient(Cursor.Position);
        var others = new List<string>(_keys);
        others.RemoveAt(oldIdx);
        var insert = 0;
        foreach (var k in others)
        {
            var c = _agents[k].Chip;
            if (p.Y > c.Top + c.Height / 2f) insert++;
            else break;
        }
        if (insert == oldIdx) return;

        var selectedKey = _selected >= 0 && _selected < _keys.Count ? _keys[_selected] : null;
        _keys.RemoveAt(oldIdx);
        _keys.Insert(insert, chip.Key);
        if (selectedKey is not null) _selected = _keys.IndexOf(selectedKey);
        _chipFlow.Controls.SetChildIndex(chip, insert);
        _chipFlow.PerformLayout();
        UpdateDockScroll();
        SyncChipSelection();
        UpdateTabHints();
        ApplyHoverMagnification();
    }

    private void EndChipDrag(TabChip chip)
    {
        if (!ReferenceEquals(_dragChip, chip)) return;
        _dragChip = null;
        var before = _dragOrderBefore;
        var selectedBefore = _dragSelectedBefore;
        _dragOrderBefore = null;
        if (before is null || before.SequenceEqual(_keys, StringComparer.OrdinalIgnoreCase)) return;

        try
        {
            SaveAgentDefs();
        }
        catch (Exception ex)
        {
            CrashLog.Write("DOCK", ex);
            ApplyKeyOrder(before, selectedBefore);
            MessageBox.Show(this,
                "保存 agents.json 失败：" + Environment.NewLine + ex.Message + Environment.NewLine +
                "标签顺序已恢复。", "调整顺序", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyKeyOrder(List<string> order, int selectedIndex)
    {
        _keys.Clear();
        _keys.AddRange(order);
        for (var i = 0; i < _keys.Count; i++)
        {
            if (_agents.TryGetValue(_keys[i], out var ui))
                _chipFlow.Controls.SetChildIndex(ui.Chip, i);
        }
        _selected = Math.Clamp(selectedIndex, 0, _keys.Count);
        _chipFlow.PerformLayout();
        UpdateDockScroll();
        SyncChipSelection();
        UpdateTabHints();
        ApplyHoverMagnification();
    }

    // ---- Dock 相邻联动放大 ----
    private void OnChipHoverChanged(TabChip chip, bool hovered)
    {
        if (hovered) _hoverChip = chip;
        else if (ReferenceEquals(_hoverChip, chip)) _hoverChip = null;
        ApplyHoverMagnification();
    }

    private void ApplyHoverMagnification()
    {
        if (_keys.Count == 0 || _chipFlow is null) return;
        var hoverIdx = -1;
        if (_hoverChip is not null)
        {
            hoverIdx = _keys.FindIndex(k =>
                _agents.TryGetValue(k, out var ui) && ReferenceEquals(ui.Chip, _hoverChip));
        }
        for (var i = 0; i < _keys.Count; i++)
        {
            if (!_agents.TryGetValue(_keys[i], out var ui)) continue;
            if (ReferenceEquals(ui.Chip, _hoverChip) || hoverIdx < 0)
            {
                ui.Chip.SetNeighborScale(1f);
                continue;
            }
            var d = Math.Abs(i - hoverIdx);
            // 邻居按距离衰减：相邻 1.06、隔一个 1.03，其余不放大
            ui.Chip.SetNeighborScale(d == 1 ? 1.06f : d == 2 ? 1.03f : 1f);
        }
    }

    private void OnDockMouseWheel(object? sender, MouseEventArgs e)
    {
        if (_dockMaxScroll <= 0) return;
        var step = (int)Math.Round(e.Delta / 120.0 * UiTheme.S(this, 58)); // 一格约一个图标行（52+6）
        _dockScroll = Math.Clamp(_dockScroll - step, 0, _dockMaxScroll);
        UpdateDockScroll();
    }
}
