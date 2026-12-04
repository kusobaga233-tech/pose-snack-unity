using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 背景三层 + 边界墙（render.js Background 34-140 / drawWorldWalls 148-194 逐条对照）。
    /// 玩法职责：
    ///   · 底层深蓝斜向渐变，**只填可见区域**（大世界不全画）；
    ///   · 中层 22 个世界坐标固定的光斑（位置固定，相机穿行时产生"在巨大空间里移动"的感觉）；
    ///   · 上层 90px 冷青小十字点阵，**锚在世界坐标上**（跟着相机滚动）—— 这是玩家唯一能感知到自己动了的参照；
    ///   · 3×3 分区虚线只画视野内的两条竖线 + 两条横线；
    ///   · 边界墙从碰撞线向世界外侧铺 800 单位厚（内沿就是判定线），只画看得见的那一段；玩家越靠近越亮（预警）。
    /// 与原型的一处有意修正：render.js 的 pattern 是在 translate(view.x, view.y) 之后铺的，
    /// 于是点阵被钉在屏幕左上角、**不会随相机滚动**（与 GDD 6.2-I「跟随相机滚动」相反）；
    /// 这里改成锚定世界原点，点阵才会流动。
    /// </summary>
    public sealed class Backdrop
    {
        /// <summary>一个世界光斑：位置（世界坐标）+ 半径 + 不透明度 + 色号。</summary>
        public struct Blob
        {
            public float X;
            public float Y;
            public float R;
            public float A;
            public int ColorIndex;
        }

        private readonly Blob[] _blobs;
        private readonly Color[] _palette;

        public Backdrop()
            : this(PresConst.Backdrop.BlobSeed)
        {
        }

        /// <summary>用固定种子建光斑（表现层独立流，绝不碰玩法三条随机流）。</summary>
        public Backdrop(uint seed)
        {
            int count = PresConst.Backdrop.BlobCount;
            _blobs = new Blob[count];
            _palette = PresPalette.BlobColors;

            DeterministicRng rng = new DeterministicRng(seed);
            for (int i = 0; i < count; i++)
            {
                Blob b = default(Blob);
                float simX = rng.NextRange(0f, GameConfig.World.Width);
                float simY = rng.NextRange(0f, GameConfig.World.Height);
                b.X = simX;
                b.Y = -simY;
                b.R = rng.NextRange(PresConst.Backdrop.BlobRadiusMin, PresConst.Backdrop.BlobRadiusMax);
                b.A = rng.NextRange(PresConst.Backdrop.BlobAlphaMin, PresConst.Backdrop.BlobAlphaMax);
                b.ColorIndex = i % _palette.Length;
                _blobs[i] = b;
            }
        }

        /// <summary>光斑个数（断言用：必须 22）。</summary>
        public int BlobCount { get { return _blobs.Length; } }

        /// <summary>取第 i 个光斑（断言 / 调试用）。</summary>
        public Blob GetBlob(int index)
        {
            if (index < 0 || index >= _blobs.Length) return default(Blob);
            return _blobs[index];
        }

        /// <summary>调色板色数（必须 5）。</summary>
        public int PaletteCount { get { return _palette.Length; } }

        // ------------------------------------------------------------------
        // 绘制
        // ------------------------------------------------------------------

        /// <summary>画三层背景（view 是这一块视口的世界矩形，y 向上）。点阵相位默认不偏移（单人 / pane 0）。</summary>
        public void Draw(ArtPainter art, Rect view, float time)
        {
            Draw(art, view, time, 0f);
        }

        /// <summary>画三层背景；gridPhaseShiftX 见 <see cref="DrawGrid"/>（双人分屏的屏幕相位补偿）。</summary>
        public void Draw(ArtPainter art, Rect view, float time, float gridPhaseShiftX)
        {
            MeshPainter p = art.Painter;
            if (p == null) return;
            DrawBase(p, view);
            DrawBlobs(p, view);
            DrawGrid(art, view, gridPhaseShiftX);
            DrawSeams(p, view);
        }

        /// <summary>底层：深蓝斜向渐变 #081226 → #060D1C → #040914，只覆盖当前视口。</summary>
        private static void DrawBase(MeshPainter p, Rect view)
        {
            int nx = PresConst.Backdrop.BaseGradientSteps;
            int ny = 4;
            float x0 = view.xMin;
            float y0 = view.yMin;
            float w = view.width;
            float h = view.height;
            if (w <= 0f || h <= 0f) return;

            // 渐变轴：左上 → (x + 0.5w, 底边)，与 render.js 84 行 createLinearGradient 同一条线
            float axX = x0;
            float axY = y0 + h;
            float bxX = x0 + w * 0.5f;
            float bxY = y0;
            float dx = bxX - axX;
            float dy = bxY - axY;
            float len2 = dx * dx + dy * dy;
            if (len2 < 1e-4f) len2 = 1f;

            for (int ix = 0; ix < nx; ix++)
            {
                for (int iy = 0; iy < ny; iy++)
                {
                    float fx0 = x0 + w * ix / nx;
                    float fx1 = x0 + w * (ix + 1) / nx;
                    float fy0 = y0 + h * iy / ny;
                    float fy1 = y0 + h * (iy + 1) / ny;

                    Color32 c00 = BaseRamp(((fx0 - axX) * dx + (fy0 - axY) * dy) / len2);
                    Color32 c10 = BaseRamp(((fx1 - axX) * dx + (fy0 - axY) * dy) / len2);
                    Color32 c11 = BaseRamp(((fx1 - axX) * dx + (fy1 - axY) * dy) / len2);
                    Color32 c01 = BaseRamp(((fx0 - axX) * dx + (fy1 - axY) * dy) / len2);

                    p.QuadGrad(
                        new Vector2(fx0, fy0), new Vector2(fx1, fy0),
                        new Vector2(fx1, fy1), new Vector2(fx0, fy1),
                        c00, c10, c11, c01);
                }
            }
        }

        /// <summary>三段深蓝渐变（0 / 0.55 / 1）。</summary>
        private static Color32 BaseRamp(float t)
        {
            float u = MathUtil.Clamp01(t);
            if (u <= PresConst.Backdrop.BaseStopMid)
            {
                return PresColor.Mix(PresPalette.BaseTop, PresPalette.BaseMid, u / PresConst.Backdrop.BaseStopMid);
            }
            return PresColor.Mix(PresPalette.BaseMid, PresPalette.BaseBottom,
                (u - PresConst.Backdrop.BaseStopMid) / (1f - PresConst.Backdrop.BaseStopMid));
        }

        /// <summary>中层：22 个世界光斑，视口裁剪 + 径向渐变（叠加混合用"高亮低 alpha"近似）。</summary>
        private void DrawBlobs(MeshPainter p, Rect view)
        {
            int segs = PresConst.Backdrop.BlobSegments;
            for (int i = 0; i < _blobs.Length; i++)
            {
                Blob b = _blobs[i];
                // 视口裁剪（render.js 94-95 行同款）
                if (b.X + b.R < view.xMin || b.X - b.R > view.xMax) continue;
                if (b.Y + b.R < view.yMin || b.Y - b.R > view.yMax) continue;

                Color c = _palette[b.ColorIndex];
                Color32 inner = PresColor.WithAlpha(c, b.A);
                Color32 outer = PresColor.WithAlpha(c, 0f);
                p.DiscGrad(new Vector2(b.X, b.Y), Vector2.zero, b.R, segs, inner, outer);
            }
        }

        /// <summary>
        /// 上层：90 世界单位平铺的冷青小十字点阵（圆点 + 一横一竖）。
        /// **屏幕锚定（与原型一致）**：相位钉在视口左上角，相机平移时点阵纹丝不动 ——
        /// render.js 104-114 行是在 <c>ctx.translate(view.x, view.y)</c> 之后铺 pattern，
        /// 而那一刻的画布变换里已经含了相机平移（<c>ox = px + pxW/2 - cam.x·scale</c>），
        /// 两次平移正好抵消，图案实际落在屏幕左上角（只剩震屏那一份分量）。
        /// 所以"点阵跟随相机滚动"是对原型代码的误读；按保真要求，这里就是钉屏幕。
        /// <para>
        /// 双人分屏的相位：点阵是"屏幕上的纹理"，不是世界的一部分，所以两块视口共用**同一套屏幕相位** ——
        /// pane i 的相位左移 i × 视口世界宽度（对 90 取模），接缝两侧的点阵在屏幕上连续；
        /// pane 0 的偏移恒为 0，因此单人 / 主视口与原型逐像素一致。
        /// </para>
        /// </summary>
        /// <param name="phaseShiftX">屏幕相位补偿（世界单位；pane 0 传 0）。</param>
        public static void DrawGrid(ArtPainter art, Rect view, float phaseShiftX)
        {
            MeshPainter p = art.Painter;
            if (p == null) return;
            float tile = PresConst.Backdrop.GridTile;
            if (tile <= 1f) return;

            // 视口左上角 + 相位补偿：pane 0 的 (0,0) 就是屏幕左上角，与原型同一个起点
            float startX = view.xMin - phaseShiftX;
            float startY = view.yMax;

            Color32 c = PresPalette.Grid;
            float halfArm = PresConst.Backdrop.GridCrossArm;
            float armW = PresConst.Backdrop.GridCrossWidth;
            int segs = PresConst.Backdrop.GridDotSegments;

            for (float y = startY; y > view.yMin; y -= tile)
            {
                for (float x = startX; x < view.xMax; x += tile)
                {
                    // 圆点在图块中心（render.js 64 行 arc(size/2, size/2, …)）：原点 + 45
                    float cx = x + tile * 0.5f;
                    float cy = y - tile * 0.5f;
                    // **禁止走素材层**（2026-11-26：曾经用 `bg_grid_tile` 逐格 PushSpriteSized —— 已删除）。
                    // 原因：ArtSpriteLayer 的 renderQueue = 3001+，**高于**战场主网格（ArenaCanvas = 3000），
                    // 于是整屏点阵（一格一个 quad，≈285 个，铺满视野）实际画在**蛇身之上**；而蛇头也在素材层
                    // （同一个 3001+ 的层、但 bucket 序号更大）⇒ 背景夹在"蛇身"和"蛇头"之间。
                    // 真机表现就是用户报的「蛇经过中间区域只剩一个头」。背景必须全部画在主网格里
                    // （本帧最先提交），"蛇身永远在背景之上"才是结构上成立的。素材层只收"本来就该盖住一切"
                    // 的东西（皮肤头像），背景不在其列 —— 见 ArenaArt.ArtSpriteLayer 的类注释。
                    // 圆点 + 十字：一条横、一条竖（render.js 62-67 行）
                    p.Disc(new Vector2(cx, cy), PresConst.Backdrop.GridDotRadius, segs, c);
                    p.Rect(cx - armW * 0.5f, cy - halfArm, cx + armW * 0.5f, cy + halfArm, c);
                    p.Rect(cx - halfArm, cy - armW * 0.5f, cx + halfArm, cy + armW * 0.5f, c);
                }
            }
        }

        /// <summary>3×3 分区虚线（只画落在视野内的那几条）。</summary>
        private static void DrawSeams(MeshPainter p, Rect view)
        {
            Color32 c = PresPalette.Seam;
            float dash = PresConst.Backdrop.SeamDash;
            float gap = PresConst.Backdrop.SeamGap;
            float width = PresConst.Backdrop.SeamWidth;

            for (int i = 1; i < GameConfig.World.TilesX; i++)
            {
                float x = i * GameConfig.World.TileW;
                if (x < view.xMin || x > view.xMax) continue;
                p.DashedLine(new Vector2(x, view.yMin), new Vector2(x, view.yMax), width, dash, gap, c, 0f);
            }
            for (int j = 1; j < GameConfig.World.TilesY; j++)
            {
                float y = -j * GameConfig.World.TileH;
                if (y < view.yMin || y > view.yMax) continue;
                p.DashedLine(new Vector2(view.xMin, y), new Vector2(view.xMax, y), width, dash, gap, c, 0f);
            }
        }

        // ------------------------------------------------------------------
        // 边界墙
        // ------------------------------------------------------------------

        /// <summary>
        /// 边界墙：世界四周一圈常亮的能量墙 + 朝最近一侧的渐进预警（产品文档：撞墙前必须看得出边界在哪）。
        /// 口径（四条都不能破）：
        ///   · <b>看得见</b>：只要视野与墙体 / 内侧光晕相交就画，不再要求"视口边离墙 40 以内"；
        ///     实心墙的内沿 = GameConfig.Snake.WallPad（碰撞线），视觉与判定同一条线；
        ///   · <b>有厚度</b>：从碰撞线向世界外侧铺 <see cref="PresConst.Backdrop.WallThickness"/>（800 单位 =
        ///     常规一屏宽 1600 的一半）；内沿不动，厚度只往外长，镜头半屏越出碰撞线时正好被这条墙带兜住；
        ///   · <b>预警只改亮度</b>：蛇头离某一侧 &lt; WallWarnDist 时，该侧核心 / 光晕 / 厚墙按距离渐亮并脉冲，
        ///     其他三侧保持基础亮度 —— 不用颜色区分，也不移动任何几何；
        ///   · <b>不参与判定</b>：本方法只写顶点，不读写任何玩法状态。
        /// playerHeadSim 是这块视口主人的蛇头（模拟坐标）；玩家死了就传 alive=false（预警归零）。
        /// </summary>
        public static void DrawWalls(MeshPainter p, Rect view, Vector2 playerHeadSim, bool playerAlive, float time)
        {
            if (p == null) return;
            float dLeft, dRight, dTop, dBottom;
            WallDistances(playerHeadSim, playerAlive, out dLeft, out dRight, out dTop, out dBottom);
            bool drawLeft, drawRight, drawTop, drawBottom;
            WallFaces(view, out drawLeft, out drawRight, out drawTop, out drawBottom);
            DrawWallsCore(p, view, drawLeft, drawRight, drawTop, drawBottom, dLeft, dRight, dTop, dBottom, time);
        }

        /// <summary>
        /// 双人分屏：两块视口的**并集只画一次**墙。
        /// 为什么必须合并：墙是世界锚定的几何，两台相机渲同一张 Mesh、只靠视口分左右；
        /// 按 pane 各画一份时，只要这一侧墙同时落在两块视口里（两个玩家都贴同一面墙），
        /// 同一批四边形就会被画两遍 —— 半透明叠加 → 那道墙在世界里凭空亮一档。
        /// 每一侧"画不画"= 两块视口**任一**相交（并集覆盖两块视口的可见区域）；
        /// 每一侧"预警亮度"= **看得见这一侧墙**的那几块视口里**最近**的那个蛇头（看不见的那块不参与）。
        /// 单人仍走 <see cref="DrawWalls"/>，顶点与像素都不变。
        /// </summary>
        public static void DrawWallsDual(MeshPainter p, Rect view0, Rect view1, Vector2 head0, bool alive0,
            Vector2 head1, bool alive1, float time)
        {
            if (p == null) return;

            float d0L, d0R, d0T, d0B, d1L, d1R, d1T, d1B;
            WallDistances(head0, alive0, out d0L, out d0R, out d0T, out d0B);
            WallDistances(head1, alive1, out d1L, out d1R, out d1T, out d1B);

            bool v0L, v0R, v0T, v0B, v1L, v1R, v1T, v1B;
            WallFaces(view0, out v0L, out v0R, out v0T, out v0B);
            WallFaces(view1, out v1L, out v1R, out v1T, out v1B);

            Rect view = Rect.MinMaxRect(
                Mathf.Min(view0.xMin, view1.xMin), Mathf.Min(view0.yMin, view1.yMin),
                Mathf.Max(view0.xMax, view1.xMax), Mathf.Max(view0.yMax, view1.yMax));

            DrawWallsCore(p, view, v0L || v1L, v0R || v1R, v0T || v1T, v0B || v1B,
                PickWallDistance(v0L, d0L, v1L, d1L), PickWallDistance(v0R, d0R, v1R, d1R),
                PickWallDistance(v0T, d0T, v1T, d1T), PickWallDistance(v0B, d0B, v1B, d1B), time);
        }

        /// <summary>蛇头到四条碰撞线的距离（模拟坐标，y 向下）。死亡时给一个大值 = 不预警，墙仍是基础亮度。</summary>
        private static void WallDistances(Vector2 playerHeadSim, bool playerAlive,
            out float dLeft, out float dRight, out float dTop, out float dBottom)
        {
            float pad = GameConfig.Snake.WallPad;
            float W = GameConfig.World.Width;
            float H = GameConfig.World.Height;
            dLeft = W;
            dRight = W;
            dTop = H;
            dBottom = H;
            if (!playerAlive) return;
            dLeft = playerHeadSim.x - pad;
            dRight = W - pad - playerHeadSim.x;
            dTop = playerHeadSim.y - pad;
            dBottom = H - pad - playerHeadSim.y;
        }

        /// <summary>
        /// 这一块视口要不要画某一侧墙：只有"墙体（含 800 厚度）+ 内侧光晕"与视野相交时才画。
        /// 厚墙往外长了 800，判据必须同时看外墙沿，否则镜头整个在墙外时会漏画。
        /// </summary>
        private static void WallFaces(Rect view, out bool left, out bool right, out bool top, out bool bottom)
        {
            float pad = GameConfig.Snake.WallPad;
            float W = GameConfig.World.Width;
            float H = GameConfig.World.Height;
            float glowW = PresConst.Backdrop.WallGlowWidth;
            float thick = PresConst.Backdrop.WallThickness;
            left = view.xMin < pad + glowW && view.xMax > pad - thick;
            right = view.xMax > W - pad - glowW && view.xMin < W - pad + thick;
            top = view.yMax > -(pad + glowW) && view.yMin < -pad + thick;
            bottom = view.yMin < -(H - pad - glowW) && view.yMax > -(H - pad) - thick;
        }

        /// <summary>某一侧墙的预警距离：只在"看得见这侧墙"的视口里取最近的那个蛇头。</summary>
        private static float PickWallDistance(bool seenByA, float distA, bool seenByB, float distB)
        {
            if (seenByA && seenByB) return Mathf.Min(distA, distB);
            if (seenByA) return distA;
            if (seenByB) return distB;
            return float.MaxValue;      // 两块视口都看不见这一侧 → DrawWallsCore 其实也不会画它
        }

        private static void DrawWallsCore(MeshPainter p, Rect view,
            bool drawLeft, bool drawRight, bool drawTop, bool drawBottom,
            float dLeft, float dRight, float dTop, float dBottom, float time)
        {
            if (p == null) return;
            float pad = GameConfig.Snake.WallPad;
            float W = GameConfig.World.Width;
            float H = GameConfig.World.Height;

            Color wall = PresPalette.Wall;

            // 内沿四条线**精确落在碰撞矩形**上（pad 内缩），厚度只往外长；
            // 顶 / 底墙的厚度面在 WallSide 里再向两端各延伸 800 单位，正好盖住四个外墙角，不留缺口。
            if (drawLeft)
            {
                WallSide(p, view, new Vector2(pad, -H + pad), new Vector2(pad, -pad), new Vector2(-1f, 0f),
                    wall, WarnOf(dLeft), time);
            }
            if (drawRight)
            {
                WallSide(p, view, new Vector2(W - pad, -H + pad), new Vector2(W - pad, -pad), new Vector2(1f, 0f),
                    wall, WarnOf(dRight), time);
            }
            if (drawTop)
            {
                WallSide(p, view, new Vector2(pad, -pad), new Vector2(W - pad, -pad), new Vector2(0f, 1f),
                    wall, WarnOf(dTop), time);
            }
            if (drawBottom)
            {
                WallSide(p, view, new Vector2(pad, -(H - pad)), new Vector2(W - pad, -(H - pad)), new Vector2(0f, -1f),
                    wall, WarnOf(dBottom), time);
            }
        }

        /// <summary>距离 → 预警强度：0 = 远处（基础亮度），1 = 贴着碰撞线。</summary>
        private static float WarnOf(float distanceToWall)
        {
            return Mathf.Clamp01(1f - distanceToWall / PresConst.Backdrop.WallWarnDist);
        }

        /// <summary>
        /// 画一侧墙：a→b 是**内沿**（贴着战场、也就是碰撞线），outward 指向世界外沿。
        /// 五个层次（从贴战场到最外）：
        ///   1) 80 单位内侧光晕（只发光，不参与判定）；
        ///   2) 2.5 单位热色内沿（"真正会死的位置"的视觉锚点，最后画、不被后层压暗）；
        ///   3) 800 单位厚墙主体：16 片大四边形，顶点色沿厚度由亮到暗，最终融入背景底色；
        ///   4) 每 30 单位一根的向外短肋 + 贯穿全厚的淡条纹（把"墙有厚度"读出来）；
        ///   5) 外缘一条更暗的收边线，明确"墙到这里为止"。
        /// 所有层最靠近战场的那条边都落在 a-b 这条线上，所以视觉内沿 = 碰撞线，碰撞线本身没动。
        /// </summary>
        private static void WallSide(MeshPainter p, Rect view, Vector2 a, Vector2 b, Vector2 outward, Color wall, float warn, float time)
        {
            float thick = PresConst.Backdrop.WallThickness;
            float core = PresConst.Backdrop.WallCore;
            float glowW = PresConst.Backdrop.WallGlowWidth;

            // 预警脉冲只作用在近侧的亮度上：周期约 1.5 秒。幅度收到 ±6%：
            // 墙带面积是旧墙的 130 倍，±10% 已经能看出整块半屏在闪；±6% 仍读得出呼吸。
            float pulse = 1f - PresConst.Backdrop.WallPulseDepth
                + PresConst.Backdrop.WallPulseDepth * Mathf.Sin(time * PresConst.Backdrop.WallPulseSpeed);
            float coreA = Mathf.Min(PresConst.Backdrop.WallCoreAlphaMax,
                PresConst.Backdrop.WallAlphaBase + warn * PresConst.Backdrop.WallAlphaWarn * pulse);
            float glowA = Mathf.Min(PresConst.Backdrop.WallGlowAlphaMax,
                PresConst.Backdrop.WallGlowAlpha + warn * PresConst.Backdrop.WallGlowWarnAlpha * pulse);

            Color hot = PresColor.Mix(wall, Color.white, PresConst.Backdrop.WallHotBase + warn * PresConst.Backdrop.WallHotMix);
            Color32 coreC = PresColor.WithAlpha(hot, Mathf.Clamp01(coreA));
            Color32 glowIn = PresColor.WithAlpha(PresPalette.WallGlow, Mathf.Clamp01(glowA));
            Color32 glowOut = PresColor.WithAlpha(PresPalette.WallGlow, 0f);

            Vector2 d = b - a;
            float len = d.magnitude;
            Vector2 dir = len > 1e-5f ? new Vector2(d.x / len, d.y / len) : new Vector2(1f, 0f);
            // 顶 / 底墙的厚度面连墙角一起铺；左 / 右墙只铺到内角，四个外墙角由顶 / 底墙覆盖。
            float endExtend = Mathf.Abs(outward.y) > 0.5f ? thick : 0f;
            Vector2 bodyA = a - dir * endExtend;
            Vector2 bodyB = b + dir * endExtend;

            // 1) 800 单位厚墙主体：大四边形 + 顶点色渐变（不按像素切格）。
            WallBody(p, bodyA, bodyB, outward, wall, warn, pulse);

            // 2) 栅栏立柱改成"向外"的立体暗示：短肋 + 贯穿全厚的淡条纹。
            WallRibs(p, view, a, b, outward, hot, warn, pulse);

            // 3) 外缘收边线：比墙再暗一档，明确"墙的尽头"。
            WallOuterEdge(p, a, b, outward, wall, warn, pulse);

            // 4) 热色内沿：碰撞线 → 向外 2.5 单位（最后画，保证"墙边"这条锚点永远最清楚）。
            p.Quad(a, b, b + outward * core, a + outward * core, coreC);

            // 5) 内侧光晕：碰撞线 → 向战场内 80 单位，逐顶点 alpha 收到 0（能量墙的"光"）。
            p.QuadGrad(a, b, b - outward * glowW, a - outward * glowW, glowIn, glowIn, glowOut, glowOut);
        }

        /// <summary>
        /// 厚墙主体：从内沿 a-b 向 outward 铺满 WallThickness（800），沿厚度切 16 片。
        /// 每片只是一个四边形（4 顶点），颜色 / alpha 由 <see cref="WallBodyColor"/> 按 t 取；
        /// 16 片之间的差异靠顶点色线性插值抹平，肉眼看不到分层。
        /// </summary>
        private static void WallBody(MeshPainter p, Vector2 a, Vector2 b, Vector2 outward, Color wall, float warn, float pulse)
        {
            int slices = PresConst.Backdrop.WallThicknessSlices;
            if (slices < 1) return;
            float thick = PresConst.Backdrop.WallThickness;
            float inv = 1f / slices;
            for (int i = 0; i < slices; i++)
            {
                float t0 = i * inv;
                float t1 = (i + 1) * inv;
                Vector2 o0 = outward * (thick * t0);
                Vector2 o1 = outward * (thick * t1);
                Color32 c0 = WallBodyColor(wall, t0, warn, pulse);
                Color32 c1 = WallBodyColor(wall, t1, warn, pulse);
                p.QuadGrad(a + o0, b + o0, b + o1, a + o1, c0, c0, c1, c1);
            }
        }

        /// <summary>
        /// 厚度方向 t（0 = 碰撞线，1 = 外沿 800）上的墙面颜色：
        ///   · 颜色：近端是"墙色 + 白"的受光面，40 单位内转入暗体（wall × 0.45），再向背景底色收敛；
        ///   · alpha：近端 0.50（预警最高 0.64 封顶），按 (1−t)^1.15 衰减到 0 —— 末端真正融进背景。
        /// 预警只把近端 alpha 与白度往上推：整条厚度带按比例一起亮，但上限压住，不会变成刺眼的大色块。
        /// </summary>
        private static Color32 WallBodyColor(Color wall, float t, float warn, float pulse)
        {
            float u = MathUtil.Clamp01(t);
            float faceSpan = PresConst.Backdrop.WallBodyFaceSpan;
            Color near = PresColor.Mix(wall, Color.white,
                PresConst.Backdrop.WallFaceMix + warn * PresConst.Backdrop.WallFaceWarnMix * pulse);
            Color mid = PresColor.Darken(wall, PresConst.Backdrop.WallBodyDarken);
            Color far = PresColor.Mix(mid, PresPalette.BaseBottom, PresConst.Backdrop.WallBodyFadeToBase);

            Color c;
            if (u <= faceSpan)
            {
                c = PresColor.Mix(near, mid, u / faceSpan);
            }
            else
            {
                c = PresColor.Mix(mid, far, (u - faceSpan) / (1f - faceSpan));
            }

            float nearA = Mathf.Min(PresConst.Backdrop.WallBodyAlphaMax,
                PresConst.Backdrop.WallBodyAlphaNear + warn * PresConst.Backdrop.WallBodyWarnAlpha * pulse);
            float a = nearA * Mathf.Pow(1f - u, PresConst.Backdrop.WallBodyFalloffPow);
            return PresColor.WithAlpha(c, Mathf.Clamp01(a));
        }

        /// <summary>
        /// 栅栏立柱（向外版）：每 30 单位一根，从碰撞线向世界外侧伸出。
        /// 近段（0 → 56 单位）比墙体亮，是一根根"看得见的立柱"；远段（56 → 800）是一道淡条纹，
        /// 一直铺到墙的尽头并淡出 —— 这样读到的不是"一条边"，而是"一片有进深、由柱列撑起来的厚墙"。
        /// 只画与视野包围盒相交的立柱（最多约 200 根/侧），每根两个四边形。
        /// </summary>
        private static void WallRibs(MeshPainter p, Rect view, Vector2 a, Vector2 b, Vector2 outward,
            Color hot, float warn, float pulse)
        {
            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < 1f) return;
            Vector2 dir = new Vector2(d.x / length, d.y / length);

            float gap = PresConst.Backdrop.WallPostGap;
            float width = PresConst.Backdrop.WallPostWidth;
            float nearLen = PresConst.Backdrop.WallPostLength;
            float thick = PresConst.Backdrop.WallThickness;
            float nearA = PresConst.Backdrop.WallPostAlpha + warn * PresConst.Backdrop.WallPostWarn * pulse;
            float tailA = nearA * PresConst.Backdrop.WallPostTailAlpha;
            Color ribNear = PresColor.Mix(hot, Color.white, PresConst.Backdrop.WallPostWhite);

            Color32 c0 = PresColor.WithAlpha(ribNear, Mathf.Clamp01(nearA));
            Color32 c1 = PresColor.WithAlpha(hot, Mathf.Clamp01(tailA));
            Color32 c2 = PresColor.WithAlpha(hot, 0f);

            float halfW = width * 0.5f;
            for (float s = gap * 0.5f; s < length; s += gap)
            {
                Vector2 at = a + dir * s;
                // 视口裁剪：一根肋从内沿一直伸到 800 单位外沿，用它的包围盒判交（宽度也算进去）。
                Vector2 far = at + outward * thick;
                float minX = Mathf.Min(at.x, far.x) - halfW;
                float maxX = Mathf.Max(at.x, far.x) + halfW;
                float minY = Mathf.Min(at.y, far.y) - halfW;
                float maxY = Mathf.Max(at.y, far.y) + halfW;
                if (maxX < view.xMin || minX > view.xMax || maxY < view.yMin || minY > view.yMax) continue;

                Vector2 half = dir * halfW;
                Vector2 inner0 = at - half;
                Vector2 inner1 = at + half;
                Vector2 mid0 = inner0 + outward * nearLen;
                Vector2 mid1 = inner1 + outward * nearLen;
                Vector2 out0 = inner0 + outward * thick;
                Vector2 out1 = inner1 + outward * thick;

                // 近段：碰撞线 → 56 单位，亮（立柱本体）
                p.QuadGrad(inner0, inner1, mid1, mid0, c0, c0, c1, c1);
                // 远段：56 → 800 单位，淡条纹（立柱在墙顶上的投影 / 分隔缝，把厚度读出来）
                p.QuadGrad(mid0, mid1, out1, out0, c1, c1, c2, c2);
            }
        }

        /// <summary>
        /// 外缘收边线：在 d = 800 处画一条 3 单位宽、比墙更暗的线，明确"墙到这里为止"。
        /// 沿墙方向各外扩 800 单位，于是顶 / 底 / 左 / 右四条线在外框上闭合成一个完整矩形，
        /// 转角线段互相重叠但颜色相同，不会叠加出亮边（四角因此不会漏出"墙没画到"的缺口）。
        /// </summary>
        private static void WallOuterEdge(MeshPainter p, Vector2 a, Vector2 b, Vector2 outward, Color wall, float warn, float pulse)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 1e-5f) return;
            Vector2 dir = new Vector2(d.x / len, d.y / len);

            float thick = PresConst.Backdrop.WallThickness;
            float w = PresConst.Backdrop.WallOuterEdgeWidth;
            float alpha = PresConst.Backdrop.WallOuterEdgeAlpha + warn * PresConst.Backdrop.WallOuterEdgeWarn * pulse;
            Color edge = PresColor.Darken(wall, PresConst.Backdrop.WallOuterEdgeDarken);
            Color32 c = PresColor.WithAlpha(edge, Mathf.Clamp01(alpha));

            Vector2 ea = a - dir * thick;
            Vector2 eb = b + dir * thick;
            Vector2 o0 = outward * (thick - w);
            Vector2 o1 = outward * thick;
            p.QuadGrad(ea + o0, eb + o0, eb + o1, ea + o1, c, c, c, c);
        }

        /// <summary>
        /// 贴墙压迫感：蛇头离某侧 &lt; WallDangerDist 时，在**屏幕对应的那一侧**压一条向内渐隐的暗角。
        /// 屏幕侧 = 墙体在视野里的那一侧（相机被夹在边界上时正好就是屏幕边），
        /// 颜色取墙体色的压暗版（深红黑），不另造一套色板。
        /// 必须在世界内容之后调用（盖在蛇身上才有"贴脸"的压迫感）；alpha 上限只有 0.34，不遮读。
        /// </summary>
        public static void DrawWallVignette(MeshPainter p, Rect view, Vector2 playerHeadSim, bool playerAlive)
        {
            if (p == null || !playerAlive) return;
            float pad = GameConfig.Snake.WallPad;
            float W = GameConfig.World.Width;
            float H = GameConfig.World.Height;
            float danger = PresConst.Backdrop.WallDangerDist;
            float depth = PresConst.Backdrop.WallVignetteDepth;

            Color dark = PresColor.Darken(PresPalette.Wall, PresConst.Backdrop.WallVignetteDarken);

            float dLeft = playerHeadSim.x - pad;
            float dRight = W - pad - playerHeadSim.x;
            float dTop = playerHeadSim.y - pad;
            float dBottom = H - pad - playerHeadSim.y;

            VignetteSide(p, view, dLeft, danger, depth, dark, true, true);
            VignetteSide(p, view, dRight, danger, depth, dark, true, false);
            VignetteSide(p, view, dTop, danger, depth, dark, false, true);
            VignetteSide(p, view, dBottom, danger, depth, dark, false, false);
        }

        private static void VignetteSide(MeshPainter p, Rect view, float distanceToWall, float danger,
            float depth, Color dark, bool vertical, bool atStart)
        {
            if (distanceToWall >= danger) return;
            float pressure = Mathf.Clamp01(1f - distanceToWall / danger);
            float alpha = PresConst.Backdrop.WallVignetteAlpha * Mathf.Pow(pressure, PresConst.Backdrop.WallVignettePow);
            if (alpha <= 0.001f) return;
            Color32 edge = PresColor.WithAlpha(dark, alpha);
            Color32 clear = PresColor.WithAlpha(dark, 0f);

            if (vertical)
            {
                float x0 = atStart ? view.xMin : view.xMax - depth;
                float x1 = atStart ? view.xMin + depth : view.xMax;
                // 屏幕左 / 右边缘处最暗，向内 depth 收干净
                if (atStart) p.QuadGrad(new Vector2(x0, view.yMin), new Vector2(x1, view.yMin),
                    new Vector2(x1, view.yMax), new Vector2(x0, view.yMax), edge, clear, clear, edge);
                else p.QuadGrad(new Vector2(x1, view.yMin), new Vector2(x0, view.yMin),
                    new Vector2(x0, view.yMax), new Vector2(x1, view.yMax), edge, clear, clear, edge);
            }
            else
            {
                float y0 = atStart ? view.yMax - depth : view.yMin;
                float y1 = atStart ? view.yMax : view.yMin + depth;
                if (atStart) p.QuadGrad(new Vector2(view.xMin, y0), new Vector2(view.xMax, y0),
                    new Vector2(view.xMax, y1), new Vector2(view.xMin, y1), clear, clear, edge, edge);
                else p.QuadGrad(new Vector2(view.xMin, y1), new Vector2(view.xMax, y1),
                    new Vector2(view.xMax, y0), new Vector2(view.xMin, y0), clear, clear, edge, edge);
            }
        }
    }
}
