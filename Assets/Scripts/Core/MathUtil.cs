using UnityEngine;

namespace PoseSnake.Core
{
    /// <summary>
    /// utils.js 的 C# 版：各模块共用的数学与颜色小工具。
    /// 玩法职责：无状态纯函数；禁止在其它文件里重复实现同名逻辑（两套 Clamp 迟早会漂移）。
    /// 注意：所有随机相关函数都不在这里 —— 随机只能走 DeterministicRng（见 RngStreams）。
    /// </summary>
    public static class MathUtil
    {
        /// <summary>裁剪到 [a, b]。</summary>
        public static float Clamp(float v, float a, float b)
        {
            return v < a ? a : (v > b ? b : v);
        }

        /// <summary>裁剪到 [0, 1]。</summary>
        public static float Clamp01(float v)
        {
            return v < 0f ? 0f : (v > 1f ? 1f : v);
        }

        /// <summary>线性插值。</summary>
        public static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * t;
        }

        /// <summary>缓出曲线：起步快、末段减速（结算演出生长段用）。</summary>
        public static float EaseOutCubic(float t)
        {
            float u = 1f - t;
            return 1f - u * u * u;
        }

        /// <summary>
        /// 把角度规范到 (-PI, PI]（与 utils.js 的 while 循环同语义，保证与原型逐位一致；
        /// 不用 Mathf.Repeat，因为它在边界上的取舍与原型不同）。
        /// </summary>
        public static float NormAngle(float a)
        {
            const float Tau = Mathf.PI * 2f;
            while (a > Mathf.PI) a -= Tau;
            while (a < -Mathf.PI) a += Tau;
            return a;
        }

        /// <summary>两点距离的平方（比较大小用，省掉开方）。</summary>
        public static float Dist2(float ax, float ay, float bx, float by)
        {
            float dx = ax - bx;
            float dy = ay - by;
            return dx * dx + dy * dy;
        }

        /// <summary>帧率无关的指数平滑系数：1 - e^(-k·dt)，保证不同帧率下手感一致。</summary>
        public static float SmoothK(float k, float dt)
        {
            return 1f - Mathf.Exp(-k * dt);
        }

        /// <summary>指数衰减（粒子亮度、震屏幅度等），绝对值小于 1e-4 时归零避免长尾。</summary>
        public static float Decay(float value, float k, float dt)
        {
            float v = value * Mathf.Exp(-k * dt);
            return Mathf.Abs(v) < 1e-4f ? 0f : v;
        }

        /// <summary>#RRGGBB → Color（解析失败返回品红，便于一眼看出配置写错）。</summary>
        public static Color HexToColor(string hex)
        {
            Color c;
            if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out c)) return c;
            return Color.magenta;
        }

        /// <summary>整体加减亮度（每通道 clamp 到 0~255）。</summary>
        public static Color ShiftColor(Color c, float delta)
        {
            return new Color(
                Mathf.Clamp(c.r * 255f + delta, 0f, 255f) / 255f,
                Mathf.Clamp(c.g * 255f + delta, 0f, 255f) / 255f,
                Mathf.Clamp(c.b * 255f + delta, 0f, 255f) / 255f,
                c.a);
        }

        /// <summary>提亮：delta = t × 255。</summary>
        public static Color Lighten(Color c, float t)
        {
            return ShiftColor(c, t * 255f);
        }

        /// <summary>压暗：delta = -t × 255。</summary>
        public static Color Darken(Color c, float t)
        {
            return ShiftColor(c, -t * 255f);
        }
    }
}
