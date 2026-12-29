using System.Text;

namespace AgentHub;

// 配置与运行状态统一收口到 %APPDATA%\AgentHub，避免 exe 目录只读或移动 exe 时丢配置
internal static class AppPaths
{
    // 显式静态构造函数：禁止 beforefieldinit，保证 ConfigDir 在**首次访问**时才求值。
    // 否则运行时可能提前初始化，调用方（如测试进程）来不及设置覆盖用的环境变量。
    static AppPaths() { }

    // 默认落在 %APPDATA%\AgentHub；设置 AGENTHUB_CONFIG_DIR 可改到别处
    // （测试隔离、便携部署等场景）
    public static string ConfigDir { get; } =
        Environment.GetEnvironmentVariable("AGENTHUB_CONFIG_DIR") is { Length: > 0 } dir
            ? dir
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AgentHub");

    public static string ConfigPath => Path.Combine(ConfigDir, "agents.json");
    public static string StatePath => Path.Combine(ConfigDir, "ui-state.json");
    public static string LogPath => Path.Combine(ConfigDir, "crash.log");
    public static string LegacyConfigPath => Path.Combine(AppContext.BaseDirectory, "agents.json");
    public static string LegacyLogPath => Path.Combine(AppContext.BaseDirectory, "crash.log");

    public static void EnsureDir()
    {
        try { Directory.CreateDirectory(ConfigDir); }
        catch { }
    }

    // 首次启动迁移：新目录没有 agents.json 而旧 exe 同目录存在 → 复制一份旧配置（不删旧文件，可回退）
    public static void MigrateLegacyConfig()
    {
        try
        {
            EnsureDir();
            if (File.Exists(ConfigPath)) return;
            if (!File.Exists(LegacyConfigPath)) return;
            var content = File.ReadAllText(LegacyConfigPath);
            var tmp = ConfigPath + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (!File.Exists(ConfigPath)) File.Move(tmp, ConfigPath);
            else File.Delete(tmp);
            CrashLog.Write("CONFIG", "migrated legacy agents.json from exe dir to " + ConfigDir);
        }
        catch (Exception ex)
        {
            CrashLog.Write("CONFIG", ex);
        }
    }
}
