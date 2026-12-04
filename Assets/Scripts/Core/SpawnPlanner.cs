using PoseSnake.Config;
using UnityEngine;

namespace PoseSnake.Core
{
    /// <summary>
    /// 出生朝向规划器（game.js 第 262~265 行 inwardHeading）。
    /// 玩法职责：只回答"朝哪个方向才不朝墙外飞"；出生 / 复活选点已迁到 Core/GameWorld.cs 的
    /// <c>RespawnPlanner</c>（避全身 ≥900、无解取网格最远点），本类不再挑位置。
    /// 随机全部走单局随机流（DeterministicRng），不许 UnityEngine.Random，否则同一局序号无法复现。
    /// </summary>
    public sealed class SpawnPlanner
    {
        private readonly DeterministicRng _rng;

        /// <summary>必须注入单局随机流（RngStreams.Round 同一条）：朝向也算"每局变量"。</summary>
        public SpawnPlanner(DeterministicRng rng)
        {
            if (rng == null) throw new System.ArgumentNullException("rng");
            _rng = rng;
        }

        /// <summary>
        /// 朝世界中心的朝向 ±0.85 弧度（GDD 3.3 / 3.11）：避免一出生就贴着墙往外冲。
        /// 返回值已规范到 (-PI, PI]，调用方可以直接塞进 ISnake.Reset。
        /// </summary>
        public float InwardHeading(float x, float y)
        {
            Vector2 center = GameConfig.World.Center;
            float toCenter = Mathf.Atan2(center.y - y, center.x - x);
            float jitter = _rng.NextRange(-WorldConstants.InwardHeadingJitterRad, WorldConstants.InwardHeadingJitterRad);
            return MathUtil.NormAngle(toCenter + jitter);
        }

        /// <summary>同上，按位置向量取朝向。</summary>
        public float InwardHeading(Vector2 pos)
        {
            return InwardHeading(pos.x, pos.y);
        }
    }
}
