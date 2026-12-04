using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>
    /// 排名卡的「壳」：九宫格卡底 + 整块 CanvasGroup + 居中标题「Rankings」+ 卡头分隔线。
    /// **单人和双人共用同一张 300 宽的卡** —— 双人没有第二块底板、没有中缝竖线：
    /// 双人局场上照样只有这**一块**榜、只有**一份** 8 行列表（同一场比赛同一批蛇），
    /// 只是摆位改成「水平居中于屏幕中线 960」+ 底贴屏底 8（见 <see cref="LeaderboardView.CardAnchorX"/>）。
    /// 行内容不在这里建 —— 由 <see cref="LeaderboardView.BuildRows"/> 建好后
    /// 用 <see cref="LeaderboardView.Embed"/> 挂进本壳（全 HUD 只有一份行内容）。
    ///
    /// 2026-11-30 第五轮（用户口径「排行榜按参考图做成一样的：去掉名字前的圆点、名字与节数同色、
    /// 卡太宽改窄、标题居中」）：
    ///   · 卡 360×328 → **300×360**（更窄更瘦高，比例贴近参考卡）；
    ///   · 标题「Rankings」由左上角改为**卡内水平居中**（20px 青色，标题盒 30 高、顶距 6、
    ///     盒下留 6 到卡头分隔线，见 <see cref="LeaderboardView.HeaderH"/>）；
    ///   · 名字前的玩家色圆点 **整颗删除**（节点不建，不是设 alpha 0），行首 3px 色条也一并删除：
    ///     行内只剩「名次 / 名字 / 节数」三段文字，与参考图一致；
    ///   · 名字与节数用**同一个玩家色**（名次保持白色）；节数写 `{长度} 节`（用户第二轮反馈：数字要带单位）；
    ///   · 行间分隔线改成 1px 纯白淡线、**横向贯通行宽 272**（参考图的线是贯穿的，不是只到文字右沿）。
    /// </summary>
    public sealed class LeaderboardCard
    {
        private RectTransform _root;
        private CanvasGroup _group;
        private Image _card;
        private Text _title;
        private Image _headerLine;

        /// <summary>壳的根节点（由 HudView 摆到右下角 / 屏幕中线）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>标题色 #5AE2F4（STYLE-HUD：青色「Rankings」）。</summary>
        private static readonly Color TitleColor = new Color(0.353f, 0.886f, 0.957f, 1f);

        /// <summary>卡头 / 行间分隔线：1px 极淡冷白（参考图里就是一条几乎看不见的细线）。</summary>
        private static readonly Color HeaderLineColor = new Color(0.750f, 0.880f, 0.950f, 0.14f);

        /// <summary>建卡壳：宽恒 <see cref="LeaderboardView.CardW"/>（300×360），单双人通用。</summary>
        public void Build(RectTransform parent, string name)
        {
            float width = LeaderboardView.CardW;
            _root = UiKit.NewRect(name, parent);
            _root.sizeDelta = new Vector2(width, LeaderboardView.CardH);

            // 整块统一半透明：卡底 + 文字一起走这一枚 CanvasGroup（不逐控件改色，免得文字显得更亮）
            _group = _root.gameObject.AddComponent<CanvasGroup>();
            _group.alpha = LeaderboardView.ContentAlpha;
            _group.interactable = false;
            _group.blocksRaycasts = false;

            // 卡底：v2 panel-board 九宫格（中段拉伸，四角圆角不变形）；**不换图**，只改尺寸
            // tint 的白只为 α：卡底在 ContentAlpha 之上再乘 CardBgAlpha，有效 ≈ 0.69
            _card = UiKit.NewNine("Card", _root, UiSprites.PanelBoard,
                new Color(1f, 1f, 1f, LeaderboardView.CardBgAlpha));
            UiKit.Place(_card.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), Vector2.zero,
                new Vector2(width, LeaderboardView.CardH));
            if (_card.sprite == null) Debug.LogWarning("[UI] 排名卡素材缺失：UI/panel-board");

            // 标题「Rankings」：**水平居中**（参考图卡头只有居中标题）。
            // 标题盒 30 高、顶距 6 → 盒下沿 36，离卡头分隔线（40）还有 6（= 口径「卡头下 6」）。
            _title = UiKit.Bold(UiKit.NewText("Title", _root, LeaderboardView.TitleText, LeaderboardView.TitleSize,
                TitleColor, TextAnchor.MiddleCenter));
            UiKit.Place(_title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -6f), new Vector2(LeaderboardView.RowW, 30f));

            // 卡头分隔线：标题下 1px，横向拉满卡内正文宽 272（左右各内缩 14）
            _headerLine = UiKit.NewLine("HeaderLine", _root, HeaderLineColor);
            UiKit.Place(_headerLine.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(LeaderboardView.PadX, -(LeaderboardView.HeaderH - 2f)),
                new Vector2(LeaderboardView.RowW, 1f));
        }
    }

    /// <summary>
    /// 局内实时榜的行内容（8 行）：**单双人共用同一份 300×360 的卡**（全 HUD 只有这一块榜）。
    /// 单人贴屏幕右下角 8 / 8（x 1612..1912、y 712..1072）；双人同一张卡**水平居中于屏幕中线 960**
    /// （x 810..1110）、底边同贴 8，不再有 720 整块底板 / 中缝竖线 / 左右两半的第二份行内容。
    ///
    /// 2026-11-30 第五轮的口径（参考图 = 377×493 的纯 UI 卡）：
    ///   · **尺寸**：360×328 → **300×360**（标题区仍 42、行高 34 → **38**、8 行 304、底内缩 14；
    ///     卡宽 300 − 左右各 14 = 正文 272）；
    ///   · **字号**：标题 20（**居中**）、名次 18 → **17**、名字 / 节数 16 不变；节数文本 = `{长度} 节`；
    ///   · **行内三段**：名次（白，24 宽，右对齐）｜名字（玩家色，150 宽，超宽截断「…」）｜
    ///     节数（**同一个玩家色**，60 宽，右对齐，`24 节`）；参考图的「名字前圆点」整颗删除（节点不建）；
    ///   · **分隔线**：1px、贯通整行宽 272（不是只到文字右沿），颜色极淡；
    ///   · **不透明度 / 描边 / 圆角**：沿用上一轮（CanvasGroup 0.85 + 卡底再乘 0.82，
    ///     panel-board border 28 不换图）。
    ///
    /// 列宽预算（正文 272 = 2 + 24 + 8 + 150 + 28 + 60，间隙合计 38）：
    ///   名次 2..26（24）｜ 名字 34..184（150）｜ 空 28 ｜ 节数 212..272（60，右沿贴正文右沿）。
    /// 名字区 150px 在 16px 字号下可放 8 个汉字（8×16 = 128，还要给「…」留位）；
    /// 真实最长蛇名「黑眼圈蛇」= 4 字 ≈ 64px，实测不截断；更长的名字由
    /// <see cref="UiTexts.FitName"/> 截断成「前 N 字…」，绝不压到节数列。
    /// </summary>
    public sealed class LeaderboardView
    {
        // ------------------------------------------------------------------
        // 卡尺寸（v2 `panel-board`，沿用 Snake2 图，border 28）
        // ------------------------------------------------------------------

        /// <summary>单块卡宽 300（上一轮 360，本轮再收一档；比参考卡 377 更窄）。</summary>
        public const float CardW = 300f;

        /// <summary>标题区高 42（标题 20px + 分隔线 1px + 上下气口）。</summary>
        public const float HeaderH = 42f;

        /// <summary>行高 38（上一轮 34；参考图行偏瘦高）；8 行共 304。</summary>
        public const float RowH = 38f;

        /// <summary>卡内左右内缩 14（正文不压到描边圆角上）。</summary>
        public const float PadX = 14f;

        /// <summary>卡底内缩 14（最后一行下沿 346 → 卡底 360）。</summary>
        public const float PadBottom = 14f;

        /// <summary>行数（= <see cref="HudModel.MaxRows"/>，场上固定 8 条蛇）。</summary>
        public const int MaxRows = HudModel.MaxRows;

        /// <summary>卡高 360 = 标题区 42 + 8 行 × 38 + 底 14（8 行全部排满的整卡高度）。</summary>
        public const float CardH = HeaderH + MaxRows * RowH + PadBottom;

        /// <summary>单人：卡右沿距屏幕右沿 8px（1920 屏上卡左沿 = 1612）。</summary>
        public const float CardRight = 8f;

        /// <summary>卡底距屏幕底沿 8px（1080 屏上卡顶 = 712、卡底 = 1072；单双人同值）。</summary>
        public const float CardBottom = 8f;

        // ------------------------------------------------------------------
        // 不透明度：整块一枚 CanvasGroup，卡底再单独压一点
        // ------------------------------------------------------------------

        /// <summary>整块（卡底 + 文字）统一的 CanvasGroup alpha = 0.85（沿用上一轮）。</summary>
        public const float ContentAlpha = 0.85f;

        /// <summary>
        /// 卡底单独再压的系数 0.82：有效卡底 = 0.85 × 0.82 × 贴图 α0.985 ≈ **0.69**。
        /// 只作用在卡底 Image 的 tint 上，文字不受影响（文字有效 0.80~0.85）。
        /// </summary>
        public const float CardBgAlpha = 0.82f;

        // ------------------------------------------------------------------
        // 字号 / 尺寸
        // ------------------------------------------------------------------

        /// <summary>标题文案（参考图原文，青色的 Rankings 头）。</summary>
        public const string TitleText = "Rankings";

        /// <summary>标题字号 20（居中）。</summary>
        public const int TitleSize = 20;

        /// <summary>名次字号 17（白色；上一轮 18，行高 38 下 17 与参考图比例接近）。</summary>
        public const int RankSize = 17;

        /// <summary>名字 / 节数字号 16（同一个玩家色）。</summary>
        public const int NameSize = 16;

        /// <summary>名次列宽 24（17px 的两三位数也放得下；参考图里名次列最窄）。</summary>
        private const float RankColW = 24f;

        /// <summary>名次列左沿（行内）2：给「1」留一点内缩，又让名次尽量贴左。</summary>
        private const float RankX = 2f;

        /// <summary>名字列左沿（行内）= 2 + 24 + 8 = 34。</summary>
        private const float NameX = 34f;

        /// <summary>名字列宽 150（参考图「名字区 ~150」；16px 下 4 个汉字的真实名字只用 64px）。</summary>
        private const float NameW = 150f;

        /// <summary>名字列右沿 = 34 + 150 = 184。</summary>
        private const float NameRight = NameX + NameW;

        /// <summary>节数列宽 60：实测 `24 节` 16px 粗体 41px、估算 39px；4 位数 `2345 节` 估算 57px，仍放得下。</summary>
        private const float ScoreColW = 60f;

        /// <summary>行宽 272 = 单块宽 300 - 左右各 14。</summary>
        public const float RowW = CardW - PadX * 2f;

        /// <summary>节数列左沿（行内）= 272 - 60 = 212，右沿贴行右沿。</summary>
        private const float ScoreX = RowW - ScoreColW;

        /// <summary>
        /// 名字列宽 = 184 - 34 = **150**（参考图只有「名次 / 名字 / 节数」三段，没有 1P/2P 徽标；
        /// 单双人同一份行内容，名字列宽因此不随人数变化）。
        /// </summary>
        private const float NameColPx = NameRight - NameX;

        /// <summary>名次数字色：**白色**（参考图名次是白的，不再用浅蓝白）。</summary>
        private static readonly Color RankColor = new Color(1f, 1f, 1f, 0.96f);

        /// <summary>行间 1px 分隔线：极淡冷白（参考图线几乎看不见，贯通整行宽）。</summary>
        private static readonly Color DividerColor = new Color(0.750f, 0.880f, 0.950f, 0.14f);

        private sealed class RowWidget
        {
            public int Slot;
            public RectTransform Root;
            /// <summary>行底（Snake2 `row-hud-selected`，只有「自己那一行」显形）。</summary>
            public Image Bg;
            public Text Rank;
            public UiTextSlot RankSlot;
            public Text Name;
            public UiTextSlot NameSlot;
            public Text Score;
            public UiTextSlot ScoreSlot;
            public float NameW;
            public bool Dead;
        }

        private RectTransform _root;
        private Image[] _dividers;     // [0] = 标题下那条；[1..7] = 行间
        private int _picked;
        private readonly RowWidget[] _rows = new RowWidget[MaxRows];

        /// <summary>根节点（行内容的宿主；由 <see cref="Embed"/> 挂进卡壳）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>本帧实际显示的行数（诊断 / 断言用）。</summary>
        public int ShownCount
        {
            get { return _picked; }
        }

        /// <summary>第 slot 行的行高（一律 38；诊断用）。</summary>
        public static float RowHeightAt(int slot)
        {
            return RowH;
        }

        /// <summary>第 slot 行的顶边距卡顶的距离（向下为正）。</summary>
        public static float SlotY(int slot)
        {
            if (slot < 0) slot = 0;
            return HeaderH + slot * RowH;
        }

        /// <summary>n 行时整块内容的高度（含标题区；n = MaxRows 时 = CardH - PadBottom）。</summary>
        public static float ContentH(int rows)
        {
            if (rows < 0) rows = 0;
            if (rows > MaxRows) rows = MaxRows;
            return HeaderH + rows * RowH;
        }

        /// <summary>正文列宽 272（卡宽 − 左右各 14）；布局断言 / 截断测试共用。</summary>
        public static float InnerW
        {
            get { return RowW; }
        }

        /// <summary>名字列宽 150（单双人同宽：参考图的行只有名次 / 名字 / 节数，没有 1P/2P 徽标）。</summary>
        public static float NameColW(bool split)
        {
            return NameColPx;
        }

        /// <summary>节数列左沿（行内）= 212。</summary>
        public static float ScoreColX
        {
            get { return ScoreX; }
        }

        // ------------------------------------------------------------------
        // 单人 / 双人的横向摆位（HudView 与离线断言共用这一份，别处不许再算）
        //
        //   单人：卡右沿贴屏幕右沿 8 → 卡 x 1612..1912，y 712..1072
        //   双人：**同一张 300 宽的卡，水平居中于屏幕中线 960**（x 810..1110，中心 x = 960），
        //         底边同样贴屏底 8 → y 712..1072；不再有 720 整块 / 中缝竖线 / 左右两半。
        //   两块都不越界：1P 右沿 1912 = 1920 - 8；双人两侧各留 810，中心正好 960。
        // ------------------------------------------------------------------

        /// <summary>卡壳的横向锚点（Canvas 归一化 x）：单人 = 屏幕右沿 1.0；双人 = 屏幕中线 0.5。</summary>
        public static float CardAnchorX(bool split)
        {
            return split ? 0.5f : 1f;
        }

        /// <summary>卡壳的横向轴心：单人 1（卡右沿贴锚点）、双人 0.5（整卡以屏幕中线为轴 → 810..1110）。</summary>
        public static float CardPivotX(bool split)
        {
            return split ? 0.5f : 1f;
        }

        /// <summary>卡壳锚点到卡边的横向偏移：单人 -<see cref="CardRight"/>（-8）、双人 0（居中）。</summary>
        public static float CardOffsetX(bool split)
        {
            return split ? 0f : -CardRight;
        }

        /// <summary>
        /// 名次行右沿相对同一条锚点的偏移（若卡头还显示名次读数时用；本轮卡头只留居中标题，见 HudView）：
        /// 单人 = -(8 + 14) = -22；双人 = 300 × 0.5 - 14 = +136。
        /// </summary>
        public static float RankOffsetX(bool split)
        {
            return split ? CardW * 0.5f - PadX : -(CardRight + PadX);
        }

        /// <summary>名次行的横向锚点：单人贴屏右沿 1.0；双人以屏幕中线 0.5 为基准。</summary>
        public static float RankAnchorX(bool split)
        {
            return split ? 0.5f : 1f;
        }

        /// <summary>建 8 行内容（不含卡底 / CanvasGroup / 标题；单双人共用这一份）。</summary>
        public void BuildRows(RectTransform parent, string name)
        {
            _root = UiKit.NewRect(name, parent);
            _root.sizeDelta = new Vector2(CardW, CardH);

            // 行间 7 条分隔线：**1px、横向拉满正文宽 272**（`RowLine` 用纯白 1px 线，颜色极淡）；
            // 卡头那条由卡壳画（同样 1px、同样颜色）。
            _dividers = new Image[MaxRows];
            for (int i = 1; i < MaxRows; i++)
            {
                Image line = UiKit.NewLine("RowLine" + i, _root, DividerColor);
                UiKit.Place(line.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(PadX, -(HeaderH + i * RowH)), new Vector2(RowW, 1f));
                _dividers[i] = line;
            }

            for (int i = 0; i < MaxRows; i++) _rows[i] = BuildRow(_root, i);

            _picked = 0;
            SetSplit(false);
        }

        /// <summary>把行内容挂到卡壳的左上角（局部坐标 0；单双人同一份，全 HUD 只有一份行内容）。</summary>
        public void Embed(RectTransform host)
        {
            if (_root == null || host == null) return;
            if (_root.parent != host) _root.SetParent(host, false);
            UiKit.Place(_root, new Vector2(0f, 1f), new Vector2(0f, 1f),
                Vector2.zero, new Vector2(CardW, CardH));
        }

        /// <summary>
        /// 单人 / 双人切换：行内容单双人同一份（名字列宽恒 150，不建 1P/2P 徽标 —— 参考图没有徽标），
        /// 这里只把名字脏检查清掉，保证换人那一刻用当前列宽重新排一次截断结果。
        /// </summary>
        public void SetSplit(bool split)
        {
            for (int i = 0; i < MaxRows; i++)
            {
                RowWidget w = _rows[i];
                if (w == null) continue;
                w.NameW = NameColPx;
                UiKit.Place(w.Name.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(NameX, 0f), new Vector2(w.NameW, RowH));
                w.NameSlot.Reset();
            }
        }

        /// <summary>建一行（锚卡右上、轴心右上，y = -(标题区 + slot × 行高)）。</summary>
        private static RowWidget BuildRow(RectTransform parent, int slot)
        {
            RowWidget w = new RowWidget();
            w.Slot = slot;

            w.Root = UiKit.NewRect("Row" + slot, parent);
            UiKit.Place(w.Root, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-PadX, -SlotY(slot)), new Vector2(RowW, RowH));

            // 行底：Snake2 `row-hud-selected`（只有「自己那一行」显形）。行高 38 < 贴图上下切片 44，
            // 所以让 UiArt.FitSlicedHeight 把整块贴图等比缩到 38/54（切片 22→~19.9），圆角不变形。
            Sprite rowSkin = UiSprites.RowHudSelected;   // 关掉 Snake2 时为 null → 不建行底
            w.Bg = rowSkin == null ? null : UiKit.NewNine("Bg", w.Root, rowSkin, Color.white);
            if (w.Bg != null)
            {
                UiKit.Stretch(w.Bg.rectTransform);
                w.Bg.raycastTarget = false;
                UiArt.FitSlicedHeight(w.Bg, RowH);
                UiKit.SetActive(w.Bg, false);
            }

            // 名次：右对齐（**白**，17px）
            w.Rank = UiKit.Bold(UiKit.NewText("Rank", w.Root, "-", RankSize, RankColor, TextAnchor.MiddleRight));
            UiKit.Place(w.Rank.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(RankX, 0f), new Vector2(RankColW, RowH));
            w.RankSlot = new UiTextSlot(w.Rank);

            // 名字（左对齐；颜色 = 玩家色，超宽截断「…」）——**名字前不再建圆点节点，也不建 1P/2P 徽标**
            w.NameW = NameColPx;
            w.Name = UiKit.NewText("Name", w.Root, string.Empty, NameSize, Color.white, TextAnchor.MiddleLeft);
            UiKit.Place(w.Name.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(NameX, 0f), new Vector2(w.NameW, RowH));
            w.NameSlot = new UiTextSlot(w.Name);

            // 节数（右对齐、右沿贴行右沿 272 → 单人离屏幕右边 8 + 14 = 22；颜色与名字相同）
            w.Score = UiKit.Bold(UiKit.NewText("Score", w.Root, string.Empty, NameSize, Color.white,
                TextAnchor.MiddleRight));
            UiKit.Place(w.Score.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                Vector2.zero, new Vector2(ScoreColW, RowH));
            w.ScoreSlot = new UiTextSlot(w.Score);
            return w;
        }

        /// <summary>每帧刷新（8 行全显示，行数只随 roster 条数变）。</summary>
        public void Tick(HudModel model)
        {
            if (_root == null || model == null) return;

            int n = model.RowCount < MaxRows ? model.RowCount : MaxRows;
            if (n != _picked)
            {
                _picked = n;
                // 行间分隔线跟着行数走：第 i 条只在「第 i 行下面还有一行」时出现
                for (int i = 1; i < MaxRows; i++) UiKit.SetActive(_dividers[i], i < n);
            }

            for (int s = 0; s < MaxRows; s++)
            {
                RowWidget w = _rows[s];
                bool show = s < n;
                UiKit.SetActive(w.Root, show);
                if (!show) continue;

                HudRow row = model.Rows[s];
                bool self = ResultText.IsSelf(MakeRankRow(row), model.PlayerCount);
                bool dead = !row.Alive;
                float alpha = dead ? 0.45f : 1f;

                w.RankSlot.SetInt(row.Rank);
                if (w.NameSlot.SetText(row.Name))
                {
                    // 名字超宽截断成「角色名…」，绝不溢出到右边的节数列
                    w.Name.text = UiTexts.FitName(row.Name, w.NameW - 4f, NameSize);
                }
                // 名字与节数 = **同一个玩家色**（参考图里一段文字一种颜色；本工程的「玩家色」来自 row.Color）
                Color player = row.Color;
                player.a = alpha;
                w.ScoreSlot.SetColor(player);
                if (w.Name.color != player) w.Name.color = player;

                // 节数：`{长度} 节`（存活；数字与「节」之间留一格空格）/「复活中」（死亡）。
                // 两套写法共用同一个 UiTextSlot → 切回存活时必须先 Reset，否则 SetInt 的脏检查会
                // 认为「还是上次那个长度」而不重写（实测会一直停在「复活中」）。
                if (w.Dead != dead)
                {
                    w.Dead = dead;
                    w.ScoreSlot.Reset();
                }
                w.ScoreSlot.SetLength(row.Length, !dead);

                // 自己那一行加行底（row-hud-selected）；死亡行连带压暗一档（与文字的 0.45 同一档）
                if (w.Bg != null)
                {
                    UiKit.SetActive(w.Bg, self);
                    Color bg = Color.white;
                    bg.a = dead ? 0.45f : 1f;
                    w.Bg.color = bg;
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
            _scratch.Swallows = row.Swallows;
            _scratch.Deaths = row.Deaths;
            _scratch.Alive = row.Alive;
            return _scratch;
        }
    }
}
