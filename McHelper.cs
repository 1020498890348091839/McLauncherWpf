using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace McLauncherWpf;

/// <summary>
/// 启动器公共部分：游戏目录、清单地址、镜像映射、离线 UUID、并发下载。
/// </summary>
internal static class McHelper
{
    /// <summary>默认游戏目录（设置页可改，启动时从 config.json 恢复）。</summary>
    public const string DefaultMcDir = @"D:\McLauncherTest\.minecraft";

    public const string ManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    public const string BmclManifestUrl = "https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json";
    public const string DefaultVersion = "1.21.4";

    /// <summary>当前游戏目录。必须是属性而不是 const，设置页才能改。</summary>
    public static string McDir { get; set; } = DefaultMcDir;

    /// <summary>
    /// 本机标识（服务端 /verify 用）：机器名 + 用户名的 SHA256 前 32 位 hex。
    /// 不含硬件序列号等隐私信息，同一台机器同一用户恒定。
    /// </summary>
    public static string MachineId
    {
        get
        {
            if (_machineId is not null)
                return _machineId;

            try
            {
                var raw = Environment.MachineName + "/" + Environment.UserName;
                var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
                _machineId = Convert.ToHexString(hash)[..32].ToLowerInvariant();
            }
            catch
            {
                _machineId = "unknown";
            }

            return _machineId;
        }
    }

    private static string? _machineId;

    /// <summary>默认并发度（配置缺省时使用）。</summary>
    public const int DefaultConcurrency = 16;

    /// <summary>
    /// 当前生效的下载并发：读 config.json 的 downloadConcurrency，
    /// 赞助前最多 8，赞助后最高 32。
    /// </summary>
    public static int EffectiveConcurrency =>
        Math.Clamp(AppConfig.DownloadConcurrency, 1, AppConfig.MaxConcurrency);

    /// <summary>
    /// 全局共享 HttpClient，避免频繁建连。
    /// 必须带 User-Agent：BMCLAPI 的 302 会按 UA 选择镜像，无 UA 会跳到返回 403 的镜像。
    /// </summary>
    public static readonly HttpClient Http = CreateClient();

    /// <summary>
    /// 自建服务端 API 专用客户端：10 秒超时 + 同样带 User-Agent；
    /// 用于激活码 /verify 与更新检查 /latest，失败快速回退。
    /// </summary>
    public static readonly HttpClient Http10 = CreateClient10();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("McLauncher/1.0 (Windows; .NET)");
        return c;
    }

    private static HttpClient CreateClient10()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("McLauncher/1.0 (Windows; .NET)");
        return c;
    }

    // ===== 路径 =====
    public static string VersionJsonPath(string ver) => Path.Combine(McDir, "versions", ver, ver + ".json");

    public static string VersionJarPath(string ver) => Path.Combine(McDir, "versions", ver, ver + ".jar");

    public static string VersionNativesDir(string ver) => Path.Combine(McDir, "versions", ver, "natives");

    public static string LibraryPath(string relativePath) =>
        Path.Combine(McDir, "libraries", relativePath.Replace('/', Path.DirectorySeparatorChar));

    // ===== 镜像映射 =====
    /// <summary>
    /// 把 Mojang 各下载域映射到 BMCLAPI（仅在选用 BMCLAPI 时生效）。
    /// 注意 assets 与 libraries 在 BMCLAPI 上有独立前缀，不能只换域名：
    ///   resources.download.minecraft.net/{a}/{hash} → bmclapi2.bangbang93.com/assets/{a}/{hash}
    ///   libraries.minecraft.net/{path}             → bmclapi2.bangbang93.com/maven/{path}
    /// </summary>
    public static string MapUrl(string url, bool bmcl)
    {
        if (!bmcl || string.IsNullOrEmpty(url))
            return url;

        const string mirror = "bmclapi2.bangbang93.com";

        const string resHost = "resources.download.minecraft.net";
        var resIndex = url.IndexOf(resHost, StringComparison.OrdinalIgnoreCase);
        if (resIndex >= 0)
        {
            var tail = url[(resIndex + resHost.Length)..].TrimStart('/');
            return $"https://{mirror}/assets/{tail}";
        }

        const string libHost = "libraries.minecraft.net";
        var libIndex = url.IndexOf(libHost, StringComparison.OrdinalIgnoreCase);
        if (libIndex >= 0)
        {
            var tail = url[(libIndex + libHost.Length)..].TrimStart('/');
            return $"https://{mirror}/maven/{tail}";
        }

        return url
            .Replace("piston-meta.mojang.com", mirror)
            .Replace("piston-data.mojang.com", mirror)
            .Replace("launchermeta.mojang.com", mirror);
    }

    // ===== 离线 UUID（version 3 / IETF variant）=====
    public static string OfflineUuid(string name)
    {
        var md5 = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        md5[6] = (byte)((md5[6] & 0x0F) | 0x30); // version 3
        md5[8] = (byte)((md5[8] & 0x3F) | 0x80); // IETF variant
        return Convert.ToHexString(md5).ToLowerInvariant();
    }

    // ===== 下载 =====
    /// <summary>
    /// .NET 11 中 HttpContent.CopyTo(Stream) 的旧重载不可用，
    /// 统一改用 ReadAsStream() + Stream.CopyTo(Stream)。
    /// </summary>
    public static void DownloadFile(string url, string dest)
    {
        using var resp = Http.GetAsync(url).GetAwaiter().GetResult();
        resp.EnsureSuccessStatusCode();
        using var src = resp.Content.ReadAsStream();
        using var fs = File.Create(dest);
        src.CopyTo(fs);
    }

    /// <summary>异步下载单个文件，流式写盘（不整包进内存）。</summary>
    public static Task DownloadFileAsync(string url, string dest) =>
        DownloadFileAsync(url, dest, null, CancellationToken.None);

    /// <summary>带令牌桶限速的异步下载；limiter 为 null 时不限速。</summary>
    private static async Task DownloadFileAsync(
        string url,
        string dest,
        RateLimiter? limiter,
        CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var fs = File.Create(dest);

        if (limiter is null)
        {
            await src.CopyToAsync(fs, 81920, ct).ConfigureAwait(false);
            return;
        }

        // 分块下载：每块先按令牌桶扣量，不足则等待，实现整体限速
        var buf = new byte[81920];
        int read;
        while ((read = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            await limiter.ConsumeAsync(read, ct).ConfigureAwait(false);
            await fs.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 简单令牌桶限速：每秒补充 limitKB*1024 字节（最多攒 1 秒的量），
    /// 下载块按大小消耗，不足则 sleep 到补足。
    /// </summary>
    private sealed class RateLimiter
    {
        private readonly long _bps;
        private readonly long _capacity;
        private long _tokens;
        private long _lastTick = Environment.TickCount64;
        private readonly object _gate = new();

        public RateLimiter(int limitKB)
        {
            _bps = Math.Max(1, limitKB) * 1024L;
            _capacity = _bps;
            _tokens = _capacity;
        }

        public async Task ConsumeAsync(int bytes, CancellationToken ct)
        {
            if (_bps <= 0)
                return;

            while (true)
            {
                int waitMs;
                lock (_gate)
                {
                    var now = Environment.TickCount64;
                    var elapsedMs = now - _lastTick;
                    _lastTick = now;
                    _tokens = Math.Min(_capacity, _tokens + elapsedMs * _bps / 1000);

                    if (_tokens >= bytes)
                    {
                        _tokens -= bytes;
                        return;
                    }

                    var deficit = bytes - _tokens;
                    waitMs = Math.Max(20, (int)(deficit * 1000 / _bps));
                }

                await Task.Delay(waitMs, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 批量并发下载：并发度读配置（赞助前上限 8），限速 KB/s > 0 时启用令牌桶。
    /// 每 <paramref name="every"/> 个文件（以及最后一个）回调一次进度。
    /// 回调可能在线程池线程触发，调用方负责切换到 UI 线程。
    /// </summary>
    /// <returns>(成功数, 失败数)</returns>
    public static async Task<(int ok, int fail)> DownloadAllAsync(
        IReadOnlyList<(string url, string dest)> tasks,
        Action<int, int, int>? onProgress = null,
        int every = 10)
    {
        var total = tasks.Count;
        if (total == 0)
            return (0, 0);

        int ok = 0, fail = 0, done = 0;
        var conc = EffectiveConcurrency;
        var limiter = AppConfig.DownloadLimitKB > 0
            ? new RateLimiter(AppConfig.DownloadLimitKB)
            : null;
        using var sem = new SemaphoreSlim(conc);
        var workers = new List<Task>(total);

        foreach (var (url, dest) in tasks)
        {
            await sem.WaitAsync().ConfigureAwait(false);
            workers.Add(Task.Run(async () =>
            {
                try
                {
                    var dir = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);

                    await DownloadFileAsync(url, dest, limiter, CancellationToken.None).ConfigureAwait(false);
                    Interlocked.Increment(ref ok);
                }
                catch
                {
                    Interlocked.Increment(ref fail);
                }
                finally
                {
                    sem.Release();
                    var current = Interlocked.Increment(ref done);
                    if (current % every == 0 || current == total)
                        onProgress?.Invoke(current, Volatile.Read(ref ok), Volatile.Read(ref fail));
                }
            }));
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
        return (ok, fail);
    }
}
