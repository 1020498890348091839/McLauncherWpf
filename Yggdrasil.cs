using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace McLauncherWpf;

/// <summary>一次 Yggdrasil 登录 / 刷新的结果。</summary>
public sealed class YggResult
{
    public string AccessToken = string.Empty;
    public string ClientToken = string.Empty;

    /// <summary>selectedProfile.id（去横线小写）。</summary>
    public string Uuid = string.Empty;

    /// <summary>selectedProfile.name。</summary>
    public string Name = string.Empty;
}

/// <summary>
/// Yggdrasil 外置登录（LittleSkin 等第三方皮肤站）：
/// authenticate / refresh / validate 请求、域名自动补全与 API 地址探测、
/// authlib-injector.jar 首次自动下载。
/// 错误统一按 Yggdrasil 格式解析（error / errorMessage / cause）。
/// </summary>
public static class Yggdrasil
{
    /// <summary>LittleSkin 预设 authserver 地址。</summary>
    public const string LittleSkinPreset = "https://littleskin.cn/api/yggdrasil";

    /// <summary>authlib-injector 最新版本页（跟随重定向定位 jar 下载地址）。</summary>
    public const string InjectorLatestUrl =
        "https://github.com/yushijinhun/authlib-injector/releases/latest";

    /// <summary>authlib-injector.jar 落盘位置（.minecraft/libraries/authlib-injector/）。</summary>
    public static string InjectorJarPath =>
        Path.Combine(McHelper.McDir, "libraries", "authlib-injector", "authlib-injector.jar");

    // ================= 地址规范化 =================
    /// <summary>
    /// 把用户输入规范化为 authserver API 地址：
    /// · 无协议补 https://；已带路径（如 /api/yggdrasil）直接使用（去掉 /authserver 后缀）；
    /// · 只有域名时请求该域，看 X-Authlib-Injector-API-Location 响应头：
    ///   有则用它拼出 API 地址，没有则回落 https://域名/api/yggdrasil。
    /// </summary>
    public static async Task<string> ResolveServerAsync(
        string input, Action<string>? status = null, CancellationToken ct = default)
    {
        var s = (input ?? string.Empty).Trim().TrimEnd('/');
        if (s.Length == 0)
            return string.Empty;

        if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            s = "https://" + s;

        Uri uri;
        try
        {
            uri = new Uri(s);
        }
        catch (UriFormatException)
        {
            return s; // 交由后续请求报错，不在这里拦
        }

        // 带路径 = 已经是 API 地址（含 /api/yggdrasil、/authserver 等）
        var path = uri.AbsolutePath.Trim('/');
        if (path.Length > 0)
        {
            if (s.EndsWith("/authserver", StringComparison.OrdinalIgnoreCase))
                s = s[..^"/authserver".Length];
            return s.TrimEnd('/');
        }

        // 纯域名 / IP：探测 authlib-injector 的 API 地址头
        status?.Invoke("探测 authlib-injector API 地址...");
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));

            using var req = new HttpRequestMessage(HttpMethod.Get, s + "/");
            using var resp = await McHelper.Http
                .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);

            if (resp.Headers.TryGetValues("X-Authlib-Injector-API-Location", out var vals))
            {
                var loc = vals.FirstOrDefault()?.Trim();
                if (!string.IsNullOrEmpty(loc) &&
                    Uri.TryCreate(new Uri(s + "/"), loc, out var abs))
                {
                    return abs.ToString().TrimEnd('/');
                }
            }
        }
        catch (OperationCanceledException)
        {
            /* 探测超时按默认路径 */
        }
        catch
        {
            /* 探测失败按默认路径 */
        }

        return s + "/api/yggdrasil";
    }

    // ================= authenticate / refresh / validate =================
    /// <summary>POST {authserver}/authserver/authenticate，返回令牌与所选档案。</summary>
    public static async Task<YggResult> AuthenticateAsync(
        string authserver, string username, string password,
        Action<string>? status = null, CancellationToken ct = default)
    {
        status?.Invoke("Yggdrasil 登录中...");

        var url = $"{authserver.TrimEnd('/')}/authserver/authenticate";

        // 标准 Yggdrasil 的 agent.version 是字符串 "1"；LittleSkin 等服务端校验为数字 1，
        // 遇到 agent.version 的 schema 报错时用数字版本重试一次，兼顾两类服务端。
        try
        {
            var payload = AgentPayload(username, password, numericAgentVersion: false);
            using var doc = await PostAsync(url, payload, "Yggdrasil 登录", ct).ConfigureAwait(false);
            return ParseSession(doc.RootElement, "Yggdrasil 登录");
        }
        catch (AuthException ex) when (
            ex.Message.Contains("agent.version", StringComparison.OrdinalIgnoreCase))
        {
            var payload = AgentPayload(username, password, numericAgentVersion: true);
            using var doc = await PostAsync(url, payload, "Yggdrasil 登录", ct).ConfigureAwait(false);
            return ParseSession(doc.RootElement, "Yggdrasil 登录");
        }
    }

    private static Dictionary<string, object> AgentPayload(
        string username, string password, bool numericAgentVersion) => new()
    {
        ["agent"] = new Dictionary<string, object>
        {
            ["name"] = "Minecraft",
            ["version"] = numericAgentVersion ? 1 : "1"
        },
        ["username"] = username,
        ["password"] = password,
        ["requestUser"] = true
    };

    /// <summary>POST {authserver}/authserver/refresh，用 accessToken 换新令牌。</summary>
    public static async Task<YggResult> RefreshAsync(
        string authserver, string accessToken, string clientToken,
        Action<string>? status = null, CancellationToken ct = default)
    {
        status?.Invoke("Yggdrasil 令牌续期...");

        var payload = new Dictionary<string, object>
        {
            ["accessToken"] = accessToken,
            ["requestUser"] = true
        };
        if (!string.IsNullOrWhiteSpace(clientToken))
            payload["clientToken"] = clientToken;

        using var doc = await PostAsync(
            $"{authserver.TrimEnd('/')}/authserver/refresh", payload, "Yggdrasil 令牌续期", ct)
            .ConfigureAwait(false);

        return ParseSession(doc.RootElement, "Yggdrasil 令牌续期");
    }

    /// <summary>
    /// POST {authserver}/authserver/validate：204 = 有效，403 = 无效。
    /// 网络错误抛 <see cref="AuthException"/>。
    /// </summary>
    public static async Task<bool> ValidateAsync(
        string authserver, string accessToken, string clientToken,
        CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object> { ["accessToken"] = accessToken };
        if (!string.IsNullOrWhiteSpace(clientToken))
            payload["clientToken"] = clientToken;

        using var content = new StringContent(
            JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        HttpResponseMessage resp;
        try
        {
            resp = await McHelper.Http
                .PostAsync($"{authserver.TrimEnd('/')}/authserver/validate", content, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AuthException("Yggdrasil validate", "网络错误：" + ex.Message);
        }

        using (resp)
        {
            if (resp.StatusCode == HttpStatusCode.NoContent ||
                resp.StatusCode == HttpStatusCode.OK)
                return true;

            if (resp.StatusCode == HttpStatusCode.Forbidden ||
                resp.StatusCode == HttpStatusCode.Unauthorized)
                return false;

            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new AuthException("Yggdrasil validate",
                $"HTTP {(int)resp.StatusCode}：{Trim(body)}");
        }
    }

    // ================= authlib-injector.jar =================
    /// <summary>
    /// 确保 authlib-injector.jar 存在：缺失时从 GitHub releases/latest 下载
    /// （跟随重定向定位 tag → jar 资源）。失败抛 <see cref="AuthException"/>，
    /// 提示手动放置路径。
    /// </summary>
    public static async Task<string> EnsureInjectorAsync(
        Action<string>? status = null, CancellationToken ct = default)
    {
        var jar = InjectorJarPath;
        try
        {
            if (File.Exists(jar) && new FileInfo(jar).Length > 0)
                return jar;
        }
        catch
        {
            /* 读不到文件信息就当缺失 */
        }

        status?.Invoke("下载 authlib-injector...");
        var dir = Path.GetDirectoryName(jar);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var url = InjectorLatestUrl;
        string? tag = null;
        try
        {
            // releases/latest 会 302 到 releases/tag/{tag}，用最终地址拿 tag
            using var head = await McHelper.Http
                .GetAsync(InjectorLatestUrl, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

            var final = head.RequestMessage?.RequestUri;
            var tagPath = "/releases/tag/";
            if (final is not null && final.AbsolutePath.Contains(tagPath, StringComparison.Ordinal))
            {
                var t = final.AbsolutePath[(final.AbsolutePath.IndexOf(tagPath, StringComparison.Ordinal) + tagPath.Length)..];
                if (t.Length > 0)
                    tag = t;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            /* 拿不到 tag 就用 latest 地址试 */
        }

        if (tag is not null)
        {
            // 资源文件名带版本号（authlib-injector-1.2.8.jar），从 expanded_assets 页解析真实链接
            try
            {
                var assets = await McHelper.Http
                    .GetStringAsync($"https://github.com/yushijinhun/authlib-injector/releases/expanded_assets/{tag}", ct)
                    .ConfigureAwait(false);

                var m = Regex.Match(assets,
                    $"href=\"(/yushijinhun/authlib-injector/releases/download/{Regex.Escape(tag)}/[^\"]*?\\.jar)\"");
                if (m.Success)
                    url = "https://github.com" + m.Groups[1].Value;
                else
                    url = $"https://github.com/yushijinhun/authlib-injector/releases/download/{tag}/authlib-injector.jar";
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                url = $"https://github.com/yushijinhun/authlib-injector/releases/download/{tag}/authlib-injector.jar";
            }
        }

        var tmp = jar + ".tmp";
        try
        {
            using var resp = await McHelper.Http
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
                throw new AuthException("authlib-injector 下载", $"HTTP {(int)resp.StatusCode}（{url}）");

            using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            using (var fs = File.Create(tmp))
            {
                await src.CopyToAsync(fs, 81920, ct).ConfigureAwait(false);
            }

            File.Move(tmp, jar, overwrite: true);
            status?.Invoke("authlib-injector 下载完成");
            return jar;
        }
        catch (AuthException)
        {
            TryDelete(tmp);
            throw;
        }
        catch (OperationCanceledException)
        {
            TryDelete(tmp);
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(tmp);
            throw new AuthException("authlib-injector 下载",
                $"{ex.Message}。请手动下载 authlib-injector.jar 放到：{jar}");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            /* 清理失败不影响主流程 */
        }
    }

    // ================= 解析 =================
    private static async Task<JsonDocument> PostAsync(
        string url, Dictionary<string, object> payload, string step, CancellationToken ct)
    {
        using var content = new StringContent(
            JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        HttpResponseMessage resp;
        try
        {
            resp = await McHelper.Http.PostAsync(url, content, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AuthException(step, "网络错误：" + ex.Message);
        }

        using (resp)
        {
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
                throw new AuthException(step, ParseError(body, resp.StatusCode));

            if (string.IsNullOrWhiteSpace(body))
                throw new AuthException(step, "响应为空");

            try
            {
                return JsonDocument.Parse(body);
            }
            catch (JsonException)
            {
                throw new AuthException(step, "响应不是合法 JSON：" + Trim(body));
            }
        }
    }

    /// <summary>Yggdrasil 错误体：{error, errorMessage, cause}；不是 JSON 时退回 HTTP 状态。</summary>
    private static string ParseError(string body, HttpStatusCode code)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var msg = Str(root, "errorMessage");
            if (msg.Length == 0)
                msg = Str(root, "error");
            if (msg.Length == 0)
                msg = Trim(body);

            var cause = Str(root, "cause");
            return cause.Length > 0 ? $"{msg}（{cause}）" : msg;
        }
        catch (JsonException)
        {
            var trimmed = Trim(body);
            return trimmed.Length > 0
                ? $"HTTP {(int)code}：{trimmed}"
                : $"HTTP {(int)code}";
        }
    }

    /// <summary>解析 accessToken / clientToken / selectedProfile{id,name}。</summary>
    private static YggResult ParseSession(JsonElement root, string step)
    {
        var accessToken = Str(root, "accessToken");
        if (accessToken.Length == 0)
            throw new AuthException(step, "响应中缺少 accessToken（" + Trim(root.ToString()) + "）");

        var result = new YggResult
        {
            AccessToken = accessToken,
            ClientToken = Str(root, "clientToken")
        };

        if (root.TryGetProperty("selectedProfile", out var sp) &&
            sp.ValueKind == JsonValueKind.Object)
        {
            var id = Str(sp, "id").Replace("-", string.Empty).ToLowerInvariant();
            var name = Str(sp, "name");
            if (id.Length > 0)
                result.Uuid = id;
            if (name.Length > 0)
                result.Name = name;
        }

        if (result.Uuid.Length == 0 || result.Name.Length == 0)
            throw new AuthException(step,
                "该账号没有可用的 Minecraft 档案（selectedProfile 为空），请先在皮肤站创建档案");

        return result;
    }

    private static string Str(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty(name, out var el) &&
        el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? string.Empty
            : string.Empty;

    private static string Trim(string s) =>
        s.Length > 300 ? s[..300] + "…" : s;
}
