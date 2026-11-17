using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>
    /// 左下角实时榜单：8 行「名次 + 颜色点 + 昵称（+性格标签）+ 节数 / 复活中」。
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
        private readonly RowWidget[] _rows = new RowWidget[MaxRows];

        /// <summary>根节点（由 HudView 摆放）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>建 8 行榜单。</summary>
        public void Build(RectTransform parent)
        {
            float height = UiLayout.LeaderHeadH + UiLayout.LeaderRowH * MaxRows + 12f;
            _root = UiKit.NewRect("Leaderboard", parent);
            _root.sizeDelta = new Vector2(UiLayout.LeaderW, height);

            Image panel = UiKit.NewPanel("Bg", _root, new Color(0.024f, 0.055f, 0.102f, 0.94f));
            UiKit.Stretch(panel.rectTransform);
            Image top = UiKit.NewLine("TopLine", _root, UiKit.Cyan);
            UiKit.Place(top.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(UiLayout.LeaderW, 2f));
            Image border = UiKit.NewPanel("Border", _root, new Color(0.337f, 0.910f, 1f, 0.22f));
            UiKit.Stretch(border.rectTransform);
            border.raycastTarget = false;

            Text head = UiKit.NewText("Head", _root, UiTexts.LeaderboardHead, 10,
                new Color(0.34f, 0.91f, 1f, 0.95f), TextAnchor.MiddleLeft);
            UiKit.Place(head.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -6f),
                new Vector2(UiLayout.LeaderW - 90f, UiLayout.LeaderHeadH - 10f));
            _time = UiKit.NewText("Time", _root, "2:00", 13, UiKit.Gold, TextAnchor.MiddleRight);
            UiKit.Place(_time.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-12f, -6f),
                new Vector2(80f, UiLayout.LeaderHeadH - 10f));
            _timeSlot = new UiTextSlot(_time);

            for (int i = 0; i < MaxRows; i++)
            {
                _rows[i] = BuildRow(_root, i);
            }
        }

        private static RowWidget BuildRow(RectTransform parent, int index)
        {
            RowWidget w = new RowWidget();
            float y = -(UiLayout.LeaderHeadH + index * UiLayout.LeaderRowH);

            w.Bg = UiKit.NewPanel("Row" + index, parent, new Color(0f, 0f, 0f, 0f));
            UiKit.Place(w.Bg.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(6f, y + 1f),
                new Vector2(UiLayout.LeaderW - 12f, UiLayout.LeaderRowH - 2f));
            w.Bg.raycastTarget = false;

            w.SelfBar = UiKit.NewLine("SelfBar", w.Bg.transform, UiKit.Lime);
            UiKit.Place(w.SelfBar.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, new Vector2(3f, UiLayout.LeaderRowH - 2f));
            w.SelfBar.enabled = false;

            w.Rank = UiKit.NewText("Rank", w.Bg.transform, "-", 14, UiKit.Gold, TextAnchor.MiddleRight);
            UiKit.Place(w.Rank.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(24f, 24f));
            w.RankSlot = new UiTextSlot(w.Rank);

            w.Dot = UiKit.NewImage("Dot", w.Bg.transform, UiKit.CircleSprite(), Color.white);
            UiKit.Place(w.Dot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(40f, 0f), new Vector2(9f, 9f));

            w.Badge = UiKit.NewText("Badge", w.Bg.transform, string.Empty, 9, UiKit.Lime, TextAnchor.MiddleLeft);
            UiKit.Place(w.Badge.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(54f, 0f), new Vector2(20f, 20f));
            w.BadgeSlot = new UiTextSlot(w.Badge);

            w.Name = UiKit.NewText("Name", w.Bg.transform, string.Empty, 13, new Color(0.86f, 0.92f, 0.96f, 1f), TextAnchor.MiddleLeft);
            UiKit.Place(w.Name.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(70f, 0f), new Vector2(120f, 24f));
            w.NameSlot = new UiTextSlot(w.Name);

            w.Style = UiKit.NewText("Style", w.Bg.transform, string.Empty, 10, new Color(0.45f, 0.80f, 0.90f, 0.75f), TextAnchor.MiddleLeft);
            UiKit.Place(w.Style.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(196f, 0f), new Vector2(60f, 20f));
            w.StyleSlot = new UiTextSlot(w.Style);

            w.Length = UiKit.NewText("Length", w.Bg.transform, string.Empty, 13, new Color(0.95f, 0.99f, 1f, 1f), TextAnchor.MiddleRight);
            UiKit.Place(w.Length.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(80f, 24f));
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
                w.BadgeSlot.SetText(ResultText.ScoreBadge(MakeRankRow(row), model.PlayerCount));

                if (w.Dot.color != row.Color) w.Dot.color = row.Color;

                w.LengthSlot.SetLength(row.Length, !dead);
                w.LengthSlot.SetColor(dead ? UiKit.Danger : new Color(0.95f, 0.99f, 1f, 1f));

                if (w.Self != self)
                {
                    w.Self = self;
                    w.Bg.color = self ? new Color(0.71f, 1f, 0.34f, 0.16f) : new Color(0f, 0f, 0f, 0f);
                    w.SelfBar.enabled = self;
                    w.Name.color = self ? new Color(0.92f, 1f, 0.82f, 1f) : new Color(0.86f, 0.92f, 0.96f, 1f);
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

