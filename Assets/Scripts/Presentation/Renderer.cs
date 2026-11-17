using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 世界内容绘制：食物 / 道具 / 蛇（身体三层 + 蛇头 + 状态环）。
    /// 玩法职责（逐条对应 render.js）：
    ///   · 食物是"带表情的小圆脸"：6 色 × 5 表情，半径 24，金果半径 ×1.22 + 皇冠 + 瞪眼，全部先问素材再走程序化；
    ///     绘制顺序按 FoodEntry.Id 升序（稳定：食物池是尾元素填补删除，按下标画会每帧换层次）；
    ///   · 道具是"圆形符号 + 常驻旋转光环"，与食物在形状上区分（脸 vs 符号）；
    ///   · 蛇身是**连续路径网格**（不是一节一个圆点）：发光描边 + 主体四段渐变 + 内部高光；
    ///     内部高光与亮度脉冲都**烘进主体条带的顶点色 / 半宽**（不再叠半透明层，见 DrawSnakeBody 注释），
    ///     玩家四段渐变、AI 单色派生；头比身体粗 12%（GameConfig.HeadRadiusMul）；
    ///   · 视口裁剪与 LOD 照搬原型：食物 70 外扩、道具 90 外扩、AI 蛇 1000 内画细节；
    ///   · 全部图元都进同一个 MeshPainter（1 个 draw call），临时数组一律成员复用、每帧不 new。
    /// </summary>
    public sealed class ArenaRenderer
    {
        private readonly SnakeSkin[] _skins = new SnakeSkin[GameConfig.Round.TotalPlayers];
        // 下面这一组缓冲全部按**细分后**的点数上限开（2 × 采样上限）：旧实现按采样上限开，
        // 于是长度超过 ~120 节的蛇在 SubdividePath 里被截断、只画前半身。见 PresConst.Snake.MaxSubdividedPoints。
        private readonly Vector2[] _pts = new Vector2[PresConst.Snake.MaxSubdividedPoints];
        /// <summary>折线重采样用的临时缓冲（Catmull-Rom 细分，消掉弯道外缘的多边形棱角）。</summary>
        private readonly Vector2[] _ptsSmooth = new Vector2[PresConst.Snake.MaxSubdividedPoints];
        private readonly float[] _tsSmooth = new float[PresConst.Snake.MaxSubdividedPoints];
        /// <summary>细分后的采样下标（与 _ts 同步；亮度脉冲按它取每节的 pulse，**不许和 _pts 脱节**）。</summary>
        private readonly int[] _idxSmooth = new int[PresConst.Snake.MaxSubdividedPoints];
        private readonly float[] _ts = new float[PresConst.Snake.MaxSubdividedPoints];
        private readonly Color32[] _cols = new Color32[PresConst.Snake.MaxSubdividedPoints];
        /// <summary>主体条带内部高光脊的逐点颜色（与 _cols 同一份网格，见 MeshPainter.StripGradRidge）。</summary>
        private readonly Color32[] _colsRidge = new Color32[PresConst.Snake.MaxSubdividedPoints];
        private readonly float[] _half = new float[PresConst.Snake.MaxSubdividedPoints];
        private readonly int[] _idx = new int[PresConst.Snake.MaxSubdividedPoints];
        private readonly Vector2[] _poly = new Vector2[12];
        /// <summary>食物绘制顺序缓冲（按 FoodEntry.Id 升序，复用，每帧 0 分配）。</summary>
        private readonly int[] _foodOrder = new int[PresConst.Food.DrawOrderCapacity];

        /// <summary>本帧画了几条蛇（调试 / 断言：视口裁剪确实生效）。</summary>
        public int DrawnSnakes { get; private set; }

        /// <summary>本帧画了几颗食物。</summary>
        public int DrawnFoods { get; private set; }

        /// <summary>本帧画了几个道具。</summary>
        public int DrawnPowerups { get; private set; }

        /// <summary>本帧蛇身顶点数（调试：验证顶点上限策略生效）。</summary>
        public int SnakePathPoints { get; private set; }

        /// <summary>开始新的一帧。</summary>
        public void BeginFrame()
        {
            DrawnSnakes = 0;
            DrawnFoods = 0;
            DrawnPowerups = 0;
            SnakePathPoints = 0;
        }

        /// <summary>
        /// 画世界内容（不含背景与墙、不含特效）：顺序照 main.js drawWorldView 2468-2495 行 ——
        /// 食物 → 蛇 → 道具（道具画在蛇之上，快被拾取时不会被身体挡住）。
        /// **双人分屏只画一次**：两块视口各有一个世界矩形，图元只要落在任意一块里就画。
        /// 为什么不按块各画一次：两块视口在两名玩家靠近时会重叠，同一颗食物画两遍会让 alpha 叠成两倍。
        /// </summary>
        public void DrawWorld(ArtPainter art, GameWorld world, Rect viewA, Rect viewB, float time)
        {
            if (world == null || art.Painter == null) return;
            gameWorld = world;
            DrawFoods(art, world, viewA, viewB, time);
            DrawSnakes(art, world, viewA, viewB, time);
            DrawPowerups(art, world, viewA, viewB, time);
        }

        /// <summary>单块视口版本（单人模式 / 结算以外的地方直接用）。</summary>
        public void DrawWorld(ArtPainter art, GameWorld world, Rect view, float time)
        {
            DrawWorld(art, world, view, view, time);
        }

        /// <summary>点是否落在两块视口之一里（外扩 margin）。</summary>
        private static bool InAnyView(float x, float y, float margin, Rect a, Rect b)
        {
            if (x >= a.xMin - margin && x <= a.xMax + margin && y >= a.yMin - margin && y <= a.yMax + margin) return true;
            return x >= b.xMin - margin && x <= b.xMax + margin && y >= b.yMin - margin && y <= b.yMax + margin;
        }

        /// <summary>到最近一块视口中心的距离平方（LOD 判定用）。</summary>
        private static float NearestViewDist2(float x, float y, Rect a, Rect b)
        {
            Vector2 p = new Vector2(x, y);
            float d0 = (p - a.center).sqrMagnitude;
            float d1 = (p - b.center).sqrMagnitude;
            return d0 < d1 ? d0 : d1;
        }

        // ------------------------------------------------------------------
        // 食物
        // ------------------------------------------------------------------

        /// <summary>
        /// 画食物。**绘制顺序必须稳定** —— 这是"角色死了之后掉的表情道具层级一直在刷新"的根因修法：
        /// 食物池用"尾元素填补"删除（<see cref="FoodField.CollectEaten"/> 吃掉一颗 / TrimFarthest 清一颗），
        /// 被吃到那颗的位置会被**数组最后一个元素**顶掉，于是整份数组的先后次序每帧都在变；
        /// 而这里的绘制顺序就是数组顺序 → 同一堆互相重叠的表情，谁盖谁一帧一个样（看上去就是在"刷层级"）。
        /// 改用 FoodEntry.Id（创建时单调递增，天然唯一）升序：
        ///   · 已有的相对次序永远不变，新食物一定排在最后（后出现＝画在最上面，符合直觉）；
        ///   · 排序走复用的下标缓冲 + 插入排序：真实数据"几乎已序"，插入排序在这种输入上接近 O(n)，
        ///     且不分配任何数组（食物每帧上百颗，LINQ / Array.Sort 里任何一次闭包分配都会被 60fps 放大）。
        /// </summary>
        private void DrawFoods(ArtPainter art, GameWorld world, Rect viewA, Rect viewB, float time)
        {
            IReadOnlyList<FoodEntry> foods = world.Foods;
            if (foods == null) return;

            int n = foods.Count;
            // 极端兜底（超过 1024 颗只可能是连续 15 次团灭）：宁可少画几颗，也绝不扩容 / 不改变已有次序
            if (n > _foodOrder.Length) n = _foodOrder.Length;
            SortFoodsById(foods, n);

            float m = PresConst.Food.CullMargin;
            float detail2 = PresConst.Food.DetailRange * PresConst.Food.DetailRange;
            for (int k = 0; k < n; k++)
            {
                FoodEntry f = foods[_foodOrder[k]];
                Vector3 w = SimSpace.ToWorld(new Vector2(f.X, f.Y));
                if (!InAnyView(w.x, w.y, m, viewA, viewB)) continue;

                bool detail = NearestViewDist2(w.x, w.y, viewA, viewB) < detail2;
                DrawnFoods++;
                DrawOneFood(art, f, new Vector2(w.x, w.y), detail, time);
            }
        }

        /// <summary>
        /// 把 [0, n) 的下标按 foods[i].Id 升序写进 _foodOrder（插入排序，稳定、零分配）。
        /// Id 是 FoodField 里 `_nextId++` 分配的，单调且不重复，所以这就是"创建顺序"。
        /// </summary>
        private void SortFoodsById(IReadOnlyList<FoodEntry> foods, int n)
        {
            for (int i = 0; i < n; i++) _foodOrder[i] = i;
            for (int i = 1; i < n; i++)
            {
                int cur = _foodOrder[i];
                int id = foods[cur].Id;
                int j = i - 1;
                while (j >= 0 && foods[_foodOrder[j]].Id > id)
                {
                    _foodOrder[j + 1] = _foodOrder[j];
                    j--;
                }
                _foodOrder[j + 1] = cur;
            }
        }

        /// <summary>
        /// 一颗食物：三层素材可替换 —— `food/orb`（球体，乘性着色）/ `food/face/&lt;face&gt;`（表情覆盖层，不着色）/
        /// `food/crown`（金果皇冠）。每一层各自回退到程序化绘制，混搭合法。
        /// </summary>
        private static void DrawOneFood(ArtPainter art, FoodEntry f, Vector2 worldPos, bool detail, float time)
        {
            MeshPainter p = art.Painter;
            Color color = PresColor.Hex(f.Color);
            float r = f.R <= 0f ? GameConfig.Food.Radius : f.R;

            float bob = Mathf.Sin(time * PresConst.Food.BobSpeed + f.Seed) * PresConst.Food.BobAmp;
            float beat = Mathf.Sin(time * PresConst.Food.BeatSpeed + f.Seed);
            float sx = 1f + beat * PresConst.Food.BeatAmp;
            float sy = 1f - beat * PresConst.Food.BeatAmp;

            Vector2 c = new Vector2(worldPos.x, worldPos.y + bob);
            string face = f.Big ? "wide" : f.Face;   // 金果固定瞪眼（GDD 6.3-III）

            // 注意：食物**不用素材层**（art.PushSprite）。
            // 素材层是独立的 MeshRenderer（renderQueue 3001+），永远画在主网格（3000）之上；
            // 一旦食物走素材层，一堆食物时"五官会浮在别人的球上面"，蛇身也会被食物盖住 ——
            // 真机表现就是"蛇死后掉的一堆表情五官层级不对"。原版是同一张 canvas 按顺序画，所以这里
            // 全部改回主网格里的程序化绘制，顺序与 render.js 一致：球 → 表情 → 皇冠。

            // ---- 1. 外发光（render.js 214-222 行）----
            if (detail)
            {
                float ga = f.Big ? PresConst.Food.GlowAlphaBig : PresConst.Food.GlowAlpha;
                p.DiscGrad(c, Vector2.zero, r * PresConst.Food.GlowRadius, 24,
                    PresColor.WithAlpha(color, ga), PresColor.WithAlpha(color, 0f));
            }

            // ---- 2. 深色描边（render.js 235 行）：用一圈略大的暗盘垫底近似 stroke ----
            // 段数 14 → 24（观感修订，见 PresConst.Food.DiscSegments）：半径 24 单位 ≈ 29px 时，
            // 14 段的弦长 12.9px 在 1080p 上是肉眼可辨的多边形；24 段降到 7.6px。
            p.Ellipse(c, r * sx * 1.06f, r * sy * 1.06f, 0f, PresConst.Food.DiscSegments, PresPalette.FoodOutline);

            // ---- 3. 果冻本体（render.js 225-232 行）：偏心高光 + 边缘压暗 ----
            Color32 inner = PresColor.Lighten(color, PresConst.Food.BodyLighten * 0.8f);
            Color32 outer = PresColor.Darken(color, PresConst.Food.BodyDarken);
            p.EllipseGrad(c, r * sx, r * sy, 0f,
                new Vector2(r * PresConst.Food.BodyGlowX, -r * PresConst.Food.BodyGlowY),
                PresConst.Food.DiscSegments, inner, outer);

            if (detail)
            {
                // ---- 顶部高光（render.js 241-244 行）----
                p.Ellipse(new Vector2(c.x + r * PresConst.Food.SpecX, c.y - r * PresConst.Food.SpecY),
                    r * PresConst.Food.SpecRX, r * PresConst.Food.SpecRY, 0.6f, 8, PresPalette.FoodSpec);
            }

            // ---- 4. 表情层 ----
            DrawFace(p, c, r, face, time + f.Seed, detail);

            // ---- 5. 皇冠层（只有金果有）----
            if (f.Big)
            {
                float swing = Mathf.Sin((time + f.Seed) * PresConst.Food.CrownSpeed) * PresConst.Food.CrownSwing;
                DrawCrown(p, c, r, time + f.Seed);
            }
        }

        /// <summary>金果皇冠：七点多边形 + 摇摆（render.js 251-264 行）。</summary>
        private static void DrawCrown(MeshPainter p, Vector2 c, float r, float t)
        {
            float swing = Mathf.Sin(t * PresConst.Food.CrownSpeed) * PresConst.Food.CrownSwing;
            float cos = Mathf.Cos(swing);
            float sin = Mathf.Sin(swing);
            Vector2 origin = new Vector2(c.x, c.y + r * PresConst.Food.CrownY);

            // 皇冠在原型里是"上宽下窄、三个尖"的形状，局部坐标 y 向上为正
            float[] lx = { -0.5f, -0.5f, -0.18f, 0f, 0.18f, 0.5f, 0.5f };
            float[] ly = { 0f, 0.42f, 0.14f, 0.56f, 0.14f, 0.42f, 0f };
            for (int i = 0; i < lx.Length; i++)
            {
                float x = lx[i] * r;
                float y = ly[i] * r;
                _polyScratch[i] = new Vector2(origin.x + x * cos - y * sin, origin.y + x * sin + y * cos);
            }
            p.Polygon(_polyScratch, lx.Length, PresPalette.Crown);
            p.Line(_polyScratch[0], _polyScratch[1], Mathf.Max(1f, r * 0.07f), PresPalette.CrownEdge);
            p.Line(_polyScratch[1], _polyScratch[2], Mathf.Max(1f, r * 0.07f), PresPalette.CrownEdge);
        }

        /// <summary>皇冠多边形的静态临时数组（杜绝每次绘制 new 一个数组）。</summary>
        private static readonly Vector2[] _polyScratch = new Vector2[8];

        /// <summary>食物表情：5 种脸（render.js drawFoodFace 282-369 行）。</summary>
        private static void DrawFace(MeshPainter p, Vector2 c, float r, string face, float t, bool detail)
        {
            float eyeY = -r * PresConst.Food.EyeY;
            float eyeX = r * PresConst.Food.EyeX;
            float eyeR = r * PresConst.Food.EyeR;
            float lw = Mathf.Max(1.1f, r * 0.09f);

            if (!detail)
            {
                // 远景：两个小点（render.js 270-276 行）
                p.Disc(new Vector2(c.x - eyeX * 0.88f, c.y + eyeY), eyeR * 0.64f, 6, PresColor.WithAlpha(PresPalette.FaceInk, 0.8f));
                p.Disc(new Vector2(c.x + eyeX * 0.88f, c.y + eyeY), eyeR * 0.64f, 6, PresColor.WithAlpha(PresPalette.FaceInk, 0.8f));
                return;
            }

            bool blinking = Mathf.Repeat(t * PresConst.Food.BlinkSpeed, PresConst.Food.BlinkPeriod) > PresConst.Food.BlinkPeriod - PresConst.Food.BlinkTail;

            bool leftOpen = !blinking;
            bool rightOpen = !blinking;
            if (face == "wink") rightOpen = false;
            if (face == "sleepy")
            {
                leftOpen = false;
                rightOpen = false;
            }

            DrawEye(p, new Vector2(c.x - eyeX, c.y + eyeY), eyeR, leftOpen, lw);
            DrawEye(p, new Vector2(c.x + eyeX, c.y + eyeY), eyeR, rightOpen, lw);

            float mouthY = c.y - r * PresConst.Food.MouthY;
            float wob = Mathf.Sin(t * PresConst.Food.MouthSpeed) * r * PresConst.Food.MouthWobble;

            if (face == "wide")
            {
                p.Ellipse(new Vector2(c.x, mouthY - wob * 0.5f), r * 0.34f, r * 0.26f, 0f, 10, PresPalette.FoodMouthDark);
                p.Ellipse(new Vector2(c.x, mouthY - r * 0.14f), r * 0.2f, r * 0.11f, 0f, 8, PresPalette.MouthPink);
            }
            else if (face == "tongue")
            {
                p.Arc(new Vector2(c.x, mouthY + r * 0.08f), r * 0.30f, lw, 0.15f * Mathf.PI, 0.85f * Mathf.PI, 6, PresPalette.FaceInk);
                p.Ellipse(new Vector2(c.x + wob * 2f, mouthY - r * 0.12f), r * 0.16f, r * 0.20f, 0f, 8, PresPalette.FoodTongue);
            }
            else if (face == "happy")
            {
                p.Arc(new Vector2(c.x, mouthY + r * 0.10f), r * 0.32f, lw, 0.12f * Mathf.PI, 0.88f * Mathf.PI, 6, PresPalette.FaceInk);
            }
            else if (face == "sleepy")
            {
                p.Arc(new Vector2(c.x, mouthY), r * 0.18f, lw, 0.15f * Mathf.PI, 0.85f * Mathf.PI, 5, PresPalette.FaceInk);
            }
            else
            {
                // 默认（含 wink）：一条小波浪嘴
                p.Arc(new Vector2(c.x, mouthY), r * 0.2f, lw, 0.1f * Mathf.PI, 0.9f * Mathf.PI, 5, PresPalette.FaceInk);
            }
        }

        private static void DrawEye(MeshPainter p, Vector2 c, float eyeR, bool open, float lw)
        {
            if (!open)
            {
                p.Arc(new Vector2(c.x, c.y - eyeR * 0.2f), eyeR * 0.78f, lw, Mathf.PI * (1f + 0.12f), Mathf.PI * 1.88f, 5, PresPalette.FaceInk);
                return;
            }
            p.Ellipse(c, eyeR * 0.92f, eyeR, 0f, 10, PresPalette.EyeWhite);
            p.Disc(new Vector2(c.x + eyeR * 0.12f, c.y - eyeR * 0.12f), eyeR * 0.55f, 8, PresPalette.FaceInk);
            p.Disc(new Vector2(c.x + eyeR * 0.3f, c.y + eyeR * 0.28f), eyeR * 0.2f, 5, PresColor.WithAlpha(Color.white, 0.95f));
        }

        // ------------------------------------------------------------------
        // 道具
        // ------------------------------------------------------------------

        private void DrawPowerups(ArtPainter art, GameWorld world, Rect viewA, Rect viewB, float time)
        {
            IReadOnlyList<PowerupEntry> items = world.Powerups;
            if (items == null) return;

            float m = PresConst.Powerup.CullMargin;
            for (int i = 0; i < items.Count; i++)
            {
                PowerupEntry pu = items[i];
                Vector3 w = SimSpace.ToWorld(new Vector2(pu.X, pu.Y));
                if (!InAnyView(w.x, w.y, m, viewA, viewB)) continue;

                DrawnPowerups++;
                DrawOnePowerup(art, pu, new Vector2(w.x, w.y), time);
            }
        }

        /// <summary>一个道具：外发光 + 旋转虚线光环 + 深色底盘 + 符号（render.js 376-457 行）。</summary>
        private static void DrawOnePowerup(ArtPainter art, PowerupEntry pu, Vector2 worldPos, float time)
        {
            MeshPainter p = art.Painter;
            Color color = PresColor.Hex(pu.Color);
            float r = pu.Radius <= 0f ? GameConfig.Powerups.Radius : pu.Radius;
            float bob = Mathf.Sin(time * PresConst.Powerup.BobSpeed + pu.Seed) * PresConst.Powerup.BobAmp;
            Vector2 c = new Vector2(worldPos.x, worldPos.y + bob);

            // 素材优先（底盘 / 图标分别可替换）。
            // 底盘乘一个暗色：烘焙盘平均色 (209,207,213) 偏亮，而程序化底盘是深色 #1B1030 + 白描边；
            // 0.32 让 ≈209 落到 ≈67（落在"底色 ↔ 描边"之间），既压住底盘又不把描边吃掉。
            if (art.PushSpriteSized(ArenaArt.Keys.PowerupPlate, c, 0f, r * 2f, 1f, PresPalette.BakedPlateTint))
            {
                art.PushSpriteSized(ArenaArt.Keys.Powerup(pu.Type), c, 0f, r * 2f, 1f, color);
                return;
            }

            // ---- 外发光 ----
            p.DiscGrad(c, Vector2.zero, r * PresConst.Powerup.GlowRadius, 16,
                PresColor.WithAlpha(color, PresConst.Powerup.GlowAlpha), PresColor.WithAlpha(color, 0f));

            // ---- 旋转虚线光环（render.js 393-402 行）----
            p.DashedRing(c, r * PresConst.Powerup.RingRadius, PresConst.Powerup.RingWidth,
                PresConst.Powerup.RingDashes, PresConst.Powerup.RingDuty,
                time * PresConst.Powerup.RingSpeed + pu.Seed, PresColor.WithAlpha(color, 0.8f));

            // ---- 深色底盘 + 白色描边 ----
            p.Disc(c, r, PresConst.Powerup.DiscSegments, PresPalette.PowerupPlate);
            p.Ring(c, r, Mathf.Max(1.6f, r * 0.1f), PresConst.Powerup.DiscSegments, PresPalette.PowerupStroke);

            if (pu.Type == PowerupType.Boost) DrawBolt(p, c, r, color);
            else DrawMagnet(p, c, r, color);
        }

        /// <summary>加速图标：闪电折角多边形（render.js 413-428 行）。</summary>
        private static void DrawBolt(MeshPainter p, Vector2 c, float r, Color color)
        {
            float[] lx = { -0.10f, 0.48f, 0.08f, 0.42f, -0.36f, -0.06f, -0.42f };
            float[] ly = { 0.78f, 0.78f, 0.06f, 0.06f, -0.82f, -0.12f, -0.12f };
            for (int i = 0; i < lx.Length; i++) _polyScratch[i] = new Vector2(c.x + lx[i] * r, c.y + ly[i] * r);
            p.Polygon(_polyScratch, lx.Length, color);
        }

        /// <summary>磁铁图标：马蹄（下半圆 + 两根红色极端，render.js 429-444 行）。</summary>
        private static void DrawMagnet(MeshPainter p, Vector2 c, float r, Color color)
        {
            float rad = r * 0.45f;
            p.Arc(new Vector2(c.x, c.y - r * 0.05f), rad, r * 0.42f, 0f, Mathf.PI, 10, color);
            p.Line(new Vector2(c.x + rad, c.y + r * 0.05f), new Vector2(c.x + rad, c.y + r * 0.52f), r * 0.42f, PresPalette.MagnetTip);
            p.Line(new Vector2(c.x - rad, c.y + r * 0.05f), new Vector2(c.x - rad, c.y + r * 0.52f), r * 0.42f, PresPalette.MagnetTip);
        }

        // ------------------------------------------------------------------
        // 蛇
        // ------------------------------------------------------------------

        private void DrawSnakes(ArtPainter art, GameWorld world, Rect viewA, Rect viewB, float time)
        {
            IReadOnlyList<ISnake> snakes = world.Snakes;
            if (snakes == null) return;

            for (int i = 0; i < snakes.Count; i++)
            {
                Snake snake = snakes[i] as Snake;
                if (snake == null || !snake.Alive || snake.Length < 2) continue;

                SnakeSkin skin = SkinFor(snake, world);

                int count = SnakePath.BuildRenderPoints(snake, _pts, _ts, _idx);
                count = SubdividePath(count);
                if (count < 2) continue;

                // 视口裁剪：拿采样点当包围盒（8 条蛇 × 120 点，比逐节扫便宜得多）
                if (!CrossesAnyView(_pts, count, viewA, viewB, snake.Radius)) continue;

                bool player = snake.IsPlayer;
                Vector2 headWorld = SimSpace.ToWorld(snake.Head);
                bool detail = player || NearestViewDist2(headWorld.x, headWorld.y, viewA, viewB) < 1000f * 1000f;

                DrawnSnakes++;
                SnakePathPoints += count;

                DrawSnakeBody(art, snake, skin, count, detail, time);
            }
        }

        /// <summary>
        /// 把采样折线细分一次（Catmull-Rom 取中点），消掉弯道外缘的多边形棱角。
        /// 蛇身本来是"每 2 节一个采样点"的折线，半径小、间距 18 时弯道会明显看到一条条弦；
        /// 细分后顶点数翻倍，轮廓接近原版 canvas 的二次曲线。
        /// 会就地把结果写回 _pts/_ts/_idx 并返回新点数（受 MaxSubdividedPoints 限制）。
        /// **中点公式**：均匀 Catmull-Rom 在 t = 0.5 处是 0.5(p1+p2) + 0.0625((p2-p0) - (p3-p1))
        /// （等价于"控制点 c1 = p1+(p2-p0)/6、c2 = p2-(p3-p1)/6 的三次贝塞尔取中点"）。
        /// 旧代码写的是 0.125，等于把切线项放大一倍 —— 高曲率段会过冲，拐弯处出现细小的波纹；已改回 0.0625。
        /// </summary>
        private int SubdividePath(int count)
        {
            if (count < 2) return count;
            int max = PresConst.Snake.MaxSubdividedPoints;
            int outCount = 0;
            for (int i = 0; i < count - 1; i++)
            {
                Vector2 p0 = _pts[i > 0 ? i - 1 : i];
                Vector2 p1 = _pts[i];
                Vector2 p2 = _pts[i + 1];
                Vector2 p3 = _pts[i + 2 < count ? i + 2 : i + 1];

                if (outCount >= max) break;
                _ptsSmooth[outCount] = p1;
                _tsSmooth[outCount] = _ts[i];
                _idxSmooth[outCount] = _idx[i];
                outCount++;

                if (outCount >= max) break;
                Vector2 mid = (p1 + p2) * 0.5f
                    + ((p2 - p0) - (p3 - p1)) * 0.0625f;
                _ptsSmooth[outCount] = mid;
                _tsSmooth[outCount] = (_ts[i] + _ts[i + 1]) * 0.5f;
                // 采样下标同样取中点：脉冲按节存放，落在两节中间时取靠近的那一节即可
                _idxSmooth[outCount] = (_idx[i] + _idx[i + 1]) / 2;
                outCount++;
            }
            if (outCount < max)
            {
                _ptsSmooth[outCount] = _pts[count - 1];
                _tsSmooth[outCount] = _ts[count - 1];
                _idxSmooth[outCount] = _idx[count - 1];
                outCount++;
            }

            for (int i = 0; i < outCount; i++)
            {
                _pts[i] = _ptsSmooth[i];
                _ts[i] = _tsSmooth[i];
                _idx[i] = _idxSmooth[i];
            }
            return outCount;
        }

        /// <summary>
        /// 一条蛇的身体：光晕 / 描边 / 主体（内部高光脊与亮度脉冲都烘在主体里）/ 头 / 状态环
        /// （render.js 468-724 行）。**沿长度的明暗过渡一律走顶点色插值**，
        /// 不再有"逐点画圆盘"或"再叠一条半透明条带"——那两者都会在真机上变成一节一节的横向色带。
        /// </summary>
        private void DrawSnakeBody(ArtPainter art, Snake snake, SnakeSkin skin, int count, bool detail, float time)
        {
            MeshPainter p = art.Painter;
            float r = snake.Radius;

            // ---- 逐点宽度与颜色：四段渐变 + 亮度脉冲 + 内部高光脊，**全部烘进顶点** ----
            // 亮度脉冲以前是"每个采样点画一个半透明白圆盘"，那是真机上"蛇身一节一节色带"的主因：
            //   · 圆盘半径随 pulse 逐点跳变（0.55R…1.05R），10 段的多边形在 1R 半径下棱角直接可辨；
            //   · 圆盘互相重叠，alpha 逐个相加（0.22 → 0.40 → …）→ 覆盖区一片一片地更白，边界就是横向台阶；
            //   · 细分之后点数翻倍，而 _idx（节下标）没跟着细分 → 脉冲取到错节，台阶更乱（旧代码的真 bug）。
            // 现在 pulse 只改**顶点色**（往白提亮）和**半宽**（鼓 5%），沿长度是连续插值，零叠层、零多边形边。
            for (int i = 0; i < count; i++)
            {
                float pulse = snake.GetPulse(_idx[i]);
                if (pulse < 0f) pulse = 0f;

                Color32 body = skin.Body.Eval(_ts[i]);
                float tint = pulse * PresConst.Snake.PulseTint;
                if (tint > PresConst.Snake.PulseTint) tint = PresConst.Snake.PulseTint;
                if (tint > 0.004f) body = PresColor.Mix(body, PresPalette.PulseFlash, tint);

                _cols[i] = body;
                // 高光脊的颜色由**这一节的主体色**派生，所以脉冲经过时高光跟着一起亮，不会分成两块
                _colsRidge[i] = PresColor.Mix(body, Color.white, PresConst.Snake.HighlightAlpha);

                float swell = pulse > 1f ? 1f : pulse;
                _half[i] = r * (1f + swell * PresConst.Snake.PulseSwell);
            }

            // ---- 1. 外层光晕（只有细节档才画，AI 远处省掉）----
            if (detail)
            {
                { float gr = r + PresConst.Snake.GlowExtra * 0.5f; Color32 gc = PresColor.WithAlpha(skin.Main, PresConst.Snake.GlowAlpha); p.Strip(_pts, count, gr, gc); p.Disc(_pts[count - 1], gr, PresConst.Snake.CapSegments, gc); }
            }

            // ---- 2. 深色描边（卡通硬边）----
            // 条带本身是四边形，头尾不会自己收圆；原版是 canvas stroke + lineCap:round，
            // 必须补两个圆盘，否则两端是方角（真机上能看到"深色方框"套住蛇身）。
            float outlineR = r + PresConst.Snake.OutlineExtra * 0.5f;
            p.Strip(_pts, count, outlineR, PresPalette.SnakeOutline);
            p.Disc(_pts[count - 1], outlineR, PresConst.Snake.CapSegments, PresPalette.SnakeOutline);

            // ---- 3. 身体主体 + 内部高光（同一个不透明条带里一次画完）----
            // 高光以前是"再画一条 22% 白的半透明条带"：
            //   · 条带的每个四边形是独立三角形，拐弯处互相重叠 → alpha 叠成 44%，沿身体出现一片片亮格；
            //   · 整条带还被平移了 0.36R（屏幕 y），弯道处几何会整体滑出身体轮廓。
            // 现在把高光脊烘进主体条带的横截面（MeshPainter.StripGradRidge）：
            // 不透明条带自身重叠不叠色；脊心按法线的"朝上分量"缩放 = 原型的屏幕 y 平移在横截面上的投影，
            // 水平段与原型同一个位置区间（0.06R…0.66R），竖直段自动落回正中。
            // 脊宽仍是 0.6R，但填的是"以脊心为峰、两侧线性落回主体色"的渐变（原型的硬边在这里被磨掉）。
            p.StripGradRidge(_pts, count, _half, _cols, _colsRidge,
                PresConst.Snake.HighlightOffset, PresConst.Snake.HighlightWidth);
            // 圆头圆尾（原型 lineCap = round）：尾盖取最后一个顶点的颜色，脉冲走到尾巴时不留色缝
            p.Disc(_pts[count - 1], r * 0.98f, PresConst.Snake.CapSegments, _cols[count - 1]);

            // ---- 4. 增益：磁铁范围环 / 加速呼吸光晕（render.js 664-703 行）----
            float magnetLeft = snake.BuffLeft(PowerupType.Magnet);
            if (magnetLeft > 0f)
            {
                Vector2 head = SimSpace.ToWorld(snake.Head);
                p.DashedRing(head, GameConfig.Powerups.Magnet.Radius, PresConst.Snake.MagnetRingWidth,
                    24, 0.5f, -time * 17f, PresColor.WithAlpha(PresColor.Hex(GameConfig.Powerups.Magnet.Color), 0.3f));
            }
            float boostLeft = snake.BuffLeft(PowerupType.Boost);
            if (boostLeft > 0f)
            {
                float a = PresConst.Snake.BoostGlowAlpha + PresConst.Snake.BoostGlowPulse * Mathf.Sin(time * 9f);
                p.Strip(_pts, count, r + PresConst.Snake.BoostGlowExtra * 0.5f,
                    PresColor.WithAlpha(PresColor.Hex(GameConfig.Powerups.Boost.Color), a));
            }

            // ---- 5. 头的参数（程序化四层 / 皮肤头像共用同一套中心·朝向·半径）----
            Vector2 headWorld = SimSpace.ToWorld(snake.Head);
            Vector2 look = LookDirection(snake, gameWorld);
            Heads.Params hp = default(Heads.Params);
            hp.Center = headWorld;
            hp.HeadingRad = snake.Heading;
            hp.Radius = GameConfig.SnakeHeadRadius(snake.Length);
            hp.BaseColor = skin.HeadColor;
            hp.Accent = skin.Main;
            hp.Detail = detail;
            hp.Time = time;
            hp.Open = Mathf.Clamp01(snake.GetPulse(0) * 1.1f);
            hp.LookDirWorld = look;
            hp.Mistake = !snake.IsPlayer && MistakeOf(snake.Id);
            hp.Frozen = snake.IsPlayer && snake.Frozen;
            hp.IsPlayer = snake.IsPlayer;
            hp.ColorIndex = skin.ColorIndex;   // 彩色头底用"世界层分配的颜色索引"，不是渲染序号

            // ---- 5a. 画头：有角色皮肤就整张头像覆盖，否则走程序化四层 ----
            // styleKey 传 null = 走程序化头（原版 heads.js 就是纯 canvas 程序化绘制，9 款头型全在程序化路径里）。
            // 皮肤头像是一张"整头"图（眼睛 / 嘴 / 信子 / 头巾都烘进去了），画出来就不要再叠四层，
            // 否则两张脸会互相错位。取不到图（没烘焙 / 贴图槽满）时**回落程序化头**，绝不出现"无头蛇"。
            bool skinDrawn = false;
            if (!string.IsNullOrEmpty(snake.SkinId))
            {
                // 世界尺寸 2.6 × headRadius（PresConst.Snake.SkinHeadSizeMul）：按"头部内容约占画布 82%"的口径，
                // 2.6r × 0.82 ≈ 2.13r，与程序化头的 2r 对齐。实测各角色 alpha 内容占画布 0.75~0.93（宽椭圆脸，上下偏扁），
                // 所以有个别角色会比程序化头略大或略扁 —— 真机验收时重点看这一项（要统一可改成按 headFrac 归一化）。
                // 旋转 = -heading：贴图脸朝 +x，世界 y 轴向上（与 Heads 内部 rot = -HeadingRad 同一口径）。
                skinDrawn = art.PushSpriteSized(ArenaArt.Keys.Skin(snake.SkinId), headWorld, -snake.Heading,
                    PresConst.Snake.SkinHeadSizeMul * hp.Radius, 1f, Color.white);
            }
            if (skinDrawn)
            {
                // 状态叠加层（走神问号 / 静止保护环）不属于造型层，皮肤头也要画；位置仍按头心 / 头顶算。
                Heads.DrawOverhead(art, hp);
            }
            else
            {
                Heads.Draw(art, hp, null);
            }

            // ---- 6. 无敌虚线环（render.js 597-609 行）----
            if (snake.Immune && !snake.Frozen)
            {
                p.DashedRing(headWorld, hp.Radius * PresConst.Snake.ImmuneRing, Mathf.Max(1.6f, r * 0.14f),
                    12, 0.5f, -time * 25f, PresPalette.ImmuneRing);
            }
        }

        /// <summary>当前帧的 GameWorld（DrawWorld 里赋值，供 LookDirection / 走神标记用）。</summary>
        private GameWorld gameWorld;

        /// <summary>视口裁剪：包围盒 + 半径外扩（render.js snakeVisible），两块视口任一命中即可。</summary>
        private static bool CrossesAnyView(Vector2[] pts, int count, Rect a, Rect b, float radius)
        {
            float minX = float.MaxValue;
            float maxX = float.MinValue;
            float minY = float.MaxValue;
            float maxY = float.MinValue;
            for (int i = 0; i < count; i++)
            {
                Vector2 v = pts[i];
                if (v.x < minX) minX = v.x;
                if (v.x > maxX) maxX = v.x;
                if (v.y < minY) minY = v.y;
                if (v.y > maxY) maxY = v.y;
            }
            float m = radius + 60f;
            return Overlaps(minX - m, maxX + m, minY - m, maxY + m, a)
                || Overlaps(minX - m, maxX + m, minY - m, maxY + m, b);
        }

        private static bool Overlaps(float minX, float maxX, float minY, float maxY, Rect view)
        {
            return !(maxX < view.xMin || minX > view.xMax || maxY < view.yMin || minY > view.yMax);
        }

        /// <summary>
        /// 眼睛看向最近的食物（纯表现；WORLD_NOTES §4 偏差 8：原型 lookAt 半径 520，世界层不做）。
        /// 找不到就朝正前方。195 颗食物 × 8 条蛇的距离比较，一帧 1560 次，可忽略。
        /// </summary>
        private Vector2 LookDirection(Snake snake, GameWorld world)
        {
            Vector2 head = snake.Head;
            float best = PresConst.Snake.LookAtRange;
            float bestD2 = best * best;
            bool found = false;
            Vector2 target = head;

            if (world != null)
            {
                IReadOnlyList<FoodEntry> foods = world.Foods;
                if (foods != null)
                {
                    for (int i = 0; i < foods.Count; i++)
                    {
                        FoodEntry f = foods[i];
                        float dx = f.X - head.x;
                        float dy = f.Y - head.y;
                        float d2 = dx * dx + dy * dy;
                        if (d2 >= bestD2) continue;
                        bestD2 = d2;
                        target = new Vector2(f.X, f.Y);
                        found = true;
                    }
                }
            }

            Vector2 dir;
            if (found)
            {
                dir = new Vector2(target.x - head.x, target.y - head.y);
            }
            else
            {
                dir = SimSpace.Dir(snake.Heading);
            }
            float len = Mathf.Sqrt(dir.x * dir.x + dir.y * dir.y);
            if (len < 1e-4f) return new Vector2(1f, 0f);
            // 模拟方向 → 世界方向（翻 y）
            return new Vector2(dir.x / len, -dir.y / len);
        }

        private bool MistakeOf(int snakeId)
        {
            if (gameWorld == null) return false;
            return gameWorld.Roster.MistakeOf(snakeId);
        }

        /// <summary>
        /// 取（或重建）一条蛇的配色缓存：颜色字符串 / 角色皮肤变了才重新解析。
        /// 有皮肤时（SkinId 非空）：
        ///   · 主色 Main 与身体渐变都改用角色主色（<see cref="SkinCatalog.BodyColorAt"/>）——
        ///     否则身体还是原来的绿 / 蓝，配一颗橙色蛇头会像"两个角色拼起来"；
        ///     玩家的四段渐变在有皮肤时也让位给单色派生（皮肤角色的辨识度来自头，身体跟着主色走）。
        ///   · HeadColor 只在"皮肤贴图缺失 → 回落程序化头"时才会被用到，取主色提亮，与 AI 头同口径。
        ///   · ColorIndex 置 -1：皮肤头是整张图，不再走彩色头底。
        /// 没有皮肤时上述字段与加皮肤之前完全一致（玩家四段渐变 / AI 单色派生 / 彩色头底）。
        /// </summary>
        private SnakeSkin SkinFor(Snake snake, GameWorld world)
        {
            int id = snake.Id;
            string hex = world.ColorOf(id);
            string skinId = snake.SkinId;
            int slot = id >= 0 && id < _skins.Length ? id : 0;

            SnakeSkin cached = _skins[slot];
            if (cached.Key != null && ReferenceEquals(cached.Key, hex) && cached.SkinKey == skinId) return cached;

            cached = SnakeSkin.Build(snake.IsPlayer, snake.PlayerIndex, PresColor.Hex(hex), hex, false);
            cached.Key = hex;
            cached.SkinKey = skinId;

            if (!string.IsNullOrEmpty(skinId))
            {
                int skinIndex = SkinCatalog.IndexOf(skinId);
                if (skinIndex >= 0)
                {
                    Color main = SkinCatalog.BodyColorAt(skinIndex);
                    cached.Main = main;
                    cached.Body = ColorRamp.Ai(main);
                    cached.HeadColor = PresColor.Lighten(main, PresConst.Snake.HeadLighten);
                    cached.ColorIndex = -1;
                }
            }
            _skins[slot] = cached;
            return cached;
        }
    }
}
