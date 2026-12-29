using System.Windows.Forms;

namespace AgentHub;

internal static class Program
{
    private const string SingleInstanceMutex = @"Local\AgentHub.SingleInstance";

    [STAThread]
    private static void Main()
    {
        // 单实例：自启/托盘常驻下重复双击 exe 只唤起已有窗口，不再起第二个宿主抢窗口
        using var mutex = new Mutex(true, SingleInstanceMutex, out var createdNew);
        if (!createdNew)
        {
            for (var i = 0; i < 10; i++)
            {
                if (Native.RequestShowExistingWindow()) break;
                Thread.Sleep(100);
            }
            return;
        }

        ApplicationConfiguration.Initialize();
        UiTheme.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => CrashLog.Write("UI", e.Exception);
        // 进程级兜底：SEH 崩溃转储 + 托管线程未处理异常 + UI 挂死看门狗（CrashGuard 内部全量吞异常）
        CrashGuard.Install();

        var startHidden = Environment.GetCommandLineArgs().Skip(1)
            .Any(a => a.Equals("--autostart", StringComparison.OrdinalIgnoreCase));
        Application.Run(new MainForm(startHidden));
    }
}
