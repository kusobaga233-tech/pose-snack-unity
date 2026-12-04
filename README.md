# pose-snack-unity（体感贪吃蛇 · TV 版）

Unity/Tuanjie 2022.3 工程，全运行时构建（无预制体、无手写 .meta、无 TMP）。
玩法与表现对齐 Web 原型 `pose-snake`；体感输入走 Youdoo SDK。

---

## 1. 拉下来先做这一步（否则编译不过）

`Packages/manifest.json` 里有两条**仓库外的本地路径依赖**，必须先在本机准备好：

| 包 | manifest 里的路径 | 本机应存在的位置（相对于工程根目录） |
|---|---|---|
| `com.youdoogame.framework`（体感 SDK，**必需**） | `file:../../sdk` | `<工程根>/../sdk` |
| `com.coplaydev.unity-mcp`（编辑器自动化，**可选**） | `file:../../tools/unity-mcp/MCPForUnity` | `<工程根>/../tools/unity-mcp/MCPForUnity` |

`file:` 相对路径的解析基准是 `Packages/`，不是工程根目录。

按本仓库作者机器的布局，就是指：

```
D:\CODEX-PROJ\yoodou\
├─ sdk\                              ← Youdoo 体感 SDK（必须）
├─ tools\unity-mcp\MCPForUnity\      ← 编辑器 MCP 包（可选）
└─ pose-snack-unity\                 ← 本仓库
```

**只想跑游戏、不需要编辑器自动化**：把 `manifest.json` 里 `com.coplaydev.unity-mcp` 那一行删掉即可（MCP 只用于我方的自动截图/构建，运行不依赖它）。

> 缺 SDK 的典型报错：`The type or namespace name 'YoudooGame' could not be found`（99 个脚本里所有体感相关代码都会失败）。

---

## 2. 编辑器版本

必须用 **Tuanjie 2022.3.61t9**（见 `ProjectSettings/ProjectVersion.txt`）。
同大版本（2022.3.x）通常可用，但资源导入/API 可能有差异，建议装同版本。

---

## 3. 打开与运行

1. Tuanjie Hub → Add project → 选本仓库目录 → 打开
2. 首次打开会**重建 `Library/`**（未入库），耗时几分钟
3. 打开场景 `Assets/Scenes/Boot.unity`（空场景，只有一个入口），直接 Play
4. 一切对象都在运行时由 `GameBootstrap` 创建

---

## 4. 打包（Android TV）

- 目标：Android / arm64-v8a / IL2CPP / minSdk 30 / targetSdk 33
- 屏幕：3840×2160 默认（设备实际输出按系统能力，Amlogic 盒子通常是 1080p）
- 包名：`com.youdoo.posesnack`
- 商店 v5 对应 2026-12-03 设备回读 APK SHA-256 `4FE2E488714242ACE6DE57D6E368C30B94BBA9532D3C5B4F2CDA2858AC407C0C`。这是交付记录，不承诺重建时 APK 字节完全一致。
- 同版团结的命令行构建入口：以 Android 为目标，使用 `-batchmode -nographics -executeMethod PoseSnack.EditorTools.BuildCli.BuildAndroid`。将环境变量 `POSE_SNAKE_ANDROID_OUTPUT_RELATIVE` 设为 `Builds/android-demon-shop-20261203/pose-snake-demon-shop-20261203.apk` 可选用该版本的输出路径；入口拒绝覆盖已有 APK。四项发布音频的格式与 SHA-256 由 `ProjectSettings/AndroidAudioAssets.tsv` 校验。
- 其余构建说明见 `docs/BUILD_APK.md`

命令行校验（不需要编辑器，纯 csc 编译一遍脚本）：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\offline-compile.ps1 -OutDir .lark\build
```

商店 v5 期望输出：`sources=136 … errors=0 warnings=0`。此检查引用已有的编辑器包程序集；首次使用需先解析 SDK/UGUI。

---

## 5. 仓库里有什么 / 没有什么

| 已入库 | 说明 |
|---|---|
| `Assets/Scripts/` | 全部游戏代码（Core / Input / Presentation / UI / Boot / Config / Audio） |
| `Assets/Resources/` | 七个原始角色、商店 21 件换装、头部/食物/道具、五屏 UI 与四项发布音频，包含资源导入设置 |
| `Assets/Plugins/Android/` | kotlin-stdlib（SDK 运行时依赖） |
| `ProjectSettings/`、`Packages/` | 工程与包配置 |
| `docs/` | 设计/构建/角色规格/交接文档 |
| `tools/` | 离线编译关、MCP 客户端、弹窗清理、皮肤烘焙脚本 |

| **未入库（.gitignore）** | 原因 |
|---|---|
| `Library/`（3.3GB） | Unity 缓存，自动重建 |
| `art-bake/`（181MB） | 美术源素材与中间产物、截图、日志；**要新增角色皮肤需要它**，请另行备份 |
| `.lark/`（25MB） | 离线构建产物、断言脚本、集成报告 |
| `Builds/` | APK 输出 |
| `Assets/Screenshots/` | 编辑器自动截图 |
| `pose-snake/` | Web 原型目录（另有副本，含 52MB 二进制，故不入库） |

---

## 6. 关键设计约束（改代码前务必看）

- **C#5 语法**：离线编译关用 `-langversion:5`，不能用 `$""`、`?.`、`nameof`、表达式体成员、`out var`、元组
- **全运行时构建**：不新增预制体，资源提交须保留配套 `.meta`。该版本保留已交付的蛇头动效加色 Shader 和材质。
- **写含中文的 `.cs` 必须显式 UTF-8 无 BOM**；禁止用 `Get-Content | Set-Content / Out-File` 直接改写（PowerShell 5.1 会按 ANSI 转码，曾有文件被写坏）
- 改完必须让 `tools\offline-compile.ps1` 保持 **0 error / 0 warning**

## 7. 进一步阅读

| 文档 | 内容 |
|---|---|
| `docs/HANDOFF.md` | 项目交接：里程碑、已知问题、MCP 用法、静默操作规则 |
| `docs/BUILD_APK.md` | Android 构建规格、设备操作协议（**只装不启动、禁止 adb input**） |
| `docs/CHARACTER_SPEC.md` | 角色皮肤资源规格（生图/拆层/烘焙规范） |
| `docs/TECH_DESIGN.md` / `docs/GDD.md` | 技术设计与玩法设计 |
