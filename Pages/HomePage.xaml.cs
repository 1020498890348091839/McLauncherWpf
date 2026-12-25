using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace McLauncherWpf.Pages;

/// <summary>启动页：版本 / 用户名 / 内存 / 下载源 + 启动与资源维护按钮。</summary>
public partial class HomePage : PageBase
{
    private bool _versionsLoaded;
    private bool _versionsLoading;

    /// <summary>
    /// XAML 初始化 / OnActivated 回填期间为 true。
    /// 这两个阶段 ComboBox 的 SelectedIndex 会触发 SelectionChanged → PersistHome，
    /// 而此时命名控件可能还没赋值（NRE），或回填顺序会用旧值覆盖刚读进来的配置。
    /// </summary>
    private bool _loading;

    public HomePage()
    {
        _loading = true;
        try
        {
            InitializeComponent();
        }
        finally
        {
            _loading = false;
        }

        VersionListPage.VersionsChanged += OnVersionsChanged;
    }

    protected override TextBlock? StatusBlock => TxtStatus;

    protected override ProgressBar Progress => Pgb;

    protected override TextBlock PercentBlock => TxtPercent;

    protected override UIElement ProgressHost => GrpProgress;

    public override void OnActivated()
    {
        // 回填期间抑制 PersistHome：否则 CmbMem 先回填会触发 PersistHome，
        // 用尚未回填的 CmbSrc 默认值把 config 里的下载源覆盖掉。
        _loading = true;
        try
        {
            CmbVer.Text = AppConfig.Ver;
            TxtUser.Text = AppConfig.User;
            SelectByText(CmbMem, AppConfig.Mem, 1);
            SelectByText(CmbSrc, AppConfig.Src, 1);
            UpdateSub();
        }
        finally
        {
            _loading = false;
        }

        if (!_versionsLoaded && !_versionsLoading)
            _ = LoadVersionsAsync();
    }

    /// <summary>版本列表页下载完新版本后触发，让首页下次激活时重新拉清单。</summary>
    private void OnVersionsChanged() => _versionsLoaded = false;

    // ================= 读写控件 =================
    private void PersistHome()
    {
        // 构造 / 回填期间直接跳过；控件未就绪时也不读
        if (_loading || CmbVer is null || TxtUser is null ||
            CmbMem is null || CmbSrc is null || TxtSub is null)
            return;

        AppConfig.Ver = string.IsNullOrWhiteSpace(CmbVer.Text)
            ? McHelper.DefaultVersion
            : CmbVer.Text.Trim();
        AppConfig.User = string.IsNullOrWhiteSpace(TxtUser.Text) ? "Player" : TxtUser.Text.Trim();
        AppConfig.Mem = (CmbMem.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "2G";
        AppConfig.Src = (CmbSrc.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "BMCLAPI";

        AppConfig.Save();
        UpdateSub();
    }

    private void UpdateSub()
    {
        TxtSub.Text = $"当前版本 {AppConfig.Ver}　·　玩家 {AppConfig.User}　·　内存 -Xmx{AppConfig.Mem}　·　{AppConfig.Src}";
    }

    private void OnHomeLostFocus(object sender, RoutedEventArgs e) => PersistHome();

    private void OnHomeOption(object sender, SelectionChangedEventArgs e) => PersistHome();

    /// <summary>窗口关闭时兜底：把仍停留在输入框里的改动落盘。</summary>
    public void Flush() => PersistHome();

    // ================= 版本清单 =================
    private async Task LoadVersionsAsync()
    {
        _versionsLoading = true;
        try
        {
            // 启动页：官方源优先，失败回退镜像
            var (list, note) = await Manifest.LoadAsync(preferMirror: false);
            var ids = list.Select(v => v.Id).ToList();

            await Dispatcher.InvokeAsync(() =>
            {
                var keep = string.IsNullOrWhiteSpace(CmbVer.Text) ? AppConfig.Ver : CmbVer.Text.Trim();

                CmbVer.Items.Clear();
                foreach (var id in ids)
                    CmbVer.Items.Add(id);

                CmbVer.Text = keep;
                CmbVer.IsDropDownOpen = false;

                _versionsLoaded = true;
                SetStatus($"{note}（当前 {keep}）");
            });
        }
        catch (Exception ex)
        {
            SetStatus($"版本清单加载失败：{ex.Message}（保留默认 {McHelper.DefaultVersion}）");
        }
        finally
        {
            _versionsLoading = false;
        }
    }

    // ================= 按钮 =================
    private void OnLaunch(object sender, RoutedEventArgs e)
    {
        if (Busy.Active)
        {
            SetStatus("正在下载，请稍候");
            return;
        }

        PersistHome();

        try
        {
            SetStatus(LauncherCore.Launch(AppConfig.Ver, AppConfig.User, AppConfig.Mem));
        }
        catch (Exception ex)
        {
            SetStatus("启动失败: " + ex.Message);
        }
    }

    private async void OnCheck(object sender, RoutedEventArgs e)
    {
        if (!TryBeginBusy("正在检查，请稍候"))
            return;

        SetStatus("检查资源中...");
        try
        {
            var ver = AppConfig.Ver;
            var report = await Task.Run(() => LauncherCore.CheckResources(ver));
            SetStatus(report);
        }
        catch (Exception ex)
        {
            SetStatus("检查失败: " + ex.Message);
        }
        finally
        {
            EndBusy();
        }
    }

    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        if (!TryBeginBusy())
            return;

        PersistHome();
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

    private async void OnSpeed(object sender, RoutedEventArgs e)
    {
        if (!TryBeginBusy("正在测速，请稍候"))
            return;

        SetStatus("测速中...");

        async Task<long> TestAsync(string url)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                _ = await McHelper.Http.GetStringAsync(url, cts.Token);
                sw.Stop();
                return sw.ElapsedMilliseconds;
            }
            catch
            {
                return -1;
            }
        }

        try
        {
            var official = await TestAsync(McHelper.ManifestUrl);
            var bmcl = await TestAsync(McHelper.BmclManifestUrl);

            var msg = $"测速 — Official: {(official < 0 ? "失败" : official + " ms")}" +
                      $" | BMCLAPI: {(bmcl < 0 ? "失败" : bmcl + " ms")}";

            if (official >= 0 && bmcl >= 0)
            {
                var pickBmcl = bmcl < official;
                CmbSrc.SelectedIndex = pickBmcl ? 1 : 0;
                msg += pickBmcl ? " → 已切换 BMCLAPI" : " → 已切换 Official";
            }

            SetStatus(msg);
        }
        catch (Exception ex)
        {
            SetStatus("测速失败: " + ex.Message);
        }
        finally
        {
            EndBusy();
        }
    }
}
