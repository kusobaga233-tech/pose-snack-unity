namespace PoseSnake.Core
{
    /// <summary>
    /// game.js 里「硬编码、没进 config.js」的世界层内部数值（每条都标注出处行号）。
    /// 玩法职责：把出生点 / 复活距离 / 重生无敌 / 危险点步长这些散落在原型里的魔法数字集中成一处，
    /// 让 GameWorld 与 SpawnPlanner 里一个业务数值都不写字面量；config.js 里已有的值一律从 GameConfig 读。
    /// 与 Ai/AiConstants.cs 同一手法（ai.js 的私有常量集中在那个文件，本文件只负责 game.js）。
    /// </summary>
    public static class WorldConstants
    {
        // ------------------------------------------------------------------
        // 人数
        // ------------------------------------------------------------------

        /// <summary>最少真人数量（game.js 第 111 行 clamp(playerCount, 1, 2)）。</summary>
        public const int MinPlayers = 1;

        /// <summary>最多真人数量（同上；GameConfig.Round 只为两位真人准备了配色与名字）。</summary>
        public const int MaxPlayers = 2;

        // ------------------------------------------------------------------
        // 出生点 / 复活点（game.js 第 1149~1174 行的 spawnPoint）
        // ------------------------------------------------------------------

        /// <summary>出生点离世界边界的内缩量（game.js 第 1151 行 m = 280）。GDD 3.11「边界内缩 280」。</summary>
        public const float SpawnMargin = 280f;

        /// <summary>出生点最多尝试几次（game.js 第 1153 行 50）。GDD 3.11「50 次尝试失败才退到中心附近」。</summary>
        public const int SpawnTries = 50;

        /// <summary>50 次都失败时的兜底抖动范围：世界中心 ±300（game.js 第 1171~1172 行）。</summary>
        public const float SpawnFallbackRange = 300f;

        /// <summary>开局 AI 出生点离所有活蛇的最小距离（game.js 第 222 行 900）。GDD 3.3「≥900 世界单位」。</summary>
        public const float AiInitialSpawnMinDist = 900f;

        /// <summary>玩家复活点离所有活蛇的最小距离（game.js 第 803 行 1100）。GDD 3.11「玩家 ≥1100」。</summary>
        public const float PlayerRespawnMinDist = 1100f;

        /// <summary>AI 重生点离所有活蛇的最小距离（game.js 第 819 行 1200）。GDD 3.11「AI ≥1200」。</summary>
        public const float AiRespawnMinDist = 1200f;

        /// <summary>出生 / 复活朝向：指向世界中心 ±0.85 弧度（game.js 第 264 行 randRange(-0.85, 0.85)）。GDD 3.3 / 3.11。</summary>
        public const float InwardHeadingJitterRad = 0.85f;

        /// <summary>双人模式两条真人蛇出生点的左右间距（game.js 第 151 行 gap = 620）。GDD 3.4「左右分开 620」。</summary>
        public const float PlayerSpawnGap = 620f;

        // ------------------------------------------------------------------
        // 死亡 / 重生（config.js 只有复活 3 秒与玩家无敌 1.4 秒，AI 的 900ms 是 game.js 硬编码）
        // ------------------------------------------------------------------

        /// <summary>AI 重生后的无敌时长 = 900ms（game.js 第 821 行写死的 900，config.js 没有对应项）。</summary>
        public const float AiRespawnImmunitySec = 0.9f;

        // ------------------------------------------------------------------
        // 危险点表
        // ------------------------------------------------------------------

        /// <summary>身体采样步长：每 2 节一个危险点、含第 0 节头部（game.js 第 572 行的 k += 2；AI_NOTES §5 同步要求）。</summary>
        public const int HazardSampleStep = 2;

        // ------------------------------------------------------------------
        // 表现用的亮度脉冲（纯表现，写进 Snake.SetHeadPulse；原型写死在这两处）
        // ------------------------------------------------------------------

        /// <summary>吃到食物时头部脉冲值（game.js 第 1081 行 pulse[0] = 1.3）。</summary>
        public const float FoodPulse = 1.3f;

        /// <summary>吞并 / 击杀时头部脉冲值（game.js 第 731 行 pulse[0] = 1.5）。</summary>
        public const float KillPulse = 1.5f;

        // ------------------------------------------------------------------
        // 飘字文案（原型写在 game.js 的三处；中文文案集中在这里，M5 直接用，不再各自抄一遍）
        // ------------------------------------------------------------------

        /// <summary>自己被别人弄死（game.js 第 780 行 killer ? '被吃掉了'）。</summary>
        public const string TextEaten = "被吃掉了";

        /// <summary>自己撞墙 / 自撞 / 同归于尽（game.js 第 780 行 : '阵亡'）。</summary>
        public const string TextDied = "阵亡";

        /// <summary>撞死在玩家身上（game.js 第 785 行）。</summary>
        public const string TextKill = "击杀";

        /// <summary>玩家正面吞并（game.js 第 742 行）。</summary>
        public const string TextSwallow = "吞并！";

        /// <summary>玩家复活（game.js 第 814 行）。</summary>
        public const string TextRespawn = "复活";

        /// <summary>等长同归于尽（game.js 第 645 行；本工程由 CollisionRules 判定、世界层出事件）。</summary>
        public const string TextTie = "同归于尽";

        // ------------------------------------------------------------------
        // 飘字颜色（原型硬编码在 game.js 的 fx.floatText 调用里）
        // ------------------------------------------------------------------

        /// <summary>玩家自己死亡的飘字色（game.js 第 781 行 '#FF5C7A'）。</summary>
        public const string TextDeathColor = "#FF5C7A";

        /// <summary>击杀 / 吞并的飘字色（game.js 第 743、785 行 '#B6FF57'）。</summary>
        public const string TextWinColor = "#B6FF57";

        /// <summary>同归于尽的飘字色（game.js 第 645 行 '#FFC53D'）。</summary>
        public const string TextTieColor = "#FFC53D";
    }
}
