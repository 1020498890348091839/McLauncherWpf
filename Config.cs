using System.IO;
using System.Text.Json;

namespace McLauncherWpf;

/// <summary>
/// config.json 持久化的启动器配置（静态单例）。
/// 启动时 <see cref="Load"/>，任何修改后调用 <see cref="Save"/>。
/// </summary>
public static class AppConfig
{
    public static readonly string CfgPath = @"D:\WINMISN\Project1111\McLauncherWpf\config.json";

    public static string Ver = McHelper.DefaultVersion;
    public static string User = "Player";
    public static string Mem = "2G";
    public static string Src = "BMCLAPI";
    public static bool Dark;
    public static string GameDir = McHelper.DefaultMcDir;
    public static string Java = string.Empty;

    /// <summary>是否选用 BMCLAPI 镜像下载。</summary>
    public static bool UseBmcl =>
        string.Equals(Src, "BMCLAPI", StringComparison.OrdinalIgnoreCase);

    /// <summary>读取 config.json。文件不存在或损坏时保持默认值。</summary>
    public static void Load()
    {
        try
        {
            if (!File.Exists(CfgPath))
                return;

            var c = JsonSerializer.Deserialize<Cfg>(File.ReadAllText(CfgPath));
            if (c is null)
                return;

            if (!string.IsNullOrWhiteSpace(c.Ver))
                Ver = c.Ver.Trim();
            if (!string.IsNullOrWhiteSpace(c.User))
                User = c.User.Trim();
            if (!string.IsNullOrWhiteSpace(c.Mem))
                Mem = c.Mem.Trim();
            if (!string.IsNullOrWhiteSpace(c.Src))
                Src = c.Src.Trim();
            if (!string.IsNullOrWhiteSpace(c.GameDir))
                GameDir = c.GameDir.Trim();
            if (!string.IsNullOrWhiteSpace(c.Java))
                Java = c.Java.Trim();

            Dark = c.Dark;
        }
        catch
        {
            /* 配置损坏时保持默认值 */
        }
    }

    /// <summary>写入 config.json。写失败不阻断启动。</summary>
    public static void Save()
    {
        try
        {
            var c = new Cfg
            {
                Ver = Ver,
                User = User,
                Mem = Mem,
                Src = Src,
                Dark = Dark,
                GameDir = GameDir,
                Java = Java
            };

            File.WriteAllText(CfgPath, JsonSerializer.Serialize(c));
        }
        catch
        {
            /* 写失败不阻断启动 */
        }
    }

    private sealed class Cfg
    {
        public string Ver { get; set; } = McHelper.DefaultVersion;
        public string User { get; set; } = "Player";
        public string Mem { get; set; } = "2G";
        public string Src { get; set; } = "BMCLAPI";
        public bool Dark { get; set; }
        public string GameDir { get; set; } = McHelper.DefaultMcDir;
        public string Java { get; set; } = "";
    }
}
