using System;
using System.Collections.Generic;

namespace PoseSnake.Core
{
    /// <summary>
    /// 名次与排行的唯一口径：只比结束瞬间的长度，同长度依次比「死亡少 → 正面吞并多 → 峰值长 → id 小」。
    /// 玩法职责：局内实时榜、HUD 的"我的名次"、结算 8 列全部读这一份排序，保证"我现在第几"与结算名次永不打架。
    /// </summary>
    public static class Ranking
    {
        /// <summary>
        /// 一行名次数据（活数据：长度死亡期间记 0）。由世界层按蛇 + 名册元信息填好，再交给 SortAndRank 排序并写 Rank。
        /// </summary>
        public sealed class Row
        {
            /// <summary>名次（1 起）。每次 SortAndRank 后重写。</summary>
            public int Rank;

            public int Id;
            public string Name;
            public string Color;
            public bool IsPlayer;
            public int PlayerIndex;

            /// <summary>本局性格 key（"bold" 等），玩家为 null。</summary>
            public string StyleKey;

            /// <summary>本局性格中文标签（"冒险"等），玩家为 null。</summary>
            public string StyleLabel;

            /// <summary>本局蛇头造型 key（NPC 9 款之一），玩家 / 关掉开关时为 null。</summary>
            public string HeadStyle;

            /// <summary>排名口径的长度：死亡期间记 0（身体已清空）。</summary>
            public int Length;

            /// <summary>本局峰值长度（只增不减，第四重裁决用）。</summary>
            public int PeakLength;

            /// <summary>本局击杀次数（**全部**击杀：侧撞、围杀、正面吞并都算）。只做统计，不参与裁决。</summary>
            public int Kills;

            /// <summary>
            /// 本局正面吞并次数（头撞头且长短分明，长的吃掉短的）：裁决第三级**只比它**。
            /// 与 <see cref="Kills"/> 分开记：侧撞 / 围杀再多也不影响名次（飞书 3.4 / 3.7）。
            /// </summary>
            public int Swallows;

            public int Deaths;
            public int FoodEaten;

            /// <summary>
            /// 本局"伸手保持高速"的累计秒数（每帧 distN ≥ DemonScore.HighSpeedDistN 就 += dt）。
            /// 只做大魔王计分的读数，**不参与名次裁决**；AI 恒为 0（AI 没有体感读数）。
            /// </summary>
            public float HighSpeedSec;

            /// <summary>本局拾取道具数量（吃豆不算）。只做大魔王计分的读数，不参与名次裁决。</summary>
            public int Pickups;

            public bool Alive;

            /// <summary>复活倒计时剩余秒数（HUD 显示"复活中"用）。</summary>
            public float RespawnLeftSec;

            /// <summary>把另一行拷进来（世界层逐帧复用同一批 Row 对象，不产生 GC）。</summary>
            public void CopyFrom(Row other)
            {
                Rank = other.Rank;
                Id = other.Id;
                Name = other.Name;
                Color = other.Color;
                IsPlayer = other.IsPlayer;
                PlayerIndex = other.PlayerIndex;
                StyleKey = other.StyleKey;
                StyleLabel = other.StyleLabel;
                HeadStyle = other.HeadStyle;
                Length = other.Length;
                PeakLength = other.PeakLength;
                Kills = other.Kills;
                Swallows = other.Swallows;
                Deaths = other.Deaths;
                FoodEaten = other.FoodEaten;
                HighSpeedSec = other.HighSpeedSec;
                Pickups = other.Pickups;
                Alive = other.Alive;
                RespawnLeftSec = other.RespawnLeftSec;
            }

            /// <summary>深拷贝（结算快照要活过局内缓冲的复用）。</summary>
            public Row Clone()
            {
                Row r = new Row();
                r.CopyFrom(this);
                return r;
            }
        }

        /// <summary>
        /// 四重裁决的比较：长度降序 → 死亡次数升序 → 正面吞并次数降序 → 峰值长度降序 → id 升序。
        /// 第三级是**正面吞并**（头撞头、长短分明），不是 Kills（全部击杀）：侧撞 / 围杀只记击杀，不进这一级。
        /// id 兜底保证排序是**全序**：List.Sort 本身不稳定，没有它同长度同战绩的两条蛇每帧可能换位。
        /// </summary>
        public static int Compare(Row a, Row b)
        {
            if (a.Length != b.Length) return b.Length - a.Length;
            if (a.Deaths != b.Deaths) return a.Deaths - b.Deaths;
            if (a.Swallows != b.Swallows) return b.Swallows - a.Swallows;
            if (a.PeakLength != b.PeakLength) return b.PeakLength - a.PeakLength;
            return a.Id - b.Id;
        }

        /// <summary>
        /// 排序用的委托**缓存成静态字段**：<c>List.Sort(Compare)</c> 每次传方法组都会新建一个 Comparison 委托，
        /// 而这张榜一局要排上万次（每帧重建展示快照一次 + 每次读 LiveRanking 一次）。缓存后热路径零分配。
        /// </summary>
        private static readonly Comparison<Row> CompareCached = Compare;

        /// <summary>原地排序并写入 Rank（1 起）。返回同一个列表便于链式使用。</summary>
        public static List<Row> SortAndRank(List<Row> rows)
        {
            if (rows == null || rows.Count == 0) return rows;
            rows.Sort(CompareCached);
            for (int i = 0; i < rows.Count; i++) rows[i].Rank = i + 1;
            return rows;
        }

        /// <summary>在已排序的行里找某个 id 的名次；找不到返回行数（与原型 rankOf 的兜底一致）。</summary>
        public static int RankOfId(IReadOnlyList<Row> rows, int id)
        {
            if (rows == null) return 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Id == id) return rows[i].Rank;
            }
            return rows.Count;
        }
    }
}
