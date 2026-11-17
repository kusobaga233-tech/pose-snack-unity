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
    ///   · 中间整块透明：舞台（地平线 / 刻度 / 8 条蛇）由 Mesh 画在相机里，本页只叠字。
    /// </summary>
    public sealed class ResultScreen
    {
        private sealed class Cell
        {
            public RectTransform Root;
            public Image Bg;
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
        private RectTransform _cellsRoot;
        private CanvasGroup _cellsGroup;
        private CanvasGroup _actionsGroup;
        private Text _title;
        private Text _stats;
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

        /// <summary>建结算页（文字层 + 上下两条带 + 8 列成绩牌；nav = 遥控器导航层）。</summary>
        public void Build(RectTransform parent, UiNav nav)
        {
            _root = UiKit.NewRect("Result", parent);
            UiKit.Stretch(_root);

            // 舞台文字层（蛇头名次牌 / 刻度数字 /「突破屏幕！」）：
            // 先建 → 渲染在上下两条带之下，与原版「字在 DOM 遮罩下面」的层次一致。
            _stage = new ResultStageOverlay();
            _stage.Build(_root);

            BuildTop(nav);
            BuildBottom(nav);

            SetSettled(false);
            if (nav != null) nav.Commit(UiScreenId.Result);
            Hide();
        }

        /// <summary>顶部窄标题带：66px，标题 + 成绩 + 跳过（style.css 1200-1241 行）。</summary>
        private void BuildTop(UiNav nav)
        {
            _top = UiKit.NewRect("Top", _root);
            UiKit.PlaceTopStretch(_top, 0f, UiLayout.ResultTopH);

            // 原版是「深色 → 44px 处 46% → 66px 全透明」的渐变；用两段实色近似（省一层渐变贴图）
            Image topBgHi = UiKit.NewImage("TopBgHi", _top, null, new Color(0.024f, 0.008f, 0.063f, 0.90f));
            UiKit.PlaceTopStretch(topBgHi.rectTransform, 0f, 44f);
            Image topBgLo = UiKit.NewImage("TopBgLo", _top, null, new Color(0.024f, 0.008f, 0.063f, 0.42f));
            UiKit.PlaceTopStretch(topBgLo.rectTransform, -44f, 22f);

            Image dot = UiKit.NewImage("Dot", _top, UiKit.RoundSprite(4), UiKit.Lime);
            UiKit.Place(dot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(22f, 0f), new Vector2(16f, 16f));

            _title = UiKit.NewText("Title", _top, UiTexts.ResultFallback, UiLayout.ResultTitleSize, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(_title.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(46f, 0f), new Vector2(400f, 46f));
            UiKit.Bold(_title);
            UiKit.AddShadow(_title, new Color(0.05f, 0.09f, 0.13f, 0.72f), 2f);

            _stats = UiKit.NewText("Stats", _top, string.Empty, UiLayout.ResultStatsSize,
                new Color(0.77f, 0.88f, 0.95f, 0.88f), TextAnchor.MiddleLeft);
            UiKit.Place(_stats.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(470f, 0f), new Vector2(900f, 26f));
            UiKit.Bold(_stats);

            _skip = UiKit.NewButton("Skip", _top, UiTexts.SkipStage, 14, new Color(0.031f, 0.078f, 0.141f, 0.92f), UiKit.Cyan);
            UiKit.Place((RectTransform)_skip.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-20f, 0f), new Vector2(176f, 38f));
            _skip.onClick.AddListener(delegate { if (SkipRequested != null) SkipRequested(); });
            if (nav != null) nav.BindButton(UiScreenId.Result, UiNavSpec.ResultSkip, _skip);
        }

        /// <summary>底部成绩牌：8 列等宽（总宽 68.57%）+ 操作区（style.css 1243-1319 行）。</summary>
        private void BuildBottom(UiNav nav)
        {
            _bottom = UiKit.NewRect("Bottom", _root);
            UiKit.PlaceBottomStretch(_bottom, 0f, UiLayout.ResultBottomH);

            // 原版：0 → 12px 处 95% → 99% 的渐变；这里用「上 14px 半透明 + 下面实底」两段近似
            Image bottomBg = UiKit.NewImage("BottomBg", _bottom, null, new Color(0.016f, 0.035f, 0.055f, 0.96f));
            UiKit.Stretch(bottomBg.rectTransform, 0f, 14f, 0f, 0f);
            Image bottomFade = UiKit.NewImage("BottomFade", _bottom, null, new Color(0.020f, 0.008f, 0.051f, 0.55f));
            UiKit.PlaceTopStretch(bottomFade.rectTransform, 0f, 14f);

            _cellsRoot = UiKit.NewRect("Cells", _bottom);
            UiKit.Stretch(_cellsRoot);
            _cellsGroup = _cellsRoot.gameObject.AddComponent<CanvasGroup>();
            _cellsGroup.interactable = false;
            _cellsGroup.blocksRaycasts = false;

            for (int i = 0; i < 8; i++) _cells[i] = BuildCell(_cellsRoot, i);
            LayoutCells(UiLayout.DefaultLaneSpan / 7f);

            RectTransform actions = UiKit.NewRect("Actions", _bottom);
            UiKit.PlaceBottomStretch(actions, 0f, 74f);
            _actionsGroup = actions.gameObject.AddComponent<CanvasGroup>();

            _again = UiKit.NewButton("Again", actions, UiTexts.NextRound, 22, UiKit.Lime, UiKit.LimeInk);
            // 「再来一局 + 返回主界面」两个按钮同字号 / 同尺寸（252×54），作为一组水平居中：
            // 组宽 2×252 + 24 间距 = 528 → 两个中心各偏 ±138（原版 .result-actions 是 flex 居中）。
            UiKit.Place((RectTransform)_again.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(-138f, 0f), new Vector2(252f, 54f));
            _againLabel = _again.GetComponentInChildren<Text>();
            if (_againLabel != null) UiKit.Stretch(_againLabel.rectTransform, 48f, 0f, 12f, 0f);
            RectTransform cap = UiKit.NewKeycap("OK", _again.transform, 30f);
            UiKit.Place(cap, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(UiKit.KeycapWidth("OK"), 30f));
            _again.onClick.AddListener(delegate { if (RestartRequested != null) RestartRequested(); });
            if (nav != null) nav.BindButton(UiScreenId.Result, UiNavSpec.ResultAgain, _again);

            // 「返回主界面」：结算后换人数 / 换角色不必重启进程（TODO_UNFINISHED B5）。
            // 字号与尺寸跟「再来一局」一致；底色沿用暂停层"危险操作"的暗红，一眼看出它会结束本局。
            // 演出没走完时它照样可点（与「再来一局」不同：离开不需要等蛇长满）。
            _leave = UiKit.NewButton("Leave", actions, UiTexts.ResultLeave, 22,
                new Color(0.145f, 0.055f, 0.085f, 0.96f), new Color(1f, 0.80f, 0.85f, 1f));
            UiKit.Place((RectTransform)_leave.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(138f, 0f), new Vector2(252f, 54f));
            _leave.onClick.AddListener(delegate { if (LeaveRequested != null) LeaveRequested(); });
            BindLeaveNav(nav, _leave);

            // 提示行挪到按钮组右侧：两个按钮把原来「按钮 + 提示」的宽度吃掉了，
            // 留在原位会压住「返回主界面」。组右边缘 = +264，这里从 +276 起。
            _hint = UiKit.NewText("Hint", actions, UiTexts.ResultHint, 15, new Color(0.75f, 0.86f, 0.93f, 0.85f), TextAnchor.MiddleLeft);
            UiKit.Place(_hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 0f), new Vector2(276f, 12f), new Vector2(320f, 30f));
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
            c.Bg = UiKit.NewImage("Bg", c.Root, UiKit.WhiteSprite(), new Color(1f, 1f, 1f, 0.03f));
            UiKit.Stretch(c.Bg.rectTransform);
            c.Bar = UiKit.NewLine("Bar", c.Root, Color.white);
            UiKit.PlaceTopStretch(c.Bar.rectTransform, 0f, UiLayout.ResultBarH);

            // 列与列之间的 1px 分隔线（原版 border-right: 1px solid rgba(255,255,255,0.06)）
            c.Sep = UiKit.NewImage("Sep", c.Root, UiKit.WhiteSprite(), new Color(1f, 1f, 1f, 0.06f));
            c.Sep.rectTransform.anchorMin = new Vector2(1f, 0f);
            c.Sep.rectTransform.anchorMax = new Vector2(1f, 1f);
            c.Sep.rectTransform.pivot = new Vector2(1f, 0.5f);
            c.Sep.rectTransform.sizeDelta = new Vector2(1f, 0f);
            c.Sep.rectTransform.anchoredPosition = Vector2.zero;

            c.Rank = UiKit.Bold(UiKit.NewText("Rank", c.Root, "1", UiLayout.ResultRankSize, UiKit.Gold, TextAnchor.MiddleCenter));
            UiKit.Place(c.Rank.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -6f), new Vector2(120f, 24f));
            c.RankSlot = new UiTextSlot(c.Rank);

            // 名字一行：字号 15 但必须加粗（Web 的 .r-name 是 700；之前漏了 Bold，电视上细得几乎看不见），
            // 宽度按 UiLayout.ResultNameMaxW，超长名字由 UiTexts.FitName 截断，绝不溢出到隔壁格。
            c.Name = UiKit.Bold(UiKit.NewText("Name", c.Root, "你", UiLayout.ResultNameSize, UiKit.TextMain, TextAnchor.MiddleCenter));
            UiKit.Place(c.Name.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -30f),
                new Vector2(UiLayout.ResultNameMaxW, 20f));
            c.Name.horizontalOverflow = HorizontalWrapMode.Overflow;
            c.Name.verticalOverflow = VerticalWrapMode.Truncate;
            c.NameSlot = new UiTextSlot(c.Name);

            c.Badge = UiKit.NewText("Badge", c.Root, string.Empty, 10, UiKit.Lime, TextAnchor.MiddleRight);
            UiKit.Place(c.Badge.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-8f, -8f), new Vector2(30f, 14f));
            c.BadgeSlot = new UiTextSlot(c.Badge);

            c.Length = UiKit.Bold(UiKit.NewText("Length", c.Root, "16 节", UiLayout.ResultLengthSize,
                new Color(0.95f, 0.98f, 1f, 1f), TextAnchor.MiddleCenter));
            UiKit.Place(c.Length.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -52f), new Vector2(170f, 30f));
            c.LengthSlot = new UiTextSlot(c.Length);

            // 「吞 N · 死 M」内联在节数右边（原版 main.js 1147-1148 行把它塞进 .r-len 里，不单独占一行）
            c.Extra = UiKit.NewText("Extra", c.Root, string.Empty, UiLayout.ResultExtraSize,
                new Color(0.74f, 0.86f, 0.92f, 0.5f), TextAnchor.MiddleLeft);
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
            _title.text = ResultText.Title(result);
            _stats.text = ResultText.Stats(result, _playerCount);

            // 原版标题与成绩是同一行（.result-headline 是 flex 横排）：成绩贴着标题右边缘
            float titleW = _title.preferredWidth;
            if (titleW < 60f) titleW = 60f;
            _title.rectTransform.sizeDelta = new Vector2(titleW + 8f, 46f);
            float statsX = 46f + titleW + 16f;
            UiKit.Place(_stats.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(statsX, 0f), new Vector2(Mathf.Max(120f, 1200f - statsX), 26f));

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
                    c.Bg.color = self ? new Color(0.71f, 1f, 0.34f, 0.15f) : new Color(1f, 1f, 1f, 0.03f);
                }
                c.Name.color = self ? UiKit.Lime : UiKit.TextMain;
            }

            SetSettled(false);
            UiKit.SetActive(_root, true);
        }

        /// <summary>收起结算页。</summary>
        public void Hide()
        {
            if (_stage != null) _stage.Clear();
            UiKit.SetActive(_root, false);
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
        }

        /// <summary>
        /// 把底部成绩牌的真实高度换算成舞台的逻辑像素推给舞台：结算页要把短柱的蛇头钳到牌面上沿，
        /// 这个高度必须用画布真实尺寸算（CanvasScaler 用 MatchWidthOrHeight，非 16:9 时 176 参考像素
        /// 不等于 176 舞台像素），不能写死。
        /// </summary>
        private void PushStageBottomBand(ResultStage stage)
        {
            if (stage == null || _bottom == null || _root == null) return;
            float rootH = _root.rect.height;
            if (rootH < 1f) return;
            float bandH = _bottom.rect.height;
            if (bandH < 1f) bandH = UiLayout.ResultBottomH;
            stage.SetBottomBandPx(bandH * stage.ViewHeight / rootH);
        }

        /// <summary>
        /// 演出是否走完：没走完时「再来一局」禁用并写「蛇还在长…」、跳过按钮可见、标题淡出、
        /// 成绩牌压暗（原版 stage-growing 的同一套表现）；走完后反过来。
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
            if (_title != null) _title.color = new Color(0.96f, 0.99f, 1f, settled ? 1f : 0f);
            if (_stats != null) _stats.color = new Color(0.77f, 0.88f, 0.95f, settled ? 0.88f : 0f);
            if (_cellsGroup != null) _cellsGroup.alpha = settled ? 1f : 0.42f;
            if (_actionsGroup != null) _actionsGroup.alpha = settled ? 1f : 0.6f;
            if (_hint != null) _hint.color = new Color(0.75f, 0.86f, 0.93f, settled ? 0.85f : 0.3f);
            for (int i = 0; i < 8; i++)
            {
                if (_cells[i] == null || _cells[i].Length == null) continue;
                // 生长中各条蛇头顶已经标着「实时节数」，底部牌先只留名次与名字
                _cells[i].Length.color = new Color(0.95f, 0.98f, 1f, settled ? 1f : 0f);
            }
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
