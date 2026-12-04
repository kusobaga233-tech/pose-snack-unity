using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Core;
using PoseSnake.Presentation;

namespace PoseSnake.UI
{
    /// <summary>
    /// 结算页（文字与成绩牌）：顶部窄标题带 + 8 列成绩牌 +「再来一局 / 返回主界面 / 跳过演出」。
    /// 玩法职责：演出编排归表现层（Presentation/ResultStage.cs 负责 0.45s 入场 / 4.6s 生长 / 冠军突破屏幕），
    /// 这里只做玩家要在屏幕上读到的字与按钮，版式逐条对齐 Web 原版：
    ///   · 顶部带 66px、标题 clamp(24,2.4vw,34) → 参考分辨率下 34（style.css 1200-1217 行）；
    ///   · 底部成绩牌 8 列等宽、总宽 68.57% 居中（= laneSpan 60% × 8/7，style.css 1249-1258 行）、
    ///     每列 border-top 3px 用各自颜色、rank 19 金 / len 23 / name 15 / extra 11（style.css 2535-2538 行）；
    ///   · 生长演出期间标题淡出、成绩牌压到 42%、节数先不显示（style.css 1347-1354 行的 stage-growing）；
    ///   · 中间是舞台（地平线 / 刻度 / 8 条蛇，由 Mesh 画在相机里）+ 一层 `bg-result` 深空底。
    ///     **深空底不在本页**：它在世界层之下（见 <see cref="ResultStage"/> 的底层 quad），只给空场地垫底，
    ///     蛇柱画在它上面，颜色与「没有背景」时逐像素一致（本轮修掉「背景层压暗蛇柱」的遮挡）。
    ///   · **成绩牌左侧头像**：`badge-rank-sm` 的图里自带一颗 49×49 的空槽位（原版是摄像头裁出来的头像，
    ///     本工程没有读回通路，见 HANDOFF「结算头像」）—— 空着就是一颗纯黑圆角方块。
    ///     这里用**角色头像**（`UI/avatar-*`）把它填满：玩家按设置里选的皮肤，AI 按昵称反查皮肤（名字跟皮肤走），
    ///     取不到的角色用 `UI/avatar-default`；素材缺失时整个头像节点隐藏，绝不留黑底。
    ///   · **大魔王一行**（顶部带右侧、跳过演出左边）：`大魔王 +37 · 荧纹 1234 → 1271` /
    ///     保底 `大魔王 ±0 · 已保底` / 不计分 `大魔王 · 本局不计分`；晋级时标题换成 `晋级 · 流霓`。
    ///     全部读数来自 <see cref="RoundResult.Demon"/>（Core/DemonScore 算好），本页只拼字。
    /// </summary>
    public sealed class ResultScreen
    {
        private sealed class Cell
        {
            public RectTransform Root;
            public Image Bg;
            /// <summary>左侧头像（填满 badge-rank-sm 图里自带的空槽位；素材缺失时整个节点隐藏）。</summary>
            public Image Avatar;
            /// <summary>当前头像的 key（皮肤 id；null = 默认经典）——只在换人时重建贴图，逐帧不碰。</summary>
            public string AvatarKey;
            public Image Bar;
            public Image Sep;
            public Text Rank;
            public Text Name;
            public Text Badge;
            public Text Length;
            public Text Extra;
            public UiTextSlot RankSlot;
            public UiTextSlot NameSlot;
            public UiTextSlot BadgeSlot;
            public UiTextSlot LengthSlot;
            public UiTextSlot ExtraSlot;
            public bool Self;
        }

        private RectTransform _root;
        private RectTransform _top;
        private RectTransform _bottom;
        /// <summary>底排底色（上 14px 半透明 + 下面实底深色纸卡）：随 <see cref="ShowBottomCards"/> 一起隐藏。</summary>
        private Image _bottomBg;
        /// <summary>底排顶部 14px 渐隐：随 <see cref="ShowBottomCards"/> 一起隐藏，否则会剩一条压暗的窄边。</summary>
        private Image _bottomFade;
        /// <summary>
        /// 底部底板（用户 2026-11-26 口径）：全屏等宽、从 <see cref="UiArt.ResultPlateTopY"/>=840 一直铺到
        /// 页面最底部 1080；顶边就是蛇柱柱脚线（原计分板面板的板底也在同一条线上，面板现已整块删除），
        /// 两颗按钮（872..936）与提示行（盒 950..990、中心锚点 960）压在底板上（建在舞台层之后、Actions 之前）。
        /// </summary>
        private Image _plate;
        /// <summary>底板顶部 1px 亮边（#7DE07D α0.35，只做分隔线，不做圆角）。</summary>
        private Image _plateEdge;
        /// <summary>改版验收日志（底板层级 + 三行文字读数）是否已打：每局结算只打一次。</summary>
        private bool _evidenceLogged;
        /// <summary>大魔王积分面板（结算页之上的弹出层，只在「大魔王计分局 + 演出播完」时自动弹）。</summary>
        private DemonPanel _demonPanel;
        /// <summary>本局积分面板是否已经弹过（每局只弹一次；Show() 里复位）。</summary>
        private bool _demonPanelShown;
        private RectTransform _cellsRoot;
        private CanvasGroup _cellsGroup;
        private CanvasGroup _actionsGroup;
        private Text _demon;
        private Text _demon2;
        private Image _demonChip;
        private Color _demonInk = UiArt.TextAccent;
        private Button _skip;
        private Button _again;
        private Text _againLabel;
        private Button _leave;
        private Text _hint;
        private ResultStageOverlay _stage;
        private readonly List<ResultStage.Label> _labels = new List<ResultStage.Label>(24);
        private readonly Cell[] _cells = new Cell[8];
        private RoundResult _result;
        private int _playerCount = 1;
        private bool _settled;
        private bool _settleInit;
        private float _step = 0.0857f;

        /// <summary>
        /// 是否显示底部 8 张成绩牌（产品口径 = <b>false</b>：底部牌与柱顶名次牌表达的是同一份内容，
        /// 用户要求整排隐藏，只留「再来一局 / 返回主界面」）。
        /// 只控制显示、不删代码：8 个 Cell 照常创建 / 布局 / 在 Show() 里更新，回滚把这里改回 true 即可。
        /// 隐藏时连成绩牌那两块底色（BottomBg / BottomFade）一起关掉 —— 只关卡片会留下一条 176px 的
        /// 深色空条，用户明确要求「不能留黑条 / 占位」。
        /// </summary>
        public const bool ShowBottomCards = false;

        /// <summary>「跳过演出」被点击。</summary>
        public event Action SkipRequested;

        /// <summary>「再来一局」被点击。</summary>
        public event Action RestartRequested;

        /// <summary>
        /// 「返回主界面」被点击：结束本局 → 回标题页，与暂停层是**同一个出口**
        /// （UiRoot.LeaveToTitleRequested → BootFlow.LeaveToTitle），不在这里新开一条回标题链路。
        /// </summary>
        public event Action LeaveRequested;

        /// <summary>
        /// 「返回主界面」在遥控器导航图里的 key。`UiNavSpec` 不是本文件的归属，所以先在**没有声明**的
        /// 前提下定义在这里，由 <see cref="BindLeaveNav"/> 按"图里有才注册"的方式绑定：
        /// 补图的改动只需要在 `UiNavSpec.BuildResult()` 里加
        /// <c>s.Add(new UiNavNode(ResultScreen.LeaveNavKey, UiNavKind.Button));</c>，
        /// 并把 ResultSkip / ResultAgain / ResultLeave 三个节点的 Up/Down/Left/Right 连起来
        /// （同时补 `ValidateRequiredContent` / `RequireKind` 两处清单）。补完这行绑定自动生效。
        /// </summary>
        public const string LeaveNavKey = "result.leave";

        /// <summary>根节点（铺满屏幕；中间透明，不挡演出）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>是否正在显示。</summary>
        public bool Visible
        {
            get { return _root != null && _root.gameObject.activeSelf; }
        }

        /// <summary>建结算页（顶部标题带 + 舞台文字层 + 底部底板 + 8 列成绩牌 + 大魔王积分面板；nav = 遥控器导航层）。
        /// **计分板面板（柱子背后那块圆角半透底）已按用户 2026-11-26 口径整块删除**：节点与贴图都不建。</summary>
        public void Build(RectTransform parent, UiNav nav)
        {
            _root = UiKit.NewRect("Result", parent);
            UiKit.Stretch(_root);

            // 深空底（bg-result）**不建在这里**：它挂在世界层之下（Presentation/ResultStage 的底层 quad，
            // renderQueue 2999 < 舞台主网格 3000），只给空场地垫底；蛇柱画在它上面，不再被 0.72 的 UI 图层压暗。
            // 这里只剩「叠在舞台之上的字与牌」—— 层级与本轮之前一致，只是少了那块全屏半透明底。
            // 预加载一次贴图（真正贴它的人在 ResultStage）：缺图时舞台退回自己的实底天空，日志留一条证据。
            if (FiveScreenArt.ResultBackground == null && UiSprites.BgResult == null)
            {
                Debug.LogWarning("[UI] 结算背景素材缺失：UI/bg-result（舞台退回实底天空）");
            }

            // **计分板面板（红框区域那块圆角半透底，原 BuildBoard）用户 2026-11-26 口径 = 整块删掉**：
            // 节点不建、贴图不贴、也不留空占位；柱子背后直接露出结算背景（bg-result，世界层 renderQueue 2999）。
            // 保留：柱子本体 / 柱顶三行字 / 刻度线 / 柱脚地平线 840（UiArt.ResultBoardBottom）/ 两按钮 / 底部底板。

            // 舞台文字层（蛇头名次牌 / 刻度数字 /「突破屏幕！」）：建在根节点最前面 → 渲染在底部底板之下。
            _stage = new ResultStageOverlay();
            _stage.Build(_root);

            // 底部底板：**建在舞台文字层之后**（= 盖住蛇柱身体的下半截）、**建在 Top / Bottom / Actions
            // 之前**（= 两颗按钮在它上层）。顶部信息 / 柱顶文字 / 按钮的位置一个像素都不动。
            BuildPlate();

            BuildTop(nav);
            BuildBottom();
            BuildActions(nav);

            // 大魔王积分面板（结算页之上的弹出层）：最后建 = 兄弟顺序最后 = 压在整页最上层。
            // 它自己带一层暗幕，弹出期间焦点锁在唯一那颗「确定」上（见 DemonPanel / UiRoot.Back）。
            _demonPanel = new DemonPanel();
            _demonPanel.Build(_root, nav, _again);
            if (_demonPanel.OkButton != null)
            {
                _demonPanel.OkButton.onClick.AddListener(delegate { CloseDemonPanel(); });
            }

            // 全部建完（含大魔王面板）后按不变量排一次层序：底板 → 按钮组 → 大魔王面板（见 EnforceLayerOrder）。
            EnforceLayerOrder();

            SetSettled(false);
            if (nav != null) nav.Commit(UiScreenId.Result);
            Hide();
        }

        /// <summary>
        /// 底部底板（用户 2026-11-26 口径）：**全屏等宽**（x 0..1920）、从 y=840 一直铺到页面最底部（y=1080），
        /// 深色半透明 <see cref="UiArt.ResultPlateTint"/>（#0B1220 α0.85）+ 顶部一条 1px 亮边
        /// <see cref="UiArt.ResultPlateEdgeTint"/>（#7DE07D α0.35）做分隔；**不要圆角**（等宽贴边）。
        /// 摆放用「贴屏幕底边 + 横向铺满」：非 16:9 的电视上也永远是「与屏幕等宽 + 到页面最底部」。
        /// 层级 = 兄弟顺序（见 <see cref="Build"/> 里的建法）：舞台文字层 → **底板** → Top / Bottom / Actions，
        /// 所以按钮组（872..936）与提示行（950..976）画在底板上层。底板自己不接收点击（raycastTarget = false）。
        /// </summary>
        private void BuildPlate()
        {
            _plate = UiKit.NewImage("BottomPlate", _root, null, UiArt.ResultPlateTint);
            UiKit.PlaceBottomStretch(_plate.rectTransform, 0f, UiArt.ResultPlateH);
            _plate.raycastTarget = false;

            _plateEdge = UiKit.NewImage("Edge", _plate.rectTransform, null, UiArt.ResultPlateEdgeTint);
            UiKit.PlaceTopStretch(_plateEdge.rectTransform, 0f, UiArt.ResultPlateEdgeH);
            _plateEdge.raycastTarget = false;
        }

        /// <summary>
        /// 结算页根节点下的**层序不变量**（只在「建完」与「每次显示」时各排一次，**不做每帧强制排序**）：
        /// <code>
        ///   舞台文字层(StageLabel*) &lt; 底部底板(BottomPlate) &lt; Top / Bottom &lt; 按钮组(Actions) &lt; 大魔王面板(含它自带的暗幕)
        /// </code>
        /// 为什么必须显式排：底板是 α0.85 的半透明深色（#0B1220），一旦它排到按钮组后面，两颗按钮与提示行就会被压暗 /
        /// 糊掉（用户 2026-11-26 红框报的就是这个观感）；反过来，底板排到舞台文字层之前就盖不住柱子下半截。
        /// **这里只动 sibling 顺序，位置 / 尺寸一个像素都不动。**
        /// 大魔王面板必须是最后一条兄弟：它自带全屏暗幕，弹层期间要压住整页（<see cref="DemonPanel.Show"/> 里也会
        /// SetAsLastSibling 兜一次）。本方法先把按钮组摆到最末，面板再追加到按钮组之后，所以两者的先后不会被这次调整弄反。
        /// </summary>
        private void EnforceLayerOrder()
        {
            if (_root == null) return;
            // 舞台文字层的条数 = 建的时候一次性铺满的对象池（StageLabel0..N-1）：底板就紧跟在它们后面
            int stageCount = 0;
            for (int i = 0; i < _root.childCount; i++)
            {
                if (_root.GetChild(i).name.StartsWith("StageLabel", StringComparison.Ordinal)) stageCount++;
            }
            if (_plate != null) _plate.rectTransform.SetSiblingIndex(stageCount);                     // 底板：盖住世界层、又在按钮组之下
            if (_actionsGroup != null) _actionsGroup.transform.SetAsLastSibling();                    // 按钮组（含提示行）：压住底板
            if (_demonPanel != null && _demonPanel.Root != null) _demonPanel.Root.SetAsLastSibling(); // 面板 + 暗幕：最上层

            int plateIdx = _plate != null ? _plate.transform.GetSiblingIndex() : -1;
            int actionsIdx = _actionsGroup != null ? _actionsGroup.transform.GetSiblingIndex() : -1;
            int panelIdx = _demonPanel != null && _demonPanel.Root != null ? _demonPanel.Root.GetSiblingIndex() : -1;
            Debug.Log("[Result] 层序 舞台文字层=0.." + (stageCount - 1)
                + " 底板=" + plateIdx + " 按钮组=" + actionsIdx + " 大魔王面板=" + panelIdx
                + " 根子节点=" + _root.childCount
                + " 不变量=" + ((plateIdx >= stageCount && plateIdx < actionsIdx && actionsIdx < panelIdx) ? 1 : 0));
        }

        /// <summary>
        /// 顶部窄标题带：66px，只剩右上角的「大魔王段位胶囊（单 / 双行）」与「跳过演出」。
        /// **2026-11-27（用户口径：「结算界面左上角这个框和文本删除，无意义」）**：左上角那一组
        /// （`badge-title-sm` 圆角背板 TitleBadge + 标题文字 Title「第 N 名 · 本局获胜！」+ Stats「最长 N 节…」+ 圆点 Dot）
        /// 的节点**整组不建** —— 不是 SetActive(false)，是压根没有这些节点，也不留空占位。
        /// 右上胶囊 / 跳过 / 底排按钮 / 提示行 / 底板的位置一个像素都没动（见 LogPlateEvidence 的读数）。
        /// </summary>
        private void BuildTop(UiNav nav)
        {
            _top = UiKit.NewRect("Top", _root);
            UiKit.PlaceTopStretch(_top, 0f, UiLayout.ResultTopH);

            // 原版是「深色 → 44px 处 46% → 66px 全透明」的渐变；用两段实色近似（省一层渐变贴图）
            Image topBgHi = UiKit.NewImage("TopBgHi", _top, null, new Color(0.024f, 0.008f, 0.063f, 0.90f));
            UiKit.PlaceTopStretch(topBgHi.rectTransform, 0f, 44f);
            Image topBgLo = UiKit.NewImage("TopBgLo", _top, null, new Color(0.024f, 0.008f, 0.063f, 0.42f));
            UiKit.PlaceTopStretch(topBgLo.rectTransform, -44f, 22f);

            // 大魔王结算行（追加的一行，挂在顶部带里、贴在「跳过演出」左边，右对齐）：
            //   计分局 =「大魔王 +37 · 荧纹 1234 → 1271」；保底 =「大魔王 ±0 · 已保底」；
            //   双人 / 普通模式 =「大魔王 · 本局不计分」。只显示玩家自己的段位（AI 没有段位）。
            // 位置：右边缘离屏幕右沿 206px（跳过演出按钮从 196 起），宽 460 —— 单人局最长的一行约 300px，
            // 不会压到左边的名字 / 成绩行；双人局这一行只有「不计分」那种短文，更短。
            // 大魔王结算行做成「段位胶囊」：chip 九宫格底 + 绿字（晋级态更亮，见 Show / UiArt.TextAccentBright）。
            // 文字的 RectTransform 完全不动（右对齐在 -206 / 460×24）；胶囊是新增背板，宽度在 Show() 里
            // 按文字实际宽度重算（LayoutDemonChip），不会挤动这一行的任何现有排版。
            _demonChip = UiKit.NewImage("DemonChip", _top, UiSprites.Chip, Color.white);
            // Snake2 chip 原生 190×64 / border 30；胶囊高 48（双人 52）< 60 → 等比缩到 24/24，圆角不被压扁
            UiKit.NineSlice(_demonChip, UiSprites.Chip, new Vector4(30f, 30f, 30f, 30f));
            UiArt.FitSlicedHeight(_demonChip, UiArt.DemonChipH);
            UiKit.Place(_demonChip.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-194f, 0f), new Vector2(0f, UiArt.DemonChipH));
            _demonChip.raycastTarget = false;
            UiKit.SetActive(_demonChip, false);

            _demon = UiKit.NewText("Demon", _top, string.Empty, 16, UiArt.TextAccent, TextAnchor.MiddleRight);
            UiKit.Place(_demon.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-206f, 0f), new Vector2(460f, 24f));
            UiKit.Bold(_demon);

            // 双人局第二行（用户 2026-11-26：「结算页右上那行段位摘要 2P 时两行」）：
            //   P1 +130 · 赤链蛇
            //   P2 +5 · 小小蛇
            // 单人行时整行隐藏、位置一个像素不动（还是原来那一行 460×24 @(-206,0)）。
            // 双人时两行各占 22 高、上下分开 ±11，胶囊高度 48 → 52（九宫格下界 48 压不住两行）。
            _demon2 = UiKit.NewText("Demon2", _top, string.Empty, 16, UiArt.TextAccent, TextAnchor.MiddleRight);
            UiKit.Place(_demon2.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-206f, 0f), new Vector2(460f, 24f));
            UiKit.Bold(_demon2);
            UiKit.SetActive(_demon2, false);

            _skip = UiKit.NewButton("Skip", _top, UiTexts.SkipStage, 14, new Color(0.031f, 0.078f, 0.141f, 0.92f), UiKit.Cyan);
            UiKit.Place((RectTransform)_skip.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-20f, 0f), new Vector2(176f, 38f));
            // 中性胶囊按钮换深色纸卡（「再来一局」绿 / 「返回主界面」暗红保持原色）
            SkinSecondaryButton(_skip);
            _skip.onClick.AddListener(delegate { if (SkipRequested != null) SkipRequested(); });
            if (nav != null) nav.BindButton(UiScreenId.Result, UiNavSpec.ResultSkip, _skip);
        }

        /// <summary>
        /// 底部 8 张成绩牌（**产品口径 = 隐藏**，开关见 <see cref="ShowBottomCards"/>）：
        /// 8 个 Cell / 文本 / 两块底色照常创建，只把显示关掉 —— 回滚把 ShowBottomCards 改成 true 即可。
        /// 本轮布局改版只搬按钮（见 <see cref="BuildActions"/>），成绩牌这条带一个像素都没动。
        /// </summary>
        private void BuildBottom()
        {
            _bottom = UiKit.NewRect("Bottom", _root);
            UiKit.PlaceBottomStretch(_bottom, 0f, UiLayout.ResultBottomH);

            // 原版：0 → 12px 处 95% → 99% 的渐变；这里用「上 14px 半透明 + 下面实底」两段近似
            _bottomBg = UiKit.NewImage("BottomBg", _bottom, null, new Color(0.016f, 0.035f, 0.055f, 0.96f));
            // 底部成绩条换深色纸卡 9-slice：**向下多铺 46px**（= 纸卡的 56px 圆角带）让下面两个圆角落在
            // 屏幕外，屏幕上只留「上边一条圆角 + 内框线」，否则整条带子的下角会在画面最底边露出缺口。
            UiKit.Stretch(_bottomBg.rectTransform, 0f, 14f, 0f, -46f);
            UiKit.NineSlice(_bottomBg, UiSprites.PanelMain, new Vector4(48f, 48f, 48f, 48f));
            _bottomFade = UiKit.NewImage("BottomFade", _bottom, null, new Color(0.020f, 0.008f, 0.051f, 0.55f));
            UiKit.PlaceTopStretch(_bottomFade.rectTransform, 0f, 14f);

            _cellsRoot = UiKit.NewRect("Cells", _bottom);
            UiKit.Stretch(_cellsRoot);
            _cellsGroup = _cellsRoot.gameObject.AddComponent<CanvasGroup>();
            _cellsGroup.interactable = false;
            _cellsGroup.blocksRaycasts = false;

            for (int i = 0; i < 8; i++) _cells[i] = BuildCell(_cellsRoot, i);
            LayoutCells(UiLayout.DefaultLaneSpan / 7f);

            // 整排卡片 + 它们的两个底色一起关掉，底部露出舞台本身，没有黑条 / 占位。
            UiKit.SetActive(_cellsRoot, ShowBottomCards);
            UiKit.SetActive(_bottomBg, ShowBottomCards);
            UiKit.SetActive(_bottomFade, ShowBottomCards);
        }

        /// <summary>沿用两颗按钮与提示行；按钮按参考结构框，提示只下移至按钮带下的原底板内。</summary>
        private void BuildActions(UiNav nav)
        {
            RectTransform actions = UiKit.NewRect("Actions", _root);
            UiKit.Stretch(actions);
            _actionsGroup = actions.gameObject.AddComponent<CanvasGroup>();

            _again = UiKit.NewButton("Again", actions, UiTexts.NextRound, 58, UiKit.Lime, UiArt.ButtonInk);
            UiArt.PlaceScreen((RectTransform)_again.transform, UiArt.ResultAgain);
            FiveScreenArt.PillBody(_again);
            OpaqueDisabledTint(_again);
            _againLabel = _again.GetComponentInChildren<Text>();
            if (_againLabel != null) { UiKit.Bold(_againLabel); UiKit.Stretch(_againLabel.rectTransform, 112f, 15f, 80f, 15f); }
            RectTransform cap = UiKit.NewKeycap("OK", _again.transform, 30f);
            UiKit.Place(cap, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(58f, 0f), new Vector2(UiKit.KeycapWidth("OK"), 30f));
            _again.onClick.AddListener(delegate { if (RestartRequested != null) RestartRequested(); });
            if (nav != null)
            {
                nav.BindButton(UiScreenId.Result, UiNavSpec.ResultAgain, _again);
                FiveScreenArt.PillFocusLayer(_again);
            }

            // 「返回主界面」：结算后换人数 / 换角色不必重启进程（TODO_UNFINISHED B5）。
            // 字号与尺寸跟「再来一局」一致；底色沿用暂停层"危险操作"的暗红，一眼看出它会结束本局。
            // 演出没走完时它照样可点（与「再来一局」不同：离开不需要等蛇长满）。
            _leave = UiKit.NewButton("Leave", actions, UiTexts.ResultLeave, 52,
                new Color(0.145f, 0.055f, 0.085f, 0.96f), UiArt.TextPrimary);
            Text leaveLabel = UiKit.Bold(_leave.GetComponentInChildren<Text>());
            if (leaveLabel != null) UiKit.Stretch(leaveLabel.rectTransform, 82f, 15f, 82f, 15f);
            OpaqueDisabledTint(_leave);
            UiArt.PlaceScreen((RectTransform)_leave.transform, UiArt.ResultHome);
            FiveScreenArt.PillBody(_leave);
            _leave.onClick.AddListener(delegate { if (LeaveRequested != null) LeaveRequested(); });
            BindLeaveNav(nav, _leave);
            FiveScreenArt.PillFocusLayer(_leave);

            // 提示行仍水平居中；盒 1020..1060，避开新按钮及其焦点效果。
            // 字号 30（原 15 看不清）、颜色 #C8D6EA（原 #9FB0C8@0.85 偏暗）；压在底板（840..1080）上，
            // 跟着按钮组一起淡出（同一个 CanvasGroup）。加粗 = 深色底上更清楚（与标题 / 成绩行同一口径）。
            _hint = UiKit.Bold(UiKit.NewText("Hint", actions, UiTexts.ResultHint, UiArt.ResultHintFontSize,
                UiArt.ResultHintInk, TextAnchor.MiddleCenter));
            UiArt.PlaceScreenCenterAnchor(_hint.rectTransform, UiArt.ResultHintCenterX, UiArt.ResultHintCenterY,
                UiArt.ResultHintBoxW, UiArt.ResultHintBoxH);
        }

        // ------------------------------------------------------------------
        // UI-v2 深蓝皮（第三阶段）：按钮底换成成品 9-slice；尺寸 / 位置 / 字号一个没动
        // ------------------------------------------------------------------

        /// <summary>
        /// 「再来一局」= **统一按钮皮**（暂停页胶囊，2026-11-30）+ 纯白字（<see cref="UiArt.ButtonInk"/>）。
        /// 本轮把原来的 `button-result-native`（510×126 / border 62）也并到 `button-pause-native`：
        /// 两张都是「圆角 = 半高」的正胶囊，但配色不一致（本体 #0D2552 vs #082345、顶部高光
        /// #4A77B6 vs #7F91A1），摆在同一屏会和 176×38 的「跳过演出」看成两种按钮。
        /// </summary>
        private static void SkinPrimaryButton(Button btn)
        {
            if (btn == null) return;
            Image img = btn.targetGraphic as Image;
            if (img != null)
            {
                // 统一按钮皮（形状 / 配色 / 按高度等比收缩 / 焦点光贴合都在 UiKit 里统一管）
                UiKit.SkinButton(img);
            }
            Text label = btn.GetComponentInChildren<Text>();
            if (label != null) label.color = UiArt.ButtonInk;
        }

        /// <summary>
        /// 中性按钮（跳过演出，176×38）= 统一按钮皮 + 浅色字。**和下面两颗 300×64 是同一张图**：
        /// 尺寸差 3 倍时由 <see cref="UiArt.FitSlicedExact"/> 反算倍率，两端仍是正半圆（38 高 → 圆角 19）。
        /// </summary>
        private static void SkinSecondaryButton(Button btn)
        {
            if (btn == null) return;
            Image img = btn.targetGraphic as Image;
            if (img != null) UiKit.SkinButton(img);
            Text label = btn.GetComponentInChildren<Text>();
            if (label != null) label.color = UiArt.TextPrimary;
        }

        /// <summary>
        /// 禁用态**不透明**：UGUI 默认 disabledColor 是「0.5 灰 + α0.55」，α0.55 会让底板（α0.85 深色）
        /// 从按钮背后透上来 —— 演出没走完时「再来一局」就还是被压暗（用户 2026-11-26 红框口径：红框里
        /// 的内容必须与「没有底板」逐像素一致）。这里只把 α 抬到 1，灰度 0.5 保留：照样一眼看出不可点。
        /// </summary>
        private static void OpaqueDisabledTint(Button btn)
        {
            if (btn == null) return;
            ColorBlock cb = btn.colors;
            Color d = cb.disabledColor;
            if (d.a >= 1f) return;
            d.a = 1f;
            cb.disabledColor = d;
            btn.colors = cb;
        }

        /// <summary>
        /// 「回到主页」= 统一按钮皮 + 浅色字。
        /// 本体不再有暗红底：本轮按钮形状 / 配色全部统一到暂停页胶囊（危险语义只由文字色表达，
        /// 结算页这颗是正常出口、不是危险操作，所以字仍是浅色 <see cref="UiArt.TextPrimary"/>）。
        /// </summary>
        private static void SkinDangerButton(Button btn)
        {
            if (btn == null) return;
            Image img = btn.targetGraphic as Image;
            if (img != null) UiKit.SkinButton(img);
            Text label = btn.GetComponentInChildren<Text>();
            if (label != null) label.color = UiArt.TextPrimary;
        }

        /// <summary>
        /// 把「返回主界面」注册进遥控器导航图。**只在 UiNavSpec 已经声明了这个 key 时才注册**：
        /// 导航图不是本文件的归属，在别人补上 <see cref="LeaveNavKey"/> 之前，UiNav 每次 Commit 都会 Warn
        /// 「控件不在 UiNavSpec 里」—— 那会把日志刷脏，而这条缺陷本来只需要一条 TODO。
        /// 补图之后这个分支自动成立，本文件不需要再改。
        /// </summary>
        private static void BindLeaveNav(UiNav nav, Button button)
        {
            if (nav == null || button == null) return;
            UiScreenSpec spec = UiNavSpec.Get(UiScreenId.Result);
            if (spec == null || !spec.HasKey(LeaveNavKey)) return;
            nav.BindButton(UiScreenId.Result, LeaveNavKey, button);
        }

        private Cell BuildCell(RectTransform parent, int index)
        {
            Cell c = new Cell();
            c.Root = UiKit.NewRect("Cell" + index, parent);
            c.Bg = UiKit.NewNine("Bg", c.Root, UiSprites.BadgeRankSm, Color.white);
            UiKit.Stretch(c.Bg.rectTransform);

            // 头像：badge-rank-sm 的图左端自带一颗 49×49 的空槽位（原版放摄像头头像）。
            // 这里先建节点、贴图在 Show() 里按行填 —— 空着不贴图就是一颗纯黑圆角方块（本轮用户指出的那个）。
            // 画在行底之上、所有文字之下（文字万一压到边缘也仍读得清）。
            c.Avatar = UiKit.NewImage("Avatar", c.Root, null, Color.white);
            c.Avatar.preserveAspect = true;
            c.Avatar.raycastTarget = false;
            UiKit.Place(c.Avatar.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(UiArt.ResultAvatarX, -UiArt.ResultAvatarY),
                new Vector2(UiArt.ResultAvatarSize, UiArt.ResultAvatarSize));
            UiKit.SetActive(c.Avatar, false);

            c.Bar = UiKit.NewLine("Bar", c.Root, Color.white);
            UiKit.PlaceTopStretch(c.Bar.rectTransform, 0f, UiLayout.ResultBarH);

            // 列与列之间的 1px 分隔线（原版 border-right: 1px solid rgba(255,255,255,0.06)）
            c.Sep = UiKit.NewImage("Sep", c.Root, UiKit.WhiteSprite(), new Color(1f, 1f, 1f, 0.06f));
            c.Sep.rectTransform.anchorMin = new Vector2(1f, 0f);
            c.Sep.rectTransform.anchorMax = new Vector2(1f, 1f);
            c.Sep.rectTransform.pivot = new Vector2(1f, 0.5f);
            c.Sep.rectTransform.sizeDelta = new Vector2(1f, 0f);
            c.Sep.rectTransform.anchoredPosition = Vector2.zero;

            c.Rank = UiKit.Bold(UiKit.NewText("Rank", c.Root, "1", UiLayout.ResultRankSize, UiArt.TextAccent, TextAnchor.MiddleCenter));
            UiKit.Place(c.Rank.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -6f), new Vector2(120f, 24f));
            c.RankSlot = new UiTextSlot(c.Rank);

            // 名字一行：字号 15 但必须加粗（Web 的 .r-name 是 700；之前漏了 Bold，电视上细得几乎看不见），
            // 宽度按 UiLayout.ResultNameMaxW，超长名字由 UiTexts.FitName 截断，绝不溢出到隔壁格。
            c.Name = UiKit.Bold(UiKit.NewText("Name", c.Root, "你", UiLayout.ResultNameSize, UiArt.TextPrimary, TextAnchor.MiddleCenter));
            UiKit.Place(c.Name.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -30f),
                new Vector2(UiLayout.ResultNameMaxW, 20f));
            c.Name.horizontalOverflow = HorizontalWrapMode.Overflow;
            c.Name.verticalOverflow = VerticalWrapMode.Truncate;
            c.NameSlot = new UiTextSlot(c.Name);

            c.Badge = UiKit.NewText("Badge", c.Root, string.Empty, 10, UiArt.TextAccent, TextAnchor.MiddleRight);
            UiKit.Place(c.Badge.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-8f, -8f), new Vector2(30f, 14f));
            c.BadgeSlot = new UiTextSlot(c.Badge);

            c.Length = UiKit.Bold(UiKit.NewText("Length", c.Root, "16 节", UiLayout.ResultLengthSize,
                UiArt.TextPrimary, TextAnchor.MiddleCenter));
            // 右移 14 给左侧头像让位（见 UiArt.ResultLengthShift）：字号 / 高度 / 对齐都没动。
            UiKit.Place(c.Length.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(UiArt.ResultLengthShift, -52f), new Vector2(170f, 30f));
            c.LengthSlot = new UiTextSlot(c.Length);

            // 「吞 N · 死 M」内联在节数右边（原版 main.js 1147-1148 行把它塞进 .r-len 里，不单独占一行）
            c.Extra = UiKit.NewText("Extra", c.Root, string.Empty, UiLayout.ResultExtraSize,
                UiKit.Alpha(UiArt.TextSecondary, 0.55f), TextAnchor.MiddleLeft);
            UiKit.Place(c.Extra.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, 0.5f), new Vector2(34f, -66f), new Vector2(180f, 16f));
            c.ExtraSlot = new UiTextSlot(c.Extra);
            return c;
        }

        /// <summary>按舞台列距重排 8 格（让每格中心落在蛇柱上）；超出屏幕时收敛到 98%。</summary>
        public void AlignToStage(float laneSpan)
        {
            float step = laneSpan / 7f;
            if (step <= 0.0001f || step * 8f > 0.98f) step = 0.98f / 8f;
            // 不再把列距抬到 0.09：那会让整块牌面变宽、越靠边越偏离蛇柱（1920 下首末格偏约 30px），
            // 短柱的头被钳到牌面上沿后就对不上自己那一格了。0.6 屏宽的列距 ≈ 165 参考像素 / 格，
            // 放得下 160 宽的名字一行。
            LayoutCells(step);
        }

        private void LayoutCells(float step)
        {
            _step = step;
            // 原版 8 格等宽、无间隙（牌宽 = laneSpan × 8/7，格子中心正好落在蛇心）
            float half = step * 0.5f;
            for (int i = 0; i < 8; i++)
            {
                float center = 0.5f + (i - 3.5f) * step;
                RectTransform rt = _cells[i].Root;
                rt.anchorMin = new Vector2(center - half, 0f);
                rt.anchorMax = new Vector2(center + half, 0f);
                rt.pivot = new Vector2(0.5f, 0f);
                rt.sizeDelta = new Vector2(0f, UiLayout.ResultCellH);
                rt.anchoredPosition = new Vector2(0f, UiLayout.ResultCellBottomY);
            }
        }

        /// <summary>显示结算页（result 为 null 时显示「本局结束」兜底）。</summary>
        public void Show(RoundResult result, int playerCount)
        {
            _result = result;
            _playerCount = playerCount >= 2 ? 2 : 1;
            // 新一局结算：积分面板按「本局还没弹过」重新计（上一局关掉 / 没关掉都不影响这一局）
            _demonPanelShown = false;
            // 改版验收日志（底板层级 / 三行文字读数）每局只打一次
            _evidenceLogged = false;
            if (_demonPanel != null) _demonPanel.Hide();
            if (_leave != null) _leave.interactable = true;

            // 大魔王：一行明细 +（晋级时）标题换字。
            // 全部分数都由 Core/DemonScore 算好挂在 result.Demon 上 —— 这里只拼字，绝不重算公式。
            // 双人局（result.DemonOf(1) 非空）：右上角改成**两行**，P1 / P2 各一段「Δ · 段位」。
            DemonRoundScore demon = result != null ? result.Demon : null;
            DemonRoundScore demon2 = result != null ? result.DemonOf(1) : null;
            // 只有"至少一个座位本局真的计了分"才切成两行（= 大魔王局）；普通双人局两个座位都是
            // Scored=false，保持原来那一行「大魔王 · 本局不计分」，不把普通局写成两行「不计分」。
            bool twoSeats = demon2 != null && ((demon != null && demon.Scored) || demon2.Scored);
            if (twoSeats)
            {
                _demon.text = UiTexts.DemonSeatSummary(0, demon);
                _demon2.text = UiTexts.DemonSeatSummary(1, demon2);
                UiKit.SetActive(_demon2, true);
            }
            else
            {
                _demon.text = result == null ? string.Empty : UiTexts.DemonLine(demon);
                _demon2.text = string.Empty;
                UiKit.SetActive(_demon2, false);
            }
            bool promoted = demon != null && demon.Promoted;
            // 段位胶囊：普通 = 强调绿 #7DE07D；晋级 = 更亮的绿（UiArt.TextAccentBright）。
            _demonInk = promoted ? UiArt.TextAccentBright : UiArt.TextAccent;
            _demon.color = UiKit.Alpha(_demonInk, 0.95f);
            LayoutDemonChip();

            int count = result != null && result.Rows != null ? result.Rows.Count : 0;
            for (int i = 0; i < 8; i++)
            {
                Cell c = _cells[i];
                bool show = i < count;
                UiKit.SetActive(c.Root, show);
                if (!show) continue;

                Ranking.Row row = result.Rows[i];
                if (row == null)
                {
                    UiKit.SetActive(c.Root, false);
                    continue;
                }
                bool self = ResultText.IsSelf(row, _playerCount);
                c.RankSlot.SetInt(row.Rank);
                // 8 列都必须有名字：空名字给「?」，长名字截断成「…」，不许整格消失。
                string name = string.IsNullOrEmpty(row.Name) ? UiTexts.ResultNoName : row.Name;
                c.NameSlot.SetText(UiTexts.FitName(name, UiLayout.ResultNameMaxW - 6f, UiLayout.ResultNameSize));
                c.BadgeSlot.SetText(ResultText.ScoreBadge(row, _playerCount));
                c.LengthSlot.SetText(ResultText.ScoreLength(row));
                c.ExtraSlot.SetText(self ? ResultText.ScoreExtra(row) : string.Empty);
                c.Bar.color = UiKit.Hex(row.Color);
                if (c.Self != self)
                {
                    c.Self = self;
                    c.Bg.color = self ? new Color(0.62f, 0.92f, 0.62f, 1f) : Color.white;
                }
                c.Name.color = self ? UiArt.TextAccent : UiArt.TextPrimary;

                // 左侧头像槽位：玩家按设置里选的皮肤、AI 按昵称反查（名字跟皮肤走），取不到用默认经典。
                ApplyAvatar(c, row);
            }

            LogAvatars(result, count);

            // 每次显示都以「完整未定档」开始：_settleInit 复位后 SetSettled(false) 一定真的执行一次。
            // 否则上一局留下的 _settled==false 会让它提前 return —— 标题 / 提示行 / 按钮组停在旧的暗态，
            // 而大魔王那一行刚在 Show() 里被设成亮色（两处状态不同步，用户 2026-11-26 截图里就是这种半旧半新）。
            _settleInit = false;
            // 显示时机再排一次层序（同样一次性，不每帧排序）：面板若被上一局挪过也能回到「最上」。
            EnforceLayerOrder();
            SetSettled(false);
            UiKit.SetActive(_root, true);
            LogPlateEvidence();
        }

        // ------------------------------------------------------------------
        // 改版验收日志（底板层级 / 三行文字读数）—— 只打日志，不碰任何控件
        // ------------------------------------------------------------------

        /// <summary>
        /// 底板的层级 / 矩形证据 + 计分板面板已删的组件树证据（每局结算打三行，控制台搜「[Result] 底板」/
        /// 「[Result] 面板已删」/「[Result] 版式校验」）：
        ///   · sibling 顺序必须是「蛇柱文字层（StageLabel*）… → **底板** → …按钮组（Actions）」，
        ///     即底板盖住蛇柱、又在两颗按钮之下；
        ///   · 屏幕矩形必须是 x 0..1920（与屏幕等宽）、y 840..1080（从 y=840 到页面最底部）；
        ///   · 根节点下**没有** Board 这个节点（不是 SetActive(false)），非文字层子节点名单直接打出来供核对。
        /// </summary>
        private void LogPlateEvidence()
        {
            if (_plate == null || _root == null) return;
            int plateIdx = _plate.transform.GetSiblingIndex();
            Transform actions = _root.Find("Actions");
            int stageFirst = IndexOf(_root, "StageLabel0");
            int stageLast = LastIndexOf(_root, "StageLabel");
            int actionsIdx = actions == null ? -1 : actions.GetSiblingIndex();
            int panelIdx = IndexOf(_root, "DemonPanel");
            Debug.Log("[Result] 底板 sibling=" + plateIdx
                + " 蛇柱文字层=" + stageFirst + ".." + stageLast
                + " 按钮组=" + actionsIdx
                + " 大魔王面板=" + panelIdx
                + " 根子节点=" + _root.childCount
                + " · rect=" + ScreenRectOf(_plate.rectTransform)
                + " · 亮边=" + ScreenRectOf(_plateEdge != null ? _plateEdge.rectTransform : null)
                + " · 层级OK=" + (plateIdx > stageFirst && plateIdx < actionsIdx && actionsIdx < panelIdx ? 1 : 0));
            if (stageFirst < 0) Debug.LogWarning("[Result] 底板证据：找不到 StageLabel0（舞台文字层没建出来）");
            // 计分板面板已删的组件树证据：**根节点下查不到 Board**（旧实现是 1200×560 @360,280 的
            // 圆角半透 9-slice，sibling=0）；不是 SetActive(false) —— 节点压根没建，贴图也没贴。
            // 根子节点数比改版前少 1（70 → 69），非文字层子节点名单里也没有 Board。
            Debug.Log("[Result] 面板已删 Board节点=" + (IndexOf(_root, "Board") < 0 ? "不存在" : "存在")
                + " 根子节点=" + _root.childCount
                + " 非文字层=[" + NonStageChildNames(_root) + "]"
                + " 面板贴图=未建");
            // 左上角那一组（红框：名次徽章 + 统计行）已删的组件树证据（2026-11-27 用户口径）：
            // **连节点都不建**（不是 SetActive(false)）—— 顶部带里查不到 TitleBadge / Title / Stats / Dot；
            // 同时把「不该动」的三件（右上胶囊 / 跳过 / 两颗按钮 / 提示行）的设计坐标一起打出来对照 Δ=0。
            Debug.Log("[Result] 左上角已删 TitleBadge=" + (IndexOf(_top, "TitleBadge") < 0 ? "不存在" : "存在")
                + " Title=" + (IndexOf(_top, "Title") < 0 ? "不存在" : "存在")
                + " Stats=" + (IndexOf(_top, "Stats") < 0 ? "不存在" : "存在")
                + " Dot=" + (IndexOf(_top, "Dot") < 0 ? "不存在" : "存在")
                + " 顶部带子节点=[" + ChildNames(_top) + "]"
                + " · 大魔王胶囊=" + DesignRectOf(_demonChip != null ? _demonChip.rectTransform : null)
                + " 跳过=" + DesignRectOf(_skip != null ? (RectTransform)_skip.transform : null));
            // 版式未动的证据：两颗按钮的设计坐标（sizeDelta + anchoredPosition，与导航聚焦缩放无关）
            // + 提示行的盒 / 中心锚点 / 字号 / 颜色（中心锚点 = 水平居中于 960 的唯一口径）
            Debug.Log("[Result] 版式校验 再来一局=" + DesignRectOf((RectTransform)_again.transform)
                + " 返回主界面=" + DesignRectOf((RectTransform)_leave.transform)
                + " 提示行盒=" + Mathf.RoundToInt(UiArt.ResultHintBoxW) + "×" + Mathf.RoundToInt(UiArt.ResultHintBoxH)
                + " 中心=(" + Mathf.RoundToInt(UiArt.ResultHintCenterX) + "," + Mathf.RoundToInt(UiArt.ResultHintCenterY) + ")"
                + " 字号=" + UiArt.ResultHintFontSize
                + " 颜色=" + ColorHex(UiArt.ResultHintInk)
                + " 跳过可见=" + (IsActive(_skip) ? 1 : 0));
            // 第三轮（2026-11-26）：按钮落在底板上 + 提示行居中 / 字号 / 颜色 —— 像素级读数
            LogPixelEvidence();
        }

        /// <summary>
        /// 像素级验收（控制台搜「[Result] 像素对齐」）：
        ///   1) 两颗按钮整组（872..936）在底板顶边（840）之下，与底板顶留 32px；
        ///   2) 提示行（盒 950..990）在按钮带下方（按钮底 936），不压按钮；
        ///   3) 提示行**包围盒中心 x = 960±2**、字号、颜色（用户 2026-11-26 口径）。
        /// 计分板面板已删，不再有「板底 vs 底板顶」这一项 —— 底板顶边 840 本身就是柱脚线。
        /// 按钮「画在底板上层」由 sibling 顺序保证（底板 → Actions），见 <see cref="LogPlateEvidence"/>。
        /// </summary>
        private void LogPixelEvidence()
        {
            if (_plate == null || _again == null || _leave == null) return;
            // 先给全部四边一个初值：C#5 的确定赋值分析不认「短路 && 里调用的 out」，
            // 提示行走短路分支时会报 CS0165（ht/hb 未赋值）。
            float pl = 0f, pt = 0f, pr = 0f, pb = 0f;
            float al = 0f, at = 0f, ar = 0f, ab = 0f;
            float ll = 0f, lt = 0f, lr = 0f, lb = 0f;
            float hl = 0f, ht = 0f, hr = 0f, hb = 0f;
            bool okPlate = ScreenBoundsOf(_plate.rectTransform, out pl, out pt, out pr, out pb);
            bool okAgain = ScreenBoundsOf((RectTransform)_again.transform, out al, out at, out ar, out ab);
            bool okLeave = ScreenBoundsOf((RectTransform)_leave.transform, out ll, out lt, out lr, out lb);
            bool okHint = _hint != null && ScreenBoundsOf(_hint.rectTransform, out hl, out ht, out hr, out hb);
            if (!okPlate) return;
            float hintCx = (hl + hr) * 0.5f;
            Debug.Log("[Result] 像素对齐 底板=" + Mathf.RoundToInt(pt) + ".." + Mathf.RoundToInt(pb)
                + " · 再来一局=" + (okAgain ? (Mathf.RoundToInt(at) + ".." + Mathf.RoundToInt(ab)) : "-")
                + " 返回主界面=" + (okLeave ? (Mathf.RoundToInt(lt) + ".." + Mathf.RoundToInt(lb)) : "-")
                + " 都在底板顶之下=" + ((okAgain && okLeave && at >= pt && lt >= pt) ? 1 : 0)
                + " 按钮顶离底板顶=" + (okAgain ? Mathf.RoundToInt(at - pt) : -1)
                + " · 提示行=" + (okHint ? (Mathf.RoundToInt(hl) + ".." + Mathf.RoundToInt(hr)
                    + "×" + Mathf.RoundToInt(ht) + ".." + Mathf.RoundToInt(hb)) : "-")
                + " 中心x=" + (okHint ? Mathf.RoundToInt(hintCx).ToString() : "-")
                + "(960±2=" + ((okHint && Mathf.Abs(hintCx - 960f) <= 2f) ? 1 : 0) + ")"
                + " 字号=" + (_hint != null ? _hint.fontSize : 0)
                + " 颜色=" + (_hint != null ? ColorHex(_hint.color) : "-")
                + " 在按钮带下方=" + ((okHint && okAgain && ht >= ab) ? 1 : 0));
        }

        /// <summary>颜色读数（#RRGGBBAA，与 UiShotRig 的 dump.tsv 同一口径）。</summary>
        private static string ColorHex(Color c)
        {
            return "#" + ColorUtility.ToHtmlStringRGBA(c);
        }

        /// <summary>
        /// 一个节点下**直接子节点名**（逗号分隔，null 安全）：用来在组件树里核对「某组节点真的没建」。
        /// </summary>
        private static string ChildNames(RectTransform parent)
        {
            if (parent == null) return "-";
            System.Text.StringBuilder sb = new System.Text.StringBuilder(64);
            for (int i = 0; i < parent.childCount; i++)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(parent.GetChild(i).name);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 根节点下**非 StageLabel** 的直接子节点名（逗号分隔）：用来在组件树里核对
        /// 「计分板面板的 Board 节点已不存在、也没留空占位」（64 个舞台文字节点折叠成 StageLabel×N）。
        /// </summary>
        private static string NonStageChildNames(RectTransform root)
        {
            if (root == null) return "-";
            System.Text.StringBuilder sb = new System.Text.StringBuilder(128);
            int stage = 0;
            int stageFirst = -1;
            int stageLast = -1;
            for (int i = 0; i < root.childCount; i++)
            {
                string n = root.GetChild(i).name;
                if (n.StartsWith("StageLabel", StringComparison.Ordinal))
                {
                    if (stageFirst < 0) stageFirst = i;
                    stageLast = i;
                    stage++;
                    continue;
                }
                if (sb.Length > 0) sb.Append(',');
                sb.Append(n).Append('@').Append(i);
            }
            if (stage > 0)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append("StageLabel×").Append(stage).Append('@').Append(stageFirst).Append("..").Append(stageLast);
            }
            return sb.ToString();
        }

        /// <summary>
        /// RectTransform → 屏幕像素矩形四边（左上原点、y 向下）：左 / 上 / 右 / 下，与
        /// <see cref="ScreenRectOf"/> 同一口径（Canvas 是 Screen Space Overlay，世界坐标就是屏幕像素，只翻一次 y）。
        /// </summary>
        private static bool ScreenBoundsOf(RectTransform rt, out float left, out float top, out float right, out float bottom)
        {
            left = 0f; top = 0f; right = 0f; bottom = 0f;
            if (rt == null) return false;
            Vector3[] corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            float minX = corners[0].x, maxX = corners[0].x;
            float minY = corners[0].y, maxY = corners[0].y;
            for (int i = 1; i < 4; i++)
            {
                if (corners[i].x < minX) minX = corners[i].x;
                if (corners[i].x > maxX) maxX = corners[i].x;
                if (corners[i].y < minY) minY = corners[i].y;
                if (corners[i].y > maxY) maxY = corners[i].y;
            }
            left = minX;
            right = maxX;
            top = Screen.height - maxY;
            bottom = Screen.height - minY;
            return true;
        }

        /// <summary>是否 active（null 安全）。</summary>
        private static bool IsActive(Component c)
        {
            return c != null && c.gameObject.activeInHierarchy;
        }

        /// <summary>
        /// 设计坐标（左上原点、y 向下）读数：<c>x,y,w×h</c>。取 sizeDelta + anchoredPosition，
        /// **不受导航聚焦时 1.025 缩放的影响**（那种缩放会改变 GetWorldCorners，但改不了这几个值）。
        /// </summary>
        private static string DesignRectOf(RectTransform rt)
        {
            if (rt == null) return "-";
            return Mathf.RoundToInt(rt.anchoredPosition.x) + "," + Mathf.RoundToInt(-rt.anchoredPosition.y)
                + "," + Mathf.RoundToInt(rt.sizeDelta.x) + "×" + Mathf.RoundToInt(rt.sizeDelta.y);
        }

        /// <summary>三行文字（名次 / 名称 / 节数）的验收读数，每局结算打一行（控制台搜「[Result] 三行文字」）。</summary>
        private void LogTagEvidence(ResultStage stage)
        {
            if (_evidenceLogged || stage == null || !stage.Done) return;
            _evidenceLogged = true;
            float[] vals = new float[8 * 4];
            stage.CollectHeadTagRows(vals);
            _tagLog.Length = 0;
            _tagLog.Append("[Result] 三行文字验收（列: 柱头顶 / 整块上沿 / 行宽 / 间隙）");
            for (int i = 0; i < 8; i++)
            {
                _tagLog.Append(" | ").Append(i + 1).Append(':');
                if (float.IsNaN(vals[i * 4])) { _tagLog.Append("--"); continue; }
                _tagLog.Append(Mathf.RoundToInt(vals[i * 4])).Append('/')
                    .Append(Mathf.RoundToInt(vals[i * 4 + 1])).Append('/')
                    .Append(Mathf.RoundToInt(vals[i * 4 + 2])).Append('/')
                    .Append(Mathf.RoundToInt(vals[i * 4 + 3]));
            }
            Debug.Log(_tagLog.ToString());
        }

        /// <summary>日志缓冲（每局一次，静态复用）。</summary>
        private static readonly System.Text.StringBuilder _tagLog = new System.Text.StringBuilder(256);

        /// <summary>名字是 "name" 的第一个子节点的 sibling index（找不到 -1）。</summary>
        private static int IndexOf(RectTransform root, string name)
        {
            if (root == null) return -1;
            Transform t = root.Find(name);
            return t == null ? -1 : t.GetSiblingIndex();
        }

        /// <summary>"prefix" 开头的最后一个子节点的 sibling index（池子末尾那条；找不到 -1）。</summary>
        private static int LastIndexOf(RectTransform root, string prefix)
        {
            if (root == null) return -1;
            int last = -1;
            for (int i = 0; i < root.childCount; i++)
            {
                if (root.GetChild(i).name.StartsWith(prefix, StringComparison.Ordinal)) last = i;
            }
            return last;
        }

        /// <summary>
        /// RectTransform → 「屏幕像素矩形」（左上原点、y 向下），与 UiShotRig 的 dump.tsv 同一口径：
        /// Canvas 是 Screen Space Overlay，世界坐标就是屏幕像素（y 自下而上），这里只翻一次 y。
        /// </summary>
        private static string ScreenRectOf(RectTransform rt)
        {
            if (rt == null) return "-";
            Vector3[] corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            float minX = corners[0].x, maxX = corners[0].x;
            float minY = corners[0].y, maxY = corners[0].y;
            for (int i = 1; i < 4; i++)
            {
                if (corners[i].x < minX) minX = corners[i].x;
                if (corners[i].x > maxX) maxX = corners[i].x;
                if (corners[i].y < minY) minY = corners[i].y;
                if (corners[i].y > maxY) maxY = corners[i].y;
            }
            int y0 = Mathf.RoundToInt(Screen.height - maxY);
            return "x=" + Mathf.RoundToInt(minX) + ".." + Mathf.RoundToInt(maxX)
                + " y=" + y0 + ".." + (y0 + Mathf.RoundToInt(maxY - minY));
        }

        // ------------------------------------------------------------------
        // 成绩牌头像（填满 `badge-rank-sm` 自带的那颗空槽位）
        // ------------------------------------------------------------------

        /// <summary>使用结算快照里的角色，不按昵称反查，也不读可能已经切换的玩家设置。</summary>
        private static string SkinIdOfRow(Ranking.Row row)
        {
            return row != null ? row.HeadStyle : null;
        }

        private static Sprite AvatarSpriteOf(string skinId)
        {
            int cell = SkinCatalog.IndexOf(skinId);
            string path = cell >= 0 ? SkinCatalog.AvatarPathAt(cell) : SkinCatalog.DefaultAvatarPath;
            return UiSprites.Get(path, Vector4.zero);
        }

        /// <summary>
        /// 头像贴图只在「这一列换人」时重建一次；素材缺失（sprite == null）时把整块头像节点关掉 ——
        /// 宁可留一圈空槽位，也绝不画一颗纯黑方块（用户报的就是这个）。
        /// </summary>
        private static void ApplyAvatar(Cell c, Ranking.Row row)
        {
            if (c == null || c.Avatar == null) return;
            string skin = SkinIdOfRow(row);
            string key = string.IsNullOrEmpty(skin) ? "(default)" : skin;
            if (c.AvatarKey == key) return;
            c.AvatarKey = key;

            Sprite sprite = AvatarSpriteOf(skin);
            c.Avatar.sprite = sprite;
            UiKit.SetActive(c.Avatar, sprite != null);
        }

        /// <summary>
        /// 日志证据（验收口径）：8 列各自的「昵称:头像 sprite 名」，`&lt;null&gt;` = 素材没加载到
        /// （那种情况头像节点已隐藏，不会留黑底）。每局结算只打一行。
        /// </summary>
        private void LogAvatars(RoundResult result, int count)
        {
            if (result == null || result.Rows == null) return;
            _avatarLog.Length = 0;
            _avatarLog.Append("[Result] 头像槽位 ");
            for (int i = 0; i < 8; i++)
            {
                Cell c = _cells[i];
                if (c == null) continue;
                string sprite = c.Avatar != null && c.Avatar.sprite != null ? c.Avatar.sprite.name : "<null>";
                if (i < count && result.Rows[i] != null)
                {
                    _avatarLog.Append(i + 1).Append('=').Append(result.Rows[i].Name).Append(':').Append(sprite);
                }
                else
                {
                    _avatarLog.Append(i + 1).Append("=--");
                }
                if (i < 7) _avatarLog.Append(" | ");
            }
            Debug.Log(_avatarLog.ToString());
        }

        /// <summary>头像日志缓冲（每局一次，静态复用）。</summary>
        private static readonly System.Text.StringBuilder _avatarLog = new System.Text.StringBuilder(192);

        /// <summary>
        /// 把「大魔王」胶囊摆到文字的右边沿：只改胶囊自己的宽度 / 位置，文字的 RectTransform 一行不动。
        /// 宽 = 文字实际宽 + 左右内边距，右沿离屏幕右沿 194（文字右沿 206，胶囊多包 12px）。
        /// </summary>
        private void LayoutDemonChip()
        {
            if (_demonChip == null || _demon == null) return;
            bool two = _demon2 != null && _demon2.gameObject.activeSelf;
            bool show = !string.IsNullOrEmpty(_demon.text) || (two && !string.IsNullOrEmpty(_demon2.text));
            UiKit.SetActive(_demonChip, show);
            if (!show) return;

            float w = _demon.preferredWidth;
            if (two && _demon2.preferredWidth > w) w = _demon2.preferredWidth;
            if (w < 48f) w = 48f;
            float h = two ? UiArt.DemonChipH2P : UiArt.DemonChipH;
            _demonChip.rectTransform.sizeDelta = new Vector2(w + UiArt.DemonChipPadX * 2f, h);
            _demonChip.rectTransform.anchoredPosition = new Vector2(-194f, 0f);

            // 双人：两行各 22 高、上下分开 ±11（胶囊 52 高，上下各留 4）；单人：还是原来那一行 y=0。
            float lineY = two ? UiArt.DemonChipLineOffsetY : 0f;
            UiKit.Place(_demon.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-206f, lineY), new Vector2(460f, 24f));
            if (_demon2 != null)
            {
                UiKit.Place(_demon2.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                    new Vector2(-206f, -lineY), new Vector2(460f, 24f));
            }
        }

        /// <summary>收起结算页。</summary>
        public void Hide()
        {
            if (_stage != null) _stage.Clear();
            // 面板跟着结算页一起收：重开一局 / 回主界面时不能留一块悬空的弹层
            if (_demonPanel != null) _demonPanel.Hide();
            _demonPanelShown = false;
            UiKit.SetActive(_root, false);
        }

        // ------------------------------------------------------------------
        // 大魔王积分面板（结算页之上的弹出层）
        // ------------------------------------------------------------------

        /// <summary>积分面板是否正开着（UiRoot.Back 用它决定「返回键只关面板」）。</summary>
        public bool DemonPanelOpen
        {
            get { return _demonPanel != null && _demonPanel.Visible; }
        }

        /// <summary>
        /// 演出播完的那一刻（= <see cref="SetSettled"/> 从 false 翻到 true）调一次：
        /// **只有大魔王计分局**才自动弹出积分面板，一局只弹一次；其它局打一行日志说明为什么不弹。
        /// 弹的时候把结算页那两颗按钮设成不可交互 —— 焦点锁在面板里，双保险（暗幕 + 焦点图之外再加一道）。
        /// </summary>
        private void ShowDemonPanelIfNeeded()
        {
            if (_demonPanel == null || _demonPanelShown || _result == null) return;
            DemonRoundScore score = _result.Demon;
            bool pop = score != null && score.Scored;
            if (!pop)
            {
                _demonPanelShown = true;
                if (score == null)
                {
                    Debug.Log("[Result] 大魔王积分面板：本局没有大魔王明细 → 不弹出（普通 / 双人局不进结算明细）");
                }
                else
                {
                    Debug.Log("[Result] 大魔王积分面板：本局不计分（"
                        + (score.TimeShort ? "时长不足" : "模式不符 / 双人同屏")
                        + "）→ 不弹出 · " + UiTexts.DemonLine(score));
                }
                return;
            }

            _demonPanelShown = true;
            if (_again != null) _again.interactable = false;
            if (_leave != null) _leave.interactable = false;
            _demonPanel.Show(_result);
        }

        /// <summary>
        /// 关闭积分面板（确定 / 返回键 / 结算页隐藏都走这里）：面板收起 → 焦点交回「再来一局」→
        /// 恢复结算页两颗按钮的可交互状态。**只关面板，不退出结算页。**
        /// </summary>
        public void CloseDemonPanel()
        {
            if (_demonPanel == null || !_demonPanel.Visible) return;
            _demonPanel.Hide();
            if (_again != null) _again.interactable = UiRules.CanRestart(_settled);
            if (_leave != null) _leave.interactable = true;
            Debug.Log("[Result] 大魔王积分面板：关闭 → 回到结算页（焦点=再来一局 · 本局不再弹）");
        }

        /// <summary>把舞台这一帧的文字标签刷到 UGUI 上（名次牌 / 刻度数字 /「突破屏幕！」）。</summary>
        public void ApplyStage(ResultStage stage)
        {
            if (_stage == null) return;
            if (stage == null || !stage.Active)
            {
                _stage.Clear();
                return;
            }
            PushStageBottomBand(stage);
            stage.CollectLabels(_labels);
            _stage.Apply(_labels);
            // 演出定格后打一行「三行文字」验收读数（柱头顶 / 整块上沿 / 行宽 / 间隙）
            LogTagEvidence(stage);
        }

        /// <summary>
        /// 把「柱脚线」换算成舞台的逻辑像素推给舞台：结算页要把短柱的蛇头钳到这条线上方。
        /// **这条线 = 底部底板顶边（y=840 = 蛇柱柱脚线）**：计分板面板（原来的板底也是 840）已按用户口径
        /// 整块删除，底板顶边接过同一条线 —— 短柱的头依旧只能被钳到线上面，不会落到板下面去。
        /// 高度必须用画布真实尺寸算（CanvasScaler 用 MatchWidthOrHeight，非 16:9 时 840 参考像素
        /// 不等于 840 舞台像素），不能写死；底板是「贴屏幕底边 + 固定高」，它的 rect.height 就是它盖住的画布高度。
        /// </summary>
        private void PushStageBottomBand(ResultStage stage)
        {
            if (stage == null || _plate == null || _root == null) return;
            float rootH = _root.rect.height;
            if (rootH < 1f) return;
            // 底板（PlaceBottomStretch：贴屏幕底边、高 ResultPlateH=240）盖住的画布高度 = 它自己的 rect.height。
            // 1920×1080 下与旧口径「画布高 − 板底 840」同为 240（舞台像素同为 240，柱子位置 Δ=0）。
            float bandH = _plate.rectTransform.rect.height;
            if (bandH < 1f) bandH = 0f;
            stage.SetBottomBandPx(bandH * stage.ViewHeight / rootH);
        }

        /// <summary>
        /// 演出是否走完：没走完时「再来一局」禁用并写「蛇还在长…」、跳过按钮可见、标题淡出、
        /// 成绩牌压暗（原版 stage-growing 的同一套表现）；走完后反过来。
        /// **「演出播完」就是这里 false → true 的那一次翻转**（UiRoot.TickResultStage 每帧按
        /// <c>ResultStage.Done</c> 推过来，Done 由 0.45s 入场 + 4.6s 生长跑完那一刻置位），
        /// 大魔王积分面板的自动弹出就挂在这个点上（见 <see cref="ShowDemonPanelIfNeeded"/>）。
        /// </summary>
        public void SetSettled(bool settled)
        {
            if (_settleInit && _settled == settled) return;
            _settleInit = true;
            _settled = settled;

            UiKit.SetActive(_skip, UiRules.ShowSkip(settled));
            if (_again != null)
            {
                _again.interactable = UiRules.CanRestart(settled);
                if (_againLabel != null) _againLabel.text = ResultText.NextRoundLabel(settled);
            }
            // 大魔王那一行跟生长演出同步淡出（生长期间不抢镜）；胶囊底跟字一起淡出。
            // 左上角那组（TitleBadge / Title / Stats / Dot）已按用户口径整组删除 —— 这里不再有它们的淡出。
            if (_demon != null) _demon.color = UiKit.Alpha(_demonInk, settled ? 0.95f : 0f);
            if (_demon2 != null) _demon2.color = UiKit.Alpha(_demonInk, settled ? 0.95f : 0f);
            if (_demonChip != null) _demonChip.color = UiKit.Alpha(Color.white, settled ? 1f : 0f);
            if (_cellsGroup != null) _cellsGroup.alpha = settled ? 1f : 0.42f;
            // 底部操作组（两颗按钮 + 提示行）**始终满不透明**：它们是压在底板上层的那一层（层序见 EnforceLayerOrder）。
            // 生长演出期间若按 Web 的 .result-actions 写法给 0.6，底板 α0.85 就会从半透明的按钮背后透上来，整块看着
            // 像「被一层暗色蒙住」（用户 2026-11-26 红框口径：红框内容必须在底板上层、正常亮度）。
            // 「再来一局」暂时不可点仍由 interactable=false（灰态）+ 文案「蛇还在长…」表达，不靠整组透明。
            if (_actionsGroup != null) _actionsGroup.alpha = 1f;
            if (_hint != null) _hint.color = UiArt.ResultHintInk;
            for (int i = 0; i < 8; i++)
            {
                if (_cells[i] == null || _cells[i].Length == null) continue;
                // 生长中各条蛇头顶已经标着「实时节数」，底部牌先只留名次与名字
                _cells[i].Length.color = UiKit.Alpha(UiArt.TextPrimary, settled ? 1f : 0f);
            }

            // 演出播完 → 大魔王局在这一刻自动弹出「大魔王积分」面板（其它局只打一行日志）。
            if (settled) ShowDemonPanelIfNeeded();
        }

        /// <summary>当前的成绩牌列距（诊断 / 断言用）。</summary>
        public float Step
        {
            get { return _step; }
        }

        /// <summary>是否有结果。</summary>
        public bool HasResult
        {
            get { return _result != null; }
        }

        /// <summary>演出是否已结束。</summary>
        public bool Settled
        {
            get { return _settled; }
        }

        /// <summary>当前可见的舞台文字标签数（诊断用）。</summary>
        public int StageLabelCount
        {
            get { return _stage == null ? 0 : _stage.VisibleCount; }
        }
    }
}
