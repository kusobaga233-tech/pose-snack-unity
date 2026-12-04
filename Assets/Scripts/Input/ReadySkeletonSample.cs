using System;
using YoudooGame.Core;

namespace PoseSnake.Input
{
    // A render loop can read the same cache many times. Advance hold only between consecutive
    // newly delivered skeletons; the cache is usable for presentation for a bounded interval.
    internal sealed class ReadySkeletonSample
    {
        private const double MaxGap = 0.25;
        private RawSkeletonFrame _last;
        private double _clock;
        private double _at = double.NegativeInfinity;
        private bool _usable;
#if UNITY_ANDROID && !UNITY_EDITOR
        private long _nativeFrameMs;
#endif
        internal RawSkeletonFrame Frame { get; private set; }
        internal bool NewFrame { get; private set; }
        internal float ContinuousSec { get; private set; }
        internal long NativeFrameMs
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return _nativeFrameMs;
#else
                return -1;
#endif
            }
        }

        internal void Begin()
        {
            // Snapshot the cache on the actual Ready boundary, not at the earlier Boot stage.
            RawSkeletonFrame baseline;
            string reason;
            if (SkeletonFeed.TryGetFrame(out baseline, out reason) && Valid(baseline)) _last = baseline;
#if UNITY_ANDROID && !UNITY_EDITOR
            _nativeFrameMs = ReadyNativeFrameStamp.ReadLatest();
#endif
            Invalidate();
        }

        private static bool Valid(RawSkeletonFrame f)
        {
            return f != null && f.FrameId >= 0 && f.TimestampSec > 0 && !double.IsInfinity(f.TimestampSec);
        }

        private void Invalidate()
        {
            Frame = null;
            NewFrame = false;
            ContinuousSec = 0f;
            _usable = false;
            _at = double.NegativeInfinity;
        }

        internal void Poll(float elapsed, bool cameraFresh)
        {
            _clock += elapsed > 0 && !float.IsInfinity(elapsed) ? elapsed : 0;
            NewFrame = false;
            ContinuousSec = 0;
            RawSkeletonFrame f;
            string reason;
            if (!SkeletonFeed.TryGetFrame(out f, out reason) || !Valid(f))
            {
                Invalidate();
                return;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            bool vendorTracking = f.SourceId == "youdoo";
            long nativeMs = vendorTracking ? ReadyNativeFrameStamp.ReadLatest() : 0;
            if (vendorTracking && (nativeMs <= 0 || nativeMs < _nativeFrameMs))
            {
                _nativeFrameMs = nativeMs; // Lower stamp may be a reconnect: establish a new baseline.
                _last = f;
                Invalidate();
                return;
            }
#endif
            if (!cameraFresh)
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                if (vendorTracking) _nativeFrameMs = nativeMs;
#endif
                if (_last == null || f.TimestampSec >= _last.TimestampSec) _last = f;
                Invalidate();
                return;
            }
            if (_last != null && f.TimestampSec == _last.TimestampSec && f.FrameId == _last.FrameId
                && string.Equals(f.SourceId, _last.SourceId, StringComparison.Ordinal))
            {
                if (!_usable || _clock - _at > MaxGap) Invalidate();
                return;
            }
            if (_last != null && f.TimestampSec <= _last.TimestampSec)
            {
                Invalidate();
                return;
            }
            bool newEpoch = _last == null || f.FrameId <= _last.FrameId
                || !string.Equals(f.SourceId, _last.SourceId, StringComparison.Ordinal);
            double sourceGap = _last != null ? f.TimestampSec - _last.TimestampSec : 0;
            double arrivalGap = _clock - _at;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (vendorTracking)
            {
                if (nativeMs == _nativeFrameMs)
                {
                    if (!_usable || arrivalGap > MaxGap) Invalidate();
                    return;
                }
                if (_nativeFrameMs > 0) sourceGap = Math.Min(sourceGap, (nativeMs - _nativeFrameMs) * 0.001);
                else newEpoch = true;
                _nativeFrameMs = nativeMs;
            }
#endif
            _last = f;
            if (newEpoch || sourceGap > MaxGap || (_usable && arrivalGap > MaxGap))
            {
                Invalidate();
                return;
            }
            Frame = f;
            NewFrame = true;
            if (_usable) ContinuousSec = (float)Math.Min(sourceGap, arrivalGap);
            _usable = true;
            _at = _clock;
        }
    }
}
