using UnityEngine;

namespace PoseSnake.UI
{
    /// <summary>
    /// 一条蛇在界面上的只读展示数据（实时榜单 / 结算成绩牌共用）。
    /// 玩法职责：把「名次 + 昵称 + 颜色 + 节数 + 是否复活中」这一屏能读懂的五行信息从世界快照里摘出来，UI 不碰规则对象。
    /// </summary>
    public struct HudRow
    {
        /// <summary>名次 1..8（按结束 / 当前长度排，1 = 最长）。</summary>
        public int Rank;

        /// <summary>世界内唯一 id（0..7），按 id 取位置 / 高亮时用。</summary>
        public int Id;

        /// <summary>昵称：你 / 玩家 2 / AI 1..AI 7。</summary>
        public string Name;

        /// <summary>该蛇主色（玩家渐变的主色，AI 单色）。</summary>
        public Color Color;

        /// <summary>当前节数；死亡期间恒为 0（身体已清空），界面显示「复活中」。</summary>
        public int Length;

        /// <summary>本局峰值节数（结算「最长」用）。</summary>
        public int PeakLength;

        /// <summary>本局击杀次数（全部击杀：侧撞、围杀、正面吞并都算）。界面不展示，只做统计。</summary>
        public int Kills;

        /// <summary>本局正面吞并次数（头撞头且长短分明）；界面若展示「吞并 / 吞 N」，读的是它。</summary>
        public int Swallows;

        /// <summary>本局死亡次数（结算自己那一格的「死 M」）。</summary>
        public int Deaths;

        /// <summary>是否存活。false 时榜单显示「复活中」并压暗。</summary>
        public bool Alive;

        /// <summary>是否真人玩家（双人模式下两人都算，配色与「你」标签按 PlayerIndex 区分）。</summary>
        public bool IsPlayer;

        /// <summary>真人序号：0 = 1P、1 = 2P，AI 为 -1。</summary>
        public int PlayerIndex;

        /// <summary>复活倒计时剩余秒数（死亡期间 &gt; 0）。</summary>
        public float RespawnLeftSec;

        /// <summary>是否处于静止保护期（HUD 可以显示「待命」）。</summary>
        public bool Frozen;

        /// <summary>蛇头位置（模拟坐标，小地图画点用）。</summary>
        public Vector2 Position;

        /// <summary>AI 性格标签（冒险 / 畏强 / 贪吃 / 好斗 / 稳健）；玩家为空串。</summary>
        public string Style;
    }
}
