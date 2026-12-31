using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace McLauncherWpf;

/// <summary>
/// 自动更新检查：请求 GitHub releases/latest 拿最新 tag，与程序集版本比较。
/// 只提示 + 打开浏览器，不下载不安装；任何失败静默（返回 error 供按钮场景展示）。
/// </summary>
public static class UpdateCheck
{
    public const string RepoUrl = "https://github.com/1020498890348091839/McLauncherWpf";

    private const string ApiUrl =
        "https://api.github.com/repos/1020498890348091839/McLauncherWpf/releases/latest";

    /// <summary>最近一次检查到的最新 tag。</summary>
    public static string LatestTag = string.Empty;

    /// <summary>是否存在新版本（启动时异步刷新）。</summary>
    public static bool HasUpdate;

    public static bool Checked;

    public static string LastError = string.Empty;

    /// <summary>最近一次检查的说明（如「服务端失败已回退 GitHub」），供状态栏 / dev 面板展示。</summary>
    public static string Note = string.Empty;

    /// <summary>最新版本下载 / releases 地址（服务端 url 优先，否则 GitHub releases）。</summary>
    public static string LatestUrl = RepoUrl + "/releases";

    /// <summary>
    /// 当前程序版本（x.y.z）。优先读 AssemblyInformationalVersion（由 csproj &lt;Version&gt; 生成），
    /// 没有时退回 AssemblyVersion（Major.Minor.Build），再没有则视为 1.0.0。
    /// </summary>
    public static string CurrentVersion
    {
        get
        {
            var asm = typeof(UpdateCheck).Assembly;

            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                // 去掉 "+commit" 构建元数据，只保留 x.y.z（预发布后缀由 IsNewer 统一忽略）
                var ver = info.Split('+')[0].Trim();
                if (ver.Length > 0)
                    return ver;
            }

            var v = asm.GetName().Version;
            return v is null ? "1.0.0" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
    }

    /// <summary>
    /// 检查更新。apiBaseUrl 非空时先 GET {api}/latest → {tag,url}，
    /// 失败（网络 / 非 2xx / 非法 JSON）回退 GitHub releases/latest。
    /// 网络 / 解析失败不抛异常，error 字段带原因，Note 记录回退情况。
    /// </summary>
    public static async Task<(bool hasUpdate, string tag, string error)> CheckAsync()
    {
        Note = string.Empty;

        var api = (AppConfig.ApiBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (api.Length > 0)
        {
            try
            {
                using var resp = await McHelper.Http10.GetAsync(api + "/latest").ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(body);
                    var tag = doc.RootElement.TryGetProperty("tag", out var t)
                        ? t.GetString() ?? string.Empty
                        : string.Empty;
                    var url = doc.RootElement.TryGetProperty("url", out var u) &&
                              u.ValueKind == JsonValueKind.String
                        ? u.GetString() ?? string.Empty
                        : string.Empty;

                    if (tag.Length > 0)
                    {
                        Checked = true;
                        LatestTag = tag;
                        HasUpdate = IsNewer(tag, CurrentVersion);
                        LatestUrl = url.Length > 0 ? url : RepoUrl + "/releases";
                        LastError = string.Empty;
                        Note = "来源：自建服务端 /latest";
                        return (HasUpdate, tag, string.Empty);
                    }

                    Note = "服务端 /latest 缺少 tag，回退 GitHub";
                }
                else
                {
                    Note = $"服务端 /latest HTTP {(int)resp.StatusCode}，回退 GitHub";
                }
            }
            catch (OperationCanceledException)
            {
                Note = "服务端 /latest 超时，回退 GitHub";
            }
            catch (Exception ex)
            {
                Note = "服务端 /latest 失败（" + ex.Message + "），回退 GitHub";
            }
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");

            using var resp = await McHelper.Http.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                Checked = true;
                LastError = $"HTTP {(int)resp.StatusCode}";
                return (false, string.Empty, LastError);
            }

            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var tag = doc.RootElement.TryGetProperty("tag_name", out var t)
                ? t.GetString() ?? string.Empty
                : string.Empty;

            var hasUpdate = IsNewer(tag, CurrentVersion);

            Checked = true;
            LatestTag = tag;
            HasUpdate = hasUpdate;
            LatestUrl = RepoUrl + "/releases";
            LastError = string.Empty;
            if (Note.Length > 0)
                Note += "；";
            Note += "来源：GitHub";
            return (hasUpdate, tag, string.Empty);
        }
        catch (Exception ex)
        {
            Checked = true;
            LastError = ex.Message;
            return (false, string.Empty, ex.Message);
        }
    }

    /// <summary>用系统浏览器打开最新版本页面（服务端 url 优先，只提示，不自动安装）。</summary>
    public static void OpenReleases()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = string.IsNullOrWhiteSpace(LatestUrl)
                    ? RepoUrl + "/releases"
                    : LatestUrl,
                UseShellExecute = true
            });
        }
        catch
        {
            /* 打不开浏览器不阻断 */
        }
    }

    /// <summary>tag 比当前版本新才提示（忽略 v 前缀与预发布后缀）。</summary>
    private static bool IsNewer(string tag, string current)
    {
        var a = ParseVer(tag);
        var b = ParseVer(current);
        if (a.Length == 0 || b.Length == 0)
            return false;

        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            if (x != y)
                return x > y;
        }

        return false;
    }

    private static int[] ParseVer(string s)
    {
        if (string.IsNullOrWhiteSpace(s))
            return Array.Empty<int>();

        s = s.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
            s = s[1..];

        var nums = new List<int>();
        foreach (var part in s.Split('.', '-', '+', '_'))
        {
            if (int.TryParse(part, out var n))
                nums.Add(n);
            else
                break;
        }

        return nums.ToArray();
    }
}
