using System.Diagnostics;
using System.Windows.Forms;

namespace AgentHub;

// 托盘常驻：最小化收进托盘、开机自启、打开配置目录
internal sealed partial class MainForm
{
    private void BuildTray()
    {
        _tray.Icon = Icon;
        _tray.Text = "AgentHub — 多 Agent 工作台";
        _trayShow.Click += (_, _) => ShowFromTray();
        _trayAutoStart.CheckOnClick = true;
        _trayAutoStart.Click += (_, _) => ToggleAutoStart(_trayAutoStart.Checked);
        var openDir = new ToolStripMenuItem("打开配置目录");
        openDir.Click += (_, _) => OpenConfigDir();
        var exit = new ToolStripMenuItem("退出 AgentHub（脱离所有 Agent）");
        exit.Click += (_, _) => { _exiting = true; Close(); };

        _trayMenu.Font = MenuFont;
        _trayMenu.Items.Add(_trayShow);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(_trayAutoStart);
        _trayMenu.Items.Add(openDir);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(exit);
        _trayMenu.Opening += (_, _) => _trayAutoStart.Checked = AutoStart.IsEnabled();

        _tray.ContextMenuStrip = _trayMenu;
        _tray.DoubleClick += (_, _) => ShowFromTray();
        _tray.Visible = true;
    }

    private void ShowFromTray()
    {
        if (_exiting || IsDisposed) return;
        _allowVisible = true;
        EnsureBuilt();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        if (!Visible) Show();
        Activate();
        BringToFront();
        _ = EnsureUiInitializedAsync();
        ShowHotKeyWarningIfAny();
    }

    private void HideToTray(bool showHint)
    {
        if (!Visible) return;
        SaveUiState();
        Hide();
        if (showHint && !_trayHintShown)
        {
            _trayHintShown = true;
            _tray.ShowBalloonTip(2500, "AgentHub 仍在运行",
                "窗口已收进托盘，Agent 保持连接未脱离；右键托盘图标可退出。", ToolTipIcon.Info);
        }
    }

    private void ToggleAutoStart(bool enabled)
    {
        if (AutoStart.SetEnabled(enabled)) return;
        _trayAutoStart.Checked = AutoStart.IsEnabled();
        _tray.ShowBalloonTip(2500, "开机自启设置失败",
            "无法写入当前用户的启动项，可能被安全软件拦截。", ToolTipIcon.Warning);
    }

    private void OpenConfigDir()
    {
        try
        {
            AppPaths.EnsureDir();
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppPaths.ConfigDir + "\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex) { CrashLog.Write("TRAY", ex); }
    }
}
