using System.Text;
using PoseSnake.Core;

namespace PoseSnake.UI
{
    /// <summary>
    /// 结算页的文字规则（标题 / 右侧成绩 / 8 列成绩牌每一格的文案与高亮判定）。
    /// 玩法职责：把 GDD 3.9-III 的结算信息口径收在一处，并且**只用** RoundResult 的公开字段：
    ///   · 标题读「名次最好的真人」（Player / PlayerRank / Won）；
    ///   · 高亮与「吞 N · 死 M」读 Player1 / PlayerOf(index) —— 绝不能用 Player 冒充玩家 1
    ///     （双人时 Player 可能是玩家 2，见 docs/WORLD_NOTES.md §4.1）。
    /// 纯 C#（除 Core 的快照类型外），可在离线断言里直接跑。
    /// </summary>
    public static class ResultText
    {
        private static readonly StringBuilder Buf = new StringBuilder(64);

        /// <summary>
        /// 顶部标题，三种优先级：没有结果 →「本局结束」；名次最好的真人夺冠 →「第 1 名 · 本局获胜！」；
        /// 其余 →「第 N 名」。
        /// </summary>
        public static string Title(RoundResult result)
        {
            if (result == null) return UiTexts.ResultFallback;
            if (result.Won) return UiTexts.ResultWin;
            if (result.PlayerRank <= 0) return UiTexts.ResultFallback;

            Buf.Length = 0;
            Buf.Append("第 ");
            Buf.Append(UiFormat.Int(result.PlayerRank));
            Buf.Append(" 名");
            return Take();
        }

        /// <summary>
        /// 标题右侧的成绩行：单人「最长 16 节 · 历史最佳 40 节」（本局没破纪录时省略后半段）；
        /// 双人改成两人的「名字 最长 X 节」并排（GDD 3.9-III）。
        /// </summary>
        public static string Stats(RoundResult result, int playerCount)
        {
            if (result == null) return string.Empty;
            int n = playerCount >= 2 ? 2 : 1;

            if (n > 1)
            {
                Buf.Length = 0;
                bool first = true;
                for (int i = 0; i < n; i++)
                {
                    Ranking.Row row = result.PlayerOf(i);
                    if (row == null) continue;
                    if (!first) Buf.Append(" · ");
                    first = false;
                    Buf.Append(string.IsNullOrEmpty(row.Name) ? "玩家" : row.Name);
                    Buf.Append(" 最长 ");
                    Buf.Append(UiFormat.Int(PeakOf(row)));
                    Buf.Append(" 节");
                }
                return Take();
            }

            Ranking.Row player = result.Player;
            if (player == null) return string.Empty;
            int peak = PeakOf(player);
            Buf.Length = 0;
            Buf.Append("最长 ");
            Buf.Append(UiFormat.Int(peak));
            Buf.Append(" 节");
            if (result.BestLength > peak)
            {
                Buf.Append(" · 历史最佳 ");
                Buf.Append(UiFormat.Int(result.BestLength));
                Buf.Append(" 节");
            }
            return Take();
        }

        /// <summary>成绩牌的节数一格：「16 节」。</summary>
        public static string ScoreLength(Ranking.Row row)
        {
            if (row == null) return string.Empty;
            return UiFormat.Segments(row.Length);
        }

        /// <summary>玩家自己那一格额外显示的「吞 0 · 死 0」（AI 格不显示）。</summary>
        public static string ScoreExtra(Ranking.Row row)
        {
            if (row == null) return string.Empty;
            Buf.Length = 0;
            Buf.Append("吞 ");
            Buf.Append(UiFormat.Int(row.Kills));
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

        /// <summary>双人成绩牌上的 1P / 2P 徽标；单人返回空串（昵称已经是「你」）。</summary>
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
