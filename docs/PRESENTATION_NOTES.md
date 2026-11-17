# 表现层交付说明（M5 · Presentation）

> 对应原型：`pose-snake/js/render.js`（1045 行）与 `pose-snake/js/fx.js`（670 行），逐段对照。
> 代码位置：`Assets/Scripts/Presentation/`，命名空间 **`PoseSnake.Presentation`**。
> 上游：`docs/WORLD_NOTES.md`（`WorldEvent` / `RosterSnapshot` / `GameWorld` 公开面）；
> 需求：`docs/GDD.md` 5.3 / 第 6 章；职责：`docs/TECH_DESIGN.md` §8.5。
> 本文件只描述 M5（表现层）；HUD / 标题 / 设置 / 小地图 / 结算文字归 M6（`docs/` 暂无 M6 说明）。

---

## 1. 文件清单

| 文件 | 行数 | 类型 | 职责 |
|-|-|-|-|
| `Presentation/SimSpace.cs` | 85 | `SimSpace` | **唯一 y 翻转点**（本轮未改动，继续作为全部坐标换算的出口） |
| `Presentation/PresConst.cs` | 595 | `PresConst` | render.js / fx.js 里"没进 config.js"的视觉数值，逐条标注原型行号 |
| `Presentation/PresColor.cs` | 371 | `PresColor` / `PresPalette` / `ColorRamp` | hex 缓存与四段渐变（**每帧不解析字符串**） |
| `Presentation/MeshPainter.cs` | 475 | `MeshPainter` | 立即模式网格：三角形 / 圆 / 环 / 弧（可整体旋转）/ 条带 / 星 / 虚线，缓冲全复用 |
| `Presentation/ArenaCanvas.cs` | 158 | `ArenaCanvas` | 一张 Mesh + 一个材质（内置 shader 三级回退）+ 每帧上传 |
| `Presentation/ArenaArt.cs` | 457 | `ArenaArt` / `IArenaArtSource` / `ArenaArtPart` / `ArtSpriteLayer` / `ArtPainter` | 素材可替换抽象 + 四层头部 key 规则（见 §6） |
| `Presentation/BakedArt.cs` | 254 | `BakedArtSource` | `Assets/Resources/Baked/` 批量预载 + 逐件静默回退（见 §6.4） |
| `Presentation/CameraRig.cs` | 357 | `ViewRules` / `ViewSize` / `CameraRig` | 视野跨度、前瞻、跟随、分屏、震屏 / 推镜落地 |
| `Presentation/SnakePath.cs` | 181 | `SnakePath` / `SnakeSkin` | 顶点上限采样 + 视觉摆动 + 每蛇配色缓存 |
| `Presentation/Backdrop.cs` | 298 | `Backdrop` | 背景三层 + 3×3 接缝（可换烘焙图块）+ 边界墙与预警 |
| `Presentation/Heads.cs` | 714 | `Heads` | 玩家原版头 + 9 款 NPC 头（**固定四层：头底 / 眼睛 / 嘴部 / 尾部，逐层可换素材**） |
| `Presentation/Renderer.cs` | 569 | `ArenaRenderer` | 食物（球体 / 表情 / 皇冠三层）/ 道具 / 蛇（三层身体 + 状态环 + 眼睛看食物） |
| `Presentation/FxParticles.cs` | 455 | `FxParticles` | 两个常驻 ParticleSystem（碎片 / 火花）+ 运行时图集 |
| `Presentation/Fx.cs` | 509 | `Fx` | 冲击波 / 尖角爆发 / 四档 impact / 削峰 / 震屏闪白推镜顿帧 |
| `Presentation/FloatText.cs` | 266 | `FloatTextPool` | 世界空间飘字文本池（UGUI Text，24 槽复用） |
| `Presentation/ResultStage.cs` | 250 | `ResultStage` | 结算比高演出（0.45s 入场 / 4.6s 生长 / 冠军 1.55 屏 / 每 10 节刻度） |
| `Presentation/ArenaPresenter.cs` | 361 | `ArenaPresenter` | 总装：创建、每帧、事件、双人分屏、结算切换、释放 |

合计 **6355 行**（含 `SimSpace` 85 行老代码）。没有新增任何 `.meta` / `.unity` / `.prefab` / 贴图 / 材质 / shader 资源文件。

---

## 2. 自检结果（没有编辑器）

### 2.1 离线编译：0 error / 0 warning

```powershell
# 真实 Tuanjie 2022.3.61t9 程序集，系统 csc（C# 5，比引擎的 C# 9 更保守）
$e = 'D:\tuanjie_editor\2022.3.61t9\Editor\Data'
csc.exe -nologo -noconfig -target:library -langversion:5 -warn:4 -nostdlib+ -out:%TEMP%\posepres\posecheck.dll `
  -r:$e\NetStandard\ref\2.1.0\netstandard.dll `
  -r:$e\NetStandard\compat\2.1.0\shims\netfx\{mscorlib,System,System.Core,System.Xml}.dll `
  -r:$e\Managed\UnityEngine\{UnityEngine.CoreModule, UnityEngine.ParticleSystemModule,
       UnityEngine.UIModule, UnityEngine.TextRenderingModule, UnityEngine.IMGUIModule,
       UnityEngine.InputLegacyModule}.dll `
  -r:<工程>\Library\ScriptAssemblies\UnityEngine.UI.dll `
  -r:<工程>\Library\ScriptAssemblies\YoudooGame.*.dll `
  (Assets\Scripts 下全部 57 个 .cs)
```

- 编译单元是 `Assets\Scripts` 下**全部**源文件（Config 3 + Core 17 + Ai 10 + Input 9 + Presentation 16 + UI 2），不是只挑子集。
- 结果：**0 error / 0 warning**。用真实引擎程序集（不是桩）同时证明了 API 签名正确（`Mesh.SetColors(List<Color32>)`、`ParticleSystem.Emit(EmitParams, int)`、`TextureSheetAnimationModule.startFrame`、`Camera.rect`、`Canvas.overrideSorting` 等）。
- 桩与断言全部在 `%TEMP%\posepres`，**没有进工程**；工程内不留编译桩。
- 语言级别钉在 C# 5：能过 5 就一定能过引擎的 C# 9。

### 2.2 断言：378 条，全部通过

运行方式：`mono %TEMP%\posepres\presassert.exe`（Tuanjie 自带 Mono 6.13 + 真实 `UnityEngine.CoreModule.dll`）。

| 组 | 条数 | 覆盖 |
|-|-|-|
| 1 视野规则 | 31 | `View` 组数值 / 1600×900 → 1600×900 / 390×700 → 640×1148.7 / 双人半屏 → 1900 上限 + 529.3 宽 / 桌面双人 1350×1518.75 / 极端竖长条截到 1900 / 窄屏下限 380 / 横屏按比例展开 / 手机档 620 边界（=620 是手机、621 不是）/ panes 0 与 5 的夹取 / 0×0 视口不产生 NaN |
| 2 相机 | 21 | 前瞻 0 / 140 / 70 / 240（夹取）/ 负速度归零 / 沿朝向与 90° 的前瞻方向 / 跟随系数 `1-e^(-9dt)` / 复活瞬移阈值 199 不 snap、201 snap / 相机中心夹取四例（含视野比世界还大时退回世界中心） |
| 3 蛇身路径 | 21 | 1 / 2 / 16 / 300 节的采样 / 首点 = 头、末点 = 尾、严格递增 / 头部 24 节密采样 / 1..400 节计数单调且永不超上限 / 每蛇顶点预算 ≤ 240 / 渲染点与碰撞坐标分离 / t 从 0 到 1 / 直行仍有余幅且 ≤ 0.8 / 急转弯摆幅 5.3 |
| 4 网格绘制器 | 12 | 四边形 4 顶点 6 索引 / `Begin` 清零 / 3 点条带 6 顶点 12 索引 / 10 段环 22 顶点 60 索引 / 8 段圆 9 顶点（圆心 + 8 个圆周点，不重复收尾）/ 12 角星 25 顶点 72 索引 / 线 4 顶点 |
| 5 背景 | 32 | 22 个光斑 / 5 色板 / 半径 ∈[260,620) / 不透明度 ∈[0.07,0.15) / 位置在世界内 / 半径与透明度的字面量 / 90 图块 / 虚线 14-18 / 点半径 2.1 / 底色中段 0.55 / 同种子可复现、换种子会变 / 墙体预警 320、线宽 14、只画 40 内、不是厚墙 / **点阵屏幕锚定**：相机平移 37,23 后每一颗点的屏幕内偏移不变、世界坐标恰平移 37,23 / 首点在图块中心 (45,45) / 平移整格不改变屏幕相位 / 双人相位 = 视口世界宽度 mod 90、接缝两侧屏幕相位连续 |
| 6 颜色与配置 | 46 | hex 缓存命中 / 解析正确 / 四段渐变 0-0.35-0.75-1 与两端色值 / 玩家 2 品红→橙 / AI 单色派生方向 / 金果 1.22 与 29.28 / 头比身体粗 12% / 6 色 5 表情 / 点阵与接缝的 RGBA / 粉红 255,90,130 与暖黄 255,220,120 / 四档 impact 全部数值 / 粒子上限 1600 |
| 7 削峰与取最大 | 42 | `IsCalm` 四组合 / 碎片 34·52·19（金果不削）/ 火花 26·40·13（金果不削）/ 波半径 ×0.62 / 跳星爆 / 两次食物仍是 5 与 0.09（不叠加）/ 死亡抬到 34/0.55/1.08/0.16 / 食物不会把粉红顶成白 / 金果暖黄 / 顿帧 0.12 与用 realDt 到期 / 闪白震屏推镜衰减 / **特效不消费玩法随机流**（`RngStreams.Food.State` 不变） |
| 8 爆开结构 | 39 | 两层波（半径 / 线宽 / 生命 / 延迟）/ 削峰 0.62 / AI 食物不震屏但有星爆 / 12·16·18 三档尖角 / 星半径 1.5r / 金果 ×1.75 与 11 震屏 / 死亡 520 环 + 18 角 + 60 半径 / 拾取不震屏不闪白 / 生命周期结束自动回收 |
| 9 上限 | 13 | 波上限 48 / 星上限 24 / 最老的被丢掉（最新一条还在）/ 粒子 900+700=1600 / 未 Build 时粒子池不创建 / 顶点硬上限 / 四档字号递增 / 飘字 24 槽 |
| 10 四层头部 + 烘焙素材 | 121 | 四层定义与绘制顺序（Neck 先画）/ 四层 key 命名（NPC + 玩家 + 彩色底 `base#c<idx>`）/ 食物·道具·点阵 key / **逐层混搭**（只有 base 有图时 eyes·mouth·neck 仍程序化）/ **头底三级优先级**（彩色底不乘色 → 白底乘色 → 程序化）/ 颜色索引取自 `RosterEntry.Color` 而非渲染序号（含"用渲染序号会取错贴图"的判别用例）/ 颈片默认乘色、四个 tint 开关互不影响 / 四层共享平移·旋转·缩放（不破层对齐）/ 多边形层逐顶点旋转 / Eyes 跟随注视方向而其它三层不动 / 9 款造型 × 4 层都出图 / 123 个 key 的路径映射 + 4 款圆头去重到同一路径 / 候选链只试到拿到为止、否定结果整链缓存 / 加载器抛异常被吞掉 / 全缺时全程序化 |

### 2.3 静态检查（TECH_DESIGN 9.3 / 9.4 / 9.5）

| 检查 | 结果 |
|-|-|
| 禁止的随机（`UnityEngine.Random` / `System.Random` / `Random.Range` …） | **0 命中**（表现层只用 `Core.DeterministicRng` 的独立美术流） |
| 半径唯一真相源（`22f` / `2.05f` / `1.12f` 只许在 `GameConfig.cs`） | **0 命中** |
| `^namespace ` 只有 `PoseSnake.*` | 通过（全部 `PoseSnake.Presentation`） |
| 手写 `.meta` / `.unity` / `.prefab` | 0 个 |
| 依赖方向 | Presentation → Core / Config（+ 唯一一处 `UnityEngine.UI`，见 §6.7） |

---

## 3. `render.js` → 实现位置（逐条对照）

| `render.js` | 原型内容 | 实现位置 | 备注 |
|-|-|-|-|
| 20-28 | `roundRect` | 无对应 | 世界图元不需要圆角矩形；UI 侧由 `UiKit` 负责 |
| 34-52 | `Background` 构造：22 个光斑（位置固定、半径 260~620、alpha 0.07~0.15、5 色调色板） | `Backdrop..ctor` + `PresConst.Backdrop` | 用 `DeterministicRng(BlobSeed)` 代替 `Math.random()`，同种子可复现 |
| 55-70 | 90px 点阵图块（圆点 2.1 + 一横一竖 14×1） | `Backdrop.DrawGrid` | **屏幕锚定**（保真，见 §7 第 1 条）；不生成 canvas pattern，直接铺图元 |
| 72-74 | `update(dt)` 累计 time | `ArenaPresenter._time` | 全部呼吸 / 旋转都读它 |
| 80-87 | 底色三段渐变 `#081226 → #060D1C(0.55) → #040914`，只填可见区 | `Backdrop.DrawBase` | 渐变轴与原型同一条线（左上 → (x+0.5w, 底)），用 6×4 顶点网格近似 |
| 90-102 | 光斑绘制（`lighter` + 径向渐变 + 视口裁剪） | `Backdrop.DrawBlobs` | 混合方式见 §7 偏差 5 |
| 104-114 | 点阵平铺（`translate(view.x, view.y)`） | `Backdrop.DrawGrid(p, view, phaseShiftX)` | 相位钉在视口左上角；双人分屏用 `phaseShiftX = i × 视口世界宽度 mod 90`（见 §7 第 1 条与 §7.1） |
| 117-138 | 3×3 分区虚线 `rgba(86,232,255,0.11)`、`[14,18]`、lineWidth 2 | `Backdrop.DrawSeams` + `MeshPainter.DashedLine` | 只画落在视野内的线 |
| 148-194 | 边界墙：只画视野内那一段、`danger = clamp(1-near/320)`、脉冲、线宽 14 | `Backdrop.DrawWalls` | 用一条 34 宽的淡线代替 `shadowBlur`（§7 偏差 5） |
| 200-279 | 食物：上下浮动 3.5、呼吸 ±6%、外发光 2.4r、果冻本体偏心高光、描边、顶部高光、金果皇冠、5 种表情 | `ArenaRenderer.DrawOneFood` / `DrawCrown` / `DrawFace` | 半径直接用 `FoodEntry.R`（金果已是 24×1.22=29.28） |
| 282-369 | 表情细节（眨眼周期 3.2s、眼位 r·0.34、嘴 y=r·0.44、吐舌 / 瞪眼 / 笑 / 困倦） | `ArenaRenderer.DrawFace` / `DrawEye` | 金果强制 `wide`（GDD 6.3-III） |
| 376-457 | 道具：呼吸 4、外发光 2.6r、旋转虚线环 r·1.35、深色底盘 + 白描边、闪电 / 马蹄图标 | `ArenaRenderer.DrawOnePowerup` / `DrawBolt` / `DrawMagnet` | 中文标签归 M6（§7 偏差 7） |
| 468-530 | 蛇：外光晕（R·2+30, alpha .13）→ 深色描边（+5）→ 主体渐变 → 内高光（+0, -R·0.36, 0.22） | `ArenaRenderer.DrawSnakeBody` + `MeshPainter.Strip/StripGrad` | 主体渐变改成"沿身体 t 取色"（§7 偏差 8） |
| 513-531 | 玩家四段渐变 / AI 单色派生 | `ColorRamp.Player` / `ColorRamp.Ai` + `SnakeSkin` | 颜色只解析一次，每帧只插值 |
| 555-567 | 吃到时的亮度脉冲（沿身体传递） | `ArenaRenderer.DrawSnakeBody` 第 5 段 + `Snake.GetPulse` | `GameWorld` 写头节点，`Snake.DecayPulse` 负责扩散 |
| 569-592 | 背脊鳞纹（每 2 节一条弧） | **未实现** | 每节 2 个图元 ≈ 1 万顶点，值与内高光重合（§7 偏差 6） |
| 594-595 | 蛇头 | `Heads.Draw` | 见下 |
| 597-609 | 无敌虚线环 R·1.9 | `ArenaRenderer.DrawSnakeBody` 第 8 段 | |
| 611-633 | AI 走神"?"气泡 | `Heads.DrawOverhead` | 用圆弧 + 圆点画"?"，真文字归 M6 |
| 634-662 | 静止保护期亮环 + "待命 x.xs"文字 | `Heads.DrawOverhead`（环）+ M6（文字） | |
| 664-703 | 磁铁范围圈 / 加速呼吸光晕 | `ArenaRenderer.DrawSnakeBody` 第 6 段 | 磁铁圈的径向填充改为虚线环（§7 偏差 9） |
| 705-723 | 玩家头顶道具剩余时间 | 未实现（M6 HUD） | |
| 726-870 | 蛇头：椭圆脸、顶部高光、舌头（1.8s 周期）、眼睛看食物、张嘴、眯眼 | `Heads.DrawPlayer` / `DrawEyes` / `DrawMouth` / `DrawTongue` | 眼睛朝向由 `ArenaRenderer.LookDirection` 算（最近食物 520 内） |
| 733-744 | AI 头交给 `heads.js` 的 9 款造型 | `Heads.DrawBase` / `DrawEyes` / `DrawMouth` / `DrawOverhead` | 9 款造型全部程序化重画，轮廓优先 |
| 872-892 | AI 名字 + 风格标签 | 未实现（M6 文字层） | |
| 894-994 | 小地图 | 未实现（M6） | `CameraRig.ViewRectWorld` / `CameraAt` 已给出 M6 需要的两个量 |
| 996-1045 | 战场带边缘（四角取景框 + 四边暗角 + 顶部光带） | 未实现（M6 的屏幕空间叠加） | |

### 3.1 `snake.js` 的渲染相关

| `snake.js` | 原型内容 | 实现位置 |
|-|-|-|
| 378-410 | `renderPoints()`：`amp = 0.8 + min(4.5, turnAmount·18)`、`envelope = sin(tπ)`、`sin(wavePhase - i·0.55)`、只影响渲染 | `SnakePath.BuildRenderPoints`（逐行照搬，含 `i` 用**身体原始下标**做相位） |
| 296 | `wavePhase += (2 + min(3, turnAmount·12))·dt` | `Core/Snake.cs` 已有（M1 交付），表现层只读 |

### 3.2 相机（`main.js`）

| `main.js` | 原型内容 | 实现位置 | 备注 |
|-|-|-|-|
| 1880-1920 | `viewRectFor`：短边决定跨度、手机档 640/390、夹 [380,780]、双人 ×1.5、高度上限 1900 | `ViewRules.ShortSpan` / `ViewRules.Compute` | 双人补偿改为**所有平台生效**（§7 偏差 3） |
| 1922-1934 | `snapCamera`：夹到世界内 | `ViewRules.ClampCenter` + `CameraRig.Snap` | |
| 1936-1944 | `splitHalfSize`（按像素反算） | `CameraRig.ViewRectWorld` | 用 `Camera.aspect` 反算，和渲染口径一致 |
| 1946-1973 | `updateCamera`：`k = 1-e^(-9dt)`、前瞻 `min(240, speed·0.45)`、夹取 | `ViewRules.FollowFactor` / `Lookahead` / `WithLookahead` + `CameraRig.Follow` | 前瞻改成 140×(speed/300)，夹 240（§7 偏差 4） |
| 2439-2447 | `scale = min(pxW/vp.w, pxH/vp.h) · fx.zoom`、震屏在**世界坐标**里加 | `CameraRig.SetScreenFx` + `ApplyTransforms` | 震屏偏移 = 世界坐标 (shakeX, -shakeY) |

---

## 4. `fx.js` → 实现位置（逐条对照）

| `fx.js` | 原型内容 | 实现位置 | 备注 |
|-|-|-|-|
| 22-33 | `fxSeed` / `frand` / `fpick`：特效独立随机流 | `Fx` 与 `FxParticles` 共用一个 `DeterministicRng(0x9E3779B9)` | 绝不消费玩法三条流（断言 §2.2-7） |
| 38-108 | `Particle`：形状（圆 / 方 / 星 / 火花）、重力 1150/260、阻力 2.2/5.5、生命末期收缩、alpha 淡出 | `FxParticles`（ParticleSystem） | 见 §5 |
| 113-147 | `Shockwave`：`r0→r1` 按 `easeOutCubic`、`alpha=(1-t)^1.6`、`width·(1-0.7t)` | `Fx.WaveInfo` + `Fx.Draw`（`MeshPainter.Ring`） | **恒定线宽的环**，不用贴图缩放 |
| 152-191 | `BurstStar`：`outer = r(0.6+ease·1.9)`、`inner = 0.42·outer`、`alpha=(1-t)^1.2`、`rot += 3dt` | `Fx.StarInfo` + `Fx.Draw`（`MeshPainter.StarGrad`） | 12 / 16 / 18 三档尖角 |
| 197-237 | `FloatText`：上浮 -90、`exp(-2.2dt)` 衰减、弹出 1.28 再回落、末 30% 淡出 | `FloatTextPool`（UGUI Text，世界空间） | 见 §5.3 |
| 242-342 | `Sfx` 三条合成音效 | 不在 M5 | GDD 第 7 章 / TECH_DESIGN R3 归 M6 程序化合成 |
| 347-396 | `FX` 状态 + `impact(level)` 四档 + **取最大值** | `Fx.Impact` + `Fx.PlayerOf...`→`GameConfig.Fx.Impact` | 颜色策略见 §7 偏差 2 |
| 398-485 | `explode`：34/52 碎片、26/40 火花、双层波、尖角星、**削峰**（跳星、×0.55 / ×0.50 / ×0.62） | `Fx.Explode` + `Fx.DebrisCountFor` / `SparkCountFor` / `WaveMulFor` / `SkipStarFor` + `FxParticles` | 数量用 `Emit` 精确给，不用 rate |
| 487-520 | `pickup`：14 颗星屑（角度按下标确定性）+ 双层环 + 玩家才飘字 | `Fx.Pickup` + `FxParticles.EmitPickupShards` | 不震屏不闪白 |
| 522-573 | `explodeDeath`：头部 16 颗 + 每节 6 颗、520 环、18 角星、`own / killerIsPlayer` 分档 | `Fx.ExplodeDeath` | 击杀档由世界层的 `Kill` 事件单独触发，避免同一件事响两次 |
| 575-578 | `floatText` 外部入口 | `Fx.FloatText` | |
| 580-638 | `update`：粒子上限、波 / 星 / 字回收、震屏衰减（4.6 / 8.5）、闪白 `e^-7t`、zoom `e^-8t`、hitStop | `Fx.Update`（+ `FxParticles.SetTimeScale`） | 震屏 / 闪白 / 推镜 / 顿帧用 **realDt**，粒子与自绘用 **dt** |
| 640-643 | `timeScale = hitStop>0 ? 0.12 : 1` | `Fx.TimeScale` | Boot 用它算 `dt`（TECH_DESIGN 4.1） |
| 645-660 | `drawWorld`：加色层（火花 / 波 / 星）再画非加色碎片、最后飘字 | `Fx.Draw`（波 + 星）+ 两个 ParticleSystem（碎片 / 火花） | 见 §5 |
| 662-669 | `drawFlash` 全屏闪白 | `Fx.DrawFlash` | 用一块盖住视口的四边形，每块分屏各画一次 |

### 4.1 事件 → 特效（`WorldEvent` 驱动，不轮询猜事件）

| `WorldEventKind` | 处理 |
|-|-|
| `Food` / `BigFood` | `Fx.Explode(e.Position, e.Color, e.Radius, e.Big, e.Own)`：`Own` 才出屏幕反馈 |
| `Kill` | `if (e.Own) Fx.Impact(FxLevel.Kill)`（死者位置的爆开已由同一帧的 `Death` 演过） |
| `Death` | `Fx.ExplodeDeath(e.BodyPoints, e.Position, e.Color, e.Own)` |
| `Pickup` | `Fx.Pickup(e.Position, e.Color, e.Own, 加速/磁铁文案)`；文案是 `Fx.LabelBoost` / `LabelMagnet` 预建常量 |
| `FloatText` | `Fx.FloatText(e.Position, e.Text, e.Color, e.Big ? 56 : 44, 0.8)` |
| `LastCall` | 不处理（横幅 / 提示音归 M6） |
| `RoundOver` | `ArenaPresenter.RoundOver = true`，由 Boot 调 `EnterResult` |

---

## 5. 特效实现路线（混合方案）

> 结论：**90% 的粒子量交给引擎的 ParticleSystem，三样"要精确外观"的自绘**。
> 依据：8 条蛇 + 1600 粒子的场景里，逐颗粒子都要按事件取色 / 取速度 / 取尺寸，自绘可以精确但每帧要写 6000+ 顶点；
> ParticleSystem 把这两件事交给 GPU 与 Burst 优化过的模拟，剩下的"环 / 星 / 字"用自绘才能保证恒定线宽与真文字。

### 5.1 走 ParticleSystem（`FxParticles.cs`）

| 内容 | 实现 | 为什么 |
|-|-|-|
| 彩色碎片（圆 / 方 / 星） | 常驻系统 `FxDebris`，容量 **900** | 占粒子量大头；形状靠图集 UV |
| 高速火花（细长、拖尾感） | 常驻系统 `FxSpark`，容量 **700** | 数量大、生命短（0.22~0.52s），自绘纯浪费顶点 |

- **两个池**：`Build()` 里各建一次，之后只 `Emit`。绝不每次爆开 new 系统。
- **逐粒子注入**：`Emit(EmitParams, 1)`，每颗写 position / velocity / startColor / startSize / startLifetime / rotation / angularVelocity —— 这样"碎片的 32% 是白黄色 `#FFF6B0`""火花颜色从白 / 金 / 食物色里抽"这类原型的取色逻辑能一位不差地落地。
- **图集**：运行时生成 `192×64` 的 `Texture2D`（圆 / 方 / 星三格，星形用 3×3 超采样抗锯齿）+ 一张 `32×8` 的火花条。**没有任何 .png 资源文件**。
- **形状选择**：`EmitParams` 没有 `startFrame` 字段（已用真实程序集验证，编译报 `CS1061`），所以碎片按形状分三批 Emit，**每批前写 `textureSheetAnimation.startFrame`**；火花单独一张贴图、不启用 TSA，帧序不确定性与它无关。若某版本引擎的 `startFrame` 不按批次生效，退化后果只是"圆 / 方 / 星三者互换"，不影响数量、手感与性能（已在代码注释登记）。
- **总量 1600**：`main.maxParticles` = 900 + 700，超限由 ParticleSystem 自己淘汰最老的粒子 —— 与原型"从数组头丢最老的"等价。
- **阻力换算**：原型是 `v *= exp(-k·dt)`（k = 碎片 2.2 / 火花 5.5）。Unity 的 `LimitVelocityOverLifetime.drag` 在 dt→0 时的瞬时衰减率就是 `drag`（`v *= 1/(1+drag·dt)` 的一阶近似），所以**直接取 `drag = k`**：碎片 2.2、火花 5.5。两者不是同一族公式（长时程上 Unity 的 `1/(1+d·t)` 比 `exp(-k·t)` 衰减慢），但粒子生命只有 0.2~1.1 秒，且尺寸随生命收缩，肉眼差不出——**这是本轮唯一一个"没有引擎可实测"的换算假设**，进编辑器第一件事就是对着 `01-arena.png` 复核。
- **重力换算**：`gravityModifier = 原型 gravity / 9.81`（碎片 1150/9.81 = 117.2、火花 260/9.81 = 26.5），因为 Unity 粒子重力 = `Physics.gravity × gravityModifier`，方向同为世界 -y（= 屏幕向下）。
- **尺寸 / 淡出曲线**：`sizeOverLifetime` 关键帧 (0,1)(0.65,1)(1,0) 复刻"生命末期收缩"；`colorOverLifetime` 的 alpha 关键帧 (0,1)(0.375,1)(1,0) 复刻"`min(1, t·1.6)` 淡出"。
- **时间口径**：`main.simulationSpeed` 每帧写 `Fx.TimeScale`（顿帧 0.12）—— 我们不用 `Time.timeScale`（那是全局的，会波及 UI），所以必须手动把粒子模拟跟上物理 dt 的缩放。`useUnscaledTime = false`。

### 5.2 自绘（`Fx.cs` + `MeshPainter`）

| 内容 | 为什么必须自绘 |
|-|-|
| 冲击波（双层，快 0.34s / 慢 0.62s 延迟 0.05） | 要的是**恒定线宽的扩张环**（`lineWidth·(1-0.7t)`），贴图缩放会把线宽一起拉粗，蛇头上会糊成一团白 |
| 尖角爆发（12 / 16 / 18 角，半径 1.5×食物半径） | 三角形扇一次生成，角度精确可控；削峰要**整层跳过**（不是缩到 0） |
| 飘字（真文字） | 中文没有字形资源，只能真文字渲染；烘焙成图集等于给每个文案出图，不可维护 |

### 5.3 飘字（`FloatText.cs`）

- 世界空间 `Canvas`（`RenderMode.WorldSpace` + `overrideSorting` + `sortingOrder = 10`），24 个 `Text` 槽复用，超了顶掉剩余生命最短的一条。
- 字号四档：34 / 44 / 48 / 56（`PresConst.FloatText`）；上浮 -90、`exp(-2.2dt)`、弹出 1.28、末 30% 淡出，与 fx.js 同参数。
- 中文字体：优先 `Font.CreateDynamicFontFromOSFont`（"Microsoft YaHei" 等 9 个候选），最后兜底 `LegacyRuntime.ttf`（会出方块，仅保底）。**Boot 应该把自己解析好的字体传进来**（`Build(parent, UiKit.MainFont)`），避免两处各解析一次。

### 5.4 美术随机流隔离

- 表现层只有一个随机源：`new DeterministicRng(0x9E3779B9)`（与 fx.js 的 `fxSeed` 同值），由 `Fx` 持有并传给 `FxParticles`。
- **绝不复用** `RngStreams.Food` / `RngStreams.Round` / `RngStreams.Powerup`（那三条是玩法基线）。
- 断言 §2.2-7 直接校验：跑一次 `Explode` + `Update` 之后 `RngStreams.Food.State` 不变。
- 背景光斑用另一条固定种子（`PresConst.Backdrop.BlobSeed`），只在构造时用一次。

---

## 6. 四层头部结构（可替换素材）

> 现状：**`Assets/Resources/Baked/` 里可能还没有图（或只有一部分）**。没有图的层照常走程序化绘制，
> 所以"素材没到位"与"素材到位"是同一个二进制、同一套代码，只是画出来的东西不同。

### 6.1 四层定义（固定结构，不随造型变）

一颗蛇头永远是四层叠加，**不同造型只替换各层的内容**，层结构与绑定关系完全复用（用户拍板的结构）：

| # | 层 | `Heads.Layer` | 作用 | 默认 tint | 独立变换 |
|-|-|-|-|-|-|
| 1 | 头底 | `Base` | 决定轮廓（圆 / 方 / 六边形…）与明暗，是造型的"底座" | **按颜色烘焙的底不乘色**；只有拿到白底备用图时才乘 `RosterEntry.Color`（`TintBase`） | 无（共享头部变换） |
| 2 | 眼睛 | `Eyes` | 眼球 / 瞳孔，可绕自身中心朝最近食物偏转 | 不着色（保原色） | **额外**：程序化路径瞳孔按注视方向偏移；烘焙覆盖层整体沿注视方向微位移（≤0.116r） |
| 3 | 嘴部 | `Mouth` | 嘴 / 牙 / 胡须 / 舌头（各造型差异最大的层） | 不着色 | 无 |
| 4 | 尾部（颈） | `Neck` | 头与蛇身衔接的**遮缝段**（比头略暗、向后偏） | **乘蛇色**（`TintNeck` 默认开：颈片是衔接段，实测素材近纯白） | 无 |

- **绘制顺序**：`Neck → Base → Eyes → Mouth`（`Heads.DrawOrder`）。用户给出的层序是 Base → Eyes → Mouth → Neck（枚举顺序照抄），
  但 Neck 是"垫在头底下面遮缝"的，所以实际先画它。
- **状态叠加层不算四层**：走神问号、静止保护环在 `Heads.DrawOverhead`，是状态而不是造型，不参与素材替换。
- **绑定**：四层共用同一个 `Heads.Params`（中心 / 朝向 / 半径 / 颜色），所以重生、体型加粗
  （`GameConfig.SnakeHeadRadius` = 身体半径 ×1.12 × 体型）、复活无敌环都不会破层对齐。
  断言 §2.2-10 用"平移 / 旋转 / 缩放三种变换下四层顶点同步变化"把这条钉住。

### 6.2 key 规则

| key | 内容 | 对应烘焙文件 | 优先级 |
|-|-|-|-|
| `head/<style>/base#c<idx>` | **按颜色烘焙的头底**（idx = AI 颜色索引 0..7，已是最终色） | `head_base_<style>_c<idx>.png` | 头底首选 |
| `head/<style>/base` | 白 / 中性色备用头底（运行时乘主色） | `head_base_<style>.png` | 头底次选 |
| `head/<style>/eyes` | 眼睛层（整头尺寸的覆盖层） | `eyes_<style>.png` | — |
| `head/<style>/mouth` | 嘴部层 | `mouth_<style>.png` | — |
| `head/<style>/neck` | 尾部（遮缝段） | `neck_<style>.png` | — |
| `head/player/...` | 玩家头同样四层，但**不参与 NPC 造型池与彩色底** | `head_base_player.png` 等 | — |
| `food/orb` | 食物球体（普通食物与金果共用一张，靠 tint 分色） | `food_orb.png` | — |
| `food/face/<face>` | 表情覆盖层（happy / wink / wide / tongue / sleepy） | `food_face_<face>.png` | — |
| `food/crown` | 金果皇冠（与 orb 同画布，皇冠画在应在的位置） | `food_crown.png` | — |
| `powerup/plate` | 道具底盘 + 描边（运行时乘暗色，见 §6.5） | `powerup_plate.png` | — |
| `powerup/boost` / `powerup/magnet` | 道具图标（闪电 / 马蹄） | `powerup_boost.png` / `powerup_magnet.png` | — |
| `backdrop/grid` | 背景点阵图块（90×90 世界单位，圆点在正中） | `bg_grid_tile.png` | — |

`<style>` ∈ googly / bucktooth / moustache / shocked / glitch / lowpoly / pixel / neon / block。

**颜色索引来自哪里**：`idx` 必须是**世界层分配给这条蛇的颜色**在 `GameConfig.Palette.AiColors`（= `game.js` 的 `AI_COLORS`）里的下标，
由 `SnakeSkin.ColorIndex`（从 `RosterEntry.Color` 反查）带进 `Heads.Params.ColorIndex`。
**绝不能拿"当前渲染到第几只蛇"当 idx** —— 渲染顺序与颜色分配无关，会取错贴图（断言里有判别用例）。

**去重映射（4 款圆头共用一套彩色底）**：`googly / bucktooth / moustache / shocked` 是同一个圆头轮廓，
烘焙侧只出一套彩色底，`Heads.SharedBaseStyle()` 给出共用造型，`BakedArtSource.PathCandidates()` 于是按
"自己的 → 共用的"两条路径试：例如 `head/bucktooth/base#c5` → `Baked/head_base_bucktooth_c5` → `Baked/head_base_googly_c5`。
四款最终落到**同一条路径**，而 `Resources.Load` 对同一路径返回同一实例，所以它们拿到的就是同一张贴图。
白底备用图（`head_base_<style>`）同样有这条退路。
另外烘焙侧产出的 `px_*.png` 暂时**没有对应的绘制 key**（粒子仍用运行时图集，见 §11-10），`BakedArtSource` 不加载它们。

### 6.3 逐层回退（不是整头回退）+ 头底的三级优先级

每一层都是"先问素材、拿不到就画这一层的程序化版本"；头底多一级：

```
头底：彩色底（不乘色） → 白底 + tint → 程序化
眼睛 / 嘴 / 颈：素材（按层着色策略） → 程序化
```

```csharp
public static void DrawLayer(ArtPainter art, Params prm, string styleKey, Layer layer)
{
    if (layer == Layer.Base)
    {
        BaseArt kind = BaseArtKind(styleKey, prm.ColorIndex);   // Colored / White / None
        if (kind != BaseArt.None)
        {
            string key = kind == BaseArt.Colored ? HeadBaseColored(styleKey, prm.ColorIndex) : HeadBase(styleKey);
            if (art.PushSpriteSized(key, center, -heading, radius * 2f, 1f, BaseTintFor(kind, prm.BaseColor))) return;
        }
        BaseProcedural(…);   // 两级素材都没有 → 程序化
        return;
    }
    if (art.PushSpriteSized(KeyFor(styleKey, layer), center, -heading, radius * 2f, 1f, TintFor(layer, prm.BaseColor)))
    {
        return;              // 这一层用了素材
    }
    switch (layer) { /* Neck / Eyes / Mouth 各自的程序化实现 */ }
}
```

- 于是 **"base 用图、eyes 仍程序化"是合法状态**，用户要的"不同部位差异化"（换眼神 / 换嘴型 / 换尾饰）不需要出整套图。
- 食物同理分三层：`food/orb`（乘色）/ `food/face/<face>`（原色）/ `food/crown`（原色），任一层缺失只影响那一层。
- 没有 `Source` 时 **`ArtSpriteLayer` 连对象都不创建**（零开销，"素材没到位"不会多出任何 draw call）。
- 覆盖层尺寸约定：**四层与食物的每张图都按同一块方形画布出图**（头 = 头的包围盒，食物 = 球体直径），
  运行时按"内接于 `worldSize` 见方、保持 PNG 长宽比"缩放（`ArtPainter.FitSize`），层与层自然对齐。

### 6.4 Resources 实现（`BakedArtSource`）

```csharp
// ArenaPresenter.Build() 里自动兜底：一张都没有就不注册，保持纯程序化
if (!ArenaArt.HasSource) BakedArtSource.InstallIfAvailable();
```

- **批量预载**：`InstallIfAvailable()` 把 `AllKeys()`（123 个 key：9 造型 × 4 层 + 9 造型 × 8 色的彩色底 + 玩家 4 层 +
  食物 2 + 5 张脸 + 道具 3 + 点阵 1）全问一遍，全部走 `Resources.Load<Texture2D>("Baked/…")`（Resources 自带缓存）；
  `LoadedCount == 0` 时**不注册**并返回 null。
- **命名映射**：`PathFor(key)` 给首选路径，`PathCandidates(key)` 给有序候选（头底两条，其余一条）；
  两者都是纯字符串函数，断言逐条覆盖。
- **静默回退**：加载失败 / 贴图没导入 / 抛异常 / 无引擎环境一律返回 false，**不抛异常、不打日志、不出现空画面**；
  绘制方拿到 false 就回退该层的程序化绘制。
- **否定结果缓存**：整条候选链在第一次查询后缓存（断言：同一 key 查两次，`LoadAttempts` 不再增长），不会每帧重试 I/O。
- **可注入**：`new BakedArtSource(TextureLoader)` 可换加载渠道（离线断言就是用它，完全不碰 `Resources`）。
- **`.meta`**：PNG 的 meta 由 Unity 自动导入生成，代码不创建、不修改任何资源文件。

### 6.5 tint 约定

| 层 / 元素 | 默认 | 开关 |
|-|-|-|
| 头底（彩色底 `base#c<idx>`） | **不乘色**（烘焙已是最终色；multiply 只能变暗，会把高光染平） | 无（固定） |
| 头底（白底备用 `base`） | 乘 `RosterEntry.Color` | `Heads.TintBase` |
| Eyes / Mouth | 不乘（`Color.white`，保持烘焙原色） | `Heads.TintEyes` / `TintMouth` |
| Neck | **乘蛇色**（默认开） | `Heads.TintNeck` |
| `food/orb` | 乘食物色（6 色 + 金果共用一张图） | 固定 |
| `powerup/plate` | 乘暗色 `PresPalette.BakedPlateTint`（0.32 灰：实测烘焙盘平均 209 → ≈67，落在底色与白描边之间） | 固定 |
| `food/face/*`、`food/crown`、`powerup/boost|magnet` | 不乘 | 固定 |

断言：彩色底 → white、白底 → 主色、Neck 默认主色、四个开关互不影响（翻一个不动其它层）。

### 6.6 永远程序化的三样（不做成可替换）

| 元素 | 原因 |
|-|-|
| 蛇身（任意长度连续路径 + 四段渐变 + 逐点宽度） | 长度从 16 到 300+ 节、半径 22~44 连续变化，图集切片在拼接处会出现接缝与拉伸；四段渐变必须是连续插值 |
| 冲击波（恒定线宽扩张环） | 半径从 24 到 520 连续变化，贴图缩放必然让线宽变粗（这正是原型的观感来源） |
| 飘字（真文字） | 中文没有字形资源；文案是运行时拼出来的（"加速 5s" / 玩家名），出图不可维护 |

### 6.7 关于 `UnityEngine.UI`

表现层唯一一处 `UnityEngine.UI` 依赖是 `FloatText.cs`（中文真文字必须走字体渲染）。
TECH_DESIGN §2 的依赖表里 Presentation 只允许 Core / Config —— 这是**知情偏差**：不引用 `PoseSnake.UI`（模块依赖仍然干净），只引用引擎自带的 UGUI。
如果将来改成 `TextMesh` 或 M6 的 `FloatTextLayer` 接管，`FloatTextPool` 可以整体删掉而不影响其它文件（`Fx` 只通过 `Texts.Add` / `Texts.Tick` 用它）。

---

### 6.8 素材现状（实测，供烘焙侧对齐）

用 `Assets/Resources/Baked/` 现有 PNG 实测（`System.Drawing` 采样平均色）：

| 文件 | 像素尺寸 | 不透明采样平均色 | 结论 |
|-|-|-|-|
| `head_base_googly.png` | 512×512 | (231,233,232) ≈ 白 | ✓ 作为**白底备用图**：运行时乘主色（正在补的 `head_base_<style>_c<idx>` 彩色底会优先命中、且不乘色） |
| `eyes_googly.png` | 256×256 | (175,180,178) 浅灰白 | ✓ 按"不着色"直接用 |
| `mouth_googly.png` | 320×320 | (12,45,30) 深墨绿 | ✓ 按"不着色"直接用 |
| `neck_googly.png` | 256×256 | (253,253,253) ≈ 白 | ✓ **已定案**：颈片默认乘蛇色（`TintNeck = true`），纯白正好当遮罩用 |
| `food_orb.png` | 512×512 | (230,229,231) ≈ 白 | ✓ 运行时乘食物色 |
| `food_face_happy.png` | 256×256 | (181,175,186) 浅灰 | ✓ 不着色 |
| `food_crown.png` | 320×320 | (148,112,36) 金 | ✓ 不着色 |
| `powerup_plate.png` | 576×576 | (209,207,213) 浅灰 | ✓ **已定案**：运行时乘 `BakedPlateTint`（0.32 灰），≈209 → ≈67，落在底色与白描边之间 |
| `powerup_boost.png` | 576×576 | (190,154,41) 金 | ✓ 不着色 |
| `bg_grid_tile.png` | 360×360 | (123,211,254) alpha 29 | ✓ 4 倍分辨率画一个 90 世界单位的图块 |

三个要点：

0. **彩色底（`head_base_<style>_c<idx>.png`）还在烘焙中**：到了就会自动接管（首选、不乘色）；
    没到之前全部落回"白底 + 乘色"，再不行就程序化 —— 三种状态都合法，不需要改代码或改数据。
1. **各层的像素尺寸可以不同**（512 / 256 / 320 …），因为运行时四层都按同一个**世界尺寸**（`半径 × 2`）绘制，
   而所有图都是**正方形**，所以 `FitSize` 的内接换算不会引入偏移 —— 层与层仍然严格对齐。
   需要烘焙侧保证的是"**同一造型的四层用同一套归一化坐标**"（眼睛画在该在的位置），而不是像素尺寸相同。
2. `px_circle.png` / `px_square.png` / `px_star.png` / `px_spark.png`（128×128 白）显然是**粒子素材**，
   目前**还没有接**（`FxParticles` 仍用运行时生成的三格图集 + 火花条）。要接的话改 `FxParticles.BuildAtlasTexture`
   读这四张图即可，属于独立的一次改动；`BakedArtSource` 里没有给它们定义 key（见 §6.2 末尾）。

## 7. 与 GDD 第 6 章 / 原型的偏差（知情清单）

| # | 位置 | 原型 / GDD | 本工程 | 原因 |
|-|-|-|-|-|
| 1 | 地面点阵 | `render.js` 105-114 在 `translate(view.x, view.y)` 之后铺 pattern，而那一刻画布变换里已含相机平移 → 两次平移抵消，点阵**钉在屏幕左上角、不随相机滚动** | **已按保真要求改回原型行为**：`Backdrop.DrawGrid` 的相位钉在视口左上角（`startX = view.xMin`、点心 = 原点 + 45），相机平移时网格不动；双人分屏的相位外推见 §7.1 | GDD 6.2-I 写的"跟随相机滚动（感知移动的关键）"**与原型实际行为不符**，是文档侧对 `render.js` 的误读 —— 由文档侧修订 GDD（本轮不改 `GDD.md`）。代价：点阵不再提供移动参照，移动感只能靠世界内容（光斑 / 接缝 / 食物 / 蛇）提供 |
| 2 | 闪白色 | `fx.js` 393-395 **无条件**覆盖颜色：击杀的粉红会被下一颗食物的纯白顶掉 | 只在新一档的 flash 不小于当前值时才换色（`Fx.Impact`） | GDD 6.4 要求"击杀与死亡用粉红、金果用暖黄"；无条件覆盖会让大闪白变成纯白 |
| 3 | 双人 1.5 倍补偿 | `main.js` 1895 只在手机分支里乘 `splitSpanBoost`，桌面双人反而补偿不到 | **所有平台** panes>1 都乘 1.5（`ViewRules.ShortSpan`） | GDD 5.3-II："双人半屏再乘 1.5 倍补偿"，没有平台限定 |
| 4 | 相机前瞻 | `main.js` 1960 `min(240, speed·0.45)`（基础速度下 ≈135） | `min(240, 140 · speed/300)`（`ViewRules.Lookahead`） | GDD 5.3-I 给的是两个绝对值"140 / 上限 240"；速度 0 时不前瞻 |
| 5 | 叠加混合 | `globalCompositeOperation = 'lighter'`（光斑 / 蛇身光晕 / 内高光 / 波 / 星） | 只有 ParticleSystem（碎片 / 火花）与飘字走引擎混合；自绘图元用"高亮 + 低 alpha"近似 | `Sprites/Default` / `UI/Default` 不暴露 blend 属性（内置、构建不剥离）；不带自定义 shader 就在单 draw call 内拿不到真正的加色混合。近似在近黑底上误差最小，亮背景上会略灰 |
| 6 | 背脊鳞纹 | `render.js` 569-592 每 2 节一条弧 | **未实现** | 8 条蛇 × 120 点 × 2 图元 ≈ 1 万顶点，而它与"内高光条 + 亮脉冲"的观感高度重合 |
| 7 | 文字类元素 | AI 名字 + 风格标签、道具中文标签、玩家头顶道具倒计时、待命倒计时、小地图、战场边缘四角暗角 | **未实现**（归 M6 的 UI 层） | 表现层不持有字体与 HUD 布局；M6 的 `UI/FloatTextLayer` / `Hud` / `Minimap` 负责。世界内飘字已由 M5 用同一套字体渲染 |
| 8 | 蛇身渐变 | `render.js` 513 用"头点 → 尾点"的屏幕空间线性渐变 | 按身体参数 t（0 头 → 1 尾）逐顶点取色 | 连续路径上比屏幕空间渐变贴合身体走向；四段色值与节点位置完全一致 |
| 9 | 磁铁范围圈 | 径向渐变填充 + 虚线环 | 只画虚线环（半径 300，alpha 0.30） | 径向渐变要额外 30+ 顶点且几乎不可见；虚线环已足够表达"多近算附近" |
| 10 | 蛇头 9 款 | `heads.js` 610 行，含故障切片 / 像素块 / 霓虹描边等细节 | 程序化**简化版**：轮廓（圆 / 八边形 / 六边形 / 方块）+ 大色块五官 | 目标是"远看能区分"（GDD 6.3-II）；细节量在 24 世界单位大小的头上不可见 |
| 11 | 粒子 drag | `exp(-k·dt)` | `LimitVelocityOverLifetime.drag = k`（假设引擎内部 `v *= 1/(1+d·dt)`） | 无引擎可实测；dt→0 时两者同阶（见 §5.1） |
| 12 | 结算舞台 | `resultStage.js`（含刻度数字、名次牌、成绩条、突破屏幕提示） | 只做几何：地平线 + 每 10 节刻度 + 8 列蛇柱 + 蛇头 + 冠军光晕；文字归 M6 | 文字与布局归 UI 层；相机演出（0.45s / 4.6s / 1.55 屏 / 22%）完整实现 |
| 13 | z 排序 | TECH_DESIGN 3.4 的 z 表（背景 100 … 特效 0） | 单网格**按提交顺序**叠放（材质 `ZWrite Off` + 透明队列） | 一个 mesh 内 z 不参与排序；提交顺序就是层次，省掉 6 个材质与 6 次 draw call。需要独立物体时（素材层 / 粒子）再按 `renderQueue` 分层 |
| 14 | 音效 | `fx.js` 内置 WebAudio 合成 3 条 | **不做**（M6，TECH_DESIGN R3） | 表现层不碰 AudioSource |
| 15 | 头部结构 | 原型/`heads.js` 是"一款造型一套画法"（函数里从头画到尾） | **固定四层**（Base / Eyes / Mouth / Neck）叠加，每层独立取素材、独立回退；状态叠加层（走神问号 / 待命环）不在四层里 | 用户拍板的结构要求：换眼神 / 换嘴型 / 换尾饰可以逐件替换，不必出整套图；绑定关系（共享头部变换、Eyes 独立）由断言钉住 |
| 16 | NPC 眼睛不追食物 | `heads.js` 的 9 款造型"不跟随 lookAt（不盯着食物）" | 保持：只有玩家头的瞳孔跟着最近食物；烘焙的眼睛覆盖层则对**所有**造型按 lookAt 做微位移（≤0.116r） | 程序化 NPC 眼睛是造型的一部分（自带动画）；素材化之后"眼睛层"天然是独立一层，跟注视方向才不会显得呆 |
| 17 | 弧线参数化 | canvas 的 `ctx.arc` 是按当前变换（含朝向旋转）画的 | `MeshPainter.Arc` 增加了"整体旋转"重载：蛇头五官的弧（嘴 / 笑眼 / 波浪嘴 / 霓虹嘴）按 `-heading` 旋转 | 不加这个参数时弧口永远朝世界 +x，蛇头转向反方向时嘴会朝后（断言驱动发现的真 bug） |
| 18 | 头底着色 | 原型所有蛇头都是"当场按颜色画"，没有烘焙 | 头底改成**按颜色烘焙**（`head_base_<style>_c<idx>`），拿到彩色底就**不再乘色**；没有彩色底才退白底 + 乘色，再退程序化 | 用户拍板：multiply 只能变暗、会把原版高光染平，而高光是造型的一部分。索引必须取自 `RosterEntry.Color`（世界层分配），不能用渲染序号 |

### 7.1 点阵为什么是"屏幕锚定"（推导 + 双人分屏的相位选择）

**原型实际行为（`render.js` 104-114 行）**

```js
// 进入这里之前，画布变换是：setTransform(scale, 0, 0, scale, ox, oy)
//   ox = px + pxW/2 - camObj.x * scale + fx.shakeX * scale
ctx.translate(view.x, view.y);   // view.x = camObj.x - (pxW/scale)/2
ctx.fillStyle = pattern;         // 90×90 的图块，圆点在 (45,45)
ctx.fillRect(0, 0, view.w, view.h);
```

pattern 原点的屏幕位置 = `ox + view.x·scale = px + fx.shakeX·scale`，其中的 `camObj.x·scale` **被两次平移精确抵消**：

- 相机往右平移 → `ox` 变小、`view.x` 变大，两者对屏幕位置的贡献一负一正，和为 0；
- 所以点阵**钉在视口左上角**，相机移动时网格纹丝不动（唯一残留的是震屏那 `shakeX` 的分量）。

结论：`render.js` 的注释"点阵（跟着相机滚动）"与代码行为相反。按保真要求，实现取**屏幕锚定**：
`startX = view.xMin`、`startY = view.yMax`、点心 = 原点 + 45，相机平移只改 `view`，网格在屏幕上的相位不变（断言 §2.2-5）。

**双人分屏的相位（原型的扩展，必须自己定一个自洽口径）**

原型只有一块视口。双人时有两种选择：

| 方案 | 效果 | 判断 |
|-|-|-|
| A. 每块视口各自从自己的左上角起铺（相位互不相关） | 两块各自"钉住"，但**接缝两侧的网格相位是断的** | ✗ 点阵既然被定义成"屏幕上的纹理"，它就不该在接缝处突变 |
| B. 把点阵当成**整块屏幕**的一张纹理，pane i 的相位接在 pane i-1 后面 | 接缝两侧相位连续，像一层玻璃贴在整个屏幕上 | ✓ 采用 |

实现：`phaseShiftX = i × 视口世界宽度 mod 90`（两块视口的"每世界单位多少像素"相同，所以世界宽度可直接换算成屏幕位移）。
`i = 0` 时偏移恒为 0 —— **单人 / 主视口与原型逐像素一致**，双人只是在它右边继续同一张网格。
断言：首点在图块中心 (45,45)、pane 1 首点上移 `45 - (W mod 90)`、接缝处 `W + 首点₁ - 首点₀` 是 90 的整数倍。

**一处刻意的不保真**：原型在震屏时点阵会跟着抖（锚点取的是**未抖动**的视口角，绘制却发生在**抖动后**的变换里）。
本实现把锚点取在**抖动后**的视口角，所以震屏只抖世界内容、点阵稳定不动。
差别只在震屏的 0.3 秒内（幅度 ≤ 34 世界单位），且原型那一条本身是抖动 bug；如果将来要求逐帧逐像素对齐，把 `CameraRig` 的 shake 单独传进 `Backdrop.Draw` 即可（现在刻意没传，避免点阵在打击感最强的时候乱跳）。

---

## 8. 性能设计

### 8.1 draw call

| # | 内容 | 数量 |
|-|-|-|
| 1 | 竞技场主网格（背景三层 + 接缝 + 墙 + 食物 + 蛇 + 道具 + 波 + 星 + 闪白） | **1** |
| 2 | 碎片 ParticleSystem | 1 |
| 3 | 火花 ParticleSystem | 1 |
| 4 | 飘字 Canvas（只在有飘字时） | 1 |
| 5 | 素材层（只有注入 `ArenaArt.Source` 时，每张贴图 1 个） | 0~4 |

即**常态 4 个 draw call**（8 条蛇 + 195 食物 + 1600 粒子）。背景 / 蛇 / 食物 / 特效全部在**同一张 Mesh** 里，靠三角形提交顺序定层次。

### 8.2 零 GC 的做法

| 手段 | 位置 |
|-|-|
| 顶点 / 颜色 / 索引三个 `List<T>` 构造时按容量开好，每帧只 `Clear()` 不重建 | `MeshPainter` / `ArenaCanvas.Upload` |
| 所有图元由三角形拼出，`AddVert` 只写结构体（`Vector3` / `Color32`），不装箱、不 new 数组 | `MeshPainter` |
| 蛇身路径 / 采样下标 / 逐点颜色 / 高光色全部是成员定长数组（`Vector2[120]` 等），8 条蛇复用同一份 | `ArenaRenderer` |
| 颜色字符串只在**第一次**解析（`Dictionary<string, Color>`），四段渐变每帧只做线性插值 | `PresColor.Hex` / `ColorRamp.Eval` |
| 每条蛇的配色缓存（主色 / 头色 / 渐变），只有 `ROSTER.Color` 换了引用才重建 | `SnakeSkin` / `ArenaRenderer.SkinFor` |
| 飘字文案预建常量（"加速 5s" / "磁铁 10s"），不在拾取时拼字符串 | `Fx.LabelBoost` / `LabelMagnet` |
| 波 / 星 / 飘字全是定长结构体数组 + 手动计数，没有 `List` / LINQ / 迭代器 / 闭包 | `Fx` / `FloatTextPool` |
| 拾取文案的字符串来自 `WorldConstants` 的常量（世界层已经给好） | `ArenaPresenter.ConsumeEvents` |
| 事件遍历用 `for` + `IReadOnlyList` 索引器（不用 `foreach`，避免 `IEnumerator` 装箱） | `ArenaPresenter` |
| 不调 `mesh.RecalculateBounds()`（每帧遍历全部顶点），包围盒按世界尺寸算一次，每帧只赋值 | `ArenaCanvas` |

> 唯一无法完全避免的分配：UGUI `Text` 改文案时内部的顶点重建（引擎侧），以及第一次扩容顶点缓冲。前者每条飘字只发生一次（换槽时），后者在第一帧之后不再发生。

### 8.3 网格上限策略

1. **每蛇采样上限** `SnakePath.DefaultMaxPoints = 120`（`PresConst.Snake.MaxPathPoints`）：
   - `length ≤ 120` → 逐节全采样（16 节 = 16 点，与原型一致）；
   - `length > 120` → 头部 `24` 节全采样（蛇头附近最需要精度）+ 尾部均匀抽稀，总数恒为 120；
   - 300 节的蛇 = 120 点 = 240 顶点（三层描边再 ×3 ≈ 960），**不会随长度线性爆掉**。
2. **单帧顶点硬上限** `PresConst.VertexHardLimit = 262144`：`MeshPainter.HasRoom()` 在每个图元入口检查，超了**宁可不画**也不扩容（避免一帧 realloc 几 MB 造成尖峰）。
3. **背景点阵**只在视口内铺（1600×900 ≈ 18×10 格），视口越大铺得越多但没有无限循环。
4. **典型顶点量**（1600×900 单人）：背景 ≈ 2.8k、食物 ≈ 25 颗 × 110 = 2.7k、蛇 8 × 1000 = 8k、道具 3 × 120 = 0.4k、波 / 星 ≈ 1k → **≈ 1.5 万顶点**，容量 98304 留了 6 倍余量。

### 8.4 视口裁剪

| 内容 | 外扩 | 依据 |
|-|-|-|
| 食物 | 70 | `main.js` 2469 |
| 道具 | 90 | `main.js` 2489 |
| 蛇 | 半径 + 60（用采样点包围盒） | `main.js` snakeVisible |
| 细节档（食物 / AI 蛇） | 760 / 1000 距离 | `main.js` 2470 / 2484 |
| 光斑 / 接缝 / 墙 | 命中才画 | `render.js` 94 / 123 / 169 |

---

## 9. 给 Boot 的接线说明

### 9.1 创建

```csharp
// 1) 世界先建好（M2 的入口）
GameWorld world = new GameWorld(playerCount);
world.Start();

// 2) 表现层（此时不碰任何 UnityEngine 对象，可以随时 new）
ArenaPresenter presenter = new ArenaPresenter(world);

// 3) 屏幕尺寸用"逻辑像素"口径（与 Web 的 CSS px 同口径），手机档才判得对：
//    CanvasScaler.referenceResolution = 1920×1080 时，scaleFactor = min(Screen.width/1920, Screen.height/1080)
float uiScale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
presenter.SetViewport(Screen.width / uiScale, Screen.height / uiScale);

// 4) 建场景对象（parent 传 null 会自建根节点；字体传 M6 已解析好的中文字体）
presenter.Build(null, UiKit.MainFont);
presenter.OnRoundRestart();          // 相机立刻贴合、清特效
```

- `ArenaPresenter` 自己会创建：`PoseSnakePresentation` 根节点、1~2 台正交相机、竞技场网格、飘字画布、两个粒子系统。
- **不需要** Boot 再建 Camera；也不要给它们改 `rect` / `orthographicSize`（`CameraRig` 每帧会写回）。

### 9.2 每帧（严格照 TECH_DESIGN 4.4）

```csharp
float realDt = Mathf.Min(now - last, 0.05f);
float dt     = paused ? 0f : realDt * presenter.Fx.TimeScale;   // 顿帧只缩物理

// 1) 输入 → PoseSignal[]
// 2) 世界：内部帧序固定
world.Tick(realDt, dt, signals);

// 3) 本帧事件（必须在 Tick 之后、下一次 Tick 之前消费完）
presenter.ConsumeEvents();

// 4) 画面（内部：fx.Update → 相机跟随 → 重画整张 Mesh → 上传）
presenter.RenderFrame(realDt, dt);

// 5) HUD / 小地图（M6）：需要投影就用 presenter.CameraRig.CameraAt(i)
```

- `presenter.Fx.TimeScale` 读的是**上一帧末尾**的顿帧状态，正好对应"这一帧的物理要不要慢"。
- `ConsumeEvents()` 只读 `world.Events`，不会改世界；重复调用同一帧不会重复触发出血（事件表每帧清空）。
- `RenderFrame` 里已经做了：`fx.Update(dt, realDt)`、`cameraRig.Follow(realDt)`、`cameraRig.SetScreenFx(fx.Zoom, fx.ShakeOffset)`。Boot 不要再动相机。

### 9.3 结算 / 再来一局

```csharp
if (world.IsFinished && !presenter.RoundOver) { /* 已经消费过 RoundOver 事件 */ }

if (world.IsFinished)
{
    presenter.EnterResult(world.Result);   // 切结算演出（整屏一台相机看舞台）
    // M6：同时显示结算文字 / 成绩牌，读 world.Result.Rows
}

// 再来一局
world.Start();
presenter.OnRoundRestart();                // 清特效 + 退出结算 + 相机 snap
```

结算舞台的相机中心 / 视野高度由 `ResultStage.ViewHeight` / `CenterWorldY` 决定，`EnterResult` 之后 `RenderFrame` 自动走舞台分支；M6 若要画名次牌，可以用 `presenter.ResultStage.CollectHeights(list)` 拿 8 列当前高度，或直接用 `world.Result.Rows`。

### 9.4 双人分屏

```csharp
// 切人数（不能在 Playing 时换局，世界层自己会拒绝）
world.ChangePlayerCount(2);
presenter.SetPanes(2);      // 2 台相机、左右各 1/2 viewport、各自一个注视点
```

- 两台的注视点都来自 `world.CamTargets[playerIndex]`（死亡停在原地、复活瞬移由世界层保证）。
- 每台相机 `rect = (i/panes, 0, 1/panes, 1)`，`orthographicSize = 可见高度/2`（view 规则见 `ViewRules`）。
- 视野补偿：`panes > 1` 时短边跨度 ×1.5（GDD 5.3-II）。
- **背景 / 墙 / 闪白按块画**（与相机相关），**世界内容（食物 / 蛇 / 道具 / 粒子）只画一次**，用两块视口的并集裁剪 —— 避免两名玩家靠近时同一颗食物被两块视口各画一遍、alpha 叠成两倍。
- M6 的 HUD：第 i 块视口的相机 = `presenter.CameraRig.CameraAt(i)`；小地图的视野框 = `SimSpace.ToSimRect(presenter.CameraRig.ViewRectWorld(i))`。

### 9.5 其它接口

| 需求 | 用法 |
|-|-|
| 暂停 | **不要**调 `world.Tick`；`realDt` 照常喂给 `RenderFrame`（飘字 / 震屏继续衰减，倒计时自然冻结） |
| 屏幕旋转 / 窗口缩放 | 每帧（或 `Screen` 变化时）`presenter.SetViewport(w, h)`，内部只在变化时重算 |
| 强制显示闪白 / 推镜 | `presenter.Fx.Flash` / `FlashColor` / `Zoom` 只读；要自己画就 `MeshPainter` 画一块全屏 |
| 关闭画面（进标题页） | `presenter.Canvas.Renderer.enabled = false`，或 `presenter.ResultStage` 之外整体 SetActive |
| 退出 / 换场景 | `presenter.Dispose()`（销毁 Mesh / 材质 / 相机 / 画布 / 粒子系统） |
| 注入烘焙素材（将来） | `ArenaArt.Source = new MyAtlasSource();` 必须在 `presenter.Build(...)` **之前** |

---

## 10. 画面与截图的差距（还原不了 / 本轮没做的部分）

以 `pose-snake/screenshots/01-arena.png`（局内）、`30-rule-arena.png`（规则样张）、`title-final-*.png`（标题）、`land-result3-*.png`（结算）为基准：

| # | 差距 | 原因 / 影响 |
|-|-|-|
| 1 | **叠加混合的观感**：原型的蛇身光晕 / 背景光斑 / 冲击波是真正的加色叠加，亮区会互相"烧白" | `Sprites/Default` 不提供 Additive 混合，自绘图元只能用 alpha 近似。暗底上差异很小，蛇身交叉、粒子密集时会比截图暗一点 |
| 2 | **canvas 的 shadowBlur**（蛇身发光、墙体发光） | 用"更宽的一层淡色条带"近似，边缘是硬的、没有高斯衰减；近距离看比截图"利" |
| 3 | **背脊鳞纹**（截图里蛇身内侧那条细弧线） | 未实现（省 1 万顶点，见 §7-6） |
| 4 | **AI 名字 + 性格标签**、**道具中文标签**、**玩家头顶道具倒计时** | 表现层不持有 HUD / 字体布局，归 M6（世界内飘字已实现） |
| 5 | **小地图 + 四角取景框 + 四边暗角 + 顶部光带** | 屏幕空间叠加，归 M6 |
| 6 | **9 款 NPC 蛇头的细节**（故障切片 / 像素块 / 大板牙的具体造型） | 程序化版是"轮廓 + 大色块"的简化版；`Assets/Resources/Baked/` 里有烘焙图时，头底 / 眼睛 / 嘴 / 颈四层会分别换成图，细节以烘焙图为准 |
| 7 | **蛇头造型跟随 `lookAt`** | 程序化路径下只有玩家头的瞳孔会转向最近食物（GDD 只要求玩家；`heads.js` 的 9 款造型本来就不追食物）；烘焙的眼睛覆盖层则对所有造型做 ≤0.116r 的注视微位移（见 §6.1） |
| 8 | **结算页的名字 / 名次牌 / 成绩条 / 刻度数字 / "再来一局"按钮** | 文字与 UI 归 M6；几何演出（地平线 / 8 列蛇柱 / 每 10 节刻度 / 冠军突破屏幕）已实现 |
| 9 | **标题画面** | 完全是 M6（`TitleScreen`），表现层不参与 |
| 10 | **手机档判定口径** | 原型判的是 CSS px；Unity 只有设备像素。Boot 必须把"逻辑像素"传进 `SetViewport`，否则 1080×2340 的真机会被判成桌面档（短边 900 而不是 640） |
| 11 | **没有引擎实拍** | 本轮没有打开编辑器，所有断言都是纯逻辑 / 几何。第一次进编辑器必须按下面的人工清单复核（尤其 §5.1 的 drag 换算与图集帧序） |

### 10.1 进编辑器后的 5 分钟人工清单（M5 部分）

1. 空场景点 Play → 背景三层都在：底色渐变 / 22 个光斑 / 90 单位的点阵**钉在屏幕上**（相机平移时网格纹丝不动，与原型一致）。
2. 走一圈：蛇身是连续条带（不是一节一个圆点）、转弯时摆动更明显、直行只剩呼吸。
3. 吃一颗食物：有碎片 + 火花 + 双层环 + 尖角星；**蛇头没有被糊住**（削峰生效）。
4. 吃金果：明显更大更亮 + 皇冠 + 暖黄闪白 + 顿帧 0.05s。
5. 被 AI 弄死：粉红闪白 + 震屏 + 沿整条蛇身炸开 + "阵亡/被吃掉了"飘字；3 秒后复活、相机瞬移、无敌虚线环。
6. 靠墙：墙越靠近越亮；墙只是线不是厚墙；墙外看不到。
7. 双人模式：左右两块各自跟随、3×3 接缝对得上；点阵在两块之间**屏幕相位连续**（接缝处不出现错位）。
8. 结算：8 列蛇柱从地平线起来、冠军头顶停在屏幕上方 22%、刻度每 10 节一条、冠军最后冲出屏幕顶部。
9. 四层头部：任一造型的头 = 颈（遮缝）+ 头底 + 眼睛 + 嘴四层；`Neck` 要把蛇身与头的接缝盖住，扭头 / 变粗 / 复活无敌环时四层不散。
10. 素材缺件：`Assets/Resources/Baked/` 为空或只有一部分时，游戏照常跑、Console 无红字、缺图的层走程序化（混搭也不花）。

---

## 11. 已知限制 / 待确认

| # | 项 | 说明 | 建议 |
|-|-|-|-|
| 1 | 素材层排序 | 素材层按 `renderQueue = 3001+i` 盖在主网格之上：因为 `Baked/` 里已有图，**食物 / 头发 / 脸的素材会整体盖在世界图元之上**（包括蛇身与它自己的脖子） | 现阶段接受（每层都是"贴在世界之上"的观感）；要精确分层就把 bucket 按用途拆开并分配 queue（见第 11 条） |
| 2 | 图集帧序 | 碎片图集靠 `textureSheetAnimation.startFrame` 分批切换（`EmitParams` 没有 startFrame） | 进编辑器看一眼：若圆 / 方 / 星顺序反了，只影响碎片形状分布，改图集绘制顺序即可 |
| 3 | 粒子 drag 假设 | `LimitVelocityOverLifetime.drag = 2.2 / 5.5` 基于"引擎内部 `v *= 1/(1+d·dt)`" | 实拍对照 `01-arena.png`；如果碎片飞得太远 / 太快停，按 1.5~3 倍微调 |
| 4 | 中文字体 | `FloatTextPool` 自己解析系统字体（表现层不能引用 `PoseSnake.UI`） | Boot 传 `UiKit.MainFont`，避免两处各解析一次 |
| 5 | 逻辑像素口径 | `SetViewport` 要的是与 Web CSS px 同口径的值；传设备像素会让手机档判错 | Boot 用 `Screen.width / uiScale` |
| 6 | 结算演出的"入场 0.45s" | 目前只是把波形铺开的时间窗（相机从地平线起），没有额外的相机位移动画 | 若想要"镜头从战场拉远到舞台"的过渡，需要 `ResultStage` 增加一段相机插值（M6 可调） |
| 7 | `ArenaPresenter` 不是 MonoBehaviour |'
| 8 | ~~颈部素材是白色的~~ | **已解决**：`Heads.TintNeck` 默认打开，颈片乘蛇色（纯白素材正好当遮罩） | — |
| 9 | ~~道具底盘素材偏亮~~ | **已解决**：底盘运行时乘 `PresPalette.BakedPlateTint`（0.32 灰） | 系数写在 `PresPalette`，观感不对改一处即可 |
| 10 | `px_*.png` 尚未使用 | `px_circle` / `px_square` / `px_star` / `px_spark` 是粒子素材，`FxParticles` 仍用运行时生成的三格图集 | 接的话只改 `FxParticles.BuildAtlasTexture`（读四张图拼一张），不影响其它文件 |
| 11 | 素材层 `renderQueue` 分层 | 见第 1 条 | 素材已经到位（不是"将来"），如果要"食物在图元之下 / 蛇头之上"的精确层次，需要把 bucket 按用途拆开 | 全部由 Boot 显式驱动（`Build` / `ConsumeEvents` / `RenderFrame` / `Dispose`），没有 `Update()` | 与 TECH_DESIGN 8.6 的"Boot 是唯一入口"一致；也避免 Unity 消息名（`Update`）与逻辑方法混用 |

---

## 12. 一句话交接

> Boot 只需：`new ArenaPresenter(world)` → `SetViewport(逻辑像素)` → `Build(null, UiKit.MainFont)` →
> 每帧 `world.Tick` → `presenter.ConsumeEvents()` → `presenter.RenderFrame(realDt, dt)`；
> 结算 `presenter.EnterResult(world.Result)`，再来一局 `presenter.OnRoundRestart()`。
> 画面 = 1 张 Mesh（背景三层 + 墙 + 食物 + 蛇三层 + 波 + 星 + 闪白）+ 2 个粒子池 + 1 个飘字池，
> 常态 4 个 draw call、每帧 0 GC；素材来源默认空（全程序化），头部固定四层（Base / Eyes / Mouth / Neck），`Assets/Resources/Baked/` 里的 PNG 会被自动注册、逐层替换，缺件静默回退程序化。
