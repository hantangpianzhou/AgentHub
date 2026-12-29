using System.Windows.Forms;

namespace AgentHub;

// 全局共享的悬浮缩放动画调度器：仅在有 TabChip 处于动画中时运行，空转回调为 0
internal static class DockAnimController
{
    private static readonly HashSet<TabChip> Active = new();
    private static readonly System.Windows.Forms.Timer Timer = new() { Interval = 16 };

    static DockAnimController()
    {
        Timer.Tick += (_, _) => Tick();
    }

    public static void Register(TabChip chip)
    {
        Active.Add(chip);
        if (!Timer.Enabled) Timer.Start();
    }

    public static void Unregister(TabChip chip)
    {
        Active.Remove(chip);
        if (Active.Count == 0) Timer.Stop();
    }

    private static void Tick()
    {
        if (Active.Count == 0)
        {
            Timer.Stop();
            return;
        }

        foreach (var chip in Active.ToArray())
        {
            if (!chip.TickAnim()) Active.Remove(chip);
        }

        if (Active.Count == 0) Timer.Stop();
    }
}
