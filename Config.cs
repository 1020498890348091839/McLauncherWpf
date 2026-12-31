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

    // ===== Yggdrasil 外置登录（第三方皮肤站） =====

    /// <summary>authserver API 地址，如 https://littleskin.cn/api/yggdrasil。</summary>
    [JsonPropertyName("yggAuthserver")]
    public string YggAuthserver { get; set; } = "";

    /// <summary>外置账号（皮肤站昵称 / 档案名）。</summary>
    [JsonPropertyName("yggUser")]
    public string YggUser { get; set; } = "";

    /// <summary>外置档案 id（去横线小写）。</summary>
    [JsonPropertyName("yggUuid")]
    public string YggUuid { get; set; } = "";

    /// <summary>Yggdrasil accessToken（保存时 DPAPI 加密，读取时解密）。</summary>
    [JsonPropertyName("ygg_access_token")]
    public string YggAccessToken { get; set; } = "";

    /// <summary>Yggdrasil clientToken（保存时 DPAPI 加密）。</summary>
    [JsonPropertyName("ygg_client_token")]
    public string YggClientToken { get; set; } = "";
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

    // ===== 自建服务端 API（空 = 走现有本地 / GitHub 逻辑） =====
    public static string ApiBaseUrl = string.Empty;

    // ===== Microsoft 正版登录 =====
    public static string MsClientId = string.Empty;
    public static string MsaAccessToken = string.Empty;
    public static string MsaRefreshToken = string.Empty;
    public static string MsaUuid = string.Empty;
    public static string MsaName = string.Empty;
    public static long MsaExpires;

    // ===== 赞助 =====
    public static bool Sponsor;

    /// <summary>旧版明文字段：保留兼容读取，新激活流程不再写入激活码明文。</summary>
    public static string SponsorCode = string.Empty;

    /// <summary>已激活激活码的 SHA-256（内存为 hex；写入 config.json 时 DPAPI 加密为 dpapi: 前缀）。</summary>
    public static string SponsorHash = string.Empty;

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

    /// <summary>当前配置档是否为第三方皮肤站（Yggdrasil）登录。</summary>
    public static bool ActiveIsYgg =>
        string.Equals(Active.Type, "yggdrasil", StringComparison.OrdinalIgnoreCase);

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
            ApiBaseUrl = c.ApiBaseUrl ?? string.Empty;

            MsClientId = c.MsClientId ?? string.Empty;
            // token：DPAPI 解密；解密失败按未登录处理并清空
            MsaAccessToken = Secret.Open(c.MsaAccessToken);
            MsaRefreshToken = Secret.Open(c.MsaRefreshToken);
            MsaUuid = c.MsaUuid ?? string.Empty;
            MsaName = c.MsaName ?? string.Empty;
            MsaExpires = c.MsaAccessToken is { Length: > 0 } && MsaAccessToken.Length == 0
                ? 0
                : c.MsaExpires;

            Sponsor = c.Sponsor;
            SponsorCode = c.SponsorCode ?? string.Empty;
            // 激活码哈希：DPAPI 解密；失败按未激活哈希处理（sponsor 布尔值仍按配置读取）
            SponsorHash = Secret.Open(c.SponsorHash);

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

            // token：DPAPI 解密（顶层 + 配置档）；失败按未登录处理并清空
            foreach (var p in Profiles)
            {
                p.AccessToken = Secret.Open(p.AccessToken);
                p.RefreshToken = Secret.Open(p.RefreshToken);
                p.YggAccessToken = Secret.Open(p.YggAccessToken);
                p.YggClientToken = Secret.Open(p.YggClientToken);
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
                ApiBaseUrl = ApiBaseUrl,
                MsClientId = MsClientId,
                MsaAccessToken = Secret.Protect(MsaAccessToken),
                MsaRefreshToken = Secret.Protect(MsaRefreshToken),
                MsaUuid = MsaUuid,
                MsaName = MsaName,
                MsaExpires = MsaExpires,
                Sponsor = Sponsor,
                SponsorCode = SponsorCode,
                SponsorHash = Secret.Protect(SponsorHash),
                Theme = new ThemeCfg
                {
                    Accent = ThemeAccent,
                    Backdrop = ThemeBackdrop,
                    BgImage = ThemeBgImage
                },
                Profiles = Profiles.Select(CloneForSave).ToList(),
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

    /// <summary>
    /// 落盘用的配置档副本：Yggdrasil token 在这里 DPAPI 加密，
    /// 内存中的 <see cref="Profiles"/> 保持明文供运行时使用。
    /// </summary>
    private static ProfileCfg CloneForSave(ProfileCfg p) => new()
    {
        Name = p.Name,
        User = p.User,
        Ver = p.Ver,
        Mem = p.Mem,
        Src = p.Src,
        Type = p.Type,
        Uuid = p.Uuid,
        AccessToken = Secret.Protect(p.AccessToken),
        RefreshToken = Secret.Protect(p.RefreshToken),
        Expires = p.Expires,
        YggAuthserver = p.YggAuthserver,
        YggUser = p.YggUser,
        YggUuid = p.YggUuid,
        YggAccessToken = Secret.Protect(p.YggAccessToken),
        YggClientToken = Secret.Protect(p.YggClientToken)
    };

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

        [JsonPropertyName("apiBaseUrl")]
        public string ApiBaseUrl { get; set; } = "";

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

        /// <summary>旧版明文激活码键：仅为兼容历史配置保留，新激活不再写入。</summary>
        [JsonPropertyName("sponsorCode")]
        public string SponsorCode { get; set; } = "";

        /// <summary>激活成功时写入的激活码 SHA-256（Secret.Protect 加密，含 dpapi: 前缀）。</summary>
        [JsonPropertyName("sponsorHash")]
        public string SponsorHash { get; set; } = "";

        [JsonPropertyName("theme")]
        public ThemeCfg? Theme { get; set; }

        [JsonPropertyName("profiles")]
        public List<ProfileCfg>? Profiles { get; set; }

        [JsonPropertyName("activeProfile")]
        public int ActiveProfile { get; set; }
    }
}
