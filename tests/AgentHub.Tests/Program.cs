using System.Windows.Forms;

namespace AgentHub.Tests;

/// <summary>
/// 测试入口。运行：dotnet run --project tests/AgentHub.Tests
/// 可选参数：用例名/分组名过滤（子串匹配，不区分大小写）
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // 清理陈旧的测试临时目录：测试进程被强杀时 finally 里的清理不会执行，
        // 残留会一直堆积。超过 1 小时的判定为陈旧。
        try
        {
            var root = Path.Combine(Path.GetTempPath(), "AgentHub.Tests");
            if (Directory.Exists(root))
            {
                var cutoff = DateTime.Now.AddHours(-1);
                foreach (var dir in Directory.GetDirectories(root))
                {
                    try
                    {
                        if (Directory.GetLastWriteTime(dir) < cutoff)
                            Directory.Delete(dir, true);
                    }
                    catch { }
                }
            }
        }
        catch { }

        // 配置隔离：把配置目录指向临时目录，绝不碰用户的 %APPDATA%\AgentHub。
        // 必须在任何 AgentHub 类型被访问之前设置 —— AppPaths 已加显式静态构造函数
        // 保证延迟初始化，这里再放第一行作为双保险。
        var testDir = Path.Combine(
            Path.GetTempPath(), "AgentHub.Tests",
            DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(testDir);
        Environment.SetEnvironmentVariable("AGENTHUB_CONFIG_DIR", testDir);

        // 预置空配置：否则会生成内置默认配置（含 4 个真实 Agent），
        // MainForm 初始化时会自动接管它们 → 每个用例都白等 WaitForWindowAsync 的 90 秒超时。
        File.WriteAllText(Path.Combine(testDir, "agents.json"), "[]");

        try
        {
            // 手动初始化 WinForms（本工程禁用了 ApplicationConfiguration 自动生成，
            // 以免与主项目生成的同名类冲突 CS0436）
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 接管 UI 线程异常：否则 WinForms 会弹模态「未处理的异常」对话框把测试卡死。
            // 这里记录下来，在汇总时算作失败（而不是静默吞掉）。
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => UnhandledErrors.Record(e.Exception);

            var runner = new TestRunner();
            AgentHostTests.Register(runner);
            HotKeyTests.Register(runner);
            ScanTests.Register(runner);
            IconTests.Register(runner);
            return runner.Run(args);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGENTHUB_CONFIG_DIR", null);
            try { Directory.Delete(testDir, true); } catch { }
        }
    }
}
