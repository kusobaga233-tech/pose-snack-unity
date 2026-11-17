# AI 模块交付说明（M3 · Brain + 风格 + 难度派生）

> 对应原型：`pose-snake/js/ai.js`（724 行）+ `game.js` 的风格 / 蛇头分配 + `config.js` 的压迫强度。
> 代码位置：`Assets/Scripts/Ai/*.cs`。本文件只描述 AI 模块，不改其它模块。

---

## 1. 文件清单

| 文件 | 类型 | 玩法职责 | 对应原型 |
|-|-|-|-|
| `Ai/Brain.cs` | `Brain` | 每帧决策主流程：13 个阶段按固定优先级执行，输出 `ControlInput`（只输出"想往哪走"） | `ai.js` 的 `Brain`（constructor / think / findFood / forgetTarget / resetForNewRound） |
| `Ai/AiConstants.cs` | `AiConstants` | ai.js 里**硬编码、没进 config.js** 的内部常量（每条标注出处行号） | `ai.js` 第 54/59/396/403/426/434/470/493/512/518/521/522/545/557/584/590/600/604/609/621/632/634/648/704 行 |
| `Ai/AiDifficulty.cs` | `AiDifficulty` | 一个 `level` 派生五维：转向 / 反应间隔 / 感知 / 进攻门槛 / 觅食精度（+ 失误率） | `ai.js` 第 132-136、383-403 行 |
| `Ai/StyleRuntime.cs` | `StyleRuntime` | 5 种性格的运行时口径 + **无风格时的中性参数**（全 1，追食权重 0.55） | `ai.js` 第 47-50 行 `NEUTRAL_STYLE` |
| `Ai/AiRoster.cs` | `AiRoster` / `AiIndividual` | 风格洗牌、NPC 蛇头洗牌（两套独立 Fisher-Yates）、个体 skill / 速度浮动抽取 | `game.js` 第 316-328、339-360、142 行 |
| `Ai/AiRandomStreams.cs` | `AiRandomStreams` | 每只 AI 一条独立决策随机流的种子派生（与食物 / 道具 / 单局流隔离） | 替代原型里无处不在的 `Math.random()` |
| `Ai/LoopGuard.cs` | `LoopGuard` / `LoopGuardResult` | 防绕圈：2.0s 窗口累计转角 + 位移/路程比，命中后拉黑 2.6s、脱离 1.2s | `ai.js` 第 232-281 行 `updateLoopGuard` |
| `Ai/SelfAvoidance.cs` | `SelfAvoidance` | 自体避让：162px 前瞻 + 危险半径（1.25×半径，下限 34）+ 左右滞回 + 两侧堵只偏 35% | `ai.js` 第 146-220 行 `selfClearance` / `selfEscape` |
| `Ai/IAiWorld.cs` | `IAiWorld` / `AiHazardPoint` | 世界视图（只读）：蛇 / 食物 / 道具 / 危险点 / 世界尺寸 / 当前时间 / Tuning / 单蛇速度 | 原型的 `think(game, …)` 读取的那些字段 |
| `Ai/AiDebug.cs` | `AiDebug` | 每只 AI 的调试快照（风格、pressure、难度、走神、绕圈、自避让、当前目标食物） | GDD 3.8 观测盲区补齐项（原型没有） |

命名空间统一 `PoseSnake.Ai`；依赖方向 `Ai → Core / Config`，没有反向依赖，也没有引用不存在的 `GameWorld`。

---

## 2. ai.js 规则 → 实现位置（逐条对照）

### 2.1 常量与个体差异

| ai.js | 内容 | 实现位置 |
|-|-|-|
| 47-50 | `NEUTRAL_STYLE`（全 1，`foodWeight: 0.55`） | `StyleRuntime.Neutral` / `StyleRuntime.Or()` |
| 54 | `AI_TURN_EASE = 0.72 + (1.32-0.72)*0.62 = 1.092` | `AiConstants.TurnEase` |
| 59 | `AI_WOBBLE_GAIN = 0.15` | `AiConstants.WobbleGain` |
| 69-71 | `skill = randRange(0.62, 0.96)` | `AiIndividual.Roll()`（世界层）/ `Brain` 构造（未传 skill 时） |
| 75-78 | `wanderAngle` / `wobblePhase` / `wobbleAmp ∈ [0.35,0.75]` | `Brain..ctor`（顺序：skill → wander → phase → amp） |
| 122-126 | `setStyle` | `Brain.SetStyle()` |
| 132-136 | `turnFactor(level) = 0.34 + 0.66×level` | `AiDifficulty.TurnFactorForLevel()` |

### 2.2 三个子算法

| ai.js | 内容 | 实现位置 |
|-|-|-|
| 146-161 | `selfClearance`：沿航线最近身体点垂距 | `SelfAvoidance.Clearance()` |
| 178-220 | `selfEscape`：危险半径、左右候选、滞回 0.7、两侧堵只偏 35% | `SelfAvoidance.Escape()` |
| 232-281 | `updateLoopGuard`：窗口转角 / 路程 / 位移比、拉黑、脱离方向 | `LoopGuard.Update()` |
| 284-309 | `resetForNewRound` | `Brain.ResetForNewRound()` + `LoopGuard.ResetForNewRound()` + `SelfAvoidance.ResetForNewRound()` |
| 312-315 | `resetStats`（只清走神两项） | `Brain.ResetStats()` |
| 323-340 | `nearestBodyAngle`（从第 6 节起、步长 2） | `Brain.NearestBodyAngle()`（私有静态） |
| 349-359 | `lowpass`（τ = 0.09s） | `Brain.Lowpass()` |
| 662-715 | `findFood`：前方 ±1.92rad、加权距离、太远游走、挑错第 2~6 近 | `Brain.FindFood()`（+ `Brain.InsertCandidate()`） |
| 717-723 | `forgetTarget(food)` | `Brain.ForgetTarget(int foodId)`（用 `FoodEntry.Id` 认身份，结构体不能按引用比较） |

### 2.3 `think()` 的 13 个阶段（顺序即规则）

| 阶段 | ai.js 行 | 规则要点 | 实现位置 |
|-|-|-|-|
| 1 静止保护期 | 371-377 | 直接返回当前航向，`turnEase = 1.092`、`wobble = 0`，不走神 | `Brain.Think` 第 1 步 |
| 1' 派生态 | 378-412 | level / mistakeRate / weak / pressure / hunt / surv / maturity / sense / guard / turnEase | `Brain.Think` 开头 + `AiDifficulty.Derive()` + `TuningRules.ComputeAiPressure()` |
| 2 走神失误 | 414-445 | 最高优先级：沿用固定"打偏"指令，**完全跳过探路与觅食**；回神冷却 0.5~1.4s | `Brain.Think` 第 2 步 |
| 3 防绕圈 | 447-451 | 必须在反应间隔之前 | `Brain.Think` 第 3 步 → `LoopGuard.Update()` |
| 4 反应间隔 | 453-463 | 未到下次决策时间则沿用上一条指令，但**仍做自体避让 + 低通**；脱离期不沿用 | `Brain.Think` 第 4 步 |
| 5 选目标食物 | 465-471 | 脱离期不选；锁定刷新间隔 `rand(0.4,0.9) + 1.1×(1-level)` | `Brain.Think` 第 5 步 → `Brain.FindFood()` |
| 6 期望方向 | 473-499 | 脱离期"背对最近身体节 + 0.18rad"（夹角 ≥1.2 则沿航向）／追食物／游走漂移 | `Brain.Think` 第 6 步 |
| 7 前方探路 | 501-548 | 两档探针（0.55× / 1.0×）× 安全边距 `wallPad+30`；他人身体前方半圆斥力 `(1-d/R)/d × 1.6×sense×avoidMul×fleeMul` | `Brain.Think` 第 7 步（7.1 墙 / 7.2 斥力） |
| 8 主动进攻 | 550-593 | 长度门槛 + 距离门槛；压迫档追拦截点（`travel=min(280, speed×0.55×hunt)`、`cut=travel×0.40×±1`、`charge` 迎面检查、`focus=1.45`） | `Brain.Think` 第 8 步 |
| 9 合成方向 | 595-615 | 目标×foodWeight + 避让单位向量×`clamp(avLen,0,2.2)×sense×(1+0.5×maturity)` + 冲撞×aggression | `Brain.Think` 第 9 步 |
| 10 单帧约束 | 617-623 | 一帧最多偏 1.6 rad（92°） | `Brain.Think` 第 10 步 |
| 11 瞄准抖动 | 625-635 | 0.45~1.1s 换一次偏置，`clamp(dt×6,0,1)` 插值逼近 | `Brain.Think` 第 11 步 |
| 12 自体避让 + 低通 | 637-642 | **避让必须在低通之前** | `Brain.Think` 第 12 步 |
| 13 航线摆动 | 644-649 | `phase += dt×rand(1.6,2.6)`；`wobble = sin×amp×0.15` | `Brain.Think` 第 13 步 |

### 2.4 每局分配（game.js）

| game.js | 内容 | 实现位置 |
|-|-|-|
| 316-328 | 风格池 Fisher-Yates + `pool[i % len]` 顺次发给 7 只 AI | `AiRoster.AssignStyles()` |
| 339-360 | 蛇头池 Fisher-Yates + 取前 N（9 取 7，不重复） | `AiRoster.AssignHeadStyles()` |
| 142 | `speedMul = 1 - randRange(-1,1) × speedJitter` | `AiIndividual.Roll()` |
| config.js 630-638 | `computeAiPressure`（难度 ≤ 0.5 恒 0） | 复用既有 `TuningRules.ComputeAiPressure()`，**没有第二份实现** |

---

## 3. 接线说明（给 Boot / 世界层）

### 3.1 `IAiWorld` 怎么实现

```csharp
// 世界层实现：把现有零件直接转成只读视图，不要复制数据、不要每帧 new。
public sealed class AiWorldView : IAiWorld
{
    private readonly List<ISnake> _snakes;          // 场内 8 条（含玩家、含死亡中的）
    private readonly FoodField _foods;              // 直接给 FoodField.Items（IReadOnlyList<FoodEntry>）
    private readonly PowerupField _powerups;        // PowerupField.Items
    private readonly List<AiHazardPoint> _hazards = new List<AiHazardPoint>(512);
    private float _time;                            // = game.time（模拟时间，秒）

    public IReadOnlyList<ISnake> Snakes { get { return _snakes; } }
    public IReadOnlyList<FoodEntry> Foods { get { return _foods.Items; } }
    public IReadOnlyList<PowerupEntry> Powerups { get { return _powerups.Items; } }  // AI 不读，保留语义完整
    public IReadOnlyList<AiHazardPoint> Hazards { get { return _hazards; } }
    public float Width { get { return GameConfig.World.Width; } }
    public float Height { get { return GameConfig.World.Height; } }
    public float Time { get { return _time; } }
    public Tuning Tune { get { return TuningStore.Current; } }   // 结构体，按值取一份
    public float SpeedOf(ISnake s) { var c = s as Snake; return c != null ? c.Speed : 0f; }

    // 每帧、在 AI 决策之前调一次：与 game.js rebuildHazards 同口径（每 2 节一个采样点）
    public void RebuildHazards(float time)
    {
        _time = time;
        _hazards.Clear();
        for (int i = 0; i < _snakes.Count; i++) {
            ISnake s = _snakes[i];
            if (!s.Alive) continue;
            for (int k = 0; k < s.Length; k += 2) {
                Vector2 p = s.GetSegment(k);
                _hazards.Add(new AiHazardPoint(p.x, p.y, s));
            }
        }
    }
}
```

要点：
- `Hazards` **必须包含所有活蛇**（含 AI 自己）：Brain 内部按 `ReferenceEquals(Owner, self)` 跳过自己，自己的身体交给自体避让。
- `SpeedOf` 返回 `Snake.Speed`（上一帧 Update 的结果，与原型 `s.speed` 同一时点）；取不到返回 0 即可，Brain 会退回 `BaseSpeed`（预测点）或把路程积分降级（防绕圈）。
- `Tune` 直接返回 `TuningStore.Current`；Brain 每帧重新派生，拖滑块下一帧生效。
- 本视图只读，AI 绝不反向写世界（`s.mistake` / `s.style` 这类原型写在蛇上的字段已改为 `Brain.Mistake` / `Brain.Style` / `AiDebug`）。

### 3.2 建蛇 + 建 Brain（顺序固定，决定随机流消耗）

```csharp
// 每局 reset（与 game.js 顺序一致：先风格、再蛇头）：
AiStyle[] styles = AiRoster.AssignStyles(RngStreams.Round, aiCount);              // 消耗 4 次随机（5 种池）
string[]  heads  = AiRoster.AssignHeadStyles(RngStreams.Round, aiCount, tuning.HeadStyleOn); // 再消耗 8 次
// 玩家蛇头 / 风格都不参与分配。

for (int i = 0; i < aiCount; i++) {
    int id = playerCount + i;
    DeterministicRng aiRng = AiRandomStreams.CreateDecisionStream(roundIndex, id);  // 每只 AI 一条流
    AiIndividual ind = AiIndividual.Roll(aiRng);                                    // 消耗 2 次：skill、speedMul
    Snake snake = new Snake(id, false, -1, ind.Skill, ind.SpeedMul);                 // ★ turnMul = 个体 skill
    Brain brain = new Brain(snake, aiRng, ind.Skill);                               // 再消耗 3 次：wander、phase、amp
    brain.SetStyle(styles[i]);
    headStyles[id] = heads[i];
}
```

> **`turnMul` / `TurnEase` 的分工（最容易接错的一处，务必按这个来）**
> 原型每帧写 `s.turnMul = skill × turnFactor(level)`；本工程 `Snake.turnMul` 是**构造后只读**的个体技能，
> `Snake.Update` 实际算的是 `rate = Tuning.TurnRate × control.TurnEase × Snake.turnMul`。
> 因此：**世界层传 `turnMul = skill`，Brain 每帧把难度因子乘进 `TurnEase`（`1.092 × turnFactor`）**。
> 两侧乘积与原型逐位等价（只差浮点结合律的末位）；**不要**再让世界层把 `turnFactor` 也乘进 `turnMul`，否则转向会变成 skill × turnFactor²。

### 3.3 每帧调用顺序（必须与 game.js 一致）

```csharp
worldView.RebuildHazards(gameTime);              // 1. 重建危险点（先于 AI）
for (int i = 0; i < brains.Count; i++) {
    Brain b = brains[i];
    if (!b.Snake.Alive) continue;                 // 死亡交给复活计时（真实时间）
    ControlInput c = b.Think(worldView, dt, gameTime);   // 2. 先决策
    b.Snake.Update(dt, c, tuning);                // 3. 再运动（转向限速在 Snake 里）
}
// 4. 碰撞 / 吃食物 / 补食物 …（原帧序不变）
// 5. 某颗食物被吃掉时：foreach (Brain b in brains) b.ForgetTarget(food.Id);
```

- `dt` 用**物理 dt**（与 `Snake.Update` 同一个），顿帧时 AI 与蛇一起慢下来。
- `now` 用**模拟时间**（`game.time`），Brain 的所有计时（反应间隔、走神、锁定、黑名单、抖动）都以它为准；真实时间只用于复活 / 冻结 / 道具，由蛇实体自己推进。
- AI 死亡期间世界层不要再调 `Think`（原型 `think` 里 `!alive → return null`，这里等价返回 `ControlInput.None`，但省一次调用更干净）。

### 3.4 重开一局 / AI 复活

```csharp
// 重开一局：每条 AI 都调（原型 game.js reset 里的 brain.resetForNewRound()）
foreach (Brain b in brains) b.ResetForNewRound();
// AI 复活：同样调 resetForNewRound()（原型 respawnAI 也这么做）
// 注意：ResetForNewRound 不重置 累计统计（走神 / 绕圈 / 自避让次数）与个体差异（skill / 摆动相位），与原型一致。
```

### 3.5 调试快照（HUD / 日志）

```csharp
private readonly List<AiDebug> _aiDebugRows = new List<AiDebug>(8);
AiDebug.Collect(brains, _aiDebugRows);   // 每帧一次，复用 List 不产生 GC
// 每行：SnakeId / StyleKey / StyleLabel / Level / Pressure / Hunt / Maturity / Sense / Guard
//       Skill / TurnMul / Frozen / Mistake / Lapses / MistakeFrames
//       LoopTriggers / EscapeHits / EscapeStuck / LoopEscaping / HasTarget / Target / TargetDistance
```

`AiDebug.Mistake` 就是原型要画在蛇头旁的那个 `?`；`StyleLabel` 可直接进排行榜 / 结算页。

### 3.6 蛇头造型

```csharp
string key = headStyleKeys[id];   // 可能是 null（开关关闭 / 玩家）
// 9 款 key：googly / bucktooth / moustache / shocked / glitch / lowpoly / pixel / neon / block
// 只负责"分到哪一款"；绘制在表现层（M5），与风格是两套独立洗牌，没有绑定关系。
```

---

## 4. 与 GDD 3.8 的对照

### 4.1 逐条核对（全部一致，除 4.2 列出的三处实现口径差异）

| GDD 3.8 | 条目 | 结论 |
|-|-|-|
| I | 7 只 AI / 个体技能 0.62~0.96 / 速度 ±10% / 与玩家同一套物理 / 死亡 3 秒重生并清空状态 | 一致（`AiIndividual.Roll`、`Brain.ResetForNewRound`、`Snake.turnMul`） |
| II | 5 种性格 9 个乘数、洗牌后 `pool[i%5]` 发给 7 只（覆盖 5 种、2 种出现两次） | 一致（`AiRoster.AssignStyles`，断言 K01~K07） |
| III | 13 步决策流程 + 顺序约束（防绕圈在反应间隔前、避让在低通前） | 一致（`Brain.Think` 第 1~13 步） |
| III | 滞回：上次躲的一侧还留有七成余量就继续躲 | 一致（`SelfAvoidance.Escape` `× 0.7`） |
| III | 两侧堵死只取 35% 偏转 | 一致（`AiConstants.SelfAvoidStuckRatio`） |
| IV | 转向 0.34→1.00 / 反应 0.50→0 / 感知 0.38→1.00 / 门槛 3.65→1.45 / 挑错 55%→0 / 抖动 ±0.55→0 | 一致（抽查表见 §6.3） |
| IV | 难度 0 时额外锁定 +1.1 秒 | 一致（`RetargetExtraSec`） |
| IV | 难度 ≤ 0.5 压迫完全不生效、行为与旧版一致 | 一致（`TuningRules.ComputeAiPressure`，断言 B01~B05） |
| V | pressure = clamp((level-0.5)/0.5)×滑块；默认 0.85 → 0.70 | 一致（B06） |
| V | 围猎：门槛 1.02 / 追击 +260 / 冲撞 +0.85 / 预判 0.55s·上限 280 / 侧偏 0.40 / 玩家仇恨 1.45 / 迎面检查 | 一致（第 8 步；断言 H01~H07） |
| V | 生存：探针 +110 / 墙推 ×1.85 / 感知 ×1.30 | 一致（第 7 步） |
| V | 大蛇守成：冲撞 −60%、避让 +50%、墙推 +40% | 一致（`AiConstants.Maturity*`） |
| V | 自体避让强度随压迫平滑拉向 level（旧版 1-level） | 一致（`guard`，断言 C07~C16） |
| VI | 走神：0.40×失误频率、0.25~0.85s、最多 54°、回神冷却 0.5~1.4s、期间不避让不觅食 | 一致（第 2 步；断言 D07~D19） |
| VI | 防绕圈：2.0s / >180° / <0.75 / 拉黑 2.6s / 脱离 1.2s / 反方向 +10° | 一致（`LoopGuard`；断言 I01~I17、F13~F15） |
| VI | 自体避让：162px / 1.25×半径（下限 34）/ 1.15rad | 一致（第 12 步；断言 J01~J21） |
| VI | 觅食视野 ±110°（1.92） / 超过 900 放弃并游走 | 一致（`Brain.FindFood`；断言 F01~F05） |
| VI | 自撞判定宽容（AI skip 12 / 0.45） | **不在本模块**：`CollisionRules.SelfHitSkip/RadiusMul` 已实现（M2） |
| VII | 加权距离 / 贪吃偏金果 / 55%×弱×挑错倍率 / 第 2~6 近 | 一致（断言 F06~F12） |
| VIII | 9 款蛇头、洗牌取前 7 不重复、2 款缺席、与风格独立 | 一致（断言 K08~K15） |

### 4.2 三处「实现口径」差异（**行为等价，但数值 / 落点不同，必须知道**）

| # | 原型做法 | 本工程做法 | 为什么 |
|-|-|-|-|
| 1 | 每帧写 `s.turnMul = skill × turnFactor(level)` | `Snake.turnMul = skill`（构造时定死）+ 每帧 `ControlInput.TurnEase = 1.092 × turnFactor(level)` | `ISnake` 冻结、`Snake.turnMul` 只读（M1 设计如此），唯一可每帧变的通道是 `TurnEase`。乘积不变，断言 C01/C06 校验 |
| 2 | 走神指令 `turnEase = 1.092`（难度因子在 `s.turnMul` 里） | 走神指令 `turnEase = 1.092 × turnFactor` | 同上：若照抄 1.092，走神期间会漏掉难度转向削弱，变成"走神时反而转得更快" |
| 3 | 反应间隔分支原样返回旧指令，但 `s.turnMul` 每帧仍在重写 | 沿用分支里**刷新** `TurnEase` 为当前难度值（角度 / 摆动仍沿用） | 保证"拖难度滑块下一帧生效"这条验收在反应间隔内也成立（最长 0.5s 的过渡） |

其余数值全部来自 `GameConfig.Ai` / `Tuning`，本模块只补 ai.js 的私有硬编码常量（`AiConstants`，逐条带行号）。

### 4.3 与 GDD 的其它已知差异

- **`s.mistake` / `s.style` 没有写回蛇实体**：`ISnake` 是冻结契约、没有这两个字段，且本模块不允许改 `Contracts.cs`。等价信息在 `Brain.Mistake` / `Brain.Style` / `AiDebug` 里，HUD 取快照即可。**这是唯一需要 M5/M6 注意的接口变化**。
- **`Brain` 不吃道具**：原型 Brain 也不读道具（AI 抢道具是 `collectPowerups` 的规则，不是决策）。本模块同样不读；`IAiWorld.Powerups` 只是为了让视图语义完整。

---

## 5. 无法还原 / 待确认

| # | 项 | 说明 |
|-|-|-|
| 1 | **逐位可复现** | 原型所有随机走 `Math.random()`（不可复现），本工程换成 `DeterministicRng`（每只 AI 一条流）。**消耗次数与顺序逐处保持**（含"走神概率用 `NextFloat()` 比较而不是按概率返回布尔"这种细节），所以同种子可复现、统计分布一致；但与"当时那一局的 JavaScript 轨迹"不可能逐位相同。 |
| 2 | **float vs double** | 原型是 double，本工程是 float。13 步链路累计误差在末位量级（<1e-6 弧度），不影响任何观感或统计；若后续要求与原型逐帧比对，需要把整条链路改成 double（不建议）。 |
| 3 | **冻结计时口径** | 原型用 `performance.now()` 判冻结；这里用 `ISnake.Frozen`（由世界层用真实时间推进）。语义一致，但"真实时间怎么算"归世界层。**待确认**：世界层必须是"先 `TickRealTime(realDt)` 再 `Think`"。 |
| 4 | **`SpeedOf` 的时点** | 原型 `s.speed` 是上一帧 `Update` 的结果（`think` 在 `update` 之前）。**待确认**：世界层按 `Think → Update` 顺序调用，且 `SpeedOf` 返回当前 `Snake.Speed`。顺序反了会让拦截点预判早一帧。 |
| 5 | **危险点采样步长** | 原型 `rebuildHazards` 是 `k += 2`；本接口只给"点表"，采样密度由世界层决定。**待确认**：世界层按 2 节采样（否则斥力手感与原型不同）。 |
| 6 | **蛇头造型绘制** | 本模块只分配 key（9 款），长相在 M5 的 `Heads`（不在 AI 模块）。 |
| 7 | **AI 拾取道具** | 原型 `CONFIG.powerups.aiCanPickup = true`，由世界层判定；Brain 不参与。 |
| 8 | **`foodWeight` 的中性值 0.55** | 原型 `NEUTRAL_STYLE.foodWeight = 0.55` 是旧版固定权重（不是 1）。已照抄；若将来"没风格"要变成"更爱吃"，改 `StyleRuntime.Neutral` 一处即可。 |
| 9 | **`AiConstants.MaturitySpanSegments = 60` 等 8 个守成 / 进攻常量** | ai.js 里就是硬编码（第 396/403/512/557/584/590/604/609 行），config.js 没有对应项。已集中到 `AiConstants` 并标注行号；**待确认**：是否要上提到 `AiConfig`（那需要改 Config 模块，不在本模块权限内）。 |

---

## 6. 自检结果（没有编辑器）

### 6.1 离线编译

- 工具：系统自带 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`（C# 5 上限，比 Tuanjie 的 C# 9 更保守）。
- 桩：`UnityEngine`（`Vector2` / `Vector3` / `Mathf` / `Debug` / `Color` / `ColorUtility`）+ 一个**补齐 Core 缺口**的最小桩（见 §7.1）。
- 编译单元：`Config/*.cs`（3 个）+ `Core/*.cs`（11 个）+ `Ai/*.cs`（10 个）共 **24 个真实源文件** + 2 个桩文件。
- 结果：`-langversion:5 -warn:4` → **0 error / 0 warning**。
- 桩与测试脚本全部在系统临时目录（`%TEMP%\pose-snake-ai-check`），**没有进工程**。

### 6.2 断言（209 条，全部通过）

| 组 | 条数 | 覆盖 |
|-|-|-|
| A 难度派生 | 38 | level 0 / 0.5 / 0.85 / 1 的 8 个派生值逐一比对 + 夹值 + NaN 兜底 |
| B 压迫强度 | 12 | level ≤ 0.5 严格为 0（含滑块 0/0.5/1）、0.85→0.70、1→1、滑块 0→0、NaN 兜底 |
| C Brain 派生态 | 20 | turnEase = 1.092×turnFactor、pressure/hunt、skill/turnMul、guard 五种情形、守成、感知×风格 |
| D 静止保护 / 走神 | 20 | 冻结返回航向与 1.092、死亡返回 None、走神触发与打偏角范围、**走神期跳过觅食**、回神重决策、失误率 0 永不走神、冒险型走神多于稳健型（326 vs 283） |
| E 反应间隔 / 锁定 | 10 | 间隔内不重选、沿用指令角、锁定未到期不换目标、到期换目标、ForgetTarget、难度 1 每帧决策 |
| F 觅食 | 15 | 身后不追、视野外不追、>900 放弃、800 仍追、选最近、金果权重（稳健 vs 贪吃）、难度 1 挑错 0（200 次）、难度 0 挑错率、贪吃更少挑错、黑名单跳过与过期 |
| G 方向限制 | 7 | 单帧 1.6 rad、摆动 ≤0.1125 且低频、难度 0 的瞄准抖动幅度 |
| W 前方探路 | 10 | 远离墙直奔食物、贴墙回推、难度 0 探针变短、压迫档探针 +110、他人身体斥力符号、身后危险点不算、难度 0 感知半径缩短、自己的身体不进斥力、风格 avoidMul（冒险 vs 畏强） |
| H 主动进攻 | 7 | 满压迫冲撞生效、难度 0.5 归零后不冲、滑块 0 不冲、对玩家仇恨更强、长度门槛、距离门槛 |
| I 防绕圈 | 17 | 直行不触发、绕圈触发（含拉黑 / 脱离 / 方向）、反向绕圈方向 -1、摆头直行不触发、速度为 0 不触发、重置语义、首帧只开窗 |
| J 自体避让 | 21 | 空域放行、两侧都通滞回、单侧堵走另一侧、两侧堵只偏 35%、guard=0 不避让、危险半径随体型（细 34 / 粗 55）、身后不避让、重置 |
| K 风格 / 蛇头洗牌 | 17 | 5 种覆盖 + 2 种两次、`pool[i%5]` 顺次、同种子一致、消耗 n-1 个随机数、9 取 7 不重复 + 2 款缺席、开关关闭全 null、9 只拿全排列、两套洗牌独立、个体差异范围 |
| L 调试快照 / 可复现 | 15 | 快照条数与字段、复用 List、同种子 240 帧逐位一致、换种子不同、决策流与食物流 / 不同蛇 / 不同局隔离、走神标记同步 |
| **合计** | **209** | 全部通过（`exit 0`） |

### 6.3 抽查数值（真实代码跑出来的）

难度派生：

| level | turnFactor | 反应间隔 | 感知 | 进攻门槛 | 瞄准抖动 | 挑错概率 | 锁定延长 | TurnEase（=1.092×turnFactor） |
|-|-|-|-|-|-|-|-|-|
| 0.00 | 0.3400 | 0.5000 | 0.3800 | 3.6500 | 0.5500 | 0.5500 | 1.1000 | 0.3713 |
| 0.50 | 0.6700 | 0.2500 | 0.6900 | 2.5500 | 0.2750 | 0.2750 | 0.5500 | 0.7316 |
| 0.85 | 0.9010 | 0.0750 | 0.9070 | 1.7800 | 0.0825 | 0.0825 | 0.1650 | 0.9839 |
| 1.00 | 1.0000 | 0.0000 | 1.0000 | 1.4500 | 0.0000 | 0.0000 | 0.0000 | 1.0920 |

压迫强度（`TuningRules.ComputeAiPressure`）：

| level | 滑块 | pressure |
|-|-|-|
| 0.00 | 1.0 | **0.0000** |
| 0.50 | 1.0 | **0.0000** |
| 0.85 | 1.0 | 0.7000 |
| 1.00 | 1.0 | 1.0000 |
| 0.85 | 0.5 | 0.3500 |
| 1.00 | 0.0 | 0.0000 |

冲撞向量对指令角的影响（食物在正前方、自己 40 节 / 目标 16 节、目标横穿）：

| 档位 | 指令角 |
|-|-|
| 难度 1 + 压迫 1，目标 AI | 0.3428 rad |
| 难度 1 + 压迫 1，目标玩家（focus 1.45） | 0.3989 rad |
| 难度 0.5 + 压迫 1（归零） | -0.0085 rad（只剩瞄准抖动） |
| 难度 1 + 滑块 0（归零） | 0.0000 rad |

风格 / 蛇头洗牌示例（`seed = 2026`）：
- 7 只 AI 风格：`steady hunter timid greedy bold steady hunter`（5 种全覆盖，steady / hunter 各两次）
- 7 只 AI 蛇头：`pixel googly moustache block neon lowpoly shocked`（7 款不重复，`bucktooth` / `glitch` 缺席）

### 6.4 人工静态自查

| 项 | 结果 |
|-|-|
| `using` / 类型名 | 编译期全量校验通过；`AiStyle` 是 `GameConfig` 的嵌套类，三个文件用 `using AiStyle = PoseSnake.Config.GameConfig.AiStyle;` 别名（已在注释里说明） |
| 空引用 | `world.Snakes / Foods / Powerups / Hazards` 逐一判空；`Brain` 构造对 `snake` / `rng` 抛 `ArgumentNullException`；`SelfAvoidance` 对 `snake == null` 直接放行 |
| 结构体按值传递 | `ControlInput` / `Tuning` / `FoodEntry` / `AiDebug` / `LoopGuardResult` 全部按值拷贝，没有把引用逃逸出去；`FoodEntry` 用 `Id` 认身份（不能按引用比较） |
| Tuning 字段名 | `AiLevel` / `AiMistake` / `AiPressure` / `RespawnFreeze` 与 `Config/Tuning.cs` 一致（编译校验） |
| 禁止的随机 | `Ai/*.cs` 无 `UnityEngine.Random` / `System.Random` / `Random.Range`（TECH_DESIGN 9.3 的扫描只命中一行注释，会被其 `Where-Object` 过滤） |
| 半径唯一真相源 | `Ai/*.cs` 不出现 `22f` / `2.05f` / `1.12f`，也不自己算 girth 曲线；只用 `ISnake.Radius` 与 `GameConfig.Snake.Radius`（原型 `CONFIG.snake.radius` 的等价物） |
| NaN 防御 | `dt` / `speed` 用 `!(v >= 0f)` 判（负值与 NaN 都归 0），避免一次坏数据把摆动相位或路程积分永久打成 NaN |
| 性能 | 每只 AI 每帧最多 3 次 `SelfAvoidance.Clearance`（各 O(Length/2) 次 `GetSegment`），7 只 × 200 节 ≈ 2100 次虚调用/帧，可接受；`FindFood` 每帧最多扫 195 颗食物、候选表复用 `List` 不产生 GC；`AiDebug.Collect` 复用调用方传入的 `List` |

---

## 7. 给后续模块的提醒

### 7.1 已发现的 Core 缺口（**与 AI 模块无关，但会挡住整体编译**）

> **已在 M2 收口（本轮）**：`HazardPoint` 已正式定义在 `Core/HazardPoint.cs`，`AiHazardPoint` 已并入它。
> 下面这段保留为历史记录，现状与改动清单见 **§8.2** 与 `docs/WORLD_NOTES.md` §7。

`Assets/Scripts/Core/FoodField.cs` 引用了 `HazardPoint`（第 100/112/209/223 行），但 `Core/` 下**没有任何文件定义它**（M2 只交付了 FoodField/PowerupField/Ranking/RoundClock 等零件，`GameWorld.cs` 尚未存在）。
本次离线编译用了一个临时桩补齐：

```csharp
namespace PoseSnake.Core { public struct HazardPoint { public float X; public float Y; public ISnake Owner; } }
```

**请世界层（M2 补交 / M6 Boot）把它定义在 Core 里**（按 FoodField 的用法：`X` / `Y` / `Owner`），
或者让 `FoodField` 改吃 `AiHazardPoint`（不推荐：依赖方向会反过来）。
在此之前，工程整体无法通过编译 —— 这不是 AI 模块引入的问题。

### 7.2 世界层必须遵守的 4 条

1. AI 蛇构造时 `turnMul = 个体 skill`，**不要**再乘 `turnFactor`（见 §3.2）。
2. 每帧 `Think` 在 `Snake.Update` 之前；`now` 用模拟时间、`dt` 用物理 dt。
3. `Hazards` 每帧重建、包含所有活蛇（含 AI 自己）、每 2 节一个点。
4. 食物被吃掉时调 `ForgetTarget(food.Id)`，否则 AI 会继续追一颗不存在的食物（原型的 `forgetTarget` 就是干这个的）。

### 7.3 可选调整点（如果手感需要）

| 想要的效果 | 改哪里（都在 Config / AiConstants） |
|-|-|
| AI 更爱冲 / 更保守 | `GameConfig.Ai.Hunt.Ratio` / `AttackRatio` / 风格 `attackMul` |
| 自撞率再降 | `GameConfig.Ai.SelfAvoid.*`（`lookAhead` / `dangerMul` / `escapeTurn`），改完建议重跑离线统计 |
| 高难度 AI 更会保护自己 | 无参数可调：由 `guard` 公式决定（`surv` 拉满 + 守成） |
| 走神更频繁 | `Tuning.AiMistake`（运行时滑块）或 `GameConfig.Ai.Difficulty.LapsePerSec` |
| 蛇形更明显 | `AiConstants.WobbleGain`（0.15）或 `wobbleAmp` 范围（0.35~0.75） |

---

## 8. M2（世界层）补充说明 —— 给 AI 模块的对接记录

> 本节由 M2 追加，不改 §1~§7 的既有内容。完整交付说明见 `docs/WORLD_NOTES.md`。

### 8.1 `GameWorld` 在哪、叫什么

- 文件：`Assets/Scripts/Core/GameWorld.cs`；命名空间 **`PoseSnake.Core`**（TECH_DESIGN 8.2 约定的路径与类型名）。
- 它实现 `PoseSnake.Ai.IAiWorld`，因此该文件有一行 `using PoseSnake.Ai;`。
- **依赖方向**：`World(Core) → Ai → Core`，但 `Ai/*.cs` 里**没有任何一处引用 `GameWorld`**（只认 `IAiWorld`），所以不存在类型层面的循环；静态检查 `Select-String Assets\Scripts\Ai\*.cs -Pattern 'GameWorld'` 为空。
- 若后续拆 asmdef，需要把 `GameWorld` 挪到独立程序集（或把 `IAiWorld` 下沉到 Core）——见 `WORLD_NOTES.md` §9-1。

### 8.2 类型统一：`AiHazardPoint` 已删除，全工程用 `Core.HazardPoint`

| 改动 | 位置 |
|-|-|
| 新增 `public struct HazardPoint { public float X, Y; public ISnake Owner; }` + `(float x, float y, ISnake owner)` 构造 + `Pos` | `Core/HazardPoint.cs`（新文件，34 行） |
| 删除 `AiHazardPoint` 整段（原 8~32 行） | `Ai/IAiWorld.cs` |
| `Hazards` 属性类型 → `IReadOnlyList<HazardPoint>` | `Ai/IAiWorld.cs` 第 32 行 |
| `IReadOnlyList<AiHazardPoint>` → `IReadOnlyList<HazardPoint>` | `Ai/Brain.cs` 第 496 行 |
| `AiHazardPoint hz` → `HazardPoint hz` | `Ai/Brain.cs` 第 502 行 |

除这 5 处类型名/定义外，`Ai/` 下没有任何逻辑改动。`Brain` 只用 `hz.X / hz.Y / hz.Owner`（`Pos` 从未被调用），字段名与语义完全一致，采样密度仍是"每 2 节一个、含头部"，所以 **AI 行为零影响**（M3 的 209 条断言不依赖这个类型名）。理由与验证见 `WORLD_NOTES.md` §7。

### 8.3 `IAiWorld` 的实现口径（6 条，AI 侧可以直接依赖）

| 口径 | 世界层的实现 |
|-|-|
| **蛇列表顺序** | `Snakes` = 真人在前（id 0..n-1）+ AI 在后（id n..7），恒 8 条，含正在复活倒计时的；AI 按引用跳过自己 |
| **危险点采样** | 所有活蛇身体每 2 节一个点（含第 0 节头部），每帧 `Clear()` 后**复用同一个 `List<HazardPoint>`**，`Owner` = 蛇引用（含自己）；AI 斥力与食物刷新共用这一份 |
| **`Time`** | 只累加物理 `dt`（顿帧时一起慢），`realDt` 不进入；与 `game.time` 同口径 |
| **`Tune`** | 每帧从 `TuningStore.Current` 取一份结构体快照，一帧之内不变；拖滑块下一帧生效 |
| **`SpeedOf`** | 返回 `Snake.Speed`（上一帧 `Update` 的结果，与原型 `s.speed` 同一时点）；死蛇返回 0（Brain 会退回 `BaseSpeed`） |
| **`Foods` / `Powerups`** | 只读视图（结构体拷贝），AI 改不到世界；食物被吃时世界层对**所有** Brain 调 `ForgetTarget(food.Id)` |

### 8.4 §7.2「世界层必须遵守的 4 条」的落地情况

1. AI 建蛇 `turnMul = 个体 skill`（`AiIndividual.Roll`），**没有**乘 `turnFactor` —— `GameWorld.BuildSnakes`；离线断言用反射校验了 `turnMul == brain.Skill`。
2. 每帧 `Think` 在 `Snake.Update` 之前；`now` = 模拟时间、`dt` = 物理 dt —— `GameWorld.StepAi`。
3. `Hazards` 每帧重建、包含所有活蛇（含 AI 自己）、每 2 节一个点 —— `GameWorld.RebuildHazards`。
4. 食物被吃掉时调 `ForgetTarget(food.Id)` —— `GameWorld.EatOne`。

额外：AI 死亡期间不调 `Think`（`RespawnLeftSec > 0` 时直接跳过），到点重生时调 `Brain.ResetForNewRound()`；`Brain` 的 `IReadOnlyList<HazardPoint>` 类型不再需要 AI 侧自己定义任何危险点类型。

### 8.5 世界层观察到、AI 侧后续可能要处理的点

- **`Mistake` 需要外部注入展示层**：`ISnake` 上没有 `mistake` 字段（M3 §4.3 已说明），世界层的 `RosterSnapshot` 里留了 `Mistake` 字段，但由 Boot 每帧用 `AiDebug` / `Brain.Mistake` 调 `GameWorld.SetMistake(id, value)` 写入。如果 M6 忘了这一步，HUD 上的 "?" 永远是 false。
- **AI 出生 / 重生也是"世界层决定"**：`SpawnPlanner` 保证离活蛇足够远（≥900 / ≥1200，50 次失败退中心 ±300）与朝向朝世界中心 ±0.85；AI 侧不需要、也不应该自己挑出生点。
- **`Brain.Style` 与蛇头 key 是两套独立洗牌**，世界层分别用 `AiRoster.AssignStyles` / `AssignHeadStyles` 各洗一次，顺序与 §3.2 一致（先风格 4 次随机、再蛇头 8 次）。
