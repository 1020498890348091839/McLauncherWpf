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

    /// <summary>并发度。</summary>
    public const int Concurrency = 16;

    /// <summary>
    /// 全局共享 HttpClient，避免频繁建连。
    /// 必须带 User-Agent：BMCLAPI 的 302 会按 UA 选择镜像，无 UA 会跳到返回 403 的镜像。
    /// </summary>
    public static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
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
    public static async Task DownloadFileAsync(string url, string dest)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        using var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var fs = File.Create(dest);
        await src.CopyToAsync(fs, 81920).ConfigureAwait(false);
    }

    /// <summary>
    /// 16 并发批量下载。每 <paramref name="every"/> 个文件（以及最后一个）回调一次进度。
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
        using var sem = new SemaphoreSlim(Concurrency);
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

                    await DownloadFileAsync(url, dest).ConfigureAwait(false);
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
