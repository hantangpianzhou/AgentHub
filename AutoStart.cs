using Microsoft.Win32;

namespace AgentHub;

// 开机自启：写入 HKCU Run（无需管理员），默认关闭，由用户在设置/托盘菜单主动开启
internal static class AutoStart
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AgentHub";
    private const string AutoStartArg = "--autostart";

    private static string ExePath
    {
        get
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path) &&
                Path.GetFileName(path).Equals("AgentHub.exe", StringComparison.OrdinalIgnoreCase))
                return path;
            return Application.ExecutablePath;
        }
    }

    private static string Command => "\"" + ExePath + "\" " + AutoStartArg;

    private static string? ReadValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(ValueName) as string;
        }
        catch { return null; }
    }

    public static bool IsEnabled()
    {
        var value = ReadValue();
        return !string.IsNullOrWhiteSpace(value) &&
               value.Contains(AutoStartArg, StringComparison.OrdinalIgnoreCase);
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true);
            if (key is null) return false;
            if (enabled)
            {
                key.SetValue(ValueName, Command, RegistryValueKind.String);
            }
            else
            {
                var existing = key.GetValue(ValueName) as string;
                if (!string.IsNullOrWhiteSpace(existing) &&
                    existing.Contains(AutoStartArg, StringComparison.OrdinalIgnoreCase))
                    key.DeleteValue(ValueName, false);
            }
            return true;
        }
        catch { return false; }
    }

    // 已开启但 exe 被移动/改名时自动修正路径，避免静默失效
    public static void RepairPathIfEnabled()
    {
        try
        {
            var existing = ReadValue();
            if (string.IsNullOrWhiteSpace(existing) ||
                !existing.Contains(AutoStartArg, StringComparison.OrdinalIgnoreCase))
                return;
            if (string.Equals(existing, Command, StringComparison.OrdinalIgnoreCase)) return;
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            key?.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        catch { }
    }
}
