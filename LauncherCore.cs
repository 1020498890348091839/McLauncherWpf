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
/// 启动器核心逻辑：Java / classpath / 启动参数（含正版会话与日志重定向）、
/// 资源检查、缺失扫描与并发补全。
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

    public static string BuildArgs(string ver, string user, string mem, McSession? session = null)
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

        // 正版：档案 id / 名 / token 来自会话；离线：MD5 OfflinePlayer UUID + 固定 token
        var uuid = session != null ? session.Uuid : McHelper.OfflineUuid(user);
        var name = session != null && !string.IsNullOrEmpty(session.Name) ? session.Name : user;
        var userType = session != null ? "msa" : "legacy";

        var sb = new StringBuilder();
        sb.Append("-Xmx").Append(mem).Append(" -Xms512M");

        // Yggdrasil：注入 authlib-injector（位置在 -Xms 之后、-Djava.library.path 之前）
        if (AppConfig.ActiveIsYgg)
        {
            var api = AppConfig.Active.YggAuthserver;
            var jar = Yggdrasil.InjectorJarPath;
            if (!string.IsNullOrWhiteSpace(api) && File.Exists(jar))
                sb.Append(" -javaagent:\"").Append(jar).Append("\"=").Append(api);
        }

        // 额外 JVM 参数：进 -cp 之前
        if (!string.IsNullOrWhiteSpace(AppConfig.JvmExtra))
            sb.Append(' ').Append(AppConfig.JvmExtra.Trim());

        sb.Append(" -Djava.library.path=\"").Append(natives).Append('"');
        sb.Append(" -cp \"").Append(classpath).Append('"');
        sb.Append(' ').Append(mainClass);
        sb.Append(" --username \"").Append(name).Append('"');
        sb.Append(" --version \"").Append(ver).Append('"');
        sb.Append(" --gameDir \"").Append(mcDir).Append('"');
        sb.Append(" --assetsDir \"").Append(assetsDir).Append('"');
        sb.Append(" --assetIndex ").Append(assetId);
        sb.Append(" --uuid ").Append(uuid);

        if (session != null)
        {
            // Yggdrasil 尚未登录时 token 为空，用 0 占位（外置登录靠 authlib-injector 注入）
            var token = string.IsNullOrWhiteSpace(session.McToken) ? "0" : session.McToken;
            sb.Append(" --accessToken ").Append(token);
            sb.Append(" --userType msa");
            sb.Append(" --userProperties {}");
        }
        else
        {
            sb.Append(" --accessToken 0");
            sb.Append(" --userType legacy");
        }

        sb.Append(" --versionType ").Append(versionType);

        // 额外游戏参数：mainClass 之后（标准游戏参数末尾）
        if (!string.IsNullOrWhiteSpace(AppConfig.GameExtra))
            sb.Append(' ').Append(AppConfig.GameExtra.Trim());

        return sb.ToString();
    }

    /// <summary>
    /// 开发者工具：当前配置档的完整启动命令行预览（java + 参数），
    /// accessToken 一律打码。
    /// </summary>
    public static string PreviewArgs()
    {
        McSession? session = null;
        var p = AppConfig.Active;

        if (AppConfig.ActiveIsMsa)
        {
            session = new McSession
            {
                McToken = p.AccessToken,
                Uuid = p.Uuid,
                Name = string.IsNullOrWhiteSpace(AppConfig.MsaName) ? p.User : AppConfig.MsaName,
                Expires = p.Expires
            };
        }
        else if (AppConfig.ActiveIsYgg)
        {
            var yggName = !string.IsNullOrWhiteSpace(p.YggUser) ? p.YggUser : p.User;
            session = new McSession
            {
                McToken = p.YggAccessToken,
                Uuid = !string.IsNullOrWhiteSpace(p.YggUuid) ? p.YggUuid : McHelper.OfflineUuid(yggName),
                Name = yggName
            };
        }

        var args = BuildArgs(AppConfig.Ver, AppConfig.User, AppConfig.Mem, session);
        if (string.IsNullOrEmpty(args))
            return "(构建失败：version.json 或 classpath 有问题)";

        return GetJava() + " " + MaskArgs(args);
    }

    /// <summary>
    /// 校验并拉起 Minecraft 进程，stdout/stderr 重定向到 logs/launcher-*.log，
    /// 每行日志经 <paramref name="onOutput"/> 回传给状态栏（可为 null）。
    /// 正版模式先确保 token 可用（过期自动续期），失败抛 <see cref="AuthException"/>。
    /// </summary>
    public static async Task<string> LaunchAsync(
        string ver,
        string user,
        string mem,
        Action<string>? onOutput = null)
    {
        if (!File.Exists(McHelper.VersionJsonPath(ver)))
            return $"缺少 {ver}.json，请先到「版本列表」页下载该版本";

        var java = GetJava();
        if (!File.Exists(java))
            return "找不到 java.exe，请在「设置」页指定 Java 路径或检查 JAVA_HOME";

        // 正版：token 过期则用 refresh_token 静默续期；未登录 / 续期失败抛 AuthException
        // 第三方（Yggdrasil）：直接用配置档里的外置会话，启动靠 authlib-injector 注入
        McSession? session = null;
        if (AppConfig.ActiveIsMsa)
            session = await Auth.EnsureSessionAsync(onOutput, CancellationToken.None).ConfigureAwait(false);
        else if (AppConfig.ActiveIsYgg)
        {
            var yp = AppConfig.Active;
            var yggName = !string.IsNullOrWhiteSpace(yp.YggUser) ? yp.YggUser : user;
            session = new McSession
            {
                McToken = yp.YggAccessToken,
                Uuid = !string.IsNullOrWhiteSpace(yp.YggUuid)
                    ? yp.YggUuid
                    : McHelper.OfflineUuid(yggName),
                Name = yggName
            };
        }

        var args = BuildArgs(ver, user, mem, session);
        if (string.IsNullOrEmpty(args))
            return "构建启动参数失败：classpath 或 version.json 有问题";

        // Yggdrasil：authlib-injector 缺失时明确提示（未注入则进不了外置服务器）
        string? yggWarn = null;
        if (AppConfig.ActiveIsYgg)
        {
            if (string.IsNullOrWhiteSpace(AppConfig.Active.YggAuthserver))
                yggWarn = "未填写 Yggdrasil 服务端地址，未注入 authlib-injector";
            else if (!File.Exists(Yggdrasil.InjectorJarPath))
                yggWarn = $"authlib-injector.jar 缺失（应位于 {Yggdrasil.InjectorJarPath}），本次未注入";
        }

        RememberSecrets(session);

        var logPath = OpenLogFile();
        WriteLog($"=== 启动 {ver} / {user} / -Xmx{mem} ===");
        WriteLog("java: " + java);
        WriteLog("args: " + MaskArgs(args));
        if (yggWarn is not null)
            WriteLog("warn: " + yggWarn);

        Process proc;
        try
        {
            proc = Process.Start(new ProcessStartInfo
            {
                FileName = java,
                Arguments = args,
                WorkingDirectory = McHelper.McDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }) ?? throw new InvalidOperationException("Process.Start 返回 null");
        }
        catch (Exception ex)
        {
            return "启动进程失败: " + ex.Message;
        }

        HookGameLog(proc, onOutput);

        var mode = AppConfig.ActiveIsYgg ? "第三方"
            : session != null ? "正版"
            : "离线";
        var msg = $"已启动 Minecraft（{mode} / {session?.Name ?? user} / -Xmx{mem} / {AppConfig.Src}）\n日志：{logPath}";

        if (yggWarn is not null)
            msg += "\n" + yggWarn;

        // Java 版本提示（仅提示不强制）
        var ver121 = JavaScan.VersionHint(ver, JavaScan.ProbeVersion(java));
        if (!string.IsNullOrEmpty(ver121))
            msg += "\n" + ver121;

        return msg;
    }

    // ================= 启动日志 =================
    private static readonly object LogGate = new();
    private static StreamWriter? _logWriter;

    /// <summary>已启动的进程列表（防止重定向读取期间被 GC 回收）。</summary>
    private static readonly List<Process> Launched = new();

    private static string OpenLogFile()
    {
        var dir = Path.Combine(McHelper.McDir, "logs");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"launcher-{DateTime.Now:yyyyMMdd-HHmmss}.log");

        lock (LogGate)
        {
            try
            {
                _logWriter?.Dispose();
            }
            catch
            {
                /* 旧日志句柄关闭失败不阻断 */
            }

            try
            {
                var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
                _logWriter = new StreamWriter(fs, Encoding.UTF8) { AutoFlush = true };
            }
            catch
            {
                _logWriter = null; // 日志写不进去也不影响启动
            }
        }

        return path;
    }

    private static void WriteLog(string line)
    {
        line = Scrub(line);
        lock (LogGate)
        {
            try
            {
                _logWriter?.WriteLine($"[{DateTime.Now:HH:mm:ss}] {line}");
            }
            catch
            {
                /* 日志失败不影响游戏 */
            }
        }
    }

    // ================= 敏感值清洗 =================
    /// <summary>本次启动需要在日志 / 状态栏里抹掉的完整 token 列表。</summary>
    private static readonly List<string> ScrubList = new();

    /// <summary>登记本次启动涉及的 token（游戏进程输出可能回显它们，如 Realms 报错）。</summary>
    private static void RememberSecrets(McSession? session)
    {
        void Add(string? s)
        {
            if (!string.IsNullOrWhiteSpace(s) && s!.Length > 4 && !ScrubList.Contains(s))
                ScrubList.Add(s);
        }

        Add(session?.McToken);
        Add(AppConfig.MsaAccessToken);
        Add(AppConfig.MsaRefreshToken);
        Add(AppConfig.Active.AccessToken);
        Add(AppConfig.Active.RefreshToken);
        Add(AppConfig.Active.YggAccessToken);
        Add(AppConfig.Active.YggClientToken);
    }

    /// <summary>把行内出现的完整 token 替换为打码形式（前4后4）。</summary>
    private static string Scrub(string line)
    {
        if (ScrubList.Count == 0 || line.Length == 0)
            return line;

        foreach (var s in ScrubList)
        {
            if (line.Contains(s, StringComparison.Ordinal))
                line = line.Replace(s, Secret.Mask(s));
        }

        return line;
    }

    /// <summary>把命令行 / 日志行里的 --accessToken 值打码（保留前4后4），杜绝完整 token 落盘。</summary>
    private static string MaskArgs(string args)
    {
        const string marker = "--accessToken ";
        var idx = args.IndexOf(marker, StringComparison.Ordinal);
        if (idx < 0)
            return args;

        var start = idx + marker.Length;
        var end = args.IndexOf(' ', start);
        var token = end < 0 ? args[start..] : args[start..end];
        var masked = Secret.Mask(token);

        return end < 0
            ? args[..start] + masked
            : args[..start] + masked + args[end..];
    }

    private static void HookGameLog(Process p, Action<string>? onOutput)
    {
        void Handle(string? line)
        {
            if (line is null)
                return;
            var safe = Scrub(MaskArgs(line));
            WriteLog(safe);
            try
            {
                onOutput?.Invoke(safe);
            }
            catch
            {
                /* 回调失败不影响游戏输出读取 */
            }
        }

        p.OutputDataReceived += (_, e) => Handle(e.Data);
        p.ErrorDataReceived += (_, e) => Handle(e.Data);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        lock (Launched)
            Launched.Add(p);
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
            status?.Invoke($"待下载 {total} 个，{McHelper.EffectiveConcurrency} 并发...");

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
