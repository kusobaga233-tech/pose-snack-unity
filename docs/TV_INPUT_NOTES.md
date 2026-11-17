# 遥控器 / 体感输入说明（TV_INPUT_NOTES）

> 目标平台：Android TV。产品路径**只用遥控器操作 UI**（D-pad 上下左右 + OK + Back），**体感操作游戏**，**没有键盘**。
> 键盘只作为开发者在编辑器里自测 / 截图的**后门**，打包产物里连相关类型都不存在。
> 本文与代码的分工：**焦点图与语义的唯一出处是 `Assets/Scripts/UI/UiNavSpec.cs`**（纯数据、可离线断言），
> 本文是它的中文说明书；改焦点图必须同时改本文第 2 节的图。

---

## 1. 遥控器按键 → Unity 键 / 轴 映射

导航层只有一个入口：`Assets/Scripts/UI/UiNav.cs`。它**同时**接「轴」和「键码」两条路，
因为 Android TV 的 D-pad 在不同机型上既可能手柄轴、也可能方向键码。

| 遥控器 | Unity 输入（都试，命中即算） | 依据 |
|---|---|---|
| 上 / 下 | `Input.GetAxisRaw("Vertical")` ≥ +0.35 / ≤ −0.35，或 `KeyCode.UpArrow` / `KeyCode.DownArrow` 按住 | `ProjectSettings/InputManager.asset` 里 `Vertical` 有两条：键盘（down/up、s/w）与 JoystickAxis 1（dead 0.19、invert 1） |
| 左 / 右 | `Input.GetAxisRaw("Horizontal")` ≤ −0.35 / ≥ +0.35，或 `KeyCode.LeftArrow` / `KeyCode.RightArrow` 按住 | 同上：`Horizontal` 有键盘与 JoystickAxis 0 两条 |
| OK | `Input.GetButtonDown("Submit")`，或 `KeyCode.Return` / `KeyCode.KeypadEnter` / `KeyCode.JoystickButton0` | `Submit` 两条轴：return + joystick button 0；enter + space |
| Back | `Input.GetButtonDown("Cancel")`，或 `KeyCode.Escape` / `KeyCode.JoystickButton1` | `Cancel` 轴：escape + joystick button 1 |
| 菜单（可选） | 局内**长按 OK 0.75s**（没有独立 Menu 键的可移植做法） | `UiNav.HoldMenuSec` |

- 轴阈值 `UiNav.AxisThreshold = 0.35`（手柄轴不是布尔量，0.35 能吃掉廉价遥控器的抖动）。
- **按住连续移动**：第一次进入某方向立刻走一格；同方向按住 `RepeatDelaySec = 0.45s` 后开始重复，
  之后每 `RepeatRateSec = 0.12s` 走一格（电视 UI 手感）。
- 为避免 UGUI 的 `StandaloneInputModule` 也按 `Horizontal/Vertical/Submit/Cancel` 再走一套（同帧双重移动 / 双重提交），
  `UiRoot.EnsureEventSystem()` 里把 `EventSystem.sendNavigationEvents = false`。
  这只关 move/submit/cancel，**鼠标点击（pointer 事件）不受影响**。
- `UiNav` 第一次收到某类输入会打一条日志（`[UI] D-pad 输入来自轴 / 方向键码`、`[UI] OK 输入已收到`、`[UI] Back 输入已收到`），
  真机上据此确认这台电视的键码路径（见第 10 节）。

---

## 2. 每个屏幕的焦点图（默认焦点 + 四向去向）

图例：`[key]`＝可聚焦控件；`*`＝可选控件（只有编辑器 / 特定条件才注册）；`—`＝显式边界（停住，不绕回）。

### 2.1 标题页 `Title` —— 默认焦点 `title.start`（开始游戏）

```
                 ┌───────────────────────────┐
   [title.quickplay*]（右上角「直接开玩」，仅编辑器）
                 │   [title.players1] [title.players2]   │   人数卡片
                 │   [title.start]    [title.keyboard*]  │   开始游戏 / 先用方向键玩（仅编辑器）
                 │   ▶ [title.rules]                     │   玩法与操作说明（折叠头）
                 └───────────────────────────┘
```

| 控件 | 上 | 下 | 左 | 右 |
|---|---|---|---|---|
| `title.start`（默认） | players1 | rules | — | keyboard* |
| `title.players1` | quickplay* | start | — | players2 |
| `title.players2` | quickplay* | start | players1 | — |
| `title.keyboard`* | players2 | rules | start | — |
| `title.rules` | start | — | — | — |
| `title.quickplay`* | — | start | players2 | — |

### 2.2 启动层 `Boot`（六步卡片 / 失败卡片）—— 默认焦点 `boot.action`

| 控件 | 上 | 下 | 左 | 右 |
|---|---|---|---|---|
| `boot.action`（默认；文案＝取消启动 / 重新尝试） | — | — | — | keyboard* |
| `boot.keyboard`*（先用方向键玩，仅编辑器） | — | — | action | — |

### 2.3 暂停层 `Pause` —— 默认焦点 `pause.resume`（继续游戏）

| 控件 | 上 | 下 | 左 | 右 |
|---|---|---|---|---|
| `pause.resume`（默认） | — | — | — | pause.settings |
| `pause.settings` | — | — | pause.resume | — |

### 2.4 结算页 `Result` —— 默认焦点 `result.again`（再来一局），备选 `result.skip`（跳过演出）

| 控件 | 上 | 下 | 左 | 右 |
|---|---|---|---|---|
| `result.again`（默认） | result.skip | — | — | — |
| `result.skip` | — | result.again | — | — |

> 演出未结束（约 5s）时「再来一局」是 disabled、`跳过演出` 可见：
> 导航层的默认焦点回落规则会自动落到**备选焦点** `result.skip`；演出结束后 `跳过演出` 隐藏、`再来一局` 可交互，
> 焦点又自动回到 `result.again`。这就是「默认焦点＝再来一局」与「演出期间也有出口」的兼容办法。

### 2.5 设置 / 调试面板 `Settings` —— 默认焦点 `settings.centerT`（圆心高度）

```
[settings.close]（标题条右侧「收起」）
   ↓
[settings.centerT]  ← 左右调值（焦点不动）
[settings.centerX]
[settings.turnRate]
[settings.speedMin] … [settings.speedSmooth]   （共 15 条滑条）
[settings.slowStrength] … [settings.respawnFreeze]
[settings.mode]（比赛模式 ▼ → 打开模式弹层）
[settings.aiLevel] [settings.aiMistake] [settings.aiPressure]
[settings.headstyle]（开关，OK 切换）
[settings.hand.auto] [settings.hand.right] [settings.hand.left]（同一行，左右连）
[settings.log.toggle]（开关，OK 切换）
[settings.log.json] [settings.log.csv] [settings.log.clear]（同一行，左右连）
```

- 竖链：每行「第一个控件」的 `上/下` 连相邻行；同一行三个按钮共享同一个上/下出口。
- 行内：左右连相邻按钮，行首 / 行尾是显式边界。
- 滑条：`左/右` 永远是 `Stay`（留给调值），`OK` 不提交；`上/下` 走竖链。
- 焦点移动后自动把控件滚进可视区（`UiNav.EnsureVisible`，设置列表 1500 高）。

### 2.6 比赛模式弹层 `SettingsMode` —— 默认焦点 `settings.popup.timed`

| 控件 | 上 | 下 | 左 | 右 |
|---|---|---|---|---|
| `settings.popup.timed`（默认，2 分钟限时排位） | — | endless | — | — |
| `settings.popup.endless`（无尽练习） | timed | — | — | — |

### 2.7 局内 `Game` —— **无焦点屏幕**

- 没有任何可聚焦控件：D-pad 不做事，方向归体感（编辑器里归开发键盘）。
- HUD 的镜像框点击热区、局内设置胶囊都是 `UiKit.NavOff`（`Navigation.Mode.None`）：只有鼠标能点，遥控器永远拿不到焦点。
- 进入设置只有两条遥控器路径：**局内长按 OK**（0.75s）或 **暂停页「设置」**。

### 2.8 屏幕激活与兜底

- `UiRoot.TickNav` 每帧算出「现在该由谁持有焦点」，顺序：
  `启动层 > 设置模式弹层 > 设置面板 > 暂停 > 标题 / 结算 / 局内`；变化时调 `UiNav.Activate(screen)`，
  **屏幕一出现就把焦点设到默认项**（`EventSystem.SetSelectedGameObject`）。
- 兜底规则（每帧）：选中项为空 / 不属于当前屏幕 / 被隐藏 / 不可交互 → 依次尝试
  `默认焦点 → 备选焦点 → 该屏幕第一个可用控件 → 清空`。
- 为减少跳变：从弹层 / 设置返回**同一个屏幕**时保留原焦点；换屏幕才回默认焦点。

---

## 3. Back（返回键）在不同上下文的行为

`UiNav` 只负责「Back 被按下 → 抛 `BackRequested`」，语义由 `UiRoot.HandleBack` 按优先级决定：

| 上下文 | Back 的行为 |
|---|---|
| 设置 → 比赛模式弹层打开 | 关闭弹层（焦点回设置面板） |
| 设置面板展开 | 收起面板（回到暂停层 / 局内） |
| 启动中（六步卡片） | 取消启动：回标题，开始按钮变「重新尝试」 |
| 启动失败（失败卡片） | 取消启动：回标题（同 OK 的「重新尝试」互补） |
| 暂停层 | 继续对局 |
| 局内（对局中） | 暂停 |
| 结算页 · 演出未结束 | 跳过演出 |
| 结算页 · 演出已结束 | 不做事（唯一出口是 OK = 再来一局；见第 10 节限制） |
| 标题页 · 说明展开 | 收起「玩法与操作说明」 |
| 标题页 · 说明收起 | 面板提示行写「按 OK 开始游戏 · 菜单键打开设置」；**不退出应用**（避免误触杀进程） |

OK 的语义：有焦点时提交（Button → onClick，Toggle → 切换，滑条不提交）；
局内（无焦点）单击无动作，**长按 0.75s = 打开/收起设置**。
菜单键若将来有独立键码（`KeyCode.Menu`），接到 `UiNav.MenuRequested` 即可，语义与长按一致。

---

## 4. 实现要点（新增 / 改动）

| 文件 | 行数 | 作用 |
|---|---:|---|
| `UI/UiNavSpec.cs` | 834 | **导航图唯一出处**（纯 C#，无 UnityEngine）：屏幕枚举、控件 kind、四向去向、默认 / 备选焦点、`Validate()`（默认焦点 / 闭合 / 语义 / 可达四类校验）。可单独编译执行，离线断言直接跑它 |
| `UI/UiNav.cs` | 781 | 遥控器导航层：轴 + 键码输入、首次延迟与重复、焦点激活与兜底、把导航图写成 `Navigation.Mode.Explicit`、OK 提交（`ExecuteEvents.submitHandler`）、可见焦点（Outline + 放大 + 手柄换色）、滚动区滚入可视区、Back / Menu / 开发日志事件、启动自检 |
| `UI/UiDevPolicy.cs` | 44 | 开发后门唯一开关：`EditorBuild`（编译期常量）+ `DevKeyboard`（编辑器里可关）→ `KeyboardFallbackAllowed`；打包后恒 false |
| `Boot/DevKeyboard.cs` | 42 | **整文件 `#if UNITY_EDITOR`**：键盘源工厂 + 键位提示文案；打包后这个类型不存在 |
| `Boot/PoseSlot.cs` | 138 | 单槽位输入源（产品路径只有 SDK 骨骼；编辑器可用 DevKeyboard 顶替），替代 `Input/PoseSourceRouter` 的「自动落键盘」行为 |
| `UI/UiKit.cs` | 590 | 按钮 / 滑条 / 开关工厂默认「可聚焦但未连线」(`Focusable()`)；新增 `NavOff`（显式关导航，给装饰控件）；`selectedColor` 提亮 |
| `UI/UiRoot.cs` | 659 | 删掉全部裸键盘处理（P/Escape/O/L/A/Space/Return/X）；`sendNavigationEvents=false`；每帧 `TickNav`（激活屏幕 + 跑导航层）；Back / 菜单语义；`ShowDevKeyboardHint` |
| `UI/TitleScreen.cs` | 391 | 人数卡片 / 开始 / 说明 / （编辑器）键盘按钮全部纳入焦点图；方向盘键帽改 OK；产品路径无键盘按钮时开始按钮居中 |
| `UI/BootPanel.cs` | 258 | 主操作按钮纳入焦点图；键盘按钮仅编辑器；副标题改遥控器口径 |
| `UI/PauseLayer.cs` | 176 | **新增「继续游戏 / 设置」两颗按钮**（原来暂停层没有任何可交互控件，Back 无处可去）；提示行改「按返回键或 OK 继续」 |
| `UI/ResultScreen.cs` | 271 | 「跳过演出 / 再来一局」纳入焦点图（默认 + 备选）；键帽 A → OK |
| `UI/SettingsPanel.cs` | 790 | 15 条滑条 + 模式行 + 两个开关 + 三颗控制手 + 三颗日志按钮 + 收起 + 模式弹层全部纳入焦点图；胶囊 / 标题条 `NavOff`；键帽 O → 菜单；删掉「按 L 导出」文案 |
| `UI/UiTexts.cs` | 471 | 键位提示 / fineprint / 失败建议 / 底部提示条从键盘口径改成遥控器 + 体感口径；新增暂停层文案 |
| `Boot/BootFlow.cs` | 981 | 去掉产品路径的键盘兜底：SDK 拿不到 → 失败卡片 + 遥控器「重试」；Provider 缺席 6s 快速失败；编辑器 2.5s 落开发键盘（`#if` 隔离）；`PoseSlot` 替代路由器 |
| `Boot/GameLoop.cs` | 222 | 只改注释（不再说方向键归 KeyboardPoseSource） |

不改：`Core/` `Config/` `Ai/` `Input/` `Presentation/`、`tools/`、编辑器 / 预制体 / 场景 / .meta / TMP。

---

## 5. 键盘后门与产品边界

- **源码层边界**：`Boot/DevKeyboard.cs` 整个文件在 `#if UNITY_EDITOR` 里；`BootFlow` / `PoseSlot` 里对它的引用也在 `#if UNITY_EDITOR` 里。
  打包构建（没有 `UNITY_EDITOR`）编译出来的 `Assembly-CSharp.dll` 里 **`PoseSnake.Boot.DevKeyboard` 类型不存在**。
- **UI 层边界**：`UiDevPolicy.KeyboardFallbackAllowed` 在打包后恒 false →
  标题页「先用方向键玩」、启动层同名按钮、右上角「直接开玩」在打包产物里**根本不会被创建**。
- **如何在编辑器里复现产品行为**：把 `UiDevPolicy.DevKeyboard` 设为 `false`（`UI/UiDevPolicy.cs`）。
  之后 SDK 不可用只会走：失败卡片 → OK「重新尝试」/ Back 取消，不会出现任何键盘入口。
- 编辑器默认（`DevKeyboard = true`）保留 2.5s 开发兜底：SDK Provider 2.5s 没起来 → 直接落开发键盘；
  这样没接摄像头也能自测 / 截图（第二个 agent 的截图流程不受影响）。

---

## 6. 验证结果（本次交付时实测）

### 6.1 离线编译

| 命令 | 结果 |
|---|---|
| `powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\offline-compile.ps1 -OutDir .lark\build` | `sources=87 errors=0 warnings=0`，`Assembly-CSharp.dll` 约 360 KB，references 含 netstandard 2.1 ✓ |
| 同上源码 + `/define:UNITY_EDITOR`（临时脚本，验证编辑器专属分支也能编译） | `sources=87 errors=0 warnings=0`（编辑器版产物里 `DevKeyboard` 类型存在） |

基线是 82 源；新增 5 个文件（`UiNav.cs` / `UiNavSpec.cs` / `UiDevPolicy.cs` / `PoseSlot.cs` / `DevKeyboard.cs`）。

### 6.2 最小断言（54 条，全部通过）

断言脚本放在系统临时目录（**不进工程**）：`%TEMP%\nav-verify\`（`Program.cs` + `run-asserts.ps1` + `editor-compile.ps1`）。
它做两件事：① 把**真实的** `Assets/Scripts/UI/UiNavSpec.cs` 与断言程序一起编译成 exe 并执行（C# 5，无 UnityEngine 引用）；
② 用 Mono.Cecil 对**编译产物**做 IL 扫描。

**A. 导航图数据（17 条）**

| # | 断言 | 结果 |
|---|---|---|
| A1 | `UiNavSpec.Validate()` 无错误（默认焦点 / 四向闭合 / 语义 / 可达） | PASS |
| A2 | 屏幕清单 = 7 个 | PASS |
| A3 | 每个屏幕都有默认焦点，且该焦点是**常驻、非可选、可交互**的控件 | PASS |
| A4 | 导航图闭合：每个控件四向都显式声明（`Stay` 也算声明），去向存在、不指向自己 | PASS |
| A5 | 语义：滑条左右 = `Stay` 且 OK 不提交；开关 OK 提交、左右不移动；暂停页两按钮左右相邻 | PASS |
| A6 | 设置面板竖链顺序 = 滑条 / 模式行 / 开关 / 控制手 / 日志（竖链 20 项，与独立写死的期望序列逐项比对） | PASS |
| A6b | 控制手行 / 日志按钮行都是行内左右连、行首行尾是显式边界 | PASS |
| A6c | 同一行三个按钮共享同一个上/下出口（不会从中间那格掉出竖链） | PASS |
| A7 | 设置默认焦点向上只到「收起」 | PASS |
| A8 | 每个非可选控件都能从默认焦点走到（无孤岛） | PASS |
| A9 | 标题页默认焦点 = 开始游戏 | PASS |
| A10 | 启动层默认焦点 = 主操作（取消 / 重试） | PASS |
| A11 | 暂停层默认焦点 = 继续游戏 | PASS |
| A12 | 结算页默认焦点 = 再来一局，备选 = 跳过演出 | PASS |
| A13 | 设置弹层默认焦点 = 2 分钟限时排位 | PASS |
| A14 | 局内是无焦点屏幕（D-pad 不做事） | PASS |
| A15 | 设置面板 15 条滑条全部登记为 `Slider` | PASS |

**B. 源码静态检查（27 条，按「产品预处理视图」＝先剥掉 `#if UNITY_EDITOR` 分支再扫）**

| # | 断言 | 结果 |
|---|---|---|
| B1 / B2 | 产品视图下 `Boot/` 与 `UI/` 不出现 `KeyboardPoseSource` | PASS |
| B3 | 产品视图下不出现 `PoseSourceKind.Keyboard` | PASS |
| B4 | `Boot/DevKeyboard.cs` 在产品视图中被裁成空文件（无 `class DevKeyboard`、无键盘类型） | PASS |
| B5 | `Boot/` 目录没有裸 `KeyCode` | PASS |
| B6 | `UiRoot.cs` 没有裸 `KeyCode` / `UnityEngine.Input` | PASS |
| B7 | 导航层内部保留键码映射表（UpArrow/DownArrow/LeftArrow/RightArrow/Return/KeypadEnter/Escape） | PASS |
| B8 | 导航层同时接了轴（Vertical/Horizontal/Submit/Cancel） | PASS |
| B9 | 导航层写 `Navigation.Mode.Explicit` + 四个 `selectOn*` | PASS |
| B10 | 有首次延迟与重复速率常量 | PASS |
| B11 | 有失焦回落（`ResolveFocus` + `AlternateKey`） | PASS |
| B12 | 滚动区自动滚入可视区（`ScrollRect` + `GetWorldCorners`） | PASS |
| B13 | 可见焦点（`Outline` + `FocusScale`） | PASS |
| B14 | `UiKit` 三个工厂默认 `Focusable()` | PASS |
| B15 | `Navigation.Mode.None` 只出现在 `NavOff` 里（装饰控件专用） | PASS |
| B16 | `EventSystem.sendNavigationEvents = false` | PASS |
| B17 | `UiRoot` 不再有 `HandleInput` / `GetKeyDown` | PASS |
| B18 | `UiRoot` 每帧跑 `TickNav` + `Activate` | PASS |
| B19 | 产品视图下 `KeyboardFallbackAllowed` 恒 false（没有编辑器分支残留） | PASS |
| B20 | 不再有 `ShowKeyboardFallback`（改名 `ShowDevKeyboardHint`） | PASS |
| B21 | 每个屏幕的常驻控件在源码里都有 `nav.Bind*` 注册（含默认焦点） | PASS |
| B22 | 15 条滑条走 `UiNavSpec.SettingsSliderKeys` 数组统一注册 | PASS |
| B23 | 设置面板真的建了 15 条滑条（`AddSlider` 调用 15 次，防止导航图有、控件没有） | PASS |
| B24 | 设置面板的只读读数行仍在（不参与焦点） | PASS |
| B25 | HUD 装饰控件（镜像框点击热区）保持 `NavOff`，且不进入任何屏幕的焦点图 | PASS |
| B26 | 产品视图：`BootFlow` 用 `ProviderFailSec` 快速失败，且不再有 `AnyRouterFallback` | PASS |
| B27 | 产品视图：`BootFlow` 的失败出口是失败卡片分类（`BootFailureKind`），不是键盘源 | PASS |

**C. 编译产物 IL 扫描（Mono.Cecil，10 条）**

| # | 断言 | 产物 | 结果 |
|---|---|---|---|
| C1 | 产物可解析（类型数 > 80） | 产品 | PASS |
| C2 | 产品产物**没有** `PoseSnake.Boot.DevKeyboard` | 产品 | PASS |
| C3 | 产品产物有 `UiNav` / `UiNavSpec` | 产品 | PASS |
| C4 | 产品产物中 `PoseSnake.Boot` 命名空间**零** `KeyboardPoseSource` 调用 | 产品 | PASS |
| C5 | 产品产物 `Boot` 不再使用 `PoseSourceRouter`（自动落键盘的路由器） | 产品 | PASS |
| C6 | 产品产物 `Boot` 不读 `UnityEngine.Input` | 产品 | PASS |
| C7 | 产品产物 `Boot` 字段里没有键盘 / 路由器类型 | 产品 | PASS |
| C8 | `BootFlow` 的输入槽位是 `PoseSlot[]` | 产品 | PASS |
| C9 | 编辑器产物**存在** `DevKeyboard`（自测后门确实编译进编辑器） | 编辑器 | PASS |
| C10 | 编辑器产物中 `BootFlow` 真的调用 `DevKeyboard`（不是死文案） | 编辑器 | PASS |

**合计：54 条断言（A 17 + B 27 + C 10），54 PASS / 0 FAIL。**

### 6.3 如何重跑

```powershell
# 1) 产品编译（工程自带门禁）
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\offline-compile.ps1 -OutDir .lark\build

# 2) 编辑器分支编译（临时脚本，不在工程里）
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:TEMP\nav-verify\editor-compile.ps1"

# 3) 断言（数据 + 源码静态 + IL 扫描）
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:TEMP\nav-verify\run-asserts.ps1"
# 输出末行：TOTAL assertions passed = 54, failed = 0
```

---

## 7. 代码里发现的、与「遥控器可玩」冲突的既有设计（逐条）

1. **`UiKit` 三个控件工厂一律 `Navigation.Mode.None`**（`NewButton`/`NewSlider`/`NewToggle`，旧 `NoNav`）
   → 遥控器一个控件都点不动、也没有焦点概念。已改成「可聚焦但未连线」，`NavOff` 只留给装饰控件。
2. **`UiRoot.HandleInput` 用裸 `Input.GetKeyDown` 定义界面语义**（P/Escape 暂停、O 设置、L 导出日志、A/Space/Return 确认、X 取消/切人数）
   → 全部改由 `UiNav` 提供输入，语义按屏幕收敛到 `UiRoot`；`L` 只在 `#if UNITY_EDITOR` 里保留。
3. **`BootFlow` 在 SDK 探测失败或超时后自动落 `KeyboardPoseSource`**，并显示「先用方向键玩」
   → TV 上的死路。改为：失败卡片 + 遥控器「重新尝试」；编辑器保留开发键盘（`#if UNITY_EDITOR` 隔离）。
4. **`Input/PoseSourceRouter` 的自动回落**：SDK 硬不可用时会自己换成键盘源，`UsingFallback` 又把「回落」当成正常状态
   → Boot 无法区分「没摄像头」和「键盘模式」。`Input/` 不在可改范围，所以 Boot 侧改用 `PoseSlot`（SDK-only），产品路径不再引用路由器。
5. **结算页「再来一局」在演出走完前是 disabled**（`ResultStage` 要 0.45+4.6s）
   → 「默认焦点在再来一局」与「此刻点不动」冲突。导航图里给它配了**备选焦点**「跳过演出」，靠运行时回落规则过渡。
6. **暂停层原本没有任何可交互控件**（只有遮罩 + 数据条，文案写「按 P 收起」）
   → Back 到暂停后无处可去。新增「继续游戏 / 设置」两颗按钮，暂停层才有默认焦点与出口。
7. **HUD 底部按键提示条是键盘键帽**（`← ↑ ↓ →` / `SPACE` / `O` / `P`），标题页键帽是 `A / X / O / SPACE`，结算页是 `A`
   → 全部换成遥控器 + 体感口径（OK / 返回 / 菜单 / 体感 / 举手）。
8. **标题页 / 启动层把「先用方向键玩」当产品文案**（fineprint 第 2 行、失败卡片建议、启动副标题都在推销键盘）
   → 产品路径删除按钮，文案改成「重新尝试 / 检查摄像头」；编辑器仍保留（`DEV` 键帽）。
9. **`SettingsPanel` 的胶囊 / 标题条只有鼠标能点**，面板内没有遥控器「收起」入口
   → 胶囊保持 `NavOff`；面板标题条右侧的「收起」按钮纳入焦点图（遥控器出口），Back 也能收。
10. **设置面板 15 条滑条只有鼠标拖动**，没有任何键盘 / 遥控器可达性设计
    → 全部纳入焦点图（竖链 + 左右调值 + 自动滚入可视区）。
11. **启动六步第 ④ 步文案是浏览器的「编译 WASM 运行时」**（Tuanjie 上不存在这一步）
    → 改成「④ 初始化运行时（原生，无需下载 / 编译）」。
12. **`UiRoot.EnsureEventSystem` 只建 `StandaloneInputModule` 且没关自动导航**
    → 与自建导航层同帧双重移动。已 `sendNavigationEvents = false`。
13. **HUD 镜像框点击热区（`MirrorPanel`）是纯鼠标交互**
    → 保持 `NavOff`：局内是「无焦点屏幕」，遥控器不该把焦点给 HUD。
14. **`UiTexts.BootFailureInfo` 的解决建议几乎每条都以「先用方向键玩」兜底**
    → 全部改写成遥控器可执行的下一步。

---

## 8. 必须上真机才能确认（未验证项）

1. **遥控器实际键码路径**：本次只在源码层同时接了「手柄轴」与「方向键码」两条路，未在目标电视上确认走哪条、
   OK / Back 是否分别落在 `Submit`（joystick button 0）与 `Cancel`（joystick button 1）。
   真机验证办法：看首次按键时 `[UI] D-pad 输入来自轴 / 方向键码`、`[UI] OK 输入已收到`、`[UI] Back 输入已收到` 三条日志。
   若某机型 D-pad 既不进食体轴也不报方向键码（少见的私有键码），需要在 `UiNav.ReadDirectionCode` 里补键码。
2. **焦点高亮在电视上的可读性**：目前是「亮青绿 Outline（按钮 4px / 小控件 3px）+ 按钮放大 1.025 / 开关 1.16 / 滑条手柄 1.5 + 手柄换 Lime」，
   3 米外是否一眼可见、以及是否破坏原有配色，必须真机看（参数集中在 `UiNav` 顶部常量，方便调）。
3. **D-pad 重复速率手感**：`0.45s` 首次延迟 + `0.12s` 重复是电视 UI 常见值，但不同遥控器的长按判定差异较大，需实测调整。
4. **长按 OK（0.75s）打开设置**的误触率：遥控器 OK 键偏软时可能需要加长到 0.9~1.0s。
5. **鼠标 / 触摸回退**：`sendNavigationEvents = false` 后鼠标点击已验证逻辑上不受影响（pointer 事件不走导航开关），
   但「鼠标点非导航控件时焦点被拉回默认项」这种混用手感需要人工确认。

## 9. 已知设计限制（代码层面）

- **结算页没有「回标题」路径**：`BootFlow` 状态机没有 `Finished → Idle` 的转移，所以 Back 在结算页（演出已结束）不做事，
  唯一出口是 OK = 再来一局。要加「回标题」得改 Boot 状态机（本次不动，避免超出 UI/Boot 语义收敛的范围）。
- **关闭「比赛模式」弹层后焦点回到设置列表顶部**（默认焦点 = 第一条滑条），不是回到刚才的「比赛模式」行；
  这是「换屏幕回默认焦点」规则的直接结果（只有回到**同一**屏幕才保留原焦点）。
- **长按 OK 只在局内（无焦点屏幕）生效**：暂停页用「设置」按钮代替长按，避免「按住 OK = 一直提交」与长按菜单打架。
- **标题页 Back 不退出应用**：只收起说明 / 给一行提示；Android TV 上「Back 退出」容易误触，交由系统 Home 键处理。
- **`Input/PoseSourceRouter` 仍然留在工程里**（`Input/` 不在可改范围），产品路径已不引用它；
  它是「自动落键盘」这条旧设计的残留，后续清理时应删除或改成 SDK-only。
