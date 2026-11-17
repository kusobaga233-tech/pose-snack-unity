using UnityEngine;
using PoseSnake.Config;

namespace PoseSnake.Input
{
    /// <summary>
    /// 体感映射的纯数学内核（pose.js 里 _processPose / _learnCenterX 的可复用部分）。
    /// 玩法职责：把「脖子-腰基准 → 圆心」「手腕距离 → 速度倍率」「死区 → 沿用上一帧角度」
    /// 「右手左右伸展极值的中点 → 圆心横向偏移」这四件事做成无状态函数，换真信号时只替换数据源，公式一行都不用改。
    /// 坐标口径：镜像后的摄像头像素坐标（x 向右、y 向下），与模拟坐标同向，不做任何翻转。
    /// </summary>
    public static class PoseMath
    {
        /// <summary>躯干基准长度下限（像素）。远距离 / 半身入画时防止归一化被放大成大数（pose.js 里两处 max(40, …)）。</summary>
        public const float MinTorsoPx = 40f;

        /// <summary>控制手的左右迟滞（像素）：双肩几乎重合时不来回跳（pose.js pickArm 的 20px）。</summary>
        public const float ArmHysteresisPx = 20f;

        /// <summary>脖子（刻度 0）→ 腰（刻度 1）插值出来的圆心基准，以及归一化用的躯干长度。</summary>
        public struct BodyFrame
        {
            /// <summary>双肩中点（刻度 0，约颈窝），镜像后像素坐标。</summary>
            public Vector2 Neck;

            /// <summary>双髋中点（刻度 1，腰）；髋点不可用时由肩宽反推出来的腰部位置。</summary>
            public Vector2 Waist;

            /// <summary>躯干中线上的圆心（未叠加「右手伸展极值中点」的横向偏移）。</summary>
            public Vector2 CenterBase;

            /// <summary>躯干基准长度（像素），一切归一化距离 / 举手高度都除它。</summary>
            public float TorsoPx;

            /// <summary>本帧腰部基准是否真的用了髋点（false = 上半身降级模式）。</summary>
            public bool UseHips;
        }

        /// <summary>
        /// 算圆心基准：圆心 = 脖子 + (腰 - 脖子) × CenterT（默认 0.35 = 胸口）。
        /// 髋点不可用时按 pose.js 的降级公式用肩宽反推腰部位置，并保持 t=0.5 与旧版四点平均等价。
        /// </summary>
        public static BodyFrame ComputeBodyFrame(
            Vector2 leftShoulder, Vector2 rightShoulder, Vector2 leftHip, Vector2 rightHip,
            bool useHips, float centerT)
        {
            BodyFrame f;
            f.Neck = new Vector2((leftShoulder.x + rightShoulder.x) * 0.5f, (leftShoulder.y + rightShoulder.y) * 0.5f);

            if (useHips)
            {
                f.Waist = new Vector2((leftHip.x + rightHip.x) * 0.5f, (leftHip.y + rightHip.y) * 0.5f);
                // 归一化尺度沿用旧算法（两侧肩→髋长度的平均），只改「圆心在哪」，死区与举手阈值行为可预期
                f.TorsoPx = Mathf.Max(MinTorsoPx, (Vector2.Distance(leftShoulder, leftHip) + Vector2.Distance(rightShoulder, rightHip)) * 0.5f);
            }
            else
            {
                // 髋点不可见：用肩宽估出腰部位置。旧版把「双肩中点 + 0.75 肩宽」当作躯干中心（即 t=0.5），
                // 所以这里反推 waist = 1.5 肩宽、torso = 1.35 肩宽，降级模式下 t=0.5 也严格等价。
                float shoulderW = Mathf.Max(MinTorsoPx, Vector2.Distance(leftShoulder, rightShoulder));
                f.Waist = new Vector2(f.Neck.x, f.Neck.y + shoulderW * 1.5f);
                f.TorsoPx = shoulderW * 1.35f;
            }

            f.UseHips = useHips;
            float t = Mathf.Clamp(centerT, GameConfig.Pose.CenterTMin, GameConfig.Pose.CenterTMax);
            f.CenterBase = new Vector2(
                f.Neck.x + (f.Waist.x - f.Neck.x) * t,
                f.Neck.y + (f.Waist.y - f.Neck.y) * t);
            return f;
        }

        /// <summary>把「右手伸展极值中点」的归一化偏移叠到圆心基准上，返回最终圆心。</summary>
        public static Vector2 ApplyCenterShift(BodyFrame frame, float shiftN)
        {
            return new Vector2(frame.CenterBase.x + shiftN * frame.TorsoPx, frame.CenterBase.y);
        }

        /// <summary>
        /// 屏幕坐标系（y 向下）里从圆心指向手腕的角度：0 = 右、+PI/2 = 下、-PI/2 = 上，正角为顺时针。
        /// 方向只认这一个量 —— 手肘、身体倾斜都不参与。
        /// </summary>
        public static float ScreenAngle(float dx, float dy)
        {
            return Mathf.Atan2(dy, dx);
        }

        /// <summary>手腕离圆心的归一化距离：按躯干长度归一化后与身高 / 胖瘦 / 离镜头远近无关。</summary>
        public static float DistanceNorm(Vector2 a, Vector2 b, float torsoPx)
        {
            if (torsoPx <= 0f) return 0f;
            return Vector2.Distance(a, b) / torsoPx;
        }

        /// <summary>死区判定：归一化距离小于 Deadzone（0.05）时角度不可靠，调用方应沿用上一帧角度。</summary>
        public static bool DeadzonePass(float distN, float deadzone)
        {
            return distN >= deadzone;
        }

        /// <summary>
        /// 归一化距离 → 目标速度倍率：[Near, Far]（0.30~0.75）线性映射到 [Min, Max]（0.65~1.80）。
        /// 区间下限按 0.05 兜底，防止滑块把 Near/Far 拖到交叉时映射退化成「非满速即满减速」的跳变。
        /// </summary>
        public static float SpeedTargetFromDist(float distN, float near, float far, float min, float max)
        {
            float span = Mathf.Max(0.05f, far - near);
            float t = Mathf.Clamp01((distN - near) / span);
            return min + (max - min) * t;
        }

        /// <summary>
        /// 速度三重防抖：0.09s 时间常数低通 → 每秒最多 Slew（3.00）的变化率限制 → 最终夹在 [Min, Max]。
        /// 第一帧（dtSec = 0）直接取目标值，与原型「首帧 alpha = 1」一致。
        /// </summary>
        public static float SmoothSpeed(float current, float target, float dtSec, float smooth, float slew, float min, float max)
        {
            float alpha = (smooth > 0f && dtSec > 0f) ? 1f - Mathf.Exp(-dtSec / smooth) : 1f;
            float next = current + (target - current) * alpha;

            float maxStep = slew * dtSec;
            if (maxStep > 0f) next = Mathf.Clamp(next, current - maxStep, current + maxStep);

            float lo = Mathf.Min(min, max);
            float hi = Mathf.Max(min, max);
            return Mathf.Clamp(next, lo, hi);
        }

        /// <summary>举手高度：手腕高于圆心多少个躯干长度（正值 = 更高）。阈值 RaiseToStart = 0.35。</summary>
        public static float RaiseRatio(float centerY, float wristY, float torsoPx)
        {
            if (torsoPx <= 0f) return 0f;
            return (centerY - wristY) / torsoPx;
        }

        // ---- 设置面板的滑块范围夹取（config.js 里 setSpeedParam / setCenterT 的合法区间）----

        /// <summary>速度下限：0.40~1.00。</summary>
        public static float ClampSpeedMin(float v, float speedMax)
        {
            return Mathf.Clamp(v, GameConfig.Pose.Speed.MinLimit, GameConfig.Pose.Speed.MinCeil);
        }

        /// <summary>速度上限：1.00~1.80。</summary>
        public static float ClampSpeedMax(float v, float speedMin)
        {
            return Mathf.Clamp(v, GameConfig.Pose.Speed.MaxFloor, GameConfig.Pose.Speed.MaxLimit);
        }

        /// <summary>起速距离：0.10~min(0.80, Far - 0.10)，保证 Far - Near ≥ 0.10。</summary>
        public static float ClampSpeedNear(float v, float far)
        {
            float hi = Mathf.Min(GameConfig.Pose.Speed.NearMax, far - 0.1f);
            float lo = GameConfig.Pose.Speed.NearMin;
            return hi < lo ? lo : Mathf.Clamp(v, lo, hi);
        }

        /// <summary>满速距离：max(0.40, Near + 0.10)~2.00。</summary>
        public static float ClampSpeedFar(float v, float near)
        {
            float lo = Mathf.Max(GameConfig.Pose.Speed.FarMin, near + 0.1f);
            return Mathf.Clamp(v, lo, GameConfig.Pose.Speed.FarMax);
        }

        /// <summary>速度平滑时间常数：0~0.60 秒。</summary>
        public static float ClampSpeedSmooth(float v)
        {
            return Mathf.Clamp(v, 0f, GameConfig.Pose.Speed.SmoothMax);
        }

        /// <summary>圆心高度刻度：0（脖子）~1（腰）。</summary>
        public static float ClampCenterT(float v)
        {
            return Mathf.Clamp(v, GameConfig.Pose.CenterTMin, GameConfig.Pose.CenterTMax);
        }

        /// <summary>圆心横向手动微调：-0.30~0.30（叠加在自动学习值上）。</summary>
        public static float ClampCenterXManual(float v)
        {
            return Mathf.Clamp(v, GameConfig.Pose.CenterX.ManualMin, GameConfig.Pose.CenterX.ManualMax);
        }

        /// <summary>
        /// 圆心横向自动偏移的学习器（每人一份，双人模式互不干扰）。
        /// 维护两个缓慢朝 0 回缩的极值：Max = 向画面右侧能伸多远，Min = 跨身体方向能伸多远；
        /// 取其中点就是「两侧等距」的圆心位置 —— 人体右臂向同侧外展比跨身体伸得远，中点自然偏右，补偿两侧加速不对称。
        /// 三重防抖：极值每帧缓慢回缩、样本不足 45 帧不采用、跨度不足 0.5 躯干不采用、结果再按 0.06 低通跟随。
        /// </summary>
        public struct CenterShiftState
        {
            /// <summary>左向伸展极值（归一化横向偏移，右为正）。</summary>
            public float Min;

            /// <summary>右向伸展极值（归一化横向偏移，右为正）。</summary>
            public float Max;

            /// <summary>已累计的有效样本数（只在死区外采样）。</summary>
            public int Samples;

            /// <summary>当前采用的横向偏移（归一化，占躯干长度的比例）。</summary>
            public float Shift;

            /// <summary>清空学习状态（换人 / 重开一局）。</summary>
            public void Reset()
            {
                Min = 0f;
                Max = 0f;
                Samples = 0;
                Shift = 0f;
            }

            /// <summary>是否已经学到可用的左右极值范围（HUD / 日志读数用）。</summary>
            public bool HasRange
            {
                get
                {
                    return Samples >= GameConfig.Pose.CenterX.MinSamples
                        && (Max - Min) >= GameConfig.Pose.CenterX.MinSpan;
                }
            }

            /// <summary>喂一帧「手腕相对躯干中线的归一化横向偏移」，返回当前应采用的偏移量（读 GameConfig 默认参数）。</summary>
            public float Step(float relXN)
            {
                return Step(relXN,
                    GameConfig.Pose.CenterX.Decay,
                    GameConfig.Pose.CenterX.MinSamples,
                    GameConfig.Pose.CenterX.MinSpan,
                    GameConfig.Pose.CenterX.MaxShift,
                    GameConfig.Pose.CenterX.Learn);
            }

            /// <summary>同上，参数显式传入（离线统计 / 对照实验用）。</summary>
            public float Step(float relXN, float decay, int minSamples, float minSpan, float maxShift, float learn)
            {
                if (float.IsNaN(relXN) || float.IsInfinity(relXN)) return Shift;

                if (Samples == 0 || float.IsNaN(Min) || float.IsNaN(Max))
                {
                    Min = relXN;
                    Max = relXN;
                }

                // 极值更新 + 朝 0 的缓慢回缩（回缩量远小于一帧内的正常位移，不影响收敛）
                float rec = float.IsNaN(decay) ? GameConfig.Pose.CenterX.Decay : decay;
                Min = Mathf.Max(-2f, Mathf.Min(relXN, Min + rec));
                Max = Mathf.Min(2f, Mathf.Max(relXN, Max - rec));
                Samples++;

                if (Samples < minSamples) return Shift;
                if (Max - Min < minSpan) return Shift;   // 没真正向两侧伸展过就别学

                // 同侧外展总比跨身体伸得远，中点理论上不会落在中线左侧；一旦为负按 0 处理，绝不把圆心往左拽
                float target = Mathf.Clamp((Min + Max) * 0.5f, 0f, maxShift);
                float k = Mathf.Clamp(float.IsNaN(learn) ? GameConfig.Pose.CenterX.Learn : learn, 0.005f, 1f);
                Shift += (target - Shift) * k;
                return Shift;
            }
        }
    }
}
