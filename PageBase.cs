using System.Windows;
using System.Windows.Controls;

namespace McLauncherWpf;

/// <summary>全局互斥：同一时间只允许一个页面跑下载 / 检查类任务。</summary>
public static class Busy
{
    public static bool Active;
}

/// <summary>
/// 内嵌页面基类：统一状态栏与进度条的跨线程访问（后台线程绝不直接读 UI 控件），
/// 并提供页面级 + 全局的忙碌互斥。
/// </summary>
public abstract class PageBase : UserControl
{
    private bool _busy;

    /// <summary>状态文字控件，子类覆写为自己的 x:Name TextBlock；没有状态栏的页面保持 null。</summary>
    protected virtual TextBlock? StatusBlock => null;

    /// <summary>进度条；没有进度条的页面保持 null。</summary>
    protected virtual ProgressBar? Progress => null;

    /// <summary>进度条所在的整块（含百分比文字）；默认就是进度条本身。</summary>
    protected virtual UIElement? ProgressHost => Progress;

    /// <summary>百分比文字；没有则保持 null。</summary>
    protected virtual TextBlock? PercentBlock => null;

    /// <summary>切换到本页时由窗口外壳调用，用于重读配置 / 刷新数据。</summary>
    public virtual void OnActivated()
    {
    }

    /// <summary>
    /// 带 Owner 的确认框：主窗口是无边框窗口，不指定 Owner 时 MessageBox 可能被压到窗口背后。
    /// </summary>
    protected static MessageBoxResult Confirm(string text, string title, MessageBoxImage image)
    {
        var owner = Application.Current?.MainWindow;
        return owner is null
            ? MessageBox.Show(text, title, MessageBoxButton.OKCancel, image)
            : MessageBox.Show(owner, text, title, MessageBoxButton.OKCancel, image);
    }

    /// <summary>进入忙碌状态；已有任务在跑时返回 false 并给出提示。</summary>
    protected bool TryBeginBusy(string busyMessage = "正在处理，请稍候")
    {
        if (_busy || Busy.Active)
        {
            SetStatus(busyMessage);
            return false;
        }

        _busy = true;
        Busy.Active = true;
        return true;
    }

    protected void EndBusy()
    {
        _busy = false;
        Busy.Active = false;
    }

    protected void SetStatus(string text) =>
        RunOnUi(() =>
        {
            var block = StatusBlock;
            if (block != null)
                block.Text = text;
        });

    protected void SetProgress(double percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        RunOnUi(() =>
        {
            var bar = Progress;
            if (bar != null)
                bar.Value = percent;

            var label = PercentBlock;
            if (label != null)
                label.Text = percent.ToString("0") + "%";
        });
    }

    protected void ShowProgress(bool show)
    {
        var visibility = show ? Visibility.Visible : Visibility.Collapsed;
        RunOnUi(() =>
        {
            var host = ProgressHost;
            if (host != null)
                host.Visibility = visibility;
        });
    }

    private void RunOnUi(Action action)
    {
        if (Dispatcher.CheckAccess())
            action();
        else
            Dispatcher.Invoke(action);
    }

    /// <summary>按文本选中 ComboBoxItem；找不到时落到兜底下标。</summary>
    protected static void SelectByText(ComboBox box, string? text, int fallbackIndex)
    {
        for (var i = 0; i < box.Items.Count; i++)
        {
            if (box.Items[i] is ComboBoxItem item &&
                string.Equals(item.Content?.ToString(), text, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedIndex = i;
                return;
            }
        }

        box.SelectedIndex = fallbackIndex;
    }
}
