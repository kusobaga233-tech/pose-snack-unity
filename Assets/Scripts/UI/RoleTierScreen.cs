using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Core;

namespace PoseSnake.UI
{
    /// <summary>
    /// 角色段位榜（选模式页「角色段位」进来；用户 2026-11-26 新增的一屏，只读）。
    /// 玩法职责：
    ///   · 把 <see cref="IdentityService.Roles"/> 的**全部角色**按段位从高到低列出来
    ///     （同段位按分数降序），每行 = Ø56 头像 + 昵称 + 段位名 + 分数 + （满级时）星级 <c>7★</c>；
    ///   · 分数**只读**：每个角色读 <c>poseSnakeDemon.&lt;accountId&gt;.&lt;userId&gt;.*</c> 那 5 个键
    ///     （<see cref="DemonSave.LoadScope"/>，与结算写盘同一份口径），本屏绝不写档、也绝不改座位绑定；
    ///   · **游客不列入**：账号没有角色（未登录 / 账号下 0 个角色）时只给一句居中的
    ///     「当前为游客，无角色档案」，列表整块不出现；
    ///   · **只读**：行本身不可聚焦（不是 Selectable），整屏唯一可聚焦控件是底部「返回」
    ///     （<see cref="UiNavSpec.RoleTierBack"/>，默认焦点，四向显式边界，见 <see cref="UiNavSpec.BuildRoleTier"/>）；
    ///   · 头像走 <see cref="UiArt.AvatarCache"/>：异步加载、2s 超时回退 `UI/avatar-default`，**不阻塞本屏**。
    /// 升序 / 降序口径：段位 = <see cref="DemonProfile.Tier"/>（= max(按分数派生, 到达过的最高段位)），
    /// 所以"段位降序"与"分数降序"在绝大多数情况下一致，**保底夹过的高段位**（低分高段）会排在分数更高的下一段之前 ——
    /// 这是用户口径「按段位降序（同段位按分数降序）」的直接结果，不是 bug。
    /// 坐标系 = 设计稿 1920×1080（左上原点、y 向下），全部几何常量在 <see cref="UiArt"/>。
    /// </summary>
    public sealed class RoleTierScreen
    {
        /// <summary>一行角色的读数（排序用；Role 非空）。</summary>
        private struct RowData
        {
            public RoleRef Role;
            public int Tier;
            public int Points;
        }

        /// <summary>一行控件（预建 <see cref="UiArt.RoleTierMaxRows"/> 行，按需显示 / 复用）。</summary>
        private sealed class RowView
        {
            public RectTransform Root;
            public Image Bg;
            public Image AvatarBg;
            public Image AvatarImage;
            public Text Name;
            public Text Tier;
            public Text Points;
            public Text Stars;

            // ---- 每帧比对用（值没变就不重设 sprite / 文字，避免 GC 与无谓的网格重建）----
            public long UserId;
            public string AvatarUri;
            public int TierValue = -1;
            public int PointsValue = -1;
            public Sprite AvatarSprite;
        }

        private RectTransform _root;
        private RectTransform _rowsRoot;
        private RowView[] _rows;
        private Text _empty;
        private Text _footnote;
        private Button _back;
        private bool _built;
        private bool _visible;

        /// <summary>底部「返回」（遥控器 OK / 鼠标点击 / 返回键三条路都回选模式页）。</summary>
        public event Action BackRequested;

        /// <summary>根节点（铺满屏幕）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>是否显示中。</summary>
        public bool Visible
        {
            get { return _visible; }
        }

        /// <summary>最近一次 Show 列出来的角色数（诊断 / 断言用；空态 = 0）。</summary>
        public int RowCount
        {
            get { return _rowCount; }
        }

        private int _rowCount;

        // ------------------------------------------------------------------
        // 建屏
        // ------------------------------------------------------------------

        /// <summary>
        /// 建整屏（父节点 = Canvas 根，建在选模式页之上）。nav 非空时注册唯一控件 <see cref="UiNavSpec.RoleTierBack"/>
        /// 并落一次显式导航；行控件一律不注册（只读）。
        /// </summary>
        public void Build(RectTransform parent, UiNav nav)
        {
            _root = UiKit.NewRect("RoleTier", parent);
            UiKit.Stretch(_root);

            // 背景沿用选模式页那张深蓝菜单底 + 一层薄暗幕：这一屏只是"看数据"，不做第二套视觉
            Image bg = UiKit.NewImage("Bg", _root, UiSprites.BgMenu, Color.white);
            UiKit.Stretch(bg.rectTransform);

            Image scrim = UiKit.NewImage("Scrim", _root, null, new Color(0.010f, 0.024f, 0.042f, 0.55f));
            UiKit.Stretch(scrim.rectTransform);
            scrim.raycastTarget = true;

            Text title = UiKit.NewText("Title", _root, UiTexts.RoleTierTitle, UiArt.RoleTierTitleFontSize,
                UiArt.TextPrimary, TextAnchor.MiddleCenter);
            UiKit.Bold(title);
            UiKit.AddShadow(title, new Color(0f, 0f, 0f, 0.7f), 2f);
            UiArt.PlaceScreen(title.rectTransform, UiArt.RoleTierTitleBox);

            Text sub = UiKit.NewText("Sub", _root, UiTexts.RoleTierSub, UiArt.RoleTierSubFontSize,
                UiArt.TextSecondary, TextAnchor.MiddleCenter);
            UiArt.PlaceScreen(sub.rectTransform, UiArt.RoleTierSubBox);

            _rowsRoot = UiKit.NewRect("Rows", _root);
            UiKit.Stretch(_rowsRoot);
            _rows = new RowView[UiArt.RoleTierMaxRows];
            for (int i = 0; i < _rows.Length; i++) _rows[i] = BuildRow(i);

            // 空态：账号无角色 / 未登录（游客）时居中一句；列表整块不出现。
            _empty = UiKit.NewText("Empty", _root, UiTexts.RoleTierEmpty, UiArt.RoleTierEmptyFontSize,
                UiArt.TextSecondary, TextAnchor.MiddleCenter);
            UiKit.Bold(_empty);
            UiArt.PlaceScreen(_empty.rectTransform, UiArt.RoleTierEmptyBox);
            UiKit.SetActive(_empty, false);

            _footnote = UiKit.NewText("Footnote", _root, string.Empty, UiArt.RoleTierFootnoteFontSize,
                UiArt.TextSecondary, TextAnchor.MiddleCenter);
            UiArt.PlaceScreen(_footnote.rectTransform, UiArt.RoleTierFootnoteBox);
            UiKit.SetActive(_footnote, false);

            // 底部「返回」：整屏唯一可聚焦控件（默认焦点）。**统一按钮皮**（暂停页胶囊，2026-11-30）。
            _back = UiKit.NewButton("Back", _root, UiTexts.RoleTierBack, UiArt.RoleTierBackFontSize,
                new Color(0.031f, 0.078f, 0.141f, 0.92f), UiArt.TextPrimary);
            UiArt.PlaceScreen((RectTransform)_back.transform, UiArt.RoleTierBackBox);
            Image backImg = _back.targetGraphic as Image;
            if (backImg != null)
            {
                UiKit.SkinButton(backImg);
            }
            Text backLabel = _back.GetComponentInChildren<Text>();
            if (backLabel != null) backLabel.color = UiArt.TextPrimary;
            _back.onClick.AddListener(RequestBack);
            if (nav != null) nav.BindButton(UiScreenId.RoleTier, UiNavSpec.RoleTierBack, _back);
            if (nav != null) nav.Commit(UiScreenId.RoleTier);

            _built = true;
            Hide();
        }

        /// <summary>建一行（只在 Build 时建一次；之后只改显示 / 文字 / sprite）。</summary>
        private RowView BuildRow(int index)
        {
            RowView row = new RowView();
            row.Root = UiKit.NewRect("Row" + index, _rowsRoot);
            UiArt.PlaceScreen(row.Root, 510f, UiArt.RoleTierRowTopY + index * (UiArt.RoleTierRowH + UiArt.RoleTierRowGap),
                UiArt.RoleTierRowW, UiArt.RoleTierRowH);

            // 行底：chip 九宫格（深蓝胶囊），不接收点击（整行只读）
            row.Bg = UiKit.NewImage("Bg", row.Root, UiSprites.Chip, new Color(0.055f, 0.10f, 0.165f, 0.94f));
            UiKit.NineSlice(row.Bg, UiSprites.Chip, new Vector4(24f, 24f, 24f, 24f));
            UiKit.Stretch(row.Bg.rectTransform);
            row.Bg.raycastTarget = false;

            // 头像 Ø56：灰底圆 + 头像图。圆是烘在贴图里的（UiArt.AvatarCache.MakeRound），不用 UGUI Mask
            // （Mask 按网格裁切、不按 alpha 裁圆，套上去会得到方头像 + 圆环）。
            row.AvatarBg = UiKit.NewImage("AvatarBg", row.Root, UiKit.CircleSprite(), UiArt.ReadyAvatarBg);
            row.AvatarBg.raycastTarget = false;
            UiKit.Place(row.AvatarBg.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(UiArt.RoleTierAvatarLeft, 0f),
                new Vector2(UiArt.RoleTierAvatarSize, UiArt.RoleTierAvatarSize));

            row.AvatarImage = UiKit.NewImage("Avatar", row.Root, null, Color.white);
            row.AvatarImage.preserveAspect = true;
            row.AvatarImage.raycastTarget = false;
            UiKit.Place(row.AvatarImage.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(UiArt.RoleTierAvatarLeft, 0f),
                new Vector2(UiArt.RoleTierAvatarSize, UiArt.RoleTierAvatarSize));

            float nameX = UiArt.RoleTierAvatarLeft + UiArt.RoleTierAvatarSize + 16f;   // 18 + 56 + 16 = 90
            row.Name = UiKit.NewText("Name", row.Root, string.Empty, UiArt.RoleTierNameFontSize,
                UiArt.TextPrimary, TextAnchor.MiddleLeft);
            UiKit.Bold(row.Name);
            UiKit.Place(row.Name.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(nameX, 0f), new Vector2(UiArt.RoleTierNameW, 28f));

            row.Tier = UiKit.NewText("Tier", row.Root, string.Empty, UiArt.RoleTierTierFontSize,
                UiArt.TextAccent, TextAnchor.MiddleLeft);
            UiKit.Bold(row.Tier);
            UiKit.Place(row.Tier.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(nameX + UiArt.RoleTierNameW + 16f, 0f), new Vector2(160f, 30f));

            row.Points = UiKit.NewText("Points", row.Root, string.Empty, UiArt.RoleTierPointsFontSize,
                UiArt.TextSecondary, TextAnchor.MiddleRight);
            UiKit.Place(row.Points.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-160f, 0f), new Vector2(180f, 26f));

            row.Stars = UiKit.NewText("Stars", row.Root, string.Empty, UiArt.RoleTierPointsFontSize,
                UiArt.DemonGrandStarInk, TextAnchor.MiddleRight);
            UiKit.Bold(row.Stars);
            UiKit.Place(row.Stars.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-20f, 0f), new Vector2(130f, 26f));

            UiKit.SetActive(row.Root, false);
            return row;
        }

        // ------------------------------------------------------------------
        // 显示 / 隐藏
        // ------------------------------------------------------------------

        /// <summary>
        /// 显示（每次进屏都重读角色表与分数：上一局刚结算过，榜必须是最新的）。
        /// 排序 = 段位降序 → 分数降序 → userId 升序（同分同段的稳定顺序）。
        /// </summary>
        public void Show()
        {
            if (!_built) return;
            _visible = true;
            UiKit.SetActive(_root, true);

            List<RowData> list = ReadRows();
            _rowCount = list.Count;

            int shown = list.Count > _rows.Length ? _rows.Length : list.Count;
            for (int i = 0; i < _rows.Length; i++)
            {
                RowView row = _rows[i];
                bool on = i < shown;
                UiKit.SetActive(row.Root, on);
                if (!on)
                {
                    row.UserId = 0L;
                    row.AvatarUri = null;
                    row.AvatarSprite = null;
                    row.TierValue = -1;
                    row.PointsValue = -1;
                    continue;
                }
                ApplyRow(row, i, list[i]);
            }

            bool hasRows = shown > 0;
            UiKit.SetActive(_empty, !hasRows);
            if (!hasRows) _empty.text = UiTexts.RoleTierEmpty;

            // 最多 7 行（UiArt.RoleTierMaxRows）：超出只给一行脚注（滚动版后续再做），绝不把行压到「返回」按钮上。
            if (RowCountOverflow(list.Count))
            {
                _footnote.text = UiTexts.RoleTierMorePrefix + UiFormat.Int(list.Count - shown) + UiTexts.RoleTierMoreSuffix;
                UiKit.SetActive(_footnote, true);
            }
            else
            {
                UiKit.SetActive(_footnote, false);
            }

            Debug.Log("[RoleTier] 角色段位榜：角色 " + _rowCount + " 个（显示 " + shown + " 行）"
                + (hasRows ? " · 排序=段位↓ 分数↓" : " · 空态：当前为游客，无角色档案"));
            for (int i = 0; i < shown; i++)
            {
                Debug.Log("[RoleTier] 第" + (i + 1) + "行 " + list[i].Role.DisplayName
                    + "(userId=" + list[i].Role.UserId + ") · 段位=" + DemonTier.NameOf(list[i].Tier)
                    + " · 分数=" + list[i].Points
                    + (IsFullTier(list[i].Tier) ? " · 星级=" + DemonScore.Stars(list[i].Points) : string.Empty)
                    + " · 头像=" + (string.IsNullOrEmpty(list[i].Role.AvatarUri) ? "<无>" : list[i].Role.AvatarUri));
            }
        }

        /// <summary>隐藏（返回选模式页 / 回主页 / 进准备）。</summary>
        public void Hide()
        {
            _visible = false;
            if (_root != null) UiKit.SetActive(_root, false);
        }

        /// <summary>每帧：收头像异步结果 + 刷新本屏可见行的头像 / 分数（显示时才调，由 UiRoot 驱动）。</summary>
        public void Tick(float realDt)
        {
            if (!_visible || _rows == null) return;
            UiArt.AvatarCache.Pump();
            for (int i = 0; i < _rows.Length; i++)
            {
                RowView row = _rows[i];
                if (row.Root == null || !row.Root.gameObject.activeSelf) continue;
                RefreshAvatar(row);
            }
        }

        /// <summary>返回（按钮 / 返回键同一个出口）：只抛事件，界面切换由 UiRoot 做。</summary>
        public void RequestBack()
        {
            if (!_built || !_visible) return;
            Debug.Log("[Nav] 角色段位榜 → 返回选择模式");
            if (BackRequested != null) BackRequested();
        }

        // ------------------------------------------------------------------
        // 数据 → 行
        // ------------------------------------------------------------------

        /// <summary>
        /// 读全部角色 + 各自分数并排序。**游客不列入**：账号没有角色 / 未登录 → 空表（界面走空态）。
        /// 分数只读 <see cref="DemonSave.LoadScope"/>（与结算写盘同一份键），本方法不写任何档。
        /// </summary>
        private static List<RowData> ReadRows()
        {
            List<RowData> list = new List<RowData>(4);
            Identity account = IdentityService.Current;
            RoleRef[] roles = IdentityService.Roles;
            if (account == null || roles == null || roles.Length == 0) return list;

            IDemonStore disk = new PlayerPrefsDemonStore();
            for (int i = 0; i < roles.Length; i++)
            {
                RoleRef role = roles[i];
                if (role == null || !role.IsBound) continue;   // 游客（userId ≤ 0）不列入
                string scope = DemonSave.ScopeOf(account.AccountId, role.UserId);
                DemonProfile profile = string.IsNullOrEmpty(scope) ? null : DemonSave.LoadScope(disk, scope);
                RowData d = new RowData();
                d.Role = role;
                d.Tier = profile != null ? DemonTier.Clamp(profile.Tier) : 0;
                d.Points = profile != null && profile.Points > 0 ? profile.Points : 0;
                list.Add(d);
            }
            list.Sort(CompareRows);
            return list;
        }

        /// <summary>段位降序 → 分数降序 → userId 升序（稳定、可重复）。</summary>
        private static int CompareRows(RowData a, RowData b)
        {
            if (a.Tier != b.Tier) return b.Tier - a.Tier;
            if (a.Points != b.Points) return b.Points - a.Points;
            long ua = a.Role != null ? a.Role.UserId : 0L;
            long ub = b.Role != null ? b.Role.UserId : 0L;
            return ua.CompareTo(ub);
        }

        /// <summary>满级（烛龙 = 没有下一段）才显示星级。</summary>
        private static bool IsFullTier(int tier)
        {
            return DemonTier.NextThresholdOf(DemonTier.Clamp(tier)) <= 0;
        }

        private static bool RowCountOverflow(int count)
        {
            return count > UiArt.RoleTierMaxRows;
        }

        /// <summary>把一行数据写进一行控件（文字只写一次；头像交给 <see cref="RefreshAvatar"/> 异步刷）。</summary>
        private static void ApplyRow(RowView row, int index, RowData data)
        {
            if (row == null) return;
            RoleRef role = data.Role;
            row.UserId = role != null ? role.UserId : 0L;
            row.AvatarUri = role != null ? role.AvatarUri : null;
            row.AvatarSprite = null;
            row.TierValue = data.Tier;
            row.PointsValue = data.Points;

            string name = role != null ? role.DisplayName : string.Empty;
            row.Name.text = UiTexts.FitName(name, UiArt.RoleTierNameW - 6f, UiArt.RoleTierNameFontSize);
            row.Name.color = index == 0 ? UiArt.TextAccent : UiArt.TextPrimary;

            row.Tier.text = DemonTier.NameOf(data.Tier);
            row.Tier.color = UiArt.DemonTierColor(data.Tier);
            row.Points.text = UiTexts.RoleTierPoints(data.Points);

            bool full = IsFullTier(data.Tier);
            int stars = full ? DemonScore.Stars(data.Points) : 0;
            row.Stars.text = stars > 0 ? UiTexts.RoleTierStars(stars) : string.Empty;
            UiKit.SetActive(row.Stars, stars > 0);
            row.Stars.color = UiArt.DemonGrandStarInk;

            RefreshAvatar(row);
        }

        /// <summary>
        /// 刷新一行头像：AvatarUri → 异步结果；没有 / 未回来 / 失败 → 默认头像；默认头像也缺失 → 灰底圆（无图）。
        /// **已在加载中的 uri 每帧只做一次字符串比较**，不会重复发起请求。
        /// </summary>
        private static void RefreshAvatar(RowView row)
        {
            if (row == null || row.AvatarImage == null) return;

            Sprite sprite = null;
            if (!string.IsNullOrEmpty(row.AvatarUri)) sprite = UiArt.AvatarCache.Get(row.AvatarUri);
            if (sprite == null) sprite = UiArt.AvatarCache.Default;
            if (row.AvatarSprite == sprite) return;

            row.AvatarSprite = sprite;
            row.AvatarImage.sprite = sprite;
            UiKit.SetActive(row.AvatarImage, sprite != null);
            if (row.AvatarBg != null)
            {
                row.AvatarBg.color = sprite != null ? UiArt.ReadyAvatarBg : UiArt.ReadyAvatarPlaceholderBg;
            }
        }
    }
}
