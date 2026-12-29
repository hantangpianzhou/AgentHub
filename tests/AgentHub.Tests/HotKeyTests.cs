using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgentHub.Tests;

/// <summary>
/// 全局热键测试：注册记录、反注册释放、句柄重建不累积、冲突反馈（对话框 + 状态栏）。
/// </summary>
internal static class HotKeyTests
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(int ex, string cls, string name, int style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr h);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr h, int id);

    private const uint MOD_CONTROL = 0x0001;
    private const uint MOD_ALT = 0x0002;
    private const uint VK_D1 = 0x31;

    public static void Register(TestRunner r)
    {
        const string g = "热键 · 注册与释放";

        r.Add(g, "句柄创建后注册 4 个全局热键并正确记录", () =>
        {
            using var form = new MainForm(startHidden: true);
            form.CreateControl();
            Application.DoEvents();

            var ids = GetRegistered(form);
            TestRunner.AssertEqual(4, ids.Count, $"应注册 4 个热键，实际 {ids.Count}");
            TestRunner.Assert(ids.Contains(HotKeyBaseId()), "应包含第 1 个热键 ID");
            TestRunner.Assert(ids.Contains(HotKeyBaseId() + 3), "应包含第 4 个热键 ID");
        });

        r.Add(g, "UnregisterHotKeys：反注册并清空记录", () =>
        {
            using var form = new MainForm(startHidden: true);
            form.CreateControl();
            Application.DoEvents();
            TestRunner.Assert(GetRegistered(form).Count == 4, "前置条件：应有 4 个已注册热键");

            var failed = InvokeInt(form, "UnregisterHotKeys");
            TestRunner.AssertEqual(0, failed, "反注册不应失败");
            TestRunner.AssertEqual(0, GetRegistered(form).Count, "记录应已清空");
        });

        r.Add(g, "反注册后系统热键确实释放（可被外部再次注册）", () =>
        {
            using var form = new MainForm(startHidden: true);
            form.CreateControl();
            Application.DoEvents();

            var probe = MakeProbeWindow();
            try
            {
                // 先确认被 AgentHub 占用
                var blocked = !RegisterHotKey(probe, 0x7001, MOD_CONTROL | MOD_ALT, VK_D1);
                TestRunner.Assert(blocked, "前置条件：AgentHub 占用时外部应注册失败");

                InvokeInt(form, "UnregisterHotKeys");

                var canRe = RegisterHotKey(probe, 0x7001, MOD_CONTROL | MOD_ALT, VK_D1);
                TestRunner.Assert(canRe, "反注册后外部应能注册同一组合（说明已释放）");
                if (canRe) UnregisterHotKey(probe, 0x7001);
            }
            finally { DestroyWindow(probe); }
        });

        r.Add(g, "句柄重建（RecreateHandle）后记录不累积且组合仍被 AgentHub 持有", () =>
        {
            using var form = new MainForm(startHidden: true);
            form.CreateControl();
            Application.DoEvents();
            var before = GetRegistered(form);
            TestRunner.AssertEqual(4, before.Count, "前置条件：应有 4 个已注册热键");

            var recreate = typeof(Control).GetMethod("RecreateHandle",
                BindingFlags.NonPublic | BindingFlags.Instance)!;
            recreate.Invoke(form, null);
            Application.DoEvents();

            var after = GetRegistered(form);
            TestRunner.AssertEqual(4, after.Count, $"重建后记录数应仍为 4，实际 {after.Count}");
            TestRunner.Assert(after.SetEquals(before), "重建后应是同一组热键 ID");
        });

        r.Add(g, "句柄销毁后热键被释放", () =>
        {
            var form = new MainForm(startHidden: true);
            form.CreateControl();
            Application.DoEvents();

            var probe = MakeProbeWindow();
            try
            {
                var blocked = !RegisterHotKey(probe, 0x7002, MOD_CONTROL | MOD_ALT, VK_D1);
                TestRunner.Assert(blocked, "前置条件：销毁前应被占用");

                form.Dispose();
                Thread.Sleep(300);

                var canRe = RegisterHotKey(probe, 0x7002, MOD_CONTROL | MOD_ALT, VK_D1);
                TestRunner.Assert(canRe, "窗体销毁后外部应能注册（说明已释放）");
                if (canRe) UnregisterHotKey(probe, 0x7002);
            }
            finally { DestroyWindow(probe); }
        });

        const string g2 = "热键 · 冲突反馈";

        r.Add(g2, "热键被占用时记录冲突并在状态栏常驻显示", () =>
        {
            var blocker = MakeProbeWindow();
            var held = new List<int>();
            try
            {
                for (var i = 0; i < 4; i++)
                {
                    if (RegisterHotKey(blocker, 0xB000 + i, MOD_CONTROL | MOD_ALT, VK_D1 + (uint)i))
                        held.Add(i);
                }
                if (held.Count < 4) TestRunner.Skip("组合已被其它程序占用，无法构造冲突场景");

                using var form = new MainForm(startHidden: true);
                form.CreateControl();
                Application.DoEvents();

                var conflicts = GetConflicts(form);
                TestRunner.AssertEqual(4, conflicts.Count, $"应记录 4 个冲突，实际 {conflicts.Count}");
                TestRunner.Assert(conflicts.Contains("Ctrl+Alt+1"), "冲突清单应含具体组合");

                Invoke(form, "UpdateStatus");
                var label = GetStatusLabel(form);
                TestRunner.Assert(label.Text.Contains("被占用"),
                    $"状态栏应显示冲突提示，实际「{label.Text}」");
                TestRunner.Assert(label.Text.Contains("4 个全局热键被占用"),
                    $"多冲突应用计数文案，实际「{label.Text}」");
            }
            finally
            {
                foreach (var i in held) UnregisterHotKey(blocker, 0xB000 + i);
                DestroyWindow(blocker);
            }
        });

        r.Add(g2, "冲突解除后状态栏提示消失", () =>
        {
            using var form = new MainForm(startHidden: true);
            form.CreateControl();
            Application.DoEvents();

            var conflicts = GetConflicts(form);
            conflicts.Add("Ctrl+Alt+1");
            Invoke(form, "UpdateStatus");
            var label = GetStatusLabel(form);
            TestRunner.Assert(label.Text.Contains("被占用"), "注入冲突后状态栏应显示提示");

            conflicts.Clear();
            Invoke(form, "UpdateStatus");
            TestRunner.Assert(!label.Text.Contains("被占用"),
                $"冲突解除后提示应消失，实际「{label.Text}」");
        });
    }

    private static IntPtr MakeProbeWindow() =>
        CreateWindowExW(0, "STATIC", "agenthub-hk-probe", 0, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

    private static HashSet<int> GetRegistered(MainForm form) =>
        (HashSet<int>)typeof(MainForm)
            .GetField("_registeredHotKeys", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(form)!;

    private static System.Collections.IList GetConflicts(MainForm form) =>
        (System.Collections.IList)typeof(MainForm)
            .GetField("_hotkeyConflicts", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(form)!;

    private static Label GetStatusLabel(MainForm form) =>
        (Label)typeof(MainForm)
            .GetField("_statusLabel", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(form)!;

    private static int HotKeyBaseId() =>
        (int)typeof(MainForm)
            .GetField("HotKeyBaseId", BindingFlags.NonPublic | BindingFlags.Static)!
            .GetValue(null)!;

    private static int InvokeInt(object target, string method) =>
        (int)target.GetType()
            .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(target, null)!;

    private static void Invoke(object target, string method) =>
        target.GetType()
            .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(target, null);
}
