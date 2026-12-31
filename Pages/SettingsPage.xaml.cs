using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace McLauncherWpf.Pages;

/// <summary>
/// 设置页：路径 / Java 选择器 / 默认值 / 账号与 client_id / 并发限速 /
/// 额外启动参数 / 日志查看 / 主题自定义，改动即时持久化。
/// </summary>
public partial class SettingsPage : PageBase
{
    private bool _loading;

    /// <summary>OnActivated 是否已跑过；没跑过时 Flush 不许用空控件覆盖配置。</summary>
    private bool _loaded;

    private bool _scanning;

    /// <summary>扫描到的本机 Java（路径 → 版本已探测）。</summary>
    private List<JavaScan.Entry> _javas = new();

    /// <summary>当前查看中的日志文件（清空时删除它）。</summary>
    private string _currentLog = string.Empty;

    public SettingsPage()
    {
        // 初始化期间 SelectedIndex/IsChecked/Slider Value 可能触发回写，抑制之
        _loading = true;
        try
        {
            InitializeComponent();
        }
        finally
        {
            _loading = false;
        }

        ThemeMgr.Changed += OnThemeChanged;
    }

    protected override TextBlock? StatusBlock => TxtStatus;

    public override void OnActivated()
    {
        _loading = true;
        try
        {
            TxtGameDir.Text = AppConfig.GameDir;
            TxtJava.Text = AppConfig.Java;
            TxtClientId.Text = AppConfig.MsClientId;
            TxtJvmExtra.Text = AppConfig.JvmExtra;
            TxtGameExtra.Text = AppConfig.GameExtra;
            TxtApiBase.Text = AppConfig.ApiBaseUrl;
            TxtLimitKB.Text = AppConfig.DownloadLimitKB.ToString();
            SelectByText(CmbMem, AppConfig.Mem, 1);
            SelectByText(CmbSrc, AppConfig.Src, 1);
            SelectByText(CmbAuth, AuthModeText(), 0);

            if (TglDark.IsChecked != ThemeMgr.Dark)
                TglDark.IsChecked = ThemeMgr.Dark;

            // 赞助门槛：并发上限（未赞助 8）与自定义主题开关
            SldConc.Maximum = AppConfig.MaxConcurrency;
            SldConc.Value = Math.Clamp(AppConfig.DownloadConcurrency, SldConc.Minimum, SldConc.Maximum);
            TxtConcVal.Text = ConcLabel();

            var canTheme = AppConfig.CanCustomTheme;
            CmbAccent.IsEnabled = canTheme;
            CmbBackdrop.IsEnabled = canTheme;
            TxtBgImage.IsEnabled = canTheme;
            BtnBgBrowse.IsEnabled = canTheme;
            BtnBgClear.IsEnabled = canTheme;

            SelectByText(CmbAccent, AccentName(AppConfig.ThemeAccent), 0);
            SelectByText(CmbBackdrop, BackdropName(AppConfig.ThemeBackdrop), 0);
            TxtBgImage.Text = AppConfig.ThemeBgImage;

            TxtJavaHint.Text = BuildJavaHint();

            // 开发者工具：仅开发者模式可见
            if (GrpDev is not null)
            {
                var dev = DevTools.Enabled;
                GrpDev.Visibility = dev ? Visibility.Visible : Visibility.Collapsed;
                if (dev)
                {
                    TxtDevReason.Text =
                        $"启用来源：{DevTools.EnabledReason}　·　dev 日志写入 .minecraft/logs/dev-*.log";
                    RefreshDevSummary();
                }
            }

            _loaded = true;
        }
        finally
        {
            _loading = false;
        }

        _ = ScanJavaAsync();
    }

    /// <summary>关于页版本号连点 5 次：跳到设置页并展开 dev 面板。</summary>
    public void ShowDevPanel()
    {
        if (!DevTools.Enabled)
            return;

        GrpDev.Visibility = Visibility.Visible;
        TxtDevReason.Text =
            $"启用来源：{DevTools.EnabledReason}　·　dev 日志写入 .minecraft/logs/dev-*.log";
        RefreshDevSummary();
        DevTools.Log("从关于页打开 dev 面板");

        try
        {
            ScrlSettings?.ScrollToEnd();
        }
        catch
        {
            /* 滚动失败不影响 */
        }
    }

    /// <summary>窗口关闭时兜底：把仍停留在输入框里的改动落盘。</summary>
    public void Flush()
    {
        if (_loading || !_loaded)
            return;

        Persist();
    }

    // ================= 持久化 =================
    private void Persist(bool quiet = false)
    {
        if (_loading || !_loaded)
            return;

        var dir = TxtGameDir.Text.Trim();
        if (dir.Length > 0)
        {
            AppConfig.GameDir = dir;
            McHelper.McDir = dir;
        }

        AppConfig.Java = TxtJava.Text.Trim();
        AppConfig.MsClientId = TxtClientId.Text.Trim();
        AppConfig.JvmExtra = TxtJvmExtra.Text.Trim();
        AppConfig.GameExtra = TxtGameExtra.Text.Trim();
        AppConfig.ApiBaseUrl = TxtApiBase.Text.Trim();
        AppConfig.Mem = (CmbMem.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? AppConfig.Mem;
        AppConfig.Src = (CmbSrc.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? AppConfig.Src;

        if (int.TryParse(TxtLimitKB.Text.Trim(), out var kb))
            AppConfig.DownloadLimitKB = Math.Max(0, kb);

        AppConfig.DownloadConcurrency =
            Math.Clamp((int)Math.Round(SldConc.Value), 1, AppConfig.MaxConcurrency);

        // 登录方式作用于当前配置档
        AppConfig.Active.Type = AuthModeValue(CmbAuth);

        AppConfig.Save();
        if (!quiet)
            SetStatus("设置已保存");
    }

    /// <summary>登录方式下拉 → 配置档 Type（offline / msa / yggdrasil）。</summary>
    private static string AuthModeValue(ComboBox box) =>
        (box.SelectedItem as ComboBoxItem)?.Content?.ToString() switch
        {
            "正版" => "msa",
            "第三方(Yggdrasil)" => "yggdrasil",
            _ => "offline"
        };

    /// <summary>当前配置档 Type → 登录方式下拉显示文本。</summary>
    private static string AuthModeText() =>
        AppConfig.ActiveIsMsa ? "正版"
        : AppConfig.ActiveIsYgg ? "第三方(Yggdrasil)"
        : "离线";

    private void OnPathChanged(object sender, RoutedEventArgs e)
    {
        Persist();
        TxtJavaHint.Text = BuildJavaHint();
    }

    private void OnOptionChanged(object sender, SelectionChangedEventArgs e) => Persist();

    // ================= 登录方式 =================
    private void OnAuthOption(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbAuth is null)
            return;

        var type = AuthModeValue(CmbAuth);
        AppConfig.Active.Type = type;
        AppConfig.Save();
        SetStatus(type switch
        {
            "msa" => "已切换为正版（请到「启动」页完成登录）",
            "yggdrasil" => "已切换为第三方皮肤站 Yggdrasil（请到「启动」页登录）",
            _ => "已切换为离线模式"
        });
    }

    // ================= 下载并发 / 限速 =================
    private string ConcLabel() =>
        $"{SldConc.Value:0} 并发{(AppConfig.Sponsor ? "" : "（未赞助上限 8）")}";

    private void OnConcChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || TxtConcVal is null)
            return;

        TxtConcVal.Text = ConcLabel();
        Persist(quiet: true);
    }

    // ================= Java 选择器 =================
    private async Task ScanJavaAsync()
    {
        if (_scanning)
            return;

        _scanning = true;
        try
        {
            SetStatus("扫描本机 Java...");
            var entries = await Task.Run(JavaScan.Scan);
            _javas = entries;

            var current = TxtJava.Text.Trim();

            // Items.Clear / Add 会触发 SelectionChanged（SelectedIndex → -1），
            // 必须整段包进 _loading，否则会把手动填的 Java 路径清掉
            _loading = true;
            try
            {
                CmbJava.Items.Clear();
                CmbJava.Items.Add("自动");
                foreach (var entry in entries)
                    CmbJava.Items.Add($"{entry.Path} ({entry.Version})");

                var idx = 0;
                for (var i = 0; i < entries.Count; i++)
                {
                    if (string.Equals(entries[i].Path, current, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i + 1;
                        break;
                    }
                }

                CmbJava.SelectedIndex = idx;
            }
            finally
            {
                _loading = false;
            }

            TxtJavaHint.Text = BuildJavaHint();
            SetStatus(entries.Count == 0
                ? "未扫描到本机 JDK，可在「Java 路径」手动输入 java.exe"
                : $"扫描到 {entries.Count} 个 Java，满足当前版本要求的会显示在提示里");
        }
        catch (Exception ex)
        {
            SetStatus("Java 扫描失败: " + ex.Message);
        }
        finally
        {
            _scanning = false;
        }
    }

    private void OnJavaScan(object sender, RoutedEventArgs e) => _ = ScanJavaAsync();

    private void OnJavaSelect(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbJava is null || TxtJava is null)
            return;

        var idx = CmbJava.SelectedIndex;
        if (idx < 0)
            return; // Items 重建过程中的瞬态 -1，不处理

        if (idx == 0)
        {
            // 「自动」：清掉手动路径，回退三级查找
            if (TxtJava.Text.Length > 0)
            {
                TxtJava.Text = string.Empty;
                Persist();
            }
        }
        else if (idx - 1 < _javas.Count)
        {
            TxtJava.Text = _javas[idx - 1].Path;
            Persist();
        }

        TxtJavaHint.Text = BuildJavaHint();
    }

    private string BuildJavaHint()
    {
        var ver = AppConfig.Ver;
        var path = TxtJava?.Text.Trim() ?? string.Empty;
        var target = path.Length > 0 ? path : LauncherCore.GetJava();
        var entry = _javas.Find(j => string.Equals(j.Path, target, StringComparison.OrdinalIgnoreCase));
        var version = entry?.Version ?? string.Empty;

        var head = version.Length > 0
            ? $"当前 Java {version}"
            : "当前 Java：自动选择（未在扫描结果中）";

        var rule = "1.21+ 需要 Java 21，1.17–1.20.4 需要 Java 17（仅提示不强制）";
        var specific = JavaScan.VersionHint(ver, version);

        return specific.Length > 0
            ? $"{head}　·　{specific}"
            : $"{head}　·　{ver}：{rule}";
    }

    // ================= 额外参数 =================
    // TxtJvmExtra / TxtGameExtra 走 LostFocus → OnPathChanged → Persist

    // ================= 日志查看器 =================
    private void OnLogView(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = Path.Combine(McHelper.McDir, "logs");
            var file = Directory.Exists(dir)
                ? Directory.GetFiles(dir, "launcher-*.log")
                    .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                    .FirstOrDefault()
                : null;

            if (file is null)
            {
                _currentLog = string.Empty;
                TxtLogView.Text = "暂无日志（启动一次游戏后会在 .minecraft/logs/ 生成）";
                SetStatus("没有找到启动日志");
                return;
            }

            // 只取末尾 200KB，避免超大日志卡住 UI
            const long cap = 200_000;
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var take = Math.Min(fs.Length, cap);
            fs.Seek(fs.Length - take, SeekOrigin.Begin);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            var body = sr.ReadToEnd();

            _currentLog = file;
            TxtLogView.Text =
                $"// {Path.GetFileName(file)}" +
                (take < fs.Length ? "（日志过大，仅显示末尾部分）" : string.Empty) +
                Environment.NewLine + body;

            SetStatus($"已加载日志：{Path.GetFileName(file)}");
        }
        catch (Exception ex)
        {
            SetStatus("读取日志失败: " + ex.Message);
        }
    }

    private void OnLogClear(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrEmpty(_currentLog) && File.Exists(_currentLog))
            {
                var name = Path.GetFileName(_currentLog);
                File.Delete(_currentLog);
                SetStatus($"已删除日志 {name}");
            }
            else
            {
                SetStatus("没有正在查看的日志可清空（先点「查看 / 刷新日志」）");
            }

            _currentLog = string.Empty;
            TxtLogView.Text = string.Empty;
        }
        catch (Exception ex)
        {
            SetStatus("清空日志失败: " + ex.Message);
        }
    }

    // ================= 主题 =================
    private static string AccentName(string value) => value switch
    {
        "Blue" => "蓝",
        "Purple" => "紫",
        "Green" => "绿",
        "Orange" => "橙",
        "Pink" => "粉",
        _ => "默认(系统)"
    };

    private static string AccentValue(ComboBox box) =>
        (box.SelectedItem as ComboBoxItem)?.Content?.ToString() switch
        {
            "蓝" => "Blue",
            "紫" => "Purple",
            "绿" => "Green",
            "橙" => "Orange",
            "粉" => "Pink",
            _ => string.Empty
        };

    private static string BackdropName(string value) => value switch
    {
        "None" => "纯色",
        "Acrylic" => "Acrylic",
        _ => "Mica"
    };

    private static string BackdropValue(ComboBox box) =>
        (box.SelectedItem as ComboBoxItem)?.Content?.ToString() switch
        {
            "纯色" => "None",
            "Acrylic" => "Acrylic",
            _ => "Mica"
        };

    private void OnAccentChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbAccent is null)
            return;

        if (!AppConfig.CanCustomTheme)
        {
            SetStatus("自定义强调色需要赞助解锁（关于页可赞助）");
            return;
        }

        AppConfig.ThemeAccent = AccentValue(CmbAccent);
        AppConfig.Save();
        ThemeMgr.ApplyCustom();
        SetStatus("已应用强调色");
    }

    private void OnBackdropChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbBackdrop is null)
            return;

        if (!AppConfig.CanCustomTheme)
        {
            SetStatus("自定义背景类型需要赞助解锁（关于页可赞助）");
            return;
        }

        AppConfig.ThemeBackdrop = BackdropValue(CmbBackdrop);
        AppConfig.Save();
        ThemeMgr.ApplyCustom();
        SetStatus("已应用背景类型");
    }

    private void OnBgPathChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || TxtBgImage is null)
            return;

        if (!AppConfig.CanCustomTheme)
            return;

        var path = TxtBgImage.Text.Trim();
        if (path == AppConfig.ThemeBgImage)
            return;

        AppConfig.ThemeBgImage = path;
        AppConfig.Save();
        ThemeMgr.ApplyCustom();
        SetStatus(path.Length == 0 ? "已清除背景图" : "已应用背景图");
    }

    private void OnBgBrowse(object sender, RoutedEventArgs e)
    {
        if (!AppConfig.CanCustomTheme)
        {
            SetStatus("自定义背景图需要赞助解锁（关于页可赞助）");
            return;
        }

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择背景图",
            Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.webp|所有文件|*.*"
        };

        if (dlg.ShowDialog() == true)
        {
            TxtBgImage.Text = dlg.FileName;
            OnBgPathChanged(sender, e);
        }
    }

    private void OnBgClear(object sender, RoutedEventArgs e)
    {
        if (TxtBgImage.Text.Length == 0)
        {
            SetStatus("当前没有背景图");
            return;
        }

        TxtBgImage.Text = string.Empty;
        OnBgPathChanged(sender, e);
    }

    // ================= 深色模式 =================
    private void OnThemeChanged(bool dark)
    {
        // 回环保护：值已经一致时不再写回 IsChecked
        if (TglDark.IsChecked != dark)
            TglDark.IsChecked = dark;
    }

    private void OnDarkChanged(object sender, RoutedEventArgs e)
    {
        var dark = TglDark.IsChecked == true;
        if (dark == ThemeMgr.Dark)
            return;

        ThemeMgr.Apply(dark);
        AppConfig.Dark = dark;
        AppConfig.Save();
        SetStatus(dark ? "已切换到深色模式" : "已切换到浅色模式");
    }

    // ================= 浏览 =================
    private void OnBrowseDir(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择游戏目录",
            InitialDirectory = Directory.Exists(TxtGameDir.Text) ? TxtGameDir.Text : null
        };

        if (dlg.ShowDialog() == true)
        {
            TxtGameDir.Text = dlg.FolderName;
            Persist();
        }
    }

    private void OnBrowseJava(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择 java.exe",
            Filter = "java.exe|java.exe|可执行文件|*.exe|所有文件|*.*",
            FileName = "java.exe"
        };

        if (dlg.ShowDialog() == true)
        {
            TxtJava.Text = dlg.FileName;
            Persist();
            TxtJavaHint.Text = BuildJavaHint();
        }
    }

    // ================= 开发者工具 =================
    /// <summary>非开发者模式时拦截 dev 按钮。</summary>
    private bool GuardDev()
    {
        if (DevTools.Enabled)
            return true;

        SetStatus("需以开发者模式启动（MCLAUNCHER_DEV=1 / Dev 命名 exe / DEBUG 构建）");
        return false;
    }

    private void DevOut(string msg)
    {
        TxtDevOut.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}");
        TxtDevOut.ScrollToEnd();
        DevTools.Log(msg);
    }

    /// <summary>config 摘要（敏感值 MaskSecret 打码）+ 启动参数预览。</summary>
    private void RefreshDevSummary()
    {
        var p = AppConfig.Active;
        var sb = new StringBuilder();
        sb.AppendLine($"时间 {DateTime.Now:yyyy-MM-dd HH:mm:ss}　启用来源 {DevTools.EnabledReason}");
        sb.AppendLine($"GameDir={McHelper.McDir}");
        sb.AppendLine("Java=" + (string.IsNullOrWhiteSpace(AppConfig.Java)
            ? "自动 → " + LauncherCore.GetJava()
            : AppConfig.Java));
        sb.AppendLine($"Ver={AppConfig.Ver}　User={AppConfig.User}　Mem={AppConfig.Mem}　Src={AppConfig.Src}");
        sb.AppendLine($"profile[{AppConfig.ActiveProfile}]={p.Name}　type={p.Type}　uuid={p.Uuid}");
        sb.AppendLine($"client_id={AppConfig.MsClientId}（公共客户端标识，非密钥，不打码）");
        sb.AppendLine($"msa_access_token={Secret.MaskSecret(AppConfig.MsaAccessToken)}");
        sb.AppendLine($"msa_refresh_token={Secret.MaskSecret(AppConfig.MsaRefreshToken)}");
        sb.AppendLine($"profile.access={Secret.MaskSecret(p.AccessToken)}　refresh={Secret.MaskSecret(p.RefreshToken)}");
        sb.AppendLine($"ygg.server={p.YggAuthserver}　ygg.user={p.YggUser}");
        sb.AppendLine($"ygg.access={Secret.MaskSecret(p.YggAccessToken)}　ygg.client={Secret.MaskSecret(p.YggClientToken)}");
        sb.AppendLine($"sponsor={AppConfig.Sponsor}　sponsorHash={Secret.MaskSecret(AppConfig.SponsorHash)}　sponsorCode(旧键)={Secret.MaskSecret(AppConfig.SponsorCode)}");
        sb.AppendLine($"apiBaseUrl={(string.IsNullOrWhiteSpace(AppConfig.ApiBaseUrl) ? "(空 = 本地逻辑)" : AppConfig.ApiBaseUrl)}");
        sb.AppendLine($"machineId={McHelper.MachineId}");
        sb.AppendLine($"concurrency={AppConfig.DownloadConcurrency}　limitKB={AppConfig.DownloadLimitKB}");
        TxtDevSummary.Text = sb.ToString().TrimEnd();

        TxtDevArgs.Text = LauncherCore.PreviewArgs();
        DevTools.Log("刷新 dev 摘要");
    }

    private async void OnDevCheckUpdate(object sender, RoutedEventArgs e)
    {
        if (!GuardDev())
            return;

        var btn = sender as Button;
        if (btn is not null)
            btn.IsEnabled = false;

        try
        {
            var (has, tag, err) = await UpdateCheck.CheckAsync();
            var note = UpdateCheck.Note.Length > 0 ? $"　（{UpdateCheck.Note}）" : string.Empty;
            var msg = (err.Length > 0
                ? $"检查更新失败：{err}"
                : has
                    ? $"发现新版本 {tag}（当前 {UpdateCheck.CurrentVersion}）"
                    : $"已是最新版本（{tag}，当前 {UpdateCheck.CurrentVersion}）") + note;
            DevOut(msg);
            SetStatus(msg);
        }
        finally
        {
            if (btn is not null)
                btn.IsEnabled = true;
        }
    }

    private async void OnDevManifest(object sender, RoutedEventArgs e)
    {
        if (!GuardDev())
            return;

        try
        {
            var (list, note) = await Manifest.LoadAsync(AppConfig.UseBmcl);
            DevOut($"重新拉清单：{note}，共 {list.Count} 个版本");
            SetStatus("已重新拉取版本清单");
        }
        catch (Exception ex)
        {
            DevOut("拉清单失败：" + ex.Message);
            SetStatus("拉清单失败：" + ex.Message);
        }
    }

    private async void OnDevSpeed(object sender, RoutedEventArgs e)
    {
        if (!GuardDev())
            return;

        async Task<long> TestAsync(string url)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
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

        var official = await TestAsync(McHelper.ManifestUrl);
        var bmcl = await TestAsync(McHelper.BmclManifestUrl);
        var msg = $"测速 — Official: {(official < 0 ? "失败" : official + " ms")}" +
                  $" | BMCLAPI: {(bmcl < 0 ? "失败" : bmcl + " ms")}";
        DevOut(msg);
        SetStatus(msg);
    }

    private void OnDevScanJava(object sender, RoutedEventArgs e)
    {
        if (!GuardDev())
            return;

        DevOut("手动触发 Java 扫描");
        _ = ScanJavaAsync();
    }

    private void OnDevProfiles(object sender, RoutedEventArgs e)
    {
        if (!GuardDev())
            return;

        var lines = AppConfig.Profiles.Select((p, i) =>
            $"{i}{(i == AppConfig.ActiveProfile ? "*" : " ")} {p.Name}　type={p.Type}　ver={p.Ver}" +
            $"　user={p.User}　msaToken={Secret.MaskSecret(p.AccessToken)}" +
            $"　yggToken={Secret.MaskSecret(p.YggAccessToken)}");

        DevOut("配置档列表：" + Environment.NewLine + string.Join(Environment.NewLine, lines));
    }

    private void OnDevOpenLogs(object sender, RoutedEventArgs e)
    {
        if (!GuardDev())
            return;

        var dir = Path.Combine(McHelper.McDir, "logs");
        DevTools.OpenExplorer(dir);
        DevOut("打开日志目录：" + dir);
    }

    private void OnDevOpenConfig(object sender, RoutedEventArgs e)
    {
        if (!GuardDev())
            return;

        DevTools.OpenExplorer(AppConfig.CfgPath);
        DevOut("打开 config 目录：" + Path.GetDirectoryName(AppConfig.CfgPath));
    }

    private void OnDevClearCache(object sender, RoutedEventArgs e)
    {
        if (!GuardDev())
            return;

        var n = DevTools.ClearDownloadCache();
        DevOut($"已清除 {n} 个 *.tmp 下载残留");
        SetStatus($"已清除 {n} 个下载缓存残留");
    }
}
