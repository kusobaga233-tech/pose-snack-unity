# GameDev-MCP 探针报告（服务端侧 / 无编辑器）

> 探针工程：`D:\CODEX-PROJ\yoodou\1027-pingpang-newmain`（Tuanjie `2022.3.61t9` / `1.6.8`，与目标工程同版本）
> 探针时间：2026-11-13 14:05–14:20（Asia/Shanghai）
> 探针范围：**服务端二进制获取 + 独立启动 + MCP 握手 + Unity 侧版本比对**。全程**没有启动 Tuanjie 编辑器**（本 shell 无法保留 GUI 进程），因此所有"工具真实执行"的结果仍为待验。
> 写入范围：本文件是唯一写入目标工程的产物；探针工程的 `Assets/`、`Packages/`、`ProjectSettings/` 未改动；下载物与脚本只落在系统临时目录 `%TEMP%\dsh-mcp-probe`（本机解析为 `D:\CDriveOffload\Temp\dsh-mcp-probe`）。

---

## 0. 结论速览

| 问题 | 结果 | 证据等级 |
|-|-|-|
| 服务端二进制拿到了吗 | **拿到了**：官方 Release `v9.2.5`、win-x64、43.35 MiB、SHA256 与官方 `SHA256SUMS` 一致 | **A** |
| 能独立启动吗 | **能**：stdio 与 streamableHttp 两种模式都起来，无崩溃，端口正常监听 | **A** |
| MCP 握手能完成吗 | **能**：`initialize` 成功，协议 `2025-06-18`，server = `gamedev-mcp-server 9.2.5.0` | **A** |
| `tools/list` 有工具吗 | **没有**：返回 `{"tools":[]}`。服务端只做代理，工具全部由 Unity 编辑器插件注入，无编辑器 = 0 工具 | **A** |
| 版本对齐吗 | **精确对齐**：插件 0.90.0 硬编码 `ServerVersion = "9.2.5"`，下载到的正是 9.2.5 | **A/B** |
| 五项能力有对应工具吗 | **有，3 项开箱可用，2 项需改默认开关**（截图、Play 默认 disabled） | **B** |
| 端到端还缺什么 | **只缺"编辑器在场"**：连接、工具注册、真实截屏/进 Play 全部未验证 | — |

**一句话**：这条 MCP 路线**值得继续**——服务端这块唯一的"外部未知"已经被证实可获取、可校验、可启动、可握手；剩下的全部风险都集中在"编辑器开起来之后"这一段，而这一段恰好是没法在无 GUI 环境里替代的。

---

## 1. 方法与边界

### 1.1 证据等级

沿用 `MCP_FEASIBILITY.md` 的约定：

| 等级 | 含义 |
|-|-|
| **A** | 本机实测产物 / 文件系统事实 / 进程输出 |
| **B** | 上游源码、包内 `package.json`、编译产物中的声明 |
| **C** | 文档、issue、间接推断 |

### 1.2 边界与意外发现

- **未启动任何 GUI 程序**，未对探针工程做任何 `Start-Process`。
- 探针期间发现**目标工程的编辑器当时正在运行**：进程 `Tuanjie` PID 26048，窗口标题 `pose-snack-unity - Untitled ...`，启动于 13:24。本探针**未与其交互、未向其发送任何命令**。这一点会影响第 8 节的手工验证安排（不要在同一编辑器实例里切换工程）。
- 本机 `%TEMP%` 实际被重定向到 `D:\CDriveOffload\Temp`，所有下载物、解压物、客户端脚本均在该目录下。

---

## 2. 服务端获取

### 2.1 先本地找（结果：全盘为空）

| 搜索位置 | 结果 |
|-|-|
| `%LOCALAPPDATA%`（`C:\Users\Admin\AppData\Local`，递归） | 无 `gamedev-mcp-server*` |
| `%TEMP%`（→ `D:\CDriveOffload\Temp`） | 无 |
| `D:\npm-cache`、`C:\Users\Admin\AppData\Roaming\npm\node_modules`（`npm root -g`） | 无 |
| `C:\Users\Admin\.nuget\packages` | 无 |
| `D:\nodejs`、`D:\CODEX-PROJ`（递归） | 无 |
| 探针工程 `Library\`、`Assets\Plugins\NuGet\` | 无 `mcp-server` 目录，无二进制 |
| 目标工程 | 未写入、未搜索产物（按约束不碰） |

> 与调研报告 1.3 节结论一致：**Unity 侧编译产物在，服务端二进制从未落地**。

### 2.2 版本线索（关键：服务端版本 ≠ 插件版本）

从探针工程里已编译的插件源码读到硬编码（`Library\PackageCache\com.ivanmurzak.unity.mcp@0.90.0\Editor\Scripts\McpServerManager.cs`）：

```csharp
// line 148
public const string ServerVersion = "9.2.5";          // 服务端版本被 pin 死，与插件 0.90.0 无关
// line 253
=> $"https://github.com/IvanMurzak/GameDev-MCP-Server/releases/download/{ServerReleaseTag(ServerVersion)}/{ExecutableZipName}";
// 资源名 gamedev-mcp-server-<rid>.zip；Windows 落盘 ../Library/mcp-server/win-x64/gamedev-mcp-server.exe
// line 524
File.WriteAllText(Path.Combine(payloadFolder, "version"), ServerVersion);   // 版本标记文件，内容无换行
```

这也解释了为什么"插件 0.90.0"对应"服务端 9.2.5"——两条版本线各自演进。

### 2.3 一次性联网下载（A）

npm 上没有这个包（`https://registry.npmjs.org/@ivanmurzak%2Fgamedev-mcp-server` → **HTTP 404**），发行渠道是 GitHub Release。

| 项 | 值 |
|-|-|
| Release | `https://github.com/IvanMurzak/GameDev-MCP-Server/releases/tag/v9.2.5`（published `2026-08-03T20:20:11Z`，非 prerelease） |
| 下载 URL | `https://github.com/IvanMurzak/GameDev-MCP-Server/releases/download/v9.2.5/gamedev-mcp-server-win-x64.zip` |
| 校验清单 URL | `https://github.com/IvanMurzak/GameDev-MCP-Server/releases/download/v9.2.5/SHA256SUMS` |
| 版本 | **9.2.5**（exe `FileVersion 9.2.5.0`，`ProductVersion 9.2.5+88813451444849231ad7bec7326112d8247482da`） |
| zip 大小 | **45,451,073 B（43.35 MiB）**，下载耗时 28.8 s |
| zip SHA256 | `fe9203a7f3248e43e724a45c916f671fdae7a1d5b52a352f846d84ab3f4b468c` |
| 官方清单值 | `fe9203a7f3248e43e724a45c916f671fdae7a1d5b52a352f846d84ab3f4b468c  gamedev-mcp-server-win-x64.zip` |
| 校验结果 | **MATCH** ✅ |

解压后（`%TEMP%\dsh-mcp-probe\win-x64\`，7 个文件、共 98.5 MB）：

| 文件 | 大小 |
|-|-|
| `gamedev-mcp-server.exe` | 102,942,832 B（98.17 MiB，单文件 .NET 自包含） |
| `aspnetcorev2_inprocess.dll` | 384,824 B |
| `NLog.config` | 3,960 B |
| `server.json` | 3,526 B |
| `web.config` | 485 B |
| `appsettings.json` | 196 B |
| `gamedev-mcp-server.staticwebassets.endpoints.json` | 53 B |

### 2.4 启动命令

参数格式是 **`key=value`**（不是 `--flag`）：

```bat
:: MCP 客户端走 stdio（插件文档里的 client-config 形态）
gamedev-mcp-server.exe port=28607 plugin-timeout=10000 client-transport=stdio

:: 插件实际启动本地服务的形态（streamableHttp）
gamedev-mcp-server.exe port=28596 plugin-timeout=10000 client-transport=streamableHttp auth=none
```

⚠️ **实测坑**：`gamedev-mcp-server.exe --help` **不打印帮助**，而是把 `--help` 当未知参数忽略、按默认值（port=8080 / streamableHttp）**直接起服务**。可用参数只能从解压目录里的 `server.json`（环境变量说明）和实际启动日志反推。

---

## 3. 独立启动验证（无编辑器）

### 3.1 stdio 模式（A）

- 进程正常 spawn（PID 27188），27.5 s 内**未崩溃、未退出**。
- 启动日志（stderr，原文）：

```
[14:12:55.3909] info: com.IvanMurzak.GameDev.MCP.Server.Program[0]
      Start listening on port: 28607 (bind: loopback)
[14:12:55.4494] info: gamedev-mcp-server[0]
      MCP auth mode: none (transport: stdio, bind: loopback).
[14:12:55.4973] info: ModelContextProtocol.Server.StdioServerTransport[0]
      Server (stream) (gamedev-mcp-server) transport reading messages.
```

> 注意：即使是 stdio 模式，服务端**仍会**在 `port=` 指定端口监听着，等 Unity 插件连进来。即"双通道"：MCP 客户端 ↔ stdio，Unity 插件 ↔ HTTP 端口。

### 3.2 streamableHttp 模式（A）

`port=28596 client-transport=streamableHttp auth=none` 启动后：

| 请求 | 结果 |
|-|-|
| `POST http://127.0.0.1:28596/mcp` | **200**，`Mcp-Session-Id: pD1jhc5C-...`，`Content-Type: text/event-stream`，SSE 返回 initialize 结果 |
| `POST http://127.0.0.1:28596/` | 200（根路径同样命中，catch-all） |
| `POST http://127.0.0.1:28596/mcp/` | 200 |
| `POST http://127.0.0.1:28596/sse` | 404（无旧版 SSE 端点） |

---

## 4. MCP 握手结果（A）

用自写的极简 Node 客户端（JSON-RPC over stdio，约 120 行，见附录 A）完成：

### 4.1 `initialize`

请求：

```json
{"jsonrpc":"2.0","id":1,"method":"initialize","params":{
  "protocolVersion":"2025-06-18","capabilities":{},
  "clientInfo":{"name":"dsh-probe","version":"0.1.0"}}}
```

响应（原文，未删改）：

```json
{"result":{
  "protocolVersion":"2025-06-18",
  "capabilities":{
    "logging":{},
    "prompts":{"listChanged":true},
    "resources":{"listChanged":true},
    "tools":{"listChanged":true}},
  "serverInfo":{"name":"gamedev-mcp-server","version":"9.2.5.0"}},
 "id":1,"jsonrpc":"2.0"}
```

| 项 | 值 |
|-|-|
| 协议版本 | **`2025-06-18`**（客户端请求 2025-06-18，服务端原样返回，未降级） |
| server name | **`gamedev-mcp-server`** |
| server version | **`9.2.5.0`** |
| capabilities | logging / prompts / resources / tools（四类都声明；除 logging 外，tools/resources/prompts 的实际内容都由编辑器插件远程提供） |

### 4.2 `tools/list`（关键负结果）

```json
{"result":{"tools":[]},"id":2,"jsonrpc":"2.0"}
```

**空数组**。服务端 stderr 给出原因（原文）：

```
warn: com.IvanMurzak.McpPlugin.Server.RemoteToolRunner[0]
      Invoke 'RunListTool': No connected clients. Retrying [1/10]...
...（每秒一次，共 10 次）
fail: com.IvanMurzak.McpPlugin.Server.RemoteToolRunner[0]
      Error: Invoke 'RunListTool': Failed to invoke '...RequestListTools' after 10 retries.
```

即：**工具表不存在于服务端，而是插件在编辑器里注册后经 SignalR 反向上报**。没有编辑器连接 → 列表为空，且每次 `tools/list` 要等约 **10 秒**（10 次重试）才返回空。

`resources/list`、`prompts/list` 同样是 `[]`，同样是 10 次重试后返回。

### 4.3 `tools/call`（无编辑器时的失败原文）

即使 `tools/list` 为空，直接调用工具名也会被路由到插件并重试 10 次，然后返回结构化错误：

```json
{"result":{"content":[{"type":"text","text":
  "Invoke 'RunCallTool': Failed to invoke 'com.IvanMurzak.McpPlugin.Common.Model.RequestCallTool' after 10 retries."}],
  "isError":true}}
```

五个目标工具（`screenshot-game-view` / `assets-refresh` / `editor-application-set-state` / `console-get-logs` / `scene-get-data`）以及 `ping` 的返回**完全一致**。这说明失败点不是"工具不存在"，而是"编辑器没连上"——**这对排障是个好消息**：将来报这个错，就是连接问题，不是能力缺失。

---

## 5. 工具清单

### 5.1 服务端实际返回

| `tools/list` | 数量 |
|-|-|
| 实际返回 | **0** |
| 原因 | 无 Unity 编辑器连接（见 4.2） |

> 结论：**在无编辑器环境下，无法通过 MCP 协议枚举工具**。下面的清单来自插件源码里的 `[AiTool(...)]` 声明与本工程 `UserSettings` 配置（静态证据，B 级），不是服务端返回值。这一点必须在验收时用"编辑器连上后的 `tools/list`"复核。

### 5.2 声明总量

| 来源包 | 工具数 | 说明 |
|-|-|-|
| `com.ivanmurzak.unity.mcp@0.90.0`（主包） | **76** | 含 `ping`、`unity-tool-list`、`tool-set-enabled-state` |
| `com.ivanmurzak.unity.mcp.animation@1.2.23` | 6 | Animation / Animator |
| `com.ivanmurzak.unity.mcp.particlesystem@1.2.23` | 2 | ParticleSystem get/modify |
| `com.ivanmurzak.unity.mcp.probuilder@1.2.2` | 13 | ProBuilder 建模（该包未用 `[AiTool]` 声明，ID 取自配置与包内字符串） |
| **合计** | **97** | 其中 94 个出现在本工程配置里（`ping` 与 2 个 skill 生成工具不在配置中） |

本工程 `AI-Game-Developer-Config.json`（2026-09-29 生成）里 **94 条、51 条 enabled**。

### 5.3 与五项能力直接相关的工具（B）

| 工具 ID | 标题 | 用途 | 插件默认 | 本工程配置 |
|-|-|-|-|-|
| `screenshot-game-view` | Screenshot / Game View | 读 `UnityEditor.GameView` 的私有 `m_RenderTexture`，回 PNG | **disabled** | **disabled** |
| `screenshot-scene-view` | Screenshot / Scene View | 截 Scene 视图 | disabled | disabled |
| `screenshot-camera` | Screenshot / Camera | 用指定 Camera 渲染出图 | disabled | disabled |
| `screenshot-isolated` | Screenshot / Isolated GameObject | 只拍单个 GameObject（白底/透明） | enabled | enabled |
| `assets-refresh` | Assets / Refresh | AssetDatabase 刷新 + 可选脚本编译 | enabled | enabled |
| `editor-application-set-state` | Editor / Application / Set State | 进/退/暂停 Play 模式（`play` / `pause`） | **disabled** | **disabled** |
| `editor-application-get-state` | Editor / Application / Get State | 查当前是否在 Play / 编译中 | disabled | disabled |
| `console-get-logs` | Console / Get Logs | 读编辑器 Console（可按类型/数量过滤） | enabled | enabled |
| `console-clear-logs` | Console / Clear Logs | 清 Console 与缓存 | disabled | disabled |
| `scene-get-data` | Scene / Get Data | 取当前场景层级与对象数据 | enabled | enabled |
| `scene-list-opened` | Scene / List Opened | 列出已打开场景 | enabled | enabled |
| `gameobject-find` | GameObject / Find | 按 name/tag/layer/component/path 找对象 | enabled | enabled |
| `gameobject-component-get` | GameObject / Component / Get | 读组件序列化字段 | enabled | enabled |
| `script-execute` | Script / Execute | Roslyn 执行任意 C#（兜底一切，但风险最高） | enabled | enabled |

### 5.4 完整 97 个工具 ID（按命名空间分组）

| 组 | 工具 ID |
|-|-|
| 截图（4） | `screenshot-game-view` `screenshot-scene-view` `screenshot-camera` `screenshot-isolated` |
| 编辑器（7） | `editor-application-get-state` `editor-application-set-state` `editor-selection-get` `editor-selection-set` `ping` `unity-tool-list` `tool-set-enabled-state` |
| 资源（17） | `assets-copy` `assets-create-folder` `assets-delete` `assets-find` `assets-find-built-in` `assets-get-data` `assets-material-create` `assets-modify` `assets-move` `assets-refresh` `assets-prefab-close` `assets-prefab-create` `assets-prefab-instantiate` `assets-prefab-open` `assets-prefab-save` `assets-shader-get-data` `assets-shader-list-all` |
| Console（2） | `console-get-logs` `console-clear-logs` |
| GameObject（11） | `gameobject-create` `gameobject-destroy` `gameobject-duplicate` `gameobject-find` `gameobject-modify` `gameobject-set-parent` `gameobject-component-add` `gameobject-component-destroy` `gameobject-component-get` `gameobject-component-list-all` `gameobject-component-modify` |
| 场景（7） | `scene-create` `scene-get-data` `scene-list-opened` `scene-open` `scene-save` `scene-set-active` `scene-unload` |
| 对象/反射（5） | `object-get-data` `object-modify` `reflection-method-call` `reflection-method-find` `type-get-json-schema` |
| 脚本（4） | `script-execute` `script-read` `script-update-or-create` `script-delete` |
| 包管理（4） | `package-add` `package-list` `package-remove` `package-search` |
| 测试（1） | `tests-run` |
| Profiler（12） | `profiler-start` `profiler-stop` `profiler-get-status` `profiler-list-modules` `profiler-enable-module` `profiler-capture-frame` `profiler-get-memory-stats` `profiler-get-rendering-stats` `profiler-get-script-stats` `profiler-load-data` `profiler-save-data` `profiler-clear-data` |
| 技能（2） | `unity-skill-create` `unity-skill-generate` |
| Animation 扩展（6） | `animation-create` `animation-get-data` `animation-modify` `animator-create` `animator-get-data` `animator-modify` |
| ParticleSystem 扩展（2） | `particle-system-get` `particle-system-modify` |
| ProBuilder 扩展（13） | `probuilder-bevel` `probuilder-bridge` `probuilder-connect-edges` `probuilder-create-poly-shape` `probuilder-create-shape` `probuilder-delete-faces` `probuilder-extrude` `probuilder-flip-normals` `probuilder-get-mesh-info` `probuilder-merge-objects` `probuilder-set-face-material` `probuilder-set-pivot` `probuilder-subdivide-edges` |

> 注：上表各组互不重叠，合计 **97 个唯一 ID**。

---

## 6. 五项能力覆盖矩阵

图例：✓ 开箱可用　◐ 有工具但**默认关闭**，需先改开关　✗ 无

| 目标能力 | 对应工具 | 是否存在 | 默认状态 | 覆盖判定 | 备注 |
|-|-|-|-|-|-|
| 截图 Game 视图 | `screenshot-game-view` | 是 | disabled | **◐** | 另有 `screenshot-isolated`（默认开）只能拍单个对象，不能替代全屏 Game 视图；三张截图工具都需手动 enable |
| Refresh / 重编译 | `assets-refresh` | 是 | enabled | **✓** | 开箱可用，且可触发脚本编译 |
| 进 / 退 / 暂停 Play | `editor-application-set-state` | 是 | disabled | **◐** | 默认关；另有 `editor-application-get-state` 也默认关（想"先查再进"要开两个） |
| 读 Console | `console-get-logs` | 是 | enabled | **✓** | 默认开；`console-clear-logs` 默认关，只读场景够用 |
| 查场景对象 | `scene-get-data` / `gameobject-find` / `gameobject-component-get` | 是 | enabled | **✓** | 三个都默认开，能力完整 |

**小结：5/5 有工具，其中 3 项开箱可用、2 项需要改默认开关（截图、Play）。** 与调研报告第 3 节判定一致；本次新增的硬证据是：**这 5 个工具在无编辑器时调用会统一报 `Failed to invoke ... after 10 retries`**，即失败原因是连接而非缺失。

> 另一条兜底路径：`script-execute`（Roslyn，默认 enabled）理论上可以执行任意 C# 来截屏/进 Play/读日志，但它把"能力缺失"变成"自己写代码"，不作为验收依据。

---

## 7. Unity 侧 ↔ 服务端版本对齐

| 项 | 值 | 来源 |
|-|-|-|
| Unity 包 | `com.ivanmurzak.unity.mcp@0.90.0`（`package.json` `"version": "0.90.0"`，`"unity": "2022.3"`，repo revision `91e2472a…`） | B |
| 插件 pin 的服务端版本 | **`9.2.5`**（`McpServerManager.cs:148` 常量，注释明确"下载 URL 绝不能由插件版本推导"） | B |
| 本期下载的服务端 | **`9.2.5`**（Release `v9.2.5`，exe `9.2.5.0`） | A |
| 对齐结论 | **完全一致**，不存在"插件要 9.2.5、拿到 8.x/9.3"的错配风险 | A |

**但有两个精确性细节，手工放置二进制时务必遵守：**

1. 插件判断"可用"的条件是 `File.Exists(exe) && File.ReadAllText(version) == "9.2.5"`——**字符串全等，不 trim**。手工拷贝时 `Library\mcp-server\win-x64\version` 必须是 **ASCII `9.2.5`，结尾不能有换行/空格**，否则插件会判定版本不匹配并重新下载。
2. 插件把 exe 放在 `../Library/mcp-server/win-x64/gamedev-mcp-server.exe`，工作目录即该文件夹；`NLog.config` 会写到同目录 `logs/server-log.txt`。**只拷 exe 不够**，同目录 7 个文件要一起拷。

> 版本风险提示：插件最新版已到 1.11.1，其对服务端的 pin 大概率不是 9.2.5。**升级插件必须同时升级服务端**，否则会被版本检查拦住。本探针只验证 0.90.0 ↔ 9.2.5 这一对。

---

## 8. 端到端手工验证步骤（需编辑器，用户执行）

> 前置：目标工程与探针工程**不要同时开在同一个编辑器实例里**；当前目标工程编辑器正在运行（PID 26048），请另开一个实例或先关掉它。以下全部在**探针工程** `1027-pingpang-newmain` 上做，目标工程不要动。

### 8.1 把服务端放到位（二选一）

**方案 A：让插件自己下（最省事，需联网）**

打开探针工程后，菜单 → `Tools / AI Game Developer / Server / Download Binaries`。成功时编辑器 Console 出现：

```
Downloading GameDev-MCP-Server binary from: https://github.com/IvanMurzak/GameDev-MCP-Server/releases/download/v9.2.5/gamedev-mcp-server-win-x64.zip
Verified 'gamedev-mcp-server-win-x64.zip' against SHA256SUMS (SHA256 OK).
Downloaded and unpacked GameDev-MCP-Server binary to: ...\Library\mcp-server\win-x64\gamedev-mcp-server.exe
```

失败会明确拒绝启动：`Refusing to launch MCP server: could not download the SHA256SUMS integrity manifest ... after 3 attempt(s)`。

**方案 B：手工放置（离线，本次已备好文件）**

1. 把 `%TEMP%\dsh-mcp-probe\win-x64\` 整个目录拷到 `<探针工程>\Library\mcp-server\win-x64\`（7 个文件，98.5 MB）。
2. 在该目录新建文本文件 `version`，内容**精确为** `9.2.5`（UTF-8/ASCII 均可，**不要带换行**）。
3. 最终结构：
   ```
   Library\mcp-server\win-x64\gamedev-mcp-server.exe
   Library\mcp-server\win-x64\version              ← 内容 9.2.5
   Library\mcp-server\win-x64\{NLog.config, server.json, appsettings.json, web.config, aspnetcorev2_inprocess.dll, *.staticwebassets.endpoints.json}
   ```
   > 临时目录里的文件是本次探针下载并校验过的同一份（SHA256 见 2.3）。

### 8.2 打开窗口并连接

1. 菜单 `Window / AI Game Developer — MCP`（快捷键 `Ctrl+Alt+A`）。
2. 窗口里 Host 应显示 `http://127.0.0.1:28596`（取自 `UserSettings/AI-Game-Developer-Config.json`；**注意：调研报告 1.3 节记的是 28607，本机当前配置实测是 28596**，以文件为准）。
3. 连接状态行应变成 **`Unity: Connected`**，按钮变成 `Disconnect`。
4. 服务端应自动拉起（配置 `keepServerRunning: true`）。

**成功判据（建议全部满足；其中"服务端日志 + MCP 客户端工具数"两条最硬）：**

| 检查 | 命令 / 位置 | 期望 |
|-|-|-|
| 进程 | `Get-Process gamedev-mcp-server` | 存在，Path 指向 `...\Library\mcp-server\win-x64\` |
| 端口 | `netstat -ano \| findstr :28596` | `LISTENING`，PID = 上一步进程 |
| 服务端日志 | `<探针工程>\Library\mcp-server\win-x64\logs\server-log.txt` | 含 `Start listening on port: 28596`、`MCP auth mode: none`（**最可靠的一条**） |
| 编辑器日志 | `%LOCALAPPDATA%\Tuanjie\Editor\Editor.log` | 含 `Starting MCP server: ...gamedev-mcp-server.exe port=28596 ...`；注意本工程配置 `logLevel: "Warning"`，Info 级日志可能被过滤，看不到不代表失败 |
| 插件窗口 | 状态行 | `Unity: Connected` |

### 8.3 用 MCP 客户端验收（决定性证据）

⚠️ 这里**不要自己再 spawn 一个 `gamedev-mcp-server.exe`**：插件已经在 28596 上拉起了服务端，再起一个会抢端口。正确的做法是**以 streamableHttp 客户端身份连到已运行的那个实例**。

把下面脚本存成 `mcp_check.mjs`，跑 `node mcp_check.mjs http://127.0.0.1:28596`（Node 24 已装，`fetch` 原生可用）。**这是唯一能证明"插件→服务端→工具表"整条链路通了的方法**：

```js
// mcp_check.mjs —— node mcp_check.mjs http://127.0.0.1:28596
const base = process.argv[2] || 'http://127.0.0.1:28596';
const headers = { 'Content-Type': 'application/json', Accept: 'application/json, text/event-stream' };
async function post(body, sessionId) {
  const h = { ...headers };
  if (sessionId) h['Mcp-Session-Id'] = sessionId;
  const r = await fetch(base.replace(/\/$/, '') + '/mcp', {
    method: 'POST', headers: h, body: JSON.stringify(body), signal: AbortSignal.timeout(40000),
  });
  const text = await r.text();
  const msgs = text.split('\n').filter(l => l.startsWith('data: ')).map(l => JSON.parse(l.slice(6)));
  return { status: r.status, sessionId: r.headers.get('mcp-session-id'), msgs };
}
const init = await post({ jsonrpc:'2.0', id:1, method:'initialize', params:{
  protocolVersion:'2025-06-18', capabilities:{}, clientInfo:{name:'check', version:'1'} }});
console.log('initialize', init.status, JSON.stringify(init.msgs[0]?.result?.serverInfo));
const sid = init.sessionId;
console.log('initialized', (await post({ jsonrpc:'2.0', method:'notifications/initialized' }, sid)).status);
const tl = await post({ jsonrpc:'2.0', id:2, method:'tools/list', params:{} }, sid);
const tools = tl.msgs[0]?.result?.tools ?? [];
console.log('tool count:', tools.length);
console.log('names:', tools.map(t => t.name).join(','));
```

期望：`tool count` ≈ **51**（= 配置里 enabled 的数量；`ping` 等 3 个不在配置里的系统工具可能额外出现，实际以现场为准），且能看到 `assets-refresh` / `console-get-logs` / `scene-get-data` / `gameobject-find`。

> 如果这里仍是 `tool count: 0`，但 8.2 的窗口显示 `Unity: Connected`，先确认 URL 端口与编辑器配置一致（28596），再看服务端日志里是否还有 `No connected clients`——有的话就是插件与这个服务端实例没连上（多半是端口/实例不对）。

### 8.4 逐项调用五项能力

在 8.3 的同一个 HTTP 会话（同一个 `Mcp-Session-Id`）上发 `tools/call`。

先开两个默认关的工具：**主窗口 `Tools` 区块右侧的 `Open` 按钮 → 弹出 `MCP Tools` 列表窗 → 把 `Screenshot / Game View` 和 `Editor / Application / Set State` 两项打开**（该窗口里每项都有开关，`McpToolsWindow.OnItemToggleChanged` → `toolManager.SetToolEnabled`）。

不要指望用 `tool-set-enabled-state` 自己开自己——它在配置里也是 `enabled: false`，默认根本不在工具表里。

然后逐项调用：

| 能力 | 调用 | 成功长什么样 |
|-|-|-|
| Refresh | `assets-refresh` `{}` | `isError=false`，编辑器开始导入/编译（Console 出现资源刷新日志） |
| 读 Console | `console-get-logs` `{"maxEntries":20}` | 返回日志条目数组（不是空、不是 isError） |
| 查对象 | `scene-get-data` `{}` 或 `gameobject-find` `{"name":"..."}` | 返回层级/对象 JSON |
| Play | `editor-application-set-state` `{"play":true}` | 编辑器工具栏进入 Play，返回 isError=false |
| 截图 | `screenshot-game-view` `{}` | 返回 `content` 里含 `type:"image"` 的 base64 PNG；同时注意 Game 视图窗口必须开着且可见 |

### 8.5 失败对照表（原文关键字 → 含义 → 看哪）

| 现象 / 日志原文 | 含义 | 去哪看 |
|-|-|-|
| 插件窗口显示 `Unity: Disconnected` / `Unity: Connecting...`（长时间不变） | 插件没连上服务端：端口不一致、服务端没起或被防火墙拦 | 插件窗口 + `netstat -ano \| findstr :28596` |
| `Failed to invoke '...RequestCallTool' after 10 retries` | 服务端活着，但**没有编辑器插件连上来** | 插件窗口连接状态；`netstat` 端口是否一致 |
| `tools/list` 返回 `[]` 且耗时 ~10 s | 同上（服务端在等插件注册工具） | 同上 |
| `No connected clients. Retrying [n/10]` | 服务端日志里的同一件事 | `Library\mcp-server\win-x64\logs\server-log.txt` |
| `Failed to start MCP server` + `binary not found at ...` | 二进制没放对位置 | 8.1 的目录结构 |
| `Refusing to launch MCP server: could not download the SHA256SUMS ...` | 下载/校验被网络挡住 | 编辑器 Console + `Tools/.../Server/Open Logs` |
| `Refusing to launch MCP server: ... checksum ...` | zip 被篡改/截断 | 删 `Library\mcp-server` 重下 |
| `GameView type not found in UnityEditor assembly` | **团结的 GameView 类型/程序集与 Unity 不一致**（本路线最大未知） | 截图工具返回文本 |
| `Game View render texture is not available. Ensure the Game View window is open and visible.` | Game 视图没开/不可见 | 打开 Game 视图再试 |
| `IOException: Sharing violation` | 两个编辑器实例同时下载同一个 zip | 只开一个实例 |
| 端口 `EADDRINUSE` / 服务端起不来 | 28596 被占 | `netstat -ano \| findstr :28596` |

### 8.6 建议记录表（跑完填这里）

| 能力 | 工具是否出现在 `tools/list` | 调用是否成功 | 备注 / 错误原文 |
|-|-|-|-|
| 截图 Game 视图 | ☐ | ☐ | |
| Refresh | ☐ | ☐ | |
| Play / Pause | ☐ | ☐ | |
| 读 Console | ☐ | ☐ | |
| 查场景对象 | ☐ | ☐ | |

---

## 9. 风险与未验证项（诚实清单）

| # | 项 | 状态 | 影响 |
|-|-|-|-|
| 1 | `screenshot-game-view` 依赖反射 `UnityEditor.GameView.m_RenderTexture`（`Screenshot.GameView.cs`） | **未验证**（B/C） | 团结若改了 `GameView` 内部字段，截图会直接失败（报 `GameView type not found` 或 render texture 不可用）。这是本路线最大的单点风险 |
| 2 | 工具真实执行（截屏内容、Play 切换、Console 读取） | **未验证** | 无 GUI 无法验；只能由用户按第 8 节跑 |
| 3 | `tools/list` 真实内容与数量 | **未验证**（静态 97 / 配置 51 enabled） | 需编辑器连上后复核 |
| 4 | 插件 0.90.0 的 NuGet DLL（85 文件 / 17.3 MB）默认进 Player 构建 | 已知（B） | 接入前需按调研报告 5.3 节改 Editor-only |
| 5 | 服务端 9.2.5 发布于 2026-08-03，插件编译于 2026-09-29 | 时间线自洽（A） | 无版本倒挂 |
| 6 | 端口不一致：报告记 28607，探针工程实际配置 28596 | 已核实（A） | 以 `UserSettings/AI-Game-Developer-Config.json` 为准 |
| 7 | 目标工程当前有编辑器实例在跑（PID 26048，启动 13:24） | 事实（A） | 手工验证时别在同一实例切工程，避免端口/资产库冲突 |
| 8 | `--help` 不生效、未知参数被静默忽略 | 已实测（A） | 运维脚本别指望 `--help`；参数写错会按默认 8080 起服务 |

---

## 10. 一句话结论

**值得继续**：服务端这个"唯一的外部未知"已经闭环——官方 9.2.5 二进制可下载、SHA256 可校验、stdio/HTTP 均可独立启动、MCP `initialize` 握手成功，且与探针工程里编译通过的插件 0.90.0 **版本精确对齐**（5 项能力也都有对应工具，3 项默认开、2 项需改开关）。

**最关键阻塞点不在服务端，而在"编辑器在场"这一段**：工具表 100% 由 Unity 插件经 SignalR 注入，无编辑器时 `tools/list` 恒为 `[]`、任何调用都会 10 次重试后失败；因此截图/Play/Console/场景这四项的真实可用性，以及团结引擎 `GameView.m_RenderTexture` 反射是否成立，**必须在编辑器里跑一次第 8 节才能定论**。

---

## 附录 A：本次探针的复现命令

```powershell
# 1) 下载 + 校验（%TEMP% 下）
$dir = Join-Path $env:TEMP 'dsh-mcp-probe'; New-Item -ItemType Directory -Force $dir | Out-Null
Invoke-WebRequest 'https://github.com/IvanMurzak/GameDev-MCP-Server/releases/download/v9.2.5/SHA256SUMS' -OutFile "$dir\SHA256SUMS"
Invoke-WebRequest 'https://github.com/IvanMurzak/GameDev-MCP-Server/releases/download/v9.2.5/gamedev-mcp-server-win-x64.zip' -OutFile "$dir\server.zip"
(Get-FileHash "$dir\server.zip" -Algorithm SHA256).Hash   # 应 = fe9203a7f3248e43e724a45c916f671fdae7a1d5b52a352f846d84ab3f4b468c
Expand-Archive "$dir\server.zip" "$dir\win-x64" -Force

# 2) 只看启动（手动 Ctrl+C 结束）
& "$dir\win-x64\gamedev-mcp-server.exe" port=28607 plugin-timeout=10000 client-transport=stdio

# 3) MCP 握手：用第 8.3 节的 mcp_check.mjs，或本次的 mcp_probe.mjs
```

客户端实现要点（避免踩协议坑）：
- stdio 传输是 **NDJSON**（一行一个 JSON-RPC 对象），不是 LSP 的 `Content-Length` 头；本次脚本两种都兼容。
- 服务端日志走 **stderr**，stdout 只放协议消息，因此可以直接按行解析 stdout。
- 每次 `tools/list` / `resources/list` / `prompts/list` 在无插件时都要等 10 次重试（≈10 s），别把超时设成 3 s 就判定"服务端挂了"。
