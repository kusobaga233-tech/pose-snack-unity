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
        /// windowW / windowH 是**整块屏幕**的尺寸（Boot 传"逻辑像素"，与 Web 的 CSS px 同口径）；
        /// panes = 1 或 2（双人左右分屏，每块视口占 1/panes 宽）。
        /// </summary>
        public static ViewSize Compute(float windowW, float windowH, int panes)
        {
            if (panes < MinPanes) panes = MinPanes;
            if (panes > MaxPanes) panes = MaxPanes;
            if (windowW < 1f) windowW = 1f;
            if (windowH < 1f) windowH = 1f;

            float paneW = windowW / panes;
            float paneH = windowH;
            float span = ShortSpan(paneW, paneH, panes, IsPhoneViewport(windowW, windowH));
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

        /// <summary>超采样通道（开关 = PresConst.Render.SuperSampleScale；1.0 时完全不动这台机架）。</summary>
        private readonly SuperSamplePass _superSample = new SuperSamplePass();

        private Transform _parent;
        private int _panes = 1;
        private float _windowW = 1600f;
        private float _windowH = 900f;
        private ViewSize _view;
        private float _zoom = 1f;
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

        /// <summary>当前可见世界尺寸（每块视口）。</summary>
        public ViewSize View { get { return _view; } }

        /// <summary>推镜倍率（1 = 正常；影格冲击时 &gt;1 表示推近）。</summary>
        public float Zoom { get { return _zoom; } }

        /// <summary>相机背景色（正交 + 背景图元盖满，只在边缘露出一线，取底色最深的一档）。</summary>
        public Color Background { get { return _background; } }

        /// <summary>第 pane 块视口的相机（M6 投影 HUD 用；越界返回第 0 台）。</summary>
        public Camera CameraAt(int pane)
        {
            if (pane < 0 || pane >= _cams.Length) return _cams[0];
            return _cams[pane] != null ? _cams[pane] : _cams[0];
        }

        /// <summary>建相机（幂等；改分屏块数时复用已有相机）。</summary>
        public void Build(Transform parent, int panes)
        {
            _parent = parent;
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
            // 必须在相机创建之后调用：SetPanes 是唯一会关掉多余分屏相机的地方。
            // 放在创建之前（历史写法）会让单人局残留一台 depth=-9、全屏、SolidColor 的 cam1，
            // 它的中心永远钉在世界中心 → 像素由它画，看起来就是"相机完全不动"。
            SetPanes(panes);
            ApplyTransforms();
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
                bool on = i < panes;
                _cams[i].enabled = on;
                _cams[i].rect = on ? new Rect(i * (1f / panes), 0f, 1f / panes, 1f) : new Rect(0f, 0f, 1f, 1f);
            }
            _view = ViewRules.Compute(_windowW, _windowH, _panes);
            ApplyTransforms();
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

        /// <summary>屏幕尺寸变了（Boot 每帧喂一次也可以，内部只在变化时重算）。</summary>
        public void SetViewport(float windowW, float windowH)
        {
            if (windowW < 1f) windowW = 1f;
            if (windowH < 1f) windowH = 1f;
            if (Mathf.Abs(windowW - _windowW) < 0.5f && Mathf.Abs(windowH - _windowH) < 0.5f) return;
            _windowW = windowW;
            _windowH = windowH;
            _view = ViewRules.Compute(_windowW, _windowH, _panes);
            ApplyTransforms();
        }

        /// <summary>推镜（Fx 的 zoom：1 = 正常，1.026 = 金果那一档）+ 震屏（Fx 的 shakeX/Y，模拟坐标口径）。</summary>
        public void SetScreenFx(float zoom, Vector2 shakeSim)
        {
            if (zoom < 0.05f) zoom = 0.05f;
            _zoom = zoom;
            _shakeSim = shakeSim;
            ApplyTransforms();
        }

        /// <summary>立刻把某块视口对准（开局 / 复活用，不做插值）。</summary>
        public void Snap(int pane, Vector2 desiredSim)
        {
            if (pane < 0 || pane >= ViewRules.MaxPanes) return;
            float halfW = _view.W * 0.5f;
            float halfH = _view.H * 0.5f;
            _center[pane].x = ViewRules.ClampCenter(desiredSim.x, halfW, GameConfig.World.Width);
            _center[pane].y = ViewRules.ClampCenter(desiredSim.y, halfH, GameConfig.World.Height);
            ApplyTransforms();
        }

        /// <summary>
        /// 指数平滑跟随（系数 9，用 realDt —— TECH_DESIGN 4.2）。desiredSim 已经带好朝向前瞻，
        /// 距离超过 ViewRules.SnapDistance 视为瞬移（复活），当帧直接对准。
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
        /// </summary>
        public void Follow(int pane, Vector2 desiredSim, Vector2 snapRefSim, float realDt)
        {
            if (pane < 0 || pane >= ViewRules.MaxPanes) return;

            if (ViewRules.NeedsSnap(_center[pane], snapRefSim))
            {
                Snap(pane, desiredSim);
                return;
            }

            float k = ViewRules.FollowFactor(realDt);
            float halfW = _view.W * 0.5f;
            float halfH = _view.H * 0.5f;
            _center[pane].x = ViewRules.ClampCenter(_center[pane].x + (desiredSim.x - _center[pane].x) * k, halfW, GameConfig.World.Width);
            _center[pane].y = ViewRules.ClampCenter(_center[pane].y + (desiredSim.y - _center[pane].y) * k, halfH, GameConfig.World.Height);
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
            _parent = null;
        }

        private void ApplyTransforms()
        {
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
