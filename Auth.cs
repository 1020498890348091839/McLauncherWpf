using System.Net.Http;
using System.Text.Json;

namespace McLauncherWpf;

/// <summary>登录流程某一步失败：带步骤名与详情，供状态栏精确提示。</summary>
public sealed class AuthException : Exception
{
    public string Step { get; }

    public AuthException(string step, string message) : base(message) => Step = step;

    public override string ToString() => $"[{Step}] {Message}";
}

/// <summary>设备码请求结果（显示给用户的 user_code 与验证地址）。</summary>
public sealed class DeviceCodeInfo
{
    public string DeviceCode = string.Empty;
    public string UserCode = string.Empty;
    public string VerificationUri = string.Empty;
    public int Interval = 5;
    public int ExpiresIn = 900;
}

/// <summary>一次完整的正版登录 / 续期结果。</summary>
public sealed class McSession
{
    /// <summary>Minecraft 服务 access_token（启动参数 --accessToken）。</summary>
    public string McToken = string.Empty;

    /// <summary>档案 id（去横线小写）。</summary>
    public string Uuid = string.Empty;

    /// <summary>档案名（--username）。</summary>
    public string Name = string.Empty;

    /// <summary>Microsoft refresh_token（空表示沿用已有）。</summary>
    public string RefreshToken = string.Empty;

    /// <summary>McToken 过期时间（Unix 秒）。</summary>
    public long Expires;
}

/// <summary>
/// 正版登录：Microsoft 设备码 → Xbox Live → XSTS → Minecraft 服务 → 角色档案。
/// 全部在后台线程执行，进度通过回调上抛，任何一步失败抛 <see cref="AuthException"/>。
/// </summary>
public static class Auth
{
    /// <summary>
    /// 占位 client_id：留空表示未配置。
    /// 可以在「设置」页填自己的 Azure 应用 client_id（存 config.json 的 msClientId）。
    /// </summary>
    public const string DefaultClientId = "";

    /// <summary>
    /// /minecraft/profile 返回 404 时的明确文案：账号未购买 / 未激活 Minecraft Java 版。
    /// 此时绝不保存 token、不切到正版模式（调用方据 <see cref="AuthException.Message"/>
    /// 是否等于本常量回退到离线）。
    /// </summary>
    public const string MsgNoMcProfile =
        "该 Microsoft 账号未拥有 Minecraft Java 版（未购买或未激活档案）";

    private const string DeviceCodeUrl =
        "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode";

    private const string TokenUrl =
        "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";

    private const string Scope = "XboxLive.signin offline_access";

    /// <summary>有效 client_id：设置页填写的优先，否则用占位常量。</summary>
    public static string EffectiveClientId =>
        string.IsNullOrWhiteSpace(AppConfig.MsClientId)
            ? DefaultClientId
            : AppConfig.MsClientId.Trim();

    // ================= a) 设备码 =================
    /// <summary>请求设备码，拿到 user_code / verification_uri / 轮询间隔。</summary>
    public static async Task<DeviceCodeInfo> RequestDeviceCodeAsync(string clientId, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scope"] = Scope
        });

        HttpResponseMessage resp;
        try
        {
            resp = await McHelper.Http.PostAsync(DeviceCodeUrl, content, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AuthException("设备码请求", "无法连接 Microsoft 登录服务：" + ex.Message);
        }

        using (resp)
        {
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                throw new AuthException("设备码请求", $"HTTP {(int)resp.StatusCode}：{Trim(body)}");

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            return new DeviceCodeInfo
            {
                DeviceCode = Str(root, "device_code"),
                UserCode = Str(root, "user_code"),
                VerificationUri = Str(root, "verification_uri_complete") is { Length: > 0 } u
                    ? u
                    : Str(root, "verification_uri"),
                Interval = root.TryGetProperty("interval", out var iv) && iv.TryGetInt32(out var i) && i > 0 ? i : 5,
                ExpiresIn = root.TryGetProperty("expires_in", out var ex) && ex.TryGetInt32(out var e) && e > 0 ? e : 900
            };
        }
    }

    /// <summary>
    /// 轮询 token 端点直到用户在浏览器完成验证。
    /// authorization_pending 继续等，slow_down 加间隔，denied / expired 直接报错。
    /// </summary>
    public static async Task<(string accessToken, string refreshToken)> PollTokenAsync(
        string clientId,
        DeviceCodeInfo dc,
        Action<string>? status,
        CancellationToken ct)
    {
        var interval = Math.Max(3, dc.Interval);
        var deadline = DateTime.UtcNow.AddSeconds(dc.ExpiresIn);

        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromSeconds(interval), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                ["device_code"] = dc.DeviceCode
            });

            HttpResponseMessage resp;
            try
            {
                resp = await McHelper.Http.PostAsync(TokenUrl, content, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // 网络抖动不终止整个流程，下一轮继续
                status?.Invoke("网络波动，继续等待验证...（" + ex.Message + "）");
                continue;
            }

            using (resp)
            {
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;

                if (root.TryGetProperty("access_token", out var at))
                {
                    var refresh = root.TryGetProperty("refresh_token", out var rt)
                        ? rt.GetString() ?? string.Empty
                        : string.Empty;
                    return (at.GetString() ?? string.Empty, refresh);
                }

                var error = Str(root, "error");
                switch (error)
                {
                    case "authorization_pending":
                        status?.Invoke("等待你在浏览器完成验证...");
                        continue;

                    case "slow_down":
                        interval += 5;
                        status?.Invoke("验证服务繁忙，已放慢轮询...");
                        continue;

                    case "authorization_denied":
                        throw new AuthException("设备验证", "你在浏览器中拒绝了授权，可重试");

                    case "expired_token":
                        throw new AuthException("设备验证", "设备码已过期，请重新登录");

                    default:
                        var desc = Str(root, "error_description");
                        throw new AuthException("令牌获取",
                            string.IsNullOrEmpty(desc) ? error : $"{error}：{desc}");
                }
            }
        }

        throw new AuthException("设备验证", "等待超时（设备码已过期），请重新登录");
    }

    // ================= b) Xbox Live → XSTS → Minecraft =================
    /// <summary>用 Microsoft access_token 走完 Xbox → XSTS → Minecraft → 角色档案链路。</summary>
    public static async Task<McSession> XboxChainAsync(
        string msToken,
        Action<string>? status,
        CancellationToken ct)
    {
        // ---- Xbox Live authenticate ----
        status?.Invoke("Xbox Live 验证...");
        var xbl = await PostJsonAsync(
            "https://user.auth.xboxlive.com/user/authenticate",
            new Dictionary<string, object>
            {
                ["Properties"] = new Dictionary<string, object>
                {
                    ["AuthMethod"] = "RPS",
                    ["SiteName"] = "user.auth.xboxlive.com",
                    ["RpsTicket"] = "d=" + msToken
                },
                ["RelyingParty"] = "http://auth.xboxlive.com",
                ["TokenType"] = "JWT"
            },
            "Xbox Live 验证",
            ct).ConfigureAwait(false);

        var uhs = xbl.RootElement.TryGetProperty("DisplayClaims", out var dc) &&
                  dc.TryGetProperty("xui", out var xui) &&
                  xui.ValueKind == JsonValueKind.Array &&
                  xui.GetArrayLength() > 0 &&
                  xui[0].TryGetProperty("uhs", out var uhsEl)
            ? uhsEl.GetString() ?? string.Empty
            : string.Empty;

        if (string.IsNullOrEmpty(uhs))
            throw new AuthException("Xbox Live 验证", "响应中缺少用户句柄（uhs）");

        var xblToken = Str(xbl.RootElement, "Token");
        if (string.IsNullOrEmpty(xblToken))
            throw new AuthException("Xbox Live 验证", "响应中缺少 Token");

        // ---- XSTS authorize ----
        status?.Invoke("XSTS 授权...");
        JsonDocument xsts;
        try
        {
            xsts = await PostJsonAsync(
                "https://xsts.auth.xboxlive.com/xsts/authorize",
                new Dictionary<string, object>
                {
                    ["Properties"] = new Dictionary<string, object>
                    {
                        ["SandboxId"] = "RETAIL",
                        ["UserTokens"] = new[] { xblToken }
                    },
                    ["RelyingParty"] = "rp://api.minecraftservices.com/",
                    ["TokenType"] = "JWT"
                },
                "XSTS 授权",
                ct).ConfigureAwait(false);
        }
        catch (AuthException ex) when (ex.Message.Contains("2148916233"))
        {
            throw new AuthException("XSTS 授权",
                "该 Microsoft 账号没有绑定 Xbox 账号（XErr 2148916233），请先注册并绑定后重试");
        }

        var xstsToken = Str(xsts.RootElement, "Token");
        if (string.IsNullOrEmpty(xstsToken))
            throw new AuthException("XSTS 授权", "响应中缺少 Token");

        // ---- Minecraft services login ----
        status?.Invoke("Minecraft 服务登录...");
        var mcAuth = await PostJsonAsync(
            "https://api.minecraftservices.com/authentication/login_with_xbox",
            new Dictionary<string, object>
            {
                ["identityToken"] = $"XBL3.0 x={uhs};{xstsToken}"
            },
            "Minecraft 服务登录",
            ct).ConfigureAwait(false);

        var mcToken = Str(mcAuth.RootElement, "access_token");
        if (string.IsNullOrEmpty(mcToken))
            throw new AuthException("Minecraft 服务登录", "响应中缺少 access_token");

        // Minecraft 服务 token 默认 24h；响应带 expires_in 时以它为准
        var expiresIn = mcAuth.RootElement.TryGetProperty("expires_in", out var ei) &&
                        ei.TryGetInt32(out var secs) && secs > 0
            ? secs
            : 86400;
        mcAuth.Dispose();

        // ---- 角色档案 ----
        status?.Invoke("获取 Minecraft 角色档案...");
        using var req = new HttpRequestMessage(HttpMethod.Get,
            "https://api.minecraftservices.com/minecraft/profile");
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", mcToken);

        HttpResponseMessage profResp;
        try
        {
            profResp = await McHelper.Http.SendAsync(req, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AuthException("角色档案获取", "网络错误：" + ex.Message);
        }

        using (profResp)
        {
            var profBody = await profResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (profResp.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new AuthException("角色档案获取", MsgNoMcProfile);

            if (!profResp.IsSuccessStatusCode)
                throw new AuthException("角色档案获取",
                    $"HTTP {(int)profResp.StatusCode}：{Trim(profBody)}");

            using var prof = JsonDocument.Parse(profBody);
            var id = Str(prof.RootElement, "id");
            var name = Str(prof.RootElement, "name");

            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name))
                throw new AuthException("角色档案获取", "响应中缺少 id / name");

            return new McSession
            {
                McToken = mcToken,
                Uuid = id.Replace("-", string.Empty).ToLowerInvariant(),
                Name = name,
                Expires = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + expiresIn
            };
        }
    }

    /// <summary>完整交互式登录：设备码 → 轮询 → Xbox 链路。onCode 在拿到设备码时立即回调给 UI。</summary>
    public static async Task<McSession> LoginInteractiveAsync(
        string clientId,
        Action<DeviceCodeInfo> onCode,
        Action<string>? status,
        CancellationToken ct)
    {
        status?.Invoke("请求设备码...");
        var dc = await RequestDeviceCodeAsync(clientId, ct).ConfigureAwait(false);
        onCode(dc);

        status?.Invoke("等待你在浏览器完成验证...");
        var (msToken, refreshToken) = await PollTokenAsync(clientId, dc, status, ct).ConfigureAwait(false);

        var session = await XboxChainAsync(msToken, status, ct).ConfigureAwait(false);
        session.RefreshToken = refreshToken;
        return session;
    }

    // ================= c) 存储与续期 =================
    /// <summary>把登录结果写进 config.json（顶层 + 激活配置档）。</summary>
    public static void SaveSession(McSession session, string? refreshToken = null)
    {
        var refresh = !string.IsNullOrWhiteSpace(refreshToken)
            ? refreshToken!
            : !string.IsNullOrWhiteSpace(session.RefreshToken)
                ? session.RefreshToken
                : AppConfig.MsaRefreshToken;

        AppConfig.MsaAccessToken = session.McToken;
        AppConfig.MsaUuid = session.Uuid;
        AppConfig.MsaName = session.Name;
        AppConfig.MsaExpires = session.Expires;
        if (!string.IsNullOrWhiteSpace(refresh))
            AppConfig.MsaRefreshToken = refresh;

        var p = AppConfig.Active;
        p.Type = "msa";
        p.Uuid = session.Uuid;
        p.AccessToken = session.McToken;
        p.Expires = session.Expires;
        if (!string.IsNullOrWhiteSpace(refresh))
            p.RefreshToken = refresh;

        AppConfig.Save();
    }

    /// <summary>登出当前配置档的正版账号（回离线）。</summary>
    public static void Logout()
    {
        var p = AppConfig.Active;
        p.Type = "offline";
        p.Uuid = string.Empty;
        p.AccessToken = string.Empty;
        p.RefreshToken = string.Empty;
        p.Expires = 0;
        AppConfig.Save();
    }

    /// <summary>
    /// 启动前取可用会话：token 有效直接返回；过期用 refresh_token 静默续期并重走 Xbox 链路。
    /// 任何失败抛 <see cref="AuthException"/>（步骤 + 原因），由调用方提示并允许重试。
    /// </summary>
    public static async Task<McSession> EnsureSessionAsync(Action<string>? status, CancellationToken ct)
    {
        var p = AppConfig.Active;
        var token = !string.IsNullOrWhiteSpace(p.AccessToken) ? p.AccessToken : AppConfig.MsaAccessToken;
        var uuid = !string.IsNullOrWhiteSpace(p.Uuid) ? p.Uuid : AppConfig.MsaUuid;
        var expires = p.Expires > 0 ? p.Expires : AppConfig.MsaExpires;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        if (!string.IsNullOrWhiteSpace(token) && expires > now + 60)
        {
            return new McSession
            {
                McToken = token,
                Uuid = uuid,
                Name = string.IsNullOrWhiteSpace(AppConfig.MsaName) ? p.User : AppConfig.MsaName,
                Expires = expires
            };
        }

        // 过期 / 缺失 → 用 refresh_token 续期
        var refresh = !string.IsNullOrWhiteSpace(p.RefreshToken) ? p.RefreshToken : AppConfig.MsaRefreshToken;
        if (string.IsNullOrWhiteSpace(refresh))
        {
            if (string.IsNullOrWhiteSpace(token))
                throw new AuthException("正版启动", "尚未完成正版登录，请在启动页点击「正版登录」");

            throw new AuthException("正版登录续期", "token 已过期且没有 refresh_token，请重新登录");
        }

        var clientId = EffectiveClientId;
        if (string.IsNullOrWhiteSpace(clientId))
            throw new AuthException("正版登录续期", "未配置 client_id，请到「设置」页填写");

        status?.Invoke("正版 token 已过期，静默续期中...");

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refresh,
            ["scope"] = Scope
        });

        HttpResponseMessage resp;
        try
        {
            resp = await McHelper.Http.PostAsync(TokenUrl, content, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AuthException("正版登录续期", "网络错误：" + ex.Message);
        }

        string newMsToken;
        string newRefresh;
        using (resp)
        {
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (!root.TryGetProperty("access_token", out var atEl))
            {
                var error = Str(root, "error");
                var desc = Str(root, "error_description");
                throw new AuthException("正版登录续期",
                    error == "invalid_grant"
                        ? "refresh_token 已失效，请重新登录"
                        : string.IsNullOrEmpty(desc) ? error : $"{error}：{desc}");
            }

            newMsToken = atEl.GetString() ?? string.Empty;
            newRefresh = root.TryGetProperty("refresh_token", out var rt)
                ? rt.GetString() ?? refresh
                : refresh;
        }

        var session = await XboxChainAsync(newMsToken, status, ct).ConfigureAwait(false);
        session.RefreshToken = newRefresh;
        SaveSession(session, newRefresh);
        return session;
    }

    // ================= 工具 =================
    /// <summary>POST JSON，解析响应；失败抛带步骤名的 <see cref="AuthException"/>（含 XErr / XErr 语义）。</summary>
    private static async Task<JsonDocument> PostJsonAsync(
        string url,
        Dictionary<string, object> payload,
        string step,
        CancellationToken ct)
    {
        using var content = new StringContent(
            JsonSerializer.Serialize(payload),
            System.Text.Encoding.UTF8,
            "application/json");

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

        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (!resp.IsSuccessStatusCode)
        {
            // XSTS / Xbox 错误体里带 XErr 数字码，保留给用户排错
            var xerr = TryParseXErr(body);
            throw new AuthException(step, xerr ?? $"HTTP {(int)resp.StatusCode}：{Trim(body)}");
        }

        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new AuthException(step, "响应不是合法 JSON：" + Trim(body));
        }
    }

    /// <summary>从错误体提取 XErr（如 2148916233 = 没有 Xbox 账号）。</summary>
    private static string? TryParseXErr(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("XErr", out var xerr))
                return $"XErr {xerr}";
        }
        catch (JsonException)
        {
            /* 不是 JSON 错误体 */
        }

        return null;
    }

    private static string Str(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? string.Empty
            : string.Empty;

    private static string Trim(string s) =>
        s.Length > 300 ? s[..300] + "…" : s;
}
