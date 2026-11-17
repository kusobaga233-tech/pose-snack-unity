namespace PoseSnake.Config
{
    /// <summary>
    /// config.js 里 CONFIG.ai 的忠实翻译（拆到独立 partial 文件，便于 AI 模块单独阅读）。
    /// 玩法职责：AI 的能力、性格、难度与压迫档的数值出处；行为实现见 Assets/Scripts/Ai。
    /// </summary>
    public static partial class GameConfig
    {
        /// <summary>
        /// AI 对手：数量、个体差异、难度派生维度、压迫模式、五种性格与蛇头造型池。
        /// 所有 AI 与玩家受同一套物理约束 —— AI 只输出"想往哪走"，转向限速仍在蛇实体里。
        /// </summary>
        public static class Ai
        {
            /// <summary>AI 对手数量（玩家 + 7 AI = 单局 8 位玩家）。</summary>
            public const int Count = 7;

            /// <summary>死亡后几秒重生（真实秒）。</summary>
            public const float RespawnDelay = 3f;

            /// <summary>转向能力倍率下限（越低越笨）。</summary>
            public const float SkillMin = 0.62f;

            public const float SkillMax = 0.96f;

            /// <summary>速度随机浮动，避免所有 AI 完全同步。</summary>
            public const float SpeedJitter = 0.1f;

            /// <summary>附近没有食物时随机游走的范围。</summary>
            public const float WanderRadius = 900f;

            /// <summary>侦测危险的半径。</summary>
            public const float AvoidRadius = 230f;

            /// <summary>向前探路的距离。</summary>
            public const float ProbeDist = 190f;

            /// <summary>比对手长这么多倍才主动冲撞（低难度基准值）。</summary>
            public const float AttackRatio = 1.45f;

            /// <summary>
            /// 压迫模式总闸。pressure = clamp((level - Start) / (1 - Start), 0, 1) × clamp(aiPressure, Min, Max)。
            /// level ≤ 0.5 → pressure = 0 ⇒ 与旧版逐位一致（30% 自撞率基线、全套回归保持）；
            /// level = 0.85（默认）→ pressure = 0.70 ⇒ 攻击性与生存能力大幅增强。
            /// 旧模型有个反直觉缺陷：自体避让强度 guard = 1 - level，难度拉满反而等于"完全不保护自己、
            /// 疯狂自撞"（实测每局 7 只 AI 死 26 次），所以新机制统一挂到 pressure 上。
            /// </summary>
            public static class Pressure
            {
                /// <summary>低于 / 等于该难度时新机制完全不生效。</summary>
                public const float Start = 0.5f;

                /// <summary>新滑块默认值（Tuning.AiPressure）。</summary>
                public const float Default = 1.0f;

                public const float Min = 0f;
                public const float Max = 1f;
            }

            /// <summary>攻击性：满压迫时追加的能力（围猎 / 拦截 / 对玩家仇恨）。</summary>
            public static class Hunt
            {
                public static readonly bool Enabled = true;

                /// <summary>满压迫时的进攻长度门槛（只要不比对方短就敢冲）。</summary>
                public const float Ratio = 1.02f;

                /// <summary>满压迫时额外追击距离（世界像素）。</summary>
                public const float RangeAdd = 260f;

                /// <summary>满压迫时额外冲撞向量权重。</summary>
                public const float AggressionAdd = 0.85f;

                /// <summary>预判对手前进的时间（秒）：绕到它前面而不是追尾巴。</summary>
                public const float LeadSec = 0.55f;

                /// <summary>预判距离上限。</summary>
                public const float LeadMax = 280f;

                /// <summary>拦截点沿对手航线法线的侧偏比例（横身封路）；左右由蛇 id 奇偶决定。</summary>
                public const float CutIn = 0.40f;

                /// <summary>对玩家的额外仇恨倍率（压迫感主要来源）。</summary>
                public const float PlayerFocus = 1.45f;
            }

            /// <summary>生存能力：满压迫时追加的能力（更早看到墙与别人的身体）。</summary>
            public static class Survival
            {
                public static readonly bool Enabled = true;

                /// <summary>额外探路距离，更早看到墙。</summary>
                public const float WallProbeAdd = 110f;

                /// <summary>墙推力倍率增量。</summary>
                public const float WallPushAdd = 0.85f;

                /// <summary>危险感知半径倍率增量。</summary>
                public const float SenseAdd = 0.30f;
            }

            /// <summary>
            /// 领跑压制：把「夺冠必须击杀」做成结构性门槛。
            /// 只作用于 AI、只在压迫档生效：比玩家长（按差距梯度）的 AI 每吃一个食物额外积累一点长度
            /// （走小数累积，视觉上只是偶尔多长一节），于是「纯吃食物」永远只能跟在领跑 AI 后面一点点，
            /// 而吞并是一次性跳跃收益，是玩家唯一能跨过差距的手段。玩家侧吃食物规则一字未改。
            /// </summary>
            public static class Leader
            {
                public static readonly bool Enabled = true;

                /// <summary>每个食物最多额外积累的节数（再乘压迫强度与差距梯度）。</summary>
                public const float MaxBonus = 0.30f;

                /// <summary>AI 比玩家长多少节时加成到满。</summary>
                public const float EdgeScale = 60f;
            }

            /// <summary>
            /// 压迫档下 AI 吃豆的成长系数（玩家恒为 1，手感一字未改）。
            /// 守成机制让 AI 少死很多，若吃豆收益还和玩家一样，冠军会滚到 200+ 节；
            /// 这里让 AI 的成长更多来自「围猎 / 吞并」而非豆子，差距控制在几次击杀能跨越的范围内。
            /// </summary>
            public const float FoodMul = 0.60f;

            /// <summary>
            /// 难度系数：一个主系数派生 5 个维度（转向能力 / 反应间隔 / 感知与避让 / 进攻欲望 / 觅食精度），
            /// 拖动后下一帧生效，无需重开。level ≤ 0.5 时压迫机制关闭，可随时退回旧版做 A/B 对照。
            /// </summary>
            public static class Difficulty
            {
                /// <summary>主难度系数（0.5 上调到 0.85：需要击杀才能夺冠）。</summary>
                public const float Level = 0.85f;

                public const float LevelMin = 0f;
                public const float LevelMax = 1f;

                /// <summary>失误频率系数（0.5 → 0.20 → 0.10：强 AI 不该频繁走神）。</summary>
                public const float MistakeRate = 0.10f;

                public const float MistakeMin = 0f;
                public const float MistakeMax = 1f;

                /// <summary>难度 0 时转向能力倍率（相对原本的个体 skill）。</summary>
                public const float TurnFloor = 0.34f;

                /// <summary>难度 0 时感知半径 / 避让力度倍率。</summary>
                public const float SenseFloor = 0.38f;

                /// <summary>难度 0 时两次决策之间的间隔（秒），难度 1 = 每帧决策。</summary>
                public const float ReactionMaxSec = 0.50f;

                /// <summary>难度 0 时瞄准方向的低频抖动幅度（弧度）。</summary>
                public const float AimNoiseMax = 0.55f;

                /// <summary>难度 0 时主动进攻的长度门槛加值（越大越不敢冲）。</summary>
                public const float AttackBonus = 2.2f;

                /// <summary>难度 0 时「挑错食物」的概率基准（再乘风格 SloppyMul）。</summary>
                public const float SloppyFoodMax = 0.55f;

                /// <summary>难度 0 时额外延长锁定同一个食物的时间（食物被抢走也不及时改道）。</summary>
                public const float RetargetMaxSec = 1.1f;

                /// <summary>失误频率 = 该值 × MistakeRate（次/秒/只）。</summary>
                public const float LapsePerSec = 0.40f;

                /// <summary>单次走神时长。</summary>
                public const float LapseMinSec = 0.25f;

                public const float LapseMaxSec = 0.85f;

                /// <summary>走神时方向打偏的最大角度（弧度，约 54°）。</summary>
                public const float LapseTurnMax = 0.95f;
            }

            /// <summary>
            /// 自体避让：把「自撞占 AI 死亡比例」标定到约 30%。
            /// 旧版危险点循环里直接跳过自己的身体，AI 完全无视自身；绕小圈时头会追上第 9 节以后而暴毙。
            /// 这里沿目标方向做一次短前瞻：近处有自己的身体就改选一条不撞的航线，不是禁止自撞 ——
            /// 两侧都堵死、转向来不及、走神期间不避让，所以偶尔照样会咬到自己。
            /// 下面 3 个数值是标定值（目标「自撞死亡 / AI 全部死亡 ≈ 30%」，20 种子 × 60 秒/局）：
            /// 96/44/1.20 → 74.5%；130/55/1.45 → 56.3%；145/58/1.55 → 49.0%；155/62/1.70 → 36.8%；
            /// 162/66/1.77 → 31.0% ← 采用；165/68/1.80 → 27.6%；175/70/1.85 → 20.5%。
            /// 已验证副作用：AI 总死亡约减半、平均长度上升、吃食约 -20%、撞墙略增。
            /// </summary>
            public static class SelfAvoid
            {
                public static readonly bool Enabled = true;

                /// <summary>沿目标方向看多远（世界像素）。</summary>
                public const float LookAhead = 162f;

                /// <summary>
                /// 侧向多近算危险：危险半径 = 身体半径 × DangerMul（另有下限 DangerRMin）。
                /// 固定值怎么都不对：给细蛇 52px 太远（为碰不到的部位急转），给粗蛇 52px 又只有 8px 余量。
                /// </summary>
                public const float DangerMul = 1.25f;

                /// <summary>危险半径下限（世界像素）。</summary>
                public const float DangerRMin = 34f;

                /// <summary>8 节（144px）。比碰撞跳过（12 节）更早一点，绕圈收窄时才有预警。</summary>
                public const int Skip = 8;

                /// <summary>身体节点采样步长。</summary>
                public const int Step = 2;

                /// <summary>
                /// 避让转向幅度（弧度）。原来 1.77 = 101°，单次改写太猛，是「突然拐弯」的主因；
                /// 降到 1.15（66°）后仍是果断避让，但不会把航线直接掰到反方向。
                /// </summary>
                public const float EscapeTurn = 1.15f;
            }

            /// <summary>
            /// 觅食视野：只追前方 ±FoodFov 的食物。身后的食物要掉头，而掉头就是「莫名绕圈自杀」的主因
            /// （长蛇转弯半径差不多等于身体长度的一小段，转着转着就咬到自己）。
            /// </summary>
            public const float FoodFov = 1.92f;

            /// <summary>
            /// 防绕圈：现场问题是 AI 会绕着一个够不着的食物越绕越小，最后咬到自己。
            /// 用「位移 / 累计转角」做检测，命中后强制放弃目标直线脱离。
            /// 只看位移不行：长蛇转弯半径被限制到 ~90px，绕大半圈时位移仍有一百多像素；
            /// 换成位移/路程比之后，直行≈1、90° 转弯≈0.9、掉头≈0.64、绕圈迅速掉到 0.3 以下。
            /// </summary>
            public static class AntiLoop
            {
                public static readonly bool Enabled = true;

                /// <summary>观察窗口。</summary>
                public const float WindowSec = 2.0f;

                /// <summary>窗口内累计转角超过该值（度）才算疑似绕圈。</summary>
                public const float TurnDeg = 180f;

                /// <summary>净位移 / 走过的路程低于该值才算疑似绕圈。</summary>
                public const float PathRatio = 0.75f;

                /// <summary>脱离时长：这段时间近似直行，不再追那个食物。</summary>
                public const float EscapeSec = 1.2f;

                /// <summary>脱离时的固定小偏角（弧度，约 10°），只为把圈撑开。</summary>
                public const float EscapeTurn = 0.18f;

                /// <summary>放弃的食物进黑名单多少秒（期间不再被选中）。</summary>
                public const float BlacklistSec = 2.6f;
            }

            /// <summary>
            /// AI 自撞判定宽容度（只作用于 AI，玩家判定不变）。
            /// AI 绕小圈时蛇头常只是「擦」到自己的身体节：略微缩小判定半径、从更靠后的节开始扫，
            /// 让擦边不死、真正缠进去才死。不改 AI 决策 / 速度 / 觅食，所以没有撞墙变多、吃食变少这类副作用。
            /// 两项与玩家一致（9 / 0.62）时等于关闭该宽容。
            /// </summary>
            public static class SelfHit
            {
                /// <summary>跳过前 12 节。</summary>
                public const int Skip = 12;

                /// <summary>AI 自撞判定半径 = 当前半径 × 0.45（9.9px）。</summary>
                public const float RadiusMul = 0.45f;
            }

            /// <summary>
            /// 随机游戏风格：每局开局重新洗牌分配，7 只 AI 尽量覆盖多种风格；只改「意图」，
            /// 不改物理上限（转向角速度、碰撞判定、速度曲线都照旧）。全部是乘数，steady 全为 1 作对照。
            /// </summary>
            public static class Styles
            {
                public static readonly bool Enabled = true;

                /// <summary>风格池（洗牌后按顺序发给 AI；7 只 AI、5 种风格 ⇒ 必然全覆盖，其中 2 种各出现两次）。</summary>
                public static readonly AiStyle[] Pool =
                {
                    // 冒险：敢贴身、冲得凶、看得近，也最容易走神
                    new AiStyle("bold", "冒险", 0.55f, 1.60f, 0.62f, 0.90f, 0.85f, 1.35f, 0.55f, 1.00f, 0.60f),
                    // 畏强：遇到比自己长 15% 以上的蛇躲得更远，几乎不主动冲撞
                    new AiStyle("timid", "畏强", 1.90f, 0.35f, 1.50f, 1.25f, 1.00f, 0.80f, 0.55f, 1.00f, 2.20f),
                    // 贪吃：几乎不挑错食物，更偏爱金果，冲撞意愿最低
                    new AiStyle("greedy", "贪吃", 1.60f, 0.40f, 0.90f, 1.00f, 0.25f, 0.80f, 0.95f, 0.55f, 1.00f),
                    // 好斗：冲撞权重最高、进攻门槛最低，愿意为了拦截偏离食物
                    new AiStyle("hunter", "好斗", 0.75f, 1.90f, 0.85f, 1.10f, 1.00f, 1.00f, 0.40f, 1.00f, 0.80f),
                    // 稳健：全 1，对照基准
                    new AiStyle("steady", "稳健", 1.00f, 1.00f, 1.00f, 1.00f, 1.00f, 1.00f, 0.55f, 1.00f, 1.00f)
                };
            }

            /// <summary>
            /// NPC 蛇头造型池：每局洗牌抽 7 款发给 7 只 AI，一局之内不重复；
            /// 池子比 AI 多 2 个，所以每局都有 2 款缺席，换局才出现新组合。
            /// 玩家蛇头不参与分配，始终是原版。造型绘制见表现层；与性格是两套独立洗牌。
            /// </summary>
            public static class HeadStyle
            {
                public static readonly bool Enabled = true;

                public static readonly string[] Pool =
                {
                    "googly",    // 斗鸡眼
                    "bucktooth", // 大板牙
                    "moustache", // 小胡子
                    "shocked",   // 震惊
                    "glitch",    // 故障
                    "lowpoly",   // 几何
                    "pixel",     // 像素
                    "neon",      // 霓虹
                    "block"      // 方头
                };
            }
        }

        /// <summary>
        /// 一种 AI 性格：只改意图的乘数，不改物理上限。
        /// 字段与 config.js 的 styles.pool 项一一对应。
        /// </summary>
        public sealed class AiStyle
        {
            /// <summary>内部键（"bold" 等），体感日志 / 结算标签用。</summary>
            public readonly string Key;

            /// <summary>中文标签（"冒险" 等），HUD 与结算显示用。</summary>
            public readonly string Label;

            /// <summary>主动进攻的长度门槛倍率（越小越敢冲）。</summary>
            public readonly float AttackMul;

            /// <summary>冲撞向量权重倍率。</summary>
            public readonly float AggressionMul;

            /// <summary>对别人身体 / 墙的避让斥力倍率。</summary>
            public readonly float AvoidMul;

            /// <summary>感知半径 / 探针长度倍率。</summary>
            public readonly float SenseMul;

            /// <summary>挑错食物概率倍率（贪吃型最低，几乎只盯最近的食物）。</summary>
            public readonly float SloppyMul;

            /// <summary>走神失误频率倍率（冒险型更容易失误）。</summary>
            public readonly float LapseMul;

            /// <summary>合成方向时「追食物」的权重。</summary>
            public readonly float FoodWeight;

            /// <summary>金果的距离权重（&lt;1 = 更偏爱金果）。</summary>
            public readonly float BigFoodBias;

            /// <summary>遇到「比自己长的蛇」时额外避让倍率（畏强型最高）。</summary>
            public readonly float FleeMul;

            public AiStyle(
                string key, string label,
                float attackMul, float aggressionMul, float avoidMul, float senseMul,
                float sloppyMul, float lapseMul, float foodWeight, float bigFoodBias, float fleeMul)
            {
                Key = key;
                Label = label;
                AttackMul = attackMul;
                AggressionMul = aggressionMul;
                AvoidMul = avoidMul;
                SenseMul = senseMul;
                SloppyMul = sloppyMul;
                LapseMul = lapseMul;
                FoodWeight = foodWeight;
                BigFoodBias = bigFoodBias;
                FleeMul = fleeMul;
            }
        }
    }
}
