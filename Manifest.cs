using System.Text.Json;

namespace McLauncherWpf;

/// <summary>版本清单里的一项。</summary>
public sealed class VerItem
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string ReleaseTime { get; set; } = string.Empty;

    public string Display => $"{Id}  [{Type}]  {ReleaseTime}";

    public override string ToString() => Display;
}

/// <summary>版本清单拉取与解析（官方源 / BMCLAPI 双源自动回退）。</summary>
public static class Manifest
{
    /// <summary>解析 version_manifest_v2.json 的 versions 数组。</summary>
    public static List<VerItem> Parse(string js)
    {
        var list = new List<VerItem>();
        using var doc = JsonDocument.Parse(js);

        foreach (var v in doc.RootElement.GetProperty("versions").EnumerateArray())
        {
            var id = v.GetProperty("id").GetString();
            if (string.IsNullOrEmpty(id))
                continue;

            var raw = v.TryGetProperty("releaseTime", out var rt)
                ? rt.GetString() ?? string.Empty
                : string.Empty;

            list.Add(new VerItem
            {
                Id = id,
                Type = v.GetProperty("type").GetString() ?? string.Empty,
                Url = v.GetProperty("url").GetString() ?? string.Empty,
                ReleaseTime = FormatTime(raw)
            });
        }

        return list;
    }

    /// <summary>2024-12-03T12:59:12+00:00 → 2024-12-03 12:59</summary>
    public static string FormatTime(string raw)
    {
        if (raw.Length >= 16 && raw[10] == 'T')
            return raw[..10] + " " + raw[11..16];

        return raw;
    }

    private static async Task<string> GetStringAsync(string url)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        return await McHelper.Http.GetStringAsync(url, cts.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// 拉取版本清单。
    /// <paramref name="preferMirror"/> 为 true 时先试 BMCLAPI、失败回退官方源；
    /// 为 false 时先官方源、失败回退镜像。
    /// </summary>
    /// <returns>版本列表 + 数据源说明文字</returns>
    public static async Task<(List<VerItem> list, string note)> LoadAsync(bool preferMirror)
    {
        var firstUrl = preferMirror ? McHelper.BmclManifestUrl : McHelper.ManifestUrl;
        var firstName = preferMirror ? "BMCLAPI" : "Official";
        var secondUrl = preferMirror ? McHelper.ManifestUrl : McHelper.BmclManifestUrl;
        var secondName = preferMirror ? "Official" : "BMCLAPI";

        Exception? firstError;
        try
        {
            var js = await GetStringAsync(firstUrl).ConfigureAwait(false);
            var list = Parse(js);
            return (list, $"共 {list.Count} 个版本（{firstName} 源）");
        }
        catch (Exception ex)
        {
            firstError = ex;
        }

        try
        {
            var js = await GetStringAsync(secondUrl).ConfigureAwait(false);
            var list = Parse(js);
            var note = preferMirror
                ? $"镜像拉取失败，已回退官方源，共 {list.Count} 个版本"
                : $"官方源拉取失败，已回退镜像，共 {list.Count} 个版本";
            return (list, note);
        }
        catch (Exception ex2)
        {
            throw new InvalidOperationException(
                $"两个源都拉取失败：{firstName}（{firstError?.Message}）；{secondName}（{ex2.Message}）");
        }
    }
}
