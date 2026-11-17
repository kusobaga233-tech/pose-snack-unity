using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>
    /// 一个 Text 的绑定槽：把「脏检查 + 只在变化时格式化 + 只在变化时写 Text」固定成一条路径。
    /// 玩法职责：HUD 每帧刷几十个读数，全部走这里 —— 同一个值重复喂不会产生字符串、不会触发 UGUI 重建，
    /// 这是「每帧 0 GC」在视图层的落点。一个槽只喂一种量（时间 / 整数 / 倍率各用各的槽），否则缓存会互相踩。
    /// </summary>
    public sealed class UiTextSlot
    {
        private readonly Text _text;
        private readonly UiTextState _state = new UiTextState();

        /// <summary>绑定到一个已存在的 Text（null 时所有写入都是空操作，便于可选元素）。</summary>
        public UiTextSlot(Text text)
        {
            _text = text;
        }

        /// <summary>被绑定的文本组件（可能为 null）。</summary>
        public Text Text
        {
            get { return _text; }
        }

        /// <summary>真正写入 Text.text 的次数（断言 / 性能诊断用）。</summary>
        public int Writes
        {
            get { return _state.Writes; }
        }

        /// <summary>喂「名次 / 总数」（格式化成「1 / 8」）；两个数任一变化才重写。</summary>
        public bool SetRank(int rank, int total)
        {
            int key = rank * 1000 + total;
            if (!_state.SetInt(key)) return false;
            if (_text != null) _text.text = UiFormat.Rank(rank, total);
            return true;
        }

        /// <summary>喂一个已经格式化好的字符串。</summary>
        public bool SetText(string value)
        {
            if (!_state.SetText(value)) return false;
            if (_text != null) _text.text = value;
            return true;
        }

        /// <summary>喂一个整数；只有变化时才格式化。</summary>
        public bool SetInt(int value)
        {
            if (!_state.SetInt(value)) return false;
            if (_text != null) _text.text = UiFormat.Int(value);
            return true;
        }

        /// <summary>喂剩余时间（整数秒 + 是否限时）；同一秒内不写。</summary>
        public bool SetRoundTime(float seconds, bool timed)
        {
            int total = UiFormat.CeilSeconds(seconds);
            if (!_state.SetTime(total, timed)) return false;
            if (_text != null) _text.text = UiFormat.RoundTimeOfSeconds(total, timed);
            return true;
        }

        /// <summary>喂道具剩余秒数（按 0.1 秒做脏检查，格式化成「5.0s」）。</summary>
        public bool SetBuffSeconds(float seconds)
        {
            int tenths = RoundHalfUp(Mathf.Max(0f, seconds) * 10f);
            if (!_state.SetInt(tenths)) return false;
            if (_text != null) _text.text = UiFormat.BuffSeconds(tenths * 0.1f);
            return true;
        }

        /// <summary>喂一个 0~1 的倍率（格式化成「1.00×」）。</summary>
        public bool SetSpeedScale(float value)
        {
            int hundredths = RoundHalfUp(Mathf.Max(0f, value) * 100f);
            if (!_state.SetInt(hundredths)) return false;
            if (_text != null) _text.text = UiFormat.SpeedScale(hundredths * 0.01f);
            return true;
        }

        /// <summary>喂一个节数（格式化成「16 节」）。</summary>
        public bool SetSegments(int segments)
        {
            if (!_state.SetInt(segments)) return false;
            if (_text != null) _text.text = UiFormat.Segments(segments);
            return true;
        }

        /// <summary>喂「节数 / 复活中」二态（死亡时写 -1 进缓存，复活后同长度也会重写）。</summary>
        public bool SetLength(int segments, bool alive)
        {
            int key = alive ? segments : -1;
            if (!_state.SetInt(key)) return false;
            if (_text != null) _text.text = alive ? UiFormat.Segments(segments) : UiTexts.DeathLabel;
            return true;
        }

        /// <summary>喂一个百分比读数（0~1 → 「20%」）。</summary>
        public bool SetPercent(float value01)
        {
            int pct = RoundHalfUp(Mathf.Clamp01(value01) * 100f);
            if (!_state.SetInt(pct)) return false;
            if (_text != null) _text.text = UiFormat.Percent01(pct * 0.01f);
            return true;
        }

        /// <summary>直接喂格式化好的字符串（不做脏检查），用于一次性静态文案。</summary>
        public void Force(string value)
        {
            _state.SetText(value);
            if (_text != null) _text.text = value;
        }

        /// <summary>改文字颜色（仅在真的变了时写）。</summary>
        public void SetColor(Color color)
        {
            if (_text == null) return;
            if (_text.color == color) return;
            _text.color = color;
        }

        /// <summary>四舍五入（.5 向上，与 UiFormat 的显示口径一致；Mathf.RoundToInt 是银行家舍入，会差 0.1）。</summary>
        private static int RoundHalfUp(float value)
        {
            if (value >= 0f) return (int)Mathf.Floor(value + 0.5f);
            return -(int)Mathf.Floor(-value + 0.5f);
        }

        /// <summary>清空缓存（换局 / 换玩家时调用，让下一帧一定重写）。</summary>
        public void Reset()
        {
            _state.Reset();
        }
    }
}

