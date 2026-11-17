using System;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Audio;
using PoseSnake.Config;
using PoseSnake.Input;
using PoseSnake.Presentation;

namespace PoseSnake.UI
{
    /// <summary>
    /// 设置 / 调试面板：默认收起成「◆ 设置 / 调试」胶囊，按 O 或点标题条展开。
    /// 玩法职责：
    ///   · 所有滑块实时写 <see cref="TuningStore"/> / <see cref="PoseSettingsStore"/>，下一帧就生效，不需要重开（GDD 5.1-II）；
    ///   · 每项都有「一句白话说明」，读数按配置的显示口径（+100% / 20% / 0.50s / 60 节 / 1.80×）；
    ///   · 面板内嵌体感识别诊断：输入来源、识别率、控制手、目标角度、distN、速度倍率、圆心刻度、举手计时、日志条数、
    ///     导出 JSON / CSV / 清空 —— 诊断读数 4Hz 刷新，不参与判定，也不进每帧热路径；
    ///   · 「比赛模式」下拉保留完整两项，但当前构建固定限时档（GameConfig.Round.Mode 是编译期常量），
    ///     选无尽练习会明确提示需要重新编译 —— 不假装生效（见 docs/UI_NOTES.md 偏差表）。
    /// </summary>
    public sealed class SettingsPanel
    {
        private enum Kind
        {
            CenterT = 0,
            CenterX = 1,
            TurnRate = 2,
            SpeedMin = 3,
            SpeedMax = 4,
            SpeedNear = 5,
            SpeedFar = 6,
            SpeedSmooth = 7,
            SlowStrength = 8,
            SlowScale = 9,
            Girth = 10,
            RespawnFreeze = 11,
            AiLevel = 12,
            AiMistake = 13,
            AiPressure = 14,
            Count = 15
        }

        private const int KindCount = (int)Kind.Count;

        private RectTransform _root;
        private RectTransform _capsule;
        private RectTransform _panel;
        private RectTransform _modePopup;
        private UiNav _nav;
        private Button _closeButton;
        private readonly Slider[] _sliders = new Slider[KindCount];
        private readonly Text[] _values = new Text[KindCount];
        private bool _open;
        private bool _syncing;

        private Text _poseState;
        private Text _poseReadout;
        private Text _logCount;
        private Toggle _logToggle;
        private Toggle _headStyleToggle;
        /// <summary>「静音」开关（全部音效 + BGM；状态存在 PlayerPrefs，见 <see cref="Sfx.MutePrefKey"/>）。</summary>
        private Toggle _muteToggle;
        private Text _muteState;
        private Text _aiReadout;
        private Text _speedReadout;
        private Text _centerXReadout;
        private Button[] _handButtons;
        private Text[] _handTexts;

        /// <summary>「角色」行中间的角色名（默认（经典）/ A1_spicy …）。</summary>
        private Text _skinValue;
        /// <summary>控制手固定两档（产品口径：默认右手，玩家显式改左手；不做自动切换）。</summary>
        private static readonly PoseHandMode[] HandModes = { PoseHandMode.Right, PoseHandMode.Left };
        private PoseLog _log;

        private readonly StringBuilder _diag = new StringBuilder(240);
        private readonly StringBuilder _readout = new StringBuilder(160);
        private float _diagTimer;
        private float _centerXAuto;

        /// <summary>任何设置变化（Boot 可据此持久化）。</summary>
        public event Action Changed;

        /// <summary>需要一条可见提示（导出结果 / 控制手切换 / 模式提示）。</summary>
        public event Action<string> Hint;

        /// <summary>根节点（铺满屏幕的容器；胶囊与面板都在里面）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>设置胶囊 / 面板是否可见（标题页会整体隐藏）。</summary>
        public bool Visible
        {
            get { return _root != null && _root.gameObject.activeSelf; }
        }

        /// <summary>面板是否展开。</summary>
        public bool IsOpen
        {
            get { return _open; }
        }

        /// <summary>建胶囊 + 面板（面板默认收起；nav = 遥控器导航层，滑条左右调值 / 开关 OK 切换）。</summary>
        public void Build(RectTransform parent, UiNav nav)
        {
            _nav = nav;
            _root = UiKit.NewRect("Settings", parent);
            UiKit.Stretch(_root);

            BuildCapsule();
            BuildPanel();
            SetOpen(false);
            Hide();

            if (_nav != null)
            {
                _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsClose, _closeButton);
                _nav.Commit(UiScreenId.Settings);
                _nav.Commit(UiScreenId.SettingsMode);
            }
        }

        private void BuildCapsule()
        {
            _capsule = UiKit.NewRect("Capsule", _root);
            UiKit.Place(_capsule, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(UiLayout.Edge, -(UiLayout.BandH + 10f)), new Vector2(280f, 34f));
            Image bg = UiKit.NewPanel("Bg", _capsule, new Color(0.024f, 0.055f, 0.102f, 0.95f));
            UiKit.Stretch(bg.rectTransform);
            bg.raycastTarget = true;
            Image accent = UiKit.NewLine("Accent", _capsule, UiKit.Cyan);
            UiKit.Place(accent.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, 34f));
            Text label = UiKit.NewText("Label", _capsule, "◆ 设置 / 调试", 13, UiKit.Cyan, TextAnchor.MiddleLeft);
            UiKit.Place(label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(160f, 22f));
            RectTransform cap = UiKit.NewKeycap("菜单", _capsule, 22f);
            UiKit.Place(cap, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(UiKit.KeycapWidth("菜单"), 22f));
            Button button = bg.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            button.transition = Selectable.Transition.None;
            // 局内胶囊只用鼠标点（遥控器用「长按 OK」或暂停页的「设置」进入面板，见 docs/TV_INPUT_NOTES.md）
            UiKit.NavOff(button);
            button.onClick.AddListener(delegate { SetOpen(true); });
        }

        private void BuildPanel()
        {
            _panel = UiKit.NewRect("Panel", _root);
            UiKit.Place(_panel, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(UiLayout.Edge, -(UiLayout.BandH + 10f)), new Vector2(620f, 860f));
            Image bg = UiKit.NewPanel("Bg", _panel, new Color(0.016f, 0.035f, 0.055f, 0.98f));
            UiKit.Stretch(bg.rectTransform);
            bg.raycastTarget = true;
            Image border = UiKit.NewPanel("Border", _panel, new Color(0.337f, 0.910f, 1f, 0.45f));
            UiKit.Stretch(border.rectTransform);
            Image inner = UiKit.NewImage("Inner", border.transform, null, new Color(0.016f, 0.035f, 0.055f, 0.99f));
            UiKit.Stretch(inner.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);
            Image top = UiKit.NewLine("Top", _panel, UiKit.Lime);
            UiKit.PlaceTopStretch(top.rectTransform, 0f, 3f);

            // 标题条：整条可点（收起），右侧另有一个明确的「收起」按钮
            RectTransform head = UiKit.NewRect("Head", _panel);
            UiKit.Place(head, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(620f, 46f));
            Image headBg = UiKit.NewImage("HeadBg", head, null, new Color(0.031f, 0.086f, 0.157f, 0.9f));
            UiKit.Stretch(headBg.rectTransform);
            headBg.raycastTarget = true;
            Text title = UiKit.NewText("Title", head, "◆ 设置 / 调试", 14, UiKit.Cyan, TextAnchor.MiddleLeft);
            UiKit.Place(title.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(200f, 22f));
            Text tip = UiKit.NewText("Tip", head, "改完立刻生效 · 不用重开", 10, new Color(0.62f, 0.75f, 0.84f, 0.7f), TextAnchor.MiddleLeft);
            UiKit.Place(tip.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(180f, 0f), new Vector2(220f, 20f));
            RectTransform cap = UiKit.NewKeycap("菜单", head, 22f);
            UiKit.Place(cap, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-92f, 0f), new Vector2(UiKit.KeycapWidth("菜单"), 22f));
            Button closeButton = UiKit.NewButton("Close", head, "收起", 12, new Color(0.024f, 0.063f, 0.114f, 1f), UiKit.Cyan);
            UiKit.Place((RectTransform)closeButton.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(66f, 26f));
            closeButton.onClick.AddListener(delegate { SetOpen(false); });
            _closeButton = closeButton;
            Button headButton = headBg.gameObject.AddComponent<Button>();
            headButton.targetGraphic = headBg;
            headButton.transition = Selectable.Transition.None;
            UiKit.NavOff(headButton);
            headButton.onClick.AddListener(delegate { SetOpen(false); });

            // 滚动区
            RectTransform scroll = UiKit.NewRect("Scroll", _panel);
            UiKit.Place(scroll, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(14f, -52f), new Vector2(592f, 798f));
            ScrollRect sr = scroll.gameObject.AddComponent<ScrollRect>();
            RectTransform viewport = UiKit.NewRect("Viewport", scroll);
            UiKit.Stretch(viewport);
            Image vp = viewport.gameObject.AddComponent<Image>();
            vp.color = new Color(0f, 0f, 0f, 0f);
            vp.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            RectTransform content = UiKit.NewRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0f, 1f);
            content.anchoredPosition = Vector2.zero;
            float contentH = 1500f;
            content.sizeDelta = new Vector2(0f, contentH);
            sr.viewport = viewport;
            sr.content = content;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 40f;
            sr.inertia = true;
            sr.decelerationRate = 0.135f;

            float y = -8f;
            AddSection(content, ref y, "体感识别 · 圆心与转向");
            AddSlider(content, ref y, Kind.CenterT, "圆心高度 0脖→1腰", "0 = 脖子，1 = 腰；越靠上，手臂越像绕胸口转方向", 0f, 1f, 0.01f);
            AddSlider(content, ref y, Kind.CenterX, "圆心左右（%躯干）", "滑块叠加在自动居中的基础上；右侧加速不够就调大，左侧不够就调小", -0.3f, 0.3f, 0.01f);
            AddSlider(content, ref y, Kind.TurnRate, "转向角速度", "数值越大转向越灵敏（弧度 / 秒），2 最迟钝、18 最灵敏", 2f, 18f, 0.5f);
            _centerXReadout = AddReadout(content, ref y, "圆心横向：自动");

            AddSection(content, ref y, "距离 → 速度");
            AddSlider(content, ref y, Kind.SpeedMin, "速度下限", "手收回时的最低速度倍率（相对基准速度）", 0.4f, 1f, 0.01f);
            AddSlider(content, ref y, Kind.SpeedMax, "速度上限", "手伸远时的最高速度倍率（相对基准速度）", 1f, 1.8f, 0.01f);
            AddSlider(content, ref y, Kind.SpeedNear, "起速距离", "手腕离圆心多近开始减速，按躯干长度归一化；数值越大越容易减速", 0.1f, 0.8f, 0.01f);
            AddSlider(content, ref y, Kind.SpeedFar, "满速距离", "手腕离圆心多远算满速；数值越小越容易加速", 0.4f, 2f, 0.05f);
            AddSlider(content, ref y, Kind.SpeedSmooth, "速度平滑", "低通时间常数（秒）：越大越稳也越迟钝，0 = 不平滑", 0f, 0.6f, 0.01f);

            AddSection(content, ref y, "体型与节奏");
            AddSlider(content, ref y, Kind.SlowStrength, "体型减速强度", "0 = 恒定速度；越大，长蛇掉速越明显（最多 80%）", 0f, 0.8f, 0.01f);
            AddSlider(content, ref y, Kind.SlowScale, "减速尺度", "越小，长大一点就明显变慢；越大越平缓", 15f, 180f, 5f);
            AddSlider(content, ref y, Kind.Girth, "大蛇加粗（满额）", "到 120 节达到满额；半径同时用于碰撞判定，画多粗判定就多粗", 1f, 2f, 0.05f);
            AddSlider(content, ref y, Kind.RespawnFreeze, "复活静止保护", "复活 / 开局原地不动且无敌的时长；0 = 关闭，立刻运动", 0f, 1.5f, 0.05f);

            AddSection(content, ref y, "单局规则");
            AddModeRow(content, ref y);
            AddReadout(content, ref y, "限时 2:00 · 时间到按结束瞬间的长度排名，第 1 名胜");

            AddSection(content, ref y, "AI 对手");
            AddSlider(content, ref y, Kind.AiLevel, "AI 难度系数", "0 最笨 · 0.5 旧版手感 · 0.85 精明 · 1 最强；> 0.5 才启用压迫模式", 0f, 1f, 0.05f);
            AddSlider(content, ref y, Kind.AiMistake, "AI 失误频率", "AI 随机走神的频率，期间不避让、蛇头冒黄色问号；0 = 永不失误", 0f, 1f, 0.05f);
            AddSlider(content, ref y, Kind.AiPressure, "AI 压迫强度", "围猎拦截、预判封路与领跑压制；难度 ≤ 50% 时本项自动失效", 0f, 1f, 0.05f);
            AddHeadStyleRow(content, ref y);
            _aiReadout = AddReadout(content, ref y, "AI 读数");
            _speedReadout = AddReadout(content, ref y, "当前手感");

            AddSection(content, ref y, "角色");
            AddSkinRow(content, ref y);

            AddSection(content, ref y, "声音");
            AddSoundRow(content, ref y);

            AddSection(content, ref y, "体感识别诊断");
            _poseState = UiKit.NewText("PoseState", content, "未启动", 11, UiKit.TextDim, TextAnchor.MiddleLeft);
            UiKit.Place(_poseState.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 20f));
            y -= 24f;

            Image diagBox = UiKit.NewPanel("DiagBox", content, new Color(0.008f, 0.031f, 0.071f, 0.8f));
            UiKit.Place(diagBox.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 66f));
            _poseReadout = UiKit.NewWrappedText("Diag", diagBox.transform, "等待摄像头…", 10,
                new Color(0.72f, 0.86f, 0.94f, 0.9f), TextAnchor.UpperLeft);
            UiKit.Place(_poseReadout.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(8f, -6f), new Vector2(544f, 54f));
            y -= 74f;

            AddHandRow(content, ref y);
            AddLogRow(content, ref y);
            AddLogButtons(content, ref y);

            Text diagNote = UiKit.NewWrappedText("DiagNote", content,
                "日志记录每帧关键点可见性 / 目标角度 / 是否真的给了蛇控制量；导出后能分析识别灵敏度（下面的「导出 JSON / CSV」随时可用）。",
                10, new Color(0.62f, 0.75f, 0.84f, 0.6f), TextAnchor.UpperLeft);
            UiKit.Place(diagNote.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 34f));
            y -= 42f;

            content.sizeDelta = new Vector2(0f, -y + 10f);

            // 比赛模式下拉（当前构建固定限时档，第二项给出明确说明）
            _modePopup = UiKit.NewRect("ModePopup", _panel);
            UiKit.Place(_modePopup, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -40f), new Vector2(320f, 92f));
            Image popupBg = UiKit.NewPanel("Bg", _modePopup, new Color(0.016f, 0.035f, 0.055f, 0.99f));
            UiKit.Stretch(popupBg.rectTransform);
            Image popupBorder = UiKit.NewPanel("Border", _modePopup, new Color(0.337f, 0.910f, 1f, 0.6f));
            UiKit.Stretch(popupBorder.rectTransform);
            Image popupInner = UiKit.NewImage("Inner", popupBorder.transform, null, new Color(0.016f, 0.035f, 0.055f, 1f));
            UiKit.Stretch(popupInner.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);
            Button timedButton = UiKit.NewButton("Timed", _modePopup, "2 分钟限时排位", 12, new Color(0.71f, 1f, 0.34f, 0.9f), UiKit.LimeInk);
            UiKit.Place((RectTransform)timedButton.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(8f, -8f), new Vector2(304f, 34f));
            timedButton.onClick.AddListener(delegate { SetModePopup(false); });
            Button endlessButton = UiKit.NewButton("Endless", _modePopup, "无尽练习（不结算）", 12, new Color(0.05f, 0.12f, 0.18f, 0.95f), new Color(0.7f, 0.82f, 0.9f, 1f));
            UiKit.Place((RectTransform)endlessButton.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(8f, -48f), new Vector2(304f, 34f));
            endlessButton.onClick.AddListener(delegate
            {
                SetModePopup(false);
                Emit("当前构建固定为限时档：GameConfig.Round.Mode 是编译期常量，改成 endless 需重新编译");
            });
            if (_nav != null)
            {
                _nav.BindButton(UiScreenId.SettingsMode, UiNavSpec.SettingsModeTimed, timedButton);
                _nav.BindButton(UiScreenId.SettingsMode, UiNavSpec.SettingsModeEndless, endlessButton);
            }
            UiKit.SetActive(_modePopup, false);
        }

        // ------------------------------------------------------------------
        // 构建小件
        // ------------------------------------------------------------------

        private void AddSection(RectTransform content, ref float y, string title)
        {
            Text t = UiKit.NewText("Section", content, title, 11, UiKit.Cyan, TextAnchor.MiddleLeft);
            UiKit.Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 18f));
            Image line = UiKit.NewLine("SectionLine", content, new Color(0.337f, 0.910f, 1f, 0.18f));
            UiKit.Place(line.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y - 19f), new Vector2(560f, 1f));
            y -= 26f;
        }

        private Text AddReadout(RectTransform content, ref float y, string text)
        {
            Text t = UiKit.NewText("Readout", content, text, 10, new Color(0.62f, 0.75f, 0.84f, 0.8f), TextAnchor.MiddleLeft);
            UiKit.Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 18f));
            y -= 22f;
            return t;
        }

        private void AddSlider(RectTransform content, ref float y, Kind kind, string label, string desc, float min, float max, float step)
        {
            int idx = (int)kind;
            RectTransform row = UiKit.NewRect("Row" + kind, content);
            UiKit.Place(row, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 56f));

            Text l = UiKit.NewText("Label", row, label, 13, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(l.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -2f), new Vector2(400f, 18f));
            _values[idx] = UiKit.NewText("Value", row, string.Empty, 13, UiKit.Lime, TextAnchor.MiddleRight);
            UiKit.Place(_values[idx].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(400f, -2f), new Vector2(160f, 18f));

            Slider slider = UiKit.NewSlider("Slider", row, min, max, ValueOf(kind), UiKit.Cyan);
            UiKit.Place((RectTransform)slider.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -22f), new Vector2(560f, 16f));
            _sliders[idx] = slider;
            if (_nav != null) _nav.BindSlider(UiScreenId.Settings, UiNavSpec.SettingsSliderKeys[idx], slider);
            slider.onValueChanged.AddListener(delegate(float v) { OnSlider(kind, v, step); });

            Text d = UiKit.NewText("Desc", row, desc, 10, new Color(0.62f, 0.75f, 0.84f, 0.62f), TextAnchor.MiddleLeft);
            UiKit.Place(d.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -40f), new Vector2(560f, 14f));
            y -= 56f;
        }

        private void AddModeRow(RectTransform content, ref float y)
        {
            RectTransform row = UiKit.NewRect("ModeRow", content);
            UiKit.Place(row, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 30f));
            Text l = UiKit.NewText("Label", row, "比赛模式", 13, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(l.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(120f, 18f));
            Button b = UiKit.NewButton("ModeButton", row, "2 分钟限时排位 ▼", 12, new Color(0.031f, 0.086f, 0.157f, 0.96f), UiKit.Cyan);
            UiKit.Place((RectTransform)b.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(300f, 28f));
            b.onClick.AddListener(delegate { SetModePopup(!_modePopup.gameObject.activeSelf); });
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsMode, b);
            y -= 34f;
        }

        private void AddHeadStyleRow(RectTransform content, ref float y)
        {
            RectTransform row = UiKit.NewRect("HeadStyleRow", content);
            UiKit.Place(row, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 26f));
            _headStyleToggle = UiKit.NewToggle("HeadStyle", row, TuningStore.Current.HeadStyleOn, UiKit.Cyan);
            UiKit.Place((RectTransform)_headStyleToggle.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(20f, 20f));
            if (_nav != null) _nav.BindToggle(UiScreenId.Settings, UiNavSpec.SettingsHeadStyle, _headStyleToggle);
            _headStyleToggle.onValueChanged.AddListener(delegate(bool on)
            {
                if (_syncing) return;
                Tuning t = TuningStore.Current;
                t.HeadStyleOn = on;
                TuningStore.Current = t;
                UiKit.SyncToggle(_headStyleToggle);
                Emit(on ? "NPC 蛇头造型已开启：每局洗牌抽 7 款、一局内不重复" : "NPC 蛇头造型已关闭：所有 AI 回到原版蛇头");
                if (Changed != null) Changed();
            });
            Text label = UiKit.NewText("Label", row, "NPC 蛇头造型（随机、不重复）", 12, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(28f, 0f), new Vector2(400f, 18f));
            y -= 30f;
        }

        /// <summary>
        /// 「声音」行：「静音」开关（写法照 <see cref="AddLogRow"/>：勾选框 + 标签 + 右侧状态字）。
        /// 玩法职责：只写 <see cref="Sfx.SetMuted"/>（音效与 BGM 一起静，并立刻落盘到
        /// <c>PlayerPrefs.poseSnakeMute</c>），面板与 <see cref="Sfx"/> 之间没有别的状态；
        /// 打开面板时由 <see cref="SyncFromStores"/> 把开关同步回存档值（别的入口改过静音也不会显示错）。
        /// </summary>
        private void AddSoundRow(RectTransform content, ref float y)
        {
            RectTransform row = UiKit.NewRect("SoundRow", content);
            UiKit.Place(row, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 26f));
            _muteToggle = UiKit.NewToggle("MuteToggle", row, Sfx.Muted, UiKit.Cyan);
            UiKit.Place((RectTransform)_muteToggle.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(20f, 20f));
            if (_nav != null) _nav.BindToggle(UiScreenId.Settings, UiNavSpec.SettingsMute, _muteToggle);
            _muteToggle.onValueChanged.AddListener(delegate(bool on)
            {
                if (_syncing) return;
                Sfx.SetMuted(on);
                SyncMuteToggle();
                // 取消静音时补一声确认音：玩家按下的这一下就能听见"回来了"（静音方向没有声音可放）
                if (!on) Sfx.Play(SfxId.UiClick);
                Emit(on ? "音效：已静音（音效与 BGM 一起静，下次启动保持）" : "音效：已开启");
            });
            Text label = UiKit.NewText("Label", row, "静音（全部音效与 BGM）", 12, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(28f, 0f), new Vector2(260f, 18f));
            _muteState = UiKit.NewText("State", row, "有声", 11, UiKit.Lime, TextAnchor.MiddleRight);
            UiKit.Place(_muteState.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(120f, 18f));
            y -= 30f;

            Text desc = UiKit.NewText("Desc", content, "关掉后所有音效与 BGM 一起静音；开关存在本地（PlayerPrefs.poseSnakeMute），下次启动保持",
                10, new Color(0.62f, 0.75f, 0.84f, 0.62f), TextAnchor.MiddleLeft);
            UiKit.Place(desc.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 14f));
            y -= 18f;

            SyncMuteToggle();
        }

        /// <summary>把开关与右侧状态字同步到 <see cref="Sfx.Muted"/>（打开面板 / 切换 / 外部改动都走这一处）。</summary>
        private void SyncMuteToggle()
        {
            bool muted = Sfx.Muted;
            if (_muteToggle != null)
            {
                _syncing = true;
                _muteToggle.isOn = muted;
                _syncing = false;
                UiKit.SyncToggle(_muteToggle);
            }
            if (_muteState != null)
            {
                _muteState.text = muted ? "已静音" : "有声";
                _muteState.color = muted ? UiKit.Danger : UiKit.Lime;
            }
        }

        /// <summary>
        /// 「角色」行：◀ 上一个 / 当前角色名 / 下一个 ▶（11 项循环：默认（经典）+ 目录 10 个）。
        /// 玩法职责：只写 <see cref="PoseSettingsStore"/> 并立刻落盘；**下一局开局生效**（局内不热切，避免蛇头与配色突变）。
        /// </summary>
        private void AddSkinRow(RectTransform content, ref float y)
        {
            RectTransform row = UiKit.NewRect("SkinRow", content);
            UiKit.Place(row, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 30f));

            Text label = UiKit.NewText("Label", row, "角色", 12, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(80f, 18f));

            Button prev = UiKit.NewButton("SkinPrev", row, "◀ 上一个", 11,
                new Color(0.031f, 0.086f, 0.157f, 1f), UiKit.Cyan);
            UiKit.Place((RectTransform)prev.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(86f, 0f), new Vector2(112f, 26f));
            prev.onClick.AddListener(delegate { StepSkin(-1); });
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsSkinPrev, prev);

            // 中间显示当前角色名：目录加载失败时 NameAt(-1) 就是「默认（经典）」，不会出现空白行
            _skinValue = UiKit.NewText("SkinValue", row, SkinCatalog.NameAt(-1), 12, UiKit.Lime, TextAnchor.MiddleCenter);
            UiKit.Place(_skinValue.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(202f, 0f), new Vector2(212f, 20f));

            Button next = UiKit.NewButton("SkinNext", row, "下一个 ▶", 11,
                new Color(0.031f, 0.086f, 0.157f, 1f), UiKit.Cyan);
            UiKit.Place((RectTransform)next.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(418f, 0f), new Vector2(112f, 26f));
            next.onClick.AddListener(delegate { StepSkin(1); });
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsSkinNext, next);

            y -= 34f;
            RefreshSkinRow();
        }

        /// <summary>当前角色在循环链上的下标：0 = 默认（经典），1..Count = 目录条目（未知 / 过期 id 归到 0）。</summary>
        private static int SkinSlot()
        {
            return SkinCatalog.IndexOf(PoseSettingsStore.Current.SkinId) + 1;
        }

        /// <summary>上一个 / 下一个：在「默认 + 目录」上循环，选中即写设置并落盘。</summary>
        private void StepSkin(int delta)
        {
            int count = SkinCatalog.Count;
            if (count <= 0)
            {
                Emit("没有可用的角色：Resources/Baked/skins.json 未就绪，保持「" + SkinCatalog.DefaultName + "」");
                return;
            }

            int slots = count + 1;
            int slot = SkinSlot();
            slot = (slot + delta) % slots;
            if (slot < 0) slot += slots;

            string skinId = slot == 0 ? null : SkinCatalog.IdAt(slot - 1);
            PoseSettings p = PoseSettingsStore.Current;
            p.SkinId = skinId;
            PoseSettingsStore.Current = p;
            PoseSettingsStore.Save();   // 角色是唯一跨进程保存的设置项（滑块不落盘，避免每次拖动都写盘）

            RefreshSkinRow();
            Emit("角色：" + SkinCatalog.NameAt(slot - 1) + "（下一局生效）");
            if (Changed != null) Changed();
        }

        /// <summary>刷新角色名（打开面板 / 切换 / 目录为空时都走这一处）。</summary>
        private void RefreshSkinRow()
        {
            if (_skinValue == null) return;
            _skinValue.text = SkinCatalog.NameOf(PoseSettingsStore.Current.SkinId);
            _skinValue.color = SkinCatalog.Count > 0 ? UiKit.Lime : UiKit.TextDim;
        }

        private void AddHandRow(RectTransform content, ref float y)
        {
            RectTransform row = UiKit.NewRect("HandRow", content);
            UiKit.Place(row, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 28f));
            Text l = UiKit.NewText("Label", row, "控制手", 12, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(l.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(80f, 18f));
            _handButtons = new Button[HandModes.Length];
            _handTexts = new Text[HandModes.Length];
            string[] names = { "右手（默认）", "左手" };
            for (int i = 0; i < HandModes.Length; i++)
            {
                PoseHandMode mode = HandModes[i];
                Button b = UiKit.NewButton("Hand" + i, row, names[i], 11, new Color(0.031f, 0.086f, 0.157f, 1f), new Color(0.8f, 0.9f, 0.96f, 1f));
                UiKit.Place((RectTransform)b.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(90f + i * 124f, 0f), new Vector2(118f, 26f));
                b.onClick.AddListener(delegate { SetHand(mode); });
                if (_nav != null)
                {
                    // 控制手固定两档（右手/左手），不再有「自动」
                    if (i == 0) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsHand0, b);
                    else _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsHand1, b);
                }
                _handButtons[i] = b;
                _handTexts[i] = b.GetComponentInChildren<Text>();
            }
            y -= 34f;
        }

        private void AddLogRow(RectTransform content, ref float y)
        {
            RectTransform row = UiKit.NewRect("LogRow", content);
            UiKit.Place(row, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 26f));
            _logToggle = UiKit.NewToggle("LogToggle", row, true, UiKit.Cyan);
            UiKit.Place((RectTransform)_logToggle.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(20f, 20f));
            if (_nav != null) _nav.BindToggle(UiScreenId.Settings, UiNavSpec.SettingsLogToggle, _logToggle);
            _logToggle.onValueChanged.AddListener(delegate(bool on)
            {
                if (_syncing) return;
                if (_log != null) _log.Enabled = on;
                UiKit.SyncToggle(_logToggle);
                Emit(on ? "体感日志：录制中" : "体感日志：已暂停");
            });
            Text label = UiKit.NewText("Label", row, "录制体感日志", 12, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(28f, 0f), new Vector2(200f, 18f));
            _logCount = UiKit.NewText("Count", row, "0 条", 11, UiKit.Gold, TextAnchor.MiddleRight);
            UiKit.Place(_logCount.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(120f, 18f));
            y -= 30f;
        }

        private void AddLogButtons(RectTransform content, ref float y)
        {
            RectTransform row = UiKit.NewRect("LogButtons", content);
            UiKit.Place(row, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(560f, 30f));
            Button json = UiKit.NewButton("ExportJson", row, "导出 JSON", 11, new Color(0.031f, 0.086f, 0.157f, 1f), UiKit.Cyan);
            UiKit.Place((RectTransform)json.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(120f, 28f));
            json.onClick.AddListener(delegate { ExportLog(true); });
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsLogJson, json);
            Button csv = UiKit.NewButton("ExportCsv", row, "导出 CSV", 11, new Color(0.031f, 0.086f, 0.157f, 1f), UiKit.Cyan);
            UiKit.Place((RectTransform)csv.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(132f, 0f), new Vector2(120f, 28f));
            csv.onClick.AddListener(delegate { ExportLog(false); });
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsLogCsv, csv);
            Button clear = UiKit.NewButton("Clear", row, "清空", 11, new Color(0.16f, 0.06f, 0.10f, 0.9f), UiKit.Danger);
            UiKit.Place((RectTransform)clear.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(264f, 0f), new Vector2(100f, 28f));
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsLogClear, clear);
            clear.onClick.AddListener(delegate
            {
                if (_log == null) { Emit("未接入体感日志"); return; }
                _log.Clear();
                Emit("体感日志已清空");
            });
            y -= 34f;
        }

        // ------------------------------------------------------------------
        // 对外
        // ------------------------------------------------------------------

        /// <summary>换局 / 进游戏时显示胶囊（标题页隐藏）。</summary>
        public void Show()
        {
            UiKit.SetActive(_root, true);
            SetOpen(false);
        }

        /// <summary>隐藏整个设置（标题页 / 结算页）。</summary>
        public void Hide()
        {
            SetModePopup(false);
            UiKit.SetActive(_root, false);
        }

        /// <summary>展开 / 收起面板；展开时从两个 store 同步一次当前值。</summary>
        public void SetOpen(bool open)
        {
            _open = open;
            UiKit.SetActive(_panel, open);
            UiKit.SetActive(_capsule, !open);
            if (open)
            {
                SyncFromStores();
                SetModePopup(false);
            }
            else
            {
                SetModePopup(false);
            }
        }

        /// <summary>绑上体感日志（导出 / 条数 / 录制开关都走它）。</summary>
        public void BindLog(PoseLog log)
        {
            _log = log;
            SyncLogToggle();
        }

        /// <summary>每帧刷新（面板收起时只做一次极轻的判断，诊断读数 4Hz）。</summary>
        public void Tick(HudModel model, float realDt)
        {
            if (!_open || model == null) return;
            _diagTimer += realDt;
            if (_diagTimer < 0.25f) return;
            _diagTimer = 0f;
            RefreshDiag(model);
        }

        // ------------------------------------------------------------------
        // 数值
        // ------------------------------------------------------------------

        private static float ValueOf(Kind kind)
        {
            Tuning t = TuningStore.Current;
            PoseSettings p = PoseSettingsStore.Current;
            switch (kind)
            {
                case Kind.CenterT: return p.CenterT;
                case Kind.CenterX: return p.CenterXManual;
                case Kind.TurnRate: return t.TurnRate;
                case Kind.SpeedMin: return p.SpeedMin;
                case Kind.SpeedMax: return p.SpeedMax;
                case Kind.SpeedNear: return p.SpeedNear;
                case Kind.SpeedFar: return p.SpeedFar;
                case Kind.SpeedSmooth: return p.SpeedSmooth;
                case Kind.SlowStrength: return t.SlowStrength;
                case Kind.SlowScale: return t.SlowScale;
                case Kind.Girth: return t.GirthMax;
                case Kind.RespawnFreeze: return t.RespawnFreeze;
                case Kind.AiLevel: return t.AiLevel;
                case Kind.AiMistake: return t.AiMistake;
                case Kind.AiPressure: return t.AiPressure;
                default: return 0f;
            }
        }

        private static string FormatValue(Kind kind, float value)
        {
            switch (kind)
            {
                case Kind.CenterT: return UiFormat.TwoDecimals(value);
                case Kind.CenterX:
                    if (Mathf.Abs(value) < 0.0001f) return "自动";
                    return UiFormat.SignedPercent01(value);
                case Kind.TurnRate: return UiFormat.OneDecimal(value);
                case Kind.SpeedMin:
                case Kind.SpeedMax: return UiFormat.SpeedScale(value);
                case Kind.SpeedNear:
                case Kind.SpeedFar: return UiFormat.TwoDecimals(value);
                case Kind.SpeedSmooth: return UiFormat.Seconds2(value);
                case Kind.SlowStrength: return UiFormat.Percent01(value);
                case Kind.SlowScale: return UiFormat.Segments(value);
                case Kind.Girth: return UiFormat.Girth(value);
                case Kind.RespawnFreeze: return UiFormat.Seconds2(value);
                default: return UiFormat.Percent01(value);
            }
        }

        private void OnSlider(Kind kind, float value, float step)
        {
            if (_syncing) return;
            float snapped = step > 0.0001f ? Mathf.Round(value / step) * step : value;
            if (Mathf.Abs(snapped - value) > 0.00001f)
            {
                _syncing = true;
                _sliders[(int)kind].value = snapped;
                _syncing = false;
            }
            Apply(kind, snapped);
            UpdateValueLabel(kind, snapped);
            RefreshReadouts();
            if (Changed != null) Changed();
        }

        private void Apply(Kind kind, float value)
        {
            Tuning t = TuningStore.Current;
            PoseSettings p = PoseSettingsStore.Current;
            switch (kind)
            {
                case Kind.CenterT: p.CenterT = value; PoseSettingsStore.Current = p; break;
                case Kind.CenterX: p.CenterXManual = value; PoseSettingsStore.Current = p; break;
                case Kind.TurnRate: t.TurnRate = value; TuningStore.Current = t; break;
                case Kind.SpeedMin: p.SpeedMin = value; PoseSettingsStore.Current = p; break;
                case Kind.SpeedMax: p.SpeedMax = value; PoseSettingsStore.Current = p; break;
                case Kind.SpeedNear: p.SpeedNear = value; PoseSettingsStore.Current = p; break;
                case Kind.SpeedFar: p.SpeedFar = value; PoseSettingsStore.Current = p; break;
                case Kind.SpeedSmooth: p.SpeedSmooth = value; PoseSettingsStore.Current = p; break;
                case Kind.SlowStrength: t.SlowStrength = value; TuningStore.Current = t; break;
                case Kind.SlowScale: t.SlowScale = value; TuningStore.Current = t; break;
                case Kind.Girth: t.GirthMax = value; TuningStore.Current = t; break;
                case Kind.RespawnFreeze: t.RespawnFreeze = value; TuningStore.Current = t; break;
                case Kind.AiLevel: t.AiLevel = value; TuningStore.Current = t; break;
                case Kind.AiMistake: t.AiMistake = value; TuningStore.Current = t; break;
                case Kind.AiPressure: t.AiPressure = value; TuningStore.Current = t; break;
            }
        }

        private void UpdateValueLabel(Kind kind, float value)
        {
            Text t = _values[(int)kind];
            if (t != null) t.text = FormatValue(kind, value);
        }

        private void SyncFromStores()
        {
            _syncing = true;
            for (int i = 0; i < KindCount; i++)
            {
                Kind kind = (Kind)i;
                float v = ValueOf(kind);
                if (_sliders[i] != null) _sliders[i].value = v;
                if (_values[i] != null) _values[i].text = FormatValue(kind, v);
            }
            if (_headStyleToggle != null)
            {
                _headStyleToggle.isOn = TuningStore.Current.HeadStyleOn;
                UiKit.SyncToggle(_headStyleToggle);
            }
            RefreshSkinRow();
            SyncLogToggle();
            SyncMuteToggle();
            _syncing = false;
            RefreshReadouts();
        }

        private void SyncLogToggle()
        {
            if (_logToggle == null) return;
            bool on = _log == null || _log.Enabled;
            _syncing = true;
            _logToggle.isOn = on;
            _syncing = false;
            UiKit.SyncToggle(_logToggle);
            if (_logCount != null) _logCount.text = (_log != null ? _log.Count : 0) + " 条";
        }

        private void SetHand(PoseHandMode mode)
        {
            PoseSettings p = PoseSettingsStore.Current;
            p.Hand = mode == PoseHandMode.Left ? PoseHandMode.Left : PoseHandMode.Right;   // 只有两档，Auto 归一到右手
            PoseSettingsStore.Current = p;
            RefreshHandButtons();
            Emit("控制手：" + (p.Hand == PoseHandMode.Left ? "左手" : "右手") + "（固定，不再自动切换）");
            if (Changed != null) Changed();
        }

        private void RefreshHandButtons()
        {
            if (_handButtons == null) return;
            PoseHandMode current = PoseSettingsStore.Current.Hand;
            if (current == PoseHandMode.Auto) current = PoseHandMode.Right;
            for (int i = 0; i < _handButtons.Length; i++)
            {
                bool on = i < HandModes.Length && HandModes[i] == current;
                if (_handButtons[i] == null) continue;
                Image img = _handButtons[i].targetGraphic as Image;
                if (img != null) img.color = on ? UiKit.Lime : new Color(0.031f, 0.086f, 0.157f, 1f);
                if (_handTexts[i] != null) _handTexts[i].color = on ? UiKit.LimeInk : new Color(0.8f, 0.9f, 0.96f, 1f);
            }
        }

        private void RefreshReadouts()
        {
            Tuning t = TuningStore.Current;
            PoseSettings p = PoseSettingsStore.Current;
            if (_aiReadout != null)
            {
                float level = t.AiLevel;
                float reaction = GameConfig.Ai.Difficulty.ReactionMaxSec * (1f - level);
                float rate = GameConfig.Ai.Difficulty.LapsePerSec * t.AiMistake;
                float pressure = TuningRules.ComputeAiPressure(t);
                _readout.Length = 0;
                _readout.Append(UiTexts.AiLevelLabel(level)).Append(' ').Append(UiFormat.Percent01(level));
                _readout.Append(" · 反应 ").Append(UiFormat.Seconds2(reaction));
                _readout.Append(" · 失误 ");
                if (rate <= 0.0001f) _readout.Append("关闭");
                else
                {
                    _readout.Append(UiFormat.OneDecimal(1f / rate)).Append("s/次");
                }
                if (pressure > 0.001f) _readout.Append(" · 压迫 ").Append(UiFormat.Percent01(pressure));
                else _readout.Append(" · 旧版手感");
                _aiReadout.text = _readout.ToString();
            }
            if (_speedReadout != null)
            {
                _readout.Length = 0;
                _readout.Append("转向 ").Append(UiFormat.OneDecimal(t.TurnRate));
                _readout.Append(" · 速度 ").Append(UiFormat.SpeedScale(p.SpeedMin)).Append('~').Append(UiFormat.SpeedScale(p.SpeedMax));
                _readout.Append(" · 减速 ").Append(UiFormat.Percent01(t.SlowStrength)).Append(" / ").Append(UiFormat.Segments(t.SlowScale));
                _readout.Append(" · 加粗 ").Append(UiFormat.Girth(t.GirthMax));
                _speedReadout.text = _readout.ToString();
            }
            if (_centerXReadout != null)
            {
                float manual = p.CenterXManual;
                float autoValue = _centerXAuto;
                _readout.Length = 0;
                _readout.Append("圆心横向：");
                if (Mathf.Abs(manual) < 0.0001f) _readout.Append(Mathf.Abs(autoValue) < 0.005f ? "自动" : "自动" + UiFormat.SignedPercent01(autoValue));
                else _readout.Append(UiFormat.SignedPercent01(autoValue + manual)).Append("（自动 + 手动）");
                _centerXReadout.text = _readout.ToString();
            }
            RefreshHandButtons();
        }

        private void RefreshDiag(HudModel model)
        {
            PoseDebug pose = model.Pose1;
            _centerXAuto = float.IsNaN(pose.CenterXAuto) ? 0f : pose.CenterXAuto;
            bool started = !string.IsNullOrEmpty(pose.Source);
            string state;
            Color color;
            if (!started)
            {
                state = "未启动";
                color = UiKit.TextDim;
            }
            else if (pose.Seen)
            {
                state = "识别中";
                color = UiKit.Lime;
            }
            else if (pose.Hold)
            {
                state = "信号弱·保持";
                color = UiKit.Warn;
            }
            else
            {
                state = "未识别到人";
                color = UiKit.Danger;
            }
            if (!started) _poseState.text = "未启动";
            else _poseState.text = state + " · " + UiTexts.SourceLabel(pose.Source) + " · 识别率 " + UiFormat.Percent01(model.SeenRate);
            _poseState.color = color;

            if (!started)
            {
                _poseReadout.text = "当前是键盘模式 / 摄像头未启动\n体感日志只在摄像头模式下有有效数据";
            }
            else
            {
                _diag.Length = 0;
                _diag.Append("来源 ").Append(UiTexts.SourceLabel(pose.Source));
                _diag.Append(" · 控制手 ").Append(UiTexts.HandLabel(pose.Hand));
                _diag.Append(" · 识别率 ").Append(UiFormat.Percent01(model.SeenRate));
                if (!string.IsNullOrEmpty(pose.Reason)) _diag.Append(" · ").Append(pose.Reason);
                _diag.Append('\n');
                _diag.Append("目标 ").Append(UiFormat.Angle(pose.AngleDeg));
                _diag.Append(" · distN ").Append(UiFormat.Readout(pose.DistN));
                _diag.Append(" · 速度 ").Append(float.IsNaN(pose.SpeedScale) ? "-" : UiFormat.SpeedScale(pose.SpeedScale));
                _diag.Append(" · 圆心 ").Append(UiFormat.Readout(pose.CenterT)).Append(' ').Append(UiTexts.CenterTLabel(pose.CenterT));
                _diag.Append('\n');
                _diag.Append("举手 ").Append(UiFormat.Readout(pose.RaiseTimerSec)).Append("s / ").Append(UiFormat.OneDecimal(GameConfig.Pose.RaiseHoldSec)).Append("s");
                _diag.Append(" · 死区 ").Append(pose.DeadzonePass ? "通过" : "未过");
                _diag.Append(" · 肩 ").Append(UiFormat.Readout(pose.VisLeftShoulder)).Append('/').Append(UiFormat.Readout(pose.VisRightShoulder));
                _diag.Append(" 髋 ").Append(UiFormat.Readout(pose.VisLeftHip)).Append('/').Append(UiFormat.Readout(pose.VisRightHip));
                _diag.Append(" 腕 ").Append(UiFormat.Readout(pose.VisWrist));
                _poseReadout.text = _diag.ToString();
            }

            if (_logCount != null) _logCount.text = (_log != null ? _log.Count : 0) + " 条";
            RefreshReadouts();
        }

        private void ExportLog(bool json)
        {
            if (_log == null)
            {
                Emit("未接入体感日志");
                return;
            }
            try
            {
                PoseLogExport export = json ? _log.ExportJson() : _log.ExportCsv();
                Emit("已导出 " + export.Name + "（" + export.Records + " 条）");
            }
            catch (Exception e)
            {
                Emit("导出失败：" + e.Message);
            }
        }

        private void SetModePopup(bool open)
        {
            if (_modePopup == null) return;
            UiKit.SetActive(_modePopup, open);
        }

        /// <summary>「比赛模式」弹层是否打开（遥控器导航据此把焦点切到弹层）。</summary>
        public bool IsModePopupOpen
        {
            get { return _modePopup != null && _modePopup.gameObject.activeSelf; }
        }

        /// <summary>关掉「比赛模式」弹层（遥控器 Back / 选中任一项）。</summary>
        public void CloseModePopup()
        {
            SetModePopup(false);
        }

        private void Emit(string text)
        {
            if (Hint != null) Hint(text);
        }
    }
}




