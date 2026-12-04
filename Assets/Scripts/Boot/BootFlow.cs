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

        /// <summary>世界还在 Ready，等本阶段的相机画面与真人举手。</summary>
        Ready = 3,

        /// <summary>对局中。</summary>
        Playing = 4,

        /// <summary>本局结束，结算页显示中。</summary>
        Finished = 5,

        /// <summary>玩家取消启动，回标题页。</summary>
        Cancelled = 6,

        /// <summary>
        /// 准备完成、选角屏显示中（UI-v2 第 8 屏）：世界还在 Ready，两位都确定（或遥控器 OK）后才发车。
        /// 返回键回 <see cref="Ready"/>（已选保留）。
        /// </summary>
        Selecting = 7,

        /// <summary>
        /// **选择模式页显示中**（主页「任意键」之后的第一屏）：本地状态，不启动相机、不动世界。
        ///   · Choose 态（默认）：两张模式卡，焦点在卡上；
        ///   · Count 态：卡上展开人数选择器（←/→ 切 1 人 / 2 人）；
        ///   · 返回：Count → Choose、Choose → Idle（主页）；
        ///   · 确定人数（OK）→ 写模式与人数 → <see cref="Booting"/>（六步 → 准备页）。
        /// 与 <see cref="Idle"/> 的区别只在「玩家停在哪一屏」：两者都允许换人数，
        /// 都不允许在局内改（见 <see cref="IsTitleState"/>）。
        /// </summary>
        ModeSelect = 8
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
    ///   · 正式准备只接受本阶段的新画面与同侧独占姿态；只有明确开启的 AI 代玩可跳过举手。
    /// </summary>
    internal sealed class BootFlow
    {
        // ---- 体感日志的 state 列用静态字符串（PoseLog 的指纹比较按字符串值比，不能每帧 new）----
        private const string LogStateReady = "ready";
        private const string LogStatePlaying = "playing";
        private const string LogStateFinished = "finished";

        // ---- [ReadyGate] 发车读数的 startReason 取值（准备阶段唯一的"为什么发车"证据）----
        /// <summary>还没到发车条件，继续等。</summary>
        private const string LogGateWait = "wait";
        /// <summary>正常发车：进度条满 + 已绑定（单人 1P / 双人两人）。</summary>
        private const string LogGateNormal = "normal";
        /// <summary>2P 宽限到点：1P 已就绪、2P 未就绪 → AI 接管 2P。</summary>
        private const string LogGateAi = "ai";

        /// <summary>「AI 代玩」开启：两个槽位都视为已就绪，直接发车（不举手、不等绑定、不走 3s 宽限）。</summary>
        private const string LogGateAiPlay = "aiplay";
        /// <summary>[ReadyGate] 日志的常规节流（0.1s 一行；发车那一帧不受节流限制）。</summary>
        private const float LogGateIntervalSec = 0.1f;

        /// <summary>
        /// ⑥「初始化姿态识别」的等待上限（秒）：到点还没识别到人 → 失败卡片 + 遥控器「重新尝试」，
        /// **不再无限等**（真机报告的「卡在 ⑥、只有秒数在涨」就是缺了这条兜底）。
        /// 为什么不用 GameConfig.Boot.ModelTimeoutMs（70s）：⑥ 等的其实是「人站进画面」，玩家看不到任何
        /// 进度就盯 70 秒只会以为游戏死了；10 秒足够一个人从沙发走到镜头前。完整链路（含 70s 的 ② 硬超时）
        /// 不受影响。
        /// </summary>
        private const float InitTrackingTimeoutSec = 10f;

        /// <summary>⑥ 等待期间每隔这么多秒写一行 `[Boot][6]` 诊断（人数 / 失败原因 / 骨骼租约），供真机排查。</summary>
        private const float InitTrackingDiagSec = 2f;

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

#if UNITY_EDITOR
        /// <summary>
        /// 编辑器自测标记：`Temp/&lt;name&gt;` 存在即视为开（与 <see cref="DevNoPersonMarker"/> 同一套约定）。
        /// 只在编辑器里编译；打包产物里这个函数不存在，产品路径零影响。
        /// </summary>
        private static bool DevFileMarker(string name)
        {
            try { return System.IO.File.Exists("Temp/" + name); }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// 编辑器自测钩子：`Temp/dev-noperson.on` 存在时，⑥ 一律当作「还没识别到人」。
        /// 用途：没有真人 / 没有 SDK 也能验收「⑥ 等满 <see cref="InitTrackingTimeoutSec"/> 秒 → 失败卡片 +
        /// 「重新尝试」」这条兜底；与 Temp/dev-raise.on 同一套约定。
        /// 整段包在 #if UNITY_EDITOR 里，打包后不存在（产品路径零影响）。
        /// </summary>
        private static bool DevNoPersonMarker
        {
            get
            {
                try { return System.IO.File.Exists("Temp/dev-noperson.on"); }
                catch (Exception) { return false; }
            }
        }
#endif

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
        /// 本局模式（<see cref="GameWorld.ModeNormal"/> = 普通 / <see cref="GameWorld.ModeDemon"/> = 大魔王）。
        /// 由**选择模式页**确定（<see cref="RequestModeStart"/>），在每局 Start 之前写进
        /// <see cref="GameWorld.Mode"/>；跨局保留（再来一局还是同一个模式），回主页 / 换模式才改。
        /// v1 的差异 = 只有大魔王 + 单人的局才计分（<see cref="DemonScore.ShouldScore"/>），局内规则不变。
        /// </summary>
        private string _mode = GameWorld.ModeNormal;

        /// <summary>
        /// 大魔王存档的落盘实现（PlayerPrefs）。**座位 → 存档槽**的映射不在这里 ——
        /// 那层在 <see cref="DemonStore"/>：角色写 <c>poseSnakeDemon.&lt;accountId&gt;.&lt;userId&gt;.*</c>，
        /// 游客只写进程内存（退出即清零，按用户口径不转正）。
        /// 每局结算按座位各写一次（<see cref="TickResult"/>，那里每局只进一次），绝不每帧读写。
        /// </summary>
        private readonly IDemonStore _demonDisk = new PlayerPrefsDemonStore();

        /// <summary>
        /// 「AI 代玩」开关（**标题页**，存档键 <c>poseSnakeAiPlay</c>，默认关；单人 / 双人都生效）：
        /// 开 = 准备阶段两个槽位都视为已就绪（不举手、进度条直接满、不等绑定，直接发车）
        ///      + 局内对本局**所有玩家槽位**调用 <see cref="GameWorld.EnableAiTakeover"/>（难度=中）；
        /// 关 = 与加这个开关之前完全一致（举手 1.5s → 绑定 → 发车；双人 3s 宽限那条路径原样保留）。
        /// 只由标题页切换，跨局保留；切换后**下一局开始**即按新值走（不需要重启）。
        /// </summary>
        private bool _aiPlay;

        /// <summary>本准备阶段是否已经打过「AI 代玩：自动就绪」那一行日志（每个准备阶段只写一次）。</summary>
        private bool _aiPlayReadyLogged;

        /// <summary>
        /// 结算页「举手重开」的时间闸门：结算页出现后 1s 内不接受举手，之后举手已确认（= 开局的同一判据
        /// PoseDebug.RaiseConfirmed）就等同于点「再来一局」。每进一次结算页 Reset 一次。
        /// </summary>
        private readonly RoundRaiseRestart _resultRaise = new RoundRaiseRestart();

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

        /// <summary>这一轮是否已经报过「局内画面里还有别人，但绑定不换人」（每个会话只报一次，作为日志证据）。</summary>
        private bool _bindHoldLogged;


        private BootState _state = BootState.Idle;
        private BootStage _stage = BootStage.None;
        private float _stageElapsed;
        private float _readyElapsed;
        /// <summary>⑥ 等待期间 `[Boot][6]` 诊断的节流计时（每 <see cref="InitTrackingDiagSec"/> 秒一行）。</summary>
        private float _stageDiagSec;
        private float _providerWaitElapsed;
        private bool _keyboardMode;
        private bool _logsExported;
        private bool _disposed;

        // ------------------------------------------------------------------
        // 主页观战背景（方案 A：真跑一个观战世界）
        //   进主页 = 建一个 8 条全 AI / 无玩家 / 不计时 / 不结算的 GameWorld + 它自己的 ArenaPresenter
        //            （固定镜头、视野略宽），主页 UI 仍然是 ScreenSpaceOverlay 最上层；
        //   退主页 = Dispose 观战表现层 + 丢掉世界引用（下次进入重建一个**全新**的），并把对局相机恢复。
        //   对局世界 / 对局表现层全程没被换过，所以观战不可能把蛇 / 食物 / 相机状态带进对局；
        //   观战世界只被 TickHomeSpectator 推进，GameLoop 的对局帧序一个字都没改。
        // ------------------------------------------------------------------

        /// <summary>观战世界（null = 不在主页 / 已销毁）。</summary>
        private GameWorld _homeWorld;
        /// <summary>观战表现层（自己的相机 / 网格 / 粒子 / 飘字；Dispose 时整棵销毁）。</summary>
        private ArenaPresenter _homePresenter;
        /// <summary>观战世界累计真实时间（秒；只喂观战世界的 Tick / 动画）。</summary>
        private float _homeTime;
        /// <summary>观战世界创建 / 销毁计数（生命周期验收主读数：现场数 = 创建 − 销毁，恒 0 或 1）。</summary>
        private int _homeCreated;
        private int _homeDestroyed;
        /// <summary>1s 一行的 [Home] 性能窗口（帧 ms / 观战段自身 ms / DC / VTX）。</summary>
        private float _homeLogSec;
        private int _homeFrameCount;
        /// <summary>去掉建场 / 域重载 hitch（&gt;100ms）之后的稳定帧数（平均帧 ms 的分母）。</summary>
        private int _homeStableFrames;
        /// <summary>本窗口里 &gt;100ms 的 hitch 帧数（编辑器建场专属，单列出来解释 max）。</summary>
        private int _homeHitchFrames;
        private float _homeFrameSumMs;
        private float _homeFrameMaxMs;
        private float _homeSelfSumMs;
        private float _homeSelfMaxMs;
        /// <summary>Profiler 采样器（Draw Calls / Vertices；取不到时 [Home] 行写 -1，不影响渲染）。</summary>
        private Unity.Profiling.ProfilerRecorder _homeDc;
        private Unity.Profiling.ProfilerRecorder _homeVtx;
        private bool _homeRecordersStarted;
        /// <summary>观战固定镜头的视野倍率（1.25 = 比常规单屏大 25%，能同时看到几条蛇互咬）。</summary>
        private const float HomeCameraSpanMul = 1.25f;
        /// <summary>对局相机是否被观战"借走"（借走 = 主页期间关掉，避免两套相机同时出画）。</summary>
        private bool _matchCamerasOff;

#if UNITY_EDITOR
        // ---- 编辑器自测钩子（Temp/dev-home-*.on 标记；打包后整段不存在）----
        private float _devHomeCycleSec;
        private int _devHomeCycles;
        private bool _devHomeCycleDone;
        private bool _devHomeSelectPicked;
        private bool _devHomeHoldLogged;
#endif

        /// <summary>
        /// 准备阶段的发车闸门：单人 = 1P 就绪即发车；双人 = 两人就绪，或 1P 就绪后给 2P 3 秒宽限
        /// （超时 → 照常发车，2P 由 AI 接管）。计时锚点是「1P 完成准备的这一刻」，不是进入准备画面。
        /// </summary>
        private ReadyStartGate _readyGate;

        /// <summary>
        /// [ReadyGate] 日志的节流计时（0.1s 一行；发车那一帧必打一行带 startReason）。
        /// 为什么要有：卡片进度条与发车判据必须能用**同一行日志**对照 ——
        /// 「发车那一帧 fill 是 0.9x 还是 1.00」是「进度条没走完就进游戏」这类 bug 的唯一硬证据，不能靠看画面猜。
        /// </summary>
        private float _readyGateLogSec;

        private readonly ReadySkeletonSample _readySkeleton = new ReadySkeletonSample();
        private readonly bool[] _readyVisibleTarget = new bool[2];
        private long _lastReadyCameraPair;

        /// <summary>
        /// 本会话是否已经把 2P 交给 AI（1P 就绪 3 秒后 2P 仍未准备时置 true）。
        /// 一旦接管，本会话的「再来一局」也保持（2P 不在场，下一局不该突然变回体感）；
        /// 回标题页 / 重新启动 = 新会话，清掉。单人模式永远为 false。
        /// </summary>
        private bool _p2AiTakeover;

        /// <summary>
        /// 选角阶段要付给 <see cref="StartRound"/> 的 2P AI 接管标记：进选角那一刻的 _p2AiTakeover 快照。
        /// 为什么单独存：选角期间玩家可能在按返回 / 遥控器，_p2AiTakeover 不能被这几帧的其它逻辑改掉。
        /// </summary>
        private bool _selectP2AiTakeover;
        private bool _selectP2Optional;   // 空席由 AI 控制，不是玩家已选


        // ---- UI 事件先落成 flag，下一帧开始处统一处理（UI 在 ui.Tick 末尾抛事件，不能在 ui.Tick 里重入 presenter）----
        private bool _pendingStart;
        private bool _pendingKeyboard;
        private bool _pendingCancel;
        private bool _pendingRetry;
        private bool _pendingRestart;
        private bool _pendingSkip;
        private bool _pendingLeave;
        private bool _pendingSelectConfirm;
        private bool _pendingSelectBack;
        private bool _pendingReadyBack;
        private int _selectP1 = -1;
        private int _selectP2 = -1;
        private bool _hasPendingPlayerCount;
        private int _pendingPlayerCount;
        private bool _hasPendingMode;
        private int _pendingMode;
        private bool _hasPendingAiPlay;
        private bool _pendingAiPlay;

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
            // 启动读档：设置版本迁移（v2 = 「撞墙即死」默认值从会死改成不死）。
            // 必须在这里清一次老存档：装过旧版的设备里 poseSnakeWallLethal 还存着 1，只改缺键默认值对它无效。
            // 幂等；更早的设置面板 Build 首次读该开关时也会自动兜底跑一次（见 CollisionRules.PlayerWallLethal）。
            CollisionRules.MigrateSettingsIfNeeded();
            // 「AI 代玩」：存档里的值在这里载入（缺键 = 关，旧存档天然兼容），并同步到标题页开关显示。
            // 事件只挂一次（UiRoot 不转发这一只，见 TitleScreen.AiPlayToggled 的说明）；Dispose 里解绑。
            _aiPlay = PoseSettingsStore.Current.AiPlay;
            if (_ui.Title != null)
            {
                _ui.SetAiPlayMode(_aiPlay);            // 老标题页的开关显示同步（选模式页没有这只开关）
                _ui.Title.AiPlayToggled += RequestAiPlayMode;
            }
            // 选择模式页的唯一出口：一次带回「模式 + 人数」（原来「人数卡」的 PlayerCountChosen +
            // StartRequested 两条链已经合并进这一只事件）。只置 flag，下一帧 ProcessRequests 统一落地。
            _ui.ModeChosen += RequestModeStart;
            // 暂停层「返回主界面」只有一个出口，且事件只置 flag（下一帧 ProcessRequests 统一处理），
            // 所以直接在构造里挂；GameLoop 不需要再认识这个事件。
            _ui.LeaveToTitleRequested += RequestLeaveToTitle;
            // 选角屏（UI-v2 第 8 屏）两个出口：都只置 flag，下一帧 ProcessRequests 统一落地。
            _ui.SelectConfirmed += RequestSelectConfirmed;
            _ui.SelectBackRequested += RequestSelectBack;
            // 准备页（等举手）按返回 → 回**选择模式的 Choose 默认态**（返回层级：准备(2) → 选择模式(1)）。
            _ui.ReadyBackRequested += RequestReadyBack;
            // 大魔王存档的落盘实现先绑上，再同步一次身份（同步读平台账号 → 座位存档槽 → 旧档迁移）。
            // 顺序不能反：SyncIdentity 里要按身份把两个座位的槽绑好，否则第一帧的读档读到"游客槽"。
            DemonStore.Bind(_demonDisk);
            // 云存档：绑传输实现（正式运行 = 真机 SDK 的 Get/SetGameSave；编辑器里放 Temp/dev-cloud.on
            // 就换成内存假云端，不开 SDK 也能看完整时序）。必须排在 SyncIdentity 之前 ——
            // 第一次身份同步就要发「启动 + 选中角色后拉一次」的那个 GetGameSave。
            CloudSaveRuntime.Bind(CloudSaveDebug.CreateStore());
            SyncIdentity();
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
                    case BootState.Selecting:
                        return HudPhase.CameraReady;   // 选角仍是"准备阶段"：世界没开，HUD 收着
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
#if UNITY_EDITOR
            // 编辑器自测标记：截图 / 生命周期验收时把主页"钉住"，别让 GameLoop 的 1.5s 自动开局把首屏顶掉
            // （产品构建里没有这个标记，也没有这段代码）。
            if (DevFileMarker("dev-home-hold.on"))
            {
                if (!_devHomeHoldLogged)
                {
                    _devHomeHoldLogged = true;
                    Debug.Log("[Home] 开发标记 Temp/dev-home-hold.on：忽略开局请求，主页观战保持（仅编辑器）");
                }
                return;
            }
#endif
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

        /// <summary>选角屏「开始游戏」（两位都确定）→ 下一帧发车。</summary>
        public void RequestSelectConfirmed(int p1, int p2)
        {
            _selectP1 = p1;
            _selectP2 = p2;
            _pendingSelectConfirm = true;
        }

        /// <summary>选角屏返回键 → 下一帧回准备页（已选保留）。</summary>
        public void RequestSelectBack()
        {
            _pendingSelectBack = true;
        }

        /// <summary>
        /// 准备页（等举手）返回键 → 下一帧回**选择模式的 Choose 默认态**（人数不保留、选择器收起、
        /// 焦点回模式卡）。只置 flag：清举手进度 / 释放绑定 / 停世界都要在 ProcessRequests（ui.Tick 之外）里做。
        /// </summary>
        public void RequestReadyBack()
        {
            _pendingReadyBack = true;
        }

        /// <summary>
        /// 选择模式页按 OK 确定「模式 + 人数」（<paramref name="mode"/>：0 = 普通 / 1 = 大魔王）。
        /// 落地顺序与「人数卡 → 启动」原来那条链一致，只是两个值同一帧到：
        ///   ① 先写模式（<see cref="_mode"/>，并立刻写进世界的标记）；
        ///   ② 再写人数（<see cref="ApplyPlayerCount"/>：世界 / 分屏 / UI / 输入槽位 / 日志目录同步）；
        ///   ③ 最后请求启动（<see cref="BeginBoot"/> → 六步 → 准备页）。
        /// 只置 flag，下一帧 <see cref="ProcessRequests"/> 按上面的顺序统一落地。
        /// </summary>
        public void RequestModeStart(int mode, int players)
        {
            _pendingMode = mode >= 1 ? 1 : 0;
            _hasPendingMode = true;
            _pendingPlayerCount = players;
            _hasPendingPlayerCount = true;
            _pendingStart = true;
        }

        /// <summary>标题页人数卡片（遥控器聚焦后 OK）。</summary>
        public void RequestPlayerCount(int count)
        {
            _pendingPlayerCount = count;
            _hasPendingPlayerCount = true;
        }

        /// <summary>
        /// 标题页「AI 代玩」开关（默认关）。只置 flag，下一帧 <see cref="ProcessRequests"/> 统一落地：
        /// 存档 / 标题页显示立刻更新，发车判据与 AI 接管在**下一局开始**时按新值走（当前局不受影响）。
        /// </summary>
        public void RequestAiPlayMode(bool on)
        {
            _pendingAiPlay = on;
            _hasPendingAiPlay = true;
        }

        /// <summary>把上一帧攒下的 UI 事件统一落地（GameLoop 每帧第一件事调）。</summary>
        public void ProcessRequests()
        {
            if (_disposed) return;

            // 身份优先：账号 / 角色 / 座位绑定会变（登录、换角色、平台选角回来），
            // 每帧先落一次，后面的存档读取与结算都按最新身份走。
            SyncIdentity();

            SyncModePageState();

            // 主页观战背景的启停：与上面同一份"玩家停在哪一屏"的判断（主页三态 + 不在选模式页）。
            SyncHomeSpectator();

            // 模式必须排在人数之前：ApplyPlayerCount 会重建槽位 / 日志，模式只是一行标记，
            // 但「先定模式再定人数」与玩家在界面上的操作顺序一致（先选模式、后选人数）。
            if (_hasPendingMode)
            {
                int mode = _pendingMode;
                _hasPendingMode = false;
                _pendingMode = 0;
                ApplyMode(mode);
            }

            if (_hasPendingPlayerCount)
            {
                int count = _pendingPlayerCount;
                _hasPendingPlayerCount = false;
                _pendingPlayerCount = 0;
                ApplyPlayerCount(count);
            }

            if (_hasPendingAiPlay)
            {
                bool on = _pendingAiPlay;
                _hasPendingAiPlay = false;
                _pendingAiPlay = false;
                ApplyAiPlayMode(on);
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
            if (_pendingSelectConfirm)
            {
                _pendingSelectConfirm = false;
                if (_state == BootState.Selecting && _selectP1 >= 0
                    && (_playerCount < 2 || _selectP2Optional || _selectP2 >= 0))
                {
                    Debug.Log("[Boot] 选角确认：1P=" + _selectP1 + " 号格 · 2P=" + _selectP2 + " 号格 → 发车"
                        + (_selectP2AiTakeover ? "（2P 由 AI 接管）" : string.Empty));
                    StartRound(_selectP2AiTakeover);
                }
            }
            if (_pendingSelectBack)
            {
                _pendingSelectBack = false;
                if (_state == BootState.Selecting) BackToReadyFromSelect();
            }
            if (_pendingReadyBack)
            {
                _pendingReadyBack = false;
                if (_state == BootState.Ready) BackToModeFromReady();
            }
        }

        /// <summary>
        /// 把「玩家停在哪一屏」同步进状态机：主页（Idle / Cancelled / Failed）⇄ 选择模式（ModeSelect）。
        /// 为什么要有：<see cref="BootState.ModeSelect"/> 是一个**纯界面态**（不动相机、不动世界），
        /// 但「能不能换人数」这类判断要认它（见 <see cref="IsTitleState"/>）；
        /// 由 UI 的 <c>OnModePage</c> 反推，不新增事件，也不会与 Boot 自己的落点打架（只在这四个态之间翻）。
        /// </summary>
        private void SyncModePageState()
        {
            bool onMode = _ui != null && _ui.OnModePage;
            if (onMode)
            {
                if (_state == BootState.Idle) _state = BootState.ModeSelect;
                return;
            }
            if (_state == BootState.ModeSelect) _state = BootState.Idle;
        }

        // ------------------------------------------------------------------
        // 身份：账号 → 角色 → 座位 → 存档槽
        // ------------------------------------------------------------------

        /// <summary>
        /// 每帧一次的身份同步（<see cref="ProcessRequests"/> 开头 + 构造末尾各调一次）：
        ///   ① <see cref="IdentityService.Poll"/>：拉平台通知（AccountChanged / RolesLoaded / RoleSelected /
        ///      RoleSelectionState），首帧还会同步读一次账号（<c>GetPlatformAccountInfo</c>）；读不到 = 游客；
        ///   ② 座位 → 存档槽重绑（<see cref="DemonStore.SyncSeats"/>）：角色写 <c>poseSnakeDemon.&lt;acct&gt;.&lt;userId&gt;.*</c>，
        ///      游客写进程内存（绝不落盘）；
        ///   ③ 旧档迁移（<see cref="DemonStore.MigrateLegacyOnce"/>）：**账号 + 至少一个角色就绪**时做一次，
        ///      迁到该账号的第一个角色槽，迁完打标记；游客态不迁移、连标记也不写；
        ///   ④ 云存档（<see cref="CloudSaveRuntime.OnIdentity"/>）：游客 / 无角色**一次云调用都不发**；
        ///      换账号或首次就绪 → 拉一次 <c>GetGameSave</c>；刚选中角色而上次拉取失败 → 再拉一次。
        /// 幂等、不抛；只有身份 / 座位真的变了才有日志（每帧成本 = 一次通知轮询 + 两次字符串比较）。
        /// </summary>
        private void SyncIdentity()
        {
            bool identityChanged = IdentityService.Poll();
            bool slotsChanged = DemonStore.SyncSeats();
            DemonStore.MigrateLegacyOnce();
            // 云存档排在迁移之后：旧档刚迁进角色槽的话，这一次拉取就能把"本地老档 vs 云档"一起合并掉
            CloudSaveRuntime.OnIdentity(IdentityService.Current, IdentityService.Roles, identityChanged || slotsChanged);
            if (identityChanged || slotsChanged) Debug.Log("[Identity] 座位：" + DescribeSeats());
        }

        /// <summary>两个座位的一行读数（日志用）：<c>P1=小明(userId=1001) · P2=游客（内存档）</c>。</summary>
        private static string DescribeSeats()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(64);
            for (int i = 0; i < IdentityService.MaxSeats; i++)
            {
                if (i > 0) sb.Append(" · ");
                RoleRef role = IdentityService.RoleOf(i);
                if (role == null) sb.Append("P").Append(i + 1).Append("=游客（内存档）");
                else sb.Append("P").Append(i + 1).Append('=').Append(role);
            }
            return sb.ToString();
        }

        /// <summary>标题态 = 还没进对局、而且允许改人数的几个态（含选择模式页）。</summary>
        private bool IsTitleState()
        {
            return _state == BootState.Idle || _state == BootState.Cancelled
                || _state == BootState.Failed || _state == BootState.ModeSelect;
        }

        // ------------------------------------------------------------------
        // 每帧：采样 → 启动/待举手 → 结算
        // ------------------------------------------------------------------

        /// <summary>
        /// 逐槽位采样（TECH_DESIGN 4.4 的第 3 步）。realDt 是真实帧间隔：举手计时 / 丢失保持 / 速度平滑都按它推进，
        /// 顿帧与暂停都不得拉长（暂停时照样采样，世界层不调 Tick 就不会动）。
        /// </summary>
        private PoseSlot[] _shopSlots;
        private readonly PoseDebug[] _shopPoses = { PoseDebug.Empty(), PoseDebug.Empty() };

        private void SampleShopInput(float dt)
        {
            if (!_ui.ShopVisible || !IsTitleState()) { ReleaseShopInput(); return; }
            if (_shopSlots == null)
            {
                // Separate SDK lease and binder: entering the shop never starts a round or inherits a match's track ids.
                PoseBinder binder = new PoseBinder(2, PoseBindTuning.ProductDefault());
                binder.ReadySeatMode = true;
                _shopSlots = new PoseSlot[] { PoseSlot.CreateSdk(0, 2, binder), PoseSlot.CreateSdk(1, 2, binder) };
            }
            SkeletonFeed.BeginSharedSample();
            try
            {
                for (int i = 0; i < _shopSlots.Length; i++)
                {
                    PoseSlot slot = _shopSlots[i];
                    _shopPoses[i] = PoseDebug.Empty();
                    if (slot == null || !slot.HasSource) continue;
                    slot.Sample(dt); _shopPoses[i] = slot.Debug;
                }
            }
            finally { SkeletonFeed.EndSharedSample(); }
            _ui.ShopPoses = _shopPoses;
        }

        private void ReleaseShopInput()
        {
            if (_shopSlots == null) return;
            for (int i = 0; i < _shopSlots.Length; i++) if (_shopSlots[i] != null) _shopSlots[i].Dispose();
            _shopSlots = null; _ui.ShopPoses = null;
        }

        public void SampleInputs(float realDt) { SampleInputs(realDt, realDt); }

        internal void SampleInputs(float realDt, float evidenceDt)
        {
            // 云存档：每帧只推进「防抖计时 + 在飞请求的轮询」，没有改动时只是一次 bool 判断。
            // 必须排在下面两个早退之前 —— 没有输入源（标题页 / 启动失败）时，已经排队的写回也得推出去。
            CloudSaveRuntime.Tick(realDt);
            SampleShopInput(realDt);
            if (_signals == null || _poses == null) return;
            int n = _signals.Length;
            bool readySeats = _binder != null && n == 2
                && (_state == BootState.Booting || _state == BootState.Ready || _state == BootState.Selecting);
            bool strictReady = _state == BootState.Ready && !_aiPlay && !_keyboardMode;
            if (_binder != null)
            {
                _binder.ReadySeatMode = readySeats;
                _binder.StrictReadyMode = strictReady;
            }
            if (strictReady) _readySkeleton.Poll(evidenceDt, _camera.ReadyFresh);
            bool shared = readySeats && !strictReady;
            if (shared) SkeletonFeed.BeginSharedSample();
            try
            {
                for (int i = 0; i < n; i++)
                {
                    PoseSlot slot = (_slots != null && i < _slots.Length) ? _slots[i] : null;
                    if (slot == null || !slot.HasSource)
                    {
                        _signals[i] = default(PoseSignal);
                        _poses[i] = PoseDebug.Empty();
                        continue;
                    }

                    slot.SetReadySample(strictReady ? _readySkeleton : null);
                    _signals[i] = slot.Sample(realDt);
                    _poses[i] = slot.Debug;
                }
            }
            finally
            {
                if (shared) SkeletonFeed.EndSharedSample();
            }

            // 绑定状态的对外反馈（锁上 / 换人 / 丢了）只在变化时提示一次，不每帧刷屏
            if (_state != BootState.Ready && _state != BootState.Booting) ReportBinding(false);

            // 结算页「举手重开」必须挂在这里：GameLoop 只有 SampleInputs 是**每帧都调**的
            //（world.Tick / TickResult 在结算后都提前返回），所以"结算态也要推进"的逻辑只能挂这一处。
            TickResultRaise(realDt);
        }

        /// <summary>
        /// 结算页「举手重开」（文档：结算页保持举手约 1.5 秒即可重开）。
        /// 判据完全复用开局那套：任一槽位的 <see cref="PoseDebug.RaiseConfirmed"/>（= PoseSourceBase 里
        /// RaiseTimerSec ≥ Pose.RaiseHoldSec，和「准备开始」的举手进度条同一个量），本类不自己算姿态；
        /// 只额外加一道时间闸门 <see cref="RoundRaiseRestart"/>：结算页出现后 1s 内不接受举手（防误触，
        /// 防止玩家在结算瞬间还举着手直接跳过），过了闸且举手已确认 = 等同于点「再来一局」。
        /// </summary>
        private void TickResultRaise(float realDt)
        {
            if (_state != BootState.Finished) return;
            if (_poses == null) return;

            bool confirmed = false;
            int slot = -1;
            for (int i = 0; i < _poses.Length; i++)
            {
                if (!_poses[i].RaiseConfirmed) continue;
                confirmed = true;
                slot = i;
                break;
            }

            if (!_resultRaise.Tick(realDt, confirmed)) return;

            float elapsed = _resultRaise.ElapsedSec;
            _resultRaise.Reset();   // 先收闸门：本帧就发重开请求，别让随后几帧重复触发
            Debug.Log("[RaiseRestart] 举手重开：P" + (slot + 1) + " 举手已确认（≥" + GameConfig.Pose.RaiseHoldSec
                + "s）· 结算页已过 " + elapsed.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                + "s（前 " + RoundRaiseRestart.GuardSec + "s 不接受）→ 等同点「再来一局」");
            RequestRestart();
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
            int persons = 0;
            bool lostEvent = false;
            bool anySdk = false;
            string ids = "";

            for (int i = 0; i < _slots.Length && i < _bindSeen.Length; i++)
            {
                PoseSlot slot = _slots[i];
                if (slot == null || !slot.SdkMode) continue;
                anySdk = true;

                if (_poses != null && i < _poses.Length && _poses[i].PersonCount > persons)
                {
                    persons = _poses[i].PersonCount;
                }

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

            // 局内「不丢骨骼就不换人」的日志证据：画面里出现第二个人、但绑定 id 一个都没变时，报一次。
            // （选人只在 BoundId < 0 / 丢骨骼宽限期满 时才会发生 —— 见 PoseBinder 的 ①②③）
            if (!_bindHoldLogged && _state == BootState.Playing && boundCount > 0 && persons > boundCount)
            {
                _bindHoldLogged = true;
                Debug.Log("[Boot] 局内保持绑定：画面里 " + persons + " 人、只绑了 " + boundCount
                    + " 个槽位（" + ids + "），绑定 id 一律不换 —— 只有连续 " + GameConfig.Pose.BindLossMs
                    + "ms 没检测到绑定的人才会重新选人");
            }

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
                // 新流程：识别到人只是**候选**，真正绑定要等举手进度条满 1.5s；所以这里说的是"请举手"，
                // 而不是旧文案的"正在锁定"（旧文案会让玩家以为系统在忙、跟他没关系）。
                bool candidate = false;
                if (_poses != null)
                {
                    for (int i = 0; i < _poses.Length; i++)
                    {
                        if (_poses[i].Seen) { candidate = true; break; }
                    }
                }
                text = candidate
                    ? "已识别到玩家：请举手保持 " + HoldLabel() + " 秒（进度条满才锁定骨骼）"
                    : "未识别到玩家：请站进画面、上半身完整入镜";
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

            // 主页观战：先推进 / 渲染观战世界（它有自己的相机与网格，与对局表现层互不相干）。
            // 放在启动六步 / 待举手之前：同帧里"离开主页 → 销毁观战 → 进准备"的顺序才是先放手再换屏。
            TickDevHomeCycle(realDt);
            TickHomeSpectator(realDt);
            TickDevHomeMatch();

            if (_state == BootState.Booting) TickBootStages(realDt);
            else if (_state == BootState.Ready && !paused) TickReady(realDt);
            else if (_state == BootState.Selecting && !paused) TickSelecting(realDt);
        }

        /// <summary>
        /// 选角阶段（UI-v2 第 8 屏）：屏幕、光标、握拳、遥控器兜底全部由 <see cref="SelectScreen"/> 自己跑
        /// （它在 UiRoot.Tick 里拿到当帧 PoseDebug）；BootFlow 这里只做两件事：
        ///   · 兜底：万一选角屏被别处收起而状态还停在 Selecting，重新把它显示出来（不会静默卡住）；
        ///   · 日志：进 / 出各一行（[Select] 准备完成 → 弹出 / 确认 → 发车 / 返回 → 回准备）。
        /// </summary>
        private void TickSelecting(float realDt)
        {
            if (!_ui.SelectVisible)
            {
                _ui.ShowSelect(_playerCount, _selectP2Optional, _aiPlay);
                Debug.Log("[Select] 选角屏被收起但状态仍是 Selecting → 重新显示（兜底）");
            }
        }

        /// <summary>
        /// 相机取景：在姿态采样和准备闸门前更新本帧的有效图像证据。
        /// </summary>
        public void TickCamera(float realDt)
        {
            if (_disposed) return;
            _camera.Tick(realDt);
        }

        // ------------------------------------------------------------------
        // 主页观战背景（生命周期 / 每帧 / 性能读数）
        // ------------------------------------------------------------------

        /// <summary>
        /// 主页观战的启停判决（每帧 ProcessRequests 开头调，紧跟 <see cref="SyncModePageState"/>）：
        /// **主页真的显示中** = UI 不在选模式页，且状态机停在主页三态（Idle / Cancelled / Failed）。
        /// 主页之外（选模式页 / 启动六步 / 准备 / 对局 / 结算）一律销毁观战世界 ——
        /// 对局世界因此在结构上不可能拿到观战的蛇 / 食物 / 相机。
        /// </summary>
        private void SyncHomeSpectator()
        {
            if (_disposed) return;
            bool onHome = _ui != null && !_ui.OnModePage
                && (_state == BootState.Idle || _state == BootState.Cancelled || _state == BootState.Failed);
            if (onHome)
            {
                EnsureHomeSpectator();
            }
            else if (_homeWorld != null || _homePresenter != null)
            {
                StopHomeSpectator("离开主页 · 状态=" + _state);
            }
        }

        /// <summary>建观战世界（幂等：同一段主页停留只建一个）。失败时自己回滚，绝不让半套对象留下。</summary>
        private void EnsureHomeSpectator()
        {
            if (_disposed || _homeWorld != null) return;
            try
            {
                _homeWorld = new GameWorld(0);   // 无玩家配置：8 条全 AI（真人数 0 是观战专用档）
                _homeWorld.Start();              // Playing；TickCore 跳过单局时钟 → 不计时 / 不结算

                _homePresenter = new ArenaPresenter(_homeWorld);
                float logicalW;
                float logicalH;
                UiLayout.LogicalViewport(Screen.width, Screen.height, out logicalW, out logicalH);
                _homePresenter.SetViewport(logicalW, logicalH);
                _homePresenter.Build(null, UiKit.MainFont);
                _homePresenter.SetFixedCamera(true, HomeCameraSpanMul);   // 固定镜头：不跟随 / 不缩放 / 视野略宽
                _homePresenter.OnRoundRestart();

                Camera homeCam = _homePresenter.CameraRig.CameraAt(0);
                if (homeCam != null)
                {
                    Debug.Log("[Home] 固定镜头：cam=(" + F2(homeCam.transform.position.x) + "," + F2(homeCam.transform.position.y)
                        + ") orthoSize=" + F2(homeCam.orthographicSize) + "（视野高 "
                        + F2(homeCam.orthographicSize * 2f) + " 世界单位 · 不跟随 / 不缩放 / 不吸附）");
                }

                _homeTime = 0f;
                _homeCreated++;
                SetMatchCameras(false);   // 关掉对局相机：主页只让观战世界的相机出画
                StartHomeRecorders();
                ResetHomePerfWindow();

                Debug.Log("[Home] 观战世界创建 #" + _homeCreated + " · 世界#" + _homeWorld.GetHashCode()
                    + " · 蛇 " + _homeWorld.Snakes.Count + " 条（真人 " + _homeWorld.PlayerCount + " · 全 AI）"
                    + " · 食物 " + _homeWorld.Foods.Count + " · 固定镜头 ×" + F2(HomeCameraSpanMul)
                    + " · 逻辑视口 " + logicalW.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)
                    + "×" + logicalH.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)
                    + " · 现场观战世界数 " + HomeLiveCount + " · 创建/销毁 " + _homeCreated + "/" + _homeDestroyed);
            }
            catch (Exception e)
            {
                Debug.LogError("[Home] 观战世界创建失败：" + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
                StopHomeSpectator("创建失败回滚");
            }
        }

        /// <summary>
        /// 销毁观战世界（幂等）：先 Dispose 表现层（相机 / 网格 / 粒子 / 飘字整棵销毁），再丢世界引用，
        /// 最后恢复对局相机。**对局世界 / 对局表现层从不参与这一步**，所以对局状态一个字节都不会变。
        /// </summary>
        private void StopHomeSpectator(string reason)
        {
            if (_homeWorld == null && _homePresenter == null) return;
            int worldHash = _homeWorld != null ? _homeWorld.GetHashCode() : 0;
            try
            {
                if (_homePresenter != null) _homePresenter.Dispose();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Home] 观战表现层释放失败：" + e.GetType().Name + ": " + e.Message);
            }
            _homePresenter = null;
            _homeWorld = null;
            _homeDestroyed++;
            SetMatchCameras(true);
            ResetHomePerfWindow();
            Debug.Log("[Home] 观战世界销毁 #" + _homeDestroyed + " · 世界#" + worldHash + " · 原因=" + reason
                + " · 现场观战世界数 " + HomeLiveCount + " · 创建/销毁 " + _homeCreated + "/" + _homeDestroyed
                + " · 对局世界#" + (_world != null ? _world.GetHashCode() : 0) + "（未被触碰）");
        }

        /// <summary>现场观战世界数量（0 / 1；生命周期验收的主读数）。</summary>
        private int HomeLiveCount
        {
            get { return _homeWorld != null ? 1 : 0; }
        }

        /// <summary>
        /// 主页期间把对局表现层的两台战场相机关掉（相机不渲染 = 不抢画面），只留观战世界的相机；
        /// 恢复时用 <see cref="CameraRig.SetPanes"/> 一次性还原"该开哪几台 + 各自的屏幕矩形"
        /// （rect 依赖 enabled，直接改 enabled 会让对局相机停在整屏矩形上）。
        /// 只动相机开关，不销毁 / 不 Dispose 对局表现层 —— 对局世界与网格仍按原帧序在跑，进局即用。
        /// </summary>
        private void SetMatchCameras(bool on)
        {
            if (_presenter == null) return;
            if (on)
            {
                if (!_matchCamerasOff) return;
                _presenter.CameraRig.SetPanes(_presenter.Panes);
                _matchCamerasOff = false;
                return;
            }
            Camera c0 = _presenter.CameraRig.CameraAt(0);
            Camera c1 = _presenter.CameraRig.CameraAt(1);
            if (c0 != null) c0.enabled = false;
            if (c1 != null && !ReferenceEquals(c1, c0)) c1.enabled = false;
            _matchCamerasOff = true;
            Debug.Log("[Home] 对局相机已让位：cam0.enabled=" + (c0 != null ? (c0.enabled ? "1" : "0") : "-")
                + " · cam1.enabled=" + (c1 != null ? (c1.enabled ? "1" : "0") : "-")
                + "（关着 = 主页画面只有观战世界的相机）");
        }

        /// <summary>
        /// 观战世界的一帧：world.Tick（8 条 AI 真跑）→ ConsumeEvents（AI 互杀只出粒子）→ RenderFrame（固定镜头）。
        /// dt 同时用 realDt：主页没有暂停 / 顿帧 / 时间缩放，观战永远按真实时间推进。
        /// </summary>
        private void TickHomeSpectator(float realDt)
        {
            if (_homeWorld == null || _homePresenter == null) return;
            float dt = realDt > 0f ? realDt : 0f;
            if (dt > 0.05f) dt = 0.05f;

            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _homeTime += dt;
            _homeWorld.Tick(dt, dt, null);
            _homePresenter.ConsumeEvents();
            _homePresenter.RenderFrame(dt, dt);
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            float selfMs = (float)((t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);

            // 帧时间：建观战世界那一两帧会有秒级 hitch（编辑器里尤其明显：第二套 Mesh / 粒子 / shader 首次上场），
            // 它不代表稳态成本 —— 只进 max 与 hitch 计数，平均只用"稳定帧"（≤100ms）。
            float frameMs = Time.unscaledDeltaTime * 1000f;
            _homeFrameCount++;
            if (frameMs > _homeFrameMaxMs) _homeFrameMaxMs = frameMs;
            if (frameMs <= 100f)
            {
                _homeStableFrames++;
                _homeFrameSumMs += frameMs;
                _homeSelfSumMs += selfMs;
                if (selfMs > _homeSelfMaxMs) _homeSelfMaxMs = selfMs;
            }
            else
            {
                _homeHitchFrames++;
            }

            _homeLogSec += dt;
            if (_homeLogSec >= 1f)
            {
                _homeLogSec = 0f;
                LogHomePerf();
            }
        }

        /// <summary>1 Hz 观战性能行（DC / VTX / 帧 ms / 观战段自身 ms / 不计时的时钟读数）。</summary>
        private void LogHomePerf()
        {
            if (_homeWorld == null)
            {
                ResetHomePerfWindow();
                return;
            }
            int frames = _homeStableFrames < 1 ? 1 : _homeStableFrames;
            float avgMs = _homeFrameSumMs / frames;
            float avgSelfMs = _homeSelfSumMs / frames;
            long dc = _homeRecordersStarted && _homeDc.Valid ? _homeDc.LastValue : -1L;
            long vtx = _homeRecordersStarted && _homeVtx.Valid ? _homeVtx.LastValue : -1L;
            // ProfilerRecorder 是"整台编辑器所有渲染"的口径（场景视图也会算进去，实测同一帧能翻倍），
            // 验收要的是 **Game View** 的 DC/VTX —— 编辑器里再取一份 UnityStats（仅编辑器编译）。
            int gameDc = -1;
            int gameVtx = -1;
#if UNITY_EDITOR
            try
            {
                gameDc = UnityEditor.UnityStats.drawCalls;
                gameVtx = UnityEditor.UnityStats.vertices;
            }
            catch (Exception)
            {
                gameDc = -1;
                gameVtx = -1;
            }
#endif

            string camText = "-";
            Camera cam = _homePresenter != null ? _homePresenter.CameraRig.CameraAt(0) : null;
            if (cam != null)
            {
                camText = "(" + F2(cam.transform.position.x) + "," + F2(cam.transform.position.y) + ") ortho+h="
                    + F2(cam.orthographicSize * 2f);
            }

            int alive = 0;
            for (int i = 0; i < _homeWorld.Snakes.Count; i++)
            {
                if (_homeWorld.Snakes[i] != null && _homeWorld.Snakes[i].Alive) alive++;
            }

            Debug.Log("[Home] 观战 " + _homeTime.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "s · "
                + frames + " 帧 · 帧 ms " + F2(avgMs)
                + " (max " + _homeFrameMaxMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + ")"
                + " · 观战段自身 " + F2(avgSelfMs)
                + " ms (max " + _homeSelfMaxMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + ")"
                + " · GameView DC " + gameDc + " · VTX " + gameVtx
                + "（ProfilerRecorder 全编辑器口径 DC " + dc + " / VTX " + vtx + "，含场景视图）"
                + " · 稳定 " + _homeStableFrames + " 帧 · hitch " + _homeHitchFrames
                + " · 世界顶点 " + (_homePresenter != null ? _homePresenter.Canvas.Painter.VertexCount : 0)
                + " · 镜头 " + camText
                + " · 活蛇 " + alive + "/" + _homeWorld.Snakes.Count + " · 食物 " + _homeWorld.Foods.Count
                + " · 单局时钟剩余 " + _homeWorld.RoundLeftSec.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)
                + "s（不计时：不推进）· 观战世界#" + _homeWorld.GetHashCode());
            ResetHomePerfWindow();
        }

        private void ResetHomePerfWindow()
        {
            _homeLogSec = 0f;
            _homeFrameCount = 0;
            _homeStableFrames = 0;
            _homeHitchFrames = 0;
            _homeFrameSumMs = 0f;
            _homeFrameMaxMs = 0f;
            _homeSelfSumMs = 0f;
            _homeSelfMaxMs = 0f;
        }

        /// <summary>建 DC / VTX 采样器（只建一次；取不到就按 -1 写，渲染不受影响）。</summary>
        private void StartHomeRecorders()
        {
            if (_homeRecordersStarted) return;
            _homeRecordersStarted = true;
            try
            {
                _homeDc = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Draw Calls Count");
                _homeVtx = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Vertices Count");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Home] DC / VTX 采样器不可用：" + e.GetType().Name + "（[Home] 行按 -1 写）");
            }
        }

        /// <summary>
        /// 编辑器自测：主页 ⇄ 选模式 往返 5 次（Temp/dev-home-cycle.on 存在时）。
        /// 走的是 UI 的真实入口（ShowModeSelect / ReturnToHome），所以启停判据、日志与真机是同一条路径；
        /// 只为"没有遥控器 / 没有输入注入"的自动化也能验收生命周期计数。
        /// </summary>
        private void TickDevHomeCycle(float realDt)
        {
#if UNITY_EDITOR
            if (!Application.isEditor || _devHomeCycleDone) return;
            if (!DevFileMarker("dev-home-cycle.on")) return;
            if (_state != BootState.Idle && _state != BootState.ModeSelect) return;

            _devHomeCycleSec += realDt;
            if (_devHomeCycles < 5)
            {
                if (_state == BootState.Idle && _devHomeCycleSec >= 0.7f)
                {
                    _devHomeCycleSec = 0f;
                    _devHomeCycles++;
                    Debug.Log("[HomeCycle] 第 " + _devHomeCycles + "/5 次：主页 → 选模式（离开主页，期望观战世界销毁）");
                    _ui.ShowModeSelect();
                    return;
                }
                if (_state == BootState.ModeSelect && _devHomeCycleSec >= 0.7f)
                {
                    _devHomeCycleSec = 0f;
                    Debug.Log("[HomeCycle] 第 " + _devHomeCycles + "/5 次：选模式 → 主页（回到主页，期望观战世界创建 #" + (_homeCreated + 1) + "）");
                    _ui.ReturnToHome();
                }
                return;
            }

            _devHomeCycleDone = true;
            Debug.Log("[HomeCycle] 5 次进出完成：创建 " + _homeCreated + " · 销毁 " + _homeDestroyed
                + " · 现场观战世界数 " + HomeLiveCount + "（期望 创建=5 / 销毁=5 / 现场=1）");
            if (DevFileMarker("dev-home-match.on"))
            {
                Debug.Log("[HomeCycle] 接着验证开局：走选择模式页的真实出口 RequestModeStart(普通模式, 1 人)");
                RequestModeStart(0, 1);
            }
#endif
        }

        /// <summary>
        /// 编辑器自测：生命周期跑完后接着验证「主页 → 选模式 → 开局」（Temp/dev-home-match.on 存在时）。
        /// 用 UI 的真实出口：模式页确定 = RequestModeStart；选角屏自动确定 = <see cref="UiRoot.SelectAutoPickAll"/>，
        /// 之后由 SelectScreen 自己的 1.4s 倒计时抛 StartPressed → 正常的 StartRound。
        /// </summary>
        private void TickDevHomeMatch()
        {
#if UNITY_EDITOR
            if (!Application.isEditor || _devHomeSelectPicked) return;
            if (!DevFileMarker("dev-home-match.on")) return;
            if (_state != BootState.Selecting) return;
            _devHomeSelectPicked = true;
            Debug.Log("[HomeCycle] 选角屏自动确定（UI 真实出口 SelectAutoPickAll）→ 1.4s 后 StartRound");
            _ui.SelectAutoPickAll();
#endif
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

            // 大魔王结算（**每局只走一次**：上面刚把 _state 置成 Finished，下一帧就走不到这里）：
            //   ① **按座位**从结算快照取本局读数（名次 / 长度 / 死亡 / 正面吞并 / 伸手高速 / 道具数）；
            //   ② DemonScore 算明细 → 各座位各自的存档槽写盘（5 个键 + 一次 Flush；不计分的座位一个键都不写）；
            //   ③ 明细挂回 RoundResult（P1 的那份 = result.Demon，两条 = result.DemonBySeat），结算页只负责拼字。
            // 本轮界面**只显示原来那一行**（P1 的段位行，result.Demon）；双人两条数据都已算完并存进各自槽，
            // 两行展示留给下一轮界面。
            DemonRoundScore[] demon = SettleDemon(_world.Result);
            _ui.ShowResult(_world.Result);
            // （demon 只在这里断言一次挂载成功：结算页读的是 result.Demon，两者是同一个对象）
            if (demon != null && demon.Length > 0 && demon[0] != null
                && _world.Result != null && !ReferenceEquals(demon[0], _world.Result.Demon))
            {
                Debug.LogWarning("[Demon] 结算明细没挂到 RoundResult 上（结算页将按不计分显示）");
            }

            // 结算页「举手重开」的计时从**这一帧**开始：前 GuardSec 秒不接受任何举手（防误触）。
            _resultRaise.Reset();
            Debug.Log("[Result] 结算页：前 " + RoundRaiseRestart.GuardSec + "s 不接受举手（防误触）· 之后举手满 "
                + GameConfig.Pose.RaiseHoldSec + "s = 再来一局（屏幕提示「" + UiTexts.ResultHint + "」）");

            RoundResult result = _world.Result;
            if (result != null)
            {
                Debug.Log("[Boot] 结算：共 " + result.Total + " 位 · 名次最好的真人第 " + result.PlayerRank
                    + " 名 · 获胜=" + result.Won + " · 历史最长 " + result.BestLength + " 节");
            }
        }

        /// <summary>
        /// 大魔王结算接线（TickResult 每局调一次，**按座位各算一份、各写各槽**）：
        ///   ① 从该座位的结算快照取本局读数（名次 / 长度 / 死亡 / 正面吞并 / 伸手高速 / 道具数）；
        ///   ② <see cref="DemonStore.SettleFor"/> 算明细 → 计分才写该座位**自己**的存档槽；
        ///   ③ 明细挂回 <see cref="RoundResult.DemonBySeat"/>（P1 同时挂到 <see cref="RoundResult.Demon"/>）。
        /// 计分条件（<see cref="DemonScore.ShouldScore"/>）= **大魔王模式，与人数无关**：
        /// 双人局两位玩家各自排名 / 各自六维 / 各自 Δ / 各自段位 / 各自连胜，各写各槽
        /// （游客写内存档，角色写 <c>poseSnakeDemon.&lt;acct&gt;.&lt;userId&gt;.*</c>）。
        /// 每个座位一行日志 —— 验收就是靠它核对"名次分 + 行为分 = Δ"、连胜的 +1 / 清零与两个槽各自的 Δ。
        /// </summary>
        private DemonRoundScore[] SettleDemon(RoundResult result)
        {
            // 时长读数取自本局时钟（有效秒数 = 世界在 Playing 里按真实时间累加的秒数；本局时长 = 120s / 编辑器覆盖值）
            float elapsedSec = _world != null ? _world.Clock.ElapsedSec : 0f;
            float roundSec = _world != null ? _world.Clock.DurationSec : (result != null ? result.DurationSec : 0f);

            int seats = _playerCount >= 2 ? 2 : 1;
            DemonRoundScore[] scores = new DemonRoundScore[IdentityService.MaxSeats];
            for (int seat = 0; seat < seats; seat++)
            {
                // 读该座位自己的槽 → 算 → 计分才写回该槽（每座位一行日志由 DemonStore 打，带槽上的键）
                scores[seat] = DemonStore.SettleFor(seat, result, _mode, elapsedSec, roundSec);
            }
            if (result != null)
            {
                result.Demon = scores[0];
                result.DemonBySeat = scores;
            }
            return scores;
        }

        /// <summary>
        /// 体感日志每槽位采样（HANDOFF §6：HeadingDeg / Fps 必须填）。
        /// heading 取该槽位真人蛇头的朝向（弧度 → 度），fps 用 realDt 平滑估算；未知填 NaN（导出为 null）。
        /// </summary>
        public void SampleLogs(float fps)
        {
            if (_disposed || _logs == null || _poses == null || _signals == null) return;
            if (_state != BootState.Ready && _state != BootState.Selecting
                && _state != BootState.Playing && _state != BootState.Finished) return;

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
            // 退出 / 释放 / 回主页是对局之外一定会走的地方 → 在这里再 flush 一次云存档（**不等 1.8s 防抖**）。
            // 幂等：没有改动或已有请求在飞时只打一行日志；本地档早在结算时就落盘了，flush 失败不影响它。
            CloudSaveRuntime.Flush("退出/释放");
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
            if (_ui != null && _ui.ShopVisible) _ui.HideShop();
            ReleaseShopInput();
            if (_ui != null)
            {
                _ui.LeaveToTitleRequested -= RequestLeaveToTitle;
                _ui.SelectConfirmed -= RequestSelectConfirmed;
                _ui.SelectBackRequested -= RequestSelectBack;
                _ui.ReadyBackRequested -= RequestReadyBack;
                _ui.ModeChosen -= RequestModeStart;
                // 「AI 代玩」的事件挂在 TitleScreen 上（UiRoot 不转发这一只），解绑也要精确对同一对象。
                if (_ui.Title != null) _ui.Title.AiPlayToggled -= RequestAiPlayMode;
            }
            StopHomeSpectator("BootFlow.Dispose");    // 观战世界不能活过流程对象
            if (_homeDc.Valid) _homeDc.Dispose();
            if (_homeVtx.Valid) _homeVtx.Dispose();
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

            // 离开主页（进启动六步）＝ 观战世界到此结束；不把动态背景带进启动 / 对局。
            StopHomeSpectator("开始启动六步（离开主页）");

            DisposeSlots();
            ClearPoseArrays();

            _state = BootState.Booting;
            // 新会话：举手闸门 / 自动放行 / 2P 宽限 / AI 接管标记 / 逐帧快照 / 骨骼租约 一律从头来
            //（上一局的任何残留都不许带进第二局；冷启动能过、同进程第二轮卡在 ⑥ 就是这条缺失）。
            ResetSessionState("新启动");
            _stage = BootStage.CameraPermission;   // ResetSessionState 会把 _stage 清成 None，这里重新落位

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
            // 图像与骨骼链路独立；尚无图像可进准备页等待，但不能通过真人准备。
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
        ///   ⑥ 初始化姿态识别 ← 骨骼 Provider 回传（允许 0 人）。有效画面、目标和举手在 Ready 单独验收。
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
                        AdvanceStage(BootStage.CameraReady, "② 骨骼 Provider 已接入，等待姿态流");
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
                    // 这一步只验骨骼链路，不冒充已经看到可准备的玩家。
                    bool ready = FrameArrived();
#if UNITY_EDITOR
                    // 编辑器自测：Temp/dev-noperson.on 存在时强制「没识别到人」，用于验收 ⑥ 的 10s 超时
                    // → 失败卡片 →「重新尝试」（打包后整段不存在，产品路径零影响）。
                    if (DevNoPersonMarker) ready = false;
#endif
                    if (ready)
                    {
                        if (_aiPlay)
                        {
                            Debug.Log("[Boot] ⑥ AI 代玩：跳过「识别到人」（本局体感不参与控制，只要求骨骼链路出帧）"
                                + " · " + PoseSessionSummary());
                        }
                        BootSucceeded();
                    }
                    else
                    {
                        // 等待期间每 2s 一行现场读数：人数 / 失败原因 / 绑定 / 骨骼租约 —— 卡住时日志自己会说话。
                        _stageDiagSec += realDt;
                        if (_stageDiagSec >= InitTrackingDiagSec)
                        {
                            _stageDiagSec = 0f;
                            LogInitTrackingState("等待中");
                        }

                        if (_stageElapsed >= InitTrackingTimeoutSec)
                        {
                            LogInitTrackingState("超时");
                            string detail = InitTrackingTimeoutSec + "s 内骨骼链路没有出帧：" + PoseSessionSummary();
                            Fail(BootFailureKind.Timeout, detail);
                        }
                    }
                    break;
                }
            }
        }

        private void AdvanceStage(BootStage stage, string message)
        {
            _stage = stage;
            _stageElapsed = 0f;
            _stageDiagSec = 0f;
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

            // 每个准备阶段都从「没人在等 2P」开始：计时锚点只认 1P 完成准备的那一刻。
            _readyGate.Reset();



            _aiPlayReadyLogged = false;

            _ui.EndBoot(true);
            _ui.ShowGame(_playerCount);
            _ui.ShowReady(_playerCount);   // 等举手：每名玩家一张准备卡（识别 / 锁定 / 举手进度）
            _logs.StartAll();          // 摄像头就绪即开一段新日志（对应原型 enterReady 里的 poseLog.start()）
            _logsExported = false;     // 新会话 = 又要导出一次（否则回主界面再开一局后，退出时不会落盘）
            BeginReadyEvidence();
            Debug.Log("[Boot] 进入准备：等待本阶段的新相机画面、独占站位和连续举手 " + HoldLabel() + "s");
        }

        private void Fail(BootFailureKind kind, string detail)
        {
            _camera.End();          // 先清 UI 纹理引用，再归还 SDK 相机画面桥接（顺序不能反）
            DisposeSlots();
            ResetSessionState("启动失败");   // 失败也是一次会话边界：残留不许带到「重新尝试」的下一轮
            _ui.HideReady();
            _state = BootState.Failed;
            _ui.SetBootFailure(kind, detail);   // 失败卡片留在启动层里（不能调 EndBoot，那会把卡片一起藏掉）
            Debug.LogWarning("[Boot] 启动失败（" + kind + "）：" + detail);
        }

        // ------------------------------------------------------------------
        // 待举手 → 开局
        // ------------------------------------------------------------------

        private void LogReadyGate(float realDt, string startReason, bool forceLine)
        {
            bool starting = startReason != null && startReason != LogGateWait;
            if (!starting && !forceLine)
            {
                _readyGateLogSec += realDt;
                if (_readyGateLogSec < LogGateIntervalSec) return;
            }
            _readyGateLogSec = 0f;

            if (_poses == null || _slots == null) return;
            float hold = GameConfig.Pose.RaiseHoldSec;
            string line = "[ReadyGate] t=" + F2(_readyElapsed) + " camera=" + _camera.ReadyStatus
                + " camId=" + _camera.ReadyFrameId + " poseId=" + (_readySkeleton.Frame != null ? _readySkeleton.Frame.FrameId : -1)
                + " nativePoseMs=" + _readySkeleton.NativeFrameMs + " imageRev=" + _camera.ReadyRevision
                + " p2Grace=" + F2(_readyGate.GraceLeftSec);
            for (int i = 0; i < _poses.Length && i < _slots.Length; i++)
            {
                int bound = _slots[i] != null ? _slots[i].Bind.BoundId : -1;
                float raiseSec = _readyVisibleTarget[i] ? _poses[i].RaiseTimerSec : 0f;
                if (i > 0) line += " p" + (i + 1) + "(";
                else line += " ";
                line += "raiseSec=" + F2(raiseSec)
                    + " holdSec=" + F2(hold)
                    + " fill=" + F2(PoseRaiseHold.Fill(raiseSec, hold))
                    + " bound=" + bound
                    + " target=" + (_readyVisibleTarget[i] ? _poses[i].PersonId : -1);
                if (i > 0) line += ")";
            }
            line += " startReason=" + (string.IsNullOrEmpty(startReason) ? LogGateWait : startReason);
            Debug.Log(line);
        }

        /// <summary>日志里的两位小数（InvariantCulture：真机日志不受系统区域设置影响）。</summary>
        private static string F2(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
            return v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 「AI 代玩」自动就绪的一行日志（每个准备阶段只写一次）：说明这一局为什么不举手 / 不等绑定就发车。
        /// 固定写「P1/P2」是开关的语义（两个槽位都视为已就绪），后面再补本局真人数与跳过了哪几条判据。
        /// </summary>
        private void LogAiPlayReady()
        {
            if (_aiPlayReadyLogged) return;
            _aiPlayReadyLogged = true;
            Debug.Log("[AiPlay] 开关开启：准备阶段自动就绪（P1/P2）· 本局真人 " + _playerCount
                + " · 不举手 / 不等绑定 / 不走空席宽限 → 进入手动选角");
        }

        /// <summary>已验证预览、连续举手、当前独占绑定 → 手动选角。只有 2P 确为空席才启动宽限。</summary>
        private void TickReady(float realDt)
        {
            if (_world == null || _world.State != WorldState.Ready) return;
            _readyElapsed += realDt;
            UpdateReadyUi();

            // Explicit AI play skips preparation only; selection is always manual.
            if (_aiPlay)
            {
                LogAiPlayReady();
                LogReadyGate(realDt, LogGateAiPlay, true);
                EnterSelect(false);
                return;
            }

            bool dual = _playerCount > 1;
            bool p1Ready = SlotReady(0);
            bool p2Ready = dual && SlotReady(1);
            bool freshObservation = _keyboardMode || (_camera.ReadyFresh && _readySkeleton.NewFrame);
            // Only a positively observed one-person frame, with that person being the ready P1,
            // is an empty seat. A present/ambiguous/occluded P2 is not an AI fallback candidate.
            bool p2Empty = dual && !_keyboardMode && p1Ready
                && _readySkeleton.Frame != null && _readySkeleton.Frame.Skeletons.Count == 1;
            ReadyStartKind decision = ReadyStartKind.Wait;
            if (!p1Ready || (dual && !p2Ready && !p2Empty))
            {
                _readyGate.Reset();
                if (freshObservation) _lastReadyCameraPair = _camera.ReadyRevision;
            }
            else if (freshObservation)
            {
                bool newCamera = _keyboardMode || _camera.ReadyRevision != _lastReadyCameraPair;
                _lastReadyCameraPair = _camera.ReadyRevision;
                float sampleDt = _keyboardMode ? realDt : _readySkeleton.ContinuousSec;
                if (!_readyGate.Waiting) sampleDt = 0f;
                decision = _readyGate.Tick(sampleDt, dual, p1Ready, p2Ready, newCamera);
            }

            if (decision == ReadyStartKind.Wait)
            {
                SetReadyStatusHint();
                LogReadyGate(realDt, LogGateWait, false);
                return;
            }
            bool p2Ai = decision == ReadyStartKind.StartWithAi;
            LogReadyGate(realDt, p2Ai ? LogGateAi : LogGateNormal, true);
            EnterSelect(p2Ai);
        }

        private void BeginReadyEvidence()
        {
            if (!_aiPlay)
            {
                if (_binder != null) _binder.Reset();
                if (_slots != null)
                    foreach (PoseSlot slot in _slots) if (slot != null) slot.ClearReadySeat();
                if (_poses != null)
                    for (int i = 0; i < _poses.Length; i++) _poses[i] = PoseDebug.Empty();
            }
            ReadyPoseFeed.Set(_poses);
            _readyGate.Reset();
            _readyGateLogSec = 0f;
            _lastReadyCameraPair = _camera.ReadyRevision;
            if (!_aiPlay && !_keyboardMode)
            {
                _camera.BeginReadyPhase();
                _readySkeleton.Begin();
            }
            _ui.SetReadyHint(_aiPlay ? "AI 代玩：自动准备，仍需手动选蛇" : "等待本次准备的相机画面…");
        }

        private void SetReadyStatusHint()
        {
            if (_keyboardMode) { _ui.SetReadyHint("开发键盘：按住举手键准备"); return; }
            if (!_camera.ReadyFresh) { _ui.SetReadyHint("等待相机新画面…"); return; }
            if (_readySkeleton.Frame == null) { _ui.SetReadyHint("相机有画面，等待新鲜的姿态数据…"); return; }
            if (_readyGate.Waiting)
            {
                int seconds = Mathf.CeilToInt(_readyGate.GraceLeftSec);
                _ui.SetReadyHint(seconds > 0 ? "1P 已就绪 · 2P 空席，" + seconds + " 秒后 AI 补位"
                    : "1P 已就绪 · 等待最新相机画面确认 2P 空席");
                return;
            }
            if (!_readyVisibleTarget[0] && !_readyVisibleTarget[1])
            {
                _ui.SetReadyHint(_playerCount == 2 ? "相机有画面 · 请分别站到镜像左侧 / 右侧" : "相机有画面 · 请站进取景范围");
                return;
            }
            _ui.SetReadyHint("已识别到取景框中的玩家 · 请持续举手 " + HoldLabel() + " 秒");
        }

        /// <summary>
        /// 准备完成 → 选角（UI-v2 第 8 屏）。这里**不**开世界：世界仍是 Ready，等选角屏两位都确定
        /// （<see cref="SelectScreen.StartPressed"/> → <see cref="RequestSelectConfirmed"/>）才在 ProcessRequests 里
        /// <see cref="StartRound"/>。P1 总要确认；代玩时仅空席 2P 不用确认。
        /// </summary>
        private void EnterSelect(bool p2AiTakeover)
        {
            _state = BootState.Selecting;
            _camera.EndReadyPhase();
            _p2AiTakeover = p2AiTakeover;
            _selectP2AiTakeover = p2AiTakeover;
            // 代玩跳过举手和绑定，因此用进页时可信的 2P 候选判席，不把未绑定的真人当成 AI。
            _selectP2Optional = _playerCount > 1 && (p2AiTakeover || (_aiPlay
                && (_poses == null || _poses.Length < 2 || !_poses[1].Seen)));


            _ui.ShowSelect(_playerCount, _selectP2Optional, _aiPlay);
            Debug.Log("[Select][Flow] enter-select · 准备完成 → 弹出选角：真人 " + _playerCount
                + " · 表格 3×2（6 格）· 右手腕各控一个光标 · 握拳 0.45s = 确定"
                + (p2AiTakeover ? " · 2P 由 AI 接管" : (_selectP2Optional ? " · 2P 空席（AI，无须确认）" : string.Empty)));
        }

        /// <summary>选角按返回键 → 回准备页（已选 / 光标保留在 SelectScreen 里，不调用 ResetAll）。</summary>
        private void BackToReadyFromSelect()
        {
            _ui.HideSelect();
            _state = BootState.Ready;


            _readyElapsed = 0f;
            _readyGate.Reset();

            BeginReadyEvidence();
            Debug.Log("[Select] 返回键：选角 → 准备（已选保留：1P=" + _ui.SelectPick(0) + " 号格 · 2P="
                + _ui.SelectPick(1) + " 号格）");
        }

        /// <summary>
        /// 准备页（等举手）按返回 → 回**选择模式的 Choose 默认态**（返回层级：准备(2) → 选择模式(1)）。
        /// 语义与「回主界面」一样是**会话边界**，但落点不是主页而是选模式页；**人数不保留**（Choose 默认态）：
        ///   ① 清举手进度：进度值住在 <see cref="PoseSourceBase"/> 的 RaiseTimerSec 里，随槽位释放一起归零
        ///      （下一次准备重新 CreateSlots，从 0 开始 —— 不能带着旧进度一进准备就发车）；
        ///   ② 清绑定候选：<see cref="DisposeSlots"/> 归还骨骼句柄 + 释放绑定表占位（回选模式页 = 新会话，重新锁人）；
        ///   ③ 清发车闸门：<see cref="ResetSessionState"/> 里 Reset() 掉 ReadyStartGate /
        ///      2P 宽限 / 逐帧快照（否则「刚才举手到 60%」的计时会留在原地）；
        ///   ④ 停世界 + 复位表现层 + 日志落盘，状态机回 <see cref="BootState.ModeSelect"/>（选模式页，再确定 = 全新六步）；
        ///   ⑤ UI 回选模式页的 **Choose 默认态**（两张模式卡、人数收起、焦点回「普通模式」卡），
        ///      不是 Count 态 —— 用户口径：「准备 → 返回 → 默认的选择模式界面」。
        /// 主页返回（挂起）与局内返回（只弹暂停）不经过这里。
        /// </summary>
        private void BackToModeFromReady()
        {
            if (_disposed) return;

            int count = _playerCount;
            string modeBefore = _mode;
            // 清空前的现场读数：这条日志是「进度确实不清零就被带走了」的唯一反证材料。
            float raiseP1 = (_poses != null && _poses.Length > 0) ? _poses[0].RaiseTimerSec : 0f;
            float raiseP2 = (_poses != null && _poses.Length > 1) ? _poses[1].RaiseTimerSec : 0f;
            float fillP1 = PoseRaiseHold.Fill(raiseP1, GameConfig.Pose.RaiseHoldSec);
            string bindBefore = BindSummary();
            bool gateWaiting = _readyGate.Waiting;

            _camera.End();               // 先清 UI 纹理引用，再释放输入源
            DisposeSlots();              // 举手进度 / 绑定候选随槽位一起作废（下一次准备从 0 开始）
            ResetSessionState("准备页返回选择模式");
            if (_world != null) _world.Reset();                    // 世界仍在 Ready，标识复位
            if (_presenter != null) _presenter.OnRoundRestart();   // 清特效 / 飘字，相机回到待机位


            _selectP1 = -1;
            _selectP2 = -1;
            _selectP2AiTakeover = false;
            _state = BootState.ModeSelect;

            _ui.ShowModeFromReady();        // 回选模式页（Choose 默认态：两张卡 + 焦点回普通模式卡）
            _ui.SetAiPlayMode(_aiPlay);     // 老标题页那只开关按真实状态重画（选模式页没有它）
            _ui.SetTitleHint(UiTexts.ModeBackFromReadyHint);
            ExportLogs();                   // 本次准备会话到此结束（同一会话段只落盘一次）

            Debug.Log("[Nav] 返回：准备→Choose（默认态 · 人数清回 1 人 · 焦点=普通模式卡 · 上一局 "
                + (modeBefore == GameWorld.ModeDemon ? "大魔王" : "普通") + " / " + count + " 人）· 清空前 raiseP1="
                + F2(raiseP1) + "s(fill=" + F2(fillP1) + ")"
                + (count > 1 ? " raiseP2=" + F2(raiseP2) + "s" : string.Empty)
                + " · 绑定 " + bindBefore + " · ReadyStartGate=" + (gateWaiting ? "waiting" : "idle") + " → 已清零");
            Debug.Log("[Boot] 准备页 → 选择模式：投影 / 世界 / 绑定 / 举手计时全部复位（回选模式页 = 新会话，"
                + "下一次确定模式 + 人数 = 全新六步）");
        }

        private bool SlotReady(int index)
        {
            if (_poses == null || _slots == null || index >= _poses.Length || !_readyVisibleTarget[index]) return false;
            PoseDebug pose = _poses[index];
            if (!pose.Raised || !pose.RaiseConfirmed) return false;
            PoseSlot slot = _slots[index];
            return slot != null && (_keyboardMode || (slot.SdkMode && pose.PersonId >= 0
                && pose.PersonId == slot.Bind.CurrentId && pose.PersonId == slot.Bind.BoundId));
        }

        private void UpdateReadyUi()
        {
            if (_poses == null || _slots == null) return;
            Array.Clear(_readyVisibleTarget, 0, _readyVisibleTarget.Length);
            ReadyPoseFeed.Set(_poses);
            int previews = _camera.ReadyFresh && !_aiPlay ? _ui.ReadyPreviewMask() : 0;
            for (int i = 0; i < _poses.Length && i < _slots.Length; i++)
            {
                PoseSlot slot = _slots[i];
                PoseDebug pose = _poses[i];
                bool current = _keyboardMode || (!_aiPlay && (previews & (1 << i)) != 0
                    && pose.PersonId >= 0 && slot != null && pose.PersonId == slot.Bind.CurrentId);
                _readyVisibleTarget[i] = pose.Seen && current;
                if (!_readyVisibleTarget[i] && pose.Seen && !_aiPlay)
                {
                    if (slot != null) slot.ClearReadySeat();
                    _poses[i] = PoseDebug.Empty();
                    _signals[i] = default(PoseSignal);
                }
                bool seen = _readyVisibleTarget[i];
                float fill = seen ? PoseRaiseHold.Fill(pose.RaiseTimerSec, GameConfig.Pose.RaiseHoldSec) : 0f;
                bool bound = seen && slot != null && slot.Bind.BoundId >= 0;
                _ui.SetReadySlot(i, seen, bound, SlotReady(i), fill);
            }
        }

        /// <summary>
        /// 发车（世界 Start + 表现层收相机 / 清特效；日志不断，覆盖准备阶段）。
        /// 接管分两条互斥的路：
        ///   · <see cref="_aiPlay"/>（标题页「AI 代玩」）：对本局**所有玩家槽位**挂 Brain（单人 P1 / 双人 P1+P2）；
        ///   · p2AiTakeover（双人 3s 宽限）：只给 2P 挂 Brain。
        /// 两者都必须在 world.Start() **之后**挂 —— Start→Reset 会清掉上一局的接管，每局都要从干净状态重挂。
        /// </summary>
        private void StartRound(bool p2AiTakeover)
        {
            // 主页观战到此结束：先销毁观战世界 / 恢复对局相机，再开对局世界（顺序即"不污染对局"的保证）。
            Debug.Log("[Home] 开局清场：观战世界=" + (_homeWorld == null ? "无（不在主页 / 已销毁）" : "有 → 立即销毁")
                + " · 观战创建/销毁=" + _homeCreated + "/" + _homeDestroyed);
            StopHomeSpectator("开局");

            // AI 代玩 / 模式标记都必须在 world.Start() 之前写进去：Start→Reset 会重摆一局，模式跟着这一局走。
            _world.AiPlayMode = _aiPlay;   // 只放宽「单人也能接管」的世界层守卫，不改任何一局规则
            _world.Mode = _mode;           // 模式标记贯穿到世界（普通 / demon；规则差异本轮留空待填）
            _world.Start();
            _presenter.CaptureShopAppearance(_p2AiTakeover);
            PoseSnake.Audio.Sfx.EnterRoundMusic(_world.Mode == GameWorld.ModeDemon);
            if (_aiPlay)
            {
                TakeOverAllPlayersForAiPlay();
            }
            else if (p2AiTakeover && _world.PlayerCount > 1 && !_world.EnableAiTakeover(1))
            {
                Debug.LogWarning("[Boot] 2P AI 接管失败：世界拒绝了 EnableAiTakeover(1)，2P 将按体感输入控制");
            }
            _presenter.OnRoundRestart();
            // 「不继承观战状态」的直接读数：对局世界是**另一个实例**，观战世界已经 Dispose，
            // 蛇 / 食物 / 局序 / 相机全部由 Start→Reset 重建，固定镜头从未开到对局表现层上。
            Debug.Log("[Home] 对局世界#" + _world.GetHashCode() + " · 局序=" + (_world.RoundIndex + 1)
                + " · 真人=" + _world.PlayerCount + " · 蛇=" + _world.Snakes.Count + " · 食物=" + _world.Foods.Count
                + " · 现场观战世界数=" + HomeLiveCount + " · 对局固定镜头=" + (_presenter.FixedCamera ? "开" : "关")
                + " · 对局相机 panes=" + _presenter.Panes);
            ResetSlots();               // 只清逐帧平滑状态；绑定表原样保留（局内继续跟同一个人）
            _readyElapsed = 0f;
            _readyGate.Reset();



            _state = BootState.Playing;
            _ui.HideReady();
            _ui.HideSelect();   // 选角屏到此结束（下一次准备完成会重新 Show，已选在 UiRoot.ShowGame 里清掉）
            Debug.Log("[Select][Flow] start-round p1=" + _selectP1 + " p2=" + _selectP2
                + " players=" + _playerCount + " aiPlay=" + (_aiPlay ? 1 : 0) + " p2ai=" + (p2AiTakeover ? 1 : 0));
            Debug.Log("[Boot] 开局：真人 " + _playerCount + " · " + ModeLabel()
                + " · 模式=" + ModeName() + "（mode=" + _mode + "）"
                + " · 键盘模式=" + _keyboardMode + " · 骨骼绑定 " + BindSummary()
                + (_aiPlay ? " · AI 代玩（全部玩家槽位由 AI 操作）" : string.Empty)
                + (p2AiTakeover ? " · 2P=AI 接管（皮肤 / 昵称 / 相机不变）" : string.Empty)
                + " · 选角 1P=" + _selectP1 + " / 2P=" + _selectP2);
        }

        /// <summary>
        /// 「AI 代玩」：把本局所有玩家槽位交给 AI（单人 = P1；双人 = P1+P2），每局 Start 之后重挂一次。
        /// 复用世界层 <see cref="GameWorld.EnableAiTakeover"/>：蛇 / 皮肤 / 昵称 / 相机 / 结算身份都不动，
        /// 只把控制来源从体感换成 Brain（难度固定中档）。日志是「局内确实由 AI 操作」的唯一硬证据。
        /// </summary>
        private void TakeOverAllPlayersForAiPlay()
        {
            int count = _world.PlayerCount;
            string taken = "";
            string failed = "";
            for (int i = 0; i < count; i++)
            {
                if (_world.EnableAiTakeover(i)) taken += (taken.Length > 0 ? "/" : "") + "P" + (i + 1);
                else failed += (failed.Length > 0 ? "/" : "") + "P" + (i + 1);
            }
            Debug.Log("[AiPlay] P1/P2 由 AI 接管（难度=中）· 本局真人 " + count
                + " · 实际接管 " + (taken.Length > 0 ? taken : "无")
                + " · 难度档 " + GameWorld.TakeoverAiLevel.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                + (failed.Length > 0 ? " · 接管失败 " + failed : string.Empty));
        }

        /// <summary>本局模式的一行读数（日志 / 提示共用）：「限时 120s」（限时是唯一形态）。</summary>
        private string ModeLabel()
        {
            return "限时 " + GameConfig.Round.DurationSec + "s";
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

            // 开发键盘直接开局也走同一条"先销毁观战、再开对局"的顺序。
            StopHomeSpectator("开发键盘开局");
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

            _world.AiPlayMode = _aiPlay;           // 与摄像头路径同一口径（只放宽单人接管的守卫）
            _world.Mode = _mode;                   // 模式标记：键盘通道也按选择模式页定下的模式走
            _world.Start();
            _presenter.CaptureShopAppearance(_p2AiTakeover);
            PoseSnake.Audio.Sfx.EnterRoundMusic(_world.Mode == GameWorld.ModeDemon);
            if (_aiPlay) TakeOverAllPlayersForAiPlay();   // 「AI 代玩」：键盘通道也按开关交给 AI
            _presenter.OnRoundRestart();
            Debug.Log("[Home] 对局世界#" + _world.GetHashCode() + " · 局序=" + (_world.RoundIndex + 1)
                + " · 真人=" + _world.PlayerCount + " · 蛇=" + _world.Snakes.Count + " · 食物=" + _world.Foods.Count
                + " · 现场观战世界数=" + HomeLiveCount + " · 对局固定镜头=" + (_presenter.FixedCamera ? "开" : "关")
                + " · 对局相机 panes=" + _presenter.Panes);
            ResetSlots();
            _logs.StartAll();          // 每槽位独立目录的那两份日志从现在开始录
            _logsExported = false;     // 新会话 = 又要导出一次
            _state = BootState.Playing;

            _ui.EndBoot(false);
            _ui.ShowGame(_playerCount);
            _ui.HideReady();
            if (!string.IsNullOrEmpty(reason)) _ui.ShowDevKeyboardHint(reason);
            Debug.Log("[Boot] 开发键盘开局：" + reason + " · " + ModeLabel());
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
            ResetSessionState("取消启动");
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

            _world.AiPlayMode = _aiPlay;           // 「AI 代玩」跨局保留：再来一局同样由 AI 操作
            _world.Mode = _mode;                   // 模式跨局保留（再来一局还是同一个模式；换模式要回选模式页）
            _world.Start();
            _presenter.CaptureShopAppearance(_p2AiTakeover);
            PoseSnake.Audio.Sfx.EnterRoundMusic(_world.Mode == GameWorld.ModeDemon);
            if (_aiPlay)
            {
                // 本局仍开着「AI 代玩」：所有玩家槽位重挂 Brain（Start→Reset 会清掉上一局的接管）。
                TakeOverAllPlayersForAiPlay();
            }
            else if (_p2AiTakeover && _world.PlayerCount > 1)
            {
                // 本会话 2P 已经被 AI 接管：下一局继续接管（2P 不在场，不该在「再来一局」后突然变回体感）。
                _world.EnableAiTakeover(1);
            }
            _presenter.OnRoundRestart();
            ResetSlots();
            _resultRaise.Reset();   // 新一局不该带着上一页的举手计时（防止刚开局又被判"举手满"）
            // 体感日志不在这里重开：一个会话一段日志（跨局累积，state 列区分 ready/playing/finished），
            // 退出时再按槽位导出；每局重置会在只玩几局的情况下把前面的数据全丢掉。
            _ui.HideResult();
            _ui.ShowGame(_playerCount);
            _state = BootState.Playing;
            Debug.Log("[Boot] 再来一局（第 " + (_world.RoundIndex + 1) + " 局 · " + ModeLabel()
                + " · 模式=" + ModeName()
                + (_aiPlay ? " · AI 代玩仍开启（P1/P2 由 AI 操作）" : (_p2AiTakeover ? " · 2P 仍由 AI 接管" : string.Empty))
                + "）");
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
            // 本会话结束：举手闸门 / 自动放行 / 2P 的 AI 接管 / 逐帧快照 / 骨骼租约 全部清掉，
            // 下一次开始 = 全新会话（2P 重新举手，AI 代玩按标题页开关重写）——统一走同一个清理函数，
            // 以后新增跨局状态只改那一处，不会再有「某个标记回标题没清」。
            ResetSessionState("回标题");
            if (_world != null) _world.Reset();
            if (_presenter != null) _presenter.OnRoundRestart();

            _state = BootState.Idle;

            _ui.EndBoot(false);
            _ui.HideReady();
            _ui.ShowTitle(_playerCount);
            EnsureHomeSpectator();          // 回主页 = 立刻起观战世界（不等下一帧，避免一帧静态背景）
            _ui.SetAiPlayMode(_aiPlay);     // 同上：AI 代玩按真实状态重画（只剩老标题页持有这只开关）            _ui.SetStartLabel(UiTexts.StartGame, true);
            _ui.SetTitleHint("已回到主界面：按 OK 开始新一局（角色 / 人数都按现在选的来）");
            // 「暂停 → 返回主界面」= 一次明确的对局结束点：把云存档立刻 flush 一次（不等 1.8s 防抖，
            // 下一次回到这一屏可能是几十分钟以后）。有请求在飞 / 没有改动时它只打一行日志，绝不阻塞回主页。
            CloudSaveRuntime.Flush("回主页");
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
#if UNITY_EDITOR
            // 显式 marker 的编辑器自测，普通 Editor 与产品不走
            // （UI-v2 之后「准备完成」的落点是选角，不再是直接开局 —— 跳过也应该走到同一屏，而不是静默什么都不做）。
            if (_state == BootState.Ready && System.IO.File.Exists("Temp/dev-skip-ready.on"))
            {
                Debug.Log("[Boot] 编辑器跳过举手：准备 → 选角（没有真人可举手时的自测出口）");
                EnterSelect(false);
                return;
            }
#endif
            if (_state != BootState.Finished) return;
            if (_presenter == null || _presenter.ResultStage == null) return;

            _presenter.ResultStage.Skip();
            _ui.SetResultSettled(true);
            Debug.Log("[Boot] 跳过结算演出（ResultStage.Skip()）");
        }

        // ------------------------------------------------------------------
        // 人数 / 数组 / 日志
        // ------------------------------------------------------------------

        /// <summary>
        /// 标题页「AI 代玩」开关落地（默认关，单人 / 双人都生效）。开关只存在于标题页，
        /// 正常操作不可能在局内切到它，所以只做「写回存档 + 刷新标题页显示」，
        /// 当前这一局不受影响（局内把 1P 突然交给 AI 会打断玩家），**下一局开始**即按新值走 —— 不需要重启。
        /// 发车判据读 <see cref="_aiPlay"/>（TickReady 的自动就绪分支），AI 接管读 <see cref="GameWorld.AiPlayMode"/>。
        /// </summary>
        private void ApplyAiPlayMode(bool on)
        {
            _aiPlay = on;
            PoseSettings p = PoseSettingsStore.Current;
            p.AiPlay = on;
            PoseSettingsStore.Current = p;
            PoseSettingsStore.SaveAiPlay();         // 存档键 poseSnakeAiPlay：开 = 1，关 = 删键（默认关）
            if (_ui != null) _ui.SetAiPlayMode(on);   // 回滚 / 同步显示（老标题页，同一只开关只信这一处）
            Debug.Log("[AiPlay] 开关" + (on
                ? "开启：下一局起准备阶段自动就绪（不举手）+ 局内所有玩家槽位由 AI 操作（难度=中）· 单人 / 双人都生效"
                : "关闭：下一局恢复「举手 → 绑定 → 发车」原流程（双人 3s 宽限那条也照旧）"));
        }

        /// <summary>
        /// 选择模式页确定的模式落地（0 = 普通 / 1 = 大魔王）。只写三处：
        ///   ① <see cref="_mode"/>（本类持有，跨局保留，每局 Start 之前写进世界）；
        ///   ② 世界的模式标记（下一局读它打 <c>[Mode]</c> 日志；本轮规则差异留空待填）；
        ///   ③ 体感速度上下限的**模式预设**（<see cref="PoseSettingsStore.SetMode"/>，2026-11-27 用户口径：
        ///      普通 1.00/1.00、大魔王维持现有 0.65/1.80；用户手动改过的那个模式不会被覆盖）。
        /// 日志一行是"玩家到底选了哪个模式 + 当前速度默认值"的直接证据。
        /// </summary>
        private void ApplyMode(int mode)
        {
            string next = mode >= 1 ? GameWorld.ModeDemon : GameWorld.ModeNormal;
            bool changed = next != _mode;
            _mode = next;
            if (_world != null) _world.Mode = _mode;
            bool demon = _mode == GameWorld.ModeDemon;
            PoseSettingsStore.SetMode(demon);     // 只换速度上下限这一对，其它参数仍是全局一套
            PoseSettings tune = PoseSettingsStore.Current;
            Debug.Log("[Mode] 模式选择：" + ModeName() + "（mode=" + _mode + (changed ? " · 已切换" : " · 未变化")
                + "）· 速度默认 " + tune.SpeedMin.ToString("0.00") + "×~" + tune.SpeedMax.ToString("0.00") + "×"
                + (demon
                    ? " · 规则差异留空待填，本轮只带标记"
                    : " · 现有规则：限时 " + GameConfig.Round.DurationSec + "s"));
        }

        /// <summary>本局模式的中文读数（日志用短名：普通 / 大魔王，与 `[Mode] 本局=…` 同一口径）。</summary>
        private string ModeName()
        {
            return _mode == GameWorld.ModeDemon ? "大魔王" : "普通";
        }

        private void ApplyPlayerCount(int count)
        {
            int n = ClampPlayerCount(count);
            if (n == _playerCount)
            {
                _ui.SetPlayerCount(n);   // 幂等：UI 可能已经先切了布局
                return;
            }
            // 只在标题态（主页 / 选模式页）换人：启动中 / 待举手 / 局内 / 结算页都不换（后三者世界层也会拒绝）
            if (!IsTitleState()) return;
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

        /// <summary>
        /// 会话边界统一清理（回标题 / 取消启动 / 启动失败 / 新启动 四条路都走这里）。
        /// 为什么必须收敛成一处：体感启动的判据是「**这一局**的输入链路」，上一局留下的举手计时、自动放行锚点、
        /// 2P 宽限 / AI 接管标记、逐帧快照、骨骼租约只要漏一个，下一局就可能永远等不到 ⑥ 的 ready 条件。
        /// 真机报告「开 AI 代玩 → 单人一局 → 回主界面 → 切双人 → 开始 → 卡在 ⑥」正属于这一类残留：
        /// 冷启动（进程重启，静态状态天然清零）能进，同进程第二轮进不去。
        /// 新增任何"跨局"状态时，加到这里，而不是散落在各出口各写一遍。
        /// 注意：本方法不碰 `_state`（调用方决定是 Idle / Cancelled / Failed / Booting），也不碰 UI。
        /// </summary>
        private void ResetSessionState(string reason)
        {
            _readyGate.Reset();            // 2P 3s 宽限 + 1P 就绪锚点

            ClearPoseArrays();             // 逐帧 PoseDebug / PoseSignal


            _p2AiTakeover = false;         // 上一局的 2P AI 接管不能带进下一局
            _aiPlayReadyLogged = false;
            _stage = BootStage.None;
            _stageElapsed = 0f;
            _stageDiagSec = 0f;
            _readyElapsed = 0f;
            _providerWaitElapsed = 0f;
            _keyboardMode = false;
            // 「AI 代玩」的接管标记在每局 Start 之前由 StartRound / RestartRound 重新写入；
            // 回标题 / 取消 / 失败时先归零，避免下一局沿用上一局的世界层标记（世界 Reset 也会清 autopilot，
            // 但 AiPlayMode 是普通属性、不在 Reset 的清理范围里，必须在这里显式清）。
            if (_world != null) _world.AiPlayMode = false;
            Debug.Log("[Boot] 会话状态已清理（" + reason + "）：举手计时 / 自动放行 / 2P 宽限 / AI 接管标记 / "
                + "逐帧姿态快照 / 骨骼租约 全部归零");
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
            _bindHoldLogged = false;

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
            if (_slots != null)
            {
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
            // 骨骼租约（SkeletonFeed）是进程级静态状态：槽位全部释放后这里无条件归零。
            // 没有这一条时，上一局任何一条异常路径漏掉的 Release 都会把 refs&gt;0 / 失效句柄带进下一局，
            // 表现为「回标题再开一局，① 假通过、⑥ 永远等不到新帧」——真机卡在 ⑥ 的残留类问题就断在这里。
            SkeletonFeed.ForceReset();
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

        /// <summary>
        /// 各槽位 / 骨骼租约的一行读数（⑥ 等待与超时日志共用）：
        /// `p0 persons=0 seen=0 reason=sdk-no-frame bind=-1 transport=... | p1 ... | 租约 refs=2 handle=valid provider=yes`。
        /// 为什么必须有它：真机「卡在 ⑥」的日志里只有 UI 秒数，看不出到底是「没人」「没帧」还是「句柄丢了」，
        /// 这三类原因的处置完全不同（站位 / 相机 / 租约），一行读数就能分开。
        /// </summary>
        private string PoseSessionSummary()
        {
            if (_slots == null) return "无槽位（启动未建输入源）";
            string text = "";
            for (int i = 0; i < _slots.Length; i++)
            {
                PoseSlot slot = _slots[i];
                if (text.Length > 0) text += " | ";
                if (slot == null)
                {
                    text += "p" + i + "=null";
                    continue;
                }
                if (!slot.HasSource)
                {
                    text += "p" + i + " 无输入源(" + slot.UnavailableReason + ")";
                    continue;
                }
                PoseDebug debug = slot.Debug;
                text += "p" + i + " persons=" + debug.PersonCount
                    + " seen=" + (debug.Seen ? 1 : 0)
                    + " reason=" + (string.IsNullOrEmpty(debug.Reason) ? "-" : debug.Reason)
                    + " bind=" + slot.Bind.BoundId;
                string transport = slot.TransportError;
                if (!string.IsNullOrEmpty(transport)) text += " transport=" + transport;
            }
            return text + " | 租约 " + SkeletonFeed.Describe();
        }

        /// <summary>
        /// ⑥ 等待 / 超时的一行 `[Boot][6]` 日志：为什么还没过（人没进来 / 没帧 / 句柄丢了），带秒数与上限。
        /// 只在 ⑥ 里由节流（2s）与超时那一帧调用，绝不每帧刷屏。
        /// </summary>
        private void LogInitTrackingState(string where)
        {
            Debug.Log("[Boot][6] " + where + "：" + _stageElapsed.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)
                + "s / 上限 " + InitTrackingTimeoutSec.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                + "s · AI 代玩=" + (_aiPlay ? "开" : "关")
                + " · " + PoseSessionSummary());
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

        /// <summary>
        /// 举手保持秒数的展示串（1.5 → "1.5"）。所有面向玩家的「举手 N 秒」文案都走它，
        /// 保证和 <see cref="GameConfig.Pose.RaiseHoldSec"/> / 卡片进度条 / 绑定闸门是同一个数。
        /// </summary>
        private static string HoldLabel()
        {
            return GameConfig.Pose.RaiseHoldSec.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
