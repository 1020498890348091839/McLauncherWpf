using System.Diagnostics;
using System.IO;

namespace McLauncherWpf;

/// <summary>
/// 本机 JDK 扫描与版本探测：供设置页 Java 选择器与启动前版本提示使用。
/// 全部为同步阻塞方法，调用方放到后台线程执行。
/// </summary>
public static class JavaScan
{
    /// <summary>一个候选 Java：可执行路径 + 解析出的版本号。</summary>
    public sealed record Entry(string Path, string Version);

    /// <summary>
    /// 扫描常见安装位置：JAVA_HOME、Program Files\Java、Eclipse Adoptium、
    /// Microsoft\jdk-*、Zulu，逐个跑 <c>java.exe -version</c> 解析版本。
    /// </summary>
    public static List<Entry> Scan()
    {
        var javaExes = new List<string>();

        var jh = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(jh))
            javaExes.Add(Path.Combine(jh.Trim(), "bin", "java.exe"));

        foreach (var dir in CandidateDirs())
        {
            try
            {
                if (!Directory.Exists(dir))
                    continue;

                foreach (var sub in Directory.GetDirectories(dir))
                    javaExes.Add(Path.Combine(sub, "bin", "java.exe"));
            }
            catch
            {
                /* 目录不可访问时跳过 */
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Entry>();

        foreach (var exe in javaExes)
        {
            if (string.IsNullOrEmpty(exe) || !seen.Add(exe) || !File.Exists(exe))
                continue;

            var version = ProbeVersion(exe);
            if (!string.IsNullOrEmpty(version))
                result.Add(new Entry(exe, version));
        }

        return result
            .OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IEnumerable<string> CandidateDirs()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (string.IsNullOrEmpty(pf))
            yield break;

        yield return Path.Combine(pf, "Java");
        yield return Path.Combine(pf, "Eclipse Adoptium");
        yield return Path.Combine(pf, "Microsoft");   // 子目录 jdk-*
        yield return Path.Combine(pf, "Zulu");
        yield return Path.Combine(pf, "Amazon Corretto");
        yield return Path.Combine(pf, "Semeru");
    }

    /// <summary>执行 <c>java.exe -version</c> 并解析版本号；失败返回空串。</summary>
    public static string ProbeVersion(string javaExe)
    {
        try
        {
            if (!File.Exists(javaExe))
                return string.Empty;

            var psi = new ProcessStartInfo
            {
                FileName = javaExe,
                Arguments = "-version",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p is null)
                return string.Empty;

            // java -version 输出到 stderr；两个流都读，避免死锁
            var errTask = p.StandardError.ReadToEndAsync();
            var outTask = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(8000))
            {
                try { p.Kill(entireProcessTree: true); } catch { /* 忽略 */ }
                return string.Empty;
            }

            var text = outTask.Result + "\n" + errTask.Result;
            return ParseVersion(text);
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>从 <c>-version</c> 输出中提取版本号（引号内的第一段）。</summary>
    public static string ParseVersion(string output)
    {
        if (string.IsNullOrEmpty(output))
            return string.Empty;

        var idx = output.IndexOf('"');
        if (idx < 0)
            return string.Empty;

        var end = output.IndexOf('"', idx + 1);
        if (end <= idx)
            return string.Empty;

        return output[(idx + 1)..end].Trim();
    }

    /// <summary>主版本号：21.0.11 → 21，1.8.0_391 → 8。</summary>
    public static int MajorVersion(string version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return 0;

        var head = version.Split('.', '-', '+')[0];
        if (!int.TryParse(head, out var major))
            return 0;

        // 旧式 1.8.0 → 8
        if (major == 1)
        {
            var parts = version.Split('.');
            if (parts.Length > 1 && int.TryParse(parts[1], out var minor))
                return minor;
        }

        return major;
    }

    /// <summary>
    /// 按所选版本给提示（仅提示不强制）：
    /// 1.21+ 需要 Java 21；1.17–1.20.4 需要 Java 17。返回空串表示没问题 / 无法判断。
    /// </summary>
    public static string VersionHint(string gameVer, string javaVersion)
    {
        var major = MajorVersion(javaVersion);
        if (major <= 0)
            return string.Empty;

        var v = gameVer.Trim();
        var is121Plus = VersionAtLeast(v, "1.21");
        var is117Plus = VersionAtLeast(v, "1.17");
        var below1205 = VersionBelow(v, "1.20.5"); // 1.17–1.20.4 区间

        if (is121Plus && major < 21)
            return $"提示：{v} 需要 Java 21，当前选择的 Java 是 {javaVersion}（{major}），可能无法启动";

        if (is117Plus && below1205 && major < 17)
            return $"提示：{v} 需要 Java 17，当前选择的 Java 是 {javaVersion}（{major}），可能无法启动";

        return string.Empty;
    }

    private static bool VersionAtLeast(string v, string target) => CompareVer(v, target) >= 0;

    private static bool VersionBelow(string v, string target) => CompareVer(v, target) < 0;

    /// <summary>简单数字点分版本比较（忽略 snapshot 等后缀）。</summary>
    private static int CompareVer(string a, string b)
    {
        var pa = ParseVer(a);
        var pb = ParseVer(b);
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var x = i < pa.Length ? pa[i] : 0;
            var y = i < pb.Length ? pb[i] : 0;
            if (x != y)
                return x.CompareTo(y);
        }

        return 0;
    }

    private static int[] ParseVer(string v)
    {
        var parts = v.Split('.', '-', '_', '+', ' ');
        var nums = new List<int>();
        foreach (var part in parts)
        {
            if (int.TryParse(part, out var n))
                nums.Add(n);
            else
                break;
        }

        return nums.ToArray();
    }
}
