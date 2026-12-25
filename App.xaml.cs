using System.Windows;
using System.Windows.Threading;

namespace McLauncherWpf;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    public App()
    {
        // 单个 UI 异常不让整个启动器退出：记入调试输出后继续运行。
        DispatcherUnhandledException += OnDispatcherUnhandledException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // 先恢复配置，再让 MainWindow 构造出来（游戏目录必须在任何路径计算前就位）。
        AppConfig.Load();
        if (!string.IsNullOrWhiteSpace(AppConfig.GameDir))
            McHelper.McDir = AppConfig.GameDir;

        base.OnStartup(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        System.Diagnostics.Debug.WriteLine("[McLauncher] 未处理异常: " + e.Exception);
        e.Handled = true;
    }
}
