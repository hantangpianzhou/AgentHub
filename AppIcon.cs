using System.Drawing;

namespace AgentHub;

/// <summary>
/// 应用图标的唯一来源：从嵌入资源读取，星芒卡牌造型。
///
/// 所有窗口（含 AgentEditDialog / SplitDialog 这类对话框）都必须显式设置
/// <c>Icon = AppIcon.Load()</c> —— MessageBox 的标题栏图标取自 owner 窗口的 Icon，
/// 对话框不设就会回落成系统默认图标，报错弹窗看起来就像「另一个程序」。
/// </summary>
internal static class AppIcon
{
    private static Icon? _cached;

    /// <summary>
    /// 取应用图标（进程内共享同一实例）。返回的对象**不要被 Dispose**：
    /// 它被多个窗口与 MessageBox 同时引用，提前释放会导致其它窗口图标错乱。
    /// </summary>
    public static Icon Load()
    {
        if (_cached is not null) return _cached;
        try
        {
            using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("AgentHub.app.ico");
            _cached = stream is null ? SystemIcons.Application : new Icon(stream);
        }
        catch
        {
            _cached = SystemIcons.Application;
        }
        return _cached;
    }
}
