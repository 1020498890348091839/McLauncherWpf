using Wpf.Ui.Appearance;

namespace McLauncherWpf;

/// <summary>
/// 深浅色主题的唯一入口。标题栏开关与设置页开关都订阅 <see cref="Changed"/> 保持同步。
/// 订阅者在自己的 handler 里先比较当前值再 Apply，避免事件回环。
/// </summary>
public static class ThemeMgr
{
    public static bool Dark { get; private set; }

    public static event Action<bool>? Changed;

    public static void Apply(bool dark)
    {
        Dark = dark;
        ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light);
        Changed?.Invoke(dark);
    }
}
