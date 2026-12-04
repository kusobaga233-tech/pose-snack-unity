namespace PoseSnake.Core
{
    /// <summary>
    /// 一次死亡裁决的成因。玩法职责：让世界层区分"谁弄死了谁"与"该给什么反馈"——
    /// 只有 HeadOnSwallow 要飘「吞并！」并走吞并收益，HeadOnTie 要额外飘「同归于尽」，
    /// Wall / SelfHit 没有任何凶手（不掉奖励），SideHit / BodyHit 的凶手拿正常击杀收益。
    /// </summary>
    public enum CollisionOutcome
    {
        /// <summary>头撞墙（判定线 = Snake.WallPad + 头视觉半径 1.12r）：无凶手，自己死（「撞墙即死」关掉时玩家只贴墙）。</summary>
        Wall = 0,

        /// <summary>
        /// 头撞自己身体（判定半径 = 当前身体半径 × 0.95；扫描起点只看 SelfHit.Skip：玩家第 9 节、AI 第 12 节）：
        /// 无凶手。**玩家与 AI 自撞都免死**，所以自撞免死之后本枚举**不再产出**（保留只为枚举值 / 旧录像兼容），
        /// 重叠只留 [SelfHit] 诊断；同时撞墙时按 Wall 结算。
        /// </summary>
        SelfHit = 1,

        /// <summary>正面相撞且长短分明：长的吞并短的（Killer = 赢家，Eaten = true）。</summary>
        HeadOnSwallow = 2,

        /// <summary>正面相撞但等长：同归于尽（Killer = null，Eaten = false，双方各发一条）。</summary>
        HeadOnTie = 3,

        /// <summary>侧面相撞：主动撞过去的一方死（Killer = 被撞的一方）。</summary>
        SideHit = 4,

        /// <summary>头撞别人躯干（从对方第 2 节起判）：撞的人死（Killer = 身体所属的蛇）。</summary>
        BodyHit = 5,

        /// <summary>单向主动撞向带刺对手，本会吞并而改判为被反杀；仅算普通击杀。</summary>
        PoisonSpike = 6
    }
}
