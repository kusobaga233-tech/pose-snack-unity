using UnityEngine;
using PoseSnake.Config;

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

            // ------------------------------------------------------------------
            // 边界墙（视觉层；碰撞线永远是 GameConfig.Snake.WallPad，不在这里重复写）
            // ------------------------------------------------------------------
            // 原实现（render.js drawWorldWalls）只在视口边离墙 40 单位以内才画，等于"撞上才看得见"。
            // 现在：视野与墙体（或它的内侧光晕）相交就画；实心墙的内沿**精确落在碰撞线**上，
            // 厚度只向世界外侧长（800 单位），预警只改亮度 / 光晕 / 暗角，不改任何位置与判定。

            /// <summary>
            /// 墙体实心厚度（世界单位）：从碰撞线（WallPad = 10）向**世界外沿**方向铺 800 单位
            /// （常规一屏宽 1600 的一半；1080p 单人档 1 单位 = 1.2px → 960px = 半屏宽）。
            /// 内沿仍然精确落在碰撞线上，所以玩家看到的"墙边缘"还是那条判定线，碰撞线本身没动。
            /// 为什么是 800：镜头允许半屏越出碰撞线时，这 800 单位正好把屏幕那一半兜住，外面不会是纯色空洞。
            /// </summary>
            public const float WallThickness = 800f;

            /// <summary>
            /// 厚度方向的渐变切片数：800 单位切成 16 片大四边形（每片 50 单位），
            /// 逐顶点色插值给出连续渐变 —— 不按像素 / 逐格画，顶点预算可以忽略（16×4 顶点/侧）。
            /// </summary>
            public const int WallThicknessSlices = 16;

            /// <summary>墙体内沿的高亮线宽度（压在最靠近战场的那一侧，标出"真正会死的位置"）。</summary>
            public const float WallCore = 2.5f;

            /// <summary>向战场内侧扩散的能量光晕宽度（世界单位）：只发光、不参与判定。</summary>
            public const float WallGlowWidth = 80f;

            /// <summary>远场光晕不透明度（0.10 = 只在墙内侧铺一层很淡的红晕，墙的本体靠内沿与厚墙读出来）。</summary>
            public const float WallGlowAlpha = 0.10f;

            /// <summary>预警时额外叠加的光晕不透明度（越近越亮；最终被 WallGlowAlphaMax 封顶）。</summary>
            public const float WallGlowWarnAlpha = 0.50f;

            /// <summary>预警距离：蛇头距该侧墙 &lt; 220 单位开始渐亮 / 脉冲（1080p 下约 1/4 屏高）。</summary>
            public const float WallWarnDist = 220f;

            /// <summary>压迫距离：蛇头距该侧墙 &lt; 80 单位时加同侧暗角（越近越暗、越红）。</summary>
            public const float WallDangerDist = 80f;

            /// <summary>未预警时的墙体核心不透明度：0.45 保证"在视野里就看得见"，不靠预警才显形。</summary>
            public const float WallAlphaBase = 0.45f;

            /// <summary>预警时叠加到核心上的不透明度（乘脉冲；最终被 WallCoreAlphaMax 封顶）。</summary>
            public const float WallAlphaWarn = 0.55f;

            /// <summary>热色内沿的最大不透明度（旧版触墙时是 1.0；厚墙之后收一档，锚点仍最亮但不刺眼）。</summary>
            public const float WallCoreAlphaMax = 0.92f;

            /// <summary>内侧光晕的不透明度上限（旧版 0.75 在 960px 厚的墙边会发糊）。</summary>
            public const float WallGlowAlphaMax = 0.60f;

            /// <summary>墙体近端（贴着碰撞线）的基础不透明度：半屏大面积色块的"底噪"不能太高。</summary>
            public const float WallBodyAlphaNear = 0.50f;

            /// <summary>预警时近端额外叠加的不透明度（乘脉冲；最终被 WallBodyAlphaMax 封顶）。</summary>
            public const float WallBodyWarnAlpha = 0.16f;

            /// <summary>墙体不透明度硬上限：预警最亮也不超过它（0.64 ≈ 近端仍有 36% 背景透出来，不刺眼）。</summary>
            public const float WallBodyAlphaMax = 0.64f;

            /// <summary>厚度方向的不透明度衰减指数：alpha = 近端 × (1 − t)^1.15（t = 距碰撞线 / 800）。</summary>
            public const float WallBodyFalloffPow = 1.15f;

            /// <summary>墙体颜色：碰撞线附近相对墙色的提亮量（基础）。</summary>
            public const float WallFaceMix = 0.12f;

            /// <summary>预警时再往白色多混的比例（乘 warn × pulse；0.16 = 触墙时亮面接近粉白）。</summary>
            public const float WallFaceWarnMix = 0.16f;

            /// <summary>墙面由"亮面"转入"暗体"的厚度比例（前 5% ≈ 40 单位是受光立面，之后是压暗的墙顶）。</summary>
            public const float WallBodyFaceSpan = 0.05f;

            /// <summary>墙体外缘颜色往背景底色混合的比例：让 800 单位末端真的"融进背景"，不是一道硬边。</summary>
            public const float WallBodyFadeToBase = 0.72f;

            /// <summary>暗体相对墙色的压暗量（0.55 = 深红黑）。</summary>
            public const float WallBodyDarken = 0.55f;

            /// <summary>核心内沿相对墙色的基础提亮量（远场也不至于是一条暗红线）。</summary>
            public const float WallHotBase = 0.14f;

            /// <summary>近墙时核心色往白色提亮的比例（0.55 = 最近时墙体偏白热，与远场暗红拉开层次）。</summary>
            public const float WallHotMix = 0.55f;

            /// <summary>预警脉冲幅度（±6%）：墙带面积是旧墙的 130 倍，±10% 会读成整块半屏在闪。</summary>
            public const float WallPulseDepth = 0.06f;

            /// <summary>预警脉冲角速度（弧度/秒）：周期约 1.5 秒，慢到不晃眼、又能读出"危险在呼吸"。</summary>
            public const float WallPulseSpeed = 4.2f;

            /// <summary>暗角最大不透明度（0.42 只在贴墙的最内侧出现，不遮蛇身）。</summary>
            public const float WallVignetteAlpha = 0.42f;

            /// <summary>暗角从屏幕边缘往内延伸的深度（世界单位；1080p 下约 180px）。</summary>
            public const float WallVignetteDepth = 150f;

            /// <summary>暗角色 = 墙色再压暗这么多（0.85 → 近黑的深红，压在深蓝背景上有压迫感但不突兀）。</summary>
            public const float WallVignetteDarken = 0.85f;

            /// <summary>暗角强度的距离曲线指数：&lt;1 让中近距离就明显起来（0.9），不用等到贴脸。</summary>
            public const float WallVignettePow = 0.9f;

            /// <summary>栅栏立柱间距（世界单位）：每隔 30 单位一根，读起来是"发光围栏"而不是一条色带。</summary>
            public const float WallPostGap = 30f;

            /// <summary>栅栏立柱宽度（世界单位，沿墙方向）。</summary>
            public const float WallPostWidth = 3.5f;

            /// <summary>
            /// 栅栏立柱**向世界外侧**伸出的亮段长度（世界单位）：旧实现是 16 单位伸进战场，
            /// 现在改成 56 单位伸进墙顶，配合贯穿全厚的淡条纹把"厚度"读出来；纯装饰，不参与判定。
            /// </summary>
            public const float WallPostLength = 56f;

            /// <summary>栅栏立柱亮段的基础不透明度（远场也看得见一排栏杆）。</summary>
            public const float WallPostAlpha = 0.30f;

            /// <summary>预警时亮段额外叠加的不透明度（乘脉冲；上限 = WallPostAlpha + WallPostWarn）。</summary>
            public const float WallPostWarn = 0.18f;

            /// <summary>立柱亮段末端的不透明度占近端的比例（0.38 → 向前淡出，不是一根硬棒）。</summary>
            public const float WallPostTailAlpha = 0.38f;

            /// <summary>立柱往白色提亮的比例（比墙体更亮一点，远看是一排亮点）。</summary>
            public const float WallPostWhite = 0.12f;

            /// <summary>外缘收边线宽度（世界单位）：明确"800 单位墙到这里为止"。</summary>
            public const float WallOuterEdgeWidth = 3f;

            /// <summary>外缘收边线的基础不透明度（比墙暗一档，不抢内沿的锚点）。</summary>
            public const float WallOuterEdgeAlpha = 0.30f;

            /// <summary>预警时外缘线额外叠加的不透明度（乘脉冲）。</summary>
            public const float WallOuterEdgeWarn = 0.10f;

            /// <summary>外缘收边线相对墙色的压暗量（0.72 → 近黑的深红）。</summary>
            public const float WallOuterEdgeDarken = 0.72f;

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
            /// **并集墨层**的底色（arena 背景色的近似值，实测局内背景 ≈ (5,24,35)）。
            /// 蛇的深色描边从"半透明条带"改成了"预合成的不透明条带"（见 Renderer.DrawSnakeRibbon）：
            /// 墨色 = 0.5 × SnakeOutline 叠在 (InkBase + GlowAlpha × 光晕色) 之上。
            /// 为什么必须这么做：半透明描边自己重叠时 alpha 会 0.5 → 0.75 → 0.875 地累加，
            /// 自交处于是"越深越黑"，读起来就是第 3、4 层；预合成成不透明色之后，
            /// 同一层墨无论重叠多少次都是同一个颜色 —— 第 3 层及以下自然合并成一层。
            /// 代价：墨层不再透出背后的背景/光晕（原来透出 50%）。InkBase 与真实背景的差
            /// 最多是背景光斑带来的 ±(16,10,6)，落在描边上的误差只有它的一半。
            /// </summary>
            public static readonly Color InkBase = PresColor.Rgba(5, 24, 35, 1f);

            /// <summary>
            /// 深色描边额外宽度（render.js 508 行 R * 2 + 5）。**观感修订 5 → 6**：
            /// 描边是"半径各加 OutlineExtra/2"，1080p 单人档 1 单位 = 1.2px → 单边 3.0px；
            /// 双人分屏时视野高 1012 → 1.07px/单位，单边只有 2.7px（&lt; 3px 可见线）。
            /// +1 之后分屏单边 3.2px，两种档位都在电视上采样后仍能看出描边。
            /// </summary>
            public const float OutlineExtra = 6f;

            /// <summary>
            /// 蛇身条带外缘的羽化宽度（世界单位，= <see cref="MeshPainter.StripFeather"/> 的 featherPx）。
            /// **默认开，1f**：1080p 单人档 1 世界单位 ≈ 1 像素，1 单位正好盖住一整级整像素台阶。
            /// 根因：整张 Mesh 走 ZWrite Off + 无 MSAA 的透明队列（QualitySettings 里 antiAliasing = 0），
            /// 斜边只能整像素跳变；近垂直 / 近水平的边（斜率 0.1~0.2）每 6~8 像素就是一级 1px 台阶，
            /// 读起来就是"一节一节贴起来的"（结算页竖直蛇柱上最明显，局内贴近竖直的蛇身段同样有）。
            /// 做法见 MeshPainter.StripFeather：外缘补一圈 1px 宽、内缘满色 → 外缘 α0 的过渡带，
            /// 等价于 canvas stroke 的抗锯齿。**纯观感**：碰撞、半径、点列、层序一律不动。
            /// 0 = 关闭（逐像素回到加羽化之前）。
            /// </summary>
            public const float EdgeFeatherPx = 1f;

            /// <summary>
            /// **光晕层单独使用的**外缘羽化宽度（世界单位 = featherPx），3.3f。
            /// 为什么和 EdgeFeatherPx 分开：主体 / 墨层描边的 1px 羽化已经验收过（见上一条），不能动。
            /// 为什么从 2f 加到 3.3f（重要，别调回去）：光晕现在拆成 <see cref="GlowLayers"/> 层，
            /// 相邻两层的半宽差 = GlowExtra/2 × (1 - 0.78) = 3.3，正好等于本值 ——
            /// 于是**每层的外缘过渡带首尾相接**，四段斜坡拼成一条从内缘 13% 到外缘 0 的连续斜坡，
            /// 中间没有平台。若仍是 2px，四段斜坡只盖住 8 个单位，剩下的 4~5 个单位是一条等 α 平台，
            /// 平台本身就会读成"边界"（上一版看到的就是这条平台的边）。
            /// 0 = 关闭（回到硬边，逐层都会露出硬边，仅用于对照）。
            /// </summary>
            public const float GlowFeatherPx = 3.3f;

            /// <summary>
            /// 外层光晕的**同心层数**（外宽内窄、外淡内浓，全部压在同一条带里）。
            /// 为什么不是"一条等 α 条带 + 羽化"：等 α 条带从描边外缘一直铺到 R+15，
            /// 中间 12px 亮度完全不变，最后 2px 才掉到 0 —— 眼睛读到的就是一条有明确边界的色带。
            /// 拆成多层之后，每层只贡献总 α 的 1/4，四层的过渡带首尾相接 = 整条带都在降。
            /// </summary>
            public const int GlowLayers = 4;

            /// <summary>
            /// 各层半宽占"光晕额外半宽"（GlowExtra/2 = 15）的比例，**外 → 内**：
            /// 100% / 78% / 56% / 34% ⇒ 半宽 r+15 / r+11.7 / r+8.4 / r+5.1，
            /// 相邻差 3.3 = <see cref="GlowFeatherPx"/>，四层的过渡带因此首尾相接、没有平台。
            /// 最内层（34%）的半宽 r+5.1 仍包住描边外缘（r+3），所以内缘位置与改前完全一致。
            /// </summary>
            public static readonly float[] GlowLayerWidth = { 1f, 0.78f, 0.56f, 0.34f };

            /// <summary>
            /// 各层**叠加后的累计不透明度**（外 → 内）：0.0325 / 0.065 / 0.0975 / 0.13。
            /// 注意这是"合成结果"而不是"每层 α"：α 是乘性合成（1-(1-a)(1-b)…），
            /// 若把 0.13 直接当最外层的 α 再往里叠，合成峰值会变成 0.24（= 1.84 × 改前），
            /// 峰值亮度就与改前不一致了。逐层 α 由 Renderer 现算：
            /// a_k = (C_k - C_{k-1}) / (1 - C_{k-1}) ⇒ 0.0325 / 0.0336 / 0.0348 / 0.0360。
            /// 四段等量下降（每段 0.0325）⇒ 亮度剖面是一条**等斜率**的斜坡（实测每像素 ≈1.9/255）。
            /// </summary>
            public static readonly float[] GlowLayerComposite = { 0.0325f, 0.065f, 0.0975f, 0.13f };

            /// <summary>
            /// **曲率限宽**：光晕半宽的上限 = 本值 × 该点的局部曲率半径（0 = 关闭，回到固定宽度）。
            /// 为什么必须限（真机"急弯内侧一条亮竖线"的根因）：光晕半宽是 r+15（16 节 r=22 时 37），
            /// 而满舵时**绘制点列的局部曲率半径**并不等于设计值 77 —— 拖拽链把尾巴越卷越紧，
            /// 实测同一帧从蛇头的 96 一路降到尾巴的 27（tools/render-verify --mode scene，lock16 第 239 帧）。
            /// 内侧偏移曲线的半径 = R - w：只要 w &gt; R，内侧就翻过曲率中心、条带自己叠自己，
            /// α 乘性累加（实测合成 α 峰值 0.58 = 直线段的 4.4 倍 / +87 级亮度），读起来就是一条亮带。
            /// 0.85 留 15% 余量：w ≤ 0.85R ⇒ 内侧偏移半径 ≥ 0.15R &gt; 0，几何上不可能再翻。
            /// 取 0.85 而不是 1.0：折线法线是中心差分，±3 点外接圆半径对局部尖点略有高估。
            /// </summary>
            public const float GlowCurveWidthSafe = 0.85f;

            /// <summary>
            /// 曲率限宽的**宽度地板**（相对基准半宽）：再尖的折返也只收到 20%（= 7.4 世界单位），
            /// 此时整条光晕都比蛇身细（22）⇒ 被不透明的身体 + 墨层完全盖住，等于"光晕在折返处收没了"。
            /// 为什么必须有地板：外接圆半径在共线/折返处会趋近 0，若宽度也归零，
            /// Strip* 的四边形退化成零面积三角形，既浪费顶点又会在别处留下数值噪声。
            /// </summary>
            public const float GlowCurveWidthMin = 0.2f;

            /// <summary>
            /// 曲率限宽时的 **α 淡出**起点（相对基准半宽）：宽度系数 ≤ 本值时 α 直接归零，
            /// 到 1 时恢复满 α，中间线性。为什么宽度收缩还不够：羽化带固定 3.3 宽，
            /// 宽度收到 25（= 墨层外缘）时羽化带仍伸出 1.3 单位、α≈0.03 —— 就是一条 1px 细线。
            /// 0.7 ⇒ 半径 &lt; 30.5 的那一段（尾巴卷紧处）光晕整体淡出，不会留下任何细线。
            /// </summary>
            public const float GlowCurveFadeBelow = 0.7f;

            /// <summary>
            /// 头部光晕的收窄段长度（**头半径的倍数**）：只在**紧贴蛇头的最后一小段**把光晕半宽收到
            /// 蛇头半径、α 收到 0，收口藏进蛇头轮廓里（避免头两侧溢出）。
            /// 2.6（上一版）的代价（用户反馈"光晕没延到脖子、头看起来是秃的"）：16 节蛇的收窄段有
            /// 64 世界单位，而整条蛇才 ≈270 单位 —— 距头 30~60 单位的**脖子**正好落在 22%~3% 的 α 上，
            /// 读起来就是"发光在脖子处就断了"。
            /// 1.1 = 27 单位（16 节，r=22 / 头半径 24.64）/ 54 单位（120 节，头半径 49.28）：
            /// 收窄段只剩一圈"领口"，脖子起恢复满 α。实测（tools/render-verify，straight16，1x 单元）：
            /// d=27..36 的相邻阶跃 ≤ **1.95/255**（单调、无回升），t=-30（脖子）处仍是满亮度 45.1
            /// —— 改前同一位置是 20.6 = 纯背景（这就是"光晕在脖子处断了"）。
            /// 见 tools/render-verify/glow_profiles.py 的 `head` 模式。
            /// 0 = 关闭收窄（回到"光晕在蛇头中心被一刀切"的旧观感）。
            /// </summary>
            public const float HeadGlowTaperHeadRadii = 1.1f;

            /// <summary>
            /// 头部收窄段在蛇头处的宽度系数**下限**：正常值取 headRadius / (r+15)
            /// （16 节 ≈ 0.67、120 节 ≈ 0.84，即光晕外缘贴住蛇头轮廓）；本值只在"蛇头半径比光晕半宽还大"
            /// 的退化配置下生效，作用只是防止半宽收到 0、Strip* 退化成零面积三角形。
            /// </summary>
            public const float HeadGlowTaperWidthMin = 0.2f;

            /// <summary>
            /// 尾端光晕的 α 渐隐长度（**节距 SegDist 的倍数**）：从尾巴尖往前这段弧长内，α 从
            /// <see cref="TailGlowTaperFloor"/> 平方升到 1（尾巴尖处最暗、往内 2.6 个节距恢复满亮度）。
            /// 为什么只做 α、不做半宽：光晕轮廓仍与身体平行，亮度沿长度单调变暗，不会在尾巴上多出一条
            /// "越收越细"的锥形边界。2.6 × 18 = 46.8 世界单位（16 节 ≈ 全长的 17%，120 节 ≈ 2%）。
            /// 实测（tools/render-verify，1x 单元，d = 27/30/33）：尾端相邻阶跃 **7.48 → 1.44 / 7.35 → 1.40 /
            /// 6.36 → 1.33**（/255），剖面单调无回升；120 节同口径 **9.97 → 1.58**。
            /// 0 = 关闭（回到"满 α 一直铺到尾尖"的上一版）。
            /// </summary>
            public const float TailGlowTaperSegDist = 2.6f;

            /// <summary>
            /// 尾巴尖处条带**还剩**的 α 比例（0.45）：尾端圆盖的合成峰值同样乘它，于是
            /// "条带 α → 0.45"再交给圆盖的径向剖面（r+5.1 → r+18.3 分 4 条环带）继续收到 0。
            /// 为什么不直接收到 0：尾巴最后 15 单位是**身体自己的圆盖**（半径 r×0.98），光晕必须
            /// 在它外面继续存在一圈，否则圆形身体盖直接切在背景上 —— 用户看到的"明显的圆形边界"
            /// 就是这条（上一次的收窄修法让圆盖的 alphaScale 变成 0，圆盖整块没画出来）。
            /// 0.45 让尾端一圈仍有 ≈8~12/255 的柔和光晕托住身体圆盖，同时整条尾巴明显收暗；
            /// 0 = 圆盖消失（回到裸露的圆形身体盖），1 = 等于没渐隐。
            /// </summary>
            public const float TailGlowTaperFloor = 0.45f;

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
            /// 扫光的"加色"峰值上限：烘进主体顶点色，叠加量 = 提亮色 × k，k ≤ 0.35
            /// （提亮色每个通道都 ≤ 1，所以"原色 + 0.35"是严格上界，实测亮色身体会先到白、暗色 AI 也明显提亮）。
            /// 普通食物峰值 0.35；金果在 Snake 里 ×1.4（0.49，规格里的"更亮一点"）。
            /// 旧值 0.55 是"整条一起往暖白混"的写法，配合旧的逐帧传递只会变成头上一闪；
            /// 现在由 Snake 的波前波形决定"哪几节在亮"，这里只决定"亮多少"。
            /// </summary>
            public const float PulseTint = 0.35f;

            /// <summary>
            /// 扫光提亮色里"暖白"所占比例（0.5 = 主体色与暖白各一半）：
            /// 0 会变成纯提亮主体色（暗色 AI 发闷），1 会变成纯白（规格要求"不要纯白"）。
            /// </summary>
            public const float PulseWhite = 0.5f;

            /// <summary>
            /// 扫光经过时内部高光脊额外提亮的比例（0.55 = 在原有的 0.22 白之上再往白推到约 0.65）：
            /// 身体受 "原色 + 0.35" 的峰值约束，但高光脊本来就是 specular 线，把它推到接近白
            /// 才会读成"一道亮光扫过去"而不是"这一段颜色浅一点"。仍走同一份 _colsRidge，几何不变。
            /// </summary>
            public const float SweepRidgeWhite = 0.55f;

            /// <summary>
            /// 扫光经过时**外层光晕**额外增加的不透明度（0.34 ⇒ 0.13 → 0.47）：
            /// 身体加色受 "+0.35" 约束，但光晕本来就在身体外圈，是原型 additive 光斑的等价物；
            /// 把它一起点亮，亮光才会"溢出"轮廓、在电视上一眼看到在扫。
            /// 实现只改现有光晕条带的逐点顶点色（复用 _colsTail / _halfTail），不新增顶点 / draw call / 分配。
            /// </summary>
            public const float SweepGlowAdd = 0.34f;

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
            /// 加速光晕**尾端圆盖**外缘的羽化带宽（世界单位）：光晕条带的两个侧边本来就是硬边
            /// （与 render.js 一致），但圆盖是一段**圆弧**——半径处一刀切就是"看得见的边界"
            /// （与 GLOW_FIX §2 里被否掉的 Disc 同一个坑）。所以圆盖内部与条带同 α、只在半径方向
            /// 补一条 3.3 单位（= 光晕最外层的 GlowFeatherPx）的过渡带，两段圆弧读起来一样柔。
            /// </summary>
            public const float BoostGlowCapFeather = 3.3f;

            /// <summary>
            /// 身体路径的圆头/圆尾盖段数（原型的 lineCap = round）。**观感修订 10 → 24**：
            /// 尾盖半径约 12 世界单位（≈15px），10 段的弦长 9.4px 是能看出棱角的半圆；
            /// 24 段弦长降到 3.9px，与描边/光晕共用同一个段数，三层盖子轮廓一致。
            /// </summary>
            public const int CapSegments = 24;

            /// <summary>身体路径每节的浮点判定：相邻节点距离小于它就跳过（防止 NaN 与退化条带）。</summary>
            public const float MinSegLen = 0.01f;

            // ------------------------------------------------------------------
            // 转弯的最小弧度（转角松弛；只作用于绘制点列，不碰模拟 / 碰撞 / 长度）
            // ------------------------------------------------------------------

            /// <summary>
            /// 相邻三点夹角的最小目标（度）：任意 "p[i-1] - p[i] - p[i+1]" 内角 ≥ 150°（单点转折 ≤ 30°）。
            /// 为什么是 150：满舵（最小转弯半径 77 = Radius 22 × MinRadiusMul 3.5）在 18 单位的节距下
            /// 每节只转 13.4°，稳态圆的夹角是 166.5° —— 也就是说 **150° 这个门槛只拦"非稳态尖点"**
            /// （拖拽链折返、长蛇抽稀采样、细分中点过冲），正常的直线 / 缓弯 / 满舵圆一律不动。
            /// 实测（tools/render-verify，60fps，真 Snake.Update，9 个场景）：改前细分后的最尖值
            /// 80.8°（120 节满舵）/ 100.4°（16 节加速）/ 132.0°（300 节）；
            /// 改后同一批场景**最尖 155.4°**，没有任何一个顶点 &lt; 150°（直线 / 缓弯逐位不变）。
            /// </summary>
            public const float MinCornerAngleDeg = 150f;

            /// <summary>
            /// 转角松弛每遍把超限顶点朝"两侧邻居中点"移动的比例（0 = 关闭该项）。
            /// 0.55 × 3 遍 = 实测最稳的一组（更软 ⇒ 摊得更匀）：80.8° → 160.3°，全场最尖 155.4°。
            /// 调大的代价是位移变粗、身体会在折返处被啃掉；调小则收敛不到位（gain 0.4 时仍有 148°）。
            /// 注意门槛（MinCornerAngleDeg）在它前面把关：满舵稳态圆是 166.5°，本来就不进来，所以本值
            /// 只影响"非稳态尖点"那一小撮顶点，不会把正常的弯道越磨越直。
            /// </summary>
            public const float CornerRelaxGain = 0.55f;

            /// <summary>
            /// 转角松弛的迭代遍数（每遍都是 Jacobi：整遍从同一份快照读数，左右对称）。
            /// 每个顶点只能把它自己的转折"分给"两侧邻居，所以一个 180° 的折返要摊 3 遍才能落到
            /// 30°/顶点以下；实测 2 遍最尖 148.8°（仍差一点点），3 遍 155.4°，4 遍只多 0.3°（收益归零）。
            /// 成本：8 条蛇 × ≤480 点 × 3 遍 × 2 级 ≈ 2.3 万次点积/帧，0 分配（见 Renderer.RelaxCorners）。
            /// </summary>
            public const int CornerRelaxIterations = 3;

            /// <summary>
            /// 单遍最大位移 = 本值 × 该点**较短**邻边长（0.6）。
            /// 这是几何安全阀：位移永远小于邻边长，点不会被拉过邻居 ⇒ 不会自交翻转、不会把身体缩成一团。
            /// 实测两级的合计位移 ≤ 12.1 单位（= 0.55 × 身体半宽 22）；"绘制中心线离模拟身体节点的最远距离"
            /// 从 1.1~2.3 升到 4~13 单位，仍远小于身体半宽 ⇒ 画出来的条带**仍然完整覆盖模拟身体**（没有缩水）。
            /// </summary>
            public const float CornerRelaxEdgeCap = 0.6f;

            /// <summary>
            /// 邻边短于此值的顶点直接跳过松弛。这种点画出来的条带四边形本身就是一条缝（宽度还在、长度趋于 0），
            /// 夹角再尖也看不见；而它的"夹角"在数值上会被噪声放大（实测未过滤时最尖 0.2°、边 0.4 单位）。
            /// 统计口径同理：tools/render-verify 的"最小夹角"只统计**两侧邻边都 ≥ 8 单位**的顶点。
            /// </summary>
            public const float CornerRelaxMinEdge = 2f;
            // ------------------------------------------------------------------
            // 渲染侧「画头朝向」一阶低通（2026-11-30 修「AI 蛇头小幅度高频摇摆」）
            // 只作用于**画头**（Heads.Params.HeadingRad + 皮肤头像的旋转角），
            // Snake.Heading / 身体路径点 / AI 决策一律不碰 —— 玩法零影响。
            // ------------------------------------------------------------------

            /// <summary>
            /// 画头朝向的一阶低通时间常数 τ（秒）。**帧率无关**：α = 1 − e^(−dt/τ)，
            /// 不用 Lerp(a, target, k·dt) 那种近似（不同帧率下收敛速度会变）。
            /// 来由（tools/ai-wobble 实测：12 Hz 台阶 3.6°→0.6°；证据 art-bake/ai-wobble/analysis.md）：
            /// AI 每 83 ms（12 Hz）才更新一次指令角、两次决策之间朝向被零阶保持冻住，蛇头对指令是
            /// "够得着就一帧对齐"（3.64°/帧 = ωmax·dt）⇒ 台阶 p90 3.63°、56% 的帧零转动、角速度 RMS 123°/s，
            /// 肉眼读成 12 Hz / 3~4° 的头部脉冲摇摆。
            /// τ = 0.08 s 时 12 Hz 处 |H| = 1/√(1+(2π·12·0.08)²) = 0.164 ⇒ 3.6° 台阶压到 0.6°；
            /// 改后实测（art-bake/head-smooth/compare.md，同一 runA 窗口）：
            ///   · 8–15 Hz 幅值 1.46° → 0.26°（×0.18，与 |H| 吻合）、15–30 Hz 0.62° → 0.07°；
            ///   · 逐帧"脉冲"（扣掉真实转速后的 p90）3.63° → 0.58°，理论 3.63×0.164 = 0.59°；
            ///   · 零转动帧 56% → 0%（台阶没了，改成匀速滑行）。
            /// 注意：**逐帧 |Δθ| 的 p90 只能到 2.29°**，因为该窗口里 AI 本身在以 43~218°/s 转向
            /// （满舵就是 3.6°/帧，任何 τ 都压不掉；τ=0.12 s 也只到 2.16°，却要付 26° 滞后）。
            /// 代价：转向时头部滞后 ≈ τ·ω（60°/s 时 4.8°、满舵 218°/s 时 17.4°），读感是"头比脖子软一档"。
            /// 上限 0.12 s：再大满舵滞后 &gt; 26°，会被看成"头没转过去"。
            /// </summary>
            public const float HeadViewTauSec = 0.08f;

            /// <summary>
            /// 画头低通的「断帧复位」门槛（秒）：两次画头之间的帧时钟差超过它就直接对齐目标、不做低通。
            /// 覆盖：复活倒计时（GameConfig.Ai.RespawnDelay = 3 s）、结算演出、暂停、镜头切走再切回、进程被挂起。
            /// 取 3τ ≈ 0.24 s：小于它的掉帧仍按真实 dt 积分（数学上本来就该继续收敛）；大于它说明这一帧
            /// 跨过了"看不见的空白"，继续平滑只会把旧角度硬拽过来（用户说的"甩头"）。
            /// </summary>
            public const float HeadViewResetGapSec = 0.25f;

            /// <summary>
            /// 传送判定距离（世界单位/帧）：头位置一帧跳得比它还远 ⇒ 视为瞬移（复活 / 新一局出生 / 传送），
            /// 直接对齐目标、不做低通。
            /// 合法位移上界 = 最大速度 300 × 加速 1.65 = 495 单位/秒 × 本类允许积分的最大 dt 0.25 s ≈ 124 单位，
            /// 取 160 留 29% 余量；而复活点由 RespawnPlanner 保证离所有活蛇 ≥ 900 单位、新一局出生点更是全换 ——
            /// 160 不会把正常移动误判成瞬移。
            /// </summary>
            public const float HeadViewTeleportDist = 160f;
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

            /// <summary>
            /// 顶部高光椭圆的位置与尺寸（全部是半径比例，无绝对偏移）。
            /// SpecY 从 -0.42 抬到 -0.58：眼位按本轮的 0.42r / -0.12r 排布后，眼白上缘到球心约 0.37r，
            /// 旧高光的下缘 0.27r 会压进左眼（截图里像一片多出来的白色"眉毛"，左右不对称）；
            /// 抬到 0.58r 后下缘 0.43r，与眼白留 0.06r 空隙，高光仍在本体圆内（上缘 0.73r）。
            /// </summary>
            public const float SpecX = -0.34f;
            public const float SpecY = -0.58f;
            public const float SpecRX = 0.24f;
            public const float SpecRY = 0.15f;

            /// <summary>金果皇冠的纵向位置（render.js 249 行 translate(0, -r * 0.95)）。</summary>
            public const float CrownY = 0.95f;

            /// <summary>金果皇冠的摇摆角速度与角度（render.js 250 行 sin(time * 4 + seed) * 0.12）。</summary>
            public const float CrownSpeed = 4f;
            public const float CrownSwing = 0.12f;

            /// <summary>
            /// 五官骨架（表情豆）—— 所有表情共用同一套眼位，逐表情只换嘴形。
            ///
            /// **居中不变量**：眼白墨迹上缘 = -EyeY + EyeR = +0.37r（10 段多边形实测 0.358r），
            /// 每种表情的嘴/舌墨迹下缘都落在 -0.38~-0.42r（≈ 眼上缘的镜像）⇒ 五官关于球心平衡，
            /// 五官 bbox 中心 = 球心 ±0.04r（离线探针 tools/face-calib 实测，≤ 验收线 0.06r）。
            /// 旧版嘴心 0.30r、wide 下颌到 -0.56r、tongue 舌头到 -0.62r、sleepy 闭眼是"∪"，
            /// 五种表情的 bbox 中心偏下 0.09~0.25r（happy -0.154 / wink -0.090 / wide -0.096 /
            /// tongue -0.144 / sleepy -0.252）—— 截图里"眼睛偏上、嘴偏下"的根因。
            ///
            /// 坐标口径：y 常量一律是 render.js 的表情局部坐标 **+y 向下**（EyeY = -0.12 ⇒ 眼心在
            /// 球心之上 0.12r）；Renderer 里 worldY = c.y - r * 常量。全部是 r 的比例 ⇒ 普通豆
            /// r=24 与金果 r=29.28 自动同一套（金果只多一顶皇冠）。
            ///
            /// 验收线（tools/face-calib：真 Renderer 逐像素栅格化）：
            ///   · 嘴心（嘴部墨迹 bbox 中心，世界坐标）∈ [-0.34r, +0.26r]；
            ///   · 五官任一顶点到球心 ≤ 0.94r（呼吸压扁到 0.94r 的轮廓内），实测最大 0.71r；
            ///   · 嘴的墨迹不得压进眼白椭圆（探针 eyeClearance 归一化距离 &gt; 1）。
            /// </summary>
            public const float EyeY = -0.12f;
            public const float EyeX = 0.42f;
            public const float EyeR = 0.25f;

            /// <summary>五官线宽（render.js 统一 r * 0.09，最小 1.1 世界单位）。</summary>
            public const float FaceLine = 0.09f;

            /// <summary>眨眼周期（render.js 283 行 (time * 0.9 + seed) % 3.2 &gt; 3.0）。</summary>
            public const float BlinkPeriod = 3.2f;
            public const float BlinkSpeed = 0.9f;
            public const float BlinkTail = 0.2f;

            /// <summary>
            /// 闭眼分两种（刻意设计，不是"同一只眼随手改角度"）：
            ///   · **眨眼 / wink**：眼心向下偏 0.20·EyeR、半径 0.78·EyeR 的"∪"弧（世界下半圆），
            ///     和原型 canvas 里的闭眼一致，压得低、像一条合上的眼缝；
            ///   · **sleepy**：眼心向下偏 0.40·EyeR、半径 1.04·EyeR 的"∩"平拱（世界 0.15π~0.85π），
            ///     宽度正好盖住整只眼白。上缘 = 0.12 − 0.10 + 0.26 + 0.045 ≈ 0.325r，
            ///     和睁眼表情的 0.358r 只差 0.03r ⇒ sleepy 两只眼全闭也不会把五官重心拉下去。
            /// 旧写法把 canvas 的 ∪ 角度直接搬进世界坐标（y 没翻），sleepy 墨迹上缘只剩 +0.01r，
            /// bbox 中心因此低 0.25r —— 截图里"眯眼那颗重心最低"的根因。
            /// </summary>
            public const float LidDownRadiusMul = 0.78f;
            public const float LidDownDropMul = 0.20f;
            public const float LidDownA0 = 1.12f;
            public const float LidDownA1 = 1.88f;
            public const float LidUpRadiusMul = 1.04f;
            public const float LidUpDropMul = 0.40f;
            public const float LidUpA0 = 0.15f;
            public const float LidUpA1 = 0.85f;

            /// <summary>
            /// wide（瞪眼 / 金果）：深色口腔 + 下半的粉色内舌。嘴心世界 -0.25r，墨迹 -0.080..-0.420r
            /// （旧版嘴心 -0.30r、墨迹 -0.053..-0.550r，整张脸被压在下半区）。
            /// </summary>
            public const float MouthWideY = 0.25f;
            public const float MouthWideRX = 0.26f;
            public const float MouthWideRY = 0.17f;
            public const float MouthWideInnerY = 0.315f;
            public const float MouthWideInnerRX = 0.15f;
            public const float MouthWideInnerRY = 0.062f;

            /// <summary>happy：大笑弧（R 0.28，下半圆）。嘴心世界 -0.10r，墨迹 -0.187..-0.420r（弧底 -0.425r）。</summary>
            public const float MouthHappyY = 0.10f;
            public const float MouthHappyR = 0.28f;
            public const float MouthHappyA0 = 1.12f;
            public const float MouthHappyA1 = 1.88f;

            /// <summary>wink：默认小笑弧（R 0.20）。嘴心世界 -0.17r，墨迹 -0.218..-0.415r。</summary>
            public const float MouthWinkY = 0.17f;
            public const float MouthWinkR = 0.20f;
            public const float MouthWinkA0 = 1.10f;
            public const float MouthWinkA1 = 1.90f;

            /// <summary>sleepy：小嘴弧（R 0.16）。嘴心世界 -0.175r，墨迹 -0.227..-0.380r。</summary>
            public const float MouthSleepyY = 0.175f;
            public const float MouthSleepyR = 0.16f;
            public const float MouthSleepyA0 = 1.15f;
            public const float MouthSleepyA1 = 1.85f;

            /// <summary>
            /// tongue：小笑弧 + 粉舌。舌头必须**挂在嘴弧下方**（旧写法舌心只比嘴心低 0.12r、半高 0.20r，
            /// 粉色椭圆整个盖在嘴弧中段上方，读成"粉色鼻子"）：现在舌心 0.32r、半高 0.085r，
            /// 舌顶 -0.235r 落在嘴弧里、舌底 -0.401r 比弧底（-0.345r）再低 0.056r ⇒ 明确是吐出来的舌头。
            /// 整个 tongue 墨迹 -0.203..-0.401r。
            /// </summary>
            public const float MouthTongueY = 0.16f;
            public const float MouthTongueR = 0.14f;
            public const float MouthTongueA0 = 1.15f;
            public const float MouthTongueA1 = 1.85f;
            public const float TongueY = 0.32f;
            public const float TongueRX = 0.105f;
            public const float TongueRY = 0.085f;

            /// <summary>
            /// 嘴的纵向摆动：wob = sin(t × MouthSpeed) × r × MouthWobble（world 单位）。
            /// 只允许纵向（横向会读成"嘴偏了一侧"）。wide/tongue 的嘴与舌整体同相摆：
            /// 摆到最低时 wide 的 bbox 中心到 -0.044r、tongue 到 -0.034r，仍在 ±0.06r 内。
            /// </summary>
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

            /// <summary>场上实心盘直径：旧 Ø48 加倍至 Ø96（世界单位）；不依赖食物、拾取距离或图标尺寸。</summary>
            public const float PlateDiameter = 96f;

            /// <summary>描边线宽 / 盘半径；48 × 0.1 = 4.8，描边外缘 Ø100.8。</summary>
            public const float PlateStrokeFrac = 0.1f;

            /// <summary>较小盘径的描边线宽下限（世界单位）。</summary>
            public const float PlateStrokeMin = 1.6f;

            /// <summary>柔光绝对半径（世界单位）：旧 62.4 → 80，不随圆盘加倍；白边外约 29.6 渐隐到 0。</summary>
            public const float GlowRadius = 80f;

            /// <summary>柔光中心 alpha（盘遮住中心）。</summary>
            public const float GlowAlpha = 0.45f;

            /// <summary>视口外扩量：90 &gt; 最大柔光半径 80 + 浮动 4；双人视口交界沿用原有裁切。</summary>
            public const float CullMargin = 90f;

            /// <summary>盘面、白边和柔光沿用同分段数；放大不增加顶点数。</summary>
            public const int DiscSegments = 48;

            /// <summary>可见最长边（世界单位），不含图集透明边；基线 26.4 × 2。独立于底盘直径。</summary>
            public const float IconVisibleLong = 26.4f * 2f;

            /// <summary>旧磁铁按可见高度 26.4 标定、宽高比为 138/119；最长边翻倍约 61.2，保留新图自身比例。</summary>
            public const float MagnetIconVisibleLong = IconVisibleLong * 138f / 119f;

            /// <summary>图集缺失时的类型色色点绝对半径；保留旧盘半径 24 × 0.34 = 8.16，随盘变化不放大。</summary>
            public const float FallbackDotRadius = 8.16f;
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

        // ------------------------------------------------------------------
        // 帧率 / 帧预算 / 自适应降级（30 → 60 帧改造）
        // ------------------------------------------------------------------

        /// <summary>
        /// 目标帧率与自适应降级的**唯一数值表**：GameBootstrap（锁帧）与 GameLoop.PerfGovernor（降档）
        /// 都只读这里，业务代码里不写 60 / 18 / 13 / 33 / 26 这类字面量。
        /// 为什么要显式设置帧率：真机（Android）**不设 Application.targetFrameRate 时引擎默认锁 30** ——
        /// 性能面板上读到的就是 `30 FPS (30~30) 33.4 ms ·vsync`，看着像被 vsync 钉住，
        /// 实际是引擎的默认上限，与渲染负载无关。设备 HDMI 只输出 1920×1080@60，所以目标就是 60
        /// （不是 120 / -1：超了设备不显示，只是空转耗电）。
        /// **双人（2P）不改锁帧、也不锁 30**：用户口径是「双人帧数在 30~60 之间即可」，锁 30 会把 40~50 帧的
        /// 余量也砍掉；2P 只在真的掉到 30 帧以下时才降画质（见 <see cref="BadP95Ms2P"/>）。
        /// </summary>
        public static class Perf
        {
            /// <summary>目标帧率：60（设备只输出 1080p60）。2P 也不改这个数 —— 只放宽降档阈值，不锁 30。</summary>
            public const int TargetFrameRate = 60;

            /// <summary>vsync 次数：0 = 完全交给 targetFrameRate 控（移动端 vSyncCount 本来就不生效）。</summary>
            public const int VSyncCount = 0;

            /// <summary>
            /// 编辑器里是否解除帧率上限：编辑器 Game 视图不是真机，锁 60 时帧时间恒为 16.7ms，
            /// 读不出"还剩多少余量"；不锁帧（-1）才能量到 CPU 主线程的真实成本。真机永远按
            /// <see cref="TargetFrameRate"/> 锁 60。要复现真机的锁帧行为，把这里改成 false。
            /// </summary>
            public const bool EditorUncapped = true;

            /// <summary>60 帧的每帧预算（ms）：一帧必须在 16.6ms 内做完，否则就是掉帧。**1P 的达标线**。</summary>
            public const float BudgetMs = 16.6f;

            /// <summary>降级判定窗口（帧）：120 帧 = 60fps 下 2 秒（2P 跑 30~50fps 时约 3 秒）。窗口不满时不做任何判定。</summary>
            public const int WindowFrames = 120;

            /// <summary>**1P 降档阈值**：窗口 p95 &gt; 18ms 视为超预算（连续 <see cref="BadFramesToDegrade"/> 帧 → 降一级）。</summary>
            public const float BadP95Ms = 18f;

            /// <summary>**1P 回升阈值**：窗口 p95 &lt; 13ms 才有资格升一级（连续 <see cref="GoodFramesToUpgrade"/> 帧）。</summary>
            public const float GoodP95Ms = 13f;

            /// <summary>
            /// **2P 降档阈值：33ms = 30fps 底线**。2P 只在持续掉到 30 帧以下时才牺牲画质，不再为追 60 而降档。
            /// 依据（真机 logcat，双人）：帧时间稳定在 19.4~20.8ms（≈30~50fps），分段 CPU 只有
            /// Flow 0.10 + World 0.50 + Render 5.3（最大 12~17）+ UI 0.7 ≈ **6.6ms**，剩下 ~13ms 全在
            /// GPU / Present（填充率不够）。降档减的是 Mesh 顶点与光晕 overdraw 的 CPU 提交成本，**填不动 GPU** ——
            /// 旧 18ms 阈值下 2P 会一路降到 L2 还降不下来（实测 L2 仍 19ms+），纯掉画质。
            /// 用户口径：**双人只要 30~60 帧即可**，不需要为 60 帧牺牲画质。
            /// **判定口径 = 2P 窗口平均帧时间（不是 p95）**：真机帧时间被 vsync 量化成 16.67 / 33.33 / 50ms，
            /// 实测一行就是 `帧时间 20.16/33.33/50.00`（平均/p95/最大）—— p95 长期钉在 33.33，把"平均 20ms
            /// （50fps）的正常态"和"真 30fps"读成同一个值（按 33/26 的 p95 判定会让 2P 卡在 L2 永远不回升）；
            /// 平均分得开，而且用户口径的 19.4~20.8ms 本身就是平均。常量名沿用任务口径。
            /// </summary>
            public const float BadP95Ms2P = 33f;

            /// <summary>
            /// **2P 回升阈值：26ms ≈ 38fps**（与 33 之间有 7ms 回差，不会在 30fps 边界上反复切档）。
            /// 同样按窗口**平均**帧时间比：实测平均 19.9~20.2ms 远低于它 ⇒ 已经在 L2 的 2P 会话会连续
            /// <see cref="GoodFramesToUpgrade"/> 帧后回升到 L0（满画质），且 20ms &lt; 33ms 不会再降回去。
            /// </summary>
            public const float GoodP95Ms2P = 26f;

            /// <summary>降一级所需的连续帧数（30 帧 ≈ 0.5s）。</summary>
            public const int BadFramesToDegrade = 30;

            /// <summary>升一级所需的连续帧数（120 帧 ≈ 2s）。18/13（2P 33/26）之间是回差，不会在阈值上抖动。</summary>
            public const int GoodFramesToUpgrade = 120;

            /// <summary>切档后的静默帧数（30 帧 ≈ 0.5s）：切档当帧的尖峰不许再触发反向判定。</summary>
            public const int SwitchCooldownFrames = 30;

            /// <summary>窗口统计日志的周期（秒）：每 10s 打一行 `[Perf] 窗口 …`（平均 / p95 / 最大 + 分段耗时）。</summary>
            public const float WindowLogSec = 10f;
        }

        /// <summary>
        /// 调试叠加层「显示碰撞盒」（设置面板的开关，状态见 <see cref="HitboxDebug"/>）的绘制口径。
        /// 形状照**真实判定**：蛇身 = 每节一个圆（半径 = snake.Radius），蛇头 = HeadRadius（1.12 × 身体半径）。
        /// 关着时渲染层在入口直接 return —— 这里的所有常量都不参与任何玩法判定。
        /// </summary>
        public static class Hitbox
        {
            /// <summary>描边线宽 1.5（世界单位 = 参考像素；1080 高时正好 1.5px）。</summary>
            public const float LineWidth = 1.5f;

            /// <summary>蛇头那圈略粗一点（2px），一眼区分头 / 身。</summary>
            public const float HeadLineWidth = 2f;

            /// <summary>全帧圆圈预算：超过就自动隔节画（512 圈 ≈ 1.8 万顶点，约占主网格的 5%）。</summary>
            public const int MaxCircles = 512;

            /// <summary>圆圈分段数下限 / 上限（按半径自适应，22 半径取 16 段看不出棱角）。</summary>
            public const int MinSegments = 10;
            public const int MaxSegments = 20;

            /// <summary>帧内耗时占比超过它（15%）就自动提高隔节步长，并打一行日志。</summary>
            public const float FrameShareLimit = 0.15f;

            /// <summary>观测窗口（秒）：占比 / 耗时连续超过阈值这么久才降采样，避免一帧抖动就降。</summary>
            public const float SlowWindowSec = 1f;

            /// <summary>最大隔节步长（每 4 节一个圆；再大就只剩几个圈，没有参考价值）。</summary>
            public const int MaxStep = 4;
        }

        /// <summary>
        /// 运行期画质档：**自适应降级的唯一出口**。渲染路径只读这里的静态字段，不直接读
        /// <see cref="Snake.GlowLayers"/> 这类编译期常量 —— 否则运行时根本降不了档。
        /// 档位（触发阈值见 <see cref="Perf"/>）：
        ///   · L0 = 4 层光晕 + 1px 羽化（默认，与改前逐像素一致）；
        ///   · L1 = 2 层光晕（光晕的顶点 / overdraw 减半；剖面仍单调递减，见下面 GlowWidth2 的注释）；
        ///   · L2 = 2 层光晕 + 蛇身羽化关（只剩硬边，只在持续掉帧时出现）。
        /// 剪影（Silhouette）已封存，不参与降级；食物粒子 / 闪光归 Fx.cs（不在本轮可改范围）。
        /// 结算页（ResultStage）自己按常量画 4 层光晕 —— 那里是静态演出，不吃局内帧预算，故意不跟着降。
        /// </summary>
        public static class RenderQuality
        {
            /// <summary>最低档（2 = 光晕 2 层 + 羽化关）。</summary>
            public const int MaxLevel = 2;

            /// <summary>
            /// L1 的两层半宽比例（占 GlowExtra/2 = 15 的比例，外 → 内）：100% / 34%。
            /// 只留内外两条时，中间 9.9 单位靠**内层的宽羽化**补成斜坡（见 _glowFeather2），
            /// 于是剖面仍是"内缘 13% → 外缘 0"的单调下降，没有平台、没有刀切边；
            /// 代价是外半段（r+15 ~ r+11.7 以外）亮度只有 L0 的一半 —— 掉帧时的应急观感。
            /// </summary>
            private static readonly float[] GlowWidth2 = { 1f, 0.34f };

            /// <summary>L1 两层的合成 α（外 → 内）：0.065 / 0.13（L0 的 4 层里取外、内两条的累计值）。</summary>
            private static readonly float[] GlowComposite2 = { 0.065f, 0.13f };

            private static readonly float[] GlowFeather4;
            private static readonly float[] GlowFeather2;

            private static int _level;
            private static int _glowLayers;
            private static float[] _glowWidth;
            private static float[] _glowComposite;
            private static float[] _glowFeather;
            private static float _edgeFeather;

            static RenderQuality()
            {
                GlowFeather4 = new float[Snake.GlowLayers];
                for (int i = 0; i < GlowFeather4.Length; i++) GlowFeather4[i] = Snake.GlowFeatherPx;
                // 内层羽化 = 两层之间的半宽差（15 × (1 − 0.34) = 9.9）：过渡带首尾相接，不留等 α 平台。
                GlowFeather2 = new float[] { Snake.GlowFeatherPx, Snake.GlowExtra * 0.5f * (1f - GlowWidth2[1]) };
                SetLevel(0);
            }

            /// <summary>当前档位（0 / 1 / 2）。</summary>
            public static int Level
            {
                get { return _level; }
            }

            /// <summary>当前档位的中文名（日志 / 性能面板用）。</summary>
            public static string LevelName
            {
                get
                {
                    if (_level <= 0) return "L0 光晕4层+羽化";
                    if (_level == 1) return "L1 光晕2层";
                    return "L2 光晕2层+羽化关";
                }
            }

            /// <summary>当前光晕层数（L0 = 4 / L1、L2 = 2）。</summary>
            public static int GlowLayers
            {
                get { return _glowLayers; }
            }

            /// <summary>当前光晕各层半宽比例（外 → 内）。</summary>
            public static float[] GlowWidth
            {
                get { return _glowWidth; }
            }

            /// <summary>当前光晕各层的累计合成 α（外 → 内）。</summary>
            public static float[] GlowComposite
            {
                get { return _glowComposite; }
            }

            /// <summary>当前光晕各层外缘的羽化宽度（世界单位；0 = 硬边）。</summary>
            public static float[] GlowFeather
            {
                get { return _glowFeather; }
            }

            /// <summary>蛇身 / 墨层条带外缘的羽化宽度（世界单位；L2 = 0 = 只剩硬边）。</summary>
            public static float EdgeFeather
            {
                get { return _edgeFeather; }
            }

            /// <summary>切档（幂等；超出 0..MaxLevel 自动夹取）。只改静态字段，下一帧渲染立即生效。</summary>
            public static void SetLevel(int level)
            {
                if (level < 0) level = 0;
                if (level > MaxLevel) level = MaxLevel;
                _level = level;
                bool twoLayers = level >= 1;
                _glowLayers = twoLayers ? 2 : Snake.GlowLayers;
                _glowWidth = twoLayers ? GlowWidth2 : Snake.GlowLayerWidth;
                _glowComposite = twoLayers ? GlowComposite2 : Snake.GlowLayerComposite;
                _glowFeather = twoLayers ? GlowFeather2 : GlowFeather4;
                _edgeFeather = level >= 2 ? 0f : Snake.EdgeFeatherPx;
            }
        }
    }
}
