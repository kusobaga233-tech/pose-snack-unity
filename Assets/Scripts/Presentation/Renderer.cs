using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 渲染侧「画头朝向」的一阶低通（每条蛇一份状态；2026-11-30 修「AI 蛇头小幅度高频摇摆」）。
    ///
    /// 为什么需要（根因已确诊，证据见 art-bake/ai-wobble/analysis.md 与 samples-runA.tsv）：
    /// AI 每 83 ms（12 Hz）才更新一次指令角，两次决策之间朝向被**零阶保持**冻住；而蛇头对指令是
    /// "够得着就一帧对齐"（≤ ωmax·dt = 3.64°/帧）⇒ 每 5 帧里 3 帧完全静止、2 帧满舵脉冲，
    /// 肉眼读到的就是头部 12 Hz、3~4° 的脉冲式摇摆（台阶 p90 3.63°、零转动帧 56%、角速度 RMS 123°/s）。
    ///
    /// 为什么只在渲染侧：<see cref="PoseSnake.Core.Snake.Heading"/> 参与转向限幅 / 碰撞 / 相机注视 /
    /// 名次判定，改它等于改玩法。本类只产出"画头用"的角度（<c>DrawSnakeBodyPass</c> 里赋给
    /// <see cref="Heads.Params.HeadingRad"/> 与皮肤头像的旋转角），模拟侧的字段一个字节都不写 ——
    /// 同一随机种子的坐标序列改前改后逐帧完全相同（tools/ai-wobble 的 samples-*-all.tsv diff = 0）。
    ///
    /// 传递函数（帧率无关的一阶低通，α = 1 − e^(−dt/τ)，**不是** Lerp(a, target, k·dt) 那种近似）：
    /// |H(f)| = 1/√(1+(2πfτ)²)，τ = 0.08 s ⇒ 12 Hz 处 0.164，3.6° 的台阶压到 0.6°。
    /// 角度一律用 <see cref="MathUtil.NormAngle"/> 的最短弧差，跨 ±180° 不会反向甩一圈。
    /// 代价：转向时头滞后 ≈ τ·ω（60°/s 时 4.8°，满舵 218°/s 时 17.4°），读感是"头比脖子软一档"。
    /// </summary>
    internal sealed class HeadViewSmooth
    {
        /// <summary>
        /// 平滑后的画头朝向（弧度，与 <see cref="PoseSnake.Core.Snake.Heading"/> 同口径：模拟空间、y 向下）。
        /// 只有 <c>DrawSnakeBodyPass</c> 读它；<c>Snake.Heading</c> 保持原值。
        /// </summary>
        public float Angle;

        /// <summary>false = 下一次推进直接对齐目标（出生 / 死亡 / 复活 / 传送 / 冻结切换 / 结算 / 断帧 / 时钟回退）。</summary>
        private bool _valid;

        /// <summary>上一次推进用的帧时钟（秒；ArenaPresenter 的 _time。同一帧重画两次时第二次 dt = 0）。</summary>
        private float _time;

        /// <summary>上一次是否处于静止保护期（Frozen 的上升沿 / 下降沿都复位）。</summary>
        private bool _frozen;

        /// <summary>上一次是否已经进入结算（world.IsFinished 的翻转都复位）。</summary>
        private bool _finished;

        /// <summary>上一次的头位置（模拟坐标；传送检测用）。</summary>
        private Vector2 _head;

        /// <summary>
        /// 推进一帧并返回**画头**用的角度（rad）。目标角 = <c>snake.Heading</c>（只读，绝不写回）。
        /// dt = time − 上一帧 time；dt ≤ 0（暂停 / 同一帧重画 / 帧时钟没动）既不推进也不复位 ——
        /// 暂停时头就停在暂停那一刻的角度上，不会因为"这一帧没有时间"而跳回模拟朝向。
        /// </summary>
        public float Step(float time, float target, Vector2 head, bool alive, bool frozen, bool finished)
        {
            // 死亡：把状态标成"未建立"并停在最后一次读到的朝向。复活首帧 _valid = false ⇒ 无论其它条件
            // 是否命中都直接对齐目标 —— 这就是"死亡→复活那一帧不许从旧角度甩过来"的落点。
            if (!alive)
            {
                Angle = target;
                _valid = false;
                _time = time;
                _frozen = frozen;
                _finished = finished;
                _head = head;
                return Angle;
            }

            float dt = time - _time;
            bool snap = !_valid
                || frozen != _frozen                        // 冻结开始 / 结束：冻结期朝向直接跟输入，结束那帧必须对齐
                || finished != _finished                    // 进入 / 离开结算：舞台切走再切回，不能从上一段轨迹甩过来
                || dt < 0f                                  // 帧时钟回退（新一局 / 世界重启）
                || dt > PresConst.Snake.HeadViewResetGapSec // 断帧过久（复活倒计时 / 结算 / 长时间被剔除）
                || (head - _head).sqrMagnitude
                    > PresConst.Snake.HeadViewTeleportDist * PresConst.Snake.HeadViewTeleportDist; // 瞬移

            if (snap)
            {
                Angle = target;
                _valid = true;
            }
            else if (dt > 0f)
            {
                float a = 1f - Mathf.Exp(-dt / PresConst.Snake.HeadViewTauSec);
                Angle = MathUtil.NormAngle(Angle + MathUtil.NormAngle(target - Angle) * a);
            }

            _time = time;
            _frozen = frozen;
            _finished = finished;
            _head = head;
            return Angle;
        }
    }

    /// <summary>
    /// 调试可视化开关「显示碰撞盒」（设置面板里的那一项，默认**关**）。
    /// 玩法职责：
    ///   · 唯一状态是 <see cref="Enabled"/>；首次读时从 <c>PlayerPrefs.poseSnakeShowHitbox</c>（缺省 0）读一次，
    ///     之后只在设置面板切换时写盘 —— 渲染层每帧只读一个 static bool，不碰 PlayerPrefs；
    ///   · 关着时 <see cref="ArenaRenderer.DrawHitboxes"/> 在入口直接 return：**一个顶点都不提交、一次都不遍历**；
    ///   · 它不属于玩法：不改任何碰撞判定 / 半径 / 死亡流程，只读蛇的节位置与半径。
    /// </summary>
    public static class HitboxDebug
    {
        /// <summary>存档键（用户口径：poseSnakeShowHitbox，缺省 0 = 关）。</summary>
        public const string PrefKey = "poseSnakeShowHitbox";

        private static bool _loaded;
        private static bool _enabled;

        /// <summary>是否画出碰撞盒描边（默认关；首次访问读存档）。</summary>
        public static bool Enabled
        {
            get
            {
                if (!_loaded) Reload();
                return _enabled;
            }
            set
            {
                bool changed = !_loaded || _enabled != value;
                _loaded = true;
                _enabled = value;
                if (!changed) return;
                PlayerPrefs.SetInt(PrefKey, value ? 1 : 0);
                PlayerPrefs.Save();
                Debug.Log("[Debug] 碰撞盒显示：" + (value ? "开" : "关") + "（存档键 " + PrefKey + "）");
            }
        }

        /// <summary>从存档重读一次（启动 / 自动化取证用；正常路径不需要调）。</summary>
        public static void Reload()
        {
            _loaded = true;
            _enabled = PlayerPrefs.GetInt(PrefKey, 0) != 0;
        }
    }

    /// <summary>
    /// 世界内容绘制：食物 / 道具 / 蛇（身体三层 + 蛇头 + 状态环）。
    /// 玩法职责（逐条对应 render.js）：
    ///   · 食物是"带表情的小圆脸"：6 色 × 5 表情，半径 24，金果半径 ×1.22 + 皇冠 + 瞪眼，全部先问素材再走程序化；
    ///     绘制顺序按 FoodEntry.Id 升序（稳定：食物池是尾元素填补删除，按下标画会每帧换层次）；
    ///   · 道具是"深色实心圆盘（Ø48）+ 白描边 + 类型色图标"，与食物在形状上区分（脸 vs 符号）；
    ///     盘是纯程序化绘制（没有虚线环、不依赖 PNG），只有图标走素材 / 兜底色点；
    ///   · 蛇身是**连续路径网格**（不是一节一个圆点）：发光描边 + 主体四段渐变 + 内部高光；
    ///     内部高光与亮度脉冲都**烘进主体条带的顶点色 / 半宽**（不再叠半透明层，见 DrawSnakeBody 注释），
    ///     玩家四段渐变、AI 单色派生；头比身体粗 12%（GameConfig.HeadRadiusMul）；
    ///   · 视口裁剪与 LOD 照搬原型：食物 70 外扩、道具 90 外扩、AI 蛇 1000 内画细节；
    ///   · 全部图元都进同一个 MeshPainter（1 个 draw call），临时数组一律成员复用、每帧不 new。
    /// </summary>
    public sealed class ArenaRenderer
    {
        private readonly SnakeSkin[] _skins = new SnakeSkin[GameConfig.Round.TotalPlayers];
        /// <summary>
        /// 每条蛇一份「画头朝向」低通状态（<see cref="HeadViewSmooth"/>）。构造时分配一次，之后每帧只写不改大小。
        /// 数组下标就是 snake.Id（GameWorld 的座位号 0~TotalPlayers-1）。
        /// </summary>
        private readonly HeadViewSmooth[] _headView = new HeadViewSmooth[GameConfig.Round.TotalPlayers];

        // 下面这一组缓冲全部按**细分后**的点数上限开（2 × 采样上限）：旧实现按采样上限开，
        // 于是长度超过 ~120 节的蛇在 SubdividePath 里被截断、只画前半身。见 PresConst.Snake.MaxSubdividedPoints。
        private readonly Vector2[] _pts = new Vector2[PresConst.Snake.MaxSubdividedPoints];
        /// <summary>折线重采样用的临时缓冲（Catmull-Rom 细分，消掉弯道外缘的多边形棱角）。</summary>
        private readonly Vector2[] _ptsSmooth = new Vector2[PresConst.Snake.MaxSubdividedPoints];
        private readonly float[] _tsSmooth = new float[PresConst.Snake.MaxSubdividedPoints];
        /// <summary>细分后的采样下标（与 _ts 同步；亮度脉冲按它取每节的 pulse，**不许和 _pts 脱节**）。</summary>
        private readonly int[] _idxSmooth = new int[PresConst.Snake.MaxSubdividedPoints];
        private readonly float[] _ts = new float[PresConst.Snake.MaxSubdividedPoints];
        private readonly Color32[] _cols = new Color32[PresConst.Snake.MaxSubdividedPoints];
        /// <summary>主体条带内部高光脊的逐点颜色（与 _cols 同一份网格，见 MeshPainter.StripGradRidge）。</summary>
        private readonly Color32[] _colsRidge = new Color32[PresConst.Snake.MaxSubdividedPoints];
        /// <summary>
        /// 并集墨层（蛇的深色轮廓）的逐点颜色：**不透明**的预合成色，见 PresConst.Snake.InkBase。
        /// 它与 _cols / _half 同步算一次，之后按段拷进 _inkTail 供 MeshPainter 使用。
        /// </summary>
        private readonly Color32[] _ink = new Color32[PresConst.Snake.MaxSubdividedPoints];
        private readonly float[] _half = new float[PresConst.Snake.MaxSubdividedPoints];
        private readonly int[] _idx = new int[PresConst.Snake.MaxSubdividedPoints];
        /// <summary>
        /// "身体段"（拆段后从第 leadEnd 个点画到尾巴）的点列缓冲。
        /// 为什么不直接传偏移给 MeshPainter：Strip / StripGradRidge 的签名只接受"从 [0] 开始的点列"，
        /// 而 MeshPainter 不归本文件管。每帧拷 ≤ MaxSubdividedPoints 个元素，零分配、与整帧顶点量相比可忽略。
        /// </summary>
        private readonly Vector2[] _ptsTail = new Vector2[PresConst.Snake.MaxSubdividedPoints];
        private readonly float[] _halfTail = new float[PresConst.Snake.MaxSubdividedPoints];
        private readonly Color32[] _colsTail = new Color32[PresConst.Snake.MaxSubdividedPoints];
        private readonly Color32[] _colsRidgeTail = new Color32[PresConst.Snake.MaxSubdividedPoints];
        private readonly Color32[] _inkTail = new Color32[PresConst.Snake.MaxSubdividedPoints];
        /// <summary>
        /// 光晕尾端圆盖的"半径 → 合成 α"表（内 → 外），见 <see cref="DrawGlowCap"/>。
        /// 每帧复用（8 条蛇 × 6 项），不分配。
        /// </summary>
        private readonly float[] _capRadius = new float[PresConst.Snake.GlowLayers + 2];
        private readonly float[] _capAlpha = new float[PresConst.Snake.GlowLayers + 2];
        /// <summary>
        /// 光晕的逐点**宽度系数**（曲率限宽 × 头端收窄）与**α 系数**（曲率淡出 × 头端淡出）。
        /// 四条光晕层共用这一份系数 ⇒ 层与层仍然严格同心（同一组法线、同一组比例），
        /// 只是每一层的半宽都乘同一个 s_i；见 <see cref="BuildGlowWidthScale"/>。
        /// 每帧每条蛇算一次（O(点数)），不分配。
        /// </summary>
        private readonly float[] _glowW = new float[PresConst.Snake.MaxSubdividedPoints];
        private readonly float[] _glowFade = new float[PresConst.Snake.MaxSubdividedPoints];
        private readonly float[] _glowSweepWeight = new float[PresConst.Snake.MaxSubdividedPoints];
        /// <summary>
        /// 尾端光晕圆盖**自己的**两个系数（基础口径），由 <see cref="BuildGlowWidthScale"/> 每帧算一次。
        /// 与 _glowW / _glowFade 的差别只有一条：**不含曲率限宽 / 曲率淡出**。
        /// 为什么必须解耦（用户反馈「加速时尾部没有被外发光完整覆盖」的根因之一）：
        ///   · 曲率限宽是给**条带**用的 —— 半宽超过局部曲率半径时内侧偏移会翻过曲率中心、α 自叠成亮带；
        ///   · 圆盖是**径向扇形**（中心 + 环带），半径只往外长、几何上不可能自叠 ⇒ 曲率那一条对它不适用；
        ///   · 而原来圆盖乘的是同一个 _glowFade[尾点]，高速（手伸远 1.8× / 加速 ×1.65）时尾巴被拖拽链卷紧，
        ///     尾点曲率半径掉到 6~27（设计值 77）⇒ 曲率淡出 = 0 ⇒ **圆盖整块没画出来**，
        ///     尾巴只剩身体+墨层，外发光在尾端凭空断掉（实测 tools/render-verify --mode glowpts：
        ///     lock16 300u/s 圆盖 α 系数 0.025、495u/s 与 891u/s 都是 0；直线段是 0.45）。
        /// 宽度同理：圆盖按"该点条带半宽"缩放是为了不让固定 40 单位圆盘凸出，但它乘上曲率系数之后
        /// 在卷紧的尾巴上会缩到 8 单位（比身体 22 还细）⇒ 等于没有。现在只保留**头端收窄**那一项
        /// （尾巴上恒为 1）与**尾端 α 渐隐**（尾尖 0.45，设计值），见 BuildGlowWidthScale ③。
        /// </summary>
        private float _glowCapW = 1f;
        private float _glowCapA = 1f;
        private readonly Vector2[] _poly = new Vector2[12];
        /// <summary>食物绘制顺序缓冲（按 FoodEntry.Id 升序，复用，每帧 0 分配）。</summary>
        private readonly int[] _foodOrder = new int[PresConst.Food.DrawOrderCapacity];
        /// <summary>
        /// 逐点亮度脉冲的**快照**（与 _idx 同步）。旧实现是"每画一层光晕就 snake.GetPulse(_idx[i]) 一遍"，
        /// 4 层就是 4 × 480 次查表；分两趟之后点列只算一次，脉冲也顺手只取一次。
        /// </summary>
        private readonly float[] _pulse = new float[PresConst.Snake.MaxSubdividedPoints];

        // ------------------------------------------------------------------
        // 两趟绘制的快照缓冲（见 DrawSnakes 注释）
        // ------------------------------------------------------------------
        /// <summary>
        /// 一条蛇本帧要画的全部逐点数据。分两趟之后，第 1 趟（墨层）与第 2 趟（身体）都要用同一份
        /// 点列 / 半宽 / 颜色，而路径构建（采样 + 细分 + 松弛 + 逐点配色）**每条蛇每帧只能算一次**：
        /// 重算会让 CPU 翻倍（真机 33ms 预算里不能白送），也不保证两趟拿到同一份数据。
        /// 所以收集阶段把结果拷进每槽位的快照数组，两趟都只读快照（零分配、零重算）。
        /// </summary>
        private struct SnakeDrawRecord
        {
            public Snake Snake;
            public SnakeSkin Skin;
            public float Radius;
            public int Count;
            public int LeadEnd;
            public bool Detail;
            /// <summary>
            /// 本帧**画头**用的朝向角（rad，模拟空间口径）。渲染侧低通后的值（见 <see cref="HeadViewSmooth"/>），
            /// 与 <c>Snake.Heading</c> 不同；只给头绘制与皮肤头像旋转用。
            /// </summary>
            public float HeadAngle;

            public Vector2[] Pts;
            public float[] Half;
            public float[] Pulse;
            public Color32[] Cols;
            public Color32[] Ridge;
            public Color32[] Ink;
        }

        /// <summary>本帧要画的蛇（收集阶段写入，两趟按同一顺序遍历 ⇒ 蛇之间的前后次序不变）。</summary>
        private readonly SnakeDrawRecord[] _drawList = new SnakeDrawRecord[GameConfig.Round.TotalPlayers];
        private int _drawCount;
        private readonly Vector2[][] _slotPts;
        private readonly float[][] _slotHalf;
        private readonly float[][] _slotPulse;
        private readonly Color32[][] _slotCols;
        private readonly Color32[][] _slotRidge;
        private readonly Color32[][] _slotInk;

        /// <summary>
        /// 每槽位的快照缓冲按"最多 TotalPlayers 条蛇 × MaxSubdividedPoints 个细分点"一次性开好：
        /// 8 × 480 × (8 + 4 + 4 + 4 + 4 + 4) ≈ 105 KB，构造时分配一次，之后每帧只写不改大小。
        /// </summary>
        public ArenaRenderer()
        {
            int slots = _drawList.Length;
            int cap = PresConst.Snake.MaxSubdividedPoints;
            _slotPts = new Vector2[slots][];
            _slotHalf = new float[slots][];
            _slotPulse = new float[slots][];
            _slotCols = new Color32[slots][];
            _slotRidge = new Color32[slots][];
            _slotInk = new Color32[slots][];
            for (int i = 0; i < slots; i++)
            {
                _slotPts[i] = new Vector2[cap];
                _slotHalf[i] = new float[cap];
                _slotPulse[i] = new float[cap];
                _slotCols[i] = new Color32[cap];
                _slotRidge[i] = new Color32[cap];
                _slotInk[i] = new Color32[cap];
            }
            // 蛇头朝向的低通状态（与槽位缓冲一起在构造时分配一次；见 HeadViewSmooth）
            for (int i = 0; i < slots; i++) _headView[i] = new HeadViewSmooth();
        }

        /// <summary>本帧画了几条蛇（调试 / 断言：视口裁剪确实生效）。</summary>
        public int DrawnSnakes { get; private set; }

        /// <summary>本帧画了几颗食物。</summary>
        public int DrawnFoods { get; private set; }

        /// <summary>本帧画了几个道具。</summary>
        public int DrawnPowerups { get; private set; }

        /// <summary>本帧蛇身顶点数（调试：验证顶点上限策略生效）。</summary>
        public int SnakePathPoints { get; private set; }

        /// <summary>开始新的一帧。</summary>
        public void BeginFrame()
        {
            DrawnSnakes = 0;
            DrawnFoods = 0;
            DrawnPowerups = 0;
            SnakePathPoints = 0;
        }

        /// <summary>
        /// 画世界内容（不含背景与墙、不含特效）。顺序：**食物 → 道具 → 蛇**。
        ///
        /// 与原型（main.js drawWorldView 2468-2495：食物 → 蛇 → 道具）的**唯一有意偏差**就是道具的位置 ——
        /// 道具是地面拾取物，蛇走上去应该盖住它。更关键的是这一版修掉的真 bug：盘在 MeshPainter（主网格、
        /// renderQueue 3000）里、图标走 ArtSpriteLayer（独立 MeshRenderer、3001+），两半被拆在两个渲染层，
        /// 而蛇头（皮肤素材）也是 3001+ 的精灵 —— 于是"蛇头盖住盘、图标却盖住蛇头"，看起来就是
        /// 盘没了、图标浮在蛇身上。现在盘和图标都在主网格里、都在蛇之前提交，两者永远同层。
        ///
        /// 层次口径（从下到上）：背景/墙/剪影 → 食物 → **道具（盘 + 图标）** → 蛇（光晕/墨层/主体/头）
        /// → 粒子/冲击波 → 贴墙暗角 → 闪白。食物在道具之下是**改前就有的相对次序**，保持不变。
        /// **双人分屏只画一次**：两块视口各有一个世界矩形，图元只要落在任意一块里就画。
        /// 为什么不按块各画一次：两块视口在两名玩家靠近时会重叠，同一颗食物画两遍会让 alpha 叠成两倍。
        /// </summary>
        public void DrawWorld(ArtPainter art, GameWorld world, Rect viewA, Rect viewB, float time)
        {
            if (world == null || art.Painter == null) return;
            gameWorld = world;
            DrawFoods(art, world, viewA, viewB, time);
            DrawPowerups(art, world, viewA, viewB, time);
            DrawSnakes(art, world, viewA, viewB, time);
            // 调试叠加层：关着时入口直接 return（零顶点）；开着时才继续走（见 DrawHitboxes）。
            DrawHitboxes(art, world, viewA, viewB);
        }

        /// <summary>单块视口版本（单人模式 / 结算以外的地方直接用）。</summary>
        public void DrawWorld(ArtPainter art, GameWorld world, Rect view, float time)
        {
            DrawWorld(art, world, view, view, time);
        }

        /// <summary>点是否落在两块视口之一里（外扩 margin）。</summary>
        private static bool InAnyView(float x, float y, float margin, Rect a, Rect b)
        {
            if (x >= a.xMin - margin && x <= a.xMax + margin && y >= a.yMin - margin && y <= a.yMax + margin) return true;
            return x >= b.xMin - margin && x <= b.xMax + margin && y >= b.yMin - margin && y <= b.yMax + margin;
        }

        /// <summary>到最近一块视口中心的距离平方（LOD 判定用）。</summary>
        private static float NearestViewDist2(float x, float y, Rect a, Rect b)
        {
            Vector2 p = new Vector2(x, y);
            float d0 = (p - a.center).sqrMagnitude;
            float d1 = (p - b.center).sqrMagnitude;
            return d0 < d1 ? d0 : d1;
        }

        // ------------------------------------------------------------------
        // 食物
        // ------------------------------------------------------------------

        /// <summary>
        /// 画食物。**绘制顺序必须稳定** —— 这是"角色死了之后掉的表情道具层级一直在刷新"的根因修法：
        /// 食物池用"尾元素填补"删除（<see cref="FoodField.CollectEaten"/> 吃掉一颗 / TrimFarthest 清一颗），
        /// 被吃到那颗的位置会被**数组最后一个元素**顶掉，于是整份数组的先后次序每帧都在变；
        /// 而这里的绘制顺序就是数组顺序 → 同一堆互相重叠的表情，谁盖谁一帧一个样（看上去就是在"刷层级"）。
        /// 改用 FoodEntry.Id（创建时单调递增，天然唯一）升序：
        ///   · 已有的相对次序永远不变，新食物一定排在最后（后出现＝画在最上面，符合直觉）；
        ///   · 排序走复用的下标缓冲 + 插入排序：真实数据"几乎已序"，插入排序在这种输入上接近 O(n)，
        ///     且不分配任何数组（食物每帧上百颗，LINQ / Array.Sort 里任何一次闭包分配都会被 60fps 放大）。
        /// </summary>
        private void DrawFoods(ArtPainter art, GameWorld world, Rect viewA, Rect viewB, float time)
        {
            IReadOnlyList<FoodEntry> foods = world.Foods;
            if (foods == null) return;

            int n = foods.Count;
            // 极端兜底（超过 1024 颗只可能是连续 15 次团灭）：宁可少画几颗，也绝不扩容 / 不改变已有次序
            if (n > _foodOrder.Length) n = _foodOrder.Length;
            SortFoodsById(foods, n);

            float m = PresConst.Food.CullMargin;
            float detail2 = PresConst.Food.DetailRange * PresConst.Food.DetailRange;
            for (int k = 0; k < n; k++)
            {
                FoodEntry f = foods[_foodOrder[k]];
                Vector3 w = SimSpace.ToWorld(new Vector2(f.X, f.Y));
                if (!InAnyView(w.x, w.y, m, viewA, viewB)) continue;

                bool detail = NearestViewDist2(w.x, w.y, viewA, viewB) < detail2;
                DrawnFoods++;
                DrawOneFood(art, f, new Vector2(w.x, w.y), detail, time);
            }
        }

        /// <summary>
        /// 把 [0, n) 的下标按 foods[i].Id 升序写进 _foodOrder（插入排序，稳定、零分配）。
        /// Id 是 FoodField 里 `_nextId++` 分配的，单调且不重复，所以这就是"创建顺序"。
        /// </summary>
        private void SortFoodsById(IReadOnlyList<FoodEntry> foods, int n)
        {
            for (int i = 0; i < n; i++) _foodOrder[i] = i;
            for (int i = 1; i < n; i++)
            {
                int cur = _foodOrder[i];
                int id = foods[cur].Id;
                int j = i - 1;
                while (j >= 0 && foods[_foodOrder[j]].Id > id)
                {
                    _foodOrder[j + 1] = _foodOrder[j];
                    j--;
                }
                _foodOrder[j + 1] = cur;
            }
        }

        /// <summary>
        /// 一颗食物：三层素材可替换 —— `food/orb`（球体，乘性着色）/ `food/face/&lt;face&gt;`（表情覆盖层，不着色）/
        /// `food/crown`（金果皇冠）。每一层各自回退到程序化绘制，混搭合法。
        /// </summary>
        private static void DrawOneFood(ArtPainter art, FoodEntry f, Vector2 worldPos, bool detail, float time)
        {
            MeshPainter p = art.Painter;
            Color color = PresColor.Hex(f.Color);
            float r = f.R <= 0f ? GameConfig.Food.Radius : f.R;

            float bob = Mathf.Sin(time * PresConst.Food.BobSpeed + f.Seed) * PresConst.Food.BobAmp;
            float beat = Mathf.Sin(time * PresConst.Food.BeatSpeed + f.Seed);
            float sx = 1f + beat * PresConst.Food.BeatAmp;
            float sy = 1f - beat * PresConst.Food.BeatAmp;

            Vector2 c = new Vector2(worldPos.x, worldPos.y + bob);
            string face = f.Big ? "wide" : f.Face;   // 金果固定瞪眼（GDD 6.3-III）

            // 注意：食物**不用素材层**（art.PushSprite）。
            // 素材层是独立的 MeshRenderer（renderQueue 3001+），永远画在主网格（3000）之上；
            // 一旦食物走素材层，一堆食物时"五官会浮在别人的球上面"，蛇身也会被食物盖住 ——
            // 真机表现就是"蛇死后掉的一堆表情五官层级不对"。原版是同一张 canvas 按顺序画，所以这里
            // 全部改回主网格里的程序化绘制，顺序与 render.js 一致：球 → 表情 → 皇冠。

            // ---- 1. 外发光（render.js 214-222 行）----
            if (detail)
            {
                float ga = f.Big ? PresConst.Food.GlowAlphaBig : PresConst.Food.GlowAlpha;
                p.DiscGrad(c, Vector2.zero, r * PresConst.Food.GlowRadius, 24,
                    PresColor.WithAlpha(color, ga), PresColor.WithAlpha(color, 0f));
            }

            // ---- 2. 深色描边（render.js 235 行）：用一圈略大的暗盘垫底近似 stroke ----
            // 段数 14 → 24（观感修订，见 PresConst.Food.DiscSegments）：半径 24 单位 ≈ 29px 时，
            // 14 段的弦长 12.9px 在 1080p 上是肉眼可辨的多边形；24 段降到 7.6px。
            p.Ellipse(c, r * sx * 1.06f, r * sy * 1.06f, 0f, PresConst.Food.DiscSegments, PresPalette.FoodOutline);

            // ---- 3. 果冻本体（render.js 225-232 行）：偏心高光 + 边缘压暗 ----
            Color32 inner = PresColor.Lighten(color, PresConst.Food.BodyLighten * 0.8f);
            Color32 outer = PresColor.Darken(color, PresConst.Food.BodyDarken);
            p.EllipseGrad(c, r * sx, r * sy, 0f,
                new Vector2(r * PresConst.Food.BodyGlowX, -r * PresConst.Food.BodyGlowY),
                PresConst.Food.DiscSegments, inner, outer);

            if (detail)
            {
                // ---- 顶部高光（render.js 241-244 行）----
                p.Ellipse(new Vector2(c.x + r * PresConst.Food.SpecX, c.y - r * PresConst.Food.SpecY),
                    r * PresConst.Food.SpecRX, r * PresConst.Food.SpecRY, 0.6f, 8, PresPalette.FoodSpec);
            }

            // ---- 4. 表情层 ----
            DrawFace(p, c, r, face, time + f.Seed);

            // ---- 5. 皇冠层（只有金果有）----
            if (f.Big)
            {
                float swing = Mathf.Sin((time + f.Seed) * PresConst.Food.CrownSpeed) * PresConst.Food.CrownSwing;
                DrawCrown(p, c, r, time + f.Seed);
            }
        }

        /// <summary>金果皇冠：七点多边形 + 摇摆（render.js 251-264 行）。</summary>
        private static void DrawCrown(MeshPainter p, Vector2 c, float r, float t)
        {
            float swing = Mathf.Sin(t * PresConst.Food.CrownSpeed) * PresConst.Food.CrownSwing;
            float cos = Mathf.Cos(swing);
            float sin = Mathf.Sin(swing);
            Vector2 origin = new Vector2(c.x, c.y + r * PresConst.Food.CrownY);

            // 皇冠在原型里是"上宽下窄、三个尖"的形状，局部坐标 y 向上为正
            float[] lx = { -0.5f, -0.5f, -0.18f, 0f, 0.18f, 0.5f, 0.5f };
            float[] ly = { 0f, 0.42f, 0.14f, 0.56f, 0.14f, 0.42f, 0f };
            for (int i = 0; i < lx.Length; i++)
            {
                float x = lx[i] * r;
                float y = ly[i] * r;
                _polyScratch[i] = new Vector2(origin.x + x * cos - y * sin, origin.y + x * sin + y * cos);
            }
            p.Polygon(_polyScratch, lx.Length, PresPalette.Crown);
            p.Line(_polyScratch[0], _polyScratch[1], Mathf.Max(1f, r * 0.07f), PresPalette.CrownEdge);
            p.Line(_polyScratch[1], _polyScratch[2], Mathf.Max(1f, r * 0.07f), PresPalette.CrownEdge);
        }

        /// <summary>皇冠多边形的静态临时数组（杜绝每次绘制 new 一个数组）。</summary>
        private static readonly Vector2[] _polyScratch = new Vector2[8];

        /// <summary>
        /// 食物表情：5 种脸（render.js drawFoodFace 282-369 行）。所有比例收敛在 PresConst.Food 的
        /// "五官骨架"里：眼位五款共用，嘴只差形状 + 一条"下缘 -0.38~-0.42r"的居中带（≈ 眼白上缘的镜像），
        /// 不再让每个分支各写死一串小数（旧版 wide / tongue / sleepy 的嘴各偏各的，重心全在下半区）。
        ///
        /// **不再有"远景只画两个点"的分支**（真机 bug，别加回去）：旧写法按"到视口中心的距离 &gt;
        /// PresConst.Food.DetailRange(760)"把表情降级成两粒小点，于是**只有眼睛、没有嘴**。
        /// 局内镜头跟着玩家、视口 1600×900 时被降级的只有左右两侧各 40px，几乎看不到；
        /// 主页观战背景是**固定镜头 × 1.25**（视口 2000×1125，钉在世界中心），半径 760 的圆只覆盖
        /// 约 56% 的画面，另外 44% 里的每一颗豆子都变成"只有两个眼睛"——
        /// 新刷出来的豆子 / 死亡散落的豆子只要落在这个外圈里就五官不全（用户口径"有一部分只有眼睛"）。
        /// 五官是这张脸的全部信息量，距离再远也该完整；远景的省顶点只保留在**装饰层**
        /// （外发光 / 顶部高光，见 DrawOneFood 的 detail 门禁），造型层一律画全。
        /// </summary>
        private static void DrawFace(MeshPainter p, Vector2 c, float r, string face, float t)
        {
            // 表情坐标一律 ×r：EyeY 是"表情局部 +y 向下"的口径，换回世界 +y 要取反。
            float eyeY = -r * PresConst.Food.EyeY;
            float eyeX = r * PresConst.Food.EyeX;
            float eyeR = r * PresConst.Food.EyeR;
            float lw = Mathf.Max(1.1f, r * PresConst.Food.FaceLine);

            bool blinking = Mathf.Repeat(t * PresConst.Food.BlinkSpeed, PresConst.Food.BlinkPeriod) > PresConst.Food.BlinkPeriod - PresConst.Food.BlinkTail;

            bool leftOpen = !blinking;
            bool rightOpen = !blinking;
            if (face == "wink") rightOpen = false;
            if (face == "sleepy")
            {
                leftOpen = false;
                rightOpen = false;
            }

            DrawEye(p, new Vector2(c.x - eyeX, c.y + eyeY), eyeR, leftOpen, lw, face == "sleepy");
            DrawEye(p, new Vector2(c.x + eyeX, c.y + eyeY), eyeR, rightOpen, lw, face == "sleepy");

            // 嘴的摆动：只做纵向。wide / tongue 的"嘴 + 舌"整体同相摆（横向偏移会读成嘴偏了一侧）。
            float wob = Mathf.Sin(t * PresConst.Food.MouthSpeed) * r * PresConst.Food.MouthWobble;

            if (face == "wide")
            {
                // 瞪眼：深色口腔 + 下半的粉色内舌（墨迹 -0.080..-0.420r，≈ 眼白上缘 +0.358r 的镜像）。
                p.Ellipse(new Vector2(c.x, c.y - r * PresConst.Food.MouthWideY - wob * 0.5f),
                    r * PresConst.Food.MouthWideRX, r * PresConst.Food.MouthWideRY, 0f, 12, PresPalette.FoodMouthDark);
                p.Ellipse(new Vector2(c.x, c.y - r * PresConst.Food.MouthWideInnerY - wob * 0.5f),
                    r * PresConst.Food.MouthWideInnerRX, r * PresConst.Food.MouthWideInnerRY, 0f, 10, PresPalette.MouthPink);
            }
            else if (face == "tongue")
            {
                // 笑弧（世界下半圆）+ 挂在弧下的粉舌：舌底 -0.401r 比弧底 -0.345r 再低 0.056r，
                // 舌顶 -0.235r 仍落在弧内 ⇒ 读成"吐出来的舌头"，而不是旧版盖在弧上方的粉色鼻子。
                p.Arc(new Vector2(c.x, c.y - r * PresConst.Food.MouthTongueY), r * PresConst.Food.MouthTongueR, lw,
                    Mathf.PI * PresConst.Food.MouthTongueA0, Mathf.PI * PresConst.Food.MouthTongueA1, 6, PresPalette.FaceInk);
                p.Ellipse(new Vector2(c.x, c.y - r * PresConst.Food.TongueY + wob * 0.5f),
                    r * PresConst.Food.TongueRX, r * PresConst.Food.TongueRY, 0f, 10, PresPalette.FoodTongue);
            }
            else if (face == "happy")
            {
                p.Arc(new Vector2(c.x, c.y - r * PresConst.Food.MouthHappyY), r * PresConst.Food.MouthHappyR, lw,
                    Mathf.PI * PresConst.Food.MouthHappyA0, Mathf.PI * PresConst.Food.MouthHappyA1, 7, PresPalette.FaceInk);
            }
            else if (face == "sleepy")
            {
                p.Arc(new Vector2(c.x, c.y - r * PresConst.Food.MouthSleepyY), r * PresConst.Food.MouthSleepyR, lw,
                    Mathf.PI * PresConst.Food.MouthSleepyA0, Mathf.PI * PresConst.Food.MouthSleepyA1, 6, PresPalette.FaceInk);
            }
            else
            {
                // 默认（含 wink）：一条小笑弧（同样下半圆，整条弧都在眼白下缘之下）。
                p.Arc(new Vector2(c.x, c.y - r * PresConst.Food.MouthWinkY), r * PresConst.Food.MouthWinkR, lw,
                    Mathf.PI * PresConst.Food.MouthWinkA0, Mathf.PI * PresConst.Food.MouthWinkA1, 6, PresPalette.FaceInk);
            }
        }

        private static void DrawEye(MeshPainter p, Vector2 c, float eyeR, bool open, float lw, bool sleepyLid)
        {
            if (!open)
            {
                // 眨眼 / wink：低垂的"∪"眼缝（原型 canvas 的闭眼）；sleepy：盖住整只眼白的"∩"平拱。
                // 两者都不能是旧的"照抄 canvas 角度"——那在世界坐标里镜成了 ∪，sleepy 墨迹上缘只剩 +0.01r，
                // 整张脸的重心被拉低 0.25r（见 PresConst.Food.LidUp* / LidDown* 的注释）。
                if (sleepyLid)
                {
                    p.Arc(new Vector2(c.x, c.y - eyeR * PresConst.Food.LidUpDropMul), eyeR * PresConst.Food.LidUpRadiusMul,
                        lw, Mathf.PI * PresConst.Food.LidUpA0, Mathf.PI * PresConst.Food.LidUpA1, 6, PresPalette.FaceInk);
                }
                else
                {
                    p.Arc(new Vector2(c.x, c.y - eyeR * PresConst.Food.LidDownDropMul), eyeR * PresConst.Food.LidDownRadiusMul,
                        lw, Mathf.PI * PresConst.Food.LidDownA0, Mathf.PI * PresConst.Food.LidDownA1, 6, PresPalette.FaceInk);
                }
                return;
            }
            p.Ellipse(c, eyeR * 0.92f, eyeR, 0f, 10, PresPalette.EyeWhite);
            p.Disc(new Vector2(c.x + eyeR * 0.12f, c.y - eyeR * 0.12f), eyeR * 0.55f, 8, PresPalette.FaceInk);
            p.Disc(new Vector2(c.x + eyeR * 0.3f, c.y + eyeR * 0.28f), eyeR * 0.2f, 5, PresColor.WithAlpha(Color.white, 0.95f));
        }

        // ------------------------------------------------------------------
        // 道具
        // ------------------------------------------------------------------

        private void DrawPowerups(ArtPainter art, GameWorld world, Rect viewA, Rect viewB, float time)
        {
            IReadOnlyList<PowerupEntry> items = world.Powerups;
            if (items == null) return;

            float m = PresConst.Powerup.CullMargin;
            for (int i = 0; i < items.Count; i++)
            {
                PowerupEntry pu = items[i];
                Vector3 w = SimSpace.ToWorld(new Vector2(pu.X, pu.Y));
                if (!InAnyView(w.x, w.y, m, viewA, viewB)) continue;

                DrawnPowerups++;
                DrawOnePowerup(art, pu, new Vector2(w.x, w.y), time);
            }
        }

        /// <summary>
        /// 一个道具：Ø96 程序化实心盘和 <see cref="PowerupIcons"/> 图标都画进主网格；图集缺失时画类型色色点。
        /// 场上图标保留已装版尺寸（可见最长边 52.8，磁铁约 61.23），跟盘独立；LIVE 不使用这个场上尺寸。
        ///
        /// **层序（这一版修的核心）**：盘和图标必须落在同一个提交顺序里，否则蛇身压过来时会出现
        /// "盘被盖住、图标却浮在上面"。旧写法把图标交给 ArtSpriteLayer（3001+ 的独立 MeshRenderer），
        /// 而蛇头素材/皮肤也在那一层 —— 跨渲染层只能整体在上或整体在下，盘（3000）于是被蛇头盖住、
        /// 图标却盖住蛇头。现在图标用 <see cref="MeshPainter.TexturedQuad"/> 直接画进主网格：
        /// 与盘同一个 draw call、同一个层次，且整个道具都排在蛇之前（见 DrawWorld）。
        /// </summary>
        private static void DrawOnePowerup(ArtPainter art, PowerupEntry pu, Vector2 worldPos, float time)
        {
            MeshPainter p = art.Painter;
            Color color = PresColor.Hex(pu.Color);
            float bob = Mathf.Sin(time * PresConst.Powerup.BobSpeed + pu.Seed) * PresConst.Powerup.BobAmp;
            Vector2 c = new Vector2(worldPos.x, worldPos.y + bob);

            DrawPowerupPlate(p, c, color);

            Rect iconUv;
            if (PowerupIcons.TryGet(pu.Type, out iconUv))
            {
                float visibleLong = pu.Type == PowerupType.Magnet
                    ? PresConst.Powerup.MagnetIconVisibleLong : PresConst.Powerup.IconVisibleLong;
                float iconWorld = visibleLong / PowerupIcons.VisibleFraction;
                p.TexturedQuad(iconUv, c, 0f, iconWorld, iconWorld, Color.white);
                return;
            }

            // 兜底：图集没装好（素材缺失 / 尺寸对不上）时画类型色实心圆。
            // 它和盘一样是程序化图元，天生与盘同层，绝不会再出现"一半在上、一半在下"。
            p.Disc(c, PresConst.Powerup.FallbackDotRadius, 12, color);
        }

        /// <summary>
        /// 道具底盘：外发光 + 深色实心盘 + 白色描边；纯程序化，不读 PNG、不影响拾取范围。
        /// </summary>
        private static void DrawPowerupPlate(MeshPainter p, Vector2 c, Color color)
        {
            float r = PresConst.Powerup.PlateDiameter * 0.5f;
            int seg = PresConst.Powerup.DiscSegments;

            // ---- 1. 外发光：用固定半径，避免盘放大后柔光过度覆盖战场 ----
            p.DiscGrad(c, Vector2.zero, PresConst.Powerup.GlowRadius, seg,
                PresColor.WithAlpha(color, PresConst.Powerup.GlowAlpha), PresColor.WithAlpha(color, 0f));

            // ---- 2. 深色实心盘面（#1B1030）----
            p.Disc(c, r, seg, PresPalette.PowerupPlate);

            // ---- 3. 白色描边（α0.85）骑在盘沿上：外缘 Ø100.8 ----
            p.Ring(c, r, Mathf.Max(PresConst.Powerup.PlateStrokeMin, r * PresConst.Powerup.PlateStrokeFrac),
                seg, PresPalette.PowerupStroke);
        }

        // ------------------------------------------------------------------
        // 蛇
        // ------------------------------------------------------------------

        /// <summary>
        /// 画所有蛇：**收集一次 → 两趟提交**。
        ///
        /// 为什么必须是两趟（第 1 项修法的根因，别改回转一圈画一条）：
        /// 一条蛇的层序是 光晕 → 墨层（不透明、比身体宽 OutlineExtra/2）→ 主体。墨层不透明，
        /// 所以"谁后画谁在上面"完全由三角形提交顺序决定。按蛇逐条画时，**后画的蛇的墨层会压在
        /// 先画的蛇的主体上** —— 两条蛇身体交叠处就出现一条横切过去黑边（真机截图的唯一来源）。
        /// 拆成两趟之后：第 1 趟把所有蛇的墨层（+光晕）画完，第 2 趟再画所有蛇的身体 ⇒
        /// 上层身体总是盖住下层的墨层，描边只留在**整条蛇的合并外轮廓**上。
        ///
        /// 三条不变量（验收口径）：
        ///   · 蛇之间的前后次序不变：两趟都用同一个收集顺序（= world.Snakes 顺序 = id 顺序）；
        ///   · 单条蛇自身的层序不变：它自己的墨层仍然在它自己的主体之前（第 1 趟 < 第 2 趟）；
        ///   · 自重叠行为不变：整条蛇的墨层仍是**一次**不透明条带（段内自交不叠 alpha、不出现第 3 层）。
        /// 顶点数基本不变（墨层由"两段各一条"合并成"整条一条"，见 DrawSnakeInkPass），
        /// draw call 仍然是同一张 Mesh 的 1 个。
        /// </summary>
        private void DrawSnakes(ArtPainter art, GameWorld world, Rect viewA, Rect viewB, float time)
        {
            IReadOnlyList<ISnake> snakes = world.Snakes;
            if (snakes == null) return;
            // ---- 前置步骤（2026-11-30）：画头朝向低通（必须先于下面的收集循环）----
            // 必须在下面的收集循环**之前**推进：收集时要把本帧角度快照进 SnakeDrawRecord.HeadAngle。
            // 遍历的是**全体**蛇（早于视口剔除）：被剔掉的蛇也照常推进，重新进画时不会从旧角度甩过来。
            UpdateHeadViews(snakes, world, time);

            // ---- 第 0 步：收集（每条蛇的路径 / 逐点颜色只算一次）----
            _drawCount = 0;
            for (int i = 0; i < snakes.Count; i++)
            {
                if (_drawCount >= _drawList.Length) break;
                Snake snake = snakes[i] as Snake;
                if (snake == null || !snake.Alive || snake.Length < 2) continue;

                SnakeSkin skin = SkinFor(snake, world);

                int count = SnakePath.BuildRenderPoints(snake, _pts, _ts, _idx);
                // 第 2 项修法：只改**绘制点列**（位置），不动模拟 / 碰撞 / 长度，见 RelaxCorners。
                // **分两级**做：先在采样折线（节距 18~52）上把折返摊开，再在细分折线上收掉残留的锐角。
                // 细分本身会把一个顶点的转折摊到两个中点上（各减半），所以"先摊再细分"比"细分后再摊"
                // 收敛更快、位移更小 —— 同样是 180° 的折返，采样层有 3 倍以上的弧长可以摊。
                RelaxCorners(count);
                count = SubdividePath(count);
                if (count < 2) continue;
                RelaxCorners(count);

                // 视口裁剪：拿采样点当包围盒（8 条蛇 × 120 点，比逐节扫便宜得多）
                if (!CrossesAnyView(_pts, count, viewA, viewB, snake.Radius)) continue;

                bool player = snake.IsPlayer;
                Vector2 headWorld = SimSpace.ToWorld(snake.Head);
                bool detail = player || NearestViewDist2(headWorld.x, headWorld.y, viewA, viewB) < 1000f * 1000f;

                float r = snake.Radius;
                BuildPointShading(snake, skin, count, r);

                SnakeDrawRecord rec = new SnakeDrawRecord();
                rec.Snake = snake;
                rec.Skin = skin;
                rec.Radius = r;
                rec.Count = count;
                rec.LeadEnd = LeadEndIndex(snake, count);   // 用 _idx 反查，必须在下一轮覆盖前算
                rec.Detail = detail;
                rec.HeadAngle = HeadViewAngle(snake);   // 渲染侧低通后的画头角（只读，不写回 snake.Heading）
                int slot = _drawCount;
                rec.Pts = _slotPts[slot];
                rec.Half = _slotHalf[slot];
                rec.Pulse = _slotPulse[slot];
                rec.Cols = _slotCols[slot];
                rec.Ridge = _slotRidge[slot];
                rec.Ink = _slotInk[slot];
                for (int k = 0; k < count; k++)
                {
                    rec.Pts[k] = _pts[k];
                    rec.Half[k] = _half[k];
                    rec.Pulse[k] = _pulse[k];
                    rec.Cols[k] = _cols[k];
                    rec.Ridge[k] = _colsRidge[k];
                    rec.Ink[k] = _ink[k];
                }
                _drawList[slot] = rec;
                _drawCount++;

                DrawnSnakes++;
                SnakePathPoints += count;
            }

            // ---- 第 1 趟：所有蛇的墨层（光晕 + 描边），一个不漏地先铺完 ----
            // **先给第 2 趟（蛇身主体）留够预算**，见 ReserveBodyPass 的注释：
            // 这一趟里的 4 层光晕是全帧最贵的一层（约 40 顶点 / 72 索引 per 细分点），
            // 而 MeshPainter 到上限后是**静默丢图元**；不预留的话，蛇身主体（排在最后）先没。
            ReserveBodyPass();
            bool joinWebHeadGlow = CanJoinWebHeadGlow(art.Painter);
            for (int i = 0; i < _drawCount; i++) DrawSnakeInkPass(art, _drawList[i], joinWebHeadGlow);
            ReportGlowSkippedIfFirst();

            // ---- 第 2 趟：所有蛇的身体（主体 + 高光脊 + 羽化）+ 增益 + 蛇头 ----
            for (int i = 0; i < _drawCount; i++) DrawSnakeBodyPass(art, _drawList[i], world, time);
            ReportBodySkippedIfFirst();
        }

        private bool CanJoinWebHeadGlow(MeshPainter p)
        {
            // Ordinary body glow and ink keep their full pre-existing budget. New caps are
            // the first thing to drop if the complete outline/body passes would not fit.
            int caps = 0, verts = _bodyReserveVerts, indices = _bodyReserveIndices;
            for (int i = 0; i < _drawCount; i++)
            {
                var rec = _drawList[i];
                int v, ix;
                InkCost(rec.Count, out v, out ix);
                verts += v; indices += ix;
                if (!rec.Detail) continue;
                GlowCost(rec.Count, out v, out ix);
                verts += v; indices += ix;
                if (WebSixHeads.Cell(rec.Skin.HeadStyle) >= 0) caps++;
            }
            int layers = PresConst.RenderQuality.GlowLayers;
            return caps > 0 && p.HasRoom(verts + caps * layers * WebSixHeadGlow.VertexCost,
                indices + caps * layers * WebSixHeadGlow.IndexCost);
        }

        // ------------------------------------------------------------------
        // 画头朝向低通（2026-11-30；只改观感，不写任何模拟状态）
        // ------------------------------------------------------------------

        /// <summary>
        /// 每帧推进所有蛇的「画头朝向」低通（见 <see cref="HeadViewSmooth"/>）。
        /// **在视口剔除之前**遍历：被剔掉的蛇如果不同步推进，状态就停在上次可见的那一帧，
        /// 重新进画时头会从旧角度慢慢转过来（画面上是"甩一下"）。
        /// 成本：8 条蛇 × 一次减法 / 乘法 / 若干比较，可忽略；不分配、不改任何玩法字段
        /// （只读 Alive / Frozen / Heading / Head 与 world.IsFinished）。
        /// </summary>
        private void UpdateHeadViews(IReadOnlyList<ISnake> snakes, GameWorld world, float time)
        {
            bool finished = world.IsFinished;
            for (int i = 0; i < snakes.Count; i++)
            {
                Snake s = snakes[i] as Snake;
                if (s == null) continue;
                int id = s.Id;
                if (id < 0 || id >= _headView.Length) continue;
                _headView[id].Step(time, s.Heading, s.Head, s.Alive, s.Frozen, finished);
            }
        }

        /// <summary>取本帧的画头角（rad）。越界时退回模拟朝向（= 改前的行为，绝不返回 0）。</summary>
        private float HeadViewAngle(Snake snake)
        {
            int id = snake.Id;
            if (id < 0 || id >= _headView.Length) return snake.Heading;
            return _headView[id].Angle;
        }

        // ------------------------------------------------------------------
        // 调试叠加层：碰撞盒（设置项「显示碰撞盒」，默认关）
        // ------------------------------------------------------------------

        /// <summary>
        /// 把场内每条蛇的**碰撞圆**描出来：蛇身每节一个圆（半径 = <c>snake.Radius</c>，自撞 / 撞身判定用的就是它），
        /// 蛇头一个 <see cref="CollisionRules.HeadRadius"/> 圆（撞墙 / 撞头判定用的那一圈）。
        /// 风格：细描边（1.5 / 头 2.0）、不填充、α0.7；玩家（1P/2P）#63E4E4、AI #FF7A7A。
        /// 性能：
        ///   · **关闭时零开销**：<see cref="HitboxDebug.Enabled"/> 为 false 时第一行就 return ——
        ///     不遍历蛇、不读坐标、不提交任何顶点；
        ///   · **视口裁剪**：只画圆心落在任一视口（外扩 2 倍半径）内的圆；
        ///   · **预算保护**：全帧请求圈数超过 <see cref="PresConst.Hitbox.MaxCircles"/> 时按比例隔节；
        ///     帧内耗时占比连续 1s 超过 15%（或 ≥2ms）再提高一档步长（最多每 4 节一个圆）；
        ///   · 开启后第一帧打一行 `[Debug] 碰撞盒：N 条蛇 / M 个圆 / 顶点 K`，降采样时再打一行（不刷屏）。
        /// 不改玩法：只读 <see cref="ISnake"/> 的位置 / 半径 / 存活标记，不写任何字段、不产生事件、不参与判定。
        /// </summary>
        public void DrawHitboxes(ArtPainter art, GameWorld world, Rect viewA, Rect viewB)
        {
            if (!HitboxDebug.Enabled)
            {
                // 从「开」变「关」的那一帧打一行收尾日志（之后连这一行都没有）
                if (_hitboxWasOn)
                {
                    _hitboxWasOn = false;
                    _hitboxLoggedOn = false;
                    _hitboxSlowSec = 0f;
                    _hitboxStep = 1;
                    Debug.Log("[Debug] 碰撞盒：已关闭（自本帧起 0 顶点）");
                }
                return;
            }
            if (world == null || art.Painter == null) return;

            _hitboxWasOn = true;
            MeshPainter p = art.Painter;
            int vertsBefore = p.VertexCount;
            _hitboxSnakes = 0;
            _hitboxCircles = 0;
            _hitboxWatch.Reset();
            _hitboxWatch.Start();

            IReadOnlyList<ISnake> snakes = world.Snakes;
            int snakeCount = snakes != null ? snakes.Count : 0;

            // 预算：先估这一帧「每节一个圆」要多少个，超预算就按比例隔节（步长只升不降，画面不会来回跳）
            int requested = 0;
            for (int i = 0; i < snakeCount; i++)
            {
                ISnake s = snakes[i];
                if (s == null || !s.Alive) continue;
                requested += s.Length + 1;
            }
            int step = _hitboxStep;
            if (PresConst.Hitbox.MaxCircles > 0 && requested > PresConst.Hitbox.MaxCircles)
            {
                int needed = Mathf.CeilToInt(requested / (float)PresConst.Hitbox.MaxCircles);
                if (needed > step) step = needed;
            }
            if (step > PresConst.Hitbox.MaxStep) step = PresConst.Hitbox.MaxStep;

            int circles = 0;
            for (int i = 0; i < snakeCount; i++)
            {
                ISnake s = snakes[i];
                if (s == null || !s.Alive) continue;

                Color32 color = s.IsPlayer ? HitboxPlayerColor : HitboxAiColor;
                float r = s.Radius;
                int segs = Mathf.Clamp(Mathf.RoundToInt(r * 0.72f), PresConst.Hitbox.MinSegments, PresConst.Hitbox.MaxSegments);
                float margin = r * 2f + 8f;

                // 身体：每节一个圆（隔 step 节；尾端也画 —— k 从 1 起，第 0 节由头的圆覆盖）
                int before = circles;
                for (int k = 1; k < s.Length; k += step)
                {
                    Vector3 w = SimSpace.ToWorld(s.GetSegment(k));
                    if (!InAnyView(w.x, w.y, margin, viewA, viewB)) continue;
                    if (!p.HasRoom((segs + 1) * 2, segs * 6)) break;
                    p.Ring(new Vector2(w.x, w.y), r, PresConst.Hitbox.LineWidth, segs, color);
                    circles++;
                }

                // 蛇头：HeadRadius 那一圈（撞墙 / 撞头判定）
                Vector3 hw = SimSpace.ToWorld(s.Head);
                if (InAnyView(hw.x, hw.y, r * 2.4f + 8f, viewA, viewB)
                    && p.HasRoom((segs + 1) * 2, segs * 6))
                {
                    p.Ring(new Vector2(hw.x, hw.y), CollisionRules.HeadRadius(s), PresConst.Hitbox.HeadLineWidth, segs, color);
                    circles++;
                }
                if (circles > before) _hitboxSnakes++;
            }

            _hitboxCircles = circles;
            _hitboxVerts = p.VertexCount - vertsBefore;
            _hitboxWatch.Stop();
            _hitboxMs = (float)_hitboxWatch.Elapsed.TotalMilliseconds;

            // 首次开启：一行证据（N 条蛇 / M 个圆 / 顶点 K + 隔节步长 + 帧内耗时）
            if (!_hitboxLoggedOn)
            {
                _hitboxLoggedOn = true;
                Debug.Log("[Debug] 碰撞盒：" + _hitboxSnakes + " 条蛇 / " + _hitboxCircles + " 个圆 / 顶点 "
                    + _hitboxVerts + "（隔 " + step + " 节一个圆 · 线宽 " + PresConst.Hitbox.LineWidth
                    + " · 帧内 " + _hitboxMs.ToString("0.00") + "ms）");
            }

            // 自适应降采样：帧内耗时占比连续 1s 超 15%（或 ≥2ms）就提高步长，打一行数据日志
            float frameMs = Time.unscaledDeltaTime * 1000f;
            bool slow = frameMs > 0.01f && (_hitboxMs / frameMs > PresConst.Hitbox.FrameShareLimit || _hitboxMs > 2f);
            if (slow) _hitboxSlowSec += Time.unscaledDeltaTime;
            else _hitboxSlowSec = 0f;
            if (_hitboxSlowSec >= PresConst.Hitbox.SlowWindowSec && _hitboxStep < PresConst.Hitbox.MaxStep)
            {
                _hitboxStep++;
                _hitboxSlowSec = 0f;
                string share = frameMs > 0.01f ? (_hitboxMs / frameMs * 100f).ToString("0.0") : "-";
                Debug.Log("[Debug] 碰撞盒：帧内 " + _hitboxMs.ToString("0.00") + "ms（占 " + share
                    + "%），降采样为每 " + _hitboxStep + " 节一个圆（顶点 " + _hitboxVerts + "）");
            }
        }

        // ------------------------------------------------------------------
        // 顶点预算保护（主页观战背景「蛇到画面中间就丢身体」的根因修法）
        // ------------------------------------------------------------------

        /// <summary>
        /// 本帧第 2 趟（蛇身主体）必须用掉的顶点 / 索引预算，由 <see cref="ReserveBodyPass"/> 每帧算一次。
        /// </summary>
        private int _bodyReserveVerts;
        private int _bodyReserveIndices;

        /// <summary>本帧因为预算不够而被降级（跳过）的光晕条数，用于一次性诊断日志。</summary>
        private int _glowSkipped;

        /// <summary>本帧"身体画不出来 ⇒ 连头一起跳过"的蛇数（见 DrawSnakeBodyPass 的 3b 守卫）。</summary>
        private int _bodySkipped;

        /// <summary>身体被跳过的诊断日志是否已经打过（每次进入播放只打一行）。</summary>
        private static bool _bodySkipLogged;

        /// <summary>光晕降级是否已经打过日志（每次进入播放只打一行，避免 60fps 刷屏）。</summary>
        private static bool _glowSkipLogged;

        // ------------------------------------------------------------------
        // 调试叠加层：碰撞盒描边（设置项「显示碰撞盒」，状态见 HitboxDebug）
        //   · 颜色：玩家（1P/2P）#63E4E4、AI #FF7A7A，都是 α0.7、只描边不填充；
        //   · 形状照真实判定：蛇身每节一个圆（半径 = snake.Radius），蛇头一个 HeadRadius 圆；
        //   · 关着时 DrawHitboxes 第一行就 return —— 零顶点、零遍历（见 PresConst.Hitbox 的说明）。
        // ------------------------------------------------------------------

        /// <summary>玩家碰撞圆颜色 #63E4E4 @ 0.7（与 UiArt.FocusCyan 同源，只在表现层用，不引 UI 依赖）。</summary>
        private static readonly Color32 HitboxPlayerColor = new Color32(0x63, 0xE4, 0xE4, 0xB3);

        /// <summary>AI 碰撞圆颜色 #FF7A7A @ 0.7。</summary>
        private static readonly Color32 HitboxAiColor = new Color32(0xFF, 0x7A, 0x7A, 0xB3);

        /// <summary>本帧碰撞盒叠加层用掉的 CPU 时间（毫秒；只在开关打开时测）。</summary>
        private readonly System.Diagnostics.Stopwatch _hitboxWatch = new System.Diagnostics.Stopwatch();

        private int _hitboxSnakes;
        private int _hitboxCircles;
        private int _hitboxVerts;
        private float _hitboxMs;
        private int _hitboxStep = 1;        // 当前隔节步长（1 = 每节一个圆）
        private bool _hitboxWasOn;
        private bool _hitboxLoggedOn;
        private float _hitboxSlowSec;

        /// <summary>
        /// 算这一帧"第 2 趟（蛇身主体）"的几何成本，作为**预留**写进 <see cref="_bodyReserveVerts"/> /
        /// <see cref="_bodyReserveIndices"/>。第 1 趟的 <see cref="DrawSnakeInkPass"/> 只在
        /// 「自己的光晕 + 这笔预留」都还放得下时才画光晕，于是"身体一定画得出来"变成硬约束。
        ///
        /// 为什么必须有这道保护（实测根因，别删）：
        ///   · <see cref="MeshPainter.HasRoom"/> 到上限后是**静默 return**（不抛异常、不写日志），
        ///     于是一帧里"谁排在后面谁消失"；蛇身主体正好排在**所有**食物 / 光晕 / 墨层之后；
        ///   · 光晕只在 `detail == true` 时画，而 detail = "蛇头距**视口中心** &lt; 1000"，
        ///     也就是**只有游到画面中间区域才会多花这 2/3 的几何**；
        ///   · 实测（tools/home-repro，主页固定镜头 2000×1125，8 条 240 节蛇，全部在中心）：
        ///     单独画每条 30772 顶点，8 条一起要 246176 + 食物 11714 = 257890 顶点、
        ///     索引 393216 恰好顶到 MeshPainter 的上限 ⇒ 顶点只用到 211351 就停了，
        ///     第 2 趟整趟被丢掉 —— 结果只有第 1 条蛇有身体，其余 7 条只剩光晕/墨层轮廓；
        ///     真机上蛇头走的是**独立的 sprite 层**（renderQueue 3001+），所以"身体没了、头还在"。
        /// 成本模型（每条蛇按细分点数 count 估，宁可高估）：
        ///   · 主体 StripGradRidge：5 顶点/点、24 索引/段；
        ///   · 主体外缘羽化：8 顶点/段、12 索引/段；
        ///   · 尾端圆盖（DrawTailCap + 两条脊）：固定 ~400 顶点 / ~900 索引。
        /// </summary>
        private void ReserveBodyPass()
        {
            _bodyReserveVerts = 0;
            _bodyReserveIndices = 0;
            _glowSkipped = 0;
            _bodySkipped = 0;
            for (int i = 0; i < _drawCount; i++)
            {
                int count = _drawList[i].Count;
                if (count < 2) continue;
                _bodyReserveVerts += 13 * count + 480;
                _bodyReserveIndices += 36 * count + 960;
            }
        }

        /// <summary>光晕这一层要用的顶点 / 索引（4 层等量 + 尾端圆盖），见 <see cref="ReserveBodyPass"/>。</summary>
        private static void GlowCost(int count, out int verts, out int indices)
        {
            int layers = PresConst.RenderQuality.GlowLayers;
            verts = layers * (2 * count + 8 * (count - 1)) + 260;
            indices = layers * (18 * (count - 1)) + 420;
        }

        /// <summary>墨层（描边条带 + 羽化 + 尾端圆盖）要用的顶点 / 索引。</summary>
        private static void InkCost(int count, out int verts, out int indices)
        {
            verts = 2 * count + 8 * (count - 1) + 40;
            indices = 6 * (count - 1) + 12 * (count - 1) + 120;
        }

        /// <summary>
        /// 把"本帧光晕被降级"这件事打一行日志（每次进入播放只打一次）。
        /// 降级是**有意的**（用光晕换身体），但要能在 logcat 里看到它真的发生过。
        /// </summary>
        private void ReportGlowSkippedIfFirst()
        {
            if (_glowSkipped <= 0 || _glowSkipLogged) return;
            _glowSkipLogged = true;
            Debug.Log("[Render] 顶点预算保护：本帧跳过 " + _glowSkipped
                + " 条蛇的外层光晕（保蛇身主体）；见 Renderer.ReserveBodyPass");
        }

        /// <summary>
        /// 把"本帧有蛇的身体没落进网格（于是连头一起跳过）"打一行日志（每次进入播放只打一次）。
        /// 正常单局 / 主页观战都到不了这个分支；一旦出现，说明这一帧的网格预算真的被吃光了，
        /// 看这一行就能知道"少了一条蛇"是预算保护生效，而不是渲染丢了。
        /// </summary>
        private void ReportBodySkippedIfFirst()
        {
            if (_bodySkipped <= 0 || _bodySkipLogged) return;
            _bodySkipLogged = true;
            Debug.Log("[Render] 顶点预算保护：本帧有 " + _bodySkipped
                + " 条蛇的身体没画出来，已连头一起跳过（绝不出现「无身之头」）；见 Renderer.DrawSnakeBodyPass");
        }

        /// <summary>
        /// 把采样折线细分一次（Catmull-Rom 取中点），消掉弯道外缘的多边形棱角。
        /// 蛇身本来是"每 2 节一个采样点"的折线，半径小、间距 18 时弯道会明显看到一条条弦；
        /// 细分后顶点数翻倍，轮廓接近原版 canvas 的二次曲线。
        /// 会就地把结果写回 _pts/_ts/_idx 并返回新点数（受 MaxSubdividedPoints 限制）。
        /// **中点公式**：均匀 Catmull-Rom 在 t = 0.5 处是 0.5(p1+p2) + 0.0625((p2-p0) - (p3-p1))
        /// （等价于"控制点 c1 = p1+(p2-p0)/6、c2 = p2-(p3-p1)/6 的三次贝塞尔取中点"）。
        /// 旧代码写的是 0.125，等于把切线项放大一倍 —— 高曲率段会过冲，拐弯处出现细小的波纹；已改回 0.0625。
        /// </summary>
        private int SubdividePath(int count)
        {
            if (count < 2) return count;
            int max = PresConst.Snake.MaxSubdividedPoints;
            int outCount = 0;
            for (int i = 0; i < count - 1; i++)
            {
                Vector2 p0 = _pts[i > 0 ? i - 1 : i];
                Vector2 p1 = _pts[i];
                Vector2 p2 = _pts[i + 1];
                Vector2 p3 = _pts[i + 2 < count ? i + 2 : i + 1];

                if (outCount >= max) break;
                _ptsSmooth[outCount] = p1;
                _tsSmooth[outCount] = _ts[i];
                _idxSmooth[outCount] = _idx[i];
                outCount++;

                if (outCount >= max) break;
                Vector2 mid = (p1 + p2) * 0.5f
                    + ((p2 - p0) - (p3 - p1)) * 0.0625f;
                _ptsSmooth[outCount] = mid;
                _tsSmooth[outCount] = (_ts[i] + _ts[i + 1]) * 0.5f;
                // 采样下标同样取中点：脉冲按节存放，落在两节中间时取靠近的那一节即可
                _idxSmooth[outCount] = (_idx[i] + _idx[i + 1]) / 2;
                outCount++;
            }
            if (outCount < max)
            {
                _ptsSmooth[outCount] = _pts[count - 1];
                _tsSmooth[outCount] = _ts[count - 1];
                _idxSmooth[outCount] = _idx[count - 1];
                outCount++;
            }

            for (int i = 0; i < outCount; i++)
            {
                _pts[i] = _ptsSmooth[i];
                _ts[i] = _tsSmooth[i];
                _idx[i] = _idxSmooth[i];
            }
            return outCount;
        }

        /// <summary>
        /// **转角松弛**（第 2 项修法）：给绘制点列设一个最小弧度，消除急转弯处的锐角/折角。
        ///
        /// 为什么需要（实测根因，见 tools/render-verify）：身体点列是"按 SegDist 抽样的 trail + Catmull-Rom 中点"，
        /// 满舵（最小转弯半径 77）时每 18 单位只转 13.4°，本身不尖；真正尖的是三类**非稳态**：
        ///   · 长蛇抽稀采样（300 节 ⇒ 每 1.28 节一个采样点，弦长 ~23~52）时，一个采样点就吃掉 38° 以上的转折；
        ///   · 拖拽链"只拉不推"（Snake.Update 第 6 步）在头突然掉头时会把某一节拽到邻居的另一侧，形成**折返尖点**；
        ///   · 细分中点在上述尖端处过冲，把尖点搬到中点附近（实测最尖的点常是细分点）。
        /// 实测（tools/render-verify，60fps，真 Snake.Update，9 个场景：满舵 16/120/300 节、甩头 16/120/300 节、
        /// 加速 16/300 节、直线）：改前细分为止后最尖 **80.8°**（120 节满舵）/ 100.4°（16 节加速）/ 132.0°（300 节）；
        /// 而**采样折线本身**更尖（53.9° / 51.5°，300 节一类甚至 0.4° 的折返）。
        /// 目标：任意相邻三点夹角 ≥ <see cref="PresConst.Snake.MinCornerAngleDeg"/>（=150°，单点转折 ≤ 30°）——
        /// 改后这 9 个场景的最尖值是 **155.4°**，没有任何一个顶点 &lt; 150°。
        ///
        /// 为什么选"角度松弛"而不是"曲率限制"：
        ///   · 曲率限制要先求局部转弯半径再把点推到目标弧上，非稳态折返处半径趋近 0（实测夹角 0.4°，半径 &lt; 1 单位），
        ///     公式退化、还要迭代收敛判据；而松弛只做"超限点朝邻居中点挪一点"，对退化输入天然安全；
        ///   · 松弛是**逐点独立**的（Jacobi 每遍从同一份快照读数），不引入跨点状态，也不会改变点的个数 / 顺序 /
        ///     t / 节号映射 ⇒ 顶点数、draw call、颜色分布都不受影响（只有位置变了）；
        ///   · 位移只发生在**夹角 &lt; 150° 的点**上：直线 / 缓弯 / 满舵稳态圆（166.5°）逐位不变，单条蛇的观感原样保留
        ///     （实测直线 16 节整帧位移 0.00 单位、逐像素与改前完全一致）。
        ///
        /// **分两级调用**（DrawSnakes 里就是这么用的）：采样折线上先摊一遍（节距 18~52，弧长足够，180° 的折返
        /// 能摊到 3~4 个采样点上），细分之后再摊一遍收掉残留锐角 —— 细分本身会把每个顶点的转折分给两个中点
        /// （各减半），所以"先摊再细分"比"细分后再摊"收敛快得多、位移也小得多。
        ///
        /// 三条安全性：
        ///   · 头点（0）与尾点（count-1）**不动** ⇒ 蛇头位置 = 模拟蛇头，尾巴不会往回缩；
        ///   · 单次位移上限 = CornerRelaxEdgeCap × 该点较短邻边长（0.6）⇒ 永远不会被拉过邻居、不会自交翻转；
        ///   · 位移朝"两侧邻居中点"（弦中点）⇒ 一阶不改弦长。实测两级的合计位移 ≤ 12.1 单位，
        ///     而**绘制中心线到模拟身体节点的最远距离**最大 13.2 单位（身体半宽 22）⇒ 画出来的条带仍然完整
        ///     覆盖模拟身体，没有"缩水"；折线长度变化只出现在折返尖点上（把自叠的那一小截摊平，如 -0.7%~-4.7%，
        ///     16 节加速的极端折返 -13.7%），直线 / 缓弯是 0.000%。
        /// 每帧成本：3 遍 × 2 级 × count 点（8 条蛇 × ≤480 点）≈ 2.3 万次点积，0 分配。
        /// </summary>
        private void RelaxCorners(int count)
        {
            int iters = PresConst.Snake.CornerRelaxIterations;
            float gain = PresConst.Snake.CornerRelaxGain;
            if (iters <= 0 || count < 3 || !(gain > 0f)) return;

            float minEdge = PresConst.Snake.CornerRelaxMinEdge;
            float edgeCap = PresConst.Snake.CornerRelaxEdgeCap;
            // cos(150°) = -0.866：夹角比它更小（点积更大）才需要松弛；直线 / 缓弯一律不动。
            float thresholdCos = Mathf.Cos(PresConst.Snake.MinCornerAngleDeg * Mathf.Deg2Rad);

            for (int iter = 0; iter < iters; iter++)
            {
                // Jacobi：整遍都从同一份快照读数（不读刚写过的邻居），左右对称、不会把点成串拖走
                for (int i = 0; i < count; i++) _ptsSmooth[i] = _pts[i];
                for (int i = 1; i < count - 1; i++)
                {
                    Vector2 a = _ptsSmooth[i - 1];
                    Vector2 b = _ptsSmooth[i];
                    Vector2 c = _ptsSmooth[i + 1];
                    float ux = a.x - b.x;
                    float uy = a.y - b.y;
                    float vx = c.x - b.x;
                    float vy = c.y - b.y;
                    float lu = Mathf.Sqrt(ux * ux + uy * uy);
                    float lv = Mathf.Sqrt(vx * vx + vy * vy);
                    if (lu < minEdge || lv < minEdge) continue;   // 退化点：条带四边形本身是一条缝，无所谓
                    float cos = (ux * vx + uy * vy) / (lu * lv);
                    if (cos <= thresholdCos) continue;

                    float dx = ((a.x + c.x) * 0.5f - b.x) * gain;
                    float dy = ((a.y + c.y) * 0.5f - b.y) * gain;
                    float limit = edgeCap * (lu < lv ? lu : lv);
                    float d2 = dx * dx + dy * dy;
                    if (d2 > limit * limit)
                    {
                        float k = limit / Mathf.Sqrt(d2);
                        dx *= k;
                        dy *= k;
                    }
                    _pts[i] = new Vector2(b.x + dx, b.y + dy);
                }
            }
        }

        /// <summary>
        /// 逐点着色：四段渐变 + 亮度脉冲 + 内部高光脊 + 并集墨层的预合成色，**全部烘进顶点**。
        /// 分两趟之后这段只在**收集阶段**跑一次（两趟都读 _slot 快照），所以顺手把脉冲也存进 _pulse，
        /// 第 1 趟画 4 层光晕时不再逐层 snake.GetPulse(_idx[i]) 查 4 遍。
        /// 亮度脉冲以前是"每个采样点画一个半透明白圆盘"，那是真机上"蛇身一节一节色带"的主因：
        ///   · 圆盘半径随 pulse 逐点跳变（0.55R…1.05R），10 段的多边形在 1R 半径下棱角直接可辨；
        ///   · 圆盘互相重叠，alpha 逐个相加（0.22 → 0.40 → …）→ 覆盖区一片一片地更白，边界就是横向台阶；
        ///   · 细分之后点数翻倍，而 _idx（节下标）没跟着细分 → 脉冲取到错节，台阶更乱（旧代码的真 bug）。
        /// 现在 pulse 只改**顶点色**（往暖白提亮）和**半宽**（鼓 5%），沿长度是连续插值，零叠层、零多边形边。
        /// "扫光"的波形（波前在动、6~9 节拖尾）由 Snake.FillPulse 每帧写进 _pulse；这里只做像素级映射。
        /// </summary>
        private void BuildPointShading(Snake snake, SnakeSkin skin, int count, float r)
        {
            for (int i = 0; i < count; i++)
            {
                float pulse = snake.GetPulse(_idx[i]);
                if (pulse < 0f) pulse = 0f;
                _pulse[i] = pulse;

                Color32 body = skin.Body.Eval(_ts[i]);
                // 加色提亮（不是往纯白混）：峰值 = pulse × PulseTint（普通食物 ≤0.35、金果 ×1.4）。
                // 提亮色 = 主体色 × (1 - PulseWhite) + 暖白 × PulseWhite —— 绿蛇扫过去是暖黄绿，不会变成一条白带。
                if (pulse > 0.004f) body = SweepHighlight(body, pulse * PresConst.Snake.PulseTint);

                _cols[i] = body;
                // 高光脊的颜色由**这一节的主体色**派生，所以扫光经过时高光跟着一起亮，不会分成两块；
                // 扫光峰值处再额外往白推（SweepRidgeWhite）—— 身体受 "+0.35" 约束，靠这条 specular 线读出"亮光"
                float swell = pulse > 1f ? 1f : pulse;
                float ridgeBase = skin.WebPaletteIndex >= 0 ? 0.5f : PresConst.Snake.HighlightAlpha;
                float ridgeWhite = ridgeBase
                    + (1f - ridgeBase) * PresConst.Snake.SweepRidgeWhite * swell;
                _colsRidge[i] = skin.WebPaletteIndex >= 0 && swell == 0f ? WebSixHeads.Shade(body, 50, 255) : PresColor.C32(PresColor.Mix(body, Color.white, ridgeWhite));

                _half[i] = r * (1f + swell * PresConst.Snake.PulseSwell);

                // ---- 并集墨层的逐点颜色：把"13% 光晕 + 50% 深色描边"预合成成**不透明**的一色 ----
                // 为什么不再直接用半透明描边（根因，别改回去）：描边条带自己交叠时 alpha 会累加
                // 0.5 → 0.75 → 0.875，自交处越深越黑，读起来就是"第 3、4 层"；而墨层是**不透明**的，
                // 同一色重叠多少次都还是同一色 —— 第 3 层及更深的轮廓全部并进这一块墨里。
                // 合成顺序与旧画法逐像素等价：光晕先压在背景上，描边（alpha 0.5）再压在它上面。
                // 扫光经过时墨色跟着一起亮（跟旧版一致：被压在下面的光晕本来就在变亮）。
                if (skin.WebPaletteIndex >= 0)
                {
                    _ink[i] = WebSixHeads.Shade(body, 30, 0);
                    continue;
                }
                Color inkGlow = PresColor.Mix(skin.Main, Color.white, pulse * 0.5f);
                float inkGlowA = PresConst.Snake.GlowAlpha + pulse * PresConst.Snake.SweepGlowAdd;
                Color inkUnder = PresColor.Mix(PresConst.Snake.InkBase, inkGlow, inkGlowA);
                Color inkColor = PresColor.Mix(inkUnder, PresPalette.SnakeOutline, PresPalette.SnakeOutline.a);
                inkColor.a = 1f;
                _ink[i] = inkColor;
            }
        }

        /// <summary>
        /// **第 1 趟**：一条蛇的墨层 —— 外层光晕（4 层同心 + 尾端圆盖）+ 并集墨层（不透明描边 + 尾端圆盖）。
        ///
        /// 为什么整条蛇的墨层合成**一条**带子（而不是拆成"身体段 / 前导段"两条）：
        /// 墨层是不透明的同一色，两条带子在接缝处重叠一整段，像素完全一样，但要多提交一份顶点；
        /// 而第 1 趟里它已经不再和主体交错（主体全在第 2 趟），拆段唯一的作用就没了。
        /// 提交顺序仍然 **尾 → 头**（CopyInkReversed）：扫光经过时墨色逐点变化，同一条蛇自交处
        /// 让靠头的一侧压在上面 —— 与拆段之前逐像素一致。
        ///
        /// 光晕为什么也放在第 1 趟：它是身体外圈的半透明带（半径到 R+15）。若留在第 2 趟，
        /// 上层蛇的光晕会横着涂在下层蛇的身体上（13% 的色带，正好把"没有黑边"的干净交叠处再糊一条），
        /// 而它本来就属于"轮廓层"，和墨层同一趟、同一顺序才自洽。
        /// </summary>
        private void DrawSnakeInkPass(ArtPainter art, SnakeDrawRecord rec, bool joinWebHeadGlow)
        {
            MeshPainter p = art.Painter;
            int count = rec.Count;
            float r = rec.Radius;
            Vector2[] pts = rec.Pts;
            float[] pulse = rec.Pulse;

            // ---- 1. 外层光晕：4 层同心嵌套（外宽内窄、外淡内浓），叠成一条连续单调下降的亮度剖面 ----
            // 改法（上一版是"一条等 α 条带 + 2px 外缘羽化"）：那一版从描边外缘到 R+15 的 12px 里 α 恒为
            // 0.13，只有最外 2px 掉到 0 —— 亮度剖面是一段平台 + 一级台阶，眼睛读到的就是"一条有明确边界
            // 的色带"（实测外缘 3px 内掉 26 级亮度、6 倍放大仍是一条刀切边）。
            // 现在把 0.13 拆成 4 层，每层只贡献 1/4：半宽按 100/78/56/34% 收窄，每层外缘的过渡带
            // （GlowFeatherPx=3.3 = 相邻两层的半宽差）首尾相接 ⇒ 四段等量下降的斜坡拼成一条从内缘
            // 13% 到外缘 0 的**等斜率**斜坡，逐像素都在降，没有平台、没有台阶。
            // 不变量：内缘位置（贴描边 r+3）不变、实体半宽 R+GlowExtra/2 不变、合成峰值仍是 GlowAlpha。
            //
            // **预算门禁**（见 ReserveBodyPass）：光晕是全帧最贵的一层，且只在"蛇头距视口中心 &lt; 1000"
            // （= 画面中间区域）时才画。放得下才画；放不下就先牺牲这一层，把预算留给第 2 趟的蛇身主体 ——
            // 宁可少一圈柔光，也不能整条身体消失（真机症状：蛇游到中间就只剩头）。
            int glowV;
            int glowI;
            GlowCost(count, out glowV, out glowI);
            int inkV;
            int inkI;
            InkCost(count, out inkV, out inkI);
            bool glowFits = p.HasRoom(glowV + inkV + _bodyReserveVerts, glowI + inkI + _bodyReserveIndices);
            if (rec.Detail && glowFits)
            {
                int layers = PresConst.RenderQuality.GlowLayers;
                float halfExtra = PresConst.Snake.GlowExtra * 0.5f;
                float glowAlpha = PresConst.Snake.GlowAlpha;
                float[] layerWidth = PresConst.RenderQuality.GlowWidth;
                float[] layerComposite = PresConst.RenderQuality.GlowComposite;
                // 逐点宽度 / α 系数：曲率限宽（急弯内侧不再自叠）+ 头端收窄（光晕沿蛇头轮廓收尖）。
                bool joined = joinWebHeadGlow && WebSixHeads.Cell(rec.Skin.HeadStyle) >= 0;
                BuildGlowWidthScale(pts, count, r, CollisionRules.HeadRadius(rec.Snake), joined);
                Vector2 firstSegment = pts[1] - pts[0];
                for (int layer = 0; layer < layers; layer++)
                {
                    float gr = r + halfExtra * layerWidth[layer];
                    float cPrev = layer > 0 ? layerComposite[layer - 1] : 0f;
                    float cCur = layerComposite[layer];
                    // 光晕逐点调色：扫光经过的那几节额外加亮（"加色"落在**身体外圈**，和原型的 additive 光斑同观感）。
                    // 复用 _halfTail / _colsTail（第 2 趟拆段时才会再用到的临时缓冲）：零分配。
                    for (int i = 0; i < count; i++)
                    {
                        // Keep the existing sweep envelope; only the ordinary halo bridges the neck.
                        float gp = joined ? pulse[i] * _glowSweepWeight[i] : pulse[i];
                        // 半宽 = 该层基准半宽 × 逐点系数：四层乘同一个 s_i ⇒ 同心关系不变。
                        _halfTail[i] = gr * _glowW[i];
                        // 扫光：目标**合成**α = (0.13 + gp×0.34) × 收窄/曲率淡出系数，
                        // 再按累计表折算成"这一层该出多少"：a = (C_k - C_{k-1})·u·f / (1 - C_{k-1}·u·f)。
                        // f = 1 时与改前逐位一致（直线 / 缓弯 / 满舵稳态圆的 f 恒为 1）。
                        float u = (glowAlpha + gp * PresConst.Snake.SweepGlowAdd) / glowAlpha;
                        float f = _glowFade[i];
                        float a = (cCur - cPrev) * u * f / (1f - cPrev * u * f);
                        // 扫光段的光晕同时往暖白偏（最多 50%），保证是"亮光"而不是"更绿的绿"
                        _colsTail[i] = PresColor.WithAlpha(
                            PresColor.Mix(rec.Skin.Main, Color.white, gp * 0.5f), a);
                    }
                    p.StripGrad(pts, count, _halfTail, _colsTail);
                    // 每层外缘都带过渡带：四段过渡带首尾相接 = 整条光晕都在渐隐（不是"平台 + 收边"）。
                    // 降档时层数变少、层间羽化变宽（PresConst.RenderQuality.GlowFeather 逐层给值），剖面照样单调。
                    float feather = PresConst.RenderQuality.GlowFeather[layer];
                    p.StripFeather(pts, count, _halfTail, _colsTail, null, feather);
                    if (joined) WebSixHeadGlow.DrawLayer(p, pts[0], firstSegment, _halfTail[0], feather, _colsTail[0]);
                }
                // 尾端圆盖：整条光晕只画一次（不是每层一个盘）—— 盘面按**同一份径向剖面**分环带，
                // 见 DrawGlowCap。放在 4 层之后 = 盖在最上面，与四层条带的合成结果同一口径。
                // 系数取**圆盖自己的基础口径**（_glowCapW / _glowCapA，见 BuildGlowWidthScale）：
                // 头端收窄（尾巴上恒为 1）× 尾端渐隐（尾尖 0.45），**不含曲率限宽 / 曲率淡出** ——
                // 曲率那一条是给条带防自叠的，圆盖照乘的后果是高速卷尾时圆盖整块消失（尾巴裸着）。
                float gpTail = pulse[count - 1];
                Vector2 tailDir = count >= 2 ? pts[count - 1] - pts[count - 2] : Vector2.zero;
                float tailW = _glowCapW;
                float tailFade = _glowCapA;
                DrawGlowCap(p, pts[count - 1], tailDir, r,
                    (glowAlpha + gpTail * PresConst.Snake.SweepGlowAdd) / glowAlpha * tailFade,
                    PresColor.Mix(rec.Skin.Main, Color.white, gpTail * 0.5f), tailW);
            }
            else if (rec.Detail)
            {
                // detail 亮着但预算不够：这一条的外层光晕本帧跳过（只丢柔光，不丢身体/轮廓）。
                _glowSkipped++;
            }

            // ---- 2. 并集墨层（卡通硬边）：整条一条带子 + 外缘 1px 羽化 + 尾端圆盖 ----
            // 条带是四边形、头尾不会自己收圆，尾端补一个圆盘，否则尾巴是方角（真机上能看到"深色方框"套住蛇身）。
            // 羽化必须挂在这一层上：整条蛇与背景对比最强的一圈硬边就在这里。
            // 同样走预算门禁：墨层排在主体之前，预算不够时也要先让位给主体（描边丢了仍认得出蛇）。
            if (!p.HasRoom(inkV + _bodyReserveVerts, inkI + _bodyReserveIndices)) return;
            int n = CopyInkReversed(rec);
            float outlineR = r + PresConst.Snake.OutlineExtra * 0.5f;
            p.StripGrad(_ptsTail, n, outlineR, _inkTail, PresConst.RenderQuality.EdgeFeather);
            // 尾端圆盖：半径取"尾点条带半宽 + 描边半宽"，与第 2 趟那个半圆尾盖同心同宽 ——
            // 旧写法固定用 r+3，脉冲把尾巴鼓起来时（half > r）尾盖会压掉描边，尾端露出一圈亮边。
            float tailHalf = rec.Half[rec.Count - 1];
            float capR = tailHalf + PresConst.Snake.OutlineExtra * 0.5f;
            if (capR < outlineR) capR = outlineR;
            p.Disc(_ptsTail[0], capR, PresConst.Snake.CapSegments, _inkTail[0]);
        }

        /// <summary>
        /// **第 2 趟**：一条蛇的身体（主体 + 内部高光脊 + 羽化 + 圆尾盖）+ 增益 + 蛇头 + 状态环
        /// （render.js 468-724 行）。**沿长度的明暗过渡一律走顶点色插值**，
        /// 不再有"逐点画圆盘"或"再叠一条半透明条带"——那两者都会在真机上变成一节一节的横向色带。
        ///
        /// 主体为什么还要拆"身体段 → 前导段"两组（组内一律 尾→头 提交）：
        /// 一条蛇的全部层都进同一张 Mesh（1 个 draw call、z 全为 0），自交处谁压谁只由三角形的提交顺序决定。
        /// 两条硬约束决定了下面的结构：
        ///   ① "后画的层级更高"：同一条带子里点列按 尾 → 头 提交（CopySegmentReversed），
        ///      所以自交处**靠头的一侧**一定压在靠尾的一侧之上；
        ///   ② "头 + 脖子永远在最上"：前导段整段最后画，头钻进自己身体里时不会反过来被身体盖住。
        /// 接缝：前导段与身体段**重叠一整段**（身体段从 leadEnd-1 起画），
        /// 重叠区两段用同一份 _cols/_half（同色不透明，见 DrawSnakeRibbon），叠上去不会变深，也不会漏缝。
        /// 注意层序与第 1 项修法的关系：自重叠处那条第 2 层深色分隔线属于**墨层**，墨层全在第 1 趟
        /// ⇒ 两趟之后它并进合并外轮廓（与跨蛇重叠同一条规则）；而"靠头一侧在上"的层次完全不变。
        /// </summary>
        private void DrawSnakeBodyPass(ArtPainter art, SnakeDrawRecord rec, GameWorld world, float time)
        {
            MeshPainter p = art.Painter;
            Snake snake = rec.Snake;
            SnakeSkin skin = rec.Skin;
            int count = rec.Count;
            float r = rec.Radius;

            // 身体这一趟写进网格之前的顶点水位：画完之后用它判"身体到底有没有真的落到网格里"
            // （MeshPainter 到硬上限后是静默丢弃，不抛异常 —— 只有顶点数能证明它写没写）。
            int vertsBefore = p.VertexCount;
            int leadEnd = rec.LeadEnd;
            if (leadEnd <= 0)
            {
                // 太短的蛇（分不出两段）：整条一次画完，只有 1 层；提交顺序照样 尾 → 头
                int whole = CopySegmentReversed(rec, count - 1, 0);
                DrawSnakeRibbon(p, _ptsTail, whole, _halfTail, _colsTail, _colsRidgeTail, true, r);
            }
            else
            {
                // 身体段（靠尾一侧）= [leadEnd-1, count-1]：从尾端开始提交（尾 → 头）
                int bodyStart = leadEnd - 1;
                int bodyCount = CopySegmentReversed(rec, count - 1, bodyStart);
                DrawSnakeRibbon(p, _ptsTail, bodyCount, _halfTail, _colsTail, _colsRidgeTail, true, r);
                // 前导段（头 + 脖子）= [0, leadEnd]：最后画 ⇒ 它永远是最上面那一层；
                // 头那一端由蛇头盖住，不需要圆盖。段内同样 尾 → 头 提交。
                int leadCount = CopySegmentReversed(rec, leadEnd, 0);
                DrawSnakeRibbon(p, _ptsTail, leadCount, _halfTail, _colsTail, _colsRidgeTail, false, r);
            }

            // ---- 3b. 身体一个顶点都没写进去 ⇒ 这条蛇的**头也不提交**（"只剩头"的结构性禁止）----
            // 为什么必须有这一条（用户报的「蛇经过中间区域只剩一个头」的落点）：
            //   · 蛇身（光晕 / 墨层 / 主体 / 身体上的增益）全在战场主网格里（ArenaCanvas，renderQueue 3000）；
            //   · 蛇头走**独立的素材层**（ArtSpriteLayer，renderQueue 3001+），与主网格**不是同一份预算**，
            //     也不受 MeshPainter 的硬上限约束；
            //   · 而 MeshPainter 到 PresConst.VertexHardLimit 之后是**静默丢弃**（不抛异常、不打日志）；
            //   ⇒ 只要"这一帧的网格预算被吃光"，唯一还能出画的就是头，画面必然是"无身之头"。
            // 守卫口径：身体条带的顶点数一个都没涨（预算不够 / 被跳过）就整条蛇这一帧不出画，
            // 并打一行日志说明是谁吃掉了预算。宁可少一条蛇，也不出现"头浮在背景上"这种一眼假的画面。
            // （光晕的降级已经在第 1 趟里先让位，见 ReserveBodyPass；这里守的是最后一道。）
            if (p.VertexCount <= vertsBefore)
            {
                _bodySkipped++;
                return;
            }

            // ---- 4. 增益：磁铁范围环 / 加速呼吸光晕（render.js 664-703 行）----
            float magnetLeft = snake.BuffLeft(PowerupType.Magnet);
            if (magnetLeft > 0f)
            {
                Vector2 head = SimSpace.ToWorld(snake.Head);
                p.DashedRing(head, GameConfig.Powerups.Magnet.Radius, PresConst.Snake.MagnetRingWidth,
                    24, 0.5f, -time * 17f, PresColor.WithAlpha(PresColor.Hex(GameConfig.Powerups.Magnet.Color), 0.3f));
            }
            float boostLeft = snake.BuffLeft(PowerupType.Boost);
            if (boostLeft > 0f)
            {
                float a = PresConst.Snake.BoostGlowAlpha + PresConst.Snake.BoostGlowPulse * Mathf.Sin(time * 9f);
                Color boostColor = PresColor.WithAlpha(PresColor.Hex(GameConfig.Powerups.Boost.Color), a);
                float boostHalf = r + PresConst.Snake.BoostGlowExtra * 0.5f;
                p.Strip(rec.Pts, count, boostHalf, boostColor);
                // 尾端圆盖（用户反馈「加速时尾部没有被特效完整覆盖」的**正因**）：
                // Strip 是一条四边形带子，头尾都是**平的端面**；蛇身的其余三层（墨层 / 主体 / 外发光）
                // 都在尾端补了圆盖，只有加速光晕没有 ⇒ 尾巴那枚 r×0.98 的**圆形端头**从平端面后面
                // 露出来一圈（实测 straight16 + 加速、8 倍放大：尾巴是一枚 22 单位半径的半圆，
                // 加速光晕从尾点起是一条竖直的平切边，半圆整块落在光的外面）。
                // 修法照抄外发光那套：只画**切向的半个圆**（身体一侧由条带自己盖住，半圆盘不与条带
                // 重叠 ⇒ 不会出现 0.24+0.24 的亮斑），半径 = 条带半宽（r + BoostGlowExtra/2）、
                // α 与条带同一个值；外缘补一条 BoostGlowCapFeather 的过渡带，避免在尾巴上切出一道硬圆弧。
                // 与条带同一个提交位置（身体之后）⇒ 它盖住身体圆盖与墨层外缘，口径与两侧一致。
                // 顶点成本：中心扇 3·segs + 过渡带 4·segs（segs = CapSegments/2 = 12）→ 84 顶点 / 108 索引，
                // 只在吃了加速的那 5 秒里、每条蛇一张，相对整帧 2 万顶点是可忽略的；放不下就整张不画
                // （绝不画半张：半个圆弧本身就是"看得见的边界"）。
                // 附：尾巴被拖拽链卷紧（满舵 + 加速 4 秒，点距掉到 2.4~4.8、曲率半径 6~20）时，这条
                // 64 单位宽的条带会在尾端折成一片针状三角形（实测 119 个、spike 4294，读起来是黄色星芒）。
                // 那是"宽条带 + 退化路径"的几何必然，与本条反馈（覆盖）无关、改前就有；圆盖能盖住其中
                // 一部分，但根治需要先把模拟侧的拖拽链压缩处理掉（Core/Snake.cs，不在本次改动范围）。
                int boostCapSegs = PresConst.Snake.CapSegments / 2;
                if (boostCapSegs < 5) boostCapSegs = 5;
                if (p.HasRoom(7 * boostCapSegs, 9 * boostCapSegs))
                {
                    Vector2 boostDir = count >= 2 ? rec.Pts[count - 1] - rec.Pts[count - 2] : Vector2.zero;
                    DrawFlatCap(p, rec.Pts[count - 1], boostDir, boostHalf,
                        PresConst.Snake.BoostGlowCapFeather, boostColor);
                }
            }

            // ---- 5. 头的参数（程序化四层 / 皮肤头像共用同一套中心·朝向·半径）----
            Vector2 headWorld = SimSpace.ToWorld(snake.Head);
            // 画头朝向 = 渲染侧低通后的角度（HeadViewSmooth）；**不是** snake.Heading ——
            // 12 Hz 的台阶只在这里被抹平，玩法仍用 snake.Heading（转向限幅 / 碰撞 / 相机注视 / 名次判定）。
            float headAngle = rec.HeadAngle;
            Heads.Params hp = default(Heads.Params);
            hp.Center = headWorld;
            hp.HeadingRad = headAngle;   // 低通后的画头角（不是 snake.Heading；玩法仍用后者）
            hp.Radius = CollisionRules.HeadRadius(snake);
            hp.BaseColor = skin.HeadColor;
            hp.Accent = skin.Cosmetic == null ? skin.Main : skin.Cosmetic.AccentColor;
            hp.Detail = rec.Detail;
            hp.Time = time;
            hp.Open = Mathf.Clamp01(snake.HeadPulse * 1.1f);
            hp.LookDirWorld = skin.HeadStyle == SkinCatalog.DefaultId ? LookDirection(snake, gameWorld, headAngle) : Vector2.zero;
            hp.Mistake = !snake.IsPlayer && MistakeOf(snake.Id);
            hp.Frozen = snake.IsPlayer && snake.Frozen;
            hp.IsPlayer = snake.IsPlayer;
            hp.ColorIndex = skin.ColorIndex;   // 彩色头底用"世界层分配的颜色索引"，不是渲染序号


            WebSixHeads.Draw(art, hp, skin.HeadStyle, Color.white, skin.Cosmetic);

            // ---- 6. 无敌虚线环（render.js 597-609 行）----
            if (snake.Immune && !snake.Frozen)
            {
                p.DashedRing(headWorld, hp.Radius * PresConst.Snake.ImmuneRing, Mathf.Max(1.6f, r * 0.14f),
                    12, 0.5f, -time * 25f, PresPalette.ImmuneRing);
            }
        }

        // ------------------------------------------------------------------
        // 拆段绘制：头 + 脖子（前导段）压在身体之上
        // ------------------------------------------------------------------
        /// <summary>
        /// 逐点算光晕的**宽度系数**（_glowW）与 **α 系数**（_glowFade）：
        ///   ① **曲率限宽**（急弯内侧亮竖线的根因修法）：s_i = min(1, 0.85 × R_i / (r+15))，
        ///      R_i = ±3 点的外接圆半径；s ≤ 0.7 时 α 线性淡到 0。
        ///      **端点必须凑齐三个不同的点**（见下），否则 i=0 / i=count-1 的半径恒为 0。
        ///   ② **头端收窄**：最后 <see cref="PresConst.Snake.HeadGlowTaperHeadRadii"/> 个头半径内，
        ///      半宽收到**蛇头半径**（16 节 ≈ 0.67×）、α 收到 0；收窄段从 2.6 个头半径缩到 1.1，
        ///      把光晕还给脖子（2.6 时 16 节蛇的脖子落在 22% 以下的 α 上 —— 用户看到的"秃头"）。
        ///      半宽用平方 ease、α 用线性 ease：平方让收口贴住蛇头（领口），线性避免
        ///      1.1 个头半径的短段里 α 被压掉大半（那会把"秃"从脖子搬到贴头那一圈）。
        ///   ③ **尾端 α 渐隐**：最后 <see cref="PresConst.Snake.TailGlowTaperSegDist"/> 个节距内
        ///      α 从 1 收到 <see cref="PresConst.Snake.TailGlowTaperFloor"/>，再由尾端圆盖收到 0。
        /// 三者相乘后交给四层共用（层与层仍严格同心）。**点的个数、顺序、t、节号映射都不变** ⇒ 顶点数不变。
        ///
        /// 为什么不是"四层各自重算法线"（用户给的第二个选项）：四层本来就是同一份 pts + 同一份
        /// StripNormal，同心关系一直是成立的（查过了：`p.StripGrad(pts, count, ...)` 四层都传 pts）。
        /// 真正的原因是**内侧偏移半径 = R − w 变成负数**，属于几何折叠，跟法线是否同心无关。
        /// 为什么不是"限制细分后的最小点距"（第三个选项）：折线的局部曲率半径由几何决定
        /// （R ≈ 边长/(2·sin(转角/2))），加密采样时边长与转角同比例缩小、R 不变 ——
        /// 加密只会让折叠处出现更多更细的针状三角形，不会消除折叠。
        ///
        /// 成本：每条蛇一次 O(count)，8 条蛇 × ≤480 点 × 4 次 sqrt ≈ 1.5 万次 sqrt/帧，0 分配。
        /// </summary>
        private void BuildGlowWidthScale(Vector2[] pts, int count, float r, float headRadius, bool joined)
        {
            float wMax = r + PresConst.Snake.GlowExtra * 0.5f;
            float safe = PresConst.Snake.GlowCurveWidthSafe;
            float wMin = PresConst.Snake.GlowCurveWidthMin;
            float fadeBelow = PresConst.Snake.GlowCurveFadeBelow;
            // 归一化分母：调参时把 0.7 改成 1 也不会除零（否则整条光晕变成 NaN、网格全黑）
            float fadeDen = 1f - fadeBelow;
            if (fadeDen < 1e-3f) fadeDen = 1e-3f;
            float taperLen = PresConst.Snake.HeadGlowTaperHeadRadii * headRadius;
            float wKeep = PresConst.Snake.HeadGlowTaperWidthMin;
            bool taperOn = taperLen > 0.5f;      // 0 = 关闭头端收窄（回到"蛇头中心一刀切"的旧观感）
            if (!taperOn) taperLen = 1e9f;
            // 蛇头处的半宽系数 = 头半径 / 光晕半宽（16 节 ≈ 0.67、120 节 ≈ 0.84），夹在 [wKeep, 1]
            float headW = headRadius / wMax;
            if (headW > 1f) headW = 1f;
            if (headW < wKeep) headW = wKeep;
            float arc = 0f;

            for (int i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    float ddx = pts[i].x - pts[i - 1].x;
                    float ddy = pts[i].y - pts[i - 1].y;
                    arc += Mathf.Sqrt(ddx * ddx + ddy * ddy);
                }

                // ---- ① 曲率：±K 点的外接圆半径（越小越弯；退化折返 → 0）----
                // 三个采样点必须**互不相同、且按路径顺序**（p0 &lt; p1 &lt; p2）。旧写法在 i=0 / i=count-1 时
                // ±K 被夹到端点、a 或 c 会等于 i 本身 ⇒ 有一条边是零向量 ⇒ area2 恒 0 ⇒ radius=0 ⇒
                // s=0.2、fade=0。尾端最后一点于是永远被当成"急折"：DrawGlowCap 的
                // alphaScale = _glowFade[count-1] = 0、widthScale = _glowW[count-1] = 0.2，
                // **圆盖整块没有画出来** —— 用户看到的"尾端明显的圆形边界"就是这条退化，
                // 不是圆盖本身太硬（圆盖的径向剖面一直是四段连续斜坡）。
                // 端点修正与"直段 / 折返"的区分都在 CurvatureRadius 里。
                float radius = CurvatureRadius(pts, count, i);

                float s = radius < 1e8f ? safe * radius / wMax : 1f;
                if (s > 1f) s = 1f;
                if (s < wMin) s = wMin;

                // 曲率淡出：宽度系数 ≤ 0.7 的点整条光晕归零（否则羽化带还剩 1.3 单位 α≈0.03 的细线）
                float fade = s <= fadeBelow ? 0f : (s - fadeBelow) / fadeDen;

                // ---- ② 头端收窄：f = 1（蛇头）→ 0（收窄段末端）----
                // 蛇头处的半宽收到**蛇头半径**（不是固定比例）：光晕外缘正好贴住头的轮廓、
                // 端面被蛇头圆盘完全盖住；若收到 0.2，光晕会在脖子处就整条消失。
                // HeadGlowTaperHeadRadii = 0 时 fHead 恒为 0 ⇒ 两个 ease 都是 1（关闭收窄）。
                // 半宽用平方 ease（收口贴着蛇头，形成"领口"）；α 用线性 ease —— 收窄段只剩 1.1 个
                // 头半径，平方会把这一段 α 压到 0~4% ⇒ 头两侧仍是"秃"的，只是秃的范围变小。
                float fHead = 0f;
                if (taperOn)
                {
                    fHead = 1f - arc / taperLen;
                    if (fHead < 0f) fHead = 0f;
                }
                float widthEase = (1f - fHead) * (1f - fHead);
                float alphaEase = 1f - fHead;
                float headFactor = headW + (1f - headW) * widthEase;
                if (joined)
                {
                    // A real half-cap closes the head now. Only the former collar interval
                    // relaxes curvature fade; the existing body profile resumes at taperLen.
                    float collar = fHead * fHead;
                    _glowW[i] = s + (1f - s) * collar;
                    _glowFade[i] = fade + (1f - fade) * collar;
                    // Preserve the old pulse contribution after replacing ordinary alpha.
                    _glowSweepWeight[i] = fHead == 0f ? 1f : _glowFade[i] > 0f
                        ? fade * alphaEase / _glowFade[i] : 0f;
                }
                else
                {
                    _glowW[i] = s * headFactor;
                    _glowFade[i] = fade * alphaEase;
                }
                if (i == count - 1) _glowCapW = headFactor;   // 圆盖的宽度口径：只含头端收窄（尾巴上 = 1）
            }

            // ---- ③ 尾端 α 渐隐：最后 TailGlowTaperSegDist 个节距内 1 → TailGlowTaperFloor ----
            // 只改 α、不改半宽：光晕轮廓仍与身体平行，亮度沿长度单调变暗，不会在尾巴上多出一条
            // "越收越细"的锥形边界。剩下到 0 的那一步交给尾端圆盖的径向剖面（DrawGlowCap），
            // 条带与圆盖在接缝处取同一张剖面表 ⇒ 合起来仍是一条单调、无台阶的亮度剖面。
            //
            // 顺带算出**圆盖自己的基础口径**（_glowCapW / _glowCapA）：只含头端收窄（尾巴上恒为 1）
            // 与尾端渐隐（尾尖 = TailGlowTaperFloor），**不含曲率限宽 / 曲率淡出**。
            // 理由见字段注释：圆盖是径向扇形，不会自叠，曲率那一条对它不成立；乘上去的后果是
            // 高速卷尾时圆盖整块消失（尾巴没有外发光）。条带（_glowW / _glowFade）保持原样不动。
            _glowCapW = 1f;
            _glowCapA = 1f;
            float tailLen = PresConst.Snake.TailGlowTaperSegDist * GameConfig.Snake.SegDist;
            if (tailLen > 0.5f && count >= 3)
            {
                // 极短的蛇（尾端渐隐与头端收窄重叠）：尾端最多占一半弧长
                if (tailLen > arc * 0.5f) tailLen = arc * 0.5f;
                float tailFloor = PresConst.Snake.TailGlowTaperFloor;
                if (tailFloor < 0f) tailFloor = 0f;
                if (tailFloor > 1f) tailFloor = 1f;
                float dTail = 0f;
                for (int i = count - 1; i >= 0; i--)
                {
                    if (i < count - 1)
                    {
                        float ddx = pts[i + 1].x - pts[i].x;
                        float ddy = pts[i + 1].y - pts[i].y;
                        dTail += Mathf.Sqrt(ddx * ddx + ddy * ddy);
                    }
                    float t = dTail / tailLen;
                    if (t > 1f) t = 1f;
                    // 平方 ease：尾巴尖处 = tailFloor，往内 2.6 个节距恢复 1；曲面系数已含曲率 / 头端衰减
                    float taper = tailFloor + (1f - tailFloor) * t * t;
                    _glowFade[i] *= taper;
                    if (i == count - 1) _glowCapA = taper;      // 尾尖 = tailFloor（0.45）
                }
            }
        }

        /// <summary>
        /// 光晕尾端圆盖：半径方向用**和两侧条带完全同一份** α 剖面（内圈满 α + 四段等量斜坡）。
        /// 为什么不能再用 p.Disc / p.DiscGrad（改前写法，别改回去）：
        ///   · Disc（单色）在半径处一刀切 —— 尾端是一道硬圆弧，本身就是"看得见的边界"；
        ///   · DiscGrad（圆心满 α → 圆周 0）的径向剖面是"从圆心就开始降"，与条带的
        ///     "先平台、后斜坡" 对不上，尾端切线方向会留一条竖直接缝（实测 20/255，6 倍放大可见）。
        /// 做法：以尾端切线为轴，只画**切向的那半个圆**（身体一侧本来就被四层条带盖住，不画就不会
        /// α 叠加 —— 旧 Disc 与条带重叠处 0.13+0.13=0.24 的亮斑也一并消失）；半径方向切成
        /// 4 条环带 + 1 个中心半圆盘，环带内外顶点的 α 取同一张剖面表 ⇒ "盖面"与"两侧"在接缝处
        /// 逐像素同值，没有台阶。
        /// 顶点：中心扇 3·segs + 每条环带 4·segs（segs = CapSegments/2 = 12）→ 228 / 条蛇。
        /// </summary>
        /// <param name="dirOut">尾端切向（从身体指向尾巴外）。</param>
        /// <param name="alphaScale">扫光倍率 × 尾端 α 渐隐（1 = 常态；合成 α 整体 × 它，与四层条带同口径）。
        /// 尾尖处 = <see cref="PresConst.Snake.TailGlowTaperFloor"/>（0.45），圆盖从这个值继续收到 0。
        /// 由 <see cref="BuildGlowWidthScale"/> 的 _glowCapA 给出：**只含尾端渐隐，不含曲率淡出**
        /// （曲率淡出会把圆盖整块乘成 0 —— 高速卷尾时尾巴因此没有任何外发光）。</param>
        /// <param name="widthScale">圆盖的宽度系数（**只含头端收窄**，尾巴上恒为 1）：
        /// 与四层条带的外侧半宽同口径（r+15）；条带自己的曲率限宽不参与，
        /// 因为圆盖是径向扇形、不会自叠，缩到 8 单位等于没画。</param>
        private void DrawGlowCap(MeshPainter p, Vector2 tip, Vector2 dirOut, float r, float alphaScale, Color color,
            float widthScale)
        {
            int layers = PresConst.RenderQuality.GlowLayers;
            float halfExtra = PresConst.Snake.GlowExtra * 0.5f;
            float[] widths = PresConst.RenderQuality.GlowWidth;
            float[] comp = PresConst.RenderQuality.GlowComposite;
            // 半径 / 合成 α：内 → 外。最外再补一条 α=0 的环，宽度 = 条带的外缘过渡带。
            for (int i = 0; i < layers; i++)
            {
                _capRadius[i] = (r + halfExtra * widths[layers - 1 - i]) * widthScale;
                _capAlpha[i] = comp[layers - 1 - i] * alphaScale;
            }
            _capRadius[layers] = _capRadius[layers - 1] + PresConst.RenderQuality.GlowFeather[layers - 1] * widthScale;
            _capAlpha[layers] = 0f;

            int segs = PresConst.Snake.CapSegments / 2;
            if (segs < 5) segs = 5;
            float dirLen = Mathf.Sqrt(dirOut.x * dirOut.x + dirOut.y * dirOut.y);
            float baseAng = (dirLen > 1e-5f ? Mathf.Atan2(dirOut.y, dirOut.x) : 0f) - Mathf.PI * 0.5f;
            float step = Mathf.PI / segs;

            // 中心半圆盘（半径 = 最内层边界，整片满 α）
            Color32 cIn = PresColor.WithAlpha(color, _capAlpha[0]);
            for (int j = 0; j < segs; j++)
            {
                float a0 = baseAng + step * j;
                float a1 = a0 + step;
                p.Tri(tip,
                    new Vector2(tip.x + Mathf.Cos(a0) * _capRadius[0], tip.y + Mathf.Sin(a0) * _capRadius[0]),
                    new Vector2(tip.x + Mathf.Cos(a1) * _capRadius[0], tip.y + Mathf.Sin(a1) * _capRadius[0]),
                    cIn, cIn, cIn);
            }
            // 四条环带：内外半径的 α 都来自同一张剖面表（与条带逐顶点同值）
            for (int i = 0; i < layers; i++)
            {
                Color32 ca = PresColor.WithAlpha(color, _capAlpha[i]);
                Color32 cb = PresColor.WithAlpha(color, _capAlpha[i + 1]);
                float ra = _capRadius[i];
                float rb = _capRadius[i + 1];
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

        /// <summary>
        /// ±3 点的**曲率半径**（外接圆半径）：直段 → 1e9、折返 → 0。
        /// 两种"共线"必须分开：旧写法把直段与折返都当 0 ⇒ 完全笔直的蛇身 / 尾尖会被当成急折，
        /// 整段光晕被淡掉（尾巴正是这个症状）。
        /// 三个点必须**互不相同且按路径顺序**，否则面积恒 0 ⇒ 端点永远被当成急折，
        /// 所以 i=0 / i=count-1 要往前 / 往后挪一个采样点凑齐三点（跨度仍是 2K，口径与中段一致）。
        /// 光晕条带的曲率限宽 / 曲率淡出（BuildGlowWidthScale ①）就建立在这一条上。
        /// </summary>
        private static float CurvatureRadius(Vector2[] pts, int count, int i)
        {
            const int K = 3;
            int p0 = i - K < 0 ? 0 : i - K;
            int p2 = i + K > count - 1 ? count - 1 : i + K;
            int p1 = i;
            if (p0 == i)
            {
                // 头端：往后挪一个采样点凑三点
                p1 = i + 1;
                p2 = i + 2 * K > count - 1 ? count - 1 : i + 2 * K;
            }
            else if (p2 == i)
            {
                // 尾端：往前挪一个采样点
                p1 = i - 1;
                p0 = i - 2 * K < 0 ? 0 : i - 2 * K;
            }
            if (p1 <= p0 || p2 <= p1) return 1e9f;
            float abx = pts[p1].x - pts[p0].x;
            float aby = pts[p1].y - pts[p0].y;
            float bcx = pts[p2].x - pts[p1].x;
            float bcy = pts[p2].y - pts[p1].y;
            float cax = pts[p0].x - pts[p2].x;
            float cay = pts[p0].y - pts[p2].y;
            float lab = Mathf.Sqrt(abx * abx + aby * aby);
            float lbc = Mathf.Sqrt(bcx * bcx + bcy * bcy);
            float lca = Mathf.Sqrt(cax * cax + cay * cay);
            float area2 = Mathf.Abs(abx * (pts[p2].y - pts[p0].y) - aby * (pts[p2].x - pts[p0].x));
            if (area2 < 1e-4f) return abx * bcx + aby * bcy > 0f ? 1e9f : 0f;
            return lab * lbc * lca / (2f * area2);
        }

        /// <summary>
        /// **等 α** 的尾端圆盖（加速光晕用；外发光用的是带四段径向剖面的 <see cref="DrawGlowCap"/>）。
        /// 做法与 DrawGlowCap 同源，只把"径向剖面"换成一条平顶：
        ///   · 以尾端切线为轴，只画**切向的那半个圆**（圆半径 = radius）——身体一侧由条带自己盖住，
        ///     半圆盘不与条带重叠，所以不会出现 α 叠加（0.24 + 0.24 的亮斑）；
        ///   · 内部与条带**完全同 α**（加速光晕是一层平 α 的呼吸光，没有径向剖面）；
        ///   · 外缘再补一圈 feather 宽的过渡带（α → 0），原因同 GLOW_FIX §2：半径处一刀切就是一道
        ///     "看得见的硬圆弧"，而条带的侧边是直边、硬边不显眼，圆弧会显眼。
        /// 顶点：中心扇 3·segs + 过渡带 4·segs（segs = CapSegments/2），每个图元自己带 HasRoom 门禁。
        /// </summary>
        /// <param name="dirOut">尾端切向（从身体指向尾巴外）；长度退化时按 0 处理（与 DrawGlowCap 同）。</param>
        /// <param name="radius">圆半径（= 该条带的半宽，保证与两侧条带外缘齐平）。</param>
        /// <param name="feather">外缘过渡带宽度（世界单位，&lt;= 0 = 硬边）。</param>
        private void DrawFlatCap(MeshPainter p, Vector2 tip, Vector2 dirOut, float radius, float feather, Color color)
        {
            int segs = PresConst.Snake.CapSegments / 2;
            if (segs < 5) segs = 5;
            float dirLen = Mathf.Sqrt(dirOut.x * dirOut.x + dirOut.y * dirOut.y);
            float baseAng = (dirLen > 1e-5f ? Mathf.Atan2(dirOut.y, dirOut.x) : 0f) - Mathf.PI * 0.5f;
            float step = Mathf.PI / segs;
            if (feather < 0f) feather = 0f;
            float outer = radius + feather;

            Color32 cIn = PresColor.WithAlpha(color, color.a);
            Color32 cOut = PresColor.WithAlpha(color, 0f);
            // 中心半圆盘（满 α）+ 外缘过渡带（同色 → α0）
            for (int j = 0; j < segs; j++)
            {
                float a0 = baseAng + step * j;
                float a1 = a0 + step;
                float c0 = Mathf.Cos(a0);
                float s0 = Mathf.Sin(a0);
                float c1 = Mathf.Cos(a1);
                float s1 = Mathf.Sin(a1);
                p.Tri(tip,
                    new Vector2(tip.x + c0 * radius, tip.y + s0 * radius),
                    new Vector2(tip.x + c1 * radius, tip.y + s1 * radius), cIn);
                if (feather > 0f)
                {
                    p.QuadGrad(new Vector2(tip.x + c0 * radius, tip.y + s0 * radius),
                               new Vector2(tip.x + c1 * radius, tip.y + s1 * radius),
                               new Vector2(tip.x + c1 * outer, tip.y + s1 * outer),
                               new Vector2(tip.x + c0 * outer, tip.y + s0 * outer),
                               cIn, cIn, cOut, cOut);
                }
            }
        }

        /// <summary>
        /// 前导段（头 + 脖子）的长度，单位是**头半径的倍数**：3.5 个头长。
        /// K = round(headRadius × 3.5 / SegDist)：起始 16 节头半径 24.64 → 4.79 → 5 节（≈ 90 世界单位）。
        /// 为什么只取"头 + 脖子一小段"：再长就把大半条蛇都抬到前面，自交处的上下关系反而看不清了。
        /// </summary>
        private const float LeadSpanHeadRadii = 3.5f;

        /// <summary>
        /// 拆点：返回前导段最后一个细分点的下标（&lt;= 0 = 太短，不拆）。
        /// 用 _idx（细分点 → 身体节号）反查，所以 K 是"身体节"口径，与采样 / 摆动的点列天然同步（不假设点密度）；
        /// 身体段从 leadEnd-1 起画 ⇒ 两段重叠一整段，接缝既不会漏缝、也不会出现颜色台阶。
        /// </summary>
        private int LeadEndIndex(Snake snake, int count)
        {
            if (count < 5) return 0;   // 两段各至少 2 个点、且要重叠 1 段才值得拆
            float headR = CollisionRules.HeadRadius(snake);
            int leadSegs = Mathf.RoundToInt(headR * LeadSpanHeadRadii / GameConfig.Snake.SegDist);
            if (leadSegs < 1) leadSegs = 1;

            int e = 0;
            for (int i = 0; i < count; i++)
            {
                if (_idx[i] > leadSegs) break;
                e = i;
            }
            int max = count - 2;       // 身体段（含重叠点）至少 2 个点
            if (e > max) e = max;
            return e >= 1 ? e : 0;
        }

        /// <summary>
        /// 把 _pts 的 [hi, lo] 区间（hi 靠尾、lo 靠头）**倒序**拷进 *_Tail 缓冲，返回点数。
        /// 目的只有一个：让 Strip* 的三角形提交顺序变成 **尾 → 头**，于是自交处靠头的一侧压在靠尾的一侧上
        /// （规格："后覆盖的层级更高"）。Strip* 只吃"从 [0] 开始的点列"，倒序必须落到缓冲里才能复用同一套代码；
        /// 每帧每段 ≤ MaxSubdividedPoints 个元素，零分配，与整帧顶点量相比可忽略。
        /// </summary>
        private int CopySegmentReversed(SnakeDrawRecord rec, int hi, int lo)
        {
            int n = hi - lo + 1;
            for (int k = 0; k < n; k++)
            {
                int s = hi - k;
                _ptsTail[k] = rec.Pts[s];
                _halfTail[k] = rec.Half[s];
                _colsTail[k] = rec.Cols[s];
                _colsRidgeTail[k] = rec.Ridge[s];
            }
            return n;
        }

        /// <summary>
        /// 把整条蛇的点列 / 墨色**倒序**（尾 → 头）拷进 _ptsTail / _inkTail，返回点数（第 1 趟墨层用）。
        /// 倒序的理由与拆段时同一个：同一条带子里"后画的上"，所以自交处靠头的一侧压在上面；
        /// 墨色逐点随扫光变化，顺序在这里仍然可见（曲线尾部那段扫光 vs 头部那段）。
        /// </summary>
        private int CopyInkReversed(SnakeDrawRecord rec)
        {
            int n = rec.Count;
            for (int k = 0; k < n; k++)
            {
                int s = n - 1 - k;
                _ptsTail[k] = rec.Pts[s];
                _inkTail[k] = rec.Ink[s];
            }
            return n;
        }

        /// <summary>
        /// 画一条蛇"一段"的**主体**：主体（内部高光脊烘进同一个条带）+ 外缘羽化 + 圆尾盖。
        /// 墨层已经由第 1 趟（DrawSnakeInkPass）整条画完，这里不再碰墨层 —— 这是"上层身体盖住下层墨边"的落点。
        /// **段首一律不补圆盖**（接缝那一端由另一段 / 蛇头盖住，补盖反而会在接缝上留一圈深色月牙）。
        ///
        /// 主体高光为什么烘进同一个条带（历史根因，别改回去）：半透明高光条带的每个四边形是独立三角形，
        /// 拐弯处左右两侧会互相重叠、alpha 叠成 2×（0.22 → 0.40），沿身体出现一片片亮格 —— 真机＝"一节一节的色带"。
        /// </summary>
        /// <param name="capFirst">圆尾盖补在 pts[0]（倒序提交时尾巴在 [0]）。</param>
        private static void DrawSnakeRibbon(MeshPainter p, Vector2[] pts, int count, float[] half, Color32[] cols,
            Color32[] ridge, bool capFirst, float r)
        {
            if (p == null || pts == null || count < 2) return;
            int capIndex = capFirst ? 0 : count - 1;

            // 1) 身体主体 + 内部高光（同一个不透明条带里一次画完）：
            //    高光脊按法线的"朝上分量"缩放 = 原型的"屏幕 y 平移 0.36R"在横截面上的投影
            //    （水平段与原型同一位置区间，竖直段自动落回正中）；脊宽仍是 0.6R，填成"以脊心为峰"的渐变。
            p.StripGradRidge(pts, count, half, cols, ridge,
                PresConst.Snake.HighlightOffset, PresConst.Snake.HighlightWidth);
            // 主体外缘的 1px 过渡带（与墨层 / 光晕同一份实现、同一个宽度）：
            // 主体的边是"亮色 vs 墨色"的高对比界线，整像素台阶在这里最刺眼。
            p.StripFeather(pts, count, half, cols, null, PresConst.RenderQuality.EdgeFeather);
            // 圆尾盖（原型 lineCap = round）：**只补朝外那半个圆**，横截面配色与条带逐点同源。
            // 见 DrawTailCap 的注释 —— 旧写法是一整枚单色 Disc，尾端于是读成"贴了个球"。
            if (capFirst)
            {
                float capHalf = half != null && capIndex < half.Length ? half[capIndex] : r;
                Color32 capEdge = cols != null && capIndex < cols.Length ? cols[capIndex] : White32;
                Color32 capRidge = ridge != null && capIndex < ridge.Length ? ridge[capIndex] : capEdge;
                Vector2 dirOut = pts[0] - pts[1];
                DrawTailCap(p, pts[0], dirOut, capHalf, capEdge, capRidge);
            }
        }

        /// <summary>兜底白色（尾盖颜色数组缺项时用；只读，不在热路径 new）。</summary>
        private static readonly Color32 White32 = new Color32(255, 255, 255, 255);

        /// <summary>
        /// 圆尾盖（原型 canvas `lineCap='round'`）—— **朝外的半个圆，逐顶点配色与身体同源**。
        ///
        /// 为什么必须改掉旧的 `p.Disc(tip, r*0.98f, ..., cols[0])`（根因，别改回去）：
        ///   · 那是一整枚**单色平盘**：颜色 = 尾尖的 t≈1 采样色，但圆盘内部没有高光脊、
        ///     没有横截面明暗，和旁边那条"上缘亮、下缘暗、中间一条高光带"的身体放一起，
        ///     边缘是硬色阶 ⇒ 真机上尾巴末端就是"贴了个球"（用户截图的蓝色圆点）；
        ///   · 它还是**整圆**：向内那半个圆盖住了身体最后 ~R 的渐变段，
        ///     C→D 的过渡被一块平色切掉，圆点于是比旁边身体"更蓝"。
        /// 现在：半径 = 该点条带半宽（与条带端点逐点同值，不再 0.98 缩进、不会露角），
        /// 形状 = 从 diameter 向外的半圆（向内那半本来就被条带盖住，不画就不会切掉渐变），
        /// 颜色 = 与 <see cref="MeshPainter.StripGradRidge"/> **同一套横截面剖面**：
        ///   u∈[-1,1] 是横截面坐标，u=lo..peak..hi 是那条高光脊（脊心 = HighlightOffset × n.y，
        ///   脊宽 = HighlightWidth），脊心取高光色、两侧线性回落到身体色、脊外一律身体色。
        /// 于是尾盖的 diameter 边与条带最后一条横截面的 5 个顶点**逐点同色**，
        /// 接缝处没有色阶；外缘再补一圈 1px 过渡带（与条带羽化同一宽度），圆角也不会有硬边。
        /// 顶点预算：底 12 段 × (3 + 4) + 两条脊坡 2 × 4 × 4 = 116 顶点 / 条蛇（旧 Disc 25 顶点），上限 26 万，可忽略。
        /// </summary>
        /// <param name="dirOut">尾端朝外方向（= 尾尖 - 内一格）。</param>
        /// <param name="half">尾点条带半宽（= 该点 half[]，含脉冲鼓胀）。</param>
        /// <param name="edge">尾点身体色（t≈1 的渐变采样色）。</param>
        /// <param name="ridge">尾点高光脊色（与 body 同源派生）。</param>
        private static void DrawTailCap(MeshPainter p, Vector2 tip, Vector2 dirOut, float half,
            Color32 edge, Color32 ridge)
        {
            if (half <= 0.05f) return;
            float len = Mathf.Sqrt(dirOut.x * dirOut.x + dirOut.y * dirOut.y);
            float ux = len > 1e-5f ? dirOut.x / len : 1f;
            float uy = len > 1e-5f ? dirOut.y / len : 0f;
            // 横截面法线必须与**条带自己那一份**同向：StripNormal 在尾点取"从尾指向身体"的切线，
            // 所以这里也要用内向切线（-dirOut）再转 90°。用外向切线会把高光脊镜像到另一侧 ——
            // 尾盖上的高光就接不上身体的那条脊（接缝处表现为高光突然消失／跑到下半边）。
            float nx = uy;
            float ny = -ux;

            // 横截面高光脊：口径与 MeshPainter.StripGradRidge 完全一致（c = HighlightOffset × n.y，
            // 脊宽 HighlightWidth 是"相对半宽"，夹到 [-1,1] 后 peak 就是这条剖面的峰）。
            float c = PresConst.Snake.HighlightOffset * ny;
            float hw = PresConst.Snake.HighlightWidth * 0.5f;
            float lo = c - hw;
            float hi = c + hw;
            if (lo < -1f) lo = -1f;
            if (hi > 1f) hi = 1f;
            if (lo > hi) { float swap = lo; lo = hi; hi = swap; }
            float peak = c < lo ? lo : (c > hi ? hi : c);

            int segs = PresConst.Snake.CapSegments / 2;
            if (segs < 5) segs = 5;
            float step = Mathf.PI / segs;
            float feather = PresConst.RenderQuality.EdgeFeather;
            float featherR = half + feather;

            // ---- 1) 底：整片"身体色"半圆 ----
            // 只负责**轮廓**（与条带端点同半径、同色）和脊外的两条平色区（条带在 u ≤ lo / ≥ hi
            // 的地方本来就是平的身体色）—— 所以这一片不需要任何渐变。
            for (int j = 0; j < segs; j++)
            {
                float a0 = -Mathf.PI * 0.5f + step * j;
                float a1 = a0 + step;
                float u0 = Mathf.Sin(a0);
                float u1 = Mathf.Sin(a1);
                float d0 = Mathf.Cos(a0);
                float d1 = Mathf.Cos(a1);
                Vector2 q0 = new Vector2(tip.x + (ux * d0 + nx * u0) * half, tip.y + (uy * d0 + ny * u0) * half);
                Vector2 q1 = new Vector2(tip.x + (ux * d1 + nx * u1) * half, tip.y + (uy * d1 + ny * u1) * half);
                p.Tri(tip, q0, q1, edge, edge, edge);

                if (feather > 0f)
                {
                    // 与条带外缘同一份过渡带：内缘满色（= 半圆上的同一点）→ 外缘 α 0。
                    Vector2 f0 = new Vector2(tip.x + (ux * d0 + nx * u0) * featherR, tip.y + (uy * d0 + ny * u0) * featherR);
                    Vector2 f1 = new Vector2(tip.x + (ux * d1 + nx * u1) * featherR, tip.y + (uy * d1 + ny * u1) * featherR);
                    Color32 fade = PresColor.WithAlpha(edge, 0f);
                    p.QuadGrad(q0, q1, f1, f0, edge, edge, fade, fade);
                }
            }

            // ---- 2) 高光脊：横截面坐标上的两条斜坡（lo → peak → hi）----
            // 为什么不是"三角扇直接按 u 上色"（试过，实测脊只剩 1/3、接缝处高光带断掉）：
            // 扇形三角形只有圆心（u=0）和圆周两个色，半径方向是插值 —— 0.3 宽的脊被整条半径摊平。
            // 用**等 u 带**（diameter → 圆弧的四边形）铺，颜色只随 u 变、半径方向同色，
            // 尾盖上的高光于是是"身体那条脊的延长线"，而不是一块亮斑。
            DrawTailCapRidge(p, tip, ux, uy, nx, ny, half, lo, peak, edge, ridge);
            DrawTailCapRidge(p, tip, ux, uy, nx, ny, half, peak, hi, ridge, edge);
        }

        /// <summary>
        /// 尾盖的一条横截面斜坡：u ∈ [u0,u1] 之间铺 4 段"diameter → 圆弧"的四边形。
        /// 四个角都取 u 上的线性色（c0 → c1），半径方向不插值 ⇒ 与条带横截面逐点同值。
        /// </summary>
        private static void DrawTailCapRidge(MeshPainter p, Vector2 tip, float ux, float uy, float nx, float ny,
            float half, float u0, float u1, Color32 c0, Color32 c1)
        {
            if (u1 <= u0 + 1e-4f) return;
            const int slices = 4;
            float du = (u1 - u0) / slices;
            for (int k = 0; k < slices; k++)
            {
                float ua = u0 + du * k;
                float ub = u0 + du * (k + 1);
                if (k == slices - 1) ub = u1;
                float ta = (ua - u0) / (u1 - u0);
                float tb = (ub - u0) / (u1 - u0);
                Color32 ca = PresColor.Mix(c0, c1, ta);
                Color32 cb = PresColor.Mix(c0, c1, tb);
                float da = Mathf.Sqrt(Mathf.Max(0f, 1f - ua * ua));
                float db = Mathf.Sqrt(Mathf.Max(0f, 1f - ub * ub));
                // 圆弧上的两点（半径 half）与 diameter 上的两点（沿法线 u×half）
                Vector2 a0 = new Vector2(tip.x + (ux * da + nx * ua) * half, tip.y + (uy * da + ny * ua) * half);
                Vector2 a1 = new Vector2(tip.x + (ux * db + nx * ub) * half, tip.y + (uy * db + ny * ub) * half);
                Vector2 d1 = new Vector2(tip.x + nx * ub * half, tip.y + ny * ub * half);
                Vector2 d0 = new Vector2(tip.x + nx * ua * half, tip.y + ny * ua * half);
                p.QuadGrad(a0, a1, d1, d0, ca, cb, cb, ca);
            }
        }

        /// <summary>
        /// 扫光提亮：把"主体色提亮 + 少量白"的暖光按 k **加**到主体色上（逐通道饱和截断）。
        /// 峰值 = k ≤ <see cref="PresConst.Snake.PulseTint"/>；提亮色每个通道都 ≤1，
        /// 所以"原色 + k"是严格上界（规格：峰值不超过原色的 +0.35）。
        /// 全部烘在顶点色里：不新增顶点 / draw call / 材质；羽化带（_cols）与高光脊（_colsRidge）同步变亮，
        /// 头身接缝两段用的是同一份颜色，接缝处不会出现半截亮带。
        /// </summary>
        private static Color32 SweepHighlight(Color32 c, float k)
        {
            float w = PresConst.Snake.PulseWhite;
            float r = c.r + (c.r * (1f - w) + 255f * w) * k;
            float g = c.g + (c.g * (1f - w) + 250f * w) * k;
            float b = c.b + (c.b * (1f - w) + 232f * w) * k;
            return new Color32(ClampByte(r), ClampByte(g), ClampByte(b), c.a);
        }

        /// <summary>float → byte（四舍五入并夹到 0..255；Color32 的隐式转换在 C#5 下不做饱和，这里自己来）。</summary>
        private static byte ClampByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)(v + 0.5f);
        }

        /// <summary>当前帧的 GameWorld（DrawWorld 里赋值，供 LookDirection / 走神标记用）。</summary>
        private GameWorld gameWorld;

        /// <summary>视口裁剪：包围盒 + 半径外扩（render.js snakeVisible），两块视口任一命中即可。</summary>
        private static bool CrossesAnyView(Vector2[] pts, int count, Rect a, Rect b, float radius)
        {
            float minX = float.MaxValue;
            float maxX = float.MinValue;
            float minY = float.MaxValue;
            float maxY = float.MinValue;
            for (int i = 0; i < count; i++)
            {
                Vector2 v = pts[i];
                if (v.x < minX) minX = v.x;
                if (v.x > maxX) maxX = v.x;
                if (v.y < minY) minY = v.y;
                if (v.y > maxY) maxY = v.y;
            }
            float m = radius + 60f;
            return Overlaps(minX - m, maxX + m, minY - m, maxY + m, a)
                || Overlaps(minX - m, maxX + m, minY - m, maxY + m, b);
        }

        private static bool Overlaps(float minX, float maxX, float minY, float maxY, Rect view)
        {
            return !(maxX < view.xMin || minX > view.xMax || maxY < view.yMin || minY > view.yMax);
        }

        /// <summary>
        /// 眼睛看向最近的食物（纯表现；WORLD_NOTES §4 偏差 8：原型 lookAt 半径 520，世界层不做）。
        /// 找不到就朝正前方。195 颗食物 × 8 条蛇的距离比较，一帧 1560 次，可忽略。
        /// 传进来的 headingRad 是**画头用的低通角**（HeadViewSmooth）：没有食物时瞳孔相对头部应当正好 0°，
        /// 若这里读原始 snake.Heading，头按低通角转、瞳孔按原始角偏，脸上就会出现与头同频的小抖动
        /// （正是本次要消掉的东西）。
        /// </summary>
        private Vector2 LookDirection(Snake snake, GameWorld world, float headingRad)
        {
            Vector2 head = snake.Head;
            float best = PresConst.Snake.LookAtRange;
            float bestD2 = best * best;
            bool found = false;
            Vector2 target = head;

            if (world != null)
            {
                IReadOnlyList<FoodEntry> foods = world.Foods;
                if (foods != null)
                {
                    for (int i = 0; i < foods.Count; i++)
                    {
                        FoodEntry f = foods[i];
                        float dx = f.X - head.x;
                        float dy = f.Y - head.y;
                        float d2 = dx * dx + dy * dy;
                        if (d2 >= bestD2) continue;
                        bestD2 = d2;
                        target = new Vector2(f.X, f.Y);
                        found = true;
                    }
                }
            }

            Vector2 dir;
            if (found)
            {
                dir = new Vector2(target.x - head.x, target.y - head.y);
            }
            else
            {
                dir = SimSpace.Dir(headingRad);
            }
            float len = Mathf.Sqrt(dir.x * dir.x + dir.y * dir.y);
            if (len < 1e-4f) return new Vector2(1f, 0f);
            // 模拟方向 → 世界方向（翻 y）
            return new Vector2(dir.x / len, -dir.y / len);
        }

        private bool MistakeOf(int snakeId)
        {
            if (gameWorld == null) return false;
            return gameWorld.Roster.MistakeOf(snakeId);
        }

        /// <summary>Cache body and head pigments by the resolved round identity, not the seat color.</summary>
        private readonly DemonShopProduct[] _cosmetics = new DemonShopProduct[2];
        internal void CaptureShopAppearance(GameWorld world, bool skipSecondSeat)
        {
            System.Array.Clear(_cosmetics, 0, _cosmetics.Length);
            if (world == null) return;
            for (int i = 0; i < world.Snakes.Count; i++)
            {
                ISnake snake = world.Snakes[i];
                int seat = snake.PlayerIndex;
                if (!snake.IsPlayer || seat < 0 || seat >= _cosmetics.Length || (skipSecondSeat && seat == 1)) continue;
                RoleRef role = IdentityService.RoleOf(seat);
                if (role != null && role.IsBound)
                    _cosmetics[seat] = DemonShop.ResolveAppearance(IdentityService.Current.AccountId, role.UserId,
                        WebSixHeads.Resolve(snake.SkinId, world.HeadStyleOf(snake.Id)));
            }
        }

        private SnakeSkin SkinFor(Snake snake, GameWorld world)
        {
            int id = snake.Id;
            string skinId = WebSixHeads.Resolve(snake.SkinId, world.HeadStyleOf(id));
            int slot = id >= 0 && id < _skins.Length ? id : 0;
            SnakeSkin cached = _skins[slot];
            int seat = snake.PlayerIndex;
            DemonShopProduct cosmetic = snake.IsPlayer && seat >= 0 && seat < _cosmetics.Length ? _cosmetics[seat] : null;
            if (cosmetic != null && cosmetic.BaseSkinId != skinId) cosmetic = null;
            if (cached.SkinKey == skinId && cached.IsPlayer == snake.IsPlayer && cached.Cosmetic == cosmetic) return cached;
            Color main = cosmetic == null ? SkinCatalog.BodyColorOf(skinId) : cosmetic.BodyColor;
            if (cosmetic != null)
            {
                cached.SkinKey = cached.HeadStyle = skinId;
                cached.IsPlayer = true;
                cached.Cosmetic = cosmetic;
                cached.Main = main;
                cached.HeadColor = cosmetic.HeadTint;
                cached.Body = ColorRamp.Ai(main);
                cached.ColorIndex = cached.WebPaletteIndex = -1;
                _skins[slot] = cached;
                return cached;
            }
            cached.Cosmetic = null;
            if (skinId == SkinCatalog.DefaultId)
            {
                // Classic uses the original green 1P palette in either seat.
                cached = SnakeSkin.Build(snake.IsPlayer, 0, main, world.ColorOf(id), true);
                cached.SkinKey = cached.HeadStyle = skinId;
                _skins[slot] = cached;
                return cached;
            }
            cached.SkinKey = cached.HeadStyle = skinId;
            cached.IsPlayer = snake.IsPlayer;
            cached.Main = cached.HeadColor = main;
            cached.ColorIndex = -1;
            // Preserve the player skin ramp / NPC web ramp and their ink and ridge handling.
            cached.WebPaletteIndex = snake.IsPlayer ? -1 : WebSixHeads.Cell(skinId);
            cached.Body = snake.IsPlayer ? ColorRamp.Ai(main) : WebSixHeads.Body(main);
            _skins[slot] = cached;
            return cached;
        }
    }
}
