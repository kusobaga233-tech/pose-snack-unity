using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;
using PoseSnake.Input;

namespace PoseSnake.UI
{
    /// <summary>
    /// 一帧 HUD 的只读快照：把 HUD / 小地图 / 暂停层 / 诊断区要显示的东西一次性算好，视图层只照着画。
    /// 玩法职责（与表现层解耦的边界）：
    ///   · 只读 <see cref="GameWorld"/> 暴露的**展示快照**：RosterSnapshot（颜色 / 名字 / 节数 / 复活 / 增益 / 位置）、
    ///     LiveRanking（实时名次）、RoundLeftSec / Clock.Timed / BestLength / PlayerCount / State；
    ///   · 不读蛇的身体数组、不读食物与道具池、不调任何会改世界的接口；
    ///   · 更不自己算名次 —— 名次永远来自世界的排序结果（Ranking 四重裁决）。
    ///   · 行数组、颜色、字符串全部复用：每帧 Capture 不产生 GC（颜色走 UiKit.Hex 的字典缓存，字符串只在变化时格式化）。
    /// </summary>
    public sealed class HudModel
    {
        /// <summary>场上固定 8 条蛇。</summary>
        public const int MaxRows = 8;

        /// <summary>识别率滑动窗口帧数（与 main.js 的 seenWindow 一致：最近 120 帧）。</summary>
        public const int SeenWindowSize = 120;

        private readonly HudRow[] _rows = new HudRow[MaxRows];
        private readonly int[] _seenWindow = new int[SeenWindowSize];
        private int _seenIndex;
        private int _seenSum;
        private int _seenFilled;
        private int _prevRank1;
        private int _prevRank2;

        /// <summary>真人数量（1 / 2）。</summary>
        public int PlayerCount;

        /// <summary>场上总人数（恒 8，结算永远 8 列）。</summary>
        public int TotalPlayers;

        /// <summary>是否限时档（false = 无尽练习，时间显示 ∞）。</summary>
        public bool Timed;

        /// <summary>剩余秒数。</summary>
        public float TimeLeftSec;

        /// <summary>当前阶段（右上角状态条）。</summary>
        public HudPhase Phase;

        /// <summary>是否暂停（状态条显示「已暂停」）。</summary>
        public bool Paused;

        /// <summary>世界是否处于「已摆好一局、等举手发车」的 Ready 态（举手准备条按它显示）。</summary>
        public bool RoundReady;

        /// <summary>是否双人分屏。</summary>
        public bool Split;

        /// <summary>1P 名次（1 起；无数据 0）。</summary>
        public int Rank1;

        /// <summary>2P 名次（单人恒 0）。</summary>
        public int Rank2;

        /// <summary>1P 名次升降方向。</summary>
        public RankTrend Trend1;

        /// <summary>2P 名次升降方向。</summary>
        public RankTrend Trend2;

        /// <summary>1P 当前节数（死亡期间 0）。</summary>
        public int Length1;

        /// <summary>2P 当前节数。</summary>
        public int Length2;

        /// <summary>1P 本局吞并次数。</summary>
        public int Kills1;

        /// <summary>2P 本局吞并次数。</summary>
        public int Kills2;

        /// <summary>1P 本局死亡次数。</summary>
        public int Deaths1;

        /// <summary>2P 本局死亡次数。</summary>
        public int Deaths2;

        /// <summary>1P 本局峰值节数。</summary>
        public int Peak1;

        /// <summary>2P 本局峰值节数。</summary>
        public int Peak2;

        /// <summary>历史最长长度（跨局）。</summary>
        public int BestLength;

        /// <summary>1P 是否存活。</summary>
        public bool Alive1;

        /// <summary>2P 是否存活。</summary>
        public bool Alive2;

        /// <summary>1P 是否处于静止保护期。</summary>
        public bool Frozen1;

        /// <summary>1P 静止保护剩余秒数。</summary>
        public float FreezeLeftSec1;

        /// <summary>1P 复活倒计时剩余秒数。</summary>
        public float RespawnLeftSec1;

        /// <summary>1P 加速是否生效。</summary>
        public bool BoostOn1;

        /// <summary>1P 磁铁是否生效。</summary>
        public bool MagnetOn1;

        /// <summary>1P 加速剩余秒数。</summary>
        public float BoostLeftSec1;

        /// <summary>1P 磁铁剩余秒数。</summary>
        public float MagnetLeftSec1;

        /// <summary>2P 加速是否生效。</summary>
        public bool BoostOn2;

        /// <summary>2P 磁铁是否生效。</summary>
        public bool MagnetOn2;

        /// <summary>2P 加速剩余秒数。</summary>
        public float BoostLeftSec2;

        /// <summary>2P 磁铁剩余秒数。</summary>
        public float MagnetLeftSec2;

        /// <summary>1P 的体感诊断（键盘 / 无摄像头时是 Empty）。</summary>
        public PoseDebug Pose1;

        /// <summary>2P 的体感诊断。</summary>
        public PoseDebug Pose2;

        /// <summary>最近 120 帧的识别率 0~1。</summary>
        public float SeenRate;

        /// <summary>有效行数（正常 8）。</summary>
        public int RowCount;

        /// <summary>小地图要画的视野框数量（0 = 不画）。</summary>
        public int ViewCount;

        /// <summary>第 1 块视口的可见世界矩形（模拟坐标，y 向下）。</summary>
        public Rect ViewRect0;

        /// <summary>第 2 块视口的可见世界矩形。</summary>
        public Rect ViewRect1;

        /// <summary>按下标取一行（越界返回默认值，不抛异常）。</summary>
        public HudRow Row(int index)
        {
            if (index < 0 || index >= RowCount) return default(HudRow);
            return _rows[index];
        }

        /// <summary>只读视图（实时榜单 8 行；顺序 = 名次升序）。</summary>
        public HudRow[] Rows
        {
            get { return _rows; }
        }

        /// <summary>
        /// 每帧采一帧快照。world 为 null（标题页 / 还没建世界）时清空行并保持默认值。
        /// poses 允许为 null；长度不足时缺的槽位按 <see cref="PoseDebug.Empty"/> 处理。
        /// </summary>
        public void Capture(GameWorld world, PoseDebug[] poses, int poseCount, HudPhase phase, bool paused)
        {
            Phase = paused ? HudPhase.Paused : phase;
            Paused = paused;
            if (world == null)
            {
                RowCount = 0;
                PlayerCount = 1;
                TotalPlayers = GameConfig.Round.TotalPlayers;
                Timed = true;
                TimeLeftSec = GameConfig.Round.DurationSec;
                Split = false;
                RoundReady = false;
                Rank1 = 0;
                Rank2 = 0;
                ViewCount = 0;
                Pose1 = PoseDebug.Empty();
                Pose2 = PoseDebug.Empty();
                SeenRate = 0f;
                return;
            }

            PlayerCount = world.PlayerCount >= 2 ? 2 : 1;
            TotalPlayers = GameConfig.Round.TotalPlayers;
            Timed = world.Clock == null || world.Clock.Timed;
            TimeLeftSec = world.RoundLeftSec;
            Split = PlayerCount > 1;
            BestLength = world.BestLength;
            RoundReady = world.State == WorldState.Ready;

            Pose1 = poseCount > 0 && poses != null && poses.Length > 0 ? poses[0] : PoseDebug.Empty();
            Pose2 = poseCount > 1 && poses != null && poses.Length > 1 ? poses[1] : PoseDebug.Empty();

            RosterSnapshot roster = world.Roster;
            if (roster != null)
            {
                RowCount = roster.Count < MaxRows ? roster.Count : MaxRows;
                for (int i = 0; i < RowCount; i++)
                {
                    RosterEntry e = roster[i];
                    HudRow row = default(HudRow);
                    row.Id = e.Id;
                    row.Name = e.Name;
                    row.Color = UiKit.Hex(e.Color);
                    row.Length = e.Length;
                    row.PeakLength = e.PeakLength;
                    row.Kills = e.Kills;
                    row.Deaths = e.Deaths;
                    row.Alive = e.Alive;
                    row.IsPlayer = e.IsPlayer;
                    row.PlayerIndex = e.PlayerIndex;
                    row.RespawnLeftSec = e.RespawnLeftSec;
                    row.Frozen = e.Frozen;
                    row.Position = e.Head;
                    row.Style = e.StyleLabel;
                    row.Rank = RankOfId(world, e.Id);
                    _rows[i] = row;
                }

                // 两位真人的读数（只认 PlayerIndex，不认名次）
                RosterEntry p1 = FindPlayer(roster, 0);
                RosterEntry p2 = FindPlayer(roster, 1);
                if (p1.IsPlayer) ApplyPlayer(p1, true);
                else ClearFirstPlayer();
                if (Split) ApplyPlayer(p2, false);
                else ClearSecondPlayer();
            }
            else
            {
                RowCount = 0;
                Rank1 = 0;
                Rank2 = 0;
                ClearSecondPlayer();
            }

            PushSeen(Pose1.Seen);
            SeenRate = _seenFilled > 0 ? (float)_seenSum / _seenFilled : 0f;
        }

        /// <summary>把两块视口的可见矩形喂进来（UiRoot 从 CameraRig + SimSpace 转好后调用）。</summary>
        public void SetViewRects(Rect view0, Rect view1, int count)
        {
            ViewRect0 = view0;
            ViewRect1 = view1;
            ViewCount = count < 0 ? 0 : (count > 2 ? 2 : count);
        }

        /// <summary>换局 / 换人数时清空名次缓存，避免箭头拿上一局的名次做比较。</summary>
        public void ResetRound()
        {
            _prevRank1 = 0;
            _prevRank2 = 0;
            Trend1 = RankTrend.Flat;
            Trend2 = RankTrend.Flat;
            _seenIndex = 0;
            _seenSum = 0;
            _seenFilled = 0;
            SeenRate = 0f;
            ViewCount = 0;
        }

        private void ApplyPlayer(RosterEntry e, bool first)
        {
            int rank = 0;
            if (e.Id >= 0)
            {
                // 名次由上面的行填充阶段一起算好，这里按 id 再取一次（8 次比较，不产生 GC）
                for (int i = 0; i < RowCount; i++)
                {
                    if (_rows[i].Id != e.Id) continue;
                    rank = _rows[i].Rank;
                    break;
                }
            }

            if (first)
            {
                Rank1 = rank;
                Trend1 = UiFormat.Trend(_prevRank1, rank);
                if (rank > 0) _prevRank1 = rank;
                Length1 = e.Length;
                Peak1 = e.PeakLength;
                Kills1 = e.Kills;
                Deaths1 = e.Deaths;
                Alive1 = e.Alive;
                Frozen1 = e.Frozen;
                FreezeLeftSec1 = e.FreezeLeftSec;
                RespawnLeftSec1 = e.RespawnLeftSec;
                BoostOn1 = e.HasBoost;
                MagnetOn1 = e.HasMagnet;
                BoostLeftSec1 = e.BoostLeftSec;
                MagnetLeftSec1 = e.MagnetLeftSec;
            }
            else
            {
                Rank2 = rank;
                Trend2 = UiFormat.Trend(_prevRank2, rank);
                if (rank > 0) _prevRank2 = rank;
                Length2 = e.Length;
                Peak2 = e.PeakLength;
                Kills2 = e.Kills;
                Deaths2 = e.Deaths;
                Alive2 = e.Alive;
                BoostOn2 = e.HasBoost;
                MagnetOn2 = e.HasMagnet;
                BoostLeftSec2 = e.BoostLeftSec;
                MagnetLeftSec2 = e.MagnetLeftSec;
            }
        }

        private void ClearSecondPlayer()
        {
            Rank2 = 0;
            Trend2 = RankTrend.Flat;
            Length2 = 0;
            Peak2 = 0;
            Kills2 = 0;
            Deaths2 = 0;
            Alive2 = false;
            BoostOn2 = false;
            MagnetOn2 = false;
            BoostLeftSec2 = 0f;
            MagnetLeftSec2 = 0f;
        }

        private void ClearFirstPlayer()
        {
            Rank1 = 0;
            Trend1 = RankTrend.Flat;
            Length1 = 0;
            Peak1 = 0;
            Kills1 = 0;
            Deaths1 = 0;
            Alive1 = false;
            BoostOn1 = false;
            MagnetOn1 = false;
            BoostLeftSec1 = 0f;
            MagnetLeftSec1 = 0f;
        }

        private static RosterEntry FindPlayer(RosterSnapshot roster, int playerIndex)
        {
            if (roster == null) return default(RosterEntry);
            for (int i = 0; i < roster.Count; i++)
            {
                RosterEntry e = roster[i];
                if (e.IsPlayer && e.PlayerIndex == playerIndex) return e;
            }
            return default(RosterEntry);
        }

        private int RankOfId(GameWorld world, int id)
        {
            System.Collections.Generic.IReadOnlyList<Ranking.Row> live = world.LiveRanking;
            if (live == null) return 0;
            for (int i = 0; i < live.Count; i++)
            {
                if (live[i] != null && live[i].Id == id) return live[i].Rank;
            }
            return 0;
        }

        private void PushSeen(bool seen)
        {
            if (_seenFilled >= SeenWindowSize)
            {
                _seenSum -= _seenWindow[_seenIndex];
            }
            else
            {
                _seenFilled++;
            }
            _seenWindow[_seenIndex] = seen ? 1 : 0;
            _seenSum += seen ? 1 : 0;
            _seenIndex++;
            if (_seenIndex >= SeenWindowSize) _seenIndex = 0;
        }
    }
}

