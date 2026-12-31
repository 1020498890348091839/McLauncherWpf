using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace McLauncherWpf;

/// <summary>
/// 激活码校验与赞助状态写入：
/// 本地校验：格式（MCL- 前缀 + Base64）→ SHA-256 → sponsor_hashes.txt 白名单；
/// MCLAUNCHER-SPONSOR 仅保留为开发兜底码，正式激活走白名单。
/// 配置了 apiBaseUrl 时优先 POST {api}/verify {key,machineId} → {ok,sponsor}，
/// 失败（网络 / 非 2xx / 超时）回退本地白名单。
/// 激活成功只写 sponsor=true 与 DPAPI 加密的激活码哈希（sponsorHash），激活码明文不落盘。
/// </summary>
public static class Activation
{
    /// <summary>开发兜底激活码（正式激活走 SponsorStore 白名单）。</summary>
    public const string LocalCodeOk = "MCLAUNCHER-SPONSOR";

    /// <summary>本地校验（不写配置）：白名单命中或开发兜底码。</summary>
    public static bool TryLocal(string? key) => TryResolveLocal(key, out _);

    /// <summary>
    /// 解析本地有效激活码：优先 sponsor_hashes.txt 白名单，其次开发兜底码；
    /// 成功时返回用于落盘的激活码 SHA-256（不含明文码）。
    /// </summary>
    private static bool TryResolveLocal(string? key, out string hash)
    {
        var code = (key ?? string.Empty).Trim();

        if (SponsorStore.TryValidate(code, out hash))
            return true;

        if (string.Equals(code, LocalCodeOk, StringComparison.OrdinalIgnoreCase))
        {
            hash = SponsorStore.HashCode(LocalCodeOk);
            return true;
        }

        hash = string.Empty;
        return false;
    }

    /// <summary>
    /// 激活成功落盘：sponsor=true，并保存激活码 SHA-256（config.json 中经 DPAPI 加密为 dpapi: 前缀）。
    /// 不保存激活码明文；codeHash 为空时保留已有 sponsorHash（如浏览器回环验证流程）。
    /// </summary>
    public static void MarkActivated(string? codeHash = null)
    {
        AppConfig.Sponsor = true;
        if (!string.IsNullOrEmpty(codeHash))
            AppConfig.SponsorHash = codeHash;
        AppConfig.Save();
        DevTools.Log("激活成功 sponsor=true");
    }

    /// <summary>同步本地校验（不查服务端）；通过则写入赞助状态。</summary>
    public static (bool ok, string message) Validate(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return (false, "激活码为空");

        if (TryResolveLocal(key, out var hash))
        {
            MarkActivated(hash);
            return (true, "激活成功");
        }

        return (false, "激活码无效，请核对后重试");
    }

    /// <summary>
    /// 异步校验：apiBaseUrl 非空时先请求 {api}/verify（10s 超时，带 UA），
    /// 网络失败 / 非 2xx / 非法 JSON 全部回退本地白名单。成功写入 sponsor 与加密哈希。
    /// </summary>
    public static async Task<(bool ok, string message)> ValidateAsync(
        string? key, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            return (false, "激活码为空");

        var api = (AppConfig.ApiBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (api.Length > 0)
        {
            try
            {
                var payload = JsonSerializer.Serialize(new Dictionary<string, string>
                {
                    ["key"] = key.Trim(),
                    ["machineId"] = McHelper.MachineId
                });

                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await McHelper.Http10
                    .PostAsync(api + "/verify", content, ct).ConfigureAwait(false);

                if (resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;

                    var ok = root.ValueKind == JsonValueKind.Object &&
                             root.TryGetProperty("ok", out var okEl) &&
                             okEl.ValueKind == JsonValueKind.True;

                    if (ok)
                    {
                        MarkActivated(SponsorStore.HashCode(key.Trim()));
                        var sponsor = root.TryGetProperty("sponsor", out var sp) &&
                                      sp.ValueKind == JsonValueKind.True;
                        return (true, sponsor
                            ? "激活成功（服务端验证，已解锁赞助功能）"
                            : "激活成功（服务端验证）");
                    }

                    // 服务端明确返回 ok=false：视为无效码，不再回退本地
                    var msg = root.TryGetProperty("message", out var m) &&
                              m.ValueKind == JsonValueKind.String
                        ? m.GetString() ?? "激活码无效"
                        : "激活码无效，请核对后重试";
                    return (false, msg);
                }

                DevTools.Log($"服务端 /verify HTTP {(int)resp.StatusCode}，回退本地白名单");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                DevTools.Log("服务端 /verify 超时，回退本地白名单");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                DevTools.Log("服务端 /verify 失败，回退本地白名单：" + ex.Message);
            }
        }

        return Validate(key);
    }
}
