using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace McLauncherWpf.Pages;

/// <summary>关于页：版本信息、赞助支持（状态与赞助码兑换）、更新检查。</summary>
public partial class AboutPage : PageBase
{
    // 激活码白名单见 SponsorStore（sponsor_hashes.txt），校验统一走 Activation.ValidateAsync

    /// <summary>版本号连点计数（5 次打开开发者工具）。</summary>
    private int _verClicks;

    private long _verClickAt;

    public AboutPage() => InitializeComponent();

    protected override TextBlock? StatusBlock => TxtAboutStatus;

    public override void OnActivated()
    {
        TxtVersion.Text = $"Minecraft 启动器　·　版本 {UpdateCheck.CurrentVersion}";
        UpdateSponsorStatus();
        UpdateUpdateStatus();
    }

    // ================= 开发者工具入口 =================
    private void OnVersionClick(object sender, MouseButtonEventArgs e)
    {
        var now = Environment.TickCount64;
        if (now - _verClickAt > 2000)
            _verClicks = 0;
        _verClickAt = now;
        _verClicks++;

        if (_verClicks < 5)
            return;

        _verClicks = 0;

        if (!DevTools.Enabled)
        {
            SetStatus("需以开发者模式启动（MCLAUNCHER_DEV=1、Dev 命名 exe 或 DEBUG 构建）");
            return;
        }

        SetStatus("已打开开发者工具（设置页底部）");
        DevTools.Log("关于页版本号连点 5 次，打开 dev 面板");
        MainWindow.OpenDevTools();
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

    private async void OnSponsorOk(object sender, RoutedEventArgs e) =>
        await ApplyCodeAsync(TxtSponsorCode.Text.Trim());

    /// <summary>
    /// 统一激活码处理：apiBaseUrl 非空先问服务端，失败回退本地白名单；
    /// 校验通过后只写 sponsor 与 DPAPI 加密的激活码哈希（sponsorHash），不保存激活码明文。
    /// </summary>
    private async Task ApplyCodeAsync(string code)
    {
        SetStatus("激活码校验中...");
        try
        {
            var (ok, msg) = await Activation.ValidateAsync(code);
            if (!ok)
            {
                TxtSponsorStatus.Text = msg;
                SetStatus(msg);
                return;
            }

            UpdateSponsorStatus();
            TxtSponsorStatus.Text += "　（赞助码已激活）";
            SetStatus("激活成功");
        }
        catch (OperationCanceledException)
        {
            SetStatus("激活码校验超时，请稍后重试");
        }
        catch (Exception ex)
        {
            TxtSponsorStatus.Text = "激活校验失败：" + ex.Message;
            SetStatus("激活校验失败：" + ex.Message);
        }
    }

    /// <summary>从 .txt 第一行导入激活码（保留的既有入口）。</summary>
    private async void OnImportTxt(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入激活码文件",
            Filter = "文本文件|*.txt|所有文件|*.*"
        };

        if (dlg.ShowDialog() != true)
            return;

        try
        {
            var code = System.IO.File.ReadLines(dlg.FileName)
                .Select(l => l.Trim())
                .FirstOrDefault(l => l.Length > 0) ?? string.Empty;

            if (code.Length == 0)
            {
                TxtSponsorStatus.Text = "文件里没有可用的激活码";
                return;
            }

            await ApplyCodeAsync(code);
        }
        catch (Exception ex)
        {
            TxtSponsorStatus.Text = "读取文件失败：" + ex.Message;
        }
    }

    /// <summary>浏览器回环验证激活（127.0.0.1 + 一次性 nonce + 5 分钟超时）。</summary>
    private async void OnBrowserVerify(object sender, RoutedEventArgs e)
    {
        if (BrowserActivate.Running)
        {
            SetStatus("已有浏览器验证在进行中，请先完成或等待超时");
            return;
        }

        BtnBrowserVerify.IsEnabled = false;
        SetStatus("正在启动本地验证服务...");

        try
        {
            var (ok, msg) = await BrowserActivate.RunAsync(SetStatus);
            SetStatus(msg);

            if (ok)
            {
                UpdateSponsorStatus();
                TxtSponsorStatus.Text += "　（浏览器验证激活）";
            }
        }
        catch (Exception ex)
        {
            SetStatus("浏览器验证失败：" + ex.Message);
        }
        finally
        {
            BtnBrowserVerify.IsEnabled = true;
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

        var note = string.IsNullOrEmpty(UpdateCheck.Note) ? string.Empty : $"　（{UpdateCheck.Note}）";

        if (UpdateCheck.LastError.Length > 0)
        {
            TxtUpdateStatus.Text = $"当前版本 {current} · 检查更新失败：{UpdateCheck.LastError}（可重试）" + note;
            BtnOpenReleases.Visibility = Visibility.Collapsed;
            return;
        }

        if (UpdateCheck.HasUpdate)
        {
            TxtUpdateStatus.Text =
                $"发现新版本 {UpdateCheck.LatestTag}（当前 {current}），点右侧打开 Releases 页面查看" + note;
            BtnOpenReleases.Visibility = Visibility.Visible;
        }
        else
        {
            TxtUpdateStatus.Text = (string.IsNullOrEmpty(UpdateCheck.LatestTag)
                ? $"当前版本 {current} · 未取到最新版本信息"
                : $"已是最新版本（{UpdateCheck.LatestTag}，当前 {current}）") + note;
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
