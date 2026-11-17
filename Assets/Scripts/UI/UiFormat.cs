using System;
using System.Text;

namespace PoseSnake.UI
{
    /// <summary>
    /// 名次升降方向（HUD 箭头用）：1 名上升、2 名下降，其余持平。
    /// </summary>
    public enum RankTrend
    {
        /// <summary>名次没变（不画箭头）。</summary>
        Flat = 0,

        /// <summary>名次变好（数字变小），画绿色 ▲。</summary>
        Up = 1,

        /// <summary>名次变差（数字变大），画橙色 ▼。</summary>
        Down = 2
    }

    /// <summary>
    /// 纯 C# 的数值 / 时间 / 名次文案格式化（不依赖 UnityEngine，可以在没有引擎的离线断言里直接跑）。
    /// 玩法职责：把「2:00 / 1 / 8 / 5.0s / +100% / 60 节 / 0.50s」这些界面读数收成唯一一份实现，
    /// 视图层只在数值真的变化时调用一次（脏检查），所以这里的字符串分配不会进每帧热路径。
    /// 线程约定：内部共用一个 StringBuilder，只在主线程调用。
    /// </summary>
    public static class UiFormat
    {
        private static readonly StringBuilder Buf = new StringBuilder(48);
        private static readonly char[] Digit = new char[24];
        private const string Dash = "-";

        /// <summary>剩余时间 → m:ss（无尽档 ∞）：0→0:00、59.2→1:00、120→2:00（向上取整，与 Web 版一致）。</summary>
        public static string RoundTime(float seconds, bool timed)
        {
            if (!timed) return "∞";
            int total = CeilSeconds(seconds);
            Buf.Length = 0;
            AppendInt(total / 60);
            Buf.Append(':');
            AppendPadded(total % 60, 2);
            return Take();
        }

        /// <summary>已经取整过的秒数 → m:ss（视图层先算好整数秒做脏检查，再调它）。</summary>
        public static string RoundTimeOfSeconds(int totalSeconds, bool timed)
        {
            if (!timed) return "∞";
            if (totalSeconds < 0) totalSeconds = 0;
            Buf.Length = 0;
            AppendInt(totalSeconds / 60);
            Buf.Append(':');
            AppendPadded(totalSeconds % 60, 2);
            return Take();
        }

        /// <summary>秒数向上取整成整数秒（0 / 59 / 60 / 119 / 120 的边界都落在这里）。</summary>
        public static int CeilSeconds(float seconds)
        {
            if (float.IsNaN(seconds) || seconds <= 0f) return 0;
            double v = Math.Ceiling(seconds);
            if (v > 86400.0) v = 86400.0;
            return (int)v;
        }

        /// <summary>名次 → 「1 / 8」。</summary>
        public static string Rank(int rank, int total)
        {
            Buf.Length = 0;
            AppendInt(rank);
            Buf.Append(" / ");
            AppendInt(total);
            return Take();
        }

        /// <summary>比较前后两帧的名次，给出升降方向（数字变小 = 上升）。</summary>
        public static RankTrend Trend(int previousRank, int currentRank)
        {
            if (previousRank <= 0 || currentRank <= 0) return RankTrend.Flat;
            if (currentRank < previousRank) return RankTrend.Up;
            if (currentRank > previousRank) return RankTrend.Down;
            return RankTrend.Flat;
        }

        /// <summary>升降箭头字形（空串 = 不画）。</summary>
        public static string Arrow(RankTrend trend)
        {
            if (trend == RankTrend.Up) return "▲";
            if (trend == RankTrend.Down) return "▼";
            return string.Empty;
        }

        /// <summary>整数 → 文本（16 / 0 / -3）。</summary>
        public static string Int(int value)
        {
            Buf.Length = 0;
            AppendInt(value);
            return Take();
        }

        /// <summary>一位小数（5.0 / 10.0 / 0.1）；NaN → "-"。</summary>
        public static string OneDecimal(float value)
        {
            Buf.Length = 0;
            AppendFixed(value, 1);
            return Take();
        }

        /// <summary>两位小数（1.00 / 0.35 / 0.09）；NaN → "-"。</summary>
        public static string TwoDecimals(float value)
        {
            Buf.Length = 0;
            AppendFixed(value, 2);
            return Take();
        }

        /// <summary>道具剩余秒数 → 「5.0s」（0 时由视图层隐藏整条，不显示 0.0s）。</summary>
        public static string BuffSeconds(float seconds)
        {
            Buf.Length = 0;
            AppendFixed(seconds, 1);
            Buf.Append('s');
            return Take();
        }

        /// <summary>速度平滑 / 静止保护 → 「0.50s」。</summary>
        public static string Seconds2(float seconds)
        {
            Buf.Length = 0;
            AppendFixed(seconds, 2);
            Buf.Append('s');
            return Take();
        }

        /// <summary>体感倍率 → 「1.00×」。</summary>
        public static string SpeedScale(float value)
        {
            Buf.Length = 0;
            AppendFixed(value, 2);
            Buf.Append('×');
            return Take();
        }

        /// <summary>0~1 → 百分比「20%」（四舍五入）。</summary>
        public static string Percent01(float value)
        {
            Buf.Length = 0;
            AppendPercent(value, false);
            return Take();
        }

        /// <summary>0~1 → 带符号百分比「+100% / -15% / +0%」（圆心横向微调用，与 Web 版同式）。</summary>
        public static string SignedPercent01(float value)
        {
            Buf.Length = 0;
            AppendPercent(value, true);
            return Take();
        }

        /// <summary>大蛇加粗倍率 → 「+100%」/「不加粗」（1.00 = 关掉）。</summary>
        public static string Girth(float multiplier)
        {
            if (float.IsNaN(multiplier) || multiplier <= 1.0001f) return "不加粗";
            Buf.Length = 0;
            Buf.Append('+');
            AppendInt(RoundHalfUp((multiplier - 1f) * 100f));
            Buf.Append('%');
            return Take();
        }

        /// <summary>减速尺度 → 「60 节」。</summary>
        public static string Segments(int segments)
        {
            Buf.Length = 0;
            AppendInt(segments);
            Buf.Append(" 节");
            return Take();
        }

        /// <summary>浮点节数 → 「60 节」（四舍五入，滑块步长 5）。</summary>
        public static string Segments(float segments)
        {
            Buf.Length = 0;
            AppendInt(RoundHalfUp(segments));
            Buf.Append(" 节");
            return Take();
        }

        /// <summary>目标角度 → 「12°」；NaN → "-"（体感诊断区）。</summary>
        public static string Angle(float degrees)
        {
            Buf.Length = 0;
            if (IsBad(degrees))
            {
                Buf.Append(Dash);
            }
            else
            {
                AppendInt(RoundHalfUp(degrees));
                Buf.Append('°');
            }
            return Take();
        }

        /// <summary>等待秒数 → 「已等待 3 秒」里的那个「3」。</summary>
        public static string WaitSeconds(float seconds)
        {
            Buf.Length = 0;
            AppendInt(RoundHalfUp(seconds));
            return Take();
        }

        /// <summary>通用浮点读数：NaN → "-"，否则两位小数（distN / centerT 等诊断字段）。</summary>
        public static string Readout(float value)
        {
            Buf.Length = 0;
            if (IsBad(value))
            {
                Buf.Append(Dash);
                return Take();
            }
            AppendFixed(value, 2);
            return Take();
        }

        // ------------------------------------------------------------------
        // 内部：全部走同一个 StringBuilder，不在热路径里拼字符串
        // ------------------------------------------------------------------

        private static string Take()
        {
            string s = Buf.ToString();
            Buf.Length = 0;
            return s;
        }

        private static bool IsBad(float v)
        {
            return float.IsNaN(v) || float.IsInfinity(v);
        }

        private static void AppendPercent(float value, bool signed)
        {
            if (IsBad(value))
            {
                Buf.Append(Dash);
                return;
            }
            int pct = RoundHalfUp(value * 100f);
            if (pct < 0)
            {
                Buf.Append('-');
                pct = -pct;
            }
            else if (signed)
            {
                Buf.Append('+');
            }
            AppendInt(pct);
            Buf.Append('%');
        }

        private static void AppendFixed(float value, int decimals)
        {
            if (IsBad(value)) { Buf.Append(Dash); return; }
            if (value > 1e9f) value = 1e9f;
            if (value < -1e9f) value = -1e9f;

            long scale = decimals == 1 ? 10L : (decimals == 2 ? 100L : 1L);
            long n = RoundHalfUp(value * scale);
            bool neg = n < 0;
            if (neg) n = -n;
            long ip = n / scale;
            long fp = n % scale;

            if (neg) Buf.Append('-');
            AppendInt(ip);
            if (decimals > 0)
            {
                Buf.Append('.');
                AppendPadded((int)fp, decimals);
            }
        }

        /// <summary>四舍五入（.5 向上，与 Web 的 Math.round 一致；负数对称）。</summary>
        private static int RoundHalfUp(float value)
        {
            if (IsBad(value)) return 0;
            double v = value;
            if (v >= 0.0) return (int)Math.Floor(v + 0.5);
            return -(int)Math.Floor(-v + 0.5);
        }

        private static void AppendInt(int value)
        {
            if (value == 0) { Buf.Append('0'); return; }
            long v = value;
            bool neg = v < 0;
            if (neg) v = -v;
            int p = Digit.Length;
            while (v > 0)
            {
                p--;
                Digit[p] = (char)('0' + (int)(v % 10));
                v /= 10;
            }
            if (neg) Buf.Append('-');
            Buf.Append(Digit, p, Digit.Length - p);
        }

        private static void AppendInt(long value)
        {
            if (value > int.MaxValue) value = int.MaxValue;
            if (value < int.MinValue) value = int.MinValue;
            AppendInt((int)value);
        }

        private static void AppendPadded(int value, int width)
        {
            int p = Digit.Length;
            int v = value < 0 ? -value : value;
            for (int i = 0; i < width; i++)
            {
                p--;
                Digit[p] = (char)('0' + v % 10);
                v /= 10;
            }
            Buf.Append(Digit, p, width);
        }
    }
}
