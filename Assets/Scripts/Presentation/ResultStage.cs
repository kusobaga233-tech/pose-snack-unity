using System.Collections.Generic;
using UnityEngine;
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
        /// 被钳到记分牌上沿的蛇头与牌面上沿之间的空隙（× 蛇身半径）：
        /// 保证整个头都在牌面上方可见，同时露出的那截短柱不会被头完全盖住。
        /// </summary>
        private const float ClampedHeadGapMul = 0.75f;

        /// <summary>被钳制的头下方「示意短柱」的最大高度（× 蛇身半径）：读作「身体继续往下、被牌面截断」。</summary>
        private const float ClampedStubMul = 1.15f;

        /// <summary>被钳制的头名次牌字号上限（同一水平线上可能并排 8 个，不能按列距撑满）。</summary>
        private const int ClampedTagSizeCap = 13;

        /// <summary>0 节（复活中）蛇头的灰蓝色：既让人看见「他在这里」，又不会被误读成还活着。</summary>
        private static readonly Color DeadHeadColor = PresColor.Rgba(148, 164, 178, 1f);
        private static readonly Color DeadAccentColor = PresColor.Rgba(104, 120, 134, 1f);
        private static readonly Color DeadSkinTint = PresColor.Rgba(150, 158, 170, 1f);
        private static readonly Color DeadMarkColor = PresColor.Rgba(150, 210, 235, 1f);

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

            /// <summary>角色皮肤 id（null = 走程序化头）。</summary>
            public string SkinId;

            /// <summary>本局分到的蛇头造型 key（玩家 / 关掉造型开关时为 null）。</summary>
            public string HeadStyle;

            /// <summary>主色（皮肤角色用皮肤主色，否则用世界层发的颜色）。</summary>
            public Color Main;

            /// <summary>蛇头底色（程序化头 / 皮肤缺失时的兜底）。</summary>
            public Color HeadColor;

            /// <summary>AI 彩色头底的索引（玩家 / 皮肤角色为 -1）。</summary>
            public int ColorIndex;

            /// <summary>身体渐变（玩家四段 / AI 单色派生）。</summary>
            public ColorRamp Body;
        }

        private RoundResult _result;
        private GameWorld _world;
        private readonly List<Lane> _lanes = new List<Lane>(PresConst.Result.Columns);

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

        /// <summary>列距占屏宽的比例（恒 0.60，与 resultStage.js 58 行 laneSpan 一致）。</summary>
        public float LaneSpan { get { return PresConst.Result.LaneSpan; } }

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
                lane.ColorHex = row.Color;
                lane.Name = row.Name;
                lane.SkinId = _world != null ? _world.SkinIdOf(row.Id) : null;
                lane.HeadStyle = row.HeadStyle;
                lane.Seed = i * 1.73f;

                Color main = PresColor.Hex(row.Color);
                ColorRamp ramp;
                int colorIndex = PresColor.AiColorIndex(row.Color);
                if (!string.IsNullOrEmpty(lane.SkinId) && SkinCatalog.Contains(lane.SkinId))
                {
                    // 有角色皮肤：主色与身体渐变都改用角色主色，否则会像"两个角色拼起来"
                    main = SkinCatalog.BodyColorOf(lane.SkinId);
                    ramp = ColorRamp.Ai(main);
                    colorIndex = -1;
                }
                else if (row.IsPlayer)
                {
                    ramp = ColorRamp.Player(row.PlayerIndex);
                }
                else
                {
                    ramp = ColorRamp.Ai(main);
                }

                lane.Main = main;
                lane.Body = ramp;
                lane.HeadColor = PresColor.Lighten(main, PresConst.Snake.HeadLighten);
                lane.ColorIndex = colorIndex;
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
            // HeadAnchorFromTop，起跑线按 HorizonRestLift 落在屏幕 24% 处（正好在底部成绩牌 176px 上方），
            // 两条线之间只剩 (1 - 0.22 - 0.24) 屏高，所以每节像素 = 视野 × 0.54 / 最长节数。
            if (FitToScreen)
            {
                float fitUnit = viewH * (1f - PresConst.Result.HeadAnchorFromTop - PresConst.Result.HorizonRestLift) / maxLen;
                if (_unit > fitUnit) _unit = fitUnit;
            }

            // 列心几何：总跨度 = 屏宽 x laneSpan，整体水平居中（resultStage.js 166-170 行）
            float spanPct = MathUtil.Clamp(PresConst.Result.LaneSpan, PresConst.Result.LaneSpanMin, PresConst.Result.LaneSpanMax);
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

        /// <summary>静止镜头（贴着起跑线）：地平线落在屏幕 76% 处，见 PresConst.Result.HorizonRestLift。</summary>
        private float RestCameraY()
        {
            return StageBaseY + ViewHeight * (0.5f - PresConst.Result.HorizonRestLift);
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

            DrawSky(p, view);
            DrawStars(p, view);

            DrawRuler(p, view);
            DrawGround(p);
            DrawSnakes(art);

            DrawBreakFlash(p, view);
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
        /// 这一帧某个 lane 的蛇头画在哪个世界 y。A 口径（FitToScreen=false）下短蛇的柱体落在画面下方，
        /// 头会被底部成绩牌整条盖住 —— 那种情况把头钳到牌面上沿（返回 true），让人看得见「这个人在这里」；
        /// 头够高就按真实高度画（返回 false）。DrawSnakes 与 CollectLabels 必须共用这一份判断，
        /// 否则名次牌会和头错位。
        /// </summary>
        private bool HeadDrawY(Lane lane, out float drawY)
        {
            float realY = StageBaseY + lane.Height;
            float minY = BottomBandTopWorldY() + lane.Radius * GameConfig.HeadRadiusMul
                + lane.Radius * ClampedHeadGapMul;
            if (realY >= minY)
            {
                drawY = realY;
                return false;
            }
            drawY = minY;
            return true;
        }

        /// <summary>
        /// 被钳到记分牌上沿的头下方那截「示意短柱」+ 牌面上沿的断面刻度。
        /// 它只表示「身体从这里往下、被牌面裁掉了」，**不是真实高度** —— 真实节数看正下方的成绩牌。
        /// dead = 0 节的灰蓝配色。
        /// </summary>
        private void DrawClampedStub(MeshPainter p, Lane lane, float headY, bool dead)
        {
            float r = lane.Radius;
            float bandTop = BottomBandTopWorldY();
            Color main = dead ? DeadMarkColor : lane.Main;

            // 1) 短柱：上宽下窄、上实下淡（上端藏在蛇头轮廓里，观众看到的是头下方那一小截）
            float top = headY - r * GameConfig.HeadRadiusMul * 0.45f;
            float bottom = bandTop - 1f;
            float maxLen = r * ClampedStubMul;
            if (top - bottom > maxLen) top = bottom + maxLen;
            if (top - bottom >= 2f)
            {
                _pts[0] = new Vector2(lane.X, top);
                _pts[1] = new Vector2(lane.X, (top + bottom) * 0.5f);
                _pts[2] = new Vector2(lane.X, bottom);
                _half[0] = r * 0.62f;
                _half[1] = r * 0.46f;
                _half[2] = r * 0.30f;
                _cols[0] = PresColor.WithAlpha(main, dead ? 0.40f : 0.80f);
                _cols[1] = PresColor.WithAlpha(main, dead ? 0.28f : 0.58f);
                _cols[2] = PresColor.WithAlpha(main, dead ? 0.16f : 0.34f);
                p.StripGrad(_pts, 3, _half, _cols);
            }

            // 2) 断面刻度：三道短横线压在牌面上沿（"被钳制"的识别点，和真实高度区分开）
            float dashY = bandTop + 4f;
            float w = r * 2.1f;
            Color32 dash = PresColor.WithAlpha(main, dead ? 0.45f : 0.90f);
            p.Rect(lane.X - w * 0.50f, dashY - 1.5f, lane.X - w * 0.26f, dashY + 1.5f, dash);
            p.Rect(lane.X - w * 0.10f, dashY - 1.5f, lane.X + w * 0.10f, dashY + 1.5f, dash);
            p.Rect(lane.X + w * 0.26f, dashY - 1.5f, lane.X + w * 0.50f, dashY + 1.5f, dash);
        }

        /// <summary>
        /// 逐条生成竖直蛇身，复用局内的身体 / 蛇头绘制（resultStage.js 428-462 行）。
        /// A 口径（FitToScreen=false）下短蛇的头会落到画面下方、被底部成绩牌盖住：那种 lane 不画真实
        /// 蛇身（真实高度整条都在牌面以下，画了也看不见），改成「头钳到牌面上沿 + 一截被截断的短柱 +
        /// 断面刻度」，让人看得见「这个人在这里」。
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

                // 0 节（复活倒计时中）：原版在 StageBaseY 画一根 6px 灰色标记。A 口径下 StageBaseY
                // 整条都在记分牌后面，那个标记在结算页上完全看不见（用户读到的就是「少了一个人」），
                // 所以同样搬到牌面上沿，画成灰蓝色的「幽灵头」。
                if (lane.Height < 8f)
                {
                    if (clamped)
                    {
                        DrawClampedStub(art.Painter, lane, headY, true);
                        DrawLaneHead(art, lane, clampHead, DeadHeadColor, DeadAccentColor, DeadSkinTint);
                    }
                    else
                    {
                        art.Painter.Rect(lane.X - r * 0.5f, StageBaseY, lane.X + r * 0.5f,
                            StageBaseY + 6f, PresPalette.StageDeadMark);
                    }
                    continue;
                }

                if (clamped)
                {
                    DrawClampedStub(art.Painter, lane, headY, false);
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

                DrawLaneBody(art.Painter, lane, n);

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
        private void DrawLaneBody(MeshPainter p, Lane lane, int n)
        {
            float r = lane.Radius;

            // 0. 细分一次：原版是 canvas 二次曲线，这里不细分扭动时外缘是一条条弦 → 真机"扭动有锯齿"
            n = SubdivideLane(n);
            if (n < 2) return;

            // 条带是四边形，头尾不会自己收圆；原版 stroke + lineCap:round 两端是圆的，
            // 不补圆盘就会在"身体与头重叠处"看到外发光的直角。
            // 尾端补圆盘即可；**头端不能补圆盘**：外发光半径（R + GlowExtra/2）比蛇头还宽
            // （蛇头只有 R × HeadRadiusMul = 1.12R），补圆盘会在蛇头上半圈外面再套一圈身体色，
            // 就是"一截重复色块"。头端改成把顶端约一个头的长度同时收窄 + 淡出，收口藏进蛇头轮廓里，
            // 既没有直角的两条亮边，也没有多出来的色块。
            float glowR = r + PresConst.Snake.GlowExtra * 0.5f;
            Color32 glowC = PresColor.WithAlpha(lane.Main, PresConst.Snake.GlowAlpha);
            float hr = r * GameConfig.HeadRadiusMul;
            float spacing = PresConst.Result.PointGap * 0.5f;          // SubdivideLane 之后点距
            int taperPts = Mathf.RoundToInt(hr * 1.4f / Mathf.Max(1f, spacing));
            if (taperPts < 1) taperPts = 1;
            if (taperPts > n / 2) taperPts = n / 2;
            for (int i = 0; i < n; i++)
            {
                float t = i >= taperPts ? 1f : (float)i / taperPts;
                float ease = t * t;                                     // 平方：贴着蛇头收得更快
                _half[i] = glowR * (0.2f + 0.8f * ease);
                _cols[i] = PresColor.WithAlpha(lane.Main, PresConst.Snake.GlowAlpha * ease);
            }
            p.StripGrad(_pts, n, _half, _cols);
            p.Disc(_pts[n - 1], glowR, PresConst.Snake.CapSegments, glowC);

            // 2. 深色描边（卡通硬边）+ 圆头圆尾
            float outlineR = r + PresConst.Snake.OutlineExtra * 0.5f;
            p.Strip(_pts, n, outlineR, PresPalette.SnakeOutline);
            p.Disc(_pts[n - 1], outlineR, PresConst.Snake.CapSegments, PresPalette.SnakeOutline);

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
                _colsRidge[i] = PresColor.Mix(body, Color.white, PresConst.Snake.HighlightAlpha);
                _half[i] = r;
            }
            p.StripGradRidge(_pts, n, _half, _cols, _colsRidge,
                PresConst.Snake.HighlightOffset, PresConst.Snake.HighlightWidth);
            // 圆头圆尾（原型 lineCap = round）
            p.Disc(_pts[n - 1], r * 0.98f, PresConst.Snake.CapSegments, lane.Body.Eval(1f));

            // 4. 背脊鳞纹（render.js 569-592 行）：隔一点一道小弧，读作"立起来的活蛇"
            for (int i = 3; i < n - 1; i += 2)
            {
                float t = (float)i / (n - 1);
                float fade = Mathf.Sin(t * Mathf.PI * 0.9f);
                if (fade <= 0.06f) continue;
                Vector2 a = _pts[i - 1];
                Vector2 b = _pts[i + 1];
                float ang = Mathf.Atan2(b.y - a.y, b.x - a.x);
                float alpha = (0.16f + 0.16f * 0.2f) * fade;
                p.Arc(_pts[i], r * 0.55f, r * 0.2f, -Mathf.PI * 0.6f, Mathf.PI * 0.6f, 6, ang,
                    PresColor.WithAlpha(PresPalette.StageScaleRidge, alpha));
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
            hp.HeadingRad = -Mathf.PI * 0.5f;   // 头朝正上方（原版 heading: -Math.PI / 2）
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

            bool skinDrawn = false;
            if (!string.IsNullOrEmpty(lane.SkinId))
            {
                // 贴图脸朝 +x，世界 y 向上：旋转 +90 度让它朝上（与局内 -heading 同一口径）
                skinDrawn = art.PushSpriteSized(ArenaArt.Keys.Skin(lane.SkinId), head, Mathf.PI * 0.5f,
                    PresConst.Snake.SkinHeadSizeMul * hr, 1f, skinTint);
            }
            // 没有皮肤：走程序化四层。原版 resultStage.js 71-76 行把 row.headStyle 原样带进假蛇
            // （搞怪头 / 大板牙 / 霓虹…在比高蛇柱顶端逐条不同），这里同样按本局分到的造型画。
            if (!skinDrawn) Heads.Draw(art, hp, lane.HeadStyle);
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
        /// 收集这一帧要画的屏幕文字（resultStage.js 465 行 drawHeadTag / 378 行 drawRuler / 531 行 drawScreenHUD）。
        /// 必须在 Tick（以及 ArenaPresenter 的相机应用）之后调用；只读，不改演出状态。
        /// </summary>
        public void CollectLabels(List<Label> outLabels)
        {
            if (outLabels == null) return;
            outLabels.Clear();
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

            // 2. 蛇头名次牌（resultStage.js 465-528 行）：名次 + 名字 + 节数，8 条都要带名字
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
                float aboveY = headY + lane.Radius * PresConst.Result.TagAboveMul;
                float aboveScreenY = viewH * 0.5f - (aboveY - CenterWorldY);
                float safeTop = Mathf.Max(PresConst.Result.TagSafeTopMin, viewH * PresConst.Result.TagSafeTopRatio);
                bool below = aboveScreenY < safeTop;
                float tagY = below ? headY - lane.Radius * PresConst.Result.TagBelowMul : aboveY;

                // 被钳的头可能 8 个并排在同一条水平线上：改用紧凑文案 + 小字号，
                // 名次留给正下方的成绩牌（那里名次 / 名字 / 节数三样都有）。
                bool compact = clamped || (_step > 0f && _step < PresConst.Result.TagCompactStep);
                int shown = _phase == Phase.Hold ? lane.Length : Mathf.RoundToInt(lane.Height / _unit);

                int cap = clamped ? ClampedTagSizeCap
                    : (compact ? PresConst.Result.TagSizeCapCompact
                        : (first ? PresConst.Result.TagSizeCapChampion : PresConst.Result.TagSizeCapNormal));
                int size = _step > 0f
                    ? Mathf.Clamp(Mathf.RoundToInt(_step * PresConst.Result.TagSizeRatio), PresConst.Result.TagSizeMin, cap)
                    : cap;
                if (size > cap) size = cap;

                string prefix;
                string suffix;
                if (clamped)
                {
                    prefix = first ? PresConst.Result.ChampionMark + " " : string.Empty;
                    suffix = " · " + Count(shown);
                }
                else if (compact)
                {
                    // 原版文案：紧凑「★1·16」/ 常规「★ 1 名 · 155 节」（resultStage.js 503-505 行），
                    // 这里把名字插在名次与节数之间：「★1·AI 5·16」
                    prefix = (first ? PresConst.Result.ChampionMark : string.Empty) + Count(lane.Rank) + "·";
                    suffix = "·" + Count(shown);
                }
                else
                {
                    prefix = (first ? PresConst.Result.ChampionMark + " " : string.Empty)
                        + Count(lane.Rank) + " 名 · ";
                    suffix = " · " + Count(shown) + " 节";
                }

                // 名字宽度按列距钳住（冠军牌略宽）：长名字截断成「…」，绝不允许压到隔壁 lane 的牌上。
                float slot = _step > 0f ? _step : viewW * 0.5f;
                float maxW = slot * (clamped ? 0.92f : (first ? 1.50f : 1.15f));
                float nameBudget = maxW - EstimateTextWidth(prefix + suffix, size);
                string name = UiTexts.FitName(lane.Name, nameBudget, size);
                string text = prefix + name + suffix;

                // 标签横向夹进安全区（宽屏首列在 20% 处，不会触发）
                float tw = EstimateTextWidth(text, size);
                float sx = lane.X + viewW * 0.5f;
                float lo = tw * 0.5f + PresConst.Result.TagEdgePad;
                float hi = viewW - tw * 0.5f - PresConst.Result.TagEdgePad;
                if (hi > lo) sx = MathUtil.Clamp(sx, lo, hi);

                Label lab = new Label();
                lab.Kind = LabelHeadTag;
                lab.U = MathUtil.Clamp01(sx / viewW);
                lab.V = MathUtil.Clamp01(0.5f + (tagY - CenterWorldY) / viewH);
                lab.RightAligned = false;
                lab.Text = text;
                lab.SizePx = size;
                lab.Color = first ? PresPalette.StageTagGold : PresColor.Hex(lane.ColorHex);
                lab.Capsule = below;
                outLabels.Add(lab);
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
