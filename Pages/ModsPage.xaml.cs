using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace McLauncherWpf.Pages;

/// <summary>mods 列表项（绑定到 DataTemplate 的只读快照）。</summary>
public sealed class ModItem
{
    /// <summary>文件名（禁用时带 .disabled 后缀）。</summary>
    public string Name { get; init; } = string.Empty;

    public string FullPath { get; init; } = string.Empty;

    /// <summary>来源：全局 mods / 当前版本专属。</summary>
    public string Source { get; init; } = string.Empty;

    public long Size { get; init; }

    public bool Enabled => !Name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);

    /// <summary>去掉 .disabled 的显示名。</summary>
    public string BaseName =>
        Enabled ? Name : Name[..^".disabled".Length];

    public string SizeText => FormatSize(Size);

    public string StateText => Enabled ? "已启用" : "已禁用";

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1024 * 1024)
            return $"{bytes / 1024.0 / 1024.0:0.0} MB";
        if (bytes >= 1024)
            return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes} B";
    }
}

/// <summary>Mods 页：扫描 / 启用 / 禁用 / 删除 / 打开目录。</summary>
public partial class ModsPage : PageBase
{
    public ModsPage() => InitializeComponent();

    protected override TextBlock? StatusBlock => TxtStatus;

    public override void OnActivated()
    {
        if (Busy.Active)
            return;

        _ = RefreshAsync();
    }

    // ================= 扫描 =================
    private async void OnRefresh(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (!TryBeginBusy("正在扫描 mods，请稍候"))
            return;

        try
        {
            SetStatus("扫描 mods 目录...");
            var items = await Task.Run(ScanMods);

            LstMods.ItemsSource = items;
            TxtEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            SetStatus(items.Count == 0
                ? "没有找到 mod（两个 mods 目录为空）"
                : $"共 {items.Count} 个 mod：{Count(items, true)} 启用 / {Count(items, false)} 禁用");
        }
        catch (Exception ex)
        {
            SetStatus("扫描失败: " + ex.Message);
        }
        finally
        {
            EndBusy();
        }
    }

    private static int Count(IReadOnlyList<ModItem> items, bool enabled) =>
        items.Count(i => i.Enabled == enabled);

    /// <summary>扫 .minecraft/mods 与 .minecraft/versions/&lt;当前版本&gt;/mods。</summary>
    private static List<ModItem> ScanMods()
    {
        var dirs = new List<(string dir, string source)>
        {
            (Path.Combine(McHelper.McDir, "mods"), "全局"),
            (Path.Combine(McHelper.McDir, "versions", AppConfig.Ver, "mods"), AppConfig.Ver)
        };

        var list = new List<ModItem>();

        foreach (var (dir, source) in dirs)
        {
            try
            {
                if (!Directory.Exists(dir))
                    continue;

                foreach (var file in Directory.GetFiles(dir))
                {
                    var name = Path.GetFileName(file);
                    if (!name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) &&
                        !name.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var fi = new FileInfo(file);
                    list.Add(new ModItem
                    {
                        Name = name,
                        FullPath = file,
                        Source = source,
                        Size = fi.Length
                    });
                }
            }
            catch
            {
                /* 单个目录不可访问时跳过 */
            }
        }

        return list
            .OrderBy(i => i.Source, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.BaseName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ================= 操作 =================
    private ModItem? Selected => LstMods.SelectedItem as ModItem;

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        var mod = Selected;
        if (mod is null)
        {
            SetStatus("请先在列表中选择一个 mod");
            return;
        }

        try
        {
            var target = mod.Enabled
                ? mod.FullPath + ".disabled"
                : mod.FullPath[..^".disabled".Length];

            if (File.Exists(target))
            {
                SetStatus($"无法改名：{Path.GetFileName(target)} 已存在");
                return;
            }

            File.Move(mod.FullPath, target);
            SetStatus(mod.Enabled ? $"已禁用 {mod.BaseName}" : $"已启用 {mod.BaseName}");
            _ = RefreshAsync();
        }
        catch (Exception ex)
        {
            SetStatus("操作失败: " + ex.Message);
        }
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        var mod = Selected;
        if (mod is null)
        {
            SetStatus("请先在列表中选择一个 mod");
            return;
        }

        var ok = Confirm(
            $"确定删除 {mod.BaseName}？\n（直接删除，不进回收站）",
            "删除 mod",
            MessageBoxImage.Warning);

        if (ok != MessageBoxResult.OK)
            return;

        try
        {
            File.Delete(mod.FullPath);
            SetStatus($"已删除 {mod.BaseName}");
            _ = RefreshAsync();
        }
        catch (Exception ex)
        {
            SetStatus("删除失败: " + ex.Message);
        }
    }

    private void OnOpenDir(object sender, RoutedEventArgs e)
    {
        var mod = Selected;
        try
        {
            if (mod is not null && File.Exists(mod.FullPath))
            {
                // 带文件选中地打开所在目录
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{mod.FullPath}\"",
                    UseShellExecute = false
                });
            }
            else
            {
                var dir = Path.Combine(McHelper.McDir, "mods");
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo
                {
                    FileName = dir,
                    UseShellExecute = true
                });
            }

            SetStatus("已在资源管理器中打开");
        }
        catch (Exception ex)
        {
            SetStatus("打开目录失败: " + ex.Message);
        }
    }
}
