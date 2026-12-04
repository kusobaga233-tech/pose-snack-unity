using UnityEngine;

namespace PoseSnake.Core
{
    /// <summary>
    /// 单局状态（game.js 第 53 行的 state：ready | playing | finished）。
    /// 玩法职责：Ready = 已摆好一局但还没发车（倒计时不动）；Playing = 正常对局；Finished = 时间到、世界已冻结、只等 Boot 演结算。
    /// </summary>
    public enum WorldState
    {
        /// <summary>已摆好一局、等玩家举手 / 按键发车。此时 Tick 什么都不做。</summary>
        Ready = 0,

        /// <summary>对局中：倒计时、复活、道具、碰撞全部在跑。</summary>
        Playing = 1,

        /// <summary>时间到：世界冻结，排名快照已生成，不再推进任何模拟。</summary>
        Finished = 2
    }

    /// <summary>
    /// 世界层给表现层的一条事件（吃什么 / 谁死了 / 拾取 / 飘字 / 最后 10 秒 / 结算）。
    /// 玩法职责：把「原型在 game.js 里直接调 fx.* 的那几处」抽成纯数据，让 M5 的 Fx / FloatTextLayer 自己决定怎么演；
    /// 屏幕反馈只对 Own = true（玩家自己的事）触发，AI 之间只有粒子与飘字 —— 这是 FxLevel 契约的落地点。
    /// </summary>
    public enum WorldEventKind
    {
        /// <summary>吃到普通食物（对应 fx.explode，Level = FxLevel.Food）。</summary>
        Food = 0,

        /// <summary>吃到金果（Level = FxLevel.BigFood）。</summary>
        BigFood = 1,

        /// <summary>玩家吃掉 / 撞死别人（Level = FxLevel.Kill；Position 是死者位置，BodyPoints 可空）。</summary>
        Kill = 2,

        /// <summary>有人死了（Level = FxLevel.Death；BodyPoints = 死亡瞬间的身体节点，供粒子沿蛇身炸开）。</summary>
        Death = 3,

        /// <summary>拾取道具（不需要 FxLevel；Powerup / DurationSec / Color 给出该道具的类型与时长）。</summary>
        Pickup = 4,

        /// <summary>世界内飘字（Text 是文案、Color 是颜色、Position 是锚点）。</summary>
        FloatText = 5,

        /// <summary>进入最后 10 秒（每局一次；Boot 决定提示音 / 横幅）。</summary>
        LastCall = 6,

        /// <summary>时间到、结算已生成（Boot 切结算页）。</summary>
        RoundOver = 7
    }

    /// <summary>
    /// 一条世界事件的数据（纯值类型，不含任何 Unity 对象）。
    /// 玩法职责：让表现层不必反查世界状态就能演出「这帧发生了什么」；字段按事件种类取用，未用到的字段是默认值。
    /// </summary>
    public struct WorldEvent
    {
        /// <summary>事件种类。</summary>
        public WorldEventKind Kind;

        /// <summary>屏幕反馈能级（Food/BigFood/Kill/Death 四档；其余事件为 FxLevel.Food，不可读）。</summary>
        public FxLevel Level;

        /// <summary>世界位置（模拟坐标，y 轴向下）：爆点 / 飘字锚点。</summary>
        public Vector2 Position;

        /// <summary>主色（#RRGGBB）：食物本色 / 死者本色 / 道具色。</summary>
        public string Color;

        /// <summary>飘字文案（仅 FloatText 事件有值，其余为 null）。</summary>
        public string Text;

        /// <summary>是否是「玩家自己的事」—— 只有它为 true 才允许触发震屏 / 闪白 / 推镜 / 顿帧。</summary>
        public bool Own;

        /// <summary>是否是"大"事件（金果 / 吞并）—— 表现层据此放大粒子与字号。</summary>
        public bool Big;

        /// <summary>拾取道具的类型（仅 Pickup 事件有意义）。</summary>
        public PowerupType Powerup;

        /// <summary>拾取者 Snake.Id（仅 Pickup；0/1 为对应真人座位 [若在场]）。</summary>
        public int SnakeId;

        /// <summary>拾取道具的生效时长，秒（仅 Pickup 事件有意义，"磁铁 10s" 飘字直接取它）。</summary>
        public float DurationSec;

        /// <summary>半径（食物半径 / 道具图标半径；其余事件为 0），表现层按它缩放粒子。</summary>
        public float Radius;

        /// <summary>死亡瞬间的身体节点快照（仅 Death 事件有值，可能为 null）。</summary>
        public Vector2[] BodyPoints;
    }

    /// <summary>
    /// 历史最长长度的本地存档（GDD 3.10-II：只存这一条长期记录）。
    /// 玩法职责：把"跨局目标"从 GameWorld 里抽出去 —— 世界层只管比较与更新，存哪儿由 Boot 决定（PlayerPrefs / 内存 / 云端）。
    /// </summary>
    public interface IBestLengthStore
    {
        /// <summary>读历史最长长度；没有存档时返回 0（由世界层再兜到起始节数 16）。</summary>
        int Load(string key);

        /// <summary>写入历史最长长度（每次破纪录调用一次）。</summary>
        void Save(string key, int value);
    }

    /// <summary>
    /// 基于 UnityEngine.PlayerPrefs 的存档（正式运行用）。
    /// 玩法职责：把历史最长长度落到本机；键名来自 GameConfig.Round.BestLengthKey。
    /// </summary>
    public sealed class PlayerPrefsBestLengthStore : IBestLengthStore
    {
        public int Load(string key)
        {
            return PlayerPrefs.GetInt(key, 0);
        }

        public void Save(string key, int value)
        {
            PlayerPrefs.SetInt(key, value);
            // 破纪录是低频事件（一局最多几次），立即落盘，避免玩家强退丢纪录
            PlayerPrefs.Save();
        }
    }

    /// <summary>
    /// 大魔王存档的 PlayerPrefs 实现（正式运行用；与 <see cref="PlayerPrefsBestLengthStore"/> 同一形态）。
    /// 玩法职责：把 <see cref="DemonSave"/> 那 5 个键落到本机 —— 键名 / 自愈 / 写盘时机全部在 DemonSave 里定，
    /// 这里只做 SetInt / GetInt / Save 三个动作，不参与任何计分。
    /// </summary>
    public sealed class PlayerPrefsDemonStore : IDemonStore
    {
        public int Load(string key)
        {
            return PlayerPrefs.GetInt(key, 0);
        }

        public void Save(string key, int value)
        {
            PlayerPrefs.SetInt(key, value);
        }

        /// <summary>落盘一次：一局结算写 5 个键后由 <see cref="DemonSave.Save"/> 调它，绝不每帧调。</summary>
        public void Flush()
        {
            PlayerPrefs.Save();
        }
    }

    /// <summary>
    /// 内存版存档（离线断言 / 没有 PlayerPrefs 的环境用）。
    /// 玩法职责：与 PlayerPrefs 版同语义，但只活在进程里，方便测试注入与回放。
    /// </summary>
    public sealed class MemoryBestLengthStore : IBestLengthStore
    {
        private string _key;
        private int _value;

        /// <summary>构造一份空的存档（读到的第一值是 0）。</summary>
        public MemoryBestLengthStore()
        {
        }

        /// <summary>构造一份带初值的存档（模拟"老玩家已经有纪录"）。</summary>
        public MemoryBestLengthStore(int initialValue)
        {
            _value = initialValue < 0 ? 0 : initialValue;
        }

        public int Load(string key)
        {
            // 构造时就带初值的存档（测试 / 回放）对任何键都返回那个值；
            // 一旦 Save 过，就只认同一把键，避免"换个键还读得到旧纪录"。
            if (_key != null && !string.IsNullOrEmpty(key) && key != _key) return 0;
            return _value;
        }

        public void Save(string key, int value)
        {
            _key = key;
            _value = value < 0 ? 0 : value;
        }
    }

    /// <summary>
    /// 一局的结算结果（game.js 第 427~436 行的 roundResult）。
    /// 玩法职责：结算页要的全部读数 —— 8 列名次、真人里最好的名次 / 是否获胜、历史最佳、模式与时长；
    /// 双人模式下 Players 是两条真人蛇各自的名次，Player / PlayerRank / Won 指「名次最好的那位真人」
    /// （与原型 `ranking.filter(isPlayer)[0]` 一致，见 docs/WORLD_NOTES.md §4.1）；
    /// 要单独取玩家 1 / 玩家 2 时用 Player1 / PlayerOf(index)，不要把 Player 当成玩家 1。
    /// </summary>
    public sealed class RoundResult
    {
        /// <summary>总列数（恒为场上蛇数 8）。</summary>
        public int Total;

        /// <summary>名次最好的那位真人的名次（1 起；没有真人时兜底为 Total）。</summary>
        public int PlayerRank;

        /// <summary>名次最好的那位真人是否拿了第 1 名。</summary>
        public bool Won;

        /// <summary>名次最好的那位真人的那一行（原型的 mine[0]；没有真人时为 null）。</summary>
        public Ranking.Row Player;

        /// <summary>玩家 1（PlayerIndex == 0）的那一行，恒取玩家 1、与名次无关（双人 HUD /「你」标签用）。</summary>
        public Ranking.Row Player1;

        /// <summary>所有真人蛇的行（单人 1 行 / 双人 2 行，按名次升序）。</summary>
        public System.Collections.Generic.IReadOnlyList<Ranking.Row> Players;

        /// <summary>8 列完整快照（按名次升序，已写好 Rank）。</summary>
        public System.Collections.Generic.IReadOnlyList<Ranking.Row> Rows;

        /// <summary>结束瞬间的历史最长长度（已含本局）。</summary>
        public int BestLength;

        /// <summary>本局模式（GameConfig.Round.Mode：限时赛只有 'timed' 一种形态）。</summary>
        public string Mode;

        /// <summary>本局时长（GameConfig.Round.DurationSec）。</summary>
        public float DurationSec;

        /// <summary>
        /// 本局的大魔王结算（名次分 / 六维明细 / Δ / 新分 / 新段位 / 是否晋级），**P1 的那一份**。
        /// 由 BootFlow 在结算页出现前**按座位各算一次**并挂在这里（写盘也在那时，每局每座位一次）；
        /// 普通模式 / 该座位没有真人时会挂一份 <c>Scored = false</c> 的明细，
        /// 结算页据此写「大魔王 · 本局不计分」。为 null = 没接上（结算页按不计分兜底）。
        /// 双人局 P2 的那一份在 <see cref="DemonBySeat"/>[1]（本轮界面只显示这一行 = P1）。
        /// </summary>
        public DemonRoundScore Demon;

        /// <summary>
        /// 本局**按座位**的大魔王结算（下标 = 座位号：0 = P1 / 1 = P2；单人就只有 0 号非 null）。
        /// 双人局口径（用户 2026-11-26 拍板）：两个座位各自排名 / 各自六维 / 各自 Δ / 各自段位 / 各自连胜，
        /// **各写各的存档槽**（角色写 <c>poseSnakeDemon.&lt;acct&gt;.&lt;userId&gt;.*</c>，游客只写进程内存）。
        /// 结算页本轮**只显示原来那一行**（= <see cref="Demon"/>），两行展示与「角色段位」浏览留给下一轮界面；
        /// 数据在这里先备齐。
        /// </summary>
        public DemonRoundScore[] DemonBySeat;

        /// <summary>按座位取本局的大魔王明细（越界 / 该座位没算 → null）。</summary>
        public DemonRoundScore DemonOf(int seat)
        {
            if (DemonBySeat == null || seat < 0 || seat >= DemonBySeat.Length) return null;
            return DemonBySeat[seat];
        }

        /// <summary>
        /// 按真人序号取行（0 = 玩家 1、1 = 玩家 2）；找不到返回 null。
        /// 双人结算页要「各自的名次 / 高亮自己那一格」时用它，不要用 Player（那是两人里名次更好的那位）。
        /// </summary>
        public Ranking.Row PlayerOf(int playerIndex)
        {
            if (Players == null) return null;
            for (int i = 0; i < Players.Count; i++)
            {
                if (Players[i] != null && Players[i].PlayerIndex == playerIndex) return Players[i];
            }
            return null;
        }

        /// <summary>按 id 找一行（结算页要单独取某条蛇的读数时用）；找不到返回 null。</summary>
        public Ranking.Row Find(int snakeId)
        {
            if (Rows == null) return null;
            for (int i = 0; i < Rows.Count; i++)
            {
                if (Rows[i] != null && Rows[i].Id == snakeId) return Rows[i];
            }
            return null;
        }
    }
}
