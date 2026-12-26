using System.Windows;
using System.Windows.Controls;

namespace McLauncherWpf.Pages;

/// <summary>关于页：版本信息、赞助支持（状态与赞助码兑换）、更新检查。</summary>
public partial class AboutPage : PageBase
{
    /// <summary>赞助码（简单校验，存 config.json sponsor=true 解锁全部）。</summary>
    private const string SponsorCodeOk = "MCLAUNCHER-SPONSOR";

    public AboutPage() => InitializeComponent();

    public override void OnActivated()
    {
        TxtVersion.Text = $"Minecraft 启动器　·　版本 {UpdateCheck.CurrentVersion}";
        UpdateSponsorStatus();
        UpdateUpdateStatus();
    }

    // ================= 赞助 =================
    private void UpdateSponsorStatus()
    {
        TxtSponsorStatus.Text = AppConfig.Sponsor
            ? "当前状态：已赞助 ✓　已解锁：多账号不限、并发 32、自定义主题、名单展示、优先响应、测试版优先"
            : "当前状态：未赞助　已解锁：全部基础功能；未解锁：多账号（最多 2 档）、并发（上限 8）、自定义主题";
    }

    private void OnShowCode(object sender, RoutedEventArgs e)
    {
        GrpCode.Visibility = Visibility.Visible;
        BtnShowCode.IsEnabled = false;
        TxtSponsorCode.Focus();
    }

    private void OnSponsorOk(object sender, RoutedEventArgs e)
    {
        var code = TxtSponsorCode.Text.Trim();
        if (string.Equals(code, SponsorCodeOk, StringComparison.OrdinalIgnoreCase))
        {
            AppConfig.Sponsor = true;
            AppConfig.SponsorCode = code;
            AppConfig.Save();
            UpdateSponsorStatus();
            TxtSponsorStatus.Text += "　（赞助码已激活）";
        }
        else
        {
            TxtSponsorStatus.Text = "赞助码无效，请核对后重试";
        }
    }

    // ================= 更新检查 =================
    private void UpdateUpdateStatus()
    {
        var current = UpdateCheck.CurrentVersion;

        if (!UpdateCheck.Checked)
        {
            TxtUpdateStatus.Text = $"当前版本 {current} · 启动时已自动检查（也可点下方按钮手动检查）";
            BtnOpenReleases.Visibility = Visibility.Collapsed;
            return;
        }

        if (UpdateCheck.LastError.Length > 0)
        {
            TxtUpdateStatus.Text = $"当前版本 {current} · 检查更新失败：{UpdateCheck.LastError}（可重试）";
            BtnOpenReleases.Visibility = Visibility.Collapsed;
            return;
        }

        if (UpdateCheck.HasUpdate)
        {
            TxtUpdateStatus.Text =
                $"发现新版本 {UpdateCheck.LatestTag}（当前 {current}），点右侧打开 Releases 页面查看";
            BtnOpenReleases.Visibility = Visibility.Visible;
        }
        else
        {
            TxtUpdateStatus.Text = string.IsNullOrEmpty(UpdateCheck.LatestTag)
                ? $"当前版本 {current} · 未取到最新版本信息"
                : $"已是最新版本（{UpdateCheck.LatestTag}，当前 {current}）";
            BtnOpenReleases.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnCheckUpdate(object sender, RoutedEventArgs e)
    {
        BtnCheckUpdate.IsEnabled = false;
        TxtUpdateStatus.Text = "正在检查更新...";

        try
        {
            await UpdateCheck.CheckAsync();
        }
        finally
        {
            BtnCheckUpdate.IsEnabled = true;
            UpdateUpdateStatus();
        }
    }

    private void OnOpenReleases(object sender, RoutedEventArgs e) => UpdateCheck.OpenReleases();
}
