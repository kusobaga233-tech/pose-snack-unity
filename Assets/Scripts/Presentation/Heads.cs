using UnityEngine;
using PoseSnake.Config;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 蛇头绘制：**固定三层结构** + 状态叠加层（Overhead 不算造型层）。
    /// 玩法职责：
    ///   · 三层 = <see cref="Layer.Base"/>（头底：轮廓与明暗）、<see cref="Layer.Eyes"/>（眼球 / 瞳孔，可独立朝最近食物）、
    ///     <see cref="Layer.Mouth"/>（嘴 / 牙 / 胡须）；
    ///     不同造型**只替换各层的内容**，层结构与绑定关系完全复用（GDD 6.3-II / 用户拍板的层规范：原四层，Neck 已删）；
    ///   · 每层独立走 <see cref="ArenaArt"/> 取烘焙素材（`head/&lt;style&gt;/{base|eyes|mouth}`），
    ///     **取不到就只回退这一层**的程序化绘制 —— "base 用图、eyes 仍程序化"这种混搭是合法状态；
    ///   · 三层共享同一个头部变换（中心 / 朝向 / 半径），只有 Eyes 额外带"看向食物"的局部变换；
    ///     重生、体型加粗（GameConfig.SnakeHeadRadius = 身体半径 ×1.12 × 体型）、复活无敌环都不改层对齐；
    ///   · tint：头底默认按蛇主色乘性着色，Eyes / Mouth 默认保持素材原色，可用静态开关逐层打开；
    ///   · 状态叠加层（走神问号 / 静止保护环）单独在 <see cref="DrawOverhead"/>，不参与三层。
    /// 坐标：全部在世界坐标里画（y 向上）；局部坐标 lx = 朝前、ly = 侧向，由 <see cref="Frame"/> 换算。
    /// </summary>
    /// <remarks>
    /// **Neck（颈部/遮缝段）层已按用户要求整体删除**（"局内蛇脖子增加的资源删掉，没看出作用又难看"）：
    /// 不再绘制、不再请求 `head/&lt;style&gt;/neck` 素材 key，<see cref="DrawOrder"/> 里也没有它了。
    /// 素材文件本身（`Assets/Resources/Baked/neck_*.png`）保留不动，只是没有任何代码再引用；
    /// `BakedArt.AllKeys()` 里仍会预载这几张 neck 图 —— 那是启动时的一次性 Texture2D 加载，
    /// **无害**（不再有 draw 调用），等后续统一清理 `ArenaArt.Keys.HeadNeck` 时再一起摘掉。
    /// </remarks>
    public static class Heads
    {
        /// <summary>
        /// 头部的三个造型层。枚举顺序 = 用户定义的层序（Base → Eyes → Mouth）；
        /// **绘制顺序**见 <see cref="DrawOrder"/>：Base 最先画（头底），再眼睛，最后嘴。
        /// </summary>
        public enum Layer
        {
            /// <summary>头底：决定轮廓（圆 / 方 / 六边形…）与明暗，是唯一默认被乘性着色的层。</summary>
            Base = 0,

            /// <summary>眼睛层：眼球 + 瞳孔，可绕自身中心朝最近食物偏转，不影响其它两层。</summary>
            Eyes = 1,

            /// <summary>嘴部：嘴 / 牙 / 胡须 / 舌头（各造型差异最大的层）。</summary>
            Mouth = 2
        }

        /// <summary>实际绘制顺序（头底在最下面，其次眼睛，最后嘴）。</summary>
        public static readonly Layer[] DrawOrder = { Layer.Base, Layer.Eyes, Layer.Mouth };

        // ---- tint 开关（默认：只有头底着色）----

        /// <summary>头底是否按蛇主色乘性着色（烘焙图请出白 / 中性色）。</summary>
        public static bool TintBase = true;

        /// <summary>眼睛层是否也乘主色（默认否：保持烘焙原色）。</summary>
        public static bool TintEyes;

        /// <summary>嘴部是否也乘主色（默认否）。</summary>
        public static bool TintMouth;

        /// <summary>9 款 NPC 造型 key（顺序与 GameConfig.Ai.HeadStyle.Pool 一致）。</summary>
        public static readonly string[] StyleKeys =
        {
            "googly", "bucktooth", "moustache", "shocked", "glitch", "lowpoly", "pixel", "neon", "block"
        };

        // ------------------------------------------------------------------
        // 层的 key / tint / 是否已有素材
        // ------------------------------------------------------------------

        /// <summary>某一层的素材 key（styleKey 为空 = 玩家）。Neck 层已删除，这里没有它的分支。</summary>
        public static string KeyFor(string styleKey, Layer layer)
        {
            switch (layer)
            {
                case Layer.Eyes: return ArenaArt.Keys.HeadEyes(styleKey);
                case Layer.Mouth: return ArenaArt.Keys.HeadMouth(styleKey);
                default: return ArenaArt.Keys.HeadBase(styleKey);
            }
        }

        /// <summary>这一层是否已经有烘焙素材（逐层回退的判定；不建资源）。</summary>
        public static bool HasLayerArt(string styleKey, Layer layer)
        {
            return ArenaArt.Has(KeyFor(styleKey, layer));
        }

        /// <summary>这一层该用的 tint：头底默认乘主色，其它层默认白色（= 原色）。</summary>
        public static Color TintFor(Layer layer, Color baseColor)
        {
            switch (layer)
            {
                case Layer.Eyes: return TintEyes ? baseColor : Color.white;
                case Layer.Mouth: return TintMouth ? baseColor : Color.white;
                default: return TintBase ? baseColor : Color.white;
            }
        }

        /// <summary>头底层最终用哪种素材（决定要不要乘色）。</summary>
        public enum BaseArt
        {
            /// <summary>没有素材 → 走程序化头底。</summary>
            None = 0,

            /// <summary>按颜色烘焙的头底：已经是最终色，**不再乘色**。</summary>
            Colored = 1,

            /// <summary>白 / 中性色备用头底：按主色乘性着色。</summary>
            White = 2
        }

        /// <summary>
        /// 头底的素材优先级：**彩色底 → 白底 + tint → 程序化**。
        /// 玩家头（styleKey 为空 / colorIndex &lt; 0）不参与"彩色底"，但白底备用图仍然可用。
        /// </summary>
        public static BaseArt BaseArtKind(string styleKey, int colorIndex)
        {
            if (colorIndex >= 0 && ArenaArt.Has(ArenaArt.Keys.HeadBaseColored(styleKey, colorIndex)))
            {
                return BaseArt.Colored;
            }
            if (ArenaArt.Has(ArenaArt.Keys.HeadBase(styleKey))) return BaseArt.White;
            return BaseArt.None;
        }

        /// <summary>头底的 tint：彩色底 / 无素材都不乘色；只有白底备用图才按主色乘（受 <see cref="TintBase"/> 控制）。</summary>
        public static Color BaseTintFor(BaseArt kind, Color baseColor)
        {
            if (kind == BaseArt.White) return TintFor(Layer.Base, baseColor);
            return Color.white;
        }

        /// <summary>
        /// "同款共用"的造型：googly / bucktooth / moustache / shocked 四款是同一个圆头轮廓，
        /// 烘焙侧只出一套彩色底，于是这四款在同一颜色索引下读到同一张贴图。
        /// 其它造型返回自己（玩家返回 "player"）。
        /// </summary>
        public static string SharedBaseStyle(string styleKey)
        {
            string style = ArenaArt.Keys.StyleOf(styleKey);
            if (style == "googly" || style == "bucktooth" || style == "moustache" || style == "shocked") return "googly";
            return style;
        }

        // ------------------------------------------------------------------
        // 入口
        // ------------------------------------------------------------------

        // Last-resort, atomic all-mesh face. Never mix a sprite base (queue 3001+) with mesh pupils (3000).
        internal static void DrawProcedural(ArtPainter art, Params prm, string styleKey)
        {
            if (art.Painter == null) return;
            Frame f = new Frame(prm.Center, prm.HeadingRad);
            BaseProcedural(art.Painter, prm, f, styleKey);
            EyesProcedural(art.Painter, prm, f, styleKey, LookLocal(prm, f));
            MouthProcedural(art.Painter, prm, f, styleKey);
        }

        /// <summary>画一整颗头：三层按 <see cref="DrawOrder"/> 叠加，最后画状态叠加层。</summary>
        public static void Draw(ArtPainter art, Params prm, string styleKey)
        {
            for (int i = 0; i < DrawOrder.Length; i++) DrawLayer(art, prm, styleKey, DrawOrder[i]);
            DrawOverhead(art, prm);
        }

        /// <summary>
        /// 画单独一层：先问素材（有就画素材并返回），没有就回退**这一层**的程序化绘制。
        /// 三层共用同一个 <see cref="Params"/>（中心 / 朝向 / 半径 / 颜色），所以层与层天然对齐。
        /// </summary>
        public static void DrawLayer(ArtPainter art, Params prm, string styleKey, Layer layer)
        {
            MeshPainter p = art.Painter;
            if (p == null) return;

            Frame f = new Frame(prm.Center, prm.HeadingRad);
            Vector2 look = LookLocal(prm, f);

            // Eyes 层带"看向食物"的局部微位移（烘焙覆盖层用）；其它两层严格共享头部变换。
            Vector2 center = prm.Center;
            if (layer == Layer.Eyes)
            {
                float r = prm.Radius;
                center = new Vector2(
                    center.x + prm.LookDirWorld.x * r * 0.116f,
                    center.y + prm.LookDirWorld.y * r * 0.116f);
            }

            float worldSize = prm.Radius * 2f;
            float rot = -prm.HeadingRad;

            if (layer == Layer.Base)
            {
                // 头底三层优先级：按颜色烘焙的底（不乘色）→ 白底 + tint → 程序化
                BaseArt kind = BaseArtKind(styleKey, prm.ColorIndex);
                if (kind != BaseArt.None)
                {
                    string key = kind == BaseArt.Colored
                        ? ArenaArt.Keys.HeadBaseColored(styleKey, prm.ColorIndex)
                        : ArenaArt.Keys.HeadBase(styleKey);
                    if (art.PushSpriteSized(key, center, rot, worldSize, 1f, BaseTintFor(kind, prm.BaseColor))) return;
                }
                BaseProcedural(p, prm, f, styleKey);
                return;
            }

            if (art.PushSpriteSized(KeyFor(styleKey, layer), center, rot, worldSize, 1f,
                    TintFor(layer, prm.BaseColor)))
            {
                return;
            }

            switch (layer)
            {
                case Layer.Eyes:
                    EyesProcedural(p, prm, f, styleKey, look);
                    break;
                default:
                    // 原版 render.js 画 AI 头时**永远画嘴**（Detail 只是远处降级用），
                    // 这里曾被 Detail 门禁挡掉，导致小尺寸 AI 只剩下眼睛没有嘴。
                    MouthProcedural(p, prm, f, styleKey);
                    break;
            }
        }

        /// <summary>
        /// 状态叠加层：走神问号 / 静止保护环（**不属于三层造型**，不参与素材替换）。
        /// </summary>
        public static void DrawOverhead(ArtPainter art, Params prm)
        {
            Frame f = new Frame(prm.Center, prm.HeadingRad);
            MeshPainter p = art.Painter;
            if (p == null) return;
            float r = prm.Radius;

            if (prm.Mistake && !prm.Frozen && prm.Detail)
            {
                float bob = Mathf.Sin(prm.Time * 8.3f) * 3f;
                Vector2 c = f.P(r * 1.5f, r * 2.1f);
                c.y -= bob;
                p.Disc(c, Mathf.Max(8f, r * 0.5f), 10, PresPalette.MistakeBubble);
                // "?"：一段圆弧 + 一个点（真文字由 M6 的 UI 层负责，这里只是世界里的造型）
                float qr = r * 0.26f;
                p.Arc(new Vector2(c.x, c.y + r * 0.12f), qr, Mathf.Max(1.2f, r * 0.09f),
                    -0.35f * Mathf.PI, 0.75f * Mathf.PI, 8, PresPalette.MistakeMark);
                p.Disc(new Vector2(c.x, c.y - r * 0.30f), Mathf.Max(1.1f, r * 0.07f), 5, PresPalette.MistakeMark);
            }

            if (prm.Frozen)
            {
                float breath = Mathf.Sin(prm.Time * 7f) * PresConst.Snake.FrozenRingBreath;
                p.DashedRing(prm.Center, r * PresConst.Snake.FrozenRing + breath, Mathf.Max(2f, r * 0.12f),
                    12, 0.55f, prm.Time * 1.5f, PresPalette.FrozenRing);
            }
        }

        // ------------------------------------------------------------------
        // 数据
        // ------------------------------------------------------------------

        /// <summary>一次绘制的输入（值类型，零分配）。三层共用同一份。</summary>
        public struct Params
        {
            /// <summary>蛇头中心（世界坐标）。</summary>
            public Vector2 Center;

            /// <summary>模拟朝向（弧度，y 向下口径，直接用 ISnake.Heading）。</summary>
            public float HeadingRad;

            /// <summary>蛇头半径（世界单位）= GameConfig.SnakeHeadRadius(节数) = 身体半径 × 1.12 × 体型。</summary>
            public float Radius;

            /// <summary>头底色（头底层的 tint；也用于程序化头底 / 眼睛高光）。</summary>
            public Color BaseColor;

            /// <summary>细节色（主色；胡子 / 板牙的深色从它派生）。</summary>
            public Color Accent;

            /// <summary>是否画细节（远处的 AI 只画轮廓 + 眼睛）。</summary>
            public bool Detail;

            /// <summary>累计时间（秒，用于吐信 / 眨眼 / 晃动）。</summary>
            public float Time;

            /// <summary>张嘴程度 0~1（吃到东西时的亮度脉冲驱动）。</summary>
            public float Open;

            /// <summary>眼睛要看的朝向（世界坐标单位向量）；zero 表示"看前方"。</summary>
            public Vector2 LookDirWorld;

            /// <summary>本帧是否在走神（头顶问号，只给 AI 画）。</summary>
            public bool Mistake;

            /// <summary>是否处于静止保护期（画一个"待命"环）。</summary>
            public bool Frozen;

            /// <summary>是否真人（真人走原版头）。</summary>
            public bool IsPlayer;

            /// <summary>
            /// AI 颜色索引 0..7（= `GameConfig.Palette.AiColors` 下标 = game.js 的 `AI_COLORS` 下标）。
            /// 必须来自 `RosterEntry.Color`，**不能是渲染序号**；玩家 / 未知色传 -1。
            /// </summary>
            public int ColorIndex;
        }

        /// <summary>
        /// 局部坐标换算器：把"朝前 lx / 侧向 ly"换到世界坐标。
        /// 推导：模拟方向 (cosθ, sinθ) 翻 y 之后是 (cosθ, -sinθ)；
        /// 侧向 (0,1) 翻 y 之后是 (-sinθ, -cosθ)。全文件只有这一处做方向换算。
        /// </summary>
        public struct Frame
        {
            public Vector2 C;
            public float Cos;
            public float Sin;

            public Frame(Vector2 centerWorld, float headingRad)
            {
                C = centerWorld;
                Cos = Mathf.Cos(headingRad);
                Sin = Mathf.Sin(headingRad);
            }

            /// <summary>局部（前, 侧）→ 世界点。</summary>
            public Vector2 P(float lx, float ly)
            {
                return new Vector2(C.x + lx * Cos - ly * Sin, C.y - lx * Sin - ly * Cos);
            }

            /// <summary>局部（前, 侧）方向 → 世界方向（未归一化）。</summary>
            public Vector2 Dir(float lx, float ly)
            {
                return new Vector2(lx * Cos - ly * Sin, -lx * Sin - ly * Cos);
            }
        }

        // ------------------------------------------------------------------
        // 头缘羽化（人工抗锯齿）—— 程序化头的边缘唯一缺的那一层
        // ------------------------------------------------------------------

        /// <summary>
        /// 头缘过渡带宽度（世界单位）。1080p 单人档 1 世界单位 ≈ 0.978 px（视口短边 900 世界单位、
        /// 战场带 1080−200 = 880 px），所以 1.1 ≈ **1.08 px**：正好补上 GPU 没有 MSAA 时缺的那一个
        /// 过渡像素（与 <see cref="PresConst.Snake.EdgeFeatherPx"/> 的 1px 口径同源）。
        /// 过渡带以轮廓线为中心（内缘 r−0.55 / 外缘 r+0.55），50% 覆盖线仍落在 r 上
        /// ⇒ **头的视觉半径不变**，与判定半径（GameConfig.SnakeHeadRadius）继续对齐。
        /// </summary>
        private const float EdgeFeather = 1.1f;

        /// <summary>
        /// 过渡带的半宽 = 羽化环内缘相对轮廓线的内缩量。**实心填充必须按这个值缩进**
        /// （画到 r−EdgeHalf），否则不透明的头底会盖住羽化环的内半边，
        /// 只剩 0.54px 露在外面 ⇒ 约一半的方向仍然找不到过渡像素，等于没修。
        /// </summary>
        private const float EdgeHalf = EdgeFeather * 0.5f;

        /// <summary>
        /// 圆头轮廓段数。18 段在 48px 直径的头上有 0.37px 的多边形棱角（肉眼是"多边形边"），
        /// 32 段降到 0.12px —— 与羽化带叠加后，头缘的几何误差已经在亚像素以下。
        /// </summary>
        private const int EdgeSegments = 32;

        /// <summary>
        /// 给**椭圆轮廓**补一圈 α 1→0 的过渡带（羽化环）。圆心 / 半轴 / 旋转与 <see cref="MeshPainter.Ellipse"/>
        /// 完全同源（同一个参数化公式），所以过渡带的内缘与圆盘外缘逐像素重合，不会漏缝。
        /// 为什么需要它（根因，不是补丁）：整张 Mesh 走 ZWrite Off + 透明队列，
        /// ProjectSettings 里 antiAliasing = 0 ⇒ 斜边只能整像素跳变；头是场上最亮的圆，
        /// 48px 直径上一圈 1px 台阶就是用户说的"边缘锯齿"。
        /// 顶点预算：每段 1 个 QuadGrad（4 顶点 / 2 三角形），32 段 = 128 顶点 —— 不新增 Mesh、不新增 draw call。
        /// </summary>
        private static void RimFeather(MeshPainter p, Vector2 center, float rx, float ry, float rotRad, int segments, Color rim)
        {
            if (segments < 3) segments = 3;
            float half = EdgeHalf;
            float cos = Mathf.Cos(rotRad);
            float sin = Mathf.Sin(rotRad);
            Color32 inner = rim;
            Color32 clear = PresColor.WithAlpha(rim, 0f);
            float step = Mathf.PI * 2f / segments;
            for (int i = 0; i < segments; i++)
            {
                float a0 = step * i;
                float a1 = step * (i + 1);
                p.QuadGrad(EllipsePoint(center, rx - half, ry - half, cos, sin, a0),
                           EllipsePoint(center, rx - half, ry - half, cos, sin, a1),
                           EllipsePoint(center, rx + half, ry + half, cos, sin, a1),
                           EllipsePoint(center, rx + half, ry + half, cos, sin, a0),
                           inner, inner, clear, clear);
            }
        }

        /// <summary>
        /// 给**多边形轮廓**补同一圈羽化带（方头 / 六边形 / 方块头用）。外缘沿"从形状中心出发的径向"
        /// 外推 —— 凸多边形上等价于向外膨胀半个过渡带宽，顶点处相邻两片共用同一批顶点，不会开缝。
        /// </summary>
        private static void PolyRimFeather(MeshPainter p, Vector2[] pts, int count, Vector2 center, Color rim)
        {
            if (pts == null || count < 3) return;
            float half = EdgeHalf;
            Color32 inner = rim;
            Color32 clear = PresColor.WithAlpha(rim, 0f);
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                p.QuadGrad(OffsetFrom(pts[i], center, -half), OffsetFrom(pts[j], center, -half),
                           OffsetFrom(pts[j], center, half), OffsetFrom(pts[i], center, half),
                           inner, inner, clear, clear);
            }
        }

        /// <summary>多边形羽化用的临时内缩点列（block 8 点 / lowpoly 6 点足够；静态复用，不每帧分配）。</summary>
        private static readonly Vector2[] InsetPts = new Vector2[16];

        /// <summary>
        /// 按 −inset 内缩多边形后填充。为什么要内缩：羽化环的内半边一旦被不透明填充盖住，
        /// 露在外面的过渡带就只剩 0.54px，约一半方向仍然没有过渡像素（实测 blend 覆盖率 0.57 → 1.0）。
        /// </summary>
        private static void FillPolygonInset(MeshPainter p, Vector2[] pts, int count, Vector2 center,
            float inset, Color color)
        {
            if (pts == null || count < 3 || count > InsetPts.Length) return;
            for (int i = 0; i < count; i++) InsetPts[i] = OffsetFrom(pts[i], center, -inset);
            p.Polygon(InsetPts, count, color);
        }

        /// <summary>椭圆参数点（与 <see cref="MeshPainter.Ellipse"/> 内联公式逐字一致）。</summary>
        private static Vector2 EllipsePoint(Vector2 c, float rx, float ry, float cos, float sin, float a)
        {
            float lx = Mathf.Cos(a) * rx;
            float ly = Mathf.Sin(a) * ry;
            return new Vector2(c.x + lx * cos - ly * sin, c.y + lx * sin + ly * cos);
        }

        /// <summary>把点沿"形状中心 → 点"的方向推 dist（负 = 往内收）。</summary>
        private static Vector2 OffsetFrom(Vector2 pt, Vector2 center, float dist)
        {
            float dx = pt.x - center.x;
            float dy = pt.y - center.y;
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4f) return pt;
            float k = dist / len;
            return new Vector2(pt.x + dx * k, pt.y + dy * k);
        }

        // WebSixHeads passes an empty style for the catalog's classic ("default") head only.
        // Keep this ink and the interior bands out of the six styled render/fallback paths.
        private static readonly Color ClassicInk = PresPalette.FaceInk;

        private static void ClassicRimBand(MeshPainter p, Vector2 center, float rx, float ry, float rot,
            int segments, float innerInset, float outerInset, Color32 inner, Color32 outer)
        {
            // Share the two vertex rings. Their angles match the existing fill and outer contour exactly.
            if (!p.HasRoom(segments * 2, segments * 6)) return;
            int first = p.VertexCount;
            float cos = Mathf.Cos(rot);
            float sin = Mathf.Sin(rot);
            float step = Mathf.PI * 2f / segments;
            for (int i = 0; i < segments; i++)
            {
                float angle = step * i;
                Vector2 a = EllipsePoint(center, rx - innerInset, ry - innerInset, cos, sin, angle);
                Vector2 b = EllipsePoint(center, rx - outerInset, ry - outerInset, cos, sin, angle);
                p.AddVert(a.x, a.y, inner);
                p.AddVert(b.x, b.y, outer);
            }
            for (int i = 0; i < segments; i++)
            {
                int a = first + i * 2;
                int b = first + ((i + 1) % segments) * 2;
                p.AddTri(a, b, b + 1);
                p.AddTri(a, b + 1, a + 1);
            }
        }

        private static void ClassicEyeWhite(MeshPainter p, Vector2 center, float eyeR, float rot)
        {
            const int segments = 12; // Preserve the original eye white perimeter, rotation and centre.
            float rx = eyeR * 0.95f;
            float width = Mathf.Min(1.45f, rx * 0.23f);
            Color32 white = PresPalette.EyeWhite;
            Color32 ink = ClassicInk;
            p.Ellipse(center, rx - width, eyeR - width, rot, segments, white);
            ClassicRimBand(p, center, rx, eyeR, rot, segments, width, width * 0.65f, white, ink);
            ClassicRimBand(p, center, rx, eyeR, rot, segments, width * 0.65f, width * 0.34f, ink, ink);
            ClassicRimBand(p, center, rx, eyeR, rot, segments, width * 0.34f, 0f, ink,
                PresColor.WithAlpha(ClassicInk, 0f));
        }

        // ------------------------------------------------------------------
        // 层 1：Base（头底）
        // ------------------------------------------------------------------

        /// <summary>头底：玩家圆头 / NPC 9 款轮廓。有素材时整层换成图。</summary>
        private static void BaseProcedural(MeshPainter p, Params prm, Frame f, string styleKey)
        {
            float r = prm.Radius;

            if (string.IsNullOrEmpty(styleKey))
            {
                Color rim = PresColor.Darken(prm.BaseColor, 0.12f);
                Vector2 head = f.P(r * 0.06f, 0f);
                p.DiscGrad(head, Vector2.zero, r - EdgeHalf, EdgeSegments, prm.BaseColor, rim);
                RimFeather(p, head, r, r, 0f, EdgeSegments, ClassicInk);
                Color32 hi = PresColor.WithAlpha(Color.white, 0.42f);
                p.DiscGrad(f.P(-r * 0.1f, 0f), Vector2.zero, r * 0.8f, 14, hi, PresColor.WithAlpha(Color.white, 0f));

                // Keep the original r +/- EdgeHalf coverage and the same 50% silhouette.
                // Only the colour changes on the old outer feather; new ink is strictly inside it.
                float width = Mathf.Min(2.65f, Mathf.Max(1.65f, r * 0.12f));
                float solidStart = EdgeHalf + (width - EdgeHalf) * 0.55f;
                Color32 ink = ClassicInk;
                ClassicRimBand(p, head, r, r, 0f, EdgeSegments, width, solidStart,
                    PresColor.WithAlpha(ClassicInk, 0f), ink);
                ClassicRimBand(p, head, r, r, 0f, EdgeSegments, solidStart, EdgeHalf, ink, ink);
                return;
            }

            switch (styleKey)
            {
                case "block":
                {
                    // 方头：圆角八边形，轮廓一眼就与圆头分开
                    Vector2[] pts = new Vector2[8];
                    float k = r * 0.92f;
                    float cut = r * 0.34f;
                    pts[0] = f.P(k, -cut);
                    pts[1] = f.P(k, cut);
                    pts[2] = f.P(cut, k);
                    pts[3] = f.P(-cut, k);
                    pts[4] = f.P(-k, cut);
                    pts[5] = f.P(-k, -cut);
                    pts[6] = f.P(-cut, -k);
                    pts[7] = f.P(cut, -k);
                    FillPolygonInset(p, pts, pts.Length, prm.Center, EdgeHalf, prm.BaseColor);
                    PolyRimFeather(p, pts, pts.Length, prm.Center, prm.BaseColor);
                    break;
                }
                case "lowpoly":
                {
                    // 几何：正六边形（尖头朝前），比圆头"硬"
                    Vector2[] pts = new Vector2[6];
                    for (int i = 0; i < 6; i++)
                    {
                        float a = i * Mathf.PI * 2f / 6f;
                        pts[i] = f.P(Mathf.Cos(a) * r * 1.02f, Mathf.Sin(a) * r * 0.98f);
                    }
                    FillPolygonInset(p, pts, pts.Length, prm.Center, EdgeHalf, prm.BaseColor);
                    // 棱角造型的"硬"由边数决定，不由锯齿决定：羽化只补 1px 过渡，不圆角
                    PolyRimFeather(p, pts, pts.Length, prm.Center, prm.BaseColor);
                    break;
                }
                case "pixel":
                {
                    // 像素：方块头（不旋转的硬边），刻意与其它圆润造型相反。
                    // 这里**不加羽化**：头是"基色块 + 顶部亮条"两层色块，单色羽化环会在顶边留下一条
                    // 1px 的深色描边（亮条与基色的接缝），得不偿失；方头的边是轴对齐的，
                    // 也不会出现斜边台阶。玩家 / 皮肤 / 其余圆头造型都不走这条分支。
                    Vector2 c = prm.Center;
                    float h = r * 1.05f;
                    p.Rect(c.x - h, c.y - h, c.x + h, c.y + h, prm.BaseColor);
                    p.Rect(c.x - h, c.y + h * 0.45f, c.x + h, c.y + h, PresColor.Lighten(prm.BaseColor, 0.16f));
                    break;
                }
                case "glitch":
                {
                    // 故障：圆头 + 两条横向错位切片（错位是它的识别点）
                    Vector2 gh = f.P(r * 0.05f, 0f);
                    p.Disc(gh, r - EdgeHalf, EdgeSegments, prm.BaseColor);
                    RimFeather(p, gh, r, r, 0f, EdgeSegments, prm.BaseColor);
                    Color32 slice = PresColor.WithAlpha(PresColor.Lighten(prm.BaseColor, 0.32f), 0.85f);
                    Vector2 basePt = f.P(r * 0.1f, 0f);
                    p.Rect(basePt.x - r, basePt.y + r * 0.28f, basePt.x + r * 1.15f, basePt.y + r * 0.46f, slice);
                    p.Rect(prm.Center.x - r * 0.9f, prm.Center.y - r * 0.12f,
                           prm.Center.x + r * 1.3f, prm.Center.y + r * 0.02f, slice);
                    break;
                }
                case "neon":
                {
                    // 霓虹：暗底盘 + 一圈亮环（唯一有"发光描边"的头）
                    Color rim = PresColor.Darken(prm.BaseColor, 0.32f);
                    Vector2 nh = f.P(r * 0.05f, 0f);
                    p.Disc(nh, r - EdgeHalf, EdgeSegments, rim);
                    RimFeather(p, nh, r, r, 0f, EdgeSegments, rim);
                    p.Ring(prm.Center, r * 0.98f, Mathf.Max(1.6f, r * 0.16f), EdgeSegments,
                        PresColor.WithAlpha(PresColor.Lighten(prm.BaseColor, 0.45f), 0.95f));
                    break;
                }
                default:
                {
                    // googly / bucktooth / moustache / shocked：圆头（差别全在五官）
                    Vector2 ch = f.P(r * 0.06f, 0f);
                    p.Disc(ch, r - EdgeHalf, EdgeSegments, prm.BaseColor);
                    RimFeather(p, ch, r, r, 0f, EdgeSegments, prm.BaseColor);
                    Color32 hi = PresColor.WithAlpha(Color.white, 0.3f);
                    p.DiscGrad(f.P(-r * 0.12f, 0f), Vector2.zero, r * 0.75f, 12, hi, PresColor.WithAlpha(Color.white, 0f));
                    break;
                }
            }
        }

        // ------------------------------------------------------------------
        // 层 2：Eyes（可独立朝最近食物）
        // ------------------------------------------------------------------

        /// <summary>
        /// 眼睛层（独立一层）：玩家 / googly / shocked 会跟着 lookDir 偏瞳孔；其余造型用自带的小眼睛。
        /// 有素材时整层换成图，并按 lookDir 做一个 ≤0.116r 的微位移
        /// （一张覆盖整颗头的眼睛层不能绕头心转，否则眼白会飞出脸外；"绕自身中心"在程序化路径里由瞳孔偏移体现）。
        /// </summary>
        private static void EyesProcedural(MeshPainter p, Params prm, Frame f, string styleKey, Vector2 look)
        {
            float r = prm.Radius;
            float eyeR = r * PresConst.Snake.EyeRadius;

            if (string.IsNullOrEmpty(styleKey))
            {
                // ---- 玩家原版眼（render.js 816-844 行）----
                float eyeFwd = r * PresConst.Snake.EyeForward;
                float eyeSide = r * PresConst.Snake.EyeSide;
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector2 c = f.P(eyeFwd, s * eyeSide);
                    ClassicEyeWhite(p, c, eyeR, -prm.HeadingRad);
                    Vector2 pupil = f.P(eyeFwd + look.x * eyeR * 0.34f, s * eyeSide + look.y * eyeR * 0.31f);
                    p.Ellipse(pupil, eyeR * 0.55f, eyeR * 0.62f, -prm.HeadingRad, 10, PresPalette.Pupil);
                    Vector2 spark = f.P(eyeFwd + look.x * eyeR * 0.34f + eyeR * 0.16f,
                                       s * eyeSide + look.y * eyeR * 0.31f + eyeR * 0.18f);
                    p.Disc(spark, eyeR * 0.19f, 6, PresColor.WithAlpha(Color.white, 0.95f));
                    // 张嘴时眯眼（render.js 838-843 行）
                    if (prm.Open > 0.3f)
                    {
                        float a = Mathf.Clamp((prm.Open - 0.3f) * 1.6f, 0f, 0.9f);
                        p.Ellipse(c, eyeR * 1.05f, eyeR * 1.1f, -prm.HeadingRad, 10, PresColor.WithAlpha(prm.BaseColor, a));
                    }
                }
                return;
            }

            switch (styleKey)
            {
                case "googly":
                {
                    // 斗鸡眼：两只大眼几乎贴在一起、瞳孔各晃各的
                    for (int s = -1; s <= 1; s += 2)
                    {
                        float wob = Mathf.Sin(prm.Time * 4.4f + (s > 0 ? 0f : 2.1f)) * r * 0.06f;
                        Vector2 c = f.P(r * 0.40f, s * r * 0.32f);
                        p.Disc(c, r * 0.34f, 10, PresPalette.EyeWhite);
                        p.Disc(f.P(r * 0.40f - r * 0.12f, s * r * 0.32f - s * r * 0.14f + wob), r * 0.15f, 8, PresPalette.Pupil);
                    }
                    break;
                }
                case "shocked":
                {
                    // 震惊：超大眼睛 + 极小瞳孔
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector2 c = f.P(r * 0.26f, s * r * 0.40f);
                        p.Disc(c, r * 0.44f, 12, PresPalette.EyeWhite);
                        p.Disc(f.P(r * 0.34f, s * r * 0.40f), r * 0.11f, 7, PresPalette.Pupil);
                    }
                    break;
                }
                case "bucktooth":
                {
                    // 大板牙：笑眼（两条上凸弧）
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector2 c = f.P(r * 0.34f, s * r * 0.44f);
                        p.Arc(c, r * 0.20f, Mathf.Max(1.4f, r * 0.13f), 0.15f * Mathf.PI, 0.85f * Mathf.PI, 6, -prm.HeadingRad, PresPalette.FaceInk);
                    }
                    break;
                }
                case "moustache":
                {
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector2 c = f.P(r * 0.20f, s * r * 0.44f);
                        p.Disc(c, r * 0.17f, 8, PresPalette.EyeWhite);
                        p.Disc(f.P(r * 0.27f, s * r * 0.44f), r * 0.08f, 6, PresPalette.Pupil);
                    }
                    break;
                }
                case "glitch":
                {
                    // 故障：方块眼 + 一条错位横条
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector2 c = f.P(r * 0.34f, s * r * 0.38f);
                        p.Rect(c.x - r * 0.24f, c.y - r * 0.16f, c.x + r * 0.24f, c.y + r * 0.16f, PresPalette.EyeWhite);
                        p.Rect(c.x - r * 0.10f, c.y - r * 0.10f, c.x + r * 0.10f, c.y + r * 0.10f, PresPalette.Pupil);
                    }
                    break;
                }
                case "lowpoly":
                {
                    // 几何：三角眼
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector2 a = f.P(r * 0.52f, s * r * 0.26f);
                        Vector2 b = f.P(r * 0.14f, s * r * 0.52f);
                        Vector2 c = f.P(r * 0.14f, s * r * 0.06f);
                        p.Tri(a, b, c, PresPalette.FaceInk);
                    }
                    break;
                }
                case "pixel":
                {
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector2 c = f.P(r * 0.30f, s * r * 0.36f);
                        p.Rect(c.x - r * 0.22f, c.y - r * 0.22f, c.x + r * 0.22f, c.y + r * 0.22f, PresPalette.EyeWhite);
                        p.Rect(c.x - r * 0.10f, c.y - r * 0.10f, c.x + r * 0.10f, c.y + r * 0.10f, PresPalette.Pupil);
                    }
                    break;
                }
                case "neon":
                {
                    // 霓虹：细长发光眼缝
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector2 c = f.P(r * 0.36f, s * r * 0.40f);
                        p.Ellipse(c, r * 0.22f, r * 0.09f, -prm.HeadingRad, 8,
                            PresColor.WithAlpha(PresColor.Lighten(prm.BaseColor, 0.55f), 0.95f));
                    }
                    break;
                }
                default:
                {
                    // block：矩形眼
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector2 c = f.P(r * 0.36f, s * r * 0.40f);
                        p.Rect(c.x - r * 0.20f, c.y - r * 0.13f, c.x + r * 0.20f, c.y + r * 0.13f, PresPalette.EyeWhite);
                        p.Rect(c.x - r * 0.08f, c.y - r * 0.08f, c.x + r * 0.08f, c.y + r * 0.08f, PresPalette.Pupil);
                    }
                    break;
                }
            }
        }

        // ------------------------------------------------------------------
        // 层 3：Mouth（嘴 / 牙 / 胡须 / 舌头）
        // ------------------------------------------------------------------

        /// <summary>嘴部层：舌头（玩家）+ 各造型的嘴 / 牙 / 胡须。有素材时整层换成图。</summary>
        private static void MouthProcedural(MeshPainter p, Params prm, Frame f, string styleKey)
        {
            float r = prm.Radius;

            // 舌头属于嘴部层（玩家专属），先画舌再画嘴
            if (string.IsNullOrEmpty(styleKey)) DrawTongue(p, prm, f);

            if (string.IsNullOrEmpty(styleKey))
            {
                // 玩家（render.js 846-864 行）：张嘴是深色口腔 + 粉舌，闭嘴是一条上扬弧
                if (prm.Open > 0.12f)
                {
                    p.Ellipse(f.P(r * 0.78f, 0f), r * 0.24f, r * (0.16f + prm.Open * 0.3f), -prm.HeadingRad, 10, PresPalette.MouthDark);
                    p.Ellipse(f.P(r * 0.82f, 0f), r * 0.12f, r * (0.06f + prm.Open * 0.14f), -prm.HeadingRad, 8, PresPalette.MouthPink);
                }
                else
                {
                    p.Arc(f.P(r * 0.42f, 0f), r * 0.42f, Mathf.Max(1.2f, r * 0.1f), -0.55f, 0.55f, 8, -prm.HeadingRad, PresPalette.FaceInk);
                }
                return;
            }

            switch (styleKey)
            {
                case "bucktooth":
                {
                    // 咧开的嘴 + 两片大门牙（超出轮廓 —— 这就是它的识别点）
                    p.Ellipse(f.P(r * 0.62f, 0f), r * 0.30f, r * 0.26f, -prm.HeadingRad, 10, PresPalette.FoodMouthDark);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector2 c = f.P(r * 0.74f, s * r * 0.16f);
                        p.Rect(c.x - r * 0.14f, c.y - r * 0.20f, c.x + r * 0.16f, c.y + r * 0.10f, PresPalette.EyeWhite);
                    }
                    break;
                }
                case "moustache":
                {
                    // 八字胡（两片深色楔形）+ 香肠嘴
                    Color32 ink = PresColor.WithAlpha(PresPalette.FaceInk, 0.95f);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector2 a = f.P(r * 0.90f, s * r * 0.06f);
                        Vector2 b = f.P(r * 0.52f, s * r * 0.52f);
                        Vector2 c = f.P(r * 0.98f, s * r * 0.64f);
                        p.Tri(a, b, c, ink);
                    }
                    p.Ellipse(f.P(r * 0.92f, 0f), r * 0.14f, r * 0.24f, -prm.HeadingRad, 8, PresPalette.MouthPink);
                    break;
                }
                case "shocked":
                {
                    p.Disc(f.P(r * 0.62f, 0f), r * 0.24f, 10, PresPalette.MouthDark);
                    break;
                }
                case "googly":
                {
                    // 小波浪嘴：三段短弧拼
                    for (int i = 0; i < 3; i++)
                    {
                        float y = (i - 1) * r * 0.16f;
                        p.Arc(f.P(r * 0.80f, y), r * 0.14f, Mathf.Max(1f, r * 0.1f), -0.6f, 0.6f, 4, -prm.HeadingRad, PresPalette.FaceInk);
                    }
                    break;
                }
                case "pixel":
                {
                    p.Rect(prm.Center.x - r * 0.1f, prm.Center.y - r * 0.62f,
                           prm.Center.x + r * 0.5f, prm.Center.y - r * 0.42f, PresPalette.MouthDark);
                    break;
                }
                case "neon":
                {
                    p.Arc(f.P(r * 0.55f, 0f), r * 0.3f, Mathf.Max(1.2f, r * 0.1f), -0.5f, 0.5f, 6, -prm.HeadingRad,
                        PresColor.WithAlpha(PresColor.Lighten(prm.BaseColor, 0.5f), 0.9f));
                    break;
                }
                case "lowpoly":
                {
                    Vector2 a = f.P(r * 0.86f, -r * 0.22f);
                    Vector2 b = f.P(r * 0.86f, r * 0.22f);
                    Vector2 c = f.P(r * 0.52f, 0f);
                    p.Tri(a, b, c, PresColor.WithAlpha(PresPalette.FaceInk, 0.85f));
                    break;
                }
                default:
                {
                    p.Arc(f.P(r * 0.52f, 0f), r * 0.28f, Mathf.Max(1.2f, r * 0.1f), -0.5f, 0.5f, 6, -prm.HeadingRad, PresPalette.FaceInk);
                    break;
                }
            }
        }

        /// <summary>舌头（只在玩家头上吐信；1.8 秒一个周期，render.js 787-808 行）。</summary>
        private static void DrawTongue(MeshPainter p, Params prm, Frame f)
        {
            float r = prm.Radius;
            float cycle = Mathf.Repeat(prm.Time, 1.8f) / 1.8f;
            if (cycle >= 0.28f && prm.Open <= 0.1f) return;
            float et = cycle < 0.28f ? Mathf.Sin((cycle / 0.28f) * Mathf.PI) : 0f;
            float len = r * (0.55f + et * 0.75f + prm.Open * 0.5f);

            Color32 c = PresPalette.Tongue;
            float baseFwd = r * 0.85f;
            p.Line(f.P(baseFwd, 0f), f.P(baseFwd + len * 0.7f, 0f), Mathf.Max(1.4f, r * 0.12f), c);
            Vector2 fork = f.P(baseFwd + len * 0.7f, 0f);
            p.Line(fork, f.P(baseFwd + len * 0.7f + len * 0.32f, len * 0.22f), Mathf.Max(1.2f, r * 0.1f), c);
            p.Line(fork, f.P(baseFwd + len * 0.7f + len * 0.32f, -len * 0.22f), Mathf.Max(1.2f, r * 0.1f), c);
        }

        // ------------------------------------------------------------------
        // 内部
        // ------------------------------------------------------------------

        /// <summary>
        /// 眼睛看向的方向（**局部坐标**，前 / 侧）：把世界方向换回模拟局部坐标。
        /// 世界方向 (dx, dy) → 模拟方向 (dx, -dy) → 再减 heading。
        /// </summary>
        private static Vector2 LookLocal(Params prm, Frame f)
        {
            float simX = prm.LookDirWorld.x;
            float simY = -prm.LookDirWorld.y;
            if (Mathf.Abs(simX) < 1e-6f && Mathf.Abs(simY) < 1e-6f) return new Vector2(1f, 0f);

            float simAngle = Mathf.Atan2(simY, simX);
            float local = simAngle - prm.HeadingRad;
            return new Vector2(Mathf.Cos(local), Mathf.Sin(local));
        }
    }
}
