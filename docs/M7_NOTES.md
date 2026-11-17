# Boot 集成交付说明（M7 · Boot）

> 对应任务：让空场景工程第一次真正跑起来 —— `GameBootstrap` 入口、主循环帧序、启动六步接线、键盘兜底、结算与跳过、`PoseLog` 每槽位独立目录。
> 代码位置：`Assets/Scripts/Boot/`（4 个新文件，此前是空目录）
> 契约真值：`docs/TECH_DESIGN.md` §4.4 帧序 / §4.5 暂停 / §7 冻结接口 / §8.6 M7 交付物；`docs/PRESENTATION_NOTES.md` §9；`docs/UI_NOTES.md` §6；`docs/WORLD_NOTES.md` §3.4；`docs/HANDOFF.md` §6 跨模块缺口 1~6
> 本轮**没有修改** `Config` / `Core` / `Ai` / `Input` / `Presentation` / `UI` 任何一行（用最后修改时间反查：14:20 之后只有 `Boot/*.cs` 是我写的）。

---

## 1. 一句话结论

空场景点 Play：`GameBootstrap`（`[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]`）建常驻宿主 → `GameLoop.Assemble()` 按 **世界 → 表现层 → UI → 输入** 装配 → 每帧严格走 **realDt → dt → 逐槽位采样 → world.Tick → presenter.ConsumeEvents → presenter.RenderFrame → ui.Tick（每帧一次）** → 标题页的 UI 事件由 `BootFlow` 翻译成「摄像头六步 / 键盘兜底 / 取消 / 重试 / 再来一局 / 跳过演出」→ 结算。

没有摄像头也完整可玩：SDK 硬不可用时 `PoseSourceRouter` 2 秒内回落键盘，Boot 自动进键盘模式并开局；标题页「先用方向键玩」也走同一条路径。

---

## 2. 文件清单（4 个，共 1342 行）

| 文件 | 行数 | 职责 |
|---|---:|---|
| `Assets/Scripts/Boot/GameBootstrap.cs` | 58 | 静态入口：`AfterSceneLoad` 钩子 → 常驻宿主（`DontDestroyOnLoad`）→ `GameLoop.Assemble()`；关闭域重载时清静态引用 |
| `Assets/Scripts/Boot/GameLoop.cs` | 285 | MonoBehaviour：装配顺序（世界/表现层/UI/输入）+ 每帧帧序 + fps 估算 + 生命周期与 `Dispose` |
| `Assets/Scripts/Boot/BootFlow.cs` | 876 | 启动 / 对局状态机：UI 事件落地 → 六步 → 待举手 → 开局 → 结算 → 再来一局；输入源（路由器）持有；`PoseLogWorld` 组装 |
| `Assets/Scripts/Boot/PoseLogSlots.cs` | 123 | 每槽位一份 `PoseLog` + **独立落盘子目录**（`…/pose-log/slot0`、`…/pose-log/slot1`），退出时导出 |

命名空间全部是 `PoseSnake.Boot`；依赖方向 `Boot → UI / Presentation / Input / Core / Config`（没有反向引用，符合 TECH_DESIGN §2）。

---

## 3. 装配顺序与生命周期

### 3.1 入口（`GameBootstrap.cs:23`）

```csharp
[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
private static void Launch()
{
    if (_host != null) return;                                     // 已装配
    GameLoop existing = UnityEngine.Object.FindObjectOfType<GameLoop>();
    if (existing != null) { ... existing.Assemble(); return; }     // 场景里已有主循环
    GameObject host = new GameObject(HostName);
    host.hideFlags = HideFlags.DontSave;
    UnityEngine.Object.DontDestroyOnLoad(host);
    GameLoop loop = host.AddComponent<GameLoop>();
    loop.Assemble();                                               // 世界 → 表现层 → UI → 输入
}
```

- 另有 `[RuntimeInitializeOnLoadMethod(SubsystemRegistration)]` 清 `_host`：关闭「域重载」（Enter Play Mode Options）时第二次 Play 仍会装配。
- 不写 `.unity` / `.meta` / 预制体，不需要场景里放任何东西。

### 3.2 装配顺序（`GameLoop.cs:81` → `Build`）

| 序 | 做什么 | 落点 | 关键约束 |
|---:|---|---|---|
| 1 | `new GameWorld(1)`（M2，构造完是 `Ready`） | `GameLoop.cs:86` | 8 条蛇 / 120s，不调 `Start()`（等玩家） |
| 2 | `new ArenaPresenter(world)` → **先 `SetViewport`** → `Build(null, UiKit.MainFont)` → `OnRoundRestart()` | `GameLoop.cs:91`~`97` | 视口在 Build 之前；相机 / 网格 / 粒子由 presenter 自建 |
| 3 | `UiRoot.Create(1)`（M6） | `GameLoop.cs:103` | 必须在 presenter.Build 之后（每帧要回喂视口 / 相机视框）；Canvas / Scaler / EventSystem 由 UI 自建 |
| 4 | `new BootFlow(world, presenter, ui, 1)` + 事件接线 | `GameLoop.cs:106`~`113` | SDK 句柄推迟到「开始游戏」才申请：标题页不开摄像头 |

> Boot **没有**创建 Camera / Canvas / EventSystem，也**没有**碰相机的 `rect` / `orthographicSize`（`Select-String` 实测：`new GameObject` 只有宿主节点一处；无 `orthographicSize` / `.rect =`；"Camera" 只出现在注释里，代码里没有任何相机操作）。

### 3.3 视口只有一份口径

```csharp
// GameLoop.cs:94
UiLayout.LogicalViewport(Screen.width, Screen.height, out logicalW, out logicalH);
_presenter.SetViewport(logicalW, logicalH);
```

- 与 `UiRoot.SyncViewport`（`UiRoot.cs:438`）调用的是**同一个函数**，Boot 不另写公式。
- 没有擅自切到 `UiLayout.CssLikeViewport`（跨模块决策，见 §10-5）。
- `ArenaPresenter.Build` 里「没喂过就用 `Screen.width/height`」的兜底分支因此不会触发。

### 3.4 释放（`GameLoop.cs:215` → `Dispose`）

顺序：**输入源（归还 SDK 骨骼句柄）→ UI → 表现层**；`OnDestroy` 与显式 `Dispose` 都幂等。
另在 `OnApplicationQuit`（`GameLoop.cs:203`）先导出体感日志（失败只 warning，不打断退出）。
UI 事件在 `Dispose` 里先解绑（`UnwireEvents`，`GameLoop.cs:266`），避免销毁过程中回调到已释放对象。

---

## 4. 帧序实现对照（TECH_DESIGN §4.4 + PRESENTATION_NOTES §9.2 + UI_NOTES §6.2 的交集）

| # | 契约 | 实现位置 | 备注 |
|---:|---|---|---|
| 1 | `realDt = min(now - last, 0.05f)` | `GameLoop.cs:133`~`138` | NaN / 负值再兜一层 0；时间源 `Time.unscaledTime` |
| 2 | `dt = paused ? 0 : realDt × presenter.Fx.TimeScale` | `GameLoop.cs:141`~`142` | 顿帧只缩物理 |
| 2b | fps 平滑估算（给日志用） | `GameLoop.cs:144` → `:184` | 瞬时 `1/realDt`，按 `realDt / 0.5s` 一阶低通 |
| 3 | 逐槽位采样姿态（`realDt`） | `GameLoop.cs:150` → `BootFlow.cs:253` | 每个真人槽位一个 `PoseSourceRouter`；暂停时**照样采样**（输入层状态不是世界时间） |
| 3b | 启动六步 / 待举手 → 开局 | `GameLoop.cs:153` → `BootFlow.cs:276` | 必须在 `world.Tick` 之前（`world.Start()` 要当帧生效） |
| 4 | `world.Tick(realDt, dt, signals)` | `GameLoop.cs:164` | 传 `PoseSignal[]`（世界层内部再转 `ControlInput`） |
| 5 | `presenter.ConsumeEvents()` | `GameLoop.cs:167` | 在 Tick 之后、下一次 Tick 之前消费且**只消费一次** |
| 5b | 结算切换（`IsFinished && RoundOver`） | `GameLoop.cs:170` → `BootFlow.cs:287` | 同一帧进结算演出，不冻一帧战场 |
| 6 | `presenter.RenderFrame(realDt, dt)` | `GameLoop.cs:177` | 内部：`fx.Update` → 相机跟随 → 整张 Mesh 重画上传 |
| 7 | `ui.Tick(realDt, world, poses, phase, presenter)` | `GameLoop.cs:180` | **每帧只调一次** |
| 8 | 体感日志采样 | `GameLoop.cs:174` → `BootFlow.cs:310` | 在 `world.Tick` 之后（heading 是本帧结算后的朝向） |

### 4.1 暂停时**不调** `world.Tick`（二选一，选 §4.5）

- **选择**：`paused == true` 时整帧不调 `world.Tick`，只把 `realDt` 继续喂给 `RenderFrame`（飘字 / 震屏 / 闪白继续衰减**但世界时间冻结**）。
- **理由（硬理由，不是口味）**：`GameWorld.TickCore` 的第 4.1 步就是 `roundLeft -= realDt`。只要调用了 `Tick`，哪怕 `dt = 0`，**120 秒倒计时也会在暂停时继续走**，与 GDD「暂停时倒计时冻结」冲突。`UI_NOTES §6.2` 的示例写的是「暂停时 world 照喂 realDt、dt=0」，那份示例与世界层的实现不自洽（`Tick` 没有 `paused` 参数），所以按 `TECH_DESIGN §4.5` / `WORLD_NOTES §3.4` 执行。
- 代码注释就写在 `GameLoop.cs:156`~`161`，改之前先读。

### 4.2 暂停时也**不调** `presenter.ConsumeEvents()`（连带的第二处决定）

- `world.Events` 要到**下一次 Tick** 才 `Clear()`。暂停期间反复调 `ConsumeEvents()` 会把同一批事件（爆点 / 飘字 / 拾取）**重复演一遍**。
- 所以 `ConsumeEvents()` 与 `Tick()` 捆绑在同一个 `if (!paused)` 里：没有新事件时就不消费，语义与「每帧一次」等价。
- `PRESENTATION_NOTES §9.2` 说「重复调用同一帧不会重复触发」——按代码看是**不成立**的（见 §12-2），Boot 不依赖那条说法。

---

## 5. 接线表（UI 事件 → Boot 动作）

> UI 在 `ui.Tick` 末尾抛事件；Boot 只置 flag，**下一帧开始处**（`GameLoop.cs:147` → `BootFlow.cs:200`）统一落地 —— 不在 `ui.Tick` 里反过来改世界 / 重入 presenter。

| UI 事件 | 触发（UI 侧） | Boot 动作 | 落点 |
|---|---|---|---|
| `StartRequested` | 标题页 A / SPACE / ENTER / 开始按钮 | `ui.BeginBoot()` → `ui.SetBootStage(CameraPermission, 0)` → 建 1~2 个 `PoseSourceRouter(Auto)` → 进入六步 | `BootFlow.cs:356` `BeginBoot` |
| `KeyboardRequested` | 标题页「先用方向键玩」/「直接开玩」/ 启动卡片按钮 | 换成键盘路由器 → `world.Start()` → `presenter.OnRoundRestart()` → `ui.EndBoot(false)` → `ui.ShowGame(n)` → `ui.ShowKeyboardFallback(reason)` | `BootFlow.cs:568` `EnterKeyboardMode` |
| `CancelBootRequested` | 启动中「取消启动」/ ESC | 释放路由器 → `ui.EndBoot(false)` → `ui.SetStartLabel(RetryBoot)` → 标题提示 | `BootFlow.cs:591` `CancelBoot` |
| `RetryBootRequested` | 失败卡片「重新尝试」 | 再走一遍六步（`ui.BeginBoot()` 内部由 `BootPanel.Begin()` 重置失败态） | `BootFlow.cs:212`~`221` → `BeginBoot` |
| `PlayerCountChosen(n)` | 标题页人数按钮 / X | `world.ChangePlayerCount(n)` → `presenter.SetPanes(n)` → `ui.SetPlayerCount(n)` → 重建输入数组与日志（仅标题页态允许） | `BootFlow.cs:641` `ApplyPlayerCount` |
| `PauseChanged(bool)` | P / ESC | **不订阅**：UI 的 `Paused` 是权威值，Boot 每帧读（UI_NOTES 表里标的就是「可选」） | `GameLoop.cs:141` |
| `RestartRequested` | 结算页 A / SPACE / 再来一局 | `world.Start()` → `presenter.OnRoundRestart()` → `ui.HideResult()` → `ui.ShowGame(n)` → `Playing` | `BootFlow.cs:608` `RestartRound` |
| `SkipStageRequested` | 结算页 X / 跳过演出 | `presenter.ResultStage.Tick(10f)` → `ui.SetResultSettled(true)` | `BootFlow.cs:627` `SkipStage` |

**键位归属（不重复处理）**：

| 键 | 归谁 | 说明 |
|---|---|---|
| A / X / O / P / ESC / L / SPACE / ENTER | **UI**（`UiRoot.HandleInput`） | Boot 一个键都不读（`Select-String KeyCode/GetKey` 在 Boot 目录为空） |
| 方向键 / WASD / Shift | **输入层**（`KeyboardPoseSource`） | 键盘模式下才生效；P1 单人同时吃 WASD 与方向键，双人 P1=WASD、P2=方向键 |
| 无 | Boot | Boot 只接 UI 事件 |

---

## 6. 启动六步：Tuanjie 上的等价判据（`BootFlow.cs:387`）

Web 原型的 ③④⑤ 是「下载 / 解析识别库 → 编译 WASM → 建 GPU/CPU 模型」，Tuanjie 走 **SDK 原生运行时**，这几步在进程里本来就已经做完。Boot **不伪造等待**，只把每一步映射到可观测的等价判据上（不为 UI 表演加 sleep）；③④⑤ 因此近乎瞬时，①②⑥ 才是真正会耗时的两步 + 一步。

| 步 | UI 文案（`UiTexts.BootStep`，逐字） | Tuanjie 等价判据 | 硬超时 | 失败分类 / detail |
|---|---|---|---|---|
| ① | 正在请求摄像头权限… 系统若弹出提示，请点「允许」 | `router.SdkProviderPresent`（SDK 骨骼 Provider 注册 = 相机 / Adapter 起来了） | `GameConfig.Boot.CameraTimeoutMs` = 20s | `CameraMissing` + SDK `TransportError` |
| ② | 摄像头已连上，正在准备姿态模型（本地包优先，无需外网）… | 收到**第一帧骨架**（`PoseDebug.Reason` ∈ {空, no-pose, one-person, low-shoulder, low-arm, infer-error:*}） | `ModelTimeoutMs` = 70s | `Timeout` + 70s 无帧 |
| ③ | 加载识别库 | 原生库随包（无下载 / 解析）；收到帧即视为可用 | —（一帧） | — |
| ④ | 编译 WASM 运行时 | Tuanjie 无 WASM；原生运行时已在 ①~② 内初始化 | —（一帧） | — |
| ⑤ | 创建姿态模型（GPU 加速 / CPU） | 原生模型随运行时建好，没有 GPU/CPU 两档可切 | —（一帧） | — |
| ⑥ | 初始化姿态识别 | 第一份有效姿态：`PersonCount > 0` 或 `Seen` | `ModelTimeoutMs` = 70s | `Timeout` + 「请站到离镜头 2 米左右」 |

- 每步都会 `ui.SetBootStage(stage, waited)`（`_stageElapsed` 传「已等待 N 秒」），等待 ≥2s 时 UI 自己追加「· 已等待 N 秒」。
- **快速失败**：`PoseSourceRouter` 2 秒探测到 SDK 硬不可用 → 直接自动落键盘（不等满 20 秒），走 `ShowKeyboardFallback`；这条路径让「没有摄像头」的机器点一下就开始玩。
- 失败卡片留在启动层（`Fail` 不调 `EndBoot`，否则卡片会被一起藏掉），此时「重新尝试」= `RetryBootRequested`，「先用方向键玩」= `KeyboardRequested`。

---

## 7. 待举手 → 开局 / 结算 / 跳过 / 再来一局

| 场景 | 判据 | 动作 | 落点 |
|---|---|---|---|
| 待举手（摄像头就绪后） | 每位真人 `PoseDebug.RaiseConfirmed`（举手满 1s） | `world.Start()` → `presenter.OnRoundRestart()` → `Playing` | `BootFlow.cs:509` `TickReady` |
| 兜底开局 | `PoseDebug` 未能举手时，`_readyElapsed ≥ GameConfig.Pose.ForceStartSec`（2.5s，与原型 `main.js:2207` 同口径） | 同上；按「有人/没人被识别」给不同提示 | 同上 |
| 结算 | `world.IsFinished && presenter.RoundOver` | `presenter.EnterResult(world.Result)` + `ui.ShowResult(world.Result)` → `Finished` | `BootFlow.cs:287` `TickResult` |
| 跳过演出 | 结算页 X / 按钮 | `presenter.ResultStage.Tick(10f)` + `ui.SetResultSettled(true)` | `BootFlow.cs:627` |
| 再来一局 | 结算页 A / SPACE / 按钮（`_result.Settled` 后才允许） | `world.Start()` → `OnRoundRestart()` → `HideResult()` → `ShowGame(n)` | `BootFlow.cs:608` |
| 人数切换 | 标题页 1 / 2 人按钮，或 X | 世界重建 + 分屏 + UI + 输入槽位 + 日志目录一起同步 | `BootFlow.cs:641` |

- **暂停时不推进「待举手」计时**（`TickBoot` 收 `paused`）：暂停期间不该因为超时自动发车。
- 结算进入用 `EnterResult`（整屏相机看舞台）+ `ShowResult`（文字 / 成绩牌），两件事同帧完成；`presenter.RoundOver` 是本帧 `ConsumeEvents` 刚置上的，不会多冻一帧战场。

---

## 8. 体感日志：每槽位独立子目录（HANDOFF §6 必做项）

| 项 | 实现 |
|---|---|
| 实例 | 每个真人槽位一个 `PoseLog`（`PoseLogSlots.cs:29`）；双人两份互不影响 |
| 目录 | `Application.persistentDataPath/pose-log/slot0`、`…/slot1`（`PoseLogSlots.cs:105` `EnsureSlotDirectory`，构造时 `Directory.CreateDirectory`） |
| 为什么 | `PoseLog` 的文件名契约是 `pose-snake-log-YYYYMMDD-HHMMSS.json`，**文件名里没有槽位段**；同秒导出只能靠目录区分 |
| 导出 | 退出 / 销毁时 `ExportAll()`（`PoseLogSlots.cs:78`）→ 每槽位 `ExportJson(slotDir)`；空日志跳过；IO 异常只 warning |
| 采样 | `BootFlow.SampleLogs`（`BootFlow.cs:310`）在 `world.Tick` 之后逐槽位 `PoseLog.Sample(debug, world)` |
| `state` | 静态字符串 `"ready"` / `"playing"` / `"finished"`（与 `PoseLog` 的指纹比较口径一致，不每帧 new） |
| `ctrl` | `signal.Seen \|\| signal.Hold`（与原型 `extra.controlUsed` 同口径；键盘帧 `Seen = true`） |
| `heading` | `world.Players[slot].Heading × Mathf.Rad2Deg`（`BootFlow.cs:849`）；拿不到真人 → `NaN` → 导出 `null` |
| `fps` | `GameLoop` 的平滑估算（`GameLoop.cs:184`）；首帧前是 `NaN` → 导出 `null` |
| `score` | `null`（本工程没有积分制，GDD 3.10-II） |

- **一个会话一段日志**：`BootSucceeded` / `EnterKeyboardMode` 时 `StartAll()`，跨局累积（`state` 列区分阶段），退出时一次导出；不在每局重开，避免只玩几局就丢掉前面的数据。
- **UI 的 L 键 / 设置面板导出**仍走 `PoseLog` 默认根目录（Boot 只把 slot0 `BindPoseLog` 给 UI），因此不可能和 `slotN` 子目录撞名；要连它也按槽位分目录，得给 `PoseLog` 加 directory 字段（M4 契约变更，不在本轮）。

---

## 9. 自检结果

### 9.1 离线编译：**0 error / 0 warning**（`tools/offline-compile.ps1`，未改动脚本）

```
sources=82 refs=49 langversion=5 csc=4.8.9221.0 built by: NET481REL1LAST_25H2
csc exit=0 elapsed=0.3s errors=0 warnings=0
artifact …\pose-snack-offline\Assembly-CSharp.dll = 328.5 KB
  references: netstandard 2.1.0.0; UnityEngine.CoreModule; YoudooGame.Skeleton; YoudooGame.Core;
              UnityEngine.TextRenderingModule; UnityEngine.UIModule; UnityEngine.UI;
              UnityEngine.ParticleSystemModule; UnityEngine.InputLegacyModule
```

- 数字对照：装配前 **78** 个 .cs / 产物 313.5 KB → 装配后 **82** 个 / **328.5 KB**（4 个新文件全部参与编译）。
- **「新增文件真的进了编译集」的两条硬证据**（脚本本身不打印文件清单，所以额外验了一次）：
  1. `-KeepRsp` 跑一次，`csc.rsp` 里出现 4 条 Boot 源：
     `Assets\Scripts\Boot\BootFlow.cs` / `GameBootstrap.cs` / `GameLoop.cs` / `PoseLogSlots.cs`，rsp 内 `.cs` 总条数 = **82**；
  2. 另写一个**只引用产物**的探针（`%TEMP%\pose-snack-offline\BootProbe.cs`，不进工程）引用 `Assembly-CSharp.dll` 里的
     `PoseSnake.Boot.GameBootstrap` / `GameLoop` → `exit 0`；再用 `PoseLogSlots`（`internal`）试一次得到 `CS0122`，
     反过来证明这个类型也在产物里（访问性拦住了，不是"类型不存在"）。
- `-langversion:5` 通过：没有字符串插值 / `?.` / `nameof` / 表达式体成员 / `out var` / 元组（C# 6+ 一处都没有）。
- 编码：4 个新文件都是 **UTF-8 无 BOM、LF**，与 `Core/GameWorld.cs`、`Input/PoseLog.cs`、`Presentation/ArenaPresenter.cs` 一致（`UI/UiRoot.cs` 等少数老文件带 BOM，工程里两种都有，编译都正常）。

### 9.2 静态检查（TECH_DESIGN §9.3 / §9.4 / §9.5，只看 Boot 目录）

| 检查 | 结果 |
|---|---|
| 禁止的随机（`UnityEngine.Random` / `System.Random` / `new Random(`） | 0 命中 |
| 半径推导（`22f` / `2.05f` / `1.12f` / `SnakeRadius`） | 0 命中（Boot 不算半径） |
| `namespace` | 4 个文件都是 `PoseSnake.Boot` |
| 反向依赖（Config/Core 引用 Boot） | 无（Boot 只被自己引用） |
| 建 Camera / Canvas / EventSystem、改相机 `rect` / `orthographicSize` | 0 命中 |
| 读界面键（`KeyCode` / `GetKey`） | 0 命中（不与 UI 双触发） |
| 视口公式 | 只有 `UiLayout.LogicalViewport` 一处调用 |

### 9.3 本轮**没有**做的验证（必须在真机 / 编辑器补）

- **没有进编辑器 Play**：本会话 shell 起不了 GUI 进程（HANDOFF §5 第二道关 + §7），所以「点 Play 真的出画面」只有静态自洽 + 契约对照，没有实拍。
- **没有真机**：SDK 相机 / 双人同时识别 / 镜像方向 / 权限被拒的分类，全部沿用 M4 的待确认清单。
- **没有跑断言**：M7 是集成层，所有行为都跨 `GameWorld` / `ArenaPresenter` / `UiRoot` 三个具体类型，没有可注入的桩边界；本轮的"自证"是编译关 + 契约逐条对照 + 静态检查（§9.1~9.2）。

---

## 10. 已知未做 / 做不了（知情清单）

| # | 项 | 现状 / 原因 | 影响 | 建议 |
|---:|---|---|---|---|
| 1 | **结算头像纹理无读回通路** | `SdkPoseSource` 不暴露相机 `Texture`，UI 只有 `SetCameraTexture`（镜像框用）没有 `SetPlayerAvatar`；从 SDK 纹理裁头需要 `Texture2D.ReadPixels` / `RenderTexture`，M6 没实现，Boot 拿不到纹理，也就无从注入 | 结算页「自己那一格」没有摄像头头像（截图里有） | M4 暴露相机纹理 → M6 加 `SetPlayerAvatar(i, tex)` → Boot 注入；或 SDK 直接给现成头像 |
| 2 | **`GameConfig.Round.Mode` 是 `const "timed"`** | `RoundClock` 构造时读常量；设置里的「无尽练习」只改 UI 选择，无法改世界层（要改 Config + 重编译） | 无尽练习不生效（UI 已如实提示） | 把 `Mode` 改成可写配置 + `RoundClock` 每局读；属 Config/World 变更，不在 Boot 权限内 |
| 3 | **`ResultStage` 没有 `Skip()`** | 按 UI_NOTES §6.4 的授权接线：`Tick(10f)` 把 `elapsed` 推过 0.45 + 4.6s 让 `Done` 立刻为真 | 跳过可用；副作用是 `Elapsed` 跳到 10s（对"跳过"语义正确）。**没有改 Presentation** | M5 补一行 `public void Skip() { _elapsed = EnterSec + GrowSec; }` 后，Boot 把 `Tick(10f)` 换成 `Skip()`（一处调用） |
| 4 | **结果列坐标未暴露** | `ResultStage` 只公开 `CollectHeights`（8 列最终高度），没有列世界 x / 顶端 y / 突破时刻，也没有 `BrokeScreen` | UI 无法精确贴「★1 名 · 16 节」、刻度数字、「突破屏幕！」金色横幅（UI_NOTES §7-7/7-8 已记） | M5 暴露 `ColumnWorldX(i)` / `ColumnTopY(i)` / `CurrentGrow` / `BrokeScreen` |
| 5 | **竖屏视口口径待拍板** | Boot 严格用 `UiLayout.LogicalViewport`（任务硬约束 + 与 UiRoot 同一函数）。1080×2340 竖屏得到 **1920×4160**（短边 1920 → 按 GDD 仍判桌面档）；`UiLayout.CssLikeViewport(px, dpi)` 才会进手机档 | 竖屏真机视野过大（角色偏小） | **跨模块决策**：要改的话得同时改 `UiRoot.SyncViewport` 与 Boot 的首次 `SetViewport`（两处必须同源），并且要产品确认 1080×2340 的目标观感 |
| 6 | 启动 ③④⑤ 在 Tuanjie 上近乎瞬时 | SDK 原生运行时 / 原生模型 / 无 WASM；判据见 §6，**不伪造等待** | 六步清单会「跳步」走完（①/② 才有等待） | 如果产品要求"看得见六步"，只能加人为延时（不建议）；本实现选择诚实 |
| 7 | SDK 硬不可用判定窗口 = 2s | `PoseSourceRouter.DefaultProbeSec`（M4 的默认值，Boot 没有覆盖）；首启慢于 2 秒的设备会被判硬不可用并自动落键盘 | 极慢启动的机器会错过体感 | 需要的话给 `PoseSourceRouter` 构造传更大的 `probeSec`（Boot 侧一行），代价是无摄像头时等得更久 |
| 8 | 启动失败分类只有 `CameraMissing` / `Timeout` | 没接平台相机权限 API：**权限被拒**（该报 `CameraDenied`）与**没设备**（`CameraMissing`）在 SDK 层不可区分；`CameraBusy` 也同理 | 失败卡片的原因文案可能不够精确（但给的建议都指向「先用方向键玩」） | 接平台权限 API / SDK 暴露错误码后再细分 |
| 9 | 体感日志只在退出 / 销毁时导出 | 一个会话一段、跨局累积；30000 条（20Hz ≈ 25 分钟）后按 M4 设计截断（一次丢 500） | 进程被杀（强杀 / 崩溃）会丢整段日志 | 需要的话在「结算」时也导出一次（会增加一次写盘抖动）；或做增量落盘 |
| 10 | 结算页「举手重开」未接 | 原型用 `raiseEdge` 重开；本轮 SPACE / ENTER / A 归 UI（`Settled` 后抛 `RestartRequested`），Boot 不重复处理这些键 | 结算页只能按键 / 点按钮重开，不能举手重开 | 要接的话：Boot 在 `Finished` 态读 `PoseDebug.RaiseConfirmed` 的边沿 + 0.8s 冷却，且 UI 必须同步让出 SPACE（会与 UI_NOTES §8-14 冲突） |
| 11 | 无音频 | TECH_DESIGN R3：本构建没有音频 | 最后 10 秒 `LastCall` 只有 UI toast，没有提示音（UI_NOTES §7-13 已记） | 等音频接入 |
| 12 | 设置 / 人数不持久化 | `TuningStore` / `PoseSettingsStore` 只活在进程内；Boot 没订阅 `SettingsPanel.Changed` 写 PlayerPrefs；人数每次启动是 1 | 重启回到默认值（与 UI_NOTES §8-7 一致，避免和规则层抢存档键） | 定好存档键归属后 Boot 再补（`SettingsPanel.Changed` 事件现成） |
| 13 | 没有「回标题页」出口 | 结算只有「再来一局」；对局中只能暂停，不能退回标题（原型也没有） | 想换人数只能重启进程 | 需要就加一个暂停层按钮 → `ui.ShowTitle(n)` + 释放输入源 |
| 14 | 切「新输入系统」会同时打掉键盘兜底与 UGUI 点击 | 工程没有 `ProjectSettings.asset`，Unity 默认 = 旧输入管理器（`KeyboardPoseSource` 的探测也证实可用）；若改成 Input System Package：`StandaloneInputModule` 与 `UnityEngine.Input` 全失效（M4 会降级成"无输入"而不是崩） | 当前可用；改输入后端会立刻失去键鼠兜底 | 真要切新输入系统，需要 M4 换输入后端 + M6 换 `InputSystemUIInputModule` |
| 15 | 两份 `PoseLog` 常驻内存 | 按 `GameConfig.PoseLog.MaxRecords = 30000` 预分配（每份数 MB）；双人两份 | 低内存设备占一点常驻内存 | 内存紧张就调小 `MaxRecords`（M4 配置） |
| 16 | 目标帧率 / 垂直同步未设置 | 保持引擎默认（`Application.targetFrameRate` / `vSyncCount` 没动） | 低帧率设备上 `realDt` 被钳到 0.05 会表现为"慢动作"（4.1 的既定取舍） | 产品定目标帧率后 Boot 设一次即可 |
| 17 | `ui.SetAssetProgress` 未使用 | 不伪造「正在准备体感资源 %」进度；烘焙素材由 `ArenaPresenter.Build` 内部的 `BakedArtSource.InstallIfAvailable()` 注册 | 标题页没有资源预取进度条 | 真做异步预取时再接 |
| 18 | 暂停时体感日志仍继续采样 | 暂停冻结的是世界时间，不是输入层时钟（`PoseLog` 用 `Stopwatch` 真实时间） | 日志里会有 `state=playing` + 蛇不动的帧 | 需要的话暂停时把 `log.Enabled` 置 false |

### UI_NOTES §7 里「归 Boot / 归表现层」的遗留项（本轮未做，明确记录）

- 结算头像（§10-1）、蛇头顶标 / 刻度数字 / 突破横幅（§10-4）、竖屏口径（§10-5）。
- 局内中央提示（「举手 1 秒开始」「复活中 2.4s」）与四角取景框 / 暗角 / 顶部光带：UI_NOTES 归为"战场带/装饰"，Boot 没有新增 UI 层（约束：只加 Boot 目录文件，不加 UI 元素）。
- 小地图食物点、速度读数、静音按钮：分别需要 `HudModel` 新字段 / 音频，都不在 Boot 权限内。

---

## 11. 进编辑器后的 5 分钟人工清单（M7 部分）

1. 空场景点 Play：Console 依次出现 `[Boot] 世界已建` / `[Boot] 表现层已建：逻辑视口 …` / `[UI] 中文字体：…` / `[Boot] 装配完成`，**没有红字**。
2. 标题页出现（体感贪吃蛇 + 人数按钮 + 开始游戏）；按 **X** 切 2 人 → HUD / 分屏 / 日志目录同步（Console 有 `[Boot] 人数切换为 2`）。
3. 点「**先用方向键玩**」→ 立刻进对局（HUD 状态点「键盘模式」金字）；WASD / 方向键能动、Shift 加速、P 暂停、O 设置、L 导出日志（默认根目录）。
4. 再回标题（重启 Play）点「开始游戏」：没有 SDK 的机器会看到启动卡片（SDK 构造直接抛错时只闪一两帧；SDK 句柄在手但没有 Provider 时约 2 秒）→ 自动落键盘并开局，HUD 底部弹「未检测到摄像头 / SDK 骨骼…」。
5. 有摄像头 / 有 SDK 的机器：①→② 有等待、③④⑤ 快速 √、⑥ 等识别到人 → 进「摄像头已连上」待举手；举单手 1 秒立刻开局（不举则 2.5 秒自动开局，HUD 有提示）。
6. 跑满 120 秒 → 结算：8 列蛇柱起来 + 成绩牌；按 **X** 跳过演出（蛇柱立刻长完、「再来一局」可点）；按 **A / SPACE** 再来一局。
7. 退出 Play（或退出 Player）：在 `Application.persistentDataPath/pose-log/slot0`（双人还有 `slot1`）看到 `pose-snake-log-*.json`，Console 有 `[Boot] 体感日志 slot0 → …`。
8. 暂停时按 30 秒再继续：剩余时间**没有**变化（这是 §4.1 的选择在起作用）；恢复后蛇继续动。

---

## 12. 本轮发现的「文档 / 代码不一致」（以代码为准，逐条记录）

| # | 文档说法 | 代码事实 | 处理 |
|---:|---|---|---|
| 1 | `UI_NOTES §6.2` 示例：暂停时也调 `world.Tick(realDt, dt)`（dt=0） | `GameWorld.TickCore` 第 4.1 步 `roundLeft -= realDt`，暂停调它 = 倒计时继续走；`WorldState` 没有 paused 概念 | **按 TECH_DESIGN §4.5 / WORLD_NOTES §3.4：暂停整帧不 Tick**（§4.1） |
| 2 | `PRESENTATION_NOTES §9.2`：「重复调用 `ConsumeEvents()` 同一帧不会重复触发出血（事件表每帧清空）」 | 事件表是**下一次 Tick 时**才 `Clear()`；同一帧调两次会把同一批事件演两遍 | Boot 保证每帧只调一次，且暂停时不调（§4.2） |
| 3 | 任务书：「`HeadingDeg` … heading 取该槽位 `PoseDebug` 的角度」 | `PoseLog` 的 `heading` 列语义是**蛇头朝向**，`diff = \|angleGap(angle, heading)\|`；若取 `PoseDebug.AngleDeg`（那已经是 `angle` 列），`diff` 恒为 0，分析价值归零 | 按列语义实现：`ISnake.Heading × Rad2Deg`（§8） |
| 4 | `TECH_DESIGN §8.6` 文件名叫 `Boot/Boot.cs` | 交付物要求 `GameBootstrap.cs` | 按交付物命名，职责含 `[RuntimeInitializeOnLoadMethod]` 入口 + 宿主 |
| 5 | 原型 `config.js:513-519` 注释：`forceStartSec 2.5s` 是「一个人都没识别到时才放行」，`raiseWaitMaxSec 8s` 是「人在画面里举不了手」的兜底 | `main.js:2207` 的 `waitedTooLong` **没有** `!seen` 条件，2.5s 一到无条件开局 → 8s 分支实际是死代码 | 按**代码**实现 2.5s 无条件兜底（§7）；未实现 8s 分支，并在 §10-10 等条目里记了相关取舍 |
| 6 | `POSE_INTEGRATION §7-7`：`ForceStartSec 2.5s` / `RaiseWaitMaxSec 8s` 的兜底计时「属 Boot/UI 的开局状态机」（M4 不实现） | 已接：2.5s 分支在 `TickReady`；8s 分支按原型代码是死码（见 #5） | 部分实现，差异记录在 §7 / §12-5 |
| 7 | `UI_NOTES §6.3`：重试「先 `ui.ClearBootFailure`，由 `BeginBoot` 内部完成」 | `UiRoot.BeginBoot()` 里没有 `ClearBootFailure` 调用；实际是 `BootPanel.Begin()` 自己重置 `_failed` 与失败卡片（行为等价） | Boot 只调 `ui.BeginBoot()`，不额外调 `ClearBootFailure`（`UiRoot` 也没把它公开） |
| 8 | `HANDOFF §2` 写「`Assets/Scripts` 下 **77** 个 .cs」（UI_NOTES 交付说明写 78）；`HANDOFF §10` 又写 UI「21 个 .cs」 | 实测 **78**（M5/M6 交付后，UI 目录 22 个）；本轮后 **82** | 以实测为准 |
| 9 | `PRESENTATION_NOTES §9.1` / `UI_NOTES §6.1` 手写 `uiScale = Mathf.Min(Screen.width/1920f, Screen.height/1080f)` | 同一公式在 `UiLayout.UiScale` 已有一份 | Boot 只调 `UiLayout.LogicalViewport`（不复制第二份公式） |
| 10 | `UI_NOTES §8-18`：`CssLikeViewport` 只是"另给一份"，没有替 Boot 切换 | `CssLikeViewport` 当前**零调用**（`Select-String` 确认） | Boot 保持 `LogicalViewport`，切换留给拍板（§10-5） |
| 11 | `UiTexts.BootTimeout`（20/70/20/30/25/70s）注释写「与 GameConfig.Boot 同值」 | 值确实相同，但**没有调用者**；Boot 只读 `GameConfig.Boot`（避免两份真值） | 记录备查：改超时只改 `GameConfig.Boot` |
| 12 | `UI_NOTES §6.2` 说 `poses` 允许 null / 长度不足 | Boot 的 `poses` 长度**恒等于真人数量**（切换人数时重建数组）；`HudModel` 按 `poses.Length` 判断 2P 是否有数据 | 不做"长度不足"路径，避免 2P 槽位残留上一局诊断 |

---

## 13. 一句话交接

Boot 只做三件事：**按序装配、按契约排帧、把 UI 事件翻译成世界动作**；它不读键、不算视口、不碰相机、不消费世界事件、不计算任何玩法数值。真正需要 M5/M4 补的三个口子（`ResultStage.Skip` / 结果列坐标 / 相机头像纹理）都已记录在 §10，等模块 owner 决定。
