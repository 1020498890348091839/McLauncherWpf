using System.IO;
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
        // 单个 UI 异常不让整个启动器退出：记入崩溃日志后继续运行。
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // 后台线程 / 任务调度器上的未观测异常同样落盘，便于定位“进程悄悄退出”的问题。
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // 先恢复配置，再让 MainWindow 构造出来（游戏目录必须在任何路径计算前就位）。
        AppConfig.Load();
        if (!string.IsNullOrWhiteSpace(AppConfig.GameDir))
            McHelper.McDir = AppConfig.GameDir;

        base.OnStartup(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrash("DispatcherUnhandledException", e.Exception);
        e.Handled = true;
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        WriteCrash("AppDomain.UnhandledException", e.ExceptionObject as Exception);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrash("TaskScheduler.UnobservedTaskException", e.Exception);
        e.SetObserved();
    }

    /// <summary>把未处理异常追加到 .minecraft/logs/crash-*.log（不影响主流程）。</summary>
    private static void WriteCrash(string kind, Exception? ex)
    {
        try
        {
            var dir = Path.Combine(McHelper.McDir, "logs");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"crash-{DateTime.Now:yyyyMMdd}.log");
            File.AppendAllText(path,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {kind}{Environment.NewLine}" +
                $"{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            /* 崩溃日志写失败不再抛 */
        }

        System.Diagnostics.Debug.WriteLine($"[McLauncher] {kind}: {ex}");
    }
}
