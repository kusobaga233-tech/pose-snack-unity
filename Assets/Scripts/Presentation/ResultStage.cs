using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using PoseSnake.Config;
using PoseSnake.Core;
using PoseSnake.UI;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 结算比高舞台 —— 逐段对应 pose-snake/js/resultStage.js（563 行）的 C# 版。
    /// 玩法职责（原版注释的同一套约束）：
    ///   1) **不消耗随机数**：星点与摆动全部用确定性正弦生成（星点 sin 散列、蛇身 sin 摆动），
    ///      表现层再开一条随机流会污染 AI 自撞率统计；
    ///   2) **不改世界实例**：结算态世界已冻结，舞台自己造点列（每列一条竖直蛇身），
    ///      只借 Heads / ArenaArt.Keys.Skin / ColorRamp 复用局内造型；
    ///   3) **进度是 0~1 的比例**：窗口 resize 只重算每节像素，不会把已经长好的蛇突然拉长或缩回。
    /// 坐标：与全局一致，世界 y 向上，地平线固定在 y = <see cref="StageBaseY"/>（离战场 40000，镜头不会同时拍到两者）；
    /// "向上生长"就是 +y。原版的屏幕 y 公式这里统一翻成"相机中心 + 世界高度"。
    /// 舞台画在离战场很远的坐标里，靠 <see cref="ArenaCanvas.SetWorldBounds"/> 把剔除包围盒搬到这一帧的视野上，
    /// 否则整张 Mesh 会被视锥剔除（画面只剩相机底色 = 纯黑，这是结算页"世界层完全不画"的根因）。
    /// </summary>
    public sealed class ResultStage
    {
        /// <summary>舞台原点的世界高度（离战场 40000，远超世界 2700 高）。</summary>
        public const float StageBaseY = 40000f;

        /// <summary>
        /// 结算页取景开关（产品口径 = <b>false</b>，与原版 resultStage.js 一致）。
        /// false —— 冠军 1.55 屏 + 「突破屏幕！」演出；镜头跟着蛇头往上摇，起跑线与短蛇柱
        ///          落在画面下方（属预期，不是丢 lane）；
        /// true  —— 备选口径：每节像素再按"整根连起跑线装进一屏"钳一次，8 根蛇柱与起跑线同屏，
        ///          但冠军只占约 54% 屏高、「突破屏幕！」永不触发。切换只改这一行。
        /// 两种模式都只影响每节像素，不动相机跟随公式，也不动"1 世界单位 = 1 逻辑像素"的标定。
        /// </summary>
        public static bool FitToScreen = false;

        /// <summary>文字标签种类：蛇头顶的名次牌。</summary>
        public const int LabelHeadTag = 0;

        /// <summary>文字标签种类：刻度尺上的「N 节」。</summary>
        public const int LabelRuler = 1;

        /// <summary>文字标签种类：首次突破一屏的「突破屏幕！」。</summary>
        public const int LabelBreak = 2;

        // ------------------------------------------------------------------
        // 计分板版式（2026-11-26 结算改版）：柱脚线 = 计分板底边，8 根柱子排在板内「蛇柱区」
        //   设计图：计分板 1200×560 @ (360,280) → 板底 y=840（= 底板顶边）；板内蛇柱区 1104×440 @ (408,320)。
        //   本轮只动**柱位**（底座高度 + 水平跨度），柱高 / 半径 / 生长曲线一个字没动：
        //     · 竖直：起跑地平线钉在板底 840（1 − 840/1080 = 0.22222），柱子整体下移 160 逻辑像素，
        //       柱顶名次牌跟着走（相对柱子位置不变，间隙仍是 16px）；
        //     · 水平：列距 0.60（1152 宽）收到 0.575（1104 宽），8 根柱心正好落在内区 408..1512，
        //       柱身不会压到计分板边框（旧口径最外侧柱身会越出板边 24px）。
        // ------------------------------------------------------------------

        /// <summary>计分板底边在屏幕上的 y（设计坐标 1920×1080，与 UiArt.ResultBoardBottom 同一份数值）。</summary>
        public const float BoardBottomScreenY = UiArt.ResultBoardBottom;

        /// <summary>
        /// 柱脚线抬升比例 = (屏高 − 板底) / 屏高 = (1080 − 840) / 1080 = 0.222222
        /// （板底下移到 840 后，柱脚正好落在底板顶边上；旧口径是板底 680 → 0.37037）。
        /// **注意是 1 − 板底/屏高，不是板底/屏高**：HorizonRestLift 的语义是「地平线离屏幕下沿的比例」。
        /// </summary>
        public const float HorizonLiftToBoard = (1080f - BoardBottomScreenY) / 1080f;

        /// <summary>
        /// 8 根柱子的列距占比（设计图蛇柱区内区 1104 / 屏宽 1920 = 0.575）。
        /// 旧口径 = <c>PresConst.Result.LaneSpan</c>（0.60）—— 那个常量留给「没有计分板」的旧版式，
        /// 本轮结算页有板了，柱心要对齐板内区，所以在这里单独立一个值（PresConst 不归本次改动）。
        /// </summary>
        public const float LaneSpanToBoard = 0.575f;

        /// <summary>
        /// 蛇头三行文字里「名次」行的字号（参考像素）。底部 8 张成绩牌隐藏后，柱顶这三行就是唯一的成绩读数
        /// （用户 2026-11-26 口径：三行竖排 = 名次 / 名称 / 节数，字号 名次 34 / 名称 34 / 节数 30）。
        /// 1920×1080 下 1 参考像素 = 1 设备像素，屏幕上就是实打实的 34px。
        /// </summary>
        public const int HeadTagSize = 34;

        /// <summary>三行里「名称」行的字号（与名次行同档 34）。</summary>
        public const int HeadTagNameSize = 34;

        /// <summary>三行里「节数」行的字号 30（比名次 / 名称小一档，读作次级读数）。</summary>
        public const int HeadTagLengthSize = 30;

        /// <summary>
        /// 三行的行盒高倍率 1.15：一块行盒 = 字号 × 1.15，三块上下相贴 → **行距恰好 1.15 倍字号**
        /// （用户口径「行距紧凑 ≈1.15 倍字号」）。整块高 = (34 + 34 + 30) × 1.15 = 112.7。
        /// 只是背板高度：Text 是 stretch + Overflow，字形一个像素没动。
        /// </summary>
        public const float TagLineHeightMul = 1.15f;

        /// <summary>
        /// 整块三行文字的最下一行（节数）与柱头顶（头圆的上缘）之间的间隙下限 16px（用户口径 ≥16）。
        /// 名次牌不再错层：三行后每组的宽度都钳在一个列距以内，8 组包围盒的 x 区间天然两两不相交。
        /// </summary>
        public const float HeadTagGapPx = 16f;

        /// <summary>
        /// 三行文字与相邻柱那一组之间的横向留缝 6：一行文字的最大宽度 = 列距 − 6。
        /// 于是 8 组包围盒的 x 区间两两不相交 —— 「互不重叠」由几何保证，不靠上下错层。
        /// 6 是「2P 玩家 2」这种带 1P/2P 前缀的最宽名字（估算 146.8）仍能整行放下的上限
        /// （列距 157.7 − 6 = 151.7）。
        /// </summary>
        public const float HeadTagColumnGap = 6f;

        /// <summary>
        /// 一块屏幕空间文字（舞台自己画不了字：整张 Mesh 只有顶点色，没有字体）。
        /// U / V 是"这块视口的归一化坐标"（0..1，V 自下而上），UI 层只负责按锚点摆 Text。
        /// </summary>
        public struct Label
        {
            /// <summary>LabelHeadTag / LabelRuler / LabelBreak。</summary>
            public int Kind;

            /// <summary>归一化屏幕 x（0 = 左边缘，1 = 右边缘）。</summary>
            public float U;

            /// <summary>归一化屏幕 y（0 = 下边缘，1 = 上边缘）。</summary>
            public float V;

            /// <summary>true = 锚点取文字的右下角（刻度数字靠右对齐）。</summary>
            public bool RightAligned;

            /// <summary>要显示的文字。</summary>
            public string Text;

            /// <summary>字号（逻辑像素 = Canvas 参考像素）。</summary>
            public int SizePx;

            /// <summary>文字颜色。</summary>
            public Color Color;

            /// <summary>是否需要垫一块暗色胶囊底（名次牌被挤到蛇头下方 / 「突破屏幕！」）。</summary>
            public bool Capsule;
        }

        /// <summary>
        /// 被钳制 lane 的「头 + 一小段身子」里，身子**露在头下缘以外**的长度（× 蛇身半径）。
        /// 一段连续身体，不是两节：头正下方直接接一截同色身体、底端圆头收口，
        /// 读作「这个人有身体、身子被记分牌截断」，真实节数仍看正下方的成绩牌。
        /// 2.2 的观感依据：≈ 一颗头的直径（2.24r），头与身子高度相当 —— 不像色块，也不像长柱。
        /// </summary>
        private const float ClampedBodyLenMul = 2.2f;

        /// <summary>
        /// 身子上端插进头里的深度（× 蛇身半径）：身子顶边越过头的下缘这么多，
        /// 顶端的圆盖 / 直边一律由后画的头盖住 —— 头与身子之间既没有缝，也没有横向分界线。
        /// 必须大于墨层单边宽（OutlineExtra/2 = 3px）：最小半径 12 时 0.45r = 5.4px，安全。
        /// </summary>
        private const float ClampedNeckOverlapMul = 0.45f;

        /// <summary>身子底端离记分牌上沿的空隙（世界单位 = 逻辑像素）：读作「身体从牌面后面立起来」。</summary>
        private const float ClampedBodyLift = 2f;
        private const float LaneHeadHeading = -Mathf.PI * 0.5f;

        /// <summary>身子上端（靠头）在身体渐变里的取值：与头衔接处的色一致（产品口径 0.05 左右）。</summary>
        private const float ClampedBodyColorNear = 0.05f;

        /// <summary>身子下端在身体渐变里的取值：只比上端深一点点 —— 一条连续身体，绝不能读出「两节」。</summary>
        private const float ClampedBodyColorFar = 0.12f;

        /// <summary>0 节（复活中）的灰蓝幽灵色：既让人看见「他在这里」，又不会被误读成还活着。</summary>
        private static readonly Color DeadHeadColor = PresColor.Rgba(148, 164, 178, 1f);
        private static readonly Color DeadAccentColor = PresColor.Rgba(104, 120, 134, 1f);
        private static readonly Color DeadSkinTint = PresColor.Rgba(150, 158, 170, 1f);

        /// <summary>玩家自己（1P / 2P）名次牌的亮绿：比蛇身色更亮，和「大魔王」胶囊同一档亮度。</summary>
        private static readonly Color SelfTagColor = PresColor.Rgba(168, 255, 168, 1f);

        /// <summary>
        /// 光晕尾端圆盖的半径 / 合成 α 剖面表（从内到外，末项是 α=0 的外缘过渡环）。
        /// 复用同一份静态数组（主线程、每次绘制前重填），避免每帧 new。
        /// </summary>
        private static readonly float[] GlowCapRadius = new float[PresConst.Snake.GlowLayers + 1];
        private static readonly float[] GlowCapAlpha = new float[PresConst.Snake.GlowLayers + 1];

        private enum Phase
        {
            Idle = 0,
            Intro = 1,
            Grow = 2,
            Hold = 3
        }

        /// <summary>一列（一条蛇）的全部状态：几何 + 造型 + 生长高度。</summary>
        private sealed class Lane
        {
            public int Rank;
            public int Length;
            public bool IsPlayer;

            /// <summary>真人序号（0 = 1P、1 = 2P；AI 为 -1）。双人名次牌前的「1P」/「2P」标识用它。</summary>
            public int PlayerIndex;

            public string ColorHex;

            /// <summary>昵称（结算页「8 列都要有名字」的数据源：结算快照的 row.Name，缺省为 null）。</summary>
            public string Name;

            /// <summary>列心世界 x（舞台自身坐标系，0 = 整排中心）。</summary>
            public float X;

            /// <summary>长满后的高度（世界单位）。</summary>
            public float FinalHeight;

            /// <summary>当前高度（世界单位，生长动画的产物）。</summary>
            public float Height;

            /// <summary>蛇身半径（由列距推出，见 Layout）。</summary>
            public float Radius;

            /// <summary>摆动相位种子（i x 1.73，resultStage.js 188 行）。</summary>
            public float Seed;

            // Six-character identity captured with the result row.
            public string HeadStyle;
            public int WebPaletteIndex = -1;

            /// <summary>主色（皮肤角色用皮肤主色，否则用世界层发的颜色）。</summary>
            public Color Main;

            /// <summary>蛇头底色（程序化头 / 皮肤缺失时的兜底）。</summary>
            public Color HeadColor;

            /// <summary>AI 彩色头底的索引（玩家 / 皮肤角色为 -1）。</summary>
            public int ColorIndex;

            /// <summary>身体渐变（玩家四段 / AI 单色派生）。</summary>
            public ColorRamp Body;
        }

        /// <summary>
        /// 结算深空底（`bg-result`）在**世界层之下**的那块全屏 quad 的渲染队列 = 2999：
        /// 比舞台主网格（<see cref="ArenaCanvas"/> 材质 renderQueue 3000）先画，于是「只给空场地垫底」。
        /// 舞台自己的实底天空（<see cref="DrawSky"/>）在有背景时不再画 —— 否则它会把背景整块盖死；
        /// 蛇柱 / 刻度 / 地平线全部画在背景**之上**，蛇柱颜色因此与「没有背景」时逐像素一致
        /// （旧做法是 UI 层 0.72 的 bg-result 铺在整屏最上面，把 8 根蛇柱一起压暗 —— 用户报的遮挡）。
        /// </summary>
        private const int BackdropQueue = 2999;

        /// <summary>背景 quad 比取景矩形多铺的比例：盖满边缘，免得非 16:9 时四周露一条相机底色。</summary>
        private const float BackdropOverscan = 0.02f;

        private RoundResult _result;
        private GameWorld _world;
        private readonly List<Lane> _lanes = new List<Lane>(PresConst.Result.Columns);

        /// <summary>结算深空底 quad（懒建一次；不随舞台 Reset 销毁，只关 active）。</summary>
        private GameObject _bgGo;
        private Mesh _bgMesh;

        /// <summary>
        /// 三行文字（名次 / 名称 / 节数）的验收读数（每帧重填，长度 = PresConst.Result.Columns）：
        /// 分别是柱头顶屏幕 y、三行整块上沿屏幕 y、整块最大行宽。只给
        /// <see cref="CollectHeadTagRows"/> 打验收日志用，不参与绘制，也不影响演出状态。
        /// </summary>
        private readonly float[] _tagHeadTop = new float[PresConst.Result.Columns];
        private readonly float[] _tagBlockTop = new float[PresConst.Result.Columns];
        private readonly float[] _tagBoxW = new float[PresConst.Result.Columns];

        private Phase _phase;
        private bool _active;
        private bool _settled;
        private float _t;        // 当前阶段计时
        private float _time;     // 舞台总时长（摆动 / 闪烁用）
        private float _viewW = 1920f;
        private float _viewH = 1080f;
        // 底部成绩牌在舞台坐标（1 世界单位 = 1 逻辑像素）里的高度：初值取 UI 的唯一真相源
        // （UiLayout.ResultBottomH），之后由 ResultScreen 每帧按画布真实尺寸换算后推过来。
        private float _bottomBandPx = UiLayout.ResultBottomH;
        private float _unit = PresConst.Result.UnitMin;
        private float _step;
        private float _maxHeight;
        private float _progress;
        private float _camY0;
        private float _camY;
        private float _lift;
        private float _breakFlash;
        private bool _broken;

        // 逐点绘制的临时缓冲（按最长的一条分配，绘制时全部复用，不 new）
        private Vector2[] _pts = new Vector2[64];
        private Vector2[] _pts2 = new Vector2[128];
        private Color32[] _cols = new Color32[64];
        /// <summary>主体条带内部的逐点高光脊色（与 <see cref="_cols"/> 同一份网格，喂 StripGradRidge）。</summary>
        private Color32[] _colsRidge = new Color32[64];
        private float[] _half = new float[64];

        // ------------------------------------------------------------------
        // 只读状态
        // ------------------------------------------------------------------

        /// <summary>是否正在演。</summary>
        public bool Active { get { return _active; } }

        /// <summary>演出是否已经定格（之后才允许「再来一局」）。</summary>
        public bool Done { get { return _settled; } }

        /// <summary>已演时长（秒，按 realDt 累计，且单帧最多 0.05s）。</summary>
        public float Elapsed { get { return _time; } }

        /// <summary>生长进度 0~1（0.45s 入场后开始，4.6s 长完；曲线 raw x (2 - raw)）。</summary>
        public float Grow { get { return _progress; } }

        /// <summary>列距占屏宽的比例（结算改版：0.575 = 板内蛇柱区 1104/1920，见 <see cref="LaneSpanToBoard"/>）。</summary>
        public float LaneSpan { get { return LaneSpanToBoard; } }

        /// <summary>每节像素（当前屏幕下由冠军目标高度反推）。</summary>
        public float Unit { get { return _unit; } }

        /// <summary>列数（8）。</summary>
        public int LaneCount { get { return _lanes.Count; } }

        /// <summary>冠军的最终高度（世界单位）。</summary>
        public float MaxHeight { get { return _maxHeight; } }

        /// <summary>相机已抬升的高度（世界单位，0 = 贴着起跑线）。</summary>
        public float Lift { get { return _lift; } }

        /// <summary>首次突破一屏的闪光强度 0~1（>0 才画闪带与「突破屏幕！」）。</summary>
        public float BreakFlash { get { return _breakFlash; } }

        /// <summary>当前视野高度（世界单位 = 逻辑像素）：0 / NaN 一律兜底成下限，绝不把相机摆到空处。</summary>
        public float ViewHeight
        {
            get
            {
                float h = _viewH;
                if (float.IsNaN(h) || float.IsInfinity(h) || h < PresConst.Result.MinViewH) h = PresConst.Result.MinViewH;
                // 这里恒等于视口高（= 一屏），**不做**"按最高蛇柱拉远"。
                // 原因：舞台的列距（0.6 × 视口宽）/ 蛇身半径 12~40px / 刻度线 1.5px / 名次牌横向坐标
                // 全部按"1 世界单位 = 1 逻辑像素"标定；镜头一拉远，这些标定会整体缩水
                // （刻度细线掉到 1 设备像素以下会被电视直接抹掉），名次牌 U 坐标也会和蛇柱错位。
                // 要"一屏装下整根 + 起跑线"就改每节像素，见 Layout() 里的 FitToScreen 开关。
                return h;
            }
        }

        /// <summary>底部成绩牌在舞台坐标里的高度（逻辑像素，从屏幕底边算）。</summary>
        public float BottomBandPx { get { return _bottomBandPx; } }

        /// <summary>
        /// UI 每帧把底部成绩牌的真实高度（已换算成舞台逻辑像素）推给舞台。
        /// 为什么由 UI 推：画布用 MatchWidthOrHeight 缩放，176 参考像素只在 16:9 下等于 176 舞台像素
        /// （2336×1080 时实际约 194），舞台自己按常量换算会在非 16:9 屏幕上把头顶进牌面里。
        /// NaN / 负数一律忽略，绝不让坏值把绘制带跑。
        /// </summary>
        public void SetBottomBandPx(float px)
        {
            if (float.IsNaN(px) || float.IsInfinity(px)) return;
            if (px < 0f) px = 0f;
            _bottomBandPx = px;
        }

        /// <summary>舞台中心 x（8 列整体居中，恒 0）。</summary>
        public float CenterX { get { return 0f; } }

        /// <summary>相机中心的世界 y（NaN / 无穷一律兜底成静止镜头那一帧的值）。</summary>
        public float CenterWorldY
        {
            get
            {
                float y = _camY;
                if (float.IsNaN(y) || float.IsInfinity(y)) y = RestCameraY();
                return y;
            }
        }

        // ------------------------------------------------------------------
        // 生命周期
        // ------------------------------------------------------------------

        /// <summary>
        /// 开演（resultStage.js 129 行 begin）。world 只用来查角色皮肤 id（RoundResult 的行里没有这一项），
        /// 可以传 null（此时 8 条全走程序化头）。
        /// </summary>
        public void Begin(RoundResult result, GameWorld world, float viewW, float viewH)
        {
            Reset();
            _active = true;
            _phase = Phase.Intro;
            _result = result;
            _world = world;
            _viewW = viewW < 1f ? 1f : viewW;
            _viewH = viewH < 1f ? 1f : viewH;
            BuildLanes();
            Layout();
            _camY0 = RestCameraY();
            _camY = _camY0;
        }

        /// <summary>收起舞台（再来一局时调）。</summary>
        public void End()
        {
            Reset();
        }

        private void Reset()
        {
            _active = false;
            HideBackdrop();
            _phase = Phase.Idle;
            _settled = false;
            _t = 0f;
            _time = 0f;
            _unit = PresConst.Result.UnitMin;
            _step = 0f;
            _maxHeight = 0f;
            _progress = 0f;
            _camY0 = StageBaseY;
            _camY = StageBaseY;
            _lift = 0f;
            _breakFlash = 0f;
            _broken = false;
            _result = null;
            _world = null;
            _lanes.Clear();
        }

        /// <summary>窗口尺寸变化：保持已抬升的镜头高度，只重算几何（resultStage.js 195 行 resize）。</summary>
        public void Resize(float viewW, float viewH)
        {
            if (viewW < 1f) viewW = 1f;
            if (viewH < 1f) viewH = 1f;
            if (float.IsNaN(viewW) || float.IsInfinity(viewW)) viewW = 1920f;
            if (float.IsNaN(viewH) || float.IsInfinity(viewH)) viewH = 1080f;
            if (Mathf.Abs(viewW - _viewW) < 0.5f && Mathf.Abs(viewH - _viewH) < 0.5f) return;

            _viewW = viewW;
            _viewH = viewH;
            if (!_active)
            {
                _camY0 = RestCameraY();
                _camY = _camY0;
                return;
            }

            float oldLift = _lift;
            Layout();
            _camY0 = RestCameraY();
            _camY = _camY0 + oldLift;
            _lift = oldLift;
        }

        // ------------------------------------------------------------------
        // 布局（resultStage.js 152 行 layout）
        // ------------------------------------------------------------------

        private void BuildLanes()
        {
            _lanes.Clear();
            if (_result == null || _result.Rows == null) return;

            int n = _result.Rows.Count;
            if (n > PresConst.Result.Columns) n = PresConst.Result.Columns;
            for (int i = 0; i < n; i++)
            {
                Ranking.Row row = _result.Rows[i];
                if (row == null) continue;

                Lane lane = new Lane();
                lane.Rank = row.Rank;
                // 原版 game.js 379 行 length: s.alive ? s.length : 0 —— 死亡的那条记 0，
                // 舞台给它画一根 6px 的灰色标记（resultStage.js 431-437 行），不用峰值长度冒充。
                lane.Length = row.Length;
                lane.IsPlayer = row.IsPlayer;
                lane.PlayerIndex = row.PlayerIndex;
                lane.ColorHex = row.Color;
                lane.Name = row.Name;
                lane.HeadStyle = WebSixHeads.Resolve(row.HeadStyle, _world != null ? _world.SkinIdOf(row.Id) : null);
                lane.Seed = i * 1.73f;
                lane.Main = lane.HeadColor = SkinCatalog.BodyColorOf(lane.HeadStyle);
                lane.ColorIndex = -1;
                lane.WebPaletteIndex = row.IsPlayer ? -1 : WebSixHeads.Cell(lane.HeadStyle);
                lane.Body = lane.HeadStyle == SkinCatalog.DefaultId ? ColorRamp.Player(0) :
                    row.IsPlayer ? ColorRamp.Ai(lane.Main) : WebSixHeads.Body(lane.Main);
                if (lane.HeadStyle == SkinCatalog.DefaultId) lane.HeadColor = PresColor.Lighten(lane.Main, PresConst.Snake.HeadLighten);
                _lanes.Add(lane);
            }
        }

        /// <summary>按当前屏幕尺寸重排：8 列等距铺在屏幕中央（resultStage.js 152-192 行）。</summary>
        private void Layout()
        {
            int n = _lanes.Count;
            if (n <= 0)
            {
                _unit = PresConst.Result.UnitMin;
                _step = 0f;
                _maxHeight = 0f;
                EnsureBuffers(2);
                return;
            }

            float viewH = ViewHeight;

            // 冠军约 1.55 屏高：短局放大每节像素、长局缩小，两端都钳住（resultStage.js 154-161 行）
            int maxLen = 20;
            for (int i = 0; i < n; i++)
            {
                if (_lanes[i].Length > maxLen) maxLen = _lanes[i].Length;
            }
            _unit = MathUtil.Clamp(viewH * PresConst.Result.ChampionScreens / maxLen,
                PresConst.Result.UnitMin, PresConst.Result.UnitMax);

            // 备选取景口径（产品已选 false = 原版口径，见 FitToScreen 的说明）。
            // 只有切到 true 时才多钳这一道：8 根蛇柱 + 起跑线同屏可见 —— 冠军蛇头钉在屏顶下方
            // HeadAnchorFromTop，起跑线按 HorizonLiftToBoard 落在计分板底边（y=840，屏幕 78% 处），
            // 两条线之间只剩 (1 - 0.22 - 0.2222) = 0.5578 屏高，所以每节像素 = 视野 × 0.5578 / 最长节数。
            if (FitToScreen)
            {
                float fitUnit = viewH * (1f - PresConst.Result.HeadAnchorFromTop - HorizonLiftToBoard) / maxLen;
                if (_unit > fitUnit) _unit = fitUnit;
            }

            // 列心几何：总跨度 = 屏宽 x laneSpan，整体水平居中（resultStage.js 166-170 行）
            // 结算改版：spanPct 用 LaneSpanToBoard（0.575 = 计分板内区 1104/1920），柱心落在 408..1512。
            float spanPct = MathUtil.Clamp(LaneSpanToBoard, PresConst.Result.LaneSpanMin, PresConst.Result.LaneSpanMax);
            float spanPx = _viewW * spanPct;
            _step = n > 1 ? spanPx / (n - 1) : 0f;
            float x0 = -spanPx * 0.5f;   // 舞台坐标系以屏幕中心为 0

            float maxHeight = 0f;
            int maxPoints = 4;
            for (int i = 0; i < n; i++)
            {
                Lane lane = _lanes[i];
                lane.X = n > 1 ? x0 + i * _step : 0f;
                lane.FinalHeight = lane.Length * _unit;
                lane.Height = 0f;
                // 蛇身粗细跟着列距走（约 19%），再给长一点的蛇多一点点肉，两端钳住（resultStage.js 183-187 行）
                float girth = PresConst.Result.GirthBase
                    + PresConst.Result.GirthGain * Mathf.Min(1f, lane.Length / PresConst.Result.GirthLengthRef);
                lane.Radius = MathUtil.Clamp(_step * PresConst.Result.GirthRatio * girth,
                    PresConst.Result.RadiusMin, PresConst.Result.RadiusMax);
                if (lane.FinalHeight > maxHeight) maxHeight = lane.FinalHeight;

                int points = Mathf.CeilToInt(lane.FinalHeight / PresConst.Result.PointGap) + 2;
                if (points > maxPoints) maxPoints = points;
            }
            _maxHeight = maxHeight;

            if (_progress > 0f) ApplyGrowth(_maxHeight * _progress);
            EnsureBuffers(maxPoints);
        }

        /// <summary>按生长进度同步每列高度，返回最高的那一列（resultStage.js 237-242 行）。</summary>
        private float ApplyGrowth(float grown)
        {
            float hMax = 0f;
            for (int i = 0; i < _lanes.Count; i++)
            {
                Lane lane = _lanes[i];
                lane.Height = Mathf.Min(lane.FinalHeight, grown);
                if (lane.Height > hMax) hMax = lane.Height;
            }
            return hMax;
        }

        private void EnsureBuffers(int points)
        {
            if (points < 4) points = 4;
            int want = points * 2 + 2;          // 预留细分余量（Catmull-Rom 细分一次）
            if (_pts.Length >= want) return;
            _pts = new Vector2[want];
            _pts2 = new Vector2[want];
            _cols = new Color32[want];
            _colsRidge = new Color32[want];
            _half = new float[want];
        }

        /// <summary>
        /// 把蛇柱点列细分一次（Catmull-Rom 取中点）。原版是 canvas 二次曲线，
        /// 这里点间距 13、半径十几，不细分扭动时外缘就是一条条弦 —— 真机上看到的就是"扭动有锯齿"。
        /// </summary>
        private int SubdivideLane(int n)
        {
            if (n < 2) return n;
            int max = _pts.Length;
            int o = 0;
            for (int i = 0; i < n - 1 && o < max - 1; i++)
            {
                Vector2 p0 = _pts[i > 0 ? i - 1 : i];
                Vector2 p1 = _pts[i];
                Vector2 p2 = _pts[i + 1];
                Vector2 p3 = _pts[i + 2 < n ? i + 2 : i + 1];
                _pts2[o] = p1; o++;
                _pts2[o] = (p1 + p2) * 0.5f + ((p2 - p0) - (p3 - p1)) * 0.125f; o++;
            }
            if (o < max) { _pts2[o] = _pts[n - 1]; o++; }
            for (int i = 0; i < o; i++) _pts[i] = _pts2[i];
            return o;
        }

        // ------------------------------------------------------------------
        // 每帧（resultStage.js 215 行 update）
        // ------------------------------------------------------------------

        /// <summary>推进演出（用 realDt：暂停 / 顿帧不该拖长演出，TECH_DESIGN 4.2）。</summary>
        public void Tick(float realDt)
        {
            if (!_active) return;

            float dt = realDt;
            if (float.IsNaN(dt) || dt < 0f) dt = 0f;
            if (dt > PresConst.Result.MaxDeltaSec) dt = PresConst.Result.MaxDeltaSec;

            _time += dt;
            _t += dt;

            if (_phase == Phase.Intro && _t >= PresConst.Result.EnterSec)
            {
                _phase = Phase.Grow;
                _t = 0f;
            }
            if (_phase == Phase.Grow)
            {
                float raw = MathUtil.Clamp01(_t / PresConst.Result.GrowSec);
                // 原版曲线：起步快收尾慢的二次缓出（resultStage.js 228 行 raw x (2 - raw)），不是 cubic
                _progress = raw * (2f - raw);
                if (raw >= 1f)
                {
                    _progress = 1f;
                    Settle();
                }
            }

            // 所有蛇以同一「像素/秒」生长：短的先到顶停下，长的继续突破屏顶
            float hMax = ApplyGrowth(_maxHeight * _progress);

            if (!_broken && hMax > ViewHeight)
            {
                _broken = true;
                _breakFlash = 1f;
            }
            _breakFlash = Mathf.Max(0f, _breakFlash - dt * PresConst.Result.BreakDecay);

            float target = CameraTarget(hMax);
            float k = 1f - Mathf.Exp(-PresConst.Result.Follow * dt);
            _camY += (target - _camY) * k;

            // 硬约束：冠军蛇头永远留在画面内（低帧率时指数跟随会滞后）
            float minHeadY = Mathf.Max(PresConst.Result.MinHeadScreenY, ViewHeight * PresConst.Result.MinHeadScreenRatio);
            float headScreenY = ViewHeight * 0.5f - ((StageBaseY + hMax) - _camY);
            if (headScreenY < minHeadY)
            {
                float limit = StageBaseY + hMax - ViewHeight * 0.5f + minHeadY;
                if (_camY < limit) _camY = limit;
            }

            _lift = Mathf.Max(0f, _camY - _camY0);
        }

        /// <summary>
        /// 静止镜头（贴着起跑线）：地平线落在**计分板底边**（y=840，屏幕 78% 处 = 底板顶边），
        /// 见 <see cref="HorizonLiftToBoard"/>（旧口径是 PresConst.Result.HorizonRestLift = 0.24 → y=820）。
        /// </summary>
        private float RestCameraY()
        {
            return StageBaseY + ViewHeight * (0.5f - HorizonLiftToBoard);
        }

        /// <summary>目标相机中心：蛇头接近屏顶后开始上移，之前一律贴着地平线（resultStage.js 207 行）。</summary>
        private float CameraTarget(float hMax)
        {
            float follow = StageBaseY + hMax - ViewHeight * (0.5f - PresConst.Result.HeadAnchorFromTop);
            return Mathf.Max(_camY0, follow);
        }

        private void Settle()
        {
            if (_settled) return;
            _settled = true;
            _phase = Phase.Hold;
        }

        /// <summary>跳过演出：直接长满、镜头到位、结果立刻可点（resultStage.js 274 行 skip）。</summary>
        public void Skip()
        {
            if (!_active) return;
            _progress = 1f;
            for (int i = 0; i < _lanes.Count; i++) _lanes[i].Height = _lanes[i].FinalHeight;
            _camY = CameraTarget(_maxHeight);
            _lift = Mathf.Max(0f, _camY - _camY0);
            _breakFlash = 0f;
            Settle();
        }

        /// <summary>这块视口该看的世界矩形（相机 aspect 与舞台列几何同一口径）。</summary>
        public Rect ViewRect(float aspect)
        {
            if (aspect < 0.05f || float.IsNaN(aspect) || float.IsInfinity(aspect)) aspect = 16f / 9f;
            float h = ViewHeight;
            float w = h * aspect;
            return new Rect(CenterX - w * 0.5f, CenterWorldY - h * 0.5f, w, h);
        }

        // ------------------------------------------------------------------
        // 绘制（resultStage.js 324 行 draw）
        // ------------------------------------------------------------------

        /// <summary>画一整帧舞台：背景 -> 星点 -> 刻度尺 -> 地平线 -> 8 条蛇 -> 突破闪带。</summary>
        public void Draw(ArtPainter art, Rect view)
        {
            if (art.Painter == null) return;
            MeshPainter p = art.Painter;

            // 深空底（bg-result）= 世界层之下的全屏 quad（renderQueue 2999）：只给空场地垫底，
            // 8 根蛇柱画在它上面，因此颜色与「没有背景」时逐像素一致（旧 UI 0.72 遮罩会压暗蛇柱）。
            // 素材缺失（Resources 里没有 bg-result）时退回原来的实底天空，画面不会变空洞。
            if (!DrawBackdrop(view)) DrawSky(p, view);
            DrawStars(p, view);

            DrawRuler(p, view);
            DrawGround(p);
            DrawSnakes(art);

            DrawBreakFlash(p, view);
        }

        // ------------------------------------------------------------------
        // 结算深空底（世界层之下的 quad）
        // ------------------------------------------------------------------

        /// <summary>
        /// 把深空底 quad 铺到这一帧的取景矩形上（相机跟随时每帧跟着动；z = 0 与主网格同层，
        /// 层次由 renderQueue 决定 —— 2999 &lt; 3000，先画 = 在蛇柱之下）。返回 false = 素材没加载到。
        /// </summary>
        private bool DrawBackdrop(Rect view)
        {
            if (!EnsureBackdrop()) return false;
            if (view.width < 1f || view.height < 1f) return false;

            Transform tr = _bgGo.transform;
            tr.position = new Vector3(view.center.x, view.center.y, 0f);
            tr.localScale = new Vector3(view.width * (1f + BackdropOverscan), view.height * (1f + BackdropOverscan), 1f);
            if (!_bgGo.activeSelf) _bgGo.SetActive(true);
            return true;
        }



        /// <summary>收起深空底（重开一局 / 离开结算页；对象留着，下次结算直接复用）。</summary>
        private void HideBackdrop()
        {
            if (_bgGo != null && _bgGo.activeSelf) _bgGo.SetActive(false);
        }

        /// <summary>
        /// 懒建深空底：单位四边形 + `Sprites/Default` 材质（renderQueue 2999）+ `bg-result` 贴图。
        /// 为什么不放进舞台主网格：主网格只有顶点色、只有一张贴图槽（道具图集），而这块背景要**在天空与蛇柱之间**
        /// —— 只能是一块独立 MeshRenderer，靠队列排在主网格之前。为什么不用 UI Image：UI 画布是
        /// ScreenSpaceOverlay（sortingOrder 100），永远盖在相机画面之上，那正是「压暗蛇柱」的成因。
        /// </summary>
        private bool EnsureBackdrop()
        {
            if (_bgGo != null) return true;

            Sprite sprite = FiveScreenArt.ResultBackground ?? UiSprites.BgResult;
            if (sprite == null || sprite.texture == null) return false;

            Texture tex = sprite.texture;
            float tw = Mathf.Max(1f, tex.width);
            float th = Mathf.Max(1f, tex.height);
            // UV 取 sprite 在贴图里的矩形（bg-result 是单图，rect 就是整张；走图集时也不会串图）
            Rect r = sprite.textureRect;
            float u0 = r.x / tw;
            float u1 = (r.x + r.width) / tw;
            float v0 = r.y / th;
            float v1 = (r.y + r.height) / th;

            _bgMesh = new Mesh();
            _bgMesh.name = "ResultBackdropMesh";
            _bgMesh.hideFlags = HideFlags.DontSave;
            _bgMesh.vertices = new Vector3[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f)
            };
            _bgMesh.uv = new Vector2[]
            {
                new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1)
            };
            Color32 white = new Color32(255, 255, 255, 255);
            _bgMesh.colors32 = new Color32[] { white, white, white, white };
            _bgMesh.triangles = new int[] { 0, 1, 2, 0, 2, 3 };
            _bgMesh.bounds = new Bounds(Vector3.zero, new Vector3(1f, 1f, 0.01f));

            GameObject go = new GameObject("ResultBackdrop");
            go.hideFlags = HideFlags.DontSave;
            MeshFilter filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = _bgMesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            Material mat = ArenaCanvas.NewSpriteMaterial(tex, "ResultBackdropMaterial");
            if (mat != null)
            {
                mat.renderQueue = BackdropQueue;
                renderer.sharedMaterial = mat;
            }

            _bgGo = go;
            return true;
        }


        /// <summary>固定背景：底色 + 三段天空渐变（resultStage.js 330-343 行）。</summary>
        private static void DrawSky(MeshPainter p, Rect view)
        {
            float x0 = view.xMin;
            float x1 = view.xMax;
            float y0 = view.yMin;
            float y1 = view.yMax;
            if (x1 <= x0 || y1 <= y0) return;

            p.Rect(x0, y0, x1, y1, PresPalette.StageInk);

            float midY = y0 + (y1 - y0) * PresConst.Result.SkyStopMid;
            // 下半段：#040912（底）-> #071426（中）
            p.QuadGrad(new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, midY), new Vector2(x0, midY),
                PresPalette.StageInk, PresPalette.StageInk, PresPalette.StageSkyMid, PresPalette.StageSkyMid);
            // 上半段：#071426（中）-> #0B2140（顶）
            p.QuadGrad(new Vector2(x0, midY), new Vector2(x1, midY), new Vector2(x1, y1), new Vector2(x0, y1),
                PresPalette.StageSkyMid, PresPalette.StageSkyMid, PresPalette.StageSkyTop, PresPalette.StageSkyTop);
        }

        /// <summary>确定性星点：正弦散列，不消耗随机数（resultStage.js 363-375 行）。</summary>
        private void DrawStars(MeshPainter p, Rect view)
        {
            float w = view.width;
            float h = view.height;
            if (w <= 0f || h <= 0f) return;

            for (int i = 0; i < PresConst.Result.StarCount; i++)
            {
                // 与 JS 的 ((sin(i x 91.7) x 43758.5453) % 1 + 1) % 1 同口径：用 double 算再取小数部分，
                // 免得 float 精度把星点位置推到另一处（原版要求"确定性、不消耗随机数"）
                double hx = System.Math.Sin(i * 91.7) * 43758.5453;
                double hy = System.Math.Sin(i * 37.3) * 24634.6345;
                float fx = (float)(hx - System.Math.Floor(hx));
                float fy = (float)(hy - System.Math.Floor(hy));
                float a = PresConst.Result.StarAlphaBase
                    + PresConst.Result.StarAlphaAmp * (0.5f + 0.5f * Mathf.Sin(_time * PresConst.Result.StarTwinkleSpeed + i));
                float r = (i % PresConst.Result.StarBigEvery) == 0
                    ? PresConst.Result.StarRadiusBig
                    : PresConst.Result.StarRadiusSmall;
                Vector2 c = new Vector2(view.xMin + fx * w, view.yMin + fy * h);
                p.Disc(c, r, PresConst.Result.StarSegments, PresColor.WithAlpha(PresPalette.StageStar, a));
            }
        }

        /// <summary>水平节数刻度：镜头升高时随之上滚（resultStage.js 378-408 行）。</summary>
        private void DrawRuler(MeshPainter p, Rect view)
        {
            float step = _unit * PresConst.Result.TickEverySegments;
            if (step <= 0.0001f) return;

            float upper = CenterWorldY + view.height * 0.5f;
            float lower = CenterWorldY - view.height * 0.5f;
            int maxK = Mathf.CeilToInt((_maxHeight + view.height * 2f) / step);
            if (maxK < 1) maxK = 1;

            float x0 = view.xMin;
            float x1 = view.xMax;
            if (x1 <= x0) return;
            // 原版 lineWidth = 1（CSS px）；移植版的"1 世界单位 = 1 逻辑像素"在 720p 电视上只剩 0.67 设备像素，
            // 0.08 alpha 的细线会被直接抹掉，所以抬到 1.5 逻辑像素（颜色 / alpha 仍是原版的 0.16 / 0.08）。
            float lineW = Mathf.Max(1.5f, view.height / 720f);

            for (int k = 1; k <= maxK; k++)
            {
                float y = StageBaseY + k * step;
                if (y > upper + step || y < lower - step) continue;
                bool major = (k % 5) == 0;
                Color c = major ? PresPalette.StageRulerMajor : PresPalette.StageRulerMinor;
                p.Line(new Vector2(x0, y), new Vector2(x1, y), lineW, c);
            }
        }

        /// <summary>起跑地平线：亮线 + 下方绿色光晕与暗色地面（resultStage.js 411-425 行）。</summary>
        private static void DrawGround(MeshPainter p)
        {
            // 与相机无关：地平线永远在 StageBaseY，宽度给足（相机自己会裁）
            float half = 12000f;
            float x0 = -half;
            float x1 = half;

            // 1. 地平线下方 60 的光晕（顶端 0.16 -> 底端 0）
            p.QuadGrad(new Vector2(x0, StageBaseY - PresConst.Result.GroundGlowH), new Vector2(x1, StageBaseY - PresConst.Result.GroundGlowH),
                       new Vector2(x1, StageBaseY), new Vector2(x0, StageBaseY),
                       PresColor.WithAlpha(PresPalette.StageGroundGlow, 0f), PresColor.WithAlpha(PresPalette.StageGroundGlow, 0f),
                       PresPalette.StageGroundGlow, PresPalette.StageGroundGlow);

            // 2. 地平线亮线
            p.Rect(x0, StageBaseY - PresConst.Result.GroundLineW * 0.5f, x1, StageBaseY + PresConst.Result.GroundLineW * 0.5f,
                PresPalette.StageGroundLine);

            // 3. 地平线以下的暗色地面（盖住刻度线，读作"地面"）
            p.Rect(x0, StageBaseY - PresConst.Result.GroundDarkH, x1,
                StageBaseY - PresConst.Result.GroundDarkInset, PresPalette.StageGroundDark);
        }

        /// <summary>底部成绩牌上沿的世界 y（1 世界单位 = 1 逻辑像素，所以直接按像素加减）。</summary>
        private float BottomBandTopWorldY()
        {
            float viewH = ViewHeight;
            float band = _bottomBandPx;
            if (float.IsNaN(band) || band < 0f) band = 0f;
            // 兜底：牌面再高也不许吃到大半个屏幕，否则头会被钳到画面中间
            float max = viewH * 0.5f;
            if (band > max) band = max;
            return CenterWorldY - viewH * 0.5f + band;
        }

        /// <summary>
        /// 被钳制 lane 的头圆心该摆在哪：记分牌上沿 → 一小段连续身子 → 头。
        /// 身子露在头下缘以外的长度 = <see cref="ClampedBodyLenMul"/> × r，头心再往上抬一个头半径（1.12r）。
        /// HeadDrawY / DrawSnakes / CollectLabels 共用这一份，头和身子才不会错位。
        /// </summary>
        private float ClampedHeadY(Lane lane)
        {
            float r = lane.Radius;
            return BottomBandTopWorldY() + ClampedBodyLift
                + r * ClampedBodyLenMul           // 可见身子：头的下缘 → 身子底端圆头
                + r * GameConfig.HeadRadiusMul;   // 头半径：头的下缘 → 头心
        }

        /// <summary>
        /// 这一帧某个 lane 的蛇头画在哪个世界 y。A 口径（FitToScreen=false）下短蛇的柱体落在画面下方，
        /// 头会被底部成绩牌整条盖住 —— 那种情况把头抬到「头 + 一小段身子」的高度（返回 true），
        /// 让人看得见「这个人在这里、而且有身体」；头够高就按真实高度画（返回 false）。
        /// DrawSnakes 与 CollectLabels 必须共用这一份判断，否则名次牌会和头错位。
        /// </summary>
        private bool HeadDrawY(Lane lane, out float drawY)
        {
            float realY = StageBaseY + lane.Height;
            float minY = ClampedHeadY(lane);
            if (realY >= minY)
            {
                drawY = realY;
                return false;
            }
            drawY = minY;
            return true;
        }

        /// <summary>
        /// 正常柱子的并集墨层色：把「13% 外发光 + 50% 深色描边」预合成成**不透明**的一色
        /// （与局内 Renderer.DrawSnakeRibbon 同一份口径，见 PresConst.Snake.InkBase）。
        /// 不透明是硬约束：半透明描边自身重叠处（条带与圆盖 / 自交）会 0.5 → 0.75 越叠越黑，读出第 3 层轮廓。
        /// </summary>
        private static Color32 InkColorOf(Color main)
        {
            Color under = PresColor.Mix(PresConst.Snake.InkBase, main, PresConst.Snake.GlowAlpha);
            Color ink = PresColor.Mix(under, PresPalette.SnakeOutline, PresPalette.SnakeOutline.a);
            ink.a = 1f;
            return PresColor.C32(ink);
        }

        /// <summary>
        /// 被钳到记分牌上沿的短 lane：头下面画 **一小段连续的圆头身子**（一节，不是两节）。
        /// 形状 = 一枚竖胶囊：半径 = 本列蛇身半径，下端圆头收口、底端离牌面上沿 2 单位；
        /// 上端插进头里 <see cref="ClampedNeckOverlapMul"/> × r（顶进头的轮廓之下，由后画的头盖住）——
        /// 所以头与身子之间既没有缝、也没有横向分界线，读作「头长在身子上」。
        /// 叠放沿用正常柱子：**墨层（PresConst.Snake.InkBase 预合成的不透明色）→ 主体（高光脊烘进同一条带）
        /// → 外缘羽化**，不是简化色块；颜色取 lane.Body.Eval(0.05f) → Eval(0.12f)（上端与头衔接处同色）。
        /// dead = 0 节（复活中）：形状完全一样，换成现有灰蓝幽灵色。
        /// 底部贴在牌面上沿，读作「身体从牌面后面立起来、真实节数看正下方成绩牌」。
        /// </summary>
        private void DrawClampedBody(MeshPainter p, Lane lane, float headY, bool dead)
        {
            float r = lane.Radius;
            float hr = r * GameConfig.HeadRadiusMul;
            float bottom = BottomBandTopWorldY() + ClampedBodyLift;   // 身子底端（下端圆头的最低点）
            float top = headY - (hr - r * ClampedNeckOverlapMul);     // 芯顶端：越过头的下缘 overlap，藏进头里
            float botCore = bottom + r;                               // 底端圆心：圆头正好收到 bottom

            Color nearColor = dead ? DeadSkinTint : lane.Body.Eval(ClampedBodyColorNear);
            Color farColor = dead ? PresColor.Mix(DeadSkinTint, DeadAccentColor, 0.28f) : lane.Body.Eval(ClampedBodyColorFar);
            Color32 ink = lane.WebPaletteIndex >= 0 && !dead ? WebSixHeads.Shade(nearColor, 30, 0) : InkColorOf(dead ? DeadSkinTint : lane.Main);
            float outlineR = r + PresConst.Snake.OutlineExtra * 0.5f;
            int capSeg = PresConst.Snake.CapSegments;

            // 一条连续条带：上端（top）藏进头里，下端（botCore）加圆盖收口；**中间没有任何分段/留缝**
            _pts[0] = new Vector2(lane.X, top);
            _pts[1] = new Vector2(lane.X, botCore);

            // 1) 墨层：一条带 + 两端圆盖（不透明；条带本身是四边形、端头不会自己收圆）
            _cols[0] = ink;
            _cols[1] = ink;
            p.StripGrad(_pts, 2, outlineR, _cols, PresConst.Snake.EdgeFeatherPx);
            p.Disc(_pts[0], outlineR, capSeg, ink);
            p.Disc(_pts[1], outlineR, capSeg, ink);

            // 2) 主体 + 内部高光脊 + 羽化 + 两端圆盖：同一条带，沿长度只走一点点渐变（上下都是一个色系）
            Color32 bodyTop = PresColor.C32(nearColor);
            Color32 bodyBot = PresColor.C32(farColor);
            _half[0] = r;
            _half[1] = r;
            _cols[0] = bodyTop;
            _cols[1] = bodyBot;
            _colsRidge[0] = !dead && lane.WebPaletteIndex >= 0 ? WebSixHeads.Shade(nearColor, 50, 255) : PresColor.C32(PresColor.Mix(nearColor, Color.white, PresConst.Snake.HighlightAlpha));
            _colsRidge[1] = !dead && lane.WebPaletteIndex >= 0 ? WebSixHeads.Shade(farColor, 50, 255) : PresColor.C32(PresColor.Mix(farColor, Color.white, PresConst.Snake.HighlightAlpha));
            p.StripGradRidge(_pts, 2, _half, _cols, _colsRidge,
                PresConst.Snake.HighlightOffset, PresConst.Snake.HighlightWidth);
            p.StripFeather(_pts, 2, _half, _cols, null, PresConst.Snake.EdgeFeatherPx);
            p.Disc(_pts[0], r * 0.98f, capSeg, bodyTop);
            p.Disc(_pts[1], r * 0.98f, capSeg, bodyBot);
        }

        // A short lane has no ordinary body-glow strip. Continue the same section down
        // its actual vertical neck and ease out before the base; do not touch the body cap.
        private void DrawClampedGlow(MeshPainter p, Lane lane, float headY, Color32 color)
        {
            const int count = 3;
            int layers = PresConst.Snake.GlowLayers;
            if (!p.HasRoom(400 + layers * (22 + WebSixHeadGlow.VertexCost),
                1000 + layers * (36 + WebSixHeadGlow.IndexCost))) return;
            float r = lane.Radius;
            float endY = BottomBandTopWorldY() + ClampedBodyLift + r * .72f;
            if (endY >= headY) return;
            _pts[0] = new Vector2(lane.X, headY);
            _pts[1] = new Vector2(lane.X, Mathf.Lerp(headY, endY, .58f));
            _pts[2] = new Vector2(lane.X, endY);
            float feather = PresConst.Snake.GlowFeatherPx;
            float[] comp = PresConst.Snake.GlowLayerComposite;
            for (int layer = 0; layer < layers; layer++)
            {
                float prev = layer == 0 ? 0f : comp[layer - 1];
                float width = r + PresConst.Snake.GlowExtra * .5f * PresConst.Snake.GlowLayerWidth[layer];
                _half[0] = width;
                _half[1] = width;
                _half[2] = width * .88f;
                _cols[0] = PresColor.WithAlpha(color, (comp[layer] - prev) / (1f - prev));
                _cols[1] = PresColor.WithAlpha(color, (comp[layer] - prev) * .80f / (1f - prev * .80f));
                _cols[2] = PresColor.WithAlpha(color, 0f);
                p.StripGrad(_pts, count, _half, _cols);
                p.StripFeather(_pts, count, _half, _cols, null, feather);
                WebSixHeadGlow.DrawLayer(p, _pts[0], _pts[1] - _pts[0], width, feather, _cols[0]);
            }
        }

        /// <summary>
        /// 逐条生成竖直蛇身，复用局内的身体 / 蛇头绘制（resultStage.js 428-462 行）。
        /// A 口径（FitToScreen=false）下短蛇的头会落到画面下方、被底部成绩牌盖住：那种 lane 不画真实
        /// 蛇身（真实高度整条都在牌面以下，画了也看不见），改成「头 + 一小段连续身子」，让人看得见
        /// 「这个人在这里、而且有身体」；真实节数看正下方的成绩牌。
        /// </summary>
        private void DrawSnakes(ArtPainter art)
        {
            for (int i = 0; i < _lanes.Count; i++)
            {
                Lane lane = _lanes[i];
                float r = lane.Radius;

                float headY;
                bool clamped = HeadDrawY(lane, out headY);
                Vector2 clampHead = new Vector2(lane.X, headY);
                bool styled = WebSixHeads.Cell(lane.HeadStyle) >= 0;

                // 0 节（复活倒计时中）：原版在 StageBaseY 画一根 6px 灰色标记。A 口径下 StageBaseY
                // 整条都在记分牌后面，那个标记在结算页上完全看不见（用户读到的就是「少了一个人」），
                // 所以同样搬到牌面上沿，画成灰蓝色的「幽灵头 + 一小段幽灵身子」。
                if (lane.Height < 8f)
                {
                    if (clamped)
                    {
                        if (styled) DrawClampedGlow(art.Painter, lane, headY, DeadSkinTint);
                        DrawClampedBody(art.Painter, lane, headY, true);
                    }
                    else
                    {
                        art.Painter.Rect(lane.X - r * 0.5f, StageBaseY, lane.X + r * 0.5f,
                            StageBaseY + 6f, PresPalette.StageDeadMark);
                    }
                    DrawLaneHead(art, lane, clampHead, DeadHeadColor, DeadAccentColor, DeadSkinTint);
                    continue;
                }

                if (clamped)
                {
                    if (styled) DrawClampedGlow(art.Painter, lane, headY, lane.Main);
                    DrawClampedBody(art.Painter, lane, headY, false);
                    if (lane.Rank == 1 && _phase == Phase.Hold)
                    {
                        float halo = r * PresConst.Result.ChampionHaloMul;
                        art.Painter.DiscGrad(clampHead, Vector2.zero, halo, 20,
                            PresColor.WithAlpha(PresPalette.StageChampionHalo, PresConst.Result.ChampionHaloAlpha),
                            PresColor.WithAlpha(PresPalette.StageChampionHalo, 0f));
                    }
                    DrawLaneHead(art, lane, clampHead);
                    continue;
                }

                int n = Mathf.Max(2, Mathf.CeilToInt(lane.Height / PresConst.Result.PointGap) + 1);
                if (n > _pts.Length) n = _pts.Length;

                // 点列首点必须是「头」（蛇头绘制拿 pts[0]），所以从上往下生成
                for (int k = 0; k < n; k++)
                {
                    float t = n > 1 ? (float)k / (n - 1) : 0f;
                    float up = 1f - t;
                    float wob = Mathf.Sin(_time * 2.1f + k * 0.25f + lane.Seed)
                        * PresConst.Result.WaveAmp * Mathf.Sin(t * Mathf.PI);
                    _pts[k] = new Vector2(lane.X + wob, StageBaseY + lane.Height * up);
                }

                // 头的位置在这里就按值取下来：DrawLaneBody 内部会把 _pts 就地细分（SubdivideLane），
                // 蛇头绝不能再回头读这个共享缓冲，否则会画到别人的位置（漂浮头 / 串头）。
                Vector2 headWorld = _pts[0];

                DrawLaneBody(art.Painter, lane, n, styled);

                // 冠军金色光环（resultStage.js 485-493 行）：
                // 原版用 'lighter' 加色叠在头上；这里只有 alpha 混合，所以改画在头之前，
                // 光晕不会把蛇头本身洗白（见回报里"没能一比一"一节）。
                if (lane.Rank == 1 && _phase == Phase.Hold)
                {
                    float halo = r * PresConst.Result.ChampionHaloMul;
                    art.Painter.DiscGrad(headWorld, Vector2.zero, halo, 20,
                        PresColor.WithAlpha(PresPalette.StageChampionHalo, PresConst.Result.ChampionHaloAlpha),
                        PresColor.WithAlpha(PresPalette.StageChampionHalo, 0f));
                }

                DrawLaneHead(art, lane, headWorld);
            }
        }

        /// <summary>
        /// 蛇身三层 + 内部高光 + 鳞纹（对应 render.js drawSnake 471-592 行的层级）。
        /// 高光不再单独叠一条半透明条带（那会在重叠处把 alpha 叠成 2× → 亮格），
        /// 而是与局内一样烘进主体条带的横截面（<see cref="MeshPainter.StripGradRidge"/>）。
        /// </summary>
        private void DrawLaneBody(MeshPainter p, Lane lane, int n, bool styled)
        {
            float r = lane.Radius;

            // 0. 细分一次：原版是 canvas 二次曲线，这里不细分扭动时外缘是一条条弦 → 真机"扭动有锯齿"
            n = SubdivideLane(n);
            if (n < 2) return;

            // 条带是四边形，头尾不会自己收圆；原版 stroke + lineCap:round 两端是圆的。
            // 六款改成共享首切面的软半帽，经典仍用原有收口；两者都不补覆盖身体的整圆盘。
            // 尾端（柱底）的圆盖见 DrawGlowCap：按同一条径向剖面画"环带扇"，不再是单色 Disc。
            //
            // 1) 外层光晕 = 4 层同心嵌套（外宽内窄、外淡内浓），参数 / 折算公式与局内 Renderer.DrawSnakeBody
            //    完全同一套（PresConst.Snake.GlowLayers / GlowLayerWidth / GlowLayerComposite / GlowFeatherPx）。
            //    旧写法是"一条等 α 条带 + 1px 羽化"：从描边外缘到 R+15 的 12px 里 α 恒为 0.13，只有最外
            //    1px 掉到 0 —— 亮度剖面是"12px 平台 + 一级台阶"，眼睛读到的就是一条有明确边界的色带
            //    （结算页蛇柱两侧的硬边）。把 0.13 拆成 4 层、每层外缘都带 3.3 的过渡带（= 相邻两层半宽差），
            //    四段过渡带首尾相接 ⇒ 从内缘 13% 到外缘 0 是一条**等斜率斜坡**，逐像素都在降，没有平台。
            //    不变量（与局内逐项一致）：内缘贴描边外缘 R+3、实体半宽 R+GlowExtra/2 = R+15、峰值 α = 0.13。
            float halfExtra = PresConst.Snake.GlowExtra * 0.5f;
            float[] layerWidth = PresConst.Snake.GlowLayerWidth;
            float[] layerComposite = PresConst.Snake.GlowLayerComposite;
            int glowLayers = PresConst.Snake.GlowLayers;
            float hr = r * GameConfig.HeadRadiusMul;
            float spacing = PresConst.Result.PointGap * 0.5f;          // SubdivideLane 之后点距
            int taperPts = Mathf.RoundToInt(hr * 1.4f / Mathf.Max(1f, spacing));
            if (taperPts < 1) taperPts = 1;
            if (taperPts > n / 2) taperPts = n / 2;
            // Do not buy a cap by consuming capacity used by the existing column.
            bool joined = styled && p.HasRoom(64 * n + 700 + glowLayers * WebSixHeadGlow.VertexCost,
                128 * n + 1200 + glowLayers * WebSixHeadGlow.IndexCost);
            Vector2 firstSegment = _pts[1] - _pts[0];
            for (int layer = 0; layer < glowLayers; layer++)
            {
                float cPrev = layer > 0 ? layerComposite[layer - 1] : 0f;
                float cCur = layerComposite[layer];
                for (int i = 0; i < n; i++)
                {
                    float t = i >= taperPts ? 1f : (float)i / taperPts;
                    float ease = joined ? 1f : t * t;                    // 经典仍按平方收口
                    // 头端收窄同样乘在每一层的半宽上：四层一起缩进蛇头轮廓，露出来的仍是同一条剖面
                    _half[i] = (r + halfExtra * layerWidth[layer]) * (0.2f + 0.8f * ease);
                    // α 是乘性合成，常量表存的是**合成后的累计值**：逐层 α = (C_k - C_{k-1})·u / (1 - C_{k-1}·u)
                    // （u = ease = 头端淡出倍率；u=1 时四层叠出来的合成 α 精确等于 0.13，峰值亮度与局内一致）
                    float a = (cCur - cPrev) * ease / (1f - cPrev * ease);
                    _cols[i] = PresColor.WithAlpha(lane.Main, a);
                }
                p.StripGrad(_pts, n, _half, _cols);
                // 每层外缘都带过渡带（3.3 = 相邻两层半宽差）：四段首尾相接 = 整条光晕都在渐隐
                p.StripFeather(_pts, n, _half, _cols, null, PresConst.Snake.GlowFeatherPx);
                if (joined) WebSixHeadGlow.DrawLayer(p, _pts[0], firstSegment, _half[0], PresConst.Snake.GlowFeatherPx, _cols[0]);
            }
            // 尾端圆盖：整条光晕只画一次，按同一份径向剖面（与局内 Renderer.DrawGlowCap 同一口径）
            Vector2 tailDir = _pts[n - 1] - _pts[n - 2];
            DrawGlowCap(p, _pts[n - 1], tailDir, r, lane.Main);

            // 2. 深色描边（卡通硬边）+ 圆头圆尾
            float outlineR = r + PresConst.Snake.OutlineExtra * 0.5f;
            if (lane.WebPaletteIndex >= 0)
            {
                for (int i = 0; i < n; i++)
                {
                    _half[i] = outlineR;
                    _cols[i] = WebSixHeads.Shade(lane.Body.Eval((float)i/(n-1)), 30, 0);
                }
                p.StripGrad(_pts, n, _half, _cols);
                p.Disc(_pts[n-1], outlineR, PresConst.Snake.CapSegments, _cols[n-1]);
                p.StripFeather(_pts, n, _half, _cols, null, PresConst.Snake.EdgeFeatherPx);
            }
            else
            {
                p.Strip(_pts, n, outlineR, PresPalette.SnakeOutline);
                p.Disc(_pts[n - 1], outlineR, PresConst.Snake.CapSegments, PresPalette.SnakeOutline);
                // 描边这一层只有一份颜色 + 一份半宽，直接用等宽等色版羽化（不用再借 _half / _colsRidge 缓冲）
                p.StripFeather(_pts, n, outlineR, PresPalette.SnakeOutline, PresConst.Snake.EdgeFeatherPx);
            }

            // 3. 身体主体 + 内部高光：**同一个不透明条带**里一次画完（MeshPainter.StripGradRidge）。
            // 旧写法是"主体 StripGrad + 再叠一条半透明高光条带"：条带的每个四边形是独立三角形，
            // 竖直蛇柱在摆动处左右四边形互相重叠 → 0.22 的 alpha 叠成 0.40，沿身体就是一片片**亮格**
            // （真机上看到的"一节一节的色带"）。不透明条带自身重叠不叠色（颜色相同），
            // 所以把高光脊烘进主体的横截面即彻底消除该现象 —— 与局内 Renderer.DrawSnakeBody 同一口径、同一组参数。
            // 脊心 = 原版"把高光带沿屏幕 y 平移 0.36R"在横截面上的投影（ridgeOffset × 法线的 y 分量），
            // 竖直段自动落回正中；脊宽 0.6R，填充是以脊心为峰、两侧线性落回主体色的渐变（顶点色插值天然给出）。
            for (int i = 0; i < n; i++)
            {
                float t = n > 1 ? (float)i / (n - 1) : 0f;
                Color32 body = lane.Body.Eval(t);   // 四段渐变（从蛇头到蛇尾取色）
                _cols[i] = body;
                // 高光由**这一节的主体色**派生：和局内一样，亮部永远比主体略亮，不会出现独立的一条灰白带
                _colsRidge[i] = lane.WebPaletteIndex >= 0 ? WebSixHeads.Shade(body, 50, 255) : PresColor.C32(PresColor.Mix(body, Color.white, PresConst.Snake.HighlightAlpha));
                _half[i] = r;
            }
            p.StripGradRidge(_pts, n, _half, _cols, _colsRidge,
                PresConst.Snake.HighlightOffset, PresConst.Snake.HighlightWidth);
            p.StripFeather(_pts, n, _half, _cols, null, PresConst.Snake.EdgeFeatherPx);
            // 圆头圆尾（原型 lineCap = round）
            p.Disc(_pts[n - 1], r * 0.98f, PresConst.Snake.CapSegments, lane.Body.Eval(1f));

            // 4. 背脊鳞纹：已按用户要求移除（竖直蛇柱上读作"层层叠叠环"）
        }

        /// <summary>
        /// 光晕尾端（柱底）圆盖：半径方向用**和两侧条带完全同一份** α 剖面（内圈满 α + 四段等量斜坡），
        /// 只画切向的那半个圆 —— 身体一侧本来就被四层条带盖住，不画就不会 α 叠加出亮斑。
        /// 口径与局内 Renderer.DrawGlowCap 完全一致：
        ///   半径 r+5.1 / r+8.4 / r+11.7 / r+15 的累计 α = 0.13 / 0.0975 / 0.065 / 0.0325，
        ///   最外再补一条 α=0、宽 GlowFeatherPx 的过渡环 ⇒ 盖面与两侧在接缝处逐像素同值，没有台阶/亮斑。
        /// 旧写法是单色 Disc：半径处一刀切（一道硬圆弧），且与条带重叠处 0.13+0.13 = 0.24 的亮斑。
        /// </summary>
        /// <param name="tip">尾端圆心（= 点列最后一点）。</param>
        /// <param name="dirOut">尾端切向（从身体指向尾巴外）。</param>
        /// <param name="r">蛇身半径。</param>
        /// <param name="color">光晕颜色（= 本列主色，与四层条带同色）。</param>
        private static void DrawGlowCap(MeshPainter p, Vector2 tip, Vector2 dirOut, float r, Color color)
        {
            int layers = PresConst.Snake.GlowLayers;
            float halfExtra = PresConst.Snake.GlowExtra * 0.5f;
            float[] widths = PresConst.Snake.GlowLayerWidth;
            float[] comp = PresConst.Snake.GlowLayerComposite;
            // 半径 / 合成 α：内 → 外（宽度表是外 → 内，所以倒序取）。最外再补一条 α=0 的环。
            for (int i = 0; i < layers; i++)
            {
                GlowCapRadius[i] = r + halfExtra * widths[layers - 1 - i];
                GlowCapAlpha[i] = comp[layers - 1 - i];
            }
            GlowCapRadius[layers] = GlowCapRadius[layers - 1] + PresConst.Snake.GlowFeatherPx;
            GlowCapAlpha[layers] = 0f;

            int segs = PresConst.Snake.CapSegments / 2;
            if (segs < 5) segs = 5;
            float dirLen = Mathf.Sqrt(dirOut.x * dirOut.x + dirOut.y * dirOut.y);
            float baseAng = (dirLen > 1e-5f ? Mathf.Atan2(dirOut.y, dirOut.x) : 0f) - Mathf.PI * 0.5f;
            float step = Mathf.PI / segs;

            // 中心半圆盘（半径 = 最内层边界，整片满 α）
            Color32 cIn = PresColor.WithAlpha(color, GlowCapAlpha[0]);
            for (int j = 0; j < segs; j++)
            {
                float a0 = baseAng + step * j;
                float a1 = a0 + step;
                p.Tri(tip,
                    new Vector2(tip.x + Mathf.Cos(a0) * GlowCapRadius[0], tip.y + Mathf.Sin(a0) * GlowCapRadius[0]),
                    new Vector2(tip.x + Mathf.Cos(a1) * GlowCapRadius[0], tip.y + Mathf.Sin(a1) * GlowCapRadius[0]),
                    cIn, cIn, cIn);
            }
            // 四条环带：内外半径的 α 都来自同一张剖面表（与条带逐顶点同值）
            for (int i = 0; i < layers; i++)
            {
                Color32 ca = PresColor.WithAlpha(color, GlowCapAlpha[i]);
                Color32 cb = PresColor.WithAlpha(color, GlowCapAlpha[i + 1]);
                float ra = GlowCapRadius[i];
                float rb = GlowCapRadius[i + 1];
                for (int j = 0; j < segs; j++)
                {
                    float a0 = baseAng + step * j;
                    float a1 = a0 + step;
                    float c0 = Mathf.Cos(a0);
                    float s0 = Mathf.Sin(a0);
                    float c1 = Mathf.Cos(a1);
                    float s1 = Mathf.Sin(a1);
                    p.QuadGrad(new Vector2(tip.x + c0 * ra, tip.y + s0 * ra),
                               new Vector2(tip.x + c1 * ra, tip.y + s1 * ra),
                               new Vector2(tip.x + c1 * rb, tip.y + s1 * rb),
                               new Vector2(tip.x + c0 * rb, tip.y + s0 * rb),
                               ca, ca, cb, cb);
                }
            }
        }

        /// <summary>蛇头：有角色皮肤整张头像覆盖，否则走程序化四层（与局内 Renderer.DrawSnakeBody 同一口径）。</summary>
        /// <param name="head">蛇头锚点（世界坐标）。**必须由调用方按值传入**，不要再读共享缓冲 _pts：
        /// 那是每帧、每条 lane 复用的临时数组，一旦被身体绘制的任何就地修改影响，头就会画到别人的位置。</param>
        private void DrawLaneHead(ArtPainter art, Lane lane, Vector2 head)
        {
            DrawLaneHead(art, lane, head, lane.HeadColor, lane.Main, Color.white);
        }

        /// <summary>
        /// 同上，但允许换头底色 / 强调色 / 皮肤贴图的色调：0 节（复活中）的蛇头用灰蓝幽灵色，
        /// 让人看见「他在这里」又不会被误读成活着（口径与底部成绩牌的「0 节」一致）。
        /// </summary>
        private void DrawLaneHead(ArtPainter art, Lane lane, Vector2 head, Color baseColor, Color accent, Color skinTint)
        {
            float hr = lane.Radius * GameConfig.HeadRadiusMul;

            Heads.Params hp = default(Heads.Params);
            hp.Center = head;
            hp.HeadingRad = LaneHeadHeading;   // 头朝正上方（原版 heading: -Math.PI / 2）
            hp.Radius = hr;
            hp.BaseColor = baseColor;
            hp.Accent = accent;
            hp.Detail = true;
            hp.Time = _time;
            hp.Open = 0f;
            hp.LookDirWorld = Vector2.zero;
            hp.Mistake = false;
            hp.Frozen = false;
            hp.IsPlayer = lane.IsPlayer;
            hp.ColorIndex = lane.ColorIndex;

            WebSixHeads.Draw(art, hp, lane.HeadStyle, skinTint);
        }

        /// <summary>首次突破一屏：顶部 20% 金色闪带（resultStage.js 531-558 行）。</summary>
        private void DrawBreakFlash(MeshPainter p, Rect view)
        {
            float f = _breakFlash;
            if (f <= 0f) return;
            float bandH = view.height * PresConst.Result.BreakBandRatio;
            if (bandH <= 0f) return;
            float top = view.yMax;
            float bottom = view.yMax - bandH;
            Color topColor = PresColor.WithAlpha(PresPalette.StageBreakFlash, PresConst.Result.BreakBandAlpha * f);
            Color bottomColor = PresColor.WithAlpha(PresPalette.StageBreakFlash, 0f);
            p.QuadGrad(new Vector2(view.xMin, bottom), new Vector2(view.xMax, bottom),
                       new Vector2(view.xMax, top), new Vector2(view.xMin, top),
                       bottomColor, bottomColor, topColor, topColor);
        }

        // ------------------------------------------------------------------
        // 文字标签（Mesh 画不了字：名次牌 / 刻度数字 / 「突破屏幕！」交给 UI 层）
        // ------------------------------------------------------------------

        /// <summary>
        /// 名次牌上、名字前面的「1P」/「2P」标识：**所有真人柱都有**（单人 1P 也标，AI 返回空串）——
        /// 底部成绩牌隐藏后，「你」和 7 个 AI 名字混在同一排大字里，1P/2P 是最快的辨识锚点。
        /// 文案走 <see cref="UiTexts.Player1Tag"/> / <see cref="UiTexts.Player2Tag"/>，与 HUD / 实时榜 / 准备页同一套。
        /// </summary>
        private static string SlotTagOf(Lane lane)
        {
            if (lane == null || !lane.IsPlayer) return string.Empty;
            if (lane.PlayerIndex == 0) return UiTexts.Player1Tag;
            if (lane.PlayerIndex == 1) return UiTexts.Player2Tag;
            return string.Empty;
        }

        /// <summary>
        /// 收集这一帧要画的屏幕文字（resultStage.js 465 行 drawHeadTag / 378 行 drawRuler / 531 行 drawScreenHUD）。
        /// 必须在 Tick（以及 ArenaPresenter 的相机应用）之后调用；只读，不改演出状态。
        /// </summary>
        public void CollectLabels(List<Label> outLabels)
        {
            if (outLabels == null) return;
            outLabels.Clear();
            // 验收读数每帧先清成 NaN（这一帧没画出来的柱子就不会留下上一帧的读数）
            for (int i = 0; i < _tagHeadTop.Length; i++)
            {
                _tagHeadTop[i] = float.NaN;
                _tagBlockTop[i] = float.NaN;
                _tagBoxW[i] = 0f;
            }
            if (!_active) return;

            float viewH = ViewHeight;
            float viewW = _viewW < 1f ? 1f : _viewW;

            // 1. 刻度数字：每 5 格（= 50 节）标一个「N 节」，靠右对齐（resultStage.js 390-406 行）
            float step = _unit * PresConst.Result.TickEverySegments;
            if (step > 0.0001f)
            {
                float upper = CenterWorldY + viewH * 0.5f;
                float lower = CenterWorldY - viewH * 0.5f;
                int maxK = Mathf.CeilToInt((_maxHeight + viewH * 2f) / step);
                for (int k = 5; k <= maxK; k += 5)
                {
                    float y = StageBaseY + k * step;
                    if (y > upper + step || y < lower - step) continue;
                    Label lab = new Label();
                    lab.Kind = LabelRuler;
                    lab.U = 1f - PresConst.Result.RulerTextPadX / viewW;
                    lab.V = MathUtil.Clamp01(0.5f + (y - CenterWorldY) / viewH);
                    lab.RightAligned = true;
                    lab.Text = Count(k * PresConst.Result.TickEverySegments) + " 节";
                    lab.SizePx = PresConst.Result.RulerTextSize;
                    lab.Color = PresPalette.StageRulerText;
                    lab.Capsule = false;
                    outLabels.Add(lab);
                }
            }

            // 2. 蛇头三行文字（resultStage.js 465-528 行 drawHeadTag 的三行版）：底部 8 张成绩牌已隐藏
            //    （ResultScreen.ShowBottomCards=false），柱顶这三行就是唯一的成绩读数。
            //    用户口径（2026-11-26）—— 三行竖排、各自居中：
            //        1名      名次行：第 1 名加 ★、金色；玩家自己亮绿；其余用本列主色；
            //        陛下蛇    名称行：白字（玩家亮绿），超长由 UiTexts.FitName 截断加「…」；
            //        253节    节数行：30px，比上面两行小一档。
            //      · 行距 = 字号 × TagLineHeightMul(1.15)：三块行盒上下相贴，整块高 112.7；
            //      · 整块贴在柱头（头圆上缘）正上方，最下一行与柱头留 HeadTagGapPx = 16px；
            //      · 每行宽度钳在「一个列距 − HeadTagColumnGap」以内 → 8 组包围盒的 x 区间两两不相交，
            //        「互不重叠」由几何保证（旧口径的一行 34px 牌宽要两个列距，才需要上下错层）。
            float hRank = HeadTagSize * TagLineHeightMul;
            float hName = HeadTagNameSize * TagLineHeightMul;
            float hLen = HeadTagLengthSize * TagLineHeightMul;
            float blockH = hRank + hName + hLen;
            // 三行文字不许压到顶部标题带（66px：标题 / 成绩 / 大魔王都在里面），留 6px 余量。
            float tagSafeTop = UiLayout.ResultTopH + 6f;
            float slot = _step > 0f ? _step : viewW * 0.5f;
            float maxLineW = slot - HeadTagColumnGap;
            if (maxLineW < HeadTagSize * 2f) maxLineW = HeadTagSize * 2f;
            for (int i = 0; i < _lanes.Count; i++)
            {
                Lane lane = _lanes[i];

                float headY;
                bool clamped = HeadDrawY(lane, out headY);

                // 被钳到牌面上沿的头一定在牌面上方（HeadDrawY 保证），不会再落进牌面；
                // 只有「没被钳、但头已经贴进牌面」的坏帧才跳过（正常帧不会发生）。
                if (!clamped)
                {
                    float headScreenY = viewH * 0.5f - (headY - CenterWorldY);
                    if (headScreenY > viewH - _bottomBandPx) continue;
                }

                bool first = lane.Rank == 1;
                string slotTag = SlotTagOf(lane);

                // 三行文案：名次 / 名称 / 节数。名次对 8 根柱子一视同仁，第 1 名只是多一个 ★。
                int shown = _phase == Phase.Hold ? lane.Length : Mathf.RoundToInt(lane.Height / _unit);
                string rankText = (first ? PresConst.Result.ChampionMark : string.Empty) + Count(lane.Rank) + "名";
                // 名称行：名字前面仍带 1P/2P 标识（8 根柱子混在一起时它是最快的辨识锚点，见 SlotTagOf）；
                // 名字先按「一行上限 − 前缀宽度」截断，保证整行（前缀 + 名字）不超过一个列距。
                string prefix = slotTag.Length > 0 ? slotTag + " " : string.Empty;
                string nameText = prefix
                    + UiTexts.FitName(lane.Name, maxLineW - EstimateTextWidth(prefix, HeadTagNameSize), HeadTagNameSize);
                string lenText = Count(shown) + "节";

                // 整块贴柱头正上方：柱头顶 = 头心往上一颗头半径（GameConfig.HeadRadiusMul）；
                // 最下一行与柱头留 16px。极端帧（柱头已顶到屏顶）宁可间隙小一点，也不把文字藏进标题带。
                float headTop = viewH * 0.5f - (headY - CenterWorldY) - lane.Radius * GameConfig.HeadRadiusMul;
                float blockTop = headTop - HeadTagGapPx - blockH;
                if (blockTop < tagSafeTop) blockTop = tagSafeTop;

                // 三行横向都居中在柱心；整组夹进安全区（本页首末列柱心在 408 / 1512，正常不触发）。
                float lineW = Mathf.Max(EstimateTextWidth(rankText, HeadTagSize),
                    Mathf.Max(EstimateTextWidth(nameText, HeadTagNameSize), EstimateTextWidth(lenText, HeadTagLengthSize)));
                if (lineW > maxLineW) lineW = maxLineW;
                float sx = lane.X + viewW * 0.5f;
                float lo = lineW * 0.5f + PresConst.Result.TagEdgePad;
                float hi = viewW - lineW * 0.5f - PresConst.Result.TagEdgePad;
                if (hi > lo) sx = MathUtil.Clamp(sx, lo, hi);

                // 颜色：名次行 第 1 名金 / 玩家亮绿 / 其余本列主色；名称行 玩家亮绿、其余白；
                // 节数行 主文字色 0.92（比名称暗一档，读作次级读数）。
                Color rankColor = first ? PresPalette.StageTagGold
                    : (lane.IsPlayer ? SelfTagColor : PresColor.Hex(lane.ColorHex));
                Color nameColor = lane.IsPlayer ? SelfTagColor : UiArt.TextPrimary;
                Color lenColor = UiKit.Alpha(UiArt.TextPrimary, 0.92f);

                // 三块行盒上下相贴 → 行距恰好 = 字号 × 1.15。文字永远在柱头顶上方（不再有胶囊底分支）：
                // 底部牌隐藏后，文字压到柱子上就等于把柱子盖住，用户明确要求文字不许与柱子重叠。
                float y = blockTop;
                AddHeadLine(outLabels, rankText, HeadTagSize, rankColor, sx, y, hRank, viewW, viewH);
                y += hRank;
                AddHeadLine(outLabels, nameText, HeadTagNameSize, nameColor, sx, y, hName, viewW, viewH);
                y += hName;
                AddHeadLine(outLabels, lenText, HeadTagLengthSize, lenColor, sx, y, hLen, viewW, viewH);

                // 验收读数（改版日志用；不参与绘制）
                _tagHeadTop[i] = headTop;
                _tagBlockTop[i] = blockTop;
                _tagBoxW[i] = lineW;
            }

            // 3. 「突破屏幕！」（resultStage.js 535-558 行）
            if (_breakFlash > 0f)
            {
                float ty = Mathf.Max(PresConst.Result.BreakTextTopMin, viewH * PresConst.Result.BreakTextTopRatio);
                Label lab = new Label();
                lab.Kind = LabelBreak;
                lab.U = 0.5f;
                lab.V = MathUtil.Clamp01(1f - ty / viewH);
                lab.RightAligned = false;
                lab.Text = PresConst.Result.BreakText;
                lab.SizePx = PresConst.Result.BreakTextSize;
                lab.Color = PresColor.WithAlpha(PresPalette.StageBreakText, _breakFlash);
                lab.Capsule = true;
                outLabels.Add(lab);
            }
        }

        /// <summary>整数转字符串（结算页每秒几十次，够用即可）。</summary>
        private static string Count(int v)
        {
            return v.ToString();
        }

        /// <summary>
        /// 往 outLabels 里塞一行柱顶文字（三行共用）：U 取柱心、V 取**行盒中心**，
        /// 行盒高由调用方给（= 字号 × <see cref="TagLineHeightMul"/>），UI 层照这个高度摆 Text，
        /// 三块行盒上下相贴 → 视觉行距就是 1.15 倍字号。
        /// </summary>
        private static void AddHeadLine(List<Label> outLabels, string text, int size, Color color,
            float centerX, float top, float height, float viewW, float viewH)
        {
            Label lab = new Label();
            lab.Kind = LabelHeadTag;
            lab.U = MathUtil.Clamp01(centerX / viewW);
            lab.V = MathUtil.Clamp01(1f - (top + height * 0.5f) / viewH);
            lab.RightAligned = false;
            lab.Text = text;
            lab.SizePx = size;
            lab.Color = color;
            lab.Capsule = false;
            outLabels.Add(lab);
        }

        /// <summary>
        /// 诊断（只读，不改演出状态）：把这一帧 8 根柱子三行文字的验收读数写进 outVals ——
        /// 每根柱子 4 个值：<c>[0]</c> 柱头顶屏幕 y、<c>[1]</c> 三行整块上沿屏幕 y、
        /// <c>[2]</c> 整块最大行宽、<c>[3]</c> 最下一行（节数）行盒下沿与柱头顶的间隙。
        /// 这一帧没画出来的柱子 4 个值全是 <c>NaN</c>。验收口径：间隙 ≥ <see cref="HeadTagGapPx"/>，
        /// 且 8 组包围盒两两不重叠（行宽钳在一个列距以内保证）。
        /// </summary>
        public void CollectHeadTagRows(float[] outVals)
        {
            if (outVals == null) return;
            for (int i = 0; i < outVals.Length; i++) outVals[i] = float.NaN;
            float blockH = (HeadTagSize + HeadTagNameSize + HeadTagLengthSize) * TagLineHeightMul;
            int n = _lanes.Count;
            for (int i = 0; i < n && i * 4 + 3 < outVals.Length; i++)
            {
                float headTop = _tagHeadTop[i];
                if (float.IsNaN(headTop) || float.IsNaN(_tagBlockTop[i])) continue;
                outVals[i * 4 + 0] = headTop;
                outVals[i * 4 + 1] = _tagBlockTop[i];
                outVals[i * 4 + 2] = _tagBoxW[i];
                // 屏幕 y 向下：整块下沿 = 上沿 + 块高，间隙 = 柱头顶 − 整块下沿（正数 = 文字在柱头上方）。
                outVals[i * 4 + 3] = headTop - (_tagBlockTop[i] + blockH);
            }
        }

        /// <summary>按字号估算单个字符宽度（名次牌横向夹取 / 名字截断用；中文按 1 个字号，ASCII 按 0.56）。</summary>
        private static float CharWidth(char c, int size)
        {
            if (c == '·' || c == '…' || c == PresConst.Result.ChampionMark[0]) return size * 0.72f;
            if (c < 128) return size * (c == ' ' ? 0.32f : 0.56f);
            return size;
        }

        /// <summary>按字号估算整串文字宽度。</summary>
        private static float EstimateTextWidth(string s, int size)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            float w = 0f;
            for (int i = 0; i < s.Length; i++) w += CharWidth(s[i], size);
            return w;
        }

    }
}
