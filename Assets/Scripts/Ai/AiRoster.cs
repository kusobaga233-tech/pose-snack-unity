using System.Collections.Generic;
using PoseSnake.Config;
using PoseSnake.Core;
// 风格类型是 GameConfig 的嵌套类（config.js 的 CONFIG.ai.styles.pool 项），别名只为少写一截限定名
using AiStyle = PoseSnake.Config.GameConfig.AiStyle;

namespace PoseSnake.Ai
{
    /// <summary>
    /// 一只 AI 的两项个体差异（GDD 3.8-I）：
    /// Skill = 0.62~0.96 的转向能力（构造 Snake 时传 turnMul），SpeedMul = 1 ± SpeedJitter 的速度浮动。
    /// 玩法职责：把「AI 也不该完全同步」这件事做成一次性的、可复现的随机，交给世界层在建蛇之前取用。
    /// </summary>
    public struct AiIndividual
    {
        /// <summary>个体转向能力 0.62~0.96；世界层必须用它构造 Snake 的 turnMul（Brain 不会重复乘它）。</summary>
        public float Skill;

        /// <summary>个体速度浮动 1 ± SpeedJitter；世界层用它构造 Snake 的 speedMul。</summary>
        public float SpeedMul;

        /// <summary>
        /// 从指定的 AI 决策流里抽一次（消耗 2 个随机数：skill → speedMul，顺序固定）。
        /// 与 game.js 的 `speedMul: 1 - randRange(-1, 1) * speedJitter` 同式。
        /// </summary>
        public static AiIndividual Roll(DeterministicRng rng)
        {
            AiIndividual a;
            if (rng == null)
            {
                a.Skill = 1f;
                a.SpeedMul = 1f;
                return a;
            }
            a.Skill = rng.NextRange(GameConfig.Ai.SkillMin, GameConfig.Ai.SkillMax);
            a.SpeedMul = 1f - rng.NextRange(-1f, 1f) * GameConfig.Ai.SpeedJitter;
            return a;
        }
    }

    /// <summary>
    /// 每局开局的「随机分配」：风格（5 种性格）与 NPC 蛇头（9 款造型）两套**互相独立**的洗牌，加上个体差异抽取。
    /// 玩法职责：把 game.js 的 assignStyles / assignHeadStyles 抽成可复用的纯函数，供世界层在 reset 时调用一次；
    /// 随机只能走 DeterministicRng（单局流），禁止 Math.Random / UnityEngine.Random —— 否则同种子无法复现。
    /// </summary>
    public static class AiRoster
    {
        /// <summary>
        /// Fisher-Yates 洗牌（与 game.js 同序：i 从尾到头、j = floor(rand × (i+1))）。
        /// 消耗 items.Count - 1 个随机数；池子为空 / 只有 1 项时不消耗。
        /// </summary>
        public static void Shuffle<T>(IList<T> items, DeterministicRng rng)
        {
            if (items == null || rng == null) return;
            for (int i = items.Count - 1; i > 0; i--)
            {
                int j = (int)(rng.NextFloat() * (i + 1));
                // 浮点边界兜底：NextFloat 理论上 < 1，但夹一下保证永远不会越界
                if (j < 0) j = 0;
                else if (j > i) j = i;
                T tmp = items[i];
                items[i] = items[j];
                items[j] = tmp;
            }
        }

        /// <summary>
        /// 洗牌后按 pool[i % pool.Length] 顺次发给 aiCount 只 AI。
        /// 7 只 AI + 5 种风格 ⇒ 必然覆盖全部 5 种，其中 2 种各出现两次（GDD 3.8-II）。
        /// Styles.Enabled = false 时返回全 null（等于退回中性参数，与关掉风格开关等价）。
        /// </summary>
        public static AiStyle[] AssignStyles(DeterministicRng rng, int aiCount)
        {
            int n = aiCount < 0 ? 0 : aiCount;
            AiStyle[] result = new AiStyle[n];
            AiStyle[] source = GameConfig.Ai.Styles.Enabled ? GameConfig.Ai.Styles.Pool : null;
            if (source == null || source.Length == 0) return result;

            AiStyle[] pool = new AiStyle[source.Length];
            for (int i = 0; i < source.Length; i++) pool[i] = source[i];
            Shuffle(pool, rng);

            for (int i = 0; i < n; i++) result[i] = pool[i % pool.Length];
            return result;
        }

        /// <summary>用单局流（RngStreams.Round）分配风格 —— 世界层最常用的入口。</summary>
        public static AiStyle[] AssignStyles(int aiCount)
        {
            return AssignStyles(RngStreams.Round, aiCount);
        }

        /// <summary>
        /// 洗牌后顺次取前 aiCount 款蛇头造型：池子 9 款、AI 7 只 ⇒ 一局之内保证不重复，每局有 2 款缺席。
        /// 关掉开关（HeadStyle.Enabled 或 Tuning.HeadStyleOn）时返回全 null = 所有 AI 回到原版蛇头。
        /// 玩家蛇头不参与分配，所以调用方只需按 AI 顺序取用。
        /// </summary>
        public static string[] AssignHeadStyles(DeterministicRng rng, int aiCount, bool headStyleOn)
        {
            int n = aiCount < 0 ? 0 : aiCount;
            string[] result = new string[n];
            bool on = GameConfig.Ai.HeadStyle.Enabled && headStyleOn;
            string[] source = on ? GameConfig.Ai.HeadStyle.Pool : null;
            if (source == null || source.Length == 0) return result;

            string[] pool = new string[source.Length];
            for (int i = 0; i < source.Length; i++) pool[i] = source[i];
            Shuffle(pool, rng);

            for (int i = 0; i < n && i < pool.Length; i++) result[i] = pool[i];
            return result;
        }

        /// <summary>用单局流（RngStreams.Round）分配蛇头造型；headStyleOn 传 Tuning.HeadStyleOn。</summary>
        public static string[] AssignHeadStyles(int aiCount, bool headStyleOn)
        {
            return AssignHeadStyles(RngStreams.Round, aiCount, headStyleOn);
        }
    }
}
