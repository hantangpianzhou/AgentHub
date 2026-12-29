using System.Drawing;
using Microsoft.Win32;

namespace AgentHub;

// 统一主题与 DPI 度量：
//   - 暗色主题：读取 Windows「应用使用浅色主题」设置（AppsUseLightTheme=0 为暗色），
//     也支持用环境变量 AGENTHUB_THEME=dark|light 覆盖（便于截图/调试）；主窗体定时器轮询 Refresh() 实时切换
//   - DPI：S(control, px) 按 DeviceDpi 把 96 DPI 设计值换算为当前物理像素，供 Dock 等自绘控件使用
internal static class UiTheme
{
    private static bool _isDark;
    private static bool _initialized;
    private static string? _envOverride;

    public static bool IsDark => _isDark;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        _envOverride = Environment.GetEnvironmentVariable("AGENTHUB_THEME");
        _isDark = Detect();
    }

    // 轮询系统主题是否变化，有变化返回 true（由主窗体负责重绘）
    public static bool Refresh()
    {
        var next = Detect();
        if (next == _isDark) return false;
        _isDark = next;
        return true;
    }

    private static bool Detect()
    {
        var env = _envOverride?.Trim().ToLowerInvariant();
        if (env == "dark") return true;
        if (env == "light") return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int light) return light == 0;
        }
        catch { }
        return false;
    }

    // ---- DPI 换算 ----
    public static int S(Control c, int px) => Math.Max(1, (int)Math.Round(px * c.DeviceDpi / 96.0));
    public static float F(Control c, float px) => Math.Max(0.5f, (float)(px * c.DeviceDpi / 96.0));

    // ---- 调色板 ----
    public static Color WindowBack => IsDark ? Color.FromArgb(31, 31, 35) : SystemColors.Control;
    public static Color WindowText => IsDark ? Color.FromArgb(230, 230, 235) : SystemColors.ControlText;
    public static Color Surface => IsDark ? Color.FromArgb(23, 23, 26) : Color.White;
    public static Color Border => IsDark ? Color.FromArgb(58, 58, 68) : SystemColors.ControlDark;
    public static Color SubtleBorder => IsDark ? Color.FromArgb(52, 52, 60) : SystemColors.ControlLight;
    public static Color TextMuted => IsDark ? Color.FromArgb(154, 154, 165) : SystemColors.GrayText;
    public static Color InputBack => IsDark ? Color.FromArgb(44, 44, 51) : SystemColors.Window;
    public static Color Danger => IsDark ? Color.FromArgb(255, 107, 94) : Color.FromArgb(255, 69, 58);
    public static Color Warning => IsDark ? Color.FromArgb(255, 190, 92) : Color.FromArgb(200, 120, 0);

    // Dock / 图标
    public static Color HoverBackground => IsDark ? Color.FromArgb(46, 46, 53) : Color.FromArgb(242, 243, 245);
    public static Color ActiveBackground => IsDark ? Color.FromArgb(31, 58, 94) : Color.FromArgb(232, 240, 254);
    public static Color ActiveAccent => IsDark ? Color.FromArgb(76, 154, 255) : Color.FromArgb(22, 119, 255);
    public static Color SplitBackground => IsDark ? Color.FromArgb(28, 45, 66) : Color.FromArgb(244, 248, 255);
    public static Color SplitBorder => IsDark ? Color.FromArgb(58, 104, 160) : Color.FromArgb(169, 200, 255);
    public static Color ScrollThumb => IsDark ? Color.FromArgb(170, 125, 125, 140) : Color.FromArgb(150, 110, 110, 120);
    public static Color AddButtonBack => IsDark ? Color.FromArgb(62, 62, 72) : SystemColors.ControlDark;
    public static Color AddButtonHover => IsDark ? Color.FromArgb(84, 84, 98) : SystemColors.ControlDarkDark;

    // Tooltip
    public static Color ToolTipBack => IsDark ? Color.FromArgb(48, 48, 56) : Color.FromArgb(45, 45, 50);
    public static Color ToolTipText => IsDark ? Color.FromArgb(240, 240, 245) : Color.FromArgb(235, 235, 240);
    public static Color ToolTipBorder => IsDark ? Color.FromArgb(86, 86, 98) : Color.FromArgb(78, 78, 88);

    // 菜单
    public static Color MenuBack => IsDark ? Color.FromArgb(42, 42, 48) : Color.FromArgb(249, 249, 249);
    public static Color MenuText => IsDark ? Color.FromArgb(230, 230, 235) : Color.FromArgb(24, 24, 24);
    public static Color MenuHover => IsDark ? Color.FromArgb(58, 58, 66) : Color.FromArgb(236, 236, 236);
    public static Color MenuPressed => IsDark ? Color.FromArgb(70, 70, 80) : Color.FromArgb(228, 228, 228);
    public static Color MenuSep => IsDark ? Color.FromArgb(62, 62, 72) : Color.FromArgb(232, 232, 232);
    public static Color GlyphColor => IsDark ? Color.FromArgb(200, 200, 210) : Color.FromArgb(70, 70, 70);
    public static Color GlyphMuted => IsDark ? Color.FromArgb(150, 150, 162) : Color.FromArgb(120, 120, 120);

    // 对话框 / 面板控件
    public static Color ButtonBack => IsDark ? Color.FromArgb(52, 52, 60) : SystemColors.Control;
    public static Color ButtonBorder => IsDark ? Color.FromArgb(80, 80, 92) : SystemColors.ControlDark;

    // 暗色标题栏（Win10 1809+ / Win11）；旧系统调用失败直接忽略
    public static void ApplyTitleBar(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            var dark = IsDark ? 1 : 0;
            Native.DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        }
        catch { }
    }
}
