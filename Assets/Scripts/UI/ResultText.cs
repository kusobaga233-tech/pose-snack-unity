using System.Text;
using PoseSnake.Core;

namespace PoseSnake.UI
{
    /// <summary>
    /// 结算页的文字规则（8 列成绩牌每一格的文案与高亮判定）。
    /// 玩法职责：把 GDD 3.9-III 的结算信息口径收在一处，并且**只用** RoundResult 的公开字段：
    ///   · 高亮与「吞 N · 死 M」读 Player1 / PlayerOf(index) —— 绝不能用 Player 冒充玩家 1
    ///     （双人时 Player 可能是玩家 2，见 docs/WORLD_NOTES.md §4.1）。
    ///   · 左上角那组（名次徽章 + 统计行）已按用户口径整组删除，Title()/Stats() 随之删除（见下）。
    /// 纯 C#（除 Core 的快照类型外），可在离线断言里直接跑。
    /// </summary>
    public static class ResultText
    {
        private static readonly StringBuilder Buf = new StringBuilder(64);

        // 2026-11-27（用户口径：「结算界面左上角这个框和文本删除，无意义」）：
        // 原来这里还有 Title()（「第 1 名 · 本局获胜！/ 第 N 名」）与 Stats()（「最长 N 节 · 历史最佳 M 节」/
        // 双人「你 最长 X 节 · 玩家 2 最长 Y 节」）—— 它们只服务结算页左上角那组（圆角徽章 + 统计行），
        // 那组节点已整组删除，这两个拼字函数与它们专用的文案 key（ResultWin / ResultFallback）一并删掉，
        // 不留死代码。名次与节数的语义仍在：柱顶三行字（名次/名字/节数）与 8 列成绩牌都还在。

        /// <summary>成绩牌的节数一格：「16 节」。</summary>
        public static string ScoreLength(Ranking.Row row)
        {
            if (row == null) return string.Empty;
            return UiFormat.Segments(row.Length);
        }

        /// <summary>玩家自己那一格额外显示的「吞 0 · 死 0」（AI 格不显示）。「吞」= 正面吞并次数，与名次裁决第三级同一口径。</summary>
        public static string ScoreExtra(Ranking.Row row)
        {
            if (row == null) return string.Empty;
            Buf.Length = 0;
            Buf.Append("吞 ");
            Buf.Append(UiFormat.Int(row.Swallows));
            Buf.Append(" · 死 ");
            Buf.Append(UiFormat.Int(row.Deaths));
            return Take();
        }

        /// <summary>
        /// 这一格是不是「自己」：按真人序号判定（单人只有 0 号，双人 0/1 号都算）。
        /// 单人不读 Player（那可能是玩家 2），双人两人各自高亮。
        /// </summary>
        public static bool IsSelf(Ranking.Row row, int playerCount)
        {
            if (row == null || !row.IsPlayer) return false;
            int n = playerCount >= 2 ? 2 : 1;
            return row.PlayerIndex >= 0 && row.PlayerIndex < n;
        }

        /// <summary>双人成绩牌上的座位徽标（玩家1 / 玩家2）；单人返回空串（昵称已经是「你」）。</summary>
        public static string ScoreBadge(Ranking.Row row, int playerCount)
        {
            if (row == null || playerCount < 2 || !row.IsPlayer) return string.Empty;
            if (row.PlayerIndex == 0) return UiTexts.Player1Tag;
            if (row.PlayerIndex == 1) return UiTexts.Player2Tag;
            return string.Empty;
        }

        /// <summary>「再来一局」按钮文案：生长演出没走完时禁用并写「蛇还在长…」。</summary>
        public static string NextRoundLabel(bool settled)
        {
            return settled ? UiTexts.NextRound : UiTexts.NextRoundWait;
        }

        /// <summary>本局峰值长度（PeakLength 为 0 的旧数据退回 Length）。</summary>
        public static int PeakOf(Ranking.Row row)
        {
            if (row == null) return 0;
            return row.PeakLength > 0 ? row.PeakLength : row.Length;
        }

        private static string Take()
        {
            string s = Buf.ToString();
            Buf.Length = 0;
            return s;
        }
    }
}
