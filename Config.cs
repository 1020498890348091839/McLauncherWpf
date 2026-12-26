using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace McLauncherWpf;

/// <summary>单个配置档：多账号 / 多套启动参数的组合。</summary>
public sealed class ProfileCfg
{
    public string Name { get; set; } = "默认";
    public string User { get; set; } = "Player";
    public string Ver { get; set; } = McHelper.DefaultVersion;
    public string Mem { get; set; } = "2G";
    public string Src { get; set; } = "BMCLAPI";

    /// <summary>登录方式：offline（离线）/ msa（正版 Microsoft 账号）。</summary>
    public string Type { get; set; } = "offline";

    /// <summary>正版档案 id（去横线小写）。</summary>
    public string Uuid { get; set; } = "";

    /// <summary>正版 Minecraft access_token（启动时直接使用）。</summary>
    public string AccessToken { get; set; } = "";

    /// <summary>Microsoft refresh_token（用于静默续期）。</summary>
    public string RefreshToken { get; set; } = "";

    /// <summary>AccessToken 过期时间（Unix 秒）。</summary>
    public long Expires { get; set; }
}

/// <summary>
/// config.json 持久化的启动器配置（静态单例）。
/// 启动时 <see cref="Load"/>，任何修改后调用 <see cref="Save"/>。
/// </summary>
public static class AppConfig
{
    public static readonly string CfgPath = @"D:\WINMISN\Project1111\McLauncherWpf\config.json";

    // ===== 顶层（旧键保留，与激活配置档保持镜像） =====
    public static string Ver = McHelper.DefaultVersion;
    public static string User = "Player";
    public static string Mem = "2G";
    public static string Src = "BMCLAPI";
    public static bool Dark;
    public static string GameDir = McHelper.DefaultMcDir;
    public static string Java = string.Empty;

    // ===== 下载 =====
    public static int DownloadConcurrency = 16;
    public static int DownloadLimitKB = 0;

    // ===== 额外启动参数 =====
    public static string JvmExtra = string.Empty;
    public static string GameExtra = string.Empty;

    // ===== Microsoft 正版登录 =====
    public static string MsClientId = string.Empty;
    public static string MsaAccessToken = string.Empty;
    public static string MsaRefreshToken = string.Empty;
    public static string MsaUuid = string.Empty;
    public static string MsaName = string.Empty;
    public static long MsaExpires;

    // ===== 赞助 =====
    public static bool Sponsor;
    public static string SponsorCode = string.Empty;

    // ===== 主题 =====
    /// <summary>强调色预设名：""(系统) / Blue / Purple / Green / Orange / Pink。</summary>
    public static string ThemeAccent = string.Empty;

    /// <summary>背景类型：Mica / Acrylic / None(纯色)。</summary>
    public static string ThemeBackdrop = "Mica";

    /// <summary>自定义背景图路径，空=不使用。</summary>
    public static string ThemeBgImage = string.Empty;

    // ===== 配置档 =====
    public static readonly List<ProfileCfg> Profiles = new();
    public static int ActiveProfile;

    /// <summary>是否选用 BMCLAPI 镜像下载。</summary>
    public static bool UseBmcl =>
        string.Equals(Src, "BMCLAPI", StringComparison.OrdinalIgnoreCase);

    /// <summary>当前激活配置档（保证至少有一个）。</summary>
    public static ProfileCfg Active
    {
        get
        {
            if (Profiles.Count == 0)
                Profiles.Add(new ProfileCfg());
            if (ActiveProfile < 0 || ActiveProfile >= Profiles.Count)
                ActiveProfile = 0;
            return Profiles[ActiveProfile];
        }
    }

    /// <summary>当前配置档是否为正版登录。</summary>
    public static bool ActiveIsMsa =>
        string.Equals(Active.Type, "msa", StringComparison.OrdinalIgnoreCase);

    /// <summary>赞助前最多 2 个配置档。</summary>
    public static int MaxProfiles => Sponsor ? int.MaxValue : 2;

    /// <summary>赞助前下载并发上限 8。</summary>
    public static int MaxConcurrency => Sponsor ? 32 : 8;

    /// <summary>赞助前只能用深浅色，强调色 / 背景定制需要赞助。</summary>
    public static bool CanCustomTheme => Sponsor;

    /// <summary>把激活配置档的值镜像到顶层（旧控件与旧键继续可用）。</summary>
    public static void SyncTopFromProfile()
    {
        var p = Active;
        Ver = p.Ver;
        User = p.User;
        Mem = p.Mem;
        Src = p.Src;
    }

    /// <summary>把顶层值写进激活配置档。</summary>
    public static void SyncProfileFromTop()
    {
        var p = Active;
        p.Ver = Ver;
        p.User = User;
        p.Mem = Mem;
        p.Src = Src;
    }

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

            // javaPath 是新键，Java 是旧键：新键优先
            var java = !string.IsNullOrWhiteSpace(c.JavaPath) ? c.JavaPath : c.Java;
            if (!string.IsNullOrWhiteSpace(java))
                Java = java.Trim();

            Dark = c.Dark;

            DownloadConcurrency = Math.Clamp(c.DownloadConcurrency, 1, 32);
            DownloadLimitKB = Math.Max(0, c.DownloadLimitKB);
            JvmExtra = c.JvmExtra ?? string.Empty;
            GameExtra = c.GameExtra ?? string.Empty;

            MsClientId = c.MsClientId ?? string.Empty;
            MsaAccessToken = c.MsaAccessToken ?? string.Empty;
            MsaRefreshToken = c.MsaRefreshToken ?? string.Empty;
            MsaUuid = c.MsaUuid ?? string.Empty;
            MsaName = c.MsaName ?? string.Empty;
            MsaExpires = c.MsaExpires;

            Sponsor = c.Sponsor;
            SponsorCode = c.SponsorCode ?? string.Empty;

            if (c.Theme != null)
            {
                ThemeAccent = c.Theme.Accent ?? string.Empty;
                ThemeBackdrop = string.IsNullOrWhiteSpace(c.Theme.Backdrop) ? "Mica" : c.Theme.Backdrop!;
                ThemeBgImage = c.Theme.BgImage ?? string.Empty;
            }

            Profiles.Clear();
            if (c.Profiles != null)
            {
                foreach (var p in c.Profiles)
                {
                    if (p != null)
                        Profiles.Add(p);
                }
            }

            // 兼容旧配置：没有 profiles 时用顶层值建一个默认档
            if (Profiles.Count == 0)
            {
                Profiles.Add(new ProfileCfg
                {
                    Name = "默认",
                    User = User,
                    Ver = Ver,
                    Mem = Mem,
                    Src = Src,
                    Type = "offline"
                });
                ActiveProfile = 0;
            }
            else
            {
                ActiveProfile = Math.Clamp(c.ActiveProfile, 0, Profiles.Count - 1);
            }

            // 激活档镜像到顶层，旧控件读到的就是当前档
            SyncTopFromProfile();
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
            // 顶层永远镜像激活档，保证旧键不落后
            SyncProfileFromTop();

            var c = new Cfg
            {
                Ver = Ver,
                User = User,
                Mem = Mem,
                Src = Src,
                Dark = Dark,
                GameDir = GameDir,
                JavaPath = Java,
                DownloadConcurrency = DownloadConcurrency,
                DownloadLimitKB = DownloadLimitKB,
                JvmExtra = JvmExtra,
                GameExtra = GameExtra,
                MsClientId = MsClientId,
                MsaAccessToken = MsaAccessToken,
                MsaRefreshToken = MsaRefreshToken,
                MsaUuid = MsaUuid,
                MsaName = MsaName,
                MsaExpires = MsaExpires,
                Sponsor = Sponsor,
                SponsorCode = SponsorCode,
                Theme = new ThemeCfg
                {
                    Accent = ThemeAccent,
                    Backdrop = ThemeBackdrop,
                    BgImage = ThemeBgImage
                },
                Profiles = Profiles,
                ActiveProfile = ActiveProfile
            };

            File.WriteAllText(CfgPath, JsonSerializer.Serialize(c,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            /* 写失败不阻断启动 */
        }
    }

    private sealed class ThemeCfg
    {
        [JsonPropertyName("accent")]
        public string? Accent { get; set; }

        [JsonPropertyName("backdrop")]
        public string? Backdrop { get; set; }

        [JsonPropertyName("bgImage")]
        public string? BgImage { get; set; }
    }

    private sealed class Cfg
    {
        public string Ver { get; set; } = McHelper.DefaultVersion;
        public string User { get; set; } = "Player";
        public string Mem { get; set; } = "2G";
        public string Src { get; set; } = "BMCLAPI";
        public bool Dark { get; set; }
        public string GameDir { get; set; } = McHelper.DefaultMcDir;

        /// <summary>旧键，仅用于向后兼容读取。</summary>
        public string Java { get; set; } = "";

        [JsonPropertyName("javaPath")]
        public string JavaPath { get; set; } = "";

        [JsonPropertyName("downloadConcurrency")]
        public int DownloadConcurrency { get; set; } = 16;

        [JsonPropertyName("downloadLimitKB")]
        public int DownloadLimitKB { get; set; }

        [JsonPropertyName("jvmExtra")]
        public string JvmExtra { get; set; } = "";

        [JsonPropertyName("gameExtra")]
        public string GameExtra { get; set; } = "";

        [JsonPropertyName("msClientId")]
        public string MsClientId { get; set; } = "";

        [JsonPropertyName("msa_access_token")]
        public string MsaAccessToken { get; set; } = "";

        [JsonPropertyName("msa_refresh_token")]
        public string MsaRefreshToken { get; set; } = "";

        [JsonPropertyName("msa_uuid")]
        public string MsaUuid { get; set; } = "";

        [JsonPropertyName("msa_name")]
        public string MsaName { get; set; } = "";

        [JsonPropertyName("msa_expires")]
        public long MsaExpires { get; set; }

        [JsonPropertyName("sponsor")]
        public bool Sponsor { get; set; }

        [JsonPropertyName("sponsorCode")]
        public string SponsorCode { get; set; } = "";

        [JsonPropertyName("theme")]
        public ThemeCfg? Theme { get; set; }

        [JsonPropertyName("profiles")]
        public List<ProfileCfg>? Profiles { get; set; }

        [JsonPropertyName("activeProfile")]
        public int ActiveProfile { get; set; }
    }
}
