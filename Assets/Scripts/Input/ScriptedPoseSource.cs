using System;
using UnityEngine;
using PoseSnake.Core;

namespace PoseSnake.Input
{
    /// <summary>
    /// 脚本关键帧：在某个时刻把方向 / 速度 / 举手切成给定值（脚本回放的唯一数据形状）。
    /// </summary>
    public struct PoseScriptKey
    {
        /// <summary>该关键帧的起始时刻（秒）。</summary>
        public float TimeSec;

        /// <summary>目标方向角（度，屏幕坐标系：0 = 右、90 = 下、-90 = 上）。</summary>
        public float AngleDeg;

        /// <summary>速度倍率（会被 PoseSettings 的上下限夹住）。</summary>
        public float SpeedScale;

        /// <summary>这一段是否举手（区间内保持前一个关键帧的值）。</summary>
        public bool Raised;
    }

    /// <summary>
    /// 脚本回放输入源：没有摄像头 / 没有 SDK 时提供确定性体感，用于自动化验收、录屏与「体感日志对拍」。
    /// 玩法职责：按关键帧时间轴产出与体感同构的 PoseSignal（角度 / 速度 / 举手），
    /// 让 M4 的判定链路在完全不动硬件的情况下也能被验证；诊断里 SourceKind = Scripted。
    /// </summary>
    public sealed class ScriptedPoseSource : PoseSourceBase
    {
        private PoseScriptKey[] _keys;
        private bool _loop;
        private float _time;
        private float _timeScale = 1f;
        private float _angleRad;
        private float _speedScale = 1f;
        private bool _raised;

        /// <summary>构造一个脚本源（不传关键帧时用 DefaultScript：8 秒一圈 + 速度呼吸 + 首尾举手）。</summary>
        public ScriptedPoseSource(PoseScriptKey[] keys = null, bool loop = true)
        {
            _keys = Normalize(keys != null && keys.Length > 0 ? keys : DefaultScript());
            _loop = loop;
            _time = 0f;
            Evaluate(0f);
        }

        /// <summary>输入来源种类，恒为 Scripted。</summary>
        public override PoseSourceKind Kind
        {
            get { return PoseSourceKind.Scripted; }
        }

        /// <summary>来源字符串名，恒为 "scripted"。</summary>
        public override string SourceName
        {
            get { return "scripted"; }
        }

        /// <summary>回放倍速（1 = 真实时间；0.5 = 慢放，验收时看得更清楚）。</summary>
        public float TimeScale
        {
            get { return _timeScale; }
            set
            {
                if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f) return;
                _timeScale = value;
            }
        }

        /// <summary>是否循环播放。</summary>
        public bool Loop
        {
            get { return _loop; }
            set { _loop = value; }
        }

        /// <summary>当前回放时刻（秒，已按 TimeScale 累加，未取模）。</summary>
        public float ScriptTime
        {
            get { return _time; }
        }

        /// <summary>整套关键帧的总时长（秒，= 最后一个关键帧的时刻）。</summary>
        public float Duration
        {
            get { return _keys.Length > 0 ? _keys[_keys.Length - 1].TimeSec : 0f; }
        }

        /// <summary>换成另一段脚本（会从头开始）。</summary>
        public void SetScript(PoseScriptKey[] keys, bool loop)
        {
            _keys = Normalize(keys != null && keys.Length > 0 ? keys : DefaultScript());
            _loop = loop;
            Seek(0f);
        }

        /// <summary>跳到指定时刻（秒）。</summary>
        public void Seek(float timeSec)
        {
            _time = float.IsNaN(timeSec) || timeSec < 0f ? 0f : timeSec;
            float duration = Duration;
            float t = duration <= 0f ? 0f : (_loop ? Mathf.Repeat(_time, duration) : Mathf.Min(_time, duration));
            Evaluate(t);
        }

        /// <summary>采样一帧：时间轴前进 → 插值方向 / 速度 → 组装信号。</summary>
        protected override PoseSignal SampleCore(float realDt)
        {
            _time += realDt * _timeScale;
            float duration = Duration;
            float t;
            if (duration <= 0f)
            {
                t = 0f;
            }
            else if (_loop)
            {
                t = Mathf.Repeat(_time, duration);
            }
            else
            {
                t = Mathf.Min(_time, duration);
            }

            Evaluate(t);

            PoseSettings settings = PoseSettingsStore.Current;
            float lo = Mathf.Min(settings.SpeedMin, settings.SpeedMax);
            float hi = Mathf.Max(settings.SpeedMin, settings.SpeedMax);
            float speed = Mathf.Clamp(_speedScale, lo, hi);
            return EmitControl(_angleRad, speed, _raised, realDt);
        }

        /// <summary>回到 0 秒（脚本源的「重开一局」）。</summary>
        public override void Reset()
        {
            base.Reset();
            _time = 0f;
            Evaluate(0f);
        }

        /// <summary>默认脚本：8 秒一圈（右→下→左→上→右），速度 1.0→1.5 呼吸，首尾举手方便验开局流程。</summary>
        public static PoseScriptKey[] DefaultScript()
        {
            return new[]
            {
                new PoseScriptKey { TimeSec = 0f, AngleDeg = 0f, SpeedScale = 1.0f, Raised = true },
                new PoseScriptKey { TimeSec = 1.5f, AngleDeg = 90f, SpeedScale = 1.1f, Raised = false },
                new PoseScriptKey { TimeSec = 3.0f, AngleDeg = 180f, SpeedScale = 1.3f, Raised = false },
                new PoseScriptKey { TimeSec = 4.5f, AngleDeg = 270f, SpeedScale = 1.5f, Raised = false },
                new PoseScriptKey { TimeSec = 6.0f, AngleDeg = 0f, SpeedScale = 1.0f, Raised = false },
                new PoseScriptKey { TimeSec = 7.5f, AngleDeg = 0f, SpeedScale = 1.0f, Raised = true },
                new PoseScriptKey { TimeSec = 8.0f, AngleDeg = 0f, SpeedScale = 1.0f, Raised = true }
            };
        }

        private void Evaluate(float t)
        {
            if (_keys == null || _keys.Length == 0) return;

            if (t <= _keys[0].TimeSec)
            {
                _angleRad = _keys[0].AngleDeg * Mathf.Deg2Rad;
                _speedScale = _keys[0].SpeedScale;
                _raised = _keys[0].Raised;
                return;
            }

            int index = 1;
            while (index < _keys.Length && _keys[index].TimeSec < t) index++;
            if (index >= _keys.Length)
            {
                PoseScriptKey last = _keys[_keys.Length - 1];
                _angleRad = last.AngleDeg * Mathf.Deg2Rad;
                _speedScale = last.SpeedScale;
                _raised = last.Raised;
                return;
            }

            PoseScriptKey from = _keys[index - 1];
            PoseScriptKey to = _keys[index];
            float span = to.TimeSec - from.TimeSec;
            float k = span > 1e-4f ? Mathf.Clamp01((t - from.TimeSec) / span) : 1f;

            // 最短弧插值：270° → 0° 不会反向绕 270 度
            float deltaDeg = Mathf.DeltaAngle(from.AngleDeg, to.AngleDeg);
            _angleRad = (from.AngleDeg + deltaDeg * k) * Mathf.Deg2Rad;
            _speedScale = Mathf.Lerp(from.SpeedScale, to.SpeedScale, k);
            _raised = from.Raised;
        }

        /// <summary>保证关键帧按时间升序（调用方乱序传入时也能正确插值）。</summary>
        private static PoseScriptKey[] Normalize(PoseScriptKey[] keys)
        {
            PoseScriptKey[] copy = new PoseScriptKey[keys.Length];
            Array.Copy(keys, copy, keys.Length);
            Array.Sort(copy, CompareByTime);
            return copy;
        }

        private static int CompareByTime(PoseScriptKey a, PoseScriptKey b)
        {
            return a.TimeSec.CompareTo(b.TimeSec);
        }
    }
}
