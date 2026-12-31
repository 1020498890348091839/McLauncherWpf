using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace McLauncherWpf.Pages;

/// <summary>
/// 启动页：配置档（多账号）/ 版本 / 用户名 / 内存 / 下载源 / 离线·正版登录 + 启动与资源维护按钮。
/// </summary>
public partial class HomePage : PageBase
{
    private bool _versionsLoaded;
    private bool _versionsLoading;

    /// <summary>
    /// XAML 初始化 / OnActivated 回填 / 配置档切换期间为 true。
    /// 这些阶段 ComboBox 的 SelectedIndex 会触发 SelectionChanged → PersistHome，
    /// 而此时命名控件可能还没赋值（NRE），或回填顺序会用旧值覆盖刚读进来的配置。
    /// </summary>
    private bool _loading;

    /// <summary>设备码登录的取消句柄（null = 没有登录在进行）。</summary>
    private CancellationTokenSource? _authCts;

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
        RefreshProfileList();

        // 回填期间抑制 PersistHome：否则 CmbMem 先回填会触发 PersistHome，
        // 用尚未回填的 CmbSrc 默认值把 config 里的下载源覆盖掉。
        _loading = true;
        try
        {
            CmbVer.Text = AppConfig.Ver;
            TxtUser.Text = AppConfig.User;
            SelectByText(CmbMem, AppConfig.Mem, 1);
            SelectByText(CmbSrc, AppConfig.Src, 1);
            SelectByText(CmbAuth, AuthModeText(), 0);
            FillYggFields();

            // 登录进行中保留设备码面板，否则收起
            if (_authCts is null)
                GrpDevice.Visibility = Visibility.Collapsed;

            GrpYgg.Visibility = AppConfig.ActiveIsYgg ? Visibility.Visible : Visibility.Collapsed;
            if (TxtYggHint is not null)
            {
                TxtYggHint.Text = MainWindow.IsRunAsAdmin()
                    ? "⚠ 当前以管理员身份运行，拖拽可能被系统拦截，请手动填写服务端地址。登录成功会自动下载 authlib-injector 到 .minecraft/libraries/authlib-injector/，启动时自动注入 -javaagent。"
                    : "登录成功会自动下载 authlib-injector 到 .minecraft/libraries/authlib-injector/，启动时自动注入 -javaagent；也可把皮肤站的注入卡片拖到窗口导入服务端地址。";
            }

            UpdateAccountState();
            UpdateSub();
        }
        finally
        {
            _loading = false;
        }

        if (!_versionsLoaded && !_versionsLoading)
            _ = LoadVersionsAsync();
    }

    /// <summary>登录方式下拉当前配置档对应的显示文本。</summary>
    private static string AuthModeText() =>
        AppConfig.ActiveIsMsa ? "正版"
        : AppConfig.ActiveIsYgg ? "第三方(Yggdrasil)"
        : "离线";

    /// <summary>把配置档里的 Yggdrasil 服务端 / 账号回填进输入框。</summary>
    private void FillYggFields()
    {
        if (TxtYggServer is null || TxtYggUser is null)
            return;

        var p = AppConfig.Active;
        TxtYggServer.Text = p.YggAuthserver;
        TxtYggUser.Text = p.YggUser;
        if (TxtYggPass is not null)
            TxtYggPass.Password = string.Empty;
    }

    /// <summary>主窗口拖拽导入服务端地址后同步到输入框与状态栏（当前在启动页时）。</summary>
    public void ApplyYggServer(string api) =>
        Dispatcher.Invoke(() =>
        {
            if (TxtYggServer is not null)
                TxtYggServer.Text = api;
            SetStatus($"已通过拖拽导入 Yggdrasil 服务端：{api}");
        });

    /// <summary>版本列表页下载完新版本后触发，让首页下次激活时重新拉清单。</summary>
    private void OnVersionsChanged() => _versionsLoaded = false;

    // ================= 配置档 =================
    private void RefreshProfileList()
    {
        _loading = true;
        try
        {
            CmbProfile.Items.Clear();
            foreach (var p in AppConfig.Profiles)
                CmbProfile.Items.Add(p.Name);

            if (AppConfig.Profiles.Count > 0)
                CmbProfile.SelectedIndex =
                    Math.Clamp(AppConfig.ActiveProfile, 0, AppConfig.Profiles.Count - 1);
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbProfile is null)
            return;

        var idx = CmbProfile.SelectedIndex;
        if (idx < 0 || idx >= AppConfig.Profiles.Count || idx == AppConfig.ActiveProfile)
            return;

        // 当前控件值先落进旧档（Save 会镜像顶层 → 旧激活档）
        PersistHome();

        AppConfig.ActiveProfile = idx;
        AppConfig.SyncTopFromProfile();
        AppConfig.Save();

        _loading = true;
        try
        {
            CmbVer.Text = AppConfig.Ver;
            TxtUser.Text = AppConfig.User;
            SelectByText(CmbMem, AppConfig.Mem, 1);
            SelectByText(CmbSrc, AppConfig.Src, 1);
            SelectByText(CmbAuth, AuthModeText(), 0);
            FillYggFields();
            GrpYgg.Visibility = AppConfig.ActiveIsYgg ? Visibility.Visible : Visibility.Collapsed;
            UpdateAccountState();
            UpdateSub();
        }
        finally
        {
            _loading = false;
        }

        SetStatus($"已切换到配置档「{AppConfig.Active.Name}」");
    }

    private void OnProfileNew(object sender, RoutedEventArgs e)
    {
        if (AppConfig.Profiles.Count >= AppConfig.MaxProfiles)
        {
            SetStatus(AppConfig.Sponsor
                ? $"配置档数量已达上限（{AppConfig.MaxProfiles}）"
                : "未赞助最多 2 个配置档，赞助后可解锁更多（关于页可赞助）");
            return;
        }

        string? name;
        try
        {
            name = PromptText("新建配置档", "配置档名称：", $"配置档 {AppConfig.Profiles.Count + 1}");
        }
        catch (Exception ex)
        {
            SetStatus("打开新建对话框失败: " + ex.Message);
            return;
        }

        if (string.IsNullOrEmpty(name))
            return;

        // 先把当前控件写进旧档，再创建新档
        PersistHome();

        var top = AppConfig.Active;
        AppConfig.Profiles.Add(new ProfileCfg
        {
            Name = name,
            User = AppConfig.User,
            Ver = AppConfig.Ver,
            Mem = AppConfig.Mem,
            Src = AppConfig.Src,
            Type = top.Type
        });
        AppConfig.ActiveProfile = AppConfig.Profiles.Count - 1;
        AppConfig.Save();

        RefreshProfileList();
        UpdateAccountState();
        UpdateSub();
        SetStatus($"已新建配置档「{name}」");
    }

    private void OnProfileDel(object sender, RoutedEventArgs e)
    {
        if (AppConfig.Profiles.Count <= 1)
        {
            SetStatus("至少保留一个配置档");
            return;
        }

        var p = AppConfig.Active;
        var ok = Confirm(
            $"确定删除配置档「{p.Name}」？\n（只删配置档，不删游戏文件）",
            "删除配置档",
            MessageBoxImage.Question);

        if (ok != MessageBoxResult.OK)
            return;

        var idx = AppConfig.ActiveProfile;
        AppConfig.Profiles.RemoveAt(idx);
        AppConfig.ActiveProfile = Math.Clamp(idx, 0, AppConfig.Profiles.Count - 1);
        AppConfig.SyncTopFromProfile();
        AppConfig.Save();

        RefreshProfileList();
        UpdateAccountState();
        UpdateSub();
        SetStatus("已删除配置档");
    }

    /// <summary>简单的模态输入框（WPF 内置 Window，不引入第三方）。</summary>
    private static string? PromptText(string title, string label, string initial)
    {
        var win = new Window
        {
            Title = title,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Application.Current.MainWindow,
            Background = System.Windows.Media.Brushes.White
        };

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = label,
            Margin = new Thickness(0, 0, 0, 6),
            Foreground = System.Windows.Media.Brushes.Black
        });

        var box = new TextBox { Text = initial, Margin = new Thickness(0, 0, 0, 4) };
        root.Children.Add(box);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };

        var okBtn = new Button { Content = "确定", IsDefault = true, MinWidth = 76, Margin = new Thickness(0, 0, 8, 0) };
        var cancelBtn = new Button { Content = "取消", IsCancel = true, MinWidth = 76 };
        okBtn.Click += (_, _) => win.DialogResult = true;
        row.Children.Add(okBtn);
        row.Children.Add(cancelBtn);
        root.Children.Add(row);

        win.Content = root;
        box.SelectAll();
        box.Focus();

        if (win.ShowDialog() != true)
            return null;

        var text = box.Text.Trim();
        return text.Length == 0 ? null : text;
    }

    // ================= 离线 / 正版 / 第三方 =================
    private void OnAuthChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbAuth is null)
            return;

        var sel = (CmbAuth.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "离线";
        var p = AppConfig.Active;

        if (sel == "第三方(Yggdrasil)")
        {
            p.Type = "yggdrasil";
            AppConfig.Save();
            CancelDeviceFlow();
            GrpDevice.Visibility = Visibility.Collapsed;
            GrpYgg.Visibility = Visibility.Visible;
            UpdateAccountState();
            SetStatus("已切换为第三方皮肤站（Yggdrasil），请填写服务端地址并登录");
            return;
        }

        var msa = sel == "正版";
        p.Type = msa ? "msa" : "offline";
        AppConfig.Save();
        GrpYgg.Visibility = Visibility.Collapsed;
        UpdateAccountState();

        if (!msa)
        {
            CancelDeviceFlow();
            SetStatus("已切换为离线模式");
            return;
        }

        // 已有可用 token：直接视为已登录；否则发起设备码登录
        var token = !string.IsNullOrWhiteSpace(p.AccessToken) ? p.AccessToken : AppConfig.MsaAccessToken;
        var expires = p.Expires > 0 ? p.Expires : AppConfig.MsaExpires;
        if (!string.IsNullOrWhiteSpace(token) &&
            expires > DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60)
        {
            SetStatus($"已登录正版：{AppConfig.MsaName}");
            return;
        }

        _ = StartDeviceLoginAsync();
    }

    private void OnLoginClick(object sender, RoutedEventArgs e)
    {
        if (AppConfig.ActiveIsYgg)
        {
            OnYggLogin(sender, e);
            return;
        }

        if (!AppConfig.ActiveIsMsa)
        {
            // 切到正版会自动触发 OnAuthChanged → 发起登录
            SelectByText(CmbAuth, "正版", 1);
            return;
        }

        _ = StartDeviceLoginAsync();
    }

    // ================= Yggdrasil 第三方登录 =================
    private void OnYggPreset(object sender, RoutedEventArgs e)
    {
        TxtYggServer.Text = Yggdrasil.LittleSkinPreset;
        OnYggChanged(sender, e);
        SetStatus("已填入 LittleSkin 预设地址，点「登录」继续");
    }

    private void OnYggChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || !AppConfig.ActiveIsYgg)
            return;

        var p = AppConfig.Active;
        p.YggAuthserver = TxtYggServer.Text.Trim();
        p.YggUser = TxtYggUser.Text.Trim();
        AppConfig.Save();
    }

    private async void OnYggLogin(object sender, RoutedEventArgs e)
    {
        var server = TxtYggServer.Text.Trim();
        var user = TxtYggUser.Text.Trim();
        var pass = TxtYggPass?.Password ?? string.Empty;

        if (server.Length == 0 || user.Length == 0 || pass.Length == 0)
        {
            SetStatus("请填写皮肤站服务端地址、账号与密码");
            return;
        }

        if (!TryBeginBusy("Yggdrasil 登录中..."))
            return;

        try
        {
            var resolved = await Yggdrasil.ResolveServerAsync(server, SetStatus);
            if (resolved.Length == 0)
            {
                SetStatus("服务端地址为空");
                return;
            }

            var result = await Yggdrasil.AuthenticateAsync(resolved, user, pass, SetStatus);

            // 落盘：服务端地址规范化结果 + 档案信息 + token（Save 时 DPAPI 加密）
            var p = AppConfig.Active;
            p.Type = "yggdrasil";
            p.YggAuthserver = resolved;
            p.YggUser = result.Name;
            p.YggUuid = result.Uuid;
            p.YggAccessToken = result.AccessToken;
            p.YggClientToken = result.ClientToken;
            AppConfig.Save();

            // 首次使用自动下载 authlib-injector；失败只提示手动放置，不回滚登录
            try
            {
                await Yggdrasil.EnsureInjectorAsync(SetStatus);
            }
            catch (AuthException injEx)
            {
                await Dispatcher.InvokeAsync(() =>
                    SetStatus($"Yggdrasil 登录成功：{result.Name}，但 {injEx.Message}"));
                return;
            }

            await Dispatcher.InvokeAsync(() =>
            {
                UpdateAccountState();
                TxtYggPass!.Password = string.Empty;
            });

            SetStatus($"Yggdrasil 登录成功：{result.Name}（{resolved}）");
        }
        catch (AuthException ex)
        {
            SetStatus($"Yggdrasil 登录失败（{ex.Step}）：{ex.Message}");
        }
        catch (Exception ex)
        {
            SetStatus("Yggdrasil 登录失败：" + ex.Message);
        }
        finally
        {
            EndBusy();
        }
    }

    private async Task StartDeviceLoginAsync()
    {
        var clientId = Auth.EffectiveClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            SetStatus("未配置 client_id：请到「设置」页填写 Microsoft 应用的 client_id 后再登录");
            return;
        }

        if (!TryBeginBusy("正在登录，请稍候"))
            return;

        _authCts = new CancellationTokenSource();
        var ct = _authCts.Token;

        try
        {
            var session = await Auth.LoginInteractiveAsync(
                clientId,
                onCode: dc => Dispatcher.Invoke(() =>
                {
                    TxtUserCode.Text = dc.UserCode;
                    TxtUri.Text = dc.VerificationUri;
                    TxtDeviceStatus.Text =
                        $"代码约 {Math.Max(1, dc.ExpiresIn / 60)} 分钟内有效，请尽快在浏览器完成验证";
                    GrpDevice.Visibility = Visibility.Visible;
                }),
                status: SetStatus,
                ct);

            Auth.SaveSession(session);

            await Dispatcher.InvokeAsync(() =>
            {
                GrpDevice.Visibility = Visibility.Collapsed;
                UpdateAccountState();
            });

            SetStatus($"正版登录成功：{session.Name}（档案 {session.Uuid}）");
        }
        catch (OperationCanceledException)
        {
            await Dispatcher.InvokeAsync(() => GrpDevice.Visibility = Visibility.Collapsed);
            SetStatus("登录已取消");
        }
        catch (AuthException ex)
        {
            var msg = $"登录失败（{ex.Step}）：{ex.Message}";

            // 404：账号未拥有 Minecraft Java 版 → 不保存 token、不留在正版模式
            if (ex.Message == Auth.MsgNoMcProfile)
                RevertToOfflineAfterNoProfile();

            SetStatus(msg);
            await Dispatcher.InvokeAsync(() =>
            {
                if (GrpDevice.Visibility == Visibility.Visible)
                    TxtDeviceStatus.Text = msg;
            });
        }
        catch (Exception ex)
        {
            SetStatus("登录失败：" + ex.Message);
        }
        finally
        {
            _authCts?.Dispose();
            _authCts = null;
            EndBusy();
        }
    }

    private void CancelDeviceFlow()
    {
        try
        {
            _authCts?.Cancel();
        }
        catch
        {
            /* 已释放 */
        }
    }

    private void OnCancelDevice(object sender, RoutedEventArgs e) => CancelDeviceFlow();

    private void OnOpenUri(object sender, RoutedEventArgs e)
    {
        var uri = TxtUri.Text.Trim();
        if (uri.Length == 0)
        {
            SetStatus("还没有拿到验证地址，请稍候");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus("无法打开浏览器：" + ex.Message);
        }
    }

    private void UpdateAccountState()
    {
        if (TxtAccount is null)
            return;

        var p = AppConfig.Active;
        if (AppConfig.ActiveIsYgg)
        {
            var hasYgg = !string.IsNullOrWhiteSpace(p.YggAccessToken);
            TxtAccount.Text = hasYgg
                ? $"Yggdrasil：{p.YggUser}"
                : "Yggdrasil：未登录";
        }
        else if (AppConfig.ActiveIsMsa)
        {
            var hasToken = !string.IsNullOrWhiteSpace(p.AccessToken);
            var name = !string.IsNullOrWhiteSpace(AppConfig.MsaName)
                ? AppConfig.MsaName
                : hasToken ? p.Uuid : "未登录";
            TxtAccount.Text = hasToken ? $"正版：{name}" : "正版：未登录";
        }
        else
        {
            TxtAccount.Text = $"离线：{p.User}";
        }

        if (BtnLogin is not null)
            BtnLogin.Content = AppConfig.ActiveIsYgg ? "Yggdrasil 登录" : "正版登录";
    }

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

        // Yggdrasil 输入框：仅在第三方模式下回写，避免空框清掉已存配置
        if (AppConfig.ActiveIsYgg && TxtYggServer is not null)
        {
            AppConfig.Active.YggAuthserver = TxtYggServer.Text.Trim();
            AppConfig.Active.YggUser = TxtYggUser.Text.Trim();
        }

        AppConfig.Save();
        UpdateSub();
    }

    private void UpdateSub()
    {
        if (TxtSub is null)
            return;

        var text =
            $"当前版本 {AppConfig.Ver}　·　玩家 {AppConfig.User}　·　内存 -Xmx{AppConfig.Mem}　·　{AppConfig.Src}";

        if (UpdateCheck.HasUpdate)
            text += $"　·　发现新版本 {UpdateCheck.LatestTag}";

        TxtSub.Text = text;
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
    private async void OnLaunch(object sender, RoutedEventArgs e)
    {
        if (Busy.Active)
        {
            SetStatus("正在下载，请稍候");
            return;
        }

        PersistHome();

        var ver = AppConfig.Ver;
        var user = AppConfig.User;
        var mem = AppConfig.Mem;

        SetStatus("准备启动...");
        try
        {
            // 正版模式内部会先确保 token 可用（过期自动续期），失败抛 AuthException
            var msg = await LauncherCore.LaunchAsync(ver, user, mem, SetStatus);
            SetStatus(msg);
        }
        catch (AuthException ex)
        {
            // 404（未拥有 Minecraft Java 版）：不保存 token、回离线，可重试或切回离线
            if (ex.Message == Auth.MsgNoMcProfile)
                RevertToOfflineAfterNoProfile();

            SetStatus($"登录失败（{ex.Step}）：{ex.Message}");
        }
        catch (Exception ex)
        {
            SetStatus("启动失败: " + ex.Message);
        }
    }

    /// <summary>
    /// 正版登录 / 启动遇到 404（未拥有 Minecraft Java 版）时的回退：
    /// 什么都不保存的前提下把配置档切回离线、下拉同步回「离线」，
    /// 允许重新发起正版登录重试，或继续用离线模式。
    /// 已有可用正版会话（token 未过期）时不回退。
    /// </summary>
    private void RevertToOfflineAfterNoProfile()
    {
        var p = AppConfig.Active;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var token = !string.IsNullOrWhiteSpace(p.AccessToken) ? p.AccessToken : AppConfig.MsaAccessToken;
        var expires = p.Expires > 0 ? p.Expires : AppConfig.MsaExpires;
        if (!string.IsNullOrWhiteSpace(token) && expires > now + 60)
            return; // 已有可用正版会话，不动登录方式

        p.Type = "offline";
        AppConfig.Save();

        try
        {
            Dispatcher.Invoke(() =>
            {
                _loading = true;
                try
                {
                    if (CmbAuth is not null)
                        SelectByText(CmbAuth, "离线", 0);
                    GrpDevice.Visibility = Visibility.Collapsed;
                    UpdateAccountState();
                }
                finally
                {
                    _loading = false;
                }
            });
        }
        catch
        {
            /* 窗口已关闭：只保证配置回退，UI 不强求 */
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
