namespace PoseSnake.UI
{
    /// <summary>
    /// 视图层里「什么时候显示 / 进度条画多长」的纯规则（不依赖 UnityEngine，可在离线断言里直接验）。
    /// 玩法职责：把 HUD 里最容易写错的几个边界收成唯一一份 —— 道具 0 秒要隐藏、进度条夹在 0~1、
    /// 举手进度按 RaiseHoldSec 归一化、最后 10 秒只在对局中提示、2P 元素只在双人模式出现。
    /// 视图层只调这里，不再自己写比较与夹取。
    /// </summary>
    public static class UiRules
    {
        /// <summary>道具条是否显示：必须「生效中」且剩余 &gt; 0 秒（0 秒时整条隐藏，不显示 0.0s）。</summary>
        public static bool ShowBuff(bool active, float leftSec)
        {
            return active && leftSec > 0f;
        }

        /// <summary>道具条进度 0~1（剩余 / 总时长）；时长非法时按 0。</summary>
        public static float BuffFill(float leftSec, float durationSec)
        {
            if (durationSec <= 0.0001f || float.IsNaN(leftSec) || float.IsNaN(durationSec)) return 0f;
            float t = leftSec / durationSec;
            return Clamp01(t);
        }

        /// <summary>速度倍率条 0~1：以当前滑块的上下限归一化（上下限写反也能用）。</summary>
        public static float SpeedFill(float speedScale, float min, float max)
        {
            if (float.IsNaN(speedScale) || float.IsNaN(min) || float.IsNaN(max)) return 0f;
            float lo = min < max ? min : max;
            float hi = min < max ? max : min;
            if (hi - lo <= 0.0001f) return 0.5f;
            return Clamp01((speedScale - lo) / (hi - lo));
        }

        /// <summary>举手准备进度 0~1（已举秒数 / 需要保持秒数）。</summary>
        public static float RaiseFill(float raiseTimerSec, float holdSec)
        {
            if (holdSec <= 0.0001f || float.IsNaN(raiseTimerSec)) return 0f;
            return Clamp01(raiseTimerSec / holdSec);
        }

        /// <summary>是否进入最后 N 秒的告急提示（只在对局中、且没结束时）。</summary>
        public static bool IsLastCall(bool timed, HudPhase phase, float timeLeftSec, float thresholdSec)
        {
            if (!timed) return false;
            if (phase == HudPhase.Finished) return false;
            if (float.IsNaN(timeLeftSec)) return false;
            return timeLeftSec <= thresholdSec;
        }

        /// <summary>这个阶段是否应该认为摄像头链路可用（决定镜像框画 LIVE 还是「未就绪」）。</summary>
        public static bool CameraReady(HudPhase phase)
        {
            return phase == HudPhase.CameraReady
                || phase == HudPhase.Playing
                || phase == HudPhase.Paused
                || phase == HudPhase.Finished;
        }

        /// <summary>举手准备条是否显示：只在「已摆好一局、等发车」的 Ready 态，且没在暂停 / 结束。</summary>
        public static bool ShowReady(bool roundReady, HudPhase phase)
        {
            if (!roundReady) return false;
            return phase != HudPhase.Finished && phase != HudPhase.Paused && phase != HudPhase.Booting
                && phase != HudPhase.Cancelled && phase != HudPhase.Keyboard;
        }

        /// <summary>「跳过演出」按钮是否显示（推广播完就不需要它）。</summary>
        public static bool ShowSkip(bool settled)
        {
            return !settled;
        }

        /// <summary>「再来一局」是否可点（必须等生长演出走完）。</summary>
        public static bool CanRestart(bool settled)
        {
            return settled;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }
    }
}
