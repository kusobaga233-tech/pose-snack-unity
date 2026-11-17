# 体感日志（PoseLog）交付说明

> 对应任务：补 `Assets/Scripts/Input/PoseLog.cs`，逐条复刻 `pose-snake/js/poselog.js` 的采样、容量、35 列、summary 与 JSON / CSV 导出。
> 行为真值：`pose-snake/js/poselog.js`（275 行，COLUMNS / sample / summary / toJSON / toCSV / download 全部对照）。
> 代码位置：`Assets/Scripts/Input/PoseLog.cs`（命名空间 `PoseSnake.Input`）；数据来源：`Input/PoseDebug.cs` + `PoseLogWorld`。
> 本轮同时修正 C2：`RoundResult.Player` 改为「名次最好的真人」，见 §7 / `docs/WORLD_NOTES.md` §4.1。

---

## 1. 一句话结论

| 问题 | 结论 |
|---|---|
| 采样频率 | 常规 **50ms（20Hz）**；8 段状态指纹任一变化时**立即补记**一条，不受 50ms 限制 |
| 容量 | 环形缓冲 **30000 条**；满了之后一次性丢最老的 **500 条**并置 `Truncated = true`，采样路径零 GC |
| 列 | **35 列**，列名 / 顺序 / 中文说明与 `poselog.js` 的 `COLUMNS` 逐字对齐 |
| summary | **14 项**：13 项统计 + `sessionId`（原型 13 项 + 会话信息） |
| 导出 | JSON / CSV 写入 `Application.persistentDataPath`；文件名 `pose-snake-log-YYYYMMDD-HHMMSS.json` / `.csv` |
| CSV | UTF-8 BOM、CRLF、首行 35 列表头；含逗号 / 引号 / 换行时整体加引号并双写引号 |
| 时间 | `Stopwatch` 单调真实时间（未缩放），不用物理 dt；`Sample(dbg, world, nowMs)` 重载只给离线断言 / 回放 |
| 开关 | `Enabled` 暂停 / 恢复；`Start()` 新会话；`Stop()` 停采样；`Clear()` = 清空并重开 |
| 双人 | **每个槽位一个 `PoseLog` 实例**，记录 / summary / 导出互不影响；日志列本身不含玩家序号（与原型一致） |

---

## 2. `poselog.js` → C# 逐项对照

| `poselog.js` | C# 实现 | 说明 |
|---|---|---|
| `constructor(config)`：`records=[]`、`enabled=cfg.enabled`、`sessionStart=0` | `PoseLog()` / `PoseLog(sampleMs,maxRecords[,enabled])` | 默认值来自 `GameConfig.PoseLog`（`Enabled=true`、`SampleMs=50`、`MaxRecords=30000`）；构造后仍需显式 `Start()` |
| `start()`：清记录 / 截断标记 / 帧号 / 指纹，`sessionStart=now`，`sessionId=ISO` | `Start()` / `Start(double nowMs)` | `Start()` 用 `Stopwatch` 真实时间；`Start(nowMs)` 供离线断言指定时间戳 |
| `setEnabled(on)` | `Enabled { get; set; }` | 暂停时不推进帧号、不写记录；恢复后第一条立即补记（距上一条已超 50ms） |
| `clear() → start()` | `Clear()` | 不改变 `Enabled`；会生成新 `sessionId` |
| `sample(nowMs, signal, extra)` | `Sample(PoseDebug, PoseLogWorld[, double nowMs])` | `PoseDebug` 对应 `signal.debug`，`PoseLogWorld` 对应 `extra`（state / controlUsed / headingDeg / fps / score） |
| `this.frame++`（在 enabled 判断之后） | `_frame++` | 被 50ms 节流丢弃的帧也计数 |
| 8 段 key：`seen, hold, keyboard, deadzonePass, hand, reason, centerT, state` | 私有 `Fingerprint` + `SameAs()` | 逐段比较，不拼字符串、不产生每帧 GC；`centerT` 先按 2 位小数归一 |
| `!changed && now-lastSampleAt < cfg.sampleMs` → return | 同左 | 指纹变化时无论间隔多小都记 |
| `records.push(rec)`；`length>max` → `splice(0,500)` | 固定数组环形缓冲 `_records`，`_head/_count` | 满了之后 `_head += 500`、`_count -= 500`，再写新记录；`Truncated=true` |
| `num(v)`：有限数保留 2 位，否则 null | `Round2` + `FiniteOrNull` | `vLS` 等 6 个可见性列 |
| `toFixed(1)`：t / angle / heading / diff / fps | `Round1`（四舍五入 AwayFromZero） | 与 JS `toFixed` 的常规结果一致 |
| `toFixed(2)`：ct / raiseT | `Round2` | `ct` 在指纹里也先归一 |
| `toFixed(3)`：spd / spdRaw | `Round3` | `spd` 缺失时按原型 `?? 1` 记 1 |
| `signal.debug` 丢帧时 `useHips:null` / `vis:null` | `UseHips = dbg.HasPose ? 0/1 : null`；可见性与几何 NaN → null | 丢帧不参与 `upperBodyFallbackPct` 的分子 |
| `cx/cy/wx/wy/ex/ey/torso/distN` 原样输出 | `float?` 原值，不取整 | 保留亚像素读数，导出时最多 6 位小数 |
| `summary()` | `Summary()` | 只在导出 / 显式调用时计算，采样路径不建 List / Dictionary |
| `toJSON()` | `ToJson()` | 顶层 `app/version/sessionId/exportedAt/columns/config/summary/records` |
| `toCSV()` | `ToCsv()` | 空记录返回 `""`（与原型一致） |
| `download(format)` | `ExportJson(dir)` / `ExportCsv(dir)` | 默认 `Application.persistentDataPath`；返回 `Name/Path/Records/Bytes` |

---

## 3. 35 列对照表

> 列顺序 = CSV 表头顺序 = JSON `records[].` 字段顺序 = `PoseLogSchema.Keys`。
> `null` 在 JSON 里输出 `null`，在 CSV 里输出空字段。

| # | key | 中文说明（`columns` 里同步导出） | C# `PoseLogRecord` 字段 | 取值 / 格式 |
|-|-|-|-|-|
| 1 | `t` | 相对开局的毫秒数 | `T` | `nowMs - sessionStartMs`，1 位小数 |
| 2 | `f` | 主循环帧号 | `F` | 日志自己的采样帧号（含被节流丢弃的帧） |
| 3 | `state` | 游戏状态 ready/playing | `State` | `PoseLogWorld.State`，空串兜底 |
| 4 | `seen` | 本帧是否检测到人 1/0 | `Seen` | `PoseDebug.Seen` |
| 5 | `hold` | 是否沿用旧方向 1/0 | `Hold` | `PoseDebug.Hold` |
| 6 | `ctrl` | 本帧是否给蛇控制量 1/0 | `Ctrl` | `PoseLogWorld.ControlUsed`（原型 `seen || hold`） |
| 7 | `kb` | 本帧方向是否来自键盘兜底 1/0（1 表示不是体感输入，分析识别时要排除） | `Kb` | `PoseDebug.Keyboard` |
| 8 | `hand` | 实际控制手 auto/right / right / left | `Hand` | `PoseDebug.Hand`，null → `""` |
| 9 | `reason` | 姿态不可用原因 no-pose / low-shoulder / low-arm / 空 | `Reason` | `PoseDebug.Reason`，null → `""` |
| 10 | `useHips` | 腰部基准是否用了髋点 1/0，0 = 上半身降级（用肩宽估腰） | `UseHips` | `HasPose ? (UseHips?1:0) : null` |
| 11 | `ct` | 圆心刻度 0=脖子(双肩中点) / 0.35=胸口 / 0.5=旧版躯干正中 / 1=腰(双髋中点) | `Ct` | `Round2(PoseDebug.CenterT)`，NaN → null |
| 12 | `vLS` | 左肩可见性 | `VLS` | `Round2(VisLeftShoulder)` |
| 13 | `vRS` | 右肩可见性 | `VRS` | `Round2(VisRightShoulder)` |
| 14 | `vLH` | 左髋可见性 | `VLH` | `Round2(VisLeftHip)` |
| 15 | `vRH` | 右髋可见性 | `VRH` | `Round2(VisRightHip)` |
| 16 | `vElb` | 控制手肘可见性 | `VElb` | `Round2(VisElbow)` |
| 17 | `vWri` | 控制手腕可见性 | `VWri` | `Round2(VisWrist)` |
| 18 | `cx` | 插值后的圆心 x（镜像后像素） | `Cx` | `Center.x` 原值 |
| 19 | `cy` | 插值后的圆心 y | `Cy` | `Center.y` 原值 |
| 20 | `wx` | 手腕 x | `Wx` | `Wrist.x` 原值 |
| 21 | `wy` | 手腕 y | `Wy` | `Wrist.y` 原值 |
| 22 | `ex` | 手肘 x | `Ex` | `Elbow.x` 原值 |
| 23 | `ey` | 手肘 y | `Ey` | `Elbow.y` 原值 |
| 24 | `torso` | 躯干基准长度（像素） | `Torso` | `TorsoPx` 原值 |
| 25 | `distN` | 手腕离圆心的归一化距离 | `DistN` | `DistN` 原值 |
| 26 | `dead` | 是否通过死区 1/0（0 = 方向角没更新） | `Dead` | `PoseDebug.DeadzonePass` |
| 27 | `angle` | 体感目标角度（度，屏幕坐标） | `Angle` | `Round1(AngleDeg)` |
| 28 | `heading` | 蛇头当前朝向（度） | `Heading` | `Round1(PoseLogWorld.HeadingDeg)`，NaN → null |
| 29 | `diff` | 目标角度与蛇头的差（度，绝对值） | `Diff` | `Round1(angleGap(angle, heading))`；任一缺失 → null |
| 30 | `spd` | 手腕距离映射出的速度倍率（已平滑，默认 0.80~1.20） | `Spd` | `Round3(SpeedScale ?? 1)` |
| 31 | `spdRaw` | 平滑前的目标速度倍率 | `SpdRaw` | `Round3(SpeedTarget)`，NaN → null |
| 32 | `raised` | 是否判定为举手 1/0 | `Raised` | `PoseDebug.Raised` |
| 33 | `raiseT` | 举手已保持秒数 | `RaiseT` | `Round2(RaiseTimerSec)`；`PoseDebug.Empty()` 的 0 会记 0（不是 null） |
| 34 | `fps` | 主循环帧率（realDt 钳制后） | `Fps` | `Round1(PoseLogWorld.Fps)`，NaN → null |
| 35 | `score` | 当前分数 | `Score` | `PoseLogWorld.Score`（`int?`）；本工程暂无积分制，Boot 不填则为 null |

`columns` 对象由 `PoseLogSchema.Keys[i] → Labels[i]` 生成，35 条中文说明与上表第 3 列完全一致。

---

## 4. summary 14 项对照表

| # | JSON key | 计算 | 说明 |
|-|-|-|-|
| 1 | `records` | `Count` | 当前环形缓冲里的条数（截断后是剩余条数） |
| 2 | `durationSec` | `max(1, last.t - first.t) / 1000`，1 位小数 | 首尾记录差；单条也按 1ms → 0.0s |
| 3 | `seenRatePct` | `seen=1 条数 / records × 100` | 1 位 |
| 4 | `holdRatePct` | `hold=1 条数 / records × 100` | 1 位 |
| 5 | `deadzonePassPct` | `dead=1 条数 / records × 100` | 1 位 |
| 6 | `upperBodyFallbackPct` | `useHips=0 条数 / records × 100` | 只统计有姿态且降级的帧；丢帧 null 不进分子 |
| 7 | `centerTValues` | 去重 + 升序 | 本次会话调过哪些圆心刻度 |
| 8 | `lostEvents` | `seen` 从 1→0 的次数 | 连续丢失只算一段 |
| 9 | `maxLostSamples` | 最长连续 `seen=0` 的采样条数 | |
| 10 | `lostReasons` | `reason → 条数`，按 key 字典序导出 | 空 reason 不计 |
| 11 | `angleTravelDeg` | 相邻两条都 `seen` 时 `angleGap` 累加，1 位 | 挥手但接近 0 说明方向链路没生效 |
| 12 | `angleTravelDegPerSec` | `angleTravelDeg / (durationSec 未取整值)`，1 位 | |
| 13 | `truncated` | `_truncated` | `Start/Clear` 才复位 |
| 14 | `sessionId` | `Start` 时的 ISO 8601 UTC | 原型 summary 没有这一项，任务要求补「版本 / 会话信息」 |

> 与原型的一处有意差异：**空日志**的 `summary()` 仍返回完整 14 项（全 0 / 空数组），原型只返回 `{records:0}`。这样 JSON 的 summary schema 稳定，pandas / Excel 不用为「空会话」单独分支；`records` 仍为 0，行为可判定。

---

## 5. JSON / CSV 真实导出样例

### 5.1 JSON（实际导出的头部，`pose-snake-log-20261113-131402.json`）

```json
{
  "app": "Pose Snake 体感输入日志",
  "version": 1,
  "sessionId": "2026-11-13T05:14:02.466Z",
  "exportedAt": "2026-11-13T05:14:02.469Z",
  "columns": {
    "t": "相对开局的毫秒数",
    "f": "主循环帧号",
    "state": "游戏状态 ready/playing",
    "seen": "本帧是否检测到人 1/0",
    "hold": "是否沿用旧方向 1/0",
    "ctrl": "本帧是否给蛇控制量 1/0",
    "kb": "本帧方向是否来自键盘兜底 1/0（1 表示不是体感输入，分析识别时要排除）",
    "hand": "实际控制手 auto/right / right / left",
    "reason": "姿态不可用原因 no-pose / low-shoulder / low-arm / 空",
    "useHips": "腰部基准是否用了髋点 1/0，0 = 上半身降级（用肩宽估腰）",
    "ct": "圆心刻度 0=脖子(双肩中点) / 0.35=胸口 / 0.5=旧版躯干正中 / 1=腰(双髋中点)",
    "vLS": "左肩可见性",
    "vRS": "右肩可见性",
    "vLH": "左髋可见性",
    "vRH": "右髋可见性",
    "vElb": "控制手肘可见性",
    "vWri": "控制手腕可见性",
    "cx": "插值后的圆心 x（镜像后像素）",
    "cy": "插值后的圆心 y",
    "wx": "手腕 x", "wy": "手腕 y",
    "ex": "手肘 x", "ey": "手肘 y",
    "torso": "躯干基准长度（像素）",
    "distN": "手腕离圆心的归一化距离",
    "dead": "是否通过死区 1/0（0 = 方向角没更新）",
    "angle": "体感目标角度（度，屏幕坐标）",
    "heading": "蛇头当前朝向（度）",
    "diff": "目标角度与蛇头的差（度，绝对值）",
    "spd": "手腕距离映射出的速度倍率（已平滑，默认 0.80~1.20）",
    "spdRaw": "平滑前的目标速度倍率",
    "raised": "是否判定为举手 1/0",
    "raiseT": "举手已保持秒数",
    "fps": "主循环帧率（realDt 钳制后）",
    "score": "当前分数"
  },
  "config": {
    "pose": {"centerT":0.35,"centerTMin":0,"centerTMax":1,
      "centerX": {"auto":true,"maxShift":0.4,"learn":0.06,"decay":0.0004,"minSamples":45,"minSpan":0.5,"manual":0,"manualMin":-0.3,"manualMax":0.3},
      "speed": {"min":0.65,"max":1.8,"near":0.3,"far":0.75,"smooth":0.09,"slew":3,"minLimit":0.4,"minCeil":1,"maxFloor":1,"maxLimit":1.8,"nearMin":0.1,"nearMax":0.8,"farMin":0.4,"farMax":2,"smoothMax":0.6},
      "lostTimeoutMs":1000,"raiseToStart":0.35,"raiseHoldSec":1,"autoStartSec":1,"raiseWaitMaxSec":8,"forceStartSec":2.5,"camWidth":960,"camHeight":720,"minConfidence":0.3,"minVisibility":0.25,"hipVisibility":0.35,"hand":"auto","inferStaleMs":120,"deadzone":0.05},
    "turn": {"rate":8.5,"rateMin":2,"rateMax":18,"reverseBoost":1.35},
    "slowdown": {"strength":0.2,"strengthMin":0,"strengthMax":0.8,"scale":60,"scaleMin":15,"scaleMax":180},
    "poseLog": {"enabled":true,"sampleMs":50,"maxRecords":100}
  },
  "summary": {"records":2,"durationSec":0.1,"seenRatePct":100,"holdRatePct":0,"deadzonePassPct":100,"upperBodyFallbackPct":0,"centerTValues":[0.35],"lostEvents":0,"maxLostSamples":0,"lostReasons":{},"angleTravelDeg":0,"angleTravelDegPerSec":0,"truncated":false,"sessionId":"2026-11-13T05:14:02.466Z"},
  "records": [
    {"t":0,"f":1,"state":"playing","seen":1,"hold":0,"ctrl":1,"kb":0,"hand":"right","reason":"","useHips":1,"ct":0.35,"vLS":0.88,"vRS":0.91,"vLH":0.7,"vRH":0.72,"vElb":0.8,"vWri":0.85,"cx":100.25,"cy":200.5,"wx":120.5,"wy":180.25,"ex":110,"ey":190,"torso":200,"distN":0.4,"dead":1,"angle":90,"heading":45,"diff":45,"spd":1.235,"spdRaw":0.988,"raised":1,"raiseT":0.56,"fps":60,"score":7},
    {"t":50,"f":2,"state":"playing","seen":1,"hold":0,"ctrl":1,"kb":0,"hand":"left","reason":"","useHips":1,"ct":0.35,"vLS":0.88,"vRS":0.91,"vLH":0.7,"vRH":0.72,"vElb":0.8,"vWri":0.85,"cx":100.25,"cy":200.5,"wx":120.5,"wy":180.25,"ex":110,"ey":190,"torso":200,"distN":0.4,"dead":1,"angle":90,"heading":45,"diff":45,"spd":1.235,"spdRaw":0.988,"raised":1,"raiseT":0.56,"fps":60,"score":8}
  ]
}
```

> 上面的 `columns` 为了篇幅把 `wx/wy`、`ex/ey` 合成了一行；真实文件是一条一行。JSON 已用 `ConvertFrom-Json` 实测：`columns=35`、`summary=14`、`records[0]` 35 个字段。

### 5.2 CSV（实际导出，前 3 行）

```csv
﻿t,f,state,seen,hold,ctrl,kb,hand,reason,useHips,ct,vLS,vRS,vLH,vRH,vElb,vWri,cx,cy,wx,wy,ex,ey,torso,distN,dead,angle,heading,diff,spd,spdRaw,raised,raiseT,fps,score
0,1,playing,1,0,1,0,right,,1,0.35,0.88,0.91,0.7,0.72,0.8,0.85,100.25,200.5,120.5,180.25,110,190,200,0.4,1,90,45,45,1.235,0.988,1,0.56,59.9,7
50,2,playing,0,1,1,0,left,low-shoulder,,0.35,0.88,0.91,0.7,0.72,0.8,0.85,100.25,200.5,120.5,180.25,110,190,200,0.4,1,30,45,15,1.235,0.988,1,0.56,59.9,7
```

- 首字符是 `U+FEFF`（BOM）；落盘字节实测 `EF BB BF`。
- 行分隔符 `\r\n`（上面显示为换行）。
- 字段含 `,` / `"` / 换行时整体加 `"`，内部 `"` 双写；例如 `reason = bad, "quoted"\nline` 导出为 `"bad, ""quoted""\nline"`。
- null → 空字段（`useHips` / `vLS` / `heading` / `fps` / `score` 等）。

### 5.3 文件名与落盘

| format | 文件名 | 编码 |
|-|-|-|
| JSON | `pose-snake-log-20261113-131402.json` | UTF-8 无 BOM |
| CSV | `pose-snake-log-20261113-131402.csv` | UTF-8 **带 BOM** |

```csharp
PoseLogExport e = log.ExportJson();   // 默认 Application.persistentDataPath
// e.Name / e.Path / e.Records / e.Bytes
```

---

## 6. 接入方式（Boot 侧最小代码）

```csharp
// 每个真人槽位一个 PoseLog（双人两套，互不影响）
PoseLog[] logs = new PoseLog[playerCount];
for (int i = 0; i < playerCount; i++) logs[i] = new PoseLog();

// 摄像头就绪 / 开局
for (int i = 0; i < playerCount; i++) logs[i].Start();

// 每帧：输入源 Sample 之后
PoseLogWorld w = new PoseLogWorld();
w.State = "playing";                    // 用静态字符串，不要每帧 new
w.ControlUsed = signal.Seen || signal.Hold;
w.HeadingDeg = world.Player1.Heading * Mathf.Rad2Deg;
w.Fps = realDt > 0f ? 1f / realDt : float.NaN;
w.Score = null;                         // 本工程暂无积分制
logs[i].Sample(source.Debug, w);        // 内部 Stopwatch 真实时间

// 暂停 / 导出 / 清空
logs[i].Enabled = false;
PoseLogExport ex = logs[i].ExportCsv();  // 或 ExportJson()
logs[i].Clear();
```

> 双人导出同一秒会得到同名文件（文件名契约里没有槽位段）。Boot 请给每个槽位传不同目录：
> `logs[i].ExportCsv(dir + "/p" + i)`，或只导出当前玩家。见 §9-2。

---

## 7. C2：`RoundResult.Player` 的语义修正

| 字段 | C2 前 | C2 后（与 `game.js` `finishRound()` 的 `mine[0]` 一致） |
|-|-|-|
| `Player` | 恒指玩家 1 | **名次最好的那位真人** |
| `PlayerRank` | 玩家 1 的名次 | `Player.Rank`；没有真人时兜底 `Total` |
| `Won` | 玩家 1 是否第 1 | `Player.Rank == 1` |
| `Players` | 全部真人行，按名次升序 | 不变 |
| `Player1`（新增） | — | 玩家 1（`PlayerIndex == 0`）那一行，双人 HUD / 「你」标签用 |
| `PlayerOf(index)`（新增） | — | 按真人序号取行（0 = P1、1 = P2） |

**为什么**：原型 `roundResult.player` 取 `filter(isPlayer)[0]`，是两人里名次更好的那位；旧 C# 恒指玩家 1，双人结算标题会报错人。`Players` 仍保留全部真人、`Rows` 仍是 8 列，所以双人 8 列全显示 / 各自高亮不受影响；HUD 的「我的名次」本来就用各自 `Rank`，不读 `Player`。

**断言**：三人榜（1 真人第 3、AI 第 1/2）→ `Player.Rank=3`、`PlayerRank=3`、`Won=false`；双人 2/5 → `Player` 指第 2 那位、`PlayerRank=2`、`Players[1].Rank=5`；双人 P2 冠军 → `Player` 切到 P2、`Won=true`、`Player1` 仍是 P1 第 4。详细见 `docs/WORLD_NOTES.md` §4.1。

---

## 8. 性能 / 时间口径

- **采样零 GC**：不拼指纹字符串（8 个字段直接比较）、不 `new` 记录对象（`PoseLogRecord` 是 struct，写进预分配数组）、不格式化数字（取整只做算术）。`StringBuilder` 只在 `ToJson` / `ToCsv` 用到，且每个实例复用。
- **环形缓冲**：固定数组 30000；满了只移动 `_head`，不 `Array.Copy` / `RemoveRange`。
- **导出才序列化**：`Summary()` 也只在导出 / 显式调用时建 `List` / `Dictionary`。
- **时间**：`Stopwatch.GetTimestamp() * 1000 / Frequency`，单调、未缩放；`Start(double)` / `Sample(..., double)` 只给断言 / 回放，正常路径不要传。
- **落盘**：写 `Application.persistentDataPath`，不写 `Assets` 下；目录不存在时 `Directory.CreateDirectory`。
- **config 四段口径**：`pose` 取 `PoseSettingsStore.Current`（相当于会被设置面板改写的 `CONFIG.pose`）；`turn` / `slowdown` 取 `GameConfig.Turn` / `GameConfig.Slowdown` 的默认段，`poseLog` 取本实例实际的 `enabled/sampleMs/maxRecords`。运行时 `TuningStore.Current`（转向 / 减速的实际生效值）**不在这四段里** —— 原型 `toJSON` 复制的也是 `CONFIG.turn/slowdown`，而不是 `TUNING`。若复盘必须要实际 Tuning，建议在 Boot 侧另存一份 Tuning 快照。

---

## 9. 待确认 / 已知限制

| # | 项 | 说明 | 建议 |
|-|-|-|-|
| 1 | `Application.persistentDataPath` 默认路径未在离线 mono 里实测 | mono 没有 Unity 原生实现，调用会报无法解析内部调用；测试全部走显式目录。真实 Tuanjie 运行时是标准 API | M6 首次运行时确认导出目录可写（Android / iOS 权限） |
| 2 | 双人同秒导出同名 | 文件名契约固定为 `pose-snake-log-YYYYMMDD-HHMMSS.*`，没有槽位段；两个 `PoseLog` 同秒导出到同一目录会互相覆盖 | Boot 给每个槽位传不同子目录，或导出间隔 ≥1 秒；若要文件名带 `-p0` 需产品确认改契约 |
| 3 | `score` 列 | `GameWorld` 不维护积分（GDD 3.10-II：分数不进 HUD / 不参与排名），所以默认 `null` | 若复盘需要分数，Boot 传内部统计值；不影响其它列 |
| 4 | `summary` 空会话 | 返回完整 14 项（全 0），原型只返回 `{records:0}` | 有意差异，保证 schema 稳定；见 §4 |
| 5 | `heading` / `fps` 未填 | `PoseLogWorld` 默认 0，会被当成合法读数 | Boot 必须填；不知道时显式填 `float.NaN` → 导出 null |
| 6 | 双人 `PoseLog` 的 `sessionId` | 两个实例可能在同一毫秒 `Start`，`sessionId` 相同 | 记录本身按实例独立；要区分槽位请导出到不同目录 / 文件名，或后续在 Boot 侧记槽位 |
| 7 | `ct` 指纹精度 | 按 2 位小数比较（与 `pose.js` 的 `centerT.toFixed(2)` 一致） | 若设置面板需要更细的刻度变化才补记，改 `Round2` 为更高精度需同步改日志语义 |
| 8 | `useHips` 的 null 口径 | 用 `PoseDebug.HasPose` 判断；丢帧 / 键盘帧不参与 `upperBodyFallbackPct` | 与 `pose.js` 丢帧 `useHips:null` 一致；若键盘帧也要算降级需产品确认 |

---

## 10. 离线自检

### 10.1 编译（真实 Tuanjie 程序集，0 error / 0 warning）

```powershell
$e = 'D:\tuanjie_editor\2022.3.61t9\Editor\Data'
# netstandard 2.1 ref + UnityEngine.CoreModule / TextRendering / InputLegacy
# + Library\ScriptAssemblies\UnityEngine.UI.dll
# + Library\ScriptAssemblies\YoudooGame.Core.dll / YoudooGame.Skeleton.dll
# 源：Assets\Scripts 下全部 42 个 .cs（含新增 PoseLog.cs）
dotnet "$e\DotNetSdkRoslyn\csc.dll" /noconfig /nostdlib+ /target:library /langversion:9.0 `
  /warn:4 /warnaserror+ /out:"$env:TEMP\poselog\posecheck.dll" @project.rsp
# exit 0，无任何 warning
```

> 编译脚本、测试源码、临时输出全部在 `%TEMP%\poselog`，**工程目录没有留桩**。

### 10.2 断言（274 条全过，0 fail）

| 组 | 条数 | 覆盖 |
|-|-:|-|
| C2-best-human | 44 | 三人榜第 3（`PlayerRank=3` / `Won=false`）、双人第 2/第 5、双人 P2 冠军 + P1 第 4、`Player1` / `PlayerOf` / `Find` / 8 列 |
| PoseLog-throttle | 31 | 50ms 节流 / 边界 50ms / 丢弃帧仍推进 Frame / 100ms 自定义 / Enabled 暂停恢复 / Stop / Start 重置 / Clear |
| PoseLog-fingerprint | 17 | 8 段指纹逐一 1ms 强制补记；角度 / 速度变化不触发 |
| PoseLog-capacity | 20 | 600 容量丢 500 剩 101、30000 容量丢 500 剩 29501、Truncated 保持、空日志 |
| PoseLog-record | 57 | 35 列逐列取值 / 6 个可见性 2 位 / 几何原值 / 角度 1 位 / spd 3 位 / 丢帧 null 口径 / 降级 0 / spd 缺省 1 |
| PoseLog-summary | 21 | 10 条人工序列的 4 个率、centerT 去重升序、lostEvents / maxLost / lostReasons、angleTravel、duration、truncated、sessionId |
| PoseLog-csv | 24 | BOM / CRLF / 35 列 / 逗号引号换行转义 / null 空字段 / 文件名 / 落盘字节 / 空文件 |
| PoseLog-json | 42 | 顶层 8 字段 / 35 列中文 / config 四段 / summary 14 项 / 记录字段 / 花括号配平 / 无 NaN / 文件名 / 无 BOM 落盘 |
| PoseLog-two-slots | 18 | 两个实例各自 2 条、reason/state/seen/ctrl/summary 不串、各自导出、Clear/暂停互不影响 |
| **合计** | **274** | **PASS = 274, FAIL = 0** |

另外：
- 原有 `WorldTests`（M2 世界规则）用新 `posecheck.dll` 重跑：**285 条全过**，C2 未破坏排名 / 长度 / 双人接线。
- 导出的 JSON 用 `ConvertFrom-Json` 实测：`columns=35`、`summary=14`、`records[0]` 35 个字段、顶层 8 个 key 全部齐全。
- 导出的 CSV 实测：文件字节 `EF BB BF` 开头、表头 35 个字段、CRLF。

### 10.3 还没做的验证

- **没有在 Tuanjie 编辑器里 Play**：本机离线编译用的是编辑器自带 Roslyn + 真实 `UnityEngine.CoreModule`，能证明签名 / 语法 / 纯 C# 逻辑；`Application.persistentDataPath` 的真实落盘需要 M6 首次运行时确认。
- **没有接真实摄像头日志**：`PoseLog.Sample` 的 `PoseDebug` 来自 `PoseSourceBase`，字段口径已按 `POSE_INTEGRATION.md` §8 对齐；真实识别率 / 帧率要看真机导出。
- **双人真机同时识别**：见 `POSE_INTEGRATION.md` §7-1，仍是待确认项；日志侧已支持两个实例独立记录。
