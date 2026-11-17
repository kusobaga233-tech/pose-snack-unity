namespace PoseSnake.Core
{
    /// <summary>
    /// 一次死亡裁决的成因。玩法职责：让世界层区分"谁弄死了谁"与"该给什么反馈"——
    /// 只有 HeadOnSwallow 要飘「吞并！」并走吞并收益，HeadOnTie 要额外飘「同归于尽」，
    /// Wall / SelfHit 没有任何凶手（不掉奖励），SideHit / BodyHit 的凶手拿正常击杀收益。
    /// </summary>
    public enum CollisionOutcome
    {
        /// <summary>头撞墙（世界边界内缩 Snake.WallPad）：无凶手，自己死。</summary>
        Wall = 0,

        /// <summary>头撞自己身体（玩家 skip 9 / 0.62，AI skip 12 / 0.45）：无凶手，自己死。</summary>
        SelfHit = 1,

        /// <summary>正面相撞且长短分明：长的吞并短的（Killer = 赢家，Eaten = true）。</summary>
        HeadOnSwallow = 2,

        /// <summary>正面相撞但等长：同归于尽（Killer = null，Eaten = false，双方各发一条）。</summary>
        HeadOnTie = 3,

        /// <summary>侧面相撞：主动撞过去的一方死（Killer = 被撞的一方）。</summary>
        SideHit = 4,

        /// <summary>头撞别人躯干（从对方第 2 节起判）：撞的人死（Killer = 身体所属的蛇）。</summary>
        BodyHit = 5
    }
}
