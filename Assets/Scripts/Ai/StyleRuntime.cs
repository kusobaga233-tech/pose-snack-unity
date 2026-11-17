using PoseSnake.Config;
// 风格类型是 GameConfig 的嵌套类（config.js 的 CONFIG.ai.styles.pool 项），别名只为少写一截限定名
using AiStyle = PoseSnake.Config.GameConfig.AiStyle;

namespace PoseSnake.Ai
{
    /// <summary>
    /// 风格的运行时口径：把「这一局没分到风格」也变成一个明确的乘数集合，而不是到处写 null 判断。
    /// 玩法职责：保证没有风格时 AI 行为与旧版逐位一致（ai.js 的 NEUTRAL_STYLE：全 1，只有追食权重是 0.55），
    /// 同时给 HUD / 结算提供稳定的 key 与中文标签。
    /// </summary>
    public static class StyleRuntime
    {
        /// <summary>
        /// 未分配到风格时的中性参数（ai.js 第 47~50 行 NEUTRAL_STYLE）。
        /// foodWeight 0.55 不是 1 —— 它是旧版合成方向时「追食物」的固定权重，风格系统才把它变成变量。
        /// </summary>
        public static readonly AiStyle Neutral = new AiStyle(
            "neutral", "中性",
            1f, 1f, 1f, 1f,
            1f, 1f, 0.55f, 1f, 1f);

        /// <summary>取可用的风格：null → 中性参数。Brain 里所有乘数都从返回对象读，不再判空。</summary>
        public static AiStyle Or(AiStyle style)
        {
            return style == null ? Neutral : style;
        }

        /// <summary>风格的内部键（"bold" 等）；没风格返回 "neutral"。体感日志 / 结算标签用。</summary>
        public static string KeyOf(AiStyle style)
        {
            return style == null ? Neutral.Key : style.Key;
        }

        /// <summary>风格的中文标签（"冒险" 等）；没风格返回 "中性"。HUD / 结算显示用。</summary>
        public static string LabelOf(AiStyle style)
        {
            return style == null ? Neutral.Label : style.Label;
        }
    }
}
