using PoseSnake.Config;
using PoseSnake.Core;
using UnityEngine;

namespace PoseSnake.Ai
{
    /// <summary>
    /// 一次防绕圈窗口结算的产物：是否命中、要不要把当前食物拉黑、拉黑到什么时候。
    /// 玩法职责：把「在绕圈」这个判断从 LoopGuard 传给 Brain，由 Brain 去改自己的目标引用（单方向依赖，不回环）。
    /// </summary>
    public struct LoopGuardResult
    {
        /// <summary>本窗口是否判出「在原地打转」。</summary>
        public bool Triggered;

        /// <summary>是否同时要求放弃当前目标（原来就有目标才会拉黑）。</summary>
        public bool DroppedTarget;

        /// <summary>被拉黑的食物 Id（DroppedTarget = true 时有效）。</summary>
        public int BlacklistedFoodId;

        /// <summary>拉黑截止时刻（秒，用游戏模拟时间）。</summary>
        public float BlacklistUntilSec;
    }

    /// <summary>
    /// 防绕圈检测（ai.js 第 232~281 行 updateLoopGuard）。
    /// 玩法职责：识别「AI 绕着一个够不着的食物越绕越小、最后咬到自己」并把意图从那个目标上松开 ——
    /// 用「窗口内累计转角很大 + 净位移 / 路程很小」判定，命中后进入一段近似直行的脱离期。
    /// 只看位移不行：长蛇转弯半径被限制到约 90px，绕大半圈时位移仍有一百多像素；
    /// 换成位移 / 路程比之后，直行 ≈ 1、90° 转弯 ≈ 0.9、掉头 ≈ 0.64、绕圈迅速掉到 0.3 以下。
    /// 本类只管窗口数学与脱离期计时，不碰 Brain 的目标 / 反应间隔 —— 那是 Brain 的事。
    /// </summary>
    public sealed class LoopGuard
    {
        /// <summary>窗口内累计转角（绝对值，抢左抢右都算）。</summary>
        private float _turn;

        /// <summary>窗口内有符号转角，决定脱离时往哪边把圈撑开。</summary>
        private float _signedTurn;

        /// <summary>窗口内走过的路程（速度积分，用来算「位移 / 路程」）。</summary>
        private float _path;

        private Vector2 _ref;
        private bool _hasRef;
        private float _checkAt;

        private float _prevHeading;
        private bool _hasPrevHeading;

        private float _escapeUntil;
        private int _escapeDir;
        private int _triggers;

        public LoopGuard()
        {
            _escapeDir = 1;
        }

        /// <summary>累计命中次数（重开一局不清零，供调试 / 事后分析）。</summary>
        public int Triggers
        {
            get { return _triggers; }
        }

        /// <summary>脱离期结束时刻（秒）；0 = 从没脱离过。</summary>
        public float EscapeUntil
        {
            get { return _escapeUntil; }
        }

        /// <summary>脱离方向：+1 = 顺着原来的顺时针，-1 = 逆时针（由窗口内有符号转角决定）。</summary>
        public int EscapeDir
        {
            get { return _escapeDir; }
        }

        /// <summary>当前是否处于脱离期（脱离期不选新目标、也不沿用旧指令）。</summary>
        public bool IsEscaping(float now)
        {
            return now < _escapeUntil;
        }

        /// <summary>
        /// 每帧累计并（每 WindowSec 秒）结算一次。必须放在「反应间隔」之前调用，
        /// 否则 AI 会一直沿用那条绕圈指令而不自觉（ai.js 第 447~450 行的顺序约束）。
        /// </summary>
        /// <param name="head">蛇头位置</param>
        /// <param name="heading">当前航向（弧度）</param>
        /// <param name="speed">当前速度（像素/秒）；取不到传 0，路程就只由位移体现</param>
        /// <param name="now">游戏模拟时间（秒）</param>
        /// <param name="dt">本帧物理步长（秒）</param>
        /// <param name="hasTarget">Brain 当前是否锁着食物</param>
        /// <param name="targetFoodId">被锁食物的 Id（hasTarget = false 时忽略）</param>
        public LoopGuardResult Update(
            Vector2 head, float heading, float speed, float now, float dt,
            bool hasTarget, int targetFoodId)
        {
            LoopGuardResult result;
            result.Triggered = false;
            result.DroppedTarget = false;
            result.BlacklistedFoodId = 0;
            result.BlacklistUntilSec = 0f;

            if (!GameConfig.Ai.AntiLoop.Enabled) return result;
            if (!(dt >= 0f)) dt = 0f;       // 负值 / NaN 当 0，避免 NaN 污染路程积分
            if (!(speed >= 0f)) speed = 0f; // 取不到速度 / NaN 时按 0 处理（路程只剩位移来源）

            // ---- 累计本帧实际转过的角（绝对值判绕圈，带符号定脱离方向）----
            if (_hasPrevHeading)
            {
                float d = MathUtil.NormAngle(heading - _prevHeading);
                _turn += Mathf.Abs(d);
                _signedTurn += d;
            }
            _prevHeading = heading;
            _hasPrevHeading = true;

            // ---- 累计路程：绕圈的本质是「路程很长但位移很短」----
            _path += speed * dt;

            // ---- 窗口初始化 ----
            if (!_hasRef)
            {
                _ref = head;
                _hasRef = true;
                _turn = 0f;
                _signedTurn = 0f;
                _path = 0f;
                _checkAt = now + GameConfig.Ai.AntiLoop.WindowSec;
                return result;
            }
            if (now < _checkAt) return result;

            float dx = head.x - _ref.x;
            float dy = head.y - _ref.y;
            float moved = Mathf.Sqrt(dx * dx + dy * dy);
            float turnedDeg = _turn * AiConstants.RadToDeg;
            // 路程太短（几乎没动）时比值不可信，按 1 处理 = 不判绕圈（ai.js 第 260 行）
            float ratio = _path > 1f ? moved / _path : 1f;

            if (turnedDeg > GameConfig.Ai.AntiLoop.TurnDeg && ratio < GameConfig.Ai.AntiLoop.PathRatio)
            {
                // 确实在绕圈：松手，别再追那个吃不到的目标
                _triggers++;
                _escapeUntil = now + GameConfig.Ai.AntiLoop.EscapeSec;
                // 顺着原来转的方向脱离（顺时针绕就顺时针放大半径），避免「先猛回头」那种突兀动作
                _escapeDir = _signedTurn >= 0f ? 1 : -1;
                if (hasTarget)
                {
                    result.DroppedTarget = true;
                    result.BlacklistedFoodId = targetFoodId;
                    result.BlacklistUntilSec = now + GameConfig.Ai.AntiLoop.BlacklistSec;
                }
                result.Triggered = true;
            }

            // 重新开窗
            _ref = head;
            _turn = 0f;
            _signedTurn = 0f;
            _path = 0f;
            _checkAt = now + GameConfig.Ai.AntiLoop.WindowSec;
            return result;
        }

        /// <summary>重开一局 / 复活：清掉窗口、脱离期与方向偏好，避免上一局的状态带进新一局（累计命中次数不清）。</summary>
        public void ResetForNewRound()
        {
            _turn = 0f;
            _signedTurn = 0f;
            _path = 0f;
            _hasRef = false;
            _checkAt = 0f;
            _hasPrevHeading = false;
            _escapeUntil = 0f;
            _escapeDir = 1;
        }
    }
}
