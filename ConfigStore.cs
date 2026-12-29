using System.Text;

namespace AgentHub;

// 配置存储的损坏隔离与备份恢复（借鉴 Lume calendar_preferences_store / desktop_icons_store）：
//   - 读取有界：先查文件大小再分配，防超大文件 OOM（最大 4 MiB）
//   - 读取结果 + 内容校验（JSON 合法性）都通过才算健康；内容损坏/超限 → 改名隔离为
//     .corrupt-<时间戳>（保留证据不删除）→ 从 .bak 恢复 → 原子回写主文件并显式上报
//   - I/O 失败与内容损坏严格区分：读不出来的主文件绝不隔离、也不碰备份
//   - 保存用 tmp → File.Replace(tmp, main, .bak) 原子替换，旧主文件在替换瞬间轮转为 .bak，
//     避免"先 Copy 轮转"在坏主文件场景下把唯一的好备份覆盖掉
internal static class ConfigStore
{
    private const long MaxBytes = 4 * 1024 * 1024; // 4 MiB 上限，防超大文件拖爆内存

    private enum FileReadStatus { Ok, Missing, TooLarge, Error }

    // 读取结果：
    //   Content / RecoveredFromBackup / CorruptQuarantined —— 供 UI 显式提示（恢复来源可追溯）
    //   Error   —— 没有任何可用配置（调用方应提示并停止使用该配置）
    //   Warning —— 配置已恢复可用，但伴随次要问题（如回写主文件失败）
    internal sealed record ReadResult(
        string Content,
        bool RecoveredFromBackup,
        string? CorruptQuarantined,
        string? Error,
        string? Warning);

    // 读取并校验配置：
    //   1) 主文件可读且 isValid 通过 → 正常返回
    //   2) 主文件内容损坏 / 超过上限（或主文件缺失但有 .bak）→ 隔离主文件（缺失时无需隔离）
    //      → 尝试 .bak（同样读取有界 + isValid 校验）→ 成功则原子回写主文件并上报
    //   3) 主文件 I/O 失败（磁盘故障/占用/权限）→ 绝不隔离、不尝试备份，直接返回 Error
    public static string Read(string path, Func<string, bool> isValid, out ReadResult result)
    {
        result = new ReadResult("", false, null, null, null);

        var text = TryReadFile(path, out var status, out var detail);
        if (status == FileReadStatus.Ok && text is not null)
        {
            if (isValid(text))
            {
                result = result with { Content = text };
                return text;
            }
            return RecoverFromBackup(path, "agents.json 内容损坏", isValid, quarantined: true, out result);
        }

        if (status == FileReadStatus.Missing)
        {
            // 主文件缺失但残留 .bak（例如上次恢复回写前中断）：仍尝试从备份恢复
            if (File.Exists(path + ".bak"))
                return RecoverFromBackup(path, "agents.json 不存在", isValid, quarantined: false, out result);
            result = result with { Error = "配置文件不存在: " + path };
            return "";
        }

        if (status == FileReadStatus.TooLarge)
        {
            // 超限文件视为不可用内容：隔离保留证据后尝试 .bak
            return RecoverFromBackup(path, detail ?? "配置文件超过大小上限", isValid, quarantined: true, out result);
        }

        // ReadError：I/O 失败 ≠ 内容损坏，绝不隔离主文件，也不回退备份
        var error = detail ?? ("读取配置失败: " + path);
        CrashLog.Write("CONFIG", error);
        result = result with { Error = error };
        return "";
    }

    // 从 .bak 恢复：只接受"读取成功且通过内容校验"的备份；恢复后原子回写主文件，
    // 使下次启动不再依赖 .bak（否则主文件已被隔离/缺失，会被默认配置覆盖）
    private static string RecoverFromBackup(
        string path, string reason, Func<string, bool> isValid, bool quarantined, out ReadResult result)
    {
        var backup = path + ".bak";
        string? recovered = null;
        if (File.Exists(backup))
        {
            var backupText = TryReadFile(backup, out var backupStatus, out _);
            if (backupStatus == FileReadStatus.Ok && backupText is not null && isValid(backupText))
                recovered = backupText;
        }

        if (recovered is not null)
        {
            string? quaran = quarantined ? Quarantine(path) : null;
            var restored = WriteAtomic(path, recovered);
            var message = reason + "，已从 .bak 恢复" +
                (quaran is null ? "" : "，损坏文件已隔离为 " + Path.GetFileName(quaran)) +
                (restored ? "" : "（回写主文件失败）");
            CrashLog.Write("CONFIG", message);
            result = new ReadResult(recovered, true, quaran, null,
                restored ? null : "已从 .bak 恢复，但回写 agents.json 失败，请检查磁盘空间与目录权限。");
            return recovered;
        }

        // 无可用备份：内容损坏/超限时隔离主文件保留证据；主文件缺失时无需隔离
        var q = quarantined ? Quarantine(path) : null;
        var error = reason + "，且没有可用的 .bak 备份" +
            (q is null ? "" : "；已隔离为 " + Path.GetFileName(q));
        CrashLog.Write("CONFIG", error);
        result = new ReadResult("", false, q, error, null);
        return "";
    }

    // 有界读取：区分"不存在 / 超过上限 / I/O 失败"；只有 Ok 才返回文本，绝不抛出
    private static string? TryReadFile(string path, out FileReadStatus status, out string? detail)
    {
        status = FileReadStatus.Missing;
        detail = null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            if (info.Length > MaxBytes)
            {
                status = FileReadStatus.TooLarge;
                detail = "配置文件超过大小上限被跳过: " + path + " (" + info.Length + " bytes)";
                CrashLog.Write("CONFIG", detail);
                return null;
            }
            status = FileReadStatus.Ok;
            return File.ReadAllText(path);
        }
        catch (Exception ex)
        {
            status = FileReadStatus.Error;
            detail = "读取配置失败: " + path + " - " + ex.Message;
            CrashLog.Write("CONFIG", detail);
            return null;
        }
    }

    // 损坏隔离：改名保留证据（.corrupt-时间戳），改名失败返回 null 但不影响恢复流程
    private static string? Quarantine(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var dest = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var n = 1;
            while (File.Exists(dest))
                dest = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + n++;
            File.Move(path, dest);
            return dest;
        }
        catch (Exception ex)
        {
            CrashLog.Write("CONFIG", "隔离损坏配置失败: " + ex.Message);
            return null;
        }
    }

    // 原子写：tmp → main；若 main 已存在，用 File.Replace 在同一步把旧 main 轮转为 .bak，
    // 保证任何时刻至少有一份完整配置（旧版原子写曾先 Copy 轮转，坏主文件会污染好备份）
    // rotateBackup=false 用于"从 .bak 恢复后回写主文件"：此时 .bak 是唯一好备份，绝不能被旧坏文件覆盖
    public static void SaveAtomic(string path, string content, bool rotateBackup = true)
    {
        AppPaths.EnsureDir();
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        try
        {
            var backup = rotateBackup ? path + ".bak" : null;
            if (File.Exists(path)) File.Replace(tmp, path, backup);
            else File.Move(tmp, path);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    // 恢复回写专用：失败不抛出，由调用方降级为 Warning 显式提示
    private static bool WriteAtomic(string path, string content)
    {
        try
        {
            SaveAtomic(path, content, rotateBackup: false);
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("CONFIG", "回写恢复后的配置失败: " + ex.Message);
            return false;
        }
    }
}
