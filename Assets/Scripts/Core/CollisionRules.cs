using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;

namespace PoseSnake.Core
{
    /// <summary>
    /// 碰撞裁决：墙 → 自撞 → 头撞头 → 撞别人躯干，顺序与判定式逐条照搬 game.js 的 resolveCollisions。
    /// 玩法职责：每帧运动之后调一次 Resolve，它当场判定生死（调用 ISnake.Kill）并把每次死亡打包成 CollisionEvent；
    /// 散落食物 / 击杀收益 / 飘字 / 特效全部留给世界层按事件顺序结算 —— 本类不成长、不加击杀数、不碰表现。
    /// 玩家与 AI 走同一套判定：唯一的差别是自撞扫描的 skip / 半径倍率（GDD 3.5 明确只对 AI 宽容）。
    /// </summary>
    public static class CollisionRules
    {
        /// <summary>
        /// 玩家自撞：从第 9 节开始扫（前 8 节必然贴着头，算进去等于刚出生就死）。
        /// 这两个值不在 config.js 里 —— 原型是 snake.js hitSelf(skip = 9, radiusMul = 0.62) 的默认参数。
        /// </summary>
        public const int PlayerSelfHitSkip = 9;

        /// <summary>玩家自撞判定半径 = 当前半径 × 0.62。</summary>
        public const float PlayerSelfHitRadiusMul = 0.62f;

        /// <summary>撞别人躯干的判定半径 = 对方当前半径 × 0.78（略小于视觉，给体感操作留容错）。</summary>
        public const float BodyHitRadiusMul = 0.78f;

        /// <summary>撞别人躯干从第 2 节开始扫（第 1 节基本都落在对方头部判定圈里）。</summary>
        public const int BodyHitSkip = 2;

        private static readonly Vector2[] EmptyBody = new Vector2[0];

        // ------------------------------------------------------------------
        // 入口
        // ------------------------------------------------------------------

        /// <summary>
        /// 裁决一帧的全部碰撞。events 会被先清空再按发生顺序填充（世界层复用同一个 List，避免每帧分配）。
        /// 复活倒计时用 GameConfig 的玩家 / AI 值；需要别的时长用下面那个重载。
        /// </summary>
        public static void Resolve(IReadOnlyList<ISnake> snakes, List<CollisionEvent> events)
        {
            Resolve(snakes, events, GameConfig.Player.RespawnDelay, GameConfig.Ai.RespawnDelay);
        }

        /// <summary>同 Resolve，但显式指定复活倒计时（离线统计 / 自动化用例用）。</summary>
        public static void Resolve(
            IReadOnlyList<ISnake> snakes,
            List<CollisionEvent> events,
            float playerRespawnSec,
            float aiRespawnSec)
        {
            if (snakes == null || events == null) return;
            events.Clear();

            ResolveWallAndSelf(snakes, events, playerRespawnSec, aiRespawnSec);
            ResolveHeadOn(snakes, events, playerRespawnSec, aiRespawnSec);
            ResolveBodyHit(snakes, events, playerRespawnSec, aiRespawnSec);
        }

        // ------------------------------------------------------------------
        // 判定量：全部只从这里出，别处不许再写一遍 2.05 / 0.78 / 9 / 0.62
        // ------------------------------------------------------------------

        /// <summary>头部判定圈半径 =（双方半径平均值）× Collide.HeadRadius(2.05)。</summary>
        public static float HeadZoneRadius(ISnake a, ISnake b)
        {
            if (a == null || b == null) return 0f;
            return (a.Radius + b.Radius) * 0.5f * GameConfig.Collide.HeadRadius;
        }

        /// <summary>撞别人躯干的判定半径 = 对方当前半径 × 0.78（跟随体型：大蛇身体更粗，绕它要留更多空间）。</summary>
        public static float BodyHitRadius(ISnake other)
        {
            return other == null ? 0f : other.Radius * BodyHitRadiusMul;
        }

        /// <summary>自撞扫描起点：玩家 9，AI 12（GameConfig.Ai.SelfHit.Skip）。</summary>
        public static int SelfHitSkip(ISnake snake)
        {
            if (snake == null) return PlayerSelfHitSkip;
            return snake.IsPlayer ? PlayerSelfHitSkip : GameConfig.Ai.SelfHit.Skip;
        }

        /// <summary>自撞判定半径倍率：玩家 0.62，AI 0.45（GameConfig.Ai.SelfHit.RadiusMul）。</summary>
        public static float SelfHitRadiusMul(ISnake snake)
        {
            if (snake == null) return PlayerSelfHitRadiusMul;
            return snake.IsPlayer ? PlayerSelfHitRadiusMul : GameConfig.Ai.SelfHit.RadiusMul;
        }

        /// <summary>按蛇的身份（玩家 / AI）取规则的自撞判定。</summary>
        public static bool HitSelf(ISnake snake)
        {
            if (snake == null) return false;
            return HitSelf(snake, SelfHitSkip(snake), SelfHitRadiusMul(snake));
        }

        /// <summary>
        /// 自撞判定：头 vs 第 skip 节起的每一节，距离平方 &lt; (Radius × radiusMul)²。
        /// 半径按当前节数取（越长越粗），与视觉、头撞头、撞身共用同一条曲线。
        /// </summary>
        public static bool HitSelf(ISnake snake, int skip, float radiusMul)
        {
            if (snake == null) return false;
            int n = snake.Length;
            if (n <= 1) return false;

            Vector2 h = snake.Head;
            float r = snake.Radius * radiusMul;
            float r2 = r * r;
            // skip = 0 会让"头 vs 头"恒成立，这里兜到 1（正常调用只有 9 / 12）
            int from = skip < 1 ? 1 : skip;
            for (int i = from; i < n; i++)
            {
                Vector2 p = snake.GetSegment(i);
                if (MathUtil.Dist2(h.x, h.y, p.x, p.y) < r2) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------
        // 阶段 1：墙 + 自撞
        // ------------------------------------------------------------------

        /// <summary>
        /// 头撞墙 / 头撞自己身体 → 死，无凶手。
        /// 免疫期（复活无敌 / 吞并后 500ms / 静止保护）内完全不参与致死判定。
        /// </summary>
        private static void ResolveWallAndSelf(
            IReadOnlyList<ISnake> snakes,
            List<CollisionEvent> events,
            float playerRespawnSec,
            float aiRespawnSec)
        {
            for (int i = 0; i < snakes.Count; i++)
            {
                ISnake s = snakes[i];
                if (s == null || !s.Alive || s.Immune) continue;

                bool wall = s.HitWall();
                bool self = HitSelf(s);
                if (!wall && !self) continue;

                // 死亡瞬间把头收进世界内：尸体散落点、飘字、镜头都停在一个合法位置
                s.ClampToWorld();
                KillSnake(events, s, null, false,
                    wall ? CollisionOutcome.Wall : CollisionOutcome.SelfHit,
                    playerRespawnSec, aiRespawnSec);
            }
        }

        // ------------------------------------------------------------------
        // 阶段 2：头撞头（按撞击角度裁决）
        // ------------------------------------------------------------------

        /// <summary>
        /// 头撞头：判定圈 = 双方半径均值 × 2.05（两条大蛇靠近时判定自然变大，小蛇贴着大蛇侧边过也不会被单方面放大成必撞）。
        /// charge = 各自朝向与"指向对方"的夹角余弦：双方都 ≥ 0.55（约 57°）算正面相撞 → 长的吞并短的、等长同归于尽；
        /// 否则算侧面相撞 → 更主动地撞过去的一方死，被撞的一方记一次击杀。
        /// </summary>
        private static void ResolveHeadOn(
            IReadOnlyList<ISnake> snakes,
            List<CollisionEvent> events,
            float playerRespawnSec,
            float aiRespawnSec)
        {
            float headOnCos = GameConfig.Collide.HeadOnCos;

            for (int i = 0; i < snakes.Count; i++)
            {
                ISnake a = snakes[i];
                if (a == null || !a.Alive || a.Immune) continue;

                for (int j = i + 1; j < snakes.Count; j++)
                {
                    ISnake b = snakes[j];
                    if (b == null || !b.Alive || b.Immune) continue;
                    // 本帧内 a 可能已经被别人吃掉：原型在内层条件里重判 a.alive，这里等价地直接跳出
                    if (!a.Alive) break;

                    Vector2 ha = a.Head;
                    Vector2 hb = b.Head;
                    float headR = HeadZoneRadius(a, b);
                    if (MathUtil.Dist2(ha.x, ha.y, hb.x, hb.y) > headR * headR) continue;

                    float dx = hb.x - ha.x;
                    float dy = hb.y - ha.y;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    // 两头顶在同一个点上：方向不可判，交给躯干判定去收
                    if (d < 1e-6f) continue;

                    float nx = dx / d;
                    float ny = dy / d;
                    // 1 = 正对着对方冲，0 = 横穿，-1 = 背着对方
                    float aCharge = Mathf.Cos(a.Heading) * nx + Mathf.Sin(a.Heading) * ny;
                    float bCharge = Mathf.Cos(b.Heading) * (-nx) + Mathf.Sin(b.Heading) * (-ny);

                    if (aCharge >= headOnCos && bCharge >= headOnCos)
                    {
                        // ===== 正面相撞：长度决胜 =====
                        if (a.Length == b.Length)
                        {
                            if (GameConfig.Collide.EvenLengthBothDie)
                            {
                                // 同归于尽：谁都没吃到，双方都没有凶手，不掉奖励
                                KillSnake(events, a, null, false, CollisionOutcome.HeadOnTie, playerRespawnSec, aiRespawnSec);
                                KillSnake(events, b, null, false, CollisionOutcome.HeadOnTie, playerRespawnSec, aiRespawnSec);
                            }
                            // EvenLengthBothDie = false 时视为擦身而过，两边都活着
                        }
                        else if (a.Length > b.Length)
                        {
                            KillSnake(events, b, a, true, CollisionOutcome.HeadOnSwallow, playerRespawnSec, aiRespawnSec);
                        }
                        else
                        {
                            KillSnake(events, a, b, true, CollisionOutcome.HeadOnSwallow, playerRespawnSec, aiRespawnSec);
                        }
                    }
                    else
                    {
                        // ===== 侧面相撞：主动撞人的一方死（相等时判 b 主动，与原型一致）=====
                        if (aCharge > bCharge)
                        {
                            KillSnake(events, a, b, false, CollisionOutcome.SideHit, playerRespawnSec, aiRespawnSec);
                        }
                        else
                        {
                            KillSnake(events, b, a, false, CollisionOutcome.SideHit, playerRespawnSec, aiRespawnSec);
                        }
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        // 阶段 3：头撞别人躯干
        // ------------------------------------------------------------------

        /// <summary>
        /// 头撞别人躯干 → 撞的人死，身体所属的蛇记一次击杀（这就是"逼对手撞进自己身体"的围杀口径）。
        /// 对方头部判定圈内的身体节由阶段 2 裁决，这里跳过，否则一次接触会死两次。
        /// 对方是否免疫不影响判定：免疫的蛇自己撞不死，但它的身体照样能撞死别人（原型如此）。
        /// </summary>
        private static void ResolveBodyHit(
            IReadOnlyList<ISnake> snakes,
            List<CollisionEvent> events,
            float playerRespawnSec,
            float aiRespawnSec)
        {
            for (int i = 0; i < snakes.Count; i++)
            {
                ISnake s = snakes[i];
                if (s == null || !s.Alive || s.Immune) continue;

                Vector2 h = s.Head;
                for (int j = 0; j < snakes.Count; j++)
                {
                    ISnake other = snakes[j];
                    if (other == null || ReferenceEquals(other, s) || !other.Alive) continue;

                    // 我的头已进入对方头部判定圈 → 这段关系归头撞头裁决
                    // 注意这里用的是"对方半径 × 2.05"（单边），不是阶段 2 的双方均值
                    float zoneR = other.Radius * GameConfig.Collide.HeadRadius;
                    Vector2 oh = other.Head;
                    if (MathUtil.Dist2(h.x, h.y, oh.x, oh.y) < zoneR * zoneR) continue;

                    float bodyR = BodyHitRadius(other);
                    float bodyR2 = bodyR * bodyR;
                    int n = other.Length;
                    bool hit = false;
                    for (int k = BodyHitSkip; k < n; k++)
                    {
                        Vector2 p = other.GetSegment(k);
                        if (MathUtil.Dist2(h.x, h.y, p.x, p.y) < bodyR2)
                        {
                            hit = true;
                            break;
                        }
                    }
                    if (!hit) continue;

                    KillSnake(events, s, other, false, CollisionOutcome.BodyHit, playerRespawnSec, aiRespawnSec);
                    // s 已死，本帧不再检查它与其余蛇的躯干关系
                    break;
                }
            }
        }

        // ------------------------------------------------------------------
        // 死亡落地
        // ------------------------------------------------------------------

        /// <summary>
        /// 判定死亡：先拷出输家的节数 / 头部 / 整条身体（Kill 会清空它们），再切换状态、记一次死亡、产出事件。
        /// 击杀后的 500ms 无敌在这里立刻挂上：它会影响同一帧后续的头撞头判定（原型也是当场挂）。
        /// 成长 / 击杀数 / 飘字属于奖励账，由世界层按事件顺序结算 —— 见 CollisionEvent 的字段说明。
        /// </summary>
        private static void KillSnake(
            List<CollisionEvent> events,
            ISnake victim,
            ISnake killer,
            bool eaten,
            CollisionOutcome outcome,
            float playerRespawnSec,
            float aiRespawnSec)
        {
            if (victim == null || !victim.Alive) return;

            int loserLen = victim.Length;
            Vector2 pos = victim.Head;
            Vector2[] body = SnapshotBody(victim);
            // 与原型一致：凶手必须活着、且不能是死者自己，才算一次击杀
            ISnake winner = (killer != null && !ReferenceEquals(killer, victim) && killer.Alive) ? killer : null;

            victim.Kill(victim.IsPlayer ? playerRespawnSec : aiRespawnSec);

            CollisionEvent evt = new CollisionEvent();
            evt.Outcome = outcome;
            evt.Victim = victim;
            evt.Killer = winner;
            evt.Eaten = eaten && winner != null;
            evt.LoserLength = loserLen;
            evt.Position = pos;
            evt.BodyPoints = body;
            events.Add(evt);

            // 死亡次数是裁决的副产品（谁死谁 +1），这里当场记账，世界层不要再加一次；
            // 击杀数不在这里加 —— 它与成长 / 收益结算绑定，属于世界层的奖励账。
            victim.Deaths++;

            if (winner != null)
            {
                // 击杀后的 500ms 无敌必须在裁决阶段挂上：它会影响同一帧后续的头撞头判定
                winner.SetImmune(GameConfig.Snake.KillReward.ImmunityMs * 0.001f);
            }
        }

        private static Vector2[] SnapshotBody(ISnake snake)
        {
            int n = snake.Length;
            if (n <= 0) return EmptyBody;
            Vector2[] pts = new Vector2[n];
            for (int i = 0; i < n; i++) pts[i] = snake.GetSegment(i);
            return pts;
        }
    }
}
