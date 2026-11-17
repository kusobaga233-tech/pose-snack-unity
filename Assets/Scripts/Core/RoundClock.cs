using System;
using PoseSnake.Config;

namespace PoseSnake.Core
{
    /// <summary>
    /// 单局时钟：120 秒倒计时，走真实时间（realDt），最后 10 秒只提醒一次，到点报告 Expired 由世界层立刻冻结结算。
    /// 玩法职责：把"2 分钟一局"这个对玩家的承诺从物理时间里独立出来 —— 暂停不调用它就自然冻结，击杀顿帧也拉不长它。
    /// </summary>
    public sealed class RoundClock
    {
        /// <summary>限时排位档的 mode 值（必须与 GameConfig.Round.Mode 的 timed 值一致）。</summary>
        public const string TimedMode = "timed";

        /// <summary>本帧发生的事件（可同时有多个，用位判断）。</summary>
        [Flags]
        public enum Signal
        {
            /// <summary>什么都没发生。</summary>
            None = 0,

            /// <summary>刚刚进入最后 LastCallSec 秒（每局只会报一次）。</summary>
            LastCall = 1,

            /// <summary>时间归零：调用方必须立刻冻结世界并结算，不等复活 / 静止保护期。</summary>
            Expired = 2
        }

        private readonly bool _timed;

        public RoundClock()
        {
            _timed = string.Equals(GameConfig.Round.Mode, TimedMode, StringComparison.Ordinal);
            Reset();
        }

        /// <summary>本局时长（秒），来自 Round.DurationSec。</summary>
        public float DurationSec { get; private set; }

        /// <summary>编辑器自测用：>0 时覆盖本局时长（打包后恒为 0，不影响正式行为）。</summary>
        public static float DevDurationSec;

        /// <summary>最后提醒阈值（秒），来自 Round.LastCallSec。</summary>
        public float LastCallSec { get; private set; }

        /// <summary>剩余秒数（HUD 的 2:00 直接读它）。</summary>
        public float LeftSec { get; private set; }

        /// <summary>已经过的秒数（真实时间累加，暂停期间不增长）。</summary>
        public float ElapsedSec { get; private set; }

        /// <summary>是否已经到点（到点后世界层立刻结算，通常只看一帧）。</summary>
        public bool Expired { get; private set; }

        /// <summary>最后 10 秒的提示是否已经发过（每局只发一次）。</summary>
        public bool LastCallIssued { get; private set; }

        /// <summary>是否限时档（Round.Mode = 'timed'）；无尽练习档只累加 ElapsedSec，不结算、不提醒。</summary>
        public bool Timed
        {
            get { return _timed; }
        }

        /// <summary>回到满时间（重开一局）。</summary>
        public void Reset()
        {
            DurationSec = DevDurationSec > 0f ? DevDurationSec : GameConfig.Round.DurationSec;
            LastCallSec = GameConfig.Round.LastCallSec;
            LeftSec = DurationSec;
            ElapsedSec = 0f;
            Expired = false;
            LastCallIssued = false;
        }

        /// <summary>用真实秒推进一帧；返回本帧发生的事件（LastCall / Expired 至多各一次）。</summary>
        public Signal Tick(float realDt)
        {
            if (realDt < 0f) realDt = 0f;
            ElapsedSec += realDt;

            if (!_timed) return Signal.None;

            LeftSec -= realDt;
            if (LeftSec <= 0f)
            {
                LeftSec = 0f;
                if (Expired) return Signal.None;
                Expired = true;
                return Signal.Expired;
            }

            if (!LastCallIssued && LeftSec <= LastCallSec)
            {
                LastCallIssued = true;
                return Signal.LastCall;
            }

            return Signal.None;
        }
    }
}
