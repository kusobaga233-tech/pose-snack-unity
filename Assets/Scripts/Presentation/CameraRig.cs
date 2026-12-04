using System.Globalization;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>一块视口能看到的世界的宽高（世界单位，不含像素密度）。</summary>
    public struct ViewSize
    {
        /// <summary>可见世界宽度。</summary>
        public float W;

        /// <summary>可见世界高度。</summary>
        public float H;
    }

    /// <summary>
    /// 镜头模式：两种模式并存，旧模式一行不改（用户要拿真机测试结果再决定保留哪个）。
    /// </summary>
    public enum CameraMode
    {
        /// <summary>
        /// 旧模式（跟随）：位置低通 1-e^(-9dt)（τ = 1/9 ≈ 0.111s）+ 前瞻方向 0.22s 低通
        /// + 视野**完全**夹在世界内。以下这条路径的任何一行都不许改。
        /// </summary>
        Legacy = 0,

        /// <summary>
        /// 新模式（死区）：以当前注视点为中心的死区（视野的 25%），头在框内镜头完全冻结；
        /// 出框后按 0.35s 缓动把头顶回边缘内侧；视野最多允许一半出界。
        /// </summary>
        Deadzone = 1
    }

    /// <summary>
    /// 镜头模式的开关与存档（默认 <see cref="CameraMode.Deadzone"/> —— 用户要试新模式）。
    /// 只做「读 / 写一个枚举 + 一条 PlayerPrefs」，不碰任何相机对象；CameraRig 每帧读 <see cref="Current"/>。
    /// 离线回放只读 <see cref="Current"/>（默认值即 Deadzone），不会走到 PlayerPrefs。
    /// </summary>
    public static class CameraModeRules
    {
        /// <summary>PlayerPrefs 键（与 Sfx.MutePrefKey / Silhouette.PrefKey 同一套命名，值 0 = 跟随 / 1 = 死区）。</summary>
        public const string PrefKey = "poseSnakeCameraMode";

        /// <summary>存档值：旧模式（跟随）。</summary>
        public const int PrefLegacy = 0;

        /// <summary>存档值：新模式（死区）。</summary>
        public const int PrefDeadzone = 1;

        private static CameraMode _current = CameraMode.Deadzone;

        /// <summary>当前模式（进程内取值；默认 Deadzone —— 存档缺失时也是它）。</summary>
        public static CameraMode Current
        {
            get { return _current; }
            set { _current = value == CameraMode.Legacy ? CameraMode.Legacy : CameraMode.Deadzone; }
        }

        /// <summary>从存档读一次（键缺失 = Deadzone）。只在表现层 Build 里调 —— 离线断言不碰 PlayerPrefs。</summary>
        public static CameraMode Load()
        {
            _current = PlayerPrefs.GetInt(PrefKey, PrefDeadzone) == PrefLegacy ? CameraMode.Legacy : CameraMode.Deadzone;
            return _current;
        }

        /// <summary>切换模式并立刻落盘（设置面板用）。</summary>
        public static void Save(CameraMode mode)
        {
            Current = mode;
            PlayerPrefs.SetInt(PrefKey, mode == CameraMode.Legacy ? PrefLegacy : PrefDeadzone);
            PlayerPrefs.Save();
            Debug.Log("[Camera] 镜头模式：" + Label(mode));
        }

        /// <summary>中文名（设置面板 / 日志）。</summary>
        public static string Label(CameraMode mode)
        {
            return mode == CameraMode.Legacy ? "跟随（旧模式，原样保留）" : "死区（头在中央 25% 内镜头不动）";
        }
    }

    /// <summary>
    /// 视野与跟随的纯计算（不碰任何 UnityEngine 对象，可离线断言）。
    /// 玩法职责：把 GDD 5.3 的「短边决定跨度 / 双人 1.5 倍补偿 / 视野高上限 1900」与
    /// 「前瞻 140、上限 240、跟随系数 9」变成唯一一份可测的公式；
    /// CameraRig 只负责把结果套到 Camera 上，数值本身一个字都不另写。
    /// 对照：pose-snake/js/main.js viewRectFor()（1880-1920 行）与 updateCamera()（1946-1973 行）。
    /// </summary>
    public static class ViewRules
    {
        /// <summary>单人 / 双人（最多两块视口）。</summary>
        public const int MinPanes = 1;
        public const int MaxPanes = 2;

        /// <summary>视线目标跳变超过这个距离就认定是"复活瞬移"，直接 snap 不插值（世界单位）。</summary>
        public const float SnapDistance = 200f;

        /// <summary>体型镜头的跨度倍率上限（防手滑写成 3 倍把整个世界看光）。</summary>
        public const float MaxSpanMul = 1.5f;

        /// <summary>视口短边 ≤ 620（CSS 口径）算手机（GameConfig.View.PhoneBreakCss）。</summary>
        public static bool IsPhoneViewport(float windowW, float windowH)
        {
            return Mathf.Min(windowW, windowH) <= GameConfig.View.PhoneBreakCss;
        }

        /// <summary>
        /// 短边跨度：桌面固定 900；手机按"390 短边装 640"等比，夹在 [380, 780]；双人再乘 1.5。
        /// 注意与原型的一处有意差异：原型只在手机分支乘 SplitSpanBoost（main.js 1895 行在 if 里），
        /// 桌面双人反而不补偿；GDD 5.3-II 写的是"双人半屏再乘 1.5 倍补偿"且不限平台，这里按 GDD 走。
        /// </summary>
        public static float ShortSpan(float paneW, float paneH, int panes, bool phone)
        {
            float paneShort = Mathf.Min(paneW, paneH);
            float span;
            if (phone)
            {
                span = GameConfig.View.PhoneShortSpan * (paneShort / Mathf.Max(1f, GameConfig.View.PhoneAnchorCss));
                span = MathUtil.Clamp(span, GameConfig.View.PhoneSpanMin, GameConfig.View.PhoneSpanMax);
            }
            else
            {
                span = GameConfig.View.H;
            }
            if (panes > 1) span *= GameConfig.View.SplitSpanBoost;
            return span;
        }

        /// <summary>
        /// 算一块视口的可见世界尺寸。
        /// windowW / windowH 是**战场带**的尺寸（逻辑像素）：windowH 必须是**已经扣掉顶部界面带**的高度
        /// （用 <see cref="ArenaHeight"/> 算），否则取景比例会按"被遮住"而不是"重新取景"来算 ——
        /// Web 原版的 canvas 本身就长在 #arena（top: var(--ui-h)）里，viewRectFor 拿到的就是扣完的 cssH。
        /// panes = 1 或 2（双人左右分屏，每块视口占 1/panes 宽）。
        /// </summary>
        public static ViewSize Compute(float windowW, float windowH, int panes)
        {
            return Compute(windowW, windowH, panes, 1f);
        }

        /// <summary>
        /// 同上，但把「短边跨度」再乘一个倍率（体型镜头用：大于 1 = 视野变大 = 镜头拉远）。
        /// 倍率在夹 <see cref="GameConfig.View.MaxViewH"/> **之前**乘，所以拉远之后仍然看不到世界上下边界之外。
        /// </summary>
        public static ViewSize Compute(float windowW, float windowH, int panes, float spanMul)
        {
            if (!(spanMul >= 1f)) spanMul = 1f;      // NaN / 小于 1 一律当「不拉」
            if (spanMul > MaxSpanMul) spanMul = MaxSpanMul;
            if (panes < MinPanes) panes = MinPanes;
            if (panes > MaxPanes) panes = MaxPanes;
            if (windowW < 1f) windowW = 1f;
            if (windowH < 1f) windowH = 1f;

            float paneW = windowW / panes;
            float paneH = windowH;
            float span = ShortSpan(paneW, paneH, panes, IsPhoneViewport(windowW, windowH)) * spanMul;
            float ratio = paneW / paneH;

            ViewSize v = default(ViewSize);
            if (ratio >= 1f)
            {
                v.H = span;
                v.W = span * ratio;
            }
            else
            {
                v.W = span;
                v.H = span / ratio;
            }

            // 极端竖长条（手机双人半屏）会把高度顶到世界之外：等比截到上限，两个方向一起缩。
            float maxH = GameConfig.View.MaxViewH;
            if (v.H > maxH)
            {
                float k = maxH / v.H;
                v.H = maxH;
                v.W *= k;
            }
            return v;
        }

        // ------------------------------------------------------------------
        // 顶部界面带（Web #arena { top: var(--ui-h) }）
        // ------------------------------------------------------------------

        /// <summary>
        /// 界面带最多占视口高度的比例：极端小视口（竖屏手机）上不让 200px 的带吃掉一半战场。
        /// </summary>
        public const float MaxBandRatio = 0.45f;

        /// <summary>
        /// 战场带的逻辑高度 = 视口高 − 界面带高（夹在 [55%H, H]）。
        /// 这是 <see cref="Compute"/> 的唯一正确入参高度：战场从界面带**下沿**开始取景，不是被遮住。
        /// </summary>
        public static float ArenaHeight(float windowH, float bandH)
        {
            if (windowH < 1f) windowH = 1f;
            if (bandH <= 0f) return windowH;
            float maxBand = windowH * MaxBandRatio;
            if (bandH > maxBand) bandH = maxBand;
            if (bandH >= windowH) return 1f;
            return windowH - bandH;
        }

        /// <summary>
        /// 相机 rect 的高度（归一化）：战场带高 / 视口高，即 <c>1 − bandH/windowH</c>。
        /// 1920×1080 + 200 带 → 0.8148（= 880/1080），相机只画屏幕下方这一块；
        /// 上方那块由 UI 的界面带盖住（HudView.Band），不再吃战场像素。
        /// </summary>
        public static float ArenaRectHeight(float windowH, float bandH)
        {
            if (windowH < 1f) return 1f;
            float h = ArenaHeight(windowH, bandH) / windowH;
            if (h < 0.05f) h = 0.05f;
            if (h > 1f) h = 1f;
            return h;
        }

        /// <summary>
        /// 前瞻距离：基准 140（GDD 5.3-I），按速度线性放大，封顶 240。
        /// 原型是 min(240, speed × 0.45)（main.js 1960 行），基础速度 300 时约 135 —— 与 140 同量级；
        /// 这里按 GDD 的"140 / 240"两个绝对值实现，速度为 0 时不前瞻。
        /// </summary>
        public static float Lookahead(float speed)
        {
            if (speed <= 0f) return 0f;
            float la = GameConfig.Camera.Lookahead * (speed / GameConfig.Snake.BaseSpeed);
            return Mathf.Min(GameConfig.Camera.LookaheadMax, la);
        }

        /// <summary>注视点 + 沿朝向前瞻（模拟坐标；heading 为模拟朝向）。</summary>
        public static Vector2 WithLookahead(Vector2 targetSim, float headingRad, float speed)
        {
            float la = Lookahead(speed);
            if (la <= 0f) return targetSim;
            return new Vector2(targetSim.x + Mathf.Cos(headingRad) * la, targetSim.y + Mathf.Sin(headingRad) * la);
        }

        /// <summary>指数平滑系数：1 - e^(-follow·dt)（MathUtil.SmoothK 的转发，禁止第二份公式）。</summary>
        public static float FollowFactor(float realDt)
        {
            return MathUtil.SmoothK(GameConfig.Camera.Follow, realDt);
        }

        /// <summary>这一帧的注视点是不是"瞬移"（复活 / 开局），是就跳过插值直接对准。</summary>
        public static bool NeedsSnap(Vector2 currentSim, Vector2 desiredSim)
        {
            float dx = currentSim.x - desiredSim.x;
            float dy = currentSim.y - desiredSim.y;
            return dx * dx + dy * dy > SnapDistance * SnapDistance;
        }

        /// <summary>
        /// 把相机中心夹在世界内（原型 main.js 1928 / 1968 行的 clamp(c.x, half.w/2, W - half.w/2)）。
        /// 世界比视野还小的极端情况下退回世界中心，避免 min &gt; max 的退化区间。
        /// </summary>
        public static float ClampCenter(float value, float halfView, float worldSize)
        {
            float lo = halfView;
            float hi = worldSize - halfView;
            if (lo >= hi) return worldSize * 0.5f;
            return value < lo ? lo : (value > hi ? hi : value);
        }

        /// <summary>把一个镜头中心（模拟坐标）夹进世界内；Snap / Follow 共用这一份口径。</summary>
        public static Vector2 ClampToWorld(Vector2 centerSim, float halfViewW, float halfViewH)
        {
            return new Vector2(
                ClampCenter(centerSim.x, halfViewW, GameConfig.World.Width),
                ClampCenter(centerSim.y, halfViewH, GameConfig.World.Height));
        }

        /// <summary>
        /// 放宽版夹取（只给 <see cref="CameraMode.Deadzone"/> 用）：允许视野**最多有一半**出界，
        /// 也就是中心可以一路贴到世界边界 0 / worldSize（此时视野 = [−半宽, +半宽]，正好一半在墙外）。
        /// 旧模式继续走 <see cref="ClampToWorld"/>（视野完全在世界内），两者互不影响。
        /// 视野比世界还大（极端竖屏 / 体型镜头拉到最大）时退回世界中心，与 ClampCenter 同口径。
        /// </summary>
        public static Vector2 ClampToWorldRelaxed(Vector2 centerSim, float halfViewW, float halfViewH)
        {
            float w = GameConfig.World.Width;
            float h = GameConfig.World.Height;
            float x = halfViewW * 2f >= w ? w * 0.5f : (centerSim.x < 0f ? 0f : (centerSim.x > w ? w : centerSim.x));
            float y = halfViewH * 2f >= h ? h * 0.5f : (centerSim.y < 0f ? 0f : (centerSim.y > h ? h : centerSim.y));
            return new Vector2(x, y);
        }

        /// <summary>
        /// 一步跟随（纯计算：Snap 判定 + 指数平滑 + 夹世界）。CameraRig.Follow 与离线回放共用这一份，
        /// 保证「离线测出来的相机轨迹」就是真机跑的那条。
        /// 吸附判定只看 snapRefSim（原始蛇头），不看已加前瞻的 desired —— 见 CameraRig.Follow 的注释。
        /// </summary>
        public static Vector2 Advance(Vector2 centerSim, Vector2 desiredSim, Vector2 snapRefSim,
            float realDt, float halfViewW, float halfViewH)
        {
            if (NeedsSnap(centerSim, snapRefSim)) return ClampToWorld(desiredSim, halfViewW, halfViewH);

            float k = FollowFactor(realDt);
            return ClampToWorld(
                new Vector2(centerSim.x + (desiredSim.x - centerSim.x) * k,
                            centerSim.y + (desiredSim.y - centerSim.y) * k),
                halfViewW, halfViewH);
        }
    }

    /// <summary>
    /// 一个视口的跟随状态（纯数据，CameraFollowRules 不碰任何 UnityEngine 对象，可离线回放）。
    /// 前瞻朝向与角速度都是**跨帧**量，必须跟着视口存，不能塞进一次性的静态函数。
    /// </summary>
    public struct FollowState
    {
        /// <summary>低通后的前瞻朝向（弧度）。</summary>
        public float LookHeading;

        /// <summary>LookHeading 是否已经取过初值（死亡 / 复活后清掉，下一帧重新取朝向）。</summary>
        public bool LookValid;

        /// <summary>两路不同截止频率的朝向低通（角速度估计用；见 CameraFollowRules.Desired）。</summary>
        public float FastHeading;
        public float SlowHeading;

        /// <summary>FastHeading / SlowHeading 是否已经取过初值。</summary>
        public bool HeadValid;

        /// <summary>低通后的**有符号**角速度（弧度/秒，正 = 顺时针转向）。</summary>
        public float Omega;
    }

    /// <summary>
    /// 相机跟随的纯计算（不 new 对象、不读时间、不碰 UnityEngine 对象）。
    /// 玩法职责：把「前瞻往哪指、指多长、这一帧的注视点在哪」收敛成一份可测的公式：
    ///   · 朝向低通只平滑**前瞻方向**（跟随律本身不动）：掉头时前瞻点沿弧线转过去，不甩镜头；
    ///   · 满舵绕圈时前瞻方向会跟着蛇一起转，前瞻点因此绕出一个比蛇大得多的圆（半径 77 的蛇 →
    ///     注视点半径 ≈ 203），相机再跟这个圆，蛇头就会在屏幕上持续绕圈（真机观感 = 转圈晃）。
    ///     所以按角速度把前瞻**长度**收掉：|ω| 越大前瞻越短，满舵（ω ≈ 3.9 rad/s）时收到 ≈1 单位，
    ///     等价于「转圈时相机锁在蛇头上，不预判」；
    ///   · 角速度用「两路不同截止的朝向低通之差 / 两者稳态滞后之差」估计：对持续转向是精确的斜坡响应，
    ///     对姿态噪声是强抑制（噪声在差值里互相抵消），不会把直行时的手抖误判成在转圈。
    /// </summary>
    public static class CameraFollowRules
    {
        /// <summary>前瞻方向的低通时间常数（秒）：越大越稳，掉头时前瞻点转得越慢。</summary>
        public const float LookSmoothSec = 0.22f;

        /// <summary>角速度估计的两路朝向低通：快路 0.07s、慢路 0.22s（两者之差 = 0.15s 窗口内的转角）。</summary>
        public const float OmegaFastSec = 0.07f;
        public const float OmegaSlowSec = 0.22f;

        /// <summary>角速度估计的末级低通（秒）：滤掉两路之差里的残余抖动。</summary>
        public const float OmegaSmoothSec = 0.12f;

        /// <summary>前瞻长度减半对应的角速度（弧度/秒）：约等于半径 175 的满舵圆。</summary>
        public const float OmegaHalf = 1.15f;

        /// <summary>清空状态（死亡 / 复活 / 开局）：下一帧重新取朝向，不继承上一段轨迹的角速度。</summary>
        public static void Reset(ref FollowState s)
        {
            s.LookHeading = 0f;
            s.LookValid = false;
            s.FastHeading = 0f;
            s.SlowHeading = 0f;
            s.HeadValid = false;
            s.Omega = 0f;
        }

        /// <summary>
        /// 前瞻长度倍率：1 / (1 + (|ω| / OmegaHalf)^4)。四次方让「直行 / 缓弯」几乎不衰减，
        /// 而满舵时迅速趋近 0；ω = 3.9 时约 0.0075（140 的前瞻只剩 1 单位）。
        /// </summary>
        public static float LookScale(float absOmega)
        {
            if (!(absOmega > 0f)) return 1f;
            float f = absOmega / OmegaHalf;
            float f2 = f * f;
            return 1f / (1f + f2 * f2);
        }

        /// <summary>
        /// 复活那一帧的注视点：**零前瞻**，直接返回蛇头，并清空上一段轨迹的前瞻 / 角速度状态。
        /// 为什么单列一个方法而不是靠 speed == 0：复活帧的"蛇头必须在画面正中"是跨模块约定，
        /// 不能依赖 SpeedOf 在静止保护期恰好返回 0；这里从规则上把前瞻钉死为 0，谁改速度都不影响构图。
        /// </summary>
        public static Vector2 Respawn(ref FollowState s, Vector2 targetSim)
        {
            Reset(ref s);
            return targetSim;
        }

        /// <summary>
        /// 算这一帧的注视点，并推进跨帧状态（前瞻朝向 / 角速度）。
        /// 返回**模拟坐标**（y 向下），与 GameWorld.CamTargets 同口径。
        /// wallScale 是贴墙收前瞻的系数（由调用方按蛇头到最近墙的距离给出，1 = 不收）。
        /// frozen（开局 / 复活后的静止保护期）强制零前瞻：那 0.5~1.4 秒里蛇头必须钉在画面正中，
        /// 不能因为 GameWorld.SpeedOf 在冻结期仍返回巡航速度就把镜头推出去（实测会偏 240 单位 = 288px）。
        /// </summary>
        public static Vector2 Desired(ref FollowState s, Vector2 targetSim, float headingRad,
            float speed, bool alive, bool frozen, float wallScale, float dt)
        {
            if (!alive)
            {
                // 死亡时前瞻直接失效：注视点原地不动，相机平滑滑到死亡位置（不再跟着旧朝向）。
                s.LookValid = false;
                s.HeadValid = false;
                s.Omega = 0f;
                return targetSim;
            }
            if (frozen) speed = 0f;

            float step = dt > 0f ? dt : 0f;

            // 角速度估计：两路朝向低通（快 0.07s / 慢 0.22s）的差 = 0.15s 窗口内转过的角。
            // 对「以恒定 ω 转圈」这种斜坡输入，两路输出都滞后 ω×τ，差值 = ω×(τ慢 − τ快)，
            // 除以两者的稳态滞后差就还原出 ω（离散口径下滞后 = dt(1−k)/k，所以跟帧率无关）。
            // 对姿态噪声：两路都只保留低频，差值里的噪声被强抑制，直行时不会被误判成在转圈。
            if (!s.HeadValid)
            {
                s.FastHeading = headingRad;
                s.SlowHeading = headingRad;
                s.HeadValid = true;
            }
            else if (step > 0f)
            {
                float kf = 1f - Mathf.Exp(-step / OmegaFastSec);
                float ks = 1f - Mathf.Exp(-step / OmegaSlowSec);
                s.FastHeading += Mathf.DeltaAngle(s.FastHeading * Mathf.Rad2Deg, headingRad * Mathf.Rad2Deg) * Mathf.Deg2Rad * kf;
                s.SlowHeading += Mathf.DeltaAngle(s.SlowHeading * Mathf.Rad2Deg, headingRad * Mathf.Rad2Deg) * Mathf.Deg2Rad * ks;
            }

            float rawOmega = 0f;
            if (step > 0f)
            {
                float kf = 1f - Mathf.Exp(-step / OmegaFastSec);
                float ks = 1f - Mathf.Exp(-step / OmegaSlowSec);
                float lagFast = step * (1f - kf) / kf;
                float lagSlow = step * (1f - ks) / ks;
                float denom = lagSlow - lagFast;
                if (denom > 1e-5f)
                {
                    float dDeg = Mathf.DeltaAngle(s.SlowHeading * Mathf.Rad2Deg, s.FastHeading * Mathf.Rad2Deg);
                    rawOmega = dDeg * Mathf.Deg2Rad / denom;
                }
            }
            float kOmega = step > 0f ? 1f - Mathf.Exp(-step / OmegaSmoothSec) : 0f;
            s.Omega += (rawOmega - s.Omega) * kOmega;

            // 前瞻方向的低通（与改动前逐位一致：角度上用 LerpAngle，避免 ±π 边界跳变）。
            if (!s.LookValid)
            {
                s.LookHeading = headingRad;
                s.LookValid = true;
            }
            else if (step > 0f)
            {
                float k = 1f - Mathf.Exp(-step / LookSmoothSec);
                float deg = Mathf.LerpAngle(s.LookHeading * Mathf.Rad2Deg, headingRad * Mathf.Rad2Deg, k);
                s.LookHeading = deg * Mathf.Deg2Rad;
            }

            // 与旧实现同口径：贴墙系数乘在**速度**上再查前瞻表，而不是先查表再乘（速度顶到 240 封顶时两者不同）。
            float la = ViewRules.Lookahead(speed * wallScale) * LookScale(Mathf.Abs(s.Omega));
            if (la <= 0f) return targetSim;
            return new Vector2(
                targetSim.x + Mathf.Cos(s.LookHeading) * la,
                targetSim.y + Mathf.Sin(s.LookHeading) * la);
        }
    }

    /// <summary>
    /// 死区镜头的纯计算（不碰任何 UnityEngine 对象；CameraRig.Follow 与离线回放共用这一份，
    /// 所以离线测出来的镜头轨迹就是真机跑的那条）。
    /// 玩法职责（新模式 Deadzone 的全部规则都在这里）：
    ///   · **死区框锚在镜头上、不跟着头走**：名义半宽 = view.W × 25% / 2、半高 = view.H × 25% / 2，
    ///     1920×1080 视野 → 480×270；**触发边**再收 <see cref="EdgeInsetFrac"/>（2%）→ 470×265，
    ///     也就是原来的「边缘内侧」那条线（见 <see cref="EdgeHalf"/>）；
    ///   · 头在触发边内 → 原样返回中心（**位级不变**，镜头一个单位都不动）；
    ///   · 头出触发边 → 按 0.35s 指数缓动追，目标是**把头顶回触发边那条线**（不是把头拉回画面正中）：
    ///     只动出框的那根轴，没出框的轴完全不动；前瞻按 <see cref="LeadFrac"/> 把目标往前带一点，
    ///     并在出框后 <see cref="LeadRampSec"/> 内从 0 渐入（切换帧的目标 = 当前中心，desired 连续）。
    ///   · 为什么触发边必须与「顶回边」重合：旧实现触发在名义 25%、目标是 98%，切换帧目标会凭空
    ///     多出 2% 半框（480 视野 → 4.8 单位）；而「停」的那条边又比「触发」低 4.3 单位，低速时
    ///     会进→出→进地翻。两条边合成一条后，出框那一帧的目标就是当前中心（另加 1 帧登记延迟）。
    ///   · 为什么目标必须是「边缘」而不是「正中」：镜头要一直跟在头后面跑，稳态里头顶在触发边外
    ///     （≈ 触发边 + 速度×τ − 50% 前瞻；300 u/s、视野 1964 → 273）。若把目标设成头本身，
    ///     头一回到框内镜头就冻结、接着又出框 —— 相机会变成每 0.3 秒抽搐一下；顶到边缘则
    ///     稳态是连续运动，头停下来镜头才停。
    ///   · 满舵转圈（半径 77）整圈都落在死区内 → 镜头完全不动，比旧模式的「锁头」更稳，
    ///     旧的角速度衰减前瞻机制（LookScale / Omega）原样保留、照常每帧推进。
    /// </summary>
    public static class CameraDeadzoneRules
    {
        /// <summary>名义死区 = 当前视野的 25%（长宽各 25%：view.W*0.25 × view.H*0.25）；触发边是它的 98%。</summary>
        public const float ZoneSpanFrac = 0.25f;

        /// <summary>
        /// 出框后的缓动时间常数（秒）。旧模式的位置跟随是 1/9 ≈ 0.111s（不是 0.22s —— 0.22s 是
        /// 前瞻方向低通 CameraFollowRules.LookSmoothSec，两种模式都不动），新模式按用户要求放到 0.35s。
        /// </summary>
        public const float FollowSec = 0.35f;

        /// <summary>
        /// 「边缘内侧」的余量：名义半尺寸的 2%（480 宽 → 4.8 世界单位）。
        /// 它同时是**触发边**与**顶回边**（见 <see cref="EdgeHalf"/>）—— 两条边必须重合，
        /// 否则「头在框内 → 出框目标」会在切换帧凭空多出 2% 半框的 desired 阶跃。
        /// </summary>
        public const float EdgeInsetFrac = 0.02f;

        /// <summary>
        /// 前瞻在死区模式里的用法：把「顶回边缘」的目标往前带 50%（前瞻 140 → 少拖 70）。
        /// 好处：跑起来时镜头仍然略微前压（看得更远），而稳态里头顶仍在框外
        /// （触发边 + 速度×τ − 50%·前瞻），镜头不会因为前瞻把头顶回框内而反复起停。
        /// 满舵时 LookScale ≈ 0.0075 → 前瞻 ≈ 1 单位 → 这一项自己消失。
        /// 出框后按 <see cref="LeadRampSec"/> 从 0 渐入，避免切换帧目标突然多出 ~70 单位。
        /// </summary>
        public const float LeadFrac = 0.5f;

        /// <summary>
        /// 出框后前瞻的渐入时间（秒）：出框那一帧目标里的前瞻是 0，之后 0.15s 线性拉到 LeadFrac。
        /// 没有它的话，切换帧目标会突然多出 70 单位（位置阶跃 3.3、速度从 0 直接到 210）——
        /// 这正是「蛇脱框那一刻镜头动了一下」的第二半原因。
        /// </summary>
        public const float LeadRampSec = 0.15f;

        /// <summary>收手判定的到位余量（世界单位）：离触发边不到这么点就停，避免无限逼近的亚像素蠕动。</summary>
        public const float ArriveEps = 0.5f;

        /// <summary>名义死区半尺寸（世界单位）：view × 25% / 2。日志 / 规格口径，真正的触发边见 <see cref="EdgeHalf"/>。</summary>
        public static Vector2 HalfSize(float viewW, float viewH)
        {
            float w = viewW > 1f ? viewW : 1f;
            float h = viewH > 1f ? viewH : 1f;
            return new Vector2(w * ZoneSpanFrac * 0.5f, h * ZoneSpanFrac * 0.5f);
        }

        /// <summary>
        /// 真正的触发边 = 目标边 = 停手边：名义半尺寸再收 <see cref="EdgeInsetFrac"/>（2%）。
        /// 三者必须是同一个数：触发边与目标边不重合 → 切换帧 desired 阶跃；触发边与停手边
        /// 相差太多 → 低速时进→出→进地翻。实际死区因此是视野的 24.5%（480 → 470）。
        /// </summary>
        public static Vector2 EdgeHalf(float viewW, float viewH)
        {
            Vector2 half = HalfSize(viewW, viewH);
            float r = 1f - EdgeInsetFrac;
            return new Vector2(half.x * r, half.y * r);
        }

        /// <summary>指数缓动系数：1 - e^(-dt/FollowSec)（与旧模式同一个低通形状，只是时间常数更长）。</summary>
        public static float FollowFactor(float realDt)
        {
            if (!(realDt > 0f)) return 0f;
            return 1f - Mathf.Exp(-realDt / FollowSec);
        }

        /// <summary>点是否在死区内（诊断 / 断言用；边界算**内**。口径 = 真正的触发边）。</summary>
        public static bool Inside(Vector2 center, Vector2 point, float viewW, float viewH)
        {
            Vector2 half = EdgeHalf(viewW, viewH);
            float dx = point.x - center.x;
            float dy = point.y - center.y;
            return dx >= -half.x && dx <= half.x && dy >= -half.y && dy <= half.y;
        }

        /// <summary>
        /// 一步死区判定的纯中间量（<see cref="Advance"/> 与离线诊断共用同一份，保证「打印出来的
        /// desired」就是真机追的那个目标，不会出现第二份公式）。
        /// </summary>
        public struct DeadzoneStep
        {
            /// <summary>这一帧要追的目标（未出框的轴 = 当前中心）。</summary>
            public Vector2 Target;

            /// <summary>头是否已经出了触发边。</summary>
            public bool Outside;

            /// <summary>该轴是否还要继续追（|d| &gt; 触发边 − ArriveEps）。</summary>
            public bool NeedX;
            public bool NeedY;

            /// <summary>这一帧刚从「冻结」变成「出框」（上一帧 engaged = false）：只登记状态，目标 = 当前中心。</summary>
            public bool FirstContact;
        }

        /// <summary>
        /// 这一步的目标与判定（只算，不改状态；<see cref="Advance"/> 与诊断 / 断言共用）。
        /// engaged / leadBlend 是跨帧状态：<see cref="Advance"/> 负责推进，这里只读。
        /// </summary>
        public static DeadzoneStep Evaluate(Vector2 center, Vector2 head, Vector2 aim,
            float viewW, float viewH, bool engaged, float leadBlend)
        {
            DeadzoneStep s = new DeadzoneStep();
            Vector2 half = EdgeHalf(viewW, viewH);
            float dx = head.x - center.x;
            float dy = head.y - center.y;
            s.Outside = dx > half.x || dx < -half.x || dy > half.y || dy < -half.y;
            s.NeedX = dx > half.x - ArriveEps || dx < -(half.x - ArriveEps);
            s.NeedY = dy > half.y - ArriveEps || dy < -(half.y - ArriveEps);
            s.Target = center;
            s.FirstContact = !engaged && s.Outside;
            // 与 Advance 的三条提前返回一一对应：冻结 / 出框第一帧 / 已经到位 —— 目标都是当前中心，
            // 这样诊断打印出来的 desired 就是镜头这一帧真正追的那个点。
            if (!s.Outside && !engaged) return s;
            if (s.FirstContact || (!s.NeedX && !s.NeedY)) return s;

            // 出框轴才动：目标 = 头 − 触发边（把头顶回这一侧的边缘），再按前瞻往前带 LeadFrac。
            // 没出框轴一律**不动**（连前瞻也不许推）—— 否则头还在框里镜头就在动，死区就不成立了。
            // 触发边 = 停手边，所以头刚出框时 |d| − 触发边 ≈ 0 → 目标 ≈ 当前中心（desired 连续）。
            float blend = leadBlend < 0f ? 0f : (leadBlend > 1f ? 1f : leadBlend);
            float tx = center.x;
            float ty = center.y;
            if (s.NeedX)
            {
                float leadX = Mathf.Clamp(aim.x - head.x, -half.x, half.x) * LeadFrac * blend;
                tx = head.x - (dx > 0f ? half.x : -half.x) + leadX;
            }
            if (s.NeedY)
            {
                float leadY = Mathf.Clamp(aim.y - head.y, -half.y, half.y) * LeadFrac * blend;
                ty = head.y - (dy > 0f ? half.y : -half.y) + leadY;
            }
            s.Target = new Vector2(tx, ty);
            return s;
        }

        /// <summary>
        /// 一步跟随（纯计算）。head = 蛇头（模拟坐标，触发死区用）；aim = 已经带好「按角速度衰减的前瞻」
        /// 的注视点（<see cref="CameraFollowRules.Desired"/> 的输出）。
        /// engaged 是跨帧的「镜头正在追」状态（滞回）：没出框过 → 一直冻结；追到头顶回触发边内侧 → 松手。
        /// leadBlend 是前瞻渐入（0…1）：出框那一帧为 0，之后 <see cref="LeadRampSec"/> 内线性拉满。
        /// 返回新的镜头中心；冻结时返回的就是传入的 center（位级不变）。
        /// </summary>
        public static Vector2 Advance(Vector2 center, Vector2 head, Vector2 aim, float realDt,
            float viewW, float viewH, ref bool engaged, ref float leadBlend)
        {
            DeadzoneStep plan = Evaluate(center, head, aim, viewW, viewH, engaged, leadBlend);

            if (!plan.Outside && !engaged)
            {
                leadBlend = 0f;
                return center;   // 死区生效：镜头位置冻结（不是"速度 0"，是根本不算）
            }
            if (plan.FirstContact)
            {
                // 出框那一帧只登记、不动：这一帧的 desired 就是当前中心（切换帧前后差 = 0），
                // 下一帧起才带着（尚为 0 的）前瞻开始追。代价是 1 帧（16ms）延迟，肉眼不可见。
                engaged = true;
                leadBlend = 0f;
                return center;
            }
            if (!plan.NeedX && !plan.NeedY)
            {
                engaged = false;   // 已经顶回触发边内侧：停
                leadBlend = 0f;
                return center;
            }
            engaged = true;

            float k = FollowFactor(realDt);
            Vector2 next = new Vector2(
                center.x + (plan.Target.x - center.x) * k,
                center.y + (plan.Target.y - center.y) * k);

            // 前瞻渐入放在「算完这一步」之后：切换帧用的是上一帧的 blend（= 0），所以这一帧的目标
            // 里没有前瞻；下一帧起才按 0.15s 斜坡加进去（目标每秒只多 70/0.15 ≈ 467 单位，
            // 再过 0.35s 低通 → 相机速度是渐入的，不会从 0 直接跳到 210）。
            leadBlend += (realDt > 0f ? realDt : 0f) / LeadRampSec;
            if (leadBlend > 1f) leadBlend = 1f;
            return next;
        }
    }

    /// <summary>
    /// 相机机架：1~2 台正交相机（双人左右分屏），只平移不旋转（GDD 5.3-I：战场永远正朝向）。
    /// 玩法职责：
    ///   · 视野尺寸只读 ViewRules；
    ///   · 每块视口各自跟自己的注视点（GameWorld.CamTargets，死亡停在原地、复活瞬移）；
    ///   · 震屏 / 推镜由 Fx 提供，这里只负责套到 transform 与 orthographicSize 上（不参与任何规则）。
    /// </summary>
    public sealed class CameraRig
    {
        private readonly Camera[] _cams = new Camera[ViewRules.MaxPanes];
        private readonly GameObject[] _go = new GameObject[ViewRules.MaxPanes];
        private readonly Vector2[] _center = new Vector2[ViewRules.MaxPanes];
        /// <summary>每块视口的死区滞回：镜头正在追（true）才会继续追到「头顶回触发边内侧」为止。</summary>
        private readonly bool[] _deadzoneEngaged = new bool[ViewRules.MaxPanes];
        /// <summary>每块视口的前瞻渐入（0…1）：出框后按 0.15s 线性拉满，见 CameraDeadzoneRules.LeadRampSec。</summary>
        private readonly float[] _deadzoneLead = new float[ViewRules.MaxPanes];

        /// <summary>超采样通道（开关 = PresConst.Render.SuperSampleScale；1.0 时完全不动这台机架）。</summary>
        private readonly SuperSamplePass _superSample = new SuperSamplePass();

        private Transform _parent;
        private int _panes = 1;
        private float _windowW = 1600f;
        private float _windowH = 900f;
        /// <summary>顶部界面带的逻辑高度（0 = 不收缩；由 ArenaPresenter 从 UiLayout.BandH 每帧喂进来）。</summary>
        private float _bandH;
        /// <summary>结算演出：界面带暂时不存在，战场带占满全屏（= Web 的 body.result-mode #arena{top:0}）。</summary>
        private bool _bandCollapsed;
        /// <summary>战场带的逻辑高度 = 视口高 − 界面带高；ViewRules.Compute 用的是这个，不是 _windowH。</summary>
        private float _arenaH = 900f;
        /// <summary>整屏底色相机（见 EnsureClearCamera）；不参与分屏、不画图元，只清屏。</summary>
        private GameObject _clearGo;
        private Camera _clearCam;
        private ViewSize _view;
        private float _zoom = 1f;

        /// <summary>体型镜头状态（档位 + 0.26s ease-out 过渡；规则见 BodyZoomRules / BodyZoomTrack）。</summary>
        private BodyZoomTrack _bodyTrack = BodyZoomTrack.Create();

        // [Render] 视口读数的去重快照（稳态零分配、不刷日志）
        private float _logWindowW = -1f;
        private float _logWindowH = -1f;
        private float _logBandH = -1f;
        private int _logPanes = -1;
        private int _logCams = -1;
        private bool _logCollapsed;

        /// <summary>整屏底色相机的 depth：必须排在所有战场相机（-10 / -9）之前。</summary>
        private const float ClearCameraDepth = -20f;
        private Vector2 _shakeSim = Vector2.zero;
        private Color _background = PresPalette.BaseBottom;

        public CameraRig()
        {
            _view = ViewRules.Compute(_windowW, _windowH, _panes);
            Vector2 c = GameConfig.World.Center;
            _center[0] = c;
            _center[1] = c;
        }

        /// <summary>当前分屏块数。</summary>
        public int Panes { get { return _panes; } }

        /// <summary>当前可见世界尺寸（每块视口；已按"战场带"而不是全屏算）。</summary>
        public ViewSize View { get { return _view; } }

        /// <summary>当前战场带的逻辑高度（= 视口高 − 界面带高；结算演出时 = 全屏高）。</summary>
        public float ArenaHeight { get { return _arenaH; } }

        /// <summary>当前顶部界面带的逻辑高度（结算演出时为 0 = 整屏取景）。</summary>
        public float BandHeight { get { return _bandCollapsed ? 0f : _bandH; } }

        /// <summary>推镜倍率（1 = 正常；影格冲击时 &gt;1 表示推近）。</summary>
        public float Zoom { get { return _zoom; } }

        /// <summary>体型镜头当前跨度倍率（1 = 不拉远；诊断与录像复盘用）。</summary>
        public float BodyZoom { get { return _bodyTrack.Zoom; } }

        /// <summary>体型镜头当前档位（0 / 1 / 2）。</summary>
        public int BodyTier { get { return _bodyTrack.Tier; } }

        /// <summary>相机背景色（正交 + 背景图元盖满，只在边缘露出一线，取底色最深的一档）。</summary>
        public Color Background { get { return _background; } }

        /// <summary>第 pane 块视口的相机（M6 投影 HUD 用；越界返回第 0 台）。</summary>
        public Camera CameraAt(int pane)
        {
            if (pane < 0 || pane >= _cams.Length) return _cams[0];
            return _cams[pane] != null ? _cams[pane] : _cams[0];
        }

        /// <summary>
        /// 这一层的相机**还有没有一台在画**（全关 = 这一层不该出现在画面上）。
        /// 用途：主页观战期间 Boot 只把对局相机关掉（不 Dispose 表现层），而网格 / 素材层 /
        /// 粒子仍然是活的、会被**别的**相机（主页观战的那台）一起渲出来 —— 见
        /// <see cref="ArenaPresenter.SuspendOtherPresenters"/> 的注释（真机「中心暗区 + 只剩头」的根因）。
        /// </summary>
        public bool AnyCameraEnabled
        {
            get
            {
                for (int i = 0; i < _cams.Length; i++)
                {
                    Camera cam = _cams[i];
                    if (cam != null && cam.enabled) return true;
                }
                return false;
            }
        }

        /// <summary>建相机（幂等；改分屏块数时复用已有相机）。</summary>
        public void Build(Transform parent, int panes)
        {
            _parent = parent;
            // 镜头模式存档（缺失 = Deadzone）只在这里读一次：切换由设置面板 CameraModeRules.Save 落盘。
            CameraModeRules.Load();
            for (int i = 0; i < _cams.Length; i++)
            {
                if (_cams[i] == null)
                {
                    GameObject go = new GameObject("ArenaCamera_" + i);
                    go.hideFlags = HideFlags.DontSave;
                    if (parent != null) go.transform.SetParent(parent, false);
                    Camera cam = go.AddComponent<Camera>();
                    cam.orthographic = true;
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = _background;
                    cam.allowHDR = false;
                    cam.allowMSAA = false;
                    cam.useOcclusionCulling = false;
                    cam.nearClipPlane = 0.1f;
                    cam.farClipPlane = 100f;
                    cam.depth = -10 + i;
                    cam.rect = new Rect(0f, 0f, 1f, 1f);
                    cam.enabled = i < panes;   // 防御：建出来就按块数决定开关
                    _go[i] = go;
                    _cams[i] = cam;
                }
            }
            // 整屏底色相机：战场相机只画「界面带以下」，上方那块得有人清屏（见 EnsureClearCamera）
            EnsureClearCamera(parent);

            // 必须在相机创建之后调用：SetPanes 是唯一会关掉多余分屏相机的地方。
            // 放在创建之前（历史写法）会让单人局残留一台 depth=-9、全屏、SolidColor 的 cam1，
            // 它的中心永远钉在世界中心 → 像素由它画，看起来就是"相机完全不动"。
            SetPanes(panes);
            ApplyTransforms();
            LogCameraMode();
        }

        /// <summary>
        /// 打一行 `[Camera]` 模式读数（只在建机架时打一次）：死区尺寸按**当前视野**算，
        /// 所以 16:9 + 200 界面带（视野 ≈1964×900）时名义是 491×225、触发边（98%）是 481×220；
        /// 纯 1920×1080 视野时名义 480×270、触发边 470×265。
        /// </summary>
        private void LogCameraMode()
        {
            if (CameraModeRules.Current == CameraMode.Deadzone)
            {
                Vector2 half = CameraDeadzoneRules.HalfSize(_view.W, _view.H);
                Vector2 edge = CameraDeadzoneRules.EdgeHalf(_view.W, _view.H);
                Debug.Log("[Camera] 镜头模式：死区 · 死区 "
                    + (half.x * 2f).ToString("F0", CultureInfo.InvariantCulture) + "×"
                    + (half.y * 2f).ToString("F0", CultureInfo.InvariantCulture)
                    + "（视野 " + _view.W.ToString("F0", CultureInfo.InvariantCulture) + "×"
                    + _view.H.ToString("F0", CultureInfo.InvariantCulture) + " 的 25%；触发边 "
                    + (edge.x * 2f).ToString("F0", CultureInfo.InvariantCulture) + "×"
                    + (edge.y * 2f).ToString("F0", CultureInfo.InvariantCulture) + "） · 缓动 "
                    + CameraDeadzoneRules.FollowSec.ToString("F2", CultureInfo.InvariantCulture)
                    + "s · 前瞻 " + CameraDeadzoneRules.LeadRampSec.ToString("F2", CultureInfo.InvariantCulture)
                    + "s 渐入 · 边界放宽（视野最多一半出界）");
            }
            else
            {
                Debug.Log("[Camera] 镜头模式：跟随（旧模式，行为未改）");
            }
        }

        /// <summary>改分屏块数（1 / 2）；多余的相机关掉，避免它把画面再清一遍。</summary>
        public void SetPanes(int panes)
        {
            if (panes < ViewRules.MinPanes) panes = ViewRules.MinPanes;
            if (panes > ViewRules.MaxPanes) panes = ViewRules.MaxPanes;
            _panes = panes;
            for (int i = 0; i < _cams.Length; i++)
            {
                if (_cams[i] == null) continue;
                _cams[i].enabled = i < panes;
            }
            RecomputeView();
            ApplyRects();
            ApplyTransforms();
            LogRects();
            // 分屏块数变了 → 每台相机的 rect 变了：超采样缓冲与末道 blit 必须立刻按新块数重算 / 重绑。
            // 两台相机共用**同一张** RT、各自只改 rect（rect 是相对渲染目标的归一化视口），
            // 所以 pane0 = 左半、pane1 = 右半 与直接渲屏完全一致 —— 这是分屏不会错位的关键。
            _superSample.Tick(_cams, _panes, _parent);
        }

        /// <summary>
        /// 每帧调一次（ArenaPresenter.RenderFrame 的第一件事）：屏幕尺寸 / 开关变化时重建缓冲。
        /// 关闭（SuperSampleScale = 1）时只有几次整数比较与一次字符串比较，零分配、不碰相机。
        /// </summary>
        public void TickSuperSample()
        {
            _superSample.Tick(_cams, _panes, _parent);
        }

        /// <summary>当前实际渲染缓冲宽度（超采样关闭时 = 屏幕宽度；诊断 / 日志用）。</summary>
        public int RenderBufferWidth { get { return _superSample.BufferWidth; } }

        /// <summary>当前实际渲染缓冲高度（超采样关闭时 = 屏幕高度；诊断 / 日志用）。</summary>
        public int RenderBufferHeight { get { return _superSample.BufferHeight; } }

        /// <summary>屏幕尺寸变了（Boot 每帧喂一次也可以，内部只在变化时重算；界面带沿用上一次的值）。</summary>
        public void SetViewport(float windowW, float windowH)
        {
            SetViewport(windowW, windowH, _bandH);
        }

        /// <summary>
        /// 屏幕尺寸 + 顶部界面带高度（逻辑像素）。界面带高度由 UI 侧（UiLayout.BandH）给出，
        /// 表现层只把它当数字用：
        ///   · 战场带高 = windowH − bandH → 喂给 ViewRules.Compute 算世界视野（按"重新取景"而不是"上沿被遮住"）；
        ///   · 相机 rect 高度 = 战场带高 / windowH（1920×1080 + 200 → 0.8148）。
        /// 只改 rect、不改 orthographicSize 的口径：两台分屏相机各占 1/panes 宽 × 这个高度。
        /// </summary>
        public void SetViewport(float windowW, float windowH, float bandLogicalH)
        {
            if (windowW < 1f) windowW = 1f;
            if (windowH < 1f) windowH = 1f;
            if (bandLogicalH < 0f) bandLogicalH = 0f;
            bool same = Mathf.Abs(windowW - _windowW) < 0.5f
                && Mathf.Abs(windowH - _windowH) < 0.5f
                && Mathf.Abs(bandLogicalH - _bandH) < 0.5f;
            _windowW = windowW;
            _windowH = windowH;
            _bandH = bandLogicalH;
            if (same) return;
            RecomputeView();
            ApplyRects();
            ApplyTransforms();
            LogRects();
        }

        /// <summary>
        /// 结算演出：Web 的 <c>body.result-mode #arena { top: 0 }</c> —— 界面带暂时不存在，
        /// 舞台相机整屏取景（否则"冠军 1.55 屏"的舞台会被压进下方 81.5%，列高与刻度全部走形）。
        /// </summary>
        public void SetBandCollapsed(bool collapsed)
        {
            if (_bandCollapsed == collapsed) return;
            _bandCollapsed = collapsed;
            RecomputeView();
            ApplyRects();
            ApplyTransforms();
            LogRects();
        }

        /// <summary>推镜（Fx 的 zoom：1 = 正常，1.026 = 金果那一档）+ 震屏（Fx 的 shakeX/Y，模拟坐标口径）。</summary>
        public void SetScreenFx(float zoom, Vector2 shakeSim)
        {
            if (zoom < 0.05f) zoom = 0.05f;
            _zoom = zoom;
            _shakeSim = shakeSim;
            ApplyTransforms();
        }

        /// <summary>
        /// 体型镜头：蛇变长时把镜头一档一档拉远，掉回去时再收回。每帧调一次（ArenaPresenter 的相机段）。
        /// 三条口径：
        ///   · <b>档位带回差</b>（见 <see cref="BodyZoomRules.TierFor"/>）：20 / 45 节升档，跌 4 节才退档；
        ///   · <b>定时 ease-out</b>：0.26 秒从当前倍率推到目标倍率，能明确量出「拉了一下」的时长；
        ///   · <b>稳态零成本</b>：倍率到位后每帧只做一次浮点比较，不重算视野、不碰相机。
        /// anyAlive = false（玩家死亡）时整帧不动：保持死亡瞬间的档位与倍率，复活由 <see cref="SnapBodyZoom"/> 瞬切。
        /// 传进来的是**所有真人的最大长度**：双人分屏两块视口共用同一个比例尺，
        /// 否则接缝两侧的世界大小不一致，看着像两张图拼在一起。
        /// </summary>
        public void TickBodyZoom(int segments, float realDt, bool anyAlive)
        {
            bool tierChanged;
            bool wasMoving = _bodyTrack.Moving;
            bool changed = _bodyTrack.Tick(segments, realDt, anyAlive, out tierChanged);

            if (tierChanged)
            {
                Debug.Log("[Camera] 体型镜头 → 第 " + (_bodyTrack.Tier + 1) + " 档 / 共 " + BodyZoomRules.Tiers
                    + " 档（蛇长 " + segments + " 节 · 目标视野 ×"
                    + BodyZoomRules.SpanMulOf(_bodyTrack.Tier).ToString("F2", CultureInfo.InvariantCulture)
                    + " · 过渡 " + BodyZoomRules.TransitionSec.ToString("F2", CultureInfo.InvariantCulture) + "s ease-out）");
            }
            if (!changed) return;

            RecomputeView();
            ApplyTransforms();

            // 到位那一刻补一条读数日志 —— 这是「视野确实被拉远了」的唯一直接证据。
            if ((wasMoving || tierChanged) && !_bodyTrack.Moving)
            {
                Debug.Log("[Camera] 体型镜头到位：视野 ×"
                    + _bodyTrack.Zoom.ToString("F3", CultureInfo.InvariantCulture)
                    + " · 可见世界 " + _view.W.ToString("F0", CultureInfo.InvariantCulture)
                    + "×" + _view.H.ToString("F0", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        /// 复活：按新长度重新判档并**立刻**切到该档倍率（不做缓冲 / 过渡）。
        /// 与复活帧相机 Snap 同帧调用：镜头位置与视野比例一起到位，画面上不会出现「先拉到新位置、再缩放一下」。
        /// </summary>
        public void SnapBodyZoom(int segments)
        {
            if (!_bodyTrack.Respawn(segments)) return;
            RecomputeView();
            ApplyTransforms();
            Debug.Log("[Camera] 体型镜头（复活瞬切）：第 " + (_bodyTrack.Tier + 1) + " 档 / 共 " + BodyZoomRules.Tiers
                + " 档（蛇长 " + segments + " 节 · 视野 ×"
                + _bodyTrack.Zoom.ToString("F2", CultureInfo.InvariantCulture) + "）");
        }

        /// <summary>
        /// 回局内 / 重开一局：体型镜头立刻回第一档，不做过渡。
        /// 不做这一步的话，新局第一帧还会带着上一局的拉伸，看起来像镜头「忘了收」。
        /// </summary>
        public void ResetBodyZoom()
        {
            if (!_bodyTrack.HardReset()) return;
            RecomputeView();
            ApplyTransforms();
        }

        /// <summary>
        /// 立刻把某块视口对准（开局 / 复活用，不做插值）。
        /// 新模式用放宽夹取（视野最多一半出界），旧模式仍是原来的「视野完全在世界内」。
        /// </summary>
        public void Snap(int pane, Vector2 desiredSim)
        {
            if (pane < 0 || pane >= ViewRules.MaxPanes) return;
            float hw = _view.W * 0.5f;
            float hh = _view.H * 0.5f;
            _center[pane] = CameraModeRules.Current == CameraMode.Deadzone
                ? ViewRules.ClampToWorldRelaxed(desiredSim, hw, hh)
                : ViewRules.ClampToWorld(desiredSim, hw, hh);
            _deadzoneEngaged[pane] = false;   // 对准之后头一定在框内：死区滞回归零，下一帧重新判
            _deadzoneLead[pane] = 0f;         // 前瞻渐入也归零：复活帧的注视点本来就零前瞻
            ApplyTransforms();
        }

        /// <summary>
        /// 指数平滑跟随（系数 9，用 realDt —— TECH_DESIGN 4.2）。desiredSim 已经带好朝向前瞻。
        /// 旧模式：距离超过 ViewRules.SnapDistance 视为瞬移（复活），当帧直接对准；
        /// 死区模式：不看距离，复活 / 开局由 Snap 负责（见下面的重载）。
        /// </summary>
        public void Follow(int pane, Vector2 desiredSim, float realDt)
        {
            Follow(pane, desiredSim, desiredSim, realDt);
        }

        /// <summary>
        /// 与上面相同，但"瞬移吸附"只看 <paramref name="snapRefSim"/>（原始注视点，即蛇头），
        /// 不看加了前瞻的 <paramref name="desiredSim"/>。
        /// 否则姿态角度一抖，前瞻点单帧可摆 2×LookaheadMax（480）&gt; SnapDistance（200），
        /// 相机就会把"朝向抖动"误判成"复活瞬移"，每帧吸附一次 —— 真机上表现为疯狂平移。
        ///
        /// 新模式（<see cref="CameraMode.Deadzone"/>）走 <see cref="CameraDeadzoneRules"/>：
        /// 死区按蛇头判、镜头在框内绝对不动；出框后按 0.35s 缓动追；前瞻（按角速度衰减后的）只把边缘目标
        /// 往前带 50%，并在 0.15s 内渐入，不会把头顶回框内。旧模式（<see cref="CameraMode.Legacy"/>）走原来的
        /// <see cref="ViewRules.Advance"/>，一行未改。
        /// </summary>
        public void Follow(int pane, Vector2 desiredSim, Vector2 snapRefSim, float realDt)
        {
            if (pane < 0 || pane >= ViewRules.MaxPanes) return;
            float hw = _view.W * 0.5f;
            float hh = _view.H * 0.5f;

            if (CameraModeRules.Current == CameraMode.Deadzone)
            {
                // 这里**不能**再用旧模式那条「距离 > SnapDistance(200) 就当复活瞬移」的兜底。
                // 死区模式的正常行程本来就会超过 200：触发边就有 196~245（视野的 12.25%~12.5%），
                // 稳态还要再加 速度×0.35 ≈ 105。于是那条兜底会每隔 ~340 单位误判一次、当帧把镜头
                // 从冻结位硬拽到「蛇头 + 140 前瞻」—— 实测单帧 345 单位，正是用户报的
                // 「蛇脱离上一个头部区域时镜头跳」。复活有硬信号：ArenaPresenter 的 justRespawned
                // （以及首帧 / 出画）走 Snap，不靠距离猜。
                bool engaged = _deadzoneEngaged[pane];
                float lead = _deadzoneLead[pane];
                Vector2 next = CameraDeadzoneRules.Advance(_center[pane], snapRefSim, desiredSim, realDt,
                    _view.W, _view.H, ref engaged, ref lead);
                _deadzoneEngaged[pane] = engaged;
                _deadzoneLead[pane] = lead;
                _center[pane] = ViewRules.ClampToWorldRelaxed(next, hw, hh);
                ApplyTransforms();
                return;
            }

            _center[pane] = ViewRules.Advance(_center[pane], desiredSim, snapRefSim, realDt, hw, hh);
            ApplyTransforms();
        }

        /// <summary>当前注视点（模拟坐标，不含震屏 / 推镜）。</summary>
        public Vector2 CenterSim(int pane)        {
            if (pane < 0 || pane >= ViewRules.MaxPanes) return _center[0];
            return _center[pane];
        }

        /// <summary>
        /// 直接指定一台相机的世界中心与视野高度（结算舞台用：舞台在离战场很远的坐标里，
        /// 不能再走 ViewRules 的战场视野规则）。
        /// </summary>
        public void ApplyWorldCenter(int pane, float centerWorldX, float centerWorldY, float viewHeight)
        {
            if (pane < 0 || pane >= _cams.Length || _cams[pane] == null) return;
            Camera cam = _cams[pane];
            cam.transform.position = new Vector3(centerWorldX, centerWorldY, PresConst.CameraZ);
            cam.transform.rotation = Quaternion.identity;
            cam.orthographicSize = Mathf.Max(1f, viewHeight) * 0.5f;
        }

        /// <summary>第 pane 块视口当前实际可见的世界矩形（已含推镜与震屏；y 向上）。</summary>
        public Rect ViewRectWorld(int pane)
        {
            Camera cam = CameraAt(pane);
            float aspect = cam != null && cam.aspect > 0.0001f ? cam.aspect : (_view.W / Mathf.Max(1f, _view.H));
            float h = _view.H / _zoom;
            float w = h * aspect;

            Vector2 c = CenterSim(pane);
            float cx = c.x + _shakeSim.x;
            float cy = -c.y - _shakeSim.y;
            return new Rect(cx - w * 0.5f, cy - h * 0.5f, w, h);
        }

        /// <summary>释放相机对象。</summary>
        public void Dispose()
        {
            // 先解绑 / 释放超采样（RT + 末道 blit 相机），再销毁战场相机，避免相机持着已释放的 RT
            _superSample.Release(_cams);
            for (int i = 0; i < _go.Length; i++)
            {
                if (_go[i] != null) Object.DestroyImmediate(_go[i]);
                _go[i] = null;
                _cams[i] = null;
            }
            if (_clearGo != null) Object.DestroyImmediate(_clearGo);
            _clearGo = null;
            _clearCam = null;
            _parent = null;
        }

        // ------------------------------------------------------------------
        // 视口（战场带 = 屏幕 − 顶部界面带）
        // ------------------------------------------------------------------

        /// <summary>
        /// 重算每块视口的可见世界尺寸：用**战场带**高，不是全屏高。
        /// 这一步决定了"重新取景"还是"上沿被遮住" —— 全屏算会让纵向可视范围凭空少 (bandH/windowH)。
        /// </summary>
        private void RecomputeView()
        {
            float h = _bandCollapsed ? _windowH : ViewRules.ArenaHeight(_windowH, _bandH);
            _arenaH = h;
            _view = ViewRules.Compute(_windowW, h, _panes, _bodyTrack.Zoom);
        }

        /// <summary>
        /// 把每台相机摆到屏幕上：左起第 i 块占 1/panes 宽、高度 = 战场带高 / 视口高（贴屏幕**下沿**）。
        /// 关着的相机回到整屏矩形（与创建时的状态一致，避免残留半屏 rect）。
        /// </summary>
        private void ApplyRects()
        {
            float w = 1f / _panes;
            float h = _bandCollapsed ? 1f : ViewRules.ArenaRectHeight(_windowH, _bandH);
            for (int i = 0; i < _cams.Length; i++)
            {
                Camera cam = _cams[i];
                if (cam == null) continue;
                cam.rect = cam.enabled ? new Rect(i * w, 0f, w, h) : new Rect(0f, 0f, 1f, 1f);
            }
        }

        /// <summary>
        /// 建整屏底色相机（幂等）。为什么必须有：相机只清自己 rect 内的像素，屏幕上方那 18.5%
        /// 没有任何战场相机覆盖，会留着上一帧的旧内容（准备层 0.72 的遮罩是半透明的，一眼就能看见）。
        /// 这台相机 cullingMask = 0（不画任何图元）、depth 最低（-20），每帧只做一次整屏清色。
        /// </summary>
        private void EnsureClearCamera(Transform parent)
        {
            if (_clearCam != null) return;

            GameObject go = new GameObject("ArenaClearCamera");
            go.hideFlags = HideFlags.DontSave;
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(0f, 0f, PresConst.CameraZ);

            Camera cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 1f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = _background;
            cam.cullingMask = 0;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.useOcclusionCulling = false;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;
            cam.depth = ClearCameraDepth;
            cam.rect = new Rect(0f, 0f, 1f, 1f);
            cam.enabled = true;

            _clearGo = go;
            _clearCam = cam;
        }

        /// <summary>
        /// 打一行 `[Render]` 视口读数（配置真的变了才打）。这是"相机到底占了屏幕哪一块"的唯一权威读数：
        /// 1080p + 200 界面带时应为 <c>cam0 rect=(0.0000,0.0000,1.0000,0.8148)</c>；
        /// 双人分屏时应为 <c>cam0 rect=(0.0000,0.0000,0.5000,0.8148)</c> + <c>cam1 rect=(0.5000,...)</c>。
        /// </summary>
        private void LogRects()
        {
            // 相机还没建出来时（Boot 先 SetViewport、后 Build）也要打一条：cam 数变化同样算"配置变了"，
            // 否则第一条没有 rect 读数，之后就再也打不出来（去重把第二次吞掉）。
            int camCount = 0;
            for (int i = 0; i < _cams.Length; i++)
            {
                if (_cams[i] != null) camCount++;
            }
            if (Mathf.Abs(_logWindowW - _windowW) < 0.5f && Mathf.Abs(_logWindowH - _windowH) < 0.5f
                && Mathf.Abs(_logBandH - _bandH) < 0.5f && _logPanes == _panes && _logCollapsed == _bandCollapsed
                && _logCams == camCount)
            {
                return;
            }
            _logWindowW = _windowW;
            _logWindowH = _windowH;
            _logBandH = _bandH;
            _logPanes = _panes;
            _logCams = camCount;
            _logCollapsed = _bandCollapsed;

            string s = "[Render] 战场带：视口 "
                + _windowW.ToString("F0", CultureInfo.InvariantCulture) + "×"
                + _windowH.ToString("F0", CultureInfo.InvariantCulture)
                + " − 界面带 " + (_bandCollapsed ? 0f : _bandH).ToString("F0", CultureInfo.InvariantCulture)
                + " → 战场 " + _windowW.ToString("F0", CultureInfo.InvariantCulture) + "×"
                + _arenaH.ToString("F0", CultureInfo.InvariantCulture)
                + " · panes=" + _panes;
            for (int i = 0; i < _cams.Length; i++)
            {
                Camera cam = _cams[i];
                if (cam == null) continue;
                s += " · cam" + i + (cam.enabled ? string.Empty : "(off)") + " rect=("
                    + cam.rect.x.ToString("0.0000", CultureInfo.InvariantCulture) + ","
                    + cam.rect.y.ToString("0.0000", CultureInfo.InvariantCulture) + ","
                    + cam.rect.width.ToString("0.0000", CultureInfo.InvariantCulture) + ","
                    + cam.rect.height.ToString("0.0000", CultureInfo.InvariantCulture) + ")";
            }
            Debug.Log(s);
        }

        private void ApplyTransforms()
        {
            if (_clearCam != null) _clearCam.backgroundColor = _background;
            for (int i = 0; i < _cams.Length; i++)
            {
                Camera cam = _cams[i];
                if (cam == null) continue;
                Vector2 c = _center[i];
                cam.transform.position = new Vector3(
                    c.x + _shakeSim.x,
                    -c.y - _shakeSim.y,
                    PresConst.CameraZ);
                cam.transform.rotation = Quaternion.identity;
                cam.orthographicSize = _view.H * 0.5f / _zoom;
                cam.backgroundColor = _background;
            }
        }
    }
}
