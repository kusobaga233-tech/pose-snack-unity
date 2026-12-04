namespace PoseSnake.Core
{
    /// <summary>
    /// 结算页「举手重开」的时间闸门（纯逻辑，不碰姿态判定，可离线断言）。
    /// 玩法职责：只回答一个问题 —— **结算页上的这一次举手算不算「再来一局」**：
    ///   · 结算页出现后的 <see cref="GuardSec"/>（1 秒）内一律不接受举手：防误触，
    ///     玩家在结算瞬间还举着手（或刚放下）不会把结算页直接跳过；
    ///   · 过了这道闸，只要调用方给的「举手已确认」是 true，就返回 true（= 等同于点「再来一局」）。
    /// 为什么不在本类里判姿态：举手怎么算出来只有一份实现 —— <c>PoseSourceBase</c> 的
    /// <c>RaiseTimerSec</c>（手腕高于圆心超过 RaiseToStart 个躯干长度并连续保持），开局「准备开始」
    /// 与这里的 `raiseConfirmed` 读的都是它（<c>PoseDebug.RaiseConfirmed</c>），本类只吃一个 bool。
    /// 帧序：调用方每帧喂真实帧间隔（realDt，不是物理 dt）—— 与倒计时 / 举手计时同一口径，暂停不推进。
    /// </summary>
    public sealed class RoundRaiseRestart
    {
        /// <summary>结算页出现后不接受举手的时间（秒）。</summary>
        public const float GuardSec = 1.0f;

        private float _elapsed;

        /// <summary>结算页已经显示了多久（秒；诊断 / 日志用）。</summary>
        public float ElapsedSec
        {
            get { return _elapsed; }
        }

        /// <summary>闸门是否已经打开（&gt;= GuardSec）。</summary>
        public bool WindowOpen
        {
            get { return _elapsed >= GuardSec; }
        }

        /// <summary>每进一次结算页调一次（把 1 秒防误触窗口重新计）。</summary>
        public void Reset()
        {
            _elapsed = 0f;
        }

        /// <summary>
        /// 推进一帧。raiseConfirmed = 任一玩家的 <c>PoseDebug.RaiseConfirmed</c>（与开局等举手同一判据）。
        /// 返回 true = 这一次举手应当被当成「再来一局」，调用方自己去发重开请求。
        /// </summary>
        public bool Tick(float realDt, bool raiseConfirmed)
        {
            if (!(realDt > 0f)) realDt = 0f;   // 负值 / NaN → 0（坏数据不该把防误触窗口打穿）
            _elapsed += realDt;
            return raiseConfirmed && _elapsed >= GuardSec;
        }
    }
}
