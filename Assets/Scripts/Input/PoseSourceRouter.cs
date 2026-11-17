using System;
using PoseSnake.Core;

namespace PoseSnake.Input
{
    /// <summary>
    /// 一个玩家的体感输入入口：优先用官方 SDK 骨骼，SDK 拿不到数据时自动回落键盘，并把当前来源暴露给 HUD。
    /// 玩法职责：让 Boot 只依赖一个 IPoseSource；「有没有摄像头 / 模型起没起来」这类平台差异全部收敛在这里，
    /// 规则层永远只看到 PoseSignal（来源只出现在诊断里）。
    ///
    /// 回落判定口径（关键，别把「人不在画面里」当成「SDK 坏了」）：
    /// · SDK 返回 NotInitialized（没有任何 ISkeletonProvider）= 硬不可用 → 探测 DefaultProbeSec 后回落键盘；
    /// · SDK 有 Provider、只是这一帧没检出人（no-pose / one-person）= 正常现象 → 继续用 SDK，方向走丢失保持。
    /// </summary>
    public sealed class PoseSourceRouter : IPoseSource, IDisposable
    {
        /// <summary>SDK 硬不可用时的探测时长（秒）：超过它还没看到 Provider 就回落键盘。</summary>
        public const float DefaultProbeSec = 2.0f;

        private readonly int _playerIndex;
        private readonly int _playerCount;
        private readonly PoseSourceKind _preference;
        private readonly float _probeSec;

        private PoseSourceBase _active;
        private SdkPoseSource _sdk;
        private KeyboardPoseSource _keyboard;
        private float _probeElapsed;
        private string _fallbackReason = "";
        private bool _disposed;

        /// <summary>构造一个玩家的输入入口（preference 默认 Auto = SDK 优先、硬不可用时回落键盘）。</summary>
        public PoseSourceRouter(
            int playerIndex = 0,
            int playerCount = 1,
            PoseSourceKind preference = PoseSourceKind.Auto,
            float probeSec = DefaultProbeSec)
        {
            _playerIndex = playerIndex < 0 ? 0 : playerIndex;
            _playerCount = playerCount < 1 ? 1 : playerCount;
            _preference = preference;
            _probeSec = (float.IsNaN(probeSec) || probeSec <= 0f) ? DefaultProbeSec : probeSec;

            if (_preference == PoseSourceKind.Scripted)
            {
                _active = new ScriptedPoseSource();
                return;
            }

            if (_preference == PoseSourceKind.Keyboard)
            {
                _active = CreateKeyboard();
                return;
            }

            string sdkError;
            _sdk = TryCreateSdk(out sdkError);
            if (_sdk != null)
            {
                _active = _sdk;
            }
            else
            {
                _fallbackReason = string.IsNullOrEmpty(sdkError) ? PoseSourceBase.ReasonSdkNoHandle : sdkError;
                _active = CreateKeyboard();
            }
        }

        /// <summary>调用方要求的来源（Auto / Sdk / Keyboard / Scripted）。</summary>
        public PoseSourceKind Preference
        {
            get { return _preference; }
        }

        /// <summary>本帧实际生效的来源（HUD 状态点读它；Auto 解析后不会是 Auto）。</summary>
        public PoseSourceKind ActiveKind
        {
            get { return _active != null ? _active.Kind : PoseSourceKind.Auto; }
        }

        /// <summary>当前是否在用兜底源（要求 SDK 却跑在键盘上）。</summary>
        public bool UsingFallback
        {
            get
            {
                return _active != null
                    && _active.Kind == PoseSourceKind.Keyboard
                    && _preference != PoseSourceKind.Keyboard;
            }
        }

        /// <summary>回落原因（空串 = 没回落）；取值与 PoseDebug.Reason 同一套字符串。</summary>
        public string FallbackReason
        {
            get { return _fallbackReason; }
        }

        /// <summary>本帧诊断快照（转发当前生效源的 PoseDebug；HUD 与体感日志都读它）。</summary>
        public PoseDebug Debug
        {
            get { return _active != null ? _active.Debug : PoseDebug.Empty(); }
        }

        /// <summary>当前生效源的原始对象（需要读 SdkPoseSource.TransportError 之类的细节时才用）。</summary>
        public PoseSourceBase ActiveSource
        {
            get { return _active; }
        }

        /// <summary>SDK 侧是否已有 Provider（false = 真机 Adapter 没起来 / Editor 没开 Bridge）。</summary>
        public bool SdkProviderPresent
        {
            get { return _sdk != null && _sdk.ProviderPresent; }
        }

        /// <summary>采样一帧：Auto 模式下顺带做「SDK 硬不可用 → 回落键盘」的探测。</summary>
        public PoseSignal Sample(float realDt)
        {
            if (_disposed || _active == null) return default(PoseSignal);

            if (_preference == PoseSourceKind.Auto && _sdk != null && ReferenceEquals(_active, _sdk))
            {
                _probeElapsed += realDt < 0f ? 0f : realDt;
                if (_probeElapsed >= _probeSec && !_sdk.ProviderPresent)
                {
                    SwitchToKeyboard(PoseSourceBase.ReasonSdkUnavailable);
                }
            }

            return _active.Sample(realDt);
        }

        /// <summary>清空内部状态（换人 / 重开一局）：两个通道都清，避免切源后带着上一局的速度与举手计时。</summary>
        public void Reset()
        {
            if (_active != null) _active.Reset();
            if (_keyboard != null && !ReferenceEquals(_keyboard, _active)) _keyboard.Reset();
            _probeElapsed = 0f;
        }

        /// <summary>
        /// 在安全时机（标题页 / 回合开始）尝试切回 SDK 骨骼；SDK 还没供数据时保持键盘，返回 false。
        /// 默认不自动切回：局内切源会改变操控方式，必须由调用方挑时机。
        /// </summary>
        public bool TryRecoverSdk()
        {
            if (_disposed) return false;
            if (_active != null && _active.Kind == PoseSourceKind.Sdk) return true;
            if (_preference == PoseSourceKind.Keyboard || _preference == PoseSourceKind.Scripted) return false;

            string sdkError;
            SdkPoseSource sdk = TryCreateSdk(out sdkError);
            if (sdk == null)
            {
                _fallbackReason = string.IsNullOrEmpty(sdkError) ? PoseSourceBase.ReasonSdkNoHandle : sdkError;
                return false;
            }

            // 新实例本身就是干净状态，不需要 Reset；先采一帧确认 SDK 真的在供数据（否则切过去等于永久无输入）
            sdk.Sample(0f);
            if (!sdk.ProviderPresent)
            {
                _fallbackReason = PoseSourceBase.ReasonSdkUnavailable;
                sdk.Dispose();
                return false;
            }

            if (_sdk != null) _sdk.Dispose();
            _sdk = sdk;
            _active = sdk;
            _probeElapsed = 0f;
            _fallbackReason = "";
            return true;
        }

        /// <summary>释放 SDK 句柄（键盘 / 脚本源不持有原生资源）。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_sdk != null)
            {
                _sdk.Dispose();
                _sdk = null;
            }
            _active = null;
            _keyboard = null;
        }

        private KeyboardPoseSource CreateKeyboard()
        {
            _keyboard = new KeyboardPoseSource(_playerIndex, _playerCount);
            return _keyboard;
        }

        private void SwitchToKeyboard(string reason)
        {
            _fallbackReason = reason;
            if (_sdk != null)
            {
                _sdk.Dispose();
                _sdk = null;
            }
            if (_keyboard == null) CreateKeyboard();
            else _keyboard.Reset();
            _active = _keyboard;
        }

        private SdkPoseSource TryCreateSdk(out string error)
        {
            error = "";
            try
            {
                return new SdkPoseSource(_playerIndex, _playerCount);
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return null;
            }
        }
    }
}
