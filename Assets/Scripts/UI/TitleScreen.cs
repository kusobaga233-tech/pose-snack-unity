using System;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Input;
using PoseSnake.Presentation;

namespace PoseSnake.UI
{
    /// <summary>
    /// 标题页：品牌条（MOTION ARENA / TV EDITION）、标题、副标题、四枚徽章、人数选择、
    /// 「开始游戏 / 先用方向键玩」、角色步进器（←/→ 换角色，OK 下一个）、资源预取进度行、
    /// 三行 fineprint、底部按键提示、折叠的「玩法与操作说明」。
    /// 玩法职责：首屏只回答两个问题 —— 这是什么、几个人玩；其余说明全部收进折叠区，不挡路（GDD 2.3-I / 5.1-I）。
    /// 文案与 index.html 逐条对应（见 docs/UI_NOTES.md 的对照表）；开始按钮的文字由 Boot 通过 SetStartLabel 驱动
    /// （开始游戏 / 取消启动 / 重新尝试 / 已就绪）。
    /// </summary>
    public sealed class TitleScreen
    {
        private sealed class PlayerButton
        {
            public RectTransform Root;
            public Image Bg;
            public Image Border;
            public Image Accent;
            public Text Mark;
            public Text Title;
            public Text Sub;
            public int Count;
        }

        private RectTransform _root;
        private RectTransform _panel;
        private PlayerButton[] _players;
        private Button _start;
        private Text _startLabel;
        private Button _keyboard;
        private Button _skinButton;
        private Text _skinLabel;
        private RectTransform _assetRow;
        private Text _assetText;
        private Text _hint;
        private RectTransform _rulesContent;
        private Text _rulesMark;
        private Text _subtitle;
        private int _playerCount = 1;
        private bool _rulesOpen;

        /// <summary>人数按钮被点（1 / 2）。</summary>
        public event Action<int> PlayerCountChosen;

        /// <summary>「开始游戏」被点（启动体感）。</summary>
        public event Action StartRequested;

        /// <summary>「先用方向键玩」被点。</summary>
        public event Action KeyboardRequested;

        /// <summary>折叠区开合变化。</summary>
        public event Action<bool> RulesToggled;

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
            _root = UiKit.NewRect("Title", parent);
            UiKit.Stretch(_root);

            Image scrim = UiKit.NewImage("Scrim", _root, null, new Color(0.02f, 0.035f, 0.07f, 0.72f));
            UiKit.Stretch(scrim.rectTransform);
            scrim.raycastTarget = true;

            _panel = UiKit.NewRect("Panel", _root);
            _panel.anchorMin = new Vector2(0.5f, 1f);
            _panel.anchorMax = new Vector2(0.5f, 1f);
            _panel.pivot = new Vector2(0.5f, 1f);
            _panel.anchoredPosition = new Vector2(0f, -56f);
            _panel.sizeDelta = new Vector2(UiLayout.TitlePanelW, 720f);
            Image panelBg = UiKit.NewPanel("PanelBg", _panel, new Color(0.024f, 0.052f, 0.09f, 0.96f));
            UiKit.Stretch(panelBg.rectTransform);
            Image panelBorder = UiKit.NewPanel("PanelBorder", _panel, new Color(0.337f, 0.910f, 1f, 0.5f));
            UiKit.Stretch(panelBorder.rectTransform);
            Image panelInner = UiKit.NewImage("PanelInner", panelBorder.transform, null, new Color(0.024f, 0.052f, 0.09f, 0.97f));
            UiKit.Stretch(panelInner.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);
            Image topLine = UiKit.NewLine("TopLine", _panel, UiKit.Lime);
            UiKit.PlaceTopStretch(topLine.rectTransform, 0f, 3f);

            BuildHero();
            BuildBadges();
            BuildPlayerSelect(nav);
            BuildActions(nav);
            BuildSkinButton(nav);
            BuildFineprint();
            BuildRules(nav);

            SetPlayerCount(1);
            if (nav != null) nav.Commit(UiScreenId.Title);
            Hide();
        }

        private void BuildHero()
        {
            RectTransform brand = UiKit.NewRect("Brand", _panel);
            UiKit.Place(brand, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(360f, 28f));
            Image pill = UiKit.NewPanel("Pill", brand, new Color(0.05f, 0.12f, 0.10f, 0.9f));
            UiKit.Place(pill.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-66f, 0f), new Vector2(158f, 26f));
            Image pillBorder = UiKit.NewPanel("PillBorder", pill.transform, new Color(0.71f, 1f, 0.34f, 0.65f));
            UiKit.Stretch(pillBorder.rectTransform);
            Image pillInner = UiKit.NewImage("PillInner", pillBorder.transform, null, new Color(0.05f, 0.12f, 0.10f, 1f));
            UiKit.Stretch(pillInner.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);
            Text tag = UiKit.NewText("Tag", pill.transform, UiTexts.BrandTag, 12, UiKit.Lime, TextAnchor.MiddleCenter);
            UiKit.Stretch(tag.rectTransform);
            Text ver = UiKit.NewText("Ver", brand, UiTexts.BrandVersion, 12, new Color(0.62f, 0.78f, 0.88f, 0.8f), TextAnchor.MiddleLeft);
            UiKit.Place(ver.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(18f, 0f), new Vector2(130f, 22f));

            Image logo = UiKit.NewImage("LogoDot", _panel, UiKit.RoundSprite(3), UiKit.Lime);
            UiKit.Place(logo.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-162f, -72f), new Vector2(16f, 16f));
            Text title = UiKit.NewText("Title", _panel, UiTexts.Title, 58, Color.Lerp(UiKit.Lime, UiKit.Cyan, 0.32f), TextAnchor.MiddleCenter);
            UiKit.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(8f, -56f), new Vector2(700f, 66f));
            UiKit.Bold(title);
            UiKit.AddShadow(title, new Color(0f, 0f, 0f, 0.7f), 2.5f);

            _subtitle = UiKit.NewText("Subtitle", _panel, UiTexts.SubtitleSingle, 14, new Color(0.77f, 0.89f, 0.95f, 0.85f), TextAnchor.MiddleCenter);
            UiKit.Place(_subtitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -126f), new Vector2(760f, 22f));
        }

        private void BuildBadges()
        {
            RectTransform row = UiKit.NewRect("Badges", _panel);
            UiKit.Place(row, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -158f), new Vector2(632f, 34f));
            for (int i = 0; i < 4; i++)
            {
                Image badge = UiKit.NewPanel("Badge" + i, row, new Color(0.337f, 0.910f, 1f, 0.07f));
                UiKit.Place(badge.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(i * 158f, 0f), new Vector2(150f, 32f));
                Image left = UiKit.NewLine("Accent", badge.transform, UiKit.Cyan);
                UiKit.Place(left.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, 32f));
                Text value = UiKit.NewText("V", badge.transform, UiTexts.BadgeValue[i], 13, UiKit.Lime, TextAnchor.MiddleLeft);
                UiKit.Place(value.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(72f, 22f));
                Text label = UiKit.NewText("L", badge.transform, UiTexts.BadgeLabel[i], 11, new Color(0.78f, 0.90f, 0.96f, 0.8f), TextAnchor.MiddleLeft);
                UiKit.Place(label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(78f, 0f), new Vector2(64f, 22f));
            }
        }

        private void BuildPlayerSelect(UiNav nav)
        {
            Text label = UiKit.NewText("PlayerLabel", _panel, UiTexts.PlayerCountLabel, 12, new Color(0.59f, 0.80f, 0.90f, 0.8f), TextAnchor.MiddleCenter);
            UiKit.Place(label.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -206f), new Vector2(300f, 20f));

            _players = new PlayerButton[2];
            for (int i = 0; i < 2; i++)
            {
                PlayerButton b = new PlayerButton();
                b.Count = i + 1;
                b.Root = UiKit.NewRect("Player" + b.Count, _panel);
                // 尺寸/间距对齐参照项目 ModelForm 的模式按钮（342×138 + 60 间距，比例 2.48:1）：
                // 我们是 400×108（3.7:1）+ 36 间距 —— 在 980 面板里放得下，又比原来的 438×78 更"卡片"。
                float x = i == 0 ? -218f : 218f;
                UiKit.Place(b.Root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(x, -232f), new Vector2(400f, 108f));
                b.Bg = UiKit.NewPanel("Bg", b.Root, new Color(0.06f, 0.14f, 0.22f, 0.7f));
                UiKit.Stretch(b.Bg.rectTransform);
                b.Bg.raycastTarget = true;
                b.Border = UiKit.NewPanel("Border", b.Bg.transform, new Color(0.337f, 0.910f, 1f, 0.25f));
                UiKit.Stretch(b.Border.rectTransform);
                Image inner = UiKit.NewImage("Inner", b.Border.transform, null, new Color(0.04f, 0.10f, 0.16f, 0.95f));
                UiKit.Stretch(inner.rectTransform, 2f, 2f, 2f, 2f);
                // 选中态参照原作 button 里的 selected 覆盖层：左侧亮条 + 右上角对勾（我们只用自己的配色）
                b.Accent = UiKit.NewImage("Accent", b.Root, null, new Color(0.337f, 0.910f, 1f, 0.55f));
                UiKit.Place(b.Accent.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(4f, 108f));
                b.Mark = UiKit.Bold(UiKit.NewText("Mark", b.Root, "✓", 18, UiKit.Lime, TextAnchor.MiddleRight));
                UiKit.Place(b.Mark.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-16f, -12f), new Vector2(28f, 24f));
                b.Title = UiKit.Bold(UiKit.NewText("Title", b.Root, b.Count == 1 ? UiTexts.PlayerOneTitle : UiTexts.PlayerTwoTitle,
                    22, new Color(0.86f, 0.94f, 0.99f, 1f), TextAnchor.MiddleCenter));
                UiKit.Place(b.Title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(300f, 30f));
                b.Sub = UiKit.NewText("Sub", b.Root, b.Count == 1 ? UiTexts.PlayerOneSub : UiTexts.PlayerTwoSub,
                    12, new Color(0.63f, 0.77f, 0.86f, 0.72f), TextAnchor.MiddleCenter);
                UiKit.Place(b.Sub.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -56f), new Vector2(300f, 20f));

                Button button = b.Bg.gameObject.AddComponent<Button>();
                button.targetGraphic = b.Bg;
                button.transition = Selectable.Transition.None;
                int count = b.Count;
                button.onClick.AddListener(delegate { ChoosePlayerCount(count); });
                if (nav != null)
                {
                    // 两个分支都写常量（不拼表达式）：离线断言按「源码里出现了哪条 Bind」来验焦点图覆盖率
                    if (count == 1) nav.BindFocusable(UiScreenId.Title, UiNavSpec.TitlePlayers1, button);
                    else nav.BindFocusable(UiScreenId.Title, UiNavSpec.TitlePlayers2, button);
                }
                _players[i] = b;
            }
        }

        private void BuildActions(UiNav nav)
        {
            bool devKeyboard = UiDevPolicy.KeyboardFallbackAllowed;

            // 开始游戏 / 取消启动 / 重新尝试：遥控器默认焦点。产品路径没有键盘按钮 → 按钮居中占满整行
            _start = UiKit.NewButton("Start", _panel, UiTexts.StartGame, 24, UiKit.Lime, UiKit.LimeInk);
            float startX = devKeyboard ? -208f : 0f;
            float startWidth = devKeyboard ? 500f : 560f;
            UiKit.Place((RectTransform)_start.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(startX, -356f), new Vector2(startWidth, 76f));
            _startLabel = _start.GetComponentInChildren<Text>();
            if (_startLabel != null) { UiKit.Bold(_startLabel); UiKit.Stretch(_startLabel.rectTransform, 62f, 0f, 10f, 0f); }
            RectTransform capOk = UiKit.NewKeycap("OK", _start.transform, 30f);
            UiKit.Place(capOk, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(18f, 0f), new Vector2(UiKit.KeycapWidth("OK"), 30f));
            _start.onClick.AddListener(delegate { if (StartRequested != null) StartRequested(); });
            if (nav != null) nav.BindButton(UiScreenId.Title, UiNavSpec.TitleStart, _start);

            BuildDevKeyboardButton(nav);

            _assetRow = UiKit.NewRect("AssetState", _panel);
            UiKit.Place(_assetRow, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -506f), new Vector2(600f, 20f));
            _assetText = UiKit.NewText("Text", _assetRow, string.Empty, 12, UiKit.Lime, TextAnchor.MiddleCenter);
            UiKit.Stretch(_assetText.rectTransform);
            UiKit.SetActive(_assetRow, false);

            _hint = UiKit.NewText("Hint", _panel, string.Empty, 12, new Color(0.80f, 0.92f, 0.98f, 0.85f), TextAnchor.MiddleCenter);
            UiKit.Place(_hint.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -528f), new Vector2(880f, 18f));
        }

        /// <summary>
        /// 标题页「角色」步进器：焦点落在它上面时 ←/→ 直接换角色、OK = 下一个（都含「默认（经典）」），
        /// 选中即写盘（PoseSettingsStore.Save）→ 下一次 World.Reset 的 AssignSkins 直接生效（开局前就定好）。
        /// 导航：<see cref="UiNavSpec.TitleSkin"/> 是 <see cref="UiNavKind.Stepper"/> —— 左右留给换角色（Stay），
        /// 进出走上下（「开始游戏」↓ 进来、「玩法与操作说明」↓ 出去）。
        /// 放在「开始游戏」下面单独一行：不跟主按钮抢宽度，编辑器里也不会压到「先用方向键玩」。
        /// </summary>
        private void BuildSkinButton(UiNav nav)
        {
            _skinButton = UiKit.NewButton("SkinPick", _panel, string.Empty, 16,
                new Color(0.031f, 0.086f, 0.157f, 1f), new Color(0.85f, 0.95f, 1f, 1f));
            UiKit.Place((RectTransform)_skinButton.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -440f), new Vector2(380f, 54f));

            _skinLabel = _skinButton.GetComponentInChildren<Text>();
            if (_skinLabel != null) UiKit.Stretch(_skinLabel.rectTransform, 34f, 0f, 34f, 0f);

            // 左右箭头：明示「这颗按钮左右是换角色」，也解释它为什么左右不移动焦点
            Text prev = UiKit.NewText("PrevMark", _skinButton.transform, "◀", 13, UiKit.Cyan, TextAnchor.MiddleLeft);
            UiKit.Place(prev.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(18f, 20f));
            Text next = UiKit.NewText("NextMark", _skinButton.transform, "▶", 13, UiKit.Cyan, TextAnchor.MiddleRight);
            UiKit.Place(next.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(18f, 20f));

            _skinButton.onClick.AddListener(delegate { StepSkin(1); });
            if (nav != null)
            {
                nav.BindButton(UiScreenId.Title, UiNavSpec.TitleSkin, _skinButton);
                nav.StepRequested += HandleNavStep;
            }
            RefreshSkinLabel();
        }

        /// <summary>遥控器左右落在「角色」上：← 上一个 / → 下一个（焦点不动，与滑条同一套手感）。</summary>
        private void HandleNavStep(string key, int delta)
        {
            if (key != UiNavSpec.TitleSkin) return;
            StepSkin(delta);
        }

        /// <summary>当前角色在循环链上的下标：0 = 默认（经典），1..Count = 目录条目（未知 / 过期 id 归到 0）。</summary>
        private static int SkinSlot()
        {
            return SkinCatalog.IndexOf(PoseSettingsStore.Current.SkinId) + 1;
        }

        /// <summary>上一个 / 下一个：在「默认 + 目录」上循环，选中即写设置并落盘（与设置面板同一套口径）。</summary>
        private void StepSkin(int delta)
        {
            int count = SkinCatalog.Count;
            if (count <= 0)
            {
                // 目录没加载到（Resources/Baked/skins.json 缺失）：保持默认经典，绝不写入坏 id
                RefreshSkinLabel();
                return;
            }

            int slots = count + 1;
            int slot = SkinSlot();
            slot = (slot + delta) % slots;
            if (slot < 0) slot += slots;

            PoseSettings p = PoseSettingsStore.Current;
            p.SkinId = slot == 0 ? null : SkinCatalog.IdAt(slot - 1);
            PoseSettingsStore.Current = p;
            PoseSettingsStore.Save();   // 角色是唯一跨进程保存的设置项（滑块不落盘）
            RefreshSkinLabel();
        }

        /// <summary>刷新按钮文案（打开标题页 / 切换 / 目录为空都走这一处）：「角色：熬夜熊猫」。</summary>
        private void RefreshSkinLabel()
        {
            if (_skinLabel == null) return;
            _skinLabel.text = UiTexts.SkinLabelPrefix + SkinCatalog.NameOf(PoseSettingsStore.Current.SkinId);
            _skinLabel.color = SkinCatalog.Count > 0 ? new Color(0.78f, 1f, 0.66f, 1f) : UiKit.TextDim;
        }

        /// <summary>
        /// 「先用方向键玩」按钮：**只有编辑器构建 + 开发开关打开才建**（产品路径上不存在键盘按钮）。
        /// 产品构建里这个方法第一行就返回，普通控件一个都不会多出来。
        /// </summary>
        private void BuildDevKeyboardButton(UiNav nav)
        {
            if (!UiDevPolicy.KeyboardFallbackAllowed) return;

            _keyboard = UiKit.NewButton("Keyboard", _panel, UiTexts.KeyboardPlay, 20, new Color(0.031f, 0.086f, 0.157f, 0.96f), new Color(0.85f, 0.95f, 1f, 1f));
            UiKit.Place((RectTransform)_keyboard.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(256f, -326f), new Vector2(404f, 76f));
            Text kbLabel = _keyboard.GetComponentInChildren<Text>();
            if (kbLabel != null) UiKit.Stretch(kbLabel.rectTransform, 60f, 0f, 10f, 0f);
            RectTransform capDev = UiKit.NewKeycap("DEV", _keyboard.transform, 26f);
            UiKit.Place(capDev, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(UiKit.KeycapWidth("DEV"), 26f));
            _keyboard.onClick.AddListener(delegate { if (KeyboardRequested != null) KeyboardRequested(); });
            if (nav != null) nav.BindButton(UiScreenId.Title, UiNavSpec.TitleKeyboard, _keyboard);
        }

        private void BuildFineprint()
        {
            string text = UiTexts.Fineprint[0] + "\n" + UiTexts.Fineprint[1] + "\n" + UiTexts.Fineprint[2];
            Text fine = UiKit.NewWrappedText("Fineprint", _panel, text, 11, new Color(0.62f, 0.75f, 0.86f, 0.62f), TextAnchor.UpperCenter);
            UiKit.Place(fine.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -552f), new Vector2(900f, 62f));

            RectTransform pad = UiKit.NewRect("PadHints", _panel);
            UiKit.Place(pad, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -626f), new Vector2(560f, 28f));
            float total = 0f;
            for (int i = 0; i < UiTexts.TitlePadKeys.Length; i++)
            {
                total += UiKit.KeycapWidth(UiTexts.TitlePadKeys[i]) + 6f + UiTexts.TitlePadLabels[i].Length * 12f + 18f;
            }
            float x = -total * 0.5f;
            for (int i = 0; i < UiTexts.TitlePadKeys.Length; i++)
            {
                RectTransform cap = UiKit.NewKeycap(UiTexts.TitlePadKeys[i], pad, 24f);
                float w = UiKit.KeycapWidth(UiTexts.TitlePadKeys[i]);
                UiKit.Place(cap, new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(w, 24f));
                x += w + 6f;
                Text label = UiKit.NewText("PadLabel" + i, pad, UiTexts.TitlePadLabels[i], 11, new Color(0.80f, 0.90f, 0.96f, 0.78f), TextAnchor.MiddleLeft);
                float lw = UiTexts.TitlePadLabels[i].Length * 12f + 4f;
                UiKit.Place(label.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(lw, 20f));
                x += lw + 18f;
            }
        }

        private void BuildRules(UiNav nav)
        {
            RectTransform head = UiKit.NewRect("RulesHead", _panel);
            UiKit.Place(head, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(32f, -666f), new Vector2(320f, 28f));
            Image headBg = UiKit.NewImage("Bg", head, null, new Color(0f, 0f, 0f, 0f));
            UiKit.Stretch(headBg.rectTransform);
            headBg.raycastTarget = true;
            _rulesMark = UiKit.NewText("Mark", head, "▶", 12, new Color(0.74f, 0.90f, 0.97f, 0.8f), TextAnchor.MiddleLeft);
            UiKit.Place(_rulesMark.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(18f, 22f));
            Text headText = UiKit.NewText("Text", head, UiTexts.RulesSummary, 12, new Color(0.74f, 0.90f, 0.97f, 0.8f), TextAnchor.MiddleLeft);
            UiKit.Place(headText.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(20f, 0f), new Vector2(280f, 22f));
            Button headButton = headBg.gameObject.AddComponent<Button>();
            headButton.targetGraphic = headBg;
            headButton.transition = Selectable.Transition.None;
            headButton.onClick.AddListener(delegate { SetRulesOpen(!_rulesOpen); });
            if (nav != null) nav.BindButton(UiScreenId.Title, UiNavSpec.TitleRules, headButton);

            _rulesContent = UiKit.NewRect("Rules", _panel);
            UiKit.Place(_rulesContent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(32f, -698f), new Vector2(916f, 232f));
            Image top = UiKit.NewLine("TopLine", _rulesContent, new Color(0.337f, 0.910f, 1f, 0.18f));
            UiKit.Place(top.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(916f, 1f));
            for (int i = 0; i < UiTexts.Rules.Length; i++)
            {
                int col = i < 5 ? 0 : 1;
                int row = i % 5;
                float x = col * 462f;
                float y = -6f - row * 45f;
                Text bullet = UiKit.NewText("Bullet" + i, _rulesContent, "·", 14, UiKit.Lime, TextAnchor.UpperLeft);
                UiKit.Place(bullet.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(12f, 18f));
                Text rule = UiKit.NewWrappedText("Rule" + i, _rulesContent, UiTexts.Rules[i], 11, new Color(0.78f, 0.88f, 0.94f, 0.82f), TextAnchor.UpperLeft);
                UiKit.Place(rule.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x + 12f, y), new Vector2(430f, 42f));
            }
            UiKit.SetActive(_rulesContent, false);
        }

        // ------------------------------------------------------------------
        // 对外
        // ------------------------------------------------------------------

        /// <summary>显示标题页（同时按当前设置刷新「角色」文案）。</summary>
        public void Show()
        {
            UiKit.SetActive(_root, true);
            RefreshSkinLabel();   // 设置面板里换过角色 / 目录晚加载：回到标题页时按当前设置重画
        }

        /// <summary>隐藏标题页。</summary>
        public void Hide()
        {
            UiKit.SetActive(_root, false);
        }

        /// <summary>选中人数（同步按钮高亮与副标题文案）。</summary>
        public void SetPlayerCount(int playerCount)
        {
            _playerCount = playerCount >= 2 ? 2 : 1;
            for (int i = 0; i < _players.Length; i++)
            {
                PlayerButton b = _players[i];
                bool active = b.Count == _playerCount;
                b.Title.color = active ? UiKit.Lime : new Color(0.86f, 0.94f, 0.99f, 1f);
                b.Sub.color = active ? new Color(0.82f, 0.94f, 0.86f, 0.86f) : new Color(0.63f, 0.77f, 0.86f, 0.72f);
                b.Border.color = active ? new Color(0.71f, 1f, 0.34f, 0.78f) : new Color(0.337f, 0.910f, 1f, 0.25f);
                b.Bg.color = active ? new Color(0.15f, 0.28f, 0.20f, 0.75f) : new Color(0.06f, 0.14f, 0.22f, 0.7f);
                b.Accent.color = active ? UiKit.Lime : new Color(0.337f, 0.910f, 1f, 0.45f);
                if (b.Mark != null) b.Mark.enabled = active;
            }
            if (_subtitle != null) _subtitle.text = _playerCount > 1 ? UiTexts.SubtitleSplit : UiTexts.SubtitleSingle;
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

        /// <summary>资源预取进度行；progress &lt; 0 隐藏。</summary>
        public void SetAssetProgress(float progress01, string overrideText)
        {
            if (progress01 < 0f && string.IsNullOrEmpty(overrideText))
            {
                UiKit.SetActive(_assetRow, false);
                return;
            }
            UiKit.SetActive(_assetRow, true);
            if (!string.IsNullOrEmpty(overrideText))
            {
                _assetText.text = overrideText;
                return;
            }
            if (progress01 >= 0.999f) _assetText.text = UiTexts.AssetReady;
            else _assetText.text = UiTexts.AssetPrefetching + UiFormat.Percent01(progress01);
        }

        /// <summary>标题面板上的一行提示（启动失败 / 状态提示）。</summary>
        public void SetHint(string text)
        {
            if (_hint != null) _hint.text = text;
        }

        /// <summary>展开 / 收起「玩法与操作说明」并调整面板高度。</summary>
        public void SetRulesOpen(bool open)
        {
            _rulesOpen = open;
            UiKit.SetActive(_rulesContent, open);
            if (_rulesMark != null) _rulesMark.text = open ? "▼" : "▶";
            if (_panel != null) _panel.sizeDelta = new Vector2(UiLayout.TitlePanelW, open ? 960f : 720f);
            if (RulesToggled != null) RulesToggled(open);
        }

        /// <summary>折叠区是否展开。</summary>
        public bool RulesOpen
        {
            get { return _rulesOpen; }
        }

        private void ChoosePlayerCount(int count)
        {
            SetPlayerCount(count);
            if (PlayerCountChosen != null) PlayerCountChosen(count);
        }
    }
}




