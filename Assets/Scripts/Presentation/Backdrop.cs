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
    ///   · 边界墙只画看得见的那一段，玩家越靠近越亮（预警），永远不是一面挡视野的厚墙。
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
                    // 素材优先：`bg_grid_tile` 是整块 90×90 图块，按世界尺寸逐格平铺
                    if (art.PushSpriteSized(ArenaArt.Keys.BackdropGrid, new Vector2(cx, cy), 0f, tile, 1f, Color.white)) continue;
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
        /// 边界墙：只画进入视野的那一段，玩家离最近墙越近墙体预警越强。
        /// playerHeadSim 是这块视口主人的蛇头（模拟坐标）；玩家死了就传 alive=false（预警归零）。
        /// </summary>
        public static void DrawWalls(MeshPainter p, Rect view, Vector2 playerHeadSim, bool playerAlive, float time)
        {
            if (p == null) return;
            float W = GameConfig.World.Width;
            float H = GameConfig.World.Height;
            float pad = PresConst.Wall.Pad;

            float near = float.MaxValue;
            if (playerAlive)
            {
                near = Mathf.Min(Mathf.Min(playerHeadSim.x, W - playerHeadSim.x),
                                 Mathf.Min(playerHeadSim.y, H - playerHeadSim.y));
            }
            float danger = Mathf.Clamp01(1f - near / PresConst.Wall.WarnRange);
            // render.js 160 行 Math.sin(performance.now() / 140)：now 是毫秒 → 角速度 = 1000 / 140
            float pulse = 0.6f + 0.4f * Mathf.Sin(time * PresConst.Wall.PulseSpeed);
            float alpha = PresConst.Wall.AlphaBase + danger * PresConst.Wall.AlphaWarn * pulse;

            Color32 core = PresColor.WithAlpha(PresPalette.Wall, Mathf.Clamp01(alpha));
            Color32 glow = PresColor.WithAlpha(PresPalette.WallGlow, PresConst.Wall.GlowAlpha * (0.4f + 0.6f * danger));

            float inset = pad + PresConst.Wall.DrawInset;
            float x0 = pad;
            float x1 = W - pad;
            float y0 = -pad;
            float y1 = -(H - pad);

            // 左 / 右 / 上 / 下：只在墙体进入视野时画，线段本身裁到可见范围（render.js 169-192 行）
            if (view.xMin < inset)
            {
                WallSegment(p, new Vector2(x0, Mathf.Max(view.yMin, y1)), new Vector2(x0, Mathf.Min(view.yMax, y0)), glow, core);
            }
            if (view.xMax > W - inset)
            {
                WallSegment(p, new Vector2(x1, Mathf.Max(view.yMin, y1)), new Vector2(x1, Mathf.Min(view.yMax, y0)), glow, core);
            }
            if (view.yMax > -inset)
            {
                WallSegment(p, new Vector2(Mathf.Max(view.xMin, x0), y0), new Vector2(Mathf.Min(view.xMax, x1), y0), glow, core);
            }
            if (view.yMin < -(H - inset))
            {
                WallSegment(p, new Vector2(Mathf.Max(view.xMin, x0), y1), new Vector2(Mathf.Min(view.xMax, x1), y1), glow, core);
            }
        }

        private static void WallSegment(MeshPainter p, Vector2 a, Vector2 b, Color32 glow, Color32 core)
        {
            if (Mathf.Abs(a.x - b.x) < 0.01f && Mathf.Abs(a.y - b.y) < 0.01f) return;
            p.Line(a, b, PresConst.Wall.GlowWidth, glow);
            p.Line(a, b, PresConst.Wall.Width, core);
        }
    }
}
