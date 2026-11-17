using System;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;
using PoseSnake.Presentation;
using PoseSnake.UI;

namespace PoseSnake.Boot
{
    /// <summary>
    /// M7 的主循环：由 <see cref="GameBootstrap"/> 挂在常驻宿主上，负责**装配**与**帧序**两件事。
    /// 玩法职责：
    ///   · **装配**（<see cref="Assemble"/>，由 GameBootstrap 在 AfterSceneLoad 里按序调一次）：世界 → 表现层 → UI → 输入/流程。
    ///     表现层 Build 之前先按 UiLayout.LogicalViewport（UiRoot 每帧用的同一份口径）喂一次 SetViewport；
    ///     不自己建 Camera / Canvas / EventSystem（presenter 与 UiRoot 各自会建），也不碰相机 rect / orthographicSize；
    ///   · **帧序**（Update，严格照 TECH_DESIGN 4.4 + PRESENTATION_NOTES 9.2 + UI_NOTES 6.2 的交集）：
    ///     realDt → dt → 逐槽位采样 → world.Tick → presenter.ConsumeEvents → presenter.RenderFrame → ui.Tick（每帧一次）；
    ///   · **域重载防护**（仅编辑器）：Update 入口把装配态与依赖**绑死**（<see cref="IsAssembled"/>）；
    ///     Play 期间改 .cs 触发域重载后，GameLoop 会只剩 `_built` 为真的空壳 —— 那种状态整帧不跑
    ///     （绝不逐处判空），并由 <see cref="GameBootstrap"/> 清掉上一轮运行时对象后重建一套装配；
    ///   · **生命周期**：OnDestroy / 退出时 presenter.Dispose()、ui.Dispose()、输入源 Dispose()、体感日志导出。
    /// 不做：不读界面键（归 UI）、不读方向键（归体感输入）、不消费 world.Events（归 presenter）、
    /// 不自己算视口 / 半径 / 名次。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameLoop : MonoBehaviour
    {
        /// <summary>真实帧间隔上限（TECH_DESIGN 4.1：切标签页回来不许瞬移）。</summary>
        public const float MaxRealDt = 0.05f;

        /// <summary>fps 估算的平滑时间常数（秒）：越大越稳，越小越跟手。</summary>
        private const float FpsSmoothSec = 0.5f;

        private GameWorld _world;
        private ArenaPresenter _presenter;
        private UiRoot _ui;
        private BootFlow _flow;

        /// <summary>
        /// 真机 1 Hz 诊断心跳（`[Diag]` 一行；只读，不影响任何状态）。
        /// 不能是 readonly：编辑器域重载后 MonoBehaviour 只还原**序列化字段**，这个普通字段可能是 null，
        /// <see cref="Build"/> 里要能重新 new 一个（否则重建后的第一帧就 NRE）。
        /// </summary>
        private BootDiag _diag = new BootDiag();

        private float _lastUnscaledTime;
        private float _fps = float.NaN;
        private bool _fpsValid;
        private bool _built;
        private bool _disposed;

#if UNITY_EDITOR
        /// <summary>半初始化状态下的重试节流（秒；只在编辑器里存在，真机没有域重载也就没有这段）。</summary>
        private float _retryAssemblySec;
#endif

        /// <summary>当前真人数量（1 / 2，标题页可切）。</summary>
        public int PlayerCount
        {
            get { return _flow != null ? _flow.PlayerCount : 1; }
        }

        /// <summary>世界（调试 / 外部验收用；Boot 之外不要拿它改状态）。</summary>
        public GameWorld World
        {
            get { return _world; }
        }

        /// <summary>当前平滑后的 fps 估算（NaN = 还没有效帧 → 日志 fps 列导出 null）。</summary>
        public float Fps
        {
            get { return _fps; }
        }

        /// <summary>
        /// 装配是否**完整**：`_built` 与四个依赖必须同时在。
        /// 为什么不能只看 `_built`：编辑器里 Play 期间改 .cs 会触发域重载，Unity 只还原序列化字段，
        /// 驻留的 GameLoop 会留下 `_built`（真）、`_ui`/`_flow`/`_presenter`/`_world`（空）的**半初始化**状态 ——
        /// 那正是 `Update` 里 `_ui.Paused` 每帧 NullReferenceException 的来源（真机没有域重载，不受影响）。
        /// 编辑器重装路径（<see cref="GameBootstrap"/>）也读这个属性决定要不要重建。
        /// </summary>
        public bool IsAssembled
        {
            get { return _built && _ui != null && _flow != null && _presenter != null && _world != null; }
        }

        private void Awake()
        {
            // 只记时间起点；真正的装配由 GameBootstrap 在 AfterSceneLoad 里显式调 Assemble()，
            // 这样"世界 → 表现层 → UI → 输入"的顺序在入口文件里一眼可见，Awake 里不藏半截逻辑。
            _lastUnscaledTime = Time.unscaledTime;
        }

        // ------------------------------------------------------------------
        // 装配（一次性，由 GameBootstrap 调）
        // ------------------------------------------------------------------

        /// <summary>
        /// 按序装配整套游戏：世界（M2）→ 表现层（M5）→ UI（M6）→ 输入与流程（M4 + M7）。
        /// 幂等：装配完整时重复调用不会重建；**半初始化**（编辑器域重载后 `_built` 还是 true、依赖已被清空）
        /// 时按未装配处理，重建一套（重建前由 GameBootstrap 先清掉上一轮残留的运行时根节点）。
        /// 装配失败时自己 Dispose，Update 保持空转。
        /// </summary>
        public void Assemble()
        {
            if (_disposed) return;
            if (IsAssembled) return;   // 已经装好，不重建
            _built = false;            // 半初始化当未装配处理
            Build();
        }

        private void Build()
        {
            try
            {
                // 域重载后重建：Awake 不会再跑，字段初始化也只还原序列化字段，所以时间 / fps / 诊断
                // 这几个普通字段都在这里重新落一次。否则重建后的第一帧 realDt 会按"上次 Update 到现在"算。
                _lastUnscaledTime = Time.unscaledTime;
                _fps = float.NaN;
                _fpsValid = false;
                if (_diag == null) _diag = new BootDiag();

                // ---- 1) 世界（M2）：构造完就是 Ready，等 Boot 调 Start ----
                _world = new GameWorld(1);
                Debug.Log("[Boot] 世界已建：8 条蛇 · 世界 " + GameConfig.World.Width + "×" + GameConfig.World.Height
                    + " · 模式 " + GameConfig.Round.Mode + " · 时长 " + GameConfig.Round.DurationSec + "s");

                // ---- 2) 表现层（M5）：SetViewport 必须在 Build 之前，且只用 UiLayout 这一份口径 ----
                _presenter = new ArenaPresenter(_world);
                float logicalW;
                float logicalH;
                UiLayout.LogicalViewport(Screen.width, Screen.height, out logicalW, out logicalH);
                _presenter.SetViewport(logicalW, logicalH);
                _presenter.Build(null, UiKit.MainFont);   // 相机 / 网格 / 粒子 / 飘字都由它自建
                _presenter.OnRoundRestart();              // 相机立刻贴合、清特效
                Debug.Log("[Boot] 表现层已建：逻辑视口 " + logicalW + "×" + logicalH
                    + "（设备 " + Screen.width + "×" + Screen.height + "）· panes=" + _presenter.Panes
                    + " · 烘焙素材=" + (ArenaArt.HasSource ? "有" : "无（纯程序化）"));

                // ---- 3) UI（M6）：必须在 presenter.Build 之后（它每帧要回喂 presenter 视口 / 相机视框）----
                _ui = UiRoot.Create(1);   // Canvas / CanvasScaler / EventSystem 由它自建

                // ---- 4) 输入 + 启动流程（M4 + 本模块）：SDK 句柄推迟到「开始游戏」才申请（标题页不开摄像头）----
                _flow = new BootFlow(_world, _presenter, _ui, 1);
                _ui.StartRequested += _flow.RequestStart;
                _ui.KeyboardRequested += _flow.RequestKeyboard;
                _ui.CancelBootRequested += _flow.RequestCancel;
                _ui.RetryBootRequested += _flow.RequestRetry;
                _ui.RestartRequested += _flow.RequestRestart;
                _ui.SkipStageRequested += _flow.RequestSkip;
                _ui.PlayerCountChosen += _flow.RequestPlayerCount;

                // 重建（编辑器域重载）后把编辑器自测计时一起归零：否则"自动开局 / 自动截图"会按上一轮
                // 的残留计数立刻触发，重建出来的会话一进来就跳过标题页。
                _devIdleSec = 0f;
                _devReadySec = 0f;
                _devPlaySec = 0f;
                _devResultSec = 0f;
                _devResultStage = 0;
                _devShotDone = false;

                _built = true;
                Debug.Log("[Boot] 装配完成：空场景点 Play 即可玩（标题 → 开局 → 结算）");
            }
            catch (Exception e)
            {
                Debug.LogError("[Boot] 装配失败：" + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
                Dispose();
            }
        }

        // ------------------------------------------------------------------
        // 每帧（帧序就是契约，不得重排）
        // ------------------------------------------------------------------

        private void Update()
        {
            if (_disposed) return;

            // ---- 0) 装配态与依赖绑死（域重载防护）----
            // 编辑器里 Play 期间改 .cs → 域重载：Unity 只还原序列化字段，驻留的 GameLoop 会变成
            // `_built` 还是 true、`_ui`/`_flow`/`_presenter`/`_world` 全被清空的**半初始化**对象，
            // 于是下面每一处 `_ui.xxx` / `_flow.xxx` 都是 NRE（原来每帧刷一条 NullReferenceException）。
            // 这里不是"在出错那一行加空判断"：装配态与依赖在这里**绑死**——四个依赖必须同时在（IsAssembled），
            // 缺一个就整体落回未装配、整帧什么都不碰，并让 GameBootstrap 在编辑器里重建一套完整装配。
            // 真机没有域重载，这条路等价于原来的 `!_built` 早退（零行为差异）。
            if (!IsAssembled)
            {
                _built = false;
#if UNITY_EDITOR
                EditorRetryAssembly();
#endif
                return;
            }

            // ---- 1) realDt：真实帧间隔，钳在 [0, 0.05]（切标签页回来不许瞬移）----
            float now = Time.unscaledTime;
            float realDt = now - _lastUnscaledTime;
            _lastUnscaledTime = now;
            if (!(realDt >= 0f)) realDt = 0f;        // NaN / 负值兜底
            if (realDt > MaxRealDt) realDt = MaxRealDt;

            // ---- 2) dt：暂停时归零；顿帧（Fx.TimeScale）只缩物理（HANDOFF §4-11）----
            bool paused = _ui.Paused;
            float dt = paused ? 0f : realDt * _presenter.Fx.TimeScale;

            UpdateFps(realDt);

            // ---- 3) 上一帧 ui.Tick 末尾抛出的界面事件（延迟一帧落地，避免在 ui.Tick 里重入 presenter）----
            // 编辑器自测：把回合缩短到 12 秒，便于快速走到结算页验证（打包后不生效）
            if (Application.isEditor && RoundClock.DevDurationSec <= 0f) RoundClock.DevDurationSec = 12f;
            _flow.ProcessRequests();

            // 编辑器自测：自动切到 N 人分屏（DevPanes=1 不干预，打包后不生效）。
            // 用途：没有真人举手也能验收「panes=2 左右分屏 + 超采样」这条最容易翻车的路径
            // （相机 rect 各占半屏、两台相机共用一张 RT、一次整屏 blit）。
            if (Application.isEditor && DevPanes > 1 && _flow.PlayerCount != DevPanes && _flow.Phase == HudPhase.Idle)
            {
                Debug.Log("[Boot] 编辑器自动切分屏：panes=" + DevPanes);
                _flow.RequestPlayerCount(DevPanes);
            }

            // 编辑器自测：没有遥控器也能自动开局（运行时判断 Application.isEditor，打包后不会触发）。
            // 用运行时判断而不是 #if：离线编译关（不定义 UNITY_EDITOR）也能检查这段代码。
            if (Application.isEditor && DevAutoStartSec > 0f && _flow.Phase == HudPhase.Idle)
            {
                _devIdleSec += realDt;
                if (_devIdleSec >= DevAutoStartSec)
                {
                    _devIdleSec = 0f;
                    Debug.Log("[Boot] 编辑器自动开局（DevAutoStartSec=" + DevAutoStartSec + "）");
                    _flow.RequestStart();
                }
            }

            // 编辑器自测：没有真人可举手，进入"等举手"后 3 秒直接跳过（仅编辑器）。
            if (Application.isEditor && _flow.Phase == HudPhase.CameraReady)
            {
                _devReadySec += realDt;
                if (_devReadySec >= 3f)
                {
                    _devReadySec = 0f;
                    Debug.Log("[Boot] 编辑器跳过举手，直接开局");
                    _flow.RequestSkip();
                }
            }
            // ---- 4) 逐槽位采样姿态（realDt；暂停时照样采样，输入层不是世界时间）----
            _flow.SampleInputs(realDt);

            // ---- 5) 启动六步 / 待举手 → 开局（可能在这一帧 world.Start()，所以必须在 Tick 之前）----
            _flow.TickBoot(realDt, paused);

            // ---- 6) 世界 ----
            // 暂停时不调 world.Tick，这是 TECH_DESIGN §4.5 与 WORLD_NOTES §3.4 的硬口径：
            // Tick 的第 4.1 步就是 roundLeft -= realDt，只要调了它，"真实时间喂给世界"就等于暂停时倒计时继续走，
            // 与 GDD「暂停时倒计时冻结」直接冲突。UI_NOTES §6.2 的示例代码写的是「暂停时世界照喂 realDt、dt=0」，
            // 那份示例会破坏暂停语义（世界层没有 paused 参数），所以这里按 TECH_DESIGN §4.5 执行：暂停 = 整帧不 Tick。
            // 相应地 presenter.ConsumeEvents() 也不调：事件表要到下一次 Tick 才清空，
            // 暂停期间反复消费同一批事件会重复爆粒子 / 重复飘字。
            if (!paused)
            {
                _world.Tick(realDt, dt, _flow.Signals);

                // 本帧事件必须在 Tick 之后、下一次 Tick 之前消费完（ConsumeEvents 只读 world.Events）
                _presenter.ConsumeEvents();

                // 结算：world.IsFinished && presenter.RoundOver（RoundOver 是这一帧刚被消费到的）
                _flow.TickResult();
            }

            // ---- 7) 体感日志：每槽位独立子目录，heading / fps 都填真值 ----
            _flow.SampleLogs(_fps);

            // ---- 8) 画面：内部是 fx.Update(realDt) → 相机跟随(realDt) → 重画整张 Mesh → 上传 ----
            _presenter.RenderFrame(realDt, dt);

            // ---- 8b) 真机诊断心跳：1 Hz 一行 `[Diag]`（累加 realDt 触发，绝不每帧打）----
            // 放在 RenderFrame 之后：读到的相机 transform.position 是本帧跟完之后的实际值。
            _diag.Tick(realDt, _flow, _world, _presenter, _fps);

            // ---- 8c) 相机实时画面：只在 SDK 纹理引用变化时注入镜像框（不每帧 set、不 ReadPixels）----
            // 必须在 ui.Tick 之前：同一帧里先把画面挂上，再让 HUD 画骨架 / 占位。
            _flow.TickCamera(realDt);

            // ---- 9) UI：每帧只调一次（内部顺序：视口同步 → 快照 → HUD → 暂停层 → 设置 → 结算对齐 → 界面键）----
            _ui.Tick(realDt, _world, _flow.Poses, _flow.Phase, _presenter);
            // 结算页连拍三张：0.5s / 5s / 10s，能看出蛇从地平线长出来、镜头抬升
            if (Application.isEditor && _flow.Phase == HudPhase.Finished)
            {
                _devResultSec += realDt;
                if (_devResultStage < 3)
                {
                    float[] at = { 0.5f, 5f, 10f };
                    if (_devResultSec >= at[_devResultStage])
                    {
                        CaptureDevShot("result" + _devResultStage);
                        _devResultStage++;
                    }
                }
            }
            // 编辑器自测截图（运行时判断，非 #if：让离线编译关也能检查这段）：进局 4 秒后把相机渲成 1920x1080 存盘，供自动验收（不依赖 MCP）
            if (Application.isEditor && !_devShotDone && _flow.Phase == HudPhase.Playing)
            {
                _devPlaySec += realDt;
                if (_devPlaySec >= DevShotDelaySec)
                {
                    _devShotDone = true;
                    CaptureDevShot("arena");
                }
            }
        }

        /// <summary>fps 估算：瞬时 1/realDt，按 realDt/0.5s 的一阶低通平滑（帧率无关）。</summary>
        private void UpdateFps(float realDt)
        {
            if (realDt <= 0f) return;
            float instant = 1f / realDt;
            if (!_fpsValid)
            {
                _fps = instant;
                _fpsValid = true;
                return;
            }
            float alpha = realDt / FpsSmoothSec;
            if (alpha > 1f) alpha = 1f;
            _fps += (instant - _fps) * alpha;
        }

#if UNITY_EDITOR
        /// <summary>
        /// 半初始化（只剩 MonoBehaviour 壳、依赖被域重载清空）时：每秒最多一次 —— 打**一行**诊断并请
        /// <see cref="GameBootstrap"/> 重建一套装配。
        /// 为什么不是每帧：旧行为是 `_ui.Paused` 每帧抛一条 NullReferenceException（60+ 条/秒），
        /// 日志被刷满、真正的原因反而看不见；这里收敛成 1 Hz 一行，并且只说清楚缺了哪几个依赖。
        /// 真机没有域重载，整段不参与编译（打包产物里连字段都不存在）。
        /// </summary>
        private void EditorRetryAssembly()
        {
            if (!Application.isEditor) return;   // 双保险：非编辑器运行时永远不会走到这里
            _retryAssemblySec += Time.unscaledDeltaTime;
            if (_retryAssemblySec < 1f) return;
            _retryAssemblySec = 0f;
            Debug.LogWarning("[Boot] GameLoop 半初始化（域重载后依赖丢失）：ui="
                + (_ui != null ? "有" : "空") + " flow=" + (_flow != null ? "有" : "空")
                + " presenter=" + (_presenter != null ? "有" : "空") + " world=" + (_world != null ? "有" : "空")
                + " → 请求 GameBootstrap 重新装配（本帧不跑；最多 1 行/秒）");
            GameBootstrap.EditorRebuildIfNeeded();
        }
#endif

        // ------------------------------------------------------------------
        // 生命周期
        // ------------------------------------------------------------------

        private void OnApplicationQuit()
        {
            // 退出前把两个槽位的体感日志各自导出到 …/pose-log/slotN（幂等，失败只记 warning）
            if (_flow != null) _flow.ExportLogs();
        }

        private void OnDestroy()
        {
            Dispose();
        }

        /// <summary>释放顺序：停输入（归还 SDK 句柄）→ UI → 表现层；全部幂等。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _built = false;

            UnwireEvents();

            if (_flow != null)
            {
                try
                {
                    _flow.Dispose();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Boot] 释放输入 / 流程失败：" + e.GetType().Name + ": " + e.Message);
                }
                _flow = null;
            }

            if (_ui != null)
            {
                try
                {
                    _ui.Dispose();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Boot] 释放 UI 失败：" + e.GetType().Name + ": " + e.Message);
                }
                _ui = null;
            }

            if (_presenter != null)
            {
                try
                {
                    _presenter.Dispose();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Boot] 释放表现层失败：" + e.GetType().Name + ": " + e.Message);
                }
                _presenter = null;
            }

            _world = null;
            Debug.Log("[Boot] 已释放：输入源 / UI / 表现层");
        }

        private void UnwireEvents()
        {
            if (_ui == null || _flow == null) return;
            try
            {
                _ui.StartRequested -= _flow.RequestStart;
                _ui.KeyboardRequested -= _flow.RequestKeyboard;
                _ui.CancelBootRequested -= _flow.RequestCancel;
                _ui.RetryBootRequested -= _flow.RequestRetry;
                _ui.RestartRequested -= _flow.RequestRestart;
                _ui.SkipStageRequested -= _flow.RequestSkip;
                _ui.PlayerCountChosen -= _flow.RequestPlayerCount;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Boot] 解绑 UI 事件失败：" + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>编辑器 Play 时，标题页停留这么久后自动开局（0 = 关）。只用于本地视觉/逻辑验收。</summary>
        private const float DevAutoStartSec = 1.5f;
        private float _devIdleSec;

        /// <summary>
        /// 编辑器 Play 时自动切到 N 人分屏（1 = 关，默认）。只用于验收分屏渲染路径：
        /// 真人举手在编辑器里拿不到，没有这个开关就没法在编辑器里看到 panes=2 的画面。
        /// 用 static 字段而不是 const：const 1 会让下面的 `DevPanes &gt; 1 &amp;&amp; …` 被判成
        /// "无法访问的表达式"（CS0429 是 warning，离线编译关要求 0 warning）。
        /// </summary>
        private static int DevPanes = 1;
        /// <summary>编辑器自测截图：进局后这么久自动把相机渲成 1920×1080 PNG 存盘（不经过 MCP，Play 模式主线程占满也能用）。</summary>
        private const float DevShotDelaySec = 4f;
        private float _devPlaySec;
        private float _devReadySec;
        private bool _devShotDone;
        private float _devResultSec;
        private int _devResultStage;
        /// <summary>把 pane 0 相机渲到 1920×1080 RenderTexture 并存 PNG（仅本地验收用）。</summary>
        private void CaptureDevShot(string tag)
        {
            try
            {
                Camera cam = _presenter != null ? _presenter.CameraRig.CameraAt(0) : null;
                if (cam == null) { Debug.LogWarning("[DevShot] 没有相机，跳过"); return; }
                RenderTexture rt = new RenderTexture(1920, 1080, 0, RenderTextureFormat.ARGB32);
                RenderTexture prev = cam.targetTexture;
                cam.targetTexture = rt;
                cam.Render();
                cam.targetTexture = prev;
                RenderTexture.active = rt;
                Texture2D tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0f, 0f, 1920f, 1080f), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                byte[] png = tex.EncodeToPNG();
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                string dir = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "art-bake/dev");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, tag + ".png");
                System.IO.File.WriteAllBytes(path, png);
                Debug.Log("[DevShot] 已保存 " + path + " (" + png.Length + " bytes)");
                // 同时打印每条蛇的皮肤与是否在视野内，用来确认 NPC 换肤真的生效
                Rect view = _presenter.CameraRig.ViewRectWorld(0);
                for (int i = 0; i < _world.Snakes.Count; i++)
                {
                    ISnake s = _world.Snakes[i];
                    Vector2 wp = SimSpace.ToWorld(s.Head);
                    Debug.Log("[DevShot] snake" + s.Id + " skin=" + (s.SkinId == null ? "-" : s.SkinId)
                        + " player=" + s.IsPlayer + " alive=" + s.Alive + " len=" + s.Length
                        + " inView=" + view.Contains(wp) + " head=(" + s.Head.x.ToString("F0") + "," + s.Head.y.ToString("F0") + ")");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[DevShot] 失败：" + e.GetType().Name + ": " + e.Message);
            }
        }
        /// <summary>真机调试角标开关：默认关（会压住左下角小地图）；排查相机时改成 true 重新打包。</summary>
        private static bool ShowCameraDebug = false;
        // ---- 真机调试角标（仅 Development Build）：把"相机看到的世界矩形"和"蛇在哪"同时打在屏幕上。
        // 用 IMGUI 画，与 UI 框架无关；正式包（非 Development）不编译这段逻辑。
        private void OnGUI()
        {
            if (!ShowCameraDebug) return;   // 放在 #if 外：否则非 Development 编译下字段会被判"从未使用"
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if (_presenter == null || _world == null) return;
            float vw = Screen.width, vh = Screen.height;
            GUI.Label(new Rect(12f, vh - 96f, vw - 24f, 84f),
                "[DBG] cam=" + _presenter.CameraRig.CenterSim(0).ToString("F1")
                + "  head=" + _world.Player1.Head.ToString("F1")
                + "\nview=" + _presenter.CameraRig.ViewRectWorld(0).ToString("F0")
                + "\nscreen=" + vw + "x" + vh,
                new GUIStyle(GUI.skin.label) { fontSize = 26, normal = { textColor = Color.white } });
#endif
        }
    }
}
