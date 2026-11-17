using UnityEngine;

namespace PoseSnake.Core
{
    /// <summary>
    /// 一条死亡记录：碰撞裁决层当场判定生死后交出来的"事实清单"。
    /// 玩法职责：让世界层不必再猜任何东西就能完成后续四件事 —— 散落尸体（BodyPoints）、
    /// 结算击杀收益（Killer / LoserLength / Eaten）、出飘字（Position + Victim.IsPlayer）、
    /// 触发屏幕反馈（Outcome 决定 Death 档还是 Kill 档）。这些字段在正文里都是必读项，不是可选项。
    /// </summary>
    public struct CollisionEvent
    {
        /// <summary>死亡成因（见 CollisionOutcome）。</summary>
        public CollisionOutcome Outcome;

        /// <summary>死者。此刻已经不可用：Alive = false、Length = 0、身体已清空。</summary>
        public ISnake Victim;

        /// <summary>凶手；null = 没有凶手（撞墙 / 自撞 / 同归于尽）。</summary>
        public ISnake Killer;

        /// <summary>
        /// true = 正面吞并（长的吃短的），世界层要飘「吞并！」并走吞并收益；
        /// false = 侧面撞人 / 撞进别人身体 / 无凶手，飘字口径按 Killer 是否为 null 区分。
        /// 恒有 Eaten ⇒ Killer != null。
        /// </summary>
        public bool Eaten;

        /// <summary>死者死亡瞬间的节数。击杀收益按它折算，必须在身体清空前读出，所以在这里带出来。</summary>
        public int LoserLength;

        /// <summary>死亡位置（撞墙时已收进世界边界内），飘字与爆点用它。</summary>
        public Vector2 Position;

        /// <summary>
        /// 死亡瞬间的身体节点快照（0 = 头）。尸体散落与死亡粒子要沿整条蛇身铺开，
        /// 而 Victim 的身体此刻已被清空，所以由裁决层顺手拷一份（一次死亡一次分配）。
        /// 散落采样直接用 Snake.SampleScatterPositions(BodyPoints, GameConfig.Food.ScatterMax, list)。
        /// </summary>
        public Vector2[] BodyPoints;
    }
}
