using System;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Audio;
using PoseSnake.Core;
using PoseSnake.Input;
using PoseSnake.Presentation;

namespace PoseSnake.UI
{
    /// <summary>
    /// 选角屏（UI-v2 第 8 屏，geometry: `select`）：**准备完成之后**弹出，双人共用同一张 4×2 表格（右下留空）。
    /// 玩法职责（用户口径）：
    ///   · 背景 `bg-select`；标题「选择角色」+ 副标题「准备完成后弹出 · 双人共用同一表格 · 右手腕点位各控一个光标」；
    ///   · **7 格**：`cell-base` 九宫格底（200×200）+ 156×156 圆形头像（`avatar-*.png`，素材本身就是圆的）
    ///     + 名字（26px，格底）+ 序号（16px，左上）；
    ///   · **两个高亮框**：1P 绿 `cell-selected`、2P 橙（同一张 `cell-selected` 染橙）216×216，各带 64×28 的「1P / 2P」角标。
    ///     因为 `cell-selected` 是一张**实心**深蓝面板（200×200 不透明），直接按 216 铺开会把格子盖住：
    ///     所以它在这块只当「底色 / 光晕」用（低 alpha），真正的 4px 描边是四条白线图 —— 见 <see cref="BuildCursor"/>；
    ///   · **两个自由光标**（每玩家一个，<see cref="BuildFreeCursors"/>）：**五指并拢的手形矢量图** 72
    ///     + 玩家色光晕 84（1P 绿 / 2P 橙，α0.32）+ **握拳进度环** 84（青色 #63E4E4，顺时针填充）——
    ///     2026-11-24 起不再用「圆点 + 圆环 + icon-hand」三层叠，
    ///     直接贴一张 `UI/cursor-hand`（白面 #F2FBFF + 3px 青边 #63E4E4，art-bake/ui-art/cursor/hand-v1.png）。
    ///     连续跟随各自右手腕（<see cref="PoseFreeCursor"/>，只做 0.05s 轻平滑，**不吸附不迟滞**），
    ///     手腕原始值先归一化到 0..1，再经**每人一份的自适应量程** <see cref="PoseHandRange"/>
    ///     （手自然挥手的那一小段 → 整块网格，2026-11-25 修「光标只能在小矩形里动」），
    ///     最后线性映射进**网格矩形**（四周内缩 20），不是全屏；
    ///     光标中心落在某格内 → 那格的高亮框亮起（沿用上面的 216 外框，只换位置）；
    ///     落在两格之间的**缝隙**→ 保持上一次有效的格（不闪烁）；没有体感数据 → 光标隐藏；
    ///     握拳时手形外圈出现进度环（0→100%，0.45s 满），松手立刻消失；满环 → 确认：光标绿闪 0.15s +
    ///     目标格亮绿边 + 勾选角标；
    ///   · **输入仲裁 0.5s**：DPAD 一动 → 该玩家光标立刻隐藏、高亮框由 DPAD 直接走；
    ///     之后手腕必须**连续移动**满 0.5s 才把控制权抢回（谁最后动听谁的，避免两边互相拽）；
    ///   · **勾选角标** 40×40（`icon-check`，绿 / 橙底）：已经确定的格子显示；
    ///   · 状态区（左）：`1P 已选：辣条蛇 √` / `2P 选择中…`；图例（中）：两行（移动手腕 / 握拳）+ 自绘拳头；
    ///     开始按钮（右）：`btn-primary` 320×72，**两位都确定后才可用**，否则 `btn-disabled`；
    ///   · 单人只显示 1P 光标（2P 的光标 / 角标 / 勾选 / 状态行全部隐藏）；
    ///   · **姿态**：每帧从 <see cref="PoseDebug"/> 取右手腕归一化坐标 → 自由光标（0.05s 轻平滑，连续）
    ///     → 网格命中格（缝隙保持上一格）→ 高亮框；吸附光标 <see cref="PoseGridCursor"/>（平滑 + 迟滞）继续跑，
    ///     但**只服务 DPAD 兜底与诊断读数**，不再决定高亮格。握拳交给 <see cref="PoseFistState"/>
    ///     （0.45s 保持 + SDK 手态 / ratio 取或 + 可见度门槛）→ 确定；进页面 0.8s 内忽略握拳。
    ///   · **兜底**：遥控器 DPAD 移动「当前遥控玩家」的光标、OK = 确定（7 个格子都是可聚焦 Button）；
    ///     「开始游戏」在两人都确定前 `interactable = false`，UiNav 走不过去，和禁用配色是同一个状态。
    /// 生命周期：<see cref="Show"/> 只负责显示（**不清已选**，返回键回准备再回来时保留）；
    /// <see cref="ResetAll"/> 才是新会话（回主界面 / 新一局）的清状态入口，由 UiRoot 调。
    /// 每帧由 <see cref="UiRoot"/> 喂 PoseDebug[]（索引 = 槽位），本类不读键、不读相机、不碰世界。
    /// </summary>
    public sealed class SelectScreen
    {
        // ------------------------------------------------------------------
        // geometry.json（screen 8）—— 单位 = 1920×1080 设计稿像素
        // ------------------------------------------------------------------

        /// <summary>格子边长 200。</summary>
        public const float CellSize = 200f;

        /// <summary>格子间距 24。</summary>
        public const float CellGap = 24f;

        /// <summary>七格网格水平居中。</summary>
        public const float GridX = (1920f - GridWidth) / 2f;

        /// <summary>网格起点 y。</summary>
        public const float GridY = (1080f - GridHeight) / 2f;

        /// <summary>网格区域宽 = 4 格 + 3 间隙（自由光标的映射目标矩形）。</summary>
        public const float GridWidth = PoseHandMath.GridCols * CellSize + (PoseHandMath.GridCols - 1) * CellGap;

        /// <summary>网格区域高 = 2 格 + 1 间隙。</summary>
        public const float GridHeight = PoseHandMath.GridRows * CellSize + (PoseHandMath.GridRows - 1) * CellGap;

        /// <summary>
        /// 自由光标映射到网格矩形时的四周内边距 20：手腕打到 (0,0)/(1,1) 时光标中心落在
        /// 网格外沿再内缩 20 的位置，仍能盖住第一 / 最后一格的边角，又不会飘出网格。
        /// </summary>
        public const float FreeCursorInset = 20f;

        /// <summary>输入仲裁窗口 0.5s：DPAD 动过之后，手腕要连续移动这么久才抢回控制权。</summary>
        public const float InputArbitrationSec = 0.5f;

        /// <summary>体感抢回的位移判据（归一化）：手腕相对「DPAD 接手那一刻」的位置移动超过它才算「在动」。</summary>
        public const float PoseResumeMoveN = 0.012f;

        /// <summary>输入源：体感（自由光标可见）。</summary>
        private const int InputPose = 0;

        /// <summary>输入源：遥控器 DPAD（自由光标隐藏，高亮框由 DPAD 直接走）。</summary>
        private const int InputDpad = 1;

        /// <summary>头像边长 156（圆形，素材本身带透明圆角）。</summary>
        public const float AvatarSize = 156f;

        /// <summary>头像在格子里的上边距（8）。
        /// 为什么不是垂直居中（22）：名字 26px 要压在格子底部，156 + 26 + 18 = 200，居中的话会被名字压住 8px。</summary>
        public const float AvatarTop = 8f;

        /// <summary>光标边长 216（= 格子 200 外扩 8×2）。</summary>
        public const float CursorSize = 216f;

        /// <summary>光标外扩量 8。</summary>
        public const float CursorOutset = 8f;

        /// <summary>格子名字字号 26。</summary>
        public const int NameFontSize = 26;

        /// <summary>格子序号字号 16。</summary>
        public const int IndexFontSize = 16;

        /// <summary>1P 角标尺寸 64×28。</summary>
        public static readonly Vector2 TagSize = new Vector2(64f, 28f);

        /// <summary>1P 颜色（绿 #7DE07D，与 UiArt.TextAccent 同源）。</summary>
        public static readonly Color Color1P = new Color(0.49f, 0.878f, 0.49f, 1f);

        /// <summary>2P 颜色（橙 #E8833A，geometry 的标注色）。</summary>
        public static readonly Color Color2P = new Color(0.909f, 0.514f, 0.227f, 1f);

        /// <summary>两位都确定后自动开局的等待（秒）：让「可用」状态看得见，再发车；按 OK 可以立刻走。</summary>
        public const float AutoStartDelaySec = 1.4f;

        /// <summary>
        /// 格子总数 7（4 + 3 布局）—— 只是**几何常量**，不是角色数量：
        /// 每格的名字 / 头像 / 皮肤 id 一律查 <see cref="SkinCatalog"/>
        /// （<see cref="SkinCatalog.NameAt"/> / <see cref="SkinCatalog.AvatarPathAt"/> / <see cref="SkinCatalog.IdAt"/>）。
        /// 这里原来硬编码过一份 CharacterNames + AvatarKeys，与 skins.json 各自为政（改表不改码就不生效）—— 已删除。
        /// </summary>
        public const int CellCount = PoseHandMath.CellCount;

        // ------------------------------------------------------------------
        // 视图对象
        // ------------------------------------------------------------------

        /// <summary>一个角色格的控件。</summary>
        private sealed class CellView
        {
            public RectTransform Root;
            public Image Base;
            public Image Avatar;
            public Text Name;
            public Text Index;
            public RectTransform FlashRoot;
            public Image[] FlashEdges;
            public RectTransform CheckRoot;
            public Image CheckBg;
            public Image CheckIcon;
            public Button Button;
        }

        /// <summary>一名玩家的光标（含四肢描边 / 角标）。</summary>
        private sealed class CursorView
        {
            public RectTransform Root;
            public Image Glow;
            public Image[] Edges;
            public RectTransform TagRoot;
            public Image TagBg;
            public Text TagText;
        }

        /// <summary>一名玩家的自由光标（跟随手腕连续移动的手形图 + 玩家色光晕 + 握拳进度环）。</summary>
        private sealed class FreeCursorView
        {
            public RectTransform Root;
            public Image Glow;
            public Image RingBack;
            public Image RingFill;
            public Image Hand;
        }

        private RectTransform _root;
        private RectTransform _gridRoot;
        private RectTransform _dotsRoot;
        private readonly CellView[] _cells = new CellView[CellCount];
        private readonly CursorView[] _cursors = new CursorView[2];
        private readonly FreeCursorView[] _dots = new FreeCursorView[2];
        private Text _status1;
        private Text _status2;
        private Text _soloNote;
        private Image _startImage;
        private Button _startButton;
        private Text _startLabel;
        private Text _startState;
        private UiNav _nav;

        // ---- 每帧状态 ----
        private bool _built;
        private bool _visible;
        private int _playerCount = 1;
        private bool _p2Optional;
        private int RequiredPicks { get { return _p2Optional ? 1 : _playerCount; } }
        private readonly int[] _cursorCell = new int[2];
        private readonly int[] _picked = { -1, -1 };
        private readonly PoseGridCursor[] _grid = { new PoseGridCursor(), new PoseGridCursor() };
        private readonly PoseFreeCursor[] _free = { new PoseFreeCursor(), new PoseFreeCursor() };
        private readonly PoseFistState[] _fist = { new PoseFistState(), new PoseFistState() };
        private readonly float[][] _handXs = new float[2][];
        private readonly float[][] _handYs = new float[2][];

        /// <summary>确认后**光标绿闪**的剩余秒数（0 = 不闪；<see cref="UiArt.ConfirmFlashSec"/> 0.15s）。</summary>
        private readonly float[] _flashSec = new float[2];

        /// <summary>确认后**目标格绿边**的剩余秒数（每格一份；0 = 不亮）。</summary>
        private readonly float[] _cellFlashSec = new float[CellCount];

        // ---- 手部追踪白名单（SDK 侧 SetTrackHandsAndFace）----
        // 真机实测（2026-11-25）：不调用它时 native 只给 18 点骨架 + 手光标，**从不给 21 点手部数据**，
        // 于是 ratio 恒 NaN、SDK Fist 恒 false，握拳确认在真机上等于没有数据源。
        // 这里在选角屏期间按 PoseDebug.PersonId 打开右手手部追踪，离开选角屏再关掉（省性能）。
        /// <summary>每位玩家当前申请手部追踪的 personId（-1 = 还没拿到 / 已关）。</summary>
        private readonly int[] _handTrackIds = { -1, -1 };

        /// <summary>personId 变化后需要重新下发白名单。</summary>
        private bool _handTrackDirty;

        /// <summary>白名单当前是否已经打开（关的时候用）。</summary>
        private bool _handTrackOn;

        /// <summary>最近一次 SetTrackHandsAndFace 的返回码（0 = 成功；诊断日志读它）。</summary>
        private int _handTrackRc = -1;

        /// <summary>下发失败后的重试间隔（帧服务还没连上时不要每帧调原生）。</summary>
        private float _handTrackRetrySec;

        // ---- 自由光标的「量程」：手的小行程 → 整个 3×2 网格（每人一份，互不影响）----
        /// <summary>
        /// 每位玩家一份手腕量程（见 <see cref="PoseHandRange"/>）：把「这名玩家自然挥手走过的那一段」
        /// 映射到整个网格。**每人独立**：双人时两套量程各走各的，一个人手位低不会影响另一个人的光标。
        /// </summary>
        private readonly PoseHandRange[] _range = { new PoseHandRange(), new PoseHandRange() };

        /// <summary>本帧喂进量程的原始手腕（0..1，已按帧尺寸归一化；诊断日志读它）。</summary>
        private readonly float[] _rawWristX = { float.NaN, float.NaN };

        private readonly float[] _rawWristY = { float.NaN, float.NaN };

        /// <summary>本帧手腕可见度（诊断日志读它）。</summary>
        private readonly float[] _wristVis = { float.NaN, float.NaN };

        /// <summary>
        /// SDK 侧**真正的原始值**（诊断日志的 raw0）：21 点手模型给 0..1，退化口径给的是 18 关节右手腕的
        /// **镜像后像素**（<see cref="PoseDebug.Landmarks"/>[10]，还没除帧尺寸）。和 `raw`（归一化后）分开打，
        /// 一眼就能看出 SDK 到底给的是哪种口径。
        /// </summary>
        private readonly float[] _sdkRawX = { float.NaN, float.NaN };

        private readonly float[] _sdkRawY = { float.NaN, float.NaN };

        /// <summary>本帧原始值是不是来自 21 点手模型（false = 退化到 18 关节右手腕像素）。</summary>
        private readonly bool[] _sdkHandModel = { false, false };

        /// <summary>本帧 SDK 报的静态手态（HandStateType.Fist）——诊断日志用。</summary>
        private readonly bool[] _sdkFistNow = { false, false };

        /// <summary>本帧 SDK 的人体 id（PersonId）——诊断日志 / 手部白名单用。</summary>
        private readonly int[] _personId = { -1, -1 };

        // ---- 自由光标 / 输入仲裁（每玩家一份）----
        /// <summary>自由光标当前的屏幕点（设计稿 px，= 手腕归一化映射进网格矩形后的点）。</summary>
        private readonly float[] _dotX = { GridX + GridWidth * 0.5f, GridX + GridWidth * 0.5f };

        private readonly float[] _dotY = { GridY + GridHeight * 0.5f, GridY + GridHeight * 0.5f };

        /// <summary>自由光标这一帧是否该画（体感在驱动 + 还没确定）。</summary>
        private readonly bool[] _dotOn = new bool[2];

        /// <summary>输入源：<see cref="InputPose"/> / <see cref="InputDpad"/>，每人一份。</summary>
        private readonly int[] _inputMode = new int[2];

        /// <summary>体感试图抢回控制权的累计秒数（DPAD 之后的连续移动时间）。</summary>
        private readonly float[] _poseArmSec = new float[2];

        /// <summary>最近一帧的原始手腕归一化坐标（DPAD 接手时当锚点）。</summary>
        private readonly float[] _wristX = new float[2];
        private readonly float[] _wristY = new float[2];

        /// <summary>DPAD 接手那一刻的手腕位置（抢回判据的基准）。</summary>
        private readonly float[] _dpadAnchorX = new float[2];
        private readonly float[] _dpadAnchorY = new float[2];

        /// <summary>「光标落在缝隙、保持上一格」的日志节流（1s 一行，别刷屏）。</summary>
        private float _gapLogSec;
        private int _remoteSlot;
        private bool _startEnabled;
        private bool _started;
        private float _autoStartSec = -1f;
        private float _logSec;
        private string _lastNavKey = "";
        private bool _navSynced;

        // ---- 诊断日志（[HandCursor]）：**默认开启**，PlayerPrefs poseSnakeHandLog=0 才关 ----
        /// <summary>诊断开关的 PlayerPrefs 键（缺省 = 1 = 开）。真机上不依赖任何项目内文件。</summary>
        private const string HandLogPref = "poseSnakeHandLog";

        /// <summary>
        /// 是否启用自适应量程（2026-11-25 打开）：<c>true</c> = 归一化手腕先过 <see cref="PoseHandRange"/>
        /// 再进网格矩形。初值用真机实测范围（x 0.32~1.00 / y 0.10~0.65），所以开局就铺满整块网格；
        /// 之后按「挥手重贴」+「空闲 5%/分钟微收」自适应。改 <c>false</c> 可一键退回原来的直通映射
        /// （诊断对比用）。（不用 const：const 会让另一分支变成 CS0162 不可达代码，编译门要求 0 警告。）
        /// </summary>
        private static readonly bool UseAdaptiveRange = true;

        /// <summary>诊断是否开着（默认开；PlayerPrefs poseSnakeHandLog=0 关）。</summary>
        private bool _handLogOn = true;

        /// <summary>进选角屏之后的秒数（日志的 t=12.3）。</summary>
        private float _selSec;

        /// <summary>[HandCursor] 1Hz 日志节流。</summary>
        private float _handLogSec;

        /// <summary>当前这一秒内原始手腕的 min/max（NaN = 这一秒还没有样本）。</summary>
        private readonly float[] _secMinX = { float.NaN, float.NaN };

        private readonly float[] _secMaxX = { float.NaN, float.NaN };
        private readonly float[] _secMinY = { float.NaN, float.NaN };
        private readonly float[] _secMaxY = { float.NaN, float.NaN };

        /// <summary>最近 5 秒的环形缓冲（每个玩家 5 个 1 秒窗口；<see cref="_ringFill"/> = 已填几个）。</summary>
        private readonly float[,] _ringMinX = new float[2, 5];

        private readonly float[,] _ringMaxX = new float[2, 5];
        private readonly float[,] _ringMinY = new float[2, 5];
        private readonly float[,] _ringMaxY = new float[2, 5];
        private readonly int[] _ringFill = { 0, 0 };
        private readonly int[] _ringHead = { 0, 0 };
#if UNITY_EDITOR
        /// <summary>截图夹具接管自动开局：置 true 后两位都确定也不会自己发车（冻结后截图才拍得到「可用」态）。</summary>
        private bool _devRigHoldAutoStart;

        /// <summary>夹具轮询节流（0.25s；产物里不存在）。</summary>
        private float _devRigSec;

        /// <summary>夹具 wrist=0：这一帧起不再用体感手腕改光标（截图要固定状态）。</summary>
        private bool _devRigFreezePose;

        /// <summary>上一次读到的夹具内容（内容不变就不重复应用）。</summary>
        private string _lastDevRigText = "";
#endif

        /// <summary>两位都确定并按下「开始游戏」（或自动倒计时到点）—— BootFlow 据此真正开局。</summary>
        public event Action StartPressed;

        /// <summary>返回键（由 UiRoot.HandleBack 转进来）—— BootFlow 据此回准备页。</summary>
        public event Action BackRequested;

        /// <summary>根节点。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>是否显示中。</summary>
        public bool Visible
        {
            get { return _visible; }
        }

        /// <summary>当前人数（1 / 2）。</summary>
        public int PlayerCount
        {
            get { return _playerCount; }
        }

        /// <summary>某位玩家最终确定的格子（0..5；-1 = 还没确定）。</summary>
        public int Picked(int player)
        {
            if (player < 0 || player >= 2) return -1;
            return _picked[player];
        }

        /// <summary>两位都确定了吗（单人 = 只有 1P）。</summary>
        public bool AllPicked
        {
            get { return AllPickedInternal(); }
        }

        /// <summary>当前是否处于「可用」态（开始按钮已点亮）。</summary>
        public bool StartEnabled
        {
            get { return _startEnabled; }
        }

        /// <summary>当前遥控玩家（0 = 1P，1 = 2P；DPAD / OK 作用在这个人的光标上）。</summary>
        public int RemoteSlot
        {
            get { return _remoteSlot; }
        }

        // ------------------------------------------------------------------
        // 建页
        // ------------------------------------------------------------------

        /// <summary>建整页（nav 非空时把 7 个格子 + 开始按钮注册到选角屏焦点图）。</summary>
        public void Build(RectTransform parent, UiNav nav)
        {
            _nav = nav;
            _root = UiKit.NewRect("Select", parent);
            UiKit.Stretch(_root);

            Image bg = UiKit.NewImage("Bg", _root, UiSprites.BgSelect, Color.white);
            UiKit.Stretch(bg.rectTransform);
            if (bg.sprite == null) Debug.LogWarning("[UI] 选角背景素材缺失：UI/bg-select");

            Text title = UiKit.Bold(UiKit.NewText("Title", _root, UiTexts.SelectTitle, 46, UiArt.TextPrimary, TextAnchor.MiddleCenter));
            UiArt.PlaceScreen(title.rectTransform, 610f, 40f, 700f, 60f);
            UiKit.AddShadow(title, new Color(0f, 0f, 0f, 0.75f), 2.5f);

            Text sub = UiKit.NewText("Sub", _root, UiTexts.SelectSubtitle, 20, UiArt.TextSecondary, TextAnchor.MiddleCenter);
            UiArt.PlaceScreen(sub.rectTransform, 520f, 100f, 880f, 30f);

            _gridRoot = UiKit.NewRect("Grid", _root);
            UiKit.Stretch(_gridRoot);
            BuildCells();
            BuildCursors();
            BuildStatus();
            BuildLegend();
            BuildStart();
            BuildFreeCursors();   // 最后建 = 在 _root 的最上层（光标必须压过格子 / 高亮框）

            Text backHint = UiKit.NewText("BackHint", _root, UiTexts.SelectBackHint, 16, UiArt.TextSecondary, TextAnchor.MiddleRight);
            UiArt.PlaceScreen(backHint.rectTransform, 1448f, 1034f, 424f, 22f);

            if (nav != null)
            {
                for (int i = 0; i < _cells.Length; i++)
                {
                    nav.BindFocusable(UiScreenId.Select, UiNavSpec.SelectCellKeys[i], _cells[i].Button);
                    // 焦点可视化关掉：屏幕上只该看到 1P / 2P 两个手腕光标。
                    nav.SuppressFocusVisual(UiScreenId.Select, UiNavSpec.SelectCellKeys[i]);
                }
                nav.BindButton(UiScreenId.Select, UiNavSpec.SelectStart, _startButton);
                nav.Commit(UiScreenId.Select);
            }

            for (int i = 0; i < 2; i++)
            {
                _handXs[i] = new float[PoseHandProbe.HandJointCount];
                _handYs[i] = new float[PoseHandProbe.HandJointCount];
            }

            _built = true;
            Hide();
            Debug.Log("[UI] 选角屏：" + CellCount + " 格 · 2 光标（1P 绿 / 2P 橙）· 开始按钮两位都确定后可用");
        }

        /// <summary>角色格：底 / 头像 / 名字 / 序号 / 勾选角标（角标最后建 = 压在最上面）。</summary>
        private readonly Sprite[,] _equippedPortraits = new Sprite[2, 7];
        private readonly Image[,] _seatPortraits = new Image[2, 7];
        private int _portraitSeat = -1;

        private void LoadEquippedPortraits()
        {
            for (int i = 0; i < _cells.Length; i++)
            for (int seat = 0; seat < 2; seat++)
            {
                RoleRef role = seat < _playerCount && !(seat == 1 && _p2Optional) ? IdentityService.RoleOf(seat) : null;
                DemonShopProduct look = role == null ? null : DemonShop.ResolveAppearance(IdentityService.Current.AccountId, role.UserId, SkinCatalog.IdAt(i));
                _equippedPortraits[seat, i] = look == null ? null : UiSprites.Get(look.AvatarPath, Vector4.zero);
                Image marker = _seatPortraits[seat, i];
                marker.sprite = _equippedPortraits[seat, i];
                marker.enabled = _playerCount == 2 && marker.sprite != null;
            }
            _portraitSeat = -1;
            RefreshEquippedPortraits();
        }

        private void RefreshEquippedPortraits()
        {
            int seat = Mathf.Clamp(_remoteSlot, 0, 1);
            if (seat == _portraitSeat) return;
            _portraitSeat = seat;
            for (int i = 0; i < _cells.Length; i++)
                _cells[i].Avatar.sprite = _equippedPortraits[seat, i] ?? UiSprites.Get(SkinCatalog.AvatarPathAt(i), Vector4.zero);
        }

        private void BuildCells()
        {
            for (int i = 0; i < _cells.Length; i++)
            {
                CellView c = new CellView();
                float x = CellX(i);
                float y = CellY(i);

                c.Root = UiKit.NewRect("Cell" + (i + 1), _gridRoot);
                UiArt.PlaceScreen(c.Root, x, y, CellSize, CellSize);

                c.Base = UiKit.NewImage("Base", c.Root, UiSprites.CellBase, Color.white);
                UiKit.NineSlice(c.Base, UiSprites.CellBase, new Vector4(32f, 32f, 32f, 32f));
                UiKit.Stretch(c.Base.rectTransform);
                if (c.Base.sprite == null) Debug.LogWarning("[UI] 选角格底素材缺失：UI/cell-base");

                // 头像路径**也来自表**：换头像只改 skins.json 的 avatar 字段
                string avatarPath = SkinCatalog.AvatarPathAt(i);
                Sprite avatar = string.IsNullOrEmpty(avatarPath) ? null : UiSprites.Get(avatarPath, Vector4.zero);
                c.Avatar = UiKit.NewImage("Avatar", c.Root, avatar, Color.white);
                c.Avatar.preserveAspect = true;
                UiArt.PlaceScreen(c.Avatar.rectTransform, (CellSize - AvatarSize) * 0.5f, AvatarTop, AvatarSize, AvatarSize);
                if (avatar == null) Debug.LogWarning("[UI] 选角头像素材缺失："
                    + (string.IsNullOrEmpty(avatarPath) ? "(SkinCatalog 目录不可用)" : avatarPath));

                c.Name = UiKit.Bold(UiKit.NewText("Name", c.Root, CellName(i), NameFontSize, UiArt.TextPrimary, TextAnchor.MiddleCenter));
                UiArt.PlaceScreen(c.Name.rectTransform, 0f, 168f, CellSize, 30f);
                UiKit.AddShadow(c.Name, new Color(0f, 0f, 0f, 0.85f), 1.6f);

                for (int p = 0; p < 2; p++)
                {
                    float iconX = p == 0 ? 6f : CellSize - 55f;
                    Image ownPortrait = UiKit.NewImage("EquippedP" + (p + 1), c.Root, null, Color.white);
                    ownPortrait.preserveAspect = true;
                    UiArt.PlaceScreen(ownPortrait.rectTransform, iconX, 118f, 49f, 49f);
                    UiKit.SetActive(ownPortrait.gameObject, true);
                    ownPortrait.enabled = false;
                    _seatPortraits[p, i] = ownPortrait;
                }
                c.Index = UiKit.NewText("Index", c.Root, (i + 1).ToString("00"), IndexFontSize, UiArt.TextSecondary, TextAnchor.MiddleLeft);
                UiArt.PlaceScreen(c.Index.rectTransform, 10f, 4f, 40f, 20f);

                // 确认闪光：目标格亮绿边 0.15s（四条 6px 绿线贴格边；建在勾选角标之前 = 角标压在最上面）
                c.FlashRoot = UiKit.NewRect("ConfirmFlash", c.Root);
                UiKit.Stretch(c.FlashRoot);
                c.FlashEdges = new Image[4];
                for (int e = 0; e < 4; e++)
                {
                    c.FlashEdges[e] = UiKit.NewLine("Edge" + e, c.FlashRoot, UiArt.ConfirmFlashColor);
                }
                UiArt.PlaceScreen(c.FlashEdges[0].rectTransform, 0f, 0f, CellSize, 6f);                 // 上
                UiArt.PlaceScreen(c.FlashEdges[1].rectTransform, 0f, CellSize - 6f, CellSize, 6f);      // 下
                UiArt.PlaceScreen(c.FlashEdges[2].rectTransform, 0f, 0f, 6f, CellSize);                 // 左
                UiArt.PlaceScreen(c.FlashEdges[3].rectTransform, CellSize - 6f, 0f, 6f, CellSize);      // 右
                c.FlashRoot.gameObject.SetActive(false);

                // 勾选角标 40×40（geometry: 格右上角内缩 8）：绿 / 橙底 + icon-check
                c.CheckRoot = UiKit.NewRect("Check", c.Root);
                UiArt.PlaceScreen(c.CheckRoot, 152f, 8f, 40f, 40f);
                c.CheckBg = UiKit.NewImage("Bg", c.CheckRoot, UiSprites.Chip, Color1P);
                UiKit.NineSlice(c.CheckBg, UiSprites.Chip, new Vector4(24f, 24f, 24f, 24f));
                UiKit.Stretch(c.CheckBg.rectTransform);
                c.CheckIcon = UiKit.NewImage("Icon", c.CheckRoot, UiSprites.Icon("check"), new Color(1f, 1f, 1f, 0.95f));
                UiKit.Stretch(c.CheckIcon.rectTransform, 6f, 6f, 6f, 6f);
                c.CheckRoot.gameObject.SetActive(false);

                // 点击热区 = 格底本身（Button 让遥控器 OK / 鼠标点击都落到「确定这一格」）
                c.Base.raycastTarget = true;
                c.Button = c.Base.gameObject.AddComponent<Button>();
                c.Button.targetGraphic = c.Base;
                c.Button.transition = Selectable.Transition.None;
                c.Button.navigation = UiKit.Focusable();
                int index = i;
                c.Button.onClick.AddListener(delegate { OnCellClicked(index); });

                _cells[i] = c;
            }
        }

        /// <summary>
        /// 两个手腕光标：`cell-selected` 低 alpha 当底色光晕 + 四条 4px 白线当描边（见类注释：素材是实心面板）。
        /// 角标 64×28 贴在光标左上角外侧（右沿 = 光标左沿，与 geometry 一致）。
        /// </summary>
        private void BuildCursors()
        {
            for (int p = 0; p < 2; p++)
            {
                Color tint = p == 0 ? Color1P : Color2P;
                CursorView v = new CursorView();

                v.Root = UiKit.NewRect("Cursor" + (p + 1), _gridRoot);
                UiArt.PlaceScreen(v.Root, CellX(0) - CursorOutset, CellY(0) - CursorOutset, CursorSize, CursorSize);

                v.Glow = UiKit.NewImage("Glow", v.Root, UiSprites.CellSelected, new Color(tint.r, tint.g, tint.b, 0.20f));
                UiKit.NineSlice(v.Glow, UiSprites.CellSelected, new Vector4(32f, 32f, 32f, 32f));
                UiKit.Stretch(v.Glow.rectTransform);

                v.Edges = new Image[4];
                for (int e = 0; e < 4; e++)
                {
                    Image edge = UiKit.NewLine("Edge" + e, v.Root, tint);
                    v.Edges[e] = edge;
                }
                UiArt.PlaceScreen(v.Edges[0].rectTransform, 0f, 0f, CursorSize, 4f);                    // 上
                UiArt.PlaceScreen(v.Edges[1].rectTransform, 0f, CursorSize - 4f, CursorSize, 4f);       // 下
                UiArt.PlaceScreen(v.Edges[2].rectTransform, 0f, 0f, 4f, CursorSize);                    // 左
                UiArt.PlaceScreen(v.Edges[3].rectTransform, CursorSize - 4f, 0f, 4f, CursorSize);       // 右

                v.TagRoot = UiKit.NewRect("Tag", _gridRoot);
                UiArt.PlaceScreen(v.TagRoot, CellX(0) - CursorOutset - TagSize.x, CellY(0) - CursorOutset - 14f,
                    TagSize.x, TagSize.y);
                v.TagBg = UiKit.NewImage("Bg", v.TagRoot, UiSprites.Chip, tint);
                UiKit.NineSlice(v.TagBg, UiSprites.Chip, new Vector4(24f, 24f, 24f, 24f));
                UiKit.Stretch(v.TagBg.rectTransform);
                v.TagText = UiKit.Bold(UiKit.NewText("Text", v.TagRoot, p == 0 ? UiTexts.Player1Tag : UiTexts.Player2Tag,
                    18, UiArt.ButtonInk, TextAnchor.MiddleCenter));
                UiKit.Stretch(v.TagText.rectTransform);

                _cursors[p] = v;
            }
        }

        /// <summary>
        /// 两个**自由光标**（跟随手腕连续移动的**手形**光标）：
        ///   玩家色光晕 84（1P 绿 / 2P 橙，alpha 0.32）→ **手形矢量图 72**（白面 + 3px 青边，贴原色不染色）。
        /// 根节点 84×84 的中心 = 手腕映射点（所以摆放用 <see cref="UiArt.PlaceScreenCenter"/>）。
        /// 挂在自己的 <c>_dotsRoot</c> 上（`_root` 的最后一个孩子）：格子的高亮框在 `_gridRoot` 里怎么
        /// SetAsLastSibling 都盖不到光标 —— 满足「光标始终可见（在格子上层）」。
        /// 默认隐藏：只有真的来手腕数据（且该玩家还没确定）才显示。
        /// 素材缺失时只留光晕（不崩、不空），并打一条 warning 方便 logcat 对照。
        /// </summary>
        private void BuildFreeCursors()
        {
            _dotsRoot = UiKit.NewRect("FreeCursors", _root);
            UiKit.Stretch(_dotsRoot);

            for (int p = 0; p < 2; p++)
            {
                Color tint = p == 0 ? Color1P : Color2P;
                FreeCursorView v = new FreeCursorView();

                v.Root = UiKit.NewRect("FreeCursor" + (p + 1), _dotsRoot);
                UiArt.PlaceScreenCenter(v.Root, _dotX[p], _dotY[p], UiArt.FreeCursorGlowSize, UiArt.FreeCursorGlowSize);

                v.Glow = UiKit.NewImage("Glow", v.Root, UiKit.CircleSprite(),
                    new Color(tint.r, tint.g, tint.b, UiArt.FreeCursorGlowAlpha));
                UiKit.Stretch(v.Glow.rectTransform);

                // 握拳进度环：底圈（深色，读得出环的范围）+ 青环（Filled / Radial360 / 从 12 点顺时针 0→100%）
                v.RingBack = UiKit.NewImage("RingBack", v.Root, UiArt.FistRingSprite(), UiArt.FistRingBackColor);
                PlaceFreeCursorCentered(v.RingBack.rectTransform, UiArt.FistRingSize);

                v.RingFill = UiKit.NewImage("RingFill", v.Root, UiArt.FistRingSprite(), UiArt.FistRingColor);
                PlaceFreeCursorCentered(v.RingFill.rectTransform, UiArt.FistRingSize);
                v.RingFill.type = Image.Type.Filled;
                v.RingFill.fillMethod = Image.FillMethod.Radial360;
                v.RingFill.fillOrigin = (int)Image.Origin360.Top;
                v.RingFill.fillClockwise = true;
                v.RingFill.fillAmount = 0f;

                // 手形光标（72×72，几何居中）：素材自带白面 + 3px 青边，直接贴原色
                v.Hand = UiKit.NewImage("Hand", v.Root, UiSprites.CursorHand, Color.white);
                PlaceFreeCursorCentered(v.Hand.rectTransform, UiArt.FreeCursorHandSize);
                if (v.Hand.sprite == null) Debug.LogWarning("[UI] 手形光标素材缺失：UI/cursor-hand");

                UiKit.SetActive(v.RingBack, false);
                UiKit.SetActive(v.RingFill, false);
                v.Root.gameObject.SetActive(false);
                _dots[p] = v;
            }
        }

        /// <summary>在 84×84 的光标根里居中摆一个 size×size 的子件（手形图）。</summary>
        private static void PlaceFreeCursorCentered(RectTransform rt, float size)
        {
            float offset = (UiArt.FreeCursorGlowSize - size) * 0.5f;
            UiArt.PlaceScreen(rt, offset, offset, size, size);
        }

        /// <summary>左下状态区：`panel-sub` 400×168，1P / 2P 两行 + 单人提示。</summary>
        private void BuildStatus()
        {
            RectTransform statusRoot = UiKit.NewRect("Status", _root);
            UiKit.Stretch(statusRoot);

            Image panel = UiKit.NewImage("Panel", statusRoot, UiSprites.PanelSub, Color.white);
            UiKit.NineSlice(panel, UiSprites.PanelSub, new Vector4(48f, 48f, 48f, 48f));
            UiArt.PlaceScreen(panel.rectTransform, 48f, 880f, 400f, 168f);

            Text statusTitle = UiKit.NewText("Title", statusRoot, UiTexts.SelectStatusTitle, 18, UiArt.TextSecondary, TextAnchor.MiddleLeft);
            UiArt.PlaceScreen(statusTitle.rectTransform, 64f, 892f, 200f, 22f);

            _status1 = UiKit.Bold(UiKit.NewText("P1", statusRoot, string.Empty, 24, Color1P, TextAnchor.MiddleLeft));
            UiArt.PlaceScreen(_status1.rectTransform, 64f, 916f, 368f, 34f);

            _status2 = UiKit.Bold(UiKit.NewText("P2", statusRoot, string.Empty, 24, Color2P, TextAnchor.MiddleLeft));
            UiArt.PlaceScreen(_status2.rectTransform, 64f, 956f, 368f, 34f);

            _soloNote = UiKit.NewText("Solo", statusRoot, UiTexts.SelectSoloNote, 17, UiArt.TextSecondary, TextAnchor.MiddleLeft);
            UiArt.PlaceScreen(_soloNote.rectTransform, 64f, 998f, 368f, 30f);
        }

        /// <summary>中下图例：两行（移动手腕 / 握拳）+ 右侧双人规则；拳头图示是自绘的。</summary>
        private void BuildLegend()
        {
            RectTransform legendRoot = UiKit.NewRect("Legend", _root);
            UiKit.Stretch(legendRoot);

            Image panel = UiKit.NewImage("Panel", legendRoot, UiSprites.PanelSub, Color.white);
            UiKit.NineSlice(panel, UiSprites.PanelSub, new Vector4(48f, 48f, 48f, 48f));
            UiArt.PlaceScreen(panel.rectTransform, 472f, 880f, 952f, 168f);

            Text legendTitle = UiKit.NewText("Title", legendRoot, UiTexts.SelectLegendTitle, 18, UiArt.TextSecondary, TextAnchor.MiddleLeft);
            UiArt.PlaceScreen(legendTitle.rectTransform, 492f, 892f, 240f, 22f);

            // 第 1 行：`icon-hand` 56×56 + 文案
            Image hand = UiKit.NewImage("HandIcon", legendRoot, UiSprites.Icon("hand"), Color.white);
            UiArt.PlaceScreen(hand.rectTransform, 492f, 916f, 56f, 56f);
            Text legendMove = UiKit.Bold(UiKit.NewText("Move", legendRoot, UiTexts.SelectLegendMove, 24,
                UiArt.TextPrimary, TextAnchor.MiddleLeft));
            UiArt.PlaceScreen(legendMove.rectTransform, 560f, 920f, 440f, 40f);

            // 第 2 行：自绘拳头 56×56 + 文案
            BuildFistIcon(legendRoot, 492f, 972f);
            Text legendFist = UiKit.Bold(UiKit.NewText("Fist", legendRoot, UiTexts.SelectLegendFist, 24,
                UiArt.TextPrimary, TextAnchor.MiddleLeft));
            UiArt.PlaceScreen(legendFist.rectTransform, 560f, 976f, 440f, 40f);

            // 竖向分隔线 + 右侧三条规则
            Image divider = UiKit.NewLine("Divider", legendRoot, UiKit.Alpha(UiArt.TextSecondary, 0.35f));
            UiArt.PlaceScreen(divider.rectTransform, 1016f, 900f, 2f, 128f);

            Text rule1 = UiKit.Bold(UiKit.NewText("Rule1", legendRoot, UiTexts.SelectRule1, 22,
                UiArt.TextPrimary, TextAnchor.MiddleLeft));
            UiArt.PlaceScreen(rule1.rectTransform, 1036f, 908f, 360f, 36f);
            Text rule2 = UiKit.Bold(UiKit.NewText("Rule2", legendRoot, UiTexts.SelectRule2, 22,
                UiArt.TextPrimary, TextAnchor.MiddleLeft));
            UiArt.PlaceScreen(rule2.rectTransform, 1036f, 948f, 360f, 36f);
            Text rule3 = UiKit.NewText("Rule3", legendRoot, UiTexts.SelectRule3, 17,
                UiArt.TextSecondary, TextAnchor.MiddleLeft);
            UiArt.PlaceScreen(rule3.rectTransform, 1036f, 988f, 380f, 34f);
        }

        /// <summary>
        /// 自绘拳头（56×56）：掌背一块圆角矩形 + 四个指节圆点 + 拇指。没有 `icon-fist` 素材，
        /// 用 <see cref="UiKit.NewPanel"/> / <see cref="UiKit.CircleSprite"/> 拼一只读得出来的拳，
        /// 颜色跟 `icon-hand` 一样是白色（贴图原色），保证两行图例视觉一致。
        /// </summary>
        private static void BuildFistIcon(Transform parent, float x, float y)
        {
            Color ink = new Color(1f, 1f, 1f, 0.92f);
            RectTransform box = UiKit.NewRect("FistIcon", parent);
            UiArt.PlaceScreen(box, x, y, 56f, 56f);

            Image palm = UiKit.NewPanel("Palm", box, ink, 8);
            UiArt.PlaceScreen(palm.rectTransform, 8f, 18f, 40f, 30f);

            for (int i = 0; i < 4; i++)
            {
                Image knuckle = UiKit.NewImage("Knuckle" + i, box, UiKit.CircleSprite(), ink);
                UiArt.PlaceScreen(knuckle.rectTransform, 10f + i * 9f, 12f, 9f, 9f);
            }

            Image thumb = UiKit.NewPanel("Thumb", box, ink, 5);
            UiArt.PlaceScreen(thumb.rectTransform, 42f, 30f, 12f, 14f);

            // 指缝：两条 1px 暗线，让 40×30 的掌背看起来是"握起来"而不是一块砖
            for (int i = 0; i < 3; i++)
            {
                Image gap = UiKit.NewLine("Gap" + i, box, new Color(0.02f, 0.04f, 0.07f, 0.55f));
                UiArt.PlaceScreen(gap.rectTransform, 16f + i * 8f, 18f, 1f, 18f);
            }
        }

        /// <summary>右下开始按钮：统一按钮皮（暂停页胶囊）320×72；两人都确定前不可交互。</summary>
        private void BuildStart()
        {
            Text startNote = UiKit.NewText("StartNote", _root, UiTexts.SelectStartNote, 18, UiArt.TextSecondary, TextAnchor.MiddleCenter);
            UiArt.PlaceScreen(startNote.rectTransform, 1448f, 884f, 424f, 30f);

            _startImage = UiKit.NewImage("Start", _root, UiSprites.BtnDisabled, StartDisabledTint);
            UiKit.SkinButton(_startImage);
            UiArt.PlaceScreen(_startImage.rectTransform, 1500f, 920f, 320f, 72f);
            _startImage.raycastTarget = true;

            _startButton = _startImage.gameObject.AddComponent<Button>();
            _startButton.targetGraphic = _startImage;
            _startButton.transition = Selectable.Transition.None;
            _startButton.navigation = UiKit.Focusable();
            _startButton.onClick.AddListener(OnStartClicked);

            _startLabel = UiKit.Bold(UiKit.NewText("Label", _startImage.transform, UiTexts.SelectStart, 32,
                UiArt.TextPrimary, TextAnchor.MiddleCenter));
            UiKit.Stretch(_startLabel.rectTransform, 10f, 4f, 10f, 4f);

            _startState = UiKit.NewText("StartState", _root, string.Empty, 18, UiArt.TextSecondary, TextAnchor.MiddleCenter);
            UiArt.PlaceScreen(_startState.rectTransform, 1448f, 1000f, 424f, 32f);
        }

        // ------------------------------------------------------------------
        // 显隐 / 状态
        // ------------------------------------------------------------------

        /// <summary>显示（人数 = 1 / 2）。**不清已选**：返回键回准备再回来时要保留。</summary>
        private bool _aiPlayLabel;

        public void Show(int playerCount, bool p2Optional = false, bool aiPlay = false)
        {
            if (!_built) return;
            _p2Optional = p2Optional;
            _aiPlayLabel = aiPlay;
            if (_p2Optional) _remoteSlot = 0;
            SetPlayerCount(playerCount);
            _visible = true;
            _startEnabled = AllPickedInternal();
            _started = false;
            _autoStartSec = -1f;
            _logSec = 0f;
            _gapLogSec = 0f;
            _navSynced = false;
            _lastNavKey = "";
            // 诊断：默认开（PlayerPrefs poseSnakeHandLog=0 才关）；t= 从进选角屏重新计
            _handLogOn = PlayerPrefs.GetInt(HandLogPref, 1) != 0;
            _selSec = 0f;
            _handLogSec = 0f;
            for (int p = 0; p < 2; p++)
            {
                // 自由光标重新等手腕数据（下一帧 TickPose 里再点亮），输入源回体感
                _dotOn[p] = false;
                _inputMode[p] = InputPose;
                _poseArmSec[p] = 0f;
                _secMinX[p] = float.NaN;
                _secMaxX[p] = float.NaN;
                _secMinY[p] = float.NaN;
                _secMaxY[p] = float.NaN;
                _ringFill[p] = 0;
                _ringHead[p] = 0;
                _flashSec[p] = 0f;
                // 刚进页面 0.8s 忽略握拳：举手 / 调手位的手势不会被当成确认
                _fist[p].ArmGrace();
            }
            for (int i = 0; i < _cellFlashSec.Length; i++) _cellFlashSec[i] = 0f;
            UiKit.SetActive(_root, true);
            ApplyStartState();
            RefreshStatusText();
            RefreshCursorPositions();
            RefreshDots();
            RefreshChecks();
            MoveRemoteToNextUnpicked();  // 重进时 2P 从空席变真人：把遥控器交给尚未确认的席位
            LoadEquippedPortraits();
            Debug.Log("[Select] 显示：真人 " + _playerCount + " · 已选 P1=" + PickedLabel(0) + " / P2=" + PickedLabel(1)
                + " · 遥控玩家=P" + (_remoteSlot + 1) + " · 诊断日志=" + (_handLogOn ? "开" : "关"));
            LogRangeInitial();
        }

        /// <summary>隐藏（开局 / 回准备 / 回主界面）。已选 / 光标位置保留。</summary>
        public void Hide()
        {
            if (!_built) return;
            _visible = false;
            _autoStartSec = -1f;
            DisableHandTracking();   // 离开选角屏：关掉手部白名单（局内不为手模型付性能代价）
            UiKit.SetActive(_root, false);
        }

        /// <summary>新会话清状态（回主界面 / 新一局）：已选、光标、握拳保持全部归零。</summary>
        public void ResetAll()
        {
            _picked[0] = -1;
            _picked[1] = -1;
            _p2Optional = false;
            _cursorCell[0] = 0;
            _cursorCell[1] = 0;
            _grid[0].Reset();
            _grid[1].Reset();
            _free[0].Reset();
            _free[1].Reset();
            _fist[0].Reset();
            _fist[1].Reset();
            // 新会话 = 新的人 / 新的站位：量程回默认 0.25~0.75，重新等一次挥手
            _range[0].Reset();
            _range[1].Reset();
            for (int p = 0; p < 2; p++)
            {
                _rawWristX[p] = float.NaN;
                _rawWristY[p] = float.NaN;
                _wristVis[p] = float.NaN;
                _sdkRawX[p] = float.NaN;
                _sdkRawY[p] = float.NaN;
                _sdkHandModel[p] = false;
                _sdkFistNow[p] = false;
                _personId[p] = -1;
                _secMinX[p] = float.NaN;
                _secMaxX[p] = float.NaN;
                _secMinY[p] = float.NaN;
                _secMaxY[p] = float.NaN;
                _ringFill[p] = 0;
                _ringHead[p] = 0;
                _flashSec[p] = 0f;
                _dotOn[p] = false;
                _inputMode[p] = InputPose;
                _poseArmSec[p] = 0f;
                _dpadAnchorX[p] = 0f;
                _dpadAnchorY[p] = 0f;
                _wristX[p] = 0f;
                _wristY[p] = 0f;
                _dotX[p] = GridX + GridWidth * 0.5f;
                _dotY[p] = GridY + GridHeight * 0.5f;
            }
            for (int i = 0; i < _cellFlashSec.Length; i++) _cellFlashSec[i] = 0f;
            _gapLogSec = 0f;
            _remoteSlot = 0;
            _startEnabled = false;
            _started = false;
            _autoStartSec = -1f;
            if (!_built) return;
            ApplyStartState();
            RefreshCursorPositions();
            RefreshDots();
            RefreshChecks();
            RefreshStatusText();
            if (_nav != null && _visible) _cells[0].Button.Select();
            Debug.Log("[Select] 清状态（新会话）：两位都回到未选、光标回 0 号格");
        }

        /// <summary>切人数（单人时整块 2P 视觉隐藏）。</summary>
        public void SetPlayerCount(int playerCount)
        {
            _playerCount = playerCount >= 2 ? 2 : 1;
            if (!_built) return;
            bool two = _playerCount > 1;
            UiKit.SetActive(_cursors[1].Root, two && !_p2Optional);
            UiKit.SetActive(_cursors[1].TagRoot, two && !_p2Optional);
            UiKit.SetActive(_status2, two);
            UiKit.SetActive(_soloNote, !two);
            if (!two && _remoteSlot > 0) _remoteSlot = 0;
            if (!two) _dotOn[1] = false;
            ApplyStartState();
            RefreshChecks();
            RefreshStatusText();
            RefreshCursorPositions();
            RefreshDots();
        }

        /// <summary>返回键：交给 BootFlow 决定（回准备页），本类只抛事件、不自己隐藏。</summary>
        public void RequestBack()
        {
            Debug.Log("[Select] 返回键：选角 → 准备（已选保留：P1=" + PickedLabel(0) + " / P2=" + PickedLabel(1) + "）");
            if (BackRequested != null) BackRequested();
        }

#if UNITY_EDITOR
        /// <summary>主页生命周期自测专用；产品流程不得替玩家确认。</summary>
        public void AutoPickAll()
        {
            if (!_built) return;
            PoseSettings settings = PoseSettingsStore.Current;
            for (int p = 0; p < _playerCount; p++)
            {
                int cell = SkinCatalog.IndexOf(p == 0 ? settings.SkinId : settings.EffectiveSkin2P);
                Confirm(p, cell, "AI 代玩", false, persist: false);
            }
        }
#endif

        // ------------------------------------------------------------------
        // 每帧
        // ------------------------------------------------------------------

        /// <summary>每帧：姿态光标 → 遥控器兜底 → 自动开局 → 重画（只在值变化时改控件）。</summary>
        public void Tick(float realDt, PoseDebug[] poses)
        {
            if (!_visible || !_built) return;
            if (realDt < 0f) realDt = 0f;

            TickFlash(realDt);
            TickPose(realDt, poses);
            TickHandTracking(realDt);
            TickRemote();
            RefreshEquippedPortraits();
            TickAutoStart(realDt);
            TickDevRig(realDt);
            TickHandLog(realDt);
            RefreshStartState();

            _logSec += realDt;
            if (_logSec >= 1f)
            {
                _logSec = 0f;
                LogState();
            }
        }

        /// <summary>
        /// 两位玩家的手腕 → **自由光标** → 命中格（高亮框）+ 握拳 → 确定。
        /// 一帧顺序（每位玩家）：读手腕 → 记录原始坐标（DPAD 抢回要当锚点）→ 吸附光标照旧跑（诊断 / 兜底）
        ///   → 输入仲裁（DPAD 刚动过就先藏着光标）→ 自由光标 0.05s 轻平滑 → 映射进网格矩形 → 命中格
        ///   → 缝隙则保持上一格 → 握拳。
        /// </summary>
        private void TickPose(float realDt, PoseDebug[] poses)
        {
            if (poses == null) return;
#if UNITY_EDITOR
            // 截图夹具 wrist=0：冻结手腕输入，让夹具指定的格子留在画面上（否则合成骨架每帧把光标带走）。
            if (_devRigFreezePose) return;
#endif
            int count = Mathf.Min(RequiredPicks, poses.Length);
            for (int p = 0; p < count; p++)
            {
                // 记下 SDK 的人体 id：选角期间按它打开「右手手部追踪」（见 TickHandTracking）
                _personId[p] = poses[p].PersonId;
                if (poses[p].PersonId >= 0 && _handTrackIds[p] != poses[p].PersonId)
                {
                    _handTrackIds[p] = poses[p].PersonId;
                    _handTrackDirty = true;
                }

                PoseHandPoint hand = PoseHandProbe.Read(poses[p], _handXs[p], _handYs[p]);
                _sdkFistNow[p] = hand.SdkFist;
                if (hand.WristValid)
                {
                    _wristX[p] = hand.WristX;
                    _wristY[p] = hand.WristY;
                }

                // 没有手腕数据 / 已经确定：吸附光标保持不动，自由光标隐藏（"无体感输入时隐藏"）
                bool choosing = _picked[p] < 0;
                if (!hand.WristValid || !choosing)
                {
                    _poseArmSec[p] = 0f;
                    _grid[p].Hold();
                    _dotOn[p] = false;
                    _range[p].Hold(realDt);   // 丢手计时：> 0.6s 量程回默认并重新等挥手
                    // 没有手腕也推进握拳状态：按「两路都没数据」清 hold / 倒计时保护期，
                    // 否则丢手期间旧 hold 会冻住，手一回来就「秒确认」。
                    if (choosing) _fist[p].Step(false, false, float.NaN, float.NaN, realDt);
                    _rawWristX[p] = float.NaN;
                    _rawWristY[p] = float.NaN;
                    _wristVis[p] = float.NaN;
                    _sdkRawX[p] = float.NaN;
                    _sdkRawY[p] = float.NaN;
                    _sdkHandModel[p] = false;
                    _sdkFistNow[p] = false;
                    // 无手腕：光标隐藏、等数据；已确定：高亮框锁在那一格、不再吃握拳
                    continue;
                }

                // 吸附光标继续跑（DPAD 兜底 / 1Hz 诊断读它）；它**不再**决定高亮格
                _grid[p].Update(hand.WristX, hand.WristY, realDt);

                // 输入仲裁：DPAD 刚动过 → 手腕必须**连续移动**满 0.5s 才抢回
                if (_inputMode[p] == InputDpad)
                {
                    float dx = hand.WristX - _dpadAnchorX[p];
                    float dy = hand.WristY - _dpadAnchorY[p];
                    bool moving = (dx * dx + dy * dy) > PoseResumeMoveN * PoseResumeMoveN;
                    _poseArmSec[p] = moving ? _poseArmSec[p] + realDt : 0f;
                    if (_poseArmSec[p] < InputArbitrationSec)
                    {
                        _dotOn[p] = false;
                        continue;
                    }
                    _inputMode[p] = InputPose;
                    _poseArmSec[p] = 0f;
                    Debug.Log("[Select] 输入仲裁：P" + (p + 1) + " 体感抢回（DPAD 之后连续移动 "
                        + F2(InputArbitrationSec) + "s）→ 光标出现 · 高亮框改由手腕驱动");
                }

                // 手腕原始值 → 0..1（SDK 万一给像素 / 0..1000 也吃得下）→ 量程 → 网格归一化坐标
                float rawX, rawY;
                PoseHandMath.NormalizeWrist(hand.WristX, hand.WristY, poses[p].FrameWidth, poses[p].FrameHeight,
                    out rawX, out rawY);
                float vis = poses[p].VisWrist;
                _rawWristX[p] = rawX;
                _rawWristY[p] = rawY;
                _wristVis[p] = vis;
                ReadSdkRaw(p, poses[p]);

                float gx, gy;
                if (UseAdaptiveRange)
                {
                    _range[p].Step(rawX, rawY, realDt, vis, out gx, out gy);
                }
                else
                {
                    // 诊断轮：保持原映射（未修映射），量程代码不参与
                    gx = PoseHandMath.Clamp01(rawX);
                    gy = PoseHandMath.Clamp01(rawY);
                }
                TrackCoverage(p, rawX, rawY, gx, gy);

                _free[p].Update(gx, gy, realDt);
                TickFreeCursor(p, realDt);

                // 已确定的人不再吃握拳（避免松手 / 再握一次把已选改掉）
                // 双判据取或（SDK Fist || ratio < 0.82），两路都带手腕可见度门槛；0.45s 保持 + 单次确认
                if (_fist[p].Step(hand.Tracked, hand.SdkFist, hand.Ratio, poses[p].VisWrist, realDt))
                {
                    Confirm(p, _cursorCell[p], "握拳", true);
                }
            }
            RefreshDots();
        }

        /// <summary>
        /// 手部追踪开关（真机数据源修复）：把选角屏里见到的 personId 作为「右手手部白名单」下发给 SDK。
        /// 为什么必须这么做：SDK 的 `SetTrackHandsAndFace` 只会由框架在存在 ITrackingTargetProvider 时调用，
        /// 本工程没有该 provider → native 从不输出 21 点手部数据 → ratio 恒 NaN、`HandStateType.Fist` 恒 false。
        /// 只在选角屏打开（离开由 <see cref="DisableHandTracking"/> 关掉），不影响局内性能。
        /// </summary>
        private void TickHandTracking(float realDt)
        {
            if (!_handTrackDirty)
            {
                if (_handTrackRc == 0) return;
                _handTrackRetrySec -= realDt;
                if (_handTrackRetrySec > 0f) return;
                _handTrackDirty = true;
            }
            TrySetHandTracking();
        }

        /// <summary>把当前两位玩家的 personId 去重后发给 native（右手白名单）。失败 1s 后重试。</summary>
        private void TrySetHandTracking()
        {
            _handTrackDirty = false;
            int count = 0;
            int[] ids = new int[2];
            for (int p = 0; p < 2; p++)
            {
                int id = _handTrackIds[p];
                if (id < 0) continue;
                bool duplicate = false;
                for (int i = 0; i < count; i++) if (ids[i] == id) duplicate = true;
                if (!duplicate) ids[count++] = id;
            }
            if (count == 0)
            {
                // 还没有可用 personId：先记为「无需重试」，等 TickPose 拿到 id 再置 dirty。
                _handTrackRc = 0;
                return;
            }

            int[] right = new int[count];
            for (int i = 0; i < count; i++) right[i] = ids[i];

            try
            {
                YouDooSDK.Native.AndroidServerInfo host = YouDooSDK.Native.AndroidServerInfo.Instance;
                if (host == null)
                {
                    _handTrackRc = -1;
                    _handTrackRetrySec = 1f;
                    return;
                }
                int rc = host.SetTrackHandsAndFace(null, right, null);
                _handTrackRc = rc;
                if (rc == 0)
                {
                    _handTrackOn = true;
                    _handTrackRetrySec = 0f;
                    Debug.Log("[Select] 手部追踪开（选角屏）：rightPid=[" + JoinInts(right) + "] rc=0");
                }
                else
                {
                    _handTrackRetrySec = 1f;
                    Debug.LogWarning("[Select] 手部追踪开失败：rightPid=[" + JoinInts(right) + "] rc=" + rc + "，1s 后重试");
                }
            }
            catch (Exception e)
            {
                _handTrackRc = -1;
                _handTrackRetrySec = 1f;
                Debug.LogWarning("[Select] 手部追踪开异常：" + e.GetType().Name + ": " + e.Message + "，1s 后重试");
            }
        }

        /// <summary>离开选角屏：关掉手部 / 人脸白名单，局内不为手模型付性能代价。</summary>
        private void DisableHandTracking()
        {
            _handTrackDirty = false;
            _handTrackRetrySec = 0f;
            _handTrackIds[0] = -1;
            _handTrackIds[1] = -1;
            if (!_handTrackOn)
            {
                _handTrackRc = -1;
                return;
            }
            _handTrackOn = false;
            _handTrackRc = -1;
            try
            {
                YouDooSDK.Native.AndroidServerInfo host = YouDooSDK.Native.AndroidServerInfo.Instance;
                if (host == null) return;
                int rc = host.SetTrackHandsAndFace(null, null, null);
                Debug.Log("[Select] 手部追踪关（离开选角屏）rc=" + rc);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Select] 手部追踪关异常：" + e.GetType().Name + ": " + e.Message);
            }
        }

        private static string JoinInts(int[] values)
        {
            string s = string.Empty;
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0) s += ",";
                s += values[i].ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            return s;
        }

        /// <summary>
        /// 确认闪光的倒计时（<see cref="UiArt.ConfirmFlashSec"/> 0.15s）：光标闪绿 + 目标格亮绿边。
        /// 闪完 → 光标恢复原色并隐藏（已确定不再显示自由光标）、格子绿边淡出消失。
        /// 遥控器 OK 不走这里（只勾选、不闪，保持原来的即时确认手感）。
        /// </summary>
        private void TickFlash(float realDt)
        {
            bool cursorChanged = false;
            for (int p = 0; p < 2; p++)
            {
                if (_flashSec[p] <= 0f) continue;
                _flashSec[p] -= realDt;
                if (_flashSec[p] <= 0f)
                {
                    _flashSec[p] = 0f;
                    cursorChanged = true;
                }
            }

            bool cellOn = false;
            for (int i = 0; i < _cellFlashSec.Length; i++)
            {
                if (_cellFlashSec[i] <= 0f) continue;
                _cellFlashSec[i] -= realDt;
                if (_cellFlashSec[i] < 0f) _cellFlashSec[i] = 0f;
                cellOn = true;
            }
            if (cellOn) ApplyCellFlash();
            if (cursorChanged) RefreshDots();
        }

        /// <summary>把每格「确认绿边」的显隐 / 淡出透明度刷到控件上（只在闪烁期间调）。</summary>
        private void ApplyCellFlash()
        {
            if (!_built) return;
            for (int i = 0; i < _cells.Length; i++)
            {
                float t = _cellFlashSec[i];
                bool on = t > 0f;
                UiKit.SetActive(_cells[i].FlashRoot, on);
                if (!on) continue;
                float k = t / UiArt.ConfirmFlashSec;
                if (k < 0f) k = 0f;
                else if (k > 1f) k = 1f;
                Color c = UiArt.ConfirmFlashColor;
                c.a = 0.35f + 0.65f * k;   // 1 → 0.35 淡出
                for (int e = 0; e < _cells[i].FlashEdges.Length; e++) _cells[i].FlashEdges[e].color = c;
            }
        }

        /// <summary>
        /// 自由光标 → 网格矩形内的屏幕点 → 高亮框。
        /// 光标中心落在某格内才换格（沿用现有的 216 外框，只换位置）；落在**缝隙**里保持上一次有效的格
        /// —— 否则玩家在格线上来回晃时高亮框会一帧亮一帧灭。
        /// </summary>
        private void TickFreeCursor(int p, float realDt)
        {
            PoseHandMath.FreeCursorPoint(_free[p].X, _free[p].Y, GridX, GridY, GridWidth, GridHeight,
                FreeCursorInset, out _dotX[p], out _dotY[p]);
            _dotOn[p] = true;

            int cell = PoseHandMath.CellAtPoint(_dotX[p], _dotY[p], GridX, GridY, CellSize, CellGap);
            if (cell >= 0)
            {
                _gapLogSec = 0f;
                if (cell == _cursorCell[p]) return;
                _cursorCell[p] = cell;
                RefreshCursorPositions();
                Debug.Log("[Select] 自由光标 P" + (p + 1) + " 命中 " + (cell + 1) + " 号格（屏幕点 "
                    + F2(_dotX[p]) + "," + F2(_dotY[p]) + " ← 归一化 " + F2(_free[p].X) + "," + F2(_free[p].Y)
                    + "）→ 高亮框跟上");
                return;
            }

            // 缝隙：高亮框贴住上一格，日志 1s 一行（夹在格线上时别把 logcat 刷满）
            _gapLogSec += realDt;
            if (_gapLogSec < 1f) return;
            _gapLogSec = 0f;
            Debug.Log("[Select] 自由光标 P" + (p + 1) + " 落在缝隙（屏幕点 " + F2(_dotX[p]) + "," + F2(_dotY[p])
                + "）→ 高亮框保持 " + (_cursorCell[p] + 1) + " 号格（不闪烁）");
        }

        // ------------------------------------------------------------------
        // 诊断：[HandCursor] 1Hz 现场读数（默认开启；PlayerPrefs poseSnakeHandLog=0 关）
        //   一行里给全：t=进选角后的秒数 / raw0=SDK 原值 / raw=归一化后 / vis / hand / src /
        //   mapped=映射后的屏幕点 / cell=命中格 / 5s=最近 5 秒原始手腕的 min~max（x 一段、y 一段）。
        //   拿到真机实测量程后：UseAdaptiveRange 改 true（或用实测常量替换 PoseHandRange 默认值）。
        // ------------------------------------------------------------------

        /// <summary>推进 1Hz 日志：先把这一秒的 min/max 收进 5 秒环形缓冲，再打一行。</summary>
        private void TickHandLog(float realDt)
        {
            _selSec += realDt;
            if (!_handLogOn) return;

            _handLogSec += realDt;
            if (_handLogSec < 1f) return;
            _handLogSec = 0f;

            for (int p = 0; p < _playerCount; p++)
            {
                FlushSecondWindow(p);
                LogHandCursor(p);
            }
            // 开关随时可改（PlayerPrefs 里写 0 下一轮就关）
            _handLogOn = PlayerPrefs.GetInt(HandLogPref, 1) != 0;
        }

        /// <summary>把这一秒的 min/max 写进 5 秒环形缓冲（两人各 5 格），然后清空这一秒。</summary>
        private void FlushSecondWindow(int p)
        {
            if (!float.IsNaN(_secMinX[p]))
            {
                int slot = _ringHead[p];
                _ringMinX[p, slot] = _secMinX[p];
                _ringMaxX[p, slot] = _secMaxX[p];
                _ringMinY[p, slot] = _secMinY[p];
                _ringMaxY[p, slot] = _secMaxY[p];
                _ringHead[p] = (slot + 1) % 5;
                if (_ringFill[p] < 5) _ringFill[p]++;
            }
            _secMinX[p] = float.NaN;
            _secMaxX[p] = float.NaN;
            _secMinY[p] = float.NaN;
            _secMaxY[p] = float.NaN;
        }

        /// <summary>最近 5 秒（环形缓冲里已填的窗口）的 min/max；没样本返回 false。</summary>
        private bool Window5(int p, out float minX, out float maxX, out float minY, out float maxY)
        {
            minX = float.NaN;
            maxX = float.NaN;
            minY = float.NaN;
            maxY = float.NaN;
            int n = _ringFill[p];
            for (int i = 0; i < n; i++)
            {
                float a = _ringMinX[p, i];
                float b = _ringMaxX[p, i];
                float c = _ringMinY[p, i];
                float d = _ringMaxY[p, i];
                minX = float.IsNaN(minX) ? a : Mathf.Min(minX, a);
                maxX = float.IsNaN(maxX) ? b : Mathf.Max(maxX, b);
                minY = float.IsNaN(minY) ? c : Mathf.Min(minY, c);
                maxY = float.IsNaN(maxY) ? d : Mathf.Max(maxY, d);
            }
            return n > 0;
        }

        /// <summary>
        /// 一行现场读数。例：
        /// <c>[HandCursor] t=12.3 P1 raw0=(269.0,293.0) raw=(0.412,0.530) vis=0.87 hand=Right src=body → mapped=(912,540) cell=06 | 5s x=0.31~0.58 y=0.22~0.49</c>
        /// raw0 = SDK 侧原值（hand 模型 = 0..1；退化到 18 关节时 = 镜像后像素），raw = 归一化后（我们真正用的值）。
        /// </summary>
        private void LogHandCursor(int p)
        {
            bool has = !float.IsNaN(_rawWristX[p]);
            string raw0 = float.IsNaN(_sdkRawX[p]) ? "-" : (F3(_sdkRawX[p]) + "," + F3(_sdkRawY[p]));
            string raw = has ? (F3(_rawWristX[p]) + "," + F3(_rawWristY[p])) : "-";
            string vis = float.IsNaN(_wristVis[p]) ? "-" : F2(_wristVis[p]);
            string mapped = float.IsNaN(_dotX[p]) ? "-" : (F2(_dotX[p]) + "," + F2(_dotY[p]));
            string cell = (_dotOn[p] && has) ? (_cursorCell[p] + 1).ToString("00") : "--";
            float minX, maxX, minY, maxY;
            bool win = Window5(p, out minX, out maxX, out minY, out maxY);
            string win5 = win
                ? ("x=" + F3(minX) + "~" + F3(maxX) + " y=" + F3(minY) + "~" + F3(maxY))
                : "x=- y=-";
            Debug.Log("[HandCursor] t=" + F1(_selSec) + " P" + (p + 1)
                + " raw0=(" + raw0 + ") raw=(" + raw + ")"
                + " vis=" + vis + " hand=Right src=" + (_sdkHandModel[p] ? "hand" : "body")
                + " pid=" + _personId[p] + " sdk=" + (_sdkFistNow[p] ? "1" : "0")
                + " → mapped=(" + mapped + ") cell=" + cell
                + " fist=" + (_fist[p].Raw ? "1" : "0")
                + " ratio=" + F2(_fist[p].Ratio)
                + " hold=" + F2(_fist[p].HoldSec) + "/" + F2(PoseHandMath.HoldSec)
                + " confirmed=" + (_fist[p].Confirmed ? "1" : "0")
                + " | 5s " + win5);
        }

        /// <summary>累计这一秒的原始手腕 min/max（诊断关着时零开销）。</summary>
        private void TrackCoverage(int p, float rawX, float rawY, float mappedX, float mappedY)
        {
            if (!_handLogOn) return;
            if (float.IsNaN(rawX) || float.IsNaN(rawY)) return;
            _secMinX[p] = float.IsNaN(_secMinX[p]) ? rawX : Mathf.Min(_secMinX[p], rawX);
            _secMaxX[p] = float.IsNaN(_secMaxX[p]) ? rawX : Mathf.Max(_secMaxX[p], rawX);
            _secMinY[p] = float.IsNaN(_secMinY[p]) ? rawY : Mathf.Min(_secMinY[p], rawY);
            _secMaxY[p] = float.IsNaN(_secMaxY[p]) ? rawY : Mathf.Max(_secMaxY[p], rawY);
        }

        /// <summary>SDK 侧真正的原始值：21 点手模型（0..1）优先，否则 18 关节右手腕的镜像后像素。</summary>
        private void ReadSdkRaw(int p, PoseDebug pose)
        {
            Vector2[] hand = pose.RightHand;
            if (pose.RightHandTracked && hand != null && hand.Length >= 1)
            {
                Vector2 w = hand[0];
                _sdkRawX[p] = w.x;
                _sdkRawY[p] = w.y;
                _sdkHandModel[p] = true;
                if (!float.IsNaN(w.x) && !float.IsNaN(w.y)) return;
            }
            _sdkHandModel[p] = false;
            Vector2[] lm = pose.Landmarks;
            if (lm != null && lm.Length > 10)
            {
                _sdkRawX[p] = lm[10].x;
                _sdkRawY[p] = lm[10].y;
            }
            else
            {
                _sdkRawX[p] = float.NaN;
                _sdkRawY[p] = float.NaN;
            }
        }

        /// <summary>
        /// 一行「量程」（进选角屏时打一次）：打**实际生效的初值**（每轴独立）。
        /// 例：<c>[HandCursor] P1 量程 x=0.320~1.000 y=0.100~0.650（自适应） mode=adaptive</c>
        /// </summary>
        private void LogRangeInitial()
        {
            if (!_handLogOn) return;
            for (int p = 0; p < _playerCount; p++)
            {
                PoseHandRange r = _range[p];
                Debug.Log("[HandCursor] P" + (p + 1) + " 量程 x=" + F3(r.MinX) + "~" + F3(r.MaxX)
                    + " y=" + F3(r.MinY) + "~" + F3(r.MaxY) + "（自适应）"
                    + " mode=" + (UseAdaptiveRange ? "adaptive" : "identity"));
            }
        }

        /// <summary>
        /// 遥控器兜底：DPAD 的焦点就是「当前遥控玩家」的光标（UiNav 已经按网格把焦点挪好），
        /// 这里只做「焦点 → 光标」的同步；OK 由格子上的 Button.onClick 落地。
        /// DPAD 一动就把该玩家的**自由光标藏起来**，并进入 0.5s 仲裁（手腕要连续移动 0.5s 才抢回）。
        /// </summary>
        private void TickRemote()
        {
            if (_nav == null || _nav.ActiveScreen != UiScreenId.Select) return;
            string key = _nav.FocusedKey;
            if (string.IsNullOrEmpty(key)) return;

            // 第一帧只「记住」当前焦点（UiNav.Activate 会把焦点放到默认的 0 号格）：
            // 不当成玩家按了 DPAD，否则从准备页返回时会把保留的光标位置冲掉。
            if (!_navSynced)
            {
                _navSynced = true;
                _lastNavKey = key;
                return;
            }
            if (key == _lastNavKey) return;
            _lastNavKey = key;

            int index = KeyToCell(key);
            if (index < 0) return;
            int slot = _remoteSlot;
            if (_picked[slot] >= 0) return;

            // 仲裁先落地：哪怕 DPAD 只是顶在边界上（格子没变），光标也必须立刻隐藏
            EnterDpadMode(slot);

            if (_cursorCell[slot] == index) return;
            _cursorCell[slot] = index;
            _grid[slot].SetCell(index);   // 遥控器移动 = 光标直接落格（不再走手腕平滑）
            Debug.Log("[Select] 自由光标 P" + (slot + 1) + " 隐藏 · 高亮框由 DPAD 走到 " + (index + 1) + " 号格");
            RefreshCursorPositions();
            RefreshDots();
        }

        /// <summary>输入仲裁：把某位玩家切到「遥控器」源（光标隐藏、锚点 = 当前手腕位置）。</summary>
        private void EnterDpadMode(int slot)
        {
            bool wasOn = _dotOn[slot];
            _inputMode[slot] = InputDpad;
            _poseArmSec[slot] = 0f;
            _dpadAnchorX[slot] = _wristX[slot];
            _dpadAnchorY[slot] = _wristY[slot];
            _dotOn[slot] = false;
            if (!wasOn) return;
            RefreshDots();
            Debug.Log("[Select] 输入仲裁：P" + (slot + 1) + " DPAD 移动 → 自由光标隐藏 · 高亮框由 DPAD 驱动"
                + "（体感需连续移动 " + F2(InputArbitrationSec) + "s 才抢回）");
        }

        /// <summary>两位都确定后：点亮开始按钮；自动开局倒计时（按 OK 立刻走）。</summary>
        private void TickAutoStart(float realDt)
        {
#if UNITY_EDITOR
            if (_devRigHoldAutoStart) return;   // 截图夹具接管（冻结在「可用」态）
#endif
            if (!_startEnabled || _started) return;
            if (_autoStartSec < 0f) _autoStartSec = 0f;
            _autoStartSec += realDt;
            if (_autoStartSec < AutoStartDelaySec) return;
            Debug.Log("[Select] 所需席位均已确定，停留 " + AutoStartDelaySec + "s 后自动开局（按 OK 可提前）");
            RaiseStart();
        }

        private void RefreshStartState()
        {
            bool all = AllPickedInternal();
            if (all != _startEnabled)
            {
                _startEnabled = all;
                ApplyStartState();
            }
            if (_startEnabled && !_started) _autoStartSec = _autoStartSec < 0f ? 0f : _autoStartSec;
        }

        /// <summary>
        /// 禁用态的压暗色（2026-11-30）：统一按钮皮之后**形状不再用来表达禁用**（所有按钮同一枚胶囊），
        /// 所以「还没满足条件」只靠这层整体压暗 + 灰字表达；形状 / 圆角 / 光带位置与启用态逐像素相同。
        /// </summary>
        private static readonly Color StartDisabledTint = new Color(0.62f, 0.66f, 0.72f, 0.85f);

        /// <summary>重画开始按钮（spine / 文案 / interactable / 状态行）与状态区。</summary>
        private void ApplyStartState()
        {
            if (!_built) return;
            bool all = AllPickedInternal();
            // 统一按钮皮：启用 / 禁用是**同一张图**，只用 color 压暗（换 sprite 会让禁用态变成另一种形状）
            if (_startImage.sprite != UiSprites.BtnPrimary)
            {
                _startImage.sprite = UiSprites.BtnPrimary;
                _startImage.type = Image.Type.Sliced;
            }
            _startImage.color = all ? Color.white : StartDisabledTint;
            _startButton.interactable = all;
            _startLabel.color = all ? UiArt.ButtonInk : new Color(0.76f, 0.80f, 0.86f, 0.75f);
            RefreshStartText();
        }

        // ------------------------------------------------------------------
        // 确定 / 开始 / 遥控玩家
        // ------------------------------------------------------------------

        /// <summary>
        /// 遥控器 OK 落在某个格子上 = 给「当前遥控玩家」确定**光标所在那一格**。
        /// 为什么读光标而不是 clicked cell：光标可能刚被手腕挪过（遥控器焦点还停在旧格），
        /// 两个输入源必须都认「屏幕上那个光标」，否则会出现"看着 5 号格却确定到 1 号格"。
        /// </summary>
        private void OnCellClicked(int cell)
        {
            int slot = _remoteSlot;
            if (_picked[slot] >= 0)
            {
                // 当前遥控玩家已经确定了：OK 落到别的格子上没有意义，提示一下（否则像卡住）
                _startState.text = UiTexts.SeatLabel(slot) + " 已确定（返回键可回准备）";
                return;
            }
            _cursorCell[slot] = cell;
            _grid[slot].SetCell(cell);
            EnterDpadMode(slot);          // OK 也是遥控器输入：该玩家的自由光标先藏起来
            RefreshCursorPositions();
            Confirm(slot, _cursorCell[slot], "遥控器 OK", false);
        }

        private static string CellSkinId(int cell) { return SkinCatalog.IdAt(cell); }
        private static string CellName(int cell) { return SkinCatalog.NameAt(cell); }
        private static string SkinLogText(string id) { return SkinCatalog.NameOf(id) + "(" + id + ")"; }

        private void WriteSkinSetting(int player, int cell)
        {
            string skinId = CellSkinId(cell);
            PoseSettings p = PoseSettingsStore.Current;
            if (player == 0) p.SkinId = skinId;
            else p.SkinId2P = skinId;
            PoseSettingsStore.Current = p;   // 内存立刻生效：本局 world.Start → Reset → AssignSkins 读的就是它
            PoseSettingsStore.Save();        // 写盘：重启 App 后仍是这次选的

            Debug.Log("[Select] 皮肤写盘 " + SkinWriteLog());
        }

        /// <summary>
        /// 写盘日志两段读数：P1 取内存里刚写的值；P2 = 已确认的格/ 未确认（沿用上次）/ 单人。
        /// 未确认时用「沿用上次：…」而不是编一个格，避免日志谎报玩家没选过的皮肤。
        /// </summary>
        private string SkinWriteLog()
        {
            PoseSettings now = PoseSettingsStore.Current;
            string line = "P1=" + SkinLogText(now.SkinId);
            if (_playerCount < 2) return line + " · P2=（单人）";
            if (_picked[1] >= 0) return line + " · P2=" + SkinLogText(CellSkinId(_picked[1]));
            if (string.IsNullOrEmpty(now.SkinId2P)) return line + " · P2=未确认（跟随 1P）";
            string skin2 = now.SkinId2P;
            return line + " · P2=未确认（沿用上次：" + SkinLogText(skin2) + "）";
        }

        /// <summary>
        /// 确定一格（手腕握拳 / 遥控器 OK 共用）。已确定的玩家不再响应。
        /// <paramref name="poseFist"/> = 这一次是握拳确认：额外打一行 `[Select] 握拳确认 …（hold=…s ratio=…）`
        /// 并触发「光标绿闪 + 目标格绿边」0.15s；遥控器 OK 传 false（即时确认、不加闪光）。
        /// 另外**确认即写角色皮肤**（<see cref="WriteSkinSetting"/>）：只改 UI 不改设置的话，进局后主角皮肤不会变。
        /// </summary>
        private void Confirm(int player, int cell, string reason, bool poseFist, bool persist = true)
        {
            if (player < 0 || player >= _playerCount) return;
            if (cell < 0 || cell >= _cells.Length) return;
            if (_picked[player] >= 0 || CellSkinId(cell) == null) return;

            if (poseFist)
            {
                float hold = _fist[player].HoldSec;
                float ratio = _fist[player].Ratio;
                _flashSec[player] = UiArt.ConfirmFlashSec;
                _cellFlashSec[cell] = UiArt.ConfirmFlashSec;
                Debug.Log("[Select] 握拳确认 P" + (player + 1) + " → " + (cell + 1).ToString("00")
                    + " 号格（hold=" + F2(hold) + "s ratio=" + F2(ratio) + "）");
            }

            _picked[player] = cell;
            _cursorCell[player] = cell;
            _grid[player].SetCell(cell);
            _dotOn[player] = false;       // 确定完就不再画自由光标（勾选角标 + 0.15s 绿闪是唯一的状态提示）
            Sfx.Play(SfxId.UiClick);
            Debug.Log("[Select] P" + (player + 1) + " 确定：" + (cell + 1) + " 号格「" + CellName(cell)
                + "」（" + reason + " · 列" + (cell % PoseHandMath.GridCols + 1) + " 行" + (cell / PoseHandMath.GridCols + 1) + "）");
            if (persist) WriteSkinSetting(player, cell); // 只保存玩家显式选择，AI 沿用原设置（包括 2P 跟随）。
            RefreshChecks();
            if (poseFist) ApplyCellFlash();
            RefreshStatusText();
            RefreshCursorPositions();
            RefreshDots();
            MoveRemoteToNextUnpicked();

            if (AllPickedInternal())
            {
                _startEnabled = true;
                _autoStartSec = 0f;
                ApplyStartState();
                if (_nav != null) _startButton.Select();   // 遥控器焦点跳到「开始游戏」
                Debug.Log("[Select] 所需席位均已确定 → 开始按钮可用（P1=" + PickedLabel(0) + " · P2=" + PickedLabel(1) + "）");
            }
        }

        private void MoveRemoteToNextUnpicked()
        {
            if (RequiredPicks < 2) return;
            if (_picked[_remoteSlot] < 0) return;
            for (int p = 0; p < _playerCount; p++)
            {
                if (_picked[p] >= 0) continue;
                _remoteSlot = p;
                if (_nav != null) _cells[Mathf.Clamp(_cursorCell[p], 0, CellCount - 1)].Button.Select();
                Debug.Log("[Select] 遥控器交给 P" + (p + 1) + "（DPAD 移动 / OK 确定）");
                return;
            }
        }

        private void OnStartClicked()
        {
            if (!AllPickedInternal()) return;
            RaiseStart();
        }

        private void RaiseStart()
        {
            if (_started) return;
            if (!AllPickedInternal()) return;
            _started = true;
            Debug.Log("[Select] 开局：P1=" + PickedLabel(0) + " · P2=" + PickedLabel(1) + "（" + _playerCount + " 人）");
            if (StartPressed != null) StartPressed();
        }

        private bool AllPickedInternal()
        {
            if (_picked[0] < 0) return false;
            if (RequiredPicks > 1 && _picked[1] < 0) return false;
            return true;
        }

        // ------------------------------------------------------------------
        // 重画
        // ------------------------------------------------------------------

        private void RefreshCursorPositions()
        {
            if (!_built) return;
            for (int p = 0; p < 2; p++)
            {
                if (p >= _playerCount) continue;
                int cell = Mathf.Clamp(_cursorCell[p], 0, CellCount - 1);
                float x = CellX(cell) - CursorOutset;
                float y = CellY(cell) - CursorOutset;
                UiArt.PlaceScreen(_cursors[p].Root, x, y, CursorSize, CursorSize);
                // 角标贴在光标左上角、**纵向居中跨在格线上**（y-14）：左列落在网格左侧留白里（与 geometry 一致），
                // 其它列的角标只压住邻居格顶边 6px，不会盖住头像 / 名字。
                UiArt.PlaceScreen(_cursors[p].TagRoot, x - TagSize.x, y - 14f, TagSize.x, TagSize.y);
                // 叠放：已经确定的玩家光标压在下面，正在选的那一位在上面（双人时都看得到）
                _cursors[p].Root.SetAsLastSibling();
                _cursors[p].TagRoot.SetAsLastSibling();
            }
        }

        /// <summary>
        /// 重画两个自由光标：位置 = 连续映射点（每帧都可能变，所以每帧摆一次 RectTransform），
        /// 显隐 = 该玩家在体感驱动 + 还没确定 + 人数够。
        /// 每次重画都提到 `_dotsRoot` 的最后 —— 保证「光标始终可见（在格子上层）」。
        /// </summary>
        private void RefreshDots()
        {
            if (!_built || _dotsRoot == null) return;
            for (int p = 0; p < 2; p++)
            {
                FreeCursorView v = _dots[p];
                if (v == null) continue;
                bool flashing = _flashSec[p] > 0f;
                // 确定后 _dotOn 已经为 false，但确认闪光还留 0.15s：这 0.15s 里光标仍要画（绿闪）
                bool show = p < _playerCount && _free[p].Has && (_dotOn[p] || flashing);
                UiKit.SetActive(v.Root, show);
                if (!show) continue;
                UiArt.PlaceScreenCenter(v.Root, _dotX[p], _dotY[p], UiArt.FreeCursorGlowSize, UiArt.FreeCursorGlowSize);
                v.Root.SetAsLastSibling();

                // 握拳进度环：体感光标 + 握拳保持中 + 还没确认 → 出现；松手 / DPAD / 确认后立刻消失
                bool ringOn = _dotOn[p] && !flashing && _fist[p].Raw && !_fist[p].Confirmed;
                UiKit.SetActive(v.RingBack, ringOn);
                UiKit.SetActive(v.RingFill, ringOn);
                if (ringOn) v.RingFill.fillAmount = _fist[p].Progress;

                if (flashing)
                {
                    float k = _flashSec[p] / UiArt.ConfirmFlashSec;
                    if (k < 0f) k = 0f;
                    else if (k > 1f) k = 1f;
                    Color f = UiArt.ConfirmFlashColor;
                    v.Glow.color = new Color(f.r, f.g, f.b, 0.45f + 0.35f * k);
                    v.Hand.color = Color.Lerp(Color.white, f, 0.85f);
                }
                else
                {
                    Color tint = p == 0 ? Color1P : Color2P;
                    v.Glow.color = new Color(tint.r, tint.g, tint.b, UiArt.FreeCursorGlowAlpha);
                    v.Hand.color = Color.white;
                }
            }
        }

        private void RefreshChecks()
        {
            if (!_built) return;
            for (int i = 0; i < _cells.Length; i++)
            {
                bool on1 = _picked[0] == i;
                bool on2 = _playerCount > 1 && _picked[1] == i;
                bool on = on1 || on2;
                UiKit.SetActive(_cells[i].CheckRoot, on);
                if (!on) continue;
                Color tint = on1 && on2 ? Color1P : (on1 ? Color1P : Color2P);
                _cells[i].CheckBg.color = tint;
                _cells[i].CheckRoot.SetAsLastSibling();   // 角标要压在格底 / 头像上
            }
        }

        private void RefreshStatusText()
        {
            if (!_built) return;
            SetText(_status1, _picked[0] >= 0 ? UiTexts.SelectPicked(1, CellName(_picked[0])) : UiTexts.SelectChoosing(1));
            if (_playerCount > 1)
            {
                SetText(_status2, _p2Optional ? UiTexts.SeatLabel(1) + " 由 AI 接管"
                    : (_picked[1] >= 0 ? UiTexts.SelectPicked(2, CellName(_picked[1])) : UiTexts.SelectChoosing(2)));
            }
            RefreshStartText();
        }

        private void RefreshStartText()
        {
            string status = UiTexts.SelectStartState(RequiredPicks, _picked[0] >= 0, _picked[1] >= 0);
            SetText(_startState, (_aiPlayLabel ? "AI 代玩 · " : string.Empty) + status);
        }

        private static void SetText(Text t, string text)
        {
            if (t == null) return;
            if (t.text == text) return;
            t.text = text;
        }

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        private static float CellX(int index)
        {
            return GridX + (index % PoseHandMath.GridCols) * (CellSize + CellGap);
        }

        private static float CellY(int index)
        {
            return GridY + (index / PoseHandMath.GridCols) * (CellSize + CellGap);
        }

        private static int KeyToCell(string key)
        {
            if (string.IsNullOrEmpty(key)) return -1;
            for (int i = 0; i < UiNavSpec.SelectCellKeys.Length; i++)
            {
                if (UiNavSpec.SelectCellKeys[i] == key) return i;
            }
            return -1;
        }

        /// <summary>日志里的已选读数（"未选" / "05 躺平蛇"）。</summary>
        private string PickedLabel(int player)
        {
            int p = _picked[player];
            if (p < 0) return "未选";
            return (p + 1).ToString("00") + " " + CellName(p);
        }

        /// <summary>1Hz 一行现场读数（自由光标点位 / 命中格 / 输入源 / 握拳比例 / 已确定），供真机 logcat 对照。</summary>
        private void LogState()
        {
            if (_picked[0] >= 0 && _picked[1] >= 0) return;
            string line = "[Select] cur=P1:" + (_cursorCell[0] + 1);
            line += " dot=(" + F2(_dotX[0]) + "," + F2(_dotY[0]) + ")";
            line += " src=" + (_inputMode[0] == InputPose ? "pose" : "dpad");
            line += " smooth=(" + F2(_grid[0].SmoothX) + "," + F2(_grid[0].SmoothY) + ")";
            if (_playerCount > 1)
            {
                line += " P2:" + (_cursorCell[1] + 1) + " dot2=(" + F2(_dotX[1]) + "," + F2(_dotY[1]) + ")"
                    + " src2=" + (_inputMode[1] == InputPose ? "pose" : "dpad");
            }
            line += " fist1=" + F2(_fist[0].Ratio) + "/" + (_fist[0].Raw ? "1" : "0")
                + " pick=" + (_picked[0] >= 0 ? "1" : "0") + (_picked[1] >= 0 ? "1" : "0");
            Debug.Log(line);
        }

        private static string F2(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return "-";
            return v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>三位小数（量程 / 原始归一化坐标用：两位小数看不出 0.42 与 0.44 的差别）。</summary>
        private static string F3(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return "-";
            return v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>一位小数（t= 秒数）。</summary>
        private static string F1(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return "-";
            return v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------
        // 编辑器截图夹具（仅编辑器编译；产品包零成本）
        // ------------------------------------------------------------------

        /// <summary>
        /// 编辑器截图 / 自测夹具：轮询 <c>Temp/dev-select-rig.txt</c>，按里面的 token 直接把选角屏摆到指定状态，
        /// 这样没有真机 / 没有体感设备也能截到「单人 / 双人 / 已确定勾选 / 开始按钮禁用与可用」四张图。
        /// 文件格式（分号或换行分隔，改完下一帧就生效）：
        /// <code>
        /// mode=2; p1=3; p2=5; c1=1; c2=0; w1x=0.62; w1y=0.30; w2x=0.18; w2y=0.72
        /// </code>
        /// mode = 1/2 人数；p1 / p2 = 高亮框所在格 0..5；c1 / c2 = 1 表示该玩家已确定；
        /// w1x / w1y（P1）、w2x / w2y（P2）= 手腕归一化坐标 0..1 —— 直接走运行时同一条
        /// 「归一化 → 网格矩形 → 命中格」映射，用来拍自由光标 / 缝隙保持的截图。
        /// reset=1 清空已选。整段 #if UNITY_EDITOR，打包后不存在（与 Temp/dev-raise.on 同一个套路）。
        /// </summary>
        private void TickDevRig(float realDt)
        {
#if UNITY_EDITOR
            _devRigSec += realDt;
            if (_devRigSec < 0.25f) return;
            _devRigSec = 0f;
            string path = "Temp/dev-select-rig.txt";
            string text;
            try
            {
                if (!System.IO.File.Exists(path)) return;
                text = System.IO.File.ReadAllText(path);
            }
            catch (Exception)
            {
                return;
            }
            if (text == _lastDevRigText) return;
            _lastDevRigText = text;
            try
            {
                ApplyDevRig(text);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Select] 截图夹具解析失败：" + e.GetType().Name + ": " + e.Message);
            }
#endif
        }

#if UNITY_EDITOR
        private void ApplyDevRig(string text)
        {
            string[] tokens = text.Replace("\r", ";").Replace("\n", ";").Split(';');
            int mode = _playerCount;
            int p1 = -1, p2 = -1, c1 = -1, c2 = -1, wrist = -1, start = -1;
            float w1x = float.NaN, w1y = float.NaN, w2x = float.NaN, w2y = float.NaN;
            float h1x = float.NaN, h1y = float.NaN, h2x = float.NaN, h2y = float.NaN;
            bool reset = false;
            for (int i = 0; i < tokens.Length; i++)
            {
                string t = tokens[i].Trim();
                if (t.Length == 0) continue;
                int eq = t.IndexOf('=');
                if (eq <= 0) continue;
                string key = t.Substring(0, eq).Trim();
                string val = t.Substring(eq + 1).Trim();
                int n;
                float f;
                if (!int.TryParse(val, out n))
                {
                    // 手腕坐标用小数：w1x=0.62（网格归一化）/ h1x=0.42（SDK 原始归一化）
                    if (!float.TryParse(val, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out f)) continue;
                    if (key == "w1x") w1x = f;
                    else if (key == "w1y") w1y = f;
                    else if (key == "w2x") w2x = f;
                    else if (key == "w2y") w2y = f;
                    else if (key == "h1x") h1x = f;
                    else if (key == "h1y") h1y = f;
                    else if (key == "h2x") h2x = f;
                    else if (key == "h2y") h2y = f;
                    continue;
                }
                if (key == "mode") mode = n;
                else if (key == "p1") p1 = n;
                else if (key == "p2") p2 = n;
                else if (key == "c1") c1 = n;
                else if (key == "c2") c2 = n;
                else if (key == "wrist") wrist = n;
                else if (key == "start") start = n;
                else if (key == "reset") reset = n > 0;
            }
            if (wrist >= 0) _devRigFreezePose = wrist == 0;

            if (reset)
            {
                ResetAll();
                Debug.Log("[Select][Rig] reset");
            }
            _devRigHoldAutoStart = true;    // 夹具接管：两位都确定也停住，截图拍得到「可用」态
            _navSynced = false;
            _lastNavKey = "";
            SetPlayerCount(mode);
            if (p1 >= 0)
            {
                _cursorCell[0] = Mathf.Clamp(p1, 0, CellCount - 1);
                _grid[0].SetCell(_cursorCell[0]);
            }
            if (p2 >= 0 && _playerCount > 1)
            {
                _cursorCell[1] = Mathf.Clamp(p2, 0, CellCount - 1);
                _grid[1].SetCell(_cursorCell[1]);
            }
            if (c1 >= 0) _picked[0] = c1 > 0 ? _cursorCell[0] : -1;
            if (c2 >= 0 && _playerCount > 1) _picked[1] = c2 > 0 ? _cursorCell[1] : -1;
            SyncDevRemoteSlot();
            _startEnabled = AllPickedInternal();
            _started = false;
            _autoStartSec = -1f;
            ApplyStartState();
            RefreshCursorPositions();
            RefreshChecks();
            RefreshStatusText();

            // 自由光标：w1x/w1y（P1）/ w2x/w2y（P2）= **网格归一化坐标**（0..1，映射后的连续点，直接落点）。
            // 与真机同一条路径（PoseHandMath.FreeCursorPoint + CellAtPoint）：落在缝隙里**不换格**。
            if (!float.IsNaN(w1x) || !float.IsNaN(w1y)) ApplyDevRigFreeCursor(0, w1x, w1y);
            if (_playerCount > 1 && (!float.IsNaN(w2x) || !float.IsNaN(w2y))) ApplyDevRigFreeCursor(1, w2x, w2y);

            // 原始手腕：h1x/h1y（P1）/ h2x/h2y（P2）= **SDK 口径的原始归一化手腕**，
            // 走「量程 → 网格归一化 → 网格矩形 → 命中格」整条真实链路（含模拟挥手把量程贴到 0.25~0.75）。
            if (!float.IsNaN(h1x) || !float.IsNaN(h1y)) ApplyDevRigRawWrist(0, h1x, h1y);
            if (_playerCount > 1 && (!float.IsNaN(h2x) || !float.IsNaN(h2y))) ApplyDevRigRawWrist(1, h2x, h2y);

            Debug.Log("[Select][Rig] mode=" + _playerCount + " p1=" + (_cursorCell[0] + 1) + "(" + (_picked[0] >= 0 ? "confirmed" : "choosing") + ")"
                + " p2=" + (_cursorCell[1] + 1) + "(" + (_picked[1] >= 0 ? "confirmed" : "choosing") + ")"
                + " start=" + (_startEnabled ? "enabled" : "disabled"));
            if (start > 0 && _startEnabled) RaiseStart();
        }

        /// <summary>
        /// 夹具专用：把某个玩家的自由光标直接摆到归一化手腕坐标上（冻结体感，画面才稳定）。
        /// 走的是运行时同一条映射 + 命中判定：命中格就换格，落在缝隙里就保持上一格并打日志。
        /// </summary>
        private void ApplyDevRigFreeCursor(int player, float nx, float ny)
        {
            if (player < 0 || player >= 2) return;
            if (float.IsNaN(nx)) nx = _free[player].Has ? _free[player].X : 0.5f;
            if (float.IsNaN(ny)) ny = _free[player].Has ? _free[player].Y : 0.5f;
            _devRigFreezePose = true;
            _inputMode[player] = InputPose;
            _poseArmSec[player] = 0f;
            _free[player].SetPoint(nx, ny);
            _dotOn[player] = _picked[player] < 0;
            PoseHandMath.FreeCursorPoint(nx, ny, GridX, GridY, GridWidth, GridHeight, FreeCursorInset,
                out _dotX[player], out _dotY[player]);
            int cell = PoseHandMath.CellAtPoint(_dotX[player], _dotY[player], GridX, GridY, CellSize, CellGap);
            string hit = cell >= 0 ? ("命中 " + (cell + 1) + " 号格") : "落在缝隙 → 保持 " + (_cursorCell[player] + 1) + " 号格";
            if (cell >= 0) _cursorCell[player] = cell;
            Debug.Log("[Select][Rig] free P" + (player + 1) + " wrist=(" + F2(nx) + "," + F2(ny) + ") → 屏幕点 ("
                + F2(_dotX[player]) + "," + F2(_dotY[player]) + ") " + hit);
            RefreshCursorPositions();
            RefreshDots();
            RefreshChecks();
        }

        /// <summary>
        /// 夹具专用：喂**原始手腕**（SDK 口径 0..1），走整条真实链路 ——
        /// 先模拟 2.5s 挥手（0.25~0.75 三角波）让 <see cref="PoseHandRange"/> 按「这次挥手」把量程贴到 0.25~0.75，
        /// 再落点 → 量程映射 → 网格矩形 → 命中格。拍「手的小行程 → 四角格」截图 / 打印映射表用这一条，
        /// 「量程」这段逻辑和真机完全是同一份代码（不是另写一套夹具映射）。
        /// </summary>
        private void ApplyDevRigRawWrist(int player, float rx, float ry)
        {
            if (player < 0 || player >= 2) return;
            if (float.IsNaN(rx)) rx = 0.5f;
            if (float.IsNaN(ry)) ry = 0.5f;

            PoseHandRange range = _range[player];
            range.Reset();
            const float dt = 1f / 30f;
            float mx, my;
            for (int i = 0; i < 75; i++)   // 75 帧 = 2.5s，0.5s 一个单程 → 挥 5 个来回
            {
                float tri = TriWave((i * dt) / 0.5f);
                range.Step(0.25f + 0.5f * tri, 0.25f + 0.5f * (1f - tri), dt, 0.9f, out mx, out my);
            }
            bool used = range.Step(rx, ry, dt, 0.9f, out mx, out my);

            _devRigFreezePose = true;
            _inputMode[player] = InputPose;
            _poseArmSec[player] = 0f;
            _free[player].SetPoint(mx, my);
            _dotOn[player] = _picked[player] < 0;
            PoseHandMath.FreeCursorPoint(mx, my, GridX, GridY, GridWidth, GridHeight, FreeCursorInset,
                out _dotX[player], out _dotY[player]);
            int cell = PoseHandMath.CellAtPoint(_dotX[player], _dotY[player], GridX, GridY, CellSize, CellGap);
            string hit = cell >= 0
                ? ("命中 " + (cell + 1) + " 号格")
                : ("落在缝隙 → 保持 " + (_cursorCell[player] + 1) + " 号格");
            if (cell >= 0) _cursorCell[player] = cell;
            Debug.Log("[Select][Rig] raw P" + (player + 1) + " wrist=(" + F3(rx) + "," + F3(ry) + ") used=" + (used ? 1 : 0)
                + " → 量程=(" + F3(range.MinX) + ".." + F3(range.MaxX) + ", " + F3(range.MinY) + ".." + F3(range.MaxY)
                + ") snaps=" + range.Snaps + " → 网格归一化=(" + F3(mx) + "," + F3(my) + ") → 屏幕点 ("
                + F2(_dotX[player]) + "," + F2(_dotY[player]) + ") " + hit);
            RefreshCursorPositions();
            RefreshDots();
            RefreshChecks();
        }

        /// <summary>三角波 0→1→0：phase 每 +1 走完一个单程（夹具模拟挥手用）。</summary>
        private static float TriWave(float phase)
        {
            float p = phase % 2f;
            if (p < 0f) p += 2f;
            return p > 1f ? 2f - p : p;
        }

        /// <summary>夹具专用：把遥控玩家挪到「还没选」的那一位（两位都选了就停在 1P）。</summary>
        private void SyncDevRemoteSlot()
        {
            _remoteSlot = 0;
            if (_playerCount < 2) return;
            if (_picked[0] >= 0 && _picked[1] < 0) _remoteSlot = 1;
        }
#endif
    }
}

