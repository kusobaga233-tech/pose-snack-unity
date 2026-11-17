using UnityEngine;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 模拟坐标（Web 画布口径：x 向右、y 向下）与 Unity 世界坐标（y 向上）的唯一换算点。
    /// 玩法职责：让规则层继续用 config.js 的角度与坐标常量，表现层只在画之前翻一次 y；
    /// TECH_DESIGN 3.2 规定全世界只允许这一处翻 y，任何其它文件再写一份都会让角度常量失效。
    /// </summary>
    public static class SimSpace
    {
        /// <summary>模拟坐标 → 世界坐标（z = 0）：(x, y) → (x, -y)。</summary>
        public static Vector3 ToWorld(Vector2 sim)
        {
            return new Vector3(sim.x, -sim.y, 0f);
        }

        /// <summary>模拟坐标 → 世界坐标，并指定 z（z 只影响绘制排序，不参与任何规则）。</summary>
        public static Vector3 ToWorld(Vector2 sim, float z)
        {
            return new Vector3(sim.x, -sim.y, z);
        }

        /// <summary>世界坐标 → 模拟坐标，供命中测试 / 裁剪比较等表现层内部逻辑使用。</summary>
        public static Vector2 ToSim(Vector3 world)
        {
            return new Vector2(world.x, -world.y);
        }

        /// <summary>世界坐标（只取 xy）→ 模拟坐标。</summary>
        public static Vector2 ToSim(float x, float y)
        {
            return new Vector2(x, -y);
        }

        /// <summary>
        /// 模拟朝向（弧度，y 向下、正角 = 顺时针）→ Unity 绕 z 轴的旋转角度（度）。
        /// 推导：模拟方向 (cosθ, sinθ) 翻 y 后是 (cosθ, -sinθ)，即绕 z 轴 -θ。
        /// </summary>
        public static float ToUnityRotationDeg(float headingRad)
        {
            return -headingRad * Mathf.Rad2Deg;
        }

        /// <summary>Unity 绕 z 轴角度（度）→ 模拟朝向（弧度），是 <see cref="ToUnityRotationDeg"/> 的逆变换。</summary>
        public static float ToSimHeading(float unityDeg)
        {
            return -unityDeg * Mathf.Deg2Rad;
        }

        /// <summary>模拟朝向 → 模拟坐标下的单位方向向量。</summary>
        public static Vector2 Dir(float headingRad)
        {
            return new Vector2(Mathf.Cos(headingRad), Mathf.Sin(headingRad));
        }

        /// <summary>模拟坐标下把向量按顺时针（屏幕观感）旋转 rad。</summary>
        public static Vector2 Rotate(Vector2 v, float rad)
        {
            float c = Mathf.Cos(rad);
            float s = Mathf.Sin(rad);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        /// <summary>模拟坐标下的左法线（顺时针旋转 90°），用于给蛇身 / 描边铺宽度。</summary>
        public static Vector2 Perp(Vector2 v)
        {
            return new Vector2(-v.y, v.x);
        }

        /// <summary>以 origin 为原点、heading 为朝向，取局部坐标 (lx 前, ly 侧) 的模拟坐标点。</summary>
        public static Vector2 Local(Vector2 origin, float headingRad, float lx, float ly)
        {
            return origin + Rotate(new Vector2(lx, ly), headingRad);
        }

        /// <summary>把世界矩形（世界坐标）换成模拟坐标矩形，方便与规则层数值比较。</summary>
        public static Rect ToSimRect(Rect worldRect)
        {
            // 世界矩形 y 向上 → 模拟矩形 y 向下，下限由 upper 边翻过来
            float simY = -(worldRect.yMax);
            return new Rect(worldRect.x, simY, worldRect.width, worldRect.height);
        }
    }
}
