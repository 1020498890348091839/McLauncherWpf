using System.IO;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace McLauncherWpf;

/// <summary>
/// 主题的唯一入口：深浅色、强调色、背景类型（Mica / Acrylic / 纯色）、背景图。
/// 标题栏开关与设置页开关都订阅 <see cref="Changed"/> 保持同步；
/// 强调色 / 背景配置改动后额外广播 <see cref="CustomChanged"/>，由窗口重挂 backdrop 与背景图。
/// 订阅者在自己的 handler 里先比较当前值再 Apply，避免事件回环。
/// </summary>
public static class ThemeMgr
{
    public static bool Dark { get; private set; }

    /// <summary>深浅色切换（参数为新值是否深色）。</summary>
    public static event Action<bool>? Changed;

    /// <summary>强调色 / 背景类型 / 背景图配置变化。</summary>
    public static event Action? CustomChanged;

    /// <summary>应用深浅色（连带重新应用 backdrop 与强调色，保证不被系统色覆盖）。</summary>
    public static void Apply(bool dark)
    {
        Dark = dark;
        ApplicationThemeManager.Apply(
            dark ? ApplicationTheme.Dark : ApplicationTheme.Light,
            ResolveBackdrop(),
            updateAccent: true);
        ApplyAccent();
        Changed?.Invoke(dark);
    }

    /// <summary>强调色 / 背景类型 / 背景图被设置页改动后调用。</summary>
    public static void ApplyCustom()
    {
        ApplicationThemeManager.Apply(
            Dark ? ApplicationTheme.Dark : ApplicationTheme.Light,
            ResolveBackdrop(),
            updateAccent: true);
        ApplyAccent();
        CustomChanged?.Invoke();
    }

    /// <summary>
    /// 最终生效的 backdrop：有背景图时覆盖为 None（图压住 Mica），
    /// 配置为「纯色」时也是 None（由窗口自己铺主题底色）。
    /// </summary>
    public static WindowBackdropType ResolveBackdrop()
    {
        if (!string.IsNullOrWhiteSpace(AppConfig.ThemeBgImage) &&
            File.Exists(AppConfig.ThemeBgImage))
            return WindowBackdropType.None;

        return AppConfig.ThemeBackdrop switch
        {
            "Acrylic" => WindowBackdropType.Acrylic,
            "None" => WindowBackdropType.None,
            _ => WindowBackdropType.Mica
        };
    }

    /// <summary>把配置的强调色预设刷进 WPF-UI 的 accent 资源（空 = 跟随系统）。</summary>
    private static void ApplyAccent()
    {
        var accent = AccentRgb(AppConfig.ThemeAccent);
        if (accent is null)
            ApplicationAccentColorManager.ApplySystemAccent();
        else
            ApplicationAccentColorManager.Apply(accent.Value, ApplicationThemeManager.GetAppTheme());
    }

    /// <summary>预设强调色：蓝 / 紫 / 绿 / 橙 / 粉（Windows 系强调色，深浅色下都清晰）。</summary>
    private static Color? AccentRgb(string name) => name switch
    {
        "Blue" => Color.FromRgb(0x00, 0x67, 0xC0),
        "Purple" => Color.FromRgb(0x74, 0x4D, 0xA9),
        "Green" => Color.FromRgb(0x10, 0x7C, 0x10),
        "Orange" => Color.FromRgb(0xCA, 0x50, 0x10),
        "Pink" => Color.FromRgb(0xC2, 0x39, 0xB3),
        _ => null
    };
}
