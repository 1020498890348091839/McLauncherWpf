using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace McLauncherWpf.Pages;

/// <summary>设置页：游戏目录 / Java / 默认内存 / 默认下载源 / 深色模式，改动即时持久化。</summary>
public partial class SettingsPage : PageBase
{
    private bool _loading;

    public SettingsPage()
    {
        // 初始化期间 SelectedIndex/IsChecked 可能触发回写，抑制之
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
            SelectByText(CmbMem, AppConfig.Mem, 1);
            SelectByText(CmbSrc, AppConfig.Src, 1);

            if (TglDark.IsChecked != ThemeMgr.Dark)
                TglDark.IsChecked = ThemeMgr.Dark;
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>窗口关闭时兜底：把仍停留在输入框里的改动落盘。</summary>
    public void Flush()
    {
        if (_loading)
            return;

        Persist();
    }

    // ================= 持久化 =================
    private void Persist()
    {
        if (_loading)
            return;

        var dir = TxtGameDir.Text.Trim();
        if (dir.Length > 0)
        {
            AppConfig.GameDir = dir;
            McHelper.McDir = dir;
        }

        AppConfig.Java = TxtJava.Text.Trim();
        AppConfig.Mem = (CmbMem.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? AppConfig.Mem;
        AppConfig.Src = (CmbSrc.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? AppConfig.Src;

        AppConfig.Save();
        SetStatus("设置已保存");
    }

    private void OnPathChanged(object sender, RoutedEventArgs e) => Persist();

    private void OnOptionChanged(object sender, SelectionChangedEventArgs e) => Persist();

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
        }
    }
}
