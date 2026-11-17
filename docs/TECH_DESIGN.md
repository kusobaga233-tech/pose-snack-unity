# 《百变贪吃蛇》Tuanjie 重制 · 技术方案与接口契约

> 版本 261113 · 作者：技术负责人（Tech Lead）· 状态：**接口已冻结，后续 6 个模块据此实现**
>
> 真值来源（冲突时的优先级由高到低）：
> 1. `docs/GDD.md`（= `.lark/verify.md`，策划规则真值）
> 2. `pose-snake/js/*.js`（行为真值）
> 3. 本文档（工程口径与接口）
>
> 凡本文档与 GDD 冲突，以 GDD 为准并回写本文档；凡 GDD 与源码冲突，以 GDD 为准（GDD 第 10 节已声明）。

---

## 1. 工程骨架

### 1.1 目标环境

| 项 | 值 |
|-|-|
| 引擎 | Tuanjie 2022.3.61t9（Unity 2022.3 血统，C# 9 / .NET Standard 2.1） |
| 渲染 | 内置渲染管线（Built-in）。**不使用** URP / HDRP |
| UI | `UnityEngine.UI`（com.unity.ugui）。**不使用** TextMeshPro |
| 资源 | 全运行时构建：无场景内容、无预制体、无美术资源依赖 |
| 命名空间 | 统一 `PoseSnake.*` |

### 1.2 目录与文件归属

```
pose-snack-unity/
├─ ProjectSettings/ProjectVersion.txt      # 三行，精确内容见 1.3
├─ Packages/manifest.json                  # 只有 com.unity.ugui + 内置 modules
├─ Assets/
│  ├─ Scenes/                              # 空目录：不手写 .unity YAML（见 1.4）
│  └─ Scripts/
│     ├─ Config/  GameConfig.cs            # config.js 的 CONFIG（世界/视图/启动/相机/蛇/减速/转向/食物/道具/单局/玩家/碰撞/体感/日志/特效）
│     │           AiConfig.cs              # CONFIG.ai（难度/压迫/围猎/生存/领跑/避让/防绕圈/自撞宽容/风格/蛇头池）
│     │           Tuning.cs                # Tuning 结构 + TuningStore + TuningRules（运行时可变项与推导函数）
│     ├─ Core/    Contracts.cs             # 冻结契约：PoseSignal / IPoseSource / ControlInput / PowerupType / ISnake / FxLevel
│     │           DeterministicRng.cs      # xorshift32 单流 + 三条流的统一入口 RngStreams
│     │           MathUtil.cs              # utils.js 的 C# 版（Clamp/NormAngle/Dist2/颜色…）
│     │           Snake.cs                 # M1：ISnake 的唯一实现
│     │           GameWorld.cs 等          # M2：世界规则（见 8.2）
│     ├─ Ai/                               # M3：Brain 与决策辅助
│     ├─ Input/                            # M4：IPoseSource 实现（摄像头 / 键盘兜底 / 日志）
│     ├─ Presentation/                     # M5：渲染、特效、镜头、结算演出
│     ├─ UI/                               # M6：HUD / 标题 / 设置 / 小地图 / 飘字
│     └─ Boot/                             # M6：全运行时构建入口与主循环
└─ docs/
   ├─ GDD.md                               # 规则真值（= .lark/verify.md 的副本，所有模块读这一份）
   └─ TECH_DESIGN.md                       # 本文件
```

### 1.3 ProjectVersion.txt（首三行必须逐字节一致）

```
m_EditorVersion: 2022.3.61t9
m_EditorVersionWithRevision: 2022.3.61t9 (2e9db1b79d2d)
m_TuanjieEditorVersion: 1.6.8
```

要点：三行，LF 换行，无 BOM，不追加任何内容。这三行决定 Hub 用哪个编辑器打开；写错会静默升级工程并写坏 `ProjectSettings`。

### 1.4 Packages/manifest.json

- 依赖只有两类：`com.unity.ugui`（1.0.0，随编辑器分发的内置包）+ `com.unity.modules.*`（内置模块，随编辑器分发）。
- **禁止**引入需要联网拉取的包：URP/HDRP（`com.unity.render-pipelines.*`）、TextMeshPro（`com.unity.textmeshpro`）、InputSystem（`com.unity.inputsystem`）、Cinemachine、Barracuda/Sentis、Test Framework 等。
- 内置模块全保留（全部在安装目录里，不联网）。后续要裁体积可以按模块删除，删完必须重新走 9.2 的禁包检查。
- 不写 `packages-lock.json`：首次打开由编辑器生成并入库。

### 1.5 为什么不写 .unity / .meta

- 场景 YAML 与 GUID 手写几乎必然与编辑器版本对不上（`m_ObjectHideFlags`、序列化版本、组件引用），一次错就整场景打不开。
- 本工程走**全运行时构建**：`Boot/Boot.cs` 用 `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]` 起一个 `DontDestroyOnLoad` 的根节点，代码创建 Camera / Canvas / EventSystem / 世界 / 表现层。空场景（甚至任意当前场景）点 Play 就能跑，不依赖任何场景内容。
- 首次打开工程后编辑器会为所有资源生成 `.meta`：**必须入库**（`.gitignore` 不要忽略 `*.meta`）。
- 要出安装包时，由人在编辑器里 `File > New Scene` 存一个空场景并加入 Scenes In Build（一次性人工操作，不是手写 YAML）。

---

## 2. 命名空间与依赖方向

| 命名空间 | 所在目录 | 允许依赖 |
|-|-|-|
| `PoseSnake.Config` | Assets/Scripts/Config | UnityEngine 基础类型 |
| `PoseSnake.Core` | Assets/Scripts/Core | Config |
| `PoseSnake.Ai` | Assets/Scripts/Ai | Core、Config |
| `PoseSnake.Input` | Assets/Scripts/Input | Core、Config |
| `PoseSnake.Presentation` | Assets/Scripts/Presentation | Core、Config（世界只读） |
| `PoseSnake.UI` | Assets/Scripts/UI | Core、Config、UnityEngine.UI |
| `PoseSnake.Boot` | Assets/Scripts/Boot | 全部 |

硬规则：

- 依赖只能向下（Boot → UI/Presentation → Ai/Input → Core → Config），**禁止反向引用**，尤其禁止 Core 引用 Presentation/UI。
- 不使用 asmdef（全部编进 `Assembly-CSharp`），保证"拉下来就能编译"，不引入程序集引用配置。要拆 asmdef 必须一次性统一做，且 UI 侧要显式引用 `UnityEngine.UI`。
- 一个文件一个 public 类型（`GameConfig` / `Tuning` 相关的 partial 拆分除外，见 2.1）。

### 2.1 Config 的 partial 拆分

`GameConfig` 是 `public static partial class`，拆成 `GameConfig.cs`（世界→特效）与 `AiConfig.cs`（CONFIG.ai）。拆分只为阅读方便，**类型名与访问方式不变**：`GameConfig.Ai.Difficulty.Level`。

---

## 3. 坐标系与单位

### 3.1 世界口径（照搬 Web 版，不换算）

| 项 | 值 |
|-|-|
| 1 世界单位 | 1 像素 |
| 世界尺寸 | 4800 × 2700（= `World.Width` × `World.Height`，由 1600×900 × 3×3 推导） |
| 单屏 | 1600 × 900 世界单位（16:9 桌面基准） |
| 像素密度 | 由相机决定，与 UI 无关（UI 用 CanvasScaler 的参考分辨率） |

### 3.2 轴向（关键约定，必须全员一致）

- **模拟坐标 = Web 画布坐标：y 轴向下，x 轴向右。**
- 角度：`0` = 指向 +x（右）；**正角 = 屏幕上的顺时针**（因为 y 向下）。`Mathf.Atan2(dy, dx)` 的结果可直接使用。
- 全部配置数值、AI 数学、体感角度都在这个口径下，**不允许**在任何模拟层里自行翻 y，否则 `config.js` 的所有角度常量（Hunt.CutIn、SelfAvoid.EscapeTurn、AntiOsc 的 180° 判据等）全部失效。
- y 翻转只发生在表现层，且只允许一处：

```csharp
// Presentation/SimSpace.cs（M5 提供，其他模块不得再写第二份）
public static Vector3 ToWorld(Vector2 sim)      { return new Vector3(sim.x, -sim.y, 0f); }
public static float   ToUnityRotationDeg(float headingRad) { return -headingRad * Mathf.Rad2Deg; }
```
  推导：模拟方向 `(cosθ, sinθ)` 翻到 Unity 后是 `(cosθ, -sinθ)`，即绕 z 轴 `-θ`。

### 3.3 相机与可见跨度

- 相机固定正朝向（不旋转战场），只平移；`orthographic = true`。
- 可见高度 / 宽度按 `GameConfig.View` 的"短边决定跨度"规则计算（桌面短边 900，手机短边 640，按 `PhoneAnchorCss` 等比、夹在 `PhoneSpanMin`~`PhoneSpanMax`，双人再乘 `SplitSpanBoost`，高度上限 `MaxViewH`）。具体实现属 M5，但数值只能读 `View` 组。
- `orthographicSize = 可见高度 / 2`（单位就是世界单位，不要再乘像素比）。

### 3.4 z 排序约定（避免各模块抢层）

| 层 | z |
|-|-|
| 背景渐变 / 光斑 / 点阵 | 100 |
| 世界边界墙 | 60 |
| 食物 / 道具 | 40 |
| 蛇身 / 蛇头 | 20 |
| 世界内飘字 | 10 |
| 特效粒子 / 冲击波 | 0 |
| UI（独立 Canvas，不受 z 影响） | — |

---

## 4. 时间口径（dt vs realDt）

### 4.1 定义

| 符号 | 定义 | 用途 |
|-|-|-|
| `realDt` | 真实帧间隔，钳在 `[0, 0.05]`（切标签页回来不许瞬移） | 一切"对玩家的承诺时长" |
| `fxTimeScale` | 顿帧时 `0.12`，否则 `1`（`FxLevel` 的 `HitStop` 期间） | 只缩放物理 |
| `dt` | `paused ? 0 : realDt × fxTimeScale` | 一切位置积分 |

### 4.2 必须用 realDt 的（写错就是"承诺时长变卦"）

单局 120 秒倒计时、死亡复活倒计时、静止保护期、无敌时长、道具剩余时长、食物补充冷却（`Food.SpawnCooldownSec`）、道具补充倒计时（`Powerups.SpawnSec`）、体感输入内部计时（举手 1 秒、丢失保持 1000ms）、相机跟随平滑、结算演出计时（0.45s / 4.6s）、HUD 倒计时显示。

### 4.3 必须用 dt 的

蛇的转向 / 前进 / 身体跟随链 / 摆动相位、磁铁吸附食物、碰撞判定（在运动之后）、粒子与冲击波、震屏衰减的位移表现。

> 判定口径：**只要这个量会"冻结时间"或"顿帧"影响玩家的预期，就用 realDt；只要它改变世界里的位置，就用 dt。**
>
> 与原型的一处有意差异：原型里 `freezeUntil / immuneUntil` 用 `performance.now()` 墙钟，暂停时也会走；本工程按 GDD「暂停时倒计时冻结」统一改成 realDt 累减（`ISnake.TickRealTime`）。这条差异必须保留，不要再改回墙钟。

### 4.4 帧序（M6 主循环，M2 世界层内部顺序）

```
每帧：
1. realDt = min(now - last, 0.05)
2. dt     = paused ? 0 : realDt * fxTimeScale
3. poseSource.Sample(realDt) × 玩家数            // 输入（realDt）
4. world.Tick(realDt, dt, controls)：
   4.1 单局倒计时 roundLeft -= realDt（<=0 立刻结算并 return）
   4.2 time += dt；重建危险点表（身体采样，步长 2）
   4.3 每条蛇 TickRealTime(realDt)               // 静止/无敌/复活/增益
   4.4 玩家：存活→Update(dt, control, tuning)；死亡→复活倒计时
   4.5 AI：死亡→复活倒计时；存活→Brain.Think() → Update(dt, control, tuning)
   4.6 碰撞裁决（墙 → 自撞 → 头撞头 → 撞别人躯干）
   4.7 磁铁吸附(dt) → 拾取道具 → 吃食物 → 补食物(realDt) → 补道具(realDt)
   4.8 相机注视点 = 玩家蛇头（死亡停在原地，复活瞬移）
   4.9 本帧统计（PeakLength / 历史最长）
5. fx.Update(dt, realDt)        // 顿帧计时、闪白、震屏用 realDt 衰减
6. cameraRig.Update(realDt)     // 跟随用 realDt，与原型 updateCamera(realDt) 一致
7. resultStage.Update(realDt)   // 演出只在结算态推进
8. hud.Render()
```

顺序不能改的两处：**碰撞在运动之后**（否则穿墙一帧）；**磁铁 → 拾取 → 吃食**（被吸到嘴边的食物当帧就能吃到）。

### 4.5 暂停

- 不用 `Time.timeScale = 0`：暂停 = 主循环传 `dt = 0`，仍传真实 `realDt` 给表现层做 UI 动画。
- 暂停时**不调用** `world.Tick`，于是所有真实时间计时（含 120 秒）自然冻结 —— 这就是 realDt 累减而不是墙钟的原因。

---

## 5. 随机流隔离

### 5.1 三条独立 xorshift32 流（`PoseSnake.Core.RngStreams`）

| 流 | 种子 | 谁用 | 谁绝对不能用 |
|-|-|-|-|
| `RngStreams.Food` | `0x2545F491`（固定） | 食物位置、金果判定、食物颜色/表情、死亡散落 | 道具、AI 风格、粒子 |
| `RngStreams.Powerup` | `0x9E3779B9`（= 原型 `powerupRnd`） | 道具位置、类型、图标种子 | 食物、单局洗牌 |
| `RngStreams.Round` | `0x51ED270B ^ (roundIndex × 2654435761)`（= 原型公式） | AI 风格洗牌、NPC 蛇头造型洗牌、出生点/朝向、每局变量 | 每帧刷新的东西 |

### 5.2 硬规则

1. **禁止** `UnityEngine.Random`、`System.Random`、`Guid.NewGuid()`、`DateTime.Now` 参与玩法。
2. 需要随机就给对应模块注入 `DeterministicRng`，不允许在模块内部 new 一个私有流（会绕过 5.1 的隔离）。
3. 粒子 / 表现层的随机同样走 `RngStreams`（建议用 `Food` 流的独立子流或表现层自持一条基于同种子的流，但**不得**影响上面三条流的消耗序列）。
4. 新增一次随机消耗 = 让所有既有统计基线分叉。改动前先在对内说明里登记"哪个流、每帧几次"。
5. 复现入口：`RngStreams.Reset(baseSeed, roundIndex)`；`baseSeed = 0` 表示用各流内置默认种子。录像 / 回放要同时保存三条流的 `State`（`RestoreState`）。
6. 已知差异：原型食物用 `Math.random()`，本工程改为固定种子的第三条流。**这是有意的**：可复现优先于与原型逐位一致；道具 / 单局流的种子与算法与原型一致。

---

## 6. 判定半径统一

### 6.1 唯一真相源

```csharp
public static float GameConfig.SnakeRadius(int segments);              // 读 TuningStore.Current.GirthMax
public static float GameConfig.SnakeRadius(int segments, float girthMax); // 纯函数重载，离线统计/测试用
public static float GameConfig.SnakeHeadRadius(int segments);          // = SnakeRadius(segments) × 1.12
```

- 曲线：`R = 22 × (1 + (clamp(girthMax,1,2) - 1) × t^curve)`，`t = clamp((segments - 16) / (120 - 16), 0, 1)`。
- 校验值（已实测）：`R(16)=22`、`R(60)=31.3077`、`R(120)=44`、`R(200)=44`、`Head(16)=24.64`。
- **禁止**在别的文件里出现 `22f`、`* 2.05f` 之外的半径推导，或自己实现一遍 girth 曲线。M2/M3/M5 全部调这个函数。

### 6.2 五处判定公式（全部用上面那个半径）

| 判定 | 公式 | 出处 |
|-|-|-|
| 自撞（玩家） | 头 vs 第 9 节起，判定半径 = `SnakeRadius(len) × 0.62` | GDD 3.5 / `CONFIG.ai.selfHit` 的对照值 |
| 自撞（AI） | 头 vs 第 12 节起，判定半径 = `SnakeRadius(len) × 0.45` | `CONFIG.ai.selfHit` |
| 头撞头 | 两半径平均值 × `Collide.HeadRadius`(2.05) | `game.js resolveCollisions` |
| 撞别人躯干 | 头 vs 对方第 2 节起，判定半径 = `SnakeRadius(对方 len) × 0.78` | 同上 |
| 吃食物 | `SnakeRadius(len) + 食物半径 × Food.EatPadding`(0.82) | `game.js eatFood` |
| 拾取道具 | `SnakeRadius(len) + Powerups.PickupRadius`(30) | `game.js collectPowerups` |

补充约束：

- 撞墙判定内缩 `Snake.WallPad`(10)；死亡瞬间把头 `ClampToWorld`。
- 头撞头的"头部判定圈"内的身体节由头撞头裁决，躯干判定必须跳过（否则一次接触死两次）。
- 免疫期（`Immune`）不参与任何致死判定；静止保护期内 **不吃食物、不拾道具**。
- `9` / `0.62` 不在 config.js 里（它们是 `snake.js hitSelf(skip = 9, radiusMul = 0.62)` 的默认参数），由 M1 在 `Core/Snake.cs` 里以常量定义；AI 的 `12` / `0.45` 才来自 `CONFIG.ai.selfHit`（`Ai.SelfHit`）。

---

## 7. 冻结接口契约（原文）

以下签名**已经冻结**：只准实现，不准改名、不准改参数顺序、不准改类型。需要新增成员时，先在对内说明里登记（写明模块、理由、是否破坏既有实现），再加。

### 7.1 体感输入（`PoseSnake.Core`）

```csharp
public struct PoseSignal {
    public bool Seen; public bool Hold; public bool Raised;
    public float AngleRad; public float SpeedScale; public float RaiseTimerSec;
}

public interface IPoseSource {
    PoseSignal Sample(float realDt);
    void Reset();
}
```

### 7.2 控制量（`PoseSnake.Core`）

```csharp
public struct ControlInput {
    public float AngleRad; public float SpeedScale; public float TurnEase; public float Wobble; public bool HasValue;
    public static ControlInput None { get; }
    public static ControlInput FromPose(PoseSignal signal);
    public static ControlInput FromAi(float angleRad, float turnEase, float wobble);
}
```

### 7.3 蛇实体（`PoseSnake.Core.ISnake`，实现在 `Core/Snake.cs`）

```csharp
public interface ISnake {
    int Id { get; }
    bool IsPlayer { get; }
    int PlayerIndex { get; }
    int Length { get; }
    bool Alive { get; }
    bool Frozen { get; }
    bool Immune { get; }
    Vector2 Head { get; }
    float Heading { get; }
    float Radius { get; }
    float TurnAmount { get; }
    int PeakLength { get; }
    int Kills { get; set; }
    int Deaths { get; set; }
    int FoodEaten { get; set; }
    Vector2 GetSegment(int index);
    bool HitWall();
    void ClampToWorld();
    void Grow(int n);
    void GrowFractional(float amount);
    void Reset(float x, float y, float heading, int segments);
    void Kill(float respawnDelaySec);
    float RespawnLeftSec { get; }
    float FreezeLeftSec { get; }
    float ImmuneLeftSec { get; }
    void SetFreeze(float seconds);
    void SetImmune(float seconds);
    void TickRealTime(float realDt);
    void Update(float dt, ControlInput control, Tuning tuning);
    bool HasBuff(PowerupType type);
    float BuffLeft(PowerupType type);
    void ApplyBuff(PowerupType type, float seconds);
    void ClearBuffs();
}

public enum PowerupType { Boost = 0, Magnet = 1 }
```

语义要点（实现时逐条对齐）：

- `Length` 死亡期间为 0；`GetSegment(0) == Head`，索引范围 `[0, Length)`。
- `Radius` 必须返回 `GameConfig.SnakeRadius(Length)`，不许缓存后再自行加减。
- `Radius` / `Immune` / `Frozen` / `RespawnLeftSec` / `FreezeLeftSec` / `ImmuneLeftSec` / 增益剩余时长全部由 `TickRealTime(realDt)` 推进；`Update(dt, …)` 不碰这些计时。
- `Frozen` 期间：位置/身体/摆动相位全不动，只把朝向对齐到 `control.AngleRad`；`Frozen ⇒ Immune`。
- `ControlInput.HasValue == false` 时：保持当前朝向直行，速度沿用上一帧的 `SpeedScale`（不是回到 1）。
- `Update` 的速度：`BaseSpeed × speedMul × SlowdownFactor × boost(1.65) × clamp(SpeedScale, Pose.Speed.MinLimit=0.40, Pose.Speed.MaxLimit=1.80)`，倍率只做最后一乘（注意最后这一夹用的是 `MinLimit/MaxLimit`，不是 `Min/Max`；`Min/Max` 是体感侧平滑的目标区间，两处都要，顺序不能换）。
- `Kill` 之前调用方必须先读 `Length`（击杀收益按输家长度折算）、散落食物、结算击杀奖励。
- `Update` 的顺序：转向限速 → 前进 → 身体跟随链（只在被拉长时拉回）→ 摆动相位/脉冲衰减。

### 7.4 反馈能级（`PoseSnake.Core`）

```csharp
public enum FxLevel { Food = 0, BigFood = 1, Kill = 2, Death = 3 }
```

`GameConfig.Fx.Impact` 的四个 `ImpactProfile`（`Shake/Flash/Zoom/HitStop`）与它一一对应；同类反馈取**最大值**不叠加；只有玩家自己的事才允许触发。

### 7.5 配置与可变参数（`PoseSnake.Config`）

```csharp
public static float GameConfig.SnakeRadius(int segments);
public static float GameConfig.SnakeRadius(int segments, float girthMax);
public static float GameConfig.SnakeHeadRadius(int segments);
public const  float GameConfig.HeadRadiusMul;                       // 1.12

public struct Tuning {
    public float TurnRate; public float SlowStrength; public float SlowScale;
    public float RespawnFreeze; public float AiLevel; public float AiMistake;
    public float AiPressure; public float GirthMax; public bool HeadStyleOn;
    public static Tuning Default { get; }
    public Tuning Clamped();
}

public static class TuningStore {
    public static Tuning Current { get; set; }   // set 自动 Clamped()
    public static void ResetToDefault();
}

public static class TuningRules {
    public static float ComputeAiPressure(Tuning tune);            // = clamp((lv-0.5)/0.5,0,1) × clamp(pr,0,1)
    public static float FreezeSeconds(Tuning tune);                // clamp(RespawnFreeze, 0, 1.5)
    public static float SlowdownFactor(int length, Tuning tune);   // 1 - strength × (1 - e^(-extra/scale))
}
```

校验值（已实测）：`ComputeAiPressure(默认 0.85/1.0) = 0.70`；`AiLevel = 0.5` 时 = 0；`SlowdownFactor(76) = 0.8736`（额外 60 节完成 63% 减速）；`FreezeSeconds(默认) = 0.5`。

### 7.6 随机流（`PoseSnake.Core`）

```csharp
public sealed class DeterministicRng {
    public DeterministicRng(uint seed);
    public uint Seed { get; set; }        // set = 重新播种
    public uint State { get; }
    public void RestoreState(uint state);
    public uint NextUInt();
    public float NextFloat();              // [0,1)
    public float NextRange(float min, float max);
    public int NextInt(int minInclusive, int maxExclusive);
    public bool Chance(float probability);
    public T Pick<T>(IList<T> items);
}

public static class RngStreams {
    public const uint PowerupSeed; public const uint RoundSeed; public const uint FoodSeed;
    public static DeterministicRng Food { get; }
    public static DeterministicRng Powerup { get; }
    public static DeterministicRng Round { get; }
    public static uint RoundSeedFor(int roundIndex);
    public static void Reset(uint baseSeed, int roundIndex);
}
```

---

## 8. 六个模块的交付物

> 每个模块只写自己目录下的文件；需要动别的目录（尤其 Config/Core 的冻结类型）先提出来。

### 8.1 M1 蛇实体与运动

| 项 | 内容 |
|-|-|
| 文件 | `Assets/Scripts/Core/Snake.cs`（唯一实现 `ISnake`；如需要可加 `Core/SnakeTypes.cs`，但不得引入新 public 接口） |
| 交付 | 跟随链身体、转向限速 + 掉头补偿、速度曲线、`Grow/GrowFractional`、`HitWall/ClampToWorld`、自撞扫描、增益计时、静止保护期语义 |
| 依赖 | `Config`、`Core.Contracts` |
| 不做 | 不判定头撞头/撞身（M2 做）、不生成食物（M2）、不画东西（M5） |
| 验收 | `R(120)=44`；静止期原地只转向；`GrowFractional(0.3)` 四次后 `Length +1`；`SlowdownFactor(76)=0.8736` |

> 实现约束：`Snake` 必须是**纯 C# 类，不继承 MonoBehaviour**。`Update` / `Reset` / `Kill` 这些名字与 Unity 消息同名，挂在组件上会被编辑器按消息派发（或报警告）。表现层要挂组件就单独写 `SnakeView : MonoBehaviour` 持有一个 `ISnake` 引用。

### 8.2 M2 世界规则（World）

| 项 | 内容 |
|-|-|
| 文件 | `Core/GameWorld.cs`（帧序、蛇群、时钟）、`Core/CollisionRules.cs`、`Core/FoodField.cs`、`Core/PowerupField.cs`、`Core/RoundClock.cs`、`Core/Ranking.cs`、`Core/SpawnPlanner.cs`、`Core/RosterSnapshot.cs` |
| 交付 | 墙/自撞/头撞头/撞身裁决与击杀收益、死亡散落（≤64）、复活（玩家 1100 / AI 1200 距离）、食物池 195（+70 才 trim）、道具池 7、磁铁、120 秒倒计时与结算快照、每局风格与蛇头洗牌 |
| 公开面 | `Tick(realDt, dt, IReadOnlyList<PoseSignal> or controls)`、`RankSnapshot()`、`RosterSnapshot()`（给 M5 的只读显示数据：颜色/名字/节数/复活状态/风格/蛇头 key/走神标记）、`State`（ready/playing/finished） |
| 依赖 | `Core`（ISnake、RngStreams）、`Config` |
| 不做 | 不渲染、不读输入设备（只接收 `ControlInput`/`PoseSignal`） |
| 验收 | 8 蛇恒在场；死亡 3 秒复活；食物稳定回落 195；排名四重裁决（长度→死亡少→吞并多→峰值长→id）；时间到立刻冻结并结算 |

### 8.3 M3 AI

| 项 | 内容 |
|-|-|
| 文件 | `Ai/Brain.cs`、`Ai/StyleRuntime.cs`、`Ai/LoopGuard.cs`（防绕圈）、`Ai/AiConstants.cs`（`AI_TURN_EASE` / `AI_WOBBLE_GAIN` 等 ai.js 私有常量） |
| 交付 | 10 步决策流程（走神→防绕圈→反应间隔→选食→探路→进攻→合成→单帧 92° 约束→低频抖动→自体避让+低通→航线摆动）、5 风格乘数、难度 5 维、压迫档（hunt/survival/leader）、自撞宽容参数 |
| 依赖 | `ISnake`、`GameWorld` 的只读查询（危险点、食物、存活蛇）、`Config.Ai` |
| 不做 | 不改物理上限（转向限速仍在 M1）、不写 `Tuning` |
| 验收 | `AiLevel=0.85` 时 `ComputeAiPressure=0.70`；`AiLevel≤0.5` 时压迫为 0 且行为与旧版一致；走神频率 = `LapsePerSec × AiMistake`；离线统计自撞死亡占比约 30%（±5pp） |

### 8.4 M4 体感输入

| 项 | 内容 |
|-|-|
| 文件 | `Input/PoseSource.cs`（`IPoseSource` 实现，多槽位）、`Input/PoseMath.cs`（圆心学习 / 距离→速度 / 死区）、`Input/KeyboardPoseSource.cs`（键鼠兜底，必须能完整玩）、`Input/PoseLog.cs` |
| 交付 | 圆心（沿脖子→腰 `CenterT=0.35` + 横向自动偏移）、角度唯一输入量、距离→速度 `0.65~1.80`（低通 0.09s + slew 3.0 + 死区 0.05）、丢失保持 1000ms、举手判定 `RaiseToStart=0.35` / 保持 1 秒、8 秒 / 2.5 秒兜底、双人按镜像后肩中点 x 分屏 |
| 依赖 | `Core.Contracts`、`Config.Pose/Boot` |
| 不做 | 不碰蛇、不推进世界时间；不改 `PoseSignal` 字段 |
| 验收 | 键鼠兜底可跑完整 120 秒；姿态丢失 1 秒内 `Hold=true` 且方向不变；举手 1 秒后 `RaiseTimerSec ≥ 1`；双人两份槽位状态互不影响 |

### 8.5 M5 表现层

| 项 | 内容 |
|-|-|
| 文件 | `Presentation/SimSpace.cs`（唯一 y 翻转点）、`Renderer.cs`、`Fx.cs`、`CameraRig.cs`、`Backdrop.cs`、`Heads.cs`、`ResultStage.cs` |
| 交付 | 三层背景（渐变/22 光斑/点阵）、视野内边界墙 + 靠近预警、蛇身连续路径 + 视觉摆动（只用 `TurnAmount`，碰撞用原始坐标）、9 款 NPC 蛇头、食物/道具/金果、四档冲击（震屏/闪白/推镜/顿帧）+ 粒子上限 1600 + 头部可读性削峰、镜头跟随（`Follow=9`、`Lookahead=140/240`）、结算比高演出（0.45s 入场 / 4.6s 生长 / 冠军 1.55 屏 / 每 10 节刻度） |
| 依赖 | `GameWorld` 的只读快照、`Config` |
| 不做 | 不改世界状态、不读配置以外的数值、不自己算半径 |
| 验收 | 只有玩家事件触发屏幕反馈；同类取最大；粒子上限生效；y 翻转只在 `SimSpace` 一处 |

### 8.6 M6 UI + Boot（全运行时构建）

| 项 | 内容 |
|-|-|
| 文件 | `Boot/Boot.cs`（`[RuntimeInitializeOnLoadMethod]` 入口 + 主循环）、`Boot/GameLoop.cs`、`UI/Hud.cs`、`UI/TitleScreen.cs`、`UI/SettingsPanel.cs`、`UI/MirrorPanel.cs`、`UI/Minimap.cs`、`UI/FloatTextLayer.cs` |
| 交付 | 空场景直接可玩：代码创建 Camera / Canvas(Overlay, CanvasScaler 参考 1920×1080) / EventSystem / 世界 / 表现层；HUD 只放界面带（时间、名次、镜像框、道具条、小地图、按键提示）；标题与人数选择；设置面板写 `TuningStore.Current`；中文文本 |
| 依赖 | 全部 |
| 不做 | 不引入预制体 / 美术资源 / TMP；不手写场景 |
| 验收 | 空场景点 Play → 标题 → 120 秒一局 → 结算；Console 无 error；改滑块下一帧生效；中文不出方块 |

---

## 9. 没有编辑器时的人工自查清单

> 以下命令在工程根目录用 PowerShell 执行即可，不需要打开 Tuanjie。

### 9.1 结构与文件

```powershell
Get-ChildItem -Recurse -Directory Assets | Select-Object FullName          # 9 个：Scripts 下 7 个 + Scenes + Scripts 本身
Get-ChildItem ProjectSettings                                            # 只有 ProjectVersion.txt（其余由编辑器生成）
Get-ChildItem -Recurse Assets -Include *.unity,*.prefab,*.meta           # 应为空
(Get-Content ProjectSettings\ProjectVersion.txt).Count                   # 必须 3
Get-Content ProjectSettings\ProjectVersion.txt                           # 三行内容逐字比对 1.3
```

### 9.2 禁止的包

```powershell
Select-String -Path Packages\manifest.json -Pattern 'render-pipelines|textmeshpro|inputsystem|cinemachine|barracuda|sentis|test-framework|visualscripting'
```
命中即失败。`com.unity.ugui` 与 `com.unity.modules.*` 之外的依赖都算违规。

### 9.3 禁止的随机

```powershell
Select-String -Path Assets\Scripts\*\*.cs -Pattern 'UnityEngine\.Random|System\.Random|Random\.Range|Random\.value|new\s+Random\(' |
  Where-Object { $_.Line -notmatch '^\s*(//|///|\*)' }
```
命中即失败（`DeterministicRng` 之外不许有任何随机源）。注释里"禁止使用 UnityEngine.Random"这类说明文字会命中，已用 `Where-Object` 滤掉；若滤完还剩结果，就是真违规。

### 9.4 半径唯一真相源

```powershell
Select-String -Path Assets\Scripts\*\*.cs -Pattern '(?<![\w.])22f|2\.05f|1\.12f|SnakeRadius'
```
预期：`22f` / `1.12f` / `2.05f` 只在 `Config/GameConfig.cs` 出现；其它模块只出现 `GameConfig.SnakeRadius(` 调用。出现 `Math.Pow(t, …)` 之类的 girth 曲线复制品即失败。（注意 `(?<![\w.])` 前缀是必须的：否则 `0.22f` 会被 `22f` 误命中。）

### 9.5 命名空间与依赖方向

```powershell
Select-String -Path Assets\Scripts\*\*.cs -Pattern '^namespace '    # 只能是 PoseSnake.*
Select-String -Path Assets\Scripts\Config\*.cs -Pattern 'PoseSnake\.(UI|Presentation|Boot|Ai|Input)'   # 必须为空
Select-String -Path Assets\Scripts\Core\Snake.cs -Pattern 'PoseSnake\.(UI|Presentation|Boot)'          # 必须为空
```

### 9.6 离线编译（没有编辑器也能发现语法/签名错误）

本机若装了任何 Unity 2019+ 或 Tuanjie，都可以借它自带的 Roslyn 编译一遍脚本（不启动编辑器）：

```powershell
$editor = 'C:\Program Files\Tuanjie\Hub\Editor\2022.3.61t9'      # 或任意 Unity 2019+ 安装目录
$csc = "$editor\Editor\Data\Tools\Roslyn\csc.exe"
$refs = @(
  "$editor\Editor\Data\MonoBleedingEdge\lib\mono\4.7.1-api\mscorlib.dll",
  "$editor\Editor\Data\MonoBleedingEdge\lib\mono\4.7.1-api\System.dll",
  "$editor\Editor\Data\MonoBleedingEdge\lib\mono\4.7.1-api\System.Core.dll",
  "$editor\Editor\Data\Managed\UnityEngine\UnityEngine.CoreModule.dll"
)
$src = Get-ChildItem Assets\Scripts -Recurse -Filter *.cs | ForEach-Object { $_.FullName }
& $csc -nologo -target:library -langversion:7.3 -warn:4 -nostdlib+ ("-out:$env:TEMP\posecheck.dll") ($refs | % { "-r:$_" }) $src
```
- `exit 0` + 无 warning = 语法与签名自洽。`-langversion:7.3` 是保守下限（Tuanjie 实际是 C# 9）：能过 7.3 就一定能过 9，反过来说用 7.3 检查能提前挡掉只能在 C# 8/9 里成立的写法。
- 引 `UnityEngine.UI` 的模块还要加 `-r:...\Managed\UnityEngine\UnityEngine.UI.dll`（asmdef 拆分前，UI 目录会被一起编译）。
- 数值自洽（不启动引擎）：`SnakeRadius(16/60/120/200)` 必须依次是 `22 / 31.3077 / 44 / 44`；`ComputeAiPressure(默认)` 必须是 `0.70`；`SlowdownFactor(76)` 必须是 `0.8736`。

### 9.7 配置抽查表（config.js ↔ C#）

下表 34 项已用脚本逐项核对通过（`config.js` 解析值与 C# 字面量相等）：

| config.js | 值 | C# |
|-|-|-|
| `world.tileW` / `world.tileH` | 1600 / 900 | `World.TileW` / `World.TileH` |
| `snake.startSegments` | 16 | `Snake.StartSegments` |
| `snake.segDist` | 18 | `Snake.SegDist` |
| `snake.radius` | 22 | `Snake.Radius` |
| `snake.baseSpeed` | 300 | `Snake.BaseSpeed` |
| `snake.wallPad` | 10 | `Snake.WallPad` |
| `snake.killReward.minGain` | 8 | `Snake.KillReward.MinGain` |
| `snake.girth.atSegments` | 120 | `Snake.Girth.AtSegments` |
| `slowdown.strength` / `scale` | 0.20 / 60 | `Slowdown.Strength` / `Scale` |
| `turn.rate` / `reverseBoost` | 8.5 / 1.35 | `Turn.Rate` / `ReverseBoost` |
| `food.targetCount` | 195 | `Food.TargetCount` |
| `food.eatPadding` | 0.82 | `Food.EatPadding` |
| `food.spawnCooldownSec` | 0.2 | `Food.SpawnCooldownSec` |
| `food.scatterMax` | 64 | `Food.ScatterMax` |
| `powerups.targetCount` | 7 | `Powerups.TargetCount` |
| `powerups.boost.speedMul` | 1.65 | `Powerups.Boost.SpeedMul` |
| `powerups.magnet.radius` | 300 | `Powerups.Magnet.Radius` |
| `round.durationSec` | 120 | `Round.DurationSec` |
| `player.immunity` / `respawnFreeze` | 1.4 / 0.5 | `Player.Immunity` / `RespawnFreeze` |
| `collide.headRadius` / `headOnCos` | 2.05 / 0.55 | `Collide.HeadRadius` / `HeadOnCos` |
| `pose.centerT` | 0.35 | `Pose.CenterT` |
| `pose.speed.max` | 1.80 | `Pose.Speed.Max` |
| `pose.autoStartSec` | 1.0 | `Pose.AutoStartSec` |
| `pose.deadzone` | 0.05 | `Pose.Deadzone` |
| `ai.count` | 7 | `Ai.Count` |
| `ai.difficulty.level` / `mistakeRate` | 0.85 / 0.10 | `Ai.Difficulty.Level` / `MistakeRate` |
| `fx.maxParticles` | 1600 | `Fx.MaxParticles` |
| `fx.impact.kill.shake` | 30 | `Fx.Impact.Kill.Shake` |

**命名映射规则**：JS camelCase → C# PascalCase，单词顺序不变（`spawnCooldownSec` → `SpawnCooldownSec`）。发现任何"同义不同名"（如 `SpeedMul` 写成 `BoostFactor`）都算 bug。

补充说明：`CONFIG.slowdown` 是 config.js 的顶层分组，任务清单里漏写，已保留为 `GameConfig.Slowdown`；`GameConfig.Palette` 与 `Round.PlayerColors` 来自 `game.js` 顶部常量，集中放在 Config 以避免世界层与表现层各硬编码一份。

### 9.8 单人冒烟（首次打开编辑器后，人工 5 分钟）

1. 打开工程 → Console 0 error / 0 warning。
2. 空场景点 Play → 出现标题 → 选 1 人 → 开始 → 蛇能动、能吃、能死、3 秒复活。
3. 计时 120 秒到点 → 结算 8 列 → 按 A 再来一局。
4. 拖动设置面板"AI 难度"到 0.5 → 压迫档关闭（AI 明显变笨）。
5. 关闭"NPC 蛇头"开关 → 所有 AI 变回原版头。
6. 双人模式 → 左右分屏各跟各的、结算仍 8 列。

---

## 10. 与 Web 原型的有意差异（知情清单）

| 项 | 原型 | 本工程 | 原因 |
|-|-|-|-|
| 静止保护 / 无敌计时 | `performance.now()` 墙钟 | `TickRealTime(realDt)` 累减 | GDD：暂停时倒计时冻结 |
| 食物随机 | `Math.random()` | `RngStreams.Food` 固定种子 | 可复现优先 |
| 生物侧散落 | `Math.random()` 取色/表情 | `RngStreams.Food` | 同上 |
| 坐标 y 轴 | Canvas y 向下 | 模拟层保持 y 向下，仅在 `SimSpace` 翻 y | 全部角度常量零改动 |
| 蛇头造型 key | `Snake.headStyle` 字符串 | 世界快照里的只读字段（不进 `ISnake`） | 规则/表现分层 |
| UI 文本 | HTML | `UnityEngine.UI.Text` + 系统动态字体 | 禁用 TMP |

---

## 11. 风险与未决（后续模块开工前必须处理）

| 编号 | 风险 | 影响模块 | 处理建议 |
|-|-|-|-|
| R1 | 姿态推理后端（MediaPipe）在 Unity 里需要 Barracuda/Sentis，而这两者是 Registry 包（需联网），与"只保留 ugui + 内置 modules"冲突 | M4 | ① 离线导出 `.tgz` 放本地，用 `"file:../PackagesLocal/com.unity.barracuda.tgz"` 引用；② 或原生 DLL + 手写前后处理。**先让 `KeyboardPoseSource` 兜底，别阻塞其它 5 个模块** |
| R2 | 中文显示：`LegacyRuntime.ttf` 不含 CJK，UI 会出方块 | M6 | 用 `Font.CreateDynamicFontFromOSFont("Microsoft YaHei"/"Noto Sans CJK SC", size)`；发布前改为打包字体子集 |
| R3 | 无音频资源 | M6 | 用 `AudioClip.Create` 程序化合成（GDD 第 7 章：先合成再换成品） |
| R4 | 双人分屏：两个相机 + 两个注视点 + HUD 左右镜像，容易互相污染 | M5/M6 | 相机与 HUD 都按 `playerIndex` 参数化，禁止全局单例假设 |
| R5 | 无 asmdef 时全量重编，脚本量大后编辑器变慢 | 全员 | 里程碑后期统一拆 asmdef；拆之前不要单独加 |
| R6 | 手写场景 / meta 的诱惑 | 全员 | 禁止；场景内容一律代码建，meta 由编辑器生成后入库 |

---

## 12. 变更流程（冻结之后）

1. 新增成员：在对内说明里写清「模块 / 类型 / 签名 / 理由 / 是否破坏既有实现」，然后只加到对应类型上。
2. 改已有签名：**禁止直接改**。先在同一份说明里给出迁移方案（谁改、改几处），Tech Lead 确认后统一改，避免 6 个模块同时编译不过。
3. 改 `config.js` 对应的数值：必须同步改 C# 与 `docs/GDD.md` 的引用处，并重跑 9.7 的抽查。
4. 任何"临时用 `UnityEngine.Random` 顶一下"的写法一律不合并。
