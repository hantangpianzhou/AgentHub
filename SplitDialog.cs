using System.Drawing;
using System.Windows.Forms;

namespace AgentHub;

internal sealed class SplitDialog : Form
{
    private readonly List<CheckBox> _boxes = new();

    public List<string> SelectedKeys { get; } = new();

    public SplitDialog(List<(string Key, string Title)> agents, IEnumerable<string> preselect)
    {
        Text = "选择要同屏显示的 Agent";
        // 与其它窗口统一图标，避免对话框标题栏回落到系统默认图标
        Icon = AppIcon.Load();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(320, 60 + agents.Count * 34 + 50);
        BackColor = UiTheme.WindowBack;
        ForeColor = UiTheme.WindowText;
        Font = new Font("Microsoft YaHei UI", 9.5f);

        var y = 18;
        foreach (var a in agents)
        {
            var cb = new CheckBox
            {
                Text = a.Title,
                Tag = a.Key,
                Left = 24,
                Top = y,
                Width = 260,
                ForeColor = UiTheme.WindowText,
                BackColor = UiTheme.WindowBack,
                Checked = preselect.Contains(a.Key)
            };
            Controls.Add(cb);
            _boxes.Add(cb);
            y += 34;
        }

        var ok = new Button
        {
            Text = "确定",
            DialogResult = DialogResult.OK,
            Left = ClientSize.Width - 170,
            Top = y + 10,
            Width = 70
        };
        StyleButton(ok);

        var cancel = new Button
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            Left = ClientSize.Width - 90,
            Top = y + 10,
            Width = 66
        };
        StyleButton(cancel);

        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;

        ok.Click += (_, _) =>
        {
            SelectedKeys.Clear();
            foreach (var cb in _boxes)
                if (cb.Checked && cb.Tag is string key)
                    SelectedKeys.Add(key);
        };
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
}
