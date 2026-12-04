using System;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Audio;
using PoseSnake.Input;
using PoseSnake.Presentation;

namespace PoseSnake.UI
{
    /// <summary>
    /// 标题页：品牌条（MOTION ARENA / TV EDITION）、木质招牌 logo（Resources/UI/logo_title.png）、
    /// 副标题、四枚徽章、**一条竖排选项列表**（玩家人数 / 1P 角色 / 2P 角色 / AI 代玩 /
    /// 玩法与操作说明 / 设置·调试 / 开始游戏）、资源预取进度行、三行 fineprint、底部按键提示、
    /// 折叠的「玩法与操作说明」展开区。
    ///
    /// 玩法职责：首屏只回答两个问题 —— 这是什么、几个人玩；其余说明全部收进折叠区，不挡路（GDD 2.3-I / 5.1-I）。
    /// 文案与 index.html 逐条对应（见 docs/art-bible/UI_NOTES.md 的对照表）；开始按钮的文字由 Boot 通过 SetStartLabel 驱动
    /// （开始游戏 / 取消启动 / 重新尝试 / 已就绪）。
    ///
    /// 遥控器结构（2026-11 重做，用户反馈「有些选项难选或者选不到」）：
    ///   · **一行一个选项，从上到下就是焦点链的顺序**（唯一的出处：<see cref="UiNavSpec.TitleRows"/>）；
    ///   · ↑/↓ 顺序走一圈（末行「开始游戏」↓ 回到首行「玩家人数」、首行 ↑ 绕到末行），OK 激活；
    ///   · ←/→ 只给步进器改值（玩家人数 / 1P 角色 / 2P 角色），其余行的左右是显式边界；
    ///   · 条件行「2P 角色」单人不显示：控件 SetActive(false) + 焦点链由
    ///     <see cref="UiNavSpec.ApplyTitlePlayerCount"/> 直接跨过它 —— 隐藏项不占焦点；
    ///   · 本类只按 <see cref="UiNavSpec"/> 建控件 / 注册 key，不在视图里写第二份「按什么键去哪里」。
    /// 竖向坐标在下面的「竖向节奏常量」里集中写着（面板内坐标，0 = 面板顶边，向下为正）。
    /// </summary>
    public sealed class TitleScreen
    {
        /// <summary>列表里的一行：整行是一颗按钮（焦点框 / 缩放由 UiNav 统一处理），左边行首标签、右边读数。</summary>
        private sealed class Row
        {
            public RectTransform Root;
            public Button Button;
            public Image Bg;
            public Text Label;
            public Text Value;
        }

        // ------------------------------------------------------------------
        // 竖向节奏：**面板内坐标**（0 = 面板顶边，向下为正）
        //   · 每行都用「top + 高」两条常量，改布局只动这里，不散落在 Place() 里；
        //   · 列表行高 38 / 行距 44（留 6px 视觉间隙），开始按钮 56（列表里唯一的主操作）；
        //   · 折叠高 = 按键提示底边 + 10；展开时说明区占掉「小字 + 按键提示」的位置，面板只向下长高。
        // ------------------------------------------------------------------

        /// <summary>品牌条（MOTION ARENA 胶囊 + TV EDITION）在面板内的顶边。</summary>
        private const float RowBrandTop = 8f;

        /// <summary>品牌条高（12px 字放得下）。</summary>
        private const float RowBrandH = 20f;

        /// <summary>招牌顶边（+ 外层 24 顶边距 = 屏上 60）。</summary>
        private const float RowLogoTop = 36f;

        /// <summary>副标题顶边（招牌底边 396 之下留 12）。</summary>
        private const float RowSubtitleTop = 408f;

        /// <summary>副标题高。</summary>
        private const float RowSubtitleH = 18f;

        /// <summary>四枚徽章行的顶边。</summary>
        private const float RowBadgesTop = 436f;

        /// <summary>徽章行高。</summary>
        private const float RowBadgesH = 24f;

        /// <summary>竖排列表第一行（玩家人数）的顶边；最后一行「开始游戏」用 <see cref="StartH"/> 加高。</summary>
        private const float RowListTop = 480f;

        /// <summary>开始按钮高（列表最后一行，比普通行高 18）。</summary>
        private const float StartH = 56f;

        /// <summary>列表行高。</summary>
        private const float RowH = 38f;

        /// <summary>列表行距（行高 38 + 6 间隙）。</summary>
        private const float RowStep = 44f;

        /// <summary>列表行宽（面板 980 宽，两侧各留 180）。</summary>
        private const float RowW = 620f;

        /// <summary>资源预取进度行顶边。</summary>
        private const float RowAssetTop = 850f;

        /// <summary>资源预取 / 提示行高。</summary>
        private const float StatusH = 14f;

        /// <summary>状态提示行顶边。</summary>
        private const float RowHintTop = 868f;

        /// <summary>三行 fineprint 顶边。</summary>
        private const float RowFineTop = 886f;

        /// <summary>三行 fineprint 高（10px 字 × 3 行）。</summary>
        private const float FineH = 40f;

        /// <summary>底部遥控器按键提示行顶边。</summary>
        private const float RowPadsTop = 930f;

        /// <summary>底部按键提示行高。</summary>
        private const float PadsH = 20f;

        /// <summary>「玩法与操作说明」展开区顶边（展开时接在最后一行「开始游戏」底边 800 下方，留 50 的呼吸区）。</summary>
        private const float RowRulesTop = 850f;

        /// <summary>展开区内容高：顶线 1 + 5 行 × 35 + 6 = 182（两条规则列）。</summary>
        private const float RulesH = 182f;

        /// <summary>两条规则列的列距（列宽 430 + 32 间隙）。</summary>
        private const float RulesColumnStep = 462f;

        /// <summary>折叠态面板高 = 按键提示底边 950 + 10。</summary>
        private const float PanelHClosed = RowPadsTop + PadsH + 10f;

        /// <summary>展开态面板高 = 展开区底边 1032 + 10。</summary>
        private const float PanelHOpen = RowRulesTop + RulesH + 10f;

        // ---- 配色：奶油纸卡 + 深棕字（开关「开」态保留深绿底 = 语义色不改） ----
        /// <summary>列表行底（纸卡素材缺失时的奶油实底；有素材时由 UiPaper.Row 盖掉）。</summary>
        private static readonly Color RowBg = UiPaper.Cream;

        /// <summary>开关类行「开」时的底（沿用原来「AI 代玩」开态的绿底）。</summary>
        private static readonly Color RowBgOn = new Color(0.10f, 0.20f, 0.12f, 0.96f);

        /// <summary>行首标签色（奶油底上的深棕）。</summary>
        private static readonly Color RowFg = UiPaper.Ink;

        /// <summary>开关行「开」时的标签色（深绿底上的米白）。</summary>
        private static readonly Color RowFgOn = UiPaper.Cream;

        /// <summary>读数「关 / 未启用」的暗色。</summary>
        private static readonly Color RowValueDim = UiPaper.InkDim;

        /// <summary>步进器两侧 ◀ / ▶ 的颜色（深金棕，奶油底上可读）。</summary>
        private static readonly Color RowArrow = UiPaper.GoldInk;

        private RectTransform _root;
        private RectTransform _panel;
        private UiNav _nav;
        private Button _start;
        private Text _startLabel;
        private Row _playersRow;
        private Row _skinRow;
        private Row _skin2Row;
        private Row _aiplayRow;
        private Row _settingsRow;
        private Row _rulesRow;
        private Button _keyboard;
        private RectTransform _assetRow;
        private Text _assetText;
        private bool _assetVisible;
        private Text _hint;
        private RectTransform _fineprintRoot;
        private RectTransform _padsRoot;
        private RectTransform _rulesContent;
        private Text _subtitle;
        private int _playerCount = 1;
        private bool _rulesOpen;
        private bool _aiPlayOn;

        /// <summary>招牌贴图（静态缓存：标题页只建一次，资源只加载一次）。</summary>
        private static Sprite _logoSprite;

        /// <summary>人数按钮被点（1 / 2）。</summary>
        public event Action<int> PlayerCountChosen;

        /// <summary>「开始游戏」被点（启动体感）。</summary>
        public event Action StartRequested;

        /// <summary>「先用方向键玩」被点（仅编辑器构建存在）。</summary>
        public event Action KeyboardRequested;

        /// <summary>折叠区开合变化。</summary>
        public event Action<bool> RulesToggled;

        /// <summary>
        /// 「AI 代玩」开关被切换（true = 准备阶段自动就绪 + 局内 AI 操作角色；单人 / 双人都生效）。
        /// 只抛给 Boot：存档、发车判据、AI 接管全部由 Boot / 世界层落地，本类只负责显示与交互。
        /// </summary>
        public event Action<bool> AiPlayToggled;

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

        /// <summary>建整页标题画面（nav = 遥控器导航层：控件建好即注册，最后 Commit 把导航图落地）。</summary>
        public void Build(RectTransform parent, UiNav nav)
        {
            _nav = nav;
            _root = UiKit.NewRect("Title", parent);
            UiKit.Stretch(_root);

            Image scrim = UiKit.NewImage("Scrim", _root, null, UiPaper.CreamSoft);
            UiKit.Stretch(scrim.rectTransform);
            // 黄纸底：用参考图的 bg_paper_tile 平铺（原文件，不调色），素材缺失时退回奶油实底
            UiPaper.Tile(scrim);
            scrim.raycastTarget = true;

            _panel = UiKit.NewRect("Panel", _root);
            _panel.anchorMin = new Vector2(0.5f, 1f);
            _panel.anchorMax = new Vector2(0.5f, 1f);
            _panel.pivot = new Vector2(0.5f, 1f);
            _panel.anchoredPosition = new Vector2(0f, -UiLayout.TitlePanelTop);
            _panel.sizeDelta = new Vector2(UiLayout.TitlePanelW, PanelHClosed);
            Image panelBg = UiKit.NewPanel("PanelBg", _panel, UiPaper.Cream);
            UiKit.Stretch(panelBg.rectTransform);
            Image panelBorder = UiKit.NewPanel("PanelBorder", _panel, UiPaper.EdgeInk);
            UiKit.Stretch(panelBorder.rectTransform);
            Image panelInner = UiKit.NewImage("PanelInner", panelBorder.transform, null, UiPaper.Cream);
            UiKit.Stretch(panelInner.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);
            // 原始奶油纸卡 9-slice（参考 UI 的厚度 / 圆角 / 内框线，原文件、原色、不缩放）：
            // 换成功后原来那两层「青描边 + 内层实底」就不需要了，顺手收起；素材缺失时保持原样（界面不会空）。
            if (UiPaper.Panel(panelBg))
            {
                UiKit.SetActive(panelBorder.gameObject, false);
            }
            Image topLine = UiKit.NewLine("TopLine", _panel, UiPaper.GoldInk);
            UiKit.PlaceTopStretch(topLine.rectTransform, 0f, 3f);

            BuildBrand();
            BuildLogo();
            BuildSubtitle();
            BuildBadges();
            // 竖排列表：顺序与 UiNavSpec.TitleRows 完全一致（人数 → 1P 角色 → 2P 角色 →
            // AI 代玩 → 玩法说明 → 设置 / 调试 → 开始游戏，主操作压底）。
            BuildPlayersRow(nav);
            BuildSkinRow(1, nav);
            BuildSkinRow(2, nav);
            BuildAiPlayRow(nav);
            BuildRulesRow(nav);
            BuildSettingsRow(nav);
            BuildStartRow(nav);
            BuildStatusRows();
            BuildRulesContent();
            BuildDevKeyboardButton(nav);

            if (nav != null) nav.StepRequested += HandleNavStep;
            SetPlayerCount(1);          // 建完按 1 人配置落一次链（默认单人）
            if (nav != null) nav.Commit(UiScreenId.Title);
            Hide();
        }

        // ------------------------------------------------------------------
        // 列表行
        // ------------------------------------------------------------------

        /// <summary>列表里第 index 行（0 = 第一行「玩家人数」）的顶边（面板内坐标）。</summary>
        private static float RowTop(int index)
        {
            return RowListTop + index * RowStep;
        }

        /// <summary>
        /// 某一行在竖链里的位置（0 = 第一行）：直接查 <see cref="UiNavSpec.TitleRows"/>。
        /// 屏幕上的上下顺序与焦点链顺序因此永远同源 —— 改顺序只改规格表那一处。
        /// 注意：这只是**建行时的初始位置**；运行期由 <see cref="LayoutRows"/> 按可见行重排
        /// （单人时隐藏的「2P 角色」不占位，下面的行整体上移一格）。
        /// </summary>
        private static int RowIndex(string key)
        {
            string[] rows = UiNavSpec.TitleRows;
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i] == key) return i;
            }
            return 0;
        }

        /// <summary>把一行摆到第 slot 个可见行（0 = 第一行），高度区分普通行 38 与开始按钮 56。</summary>
        private static void PlaceSlot(RectTransform rect, int slot, float height)
        {
            if (rect == null) return;
            UiKit.Place(rect, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -RowTop(slot)), new Vector2(RowW, height));
        }

        /// <summary>key → 行（没建 / 已释放返回 null）。</summary>
        private Row RowOf(string key)
        {
            if (key == UiNavSpec.TitlePlayers) return _playersRow;
            if (key == UiNavSpec.TitleSkin) return _skinRow;
            if (key == UiNavSpec.TitleSkin2) return _skin2Row;
            if (key == UiNavSpec.TitleAiPlay) return _aiplayRow;
            if (key == UiNavSpec.TitleRules) return _rulesRow;
            if (key == UiNavSpec.TitleSettings) return _settingsRow;
            return null;
        }

        /// <summary>
        /// 按当前人数把列表从上到下重排一遍：**按可见行编号**，隐藏的「2P 角色」不占位 ——
        /// 单人时不会在「1P 角色」与「AI 代玩」之间留一个 44px 的空槽（那看起来像少了一行）。
        /// 顺序仍然只来自 <see cref="UiNavSpec.TitleRows"/>（与焦点链同一份表）。
        /// </summary>
        private void LayoutRows()
        {
            string[] rows = UiNavSpec.TitleRows;
            int slot = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i] == UiNavSpec.TitleSkin2 && _playerCount < 2) continue;
                if (rows[i] == UiNavSpec.TitleStart)
                {
                    if (_start != null) PlaceSlot((RectTransform)_start.transform, slot, StartH);
                }
                else
                {
                    Row row = RowOf(rows[i]);
                    if (row != null) PlaceSlot(row.Root, slot, RowH);
                }
                slot++;
            }
        }

        /// <summary>
        /// 建一行：整行一颗按钮（左边行首标签 + 右边读数），返回行数据供刷新读数用。
        /// 竖向位置先按 <paramref name="key"/> 在 <see cref="UiNavSpec.TitleRows"/> 里的下标摆一次（与焦点链同源），
        /// 建完由 <see cref="LayoutRows"/> 按「可见行」重排（隐藏行不占位）。
        /// </summary>
        private Row NewRow(string name, string key, string label)
        {
            Row row = new Row();
            row.Button = UiKit.NewButton(name, _panel, string.Empty, 15, RowBg, RowFg);
            row.Root = (RectTransform)row.Button.transform;
            UiKit.Place(row.Root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -RowTop(RowIndex(key))), new Vector2(RowW, RowH));
            row.Bg = row.Button.targetGraphic as Image;
            row.Label = UiKit.NewText("Label", row.Root, label, 15, RowFg, TextAnchor.MiddleLeft);
            UiKit.Place(row.Label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(36f, 0f), new Vector2(320f, 22f));
            row.Value = UiKit.NewText("Value", row.Root, string.Empty, 16, UiPaper.GreenInk, TextAnchor.MiddleRight);
            UiKit.Place(row.Value.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-36f, 0f), new Vector2(320f, 22f));
            ApplyRowSkin(row, false);
            return row;
        }

        /// <summary>
        /// 列表行的底（只换底，不动标签 / 读数 / 位置）：
        ///   · **中性态** = 原始奶油纸卡 9-slice（btn_tail，右端带小尾巴的列表按钮形态）；
        ///   · **开态**（AI 代玩 = 开）保留原来那块绿底实色 —— 开关状态是一眼要看懂的信息，
        ///     不能被纸卡的固定色吃掉；纸卡素材缺失时两边都退回奶油实底。
        /// </summary>
        private static void ApplyRowSkin(Row row, bool on)
        {
            if (row == null || row.Bg == null) return;
            row.Bg.sprite = UiKit.RoundSprite(10);
            row.Bg.color = on ? RowBgOn : RowBg;
            if (!on) UiPaper.Row(row.Bg);
            // 关 = 奶油底 + 深棕字，开 = 深绿底 + 米白字：标签色必须跟着状态走，
            // 否则「深棕字压在深绿底上」会看不出字。
            if (row.Label != null) row.Label.color = on ? RowFgOn : RowFg;
        }

        /// <summary>步进器行两侧的 ◀ / ▶：明示「这一行左右是改值」，与原来「角色」步进器同一套标记。</summary>
        private static void AddStepperMarks(Row row)
        {
            if (row == null) return;
            Text prev = UiKit.NewText("PrevMark", row.Root, "◀", 12, RowArrow, TextAnchor.MiddleLeft);
            UiKit.Place(prev.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(12f, 0f), new Vector2(20f, 18f));
            Text next = UiKit.NewText("NextMark", row.Root, "▶", 12, RowArrow, TextAnchor.MiddleRight);
            UiKit.Place(next.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-12f, 0f), new Vector2(20f, 18f));
        }

        /// <summary>「开始游戏 / 取消启动 / 重新尝试」：列表最后一行（主操作压底），遥控器默认焦点。</summary>
        private void BuildStartRow(UiNav nav)
        {
            _start = UiKit.NewButton("Start", _panel, UiTexts.StartGame, 24, UiKit.Lime, UiKit.LimeInk);
            UiKit.Place((RectTransform)_start.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -RowTop(RowIndex(UiNavSpec.TitleStart))), new Vector2(RowW, StartH));
            _startLabel = _start.GetComponentInChildren<Text>();
            if (_startLabel != null)
            {
                UiKit.Bold(_startLabel);
                UiKit.Stretch(_startLabel.rectTransform, 56f, 0f, 40f, 0f);
            }
            RectTransform capOk = UiPaper.Keycap("OK", _start.transform, 26f);
            UiKit.Place(capOk, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(18f, 0f), new Vector2(UiKit.KeycapWidth("OK"), 26f));
            _start.onClick.AddListener(delegate { if (StartRequested != null) StartRequested(); });
            if (nav != null) nav.BindButton(UiScreenId.Title, UiNavSpec.TitleStart, _start);
        }

        /// <summary>「玩家人数」步进器行：←/→ 切 1 人 / 2 人（OK = 在两者之间切一下），与角色步进器同一套手感。</summary>
        private void BuildPlayersRow(UiNav nav)
        {
            _playersRow = NewRow("Players", UiNavSpec.TitlePlayers, UiTexts.PlayersRowLabel);
            AddStepperMarks(_playersRow);
            _playersRow.Button.onClick.AddListener(TogglePlayerCount);
            if (nav != null) nav.BindButton(UiScreenId.Title, UiNavSpec.TitlePlayers, _playersRow.Button);
            RefreshPlayerRow();
        }

        /// <summary>
        /// 「1P 角色」/「2P 角色」步进器行：焦点落在它上面时 ←/→ 直接换角色、OK = 下一个
        /// （1P/2P 均只循环六款），选中即写盘（PoseSettingsStore.Save）→
        /// 下一次 World.Reset 的 AssignSkins 直接生效（开局前就定好）。
        /// 导航：<see cref="UiNavSpec.TitleSkin"/> / <see cref="UiNavSpec.TitleSkin2"/> 都是
        /// <see cref="UiNavKind.Stepper"/> —— 左右留给换角色（Stay），进出走上下。
        /// </summary>
        private void BuildSkinRow(int player, UiNav nav)
        {
            bool second = player != 1;
            Row row = NewRow(second ? "Skin2" : "Skin", second ? UiNavSpec.TitleSkin2 : UiNavSpec.TitleSkin,
                second ? UiTexts.SkinLabel2P : UiTexts.SkinLabel1P);
            AddStepperMarks(row);
            int who = player;
            row.Button.onClick.AddListener(delegate { StepSkin(who, 1); });
            if (second) _skin2Row = row;
            else _skinRow = row;
            if (nav != null)
            {
                if (second) nav.BindButton(UiScreenId.Title, UiNavSpec.TitleSkin2, row.Button);
                else nav.BindButton(UiScreenId.Title, UiNavSpec.TitleSkin, row.Button);
            }
            RefreshSkinRow(player);
        }

        /// <summary>
        /// 「AI 代玩」开关行（默认关，存档键 <c>poseSnakeAiPlay</c>，见 <see cref="PoseSettingsStore.AiPlayPrefKey"/>）：
        /// 开 = **准备阶段自动就绪**（两个槽位都不用举手、进度条直接满）+ **局内所有玩家槽位由 AI 操作角色**；
        /// 单人 / 双人都生效，切换后下一局开始即按新值走（不需要重启）。
        /// 控件是**一颗普通按钮**（OK = 切换）：竖链里所有行长得一样、焦点框一样；原来那只 UGUI Toggle 的
        /// 1.16 倍聚焦放大在整行上会压到邻行，所以换成按钮 —— 行为不变，切换后抛 <see cref="AiPlayToggled"/>。
        /// </summary>
        private void BuildAiPlayRow(UiNav nav)
        {
            _aiplayRow = NewRow("AiPlay", UiNavSpec.TitleAiPlay, UiTexts.AiPlayRowLabel);
            _aiplayRow.Button.onClick.AddListener(ToggleAiPlay);
            if (nav != null) nav.BindButton(UiScreenId.Title, UiNavSpec.TitleAiPlay, _aiplayRow.Button);
            RefreshAiPlayRow();
        }

        /// <summary>
        /// 「设置 / 调试」入口行：标题页本身不显示设置面板（<c>UiRoot.ShowTitle</c> 会把面板整体收起），
        /// 所以按 OK 只写一行明确回话，告诉玩家真去哪里打开；这一行仍然在竖链里，一定选得到。
        /// </summary>
        private void BuildSettingsRow(UiNav nav)
        {
            _settingsRow = NewRow("Settings", UiNavSpec.TitleSettings, UiTexts.SettingsRowLabel);
            _settingsRow.Value.text = UiTexts.SettingsRowValue;
            _settingsRow.Value.color = UiPaper.InkDim;
            _settingsRow.Value.fontSize = 14;
            _settingsRow.Button.onClick.AddListener(delegate
            {
                // 说明展开时提示行是收起的：先收起说明，保证这一行按 OK 一定有看得见的回话
                if (_rulesOpen) SetRulesOpen(false);
                SetHint(UiTexts.TitleSettingsHint);
            });
            if (nav != null) nav.BindButton(UiScreenId.Title, UiNavSpec.TitleSettings, _settingsRow.Button);
        }

        /// <summary>
        /// 「玩法与操作说明」折叠行（列表第 6 行）：OK 展开 / 收起。
        /// 展开区画在整条列表的下方（「开始游戏」之下），列表里没有任何一行会跳动。
        /// </summary>
        private void BuildRulesRow(UiNav nav)
        {
            _rulesRow = NewRow("RulesToggle", UiNavSpec.TitleRules, UiTexts.RulesSummary);
            _rulesRow.Value.text = UiTexts.RowExpand;
            _rulesRow.Value.color = UiPaper.InkDim;
            _rulesRow.Value.fontSize = 14;
            _rulesRow.Button.onClick.AddListener(delegate { SetRulesOpen(!_rulesOpen); });
            if (nav != null) nav.BindButton(UiScreenId.Title, UiNavSpec.TitleRules, _rulesRow.Button);
        }

        // ------------------------------------------------------------------
        // 非焦点行：品牌 / 招牌 / 副标题 / 徽章 / 状态 / 小字 / 按键提示
        // ------------------------------------------------------------------

        /// <summary>品牌条：MOTION ARENA 胶囊 + TV EDITION（招牌上方的最后一条品牌信息）。</summary>
        private void BuildBrand()
        {
            RectTransform brand = UiKit.NewRect("Brand", _panel);
            UiKit.Place(brand, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -RowBrandTop), new Vector2(360f, RowBrandH));
            Image pill = UiKit.NewPanel("Pill", brand, UiPaper.CreamSoft);
            UiKit.Place(pill.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-69f, 0f), new Vector2(150f, RowBrandH - 2f));
            Image pillBorder = UiKit.NewPanel("PillBorder", pill.transform, UiPaper.EdgeInk);
            UiKit.Stretch(pillBorder.rectTransform);
            Image pillInner = UiKit.NewImage("PillInner", pillBorder.transform, null, UiPaper.Cream);
            UiKit.Stretch(pillInner.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);
            Text tag = UiKit.NewText("Tag", pill.transform, UiTexts.BrandTag, 12, UiPaper.Ink, TextAnchor.MiddleCenter);
            UiKit.Stretch(tag.rectTransform);
            Text ver = UiKit.NewText("Ver", brand, UiTexts.BrandVersion, 12, UiPaper.InkFaint, TextAnchor.MiddleLeft);
            UiKit.Place(ver.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(96f, 0f), new Vector2(120f, 20f));
        }

        /// <summary>
        /// 标题招牌：贴 <c>Resources/UI/logo_title.png</c>（2000×800 木质招牌 + 「百变贪吃蛇」+ POSE SNAKE）。
        ///   · **严格 2.5:1**：900×360（宽高比恒等于原图，不拉伸）+ preserveAspect 兜底；
        ///   · 贴图自带圆角透明边，本身不会出现方框边；底下再垫一块同色系、比招牌大 7px 的深色圆角盘，
        ///     把木质招牌从深蓝面板上「抬」起来（这就是「同色底过渡」，仍然只有圆角，没有直角边）；
        ///   · 贴图缺失（Resources 被裁 / 导入失败）时退回原来的文本标题，标题页永不空着。
        /// </summary>
        private void BuildLogo()
        {
            Sprite sprite = LoadLogoSprite();
            if (sprite == null)
            {
                Text fallback = UiKit.NewText("Title", _panel, UiTexts.Title, 54, UiPaper.Ink, TextAnchor.MiddleCenter);
                UiKit.Place(fallback.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                    new Vector2(0f, -RowLogoTop), new Vector2(UiLayout.TitleLogoW, UiLayout.TitleLogoH));
                UiKit.Bold(fallback);
                UiKit.AddShadow(fallback, new Color(0f, 0f, 0f, 0.7f), 2.5f);
                return;
            }

            // 新 logo（蛇环 + Snake 字标，见 art-bake/ui-ref/extracted/logo_main_loop.png）是**透明底抠图**，
            // 不是原来那块矩形木牌 —— 原来垫在招牌下面的深色圆角盘在新图上会露成一块黑斑，所以不再画
            // LogoShadow（UiLayout.TitleLogoShadowOutset / Radius 保留但已无引用，下一轮随旧木牌一起删）。
            Image logo = UiKit.NewImage("Logo", _panel, sprite, Color.white);
            logo.preserveAspect = true;
            logo.raycastTarget = false;
            UiKit.Place(logo.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -RowLogoTop), new Vector2(UiLayout.TitleLogoW, UiLayout.TitleLogoH));
        }

        /// <summary>
        /// 副标题（单人 / 双人两套文案，由 <see cref="SetPlayerCount"/> 切换）。
        /// 单独一行紧贴招牌下沿 —— 招牌上已经写了「百变贪吃蛇 / POSE SNAKE」，
        /// 这一行只回答「几个人玩」，所以字号比原来收小（14）并压在招牌正下方。
        /// </summary>
        private void BuildSubtitle()
        {
            _subtitle = UiKit.NewText("Subtitle", _panel, UiTexts.SubtitleSingle, 14, UiPaper.InkDim, TextAnchor.MiddleCenter);
            UiKit.Place(_subtitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -RowSubtitleTop), new Vector2(760f, RowSubtitleH));
        }

        /// <summary>
        /// 招牌贴图加载：优先按 Sprite 取（贴图导入为 Sprite 时），否则按 Texture2D 取再 Sprite.Create
        /// （本工程 Resources/Baked/*.png 走的就是这条：textureType = Default，用 Textured 2D 贴图建精灵）。
        /// 只加载 / 只建一次（静态缓存）；任何异常都吞掉并返回 null，交给调用方退回文本标题。
        /// </summary>
        private static Sprite LoadLogoSprite()
        {
            if (_logoSprite != null) return _logoSprite;

            try
            {
                Sprite imported = Resources.Load<Sprite>(UiLayout.TitleLogoResource);
                if (imported != null)
                {
                    _logoSprite = imported;
                    Debug.Log("[UI] 标题招牌（Sprite）：" + imported.rect.width + "x" + imported.rect.height
                        + " → " + UiLayout.TitleLogoW + "x" + UiLayout.TitleLogoH + "（2.5:1）");
                    return _logoSprite;
                }
            }
            catch (Exception)
            {
                // 导入类型不对 / Resources 不可用：落到下面的 Texture2D 分支
            }

            try
            {
                Texture2D tex = Resources.Load<Texture2D>(UiLayout.TitleLogoResource);
                if (tex != null)
                {
                    _logoSprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                    _logoSprite.name = "ui_logo_title";
                    // 一行诊断：贴图实际像素、压缩格式、mip 数（=1 表示只用 mip0），确认没被 NPOT 缩放改掉比例
                    Debug.Log("[UI] 标题招牌（Texture2D）：" + tex.width + "x" + tex.height
                        + " format=" + tex.format.ToString()
                        + " mipmaps=" + tex.mipmapCount
                        + " → " + UiLayout.TitleLogoW + "x" + UiLayout.TitleLogoH + "（2.5:1）");
                    return _logoSprite;
                }
            }
            catch (Exception)
            {
                // 落到下面的告警
            }

            Debug.LogWarning("[UI] 找不到标题招牌 Resources/" + UiLayout.TitleLogoResource + "，退回文本标题");
            return null;
        }

        /// <summary>四枚徽章（限时 / 玩家数 / 决胜 / 地图），保持原来的位置与字号。</summary>
        private void BuildBadges()
        {
            RectTransform row = UiKit.NewRect("Badges", _panel);
            UiKit.Place(row, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -RowBadgesTop), new Vector2(632f, RowBadgesH));
            for (int i = 0; i < 4; i++)
            {
                Image badge = UiKit.NewPanel("Badge" + i, row, UiPaper.Chip);
                UiKit.Place(badge.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(i * 158f, 0f), new Vector2(150f, RowBadgesH));
                Image left = UiKit.NewLine("Accent", badge.transform, UiPaper.GoldInk);
                UiKit.Place(left.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, RowBadgesH));
                Text value = UiKit.NewText("V", badge.transform, UiTexts.BadgeValue[i], 13, UiPaper.Ink, TextAnchor.MiddleLeft);
                UiKit.Place(value.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(72f, 20f));
                Text label = UiKit.NewText("L", badge.transform, UiTexts.BadgeLabel[i], 11, UiPaper.InkFaint, TextAnchor.MiddleLeft);
                UiKit.Place(label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(78f, 0f), new Vector2(64f, 20f));
            }
        }

        /// <summary>资源预取进度行 / 一行提示 / 三行小字 / 底部按键提示（都不吃焦点）。</summary>
        private void BuildStatusRows()
        {
            _assetRow = UiKit.NewRect("AssetState", _panel);
            UiKit.Place(_assetRow, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -RowAssetTop), new Vector2(600f, StatusH));
            _assetText = UiKit.NewText("Text", _assetRow, string.Empty, 12, UiPaper.GreenInk, TextAnchor.MiddleCenter);
            UiKit.Stretch(_assetText.rectTransform);
            UiKit.SetActive(_assetRow, false);

            _hint = UiKit.NewText("Hint", _panel, string.Empty, 12, UiPaper.InkDim, TextAnchor.MiddleCenter);
            UiKit.Place(_hint.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -RowHintTop), new Vector2(880f, StatusH));

            string text = UiTexts.Fineprint[0] + "\n" + UiTexts.Fineprint[1] + "\n" + UiTexts.Fineprint[2];
            Text fine = UiKit.NewWrappedText("Fineprint", _panel, text, 10, UiPaper.InkFaint, TextAnchor.UpperCenter);
            UiKit.Place(fine.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -RowFineTop), new Vector2(900f, FineH));
            _fineprintRoot = fine.rectTransform;

            _padsRoot = BuildPadHints();
        }

        /// <summary>底部遥控器按键提示（OK 确认 / 方向键移动焦点 / 菜单设置 / 返回暂停）。</summary>
        private RectTransform BuildPadHints()
        {
            RectTransform pad = UiKit.NewRect("PadHints", _panel);
            UiKit.Place(pad, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -RowPadsTop), new Vector2(560f, PadsH));
            float total = 0f;
            for (int i = 0; i < UiTexts.TitlePadKeys.Length; i++)
            {
                total += UiKit.KeycapWidth(UiTexts.TitlePadKeys[i]) + 6f + UiTexts.TitlePadLabels[i].Length * 12f + 18f;
            }
            float x = -total * 0.5f;
            for (int i = 0; i < UiTexts.TitlePadKeys.Length; i++)
            {
                RectTransform cap = UiPaper.Keycap(UiTexts.TitlePadKeys[i], pad, 22f);
                float w = UiKit.KeycapWidth(UiTexts.TitlePadKeys[i]);
                UiKit.Place(cap, new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(w, 22f));
                x += w + 6f;
                Text label = UiKit.NewText("PadLabel" + i, pad, UiTexts.TitlePadLabels[i], 11, UiPaper.InkFaint, TextAnchor.MiddleLeft);
                float lw = UiTexts.TitlePadLabels[i].Length * 12f + 4f;
                UiKit.Place(label.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(lw, 20f));
                x += lw + 18f;
            }
            return pad;
        }

        /// <summary>「玩法与操作说明」展开区：两条规则列（10 条），只在展开时显示。</summary>
        private void BuildRulesContent()
        {
            _rulesContent = UiKit.NewRect("Rules", _panel);
            UiKit.Place(_rulesContent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(32f, -RowRulesTop), new Vector2(916f, RulesH));
            Image top = UiKit.NewLine("TopLine", _rulesContent, UiPaper.LineInk);
            UiKit.Place(top.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(916f, 1f));
            for (int i = 0; i < UiTexts.Rules.Length; i++)
            {
                int col = i < 5 ? 0 : 1;
                int row = i % 5;
                float x = col * RulesColumnStep;
                float y = -6f - row * 35f;
                Text bullet = UiKit.NewText("Bullet" + i, _rulesContent, "·", 14, UiPaper.GoldInk, TextAnchor.UpperLeft);
                UiKit.Place(bullet.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(12f, 18f));
                Text rule = UiKit.NewWrappedText("Rule" + i, _rulesContent, UiTexts.Rules[i], 11, UiPaper.InkDim, TextAnchor.UpperLeft);
                UiKit.Place(rule.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x + 12f, y), new Vector2(430f, 30f));
            }
            UiKit.SetActive(_rulesContent, false);
        }

        /// <summary>
        /// 「先用方向键玩」按钮：**只有编辑器构建 + 开发开关打开才建**（产品路径上不存在键盘按钮）。
        /// 位置在面板右上角（品牌条那一行的右端），遥控器上从「开始游戏」按 ← 过去（见 UiNavSpec.BuildTitle）。
        /// </summary>
        private void BuildDevKeyboardButton(UiNav nav)
        {
            if (!UiDevPolicy.KeyboardFallbackAllowed) return;

            _keyboard = UiKit.NewButton("Keyboard", _panel, UiTexts.KeyboardPlay, 12,
                UiPaper.Cream, UiPaper.Ink);
            UiPaper.Neutral(_keyboard);
            UiKit.Place((RectTransform)_keyboard.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(330f, -RowBrandTop), new Vector2(200f, RowBrandH));
            _keyboard.onClick.AddListener(delegate { if (KeyboardRequested != null) KeyboardRequested(); });
            if (nav != null) nav.BindButton(UiScreenId.Title, UiNavSpec.TitleKeyboard, _keyboard);
        }

        // ------------------------------------------------------------------
        // 读数刷新
        // ------------------------------------------------------------------

        /// <summary>玩家人数那一行的读数（1 人 / 2 人）。</summary>
        private void RefreshPlayerRow()
        {
            if (_playersRow == null) return;
            _playersRow.Value.text = _playerCount >= 2 ? UiTexts.PlayersTwo : UiTexts.PlayersOne;
            _playersRow.Value.color = UiPaper.GreenInk;
        }

        /// <summary>角色行分别显示各自所选角色。</summary>
        private void RefreshSkinRow(int player)
        {
            if (player == 1)
            {
                if (_skinRow == null) return;
                _skinRow.Value.text = SkinCatalog.NameOf(PoseSettingsStore.Current.SkinId);
                _skinRow.Value.color = SkinCatalog.Count > 0 ? UiPaper.GreenInk : UiPaper.InkDim;
                return;
            }

            if (_skin2Row == null) return;
            string skinId2 = PoseSettingsStore.Current.EffectiveSkin2P;
            _skin2Row.Value.text = SkinCatalog.NameOf(skinId2);
            _skin2Row.Value.color = SkinCatalog.Count > 0 ? UiPaper.GreenInk : UiPaper.InkDim;
        }

        /// <summary>「AI 代玩」行：开 = 绿底 + 亮绿「开」；关 = 深蓝底 + 暗色「关」。</summary>
        private void RefreshAiPlayRow()
        {
            if (_aiplayRow == null) return;
            _aiplayRow.Value.text = _aiPlayOn ? UiTexts.ToggleOn : UiTexts.ToggleOff;
            _aiplayRow.Value.color = _aiPlayOn ? new Color(0.78f, 1f, 0.66f, 1f) : RowValueDim;
            ApplyRowSkin(_aiplayRow, _aiPlayOn);
        }

        // ------------------------------------------------------------------
        // 交互
        // ------------------------------------------------------------------

        /// <summary>遥控器 ←/→ 落在步进器上（焦点不动，只改值）。</summary>
        private void HandleNavStep(string key, int delta)
        {
            if (key == UiNavSpec.TitlePlayers) { StepPlayerCount(delta); return; }
            if (key == UiNavSpec.TitleSkin) { StepSkin(1, delta); return; }
            if (key == UiNavSpec.TitleSkin2) { StepSkin(2, delta); return; }
        }

        /// <summary>人数步进器：→ = 2 人、← = 1 人（两端夹住，不做环绕 —— 只有两档，夹住最不意外）。</summary>
        private void StepPlayerCount(int delta)
        {
            int next = delta >= 0 ? 2 : 1;
            if (next == _playerCount) return;
            ChoosePlayerCount(next);
        }

        /// <summary>人数行按 OK：1 人 ⇄ 2 人（与「角色」步进器 OK = 下一个同一套手感）。</summary>
        private void TogglePlayerCount()
        {
            ChoosePlayerCount(_playerCount >= 2 ? 1 : 2);
        }


        /// <summary>上一个 / 下一个：在六款角色上循环，选中即写设置并落盘（与设置面板同一套口径）。</summary>
        private void StepSkin(int player, int delta)
        {
            int count = SkinCatalog.Count;
            bool second = player != 1;
            if (count <= 0)
            {
                // 目录没加载到（Resources/Baked/skins.json 缺失）：保留原值，绝不写入坏 id
                RefreshSkinRow(player);
                SetHint("没有可用的角色：Resources/Baked/skins.json 未就绪，保持「" + SkinCatalog.DefaultName + "」");
                return;
            }

            PoseSettings p = PoseSettingsStore.Current;
            int slot = SkinCatalog.StepIndex(second ? p.EffectiveSkin2P : p.SkinId, delta);
            string skinId = SkinCatalog.IdAt(slot);
            if (second) p.SkinId2P = skinId;
            else p.SkinId = skinId;
            PoseSettingsStore.Current = p;
            PoseSettingsStore.Save();   // 角色是唯一跨进程保存的设置项（滑块不落盘）
            RefreshSkinRow(1);
            RefreshSkinRow(2);

            string name = SkinCatalog.NameAt(slot);
            SetHint((second ? UiTexts.SkinLabel2P : UiTexts.SkinLabel1P) + "：" + name + "（下一局生效）");
        }

        /// <summary>
        /// 点「AI 代玩」：只翻本地显示并抛 <see cref="AiPlayToggled"/>，存档 / 发车 / 接管全由 Boot 决定。
        /// </summary>
        private void ToggleAiPlay()
        {
            SetAiPlayMode(!_aiPlayOn);
            SetHint(_aiPlayOn ? UiTexts.AiPlayHint : UiTexts.AiPlayHintOff);
            if (AiPlayToggled != null) AiPlayToggled(_aiPlayOn);
        }

        /// <summary>
        /// 外部（开发版：选择模式页的「AI:开/关」按钮）请求切换 AI 代玩：改本页读数 + 抛同一个
        /// <see cref="AiPlayToggled"/>。为什么绕这一道：BootFlow 只订阅 `_ui.Title.AiPlayToggled` 这一只
        /// （删掉菜单页时 `_ui.Menu.AiPlayToggled` 那条订阅一起没了），而本轮不改 Boot/ —— 开发按钮借这只
        /// 已有出口落地，event 的语义（"AI 代玩开关被切换"）与实现（存档 / 下一局生效）都和旧菜单页一致。
        /// 页面隐藏时也没有副作用（只写读数，不碰可见性）。
        /// </summary>
        public void RequestAiPlayToggle(bool on)
        {
            SetAiPlayMode(on);
            if (AiPlayToggled != null) AiPlayToggled(on);
        }

        private void ChoosePlayerCount(int count)
        {
            SetPlayerCount(count);
            if (PlayerCountChosen != null) PlayerCountChosen(count);
        }

        // ------------------------------------------------------------------
        // 对外
        // ------------------------------------------------------------------

        /// <summary>显示标题页（同时按当前设置刷新人数 / 角色 / AI 代玩读数）。</summary>
        public void Show()
        {
            UiKit.SetActive(_root, true);
            RefreshPlayerRow();
            RefreshSkinRow(1);    // 设置面板里换过角色 / 目录晚加载：回到标题页时按当前设置重画
            RefreshSkinRow(2);
            RefreshAiPlayRow();
        }

        /// <summary>隐藏标题页。</summary>
        public void Hide()
        {
            UiKit.SetActive(_root, false);
        }

        /// <summary>
        /// 选中人数（读数 + 副标题 + 2P 角色行的显隐 + 焦点链重连）。
        /// 这是「隐藏项不占焦点」的唯一落地点：单人时 2P 角色行 SetActive(false)，
        /// 焦点链由 <see cref="UiNavSpec.ApplyTitlePlayerCount"/> 直接跨过它，再 Commit 把显式导航刷一遍。
        /// </summary>
        public void SetPlayerCount(int playerCount)
        {
            _playerCount = playerCount >= 2 ? 2 : 1;
            bool two = _playerCount >= 2;
            RefreshPlayerRow();
            RefreshSkinRow(1);
            RefreshSkinRow(2);
            if (_skin2Row != null) UiKit.SetActive(_skin2Row.Root, two);
            LayoutRows();   // 隐藏行不占位：单人时下面的行整体上移一格
            if (_subtitle != null) _subtitle.text = two ? UiTexts.SubtitleSplit : UiTexts.SubtitleSingle;
            UiNavSpec.ApplyTitlePlayerCount(_playerCount);
            if (_nav != null) _nav.Commit(UiScreenId.Title);
        }

        /// <summary>当前选中人数。</summary>
        public int PlayerCount
        {
            get { return _playerCount; }
        }

        /// <summary>开始按钮文案与可点状态（开始游戏 / 取消启动 / 重新尝试 / 已就绪）。</summary>
        public void SetStartLabel(string label, bool interactable)
        {
            if (_startLabel != null) _startLabel.text = label;
            if (_start != null) _start.interactable = interactable;
        }

        /// <summary>资源预取进度行；progress &lt; 0 隐藏（说明展开时这一行本来就让位了）。</summary>
        public void SetAssetProgress(float progress01, string overrideText)
        {
            if (progress01 < 0f && string.IsNullOrEmpty(overrideText))
            {
                _assetVisible = false;
                UiKit.SetActive(_assetRow, false);
                return;
            }
            _assetVisible = true;
            UiKit.SetActive(_assetRow, !_rulesOpen);
            if (!string.IsNullOrEmpty(overrideText))
            {
                _assetText.text = overrideText;
                return;
            }
            if (progress01 >= 0.999f) _assetText.text = UiTexts.AssetReady;
            else _assetText.text = UiTexts.AssetPrefetching + UiFormat.Percent01(progress01);
        }

        /// <summary>标题面板上的一行提示（启动失败 / 状态提示 / 切换开关的说明）。</summary>
        public void SetHint(string text)
        {
            if (_hint != null) _hint.text = text;
        }

        /// <summary>
        /// 展开 / 收起「玩法与操作说明」并调整面板高度。
        /// 展开区画在整条列表的下方，占掉「三行小字 + 底部按键提示」那块位置（展开时它们让位）：
        /// 面板只向下长高，列表里没有任何一行会跳动，焦点框也不会被人推着走。
        /// </summary>
        public void SetRulesOpen(bool open)
        {
            _rulesOpen = open;
            UiKit.SetActive(_rulesContent, open);
            UiKit.SetActive(_assetRow, open ? false : _assetVisible);
            if (_hint != null) UiKit.SetActive(_hint.gameObject, !open);
            UiKit.SetActive(_fineprintRoot, !open);
            UiKit.SetActive(_padsRoot, !open);
            if (_rulesRow != null && _rulesRow.Value != null)
            {
                _rulesRow.Value.text = open ? UiTexts.RowCollapse : UiTexts.RowExpand;
            }
            if (_panel != null) _panel.sizeDelta = new Vector2(UiLayout.TitlePanelW, open ? PanelHOpen : PanelHClosed);
            if (RulesToggled != null) RulesToggled(open);
        }

        /// <summary>折叠区是否展开。</summary>
        public bool RulesOpen
        {
            get { return _rulesOpen; }
        }

        /// <summary>写「AI 代玩」开关状态（读数 + 配色）；Boot 载入存档 / 回滚显示都走这一处。</summary>
        public void SetAiPlayMode(bool on)
        {
            _aiPlayOn = on;
            RefreshAiPlayRow();
        }

        /// <summary>标题页「AI 代玩」开关当前值（诊断 / 断言用）。</summary>
        public bool AiPlayMode
        {
            get { return _aiPlayOn; }
        }
    }
}
