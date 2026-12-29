using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;

namespace AgentHub.Tests;

/// <summary>
/// 扫描器测试：结果稳定性、同名进程去重、进程路径真实性、AddAgentPanel 完整 UI 链路。
/// </summary>
internal static class ScanTests
{
    public static void Register(TestRunner r)
    {
        const string g = "扫描器 · 结果与稳定性";

        r.Add(g, "Scan 能命中本机已安装的常见 Agent", () =>
        {
            var sw = Stopwatch.StartNew();
            var scan = CommonAgents.Scan();
            sw.Stop();

            Console.WriteLine($"         耗时 {sw.ElapsedMilliseconds} ms，命中 {scan.Count} 项");
            foreach (var s in scan)
                Console.WriteLine($"           {s.Def.Title,-14} source={s.Source,-8} {s.Def.Launch}");

            TestRunner.Assert(scan.Count > 0, "应至少命中一项");
            TestRunner.Assert(scan.All(s => !string.IsNullOrEmpty(s.Def.Launch)),
                "命中项都应有启动路径");
        });

        r.Add(g, "多次扫描结果完全一致（并行化不得引入不确定性）", () =>
        {
            var runs = new List<string>();
            for (var i = 0; i < 3; i++)
            {
                var scan = CommonAgents.Scan();
                runs.Add(string.Join("|", scan
                    .OrderBy(x => x.Def.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(x => x.Def.Key + "@" + x.Source)));
            }
            TestRunner.Assert(runs.Distinct().Count() == 1,
                "3 次扫描结果应一致，实际：" + string.Join(" / ", runs));
        });

        const string g2 = "扫描器 · 进程采集";

        r.Add(g2, "同名进程只保留一条（去重未失效）", () =>
        {
            var list = CollectRunningProcesses();
            var names = new List<string>();
            foreach (var e in list)
                names.Add((string)e.GetType().GetProperty("Name")!.GetValue(e)!);

            var dup = names.GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
                          .Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            TestRunner.Assert(dup.Count == 0,
                "同名进程应只保留一条，重复：" + string.Join(",", dup));
        });

        r.Add(g2, "无路径的同名实例不会顶掉有路径的实例（Electron 多实例漏扫防护）", () =>
        {
            var list = CollectRunningProcesses();
            var names = new List<string>();
            var paths = new List<string?>();
            int noPath = 0;
            foreach (var e in list)
            {
                var t = e.GetType();
                names.Add((string)t.GetProperty("Name")!.GetValue(e)!);
                var p = (string?)t.GetProperty("Path")!.GetValue(e);
                paths.Add(p);
                if (string.IsNullOrEmpty(p)) noPath++;
            }
            Console.WriteLine($"         {list.Count} 条，其中 {noPath} 条无路径");

            // 抽查路径真实性：并行读取不能串味
            int checkedPaths = 0, bad = 0;
            for (var i = 0; i < names.Count && checkedPaths < 40; i++)
            {
                if (string.IsNullOrEmpty(paths[i])) continue;
                checkedPaths++;
                if (!File.Exists(paths[i]))
                {
                    bad++;
                    Console.WriteLine($"           路径不存在: {names[i]} -> {paths[i]}");
                }
            }
            TestRunner.Assert(bad == 0, $"抽查 {checkedPaths} 条中有 {bad} 条路径不存在");
        });

        const string g3 = "扫描器 · AddAgentPanel 完整链路";

        r.Add(g3, "扫描结果填充到 UI 列表并更新标题", () =>
        {
            var swAll = Stopwatch.StartNew();
            using var form = new MainForm(startHidden: true);
            Console.WriteLine($"         MainForm 构造 {swAll.ElapsedMilliseconds} ms");
            swAll.Restart();
            form.Show();
            Application.DoEvents();
            Thread.Sleep(600);
            Console.WriteLine($"         Show + 泵消息 {swAll.ElapsedMilliseconds} ms");

            var panel = (AddAgentPanel)typeof(MainForm)
                .GetField("_addPanel", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(form)!;
            var scanList = (FlowLayoutPanel)typeof(AddAgentPanel)
                .GetField("_scanList", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(panel)!;
            var scanTitle = (Label)typeof(AddAgentPanel)
                .GetField("_scanTitle", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(panel)!;

            swAll.Restart();
            panel.RefreshScan(force: true);
            Console.WriteLine($"         RefreshScan(force) 返回 {swAll.ElapsedMilliseconds} ms");
            var wait = Stopwatch.StartNew();
            long nextReport = 3000;
            while (scanList.Controls.Count == 0 && wait.ElapsedMilliseconds < 30000)
            {
                Application.DoEvents();
                if (wait.ElapsedMilliseconds >= nextReport)
                {
                    Console.WriteLine($"         等待回填 {wait.ElapsedMilliseconds} ms，列表 {scanList.Controls.Count} 项，" +
                                      $"标题「{scanTitle.Text}」");
                    nextReport += 3000;
                }
                Thread.Sleep(20);
            }
            Application.DoEvents();
            swAll.Stop();

            Console.WriteLine($"         完整链路 {swAll.ElapsedMilliseconds} ms，列表 {scanList.Controls.Count} 项");
            Console.WriteLine($"         标题: {scanTitle.Text}");

            TestRunner.Assert(scanList.Controls.Count > 0, "扫描结果应填充到列表");
            TestRunner.Assert(!scanTitle.Text.Contains("扫描中"),
                $"标题应已更新，实际「{scanTitle.Text}」");
            TestRunner.Assert(swAll.ElapsedMilliseconds < 10000,
                $"完整链路耗时 {swAll.ElapsedMilliseconds} ms，超出预期");
        });

        r.Add(g3, "二次调用走缓存（不再重新扫描）", () =>
        {
            using var form = new MainForm(startHidden: true);
            form.Show();
            Application.DoEvents();
            Thread.Sleep(600);

            var panel = (AddAgentPanel)typeof(MainForm)
                .GetField("_addPanel", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(form)!;

            // 首次扫描由 AddAgentPanel 构造时自动触发，这里等它完成即可
            // （不要再来一次 force —— 会与自动扫描并发抢线程池，实测耗时从 3 秒波动到 30 秒）
            var wait = Stopwatch.StartNew();
            var scanList = (FlowLayoutPanel)typeof(AddAgentPanel)
                .GetField("_scanList", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(panel)!;
            var scanTitle = (Label)typeof(AddAgentPanel)
                .GetField("_scanTitle", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(panel)!;
            long nextReport = 3000;
            while (scanList.Controls.Count == 0 && wait.ElapsedMilliseconds < 25000)
            {
                Application.DoEvents();
                if (wait.ElapsedMilliseconds >= nextReport)
                {
                    Console.WriteLine($"         等待回填 {wait.ElapsedMilliseconds} ms，列表 {scanList.Controls.Count} 项，" +
                                      $"标题「{scanTitle.Text}」，panel disposed={panel.IsDisposed}");
                    nextReport += 3000;
                }
                Thread.Sleep(20);
            }

            var sw = Stopwatch.StartNew();
            panel.RefreshScan(force: false);
            sw.Stop();
            Console.WriteLine($"         二次调用耗时 {sw.ElapsedMilliseconds} ms");
            TestRunner.Assert(sw.ElapsedMilliseconds < 500,
                $"二次调用应走缓存，实际 {sw.ElapsedMilliseconds} ms");
        });
    }

    private static System.Collections.IList CollectRunningProcesses() =>
        (System.Collections.IList)typeof(CommonAgents)
            .GetMethod("CollectRunningProcesses", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, null)!;
}
