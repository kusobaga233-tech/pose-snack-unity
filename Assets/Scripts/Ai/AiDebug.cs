using System.Collections.Generic;
using PoseSnake.Core;

namespace PoseSnake.Ai
{
    /// <summary>
    /// 一只 AI 的调试快照（GDD 3.8 观测盲区要补齐的那一组读数）。
    /// 玩法职责：把「这只 AI 现在是什么性格、有多压迫、有没有在走神、绕圈 / 自避让各触发了几次、追的是哪颗食物」
    /// 打成一份纯数据，供 HUD、体感日志、结算页与离线统计复用；本身不参与任何判定。
    /// </summary>
    public struct AiDebug
    {
        /// <summary>对应蛇的 id（0..7）。</summary>
        public int SnakeId;

        /// <summary>本局性格 key（"bold" / "timid" / "greedy" / "hunter" / "steady"；没分到风格为 "neutral"）。</summary>
        public string StyleKey;

        /// <summary>本局性格中文标签（"冒险" 等）。</summary>
        public string StyleLabel;

        /// <summary>当前难度系数（0~1，Tuning.AiLevel 夹值后的结果）。</summary>
        public float Level;

        /// <summary>当前压迫强度（0~1，难度 ≤ 0.5 时严格为 0）。</summary>
        public float Pressure;

        /// <summary>压迫档实际生效的攻击权重系数：Hunt 关闭或难度 ≤ 0.5 时为 0。</summary>
        public float Hunt;

        /// <summary>「大蛇守成」程度（0~1）：随长度增长，再乘压迫强度。</summary>
        public float Maturity;

        /// <summary>感知 / 避让倍率（难度基准 × 风格 SenseMul）。</summary>
        public float Sense;

        /// <summary>自体避让强度（0~1；旧版是 1 - 难度，越聪明越自杀，现已被压迫档修正）。</summary>
        public float Guard;

        /// <summary>个体转向能力（0.62~0.96，构造 Snake 时作为 turnMul）。</summary>
        public float Skill;

        /// <summary>理论转向倍率 = Skill × 难度转向因子（Snake.turnMul × ControlInput.TurnEase 的乘积）。</summary>
        public float TurnMul;

        /// <summary>是否处于静止保护期（此时 Brain 只回吐当前航向）。</summary>
        public bool Frozen;

        /// <summary>本帧是否在走神（HUD 据此在蛇头画 "?"）。</summary>
        public bool Mistake;

        /// <summary>走神累计次数（重开一局不清零）。</summary>
        public int Lapses;

        /// <summary>处于走神状态的累计帧数（诊断「走神占比」用）。</summary>
        public int MistakeFrames;

        /// <summary>防绕圈累计触发次数。</summary>
        public int LoopTriggers;

        /// <summary>自体避让累计改写方向的次数。</summary>
        public int EscapeHits;

        /// <summary>自体避让中「两侧都堵死」的累计次数。</summary>
        public int EscapeStuck;

        /// <summary>本帧是否处于绕圈脱离期。</summary>
        public bool LoopEscaping;

        /// <summary>当前是否锁着食物。</summary>
        public bool HasTarget;

        /// <summary>当前锁定的食物（HasTarget = false 时是默认值，字段无意义）。结构体按值给出，HUD 只需要位置与 Id。</summary>
        public FoodEntry Target;

        /// <summary>到当前目标的距离（像素）；没有目标时为 0。</summary>
        public float TargetDistance;

        /// <summary>
        /// 批量取快照（世界层每帧调一次，把同一个 List 传进来复用，避免 GC）。
        /// 返回的 List 可直接给 HUD / 日志遍历 —— 这就是「可枚举的 AiDebug 快照」的入口。
        /// </summary>
        public static void Collect(IReadOnlyList<Brain> brains, List<AiDebug> rows)
        {
            if (rows == null) return;
            rows.Clear();
            if (brains == null) return;
            for (int i = 0; i < brains.Count; i++)
            {
                Brain b = brains[i];
                if (b == null) continue;
                rows.Add(b.CaptureDebug());
            }
        }

        /// <summary>同 Collect，但自己新建一个 List（调试 / 一次性导出用）。</summary>
        public static List<AiDebug> Collect(IReadOnlyList<Brain> brains)
        {
            List<AiDebug> rows = new List<AiDebug>(brains == null ? 0 : brains.Count);
            Collect(brains, rows);
            return rows;
        }
    }
}
