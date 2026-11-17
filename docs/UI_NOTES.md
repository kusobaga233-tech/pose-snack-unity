# UI 与结算文案交付说明（M6 · UI）

> 范围：`Assets/Scripts/UI/` 下全部文件 + 本文件。没有改 `Core / Ai / Input / Presentation / Config`，没有引入场景、预制体、字体或任何美术资源。

## 1. 一句话结论

空场景 `Play` 之后，Boot 只要 `UiRoot.Create(playerCount)` 并在每帧调一次 `ui.Tick(realDt, world, poses, phase, presenter)`，就能得到：
标题页（品牌条 / 标题 / 徽章 / 人数 / 开始 / 方向键 / 折叠玩法说明 / 资源预取行 / 三行 fineprint / 按键提示）→ 启动六步（含「已等待 N 秒」、失败分类与方向键出口）→ 局内 HUD（时间 / 名次 + 升降箭头 / 镜像框与骨架 / 速度倍率条 / 举手进度 / 状态点 / 道具条 / 展开信息层 / 8 行实时榜 / 小地图 / 按键条）→ 设置调试面板（17 项 + 体感诊断 + 日志导出）→ 暂停层 → 结算文字与 8 列成绩牌。
中文字体从系统字体创建（雅黑 → Noto → 思源 → 黑体 …），**不引入字体资源文件**；所有文字只在数值变化时重写，正常每帧 0 GC。

## 2. 文件清单（22 个）

| 文件 | 职责 | 类型 |
|---|---|---|
| `UiRoot.cs` | **Boot 唯一入口**：Canvas / CanvasScaler / EventSystem、六层屏幕、界面键、逻辑视口同步、小地图视野框、结算列距对齐 | Unity |
| `UiKit.cs`（改） | 主题色 / 运行时圆角贴图 / 字体入口 / 控件工厂（按钮、滑杆、开关、进度条、键帽、粗体、贴边布局） | Unity |
| `UiFont.cs` | 系统中文动态字体解析：`Font.GetOSInstalledFontNames()` 探测 → `CreateDynamicFontFromOSFont` → 逐级回退 → 内置兜底 | Unity |
| `UiFontPolicy.cs` | 字体候选链与匹配规则的**纯逻辑**（可离线断言） | 纯 C# |
| `UiFormat.cs` | 时间 / 名次 / 倍率 / 秒数 / 百分比 / 节数 / 角度格式化（唯一一份，内部复用 StringBuilder） | 纯 C# |
| `UiTexts.cs` | 全部中文文案：标题 / 徽章 / 规则 10 条 / fineprint / 六步 / 状态 / 失败分类 / HUD / 结算 | 纯 C# |
| `UiLayout.cs` | 1920×1080 参考尺寸、逻辑像素 / CSS 像素换算、单人·双人 HUD 锚点、结算成绩牌对位数学 | 纯 C# |
| `UiRules.cs` | 显示 / 进度条边界规则（道具 0 秒隐藏、举手归一化、最后 10 秒、2P 元素） | 纯 C# |
| `UiTextState.cs` | 文本脏检查缓存（同一帧重复喂同一个值只算一次写入） | 纯 C# |
| `UiText.cs` | `UiTextSlot`：脏检查 + 只在变化时格式化 + 只在变化时写 `Text.text` | Unity |
| `HudRow.cs`（改） | 一行展示数据（名次 / 颜色 / 节数 / 峰值 / 吞并 / 死亡 / 复活 / 位置 / 性格） | 值类型 |
| `HudModel.cs` | 每帧快照：只读 `RosterSnapshot` + `LiveRanking` + 时间 / 最佳 / 阶段；固定数组复用 | Unity |
| `HudView.cs` | 界面带（时间 / 名次 ×2 / 道具 ×2 / 镜像框 ×2 / 状态）、展开信息层、实时榜、小地图、按键条、底部提示 | Unity |
| `MirrorPanel.cs` | 镜像框：摄像头画面占位 + 上半身骨架 + 圆心刻度尺 + 方向盘连线 + 四角取景框 + LIVE + 1P/2P + 速度条 + 举手条 | Unity |
| `MinimapView.cs` | 小地图：3×3 分区、8 个位置点、1~2 个视野框 | Unity |
| `LeaderboardView.cs` | 左下 8 行实时榜（名次 / 颜色点 / 昵称 / 1P·2P / 性格 / 节数 / 复活中） | Unity |
| `TitleScreen.cs` | 标题页全部元素 + 折叠玩法说明 + 资源预取行 + 开始按钮文案 | Unity |
| `BootPanel.cs` | 启动六步清单 + 已等待 + 失败原因 / 建议 + 取消 / 重试 / 方向键 | Unity |
| `SettingsPanel.cs` | ◆ 设置 / 调试胶囊 + 17 项设置（滑块 / 模式下拉 / 蛇头开关）+ 体感诊断 + 日志导出 | Unity |
| `PauseLayer.cs` | P 暂停遮罩 + OPTIONS / 局内信息 + 本局数据 | Unity |
| `ResultScreen.cs` | 结算标题 / 成绩行 / 8 列成绩牌 / 跳过演出 / 再来一局 / 按 A 或举手 | Unity |
| `ResultText.cs` | 结算文字规则（标题优先级、双人成绩行、高亮、吞·死、按钮文案），只读 `RoundResult` | 纯 C# + Core |

依赖方向：`UI → Core / Config / Input / Presentation`（TECH_DESIGN §8.6 允许 UI 依赖全部）；反向零依赖。HUD 只读 `GameWorld` 的公开快照（`Roster` / `LiveRanking` / `RoundLeftSec` / `Clock.Timed` / `BestLength` / `PlayerCount` / `State`），不读蛇身数组、食物池、道具池，也不调任何写世界的接口。

---

## 3. 界面元素 → 实现位置（逐条对照）

### 3.1 `pose-snake/index.html`

| index.html | 元素 | 实现位置 |
|---|---|---|
| `#overlay .panel.title-screen` | 标题整屏（暗底 + 面板） | `TitleScreen.Build`（`Scrim` + `Panel`，面板 980×660，展开说明时 900） |
| `.brand-line .brand-tag` | MOTION ARENA | `TitleScreen.BuildHero`（`BrandTag`，`UiTexts.BrandTag`） |
| `.brand-ver` | TV EDITION | 同上（`UiTexts.BrandVersion`） |
| `.logo .snake-dot` + `h1#panelTitle` | 绿色方块 + 体感贪吃蛇 | `BuildHero`（`LogoDot` + 58px 标题，粗体；颜色是 lime→cyan 的中间色，见 §7-1） |
| `p.title-sub#panelDesc` | 举起手就能玩 · 8 条蛇同场比长度 | `BuildHero` `_subtitle`；双人切换成 `SubtitleSplit`（`SetPlayerCount`） |
| `.mode-badges` ×4 | 2:00 限时 / 8 位玩家 / 长度 决胜 / 9 屏 地图 | `BuildBadges` + `UiTexts.BadgeValue/BadgeLabel` |
| `.ps-label` | 游戏人数 | `BuildPlayerSelect` |
| `.ps-btn` ×2（`b` + `span`） | 1 人「你 + 7 个 AI」/ 2 人「左右分屏 · 6 个 AI」 | `BuildPlayerSelect`（两个 438×78 自定义按钮，`PlayerButton`） |
| `#startBtn[data-key=A]` | 开始游戏 | `BuildActions` `_start`（键帽 A + 文案，`SetStartLabel` 可改「取消启动 / 重新尝试 / 已就绪」） |
| `#kbBtn[data-key=X]` | 先用方向键玩 | `BuildActions` `_keyboard`（键帽 X） |
| `#assetState` | 「正在准备体感资源 42%」/「体感资源已就绪」 | `BuildActions` `_assetRow` + `SetAssetProgress` |
| `#panelHint` | 面板提示行 | `BuildActions` `_hint` + `SetHint` |
| `#fineprint` 3 行 | 权限 / 方向键兜底 / 本地模型 + 日志 | `BuildFineprint` + `UiTexts.Fineprint` |
| `.pad-hints`（A / X / O / SPACE） | 底部按键提示 | `BuildFineprint` 的 `PadHints`（键帽 + 文案，居中） |
| `details.rules-details` summary | 玩法与操作说明（折叠） | `BuildRules`（`▶/▼` 标记 + 点击展开；面板高度 660↔900） |
| `#rulesList` 10 条 | 玩法与操作说明全文 | `BuildRules` + `UiTexts.Rules`（两列 5 条，11px 自动换行） |
| `#quickPlayBtn` | 直接开玩（常驻、层级高于启动遮罩） | `UiRoot.BuildQuickPlay`（右上角，最后创建 → 永远最上层） |
| `#uiBar .ui-deco` | 能量条 / 扫描线 / 刻度 / 接缝 / 菱形 / 缺口 | 部分：`HudView.BuildBand`（左侧 lime 竖条、底部分隔线、右侧两个缺口、时间下方菱形）；能量 / 扫描线未做（§7-5） |
| `#cam` / `#video` | 摄像头画面 | `MirrorPanel.Build`（`RawImage`，镜像 uv；没有纹理时灰色占位 +「摄像头未就绪」） |
| `#skeleton` 画布 | 上半身骨架 | `MirrorPanel.DrawSkeleton`（8 条连线 + 圆心→手腕 + 脖子→腰刻度尺 + 0/1 标号） |
| `.cam-frame i` ×4 | 四角取景框 | `MirrorPanel.BuildCorners`（8 根短线） |
| `.cam-rec i` + LIVE | LIVE 呼吸点 | `MirrorPanel` `_liveDot`（每帧 alpha 呼吸）+ `LIVE` 文本 |
| `#camTag1/#camTag2` | 1P / 2P 徽标 | `MirrorPanel` `_tagBg`（双人才显示） |
| `.cam-speed` / `#camSpeedVal` / `#camSpeedFill` | 速度倍率条 + 读数 | `MirrorPanel` `_speedTrack/_speedFill/_speedValue`（`UiFormat.SpeedScale`、`UiRules.SpeedFill`） |
| `.cam-label` | 右手 = 方向 · 远近 = 速度 | `HudView.MakeMirrorCaption`（镜像框下沿，10px） |
| `.cam-ready` / `#camReady1/2` | 举手准备进度 | `MirrorPanel` `_readyRoot/_readyFill`（`UiRules.ShowReady/RaiseFill`，满格转金色） |
| `#hud .stat 剩余` / `#timeLeft` | 2:00 | `HudView.BuildTime` + `UiFormat.RoundTime`；最后 10 秒转橙色 |
| `#rankBlock` / `#rankK1` / `#rank` / `#rankArrow` / `.rank-total` | 我的名次 1/8 + 箭头 + 共 8 位玩家 | `HudView.BuildRank`（`RankBlock`）+ `UiFormat.Rank/Trend/Arrow` |
| `#rankBlock2` / `#rankK2` / `#rank2` / `#rankArrow2` | 2P 名次 | 同上第二份；双人才显示 |
| `#statusbar .dot` / `#status` | 状态点 + 文案 | `HudView.BuildStatus` + `UiTexts.Status(HudPhase)`（六态 + 已暂停 / 键盘模式） |
| `#buffs` / `.buff-chip` | 加速 / 磁铁的剩余秒数与进度条 | `HudView.BuildBuffChip` ×4（1P/2P 各两枚，只在生效且 > 0 秒时显示；`5.0s` / `10.0s`） |
| `#pauseScrim` / `.pause-kicker` / `strong` / `.pause-tip` | OPTIONS / 局内信息 / 设置与本局数据 / 收起 | `PauseLayer.Build`（按 P 的遮罩） |
| `#pauseStats .stat` | 长度 / 吞并 / 最长 / 道具 | `PauseLayer`（双人两行，1P/2P） |
| `#pauseStats .legacy-stat`（分数 / 最佳） | 已废弃的积分节点 | **不实现**（GDD 3.10-II：分数不进 HUD） |
| `#leaderboard` / `.lb-head` / `#lbTime` / `#lbRows` | 本局排名 · 按长度 + 8 行 | `LeaderboardView`（8 行预建；自己那行 lime 底 + 左侧色条） |
| `#padBar` | 方向键 / SPACE / O / P 常驻提示 | `HudView.BuildPadBar`（单人 / 双人两套，双人显示 1P 方向键 / 2P WASD） |
| `#hint` | 底部提示 | `HudView` `_hintRoot/_hintText` + `ShowToast`（最后 10 秒 / 导出结果 / 控制手切换） |
| `#muteBtn` | 静音按钮 | **不实现**（本构建没有音频，见 §8-13） |
| `#resultOverlay` / `.result-top` / `#resultTitle` | 结算标题 | `ResultScreen.Build` + `ResultText.Title` |
| `#resultStats` | 最长 X 节 · 历史最佳 Y 节 / 双人两人最长 | `ResultText.Stats` |
| `#skipStageBtn` | 跳过演出 › | `ResultScreen._skip`（演出没走完时显示） |
| `#resultRows` / `.result-row` ×8 | 名次 / 昵称 / 节数 / 吞·死 | `ResultScreen.BuildCell` ×8 + `ResultText.Score*`（可 `AlignToStage` 对齐舞台列距） |
| `#againBtn` / `.hint` | 再来一局 / 按 A 或举手 | `ResultScreen._again`（未演完时禁用并写「蛇还在长…」）+ `_hint` |
| `#tuning` / `.tuning-head` / `#tuningToggle` | ◆ 设置 / 调试 胶囊 / 展开 | `SettingsPanel.BuildCapsule/BuildPanel`（标题条整条可点 + 收起按钮 + 键帽 O） |
| `#sCenter` / `#vCenter` | 圆心高度 | `Kind.CenterT`（0~1，步长 .01，读数 `0.35`） |
| `#sCenterX` / `#vCenterX` | 圆心左右（%躯干） | `Kind.CenterX`（-0.3~0.3，读数「自动 / +12%」；自动值在下方读数） |
| `#sTurn` / `#vTurn` | 转向角速度 | `Kind.TurnRate`（2~18，步长 .5，`8.5`） |
| `#sSpeedMin` / `#sSpeedMax` | 速度上下限 | `Kind.SpeedMin/SpeedMax`（`0.65×` / `1.80×`） |
| `#sSpeedNear` / `#sSpeedFar` | 起速 / 满速距离 | `Kind.SpeedNear/SpeedFar`（`0.30` / `0.75`） |
| `#sSpeedSmooth` | 速度平滑 | `Kind.SpeedSmooth`（`0.09s`） |
| `#sSlow` / `#sSlowScale` | 体型减速强度 / 尺度 | `Kind.SlowStrength/SlowScale`（`20%` / `60 节`） |
| `#sGirth` / `#vGirth` | 大蛇加粗（满额） | `Kind.Girth`（`+100%`；1.00 显示「不加粗」） |
| `#sFreeze` / `#vFreeze` | 复活静止保护 | `Kind.RespawnFreeze`（`0.50s`） |
| `#selRoundMode` / `#roundReadout` | 比赛模式下拉 + 读数 | `SettingsPanel.AddModeRow` + `_modePopup`（两项都列出；无尽档给出「需改编译期常量」的提示，见 §8-1） |
| `#sAiLevel` / `#vAiLevel` | AI 难度系数 | `Kind.AiLevel`（`85%`） |
| `#sAiMistake` / `#vAiMistake` | AI 失误频率 | `Kind.AiMistake`（`10%`） |
| `#sAiPressure` / `#vAiPressure` | AI 压迫强度 | `Kind.AiPressure`（`100%`） |
| `#chkHeadStyle` | NPC 蛇头开关 | `SettingsPanel.AddHeadStyleRow`（写 `Tuning.HeadStyleOn`） |
| `#aiReadout` | 「精明 85% · 反应 0.15s · 失误 10.0s/次 · 压迫 70%」 | `RefreshReadouts`（`AiLevelLabel` + `TuningRules.ComputeAiPressure`） |
| `#speedReadout` | 当前手感汇总 | `RefreshReadouts`（转向 / 速度区间 / 减速 / 加粗） |
| `.tuning-note`（大段说明） | 每项白话说明 | 拆到 17 个滑块的 `Desc` 单行说明 + 诊断区底部一行；不再放大段文字（§7-9） |
| `.pose-diag-head` / `#poseState` | 体感识别诊断 / 状态 | `_poseState`（4Hz：未启动 / 识别中 / 信号弱·保持 / 未识别到人） |
| `#poseReadout` | 来源 / 识别率 / 角度 / distN / 速度 / 圆心 / 举手 / 死区 / 可见性 | `RefreshDiag`（三行，4Hz） |
| `.hand-btns` ×3 | 控制手 自动 / 右手 / 左手 | `AddHandRow`（写 `PoseSettingsStore.Current.Hand`） |
| `#logEnabled` / `#logCount` | 录制体感日志 / 条数 | `AddLogRow`（`PoseLog.Enabled` / `Count`） |
| `#logExport` / `#logExportCsv` / `#logClear` | 导出 JSON / CSV / 清空 | `AddLogButtons`（`PoseLog.ExportJson/ExportCsv/Clear`） |
| `#diag`（环境体检） | 浏览器环境检查 | 不适用（Unity 无浏览器）；对应能力是启动六步 + 失败分类 |

### 3.2 `pose-snake/js/main.js`

| main.js | 行为 | 实现位置 |
|---|---|---|
| `formatRoundTime`（899） | 秒 → `m:ss`，无尽 `∞` | `UiFormat.RoundTime`（向上取整，0/59/60/119/120 边界有断言） |
| `updateHUD`（905） | 时间 / 名次 / 长度 / 吞并 / 最长 / 速度读数 | `HudView.Tick` + `HudModel`（长度 / 吞并 / 最长在信息层与暂停层；速度读数改成设置面板的手感汇总） |
| `updateLeaderboard`（983） | 8 行实时榜 | `LeaderboardView.Tick` |
| `syncResultLaneSpan`（1016） | 成绩牌宽度 = 列距 × n/(n−1) | `UiLayout.ResultBoardWidth/ResultCellCenter/ResultLaneSpan` + `ResultScreen.AlignToStage` |
| `setNextRoundEnabled`（1037） | 未演完禁用 +「蛇还在长…」 | `ResultScreen.SetSettled` + `ResultText.NextRoundLabel` |
| `capturePlayerAvatar`（1056） | 结算头像（摄像头裁头） | **不实现**（§7-6） |
| `showResult`（1101） | 标题 / 成绩行 / 8 列 / 状态 / 提示 | `ResultScreen.Show` + `ResultText` + `UiTexts` |
| `updateReadyUI`（1199） | 举手进度条 | `MirrorPanel` `_readyFill` + `UiRules.ShowReady/RaiseFill` |
| `updateBuffHUD`（1229） | 道具条 / 暂停层道具行 | `HudView.UpdateBuff` + `PauseLayer.Tick` + `UiFormat.BuffSeconds` |
| `setStatus`（1259） | 状态文案 + 点颜色 | `HudView.UpdateStatus` + `UiTexts.Status` |
| `updateStatusText`（2298） | 结束 / 暂停 / 起步准备 / 复活中 / 游戏中 / 信号弱 / 未识别 | 六态基态 + 已暂停；「起步准备 / 复活中」的秒数在暂停层与信息层显示（状态条只写「游戏中」），§7-10 |
| `showBootStep`（1445） | 六步文案 | `UiTexts.BootStep` + `BootPanel.SetStage` |
| `startBootTicker/bootHint`（1428/1438） | 每秒「已等待 N 秒」（≥2s） | `UiTexts.WaitSuffix` + `BootPanel._wait`；阈值断言 0/1/1.99/2/2.4/2.6/59.6 |
| `cancelBoot`（1560） | 取消 →「重新尝试」 | `UiRoot.BeginBoot/EndBoot` + `TitleScreen.SetStartLabel` |
| `showCameraFailure`（1600） | 分类原因 + 修复建议 + 方向键 | `BootFailureInfo.For` + `BootPanel.ShowFailure` + `UiRoot.SetBootFailure` |
| `enterReady`（1676） | 摄像头就绪状态 | `HudPhase.CameraReady` + `UiRoot.EndBoot(true)`（Boot 调用） |
| `enterKeyboardMode`（1695） | 键盘模式提示 | `HudPhase.Keyboard` + `HudView` 状态点（金色）+ `UiRoot.ShowKeyboardFallback` |
| `setPlayerCount`（1742） | 单人 / 双人布局 | `UiLayout.Hud` + `UiRoot.SetPlayerCount` + 各视图 `SetPlayerCount` |
| `keydown`（2016） | 方向键 / WASD / SPACE / P / M / L / O | `UiRoot.HandleInput`：A / SPACE / ENTER 确认、X 切换 / 跳过、O 设置、P·ESC 暂停、L 导出；方向键与 WASD 归玩法（Boot） |
| `updateCameraPreview/drawOneCam`（2339/2355） | 视频 + 骨架 + 未识别原因 | `MirrorPanel.Tick/DrawSkeleton/MapPoint`（object-fit: cover 同一套映射） |
| `drawSkeleton`（pose.js 1111） | 8 条骨架线 + 刻度尺 + 方向盘 | `MirrorPanel.DrawSkeleton`（`PoseSourceBase` 的 5..12 关节下标） |
| `drawMinimap`（render.js 898） | 3×3 网格 / 位置点 / 视野框 | `MinimapView`（食物与道具点未画，§7-12） |
| `drawViewOverlay`（2508） | 准备提示 / 复活倒计时 / 四角暗角 | **未做**（§7-10）：这些是画布内文字 / 暗角，归表现层或后续中央提示层 |
| `updateDiagUI`（527） | 诊断读数 4Hz | `SettingsPanel.RefreshDiag`（同样 4Hz，不逐帧格式化） |
| `girthLabel / centerLabel / aiLabel`（568/354/364） | 读数人话化 | `UiFormat.Girth` / `UiTexts.CenterTLabel` / `UiTexts.AiLevelLabel` |
| 道具 `toFixed(1)` | `5.0s` / `10.0s` | `UiFormat.BuffSeconds`（0 秒由 `UiRules.ShowBuff` 隐藏） |

### 3.3 结算演出（`resultStage.js` → 表现层已实现，UI 只做文字）

| resultStage.js | 归属 |
|---|---|
| 0.45s 入场 / 4.6s 生长 / 冠军 1.55 屏 / 镜头 22% / 每 10 节刻度线 / 8 列蛇柱 / 冠军光晕 | `Presentation/ResultStage.cs`（**未改**） |
| 蛇头顶标「★ 1 名 · 16 节」/ 刻度数字「10 节」/「突破屏幕！」 | **缺口**：C# 的 `ResultStage` 只暴露 `CollectHeights`，没有列的世界坐标 / 顶端坐标 / 突破时刻，UI 无法精确贴标（§7-7 / §7-8） |
| 结算标题 / 成绩行 / 8 列成绩牌 / 跳过 / 再来一局 | `ResultScreen` + `ResultText` |

---

## 4. 中文字体方案（硬坑）

### 4.1 为什么不能直接用内置字体

Unity 内置的 `LegacyRuntime.ttf`（旧版 `Arial.ttf`）**不含 CJK**，直接给 `Text.font` 会整屏方块。工程不允许引入字体资源文件，所以只能从**系统字体**创建动态字体。

### 4.2 回退链（`UiFontPolicy.Candidates`，按顺序）

1. `Microsoft YaHei`（Windows 简体默认）
2. `微软雅黑`
3. `Microsoft YaHei UI`
4. `Noto Sans CJK SC`（Android 常见）
5. `Noto Sans SC`
6. `Source Han Sans SC` / `思源黑体`
7. `PingFang SC`（macOS）
8. `Hiragino Sans GB`
9. `SimHei` / `黑体`（Windows 老机器兜底）
10. `DengXian` / `Droid Sans Fallback`（Android 老系统）
11. `Noto Sans CJK TC` / `sans-serif`（通用族名）
12. `Arial Unicode MS`
→ 全部拿不到：`Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")`（拉丁可读、中文方块）。

解析流程（`UiFont.Resolve`）：

1. `Font.GetOSInstalledFontNames()` 拿系统字体名单；用 `UiFontPolicy.FindInstalled` 做「忽略大小写 + 允许系统名带后缀（Microsoft YaHei UI / 黑体-简）」的匹配；
2. 命中候选 → `Font.CreateDynamicFontFromOSFont(name, 32)`；返回 null 或抛异常就继续下一档；
3. 名单为空 / 一个都没命中 → 按候选链逐个 `CreateDynamicFontFromOSFont`（Android 上 `sans-serif` 常能拿到系统兜底字形，这是电视机型最可能成功的一档）；
4. 全失败 → 内置字体。

运行时会打一行日志（进编辑器第一眼就能确认）：

```
[UI] 中文字体：Microsoft YaHei · Microsoft YaHei(用) · 系统字体 240 款（命中候选 4 款）
```

`UiFont.Trace` / `ChosenName` / `ChosenIndex` 随时可读；`UiFont.DescribeInstalled()` 给名单摘要。

### 4.3 Android 电视上的风险（必须知道）

| 风险 | 说明 | 现在的处理 |
|---|---|---|
| 系统字体名单为空 | 部分电视的 Unity/Android 组合下 `GetOSInstalledFontNames()` 返回空数组 | 退化为「按候选链逐个试创建」，`sans-serif` / `Droid Sans Fallback` 是最后希望 |
| `CreateDynamicFontFromOSFont` **静默替换** | 找不到指定名字时有的平台不返回 null，而是给一个默认字体（不保证有中文字形） | 先查名单再创建；但**无法在不渲染的情况下验证字形覆盖**，只能靠真机看一眼 |
| 厂商裁掉 CJK 字体 | 廉价电视 / AOSP 精简系统只有 Roboto | 候选链走完 → 内置字体 → 方块。**这是本方案唯一无解的情况**；要么选带 Noto CJK 的机型，要么以后允许内置一份字体资源（当前约束禁止） |
| 动态字体图集 | 不同字号各自烘焙字形，20+ 个字号会占内存 | 字号种类已尽量复用（10/11/12/13/14/15/17/18/20/24/30/32/40/42/50/58）；真机若紧张可把 10/11 合并 |
| 没有逐字回退 | Unity 动态字体不会「中文用雅黑、拉丁用 Roboto」逐字回退，必须一款字体覆盖全部字符 | 候选链优先选覆盖中英数符号的字体（雅黑 / Noto CJK / 思源） |
| `Font` 只能主线程创建 | 首帧解析字体有一次性开销 | 只在 `UiKit.MainFont` 第一次访问时解析并缓存；Boot 在 `presenter.Build` 之前就会触发 |

**结论**：Windows / 主流 Android 电视（带 Noto Sans CJK）能正常显示中文；极端精简的电视系统可能仍出方块，此时只能换机型或放开「允许内置字体资源」的约束。这一点写进 §8-2。

---

## 5. 每帧 0 GC 的做法

| 手段 | 位置 |
|---|---|
| 文本只在数值变化时重写：`UiTextState` 缓存 int / float / 时间秒 / 字符串，`UiTextSlot` 只在返回 true 时格式化并赋 `Text.text` | `UiTextState.cs` / `UiText.cs`（断言：同一帧重复喂同一个值只写 1 次） |
| 时间按「整数秒」做脏检查，格式化 `m:ss` 只在跨秒时发生；道具按 0.1 秒；名次按整数对 | `UiTextSlot.SetRoundTime/SetBuffSeconds/SetRank` |
| 不用 `string.Format` / 插值；全部格式化走一个复用 `StringBuilder`，数字手写十进制，不产生中间字符串 | `UiFormat.cs`（`RoundTime/Rank/Percent/Girth/...`） |
| 颜色字符串只在第一次解析，之后走字典缓存 | `UiKit.Hex`（`Dictionary<string, Color>`） |
| 8 行榜单 / 8 列成绩牌 / 8 个骨架线段 / 16 个镜像框骨架图元 / 2 个视野框 × 4 边 / 4 个道具条全部**预建**，逐帧只改 `enabled`、`anchoredPosition`、`sizeDelta`、`anchorMax`、`color` | `LeaderboardView` / `ResultScreen` / `MirrorPanel` / `MinimapView` / `HudView` |
| 快照行是 struct + 固定数组（`HudRow[8]`），`HudModel.Capture` 不 new 数组、不 LINQ、不 foreach 接口 | `HudModel.cs` |
| 名次 / 位置 / 颜色 / 风格都从 `RosterSnapshot` + `LiveRanking` 直接读，不复制字符串、不拼名字 | `HudModel.Capture` |
| 结算成绩牌的锚点只在列距变化 > 0.004 时重排（否则每帧改锚点会触发 LayoutRebuilder） | `UiRoot.TickResultStage` |
| 视口只在 `Screen` 尺寸变化时重算 | `UiRoot.SyncViewport` |
| 诊断读数 4Hz（唯一的「定时字符串」），主 HUD 不参与 | `SettingsPanel.Tick`（0.25s） |
| 骨架只在 `PoseDebug.HasPose` 时画；丢帧只改 `enabled`，不重建 | `MirrorPanel.DrawSkeleton/HideSkeleton` |
| 提示条 / 最后 10 秒 / 道具汇总只在触发或 0.1 秒跳变时拼字符串 | `HudView.ShowToast/RefreshBuffLine`、`PauseLayer` |

> 唯一不能完全避免的是 UGUI 自身的顶点重建（改 `Text.text` / 改 `Image` 尺寸时），所以全部改动都发生在「真的变了」的那一帧。

---

## 6. 给 Boot 的接线说明

### 6.1 创建

```csharp
// 1) 世界 + 表现层（M2 / M5 的既有顺序）
GameWorld world = new GameWorld(playerCount);
world.Start();
ArenaPresenter presenter = new ArenaPresenter(world);

// 2) 视口先按逻辑像素喂一次（之后 UiRoot 每帧会维护）
float uiScale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
presenter.SetViewport(Screen.width / uiScale, Screen.height / uiScale);
presenter.Build(null, UiKit.MainFont);   // 中文字体由 UiKit/UiFont 提供
presenter.OnRoundRestart();

// 3) UI（必须在 presenter.Build 之后；会建 Canvas / CanvasScaler / EventSystem）
UiRoot ui = UiRoot.Create(playerCount);
ui.BindPoseLog(logs[0]);                 // 可选：设置面板的日志条数 / 导出
ui.SetCameraTexture(0, cameraTexture);   // 可选：SDK 摄像头画面；null = 灰色占位
```

`UiRoot.Create` 做的事：建 `Canvas(Overlay, sortingOrder=100)` + `CanvasScaler(1920×1080, MatchWidthOrHeight, 0.5)` + `GraphicRaycaster`；没有 `EventSystem` 时补一个 `EventSystem + StandaloneInputModule`；按顺序创建 暂停层 → HUD → 结算 → 标题 → 设置 → 启动 → 直接开玩（兄弟顺序就是绘制顺序）。

### 6.2 每帧（建议顺序）

```csharp
bool paused = ui.Paused;                       // UI 的 P 键会在上一帧翻转它
float dt = paused ? 0f : realDt * presenter.Fx.TimeScale;

world.Tick(realDt, dt, signals);               // 暂停时 realDt 照喂、dt = 0（WORLD_NOTES §3.4）
presenter.ConsumeEvents();
presenter.RenderFrame(realDt, dt);

ui.Tick(realDt, world, poses, phase, presenter);   // ← 唯一 UI 调用
```

`ui.Tick` 内部顺序：逻辑视口同步 → `HudModel.Capture` → HUD → 暂停层 → 设置诊断 → 结算列距 / 演出完成态 → 界面键。
`poses` 是每个真人槽位的 `PoseDebug`（`routers[i].Debug`），允许 null / 长度不足；`phase` 见下表。

| `HudPhase` | 什么时候传 | HUD 表现 |
|---|---|---|
| `Idle` | 标题页、还没启动 | 状态「待启动」 |
| `Booting` | 启动六步进行中 | 状态「正在启动」、镜像框未就绪 |
| `CameraReady` | 摄像头链路就绪、世界还在 Ready（等举手） | 状态「摄像头已连上」、LIVE、举手进度条 |
| `Playing` | `world.Start()` 之后 | 状态「游戏中」 |
| `Finished` | 时间到（结算页显示后 HUD 会被隐藏） | 状态「本局结束」 |
| `Cancelled` | 用户取消启动 | 状态「已取消」 |
| `Keyboard` | 无摄像头 / 主动「先用方向键玩」 | 状态「键盘模式」（金字）、镜像框占位 |
| `Paused` | **不用传**：`ui.Paused` 为 true 时 `HudModel.Capture` 会自动覆盖成「已暂停」 | 暂停层 + 状态「已暂停」 |

> 方向键 / WASD 归玩法（Boot），UI 只处理 A / X / O / P / ESC / L / SPACE / ENTER；SPACE 在标题页与结算页会分别抛 `StartRequested` / `RestartRequested`，Boot 不要再重复处理这些键，否则会双重触发。

### 6.3 事件（UI → Boot）

| 事件 | 触发 | Boot 应该做 |
|---|---|---|
| `StartRequested` | 标题页 A / SPACE / ENTER / 开始按钮 | `ui.BeginBoot()` → 走摄像头六步；每步 `ui.SetBootStage(stage, waited)` |
| `KeyboardRequested` | 「先用方向键玩」/「直接开玩」 | 建键盘源 → `world.Start()` → `presenter.OnRoundRestart()` → `ui.EndBoot(false)` → `ui.ShowGame(n)`；无摄像头时 `ui.ShowKeyboardFallback(...)` |
| `CancelBootRequested` | 启动中「取消启动」/ ESC | abort 摄像头 → `ui.EndBoot(false)` → 标题页按钮「重新尝试」 |
| `RetryBootRequested` | 失败后「重新尝试」 | 再走一遍六步（先 `ui.ClearBootFailure` 由 BeginBoot 内部完成） |
| `PlayerCountChosen(n)` | 标题页人数按钮 / X | `world.ChangePlayerCount(n)`（仅非 Playing）→ `presenter.SetPanes(n)` → `ui.SetPlayerCount(n)`（UI 已经先切了布局，重复调用幂等） |
| `PauseChanged(bool)` | P / ESC | 可选（UI 的 `Paused` 已经是权威值，Boot 每帧读即可） |
| `RestartRequested` | 结算页 A / SPACE / 再来一局 | `world.Start()` → `presenter.OnRoundRestart()` → `ui.HideResult()` → `ui.ShowGame(n)` |
| `SkipStageRequested` | 结算页 X / 跳过演出 | 见 §6.4（M5 没有 skip API，需要一次性把 `ResultStage` 推完） |

### 6.4 结算 / 跳过演出（M5 缺口的接线办法）

```csharp
if (world.IsFinished && presenter.RoundOver && ui 还在局内)
{
    presenter.EnterResult(world.Result);   // M5 的演出
    ui.ShowResult(world.Result);           // M6 的文字与成绩牌
}

ui.SkipStageRequested += () =>
{
    // M5 的 ResultStage 没有 Skip()：Tick 是 public 的，推 10 秒即可让它立刻 Done、Grow=1。
    presenter.ResultStage.Tick(10f);
    ui.SetResultSettled(true);             // 按钮立即可点（UiRoot 下一帧也会按 Done 自动同步）
};
```

`UiRoot.Tick` 每帧会按 `presenter.ResultStage.Done` 更新成绩牌的「蛇还在长… / 再来一局」状态，并用 `ViewRect(aspect)` + `ResultStage.ColumnWidth` 把 8 个成绩格对齐到蛇柱列心（`UiLayout.ResultBoardWidth` 的同一套数学，Web 用 `--result-rows-w` 做的同一件事）。

> 更干净的做法是请 M5 加一个 `ResultStage.Skip()`（一行 `_elapsed = EnterSec + GrowSec`）。本任务不能改 Presentation，所以先用上面的接线。

### 6.5 世界事件（`WorldEvent`）怎么变成提示

UI **不消费** `world.Events`（那是 M5 的 `ArenaPresenter.ConsumeEvents` 的输入，重复消费会把飘字 / 特效演两遍）。UI 的提示来源只有两类：

| 来源 | UI 的处理 |
|---|---|
| 每帧快照（时间 / 名次 / 道具 / 复活 / 阶段） | HUD 自动更新：道具条出现 / 消失、名次箭头、复活中、状态点，全部不需要 Boot 额外通知 |
| 需要「一次性 announce」的事件 | Boot 调 `ui.ShowToast(text)`；UI 自己只会为**最后 10 秒**自动弹一次（按时间跨越判断，每局一次，重开复位） |

对应关系：

| `WorldEventKind` | Boot 要不要转给 UI | 说明 |
|---|---|---|
| `Food` / `BigFood` / `Kill` / `Death` | 不需要 | 粒子 / 震屏 / 飘字归 M5；HUD 的长度、名次、吞并会自己变 |
| `Pickup` | 不需要 | 道具条从 `RosterEntry.HasBoost/HasMagnet/…LeftSec` 自动出现与倒计时 |
| `FloatText` | 不需要 | M5 已经在世界里画了；UI 再弹一次会重复 |
| `LastCall` | 不需要 | UI 在 `HudView.Tick` 里用 `UiRules.IsLastCall` 跨过 10 秒时自动 `ShowToast` 一次（`_lastCallShown`） |
| `RoundOver` | **需要** | `presenter.EnterResult(world.Result)` + `ui.ShowResult(world.Result)` |
| 启动 / 摄像头 / 键盘兜底 | **需要** | `ui.BeginBoot` / `SetBootStage` / `SetBootFailure` / `EndBoot` / `ShowKeyboardFallback` |

`WorldEvent.Own` 只用于 M5 的屏幕反馈；UI 侧的「自己」一律按 `PlayerIndex` 判定（`ResultText.IsSelf`），不依赖 `Own`。

### 6.6 双人 / 暂停 / 视口 / 摄像头画面

- **双人**：`ui.SetPlayerCount(2)` 会把镜像框 ×2、名次 ×2、道具条 ×2 按左右镜像摆好；单人时 2P 元素整体隐藏。HUD 的 1P/2P 只认 `PlayerIndex`，与名次无关。
- **暂停**：`ui.Paused` 为 true 时不要再调 `world.Tick` 的 dt（传 0 即可），`realDt` 照喂 `RenderFrame`（WORLD_NOTES §3.4）。按 P 会同时收起设置 / 信息层。
- **视口**：`UiRoot.Tick` 内部调用 `presenter.SetViewport(Screen.width/uiScale, Screen.height/uiScale)`（`uiScale = min(w/1920, h/1080)`）。**这是硬约束口径**，Boot 不要自己另算一份；如果 Boot 想更早生效，在 `presenter.Build` 前按 §6.1 先喂一次同样的值即可。
- **小地图视野框**：`UiRoot` 直接读 `presenter.CameraRig.ViewRectWorld(i)` 并用 `SimSpace.ToSimRect` 转成模拟矩形；双人两块视口各一个框（1P 绿色、2P 品红）。
- **摄像头画面**：真机由 SDK 提供 `Texture`，`ui.SetCameraTexture(i, tex)`；没有就保持灰色占位 +「摄像头未就绪」。骨架叠加只依赖 `PoseDebug`，与纹理无关。
- **体感日志**：`ui.BindPoseLog(logs[0])` 之后，设置面板的条数 / 录制开关 / 导出 JSON·CSV / 清空都可用；按 L 也会导出 JSON（与 Web 的 L 一致）。
- **资源预取**：标题页停留期间调 `ui.SetAssetProgress(0.42f, null)` → 显示「正在准备体感资源 42%」；完成后 `ui.SetAssetProgress(1f, null)` → 「体感资源已就绪」；传 `-1` 隐藏。
- **无摄像头自动落键盘**：`ui.ShowKeyboardFallback("未检测到摄像头，已切到方向键模式…")` + `ui.ShowGame(n)`，状态点走 `HudPhase.Keyboard`。
- **启动失败**：`ui.SetBootFailure(BootFailureKind.CameraDenied, detail)`，标题页开始按钮自动变「重新尝试」，卡片列出原因与建议，并保留「先用方向键玩」。
- **设置变化持久化**：设置面板直接写 `TuningStore.Current` / `PoseSettingsStore.Current`；`SettingsPanel.Changed` 事件可以在 Boot 侧存 PlayerPrefs（Web 版会自动存，本工程不在 UI 里写存档，避免和规则层抢存档键）。
- **退出**：`ui.Dispose()` 销毁 Canvas 根；`EventSystem` 是公共设施，不在这里销毁。

---

## 7. 与截图相比还差哪些视觉细节

基准：`title-final-20261112-004643.png`（标题）、`01-arena.png` / `land-pause-20261112-010044.png`（局内）、`land-result3-20261112-010017.png`（结算）、`43-boot-help.png`（启动兜底）。

| # | 差距 | 原因 / 影响 | 能否补 |
|---|---|---|---|
| 1 | **渐变文字**：标题「体感贪吃蛇」在截图里是 lime→cyan 渐变 + 发光 | UGUI `Text` 只有单色；现在用 `Lerp(lime, cyan, 0.32)` 的薄荷绿 + `Shadow` 近似 | 要真渐变需要自定义 `BaseMeshEffect` 按字符顶点着色（可做，但属于 UI 美术定制，本轮没上） |
| 2 | **字距（letter-spacing）**：截图里品牌条、徽章、状态、结算标题都有明显 tracking | UGUI `Text` 没有字距属性；本轮保文案原样，没有用空格硬凑 | 可在 `Text` 上加 `BaseMeshEffect` 逐字平移（会破坏换行），或换 TMP（约束禁止） |
| 3 | **发光 / 模糊**：截图的面板、边框、LIVE 点都有 `shadowBlur` 光晕 | UGUI 只有 `Shadow`（硬偏移），没有高斯模糊 | 需要一张预渲染的光晕贴图（属于美术资源）；本轮用「亮边 + 低 alpha 双层」近似 |
| 4 | **界面带与战场物理分离**：Web 里 `#uiBar` 是独立一行，战场带在它下面；Unity 里相机是整屏，HUD 带是**叠加**在战场顶部 148px 上 | 相机 `rect` 归 M5 / Boot；M5 的 `presenter.Build` 建全屏相机 | 若要完全一致，Boot 可把相机 `rect` 下移 `BandH`（需要改相机 rect，M5 文档说不要动；也可以让 `ArenaPresenter.SetViewport` 的可见高度减去带高，但那是 M5 的公式） |
| 5 | **装饰层**：`ui-deco` 的能量条 / 扫描线 / 刻度 / 斜接缝只做了左侧竖条、底部分隔线、右侧缺口、时间下方菱形 | 纯装饰、优先级低 | 可以继续加静态 `Image`（零风险），但会把界面带做得更花 |
| 6 | **结算头像**：截图里自己那一格有摄像头裁出来的头像 | `capturePlayerAvatar` 需要从 SDK 纹理裁头（`Texture2D` 读像素 / `RenderTexture`），UI 层只拿到 `Texture`，没有读回通路 | 需要 Boot 把「头像 `Texture`」也注入进来（`ui.SetPlayerAvatar(i, tex)`），或 SDK 提供现成头像 |
| 7 | **结算蛇头顶标**「★ 1 名 · 16 节」 | C# 的 `ResultStage` 不暴露每列的世界 x / 顶端 y / 当前高度，UI 只有 `CollectHeights`（高度数值） | 请 M5 加 `ColumnWorldX(i)` / `ColumnTopY(i)` / `CurrentGrow`，或在 M5 里直接画（它已经有全部几何） |
| 8 | **刻度数字**「10 节 / 20 节…」与「突破屏幕！」金色横幅 | 同上：`ResultStage` 只画刻度线，不知道文字该贴哪；突破时刻也没有公开字段 | 同上（M5 补一个 `BrokeScreen` / `ChampionScreenY` 即可） |
| 9 | **设置面板的大段说明**：截图是一整块 `.tuning-note` | 本轮拆成 17 条单行白话说明（更符合「每项带一句说明」的任务要求），没有保留那一大段 | 可以加回一个可折叠的「说明」块（面板会更高，需要再加滚动） |
| 10 | **局内中央提示 / 复活倒计时**：Web 在画布中央画「举手 1 秒开始」「复活中 2.4s」「待命 0.4s」 | 这些是 `drawViewOverlay` / `drawRespawn` 的画布内容，属于战场带；HUD 只做「状态点 + 名次 + 暂停层数据」 | 可以在 UI 里加一个中央提示层（不依赖世界坐标），但会盖住战场中央，本轮没做 |
| 11 | **战场四角取景框 / 暗角 / 顶部光带**（`drawArenaOverlay`） | 屏幕空间叠加，归表现层 / 后续 UI；本轮 HUD 不带 | 可用 4 个 `Image` 做（纯装饰），但要和表现层分工确认 |
| 12 | **小地图上的食物 / 道具点**：Web 画了抽稀食物与道具 | 任务只要求「9 屏分区 + 玩家位置 + 视野框」，且 HUD 不应读食物池（解耦约束） | 需要 Boot 把抽稀后的点喂给 `HudModel`（新字段），或接受只看人 |
| 13 | **静音按钮 / M 键**：Web 有喇叭图标与 M 静音 | 本构建没有音频（TECH_DESIGN R3），做一个不能响的静音是假功能 | 等音频接入后再加；`#padBar` 里也没有写 M |
| 14 | **速度读数**：Web 的 `#speedReadout` 显示「当前 34 节 · 265 px/s · 体感 1.12× · 初始的 88%」 | 设置面板只有 `HudModel`（长度 / 名次），没有 `world.SpeedOf` | 给 `HudModel` 加 `SpeedPx1` 即可（读 `world.SpeedOf` 是公开接口） |
| 15 | **名字字重 / 字号层级**：Web 用 900 字重 + 紧字距，Unity 动态字体只有合成粗体 | 已给标题 / 大数字 / 时间 / 名次加 `FontStyle.Bold`，但正文仍比截图轻 | 换更粗的中文字体（如「微软雅黑 Bold」）或内置字体资源（约束禁止） |
| 16 | **结算标题的双人措辞**：Web 写「你 第 1 名 · 玩家 2 第 2 名 · 你 获胜！」 | 本任务要求标题按「名次最好的真人」写（第 1 名 · 本局获胜！/ 第 N 名），两人的最长放到右侧成绩行 | 若要 Web 措辞，改 `ResultText.Title` 一处即可（会与任务要求冲突） |
| 17 | **实时榜显示时机**：GDD 5.2 写「展开时可见」，任务把 8 行实时榜列为常驻 HUD | 现在常驻显示；信息层只控制「长度 / 吞并 / 最长 / 道具」卡片 | 要按 GDD 的话，`HudView.SetInfoOpen` 里把 `_leader.Root` 一起显隐即可（一行） |

---

## 8. 已知限制 / 偏差（知情清单）

| # | 项 | 说明 / 处理 |
|---|---|---|
| 1 | **比赛模式无法真正切换** | `GameConfig.Round.Mode` 是 `const "timed"`，`RoundClock` 在构造时读它；设置面板的下拉两项都在，但选「无尽练习」只会提示「需要把常量改成 endless 后重新编译」。不假装生效。 |
| 2 | **Android 电视字体** | 见 §4.3；极端精简系统仍可能出方块，需真机确认。 |
| 3 | **启动第 ④ 步文案「编译 WASM 运行时」** | 这是 GDD / index.html 的产品文案；Tuanjie 上是 SDK 原生运行时。为了六步编号与文案一致保留原文，实际阶段名在 `UiTexts.BootStageName` 里叫「编译运行时」。 |
| 4 | **启动文案里的「浏览器若弹出提示」** | 改成「系统若弹出提示，请点「允许」」（Unity 没有浏览器），其余逐字保留。 |
| 5 | **界面键归属** | UI 处理 A / X / O / P / ESC / L / SPACE / ENTER；方向键 / WASD 归玩法。Boot 不要再处理 A / X / O / P，否则双重触发。 |
| 6 | **暂停的一帧延迟** | `HandleInput` 在 `ui.Tick` 末尾执行，Boot 下一帧读到 `ui.Paused` 才冻结 dt；16ms 的延迟不可见。 |
| 7 | **设置不写存档** | 面板直接改 `TuningStore` / `PoseSettingsStore`，不发 PlayerPrefs；Boot 可订阅 `SettingsPanel.Changed` 自行持久化（避免 UI 和规则层抢存档键）。 |
| 8 | **NPC 蛇头开关的即时性** | 只写 `Tuning.HeadStyleOn`；是否重洗当前这局的蛇头由 `GameWorld` 决定（世界层没有 `assignHeadStyles` 的公开入口），可能下一局才生效。 |
| 9 | **双人道具条位置** | 1P 在 1P 名次块下方、2P 在 2P 名次块下方（左右镜像），不是 Web 的单一右上角堆叠。 |
| 10 | **结算列距对齐** | 默认 8 等分 92% 屏宽；`AlignToStage` 会按舞台列距收紧。**但** C# 的 `ResultStage` 用固定 260 世界单位列宽（8 列共 2080），短局视野宽 1600 时 8 列会超出屏幕，这时成绩牌无法逐一贴住蛇柱（已被 `UiLayout.ResultBoardWidth` 夹到 98%）。这是 M5 的列宽策略差异，不是 UI 能修的。 |
| 11 | **「突破屏幕！」/ 蛇头顶标 / 刻度数字** | 见 §7-7 / §7-8；需要 M5 暴露坐标或自己画。 |
| 12 | **结算头像** | 见 §7-6；需要 Boot 注入头像纹理。 |
| 13 | **M 静音 / 音频** | 本构建没有音频；不做假按钮。 |
| 14 | **`Space` 在局内** | 不做任何事（Web 在局内也无动作）；Space 只在标题页 / 结算页。 |
| 15 | **默认展开玩法说明** | GDD 2.3-I 说「首次进入展示完整说明」；现在默认收起（与最新截图一致）。Boot 可在首次启动时调 `TitleScreen.SetRulesOpen(true)` 实现。 |
| 16 | **UI 顶层排序** | Canvas `sortingOrder = 100`，Overlay；表现层的相机在它下面。如果以后加第二个 Canvas（比如飘字层）需要重新排。 |
| 17 | **EventSystem 归属** | 没有现成 EventSystem 时 UI 会补一个；已有则复用。`Dispose` 不销毁它（可能被别的系统使用）。 |
| 18 | **逻辑像素口径的数学隐患（重要）** | 任务指定的 `uiScale = min(w/1920, h/1080)` 对 1080×2340 竖屏手机得到 1920×4160（短边 1920），按 GDD 5.3-II 仍判桌面档；只有按 dpi 折算成 432×936 才会进手机档。`UiLayout.LogicalViewport` 按指定公式实现（Boot 默认走它）；`UiLayout.CssLikeViewport(px, dpi)` 另给一份与 Web CSS px 同口径的算法，但**没有替 Boot 擅自切换**。若真机竖屏视野过大，请让 Boot 改用 CssLikeViewport 并把 `SetViewport` 的两个数换成它 —— 这是跨模块决策，UI 只提供两个函数。 |
| 19 | **并发修改提醒** | 交付期间 `Assets/Scripts/Presentation` 有另一个 agent 在改（`BakedArt.cs` / `ArenaArt.cs` / `PresColor.cs` / `Heads.cs`，14:05–14:06）。最终编译通过，但请在他们收工后再跑一次 §9.1 的命令。 |

---

## 9. 自检（没有编辑器）

### 9.1 离线编译：0 error / 0 warning

```powershell
$e = 'D:\tuanjie_editor\2022.3.61t9\Editor\Data'
$proj = 'D:\CODEX-PROJ\yoodou\pose-snack-unity'
# netstandard 2.1 ref + shims + UnityEngine.{CoreModule,UIModule,TextRenderingModule,IMGUIModule,
# InputLegacyModule,ParticleSystemModule,JSONSerializeModule,ImageConversionModule}
# + Library\ScriptAssemblies\UnityEngine.UI.dll + YoudooGame.*.dll
# 源：Assets\Scripts 下全部 78 个 .cs（含 UI 20 个新文件 + 2 个改动）
dotnet "$e\DotNetSdkRoslyn\csc.dll" /noconfig /nostdlib+ /target:library /langversion:9.0 `
  /warn:4 /warnaserror+ /out:"$env:TEMP\ui\uicheck.dll" @response.rsp
# exit 0，无任何 warning
```

- 2026-11-13 14:14 实测：**78 个源文件，exit 0**（`/warnaserror+`，无任何 warning）。
- 语言级别 9.0（与 Tuanjie 引擎一致）；`/warnaserror+` 把「未使用字段 / 未使用变量」也当错误，所以视图层没有留死代码。
- 编译桩、断言源码、临时 dll 全部在 `%TEMP%\ui`，**工程内零残留**。

### 9.2 断言：353 条，全部通过

| 组 | 条数 | 覆盖 |
|---|---:|---|
| 时间与名次 | 33 | 0 / 0.4 / 59 / 59.1 / 60 / 119 / 119.01 / 120 / 125 / 3600 / 负数 / NaN → `0:00`…`60:00`；无尽 `∞`；`CeilSeconds` 五个边界；`1 / 8`；升降箭头三种状态 + 非法枚举 |
| 数值格式 | 36 | `5.0s` / `10.0s` / `0.0s` / `3.3s`；`1.00×` / `0.65×` / `1.80×`；`+100%` / `+35%` / `不加粗` / `+0%` / `-30%`；`60 节`；`0.50s`；`-90°`；`-`；`int.MinValue` |
| 布局与缩放 | 52 | `uiScale` 1920/1280/竖屏；逻辑视口 1920×1080 / 1280×720 / 1080×2340→1920×4160；CSS 视口 1080×2340 dpi400→432×936；手机档 620/621 边界；单人/双人 HUD 开关与镜像锚点；成绩牌 8 格中心逐一等于蛇柱列心；`ResultLaneSpan` 退化 |
| 脏检查 | 26 | 重复喂字符串 / int / 时间秒 / 浮点；同一帧重复调用只写 1 次；`Reset` 后强制写 |
| 字体回退链 | 23 | 有雅黑选雅黑；只有 SimHei 退 SimHei；空名单 / null 探测 → -1；trace 含「(缺)」「(用)」「LegacyRuntime.ttf」；`Microsoft YaHei UI` 命中；`黑体-简` 命中；大小写；候选顺序与数量 |
| 启动六步 | 45 | ①~⑥ 前缀与关键词；0/7 越界；`已等待` 的 0 / 1 / 1.99 / 2 / 2.4 / 2.6 / 59.6 / NaN 边界；六步硬超时数组 20/70/20/30/25/70 |
| 状态与失败分类 | 59 | 八种状态文案（六个必需态 + 已暂停 + 键盘模式）；六类失败都有标题 / ≥1 原因 / ≥2 建议；摄像头类建议里有「方向键」；未知分类归 Unknown；圆心 / AI / 控制手 / 来源 / 丢帧原因的人话映射 |
| 结算文字 | 38 | 标题三种优先级（无结果 / 夺冠 / 第 N 名）；单人只高亮 `Player1`（即使 `Player` 指向玩家 2）；双人两人都高亮；AI 永不；`1P/2P` 徽标；`吞 1 · 死 2`；`最长 16 节` / 带历史最佳 / 破纪录只留一个；双人两人最长；空值兜底 |
| 显示规则（UiRules） | 41 | 道具 0 秒隐藏 / 进度条夹取 / NaN；速度条上下限写反 / 相等；举手归一化；最后 10 秒 10.0/10.01/0/无尽/结束/NaN；摄像头就绪的阶段集合；举手条只在 Ready；跳过与「再来一局」的可用性 |
| **合计** | **353** | **PASS = 353, FAIL = 0** |

运行方式：`mono %TEMP%\ui\uiassert.exe`（Tuanjie 自带 Mono 6.13 + `Ranking.cs` / `WorldTypes.cs` + 纯逻辑源文件 + 最小 PlayerPrefs/Vector2/FxLevel 桩）。

### 9.3 静态检查

| 检查 | 结果 |
|---|---|
| UI 目录里 `UnityEngine.Random` / `System.Random` / `Random.Range` | **0 命中** |
| `^namespace` 只有 `PoseSnake.UI` | 通过（22 个文件全部） |
| 手写 `.meta` / `.unity` / `.prefab` / 字体 / 贴图资源 | **0 个**（新 .cs 由编辑器自动生成 .meta） |
| 依赖方向 | UI → Core / Config / Input / Presentation；没有反向引用 |
| public 类型中文注释 | 全部有（`UiRoot` / `TitleScreen` / `HudView` / … / `UiFormat`） |
| 每帧字符串格式化 | 只在脏检查命中时（诊断区 4Hz 除外） |

---

## 10. 进编辑器后的 5 分钟人工清单（M6 部分）

1. 空场景 Play → 标题页：中文**不是方块**；控制台有 `[UI] 中文字体：…` 一行；若显示「内置兜底」，换一台有中文字体的机器再验。
2. 标题页：四个徽章、两枚人数按钮（1 人高亮）、开始/方向键按钮、三行 fineprint、底部 A/X/O/SPACE 全部在面板内不溢出；点「玩法与操作说明」面板变高、两列 10 条不截断。
3. 点「先用方向键玩」→ 进局内：顶部带里镜像框（灰色占位 + 摄像头未就绪 + LIVE 呼吸）、中间 2:00、右边 1 / 8 + 共 8 位玩家；右上状态「键盘模式」；左下小地图有 3×3 网格与自己的点 + 视野框；底部按键条是「← ↑ ↓ →」版本。
4. 按 O：设置面板从左侧展开，17 项滑块都能拖；拖「圆心高度」数值实时变；拖「大蛇加粗」读数是 +100% / 不加粗；「比赛模式」下拉能开、两个选项都在；诊断区在键盘模式下写「未启动」。
5. 按 P：遮罩 + OPTIONS / 局内信息 + 长度/吞并/最长/道具；再按 P 回战场。
6. 等 2 分钟（或临时把 `GameConfig.Round.DurationSec` 调小重编）：结算页标题/成绩行/8 列成绩牌出现；生长中「再来一局」是灰的「蛇还在长…」且「跳过演出 ›」可见；按 X 立刻收尾后按钮变「再来一局」。
7. 按 A 再来一局：标题不出现、直接回到局内 HUD；时间回到 2:00；名次箭头和最后 10 秒提示都复位。
8. 双人：标题选「2 人」→ 进局后两块镜像框、两块名次、两条道具条左右对称；结算 8 列里自己两人都是 lime 高亮、都带「吞/死」和 1P/2P 徽标。
9. 断网 / 拔摄像头：启动失败卡片分类正确，点「先用方向键玩」能进局；状态点变金色「键盘模式」。
10. 窗口拉成 1080×2340（或 Game 视图选竖屏）：HUD 元素不重叠、面板不越界；控制台 `[UI] 逻辑视口 …` 的值符合 `Screen/uiScale`。

---

## 11. 一句话交接

UI 层已经按「只读快照 + 脏检查 + 系统字体 + 运行时构建」四条约束交付；剩下的视觉差距集中在**文字只能单色 / 不能字距 / 没有模糊光晕**这三件 UGUI 本身的限制，以及**结算舞台的坐标没有暴露给 UI**（蛇头顶标、刻度数字、突破横幅、成绩牌精确对位）和**头像纹理没有注入通路**这几件跨模块的小接口。这些都在 §7 / §8 里写清了补法，不需要重写 UI。





