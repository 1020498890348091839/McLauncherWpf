using System.Windows;
using System.Windows.Controls;

namespace McLauncherWpf.Pages;

/// <summary>下载页（内嵌）：缺失统计 + 扫描 + 16 并发补缺。</summary>
public partial class DownloadPage : PageBase
{
    public DownloadPage() => InitializeComponent();

    protected override TextBlock? StatusBlock => TxtStatus;

    protected override ProgressBar Progress => Pgb;

    protected override TextBlock PercentBlock => TxtPercent;

    protected override UIElement ProgressHost => GrpProgress;

    public override void OnActivated()
    {
        if (Busy.Active)
            return;

        _ = ScanAsync();
    }

    // ================= 扫描 =================
    private async void OnScan(object sender, RoutedEventArgs e) => await ScanAsync();

    private async Task ScanAsync()
    {
        if (!TryBeginBusy("正在扫描，请稍候"))
            return;

        try
        {
            SetStatus("扫描中...");
            var ver = AppConfig.Ver;
            var report = await Task.Run(() => LauncherCore.ScanMissing(ver));

            ApplyStats(report, ver);
            SetStatus(report.AnyMissing
                ? $"发现缺失：{report.Fixable} 个文件待补"
                : "资源完整，没有缺失");
        }
        catch (Exception ex)
        {
            SetStatus("扫描失败: " + ex.Message);
        }
        finally
        {
            EndBusy();
        }
    }

    private void ApplyStats(MissingReport r, string ver)
    {
        if (!r.HasVersionJson)
        {
            TxtStats.Text = $"版本 {ver} 尚未下载（缺少 version.json）\n" +
                            "请到「版本列表」页选中该版本并下载。";
            return;
        }

        var lines = new List<string>
        {
            $"版本 {ver}",
            $"libraries：{(r.LibMissing > 0 ? $"缺 {r.LibMissing}" : "完整")} / 共 {r.LibTotal}",
            $"client.jar：{(r.HasClientJar ? "就绪" : "缺失")}",
            $"natives：{(r.HasNatives ? "就绪" : "缺失（需在版本列表重新下载该版本）")}"
        };

        if (!r.HasAssetIndex)
            lines.Add("assets index：缺失");
        else
            lines.Add($"assets：{(r.AssetMissing > 0 ? $"缺 {r.AssetMissing}" : "完整")} / 共 {r.AssetTotal}");

        lines.Add(r.AnyMissing
            ? $"合计待补 {r.Fixable} 个文件"
            : "合计：没有可补的缺失项");

        TxtStats.Text = string.Join("\n", lines);
    }

    // ================= 下载 =================
    private async void OnFetch(object sender, RoutedEventArgs e)
    {
        if (!TryBeginBusy())
            return;

        ShowProgress(true);
        SetProgress(0);

        try
        {
            SetStatus("扫描缺失...");

            var ver = AppConfig.Ver;
            var bmcl = AppConfig.UseBmcl;
            var (ok, fail, rounds) = await LauncherCore.DownloadMissingAsync(ver, bmcl, SetStatus, SetProgress);

            if (rounds == 0)
            {
                SetProgress(0);
                SetStatus("没有缺失，无需下载");
            }
            else
            {
                SetProgress(100);
                SetStatus(fail == 0
                    ? $"下载完成：成功 {ok}，失败 0"
                    : $"下载结束：成功 {ok}，失败 {fail}（可再次点击重试）");
            }

            var report = await Task.Run(() => LauncherCore.ScanMissing(ver));
            ApplyStats(report, ver);
        }
        catch (Exception ex)
        {
            SetStatus("下载失败: " + ex.Message);
        }
        finally
        {
            EndBusy();
            ShowProgress(false);
        }
    }
}
