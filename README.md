# McLauncherWpf

Windows 桌面端 Minecraft Java 启动器，采用 PCL 风格 Fluent UI，支持离线 / 正版 / 第三方（Yggdrasil）登录、版本下载、资源补缺、Mods 管理、Java 选择与主题自定义。

## 目录

- [1. 项目简介](#1-项目简介)
- [2. 功能列表](#2-功能列表)
- [3. 界面截图](#3-界面截图)
- [4. 环境要求](#4-环境要求)
- [5. 构建与运行](#5-构建与运行)
- [6. 正版登录说明](#6-正版登录说明)
- [7. 第三方登录（Yggdrasil）](#7-第三方登录yggdrasil)
- [8. 自建服务端（NAT 高位端口）](#8-自建服务端nat-高位端口)
- [9. 配置说明（config.json）](#9-配置说明configjson)
- [10. 已知限制](#10-已知限制)
- [11. 赞助说明](#11-赞助说明)
- [12. 致谢](#12-致谢)
- [13. 许可](#13-许可)

## 1. 项目简介

McLauncherWpf 是一个用 .NET 11 + WPF + WPF-UI 编写的 Windows 桌面 Minecraft Java 启动器，界面风格接近 PCL，提供离线 / Microsoft 正版 / 第三方皮肤站（Yggdrasil）登录、版本下载与资源补缺、Mods 管理、Java 选择器、多配置档、主题自定义、可选自建服务端对接等能力；除 WPF-UI 外不依赖任何第三方库（HTTP、JSON、加密、模态输入框、本地回环验证均使用 .NET 内置实现，token 加密使用系统自带的 `System.Security.Cryptography.ProtectedData`/DPAPI）。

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
| 赞助解锁项 | 赞助码解锁多配置档上限、并发 32、自定义主题等（详见 [赞助说明](#11-赞助说明)） |
| 自动更新检查 | 启动时异步请求 GitHub `releases/latest`，与本地版本做语义化比较，只提示不自动安装 |
| 正版设备码登录 | Microsoft OAuth 设备码流程（Xbox Live），登录后写入配置档并静默续期 |
| 第三方（Yggdrasil）登录 | 登录方式新增「第三方(Yggdrasil)」：LittleSkin 预设、域名自动补全并探测 `X-Authlib-Injector-API-Location`、authlib-injector 自动下载并以 `-javaagent` 注入，支持拖拽皮肤站注入卡片导入服务端地址 |
| Token 加密存储 | `msa_access_token` / `msa_refresh_token` / Yggdrasil token 用 Windows DPAPI（CurrentUser）加密后写入 config.json（`dpapi:` 前缀），读取解密失败按未登录清空；日志与状态栏统一打码（前4后4） |
| 开发者调试工具 | `MCLAUNCHER_DEV=1` / Dev 命名 exe / DEBUG 构建时，设置页底部出现 dev 面板（config 摘要打码、启动参数预览、检查更新 / 重拉清单 / 测速 / 扫描 Java / 列配置档、开目录、清缓存），关于页版本号连点 5 次直达 |
| 浏览器回环验证激活 | 关于页「浏览器验证激活」：本机 `127.0.0.1` 随机端口 + 一次性 nonce，浏览器打开验证页提交激活码，5 分钟超时自动关闭；成功只写 `sponsor=true`，激活码明文不落盘 |
| 自建服务端 API（可选） | 设置页 `apiBaseUrl` 非空时：激活码走 `POST {api}/verify {key,machineId}`、更新检查走 `GET {api}/latest {tag,url}`，失败自动回退本地白名单 / GitHub；留空则完全保持原有行为 |
| 赞助密钥生成器（独立工具） | 仓库外独立控制台项目 `D:\WINMISN\Project1111\SponsorKeyGen`（.NET 11，无第三方包）：输入邮箱、订单号与环境变量盐 `MCLAUNCHER_SPONSOR_SALT`，按可复现哈希链生成 `MCL-` 激活码并输出其 SHA-256，供维护者追加到启动器 `sponsor_hashes.txt` 白名单；支持 `--verify <激活码>` 核对哈希，详见该工具的 `README.md` |
| 双协议许可 | 采用 MIT + No-Claude 附加限制双协议（[LICENSE-MIT](LICENSE-MIT) / [LICENSE-NO-CLAUDE](LICENSE-NO-CLAUDE)）：可学习、修改、分发、商用，但禁止将本项目代码、文档、截图用于 Anthropic Claude 系列模型的训练 / 微调 / 评测或作为其训练数据 / 知识库来源；详见 [许可](#13-许可) |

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
| 网络 | 版本清单与资源下载支持官方源与 BMCLAPI 镜像；更新检查访问 GitHub API（配置 `apiBaseUrl` 后改走自建服务端并回退）；Yggdrasil 登录与 authlib-injector 下载访问外置登录服务与 GitHub |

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

赞助激活码白名单 `sponsor_hashes.txt` 位于仓库根目录，构建时自动复制到输出目录（与 exe 同目录，`PreserveNewest`），启动器运行时读取 exe 同目录的副本。修改白名单后需重新构建（或直接替换 exe 同目录的 `sponsor_hashes.txt`）。

## 6. 正版登录说明

- 使用 Microsoft OAuth **设备码流程**（`/consumers` 租户，scope 为 `XboxLive.signin offline_access`），随后走 Xbox Live → Minecraft 服务换取出 `access_token`。
- 需要在「设置」页填写自己的 Azure 应用 **Client ID**（配置键 `msClientId`）；未填写时点「正版登录」会提示去设置页填写。
- Azure 应用要求：
  - `signInAudience = AzureADandPersonalMicrosoftAccount`
  - `isFallbackPublicClient = true`（公共客户端 / 设备码）
- 新的 Client ID 需要提交 Mojang 的 AppID 审批：<https://aka.ms/mce-reviewappid>。**已通过 Mojang AppID 审批（2026-12-28）；设备码流程已验证至 `login_with_xbox` 成功**。
- `GET /minecraft/profile` 返回 404 表示该账号未购买 / 未激活 Minecraft Java 版：启动器会明确提示「该 Microsoft 账号未拥有 Minecraft Java 版（未购买或未激活档案）」，**不保存 token、不切到正版模式**（回退离线），可重试或切回离线。
- 离线模式无需任何审批，开箱即用。
- `client_id` 是公共客户端标识，**不是密钥**：公共客户端（`isFallbackPublicClient=true`）本来就没有 `client_secret`，因此明文保存在 config.json 中是安全的，无需打码。

## 7. 第三方登录（Yggdrasil）

「启动」页登录方式选 **第三方(Yggdrasil)** 后出现专属面板：

- **服务端**：可只填域名（如 `littleskin.cn`），自动补 `https://` 并请求根路径探测 `X-Authlib-Injector-API-Location` 响应头拼出 API 地址；没有该头则回落 `https://域名/api/yggdrasil`。也可直接填完整地址（如 `https://littleskin.cn/api/yggdrasil`）。
- **LittleSkin 预设**：一键填入 `https://littleskin.cn/api/yggdrasil`。
- **登录**：`POST {authserver}/authserver/authenticate`，解析 `accessToken` / `clientToken` / `selectedProfile{id,name}`；Yggdrasil 错误按 `error` / `errorMessage` / `cause` 格式展示，进程不崩。
- **authlib-injector**：首次登录自动从 `https://github.com/yushijinhun/authlib-injector/releases/latest`（跟随重定向定位 tag → jar）下载到 `.minecraft/libraries/authlib-injector/authlib-injector.jar`；下载失败只提示手动放置路径，不影响登录结果。启动时 jar 存在且填了服务端地址即注入 `-javaagent:{jar}={API地址}`（位于 `-Xms` 之后、`-Djava.library.path` 之前）；缺失时启动提示警告。
- **拖拽导入**：把皮肤站的注入卡片（`authlib-injector:yggdrasil-server:{地址}` 文本）拖到主窗口任意位置，确认后填入当前配置档的服务端字段。以管理员运行时 UIPI 可能拦截拖拽，面板会提示手动填写。
- **Token**：`ygg_access_token` / `ygg_client_token` 以 DPAPI 加密保存（见 [配置说明](#9-配置说明configjson)）。

## 8. 自建服务端（NAT 高位端口）

设置页新增 **服务端 API**（`apiBaseUrl`）字段，留空 = 完全走原有本地逻辑；填写后：

| 用途 | 请求 | 成功响应 | 失败回退 |
| --- | --- | --- | --- |
| 激活码校验 | `POST {api}/verify`，body `{key, machineId}` | `{ok, sponsor}` | 网络错误 / 超时 / 非 2xx → 本地白名单；`ok=false` 视为无效码不回退 |
| 更新检查 | `GET {api}/latest` | `{tag, url}` | 任何失败 → GitHub `releases/latest`，状态栏 / dev 面板显示回退说明 |

约定：

- 请求带 `User-Agent: McLauncher/1.0`，超时 10 秒，失败只回退 + 状态栏提示，绝不弹崩。
- `machineId` 为「机器名 + 用户名」的 SHA256 前 32 位 hex，不含硬件序列号等隐私信息。
- **NAT 环境**：客户端在内网时需在路由器做端口转发，建议映射到 **1024 以上的高位端口**（避开特权端口），并放行服务端出站访问；`apiBaseUrl` 写成 `http://公网IP:高位端口/...` 形式。
- Yggdrasil 外置登录同理允许 `http://共享IP:高位端口/api/yggdrasil`（局域网 / 内网自建皮肤站场景）。

## 9. 配置说明（config.json）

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
| `msClientId` | string | Azure 应用 Client ID（正版登录用，公共客户端标识、非密钥，明文保存是安全的） |
| `msa_access_token` | string | Minecraft access_token（DPAPI 加密保存，`dpapi:` 前缀；读取解密失败按未登录清空） |
| `msa_refresh_token` | string | Microsoft refresh_token，用于静默续期（DPAPI 加密保存） |
| `msa_uuid` | string | 正版档案 UUID（去横线小写） |
| `msa_name` | string | 正版角色名 |
| `msa_expires` | long | AccessToken 过期时间（Unix 秒） |
| `apiBaseUrl` | string | 自建服务端根地址，空 = 走本地白名单与 GitHub 更新检查（见 [自建服务端](#8-自建服务端nat-高位端口)） |
| `sponsor` | bool | 是否已赞助（解锁全部赞助项） |
| `sponsorHash` | string | 激活成功时保存的激活码 SHA-256（DPAPI 加密保存，`dpapi:` 前缀；不保存激活码明文） |
| `sponsorCode` | string | 旧版明文赞助码键：仅为兼容历史配置保留，新激活流程不再写入 |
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
| `Type` | string | 登录方式：`offline`（离线）/ `msa`（正版）/ `yggdrasil`（第三方皮肤站） |
| `Uuid` | string | 正版档案 id |
| `AccessToken` | string | 正版 access_token（DPAPI 加密保存） |
| `RefreshToken` | string | Microsoft refresh_token（DPAPI 加密保存） |
| `Expires` | long | AccessToken 过期时间（Unix 秒） |
| `yggAuthserver` | string | Yggdrasil 服务端 API 地址 |
| `yggUser` | string | 外置账号（皮肤站档案名） |
| `yggUuid` | string | 外置档案 id（去横线小写） |
| `ygg_access_token` | string | Yggdrasil accessToken（DPAPI 加密保存） |
| `ygg_client_token` | string | Yggdrasil clientToken（DPAPI 加密保存） |

> 旧版单档配置会被自动迁移为一个 `默认` 配置档；激活档的 `Ver` / `User` / `Mem` / `Src` 与顶层字段保持镜像，因此旧键始终可读。不带 `dpapi:` 前缀的 token 视为旧版明文直接使用，下一次保存自动升级为密文。

## 10. 已知限制

1. **正版设备码流程已验证至 `login_with_xbox` 成功**：`/minecraft/profile` 因测试账号未购买游戏返回 404 属预期（此时启动器提示「该 Microsoft 账号未拥有 Minecraft Java 版」、不保存 token 并回退离线），待有正版账号后复验启动。
2. **Yggdrasil 登录未端到端验证**：请求 / 解析 / 错误格式 / 地址探测 / 拖拽导入均按 Yggdrasil 规范实现并通过本地 mock 验证，但未对 LittleSkin 等真实皮肤站跑通完整登录 → 注入 → 进服链路；authlib-injector 下载依赖 GitHub 可达。
3. **更新检查的「发现新版本」分支依赖仓库存在 Release**：当前仓库若没有 Release，GitHub API 返回 404，只走到「检查更新失败」分支；「发现新版本 / 已是最新」两条分支是通过本地 mock 接口验证的。配置 `apiBaseUrl` 后优先走自建 `/latest`，该分支可通过自建服务端验证。
4. **限速与并发只作用于「下载」页的批量补缺**：单文件下载与「版本列表」下载不经过限速器；令牌桶按 80KB 块扣量，多任务并发时是近似总速率而非精确限速。
5. **赞助激活码白名单是本地明文文件，可被绕过**：`sponsor_hashes.txt` 随程序分发（exe 同目录，每行一个 SHA-256），直接修改 / 追加 / 删除其中的哈希，或直接改 `config.json` 的 `sponsor` 字段即可绕过本地校验；个人项目无法完全防止破解，白名单只用于离线校验正式激活码。正式激活走 `MCL-` 激活码 + 白名单，`MCLAUNCHER-SPONSOR` 仅保留为开发兜底码；配置服务端后走 `POST {api}/verify` 服务端校验（失败仍回退本地白名单）。
6. **Token 已加密但密钥绑定本机用户**：`msa_*` / `ygg_*` token 用 DPAPI（CurrentUser）加密，只有同一 Windows 用户可解密；换机器或换用户后解密失败会按未登录处理（重新登录即可）。config.json 仍不应随意分享。
7. **开发者工具仅限开发 / 调试场景**：需 `MCLAUNCHER_DEV=1`、exe 文件名含 `Dev` 或 DEBUG 构建才在设置页底部显示面板（Release 普通启动看不到，关于页连点 5 次也只会提示「需以开发者模式启动」）；面板内的 config 摘要与启动参数预览对 token 做了打码，但**不应用于生产分发版本**。
8. **浏览器回环验证的环境依赖**：`HttpListener` 绑定 `127.0.0.1` 可能因 URL ACL 失败（此时自动回退 `localhost`，仍是回环）；nonce 一次性、5 分钟超时后需重新发起；激活码明文只在内存中校验、不写盘。
9. **服务端 API 需自建且未提供参考实现**：`/verify`、`/latest` 的请求 / 响应格式见 [自建服务端](#8-自建服务端nat-高位端口)，仓库不附带服务端代码；NAT 环境需要自行做高位端口映射。
10. **日志与删除不可恢复**：日志查看器只读取文件末尾 200KB；「清空日志」会直接删除当前查看的日志文件；Mods 删除不进回收站。日志与状态栏的 token 一律打码（前4后4），但启动参数本身在进程命令行中是明文（系统固有行为）。
11. **Java 版本要求只提示不强制**：1.21+ 需要 Java 21、1.17–1.20.4 需要 Java 17 仅作为提示展示，不阻止启动；登录方式与配置档绑定，切换配置档会连带切换登录方式。
12. **更新检查只提示、不自动下载安装**：需要手动打开 Releases 页面下载；检查失败仅在「关于」页与首页状态栏显示，不弹窗打断使用。
13. **激活码明文不落盘，只存哈希**：手输 / 导入 `.txt` 的激活码只在内存中校验，命中白名单后 `config.json` 只写入 `sponsor=true` 与 DPAPI 加密的 `sponsorHash`（激活码的 SHA-256），不写入明文码；浏览器回环验证只写 `sponsor=true`，不保存哈希。旧版 `sponsorCode` 键仅兼容保留、新流程不再写入；因白名单无签名保护，持有盐或 `sponsor_hashes.txt` 的人可自行生成 / 追加有效哈希，请妥善保管盐与白名单。

## 11. 赞助说明

| 类别 | 内容 |
| --- | --- |
| 免费（永久免费） | 启动游戏、版本下载、资源补全与测速、Mods 管理、日志查看、离线登录、Java 选择、额外参数等全部基础功能 |
| 赞助解锁 | 测试版优先体验、多账号配置档（解锁数量上限）、自定义主题（强调色 / 背景类型 / 背景图）、下载并发调节（最高 32，未赞助上限 8）、支持者名单展示、问题优先响应 |
| 不提供 | 不提供正版账号出售、不提供任何外挂、不提供绕过验证的服务 |

赞助码在「关于」页激活（支持手输激活码、导入 `.txt` 文件第一行、浏览器回环验证三种方式），激活结果写入 `config.json`。手输 / 导入的正式激活码校验流程：

1. 输入激活码并去除首尾空白，校验格式（`MCL-` 前缀 + 合法 Base64）；
2. 计算激活码的 SHA-256（UTF-8，十六进制）；
3. 在随程序分发的 `sponsor_hashes.txt` 白名单中查找；
4. 命中则写入 `sponsor=true`，并把激活码 SHA-256 经 DPAPI 加密保存为 `sponsorHash`；**激活码明文不落盘**；未命中提示「激活码无效，请核对后重试」。

正式激活码由维护者使用仓库外独立工具 **SponsorKeyGen**（`D:\WINMISN\Project1111\SponsorKeyGen`，输入邮箱、订单号与环境变量私密盐 `MCLAUNCHER_SPONSOR_SALT`）生成，把输出的 `HASH` 追加到仓库根目录 `sponsor_hashes.txt` 并重新构建后生效，详见 `SponsorKeyGen\README.md`。`MCLAUNCHER-SPONSOR` 仍保留为开发兜底码，但正式激活以白名单为准；仓库根目录的 `sponsor_hashes.txt` 初始仅含注释说明（空白名单），需由维护者追加真实订单哈希后才可激活正式激活码。

## 12. 致谢

- 界面框架：[WPF-UI](https://github.com/lepoco/wpfui)
- 下载镜像：[BMCLAPI](https://bmclapi2.bangbang93.com/)
- 版本清单与资源：Mojang 官方服务
- 外置登录注入：[authlib-injector](https://github.com/yushijinhun/authlib-injector)

## 13. 许可

本项目采用 **MIT + No-Claude 附加限制双协议**，版权行为 `Copyright (c) 2026 qiqili20241 (GitHub: 1020498890348091839)`。

- [LICENSE-MIT](LICENSE-MIT)：标准 MIT 许可证文本，允许学习、修改、分发、商用等。
- [LICENSE-NO-CLAUDE](LICENSE-NO-CLAUDE)：在 MIT 基础上附加「禁止用于 Anthropic Claude 系列模型」的使用限制（中英双语）——禁止将本项目代码、文档、截图用于训练、微调、评测 Claude 系列模型或作为其训练数据 / 知识库来源，禁止提交给 Anthropic 相关的代码托管 / 分析服务（若存在）；违反则 MIT 授权自动终止，其余条款同 MIT。文件开头已注明：该声明为项目作者附加的使用限制声明，不构成法律建议。

使用者可任选其一：

1. **纯 MIT**：按 [LICENSE-MIT](LICENSE-MIT) 的条款使用本项目，但不得将本项目用于 Anthropic Claude 系列模型的训练、微调、评测或作为其训练数据 / 知识库来源；
2. **No-Claude 附加条款**：按 MIT 条款使用本项目，并同时遵守 [LICENSE-NO-CLAUDE](LICENSE-NO-CLAUDE) 的附加限制。

两种方式的核心授权一致（学习、修改、分发、商用均遵循 MIT）；如无法接受「不用于 Claude 训练」的限制，请勿使用本项目。

Minecraft 是 Mojang AB 的商标，本项目与 Mojang / Microsoft 无关。
