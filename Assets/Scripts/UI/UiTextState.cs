using System;

namespace PoseSnake.UI
{
    /// <summary>
    /// 一个文本槽的脏检查状态：只有值真的变了才允许调用方去赋值 / 格式化。
    /// 玩法职责：把「每帧 0 GC」落成可断言的行为 —— 同一帧里重复喂同一个值只会算一次写入，
    /// 字符串格式化因此只发生在数值跳变的那一帧（时间每秒、名次每次变化、道具每 0.1 秒）。
    /// </summary>
    public sealed class UiTextState
    {
        private string _text;
        private int _intValue;
        private bool _hasInt;
        private int _timeSeconds;
        private bool _hasTime;
        private bool _timeTimed;
        private float _floatValue;
        private bool _hasFloat;

        /// <summary>当前生效的字符串（从未写入过时为 null）。</summary>
        public string Value
        {
            get { return _text; }
        }

        /// <summary>被调用的次数（含未变化的调用）。</summary>
        public int Sets { get; private set; }

        /// <summary>真正发生变化的次数（= 应该写 Text.text 的次数）。</summary>
        public int Writes { get; private set; }

        /// <summary>喂一个已经格式化好的字符串；返回 true 表示需要写 UI。</summary>
        public bool SetText(string next)
        {
            Sets++;
            if (string.Equals(_text, next, StringComparison.Ordinal)) return false;
            _text = next;
            Writes++;
            return true;
        }

        /// <summary>喂一个整数；返回 true 表示需要写 UI（调用方这时才格式化字符串）。</summary>
        public bool SetInt(int value)
        {
            Sets++;
            if (_hasInt && _intValue == value) return false;
            _hasInt = true;
            _intValue = value;
            Writes++;
            return true;
        }

        /// <summary>喂一个浮点读数（按位精确比较，用于像素级动画读数）。</summary>
        public bool SetFloat(float value)
        {
            Sets++;
            if (_hasFloat && _floatValue.Equals(value)) return false;
            _hasFloat = true;
            _floatValue = value;
            Writes++;
            return true;
        }

        /// <summary>
        /// 喂「剩余时间」：整数秒 + 是否限时。同一秒内的所有帧都不会触发写入；
        /// 无尽档切换（timed 变化）会强制写一次。
        /// </summary>
        public bool SetTime(int totalSeconds, bool timed)
        {
            Sets++;
            if (_hasTime && _timeSeconds == totalSeconds && _timeTimed == timed) return false;
            _hasTime = true;
            _timeSeconds = totalSeconds;
            _timeTimed = timed;
            Writes++;
            return true;
        }

        /// <summary>清空缓存（换局 / 换文案时用，让下一次写入一定生效）。</summary>
        public void Reset()
        {
            _text = null;
            _hasInt = false;
            _hasTime = false;
            _hasFloat = false;
            Sets = 0;
            Writes = 0;
        }
    }
}
