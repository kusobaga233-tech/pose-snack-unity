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

        /// <summary>
        /// 帧预算采样 + 自适应降档（30 → 60 帧改造，见 <see cref="PerfGovernor"/>）。
        /// 与 <see cref="_diag"/> 同理不能是 readonly：编辑器域重载后普通字段可能是 null，Build 里要能重新 new。
        /// </summary>
        private PerfGovernor _perf = new PerfGovernor();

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

                // 帧预算采样器同理：域重载后重建，并把上一轮的坏窗口 / 连击计数清掉（档位保留，见 PerfGovernor.Reset）。
                if (_perf == null) _perf = new PerfGovernor();
                _perf.Reset();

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
#if UNITY_EDITOR
                _devReadySec = 0f;
#endif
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
            float evidenceDt = realDt;
            if (realDt > MaxRealDt) realDt = MaxRealDt;

            // ---- 2) dt：暂停时归零；顿帧（Fx.TimeScale）只缩物理（HANDOFF §4-11）----
            bool paused = _ui.Paused;
            float dt = paused ? 0f : realDt * _presenter.Fx.TimeScale;

            UpdateFps(realDt);

            // ---- 2b) 帧预算采样（30 → 60 帧改造）----
            // 用 Time.unscaledDeltaTime 而不是上面钳过的 realDt：MaxRealDt 会把 > 50ms 的尖峰压平，
            // 而 p95 / 最大帧时间正是要看这些尖峰。局内 + 未暂停才喂样本（标题 / 准备 / 暂停 / 结算
            // 的帧成本不代表局内预算），离开局内时把已攒的窗口落一次日志。
            float perfDtMs = Time.unscaledDeltaTime * 1000f;
            bool perfPlaying = !paused && _flow.Phase == HudPhase.Playing;
            long perfT0 = PerfGovernor.NowTicks();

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

#if UNITY_EDITOR
            // 只有显式 marker 的编辑器自测才跳过举手。
            if (System.IO.File.Exists("Temp/dev-skip-ready.on") && _flow.State == BootState.Ready)
            {
                _devReadySec += realDt;
                if (_devReadySec >= 3f)
                {
                    _devReadySec = 0f;
                    Debug.Log("[Boot] 编辑器显式跳过举手，进入手动选角");
                    _flow.RequestSkip();
                }
            }
#endif
            // ---- 4) 先验相机画面，再用同次取样做姿态输入与准备判定 ----
            _flow.TickCamera(evidenceDt);
            _flow.SampleInputs(realDt, evidenceDt);

            // ---- 5) 启动六步 / 待举手 → 开局（可能在这一帧 world.Start()，所以必须在 Tick 之前）----
            _flow.TickBoot(realDt, paused);
            long perfT1 = PerfGovernor.NowTicks();   // Flow 段（界面事件 / 采样 / 流程）到此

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
            long perfT2 = PerfGovernor.NowTicks();   // World 段（物理 / 碰撞 / 事件消费）到此
            _flow.SampleLogs(_fps);

            // ---- 8) 画面：内部是 fx.Update(realDt) → 相机跟随(realDt) → 重画整张 Mesh → 上传 ----
            _presenter.RenderFrame(realDt, dt);
            long perfT3 = PerfGovernor.NowTicks();   // Render 段（含 DrawSnakes / 网格上传）到此

            // ---- 8b) 真机诊断心跳：1 Hz 一行 `[Diag]`（累加 realDt 触发，绝不每帧打）----
            // 放在 RenderFrame 之后：读到的相机 transform.position 是本帧跟完之后的实际值。
            _diag.Tick(realDt, _flow, _world, _presenter, _fps);

            // ---- 9) UI：每帧只调一次（内部顺序：视口同步 → 快照 → HUD → 暂停层 → 设置 → 结算对齐 → 界面键）----
            _ui.Tick(realDt, _world, _flow.Poses, _flow.Phase, _presenter);
            long perfT4 = PerfGovernor.NowTicks();   // UI 段（Canvas 重建也在这一段）到此

            // ---- 9b) 帧预算：喂一次样本（每 10s 一行 `[Perf] 窗口`，掉帧时自适应降档）----
            _perf.Tick(perfDtMs, perfPlaying, PlayerCount, perfT0, perfT1, perfT2, perfT3, perfT4);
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
#if UNITY_EDITOR
        private float _devReadySec;
#endif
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
        /// <summary>真机调试角标开关：默认关（打开会压住左下角的按键条 / 性能面板 —— 小地图已整块隐藏）；排查相机时改成 true 重新打包。</summary>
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

        // ------------------------------------------------------------------
        // 帧预算采样 + 自适应降档（30 → 60 帧改造）
        // ------------------------------------------------------------------

        /// <summary>
        /// 帧预算采样器：**量真实帧预算**（不猜）+ **按人数分口径自适应降档**（不一刀切降画质）。
        /// 口径（数值全在 <see cref="PresConst.Perf"/>）：
        ///   · 每帧记一次真实帧时间（<c>Time.unscaledDeltaTime</c>，不经过 MaxRealDt 钳制）与四段 Stopwatch 耗时：
        ///       Flow = 界面事件 + 采样 + 启动流程 / World = 物理 + 碰撞 + 事件消费（world.Tick）/
        ///       Render = 重建整张 Mesh + 上传（含 DrawSnakes）/ UI = Canvas + HUD（ui.Tick）；
        ///   · **两套阈值，按当前人数选一套**：
        ///       1P = 18 / 13ms（p95 口径，追 60 帧，原口径不变）；2P = 33 / 26ms（**平均**口径，30fps 底线）；
        ///   · 滚动窗口 = 最近 120 帧（60fps 下 2 秒）。1P 的 p95 用"窗口内超过阈值的帧数"等价判定，O(1) 维护、每帧零分配：
        ///       p95 &gt; 18ms ⇔ 窗口里 &gt; 18ms 的帧超过 6 帧（5%）；
        ///       p95 &lt; 13ms ⇔ 窗口里 &gt; 13ms 的帧不超过 6 帧；
        ///   · 2P 读窗口**平均**帧时间（同一窗口的累加和，O(1)）：真机帧时间被 vsync 量化成 16.67/33.33/50ms，
        ///     实测 p95 长期钉在 33.33（`帧时间 20.16/33.33/50.00`），p95 分不出"平均 20ms（50fps）"与"真 30fps"，
        ///     所以 2P 的 33 / 26ms 比的是平均 —— 19~20ms 的实测因此既不降档、还能从 L2 回升到 L0；
        ///   · 连续 30 帧超**本档降档阈值** → 降一级；连续 120 帧低于**本档回升阈值** → 升一级；
        ///     18 / 13（2P 33 / 26）之间是回差，切档后静默 30 帧 —— 不会在阈值上反复横跳；
        ///   · 为什么 2P 放宽：双人真机 19.4~20.8ms（≈30~50fps），CPU 四段合计只有 6.6ms，剩下 ~13ms 是
        ///     GPU / Present（填充率），降档帮不上忙；用户口径「双人 30~60 帧即可」，所以 2P 只在 &lt;30fps 时降档；
        ///   · 只在「局内 + 未暂停」喂样本：标题 / 准备 / 暂停 / 结算的帧成本不代表局内预算；
        ///     离开局内时把已攒的部分窗口落一次日志（回合只有 12s（编辑器自测口径），10s 窗口可能等不到）；
        ///   · 每 10s（或离开局内时）打一行 `[Perf] 窗口 …`：帧时间 平均/p95/最大 + 四段平均 + Render 最大 + 档位
        ///     + 本档阈值（真机 logcat 上的对照数据源）。
        /// 降档只改 <see cref="PresConst.RenderQuality"/> 的静态字段：渲染热路径零分支、零分配
        /// （取用点见 Renderer.DrawSnakeInkPass / DrawGlowCap / DrawSnakeRibbon）。
        /// </summary>
        private sealed class PerfGovernor
        {
            /// <summary>滚动判定窗口（帧）：与 PresConst.Perf.WindowFrames 同值，这里取成 const 才能开数组。</summary>
            private const int RollFrames = PresConst.Perf.WindowFrames;

            /// <summary>10s 统计窗口的帧时间环形缓冲（4096 帧 = 400fps × 10s 的上限，超出只保留最近 4096 帧）。</summary>
            private const int LogFrames = 4096;

            /// <summary>最近 RollFrames 帧的帧时间（环形；只用于阈值计数 + 切档时算一次 p95）。</summary>
            private readonly float[] _roll = new float[RollFrames];

            /// <summary>切档日志里的 p95（复制 + 排序用；只在切档时碰，不在每帧路径上）。</summary>
            private readonly float[] _rollSort = new float[RollFrames];

            /// <summary>窗口日志的帧时间环形缓冲 + 排序副本。</summary>
            private readonly float[] _log = new float[LogFrames];
            private readonly float[] _sort = new float[LogFrames];

            private int _rollHead;
            private int _rollCount;

            // 1P 的 p95 等价计数：窗口内超过 18ms / 13ms 的帧数（判定退化成两次整数比较）。
            private int _aboveBad;
            private int _aboveGood;

            // 2P 判定读窗口**平均**帧时间（原因见 PresConst.Perf.BadP95Ms2P 的注释：真机帧时间被 vsync
            // 量化成 16.67 / 33.33 / 50ms，2P 的 p95 长期钉在 33.33，分不出"平均 20ms（50fps）"与"真 30fps"）。
            // 只维护滚动和：进一个加一个、出一个减一个，O(1) 且切人数不用清窗口。
            private double _rollSum;

            private int _logHead;
            private int _logCount;
            private int _logFrameCount;
            private float _logSec;
            private float _frameSum;
            private float _flowSum;
            private float _worldSum;
            private float _renderSum;
            private float _uiSum;
            private float _renderMax;
            private int _badRun;
            private int _goodRun;
            private int _cooldown;
            private int _level;
            private bool _wasPlaying;
            private bool _minLevelLogged;

            /// <summary>单调高精度时间戳（Stopwatch 与 Time.timeScale 无关，等价于真实时间）。</summary>
            public static long NowTicks()
            {
                return System.Diagnostics.Stopwatch.GetTimestamp();
            }

            /// <summary>两个时间戳之间的毫秒数。</summary>
            private static float Ms(long t0, long t1)
            {
                return (float)((t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }

            /// <summary>固定两位小数（不依赖当前区域设置，日志里永远是 12.34 而不是 12,34）。</summary>
            private static string F(float v)
            {
                return v.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            }

            /// <summary>整数毫秒（阈值文案用：2P 写 33 / 26，不写 33.00）。同样不依赖区域设置。</summary>
            private static string F0(float v)
            {
                return v.ToString("F0", System.Globalization.CultureInfo.InvariantCulture);
            }

            /// <summary>清空所有窗口与连击计数；**档位保留**（上一轮已经降下去就继续用，不必每局重新掉帧一遍）。</summary>
            public void Reset()
            {
                _rollHead = 0;
                _rollCount = 0;
                _aboveBad = 0;
                _aboveGood = 0;
                _rollSum = 0.0;
                _badRun = 0;
                _goodRun = 0;
                _cooldown = 0;
                _wasPlaying = false;
                _minLevelLogged = false;
                _level = PresConst.RenderQuality.Level;
                ResetWindow();
            }

            /// <summary>每帧一次（局内 + 未暂停）。四个时间戳来自 GameLoop.Update 的分段边界。</summary>
            public void Tick(float dtMs, bool playing, int players, long t0, long t1, long t2, long t3, long t4)
            {
                if (!(dtMs > 0f)) return;   // NaN / 0 兜底

                if (!playing)
                {
                    // 离开局内：把已攒的部分窗口落一次日志（否则 12s 的回合可能永远等不到 10s 的整窗口）
                    if (_wasPlaying)
                    {
                        _wasPlaying = false;
                        Flush(players, true);
                    }
                    return;
                }
                _wasPlaying = true;

                // ---- 1) 滚动窗口（最近 120 帧）：1P 维护"超过阈值的帧数"（等价 p95），2P 维护窗口和（平均） ----
                float old = _roll[_rollHead];
                if (_rollCount >= RollFrames)
                {
                    if (old > PresConst.Perf.BadP95Ms) _aboveBad--;
                    if (old > PresConst.Perf.GoodP95Ms) _aboveGood--;
                    _rollSum -= old;
                }
                else
                {
                    _rollCount++;
                }
                _roll[_rollHead] = dtMs;
                if (dtMs > PresConst.Perf.BadP95Ms) _aboveBad++;
                if (dtMs > PresConst.Perf.GoodP95Ms) _aboveGood++;
                _rollSum += dtMs;
                _rollHead++;
                if (_rollHead >= RollFrames) _rollHead = 0;

                // ---- 2) 10s 窗口统计（帧时间 + 四段耗时；只做加法与比较）----
                _log[_logHead] = dtMs;
                _logHead++;
                if (_logHead >= LogFrames) _logHead = 0;
                if (_logCount < LogFrames) _logCount++;
                _logFrameCount++;
                _logSec += dtMs * 0.001f;
                _frameSum += dtMs;
                float flowMs = Ms(t0, t1);
                float worldMs = Ms(t1, t2);
                float renderMs = Ms(t2, t3);
                float uiMs = Ms(t3, t4);
                _flowSum += flowMs;
                _worldSum += worldMs;
                _renderSum += renderMs;
                _uiSum += uiMs;
                if (renderMs > _renderMax) _renderMax = renderMs;

                // ---- 3) 降档判定（窗口不满不判）----
                if (_rollCount >= RollFrames)
                {
                    if (_cooldown > 0)
                    {
                        _cooldown--;
                        _badRun = 0;
                        _goodRun = 0;
                    }
                    else
                    {
                        // 判定口径按人数分：
                        //   1P = p95 等价计数（18 / 13ms，追 60 帧，原口径不变）；
                        //   2P = 窗口**平均**帧时间（33 / 26ms，30fps 底线）。为什么不用 p95：真机帧时间被
                        //   vsync 量化成 16.67 / 33.33 / 50ms，2P 的 p95 长期钉在 33.33（约 20% 的帧掉一档），
                        //   "平均 20ms 的 50fps 正常态"和"真 30fps"读出来是同一个 p95；平均才分得开，而且
                        //   用户口径的 19.4~20.8ms 本身就是平均。
                        int quota = RollFrames / 20;   // 120 / 20 = 6 ≈ 5%
                        bool bad;
                        bool good;
                        if (players >= 2)
                        {
                            float avgMs = RollAvg();
                            bad = avgMs > PresConst.Perf.BadP95Ms2P;
                            good = avgMs < PresConst.Perf.GoodP95Ms2P;
                        }
                        else
                        {
                            bad = _aboveBad > quota;
                            good = _aboveGood <= quota;
                        }
                        if (bad)
                        {
                            _badRun++;
                            _goodRun = 0;
                            if (_badRun >= PresConst.Perf.BadFramesToDegrade)
                            {
                                _badRun = 0;
                                Degrade(players);
                            }
                        }
                        else if (good)
                        {
                            _goodRun++;
                            _badRun = 0;
                            if (_goodRun >= PresConst.Perf.GoodFramesToUpgrade)
                            {
                                _goodRun = 0;
                                Upgrade(players);
                            }
                        }
                        else
                        {
                            _badRun = 0;
                            _goodRun = 0;
                        }
                    }
                }

                if (_logSec >= PresConst.Perf.WindowLogSec) Flush(players, false);
            }

            /// <summary>降一级（L0 → L1 → L2）；已经在最低档就只提示一次，不刷屏。</summary>
            private void Degrade(int players)
            {
                int next = _level + 1;
                if (next > PresConst.RenderQuality.MaxLevel)
                {
                    if (!_minLevelLogged)
                    {
                        _minLevelLogged = true;
                        Debug.Log("[Perf] 已在最低档 " + PresConst.RenderQuality.LevelName + "，不再降级（"
                            + MetricText(players) + " " + F(JudgeMs(players)) + "ms）");
                    }
                    return;
                }
                PresConst.RenderQuality.SetLevel(next);
                _level = next;
                _cooldown = PresConst.Perf.SwitchCooldownFrames;
                Debug.Log("[Perf] 降级 L" + next + "（" + DegradeHint(next) + "）· " + MetricText(players) + " "
                    + F(JudgeMs(players)) + "ms > 阈值 " + F0(BadMs(players)) + "ms 连续 "
                    + PresConst.Perf.BadFramesToDegrade + " 帧 · " + players + "P");
            }

            /// <summary>升一级（L2 → L1 → L0）；已经在最高档就什么都不做。</summary>
            private void Upgrade(int players)
            {
                if (_level <= 0) return;
                int next = _level - 1;
                PresConst.RenderQuality.SetLevel(next);
                _level = next;
                _cooldown = PresConst.Perf.SwitchCooldownFrames;
                _minLevelLogged = false;
                Debug.Log("[Perf] 升级 L" + next + "（" + UpgradeHint(next) + "）· " + MetricText(players) + " "
                    + F(JudgeMs(players)) + "ms < 阈值 " + F0(GoodMs(players)) + "ms 连续 "
                    + PresConst.Perf.GoodFramesToUpgrade + " 帧 · " + players + "P");
            }

            /// <summary>本档（按人数）的降档阈值：2P = 33ms（30fps 底线，平均口径），1P = 18ms（p95，追 60 帧）。</summary>
            private static float BadMs(int players)
            {
                return players >= 2 ? PresConst.Perf.BadP95Ms2P : PresConst.Perf.BadP95Ms;
            }

            /// <summary>本档（按人数）的回升阈值：2P = 26ms（≈38fps，平均口径），1P = 13ms（p95）。</summary>
            private static float GoodMs(int players)
            {
                return players >= 2 ? PresConst.Perf.GoodP95Ms2P : PresConst.Perf.GoodP95Ms;
            }

            /// <summary>判定口径的名字（日志用）：1P = p95，2P = 窗口平均。</summary>
            private static string MetricText(int players)
            {
                return players >= 2 ? "平均" : "p95";
            }

            /// <summary>本档判定实际比较的那个数（ms）：1P = 窗口 p95，2P = 窗口平均。</summary>
            private float JudgeMs(int players)
            {
                return players >= 2 ? RollAvg() : RollP95();
            }

            /// <summary>滚动窗口的平均帧时间（2P 的判定口径；O(1)，只读累加和）。</summary>
            private float RollAvg()
            {
                return _rollCount > 0 ? (float)(_rollSum / _rollCount) : 0f;
            }

            /// <summary>
            /// 窗口日志里的"这一窗算不算达标"口径（按人数）：1P 追 60 帧，看 p95 对 16.6ms 预算；
            /// 2P 只要 30~60 帧（用户口径），看平均帧时间对 30fps 底线 33ms —— 19~20ms 在 2P 下就是达标。
            /// </summary>
            private static string BudgetText(int players, float judgeMs)
            {
                if (players >= 2)
                {
                    return judgeMs <= PresConst.Perf.BadP95Ms2P ? "达标≥30fps(≤33ms)" : "不足30fps(>33ms)";
                }
                return judgeMs <= PresConst.Perf.BudgetMs ? "达标≤16.6ms" : "超预算>16.6ms";
            }

            /// <summary>降级日志里"这一档改了什么"（任务口径：L1 光晕 4→2；L2 蛇身羽化 1px→关）。</summary>
            private static string DegradeHint(int level)
            {
                return level == 1 ? "光晕 4→2" : "蛇身羽化 1px→关";
            }

            /// <summary>升级日志里"升回这一档改回了什么"。</summary>
            private static string UpgradeHint(int level)
            {
                return level == 0 ? "光晕 2→4" : "羽化 开";
            }

            /// <summary>滚动窗口的真实 p95（只在切档时调，复制 120 个 float 再排序）。</summary>
            private float RollP95()
            {
                int n = _rollCount;
                if (n <= 0) return 0f;
                for (int i = 0; i < n; i++) _rollSort[i] = _roll[i];
                System.Array.Sort(_rollSort, 0, n);
                int idx = (int)((n - 1) * 0.95f);
                if (idx < 0) idx = 0;
                if (idx >= n) idx = n - 1;
                return _rollSort[idx];
            }

            /// <summary>
            /// 落一行窗口日志：帧时间 平均/p95/最大 + 四段平均 + Render 最大 + 档位 + 人数 + 本档阈值。
            /// 这一行就是"改前 vs 改后 / 单人 vs 双人"的对照数据源（真机从 logcat 读同一行）；
            /// 尾巴上的 `阈值 33/26ms` 能直接看出这一窗是按 2P 还是 1P 口径判的。
            /// </summary>
            private void Flush(int players, bool closing)
            {
                int n = _logFrameCount;
                if (n <= 0)
                {
                    ResetWindow();
                    return;
                }
                int c = _logCount;
                for (int i = 0; i < c; i++) _sort[i] = _log[i];
                System.Array.Sort(_sort, 0, c);
                int p95Index = c > 0 ? (int)((c - 1) * 0.95f) : 0;
                if (p95Index < 0) p95Index = 0;
                if (p95Index >= c) p95Index = c - 1;
                float p95 = c > 0 ? _sort[p95Index] : 0f;
                float max = c > 0 ? _sort[c - 1] : 0f;
                float inv = 1f / n;
                float avg = _frameSum * inv;

                Debug.Log("[Perf] 窗口 " + F(_logSec) + "s" + (closing ? "（回合结束，部分窗口）" : "")
                    + " · " + n + " 帧 · 帧时间 " + F(avg) + "/" + F(p95) + "/" + F(max)
                    + " ms（平均/p95/最大）· Flow " + F(_flowSum * inv) + " World " + F(_worldSum * inv)
                    + " Render " + F(_renderSum * inv) + " UI " + F(_uiSum * inv) + " ms（平均）· Render 最大 "
                    + F(_renderMax) + " · " + BudgetText(players, players >= 2 ? avg : p95)
                    + " · " + PresConst.RenderQuality.LevelName + " · " + players + "P 阈值 "
                    + F0(BadMs(players)) + "/" + F0(GoodMs(players)) + "ms");
                ResetWindow();
            }

            private void ResetWindow()
            {
                _logHead = 0;
                _logCount = 0;
                _logFrameCount = 0;
                _logSec = 0f;
                _frameSum = 0f;
                _flowSum = 0f;
                _worldSum = 0f;
                _renderSum = 0f;
                _uiSum = 0f;
                _renderMax = 0f;
            }
        }
    }
}
