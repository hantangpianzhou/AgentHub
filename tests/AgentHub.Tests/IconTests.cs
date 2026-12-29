using System.Drawing;
using System.Windows.Forms;

namespace AgentHub.Tests;

/// <summary>
/// 应用图标测试：所有窗口（含对话框）必须使用同一份应用图标。
///
/// 背景：MessageBox 的标题栏图标取自 owner 窗口的 Icon。AgentEditDialog 之前
/// 没设 Icon，导致它弹出的 3 个报错弹窗标题栏显示的是系统默认图标 ——
/// 看起来像「另一个程序报错了」。
/// </summary>
internal static class IconTests
{
    public static void Register(TestRunner r)
    {
        const string g = "应用图标";

        r.Add(g, "AppIcon.Load 返回缓存的单例且不是系统默认图标", () =>
        {
            var a = AppIcon.Load();
            var b = AppIcon.Load();
            TestRunner.Assert(a is not null, "应返回图标");
            TestRunner.Assert(ReferenceEquals(a, b), "多次调用应返回同一实例（进程级共享）");
            TestRunner.Assert(!ReferenceEquals(a, SystemIcons.Application),
                "不应回落到系统默认图标（说明嵌入资源读取失败）");
        });

        r.Add(g, "图标内容正确：深色卡片 + 白色星芒", () =>
        {
            using var bmp = AppIcon.Load().ToBitmap();
            TestRunner.Assert(bmp.Width >= 32, $"尺寸应 >= 32，实际 {bmp.Width}");

            int white = 0, dark = 0, opaque = 0;
            for (var x = 0; x < bmp.Width; x += 2)
            {
                for (var y = 0; y < bmp.Height; y += 2)
                {
                    var p = bmp.GetPixel(x, y);
                    if (p.A < 200) continue;      // 透明背景不计
                    opaque++;
                    if (p.R > 230 && p.G > 230 && p.B > 230) white++;
                    else if (p.R < 80 && p.G < 80 && p.B < 80) dark++;
                }
            }
            var whiteRatio = opaque == 0 ? 0 : (double)white / opaque;
            var darkRatio = opaque == 0 ? 0 : (double)dark / opaque;
            Console.WriteLine($"         不透明像素 {opaque}，白色 {white}（{whiteRatio:P0}），深色 {dark}（{darkRatio:P0}）");

            TestRunner.Assert(white > 0, "应存在白色星芒像素");
            TestRunner.Assert(dark > 0, "应存在深色卡片像素");
            TestRunner.Assert(whiteRatio > 0.02 && whiteRatio < 0.45,
                $"白色占比应在 2%~45%（星芒），实际 {whiteRatio:P1}");
            TestRunner.Assert(darkRatio > 0.20 && darkRatio < 0.95,
                $"深色占比应在 20%~95%（卡片），实际 {darkRatio:P1}");
        });

        r.Add(g, "MainForm / AgentEditDialog / SplitDialog 使用同一应用图标", () =>
        {
            using var main = new MainForm(startHidden: true);
            using var edit = new AgentEditDialog(null, Array.Empty<string>());
            using var split = new SplitDialog(new List<(string, string)>(), Array.Empty<string>());

            var app = AppIcon.Load();
            TestRunner.Assert(ReferenceEquals(main.Icon, app), "MainForm 应使用应用图标");
            TestRunner.Assert(ReferenceEquals(edit.Icon, app), "AgentEditDialog 应使用应用图标");
            TestRunner.Assert(ReferenceEquals(split.Icon, app), "SplitDialog 应使用应用图标");

            // 这三个窗口弹出的 MessageBox 标题栏图标都取自自身 Icon，
            // 因此三者一致即意味着所有弹窗的标题栏图标统一
        });
    }
}
