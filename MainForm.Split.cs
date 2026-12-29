using System.Windows.Forms;

namespace AgentHub;

// 分屏：多选同屏显示，2 个左右分屏、3~4 个 2×2
internal sealed partial class MainForm
{
    private void BuildSplitSurface()
    {
        _splitGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.WindowBack,
            Margin = new Padding(0),
            Padding = new Padding(0),
            Visible = false
        };

        for (var i = 0; i < _cells.Length; i++)
        {
            _cells[i] = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Margin = new Padding(1)
            };

            _cellHint[i] = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = UiTheme.TextMuted,
                Font = HintFont,
                Text = ""
            };
            _cells[i].Controls.Add(_cellHint[i]);
        }

        _content.Controls.Add(_splitGrid);
        ConfigureGrid(2);
    }

    private void ConfigureGrid(int count)
    {
        _splitGrid.SuspendLayout();

        foreach (var c in _cells)
            if (c.Parent != null) _splitGrid.Controls.Remove(c);

        _splitGrid.ColumnStyles.Clear();
        _splitGrid.RowStyles.Clear();

        _splitGrid.ColumnCount = 2;
        _splitGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _splitGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        if (count <= 2)
        {
            _splitGrid.RowCount = 1;
            _splitGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        }
        else
        {
            _splitGrid.RowCount = 2;
            _splitGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            _splitGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        }

        for (var i = 0; i < _cells.Length && i < count; i++)
        {
            var row = count <= 2 ? 0 : i / 2;
            var col = count <= 2 ? i : i % 2;
            _splitGrid.Controls.Add(_cells[i], col, row);
        }

        _splitGrid.ResumeLayout(true);
    }

    private async Task EnterSplitAsync()
    {
        if (_splitKeys.Count < 2 && !PromptSplit())
        {
            // 回退到最后一个合法标签，避免 SelectIndex(0) 在空配置时再次进入分屏形成递归弹窗
            var fallback = Math.Min(_selected, _keys.Count - 1);
            if (fallback >= 0) SelectIndex(fallback, autoStart: false);
            return;
        }

        // 重新为分屏成员开启自动接管。
        // PromptSplit 只在「本次选择不足 2 个」时才被调用；若沿用上次的分屏组合，
        // AutoAttach 会在离开分屏时被 LeaveSplitLayout 复位，这里必须补回，
        // 否则分屏内已运行的 Agent 会退回「再点一次确认」的交互
        foreach (var k in _splitKeys)
            if (_agents.TryGetValue(k, out var splitUi)) splitUi.Host.AutoAttach = true;

        _splitGrid.Visible = true;
        _splitGrid.BringToFront();
        SyncChipSelection();
        UpdateStatus();
        await LayoutSplitAsync();
        SaveUiState();
    }

    private async Task LayoutSplitAsync(HashSet<string>? running = null)
    {
        if (_layoutBusy) return;
        _layoutBusy = true;

        try
        {
            var snapshot = running ?? SnapshotRunningProcesses(_splitKeys.Select(k => _agents[k].Def.ProcessName));
            ConfigureGrid(_splitKeys.Count);
            _splitGrid.Visible = true;
            _splitGrid.BringToFront();

            for (var i = 0; i < _splitKeys.Count; i++)
            {
                var host = _agents[_splitKeys[i]].Host;

                if (!snapshot.Contains(host.Def.ProcessName) && !host.Embedded)
                {
                    _cellHint[i].Text = host.Def.Title + " 未启动";
                    host.Show(false);
                    continue;
                }

                host.MoveTo(_cells[i]);
                host.Show(true);
                await host.EnsureStartedAsync(_shutdownCts.Token);
                await Task.Delay(120, _shutdownCts.Token);
            }

            UpdatePanelVisibility();
            UpdateCellHints();
        }
        catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested)
        {
            // 主窗体关闭中，忽略布局取消
        }
        finally
        {
            _layoutBusy = false;
        }
    }

    private void LeaveSplitLayout()
    {
        if (_splitKeys.Count == 0) return;
        // 复位 AutoAttach：它是「进入分屏时自动接管既有窗口」的临时开关，
        // 由 PromptSplit 在选中分屏成员时置位。离开分屏后若不复位，下次点「打开」
        // 会跳过「再点一次确认」的防误抢保护，直接接管用户自己开的窗口。
        // 只复位分屏成员，不动其它 Agent（如 --tab= 启动时单独置位的那个）
        foreach (var k in _splitKeys)
            if (_agents.TryGetValue(k, out var splitUi)) splitUi.Host.AutoAttach = false;

        foreach (var ui in _agents.Values)
            ui.Host.MoveTo(_content);
    }

    private bool PromptSplit()
    {
        using var dlg = new SplitDialog(_agents.Values
            .Select(ui => (ui.Def.Key, ui.Def.Title))
            .ToList(), _splitKeys);

        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        if (dlg.SelectedKeys.Count < 2)
        {
            MessageBox.Show(this, "分屏至少选 2 个。", "AgentHub",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        _splitKeys.Clear();
        _splitKeys.AddRange(dlg.SelectedKeys);
        foreach (var k in _splitKeys) _agents[k].Host.AutoAttach = true;
        return true;
    }

    private async void PromptSplitAsync()
    {
        if (!PromptSplit()) return;
        _selected = _keys.Count;
        _splitGrid.Visible = true;
        _splitGrid.BringToFront();
        SyncChipSelection();
        UpdateStatus();
        await LayoutSplitAsync();
        SaveUiState();
    }
}
