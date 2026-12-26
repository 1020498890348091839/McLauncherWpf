using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using McLauncherWpf.Pages;
using Wpf.Ui.Controls;

namespace McLauncherWpf;

/// <summary>
/// 一体化窗口外壳：无系统边框 + 自绘标题栏 + 左导航右内容。
/// 版本列表 / 下载 / 设置 / 关于都是内嵌页面，不弹新窗口。
/// </summary>
public partial class MainWindow : FluentWindow
{
    private const int WM_GETMINMAXINFO = 0x0024;
    private const int WM_NCHITTEST = 0x0084;

    private const int HTLEFT = 10;
    private const int HTRIGHT = 11;
    private const int HTTOP = 12;
    private const int HTTOPLEFT = 13;
    private const int HTTOPRIGHT = 14;
    private const int HTBOTTOM = 15;
    private const int HTBOTTOMLEFT = 16;
    private const int HTBOTTOMRIGHT = 17;

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int ResizeBorder = 6;

    private HomePage? _home;
    private VersionListPage? _versions;
    private DownloadPage? _download;
    private ModsPage? _mods;
    private SettingsPage? _settings;
    private AboutPage? _about;

    public MainWindow()
    {
        InitializeComponent();

        // 标题栏开关与设置页开关都走 ThemeMgr，保证两处状态一致
        ThemeMgr.Changed += OnThemeChanged;
        ThemeMgr.CustomChanged += OnCustomThemeChanged;
        ThemeMgr.Apply(AppConfig.Dark);
        OnCustomThemeChanged();

        // 首次选中「启动」会触发 OnNavChanged，把启动页装进 Host
        Nav.SelectedIndex = 0;

        // 启动时异步检查更新（失败静默，结果在关于页 / 首页副标题提示）
        _ = UpdateCheck.CheckAsync();
    }

    // ================= 页面切换 =================
    private void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Host is null)
            return;

        var tag = (Nav?.SelectedItem as ListBoxItem)?.Tag as string;
        if (string.IsNullOrEmpty(tag))
            return;

        PageBase? page = tag switch
        {
            "home" => _home ??= new HomePage(),
            "versions" => _versions ??= new VersionListPage(),
            "download" => _download ??= new DownloadPage(),
            "mods" => _mods ??= new ModsPage(),
            "settings" => _settings ??= new SettingsPage(),
            "about" => _about ??= new AboutPage(),
            _ => null
        };

        if (page is null)
            return;

        Host.Content = page;
        page.OnActivated();

        // 淡入
        Host.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0d, 1d, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
    }

    // ================= 深浅色 =================
    private void OnThemeChanged(bool dark)
    {
        if (TxtTheme is null)
            return;

        if (TglDark.IsChecked != dark)
            TglDark.IsChecked = dark;

        TxtTheme.Text = dark ? "浅色" : "深色";
        IcoTheme.Symbol = dark
            ? Wpf.Ui.Controls.SymbolRegular.WeatherSunny20
            : Wpf.Ui.Controls.SymbolRegular.WeatherMoon20;
    }

    private void OnDarkChanged(object sender, RoutedEventArgs e)
    {
        var dark = TglDark.IsChecked == true;

        // 回环保护：值已经是目标主题时不再 Apply
        if (dark == ThemeMgr.Dark)
            return;

        ThemeMgr.Apply(dark);
        AppConfig.Dark = dark;
        AppConfig.Save();
    }

    /// <summary>强调色 / 背景类型 / 背景图配置变化：重挂 backdrop 与背景图。</summary>
    private void OnCustomThemeChanged()
    {
        if (RootGrid is null || BgImage is null)
            return;

        var backdrop = ThemeMgr.ResolveBackdrop();
        WindowBackdropType = backdrop;

        // 背景图：有效才显示，加载失败回退为纯色
        var img = AppConfig.ThemeBgImage;
        if (!string.IsNullOrWhiteSpace(img) && File.Exists(img))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(Path.GetFullPath(img));
                bmp.EndInit();
                BgImage.Source = bmp;
                BgImage.Visibility = Visibility.Visible;
            }
            catch
            {
                BgImage.Source = null;
                BgImage.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            BgImage.Source = null;
            BgImage.Visibility = Visibility.Collapsed;
        }

        // backdrop 关闭（纯色 / 背景图）时窗口自己铺主题底色，否则透明露出桌面
        if (backdrop == Wpf.Ui.Controls.WindowBackdropType.None)
            RootGrid.SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        else
            RootGrid.Background = null;
    }

    // ================= 标题栏 =================
    private void OnTitleBarDown(object sender, MouseButtonEventArgs e)
    {
        // 点在按钮 / 开关上时不抢它的点击
        if (IsInteractive(e.OriginalSource as DependencyObject))
            return;

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private static bool IsInteractive(DependencyObject? current)
    {
        while (current != null)
        {
            if (current is ButtonBase)
                return true;

            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (IcoMax is null || IcoRestore is null)
            return;

        var maximized = WindowState == WindowState.Maximized;
        IcoMax.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        IcoRestore.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        // 把还停留在输入框里的改动落盘
        _home?.Flush();
        _settings?.Flush();
        AppConfig.Save();
    }

    // ================= 无边框窗口的非客户区 =================
    protected override void OnSourceInitialized(EventArgs e)
    {
        // 先走基类，让 WPF-UI / WindowChrome 挂它们自己的钩子（最大化贴工作区等），
        // 再挂我们自己的兜底钩子：WM_NCHITTEST 边缘拉伸 + WM_GETMINMAXINFO。
        base.OnSourceInitialized(e);

        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)
                     ?? PresentationSource.FromVisual(this) as HwndSource;
        source?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_NCHITTEST && WindowState == WindowState.Normal)
            return HitTestResizeBorder(hwnd, lParam, ref handled);

        if (msg == WM_GETMINMAXINFO)
            ApplyWorkAreaMaxSize(hwnd, lParam, ref handled);

        return IntPtr.Zero;
    }

    /// <summary>边缘 6px 视为可拉伸（WindowChrome 缺席时的兜底）。</summary>
    private static IntPtr HitTestResizeBorder(IntPtr hwnd, IntPtr lParam, ref bool handled)
    {
        var rect = new RECT();
        if (!GetWindowRect(hwnd, ref rect))
            return IntPtr.Zero;

        var packed = lParam.ToInt64();
        var x = (short)(packed & 0xFFFF);
        var y = (short)((packed >> 16) & 0xFFFF);

        var onLeft = x < rect.left + ResizeBorder;
        var onRight = x >= rect.right - ResizeBorder;
        var onTop = y < rect.top + ResizeBorder;
        var onBottom = y >= rect.bottom - ResizeBorder;

        int hit;
        if (onTop && onLeft) hit = HTTOPLEFT;
        else if (onTop && onRight) hit = HTTOPRIGHT;
        else if (onBottom && onLeft) hit = HTBOTTOMLEFT;
        else if (onBottom && onRight) hit = HTBOTTOMRIGHT;
        else if (onLeft) hit = HTLEFT;
        else if (onRight) hit = HTRIGHT;
        else if (onTop) hit = HTTOP;
        else if (onBottom) hit = HTBOTTOM;
        else return IntPtr.Zero;

        handled = true;
        return (IntPtr)hit;
    }

    /// <summary>最大化时贴住工作区，避免盖住任务栏。</summary>
    private static void ApplyWorkAreaMaxSize(IntPtr hwnd, IntPtr lParam, ref bool handled)
    {
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);

        if (monitor != IntPtr.Zero)
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref mi))
            {
                mmi.ptMaxPosition.x = Math.Abs(mi.rcWork.left - mi.rcMonitor.left);
                mmi.ptMaxPosition.y = Math.Abs(mi.rcWork.top - mi.rcMonitor.top);
                mmi.ptMaxSize.x = mi.rcWork.right - mi.rcWork.left;
                mmi.ptMaxSize.y = mi.rcWork.bottom - mi.rcWork.top;
            }
        }

        Marshal.StructureToPtr(mmi, lParam, false);
        handled = true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTAPI
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINTAPI ptReserved;
        public POINTAPI ptMaxSize;
        public POINTAPI ptMaxPosition;
        public POINTAPI ptMinTrackSize;
        public POINTAPI ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, ref RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
}
