# 交接说明（HANDOFF）

> 写给**接手本项目的新会话**。读这一份即可继续，不依赖任何对话记忆。
> 最后更新：2026-11-13 14:10（由上一个会话在迁移前写入）

---

## 0. 怎么用这份文档

1. 先读本文档的 §1~§4，建立"项目是什么、做到哪、为什么这么做"。
2. 再读 §5 的**验收协议**——这是本项目最容易被破坏的约定，每个模块收尾都必须走。
3. §6 是未完成清单（含**必须交付**的飞书文档「未完成」章节）。
4. §7 是环境事实，**踩过的坑不要再踩**。
5. 需要细节时按下表找对应实现说明：

| 文档 | 内容 |
|---|---|
| `docs/GDD.md` | 策划规则真值（= 飞书文档的 markdown 副本） |
| `docs/TECH_DESIGN.md` | 工程骨架、目录归属、接口契约 |
| `docs/POSE_INTEGRATION.md` | 体感：SDK 坐标系结论、pose.js→C# 对照 |
| `docs/AI_NOTES.md` | AI：ai.js→实现对照、难度/压迫派生 |
| `docs/WORLD_NOTES.md` | 世界规则：game.js→实现对照、帧序、C2 修正 |
| `docs/LOGGING_NOTES.md` | 体感日志：35 列、JSON/CSV 格式 |
| `docs/PRESENTATION_NOTES.md` | 表现层：四层头部结构、特效路线、性能、Boot 接线 |
| `docs/UI_NOTES.md` | UI：元素对照、字体方案、0 GC 做法（若已生成） |
| `docs/MCP_FEASIBILITY.md` | MCP 调研：7 候选对比、Tuanjie 兼容判定 |
| `.lark/doc-revisions.md` | **飞书文档修订台账**（哪些条目要改、哪些被驳回） |

---

## 1. 项目是什么

把 `pose-snake`（纯前端 Canvas 2D 体感贪吃蛇，2026-11-12 打包版）**全量复刻**为 **Tuanjie（团结引擎）2022.3.61t9** 原生工程。

- 目标：功能与表现**全量完整复刻**，能复用的一律复用，不能复用的重写，**无法还原的必须记录到飞书文档末尾的「未完成」章节**。
- 交付文档：<https://vcnh9b93ttlx.feishu.cn/wiki/YPbZwAHZMivtsWkyK92cKnyzncf>（格式严格参考 `N5Xcw5c8TiEukekJQhkcKcKOnXk`）
- 体感**完全使用官方 SDK**：`D:\CODEX-PROJ\yoodou\sdk`（`com.youdoogame.framework` 1.0.7），不自己接 MediaPipe。

## 2. 当前进度

| 模块 | 状态 | 规模 | 自证 |
|---|---|---|---|
| M1 蛇实体与碰撞 | ✅ | `Core/Snake.cs`、`CollisionRules.cs` 等 | 离线编译 0 error |
| M2 世界与单局规则 | ✅ | `GameWorld.cs` 1295 行 + 6 文件 | 285 条断言 |
| M3 AI 决策 | ✅ | `Ai/` 10 文件，`Brain.cs` 822 行 | 209 条断言 |
| M4 体感输入（SDK） | ✅（待真机） | `Input/` 9 文件 | 90 条断言 |
| M5 表现层 | ✅ | `Presentation/` 17 文件 | 378 条断言 |
| M6 UI 与结算 | ✅ | `UI/` 22 文件 | 353 条断言 |
| M7 Boot 集成 | ✅（引擎内已跑通标题页） | `Boot/` 4 文件 1342 行 | 82 源离线 0/0 + Play 实拍 |

工程规模：`Assets/Scripts` 下 **82 个 .cs**（M7 后，此前 78）；`Assets/Resources/Baked` 下 **139 张 PNG**（烘焙素材，已自动导入）。

**真实引擎编译状态**：✅ **已验证通过（14:16:51，含 MCP 包）**。
- `Library/ScriptAssemblies/Assembly-CSharp.dll` = **290.5 KB @ 14:16:51**（此前 14:07 那次是失败态，已修复并重编）。
- MCP 包同时编译成功：`MCPForUnity.Editor.dll` 2.1 MB、`MCPForUnity.Runtime.dll` 35.5 KB（14:16:47~49）。
- 依赖从**本机缓存离线解析**：`Library/PackageCache` 里有 `com.unity.nuget.newtonsoft-json@3.2.1`、`com.unity.test-framework@1.1.33`。
- `Editor.log` 里 23 条 `error CS` **全部属于 14:07 的历史失败段**（行号 1277~3643），14:16 重编后无新增错误；日志尾部是 MCP Setup 窗口的正常交互。
- 历史失败的两个符号问题已修复留档：`Heads.SharedBaseStyle` 现存于 `Heads.cs:140`；`UiRoot` 已不再引用 `SettingsPanel.gameObjectActive`。
- **后续任何代码改动仍需重走 §5 两道关**，本次结论只对 14:16:51 这个状态有效。

## 3. 工程结构

```
pose-snack-unity/
├─ ProjectSettings/ProjectVersion.txt   # 2022.3.61t9 / revision 2e9db1b79d2d / m_TuanjieEditorVersion 1.6.8
├─ Packages/manifest.json               # ugui + 内置 modules + com.youdoogame.framework: file:../../sdk
├─ Assets/
│  ├─ Scripts/{Config,Core,Ai,Input,Presentation,UI,Boot}
│  └─ Resources/Baked/                  # 烘焙素材（头底/眼/嘴/颈/食物/道具/粒子/背景）
├─ docs/                                # 见 §0 表
├─ .lark/
│  ├─ verify.md                         # 飞书文档的 markdown 快照（GDD 来源）
│  ├─ doc-revisions.md                  # 文档修订台账 ← 收尾必读
│  └─ compile.log                       # batchmode 时代的日志（可忽略）
├─ art-bake/                            # 烘焙产物与拼图（contact-sheet*.png）
└─ pose-snake/                          # Web 原型（行为真值，只读）
```

## 4. 关键技术决策与理由（改之前先看这条为什么这么定）

| # | 决策 | 理由 |
|---|---|---|
| 1 | 体感走 **Youdoo SDK 的 18 关节**，不用 MediaPipe | SDK 原生提供肩/肘/腕/髋，正好覆盖 pose.js 所需；免掉 Barracuda/Sentis 与 WebView |
| 2 | `"com.youdoogame.framework": "file:../../sdk"` | **UPM 的 `file:` 以 `Packages` 目录为基准**（本机 5 个工程反证）。写成 `../sdk` 会指向不存在的目录 |
| 3 | 全运行时构建：不写 `.unity`、不写 `.meta`、无预制体、无贴图依赖 | 避开 YAML/GUID 地狱；素材用 `Resources.Load` |
| 4 | **视觉半径 = 判定半径**（同一函数） | 否则"看着贴着却穿过去"，五处判定必须共用 `SnakeRadius` |
| 5 | 三条独立随机流（食物/道具/单局）+ 独立美术流 | 统计基线可复现；**特效绝不能消费玩法流** |
| 6 | 粒子混合方案 | 碎片/火花 → `ParticleSystem`（GPU 批处理 + Trails）；冲击波/尖角星/飘字 → 自绘 Mesh（要精确外观） |
| 7 | 背景点阵**屏幕锚定** | 原型实测 `cam.x·scale` 被两次平移抵消，点阵钉在屏幕上；`render.js` 的注释与代码行为**相反**，以代码为准 |
| 8 | 头部**四层结构**：Base / Eyes / Mouth / Neck | 层间独立替换 + 逐层回退；`Overhead`（问号/待命环）是状态叠加，不算四层 |
| 9 | 头底**彩色烘焙**（9 款 × 8 色，去重后 48 张） | 运行时 tint 只能变暗，会压平原版高光；改烘进制服色。key 为 `head/<style>/base#c<idx>`，`idx` 取自 `RosterEntry.Color` 反查（**不是渲染序号**）。4 款圆头（googly/bucktooth/moustache/shocked）共用 `head_base_googly_c<idx>`。三级回退：彩色底（不乘色）→ 白底（乘色）→ 程序化。颈片仍用白图 + tint |
| 10 | `turnMul` 分工 | 世界层建 AI 蛇时 `turnMul = 个体 skill`；难度因子由 Brain 放进 `ControlInput.TurnEase`（=1.092×turnFactor）。**两边乘积才等于原型，重复乘会变 skill×turnFactor²** |
| 11 | 所有倒计时走 `realDt` | 单局/复活/道具/静止保护；物理走 `dt`。低帧率与顿帧不能拉长承诺时长 |
| 12 | 结算 `RoundResult.Player` = **名次最好的真人** | 原型 `filter(isPlayer)[0]`；不是"玩家 1"（那是 `Player1`） |

## 5. 验收协议（每个模块收尾必走，别跳）

### 第一道：离线真实程序集编译
用**真实 Tuanjie 程序集** + 系统 csc 编译 `Assets/Scripts` 全部 .cs，要求 **0 error / 0 warning**：
- 引用：`D:\tuanjie_editor\2022.3.61t9\Editor\Data` 下 netstandard 2.1 ref、`UnityEngine.{CoreModule,UIModule,TextRenderingModule,ParticleSystemModule,IMGUIModule,InputLegacyModule}`、工程 `Library/ScriptAssemblies` 下的 `UnityEngine.UI.dll` 与 `YoudooGame.*.dll`
- 参数 `-langversion:5 -warn:4`
- 这套办法抓到过真问题：`EmitParams` 没有 `startFrame` 字段（桩编译发现不了）

### 第二道：真实引擎编译（需要用户配合）
本会话 shell **起不了 GUI 进程**（`Start-Process notepad` 3 秒内被回收），batchmode 也卡在许可（Hub 非常驻拿不到 license）。所以流程是：
1. 请用户把 **Tuanjie 窗口切到前台**（或 `Assets → Refresh`），编辑器才会导入新文件并重编；
2. 读 `C:\Users\Admin\AppData\Local\Tuanjie\Editor\Editor.log`；
3. 判据：`Library/ScriptAssemblies/Assembly-CSharp.dll` 是否新生成、日志里 `error CS` 是否为零、新 `.cs` 是否都生成了 `.meta`。
> 注意：日志是追加的，要看**最后一次编译段之后**的错误，不要被历史错误误导。

### 断言
各模块都用"最小桩 + 真实源码"跑断言（桩放系统临时目录，**不进工程**）。累计：M2 285 / M3 209 / M4 90 / M5 328。

### 真机待验（无法在开发机确认，进「未完成」）
体感 2 人同时识别、`MirrorState` 语义（左右是否反）、相机宽高比、`OrientationDegrees`、真机 `Confidence` 是否恒有值。

## 6. 未完成 / 待办

### 必须交付
- [ ] **飞书文档末尾新增「未完成」章节**（用户明确要求）。素材在 `.lark/doc-revisions.md` §D，需补充 M5/M6 已知差距。
- [ ] **按 `.lark/doc-revisions.md` 修订飞书文档**：A1/A2（蛇头半径→蛇身半径）、A3（点阵锚定）已确认；B1（复活点距离）经蒙特卡洛实测驳回、不改；C1~C5 待定。

### 待完成
- [ ] **M6 UI 收尾**（`UI/` 已有 21 文件，等 agent 报告）
- [x] **M7 Boot 集成**（已完成，见 §11）：`GameBootstrap`、帧序、双人分屏、事件接线、`HeadingDeg`/`Fps`、PoseLog 每槽位独立目录
- [ ] 首次进编辑器实拍复核（表现层 §10.1 的清单，重点：粒子 drag 换算、碎片图集帧序）
- [ ] 文档 `docs/UI_NOTES.md`（若 agent 未写）

### M6 交付时留下的跨模块缺口（Boot 阶段处理）
1. **`ResultStage` 没有 `Skip()`**：UI 只能靠 `presenter.ResultStage.Tick(10f)` 硬推完。建议给 M5 补一个 `Skip()`。
2. **`ResultStage` 只暴露 `CollectHeights`**，没有列世界 x / 顶端 y / 突破时刻 → 蛇头顶标「★1·16」、刻度数字、「突破屏幕！」无法精确贴标。
3. **结算头像**需要从 SDK 纹理裁头，UI 只有 `Texture` 没有读回通路 → 需 Boot 注入头像纹理（`ui.SetPlayerAvatar`）。
4. **`GameConfig.Round.Mode` 是 `const "timed"`** → 设置里的「无尽练习」无法真正生效，UI 已如实提示需改常量重编译。要真切换需改 Config/世界层。
5. **视口公式**：任务给的 `min(w/1920,h/1080)` 对 1080×2340 竖屏仍判桌面档；`UiLayout.CssLikeViewport(px,dpi)` 能给手机档。**Boot 用哪个需拍板**（UI_NOTES §8-18）。
6. **与截图仍有差距**：渐变文字/字距/shadowBlur 光晕（UGUI 限制）、界面带是叠在战场顶部 148px 而非物理分带、局内中央提示与复活倒计时、四角暗角、小地图食物点、静音按钮（无音频不做假按钮）。

### 已知未接
- `px_circle/square/star/spark` 4 张烘焙粒子素材**未接入**（`FxParticles` 仍用运行时图集，行为一致）
- `PoseLog` 落盘未在真机验证 `Application.persistentDataPath` 可写
- 双人两个 PoseLog 同秒导出会同名覆盖 → Boot 必须给每槽位不同子目录

### 已知视觉问题（Boot 之后要修）
- **neon 颈片会露亮斑**：neon 的头是 `hdShade(color, -0.66)` 的暗色，颈片按头色 tint 会在深色头旁留一块亮斑。推荐 `neckTint = (style=='neon') ? hdShade(color,-0.66) : color`，或取头底不透明像素平均色。
- **`Baked/` 里有约 24 个孤儿 `.meta`**（烘焙改名/去重留下的），Unity 刷新会自行清理；若报错按名字删掉对应孤儿 meta 即可。
- 彩色底已烘入 `lighten(color, 0.26)`，若 `Heads` 侧仍对彩色底乘色会整体偏暗 —— M5 已按"彩色底不乘色"实现并有断言，移植到新会话时不要改回去。

## 7. 环境事实（踩过的坑）

| 事实 | 说明 |
|---|---|
| 编辑器 | `D:\tuanjie_editor\2022.3.61t9\Editor\Tuanjie.exe`（另有 `D:\tuanjie_editor\Editor` = 2022.3.62t1b7） |
| 许可 | 需要 **Tuanjie Hub 常驻**；Hub 在 `D:\tuanjiehub\Tuanjie Hub.exe`（`hubInfo.json` 里写的 `C:\Program Files` 路径是错的） |
| GUI 子进程 | 从本 shell 启动的 GUI 窗口进程会被回收，**不要试图启动编辑器/Hub** |
| batchmode | 卡在许可通道，退出码 0 是假象，**不要用它做编译验收** |
| 包缓存 | `C:\Users\Admin\AppData\Local\Tuanjie\cache\packages\packages.tuanjie.cn\`（含 `com.unity.inputsystem@1.14.1`，离线可解析） |
| 内置包 | `...\Editor\Data\Resources\PackageManager\BuiltInPackages`（65 个，**不含** InputSystem） |
| 工程路径 | 注意是 `pose-sn**a**ck-unity`（snack 不是 snake），打错过一次 |
| 飞书文档 | 用 `lark-cli docs +fetch/+update`；**命令要串行**（并发会抢锁）；`--content @相对路径` 可传长内容 |

## 8. MCP 现状

- **harness 支持 MCP**（在 `app.asar` 里找到 `McpClient.Config` 与校验逻辑），但**绑定在会话创建时**（`NewSessionRequest.mcpServers`），当前会话加不进来——所以要靠**新会话**（正是本次迁移的原因）。
- 配置形态（从 bundle 提取的真实校验）：
  ```js
  // stdio（command 必须是绝对路径）
  { name, command: "C:/abs/path.exe", args: [...], env: {...} }
  // http
  { name, type: "http", url: "..." }
  ```
- 候选与判定见 `docs/MCP_FEASIBILITY.md`：**推荐 CoplayDev MCP for Unity**（`"unity": "2021.3"`、依赖 newtonsoft-json + test-framework 本机缓存都有、5/5 能力、已有 4 条 Tuanjie 实跑记录）。
- **最大风险**：上游确认「工程有编译错误时 MCP 插件会失效」——所以它不能用来修编译错误，只能做"编译通过之后"的验证（截图/Play/Console）。
- 探针结论见 `docs/MCP_PROBE.md`（若已生成）；若未生成，说明探针未跑完——**不要等它**，按零 MCP 继续。
- **零 MCP 也能推进**：本项目的所有验收都建立在"离线程序集编译 + 断言 + 用户切窗口读日志"上，MCP 只是把第三环自动化、并补上画面验证。没有它不会阻塞。

### 8.1 启用步骤（状态：服务端已验证 ✅ / Unity 侧已装 ⏳待编辑器导入）

**服务端已验证可用**（本会话实测）：
```
uvx --from mcpforunityserver==10.3.0 mcp-for-unity --transport stdio
→ initialize 成功，protocolVersion = 2024-11-05
→ serverInfo = mcp-for-unity-server 3.4.11
→ tools/list 返回 48 个工具
```
五项能力全部确认：
- **截图**：`manage_camera`，`capture_source: game_view`（默认）、省略 `camera` 参数即走 `ScreenCapture`（**能抓到 Screen Space Overlay 的 UI**）、`include_image: true` 回 base64 PNG、`max_resolution` 默认 640、支持 `batch: surround/orbit`
- **刷新**：`refresh_unity`（`mode: if_dirty|force`、`compile: none|request`、`wait_for_ready`）
- **Play**：`manage_editor` 的 `play / pause / stop`（同工具还有 `undo/redo`、`deploy_package`）
- **Console**：`read_console`（`get/clear`、`types`、`page_size/cursor` 分页、`format: plain|detailed|json`）
- **场景对象**：`manage_scene`、`find_gameobjects`、`manage_gameobject`、`manage_components`
- 额外可用：`read_console`、`validate_script`、`apply_text_edits`、`create_script`、`manage_profiler`、`unity_reflect`
- 建议关闭：`execute_code`（任意 C# 执行）、`generate_image/audio/model`（与本项目无关）

**Unity 侧已完成的改动**（本会话已落盘，**尚未经编辑器导入验证**）：
1. 包已 clone 到 `D:\CODEX-PROJ\yoodou\tools\unity-mcp`（v10.3.0，`MCPForUnity/` 是包根）。
2. `Packages/manifest.json` 已加三项（JSON 已校验合法，36 个依赖）：
   ```json
   "com.coplaydev.unity-mcp": "file:../../tools/unity-mcp/MCPForUnity",
   "com.unity.nuget.newtonsoft-json": "3.2.1",
   "com.unity.test-framework": "1.1.33"
   ```
   依赖 pin 到**本机缓存里已有的版本**（`packages.tuanjie.cn` 下 `newtonsoft-json@3.2.1`、`test-framework@1.1.33`），可离线解析。
3. `MCPForUnity/Runtime/MCPForUnity.Runtime.asmdef` 的 `includePlatforms` 已从空（全平台）改为 `["Editor"]` —— 否则 Runtime 程序集会被打进 Player 包。
4. **回滚方式**（若导入失败）：`Packages/manifest.json.bak-mcp` 覆盖回去，再把 asmdef 的 `includePlatforms` 改回 `[]`，等编辑器重新导入。

**待做**：让编辑器导入并验证（见 §8.2 验收顺序）。

#### ⚠️ 关键操作细节：**没有 "Start Bridge" 按钮**

CoplayDev 的桥接是**自动启动**的，但被一个 EditorPrefs 门控：

```csharp
// EditorConfigurationCache.cs
_useHttpTransport = EditorPrefs.GetBool(EditorPrefKeys.UseHttpTransport, true);  // 默认 true
public bool UseHttpTransport => !_forceStdioForSession && _useHttpTransport;

// StdioBridgeHost.cs —— 只有非 HTTP 模式才开 6400
private static bool ShouldAutoStartBridge() => !UseHttpTransport;
```

**默认 `UseHttpTransport = true`（HTTP 模式）→ 6400 不会监听。** 实测该工程装完后编辑器只开了 19939/34999/37000/38000/38443/55504/56048，**6400 与 8080 都没开**，也没有任何 `mcp-for-unity` 进程（uvx 虽在 PATH 里，但插件没去 spawn）。

**两条解决路径**：

| 路径 | 操作 | 客户端配置 |
|---|---|---|
| **A. 切 stdio（推荐）** | `Window → MCP for Unity → Edit EditorPrefs`，把 `MCPForUnity.UseHttpTransport` 改为 `false`，然后重载域（改一次脚本或重启编辑器）→ 6400 自动监听 | 本文档 §8.1 给的 stdio 配置（客户端自己用 uvx 拉服务端） |
| B. 留 HTTP | 由插件自己拉起本地 HTTP 服务（默认 `http://127.0.0.1:8080`），但实测没起来；若要修，需排查插件 spawn 逻辑或设 `MCPForUnity.UvxPathOverride` | `{ type: "http", url: "http://127.0.0.1:8080/mcp" }` |

**推荐 A**：客户端自己用 `uvx` 拉起服务端这条链路已实测打通（48 个工具），不依赖编辑器去 spawn 子进程。

菜单根路径是 `Window/MCP for Unity`，下有三项：`Toggle MCP Window %#m`（Ctrl+Shift+M）、`Local Setup Window`、`Edit EditorPrefs`。

**待做**：让编辑器导入并验证（见 §8.2 验收顺序）。

### 8.2 启用步骤（按顺序，缺一步不生效）

**前提：Unity 侧目前一张包都没装。** MCP 是"编辑器内插件 + 外部 server 进程"两半，缺一半都不通。

1. **Unity 侧装包**（`Packages/manifest.json` 加 3 行 + pin 依赖）：
   - `com.coplaydev.unity-mcp` 固定 `v10.3.0`，用本地 `file:` 或 `git?path=` 方式；
   - pin `com.unity.nuget.newtonsoft-json@3.2.1` 与 `com.unity.test-framework@1.1.33`（**本机 Tuanjie 缓存里都有，可离线**）；
   - **必须改**：`MCPForUnity.Runtime.asmdef` 的 `includePlatforms` 现在是空数组 → Runtime 程序集**会进 Player 构建**，要改成 Editor-only；
   - 关掉 `execute_code` 工具组（任意 C# 执行没必要，风险大）。
2. **服务端**：`uv` 本机已装（`C:\Users\Admin\.local\bin\uvx.exe`，0.12.8）。首次运行会联网拉 PyPI 包 `mcpforunityserver`。
3. **客户端（新会话配置）**——harness 要求 `command` 是**绝对路径**：
   ```yaml
   mcpServers:
     - name: UnityMCP
       command: C:\Users\Admin\.local\bin\uvx.exe
       args:
         - --from
         - mcpforunityserver==10.3.0
         - mcp-for-unity
         - --transport
         - stdio
   ```
   > pin 到与 Unity 包**同版本**（10.3.0）是关键；版本不匹配是这类接入最常见的失败原因。
4. **验收顺序**（别跳）：
   - `tools/list` 能列出工具 → 服务端通了；
   - 编辑器开着且工程**编译无错误** → 调 `refresh_unity` 能回；
   - 调截图工具能拿到 Game 视图 PNG → **这条过了才算真接上**。

### 8.3 两套 MCP 实现：我们选了哪个、为什么

本会话同时验证了两条路，**工程里实际装的是 CoplayDev**：

| | **CoplayDev（已装，采用）** | IvanMurzak（仅探针验证，未装） |
|---|---|---|
| 服务端 | PyPI `mcpforunityserver`，经 `uvx` 拉起（stdio） | .NET 自包含二进制 `gamedev-mcp-server` 9.2.5（GitHub Release，45 MB） |
| 通信 | 服务端 ↔ 编辑器桥接（TCP **6400**） | 服务端 ↔ 插件经 SignalR，HTTP 端口在 `UserSettings/AI-Game-Developer-Config.json`（探针工程是 **28596**） |
| 工具来源 | 服务端自带（实测 **48 个**，无需编辑器即可 `tools/list`） | **由插件运行时注入**，无编辑器时 `tools/list` 返回 **[]**（每次都重试 10 次约 10 秒） |
| 截图实现 | `manage_camera` → **`ScreenCapture` API**（省略 `camera` 参数即抓含 Overlay UI 的整屏） | `screenshot-game-view` → **反射 `UnityEditor.GameView.m_RenderTexture`** |
| Tuanjie 风险 | 低（`ScreenCapture` 是公开 API） | **高**：反射内部字段，团结引擎是否保留该字段未知，且默认 disabled |

**结论**：选 CoplayDev 的关键理由就是截图走公开 `ScreenCapture`，不赌反射。IvanMurzak 那条路的价值在于"备选"——若 CoplayDev 桥接在 Tuanjie 上起不来，可回退到它，操作步骤见 `docs/MCP_PROBE.md` 第 8 节（含版本文件 `Library/mcp-server/win-x64/version` 必须精确写 `9.2.5` 无换行、以及**不要用 stdio 再起一个服务端**否则会和编辑器自启的实例抢端口）。

### 8.4 已知风险（决定要不要为它停下）

- **编译错误时插件失效**（上游 issue #179 确认）。而我们最需要它的场景恰恰是读编译错误——**所以它不能替代 §5 的离线编译关**。
- Python 3.14 与本服务端的兼容性**未实测**（本机是 3.14）。
- 装包后 manifest 会变，可能影响"离线可复现"这个前提，装完请重新确认 `Library/ScriptAssemblies` 能正常产出。
- **如果 30 分钟内接不通，立刻放弃 MCP，走零 MCP 路径继续做 M7 Boot**——集成才是主线，工具是支线。

## 9. 新会话的第一批动作建议

1. 读 `.lark/doc-revisions.md` 与 `docs/PRESENTATION_NOTES.md` §9/§10.1（Boot 接线与实拍清单）。
2. 检查 `Assembly-CSharp.dll` 时间戳与 `Editor.log`，确认当前代码在引擎里是干净的。
3. 接 M6 的 UI 交付 → 做 **M7 Boot 集成**（这是唯一还没开始的模块，也是让游戏第一次真正跑起来的关键）。
4. Boot 跑通后：请用户切编辑器 → 读日志 → 实拍复核 → 把差距记进「未完成」。
5. 最后一次性改飞书文档（A1/A2/A3 + 新增「未完成」章节），并核对 `.lark/verify.md` 与线上文档是否一致。

---

## 10. 迁移时仍在跑的任务（可能被中断，先查产物完整性）

上一个会话结束时，以下 subagent 仍在运行。**它们直接写磁盘，但会话关闭可能被中断**，所以新会话请先核对产物：

| 任务 | 产物位置 | 完整性判据 |
|---|---|---|
| M5 表现层（彩色头底接入） | `Assets/Scripts/Presentation/*.cs` | 是否补了"彩色底→白底+tint→程序化"三级加载与颜色索引 key；`PRESENTATION_NOTES.md` 是否更新 |
| 烘焙彩色头底 | `Assets/Resources/Baked/` | **已完成**：115 张 / 2066 KB。彩色底 **48 张**（每色 6 张唯一图，FNV-1a 哈希实测分组数=6）+ **16 张 neon 派生**眼/嘴（neon 的发光五官从头色派生，白版会变白光）。映射表在 `Baked/head_base_map.json`：`bucktooth/moustache/shocked` 复用 `head_base_googly_c<N>`。边缘 α 全 0，两次运行 SHA-256 一致。<br>**三个已知点**：①c3/c4 逐字节相同（`#D05CFF` 与 `#FF5CD0` 提亮后都成 rgb(255,158,255)，游戏里本来就同色），真正唯一内容 42 张，map 里有 `identicalColorPairs`；②烘进图的是 `lighten(AI_COLORS[i], 0.26)` **不是原值**，运行时**不要再 tint**；③9 张白底头底已无用可删（省 9 MB 未压缩）。<br>**显存**：整包 ASTC 6×6 ≈ **8.73 MB**（未压缩 77 MB）——导入必须开 ASTC 6×6，描边糊则退 4×4 |
| M6 UI 与结算 | `Assets/Scripts/UI/*.cs` + `docs/UI_NOTES.md` | 21 个 .cs 是否都有对应实现；`UI_NOTES.md` 是否存在；是否有明显截断的文件 |
| MCP 探针 | `docs/MCP_PROBE.md` | 文件不存在 = 探针没跑完，直接忽略，走零 MCP 路径 |

**判断方法**：先跑一次 §5 第一道（离线真实程序集编译）。能 0 error 通过就说明代码是自洽的；若有报错，说明有 agent 写到一半被打断，按报错定位补完即可。

---

## 11. 2026-11-13 14:45 追加：MCP 接通 + M7 完成

### 11.1 MCP 已接通（HTTP 8080，**不是 6400**）
- 传输是 **HTTP**（`UseHttpTransport` 默认 true），端点 `http://127.0.0.1:8080/mcp`（`Editor/Helpers/HttpEndpointUtility.cs` 的 `DefaultLocalBaseUrl`）。**6400 是旧版 `StdioBridgeHost` 的硬编码端口，当前链路不走它**。
- 实测：`protocol_version 2025-06-18`、`server_info mcp-for-unity-server 3.4.11`、`tools/list` **45 个**工具，`manage_camera` / `manage_editor` / `read_console` / `refresh_unity` 都在。
- **`execute_code`、`generate_image/audio/model` 已关闭**：EditorPrefs `MCPForUnity.ToolEnabled.<tool>_h<hash>` = `REG_DWORD 0`，协议层面确认从工具列表消失；`import_model` / `blender_bridge` / `manage_scriptable_object` 按约定保留。备份 + 回滚脚本在 `.lark/mcp-toolgate/`。
- **EditorPrefs 的 `_h<hash>` 改写规则已破**：djb2-XOR，`h=5381; h=((h*33) XOR byte) & 0xFFFFFFFF`（UTF-8 字节），对本机 668 个既有值 100% 复现。写注册表前先用 `MCPForUnity.SetupCompleted → 4241741659`、`MCPForUnity.LastStdIoUpgradeVersion → 3756387540` 两个锚点自检。
- **`MCPForUnity.AutoStartOnLoad = 1` 已打开**：编辑器域重载后桥接自启，不需要再点按钮。要关掉就删 `HKCU\Software\You San Di Technology\Tuanjie Editor 5.x` 下的 `MCPForUnity.AutoStartOnLoad_h2539145689`。
- **坑**：编辑器窗口在后台时**不会自动刷新**（日志可停在几十分钟前，新 .cs 不导入）。要么用户切窗口，要么从脚本用 Win32 `ShowWindow+SetForegroundWindow` 促发刷新 —— 促发后 8 秒左右开始导入/编译。
- **坑**：`manage_camera` 必须带 `action`（"screenshot"）；base64 PNG 不在 `data.imageBase64`，而在 `result.content[1]` 的 `{type:image}` 块里（Python 服务端会把它抽走）；**Edit 模式抓不到 Screen Space Overlay UI，要抓带 UI 的 Game 视图必须先进 Play 模式**；工具每次都会往 `Assets/Screenshots/` 写一份（记得挪走，别让 Unity 当纹理导入）。

### 11.2 新增可复用工具
| 工具 | 用途 | 注意 |
|---|---|---|
| `tools/offline-compile.ps1` | §5 第一道关，一条命令判 0 error / 0 warning | `/noconfig` **必须在命令行**（进 rsp 会被忽略并多一条 CS2023）；计数器已修过"漏报非文件诊断"的 bug；建议加 `-OutDir .lark/build` 把产物钉在工程里 |
| `tools/mcp-shot.ps1` | MCP 客户端（Streamable HTTP + SSE）：`-ListTools` / 截图 / 任意 `-Tool` | 纯 ASCII；桥接未起时 1.4s 内 `exit 2`；退出码 0~6 有语义 |

### 11.3 M7 已通过两道关
- **离线**：82 源 / 49 引用 / `-langversion:5` → **0 error 0 warning**，产物 328.5 KB，引用集含 `netstandard 2.1.0.0`。
- **引擎**：14:37:25 编译（含 Boot 4 文件），全日志**零 `error CS`**；`manage_editor play` 后实拍出**标题页**（「体感贪吃蛇」、1 人/2 人、开始游戏、先用方向键玩，中文无方块），运行期**零异常**；已 `stop`。
- 证据图：`art-bake/screenshots/play-title.png`（Play 标题页）、`art-bake/screenshots/mcp-connectivity-game_view-143824.png`（连通性空场景）。
- **未验**：真实点击流（开始游戏 → 六步 → 举手 → 120 秒一局 → 结算）没有输入注入手段，只有编译 + 标题页实拍；真机体感仍未验。

### 11.4 待拍板（跨模块，别在 Boot 里偷偷改）
1. **竖屏视口口径**：现在 `UiLayout.LogicalViewport`（1080×2340 竖屏仍判桌面档）。切 `CssLikeViewport` 必须**同时**改 `UiRoot.SyncViewport` 与 Boot 首次 `SetViewport`（两处同源）。
2. **M5 缺三个口子**：`ResultStage.Skip()`（一行，替代 Boot 的 `Tick(10f)`）、结果列坐标（贴「★1·16」/刻度/「突破屏幕！」）、结算头像需要 M4 暴露 SDK 相机纹理。
3. **结算页「举手重开」**未接（SPACE 归 UI，要接得让 UI 让出 SPACE）。
4. **`GameConfig.Round.Mode` 仍是 `const "timed"`** → 设置里的「无尽练习」不生效（Boot 不做假切换）。
5. **SDK 探测窗口 2s**：首启慢于 2s 的设备会被判硬不可用并自动落键盘，放宽需 Boot 构造时传更大的 `probeSec`。

---

## 12. 静默操作（不弹 Tuanjie 窗口）

**结论：刷新、读日志、进出 Play、截图都不需要抢前台。**

- 服务端只有三个命令受"就绪 ping"门禁（`plugin_hub.py:134`）：`read_console` / `get_editor_state` / `ping`。门禁逻辑是发 `ping` 等 6s，编辑器失焦被节流时会返回 `not ready`；**其余工具（`manage_camera` / `manage_editor` / `refresh_unity` / `manage_scene` / `unity_reflect` …）不走这个门禁**。
- 实测（15:03）：`read_console` **不聚焦连续 2 次成功**；`refresh_unity`（`-SkipAction -ExtraParams @{mode='if_dirty';compile='none'}`）返回 `refresh_triggered: true`。
- `tools/mcp-shot.ps1` 的 `-FocusEditor` 默认关；只有下面第 ③ 条那种"要新鲜实时画面"的场合才需要加。

**真正需要人 / 需要前台的只剩：**
1. 编辑器没启动时去启动它（GUI 进程本 shell 起不来，且要 Tuanjie Hub 常驻许可）。
2. **模态对话框**：编译错误弹窗、许可失效、包解析失败、API Updater —— 会阻塞主线程，所有 MCP 调用一起超时。
3. 要**新鲜的实时画面**：Game 视图失焦时 Unity 降帧，截图可能拿到旧帧（只要静态图则无所谓）。
4. 需要**人按遥控器/触屏**：无法注入输入，交互流程只能人点。
5. 首次导入大工程 / 域重载窗口期内，工具会返回 not ready —— 重试即可，不是要人。
