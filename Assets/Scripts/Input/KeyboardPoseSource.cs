using System;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Input
{
    /// <summary>
    /// 键鼠兜底输入源：SDK / 摄像头不可用时仍然能完整玩一局（GDD 2.3「方向键可直接玩，不依赖摄像头」）。
    /// 玩法职责：把「方向键方向 + Shift 满速 + Space 举手」翻译成与体感同构的 PoseSignal，
    /// 让规则层完全感觉不到输入来自键盘；诊断里 SourceKind = Keyboard、HasPose = false（HUD 不画骨架）。
    /// 键位：P1 = WASD（单人时兼容方向键）+ 左Shift 满速 + Space 举手；
    ///       P2 = 方向键 + 右Shift 满速 + Enter 举手（双人模式 P1 不再占用方向键）。
    /// </summary>
    public sealed class KeyboardPoseSource : PoseSourceBase
    {
        /// <summary>键盘默认速度倍率（1.00×，与体感的中位手感一致；按住 Shift 顶到 Speed.Max）。</summary>
        public const float DefaultSpeedScale = 1f;

        private static int _legacyProbe; // 0 = 未探测，1 = 可用，-1 = 项目只启用了新输入系统

        private readonly int _playerIndex;
        private readonly bool _twoPlayer;
        private float _angleRad;
        private bool _legacyAvailable = true;

        /// <summary>构造一个玩家的键盘输入源（playerIndex 0 = P1，1 = P2）。</summary>
        public KeyboardPoseSource(int playerIndex = 0, int playerCount = 1)
        {
            _playerIndex = Mathf.Clamp(playerIndex, 0, 1);
            _twoPlayer = playerCount > 1;
        }

        /// <summary>输入来源种类，恒为 Keyboard。</summary>
        public override PoseSourceKind Kind
        {
            get { return PoseSourceKind.Keyboard; }
        }

        /// <summary>来源字符串名，恒为 "keyboard"。</summary>
        public override string SourceName
        {
            get { return "keyboard"; }
        }

        /// <summary>本机是否还能读旧版 Input（false = 项目切到新输入系统，键盘兜底也不可用）。</summary>
        public bool LegacyInputAvailable
        {
            get { return _legacyAvailable; }
        }

        /// <summary>本玩家当前朝向（弧度，屏幕坐标系 y 向下；无按键时保持上一次方向）。</summary>
        public float AngleRad
        {
            get { return _angleRad; }
        }

        /// <summary>采样一帧：读键 → 方向 / 速度 / 举手 → 组装信号。</summary>
        protected override PoseSignal SampleCore(float realDt)
        {
            if (!LegacyInputSupported())
            {
                _legacyAvailable = false;
                return MarkLost(ReasonKeyboardUnavailable, realDt);
            }
            _legacyAvailable = true;

            PoseSettings settings = PoseSettingsStore.Current;

            float x = 0f;
            float y = 0f;
            if (LeftHeld()) x -= 1f;
            if (RightHeld()) x += 1f;
            if (UpHeld()) y -= 1f;
            if (DownHeld()) y += 1f;
            if (x != 0f || y != 0f)
            {
                // 屏幕坐标 y 向下：按上 = -90°，按右 = 0°，角度口径与体感完全一致
                _angleRad = Mathf.Atan2(y, x);
            }

            float speed = BoostHeld() ? GameConfig.Pose.Speed.Max : DefaultSpeedScale;
            float lo = Mathf.Min(settings.SpeedMin, settings.SpeedMax);
            float hi = Mathf.Max(settings.SpeedMin, settings.SpeedMax);
            speed = Mathf.Clamp(speed, lo, hi);

            bool raised = RaiseHeld();
            return EmitControl(_angleRad, speed, raised, realDt);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _legacyProbe = 0;
        }

        private static bool LegacyInputSupported()
        {
            if (_legacyProbe != 0) return _legacyProbe > 0;
            try
            {
                // 探测一次即可：切到「只用新输入系统」后，任何 UnityEngine.Input 调用都会抛
                // InvalidOperationException，这里接住并把键盘源降级成「无输入」而不是每帧抛异常
                Key(KeyCode.None);
                _legacyProbe = 1;
            }
            catch (Exception)
            {
                _legacyProbe = -1;
            }
            return _legacyProbe > 0;
        }

        /// <summary>
        /// 读键的唯一入口。必须写全 UnityEngine.Input：本文件所在命名空间就叫 PoseSnake.Input，
        /// 裸写 Input 会被编译器解析成命名空间（CS0234），这是实测过的坑。
        /// </summary>
        private static bool Key(KeyCode key)
        {
            return UnityEngine.Input.GetKey(key);
        }

        private bool LeftHeld()
        {
            if (Key(KeyCode.A)) return true;
            return !_twoPlayer && Key(KeyCode.LeftArrow);
        }

        private bool RightHeld()
        {
            if (Key(KeyCode.D)) return true;
            return !_twoPlayer && Key(KeyCode.RightArrow);
        }

        private bool UpHeld()
        {
            if (Key(KeyCode.W)) return true;
            return !_twoPlayer && Key(KeyCode.UpArrow);
        }

        private bool DownHeld()
        {
            if (Key(KeyCode.S)) return true;
            return !_twoPlayer && Key(KeyCode.DownArrow);
        }

        private bool BoostHeld()
        {
            return _playerIndex == 0 ? Key(KeyCode.LeftShift) : Key(KeyCode.RightShift);
        }

        private bool RaiseHeld()
        {
            if (_playerIndex == 0) return Key(KeyCode.Space);
            return Key(KeyCode.Return) || Key(KeyCode.KeypadEnter);
        }

        /// <summary>清空逐帧状态（方向回到 0 = 向右，与 pose.js 的默认方向一致）。</summary>
        public override void Reset()
        {
            base.Reset();
            _angleRad = 0f;
        }
    }
}
