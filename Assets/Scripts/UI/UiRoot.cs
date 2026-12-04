using System;
using System.Reflection;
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

        /// <summary>
        /// 标题态（<see cref="ScreenKind.Title"/>）下的子页面：UI-v2 把原来的"一页竖列表"拆成
        /// 主页（第 0 屏）→ 选择模式（第 1 屏）两页。**局内 / 结算 / 启动 / 暂停的判定完全不变**，
        /// 只是"标题态"多了一个子页标记，供 <see cref="ResolveNavScreen"/> 与返回键使用。
        /// </summary>
        private enum TitlePage
        {
            Home = 0,
            /// <summary>选择模式页（原「菜单 / 人数选择」；模式 + 人数都在这一页上选）。</summary>
            Mode = 1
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
        private int _topOverlay;   // 0 = 无弹层（性能面板在最上）/ 1 = 暂停 / 2 = 设置

        private UiNav _nav;
        private UiScreenId _navScreen = UiScreenId.None;

        private TitleScreen _title;
        private HomeScreen _home;
        private ModeScreen _mode;
        /// <summary>角色段位榜（选模式页「角色段位」进来；只读，压在选择模式页之上）。</summary>
        private RoleTierScreen _roleTier;
        private TitlePage _page = TitlePage.Home;
        private HudView _hud;
        private PlayerHeadTags _headTags;
        private SettingsPanel _settings;
        private PauseLayer _pause;
        private ResultScreen _result;
        private BootPanel _boot;
        private ReadyLayer _ready;
        private SelectScreen _select;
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

        /// <summary>
        /// 选择模式页按了 OK 确定人数（模式 <c>0 = 普通 / 1 = 大魔王</c>，人数 1 / 2）。
        /// BootFlow 收到后先把模式与人数落地，再请求启动（六步 → 准备页）；UI 自己不开局。
        /// </summary>
        public event Action<int, int> ModeChosen;

        /// <summary>
        /// 选角屏「开始游戏」（两位都确定；1P 格子号, 2P 格子号；单人时第二个参数 = -1）。
        /// BootFlow 收到后真正发车（world.Start），UI 自己不开局。
        /// </summary>
        public event Action<int, int> SelectConfirmed;

        /// <summary>选角屏按返回键（回准备页，已选保留）。BootFlow 负责隐藏选角屏并回到 Ready 态。</summary>
        public event Action SelectBackRequested;

        /// <summary>
        /// 准备页（等举手）按返回键 → 回**选择模式的 Choose 默认态**（返回层级：准备(2) → 选择模式(1)）。
        /// UI 只抛事件：清举手进度 / 绑定候选 / ReadyStartGate 与状态机回 ModeSelect 都由 BootFlow 落地。
        /// </summary>
        public event Action ReadyBackRequested;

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

        /// <summary>主页（UI-v2 第 0 屏）。</summary>
        public HomeScreen Home
        {
            get { return _home; }
        }

        /// <summary>选择模式页（原「菜单 / 人数选择」）。Boot 用它订阅「模式 + 人数」的确定事件。</summary>
        public ModeScreen Mode
        {
            get { return _mode; }
        }

        /// <summary>当前是否停在使用模式页（诊断 / 断言用）。</summary>
        public bool OnModePage
        {
            get { return _screen == ScreenKind.Title && _page == TitlePage.Mode; }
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

            // 兄弟顺序 = 绘制顺序。暂停层建得最早（原本只打算压战场），但它和设置都是**弹层**：
            // 谁打开谁 BringToFront()（挪到最后一条兄弟），保证压住 HUD 的榜单 / 名次 / 胶囊 / 按键条 / 性能面板。
            _pause = new PauseLayer();
            _pause.Build(_root, _nav);

            _headTags = new PlayerHeadTags(_root);  // 战场标记在 HUD 与弹层之下
            _hud = new HudView();
            _hud.Build(_root, _playerCount);

            _result = new ResultScreen();
            _result.Build(_root, _nav);

            _title = new TitleScreen();
            _title.Build(_root, _nav);

            // UI-v2 新首屏：主页（任意键）→ 选择模式（两张模式卡 + 卡上的人数选择器）。
            // 老标题页**继续建、继续持有**（BootFlow 仍在调用它的 SetStartLabel / SetHint / SetAiPlayMode），
            // 只是不再显示 —— 用户口径：老的那些行这一轮先不删。
            // 建在 title 之后 = 画在它上面；又建在 settings / boot / ready / 暂停之前 = 弹层仍然压得住首屏。
            _home = new HomeScreen();
            _home.Build(_root, _nav);
            _mode = new ModeScreen();
            _mode.Build(_root, _nav);

            // 角色段位榜（选模式页「角色段位」按钮进来）：建在选模式页之后 = 画在它上面；
            // 又建在 settings / boot / ready 之前 = 那些弹层照样压得住它（本屏只在标题态出现，不会与局内弹层共存）。
            _shop = new DemonShopScreen();
            _shop.Build(_root);
            _shop.ExitRequested = HideShop;
            _roleTier = new RoleTierScreen();
            _roleTier.Build(_root, _nav);

            _settings = new SettingsPanel();
            _settings.Build(_root, _nav);
            // 线框图版：镜头贴在左上角 (0,0)，而设置胶囊是按「界面带高」摆的 —— BandH 归零后它会正好压住镜头。
            // 本轮不动 SettingsPanel.cs（只改布局），在这里把胶囊挪到镜头下方、贴左边并缩到 240×26。
            PlaceSettingsCapsule();

            _boot = new BootPanel();
            _boot.Build(_root, _nav);

            // 准备层（等举手）：在启动层之上、暂停层之上（暂停时由 TogglePause 临时收起）。
            // 传入 nav = 两张玩家卡顶部的头像框注册成 UiScreenId.Ready 的可聚焦控件（OK = 请求平台选角）。
            _ready = new ReadyLayer();
            _ready.Build(_root, _nav);

            // 选角屏（UI-v2 第 8 屏）：准备完成之后弹出，建在准备层之上（同一个画布，压住准备卡）。
            _select = new SelectScreen();
            _select.Build(_root, _nav);

            _quickPlay = BuildQuickPlay();

            // 性能面板：画布根的最后一条兄弟 = 渲染顺序最上，任何层（标题 / 启动 / 准备 / 暂停 / 设置 / 结算）
            // 都盖不住它；它也不受 HUD 根的显隐影响（准备阶段 ShowReady 会把整个局内 HUD 收起来）。
            _hud.BuildPerf(_root);
            UiTextHealth.Attach(_root);   // 文字自愈看门狗：长会话里字形图集失效时自动重建（真机同逻辑，只编辑器打日志）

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
            // 2026-11-30：按钮皮统一到暂停页胶囊后，**不能再**给底图叠一层深绿 tint ——
            // Image.color 是乘在贴图上的，原来的 (0.06,0.16,0.12) 会把深蓝胶囊乘成近黑（实测 #03090D）。
            // 这里重新贴一次统一皮（= 把 color 复位成白），开发按钮和产品按钮长得一样。
            Image img = b.targetGraphic as Image;
            if (img != null) UiKit.SkinButton(img);
            if (_nav != null)
            {
                _nav.BindButton(UiScreenId.Title, UiNavSpec.TitleQuickPlay, b);
                _nav.Commit(UiScreenId.Title);
            }
            return b;
        }

        /// <summary>
        /// 把「设置 / 调试」胶囊从界面带里挪到镜头下方（线框图版没有界面带，它原本正好压在左上角镜头上）。
        /// 只改位置与尺寸：SettingsPanel 内部控件全部相对胶囊 rect 锚定，跟着走；
        /// 左侧 3px 强调条的固定高 34 也一起收到 26，否则会从胶囊上下各露出 4px。
        /// </summary>
        private float _capsuleSkillOffset = -1f;

        private void PlaceSettingsCapsule()
        {
            if (_settings == null || _settings.Root == null) return;
            Transform capsule = _settings.Root.Find("Capsule");
            if (capsule == null) return;
            _capsuleSkillOffset = _hud != null && _hud.Visible ? _hud.SkillStackOffset : 0f;
            UiKit.Place((RectTransform)capsule, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(UiLayout.Edge, -UiLayout.SettingsCapsuleTop - _capsuleSkillOffset),
                new Vector2(UiLayout.SettingsCapsuleW, UiLayout.SettingsCapsuleH));
            Transform accent = capsule.Find("Accent");
            if (accent != null)
            {
                UiKit.Place((RectTransform)accent, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero,
                    new Vector2(3f, UiLayout.SettingsCapsuleH));
            }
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
            // ---- UI-v2 首屏 ----
            _home.AnyKey += ShowModeSelect;                 // 任意键 / OK / 点屏 → 选择模式（Choose 态）
            // 选模式页只有**一个**出口事件：一次带回「模式 + 人数」（顺序 = BootFlow.ProcessRequests 的落地顺序）。
            // 原来「人数卡」的 PlayerCountChosen + StartRequested 两条链已经合并进它。
            _mode.Confirmed += ApplyModeConfirmed;
            // 「角色段位」按钮（正式包也有）：进只读段位榜；返回键 / 底部「返回」都回选模式页。
            _mode.RoleTierRequested += ShowRoleTier;
            _mode.ShopRequested += ShowShop;
            if (_roleTier != null) _roleTier.BackRequested += HideRoleTier;
            // 开发版「测试功能」按钮（2026-11-25 从已删除的 UI/MenuScreen.cs 搬回选择模式页，仅开发版存在）：
            //   · AI 代玩 = 转发给老标题页那只出口：BootFlow 唯一订阅的是 `_ui.Title.AiPlayToggled`，删菜单页时
            //     `_ui.Menu.AiPlayToggled` 那条订阅一起没了，而本轮不改 Boot/ —— 见 TitleScreen.RequestAiPlayToggle。
            //   · 「练习:开/关」那只随练习模式一起彻底删除（2026-11-25），不再有这条链路。
            _mode.AiPlayToggled += delegate(bool on) { if (_title != null) _title.RequestAiPlayToggle(on); };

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
            _select.StartPressed += delegate
            {
                int p1 = _select.Picked(0);
                int p2 = _select.Picked(1);
                Debug.Log("[UI] 选角确认：1P=" + p1 + " / 2P=" + p2);
                if (SelectConfirmed != null) SelectConfirmed(p1, p2);
            };
            _select.BackRequested += delegate { if (SelectBackRequested != null) SelectBackRequested(); };
            _pause.ResumeRequested += delegate { ResumeFromPause(); };
            _pause.SettingsRequested += delegate { OpenSettings(); };
            _pause.LeaveRequested += delegate { Emit(LeaveToTitleRequested); };
            _settings.Hint += ShowToast;
            if (_quickPlay != null) _quickPlay.onClick.AddListener(delegate { Emit(KeyboardRequested); });

            if (_nav != null)
            {
                _nav.BackRequested += Back;
                _nav.MenuRequested += HandleMenu;
                _nav.DevLogRequested += HandleDevLog;
                // ←/→ 的「改值」通道（UiNavKind.Stepper）。选模式页的人数选择器靠它切 1 人 / 2 人；
                // 标题页的步进器自己也在用同一个事件（两处按 key 过滤，互不串台）。
                _nav.StepRequested += HandleNavStep;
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
            ShowHome(playerCount);
        }

        /// <summary>
        /// 显示**主页**（UI-v2 第 0 屏）。名字仍叫 ShowTitle 的那个入口留给 BootFlow：
        /// 「回主界面」落到主页，返回键在主页 = 挂起回平台。
        /// </summary>
        public void ShowHome(int playerCount)
        {
            Sfx.EnterMenuMusic();
            _screen = ScreenKind.Title;
            _page = TitlePage.Home;
            SetPlayerCount(playerCount);
            _home.Show();
            _mode.Hide();
            _title.Hide();                // 老标题页这一轮不删，但不再显示
            _title.SetStartLabel(UiTexts.StartGame, true);
            _hud.SetVisible(false);
            _hud.SetPauseHidden(false);   // 暂停时直接返回主界面：把被收起的榜单 / 名次块复位，下一局开局就是全的
            _result.Hide();
            _pause.Show(false);
            _settings.Hide();
            _boot.Hide();
            _ready.Hide();
            if (_roleTier != null) _roleTier.Hide();   // 段位榜是标题态的子页：回主页时一起收掉
            if (_select != null)
            {
                _select.Hide();
                _select.ResetAll();   // 回主界面 = 新会话：选角状态不许带进下一局
            }
            _bootVisible = false;
            _paused = false;
            UiKit.SetActive(_quickPlay, true);
            // 主页不是对局画面：性能读数在这里既没有语义，又会压住"任意键"那一行的留白
            _hud.SetPerfVisible(false);
        }

        /// <summary>
        /// 显示**选择模式**（主页之后的第一屏；原「菜单 / 人数选择」）：由主页的「任意键」触发。
        /// 一进屏就是 **Choose 默认态**（两张模式卡、焦点在「普通模式」卡、人数未展开）。
        /// </summary>
        public void ShowModeSelect()
        {
            if (_screen != ScreenKind.Title) return;
            _page = TitlePage.Mode;
            _home.Hide();
            if (ShopVisible) _shop.Hide();
            if (_roleTier != null) _roleTier.Hide();   // 进选模式页 = 段位榜必然不在上面（防御性：任何入口都一致）
            _mode.ShowDefault();
            _mode.SetPlayerCount(_playerCount);
            _hud.SetPerfVisible(false);   // 选模式页保持干净：性能读数会压住标题下方
            _navScreen = UiScreenId.None; // 强制下一帧 Activate(Mode)：焦点落到「普通模式」卡
            Sfx.Play(SfxId.UiClick);
            Debug.Log("[Nav] 主页 → 选择模式（Choose 态 · 焦点=普通模式卡 · 人数未展开）");
        }

        /// <summary>选择模式 → 主页（Choose 态按返回，或下次回主界面）。</summary>
        public void ReturnToHome()
        {
            if (_screen != ScreenKind.Title) return;
            _page = TitlePage.Home;
            _mode.Hide();
            _home.Show();
            Debug.Log("[UI] 选择模式 → 主页");
        }

        /// <summary>
        /// 打开**角色段位榜**（选模式页「角色段位」按钮 → <see cref="ModeScreen.RoleTierRequested"/>）。
        /// 只读：本方法不改身份 / 不改座位绑定；榜自己按 <see cref="IdentityService.Roles"/> 读一遍分数。
        /// 焦点由下一帧 TickNav 的 ResolveNavScreen 切到 <see cref="UiScreenId.RoleTier"/>（默认焦点 = 返回）。
        /// </summary>
        private DemonShopScreen _shop;
        private bool _refocusShop;
        internal bool ShopVisible { get { return _shop != null && _shop.Visible; } }
        internal PoseDebug[] ShopPoses { get; set; }
        internal void ShowShop()
        {
            if (_screen != ScreenKind.Title || !_mode.Visible || ShopVisible) return;
            _mode.Hide(); _shop.Show(); _nav.ClearFocus();
            _navScreen = UiScreenId.None;
        }
        internal void HideShop()
        {
            if (!ShopVisible) return;
            _shop.Hide(); _mode.ShowDefault(); _mode.SetPlayerCount(_playerCount);
            _refocusShop = true; _navScreen = UiScreenId.None;
        }

        public void ShowRoleTier()
        {
            if (_roleTier == null) return;
            if (_screen != ScreenKind.Title) return;
            _page = TitlePage.Mode;          // 榜是选择模式页之上的一层：关掉它必须还回选择模式
            _mode.Hide();
            _roleTier.Show();
            _navScreen = UiScreenId.None;    // 强制下一帧 Activate(RoleTier)：焦点落到「返回」
            Debug.Log("[Nav] 选择模式 → 角色段位榜（只读 · 焦点=返回 · 返回键回选择模式）");
        }

        /// <summary>关闭角色段位榜 → 回**选择模式页**（Choose 默认态；人数不保留，与准备页返回同一口径）。</summary>
        public void HideRoleTier()
        {
            if (_roleTier == null || !_roleTier.Visible) return;
            _roleTier.Hide();
            if (_screen != ScreenKind.Title) return;
            _page = TitlePage.Mode;
            _mode.ShowDefault();
            _mode.SetPlayerCount(_playerCount);
            _navScreen = UiScreenId.None;    // 下一帧 Activate(Mode)：焦点回「普通模式」卡
            Debug.Log("[Nav] 角色段位榜 → 选择模式（Choose 默认态）");
        }

        /// <summary>角色段位榜是否显示中（诊断 / 断言用）。</summary>
        public bool RoleTierVisible
        {
            get { return _roleTier != null && _roleTier.Visible; }
        }

        /// <summary>
        /// 准备页按返回 → **回选择模式的 Choose 默认态**（不是主页）：人数不保留、选择器收起、
        /// 遥控器焦点落回「普通模式」卡。会话侧清理（举手进度 / 绑定 / ReadyStartGate）由 BootFlow 先做，
        /// 本方法只负责把界面切回去（隐藏准备层 / HUD / 暂停 / 启动层）。
        /// 主页返回（挂起回平台）与局内返回（只弹暂停）都不经过这里。
        /// </summary>
        public void ShowModeFromReady()
        {
            _screen = ScreenKind.Title;
            _page = TitlePage.Mode;
            _home.Hide();
            _mode.ShowDefault();          // 默认态：普通模式卡 + 人数收起（不保留上一轮的人数）
            _mode.SetPlayerCount(_playerCount);
            _title.Hide();                // 老标题页这一轮不显示
            _hud.SetVisible(false);
            _hud.SetPauseHidden(false);
            _hud.SetPerfVisible(false);   // 与选模式页一致：这一屏不显示性能读数
            _result.Hide();
            _pause.Show(false);
            _settings.Hide();
            _boot.Hide();
            _bootVisible = false;
            _paused = false;
            _ready.Hide();
            if (_roleTier != null) _roleTier.Hide();   // 准备页返回走的是「回选择模式」：段位榜不该还压在上面
            if (_select != null)
            {
                _select.Hide();
                _select.ResetAll();       // 准备页还没进选角，会话边界顺手清干净（下一次准备完成重新弹）
            }
            UiKit.SetActive(_quickPlay, true);
            _navScreen = UiScreenId.None;   // 强制下一帧 Activate(Mode)，把焦点从局内屏幕挪回来
            Debug.Log("[Nav] 返回：准备→Choose（默认态 · 焦点=普通模式卡 · 人数未展开）");
        }

        /// <summary>
        /// 主页按返回 = **挂起到后台，回平台**（不是退出进程，也不弹任何东西）。
        /// 口径见 docs/PORTING_PLAYBOOK §3.3：主页是最外层，「返回」在电视盒子上等于"我不看了"。
        /// 为什么用反射而不是直接写 `AndroidJavaClass`：
        ///   · 这两个类型住在 UnityEngine.AndroidJNIModule 里，离线编译门禁的引用集没有它；
        ///     实测把该模块加进门禁会让 CoreModule 的整个类型面解析失败（1081 个 CS0246），
        ///     门禁就失效了。而"挂起"是唯一需要它的地方 —— 反射让真机行为与门禁都不打折；
        ///   · 反射失败只吞掉并打一行 warning：挂起失败不该影响界面（玩家还能继续按 OK）。
        /// 非 Android（编辑器）只打日志 —— 编辑器里按 Esc 直接把 Play 停掉会打断调试。
        /// </summary>
        private void SuspendToPlatform()
        {
            Debug.Log("[UI] 主页按返回：挂起到后台，回平台");
            if (Application.platform != RuntimePlatform.Android) return;

            try
            {
                Type cls = Type.GetType("UnityEngine.AndroidJavaClass, UnityEngine.AndroidJNIModule");
                if (cls == null) { Debug.LogWarning("[UI] 挂起失败：找不到 UnityEngine.AndroidJavaClass"); return; }

                object player = Activator.CreateInstance(cls, new object[] { "com.unity3d.player.UnityPlayer" });
                if (player == null) { Debug.LogWarning("[UI] 挂起失败：UnityPlayer 类建不出来"); return; }

                // currentActivity 是静态字段：GetStatic<T>(string)，泛型要显式关成 AndroidJavaObject
                MethodInfo getStatic = null;
                MethodInfo[] methods = cls.GetMethods();
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo m = methods[i];
                    if (m.Name != "GetStatic" || !m.IsGenericMethodDefinition) continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType == typeof(string)) { getStatic = m; break; }
                }
                if (getStatic == null) { Debug.LogWarning("[UI] 挂起失败：AndroidJavaClass.GetStatic 签名变了"); return; }

                object activity = getStatic.MakeGenericMethod(cls).Invoke(player, new object[] { "currentActivity" });
                if (activity == null) { Debug.LogWarning("[UI] 挂起失败：拿不到 currentActivity"); return; }

                // Activity.moveTaskToBack(true)：非泛型的 Call(string, params object[]) 就够（返回 void）
                MethodInfo call = activity.GetType().GetMethod("Call", new Type[] { typeof(string), typeof(object[]) });
                if (call == null) { Debug.LogWarning("[UI] 挂起失败：AndroidJavaObject.Call 签名变了"); return; }
                call.Invoke(activity, new object[] { "moveTaskToBack", new object[] { true } });
            }
            catch (Exception e)
            {
                Debug.LogWarning("[UI] 挂起到后台失败：" + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>进入对局（隐藏标题 / 结算 / 启动层，显示 HUD 与设置胶囊；D-pad 不做事）。</summary>
        public void ShowGame(int playerCount)
        {
            _screen = ScreenKind.Game;
            SetPlayerCount(playerCount);
            _model.ResetRound();
            _title.Hide();
            _home.Hide();
            _mode.Hide();
            _result.Hide();
            _boot.Hide();
            _bootVisible = false;
            _hud.ResetRound();
            _hud.SetVisible(true);
            _hud.SetPauseHidden(false);
            _hud.SetPerfVisible(true);   // 回到对局画面：性能读数还原（主页/菜单才收）
            _hud.SetInfoOpen(false);
            _settings.Show();
            _settings.SetOpen(false);
            _pause.Show(false);
            _ready.Hide();
            if (_roleTier != null) _roleTier.Hide();   // 进对局：标题态的段位榜必须收起
            // 新一局 / 启动成功：选角屏收起并清状态（下一次准备完成会重新弹一张干净的表格）。
            if (_select != null)
            {
                _select.Hide();
                _select.ResetAll();
            }
            _paused = false;
            UiKit.SetActive(_quickPlay, false);
        }

        /// <summary>显示结算页（文字与成绩牌；演出由表现层继续播）。</summary>
        public void ShowResult(RoundResult result)
        {
            Sfx.EnterMenuMusic();
            _screen = ScreenKind.Result;
            _title.Hide();
            _home.Hide();
            _mode.Hide();
            _boot.Hide();
            _bootVisible = false;
            _hud.SetVisible(false);
            _hud.SetPauseHidden(false);
            _hud.SetPerfVisible(true);   // 结算页保留性能读数（与改动前一致）
            _settings.Hide();
            _pause.Show(false);
            _ready.Hide();
            if (_roleTier != null) _roleTier.Hide();   // 结算页：标题态的段位榜必须收起
            if (_select != null) _select.Hide();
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
            _mode.SetPlayerCount(_playerCount);
            _hud.SetPlayerCount(_playerCount);
            if (_select != null) _select.SetPlayerCount(_playerCount);
        }

        private void ApplyPlayerCount(int count)
        {
            SetPlayerCount(count);
            if (PlayerCountChosen != null) PlayerCountChosen(_playerCount);
        }

        /// <summary>
        /// 选模式页按 OK 确定「模式 + 人数」：先把界面上的人数落地（分屏 / HUD / 选角一起切），
        /// 再把这一对值抛给 BootFlow（它先写模式标记与人数，再请求启动 → 六步 → 准备页）。
        /// UI 自己不启动、不开局。
        /// </summary>
        private void ApplyModeConfirmed(int mode, int players)
        {
            SetPlayerCount(players);
            if (ModeChosen != null) ModeChosen(mode, players);
        }

        /// <summary>
        /// ←/→ 的「改值」通道（<see cref="UiNavKind.Stepper"/>）：只有选模式页的**人数选择器**在这里落地。
        /// 其它步进器（标题页人数 / 角色）由各自屏幕订阅同一个事件，按 key 过滤，互不串台。
        /// </summary>
        private void HandleNavStep(string key, int delta)
        {
            if (_mode == null || !_mode.Visible || !_mode.CountOpen) return;
            if (key != UiNavSpec.ModeCount) return;
            _mode.Chevron(delta);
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

        internal int ReadyPreviewMask() { return _ready != null ? _ready.PreviewMask() : 0; }

        internal void SetReadyCameraFrame(YoudooGame.Core.CameraImageFrame frame)
        {
            if (_ready != null) _ready.SetSdkCameraFrame(frame);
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
            _mode.SetHint(text);       // 首屏现在是主页/选择模式：Boot 写的状态提示落在选模式页底部
        }

        /// <summary>
        /// 「AI 代玩」开关的显示同步（Boot 是唯一状态源；同步老标题页 + 选择模式页的开发版按钮读数）。
        /// </summary>
        public void SetAiPlayMode(bool on)
        {
            _title.SetAiPlayMode(on);
            _mode.SetAiPlayMode(on);     // 选择模式页的开发版「AI:开/关」读数（正式包没有按钮，方法照样可用）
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
            if (_hud != null && _screen == ScreenKind.Game)
            {
                _hud.SetVisible(true);
                // 准备 / 选角阶段把性能读数收了（选角屏要干净的整屏画面），发车后还原
                _hud.SetPerfVisible(true);
            }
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

        // ------------------------------------------------------------------
        // 选角屏（准备完成 → 选角 → 开局）
        // ------------------------------------------------------------------

        /// <summary>显示选角屏（人数 = 1 / 2）。**不清已选**：返回键回准备再回来时保留。</summary>
        public void ShowSelect(int playerCount, bool p2Optional = false, bool aiPlay = false)
        {
            if (_select == null) return;
            _select.Show(playerCount, p2Optional, aiPlay);
            if (_hud != null) _hud.SetVisible(false);
            if (_hud != null) _hud.SetPerfVisible(false);
            _navScreen = UiScreenId.None;   // 下一帧 TickNav 会 Activate(Select) 并把焦点放到 0 号格
        }

        /// <summary>收起选角屏（开局 / 回准备 / 回主界面）。</summary>
        public void HideSelect()
        {
            if (_select == null) return;
            _select.Hide();
            _navScreen = UiScreenId.None;
        }

        /// <summary>选角屏是否显示中（诊断 / BootFlow 兜底用）。</summary>
        public bool SelectVisible
        {
            get { return _select != null && _select.Visible; }
        }

        /// <summary>选角屏当前选中的格子（-1 = 未选）。</summary>
        public int SelectPick(int player)
        {
            return _select == null ? -1 : _select.Picked(player);
        }

        /// <summary>新会话清选角状态（回主界面 / 新一局）。</summary>
        public void ResetSelect()
        {
            if (_select != null) _select.ResetAll();
        }

#if UNITY_EDITOR
        /// <summary>主页生命周期自测专用：自动确定选角（产物中不存在）。</summary>
        public void SelectAutoPickAll()
        {
            if (_select != null) _select.AutoPickAll();
        }
#endif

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
            // 最后 10 秒的秒针：读的正是刚采好的这一帧快照（TimeLeftSec）。
            // 暂停时世界时间不动 → 秒数不变 → 同一秒不会重复响；跨秒一次、出窗口自动复位。
            SfxBridge.TickCountdown(_model.TimeLeftSec);
            if (presenter != null)
            {
                _model.SetViewRects(
                    SimSpace.ToSimRect(presenter.CameraRig.ViewRectWorld(0)),
                    SimSpace.ToSimRect(presenter.CameraRig.ViewRectWorld(presenter.Panes > 1 ? 1 : 0)),
                    presenter.Panes);
            }

            if (_hud.Visible) _hud.Tick(_model, realDt);
            if (!Mathf.Approximately(_capsuleSkillOffset, _hud.Visible ? _hud.SkillStackOffset : 0f))
                PlaceSettingsCapsule();
            _home.Tick(realDt);       // 主页：只跑「按任意键开始游戏」的 1.2s 闪烁
            _mode.Tick(realDt);       // 选模式页：只跟焦点框（←/→ 与 OK 走 UiNav 的导航图）
            if (_roleTier != null && _roleTier.Visible) _roleTier.Tick(realDt);   // 段位榜：收头像异步结果
            _hud.TickPerf(realDt);   // 性能面板独立刷新：准备 / 暂停 / 标题 / 结算时也在
            UpdatePoseHint(poses, poseCount, phase, realDt);
            if (_paused) _pause.Tick(_model);
            if (_settings.IsOpen) _settings.Tick(_model, realDt);
            if (_ready != null && _ready.Visible) _ready.Tick(realDt);
            // 选角屏：每帧喂当帧 PoseDebug（手腕 / 握拳）；暂停时不推进（否则冻结截图会被手腕继续改写）。
            if (_select != null && _select.Visible && !_paused) _select.Tick(realDt, poses);
            TickResultStage(presenter);

            TickNav(realDt);
            // GameLoop 已完成本帧相机更新；导航可能刚切换暂停，使用此刻的显隐。
            _headTags.Tick(world, presenter, _screen == ScreenKind.Game && phase == HudPhase.Playing
                && _hud.Visible && !_paused && !_settings.IsOpen);
            SyncOverlayOrder();   // 弹层谁打开谁在最上；都收起时把性能面板还原到最上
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
            _nav.DynamicMove = ShopVisible ? new Action<UiNavDirection>(_shop.Move) : null;
            _nav.DynamicSubmit = ShopVisible ? new Action(_shop.Submit) : null;
            if (_refocusShop && want == UiScreenId.Mode) { _nav.Focus(UiNavSpec.ModeShop); _refocusShop = false; }
            _nav.Tick(realDt);
            if (ShopVisible) _shop.Tick(realDt, ShopPoses);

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

            // UI-v2 主页：**这里才是真正的「任意键」**（与老标题页恰好相反 —— 主页没有可选内容，
            // 方向键按下去只可能意味着"我准备好了"）。三个入口都要算：确认键、任意键码、点屏热区（走 Button）。
            // 去向 = **选择模式**（Choose 态），不再是「选择人数」那独立一屏（已合并进选模式页）。
            if (_navScreen == UiScreenId.Home && !_mode.Visible && IsAnyKeyDown())
            {
                ShowModeSelect();
            }
        }

        /// <summary>
        /// 「任意键」判定（只给主页用）。与 <see cref="UiNav.AnyConfirmDown"/> 分开写，是因为
        /// 两者的语义正好相反：老标题页**不能**让方向键开局，主页**必须**让任意键过。
        /// 旧版 Input 不可用时静默返回 false（遥控器导航已经打过长告警，这里不再刷屏）。
        /// </summary>
        private static bool IsAnyKeyDown()
        {
            try
            {
                return UnityEngine.Input.anyKeyDown;
            }
            catch (Exception)
            {
                return false;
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
            if (ShopVisible) return UiScreenId.Game; // Dynamic shop rows own focus; no static Game focusables.
            // 选角屏（第 8 屏）：准备完成之后压在最上层，遥控器焦点归它（DPAD = 移动光标 / OK = 确定）。
            if (_select != null && _select.Visible) return UiScreenId.Select;
            // 角色段位榜（标题态之上的一层）：遥控器焦点归它（只有一个「返回」节点）。
            if (_roleTier != null && _roleTier.Visible) return UiScreenId.RoleTier;
            // 准备页（等举手）：两张玩家卡的头像框可聚焦（OK = 请求平台选角）。
            // 必须在 _screen 分支之前：准备阶段 _screen 已经是 Game，否则会被当成"局内无焦点"。
            if (_ready != null && _ready.Visible) return UiScreenId.Ready;
            switch (_screen)
            {
                // 标题态现在有两个子页：主页（任意键）与**选择模式**（两张模式卡 + 卡上人数选择器）。
                // 老标题页不再到达，它的焦点图只是为了别把既有验证拆掉而保留。
                case ScreenKind.Title: return _page == TitlePage.Mode ? UiScreenId.Mode : UiScreenId.Home;
                case ScreenKind.Result: return UiScreenId.Result;
                default: return UiScreenId.Game;
            }
        }

        /// <summary>
        /// 遥控器 Back（**唯一入口**：<see cref="UiNav.BackRequested"/> → 它；编辑器截图台 / 自动化也直接调它，
        /// 这样「返回」验证的就是玩家按下去的同一条链，而不是另写一份旁路）。
        /// 优先级：模式弹层 → 设置面板 → **大魔王积分面板** → 选角 → 启动层 → 暂停 → **准备页（回选择模式 Choose 态）**
        /// → 结算（未播完则跳过演出）→ 标题态（Count→Choose / Choose→主页 / 主页→挂起） → 局内（暂停）。
        /// 大魔王积分面板排在最前面（设置弹层之后）：它是一层压在结算页上的模态弹层，
        /// 返回键**只关面板**、停在结算页；面板关掉之后再按返回才走结算页原有的规则（未播完 = 跳过演出）。
        /// </summary>
        public void Back()
        {
            if (ShopVisible) { _shop.Back(); return; }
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
            // 角色段位榜（选模式页之上的一层）：返回 = 关榜、回选择模式（与榜单底部「返回」同一个出口）。
            if (_roleTier != null && _roleTier.Visible)
            {
                HideRoleTier();
                return;
            }
            // 大魔王积分面板（结算页之上的弹出层）：返回 = 只关面板，不退出结算页
            if (_result != null && _result.DemonPanelOpen)
            {
                Debug.Log("[Nav] 返回：关闭「大魔王积分」面板 → 停在结算页（不退出结算）");
                _result.CloseDemonPanel();
                return;
            }
            // 选角屏：返回 = 回准备（不暂停、不退出；已选保留），由 BootFlow 决定回到 Ready 态。
            if (_select != null && _select.Visible)
            {
                _select.RequestBack();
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
            // 准备页（等举手）：返回 = 回**选择模式的默认态**（用户口径：准备 → Choose，不是 Count），
            // 举手进度 / 绑定 / 发车闸门由 BootFlow 清空。
            // 必须放在「局内 → 暂停」之前：准备阶段 _screen 已经是 Game，否则会被当成局内弹暂停。
            if (_ready != null && _ready.Visible && _screen == ScreenKind.Game)
            {
                Emit(ReadyBackRequested);
                return;
            }
            if (_screen == ScreenKind.Result)
            {
                if (!_result.Settled)
                {
                    Emit(SkipStageRequested);
                    return;
                }
                // 演出已播完：返回 = **回主界面**（与「返回主界面」按钮同一个出口 LeaveToTitleRequested）。
                // 大魔王积分面板关掉之后再按返回走的就是这一条（面板打开时上面那个分支先把它吃掉）。
                Debug.Log("[Nav] 返回：结算页 → 回主界面（演出已播完 · 与「返回主界面」同一出口）");
                Emit(LeaveToTitleRequested);
                return;
            }
            if (_screen == ScreenKind.Title)
            {
                // UI-v2 返回层级（docs/PORTING_PLAYBOOK §3.3）：主页(0) < 选择模式(1) < 准备(2)。
                //   选择模式：Count → Choose（人数清回 1 人）；Choose → 主页；主页 → 挂起到后台。
                if (_page == TitlePage.Mode)
                {
                    // 开发版「说明」浮层是模态：返回键先关它（旧菜单页的返回层级就是这样，下一层才是 Count → Choose）。
                    if (_mode != null && _mode.RulesOpen)
                    {
                        _mode.SetRulesOpen(false);
                        Debug.Log("[Nav] 返回：关闭「玩法与操作说明」浮层");
                        return;
                    }
                    if (_mode != null && _mode.BackToChoose()) return;   // Count → Choose（日志在 ModeScreen 里）
                    ReturnToHome();
                    Debug.Log("[Nav] 返回：Choose→主页（选模式页 → 主页）");
                    return;
                }
                SuspendToPlatform();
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

        /// <summary>
        /// 弹层叠放：暂停 / 设置谁处于打开状态谁就是画布根的最后一条兄弟
        /// （= 最后绘制、压住所有 HUD）；都收起时把常驻性能面板顶回最上（恢复默认顺序）。
        /// 每帧只在目标层变化时动一次 Transform。入口不止一处（胶囊 / 菜单键 / 暂停页按钮 / Back），
        /// 所以统一在这里兜底，不依赖调用方记得置顶。
        /// </summary>
        private void SyncOverlayOrder()
        {
            int want = 0;
            if (_settings != null && _settings.Visible && _settings.IsOpen) want = 2;
            else if (_paused) want = 1;
            if (want == _topOverlay) return;
            _topOverlay = want;

            if (want == 2) _settings.BringToFront();
            else if (want == 1) _pause.BringToFront();
            else _hud.RaisePerf();
        }

        /// <summary>暂停 / 继续（Boot 每帧读 Paused 决定 dt）。</summary>
        public void TogglePause()
        {
            if (_screen != ScreenKind.Game) return;
            _paused = !_paused;
            Sfx.SetRoundMusicPaused(_paused);
            _pause.Show(_paused);
            _hud.SetPauseHidden(_paused);   // 暂停面板自己已显示本局数据：两块实时榜与名次块收起来，恢复游戏时再回来
            if (_paused)
            {
                _pause.Tick(_model);
                _settings.SetOpen(false);
                _hud.SetInfoOpen(false);
                if (_ready != null) _ready.Hide();
                _pause.BringToFront();   // 双保险：设置刚收起，暂停层必须重新压回最上面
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
