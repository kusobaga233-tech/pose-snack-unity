using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 颜色工具：所有 "#RRGGBB" 字符串**只在第一次出现时解析一次**，之后走字典缓存。
    /// 玩法职责：性能硬约束里「颜色 / 渐变计算不要每帧重新解析字符串」的落地点 ——
    /// ColorUtility.TryParseHtmlString 每帧调 8 条蛇 × 若干次是纯粹的浪费（还会顺带分配临时字符串）。
    /// 同时提供 MathUtil 的轻量转发，避免表现层三个文件各写一份 Lighten / Darken。
    /// </summary>
    public static class PresColor
    {
        private static readonly Dictionary<string, Color> HexCache = new Dictionary<string, Color>(64);

        /// <summary>HTML 色值（#RRGGBB / #RRGGBBAA / #RGB）→ Color；解析失败返回品红（一眼能看出配置写错）。</summary>
        public static Color Hex(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return Color.magenta;
            Color cached;
            if (HexCache.TryGetValue(hex, out cached)) return cached;

            Color c;
            if (!TryParseHex(hex, out c)) c = Color.magenta;
            HexCache[hex] = c;
            return c;
        }

        /// <summary>
        /// 纯 C# 的 #RRGGBB 解析（不走 ColorUtility）：ColorUtility 是内部调用，在无引擎环境（离线断言）里不可用；
        /// 而这里的字符串全都来自 Config 的 #RRGGBB，自己解析还省一次互操作。
        /// </summary>
        private static bool TryParseHex(string s, out Color color)
        {
            color = Color.magenta;
            if (string.IsNullOrEmpty(s)) return false;

            int start = s[0] == '#' ? 1 : 0;
            int len = s.Length - start;
            if (len != 3 && len != 6 && len != 8) return false;

            int digitsPer = len == 3 ? 1 : 2;
            int r, g, b, a = 255;
            if (!TryHexByte(s, start, digitsPer, out r)) return false;
            if (!TryHexByte(s, start + digitsPer, digitsPer, out g)) return false;
            if (!TryHexByte(s, start + digitsPer * 2, digitsPer, out b)) return false;
            if (len == 8 && !TryHexByte(s, start + 6, 2, out a)) return false;

            color = new Color(r * (1f / 255f), g * (1f / 255f), b * (1f / 255f), a * (1f / 255f));
            return true;
        }

        private static bool TryHexByte(string s, int start, int digits, out int value)
        {
            value = 0;
            if (digits == 1)
            {
                int d = HexDigit(s[start]);
                if (d < 0) return false;
                value = d * 17;   // "f" → 0xff
                return true;
            }
            int hi = HexDigit(s[start]);
            int lo = HexDigit(s[start + 1]);
            if (hi < 0 || lo < 0) return false;
            value = hi * 16 + lo;
            return true;
        }

        private static int HexDigit(char ch)
        {
            if (ch >= '0' && ch <= '9') return ch - '0';
            if (ch >= 'a' && ch <= 'f') return ch - 'a' + 10;
            if (ch >= 'A' && ch <= 'F') return ch - 'A' + 10;
            return -1;
        }

        /// <summary>#RRGGBB → 指定 alpha 的 Color（同样走缓存：cache 键是颜色本身，alpha 单独改）。</summary>
        public static Color Hex(string hex, float alpha)
        {
            Color c = Hex(hex);
            c.a = alpha;
            return c;
        }

        /// <summary>0~255 的三通道 + 0~1 的 alpha（render.js 里大量 "rgba(24,116,255,a)" 口径）。</summary>
        public static Color Rgba(int r, int g, int b, float a)
        {
            return new Color(r * (1f / 255f), g * (1f / 255f), b * (1f / 255f), a);
        }

        /// <summary>保留 RGB、换 alpha。</summary>
        public static Color WithAlpha(Color c, float a)
        {
            c.a = a;
            return c;
        }

        /// <summary>提亮（转发 MathUtil，禁止第二份实现）。</summary>
        public static Color Lighten(Color c, float t)
        {
            return MathUtil.Lighten(c, t);
        }

        /// <summary>压暗（转发 MathUtil）。</summary>
        public static Color Darken(Color c, float t)
        {
            return MathUtil.Darken(c, t);
        }

        /// <summary>两色插值（不分配）。</summary>
        public static Color Mix(Color a, Color b, float t)
        {
            float u = MathUtil.Clamp01(t);
            return new Color(
                a.r + (b.r - a.r) * u,
                a.g + (b.g - a.g) * u,
                a.b + (b.b - a.b) * u,
                a.a + (b.a - a.a) * u);
        }

        /// <summary>Color → Color32（顶点色用；隐式转换会 clamp，这里显式写出来便于阅读）。</summary>
        public static Color32 C32(Color c)
        {
            return c;
        }

        /// <summary>Color + 额外 alpha 乘子 → Color32（光晕层最常用的一步）。</summary>
        public static Color32 C32(Color c, float alphaMul)
        {
            Color t = c;
            t.a *= alphaMul;
            return t;
        }

        /// <summary>
        /// 颜色字符串 → AI 颜色索引（0..7，对应 `GameConfig.Palette.AiColors` = game.js 的 `AI_COLORS`）。
        /// 玩法职责：**彩色头底的 key 必须用这个索引**，它是世界层分配给这条蛇的颜色，不是"当前渲染到第几只"。
        /// 玩家色 / 未知色返回 -1（玩家头不参与彩色底烘焙）。
        /// </summary>
        public static int AiColorIndex(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return -1;
            string[] palette = GameConfig.Palette.AiColors;
            for (int i = 0; i < palette.Length; i++)
            {
                if (string.Equals(palette[i], hex, System.StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }
    }

    /// <summary>
    /// 表现层调色板：render.js / style.css 里写死的颜色，一次解析成 Color 常量。
    /// 玩法职责：与 GameConfig.Palette（蛇 / 食物主色，世界层也在用）分工明确 ——
    /// 这里只放"纯表现、世界层不知道"的颜色（底色、点阵、接缝、墙、描边、特效白）。
    /// </summary>
    public static class PresPalette
    {
        // ---- 背景（render.js 83-87 / 42 / 62 / 118 行）----

        public static readonly Color BaseTop = PresColor.Hex("#081226");
        public static readonly Color BaseMid = PresColor.Hex("#060D1C");
        public static readonly Color BaseBottom = PresColor.Hex("#040914");

        /// <summary>光斑 5 色（render.js 42 行：蓝 / 青 / 紫 / 青绿 / 深蓝）。</summary>
        public static readonly Color[] BlobColors =
        {
            PresColor.Rgba(24, 116, 255, 1f),
            PresColor.Rgba(0, 200, 255, 1f),
            PresColor.Rgba(96, 72, 220, 1f),
            PresColor.Rgba(0, 235, 190, 1f),
            PresColor.Rgba(40, 96, 210, 1f)
        };

        /// <summary>点阵小十字（render.js 62 行 rgba(120,220,255,0.075)）。</summary>
        public static readonly Color Grid = PresColor.Rgba(120, 220, 255, 0.075f);

        /// <summary>3×3 分区虚线（render.js 118 行 rgba(86,232,255,0.11)）。</summary>
        public static readonly Color Seam = PresColor.Rgba(86, 232, 255, 0.11f);

        /// <summary>边界墙主色（render.js 163 行 rgba(255,60,110,…)）。</summary>
        public static readonly Color Wall = PresColor.Rgba(255, 60, 110, 1f);

        /// <summary>边界墙光晕（render.js 165 行 shadowColor rgba(255,40,90,0.9)）。</summary>
        public static readonly Color WallGlow = PresColor.Rgba(255, 40, 90, 1f);

        // ---- 蛇（render.js 507 / 550 / 771 / 785-800 / 816-862 行）----

        /// <summary>蛇身深色描边（render.js 507 行 rgba(6,30,34,0.5)）。</summary>
        public static readonly Color SnakeOutline = PresColor.Rgba(6, 30, 34, 0.5f);

        /// <summary>蛇身顶部高光（render.js 550 行 rgba(255,255,255,0.22)）。</summary>
        public static readonly Color SnakeHighlight = new Color(1f, 1f, 1f, 0.22f);

        /// <summary>蛇头描边（render.js 771 行 rgba(10,40,30,0.45)）。</summary>
        public static readonly Color HeadOutline = PresColor.Rgba(10, 40, 30, 0.45f);

        /// <summary>瞳孔（render.js 827 行 '#14210F'）。</summary>
        public static readonly Color Pupil = PresColor.Hex("#14210F");

        /// <summary>口腔（render.js 851 行 '#3B0F22'）。</summary>
        public static readonly Color MouthDark = PresColor.Hex("#3B0F22");

        /// <summary>舌头 / 口腔内粉（render.js 792 / 856 行 '#FF3D6E' / '#FF6B8A'）。</summary>
        public static readonly Color Tongue = PresColor.Hex("#FF3D6E");
        public static readonly Color MouthPink = PresColor.Hex("#FF6B8A");

        /// <summary>眼睛白（render.js 817 行 '#FFFFFF'）。</summary>
        public static readonly Color EyeWhite = Color.white;

        /// <summary>复活无敌环（render.js 601 行 rgba(255,255,255,0.5)）。</summary>
        public static readonly Color ImmuneRing = new Color(1f, 1f, 1f, 0.5f);

        /// <summary>静止保护环（render.js 641 行 rgba(182,255,87,0.9)）。</summary>
        public static readonly Color FrozenRing = PresColor.Hex("#B6FF57", 0.9f);

        /// <summary>走神问号气泡（render.js 619-626 行）。</summary>
        public static readonly Color MistakeBubble = PresColor.Hex("#FFD650", 0.95f);
        public static readonly Color MistakeMark = PresColor.Hex("#3A2100");

        /// <summary>亮度脉冲的白色叠加（render.js 562 行 rgba(255,255,235,a × 0.7)）。</summary>
        public static readonly Color PulseFlash = PresColor.Rgba(255, 255, 235, 1f);

        // ---- 食物（render.js 235 / 251 / 303 / 340 / 344 / 352 行）----

        /// <summary>食物本体描边（render.js 235 行 rgba(28,10,42,0.5)）。</summary>
        public static readonly Color FoodOutline = PresColor.Rgba(28, 10, 42, 0.5f);

        /// <summary>五官墨色（render.js 303 行 '#1B0A2A'）。</summary>
        public static readonly Color FaceInk = PresColor.Hex("#1B0A2A");

        /// <summary>金果皇冠（render.js 251 行 '#FFE066'）与皇冠描边（253 行 rgb(90,50,0)）。</summary>
        public static readonly Color Crown = PresColor.Hex("#FFE066");
        public static readonly Color CrownEdge = PresColor.Rgba(90, 50, 0, 0.5f);

        /// <summary>吐舌表情的舌色（render.js 352 行 '#FF5C8A'）。</summary>
        public static readonly Color FoodTongue = PresColor.Hex("#FF5C8A");

        /// <summary>大幅张嘴的口腔色（render.js 340 行 '#3A0A20'）。</summary>
        public static readonly Color FoodMouthDark = PresColor.Hex("#3A0A20");

        /// <summary>顶部高光（render.js 241 行 rgba(255,255,255,0.6)）。</summary>
        public static readonly Color FoodSpec = new Color(1f, 1f, 1f, 0.6f);

        // ---- 道具（render.js 405 / 437 行）----

        /// <summary>道具底盘（render.js 405 行 '#1B1030'）。</summary>
        public static readonly Color PowerupPlate = PresColor.Hex("#1B1030");

        /// <summary>磁铁两极红（render.js 437 行 '#FF5C7A'）。</summary>
        public static readonly Color MagnetTip = PresColor.Hex("#FF5C7A");

        /// <summary>道具底盘白色描边（render.js 406 行 rgba(255,255,255,0.85)）。</summary>
        public static readonly Color PowerupStroke = new Color(1f, 1f, 1f, 0.85f);

        /// <summary>
        /// 烘焙道具底盘要乘的暗色。实测 `powerup_plate.png` 平均色 (209,207,213) 偏亮，
        /// 而程序化底盘是深色 #1B1030 + 白描边；乘 0.32 后 ≈67，落在"底色 ↔ 描边"之间，
        /// 既压住底盘又不把描边吃掉（系数按这个观感定的）。
        /// </summary>
        public static readonly Color BakedPlateTint = new Color(0.32f, 0.32f, 0.34f, 1f);

        // ---- 特效（fx.js 426 / 444 / 459 / 472 / 518 / 561 行）----

        /// <summary>碎片里的白黄色块（fx.js 426 行 '#FFF6B0'）。</summary>
        public static readonly Color DebrisWhite = PresColor.Hex("#FFF6B0");

        /// <summary>火花两色（fx.js 444 行 '#FFFDF0' / '#FFE66D'）。</summary>
        public static readonly Color SparkWhite = PresColor.Hex("#FFFDF0");
        public static readonly Color SparkGold = PresColor.Hex("#FFE66D");

        /// <summary>快环纯白（fx.js 459 行 '#FFFFFF'）。</summary>
        public static readonly Color WaveWhite = Color.white;

        /// <summary>尖角爆发（fx.js 472 行 '#FFF7C2'）。</summary>
        public static readonly Color StarWarm = PresColor.Hex("#FFF7C2");

        /// <summary>死亡冲击波 / 尖角（fx.js 558 / 561 行 '#FF5C8A' / '#FFB3C7'）。</summary>
        public static readonly Color DeathWave = PresColor.Hex("#FF5C8A");
        public static readonly Color DeathStar = PresColor.Hex("#FFB3C7");

        /// <summary>闪白三色：纯白 / 粉红（击杀 · 死亡）/ 暖黄（金果）。</summary>
        public static readonly Color FlashWhite = Color.white;
        public static readonly Color FlashPink = PresColor.Rgba(255, 90, 130, 1f);
        public static readonly Color FlashWarm = PresColor.Rgba(255, 220, 120, 1f);

        /// <summary>飘字描边（fx.js 231 行 rgba(20,8,40,0.85)）。</summary>
        public static readonly Color TextStroke = PresColor.Rgba(20, 8, 40, 0.85f);

        // ---- 结算舞台（GDD 6.5 / UiKit 主题对齐）----

        public static readonly Color StageInk = PresColor.Hex("#040912");
        public static readonly Color StageLine = PresColor.Rgba(86, 232, 255, 0.22f);
        public static readonly Color StageTick = PresColor.Rgba(86, 232, 255, 0.13f);

        // 以下颜色逐条来自 resultStage.js（行号写在注释里），改观感只改这里。

        /// <summary>天空渐变上端（resultStage.js 338 行 '#0B2140'）。</summary>
        public static readonly Color StageSkyTop = PresColor.Hex("#0B2140");

        /// <summary>天空渐变中段（resultStage.js 339 行 '#071426'）。</summary>
        public static readonly Color StageSkyMid = PresColor.Hex("#071426");

        /// <summary>星点颜色（resultStage.js 369 行 rgba(190,230,255,a)，alpha 逐颗算）。</summary>
        public static readonly Color StageStar = PresColor.Rgba(190, 230, 255, 1f);

        /// <summary>刻度线：major 每 5 格绿色 / minor 青色（resultStage.js 394 行）。</summary>
        public static readonly Color StageRulerMajor = PresColor.Rgba(182, 255, 87, 0.16f);
        public static readonly Color StageRulerMinor = PresColor.Rgba(86, 232, 255, 0.08f);

        /// <summary>刻度数字（resultStage.js 403 行 rgba(182,255,87,0.55)）。</summary>
        public static readonly Color StageRulerText = PresColor.Rgba(182, 255, 87, 0.55f);

        /// <summary>地平线亮线与下方光晕（resultStage.js 413 / 417 行 rgba(182,255,87,…)）。</summary>
        public static readonly Color StageGroundGlow = PresColor.Rgba(182, 255, 87, 0.16f);
        public static readonly Color StageGroundLine = PresColor.Rgba(182, 255, 87, 0.55f);

        /// <summary>地平线下方的暗色地面遮罩（resultStage.js 423 行 rgba(4,9,18,0.55)）。</summary>
        public static readonly Color StageGroundDark = PresColor.Rgba(4, 9, 18, 0.55f);

        /// <summary>长度不足 8px 的蛇留下的灰色标记（resultStage.js 434 行 rgba(150,210,235,0.3)）。</summary>
        public static readonly Color StageDeadMark = PresColor.Rgba(150, 210, 235, 0.3f);

        /// <summary>「突破屏幕」金色闪带与文字（resultStage.js 539 / 555 行）。</summary>
        public static readonly Color StageBreakFlash = PresColor.Rgba(255, 225, 120, 1f);
        public static readonly Color StageBreakText = PresColor.Rgba(255, 226, 130, 1f);
        public static readonly Color StageBreakCapsule = PresColor.Rgba(10, 4, 22, 0.62f);

        /// <summary>冠军名次牌的纯金色（resultStage.js 525 行 '#FFE07A'）。</summary>
        public static readonly Color StageTagGold = PresColor.Hex("#FFE07A");

        /// <summary>名次牌描边（resultStage.js 523 行 rgba(8,4,18,0.9)）。</summary>
        public static readonly Color StageTagStroke = PresColor.Rgba(8, 4, 18, 0.9f);

        /// <summary>名次牌被挤到蛇头下方时垫的暗色胶囊（resultStage.js 519 行 rgba(4,9,18,0.74)）。</summary>
        public static readonly Color StageTagCapsule = PresColor.Rgba(4, 9, 18, 0.74f);

        /// <summary>冠军蛇头光环（resultStage.js 488 行 rgba(255,220,90,0.42) → 0）。</summary>
        public static readonly Color StageChampionHalo = PresColor.Rgba(255, 220, 90, 1f);

        /// <summary>背脊鳞纹（render.js 583 行 rgba(235,255,225,…)）。</summary>
        public static readonly Color StageScaleRidge = PresColor.Rgba(235, 255, 225, 1f);
    }

    /// <summary>
    /// 一条蛇的身体渐变：玩家四段、AI 三段（单色派生高光 / 阴影）。
    /// 玩法职责：把 "drawSnake 里的 createLinearGradient + addColorStop" 变成一次构造、每帧只做插值的结构体，
    /// 每帧不再解析任何字符串、不再 new 任何对象。
    /// </summary>
    public struct ColorRamp
    {
        public Color A;
        public Color B;
        public Color C;
        public Color D;

        /// <summary>第二 / 第三段的位置（玩家 0.35 / 0.75；AI 0.5 / 0.5）。</summary>
        public float S1;
        public float S2;

        /// <summary>按 t（0 = 头、1 = 尾）取色。</summary>
        public Color Eval(float t)
        {
            float u = MathUtil.Clamp01(t);
            if (u <= S1) return PresColor.Mix(A, B, S1 <= 0f ? 0f : u / S1);
            if (u <= S2) return PresColor.Mix(B, C, (S2 - S1) <= 0f ? 1f : (u - S1) / (S2 - S1));
            return PresColor.Mix(C, D, (1f - S2) <= 0f ? 1f : (u - S2) / (1f - S2));
        }

        /// <summary>
        /// 玩家四段渐变：数值来自 GameConfig.Round.PlayerColors（render.js 517-520 行的 0 / 0.35 / 0.75 / 1）。
        /// 索引越界时退回玩家 1 的绿→青→蓝，绝不返回一条无色的蛇。
        /// </summary>
        public static ColorRamp Player(int playerIndex)
        {
            GameConfig.PlayerColorSpec[] specs = GameConfig.Round.PlayerColors;
            int i = (playerIndex >= 0 && playerIndex < specs.Length) ? playerIndex : 0;
            string[] grad = specs[i].Grad;

            ColorRamp r = default(ColorRamp);
            r.A = PresColor.Hex(grad != null && grad.Length > 0 ? grad[0] : "#B6FF57");
            r.B = PresColor.Hex(grad != null && grad.Length > 1 ? grad[1] : "#5BEFA0");
            r.C = PresColor.Hex(grad != null && grad.Length > 2 ? grad[2] : "#2FD6C8");
            r.D = PresColor.Hex(grad != null && grad.Length > 3 ? grad[3] : "#1FA8D8");
            r.S1 = PresConst.Snake.GradStop1;
            r.S2 = PresConst.Snake.GradStop2;
            return r;
        }

        /// <summary>AI 单色派生：lighten(0.30) → 主色 → darken(0.28)（render.js 528-530 行）。</summary>
        public static ColorRamp Ai(Color main)
        {
            ColorRamp r = default(ColorRamp);
            r.A = PresColor.Lighten(main, PresConst.Snake.AiLighten);
            r.B = main;
            r.C = main;
            r.D = PresColor.Darken(main, PresConst.Snake.AiDarken);
            r.S1 = 0.5f;
            r.S2 = 0.5f;
            return r;
        }

        /// <summary>四段都用同一色（单色蛇 / 描边层）。</summary>
        public static ColorRamp Solid(Color c)
        {
            ColorRamp r = default(ColorRamp);
            r.A = c;
            r.B = c;
            r.C = c;
            r.D = c;
            r.S1 = 0.35f;
            r.S2 = 0.75f;
            return r;
        }
    }
}
