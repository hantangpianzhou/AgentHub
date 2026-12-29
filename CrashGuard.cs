using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AgentHub;

// 进程级崩溃兜底（借鉴 Lume runtime_log 的多入口统一兜底 + 有界转储策略）：
// UI 线程托管异常由 Program.cs 的 ThreadException 记录，但 native 崩溃、线程池未处理
// 异常与 UI 挂死不会走到那里。这里补三道网：
//   1. AppDomain.UnhandledException —— 覆盖所有托管线程；写日志并标注"进程即将终止"
//   2. MiniDumpWriteDump —— 崩溃现场取证（每进程最多一份，保留最新 3 份，失败自动清理）
//   3. 看门狗线程 —— SendMessageTimeout 探测主窗体消息循环，挂死超 15 秒记日志（每进程最多 2 次）
// 所有诊断路径自身绝不抛异常、绝不无限增长（Lume 原则：诊断设施不能成为新的故障源）。
internal static class CrashGuard
{
    private static int _dumpWritten;
    private static int _hangLogged;

    // 保持存活，防止 GC 回收回调委托导致崩溃处理器指向 freed thunk
    private static UnhandledExceptionFilter? _filterRoot;

    // 主窗体句柄：创建时 Track，销毁时 Clear；看门狗据此自动启停探测
    private static volatile IntPtr _mainFormHandle;

    public static void Install()
    {
        try
        {
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            _filterRoot = CrashFilter;
            SetUnhandledExceptionFilter(_filterRoot);
            Thread hangThread = new(HangWatchdog) { IsBackground = true, Name = "AgentHub.HangWatchdog" };
            hangThread.Start();
        }
        catch { }
    }

    public static void Track(IntPtr hwnd) => _mainFormHandle = hwnd;
    public static void Clear() => _mainFormHandle = IntPtr.Zero;

    private static void OnDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        try
        {
            CrashLog.Write(e.IsTerminating ? "FATAL" : "THREAD", e.ExceptionObject as Exception);
            if (e.IsTerminating) WriteMiniDump("crash");
        }
        catch { }
    }

    // SEH 级兜底：native 崩溃、访存违规等托管异常网接不住的场景。
    // 记录异常代码与故障模块（Lume：记录异常码 + 故障地址所属模块及偏移）后
    // 交还系统默认处理（返回 ExceptionExecuteHandler）。
    // 注意：filter 运行在崩溃现场，只做"读寄存器 + 查模块表 + 写日志"这类
    // 不会二次崩溃的最小动作，不碰可能已损坏的堆。
    private static IntPtr CrashFilter(IntPtr exception)
    {
        try
        {
            var address = ExceptionRecordAddress;
            var code = address == IntPtr.Zero ? 0u : ReadExceptionCode(address);
            var fault = FindModuleByAddress(ReadFaultAddress(address));
            CrashLog.Write("FATAL", "未处理的严重异常 (SEH)，异常代码: 0x" + code.ToString("X8") +
                (fault is null ? "" : "，故障模块: " + fault.Value.Name + "+0x" + fault.Value.Offset.ToString("X")));
            WriteMiniDump("crash");
        }
        catch { }
        return 1; // ExceptionExecuteHandler
    }

    // EXCEPTION_POINTERS 结构：ExceptionRecord* → { ExceptionCode, ExceptionFlags, ExceptionAddress, ... }
    private static IntPtr ExceptionRecordAddress => Marshal.GetExceptionPointers() == IntPtr.Zero
        ? IntPtr.Zero
        : Marshal.ReadIntPtr(Marshal.GetExceptionPointers(), 0);

    private static uint ReadExceptionCode(IntPtr record) =>
        record == IntPtr.Zero ? 0 : (uint)Marshal.ReadInt32(record, 0);

    private static ulong ReadFaultAddress(IntPtr record) =>
        record == IntPtr.Zero ? 0 : (ulong)Marshal.ReadIntPtr(record, 8).ToInt64();

    private readonly record struct ModuleHit(string Name, ulong Offset);

    private static ModuleHit? FindModuleByAddress(ulong address)
    {
        if (address == 0) return null;
        try
        {
            using var proc = Process.GetCurrentProcess();
            foreach (ProcessModule m in proc.Modules)
            {
                try
                {
                    var start = (ulong)m.BaseAddress.ToInt64();
                    if (address >= start && address < start + (ulong)m.ModuleMemorySize)
                        return new ModuleHit(m.ModuleName, address - start);
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    private static void WriteMiniDump(string tag)
    {
        try
        {
            if (Interlocked.Exchange(ref _dumpWritten, 1) != 0) return; // 每进程最多一份，防崩溃风暴

            AppPaths.EnsureDir();
            var path = Path.Combine(AppPaths.ConfigDir, $"AgentHub-{tag}-{DateTime.Now:yyyyMMdd-HHmmss}.dmp");
            using var proc = Process.GetCurrentProcess();
            if (MiniDumpWriteDump(proc.Handle, (uint)proc.Id,
                    CreateFileForDump(path),
                    MiniDumpWithThreadInfo | MiniDumpWithUnloadedModules,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0)
            {
                try { File.Delete(path); } catch { } // 失败不留半截 dump
                return;
            }
            PruneDumps(tag);
            CrashLog.Write("DIAG", "已写入崩溃转储: " + path);
        }
        catch { }
    }

    private static IntPtr CreateFileForDump(string path)
    {
        // GENERIC_WRITE + CREATE_ALWAYS，句柄交给 MiniDumpWriteDump 后由它关闭
        var h = CreateFileW(path, 0x4000_0000, 0, IntPtr.Zero, 2, 0x80, IntPtr.Zero);
        return h == new IntPtr(-1) ? IntPtr.Zero : h;
    }

    // 只清理本标签的旧转储，保留最新 3 份（Lume：保留最新 3 个）
    private static void PruneDumps(string tag)
    {
        try
        {
            var old = Directory.GetFiles(AppPaths.ConfigDir, $"AgentHub-{tag}-*.dmp")
                .OrderByDescending(File.GetLastWriteTime)
                .Skip(3);
            foreach (var f in old)
            {
                try { File.Delete(f); } catch { }
            }
        }
        catch { }
    }

    // UI 线程挂死看门狗：独立线程每 5 秒用 SendMessageTimeout(SMTO_ABORTIFHUNG) 探测
    // 主窗体消息循环（不会把消息排队进死循环）。连续 15 秒无响应记 hang 日志并写一份
    // "hang" 转储（每进程最多 2 份），恢复后记一条。句柄失效自动停止探测。
    private static void HangWatchdog()
    {
        try
        {
            long hungSince = 0;
            while (true)
            {
                Thread.Sleep(5000);
                var hwnd = _mainFormHandle;
                if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd)) { hungSince = 0; continue; }

                if (SendMessageTimeout(hwnd, 0, IntPtr.Zero, IntPtr.Zero,
                        SMTO_ABORTIFHUNG, 2000, out _))
                {
                    if (hungSince != 0)
                    {
                        CrashLog.Write("HANG", "UI 消息循环已恢复（曾挂死 " +
                            (Environment.TickCount64 - hungSince) / 1000 + " 秒）");
                        hungSince = 0;
                    }
                    continue;
                }

                if (hungSince == 0)
                {
                    hungSince = Environment.TickCount64;
                    CrashLog.Write("HANG", "UI 消息循环无响应已超 5 秒，持续挂死将记录转储");
                }
                else if (Environment.TickCount64 - hungSince >= 15_000 &&
                         Interlocked.Increment(ref _hangLogged) <= 2)
                {
                    CrashLog.Write("HANG", "UI 消息循环挂死超 15 秒，尝试写入转储");
                    WriteMiniDump("hang");
                }
            }
        }
        catch { }
    }

    // ---- Win32 ----
    private const uint SMTO_ABORTIFHUNG = 0x0002;

    [DllImport("user32.dll")]
    private static extern bool SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam,
        IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("kernel32.dll")]
    private static extern IntPtr SetUnhandledExceptionFilter(UnhandledExceptionFilter filter);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess,
        uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition,
        uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    private delegate IntPtr UnhandledExceptionFilter(IntPtr exception);

    private const uint MiniDumpWithThreadInfo = 0x00001000;
    private const uint MiniDumpWithUnloadedModules = 0x00000070;

    [DllImport("dbghelp.dll", SetLastError = true)]
    private static extern int MiniDumpWriteDump(IntPtr hProcess, uint processId,
        IntPtr hFile, uint dumpType, IntPtr exceptionParam,
        IntPtr userStream, IntPtr callback);
}