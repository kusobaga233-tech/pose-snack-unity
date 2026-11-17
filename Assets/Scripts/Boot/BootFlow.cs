using System;
using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;
using PoseSnake.Input;
using PoseSnake.Presentation;
using PoseSnake.UI;

namespace PoseSnake.Boot
{
    /// <summary>
    /// Boot 内部状态机（UI 只看 HudPhase，不关心这几个内部态）。
    /// 玩法职责：把「标题 → 启动六步 → 待举手 → 对局 → 结算 → 再来一局」收敛成一份显式状态，
    /// 避免用散落的 bool 拼状态（那是"按了返回键暂停之后还能再按一次开始"这类 bug 的温床）。
    /// </summary>
    internal enum BootState
    {
        /// <summary>标题页，还没启动（相机没开）。</summary>
        Idle = 0,

        /// <summary>启动六步进行中。</summary>
        Booting = 1,

        /// <summary>启动失败，等遥控器「重新尝试」（OK）或 Back 取消回标题。</summary>
        Failed = 2,

        /// <summary>摄像头链路就绪、世界还在 Ready，等举手（或 forceStartSec 自动开局）。</summary>
        Ready = 3,

        /// <summary>对局中。</summary>
        Playing = 4,

        /// <summary>本局结束，结算页显示中。</summary>
        Finished = 5,

        /// <summary>玩家取消启动，回标题页。</summary>
        Cancelled = 6
    }

    /// <summary>
    /// 启动 / 对局状态机（M7 的「接线」部分）：UI 事件 → 摄像头六步 → 举手开局 → 结算 → 再来一局。
    /// 玩法职责：
    ///   · **UI 事件**（遥控器语义见 docs/TV_INPUT_NOTES.md）只在这里翻译成动作：StartRequested /
    ///     KeyboardRequested（仅编辑器）/ CancelBootRequested / RetryBootRequested / PlayerCountChosen /
    ///     RestartRequested / SkipStageRequested / LeaveToTitleRequested；D-pad / OK / Back 归 UI/UiNav.cs —— 本类一个键都不读；
    ///   · **输入装配**：每个真人槽位一个 <see cref="PoseSlot"/>，**产品路径只有 SDK 骨骼**（没有键盘兜底）；
    ///     SDK 句柄推迟到「开始游戏」才申请，标题页不开摄像头；
    ///   · **六步**：Tuanjie 上 SDK 原生运行时取代了 Web 的「下载 WASM + 编译 + 建模型」，
    ///     所以六步的等价判据是「Provider 注册 → 第一帧 → 原生库可用 → 运行时可用 → 模型可用 → 出姿态」，
    ///     每步都有 GameConfig.Boot 的硬超时，失败分类走 BootFailureKind；
    ///   · **失败出口**：SDK 拿不到 / Provider 迟迟不注册 → 失败卡片 + 遥控器「重新尝试」（Back = 取消启动），
    ///     不再有「自动落键盘」这条路（TV 上没有键盘）；编辑器里为自测 / 截图保留开发键盘，
    ///     由 Boot/DevKeyboard.cs（整文件 #if UNITY_EDITOR）决定，打包后不存在；
    ///   · **自动开局**：待举手阶段超过 Pose.ForceStartSec 自动开局（与原型 main.js 2207 行同口径）；
    ///   · **结算**：world.IsFinished && presenter.RoundOver 时 EnterResult + ShowResult；
    ///     跳过演出走 presenter.ResultStage.Skip()（直接长满 + 定格）。
    /// </summary>
    internal sealed class BootFlow
    {
        // ---- 体感日志的 state 列用静态字符串（PoseLog 的指纹比较按字符串值比，不能每帧 new）----
        private const string LogStateReady = "ready";
        private const string LogStatePlaying = "playing";
        private const string LogStateFinished = "finished";

        /// <summary>
        /// 产品路径的快速失败秒数：SDK 骨骼 Provider 这么多秒还没注册，就别让玩家对着「正在请求摄像头权限」
        /// 等满 20s 的硬超时 —— 直接出失败卡片 + 遥控器「重新尝试」（TV 上没有键盘这条路可退）。
        /// </summary>
        private const float ProviderFailSec = 6f;

        /// <summary>
        /// 编辑器开发兜底秒数：没 Provider 时先让六步跑这么久（截图 / 自测不想等），到点落 DevKeyboard。
        /// 只有 #if UNITY_EDITOR 的代码会用到它，打包后行为由 <see cref="ProviderFailSec"/> 决定。
        /// </summary>
        private const float DevFallbackSec = 2.5f;

        private readonly GameWorld _world;
        private readonly ArenaPresenter _presenter;
        private readonly UiRoot _ui;

        private int _playerCount;
        private PoseSlot[] _slots;
        private PoseSignal[] _signals;
        private PoseDebug[] _poses;
        private PoseLogSlots _logs;
        private readonly CameraFeed _camera;

        /// <summary>
        /// 两个槽位共用的骨骼绑定表（准备阶段锁人 → 局内不换人 → 丢骨骼才重建）。
        /// 由本类持有而不是塞进 SdkPoseSource：绑定必须**跨局存活**（StartRound 的 ResetSlots 不能清），
        /// 但**跨会话必须清**（BeginBoot 重建槽位时换一份新的），这两个时机都只有本类知道。
        /// </summary>
        private PoseBinder _binder;

        /// <summary>上一帧各槽位对外报告过的绑定 id（只用来做"变化了才提示"，-1 = 没绑过）。</summary>
        private int[] _bindSeen;

        /// <summary>这一轮准备阶段是否已经把"只有一个可信的人 → 第二槽位待命"提示过一次（避免刷屏）。</summary>
        private bool _bindIdleReported;

        private BootState _state = BootState.Idle;
        private BootStage _stage = BootStage.None;
        private float _stageElapsed;
        private float _readyElapsed;
        private float _providerWaitElapsed;
        private bool _keyboardMode;
        private bool _logsExported;
        private bool _disposed;

        // ---- UI 事件先落成 flag，下一帧开始处统一处理（UI 在 ui.Tick 末尾抛事件，不能在 ui.Tick 里重入 presenter）----
        private bool _pendingStart;
        private bool _pendingKeyboard;
        private bool _pendingCancel;
        private bool _pendingRetry;
        private bool _pendingRestart;
        private bool _pendingSkip;
        private bool _pendingLeave;
        private bool _hasPendingPlayerCount;
        private int _pendingPlayerCount;

        /// <summary>装配启动 / 对局状态机（由 GameLoop 在「世界 → 表现层 → UI」之后创建，此时输入还没申请 SDK 句柄）。</summary>
        public BootFlow(GameWorld world, ArenaPresenter presenter, UiRoot ui, int playerCount)
        {
            _world = world;
            _presenter = presenter;
            _ui = ui;
            _playerCount = ClampPlayerCount(playerCount);
            EnsurePoseArrays();
            _logs = new PoseLogSlots(_playerCount);
            _ui.BindPoseLog(_logs.Log(0));
            // 暂停层「返回主界面」只有一个出口，且事件只置 flag（下一帧 ProcessRequests 统一处理），
            // 所以直接在构造里挂；GameLoop 不需要再认识这个事件。
            _ui.LeaveToTitleRequested += RequestLeaveToTitle;
            _camera = new CameraFeed(ui);
        }

        /// <summary>本帧逐槽位的控制信号（长度 = 真人数量，直接喂 world.Tick）。</summary>
        public PoseSignal[] Signals
        {
            get { return _signals; }
        }

        /// <summary>本帧逐槽位的诊断快照（长度 = 真人数量，直接喂 ui.Tick）。</summary>
        public PoseDebug[] Poses
        {
            get { return _poses; }
        }

        /// <summary>
        /// 槽位 index 本帧的原始骨架帧（一次性 [JointDump] 用；越界 / 没有输入源时返回默认帧）。
        /// 只读：数组是输入源复用的同一份，调用方不要改。
        /// </summary>
        public PosePersonFrame PlayerFrame(int index)
        {
            if (_slots == null || index < 0 || index >= _slots.Length) return default(PosePersonFrame);
            PoseSlot slot = _slots[index];
            return slot != null ? slot.Frame : default(PosePersonFrame);
        }

        /// <summary>当前真人数量（1 / 2）。</summary>
        public int PlayerCount
        {
            get { return _playerCount; }
        }

        /// <summary>HUD 状态条阶段（UI_NOTES §6.2 的表）。</summary>
        public HudPhase Phase
        {
            get
            {
                switch (_state)
                {
                    case BootState.Booting:
                        return HudPhase.Booting;
                    case BootState.Ready:
                        return HudPhase.CameraReady;
                    case BootState.Playing:
                        return _keyboardMode ? HudPhase.Keyboard : HudPhase.Playing;
                    case BootState.Finished:
                        return HudPhase.Finished;
                    case BootState.Cancelled:
                        return HudPhase.Cancelled;
                    default:
                        // Idle / Failed：都还没进对局，状态条显示「待启动」（标题页 HUD 本来就不可见）
                        return HudPhase.Idle;
                }
            }
        }

        /// <summary>内部状态机当前态（只给 [Diag] 心跳读，UI 仍然只看 <see cref="Phase"/>）。</summary>
        public BootState State
        {
            get { return _state; }
        }

        /// <summary>启动六步当前步（只给 [Diag] 心跳读；不在启动中时是 None）。</summary>
        public BootStage Stage
        {
            get { return _stage; }
        }

        // ------------------------------------------------------------------
        // UI 事件入口（全部只置 flag，绝不在 ui.Tick 里改世界）
        // ------------------------------------------------------------------

        /// <summary>标题页「开始游戏」/ 启动层主按钮 → 走摄像头六步（遥控器 OK）。</summary>
        public void RequestStart()
        {
            _pendingStart = true;
        }

        /// <summary>
        /// 「先用方向键玩」/「直接开玩」→ 建开发键盘直接开局。
        /// 只有编辑器构建 + 开关打开才成立；产品构建里 UI 根本不建这两个按钮，这里再挡一道并记 warning。
        /// </summary>
        public void RequestKeyboard()
        {
#if UNITY_EDITOR
            if (!DevKeyboard.Allowed)
            {
                Debug.LogWarning("[Boot] 开发键盘已关闭（UiDevPolicy.DevKeyboard = false）：忽略键盘开局请求");
                _ui.SetTitleHint("开发键盘已关闭：SDK 不可用时会显示失败卡片，可用「重新尝试」");
                return;
            }
            _pendingKeyboard = true;
#else
            // 产品构建（Android TV）：没有键盘这条输入，忽略请求，界面应显示「重新尝试」。
            Debug.LogWarning("[Boot] 产品构建没有键盘输入：忽略键盘开局请求");
            _ui.SetTitleHint("本版本没有键盘模式：请检查摄像头后点「重新尝试」");
#endif
        }

        /// <summary>启动中「取消启动」/ 遥控器 Back → abort 摄像头回标题页。</summary>
        public void RequestCancel()
        {
            _pendingCancel = true;
        }

        /// <summary>失败后「重新尝试」 → 再走一遍六步。</summary>
        public void RequestRetry()
        {
            _pendingRetry = true;
        }

        /// <summary>结算页「再来一局」（遥控器 OK 落在默认焦点上）。</summary>
        public void RequestRestart()
        {
            _pendingRestart = true;
        }

        /// <summary>结算页「跳过演出」（演出未结束时按 OK / Back）。</summary>
        public void RequestSkip()
        {
            _pendingSkip = true;
        }

        /// <summary>
        /// 暂停页「返回主界面」→ 结束本局、回标题页（下一局重新开局 = 新会话：绑定表重新锁）。
        /// 只置 flag，真正的停世界 / 清绑定 / 收表现层在下一帧 <see cref="ProcessRequests"/> 里做。
        /// </summary>
        public void RequestLeaveToTitle()
        {
            _pendingLeave = true;
        }

        /// <summary>标题页人数卡片（遥控器聚焦后 OK）。</summary>
        public void RequestPlayerCount(int count)
        {
            _pendingPlayerCount = count;
            _hasPendingPlayerCount = true;
        }

        /// <summary>把上一帧攒下的 UI 事件统一落地（GameLoop 每帧第一件事调）。</summary>
        public void ProcessRequests()
        {
            if (_disposed) return;

            if (_hasPendingPlayerCount)
            {
                int count = _pendingPlayerCount;
                _hasPendingPlayerCount = false;
                _pendingPlayerCount = 0;
                ApplyPlayerCount(count);
            }

            if (_pendingRetry)
            {
                _pendingRetry = false;
                BeginBoot();
            }
            else if (_pendingStart)
            {
                _pendingStart = false;
                if (_state != BootState.Booting) BeginBoot();
            }

            if (_pendingKeyboard)
            {
                _pendingKeyboard = false;
                EnterKeyboardMode(DevKeyboardHint());
            }
            if (_pendingCancel)
            {
                _pendingCancel = false;
                CancelBoot();
            }
            if (_pendingRestart)
            {
                _pendingRestart = false;
                RestartRound();
            }
            if (_pendingSkip)
            {
                _pendingSkip = false;
                SkipStage();
            }
            if (_pendingLeave)
            {
                _pendingLeave = false;
                LeaveToTitle();
            }
        }

        // ------------------------------------------------------------------
        // 每帧：采样 → 启动/待举手 → 结算
        // ------------------------------------------------------------------

        /// <summary>
        /// 逐槽位采样（TECH_DESIGN 4.4 的第 3 步）。realDt 是真实帧间隔：举手计时 / 丢失保持 / 速度平滑都按它推进，
        /// 顿帧与暂停都不得拉长（暂停时照样采样，世界层不调 Tick 就不会动）。
        /// </summary>
        public void SampleInputs(float realDt)
        {
            if (_signals == null || _poses == null) return;
            int n = _signals.Length;
            for (int i = 0; i < n; i++)
            {
                PoseSlot slot = (_slots != null && i < _slots.Length) ? _slots[i] : null;
                if (slot == null || !slot.HasSource)
                {
                    _signals[i] = default(PoseSignal);
                    _poses[i] = PoseDebug.Empty();
                    continue;
                }

                _signals[i] = slot.Sample(realDt);
                _poses[i] = slot.Debug;
            }

            // 绑定状态的对外反馈（锁上 / 换人 / 丢了）只在变化时提示一次，不每帧刷屏
            ReportBinding(false);
        }

        // ------------------------------------------------------------------
        // 准备阶段绑定骨骼：对外反馈（玩家可见文字 + 日志）
        // ------------------------------------------------------------------

        /// <summary>
        /// 把各槽位的绑定状态变化翻译成「玩家看得到的提示」+ 一条日志（只在变化时输出，绝不每帧刷屏）。
        /// 为什么提示必须存在：绑定是**玩家看不见的机制**，如果没有"已锁定 / 保持站位"这类反馈，
        /// 玩家不知道自己已经被认下来，走动几步发现蛇不听话也无法归因。
        /// 文案口径：锁定 → 请保持站位；丢骨骼 → 重新锁定中；只有一个人 → 第二槽位待命。
        /// </summary>
        private void ReportBinding(bool force)
        {
            if (_slots == null || _bindSeen == null) return;

            int boundCount = 0;
            int changed = 0;
            bool lostEvent = false;
            bool anySdk = false;
            string ids = "";

            for (int i = 0; i < _slots.Length && i < _bindSeen.Length; i++)
            {
                PoseSlot slot = _slots[i];
                if (slot == null || !slot.SdkMode) continue;
                anySdk = true;

                PoseBindSnapshot bind = slot.Bind;
                int prev = _bindSeen[i];
                if (bind.BoundId >= 0)
                {
                    boundCount++;
                    ids += (ids.Length > 0 ? "/" : "") + "id" + bind.BoundId;
                }

                if (bind.BoundId == prev) continue;
                _bindSeen[i] = bind.BoundId;

                if (bind.BoundId >= 0)
                {
                    changed++;
                    if (bind.Switches > 0)
                    {
                        Debug.Log("[Boot] 重新绑定骨骼：槽位" + i + " → id=" + bind.BoundId
                            + "（丢骨骼重建，累计换人 " + bind.Switches + " 次）");
                    }
                    else
                    {
                        Debug.Log("[Boot] 锁定骨骼：槽位" + i + " → id=" + bind.BoundId + "（首次锁定）");
                    }
                }
                else if (prev >= 0)
                {
                    changed++;
                    lostEvent = true;
                    Debug.LogWarning("[Boot] 丢失骨骼：槽位" + i + " 原本 id=" + prev + "，已连续 "
                        + (int)bind.MissMs + "ms 没检测到 → 重新绑定");
                }
            }

            if (!anySdk) return;
            if (!force && changed == 0) return;

            // 2P 只有一个可信的人：第二槽位保持未绑定，并在日志里写明原因（只写一次）
            if (!_bindIdleReported && _slots.Length > 1 && boundCount > 0 && boundCount < _slots.Length)
            {
                _bindIdleReported = true;
                Debug.Log("[Boot] 第二槽位保持未绑定：画面里只有一个可信的人，"
                    + "而这个 id 已被另一个槽位占用（两个槽位不允许绑同一个人）");
            }

            string text;
            if (lostEvent)
            {
                text = "丢骨骼 → 重新锁定中：请保持站位";
            }
            else if (boundCount <= 0)
            {
                text = "正在锁定玩家：请站到画面中央、全身入镜";
            }
            else if (boundCount >= _slots.Length)
            {
                text = "已锁定 " + boundCount + " 位玩家（" + ids + "）：请保持站位";
            }
            else
            {
                text = "已锁定玩家 " + ids + "：请保持站位（其余槽位待命）";
            }
            _ui.ShowToast(text);
        }

        /// <summary>这一帧是否至少有一个 SDK 槽位（决定要不要走绑定提示；开发键盘没有 track id）。</summary>
        private bool AnySdkSlot()
        {
            if (_slots == null) return false;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] != null && _slots[i].SdkMode) return true;
            }
            return false;
        }

        /// <summary>这一帧是否已经至少有一个槽位锁到了人。</summary>
        private bool AnySlotBound()
        {
            if (_slots == null) return false;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] != null && _slots[i].Bind.BoundId >= 0) return true;
            }
            return false;
        }

        /// <summary>绑定摘要（发车日志里写一行：谁被绑住了、这一轮换过几次人）。</summary>
        private string BindSummary()
        {
            if (_slots == null) return "无槽位";
            string text = "";
            for (int i = 0; i < _slots.Length; i++)
            {
                PoseSlot slot = _slots[i];
                if (slot == null) continue;
                PoseBindSnapshot bind = slot.Bind;
                text += (text.Length > 0 ? " " : "") + "slot" + i
                    + "=bind" + bind.BoundId + "(sw" + bind.Switches + ")";
            }
            return text;
        }

        /// <summary>
        /// 启动六步推进 + 待举手阶段（在采样之后、world.Tick 之前调：开局要在这一帧就生效）。
        /// paused 时只冻结"待举手"的计时（暂停期间不该因为超时自动发车）。
        /// </summary>
        public void TickBoot(float realDt, bool paused)
        {
            if (_disposed) return;
            if (_state == BootState.Booting) TickBootStages(realDt);
            else if (_state == BootState.Ready && !paused) TickReady(realDt);
        }

        /// <summary>
        /// 相机实时画面：把 CameraImage 当前帧的 Texture 推给镜像框（GameLoop 在 ui.Tick 之前调）。
        /// 只读 SDK 已缓存的帧结构、只在纹理引用变化时 set，不做像素拷贝，也不改任何玩法状态。
        /// </summary>
        public void TickCamera(float realDt)
        {
            if (_disposed) return;
            _camera.Tick(realDt);
        }

        /// <summary>
        /// 结算切换（必须在 presenter.ConsumeEvents 之后调：RoundOver 事件是那一帧才被消费到的）。
        /// 条件就是 UI_NOTES §6.4 写的那一条：world.IsFinished && presenter.RoundOver。
        /// </summary>
        public void TickResult()
        {
            if (_disposed) return;
            if (_state != BootState.Playing) return;
            if (_world == null || !_world.IsFinished) return;
            if (_presenter == null || !_presenter.RoundOver) return;

            _state = BootState.Finished;
            _presenter.EnterResult(_world.Result);
            _ui.ShowResult(_world.Result);

            RoundResult result = _world.Result;
            if (result != null)
            {
                Debug.Log("[Boot] 结算：共 " + result.Total + " 位 · 名次最好的真人第 " + result.PlayerRank
                    + " 名 · 获胜=" + result.Won + " · 历史最长 " + result.BestLength + " 节");
            }
        }

        /// <summary>
        /// 体感日志每槽位采样（HANDOFF §6：HeadingDeg / Fps 必须填）。
        /// heading 取该槽位真人蛇头的朝向（弧度 → 度），fps 用 realDt 平滑估算；未知填 NaN（导出为 null）。
        /// </summary>
        public void SampleLogs(float fps)
        {
            if (_disposed || _logs == null || _poses == null || _signals == null) return;
            if (_state != BootState.Ready && _state != BootState.Playing && _state != BootState.Finished) return;

            string state = StateName(_world != null ? _world.State : WorldState.Ready);
            for (int i = 0; i < _poses.Length && i < _signals.Length; i++)
            {
                bool controlUsed = _signals[i].Seen || _signals[i].Hold;
                PoseLogWorld logWorld = PoseLogWorld.Create(state, controlUsed, HeadingDegrees(i), fps, null);
                _logs.Sample(i, _poses[i], logWorld);
            }
        }

        /// <summary>
        /// 退出时把两个槽位的日志各自导出到自己的子目录（…/pose-log/slot0、…/pose-log/slot1，同秒也不会互相覆盖）。
        /// 只导一次：OnApplicationQuit 与 Dispose 都会调它，重复导出只会白写一遍同样的文件。
        /// </summary>
        public void ExportLogs()
        {
            if (_logs == null || _logsExported) return;
            _logsExported = true;
            try
            {
                _logs.ExportAll();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Boot] 导出体感日志失败：" + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>释放输入源（归还 SDK 骨骼句柄）+ 导出日志。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_ui != null) _ui.LeaveToTitleRequested -= RequestLeaveToTitle;
            if (_camera != null) _camera.Dispose();   // 先清 UI 引用并 Stop CameraImage，再归还骨骼句柄
            DisposeSlots();
            ExportLogs();
            _logs = null;
        }

        // ------------------------------------------------------------------
        // 启动六步
        // ------------------------------------------------------------------

        private void BeginBoot()
        {
            if (_world != null && _world.IsPlaying) return;   // 局内不重开
            if (_state == BootState.Booting) return;          // 已经在走，别把进度重置掉

            DisposeSlots();
            ClearPoseArrays();

            _state = BootState.Booting;
            _stage = BootStage.CameraPermission;
            _stageElapsed = 0f;
            _readyElapsed = 0f;
            _providerWaitElapsed = 0f;
            _keyboardMode = false;

            _ui.HideReady();
            _ui.BeginBoot();
            _ui.SetBootStage(_stage, 0f);

            CreateSlots(false);

            string unavailable;
            if (AnySlotUnavailable(out unavailable))
            {
                // SDK 骨骼拿不到（插件缺失 / 句柄申请失败 / 原生库没起来）
#if UNITY_EDITOR
                if (DevKeyboard.Allowed)
                {
                    EnterKeyboardMode("SDK 骨骼不可用（" + unavailable + "）：编辑器落开发键盘（打包后没有这条）");
                    return;
                }
#endif
                Fail(BootFailureKind.ModelLoad, "SDK 骨骼不可用（" + unavailable + "）");
                return;
            }

            // 骨骼链路已经申请到：同步向 CameraImage 要实拍画面（同一帧的 Texture 稍后由 TickCamera 推给镜像框）。
            // 失败不在这里打断启动：没画面只影响镜像框的灰色占位，骨骼玩法照常；真正原因由 CameraFeed 打 warning。
            _camera.Begin(_playerCount);

            Debug.Log("[Boot] 开始启动：① 请求摄像头权限（SDK Provider 注册，"
                + Seconds(GameConfig.Boot.CameraTimeoutMs) + "s 硬超时 / "
                + ProviderFailSec + "s 快速失败）");
        }

        /// <summary>
        /// 六步推进。每步判据与为什么这么判（Tuanjie 与 Web 的差异）：
        ///   ① 请求摄像头权限  ← SDK 骨骼 Provider 注册（= 相机 / Adapter 起来了），硬超时 CameraTimeoutMs；
        ///   ② 摄像头已连上    ← 收到第一帧骨架（哪怕 0 人；reason 不再是 sdk-no-frame），硬超时 ModelTimeoutMs；
        ///   ③ 加载识别库      ← 原生识别库随包（Web 才要下载 / 解析），收到帧即视为可用；
        ///   ④ 编译运行时      ← Tuanjie 走 SDK 原生运行时（没有 WASM），一帧即过；
        ///   ⑤ 创建姿态模型    ← 原生模型在 ② 收到第一帧时已由运行时建好，一帧即过；
        ///   ⑥ 初始化姿态识别  ← 第一份有效姿态（PersonCount&gt;0 或 Seen），硬超时 ModelTimeoutMs。
        /// ③④⑤ 在这套 SDK 里确实近乎瞬时 —— 不伪造等待，只为让六步清单与 GDD 的编号一一对应。
        /// </summary>
        private void TickBootStages(float realDt)
        {
            _stageElapsed += realDt;
            _ui.SetBootStage(_stage, _stageElapsed);   // UI 内部按 0.5s 节流重绘

            // Provider 缺席计时（六步全程累积，不随步骤切换清零）：
            //   · 产品路径（Android TV）：ProviderFailSec 内没有 Provider → 失败卡片 + 遥控器「重新尝试」，
            //     没有键盘可退，也不假装在等（GDD 3.12 的失败分类才是 TV 上的唯一出口）；
            //   · 编辑器：DevFallbackSec 后先落开发键盘（自测 / 截图不想等），打包后这段不参与编译。
            bool provider = ProviderPresentAny();
            if (provider) _providerWaitElapsed = 0f;
            else _providerWaitElapsed += realDt;

            if (!provider)
            {
#if UNITY_EDITOR
                if (DevKeyboard.Allowed && _providerWaitElapsed >= DevFallbackSec)
                {
                    EnterKeyboardMode("未检测到摄像头 / SDK 骨骼（" + UnavailableDetail()
                        + "）：编辑器落开发键盘（打包后不存在这条路径）");
                    return;
                }
#endif
                if (_providerWaitElapsed >= ProviderFailSec)
                {
                    Fail(BootFailureKind.CameraMissing,
                        "SDK 骨骼 Provider " + ProviderFailSec + "s 内没有注册（" + UnavailableDetail() + "）");
                    return;
                }
            }

            switch (_stage)
            {
                case BootStage.CameraPermission:
                {
                    if (provider)
                    {
                        AdvanceStage(BootStage.CameraReady, "② 摄像头已连上，正在准备姿态模型");
                    }
                    else if (_stageElapsed >= Seconds(GameConfig.Boot.CameraTimeoutMs))
                    {
                        Fail(BootFailureKind.CameraMissing,
                            "SDK 骨骼 Provider 在 " + Seconds(GameConfig.Boot.CameraTimeoutMs)
                            + "s 内没有注册（" + UnavailableDetail() + "）");
                    }
                    break;
                }
                case BootStage.CameraReady:
                {
                    if (FrameArrived())
                    {
                        AdvanceStage(BootStage.ImportLibrary, "③ 加载识别库（SDK 原生，随包）");
                    }
                    else if (_stageElapsed >= Seconds(GameConfig.Boot.ModelTimeoutMs))
                    {
                        Fail(BootFailureKind.Timeout,
                            "摄像头已连上，但 " + Seconds(GameConfig.Boot.ModelTimeoutMs)
                            + "s 内没有收到第一帧骨架数据（" + UnavailableDetail() + "）");
                    }
                    break;
                }
                case BootStage.ImportLibrary:
                {
                    // 原生识别库已经在进程里：收到帧就说明它可用（Web 才有下载 / 解析这一段）
                    AdvanceStage(BootStage.CompileRuntime, "④ 初始化运行时（Tuanjie 无 WASM，走 SDK 原生运行时）");
                    break;
                }
                case BootStage.CompileRuntime:
                {
                    // 原生运行时在 ①~② 内完成初始化；Web 的「编译 WASM」在 Tuanjie 上不存在对应步骤
                    AdvanceStage(BootStage.CreateModel, "⑤ 创建姿态模型（原生模型已随运行时建好）");
                    break;
                }
                case BootStage.CreateModel:
                {
                    // 原生模型没有 GPU / CPU 两档可切，也不需要加载权重文件
                    AdvanceStage(BootStage.InitTracking, "⑥ 初始化姿态识别");
                    break;
                }
                case BootStage.InitTracking:
                {
                    if (PersonDetected())
                    {
                        BootSucceeded();
                    }
                    else if (_stageElapsed >= Seconds(GameConfig.Boot.ModelTimeoutMs))
                    {
                        Fail(BootFailureKind.Timeout,
                            "识别链路已就绪，但 " + Seconds(GameConfig.Boot.ModelTimeoutMs)
                            + "s 内没有识别到人体：请站到离镜头 2 米左右、上半身完整入镜");
                    }
                    break;
                }
            }
        }

        private void AdvanceStage(BootStage stage, string message)
        {
            _stage = stage;
            _stageElapsed = 0f;
            _ui.SetBootStage(stage, 0f);
            if (!string.IsNullOrEmpty(message)) Debug.Log("[Boot] " + message);
        }

        private void BootSucceeded()
        {
            _state = BootState.Ready;
            _stage = BootStage.None;
            _stageElapsed = 0f;
            _readyElapsed = 0f;
            _keyboardMode = false;

            _ui.EndBoot(true);
            _ui.ShowGame(_playerCount);
            _ui.ShowReady(_playerCount);   // 等举手：每名玩家一张准备卡（识别 / 锁定 / 举手进度）
            _logs.StartAll();          // 摄像头就绪即开一段新日志（对应原型 enterReady 里的 poseLog.start()）
            _logsExported = false;     // 新会话 = 又要导出一次（否则回主界面再开一局后，退出时不会落盘）
            // 注意顺序：ResetSlots 只清方向 / 速度 / 举手计时，**不清绑定表** ——
            // 六步里已经锁到的人要直接带进"等举手"阶段（这也是准备阶段绑定的意义）。
            ResetSlots();

            if (AnySdkSlot())
            {
                Debug.Log("[Boot] 准备阶段：按 track id 锁定玩家骨骼（多人时先比完整度、再比离画面中心；"
                    + "锁定后局内不换人，连续 " + GameConfig.Pose.BindLossMs + "ms 没检测到才重新绑定）");
                ReportBinding(true);   // 六步里已经锁上就立刻报"已锁定"，没锁上就报"正在锁定"
                if (!AnySlotBound())
                {
                    _ui.ShowToast("正在锁定玩家：请站到画面中央、全身入镜（举手 1 秒也能发车）");
                }
            }
            else
            {
                _ui.ShowToast("举起单手 1 秒即可发车（站进画面 "
                    + GameConfig.Pose.ForceStartSec + " 秒也会自动开局）");
            }
            Debug.Log("[Boot] 启动完成：摄像头链路就绪，等待举手 / 自动开局 · 绑定 " + BindSummary());
        }

        private void Fail(BootFailureKind kind, string detail)
        {
            _camera.End();          // 先清 UI 纹理引用，再归还 SDK 相机画面桥接（顺序不能反）
            DisposeSlots();
            ClearPoseArrays();
            _ui.HideReady();
            _state = BootState.Failed;
            _ui.SetBootFailure(kind, detail);   // 失败卡片留在启动层里（不能调 EndBoot，那会把卡片一起藏掉）
            Debug.LogWarning("[Boot] 启动失败（" + kind + "）：" + detail);
        }

        // ------------------------------------------------------------------
        // 待举手 → 开局
        // ------------------------------------------------------------------

        /// <summary>
        /// 待举手阶段：每位真人各举一只手满 RaiseHoldSec 就发车；
        /// 超过 Pose.ForceStartSec（原型 main.js 2207 行）无论如何都发车，绝不让玩家停在准备画面。
        /// </summary>
        private void TickReady(float realDt)
        {
            if (_world == null) return;
            UpdateReadyUi();
            if (_world.State != WorldState.Ready)
            {
                // 世界已经被别处开起来了（例如外部调了 Start），别再重复发车
                _state = BootState.Playing;
                return;
            }

            _readyElapsed += realDt;

            bool allRaised = true;
            bool anySeen = false;
            for (int i = 0; i < _poses.Length; i++)
            {
                PoseDebug pose = _poses[i];
                if (!pose.RaiseConfirmed) allRaised = false;
                if (pose.Seen) anySeen = true;
            }

            bool forceStart = _readyElapsed >= GameConfig.Pose.ForceStartSec;
            if (!allRaised && !forceStart) return;

            StartRound();
            if (allRaised)
            {
                _ui.ShowToast("举手确认 · 出发！");
            }
            else if (!anySeen)
            {
                _ui.ShowToast("没识别到人 → 已自动开局：请站进画面，体感会自动接管");
            }
            else
            {
                _ui.ShowToast("没等到举手 → 已自动开局：举起单手随时可开局");
            }
        }

        /// <summary>
        /// 准备层每帧状态（只读 PoseDebug + 绑定快照，不参与任何判定）：
        ///   识别到人 = Seen；骨骼已锁定 = 该槽位 Bind.BoundId &gt;= 0；准备完成 = RaiseConfirmed；
        ///   进度条 = RaiseTimerSec / GameConfig.Pose.RaiseHoldSec（与 HUD 的举手条同一个口径）。
        /// </summary>
        private void UpdateReadyUi()
        {
            if (_ui == null || _poses == null || _slots == null) return;
            float holdSec = GameConfig.Pose.RaiseHoldSec;
            for (int i = 0; i < _poses.Length && i < _slots.Length; i++)
            {
                PoseSlot slot = _slots[i];
                PoseDebug pose = _poses[i];
                bool bound = slot != null && slot.Bind.BoundId >= 0;
                float fill = holdSec <= 0.0001f ? 0f : pose.RaiseTimerSec / holdSec;
                if (fill < 0f) fill = 0f;
                if (fill > 1f) fill = 1f;
                _ui.SetReadySlot(i, pose.Seen, bound, pose.RaiseConfirmed, fill);
            }
        }

        /// <summary>发车（世界 Start + 表现层收相机 / 清特效；日志不断，覆盖准备阶段）。</summary>
        private void StartRound()
        {
            _world.Start();
            _presenter.OnRoundRestart();
            ResetSlots();               // 只清逐帧平滑状态；绑定表原样保留（局内继续跟同一个人）
            _readyElapsed = 0f;
            _state = BootState.Playing;
            _ui.HideReady();
            Debug.Log("[Boot] 开局：真人 " + _playerCount + " · 键盘模式=" + _keyboardMode
                + " · 骨骼绑定 " + BindSummary());
        }

        // ------------------------------------------------------------------
        // 开发键盘 / 取消 / 重试 / 再来一局 / 跳过
        // ------------------------------------------------------------------

        /// <summary>
        /// 编辑器开发键盘开局（**打包后不存在这条路径**）：换键盘输入源 → 直接开局 → 收启动层 → 显示 HUD。
        /// 顺序与原先键盘兜底一致：建键盘源 → world.Start() → OnRoundRestart() → EndBoot(false) → ShowGame(n)
        /// → ShowDevKeyboardHint（它要 HUD 已可见才会走底部 toast）。
        /// 产品构建里这个方法仍在源码里（被 #if 挡住调用），但既没有 UI 入口也没有开关能走到。
        /// </summary>
        private void EnterKeyboardMode(string reason)
        {
            if (_disposed) return;
            if (_state == BootState.Playing) return;
            if (!DevKeyboardAllowed)
            {
                Debug.LogWarning("[Boot] 没有可用的键盘通道（产品构建）：忽略开发键盘开局");
                return;
            }

            _camera.End();          // 开发键盘模式没有实拍画面：把可能残留的旧纹理退回灰色占位
            CreateSlots(true);
            _keyboardMode = true;
            _stage = BootStage.None;
            _stageElapsed = 0f;
            _readyElapsed = 0f;
            _providerWaitElapsed = 0f;

            _world.Start();
            _presenter.OnRoundRestart();
            ResetSlots();
            _logs.StartAll();          // 每槽位独立目录的那两份日志从现在开始录
            _logsExported = false;     // 新会话 = 又要导出一次
            _state = BootState.Playing;

            _ui.EndBoot(false);
            _ui.ShowGame(_playerCount);
            _ui.HideReady();
            if (!string.IsNullOrEmpty(reason)) _ui.ShowDevKeyboardHint(reason);
            Debug.Log("[Boot] 开发键盘开局：" + reason);
        }

        /// <summary>键盘通道今天是否可用（编辑器 + 开关；产品构建恒 false，由 #if 裁剪）。</summary>
        private static bool DevKeyboardAllowed
        {
            get
            {
#if UNITY_EDITOR
                return DevKeyboard.Allowed;
#else
                return false;
#endif
            }
        }

        /// <summary>开发键盘模式的提示文案（编辑器里有完整键位说明；产品构建返回空串且不会被用到）。</summary>
        private string DevKeyboardHint()
        {
#if UNITY_EDITOR
            return DevKeyboard.HintText(_playerCount);
#else
            return string.Empty;
#endif
        }

        private void CancelBoot()
        {
            if (_state != BootState.Booting && _state != BootState.Failed) return;

            _camera.End();
            DisposeSlots();
            ClearPoseArrays();
            _stage = BootStage.None;
            _stageElapsed = 0f;
            _readyElapsed = 0f;
            _providerWaitElapsed = 0f;
            _state = BootState.Cancelled;

            _ui.HideReady();
            _ui.EndBoot(false);                              // 收启动层（失败卡片也在这一层里）
            _ui.SetStartLabel(UiTexts.RetryBoot, true);      // 文档口径：取消后开始按钮变「重新尝试」
            _ui.SetTitleHint("已取消启动：可「重新尝试」，或检查电视的摄像头连接");
            Debug.Log("[Boot] 已取消启动");
        }

        private void RestartRound()
        {
            if (_state != BootState.Finished) return;

            _world.Start();
            _presenter.OnRoundRestart();
            ResetSlots();
            // 体感日志不在这里重开：一个会话一段日志（跨局累积，state 列区分 ready/playing/finished），
            // 退出时再按槽位导出；每局重置会在只玩几局的情况下把前面的数据全丢掉。
            _ui.HideResult();
            _ui.ShowGame(_playerCount);
            _state = BootState.Playing;
            Debug.Log("[Boot] 再来一局（第 " + (_world.RoundIndex + 1) + " 局）");
        }

        /// <summary>
        /// 回标题页（暂停菜单「返回主界面」的唯一出口）。清理顺序就是「先放手，再换屏」：
        ///   ① 停世界：<c>world.Reset()</c> → Ready。GameLoop 之后每帧仍调 world.Tick，但 Ready 直接 return，
        ///      倒计时 / 复活 / 碰撞 / 结算都不会再推进（不靠 paused 兜，回标题页后 paused 已经是 false）；
        ///   ② 清绑定：<c>DisposeSlots()</c> 归还 SDK 骨骼句柄并把 <c>_binder</c> 置空 —— 回标题后重新开局是
        ///      **新会话**，下一次 BeginBoot 里 CreateSlots 会新建一份绑定表，玩家要重新锁人（与重开一局不同：
        ///      重开一局保留绑定，回主界面不保留）；
        ///   ③ 释放表现层：camera.End() 清镜像框纹理引用并停相机画面；presenter.OnRoundRestart() 清特效 / 飘字 /
        ///      退出结算舞台并让相机在下一帧重新贴合（表现层对象本身不 Dispose —— 它跟着 GameLoop 活整个进程）；
        ///   ④ 日志落盘：本轮会话到此结束（下次开始会 StartAll 开新会话，不先导出就丢了）；
        ///   ⑤ 状态机回 Idle（不是 Cancelled：Cancelled 是"启动中取消"的语义），UI 切回标题页。
        /// 幂等 / 安全：不在对局会话里（标题页、启动中、失败卡片）时直接返回。
        /// </summary>
        private void LeaveToTitle()
        {
            if (_disposed) return;
            bool inSession = _state == BootState.Playing || _state == BootState.Finished || _state == BootState.Ready;
            if (!inSession) return;

            _camera.End();
            DisposeSlots();
            ClearPoseArrays();
            if (_world != null) _world.Reset();
            if (_presenter != null) _presenter.OnRoundRestart();

            _stage = BootStage.None;
            _stageElapsed = 0f;
            _readyElapsed = 0f;
            _providerWaitElapsed = 0f;
            _keyboardMode = false;
            _state = BootState.Idle;

            _ui.EndBoot(false);
            _ui.HideReady();
            _ui.ShowTitle(_playerCount);
            _ui.SetStartLabel(UiTexts.StartGame, true);
            _ui.SetTitleHint("已回到主界面：按 OK 开始新一局（角色 / 人数都按现在选的来）");
            ExportLogs();      // 幂等：本轮有记录就落盘，下一会话由 StartAll + _logsExported=false 重新开一段
            Debug.Log("[Boot] 已返回主界面：世界已停 · 输入槽位与骨骼绑定已释放 · 表现层已复位（下一次开始 = 新会话）");
        }

        /// <summary>
        /// 跳过结算演出。M5 的 ResultStage 没有 Skip()（HANDOFF §6 缺口 1），而本任务不允许改 Presentation，
        /// 于是按 UI_NOTES §6.4 的接线办法：Tick(10s) 把 elapsed 推过 0.45+4.6s 让 Done 立刻为真。
        /// </summary>
        /// <summary>
        /// 跳过结算演出。现在 ResultStage 有跳过入口（Skip()）：直接长满 + 镜头到位 + 立刻可点，
        /// 不再靠"推 10 秒"——那个办法在 M7 之后失效了（Tick 按 resultStage.js 217 行把单帧 dt 钳到 0.05s，
        /// 推 10 秒只会推进 0.05 秒，按钮点了像没反应）。
        /// </summary>
        private void SkipStage()
        {
            if (_state != BootState.Finished) return;
            if (_presenter == null || _presenter.ResultStage == null) return;

            _presenter.ResultStage.Skip();
            _ui.SetResultSettled(true);
            Debug.Log("[Boot] 跳过结算演出（ResultStage.Skip()）");
        }

        // ------------------------------------------------------------------
        // 人数 / 数组 / 日志
        // ------------------------------------------------------------------

        private void ApplyPlayerCount(int count)
        {
            int n = ClampPlayerCount(count);
            if (n == _playerCount)
            {
                _ui.SetPlayerCount(n);   // 幂等：UI 可能已经先切了布局
                return;
            }
            // 只在标题页态换人：启动中 / 待举手 / 局内 / 结算页都不换（后三者世界层也会拒绝）
            if (_state != BootState.Idle && _state != BootState.Cancelled && _state != BootState.Failed) return;
            if (_world != null && _world.IsPlaying) return;

            _camera.End();          // 换人数会重建槽位：旧画面先退回占位，下一次启动再按新槽位数注入
            DisposeSlots();
            _playerCount = n;
            if (_world != null) _world.ChangePlayerCount(n);
            if (_presenter != null) _presenter.SetPanes(n);
            _ui.SetPlayerCount(n);
            EnsurePoseArrays();      // 长度必须与真人数一致（HUD 按 poses.Length 判断 2P 是否有数据）
            RebuildLogs();
            Debug.Log("[Boot] 人数切换为 " + n + "（世界 / 分屏 / UI / 输入槽位 / 日志目录已同步）");
        }

        private void RebuildLogs()
        {
            if (_logs != null)
            {
                ExportLogs();
                _logs = null;
            }
            _logs = new PoseLogSlots(_playerCount);
            _logsExported = false;
            _ui.BindPoseLog(_logs.Log(0));
        }

        private void EnsurePoseArrays()
        {
            int n = _playerCount;
            if (_signals == null || _signals.Length != n) _signals = new PoseSignal[n];
            if (_poses == null || _poses.Length != n) _poses = new PoseDebug[n];
            ClearPoseArrays();
        }

        private void ClearPoseArrays()
        {
            if (_signals != null)
            {
                for (int i = 0; i < _signals.Length; i++) _signals[i] = default(PoseSignal);
            }
            if (_poses != null)
            {
                for (int i = 0; i < _poses.Length; i++) _poses[i] = PoseDebug.Empty();
            }
        }

        // ------------------------------------------------------------------
        // 输入源
        // ------------------------------------------------------------------

        /// <summary>
        /// 建每个槽位的输入源。devKeyboard = false 是**产品路径**（只有 SDK 骨骼）；
        /// true 只由 EnterKeyboardMode（编辑器开发键盘）调用。
        /// </summary>
        private void CreateSlots(bool devKeyboard)
        {
            DisposeSlots();
            int n = _playerCount;

            // 新会话 = 全新绑定表（旧会话的 track id 不能继承：SDK 的 PersonId 会复用）。
            _binder = new PoseBinder(n, PoseBindTuning.Create(
                GameConfig.Pose.BindLossMs,
                GameConfig.Pose.BindConfirmFrames,
                GameConfig.Pose.MinShoulderSpan,
                GameConfig.Pose.MinVisibility));
            _bindSeen = new int[n];
            for (int k = 0; k < n; k++) _bindSeen[k] = -1;
            _bindIdleReported = false;

            _slots = new PoseSlot[n];
            for (int i = 0; i < n; i++)
            {
                _slots[i] = devKeyboard
                    ? PoseSlot.CreateDevKeyboard(i, n)
                    : PoseSlot.CreateSdk(i, n, _binder);
                if (_slots[i] == null)
                {
                    Debug.LogError("[Boot] 建输入源失败 slot" + i + "：返回 null");
                    continue;
                }
                if (!_slots[i].HasSource)
                {
                    Debug.LogWarning("[Boot] slot" + i + " 没有输入源：" + _slots[i].UnavailableReason);
                }
            }
        }

        private void ResetSlots()
        {
            if (_slots == null) return;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] == null) continue;
                try
                {
                    _slots[i].Reset();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Boot] 重置输入源 slot" + i + " 失败：" + e.GetType().Name + ": " + e.Message);
                }
            }
        }

        private void DisposeSlots()
        {
            if (_slots == null) return;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] == null) continue;
                try
                {
                    _slots[i].Dispose();   // 归还 SDK 骨骼句柄
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Boot] 释放输入源 slot" + i + " 失败：" + e.GetType().Name + ": " + e.Message);
                }
                _slots[i] = null;
            }
            _slots = null;
            _binder = null;          // 绑定表随槽位一起作废（下次 BeginBoot 会新建一份）
        }

        // ------------------------------------------------------------------
        // 六步判据
        // ------------------------------------------------------------------

        private bool ProviderPresentAny()
        {
            if (_slots == null) return false;
            for (int i = 0; i < _slots.Length; i++)
            {
                PoseSlot slot = _slots[i];
                if (slot != null && slot.SdkProviderPresent) return true;
            }
            return false;
        }

        /// <summary>是否已经收到「帧」（哪怕这一帧 0 人）。判据是 PoseDebug.Reason 的取值。</summary>
        private bool FrameArrived()
        {
            if (_slots == null) return false;
            for (int i = 0; i < _slots.Length; i++)
            {
                PoseSlot slot = _slots[i];
                if (slot == null || !slot.HasSource) continue;
                PoseDebug debug = slot.Debug;
                if (debug.Seen || debug.PersonCount > 0) return true;
                if (IsFrameReason(debug.Reason)) return true;
            }
            return false;
        }

        private bool PersonDetected()
        {
            if (_slots == null) return false;
            for (int i = 0; i < _slots.Length; i++)
            {
                PoseSlot slot = _slots[i];
                if (slot == null || !slot.HasSource) continue;
                PoseDebug debug = slot.Debug;
                if (debug.Seen || debug.PersonCount > 0) return true;
            }
            return false;
        }

        /// <summary>有槽位拿不到输入源（SDK 申请失败）：产品路径必须走失败卡片，不能假装还能玩。</summary>
        private bool AnySlotUnavailable(out string reason)
        {
            reason = "";
            if (_slots == null)
            {
                reason = "无输入源";
                return true;
            }
            for (int i = 0; i < _slots.Length; i++)
            {
                PoseSlot slot = _slots[i];
                if (slot == null)
                {
                    reason = "slot" + i + " 为空";
                    return true;
                }
                if (!slot.HasSource)
                {
                    reason = string.IsNullOrEmpty(slot.UnavailableReason) ? "未知原因" : slot.UnavailableReason;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Reason 落在「拿到了帧」的取值里：空串（正常）/ no-pose / one-person / low-shoulder / low-arm / infer-error:*，
        /// 以及绑定侧的 bind-lost / no-candidate / bind-claimed（骨骼帧是好的，只是"那个人"不在这帧里 / 还没绑上）。
        /// sdk-no-frame / sdk-unavailable / sdk-no-handle 说明帧还没来，不算。
        /// </summary>
        private static bool IsFrameReason(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return true;
            if (reason == PoseSourceBase.ReasonNoPose) return true;
            if (reason == PoseSourceBase.ReasonOnePerson) return true;
            if (reason == PoseSourceBase.ReasonLowShoulder) return true;
            if (reason == PoseSourceBase.ReasonLowArm) return true;
            if (reason == PoseSourceBase.ReasonBindLost) return true;
            if (reason == PoseSourceBase.ReasonNoCandidate) return true;
            if (reason == PoseSourceBase.ReasonBindClaimed) return true;
            return reason.StartsWith(PoseSourceBase.ReasonInferError, StringComparison.Ordinal);
        }

        private string UnavailableDetail()
        {
            if (_slots == null) return "无输入源";
            for (int i = 0; i < _slots.Length; i++)
            {
                PoseSlot slot = _slots[i];
                if (slot == null) continue;
                if (!string.IsNullOrEmpty(slot.UnavailableReason)) return slot.UnavailableReason;

                // SDK 侧的原始报错（句柄申请失败 / 帧解码失败）比 reason 字符串更能定位现场问题
                if (!string.IsNullOrEmpty(slot.TransportError)) return slot.TransportError;
            }
            return PoseSourceBase.ReasonSdkUnavailable;
        }

        // ------------------------------------------------------------------
        // 小工具
        // ------------------------------------------------------------------

        private float HeadingDegrees(int slot)
        {
            if (_world == null) return float.NaN;
            IReadOnlyList<ISnake> players = _world.Players;
            if (players == null || slot < 0 || slot >= players.Count) return float.NaN;
            ISnake player = players[slot];
            if (player == null) return float.NaN;
            return player.Heading * Mathf.Rad2Deg;   // 世界层用弧度（y 向下、正角顺时针），日志列用度
        }

        private static string StateName(WorldState state)
        {
            if (state == WorldState.Playing) return LogStatePlaying;
            if (state == WorldState.Finished) return LogStateFinished;
            return LogStateReady;
        }

        private static int ClampPlayerCount(int count)
        {
            return count >= 2 ? 2 : 1;
        }

        private static float Seconds(float milliseconds)
        {
            return milliseconds * 0.001f;
        }
    }
}
