using PoseSnake.Core;

namespace PoseSnake.Ai
{
    /// <summary>
    /// AI 决策随机流的来源：每只 AI 一条独立的 DeterministicRng，与食物流 / 道具流 / 单局流完全隔离。
    /// 玩法职责：保证「同种子 ⇒ 同一局 AI 行为完全可复现」，且某只 AI 多活几帧、多抽几次随机
    /// 不会扰动别的 AI 或食物分布 —— 这是 30% 自撞率基线与所有统计对照的前提。
    /// 为什么不用 RngStreams.Round 直接当决策流：洗牌（每局一次）和逐帧决策（每秒几十次）共用一条流，
    /// 会让「这一局第几帧」决定风格组合，开局逻辑一改就再也对不上历史数据。
    /// </summary>
    public static class AiRandomStreams
    {
        /// <summary>
        /// AI 决策流基种子。必须与 RngStreams 的三条流（食物 0x2545F491 / 道具 0x9E3779B9 / 单局 0x51ED270B）
        /// 都不同，否则会出现「同一条流被用两遍」的隐性相关。
        /// </summary>
        public const uint DecisionBaseSeed = 0x6D2B79F5u;

        /// <summary>id 派生用的 32 位黄金比例常数（与 RngStreams.RoundSeedFor 同一手法，等价 JS 的 Math.imul）。</summary>
        private const uint IdHashStride = 2654435761u;

        /// <summary>
        /// 第 roundIndex 局、第 snakeId 条蛇的决策流。
        /// 种子 = DecisionBaseSeed ^ RoundSeedFor(roundIndex) ^ (snakeId × 2654435761)（32 位回绕）。
        /// 同一 (roundIndex, snakeId) 必然得到同一条流；换局 / 换蛇必然不同。
        /// </summary>
        public static DeterministicRng CreateDecisionStream(int roundIndex, int snakeId)
        {
            return CreateDecisionStream(RngStreams.RoundSeedFor(roundIndex), snakeId);
        }

        /// <summary>同上，但直接给单局流的种子（世界层自己做种子派生时用）。</summary>
        public static DeterministicRng CreateDecisionStream(uint roundSeed, int snakeId)
        {
            unchecked
            {
                uint seed = DecisionBaseSeed ^ roundSeed ^ ((uint)snakeId * IdHashStride);
                // DeterministicRng 自己会把 0 换成非零态，这里不必特判；保持一行以便回放对照
                return new DeterministicRng(seed);
            }
        }
    }
}
