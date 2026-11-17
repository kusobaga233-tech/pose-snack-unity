using System.Collections.Generic;
using PoseSnake.Config;
using UnityEngine;

namespace PoseSnake.Core
{
    /// <summary>
    /// 一条蛇在 M5/M6 眼里的"展示数据"（颜色 / 名字 / 节数 / 复活状态 / 风格 / 蛇头 key / 走神标记 …）。
    /// 玩法职责：把 HUD、实时榜、小地图、结算页要读的东西一次打包，表现层不必再自己拼 GameWorld + Brain + 元信息；
    /// 全是值拷贝，改了也影响不到世界。
    /// </summary>
    public struct RosterEntry
    {
        /// <summary>世界内唯一 id（0..7）。</summary>
        public int Id;

        /// <summary>昵称（"你" / "玩家 2" / "AI 1"…）。</summary>
        public string Name;

        /// <summary>主色（#RRGGBB）。</summary>
        public string Color;

        /// <summary>是否真人。</summary>
        public bool IsPlayer;

        /// <summary>真人序号（0 = 玩家 1、1 = 玩家 2，AI 恒 -1）。</summary>
        public int PlayerIndex;

        /// <summary>是否存活；false 时 Length 恒为 0。</summary>
        public bool Alive;

        /// <summary>是否处于复活 / 开局的静止保护期（HUD 显示"准备中"）。</summary>
        public bool Frozen;

        /// <summary>是否免疫致死判定（复活无敌 / 吞并 500ms / 静止期）。</summary>
        public bool Immune;

        /// <summary>当前节数（死亡期间 0）。</summary>
        public int Length;

        /// <summary>本局峰值节数（同长度裁决 / 结算"最长 X 节"）。</summary>
        public int PeakLength;

        /// <summary>本局击杀次数。</summary>
        public int Kills;

        /// <summary>本局死亡次数。</summary>
        public int Deaths;

        /// <summary>本局吃到的食物数（内部统计，不进 HUD）。</summary>
        public int FoodEaten;

        /// <summary>复活倒计时剩余秒数（HUD 显示"复活中 2.4s"）。</summary>
        public float RespawnLeftSec;

        /// <summary>静止保护期剩余秒数。</summary>
        public float FreezeLeftSec;

        /// <summary>无敌剩余秒数。</summary>
        public float ImmuneLeftSec;

        /// <summary>蛇头位置（模拟坐标；死亡时停在最后一次的位置，相机停留用）。</summary>
        public Vector2 Head;

        /// <summary>当前朝向（弧度，表现层画眼睛 / 蛇头用）。</summary>
        public float Heading;

        /// <summary>当前半径（视觉与判定共用）。</summary>
        public float Radius;

        /// <summary>加速是否生效（HUD 道具条）。</summary>
        public bool HasBoost;

        /// <summary>磁铁是否生效（HUD 道具条）。</summary>
        public bool HasMagnet;

        /// <summary>加速剩余秒数。</summary>
        public float BoostLeftSec;

        /// <summary>磁铁剩余秒数。</summary>
        public float MagnetLeftSec;

        /// <summary>本局性格 key（"bold" 等；玩家 / 没分到风格为 null）。</summary>
        public string StyleKey;

        /// <summary>本局性格中文标签（"冒险" 等；玩家为 null）。</summary>
        public string StyleLabel;

        /// <summary>本局蛇头造型 key（AI 的 9 款之一；玩家 / 开关关闭为 null）。</summary>
        public string HeadStyle;

        /// <summary>
        /// 本帧是否在走神（HUD 在蛇头画 "?"）。Core 不依赖 Ai，所以这一项由 Boot 用
        /// GameWorld.SetMistake（喂 AiDebug / Brain.Mistake）写入，世界层每帧重建快照时会保留它。
        /// </summary>
        public bool Mistake;
    }

    /// <summary>
    /// 场上全部蛇的展示快照（每帧由 GameWorld 重建，行对象/数组复用，不产生 GC）。
    /// 玩法职责：M5/M6 的唯一展示数据源 —— 颜色、名字、节数、复活状态、风格、蛇头 key、增益、走神标记。
    /// </summary>
    public sealed class RosterSnapshot
    {
        private readonly RosterEntry[] _rows;
        private int _count;

        /// <summary>按容量建（世界层用 GameConfig.Round.TotalPlayers；场上恒 8 条蛇）。</summary>
        public RosterSnapshot(int capacity)
        {
            if (capacity < 0) capacity = 0;
            _rows = new RosterEntry[capacity];
        }

        /// <summary>默认容量 = 单局总人数。</summary>
        public RosterSnapshot()
            : this(GameConfig.Round.TotalPlayers)
        {
        }

        /// <summary>本帧的有效行数（正常恒为 8）。</summary>
        public int Count
        {
            get { return _count; }
        }

        /// <summary>只读视图：下标 0..Count-1 是有效行（顺序与 GameWorld.Snakes 一致）。</summary>
        public IReadOnlyList<RosterEntry> Rows
        {
            get { return _rows; }
        }

        /// <summary>按下标取一行（越界返回默认值，不抛异常）。</summary>
        public RosterEntry this[int index]
        {
            get
            {
                if (index < 0 || index >= _count) return default(RosterEntry);
                return _rows[index];
            }
        }

        /// <summary>按蛇 id 找下标；找不到返回 -1。</summary>
        public int IndexOfId(int snakeId)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_rows[i].Id == snakeId) return i;
            }
            return -1;
        }

        /// <summary>按蛇 id 取一行；找不到返回默认值。</summary>
        public RosterEntry Find(int snakeId)
        {
            int i = IndexOfId(snakeId);
            return i < 0 ? default(RosterEntry) : _rows[i];
        }

        /// <summary>
        /// 写入某条蛇的走神标记（Boot 每帧从 AiDebug / Brain.Mistake 取，转手喂进来）。
        /// 返回是否找到该蛇；找不到返回 false（说明这一帧还没重建快照）。
        /// </summary>
        public bool SetMistake(int snakeId, bool mistake)
        {
            for (int i = 0; i < _rows.Length; i++)
            {
                if (_rows[i].Id != snakeId) continue;
                _rows[i].Mistake = mistake;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 读某条蛇上一帧的走神标记（世界层重建快照时用它保留外部写入的值）。
        /// 扫描整个数组而不是前 Count 项：重建快照时有效行正在被逐条覆盖，旧值还要能读到。
        /// </summary>
        public bool MistakeOf(int snakeId)
        {
            for (int i = 0; i < _rows.Length; i++)
            {
                if (_rows[i].Id == snakeId) return _rows[i].Mistake;
            }
            return false;
        }

        /// <summary>开始重建（清空有效行数，复用同一批数组元素）。</summary>
        internal void Begin()
        {
            _count = 0;
        }

        /// <summary>追加一行（世界层按 GameWorld.Snakes 的顺序逐条写）。</summary>
        internal void Add(RosterEntry entry)
        {
            if (_count >= _rows.Length) return;
            _rows[_count] = entry;
            _count++;
        }
    }
}
