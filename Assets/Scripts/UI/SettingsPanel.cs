using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Audio;
using PoseSnake.Config;
using PoseSnake.Core;
using PoseSnake.Input;
using PoseSnake.Presentation;

namespace PoseSnake.UI
{
    /// <summary>
    /// 设置 / 调试面板：默认收起成「◆ 设置 / 调试」胶囊，按 O 或点标题条展开。
    /// 玩法职责：
    ///   · 所有滑块实时写 <see cref="TuningStore"/> / <see cref="PoseSettingsStore"/>，下一帧就生效，不需要重开（GDD 5.1-II）；
    ///   · **落盘（2026-11-27 方案 B = 全局一份，不分角色）**：体感 / 调试那几段滑条在最后一次改动 **300ms** 后
    ///     合并写一次 <c>poseSnakePose.*</c>（键常量见 <see cref="TuningStore.PrefPrefix"/> 与
    ///     <see cref="PoseSettingsStore.PrefCenterT"/>），开关 / 恢复默认立即写；每次落盘只打一行 <c>[Tuning]</c>；
    ///   · 每段末尾一颗「恢复默认」：把该段参数打回出厂值并立刻落盘（不占遥控器焦点，鼠标 / 触屏用，
    ///     焦点链与 <see cref="UiNavSpec"/> 一个节点都不动）；
    ///   · 每项都有「一句白话说明」，读数按配置的显示口径（+100% / 20% / 0.50s / 60 节 / 1.80×）；
    ///   · 面板内嵌体感识别诊断：输入来源、识别率、控制手、目标角度、distN、速度倍率、圆心刻度、举手计时、日志条数、
    ///     导出 JSON / CSV / 清空 —— 诊断读数 4Hz 刷新，不参与判定，也不进每帧热路径；
    ///   · 「比赛模式」下拉只剩「2 分钟限时排位」一项（练习 / 无尽档已彻底删除，2026-11-25；
    ///     限时是唯一形态，见 docs/art-bible/UI_NOTES.md 偏差表）。
    /// 版面（2026-11-27 重排，用户口径「调试界面太丑」；视口仍是 (590,302) 740×398，面板 820×620 @(550,230)）：
    ///   · 单列排版：内容左右内边距 16 → 可用宽 708；行标题 15px #EAF2FF 左对齐，行数值 15px #7DE07D
    ///     **右对齐到可用宽右沿 x=724**（与行标题同一基线）；滑条 708 宽占满可用宽（轨道 8、手柄 20 圆）；
    ///   · 小节标题 13px #9FB0C8，上方留 24px、下方 1px 分隔线 #2A3444；分组语义（体感 / 速度 / 体型 / 规则 /
    ///     AI / 角色 / 声音 / 画面 / 体感诊断 / 调试）全部保留；
    ///   · 行内竖向节奏：标题/数值行 20 → 8 → 滑条 20 → 4 → 说明 16 → 18 → 下一行标题（= 每行 68 + 18）；
    ///   · 开关行高 44（标题左 + 64×32 胶囊开关右）；按钮行高 40（「恢复默认」160×40 右对齐 = btn-secondary）；
    ///   · 列表比视口长得多（内容高约 3.2k / 视口 398），**滚动**仍由 <see cref="UiScrollList"/> 驱动：
    ///     焦点行进视口（<see cref="UiArt.SettingsScrollMargin"/> 边距、把小节标题一起带进来）、τ=0.08s 指数插值、
    ///     右侧 4px 指示条、RectMask2D 裁剪、滚轮可选 —— 焦点链本身（UiNavSpec 的一条竖链）一行不改。
    /// </summary>
    public sealed class SettingsPanel
    {
        private enum Kind
        {
            CenterT = 0,
            CenterX = 1,
            MinRadius = 2,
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

        /// <summary>
        /// 「恢复默认」按段复位（枚举值同时用作行名后缀：RestoreCircle / RestoreSpeed / RestoreBody / RestoreAi）。
        /// 分段的依据就是面板的视觉分组：圆心与转向 / 距离→速度 / 体型与节奏 / AI 对手。
        /// </summary>
        private enum PoseSection
        {
            Circle = 0,
            Speed = 1,
            Body = 2,
            Ai = 3
        }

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

        /// <summary>
        /// 滑块落盘倒计时（秒）。最后一次 onValueChanged 之后满 <see cref="SaveDebounceSec"/> 才合并写一次
        /// PlayerPrefs —— 拖一次滑条会来几十次回调，绝不能每次都 SetFloat + Save（Android 上是真的刷盘）。
        /// 负数 = 没有待写的改动。
        /// </summary>
        private float _poseSaveTimer = -1f;

        /// <summary>刚画过「小节标题 + 分隔线」：紧跟着的第一行不再加 18px 行距（小节块里已经留了 14）。</summary>
        private bool _afterSectionTitle;

        // ------------------------------------------------------------------
        // 滚动列表（用户 2026-11-26：列表比窗口长，下移要能看到后面的行）
        //   · 视口 = 设计坐标 (590,302) 740×398：顶边贴 header 底 302，底边在「关闭」顶 720 之上 20px；
        //   · 内容 = 同一块里的 Content（pivot 在顶边），每行按 designer 给的栏宽摆；
        //   · 焦点驱动 + τ=0.08s 插值 + 4px 指示条，全部在 UiScrollList 里（UiKit.cs 新增的滚动辅助）；
        //   · 用 RectMask2D 裁剪（不用 Mask + Shader），与旧实现一致。
        // ------------------------------------------------------------------

        /// <summary>滚动列表（纯状态机，见 <see cref="UiScrollList"/>；本类每帧驱动它）。</summary>
        private UiScrollList _scroll;

        /// <summary>导航 key → 它所在那一行的 RectTransform（滚动要看整行，不是控件本身）。</summary>
        private readonly Dictionary<string, RectTransform> _rows = new Dictionary<string, RectTransform>();

        // 版面常量（**面板内坐标** = 设计坐标 − 面板左上 (550,230)，见 UiArt.Settings*）。
        private const float ViewX = 40f;        // 590 − 550：视口 / 内容左边
        private const float ViewTop = 72f;      // 302 − 230：header 底边 = 视口顶边
        private const float ViewW = 740f;       // 590..1330
        private const float ViewH = 398f;       // 302..700（700 = 关闭顶 720 − 20 间隙）
        private const float BarX = 788f;        // 1338 − 550：滚动指示条 x
        private const float BarW = 4f;          // 指示条宽 4px
        private const float WheelStepPx = 60f;  // 鼠标滚轮一格 = 60px

        // ---- 内容排版规格（2026-11-27「调试区 UI 美化」，用户逐条给定；内容坐标 0 = 视口左沿）----
        //   · 视口 740，左右内边距 16 → 可用宽 708；标题 x=16、数值右沿 x=724、滑条 x=16 宽 708；
        //   · 行内：标题/数值行 20 → 8 → 滑条 20 → 4 → 说明 16 → 18 → 下一行标题；
        //   · 小节：上方 24 → 标题 20 → 2 → 1px 分隔线 → 14 → 第一行；
        //   · 开关 64×32（行高 44）、按钮 160×40 右对齐（行高 40）。改这几个数字 = 整块重排，别再各处写魔法数。
        private const float PadX = 16f;          // 内容左右内边距（可用宽 = ViewW − 2×PadX = 708）
        private const float ContentW = ViewW - PadX * 2f;
        private const float RightEdge = PadX + ContentW;     // 724：数值 / 开关 / 按钮统一右沿
        private const float ValueW = 180f;       // 数值文本宽（右对齐到 RightEdge → 左沿 544）
        private const float LabelW = 500f;       // 行标题宽（绝不压到数值：544 − 16 − 28 间隙）
        private const float StateW = 140f;       // 开关行右侧状态字宽（右沿 = 724 − 64 − 12 = 648）
        private const float TitleRowH = 20f;     // 标题 / 数值行高（同一基线）
        private const float TitleToSlider = 8f;
        private const float SliderH = 20f;       // 滑条高：轨道 8 居中 + 手柄 20 圆
        private const float SliderToDesc = 4f;
        private const float DescH = 16f;         // 说明行高（11px 一行）
        /// <summary>说明行右侧安全区（px）：滑条手柄拉到最右时中心 714、焦点态半径 14，右侧 40px 内不许有字。</summary>
        private const float DescRightSafe = 40f;
        private const float RowGap = 18f;        // 说明 → 下一行标题
        private const float SliderRowH = TitleRowH + TitleToSlider + SliderH + SliderToDesc + DescH;   // 68
        private const float SectionGapTop = 24f;
        private const float SectionTitleH = 20f;
        private const float SectionLineGap = 2f;
        private const float SectionBodyGap = 14f;
        private const float ToggleRowH = 44f;
        private const float ToggleW = 64f;
        private const float ToggleH = 32f;
        private const float ActionRowH = 40f;
        private const float ActionBtnW = 160f;   // 「恢复默认」按钮宽（右对齐到 RightEdge）
        private const float ReadoutH = 18f;
        private const float ReadoutGap = 10f;
        private const float SaveDebounceSec = 0.3f;   // 滑条落盘防抖（300ms）

        // ------------------------------------------------------------------
        // UI-v2 深蓝皮（第三阶段）：只换底 / 边 / 色，**不动任何 RectTransform**
        // 旧版是奶油纸卡一套（UiPaper.*），深蓝面板上那样会刺眼；这里把「面」换成
        // panel-main / chip / btn-* 三种成品 9-slice，把「字」换成 UI-v2 三色。
        // 名字都是局部常量 / 局部方法，不新增公共 API，也不碰 UiKit / UiPaper。
        // ------------------------------------------------------------------

        /// <summary>主文字 #EAF2FF（标题、读数、标签）。</summary>
        private static readonly Color SkinMain = UiArt.TextPrimary;

        /// <summary>次文字 #9FB0C8（说明、小节标题、未选中项）。</summary>
        private static readonly Color SkinDim = UiArt.TextSecondary;

        /// <summary>强调 / 开态 #7DE07D（当前值、已开启、滑杆填充）。</summary>
        private static readonly Color SkinAccent = UiArt.TextAccent;

        /// <summary>危险 / 会死 #FF6B66。</summary>
        private static readonly Color SkinDanger = UiArt.TextDanger;

        /// <summary>告急 / 信号弱（沿用全局橙色口径，不与危险红混用）。</summary>
        private static readonly Color SkinWarn = UiKit.Warn;

        /// <summary>关态灰：开关关掉时的底。</summary>
        private static readonly Color SkinOffGray = new Color(0.36f, 0.42f, 0.50f, 0.92f);

        /// <summary>开态绿底（开关打开时的内层填充）。</summary>
        private static readonly Color SkinOnFill = new Color(0.49f, 0.88f, 0.49f, 0.95f);

        /// <summary>深蓝兜底色（面板 / 按钮素材缺失时也不会变成一片白）。</summary>
        private static readonly Color SkinBase = new Color(0.055f, 0.086f, 0.129f, 0.96f);

        /// <summary>内凹块底（诊断框）。</summary>
        private static readonly Color SkinInset = new Color(0.071f, 0.106f, 0.153f, 0.96f);

        /// <summary>分隔线（浅蓝 18%）。</summary>
        private static readonly Color SkinLine = new Color(0.62f, 0.69f, 0.78f, 0.18f);

        /// <summary>描边（浅蓝 32%）。</summary>
        private static readonly Color SkinEdge = new Color(0.62f, 0.69f, 0.78f, 0.32f);

        /// <summary>把一块底换成主面板 panel-main（9-slice，原色）。缺图时保持调用方给的深蓝兜底。</summary>
        private static bool SkinPanelMain(Image img)
        {
            if (img == null) return false;
            img.color = Color.white;
            return UiKit.NineSlice(img, UiSprites.PanelMain, new Vector4(48f, 48f, 48f, 48f));
        }

        /// <summary>把一块底换成次级面板 panel-sub（9-slice，原色）。</summary>
        private static bool SkinPanelSub(Image img)
        {
            if (img == null) return false;
            img.color = Color.white;
            return UiKit.NineSlice(img, UiSprites.PanelSub, new Vector4(48f, 48f, 48f, 48f));
        }

        /// <summary>把一块底换成 chip（9-slice，原色）——下拉卡片 / 胶囊 / 小色块都用它。</summary>
        private static bool SkinChip(Image img)
        {
            if (img == null) return false;
            img.color = Color.white;
            return UiKit.NineSlice(img, UiSprites.Chip, new Vector4(24f, 24f, 24f, 24f));
        }

        /// <summary>
        /// 中性按钮 = **统一按钮皮**（暂停页胶囊，2026-11-30）+ 浅色字。
        /// 三个 Skin*Button 现在贴的是同一张图（形状 / 配色统一），差异只留在文字色上：
        /// 中性 / 危险 / 主操作分别用 浅蓝白 / 危险红 / 纯白，一眼还能分出「会不会毁数据」。
        /// </summary>
        private static void SkinNeutralButton(Button btn)
        {
            if (btn == null) return;
            Image img = btn.targetGraphic as Image;
            if (img != null) UiKit.SkinButton(img);
            Text label = btn.GetComponentInChildren<Text>();
            if (label != null) label.color = SkinMain;
        }

        /// <summary>主操作按钮 = 统一按钮皮 + 纯白字（<see cref="UiArt.ButtonInk"/>）。</summary>
        private static void SkinPrimaryButton(Button btn)
        {
            if (btn == null) return;
            Image img = btn.targetGraphic as Image;
            if (img != null) UiKit.SkinButton(img);
            Text label = btn.GetComponentInChildren<Text>();
            if (label != null) label.color = UiArt.ButtonInk;
        }

        /// <summary>
        /// 危险按钮 = 统一按钮皮 + **危险红字**（清空日志这类不可逆操作）。
        /// 为什么会退化成「只有字是红的」：本轮按钮形状与配色全部统一到暂停页那张深蓝胶囊，
        /// 危险语义不能再靠整块红底表达，只能落在文字色上 —— 红字 + 焦点光仍然比中性按钮显眼。
        /// </summary>
        private static void SkinDangerButton(Button btn)
        {
            if (btn == null) return;
            Image img = btn.targetGraphic as Image;
            if (img != null) UiKit.SkinButton(img);
            Text label = btn.GetComponentInChildren<Text>();
            if (label != null) label.color = UiArt.TextDanger;
        }

        /// <summary>
        /// 开关（2026-11-27 新版，64×32）：胶囊轨道 + 24 圆滑块 —— 开 = 绿轨（滑块靠右）、关 = 灰轨（靠左）。
        /// 语义仍是 UGUI Toggle（鼠标点击 / 遥控器 OK 都走 onValueChanged），但状态**不靠 graphic 的 alpha** 表达，
        /// 所以 graphic 置空，由 <see cref="RefreshSwitchSkin"/> 按 isOn 摆滑块 + 刷轨色。
        /// </summary>
        private static Toggle SkinToggle(string name, Transform parent, bool on)
        {
            Image track = UiKit.NewPanel(name, parent, on ? SkinOnFill : SkinOffGray, Mathf.RoundToInt(ToggleH * 0.5f));
            track.raycastTarget = true;
            Toggle toggle = track.gameObject.AddComponent<Toggle>();
            toggle.transition = Selectable.Transition.None;
            toggle.navigation = UiKit.Focusable();
            toggle.targetGraphic = track;
            toggle.toggleTransition = Toggle.ToggleTransition.None;
            toggle.graphic = null;   // 不用勾号 / 淡入淡出：滑块位置 + 轨色就是状态

            Image knob = UiKit.NewImage("Knob", track.transform, UiKit.CircleSprite(), SkinMain);
            RectTransform kr = knob.rectTransform;
            kr.anchorMin = new Vector2(0f, 0.5f);
            kr.anchorMax = new Vector2(0f, 0.5f);
            kr.pivot = new Vector2(0.5f, 0.5f);
            kr.sizeDelta = new Vector2(ToggleH - 8f, ToggleH - 8f);   // 24 圆，四周各留 4
            knob.raycastTarget = false;

            toggle.isOn = on;
            RefreshSwitchSkin(toggle);
            // 程序化同步（SyncFromStores）也会触发这条监听：视觉先刷，业务监听里再判 _syncing
            toggle.onValueChanged.AddListener(delegate(bool v) { RefreshSwitchSkin(toggle); });
            return toggle;
        }

        /// <summary>按 isOn 刷开关视觉：轨色（开绿 / 关灰）+ 滑块位置（右 / 左）+ 滑块亮度。</summary>
        private static void RefreshSwitchSkin(Toggle toggle)
        {
            if (toggle == null) return;
            Image track = toggle.targetGraphic as Image;
            if (track == null) return;
            bool on = toggle.isOn;
            track.color = on ? SkinOnFill : SkinOffGray;
            Transform knobT = track.transform.Find("Knob");
            if (knobT == null) return;
            RectTransform kr = knobT as RectTransform;
            if (kr != null)
            {
                float half = (ToggleH - 8f) * 0.5f;   // 12
                kr.anchoredPosition = new Vector2(on ? ToggleW - 4f - half : 4f + half, 0f);
            }
            Image knob = knobT.GetComponent<Image>();
            if (knob != null) knob.color = on ? Color.white : new Color(0.80f, 0.85f, 0.92f, 1f);
        }

        /// <summary>
        /// 滑杆（用户口径「滑动条资源按矢量稿改」）：**定尺**版本 —— 轨道高 8、手柄 20 圆、两端各留 10，
        /// 尺寸与取色见 <see cref="UiArt.SettingsSliderTrackH"/> / <see cref="UiArt.SettingsSliderHandle"/> /
        /// <see cref="UiArt.SettingsSliderEndPad"/>；颜色 = 轨道 #12283D、已填充 #7DE07D、手柄 #EAF2FF。
        /// 为什么换掉原来的 NewSlider：原来的轨道铺满整条、手柄贴边（半径会戳出父节点），
        /// 而且槽用的是 chip 九宫格（8px 高的轨道上圆角会被压扁）；定尺版由 UiKit 用程序化圆角 / 圆形贴图直接画，
        /// 不依赖 UiSprites 里不存在的「滑条」素材（图集 38 张里确实没有 track / handle）。
        /// </summary>
        private static Slider SkinSlider(string name, Transform parent, float min, float max, float value)
        {
            Slider slider = UiKit.NewBarSlider(name, parent, min, max, value,
                SkinAccent, UiArt.SettingsSliderTrack, SkinMain,
                UiArt.SettingsSliderTrackH, UiArt.SettingsSliderHandle, UiArt.SettingsSliderEndPad);
            return slider;
        }

        private Text _poseState;
        private Text _poseReadout;
        private Text _logCount;
        private Toggle _logToggle;
        /// <summary>「性能读数」调试开关（开发版才有；存档键 <see cref="HudView.PerfPrefKey"/>，缺省关）。</summary>
        private Button _perfButton;
        private Text _perfButtonText;
        private Text _perfState;
        /// <summary>「静音」开关（全部音效 + BGM；状态存在 PlayerPrefs，见 <see cref="Sfx.MutePrefKey"/>）。</summary>
        private Toggle _muteToggle;
        private Text _muteState;
        /// <summary>「背景音乐」开关（默认开；存档键 <see cref="Sfx.BgmPrefKey"/>，与静音互相独立：静音只是暂时不出声）。</summary>
        private Toggle _bgmToggle;
        private Text _bgmState;
        /// <summary>「玩家剪影」开关（默认开；存档键 <see cref="Silhouette.PrefKey"/>，关掉后连顶点都不产生）。</summary>
        private Toggle _silhouetteToggle;
        private Text _silhouetteState;
        private Toggle _leaderboardToggle;
        private Text _leaderboardState;
        /// <summary>「撞墙即死」开关（**默认关 = 不死**；存档键 <see cref="CollisionRules.WallLethalPrefKey"/>，只影响玩家）。</summary>
        private Toggle _wallLethalToggle;
        private Text _wallLethalState;
        /// <summary>「显示碰撞盒」调试开关（默认关；状态在 <see cref="HitboxDebug"/>，存档键 poseSnakeShowHitbox）。</summary>
        private Toggle _hitboxToggle;
        private Text _hitboxState;
        /// <summary>「镜头模式」切换按钮（跟随 / 死区；存档键 <see cref="CameraModeRules.PrefKey"/>）。</summary>
        private Button _cameraModeButton;
        private Text _cameraModeText;
        private Text _aiReadout;
        private Text _speedReadout;
        private Text _centerXReadout;
        private Button[] _handButtons;
        private Text[] _handTexts;

        /// <summary>1P「角色」行中间的角色名。</summary>
        private Text _skinValue1P;
        /// <summary>2P「角色」行中间的角色名。</summary>
        private Text _skinValue2P;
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
            Image bg = UiKit.NewPanel("Bg", _capsule, SkinBase);
            UiKit.Stretch(bg.rectTransform);
            bg.raycastTarget = true;
            // 局内设置胶囊 = 原始奶油胶囊（pill 9-slice，原文件原色）；两头圆角比原来的 3px 圆角大得多，
            // 所以左侧那条竖线往里让 10px 并上下各收 6px，否则会从圆角外戳出来（文字 / 按键帽不动）。
            SkinChip(bg);
            Image accent = UiKit.NewLine("Accent", _capsule, SkinAccent);
            UiKit.Place(accent.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(3f, 22f));
            Text label = UiKit.NewText("Label", _capsule, "◆ 设置 / 调试", 13, SkinMain, TextAnchor.MiddleLeft);
            UiKit.Place(label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(160f, 22f));
            RectTransform cap = UiKit.NewKeycap("菜单", _capsule, 22f);
            UiKit.Place(cap, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(UiKit.KeycapWidth("菜单"), 22f));
            Button button = bg.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            button.transition = Selectable.Transition.None;
            // 局内胶囊只用鼠标点（遥控器用「长按 OK」或暂停页的「设置」进入面板，见 docs/TV_INPUT_NOTES.md）
            UiKit.NavOff(button);
            // 手搓 Button 不走 UiKit.NewButton，点击音自己补一声（遥控器 OK 也走 onClick）
            button.onClick.AddListener(delegate { Sfx.Play(SfxId.UiClick); SetOpen(true); });
        }

        private void BuildPanel()
        {
            // 面板 820×620 @(550,230)（geometry: settings.panel）：左右余量 550、上下余量 230 都正好是居中值。
            // 旧版是 620×860 贴左边（比窗口还高），列表超出窗口后才必须滚动 —— 现在是「面板变小 + 列表滚动」。
            _panel = UiKit.NewRect("Panel", _root);
            UiArt.PlaceScreen(_panel, UiArt.SettingsPanelBox);
            Image bg = UiKit.NewPanel("Bg", _panel, SkinBase);
            UiKit.Stretch(bg.rectTransform);
            bg.raycastTarget = true;
            Image border = UiKit.NewPanel("Border", _panel, SkinEdge);
            UiKit.Stretch(border.rectTransform);
            Image inner = UiKit.NewImage("Inner", border.transform, null, SkinBase);
            UiKit.Stretch(inner.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);
            // 原始奶油纸卡 9-slice：换成功后原来那两层「描边 + 内层实底」收起；素材缺失时保持原样
            if (SkinPanelMain(bg))
            {
                UiKit.SetActive(border.gameObject, false);
            }
            // 2026-11-27 用户口径「各个底板顶部两条线都删除」：原来这里还压了一条 3px 的 SkinAccent
            // 顶边（`Top` + PlaceTopStretch(0, 3)），和 panel-main 贴图自带的顶部亮边/内高光叠成两条线。
            // 贴图侧已重出「无顶部亮线」版，代码侧这条也一并删掉（节点不再创建），
            // 面板顶边只剩贴图自带的 2px 描边 —— 与左 / 右 / 底三条边同一档。

            // ---- 头部 820×72（geometry: settings.header）----
            // 标题 24 号（UI_NOTES §9.2 档位），副行 11 号；72 高的标题带里上下各留 24。
            RectTransform head = UiKit.NewRect("Head", _panel);
            UiKit.Place(head, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(820f, 72f));
            Image headBg = UiKit.NewImage("HeadBg", head, null, new Color(0.62f, 0.69f, 0.78f, 0.10f));
            UiKit.Stretch(headBg.rectTransform);
            headBg.raycastTarget = true;
            Text title = UiKit.NewText("Title", head, "◆ 设置 / 调试", UiArt.SettingsTitleFontSize, SkinMain, TextAnchor.MiddleLeft);
            UiKit.Bold(title);
            UiKit.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -24f), new Vector2(420f, 28f));
            Text tip = UiKit.NewText("Tip", head, "改完立刻生效 · 不用重开", 11, SkinDim, TextAnchor.MiddleLeft);
            UiKit.Place(tip.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(250f, -28f), new Vector2(320f, 20f));
            RectTransform cap = UiKit.NewKeycap("菜单", head, 24f);
            UiKit.Place(cap, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-28f, 0f), new Vector2(UiKit.KeycapWidth("菜单"), 24f));
            Image headLine = UiKit.NewLine("HeadLine", _panel, SkinLine);
            UiKit.Place(headLine.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -71f), new Vector2(820f, 1f));
            // 整条标题带只用于「点一下收起」（鼠标 / 触屏），遥控器焦点在下面的列表里
            Button headButton = headBg.gameObject.AddComponent<Button>();
            headButton.targetGraphic = headBg;
            headButton.transition = Selectable.Transition.None;
            UiKit.NavOff(headButton);
            headButton.onClick.AddListener(delegate { Sfx.Play(SfxId.UiClick); SetOpen(false); });

            // ---- 滚动视口 (590,302) 740×398：RectMask2D 裁剪（不用 Mask + Shader）----
            RectTransform viewport = UiKit.NewRect("Viewport", _panel);
            UiKit.Place(viewport, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(ViewX, -ViewTop), new Vector2(ViewW, ViewH));
            Image vp = viewport.gameObject.AddComponent<Image>();
            vp.color = new Color(0f, 0f, 0f, 0f);
            vp.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            RectTransform content = UiKit.NewRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, ViewH);

            // ---- 滚动指示条（4px 细条）：轨道 + 滑块，在内容右外侧的面板内边距里（x=1338 = 视口右沿 1330 + 8）----
            Image bar = UiKit.NewLine("ScrollTrack", _panel, new Color(0.62f, 0.69f, 0.78f, 0.14f));
            UiKit.Place(bar.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(BarX, -ViewTop), new Vector2(BarW, ViewH));
            Image thumb = UiKit.NewLine("ScrollThumb", bar.transform,
                new Color(SkinAccent.r, SkinAccent.g, SkinAccent.b, 0.80f));
            thumb.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            thumb.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            thumb.rectTransform.pivot = new Vector2(0.5f, 1f);
            thumb.rectTransform.sizeDelta = new Vector2(BarW, ViewH);
            thumb.rectTransform.anchoredPosition = Vector2.zero;

            float y = 0f;
            AddSection(content, ref y, "体感识别 · 圆心与转向");
            AddSlider(content, ref y, Kind.CenterT, "圆心高度 0脖→1腰", "0 = 脖子，1 = 腰；越靠上，手臂越像绕胸口转方向", 0f, 1f, 0.01f);
            AddSlider(content, ref y, Kind.CenterX, "圆心左右（%躯干）", "滑块叠加在自动居中的基础上；右侧加速不够就调大，左侧不够就调小", -0.3f, 0.3f, 0.01f);
            AddSlider(content, ref y, Kind.MinRadius, "最小转弯半径（× 身体半径）", "满舵画出的圆半径 = 身体半径 22 × 本值；越大越笨重（3.5 ≈ 77），越小越灵活", 2.2f, 6f, 0.1f);
            _centerXReadout = AddReadout(content, ref y, "圆心横向：自动");
            AddRestoreRow(content, ref y, PoseSection.Circle, "圆心与转向");

            AddSection(content, ref y, "距离 → 速度");
            AddSlider(content, ref y, Kind.SpeedMin, "速度下限", "手收回时的最低速度倍率（相对基准速度）", 0.4f, 1f, 0.01f);
            AddSlider(content, ref y, Kind.SpeedMax, "速度上限", "手伸远时的最高速度倍率（相对基准速度）", 1f, 1.8f, 0.01f);
            AddSlider(content, ref y, Kind.SpeedNear, "起速距离", "手腕离圆心多近开始减速，按躯干长度归一化；数值越大越容易减速", 0.1f, 0.8f, 0.01f);
            AddSlider(content, ref y, Kind.SpeedFar, "满速距离", "手腕离圆心多远算满速；数值越小越容易加速", 0.4f, 2f, 0.05f);
            AddSlider(content, ref y, Kind.SpeedSmooth, "速度平滑", "低通时间常数（秒）：越大越稳也越迟钝，0 = 不平滑", 0f, 0.6f, 0.01f);
            AddRestoreRow(content, ref y, PoseSection.Speed, "距离 → 速度");

            AddSection(content, ref y, "体型与节奏");
            AddSlider(content, ref y, Kind.SlowStrength, "体型减速强度", "0 = 恒定速度；越大，长蛇掉速越明显（最多 80%）", 0f, 0.8f, 0.01f);
            AddSlider(content, ref y, Kind.SlowScale, "减速尺度", "越小，长大一点就明显变慢；越大越平缓", 15f, 180f, 5f);
            AddSlider(content, ref y, Kind.Girth, "大蛇加粗（满额）", "到 120 节达到满额；半径同时用于碰撞判定，画多粗判定就多粗", 1f, 2f, 0.05f);
            AddSlider(content, ref y, Kind.RespawnFreeze, "复活静止保护", "复活 / 开局原地不动且无敌的时长；0 = 关闭，立刻运动", 0f, 1.5f, 0.05f);
            AddRestoreRow(content, ref y, PoseSection.Body, "体型与节奏");

            AddSection(content, ref y, "单局规则");
            AddModeRow(content, ref y);
            AddReadout(content, ref y, "限时 2:00 · 时间到按结束瞬间的长度排名，第 1 名胜");

            AddSection(content, ref y, "AI 对手");
            AddSlider(content, ref y, Kind.AiLevel, "AI 难度系数", "0 最笨 · 0.5 旧版手感 · 0.85 精明 · 1 最强；> 0.5 才启用压迫模式", 0f, 1f, 0.05f);
            AddSlider(content, ref y, Kind.AiMistake, "AI 失误频率", "AI 随机走神的频率，期间不避让、蛇头冒黄色问号；0 = 永不失误", 0f, 1f, 0.05f);
            AddSlider(content, ref y, Kind.AiPressure, "AI 压迫强度", "围猎拦截、预判封路与领跑压制；难度 ≤ 50% 时本项自动失效", 0f, 1f, 0.05f);
            _aiReadout = AddReadout(content, ref y, "AI 读数");
            _speedReadout = AddReadout(content, ref y, "当前手感");
            AddRestoreRow(content, ref y, PoseSection.Ai, "AI 对手");

            AddSection(content, ref y, "角色");
            AddSkinRow(content, ref y, 1);
            AddSkinRow(content, ref y, 2);

            AddSection(content, ref y, "声音");
            AddSoundRow(content, ref y);

            AddSection(content, ref y, "画面");
            // 玩家剪影已封存（Silhouette.Sealed = true）：连这一行都不构建；构建代码原样保留在方法里，
            // 解封后把下面的 if 去掉即可恢复（导航图那边把 settings.silhouette 从 Optional 改回常驻，见 UiNavSpec.BuildSettings）。
            if (!Silhouette.Sealed) AddSilhouetteRow(content, ref y);
            AddCameraModeRow(content, ref y);
            AddWallLethalRow(content, ref y);
            AddLeaderboardRow(content, ref y);

            AddSection(content, ref y, "体感识别诊断");
            _afterSectionTitle = false;   // 状态行就是这一段的第一行，小节块里的 14px 已经留过
            _poseState = UiKit.NewText("PoseState", content, "未启动", UiArt.SettingsReadoutFontSize, SkinDim, TextAnchor.MiddleLeft);
            UiKit.Place(_poseState.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(PadX, y), new Vector2(ContentW, ReadoutH));
            y -= ReadoutH + ReadoutGap;

            Image diagBox = UiKit.NewPanel("DiagBox", content, SkinInset);
            UiKit.Place(diagBox.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(PadX, y), new Vector2(ContentW, 72f));
            _poseReadout = UiKit.NewWrappedText("Diag", diagBox.transform, "等待摄像头…", 11,
                SkinDim, TextAnchor.UpperLeft);
            UiKit.Place(_poseReadout.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(10f, -8f), new Vector2(ContentW - 20f, 58f));
            y -= 72f;

            AddHandRow(content, ref y);
            AddLogRow(content, ref y);
            AddLogButtons(content, ref y);
            AddHitboxRow(content, ref y);
            AddPerfRow(content, ref y);

            y -= ReadoutGap;
            Text diagNote = UiKit.NewWrappedText("DiagNote", content,
                "日志记录每帧关键点可见性 / 目标角度 / 是否真的给了蛇控制量；导出后能分析识别灵敏度（上面的「导出 JSON / CSV」随时可用）。",
                11, SkinDim, TextAnchor.UpperLeft);
            UiKit.Place(diagNote.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(PadX, y), new Vector2(ContentW, 32f));
            y -= 32f;

            content.sizeDelta = new Vector2(0f, -y + 16f);

            // 滚动状态机（UiKit.UiScrollList）：焦点行进视口、44px 边距（把小节标题一起带进来）、
            // τ=0.08s 平滑、4px 指示条。
            _scroll = new UiScrollList();
            _scroll.Configure(viewport, content, thumb.rectTransform,
                UiArt.SettingsScrollMargin, UiArt.SettingsScrollTau);
            Debug.Log("[UI] 设置面板滚动：视口 " + ViewW + "×" + ViewH + "（设计 y 302..700）· 内容高 " + (-y + 16f)
                + " · 可滚动 " + Mathf.Max(0f, (-y + 16f) - ViewH));

            // ---- 底部「关闭」600×64 @(660,720)（geometry: settings.close）----
            // 面板内坐标 = 设计坐标 − (550,230) = (110,490)；它是设置屏焦点链的最后一行（见 UiNavSpec.BuildSettings）。
            Button closeButton = UiKit.NewButton("Close", _panel, "关闭", UiArt.SettingsCloseFontSize, SkinBase, SkinMain);
            SkinNeutralButton(closeButton);
            UiKit.Place((RectTransform)closeButton.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(110f, -490f), new Vector2(600f, 64f));
            closeButton.onClick.AddListener(delegate { SetOpen(false); });
            _closeButton = closeButton;

            // 比赛模式下拉（只剩「2 分钟限时排位」一项：练习 / 无尽档已删除，限时是唯一形态）
            _modePopup = UiKit.NewRect("ModePopup", _panel);
            UiKit.Place(_modePopup, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(320f, 50f));
            Image popupBg = UiKit.NewPanel("Bg", _modePopup, SkinBase);
            UiKit.Stretch(popupBg.rectTransform);
            Image popupBorder = UiKit.NewPanel("Border", _modePopup, SkinEdge);
            UiKit.Stretch(popupBorder.rectTransform);
            Image popupInner = UiKit.NewImage("Inner", popupBorder.transform, null, SkinBase);
            UiKit.Stretch(popupInner.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);
            // 下拉卡片换成原始奶油卡（card 9-slice）；换成功后两层描边收起
            if (SkinChip(popupBg))
            {
                UiKit.SetActive(popupBorder.gameObject, false);
            }
            Button timedButton = UiKit.NewButton("Timed", _modePopup, "2 分钟限时排位", 12, SkinBase, SkinMain);
            UiKit.Place((RectTransform)timedButton.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(8f, -8f), new Vector2(304f, 34f));
            timedButton.onClick.AddListener(delegate { SetModePopup(false); });
            if (_nav != null)
            {
                _nav.BindButton(UiScreenId.SettingsMode, UiNavSpec.SettingsModeTimed, timedButton);
            }
            UiKit.SetActive(_modePopup, false);
        }

        // ------------------------------------------------------------------
        // 构建小件（2026-11-27 版式；数字全部来自本文件顶部的「内容排版规格」）
        //   行 = 标题 15px（x=16）+ 数值 15px（右对齐到 724，同一基线）+ 滑条 708 宽 + 说明 11px；
        //   小节 = 上方 24 + 13px 标题 + 1px 分隔线；开关行 = 标题 + 64×32 开关；按钮行 = 160×40 右对齐。
        // ------------------------------------------------------------------

        /// <summary>
        /// 新建一行容器：宽 740（= 视口宽）、高 h。行内控件一律用内容坐标摆（PadX / RightEdge），
        /// 容器只负责统一 y、滚动时按整行取范围、以及让说明行跟标题行待在同一个节点下。
        /// </summary>
        private static RectTransform NewRow(string name, RectTransform content, float y, float h)
        {
            RectTransform row = UiKit.NewRect(name, content);
            UiKit.Place(row, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(ViewW, h));
            return row;
        }

        /// <summary>行前留白：紧跟小节标题的第一行不再加 18px（小节块里已经留了 14px 的「分隔线 → 第一行」）。</summary>
        private float LeadGap(float gap)
        {
            float g = _afterSectionTitle ? 0f : gap;
            _afterSectionTitle = false;
            return g;
        }

        /// <summary>
        /// 行标题（15px #EAF2FF，左对齐 x=16）：超过 width 就截断加「…」，绝不换行压到右边的东西。
        /// top = 行内竖向位置（滑条行 0 = 与数值同一基线；44 高开关行传 −12、40 高按钮行传 −10 = 竖直居中）。
        /// </summary>
        private static Text RowLabel(RectTransform row, string text, float top, float width)
        {
            Text t = UiKit.NewText("Label", row, UiTexts.FitName(text, width - 8f, UiArt.SettingsLabelFontSize),
                UiArt.SettingsLabelFontSize, SkinMain, TextAnchor.MiddleLeft);
            UiKit.Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(PadX, top), new Vector2(width, TitleRowH));
            return t;
        }

        /// <summary>滑条行的标题（宽 500：右边只到数值左沿 544，留 28px 间隙）。</summary>
        private static Text RowLabel(RectTransform row, string text)
        {
            return RowLabel(row, text, 0f, LabelW);
        }

        /// <summary>开关行的标题（44 高行里竖直居中，宽收到 460 = 状态字左边 508 − 16 − 32）。</summary>
        private static Text ToggleRowLabel(RectTransform row, string text)
        {
            return RowLabel(row, text, -(ToggleRowH - TitleRowH) * 0.5f, 460f);
        }

        /// <summary>按钮行的标题（40 高行里竖直居中，宽 340：左边按钮最左从 374 起，绝不压到）。</summary>
        private static Text ActionRowLabel(RectTransform row, string text)
        {
            return RowLabel(row, text, -(ActionRowH - TitleRowH) * 0.5f, 340f);
        }

        /// <summary>行数值（15px #7DE07D，**右对齐到可用宽右沿 x=724**，与标题同一基线）。</summary>
        private static Text RowValue(RectTransform row)
        {
            Text t = UiKit.NewText("Value", row, string.Empty, UiArt.SettingsValueFontSize, SkinAccent, TextAnchor.MiddleRight);
            UiKit.Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightEdge - ValueW, 0f), new Vector2(ValueW, TitleRowH));
            return t;
        }

        /// <summary>
        /// 行说明（11px #9FB0C8，整行 708 宽**右侧留 40px 安全区**；top = 相对行顶的负偏移）：
        /// 产品要求每项都有一句白话。安全区是给滑条手柄留的 —— 手柄拉到最右端时中心在 x=714、
        /// 焦点态半径 14（Ø28），右侧 40px 内不许有字，否则手柄会把手柄那一端的说明压掉。
        /// 文字过长照旧按可用宽截断加「…」（<see cref="UiTexts.FitName"/>），绝不换行压到下一行控件。
        /// </summary>
        private static Text RowCaption(RectTransform row, float top, string text)
        {
            float w = ContentW - DescRightSafe;
            Text t = UiKit.NewText("Desc", row, UiTexts.FitName(text, w - 8f, UiArt.SettingsDescFontSize),
                UiArt.SettingsDescFontSize, SkinDim, TextAnchor.MiddleLeft);
            UiKit.Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(PadX, top), new Vector2(w, DescH));
            return t;
        }

        /// <summary>开关行右侧状态字（11px，右沿 = 724 − 开关宽 64 − 12 = 648，与开关竖直居中）。</summary>
        private static Text RowState(RectTransform row)
        {
            Text t = UiKit.NewText("State", row, string.Empty, 11, SkinDim, TextAnchor.MiddleRight);
            UiKit.Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightEdge - ToggleW - 12f - StateW, -(ToggleRowH - 20f) * 0.5f), new Vector2(StateW, 20f));
            return t;
        }

        /// <summary>把导航 key 记到它所在的那一行（焦点驱动滚动按整行算，不按控件本身）。</summary>
        private void MapRow(string key, RectTransform row)
        {
            if (string.IsNullOrEmpty(key) || row == null) return;
            _rows[key] = row;
        }

        /// <summary>行内开关：64×32 贴可用宽右沿（x = 724 − 64 = 660），在 44 高的行里竖直居中。</summary>
        private static void PlaceToggle(Toggle toggle, RectTransform row)
        {
            UiKit.Place((RectTransform)toggle.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightEdge - ToggleW, -(ToggleRowH - ToggleH) * 0.5f), new Vector2(ToggleW, ToggleH));
        }

        /// <summary>
        /// 小节标题：13px #9FB0C8（不是强调绿，避免整屏都是绿字）、上方留 24px、下面一条 1px 分隔线 #2A3444。
        /// 不再垫 badge 小牌 —— 旧版那块 240×24 的底衬在 820 宽面板里像贴了张创可贴。
        /// </summary>
        private void AddSection(RectTransform content, ref float y, string title)
        {
            y -= SectionGapTop;
            Text t = UiKit.NewText("Section", content, UiTexts.FitName(title, ContentW, UiArt.SettingsSectionFontSize),
                UiArt.SettingsSectionFontSize, SkinDim, TextAnchor.MiddleLeft);
            UiKit.Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(PadX, y), new Vector2(ContentW, SectionTitleH));
            Image line = UiKit.NewLine("SectionLine", content, UiArt.SettingsSectionLine);
            UiKit.Place(line.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(PadX, y - (SectionTitleH + SectionLineGap)), new Vector2(ContentW, 1f));
            y -= SectionTitleH + SectionLineGap + 1f + SectionBodyGap;   // 20 + 2 + 1 + 14 = 37
            _afterSectionTitle = true;
        }

        /// <summary>读数行（11px #9FB0C8，整行 708）：圆心横向 / AI 读数 / 当前手感这类「不是滑条」的说明值。</summary>
        private Text AddReadout(RectTransform content, ref float y, string text)
        {
            y -= LeadGap(ReadoutGap);
            Text t = UiKit.NewText("Readout", content, UiTexts.FitName(text, ContentW - 8f, UiArt.SettingsReadoutFontSize),
                UiArt.SettingsReadoutFontSize, SkinDim, TextAnchor.MiddleLeft);
            UiKit.Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(PadX, y), new Vector2(ContentW, ReadoutH));
            y -= ReadoutH;
            return t;
        }

        /// <summary>
        /// 一条滑条行（2026-11-27 版式）：标题 + 数值同一基线（y=0）→ 8px → 滑条 708 宽（x=16）→
        /// 4px → 说明（11px）→ 18px 到下一行。行高 68，行距 18。
        /// </summary>
        private void AddSlider(RectTransform content, ref float y, Kind kind, string label, string desc, float min, float max, float step)
        {
            y -= LeadGap(RowGap);
            int idx = (int)kind;
            RectTransform row = NewRow("Row" + kind, content, y, SliderRowH);
            RowLabel(row, label);
            _values[idx] = RowValue(row);

            // 滑条：占满可用宽 708（左沿 16、右沿 724），轨道 8 居中 + 手柄 20 圆（定尺见 UiKit.NewBarSlider）
            Slider slider = SkinSlider("Slider", row, min, max, ValueOf(kind));
            UiKit.Place((RectTransform)slider.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(PadX, -(TitleRowH + TitleToSlider)), new Vector2(ContentW, SliderH));
            _sliders[idx] = slider;
            if (_nav != null) _nav.BindSlider(UiScreenId.Settings, UiNavSpec.SettingsSliderKeys[idx], slider);
            slider.onValueChanged.AddListener(delegate(float v) { OnSlider(kind, v, step); });
            MapRow(UiNavSpec.SettingsSliderKeys[idx], row);

            RowCaption(row, -(TitleRowH + TitleToSlider + SliderH + SliderToDesc), desc);
            y -= SliderRowH;
        }

        /// <summary>
        /// 每段末尾的「恢复默认」按钮行：160×40、右对齐到可用宽右沿 724、样式 btn-secondary。
        /// **不进 UiNav 焦点链**（不 Bind，也不改 UiNavSpec）：遥控器仍按原来的竖链走，
        /// Validate / BFS / 上下闭合一个字都不变；鼠标与触屏照常能点。
        /// </summary>
        private void AddRestoreRow(RectTransform content, ref float y, PoseSection section, string sectionName)
        {
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("Restore" + section, content, y, ActionRowH);
            Text hint = UiKit.NewText("RestoreHint", row, "该段参数恢复出厂值（立即落盘）", 11, SkinDim, TextAnchor.MiddleLeft);
            UiKit.Place(hint.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(PadX, -(ActionRowH - 18f) * 0.5f), new Vector2(LabelW, 18f));
            Button b = UiKit.NewButton("RestoreButton", row, "恢复默认", UiArt.SettingsButtonFontSize, SkinBase, SkinMain);
            SkinNeutralButton(b);
            UiKit.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightEdge - ActionBtnW, 0f), new Vector2(ActionBtnW, ActionRowH));
            b.onClick.AddListener(delegate { RestoreSection(section, sectionName); });
            y -= ActionRowH;
        }

        /// <summary>
        /// 把某一段打回出厂值并**立刻落盘**（内存 + PlayerPrefs 一起回默认，日志一行 [Tuning] 已恢复默认）。
        /// 段口径与面板分组一致：圆心段 = 高度 / 左右；速度段 = 5 项；体型段 = 减速 / 尺度 / 加粗 / 静止保护；
        /// AI 段 = 难度 / 失误 / 压迫 + 蛇头开关。别的段一律不碰。
        /// </summary>
        private void RestoreSection(PoseSection section, string sectionName)
        {
            PoseSettings p = PoseSettingsStore.Current;
            PoseSettings pd = PoseSettings.FromConfig();
            Tuning t = TuningStore.Current;
            Tuning td = Tuning.Default;
            switch (section)
            {
                case PoseSection.Circle:
                    p.CenterT = pd.CenterT;
                    p.CenterXManual = pd.CenterXManual;
                    PoseSettingsStore.Current = p;
                    break;
                case PoseSection.Speed:
                    p.SpeedMin = pd.SpeedMin;
                    p.SpeedMax = pd.SpeedMax;
                    p.SpeedNear = pd.SpeedNear;
                    p.SpeedFar = pd.SpeedFar;
                    p.SpeedSmooth = pd.SpeedSmooth;
                    PoseSettingsStore.Current = p;
                    break;
                case PoseSection.Body:
                    t.SlowStrength = td.SlowStrength;
                    t.SlowScale = td.SlowScale;
                    t.GirthMax = td.GirthMax;
                    t.RespawnFreeze = td.RespawnFreeze;
                    TuningStore.Current = t;
                    break;
                case PoseSection.Ai:
                    t.AiLevel = td.AiLevel;
                    t.AiMistake = td.AiMistake;
                    t.AiPressure = td.AiPressure;
                    TuningStore.Current = t;
                    break;
            }
            SyncFromStores();
            FlushPoseSave("已恢复默认");
            // 「恢复默认」不占遥控器焦点（见 AddRestoreRow）：鼠标点它会抢走 EventSystem 的选中项，
            // UiNav 下一帧就把焦点弹回默认项、列表跟着跳回顶部。所以点完把焦点交还本段第一条滑条 ——
            // 焦点链仍是 UiNavSpec 那条竖链，滚动也停在刚复位的那一段。
            Slider anchor = SectionAnchor(section);
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            if (anchor != null && es != null) es.SetSelectedGameObject(anchor.gameObject);
            Emit(sectionName + "：已恢复默认并保存");
            if (Changed != null) Changed();
        }

        /// <summary>每段第一条滑条（Kind 顺序里该段的首项）：恢复默认后把焦点 / 滚动留在这段。</summary>
        private Slider SectionAnchor(PoseSection section)
        {
            int idx;
            switch (section)
            {
                case PoseSection.Circle: idx = (int)Kind.CenterT; break;
                case PoseSection.Speed: idx = (int)Kind.SpeedMin; break;
                case PoseSection.Body: idx = (int)Kind.SlowStrength; break;
                default: idx = (int)Kind.AiLevel; break;
            }
            return _sliders[idx];
        }

        private void AddModeRow(RectTransform content, ref float y)
        {
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("ModeRow", content, y, ActionRowH);
            ActionRowLabel(row, "比赛模式");
            Button b = UiKit.NewButton("ModeButton", row, "2 分钟限时排位 ▼", UiArt.SettingsButtonFontSize, SkinBase, SkinMain);
            SkinNeutralButton(b);
            UiKit.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightEdge - 320f, 0f), new Vector2(320f, ActionRowH));
            b.onClick.AddListener(delegate { SetModePopup(!_modePopup.gameObject.activeSelf); });
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsMode, b);
            MapRow(UiNavSpec.SettingsMode, row);
            y -= ActionRowH;
        }

        /// <summary>
        /// 「声音」段两行：「静音」（全部音效 + BGM）与「背景音乐」（BGM 开关，默认开）。
        /// 写法照 <see cref="AddLogRow"/>：勾选框 + 标签 + 右侧状态字。
        /// 玩法职责：只写 <see cref="Sfx.SetMuted"/> / <see cref="Sfx.SetBgm"/>（各自立刻落盘到
        /// <c>PlayerPrefs.poseSnakeMute</c> / <c>PlayerPrefs.poseSnakeBgm</c>），面板与 <see cref="Sfx"/> 之间没有别的状态；
        /// 打开面板时由 <see cref="SyncFromStores"/> 把两个开关同步回存档值（别的入口改过也不会显示错）。
        /// </summary>
        private void AddSoundRow(RectTransform content, ref float y)
        {
            // 开关行 44 高：标题左 + 状态字 + 64×32 开关贴右沿；说明放行下面单独一行（整行宽 708，不截断）
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("SoundRow", content, y, ToggleRowH + SliderToDesc + DescH);
            _muteToggle = SkinToggle("MuteToggle", row, Sfx.Muted);
            PlaceToggle(_muteToggle, row);
            if (_nav != null) _nav.BindToggle(UiScreenId.Settings, UiNavSpec.SettingsMute, _muteToggle);
            MapRow(UiNavSpec.SettingsMute, row);
            _muteToggle.onValueChanged.AddListener(delegate(bool on)
            {
                if (_syncing) return;
                Sfx.SetMuted(on);
                SyncMuteToggle();
                // Toggle 不走 Button.onClick（全局点击音在 UiKit.NewButton 里），这里补一声；
                // 转成静音的那一下 Sfx.Play 自己 return（保持「静音时不播」的语义），所以只有取消静音听得见
                Sfx.Play(SfxId.UiClick);
                Emit(on ? "音效：已静音（音效与 BGM 一起静，下次启动保持）" : "音效：已开启");
            });
            ToggleRowLabel(row, "静音（全部音效与 BGM）");
            _muteState = RowState(row);
            _muteState.text = "有声";
            _muteState.color = SkinAccent;
            RowCaption(row, -(ToggleRowH + SliderToDesc),
                "关掉后所有音效与 BGM 一起静音；开关存在本地（PlayerPrefs.poseSnakeMute），下次启动保持");
            y -= ToggleRowH + SliderToDesc + DescH;

            // 「背景音乐」：与静音互不覆盖（静音 = 暂时不出声；本项 = 要不要 BGM），默认开
            y -= LeadGap(RowGap);
            RectTransform bgmRow = NewRow("BgmRow", content, y, ToggleRowH + SliderToDesc + DescH);
            _bgmToggle = SkinToggle("BgmToggle", bgmRow, Sfx.BgmWanted);
            PlaceToggle(_bgmToggle, bgmRow);
            if (_nav != null) _nav.BindToggle(UiScreenId.Settings, UiNavSpec.SettingsBgm, _bgmToggle);
            MapRow(UiNavSpec.SettingsBgm, bgmRow);
            _bgmToggle.onValueChanged.AddListener(delegate(bool on)
            {
                if (_syncing) return;
                Sfx.SetBgm(on);
                SyncBgmToggle();
                Sfx.Play(SfxId.UiClick);   // Toggle 不走 Button.onClick，补一声（静音时 Play 自己 return）
                Emit(on ? "背景音乐：已开启（循环垫底音乐）" : "背景音乐：已关闭");
            });
            ToggleRowLabel(bgmRow, "背景音乐（默认开）");
            _bgmState = RowState(bgmRow);
            _bgmState.text = "已开启";
            _bgmState.color = SkinAccent;
            RowCaption(bgmRow, -(ToggleRowH + SliderToDesc),
                "循环播放背景音乐（代码合成）；开关存在本地（PlayerPrefs.poseSnakeBgm），默认开，静音时一起静");
            y -= ToggleRowH + SliderToDesc + DescH;

            SyncMuteToggle();
            SyncBgmToggle();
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
                _muteState.color = muted ? SkinDanger : SkinAccent;
            }
        }

        /// <summary>把「背景音乐」开关与状态字同步到存档值 <see cref="Sfx.BgmWanted"/>（打开面板 / 切换都走这一处）。</summary>
        private void SyncBgmToggle()
        {
            bool on = Sfx.BgmWanted;
            if (_bgmToggle != null)
            {
                _syncing = true;
                _bgmToggle.isOn = on;
                _syncing = false;
                UiKit.SyncToggle(_bgmToggle);
            }
            if (_bgmState != null)
            {
                _bgmState.text = on ? "已开启" : "已关闭";
                _bgmState.color = on ? SkinAccent : SkinDim;
            }
        }

        /// <summary>
        /// 「画面」段：「玩家剪影」开关（默认开）。
        /// 玩法职责：只写 <see cref="Silhouette.Enabled"/>（立刻落盘到 <c>PlayerPrefs.poseSnakeSilhouette</c>），
        /// 表现层下一帧就生效；关闭时 <see cref="Silhouette.Draw"/> 在入口直接 return —— **一个顶点都不产生**（不是 alpha 0）。
        /// 写法照 <see cref="AddSoundRow"/> 的两个开关：勾选框 + 标签 + 右侧状态字 + 一句白话说明。
        /// </summary>
        private void AddSilhouetteRow(RectTransform content, ref float y)
        {
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("SilhouetteRow", content, y, ToggleRowH + SliderToDesc + DescH);
            _silhouetteToggle = SkinToggle("SilhouetteToggle", row, Silhouette.Enabled);
            PlaceToggle(_silhouetteToggle, row);
            if (_nav != null) _nav.BindToggle(UiScreenId.Settings, UiNavSpec.SettingsSilhouette, _silhouetteToggle);
            MapRow(UiNavSpec.SettingsSilhouette, row);
            _silhouetteToggle.onValueChanged.AddListener(delegate(bool on)
            {
                if (_syncing) return;
                Silhouette.Enabled = on;
                SyncSilhouetteToggle();
                Sfx.Play(SfxId.UiClick);   // Toggle 不走 Button.onClick，补一声（静音时 Play 自己 return）
                Emit(on
                    ? "玩家剪影：已开启（半透明像素影子，铺在蛇与食物之下）"
                    : "玩家剪影：已关闭（整条链路不再产生任何顶点）");
            });
            ToggleRowLabel(row, "玩家剪影（默认开）");
            _silhouetteState = RowState(row);
            _silhouetteState.text = "已开启";
            _silhouetteState.color = SkinAccent;
            RowCaption(row, -(ToggleRowH + SliderToDesc),
                "把体感骨架栅格化成 32×18 的半透明像素影子铺在战场背景上；关掉后全链路不产生任何顶点（存档键 poseSnakeSilhouette）");
            y -= ToggleRowH + SliderToDesc + DescH;

            SyncSilhouetteToggle();
        }

        /// <summary>把剪影开关与状态字同步到 <see cref="Silhouette.Enabled"/>（打开面板 / 切换都走这一处）。</summary>
        private void SyncSilhouetteToggle()
        {
            bool on = Silhouette.Enabled;
            if (_silhouetteToggle != null)
            {
                _syncing = true;
                _silhouetteToggle.isOn = on;
                _syncing = false;
                UiKit.SyncToggle(_silhouetteToggle);
            }
            if (_silhouetteState != null)
            {
                _silhouetteState.text = on ? "已开启" : "已关闭";
                _silhouetteState.color = on ? SkinAccent : SkinDim;
            }
        }

        /// <summary>
        /// 「画面」段最后一行：「镜头模式」跟随 / 死区（点一下切换，立刻生效并落盘）。
        /// 玩法职责：只写 <see cref="CameraModeRules"/>（PlayerPrefs 键 poseSnakeCameraMode），
        /// 相机机架下一帧就读到；旧模式（跟随）的行为一行不改，新模式（死区）见 CameraDeadzoneRules。
        /// 一个按钮 + 一行说明 = 一个导航 id（UiNavSpec.SettingsCameraMode），不占两行焦点。
        /// </summary>
        private void AddCameraModeRow(RectTransform content, ref float y)
        {
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("CameraModeRow", content, y, ActionRowH + SliderToDesc + DescH);
            ActionRowLabel(row, "镜头模式");
            Button b = UiKit.NewButton("CameraModeButton", row, "死区（默认）", UiArt.SettingsButtonFontSize,
                SkinBase, SkinMain);
            SkinNeutralButton(b);
            UiKit.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightEdge - 320f, 0f), new Vector2(320f, ActionRowH));
            b.onClick.AddListener(delegate { ToggleCameraMode(); });
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsCameraMode, b);
            MapRow(UiNavSpec.SettingsCameraMode, row);
            _cameraModeButton = b;
            _cameraModeText = b.GetComponentInChildren<Text>();
            RowCaption(row, -(ActionRowH + SliderToDesc),
                "死区 = 头在屏幕中央 25% 内镜头完全不动、出框才缓动（0.35s），墙外也允许露出来；跟随 = 旧模式，行为原样保留");
            y -= ActionRowH + SliderToDesc + DescH;

            RefreshCameraModeRow();
        }

        /// <summary>切换镜头模式（跟随 ⇄ 死区）：立刻落盘，下一帧相机按新模式跑。</summary>
        private void ToggleCameraMode()
        {
            CameraMode next = CameraModeRules.Current == CameraMode.Deadzone ? CameraMode.Legacy : CameraMode.Deadzone;
            CameraModeRules.Save(next);
            RefreshCameraModeRow();
            Emit(next == CameraMode.Deadzone
                ? "镜头模式：死区（头在中央 25% 内镜头不动，出框才按 0.35s 缓动追）"
                : "镜头模式：跟随（旧模式，行为未改）");
            if (Changed != null) Changed();
        }

        /// <summary>按钮读数同步到 <see cref="CameraModeRules.Current"/>（打开面板 / 切换都走这一处）。</summary>
        private void RefreshCameraModeRow()
        {
            bool deadzone = CameraModeRules.Current == CameraMode.Deadzone;
            if (_cameraModeText != null)
            {
                _cameraModeText.text = deadzone ? "死区（默认）" : "跟随（旧模式）";
                _cameraModeText.color = deadzone ? SkinAccent : SkinDim;
            }
            if (_cameraModeButton != null)
            {
                Image img = _cameraModeButton.targetGraphic as Image;
                // 纸卡按钮只换 tint：选中 = 原色奶油，未选中 = 压暗一点的奶油（深棕字两边都读得清）
                if (img != null) img.color = deadzone ? Color.white : new Color(0.55f, 0.58f, 0.62f, 1f);
            }
        }

        /// <summary>
        /// 「画面」段：「撞墙即死」开关（**默认关 = 不死**：玩家撞墙只是贴住墙内沿沿墙滑行）。
        /// 玩法职责：只写 <see cref="CollisionRules.PlayerWallLethal"/>（立刻落盘到
        /// <c>PlayerPrefs.poseSnakeWallLethal</c>，并写设置版本 <c>poseSnakeSettingsVer</c> = 2），
        /// 裁决层下一帧就读到 —— 不需要重开一局。老存档的「会死」由 <see cref="CollisionRules.MigrateSettingsIfNeeded"/>
        /// 在启动读档时清成 0，所以面板一打开状态字就是「不死」。
        /// 关着时：头被 clamp 在 GameConfig.Snake.WallPad 内沿、保留切向速度沿墙滑行，不死亡 / 不散落 / 不出音效；
        /// AI 不受影响，撞墙照旧死。写法照 <see cref="AddSilhouetteRow"/>：勾选框 + 标签 + 右侧状态字 + 一句白话说明。
        /// </summary>
        private void AddWallLethalRow(RectTransform content, ref float y)
        {
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("WallLethalRow", content, y, ToggleRowH + SliderToDesc + DescH);
            _wallLethalToggle = SkinToggle("WallLethalToggle", row, CollisionRules.PlayerWallLethal);
            PlaceToggle(_wallLethalToggle, row);
            if (_nav != null) _nav.BindToggle(UiScreenId.Settings, UiNavSpec.SettingsWallLethal, _wallLethalToggle);
            MapRow(UiNavSpec.SettingsWallLethal, row);
            _wallLethalToggle.onValueChanged.AddListener(delegate(bool on)
            {
                if (_syncing) return;
                CollisionRules.PlayerWallLethal = on;
                SyncWallLethalToggle();
                Sfx.Play(SfxId.UiClick);   // Toggle 不走 Button.onClick，补一声（静音时 Play 自己 return）
                Emit(on
                    ? "撞墙即死：开（头撞边界墙当场死亡）"
                    : "撞墙即死：关（玩家撞墙只是贴住墙内沿，AI 照旧撞墙死）");
            });
            ToggleRowLabel(row, "撞墙即死（关闭后撞墙只是贴住）");
            // 初始字 = 默认状态（不死）；下面 SyncWallLethalToggle 会再按真实存档值同步一次
            _wallLethalState = RowState(row);
            _wallLethalState.text = "不死";
            _wallLethalState.color = SkinAccent;
            RowCaption(row, -(ToggleRowH + SliderToDesc),
                "默认关 = 撞墙只贴住墙内沿滑行（不死、不散落、不出音效）；开着 = 一碰边界墙就死；只影响玩家（存档键 poseSnakeWallLethal）");
            y -= ToggleRowH + SliderToDesc + DescH;

            SyncWallLethalToggle();
        }

        /// <summary>把「撞墙即死」开关与状态字同步到 <see cref="CollisionRules.PlayerWallLethal"/>（打开面板 / 切换都走这一处）。</summary>
        private void SyncWallLethalToggle()
        {
            bool on = CollisionRules.PlayerWallLethal;
            if (_wallLethalToggle != null)
            {
                _syncing = true;
                _wallLethalToggle.isOn = on;
                _syncing = false;
                UiKit.SyncToggle(_wallLethalToggle);
            }
            if (_wallLethalState != null)
            {
                _wallLethalState.text = on ? "会死" : "不死";
                _wallLethalState.color = on ? SkinDanger : SkinAccent;
            }
        }

        private void AddLeaderboardRow(RectTransform content, ref float y)
        {
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("LeaderboardRow", content, y, ToggleRowH + SliderToDesc + DescH);
            _leaderboardToggle = SkinToggle("LeaderboardToggle", row, HudView.LeaderboardPrefOn);
            PlaceToggle(_leaderboardToggle, row);
            if (_nav != null) _nav.BindToggle(UiScreenId.Settings, UiNavSpec.SettingsLeaderboard, _leaderboardToggle);
            MapRow(UiNavSpec.SettingsLeaderboard, row);
            ToggleRowLabel(row, "显示排行榜");
            _leaderboardState = RowState(row);
            RowCaption(row, -(ToggleRowH + SliderToDesc),
                "默认关；开启后显示单人和双人局内实时榜，不影响顶部名次和结算。");
            y -= ToggleRowH + SliderToDesc + DescH;
            _leaderboardToggle.onValueChanged.AddListener(delegate(bool on)
            {
                if (_syncing) return;
                HudView.SetLeaderboardEnabled(on);
                SyncLeaderboardToggle();
                Sfx.Play(SfxId.UiClick);
            });
            SyncLeaderboardToggle();
        }

        private void SyncLeaderboardToggle()
        {
            if (_leaderboardToggle == null) return;
            bool on = HudView.LeaderboardPrefOn;
            _leaderboardToggle.SetIsOnWithoutNotify(on);
            RefreshSwitchSkin(_leaderboardToggle);
            _leaderboardState.text = on ? "已开启" : "已关闭";
            _leaderboardState.color = on ? SkinAccent : SkinDim;
        }

        /// <summary>
        /// 「角色」段的两行步进器（1P / 2P 共用一套画法）：◀ 上一个 / 当前角色名 / 下一个 ▶。
        /// 玩法职责：只写 <see cref="PoseSettingsStore"/> 并立刻落盘；**下一局开局生效**（局内不热切，避免蛇头与配色突变）。
        /// 2P 与 1P 选中同一个角色是允许的（不做强制去重）。
        /// </summary>
        private void AddSkinRow(RectTransform content, ref float y, int player)
        {
            bool second = player != 1;
            // 按钮行 40 高：左边 1P / 2P 标题，右边「◀ 上一个 | 角色名 160 | 下一个 ▶」三件套（右对齐到 724）
            y -= LeadGap(RowGap);
            float rowH = second ? ActionRowH + SliderToDesc + DescH : ActionRowH;
            RectTransform row = NewRow(second ? "Skin2Row" : "SkinRow", content, y, rowH);

            ActionRowLabel(row, second ? UiTexts.SkinLabel2P : UiTexts.SkinLabel1P);

            Button prev = UiKit.NewButton(second ? "Skin2Prev" : "SkinPrev", row, UiTexts.SkinPrev, UiArt.SettingsButtonFontSize,
                SkinBase, SkinMain);
            SkinNeutralButton(prev);
            UiKit.Place((RectTransform)prev.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightEdge - 320f, 0f), new Vector2(80f, ActionRowH));
            prev.onClick.AddListener(delegate { StepSkin(player, -1); });
            if (_nav != null)
            {
                if (second) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsSkin2Prev, prev);
                else _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsSkinPrev, prev);
            }

            // 名字按 150 宽截断（UiTexts.FitName），160 的显示槽里不换行不溢出
            Text value = UiKit.NewText(second ? "Skin2Value" : "SkinValue", row,
                UiTexts.FitName(SkinCatalog.DefaultName, 150f, UiArt.SettingsButtonFontSize), UiArt.SettingsButtonFontSize,
                SkinAccent, TextAnchor.MiddleCenter);
            UiKit.Place(value.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightEdge - 240f, -(ActionRowH - 20f) * 0.5f), new Vector2(160f, 20f));
            if (second) _skinValue2P = value;
            else _skinValue1P = value;

            Button next = UiKit.NewButton(second ? "Skin2Next" : "SkinNext", row, UiTexts.SkinNext, UiArt.SettingsButtonFontSize,
                SkinBase, SkinMain);
            SkinNeutralButton(next);
            UiKit.Place((RectTransform)next.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightEdge - 80f, 0f), new Vector2(80f, ActionRowH));
            next.onClick.AddListener(delegate { StepSkin(player, 1); });
            if (_nav != null)
            {
                if (second) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsSkin2Next, next);
                else _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsSkinNext, next);
            }
            if (second)
            {
                MapRow(UiNavSpec.SettingsSkin2Prev, row);
                MapRow(UiNavSpec.SettingsSkin2Next, row);
                RowCaption(row, -(ActionRowH + SliderToDesc),
                    "双人模式可分别选择六款角色，也可选择同一款");
            }
            else
            {
                MapRow(UiNavSpec.SettingsSkinPrev, row);
                MapRow(UiNavSpec.SettingsSkinNext, row);
            }

            y -= rowH;
            RefreshSkinRow(player);
        }


        /// <summary>
        /// 上一个 / 下一个：在六款角色上循环，选中即写设置并落盘。
        /// </summary>
        private void StepSkin(int player, int delta)
        {
            int count = SkinCatalog.Count;
            if (count <= 0)
            {
                Emit("没有可用的角色：Resources/Baked/skins.json 未就绪，保持「" + SkinCatalog.DefaultName + "」");
                return;
            }

            bool second = player != 1;
            PoseSettings p = PoseSettingsStore.Current;
            int slot = SkinCatalog.StepIndex(second ? p.EffectiveSkin2P : p.SkinId, delta);
            string skinId = SkinCatalog.IdAt(slot);
            if (second) p.SkinId2P = skinId;
            else p.SkinId = skinId;
            PoseSettingsStore.Current = p;
            PoseSettingsStore.Save();   // 角色走 skin 键（poseSnakeSkinId / poseSnakeSkin2），与滑块那组 poseSnakePose.* 互不覆盖

            RefreshSkinRow(player);
            string name = SkinCatalog.NameAt(slot);
            Emit((second ? UiTexts.SkinLabel2P : UiTexts.SkinLabel1P) + "：" + name + "（下一局生效）");
            if (Changed != null) Changed();
        }

        /// <summary>刷新角色名（打开面板 / 切换 / 目录为空时都走这一处；1P / 2P 各调一次）。</summary>
        private void RefreshSkinRow(int player)
        {
            if (player == 1)
            {
                if (_skinValue1P == null) return;
                _skinValue1P.text = UiTexts.FitName(SkinCatalog.NameOf(PoseSettingsStore.Current.SkinId), 150f, UiArt.SettingsButtonFontSize);
                _skinValue1P.color = SkinCatalog.Count > 0 ? SkinAccent : SkinDim;
                return;
            }

            if (_skinValue2P == null) return;
            string skinId2 = PoseSettingsStore.Current.EffectiveSkin2P;
            _skinValue2P.text = UiTexts.FitName(SkinCatalog.NameOf(skinId2), 150f, UiArt.SettingsButtonFontSize);
            _skinValue2P.color = SkinCatalog.Count > 0 ? SkinAccent : SkinDim;
        }

        private void AddHandRow(RectTransform content, ref float y)
        {
            // 按钮行 40 高：左边「控制手」，右边两颗 150×40（间距 10，合计 310，右对齐到 724）
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("HandRow", content, y, ActionRowH);
            ActionRowLabel(row, "控制手");
            _handButtons = new Button[HandModes.Length];
            _handTexts = new Text[HandModes.Length];
            string[] names = { "右手（默认）", "左手" };
            for (int i = 0; i < HandModes.Length; i++)
            {
                PoseHandMode mode = HandModes[i];
                Button b = UiKit.NewButton("Hand" + i, row, names[i], UiArt.SettingsButtonFontSize, SkinBase, SkinMain);
                SkinNeutralButton(b);
                UiKit.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(RightEdge - 310f + i * 160f, 0f), new Vector2(150f, ActionRowH));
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
            MapRow(UiNavSpec.SettingsHand0, row);
            MapRow(UiNavSpec.SettingsHand1, row);
            y -= ActionRowH;
        }

        private void AddLogRow(RectTransform content, ref float y)
        {
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("LogRow", content, y, ToggleRowH);
            _logToggle = SkinToggle("LogToggle", row, true);
            PlaceToggle(_logToggle, row);
            if (_nav != null) _nav.BindToggle(UiScreenId.Settings, UiNavSpec.SettingsLogToggle, _logToggle);
            MapRow(UiNavSpec.SettingsLogToggle, row);
            _logToggle.onValueChanged.AddListener(delegate(bool on)
            {
                if (_syncing) return;
                if (_log != null) _log.Enabled = on;
                Sfx.Play(SfxId.UiClick);   // Toggle 不走 Button.onClick，补一声（静音时 Play 自己 return）
                Emit(on ? "体感日志：录制中" : "体感日志：已暂停");
            });
            ToggleRowLabel(row, "录制体感日志");
            _logCount = RowState(row);
            _logCount.text = "0 条";
            _logCount.color = SkinAccent;
            y -= ToggleRowH;
        }

        private void AddLogButtons(RectTransform content, ref float y)
        {
            // 按钮行 40 高：左边「体感日志导出」，右边三颗 110×40（3×110 + 2×10 = 350，右对齐到 724）
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("LogButtons", content, y, ActionRowH);
            ActionRowLabel(row, "体感日志导出");
            Button json = UiKit.NewButton("ExportJson", row, "导出 JSON", UiArt.SettingsButtonFontSize, SkinBase, SkinMain);
            SkinNeutralButton(json);
            UiKit.Place((RectTransform)json.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(RightEdge - 350f, 0f), new Vector2(110f, ActionRowH));
            json.onClick.AddListener(delegate { ExportLog(true); });
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsLogJson, json);
            Button csv = UiKit.NewButton("ExportCsv", row, "导出 CSV", UiArt.SettingsButtonFontSize, SkinBase, SkinMain);
            SkinNeutralButton(csv);
            UiKit.Place((RectTransform)csv.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(RightEdge - 230f, 0f), new Vector2(110f, ActionRowH));
            csv.onClick.AddListener(delegate { ExportLog(false); });
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsLogCsv, csv);
            Button clear = UiKit.NewButton("Clear", row, "清空", UiArt.SettingsButtonFontSize, SkinBase, SkinMain);
            UiKit.Place((RectTransform)clear.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(RightEdge - 110f, 0f), new Vector2(110f, ActionRowH));
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsLogClear, clear);
            clear.onClick.AddListener(delegate
            {
                if (_log == null) { Emit("未接入体感日志"); return; }
                _log.Clear();
                Emit("体感日志已清空");
            });
            MapRow(UiNavSpec.SettingsLogJson, row);
            MapRow(UiNavSpec.SettingsLogCsv, row);
            MapRow(UiNavSpec.SettingsLogClear, row);
            y -= ActionRowH;
        }

        /// <summary>
        /// 「显示碰撞盒」调试开关（**默认关**）：打开后场内每条蛇的碰撞圆被描出来
        /// （蛇身每节一个圆 + 蛇头 HeadRadius 那一圈；玩家 #63E4E4、AI #FF7A7A，α0.7、只描边不填充）。
        /// 玩法职责：只写 <see cref="HitboxDebug.Enabled"/>（立刻落盘 <c>PlayerPrefs.poseSnakeShowHitbox</c> +
        /// 一行 `[Debug]` 日志），表现层**下一帧**就读到；关掉时 <c>ArenaRenderer.DrawHitboxes</c> 一个顶点都不提交。
        /// 位置 = 「体感识别诊断」调试区、性能读数开关之前（见 <see cref="UiNavSpec.SettingsHitbox"/>）。
        /// </summary>
        private void AddHitboxRow(RectTransform content, ref float y)
        {
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("HitboxRow", content, y, ToggleRowH + SliderToDesc + DescH);
            _hitboxToggle = SkinToggle("HitboxToggle", row, HitboxDebug.Enabled);
            PlaceToggle(_hitboxToggle, row);
            if (_nav != null) _nav.BindToggle(UiScreenId.Settings, UiNavSpec.SettingsHitbox, _hitboxToggle);
            MapRow(UiNavSpec.SettingsHitbox, row);
            _hitboxToggle.onValueChanged.AddListener(delegate(bool on)
            {
                if (_syncing) return;
                HitboxDebug.Enabled = on;        // 写存档 + 打 [Debug] 日志；渲染层下一帧生效
                SyncHitboxToggle();
                Sfx.Play(SfxId.UiClick);         // Toggle 不走 Button.onClick，补一声（静音时 Play 自己 return）
                Emit(on
                    ? "显示碰撞盒：开（每条蛇的碰撞圆轮廓，玩家1 青 · AI 红 · 半透明细描边）"
                    : "显示碰撞盒：关（渲染层不再提交任何碰撞盒顶点）");
            });
            ToggleRowLabel(row, "显示碰撞盒（调试）");
            _hitboxState = RowState(row);
            _hitboxState.text = "关";
            _hitboxState.color = SkinDim;
            RowCaption(row, -(ToggleRowH + SliderToDesc),
                "把每条蛇的碰撞圆描出来：身体每节一个圆、头按 1.12× 身体半径画一圈；只画视口内的蛇，关闭时零顶点（poseSnakeShowHitbox）");
            y -= ToggleRowH + SliderToDesc + DescH;

            SyncHitboxToggle();
        }

        /// <summary>「显示碰撞盒」开关与状态字同步到 <see cref="HitboxDebug.Enabled"/>（打开面板 / 切换都走这一处）。</summary>
        private void SyncHitboxToggle()
        {
            bool on = HitboxDebug.Enabled;
            if (_hitboxToggle != null)
            {
                _syncing = true;
                _hitboxToggle.isOn = on;
                _syncing = false;
                UiKit.SyncToggle(_hitboxToggle);
            }
            if (_hitboxState != null)
            {
                _hitboxState.text = on ? "开" : "关";
                _hitboxState.color = on ? SkinAccent : SkinDim;
            }
        }

        /// <summary>
        /// 「性能读数」调试开关（**开发版才建**：<see cref="UiDevPolicy.TestButtons"/>）。
        /// 局内左下角那行 FPS / ms 默认**隐藏**（PlayerPrefs 存档键 <see cref="HudView.PerfPrefKey"/> 缺省 0），
        /// 这里一键开 / 关：写存档 + **立即生效**（不用重启、不用换局）+ 一行 `[Perf]` 日志。
        /// 位置 = 「体感识别诊断」小节末尾（设置面板的调试区，紧跟在导出 / 清空日志之后）。
        /// 遥控器可达：绑到导航图里的**可选节点** <see cref="UiNavSpec.SettingsPerf"/>（settings.perf，
        /// 只在开发版进图，正式包连这个 key 都没有）—— OK 走 Button.OnSubmit → onClick → <see cref="TogglePerf"/>，
        /// 与鼠标 / 触摸它同一条回调。
        /// </summary>
        private void AddPerfRow(RectTransform content, ref float y)
        {
            if (!UiDevPolicy.TestButtons) return;   // 正式包不建这个开发入口（存档键本身仍然生效）
            y -= LeadGap(RowGap);
            RectTransform row = NewRow("PerfRow", content, y, ActionRowH);
            ActionRowLabel(row, "性能读数（开发版）");

            _perfButton = UiKit.NewButton("PerfToggle", row, "性能读数：关", UiArt.SettingsButtonFontSize, SkinBase, SkinMain);
            SkinNeutralButton(_perfButton);
            UiKit.Place((RectTransform)_perfButton.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightEdge - 190f, 0f), new Vector2(190f, ActionRowH));
            _perfButton.onClick.AddListener(delegate { TogglePerf(); });   // 点击音由 UiKit.NewButton 自带
            // 遥控器焦点：注册到 settings.perf（开发版才在图里）。BuildPanel 先跑、Build 里的
            // nav.Commit(Settings) 后跑，所以这里注册的控件一定赶得上 Commit 写显式导航。
            if (_nav != null) _nav.BindButton(UiScreenId.Settings, UiNavSpec.SettingsPerf, _perfButton);
            MapRow(UiNavSpec.SettingsPerf, row);
            _perfButtonText = _perfButton.GetComponentInChildren<Text>();

            _perfState = UiKit.NewText("State", row, "隐藏", UiArt.SettingsReadoutFontSize, SkinDim, TextAnchor.MiddleRight);
            UiKit.Place(_perfState.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightEdge - 190f - 12f - StateW, -(ActionRowH - 18f) * 0.5f), new Vector2(StateW, 18f));

            y -= ActionRowH;
            SyncPerfRow();
        }

        /// <summary>性能读数开 / 关（写存档 + 立即作用到局内 HUD，见 <see cref="HudView.SetPerfEnabled"/>）。</summary>
        private void TogglePerf()
        {
            bool on = !HudView.PerfPrefOn;
            HudView.SetPerfEnabled(on);
            SyncPerfRow();
            Emit(on ? "性能读数：显示（左下角 FPS / ms）" : "性能读数：隐藏（左下角留空）");
        }

        /// <summary>按钮文字 / 右侧状态跟着存档值走（建行、打开面板、切换之后各同步一次）。</summary>
        private void SyncPerfRow()
        {
            bool on = HudView.PerfPrefOn;
            if (_perfButtonText != null) _perfButtonText.text = on ? "性能读数：开" : "性能读数：关";
            if (_perfState != null)
            {
                _perfState.text = on ? "显示" : "隐藏";
                _perfState.color = on ? SkinAccent : SkinDim;
            }
        }

        // ------------------------------------------------------------------
        // 对外
        // ------------------------------------------------------------------

        /// <summary>
        /// 设置层置顶（同一套弹层规则）：它建在 HUD 之后，默认已经压住榜单；但暂停层被 BringToFront()
        /// 顶到最上之后，从暂停页打开设置就会被暂停遮罩盖住 —— 所以打开时也要自己置顶。
        /// </summary>
        public void BringToFront()
        {
            if (_root != null) _root.SetAsLastSibling();
        }

        /// <summary>换局 / 进游戏时显示胶囊（标题页隐藏）。</summary>
        public void Show()
        {
            UiKit.SetActive(_root, true);
            SetOpen(false);
        }

        /// <summary>隐藏整个设置（标题页 / 结算页）。</summary>
        public void Hide()
        {
            if (_poseSaveTimer >= 0f) FlushPoseSave("已保存");   // 别把还没落盘的滑条值一起藏掉
            SetModePopup(false);
            UiKit.SetActive(_root, false);
        }

        /// <summary>展开 / 收起面板；展开时从两个 store 同步一次当前值，并把滚动落回当前焦点行。</summary>
        public void SetOpen(bool open)
        {
            _open = open;
            UiKit.SetActive(_panel, open);
            UiKit.SetActive(_capsule, !open);
            if (open)
            {
                BringToFront();
                SyncFromStores();
                SetModePopup(false);
                // 开面板时不要从「上次滚到哪」开始动画：直接落到当前焦点行（通常是第一条滑条 = 顶部）
                if (_scroll != null)
                {
                    _scroll.SetFocused(FocusedRow());
                    _scroll.SnapToFocus();
                }
            }
            else
            {
                // 收起面板时把还没落盘的滑条值立刻写掉（用户「拖一下 → 马上关面板」不能丢值；
                // 没有待写改动就什么都不做，免得每次开关面板都刷一行日志）
                if (_poseSaveTimer >= 0f) FlushPoseSave("已保存");
                SetModePopup(false);
            }
        }

        /// <summary>
        /// 当前焦点所在的整行（滚动用）。焦点 key 由 <see cref="UiNav.FocusedKey"/> 给；
        /// 没有映射的行（例如模式弹层里的控件）返回 null —— 滚动保持不动。
        /// </summary>
        private RectTransform FocusedRow()
        {
            if (_nav == null) return null;
            string key = _nav.FocusedKey;
            if (string.IsNullOrEmpty(key)) return null;
            RectTransform row;
            return _rows.TryGetValue(key, out row) ? row : null;
        }

        /// <summary>鼠标滚轮（可选入口）：面板打开时滚一格 = 60px；读不到旧版 Input 就静默跳过。</summary>
        private void HandleWheel()
        {
            if (_scroll == null) return;
            float delta = 0f;
            try { delta = UnityEngine.Input.mouseScrollDelta.y; }
            catch (Exception) { return; }
            if (delta > 0.01f || delta < -0.01f) _scroll.ScrollBy(-delta * WheelStepPx);
        }

        /// <summary>绑上体感日志（导出 / 条数 / 录制开关都走它）。</summary>
        public void BindLog(PoseLog log)
        {
            _log = log;
            SyncLogToggle();
        }

        /// <summary>
        /// 每帧刷新：**先跑滚动**（焦点行跟着 D-pad 走、τ=0.08s 插值、指示条），然后是滑条的落盘防抖，
        /// 最后才是 4Hz 诊断读数。滚动必须在 <c>model == null</c> 的早退之前 —— 否则准备阶段没 HUD 数据时
        /// 列表就滚不动了；防抖同理（关掉读数刷新也不能拖住写盘）。
        /// </summary>
        public void Tick(HudModel model, float realDt)
        {
            if (!_open) return;
            if (_scroll != null)
            {
                _scroll.SetFocused(FocusedRow());
                HandleWheel();
                _scroll.Tick(realDt);
            }
            // 滑块落盘防抖：最后一次 onValueChanged 之后满 300ms 才合并写一次 PlayerPrefs
            if (_poseSaveTimer >= 0f)
            {
                _poseSaveTimer -= realDt;
                if (_poseSaveTimer <= 0f) FlushPoseSave("已保存");
            }
            if (model == null) return;
            _diagTimer += realDt;
            if (_diagTimer < 0.25f) return;
            _diagTimer = 0f;
            RefreshDiag(model);
        }

        // ------------------------------------------------------------------
        // 调试参数落盘（方案 B：**全局一份**，不分角色）
        //   · 键名规则 poseSnakePose.<参数名>，常量分别在 TuningStore.Pref* 与 PoseSettingsStore.Pref*；
        //   · 滑块：onValueChanged 只标记「待写」，300ms 内没有新改动才真正落盘（一次拖动只写一次）；
        //   · 开关 / 恢复默认：立即写；
        //   · 每次落盘打**一行** [Tuning] 日志（16 项合并），方便 logcat 里一条就看完。
        // ------------------------------------------------------------------

        /// <summary>标脏：滑块改了值，重启落盘倒计时（300ms 内再改就继续顺延）。</summary>
        private void MarkPoseDirty()
        {
            _poseSaveTimer = SaveDebounceSec;
        }

        /// <summary>
        /// 立刻把 16 项调试参数写进 PlayerPrefs（两个 store 各写自己那一组键）+ 打一行日志，然后清掉待写标记。
        /// verb = 日志动词（「已保存」/「已恢复默认」）。写失败只告警，不影响本局内存值。
        /// </summary>
        private void FlushPoseSave(string verb)
        {
            _poseSaveTimer = -1f;
            Tuning t = TuningStore.Current;
            PoseSettings p = PoseSettingsStore.Current;
            TuningStore.Save();
            PoseSettingsStore.SavePose();
            Debug.Log("[Tuning] " + verb + " " + PoseTuningSummary(p, t)
                + "（16 项 · PlayerPrefs poseSnakePose.* · 全局一份）");
        }

        /// <summary>落盘日志的一行读数（顺序 = 面板里的视觉顺序；数值口径与滑块读数一致）。</summary>
        private static string PoseTuningSummary(PoseSettings p, Tuning t)
        {
            StringBuilder sb = new StringBuilder(220);
            sb.Append("圆心高度=").Append(FormatPref(p.CenterT));
            sb.Append(" 圆心左右=").Append(Mathf.Abs(p.CenterXManual) < 0.0001f ? "自动" : FormatPref(p.CenterXManual));
            sb.Append(" 最小转弯半径=").Append(FormatPref(t.MinRadiusMul));
            sb.Append(" 速度下限=").Append(FormatPref(p.SpeedMin));
            sb.Append(" 速度上限=").Append(FormatPref(p.SpeedMax));
            sb.Append(" 起速距离=").Append(FormatPref(p.SpeedNear));
            sb.Append(" 满速距离=").Append(FormatPref(p.SpeedFar));
            sb.Append(" 速度平滑=").Append(FormatPref(p.SpeedSmooth));
            sb.Append(" 减速强度=").Append(FormatPref(t.SlowStrength));
            sb.Append(" 减速尺度=").Append(FormatPref(t.SlowScale));
            sb.Append(" 加粗=").Append(FormatPref(t.GirthMax));
            sb.Append(" 静止保护=").Append(FormatPref(t.RespawnFreeze));
            sb.Append(" AI难度=").Append(FormatPref(t.AiLevel));
            sb.Append(" AI失误=").Append(FormatPref(t.AiMistake));
            sb.Append(" AI压迫=").Append(FormatPref(t.AiPressure));
            return sb.ToString();
        }

        /// <summary>PlayerPrefs 里的浮点一律两位小数 + 不变文化（德语环境里日志别出现 0,80）。</summary>
        private static string FormatPref(float value)
        {
            return value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------
        // 滚动读数（截图 / 离线断言的取证入口；不参与游戏逻辑）
        // ------------------------------------------------------------------

        /// <summary>内容当前滚动偏移（参考像素，0 = 顶部）。</summary>
        public float ScrollOffset
        {
            get { return _scroll != null ? _scroll.Offset : 0f; }
        }

        /// <summary>可滚动距离 = 内容高 − 视口高。</summary>
        public float ScrollRange
        {
            get { return _scroll != null ? _scroll.ScrollRange : 0f; }
        }

        /// <summary>内容总高（参考像素）。</summary>
        public float ScrollContentHeight
        {
            get { return _scroll != null ? _scroll.ContentHeight : 0f; }
        }

        /// <summary>视口高（参考像素，设计值 398）。</summary>
        public float ScrollViewportHeight
        {
            get { return _scroll != null ? _scroll.ViewportHeight : 0f; }
        }

        /// <summary>一行 / 整体滚动的读数（一行日志，截图与离线断言都用它）。</summary>
        public string DescribeScroll()
        {
            return "content.y=" + ScrollOffset.ToString("0.0") + " / range=" + ScrollRange.ToString("0.0")
                + " / 视口=" + ScrollViewportHeight.ToString("0.0") + " / 内容=" + ScrollContentHeight.ToString("0.0")
                + " / 焦点行=" + (_scroll != null && FocusedRow() != null ? FocusedRow().name : "无");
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
                case Kind.MinRadius: return t.MinRadiusMul;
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
                case Kind.MinRadius: return UiFormat.OneDecimal(value) + "×";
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
            MarkPoseDirty();   // 落盘防抖：拖完 300ms 才写一次 PlayerPrefs（不是每帧刷盘）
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
                case Kind.MinRadius: t.MinRadiusMul = value; TuningStore.Current = t; break;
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
            RefreshSkinRow(1);
            RefreshSkinRow(2);
            SyncLogToggle();
            SyncMuteToggle();
            SyncBgmToggle();
            SyncSilhouetteToggle();
            RefreshCameraModeRow();
            SyncWallLethalToggle();
            SyncLeaderboardToggle();
            SyncHitboxToggle();   // 「显示碰撞盒」调试开关：跟随存档 poseSnakeShowHitbox
            SyncPerfRow();     // 「性能读数」调试开关：跟随 PlayerPrefs 存档值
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
                if (img != null) img.color = on ? Color.white : new Color(0.55f, 0.58f, 0.62f, 1f);
                if (_handTexts[i] != null) _handTexts[i].color = on ? SkinAccent : SkinDim;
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
                _readout.Append("半径 ").Append(UiFormat.OneDecimal(t.MinRadiusMul)).Append('×');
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
                color = SkinDim;
            }
            else if (pose.Seen)
            {
                state = "识别中";
                color = SkinAccent;
            }
            else if (pose.Hold)
            {
                state = "信号弱·保持";
                color = SkinWarn;
            }
            else
            {
                state = "未识别到人";
                color = SkinDanger;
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




