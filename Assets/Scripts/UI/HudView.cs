using System.Text;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Config;
using PoseSnake.Core;
using PoseSnake.Input;
using PoseSnake.Presentation;

namespace PoseSnake.UI
{
    /// <summary>
    /// 局内 HUD 总装（2026-11-30 第七轮：**顶部抬头带 = 网页版那套版式**，1P / 2P 同一套结构）。
    ///   · **抬头带**（`Band`，全宽 1920 × 高 198 贴屏幕顶；带高 = 取景框 170 + 上下各 14）：竖向微渐变 + 底边 1px 亮线、
    ///     四角 L 形角标、带内 2 条（单人）/ 4 条（双人）竖直分隔线、中央下方一枚 8×8 菱形；
    ///     带内从左到右 = 取景框 | 名次 | 中央倒计时 | 名次 | 取景框（单人只有左框 + 右名次）；
    ///   · **大字号名次**（本轮重点）：单人只在屏幕右侧留一个右对齐的 `3 / 8`（72px、玩家1 色），
    ///     双人左右各一个、分居中央倒计时两侧（左半屏右侧 `4 / 8` 右对齐、右半屏左侧 `5 / 8` 左对齐，64px）；
    ///     **「1P 名次 / 2P 名次 / 我的名次 / 共 8 位玩家」这些标签与小字一个都不建、不显示** ——
    ///     上一轮那张卡头名次行（Key / Value / Arrow / Key2 / Value2 / Sep）整组删除；
    ///   · **中央倒计时**：小字「剩余」20px（#C6E8F8 α0.85）在数字正上方 6px，
    ///     数字「2:00」72 Bold 白 #EAF2FF，垂直居中于带内（最后 10 秒仍转橙色告急）；
    ///   · 取景框：300×170 `panel-live`，1P @(24,14)、2P 右上 @(1596,14)，框内保留 1P / 2P 角标、
    ///     红点、`1.00×` 与速度条（速度条贴框下沿内侧）；
    ///   · 排名卡：300×360 `panel-board`（本轮**不动**）：单人贴右下角 8 / 8（1612..1912），
    ///     双人水平居中于屏幕中线 960（810..1110）；卡头只有居中「Rankings」，8 行 × 38；
    ///   · 左侧一列自上而下（全部不交叠）：**抬头带（含取景框 14..184）→ 道具条 206..302 →
    ///     设置胶囊 310..336 → 信息卡 344..（单人 448 / 双人 504）→ 状态胶囊（单人 456 / 双人 512）**；
    ///     道具条挂在各自取景框正下方（2P 玩家2 挂右上框下方），提示文本放进取景框内下半部
    ///     （16px、距框底 34 = 让开 24 高的速度条后 10；1P 左框一份、2P 左右框各一份）；
    ///   · 性能面板：左下角（**默认隐藏**，存档键 <see cref="PerfPrefKey"/>；由 UiRoot 挂到画布最上层）；
    ///     小地图已收起不显示；按键提示条已整条删除；
    ///   · 双人模式按照 <see cref="HudLayout"/> 左右镜像，单人隐藏全部 2P 元素。
    /// 玩法职责：只按 <see cref="HudModel"/> 画，不直接读 GameWorld 内部；所有读数走 UiTextSlot 的脏检查；
    /// 「最后 10 秒」的提示在这里只弹一次（不依赖世界事件，重开由 ResetRound 复位）。
    /// 名次不抖的落点：**右对齐（1P / 玩家1）与左对齐（玩家2）都是固定基准**，
    /// 数字从一位数涨到两位数时只朝固定基准的反方向长，右沿 / 左沿一个像素都不动。
    /// </summary>
    public sealed class HudView
    {
        private sealed class BuffChip
        {
            public RectTransform Root;
            public Image Accent;
            public Text TimeText;
            public UiTextSlot TimeSlot;
            public RectTransform Fill;
        }

        /// <summary>
        /// 抬头带里的一枚大字号名次（2026-11-30 第七轮）：**只有一个数字串**（`3 / 8`），
        /// 没有标签、没有小字、没有升降箭头 —— 参考图那块就是纯数字。
        /// 对齐 = 节点的 TextAnchor（单人 / 玩家1 MiddleRight、玩家2 MiddleLeft），
        /// 盒子宽固定 280、贴着各自的固定基准摆，所以名次变化时右沿 / 左沿一个像素都不动。
        /// </summary>
        private sealed class BandRank
        {
            public RectTransform Root;
            public Text Value;
            public UiTextSlot Slot;
            /// <summary>脏检查键（rank × 1000 + total）：没变就不重拼字符串。</summary>
            public int Key;
        }

        /// <summary>一块站位提示（1P 只有 pane 0；2P 左右框各一块，同一句文案、同一尺寸）。</summary>
        private sealed class HintBlock
        {
            public RectTransform Root;
            public Image Accent;
            public Text Text;
        }

        /// <summary>
        /// 名次数字色 = 现有 PlayerColors 主色：玩家1 #B6FF57 绿、玩家2 #FF7AD9 粉。
        /// **单人局用玩家1 色**（本局只有一位真人，抬头带右侧那个大数字就是他的名次）。
        /// </summary>
        private static readonly Color RankColorP1 = UiKit.Hex(GameConfig.Round.PlayerColors[0].Color);
        private static readonly Color RankColorP2 = UiKit.Hex(GameConfig.Round.PlayerColors[1].Color);

        // ------------------------------------------------------------------
        // 两块大件的实测尺寸 / 位置（1920×1080 设计坐标）
        //   · 取景框 `panel-live`：**300×170**，1P @(24,14)；2P 右上 @(1596,14)（1596+300=1896=1920-24）；
        //     尺寸常量已收口到 UiLayout.LiveFrame*（下面的 LiveW/H 只是别名）；
        //   · 右下排名卡 `panel-board`：300×360，本轮**不动** —— 单人 (1612,712)..(1912,1072)、
        //     双人同一张卡居中 960 → (810,712)..(1110,1072)；第 8 行 1020..1058，卡底 1072 不越界。
        // ------------------------------------------------------------------

        // ------------------------------------------------------------------
        // 抬头带（2026-11-30 第七轮）与它左角那块取景框
        //   · 带：UiLayout.TopBand*（198 高、底边亮线、四角 L 角标、2/4 条分隔线、中央菱形）；
        //   · 倒计时：「剩余」20 + 「2:00」72 Bold，数字垂直居中于带内（尺寸见 UiLayout.TopBandTime*）；
        //   · 名次：单人 72（屏幕右侧右对齐）/ 双人 64（中央倒计时两侧各一），尺寸见 UiLayout.TopBandRank*；
        //   · 道具条：各自取景框正下方 8px、左沿对齐框左沿、300×44 ×2（加速 / 磁铁），
        //     1P @(24,206..302)；2P 玩家1 @(24,..)、玩家2 @(1596,..)；
        //   · 提示文本：取景框内下半部居中（16px，最多两行），1P 左框一份、2P 左右框各一份。
        // ------------------------------------------------------------------

        /// <summary>取景框宽 300（= UiLayout.LiveFrameW，塞进抬头带左角的那一档）。</summary>
        public const float LiveW = UiLayout.LiveFrameW;

        /// <summary>取景框高 170（= UiLayout.LiveFrameH）。</summary>
        public const float LiveH = UiLayout.LiveFrameH;

        /// <summary>取景框到屏幕左右边 24（= UiLayout.LiveFrameMargin）。</summary>
        public const float LiveMargin = UiLayout.LiveFrameMargin;

        /// <summary>取景框到屏幕顶边 14（= UiLayout.LiveFrameTop）。</summary>
        public const float LiveTop = UiLayout.LiveFrameTop;

        private RectTransform _root;
        private HudLayout _layout;
        private int _playerCount = 1;

        private MirrorPanel _mirror1;
        private MirrorPanel _mirror2;
        private BuffChip _boost1;
        private BuffChip _magnet1;
        private BuffChip _boost2;
        private BuffChip _magnet2;

        private sealed class SkillChip
        {
            public RectTransform Root;
            public RawImage Icon;
            public UiTextSlot Time;
            public int LayoutSlot = -1;
            public int LegacyRows = -1;
        }

        private readonly SkillChip[,] _skills = new SkillChip[2, PowerupIcons.SkillCount];
        public float SkillStackOffset { get; private set; }

        // ---- 抬头带（Band）：带身渐变 / 底边亮线 / 四角 L 角标 / 竖直分隔线 / 中央菱形 / 倒计时 / 名次 ----
        private RectTransform _band;
        /// <summary>带内 4 条竖直分隔线的槽（单人只启用前 2 条，见 UiLayout.TopBandDivCount）。</summary>
        private readonly RectTransform[] _bandDiv = new RectTransform[4];
        private RectTransform _bandDiamond;
        private RectTransform _bandTimeDock;
        private Text _bandTimeKey;
        private UiTextSlot _timeSlot;
        private BandRank _rankBand1;
        private BandRank _rankBand2;

        private RectTransform _status;
        private Image _statusDot;
        private Text _statusText;
        private UiTextSlot _statusSlot;
        private HudPhase _lastPhase;

        private RectTransform _info;
        private Text[] _infoTags;
        private Text[] _infoLabels;
        private Text[] _infoValues;
        private UiTextSlot[] _infoSlots;
        private Image _infoAccent;
        private Text _infoBuff1;
        private Text _infoBuff2;
        private int _buffKey1;
        private int _buffKey2;
        private readonly StringBuilder _buffBuilder = new StringBuilder(48);

        /// <summary>局内「显示排行榜」的设备本地设置；缺键为关。</summary>
        public const string LeaderboardPrefKey = "poseSnakeShowLeaderboard";

        private LeaderboardCard _card;      // 唯一的排名卡（300×360；单人贴右下角、双人居中 960）
        private LeaderboardView _board;     // 唯一的 8 行列表（同一场比赛同一批蛇，全 HUD 只此一份）
        private MinimapView _minimap;
        private HintBlock _hint1;
        private HintBlock _hint2;

        private Text _perfText;
        private float _perfAccum;
        private int _perfFrames;
        private Unity.Profiling.ProfilerRecorder _perfDrawCalls;
        private Unity.Profiling.ProfilerRecorder _perfVerts;
        private bool _perfRecordersReady;

        /// <summary>性能读数开关的存档键（PlayerPrefs，缺省 **0 = 隐藏**）。设置面板「调试」区可一键切。</summary>
        public const string PerfPrefKey = "poseSnakeShowPerf";

        /// <summary>唯一活着的 HUD 实例（UiRoot 只建一块）：静态开关直接作用到它。</summary>
        private static HudView s_active;

        private bool _perfEnabled;            // 总开关（PlayerPrefs poseSnakeShowPerf，缺省关）
        private bool _perfScreenOn = true;    // 当前屏幕是否允许显示（主页 / 选模式页会收）

        // 「最近 2 秒区间」用桶环存：每帧只更新当前桶的两个标量，0.25s 封一个桶。
        // 8 桶 × 0.25s = 正好 2 秒，与刷新率无关 —— 逐帧环形缓冲在 400 FPS 的编辑器里只够 0.3 秒，
        // 30 FPS 的真机又装不满 128 格，"最近 2 秒"就名不副实。桶里存该桶内的最小/最大 dt，
        // 区间 = min of mins / max of maxes（等价于逐帧 min/max）。全程只有 float 比较与写入，无 LINQ / 拼接 / 装箱。
        private const int PerfBuckets = 8;
        private const float PerfBucketSec = 0.25f;

        // < 0.5ms 的"帧"是同一帧里的重复 Update 或 Time.unscaledTime 的浮点精度毛刺（实测出现过 1.9µs），
        // 记进区间会把 max FPS 顶成几十万；聚合桶仍按真实 dt 累加，时间不丢。
        private const float PerfMinDtSec = 0.0005f;
        private readonly float[] _perfBucketMinDt = new float[PerfBuckets];
        private readonly float[] _perfBucketMaxDt = new float[PerfBuckets];
        private int _perfBucketHead;
        private float _perfCurMinDt;
        private float _perfCurMaxDt;
        private readonly StringBuilder _perfBuilder = new StringBuilder(96);

        private float _hintTimer;

        private bool _infoOpen;
        private bool _lastCallShown;
        private float _lastTimeLeft;
        private bool _visible;
        private bool _pauseHidden;
        private int _infoRows;

        /// <summary>根节点（铺满屏幕，自身不接收点击）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>局内信息层是否展开（按 O / 点镜头框切换）。</summary>
        public bool InfoOpen
        {
            get { return _infoOpen; }
        }

        /// <summary>建整套 HUD（1 人或 2 人都建好两套，2P 元素按布局显隐）。</summary>
        public void Build(RectTransform parent, int playerCount)
        {
            _playerCount = playerCount >= 2 ? 2 : 1;
            _layout = UiLayout.Hud(_playerCount);

            _root = UiKit.NewRect("Hud", parent);
            UiKit.Stretch(_root);

            // **抬头带先建**：它是 HUD 的底板（0..198 全宽），必须画在所有 HUD 元素**下面** ——
            // 取景框从 14 起、下沿到 184，有 91px 压在带内，带身若后建就会把画面顶部盖掉。
            BuildTopBand();

            // 换皮 → v2 `panel-live`：外框已经收进 MirrorPanel 自己（Build 里第一层就是
            // panel-live 九宫格，画面 / 骨架 / 边沿渐隐整块内缩 4px），所以这里不再单独建第二层框。
            // 第三参（split）本轮只影响「1P / 2P 角标」，口径已改为**常驻**（单人也显示 1P），
            // 所以恒传 true。
            _mirror1 = new MirrorPanel();
            _mirror1.Build(_root, 0, true, LiveW, LiveH, delegate { ToggleInfo(); });
            _mirror1.SetPaneIndex(0);   // 槽位 0 = 1P：聚焦只读 ReadyPoseFeed[0] 的上半身 bbox
            _mirror1.SetFocus(true);    // **单人也聚焦**：局内镜头框始终把画面收到自己上半身上
            _mirror2 = new MirrorPanel();
            _mirror2.Build(_root, 1, true, LiveW, LiveH, delegate { ToggleInfo(); });
            _mirror2.SetPaneIndex(1);   // 槽位 1 = 2P
            _mirror2.SetFocus(true);

            // 性能面板**不建在 HUD 根下**：HUD 在标题 / 准备 / 结算会被整块关掉（UiRoot.ShowReady 等），
            // 而产品口径是「一直显示」。它由 UiRoot 在所有层都建完之后挂到画布根的最上层，见 BuildPerf。
            BuildBuffs();
            BuildStatus();
            BuildInfo();
            BuildBottomBar();
            s_active = this;

            SetInfoOpen(false);
            SetPlayerCount(_playerCount);
            SetVisible(true);
        }

        // ------------------------------------------------------------------
        // 搭界面
        // ------------------------------------------------------------------

        /// <summary>
        /// 性能面板：FPS、帧耗时、DrawCall、顶点数、当前降档级别。这些是判断"卡不卡、是不是渲染瓶颈"最直接的四个数；
        /// DrawCall/顶点靠 ProfilerRecorder 取，取不到（非开发包 / 平台不支持）就自动只显示 FPS 与 ms。
        /// parent 必须是画布根，且**在所有层建完之后**才调：没有弹层时性能面板压在最上面
        /// （准备层 / 启动层都盖不住它），也不跟局内 HUD 一起显隐；暂停 / 设置弹层打开时它让位给弹层。
        /// 位置：左下角（原来压在按键条上方 10px；按键条已删，只剩这一行贴着左下角留白，见 UiLayout.PerfBottom），
        /// 一行 460×20、字号 13 不变。**默认隐藏**（存档键 <see cref="PerfPrefKey"/> 缺省 0），
        /// 要用时由设置面板「调试」区的「性能读数」打开（<see cref="SetPerfEnabled"/>），打开后才开始采样与刷新。
        /// 一行长这样：`60 FPS (59~61)  16.67 ms (15.9~17.3)  DC 20  VTX 8k  ·锁60`。
        /// **读数口径（真机验收就看这一行）**：
        ///   · `FPS` = 最近 0.25s 桶内的帧数 ÷ 桶时长（不是瞬时 1/dt，所以不会跳）；
        ///   · `ms` = 同一个 0.25s 桶的平均帧时间 = 1000 ÷ FPS（含脚本 + 引擎 + 提交，不是纯 CPU 时间）；
        ///     括号里是**最近 2 秒**的实测区间（min~max）：ms 的括号下限 ≈ 最快帧、上限 ≈ 最慢帧；
        ///   · `FPS (a~b)` 的 a/b 是 1/最长帧、1/最短帧，与 ms 括号一一对应；
        ///   · 帧率稳在 60（区间几乎不动）且末尾写 `·锁60` ⇒ 被 targetFrameRate 钉在 60，
        ///     **不是 vsync**（工程的 vSyncCount 恒为 0）；要判断"有没有余量"看 ms 上限离 16.6 多远；
        ///   · 末尾 `L1` / `L2` = 自适应降档已经生效（L1 光晕 4→2；L2 再关蛇身羽化）；
        ///     没有这一段 = L0（满画质）；
        ///   · 末尾 `·双人目标30~60` = 双人局（帧率目标 30~60，不追 60）；单人局稳定时写 `·锁60` 或 `·稳态`；
        ///   · 60 帧达标线：ms 平均 ≤ 16.6 且括号上限不要长期贴着 16.6（贴着就是每帧都在预算边缘）。
        /// 编辑器里 `ms` 读的是**不锁帧**的真实帧时间（PresConst.Perf.EditorUncapped），比真机更接近 CPU 成本；
        /// 真机锁 60，ms 恒在 16.6 附近，掉帧时才往上跳。
        /// </summary>
        public void BuildPerf(RectTransform parent)
        {
            if (parent == null) return;
            _perfText = UiKit.NewText("Perf", parent, string.Empty, UiLayout.PerfSize,
                new Color(0.62f, 0.88f, 0.72f, 0.78f), TextAnchor.MiddleLeft);
            UiKit.Place(_perfText.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(UiLayout.PerfX, UiLayout.PerfBottom), new Vector2(UiLayout.PerfW, UiLayout.PerfH));
            // 默认**隐藏**（存档键 poseSnakeShowPerf 缺省 0）：真机启动时左下角是干净的；
            // 要测帧率时在设置面板「调试」区一键打开（写存档 + 立即生效，见 SetPerfEnabled）。
            _perfEnabled = PerfPrefOn;
            ApplyPerfVisibility();
            // 「最上层」的显式保证：画布根的最后一条兄弟 = 最后绘制。
            // 暂停 / 设置弹层打开时会让位（见 UiRoot.SyncOverlayOrder），收起后由 UiRoot 调 RaisePerf 还原。
            RaisePerf();
        }

        /// <summary>
        /// 屏幕级显隐（**只有 UI-v2 的主页 / 菜单两屏会关**）。
        /// 为什么破例：那行字贴在左下角（y≈UX 底），而新菜单页的开发版「测试功能」下排正好也在左下角
        /// （geometry: y=976..1032），两者会叠在一起变成一团糊字（实测截图）。主页/菜单不是对局画面，
        /// 没有可读的帧率语义，所以这两屏收起、进局内/结算/启动层再还原。
        /// **这只是屏幕级闸门**：总开关（<see cref="SetPerfEnabled"/>）关着时，这里怎么置都不会显示。
        /// </summary>
        public void SetPerfVisible(bool on)
        {
            _perfScreenOn = on;
            ApplyPerfVisibility();
        }

        /// <summary>PlayerPrefs 里的开关值（缺省 0 = 隐藏）。设置面板据此显示「开 / 关」。</summary>
        public static bool PerfPrefOn
        {
            get { return PlayerPrefs.GetInt(PerfPrefKey, 0) != 0; }
        }

        /// <summary>
        /// 性能读数总开关：写 PlayerPrefs + **立即**作用到当前 HUD（不用重启、不用换局）+ 一行日志
        /// （`[Perf] 性能读数：显示 / 隐藏`）。唯一入口 = 设置面板「调试」区的「性能读数」按钮
        /// （开发版才建，见 SettingsPanel.AddPerfRow）。
        /// </summary>
        public static void SetPerfEnabled(bool on)
        {
            PlayerPrefs.SetInt(PerfPrefKey, on ? 1 : 0);
            PlayerPrefs.Save();
            Debug.Log("[Perf] 性能读数：" + (on ? "显示" : "隐藏"));
            if (s_active == null) return;
            s_active._perfEnabled = on;
            s_active.ApplyPerfVisibility();
        }

        /// <summary>总开关 × 屏幕级闸门 = 那行字在不在（两处开关的唯一合成点）。</summary>
        private void ApplyPerfVisibility()
        {
            if (_perfText == null) return;
            UiKit.SetActive(_perfText.gameObject, _perfEnabled && _perfScreenOn);
        }

        /// <summary>
        /// 每帧刷新性能文本（由 UiRoot 每帧调，与 HUD 根节点的显隐无关）。
        /// 每帧只做两件事：更新当前 0.25s 桶的 min/max dt、累加聚合桶 —— 不查找、不格式化、不分配。
        /// 文本 0.25s 才重建一次：太频繁会让文本每帧重排，读数反而跳得没法看。
        /// **隐藏时（总开关关 / 当前屏收起）直接返回**：不采样、不重建，窗口清零；
        /// 重新打开后第一行读数是"从打开那一刻开始"的，不会带着上一屏的旧区间。
        /// </summary>
        public void TickPerf(float realDt)
        {
            if (_perfText == null) return;
            if (!_perfEnabled || !_perfScreenOn)
            {
                ResetPerfWindow();
                return;
            }

            if (!_perfRecordersReady)
            {
                _perfRecordersReady = true;
                try
                {
                    _perfDrawCalls = Unity.Profiling.ProfilerRecorder.StartNew(
                        Unity.Profiling.ProfilerCategory.Render, "Draw Calls Count");
                    _perfVerts = Unity.Profiling.ProfilerRecorder.StartNew(
                        Unity.Profiling.ProfilerCategory.Render, "Vertices Count");
                }
                catch (System.Exception)
                {
                    // 平台不支持就直接不显示这两项
                }
            }

            // ---- 每帧：只更新当前桶的两个标量（无查找 / 无字符串 / 无分配）----
            if (!(realDt > 0f)) realDt = 0f;    // NaN / 负值兜底
            if (realDt >= PerfMinDtSec)
            {
                if (_perfCurMinDt <= 0f || realDt < _perfCurMinDt) _perfCurMinDt = realDt;
                if (realDt > _perfCurMaxDt) _perfCurMaxDt = realDt;
            }

            _perfAccum += realDt;
            _perfFrames++;
            if (_perfAccum < PerfBucketSec) return;

            // ---- 0.25s：封一个桶 → 取最近 2 秒的 min/max → 重建整行 ----
            float fps = _perfFrames / Mathf.Max(0.0001f, _perfAccum);
            float ms = 1000f * _perfAccum / Mathf.Max(1, _perfFrames);

            _perfBucketMinDt[_perfBucketHead] = _perfCurMinDt;
            _perfBucketMaxDt[_perfBucketHead] = _perfCurMaxDt;
            _perfBucketHead++;
            if (_perfBucketHead >= PerfBuckets) _perfBucketHead = 0;
            _perfCurMinDt = 0f;
            _perfCurMaxDt = 0f;

            float minDt = 0f;   // 0 = 该桶没有有效样本
            float maxDt = 0f;
            for (int i = 0; i < PerfBuckets; i++)
            {
                float bMin = _perfBucketMinDt[i];
                float bMax = _perfBucketMaxDt[i];
                if (bMin > 0f && (minDt <= 0f || bMin < minDt)) minDt = bMin;
                if (bMax > maxDt) maxDt = bMax;
            }
            bool hasRange = minDt > 0f && maxDt > 0f;

            float fpsMin = hasRange ? 1f / maxDt : fps;     // 帧越长 → FPS 越低（FPS = 1/dt，不是 1000/dt）
            float fpsMax = hasRange ? 1f / minDt : fps;
            float msMin = hasRange ? minDt * 1000f : ms;
            float msMax = hasRange ? maxDt * 1000f : ms;

            int fpsNow = Mathf.RoundToInt(fps);
            int fpsLo = Mathf.RoundToInt(fpsMin);
            int fpsHi = Mathf.RoundToInt(fpsMax);
            if (fpsLo > fpsNow) fpsLo = fpsNow;     // 取整误差也不许把当前值挤出区间
            if (fpsHi < fpsNow) fpsHi = fpsNow;

            _perfBuilder.Length = 0;
            AppendInt(_perfBuilder, fpsNow);
            _perfBuilder.Append(" FPS (");
            AppendInt(_perfBuilder, fpsLo);
            _perfBuilder.Append('~');
            AppendInt(_perfBuilder, fpsHi);
            _perfBuilder.Append(")  ");
            AppendFixed(_perfBuilder, ms, 2);
            _perfBuilder.Append(" ms (");
            AppendFixed(_perfBuilder, msMin, 1);
            _perfBuilder.Append('~');
            AppendFixed(_perfBuilder, msMax, 1);
            _perfBuilder.Append(')');
            if (_perfDrawCalls.Valid)
            {
                _perfBuilder.Append("  DC ");
                AppendInt(_perfBuilder, _perfDrawCalls.LastValue);
            }
            if (_perfVerts.Valid)
            {
                long v = _perfVerts.LastValue;
                _perfBuilder.Append("  VTX ");
                if (v >= 1000)
                {
                    AppendInt(_perfBuilder, v / 1000);
                    _perfBuilder.Append('k');
                }
                else
                {
                    AppendInt(_perfBuilder, v);
                }
            }
            // 自适应降档的当前档位（只有 L1 / L2 才显示）：与 FPS / ms 一起读，就能分清
            // "60 是满画质跑满"还是"已经降了一档才跑满"（口径见 BuildPerf 注释）。
            int qualityLevel = PresConst.RenderQuality.Level;
            if (qualityLevel > 0)
            {
                _perfBuilder.Append("  L");
                AppendInt(_perfBuilder, qualityLevel);
            }
            // 「被钉住」= 2 秒内浮动 < 0.5 FPS（规格口径），或浮动小到取整后区间塌成同一个数。
            // 帧率**目标**（产品口径，不是实测）：1P 追 60；2P 只要 30~60 —— 双人是 GPU 填充受限，
            // 降档换不来 60（见 PresConst.Perf.BadP95Ms2P），所以 2P 常显 `·2P目标30~60`，不写"锁60"。
            // 锁帧器的名字要说对：工程的 vSyncCount 恒为 0（见 PresConst.Perf），钉住 60 的是 targetFrameRate，
            // 所以 1P 这里写 `·锁60`；编辑器不锁帧（Application.targetFrameRate == -1）时写 `·稳态`。
            if (_playerCount >= 2)
            {
                _perfBuilder.Append("  ·双人目标30~60");
            }
            else if (fpsMax - fpsMin < 0.5f || fpsLo == fpsHi)
            {
                int target = Application.targetFrameRate;
                if (target > 0)
                {
                    _perfBuilder.Append("  ·锁");
                    AppendInt(_perfBuilder, target);
                }
                else
                {
                    _perfBuilder.Append("  ·稳态");
                }
            }

            _perfText.text = _perfBuilder.ToString();
            _perfAccum = 0f;
            _perfFrames = 0;
        }

        /// <summary>清空「最近 2 秒」的桶与当前聚合（隐藏期间每帧调；只有 8 个 float，代价可忽略）。</summary>
        private void ResetPerfWindow()
        {
            _perfAccum = 0f;
            _perfFrames = 0;
            _perfCurMinDt = 0f;
            _perfCurMaxDt = 0f;
            for (int i = 0; i < PerfBuckets; i++)
            {
                _perfBucketMinDt[i] = 0f;
                _perfBucketMaxDt[i] = 0f;
            }
        }

        /// <summary>整数转文本写进 StringBuilder：逐位 append，不经过 int.ToString（每次刷新少一串临时字符串）。</summary>
        private static void AppendInt(StringBuilder b, long value)
        {
            if (value < 0)
            {
                b.Append('-');
                value = -value;
            }
            long div = 1;
            while (value / div >= 10) div *= 10;
            while (div > 0)
            {
                b.Append((char)('0' + (int)((value / div) % 10)));
                div /= 10;
            }
        }

        /// <summary>浮点按固定小数位（0~3）写进 StringBuilder：四舍五入后逐位输出，避开 ToString("F1") 的格式串解析。</summary>
        private static void AppendFixed(StringBuilder b, float value, int decimals)
        {
            if (value < 0f)
            {
                b.Append('-');
                value = -value;
            }
            if (value > 999999f) value = 999999f;   // 防御：坏 dt 也不让面板撑爆 460 宽
            long scale = 1;
            for (int k = 0; k < decimals; k++) scale *= 10;
            long scaled = (long)(value * scale + 0.5f);
            AppendInt(b, scaled / scale);
            if (decimals <= 0) return;
            b.Append('.');
            long frac = scaled % scale;
            for (long step = scale / 10; step > 0; step /= 10)
            {
                b.Append((char)('0' + (int)(frac / step)));
                frac %= step;
            }
        }

        /// <summary>
        /// 建**顶部抬头带**（2026-11-30 第七轮，1P / 2P 同一套结构）：
        ///   · 带身：全宽 1920 × 198，竖向微渐变 #061220 → #0A1A2E（贴图走 UiArt.BandGradientSprite）；
        ///   · 底边 1px 亮线（青 α0.35）+ 四角 L 形角标（2px 宽 / 28 长 / 青 α0.55）；
        ///   · 带内竖直分隔线 4 个槽（单人启用 2 条、双人 4 条，位置在 ApplyLayout 里按 UiLayout.TopBandDivX）；
        ///   · 中央小菱形 8×8 旋转 45°（正对倒计时、下角压在底边上）；
        ///   · 中央倒计时：小字「剩余」20（#C6E8F8 α0.85）+ 数字「2:00」72 Bold（#EAF2FF，垂直居中于带内）；
        ///   · 大字号名次两枚（玩家1 / 玩家2），单人只亮第一枚。
        /// 所有尺寸 / 位置都来自 UiLayout（本函数不写屏内魔法数字）。
        /// </summary>
        private void BuildTopBand()
        {
            _band = UiKit.NewRect("Band", _root);
            UiKit.Place(_band, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero,
                new Vector2(UiLayout.RefW, UiLayout.TopBandH));

            // 带身：竖向微渐变贴图（Image 只能单色，198 高的渐变必须走 1×64 的贴图）
            Image grad = UiKit.NewImage("Grad", _band, UiArt.BandGradientSprite(), Color.white);
            UiKit.Stretch(grad.rectTransform);
            grad.raycastTarget = false;

            // 底边那条 1px 亮线（全宽；菱形压在它上面）
            Image line = UiKit.NewLine("BottomLine", _band, UiArt.BandLine);
            UiKit.Place(line.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero,
                new Vector2(UiLayout.RefW, UiLayout.TopBandLineH));

            BuildBandCorners();

            // 竖直分隔线：4 个槽全建好，ApplyLayout 按人数开前 2 / 前 4 条并给 x
            for (int i = 0; i < _bandDiv.Length; i++)
            {
                Image div = UiKit.NewLine("Div" + (i + 1), _band, UiArt.BandDivider);
                _bandDiv[i] = div.rectTransform;
                UiKit.Place(div.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(UiLayout.TopBandDivX(i, true), 0f),
                    new Vector2(UiLayout.TopBandDivW, UiLayout.TopBandH));
            }

            // 中央小菱形：8×8、绕中心转 45°，圆心 (960, 192) → 下角正好压在 198 这条底边上
            Image diamond = UiKit.NewLine("Diamond", _band, UiArt.BandDiamond);
            _bandDiamond = diamond.rectTransform;
            UiKit.Place(_bandDiamond, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -UiLayout.TopBandDiamondCenterY),
                new Vector2(UiLayout.TopBandDiamondSize, UiLayout.TopBandDiamondSize));
            _bandDiamond.localEulerAngles = new Vector3(0f, 0f, 45f);

            // 中央倒计时：dock 铺满带高（198），数字 MiddleCenter → **墨迹中心 = 带中心 99**；
            // 「剩余」框中心在 60（墨迹 52.9..67.2），与数字墨迹顶边 73.2 的间隙正好 6。
            _bandTimeDock = UiKit.NewRect("TimeDock", _band);
            UiKit.Place(_bandTimeDock, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, 0f), new Vector2(UiLayout.TopBandTimeW, UiLayout.TopBandH));

            _bandTimeKey = UiKit.NewText("Key", _bandTimeDock, UiTexts.TimeKey,
                UiLayout.TopBandTimeKeySize, UiArt.BandTimeKey, TextAnchor.MiddleCenter);
            UiKit.Place(_bandTimeKey.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -UiLayout.TopBandTimeKeyCenterY),
                new Vector2(UiLayout.TopBandTimeW, UiLayout.TopBandTimeKeyH));

            Text value = UiKit.NewText("Value", _bandTimeDock, "2:00", _layout.TimeSize,
                UiKit.TextPrimary, TextAnchor.MiddleCenter);
            UiKit.Stretch(value.rectTransform);
            // 把**墨迹**抬到带中心（实测 72px 的行盒居中会把数字压到中心下方 11px，见 UiLayout.TopBandDigitLift）
            value.rectTransform.anchoredPosition = new Vector2(0f, UiLayout.TopBandDigitLift(_layout.TimeSize));
            UiKit.Bold(value);
            // 数字压在渐变带上，硬阴影 + 深蓝描边各一层：亮色背景 / 最后 10 秒转橙时都不糊
            UiKit.AddShadow(value, new Color(0f, 0f, 0f, 0.72f), 3f);
            Outline stroke = value.gameObject.AddComponent<Outline>();
            stroke.effectColor = new Color(0.016f, 0.039f, 0.078f, 0.88f);
            stroke.effectDistance = new Vector2(2f, -2f);
            stroke.useGraphicAlpha = true;
            _timeSlot = new UiTextSlot(value);

            // 大字号名次：玩家1 右对齐（单人就是屏幕右侧那个）、玩家2 左对齐（双人镜像）
            _rankBand1 = BuildBandRank("Rank1", TextAnchor.MiddleRight, RankColorP1);
            _rankBand2 = BuildBandRank("Rank2", TextAnchor.MiddleLeft, RankColorP2);
        }

        /// <summary>
        /// 带角 L 形角标：四角各一组（横臂 28×2 + 竖臂 2×28，青 α0.55）。
        /// 八条细线都贴着带自己的四个角，所以带一改尺寸它们跟着走，不用重排。
        /// </summary>
        private void BuildBandCorners()
        {
            float len = UiLayout.TopBandCornerLen;
            float thick = UiLayout.TopBandCornerThick;
            // (anchorX, anchorY, pivotX, pivotY)：四个角的 L 共用同一套「贴哪两条边」
            AddBandCornerLine("CornerTL_H", 0f, 1f, 0f, 1f, len, thick);
            AddBandCornerLine("CornerTL_V", 0f, 1f, 0f, 1f, thick, len);
            AddBandCornerLine("CornerTR_H", 1f, 1f, 1f, 1f, len, thick);
            AddBandCornerLine("CornerTR_V", 1f, 1f, 1f, 1f, thick, len);
            AddBandCornerLine("CornerBL_H", 0f, 0f, 0f, 0f, len, thick);
            AddBandCornerLine("CornerBL_V", 0f, 0f, 0f, 0f, thick, len);
            AddBandCornerLine("CornerBR_H", 1f, 0f, 1f, 0f, len, thick);
            AddBandCornerLine("CornerBR_V", 1f, 0f, 1f, 0f, thick, len);
        }

        /// <summary>一条角标臂（矩形已经定好宽高，锚点 / 轴心都落在带的那一个角上）。</summary>
        private void AddBandCornerLine(string name, float anchorX, float anchorY, float pivotX, float pivotY,
            float width, float height)
        {
            Image img = UiKit.NewLine(name, _band, UiArt.BandCorner);
            UiKit.Place(img.rectTransform, new Vector2(anchorX, anchorY), new Vector2(pivotX, pivotY),
                Vector2.zero, new Vector2(width, height));
        }

        /// <summary>
        /// 建一枚抬头带里的大字号名次：**只有一个 Text**（`3 / 8`），没有任何标签 / 小字。
        /// 对齐方式由 <paramref name="anchor"/> 固定（单人 / 玩家1 = 右对齐，玩家2 = 左对齐），
        /// 盒子宽 <see cref="UiLayout.TopBandRankW"/> 且贴固定基准摆 —— 数字一位数 / 两位数都只朝反方向长。
        /// </summary>
        private BandRank BuildBandRank(string name, TextAnchor anchor, Color color)
        {
            BandRank b = new BandRank();
            b.Root = UiKit.NewRect(name, _band);
            b.Value = UiKit.NewText("Value", b.Root, "1 / 8", _layout.RankSize, color, anchor);
            UiKit.Stretch(b.Value.rectTransform);
            // 与倒计时同一套「墨迹抬正」：数字本身（而不是行盒）居中于带内
            b.Value.rectTransform.anchoredPosition = new Vector2(0f, UiLayout.TopBandDigitLift(_layout.RankSize));
            UiKit.Bold(b.Value);
            // 压在渐变带上：与倒计时同一套阴影 + 描边，亮色下也读得清
            UiKit.AddShadow(b.Value, new Color(0f, 0f, 0f, 0.68f), 3f);
            AddOutline(b.Value);
            b.Slot = new UiTextSlot(b.Value);
            return b;
        }

        /// <summary>1px 深色描边（带上的大数字都加：确保压在亮色渐变 / 背景上仍有清晰边界）。</summary>
        private static void AddOutline(Text t)
        {
            if (t == null) return;
            Outline o = t.gameObject.AddComponent<Outline>();
            o.effectColor = new Color(0f, 0f, 0f, 0.62f);
            o.effectDistance = new Vector2(1f, -1f);
            o.useGraphicAlpha = true;
        }

        private void BuildBuffs()
        {
            _boost1 = BuildBuffChip(UiTexts.BuffBoost);
            _magnet1 = BuildBuffChip(UiTexts.BuffMagnet);
            _boost2 = BuildBuffChip(UiTexts.BuffBoost);
            _magnet2 = BuildBuffChip(UiTexts.BuffMagnet);
            for (int pane = 0; pane < 2; pane++)
                for (int i = 0; i < PowerupIcons.SkillCount; i++)
                    _skills[pane, i] = BuildSkillChip(PowerupIcons.SkillAt(i));
        }

        /// <summary>
        /// 一枚限时道具条（370×44）：左侧 3px 色条 + 16px 名称（左）+ 16px 剩余时间（右）+ 6px 进度条（底）。
        /// 位置**不在这里写死**：1P / 2P 的 x（框左沿）与 y（框下沿 + 8）都在 <see cref="ApplyLayout"/>
        /// 里按 UiLayout.BuffPaneLeft / BuffTopAt 摆，单双人共用一个建造流程。
        /// 底衬 α 0.55（原 0.45）：远处能看清，但仍透出一点战场。
        /// </summary>
        private BuffChip BuildBuffChip(string name)
        {
            BuffChip c = new BuffChip();
            c.Root = UiKit.NewRect("Buff" + name, _root);
            Image bg = UiKit.NewPanel("Bg", c.Root, new Color(0.024f, 0.055f, 0.102f, UiLayout.BuffBackAlpha));
            UiKit.Stretch(bg.rectTransform);
            c.Accent = UiKit.NewLine("Accent", c.Root, UiKit.Gold);
            UiKit.Place(c.Accent.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero,
                new Vector2(UiLayout.BuffAccentW, UiLayout.BuffH));
            Text nm = UiKit.NewText("Name", c.Root, name, UiLayout.BuffNameSize, UiKit.Gold, TextAnchor.MiddleLeft);
            UiKit.Bold(nm);
            UiKit.Place(nm.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(UiLayout.BuffTextInset, -UiLayout.BuffTextTop),
                new Vector2(UiLayout.BuffNameW, UiLayout.BuffTextH));
            c.TimeText = UiKit.NewText("Time", c.Root, "5.0s", UiLayout.BuffTimeSize, UiKit.Gold, TextAnchor.MiddleRight);
            UiKit.Bold(c.TimeText);
            UiKit.Place(c.TimeText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-UiLayout.BuffTextInset, -UiLayout.BuffTextTop),
                new Vector2(UiLayout.BuffTimeW, UiLayout.BuffTextH));
            c.TimeSlot = new UiTextSlot(c.TimeText);
            // 进度条：宽 = chip 内宽 - 2×8 = 354、高 6、底边 7（与 24 高的文字行留 3px 气口）
            Image track = UiKit.NewImage("Bar", c.Root, UiKit.RoundSprite(3), new Color(1f, 1f, 1f, 0.16f));
            UiKit.Place(track.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(UiLayout.BuffBarInset, UiLayout.BuffBarBottom),
                new Vector2(UiLayout.BuffW - 2f * UiLayout.BuffBarInset, UiLayout.BuffBarH));
            Image fill = UiKit.NewImage("Fill", track.transform, UiKit.RoundSprite(3), UiKit.Gold);
            c.Fill = fill.rectTransform;
            UiKit.SetProgress(c.Fill, 1f);
            if (name == UiTexts.BuffMagnet)
            {
                c.Accent.color = UiKit.Cyan;
                nm.color = UiKit.Cyan;
                c.TimeText.color = UiKit.Cyan;
                fill.color = UiKit.Cyan;
            }
            UiKit.SetActive(c.Root, false);
            return c;
        }

        /// <summary>把一枚道具条摆到「第 pane 块 LIVE 框的正下方第 row 枚」：左沿对齐框左沿，顶边 = 框下沿 + 8。</summary>
        private static void PlaceBuff(BuffChip c, int row, int pane)
        {
            if (c == null || c.Root == null) return;
            UiKit.Place(c.Root, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(UiLayout.BuffPaneLeft(pane), -UiLayout.BuffTopAt(row)),
                new Vector2(UiLayout.BuffW, UiLayout.BuffH));
        }

        private SkillChip BuildSkillChip(PowerupType type)
        {
            var chip = new SkillChip();
            chip.Root = UiKit.NewRect("Skill" + type, _root);
            Image bg = UiKit.NewPanel("Bg", chip.Root, new Color(0.039f, 0.078f, 0.153f, 0.9f));
            UiKit.Stretch(bg.rectTransform);
            var edge = UiKit.NewLine("Edge", chip.Root, new Color(0.44f, 0.65f, 0.84f, 0.65f));
            UiKit.Place(edge.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero,
                new Vector2(2f, UiLayout.SkillChipH));
            RectTransform icon = UiKit.NewRect("Icon", chip.Root);
            UiKit.Place(icon, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(7f, 0f),
                new Vector2(UiLayout.SkillIconSize, UiLayout.SkillIconSize));
            chip.Icon = icon.gameObject.AddComponent<RawImage>();
            chip.Icon.raycastTarget = false;
            chip.Icon.enabled = false;
            Text name = UiKit.NewText("Name", chip.Root, PowerupIcons.SkillName(type), 18, UiKit.TextPrimary, TextAnchor.MiddleLeft);
            UiKit.Bold(name);
            UiKit.Place(name.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(39f, 0f),
                new Vector2(43f, UiLayout.SkillChipH));
            Text timer = UiKit.NewText("Time", chip.Root, string.Empty, 18, UiKit.TextPrimary, TextAnchor.MiddleRight);
            UiKit.Bold(timer);
            UiKit.Place(timer.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-8f, 0f),
                new Vector2(53f, UiLayout.SkillChipH));
            chip.Time = new UiTextSlot(timer);
            UiKit.SetActive(chip.Root, false);
            return chip;
        }

        private int UpdateSkills(HudModel model, int pane, int legacyRows, bool enabled)
        {
            int slot = 0;
            for (int i = 0; i < PowerupIcons.SkillCount; i++)
            {
                SkillChip chip = _skills[pane, i];
                float left = enabled ? model.SkillSeconds(pane, i) : 0f;
                bool visible = left > 0f;
                UiKit.SetActive(chip.Root, visible);
                if (!visible) continue;
                if (chip.LayoutSlot != slot || chip.LegacyRows != legacyRows)
                {
                    chip.LayoutSlot = slot;
                    chip.LegacyRows = legacyRows;
                    UiKit.Place(chip.Root, new Vector2(0f, 1f), new Vector2(0f, 1f),
                        new Vector2(UiLayout.SkillChipLeftAt(pane, slot), -UiLayout.SkillChipTopAt(legacyRows, slot)),
                        new Vector2(UiLayout.SkillChipW, UiLayout.SkillChipH));
                }
                if (!chip.Icon.enabled)
                {
                    Rect uv;
                    if (PowerupIcons.TryGet(PowerupIcons.SkillAt(i), out uv))
                    {
                        chip.Icon.texture = PowerupIcons.Texture;
                        chip.Icon.uvRect = uv;
                        chip.Icon.enabled = true;
                    }
                }
                // The buff is still live below 0.05 seconds: show 0.1s until the core actually expires it.
                chip.Time.SetBuffSeconds(Mathf.Ceil(left * 10f) * 0.1f);
                slot++;
            }
            return slot;
        }

        private void BuildStatus()
        {
            // 状态胶囊：贴着镜头右沿、顶部贴边，半透（240×28 → 160×20）
            _status = UiKit.NewRect("Status", _root);
            Image bg = UiKit.NewPanel("Bg", _status, new Color(0.024f, 0.055f, 0.102f, 0.45f));
            UiKit.Stretch(bg.rectTransform);
            _statusDot = UiKit.NewImage("Dot", _status, UiKit.CircleSprite(), UiKit.TextDim);
            UiKit.Place(_statusDot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(7f, 0f), new Vector2(6f, 6f));
            _statusText = UiKit.NewText("Text", _status, UiTexts.Status(HudPhase.Idle), 11, UiKit.TextMain, TextAnchor.MiddleRight);
            UiKit.Place(_statusText.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-7f, 0f), new Vector2(136f, 16f));
            _statusSlot = new UiTextSlot(_statusText);
        }

        private void BuildInfo()
        {
            // 局内信息卡（按 O / 点镜头框展开）：252 宽，贴最左边缘、在设置胶囊下方，
            // 右沿 24 + 252 = 276 仍在中心视野区之外 —— 展开也不挡中间那块战场。
            // （240 → 252 的 12px 是给座位称谓「玩家1 / 玩家2」腾的，见 UiLayout.InfoW。）
            _info = UiKit.NewRect("Info", _root);
            Image bg = UiKit.NewPanel("Bg", _info, new Color(0.016f, 0.035f, 0.055f, 0.62f));
            UiKit.Stretch(bg.rectTransform);
            _infoAccent = UiKit.NewLine("Accent", _info, UiKit.Cyan);
            UiKit.Place(_infoAccent.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero,
                new Vector2(3f, UiLayout.InfoH));
            Text kicker = UiKit.NewText("Kicker", _info, UiTexts.InfoKicker, 9, UiKit.Cyan, TextAnchor.MiddleLeft);
            UiKit.Place(kicker.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(10f, -3f), new Vector2(UiLayout.InfoW - 20f, 12f));
            Text title = UiKit.NewText("Title", _info, UiTexts.InfoTitle, 13, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(10f, -15f), new Vector2(UiLayout.InfoW - 20f, 20f));

            _infoTags = new Text[2];
            _infoLabels = new Text[6];
            _infoValues = new Text[6];
            _infoSlots = new UiTextSlot[6];
            for (int row = 0; row < 2; row++)
            {
                float y = -38f - row * 44f;
                // 座位称谓（面向玩家）= 玩家1 / 玩家2（10 号字，文字宽约 26 → 盒宽 30、左沿 8，右沿 38 < 数值框 40）
                _infoTags[row] = UiKit.NewText("PTag" + row, _info, UiTexts.SeatLabel(row), 10,
                    UiKit.Lime, TextAnchor.MiddleLeft);
                UiKit.Place(_infoTags[row].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(8f, y - 2f), new Vector2(30f, 14f));
                for (int i = 0; i < 3; i++)
                {
                    int idx = row * 3 + i;
                    float x = 40f + i * 70f;
                    Image box = UiKit.NewPanel("Box" + idx, _info, new Color(0.047f, 0.11f, 0.18f, 0.42f));
                    UiKit.Place(box.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                        new Vector2(x, y), new Vector2(66f, 34f));
                    _infoLabels[idx] = UiKit.NewText("L" + idx, box.transform,
                        i == 0 ? UiTexts.InfoLength : (i == 1 ? UiTexts.InfoKills : UiTexts.InfoBest),
                        10, UiKit.TextDim, TextAnchor.MiddleLeft);
                    UiKit.Place(_infoLabels[idx].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                        new Vector2(6f, -2f), new Vector2(54f, 12f));
                    _infoValues[idx] = UiKit.NewText("V" + idx, box.transform, "0", 16, UiKit.TextMain, TextAnchor.MiddleLeft);
                    UiKit.Place(_infoValues[idx].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                        new Vector2(6f, -13f), new Vector2(54f, 20f));
                    _infoSlots[idx] = new UiTextSlot(_infoValues[idx]);
                }
            }

            _infoBuff1 = UiKit.NewText("Buff1", _info, UiTexts.InfoBuffNone, 10, UiKit.TextDim, TextAnchor.MiddleLeft);
            UiKit.Place(_infoBuff1.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(10f, -80f), new Vector2(UiLayout.InfoW - 20f, 14f));
            _infoBuff2 = UiKit.NewText("Buff2", _info, UiTexts.InfoBuffNone, 10, UiKit.TextDim, TextAnchor.MiddleLeft);
            UiKit.Place(_infoBuff2.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(10f, -142f), new Vector2(UiLayout.InfoW - 20f, 14f));
            _infoRows = 1;
        }

        private void BuildBottomBar()
        {
            // 小地图：本轮线框图取消（整块隐藏，类文件保留；HudView 也不再每帧刷它）
            _minimap = new MinimapView();
            _minimap.Build(_root);
            UiKit.SetActive(_minimap.Root.gameObject, false);

            // 按键提示条（体感 / 举手 / 返回 / 菜单：底板 + 键帽 + 文案）按产品要求**整条删除** ——
            // 节点、创建代码、文案一起删，不留空节点、不留透明占位：局内左下角不再有任何常驻元素。

            // 站位提示（2026-11-30 第六轮）：从屏幕底部搬进 **LIVE 框内下半部居中**。
            // 为什么不是「框内正中」：取景框聚焦的是自己上半身（脸 / 手），正中的两行字正好压在脸上；
            // 为什么底边是 36 而不是 12：框底 4..24 是速度条（1.00× + 进度），距下沿 12 会直接盖住它，
            // 所以取「速度条上沿再留 12」= 36。
            // 第七轮：**2P 左右框各一份**（同一句文案、同尺寸/同字号，右份中心 1711、左份 209，完全对称）；
            // 1P 只显示 pane 0 那一份（右份节点仍然建好，但不激活）。
            _hint1 = BuildHint("Hint", 0);
            _hint2 = BuildHint("Hint2", 1);
            UiKit.SetActive(_hint1.Root, false);
            UiKit.SetActive(_hint2.Root, false);

            // 实时榜（2026-11-30 第五轮）：**单双人共用同一块 300×360 的卡**，节点名 `Leaderboard`，
            // 全 HUD 只有这一个榜单节点、只有这一份 8 行列表。单人贴右下角 8 / 8；
            // 双人同一张卡水平居中于屏幕中线 960（x 810..1110）、底边同贴 8。
            // 双人不再建第二块（旧 `Leaderboard2P` 720 整块 / 中缝竖线 / 右半行内容已整组删除）。
            // 行内容用 LeaderboardView 建在卡壳里（Embed），不另建卡底。
            // 建在提示条之后 = 绘制在补充层之上（按键提示条已删，榜单左下角不再压任何底板）。
            _card = new LeaderboardCard();
            _card.Build(_root, "Leaderboard");
            _board = new LeaderboardView();
            _board.BuildRows(_card.Root, "Rows");
        }

        /// <summary>
        /// 建一块框内提示（左框 pane 0 / 右框 pane 1，两块尺寸与字号完全相同）：
        /// 底衬 + 左侧 3px 竖条 + 20px 自动换行文本，初始 346×56，实际宽高由 <see cref="UpdateHintSizes"/> 写。
        /// </summary>
        private HintBlock BuildHint(string name, int pane)
        {
            HintBlock h = new HintBlock();
            h.Root = UiKit.NewRect(name, _root);
            UiKit.Place(h.Root, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(UiLayout.HintPaneCenterX(pane) - UiLayout.RefW * 0.5f, UiLayout.HintBottomY),
                new Vector2(UiLayout.HintW, UiLayout.HintH));
            Image bg = UiKit.NewPanel("Bg", h.Root, new Color(0.024f, 0.055f, 0.102f, 0.55f));
            UiKit.Stretch(bg.rectTransform);
            h.Accent = UiKit.NewLine("Accent", h.Root, UiKit.Lime);
            UiKit.Place(h.Accent.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero,
                new Vector2(3f, UiLayout.HintH));
            // 20px、允许换行（NewWrappedText）：长句两行、短句一行，底板宽随之自适应（见 UpdateHintSizes）。
            h.Text = UiKit.NewWrappedText("Text", h.Root, string.Empty, UiLayout.HintSize,
                new Color(0.86f, 1f, 0.88f, 1f), TextAnchor.MiddleCenter);
            UiKit.Stretch(h.Text.rectTransform, UiLayout.HintPadLeft, 0f, UiLayout.HintPadRight, 0f);
            return h;
        }

        // ------------------------------------------------------------------
        // 布局（单人 / 双人切换时整体重排；所有 px 值都来自 UiLayout）
        // ------------------------------------------------------------------

        /// <summary>
        /// 按当前布局把整套 HUD 摆好（单人 / 双人切换时整体重排；所有 px 值都来自 UiLayout）：
        ///   · 抬头带（含中央倒计时 / 两名次 / 2 或 4 条分隔线 / 中央菱形）；
        ///   · 左侧一列：取景框 @(24,14) → 道具条 206..302 → 设置胶囊（UiRoot 摆）→ 信息卡 344.. → 状态胶囊；
        ///   · 右下排名卡（单人贴角 / 双人居中 960，本轮不动）。
        /// 道具条在这里按 pane 重摆（1P 左框 / 2P 右框各一套），两块提示的锚点固定在各自框内、由 ShowToast 改宽高。
        /// </summary>
        private void ApplyLayout()
        {
            // ---- 抬头带：全宽 1920 × 198 贴屏幕顶（带身 / 角标 / 底边线都是带的子节点，不用重摆）----
            UiKit.Place(_band, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero,
                new Vector2(UiLayout.RefW, UiLayout.TopBandH));

            // 竖直分隔线：单人 2 条（348 / 1572）、双人 4 条（348 / 790 / 1130 / 1572）
            int divCount = UiLayout.TopBandDivCount(_layout.Split);
            for (int i = 0; i < _bandDiv.Length; i++)
            {
                bool on = i < divCount;
                UiKit.SetActive(_bandDiv[i], on);
                if (!on) continue;
                UiKit.Place(_bandDiv[i], new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(UiLayout.TopBandDivX(i, _layout.Split), 0f),
                    new Vector2(UiLayout.TopBandDivW, UiLayout.TopBandH));
            }

            // 中央小菱形：圆心 (960, 99)，旋转 45° 在 Build 时已定，这里只保证 x 跟着带中心走
            UiKit.Place(_bandDiamond, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -UiLayout.TopBandDiamondCenterY),
                new Vector2(UiLayout.TopBandDiamondSize, UiLayout.TopBandDiamondSize));

            // 中央倒计时（dock 尺寸 / 位置与 Build 时一致，只有字号随单双人档变化）
            UiKit.Place(_bandTimeDock, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, new Vector2(UiLayout.TopBandTimeW, UiLayout.TopBandH));
            SetFontSize(_timeSlot.Text, _layout.TimeSize);
            SetFontSize(_bandTimeKey, UiLayout.TopBandTimeKeySize);

            // 大字号名次：单人一个（屏幕右侧、右对齐）；双人两个（中央倒计时两侧、镜像对齐）
            PlaceBandRank(_rankBand1, 0);
            PlaceBandRank(_rankBand2, 1);

            // ---- 取景框：300×170，1P @(24,14) / 2P 右上 @(1596,14)（压在抬头带上）----
            _mirror1.SetSize(LiveW, LiveH);
            _mirror2.SetSize(LiveW, LiveH);
            PlacePrimaryMirror();
            UiKit.Place(_mirror2.Root, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-LiveMargin, -LiveTop), new Vector2(LiveW, LiveH));

            // ---- 限时道具条：各自取景框正下方（加速在上 / 磁铁在下，枚间 8）----
            // 1P / 单人：两枚都挂左框下方（x=24）；2P：玩家1 @左框、玩家2 @右上框（x=1596）。
            PlaceBuff(_boost1, 0, 0);
            PlaceBuff(_magnet1, 1, 0);
            PlaceBuff(_boost2, 0, 1);
            PlaceBuff(_magnet2, 1, 1);

            // ---- 排名卡：唯一一块 —— 单人 300×360 贴右下角 8 / 8；双人同一张卡居中 960、底贴 8 ----
            PlaceBoard();

            PlaceBelowBuffs();
        }

        private void PlacePrimaryMirror()
        {
            // 暂停参考顶边 28；在现有 198px 抬头带内保留 2px 底边间隙。
            // 原框宽高不变，避免压住抬头带分隔线、下方道具或改动取景与资源。
            float top = _pauseHidden ? Mathf.Min(28f, UiLayout.TopBandH - LiveH - 2f) : LiveTop;
            UiKit.Place(_mirror1.Root, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(LiveMargin, -top), new Vector2(LiveW, LiveH));
        }

        private void PlaceBelowBuffs()
        {
            // 左侧附属控件留在实际道具栈下，不挤压旧道具或 LIVE。
            float infoH = _layout.Split ? UiLayout.InfoHSplit : UiLayout.InfoH;
            UiKit.Place(_info, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(UiLayout.InfoLeft, -UiLayout.InfoTop - SkillStackOffset), new Vector2(UiLayout.InfoW, infoH));

            // ---- 状态胶囊：左侧一列的最下端（抬头带占掉顶部后，它从框右侧挪到这里）----
            UiKit.Place(_status, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(UiLayout.StatusX, -UiLayout.StatusTopAt(_layout.Split) - SkillStackOffset),
                new Vector2(UiLayout.StatusW, UiLayout.StatusH));
        }

        /// <summary>
        /// 摆一枚抬头带名次（pane 0 = 玩家1 / 单人那一个，pane 1 = 玩家2）：
        ///   · **单人**：`TopBandRankSingleRight` = 1896 右对齐（数字只往左长，右沿不动）；
        ///   · **双人**：玩家1 右沿 770 右对齐、玩家2 左沿 1150 左对齐（中央倒计时两侧完全镜像）。
        /// 盒子宽固定 <see cref="UiLayout.TopBandRankW"/>、高 = 带高，对齐方式由 Text 自己的 anchor 定。
        /// </summary>
        private void PlaceBandRank(BandRank b, int pane)
        {
            if (b == null || b.Root == null) return;
            bool split = _layout.Split;
            SetFontSize(b.Value, _layout.RankSize);
            // 字号在 72 / 64 之间换档，墨迹抬正量跟着换（见 UiLayout.TopBandDigitLift）
            if (b.Value != null)
            {
                b.Value.rectTransform.anchoredPosition =
                    new Vector2(0f, UiLayout.TopBandDigitLift(_layout.RankSize));
            }
            if (!split)
            {
                // 单人：只有 pane 0 那一枚亮着，贴屏幕右侧（右沿 1920 - 24 = 1896）
                if (pane != 0)
                {
                    UiKit.SetActive(b.Root, false);
                    return;
                }
                UiKit.SetActive(b.Root, true);
                UiKit.Place(b.Root, new Vector2(0f, 1f), new Vector2(1f, 1f),
                    new Vector2(UiLayout.TopBandRankSingleRight, 0f),
                    new Vector2(UiLayout.TopBandRankW, UiLayout.TopBandH));
                return;
            }

            UiKit.SetActive(b.Root, true);
            if (pane == 0)
            {
                // 左半屏右侧：右对齐到 790 - 20 = 770
                UiKit.Place(b.Root, new Vector2(0f, 1f), new Vector2(1f, 1f),
                    new Vector2(UiLayout.TopBandRankLeftRight, 0f),
                    new Vector2(UiLayout.TopBandRankW, UiLayout.TopBandH));
            }
            else
            {
                // 右半屏左侧：左对齐到 1130 + 20 = 1150
                UiKit.Place(b.Root, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(UiLayout.TopBandRankRightLeft, 0f),
                    new Vector2(UiLayout.TopBandRankW, UiLayout.TopBandH));
            }
        }

        /// <summary>
        /// 摆**唯一那块**排名卡（anchor / pivot / 偏移全部来自 <see cref="LeaderboardView"/> 的同一份口径）：
        ///   · **单人**（300×360）：右沿贴屏幕右沿内收 <see cref="LeaderboardView.CardRight"/>（8）、
        ///     底边距屏底 <see cref="LeaderboardView.CardBottom"/>（8）→ (1612,712)..(1912,1072)；
        ///   · **双人**（同一张 300×360）：横向轴心 = 屏幕中线 0.5 → (810,712)..(1110,1072)，
        ///     卡中心 x = 960（分屏线）、底贴屏底 8；
        /// 行内容就挂在这块卡里（局部 0），全 HUD 只有这一份 8 行列表。
        /// 8 行全在屏内：第 8 行 1020..1058，卡底 1072（离屏底 8），圆角不被裁。
        /// </summary>
        private void PlaceBoard()
        {
            if (_card != null && _card.Root != null)
            {
                UiKit.Place(_card.Root,
                    new Vector2(LeaderboardView.CardAnchorX(_layout.Split), 0f),
                    new Vector2(LeaderboardView.CardPivotX(_layout.Split), 0f),
                    new Vector2(LeaderboardView.CardOffsetX(_layout.Split), LeaderboardView.CardBottom),
                    new Vector2(LeaderboardView.CardW, LeaderboardView.CardH));
            }
            if (_board != null) _board.Embed(_card.Root);
        }

        private static void SetFontSize(Text t, int size)
        {
            if (t == null) return;
            if (t.fontSize == size) return;
            t.fontSize = size;
        }

        // ------------------------------------------------------------------
        // 对外
        // ------------------------------------------------------------------

        /// <summary>整块 HUD 的显隐（标题页 / 结算页隐藏）。</summary>
        public void SetVisible(bool visible)
        {
            _visible = visible;
            UiKit.SetActive(_root, visible);
        }

        /// <summary>
        /// 暂停时收起实时榜，恢复后仍遵循设置开关。HUD 整体显隐仍由 <see cref="SetVisible"/> 管。
        /// </summary>
        public void SetPauseHidden(bool hidden)
        {
            _pauseHidden = hidden;
            PlacePrimaryMirror();
            ApplySecondaryVisibility();
        }

        public static bool LeaderboardPrefOn
        {
            get { return PlayerPrefs.GetInt(LeaderboardPrefKey, 0) != 0; }
        }

        public static void SetLeaderboardEnabled(bool on)
        {
            PlayerPrefs.SetInt(LeaderboardPrefKey, on ? 1 : 0);
            PlayerPrefs.Save();
            if (s_active != null) s_active.ApplySecondaryVisibility();
        }

        /// <summary>
        /// 局内实时榜仅在开关打开且未被暂停遮挡时显示（单双人共用一块榜）。
        /// **抬头带不参与**：它是局内常驻的抬头版式（暂停 / 设置弹层从带下面弹出来，盖不到 0..198 这条带）。
        /// </summary>
        private void ApplySecondaryVisibility()
        {
            bool show = !_pauseHidden && LeaderboardPrefOn;
            UiKit.SetActive(_card.Root, show);
            UiKit.SetActive(_board.Root, show);
        }

        /// <summary>
        /// 把常驻性能面板顶回画布根的最后一条兄弟（= 最后绘制 / 最上层）。
        /// 它建得最晚，本来就是默认的最上层；暂停 / 设置弹层打开时会临时压住它，收起后由 UiRoot 调这里还原。
        /// </summary>
        public void RaisePerf()
        {
            if (_perfText != null) _perfText.rectTransform.SetAsLastSibling();
        }

        /// <summary>是否可见。</summary>
        public bool Visible
        {
            get { return _visible; }
        }

        /// <summary>切单 / 双人布局（双人左右镜像，单人隐藏全部 2P 元素）。</summary>
        public void SetPlayerCount(int playerCount)
        {
            _playerCount = playerCount >= 2 ? 2 : 1;
            _layout = UiLayout.Hud(_playerCount);

            UiKit.SetActive(_mirror2.Root, _layout.ShowMirror2);
            if (!_layout.ShowBuff2)
            {
                UiKit.SetActive(_boost2.Root, false);
                UiKit.SetActive(_magnet2.Root, false);
                UpdateSkills(null, 1, 0, false);
            }

            ApplyLayout();
            ApplySecondaryVisibility();
            // 提示：换人数时右框那份跟着开 / 关（1P 只有左框一份；2P 左右框各一份）。
            SetHintVisible(_hint1 != null && _hint1.Root != null && _hint1.Root.gameObject.activeSelf);
            // 镜头聚焦与人数无关：单人也把画面收到自己上半身（双人时每块镜头框收各自槽位的 bbox）
            _mirror1.SetFocus(true);
            _mirror2.SetFocus(true);
            _board.SetSplit(_layout.Split);
            // 抬头带的名次：换人数时「单人 72 / 双人 64」两档 + 单人只亮一枚，清掉脏检查缓存下一帧必重写。
            if (_rankBand1 != null)
            {
                _rankBand1.Key = -1;
                _rankBand1.Slot.Reset();
            }
            if (_rankBand2 != null)
            {
                _rankBand2.Key = -1;
                _rankBand2.Slot.Reset();
            }

            // 信息卡：双人加一行 2P，卡片加高（Buff1 行跟着下移）
            _infoRows = _layout.Split ? 2 : 1;
            float infoH = _layout.Split ? UiLayout.InfoHSplit : UiLayout.InfoH;
            UiKit.Place(_infoAccent.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero,
                new Vector2(3f, infoH));
            UiKit.Place(_infoBuff1.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(10f, _layout.Split ? -124f : -80f), new Vector2(UiLayout.InfoW - 20f, 14f));
            for (int row = 0; row < 2; row++)
            {
                bool show = row < _infoRows;
                for (int i = 0; i < 3; i++)
                {
                    UiKit.SetActive(_infoLabels[row * 3 + i].transform.parent.gameObject, show);
                }
                UiKit.SetActive(_infoTags[row], show);
            }
            UiKit.SetActive(_infoBuff2, _layout.Split);
        }

        /// <summary>展开 / 收起局内信息层（按 O 或点镜头框）。</summary>
        public void ToggleInfo()
        {
            SetInfoOpen(!_infoOpen);
        }

        /// <summary>直接设定信息层开合。</summary>
        public void SetInfoOpen(bool open)
        {
            _infoOpen = open;
            UiKit.SetActive(_info, open);
        }

        /// <summary>换局复位：最后 10 秒提示、名次缓存、提示条全部清掉。</summary>
        public void ResetRound()
        {
            _lastCallShown = false;
            _lastTimeLeft = 0f;
            _hintTimer = 0f;
            SetHintVisible(false);
            SetInfoOpen(false);
        }

        /// <summary>显示一条 LIVE 框内提示（1P 左框一份 / 2P 左右框各一份；秒后自动消失，传空串立即收起）。</summary>
        public void ShowToast(string text, float seconds)
        {
            if (string.IsNullOrEmpty(text))
            {
                _hintTimer = 0f;
                SetHintVisible(false);
                return;
            }
            if (_hint1 == null || _hint2 == null) return;
            _hint1.Text.text = text;
            _hint2.Text.text = text;
            UpdateHintSizes();
            _hintTimer = seconds > 0f ? seconds : 2.5f;
            SetHintVisible(true);
        }

        /// <summary>提示的显隐唯一入口：右框那份只在 2P 显示（1P 只亮左框那一份）。</summary>
        private void SetHintVisible(bool on)
        {
            if (_hint1 == null || _hint2 == null) return;
            UiKit.SetActive(_hint1.Root, on);
            UiKit.SetActive(_hint2.Root, on && _layout.Split);
        }

        /// <summary>
        /// 两块提示的宽高（同一句文案 → 同一次计算、同一尺寸，左右完全对称）：
        ///   · 长句（文字宽 &gt; 可用宽 80%）按 **框宽 - 24 = 346** 铺满；短句宽 = 文字宽 + 左 14 + 右 12，
        ///     夹在 [HintMinW(120), HintW(346)]；
        ///   · 高 = 一行 34 / 两行 56 —— 两块共用同一个 h，右块不可能比左块高或矮；
        ///   · 各自水平居中于自己的框（左 209 / 右 1711），底边同为 872（距框下沿 36）。
        /// preferredWidth 是 Overflow 模式下的单行墨迹宽，和实际换行后的行数无关，所以这里只需两个阈值。
        /// </summary>
        private void UpdateHintSizes()
        {
            if (_hint1 == null || _hint2 == null) return;
            float innerMax = UiLayout.HintW - UiLayout.HintPadLeft - UiLayout.HintPadRight;
            float textW = Mathf.Ceil(_hint1.Text.preferredWidth);
            bool longText = textW > innerMax * UiLayout.HintLongRatio;
            bool twoLines = textW > innerMax - UiLayout.HintTwoLineSlack;

            float w;
            if (longText)
            {
                w = UiLayout.HintW;
            }
            else
            {
                w = textW + UiLayout.HintPadLeft + UiLayout.HintPadRight;
                if (w < UiLayout.HintMinW) w = UiLayout.HintMinW;
                if (w > UiLayout.HintW) w = UiLayout.HintW;
            }
            float h = twoLines ? UiLayout.HintH : UiLayout.HintHOneLine;
            ApplyHintRect(_hint1, 0, w, h);
            ApplyHintRect(_hint2, 1, w, h);
        }

        /// <summary>把一块提示摆到 pane 框内下半部：水平中心 = 该框中心，底边 = HintBottomY，宽高同传参。</summary>
        private static void ApplyHintRect(HintBlock h, int pane, float w, float height)
        {
            if (h == null || h.Root == null) return;
            UiKit.Place(h.Root, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(UiLayout.HintPaneCenterX(pane) - UiLayout.RefW * 0.5f, UiLayout.HintBottomY),
                new Vector2(w, height));
            if (h.Accent != null) h.Accent.rectTransform.sizeDelta = new Vector2(3f, height);
        }

        /// <summary>注入某个玩家镜头框的摄像头画面（null = 灰色占位）。</summary>
        public void SetCameraTexture(int playerIndex, Texture texture)
        {
            if (playerIndex <= 0) _mirror1.SetCameraTexture(texture);
            else _mirror2.SetCameraTexture(texture);
        }

        /// <summary>每帧刷新整套 HUD。</summary>
        public void Tick(HudModel model, float realDt)
        {
            if (_root == null || model == null) return;

            bool cameraReady = UiRules.CameraReady(model.Phase);

            // ---- 剩余时间 ----
            _timeSlot.SetRoundTime(model.TimeLeftSec);
            bool lastCall = UiRules.IsLastCall(model.Phase, model.TimeLeftSec, GameConfig.Round.LastCallSec);
            _timeSlot.SetColor(lastCall ? UiKit.Warn : UiKit.TextPrimary);

            // ---- 名次（抬头带里的大字号数字：单人一枚 / 双人两枚，各自玩家色） ----
            UpdateBandRank(_rankBand1, model.Rank1, model.TotalPlayers, RankColorP1);
            if (model.Split) UpdateBandRank(_rankBand2, model.Rank2, model.TotalPlayers, RankColorP2);

            // ---- 状态点 ----
            UpdateStatus(model.Phase);

            // ---- 道具条 ----
            UpdateBuff(_boost1, model.BoostOn1, model.BoostLeftSec1, GameConfig.Powerups.Boost.DurationSec);
            UpdateBuff(_magnet1, model.MagnetOn1, model.MagnetLeftSec1, GameConfig.Powerups.Magnet.DurationSec);
            if (model.Split)
            {
                UpdateBuff(_boost2, model.BoostOn2, model.BoostLeftSec2, GameConfig.Powerups.Boost.DurationSec);
                UpdateBuff(_magnet2, model.MagnetOn2, model.MagnetLeftSec2, GameConfig.Powerups.Magnet.DurationSec);
            }

            int legacy1 = UiRules.ShowBuff(model.MagnetOn1, model.MagnetLeftSec1) ? 2
                : UiRules.ShowBuff(model.BoostOn1, model.BoostLeftSec1) ? 1 : 0;
            int legacy2 = UiRules.ShowBuff(model.MagnetOn2, model.MagnetLeftSec2) ? 2
                : UiRules.ShowBuff(model.BoostOn2, model.BoostLeftSec2) ? 1 : 0;
            int active1 = UpdateSkills(model, 0, legacy1, true);
            UpdateSkills(model, 1, legacy2, model.Split);
            float offset = UiLayout.SkillStackOverflow(legacy1, active1);
            if (!Mathf.Approximately(SkillStackOffset, offset))
            {
                SkillStackOffset = offset;
                PlaceBelowBuffs();
            }

            // ---- 镜头框 ----
            float speed1 = float.IsNaN(model.Pose1.SpeedScale) ? 1f : model.Pose1.SpeedScale;
            float raise1 = RaiseProgress(model.Pose1);
            bool showReady1 = UiRules.ShowReady(model.RoundReady, model.Phase);
            _mirror1.Tick(model.Pose1, cameraReady, speed1, raise1, showReady1, model.Split, realDt);
            if (model.Split)
            {
                float speed2 = float.IsNaN(model.Pose2.SpeedScale) ? 1f : model.Pose2.SpeedScale;
                _mirror2.Tick(model.Pose2, cameraReady, speed2, RaiseProgress(model.Pose2), showReady1, true, realDt);
            }

            // ---- 实时榜（全 HUD 只此一份，单双人共用；小地图本轮隐藏，不再每帧刷） ----
            _board.Tick(model);

            // ---- 信息层 ----
            if (_infoOpen) UpdateInfo(model);

            // ---- 最后 10 秒只提示一次 ----
            if (!_lastCallShown && model.Phase == HudPhase.Playing
                && _lastTimeLeft > GameConfig.Round.LastCallSec
                && UiRules.IsLastCall(model.Phase, model.TimeLeftSec, GameConfig.Round.LastCallSec))
            {
                _lastCallShown = true;
                ShowToast("最后 10 秒 · 保住蛇！复活途中长度记 0", 3.2f);
            }
            _lastTimeLeft = model.TimeLeftSec;

            // ---- 提示条倒计时 ----
            if (_hintTimer > 0f)
            {
                _hintTimer -= realDt;
                if (_hintTimer <= 0f) SetHintVisible(false);
            }
        }

        private static float RaiseProgress(PoseDebug pose)
        {
            return UiRules.RaiseFill(pose.RaiseTimerSec, GameConfig.Pose.RaiseHoldSec);
        }

        /// <summary>
        /// 刷一枚抬头带名次：`3 / 8`（UiFormat.Rank 的同一格式，分隔斜杠与数字同字号）。
        /// 只在 rank / total 变化时重拼字符串（脏检查键 = rank×1000+total），每帧零分配。
        /// 颜色 = 玩家自己的颜色（玩家1 #B6FF57 / 玩家2 #FF7AD9）；名次无数据时退成暗色。
        /// </summary>
        private static void UpdateBandRank(BandRank b, int rank, int total, Color color)
        {
            if (b == null || b.Slot == null) return;
            int r = rank <= 0 ? 1 : rank;
            int t = total <= 0 ? GameConfig.Round.TotalPlayers : total;
            int key = r * 1000 + t;
            if (b.Key != key)
            {
                b.Key = key;
                b.Slot.SetRank(r, t);
            }
            b.Slot.SetColor(rank <= 0 ? UiKit.TextDim : color);
        }

        private void UpdateStatus(HudPhase phase)
        {
            if (phase == _lastPhase) return;
            _lastPhase = phase;
            _statusSlot.SetText(UiTexts.Status(phase));
            Color dot;
            switch (phase)
            {
                case HudPhase.Playing:
                case HudPhase.CameraReady:
                case HudPhase.Finished:
                    dot = UiKit.Lime;
                    break;
                case HudPhase.Booting:
                case HudPhase.Cancelled:
                case HudPhase.Paused:
                    dot = UiKit.Warn;
                    break;
                case HudPhase.Keyboard:
                    dot = UiKit.Gold;
                    break;
                default:
                    dot = UiKit.TextDim;
                    break;
            }
            _statusDot.color = dot;
        }

        private void UpdateBuff(BuffChip chip, bool on, float left, float duration)
        {
            if (chip == null) return;
            bool visible = UiRules.ShowBuff(on, left);
            UiKit.SetActive(chip.Root, visible);
            if (!visible) return;
            chip.TimeSlot.SetBuffSeconds(left);
            UiKit.SetProgress(chip.Fill, UiRules.BuffFill(left, duration));
        }

        private void UpdateInfo(HudModel model)
        {
            if (_infoSlots == null) return;
            _infoSlots[0].SetInt(model.Alive1 ? model.Length1 : 0);
            _infoSlots[1].SetInt(model.Kills1);
            _infoSlots[2].SetInt(model.BestLength);
            if (_infoRows > 1)
            {
                _infoSlots[3].SetInt(model.Alive2 ? model.Length2 : 0);
                _infoSlots[4].SetInt(model.Kills2);
                _infoSlots[5].SetInt(model.BestLength);
            }
            RefreshBuffLine(_infoBuff1, model.BoostOn1, model.BoostLeftSec1, model.MagnetOn1, model.MagnetLeftSec1, true);
            if (_infoRows > 1)
            {
                RefreshBuffLine(_infoBuff2, model.BoostOn2, model.BoostLeftSec2, model.MagnetOn2, model.MagnetLeftSec2, false);
            }
        }

        private void RefreshBuffLine(Text target, bool boostOn, float boostLeft, bool magnetOn, float magnetLeft, bool first)
        {
            int tenthsB = boostOn ? Mathf.RoundToInt(boostLeft * 10f) : -1;
            int tenthsM = magnetOn ? Mathf.RoundToInt(magnetLeft * 10f) : -1;
            int key = tenthsB * 10000 + tenthsM;
            if (first)
            {
                if (key == _buffKey1) return;
                _buffKey1 = key;
            }
            else
            {
                if (key == _buffKey2) return;
                _buffKey2 = key;
            }

            _buffBuilder.Length = 0;
            _buffBuilder.Append(UiTexts.InfoBuffPrefix);
            bool any = false;
            if (tenthsB >= 0)
            {
                _buffBuilder.Append(UiTexts.BuffBoost);
                _buffBuilder.Append(' ');
                _buffBuilder.Append(UiFormat.BuffSeconds(tenthsB * 0.1f));
                any = true;
            }
            if (tenthsM >= 0)
            {
                if (any) _buffBuilder.Append(" / ");
                _buffBuilder.Append(UiTexts.BuffMagnet);
                _buffBuilder.Append(' ');
                _buffBuilder.Append(UiFormat.BuffSeconds(tenthsM * 0.1f));
                any = true;
            }
            if (!any) _buffBuilder.Append("无");
            if (target != null) target.text = _buffBuilder.ToString();
        }
    }
}
