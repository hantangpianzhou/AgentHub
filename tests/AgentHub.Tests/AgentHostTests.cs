using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgentHub.Tests;

/// <summary>
/// AgentHost 行为测试：取消语义、进程归属校验、嵌入后的可见性时序。
/// 覆盖 2026-12-29 几轮修复中靠单元测试逼出来的缺陷。
/// </summary>
internal static class AgentHostTests
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? cls, string? title);

    public static void Register(TestRunner r)
    {
        const string g = "AgentHost · 取消语义";

        r.Add(g, "调用方令牌已取消时不执行任何副作用（不拉进程、不写状态）", () =>
        {
            // 刻意**不依赖外部程序**：Windows 记事本是单实例应用，机器上若已开着，
            // FindExistingWindow 会直接命中它并走「再点一次确认」路径立即返回，
            // 构不成「启动链在途」的场景；而用另一个程序（如 powershell）又会在
            // 清理时与其它用例抢进程。改用「令牌已取消」这一确定性场景，
            // 比「在途时取消」更可控，也不受单实例与权限影响。
            var host = NewHost("t1");
            var cts = new CancellationTokenSource();
            cts.Cancel();

            var sw = Stopwatch.StartNew();
            host.EnsureStartedAsync(cts.Token).GetAwaiter().GetResult();
            sw.Stop();

            TestRunner.Assert(sw.ElapsedMilliseconds < 500,
                $"应立即返回，实际 {sw.ElapsedMilliseconds} ms");
            TestRunner.Assert(host.OwnedPid == null, $"不应拉起进程，OwnedPid={host.OwnedPid}");
            TestRunner.Assert(host.State != AgentState.Failed,
                $"不应写失败态，实际 State={host.State} Status={host.Status}");
            TestRunner.Assert(!host.Starting, $"Starting 应为 false，实际 {host.Starting}");
        });

        r.Add(g, "WaitForWindowAsync：令牌已取消时立即抛出取消异常", () =>
        {
            var host = NewHost("t1b");
            var cts = new CancellationTokenSource();
            cts.Cancel();
            var mi = typeof(AgentHost).GetMethod("WaitForWindowAsync",
                BindingFlags.NonPublic | BindingFlags.Instance)!;

            var sw = Stopwatch.StartNew();
            var task = (Task)mi.Invoke(host,
                new object[] { TimeSpan.FromSeconds(90), cts.Token })!;
            var canceled = false;
            try { task.Wait(3000); }
            catch (AggregateException ae) when (ae.InnerException is OperationCanceledException)
            { canceled = true; }
            sw.Stop();

            TestRunner.Assert(canceled, "已取消令牌应让等待立即以取消异常结束");
            TestRunner.Assert(sw.ElapsedMilliseconds < 500,
                $"应立即返回，实际 {sw.ElapsedMilliseconds} ms");
        });

        r.Add(g, "取消只作用一次：下一轮启动仍可正常执行", () =>
        {
            var host = NewHost("t2");
            var task = host.EnsureStartedAsync(CancellationToken.None);
            Thread.Sleep(60);
            host.CancelPending();
            task.Wait(3000);

            // 关键回归点：曾经用常驻 CTS，取消一次后该 host 永久无法再启动
            host.EnsureStartedAsync(CancellationToken.None).GetAwaiter().GetResult();
            TestRunner.AssertEqual(AgentState.Failed, host.State,
                $"取消后新一轮应能走到启动逻辑（exe 不存在 -> Failed），实际 State={host.State}");
        });

        r.Add(g, "移除语义（alsoCancelNext=true）会取消下一轮启动", () =>
        {
            var host = NewHost("t3");
            host.CancelPending(alsoCancelNext: true);
            host.EnsureStartedAsync(CancellationToken.None).GetAwaiter().GetResult();
            TestRunner.Assert(host.State != AgentState.Failed,
                $"移除语义下这一轮应被取消，实际 State={host.State}");
        });

        r.Add(g, "编辑语义（默认）不影响下一轮启动", () =>
        {
            var host = NewHost("t4");
            host.CancelPending();   // 默认 alsoCancelNext=false
            host.EnsureStartedAsync(CancellationToken.None).GetAwaiter().GetResult();
            TestRunner.AssertEqual(AgentState.Failed, host.State,
                $"编辑语义下这一轮应正常启动，实际 State={host.State} Status={host.Status}");
        });

        r.Add(g, "EmbedAsync 入口：容器已释放时立即取消且不触碰窗口句柄", () =>
        {
            var panel = new Panel();   // 从未创建句柄
            var host = new AgentHost(NewDef("t5"), panel);
            var embed = typeof(AgentHost).GetMethod("EmbedAsync",
                BindingFlags.NonPublic | BindingFlags.Instance)!;
            var task = (Task)embed.Invoke(host,
                new object[] { new IntPtr(0x1234), CancellationToken.None })!;

            // 预期以取消/异常结束 —— Wait 对已取消的 task 会抛 AggregateException
            try { task.Wait(3000); }
            catch (AggregateException) { }

            TestRunner.Assert(task.IsCompleted, "EmbedAsync 应立即结束");
            TestRunner.Assert(task.IsFaulted || task.IsCanceled,
                "容器未创建时 EmbedAsync 应取消或抛异常，而非继续操作窗口");
        });

        const string g2 = "AgentHost · 进程归属校验";

        r.Add(g2, "IsProcessAlive：进程名不匹配 / 无效 PID 一律为 false", () =>
        {
            var self = Process.GetCurrentProcess();
            TestRunner.Assert(!AgentHost.IsProcessAlive(self.Id, "__no_such_process__"),
                "进程名不匹配时应返回 false");
            TestRunner.Assert(AgentHost.IsProcessAlive(self.Id, self.ProcessName),
                "进程名匹配时应返回 true");
            TestRunner.Assert(!AgentHost.IsProcessAlive(-1, "x"), "无效 PID 应返回 false");
        });

        r.Add(g2, "KillProcessByPid：拒绝结束进程名不匹配的 PID（防 PID 复用误杀）", () =>
        {
            var self = Process.GetCurrentProcess();
            TestRunner.Assert(!AgentHost.KillProcessByPid(self.Id, "__no_such_process__"),
                "进程名不匹配时不应结束任何进程");
            TestRunner.Assert(AgentHost.IsProcessAlive(self.Id, self.ProcessName),
                "自身进程应仍存活（未被误杀）");
        });

        const string g3 = "AgentHost · 嵌入后可见性时序";

        r.Add(g3, "嵌入成功后立即触发 Changed（不等重绘等待结束）", () =>
        {
            // 全工程唯一依赖外部程序的用例：验证「嵌入」必须有真实的 GUI 窗口，
            // 这点无法用零外部依赖的方式替代（自己造窗口会撞上 FindExistingWindow
            // 按进程名选窗的歧义 —— 测试进程里往往有多个可见窗口）。
            //
            // 记事本是**单实例**应用：第二次启动 notepad.exe 时 Windows 会把请求转交给
            // 已有实例，新进程立即退出。所以：
            //   · 机器上已有记事本时不要启动、也不要 kill（那是用户自己的会话）
            //   · 断言用事件快照里的 embedded 瞬时值，不看事后 IsWindow
            //     （Windows 11 记事本启动时会重建窗口，事后句柄可能已失效）
            var alreadyRunning = FindWindow("Notepad", null) != IntPtr.Zero;
            var np = alreadyRunning ? null : StartNotepad();
            if (np is null && !alreadyRunning) TestRunner.Skip("本机无记事本可用");
            try
            {
                var hwnd = WaitNotepadWindow();
                if (hwnd == IntPtr.Zero) TestRunner.Skip("未找到记事本窗口");

                var panel = new Panel();
                var form = new Form { Width = 600, Height = 400 };
                form.Controls.Add(panel);
                form.Show();
                Application.DoEvents();
                Thread.Sleep(300);

                var host = new AgentHost(NotepadDef(), panel);
                host.AutoAttach = true;   // 跳过「再点一次确认」的防误抢路径

                var events = new List<(long ms, bool embedded, string state)>();
                var sw = Stopwatch.StartNew();
                host.Changed += () =>
                {
                    lock (events) events.Add((sw.ElapsedMilliseconds, host.Embedded, host.State.ToString()));
                };

                var task = host.EnsureStartedAsync(CancellationToken.None);
                var wait = Stopwatch.StartNew();
                while (!task.IsCompleted && wait.ElapsedMilliseconds < 25000)
                {
                    Application.DoEvents();
                    Thread.Sleep(5);
                }
                task.Wait(3000);
                Application.DoEvents();

                lock (events)
                {
                    foreach (var e in events)
                        Console.WriteLine($"         t={e.ms,5}ms embedded={e.embedded} state={e.state}");

                    // 用事件快照里的 embedded 判断嵌入是否生效，不看事后状态：
                    // Windows 11 记事本是单实例且启动时会重建窗口，事后 IsWindow 可能已失效，
                    // 那是环境行为而非被测逻辑。
                    var attached = events.FirstOrDefault(e => e.embedded && e.state == "Attached");
                    TestRunner.Assert(attached.ms > 0, "嵌入后应立即有一次 Attached 的 Changed 通知");

                    var repaintWindow = FrameRecoveryWindow();
                    TestRunner.Assert(attached.ms < repaintWindow,
                        $"该通知应早于重绘等待结束（{repaintWindow}ms），实际 {attached.ms}ms");
                }

                form.Close();
                Thread.Sleep(300);
            }
            finally
            {
                // 只清理自己启动的那个
                try { if (np is { HasExited: false }) np.Kill(true); } catch { }
            }
        });

        r.Add(g3, "EnsureOnUiThread：在非 UI 线程时拒绝执行并留痕", () =>
        {
            var host = NewHost("t6");
            var method = typeof(AgentHost).GetMethod("EnsureOnUiThread",
                BindingFlags.NonPublic | BindingFlags.Instance)!;
            var result = new List<bool>();
            var t = new Thread(() =>
            {
                result.Add((bool)method.Invoke(host, new object[] { "测试动作" })!);
            });
            t.Start();
            t.Join(5000);

            TestRunner.Assert(result.Count == 1, "后台线程应完成调用");
            TestRunner.Assert(!result[0], "非 UI 线程调用应被拒绝（返回 false）");
        });

        r.Add(g3, "重绘后仍保留黑边补偿的窗口位置", () =>
        {
            using var form = new Form { Width = 600, Height = 400 };
            using var panel = new Panel { Dock = DockStyle.Fill };
            using var child = new Panel();
            panel.Controls.Add(child);
            form.Controls.Add(panel);
            form.Show();
            Application.DoEvents();

            var host = new AgentHost(NewDef("inset"), panel);
            typeof(AgentHost).GetProperty("Window")!.SetValue(host, child.Handle);
            foreach (var (name, pixels) in new[]
                     { ("_insL", 7), ("_insT", 0), ("_insR", 7), ("_insB", 7) })
                typeof(AgentHost).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!
                    .SetValue(host, pixels);

            host.ResizeChild();
            host.ForceRepaint();
            var bounds = child.Bounds;
            TestRunner.Assert(bounds.X == -7 && bounds.Y == 0 &&
                              bounds.Width == panel.ClientSize.Width + 14 &&
                              bounds.Height == panel.ClientSize.Height + 7,
                $"重绘应保留 7px 左右及底边补偿，实际位置={bounds}");
        });

        r.Add(g3, "重复校准时保留四周黑边补偿", () =>
        {
            using var form = new Form { Width = 600, Height = 400 };
            using var panel = new Panel { Dock = DockStyle.Fill };
            using var child = new Panel();
            panel.Controls.Add(child);
            form.Controls.Add(panel);
            form.Show();
            child.Size = panel.ClientSize;
            child.Paint += (_, e) =>
            {
                e.Graphics.Clear(Color.Black);
                e.Graphics.FillRectangle(Brushes.White, 7, 7,
                    Math.Max(1, child.Width - 14), Math.Max(1, child.Height - 14));
            };
            child.Invalidate();
            Application.DoEvents();

            var host = new AgentHost(NewDef("four-sides"), panel);
            typeof(AgentHost).GetProperty("Window")!.SetValue(host, child.Handle);
            int Inset(string name) => (int)typeof(AgentHost)
                .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(host)!;
            void AssertInsets(string stage) => TestRunner.Assert(
                Inset("_insT") == 7 && Inset("_insB") == 7 &&
                Inset("_insL") == 7 && Inset("_insR") == 7,
                $"{stage}应保留四边各 7px，实际 T={Inset("_insT")} B={Inset("_insB")} L={Inset("_insL")} R={Inset("_insR")}");

            host.CalibrateFrameInset();
            Application.DoEvents();
            AssertInsets("首次校准");
            host.CalibrateFrameInset();
            Application.DoEvents();
            AssertInsets("二次校准");
            TestRunner.Assert(child.Bounds == new Rectangle(-7, -7,
                    panel.ClientSize.Width + 14, panel.ClientSize.Height + 14),
                $"二次校准后窗口应覆盖容器四边，实际位置={child.Bounds}");
        });

        const string g4 = "关闭竞态";

        r.Add(g4, "窗体关闭时定时器回调不抛未处理异常", () =>
        {
            // 回归点：Timer.Stop() 只阻止后续触发，已经入队的 WM_TIMER 消息仍会被处理；
            // 若回调里访问已 Dispose 的 Handle（Control.Handle getter 会调 CreateHandle），
            // 就会抛 ObjectDisposedException —— 表现为「关闭应用时莫名弹异常框」。
            var before = UnhandledErrors.Snapshot().Count;

            for (var i = 0; i < 3; i++)
            {
                var form = new MainForm(startHidden: true);
                form.Show();
                Application.DoEvents();
                Thread.Sleep(300);        // 让 250ms 的焦点定时器真的跑起来
                form.Close();              // 触发「消息已入队 vs 控件被释放」的竞态窗口
                form.Dispose();
                Application.DoEvents();   // 处理残留的 WM_TIMER
                Thread.Sleep(100);
            }

            var added = UnhandledErrors.Snapshot().Count - before;
            TestRunner.Assert(added == 0, $"关闭过程中新增 {added} 条未处理异常");
        });
    }

    private static AgentDef NewDef(string key) => new()
    {
        Key = key,
        Title = key,
        Launch = @"C:\nonexistent\Never.exe",
        ProcessName = "NeverExe",
        Accent = "#888888"
    };

    /// <summary>指向真实记事本的定义（用于「启动链在途」类场景，避免 LaunchProcess 立即抛异常）。</summary>
    private static AgentDef NotepadDef() => new()
    {
        Key = "np",
        Title = "NotePad",
        Launch = @"C:\Windows\System32\notepad.exe",
        ProcessName = "notepad",
        Accent = "#888888"
    };

    private static AgentHost NewHost(string key) => new(NewDef(key), new Panel());

    private static Process? StartNotepad()
    {
        try { return Process.Start(new ProcessStartInfo("notepad.exe") { UseShellExecute = true }); }
        catch { return null; }
    }

    private static IntPtr WaitNotepadWindow()
    {
        for (var i = 0; i < 40; i++)
        {
            var h = FindWindow("Notepad", null);
            if (h != IntPtr.Zero) return h;
            Thread.Sleep(200);
        }
        return IntPtr.Zero;
    }

    /// <summary>重绘等待总时长（RepaintFirstDelayMs + RepaintSecondDelayMs），走反射取嵌套常量。</summary>
    private static int FrameRecoveryWindow()
    {
        var t = typeof(AgentHost).GetNestedType("FrameRecovery",
            BindingFlags.NonPublic | BindingFlags.NonPublic)!;
        return (int)t.GetField("RepaintFirstDelayMs", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!
             + (int)t.GetField("RepaintSecondDelayMs", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }
}
