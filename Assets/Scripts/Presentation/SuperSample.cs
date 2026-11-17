using System.Globalization;
using System.Text;
using UnityEngine;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 超采样（supersampling）的最后一道工序：把放大缓冲整屏贴回屏幕。
    /// 为什么需要一个**独立相机**：战场相机一旦设置了 targetTexture，它的 CameraTarget 就是那张纹理，
    /// 自己没法"贴到 backbuffer"；按 depth 排最后（100）的一台空相机 + OnPostRender 里的
    /// Graphics.Blit 是 built-in RP 里最稳的写法，且完全不干扰 UGUI —— Overlay Canvas 在**所有相机之后**绘制，
    /// 所以 HUD / 标题 / 结算页仍然是 1080p 原生分辨率，不参与超采样（文字不会被糊）。
    /// </summary>
    internal sealed class SuperSampleBlit : MonoBehaviour
    {
        /// <summary>要贴回屏幕的缓冲（由 SuperSamplePass 赋值；null = 什么都不做）。</summary>
        public RenderTexture Source;

        /// <summary>相机渲完之后整屏贴一次（整屏覆盖，不需要额外清屏）。</summary>
        private void OnPostRender()
        {
            if (Source == null) return;
            // dest 传 null = 当前渲染目标 = 屏幕 backbuffer（OnPostRender 里它已经是 backbuffer）
            Graphics.Blit(Source, null as RenderTexture);
        }
    }

    /// <summary>
    /// 自管超采样：两台战场相机渲进一张 N 倍缓冲，帧末一次 blit 降到屏幕分辨率。
    /// 玩法职责：
    ///   · **开关**只读 <see cref="PresConst.Render.SuperSampleScale"/>（1.0 = 关闭，默认）；
    ///   · 关闭时每帧只做几次整数比较，不建 RT、不建相机、不动任何 targetTexture
    ///     —— 也就是说 scale=1 时画面与"没有这个功能"逐像素一致；
    ///   · 打开时按屏幕尺寸 × scale 建 RT，**两台相机共用同一张** RT、各自的 Camera.rect 不变
    ///     （rect 是相对渲染目标的归一化视口，所以 pane0 = 左半、pane1 = 右半 的行为与直接渲屏完全一样），
    ///     这正是分屏最容易翻车的地方：只要"每台相机一张 RT + 两次局部 blit"就会错位，
    ///     共用一张 RT + 一次整屏 blit 从结构上排除了这个错位；
    ///   · 屏幕尺寸变化（编辑器拉窗口 / 设备切换分辨率）时自动重建；
    ///   · 日志 `[Render] screen=… buffer=… scale=…` 在实际生效那一刻打一次（配置不变不重复刷）。
    ///
    /// 代价（为什么默认关闭）：填充率按 scale² 涨。1.5 → 2.25×、2.0 → 4× 的像素与带宽。
    /// Amlogic 这类弱 GPU 在 1080p 下已经是"刚好差一点满 60"（真机 33.3ms = 正好两个 vsync 周期），
    /// 再乘 2.25 一定掉帧；编辑器里的实测数据见 docs / 交付报告。
    /// </summary>
    internal sealed class SuperSamplePass
    {
        /// <summary>末道 blit 相机的对象名（Hierarchy 里可直接看到）。</summary>
        private const string BlitCameraName = "PoseSnakeSuperSampleBlit";

        /// <summary>末道 blit 相机的 depth：必须排在所有战场相机（-10 / -9）之后。</summary>
        private const float BlitCameraDepth = 100f;

        /// <summary>缓冲的深度位数：全工程材质都是 ZWrite Off + 透明队列，深度只为驱动兼容留一点余量。</summary>
        private const int BufferDepthBits = 16;

        private RenderTexture _rt;
        private GameObject _blitGo;
        private Camera _blitCam;
        private SuperSampleBlit _blit;
        private int _bufferW;
        private int _bufferH;
        private readonly StringBuilder _sb = new StringBuilder(320);

        // 日志去重的整数快照：只在配置真的变了才拼字符串（稳态零分配，30fps 的盒子也扛得住）
        private bool _logged;
        private int _logScreenW;
        private int _logScreenH;
        private int _logBufferW;
        private int _logBufferH;
        private int _logPanes;
        private bool _logOn;

        /// <summary>当前是否真的在超采样（RT 已建好并绑给相机）。</summary>
        public bool Active { get { return _rt != null; } }

        /// <summary>当前渲染缓冲宽度（关闭时 = 屏幕宽度）。</summary>
        public int BufferWidth { get { return _rt != null ? _bufferW : Screen.width; } }

        /// <summary>当前渲染缓冲高度（关闭时 = 屏幕高度）。</summary>
        public int BufferHeight { get { return _rt != null ? _bufferH : Screen.height; } }

        /// <summary>
        /// 每帧调一次（幂等）：读开关 → 需要时建 / 重建缓冲 → 把缓冲绑到所有开着的相机。
        /// 关闭时只走一次早退，不产生任何分配。
        /// </summary>
        public void Tick(Camera[] cams, int panes, Transform parent)
        {
            int sw = Screen.width;
            int sh = Screen.height;
            if (sw < 1) sw = 1;
            if (sh < 1) sh = 1;

            float scale = PresConst.Render.SuperSampleScale;

            if (scale <= 1f)
            {
                // 关闭：保证不留任何痕迹（RT / blit 相机 / 相机的 targetTexture 全部还原）
                if (_rt != null) Release(cams);
                LogConfig(sw, sh, sw, sh, 1f, panes, cams, false);
                return;
            }
            if (scale > PresConst.Render.SuperSampleScaleMax) scale = PresConst.Render.SuperSampleScaleMax;

            int bw = Mathf.RoundToInt(sw * scale);
            int bh = Mathf.RoundToInt(sh * scale);
            bw -= bw & 1;      // 取偶：部分 GLES 驱动对奇数尺寸的 RT 采样有半像素偏移
            bh -= bh & 1;
            int maxSide = SystemInfo.maxTextureSize;
            if (bw > maxSide) bw = maxSide & ~1;
            if (bh > maxSide) bh = maxSide & ~1;
            if (bw < 2) bw = 2;
            if (bh < 2) bh = 2;

            if (_rt != null && (_bufferW != bw || _bufferH != bh)) Release(cams);
            if (_rt == null) Create(cams, bw, bh, parent);

            Bind(cams);
            LogConfig(sw, sh, bw, bh, scale, panes, cams, true);
        }

        /// <summary>释放缓冲 / blit 相机，并把相机的 targetTexture 还原成屏幕（幂等）。</summary>
        public void Release(Camera[] cams)
        {
            if (cams != null)
            {
                for (int i = 0; i < cams.Length; i++)
                {
                    Camera cam = cams[i];
                    if (cam == null) continue;
                    if (cam.targetTexture == _rt) cam.targetTexture = null;
                }
            }

            if (_blit != null) _blit.Source = null;
            _blit = null;

            if (_blitCam != null)
            {
                _blitCam.targetTexture = null;
                _blitCam.enabled = false;
            }
            _blitCam = null;

            if (_blitGo != null) Object.DestroyImmediate(_blitGo);
            _blitGo = null;

            if (_rt != null)
            {
                _rt.Release();
                Object.DestroyImmediate(_rt);
                _rt = null;
            }

            _bufferW = 0;
            _bufferH = 0;
            _logged = false;   // 下次再打开时允许重新打一行
        }

        // ------------------------------------------------------------------
        // 内部
        // ------------------------------------------------------------------

        /// <summary>建 RT + 末道 blit 相机（两者是一体的：没有 blit 相机，RT 内容就上不了屏）。</summary>
        private void Create(Camera[] cams, int bw, int bh, Transform parent)
        {
            RenderTexture rt = new RenderTexture(bw, bh, BufferDepthBits, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Default);
            rt.name = "PoseSnakeSuperSample";
            rt.hideFlags = HideFlags.DontSave;
            rt.filterMode = FilterMode.Bilinear;   // 降采样用双线性：1.5× 时每个目标像素吃到 2×2 源像素
            rt.wrapMode = TextureWrapMode.Clamp;
            rt.antiAliasing = 1;                   // 用户口径：不开 MSAA（超采样本身就替代了它）
            rt.useMipMap = false;
            rt.autoGenerateMips = false;
            if (!rt.Create())
            {
                Debug.LogError("[Render] 超采样缓冲创建失败（" + bw + "×" + bh + "），退回直接渲屏");
                Object.DestroyImmediate(rt);
                return;
            }

            _rt = rt;
            _bufferW = bw;
            _bufferH = bh;

            GameObject go = new GameObject(BlitCameraName);
            go.hideFlags = HideFlags.DontSave;
            if (parent != null) go.transform.SetParent(parent, false);
            Camera cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 1f;
            cam.clearFlags = CameraClearFlags.SolidColor;   // 整屏都会被 blit 盖住；清一次防止未初始化 backbuffer 花屏
            cam.backgroundColor = Color.black;
            cam.cullingMask = 0;                             // 不画任何图元，只负责 blit
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.useOcclusionCulling = false;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 1f;
            cam.rect = new Rect(0f, 0f, 1f, 1f);             // 必须整屏，否则 blit 只盖一角
            cam.depth = BlitCameraDepth;                     // 最后渲染：战场相机都在它之前画完 RT
            cam.enabled = true;
            SuperSampleBlit blit = go.AddComponent<SuperSampleBlit>();
            blit.Source = _rt;

            _blitGo = go;
            _blitCam = cam;
            _blit = blit;

            // 相机可能是重建过的（Build 只调一次，但防御一下）：把 RT 绑给所有相机
            Bind(cams);
        }

        /// <summary>把缓冲绑到每台相机（每帧幂等调用；只有值变了才写，避免无谓的 RT 激活）。</summary>
        private void Bind(Camera[] cams)
        {
            if (_rt == null || cams == null) return;
            for (int i = 0; i < cams.Length; i++)
            {
                Camera cam = cams[i];
                if (cam == null || !cam.enabled) continue;
                if (cam.targetTexture != _rt) cam.targetTexture = _rt;
            }
            if (_blit != null && _blit.Source != _rt) _blit.Source = _rt;
        }

        /// <summary>
        /// 打一行 / 两行 `[Render]`：配置（屏幕 / 缓冲 / 倍率 / 分屏块数 / 每台相机的 rect）变了才打。
        /// 这是"实际渲染尺寸"的唯一权威读数 —— 真机日志里直接看这一行，不要靠猜。
        /// </summary>
        private void LogConfig(int sw, int sh, int bw, int bh, float scale, int panes, Camera[] cams, bool on)
        {
            // 先比整数快照：配置没变就直接返回（不拼字符串、不分配 —— 这是"关掉时零成本"的一部分）
            if (_logged && sw == _logScreenW && sh == _logScreenH && bw == _logBufferW && bh == _logBufferH
                && panes == _logPanes && on == _logOn)
            {
                return;
            }
            _logged = true;
            _logScreenW = sw;
            _logScreenH = sh;
            _logBufferW = bw;
            _logBufferH = bh;
            _logPanes = panes;
            _logOn = on;

            StringBuilder sb = _sb;
            sb.Length = 0;
            sb.Append("[Render] screen=").Append(sw).Append('x').Append(sh)
              .Append(" buffer=").Append(bw).Append('x').Append(bh)
              .Append(" scale=").Append(scale.ToString("0.00", CultureInfo.InvariantCulture))
              .Append(" supersample=").Append(on ? "on" : "off")
              .Append(" panes=").Append(panes);

            if (cams != null)
            {
                sb.Append('\n').Append("[Render] ");
                for (int i = 0; i < cams.Length; i++)
                {
                    Camera cam = cams[i];
                    if (cam == null) continue;
                    if (i > 0) sb.Append(" | ");
                    sb.Append("cam").Append(i).Append(cam.enabled ? "" : "(off)")
                      .Append(" rect=(")
                      .Append(cam.rect.x.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                      .Append(cam.rect.y.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                      .Append(cam.rect.width.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                      .Append(cam.rect.height.ToString("0.00", CultureInfo.InvariantCulture)).Append(')')
                      .Append(" target=");
                    if (cam.targetTexture != null)
                    {
                        sb.Append(cam.targetTexture.width).Append('x').Append(cam.targetTexture.height);
                    }
                    else
                    {
                        sb.Append("screen");
                    }
                }
                sb.Append(" blit=").Append(_blitCam != null ? "OnPostRender" : "-");
            }

            Debug.Log(sb.ToString());
        }
    }
}
