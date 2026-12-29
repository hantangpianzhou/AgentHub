using System.Diagnostics;

namespace AgentHub.Tests;

/// <summary>用例因环境不具备而跳过（如缺少可嵌入的目标窗口），不是失败。</summary>
internal sealed class SkipTestException : Exception
{
    public SkipTestException(string reason) : base(reason) { }
}

/// <summary>断言失败。</summary>
internal sealed class AssertionException : Exception
{
    public AssertionException(string message) : base(message) { }
}

/// <summary>
/// 进程级未处理异常收集。UI 线程异常若不接管，WinForms 会弹出模态「未处理的异常」对话框，
/// 直接把测试进程卡死 —— 必须接管并记录，让失败可见而不是阻塞。
/// </summary>
internal static class UnhandledErrors
{
    private static readonly List<string> _items = new();

    public static void Record(Exception ex)
    {
        lock (_items) _items.Add(ex.GetType().Name + ": " + ex.Message);
    }

    public static IReadOnlyList<string> Snapshot()
    {
        lock (_items) return _items.ToArray();
    }
}

/// <summary>
/// 轻量测试运行器：零外部依赖（不引入 xunit / NuGet），保证离线可构建、可在 CI 直接跑。
/// 用法：AgentHub.Tests.exe [用例名过滤]
/// </summary>
internal sealed class TestRunner
{
    private readonly List<Case> _cases = new();
    private readonly List<string> _failures = new();
    private int _passed;
    private int _skipped;

    private sealed record Case(string Group, string Name, Action Body);

    public void Add(string group, string name, Action body) => _cases.Add(new Case(group, name, body));

    public static void Assert(bool ok, string message)
    {
        if (!ok) throw new AssertionException(message);
    }

    public static void AssertTrue(bool ok, string message) => Assert(ok, message);

    /// <summary>断言两值相等，失败时给出双方实际值。</summary>
    public static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new AssertionException($"{message}（期望 {expected}，实际 {actual}）");
    }

    public static void Skip(string reason) => throw new SkipTestException(reason);

    public int Run(string[] args)
    {
        var filter = args.FirstOrDefault(a => !a.StartsWith('-'));
        var sw = Stopwatch.StartNew();
        string? group = null;

        foreach (var c in _cases)
        {
            if (filter != null &&
                !c.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !c.Group.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;

            if (group != c.Group)
            {
                group = c.Group;
                Console.WriteLine();
                Console.WriteLine($"=== {c.Group} ===");
            }

            try
            {
                var caseSw = Stopwatch.StartNew();
                c.Body();
                caseSw.Stop();
                _passed++;
                Console.WriteLine($"  PASS  {c.Name}  ({caseSw.ElapsedMilliseconds} ms)");
            }
            catch (SkipTestException ex)
            {
                _skipped++;
                Console.WriteLine($"  SKIP  {c.Name}  | {ex.Message}");
            }
            catch (AssertionException ex)
            {
                _failures.Add($"{c.Group} / {c.Name}: {ex.Message}");
                Console.WriteLine($"  FAIL  {c.Name}  | {ex.Message}");
            }
            catch (Exception ex)
            {
                _failures.Add($"{c.Group} / {c.Name}: {ex.GetType().Name}: {ex.Message}");
                Console.WriteLine($"  FAIL  {c.Name}  | {ex.GetType().Name}: {ex.Message}");
                Console.WriteLine($"        {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
            }
        }

        sw.Stop();
        // 未处理的 UI 异常（如关闭竞态）也算失败
        var unhandled = UnhandledErrors.Snapshot();
        foreach (var u in unhandled)
        {
            _failures.Add("未处理的 UI 异常: " + u);
        }

        Console.WriteLine();
        Console.WriteLine(new string('-', 60));
        Console.WriteLine($"通过 {_passed}  失败 {_failures.Count}  跳过 {_skipped}  " +
                          $"耗时 {sw.ElapsedMilliseconds} ms");
        // 纯 ASCII 汇总行：便于脚本 grep（中文经管道可能因编码不匹配而 grep 不到）
        Console.WriteLine($"SUMMARY passed={_passed} failed={_failures.Count} " +
                          $"skipped={_skipped} ms={sw.ElapsedMilliseconds} " +
                          $"unhandled={unhandled.Count}");
        if (_failures.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("失败明细：");
            foreach (var f in _failures) Console.WriteLine("  - " + f);
        }
        return _failures.Count == 0 ? 0 : 1;
    }
}
