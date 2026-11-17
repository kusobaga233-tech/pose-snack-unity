using UnityEngine;

namespace PoseSnake.Config
{
    /// <summary>
    /// config.js 的 CONFIG 忠实翻译：所有数值照搬（世界像素 / 秒 / 弧度），不换算、不"优化"。
    /// 玩法职责：全局数值的唯一出处；运行时可调项见 Tuning，派生量（世界尺寸、蛇半径）见本文件末尾。
    /// 命名规则：config.js 的 camelCase 改成 C# 的 PascalCase，单词顺序不变 —— 禁止另起名字。
    /// </summary>
    public static partial class GameConfig
    {
        /// <summary>世界 = 3×3 个屏幕大小。世界像素即坐标单位，y 轴向下（与 Web 画布一致，见 TECH_DESIGN 第 3 节）。</summary>
        public static class World
        {
            public const float TileW = 1600f;
            public const float TileH = 900f;
            public const int TilesX = 3;
            public const int TilesY = 3;

            /// <summary>世界宽（= config.js 里由 tiles 推导的 WORLD.w）：4800。</summary>
            public const float Width = TileW * TilesX;

            /// <summary>世界高（= WORLD.h）：2700。</summary>
            public const float Height = TileH * TilesY;

            public static Vector2 Center { get { return new Vector2(Width * 0.5f, Height * 0.5f); } }
        }

        /// <summary>单屏视野跨度。旧做法是固定 1600×900 硬塞进画布，竖屏会把整个世界看光，所以改成「短边决定跨度」。</summary>
        public static class View
        {
            /// <summary>仅作语义参考：16:9 桌面下就是 1600×900。</summary>
            public const float W = 1600f;

            /// <summary>桌面（短边 &gt; PhoneBreakCss）时短边装 900，还原旧的 1600×900。</summary>
            public const float H = 900f;

            /// <summary>视口短边低于这个像素数，就按手机口径算视野。</summary>
            public const float PhoneBreakCss = 620f;

            /// <summary>手机上短边只装 640 世界单位（对着 1600×900 的 Chrome 窗口实测调出来的）。</summary>
            public const float PhoneShortSpan = 640f;

            /// <summary>基准短边：即 PhoneShortSpan 那次实测的视口宽。</summary>
            public const float PhoneAnchorCss = 390f;

            /// <summary>跨度下限：再远食物就成小点（窄到 232px 的极端分屏才会触底）。</summary>
            public const float PhoneSpanMin = 380f;

            /// <summary>跨度上限：再近蛇头就顶满屏幕（平板竖屏 768 宽时触顶）。</summary>
            public const float PhoneSpanMax = 780f;

            /// <summary>双人半屏补偿：每侧只有半个屏宽，1.5 倍复刻改造前的双人视野密度。</summary>
            public const float SplitSpanBoost = 1.5f;

            /// <summary>视野高度上限：世界高 2700，超过就看不到上下边界之外了。</summary>
            public const float MaxViewH = 1900f;
        }

        /// <summary>启动看门狗：每个阶段都必须有硬超时并给出结论，绝不让玩家面对静止画面。</summary>
        public static class Boot
        {
            /// <summary>第 1 段：请求摄像头权限（含权限弹窗与硬件预热）。</summary>
            public const float CameraTimeoutMs = 20000f;

            /// <summary>第 2 段：模型总时限（真正卡住时由下面 Stage 分级切断）。</summary>
            public const float ModelTimeoutMs = 70000f;

            /// <summary>各子步骤的硬超时，单位毫秒。</summary>
            public static class Stage
            {
                /// <summary>下载 / 解析识别库。</summary>
                public const float ImportMs = 20000f;

                /// <summary>编译 WASM / 运行时初始化。</summary>
                public const float FilesetMs = 30000f;

                /// <summary>GPU 初始化：超时就换 CPU，别死等。</summary>
                public const float CreateGpuMs = 25000f;

                /// <summary>CPU 初始化慢但通常能成，给足时间。</summary>
                public const float CreateCpuMs = 45000f;
            }
        }

        /// <summary>跟随镜头：只做平移，不旋转战场。</summary>
        public static class Camera
        {
            /// <summary>跟随平滑系数（越大越紧跟）。</summary>
            public const float Follow = 9f;

            /// <summary>沿蛇头朝向前瞻的距离，让视野更早看到前方。</summary>
            public const float Lookahead = 140f;

            public const float LookaheadMax = 240f;
        }

        /// <summary>蛇的尺寸与速度底座（玩家与 AI 共用）。</summary>
        public static class Snake
        {
            /// <summary>初始节数（含头）。</summary>
            public const int StartSegments = 16;

            /// <summary>相邻两节的间距。</summary>
            public const float SegDist = 18f;

            /// <summary>蛇身基准半径（起始长度的 1.00× 值），判定与视觉共用。</summary>
            public const float Radius = 22f;

            /// <summary>初始速度（世界像素/秒）。长度超过 StartSegments 后按 Slowdown 递减。</summary>
            public const float BaseSpeed = 300f;

            public const int GrowPerFood = 1;
            public const int GrowPerBigFood = 3;

            /// <summary>旧版固定吞并成长（关闭 KillReward 时回退到这个值）。</summary>
            public const int GrowPerKill = 5;

            /// <summary>撞墙判定的内缩量。</summary>
            public const float WallPad = 10f;

            /// <summary>
            /// 击杀收益：所有「让对手死亡」的情形统一记账，按输家长度折算成长。
            /// 吃食物是线性累积、吞并是跳跃式收益，于是「不击杀就追不上长度榜」。
            /// </summary>
            public static class KillReward
            {
                public static readonly bool Enabled = true;

                /// <summary>按输家节数折算：吃掉 60 节的蛇 ≈ +17 节。</summary>
                public const float Absorb = 0.28f;

                /// <summary>吞掉刚复活的小蛇也有保底收益。</summary>
                public const int MinGain = 8;

                /// <summary>封顶，避免一击长出一整条身体。</summary>
                public const int MaxGain = 42;

                /// <summary>吞并后的短暂无敌。</summary>
                public const float ImmunityMs = 500f;

                /// <summary>玩家吞并收益倍率：吃一条 60 节的蛇 ≈ +34 节，三次就能反超。</summary>
                public const float PlayerMul = 2.00f;

                /// <summary>AI 互吞折算倍率：给玩家留出可追赶的空间。</summary>
                public const float AiMul = 0.30f;
            }

            /// <summary>
            /// 越长越粗：半径从 StartSegments 的 1.00× 涨到 AtSegments 的 GirthMax，之后封顶。
            /// 头的半径 = 身体半径 × 1.12，所以头与身体一起变粗。
            /// 关键约束：这个半径同时参与碰撞判定（自撞 / 头撞头 / 撞身 / 吃食物 / 拾取道具）——
            /// 「看起来多粗、判定就有多粗」，不允许只画粗不判定。
            /// </summary>
            public static class Girth
            {
                public static readonly bool Enabled = true;

                /// <summary>滑块下限 = 不加粗（关掉该特性）。</summary>
                public const float Min = 1.00f;

                /// <summary>滑块上限：满额时半径 ×2，即直径 / 宽度 +100%。</summary>
                public const float Max = 2.00f;

                /// <summary>默认按满额（用户要求「最大情况 +100%」）。</summary>
                public const float Default = 2.00f;

                /// <summary>到 120 节达到最大加粗；起始 16 节为 1.00×。</summary>
                public const int AtSegments = 120;

                /// <summary>插值曲线：1 = 线性，&lt;1 更早变粗，&gt;1 更晚变粗。</summary>
                public const float Curve = 1.0f;
            }
        }

        /// <summary>
        /// 「越大越慢」：速度 = BaseSpeed × (1 - Strength × (1 - e^(-额外节数 / Scale)))。
        /// 指数趋近而非线性到顶：大蛇之间仍有细微差别，也不会突然卡住。
        /// </summary>
        public static class Slowdown
        {
            /// <summary>最大减速比例 0.20 = 极限降到初始速度的 80%（真机调参）。</summary>
            public const float Strength = 0.20f;

            /// <summary>0 = 完全关闭该特性（恒定速度）。</summary>
            public const float StrengthMin = 0f;

            public const float StrengthMax = 0.80f;

            /// <summary>额外长 60 节时约减速到 Strength 的 63%。</summary>
            public const float Scale = 60f;

            public const float ScaleMin = 15f;
            public const float ScaleMax = 180f;
        }

        /// <summary>转向：只在 Snake.Update 里以受限角速度追目标角。</summary>
        public static class Turn
        {
            /// <summary>基础转向角速度（弧度/秒），暴露给设置面板。</summary>
            public const float Rate = 8.5f;

            public const float RateMin = 2f;
            public const float RateMax = 18f;

            /// <summary>要掉头（角度差大）时的补偿，避免手感过于难受。</summary>
            public const float ReverseBoost = 1.35f;

            // 注意：死区 Deadzone 必须放在 Pose 段 —— PoseTracker 读的是 Pose 组；
            // 早期误放在 Turn 组导致 Deadzone 读不到、方向角永远不更新（蛇头锁死 0°）。
        }

        /// <summary>食物：数量、尺寸、刷新与吃判定。</summary>
        public static class Food
        {
            /// <summary>
            /// 全场维持的食物数量，是食物总产量的唯一旋钮（原 260，按用户要求降 25% → 195）。
            /// 想让局面更紧 / 更松就调这里，改完记得重跑一局看长度分布。
            /// </summary>
            public const int TargetCount = 195;

            public const float Radius = 24f;

            /// <summary>离世界边界的最小距离。</summary>
            public const float SpawnMargin = 90f;

            /// <summary>刷新时离蛇身的最小距离。</summary>
            public const float MinDistFromSnake = 70f;

            /// <summary>金果概率。</summary>
            public const float BigChance = 0.08f;

            /// <summary>吃判定：(蛇头半径 + 食物半径 × 该系数)。</summary>
            public const float EatPadding = 0.82f;

            /// <summary>
            /// 补充节奏：每 SpawnCooldownSec 秒最多补一批。以前每帧补满，被吃的下一帧就刷回来，
            /// 密度几乎是条直线，吃食没有「抢」的感觉；加冷却后缺口会存续一小会儿。
            /// </summary>
            public const float SpawnCooldownSec = 0.2f;

            /// <summary>一批最多补几个（避免一次性生成卡顿）。</summary>
            public const int SpawnPerFrame = 8;

            /// <summary>超过 TargetCount + 该值才开始清理多余食物。</summary>
            public const int TrimExtra = 70;

            /// <summary>一条蛇死亡时最多散落多少个食物。</summary>
            public const int ScatterMax = 64;
        }

        /// <summary>
        /// 道具：加速（速度倍率 5 秒）、磁铁（吸附近食物 10 秒）。
        /// 全场都能拾取（AI 也会抢）；AI 吃到加速会改变转弯半径、吃到磁铁会大幅增加吃食，
        /// 「自撞占 AI 死亡 30%」的基线是按 AiCanPickup = true 重新标定过的，改动要重跑 diag。
        /// </summary>
        public static class Powerups
        {
            public static readonly bool Enabled = true;

            /// <summary>true = 全场都能拾取（用户确认）。</summary>
            public static readonly bool AiCanPickup = true;

            /// <summary>全场维持多少个道具。</summary>
            public const int TargetCount = 7;

            /// <summary>被拾取后隔几秒补一个（真实时间，暂停不计时）。</summary>
            public const float SpawnSec = 5f;

            /// <summary>道具图标半径。</summary>
            public const float Radius = 26f;

            /// <summary>拾取判定 = 蛇头半径 + 该值。</summary>
            public const float PickupRadius = 30f;

            /// <summary>离世界边界的最小距离。</summary>
            public const float SpawnMargin = 180f;

            /// <summary>刷新时离所有蛇头的最小距离。</summary>
            public const float MinDistFromSnake = 160f;

            public static class Boost
            {
                /// <summary>持续时间（秒，真实流逝；暂停时冻结）。</summary>
                public const float DurationSec = 5f;

                /// <summary>速度倍率：只做最后一乘，不改「越大越慢」曲线本身。</summary>
                public const float SpeedMul = 1.65f;

                public const string Color = "#FFD93D";
                public const string Label = "加速";
            }

            public static class Magnet
            {
                public const float DurationSec = 10f;

                /// <summary>吸附半径（世界像素）。</summary>
                public const float Radius = 300f;

                /// <summary>吸附速度（像素/秒），越靠近蛇头越快。</summary>
                public const float PullSpeed = 620f;

                public const string Color = "#5BC8FF";
                public const string Label = "磁铁";
            }
        }

        /// <summary>单局规则：2 分钟一局，时间到按「结束瞬间的长度」排名，不采用积分制。</summary>
        public static class Round
        {
            /// <summary>"timed" = 限时排位 | "endless" = 无尽练习（不结算）。</summary>
            public const string Mode = "timed";

            public const float DurationSec = 120f;

            /// <summary>最后 10 秒的提示阈值（每局只提示一次）。</summary>
            public const float LastCallSec = 10f;

            /// <summary>历史最长长度（本地保存）的键。</summary>
            public const string BestLengthKey = "poseSnakeBestLength";

            /// <summary>
            /// 场上总人数固定 8：1 人 = 1 真人 + 7 AI，2 人 = 2 真人 + 6 AI。
            /// 结算永远 8 列，双人模式不会因为多一个真人就把 AI 挤掉两条。
            /// </summary>
            public const int TotalPlayers = 8;

            /// <summary>
            /// 双人分屏时两条真人蛇的配色：玩家 1 绿→青→蓝，玩家 2 品红→橙，
            /// 与 AI 的蓝紫／紫红弧段拉开距离，分屏时一眼分得清。
            /// </summary>
            public static readonly PlayerColorSpec[] PlayerColors =
            {
                new PlayerColorSpec(
                    "#B6FF57", "#B6FF57",
                    new[] { "#B6FF57", "#5BEFA0", "#2FD6C8", "#1FA8D8" }),
                new PlayerColorSpec(
                    "#FF7AD9", "#FF9BE4",
                    new[] { "#FFC2F0", "#FF7AD9", "#FF5CA8", "#FF8A4D" })
            };

            public static readonly string[] PlayerNames = { "你", "玩家 2" };
        }

        /// <summary>一位真人的配色：主色 / 头部底色 / 身体四段渐变（AI 不填，按主色自动派生明暗）。</summary>
        public sealed class PlayerColorSpec
        {
            public readonly string Color;
            public readonly string Head;
            public readonly string[] Grad;

            public PlayerColorSpec(string color, string head, string[] grad)
            {
                Color = color;
                Head = head;
                Grad = grad;
            }
        }

        /// <summary>真人玩家的复活、无敌与静止保护。</summary>
        public static class Player
        {
            /// <summary>死亡后复活倒计时（真实秒）。</summary>
            public const float RespawnDelay = 3f;

            /// <summary>复活后的无敌时间（可长于静止期，期间能移动但撞不死）。</summary>
            public const float Immunity = 1.4f;

            /// <summary>
            /// 复活 / 开局静止保护期（秒）：原地不动且无敌，只接收方向输入，
            /// 结束后按玩家此刻给的方向起步，避免复活瞬间朝出生点随机朝向乱冲。
            /// 与 Immunity 独立：静止期永远无敌，Immunity 结束后仍可正常移动一段无敌时间。
            /// </summary>
            public const float RespawnFreeze = 0.5f;

            /// <summary>0 = 关闭静止期，复活后立刻运动（旧行为）。</summary>
            public const float RespawnFreezeMin = 0f;

            public const float RespawnFreezeMax = 1.5f;
        }

        /// <summary>碰撞规则（贪吃蛇大作战口径）。</summary>
        public static class Collide
        {
            /// <summary>头撞头的判定半径 = 双方半径平均值 × 该值。</summary>
            public const float HeadRadius = 2.05f;

            /// <summary>双方"朝对方冲"的余弦都 ≥ 该值 → 判为正面相撞（cos(57°) ≈ 0.55）。</summary>
            public const float HeadOnCos = 0.55f;

            /// <summary>正面相撞且长度相等时双双死亡；改成 false 则视为擦身而过，两边都活。</summary>
            public static readonly bool EvenLengthBothDie = true;
        }

        /// <summary>
        /// 体感识别与「距离 → 速度」映射。方向唯一输入量 = 手腕相对圆心的角度；
        /// 速度 = 手腕离圆心距离（按躯干长度归一化）线性映射到 [Min, Max] 倍率。
        /// </summary>
        public static class Pose
        {
            /// <summary>
            /// 圆心高度：沿「脖子（0）→ 腰（1）」连线插值。0.35 = 胸口（默认），0.5 = 躯干正中（旧版四点平均）。
            /// 圆心上移后手腕角度、死区、归一化距离都会一起变化，这是刻意的：手臂绕胸口转动更"跟手"。
            /// </summary>
            public const float CenterT = 0.35f;

            public const float CenterTMin = 0f;
            public const float CenterTMax = 1f;

            /// <summary>
            /// 圆心横向：自动放在「右手左右伸展极限的中点」。
            /// 人体骨骼左右不对称（右臂向同侧外展能伸到接近满臂长，跨身体方向只剩一半多），
            /// 圆心固定在中线会让两侧的"距离 → 速度"不对称；偏移后两侧才等距。
            /// 偏移单位与躯干长度同量纲，所以离镜头远近不影响。
            /// </summary>
            public static class CenterX
            {
                /// <summary>关掉则退回"圆心固定在躯干中线"。</summary>
                public static readonly bool Auto = true;

                /// <summary>自动偏移上限（0.40 ≈ 躯干长度的 40%），防止误检把圆心拽飞。</summary>
                public const float MaxShift = 0.40f;

                /// <summary>低通跟随系数（每帧），越小越稳、越大越快追上。</summary>
                public const float Learn = 0.06f;

                /// <summary>极值每帧朝 0 回缩的量，玩家久不做某侧动作时旧极限会淡出。</summary>
                public const float Decay = 0.0004f;

                /// <summary>至少 45 帧有效样本后才采用自动偏移（约 1.5 秒）。</summary>
                public const int MinSamples = 45;

                /// <summary>左右极值跨度不足 0.5 个躯干长度就认为没真伸开，先不学。</summary>
                public const float MinSpan = 0.50f;

                /// <summary>页面滑块的手动微调，叠加在自动值上（0 = 完全自动）。</summary>
                public const float Manual = 0f;

                public const float ManualMin = -0.30f;
                public const float ManualMax = 0.30f;
            }

            /// <summary>
            /// 距离 → 速度。防抖三重保护：时间常数低通（Smooth 秒，与帧率无关）+
            /// 变化率限制（Slew 倍率/秒，压住换手 / 髋点降级导致的跳变）+ 死区内 / 丢帧保持上一帧目标。
            /// 2026-11-10 按真机调参固化：上限 1.80×（顶到滑块上限）、满速距离 0.75（更容易跑满）。
            /// </summary>
            public static class Speed
            {
                /// <summary>手收回时的速度倍率下限。</summary>
                public const float Min = 0.65f;

                /// <summary>手伸远时的速度倍率上限。</summary>
                public const float Max = 1.80f;

                /// <summary>归一化距离下界：小于它按 Min 算。</summary>
                public const float Near = 0.30f;

                /// <summary>归一化距离上界：大于它按 Max 算（原版 config.js:500 就是 0.75，勿擅改）。</summary>
                public const float Far = 0.75f;

                /// <summary>低通时间常数（秒），原 0.18 把短促伸手抹平了。</summary>
                public const float Smooth = 0.09f;

                /// <summary>每秒允许的最大倍率变化。</summary>
                public const float Slew = 3.00f;

                // ---- 页面滑块范围（设置面板据此夹值）----
                public const float MinLimit = 0.40f;
                public const float MinCeil = 1.00f;
                public const float MaxFloor = 1.00f;
                public const float MaxLimit = 1.80f;
                public const float NearMin = 0.10f;
                public const float NearMax = 0.80f;
                public const float FarMin = 0.40f;
                public const float FarMax = 2.00f;
                public const float SmoothMax = 0.60f;
            }

            /// <summary>丢失姿态后沿用旧方向的时长（原 420ms 太短，断帧就一顿一顿直行）。</summary>
            public const float LostTimeoutMs = 1000f;

            /// <summary>手腕高于圆心多少（归一化）算"举手"。原 0.62 连双臂平举都够不到。</summary>
            public const float RaiseToStart = 0.35f;

            /// <summary>
            /// 准备阶段绑定骨骼后，绑定的人连续这么久（毫秒）没出现在骨架帧里，才判定"丢骨骼"并重新绑定。
            /// 依据：真机 pose.js 时代的 LostTimeoutMs=1000ms 是"方向保持"窗口，绑定重建要比它略快一点，
            /// 否则玩家走了近 1 秒还挂在旧 id 上；800~1000ms 之间取中值，实测断帧（一帧丢 / 短暂遮挡）不会误判。
            /// </summary>
            public const float BindLossMs = 900f;

            /// <summary>
            /// 同一个候选连续胜出多少帧才真正写进绑定（防单帧鬼影）。
            /// 3 帧 @60fps ≈ 50ms，对玩家无感；真机 30fps 时 ≈ 100ms，仍在"站定即可"范围内。
            /// </summary>
            public const int BindConfirmFrames = 3;

            /// <summary>举手保持多久算准备完成（用户确认：1 秒，左右手均可）。</summary>
            public const float RaiseHoldSec = 1.0f;

            /// <summary>旧版"检测到人持续这么久就自动开局"，现已不参与开局判定。</summary>
            public const float AutoStartSec = 1.0f;

            /// <summary>人在画面里却一直举不了手时的兜底：等这么久也放行。</summary>
            public const float RaiseWaitMaxSec = 8f;

            /// <summary>摄像头就绪后即使一个人都没识别到，最多等这么久也强制开局（绝不让玩家卡在准备画面）。</summary>
            public const float ForceStartSec = 2.5f;

            public const int CamWidth = 960;
            public const int CamHeight = 720;

            // ---- 识别鲁棒性 ----
            /// <summary>模型检出 / 存在 / 跟踪置信度（0.5 → 0.3，弱光远距更容易出人）。</summary>
            public const float MinConfidence = 0.30f;

            /// <summary>肩 / 肘 / 腕关键点的最低可见性。</summary>
            public const float MinVisibility = 0.25f;

            /// <summary>髋部低于此值就降级为「双肩中心」模式，不再让整帧失效。</summary>
            public const float HipVisibility = 0.35f;

            /// <summary>
            /// 双肩归一化跨度的下限。低于它说明骨架已退化（人贴画面边缘 / 侧身时
            /// SDK 会把左右肩塌成一个点，真机见过 0.014），这一帧按"没有姿态"处理：
            /// 保持上一次朝向，不用噪声驱动蛇。
            /// </summary>
            public const float MinShoulderSpan = 0.04f;

            /// <summary>'auto' 按镜像后双肩位置自动选 | 'right' | 'left'。</summary>
            public const string Hand = "right";   // 产品口径：固定右手，玩家可在设置里改左手；不做自动切换

            /// <summary>视频时间长时间不变时，强制再推理一次的间隔。</summary>
            public const float InferStaleMs = 120f;

            /// <summary>手腕离圆心太近时角度不可靠，沿用上一帧角度。</summary>
            public const float Deadzone = 0.05f;
        }

        /// <summary>体感输入日志：默认开启，开局即录，随时导出用于事后分析。</summary>
        public static class PoseLog
        {
            public static readonly bool Enabled = true;

            /// <summary>常规采样 20Hz；状态跳变会强制补记一条。</summary>
            public const float SampleMs = 50f;

            public const int MaxRecords = 30000;
        }

        /// <summary>
        /// 屏幕反馈能级：只有玩家自己的事才触发震屏 / 闪白 / 推镜 / 顿帧（AI 之间只有粒子与飘字）。
        /// 同类反馈取最大值而不是叠加 —— 连续吃到两个食物不该震成两倍。
        /// </summary>
        public static class Fx
        {
            /// <summary>粒子上限：8 条蛇同时炸开 + 大量进食时会暴增，超限丢弃最老的粒子。</summary>
            public const int MaxParticles = 1600;

            /// <summary>
            /// 头部可读性削峰：只削「玩家自己吃普通食物」这一条最高频路径。
            /// 金果 / 击杀 / 死亡的大爆开不受影响，保留原来的"炸开感"。
            /// </summary>
            public static class HeadClarity
            {
                public static readonly bool Enabled = true;

                /// <summary>不再画实心白黄爆炸星（覆盖蛇头最重的一层）。</summary>
                public static readonly bool SkipStar = true;

                /// <summary>彩色碎片数量倍率（34 → 19）。</summary>
                public const float ParticleMul = 0.55f;

                /// <summary>高速火花数量倍率（26 → 13）。</summary>
                public const float SparkMul = 0.50f;

                /// <summary>冲击波半径倍率（保留扩散感，但收在蛇头附近）。</summary>
                public const float WaveMul = 0.62f;
            }

            /// <summary>单个能级的反馈强度。</summary>
            public sealed class ImpactProfile
            {
                public readonly float Shake;
                public readonly float Flash;
                public readonly float Zoom;
                public readonly float HitStop;

                public ImpactProfile(float shake, float flash, float zoom, float hitStop)
                {
                    Shake = shake;
                    Flash = flash;
                    Zoom = zoom;
                    HitStop = hitStop;
                }
            }

            /// <summary>四档冲击强度，键与 FxLevel 一一对应（FxLevel.Food → Impact.Food）。</summary>
            public static class Impact
            {
                /// <summary>吃普通食物：轻微，只给一点"咬到"的手感。</summary>
                public static readonly ImpactProfile Food = new ImpactProfile(5f, 0.09f, 0.010f, 0f);

                /// <summary>吃金果：中等。</summary>
                public static readonly ImpactProfile BigFood = new ImpactProfile(11f, 0.22f, 0.026f, 0.05f);

                /// <summary>吃掉别人：最大档（炸开感最强）。</summary>
                public static readonly ImpactProfile Kill = new ImpactProfile(30f, 0.48f, 0.070f, 0.14f);

                /// <summary>自己被吃掉 / 撞死：最大档，略强于击杀。</summary>
                public static readonly ImpactProfile Death = new ImpactProfile(34f, 0.55f, 0.080f, 0.16f);
            }
        }

        /// <summary>
        /// 调色板：来源是 game.js 顶部常量（不是 config.js），集中在这里供世界层与表现层共用，
        /// 避免两个模块各硬编码一份颜色。
        /// </summary>
        public static class Palette
        {
            /// <summary>AI 8 色：玩家渐变占掉绿→青→蓝（约 70°~205°），AI 全落在剩下的弧上，色相间隔约 26°。</summary>
            public static readonly string[] AiColors =
            {
                "#5C8AFF", // 215° 蓝
                "#7F5CFF", // 241° 蓝紫
                "#A55CFF", // 267° 紫
                "#D05CFF", // 293° 紫红
                "#FF5CD0", // 319° 品红
                "#FF5C8A", // 345° 玫红
                "#FF6B5C", // 11°  朱红
                "#FF9E5C"  // 37°  橙
            };

            /// <summary>普通食物 6 色随机。</summary>
            public static readonly string[] FoodColors =
            {
                "#FF4D9D", "#FFD93D", "#5BC8FF", "#9D6BFF", "#4DEFA8", "#FF8A4D"
            };

            /// <summary>食物 5 种表情：happy / wink / wide / tongue / sleepy。</summary>
            public static readonly string[] FoodFaces = { "happy", "wink", "wide", "tongue", "sleepy" };

            /// <summary>金果固定色（比普通食物更亮，是场上唯一"值得抢"的目标）。</summary>
            public const string BigFoodColor = "#FFC53D";

            /// <summary>金果半径倍率（半径 ×1.22）。</summary>
            public const float BigFoodRadiusMul = 1.22f;
        }

        /// <summary>头的半径 = 身体半径 × 该值（头与身体一起变粗，不单独配一套参数）。</summary>
        public const float HeadRadiusMul = 1.12f;

        // ------------------------------------------------------------------
        // 派生量：唯一真相源，禁止各模块自己再算一遍
        // ------------------------------------------------------------------

        /// <summary>蛇头半径（判定与绘制共用）：身体半径 × 1.12。</summary>
        public static float SnakeHeadRadius(int segments)
        {
            return SnakeRadius(segments) * HeadRadiusMul;
        }

        /// <summary>
        /// 蛇的半径（视觉 + 判定共用的唯一真相源）。
        /// ------------------------------------------------------------
        /// 长度从 StartSegments 涨到 Girth.AtSegments 的过程中，半径从 1.00× 涨到 Tuning.GirthMax
        /// （默认 2.00×，即粗细 +100%），到顶后不再变粗。
        /// 为什么判定也用这个：只把画面画粗、判定仍按固定半径，大蛇会看起来贴着对方却毫发无损，
        /// 玩家会认为"打不中"是 bug。统一口径的代价是大蛇更容易被撞 —— 与「越大越笨重」的手感一致。
        /// 曲线只作用在"加粗的增量"上：mul = 1 + (mulTop - 1) × t^curve。
        /// </summary>
        /// <param name="segments">该蛇当前节数（含头）。</param>
        public static float SnakeRadius(int segments)
        {
            return SnakeRadius(segments, TuningStore.Current.GirthMax);
        }

        /// <summary>同 SnakeRadius(int)，但显式指定加粗上限（供离线统计 / 单元测试用，避免依赖全局 Tuning）。</summary>
        public static float SnakeRadius(int segments, float girthMax)
        {
            float r0 = Snake.Radius;
            // Girth.Enabled = false 时"越长越粗"整个关掉，所有蛇回到基准半径。
            if (Snake.Girth.Enabled)
            {
                float len = segments;
                // 上限夹在 [Min, Max]：滑块之外（旧存档 / 代码里直接写）也不会画出离谱的粗细
                float top = (float.IsNaN(girthMax) || float.IsInfinity(girthMax)) ? Snake.Girth.Max : girthMax;
                float mulTop = Mathf.Min(Snake.Girth.Max, Mathf.Max(Snake.Girth.Min, top));

                int start = Snake.StartSegments;
                float span = Mathf.Max(1f, Snake.Girth.AtSegments - start);
                float t = Mathf.Min(1f, Mathf.Max(0f, (len - start) / span));
                float mul = 1f + (mulTop - 1f) * Mathf.Pow(t, Snake.Girth.Curve > 0f ? Snake.Girth.Curve : 1f);
                return r0 * mul;
            }
            return r0;
        }
    }
}
