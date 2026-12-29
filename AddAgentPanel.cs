using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace AgentHub;

// 主内容区默认空态的「添加 Agent」面板：内置常见 Agent 扫描 + 选择快捷方式/exe 直接加入
internal sealed class AddAgentPanel : Panel
{
    private readonly Func<IEnumerable<AgentDef>> _existingDefs;
    private readonly Action<AgentDef> _onAdd;

    private readonly Panel _card = new();
    private readonly Label _hint = new();
    private readonly Label _scanTitle = new();
    private readonly Label _subtitle = new();
    private readonly Label _desc = new();
    private readonly Label _formTitle = new();
    private readonly Label _header = new();
    private readonly Panel _divider = new();
    private readonly FlowLayoutPanel _scanList = new();
    private readonly Button _rescan = new();
    private readonly Button _pick = new();
    private readonly CheckBox _autoStart = new();
    private List<ScannedAgent>? _scanCache;
    // 扫描进行中标志：防止构造时自动扫描与「重新扫描」并发抢线程池
    private volatile bool _scanning;

    private readonly Font _titleFont = new("Microsoft YaHei UI", 12f, FontStyle.Bold);
    private readonly Font _bodyFont = new("Microsoft YaHei UI", 9f);
    private readonly Font _subFont = new("Microsoft YaHei UI", 8.5f);

    private const int BaseCardWidth = 468;
    private const int BaseCardHeight = 432;
    private int _cardW = BaseCardWidth;
    private int _cardH = BaseCardHeight;

    public AddAgentPanel(Func<IEnumerable<AgentDef>> existingDefs, Action<AgentDef> onAdd)
    {
        _existingDefs = existingDefs;
        _onAdd = onAdd;

        Dock = DockStyle.Fill;
        BackColor = UiTheme.WindowBack;
        Visible = false;

        _card.BackColor = UiTheme.WindowBack;
        _card.ForeColor = UiTheme.WindowText;
        _card.Font = _bodyFont;
        Controls.Add(_card);

        _header.Text = "添加 Agent";
        _header.Font = _titleFont;
        _header.AutoSize = true;
        _subtitle.Text = "点选扫描到的常见 Agent 直接加入，或选择任意快捷方式 / 应用 exe";
        _subtitle.Font = _subFont;
        _subtitle.ForeColor = UiTheme.TextMuted;
        _subtitle.AutoSize = true;
        _card.Controls.Add(_header);
        _card.Controls.Add(_subtitle);

        // 常见 Agent 扫描区
        _scanTitle.Text = "本机常见 Agent（扫描中…）";
        _scanTitle.Font = _bodyFont;
        _scanTitle.TextAlign = ContentAlignment.MiddleLeft;

        _rescan.Text = "重新扫描";
        _rescan.Font = _subFont;
        _rescan.Click += (_, _) => RefreshScan(force: true);

        _scanList.FlowDirection = FlowDirection.LeftToRight;
        _scanList.WrapContents = true;
        _scanList.AutoScroll = true;
        _scanList.BackColor = UiTheme.WindowBack;

        _card.Controls.Add(_scanTitle);
        _card.Controls.Add(_rescan);
        _card.Controls.Add(_scanList);

        _divider.BackColor = UiTheme.Border;
        _formTitle.Text = "添加其他应用";
        _formTitle.Font = _bodyFont;
        _formTitle.TextAlign = ContentAlignment.MiddleLeft;
        _desc.Text = "选择开始菜单/桌面上的 .lnk 快捷方式，或应用对应的 .exe，\r\n自动识别名称与进程后直接加入列表，无需填写表单。";
        _desc.Font = _subFont;
        _desc.ForeColor = UiTheme.TextMuted;

        _pick.Text = "选择快捷方式或应用 exe…";
        _pick.Font = _bodyFont;
        _pick.Click += (_, _) => PickLaunch();

        _autoStart.Text = "开机自启（登录后收进托盘运行，不显示窗口）";
        _autoStart.Font = _subFont;
        _autoStart.ForeColor = UiTheme.WindowText;
        _autoStart.Checked = AutoStart.IsEnabled();
        _autoStart.CheckedChanged += (_, _) =>
        {
            if (AutoStart.SetEnabled(_autoStart.Checked)) return;
            _autoStart.Checked = AutoStart.IsEnabled();
            _hint.Text = "开机自启设置失败：无法写入当前用户启动项";
        };

        _hint.ForeColor = UiTheme.Danger;
        _hint.Font = _subFont;
        _hint.TextAlign = ContentAlignment.MiddleLeft;
        _hint.AutoEllipsis = true;

        _card.Controls.Add(_divider);
        _card.Controls.Add(_formTitle);
        _card.Controls.Add(_desc);
        _card.Controls.Add(_pick);
        _card.Controls.Add(_autoStart);
        _card.Controls.Add(_hint);

        ApplyTheme();
        Resize += (_, _) => CenterCard();
        ApplyLayout();
        CenterCard();
        RefreshScan();
    }

    // DPI 感知布局：所有固定像素值按当前 DeviceDpi 缩放，PerMonitorV2 跨屏时由 MainForm 重新调用
    public void ApplyLayout()
    {
        _cardW = UiTheme.S(this, BaseCardWidth);
        _cardH = UiTheme.S(this, BaseCardHeight);
        _card.Size = new Size(_cardW, _cardH);

        var s = UiTheme.S(this, 1);
        _header.Location = new Point(20 * s, 12 * s);
        _subtitle.Location = new Point(21 * s, 40 * s);
        _scanTitle.Location = new Point(20 * s, 68 * s);
        _scanTitle.Size = new Size(320 * s, 24 * s);
        _rescan.Size = new Size(76 * s, 24 * s);
        _rescan.Location = new Point(_cardW - 20 * s - 76 * s, 68 * s);
        _scanList.Location = new Point(20 * s, 98 * s);
        _scanList.Size = new Size(_cardW - 40 * s, 128 * s);
        _divider.Location = new Point(20 * s, 234 * s);
        _divider.Size = new Size(_cardW - 40 * s, 1);
        _formTitle.Location = new Point(20 * s, 242 * s);
        _formTitle.Size = new Size(200 * s, 24 * s);
        _desc.Location = new Point(21 * s, 270 * s);
        _desc.Size = new Size(_cardW - 42 * s, 40 * s);
        _pick.Location = new Point(20 * s, 316 * s);
        _pick.Size = new Size(_cardW - 40 * s, 38 * s);
        _autoStart.Location = new Point(20 * s, 362 * s);
        _autoStart.Size = new Size(_cardW - 40 * s, 24 * s);
        _hint.Location = new Point(20 * s, 392 * s);
        _hint.Size = new Size(_cardW - 40 * s, 24 * s);
    }

    // 应用当前明暗主题（FlatStyle.System 按钮会忽略自定义配色，这里统一切 Flat 并按主题着色）
    public void ApplyTheme()
    {
        var back = UiTheme.WindowBack;
        var text = UiTheme.WindowText;
        BackColor = back;
        _card.BackColor = back;
        _card.ForeColor = text;
        _subtitle.ForeColor = UiTheme.TextMuted;
        _desc.ForeColor = UiTheme.TextMuted;
        _scanTitle.ForeColor = text;
        _scanList.BackColor = back;
        _hint.ForeColor = UiTheme.Danger;
        _autoStart.ForeColor = text;
        _divider.BackColor = UiTheme.Border;
        StyleButton(_rescan);
        StyleButton(_pick);
        foreach (Control c in _scanList.Controls)
        {
            if (c is Button b) StyleButton(b);
            else if (c is Label l) l.ForeColor = UiTheme.TextMuted;
        }
    }

    private static void StyleButton(Button b)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = UiTheme.ButtonBorder;
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.MouseOverBackColor = UiTheme.HoverBackground;
        b.FlatAppearance.MouseDownBackColor = UiTheme.ActiveBackground;
        b.BackColor = UiTheme.ButtonBack;
        b.ForeColor = UiTheme.WindowText;
        b.UseVisualStyleBackColor = false;
    }

    private void CenterCard()
    {
        _card.Location = new Point(
            Math.Max(0, (Width - _cardW) / 2),
            Math.Max(0, (Height - _cardH) / 2));
    }

    // 异步扫描本机常见 Agent，避免遍历安装目录与快捷方式时卡住 UI；同会话复用结果，重新扫描才强制刷新
    public void RefreshScan(bool force = false)
    {
        var auto = AutoStart.IsEnabled();
        if (_autoStart.Checked != auto) _autoStart.Checked = auto;

        if (!force && _scanCache is not null)
        {
            RenderScan(_scanCache);
            return;
        }

        // 并发保护：CommonAgents.Scan 内部会并行枚举全部进程（占满线程池），
        // 构造时自动扫描与用户点「重新扫描」若同时进行，两个扫描互相抢线程，
        // 实测耗时会在 3 秒 ~ 30 秒之间剧烈波动。扫描进行中时直接忽略新的请求 ——
        // 反正马上就有结果。
        if (_scanning) return;

        _scanTitle.Text = "本机常见 Agent（扫描中…）";
        _scanList.Controls.Clear();
        _rescan.Enabled = false;
        _scanning = true;
        try
        {
            _ = Task.Run(CommonAgents.Scan).ContinueWith(t =>
            {
                if (IsDisposed) return;
                var result = t.IsFaulted ? new List<ScannedAgent>() : t.Result;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        _scanning = false;
                        if (!t.IsFaulted) _scanCache = result;
                        RenderScan(result);
                    }));
                }
                catch (InvalidOperationException)
                {
                    // 控件已销毁，回填无处可去 —— 但必须放开标志，
                    // 否则这个面板后续的所有刷新都会被误判为「正在扫描」而永久忽略
                    _scanning = false;
                }
            }, TaskScheduler.Default);
        }
        catch (Exception)
        {
            _scanning = false;
            _rescan.Enabled = true;
            _scanTitle.Text = "本机常见 Agent（扫描失败）";
        }
    }

    private void RenderScan(List<ScannedAgent> found)
    {
        if (IsDisposed) return;
        _rescan.Enabled = true;
        _scanTitle.Text = $"本机常见 Agent（检测到 {found.Count} 个）";
        _scanList.Controls.Clear();

        if (found.Count == 0)
        {
            _scanList.Controls.Add(new Label
            {
                Text = "未检测到已安装的常见 Agent，可在下方选择快捷方式或 exe",
                Font = _subFont,
                ForeColor = UiTheme.TextMuted,
                AutoSize = true,
                Margin = new Padding(2, 6, 0, 0)
            });
            return;
        }

        var existing = new HashSet<string>(_existingDefs().Select(d => d.Key), StringComparer.OrdinalIgnoreCase);
        foreach (var item in found)
        {
            var already = existing.Contains(item.Def.Key);
            var btn = new Button
            {
                Text = already ? item.Def.Title + " · 已在列表" : item.Def.Title + "  (" + item.Source + ")",
                Font = _subFont,
                Size = new Size(204, 30),
                Margin = new Padding(0, 0, 8, 6),
                Enabled = !already,
                Tag = item
            };
            StyleButton(btn);
            btn.Click += (_, _) => _onAdd(((ScannedAgent)btn.Tag!).Def);
            _scanList.Controls.Add(btn);
        }
        ApplyTheme();
    }

    private void PickLaunch()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "选择快捷方式或应用 exe",
            Filter = "快捷方式或应用 (*.lnk;*.exe)|*.lnk;*.exe|快捷方式 (*.lnk)|*.lnk|应用程序 (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        AddFromPath(dlg.FileName);
    }

    private void AddFromPath(string path)
    {
        if (!File.Exists(path))
        {
            _hint.Text = "文件不存在：" + path;
            return;
        }

        var ext = Path.GetExtension(path);
        var isLnk = ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase);
        if (!isLnk && !ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            _hint.Text = "只支持 .lnk 快捷方式或 .exe 应用";
            return;
        }

        string? targetExe = null;
        if (isLnk)
        {
            var target = CommonAgents.ResolveShortcutTarget(path);
            if (!string.IsNullOrEmpty(target) &&
                target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(target))
                targetExe = target;
        }
        else
        {
            targetExe = path;
        }

        var title = isLnk
            ? Path.GetFileNameWithoutExtension(path)
            : DescribeExe(targetExe!) ?? Path.GetFileNameWithoutExtension(path);
        title = title.Trim();
        if (title.Length == 0) title = Path.GetFileNameWithoutExtension(path);

        var processName = targetExe is not null
            ? Path.GetFileNameWithoutExtension(targetExe)
            : Path.GetFileNameWithoutExtension(path);
        if (string.IsNullOrWhiteSpace(processName))
        {
            _hint.Text = "无法识别进程名，请改用应用 exe 或指向 exe 的快捷方式";
            return;
        }

        // 同一启动目标或同一进程名视为已添加，避免重复项
        var dup = _existingDefs().FirstOrDefault(d =>
            string.Equals(d.ProcessName, processName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Expand(d.Launch), path, StringComparison.OrdinalIgnoreCase) ||
            (targetExe is not null && string.Equals(Expand(d.Launch), targetExe, StringComparison.OrdinalIgnoreCase)));
        if (dup is not null)
        {
            _hint.Text = $"「{dup.Title}」已在列表中，无需重复添加";
            return;
        }

        var def = new AgentDef
        {
            Key = SuggestKey(title),
            Title = title,
            Launch = path,
            ProcessName = processName,
            // 只对 Electron/Chromium 应用注入遮挡检测开关；非 Chromium 应用不认这个参数，
            // 无条件注入可能让其启动异常
            Args = CommonAgents.ResolveArgs(path, targetExe ?? path),
            Accent = "#808080"
        };

        if (MainForm.ValidateDefs(new List<AgentDef?> { def }, out _).Count == 0)
        {
            _hint.Text = "无法添加：名称或进程名无效";
            return;
        }

        _hint.Text = "";
        _onAdd(def);
    }

    private static string Expand(string path)
    {
        try { return Environment.ExpandEnvironmentVariables(path); }
        catch { return path; }
    }

    private static string? DescribeExe(string exePath)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath);
            foreach (var candidate in new[] { info.FileDescription, info.ProductName })
            {
                var text = candidate?.Trim();
                if (string.IsNullOrWhiteSpace(text)) continue;
                if (text.Equals("Electron", StringComparison.OrdinalIgnoreCase) ||
                    text.Equals("Application", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("Uninstall", StringComparison.OrdinalIgnoreCase) ||
                    text.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    continue;
                return text;
            }
        }
        catch { }
        return null;
    }

    private string SuggestKey(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var lower in name.Trim().ToLowerInvariant())
        {
            if ((lower >= 'a' && lower <= 'z') || (lower >= '0' && lower <= '9'))
                sb.Append(lower);
            else if (sb.Length > 0 && sb[^1] != '-')
                sb.Append('-');
        }
        var baseKey = sb.ToString().Trim('-');
        if (baseKey.Length == 0) baseKey = "app";

        var existing = new HashSet<string>(_existingDefs().Select(d => d.Key), StringComparer.OrdinalIgnoreCase);
        if (!existing.Contains(baseKey)) return baseKey;
        var suffix = 2;
        while (existing.Contains(baseKey + "-" + suffix)) suffix++;
        return baseKey + "-" + suffix;
    }

    public void FocusPrimary()
    {
        if (!Visible || IsDisposed) return;
        try { _pick.Focus(); } catch { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _titleFont.Dispose();
            _bodyFont.Dispose();
            _subFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
