using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PoseSnake.Core;
using PoseSnake.Input;
using PoseSnake.Presentation;

namespace PoseSnake.UI
{
    /// <summary>
    /// 选择模式页（主页「任意键」之后的**第一屏**）：两个状态住在同一页里 ——
    ///   · **Choose 态**：两张卡「普通模式 / 大魔王模式」，焦点在卡上（←/→ 换卡），OK = 进该模式的 Count 态；
    ///   · **Count 态**：**该卡上**展开「◀ 1 人 ▶」人数选择器（←/→ 切换，OK = 确定人数 → 进准备）；
    ///     另一张卡**变灰且不可选**；返回键 → 回 Choose 默认态（人数清回 1 人，焦点回模式卡）。
    /// 布局沿用原来的「选择人数」两卡页（<see cref="UiArt.Card1Base"/> 260×300 / <see cref="UiArt.Card2"/>、
    /// 间隙 160、选中 1.06 倍 + 焦点 6px 青框），只把卡内容换成「标题 + 一行说明 + （Count 态才有）人数选择器」。
    /// 玩法职责（用户口径）：
    ///   · 把原来独立的「选择人数」界面**合并进来**：模式决定后人数不再是一屏，而是模式卡上的一个选择器；
    ///   · 本页只产出「模式 + 人数」这一对值，抛 <see cref="Confirmed"/>；启动六步 / 准备页 / 世界全部由 BootFlow 落地；
    ///   · **大魔王卡的副标题 = 「AI 更强 · 越打越难」**（用户 2026-11-26 口径：删掉原来的段位进度副标题
    ///     `荧纹 1234 / 1500`；每个角色各自的段位改到「角色段位」榜里看，见 UI/RoleTierScreen.cs）；
    ///   · **「角色段位」按钮**（正式包也有）：两张卡下方独立一行，OK / 点击 → 抛 <see cref="RoleTierRequested"/>
    ///     由 UiRoot 打开只读段位榜；本页不读存档、不建榜。
    /// 遥控器：屏幕 <see cref="UiScreenId.Mode"/> 有**三个产品节点**（两张卡 Focusable + 人数选择器 Stepper），
    /// 表在 <see cref="UiNavSpec"/>；本类不读键，←/→ 在 Count 态由 <see cref="UiNav.StepRequested"/> 转成
    /// <see cref="Chevron"/>（UiRoot 只转发 mode.count 这一只）。
    /// **开发版「测试功能」按钮 ×7**（2026-11-25 从已删除的 <c>UI/MenuScreen.cs</c> 原样搬回本页；
    /// 「练习:开/关」那只随练习模式一起彻底删除）：
    ///   · 上排 y=48：AI:关 / 说明 / 设置；下排 y=976：1P◀ 1P▶ 2P◀ 2P▶（几何全在 <see cref="UiArt"/>）；
    ///   · 只在开发版建（<see cref="UiDevPolicy.TestButtons"/>，内部就是 `#if UNITY_EDITOR || DEVELOPMENT_BUILD`）：
    ///     正式包整块不建 —— 不显示、不占位、不注册导航节点（<see cref="UiNavSpec"/> 里一个都没有）；
    ///   · 回调与旧菜单页逐项一致：AI = 翻开关 + 底部提示 + 抛事件（UiRoot → Boot）；
    ///     说明 = 页内浮层开合（返回键关闭）；设置 = 一行明确回话（旧页同样是"开局后才能打开"的提示）；
    ///     1P/2P◀▶ = 在「特殊项 + 角色目录」上循环并写盘（<see cref="StepSkin"/>）；
    ///   · 右上角「直接开玩」不在这里：它是 UiRoot 的全局开发按钮（仅编辑器 + 开发键盘开关），本页照样看得见。
    /// **2026-11-27 换新皮**（用户口径「最后两个旧皮界面」，与其它屏统一）：
    ///   · 卡底 = panel-sub 薄框卡（border 36，<see cref="UiSprites.ModeCard"/>）—— 卡上**只有外圈那一层青焦点框**；
    ///   · 卡内标题 24 Bold / 副标题 16；人数选择器 = chip 底 + 白字 + 青箭头（选中态箭头变亮）；
    ///   · 页面标题 34 Bold #EAF2FF / 副标题 20 #9FB0C8；「角色段位」按钮 = 方形 9-slice（260×56，白字）；
    ///   · 开发版 7 只按钮也换方形皮（下排 4 只按用户口径 160×40）；卡焦点框 0.10s 淡入（与 UiNav 焦点光同口径）。
    /// **2026-11-27 第七轮：卡要有厚度、要从画面里跳出来**（用户原话「选择模式 2 个卡牌要有厚度，要在画面中突出」）：
    ///   · 每张卡从「一张平面底图」变成**三层**：`Shadow`（投影贴图 `card-shadow`，9-slice 80）→
    ///     `Body`（卡本体贴图 `card-mode`，9-slice L36/B76/R36/T36）→ `Content`（标题 / 说明 / 分隔线 /
    ///     人数选择器：**仍然挂在页面根上、绝对坐标，一个像素都没动**）；
    ///   · 卡本体自带 **10px 厚度侧面**（顶面 410px + 侧面 10px，圆角 18）：厚度从卡的**下方**长出来，
    ///     所以内容不用顶上去；底切片 76 = 厚度 10 + 圆角 18，拉伸到 260×300（选中 276×318）厚度仍是 10px；
    ///   · 投影 = 圆角矩形（卡 + 12 外扩，圆角 30）+ 24px 高斯模糊，向下偏 14px；焦点卡 0.55 / 普通 0.45 /
    ///     Count 态被压灰的那张 0.40（见 <see cref="UiArt.ModeCardShadowAlpha"/> 系列）；
    ///   · 焦点卡额外**抬起 6px**（0.12s ease-out，见 <see cref="AdvanceLift"/>），青框照样 0.10s 淡入；
    ///     抬起只动 Shadow / Body / 青框这三层 —— Content 不动（所以内容坐标 Δ=0，验收按 dump 比）。
    /// 距离/尺寸单位 = 设计稿像素（1920×1080）。
    /// </summary>
    public sealed class ModeScreen
    {
        /// <summary>开发版「测试功能」按钮个数（上排 3 + 下排 4）。</summary>
        public const int TestButtonCount = 7;

        /// <summary>普通模式（= 现在包内的规则：2 分钟限时 + AI 现有强度）。</summary>
        public const int ModeNormal = 0;

        /// <summary>大魔王模式（= 原「竞技模式」；带跨局计分与段位：v1 只有本模式计分，见 Core/DemonScore）。</summary>
        public const int ModeDemon = 1;

        // ---- 卡内排版（固定于各自卡片的基础中心，不随焦点抬起或 Count 缩放跳动）----
        // 2026-11-27 换新皮：标题 34→**24 Bold**、说明 18→**16**；卡的底从 cell-base / cell-selected
        // 换成 panel-sub 薄框卡（border 36，见 <see cref="UiArt.ModeCardBorder"/>）—— cell-selected 自带的那
        // 1px 绿边随旧底图一起没了，卡上只剩外圈青焦点框这一层（用户口径「只保留一层框」）。
        /// <summary>卡内标题中心 y。</summary>
        private const float CardNameCenterOffsetY = -86f;
        /// <summary>卡内标题字号 24（Bold；取值见 <see cref="UiArt.ModeCardNameFontSize"/>）。</summary>
        private const int CardNameFontSize = 58;
        /// <summary>卡内一行说明的中心 y。</summary>
        private const float CardSubCenterOffsetY = -12f;
        /// <summary>卡内说明字号 16（必须小于标题；见 <see cref="UiArt.ModeCardSubFontSize"/>）。</summary>
        private const int CardSubFontSize = 28;
        /// <summary>卡内分隔线中心 y。</summary>
        private const float CardDividerCenterOffsetY = 32f;
        /// <summary>人数选择器中心 y（Count 态才出现，仍在卡内）。</summary>
        private const float CountCenterOffsetY = 88f;
        /// <summary>人数选择器字号（**小于标题**，用户口径）。</summary>
        private const int CountFontSize = 34;
        /// <summary>人数选择器的尺寸。</summary>
        private static readonly Vector2 CountSize = new Vector2(216f, 48f);
        /// <summary>卡内标题 / 说明 / 选择器的文本盒宽（卡宽 260 减去两侧留白）。</summary>
        private const float CardTextWidth = 404f;

        // ---- 开发版「测试功能」按钮（位置照旧菜单页的几何：<see cref="UiArt.TestLeftX"/> 等）----
        /// <summary>开发版按钮上的文字（顺序 = <see cref="UiNavSpec.ModeTestKeys"/>；开关类会按真实状态刷新）。</summary>
        private static readonly string[] TestLabels =
        {
            "AI:关", "说明", "设置", "玩家1◀", "玩家1▶", "玩家2◀", "玩家2▶"
        };

        private RectTransform _root;
        private UiNav _nav;
        /// <summary>卡投影（三层的最底一层：在卡本体下面，所以先建；不接点击）。</summary>
        private Image _shadow1;
        private Image _shadow2;
        private Image _card1;
        private Image _card2;
        private RectTransform _card1Root;
        private RectTransform _card2Root;
        private Button _card1Btn;
        private Button _card2Btn;
        private Image _focus1;
        private Image _focus2;
        private Text _name1;
        private Text _name2;
        private Text _sub1;
        private Text _sub2;
        private Image _divider1;
        private Image _divider2;
        private Image _countBox;
        private Button _countBtn;
        private Text _countLabel;
        /// <summary>人数选择器左侧 ◀ / 右侧 ▶（青色；焦点落在选择器上时变亮）。</summary>
        private Text _countPrev;
        private Text _countNext;
        /// <summary>「角色段位」按钮（正式包也建；见 <see cref="BuildRoleTierButton"/>）。</summary>
        private Button _roleTierBtn, _shopBtn;
        public event Action ShopRequested;
        private Text _hint;
        private RectTransform _hintRoot;
        private RectTransform _testRoot;
        private readonly Button[] _testButtons = new Button[TestButtonCount];
        private readonly Text[] _testLabels = new Text[TestButtonCount];
        private RectTransform _rulesRoot;
        private string _focusKey = string.Empty;
        /// <summary>青焦点框的目标亮度（1 = 焦点在这张卡上）。</summary>
        private float _frameOn1;
        private float _frameOn2;
        /// <summary>青焦点框当前亮度 0..1（0.10s 淡入 / 0.08s 淡出，见 <see cref="AdvanceFocusFrames"/>）。</summary>
        private float _frameLevel1;
        private float _frameLevel2;
        /// <summary>焦点抬起的目标（1 = 这张卡抬起 6px）与当前缓动进度 0..1（0.12s ease-out）。</summary>
        private float _liftOn1;
        private float _liftOn2;
        private float _lift1;
        private float _lift2;
        /// <summary>仅编辑器取证：淡入累计 dt / 帧数（打一行「0.10s 到位」的日志）。</summary>
        private float _fadeSec1;
        private float _fadeSec2;
        private int _fadeFrames1;
        private int _fadeFrames2;
        private int _mode = ModeNormal;
        private int _playerCount = 1;
        private bool _countOpen;
        private bool _aiPlayOn;
        private bool _rulesOpen;
        private bool _built;

        /// <summary>确定「模式 + 人数」→ 进准备（参数：<see cref="ModeNormal"/> / <see cref="ModeDemon"/>，人数 1 / 2）。</summary>
        public event Action<int, int> Confirmed;

        /// <summary>
        /// 「AI 代玩」开发开关（true = 准备阶段自动就绪 + 局内由 AI 操作）。
        /// 与旧菜单页同一只事件：UiRoot 把它转发给「老标题页那只 BootFlow 唯一订阅的 AI 出口」。
        /// </summary>
        public event Action<bool> AiPlayToggled;

        /// <summary>
        /// 「角色段位」按钮（**正式包也有**）：抛给 UiRoot 打开角色段位榜（只读）。
        /// 本页只发事件，不自己建榜、不读存档 —— 榜在 UI/RoleTierScreen.cs。
        /// </summary>
        public event Action RoleTierRequested;

        /// <summary>「玩法与操作说明」浮层是否展开（UiRoot 的返回键先关它，再走 Count → Choose → 主页）。</summary>
        public bool RulesOpen
        {
            get { return _rulesOpen; }
        }

        /// <summary>根节点（铺满屏幕）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>是否显示中。</summary>
        public bool Visible
        {
            get { return _root != null && _root.gameObject.activeSelf; }
        }

        /// <summary>当前模式（Choose 态 = 焦点所在卡；Count 态 = 正在选人数的卡）。</summary>
        public int Mode
        {
            get { return _mode; }
        }

        /// <summary>当前人数读数（Choose 态恒为 1 = 还没选；Count 态 = 选择器上的值）。</summary>
        public int PlayerCount
        {
            get { return _playerCount; }
        }

        /// <summary>是否处于 Count 态（卡上已展开人数选择器）。</summary>
        public bool CountOpen
        {
            get { return _countOpen; }
        }

        /// <summary>
        /// 模式 id → 日志 / 提示里的短名（「普通」/「大魔王」）。
        /// 卡上的正式标题是「普通模式 / 大魔王模式」（<see cref="UiTexts.ModeNormalTitle"/> /
        /// <see cref="UiTexts.ModeDemonTitle"/>）；日志按用户给定的口径写短名：`[Nav] 模式=普通 人数=1`。
        /// </summary>
        public static string ModeName(int mode)
        {
            return mode >= ModeDemon ? "大魔王" : "普通";
        }

        /// <summary>人数读数（「1 人」/「2 人」）。</summary>
        public static string CountText(int players)
        {
            return players >= 2 ? UiTexts.ModeCountTwo : UiTexts.ModeCountOne;
        }

        // ------------------------------------------------------------------
        // 建页
        // ------------------------------------------------------------------

        /// <summary>建整页（nav 非空时注册两张模式卡 + 人数选择器 + 开发版测试按钮）。</summary>
        public void Build(RectTransform parent, UiNav nav)
        {
            _root = UiKit.NewRect("Mode", parent);
            UiKit.Stretch(_root);

            Image bg = UiKit.NewImage("Bg", _root, FiveScreenArt.ModeBackground ?? UiSprites.BgMenu, Color.white);
            UiKit.Stretch(bg.rectTransform);

            BuildTitle();
            BuildCards(nav);
            BuildCardContent();
            BuildCountSelector(nav);
            BuildRoleTierButton(nav);
            BuildShopButton(nav);
            // 开发版测试按钮（正式包整块不建）→ 说明浮层（要压住按钮）→ 状态提示（最上层）。
            BuildTestButtons(nav);
            BuildRules();
            BuildHint();
            // 所有控件注册完之后落一次显式导航（UiNavSpec 的 Mode 图 = 两张卡 + 人数器 + 角色段位 [+ 开发版 7 只]）。
            if (nav != null) nav.Commit(UiScreenId.Mode);

            _built = true;
            _mode = ModeNormal;
            _playerCount = 1;
            _countOpen = false;
            RefreshCards();
            Hide();
        }

        /// <summary>标题 + 一行说明（沿用人数页的标题盒位）。</summary>
        private void BuildTitle()
        {
            Text title = UiKit.NewText("Title", _root, UiTexts.ModeTitle, 48, UiArt.TextPrimary, TextAnchor.MiddleCenter);
            UiKit.Bold(title);
            UiArt.PlaceScreen(title.rectTransform, new Rect(660f, 141f, 600f, 66f));
            UiKit.AddShadow(title, new Color(0f, 0f, 0f, 0.7f), 2f);

            Text sub = UiKit.NewText("Sub", _root, UiTexts.ModeSub, 26, UiArt.TextSecondary, TextAnchor.MiddleCenter);
            UiArt.PlaceScreen(sub.rectTransform, new Rect(520f, 209f, 880f, 36f));
        }

        private static Rect LiftTitleBox(Rect box, float pixels)
        {
            // 扩大的卡在 Count 态还会抬起；给原页标题／副标题留出不被卡边盖住的空间。
            box.y -= pixels;
            return box;
        }

        /// <summary>
        /// 两张模式卡 = **三层**：投影（Shadow，最先建所以画在最下面）→ 卡本体（Body，`card-mode` 9-slice，
        /// 自带 10px 厚度侧面）→ 点击热区（Button 挂在 Body 上）。青焦点框不进点击链，
        /// 层级在卡本体之上、卡内文字之下。**卡上只有这一层框**（旧底图 cell-selected 的 1px 绿边早删了）。
        /// 内容（标题 / 说明 / 分隔线 / 人数器）由 <see cref="BuildCardContent"/> 另外建在页面根上 —— 三层里
        /// 的 Content 走的就是那条老路，坐标不变（厚度是从卡的下方长出来的，不是把内容顶上去）。
        /// </summary>
        private void BuildCards(UiNav nav)
        {
            _nav = nav;
            _shadow1 = NewShadow("Card1Shadow");
            _shadow2 = NewShadow("Card2Shadow");
            _card1 = NewCard("Card1", UiArt.Card1Base, nav, UiNavSpec.ModeCardNormal, ModeNormal);
            _card1Root = (RectTransform)_card1.transform;
            _card1Btn = _card1.GetComponent<Button>();
            _card2 = NewCard("Card2", UiArt.Card2, nav, UiNavSpec.ModeCardDemon, ModeDemon);
            _card2Root = (RectTransform)_card2.transform;
            _card2Btn = _card2.GetComponent<Button>();

            // 2026-11-27（用户口径「这有 2 个选中框，把里面的选中框删除」）：卡内侧那层 6px 绿边 + 绿光晕
            // 整层**不再创建**（节点都没有，不留空 Image），卡上只剩外圈青焦点框这一层。
            // 同轮换新皮后，旧底图 cell-selected 自带的 1px 绿边也没了（底图 = card-mode，见 NewCard）：
            // 「现在在哪张卡上」= 青框（0.10s 淡入）+ 选中卡 1.06 倍 + 焦点卡抬起 6px，不再有第二层描边。
            _focus1 = NewFrame("Card1Focus", FiveScreenArt.CardFocus ?? FrameSprite());
            _focus2 = NewFrame("Card2Focus", FiveScreenArt.CardFocus ?? FrameSprite());
        }

        /// <summary>
        /// 卡背后的投影层：`card-shadow` 9-slice（80），黑色圆角矩形 + 24px 高斯模糊，四周留白 48。
        /// 不接点击（NewImage 默认 raycastTarget=false）；缺图时这一层不显示并打一条 warning，
        /// 卡本体照旧（界面不会空）。
        /// </summary>
        private Image NewShadow(string name)
        {
            Image img = UiKit.NewImage(name, _root, UiSprites.CardShadow, Color.white);
            img.raycastTarget = false;
            float b = UiArt.ModeCardShadowBorder;
            if (!UiKit.NineSlice(img, UiSprites.CardShadow, new Vector4(b, b, b, b)))
            {
                Debug.LogWarning("[Mode] 投影贴图缺失：" + UiSprites.CardShadowPath
                    + " → 本页不画投影（卡本体与内容不受影响）");
                UiKit.SetActive(img.gameObject, false);
                return img;
            }
            // 初始摆位由 ApplyCardLayout 统一给（这里先给一个合法尺寸，避免首帧 0×0 的一次重建）
            UiArt.PlaceScreenCenter((RectTransform)img.transform, UiArt.Card1Base.center.x, UiArt.Card1Base.center.y,
                UiArt.Card1Base.width, UiArt.Card1Base.height);
            img.color = new Color(0f, 0f, 0f, UiArt.ModeCardShadowAlpha);
            return img;
        }

        /// <summary>建一层框（不接收点击、初始隐藏）。</summary>
        private Image NewFrame(string name, Sprite sprite)
        {
            Image img = UiKit.NewImage(name, _root, sprite, Color.white);
            img.raycastTarget = false;
            img.type = Image.Type.Sliced;
            UiKit.SetActive(img.gameObject, false);
            return img;
        }

        private Image NewCard(string name, Rect r, UiNav nav, string navKey, int mode)
        {
            // card-mode 由 UiSprites 映射到 Snake2/card-mode，实际九宫格四边均为 56。
            // 下方旧 border 参数仅保留兼容性；NineSlice 不覆盖导入 Sprite 的真实切片。
            // 缺图兜底：退回上一轮的 panel-sub 薄框卡（border 36/36/36/36）—— 界面不空，只是没有厚度。
            Sprite skin = FiveScreenArt.CardIdle ?? UiSprites.CardMode;
            Vector4 border = new Vector4(UiArt.ModeCardBorderSide, UiArt.ModeCardBorderBottom,
                UiArt.ModeCardBorderSide, UiArt.ModeCardBorderSide);
            if (skin == null)
            {
                skin = UiSprites.ModeCard;
                border = new Vector4(UiArt.ModeCardBorder, UiArt.ModeCardBorder, UiArt.ModeCardBorder, UiArt.ModeCardBorder);
                Debug.LogWarning("[Mode] 卡本体贴图缺失：" + UiSprites.CardModePath + " → 退回 panel-sub 薄框卡（没有厚度）");
            }
            Image img = UiKit.NewImage(name, _root, skin, Color.white);
            img.raycastTarget = true;
            UiKit.NineSlice(img, skin, border);
            UiArt.PlaceScreenCenter((RectTransform)img.transform, r.x + r.width * 0.5f, r.y + r.height * 0.5f, r.width, r.height);

            Button btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;   // 选中态由底图换 sprite 表达，不再叠 ColorTint
            btn.navigation = UiKit.Focusable();
            int who = mode;
            btn.onClick.AddListener(delegate { EnterCount(who); });
            // 注册成 **Focusable**（UiNav 只描边不缩放）：选中态的 1.06 倍才是唯一尺寸变化；
            // 焦点可视化关掉 UiNav 自带的描边，改由本页的青框表达（否则一张卡上会出现两种焦点提示）。
            if (nav != null)
            {
                nav.BindFocusable(UiScreenId.Mode, navKey, btn);
                nav.SuppressFocusVisual(UiScreenId.Mode, navKey);
            }
            return img;
        }

        /// <summary>
        /// 卡内文字：标题 + 一行说明 + 分隔线。**挂在页面根上、用绝对坐标**（与人数页一致 ——
        /// 卡放大到 276×318 时文字不跟着挪），否则选中态会让标题上下跳 9px。
        /// </summary>
        private void BuildCardContent()
        {
            Vector2 center1 = UiArt.Card1Base.center;
            Vector2 center2 = UiArt.Card2.center;

            _name1 = NewCardName("Name1", UiTexts.ModeNormalTitle, center1);
            _name2 = NewCardName("Name2", UiTexts.ModeDemonTitle, center2);
            _sub1 = NewCardSub("Sub1", UiTexts.ModeNormalSub, center1);
            // 大魔王卡的副标题 = 那句写死的方向性文案（用户 2026-11-26：**删掉段位副标题** `荧纹 1234 / 1500`，
            // 卡片只留标题 + 「AI 更强 · 越打越难」；段位进度改为「角色段位」榜里按角色查看）。
            _sub2 = NewCardSub("Sub2", string.Empty, center2);
            BuildDemonSub();
            _divider1 = NewCardDivider("Divider1", center1);
            _divider2 = NewCardDivider("Divider2", center2);
        }

        private Text NewCardName(string name, string content, Vector2 center)
        {
            Text t = UiKit.NewText(name, _root, content, CardNameFontSize, UiArt.TextPrimary, TextAnchor.MiddleCenter);
            UiKit.Bold(t);
            UiArt.PlaceScreenCenter(t.rectTransform, center.x, center.y + CardNameCenterOffsetY, CardTextWidth, CardNameFontSize + 20f);
            return t;
        }

        private Text NewCardSub(string name, string content, Vector2 center)
        {
            // 说明可能折成两行（「2 分钟限时 · AI 现有强度」在 236 宽、18px 下大约 1.5 行），
            // 所以用自动换行文本 + 两行高的盒子，垂直居中保证单行时也在正中。
            Text t = UiKit.NewWrappedText(name, _root, content, CardSubFontSize, UiArt.TextSecondary, TextAnchor.MiddleCenter);
            UiArt.PlaceScreenCenter(t.rectTransform, center.x, center.y + CardSubCenterOffsetY, CardTextWidth, 42f);
            return t;
        }

        private Image NewCardDivider(string name, Vector2 center)
        {
            Image img = UiKit.NewImage(name, _root, UiKit.WhiteSprite(), UiKit.Alpha(UiArt.TextSecondary, 0.35f));
            UiArt.PlaceScreenCenter((RectTransform)img.transform, center.x, center.y + CardDividerCenterOffsetY, 150f, 2f);
            return img;
        }

        /// <summary>
        /// 「大魔王模式」卡的副标题：现在**只写那句方向性文案**「AI 更强 · 越打越难」。
        /// 用户 2026-11-26 口径：删掉原来的段位副标题（`荧纹 1234 / 1500`）—— 段位进度改到「角色段位」榜里
        /// 按角色查看（每个角色各自的档，不再拿"当前账号第一个角色"的分数糊在大魔王卡上）。
        /// </summary>
        private void BuildDemonSub()
        {
            if (_sub2 != null) _sub2.text = UiTexts.ModeDemonSubLegacy;
        }

        /// <summary>
        /// 人数选择器（Count 态才可见）：一块 chip 底 + 「◀ 1 人 ▶」，整块可点（点 = 人 1 ⇄ 2 切换）。
        /// 位置 = 当前模式卡的中心 x（卡内下方），尺寸 216×48；字号 26 &lt; 标题 34（用户口径）。
        /// 导航上是 <see cref="UiNavSpec.ModeCount"/>（Stepper）：←/→ = 改值（<see cref="Chevron"/>），OK = 确定。
        /// </summary>
        private void BuildCountSelector(UiNav nav)
        {
            _countBox = UiKit.NewImage("Count", _root, UiKit.RoundSprite(10), new Color(0.05f, 0.09f, 0.15f, 0.92f));
            _countBox.raycastTarget = true;
            // 2026-11-30：人数选择器在语义上是**按钮**（可聚焦、OK = 确定），形状口径随全工程统一到
            // 暂停页胶囊；它原来是 chip（190×64 / border 30），压到 216×48 后圆角也是 24 = 半高，
            // 所以换皮只改配色与渐变，一个像素的排版都不动。
            UiKit.SkinButton(_countBox);
            UiArt.PlaceScreenCenter((RectTransform)_countBox.transform,
                UiArt.Card1Base.center.x, UiArt.Card1Base.center.y + CountCenterOffsetY, CountSize.x, CountSize.y);

            _countBtn = _countBox.gameObject.AddComponent<Button>();
            _countBtn.targetGraphic = _countBox;
            _countBtn.transition = Selectable.Transition.ColorTint;
            ColorBlock cb = new ColorBlock();
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.14f, 1.14f, 1.14f, 1f);
            cb.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
            cb.selectedColor = Color.white;
            cb.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.6f);
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            _countBtn.colors = cb;
            _countBtn.navigation = UiKit.Focusable();
            // 点这块 chip（鼠标 / 触摸）= 确定，与 OK 同一条路；←/→ 才是切人数（UiNav 的 Stepper 通道）。
            // 都走 onClick 的话 OK 会变成"再切一次"，所以这里只挂 Confirm。
            _countBtn.onClick.AddListener(Confirm);

            // 读数：纯白 #FFFFFF（新皮口径「chip 底 + 白字 + 青色箭头」）；◀ / ▶ 单独两个 Text，
            // 焦点落在选择器上时只把箭头提亮，读数保持纯白。
            _countPrev = NewCountArrow("Prev", UiTexts.ModeCountPrev, true);
            _countLabel = UiKit.NewText("Label", _countBox.transform, string.Empty, CountFontSize,
                UiArt.ButtonInk, TextAnchor.MiddleCenter);
            UiKit.Bold(_countLabel);
            UiKit.Place(_countLabel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(120f, CountSize.y - 8f));
            _countNext = NewCountArrow("Next", UiTexts.ModeCountNext, false);

            if (nav != null) nav.BindButton(UiScreenId.Mode, UiNavSpec.ModeCount, _countBtn);
            UiKit.SetActive(_countBox.gameObject, false);
        }

        /// <summary>人数选择器两侧的青色箭头（left = 贴左沿 14px，否则贴右沿 14px）。</summary>
        private Text NewCountArrow(string name, string glyph, bool left)
        {
            Text t = UiKit.NewText(name, _countBox.transform, glyph, UiArt.ModeCountArrowFontSize,
                UiArt.FocusCyan, TextAnchor.MiddleCenter);
            UiKit.Bold(t);
            Vector2 anchor = left ? new Vector2(0f, 0.5f) : new Vector2(1f, 0.5f);
            UiKit.Place(t.rectTransform, anchor, anchor, new Vector2(left ? 14f : -14f, 0f),
                new Vector2(30f, CountSize.y - 8f));
            return t;
        }

        /// <summary>
        /// 「角色段位」按钮（**正式包也建**，用户 2026-11-26 口径）：两张模式卡下方独立一行，
        /// 260×56 @ (830,734)（= 屏幕中心 960 居中，卡底 690 下 44px），字号 22。
        /// 为什么单独一行而不是塞进开发版那排按钮：正式包没有开发按钮那排，这个入口必须在正式包里也看得见；
        /// 位置上它正好夹在「卡底 690」与「开发版下排按钮 976」之间，两态都不与任何控件重叠。
        /// 焦点图见 <see cref="UiNavSpec.ModeRoleTier"/>：两张卡 ↓ 到它、它 ↑ 回普通模式卡。
        /// </summary>
        private void BuildRoleTierButton(UiNav nav)
        {
            _roleTierBtn = UiKit.NewButton("RoleTier", _root, UiTexts.RoleTierButton, UiArt.ModeRoleTierFontSize,
                new Color(0.055f, 0.10f, 0.165f, 0.96f), UiArt.TextPrimary);
            UiArt.PlaceScreen((RectTransform)_roleTierBtn.transform, UiArt.ModeRoleTierBox);
            Image img = _roleTierBtn.targetGraphic as Image;
            if (img != null)
            {
                // 统一按钮皮（暂停页胶囊）：形状 / 配色 / 按高度等比收缩全在 UiKit.SkinButton 一处
                UiKit.SkinButton(img);
            }
            Text label = _roleTierBtn.GetComponentInChildren<Text>();
            if (label != null)
            {
                label.color = UiArt.ButtonInk;   // 新皮：方形按钮上一律纯白 #FFFFFF
                UiKit.Bold(label);
            }
            _roleTierBtn.onClick.AddListener(delegate { RequestRoleTier(); });
            if (nav != null) nav.BindButton(UiScreenId.Mode, UiNavSpec.ModeRoleTier, _roleTierBtn);
        }

        /// <summary>进角色段位榜（按钮 / 以后可能的快捷键都走这里：只发事件，本页不建榜）。</summary>
        private void BuildShopButton(UiNav nav)
        {
            _shopBtn = UiKit.NewButton("Shop", _root, "商店", UiArt.ModeRoleTierFontSize,
                new Color(0.055f, 0.10f, 0.165f, 0.96f), UiArt.TextPrimary);
            Rect rect = UiArt.ModeRoleTierBox; rect.x += rect.width + 24f;
            UiArt.PlaceScreen((RectTransform)_shopBtn.transform, rect);
            UiKit.SkinButton(_shopBtn.targetGraphic as Image);
            Text label = _shopBtn.GetComponentInChildren<Text>();
            if (label != null) { label.color = UiArt.ButtonInk; UiKit.Bold(label); }
            _shopBtn.onClick.AddListener(RequestShop);
            if (nav != null) nav.BindButton(UiScreenId.Mode, UiNavSpec.ModeShop, _shopBtn);
        }

        internal void RequestShop()
        {
            if (!_built || !Visible || _rulesOpen || _countOpen) return;
            if (ShopRequested != null) ShopRequested();
        }

        public void RequestRoleTier()
        {
            if (!_built || !Visible) return;
            if (_rulesOpen) return;   // 说明浮层是模态：展开时按钮点不到（它也被暗幕盖住）
            if (_countOpen) return;   // Count 态：先把人数选完（按钮此时压暗不可点）
            Debug.Log("[Nav] 选择模式 → 角色段位（只读榜 · 返回键回本页）");
            if (RoleTierRequested != null) RoleTierRequested();
        }

        /// <summary>
        /// 开发版「测试功能」按钮 ×7（**从已删除的 UI/MenuScreen.cs 逐项搬回**，功能与回调不变；
        /// 练习按钮已删除）：上排 y=48 = AI / 说明 / 设置（212×56、步距 236），
        /// 下排 y=976 = 1P◀ 1P▶ 2P◀ 2P▶（用户 2026-11-27 口径：**160×40 新方形按钮**、步距 176）。
        /// 皮统一换成 btn-sq 方形 9-slice（border 16），文字纯白 #FFFFFF。
        /// 正式包（<see cref="UiDevPolicy.TestButtons"/> = false）**整块不建**：不显示、不占位、导航图里也没有这些节点
        /// （<see cref="UiNavSpec.BuildMode"/> 用同一个开关决定要不要加 7 个 Optional 节点）。
        /// </summary>
        private void BuildTestButtons(UiNav nav)
        {
            if (!UiDevPolicy.TestButtons) return;

            _testRoot = UiKit.NewRect("TestButtons", _root);
            UiKit.Stretch(_testRoot);

            for (int i = 0; i < TestButtonCount; i++)
            {
                bool bottom = i >= 3;
                int col = bottom ? i - 3 : i;
                Vector2 size = bottom ? UiArt.ModeDevBottomSize : UiArt.TestButtonSize;
                float step = bottom ? UiArt.ModeDevBottomStep : UiArt.TestStepX;
                float x = UiArt.TestLeftX + col * step;
                float y = bottom ? UiArt.TestBottomY : UiArt.TestTopY;

                // 新皮：统一按钮皮（暂停页胶囊，2026-11-30）。下排 4 只按用户口径 160×40；上排 3 只位置不动（212×56）。
                // 底图 + 九宫格等比倍率 + 焦点光贴合全部由 UiKit.SkinButton / UiButtonFit 一处管，
                // 这里不再自己 NineSlice(border 16) —— 尺寸越小越要按高度反算倍率，否则角块被压成椭圆。
                Image bg = UiKit.NewImage("Test" + (i + 1), _testRoot, UiKit.RoundSprite(10), Color.white);
                bg.raycastTarget = true;
                UiKit.SkinButton(bg);
                UiArt.PlaceScreen((RectTransform)bg.transform, x, y, size.x, size.y);

                Button btn = bg.gameObject.AddComponent<Button>();
                btn.targetGraphic = bg;
                btn.transition = Selectable.Transition.ColorTint;
                ColorBlock cb = new ColorBlock();
                cb.normalColor = Color.white;
                cb.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
                cb.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
                cb.selectedColor = new Color(1.1f, 1.1f, 1.05f, 1f);
                cb.disabledColor = new Color(0.5f, 0.5f, 0.55f, 0.55f);
                cb.colorMultiplier = 1f;
                cb.fadeDuration = 0.08f;
                btn.colors = cb;
                btn.navigation = UiKit.Focusable();
                int index = i;
                btn.onClick.AddListener(delegate { HandleTest(index); });

                // 按钮文字统一纯白 #FFFFFF（新皮口径；开发按钮也一样，验收按取样 RGB 卡）
                Text label = UiKit.NewText("Label", bg.transform, TestLabels[i],
                    bottom ? UiArt.ModeDevBottomFontSize : UiArt.TestFontSize,
                    UiArt.ButtonInk, TextAnchor.MiddleCenter);
                UiKit.Stretch(label.rectTransform, 8f, 2f, 8f, 2f);

                _testButtons[i] = btn;
                _testLabels[i] = label;
                // 与旧菜单页同一个注册方式（Button）：OK = 点一下，←/→ 走导航图。
                if (nav != null) nav.BindButton(UiScreenId.Mode, UiNavSpec.ModeTestKeys[i], btn);
            }

            Debug.Log("[Dev] 选择模式页：开发版测试按钮 ×" + TestButtonCount + " 已建（AI / 说明 / 设置 / 1P◀ 1P▶ 2P◀ 2P▶）");
        }

        /// <summary>
        /// 「玩法与操作说明」浮层（旧菜单页同款）：`panel-main` 九宫格拉到 1000×760，正文 = <see cref="UiTexts.Rules"/>。
        /// 展开时是**模态**：全屏 scrim 吃掉点击，返回键关闭（UiRoot.Back 先看 <see cref="RulesOpen"/>）。
        /// </summary>
        private void BuildRules()
        {
            if (!UiDevPolicy.TestButtons) return;

            _rulesRoot = UiKit.NewRect("Rules", _root);
            UiKit.Stretch(_rulesRoot);

            Image dim = UiKit.NewImage("Scrim", _rulesRoot, null, new Color(0.01f, 0.02f, 0.04f, 0.72f));
            UiKit.Stretch(dim.rectTransform);
            dim.raycastTarget = true;

            Image panel = UiKit.NewImage("Panel", _rulesRoot, UiSprites.PanelMain, Color.white);
            UiKit.NineSlice(panel, UiSprites.PanelMain, new Vector4(48f, 48f, 48f, 48f));
            UiArt.PlaceScreen(panel.rectTransform, UiArt.RulesPanel);
            panel.raycastTarget = true;

            Text title = UiKit.NewText("Title", panel.transform, UiTexts.RulesSummary, UiArt.RulesTitleFontSize,
                UiArt.TextPrimary, TextAnchor.MiddleCenter);
            UiKit.Bold(title);
            UiKit.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -36f), new Vector2(800f, 48f));

            for (int i = 0; i < UiTexts.Rules.Length; i++)
            {
                // 字号 19 / 盒宽 880：规则每条 40~60 个汉字，22px 一行放不下会被截断（实测截图截掉半句）。
                // 每条给两行高度（52），条距 54，10 条 = 540，加上标题与底部提示仍落在 760 的面板里。
                Text rule = UiKit.NewWrappedText("Rule" + i, panel.transform, (i + 1) + ". " + UiTexts.Rules[i], 19,
                    UiArt.TextSecondary, TextAnchor.UpperLeft);
                UiKit.Place(rule.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(52f, -92f - i * 54f), new Vector2(896f, 52f));
            }

            Text close = UiKit.NewText("Close", panel.transform, "返回键关闭", 20, UiArt.TextAccent, TextAnchor.MiddleCenter);
            UiKit.Place(close.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 22f), new Vector2(400f, 32f));

            UiKit.SetActive(_rulesRoot, false);
        }

        /// <summary>
        /// 7 个开发按钮的动作（与旧 <c>MenuScreen.HandleTest</c> 逐条一致，只多了每只一行 <c>[Dev]</c> 日志，
        /// 供开发版自测对照；练习按钮已删除）：
        ///   0 AI 代玩 = 翻开关 + 底部提示 + 抛事件；1 说明 = 浮层开合；
        ///   2 设置 = 一行明确回话（设置面板开局后才能打开 —— 旧页就是这条口径，不假装能打开面板）；
        ///   3..6 = 1P◀ 1P▶ 2P◀ 2P▶ 角色步进（写盘，下一局生效）。
        /// </summary>
        private void HandleTest(int index)
        {
            switch (index)
            {
                case 0:
                    _aiPlayOn = !_aiPlayOn;
                    SetHint(_aiPlayOn ? "AI 代玩：开（准备阶段自动就绪 · 局内由 AI 操作）" : "AI 代玩：关（举手 → 绑定 → 发车）");
                    RefreshTestLabels();
                    Debug.Log("[Dev] AI 代玩：" + (_aiPlayOn ? "开（准备自动就绪 · 局内 AI 操作）" : "关（举手 → 绑定 → 发车）"));
                    if (AiPlayToggled != null) AiPlayToggled(_aiPlayOn);
                    break;
                case 1:
                    SetRulesOpen(!_rulesOpen);
                    Debug.Log("[Dev] 玩法与操作说明：" + (_rulesOpen ? "展开（返回键关闭）" : "收起"));
                    break;
                case 2:
                    // 设置面板只在局内可开（旧标题页 / 旧菜单页都是这条回话），这里与旧版一致。
                    SetHint(UiTexts.TitleSettingsHint);
                    Debug.Log("[Dev] 设置：" + UiTexts.TitleSettingsHint);
                    break;
                default:
                    StepSkin(index <= 4 ? 1 : 2, (index % 2 == 1) ? -1 : 1);
                    break;
            }
        }

        /// <summary>开发按钮上的「开 / 关」读数（正式包没有按钮 = 全部 null，方法照样可用）。</summary>
        private void RefreshTestLabels()
        {
            if (_testLabels[0] != null) _testLabels[0].text = "AI:" + (_aiPlayOn ? "开" : "关");
            if (_testLabels[1] != null) _testLabels[1].text = _rulesOpen ? "说明×" : "说明";
        }

        /// <summary>
        /// 角色步进（开发用，与旧 <c>MenuScreen.StepSkin</c> 同一套语义）：在六款角色上
        /// 循环，选中即写盘（下一局生效）。目录没加载到时不写坏 id，只给一行提示。
        /// </summary>
        private void StepSkin(int player, int delta)
        {
            bool second = player != 1;
            int count = SkinCatalog.Count;
            PoseSettings p = PoseSettingsStore.Current;
            if (count <= 0)
            {
                SetHint("没有可用的角色：Resources/Baked/skins.json 未就绪，保持默认");
                Debug.LogWarning("[Dev] 角色步进失败：Resources/Baked/skins.json 未就绪（保持默认）");
                return;
            }

            int slot = SkinCatalog.StepIndex(second ? p.EffectiveSkin2P : p.SkinId, delta);
            string skinId = SkinCatalog.IdAt(slot);
            if (second) p.SkinId2P = skinId;
            else p.SkinId = skinId;
            PoseSettingsStore.Current = p;
            PoseSettingsStore.Save();

            string name = SkinCatalog.NameAt(slot);
            SetHint((second ? UiTexts.SkinLabel2P : UiTexts.SkinLabel1P) + "：" + name + "（下一局生效）");
            Debug.Log("[Dev] " + (second ? "玩家2" : "玩家1") + " 角色 → " + name + "（slot " + slot + "/" + count
                + " · " + (delta >= 0 ? "下一个" : "上一个") + " · 已写盘，下一局生效）");
        }

        /// <summary>展开 / 收起玩法说明浮层（展开时清掉底部回话 —— 那条提示会画在浮层暗底之上，看着像没关干净）。</summary>
        public void SetRulesOpen(bool open)
        {
            _rulesOpen = open;
            if (_rulesRoot != null) UiKit.SetActive(_rulesRoot, open);
            if (open) SetHint(string.Empty);
            RefreshTestLabels();
        }

        /// <summary>AI 代玩开关显示同步。</summary>
        public void SetAiPlayMode(bool on)
        {
            _aiPlayOn = on;
            RefreshTestLabels();
        }

        /// <summary>页面底部的一行状态提示（设置入口 / 角色切换 / 开关回话都写这里）。</summary>
        private void BuildHint()
        {
            _hintRoot = UiKit.NewRect("HintRow", _root);
            UiKit.Stretch(_hintRoot);
            _hint = UiKit.NewText("Hint", _hintRoot, string.Empty, 20, UiArt.TextSecondary, TextAnchor.MiddleCenter);
            // 开发版的底排按钮占了屏幕最底那条带（y=976..1032），状态提示因此挪到它右侧的空档
            // （同一基线、不压按钮 —— 否则「设置」的回话会正好盖住「2P◀」）；正式版没有底排按钮，保持原位置。
            if (UiDevPolicy.TestButtons) UiArt.PlaceScreen(_hint.rectTransform, 1010f, 974f, 850f, 56f);
            else UiArt.PlaceScreen(_hint.rectTransform, 560f, 1010f, 800f, 28f);
            UiKit.SetActive(_hintRoot, false);
        }

        // ------------------------------------------------------------------
        // 状态：Choose ⇄ Count
        // ------------------------------------------------------------------

        /// <summary>
        /// 进屏 / 回默认态（主页任意键、准备页返回都走这里）：Choose 态、模式 = 普通、人数 = 1 人、选择器收起。
        /// 焦点由下一帧 <see cref="UiNav.Activate"/> 落到默认焦点（普通模式卡），这里不抢。
        /// </summary>
        public void ShowDefault()
        {
            if (!_built) return;
            UiKit.SetActive(_root, true);
            _mode = ModeNormal;
            _playerCount = 1;
            _countOpen = false;
            _focusKey = string.Empty;
            // 开发版：进屏就收起说明浮层、清掉上一轮的回话、按 Boot 的真实状态重画开关读数（旧菜单页 Show 同款）。
            SetRulesOpen(false);
            SetHint(string.Empty);
            RefreshTestLabels();
            RefreshCards();   // 大魔王卡副标题在 BuildCardContent 里已经写死为「AI 更强 · 越打越难」，不再读存档
        }

        /// <summary>隐藏（进准备 / 回主页 / 开局）。</summary>
        public void Hide()
        {
            if (!_built) return;
            UiKit.SetActive(_root, false);
        }

        /// <summary>
        /// Choose 态按 OK（或点卡）→ 进该模式的 Count 态：卡上展开人数选择器、另一张卡变灰不可选、
        /// 焦点落到选择器上（之后 ←/→ 走 <see cref="Chevron"/>，OK 走 <see cref="Confirm"/>）。
        /// </summary>
        public void EnterCount(int mode)
        {
            if (!_built || !Visible) return;
            if (_rulesOpen) return;           // 说明浮层是模态：展开时 OK 不该穿透到卡上（返回键先关它）
            _mode = mode >= ModeDemon ? ModeDemon : ModeNormal;
            _countOpen = true;
            _playerCount = 1;                 // 每次展开都从「1 人」开始（人数不跨次保留）
            RefreshCards();
            SelectCountControl();
            Debug.Log("[Nav] 模式=" + ModeName(_mode) + " → Count（卡上展开人数选择器 · 当前 " + CountText(_playerCount)
                + " · ←/→ 切换 · OK 确定 · 返回=回 Choose）");
        }

        /// <summary>
        /// Count 态按返回 → 回 Choose 默认态：选择器收起、人数清回 1 人、另一张卡恢复可选、焦点回模式卡。
        /// 返回 false = 本来就不在 Count 态（调用方继续走「回主页」）。
        /// </summary>
        public bool BackToChoose()
        {
            if (!_built || !_countOpen) return false;
            _countOpen = false;
            _playerCount = 1;
            _focusKey = string.Empty;
            RefreshCards();
            SelectCard(_mode);
            SetHint(UiTexts.ModeBackHint);
            Debug.Log("[Nav] 返回：Count→Choose（默认态 · 人数清回 1 人 · 焦点回到「" + ModeName(_mode) + "」卡）");
            return true;
        }

        /// <summary>
        /// ←/→（Count 态）：人数在 1 人 / 2 人之间切。两档**环绕**（两个都要试得到的开关，绕回来比撞边界更不意外），
        /// delta 的正负只用于日志措辞。Choose 态不响应（那时 ←/→ 是移动焦点，由 UiNav 的导航图处理）。
        /// </summary>
        public void Chevron(int delta)
        {
            if (!_built || !_countOpen) return;
            if (_rulesOpen) return;           // 说明浮层展开时不改人数（见 EnterCount 的同一条说明）
            int next = _playerCount >= 2 ? 1 : 2;
            _playerCount = next;
            RefreshCards();
            Debug.Log("[Nav] 人数=" + CountText(_playerCount) + "（" + ModeName(_mode) + " · 按 "
                + (delta >= 0 ? "→" : "←") + " 切换 · OK 确定进准备）");
        }

        /// <summary>Count 态按 OK → 确定「模式 + 人数」并抛给 BootFlow（下一帧才真正启动）。</summary>
        public void Confirm()
        {
            if (!_built || !_countOpen) return;
            if (_rulesOpen) return;           // 说明浮层展开时 OK 不确认人数（返回键先关它）
            int mode = _mode;
            int players = _playerCount;
            Debug.Log("[Nav] 模式=" + ModeName(mode) + " 人数=" + players + " → 进入准备（启动六步 → 准备页）");
            if (Confirmed != null) Confirmed(mode, players);
        }

        /// <summary>外部（Boot / 世界）同步人数读数：Choose 态只是记账，Count 态会刷新选择器读数。</summary>
        public void SetPlayerCount(int players)
        {
            _playerCount = players >= 2 ? 2 : 1;
            RefreshCards();
        }

        /// <summary>底部提示行（空串 = 收起）。</summary>
        public void SetHint(string text)
        {
            if (_hint == null) return;
            _hint.text = text ?? string.Empty;
            UiKit.SetActive(_hintRoot, !string.IsNullOrEmpty(text));
        }

        // ------------------------------------------------------------------
        // 每帧 / 焦点
        // ------------------------------------------------------------------

        /// <summary>每帧：焦点框跟手（卡片本体不动，只有青框跟着焦点走）+ 推进 0.10s 发光 + 0.12s 抬起。</summary>
        public void Tick(float realDt)
        {
            if (!_built || !Visible) return;
            RefreshFocus(false);
            AdvanceFocusFrames(realDt);
            AdvanceLift(realDt);
        }

        /// <summary>
        /// 把焦点框刷到当前焦点卡上（force = 卡尺寸 / 显隐刚变过，必须重摆）。
        /// 这里只记**目标**（发光 1 / 0、抬起 1 / 0）并开节点；0.10s 发光与 0.12s 抬起分别由
        /// <see cref="AdvanceFocusFrames"/> / <see cref="AdvanceLift"/> 每帧推进，三层矩形由
        /// <see cref="ApplyCardLayout"/> 按当前抬起量摆位。
        /// </summary>
        private void RefreshFocus(bool force)
        {
            string key = _nav != null ? _nav.FocusedKey : string.Empty;
            if (!force && key == _focusKey) return;
            _focusKey = key;
            // Count 态：焦点在卡上的人数选择器里 —— 青框（和抬起）照样停在那张卡上（它才是「我现在在哪张卡上」）。
            bool on1 = _countOpen ? _mode == ModeNormal : key == UiNavSpec.ModeCardNormal;
            bool on2 = _countOpen ? _mode == ModeDemon : key == UiNavSpec.ModeCardDemon;
            _frameOn1 = on1 ? 1f : 0f;
            _frameOn2 = on2 ? 1f : 0f;
            _liftOn1 = on1 ? 1f : 0f;
            _liftOn2 = on2 ? 1f : 0f;
            // 投影浓度跟焦点走（焦点卡 0.55 / 普通 0.45 / Count 态压灰的那张 0.40）：
            // 焦点可能只是 ←/→ 移动来的（不经过 RefreshCards），所以这里也要写一次。
            ApplyShadowAlpha(_shadow1, !_countOpen || _mode == ModeNormal, on1);
            ApplyShadowAlpha(_shadow2, !_countOpen || _mode == ModeDemon, on2);
            if (on1) UiKit.SetActive(_focus1.gameObject, true);   // 先开节点，alpha 从当前亮度淡到 1
            if (on2) UiKit.SetActive(_focus2.gameObject, true);
            RefreshCountArrows();                                  // 焦点一变，人数器箭头跟着亮 / 暗
            ApplyCardLayout();                                     // 三层（投影 / 本体 / 青框）按新焦点摆一次
        }

        /// <summary>
        /// 青焦点框的 0.10s 发光：淡入 <see cref="UiArt.ModeFocusFadeInSec"/> / 淡出
        /// <see cref="UiArt.ModeFocusFadeOutSec"/>，亮度走 smoothstep（0.10s 内 0 → 1，与 UiNav 的焦点光同口径）。
        /// 亮度归零时把节点关掉，画布上不留一张全透明 Image。
        /// </summary>
        private void AdvanceFocusFrames(float dt)
        {
            _frameLevel1 = AdvanceFrame(_focus1, _frameLevel1, _frameOn1, dt, ref _fadeSec1, ref _fadeFrames1);
            _frameLevel2 = AdvanceFrame(_focus2, _frameLevel2, _frameOn2, dt, ref _fadeSec2, ref _fadeFrames2);
        }

        private static float AdvanceFrame(Image frame, float level, float target, float dt,
            ref float fadeSec, ref int fadeFrames)
        {
            if (frame == null) return 0f;
            if (level < target)
            {
                fadeSec += dt;
                fadeFrames++;
            }
            else if (level <= 0f)
            {
                fadeSec = 0f;
                fadeFrames = 0;
            }
            float dur = target > level ? UiArt.ModeFocusFadeInSec : UiArt.ModeFocusFadeOutSec;
            level = Mathf.MoveTowards(level, target, Mathf.Max(0.0001f, dt) / Mathf.Max(0.0001f, dur));
            float a = level * level * (3f - 2f * level);
            Color c = frame.color;
            c.a = a;
            frame.color = c;
            UiKit.SetActive(frame.gameObject, level > 0.002f);
#if UNITY_EDITOR
            // 取证：淡入到位那一帧打一行「累计 dt / 帧数」，证明是 0.10s 而不是"看起来像"
            if (target >= 1f && level >= 1f && fadeFrames > 0)
            {
                Debug.Log("[Mode] 焦点框淡入完成 累计dt=" + fadeSec.ToString("0.000") + "s（目标 "
                    + UiArt.ModeFocusFadeInSec.ToString("0.00") + "s）· 帧=" + fadeFrames);
                fadeSec = 0f;
                fadeFrames = 0;
            }
#endif
            return level;
        }

        /// <summary>人数选择器箭头：焦点在人口器上 = 亮青 #63E4E4；否则压暗一档（用户口径「选中态箭头变亮」）。</summary>
        private void RefreshCountArrows()
        {
            bool focused = _countOpen && _nav != null && _nav.FocusedKey == UiNavSpec.ModeCount;
            Color arrow = focused ? UiArt.FocusCyan : UiKit.Alpha(UiArt.FocusCyan, 0.55f);
            if (_countPrev != null) _countPrev.color = arrow;
            if (_countNext != null) _countNext.color = arrow;
        }

        // ------------------------------------------------------------------
        // 焦点抬起（0.12s ease-out）与三层摆位
        // ------------------------------------------------------------------

        /// <summary>
        /// 焦点抬起的 0.12s 过渡：进度线性推到目标（1 = 抬起），像素换算时套 ease-out（1-(1-t)³，
        /// 快起慢收）—— 所以不会瞬跳。只有进度真的变了才重摆三层，静止时不产生任何 layout 变更。
        /// </summary>
        private void AdvanceLift(float dt)
        {
            float before1 = _lift1;
            float before2 = _lift2;
            _lift1 = AdvanceLiftLevel(_lift1, _liftOn1, dt);
            _lift2 = AdvanceLiftLevel(_lift2, _liftOn2, dt);
            if (Mathf.Abs(_lift1 - before1) > 0.0005f || Mathf.Abs(_lift2 - before2) > 0.0005f) ApplyCardLayout();
        }

        private static float AdvanceLiftLevel(float level, float target, float dt)
        {
            float dur = Mathf.Max(0.0001f, UiArt.ModeCardFocusLiftSec);
            return Mathf.MoveTowards(level, target, Mathf.Max(0.0001f, dt) / dur);
        }

        /// <summary>缓动进度 → 抬起像素（ease-out：t=0.5 时已经走完 87.5% 的行程）。</summary>
        private static float LiftPixels(float level)
        {
            float u = 1f - Mathf.Clamp01(level);
            return UiArt.ModeCardFocusLift * (1f - u * u * u);
        }

        /// <summary>
        /// 三层摆位（每张卡）：投影 → 卡本体 → 青框。三者共用同一个抬起量；
        /// **内容层不在这里**（标题 / 说明 / 分隔线 / 人数器挂在页面根上，坐标恒定）。
        /// 投影比卡大 120 = 2×(外扩 12 + 留白 48)，中心比卡低 14px；青框照旧外扩 26px。
        /// </summary>
        private void ApplyCardLayout()
        {
            ApplyCardLayer(_card1Root, _shadow1, _focus1, UiArt.Card1Base, _countOpen && _mode == ModeNormal, LiftPixels(_lift1));
            ApplyCardLayer(_card2Root, _shadow2, _focus2, UiArt.Card2, _countOpen && _mode == ModeDemon, LiftPixels(_lift2));
        }

        private static void ApplyCardLayer(RectTransform body, Image shadow, Image frame, Rect baseRect,
            bool selected, float lift)
        {
            // 选中放大 1.06（260×300 → 276×318），中心不动；焦点卡再整体上移 lift（6px 到位）
            Rect draw = selected ? UiArt.Scaled(baseRect, UiArt.CardSelectedScale) : baseRect;
            float cx = CenterX(draw);
            float cy = CenterY(draw) - lift;

            if (body != null) UiArt.PlaceScreenCenter(body, cx, cy, draw.width, draw.height);

            if (shadow != null && shadow.sprite != null)
            {
                float pad = UiArt.ModeCardShadowOutset + UiArt.ModeCardShadowPad;
                UiArt.PlaceScreenCenter((RectTransform)shadow.transform, cx, cy + UiArt.ModeCardShadowOffsetY,
                    draw.width + pad * 2f, draw.height + pad * 2f);
            }

            if (frame != null)
            {
                float outset = frame.sprite == FiveScreenArt.CardFocus ? 0f : UiArt.CardFocusOutset;
                UiArt.PlaceScreenCenter((RectTransform)frame.transform, cx, cy,
                    draw.width + outset * 2f, draw.height + outset * 2f);
            }
        }

        /// <summary>取证用：某张卡当前的抬起像素（0 = 没抬，6 = 抬起到位；<see cref="UiArt.ModeCardFocusLift"/>）。</summary>
        public float LiftOffset(int mode)
        {
            return LiftPixels(mode >= ModeDemon ? _lift2 : _lift1);
        }

        /// <summary>取证用：某张卡的青框当前亮度 0..1（0.10s 淡入过程中的实时值）。</summary>
        public float FocusFrameLevel(int mode)
        {
            return mode >= ModeDemon ? _frameLevel2 : _frameLevel1;
        }

        /// <summary>取证用：某张卡的投影当前不透明度（0.55 焦点 / 0.45 普通 / 0.40 灰态）。</summary>
        public float ShadowAlpha(int mode)
        {
            Image shadow = mode >= ModeDemon ? _shadow2 : _shadow1;
            return shadow == null ? 0f : shadow.color.a;
        }

        /// <summary>
        /// 按当前状态重画两张卡：明暗 / 灰态（Count 态的另一张卡）/ 投影浓度 / 选择题读数 / 三层矩形。
        /// 顺序有讲究：先 <see cref="RefreshFocus"/> 定下「焦点在哪张卡」（发光与抬起的目标、青框显隐），
        /// 再按焦点写卡的明暗与投影浓度，最后统一摆位。
        /// </summary>
        private void RefreshCards()
        {
            RefreshFocus(true);
            bool chosen1 = _countOpen && _mode == ModeNormal;
            bool chosen2 = _countOpen && _mode == ModeDemon;
            ApplyCardState(_card1, _card1Btn, _name1, _sub1, _divider1, !_countOpen || chosen1, _shadow1, _frameOn1 >= 0.5f);
            ApplyCardState(_card2, _card2Btn, _name2, _sub2, _divider2, !_countOpen || chosen2, _shadow2, _frameOn2 >= 0.5f);
            ApplyCountSelector();
            // Count 态里「角色段位」按钮压暗不可点：那一态的唯一操作是切人数 / 确定（焦点也在人数器上，
            // 遥控器本来就走不到按钮；这里只是把"鼠标点得到"这条旁路也堵上，避免中途跳走丢掉人数选择）。
            if (_roleTierBtn != null) _roleTierBtn.interactable = !_countOpen;
            if (_shopBtn != null) _shopBtn.interactable = !_countOpen;
            ApplyCardLayout();   // 尺寸 / 选中放大 / 抬起量可能都变了，三层再摆一次
        }

        /// <summary>
        /// 卡本体的外观（**不摆位**，摆位在 <see cref="ApplyCardLayout"/>）：明暗、灰态、投影浓度，以及卡内文字配色。
        /// 投影浓度按用户口径分三档：焦点卡 0.55 / 普通 0.45 / Count 态被压灰的那张 0.40。
        /// </summary>
        private static void ApplyCardState(Image card, Button btn, Text name, Text sub, Image divider,
            bool enabled, Image shadow, bool focused)
        {
            if (card == null) return;

            // 底图：card-mode（不随选中态换图 —— 选中由青框 + 1.06 倍 + 抬起表达，卡上没有第二层框）
            card.type = Image.Type.Sliced;
            // Count 态的另一张卡：整体压暗（灰态）+ 不可交互（UiNav 的 IsUsable 会跳过它，←/→ 走不过去）
            card.color = enabled ? Color.white : new Color(0.42f, 0.45f, 0.52f, 1f);
            if (btn != null) btn.interactable = enabled;

            // 投影：颜色恒为纯黑，只改 alpha（贴图峰值 alpha 烘的是 1.0，见 tools/make-mode-card.py）
            ApplyShadowAlpha(shadow, enabled, focused);

            // 标题 / 说明：新皮一律 #EAF2FF / #9FB0C8（选中不再变强调绿 —— 旧皮的绿色强调已退役）
            if (name != null) name.color = enabled ? UiArt.TextPrimary : DimText(UiArt.TextPrimary);
            if (sub != null) sub.color = enabled ? UiArt.TextSecondary : DimText(UiArt.TextSecondary);
            if (divider != null) divider.color = UiKit.Alpha(enabled ? UiArt.TextSecondary : DimText(UiArt.TextSecondary), 0.35f);
        }

        /// <summary>灰态文字色（比正常暗一档，但仍读得出来是哪张卡）。</summary>
        private static Color DimText(Color c)
        {
            return new Color(c.r * 0.55f, c.g * 0.55f, c.b * 0.55f, c.a);
        }

        /// <summary>
        /// 投影浓度：焦点卡 0.55 / 普通卡 0.45 / Count 态被压灰的那张 0.40（用户口径）。
        /// 贴图的峰值 alpha 烘成 1.0，所以浓度完全由这里（以及 <see cref="ShadowAlpha"/> 取证口径）决定。
        /// </summary>
        private static void ApplyShadowAlpha(Image shadow, bool enabled, bool focused)
        {
            if (shadow == null) return;
            float a = UiArt.ModeCardShadowAlpha;
            if (!enabled) a = UiArt.ModeCardShadowAlphaDim;
            else if (focused) a = UiArt.ModeCardShadowAlphaFocus;
            shadow.color = new Color(0f, 0f, 0f, a);
        }

        /// <summary>人数选择器的显隐 / 位置 / 读数（Count 态：贴在该模式卡的正下方中心）。</summary>
        private void ApplyCountSelector()
        {
            if (_countBox == null) return;
            UiKit.SetActive(_countBox.gameObject, _countOpen);
            if (!_countOpen) return;

            Vector2 center = (_mode == ModeDemon ? UiArt.Card2 : UiArt.Card1Base).center;
            UiArt.PlaceScreenCenter((RectTransform)_countBox.transform,
                center.x, center.y + CountCenterOffsetY, CountSize.x, CountSize.y);
            if (_countLabel != null)
            {
                _countLabel.text = CountText(_playerCount);
                _countLabel.color = UiArt.ButtonInk;
            }
            RefreshCountArrows();
        }

        /// <summary>把 UGUI 选中项落到某张模式卡（下一次 UiNav.ResolveFocus 会把焦点框同步过去）。</summary>
        private void SelectCard(int mode)
        {
            Image card = mode == ModeDemon ? _card2 : _card1;
            SetSelected(card);
        }

        /// <summary>把 UGUI 选中项落到卡上的人数选择器（Count 态：←/→ 才是「切人数」）。</summary>
        private void SelectCountControl()
        {
            SetSelected(_countBox);
        }

        private static void SetSelected(Image target)
        {
            if (target == null) return;
            EventSystem es = EventSystem.current;
            if (es != null) es.SetSelectedGameObject(target.gameObject);
        }

        private static float CenterX(Rect r)
        {
            return r.x + r.width * 0.5f;
        }

        private static float CenterY(Rect r)
        {
            return r.y + r.height * 0.5f;
        }

        /// <summary>
        /// 青框：画在卡片外侧 12~18px（外扩 26px 的框层）—— 卡上唯一的一层框（内侧绿边已删）。
        /// 摆位已经在 <see cref="ApplyCardLayer"/> 里（跟投影 / 卡本体共用同一个抬起量）；
        /// 显隐 / 0.10s 发光由 <see cref="AdvanceFocusFrames"/> 按亮度推进
        /// （那边直接 SetActive(false) 会把淡出掐断，Count ⇄ Choose 切换时框会硬闪）。
        /// </summary>
        // ------------------------------------------------------------------
        // 焦点框优先用 Snake2/card-glow（border82 / 外扩26）；缺图才按 UiArt 运行时生成
        // ------------------------------------------------------------------

        private static Sprite _focusSprite;

        /// <summary>取青焦点框贴图（懒生成，整页只生成一次）。卡内侧那层绿边已按用户口径删除，只剩这一层。</summary>
        private static Sprite FrameSprite()
        {
            if (_focusSprite == null)
            {
                // Snake2's transparent frame uses the existing 26px placement outset.
                _focusSprite = UiSprites.Get("UI/Snake2/card-glow", new Vector4(82f, 82f, 82f, 82f));
                if (_focusSprite != null) return _focusSprite;
                _focusSprite = BuildFrameSprite(UiArt.CardFocusOutset,
                    UiArt.CardFocusInset, UiArt.CardFocusInset + UiArt.CardFocusW,
                    UiArt.CardFocusInset + UiArt.CardFocusW,
                    UiArt.CardFocusOutset, UiArt.FocusCyan, UiArt.CardFocusGlowAlpha);
            }
            return _focusSprite;
        }

        /// <summary>
        /// 生成一个 9-slice 的圆角框贴图。<paramref name="inset"/> = 卡片圆角矩形离贴图边的距离（= 该框层每边外扩量）；
        /// 描边 / 光晕都按「离卡片边缘的有向距离」算（正 = 卡外，负 = 卡内）。
        /// </summary>
        private static Sprite BuildFrameSprite(float inset, float strokeFrom, float strokeTo,
            float glowFrom, float glowTo, Color color, float glowAlpha)
        {
            float radius = UiArt.CardRadius;
            float contentDepth = Mathf.Max(inset - strokeFrom, glowTo - glowFrom);
            float borderF = Mathf.Max(contentDepth, inset + radius) + 2f;
            int border = Mathf.CeilToInt(borderF);
            int size = border * 2 + 8;

            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontSave;

            Color32[] px = new Color32[size * size];
            float inner = inset;
            float side = size - inset * 2f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = RoundedRectDistance(x + 0.5f, y + 0.5f, inner, inner, side, side, radius);
                    float a = 0f;
                    if (d >= strokeFrom && d <= strokeTo)
                    {
                        a = Mathf.Clamp01(Mathf.Min(d - strokeFrom, strokeTo - d) + 0.5f);   // 1px 抗锯齿
                    }
                    else if (d > glowFrom && d < glowTo)
                    {
                        float t = (d - glowFrom) / Mathf.Max(0.001f, glowTo - glowFrom);
                        a = glowAlpha * (1f - t * t);                                        // 峰值在外沿，向外衰减
                    }
                    if (a <= 0.002f) continue;
                    px[y * size + x] = new Color32(
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(color.r) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(color.g) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(color.b) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);

            return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(border, border, border, border));
        }

        /// <summary>圆角矩形有向距离（正 = 在外面，负 = 在里面）。</summary>
        private static float RoundedRectDistance(float x, float y, float left, float top, float w, float h, float radius)
        {
            float halfW = w * 0.5f;
            float halfH = h * 0.5f;
            float cx = left + halfW;
            float cy = top + halfH;
            float dx = Mathf.Abs(x - cx) - (halfW - radius);
            float dy = Mathf.Abs(y - cy) - (halfH - radius);
            float outX = Mathf.Max(dx, 0f);
            float outY = Mathf.Max(dy, 0f);
            float outside = Mathf.Sqrt(outX * outX + outY * outY);
            float inside = Mathf.Min(Mathf.Max(dx, dy), 0f);
            return outside + inside - radius;
        }
    }
}
