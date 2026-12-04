using System.Globalization;
using System.Text;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;
using PoseSnake.Input;
using PoseSnake.UI;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 玩家像素剪影（第四版）：把本帧的 18 关节骨架 → 12 条胶囊（+ 细化档 6 组图元）→ 160×90 的 bool 栅格
    /// → 每行合并成方块，在竞技场背景与边界墙之上、蛇 / 食物之下铺一层**铺满全屏**的半透明"影子"。
    /// 玩法职责：**纯表现、纯只读**。不参与任何判定，不改世界状态，不新增 GameObject / 相机 / 材质 / 纹理。
    ///
    /// 技术路线（性能导向的唯一一条）：
    ///   · 骨骼胶囊 → 像素栅格：没有 GPU→CPU 纹理回读、没有背景差分、没有新增纹理资源；
    ///   · 全部图元写进**已有的那一张** Arena Mesh（<see cref="MeshPainter"/>），叠放层次 = 三角形提交顺序；
    ///     提交点在 <see cref="ArenaPresenter.RenderFrame"/> 的「Backdrop + 边界墙之后、DrawWorld 之前」，
    ///     所以点阵 / 墙都盖不住它，蛇与食物仍在它之上（ArtSpriteLayer 的 renderQueue = 3001 会盖住蛇，禁止用它）；
    ///   · **全屏 + 跟随相机**：栅格矩形 = 当前相机可视矩形（<c>view</c>），格子大小 = view / 160×90，
    ///     所以 1080p 下每格恒为 12×12 屏幕像素、永远铺满全屏；人形在栅格里的横向位置由骨架
    ///     在相机画面里的归一化坐标**直接映射**（±0.5 画面 = ±80 格，不再乘 0.55），人往左走影子往左；
    ///   · **硬边**：一个方块 = 一个纯色 quad，不羽化、不加半透明边缘格、不做亚像素平滑 —— 格子边界是硬的；
    ///   · **细化档**（<see cref="DetailPass"/>）：圆头（格内 4×4 子采样覆盖率的像素圆）/ 手臂锥形分段 + 肩球 + 肘球 /
    ///     手 / 脚 / 膝球。全部仍是二值 + 硬边。**不做收颈**：骨架比例上头几乎直接长在肩带上（只差 0.004U），
    ///     不动比例时收颈既看不出来又会破相，代码里留了说明块，等改比例后再启用；
    ///   · 每帧 0 分配：栅格 / 关节 / mask 缓冲在构造时按 2 个视口一次开好，之后只覆写；
    ///   · 成本上限：栅格化 15Hz（14400 格一次 Rebuild 亚毫秒级），绘制按行合并（一段 = 1 个 quad，
    ///     正常 130~150 段），一帧所有视口合计硬上限 <see cref="MaxQuadsPerFrame"/> 个方块；
    ///   · 关闭（<see cref="Enabled"/> = false）时在入口直接 return —— 一个顶点都不产生；
    ///   · **功能已封存**（<see cref="Sealed"/> = true，2026-11 产品口径）：游戏内不显示、设置里也不再露出这一行，
    ///     但全部实现（栅格化 / 胶囊 / 细化档 / 抖动 / 诊断）一行不删，恢复只改 <see cref="Sealed"/>。
    ///
    /// 数据来源：<see cref="ReadyPoseFeed"/>（BootFlow 每帧把 <c>PoseDebug[]</c> 的**数组引用**写进来，
    /// 而 <c>BootFlow.SampleInputs</c> 每帧原地覆写同一份数组，所以局内读到的是本帧姿态）。
    /// 为什么不按"PoseDebug.Landmarks 这一帧有没有"来决定画不画：丢帧时它立刻变 null（<c>PoseDebug.Empty</c>），
    /// 直接吃会闪；这里用「上一份栅格 + 150ms 保持 + 200ms 淡出」自己扛住丢帧。
    /// 绑定门控：只有 <c>BindState == 2</c>（已绑定）才画；换人（<c>BindId</c> 变）时几何直接瞬切，不做插值。
    ///
    /// 单位与比例：全部以 <c>U = 双肩跨度</c> 为单位（真机实测 U≈119px、V≈180px、鼻→踝≈329px、总高≈3.11U；
    /// SDK 肩点比解剖肩宽宽约 1.4 倍，所以头 / 躯干半径是"按 SDK 肩宽标定"的偏大值，别按解剖学改）。
    /// 160×90 下 1U ≈ 25.7 格（真机比例）、≈ 19.6 格（编辑器合成骨架）；人形恒占 80 行，
    /// 即 1080p 下 960px 高 —— 与 64×36 时代**逐像素同高**，人物比例一个数都没动。
    /// </summary>
    public sealed class Silhouette
    {
        // ------------------------------------------------------------------
        // 对外常量
        // ------------------------------------------------------------------

        /// <summary>栅格列数（160 列 × 90 行 = 14400 格；列宽 = 视口宽 / 160，1080p 下 12px）。</summary>
        public const int GridWidth = 160;

        /// <summary>栅格行数（行号 0 = 最上一行，与相机坐标的 y 同向；行高 = 视口高 / 90，1080p 下 12px）。</summary>
        public const int GridHeight = 90;

        /// <summary>格子总数（160×90 = 14400；缓冲按 2 个视口开，共 3×14400×2 个 bool）。</summary>
        public const int CellCount = GridWidth * GridHeight;

        /// <summary>
        /// 一帧所有视口合计最多画多少个方块（性能预算；超出即停止提交，绝不扩容）。
        /// 160×90 单人实测最多 146 段、双人 292 段，仍够 400 的余量；
        /// 本轮四肢加粗后亮格 1464→1618~1713（A 档三姿势），段数没涨（max 146），预算不变。
        /// </summary>
        public const int MaxQuadsPerFrame = 400;

        /// <summary>开关的 PlayerPrefs 键：1 = 开（缺键 = 开），0 = 玩家显式关掉。</summary>
        public const string PrefKey = "poseSnakeSilhouette";

        /// <summary>
        /// **功能封存总开关**（产品口径：游戏内不显示、功能封存、代码暂不删除）。
        /// true = 强制关闭：<see cref="Enabled"/> 恒为 false（忽略 <see cref="PrefKey"/> 存档，手动设 1 也不画），
        /// <see cref="Draw"/> 第一行直接 return（零顶点 / 零栅格化 / 零姿态计算）；
        /// 栅格化、胶囊、细化档、抖动、诊断代码全部原样保留。
        /// **恢复只需把这一行改回 false**，再把 <c>SettingsPanel.BuildPanel</c> 里「画面」段的 if 去掉即可。
        /// 为什么是 static readonly 而不是 const：const 会被编译期折叠成"永远执行不到的分支"，
        /// 触发 CS0162（无法访问的代码）—— 项目编译关要求 0 warning，所以用运行期只读字段。语义同为"改这一行就能解封"。
        /// </summary>
        public static readonly bool Sealed = true;

        /// <summary>剪影基础不透明度（任务口径 0.10~0.18）。</summary>
        public const float Alpha = 0.18f;

        /// <summary>人形占的栅格行数（90 行里占 80 行 = H/36×32；上下各留 5 行空边，1080p 下 ≈ 960px 高）。</summary>
        public const float HeightCells = GridHeight / 36f * 32f;

        // ------------------------------------------------------------------
        // 内部常量：世界 / 网格 / 时间
        // ------------------------------------------------------------------

        private const int HalfCols = GridWidth / 2;             // 80 = 栅格横向中点
        private const int TopMarginCells = GridHeight / 18;     // 5 = 头顶距栅格顶边的行数（下方同样留 5 行）
        private const int MaxPanes = 2;

        private const float UpdateIntervalSec = 1f / 15f;
        private const float HoldSec = 0.15f;
        private const float FadeSec = 0.20f;
        private const float JointAlpha = 0.55f;
        private const float ScaleAlpha = 0.35f;
        private const float AnchorAlpha = 0.35f;
        private const float DiagPeriodSec = 1f;

        // 人体比例（单位 = U = 双肩跨度；160×90 下 1U ≈ 25.7 格（真机）/ ≈ 19.6 格（编辑器合成骨架）：
        //   上臂直径 0.256U ≈ 6.6 格、前臂 0.196U ≈ 5 格、大腿 0.326U ≈ 8.4 格、小腿 0.262U ≈ 6.7 格；
        //   头 0.644U ≈ 16.5 格宽、肩宽 1.0U + 肩球外扩 ≈ 1.1U、腰 0.40U ≈ 10 格。
        // 这组数是 A 档（手臂 +35% / 腿 +25%）：旧值（手臂 0.19U、腿 0.26U）在 160×90 上只有 2~3 格，
        // 和 16 格的头、13 格的躯干放在一起就是"火柴人"。加粗后靠两件事保住"手臂不粘躯干"：
        //   ① 躯干从"胸 0.26 直筒 + 腰 0.22"改成 origin→hipMid 的锥形（0.265 → 0.20），腰以上很快收窄；
        //   ② 肩点沿肩线外扩 ArmOutset = 0.02U（肩球跟着走），垂手时上臂内侧与躯干之间实测仍有 2 格暗缝。
        // 腿不加外扩：裆部由 HipBridgeR 收口，两条大腿之间实测仍有 7 格缝（见 tools/silhouette-preview/round2）。
        private const float HeadR = 0.28f;
        private const float NeckR = 0.10f;
        private const float ShoulderR = 0.12f;
        private const float TorsoR = 0.265f;    // 胸（origin 处最宽）
        private const float WaistR = 0.20f;     // 腰（hipMid 处最窄）→ 胸→腰倒梯形
        private const float HipBridgeR = 0.205f; // 髋桥（裆部收口，同时把髋部撑开）
        private const float UpperArmR = 0.090f;  // 基础档手臂（细化档锥形会完整覆盖它，只作兜底）
        private const float ForeArmR = 0.070f;
        private const float ThighR = 0.163f;     // 大腿（旧 0.13 → +25%）
        private const float ShinR = 0.131f;      // 小腿（旧 0.105 → +25%）

        // 细化档专用比例（单位同样是 U；见 DetailPass）
        private const float UpperArmR0 = 0.128f;   // 上臂靠肩（粗，旧 0.095 → +35%）
        private const float UpperArmR1 = 0.098f;   // 上臂靠肘
        private const float ForeArmR0 = 0.098f;    // 前臂靠肘
        private const float ForeArmR1 = 0.075f;    // 前臂靠腕（最细）
        private const float ShoulderCapR = 0.140f; // 肩球（三角肌，略大于上臂，让肩有圆头）
        private const float ElbowKnobR = 0.103f;   // 肘关节球（略大于上臂 / 前臂，转折处有个疙瘩）
        private const float KneeKnobR = 0.172f;    // 膝关节球（略大于大腿，腿才不是一根直管）
        private const float ArmOutset = 0.020f;    // 肩点外扩（U，沿肩线向外）—— 加粗后手臂不贴躯干
        private const float HandHalf = 0.070f;     // 手：半边长（0.14U 见方）
        private const float HandOffset = 0.065f;   // 手：沿前臂方向外移（不盖住腕）
        private const float FootHalfW = 0.145f;    // 脚：半宽（0.29U）
        private const float FootHalfH = 0.058f;    // 脚：半高（0.116U）
        private const float FootOffset = 0.055f;   // 脚：向身体外侧偏

        // 补点常数（全部以 U 为单位）
        private const float HeadFallbackY = -0.48f;
        private const float HipFallbackX = 0.28f;
        private const float HipFallbackY = 1.00f;
        private const float KneeFallbackY = 0.95f;
        private const float ShinFallbackY = 0.85f;
        private const float ElbowFromWrist = 0.5f;
        private const float ElbowDownY = 0.55f;
        private const float WristExtend = 0.9f;
        private const float MinUpperArmU = 0.10f;
        private const float MaxUpperArmU = 0.90f;
        private const float MinForeArmU = 0.10f;
        private const float MaxForeArmU = 0.90f;
        private const float MinWristToShoulderU = 0.15f;
        private const float MaxWristToShoulderU = 1.40f;
        private const float KneeMinDropU = 0.25f;
        private const float KneeMaxDropU = 1.15f;
        private const float KneeMaxSideU = 0.75f;
        private const int KneeHoldFrames = 6;

        // 摆放
        private const float MinBodyHeightU = 2.20f;
        private const float MaxBodyHeightU = 4.20f;
        private const float EdgeTolerance = 0.45f;

        // 边缘迟滞（本轮修的 bug）：**上一帧已亮的格阈值放宽、上一帧暗的格阈值收紧**。
        // 旧代码把方向写反了 —— `PrevExpand = 0.85` 用在"上一帧已亮"（更难留住），`NextShrink = 1.15` 用在
        // "上一帧暗"（更容易点亮）→ 固定姿势下第 2 帧掉一圈、第 3 帧长回来，形成 2 帧极限环；
        // 栅格 15Hz 更新，于是静止时看到 **7.5Hz 的边缘抖动**。
        // 现在：亮格 1.20r（稳住）、暗格 1.15r（进不来）。**进入阈值仍是 1.15r**，所以冷启动第 1 帧
        // 与稳态只差一圈（加粗前 160×90 / 细化档：cells 1464 / quads 135；加粗后 A 档 1618 / 138）。
        // 为什么不是把 1.15 与 0.85 两个数字硬换位：初始 Prev 全暗，静止形状会**永久收敛到 0.85r**，
        // 四肢细 23%（面积 ~40%），既偏离已拍板的预览，也让 cells 掉到 8xx —— 实测见 art-bake/silhouette-preview。
        private const float PrevLitExpand = 1.20f;
        private const float PrevDarkShrink = 1.15f;

        /// <summary>没有可用皮肤时的统一冷色。</summary>
        private static readonly Color CoolTint = PresColor.Rgba(150, 214, 255, 1f);

        /// <summary>参与几何的关节下标（其余全部补点）：鼻 / 双肩 / 双肘 / 双腕 / 双髋 / 双膝。</summary>
        private static readonly int[] UsedJoints =
        {
            PoseSourceBase.LeftShoulder,
            PoseSourceBase.RightShoulder,
            PoseSourceBase.LeftElbow,
            PoseSourceBase.RightElbow,
            PoseSourceBase.LeftWrist,
            PoseSourceBase.RightWrist,
            PoseSourceBase.LeftHip,
            PoseSourceBase.RightHip,
            0,      // Nose
            13,     // LeftKnee
            14      // RightKnee
        };

        /// <summary>验证用的 ASCII 掩码转储（默认关；验收时临时打开一次，把 90 行 mask 打进 Console）。</summary>
        private static bool DumpMask = false;

        // ------------------------------------------------------------------
        // 状态
        // ------------------------------------------------------------------

        private sealed class PaneState
        {
            /// <summary>本帧亮格（行优先，行 0 = 最上）。</summary>
            public readonly bool[] Mask = new bool[CellCount];

            /// <summary>上一帧亮格（边缘迟滞用）。</summary>
            public readonly bool[] Prev = new bool[CellCount];

            /// <summary>形态学中间缓冲（逐次覆写，不分配）。</summary>
            public readonly bool[] Temp = new bool[CellCount];

            /// <summary>18 个关节的局部坐标（原点 = 双肩中点，单位 = U，y 向下）。</summary>
            public readonly Vector2[] Joint = new Vector2[18];

            /// <summary>该关节是否取到过有效值（丢帧时保持上一帧）。</summary>
            public readonly bool[] JointOk = new bool[18];

            /// <summary>膝盖切兜底的迟滞计数（只用 13 / 14 两个下标）。</summary>
            public readonly int[] KneeHold = new int[18];

            public int BindId = -1;
            public bool HasMask;
            public float LostSec;
            public float UpdateAccum;
            public float Scale;
            public bool ScaleOk;
            public float BodyCx;
            public bool AnchorOk;
            /// <summary>人形在栅格里的横向偏移（整格，±32 = 相机画面左右边缘）。</summary>
            public int OffsetCells;
            public float AnchorX;
            public float AnchorY;
            public Color Tint;
            public int Cells;
            public int Quads;
            public float DrawAlpha;

            /// <summary>
            /// 本 pane 的 [Silhouette] 诊断计时（每 pane 独立 1 Hz）。
            /// 双 pane 时两个 pane 每帧都会调 TickDiag，共用一个计时器会让 pane1 的行被 pane0 抢掉。
            /// </summary>
            public float DiagSec;

            /// <summary>换人 / 重新绑定：清掉几何（瞬切，不做插值）。</summary>
            public void ResetGeometry()
            {
                for (int i = 0; i < CellCount; i++)
                {
                    Mask[i] = false;
                    Prev[i] = false;
                    Temp[i] = false;
                }
                for (int i = 0; i < 18; i++)
                {
                    Joint[i] = Vector2.zero;
                    JointOk[i] = false;
                    KneeHold[i] = 0;
                }
                HasMask = false;
                LostSec = 0f;
                UpdateAccum = 0f;
                Scale = 0f;
                ScaleOk = false;
                BodyCx = 0f;
                AnchorOk = false;
                OffsetCells = 0;
                AnchorX = 0f;
                AnchorY = 0f;
                Cells = 0;
                Quads = 0;
                DrawAlpha = 0f;
            }
        }

        private readonly PaneState[] _states = new PaneState[MaxPanes];
        private readonly StringBuilder _diag = new StringBuilder(512);
        private int _quadsThisFrame;

        private static bool _prefsLoaded;
        private static bool _enabled = true;

        /// <summary>建一份剪影绘制器（构造时把 2 个视口的缓冲一次开好，之后每帧 0 分配）。</summary>
        public Silhouette()
        {
            for (int i = 0; i < _states.Length; i++) _states[i] = new PaneState();
            if (Sealed)
            {
                // 每个进程只打一行（构造只有一次），证明"功能代码在、但游戏内不画"
                Debug.Log("[Silhouette] 功能已封存：游戏内不再绘制（忽略 PlayerPrefs." + PrefKey
                    + "）；恢复请把 Silhouette.Sealed 改回 false");
            }
        }

        // ------------------------------------------------------------------
        // 开关（PlayerPrefs.poseSnakeSilhouette，缺键 = 开）
        // ------------------------------------------------------------------

        /// <summary>剪影是否开启（第一次读时从 PlayerPrefs 载入；缺键 = 开）。**封存期间恒为 false，且不读存档**。</summary>
        public static bool Enabled
        {
            get
            {
                if (Sealed) return false;   // 封存：不读 PlayerPrefs —— 存档里是 1 也不画
                EnsurePrefs();
                return _enabled;
            }
            set
            {
                if (Sealed)
                {
                    _enabled = false;       // 封存期间不接受打开，也不覆盖玩家原来的存档
                    return;
                }
                EnsurePrefs();
                if (_enabled == value) return;
                _enabled = value;
                PlayerPrefs.SetInt(PrefKey, value ? 1 : 0);
                PlayerPrefs.Save();
                Debug.Log("[Silhouette] 玩家剪影=" + (value ? "开" : "关")
                    + " · 存档键 PlayerPrefs." + PrefKey);
            }
        }

        private static void EnsurePrefs()
        {
            if (_prefsLoaded) return;
            _prefsLoaded = true;
            _enabled = PlayerPrefs.GetInt(PrefKey, 1) != 0;
        }

        // ------------------------------------------------------------------
        // 每帧
        // ------------------------------------------------------------------

        /// <summary>开始新的一帧：清方块预算（ArenaPresenter 在 painter.Begin() 之后调一次）。</summary>
        public void BeginFrame()
        {
            _quadsThisFrame = 0;
        }

        /// <summary>
        /// 画一块视口的剪影。**必须在 Backdrop 之后、世界内容（蛇 / 食物）之前调用**。
        /// dt = 物理帧间隔（暂停时为 0 → 整帧不画、不更新，成本为 0）。
        /// </summary>
        public void Draw(MeshPainter painter, int pane, GameWorld world, Rect view, float dt)
        {
            if (Sealed) return;                         // 功能封存：第一行就 return —— 零顶点、零栅格化（连 Enabled 都不读）
            if (!Enabled) return;                       // 关掉时一个顶点都不产生
            if (painter == null || dt <= 0f) return;    // 暂停（dt = 0）不画
            if (pane < 0 || pane >= _states.Length) return;
            if (view.width <= 1f || view.height <= 1f) return;

            PaneState st = _states[pane];
            PoseDebug pose = ReadyPoseFeed.At(pane);
            bool bound = pose.BindState == 2 && pose.BindId >= 0;

            if (bound && pose.BindId != st.BindId)
            {
                // 换人 / 首次绑定：直接切，不插值（否则会看到"人从 A 滑到 B"）
                st.BindId = pose.BindId;
                st.ResetGeometry();
            }

            bool live = false;
            if (bound)
            {
                st.UpdateAccum += dt;
                if (!st.HasMask || st.UpdateAccum >= UpdateIntervalSec)
                {
                    st.UpdateAccum = 0f;
                    live = Rebuild(st, pose, world, pane);
                }
                else
                {
                    live = st.HasMask;   // 中间帧：沿用上一份 mask
                }
            }

            if (live)
            {
                st.LostSec = 0f;
            }
            else
            {
                st.LostSec += dt;
                st.DrawAlpha = 0f;
                if (!st.HasMask || st.LostSec >= HoldSec + FadeSec)
                {
                    // 保持期 + 淡出期都过了：彻底清掉，等下一次绑定重新开始
                    st.HasMask = false;
                    st.Cells = 0;
                    st.Quads = 0;
                    st.BindId = -1;
                    return;
                }
            }

            if (!st.HasMask) return;

            float alpha = Alpha;
            if (st.LostSec > HoldSec) alpha *= Mathf.Clamp01(1f - (st.LostSec - HoldSec) / FadeSec);
            st.DrawAlpha = alpha;
            // 剪影矩形 = 本帧相机可视矩形：格子尺寸每帧跟着 view 走，所以永远铺满全屏（不是 480×270 的小框）。
            float cellW = view.width * (1f / GridWidth);
            float cellH = view.height * (1f / GridHeight);
            st.AnchorX = view.center.x;
            st.AnchorY = view.center.y;
            DrawMask(painter, st, alpha, cellW, cellH);
            TickDiag(dt, pane, st, cellW, cellH);
        }

        // ------------------------------------------------------------------
        // 几何：PoseDebug → 局部系（U）→ 栅格
        // ------------------------------------------------------------------

        private bool Rebuild(PaneState st, PoseDebug pose, GameWorld world, int pane)
        {
            Vector2[] lm = pose.Landmarks;
            int fw = pose.FrameWidth;
            int fh = pose.FrameHeight;
            if (lm == null || lm.Length < 18 || fw <= 0 || fh <= 0) return false;
            if (!Usable(lm[PoseSourceBase.LeftShoulder], fw, fh)) return false;
            if (!Usable(lm[PoseSourceBase.RightShoulder], fw, fh)) return false;

            Vector2 shL = lm[PoseSourceBase.LeftShoulder];
            Vector2 shR = lm[PoseSourceBase.RightShoulder];
            Vector2 s = new Vector2((shL.x + shR.x) * 0.5f, (shL.y + shR.y) * 0.5f);
            float u = Vector2.Distance(shL, shR);
            if (u < 8f)
            {
                // 双肩塌成一点（侧身 / 贴边）：用"鼻 → 双肩中点"的实测比例（≈0.45U）反推
                if (!Usable(lm[0], fw, fh)) return false;
                u = Vector2.Distance(lm[0], s) * 2.2f;
                if (u < 8f) return false;
            }
            float invU = 1f / u;

            // ---- 关节局部化 + 逐关节 EMA（丢某个关节时保持上一帧，绝不用 0 / NaN）----
            for (int i = 0; i < UsedJoints.Length; i++)
            {
                int idx = UsedJoints[i];
                Vector2 local;
                if (!TryLocal(lm[idx], fw, fh, s, invU, out local)) continue;
                if (st.JointOk[idx]) st.Joint[idx] = Vector2.Lerp(st.Joint[idx], local, JointAlpha);
                else
                {
                    st.Joint[idx] = local;
                    st.JointOk[idx] = true;
                }
            }

            // ---- 头：鼻（缺 → 肩上方 0.48U 的常数补点）----
            Vector2 head;
            if (st.JointOk[0] && st.Joint[0].y < 0.05f) head = st.Joint[0];
            else head = new Vector2(0f, HeadFallbackY);

            // ---- 髋：可见性走 PoseDebug（真机 0.93/0.95，最稳的一对）----
            Vector2 hipL;
            Vector2 hipR;
            bool hipLOk = st.JointOk[PoseSourceBase.LeftHip] && pose.VisLeftHip >= GameConfig.Pose.HipVisibility;
            bool hipROk = st.JointOk[PoseSourceBase.RightHip] && pose.VisRightHip >= GameConfig.Pose.HipVisibility;
            if (hipLOk && hipROk)
            {
                hipL = st.Joint[PoseSourceBase.LeftHip];
                hipR = st.Joint[PoseSourceBase.RightHip];
            }
            else if (hipLOk)
            {
                hipL = st.Joint[PoseSourceBase.LeftHip];
                hipR = new Vector2(-hipL.x, hipL.y);          // 单侧缺 → 镜像另一侧
            }
            else if (hipROk)
            {
                hipR = st.Joint[PoseSourceBase.RightHip];
                hipL = new Vector2(-hipR.x, hipR.y);
            }
            else
            {
                hipL = new Vector2(-HipFallbackX, HipFallbackY);   // 只露上半身 → 按躯干推算
                hipR = new Vector2(HipFallbackX, HipFallbackY);
            }
            Vector2 hipMid = new Vector2((hipL.x + hipR.x) * 0.5f, (hipL.y + hipR.y) * 0.5f);

            // ---- 腿：膝按几何合理性采信 + 迟滞；踝一律不外采信（真机可见性 0.04）----
            Vector2 kneeL = ResolveKnee(st, hipL, 13);
            Vector2 kneeR = ResolveKnee(st, hipR, 14);
            Vector2 ankleL = new Vector2(kneeL.x, kneeL.y + ShinFallbackY);
            Vector2 ankleR = new Vector2(kneeR.x, kneeR.y + ShinFallbackY);

            // ---- 手臂：肩→肘→腕，缺一截按比例补（不画断肢）----
            Vector2 elbowL;
            Vector2 wristL;
            Vector2 elbowR;
            Vector2 wristR;
            ResolveArm(st, PoseSourceBase.LeftShoulder, PoseSourceBase.LeftElbow, PoseSourceBase.LeftWrist,
                out elbowL, out wristL);
            ResolveArm(st, PoseSourceBase.RightShoulder, PoseSourceBase.RightElbow, PoseSourceBase.RightWrist,
                out elbowR, out wristR);

            // ---- 尺度：身高（头顶 → 最低踝）固定占 80 行（= H/36×32 = 栅格的 8/9），EMA 防跳档 ----
            float topY = head.y - HeadR;
            float bottomY = ankleL.y > ankleR.y ? ankleL.y : ankleR.y;
            float bodyH = bottomY - topY;
            if (bodyH < MinBodyHeightU) bodyH = MinBodyHeightU;
            if (bodyH > MaxBodyHeightU) bodyH = MaxBodyHeightU;
            float targetScale = HeightCells / bodyH;
            if (st.ScaleOk) st.Scale += (targetScale - st.Scale) * ScaleAlpha;
            else
            {
                st.Scale = targetScale;
                st.ScaleOk = true;
            }

            // ---- 摆位：骨架在相机画面里的归一化横坐标 → 栅格列偏移（1:1 直接映射，不再乘 0.55）----
            // 画面中央 = 第 80 列；人站在画面左缘（-0.5）→ 偏移 -80 格 = 屏幕左缘。
            // 取整格是为了让 quad 边界始终落在像素网格上（不做亚像素平滑，见文件头「硬边」）。
            float bodyCx = (s.x - fw * 0.5f) * (1f / fw);
            if (bodyCx < -0.5f) bodyCx = -0.5f;
            else if (bodyCx > 0.5f) bodyCx = 0.5f;
            if (st.AnchorOk) st.BodyCx += (bodyCx - st.BodyCx) * AnchorAlpha;
            else
            {
                st.BodyCx = bodyCx;
                st.AnchorOk = true;
            }
            int offsetCells = Mathf.RoundToInt(st.BodyCx * GridWidth);
            if (offsetCells < -HalfCols) offsetCells = -HalfCols;
            else if (offsetCells > HalfCols) offsetCells = HalfCols;
            st.OffsetCells = offsetCells;
            st.Tint = ResolveTint(world, pane);

            // ---- 栅格化 + 形态学 + 细化档 ----
            Rasterize(st, head, hipL, hipR, hipMid, kneeL, kneeR, ankleL, ankleR,
                elbowL, wristL, elbowR, wristR);
            Morph(st);
            // 细化档：圆头 / 手臂分段 + 肩球 + 肘球 / 手 / 脚 / 膝球。挂在形态学之后（与上一轮预览工具同一个插入点），
            // 所以它的追加图元不会被"去孤岛 / 补洞"吃掉；全部仍是二值 + 硬边。
            DetailPass(st, head, hipMid, kneeL, kneeR, ankleL, ankleR, elbowL, wristL, elbowR, wristR);

            // 本帧结果留作下一帧的迟滞基准
            for (int i = 0; i < CellCount; i++) st.Prev[i] = st.Mask[i];
            st.Cells = CountCells(st.Mask);
            st.HasMask = st.Cells > 0;
            return st.HasMask;
        }

        /// <summary>膝：几何合理性（在髋下方 0.25~1.15U、左右偏移 &lt; 0.75U）+ 连续 N 帧才切兜底。</summary>
        private static Vector2 ResolveKnee(PaneState st, Vector2 hip, int index)
        {
            Vector2 fallback = new Vector2(hip.x, hip.y + KneeFallbackY);
            if (!st.JointOk[index])
            {
                st.KneeHold[index] = 0;
                return fallback;
            }
            Vector2 knee = st.Joint[index];
            float dy = knee.y - hip.y;
            float dx = knee.x - hip.x;
            bool plausible = dy > KneeMinDropU && dy < KneeMaxDropU
                && (dx < 0f ? -dx : dx) < KneeMaxSideU;
            if (plausible)
            {
                st.KneeHold[index] = 0;
                return knee;
            }
            if (st.KneeHold[index] < KneeHoldFrames) st.KneeHold[index]++;
            return st.KneeHold[index] >= KneeHoldFrames ? fallback : knee;
        }

        /// <summary>手臂补点：肘 vs 腕逐级降级，整条都不可信时垂直向下补一段（比不画更像人）。</summary>
        private static void ResolveArm(PaneState st, int shIndex, int elIndex, int wrIndex,
            out Vector2 elbow, out Vector2 wrist)
        {
            Vector2 sh = st.Joint[shIndex];
            bool wristOk = st.JointOk[wrIndex]
                && InRange(st.Joint[wrIndex], sh, MinWristToShoulderU, MaxWristToShoulderU);
            bool elbowOk = st.JointOk[elIndex]
                && InRange(st.Joint[elIndex], sh, MinUpperArmU, MaxUpperArmU);

            if (elbowOk)
            {
                elbow = st.Joint[elIndex];
                if (wristOk && InRange(st.Joint[wrIndex], elbow, MinForeArmU, MaxForeArmU))
                {
                    wrist = st.Joint[wrIndex];
                }
                else
                {
                    wrist = new Vector2(
                        elbow.x + (elbow.x - sh.x) * WristExtend,
                        elbow.y + (elbow.y - sh.y) * WristExtend);
                }
                return;
            }

            if (wristOk)
            {
                wrist = st.Joint[wrIndex];
                elbow = new Vector2(
                    sh.x + (wrist.x - sh.x) * ElbowFromWrist,
                    sh.y + (wrist.y - sh.y) * ElbowFromWrist);
                return;
            }

            elbow = new Vector2(sh.x, sh.y + ElbowDownY);
            wrist = new Vector2(elbow.x, elbow.y + ElbowDownY * WristExtend);
        }

        private static void Rasterize(PaneState st, Vector2 head, Vector2 hipL, Vector2 hipR, Vector2 hipMid,
            Vector2 kneeL, Vector2 kneeR, Vector2 ankleL, Vector2 ankleR,
            Vector2 elbowL, Vector2 wristL, Vector2 elbowR, Vector2 wristR)
        {
            for (int i = 0; i < CellCount; i++) st.Mask[i] = false;

            float invScale = 1f / st.Scale;
            float headTop = head.y - HeadR;
            float tol = 0.5f * (1.41421356f * invScale) * EdgeTolerance;
            Vector2 origin = Vector2.zero;   // 双肩中点 = 局部原点

            // 头（圆，起点 = 终点）+ 颈（细化档会用覆盖率像素圆重画这个头，见 DetailPass ①）
            RasterCapsule(st, head, head, HeadR, invScale, headTop, tol);
            RasterCapsule(st, origin, head, NeckR, invScale, headTop, tol);
            // 肩线（左右肩直接连一条横带）：160×90 上肩宽仍是人形最强的识别特征，比躯干更重要
            RasterCapsule(st, st.Joint[PoseSourceBase.LeftShoulder], st.Joint[PoseSourceBase.RightShoulder],
                ShoulderR, invScale, headTop, tol);
            // 躯干（胸 → 腰锥形：origin 最宽、hipMid 最窄 = 倒梯形）+ 髋桥（裆部收口）
            // 旧版是"0.26 直筒到 45% + 0.22 到髋"的两段，腰以上几乎不收口；改成锥形后 160×90 上才看得出收腰，
            // 同时把胸以下的躯干让开，手臂加粗 35% 后也不会贴成一坨（**不靠把手臂改细**解决粘连）。
            TaperedSegment(st, origin, hipMid, TorsoR, WaistR, invScale, headTop, tol, 3);
            RasterCapsule(st, hipL, hipR, HipBridgeR, invScale, headTop, tol);
            // 手臂（从外扩后的肩点起画；基础档的细胶囊必须用同一个肩点，否则它会变成一条把缝填死的"连接桥"）
            Vector2 armL = ArmAnchor(st, PoseSourceBase.LeftShoulder);
            Vector2 armR = ArmAnchor(st, PoseSourceBase.RightShoulder);
            RasterCapsule(st, armL, elbowL, UpperArmR, invScale, headTop, tol);
            RasterCapsule(st, elbowL, wristL, ForeArmR, invScale, headTop, tol);
            RasterCapsule(st, armR, elbowR, UpperArmR, invScale, headTop, tol);
            RasterCapsule(st, elbowR, wristR, ForeArmR, invScale, headTop, tol);
            // 腿
            RasterCapsule(st, hipL, kneeL, ThighR, invScale, headTop, tol);
            RasterCapsule(st, kneeL, ankleL, ShinR, invScale, headTop, tol);
            RasterCapsule(st, hipR, kneeR, ThighR, invScale, headTop, tol);
            RasterCapsule(st, kneeR, ankleR, ShinR, invScale, headTop, tol);
        }

        /// <summary>
        /// 一条胶囊（a → b，半径 r，单位都是 U）栅格化到 mask：只遍历它自己的 AABB，
        /// 逐格算「格中心 → 线段」的距离。
        /// 迟滞：上一帧已亮的格用 1.20r（放宽，稳住），上一帧暗的格用 1.15r（收紧，进不来）——
        /// 方向必须是"亮格更宽松"，反过来就会 2 帧极限环（静止 7.5Hz 抖动的成因，见 PrevLitExpand 注释）。
        /// </summary>
        private static void RasterCapsule(PaneState st, Vector2 a, Vector2 b, float r,
            float invScale, float headTop, float tol)
        {
            float expand = r + tol;
            float minX = a.x < b.x ? a.x : b.x;
            float maxX = a.x > b.x ? a.x : b.x;
            float minY = a.y < b.y ? a.y : b.y;
            float maxY = a.y > b.y ? a.y : b.y;
            float scale = 1f / invScale;

            int colBase = HalfCols + st.OffsetCells;   // 人形的横向落点（整格）
            int x0 = Mathf.FloorToInt((minX - expand) * scale + colBase) - 1;
            int x1 = Mathf.CeilToInt((maxX + expand) * scale + colBase) + 1;
            int y0 = Mathf.FloorToInt((minY - expand - headTop) * scale + TopMarginCells) - 1;
            int y1 = Mathf.CeilToInt((maxY + expand - headTop) * scale + TopMarginCells) + 1;
            if (x0 < 0) x0 = 0;
            if (y0 < 0) y0 = 0;
            if (x1 > GridWidth - 1) x1 = GridWidth - 1;
            if (y1 > GridHeight - 1) y1 = GridHeight - 1;
            if (x0 > x1 || y0 > y1) return;

            for (int cy = y0; cy <= y1; cy++)
            {
                float uy = headTop + (cy + 0.5f - TopMarginCells) * invScale;
                int row = cy * GridWidth;
                for (int cx = x0; cx <= x1; cx++)
                {
                    int idx = row + cx;
                    float ux = (cx + 0.5f - colBase) * invScale;
                    float threshold = (st.Prev[idx] ? r * PrevLitExpand : r * PrevDarkShrink) + tol;
                    if (DistSqToSegment(ux, uy, a, b) <= threshold * threshold) st.Mask[idx] = true;
                }
            }
        }

        /// <summary>形态学两轮：① 去孤岛（8 邻居 ≤ 1 置 0）② 补洞（8 邻居 ≥ 6 置 1）。</summary>
        private static void Morph(PaneState st)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                for (int cy = 0; cy < GridHeight; cy++)
                {
                    int row = cy * GridWidth;
                    for (int cx = 0; cx < GridWidth; cx++)
                    {
                        int idx = row + cx;
                        int n = NeighborCount(st.Mask, cx, cy);
                        bool v = st.Mask[idx];
                        if (v && n <= 1) v = false;
                        else if (!v && n >= 6) v = true;
                        st.Temp[idx] = v;
                    }
                }
                // 不做"填行内单格缝"：160×90 上手臂与躯干之间通常只有 2~4 格缝，
                // 一旦填上，四肢就并成一整块，读起来是"一坨"而不是"一个人"。
                for (int i = 0; i < CellCount; i++) st.Mask[i] = st.Temp[i];
            }
        }

        private static int NeighborCount(bool[] mask, int cx, int cy)
        {
            int n = 0;
            for (int dy = -1; dy <= 1; dy++)
            {
                int y = cy + dy;
                if (y < 0 || y >= GridHeight) continue;
                int row = y * GridWidth;
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int x = cx + dx;
                    if (x < 0 || x >= GridWidth) continue;
                    if (mask[row + x]) n++;
                }
            }
            return n;
        }

        private static int CountCells(bool[] mask)
        {
            int n = 0;
            for (int i = 0; i < CellCount; i++)
            {
                if (mask[i]) n++;
            }
            return n;
        }

        // ------------------------------------------------------------------
        // 细化档：圆头 / 手臂分段 + 肘 / 手 / 脚
        //   全部是二值 + 硬边：没有抗锯齿、没有羽化、没有半透明边缘格、没有亚像素平滑。
        //   追加在 Morph 之后（与上一轮预览工具的插入点相同），只用基础档的同一份 PaneState / 私有栅格化函数，
        //   基础 12 条胶囊的定义一处都没有复制。
        // ------------------------------------------------------------------

        /// <summary>
        /// 细化档图元（单位全部是 U = 双肩跨度，与基础档同一套口径）：
        ///   ① 头：格内 4×4 子采样覆盖率 ≥ 50% 的像素圆 —— 基础档的头是"格心到圆心的距离"，AABB 又只按 r+tol 扩，
        ///      圆会被裁掉两条平边，低分辨率下看着像圆角方块；覆盖率判定同时解决平边和左右不对称；
        ///   ② 颈：**本轮不做收窄**，见下方说明块（留待改比例后再启用）；
        ///   ③ 臂：肩厚肘薄的锥形（3 段逼近）+ 肩球 + 肘球 —— 加粗后仍能看出三角肌与肘的转折；
        ///   ④ 手：腕端 0.14U 见方的轴对齐硬块（沿前臂方向外移，不盖住腕关节）；
        ///   ⑤ 脚：踝端 0.29U × 0.116U 的横块（向身体外侧偏）；
        ///   ⑥ 膝：大腿/小腿交界补一个关节球 —— 腿加粗后若没有膝，读起来就是两根直管。
        /// 只读写 <see cref="PaneState.Mask"/>，不碰世界状态、不分配。
        /// </summary>
        private static void DetailPass(PaneState st, Vector2 head, Vector2 hipMid,
            Vector2 kneeL, Vector2 kneeR, Vector2 ankleL, Vector2 ankleR,
            Vector2 elbowL, Vector2 wristL, Vector2 elbowR, Vector2 wristR)
        {
            float invScale = 1f / st.Scale;
            float headTop = head.y - HeadR;
            float tol = 0.5f * (1.41421356f * invScale) * EdgeTolerance;

            // ① 头：覆盖式硬阈值像素圆（亮的置 1、覆盖率不足 50% 的置 0，把基础档的平边 / 方角一起清掉）。
            //    半径取 HeadR × 进入阈值（1.15r）：基础档真正生效的光阈值就是这个数，两档头部尺寸一致，
            //    差异只在"圆 vs 方"。
            float headReff = HeadR * PrevDarkShrink;
            RasterDiscCoverage(st, head, headReff, invScale, headTop);

            // ② 颈：**不做收颈**（用户已拍板：本轮不改人物比例）。
            //    原因不是实现，是比例 ——
            //      头下沿  = head.y + HeadR×1.15 + tol = -0.48 + 0.322 + 0.012 = -0.146U
            //      肩带上沿 = -ShoulderR×1.15 - tol        = -0.138 - 0.012      = -0.150U
            //    两者只差 0.004U（160×90 上 0.1 格）：头几乎直接长在肩带上，骨架里根本没给脖子留空间。
            //    上一轮预览里那根 0.075U 窄颈胶囊实测是 no-op（它的亮格是 0.10U 颈胶囊的真子集），本轮直接不画。
            //    ---- 留待改比例后再启用 ----
            //    启用前提（二选一，都会改人物比例，必须单独拍板）：头抬 ~0.05U（HeadFallbackY 之外补一档），
            //    或 HeadR 0.28 → 0.24。
            //    届时加：RasterCapsule(st, origin, head, NeckRNarrow = 0.075f, invScale, headTop, tol);
            //    并把「基础档颈部超出窄颈的那一圈」清掉 —— 清之前必须确认那一圈不同时属于头 / 肩带，
            //    否则会直接在颈根开洞（64×36 时代就是这么破相的）。

            // ③ 臂：锥形（肩 0.128U → 肘 0.098U，肘 0.098U → 腕 0.075U）+ 肩球 + 肘球。
            // 肩点用 ArmAnchor 外扩 0.02U：垂手时上臂内侧与躯干之间实测仍有 2 格暗缝；
            // 如果加粗后还是贴住，先加大 ArmOutset / 收 WaistR，**不靠把手臂改细**。
            Vector2 armL = ArmAnchor(st, PoseSourceBase.LeftShoulder);
            Vector2 armR = ArmAnchor(st, PoseSourceBase.RightShoulder);
            TaperedSegment(st, armL, elbowL, UpperArmR0, UpperArmR1, invScale, headTop, tol, 3);
            TaperedSegment(st, elbowL, wristL, ForeArmR0, ForeArmR1, invScale, headTop, tol, 3);
            TaperedSegment(st, armR, elbowR, UpperArmR0, UpperArmR1, invScale, headTop, tol, 3);
            TaperedSegment(st, elbowR, wristR, ForeArmR0, ForeArmR1, invScale, headTop, tol, 3);
            RasterCapsule(st, armL, armL, ShoulderCapR, invScale, headTop, tol);
            RasterCapsule(st, armR, armR, ShoulderCapR, invScale, headTop, tol);
            RasterCapsule(st, elbowL, elbowL, ElbowKnobR, invScale, headTop, tol);
            RasterCapsule(st, elbowR, elbowR, ElbowKnobR, invScale, headTop, tol);

            // ④ 手 / ⑤ 脚 / ⑥ 膝球
            HandBlock(st, elbowL, wristL, invScale, headTop);
            HandBlock(st, elbowR, wristR, invScale, headTop);
            FootBlock(st, hipMid, ankleL, invScale, headTop);
            FootBlock(st, hipMid, ankleR, invScale, headTop);
            RasterCapsule(st, kneeL, kneeL, KneeKnobR, invScale, headTop, tol);
            RasterCapsule(st, kneeR, kneeR, KneeKnobR, invScale, headTop, tol);
        }

        // ---- 栅格坐标换算（与 RasterCapsule 里的 ux / uy 公式互为反函数）----

        /// <summary>局部系横坐标（U）→ 列号。</summary>
        private static int CellXOf(PaneState st, float ux)
        {
            return Mathf.FloorToInt(ux * st.Scale + HalfCols + st.OffsetCells);
        }

        /// <summary>局部系纵坐标（U）→ 行号。</summary>
        private static int CellYOf(PaneState st, float uy, float headTop)
        {
            return Mathf.FloorToInt((uy - headTop) * st.Scale + TopMarginCells);
        }

        /// <summary>列号 → 格心的局部横坐标（U）。</summary>
        private static float UxOfCenter(PaneState st, int cx, float invScale)
        {
            return (cx + 0.5f - (HalfCols + st.OffsetCells)) * invScale;
        }

        /// <summary>行号 → 格心的局部纵坐标（U）。</summary>
        private static float UyOfCenter(int cy, float headTop, float invScale)
        {
            return headTop + (cy + 0.5f - TopMarginCells) * invScale;
        }

        /// <summary>
        /// ① 覆盖率像素圆：格内 4×4 子采样，覆盖率 ≥ 50% 即亮 —— 输出仍是二值硬边（不是抗锯齿）。
        /// 只覆盖式重画"圆自己够得到的格"（reach = r + 0.75 格），且只允许消掉外轮廓上的格：
        /// 上下左右四邻全亮的是内部格（头颈肩交界处），清掉就是一个洞 —— 留着。
        /// </summary>
        private static void RasterDiscCoverage(PaneState st, Vector2 c, float r, float invScale, float headTop)
        {
            int x0 = CellXOf(st, c.x - r) - 1;
            int x1 = CellXOf(st, c.x + r) + 1;
            int y0 = CellYOf(st, c.y - r, headTop) - 1;
            int y1 = CellYOf(st, c.y + r, headTop) + 1;
            if (x0 < 0) x0 = 0;
            if (y0 < 0) y0 = 0;
            if (x1 > GridWidth - 1) x1 = GridWidth - 1;
            if (y1 > GridHeight - 1) y1 = GridHeight - 1;

            float r2 = r * r;
            float reach = r + 0.75f * invScale;      // 只碰圆自己覆盖到的格，别把旁边的颈 / 肩带一起清了
            float reach2 = reach * reach;
            const float Inv = 1f / 4f;
            for (int cy = y0; cy <= y1; cy++)
            {
                int row = cy * GridWidth;
                for (int cx = x0; cx <= x1; cx++)
                {
                    int hit = 0;
                    for (int sy = 0; sy < 4; sy++)
                    {
                        float uyS = headTop + (cy + (sy + 0.5f) * Inv - TopMarginCells) * invScale;
                        float dy = uyS - c.y;
                        for (int sx = 0; sx < 4; sx++)
                        {
                            float uxS = (cx + (sx + 0.5f) * Inv - (HalfCols + st.OffsetCells)) * invScale;
                            float dx = uxS - c.x;
                            if (dx * dx + dy * dy <= r2) hit++;
                        }
                    }
                    float mdx = UxOfCenter(st, cx, invScale) - c.x;
                    float mdy = UyOfCenter(cy, headTop, invScale) - c.y;
                    if (mdx * mdx + mdy * mdy > reach2) continue;
                    bool on = hit * 2 >= 16;
                    if (!on && st.Mask[row + cx] && Interior(st, cx, cy)) continue;
                    st.Mask[row + cx] = on;
                }
            }
        }

        /// <summary>四邻是否全亮（= 内部格，不是外轮廓）。</summary>
        private static bool Interior(PaneState st, int cx, int cy)
        {
            if (cx <= 0 || cy <= 0 || cx >= GridWidth - 1 || cy >= GridHeight - 1) return false;
            int row = cy * GridWidth;
            return st.Mask[row + cx - 1] && st.Mask[row + cx + 1]
                && st.Mask[row - GridWidth + cx] && st.Mask[row + GridWidth + cx];
        }

        /// <summary>
        /// 肩点外扩：从双肩中点指向该肩的方向再向外推 ArmOutset（U）；肩塌成一点时原样返回。
        /// 只影响"画出来的肩/臂"，不参与姿态判定（剪影本来就是纯表现）。
        /// </summary>
        private static Vector2 ArmAnchor(PaneState st, int index)
        {
            Vector2 p = st.Joint[index];
            // ArmOutset = 0 时 k = 0，等价于不外扩；不写 if (ArmOutset <= 0) 是因为常量分支会触发 CS0162。
            float len = Mathf.Sqrt(p.x * p.x + p.y * p.y);
            if (len < 1e-4f) return p;
            float k = ArmOutset / len;
            return new Vector2(p.x + p.x * k, p.y + p.y * k);
        }

        /// <summary>
        /// ③ 锥形分段：半径沿线段从 ra 线性变到 rb，用 segs 段等半径胶囊逼近（硬边，段与段之间无缝）。
        /// </summary>
        private static void TaperedSegment(PaneState st, Vector2 a, Vector2 b, float ra, float rb,
            float invScale, float headTop, float tol, int segs)
        {
            if (segs < 1) segs = 1;
            for (int i = 0; i < segs; i++)
            {
                float t0 = (float)i / segs;
                float t1 = (float)(i + 1) / segs;
                Vector2 p0 = Vector2.Lerp(a, b, t0);
                Vector2 p1 = Vector2.Lerp(a, b, t1);
                float r = ra + (rb - ra) * ((t0 + t1) * 0.5f);
                RasterCapsule(st, p0, p1, r, invScale, headTop, tol);
            }
        }

        /// <summary>④ 手：腕端 0.12U 见方的轴对齐硬块，沿前臂方向外移 0.06U（不盖住腕关节）。</summary>
        private static void HandBlock(PaneState st, Vector2 elbow, Vector2 wrist, float invScale, float headTop)
        {
            float dx = wrist.x - elbow.x;
            float dy = wrist.y - elbow.y;
            float len = (float)System.Math.Sqrt(dx * dx + dy * dy);
            float nx = 0f;
            float ny = 1f;
            if (len > 1e-4f)
            {
                nx = dx / len;
                ny = dy / len;
            }
            Vector2 c = new Vector2(wrist.x + nx * HandOffset, wrist.y + ny * HandOffset);
            RasterBox(st, c, HandHalf, HandHalf, invScale, headTop);
        }

        /// <summary>⑤ 脚：踝端 0.26U × 0.11U 的横块，朝身体外侧偏 0.05U（脚掌朝外）。</summary>
        private static void FootBlock(PaneState st, Vector2 hipMid, Vector2 ankle, float invScale, float headTop)
        {
            float side = ankle.x - hipMid.x;
            float outDir = side < 0f ? -1f : 1f;
            Vector2 c = new Vector2(ankle.x + outDir * FootOffset, ankle.y + FootHalfH * 0.7f);
            RasterBox(st, c, FootHalfW, FootHalfH, invScale, headTop);
        }

        /// <summary>轴对齐实心方块：格心落在方块内即亮（硬边，格子边界就是方块边界）。</summary>
        private static void RasterBox(PaneState st, Vector2 c, float halfW, float halfH,
            float invScale, float headTop)
        {
            float tol = 0.5f * (1.41421356f * invScale) * EdgeTolerance;
            int x0 = CellXOf(st, c.x - halfW - tol) - 1;
            int x1 = CellXOf(st, c.x + halfW + tol) + 1;
            int y0 = CellYOf(st, c.y - halfH - tol, headTop) - 1;
            int y1 = CellYOf(st, c.y + halfH + tol, headTop) + 1;
            if (x0 < 0) x0 = 0;
            if (y0 < 0) y0 = 0;
            if (x1 > GridWidth - 1) x1 = GridWidth - 1;
            if (y1 > GridHeight - 1) y1 = GridHeight - 1;

            for (int cy = y0; cy <= y1; cy++)
            {
                float uy = UyOfCenter(cy, headTop, invScale);
                if (uy < c.y - halfH || uy > c.y + halfH) continue;
                int row = cy * GridWidth;
                for (int cx = x0; cx <= x1; cx++)
                {
                    float ux = UxOfCenter(st, cx, invScale);
                    if (ux < c.x - halfW || ux > c.x + halfW) continue;
                    st.Mask[row + cx] = true;
                }
            }
        }

        // ------------------------------------------------------------------
        // 出图：mask → 每行合并连续段 → MeshPainter.Quad（不新增 draw call）
        // ------------------------------------------------------------------

        private void DrawMask(MeshPainter painter, PaneState st, float alpha, float cellW, float cellH)
        {
            // 一个连续段 = 一个纯色 quad：没有羽化、没有边缘半透明格、没有亚像素平滑。
            // 格子边界就是 quad 边界，网格永远按「整格」铺：cellW = view.width / 160、cellH = view.height / 90
            // （1080p 下两者都恰好是 12px，所以格子边界天然落在整像素上）。
            Color32 color = PresColor.C32(st.Tint, alpha);
            float ax = st.AnchorX;
            float ay = st.AnchorY;
            int quads = 0;

            for (int cy = 0; cy < GridHeight; cy++)
            {
                if (_quadsThisFrame >= MaxQuadsPerFrame) break;
                float yTop = ay + (GridHeight * 0.5f - cy) * cellH;
                float yBottom = yTop - cellH;
                int row = cy * GridWidth;
                int cx = 0;
                while (cx < GridWidth)
                {
                    if (!st.Mask[row + cx])
                    {
                        cx++;
                        continue;
                    }
                    int start = cx;
                    while (cx < GridWidth && st.Mask[row + cx]) cx++;
                    int end = cx;
                    if (_quadsThisFrame >= MaxQuadsPerFrame) break;

                    float x0 = ax + (start - HalfCols) * cellW;
                    float x1 = ax + (end - HalfCols) * cellW;
                    painter.Quad(new Vector2(x0, yBottom), new Vector2(x1, yBottom),
                        new Vector2(x1, yTop), new Vector2(x0, yTop), color);
                    _quadsThisFrame++;
                    quads++;
                }
            }

            st.Quads = quads;
        }

        // ------------------------------------------------------------------
        // 诊断（1 Hz 一行，只在真的在画的时候打）
        // ------------------------------------------------------------------

        private void TickDiag(float dt, int pane, PaneState st, float cellW, float cellH)
        {
            // 每 pane 独立计时：pane0 / pane1 各按自己的 1 Hz 节奏打行，谁都不会把对方抢掉。
            st.DiagSec += dt;
            if (st.DiagSec < DiagPeriodSec) return;
            st.DiagSec = 0f;
            if (st.Cells <= 0) return;

            _diag.Length = 0;
            _diag.Append("[Silhouette] pane=").Append(pane)
                .Append(" bind=").Append(st.BindId)
                .Append(" cells=").Append(st.Cells)
                .Append(" quads=").Append(st.Quads)
                .Append(" scale=").Append(st.Scale.ToString("0.00", CultureInfo.InvariantCulture))
                .Append(" alpha=").Append(st.DrawAlpha.ToString("0.00", CultureInfo.InvariantCulture))
                .Append(" lost=").Append(st.LostSec.ToString("0.00", CultureInfo.InvariantCulture))
                .Append(" grid=").Append(GridWidth).Append('x').Append(GridHeight)
                .Append(" cell=").Append(cellW.ToString("0.0", CultureInfo.InvariantCulture)).Append('x')
                .Append(cellH.ToString("0.0", CultureInfo.InvariantCulture))
                .Append(" xoff=").Append(st.OffsetCells)
                .Append(" anchor=(").Append(st.AnchorX.ToString("0", CultureInfo.InvariantCulture)).Append(',')
                .Append(st.AnchorY.ToString("0", CultureInfo.InvariantCulture)).Append(')');
            if (DumpMask)
            {
                _diag.Append('\n');
                for (int cy = 0; cy < GridHeight; cy++)
                {
                    for (int cx = 0; cx < GridWidth; cx++)
                    {
                        _diag.Append(st.Mask[cy * GridWidth + cx] ? '#' : '.');
                    }
                    if (cy < GridHeight - 1) _diag.Append('\n');
                }
            }
            Debug.Log(_diag.ToString());
        }

        // ------------------------------------------------------------------
        // 小工具
        // ------------------------------------------------------------------

        /// <summary>颜色：玩家皮肤主色（提亮后）或统一冷色；alpha 在绘制时按帧乘上去。</summary>
        private static Color ResolveTint(GameWorld world, int pane)
        {
            ISnake player = null;
            if (world != null && world.Players != null && pane >= 0 && pane < world.Players.Count)
            {
                player = world.Players[pane];
            }
            if (player != null && !string.IsNullOrEmpty(player.SkinId))
            {
                Color skin = SkinCatalog.BodyColorOf(player.SkinId);
                return PresColor.Mix(skin, Color.white, 0.45f);
            }
            return CoolTint;
        }

        /// <summary>坐标是否可用（非 NaN / 非未检出的 (0,0) 哨兵 / 没跑到画面外太远）。</summary>
        private static bool Usable(Vector2 p, int fw, int fh)
        {
            if (float.IsNaN(p.x) || float.IsNaN(p.y)) return false;
            if (float.IsInfinity(p.x) || float.IsInfinity(p.y)) return false;
            if (p.x == 0f && p.y == 0f) return false;
            float mx = fw * 0.25f;
            float my = fh * 0.25f;
            return p.x >= -mx && p.x <= fw + mx && p.y >= -my && p.y <= fh + my;
        }

        /// <summary>像素坐标 → 局部系（原点 = 双肩中点，单位 = U）。不可用时返回 false。</summary>
        private static bool TryLocal(Vector2 px, int fw, int fh, Vector2 origin, float invU, out Vector2 local)
        {
            local = Vector2.zero;
            if (!Usable(px, fw, fh)) return false;
            local = new Vector2((px.x - origin.x) * invU, (px.y - origin.y) * invU);
            return true;
        }

        /// <summary>点到点的距离是否落在 [min, max]（单位 U）内 —— 剔除"坐标乱飞"的肘 / 腕。</summary>
        private static bool InRange(Vector2 p, Vector2 anchor, float min, float max)
        {
            float dx = p.x - anchor.x;
            float dy = p.y - anchor.y;
            float d2 = dx * dx + dy * dy;
            return d2 >= min * min && d2 <= max * max;
        }

        /// <summary>点到线段的距离平方（局部系，单位 U）；线段退化成一个点也能算。</summary>
        private static float DistSqToSegment(float px, float py, Vector2 a, Vector2 b)
        {
            float dx = b.x - a.x;
            float dy = b.y - a.y;
            float qx = px - a.x;
            float qy = py - a.y;
            float len2 = dx * dx + dy * dy;
            float t = 0f;
            if (len2 > 1e-8f)
            {
                t = (qx * dx + qy * dy) / len2;
                if (t < 0f) t = 0f;
                else if (t > 1f) t = 1f;
            }
            float ex = qx - dx * t;
            float ey = qy - dy * t;
            return ex * ex + ey * ey;
        }
    }
}
