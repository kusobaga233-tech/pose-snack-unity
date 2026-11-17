using PoseSnake.Config;
using PoseSnake.Core;
using UnityEngine;

namespace PoseSnake.Ai
{
    /// <summary>
    /// 自体避让（ai.js 第 146~220 行 selfClearance / selfEscape）。
    /// 玩法职责：AI 绕小圈时头会追上自己的身体节 —— 沿目标方向做一次短前瞻，近处有自己的身体就改选一条不撞的航线。
    /// 不是「禁止自撞」：两侧都堵死时只偏转 35%，走神期间不调用它，转向角速度上限也在蛇实体里，
    /// 所以偶尔照样会咬到自己（GDD 3.8-VI 的 30% 自撞率基线就是靠这个「会失败」的设计保住的）。
    /// 与旧版的三点差异（都是为了消除「突然拐弯」和「越绕越紧」）：
    /// 1) 判据用可比较的裕量（Clearance），不是布尔短路；
    /// 2) 两侧都通时选偏离当前航向更小的一侧，并带滞回，避免左右来回摆（实测无滞回时每秒反转 7~9 次）；
    /// 3) 两侧都堵时只取偏转的 35%，不做大角度掉头（旧版恒向同侧满舵会让长蛇一旦进圈就越转越紧）。
    /// </summary>
    public sealed class SelfAvoidance
    {
        /// <summary>上次往哪一侧躲（+1 = angle + turn，-1 = angle - turn），滞回用。</summary>
        private int _side;

        /// <summary>改写方向的累计次数（调试用，重开一局不清零）。</summary>
        private int _hits;

        /// <summary>其中「两侧都堵、无路可走」的次数。</summary>
        private int _stuck;

        public SelfAvoidance()
        {
            _side = 1;
        }

        /// <summary>上一次的避让偏向（+1 / -1）。</summary>
        public int Side
        {
            get { return _side; }
        }

        /// <summary>自体避让改写方向的累计次数。</summary>
        public int EscapeHits
        {
            get { return _hits; }
        }

        /// <summary>两侧都堵死的累计次数。</summary>
        public int EscapeStuck
        {
            get { return _stuck; }
        }

        /// <summary>
        /// 量一个朝向前方「离自己身体多近」：返回沿航线范围内最近身体点的垂距，没有则返回 +∞。数值越小越危险。
        /// 与旧的 blocked() 不同，它不短路返回，而是给出可以互相比较的裕量，
        /// 用来在几条候选航线里挑「比较不危险」的那条，而不是硬掰到某个方向。
        /// </summary>
        /// <param name="snake">自己</param>
        /// <param name="angle">待检查的绝对朝向（弧度）</param>
        public static float Clearance(ISnake snake, float angle)
        {
            if (snake == null) return float.PositiveInfinity;

            int n = snake.Length;
            if (n <= 0) return float.PositiveInfinity;

            Vector2 head = snake.Head;
            float dx = Mathf.Cos(angle);
            float dy = Mathf.Sin(angle);
            float lookAhead = GameConfig.Ai.SelfAvoid.LookAhead;
            float best = float.PositiveInfinity;

            for (int k = GameConfig.Ai.SelfAvoid.Skip; k < n; k += GameConfig.Ai.SelfAvoid.Step)
            {
                Vector2 p = snake.GetSegment(k);
                float vx = p.x - head.x;
                float vy = p.y - head.y;
                float along = vx * dx + vy * dy;              // 沿朝向的投影
                if (along < 0f || along > lookAhead) continue;
                float side = Mathf.Abs(vx * dy - vy * dx);    // 到航线的垂距
                if (side < best) best = side;
            }
            return best;
        }

        /// <summary>
        /// 自体避让：沿 angle 方向做一次短前瞻，若近处有自己的身体，就在左转 / 右转两条候选里挑一条更空的航线。
        /// 危险半径随身体粗细缩放：细蛇不必为几十像素外的身体急转，粗蛇则需要更早开始让。
        /// </summary>
        /// <param name="snake">自己</param>
        /// <param name="angle">待检查的绝对朝向（弧度）</param>
        /// <param name="guard">避让强度 0~1（0 = 完全不避让，用于难度 ≤ 0.5 的旧版对照）</param>
        /// <returns>修正后的绝对朝向</returns>
        public float Escape(ISnake snake, float angle, float guard)
        {
            if (snake == null) return angle;
            if (!GameConfig.Ai.SelfAvoid.Enabled || guard <= 0f) return angle;

            // 危险半径随身体粗细缩放（ai.js 第 183 行）
            float dangerR = Mathf.Max(GameConfig.Ai.SelfAvoid.DangerRMin, snake.Radius * GameConfig.Ai.SelfAvoid.DangerMul);

            // 前方够空：原样放行（绝大多数帧走这里，不做第二次前瞻）
            if (Clearance(snake, angle) >= dangerR) return angle;
            _hits++;

            float turn = GameConfig.Ai.SelfAvoid.EscapeTurn * guard;
            float cw = MathUtil.NormAngle(angle + turn);
            float ccw = MathUtil.NormAngle(angle - turn);
            float clrCw = Clearance(snake, cw);
            float clrCcw = Clearance(snake, ccw);
            bool cwOk = clrCw >= dangerR;
            bool ccwOk = clrCcw >= dangerR;
            int side = _side != 0 ? _side : 1;

            if (cwOk && ccwOk)
            {
                // 滞回：上次往那边躲、且那侧还有七成余量，就继续躲。
                // 没有滞回时两侧「差不多空」会逐帧来回挑，视觉上就是蛇头左右抽搐。
                if (side > 0 && clrCw >= clrCcw * AiConstants.SelfAvoidHysteresis) return cw;
                if (side < 0 && clrCcw >= clrCw * AiConstants.SelfAvoidHysteresis) return ccw;
                // 两侧差太多：重新选，仍优先偏向更接近当前航向的一侧
                float dCw = Mathf.Abs(MathUtil.NormAngle(cw - snake.Heading));
                float dCcw = Mathf.Abs(MathUtil.NormAngle(ccw - snake.Heading));
                bool goCw = dCw <= dCcw;
                _side = goCw ? 1 : -1;
                return goCw ? cw : ccw;
            }
            if (cwOk)
            {
                _side = 1;
                return cw;
            }
            if (ccwOk)
            {
                _side = -1;
                return ccw;
            }

            // 两侧都堵：只有这一条路。偏转砍到 35% 并记住方向，
            // 不在这里做大角度掉头（旧版恒向同侧满舵，长蛇一旦进圈会被锁死、越转越紧）。
            bool stuckCw = clrCw >= clrCcw;
            _side = stuckCw ? 1 : -1;
            _stuck++;
            float target = stuckCw ? cw : ccw;
            return MathUtil.NormAngle(angle + MathUtil.NormAngle(target - angle) * AiConstants.SelfAvoidStuckRatio);
        }

        /// <summary>重开一局 / 复活：清掉左右偏好（累计次数保留，它们是调试统计）。</summary>
        public void ResetForNewRound()
        {
            _side = 1;
        }

        /// <summary>清空累计统计（自动化用例比较前后差值时用）。</summary>
        public void ResetStats()
        {
            _hits = 0;
            _stuck = 0;
        }
    }
}
