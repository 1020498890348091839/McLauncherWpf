# McLauncherWpf

Windows 桌面端 Minecraft Java 启动器，采用 PCL 风格 Fluent UI，支持离线 / 正版登录、版本下载、资源补缺、Mods 管理、Java 选择与主题自定义。

## 目录

- [1. 项目简介](#1-项目简介)
- [2. 功能列表](#2-功能列表)
- [3. 界面截图](#3-界面截图)
- [4. 环境要求](#4-环境要求)
- [5. 构建与运行](#5-构建与运行)
- [6. 正版登录说明](#6-正版登录说明)
- [7. 配置说明（config.json）](#7-配置说明configjson)
- [8. 已知限制](#8-已知限制)
- [9. 赞助说明](#9-赞助说明)
- [10. 致谢与许可](#10-致谢与许可)

## 1. 项目简介

McLauncherWpf 是一个用 .NET 11 + WPF + WPF-UI 编写的 Windows 桌面 Minecraft Java 启动器，界面风格接近 PCL，提供离线 / Microsoft 正版登录、版本下载与资源补缺、Mods 管理、Java 选择器、多配置档、主题自定义等能力；除 WPF-UI 外不依赖任何第三方库（HTTP、JSON、加密、模态输入框均使用 .NET 内置实现）。

## 2. 功能列表

| 功能 | 说明 |
| --- | --- |
| 启动游戏 | 组装 JVM / 游戏参数并拉起 Java 进程，自动补齐缺失资源，状态栏显示启动结果 |
| 版本列表 | 拉取官方版本清单，支持筛选，可直接下载指定版本（含快照） |
| 下载补缺 | 扫描当前版本缺失的库、client.jar 与 assets，按设置的并发批量补齐，带进度与测速 |
| Mods 管理 | 扫描 `mods` 目录，支持启用 / 禁用（`.disabled`）、删除、打开目录 |
| Java 选择器 | 自动扫描本机已安装的 JDK/JRE 与系统 Java，也可手动指定路径，并按版本给出 Java 版本建议 |
| 多配置档 | 每个配置档独立保存版本、玩家名、内存、下载源与登录方式，可新建 / 切换 / 删除（未赞助最多 2 档） |
| 下载并发 / 限速 | 并发数 1–32（未赞助上限 8）、总限速可调，令牌桶按块扣量 |
| 额外启动参数 | 额外 JVM 参数与额外游戏参数，插入到默认参数之后 |
| 日志查看器 | 启动日志写入 `.minecraft/logs/launcher-*.log`，设置页可查看末尾内容并清空 |
| 主题自定义 | 深色 / 浅色模式、强调色（系统 / Blue / Purple / Green / Orange / Pink）、背景类型（Mica / Acrylic / 纯色）与背景图 |
| 赞助解锁项 | 赞助码解锁多配置档上限、并发 32、自定义主题等（详见 [赞助说明](#9-赞助说明)） |
| 自动更新检查 | 启动时异步请求 GitHub `releases/latest`，与本地版本做语义化比较，只提示不自动安装 |
| 正版设备码登录 | Microsoft OAuth 设备码流程（Xbox Live），登录后写入配置档并静默续期 |

## 3. 界面截图

> 截图为 v1.0.0 实际运行界面（深色主题，1000×660），欢迎提交 PR 补充更多 `docs/` 图片。

![主界面](docs/screenshot-home.png)

![版本列表](docs/screenshot-versions.png)

![下载与补缺](docs/screenshot-download.png)

![Mods 管理](docs/screenshot-mods.png)

![设置](docs/screenshot-settings.png)

![关于与更新检查](docs/screenshot-about.png)

## 4. 环境要求

| 项目 | 要求 |
| --- | --- |
| 操作系统 | Windows 11 |
| 运行框架 | .NET 11 SDK（构建）、.NET 11 Desktop Runtime（运行） |
| Java | Java 21（Minecraft 1.21+）；1.17–1.20.4 建议 Java 17 —— 启动器只给出提示，不强制替换 |
| 游戏目录 | 默认 `D:\McLauncherTest\.minecraft`（开发测试路径，可在「设置」页修改） |
| 网络 | 版本清单与资源下载支持官方源与 BMCLAPI 镜像；更新检查访问 GitHub API |

## 5. 构建与运行

```powershell
dotnet build McLauncherWpf.csproj -v m
dotnet run
```

或直接运行构建产物：

```powershell
bin\Debug\net11.0-windows\McLauncherWpf.exe
```

配置文件 `config.json` 写在源码目录下（首次启动自动生成），改动会在离开输入框 / 切换选项时立即落盘。

## 6. 正版登录说明

- 使用 Microsoft OAuth **设备码流程**（`/consumers` 租户，scope 为 `XboxLive.signin offline_access`），随后走 Xbox Live → Minecraft 服务换取出 `access_token`。
- 需要在「设置」页填写自己的 Azure 应用 **Client ID**（配置键 `msClientId`）；未填写时点「正版登录」会提示去设置页填写。
- Azure 应用要求：
  - `signInAudience = AzureADandPersonalMicrosoftAccount`
  - `isFallbackPublicClient = true`（公共客户端 / 设备码）
- 新的 Client ID 需要提交 Mojang 的 AppID 审批：<https://aka.ms/mce-reviewappid>。**审批通过前 `login_with_xbox` 返回 403 属预期行为**，不是启动器 Bug。
- 离线模式无需任何审批，开箱即用。

## 7. 配置说明（config.json）

顶层字段：

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `Ver` | string | 当前版本（镜像自激活配置档） |
| `User` | string | 玩家名（镜像自激活配置档） |
| `Mem` | string | 默认内存，如 `2G` |
| `Src` | string | 下载源：`Official` / `BMCLAPI` |
| `Dark` | bool | 深色模式 |
| `GameDir` | string | 游戏目录（`.minecraft`） |
| `Java` | string | 旧键，Java 路径（仅兼容读取，新键优先） |
| `javaPath` | string | Java 路径（新键） |
| `downloadConcurrency` | int | 下载并发，1–32（未赞助上限 8） |
| `downloadLimitKB` | int | 总限速 KB/s，`0` 表示不限速 |
| `jvmExtra` | string | 额外 JVM 参数 |
| `gameExtra` | string | 额外游戏参数 |
| `msClientId` | string | Azure 应用 Client ID（正版登录用） |
| `msa_access_token` | string | Minecraft access_token（明文保存） |
| `msa_refresh_token` | string | Microsoft refresh_token，用于静默续期（明文保存） |
| `msa_uuid` | string | 正版档案 UUID（去横线小写） |
| `msa_name` | string | 正版角色名 |
| `msa_expires` | long | AccessToken 过期时间（Unix 秒） |
| `sponsor` | bool | 是否已赞助（解锁全部赞助项） |
| `sponsorCode` | string | 已激活的赞助码 |
| `theme.accent` | string | 强调色预设：`""`(系统) / `Blue` / `Purple` / `Green` / `Orange` / `Pink` |
| `theme.backdrop` | string | 背景类型：`Mica` / `Acrylic` / `None`(纯色) |
| `theme.bgImage` | string | 自定义背景图路径，空 = 不使用 |
| `profiles` | array | 配置档列表（见下） |
| `activeProfile` | int | 激活配置档下标 |

配置档 `profiles[]` 字段：

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `Name` | string | 配置档名称 |
| `User` | string | 玩家名 |
| `Ver` | string | 游戏版本 |
| `Mem` | string | 内存 |
| `Src` | string | 下载源 |
| `Type` | string | 登录方式：`offline`（离线）/ `msa`（正版） |
| `Uuid` | string | 正版档案 id |
| `AccessToken` | string | 正版 access_token |
| `RefreshToken` | string | Microsoft refresh_token |
| `Expires` | long | AccessToken 过期时间（Unix 秒） |

> 旧版单档配置会被自动迁移为一个 `默认` 配置档；激活档的 `Ver` / `User` / `Mem` / `Src` 与顶层字段保持镜像，因此旧键始终可读。

## 8. 已知限制

1. **正版设备码登录未端到端跑通**：完整链路需要真实的 Azure `client_id` 并通过 Mojang AppID 审批；目前只验证了「未填写 client_id 的提示」与「假 client_id 时的报错提示（进程不崩）」。
2. **更新检查的「发现新版本」分支依赖仓库存在 Release**：当前仓库若没有 Release，GitHub API 返回 404，只走到「检查更新失败」分支；「发现新版本 / 已是最新」两条分支是通过本地 mock 接口验证的。
3. **限速与并发只作用于「下载」页的批量补缺**：单文件下载与「版本列表」下载不经过限速器；令牌桶按 80KB 块扣量，多任务并发时是近似总速率而非精确限速。
4. **赞助码为本地校验**：`MCLAUNCHER-SPONSOR` 硬编码在客户端，直接改 `config.json` 的 `sponsor` 字段即可绕过，无服务端校验。
5. **令牌明文存储**：`msa_access_token` / `msa_refresh_token` 明文写入 `config.json`，请勿分享该文件。
6. **日志与删除不可恢复**：日志查看器只读取文件末尾 200KB；「清空日志」会直接删除当前查看的日志文件；Mods 删除不进回收站。
7. **Java 版本要求只提示不强制**：1.21+ 需要 Java 21、1.17–1.20.4 需要 Java 17 仅作为提示展示，不阻止启动；登录方式与配置档绑定，切换配置档会连带切换登录方式。
8. **更新检查只提示、不自动下载安装**：需要手动打开 Releases 页面下载；检查失败仅在「关于」页与首页状态栏显示，不弹窗打断使用。

## 9. 赞助说明

| 类别 | 内容 |
| --- | --- |
| 免费（永久免费） | 启动游戏、版本下载、资源补全与测速、Mods 管理、日志查看、离线登录、Java 选择、额外参数等全部基础功能 |
| 赞助解锁 | 测试版优先体验、多账号配置档（解锁数量上限）、自定义主题（强调色 / 背景类型 / 背景图）、下载并发调节（最高 32，未赞助上限 8）、支持者名单展示、问题优先响应 |
| 不提供 | 不提供正版账号出售、不提供任何外挂、不提供绕过验证的服务 |

赞助码在「关于」页输入激活，激活结果写入 `config.json`。

## 10. 致谢与许可

- 界面框架：[WPF-UI](https://github.com/lepoco/wpfui)
- 下载镜像：[BMCLAPI](https://bmclapi2.bangbang93.com/)
- 版本清单与资源：Mojang 官方服务

本项目为个人学习项目，未附加正式许可证文件；如需复用或二次发布请先与作者联系。Minecraft 是 Mojang AB 的商标，本项目与 Mojang / Microsoft 无关。
