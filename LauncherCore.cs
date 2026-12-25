using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace McLauncherWpf;

/// <summary>缺失扫描结果（供下载页展示统计）。</summary>
public sealed class MissingReport
{
    public bool HasVersionJson;
    public int LibTotal;
    public int LibMissing;
    public bool HasClientJar;
    public bool HasNatives;
    public bool HasAssetIndex;
    public int AssetTotal;
    public int AssetMissing;
    public string AssetId = string.Empty;

    /// <summary>可被「下载缺失」修复的文件数（natives 需要走版本列表重下，不计入）。</summary>
    public int Fixable =>
        LibMissing + (HasClientJar ? 0 : 1) + (HasAssetIndex ? 0 : 1) + AssetMissing;

    public bool AnyMissing => Fixable > 0;
}

/// <summary>
/// 启动器核心逻辑：Java / classpath / 启动参数、资源检查、缺失扫描与 16 并发补全。
/// 启动页与下载页共用，状态和进度通过回调注入，内部不碰任何 UI 控件。
/// </summary>
public static class LauncherCore
{
    // ================= Java =================
    /// <summary>设置页手动指定的 Java 优先，其次 JAVA_HOME，其次 PATH，最后回落到内置路径。</summary>
    public static string GetJava()
    {
        if (!string.IsNullOrWhiteSpace(AppConfig.Java))
        {
            var custom = AppConfig.Java.Trim();
            if (File.Exists(custom))
                return custom;
        }

        var jh = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(jh))
        {
            var p = Path.Combine(jh, "bin", "java.exe");
            if (File.Exists(p))
                return p;
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in path.Split(';'))
        {
            var p = Path.Combine(dir.Trim(), "java.exe");
            if (File.Exists(p))
                return p;
        }

        return @"C:\Program Files\Eclipse Adoptium\jdk-21.0.11.10-hotspot\bin\java.exe";
    }

    // ================= 启动参数 =================
    public static string BuildClasspath(string ver)
    {
        var verJson = McHelper.VersionJsonPath(ver);
        if (!File.Exists(verJson))
            return string.Empty;

        var cp = new List<string>();
        using (var doc = JsonDocument.Parse(File.ReadAllText(verJson)))
        {
            if (doc.RootElement.TryGetProperty("libraries", out var libs))
            {
                foreach (var lib in libs.EnumerateArray())
                {
                    if (!lib.TryGetProperty("downloads", out var dl) ||
                        !dl.TryGetProperty("artifact", out var art))
                        continue;

                    var rel = art.GetProperty("path").GetString() ?? string.Empty;
                    if (rel.Contains("natives-windows"))
                        continue;

                    var full = McHelper.LibraryPath(rel);
                    if (File.Exists(full))
                        cp.Add(full);
                }
            }
        }

        var clientJar = McHelper.VersionJarPath(ver);
        if (File.Exists(clientJar))
            cp.Add(clientJar);

        return string.Join(";", cp);
    }

    public static string BuildArgs(string ver, string user, string mem)
    {
        var verJson = McHelper.VersionJsonPath(ver);
        if (!File.Exists(verJson))
            return string.Empty;

        string? mainClass, assetId, versionType;
        using (var doc = JsonDocument.Parse(File.ReadAllText(verJson)))
        {
            var root = doc.RootElement;
            mainClass = root.TryGetProperty("mainClass", out var mc) ? mc.GetString() : null;
            assetId = root.TryGetProperty("assetIndex", out var ai) ? ai.GetProperty("id").GetString() : null;
            versionType = root.TryGetProperty("type", out var ty) ? ty.GetString() : "release";
        }

        if (string.IsNullOrEmpty(mainClass) || string.IsNullOrEmpty(assetId))
            return string.Empty;

        var classpath = BuildClasspath(ver);
        if (string.IsNullOrEmpty(classpath))
            return string.Empty;

        var mcDir = McHelper.McDir;
        var natives = McHelper.VersionNativesDir(ver);
        var assetsDir = Path.Combine(mcDir, "assets");
        var uuid = McHelper.OfflineUuid(user);

        var sb = new StringBuilder();
        sb.Append("-Xmx").Append(mem).Append(" -Xms512M");
        sb.Append(" -Djava.library.path=\"").Append(natives).Append('"');
        sb.Append(" -cp \"").Append(classpath).Append('"');
        sb.Append(' ').Append(mainClass);
        sb.Append(" --username \"").Append(user).Append('"');
        sb.Append(" --version \"").Append(ver).Append('"');
        sb.Append(" --gameDir \"").Append(mcDir).Append('"');
        sb.Append(" --assetsDir \"").Append(assetsDir).Append('"');
        sb.Append(" --assetIndex ").Append(assetId);
        sb.Append(" --uuid ").Append(uuid);
        sb.Append(" --accessToken 0");
        sb.Append(" --userType legacy");
        sb.Append(" --versionType ").Append(versionType);
        return sb.ToString();
    }

    /// <summary>校验并拉起 Minecraft 进程，返回给状态栏的说明文字。</summary>
    public static string Launch(string ver, string user, string mem)
    {
        if (!File.Exists(McHelper.VersionJsonPath(ver)))
            return $"缺少 {ver}.json，请先到「版本列表」页下载该版本";

        var java = GetJava();
        if (!File.Exists(java))
            return "找不到 java.exe，请在「设置」页指定 Java 路径或检查 JAVA_HOME";

        var args = BuildArgs(ver, user, mem);
        if (string.IsNullOrEmpty(args))
            return "构建启动参数失败：classpath 或 version.json 有问题";

        Process.Start(new ProcessStartInfo
        {
            FileName = java,
            Arguments = args,
            WorkingDirectory = McHelper.McDir,
            UseShellExecute = false
        });

        return $"已启动 Minecraft（{ver} / {user} / -Xmx{mem} / {AppConfig.Src}）";
    }

    // ================= 资源检查 =================
    /// <summary>扫描指定版本的库 / client.jar / natives / assets，返回人读报告。</summary>
    public static string CheckResources(string ver)
    {
        var report = ScanMissing(ver);

        if (!report.HasVersionJson)
            return $"缺少 version.json：{McHelper.VersionJsonPath(ver)}\n请先到「版本列表」页下载 {ver}";

        var sb = new StringBuilder();
        foreach (var line in MissingLines(report))
            sb.AppendLine(line);

        if (sb.Length == 0)
            return $"资源检查通过：{report.LibTotal} 个库、client.jar、natives、{report.AssetTotal} 个 asset 全部就绪";

        var body = sb.ToString().TrimEnd();
        if (body.Length > 500)
            body = body[..500] + "\n…";

        return $"资源缺失（库 {report.LibMissing}/{report.LibTotal}，asset {report.AssetMissing}/{report.AssetTotal}）:\n" + body;
    }

    /// <summary>逐条列出缺失项（完全就绪时返回空序列）。</summary>
    public static IEnumerable<string> MissingLines(MissingReport r)
    {
        if (!r.HasVersionJson)
        {
            yield return "缺少 version.json";
            yield break;
        }

        if (r.LibMissing > 0)
            yield return $"缺少 {r.LibMissing} 个库（共 {r.LibTotal}）";

        if (!r.HasClientJar)
            yield return "缺少 client.jar";

        if (!r.HasNatives)
            yield return "缺少 natives（请到「版本列表」重新下载该版本）";

        if (!r.HasAssetIndex)
            yield return string.IsNullOrEmpty(r.AssetId)
                ? "缺少 assets index"
                : $"缺少 assets index：{r.AssetId}.json";
        else if (r.AssetMissing > 0)
            yield return $"缺少 {r.AssetMissing} 个 asset（共 {r.AssetTotal}）";
    }

    /// <summary>扫描指定版本缺失的 libraries / client.jar / assets index / assets objects。</summary>
    public static MissingReport ScanMissing(string ver)
    {
        var r = new MissingReport();
        var verJson = McHelper.VersionJsonPath(ver);
        if (!File.Exists(verJson))
            return r;

        r.HasVersionJson = true;

        using var doc = JsonDocument.Parse(File.ReadAllText(verJson));
        var root = doc.RootElement;

        if (root.TryGetProperty("libraries", out var libs))
        {
            foreach (var lib in libs.EnumerateArray())
            {
                if (!lib.TryGetProperty("downloads", out var dl) ||
                    !dl.TryGetProperty("artifact", out var art))
                    continue;

                var rel = art.GetProperty("path").GetString() ?? string.Empty;
                if (rel.Contains("natives-windows"))
                    continue;

                r.LibTotal++;
                if (!File.Exists(McHelper.LibraryPath(rel)))
                    r.LibMissing++;
            }
        }

        r.HasClientJar = File.Exists(McHelper.VersionJarPath(ver));

        var natives = McHelper.VersionNativesDir(ver);
        r.HasNatives = Directory.Exists(natives) && Directory.GetFileSystemEntries(natives).Length > 0;

        if (root.TryGetProperty("assetIndex", out var aIdx))
        {
            r.AssetId = aIdx.GetProperty("id").GetString() ?? string.Empty;
            var idxPath = Path.Combine(McHelper.McDir, "assets", "indexes", r.AssetId + ".json");
            r.HasAssetIndex = File.Exists(idxPath);

            if (r.HasAssetIndex)
            {
                using var idx = JsonDocument.Parse(File.ReadAllText(idxPath));
                foreach (var p in idx.RootElement.GetProperty("objects").EnumerateObject())
                {
                    var hash = p.Value.GetProperty("hash").GetString() ?? string.Empty;
                    if (hash.Length < 2)
                        continue;

                    r.AssetTotal++;
                    if (!File.Exists(Path.Combine(McHelper.McDir, "assets", "objects", hash[..2], hash)))
                        r.AssetMissing++;
                }
            }
        }

        return r;
    }

    // ================= 下载任务 =================
    /// <summary>收集指定版本所有缺失文件的下载任务（libraries / client.jar / assets）。</summary>
    public static List<(string url, string dest)> CollectTasks(string ver, bool bmcl)
    {
        var list = new List<(string url, string dest)>();

        var verJson = McHelper.VersionJsonPath(ver);
        if (!File.Exists(verJson))
            return list;

        using var doc = JsonDocument.Parse(File.ReadAllText(verJson));
        var root = doc.RootElement;

        // libraries（排除 natives-windows）
        if (root.TryGetProperty("libraries", out var libs))
        {
            foreach (var lib in libs.EnumerateArray())
            {
                if (!lib.TryGetProperty("downloads", out var dl) ||
                    !dl.TryGetProperty("artifact", out var art))
                    continue;

                var rel = art.GetProperty("path").GetString() ?? string.Empty;
                if (rel.Contains("natives-windows"))
                    continue;

                var dest = McHelper.LibraryPath(rel);
                if (File.Exists(dest))
                    continue;

                var url = art.TryGetProperty("url", out var u) ? u.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrEmpty(url))
                    url = "https://libraries.minecraft.net/" + rel;

                list.Add((McHelper.MapUrl(url, bmcl), dest));
            }
        }

        // client.jar
        var clientJar = McHelper.VersionJarPath(ver);
        if (!File.Exists(clientJar) &&
            root.TryGetProperty("downloads", out var dls) &&
            dls.TryGetProperty("client", out var client))
        {
            var url = client.GetProperty("url").GetString() ?? string.Empty;
            if (url.Length > 0)
                list.Add((McHelper.MapUrl(url, bmcl), clientJar));
        }

        // assets index + objects
        if (root.TryGetProperty("assetIndex", out var aIdx))
        {
            var assetId = aIdx.GetProperty("id").GetString() ?? string.Empty;
            var idxPath = Path.Combine(McHelper.McDir, "assets", "indexes", assetId + ".json");
            if (!File.Exists(idxPath))
            {
                var url = aIdx.GetProperty("url").GetString() ?? string.Empty;
                if (url.Length > 0)
                    list.Add((McHelper.MapUrl(url, bmcl), idxPath));
            }
            else
            {
                using var idx = JsonDocument.Parse(File.ReadAllText(idxPath));
                foreach (var p in idx.RootElement.GetProperty("objects").EnumerateObject())
                {
                    var hash = p.Value.GetProperty("hash").GetString() ?? string.Empty;
                    if (hash.Length < 2)
                        continue;

                    var dest = Path.Combine(McHelper.McDir, "assets", "objects", hash[..2], hash);
                    if (File.Exists(dest))
                        continue;

                    list.Add((McHelper.MapUrl($"https://resources.download.minecraft.net/{hash[..2]}/{hash}", bmcl), dest));
                }
            }
        }

        // 同一构件在 version.json 里可能重复出现，去重避免并发写同一文件冲突
        return list
            .GroupBy(t => t.dest, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    /// <summary>
    /// 两轮补缺：第 1 轮补 libraries / client.jar / assets index / objects；
    /// 若第 1 轮刚补上 assets index，第 2 轮再补 objects。有失败就不再重复扫描。
    /// </summary>
    /// <returns>(成功数, 实际执行的轮数)</returns>
    public static async Task<(int ok, int fail, int rounds)> DownloadMissingAsync(
        string ver,
        bool bmcl,
        Action<string>? status = null,
        Action<double>? progress = null)
    {
        var ok = 0;
        var fail = 0;
        var rounds = 0;

        for (var round = 1; round <= 2; round++)
        {
            var tasks = await Task.Run(() => CollectTasks(ver, bmcl)).ConfigureAwait(false);
            if (tasks.Count == 0)
                break;

            rounds++;
            var total = tasks.Count;
            status?.Invoke($"待下载 {total} 个，16 并发...");

            var (o, f) = await McHelper.DownloadAllAsync(tasks, (done, curOk, curFail) =>
            {
                progress?.Invoke(done * 100.0 / total);
                status?.Invoke($"下载中 {done}/{total}（成功 {curOk} 失败 {curFail}）");
            }).ConfigureAwait(false);

            ok += o;
            fail += f;

            // 有失败就不再重复扫描，避免同一批失败被重复计数
            if (f > 0)
                break;
        }

        return (ok, fail, rounds);
    }
}
