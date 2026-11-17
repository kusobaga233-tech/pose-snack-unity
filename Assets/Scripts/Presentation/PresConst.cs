using UnityEngine;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 表现层私有数值表：render.js / fx.js 里"硬编码、没进 config.js"的视觉常量，逐条标注出处行号。
    /// 玩法职责：与 AiConstants / WorldConstants 同一手法 —— 让 Backdrop / Renderer / Fx / Heads 里
    /// 一个业务数值都不写字面量，改观感只改这一处。
    /// 数值来源必须是 pose-snake/js/render.js（1045 行）与 fx.js（670 行）的原始字面量；
    /// 凡是 GameConfig 已有的（世界尺寸、蛇半径、食物半径、四档冲击、粒子上限、削峰系数）一律不抄，
    /// 直接读 GameConfig —— 两边各写一份迟早会漂移（TECH_DESIGN 9.4 的同一原则）。
    /// </summary>
    public static class PresConst
    {
        // ------------------------------------------------------------------
        // 渲染载体
        // ------------------------------------------------------------------

        /// <summary>竞技场网格对象名（整个世界的全部图元都在这一张网格里，1 个 draw call）。</summary>
        public const string MeshObjectName = "PoseSnakeArena";

        /// <summary>网格初始顶点容量。实测 8 蛇 + 195 食物 + 1600 粒子峰值约 4.6 万顶点，留一倍余量。</summary>
        public const int VertexSeedCapacity = 98304;

        /// <summary>网格初始索引容量（三角形数 = 顶点数 × 1.5 的经验值）。</summary>
        public const int IndexSeedCapacity = 196608;

        /// <summary>单帧顶点硬上限：超过就停止加图元（宁可少画背景也不要 realloc 一帧 20 万顶点）。</summary>
        public const int VertexHardLimit = 262144;

        /// <summary>相机 z（正交，朝 +z 看）：世界图元全在 z = 0。</summary>
        public const float CameraZ = -10f;

        /// <summary>世界空间飘字画布 z：比 0 更靠近相机，保证盖在世界图元之上。</summary>
        public const float FloatTextZ = -1.2f;

        // ------------------------------------------------------------------
        // 背景（render.js Background 34-140）
        // ------------------------------------------------------------------

        public static class Backdrop
        {
            /// <summary>底色渐变的中段位置（render.js 84 行 addColorStop(0.55, '#060D1C')）。</summary>
            public const float BaseStopMid = 0.55f;

            /// <summary>底色渐变的采样网格（沿渐变方向切几段）：3 段渐变化成逐顶点色，6 段足够平滑。</summary>
            public const int BaseGradientSteps = 6;

            /// <summary>世界光斑个数（render.js 43 行 for i &lt; 22）。</summary>
            public const int BlobCount = 22;

            /// <summary>光斑半径区间（render.js 47 行 rnd(260, 620)）。</summary>
            public const float BlobRadiusMin = 260f;
            public const float BlobRadiusMax = 620f;

            /// <summary>光斑不透明度区间（render.js 49 行 rnd(0.07, 0.15)）。</summary>
            public const float BlobAlphaMin = 0.07f;
            public const float BlobAlphaMax = 0.15f;

            /// <summary>光斑调色板色数（render.js 42 行 5 色：蓝 / 青 / 紫 / 青绿 / 深蓝）。</summary>
            public const int BlobPaletteCount = 5;

            /// <summary>
            /// 光斑圆的段数（一个 620 半径的大光斑）。**观感修订 20 → 32**：
            /// 620 半径用 20 段时弦长 2×620×sin(π/20) ≈ 194 世界单位 ≈ 233px，光斑轮廓是肉眼可辨的 20 边形；
            /// 32 段降到 ≈122 单位 ≈ 146px，配合 0.07~0.15 的极低不透明度，棱角不再可辨。
            /// </summary>
            public const int BlobSegments = 32;

            /// <summary>光斑建造用的固定种子（表现层独立流，绝不消费玩法三条流）。</summary>
            public const uint BlobSeed = 0x51ED270Bu;

            /// <summary>点阵图块边长（render.js 56 行 size = 90）。</summary>
            public const float GridTile = 90f;

            /// <summary>点阵圆心半径（render.js 64 行 arc(size/2, size/2, 2.1)）。**观感修订 2.1 → 3.2**（×1.52）：2.1 单位只有 2.5px，上采样后是个模糊的灰点。</summary>
            public const float GridDotRadius = 3.2f;

            /// <summary>十字两条臂的半长（render.js 66 行 fillRect(size/2-0.5, size/2-7, 1, 14)）。观感修订 7 → 10.5（×1.5）。</summary>
            public const float GridCrossArm = 10.5f;

            /// <summary>十字臂宽（同上 1 像素）。观感修订 1 → 1.5：1 单位 = 1.2px，横向会闪烁。</summary>
            public const float GridCrossWidth = 1.5f;

            /// <summary>点阵圆的段数（半径 3.2 的小点）。观感修订 6 → 10：6 段在 3.2 半径下是明显六边形。</summary>
            public const int GridDotSegments = 10;

            /// <summary>3×3 分区虚线：实线段长（render.js 120 行 setLineDash([14, 18])）。观感修订 14 → 21（同比 ×1.5，理由见 SeamWidth）。</summary>
            public const float SeamDash = 21f;

            /// <summary>3×3 分区虚线：空隙长（同上）。观感修订 18 → 27（同比 ×1.5）。</summary>
            public const float SeamGap = 27f;

            /// <summary>
            /// 3×3 分区虚线线宽（render.js 119 行 lineWidth = 2）。**观感修订 2 → 3**（只改观感，不参与任何判定）：
            /// 1080p 下 1 世界单位 ≈ 1.2px（视野高 900 → 1080 行），2 单位只有 2.4px，
            /// 经电视 1080p→4K 上采样后基本被抹平；3 单位 = 3.6px，上采样后仍有 7.2px，才算"看得见的一条线"。
            /// 虚线节奏（SeamDash / SeamGap）同比 ×1.5，保持原来的疏密观感。
            /// </summary>
            public const float SeamWidth = 3f;
        }

        // ------------------------------------------------------------------
        // 边界墙（render.js drawWorldWalls 148-194）
        // ------------------------------------------------------------------

        public static class Wall
        {
            /// <summary>墙线内缩（render.js 151 行 pad = 6）。</summary>
            public const float Pad = 6f;

            /// <summary>墙体线宽（render.js 164 行 lineWidth = 14）。</summary>
            public const float Width = 14f;

            /// <summary>预警判定距离：玩家离墙 &lt; 320 开始变亮（render.js 159 行 1 - near / 320）。</summary>
            public const float WarnRange = 320f;

            /// <summary>基础不透明度（render.js 163 行 0.35 起）。</summary>
            public const float AlphaBase = 0.35f;

            /// <summary>预警叠加的不透明度（render.js 163 行 danger × 0.55）。</summary>
            public const float AlphaWarn = 0.55f;

            /// <summary>脉冲角速度：sin(now / 140ms) → 周期 0.88 秒。</summary>
            public const float PulseSpeed = 1f / 0.14f;

            /// <summary>光晕层线宽（对应 render.js 的 shadowBlur 40：用一条更宽的淡线近似，不用阴影）。</summary>
            public const float GlowWidth = 34f;

            /// <summary>光晕层不透明度（shadowColor alpha 0.9 × 大范围摊薄）。</summary>
            public const float GlowAlpha = 0.13f;

            /// <summary>只画"看得见的一段"：视野边进入墙内这么远才画（render.js 169 行 pad + 40）。</summary>
            public const float DrawInset = 40f;
        }

        // ------------------------------------------------------------------
        // 蛇（render.js drawSnake 468-724 / snake.js renderPoints 378-410）
        // ------------------------------------------------------------------

        public static class Snake
        {
            /// <summary>外层光晕额外宽度（render.js 498 行 lineWidth = R * 2 + 30）。</summary>
            public const float GlowExtra = 30f;

            /// <summary>外层光晕不透明度（render.js 497 行 hexToRgba(col, 0.13)）。</summary>
            public const float GlowAlpha = 0.13f;

            /// <summary>
            /// 深色描边额外宽度（render.js 508 行 R * 2 + 5）。**观感修订 5 → 6**：
            /// 描边是"半径各加 OutlineExtra/2"，1080p 单人档 1 单位 = 1.2px → 单边 3.0px；
            /// 双人分屏时视野高 1012 → 1.07px/单位，单边只有 2.7px（&lt; 3px 可见线）。
            /// +1 之后分屏单边 3.2px，两种档位都在电视上采样后仍能看出描边。
            /// </summary>
            public const float OutlineExtra = 6f;

            /// <summary>内部高光条宽度倍数（render.js 551 行 R * 0.6）。</summary>
            public const float HighlightWidth = 0.6f;

            /// <summary>内部高光的屏幕位移（render.js 549 行 translate(0, -R * 0.36)）。</summary>
            public const float HighlightOffset = 0.36f;

            /// <summary>内部高光不透明度（render.js 550 行 rgba(255,255,255,0.22)）。</summary>
            public const float HighlightAlpha = 0.22f;

            /// <summary>玩家渐变四段的节点位置（render.js 517-520：0 / 0.35 / 0.75 / 1）。</summary>
            public const float GradStop1 = 0.35f;
            public const float GradStop2 = 0.75f;

            /// <summary>AI 单色派生：高光提亮量（render.js 528 行 lighten(col, 0.3)）。</summary>
            public const float AiLighten = 0.3f;

            /// <summary>AI 单色派生：阴影压暗量（render.js 530 行 darken(col, 0.28)）。</summary>
            public const float AiDarken = 0.28f;

            /// <summary>蛇头颜色提亮量（render.js 735 / 767 行 lighten(snake.color, 0.26)）。</summary>
            public const float HeadLighten = 0.26f;

            /// <summary>视觉摆动的基础幅度（snake.js 383 行 amp = 0.8 + min(4.5, turnAmount * 18)）。</summary>
            public const float WobbleBase = 0.8f;

            /// <summary>视觉摆动的转角增益（同上 ×18）。</summary>
            public const float WobbleTurnGain = 18f;

            /// <summary>视觉摆动的最大附加幅度（同上 min(4.5, …)）。</summary>
            public const float WobbleTurnMax = 4.5f;

            /// <summary>摆动相位沿身体的波长（snake.js 405 行 sin(wavePhase - i * 0.55)）。</summary>
            public const float WobblePhaseStep = 0.55f;

            /// <summary>网格顶点上限：一条蛇最多采样这么多节画路径（超过就抽稀，见 SnakePath）。</summary>
            public const int MaxPathPoints = 240;

            /// <summary>
            /// **细分之后**的点数上限：Catmull-Rom 每个间隔插一个中点，所以最多是 2 × MaxPathPoints - 1。
            /// 存在的理由（真机 bug）：旧实现把细分结果也卡在 MaxPathPoints，而采样上限同样是 MaxPathPoints，
            /// 于是长度超过 ~120 节的蛇细分到一半就被截断 —— 只画出**前半身**，尾巴凭空消失。
            /// 这里给细分留出独立的上限，采样精度（MaxPathPoints 决定）与细分密度（这里决定）互不挤占。
            /// 顶点预算：8 条满长度蛇 × (光晕 2 + 描边 2 + 主体 5) 顶点/点 ≈ 3.5 万，远低于 VertexHardLimit。
            /// </summary>
            public const int MaxSubdividedPoints = MaxPathPoints * 2;

            /// <summary>抽稀时头部保持全采样的节数（蛇头附近最需要精度）。</summary>
            public const int DenseHeadSegments = 24;

            /// <summary>
            /// 亮度脉冲的"胀大"比例：吃到东西 / 吞并时身体会鼓起来 5%（烘进条带半宽，逐点插值，连续）。
            /// 为什么不再用一串圆盘：圆盘半径随 pulse 逐点跳变、10 段的多边形在 1.05R 半径下棱角可辨，
            /// 而且圆盘互相重叠会把 alpha 加起来 —— 沿身体出现一片一片的亮格（真机＝"一节一节的色带"）。
            /// </summary>
            public const float PulseSwell = 0.05f;

            /// <summary>
            /// 亮度脉冲往白色提亮的强度上限（烘进主体顶点色，取代原来的半透明白圆盘）。
            /// 0.55 时最亮的一节是"主色 + 55% 白"，仍能看出发色，不会糊成纯白。
            /// </summary>
            public const float PulseTint = 0.55f;

            /// <summary>头部椭圆横向半径倍数（render.js 774 行 hr * 1.06）。</summary>
            public const float HeadEllipseX = 1.06f;

            /// <summary>
            /// 角色皮肤头像的世界尺寸倍率（相对头半径）。皮肤图是 256×256 方形画布，头部内容直径约占画布 82%，
            /// 烘焙画布 440 中头底占 247（56.14%），所以画 3.777 × headRadius 时头底直径 = 2.12 × headRadius，与程序化头同口径。
            /// </summary>
            public const float SkinHeadSizeMul = 3.777f;

            /// <summary>眼睛前向位置（render.js 811 行 eyeFwd = hr * 0.32）。</summary>
            public const float EyeForward = 0.32f;

            /// <summary>眼睛侧向位置（render.js 812 行 eyeSide = hr * 0.52）。</summary>
            public const float EyeSide = 0.52f;

            /// <summary>眼睛半径（render.js 813 行 eyeR = hr * 0.34）。</summary>
            public const float EyeRadius = 0.34f;

            /// <summary>眼睛看向最近食物的最大距离（WORLD_NOTES §4 偏差 8：原型 520px）。</summary>
            public const float LookAtRange = 520f;

            /// <summary>复活无敌期的白色虚线环半径倍数（render.js 606 行 R * 1.9）。</summary>
            public const float ImmuneRing = 1.9f;

            /// <summary>静止保护期的亮环半径倍数（render.js 644 行 R * 2.4 ± 3）。</summary>
            public const float FrozenRing = 2.4f;

            /// <summary>静止保护环的呼吸幅度（同上 Math.sin(now / 90) * 3）。</summary>
            public const float FrozenRingBreath = 3f;

            /// <summary>磁铁范围圈的虚线角度步长（render.js 685 行 setLineDash([16, 18]) 的弧长折算）。</summary>
            public const float MagnetRingWidth = 3f;

            /// <summary>加速时沿蛇身的橙色呼吸光晕额外宽度（render.js 699 行 R * 2 + 20）。</summary>
            public const float BoostGlowExtra = 20f;

            /// <summary>加速光晕的基础不透明度（render.js 700 行 0.24 + 0.14 × sin）。</summary>
            public const float BoostGlowAlpha = 0.24f;

            /// <summary>加速光晕的呼吸幅度（同上）。</summary>
            public const float BoostGlowPulse = 0.14f;

            /// <summary>
            /// 身体路径的圆头/圆尾盖段数（原型的 lineCap = round）。**观感修订 10 → 24**：
            /// 尾盖半径约 12 世界单位（≈15px），10 段的弦长 9.4px 是能看出棱角的半圆；
            /// 24 段弦长降到 3.9px，与描边/光晕共用同一个段数，三层盖子轮廓一致。
            /// </summary>
            public const int CapSegments = 24;

            /// <summary>身体路径每节的浮点判定：相邻节点距离小于它就跳过（防止 NaN 与退化条带）。</summary>
            public const float MinSegLen = 0.01f;
        }

        // ------------------------------------------------------------------
        // 食物（render.js drawFood 200-369）
        // ------------------------------------------------------------------

        public static class Food
        {
            /// <summary>上下浮动幅度（render.js 201 行 Math.sin(time * 3.2 + seed) * 3.5）。</summary>
            public const float BobAmp = 3.5f;

            /// <summary>上下浮动角速度（同上 3.2）。</summary>
            public const float BobSpeed = 3.2f;

            /// <summary>呼吸缩放角速度（render.js 202 行 time * 6.5）。</summary>
            public const float BeatSpeed = 6.5f;

            /// <summary>呼吸缩放幅度（render.js 203 行 1 ± 0.06）。</summary>
            public const float BeatAmp = 0.06f;

            /// <summary>外发光半径倍数（render.js 216 行 r * 2.4）。</summary>
            public const float GlowRadius = 2.4f;

            /// <summary>外发光不透明度（render.js 217 行 普通 0.3 / 金果 0.45）。</summary>
            public const float GlowAlpha = 0.3f;
            public const float GlowAlphaBig = 0.45f;

            /// <summary>本体高光中心（render.js 225 行 createRadialGradient(-r*0.32, -r*0.4, r*0.15, …)）。</summary>
            public const float BodyGlowX = -0.32f;
            public const float BodyGlowY = -0.4f;

            /// <summary>本体渐变：内圈提亮 / 外圈压暗（render.js 226-228 行 0.5 / 0.3）。</summary>
            public const float BodyLighten = 0.5f;
            public const float BodyDarken = 0.3f;

            /// <summary>顶部高光椭圆的位置与尺寸（render.js 243 行 ellipse(-r*0.34, -r*0.42, r*0.24, r*0.15)）。</summary>
            public const float SpecX = -0.34f;
            public const float SpecY = -0.42f;
            public const float SpecRX = 0.24f;
            public const float SpecRY = 0.15f;

            /// <summary>金果皇冠的纵向位置（render.js 249 行 translate(0, -r * 0.95)）。</summary>
            public const float CrownY = 0.95f;

            /// <summary>金果皇冠的摇摆角速度与角度（render.js 250 行 sin(time * 4 + seed) * 0.12）。</summary>
            public const float CrownSpeed = 4f;
            public const float CrownSwing = 0.12f;

            /// <summary>表情：眼睛位置（render.js 285-287 行 eyeY=-r*.05 / eyeX=r*.34 / eyeR=r*.25）。</summary>
            public const float EyeY = -0.05f;
            public const float EyeX = 0.34f;
            public const float EyeR = 0.25f;

            /// <summary>眨眼周期（render.js 283 行 (time * 0.9 + seed) % 3.2 &gt; 3.0）。</summary>
            public const float BlinkPeriod = 3.2f;
            public const float BlinkSpeed = 0.9f;
            public const float BlinkTail = 0.2f;

            /// <summary>嘴巴位置与摆动（render.js 336-337 行 mouthY = r*0.44 / wob = sin(time*7+seed)*r*0.05）。</summary>
            public const float MouthY = 0.44f;
            public const float MouthWobble = 0.05f;
            public const float MouthSpeed = 7f;

            /// <summary>
            /// 食物圆盘段数（半径 24）。**观感修订 14 → 24**：半径 24 单位 ≈ 29px，14 段弦长 12.9px 的
            /// 多边形轮廓在 1080p 上直接可辨；24 段弦长 7.6px，配合 1.06× 的暗色描边盘不再看出棱角。
            /// 注意：食物实际绘制在 Renderer.DrawOneFood 里用的是同值字面量（那边同步改成 24）。
            /// </summary>
            public const int DiscSegments = 24;

            /// <summary>远景简化画法的距离阈值（main.js 2470 行 camD2 = 760²，超出只画两个点）。</summary>
            public const float DetailRange = 760f;

            /// <summary>视口裁剪的外扩量（main.js 2469 行 fm = 70）。</summary>
            public const float CullMargin = 70f;

            /// <summary>
            /// 食物绘制顺序缓冲的容量（**稳定绘制顺序**用，构造时一次性分配，之后每帧只写不改大小）。
            /// 为什么要这个缓冲：食物池用"尾元素填补"删除（FoodField.CollectEaten / TrimFarthest），
            /// 数组下标每帧都会被打乱；直接按数组顺序画，同一堆表情的叠放层次就会一帧一个样。
            /// 最坏情况：TargetCount 195 + TrimExtra 70 + 8 条蛇同时散落 8 × 64 = 512，合计 777 颗；1024 留 30% 余量。
            /// </summary>
            public const int DrawOrderCapacity = 1024;
        }

        // ------------------------------------------------------------------
        // 道具（render.js drawPowerup 376-457）
        // ------------------------------------------------------------------

        public static class Powerup
        {
            /// <summary>上下浮动幅度（render.js 378 行 Math.sin(time * 2.6 + seed) * 4）。</summary>
            public const float BobAmp = 4f;

            /// <summary>上下浮动角速度（同上 2.6）。</summary>
            public const float BobSpeed = 2.6f;

            /// <summary>外发光半径倍数（render.js 386 行 r * 2.6）。</summary>
            public const float GlowRadius = 2.6f;

            /// <summary>外发光不透明度（render.js 388 行 0.45）。</summary>
            public const float GlowAlpha = 0.45f;

            /// <summary>旋转光环半径倍数（render.js 400 行 r * 1.35）。</summary>
            public const float RingRadius = 1.35f;

            /// <summary>旋转光环角速度（render.js 395 行 rotate(time * 0.9 + seed)）。</summary>
            public const float RingSpeed = 0.9f;

            /// <summary>旋转光环虚线段数（render.js 399 行 setLineDash([10, 8])，周长约 2π×1.35r）。</summary>
            public const int RingDashes = 9;

            /// <summary>旋转光环的实线占比（10 / (10 + 8)）。</summary>
            public const float RingDuty = 10f / 18f;

            /// <summary>旋转光环线宽（render.js 397 行 lineWidth = 3）。</summary>
            public const float RingWidth = 3f;

            /// <summary>底盘不透明度与白色描边（render.js 406 行 rgba(255,255,255,0.85)）。</summary>
            public const float PlateStrokeAlpha = 0.85f;

            /// <summary>视口裁剪外扩量（main.js 2489 行 pm = 90）。</summary>
            public const float CullMargin = 90f;

            /// <summary>圆盘段数（半径 26）。**观感修订 16 → 24**：弦长 10.2px → 6.8px，底盘圆边不再有棱角。</summary>
            public const int DiscSegments = 24;
        }

        // ------------------------------------------------------------------
        // 冲击波 / 尖角爆发（fx.js Shockwave 113-147 / BurstStar 152-191）
        // ------------------------------------------------------------------

        public static class Wave
        {
            /// <summary>快环：内半径倍数 / 外半径倍数 / 线宽 / 生命（fx.js 456-459 行）。</summary>
            public const float FastR0 = 0.6f;
            public const float FastR1 = 4.2f;
            public const float FastWidth = 7f;
            public const float FastLife = 0.34f;

            /// <summary>慢环：内 / 外 / 线宽 / 生命 / 延迟（fx.js 460-463 行）。</summary>
            public const float SlowR0 = 0.4f;
            public const float SlowR1 = 6.5f;
            public const float SlowWidth = 4f;
            public const float SlowLife = 0.62f;
            public const float SlowDelay = 0.05f;

            /// <summary>衰减指数：alpha = (1 - t)^1.6，线宽 ×(1 - t × 0.7)（fx.js 139-141 行）。</summary>
            public const float AlphaPow = 1.6f;
            public const float WidthShrink = 0.7f;

            /// <summary>圆环段数（大环 520 半径，40 段）。</summary>
            public const int Segments = 40;

            /// <summary>环形带每段的三角数（每段 1 个四边形 = 2 三角形，即 1 个环段）。</summary>
            public const int MaxWaves = 48;
        }

        public static class Star
        {
            /// <summary>普通食物 / 金果 / 死亡三档尖角数（fx.js 471 / 561 行）。</summary>
            public const int SpikesFood = 12;
            public const int SpikesBig = 16;
            public const int SpikesDeath = 18;

            /// <summary>尖角爆发半径倍数（fx.js 470 行 radius * 1.5 × mult）。</summary>
            public const float RadiusMul = 1.5f;

            /// <summary>生长曲线：outer = r × (0.6 + easeOutCubic(t) × 1.9)（fx.js 171 行）。</summary>
            public const float GrowBase = 0.6f;
            public const float GrowSpan = 1.9f;

            /// <summary>内外半径比（fx.js 172 行 outer * 0.42）。</summary>
            public const float InnerRatio = 0.42f;

            /// <summary>透明衰减指数（fx.js 174 行 (1 - t)^1.2）。</summary>
            public const float AlphaPow = 1.2f;

            /// <summary>自转角速度（fx.js 166 行 rot += dt * 3）。</summary>
            public const float SpinSpeed = 3f;

            /// <summary>生命（fx.js 471 行 0.26 / 561 行 0.4）。</summary>
            public const float LifeFood = 0.26f;
            public const float LifeDeath = 0.4f;

            /// <summary>死亡尖角爆发的半径与色（fx.js 561 行 r: 60, '#FFB3C7'）。</summary>
            public const float DeathRadius = 60f;

            /// <summary>同时存在的尖角爆发上限（一次连吃也不会超过这个数）。</summary>
            public const int MaxStars = 24;
        }

        // ------------------------------------------------------------------
        // 粒子（fx.js explode 403-485 / explodeDeath 532-573）
        // ------------------------------------------------------------------

        public static class Particle
        {
            /// <summary>碎片数量：普通食物 34 / 金果 52（fx.js 415 行）。</summary>
            public const int DebrisCount = 34;
            public const int DebrisCountBig = 52;

            /// <summary>火花数量：普通 26 / 金果 40（fx.js 435 行）。</summary>
            public const int SparkCount = 26;
            public const int SparkCountBig = 40;

            /// <summary>碎片速度区间（fx.js 420 行 140 + frand × 420）与整体倍率（big ×1.75）。</summary>
            public const float DebrisSpeedMin = 140f;
            public const float DebrisSpeedSpan = 420f;

            /// <summary>碎片向上抛的初速（fx.js 424 行 vy: … - 80）。</summary>
            public const float DebrisUpKick = -80f;

            /// <summary>碎片尺寸区间（fx.js 425 行 (4 + frand × 11) × mult）。</summary>
            public const float DebrisSizeMin = 4f;
            public const float DebrisSizeSpan = 11f;

            /// <summary>碎片生命区间（fx.js 427 行 0.5 + frand × 0.6）。</summary>
            public const float DebrisLifeMin = 0.5f;
            public const float DebrisLifeSpan = 0.6f;

            /// <summary>碎片里白黄色块的比例（fx.js 426 行 frand &lt; 0.32 → '#FFF6B0'）。</summary>
            public const float DebrisWhiteChance = 0.32f;

            /// <summary>火花速度区间（fx.js 438 行 420 + frand × 780）。</summary>
            public const float SparkSpeedMin = 420f;
            public const float SparkSpeedSpan = 780f;

            /// <summary>火花尺寸区间（fx.js 442 行 1.8 + frand × 2.6）。</summary>
            public const float SparkSizeMin = 1.8f;
            public const float SparkSizeSpan = 2.6f;

            /// <summary>火花生命区间（fx.js 445 行 0.22 + frand × 0.3）。</summary>
            public const float SparkLifeMin = 0.22f;
            public const float SparkLifeSpan = 0.3f;

            /// <summary>碎片 / 火花的重力（fx.js 428 / 446 行，世界单位/秒²）。</summary>
            public const float DebrisGravity = 1150f;
            public const float SparkGravity = 260f;

            /// <summary>碎片 / 火花的阻力系数（fx.js 429 / 447 行，exp 衰减率 / 秒）。</summary>
            public const float DebrisDrag = 2.2f;
            public const float SparkDrag = 5.5f;

            /// <summary>Unity 标准重力（m/s²）：gravityModifier = gravity / 9.81。</summary>
            public const float UnityGravity = 9.81f;

            /// <summary>死亡爆开：头部 16 颗、每节 6 颗（fx.js 537 行）。</summary>
            public const int DeathHeadCount = 16;
            public const int DeathBodyCount = 6;

            /// <summary>死亡碎片的尺寸 / 速度 / 生命（fx.js 540-548 行）。</summary>
            public const float DeathSizeMin = 3f;
            public const float DeathSizeSpan = 10f;
            public const float DeathSpeedMin = 100f;
            public const float DeathSpeedSpan = 560f;
            public const float DeathLifeMin = 0.6f;
            public const float DeathLifeSpan = 0.9f;

            /// <summary>死亡碎片里纯白的比例（fx.js 546 行 frand &lt; 0.25）。</summary>
            public const float DeathWhiteChance = 0.25f;

            /// <summary>死亡碎片的重力 / 阻力（fx.js 547-548 行 900 / 1.9）。</summary>
            public const float DeathGravity = 900f;
            public const float DeathDrag = 1.9f;

            /// <summary>拾取道具的星屑数量与初速（fx.js 494-505 行 14 颗 / 260）。</summary>
            public const int PickupCount = 14;
            public const float PickupSpeed = 260f;
            public const float PickupSize = 4.5f;
            public const float PickupLife = 0.5f;
            public const float PickupSpin = 2.4f;

            /// <summary>粒子图集：3 格（圆 / 方 / 星）横向排列，运行时生成（零美术资源）。</summary>
            public const int AtlasTiles = 3;
            public const int AtlasTilePixels = 64;

            /// <summary>火花贴图尺寸（一张细长条，单独一张，避免图集帧序的不确定性）。</summary>
            public const int SparkTextureWidth = 32;
            public const int SparkTextureHeight = 8;

            /// <summary>表现层独立随机流种子（fx.js 22 行 fxSeed = 0x9E3779B9）。</summary>
            public const uint Seed = 0x9E3779B9u;

            /// <summary>生命末期收缩的起点（fx.js 70-71 行 t &lt; 0.35 时 scale = t / 0.35）。</summary>
            public const float ShrinkStart = 0.65f;

            /// <summary>淡出起点（fx.js 76 行 globalAlpha = min(1, t × 1.6)）。</summary>
            public const float FadeStart = 0.375f;
        }

        // ------------------------------------------------------------------
        // 飘字（fx.js FloatText 197-237）
        // ------------------------------------------------------------------

        public static class FloatText
        {
            /// <summary>四档字号（GDD 5.2：吞并最大号 / 击杀中号 / 其余常规）。</summary>
            public const int SizeSmall = 34;
            public const int SizeNormal = 44;
            public const int SizeMedium = 48;
            public const int SizeBig = 56;

            /// <summary>生命（fx.js 577 行 0.8 秒；拾取道具 0.9）。</summary>
            public const float Life = 0.8f;
            public const float LifePickup = 0.9f;

            /// <summary>上浮初速与衰减（fx.js 206-212 行 vy = -90 / exp(-2.2 dt)）。</summary>
            public const float RiseSpeed = 90f;
            public const float RiseDrag = 2.2f;

            /// <summary>弹出缩放：前 18% 收到 1.28，到 32% 回落到 1（fx.js 218-221 行）。</summary>
            public const float PopInEnd = 0.18f;
            public const float PopPeak = 1.28f;
            public const float PopSettle = 0.32f;

            /// <summary>末尾 30% 淡出（fx.js 224 行 t &gt; 0.7）。</summary>
            public const float FadeFrom = 0.7f;

            /// <summary>文字描边宽度相对字号的倍数（fx.js 230 行 lineWidth = size × 0.18）。</summary>
            public const float OutlineRatio = 0.18f;

            /// <summary>同时存在的飘字上限（8 条蛇同时击杀也不会刷爆）。</summary>
            public const int MaxItems = 24;

            /// <summary>拾取道具的飘字上浮起点（fx.js 517 行 y - 20）。</summary>
            public const float PickupOffsetY = 20f;
        }

        // ------------------------------------------------------------------
        // 屏幕反馈（fx.js update 585-643 / impact 383-396）
        // ------------------------------------------------------------------

        public static class Screen
        {
            /// <summary>震屏衰减：大震(&gt;18) 4.6，小震 8.5（fx.js 621 行）。</summary>
            public const float ShakeDecayBig = 4.6f;
            public const float ShakeDecaySmall = 8.5f;
            public const float ShakeBigThreshold = 18f;

            /// <summary>震屏归零阈值（fx.js 623 行 0.15）。</summary>
            public const float ShakeEpsilon = 0.15f;

            /// <summary>闪白衰减系数与归零阈值（fx.js 629-630 行 7 / 0.004）。</summary>
            public const float FlashDecay = 7f;
            public const float FlashEpsilon = 0.004f;

            /// <summary>推镜回弹系数与归零阈值（fx.js 633-634 行 8 / 0.0006）。</summary>
            public const float ZoomDecay = 8f;
            public const float ZoomEpsilon = 0.0006f;

            /// <summary>顿帧期间的时间缩放（fx.js 642 行 0.12；TECH_DESIGN 4.1 同名 fxTimeScale）。</summary>
            public const float HitStopTimeScale = 0.12f;

            /// <summary>屏幕震动在做像素级取整之前的幅度缩放（世界单位就是像素，1:1）。</summary>
            public const float ShakeWorldScale = 1f;
        }

        // ------------------------------------------------------------------
        // 结算比高（GDD 5.3-III / TECH_DESIGN 8.5）
        // ------------------------------------------------------------------

        public static class Result
        {
            /// <summary>入场时长（TECH_DESIGN 8.5：0.45s 入场）。</summary>
            public const float EnterSec = 0.45f;

            /// <summary>生长时长（TECH_DESIGN 8.5：4.6s 生长）。</summary>
            public const float GrowSec = 4.6f;

            /// <summary>冠军突破屏幕的屏数（TECH_DESIGN 8.5：冠军 1.55 屏）。</summary>
            public const float ChampionScreens = 1.55f;

            /// <summary>刻度尺间隔节数（TECH_DESIGN 8.5：每 10 节刻度）。</summary>
            public const int TickEverySegments = 10;

            /// <summary>冠军蛇头稳定在屏幕顶部往下 22% 处（GDD 5.3-III）。</summary>
            public const float HeadAnchorFromTop = 0.22f;

            /// <summary>舞台列数（恒 8 条蛇）。</summary>
            public const int Columns = 8;

            // ---- 以下全部来自 resultStage.js 的 STAGE 表（25-59 行），逐条标注原值 ----

            /// <summary>蛇身渲染点间距（resultStage.js 28 行 pointGap: 13）。</summary>
            public const float PointGap = 13f;

            /// <summary>S 形摆动幅度（resultStage.js 29 行 waveAmp: 8）。</summary>
            public const float WaveAmp = 8f;

            /// <summary>每节像素下限（resultStage.js 34 行 minUnit: 1.2）。</summary>
            public const float UnitMin = 1.2f;

            /// <summary>每节像素上限（resultStage.js 35 行 maxUnit: 46）。</summary>
            public const float UnitMax = 46f;

            /// <summary>镜头跟随的指数平滑系数（resultStage.js 45 行 follow: 9.0）。</summary>
            public const float Follow = 9.0f;

            /// <summary>每帧最多推进的秒数（resultStage.js 217 行 clamp(realDt, 0, 0.05)）。</summary>
            public const float MaxDeltaSec = 0.05f;

            /// <summary>蛇身粗细相对列距的比例（resultStage.js 50 行 girthRatio: 0.19）。</summary>
            public const float GirthRatio = 0.19f;

            /// <summary>蛇身粗细两端钳位（resultStage.js 51-52 行 minRadius / maxRadius）。</summary>
            public const float RadiusMin = 12f;
            public const float RadiusMax = 40f;

            /// <summary>长度调粗细：0.88 + 0.24 × min(1, len / 120)（resultStage.js 184 行）。</summary>
            public const float GirthBase = 0.88f;
            public const float GirthGain = 0.24f;
            public const float GirthLengthRef = 120f;

            /// <summary>「首列蛇心 → 末列蛇心」占屏宽的比例（resultStage.js 58 行 laneSpan: 0.60）。</summary>
            public const float LaneSpan = 0.60f;
            public const float LaneSpanMin = 0.2f;
            public const float LaneSpanMax = 0.95f;

            /// <summary>确定性星点个数（resultStage.js 365 行 i &lt; 46）。</summary>
            public const int StarCount = 46;

            /// <summary>星点透明度基准与呼吸幅度（resultStage.js 368 行 0.12 + 0.18 × …）。</summary>
            public const float StarAlphaBase = 0.12f;
            public const float StarAlphaAmp = 0.18f;

            /// <summary>星点闪烁角速度（resultStage.js 368 行 time × 1.3）。</summary>
            public const float StarTwinkleSpeed = 1.3f;

            /// <summary>星点半径：每 7 颗大一点（resultStage.js 371 行 i % 7 === 0 ? 1.7 : 1.0）。</summary>
            public const float StarRadiusBig = 1.7f;
            public const float StarRadiusSmall = 1.0f;
            public const int StarBigEvery = 7;
            public const int StarSegments = 6;

            /// <summary>天空渐变的中段位置（resultStage.js 339 行 addColorStop(0.5, '#071426')）。</summary>
            public const float SkyStopMid = 0.5f;

            /// <summary>地平线下方光晕带高度 / 深度（resultStage.js 412-424 行 60 / 4000）。</summary>
            public const float GroundGlowH = 60f;
            public const float GroundDarkH = 4000f;

            /// <summary>地平线亮线线宽（resultStage.js 418 行 lineWidth = 2）。</summary>
            public const float GroundLineW = 2f;

            /// <summary>地平线下方的暗色遮罩起点（resultStage.js 424 行 fillRect(0, 2, w, 4000)）。</summary>
            public const float GroundDarkInset = 2f;

            /// <summary>「突破屏幕」金色闪带占屏高的比例（resultStage.js 537 行 h × 0.2）。</summary>
            public const float BreakBandRatio = 0.2f;

            /// <summary>闪带顶端不透明度（resultStage.js 539 行 0.28 × f）。</summary>
            public const float BreakBandAlpha = 0.28f;

            /// <summary>闪光衰减速度（resultStage.js 248 行 -dt × 1.5）。</summary>
            public const float BreakDecay = 1.5f;

            /// <summary>「突破屏幕！」字号（resultStage.js 546 行 900 24px）。</summary>
            public const int BreakTextSize = 24;

            /// <summary>「突破屏幕！」距顶部：max(26, h × 0.075)（resultStage.js 549 行）。</summary>
            public const float BreakTextTopMin = 26f;
            public const float BreakTextTopRatio = 0.075f;

            /// <summary>「突破屏幕！」文案（resultStage.js 547 行）。</summary>
            public const string BreakText = "突破屏幕！";

            /// <summary>冠军名次牌前缀（resultStage.js 504-505 行的 '★'）。</summary>
            public const string ChampionMark = "★";

            /// <summary>名次牌的三种偏移：头顶上方 R × 2.6 / 下方 R × 3.0（resultStage.js 475 / 480 行）。</summary>
            public const float TagAboveMul = 2.6f;
            public const float TagBelowMul = 3.0f;

            /// <summary>名次牌的安全区：max(62, h × 0.095)（resultStage.js 479 行）。</summary>
            public const float TagSafeTopMin = 62f;
            public const float TagSafeTopRatio = 0.095f;

            /// <summary>蛇头落进底部成绩牌区就不要再画名次牌（resultStage.js 470 行 viewH - 150）。</summary>
            public const float TagBottomHide = 150f;

            /// <summary>列距小于 92px 切紧凑文案（resultStage.js 502 行）。</summary>
            public const float TagCompactStep = 92f;

            /// <summary>名次牌字号 = clamp(round(列距 × 0.22), 10, cap)（resultStage.js 506-509 行）。</summary>
            public const float TagSizeRatio = 0.22f;
            public const int TagSizeMin = 10;
            public const int TagSizeCapCompact = 13;
            public const int TagSizeCapChampion = 17;
            public const int TagSizeCapNormal = 14;

            /// <summary>名次牌左右安全边距（resultStage.js 514 行 tw / 2 + 10）。</summary>
            public const float TagEdgePad = 10f;

            /// <summary>名次牌垫底胶囊的上下内缩 = round(size × 0.8)（resultStage.js 518 行）。</summary>
            public const float TagCapsulePadRatio = 0.8f;

            /// <summary>名次牌描边宽度 = max(3, round(size × 0.34))（resultStage.js 522 行）。</summary>
            public const float TagStrokeRatio = 0.34f;

            /// <summary>刻度数字字号（resultStage.js 386 行 700 12px）。</summary>
            public const int RulerTextSize = 12;

            /// <summary>刻度数字距右边缘 / 距刻度线的像素（resultStage.js 404 行 w - 14 / y - 4）。</summary>
            public const float RulerTextPadX = 14f;
            public const float RulerTextPadY = 4f;

            /// <summary>镜头硬约束：蛇头离屏幕顶部至少 minHeadY = max(70, h × 0.14)（resultStage.js 257 行）。</summary>
            public const float MinHeadScreenY = 70f;
            public const float MinHeadScreenRatio = 0.14f;

            /// <summary>冠军光环：内径 R、外径 R × 5.5（resultStage.js 487 行）。</summary>
            public const float ChampionHaloMul = 5.5f;
            public const float ChampionHaloAlpha = 0.42f;

            /// <summary>蛇柱窗口高度下限（防 0 / NaN 把相机摆到空处）。</summary>
            public const float MinViewH = 120f;

            /// <summary>
            /// 静止镜头的抬升比例（**有意的移植差异**）：原版 camY0 = -viewH/2 让地平线正好落在画布最下沿，
            /// 而底部成绩牌（约 176px / 16%）把它整条盖住 —— 原版的 drawGround（起跑线 + 60px 绿光晕）
            /// 在成片里根本看不见。这里把静止镜头抬高 0.24 屏，地平线落在屏幕 76% 处（成绩牌上方约 80px），
            /// 「8 条蛇站上起跑线」这个演出意图才读得出来；生长阶段的镜头跟随公式一个字没改，
            /// 定格后的构图（冠军蛇头钉在顶部往下 22%）也不受影响。
            /// </summary>
            public const float HorizonRestLift = 0.24f;
        }

        // ------------------------------------------------------------------
        // 渲染分辨率（超采样）
        // ------------------------------------------------------------------

        /// <summary>
        /// 渲染载体相关的运行期开关（与上面按原型数值分组的那些表不同：这几个是"我们自己的"实现参数）。
        /// </summary>
        public static class Render
        {
            /// <summary>
            /// 超采样的内部渲染倍率（**唯一的开关**，改这一个常量即可；实现见 SuperSample.cs）：
            ///   · 1.0 = 关闭（默认）：相机直接渲屏，画面与"没有这个功能"逐像素一致；
            ///   · 1.5 = 1920×1080 屏幕配 2880×1620 内部缓冲，再双线性降回 1080p（2.25× 像素）；
            ///   · 2.0 = 3840×2160 内部缓冲（4× 像素）。
            /// 为什么默认 1.0：填充率按 scale² 涨，而 Amlogic 盒子在 1080p 下真机读数已经是 33.3ms
            /// （正好两个 vsync 周期 = 60Hz 下掉到 30fps），本来就差一点点满帧；再乘 2.25 只会更差。
            /// 这个开关的价值是"能一键打开做 A/B，并且关掉时零成本"，不是"推荐打开"。
            /// 打开方式：把这里改成 1.5 → 重新编译 / 重新打包；启动日志里会出现
            /// `[Render] screen=1920x1080 buffer=2880x1620 scale=1.50 supersample=on`。
            /// </summary>
            public const float SuperSampleScale = 1f;

            /// <summary>
            /// 超采样倍率上限（防手滑写 4.0 把显存打爆：2.0 的缓冲已经是 2160p / 33MB）。
            /// </summary>
            public const float SuperSampleScaleMax = 2f;
        }
    }
}
