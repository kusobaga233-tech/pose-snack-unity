using UnityEngine;

namespace PoseSnake.Ai
{
    /// <summary>
    /// ai.js 里以字面量写死、没有进 config.js 的内部常量（每条都标了出处行号，改之前先对照原型）。
    /// 玩法职责：把「调参面板上不该出现、但改动会直接改变 AI 行为」的固定数字集中到一处；
    /// 凡是 AiConfig / Tuning 里已经有的（难度维度、压迫档、自体避让、防绕圈、风格乘数、探路距离…）
    /// 一律不在这里出现第二份 —— 本文件只补 ai.js 的私有常量。
    /// </summary>
    public static class AiConstants
    {
        // ------------------------------------------------------------------
        // 中性参数：等价于改造前的 bend / extend 链路，用来锁住基线
        // ------------------------------------------------------------------

        /// <summary>
        /// AI 的转向能力倍率（ai.js 第 54 行的 AI_TURN_EASE = 0.72 + (1.32-0.72) × 0.62，玩家侧没有这个量，恒为 1）。
        ///
        /// **2026-11 重标：1.092 → 1.30。** 最小转弯半径改成"恒为 77px（3.5 × 基准身体半径）"之后，
        /// AI 的等效半径 = 77 / (个体 skill × TurnEase × 难度 TurnFactor)，按 0.62~0.96 的 skill 算是 81~126px，
        /// 而旧版固定角速度下只有约 30~46px —— 转弯能力掉了 2.5 倍，"看到再急转"这套躲让策略直接失效
        /// （实测：把它留在 1.092，撞墙 3.2 次/局、平均存活 22.4 秒；抬到 1.30 后同样 200 局撞墙回落到 5.2 之前
        /// 的总死亡从 28.5 降到 26.5，自撞占比同时从 25.5% 回到 31%）。
        /// 只补回丢掉的一部分（半径 68~106px，玩家是 77px），没有把 AI 变得比玩家更灵活：
        /// 只有 skill 最高的那一只（0.96 × 1.30 × 0.901 = 1.12）略高于玩家，与"难度拉满时本来就允许 AI 更灵活"一致。
        /// </summary>
        public const float TurnEase = 1.30f;

        /// <summary>AI_WOBBLE_GAIN（ai.js 第 59 行）：wobble = sin(phase) × amp × 该值；amp ≤ 0.75 ⇒ 幅度 ≤ 0.1125 弧度。</summary>
        public const float WobbleGain = 0.15f;

        // ------------------------------------------------------------------
        // 构造时一次性随机（ai.js 第 77~78 行）
        // ------------------------------------------------------------------

        /// <summary>航线摆动幅度下限（ai.js 第 78 行 randRange(0.35, 0.75)）。</summary>
        public const float WobbleAmpMin = 0.35f;

        /// <summary>航线摆动幅度上限。</summary>
        public const float WobbleAmpMax = 0.75f;

        /// <summary>摆动相位推进频率下限（ai.js 第 648 行 randRange(1.6, 2.6)）。</summary>
        public const float WobbleFreqMin = 1.6f;

        /// <summary>摆动相位推进频率上限。</summary>
        public const float WobbleFreqMax = 2.6f;

        // ------------------------------------------------------------------
        // 走神（ai.js 第 426 / 434 行）
        // ------------------------------------------------------------------

        /// <summary>回神后的走神冷却下限（ai.js 第 426 行 randRange(0.5, 1.4)）。</summary>
        public const float LapseCooldownMin = 0.5f;

        /// <summary>回神后的走神冷却上限。</summary>
        public const float LapseCooldownMax = 1.4f;

        /// <summary>打偏角下限比例：off = randRange(LapseTurnMax × 0.45, LapseTurnMax)（ai.js 第 434 行）。</summary>
        public const float LapseOffMinRatio = 0.45f;

        // ------------------------------------------------------------------
        // 反应间隔 / 目标锁定 / 瞄准抖动（ai.js 第 470 / 632 行）
        // ------------------------------------------------------------------

        /// <summary>目标锁定刷新间隔下限（ai.js 第 470 行 randRange(0.4, 0.9)）。</summary>
        public const float RetargetMin = 0.4f;

        /// <summary>目标锁定刷新间隔上限。</summary>
        public const float RetargetMax = 0.9f;

        /// <summary>瞄准偏置更换间隔下限（ai.js 第 632 行 randRange(0.45, 1.1)）。</summary>
        public const float AimBiasMinSec = 0.45f;

        /// <summary>瞄准偏置更换间隔上限。</summary>
        public const float AimBiasMaxSec = 1.1f;

        /// <summary>瞄准偏置插值速率（ai.js 第 634 行 clamp(dt × 6, 0, 1)）：目标值阶跃改为逼近，避免「啪」地跳一下。</summary>
        public const float AimBiasRate = 6f;

        // ------------------------------------------------------------------
        // 觅食 / 游走（ai.js 第 493 / 694~712 行）
        // ------------------------------------------------------------------

        /// <summary>「挑错食物」候选表容量（ai.js 第 694 / 698 行的 near 表 + 第 712 行的 1..5 序号）。</summary>
        public const int FoodCandidates = 6;

        /// <summary>游走角的随机漂移速率（ai.js 第 493 行 randRange(-1, 1) × dt × 1.6）。</summary>
        public const float WanderDriftPerSec = 1.6f;

        /// <summary>放弃远目标后朝世界外侧游走的随机偏角（ai.js 第 704 行 randRange(-0.7, 0.7)）。</summary>
        public const float WanderOutwardJitter = 0.7f;

        // ------------------------------------------------------------------
        // 前方探路 / 避让（ai.js 第 518~545 行）
        // ------------------------------------------------------------------

        /// <summary>近距离档探针 = probeDist × 0.55（ai.js 第 518 行两档探针的第一档）。</summary>
        public const float WallProbeNearMul = 0.55f;

        /// <summary>墙体安全边距在 WallPad 之外再加的量（ai.js 第 521 行 m = wallPad + 30）。</summary>
        public const float WallProbePadExtra = 30f;

        /// <summary>墙体回推量的除数（ai.js 第 522~525 行 (m - px) / 60）。</summary>
        public const float WallPushRange = 60f;

        /// <summary>
        /// 贴墙斥力的峰值权重：头贴到撞墙判定线时，径向斥力项在合成方向里的权重（距离越远平方衰减）。
        /// 与现有权重同一量级、但排在食物之后：食物 0.55~1.60、危险避让上限 2.2×sense（≈2.0），
        /// 本项峰值 1.5 —— 近墙时压得住食物（不然 AI 会贴边吃豆送到墙上），又低于满额危险避让
        ///（躲别人的身体仍是最高优先级）。距墙 100px 时只剩 0.51，AI 不会因为怕墙就不敢靠边吃。
        /// </summary>
        public const float WallAvoidGain = 1.5f;

        /// <summary>
        /// 他人身体斥力增益（ai.js 第 545 行 k = 1.6 × sense × …）。
        /// 2026-11 重标 1.6 → 2.4：撞别人躯干的判定从 17.2 涨到 44.3 之后，40px 处的斥力已经压不住
        /// 「追食物」那股 0.55~1.0 的权重（AI 会在"看得见"的距离上撞上去）。把近场斥力抬到 2.4，
        /// 配合 GameConfig.Ai.AvoidRadius 230 → 260，撞躯干 10.0 → 7.2 次/局；感知半径只放宽 13%，
        /// 所以 AI 不会整体变怂（互咬仍占 AI 死亡的 49%，近距采样率持平）。
        /// </summary>
        public const float HazardPushGain = 2.4f;

        /// <summary>「对方明显比自己长」的判定比例（ai.js 第 544 行 length > length × 1.15），畏强风格据此放大避让。</summary>
        public const float FleeBiggerRatio = 1.15f;

        /// <summary>危险点距离平方的下限（ai.js 第 537 行 d2 &lt; 1e-3 跳过，避免除零）。</summary>
        public const float HazardMinDist2 = 1e-3f;

        // ------------------------------------------------------------------
        // 主动进攻（ai.js 第 557~590 行）
        // ------------------------------------------------------------------

        /// <summary>进攻距离基数（ai.js 第 557 行 420 × (0.4 + 0.6 × level)）。</summary>
        public const float AttackRangeBase = 420f;

        /// <summary>进攻距离的难度下限系数（难度 0 时只剩 40%）。</summary>
        public const float AttackRangeFloor = 0.4f;

        /// <summary>进攻距离随难度的增量系数。</summary>
        public const float AttackRangeLevelGain = 0.6f;

        /// <summary>迎面检查的权重下限（ai.js 第 584 行 charge = 1 - hunt + hunt × (0.35 + 0.65 × …)）。</summary>
        public const float ChargeFloor = 0.35f;

        /// <summary>迎面检查的权重增量。</summary>
        public const float ChargeGain = 0.65f;

        // ------------------------------------------------------------------
        // 合成方向 / 大蛇守成（ai.js 第 590~634 行）
        // ------------------------------------------------------------------

        /// <summary>冲撞权重基数（ai.js 第 609 行 (0.8 + aggressionAdd × hunt) × …）。</summary>
        public const float AggressionBase = 0.8f;

        /// <summary>冲撞权重的难度下限系数（难度 0 时只剩 25%）。</summary>
        public const float AggressionFloor = 0.25f;

        /// <summary>冲撞权重随难度的增量系数。</summary>
        public const float AggressionLevelGain = 0.75f;

        /// <summary>避让向量参与合成的阈值（ai.js 第 600 行 avLen &gt; 0.05）。</summary>
        public const float AvoidMixThreshold = 0.05f;

        /// <summary>避让权重上限（ai.js 第 604 行 clamp(avLen, 0, 2.2)）。</summary>
        public const float AvoidWeightMax = 2.2f;

        /// <summary>单帧最大转向幅度（ai.js 第 621 行 maxDelta = 1.6，约 92°）：只做防反号的宽兜底。</summary>
        public const float MaxDeltaPerFrame = 1.6f;

        /// <summary>「大蛇守成」的长度跨度：额外 (length - StartSegments) / 60 归一（ai.js 第 396 行硬编码 60）。</summary>
        public const float MaturitySpanSegments = 60f;

        /// <summary>守成对自体避让强度的加成（ai.js 第 403 行 + 0.35 × maturity）。</summary>
        public const float MaturityGuardAdd = 0.35f;

        /// <summary>守成对墙体推力的加成（ai.js 第 512 行 × (1 + 0.40 × maturity)）。</summary>
        public const float MaturityWallPushAdd = 0.40f;

        /// <summary>守成对避让权重的加成（ai.js 第 604 行 × (1 + 0.50 × maturity)）。</summary>
        public const float MaturityAvoidAdd = 0.50f;

        /// <summary>守成对冲撞权重的削减（ai.js 第 590 行 × (1 - 0.60 × maturity)）。</summary>
        public const float MaturityChargeCut = 0.60f;

        // ------------------------------------------------------------------
        // 意图平滑（ai.js 第 354 行）
        // ------------------------------------------------------------------

        /// <summary>指令角一阶低通时间常数 τ = 0.09 秒（ai.js 第 354 行 1 - exp(-dt / 0.09)）。</summary>
        public const float LowpassTau = 0.09f;

        // ------------------------------------------------------------------
        // 脱离绕圈（ai.js 第 484 行）
        // ------------------------------------------------------------------

        /// <summary>
        /// 「背对最近身体节」与当前航向的最大夹角（ai.js 第 484 行 &lt; 1.2 才采用）。
        /// 超过它就说明身体在正后方，此时沿航向直行更合理，不做突兀回头。
        /// </summary>
        public const float EscapeKeepHeadingMax = 1.2f;

        // ------------------------------------------------------------------
        // 最近身体节搜索（ai.js 第 330 行）
        // ------------------------------------------------------------------

        /// <summary>从第 6 节开始找最近身体节：太靠前的颈部必然跟着自己走，做方位参考会让蛇一直往回缩。</summary>
        public const int NearestBodySkip = 6;

        /// <summary>身体节点采样步长。</summary>
        public const int NearestBodyStep = 2;

        // ------------------------------------------------------------------
        // 自体避让的滞回与「两侧堵死」（ai.js 第 201~219 行）
        // ------------------------------------------------------------------

        /// <summary>滞回阈值：上次躲的那侧还留着七成余量就继续躲（ai.js 第 201/202 行 × 0.7）。</summary>
        public const float SelfAvoidHysteresis = 0.7f;

        /// <summary>两侧都堵时的偏转比例（ai.js 第 219 行 × 0.35）：宁可小幅让开，让上层去直行脱离。</summary>
        public const float SelfAvoidStuckRatio = 0.35f;

        // ------------------------------------------------------------------
        // 单位换算
        // ------------------------------------------------------------------

        /// <summary>弧度 → 角度（ai.js 第 259 行 loopTurn × 180 / PI），防绕圈判据用的是角度。</summary>
        public const float RadToDeg = 180f / Mathf.PI;
    }
}
