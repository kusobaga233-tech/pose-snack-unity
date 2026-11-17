# 团结引擎 2022.3.61t9 接入 Unity MCP 可行性调研

> 目标：让 AI agent 能抓 Game 视图截图、主动 Refresh/重编译、进/退 Play、读 Console、查场景对象，用于 Web 版复刻的表现验收与手感验证。
> 范围：只调研与验证，**未向本工程安装任何包**，未改 `Packages/`、`ProjectSettings/`、`Assets/`。
> 结论：**有条件 go** —— 选 CoplayDev 的 MCP for Unity，Unity 侧可 100% 离线安装（依赖全在本机缓存），代价是服务端需一次性联网引导 + 3 处小改造。若"一次性联网"也不接受，则改走第 7 节的自建零依赖桥（2–3 人日）。

---

## 0. 证据等级约定

本文件所有判断标注来源等级，避免"凭印象"：

| 等级 | 含义 | 本文件中的例子 |
|-|-|-|
| **A** | 本机实测产物 / 文件系统事实 | 缓存里有哪些包、兄弟工程编译出的 DLL、`ProjectVersion.txt` |
| **B** | 上游源码 / 官方文档原文 | `package.json` 的 `unity` 字段、README 的 Requirements、工具参考页 |
| **C** | 第三方 issue / PR 的间接证据 | Tuanjie 用户报告、CI 矩阵声明 |

**未做的事**（避免误读）：没有在本工程装包、没有启动编辑器、没有跑 MCP 握手。第 5 节的验收清单是"待执行"，不是"已通过"。

---

## 1. 本机事实核查（A 级）

### 1.1 引擎与工程基线

| 项 | 值 | 来源 |
|-|-|-|
| 引擎 | Tuanjie `2022.3.61t9`，`m_TuanjieEditorVersion: 1.6.8`，revision `2e9db1b79d2d` | `ProjectSettings/ProjectVersion.txt` |
| 编辑器 | `D:\tuanjie_editor\2022.3.61t9\Editor\Tuanjie.exe`（90,892,112 B，2025-12-02） | 文件系统 |
| 包依赖 | 仅 `com.youdoogame.framework`(file:../../sdk) + `com.unity.ugui` + 34 个内置 modules | `Packages/manifest.json` |
| InputSystem | 1.14.1，由 SDK 传递依赖，锁文件 `source: registry` / `url: https://packages.tuanjie.cn`，实际命中本地缓存 | `Packages/packages-lock.json` + 缓存目录 |
| 工程代码 | `Assets/` 只有 `Scenes`、`Scripts`，**没有任何 asmdef**（全在 `Assembly-CSharp`） | 文件系统 |

> 没有任何 asmdef 这点很重要：接入 Editor-only 包不会与既有程序集产生引用冲突，改造面小。

### 1.2 依赖可用性（决定"能不能离线装"）

缓存根目录：`C:\Users\Admin\AppData\Local\Tuanjie\cache\packages\`
内置包目录：`D:\tuanjie_editor\2022.3.61t9\Editor\Data\Resources\PackageManager\BuiltInPackages`（65 个）

| 依赖 | 谁需要 | 本机是否有 | 位置 | 该包 `unity` 下限 |
|-|-|-|-|-|
| `com.unity.nuget.newtonsoft-json@3.2.1` | CoplayDev / CoderGamester | ✅ | `packages.tuanjie.cn\com.unity.nuget.newtonsoft-json@3.2.1` | 2018.4 |
| `com.unity.editorcoroutines@1.0.0` | CoderGamester | ✅ | `packages.tuanjie.cn\com.unity.editorcoroutines@1.0.0` | 2018.1 |
| `com.unity.test-framework` 1.1.33 / 1.4.5 | CoplayDev / 其余全部 | ✅（**无 1.1.31 / 1.3.3**） | 同上 | 2019.2 / 2019.4 |
| `com.unity.ext.nunit` 1.0.6 / 2.0.3 | test-framework 传递 | ✅ | 同上 | — |
| `com.unity.ugui@1.0.0` | CoplayDev / AnkleBreaker | ✅ | `BuiltInPackages\com.unity.ugui` | 2019.2 |
| `com.unity.modules.screencapture / imageconversion / uielements / jsonserialize / …` | CoplayDev | ✅ | `BuiltInPackages\` | 内置 |
| `org.nuget.*`（Roslyn / SignalR / System.Text.Json） | IvanMurzak 旧版 | ❌ 无 | 只有 `package.openupm.com`（见下） | — |
| `extensions.unity.playerprefsex@2.1.5` | IvanMurzak 0.9x | ✅ | `package.openupm.com\extensions.unity.playerprefsex@2.1.5` | — |

**关键结论**：CoplayDev 与 CoderGamester 的 C# 依赖 `{newtonsoft-json, editorcoroutines, test-framework}` **全部能在本机缓存里找到**，只是版本号需要显式 pin（见 5.2）。不需要联网、不需要 Tuanjie 私服有这些包。

### 1.3 本机已有的 MCP 足迹（本次调研最重要的发现）

`C:\Users\Admin\AppData\Local\Tuanjie\cache\packages\package.openupm.com\` 下有 6 个包：

```
com.ivanmurzak.unity.mcp@0.90.0
com.ivanmurzak.unity.mcp.animation@1.2.23
com.ivanmurzak.unity.mcp.particlesystem@1.2.23
com.ivanmurzak.unity.mcp.probuilder@1.2.2
extensions.unity.playerprefsex@2.1.5
com.tuyoogame.yooasset@2.3.15
```

顺着查下去，**同工作区的两个兄弟工程已经装过 IvanMurzak 的 Unity-MCP**：

| 工程 | manifest 里的条目 | 引擎版本 | 编译产物 |
|-|-|-|-|
| `D:\CODEX-PROJ\yoodou\1027-pingpang-newmain` | `com.ivanmurzak.unity.mcp 0.90.0` + 3 个扩展 | **`2022.3.61t9` / Tuanjie 1.6.8（与目标工程完全同版本）** | ✅ `Library\ScriptAssemblies\com.IvanMurzak.Unity.MCP.Editor.dll` 805 KB 等 16 个程序集，2026-09-29 18:42:49 |
| `D:\CODEX-PROJ\yoodou\1027-pingpang\game_1027` | 同上 | 无 Library（未打开过 / 已清） | — |

配置（`UserSettings\AI-Game-Developer-Config.json`，两个工程一致）：

```json
{ "host": "http://127.0.0.1:28607", "transportMethod": "streamableHttp",
  "authOption": "none", "connectionMode": "Custom", "keepServerRunning": true }
```

**但服务端从未落地**：全盘（`D:\CODEX-PROJ` 深度 6、`C:\Users\Admin` 深度 4）搜不到 `gamedev-mcp-server*`；两个工程都没有 `Library\mcp-server\`。

同一份配置还完整暴露了 0.90.0 的**实际工具表**（比 README 可信），其中与本次目标直接相关的默认开关状态：

| 工具 | 默认 | 对应需求 |
|-|-|-|
| `screenshot-game-view` / `screenshot-scene-view` / `screenshot-camera` | **disabled** | 截图（需手动开） |
| `screenshot-isolated` | enabled | 截图（仅单品） |
| `assets-refresh` | enabled | Refresh ✅ |
| `editor-application-set-state` | **disabled** | Play 模式（需手动开） |
| `console-get-logs` | enabled | Console ✅ |
| `gameobject-find` / `scene-get-data` / `gameobject-component-get` | enabled | 查对象 ✅ |
| `script-execute`（Roslyn 任意 C#） | enabled | 风险项 |

另外 `Assets\Plugins\NuGet\` 有 **85 个文件 / 17.3 MB** DLL（McpPlugin 8.3.0、ReflectorNet 5.4.0、Microsoft.AspNetCore.* 8.0.15），`.meta` 里 `Any: enabled: 1` —— **默认会进 Player 构建**（见 6.5）。

> 判读：Unity 侧在**同版本 Tuanjie 上编译通过**是 A 级事实；缺的只是 .NET 服务端二进制，而那个是要联网从 GitHub Release 拉的。所以 IvanMurzak 的定性是"差最后一步"，不是"不能用"。

### 1.4 客户端工具链

| 工具 | 版本 | 路径 | 说明 |
|-|-|-|-|
| Node | v24.14.0 | `D:\nodejs\node.exe` | 满足所有候选的 ≥18 |
| npm | 11.9.0 | `D:\nodejs\npm.cmd` | |
| Python | 3.14.3 | `C:\Python314\python.exe` | ⚠️ 高于 CoplayDev 声明的 3.10+，偏新 |
| uv / uvx | 0.12.8 | `C:\Users\Admin\.local\bin\uvx.exe` | ✅ 已装，CoplayDev 直接可用 |
| git | 2.52.0 | PATH | git URL 安装方式可用 |
| dotnet SDK | 无 | — | IvanMurzak 服务端是**预编译二进制**，不需要 SDK |

---

## 2. 候选实现对比表

Star / 最后 push / 未结 issue 均为 **2026-11-13** 通过 GitHub API 实测。

| # | 实现 | 地址 | Star | 最后 push | 未结 issue | License | Unity 侧形态 | MCP server | 通信 |
|-|-|-|-|-|-|-|-|-|-|
| 1 | **MCP for Unity**（CoplayDev） | `github.com/CoplayDev/unity-mcp` | 15,932 | 2026-10-30 | 130 | MIT | UPM `com.coplaydev.unity-mcp`（v10.3.0 / beta 10.3.1） | **Python**（PyPI `mcpforunityserver`，经 uv/uvx） | HTTP `:8080/mcp`（默认）/ stdio |
| 2 | **AI Game Developer**（IvanMurzak） | `github.com/IvanMurzak/Unity-MCP` | 4,632 | 2026-11-12 | 55 | Apache-2.0 | UPM `com.ivanmurzak.unity.mcp`（本机缓存 0.90.0；最新 1.11.1） | **.NET 自包含二进制** `gamedev-mcp-server`（下载到 `Library/mcp-server/<rid>/`） | stdio / streamableHttp |
| 3 | **MCP Unity**（CoderGamester） | `github.com/CoderGamester/mcp-unity` | 2,018 | 2026-10-11 | 7 | MIT | UPM `com.gamelovers.mcp-unity` v1.5.0 | **Node.js**（包内 `Server~/build/index.js`） | WebSocket `:8090` |
| 4 | **AnkleBreaker Unity MCP** | `github.com/AnkleBreaker-Studio/unity-mcp-plugin` | 257 | 2026-10-23 | 0 | AnkleBreaker Open License（非 OSI） | UPM `com.anklebreaker.unity-mcp` v2.41.4 | **Node.js**（独立仓库 `unity-mcp-server`） | 本地 HTTP `:7890` |
| 5 | **UnityMCP**（原 Arodoid，现 jackwrichards） | `github.com/jackwrichards/UnityMCP` | 527 | **2025-03-18**（停更 ≈20 个月） | 12 | **CC BY-NC 4.0** | 直接拷 `UnityMCPPlugin/` 进 `Assets/` | **Node.js** | WebSocket `:8080` |
| 6 | Glade MCP（长尾，未深查） | `github.com/Glade-tool/glade-mcp` | 204 | 2026-11-01 | 0 | MIT | Unity + Godot 双端 | 未核 | 未核 |
| 7 | AIBridge（长尾，未深查） | `github.com/liyingsong99/AIBridge` | 227 | 2026-11-10 | 0 | MIT | Unity harness + CLI | 未核 | 未核 |

**关于题面点名的 `Arodoid/UnityMCP` 与 `justinpbarnett/unity-mcp`**：

- `Arodoid/UnityMCP` 已改名/转移到 `jackwrichards/UnityMCP`（GitHub API 直接 301 到该仓库，repo id `916889975` 不变）。
- `justinpbarnett/unity-mcp` 已**转入 CoplayDev 组织**（API 返回 `full_name: CoplayDev/unity-mcp`，repo id `950564038` 与 #1 相同）。所以题面里这两个名字，现在分别对应表中的 #5 和 #1，不是两个独立项目。

维护活跃度判读：

- #1 #2 #3 均为周级提交 + 月度 release，属"活跃"；#1 有 130 个未结 issue，说明使用量大但积压也多。
- #3 已宣布 2.0 迁移到 Unity CLI + `com.unity.pipeline`，并明确 "Unity 2022.3 support ends with release 1.4.0" —— 对 2022.3 来说这是**维护终点**（见 4.3）。
- #4 活跃（周级）但社区小；2022.3 只做了 API 编译检查、没有活体验证（见 4.4）。
- #5 已实质停更，且 **CC BY-NC 4.0 禁止商业使用** —— 对商业游戏项目直接出局，不需要再评估技术可行性。

---

## 3. 五项能力覆盖矩阵

图例：✓ 开箱可用　◐ 需改配置/自定义　✗ 无

| 实现 | 截图（Game 视图） | Refresh / 重编译 | 进/退 Play | 读 Console | 查场景对象 | 备注 |
|-|-|-|-|-|-|-|
| **#1 CoplayDev** | **✓** `manage_camera` action=`screenshot`，`capture_source=game_view`（默认），走 `ScreenCapture` API，**含 Screen Space-Overlay UI**；`include_image=true` 直接回 base64 PNG，`max_resolution` 默认 640；另有 `scene_view` / 六视角 `surround` / 轨道 `orbit` | **✓** `refresh_unity`："asset database refresh + optionally a script compilation" | **✓** `manage_editor` action=`play` / `pause` / `stop` | **✓** `read_console`（get / clear） | **✓** `manage_scene`(get_hierarchy 等) / `find_gameobjects`(name/tag/layer/component/path) / `manage_gameobject` / `manage_components` / `manage_prefabs` | 5/5，且都是 core 组默认开启 |
| **#2 IvanMurzak 0.90.0** | ◐ `screenshot-game-view` 存在但**默认 disabled**；`screenshot-isolated` 默认开 | ✓ `assets-refresh` 默认开 | ◐ `editor-application-set-state` 存在但**默认 disabled**（另有 `editor-application-get-state` 也默认关） | ✓ `console-get-logs` 默认开 | ✓ `gameobject-find` / `scene-get-data` / `gameobject-component-get` 默认开 | 5/5 可达，但要改 2 个默认开关；另有 `script-execute`（Roslyn）可兜底做任何事 |
| **#3 CoderGamester** | **✗** 工具表里**没有截图**（只能靠 `execute_menu_item` 调自写菜单项） | ✓ `recompile_scripts` | ◐ `set_play_mode_status`（play/pause/stop/step），但被归在 "MCP App tools"，README 标注依赖 VS Code 1.109+ 的 MCP App 能力 | ✓ `get_console_logs` / `send_console_log` | ✓ `get_scene_info` / `get_gameobject` / `unity://scenes-hierarchy` | 3.5/5，截图是硬缺口 |
| **#4 AnkleBreaker** | ✓ 声明有 Screenshots（`graphics-capture` / `editor-capture` 在验证清单里） | ✓ 有编译诊断与重编译 | ✓ 有 MPPM / Play Mode 生命周期控制（"四种 Play Mode reload 配置"） | ✓ Console 与编译诊断 | ✓ Scenes/objects/components/引用 | 5/5 声称，但活体验证只在 Unity 6000.6.2f1 |
| **#5 jackwrichards** | ✗ | ✗（只能靠 `execute_editor_command` 写 C# 间接做） | ✗（同上，间接） | ✓ `get_logs` | ✓ `get_editor_state`（含层级） | 2/5 + 任意 C#，且已停更 |

---

## 4. 逐个 Tuanjie 兼容性判定

判定口径：**"标准 UPM 包 + 依赖能在 2022.3 找到"** 是"可直接装"的必要条件；再叠加"是否有人在 Tuanjie 上跑过"。

### 4.1 #1 CoplayDev —— **改造后可装（推荐首选）**

**依据**

1. **版本门槛达标（B）**：`MCPForUnity/package.json` 写的是 `"unity": "2021.3"`，不是 Unity 6。依赖只有 7 个内置 module + `com.unity.nuget.newtonsoft-json: 3.0.2` + `com.unity.test-framework: 1.1.31` —— 前者缓存有 3.2.1，后者缓存有 1.1.33/1.4.5，**全部可在本机解析**。
2. **官方 CI 覆盖 2022.3（B）**：维护者 PR #1429 的正文写明 "Unity: 1422 tests on each of **2021.3, 2022.3**, 6000.0 and 6000.4, with 0 failures"；#1479、#1477、#1481 的测试版本也都落在 `2022.3.62f3` 一类。
3. **Tuanjie 实跑足迹（C，共 4 条独立证据）**：
   - issue **#179** 标题就是 "Issues with MCP Plugin in **Tuanjie 1.6** Engine (Based on Unity 2022 LTS)"（Tuanjie 1.6 = 2022.3.61t9 世代），反馈三件事：导入后长时间编译、端口占用报错、**工程有脚本错误时插件失效**；维护者逐条回复了，最后因缺日志关单。
   - PR **#1282** 的兼容性栏直接写 "Unity version(s) tested: **Tuanjie 2022.3.62t11** on Windows 11"，并跑通 1330 个 Python 测试 + 包导入编译 0 error。
   - PR **#1199** 的测试记录写 "**Tuanjie** EditMode `MCPForUnityTests`：15 total, 14 passed, 0 failed"。
   - issue **#1491** 的环境表：`Tuanjie 1.10.4 (Unity 2022.3.62t16 fork), Windows 10`，包 10.3.0 正常干活，问题是"编辑器失焦时 stdio 队列 30s+ 才执行"。
   → 结论：**不是"理论支持"，是"别人已经在 Tuanjie 上跑起来了"**，且有已知的 Tuanjie 侧小毛病（见 6.1/6.2）。
4. **需改造的点**：`MCPForUnity/Runtime/MCPForUnity.Runtime.asmdef` 的 `includePlatforms` 是空数组 → Runtime 程序集参与 Player 构建（6.5）；服务端要联网；包本身要走本地 `file:` 而不是 git URL（离线）。

**判定：改造后可装。**

### 4.2 #2 IvanMurzak —— **改造后可装，但卡在服务端**

**依据**

1. **Unity 侧已在本机同版本引擎上编译通过（A，最强证据）**：`1027-pingpang-newmain` 的 `ProjectVersion.txt` 是 `2022.3.61t9` / `1.6.8`，与目标工程完全一致；`Library\ScriptAssemblies\` 里有 `com.IvanMurzak.Unity.MCP.Editor.dll`(805 KB)、`.Runtime.dll`、`.DependencyResolver.dll` 及三个扩展的 Editor/Runtime 程序集，时间戳 2026-09-29 18:42:49。**这不是文档承诺，是这台机器上编译出来的产物。**
2. **依赖形态（A/B 混合）**：本机缓存的 `0.90.0` 的 `package.json` 依赖只剩 `com.unity.test-framework 1.1.33` + `com.unity.modules.uielements` + `extensions.unity.playerprefsex 2.1.5`，**已不含早期版本的那一串 `org.nuget.*`**（对照 OpenUPM 上 0.2.x–0.21.0 的 packument，当时是 15 个 `org.nuget.microsoft.*`）。三方 DLL（McpPlugin 8.3.0 / ReflectorNet 5.4.0 / AspNetCore 8.0.15）改为**由包内 `Editor/DependencyResolver` 在导入时解析并落到 `Assets/Plugins/NuGet/`**（本机实测 85 个文件 / 17.3 MB）。这一步要么联网取 NuGet，要么从兄弟工程整目录复制。
3. **服务端是硬卡点（A/B）**：`Editor/Scripts/McpServerManager.cs` 明确按 RID 下载 `gamedev-mcp-server-win-x64.zip` 到 `../Library/mcp-server/win-x64/gamedev-mcp-server.exe` 并校验 `SHA256SUMS`；`DeviceAuthService.cs` / `MainWindowEditor.Connection.cs` 显示默认还有一条 **Cloud 模式**要连 `ai-game.dev` 做 OAuth 设备码校验（"Requires network access to ai-game.dev"）。本机全域无该二进制，两个兄弟工程也没 `Library/mcp-server`。
4. **2022.3 曾经断供过（C）**：issue #719 "Compilation errors after upgrading to 0.68.0"，`ViewQuery` 类型找不到，报错文件名带 `pre-Unity.6.5` 后缀，用户质问"Have you given up support for the Unity 2022.X series?"，当天关单。说明这条线对 2022.3 的支撑是**版本敏感**的，不能盲升最新（1.11.1 未验证）。

**判定：改造后可装**（C# 侧本机已证明；需 pin 0.90.0 + 解决服务端二进制 + 切 Custom 模式 + 处理 17 MB DLL 进包）。

### 4.3 #3 CoderGamester —— **改造后可装，但缺截图**

**依据**

1. `package.json`：`"unity": "2022.3"`（明确写了 2022.3，比 #1 还保守），依赖 `newtonsoft-json 3.2.1`（缓存有）+ `editorcoroutines 1.0.0`（缓存有）+ `test-framework 1.3.3`（**缓存没有**，需 pin 到 1.4.5）。
2. 但 README 的 Requirements 写的是 "**Unity 6 or later** - to install the server"，与 package.json 自相矛盾；且 draft PR **#154** 宣布 2.0 迁移到 Unity CLI + `com.unity.pipeline`，"**Unity 2022.3 support ends with release 1.4.0**"。也就是说 2022.3 是**维护终点**，接进去等于接一条不再前进的分支。
3. 历史 2022.3 专属编译错误：issue **#5** "Missing ConsoleWindowUtility on Unity 2022.3"，`GetConsoleLogsResource.cs(96,13): error CS0103` —— 它读 Console 用的是 Unity 内部 API，内部结构一变就编译不过；Tuanjie 若改过内部类，风险同类。
4. 其他已知问题：issue #6（包内 `Server~/node_modules` 无 meta，刷一屏警告）、#94（进 Play 模式断连后经常连不回来）。
5. **能力缺口**：工具表里没有任何截图工具。

**判定：改造后可装**（能装、能跑，但要自己写截图工具 + 接受 2022.3 断供）。

### 4.4 #4 AnkleBreaker —— **改造后可装，但属"未验证区"**

1. `package.json`：`"unity": "2021.3"` + `unityRelease: 18f1`，依赖只有 `com.unity.ugui 1.0.0` + `com.unity.test-framework 1.1.33` —— **本机缓存/内置全有，是依赖面最干净的一个**。
2. Server 是独立 Node 仓库，需要 `npm install`（一次性联网）。
3. README 自述："declared minimum remains Unity 2021.3.18f1 … **Actual older-editor execution is deferred; current live validation uses Unity 6000.6.2f1**" —— 即 2022.3 只有 API 编译检查（78 个源文件过 min-version API 检查），没有活体验证。
4. License 是 **AnkleBreaker Open License v1.0**（署名要求 + 禁止转售），不是 MIT，商业项目需要法务过一眼。

**判定：改造后可装，但风险高于 #1**（零外部依赖是优点，缺 2022.3 活体验证 + 非标准许可是缺点）。

### 4.5 #5 jackwrichards（原 Arodoid）—— **装不了 / 不建议**

1. 三个工具：`get_editor_state`、`execute_editor_command`、`get_logs`。没有截图、没有 Play、没有 Refresh。
2. 安装方式是**把 `UnityMCPPlugin/` 拷进 `Assets/`**，不是 UPM，不受包管理器约束，卸载靠手删。
3. 最后 push 2025-03-18（≈20 个月未动）。
4. License **CC BY-NC 4.0**：禁止商业使用。

**判定：装不了（合规层面直接出局）。**

### 4.6 长尾 #6 Glade / #7 AIBridge

仅从 GitHub 搜索拿到 Star/时间，**未做依赖级核查**。两者都不在"2022.3 + Tuanjie"的已知证据链里，若要走需另开一轮调研。列入表中只为"候选数量完整"，不构成推荐。

### 4.7 小结

| 判定 | 实现 |
|-|-|
| 可直接装（零改动） | **无**（每个都至少需要"服务端一次性联网"） |
| **改造后可装** | #1 CoplayDev（推荐）、#2 IvanMurzak、#3 CoderGamester、#4 AnkleBreaker |
| 装不了 | #5 jackwrichards（License + 停更 + 能力缺口） |
| 未验证 | #6 Glade、#7 AIBridge |

---

## 5. 推荐落地（#1 CoplayDev，最小步骤）

### 5.1 前置决策

必须先回答一个问题：**"一次性联网"能不能接受？**

- 能 → 走 5.2–5.6，1.5–2 人日到"截图跑通"。
- 不能 → 直接看第 7 节自建方案，别在 MCP 上耗。

### 5.2 Unity 侧：本地化安装 + pin 依赖（离线）

**不要用 git URL**（`https://github.com/CoplayDev/unity-mcp.git?path=/MCPForUnity#main` 会在首次解析时联网）。改为：

```powershell
# 有网机器上执行一次，产物随仓库/内网盘带过来
git clone --depth 1 --branch v10.3.0 https://github.com/CoplayDev/unity-mcp.git D:\CODEX-PROJ\tools\unity-mcp
```

`Packages/manifest.json` 增加 3 行（顺序无关）：

```json
"com.coplaydev.unity-mcp": "file:../../../tools/unity-mcp/MCPForUnity",
"com.unity.nuget.newtonsoft-json": "3.2.1",
"com.unity.test-framework": "1.1.33"
```

> 相对路径的基准是 `Packages/` 目录，和本工程现有的 `"com.youdoogame.framework": "file:../../sdk"` 同一套规则：`Packages/../../../tools` = `D:\CODEX-PROJ\tools`。若嫌绕，直接写绝对路径 `file:D:/CODEX-PROJ/tools/unity-mcp/MCPForUnity` 也能用，只是换机器要改。
> 为什么必须显式 pin：包自己请求的是 `newtonsoft-json 3.0.2` 和 `test-framework 1.1.31`，这两个**版本**本机缓存没有；UPM 在无网时会直接失败，不会自动"向上取"。显式写 3.2.1 / 1.1.33 才能命中 `packages.tuanjie.cn` 缓存。
> 副作用：工程会多出 Test Runner（`com.unity.test-framework`），菜单栏多一项 `Window > General > Test Runner`，不影响构建。

### 5.3 Unity 侧：把 Runtime 程序集改成 Editor-only

`MCPForUnity/Runtime/MCPForUnity.Runtime.asmdef` 当前：

```json
{ "name": "MCPForUnity.Runtime", "includePlatforms": [], "autoReferenced": true }
```

改成：

```json
{ "name": "MCPForUnity.Runtime", "includePlatforms": ["Editor"], "autoReferenced": true }
```

> 目的：不让这个程序集进 Player。改完必须验证 Editor 程序集仍能引用它（`MCPForUnity.Editor.asmdef` 有引用它就跑一次编译）。若编译失败，退而求其次：保留 Runtime，但在 Build 前用 `IPreprocessBuildWithReport` 断言包里没有 MCP 代码 —— 不如直接改 asmdef 干净。

### 5.4 服务端：两条路，二选一

**A. uvx 懒缓存（最省事）**

```powershell
# 有网时跑一次，之后 uv 会命中本地 wheel 缓存
uvx --from mcpforunityserver==<pin 到与包同版本> mcp-for-unity --help
```

缓存位置：`uv cache dir`（默认 `%LOCALAPPDATA%\uv\cache`）。之后断网仍可启动。

**B. 离线 venv（最可控，推荐给"工程必须离线"的场景）**

```powershell
# 有网机器
uv venv --python 3.12 D:\CODEX-PROJ\tools\mcp-venv
uv pip install --python D:\CODEX-PROJ\tools\mcp-venv\Scripts\python.exe mcpforunityserver==<pin>
# 整个 D:\CODEX-PROJ\tools\mcp-venv 拷到目标机（别放进工程目录，避免被 git / Unity 扫描）
```

> Python 选 3.12 而不是本机的 3.14：上游只声明 "Python 3.10+"，3.14 太新，FastMCP/pydantic 一类依赖的兼容性没有证据。本机已有 uv，`uv venv --python 3.12` 会自动下载解释器（这也是一次性联网）。

### 5.5 客户端配置（供参考，客户端接入本身是另一个待确认项）

stdio（最稳，单工程单实例）：

```json
{ "mcpServers": { "unityMCP": {
    "command": "D:\\CODEX-PROJ\\tools\\mcp-venv\\Scripts\\mcp-for-unity.exe",
    "args": ["--transport", "stdio"] } } }
```

HTTP（多客户端共享一个 server）：

```json
{ "mcpServers": { "unityMCP": { "url": "http://localhost:8080/mcp" } } }
```

### 5.6 五项能力验收清单（**待执行**，不是已通过）

| # | 操作 | 期望 | 失败时看哪 |
|-|-|-|-|
| 1 | `manage_camera` `action=screenshot`、`include_image=true`、`capture_source=game_view` | 返回 base64 PNG，画面含 Screen Space-Overlay 的 UGUI | 是否 Editor 失焦（焦点唤醒逻辑对 `Unity.exe` 硬编码，见 6.2）；`Library/McpEditorScreenshots` 有无落盘 |
| 2 | 改一行 `Assets/Scripts` 里的注释 → `refresh_unity` | 触发重编译，返回里能看到编译结果 | `read_console` 里有无 `Compilation` 相关条目 |
| 3 | `manage_editor` `action=play` → 等 2s → `action=stop` | `EditorApplication.isPlaying` 翻转，Game 视图动起来 | 域重载后客户端是否重连（见 6.1） |
| 4 | 临时脚本里 `Debug.LogError("MCP_PROBE")` → `read_console` `types=["error"]` | 能捞到这条，且类型正确 | #1477 修过"Log 被误判成 Exception"的 bug，确认包版本 ≥ 含该修复 |
| 5 | `manage_scene` `action=get_hierarchy`（**分页**，大场景必须带 `page_size`，返回里有 `next_cursor`）+ `find_gameobjects` `name=Snake` | 返回层级树与该对象的组件列表 | 场景是否已加载、是否在 Prefab Stage |

**额外必测一条（针对本项目）**：故意写一个编译错误，验证"编译错误时 MCP 是否还活着"（见 6.1）。这条决定它能不能用来"让 AI 自己修编译错误"。

---

## 6. 风险清单

| # | 风险 | 等级 | 证据 | 对策 |
|-|-|-|-|-|
| 6.1 | **编译错误时插件失效** —— 这与"用 AI 修编译错误"的诉求正面冲突 | **高** | issue #179，维护者原话："When there's a compilation error, the MCP plugin is indeed ineffective. Yes, it is something that we need to take care of." | 验收单列一条实测；把"修编译错误"降级为"看 `Editor.log` / 让 AI 改代码后人工点 Refresh"；或自建桥（第 7 节）不依赖域重载成功 |
| 6.2 | **`Unity.exe` 硬编码** —— 焦点唤醒在 Tuanjie 上静默 no-op | 中 | 官方 troubleshooting 原文："On Windows, the nudge now requires an absolute project path matching exactly one running **`Unity.exe`** process."；Tuanjie 进程是 `Tuanjie.exe` | 只影响"测试跑飞时抢焦点"，不影响主链路；可在客户端设 `UNITY_MCP_DISABLE_FOCUS_NUDGE=1` 明确关掉，别指望它 |
| 6.3 | **Play 模式域重载断连** | 中 | issue #1491（32s 卡顿）、CoderGamester #94（进 Play 断连不重连）；这是所有 Editor 内桥的通病 | 客户端要能重连；`Enter Play Mode Options` 关掉 Reload Domain 可缓解（但会改变工程行为，需评估） |
| 6.4 | **写脏 `ProjectSettings/EditorSettings.asset`** | 中 | PR #1481：`run_tests` 的 PlayMode 路径会把 `m_EnterPlayModeOptionsEnabled: 1` 落盘到 git diff；该修复截至 2026-10-19 仍是 open | 不用 `run_tests`；或每次跑完 `git diff ProjectSettings/` 检查 |
| 6.5 | **Editor-only 包进 Player 构建** | 中 | 本机实测：`MCPForUnity.Runtime.asmdef` 的 `includePlatforms: []`；IvanMurzak 更严重 —— `Assets/Plugins/NuGet` 里 17.3 MB DLL 的 `.meta` 是 `Any: enabled: 1` | 按 5.3 改 asmdef；出包前 `grep -r "MCPForUnity" Library/ScriptAssemblies` 或看 `Editor.log` 的 `BuildReport` |
| 6.6 | **任意 C# 执行**（`execute_code` / `script-execute`） | 中 | CoplayDev 工具表有 `execute_code`（`scripting_ext` 组）；PR #1479 自述 "this is still a guardrail, not a sandbox … reflection, P/Invoke or a shell can bypass any source-text check" | 用 `manage_tools` 关掉 `scripting_ext` 组；只开 core |
| 6.7 | **Python 3.14 兼容性** | 低-中 | 上游只声明 "Python 3.10+"，本机是 3.14.3 | 用 uv 建 3.12 venv（5.4B） |
| 6.8 | **版本漂移**（默认分支是 `beta`） | 中 | 仓库 default branch = `beta`；README 的 git URL 默认给 `#main`，beta 用户拿到的又是另一套 | 固定 tag（如 `v10.3.0`）+ 锁 `packages-lock.json` 提交入库 |
| 6.9 | **Tuanjie 私服缺包** | 低 | 本机缓存已覆盖全部所需依赖（1.2） | 装机后把 `Packages/packages-lock.json` 一起提交，防二次解析 |

---

## 7. 若 no-go：自建零依赖 Editor 桥（推荐作为 Plan B）

如果"服务端一次性联网"也不接受，最省事的不是改造任何 MCP 实现，而是**自己写一个只依赖 `UnityEditor` 的文件队列桥**。这条路完全满足题面约束：Editor-only C#、不联网、不动 `manifest.json`。

### 7.1 形态

```
Assets/Editor/McpBridge/            ← 纯 Editor 目录，自动 Editor-only 程序集，零 UPM 依赖
  Bridge.cs                         ← [InitializeOnLoad]，EditorApplication.update 轮询
  Ops/Screenshot.cs / Refresh.cs / PlayMode.cs / Console.cs / Scene.cs
Library/McpBridge/inbox/<id>.json   ← 客户端写入请求
Library/McpBridge/outbox/<id>.json  ← 编辑器写回结果（含 base64 PNG）
```

- 轮询而不是监听：`EditorApplication.update` 里比对目录 mtime，10 行代码，避开 `FileSystemWatcher` 在 Unity 里的线程坑。
- 序列化：用 `JsonUtility`（内置）或手写 `StringBuilder`，**不引入 Newtonsoft**，一个包都不加。
- 能力映射：`ScreenCapture.CaptureScreenshotAsTexture()` → PNG → base64（截图，含 Overlay UI）；`AssetDatabase.Refresh()` + `CompilationPipeline.RequestScriptCompilation()`（Refresh）；`EditorApplication.isPlaying` / `isPlayingOrWillChangePlaymode`（Play）；`Application.logMessageReceived` 环形缓冲 500 条（Console）；`SceneManager.GetActiveScene().GetRootGameObjects()` 递归（查对象）。
- 客户端：任意脚本轮询 outbox（Node/Python 都行，本机都有），要 MCP 外壳再套一层 stdio server，20 行。

### 7.2 成本与取舍

| 维度 | 自建桥 | 接 CoplayDev |
|-|-|-|
| 工作量 | **2–3 人日**（含 5 项能力 + 错误处理 + 文档） | 1.5–2 人日（含服务端引导与改造） |
| 联网 | **零** | 一次性 |
| 改 manifest | **零** | 3 行 |
| 能力上限 | 只有你写的 5 项 | 50 个工具（材质、Prefab、测试、Profiler、构建…） |
| 维护 | 自己扛，Unity 升级要跟着改 | 上游扛，但要看 2022.3 断供节奏 |
| 编译错误时可用性 | **更好**：桥在独立 Editor 程序集里，用户程序集编译失败时 `[InitializeOnLoad]` 通常仍能跑（需实测确认） | 受 6.1 限制 |

> 如果目标只是"验收 5 项能力"，自建桥的性价比其实高于接 MCP；接 MCP 的真正价值在"以后还想让 AI 干别的"。

---

## 8. 结论

### 一句话

**有条件 go：选 CoplayDev 的 MCP for Unity（固定 `v10.3.0` + 本地 `file:` 安装 + pin `newtonsoft-json 3.2.1` / `test-framework 1.1.33` + Runtime asmdef 改 Editor-only），Unity 侧可完全离线，服务端一次性联网引导；但"编译错误时插件失效"这条必须先实测通过，否则它撑不起"AI 自修编译错误"的用法，应退回自建桥。**

### 三个条件（缺一即降级为 no-go）

1. 允许**一次性联网**（uvx 拉 Python 服务端，或离线 venv 引导）。
2. 允许 `Packages/manifest.json` **增加 3 行** + `packages-lock.json` 变更。
3. 接受 5.3 的 asmdef 改造与 6.6 的工具裁剪（关 `execute_code`）。

### 如果要立刻动手，建议的顺序

1. 先在**兄弟工程 `1027-pingpang-newmain`**（同版本引擎、已装 IvanMurzak 0.90.0）上补一次服务端二进制，验证"Tuanjie + 任一 MCP 能否真的截图" —— 这是**零成本**的可行性探针，不动目标工程。
2. 探针通过 → 在目标工程按 5.2–5.5 接 CoplayDev。
3. 探针失败（例如 Tuanjie 的 `ScreenCapture` 或域重载行为异常）→ 直接走第 7 节自建桥，不要再在 MCP 选型上花时间。

---

## 附录 A：证据索引

**本机路径（A 级）**

- `D:\CODEX-PROJ\yoodou\pose-snack-unity\Packages\manifest.json`、`packages-lock.json`
- `D:\CODEX-PROJ\yoodou\pose-snack-unity\ProjectSettings\ProjectVersion.txt`（`2022.3.61t9` / `1.6.8`）
- `C:\Users\Admin\AppData\Local\Tuanjie\cache\packages\packages.tuanjie.cn\`（newtonsoft 3.2.1 / editorcoroutines 1.0.0 / test-framework 1.1.33·1.4.5）
- `C:\Users\Admin\AppData\Local\Tuanjie\cache\packages\package.openupm.com\com.ivanmurzak.unity.mcp@0.90.0\`
- `D:\CODEX-PROJ\yoodou\1027-pingpang-newmain\ProjectSettings\ProjectVersion.txt`、`Library\ScriptAssemblies\com.IvanMurzak.Unity.MCP.*.dll`、`UserSettings\AI-Game-Developer-Config.json`、`Assets\Plugins\NuGet\`
- `D:\tuanjie_editor\2022.3.61t9\Editor\Data\Resources\PackageManager\BuiltInPackages\`（65 个）

**上游链接（B/C 级）**

- CoplayDev 仓库与包清单：<https://github.com/CoplayDev/unity-mcp> ｜ <https://raw.githubusercontent.com/CoplayDev/unity-mcp/beta/MCPForUnity/package.json>
- CoplayDev 安装要求（Unity 2021.3+ / Python 3.10+ / uv）：<https://coplaydev.github.io/unity-mcp/getting-started/install>
- CoplayDev 工具目录（50 项，含 `refresh_unity` / `read_console` / `find_gameobjects`）：<https://coplaydev.github.io/unity-mcp/reference/tools>
- `manage_editor`（play/pause/stop）：<https://coplaydev.github.io/unity-mcp/reference/tools/core/manage_editor>
- `manage_camera`（screenshot / ScreenCapture / include_image）：<https://coplaydev.github.io/unity-mcp/reference/tools/core/manage_camera>
- CoplayDev 排障（`Unity.exe` 硬编码原文）：<https://coplaydev.github.io/unity-mcp/guides/troubleshooting>
- CoplayDev 多实例路由：<https://coplaydev.github.io/unity-mcp/guides/multi-instance>
- Tuanjie 相关 issue/PR：#179 <https://github.com/CoplayDev/unity-mcp/issues/179> ｜ #1491 <https://github.com/CoplayDev/unity-mcp/issues/1491> ｜ #1282 <https://github.com/CoplayDev/unity-mcp/pull/1282> ｜ #1199 <https://github.com/CoplayDev/unity-mcp/pull/1199> ｜ #1429（CI 矩阵）<https://github.com/CoplayDev/unity-mcp/pull/1429> ｜ #1481（EditorSettings 写脏）<https://github.com/CoplayDev/unity-mcp/pull/1481> ｜ #1479（execute_code 非沙箱）<https://github.com/CoplayDev/unity-mcp/pull/1479>
- IvanMurzak：<https://github.com/IvanMurzak/Unity-MCP> ｜ 2022.3 编译中断 issue #719 <https://github.com/IvanMurzak/Unity-MCP/issues/719> ｜ release 1.11.1 <https://github.com/IvanMurzak/Unity-MCP/releases/tag/1.11.1>
- CoderGamester：<https://github.com/CoderGamester/mcp-unity> ｜ package.json <https://raw.githubusercontent.com/CoderGamester/mcp-unity/main/package.json> ｜ 2022.3 编译错 issue #5 <https://github.com/CoderGamester/mcp-unity/issues/5> ｜ 2.0 放弃 2022.3 的 PR #154 <https://github.com/CoderGamester/mcp-unity/pull/154>
- AnkleBreaker：<https://github.com/AnkleBreaker-Studio/unity-mcp-plugin> ｜ package.json <https://raw.githubusercontent.com/AnkleBreaker-Studio/unity-mcp-plugin/main/package.json>
- jackwrichards（原 Arodoid）：<https://github.com/jackwrichards/UnityMCP>

## 附录 B：未验证项（诚实清单）

1. 未在目标工程实际安装、未启动编辑器、未跑通任何一次 MCP 握手 —— 5.6 的验收清单全部是"待执行"。
2. CoplayDev 的 50 个工具里，`manage_camera` 的截图在 **Tuanjie 的 Game 视图 + URP/Built-in** 下是否字节级正常，无直接证据（只有 issue #1491 证明这套包在 Tuanjie 上"能干活"，没证明"截图正常"）。
3. #2 IvanMurzak 的 1.11.1 依赖形态未核（本机缓存是 0.90.0，两者架构差一个 RQL 重构）；若要跟进，应固定 0.90.0 而不是最新。
4. #6 Glade、#7 AIBridge 只核了 Star/时间，未核依赖与 Unity 版本要求。
5. `uvx` 首次拉取的具体体积、以及 Python 3.14 是否真的不兼容，均未实测。
