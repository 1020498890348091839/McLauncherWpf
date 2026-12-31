using System.IO;

namespace McLauncherWpf;

/// <summary>
/// 开发者调试工具：启用判定、dev 专属日志与目录工具。
/// 启用条件（任一）：环境变量 MCLAUNCHER_DEV=1 / exe 文件名含 Dev / DEBUG 构建。
/// 不接受 -d / -dev / -sudo 之类 CLI flag 作为鉴权依据。
/// dev 日志只写 .minecraft/logs/dev-*.log，不混入 launcher-*.log。
/// </summary>
public static class DevTools
{
    private static readonly object Gate = new();
    private static string? _logPath;

    /// <summary>是否启用开发者模式。</summary>
    public static bool Enabled
    {
        get
        {
#if DEBUG
            return true; // DEBUG 构建视为开发者模式
#else
            try
            {
                if (string.Equals(
                        Environment.GetEnvironmentVariable("MCLAUNCHER_DEV"), "1",
                        StringComparison.Ordinal))
                    return true;
            }
            catch
            {
                /* 环境变量读失败按未启用 */
            }

            try
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe) &&
                    Path.GetFileName(exe).Contains("Dev", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch
            {
                /* 取不到进程路径按未启用 */
            }

            return false;
#endif
        }
    }

    /// <summary>启用来源说明（关于页 / dev 面板展示）。</summary>
    public static string EnabledReason
    {
        get
        {
#if DEBUG
            return "DEBUG 构建";
#else
            var env = Environment.GetEnvironmentVariable("MCLAUNCHER_DEV");
            if (env == "1")
                return "MCLAUNCHER_DEV=1";

            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) &&
                Path.GetFileName(exe).Contains("Dev", StringComparison.OrdinalIgnoreCase))
                return "exe 文件名含 Dev";

            return "未启用";
#endif
        }
    }

    /// <summary>写一条 dev 日志到 .minecraft/logs/dev-*.log（每运行一个文件）。</summary>
    public static void Log(string message)
    {
        if (!Enabled)
            return;

        try
        {
            lock (Gate)
            {
                if (_logPath is null)
                {
                    var dir = Path.Combine(McHelper.McDir, "logs");
                    Directory.CreateDirectory(dir);
                    _logPath = Path.Combine(dir, $"dev-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                }

                File.AppendAllText(_logPath,
                    $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            /* dev 日志失败不影响主流程 */
        }
    }

    /// <summary>当前 dev 日志路径（未写过返回 null）。</summary>
    public static string? LogPath
    {
        get
        {
            lock (Gate)
            {
                return _logPath;
            }
        }
    }

    /// <summary>用资源管理器打开目录（不存在时打开其父级）。</summary>
    public static void OpenExplorer(string path)
    {
        try
        {
            var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return;

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }
        catch
        {
            /* 打不开不阻断 */
        }
    }

    /// <summary>清除下载残留缓存（*.tmp，仅 dev 可用）。返回删除数量。</summary>
    public static int ClearDownloadCache()
    {
        var removed = 0;
        try
        {
            var root = McHelper.McDir;
            if (!Directory.Exists(root))
                return 0;

            foreach (var file in Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories))
            {
                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch
                {
                    /* 单个删不掉继续 */
                }
            }
        }
        catch
        {
            /* 扫描失败按 0 */
        }

        return removed;
    }
}
