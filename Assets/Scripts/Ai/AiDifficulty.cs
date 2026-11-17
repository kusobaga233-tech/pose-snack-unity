using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Ai
{
    /// <summary>
    /// 难度系数派生出的五个能力维度（ai.js 的 think 开头，第 383~403 行）。
    /// 玩法职责：把这一个 0~1 的滑块翻译成「转向 / 反应间隔 / 感知与避让 / 进攻欲望 / 觅食精度」五组实际生效的系数；
    /// 每帧重算，所以拖滑块下一帧就生效，不需要重建 Brain、也不用重开一局。
    /// 注意：压迫强度（pressure）不在这里 —— 它由 TuningRules.ComputeAiPressure 统一算，见 Brain。
    /// </summary>
    public struct AiDifficulty
    {
        /// <summary>主难度系数（已夹到 Difficulty.LevelMin~LevelMax）。</summary>
        public float Level;

        /// <summary>走神失误频率系数（已夹到 MistakeMin~MistakeMax）；0 = 永不失误。</summary>
        public float MistakeRate;

        /// <summary>1 - 难度：0 = 满强度，1 = 最笨（所有"难度 0 时的值"都乘它）。</summary>
        public float Weak;

        /// <summary>转向因子 = TurnFloor + (1 - TurnFloor) × level；难度 0 → 0.34，难度 1 → 1.00。</summary>
        public float TurnFactor;

        /// <summary>两次决策之间的最短间隔（秒）= ReactionMaxSec × weak；难度 0 → 0.50，难度 1 → 每帧决策。</summary>
        public float ReactionSec;

        /// <summary>感知 / 避让基准倍率 = SenseFloor + (1 - SenseFloor) × level（还要再乘风格的 SenseMul）。</summary>
        public float SenseBase;

        /// <summary>进攻长度门槛基准 = AttackRatio + AttackBonus × weak；难度 0 → 3.65，难度 1 → 1.45。</summary>
        public float AttackRatioBase;

        /// <summary>瞄准抖动幅度 = AimNoiseMax × weak（弧度）；难度 1 → 0。</summary>
        public float AimNoise;

        /// <summary>「挑错食物」概率基准 = SloppyFoodMax × weak（再乘风格 SloppyMul）；难度 1 → 0。</summary>
        public float SloppyChance;

        /// <summary>额外延长锁定同一食物的秒数 = RetargetMaxSec × weak；难度 1 → 0。</summary>
        public float RetargetExtraSec;

        /// <summary>
        /// 每帧派生一次。所有公式逐条对应 ai.js 第 383~403 行；level / mistakeRate 的兜底与原型一致
        /// （非有限值退回 GameConfig 的默认值，而不是当成 0）。
        /// </summary>
        public static AiDifficulty Derive(Tuning tune)
        {
            AiDifficulty d;
            float lv = ResolveLevel(tune);
            d.Level = lv;
            d.MistakeRate = ResolveMistakeRate(tune);
            d.Weak = 1f - lv;
            d.TurnFactor = TurnFactorForLevel(lv);
            d.ReactionSec = GameConfig.Ai.Difficulty.ReactionMaxSec * d.Weak;
            d.SenseBase = SenseForLevel(lv);
            d.AttackRatioBase = GameConfig.Ai.AttackRatio + GameConfig.Ai.Difficulty.AttackBonus * d.Weak;
            d.AimNoise = GameConfig.Ai.Difficulty.AimNoiseMax * d.Weak;
            d.SloppyChance = GameConfig.Ai.Difficulty.SloppyFoodMax * d.Weak;
            d.RetargetExtraSec = GameConfig.Ai.Difficulty.RetargetMaxSec * d.Weak;
            return d;
        }

        /// <summary>取难度并夹到合法区间；非有限值（NaN / Infinity）退回默认难度。</summary>
        public static float ResolveLevel(Tuning tune)
        {
            float lv = IsFinite(tune.AiLevel) ? tune.AiLevel : GameConfig.Ai.Difficulty.Level;
            return MathUtil.Clamp(lv, GameConfig.Ai.Difficulty.LevelMin, GameConfig.Ai.Difficulty.LevelMax);
        }

        /// <summary>取失误频率并夹到合法区间；非有限值退回默认失误频率。</summary>
        public static float ResolveMistakeRate(Tuning tune)
        {
            float mr = IsFinite(tune.AiMistake) ? tune.AiMistake : GameConfig.Ai.Difficulty.MistakeRate;
            return MathUtil.Clamp(mr, GameConfig.Ai.Difficulty.MistakeMin, GameConfig.Ai.Difficulty.MistakeMax);
        }

        /// <summary>难度 → 转向能力倍率（ai.js 第 132~136 行 turnFactor）。难度 1 返回 1，与旧版完全一致。</summary>
        public static float TurnFactorForLevel(float level)
        {
            float lv = MathUtil.Clamp(
                IsFinite(level) ? level : GameConfig.Ai.Difficulty.Level,
                GameConfig.Ai.Difficulty.LevelMin,
                GameConfig.Ai.Difficulty.LevelMax);
            return GameConfig.Ai.Difficulty.TurnFloor + (1f - GameConfig.Ai.Difficulty.TurnFloor) * lv;
        }

        /// <summary>难度 → 感知 / 避让基准倍率（ai.js 第 398 行 senseFloor + (1 - senseFloor) × level）。</summary>
        public static float SenseForLevel(float level)
        {
            float lv = MathUtil.Clamp(
                IsFinite(level) ? level : GameConfig.Ai.Difficulty.Level,
                GameConfig.Ai.Difficulty.LevelMin,
                GameConfig.Ai.Difficulty.LevelMax);
            return GameConfig.Ai.Difficulty.SenseFloor + (1f - GameConfig.Ai.Difficulty.SenseFloor) * lv;
        }

        /// <summary>有限性判定（原型一律用 Number.isFinite 做兜底，这里保持同一口径）。</summary>
        public static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }
    }
}
