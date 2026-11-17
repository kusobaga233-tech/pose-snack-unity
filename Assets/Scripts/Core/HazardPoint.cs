namespace PoseSnake.Core
{
    /// <summary>
    /// 一个危险点：某条蛇身体上的采样点（game.js 第 573 行的 {x, y, owner}）。
    /// 玩法职责：给 AI 的前方探路提供「别人的身体 / 蛇头在哪」，同时给食物刷新做「别刷在蛇身上」的判重；
    /// Owner 用来跳过自己（自己的身体交给 AI 的自体避让，不进斥力）。
    /// 全工程只有这一个危险点类型：M3 原先私有的 AiHazardPoint 已并入这里（见 docs/WORLD_NOTES.md 的「跨模块类型统一」）。
    /// </summary>
    public struct HazardPoint
    {
        /// <summary>模拟坐标 X（世界像素，y 轴向下）。</summary>
        public float X;

        /// <summary>模拟坐标 Y（世界像素，y 轴向下）。</summary>
        public float Y;

        /// <summary>这个点属于哪条蛇；世界层允许给 null（此时一律按"别人"处理，畏强风格拿不到长度比较）。</summary>
        public ISnake Owner;

        /// <summary>按世界层采样顺序构造（每 2 节一个点，含第 0 节头部）。</summary>
        public HazardPoint(float x, float y, ISnake owner)
        {
            X = x;
            Y = y;
            Owner = owner;
        }

        /// <summary>位置（模拟坐标，y 轴向下）。</summary>
        public UnityEngine.Vector2 Pos
        {
            get { return new UnityEngine.Vector2(X, Y); }
        }
    }
}
