using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace McLauncherWpf.Pages;

/// <summary>版本列表页（内嵌）：筛选 + 6 步下载某个版本。</summary>
public partial class VersionListPage : PageBase
{
    /// <summary>下载出新版本后触发，让启动页重新拉版本清单。</summary>
    public static event Action? VersionsChanged;

    private List<VerItem> _all = new();
    private bool _loaded;
    private bool _loading;

    public VersionListPage() => InitializeComponent();

    protected override TextBlock? StatusBlock => TxtStatus;

    protected override ProgressBar Progress => Pgb;

    protected override TextBlock PercentBlock => TxtPercent;

    protected override UIElement ProgressHost => GrpProgress;

    public override void OnActivated()
    {
        if (!_loaded && !_loading)
            _ = LoadManifestAsync();
    }

    // ================= 清单 =================
    private async Task LoadManifestAsync()
    {
        _loading = true;
        SetStatus("拉取版本清单...");

        try
        {
            // 版本列表页：镜像优先，失败自动回退官方源
            var (list, note) = await Manifest.LoadAsync(preferMirror: AppConfig.UseBmcl);
            _all = list;

            await Dispatcher.InvokeAsync(() =>
            {
                _loaded = true;
                ApplyFilter();
                SetStatus(note);
            });
        }
        catch (Exception ex)
        {
            SetStatus("拉取失败: " + ex.Message);
        }
        finally
        {
            _loading = false;
        }
    }

    // ================= 筛选 =================
    private void ApplyFilter()
    {
        // InitializeComponent 阶段 CmbFilter 的 SelectionChanged 会早于 LstVersions 赋值，
        // 此时直接跳过，等清单加载后再刷新。
        if (LstVersions is null || CmbFilter is null)
            return;

        var all = _all ?? new List<VerItem>();

        string filter;
        try
        {
            filter = (CmbFilter.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "全部";
        }
        catch
        {
            filter = "全部";
        }

        var query = filter switch
        {
            "Release" => all.Where(x => x != null && x.Type == "release"),
            "Snapshot" => all.Where(x => x != null && x.Type == "snapshot"),
            "Old Beta" => all.Where(x => x != null && x.Type == "old_beta"),
            "Old Alpha" => all.Where(x => x != null && x.Type == "old_alpha"),
            _ => all.Where(x => x != null)
        };

        LstVersions.ItemsSource = query.ToList();
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            ApplyFilter();
        }
        catch
        {
            // 筛选失败不致命：保持现有列表，等下一次清单加载后再刷新
        }
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;

        await LoadManifestAsync();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Busy.Active)
            return;

        if (LstVersions?.SelectedItem is VerItem item)
            SetStatus($"已选 {item.Id}（{item.Type}）。点「下载此版本」开始。");
    }

    // ================= 下载 =================
    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        if (!TryBeginBusy())
            return;

        if (LstVersions?.SelectedItem is not VerItem item)
        {
            SetStatus("请先在列表里选一个版本");
            EndBusy();
            return;
        }

        BtnDownload.IsEnabled = false;
        ShowProgress(true);
        SetProgress(0);

        try
        {
            var withAssets = ChkAssets.IsChecked == true;
            await DownloadVersionAsync(item, withAssets);
            VersionsChanged?.Invoke();
        }
        catch (Exception ex)
        {
            SetStatus("下载失败: " + ex.Message);
        }
        finally
        {
            EndBusy();
            BtnDownload.IsEnabled = true;
            ShowProgress(false);
        }
    }

    /// <summary>依次完成 6 个步骤，状态栏逐步汇报进度，最后给出汇总。</summary>
    private async Task DownloadVersionAsync(VerItem item, bool withAssets)
    {
        const int steps = 6;
        var bmcl = AppConfig.UseBmcl;
        var problems = 0;

        var mcDir = McHelper.McDir;
        var verDir = Path.Combine(mcDir, "versions", item.Id);
        Directory.CreateDirectory(verDir);
        var verJsonPath = Path.Combine(verDir, item.Id + ".json");
        var clientPath = Path.Combine(verDir, item.Id + ".jar");

        // ---------- 1) version.json ----------
        SetStatus($"[1/{steps}] 下载 {item.Id}.json ...");
        SetProgress(0);
        string verJsonText;
        try
        {
            verJsonText = await GetStringAsync(McHelper.MapUrl(item.Url, bmcl));
            await File.WriteAllTextAsync(verJsonPath, verJsonText);
        }
        catch (Exception ex)
        {
            if (!File.Exists(verJsonPath))
                throw;

            verJsonText = await File.ReadAllTextAsync(verJsonPath);
            SetStatus($"[1/{steps}] 清单获取失败（{ex.Message}），改用本地 {item.Id}.json");
        }

        SetProgress(100);

        using var doc = JsonDocument.Parse(verJsonText);
        var root = doc.RootElement;

        // ---------- 2) client.jar ----------
        SetStatus($"[2/{steps}] 下载 client.jar ...");
        SetProgress(0);
        if (File.Exists(clientPath))
        {
            SetStatus($"[2/{steps}] client.jar 已存在，跳过");
        }
        else
        {
            try
            {
                var clientUrl = root.GetProperty("downloads").GetProperty("client").GetProperty("url").GetString() ?? string.Empty;
                if (clientUrl.Length == 0)
                    throw new InvalidOperationException("version.json 缺少 client.url");

                await McHelper.DownloadFileAsync(McHelper.MapUrl(clientUrl, bmcl), clientPath);
            }
            catch
            {
                problems++;
                SetStatus($"[2/{steps}] client.jar 下载失败");
            }
        }

        SetProgress(100);

        // ---------- 3) libraries（artifact 排除 natives-windows + natives-windows classifier）----------
        SetStatus($"[3/{steps}] 扫描 libraries ...");
        SetProgress(0);

        var libTasks = new List<(string url, string dest)>();
        var nativeJars = new List<string>();

        if (root.TryGetProperty("libraries", out var libArr))
        {
            foreach (var lib in libArr.EnumerateArray())
            {
                if (!lib.TryGetProperty("downloads", out var dl))
                    continue;

                if (dl.TryGetProperty("artifact", out var art))
                {
                    var artRel = art.GetProperty("path").GetString() ?? string.Empty;
                    if (artRel.Length > 0 && !artRel.Contains("natives-windows"))
                    {
                        var artDest = McHelper.LibraryPath(artRel);
                        if (!File.Exists(artDest))
                        {
                            var artUrl = art.TryGetProperty("url", out var au) ? au.GetString() ?? string.Empty : string.Empty;
                            if (string.IsNullOrEmpty(artUrl))
                                artUrl = "https://libraries.minecraft.net/" + artRel;

                            libTasks.Add((McHelper.MapUrl(artUrl, bmcl), artDest));
                        }
                    }
                }

                if (dl.TryGetProperty("classifiers", out var cls))
                {
                    foreach (var pair in cls.EnumerateObject())
                    {
                        if (pair.Name != "natives-windows" && !pair.Name.StartsWith("natives-windows-"))
                            continue;

                        var natRel = pair.Value.GetProperty("path").GetString() ?? string.Empty;
                        if (natRel.Length == 0)
                            continue;

                        var natDest = McHelper.LibraryPath(natRel);
                        nativeJars.Add(natDest);

                        if (File.Exists(natDest))
                            continue;

                        var natUrl = pair.Value.TryGetProperty("url", out var nu) ? nu.GetString() ?? string.Empty : string.Empty;
                        if (string.IsNullOrEmpty(natUrl))
                            natUrl = "https://libraries.minecraft.net/" + natRel;

                        libTasks.Add((McHelper.MapUrl(natUrl, bmcl), natDest));
                    }
                }
            }
        }

        // version.json 里同一构件可能出现多次（如 jinput-platform），
        // 去重避免两个并发任务写同一个文件触发共享冲突而失败
        libTasks = libTasks
            .GroupBy(t => t.dest, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        nativeJars = nativeJars.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var libTotal = libTasks.Count;
        var libOk = 0;
        var libFail = 0;
        if (libTotal == 0)
        {
            SetStatus($"[3/{steps}] libraries 无需下载");
        }
        else
        {
            var (ok, fail) = await McHelper.DownloadAllAsync(libTasks, (done, curOk, curFail) =>
            {
                SetProgress(done * 100.0 / libTotal);
                SetStatus($"[3/{steps}] libraries {done}/{libTotal}（成功 {curOk} 失败 {curFail}）");
            });
            libOk = ok;
            libFail = fail;
            problems += fail;
        }

        SetProgress(100);

        // ---------- 4) 解压 natives-windows jar ----------
        SetStatus($"[4/{steps}] 解压 natives ...");
        SetProgress(0);
        var nativesDir = McHelper.VersionNativesDir(item.Id);
        Directory.CreateDirectory(nativesDir);

        var extracted = 0;
        var extractFail = 0;
        for (var i = 0; i < nativeJars.Count; i++)
        {
            var jar = nativeJars[i];
            if (File.Exists(jar))
            {
                try
                {
                    ZipFile.ExtractToDirectory(jar, nativesDir, true);
                    extracted++;
                }
                catch
                {
                    extractFail++;
                }
            }

            SetProgress((i + 1) * 100.0 / Math.Max(1, nativeJars.Count));
        }

        problems += extractFail;
        if (nativeJars.Count == 0)
            SetStatus($"[4/{steps}] 该版本没有 natives-windows classifier");

        SetProgress(100);

        // ---------- 5) assets index ----------
        SetStatus($"[5/{steps}] 下载 assets index ...");
        SetProgress(0);

        string? idxPath = null;
        if (root.TryGetProperty("assetIndex", out var aIdx))
        {
            var assetId = aIdx.GetProperty("id").GetString() ?? string.Empty;
            var assetUrl = aIdx.GetProperty("url").GetString() ?? string.Empty;
            if (assetId.Length > 0)
            {
                idxPath = Path.Combine(mcDir, "assets", "indexes", assetId + ".json");
                if (!File.Exists(idxPath))
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(idxPath)!);
                        await McHelper.DownloadFileAsync(McHelper.MapUrl(assetUrl, bmcl), idxPath);
                    }
                    catch
                    {
                        problems++;
                        idxPath = null;
                        SetStatus($"[5/{steps}] assets index 下载失败");
                    }
                }
            }
        }

        SetProgress(100);

        // ---------- 6) assets objects（可选）----------
        var assetOk = 0;
        var assetTotal = 0;
        if (!withAssets)
        {
            SetStatus("已跳过 assets 补全（未勾选）");
        }
        else if (idxPath is null || !File.Exists(idxPath))
        {
            SetStatus($"[6/{steps}] assets index 缺失，跳过 objects");
        }
        else
        {
            SetStatus($"[6/{steps}] 扫描 assets objects ...");
            var objTasks = new List<(string url, string dest)>();
            using (var idxDoc = JsonDocument.Parse(await File.ReadAllTextAsync(idxPath)))
            {
                foreach (var p in idxDoc.RootElement.GetProperty("objects").EnumerateObject())
                {
                    var hash = p.Value.GetProperty("hash").GetString() ?? string.Empty;
                    if (hash.Length < 2)
                        continue;

                    var dest = Path.Combine(mcDir, "assets", "objects", hash[..2], hash);
                    if (File.Exists(dest))
                        continue;

                    objTasks.Add((McHelper.MapUrl($"https://resources.download.minecraft.net/{hash[..2]}/{hash}", bmcl), dest));
                }
            }

            assetTotal = objTasks.Count;
            if (assetTotal == 0)
            {
                SetStatus($"[6/{steps}] assets 已完整，无需下载");
            }
            else
            {
                var (aOk, aFail) = await McHelper.DownloadAllAsync(objTasks, (done, curOk, curFail) =>
                {
                    SetProgress(done * 100.0 / assetTotal);
                    SetStatus($"[6/{steps}] assets {done}/{assetTotal}（成功 {curOk} 失败 {curFail}）");
                }, 20);
                assetOk = aOk;
                problems += aFail;
            }
        }

        SetProgress(100);

        // ---------- 汇总 ----------
        var sb = new StringBuilder();
        sb.Append("版本 ").Append(item.Id).Append(" 下载完成：");
        sb.Append("client.jar ").Append(File.Exists(clientPath) ? "OK" : "缺失");
        sb.Append("，libraries ").Append(libOk).Append('/').Append(libTotal);
        if (libFail > 0)
            sb.Append("（失败 ").Append(libFail).Append('）');
        sb.Append("，natives 解压 ").Append(extracted).Append(" 个");
        if (withAssets)
            sb.Append("，assets ").Append(assetOk).Append('/').Append(assetTotal);

        if (problems > 0)
            sb.Append("；存在失败项 ").Append(problems).Append(" 个，可重试");

        SetStatus(sb.ToString());
    }

    private static async Task<string> GetStringAsync(string url)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        return await McHelper.Http.GetStringAsync(url, cts.Token);
    }
}
