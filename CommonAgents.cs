using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace AgentHub;

// 内置常见桌面 Agent 特征：精确路径 > 安装目录浅扫 > 运行中进程 > 开始菜单快捷方式
// Aliases 为归一化匹配词（忽略大小写/空格/连字符/点），用于目录名、exe 名、进程名与快捷方式目标
internal sealed record CommonAgentSpec(
    string Key, string Title, string ProcessName, string Accent,
    string[] Paths, string[] Aliases);

internal sealed record ScannedAgent(AgentDef Def, string Source);

internal static class CommonAgents
{
    internal const string ElectronArgs = "--disable-features=CalculateNativeWinOcclusion";

    /// <summary>
    /// 判断 exe 是否为 Electron/Chromium 应用。
    /// Chromium 系窗口被 SetParent 嵌成子窗口后会触发自己的遮挡检测而停止渲染（黑屏），
    /// 需要追加 --disable-features=CalculateNativeWinOcclusion；但非 Chromium 应用不认这个参数，
    /// 无条件注入可能让应用启动异常，因此按特征判定后再决定是否追加。
    /// 特征：exe 同级存在 resources\app.asar（Electron 打包产物），或文件版本信息标注 Electron。
    /// </summary>
    internal static bool IsElectronApp(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        try
        {
            var dir = Path.GetDirectoryName(exePath);
            if (!string.IsNullOrEmpty(dir))
            {
                var resources = Path.Combine(dir, "resources");
                if (Directory.Exists(resources) &&
                    (File.Exists(Path.Combine(resources, "app.asar")) ||
                     File.Exists(Path.Combine(resources, "electron.asar"))))
                    return true;
            }

            var info = FileVersionInfo.GetVersionInfo(exePath);
            foreach (var candidate in new[] { info.FileDescription, info.ProductName, info.OriginalFilename })
            {
                var text = candidate?.Trim();
                if (!string.IsNullOrWhiteSpace(text) &&
                    text.Contains("Electron", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>按目标类型决定是否附加 Chromium 参数：.lnk 不带参（ShellExecute 不支持），非 Electron 不注入。</summary>
    internal static string ResolveArgs(string launchPath, string exePath)
    {
        try
        {
            var ext = Path.GetExtension(launchPath);
            if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) return "";
            return IsElectronApp(exePath) ? ElectronArgs : "";
        }
        catch { return ""; }
    }

    private static readonly CommonAgentSpec[] Catalog =
    [
        // —— 原有 11 项 ——
        new("workbuddy", "WorkBuddy", "WorkBuddy-app", "#F5A524",
            [@"%LOCALAPPDATA%\Programs\WorkBuddy\WorkBuddy.exe"],
            ["workbuddy", "workbuddyapp"]),
        new("qwenwork", "QwenWork", "QwenWorkCN", "#615CED",
            [@"%LOCALAPPDATA%\Programs\QwenWorkCN\Launcher.exe"],
            ["qwenwork", "qwenworkcn"]),
        new("teleagent", "TeleAgent", "TeleAgent", "#1677FF",
            [@"%ProgramFiles%\TeleAgent\TeleAgent.exe", @"%ProgramFiles(x86)%\TeleAgent\TeleAgent.exe"],
            ["teleagent"]),
        new("trae", "Trae CN", "Trae CN", "#00B8D9",
            [@"%LOCALAPPDATA%\Programs\Trae CN\Trae CN.exe", @"%ProgramFiles%\Trae CN\Trae CN.exe"],
            ["traecn", "trae"]),
        new("codebuddy", "CodeBuddy", "CodeBuddy", "#00C48C",
            [@"%LOCALAPPDATA%\Programs\CodeBuddy\CodeBuddy.exe", @"%ProgramFiles%\CodeBuddy\CodeBuddy.exe"],
            ["codebuddy"]),
        new("cursor", "Cursor", "Cursor", "#1E1E1E",
            [@"%LOCALAPPDATA%\Programs\cursor\Cursor.exe", @"%ProgramFiles%\Cursor\Cursor.exe"],
            ["cursor"]),
        new("cherry", "Cherry Studio", "Cherry Studio", "#7C5CFF",
            [@"%LOCALAPPDATA%\Programs\Cherry Studio\Cherry Studio.exe", @"%ProgramFiles%\Cherry Studio\Cherry Studio.exe"],
            ["cherrystudio", "cherry"]),
        new("claude", "Claude", "Claude", "#D97757",
            [@"%LOCALAPPDATA%\AnthropicClaude\Claude.exe"],
            ["claude", "anthropicclaude"]),
        new("yuanbao", "元宝", "Yuanbao", "#1677FF",
            [@"%LOCALAPPDATA%\Programs\Yuanbao\Yuanbao.exe"],
            ["yuanbao", "腾讯元宝"]),
        new("doubao", "豆包", "Doubao", "#4E6EF2",
            [@"%LOCALAPPDATA%\Programs\Doubao\Doubao.exe"],
            ["doubao", "豆包"]),
        new("windsurf", "Windsurf", "Windsurf", "#16A34A",
            [@"%LOCALAPPDATA%\Programs\Windsurf\Windsurf.exe"],
            ["windsurf"]),

        // —— 第二批：国内桌面 Agent ——
        new("qclaw", "QClaw", "", "#07C160",
            [@"%LOCALAPPDATA%\Programs\QClaw\QClaw.exe",
             @"%ProgramFiles%\QClaw\QClaw.exe",
             @"%ProgramFiles(x86)%\QClaw\QClaw.exe"],
            ["qclaw", "小龙虾ai"]),
        new("marvis", "Marvis", "", "#3B82F6",
            [@"%LOCALAPPDATA%\Programs\Marvis\Marvis.exe",
             @"%ProgramFiles%\Marvis\Marvis.exe",
             @"%ProgramFiles(x86)%\Marvis\Marvis.exe"],
            ["marvis"]),
        new("qoderwork", "QoderWork CN", "", "#615CED",
            [@"%LOCALAPPDATA%\Programs\QoderWork CN\QoderWork CN.exe",
             @"%ProgramFiles%\QoderWork CN\QoderWork CN.exe",
             @"%LOCALAPPDATA%\Programs\QoderWork\QoderWork.exe",
             @"%ProgramFiles%\QoderWork\QoderWork.exe"],
            ["qoderworkcn", "qoderwork"]),
        new("qoder", "Qoder", "", "#1F8BFF",
            [@"%LOCALAPPDATA%\Programs\Qoder CN\Qoder CN.exe",
             @"%ProgramFiles%\Qoder CN\Qoder CN.exe",
             @"%LOCALAPPDATA%\Programs\Qoder\Qoder.exe",
             @"%ProgramFiles%\Qoder\Qoder.exe"],
            ["qodercn", "qoder"]),
        new("qoderwake", "QoderWake", "", "#0EA5E9",
            [@"%LOCALAPPDATA%\Programs\QoderWake\QoderWake.exe",
             @"%ProgramFiles%\QoderWake\QoderWake.exe"],
            ["qoderwake"]),
        new("kimi", "Kimi", "", "#111827",
            [@"%LOCALAPPDATA%\Programs\Kimi\Kimi.exe",
             @"%LOCALAPPDATA%\Programs\kimi-desktop\Kimi.exe"],
            ["kimi", "kimidesktop", "kimiwork"]),
        new("kimicode", "Kimi Code", "", "#111827",
            [@"%LOCALAPPDATA%\Programs\Kimi Code\Kimi Code.exe",
             @"%LOCALAPPDATA%\Programs\KimiCode\KimiCode.exe",
             @"%LOCALAPPDATA%\Programs\kimi-code\Kimi Code.exe"],
            ["kimicode", "kimicodeapp"]),
        new("doubaowork", "豆包工作", "", "#4E6EF2",
            [@"%LOCALAPPDATA%\Programs\Doubao Work\Doubao Work.exe",
             @"%LOCALAPPDATA%\Programs\DoubaoWork\DoubaoWork.exe",
             @"%LOCALAPPDATA%\Programs\豆包工作\豆包工作.exe"],
            ["doubaowork", "豆包工作"]),
        new("traework", "TRAE Work", "", "#00B8D9",
            [@"%LOCALAPPDATA%\Programs\TRAE Work\TRAE Work.exe",
             @"%ProgramFiles%\TRAE Work\TRAE Work.exe",
             @"%LOCALAPPDATA%\Programs\Trae Work\Trae Work.exe"],
            ["traework"]),
        new("lobsterai", "LobsterAI", "", "#F97316",
            [@"%LOCALAPPDATA%\Programs\LobsterAI\LobsterAI.exe",
             @"%ProgramFiles%\LobsterAI\LobsterAI.exe"],
            ["lobsterai", "有道龙虾"]),
        new("autoclaw", "AutoClaw", "", "#7C3AED",
            [@"%LOCALAPPDATA%\Programs\AutoClaw\AutoClaw.exe",
             @"%ProgramFiles%\AutoClaw\AutoClaw.exe",
             @"%APPDATA%\AutoClaw\AutoClaw.exe"],
            ["autoclaw"]),
        new("zcode", "ZCode", "", "#8B5CF6",
            [@"%LOCALAPPDATA%\Programs\ZCode\ZCode.exe",
             @"%ProgramFiles%\ZCode\ZCode.exe"],
            ["zcode"]),
        new("jueyue", "阶跃 AI", "", "#2563EB",
            [@"%LOCALAPPDATA%\Programs\StepClaw\StepClaw.exe",
             @"%LOCALAPPDATA%\Programs\阶跃AI\阶跃AI.exe",
             @"%ProgramFiles%\StepClaw\StepClaw.exe"],
            ["stepclaw", "jueyueai", "jueyue", "jieyueai", "阶跃ai"]),
        new("minimax", "MiniMax Code", "", "#E11D48",
            [@"%LOCALAPPDATA%\Programs\MiniMax Code\MiniMax Code.exe",
             @"%LOCALAPPDATA%\Programs\MiniMax\MiniMax.exe",
             @"%ProgramFiles%\MiniMax Code\MiniMax Code.exe"],
            ["minimaxcode", "minimax", "mavis"]),
        new("dumate", "DuMate 搭子", "", "#2563EB",
            [@"%LOCALAPPDATA%\Programs\DuMate\DuMate.exe",
             @"%ProgramFiles%\DuMate\DuMate.exe",
             @"%ProgramFiles(x86)%\DuMate\DuMate.exe"],
            ["dumate", "dumate搭子"]),
        new("nanowork", "纳米 Work", "", "#16A34A",
            [@"%LOCALAPPDATA%\Programs\NamiWork\NamiWork.exe",
             @"%LOCALAPPDATA%\Programs\纳米Work\纳米Work.exe",
             @"%ProgramFiles%\NamiWork\NamiWork.exe"],
            ["namiwork", "nanowork", "纳米work", "纳米ai"]),
        new("loomy", "Loomy", "", "#0EA5E9",
            [@"%LOCALAPPDATA%\Programs\Loomy\Loomy.exe",
             @"%ProgramFiles%\Loomy\Loomy.exe",
             @"%ProgramFiles(x86)%\Loomy\Loomy.exe"],
            ["loomy"]),
        new("niuma", "牛马 AI", "", "#F59E0B",
            [@"%LOCALAPPDATA%\Programs\NiumaAI\NiumaAI.exe",
             @"%LOCALAPPDATA%\Programs\牛马AI\牛马AI.exe"],
            ["niumaai", "niuma", "牛马ai"]),
        new("alice", "Alice", "", "#EC4899",
            [@"%LOCALAPPDATA%\Programs\Alice\Alice.exe",
             @"%ProgramFiles%\Alice\Alice.exe"],
            ["alice"]),
        new("zhipuqingyan", "智谱清言", "", "#3B82F6",
            [@"%LOCALAPPDATA%\Programs\ZhipuQingyan\ZhipuQingyan.exe",
             @"%LOCALAPPDATA%\Programs\智谱清言\智谱清言.exe",
             @"%ProgramFiles%\ZhipuQingyan\ZhipuQingyan.exe"],
            ["zhipuqingyan", "qingyan", "chatglm", "智谱清言"]),
        new("tongyi", "通义", "", "#615CED",
            [@"%LOCALAPPDATA%\Programs\Tongyi\Tongyi.exe",
             @"%LOCALAPPDATA%\Programs\通义\通义.exe",
             @"%ProgramFiles%\Tongyi\Tongyi.exe"],
            ["tongyi", "通义", "tongyiqianwen"]),
        new("wenxin", "文心", "", "#2932E1",
            [@"%LOCALAPPDATA%\Programs\Wenxin\Wenxin.exe",
             @"%LOCALAPPDATA%\Programs\文心一言\文心一言.exe"],
            ["wenxin", "wenxinyiyan", "ernie", "文心", "文心一言"]),

        // —— 第二批：海外桌面 Agent ——
        new("chatgpt", "ChatGPT", "", "#10A37F",
            [@"%LOCALAPPDATA%\Programs\ChatGPT\ChatGPT.exe",
             @"%LOCALAPPDATA%\OpenAI\ChatGPT\ChatGPT.exe",
             @"%ProgramFiles%\ChatGPT\ChatGPT.exe"],
            ["chatgpt", "openaichatgpt"]),
        new("codex", "Codex", "", "#10A37F",
            [@"%LOCALAPPDATA%\Programs\Codex\Codex.exe",
             @"%LOCALAPPDATA%\Programs\OpenAI Codex\OpenAI Codex.exe"],
            ["codex", "openaicodex"]),
        new("manus", "Manus", "", "#6366F1",
            [@"%LOCALAPPDATA%\Programs\Manus\Manus.exe",
             @"%LOCALAPPDATA%\Programs\Manus Studio\Manus Studio.exe",
             @"%ProgramFiles%\Manus\Manus.exe"],
            ["manus", "manusstudio", "manusdesktop"]),
        new("antigravity", "Google Antigravity", "", "#4285F4",
            [@"%LOCALAPPDATA%\Programs\Antigravity\Antigravity.exe",
             @"%LOCALAPPDATA%\Programs\Google Antigravity\Google Antigravity.exe",
             @"%ProgramFiles%\Antigravity\Antigravity.exe"],
            ["antigravity", "googleantigravity"])
    ];

    private sealed record ProcEntry(string Name, string? Path);

    public static List<ScannedAgent> Scan()
    {
        var result = new List<ScannedAgent>();
        var procs = CollectRunningProcesses();
        // 开始菜单快捷方式的解析很贵：每个 .lnk 一次 WScript.Shell COM 调用（225 个约 1.5s）。
        // 而它只在「已安装 / 安装目录 / 运行中」三步都没命中时才可能被用到（第 4 步），
        // 因此改为懒加载 —— 绝大多数 Agent 走前 3 步就能定位，完全不必付这个代价。
        var shortcuts = new Lazy<List<string>>(CollectShortcuts);
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\Programs",
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        };
        var installDirs = EnumerateInstallDirs(roots);

        foreach (var spec in Catalog)
        {
            string? launch = null;
            var source = "";

            // 1. 精确候选路径（跳过 CLI 包装器：无可嵌入的 GUI 窗口）
            var hit = spec.Paths.Select(Expand).FirstOrDefault(p => File.Exists(p) && !IsCliExecutable(p));
            if (hit is not null)
            {
                launch = hit;
                source = "已安装";
            }

            // 2. 常见安装根目录：目录名命中别名后，优先取同名 exe，否则取首个非辅助 exe
            if (launch is null)
            {
                hit = FindInInstallDirs(installDirs, spec);
                if (hit is not null)
                {
                    launch = hit;
                    source = "已安装";
                }
            }

            // 3. 运行中的进程（进程名或主模块名命中别名；CLI 进程如 codex/claude 命令行不扫入）
            if (launch is null)
            {
                var proc = procs.FirstOrDefault(p => Matches(p.Name, spec) || MatchesStem(p.Path, spec));
                if (proc is not null && !string.IsNullOrEmpty(proc.Path) && File.Exists(proc.Path) &&
                    !IsCliExecutable(proc.Path))
                {
                    launch = proc.Path;
                    source = "运行中";
                }
            }

            // 4. 开始菜单快捷方式：目标 exe 名或所在目录名命中别名
            if (launch is null)
            {
                hit = shortcuts.Value.FirstOrDefault(p =>
                    MatchesStem(p, spec) ||
                    Matches(Path.GetFileName(Path.GetDirectoryName(p) ?? ""), spec));
                if (hit is not null && File.Exists(hit) && !IsCliExecutable(hit))
                {
                    launch = hit;
                    source = "快捷方式";
                }
            }

            if (launch is null) continue;
            result.Add(ToScanned(spec, launch, ResolveProcessName(spec, launch, procs), source));
        }

        return result;
    }

    private static ScannedAgent ToScanned(CommonAgentSpec spec, string launch, string processName, string source) =>
        new(new AgentDef
        {
            Key = spec.Key,
            Title = spec.Title,
            Launch = launch,
            ProcessName = processName,
            Accent = spec.Accent,
            Args = ElectronArgs
        }, source);

    private static string Expand(string path)
    {
        try { return Environment.ExpandEnvironmentVariables(path); }
        catch { return path; }
    }

    // 进程名优先取运行中的真实名称，其次沿用内置声明，最后由 exe 文件名推导
    private static string ResolveProcessName(CommonAgentSpec spec, string launch, List<ProcEntry> procs)
    {
        foreach (var p in procs)
        {
            if (!string.IsNullOrEmpty(p.Path) &&
                string.Equals(Expand(p.Path), launch, StringComparison.OrdinalIgnoreCase))
                return p.Name;
        }

        var stem = Path.GetFileNameWithoutExtension(launch);
        foreach (var p in procs)
        {
            if (string.Equals(p.Name, stem, StringComparison.OrdinalIgnoreCase))
                return p.Name;
        }

        if (!string.IsNullOrWhiteSpace(spec.ProcessName)) return spec.ProcessName;
        return stem;
    }

    // 归一化：仅保留字母/数字并转小写，忽略空格、连字符、点与下划线
    private static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var buf = new char[value.Length];
        var n = 0;
        foreach (var ch in value)
        {
            if (!char.IsLetterOrDigit(ch)) continue;
            buf[n++] = char.ToLowerInvariant(ch);
        }
        return new string(buf, 0, n);
    }

    private static bool Matches(string? name, CommonAgentSpec spec)
    {
        var norm = Normalize(name);
        if (norm.Length == 0) return false;
        if (spec.ProcessName.Length > 0 && norm == Normalize(spec.ProcessName)) return true;
        foreach (var alias in spec.Aliases)
        {
            if (norm == Normalize(alias)) return true;
        }
        return false;
    }

    private static bool MatchesStem(string? path, CommonAgentSpec spec) =>
        !string.IsNullOrEmpty(path) && Matches(Path.GetFileNameWithoutExtension(path), spec);

    private static bool IsHelperExe(string fileName)
    {
        var lower = fileName.ToLowerInvariant();
        return lower.Contains("unins") || lower.Contains("uninstall") ||
               lower.Contains("updater") || lower.Contains("update") ||
               lower.Contains("repair") || lower.Contains("crash") ||
               lower.Contains("helper") || lower.Contains("setup") ||
               lower.Contains("elevation") || lower.Contains("squirrel");
    }

    /// <summary>
    /// 判断可执行文件是否为 CLI 工具：脚本包装（.cmd/.bat/.ps1 等）直接判定；
    /// exe 读 PE 头的 SUBSYSTEM 字段——控制台子系统没有可嵌入的顶层 GUI 窗口
    /// （npm shim 的 codex.exe / claude.exe 等命令行包装器都是 CUI），扫进来也无法接管。
    /// </summary>
    internal static bool IsCliExecutable(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".cmd" or ".bat" or ".ps1" or ".sh" or ".js" or ".vbs" or ".py") return true;
        if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        return IsConsoleSubsystem(path);
    }

    // SUBSYSTEM：2 = GUI（图形界面），3 = 控制台（CUI），1 = 原生/驱动；非 GUI 一律视为不可嵌入
    private static bool IsConsoleSubsystem(string exePath)
    {
        try
        {
            using var fs = File.OpenRead(exePath);
            Span<byte> buf = stackalloc byte[4];
            if (fs.Read(buf) < 2 || buf[0] != 'M' || buf[1] != 'Z') return false;
            fs.Seek(0x3C, SeekOrigin.Begin);
            if (fs.Read(buf) < 4) return false;
            var peOffset = BitConverter.ToInt32(buf);
            if (peOffset <= 0) return false;
            fs.Seek(peOffset, SeekOrigin.Begin);
            if (fs.Read(buf) < 4 || buf[0] != 'P' || buf[1] != 'E') return false;
            // COFF 头共 24 字节（含 PE 签名），可选头从 PE 偏移 +24 开始，Subsystem 位于可选头 +68
            fs.Seek(peOffset + 24 + 68, SeekOrigin.Begin);
            if (fs.Read(buf) < 2) return false;
            return BitConverter.ToUInt16(buf) != 2;
        }
        catch { return false; }
    }

    private static List<string> EnumerateInstallDirs(string[] roots)
    {
        var list = new List<string>();
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(root))
                    list.Add(dir);
            }
            catch { }
        }
        return list;
    }

    private static string? FindInInstallDirs(List<string> dirs, CommonAgentSpec spec)
    {
        foreach (var dir in dirs)
        {
            if (!Matches(Path.GetFileName(dir), spec)) continue;
            var exe = FindExeInDir(dir, spec);
            if (exe is not null) return exe;
        }
        return null;
    }

    private static string? FindExeInDir(string dir, CommonAgentSpec spec)
    {
        try
        {
            var exes = Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly).ToList();
            var matched = exes.FirstOrDefault(e => MatchesStem(e, spec) && !IsCliExecutable(e));
            if (matched is not null) return matched;
            return exes.FirstOrDefault(e => !IsHelperExe(Path.GetFileName(e)) && !IsCliExecutable(e));
        }
        catch { return null; }
    }

    // 索引运行中进程：进程名 -> 主模块完整路径
    private static List<ProcEntry> CollectRunningProcesses()
    {
        Process[] procs;
        try { procs = Process.GetProcesses(); }
        catch { return new List<ProcEntry>(); }

        // 读 MainModule.FileName 是重量级系统调用（要打开进程句柄并查询模块路径），
        // 148 个进程串行读要 ~3 秒，占满整个扫描耗时。这里并行读取：
        // 每个进程对象只在一个线程内使用，Process 本身不是线程安全的但互不干扰。
        var entries = new ProcEntry?[procs.Length];
        // 并行度实测在 CPU 核数处即饱和（8 核机器：1 路 1763ms / 8 路 821ms /
        // 32 路 862ms / 128 路 800ms）—— 瓶颈是内核对进程模块查询的全局锁，
        // 不是并行度不足。故取 ProcessorCount，不盲目放大。
        Parallel.For(0, procs.Length, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
        {
            var p = procs[i];
            try
            {
                var name = p.ProcessName;
                string? path = null;
                try { path = p.MainModule?.FileName; }
                catch { /* 无权访问其它进程主模块时保留进程名 */ }
                entries[i] = new ProcEntry(name, path);
            }
            catch { entries[i] = null; }
            finally { p.Dispose(); }
        });

        // 合并同名进程：Electron 应用普遍多实例，
        // 同名进程**只在已取到路径后**才跳过后续同名实例 —— 若首个同名进程因权限不足
        // 取不到 MainModule.FileName（path 为 null），而此时就按进程名去重，
        // 后续有权限的同名实例会被直接丢弃 → 该 Agent 永远匹配不到「运行中」，
        // 只能退回「已安装」或「快捷方式」来源。
        var list = new List<ProcEntry>(entries.Length);
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            if (e is null) continue;
            if (index.TryGetValue(e.Name, out var at))
            {
                // 已记录过同名进程：已记录的那条有路径时无需再试
                if (!string.IsNullOrEmpty(list[at].Path)) continue;
                // 已记录的那条没有路径：本次也取不到就维持原状，取到则补上
                if (string.IsNullOrEmpty(e.Path)) continue;
                list[at] = list[at] with { Path = e.Path };
                continue;
            }

            index[e.Name] = list.Count;
            list.Add(e);
        }
        return list;
    }

    private static List<string> CollectShortcuts()
    {
        var paths = new List<string>();
        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) + @"\Microsoft\Windows\Start Menu\Programs",
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) + @"\Microsoft\Windows\Start Menu\Programs"
        };
        object? shell = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is not null) shell = Activator.CreateInstance(shellType);
        }
        catch { }

        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                {
                    var target = shell is null ? null : ResolveLnk(shell, lnk);
                    if (!string.IsNullOrEmpty(target)) paths.Add(target);
                }
            }
            catch { }
        }

        if (shell is not null)
        {
            try { Marshal.ReleaseComObject(shell); } catch { }
        }
        return paths;
    }

    // 解析单个 .lnk 快捷方式的目标路径（供「选择快捷方式直接添加」使用）
    internal static string? ResolveShortcutTarget(string lnkPath)
    {
        object? shell = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return null;
            shell = Activator.CreateInstance(shellType);
            return shell is null ? null : ResolveLnk(shell, lnkPath);
        }
        catch { return null; }
        finally
        {
            if (shell is not null)
            {
                try { Marshal.ReleaseComObject(shell); } catch { }
            }
        }
    }

    private static string? ResolveLnk(object shell, string lnk)
    {
        try
        {
            var shortcut = shell.GetType().InvokeMember("CreateShortcut",
                BindingFlags.InvokeMethod, null, shell, [lnk]);
            if (shortcut is null) return null;
            try
            {
                return shortcut.GetType().InvokeMember("TargetPath",
                    BindingFlags.GetProperty, null, shortcut, null) as string;
            }
            finally { Marshal.ReleaseComObject(shortcut); }
        }
        catch { return null; }
    }
}
