using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PoseSnake.Core;

namespace PoseSnake.UI
{
    /// <summary>
    /// 「大魔王积分」面板 —— **结算页之上的弹出层**（不是独立全屏、不新增 <see cref="UiScreenId"/>）。
    /// 玩法职责（用户 2026-11-26 口径）：
    ///   · **什么时候弹**：只在大魔王**计分局**、且结算页的计分板演出播完之后自动弹出
    ///     （触发点是 <see cref="ResultScreen.SetSettled"/> 收到「演出结束」的那一次状态翻转，
    ///     同一时刻也会把「跳过演出」收起来、把「再来一局」点亮 —— 见 ResultScreen.ShowDemonPanelIfNeeded）；
    ///   · **层级**：整块挂在结算页根节点的最后一条兄弟（= 结算 UI 最上层），下面垫一层 alpha 0.55 的暗幕，
    ///     背景的结算页仍看得见但被压暗；暗幕 raycastTarget = true，鼠标点不到后面的按钮；
    ///   · **焦点**：面板打开期间焦点锁在这一颗「确定」上（导航图里它的四条边都是显式边界，
    ///     见 UiNavSpec.BuildResult 的 <see cref="UiNavSpec.ResultDemonOk"/>）；关闭时把 UGUI 选中项
    ///     交回「再来一局」（<see cref="BindReturnFocus"/>）；
    ///   · **内容**（全部来自 Core 算好的 <see cref="DemonRoundScore"/>，本类只拼字 / 摆进度，绝不重算公式）：
    ///     段位徽章（程序化圆 + 段位名，占位待美术替换）· `赤链蛇 1271` · 进度条 `1271 / 1500`
    ///     · `本局 +37` · `连胜 3 · 已打 47 局` · 底部「确定」。
    ///   · **满级（烛龙 18000+）**：面板换成 760×620（屏幕居中），多出一行「星级」与一行满级提示 ——
    ///     星级 = clamp(floor((分数 − 18000) / 1000), 0, 50)，**每 5 星压成 1 个高级形象（白金大星 40 + 光晕）**、
    ///     余数用金色小星 24；进度条改成「距下一颗星 400 / 1000」（封顶写 `已满星 50 / 50`）。
    ///   · **进度条程序动画**（用户 2026-11-26「显示时进度条要有涨的过程」）：纯程序动画、零美术资源，
    ///     时钟 = <c>Time.unscaledDeltaTime</c>（暂停 / 演出时照常涨）。非满级 0.80s ease-out 从旧位置涨到新位置、
    ///     数字同步滚动；晋级 = 0.50s 涨满 → 0.20s 换段淡入（徽章环 1.0→1.25→1.0，0.30s）→ 0.50s 新段内涨（共 1.20s）；
    ///     满级 = 星条 0.60s / 数字 0.80s / 新星每 0.06s 一颗弹出。动画期间焦点仍锁「确定」，
    ///     按确定 / 返回立刻跳到终值再关（<see cref="Hide"/> 先 <see cref="FinishAnimation"/>）。
    /// **2026-11-27 换新皮**（用户口径「最后两个旧皮界面」，与其它屏统一；尺寸一个像素都没动）：
    ///   · 面板底 = `panel-main` 新卡（border 44，**不留顶部亮线** —— 旧皮那条绿顶线是图集里换卡前的旧 rect，
    ///     见 <see cref="UiSprites.StandaloneOnly"/>；本类也没有另建任何线条节点）；
    ///   · 段位徽章：内盘 #101B2B，外环 = 段位色（6 色不变），段位名 44 Bold —— 全部沿用现有程序化绘制，**没引入新美术**；
    ///   · 进度条：轨道 #172E42 / 圆角 4 / 高 18，填充 = 段位色（满级 #FFD93D）；
    ///   · 星级行（大星 Ø40 + 柔光 Ø56 / 小星 Ø24）与两套版式尺寸保持：1P 760×560
    ///     （2P 左右版 1360×480，见 <see cref="UiArt.DemonPanelBox2P"/>）。
    /// 不做：不碰世界 / 不写存档 / 不自己判计分条件（Scored / Promoted / FloorApplied 全读 Core 的结论）。
    /// </summary>
    public sealed class DemonPanel
    {
        /// <summary>面板上的数据快照（从 <see cref="RoundResult.Demon"/> 取，缺字段一律兜底）。</summary>
        private struct Data
        {
            /// <summary>当前段位号（0..5）。</summary>
            public int Tier;

            /// <summary>当前分数。</summary>
            public int Points;

            /// <summary>本局实际生效的分数变化（保底夹住时是 0）。</summary>
            public int Delta;

            /// <summary>本局是否计分。</summary>
            public bool Scored;

            /// <summary>本局是否晋级。</summary>
            public bool Promoted;

            /// <summary>连胜。</summary>
            public int Streak;

            /// <summary>已打局数。</summary>
            public int Games;

            /// <summary>是否满级（烛龙 = 最高段，没有下一段：进度条改成「距下一颗星」）。</summary>
            public bool Full;

            /// <summary>星数（0~50；只在满级时有意义，由分数派生，见 <see cref="DemonScore.Stars"/>）。</summary>
            public int Stars;
        }

        /// <summary>高级形象槽位数 10（50 星全压成大星 = 10 个）。</summary>
        private const int GrandStarSlots = 10;

        /// <summary>小星槽位数 4（余数最多 4 颗：49 星 = 9 大 + 4 小）。</summary>
        private const int SmallStarSlots = 4;

        /// <summary>
        /// 双人一列结算的读数快照。
        /// 每列 = 座位与角色名、成绩明细、段位进度条及读数。
        /// </summary>
        private struct SeatData
        {
            /// <summary>该座位本局有没有大魔王明细（单人局玩家2 = false，整列不出现）。</summary>
            public bool Valid;
            /// <summary>本局是否计分（不计分也照样列出来，写「本局不计分」）。</summary>
            public bool Scored;
            /// <summary>结算后的段位号（0..5）。</summary>
            public int Tier;
            /// <summary>结算后的分数。</summary>
            public int Points;
            /// <summary>显示名（角色昵称 / 「游客」）。</summary>
            public string Name;
        }

        /// <summary>子节点居中锚点（星体 / 光晕都按行中心摆）。</summary>
        private static readonly Vector2 Center = new Vector2(0.5f, 0.5f);

        private RectTransform _root;
        private Image _scrim;
        private Image _panel;
        private Image _badgeGlow;
        private Image _badgeRing;
        private Image _badgeDisc;
        private Text _badgeName;
        private Text _title;
        private Text _backHint;
        private Text _promote;
        private Text _tierLine;
        private RectTransform _progressFill;
        private Image _progressTrack;
        private Text _progressLabel;
        private RectTransform _starRow;
        private Image[] _grandStars;
        private Image[] _grandGlows;
        private Image[] _smallStars;
        private Text _fullHint;
        private Text _thisRound;
        private Text _streak;
        private Button _ok;
        private bool _visible;

        // ---- 双人左右列（用户 2026-11-26）：共用面板与操作，每座独立读数 ------
        /// <summary>本次显示是否为「双人左右列」版式（= <see cref="RoundResult.DemonBySeat"/> 里玩家2 那份存在）。</summary>
        private bool _twoColumns;
        /// <summary>两个座位的读数快照（下标 = 座位号）。</summary>
        private readonly SeatData[] _seats = new SeatData[IdentityService.MaxSeats];
        /// <summary>两个座位的原始明细（拼字用；本类不重算公式）。</summary>
        private readonly DemonRoundScore[] _seatScores = new DemonRoundScore[IdentityService.MaxSeats];
        private Text[] _seatNames;
        private Text[] _seatDetails;
        /// <summary>每个座位的段位内进度条（填充 + 底槽 + 填充图）。</summary>
        private RectTransform[] _seatFills;
        private Image[] _seatTracks;
        private Image[] _seatFillImages;
        /// <summary>每个座位的进度读数（<c>530 / 1500</c>）。</summary>
        private Text[] _seatLabels;

        // ---- 进度条程序动画（用户 2026-11-26：大魔王模式显示时积分进度条要有「涨」的过程） ----
        private Data _data;                  // 本局终值快照（动画目标）
        private int _fromTier;               // 旧段位（Core 的 TierBefore；缺省 = 终值段位）
        private int _fromPoints;             // 旧分数（Core 的 PointsBefore）
        private int _fromStars;              // 旧星数（由旧分数派生，满级才有意义）
        private bool _animating;             // 动画是否在播（播完 / 被打断都归 false）
        private bool _animPromote;           // 本次是晋级三段式
        private bool _animFull;              // 本次是满级（星条 + 逐颗弹出）
        private bool _animSwitched;          // 晋级：段位名 / 徽章已切到新段
        private int _starNewSlots;           // 本局新拿到的渲染槽位数（决定逐颗弹出的总时长）
        private float _animT;                // 已播时长（unscaled）
        private float _animTotal;            // 总时长（日志里的 0.80s / 1.20s / 0.60s）
        private float _animGrowAt;           // 晋级：C 段（新段内增长）的起点
        private int _shownPoints;            // 当前读数里的分数（诊断 / 取证）
        private float _shownFill;            // 当前条宽 0..1（诊断 / 取证）
        private readonly float[] _starScale = new float[GrandStarSlots + SmallStarSlots];
        private readonly float[] _starPopStart = new float[GrandStarSlots + SmallStarSlots];
        private DemonPanelTicker _ticker;

        /// <summary>关闭后要把 UGUI 焦点交回去的控件（结算页的「再来一局」，由 ResultScreen 注入）。</summary>
        private Selectable _returnFocus;

        /// <summary>面板是否显示中（ResultScreen / UiRoot.Back 用它决定「返回键只关面板」）。</summary>
        public bool Visible
        {
            get { return _visible; }
        }

        /// <summary>面板里唯一的按钮（确定 / 关闭）；ResultScreen 用它注册导航、并把关闭动作接出去。</summary>
        public Button OkButton
        {
            get { return _ok; }
        }

        /// <summary>根节点（铺满屏幕；面板与暗幕都在它下面）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>诊断 / 取证：当前读数里的分数（动画中途 = 滚动中的整数；不在播 = 终值）。</summary>
        public int ShownPoints
        {
            get { return _shownPoints; }
        }

        /// <summary>诊断 / 取证：当前进度条填充 0~1（动画中途 = 中间值）。</summary>
        public float ShownFill
        {
            get { return _shownFill; }
        }

        /// <summary>诊断 / 取证：动画已播时长（秒）；不在播时 = 本次动画总时长。</summary>
        public float AnimElapsedSec
        {
            get { return _animating ? _animT : _animTotal; }
        }

        /// <summary>诊断 / 取证：本次动画总时长（秒；0 = 没有动画）。</summary>
        public float AnimTotalSec
        {
            get { return _animTotal; }
        }

        /// <summary>诊断 / 取证：动画是否正在播。</summary>
        public bool Animating
        {
            get { return _animating; }
        }

        /// <summary>
        /// 建面板（父节点 = 结算页根；**最后一条兄弟 = 最上层**）。
        /// nav 非空时把唯一按钮注册成结算屏的可选节点 <see cref="UiNavSpec.ResultDemonOk"/>。
        /// </summary>
        public void Build(RectTransform parent, UiNav nav, Selectable returnFocus)
        {
            _returnFocus = returnFocus;

            _root = UiKit.NewRect("DemonPanel", parent);
            UiKit.Stretch(_root);

            // 暗幕：暂停页那一套深色（alpha 0.55），raycastTarget 吃掉鼠标点击 —— 弹层是模态的
            _scrim = UiKit.NewImage("Scrim", _root, null, new Color(0.008f, 0.02f, 0.035f, UiArt.DemonScrimAlpha));
            UiKit.Stretch(_scrim.rectTransform);
            _scrim.raycastTarget = true;

            // 面板底：panel-main 新卡九宫格（border 44；与结算底排 / 说明浮层同一张皮）。
            // **不留顶部亮线**：新卡只有四周 2px 外沿，本类没有另建线条节点；旧皮那条绿顶线来自图集里
            // 换卡前的旧 rect（UiSprites.StandaloneOnly 已让这张图固定走单图）。
            _panel = UiKit.NewImage("Panel", _root, UiSprites.PanelMain, Color.white);
            UiKit.NineSlice(_panel, UiSprites.PanelMain, new Vector4(UiArt.DemonPanelBorder, UiArt.DemonPanelBorder,
                UiArt.DemonPanelBorder, UiArt.DemonPanelBorder));
            UiArt.PlaceScreen(_panel.rectTransform, UiArt.DemonPanelBox);
            _panel.raycastTarget = true;

            // 标题 + 右上角「返回键关闭」
            _title = UiKit.NewText("Title", _root, UiTexts.DemonPanelTitle, 30, UiArt.TextPrimary, TextAnchor.MiddleLeft);
            UiKit.Bold(_title);
            UiKit.AddShadow(_title, new Color(0f, 0f, 0f, 0.72f), 2f);
            UiArt.PlaceScreen(_title.rectTransform, UiArt.DemonPanelTitleBox);

            _backHint = UiKit.NewText("BackHint", _root, UiTexts.DemonPanelBackHint, 16,
                UiKit.Alpha(UiArt.TextSecondary, 0.9f), TextAnchor.MiddleRight);
            UiArt.PlaceScreen(_backHint.rectTransform, UiArt.DemonPanelBackHintBox);

            BuildBadge();

            // 晋级提示（仅晋级时可见；普通 / 满段时整行隐藏，不占读数的视觉位置）
            _promote = UiKit.NewText("Promote", _root, string.Empty, 20, UiArt.TextAccentBright, TextAnchor.MiddleCenter);
            UiKit.Bold(_promote);
            UiArt.PlaceScreen(_promote.rectTransform, UiArt.DemonPromoteBox);
            UiKit.SetActive(_promote, false);

            // 当前段位名 + 分数（荧纹 1271）
            _tierLine = UiKit.NewText("TierLine", _root, string.Empty, 34, UiArt.TextPrimary, TextAnchor.MiddleCenter);
            UiKit.Bold(_tierLine);
            UiKit.AddShadow(_tierLine, new Color(0f, 0f, 0f, 0.66f), 2f);
            UiArt.PlaceScreen(_tierLine.rectTransform, UiArt.DemonTierLineBox);

            // 到下一段位的进度条 + 读数（1271 / 1500；满级「烛龙」写成「距下一颗星 400 / 1000」）
            // 轨道 #172E42（圆角 4 = NewProgress 的 RoundSprite(4)，高 18 = UiArt.DemonProgressBox）；
            // 填充颜色由 SetProgressInk 按段位写（满级 #FFD93D）。
            _progressFill = UiKit.NewProgress("Progress", _root,
                UiArt.DemonProgressTrack, UiArt.TextAccent, out _progressTrack);
            UiArt.PlaceScreen(_progressTrack.rectTransform, UiArt.DemonProgressBox);

            _progressLabel = UiKit.NewText("ProgressLabel", _root, string.Empty, 18,
                UiKit.Alpha(UiArt.TextSecondary, 0.95f), TextAnchor.MiddleCenter);
            UiKit.Bold(_progressLabel);
            UiArt.PlaceScreen(_progressLabel.rectTransform, UiArt.DemonProgressLabelBox);

            // 星级行 + 满级提示（只有满级「烛龙」显示：每 5 星压成 1 个高级形象，余数用小星）
            BuildStarRow();

            // 本局得分（本局 +37 / 本局 -35 / 本局 不计分）
            _thisRound = UiKit.NewText("ThisRound", _root, string.Empty, 26, UiArt.TextAccent, TextAnchor.MiddleCenter);
            UiKit.Bold(_thisRound);
            UiArt.PlaceScreen(_thisRound.rectTransform, UiArt.DemonThisRoundBox);

            // 连胜 / 总场次（连胜 3 · 已打 47 局）
            _streak = UiKit.NewText("Streak", _root, string.Empty, 20,
                UiKit.Alpha(UiArt.TextSecondary, 0.95f), TextAnchor.MiddleCenter);
            UiArt.PlaceScreen(_streak.rectTransform, UiArt.DemonStreakBox);

            BuildOkButton(nav);
            // 双人左右列的控件只在双人大魔王局出现。
            BuildTwoColumns();

            UiKit.SetActive(_root, false);
            EnsureTicker();      // 面板是纯 C# 类：动画靠根节点上这个最小组件每帧推进
        }

        private void BuildTwoColumns()
        {
            int seats = _seats.Length;
            _seatNames = new Text[seats];
            _seatDetails = new Text[seats];
            _seatFills = new RectTransform[seats];
            _seatTracks = new Image[seats];
            _seatFillImages = new Image[seats];
            _seatLabels = new Text[seats];

            for (int seat = 0; seat < seats; seat++)
            {
                _seatNames[seat] = BuildSeatText("SeatName" + seat, UiArt.DemonSeatNameBox2P(seat),
                    UiArt.DemonSeatNameFontSize, 12, UiArt.TextPrimary);
                _seatDetails[seat] = BuildSeatText("SeatDetail" + seat, UiArt.DemonSeatDetailBox2P(seat),
                    UiArt.DemonSeatDetailFontSize, 16, UiArt.TextPrimary);
                UiKit.AddShadow(_seatNames[seat], new Color(0f, 0f, 0f, 0.66f), 2f);
                UiKit.AddShadow(_seatDetails[seat], new Color(0f, 0f, 0f, 0.66f), 2f);

                _seatFills[seat] = UiKit.NewProgress("SeatProgress" + seat, _root,
                    UiArt.DemonProgressTrack, UiArt.TextAccent, out _seatTracks[seat]);
                PlaceTwoPlayer(_seatTracks[seat].rectTransform, UiArt.DemonSeatBarBox2P(seat));
                _seatFillImages[seat] = _seatFills[seat].GetComponent<Image>();
                UiKit.SetActive(_seatTracks[seat], false);

                _seatLabels[seat] = BuildSeatText("SeatLabel" + seat, UiArt.DemonSeatLabelBox2P(seat),
                    UiArt.DemonSeatLabelFontSize, 14, UiKit.Alpha(UiArt.TextSecondary, 0.95f));
            }
        }

        private Text BuildSeatText(string name, Rect box, int size, int minSize, Color ink)
        {
            Text text = UiKit.NewText(name, _root, string.Empty, size, ink, TextAnchor.MiddleCenter);
            UiKit.Bold(text);
            // 独立盒内换行；只在默认字号放不下时由原生 UGUI 按实际画布缩字号。
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.resizeTextMinSize = minSize;
            text.resizeTextMaxSize = size;
            text.resizeTextForBestFit = true;
            PlaceTwoPlayer(text.rectTransform, box);
            UiKit.SetActive(text, false);
            return text;
        }

        private static void PlaceTwoPlayer(RectTransform rt, Rect box)
        {
            // 2P 面板与所有子项都相对同一画布中心定位，不依赖实际画布等于参考尺寸。
            UiKit.Place(rt, Center, Center,
                new Vector2(box.center.x - UiArt.RefW * 0.5f, UiArt.RefH * 0.5f - box.center.y), box.size);
        }

        /// <summary>段位徽章：外光环（晋级 / 天穹才亮）+ 段位色圆环 + 内盘 + 段位名（占位，等美术替换）。</summary>
        private void BuildBadge()
        {
            _badgeGlow = UiKit.NewImage("BadgeGlow", _root, UiKit.CircleSprite(), Color.white);
            _badgeGlow.raycastTarget = false;
            UiArt.PlaceScreenCenter(_badgeGlow.rectTransform, UiArt.DemonBadgeCenterX, UiArt.DemonBadgeCenterY,
                UiArt.DemonBadgeSize + 44f, UiArt.DemonBadgeSize + 44f);

            // 内盘 #101B2B（新皮深蓝；外环仍是段位色，见 SetBadgeTier）
            _badgeDisc = UiKit.NewImage("BadgeDisc", _root, UiKit.CircleSprite(),
                UiKit.Alpha(UiArt.DemonBadgeDisc, 0.96f));
            _badgeDisc.raycastTarget = false;
            UiArt.PlaceScreenCenter(_badgeDisc.rectTransform, UiArt.DemonBadgeCenterX, UiArt.DemonBadgeCenterY,
                UiArt.DemonBadgeSize - 18f, UiArt.DemonBadgeSize - 18f);

            // 圆环贴图 = 选角屏握拳进度环那只白色甜甜圈（同一个 sprite，tint 成段位色）
            _badgeRing = UiKit.NewImage("BadgeRing", _root, UiArt.FistRingSprite(), UiArt.TextAccent);
            _badgeRing.raycastTarget = false;
            UiArt.PlaceScreenCenter(_badgeRing.rectTransform, UiArt.DemonBadgeCenterX, UiArt.DemonBadgeCenterY,
                UiArt.DemonBadgeSize, UiArt.DemonBadgeSize);

            _badgeName = UiKit.NewText("BadgeName", _root, string.Empty, 44, UiArt.TextPrimary, TextAnchor.MiddleCenter);
            UiKit.Bold(_badgeName);
            UiKit.AddShadow(_badgeName, new Color(0f, 0f, 0f, 0.72f), 2f);
            UiArt.PlaceScreenCenter(_badgeName.rectTransform, UiArt.DemonBadgeCenterX, UiArt.DemonBadgeCenterY,
                UiArt.DemonBadgeSize - 24f, 56f);
        }

        /// <summary>
        /// 星级行（满级专用）：**每 5 星 = 1 个「高级形象」**（白金大星 40 + 金色柔光晕 56），
        /// 余数用**金色小星** 24 表示（40 / 24 = 1.67 倍，符合 1.6~1.8 的要求）。
        /// 图形全部程序化：星体 = <see cref="UiKit.StarSprite"/>（五角星），光晕 = <see cref="UiKit.GlowSprite"/>（径向渐隐），零美术资源。
        /// 预建 10 大 + 4 小 = 14 个槽位（50 星 = 10 大 + 0 小；49 星 = 9 大 + 4 小；最省空间的一行摆法），
        /// 槽位复用、只开关不重建 —— 同一块面板会被下一局复用。
        /// </summary>
        private void BuildStarRow()
        {
            _starRow = UiKit.NewRect("StarRow", _root);
            UiArt.PlaceScreen(_starRow, UiArt.DemonStarRowBox);

            _grandGlows = new Image[GrandStarSlots];
            _grandStars = new Image[GrandStarSlots];
            for (int i = 0; i < GrandStarSlots; i++)
            {
                // 柔光晕：径向渐隐的金光垫底（不是实心圆），让高级形象读作「更大更亮的一枚」
                Image glow = UiKit.NewImage("GrandGlow" + i, _starRow, UiKit.GlowSprite(),
                    UiKit.Alpha(UiArt.DemonStarInk, 0.55f));
                glow.raycastTarget = false;
                UiKit.Place(glow.rectTransform, Center, Center, Vector2.zero,
                    new Vector2(UiArt.DemonGrandStarGlowSize, UiArt.DemonGrandStarGlowSize));
                UiKit.SetActive(glow, false);
                _grandGlows[i] = glow;

                Image star = UiKit.NewImage("GrandStar" + i, _starRow, UiKit.StarSprite(), UiArt.DemonGrandStarInk);
                star.raycastTarget = false;
                UiKit.Place(star.rectTransform, Center, Center, Vector2.zero,
                    new Vector2(UiArt.DemonGrandStarSize, UiArt.DemonGrandStarSize));
                UiKit.SetActive(star, false);
                _grandStars[i] = star;
            }

            _smallStars = new Image[SmallStarSlots];
            for (int i = 0; i < SmallStarSlots; i++)
            {
                Image star = UiKit.NewImage("SmallStar" + i, _starRow, UiKit.StarSprite(), UiArt.DemonStarInk);
                star.raycastTarget = false;
                UiKit.Place(star.rectTransform, Center, Center, Vector2.zero,
                    new Vector2(UiArt.DemonSmallStarSize, UiArt.DemonSmallStarSize));
                UiKit.SetActive(star, false);
                _smallStars[i] = star;
            }

            // 满级提示（16 号、次文字色；只在满级显示）：已达最高段位 · 每 1000 分一颗星（上限 50）
            _fullHint = UiKit.NewText("FullHint", _root, UiTexts.DemonPanelFullHint, 16,
                UiKit.Alpha(UiArt.TextSecondary, 0.9f), TextAnchor.MiddleCenter);
            UiKit.AddShadow(_fullHint, new Color(0f, 0f, 0f, 0.6f), 1.4f);
            UiArt.PlaceScreen(_fullHint.rectTransform, UiArt.DemonFullHintBox);
            UiKit.SetActive(_fullHint, false);
        }

        /// <summary>
        /// 按星数摆星（压缩规则见 <see cref="DemonScore.GrandStars"/> / <see cref="DemonScore.RemainderStars"/>）：
        /// 高级形象在前、剩余小星在后，整排水平居中。一行宽度上限 = 星区 720（最坏 10 大 + 4 小 = 602，装得下），
        /// 只有真超宽才等比缩（防御性：以后改尺寸也不会戳出面板）。
        /// scales 非空时按「渲染槽位」取每颗星的缩放（满级逐颗弹出 0.6→1.15→1.0）：
        /// 排版永远按终值算，新星弹出来不会把已经站好的星挤得跳位。
        /// </summary>
        private void ApplyStars(int stars)
        {
            ApplyStars(stars, null);
        }

        private void ApplyStars(int stars, float[] scales)
        {
            int grand = DemonScore.GrandStars(stars);
            int rem = DemonScore.RemainderStars(stars);

            float grandSize = UiArt.DemonGrandStarSize;
            float smallSize = UiArt.DemonSmallStarSize;
            float total = grand * grandSize;
            if (grand > 1) total += (grand - 1) * UiArt.DemonStarGap;
            if (rem > 0)
            {
                if (grand > 0) total += UiArt.DemonStarGroupGap;
                total += rem * smallSize;
                if (rem > 1) total += (rem - 1) * UiArt.DemonStarGap;
            }

            float rowW = UiArt.DemonStarRowBox.width;
            float scale = total > rowW && total > 0.001f ? rowW / total : 1f;
            float cursor = -total * scale * 0.5f;

            for (int i = 0; i < _grandStars.Length; i++)
            {
                bool on = i < grand;
                UiKit.SetActive(_grandStars[i], on);
                UiKit.SetActive(_grandGlows[i], on);
                if (!on) continue;
                float w = grandSize * scale;
                float k = ScaleOf(scales, i);
                PlaceStar(_grandStars[i].rectTransform, cursor + w * 0.5f, w * k);
                PlaceStar(_grandGlows[i].rectTransform, cursor + w * 0.5f,
                    w * (UiArt.DemonGrandStarGlowSize / UiArt.DemonGrandStarSize) * k);
                cursor += w + UiArt.DemonStarGap * scale;
            }

            for (int i = 0; i < _smallStars.Length; i++)
            {
                bool on = i < rem;
                UiKit.SetActive(_smallStars[i], on);
                if (!on) continue;
                if (i == 0 && grand > 0)
                {
                    // 换组：把上一个同类间隙"还回去"再换成组间间隙（大 2，一眼看出这是一组压缩）
                    cursor = cursor - UiArt.DemonStarGap * scale + UiArt.DemonStarGroupGap * scale;
                }
                float w = smallSize * scale;
                float k = ScaleOf(scales, GrandStarSlots + i);
                PlaceStar(_smallStars[i].rectTransform, cursor + w * 0.5f, w * k);
                cursor += w + UiArt.DemonStarGap * scale;
            }
        }

        /// <summary>渲染槽位上的缩放倍数（空数组 / 越界按 1 = 终值）。</summary>
        private static float ScaleOf(float[] scales, int slot)
        {
            if (scales == null || slot < 0 || slot >= scales.Length) return 1f;
            float s = scales[slot];
            return s < 0f ? 0f : s;
        }

        /// <summary>把一颗星（或它的光晕）摆到星区内的某个中心 x；y 恒 0（行内垂直居中）。</summary>
        private static void PlaceStar(RectTransform rt, float centerX, float size)
        {
            if (rt == null) return;
            rt.anchoredPosition = new Vector2(centerX, 0f);
            rt.sizeDelta = new Vector2(size, size);
        }

        /// <summary>
        /// 三套坐标：
        ///   · 普通段 = <see cref="UiArt.DemonPanelBox"/>（760×560，**现状一个像素都不动**）；
        ///   · 满级（烛龙）= <see cref="UiArt.DemonPanelBoxFull"/>（760×620，屏幕居中，多出「星级行 + 满级提示」一行）；
        ///   · 双人 = <see cref="UiArt.DemonPanelBox2P"/>（1360×480）：左 1P、右 2P，共用标题和确定。
        /// </summary>
        private void LayoutMode(bool full, bool two)
        {
            if (two)
            {
                PlaceTwoPlayer(_panel.rectTransform, UiArt.DemonPanelBox2P);
                PlaceTwoPlayer(_title.rectTransform, UiArt.DemonPanelTitleBox2P);
                PlaceTwoPlayer(_backHint.rectTransform, UiArt.DemonPanelBackHintBox2P);
                if (_ok != null) PlaceTwoPlayer((RectTransform)_ok.transform, UiArt.DemonOkBox2P);

                // 单人版专用节点：整块收起（不是挪到看不见的地方 —— 不显示、不占位）
                SetSingleSeatVisible(false);
                return;
            }

            UiArt.PlaceScreen(_panel.rectTransform, full ? UiArt.DemonPanelBoxFull : UiArt.DemonPanelBox);
            UiArt.PlaceScreen(_title.rectTransform, full ? UiArt.DemonPanelTitleBoxFull : UiArt.DemonPanelTitleBox);
            UiArt.PlaceScreen(_backHint.rectTransform, full ? UiArt.DemonPanelBackHintBoxFull : UiArt.DemonPanelBackHintBox);

            float badgeCy = full ? UiArt.DemonBadgeCenterYFull : UiArt.DemonBadgeCenterY;
            float badgeCx = UiArt.DemonBadgeCenterX;
            UiArt.PlaceScreenCenter(_badgeGlow.rectTransform, badgeCx, badgeCy,
                UiArt.DemonBadgeSize + 44f, UiArt.DemonBadgeSize + 44f);
            UiArt.PlaceScreenCenter(_badgeDisc.rectTransform, badgeCx, badgeCy,
                UiArt.DemonBadgeSize - 18f, UiArt.DemonBadgeSize - 18f);
            UiArt.PlaceScreenCenter(_badgeRing.rectTransform, badgeCx, badgeCy,
                UiArt.DemonBadgeSize, UiArt.DemonBadgeSize);
            UiArt.PlaceScreenCenter(_badgeName.rectTransform, badgeCx, badgeCy,
                UiArt.DemonBadgeSize - 24f, 56f);

            UiArt.PlaceScreen(_promote.rectTransform, full ? UiArt.DemonPromoteBoxFull : UiArt.DemonPromoteBox);
            UiArt.PlaceScreen(_tierLine.rectTransform, full ? UiArt.DemonTierLineBoxFull : UiArt.DemonTierLineBox);
            UiArt.PlaceScreen(_progressTrack.rectTransform, full ? UiArt.DemonProgressBoxFull : UiArt.DemonProgressBox);
            UiArt.PlaceScreen(_progressLabel.rectTransform, full ? UiArt.DemonProgressLabelBoxFull : UiArt.DemonProgressLabelBox);
            UiArt.PlaceScreen(_thisRound.rectTransform, full ? UiArt.DemonThisRoundBoxFull : UiArt.DemonThisRoundBox);
            UiArt.PlaceScreen(_streak.rectTransform, full ? UiArt.DemonStreakBoxFull : UiArt.DemonStreakBox);
            if (_starRow != null) UiArt.PlaceScreen(_starRow, UiArt.DemonStarRowBox);
            if (_fullHint != null) UiArt.PlaceScreen(_fullHint.rectTransform, UiArt.DemonFullHintBox);
            if (_ok != null) UiArt.PlaceScreen((RectTransform)_ok.transform, full ? UiArt.DemonOkBoxFull : UiArt.DemonOkBox);

            // 双人专用节点：全部收起
            SetSingleSeatVisible(true);
            for (int seat = 0; seat < _seats.Length; seat++)
            {
                SetSeatVisible(seat, false);
            }
        }

        private void SetSeatVisible(int seat, bool on)
        {
            UiKit.SetActive(_seatNames[seat], on);
            UiKit.SetActive(_seatDetails[seat], on);
            UiKit.SetActive(_seatTracks[seat], on);
            UiKit.SetActive(_seatLabels[seat], on);
        }

        /// <summary>单人版那批节点的显隐（双人版式里整块收起，单人版式里按各自逻辑再决定）。</summary>
        private void SetSingleSeatVisible(bool on)
        {
            UiKit.SetActive(_badgeGlow, on);
            UiKit.SetActive(_badgeDisc, on);
            UiKit.SetActive(_badgeRing, on);
            UiKit.SetActive(_badgeName, on);
            UiKit.SetActive(_tierLine, on);
            UiKit.SetActive(_progressTrack, on);
            UiKit.SetActive(_progressLabel, on);
            UiKit.SetActive(_thisRound, on);
            UiKit.SetActive(_streak, on);
            if (_starRow != null) UiKit.SetActive(_starRow, on && _data.Full);
            if (_fullHint != null) UiKit.SetActive(_fullHint, on && _data.Full);
            if (_promote != null) UiKit.SetActive(_promote, on && _data.Promoted);
            // 外圈光环只在单人版式里有意义（双人版式没有徽章）
            if (_badgeGlow != null) UiKit.SetActive(_badgeGlow, on);
        }

        /// <summary>保留双人结算的静态终值、得分颜色和现有满级进度文字，不新增徽章或星图。</summary>
        private void ApplySeats()
        {
            for (int seat = 0; seat < _seats.Length; seat++)
            {
                SeatData s = _seats[seat];
                SetSeatVisible(seat, s.Valid);
                if (!s.Valid) continue;

                DemonRoundScore score = _seatScores[seat];
                _seatNames[seat].text = UiTexts.DemonSeatIdentity(seat, s.Name);
                _seatDetails[seat].text = UiTexts.DemonSeatDetail(score);
                Color ink = UiArt.TextPrimary;
                if (!s.Scored) ink = UiKit.Alpha(UiArt.TextSecondary, 0.9f);
                else if (score.DeltaApplied > 0) ink = UiArt.TextAccent;
                else if (score.DeltaApplied < 0) ink = UiArt.TextDanger;
                _seatNames[seat].color = _seatDetails[seat].color = ink;

                UiKit.SetProgress(_seatFills[seat], UiTexts.DemonPanelProgress01(s.Tier, s.Points));
                if (_seatFillImages[seat] != null) _seatFillImages[seat].color = UiArt.DemonTierColor(s.Tier);
                _seatLabels[seat].text = UiTexts.DemonPanelProgress(s.Tier, s.Points);
            }
        }

        /// <summary>
        /// 底部「确定」：300×64、**统一按钮皮**（暂停页胶囊，2026-11-30，与结算页「再来一局」同一张）+ 纯白字，
        /// 左侧带 OK 键帽。尺寸由 UiButtonFit 按高度反算九宫格倍率，两端正半圆。
        /// </summary>
        private void BuildOkButton(UiNav nav)
        {
            _ok = UiKit.NewButton("Ok", _root, UiTexts.DemonPanelOk, 24, UiKit.Lime, UiArt.ButtonInk);
            UiArt.PlaceScreen((RectTransform)_ok.transform, UiArt.DemonOkBox);
            Image img = _ok.targetGraphic as Image;
            if (img != null)
            {
                UiKit.SkinButton(img);
            }
            Text label = _ok.GetComponentInChildren<Text>();
            if (label != null)
            {
                label.color = UiArt.ButtonInk;
                UiKit.Stretch(label.rectTransform, 48f, 0f, 12f, 0f);
            }
            RectTransform cap = UiKit.NewKeycap("OK", _ok.transform, 30f);
            UiKit.Place(cap, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, 0f),
                new Vector2(UiKit.KeycapWidth("OK"), 30f));

            // 关闭动作不在这里硬接：ResultScreen 订阅 Button.onClick，统一走「关面板 + 焦点交回再来一局」
            if (nav != null) nav.BindButton(UiScreenId.Result, UiNavSpec.ResultDemonOk, _ok);
        }

        /// <summary>
        /// 按本局结算数据刷新并显示面板（调用方 = ResultScreen，只在「大魔王计分局 + 演出播完」时调）。
        /// result 为空 / 没有 Demon 明细时按「不计分」画（不会抛）。
        /// </summary>
        public void Show(RoundResult result)
        {
            Data d = Read(result);
            ReadFrom(result, d);
            _data = d;
            // 双人：两个座位各一份明细（Core 已经按座位算好并各写各的槽，本类只拼字 / 摆条）
            ReadSeats(result);

            // 终态先摆好：排版（满级 620 高那套 / 双人 480 那套）/ 颜色 / 晋级提示 / 本局得分 / 连胜这些静态读数
            Apply(d);

            // 最上层：即使结算页之后又加过兄弟节点（例如 toast），面板也要压在它们上面
            _root.SetAsLastSibling();
            UiKit.SetActive(_root, true);
            _visible = true;
            EnsureTicker();

            // 程序动画：旧分数 → 新分数（晋级 / 满级各走自己的状态机）；重进结算时从头再播
            BeginAnimation();

            // 焦点锁进面板：把 UGUI 选中项直接落到「确定」，UiNav 下一帧的 ResolveFocus 会跟着它
            if (_ok != null && _ok.gameObject.activeInHierarchy)
            {
                EventSystem es = EventSystem.current;
                if (es != null) es.SetSelectedGameObject(_ok.gameObject);
            }

            string starLine = d.Full
                ? (" · " + UiTexts.DemonPanelStarCount(d.Stars)
                   + "（" + DemonScore.GrandStars(d.Stars) + " 大 + " + DemonScore.RemainderStars(d.Stars) + " 小）")
                : string.Empty;
            Debug.Log("[Result] 大魔王积分面板：弹出（" + UiTexts.DemonPanelTierLine(d.Tier, d.Points)
                + " · " + UiTexts.DemonPanelProgress(d.Tier, d.Points) + " · "
                + UiTexts.DemonPanelThisRound(d.Delta, d.Scored) + " · "
                + UiTexts.DemonPanelStreak(d.Streak, d.Games)
                + (d.Promoted ? " · 晋级" : string.Empty) + (d.Full ? " · 满级" : string.Empty)
                + starLine + "）");

            if (_twoColumns)
            {
                // 双人左右列：按左、右顺序记录各座实际读数
                Debug.Log("[DemonUI] 双人左右列：" + _seatNames[0].text + " " + _seatDetails[0].text
                    + " | " + _seatNames[1].text + " " + _seatDetails[1].text
                    + " · 面板 " + Mathf.RoundToInt(UiArt.DemonPanelBox2P.width) + "×"
                    + Mathf.RoundToInt(UiArt.DemonPanelBox2P.height)
                    + " @(" + Mathf.RoundToInt(UiArt.DemonPanelBox2P.x) + ","
                    + Mathf.RoundToInt(UiArt.DemonPanelBox2P.y) + ") · 静态终值（双人版式不播进度条动画）");
                return;
            }

            // 进度条动画只打一行（一次）：取证 / 玩家反馈都靠它对齐时间轴
            Debug.Log("[DemonUI] 进度条动画 旧=" + _fromPoints + " → 新=" + d.Points
                + "（Δ" + UiTexts.SignedInt(d.Delta) + "）· 段位=" + DemonTier.NameOf(_fromTier)
                + "→" + DemonTier.NameOf(d.Tier) + " · 时长="
                + _animTotal.ToString("F2", CultureInfo.InvariantCulture) + "s");
        }

        /// <summary>收起面板（返回键 / 确定 / 结算页隐藏都会走这里）：隐藏 + 把焦点交回「再来一局」。</summary>
        public void Hide()
        {
            if (_root == null) return;
            // 动画中途被关（按确定 / 返回键）：先把条和数字跳到终值再收，绝不留半截进度给下一次打开
            if (_animating) FinishAnimation();
            bool was = _visible;
            _visible = false;
            UiKit.SetActive(_root, false);
            if (was) ReturnFocus();
        }

        /// <summary>把 UGUI 选中项交回结算页的「再来一局」（UiNav 下一帧跟过去，D-pad 立刻可用）。</summary>
        private void ReturnFocus()
        {
            if (_returnFocus == null) return;
            if (!_returnFocus.gameObject.activeInHierarchy) return;
            EventSystem es = EventSystem.current;
            if (es != null) es.SetSelectedGameObject(_returnFocus.gameObject);
        }

        // ------------------------------------------------------------------
        // 数据 → 控件
        // ------------------------------------------------------------------

        /// <summary>从结算快照读一份面板数据（缺字段一律兜底成 0 / 未计分，绝不抛）。</summary>
        private static Data Read(RoundResult result)
        {
            Data d = new Data();
            DemonRoundScore score = result != null ? result.Demon : null;
            if (score == null) return d;

            d.Scored = score.Scored;
            d.Tier = DemonTier.Clamp(score.TierAfter);
            d.Points = score.PointsAfter > 0 ? score.PointsAfter : 0;
            d.Delta = score.DeltaApplied;
            d.Promoted = score.Scored && score.Promoted;
            d.Streak = score.StreakAfter > 0 ? score.StreakAfter : 0;
            d.Games = score.GamesAfter > 0 ? score.GamesAfter : 0;
            d.Full = DemonTier.NextThresholdOf(d.Tier) <= 0;
            d.Stars = d.Full ? DemonScore.Stars(d.Points) : 0;
            return d;
        }

        /// <summary>
        /// 读两个座位的明细（下标 = 座位号）：玩家1 / 玩家2 各一份 <see cref="RoundResult.DemonOf"/>。
        /// **双人判据 = <c>DemonOf(1) != null</c>**（BootFlow 单人局只填 seat 0，数组长度恒为 2 但 [1] 是 null）。
        /// 名字取座位绑定的角色（<see cref="IdentityService.RoleOf"/>；游客 = 「游客」），分数一律来自 Core。
        /// </summary>
        private void ReadSeats(RoundResult result)
        {
            _twoColumns = false;
            for (int seat = 0; seat < _seats.Length; seat++)
            {
                SeatData s = new SeatData();
                DemonRoundScore score = result != null ? result.DemonOf(seat) : null;
                _seatScores[seat] = score;
                s.Valid = score != null;
                if (score != null)
                {
                    s.Scored = score.Scored;
                    s.Tier = DemonTier.Clamp(score.TierAfter);
                    s.Points = score.PointsAfter > 0 ? score.PointsAfter : 0;
                }
                RoleRef role = IdentityService.RoleOf(seat);
                s.Name = role != null ? role.DisplayName : UiTexts.ReadyGuestBadge;
                _seats[seat] = s;
                if (seat > 0 && score != null) _twoColumns = true;
            }
        }

        private void Apply(Data d)
        {
            // 排版三选一：双人 = 1360×480 左右列；单人满级（烛龙）= 760×620；其余 = 760×560
            LayoutMode(d.Full, _twoColumns);

            // 双人：中间整块（徽章 / 晋级 / 段位行 / 进度 / 星级 / 本局 / 连胜）全部收起，换成两个座位列
            if (_twoColumns)
            {
                ApplySeats();
                return;
            }

            string tierName = DemonTier.NameOf(d.Tier);

            // 徽章：段位色环 + 内盘 + 段位名；晋级 / 天穹额外亮一圈外光环（动画切段时用 alpha 0→1 淡入）
            SetBadgeTier(d.Tier, d.Promoted || d.Full, d.Full, 1f);

            // 晋级提示
            if (_promote != null)
            {
                UiKit.SetActive(_promote, d.Promoted);
                if (d.Promoted) _promote.text = UiTexts.DemonPanelPromote(tierName);
            }

            if (_tierLine != null)
            {
                _tierLine.text = UiTexts.DemonPanelTierLine(d.Tier, d.Points);
                _tierLine.color = d.Full ? UiArt.DemonGrandStarInk : UiArt.TextPrimary;
            }

            // 星级行（星级由分数派生，不存档）：满级才显示；每 5 星 = 1 个高级形象，余数用小星
            if (_starRow != null) UiKit.SetActive(_starRow, d.Full);
            if (d.Full) ApplyStars(d.Stars);
            if (_fullHint != null)
            {
                UiKit.SetActive(_fullHint, d.Full);
                if (d.Full) _fullHint.text = UiTexts.DemonPanelFullHint;
            }

            // 进度条：段位内进度；满级（烛龙）改成「距下一颗星」的进度（0..1000）
            _shownPoints = d.Points;
            _shownFill = UiTexts.DemonPanelProgress01(d.Tier, d.Points);
            UiKit.SetProgress(_progressFill, _shownFill);
            SetProgressInk(d.Tier, d.Full);
            if (_progressLabel != null) _progressLabel.text = UiTexts.DemonPanelProgress(d.Tier, d.Points);

            // 本局得分：正绿 / 负红 / 0 白 / 不计分灰
            if (_thisRound != null)
            {
                _thisRound.text = UiTexts.DemonPanelThisRound(d.Delta, d.Scored);
                if (!d.Scored) _thisRound.color = UiKit.Alpha(UiArt.TextSecondary, 0.9f);
                else if (d.Delta > 0) _thisRound.color = UiArt.TextAccent;
                else if (d.Delta < 0) _thisRound.color = UiArt.TextDanger;
                else _thisRound.color = UiArt.TextPrimary;
            }

            if (_streak != null) _streak.text = UiTexts.DemonPanelStreak(d.Streak, d.Games);
        }

        // ------------------------------------------------------------------
        // 进度条程序动画（用户 2026-11-26：「显示时积分进度条要有涨的过程」）
        //   全部程序动画、零美术资源；时钟 = Time.unscaledDeltaTime（暂停 / 演出时照常涨）。
        //   ① 非满级：旧位置 → 新位置 0.80s ease-out，数字同步从旧值滚到新值（整数）；
        //      负分（Δ<0）自然变成反向收缩，同一段代码。
        //   ② 晋级：0.50s 涨满 → 0.20s 段位名 / 徽章淡入（环 1.0→1.25→1.0，0.30s）→ 0.50s 新段内涨（共 1.20s）。
        //   ③ 满级：数字 0.80s / 星进度条 0.60s / 新星每 0.06s 一颗弹出（0.6→1.15→1.0）。
        //   动画期间焦点不动；按确定 / 返回 = Hide()：先 FinishAnimation() 跳到终值再收，玩家不会卡在演出里。
        // ------------------------------------------------------------------

        /// <summary>旧值快照：段位 / 分数取 Core 的 TierBefore / PointsBefore（没有就与终值相同 → 不动画）。</summary>
        private void ReadFrom(RoundResult result, Data d)
        {
            DemonRoundScore score = result != null ? result.Demon : null;
            _fromTier = d.Tier;
            _fromPoints = d.Points;
            if (score != null && score.Scored)
            {
                _fromTier = DemonTier.Clamp(score.TierBefore);
                _fromPoints = score.PointsBefore > 0 ? score.PointsBefore : 0;
            }
            _fromStars = DemonScore.Stars(_fromPoints);
        }

        /// <summary>
        /// 开工：选一条状态机并把第 0 帧（旧值）摆出来。数据没有变化（Δ=0 / 不计分 / 重复 Show 同一份数据）
        /// 就直接停在 Apply 摆好的终值上，一个 Update 都不花。
        /// </summary>
        private void BeginAnimation()
        {
            _animating = false;
            _animT = 0f;
            _animTotal = 0f;
            _animPromote = false;
            _animFull = false;
            _animSwitched = false;
            _animGrowAt = 0f;
            _starNewSlots = 0;
            _shownPoints = _data.Points;
            _shownFill = UiTexts.DemonPanelProgress01(_data.Tier, _data.Points);
            for (int i = 0; i < _starScale.Length; i++)
            {
                _starScale[i] = 1f;
                _starPopStart[i] = -1f;
            }

            // 双人左右列：两个座位各有自己的进度条 —— 静态终值呈现（ApplySeats 已经写好）
            if (_twoColumns) return;

            bool promoted = _data.Promoted && _data.Tier > _fromTier;
            bool changed = _data.Points != _fromPoints;

            if (_data.Full)
            {
                BuildStarPopStarts();
                float starTotal = _starNewSlots > 0
                    ? (_starNewSlots - 1) * UiArt.DemonAnimStarPopGapSec + UiArt.DemonAnimStarPopSec
                    : 0f;
                if (!changed && _starNewSlots <= 0) return;
                _animFull = true;
                _animTotal = Mathf.Max(UiArt.DemonAnimFullNumberSec,
                    Mathf.Max(UiArt.DemonAnimFullBarSec, starTotal));
            }
            else if (promoted)
            {
                _animPromote = true;
                _animGrowAt = UiArt.DemonAnimPromoteFillSec + UiArt.DemonAnimPromoteFadeSec;
                _animTotal = _animGrowAt + UiArt.DemonAnimPromoteGrowSec;
            }
            else
            {
                if (!changed) return;
                _animTotal = UiArt.DemonAnimProgressSec;
            }

            if (_animTotal <= 0.0001f)
            {
                _animFull = false;
                _animPromote = false;
                return;
            }

            _animating = true;
            if (_animPromote)
            {
                // 第 0 帧仍是旧段位：徽章 / 条色先退回旧段，涨满（0.50s）后再切到新段
                SetBadgeTier(_fromTier, false, false, 1f);
                SetProgressInk(_fromTier, false);
            }
            ApplyAnimFrame();
        }

        /// <summary>按当前 <see cref="_animT"/> 重画一帧（条宽 / 数字 / 段位 / 星级都只从这一处写）。</summary>
        private void ApplyAnimFrame()
        {
            if (_animFull)
            {
                ApplyFullFrame();
                return;
            }
            if (_animPromote)
            {
                ApplyPromoteFrame();
                return;
            }

            float u = _animTotal > 0.0001f ? Mathf.Clamp01(_animT / _animTotal) : 1f;
            int points = RollPoints(_fromPoints, _data.Points, u);
            ApplyFrame(_data.Tier, points, points, UiTexts.DemonPanelProgress01(_data.Tier, points));
        }

        /// <summary>非满级一帧：条宽与数字都由「当前整数分数」算 —— 两者永远同步（负分时一起反向）。</summary>
        private void ApplyFullFrame()
        {
            float un = UiArt.DemonAnimFullNumberSec > 0.0001f
                ? Mathf.Clamp01(_animT / UiArt.DemonAnimFullNumberSec) : 1f;
            int points = RollPoints(_fromPoints, _data.Points, un);

            float ub = UiArt.DemonAnimFullBarSec > 0.0001f
                ? Mathf.Clamp01(_animT / UiArt.DemonAnimFullBarSec) : 1f;
            int barPoints = RollPoints(_fromPoints, _data.Points, ub);
            float fill = (float)DemonScore.StarProgress(barPoints) / (float)DemonScore.StarStep;

            ApplyFrame(_data.Tier, points, barPoints, fill);
            ApplyStarPops();
        }

        /// <summary>
        /// 晋级三段式：A 0.50s 旧段涨满（数字升到新段准入线）→ B 0.20s 段位名 / 徽章淡入新段
        /// （同时徽章环 1.0→1.25→1.0 高亮 0.30s）→ C 0.50s 从 0 涨到新段内本局进度。合计 1.20s。
        /// </summary>
        private void ApplyPromoteFrame()
        {
            float fillSec = UiArt.DemonAnimPromoteFillSec;
            int ceiling = DemonTier.ThresholdOf(_data.Tier);
            if (ceiling < _fromPoints) ceiling = _fromPoints;   // 脏数据防御：绝不出现「倒退着涨」

            if (_animT < fillSec)
            {
                float u = fillSec > 0.0001f ? Mathf.Clamp01(_animT / fillSec) : 1f;
                int points = RollPoints(_fromPoints, ceiling, u);
                ApplyFrame(_fromTier, points, points, UiTexts.DemonPanelProgress01(_fromTier, points));
                return;
            }

            float since = _animT - fillSec;
            if (!_animSwitched)
            {
                _animSwitched = true;
                ApplyFrame(_data.Tier, ceiling, ceiling, 0f);   // 换段那一帧：条归零、数字接在准入线上
                SetProgressInk(_data.Tier, _data.Full);
            }

            float fadeSec = UiArt.DemonAnimPromoteFadeSec;
            if (since < fadeSec)
            {
                float a = fadeSec > 0.0001f ? Mathf.Clamp01(since / fadeSec) : 1f;
                ApplyFrame(_data.Tier, ceiling, ceiling, 0f);
                SetBadgeTier(_data.Tier, true, _data.Full, a);
                ApplyBadgeHighlight(since);
                return;
            }

            float growSec = UiArt.DemonAnimPromoteGrowSec;
            float gu = growSec > 0.0001f ? Mathf.Clamp01((_animT - _animGrowAt) / growSec) : 1f;
            int growPoints = RollPoints(ceiling, _data.Points, gu);
            ApplyFrame(_data.Tier, growPoints, growPoints, UiTexts.DemonPanelProgress01(_data.Tier, growPoints));
            SetBadgeTier(_data.Tier, true, _data.Full, 1f);
            ApplyBadgeHighlight(since);
        }

        /// <summary>新星逐颗弹出：第 k 颗在 k×0.06s 开弹，0.20s 内 0.6 → 1.15 → 1.0；没轮到的槽位缩放 0（不可见）。</summary>
        private void ApplyStarPops()
        {
            for (int i = 0; i < _starScale.Length; i++)
            {
                float start = _starPopStart[i];
                if (start < 0f)
                {
                    _starScale[i] = 1f;
                    continue;
                }
                float p = UiArt.DemonAnimStarPopSec > 0.0001f
                    ? (_animT - start) / UiArt.DemonAnimStarPopSec : 1f;
                _starScale[i] = p <= 0f ? 0f : (p >= 1f ? 1f : PopScale(p));
            }
            ApplyStars(_data.Stars, _starScale);
        }

        /// <summary>单颗星的弹出曲线：0.6 → 1.15（60% 处过冲）→ 1.0。</summary>
        private static float PopScale(float p)
        {
            const float peakAt = 0.6f;
            if (p < peakAt)
            {
                return Mathf.Lerp(UiArt.DemonAnimStarPopFrom, UiArt.DemonAnimStarPopPeak,
                    UiKit.EaseOutCubic(p / peakAt));
            }
            return Mathf.Lerp(UiArt.DemonAnimStarPopPeak, 1f, (p - peakAt) / (1f - peakAt));
        }

        /// <summary>
        /// 哪些渲染槽位是本局「新拿到的星」（压缩规则下 4 颗小星会换成 1 颗高级形象，所以按槽位判断）：
        /// 槽位 0..9 = 高级形象，10..13 = 余数小星；值 = 该星的弹出起始时刻，-1 = 老星（不弹）。
        /// </summary>
        private void BuildStarPopStarts()
        {
            for (int i = 0; i < _starPopStart.Length; i++) _starPopStart[i] = -1f;
            _starNewSlots = 0;

            int oldGrand = DemonScore.GrandStars(_fromStars);
            int oldRem = DemonScore.RemainderStars(_fromStars);
            int newGrand = DemonScore.GrandStars(_data.Stars);
            int newRem = DemonScore.RemainderStars(_data.Stars);

            int order = 0;
            for (int i = 0; i < newGrand && i < GrandStarSlots; i++)
            {
                if (i < oldGrand) continue;
                _starPopStart[i] = order * UiArt.DemonAnimStarPopGapSec;
                order++;
            }
            for (int j = 0; j < newRem && j < SmallStarSlots; j++)
            {
                if (newGrand <= oldGrand && j < oldRem) continue;   // 同一组里的老星不动
                _starPopStart[GrandStarSlots + j] = order * UiArt.DemonAnimStarPopGapSec;
                order++;
            }
            _starNewSlots = order;
        }

        /// <summary>整数滚动：ease-out 三次曲线上的插值四舍五入到整数（不必逐帧平滑到小数）。</summary>
        private static int RollPoints(int from, int to, float u)
        {
            return Mathf.RoundToInt(Mathf.Lerp(from, to, UiKit.EaseOutCubic(u)));
        }

        /// <summary>把一帧读数写到控件上：条宽 = fill，段位行 / 进度读数用整数。</summary>
        private void ApplyFrame(int tier, int points, int labelPoints, float fill)
        {
            _shownPoints = points;
            _shownFill = Mathf.Clamp01(fill);
            UiKit.SetProgress(_progressFill, _shownFill);
            if (_tierLine != null) _tierLine.text = UiTexts.DemonPanelTierLine(tier, points);
            if (_progressLabel != null) _progressLabel.text = UiTexts.DemonPanelProgress(tier, labelPoints);
        }

        /// <summary>徽章环的短促高亮：0.30s 内 1.0 → 1.25 → 1.0（乘在段位色上，alpha 沿用淡入进度）。</summary>
        private void ApplyBadgeHighlight(float since)
        {
            if (_badgeRing == null) return;
            float h = Mathf.Clamp01(since / UiArt.DemonAnimHighlightSec);
            float w = 1f - Mathf.Abs(h * 2f - 1f);
            float k = 1f + (UiArt.DemonAnimHighlightPeak - 1f) * w;
            Color c = UiArt.DemonTierColor(_data.Tier);
            _badgeRing.color = new Color(c.r * k, c.g * k, c.b * k, _badgeRing.color.a);
        }

        /// <summary>徽章（环 / 名字 / 内盘 / 光环）按段位色画出来；alpha 用于晋级切换时的 0.20s 淡入。</summary>
        private void SetBadgeTier(int tier, bool glowOn, bool full, float alpha)
        {
            float a = Mathf.Clamp01(alpha);
            Color c = UiArt.DemonTierColor(tier);
            if (_badgeRing != null) _badgeRing.color = UiKit.Alpha(c, a);
            if (_badgeName != null)
            {
                _badgeName.text = DemonTier.NameOf(tier);
                _badgeName.color = UiKit.Alpha(c, a);
            }
            if (_badgeDisc != null) _badgeDisc.color = UiKit.Alpha(UiArt.DemonBadgeDisc, 0.96f * a);
            if (_badgeGlow != null)
            {
                _badgeGlow.enabled = glowOn;
                _badgeGlow.color = UiKit.Alpha(c, (full ? 0.30f : 0.22f) * a);
            }
        }

        /// <summary>进度条填充色 / 读数色：普通段 = 段位色，满级（烛龙）= 金星色。</summary>
        private void SetProgressInk(int tier, bool full)
        {
            if (_progressTrack != null) _progressTrack.color = UiArt.DemonProgressTrack;
            if (_progressFill != null)
            {
                Image fillImg = _progressFill.GetComponent<Image>();
                if (fillImg != null) fillImg.color = full ? UiArt.DemonStarInk : UiArt.DemonTierColor(tier);
            }
            if (_progressLabel != null)
            {
                _progressLabel.color = full ? UiKit.Alpha(UiArt.DemonStarInk, 0.95f)
                    : UiKit.Alpha(UiArt.TextSecondary, 0.95f);
            }
        }

        /// <summary>确保面板根节点上挂着动画驱动器（懒创建；一个面板只挂一份）。</summary>
        private void EnsureTicker()
        {
            if (_root == null) return;
            if (_ticker == null) _ticker = _root.GetComponent<DemonPanelTicker>();
            if (_ticker == null) _ticker = _root.gameObject.AddComponent<DemonPanelTicker>();
            _ticker.Owner = this;
        }

        /// <summary>直接收尾（播完 / 中途按确定 / 返回键 / 面板被收起）：读数跳到终值、徽章高亮复位。</summary>
        private void FinishAnimation()
        {
            _animating = false;
            _animPromote = false;
            _animFull = false;
            _animSwitched = false;
            _starNewSlots = 0;
            _animT = _animTotal;
            for (int i = 0; i < _starScale.Length; i++)
            {
                _starScale[i] = 1f;
                _starPopStart[i] = -1f;
            }
            Apply(_data);       // 终态：段位色 / 光环 / 星级 / 进度条全部归位（也把徽章高亮复位）
        }

        /// <summary>每帧推进（由根节点上的 <see cref="DemonPanelTicker"/> 调用；dt = Time.unscaledDeltaTime）。</summary>
        internal void TickAnimation(float unscaledDt)
        {
            if (!_animating) return;
            if (unscaledDt > 0f) _animT += unscaledDt;
            if (_animT >= _animTotal)
            {
                _animT = _animTotal;
                ApplyAnimFrame();       // 最后一帧落到终值
                FinishAnimation();      // 再让 Apply 把颜色 / 星级等静态态归位
                return;
            }
            ApplyAnimFrame();
        }
    }

    /// <summary>
    /// 面板动画的每帧驱动器：面板是纯 C# 类（不继承 MonoBehaviour），挂在面板根节点上代替 Update。
    /// 跟着 UI 一起建 / 一起销毁；<see cref="Owner"/> 为空时什么都不做。
    /// 时钟用 <c>Time.unscaledDeltaTime</c> —— 暂停 / 结算演出（timeScale = 0）时进度条也照常涨。
    /// </summary>
    internal sealed class DemonPanelTicker : MonoBehaviour
    {
        public DemonPanel Owner;

        private void Update()
        {
            if (Owner == null) return;
            Owner.TickAnimation(Time.unscaledDeltaTime);
        }
    }
}
