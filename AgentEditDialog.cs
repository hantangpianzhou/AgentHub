using System.Drawing;
using System.Windows.Forms;

namespace AgentHub;

// 「手动添加 / 编辑 Agent」表单：补齐自定义程序入口，校验规则复用 MainForm.ValidateDefs
internal sealed class AgentEditDialog : Form
{
    private readonly HashSet<string> _existingKeys;
    private readonly bool _editing;
    private readonly Font _font = new("Microsoft YaHei UI", 9f);
    private readonly Font _titleFont = new("Microsoft YaHei UI", 12f, FontStyle.Bold);

    private readonly TextBox _key = new();
    private readonly TextBox _title = new();
    private readonly TextBox _launch = new();
    private readonly TextBox _processName = new();
    private readonly TextBox _args = new();
    private readonly TextBox _accent = new();
    private readonly Button _browse = new();
    private readonly Button _ok = new();
    private readonly Button _cancel = new();

    public AgentDef? Result { get; private set; }

    public AgentEditDialog(AgentDef? editing, IEnumerable<string> existingKeys)
    {
        _editing = editing is not null;
        _existingKeys = new HashSet<string>(existingKeys, StringComparer.OrdinalIgnoreCase);

        Text = _editing ? "编辑 Agent" : "手动添加 Agent";
        // 必须显式设置：MessageBox 标题栏图标取自 owner 窗口的 Icon，
        // 不设会回落成系统默认图标 —— 本对话框的 3 个报错弹窗都会用到这里
        Icon = AppIcon.Load();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(468, 344);
        BackColor = UiTheme.WindowBack;
        ForeColor = UiTheme.WindowText;
        Font = _font;

        var header = new Label
        {
            Text = Text,
            Font = _titleFont,
            Location = new Point(20, 14),
            AutoSize = true
        };
        Controls.Add(header);

        var top = 52;
        const int labelW = 78;
        const int fieldX = 98;
        const int fieldW = 350;

        AddField("Key", _key, ref top, labelW, fieldX, fieldW, readOnly: _editing);
        _key.PlaceholderText = "唯一标识，如 myagent";
        AddField("名称", _title, ref top, labelW, fieldX, fieldW);
        _title.PlaceholderText = "侧边栏显示名称";

        AddField("启动路径", _launch, ref top, labelW, fieldX, fieldW - 62);
        _launch.PlaceholderText = @"如 %LOCALAPPDATA%\Programs\App\App.exe";
        _browse.Text = "浏览…";
        _browse.Size = new Size(56, 25);
        _browse.Location = new Point(fieldX + fieldW - 56, _launch.Top);
        StyleButton(_browse);
        _browse.Click += (_, _) => BrowseLaunch();
        Controls.Add(_browse);

        AddField("进程名", _processName, ref top, labelW, fieldX, fieldW);
        _processName.PlaceholderText = "不含 .exe，如 WorkBuddy-app";
        AddField("启动参数", _args, ref top, labelW, fieldX, fieldW);
        _args.PlaceholderText = "可选，如 --disable-features=CalculateNativeWinOcclusion";
        AddField("主题色", _accent, ref top, labelW, fieldX, fieldW);
        _accent.PlaceholderText = "可选，如 #808080";

        if (editing is not null)
        {
            _key.Text = editing.Key;
            _title.Text = editing.Title;
            _launch.Text = editing.Launch;
            _processName.Text = editing.ProcessName;
            _args.Text = editing.Args;
            _accent.Text = editing.Accent;
        }

        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 50,
            BackColor = UiTheme.WindowBack
        };
        footer.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };

        _ok.Text = "确定";
        _ok.Size = new Size(86, 28);
        _ok.Location = new Point(ClientSize.Width - 20 - 86, 11);
        StyleButton(_ok);
        _ok.Click += (_, _) => Confirm();

        _cancel.Text = "取消";
        _cancel.Size = new Size(86, 28);
        _cancel.Location = new Point(_ok.Left - 10 - 86, 11);
        StyleButton(_cancel);
        _cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        footer.Controls.Add(_ok);
        footer.Controls.Add(_cancel);
        Controls.Add(footer);

        AcceptButton = _ok;
        CancelButton = _cancel;
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        BackColor = UiTheme.WindowBack;
        ForeColor = UiTheme.WindowText;
        foreach (Control c in Controls)
        {
            if (c is Label l) l.ForeColor = UiTheme.WindowText;
            else if (c is Panel p)
            {
                p.BackColor = UiTheme.WindowBack;
                p.ForeColor = UiTheme.WindowText;
                foreach (Control child in p.Controls)
                    if (child is Button b) StyleButton(b);
            }
        }
        StyleButton(_ok);
        StyleButton(_cancel);
        StyleButton(_browse);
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

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiTheme.ApplyTitleBar(Handle);
    }

    private void AddField(string label, TextBox box, ref int y, int labelW, int fieldX, int fieldW, bool readOnly = false)
    {
        var caption = new Label
        {
            Text = label,
            Location = new Point(20, y + 4),
            Size = new Size(labelW - 20, 22),
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = UiTheme.WindowText
        };
        box.Location = new Point(fieldX, y);
        box.Size = new Size(fieldW, 25);
        box.ReadOnly = readOnly;
        box.BorderStyle = BorderStyle.FixedSingle;
        box.BackColor = readOnly ? UiTheme.ButtonBack : UiTheme.InputBack;
        box.ForeColor = UiTheme.WindowText;
        Controls.Add(caption);
        Controls.Add(box);
        y += 38;
    }

    private void BrowseLaunch()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "选择启动目标",
            Filter = "可执行程序 (*.exe;*.lnk)|*.exe;*.lnk|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        _launch.Text = dlg.FileName;
        var name = Path.GetFileNameWithoutExtension(dlg.FileName);
        if (string.IsNullOrWhiteSpace(_title.Text)) _title.Text = name;
        if (string.IsNullOrWhiteSpace(_processName.Text) &&
            dlg.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            _processName.Text = name;
        if (string.IsNullOrWhiteSpace(_key.Text)) _key.Text = SuggestKey(name);
    }

    private string SuggestKey(string name)
    {
        var key = new string(name.ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray())
            .Trim('-');
        if (string.IsNullOrEmpty(key)) key = "custom";
        var candidate = key;
        var suffix = 2;
        while (_existingKeys.Contains(candidate))
            candidate = key + suffix++;
        return candidate;
    }

    private void Confirm()
    {
        var def = new AgentDef
        {
            Key = _key.Text.Trim(),
            Title = _title.Text.Trim(),
            Launch = _launch.Text.Trim(),
            ProcessName = _processName.Text.Trim(),
            Args = _args.Text.Trim(),
            Accent = string.IsNullOrWhiteSpace(_accent.Text) ? "#808080" : _accent.Text.Trim()
        };

        if (MainForm.ValidateDefs(new List<AgentDef?> { def }, out _).Count == 0)
        {
            MessageBox.Show(this, "请完整填写 Key / 名称 / 启动路径 / 进程名，且 Key 不含空格。",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var target = Environment.ExpandEnvironmentVariables(def.Launch);
        if (!File.Exists(target))
        {
            MessageBox.Show(this, "找不到启动目标：" + target,
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!_editing && _existingKeys.Contains(def.Key))
        {
            MessageBox.Show(this, "Key「" + def.Key + "」已存在，请换一个。",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Result = def;
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _font.Dispose();
            _titleFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
