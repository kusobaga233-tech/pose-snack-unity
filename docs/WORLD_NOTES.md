# 世界与单局规则交付说明（M2 · GameWorld）

> 对应原型：`pose-snake/js/game.js`（1193 行，逐段对照）。
> 代码位置：`Assets/Scripts/Core/`，命名空间 **`PoseSnake.Core`**。
> 本文件只描述 M2（世界与单局规则）这个模块；AI 侧口径见 `docs/AI_NOTES.md`，GDD 见 `docs/GDD.md`。

---

## 1. 文件清单与放置位置

### 1.1 新增文件

| 文件 | 类型 | 行数 | 玩法职责 | 对应原型 |
|-|-|-|-|-|
| `Core/HazardPoint.cs` | `HazardPoint` | 34 | 危险点（身体采样点）：给 AI 探路、给食物刷新判重 | `game.js` 565-576 `rebuildHazards` |
| `Core/GameWorld.cs` | `GameWorld`（实现 `IAiWorld`） | 1300 | 世界唯一实体：蛇群、帧序、碰撞落地、复活、食物/道具维持、倒计时、结算、历史最长 | `game.js` 整个 `Game` 类 |
| `Core/SpawnPlanner.cs` | `SpawnPlanner` | 87 | 出生点 / 复活点规划与"朝世界中心"朝向 | `game.js` 262-265、1149-1174 |
| `Core/RosterSnapshot.cs` | `RosterEntry` / `RosterSnapshot` | 202 | M5/M6 的展示快照（颜色/名字/节数/复活状态/风格/蛇头/走神/增益） | GDD 3.10、TECH_DESIGN 8.2 |
| `Core/WorldConstants.cs` | `WorldConstants` | 108 | `game.js` 里硬编码、没进 `config.js` 的世界层数值（逐条带行号） | `game.js` 多处 |
| `Core/WorldTypes.cs` | `WorldState` / `WorldEventKind` / `WorldEvent` / `RoundResult` / `IBestLengthStore` / `PlayerPrefsBestLengthStore` / `MemoryBestLengthStore` | 224 | 世界层对外的小类型：状态、给表现层的事件、结算结果、历史最长存档 | `game.js` 53、419-437、427-436 |

### 1.2 改动文件（只增补，不改已有公开签名）

| 文件 | 改了什么 | 原因 |
|-|-|-|
| `Core/Snake.cs` | 新增 `public void RefreshPeakLength()`（第 247 行后） | M2 的帧末统计需要一个显式落点；`PeakLength` 在 `ISnake` 上只读 |
| `Ai/IAiWorld.cs` | 删掉 `AiHazardPoint` 定义；`Hazards` 属性类型改为 `IReadOnlyList<HazardPoint>` | 见 §7「跨模块类型统一」（父任务授权） |
| `Ai/Brain.cs` | 第 496、502 行类型名 `AiHazardPoint` → `HazardPoint`（仅类型名，逻辑零改动） | 同上 |

### 1.3 命名空间为什么仍是 `PoseSnake.Core`

- TECH_DESIGN 8.2 明确写的是 `Core/GameWorld.cs`，M5/M6 的依赖表也按 `GameWorld` 这个类型名写的，所以**文件位置不变**。
- `GameWorld` 需要实现 `PoseSnake.Ai.IAiWorld` 并使用 `Brain`，因此 `Core/GameWorld.cs` 里有一行 `using PoseSnake.Ai;`。这是**单向端口**：AI 侧只认 `IAiWorld`，从不反向引用 `GameWorld`（`Assets/Scripts/Ai` 下搜不到 `GameWorld`），不存在循环依赖；`Assets/Scripts/Config` 也没有任何跨模块引用（TECH_DESIGN 9.5 的两条静态检查均通过）。
- 如果后续要给 `Ai` 拆 asmdef，需要把 `GameWorld` 挪到独立的 `PoseSnake.World` 程序集（或把 `IAiWorld` 下沉到 Core）。**这是唯一需要提前决定的遗留项**，见 §9-1。

### 1.4 关于 `.meta`

没有手写 `.meta`（TECH_DESIGN 风险 R6 明确禁止）：新增的 6 个 `.cs` 由 Tuanjie 导入时自动生成 meta。用户下次切回编辑器会看到 6 个新 meta，这是预期行为。

---

## 2. `game.js` 规则 → 实现位置（逐条对照）

### 2.1 构造 / 建蛇 / 重置

| `game.js` | 规则 | 实现位置 |
|-|-|-|
| 46-100 | 构造：世界尺寸、state、time、bestLength、roundRnd、roundLeft、snakes/brains/foods/powerups/hazards、camTarget | `GameWorld..ctor`（`_time`/`_state`/`_roundRng`/`_clock`/`_hazards`/`_camTargets`） |
| 53 | `state: ready / playing / finished` | `WorldState` + `GameWorld.State` |
| 61-64 | 历史最长长度 ≥ 起始 16 节 | `GameWorld..ctor` 的 `Mathf.Max(StartSegments, store.Load(...))` |
| 69-73 | `roundIndex` / `roundRnd` / `roundLeft` / `ranking` / `roundResult` | `_roundIndex` / `_roundRng` / `_clock` / `_settlement` / `_result` |
| 85 | 食物补充冷却 | `FoodField.SpawnCooldownLeft` |
| 91-92 | 道具随机流 / 磁铁认领表 | `RngStreams.Powerup` + `FoodField.BeginMagnetFrame` |
| 94 | `hazards` | `_hazards`（每帧复用同一个 List） |
| 96 | `camTarget` | `GameWorld.CamTarget`（= `_camTargets[0]`） |
| 109-146 | `buildSnakes`：真人 id 0..n-1，AI 补满 8 条，AI 配色 `AI_COLORS[i%8]`、`speedMul` | `GameWorld.BuildSnakes`（颜色取 `GameConfig.Palette.AiColors`） |
| 142 | `speedMul = 1 - randRange(-1,1) × speedJitter` | `AiIndividual.Roll`（世界层建蛇时调用） |
| 148-156 | 真人出生点：世界中心，双人左右分开 620 | `GameWorld.PlayerSpawnPoint` + `WorldConstants.PlayerSpawnGap` |
| 158-163 | 每条真人一个相机注视点 | `_camTargets` |
| 171-178 | `setPlayerCount(1/2)`：重建蛇群并重置 | `GameWorld.ChangePlayerCount` |
| 181-256 | `reset()`：清空、统计归零、真人固定出生点、AI 撒远处、brain 重置、风格洗牌、蛇头洗牌、铺食物、铺道具 | `GameWorld.Reset`（逐段对应，见 §2.2） |
| 195-196 | 局序号 +1、单局流重新播种 | `_roundIndex++` + `_roundRng.Seed = RngStreams.RoundSeedFor(_roundIndex)` |
| 198-205 | 本局统计归零（kill/food/death/peak/style/mistake） | `Reset` 里的逐蛇归零 + `ResetPeakLength` |
| 208-216 | 真人 `reset(x,y,0,16)`，免疫/冻结清零，相机指到出生点 | `Reset` 的真人段 |
| 220-229 | AI：`spawnPoint(900)` + `inwardHeading` | `SpawnPlanner.SpawnPoint` + `SpawnPlanner.InwardHeading`（`AiInitialSpawnMinDist`） |
| 233 | `brain.resetForNewRound()` | `Reset` 的 `_brains[i].ResetForNewRound()` |
| 235 | `assignStyles` | `AiRoster.AssignStyles(_roundRng, aiCount)` + `Brain.SetStyle` |
| 237 | `assignHeadStyles` | `AiRoster.AssignHeadStyles(_roundRng, aiCount, _tuning.HeadStyleOn)` |
| 240-242 | 铺满 195 颗食物、冷却归零 | `FoodField.Reset` + `FillInitial`（**先** `RebuildHazards`，见 §4.4） |
| 244-246 | `camTarget` = 玩家头、`rebuildHazards` | `Reset` 末尾 + `RebuildHazards` |
| 249-255 | 道具流重播种、铺满 7 个 | `PowerupField.Reset` + `FillInitial` |
| 262-265 | `inwardHeading`：朝世界中心 ±0.85rad | `SpawnPlanner.InwardHeading` |
| 272-283 | `freezeSec()` / `applySpawnFreeze` | `TuningRules.FreezeSeconds` + `ISnake.SetFreeze` |
| 286-296 | `start()`：reset + 玩家 1.4s 无敌 + 静止保护 + state=playing | `GameWorld.Start` |
| 306-313 | `roundRandom()`（xorshift32） | `DeterministicRng`（`_roundRng`） |
| 316-328 | 风格池 Fisher-Yates + `pool[i%len]` 顺次 | `AiRoster.AssignStyles` |
| 339-360 | 蛇头池 Fisher-Yates + 取前 7 不重复 | `AiRoster.AssignHeadStyles` |
| 368-394 | `rankSnapshot()`：按长度降序 + 四级裁决 + 死亡长度 0 | `GameWorld.RefreshRanking` + `Ranking.SortAndRank` |
| 397-412 | `liveRanking` / `playerRank` / `rankOf` | `GameWorld.LiveRanking` / `RankOf` / `RowOf` |
| 419-437 | `finishRound()`：冻结 + 8 列快照 + `roundResult` | `GameWorld.FinishRound` + `RoundResult` |

### 2.2 每帧 `update()` 的 9 段（`game.js` 450-545 → `GameWorld.TickCore`）

| `game.js` | 规则 | 实现位置 |
|-|-|-|
| 459-466 | **4.1** 倒计时（realDt）；到点 `finishRound()` 并 `return` | `_clock.Tick(rdt)` + `EmitLastCall` + `FinishRound` |
| 468-469 | **4.2** `time += dt`、`rebuildHazards()` | `_time += sdt` + `RebuildHazards` |
| 472 | 所有蛇 `tickBuffs(realDt)`（复活/冻结/无敌/增益） | `ISnake.TickRealTime(rdt)` 循环 |
| 475-495 | **4.4** 真人：存活 → `update(dt, control)`；死亡 → `respawnTimer -= realDt` 到点复活 | `StepPlayers` + `ResolvePlayerControl` + `RespawnPlayer` |
| 498-509 | **4.5** AI：死亡 → 复活计时；存活 → `think` 再 `update` | `StepAi` + `RespawnAI` |
| 512 | **4.6** `resolveCollisions()` | `StepCollisions`（`CollisionRules.Resolve`）+ `SettleDeath` |
| 517 | **4.7a** `applyMagnets(dt)` | `StepMagnets` + `FoodField.BeginMagnetFrame/TryMagnetPull` |
| 518 | **4.7b** `collectPowerups()` | `StepPowerupPickups` + `PowerupField.TryCollect` |
| 519 | **4.7c** `eatFood()` | `StepEatFood` + `FoodField.CollectEaten` + `EatOne` |
| 520 | **4.7d** `ensureFood(realDt)` | `FoodField.Ensure` |
| 521 | **4.7e** `ensurePowerups(realDt)` | `PowerupField.Ensure` |
| 523-531 | **4.8** 相机注视点 = 真人蛇头（死亡停在原地） | `StepCameraTargets` |
| 533-544 | **4.9** 峰值长度 / 历史最长长度 | `StepStats`（`RefreshPeakLength` + 存档） |
| 548-562 | `updatePlayerLookAt`（玩家眼睛看向最近食物） | **不做**：纯表现，交给 M5（世界层不存 `lookAt`） |

### 2.3 碰撞裁决（`game.js` 581-799）

| `game.js` | 规则 | 实现位置 |
|-|-|-|
| 588-595 | 阶段 1：墙 + 自撞（玩家 9/0.62、AI 12/0.45），死亡先 `clampToWorld` | `CollisionRules.ResolveWallAndSelf`（M1 已实现，M2 直接复用） |
| 610-664 | 阶段 2：头撞头，判定圈 = 双方半径均值 × 2.05，双方 `charge ≥ 0.55` 判正面，长的吞并 / 等长双亡 / 否则主动方死 | `CollisionRules.ResolveHeadOn` |
| 673-696 | 阶段 3：头撞别人躯干（对方半径 × 0.78，从第 2 节起，跳过对方头部判定圈） | `CollisionRules.ResolveBodyHit` |
| 704-707 | `headOnEat`（长的吞短的） | 由 `CollisionRules` 产出 `HeadOnSwallow + Eaten=true`，世界层 `SettleDeath` 结算 |
| 720-746 | `rewardKill`：成长 / 击杀数 / 脉冲 / 500ms 无敌 / 玩家「吞并！」 | `GameWorld.RewardKill`（成长、击杀数、脉冲）+ `WorldEvent`（飘字）；无敌由 `CollisionRules.KillSnake` 当场挂 |
| 754-799 | `killSnake`：读输家长度 → 散落食物 → 特效 → 死亡计数 → 统一奖励 → 清空身体 | `CollisionRules.KillSnake`（读长度/清身体/记死亡/挂无敌）+ `SettleDeath`（散落、事件、奖励） |
| 762-765 | 散落最多 64 点、颜色沿用该蛇 | `FoodField.ScatterBody` + `GameConfig.Food.ScatterMax` |
| 777-786 | 飘字：玩家「阵亡 / 被吃掉了」、撞死玩家「击杀」 | `SettleDeath` 里的 `WorldEvent`（文案在 `WorldConstants`） |

### 2.4 复活（`game.js` 802-828）

| `game.js` | 规则 | 实现位置 |
|-|-|-|
| 802-815 | 玩家复活：`spawnPoint(1100)` + 朝中心 ±0.85 + 1.4s 无敌 + 静止保护 + 相机瞬移 + 飘「复活」 | `RespawnPlayer` |
| 818-828 | AI 重生：`spawnPoint(1200)` + 900ms 无敌 + 静止保护 + `brain.resetForNewRound` | `RespawnAI` |
| 1149-1174 | `spawnPoint`：边界内缩 280、50 次尝试、失败退中心 ±300 | `SpawnPlanner.SpawnPoint` |

### 2.5 道具（`game.js` 838-959）

| `game.js` | 规则 | 实现位置 |
|-|-|-|
| 848-857 | `makePowerup`：类型配色/标签/时长/图标种子 | `PowerupField.MakeEntry` |
| 860-880 | `randomPowerupPos`：离边界 ≥180、离蛇头 ≥160、12 次 | `PowerupField.RandomPosition` |
| 883-894 | `randomPowerup`：优先补场上较少的一类 | `PowerupField.PickType` |
| 900-910 | `spawnPowerup`（调试入口） | `PowerupField.SpawnAt` |
| 913-924 | `ensurePowerups`：被拿后隔 5 秒补一个，满员时倒计时压回 5 | `PowerupField.Ensure` |
| 930-959 | `collectPowerups`：拾取半径 = 半径 + 30；冻结不拾；一帧最多一个；AI 也能拾取 | `StepPowerupPickups` + `PowerupField.TryCollect` |
| 966-996 | `applyMagnets`：物理 dt、半径 300、吸速 620、保底 55%、一帧一颗只被认领一次 | `StepMagnets` + `FoodField.TryMagnetPull` |

### 2.6 食物（`game.js` 1002-1143）

| `game.js` | 规则 | 实现位置 |
|-|-|-|
| 1002-1012 | `makeFood`：半径 24 / 金果 ×1.22、6 色、5 表情、金果固定色与 wide | `FoodField.MakeEntry` |
| 1015-1038 | `randomFood`：离边界 90、离蛇身 70、10 次尝试、金果 8% | `FoodField.SpawnRandom` + `Food.BigChance` |
| 1041-1103 | `eatFood`：吃判定 = 半径 + 食物半径 × 0.82；玩家整数成长、AI 折扣 + 领跑压制；脉冲、统计、忘目标 | `StepEatFood` + `EatOne` + `FoodField.CollectEaten` |
| 1061-1079 | AI 吃豆折扣 `1-(1-0.60)×pressure`、领跑额外 `0.30×pressure×edge`（小数累积） | `EatOne`（`GameConfig.Ai.FoodMul` / `Ai.Leader`） |
| 1112-1143 | `ensureFood`：0.2s / 批 8、超过 195+70 清离相机最远的一颗 | `FoodField.Ensure` |
| 1177-1192 | `playerRespawnIn` / `playerFreezeIn` / `aliveOpponents` | 用 `ISnake.RespawnLeftSec` / `FreezeLeftSec` / `RosterSnapshot` 现读，不另存字段 |

### 2.7 排名 / 结算 / 历史最长

| `game.js` | 规则 | 实现位置 |
|-|-|-|
| 368-394 | 排名口径：长度降序 → 死亡少 → 吞并多 → 峰值长 → id 小；死亡长度记 0 | `GameWorld.RefreshRanking` + `Ranking.Compare` |
| 419-437 | 时间到：冻结、8 列快照、`roundResult`（名次 / 获胜 / 历史最佳 / 模式 / 时长） | `FinishRound` + `RoundResult` |
| 535-544 | 帧末统计：峰值长度 + 真人历史最长（双人取最长） | `StepStats` |

---

## 3. 公开面（给 M5 / M6）

### 3.1 `GameWorld` 的创建与驱动

```csharp
// 创建（1 或 2 位真人；场上恒定 8 条蛇）
GameWorld world = new GameWorld(playerCount);              // TuningStore.Current + PlayerPrefs 存档
// 或注入：new GameWorld(playerCount, TuningStore.Current, new PlayerPrefsBestLengthStore())
world.Start();                                             // Ready → Playing（给真人挂 1.4s 无敌 + 0.5s 静止保护）
```

### 3.2 每帧驱动（与 TECH_DESIGN 4.4 的主循环一一对应）

```csharp
float realDt = Mathf.Min(now - last, 0.05f);   // 真实帧间隔
float dt     = paused ? 0f : realDt * fxTimeScale;   // 顿帧只缩物理

// 1) 输入：每个真人一份 PoseSignal（Boot 从 IPoseSource 取）
PoseSignal[] signals = new PoseSignal[playerCount];
for (int i = 0; i < playerCount; i++) signals[i] = poseSources[i].Sample(realDt);

// 2) 世界：内部帧序固定（倒计时→玩家→AI→碰撞→磁铁→道具→吃食→补食→相机→统计）
world.Tick(realDt, dt, signals);

// 3) 本帧事件（爆点 / 飘字 / 拾取 / 最后 10 秒 / 结算），每次 Tick 后消费一次
for (int i = 0; i < world.Events.Count; i++)
{
    WorldEvent e = world.Events[i];
    switch (e.Kind) { /* Fx / FloatTextLayer / HUD，按 e.Level + e.Own 决定屏幕反馈 */ }
}

// 4) 相机：双人各一份注视点（死亡停在原地，复活瞬移）
Vector2 cam = world.CamTargets[playerIndex];

// 5) HUD：展示快照（已排序的实时榜 + 走神标记）
IReadOnlyList<Ranking.Row> board = world.LiveRanking;      // 每帧重算、行对象复用（不要缓存）
int myRank = world.RankOf(world.Player1);
List<Ranking.Row> frozen = world.RankSnapshot();           // 需要长期持有时用这个（深拷贝 8 行）
List<AiDebug> aiRows = AiDebug.Collect(world.Brains);      // M6 自己调用
for (int i = 0; i < aiRows.Count; i++) world.SetMistake(aiRows[i].SnakeId, aiRows[i].Mistake);
```

### 3.3 结算 / 再来一局

```csharp
if (world.IsFinished)                 // 时间到的那一帧就已经冻结并生成快照
{
    RoundResult r = world.Result;     // Total / Rows(8 列) / Players(全部真人) / Player(名次最好的真人) / Player1 / PlayerRank / Won / BestLength
    // 播结算演出（M5 的 ResultStage），任何时刻可以 world.Start() 再来一局
}
```

### 3.4 暂停 / 无尽模式 / 双人

- **暂停**：不要调 `Tick` —— 倒计时、复活、静止保护、道具时长全部自然冻结（这就是全部计时走 realDt 的原因）。
- **无尽练习**：`GameConfig.Round.Mode = "endless"` 时 `RoundClock.Timed = false`，世界永不到点，其余规则不变。
- **双人**：`signals` 数组长度不足时，右半屏自动退回第 0 份（绝不让 P2 变成 NaN 方向）；`ChangePlayerCount(2)` 只能在非 Playing 状态调用（局内调等于换一局，世界回到 Ready）。
- **调试快照**：`world.Roster`（`RosterEntry`：颜色/名字/节数/复活状态/风格/蛇头/增益/走神）与 `world.RankSnapshot()`（深拷贝，可长期持有）。

### 3.5 事件 → 屏幕反馈映射（`FxLevel` 契约的落地点）

| `WorldEventKind` | `Level` | `Own` | 建议表现 |
|-|-|-|-|
| `Food` | `FxLevel.Food` | 吃的是玩家 | 粒子 + `Fx.Impact.Food`（震屏 5 / 闪白 0.09 / 推镜 1%） |
| `BigFood` | `FxLevel.BigFood` | 同上 | 更大的粒子 + `Impact.BigFood`（含 0.05s 顿帧） |
| `Kill` | `FxLevel.Kill` | 恒 true（只有玩家击杀才有） | `Impact.Kill`（顿帧 0.14s）+ 死者位置爆点 |
| `Death` | `FxLevel.Death` | 死的是玩家 | `Impact.Death`（顿帧 0.16s）+ `BodyPoints` 沿蛇身炸开 |
| `Pickup` | — | 拾取的是玩家 | 图标色 + `"加速 5s"` 飘字（`DurationSec`） |
| `FloatText` | — | 恒 true | `Text` / `Color` / `Position` |
| `LastCall` | — | true | 最后 10 秒提示（每局一次） |
| `RoundOver` | — | true | 切结算页 |

> AI 之间的事件 `Own = false`：只出粒子 / 飘字，**不允许**震屏、闪白、推镜、顿帧（同类反馈取最大值，不叠加）。

---

## 4. 与 `game.js` 的偏差（知情清单）

| # | 原型做法 | 本工程做法 | 影响 / 原因 |
|-|-|-|-|
| 1 | `killSnake` 里当场 `grow` + 记击杀，同一帧后续碰撞看到的是新长度 / 新半径 | `CollisionRules` 只裁决（不奖励），世界层在三个阶段跑完后按事件顺序结算成长 | 同一帧"连杀链"的半径 / 长度判定会差一帧。**这是 M1 冻结契约划的边界**（`CollisionRules` 头注释明确"成长留给世界层"）；实际触发概率极低，若要逐位一致需要改 `CollisionRules` |
| 2 | `Math.round`（.5 向上） | `GameWorld.RoundHalfUp`（`floor(v+0.5)`） | `Mathf.RoundToInt` 是银行家舍入（4.5→4），AI ×0.30 会踩到 .5（15×0.3=4.5），会平白少长 1 节 |
| 3 | 冻结 / 无敌用 `performance.now()` 墙钟 | `ISnake.TickRealTime(realDt)` 累减 | TECH_DESIGN 4.3 的知情差异：暂停时冻结计时（GDD「暂停时倒计时冻结」） |
| 4 | 铺食物时用的是**上一局**的危险点表 | 先 `RebuildHazards` 再 `FillInitial` | `FoodField` 的约定；首局也会遵守"离蛇身 70" |
| 5 | 食物 / 散落用 `Math.random()` | `RngStreams.Food`（固定种子）；出生点 / 朝向 / 洗牌用单局流；AI 决策每只一条流 | TECH_DESIGN 5.1：可复现优先（已知差异） |
| 6 | 领跑压制的参照长度 = `players[0]` | 所有真人蛇里**最长**的一条 | 双人模式用 P1 当基准对 P2 不公平；单人模式两者完全等价 |
| 7 | `roundResult.player` = 名次最好的真人 | 已按原型修正：`Player` / `PlayerRank` / `Won` 指名次最好的真人；`Players` 保留全部真人；新增 `Player1` / `PlayerOf(index)`（见 §4.1） | — |
| 8 | `snake.lookAt`（玩家眼睛看向最近食物，520px） | 世界层不做 | 纯表现，M5 从 `world.Foods` 自己算；`ISnake` 也没有这个字段 |
| 9 | `game.score` / `game.kills`（内部累计统计） | 世界层不维护 | GDD 3.10-II：分数 / 击杀总数不进 HUD、不参与排名；单蛇 `Kills` 仍在 `ISnake` 上 |
| 10 | 双人互撞同归于尽只飘一次「同归于尽」 | 两个死者各飘一次（"阵亡" + "同归于尽"），共 2 次 | `CollisionRules` 产出两条 `HeadOnTie` 事件，世界层按事件逐条落地；单人模式与原型一致 |
| 11 | 没有任何信号时 `if (!sig) continue`：连复活计时都不走 | 没有信号 → `ControlInput.None`（直行），复活照常推进 | `ControlInput.None` 的契约语义就是"保持朝向与上一帧速度直行"；原型这条会让死亡玩家永远不复活 |
| 12 | AI 决策流 = 全局 `Math.random()` | 每只 AI 一条 `DeterministicRng`，种子取**建蛇那一局**的 `roundIndex` | 个体差异与累计统计跨局保留（与原型一致）；见 §9-1 |

### 4.1 C2 修正：`RoundResult.Player` 的口径

**改了什么**

| 字段 | 旧口径（C2 前） | 新口径（与原型 `game.js` `finishRound()` 一致） |
|-|-|-|
| `Player` | 恒指玩家 1 | **名次最好的那位真人**（原型 `ranking.filter(isPlayer)[0]`） |
| `PlayerRank` | 玩家 1 的名次 | `Player.Rank`（名次最好的真人的名次；没有真人时兜底 `Total`） |
| `Won` | 玩家 1 是否第 1 | `Player.Rank == 1` |
| `Players` | 全部真人行，按名次升序 | **不变**（双人 2 行，结算页 8 列仍由 `Rows` 给全） |
| `Player1`（新增） | — | 玩家 1（`PlayerIndex == 0`）那一行；双人 HUD 的「你」标签 / 各自名次用它 |
| `PlayerOf(index)`（新增） | — | 按真人序号取行（0 = 玩家 1、1 = 玩家 2），双人结算页高亮自己那一格用 |

实现位置：`Core/GameWorld.cs` `FinishRound()` 里 `_playerRows` 已随 `_settlement` 按名次升序，直接取 `_playerRows[0]` 作为 `bestPlayer`；玩家 1 另按 `PlayerIndex == 0` 单独查找。`Core/WorldTypes.cs` 只做字段语义修正与增补，没有改任何已有签名。

**为什么改**

- 原型 `roundResult.player` 取的是 `mine[0]`，即**名次最好的真人**；旧实现恒指玩家 1，单/双人结算标题会算错人，双人时更会把「两人里更好的那位」与「玩家 1」混为一谈。
- `Players` 仍保留全部真人，`Rows` 仍是完整 8 列：双人结算要 8 列全显示、各自高亮，不受 `Player` 口径影响。
- HUD 的「我的名次」一直用各自 `Ranking.Row.Rank`（`GameWorld.RankOf`），不依赖 `Player`；所以这次只改结算语义，不动 HUD 口径。

**断言（本轮 3 个场景，全部通过）**

1. 1 真人（id 0）第 3、AI 第 1/第 2：`Player.Id == 0`、`Player.Rank == 3`、`PlayerRank == 3`、`Won == false`、`Player == Rows[2]`。
2. 双人分列第 2 / 第 5：`Player` 指第 2 那位（玩家 1），`PlayerRank == 2`、`Won == false`；`Players[0].Rank == 2`、`Players[1].Rank == 5`、`PlayerOf(1).Rank == 5`。
3. 双人 P2 冠军、P1 第 4：`Player` 切到玩家 2（`Rank == 1`、`Won == true`），`Player1` 仍指玩家 1（`Rank == 4`），两者不是同一行。

> 回归：原有 `WorldTests` 285 条断言仍全绿（C2 只改结算行指针，不改排名与长度）。

---

## 5. 与 GDD 的偏差 / 需要 GDD 确认的措辞

| # | GDD 原文 | 实际实现 | 建议 |
|-|-|-|-|
| 1 | 3.11「复活点永远选在离所有活蛇足够远的位置（玩家 ≥1100、AI ≥1200）」 | `spawnPoint` 的 50 次尝试在 8 蛇场上几乎**必然全部失败**：7 个半径 1100 的禁选圆面积 ≈ 26.6M px²，是世界面积（12.96M px²）的 **2.05 倍**。实测玩家复活点离最近活蛇 **900.5**（走的是"中心 ±300"兜底） | 文案改成"尽量 ≥1100，50 次失败退到世界中心 ±300"；或者把半径降到 ~700 才可能真正生效 |
| 2 | 3.6-I「吃判定半径 = **蛇头**当前半径 + 食物半径 × 0.82」、3.7-II「拾取半径 = **蛇头**半径 + 30」 | 用的是 `ISnake.Radius` = `SnakeRadius(节数)`（**身体**半径），没有 ×1.12 | 与原型 `game.js` 1056 / 938 行一致（原型也用 `snakeRadius`）。GDD 的"蛇头半径"应改为"蛇身半径"，否则读文档的人会以为判定宽了 12% |
| 3 | 3.6-II「视觉半径 = 判定半径」 | 一致（`SnakeRadius` 是唯一真相源，五处判定全用它） | — |
| 4 | 3.4「信号不足时右半屏退回玩家 1」 | 一致（`ResolvePlayerControl` 回退第 0 份） | — |
| 5 | 3.9-I「到点立刻冻结并结算，不管是否在复活 / 保护期」 | 一致（倒计时在帧首，`Expired` 直接 `FinishRound` 并 return） | — |
| 6 | 3.5-III「撞墙 / 自撞 / 同归于尽无奖励」 | 一致（`Killer == null` → 不成长、不计击杀） | — |
| 7 | 3.12-I「无尽练习档完全跳过计时与结算」 | 一致（`RoundClock.Timed = false`） | — |

### 5.1 一句话总结

> 规则层面与 GDD 3.1~3.7、3.9~3.11 **逐条对齐**；真正的偏差只有两条：**复活距离数值在当前世界尺寸下不可达**（走兜底）与**"蛇头半径"的措辞**（实现用身体半径）。其余差异都是 TECH_DESIGN 已登记的知情差异（墙钟 → realDt、随机流、M1 契约边界）。

---

## 6. `IAiWorld` 实现要点（AI 依赖的 6 个口径）

| # | 口径 | 本工程的做法 | 为什么必须这样 |
|-|-|-|-|
| 1 | **蛇列表顺序** | `Snakes` = 真人在前（id `0..n-1`）、AI 在后（id `n..7`），恒 8 条，**含正在复活倒计时的** | `Brain` 遍历时按 `ReferenceEquals(Owner, self)` 跳过自己；顺序还决定"同一帧谁先被 AI 当目标"。与 `game.js` 的 `this.snakes` 顺序逐位一致 |
| 2 | **危险点采样** | 所有活蛇身体**每 2 节取一个点（含第 0 节头部）**，每帧 `Clear()` 后**复用同一个 `List<HazardPoint>`** | AI_NOTES §5：采样步长必须是 2，否则斥力手感与原型不同；每帧 `new` 会直接变成 GC 压力（7 只 AI × 每帧遍历几百点） |
| 3 | **`Time`** | 只累加物理 `dt`（顿帧时也变慢），从不累加 realDt | `Brain` 的所有计时（反应间隔 / 走神 / 锁定 / 黑名单 / 抖动）都以它为准，与 `game.time` 同口径 |
| 4 | **`Tune`** | 每帧从 `TuningStore.Current` 取一份 `Tuning` **结构体快照**，一帧之内不会变 | 拖难度滑块下一帧生效；结构体按值传递，斜杠面板改不到"这一帧读到一半" |
| 5 | **`SpeedOf`** | 返回 `Snake.Speed`（上一帧 `Update` 的结果，与原型 `s.speed` 同一时点）；死蛇返回 0 | `Brain` 用它做拦截点预判与防绕圈的"路程积分"；返回 0 时 Brain 会退回 `BaseSpeed` |
| 6 | **`Foods` / `Powerups` 可改性** | **只读**（`IReadOnlyList<FoodEntry>`，结构体拷贝）；AI 不可能删食物、改位置、改道具 | 原型 `findFood` 只读；食物被吃掉时由世界层对**所有** Brain 调 `ForgetTarget(food.Id)`（AI_NOTES §7.2-4），否则 AI 会追一颗不存在的食物 |

补充口径（不是 6 条但也影响 AI）：

- `Hazards[i].Owner` 是**蛇引用**（`ISnake`），包括 AI 自己；`Owner == null` 时 Brain 按"别人"处理（畏强风格拿不到长度比较）。
- `Brain` 每帧只被调一次：**`Think` 在 `Snake.Update` 之前**，`dt` 与 `Update` 同一个；死亡期间不调 `Think`。
- AI 的 `turnMul` = 个体 `skill`（`AiIndividual.Roll`），**绝不**再乘 `turnFactor`；难度因子由 `Brain` 放进 `ControlInput.TurnEase`（AI_NOTES §3.2）。断言 §8.3 用反射校验了这一点。
- AI 重生时调 `Brain.ResetForNewRound()`（清目标 / 决策缓存 / 走神 / 绕圈窗口 / 自避让偏好）。
- `Brains` 暴露给 M6 做调试快照（`AiDebug.Collect(world.Brains, list)`），世界层不读 `Brain` 的内部状态做规则。

---

## 7. 跨模块类型统一：`HazardPoint`

### 7.1 问题

M2 上一轮交付的 `Core/FoodField.cs` 引用了 `HazardPoint`（第 100 / 112 / 209 / 223 行），但 `Core/` 下没有定义 —— 用真实 Tuanjie 编辑器编译时是 **21 条 `CS0246`**，整个工程过不了。同时 M3 在 `Ai/IAiWorld.cs` 里自己定义了 `AiHazardPoint`（同一个概念的第二套类型），所以 AI 侧能过、Core 侧不能过。

### 7.2 改动（唯一一次跨模块边界修改，父任务授权）

| 文件 | 改动 |
|-|-|
| `Core/HazardPoint.cs`（新增） | `public struct HazardPoint { public float X; public float Y; public ISnake Owner; }` + `(float x, float y, ISnake owner)` 构造 + `Vector2 Pos`。字段名保持 `X` / `Y` / `Owner` |
| `Ai/IAiWorld.cs` | 删掉 `AiHazardPoint` 整段定义（原第 8~32 行）；`Hazards` 属性类型 → `IReadOnlyList<HazardPoint>`（现第 32 行）；注释加一句指向本文件 |
| `Ai/Brain.cs` | 第 496 行 `IReadOnlyList<AiHazardPoint>` → `IReadOnlyList<HazardPoint>`；第 502 行 `AiHazardPoint hz` → `HazardPoint hz`。**除类型名外零改动** |

### 7.3 为什么对 AI 行为零影响

1. `Brain` 只用到 `hz.X` / `hz.Y` / `hz.Owner` 与 `ReferenceEquals(hz.Owner, s)`；两套类型的字段名、类型、语义完全相同。
2. `AiHazardPoint.Pos` 在 `Brain` 里从未被调用（`grep` 可证），新的 `Pos` 只是保留同名便利属性。
3. 采样密度 / 顺序不变：世界层仍然 `k += 2`、含第 0 节、按 `_snakes` 顺序追加 —— 只是同一个循环里同时喂给 `FoodField`。
4. 编译期全量校验通过（§8.1），《AI 模块 209 条断言》不依赖这个类型名，语义未变。

### 7.4 为什么不再保留两套类型

`FoodField` 想要的是"Core 的危险点"，AI 想要的是"世界的危险点" —— 同一个东西。两套类型会让"每帧重建一次"变成"重建两次"或"一次类型转换"，而 `Core` 不能引用 `Ai`（依赖方向会反过来）。统一到 Core 之后：世界层只建**一份**表，AI 与食物刷新共用（`GameWorld.Hazards`）。

---

## 8. 自检结果（没有编辑器）

### 8.1 离线编译：0 error / 0 warning

- 编译器：系统 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`（C# **5**，比 Tuanjie 的 C# 9 更保守）。
- 引用：Tuanjie `2022.3.61t9` 的真实程序集 —— `NetStandard/ref/2.1.0/netstandard.dll` + `NetStandard/compat/2.1.0/shims/netfx/{mscorlib,System,System.Core,System.Xml}.dll` + `Managed/UnityEngine/UnityEngine.CoreModule.dll`（+ UI / UIModule / IMGUI / TextRendering / InputLegacy）+ 工程 `Library/ScriptAssemblies` 里的 `UnityEngine.UI.dll` 与 SDK 程序集（`YoudooGame.*`，`Input/SdkPoseSource.cs` 需要）。
- 编译单元：`Assets/Scripts` 下**全部 41 个真实源文件**（Config 3 + Core 17 + Ai 10 + Input 8 + Presentation 1 + UI 2，含本轮新增 6 个），不是只挑子集。
- 结果：`-target:library -langversion:5 -warn:4` → **0 error / 0 warning**。
- 用真实 UnityEngine 程序集而不是桩：能同时证明"API 签名正确"与"没有被引用但未定义的类型"（原来的 21 条 `CS0246` 就是这样消失的）。
- 桩与测试全部在 `%TEMP%\poseworld`（`D:\CDriveOffload\Temp\poseworld`），**没有进工程**。

### 8.2 断言：285 条，全部通过

运行方式：`mono %TEMP%\poseworld\worldtests.exe`（Tuanjie 自带 Mono，直接跑真实 `posecheck.dll` + 真实 `UnityEngine.CoreModule.dll`）。

| 组 | 条数 | 覆盖 |
|-|-|-|
| 1 食物池 | 26 | 195 颗 / 半径 24 与金果 29.28 / 金果比例 9.23%（18/195）/ 固定金色与 wide / 吃判定边界 ±0.01px / **0.2s 一批最多 8 个**（4 批逐次校验）/ 缺口小于 8 只补缺口 / 超过 195+70 才 trim 且一次一颗 / 停在 265 / 散落 ≤64 且颜色沿用该蛇 |
| 2 磁铁吸附 | 5 | 299px 被吸且速度 = 620×(0.55+0.45×(1-d/300)) 的**保底 55%** / 301px 不吸 / 一帧一颗只被认领一次 / d<1px 不吸 |
| 3 道具池 | 18 | 7 个 / 5 秒 / 优先补较少的一类 / 拾取半径（边界与 +1px）/ 一帧最多一个 / 冻结不拾 / AI 可拾 / 加速 5s、磁铁 10s |
| 4 单局时钟 | 12 | 120 秒边界（含 119.9 与跨 120）/ 最后 10 秒只提示一次 / 到点后不再重复 |
| 5 排名四级裁决 | 10 | 长度 → 死亡少 → 吞并多 → 峰值长 → id 小（6 行全序）/ Rank 写回 / RankOfId 兜底 |
| 6 出生点规划 | 4 | 边界内缩 280 / 离活蛇 ≥1200 / 朝向 ±0.85rad / 50 次失败退中心 ±300 |
| 7 每局洗牌 | 24 | 5 种风格全覆盖 + `pool[i%5]` 顺次（第 6=第 1）/ 9 取 7 不重复 + 2 款缺席 / 两套洗牌独立 / 同种子可复现 / 开关关闭全 null |
| 8 世界骨架 | 30 | 8 条蛇 / 真人在前 / id 0..7 / 7 AI 与 6 AI / 195 食物 / 7 道具 / 历史最长 16 / 危险点 64 点且含头部 / 同一个 List 实例 / **turnMul = skill（反射）** / 双人 620 间距 / 切人数 |
| 9 世界帧序 | 31 | Ready 不推进 / Start 的 1.4s+0.5s / Time 只走 dt / 冻结不吃不拾 / 解冻当帧吃到 / +1 与 +3 节 / 事件 Own 与清空 / 磁铁→吃食同帧 / 加速 ×1.65 / SpeedOf / 相机注视点 |
| 10 碰撞与击杀收益 | 35 | 正面吞并 ×2.00（+56）/ 等长双亡（0 击杀、2 条 Death、2 条飘字）/ 侧面撞人（AI ×0.30 → +5）/ 围杀（撞躯干，+5）/ 撞墙无凶手（全场击杀数不变）/ **封顶 42×2=+84** / **4.5→5 的 JS 舍入** / 散落 ≤64 与颜色 |
| 11 复活与保护 | 22 | 3 秒倒计时 / 复活 16 节 / 0.5s 静止 + 1.4s 无敌 / 出生点内缩 280 / 朝向 ±0.85 / 相机瞬移 / 飘字 / 无敌先后顺序 / AI 900ms 与清空目标 / 复活距离兜底规则 |
| 12 AI 吃豆折扣与领跑压制 | 9 | 压迫满档 10 颗 = +6（×0.60）/ 玩家 10 颗 = +10 / 难度 0.5 无折扣 = +10 / 领跑 AI > 6 且 ≤17 / 等长时恰好 6 / 只作用于 AI |
| 13 单局与结算 | 39 | 第 120 秒结算 / 只提示一次 / 8 列 / 冻结后不再推进 / 死亡中到点照结算 / 死亡长度记 0（榜+快照+展示）/ Result.Player=P1 / 历史最长跟随峰值并写存档 / 老玩家读回 30 / 双人取两人最长 / 同长度比死亡少 / 再来一局（保留历史最长、清空结算） |
| 14 双人接线 | 7 | 信号不足退回 P1（同角速度）/ 两份信号各转各的 / 两个相机注视点 / 无信号直行 |
| 15 长跑冒烟 | 13 | 2 人 × 130 秒逐帧（≈7800 帧）：恒 8 条蛇、自动结算、8 列、长度非负、食物/道具数量区间、历史最长 ≥16、展示快照 |

### 8.3 抽查数值（真实代码跑出来的）

**击杀收益**（`RoundHalfUp` + 夹值 + 倍率）：

| 输家节数 | `len × 0.28` | 夹值后 | 玩家（×2.00） | AI（×0.30） |
|-|-|-|-|-|
| 16 | 4.48 | 8（保底） | +16 | +2 |
| 54 | 15.12 | 15 | +30 | **+5**（15×0.3=4.5，JS 舍入向上） |
| 60 | 16.80 | 17 | +34 | +5 |
| 100 | 28.00 | 28 | +56 | +8 |
| 200 | 56.00 | 42（封顶） | +84 | +13 |
| 300 | 84.00 | 42（封顶） | +84 | +13 |

**洗牌示例**（`RngStreams.RoundSeedFor(7)`，AI=7）：

- 风格：`greedy timid bold steady hunter greedy timid`（5 种全覆盖，greedy / timid 各两次，`pool[i%5]` 顺次）
- 蛇头：`googly lowpoly shocked pixel moustache neon bucktooth`（7 款不重复，`glitch` / `block` 缺席）

**其他**：`R(16)=22`、`R(60)=31.3077`、`R(120)=44`；吃判定半径（R(16)+24×0.82）= **41.68**；金果 18/195 = **9.23%**。

### 8.4 静态检查（TECH_DESIGN 9.3 / 9.4 / 9.5）

| 检查 | 结果 |
|-|-|
| `^namespace ` 只有 `PoseSnake.*` | 通过（Config / Core / Ai / Input / Presentation / UI） |
| 禁止的随机（`UnityEngine.Random` / `System.Random` / `Random.Range` …） | **0 命中** |
| 半径唯一真相源（`22f` / `2.05f` / `1.12f` 只许在 `GameConfig.cs`） | **0 命中**（其它文件只调 `GameConfig.SnakeRadius(`） |
| `Config/*.cs` 引用 UI/Presentation/Boot/Ai/Input | **0 命中** |
| `Core/*.cs` 引用 `PoseSnake.Ai` | 只有 `GameWorld.cs` 的 `using PoseSnake.Ai;`（单向端口，见 §1.3） |
| 手写 `.meta` / `.unity` / `.prefab` | 0 个 |

---

## 9. 待确认 / 已知限制

| # | 项 | 说明 | 建议 |
|-|-|-|-|
| 1 | **`GameWorld` 的命名空间 / asmdef** | 现在在 `PoseSnake.Core`（`Core/GameWorld.cs`），因为 TECH_DESIGN 8.2 这么写；但它是唯一 `Core → Ai` 的引用点。若后续拆 asmdef，会出现 Core↔Ai 循环 | 拆 asmdef 时把 `GameWorld` 移到 `PoseSnake.World`（新程序集），或把 `IAiWorld` 下沉到 Core。**需要在 M6 接 Boot 之前拍板** |
| 2 | **AI 决策流的种子** | 取"建蛇那一局"的 `roundIndex`（进程首局 = 0），同一进程内多局复用同一条流（个体差异 / 累计统计跨局保留，与原型一致）。严格说"第 N 局可复现"在跨进程时依赖"总是从首局开始构造世界" | 若要"每局一条新流"，必须重建 `Brain`（会丢走神/绕圈累计统计）→ 需要 M3 同意 |
| 3 | **`Result.Player` 的语义** | 已修正（C2）：`Player` 指名次最好的真人，`Player1` / `PlayerOf` 单独取玩家 1 / 玩家 2；见 §4.1 | — |
| 4 | **复活距离 ≥1100/≥1200 不可达** | 见 §5-1（7×1100 圆覆盖世界 2.05 倍），实际几乎总走"中心 ±300"兜底 | 要么改 GDD 文案，要么把半径降到 ~700 |
| 5 | **GDD 的"蛇头半径"措辞** | 吃食物 / 拾取道具实际用身体半径（`SnakeRadius`），与原型一致 | 改 GDD 3.6-I / 3.7-II 的措辞 |
| 6 | **`LiveRanking` 每次访问都重排** | 8 行排序开销可忽略，但如果 M6 一帧内调好几次（HUD + 小地图 + 名次箭头）会重复排序 | 需要的话世界层加"脏标记"缓存；等 Boot 确认调用频率 |
| 7 | **同一帧连杀链的判定** | 成长在世界层结算（M1 契约边界），同一帧后续碰撞阶段看到旧长度/半径 | 影响极低；要逐位一致需改 `CollisionRules`（M1） |
| 8 | **同归于尽的双人飘字** | 双人互撞时两位玩家各飘一次「同归于尽」 | 可以接受就保留；M6 若要一次，按 `Outcome + 帧内计数` 去重 |
| 9 | **`_time` 在 `Ready` 状态不前进** | `game.js` 的 `time` 在 `ready` 时也不前进（`update` 直接 return），一致 | — |
| 10 | **事件表的生命周期** | `Events` 是"本帧"的：每次 `Tick` 开头清空，结算那一帧只有 `RoundOver` | Boot 必须在 `Tick` 之后、下一次 `Tick` 之前消费完 |

---

## 10. 一句话交接

> 世界层的入口只有一个：`new GameWorld(playerCount)` → `Start()` → 每帧 `Tick(realDt, dt, signals)` → 读 `Events` / `Roster` / `LiveRanking` / `Result`。规则与 `game.js` 逐条对齐，偏差集中在 §4 / §5 两张表里；`HazardPoint` 已收口为 Core 的唯一类型；全工程 42 个源文件离线编译 0 error / 0 warning；原有 285 条断言 + 本轮 C2 / PoseLog 274 条断言全绿（C2 小节见 §4.1，PoseLog 见 `docs/LOGGING_NOTES.md`）。
