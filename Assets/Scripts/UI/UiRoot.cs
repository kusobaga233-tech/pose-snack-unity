using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PoseSnake.Audio;
using PoseSnake.Core;
using PoseSnake.Input;
using PoseSnake.Presentation;

namespace PoseSnake.UI
{
    /// <summary>
    /// UI 总装（Boot 唯一需要认识的对象）：建 Canvas / CanvasScaler / EventSystem / 遥控器导航层，
    /// 创建标题页、HUD、设置、暂停、结算、启动六层，把遥控器的 OK / Back / 菜单翻译成界面语义，
    /// 并且每帧只做四件事 —— 采一帧 HudModel、同步相机视口的逻辑像素、把模型喂给各层、跑一帧导航。
    /// 玩法职责：
    ///   · **谁创建**：Boot 在 world / presenter 建好之后调 <see cref="Create"/>，传当前人数；
    ///   · **每帧喂什么**：<see cref="Tick"/> 的 (realDt, world, poses, phase, presenter) —— world 只读公开快照，
    ///     poses 是每个真人槽位的 PoseDebug，phase 是启动 / 对局阶段，presenter 用来同步视口、小地图视野框与结算列距；
    ///   · **事件怎么转成提示**：开始 / 取消 / 重试 / 再来一局 / 跳过演出 / 暂停 / 人数，全部以事件抛给 Boot，
    ///     UI 自己不建世界、不调 world.Start、不改 Tuning 之外的任何东西；
    ///   · **输入**：本类一个键都不读。D-pad / OK / Back / 长按全部走 <see cref="UiNav"/>
    ///     （焦点图见 <see cref="UiNavSpec"/> 与 docs/TV_INPUT_NOTES.md）；鼠标点击仍然可用，只是不再是必经之路；
    ///   · **逻辑像素**：视口按 UiLayout.LogicalViewport（Screen / uiScale，uiScale = min(w/1920, h/1080)）传给
    ///     ArenaPresenter.SetViewport，这是手机档判定的唯一口径（TECH_DESIGN / PRESENTATION_NOTES §9.1）。
    /// </summary>
    public sealed class UiRoot
    {
        private enum ScreenKind
        {
            Title = 0,
            Game = 1,
            Result = 2
        }

        private RectTransform _root;
        private int _playerCount = 1;
        private ScreenKind _screen = ScreenKind.Title;
        private bool _paused;
        private bool _bootVisible;
        private HudModel _model;
        private PoseLog _log;
        private Texture[] _cameraTextures;
        private float _lastLaneSpan = -1f;
        private float _lastLogicalW = -1f;
        private float _lastLogicalH = -1f;

        private UiNav _nav;
        private UiScreenId _navScreen = UiScreenId.None;

        private TitleScreen _title;
        private HudView _hud;
        private SettingsPanel _settings;
        private PauseLayer _pause;
        private ResultScreen _result;
        private BootPanel _boot;
        private ReadyLayer _ready;
        private Button _quickPlay;

        /// <summary>点「开始游戏」（启动体感）。</summary>
        public event Action StartRequested;

        /// <summary>编辑器开发键盘开局（「先用方向键玩」/「直接开玩」；产品路径上不会触发）。</summary>
        public event Action KeyboardRequested;

        /// <summary>要取消正在进行的启动。</summary>
        public event Action CancelBootRequested;

        /// <summary>启动失败后点「重新尝试」。</summary>
        public event Action RetryBootRequested;

        /// <summary>结算页「再来一局」（遥控器默认焦点）。</summary>
        public event Action RestartRequested;

        /// <summary>结算页「跳过演出」。</summary>
        public event Action SkipStageRequested;

        /// <summary>暂停页「返回主界面」（结束本局回标题页；停世界 / 清绑定 / 释放表现层由 BootFlow 做）。</summary>
        public event Action LeaveToTitleRequested;

        /// <summary>人数选择（1 / 2）变化。</summary>
        public event Action<int> PlayerCountChosen;

        /// <summary>暂停状态变化（Boot 用 ui.Paused 决定这一帧 dt 是否为 0）。</summary>
        public event Action<bool> PauseChanged;

        /// <summary>画布根节点。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>遥控器导航层（诊断 / 外部驱动用）。</summary>
        public UiNav Nav
        {
            get { return _nav; }
        }

        /// <summary>当前是否暂停（Boot 每帧开始读它）。</summary>
        public bool Paused
        {
            get { return _paused; }
        }

        /// <summary>当前人数。</summary>
        public int PlayerCount
        {
            get { return _playerCount; }
        }

        /// <summary>设置面板（Boot 可以 BindLog / 读 IsOpen）。</summary>
        public SettingsPanel Settings
        {
            get { return _settings; }
        }

        /// <summary>标题页（Boot 可以展开玩法说明 / 读人数）。</summary>
        public TitleScreen Title
        {
            get { return _title; }
        }

        /// <summary>标题页开始按钮文案（开始游戏 / 取消启动 / 重新尝试 / 已就绪）。</summary>
        public void SetStartLabel(string label, bool interactable)
        {
            _title.SetStartLabel(label, interactable);
        }

        /// <summary>当前 HUD 数据快照（只读，调试用）。</summary>
        public HudModel Model
        {
            get { return _model; }
        }

        /// <summary>建整套 UI（空场景直接可用；不需要场景 / 预制体）。</summary>
        public static UiRoot Create(int playerCount)
        {
            UiRoot ui = new UiRoot();
            ui.Build(playerCount);
            return ui;
        }

        private void Build(int playerCount)
        {
            GameObject go = new GameObject("PoseSnakeUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.hideFlags = HideFlags.DontSave;
            _root = go.GetComponent<RectTransform>();
            Canvas canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            canvas.pixelPerfect = false;

            CanvasScaler scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(UiLayout.RefW, UiLayout.RefH);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            scaler.referencePixelsPerUnit = 100f;

            EnsureEventSystem();

            _nav = new UiNav();

            _model = new HudModel();
            _playerCount = playerCount >= 2 ? 2 : 1;
            _cameraTextures = new Texture[2];

            // 兄弟顺序 = 绘制顺序：暂停遮罩在 HUD 下面（只压战场），标题 / 启动层在最上面
            _pause = new PauseLayer();
            _pause.Build(_root, _nav);

            _hud = new HudView();
            _hud.Build(_root, _playerCount);

            _result = new ResultScreen();
            _result.Build(_root, _nav);

            _title = new TitleScreen();
            _title.Build(_root, _nav);

            _settings = new SettingsPanel();
            _settings.Build(_root, _nav);

            _boot = new BootPanel();
            _boot.Build(_root, _nav);

            // 准备层（等举手）：在启动层之上、暂停层之上（暂停时由 TogglePause 临时收起）
            _ready = new ReadyLayer();
            _ready.Build(_root);

            _quickPlay = BuildQuickPlay();

            // 性能面板：画布根的最后一条兄弟 = 渲染顺序最上，任何层（标题 / 启动 / 准备 / 暂停 / 设置 / 结算）
            // 都盖不住它；它也不受 HUD 根的显隐影响（准备阶段 ShowReady 会把整个局内 HUD 收起来）。
            _hud.BuildPerf(_root);

            WireEvents();
            ShowTitle(_playerCount);

            Debug.Log("[UI] 中文字体：" + (string.IsNullOrEmpty(UiFont.ChosenName) ? "内置兜底" : UiFont.ChosenName)
                + " · " + UiFont.Trace + " · " + UiFont.DescribeInstalled());
            Debug.Log("[UI] 遥控器导航：屏幕 " + UiNavSpec.Screens.Length + " 个 · 标题绑定 " + _nav.BoundCount(UiScreenId.Title)
                + " 个控件 · 设置绑定 " + _nav.BoundCount(UiScreenId.Settings)
                + " 个 · 开发键盘=" + (UiDevPolicy.KeyboardFallbackAllowed ? "开（仅编辑器）" : "关"));
        }

        /// <summary>
        /// 右上角「直接开玩」：**只有编辑器构建 + 开发开关打开才有**（产品路径上没有键盘，也就没有这个按钮）。
        /// </summary>
        private Button BuildQuickPlay()
        {
            if (!UiDevPolicy.KeyboardFallbackAllowed) return null;

            Button b = UiKit.NewButton("QuickPlay", _root, UiTexts.QuickPlay, 13, new Color(0.06f, 0.16f, 0.12f, 0.97f), new Color(0.86f, 1f, 0.80f, 1f));
            UiKit.Place((RectTransform)b.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-UiLayout.Edge, -UiLayout.Edge), new Vector2(150f, 40f));
            Image img = b.targetGraphic as Image;
            if (img != null) img.color = new Color(0.06f, 0.16f, 0.12f, 0.97f);
            if (_nav != null)
            {
                _nav.BindButton(UiScreenId.Title, UiNavSpec.TitleQuickPlay, b);
                _nav.Commit(UiScreenId.Title);
            }
            return b;
        }

        private void EnsureEventSystem()
        {
            EventSystem es = EventSystem.current;
            if (es == null) es = UnityEngine.Object.FindObjectOfType<EventSystem>();
            if (es == null)
            {
                GameObject go = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                go.hideFlags = HideFlags.DontSave;
                es = go.GetComponent<EventSystem>();
            }
            if (es != null)
            {
                // D-pad / OK 由 UiNav 自己处理（带首次延迟与重复速率，见 UiNav 常量）：
                // 关掉 InputModule 的自动导航与自动提交，否则同一帧两条路都会动焦点 / 提交两次。
                // 注意这只关 move/submit/cancel，鼠标点击（pointer 事件）不受影响。
                es.sendNavigationEvents = false;
            }
        }

        private void WireEvents()
        {
            _title.StartRequested += delegate { Emit(StartRequested); };
            _title.KeyboardRequested += delegate { Emit(KeyboardRequested); };
            _title.PlayerCountChosen += ApplyPlayerCount;
            _boot.ActionRequested += delegate
            {
                if (_boot.Failed) Emit(RetryBootRequested);
                else Emit(CancelBootRequested);
            };
            _boot.KeyboardRequested += delegate { Emit(KeyboardRequested); };
            _result.SkipRequested += delegate { Emit(SkipStageRequested); };
            _result.RestartRequested += delegate { Emit(RestartRequested); };
            // 结算页「返回主界面」：与暂停层**共用同一个出口**（不再新开一条回标题链路），
            // BootFlow 只订阅 LeaveToTitleRequested 一处，两个屏幕的行为天然一致。
            _result.LeaveRequested += delegate { Emit(LeaveToTitleRequested); };
            _pause.ResumeRequested += delegate { ResumeFromPause(); };
            _pause.SettingsRequested += delegate { OpenSettings(); };
            _pause.LeaveRequested += delegate { Emit(LeaveToTitleRequested); };
            _settings.Hint += ShowToast;
            if (_quickPlay != null) _quickPlay.onClick.AddListener(delegate { Emit(KeyboardRequested); });

            if (_nav != null)
            {
                _nav.BackRequested += HandleBack;
                _nav.MenuRequested += HandleMenu;
                _nav.DevLogRequested += HandleDevLog;
            }
        }

        private static void Emit(Action action)
        {
            if (action != null) action();
        }

        // ------------------------------------------------------------------
        // 屏幕切换
        // ------------------------------------------------------------------

        /// <summary>显示标题页（摄像头还没启动 / 从结算回来）。</summary>
        public void ShowTitle(int playerCount)
        {
            _screen = ScreenKind.Title;
            SetPlayerCount(playerCount);
            _title.Show();
            _title.SetStartLabel(UiTexts.StartGame, true);
            _hud.SetVisible(false);
            _result.Hide();
            _pause.Show(false);
            _settings.Hide();
            _boot.Hide();
            _ready.Hide();
            _bootVisible = false;
            _paused = false;
            UiKit.SetActive(_quickPlay, true);
        }

        /// <summary>进入对局（隐藏标题 / 结算 / 启动层，显示 HUD 与设置胶囊；D-pad 不做事）。</summary>
        public void ShowGame(int playerCount)
        {
            _screen = ScreenKind.Game;
            SetPlayerCount(playerCount);
            _model.ResetRound();
            _title.Hide();
            _result.Hide();
            _boot.Hide();
            _bootVisible = false;
            _hud.ResetRound();
            _hud.SetVisible(true);
            _hud.SetInfoOpen(false);
            _settings.Show();
            _settings.SetOpen(false);
            _pause.Show(false);
            _ready.Hide();
            _paused = false;
            UiKit.SetActive(_quickPlay, false);
        }

        /// <summary>显示结算页（文字与成绩牌；演出由表现层继续播）。</summary>
        public void ShowResult(RoundResult result)
        {
            _screen = ScreenKind.Result;
            _title.Hide();
            _boot.Hide();
            _bootVisible = false;
            _hud.SetVisible(false);
            _settings.Hide();
            _pause.Show(false);
            _ready.Hide();
            _paused = false;
            _result.Show(result, _playerCount);
            UiKit.SetActive(_quickPlay, false);
            _lastLaneSpan = -1f;
        }

        /// <summary>收起结算页（再来一局时先收，再 ShowGame）。</summary>
        public void HideResult()
        {
            _result.Hide();
            if (_screen == ScreenKind.Result) _screen = ScreenKind.Game;
        }

        /// <summary>结算演出是否走完（Boot 也可以不看 presenter，直接推）。</summary>
        public void SetResultSettled(bool settled)
        {
            _result.SetSettled(settled);
        }

        /// <summary>切人数（Boot 改完 world / presenter 之后调，或由标题页卡片触发）。</summary>
        public void SetPlayerCount(int playerCount)
        {
            _playerCount = playerCount >= 2 ? 2 : 1;
            _title.SetPlayerCount(_playerCount);
            _hud.SetPlayerCount(_playerCount);
        }

        private void ApplyPlayerCount(int count)
        {
            SetPlayerCount(count);
            if (PlayerCountChosen != null) PlayerCountChosen(_playerCount);
        }

        // ------------------------------------------------------------------
        // 启动六步 / 资源预取
        // ------------------------------------------------------------------

        /// <summary>开始启动：显示六步卡片，标题页的开始按钮变「取消启动」。</summary>
        public void BeginBoot()
        {
            _bootVisible = true;
            _boot.Begin();
            _title.SetStartLabel(UiTexts.CancelBoot, true);
            _title.SetHint(string.Empty);
        }

        /// <summary>推进启动步骤（waitedSec = 已经等待的秒数，&gt;= 2 才显示「已等待 N 秒」）。</summary>
        public void SetBootStage(BootStage stage, float waitedSec)
        {
            _boot.SetStage(stage, waitedSec);
        }

        /// <summary>启动失败：分类原因 + 解决建议 + 遥控器「重新尝试」/ Back 取消。</summary>
        public void SetBootFailure(BootFailureKind kind, string detail)
        {
            _boot.ShowFailure(kind, detail);
            string failureTitle = BootFailureInfo.For(kind).Title;
            _title.SetStartLabel(UiTexts.RetryBoot, true);
            _title.SetHint(failureTitle);
            if (_hud.Visible) _hud.ShowToast(failureTitle, 3f);
        }

        /// <summary>结束启动（ready = 成功；成功后标题页按钮写「已就绪」）。</summary>
        public void EndBoot(bool ready)
        {
            _bootVisible = false;
            _boot.Hide();
            _title.SetStartLabel(ready ? UiTexts.BootReady : UiTexts.StartGame, true);
        }

        /// <summary>编辑器开发键盘模式的可见提示（产品路径不存在：打包后没有键盘）。</summary>
        public void ShowDevKeyboardHint(string reason)
        {
            string text = string.IsNullOrEmpty(reason) ? "编辑器开发键盘模式（打包后没有键盘）" : reason;
            _title.SetHint(text);
            if (_hud.Visible) _hud.ShowToast(text, 4f);
        }

        /// <summary>标题页的资源预取进度（progress &lt; 0 隐藏；overrideText 非空时直接显示它）。</summary>
        public void SetAssetProgress(float progress01, string overrideText)
        {
            _title.SetAssetProgress(progress01, overrideText);
        }

        /// <summary>注入摄像头画面（真机由 SDK 提供；null = 灰色占位）。</summary>
        public void SetCameraTexture(int playerIndex, Texture texture)
        {
            if (_cameraTextures == null) return;
            if (playerIndex < 0 || playerIndex >= 2) return;
            _cameraTextures[playerIndex] = texture;
            _hud.SetCameraTexture(playerIndex, texture);
            if (_ready != null) _ready.SetCameraTexture(playerIndex, texture);
        }

        /// <summary>绑上体感日志（设置面板的条数 / 导出 / 录制开关）。</summary>
        public void BindPoseLog(PoseLog log)
        {
            _log = log;
            _settings.BindLog(log);
        }

        /// <summary>标题页的一行提示。</summary>
        public void SetTitleHint(string text)
        {
            _title.SetHint(text);
        }

        /// <summary>一条可见提示（局内走底部 toast，标题页走面板提示行）。</summary>
        public void ShowToast(string text)
        {
            if (_ready != null && _ready.Visible)
            {
                _ready.SetHint(text);
                return;
            }
            if (_hud.Visible) _hud.ShowToast(text, 2.8f);
            else _title.SetHint(text);
        }

        // ------------------------------------------------------------------
        // 准备层（等举手）：BootFlow 每帧推状态，UI 只显示
        // ------------------------------------------------------------------

        /// <summary>显示准备层（进入 CameraReady 阶段时调一次）。</summary>
        public void ShowReady(int playerCount)
        {
            if (_ready == null) return;
            _ready.Show(playerCount);
            // 准备阶段还没开局：局内 HUD（剩余时间 / 名次 / 榜单）先收起来，别和大标题叠在一起
            if (_hud != null) _hud.SetVisible(false);
        }

        /// <summary>收起准备层（开局 / 取消 / 回主界面）。</summary>
        public void HideReady()
        {
            if (_ready == null) return;
            _ready.Hide();
            // 回到局内（发车）时把 HUD 还回来；标题 / 结算页自己会隐藏 HUD
            if (_hud != null && _screen == ScreenKind.Game) _hud.SetVisible(true);
        }

        /// <summary>写一名玩家的准备状态（seen = 识别到人，bound = 骨骼已锁定，ready = 举手满，fill01 = 0~1 进度）。</summary>
        public void SetReadySlot(int index, bool seen, bool bound, bool ready, float fill01)
        {
            if (_ready == null || _paused) return;
            if (!_ready.Visible) _ready.Show(_playerCount);   // 暂停后恢复：准备层被临时收起，这里自动再显示
            _ready.SetSlot(index, seen, bound, ready, fill01);
        }

        /// <summary>准备层底部提示行（锁定 / 丢骨骼的反馈）。</summary>
        public void SetReadyHint(string text)
        {
            if (_ready == null) return;
            _ready.SetHint(text);
        }

        /// <summary>展开 / 收起设置面板（菜单键 / 局内长按 OK / 暂停页「设置」）。</summary>
        public void ToggleSettings()
        {
            if (!_settings.Visible) return;
            _settings.SetOpen(!_settings.IsOpen);
            if (_settings.IsOpen) _hud.SetInfoOpen(true);
        }

        /// <summary>展开设置面板（暂停页「设置」按钮）。</summary>
        private void OpenSettings()
        {
            if (_settings == null || !_settings.Visible) return;
            _settings.SetOpen(true);
            if (_hud.Visible) _hud.SetInfoOpen(true);
        }

        // ------------------------------------------------------------------
        // 每帧
        // ------------------------------------------------------------------

        /// <summary>
        /// 每帧唯一入口。world / presenter 允许为 null（标题页）。
        /// 调用顺序：视口同步 → 采快照 → HUD → 暂停层 → 设置诊断 → 结算对齐 → 遥控器导航。
        /// </summary>
        public void Tick(float realDt, GameWorld world, PoseDebug[] poses, HudPhase phase, ArenaPresenter presenter)
        {
            SyncViewport(presenter);

            int poseCount = poses == null ? 0 : poses.Length;
            _model.Capture(world, poses, poseCount, phase, _paused);
            // 最后 10 秒的秒针：读的正是刚采好的这一帧快照（Timed / TimeLeftSec）。
            // 暂停时世界时间不动 → 秒数不变 → 同一秒不会重复响；跨秒一次、出窗口自动复位。
            SfxBridge.TickCountdown(_model.Timed, _model.TimeLeftSec);
            if (presenter != null)
            {
                _model.SetViewRects(
                    SimSpace.ToSimRect(presenter.CameraRig.ViewRectWorld(0)),
                    SimSpace.ToSimRect(presenter.CameraRig.ViewRectWorld(presenter.Panes > 1 ? 1 : 0)),
                    presenter.Panes);
            }

            if (_hud.Visible) _hud.Tick(_model, realDt);
            _hud.TickPerf(realDt);   // 性能面板独立刷新：准备 / 暂停 / 标题 / 结算时也在
            UpdatePoseHint(poses, poseCount, phase, realDt);
            if (_paused) _pause.Tick(_model);
            if (_settings.IsOpen) _settings.Tick(_model, realDt);
            if (_ready != null && _ready.Visible) _ready.Tick(realDt);
            TickResultStage(presenter);

            TickNav(realDt);
        }

        private float _poseBadSec;
        private float _poseHintCooldown;

        /// <summary>
        /// 站位提示：姿态连续不可信（贴画面边缘导致左右肩塌成一个点 / 上身没入镜）时，
        /// 在底部提示条上告诉玩家"站到中间"。体感玩家看不了日志，这条提示比什么都直接。
        /// 条件消失立刻复位，正常游玩时不会反复弹。
        /// </summary>
        private void UpdatePoseHint(PoseDebug[] poses, int poseCount, HudPhase phase, float realDt)
        {
            bool inGame = phase == HudPhase.Playing || phase == HudPhase.CameraReady;
            if (!inGame || poseCount <= 0 || poses == null)
            {
                _poseBadSec = 0f;
                _poseHintCooldown = 0f;
                return;
            }

            PoseDebug p = poses[0];
            bool bad = !p.Seen || PoseSourceBase.ReasonLowShoulder.Equals(p.Reason);

            if (!bad)
            {
                _poseBadSec = 0f;
                _poseHintCooldown = 0f;
                return;
            }

            _poseBadSec += realDt;
            if (_poseBadSec < 0.6f) return;      // 抖一帧不提示
            if (_poseHintCooldown > 0f)
            {
                _poseHintCooldown -= realDt;
                return;
            }

            _poseHintCooldown = 1.6f;
            _hud.ShowToast("站到画面中间，让上半身完整入镜", 1.2f);
        }

        /// <summary>
        /// 结算页每帧：对齐成绩牌列距 + 把舞台的文字标签（名次牌 / 刻度数字 /「突破屏幕！」）刷到 UGUI 上。
        /// 舞台没在演也走一遍：那样「再来一局」立刻可点、标题立刻可见（否则演出缺失时标题会永远淡出）。
        /// </summary>
        private void TickResultStage(ArenaPresenter presenter)
        {
            if (_screen != ScreenKind.Result || presenter == null) return;

            ResultStage stage = presenter.ResultStage;
            if (stage == null)
            {
                _result.SetSettled(true);
                return;
            }

            float span = stage.Active ? stage.LaneSpan : UiLayout.DefaultLaneSpan;
            if (Mathf.Abs(span - _lastLaneSpan) > 0.004f)
            {
                _lastLaneSpan = span;
                _result.AlignToStage(span);
            }
            _result.ApplyStage(stage);
            _result.SetSettled(!stage.Active || stage.Done);
        }

        private void SyncViewport(ArenaPresenter presenter)
        {
            if (presenter == null) return;
            float w, h;
            UiLayout.LogicalViewport(Screen.width, Screen.height, out w, out h);
            if (Mathf.Abs(w - _lastLogicalW) < 0.5f && Mathf.Abs(h - _lastLogicalH) < 0.5f) return;
            _lastLogicalW = w;
            _lastLogicalH = h;
            presenter.SetViewport(w, h);
            Debug.Log("[UI] 逻辑视口 " + w + "×" + h + "（设备 " + Screen.width + "×" + Screen.height + "）");
        }

        // ------------------------------------------------------------------
        // 遥控器导航（本类不读键；键位表在 UiNav / docs/TV_INPUT_NOTES.md）
        // ------------------------------------------------------------------

        private void TickNav(float realDt)
        {
            if (_nav == null) return;

            UiScreenId want = ResolveNavScreen();
            if (want != _navScreen)
            {
                _navScreen = want;
                _nav.Activate(want);
            }
            _nav.Tick(realDt);

            // 标题页开局只认「确认键」，并且**优先归焦点控件**：
            //   · 焦点在「开始游戏」上：OK 由按钮自己的提交路径触发（默认焦点就是它）；
            //   · 焦点在「角色」/ 人数卡 / 玩法说明上：OK 只做那一件事，绝不开局；
            //   · 方向键 / 返回键永远不是开局信号 —— 这里曾经写的是 Input.anyKeyDown（AnyInputDown），
            //     D-pad 也算任意键，于是标题页按 ←/→ 直接开局（本次修复的根因）。
            // 只有「焦点掉光」（没有任何可用控件）这种极端情况才用确认键兜底，正常路径不会走到。
            if (_navScreen == UiScreenId.Title && _nav.AnyConfirmDown && string.IsNullOrEmpty(_nav.FocusedKey))
            {
                Emit(StartRequested);
            }
        }

        /// <summary>当前该由哪个屏幕持有焦点（启动层 &gt; 设置弹层 &gt; 设置 &gt; 暂停 &gt; 标题 / 结算 / 局内）。</summary>
        private UiScreenId ResolveNavScreen()
        {
            if (_boot != null && _boot.Visible) return UiScreenId.Boot;
            if (_settings != null && _settings.Visible)
            {
                if (_settings.IsModePopupOpen) return UiScreenId.SettingsMode;
                if (_settings.IsOpen) return UiScreenId.Settings;
            }
            if (_paused) return UiScreenId.Pause;
            switch (_screen)
            {
                case ScreenKind.Title: return UiScreenId.Title;
                case ScreenKind.Result: return UiScreenId.Result;
                default: return UiScreenId.Game;
            }
        }

        /// <summary>
        /// 遥控器 Back：暂停 / 返回 / 关闭面板。
        /// 优先级：模式弹层 → 设置面板 → 启动层 → 暂停 → 结算（未播完则跳过演出）→ 标题（先收说明）→ 局内（暂停）。
        /// </summary>
        private void HandleBack()
        {
            if (_settings != null && _settings.IsModePopupOpen)
            {
                _settings.CloseModePopup();
                return;
            }
            if (_settings != null && _settings.Visible && _settings.IsOpen)
            {
                _settings.SetOpen(false);
                return;
            }
            if (_bootVisible)
            {
                Emit(CancelBootRequested);
                return;
            }
            if (_paused)
            {
                TogglePause();
                return;
            }
            if (_screen == ScreenKind.Result)
            {
                if (!_result.Settled) Emit(SkipStageRequested);
                return;
            }
            if (_screen == ScreenKind.Title)
            {
                if (_title.RulesOpen)
                {
                    _title.SetRulesOpen(false);
                    _title.SetHint(string.Empty);
                }
                else
                {
                    _title.SetHint("按 OK 开始游戏 · 菜单键打开设置");
                }
                return;
            }
            if (_screen == ScreenKind.Game) TogglePause();
        }

        /// <summary>菜单键 / 局内长按 OK：展开或收起设置面板。</summary>
        private void HandleMenu()
        {
            if (_settings == null || !_settings.Visible)
            {
                ShowToast("设置要在开局后才能打开：先按 OK 开始游戏");
                return;
            }
            if (_settings.IsModePopupOpen)
            {
                _settings.CloseModePopup();
                return;
            }
            ToggleSettings();
        }

        /// <summary>仅编辑器的 L 键：立刻导出体感日志（打包后 UiNav 不再读这个键）。</summary>
        private void HandleDevLog()
        {
            if (_log != null && _screen == ScreenKind.Game) ExportLogNow();
        }

        /// <summary>暂停页「继续游戏」/ Back：继续对局（Boot 每帧读 Paused 决定 dt）。</summary>
        private void ResumeFromPause()
        {
            if (_paused) TogglePause();
        }

        /// <summary>暂停 / 继续（Boot 每帧读 Paused 决定 dt）。</summary>
        public void TogglePause()
        {
            if (_screen != ScreenKind.Game) return;
            _paused = !_paused;
            _pause.Show(_paused);
            if (_paused)
            {
                _pause.Tick(_model);
                _settings.SetOpen(false);
                _hud.SetInfoOpen(false);
                if (_ready != null) _ready.Hide();
            }
            if (PauseChanged != null) PauseChanged(_paused);
        }

        private void ExportLogNow()
        {
            try
            {
                PoseLogExport export = _log.ExportJson();
                ShowToast("已导出 " + export.Name + "（" + export.Records + " 条）");
            }
            catch (Exception e)
            {
                ShowToast("导出失败：" + e.Message);
            }
        }

        /// <summary>释放 UI 对象（换场景 / 退出）。EventSystem 是公共设施，不在这里销毁。</summary>
        public void Dispose()
        {
            if (_nav != null)
            {
                try
                {
                    _nav.ClearFocus();
                }
                catch (Exception)
                {
                    // 释放阶段不该因为焦点回调再抛一次
                }
                _nav = null;
            }
            _navScreen = UiScreenId.None;
            if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
            _root = null;
        }
    }
}
