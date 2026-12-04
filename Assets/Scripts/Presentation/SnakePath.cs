using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 蛇身渲染路径：采样上限 + 视觉摆动 + 世界坐标转换（纯计算，不碰 UnityEngine 对象，可离线断言）。
    /// 玩法职责：
    ///   · **顶点数上限策略**：一条蛇最多画 PresConst.Snake.MaxPathPoints 个点（默认 120），
    ///     超过就"头部密采样 + 尾部抽稀"。300 节的蛇只多花 120 个点的钱，不会把网格撑爆。
    ///   · **视觉摆动只作用于渲染**：位移量由本帧实际转角（Snake.TurnAmount）驱动 ——
    ///     转弯时摆得明显、直行时只剩 0.8 的呼吸感（snake.js renderPoints 378-410 行逐行照搬）。
    ///     碰撞仍然用 Snake 的原始 body，绝不会出现"看着没碰到却死了"。
    ///   · 这里只允许读，不允许写回任何蛇状态。
    /// </summary>
    public static class SnakePath
    {
        /// <summary>默认采样上限（顶点数策略的唯一旋钮）。</summary>
        public const int DefaultMaxPoints = PresConst.Snake.MaxPathPoints;

        /// <summary>默认头部密采样节数。</summary>
        public const int DefaultDenseHead = PresConst.Snake.DenseHeadSegments;

        /// <summary>
        /// 计算要画哪些身体节点：
        /// 长度 ≤ maxPoints 时逐节全采样；超过就头部 denseHead 节全采样、其余均匀抽稀。
        /// 返回个数；保证 outIndices[0] == 0、最后一项 == length-1、序列严格递增、count ≤ maxPoints。
        /// </summary>
        public static int SampleIndices(int length, int[] outIndices, int maxPoints, int denseHead)
        {
            if (length <= 0 || outIndices == null) return 0;
            if (maxPoints < 2) maxPoints = 2;
            if (length <= maxPoints)
            {
                for (int i = 0; i < length; i++) outIndices[i] = i;
                return length;
            }

            int dense = denseHead;
            if (dense < 2) dense = 2;
            int half = maxPoints / 2;
            if (dense > half) dense = half;
            if (dense >= length) dense = half;

            int slots = maxPoints - dense;      // 尾部还要新增几个点（含最后一节）
            for (int i = 0; i < dense; i++) outIndices[i] = i;

            // 尾部从 dense-1（已采）之后均匀铺到 length-1
            float span = (length - 1) - (dense - 1);
            for (int k = 0; k < slots; k++)
            {
                float f = (dense - 1) + span * (k + 1) / slots;
                int idx = Mathf.RoundToInt(f);
                int prev = dense + k - 1;
                if (idx <= outIndices[prev]) idx = outIndices[prev] + 1;
                if (idx > length - 1) idx = length - 1;
                outIndices[dense + k] = idx;
            }
            outIndices[maxPoints - 1] = length - 1;
            return maxPoints;
        }

        /// <summary>用默认上限采样。</summary>
        public static int SampleIndices(int length, int[] outIndices)
        {
            return SampleIndices(length, outIndices, DefaultMaxPoints, DefaultDenseHead);
        }

        /// <summary>
        /// 生成渲染点（世界坐标，含视觉摆动）。
        /// outT 给出每个点的身体参数 t（0 = 头、1 = 尾），四段渐变按它取色。
        /// 返回点数；点数 &lt; 2 时调用方应该只画蛇头。
        /// </summary>
        public static int BuildRenderPoints(Snake snake, Vector2[] outWorld, float[] outT, int[] indices,
            int maxPoints, int denseHead)
        {
            if (snake == null || outWorld == null || outT == null || indices == null) return 0;
            int n = snake.Length;
            if (n <= 0) return 0;

            int count = SampleIndices(n, indices, maxPoints, denseHead);
            if (count <= 0) return 0;

            float turn = snake.TurnAmount;
            float phase = snake.WavePhase;
            float amp = PresConst.Snake.WobbleBase
                + Mathf.Min(PresConst.Snake.WobbleTurnMax, turn * PresConst.Snake.WobbleTurnGain);
            float invLast = n > 1 ? 1f / (n - 1) : 0f;

            for (int k = 0; k < count; k++)
            {
                int i = indices[k];
                Vector2 p = snake.GetSegment(i);
                float t = i * invLast;

                if (i > 0 && n >= 3)
                {
                    Vector2 a = snake.GetSegment(i - 1);
                    Vector2 b = snake.GetSegment(Mathf.Min(n - 1, i + 1));
                    float tx = b.x - a.x;
                    float ty = b.y - a.y;
                    float tl = Mathf.Sqrt(tx * tx + ty * ty);
                    if (tl < PresConst.Snake.MinSegLen)
                    {
                        tx = 1f;
                        ty = 0f;
                        tl = 1f;
                    }
                    tx /= tl;
                    ty /= tl;

                    // 头尾摆幅小、中段大（envelope = sin(t·π)），相位沿身体递减
                    float envelope = Mathf.Sin(t * Mathf.PI);
                    float offset = amp * envelope * Mathf.Sin(phase - i * PresConst.Snake.WobblePhaseStep);
                    p = new Vector2(p.x - ty * offset, p.y + tx * offset);
                }

                outWorld[k] = SimSpace.ToWorld(p);
                outT[k] = t;
            }
            return count;
        }

        /// <summary>用默认上限生成渲染点。</summary>
        public static int BuildRenderPoints(Snake snake, Vector2[] outWorld, float[] outT, int[] indices)
        {
            return BuildRenderPoints(snake, outWorld, outT, indices, DefaultMaxPoints, DefaultDenseHead);
        }
    }

    /// <summary>
    /// 一条蛇的本帧配色缓存：主色 / 蛇头色 / 四段渐变。
    /// 玩法职责：颜色字符串只在"这一局的颜色变了"时解析一次（换一局 / 换皮肤），
    /// 每帧只做插值，满足性能硬约束里"颜色 / 渐变计算不要每帧重新解析字符串"。
    /// </summary>
    public struct SnakeSkin
    {
        /// <summary>缓存键（RosterEntry.Color 的原始字符串，比较引用即可发现变化）。</summary>
        public string Key;

        /// <summary>缓存键（角色皮肤 id，null = 无皮肤）。与 <see cref="Key"/> 一起判定是否重建。</summary>
        public string SkinKey;

        // Non-negative only for the six assigned web NPC styles; included in the per-snake cache key.
        public string HeadStyle;
        public PoseSnake.Core.DemonShopProduct Cosmetic;
        public int WebPaletteIndex;

        /// <summary>主色（光晕 / 眼睛 / 名字标签用）。</summary>
        public Color Main;

        /// <summary>蛇头底色（玩家取 PlayerColors.Head，AI 取主色提亮 0.26）。</summary>
        public Color HeadColor;

        /// <summary>身体四段渐变。</summary>
        public ColorRamp Body;

        /// <summary>是否真人（决定渐变是四段还是单色派生）。</summary>
        public bool IsPlayer;

        /// <summary>
        /// AI 颜色索引 0..7（彩色头底的 key 用它）；玩家 / 未知色为 -1。
        /// 从 `RosterEntry.Color` 反查，**不是渲染序号**。
        /// </summary>
        public int ColorIndex;

        /// <summary>构造 / 刷新一条蛇的配色。</summary>
        public static SnakeSkin Build(bool isPlayer, int playerIndex, Color main, string hex, bool forcePlayerRamp)
        {
            SnakeSkin s = default(SnakeSkin);
            s.IsPlayer = isPlayer;
            s.WebPaletteIndex = -1;
            s.Main = main;
            s.ColorIndex = isPlayer ? -1 : PresColor.AiColorIndex(hex);
            if (isPlayer || forcePlayerRamp)
            {
                s.Body = ColorRamp.Player(playerIndex);
                s.HeadColor = PresColor.Hex(GameConfig.Round.PlayerColors[
                    (playerIndex >= 0 && playerIndex < GameConfig.Round.PlayerColors.Length) ? playerIndex : 0].Head);
            }
            else
            {
                s.Body = ColorRamp.Ai(main);
                s.HeadColor = PresColor.Lighten(main, PresConst.Snake.HeadLighten);
            }
            return s;
        }
    }
}
