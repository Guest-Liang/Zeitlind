# Zeitlind

Zeitlind 是 Windows x64 下的游戏成就导出工具。[.NET 11 硬件要求](https://learn.microsoft.com/en-us/dotnet/core/compatibility/jit/11/minimum-hardware-requirements)

~~已通过AI Slop认证~~
<p align="center">
  <img src="./image/certificated-ai-slop.png" width="100%">
  <br>
  <sub>由 <a href="https://github.com/Masterain98">@Masterain98</a> 使用GPT生成</sub>
</p>

支持情况：
| 游戏 | 国服 | 国际服 |
| --- | --- | --- |
| 原神 | 🟢 | 🔴 |
| 崩坏：星穹铁道 |  🟢 | 🔴 |
| 绝区零 | 🟢 | 🔴 |

## 免责声明与风险提示

> [!WARNING]
> 本项目是与米哈游及相关游戏官方无关的第三方开源工具，仅供个人成就数据备份与迁移使用。工具运行时会向所选游戏进程加载临时 Hook；此类行为可能违反游戏用户协议、运营规则或被反作弊系统识别，并可能导致账号警告、限制、封禁，以及数据或其他损失。
>
> 使用者应在使用前自行了解并遵守所在地法律法规、游戏用户协议及相关规则，自行判断和承担全部风险。项目作者及贡献者不对因下载、安装、运行、修改或传播本工具而产生的账号处罚、封禁、数据丢失、财产损失或其他直接、间接损失承担责任。若无法接受上述风险，请勿使用本工具。

## 使用方法

请前往 [GitHub Releases](https://github.com/Guest-Liang/Zeitlind/releases/latest) 下载，版本选择说明见 Release 正文。运行前可先[验证下载文件](#验证下载文件)。

首次启动时，程序会把包内依赖解压到本机临时缓存。

1. 完全退出需要导出的游戏，双击 GUI EXE，允许启动时的 Windows 管理员权限请求。
2. 在游戏列表中点击“导出成就”。列表显示注册表检测到的绝区零、崩坏：星穹铁道和原神国服，可点击“刷新列表”重新检测。
3. 如果没有检测到安装，点击“选择游戏 EXE…”打开文件选择器，进入游戏安装目录，选择 `ZenlessZoneZero.exe`、`StarRail.exe` 或 `YuanShen.exe`。选择成功后再点击“导出成就”。
4. 正常登录并进入游戏。窗口会显示读取进度；得到完整快照后，会请求本次启动的游戏正常退出，10 秒超时后再强制关闭。
5. 选择导出格式并点击“保存文件”。默认写入 EXE 旁边的 `Exports` 文件夹，可以直接打开输出目录。遇到文件写入错误时，当前窗口会保留结果，可以重试或选择其他目录保存。

连接等待上限为 30 秒，连接后读取组件的就绪等待上限为 135 秒。读到完整成就前可随时取消采集。读到后，如果还在确认 UID 或关闭游戏，可点“结束等待”，清理完成后仍可保存成就。关闭窗口时会提示是否放弃未保存的结果。

### 验证下载文件

Release 正文有“查看构建来源证明”链接，自包含版和精简版都可以验证。安装 [GitHub CLI](https://cli.github.com/) 并用 `gh auth login` 登录后，在 PowerShell 中运行以下命令，按提示粘贴下载的 EXE 完整路径。

```powershell
$exe = (Read-Host 'EXE 完整路径').Trim('"')
gh attestation verify "$exe" --repo Guest-Liang/Zeitlind `
  --signer-workflow Guest-Liang/Zeitlind/.github/workflows/release.yaml `
  --deny-self-hosted-runners
```

验证通过表示文件内容与本仓库的[发布工作流](.github/workflows/release.yaml)在 GitHub 托管环境中签发的证明一致。

## 游戏识别与兼容性检查

| 游戏 | EXE | 注册表路径 |
|---|---|---|
| 绝区零国服 | `ZenlessZoneZero.exe` | `HKCU\Software\miHoYo\HYP\1_1\nap_cn\GameInstallPath` |
| 崩坏：星穹铁道国服 | `StarRail.exe` | `HKCU\Software\miHoYo\HYP\1_1\hkrpg_cn\GameInstallPath` |
| 原神国服 | `YuanShen.exe` | `HKCU\Software\miHoYo\HYP\1_1\hk4e_cn\GameInstallPath` |

无论通过注册表识别还是手动选择，Zeitlind 都会在启动游戏前通过 Windows 验证游戏 EXE 的数字签名，并核对签名证书中的组织名称是否为 `miHoYo Co.,Ltd.`。验证失败时不会启动游戏。

## 从源码构建

从源码构建需要 `global.json` 指定的 .NET 11 SDK。构建原生 Hook 还需要 Visual Studio 的 C++ 桌面开发工具链和 Windows SDK。

```powershell
# 构建三份原生 Hook 并发布自包含版
.\build-desktop.ps1

# 复用这三份 Hook，发布需要 Desktop Runtime 的精简版
.\build-desktop.ps1 -FrameworkDependent -SkipHookBuild

# 只改界面或共享 Host 代码时，复用已有 Hook，仅重新发布 Desktop
.\build-desktop.ps1 -SkipHookBuild

# 单独重新构建三个 Release Hook
.\build-hooks.ps1

# 常规编译，不作为含 Hook 的正式发布产物
dotnet build .\Zeitlind.slnx -c Release
```

发布产物位于 `artifacts\desktop`，文件名与 Release 下载表一致。

## 导出格式

文件名会包含新版名称与游戏 ID，避免两个游戏的结果混在一起：

- `Zeitlind-<game>-achievements-日期时间.json`：Zeitlind v1 备份格式，保留游戏标识、协议探测信息、服务端记录及尚未解释的原始字段；
- `Zeitlind-<game>-liyin-日期时间.json`：对应游戏的 Liyin 导入格式；
- `Zeitlind-<game>-uiaf-日期时间.json`：星铁 / 绝区零为实验性 UIAF v1.2。原神为正式 UIAF v1.1，可在[椰羊成就](https://cocogoat.work/achievement)的“本地导入”中选择该文件。
- `Zeitlind-gi-cn-uiaf12-日期时间.json`：原神实验性 UIAF v1.2（`hk4e` + UID）。

完整成就读到后，程序最多再等 30 秒确认 UID。UID 未确认时，星铁和绝区零仍可保存完整备份和 Liyin JSON。备份中的 `uid` 为 `null`，Liyin JSON 会省略该字段。导入 Liyin 前请确认网站当前选择的账号，导入会替换该账号的成就记录。原神的备份和两种 UIAF 格式均可保存。

> [!WARNING]
> 程序日志位于可执行文件所在目录，文件名为 `Zeitlind-YYYY-MM-DD.log`。日志可能包含游戏路径、导出路径和 UID，并且不会自动删除；向他人分享日志前，请先检查其中是否包含不希望公开的个人信息。

## 成就目录更新

GitHub Actions 的成就元数据工作流（`.github/workflows/update-metadata.yaml`）每天北京时间 10:17 并行检查绝区零、星铁和原神，也可手动运行。一次运行发现的目录更新会进入同一个 PR，供人工核对后合并。个别游戏检查失败时，其他游戏的结果仍可进入 PR。

汇总 PR 按默认分支的 `ApplicationBuildInfo.Version` 加一次 Patch，例如 `3.5.9 → 3.5.10`。同次运行更新多个游戏，使用同一个新版本。PR 正文按默认分支与最终待合并的目录统计新增、移除和修改的成就，Actions 摘要记录当次检查的增量。

绝区零和星铁各自比较 Liyin 的 GitHub 和网站目录，按目录内最高 `Version` 的数字大小选源，同版优先 GitHub。单个来源下载或校验失败时使用另一个有效来源。候选的版本需达到本地版本，条目数需至少为本地目录的 80%。两个来源都不可用时检查失败。Actions 摘要和 PR 会记录来源比较、所选 URL、SHA-256，以及适用的 GitHub commit/blob。来源标为 `[rejected]` 时，可在 Actions 的 `Check all catalogs in parallel` 步骤中查看对应游戏的详细错误。两站的当前目录都位于 `/jsons/`。

- 绝区零 [GitHub 目录](https://github.com/Ticca-Liyin/zzz.liyin.space/blob/main/src/jsons/AchievementInfo.json) · [网站目录](https://zzz.liyin.space/jsons/AchievementInfo.json)
- 星铁 [GitHub 目录](https://github.com/Ticca-Liyin/liyin.space/blob/master/src/jsons/AchievementInfo.json) · [网站目录](https://liyin.space/jsons/AchievementInfo.json)

原神数据来自 Yae 的 [`schicksal/metadata`](https://rin.holohat.work/schicksal/metadata) Protobuf 接口，按上游 [`AchievementInfo.proto`](https://github.com/HolographicHat/Yae/blob/master/YaeAchievement/res/proto/AchievementInfo.proto) 转换为 `GenshinAchievementInfo.json`。顶层 `version` 记录目录快照版本，`items` 按 ID 保存成就条目。

## 致谢与许可证

项目设计参考了 [Yae](https://github.com/HolographicHat/Yae)。感谢 HolographicHat 与 Yae 项目贡献者提供的实现思路。

绝区零元数据来自 [zzz.liyin.space](https://github.com/Ticca-Liyin/zzz.liyin.space)，星铁元数据来自 [liyin.space](https://github.com/Ticca-Liyin/liyin.space)，原神成就目录来自 [Yae `schicksal/metadata`](https://github.com/HolographicHat/Yae/blob/master/YaeAchievement/src/GlobalVars.cs)。实验性成就交换格式参考 [UIAF](https://uigf.org/zh/standards/uiaf.html) 及其多游戏分组思路，[提案链接](https://github.com/orgs/UIGF-org/discussions/18)。原神可导出正式 UIAF v1.1 和带 UID 的实验性 UIAF v1.2。

应用图标来自 [@whitia100 在 X 发布的插画](https://x.com/whitia100/status/2044419772742553619)

本仓库采用 GNU GPL v3，详见 [`LICENSE`](LICENSE)。
