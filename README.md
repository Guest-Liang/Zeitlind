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

Release 提供两个 Windows x64 单文件，选择其中一个下载即可。

| 后缀 | 适用范围 |
| --- | --- |
| `with-dotnet11-runtime.exe` | 自包含版，内置 .NET 11 Desktop Runtime。 |
| `` | 精简版，适合已安装 [.NET 11 Desktop Runtime（Windows x64）](https://dotnet.microsoft.com/en-us/download/dotnet/11.0) 的用户。 |

首次启动时，程序会把包内依赖解压到本机临时缓存。

1. 完全退出需要导出的游戏，双击 GUI EXE，允许启动时的 Windows 管理员权限请求。
2. 在游戏列表中点击“导出成就”。列表显示注册表检测到的绝区零、崩坏：星穹铁道和原神国服，可点击“刷新列表”重新检测。
3. 如果没有检测到安装，点击“选择游戏 EXE…”打开文件选择器，进入游戏安装目录，选择 `ZenlessZoneZero.exe`、`StarRail.exe` 或 `YuanShen.exe`。选择成功后再点击“导出成就”。
4. 正常登录并进入游戏。窗口会显示读取进度；得到完整快照后，会请求本次启动的游戏正常退出，10 秒超时后再强制关闭。
5. 选择导出格式并点击“保存文件”。结果写入 EXE 旁边的 `Exports` 文件夹，可直接打开输出目录；保存失败时数据仍保留在当前窗口，可以重试。

连接游戏、准备读取和等待登录会显示不同进度；连接等待上限为 30 秒，连接后读取组件的就绪等待上限为 135 秒。等待用户登录和完整成就数据期间可随时取消。点击取消或关闭窗口后，程序会先结束本次采集并清理临时资源。

## 游戏识别与兼容性检查

| 游戏 | EXE | 注册表路径 |
|---|---|---|
| 绝区零国服 | `ZenlessZoneZero.exe` | `HKCU\Software\miHoYo\HYP\1_1\nap_cn\GameInstallPath` |
| 崩坏：星穹铁道国服 | `StarRail.exe` | `HKCU\Software\miHoYo\HYP\1_1\hkrpg_cn\GameInstallPath` |
| 原神国服 | `YuanShen.exe` | `HKCU\Software\miHoYo\HYP\1_1\hk4e_cn\GameInstallPath` |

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
- `Zeitlind-<game>-uiaf-日期时间.json`：星铁 / 绝区零为实验性 UIAF v1.2；原神为正式 UIAF v1.1。
- `Zeitlind-gi-cn-uiaf12-日期时间.json`：原神实验性 UIAF v1.2（`hk4e` + UID）。

> [!WARNING]
> 程序日志位于可执行文件所在目录，文件名为 `Zeitlind-YYYY-MM-DD.log`。日志可能包含游戏路径、导出路径和 UID，并且不会自动删除；向他人分享日志前，请先检查其中是否包含不希望公开的个人信息。

## 成就目录更新

ZZZ、星铁和原神共用 GitHub Actions 工作流 `Check Achievement Metadata`（`.github/workflows/update-metadata.yaml`），每天北京时间 10:17 通过矩阵分别检查三款游戏，也可在 Actions 页面手动运行。有变化时为对应游戏创建或更新独立 PR，供人工核对后合并。每款游戏沿用原来的更新分支，一款游戏检查失败不会取消其他游戏的检查。

元数据有实际变动时，PR 也会把默认分支中 `ApplicationBuildInfo.Version` 的 Patch 加 1，例如 `3.5.9 → 3.5.10`。

绝区零和星铁各自比较 Liyin 的 GitHub 和网站目录，按目录内最高 `Version` 的数字大小选源，同版优先 GitHub。单个来源下载或校验失败时使用另一个有效来源。候选的版本需达到本地版本，条目数需至少为本地目录的 80%。两个来源都不可用时检查失败。Actions 摘要和 PR 会记录来源比较、所选 URL、SHA-256，以及适用的 GitHub commit/blob。两站的当前目录都位于 `/jsons/`。

- 绝区零 [GitHub 目录](https://github.com/Ticca-Liyin/zzz.liyin.space/blob/main/src/jsons/AchievementInfo.json) · [网站目录](https://zzz.liyin.space/jsons/AchievementInfo.json)
- 星铁 [GitHub 目录](https://github.com/Ticca-Liyin/liyin.space/blob/master/src/jsons/AchievementInfo.json) · [网站目录](https://liyin.space/jsons/AchievementInfo.json)

原神数据来自 Yae 的 [`schicksal/metadata`](https://rin.holohat.work/schicksal/metadata) Protobuf 接口，按上游 [`AchievementInfo.proto`](https://github.com/HolographicHat/Yae/blob/master/YaeAchievement/res/proto/AchievementInfo.proto) 转换为 `GenshinAchievementInfo.json`，只同步成就目录。`Version` 表示目录快照版本，不是各项成就的首次上线版本。

## 致谢与许可证

项目设计参考了 [Yae](https://github.com/HolographicHat/Yae)。感谢 HolographicHat 与 Yae 项目贡献者提供的实现思路。

绝区零元数据来自 [zzz.liyin.space](https://github.com/Ticca-Liyin/zzz.liyin.space)，星铁元数据来自 [liyin.space](https://github.com/Ticca-Liyin/liyin.space)，原神成就目录来自 [Yae `schicksal/metadata`](https://github.com/HolographicHat/Yae/blob/master/YaeAchievement/src/GlobalVars.cs)。实验性成就交换格式参考 [UIAF](https://uigf.org/zh/standards/uiaf.html) 及其多游戏分组思路，[提案链接](https://github.com/orgs/UIGF-org/discussions/18)。原神可导出正式 UIAF v1.1 和带 UID 的实验性 UIAF v1.2。

应用图标来自 [@whitia100 在 X 发布的插画](https://x.com/whitia100/status/2044419772742553619)

本仓库采用 GNU GPL v3，详见 [`LICENSE`](LICENSE)。
