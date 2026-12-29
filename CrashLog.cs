namespace AgentHub;

internal static class CrashLog
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly object Sync = new();

    public static void Write(string source, Exception? ex) =>
        Write(source, ex?.ToString() ?? "(no exception)");

    public static void Write(string source, string message)
    {
        try
        {
            var path = AppPaths.LogPath;
            var text = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + source +
                       Environment.NewLine + message + Environment.NewLine +
                       new string('-', 60) + Environment.NewLine;
            lock (Sync)
            {
                Directory.CreateDirectory(AppPaths.ConfigDir);
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                {
                    var backup = Path.Combine(AppPaths.ConfigDir, "crash.old.log");
                    if (File.Exists(backup)) File.Delete(backup);
                    File.Move(path, backup);
                }
                File.AppendAllText(path, text);
            }
        }
        catch { }
    }
}
