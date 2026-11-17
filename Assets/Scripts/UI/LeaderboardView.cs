using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>
    /// 实时榜单：8 行「名次 + 颜色点 + 昵称（+性格标签）+ 节数 / 复活中」。
    /// 位置与尺寸 = Web 原版 <c>.leaderboard</c> TV skin：右侧、宽 226、<c>top: calc(var(--safe) + 204px)</c>、
    /// 表头 10px、行字号 12px、行高收在 17px（原版 .lb-row 的紧凑节奏；我们原来是 30px）。
    /// 玩法职责：把「我现在第几、还差谁多少节」变成一屏可读的对照表；口径与结算完全一致（都读世界层的排序结果）。
    /// 双人模式两人的那一行都高亮，并带 1P / 2P 徽标；单人只有「你」一行高亮。
    /// 8 行控件全部预建，逐帧只走 UiTextSlot 的脏检查，不产生 GC。
    /// </summary>
    public sealed class LeaderboardView
    {
        private const int MaxRows = HudModel.MaxRows;

        private sealed class RowWidget
        {
            public Image Bg;
            public Image SelfBar;
            public Text Rank;
            public UiTextSlot RankSlot;
            public Image Dot;
            public Text Name;
            public UiTextSlot NameSlot;
            public Text Badge;
            public UiTextSlot BadgeSlot;
            public Text Style;
            public UiTextSlot StyleSlot;
            public Text Length;
            public UiTextSlot LengthSlot;
            public bool Self;
            public bool Dead;
        }

        private RectTransform _root;
        private Text _time;
        private UiTextSlot _timeSlot;
        private bool _split;
        private readonly RowWidget[] _rows = new RowWidget[MaxRows];

        /// <summary>根节点（由 HudView 摆放）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>建 8 行榜单（226 宽 / 17 行高，见 UiLayout 的 Leader* 常量）。</summary>
        public void Build(RectTransform parent)
        {
            float height = UiLayout.LeaderHeight(MaxRows);
            _root = UiKit.NewRect("Leaderboard", parent);
            _root.sizeDelta = new Vector2(UiLayout.LeaderW, height);

            Image panel = UiKit.NewPanel("Bg", _root, new Color(0.024f, 0.055f, 0.094f, 0.95f));
            UiKit.Stretch(panel.rectTransform);
            Image border = UiKit.NewPanel("Border", _root, new Color(0.337f, 0.910f, 1f, 0.22f));
            UiKit.Stretch(border.rectTransform);
            border.raycastTarget = false;
            // 原版 .leaderboard border-top: 3px solid var(--tv-cyan)
            Image top = UiKit.NewLine("TopLine", _root, UiKit.Cyan);
            UiKit.Place(top.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero,
                new Vector2(UiLayout.LeaderW, 3f));

            Text head = UiKit.NewText("Head", _root, UiTexts.LeaderboardHead, UiLayout.LeaderHeadSize,
                new Color(0.337f, 0.910f, 1f, 0.95f), TextAnchor.MiddleLeft);
            UiKit.Place(head.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(UiLayout.LeaderPadX, -UiLayout.LeaderPadTop),
                new Vector2(UiLayout.LeaderW - 2f * UiLayout.LeaderPadX - 56f, UiLayout.LeaderHeadH - 8f));
            _time = UiKit.NewText("Time", _root, "2:00", UiLayout.LeaderTimeSize, UiKit.Gold, TextAnchor.MiddleRight);
            UiKit.Place(_time.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-UiLayout.LeaderPadX, -UiLayout.LeaderPadTop),
                new Vector2(56f, UiLayout.LeaderHeadH - 8f));
            _timeSlot = new UiTextSlot(_time);

            for (int i = 0; i < MaxRows; i++)
            {
                _rows[i] = BuildRow(_root, i);
            }

            SetSplit(false);
        }

        /// <summary>单人 / 双人切换：双人时名字列给 1P / 2P 徽标让出 18px。</summary>
        public void SetSplit(bool split)
        {
            _split = split;
            float rowW = UiLayout.LeaderW - 2f * UiLayout.LeaderPadX;
            float nameX = split ? 54f : 36f;
            float nameW = rowW - nameX - 92f;
            if (nameW < 40f) nameW = 40f;
            for (int i = 0; i < MaxRows; i++)
            {
                RowWidget w = _rows[i];
                if (w == null) continue;
                UiKit.Place(w.Name.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(nameX, 0f), new Vector2(nameW, UiLayout.LeaderRowH));
                UiKit.SetActive(w.Badge, split);
            }
        }

        private static RowWidget BuildRow(RectTransform parent, int index)
        {
            RowWidget w = new RowWidget();
            float rowW = UiLayout.LeaderW - 2f * UiLayout.LeaderPadX;
            float y = -(UiLayout.LeaderPadTop + UiLayout.LeaderHeadH + index * UiLayout.LeaderRowH);

            w.Bg = UiKit.NewPanel("Row" + index, parent, new Color(0f, 0f, 0f, 0f), 2);
            UiKit.Place(w.Bg.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(UiLayout.LeaderPadX, y), new Vector2(rowW, UiLayout.LeaderRowH - 2f));
            w.Bg.raycastTarget = false;

            w.SelfBar = UiKit.NewLine("SelfBar", w.Bg.transform, UiKit.Lime);
            UiKit.Place(w.SelfBar.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero,
                new Vector2(3f, UiLayout.LeaderRowH - 2f));
            w.SelfBar.enabled = false;

            // 名次：右对齐、宽 16（原版 .lb-row .lb-rank width 16 / text-align right / font-weight 900）
            w.Rank = UiKit.NewText("Rank", w.Bg.transform, "-", UiLayout.LeaderRowSize, UiKit.Gold, TextAnchor.MiddleRight);
            UiKit.Place(w.Rank.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(4f, 0f), new Vector2(18f, UiLayout.LeaderRowH));
            UiKit.Bold(w.Rank);
            w.RankSlot = new UiTextSlot(w.Rank);

            // 颜色点 8×8（原版 .lb-dot width/height 8）
            w.Dot = UiKit.NewImage("Dot", w.Bg.transform, UiKit.CircleSprite(), Color.white);
            UiKit.Place(w.Dot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(26f, 0f), new Vector2(8f, 8f));

            // 1P / 2P 徽标（原版没有；双人分屏才出现，让两人一眼认出自己那行）
            w.Badge = UiKit.NewText("Badge", w.Bg.transform, string.Empty, UiLayout.LeaderBadgeSize, UiKit.Lime, TextAnchor.MiddleLeft);
            UiKit.Place(w.Badge.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(36f, 0f), new Vector2(18f, UiLayout.LeaderRowH));
            UiKit.Bold(w.Badge);
            w.BadgeSlot = new UiTextSlot(w.Badge);

            w.Name = UiKit.NewText("Name", w.Bg.transform, string.Empty, UiLayout.LeaderRowSize,
                new Color(0.86f, 0.92f, 0.96f, 1f), TextAnchor.MiddleLeft);
            UiKit.Place(w.Name.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(36f, 0f), new Vector2(rowW - 128f, UiLayout.LeaderRowH));
            w.NameSlot = new UiTextSlot(w.Name);

            // 性格标签：原文是名字后面 inline 的 10px 小字，这里右对齐贴在节数左侧
            w.Style = UiKit.NewText("Style", w.Bg.transform, string.Empty, UiLayout.LeaderStyleSize,
                new Color(0.45f, 0.80f, 0.90f, 0.75f), TextAnchor.MiddleRight);
            UiKit.Place(w.Style.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-50f, 0f), new Vector2(36f, UiLayout.LeaderRowH));
            w.StyleSlot = new UiTextSlot(w.Style);

            // 节数：右对齐（原版 .lb-len font-weight 800）
            w.Length = UiKit.NewText("Length", w.Bg.transform, string.Empty, UiLayout.LeaderRowSize,
                new Color(0.95f, 0.99f, 1f, 1f), TextAnchor.MiddleRight);
            UiKit.Place(w.Length.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-6f, 0f), new Vector2(44f, UiLayout.LeaderRowH));
            UiKit.Bold(w.Length);
            w.LengthSlot = new UiTextSlot(w.Length);
            return w;
        }

        /// <summary>每帧刷新 8 行。</summary>
        public void Tick(HudModel model)
        {
            if (_root == null || model == null) return;

            _timeSlot.SetRoundTime(model.TimeLeftSec, model.Timed);

            int n = model.RowCount < MaxRows ? model.RowCount : MaxRows;
            for (int i = 0; i < MaxRows; i++)
            {
                RowWidget w = _rows[i];
                bool show = i < n;
                UiKit.SetActive(w.Bg.gameObject, show);
                if (!show) continue;

                HudRow row = model.Rows[i];
                bool self = ResultText.IsSelf(MakeRankRow(row), model.PlayerCount);
                bool dead = !row.Alive;

                w.RankSlot.SetInt(row.Rank);
                w.NameSlot.SetText(row.Name);
                w.StyleSlot.SetText(row.Style);
                w.BadgeSlot.SetText(_split ? ResultText.ScoreBadge(MakeRankRow(row), model.PlayerCount) : string.Empty);

                if (w.Dot.color != row.Color) w.Dot.color = row.Color;

                w.LengthSlot.SetLength(row.Length, !dead);
                w.LengthSlot.SetColor(dead ? UiKit.Danger : new Color(0.95f, 0.99f, 1f, 1f));

                if (w.Self != self)
                {
                    w.Self = self;
                    w.Bg.color = self ? new Color(0.71f, 1f, 0.34f, 0.16f) : new Color(0f, 0f, 0f, 0f);
                    w.SelfBar.enabled = self;
                }
                if (w.Dead != dead)
                {
                    w.Dead = dead;
                    Color nameColor = self
                        ? (dead ? new Color(0.92f, 1f, 0.82f, 0.45f) : new Color(0.92f, 1f, 0.82f, 1f))
                        : (dead ? new Color(0.86f, 0.92f, 0.96f, 0.45f) : new Color(0.86f, 0.92f, 0.96f, 1f));
                    w.Name.color = nameColor;
                }
            }
        }

        /// <summary>把 HudRow 转成结算文本函数需要的 Ranking.Row（只读、每帧复用同一个对象）。</summary>
        private readonly PoseSnake.Core.Ranking.Row _scratch = new PoseSnake.Core.Ranking.Row();

        private PoseSnake.Core.Ranking.Row MakeRankRow(HudRow row)
        {
            _scratch.Rank = row.Rank;
            _scratch.Id = row.Id;
            _scratch.Name = row.Name;
            _scratch.IsPlayer = row.IsPlayer;
            _scratch.PlayerIndex = row.PlayerIndex;
            _scratch.Length = row.Length;
            _scratch.PeakLength = row.PeakLength;
            _scratch.Kills = row.Kills;
            _scratch.Deaths = row.Deaths;
            _scratch.Alive = row.Alive;
            return _scratch;
        }
    }
}
