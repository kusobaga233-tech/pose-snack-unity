using System.Collections.Generic;
using PoseSnake.Config;
using UnityEngine;

namespace PoseSnake.Core
{
    /// <summary>
    /// 出生点 / 复活点规划器（game.js 第 262~265 行 inwardHeading、第 1149~1174 行 spawnPoint）。
    /// 玩法职责：每局与每次复活都回答两个问题 —— "把人放在哪最不容易一出生就撞人" 与 "朝哪个方向才不朝墙外飞"；
    /// 随机全部走单局随机流（DeterministicRng），不许 UnityEngine.Random，否则同一局序号无法复现。
    /// </summary>
    public sealed class SpawnPlanner
    {
        private readonly DeterministicRng _rng;

        /// <summary>必须注入单局随机流（RngStreams.Round 同一条）：出生点与朝向都算"每局变量"。</summary>
        public SpawnPlanner(DeterministicRng rng)
        {
            if (rng == null) throw new System.ArgumentNullException("rng");
            _rng = rng;
        }

        /// <summary>
        /// 找一个离所有活蛇都 ≥ minDist 的出生点：世界边界内缩 SpawnMargin(280)，最多试 SpawnTries(50) 次，
        /// 50 次都失败就退回世界中心 ±300（再夹回边界内），保证永远返回一个合法位置。
        /// 调用时"要先出生一条蛇，后算下一条"（原型注释：s.reset() 之后 alive 才为 true），
        /// 所以死蛇 / 长度 0 的蛇不参与避让。
        /// </summary>
        public Vector2 SpawnPoint(IReadOnlyList<ISnake> snakes, float minDist)
        {
            if (!(minDist > 0f)) minDist = 0f;   // 负值 / NaN 一律当"不要求距离"
            float minD2 = minDist * minDist;
            float m = WorldConstants.SpawnMargin;
            float w = GameConfig.World.Width;
            float h = GameConfig.World.Height;

            for (int t = 0; t < WorldConstants.SpawnTries; t++)
            {
                float x = _rng.NextRange(m, w - m);
                float y = _rng.NextRange(m, h - m);

                bool ok = true;
                if (snakes != null)
                {
                    for (int i = 0; i < snakes.Count; i++)
                    {
                        ISnake s = snakes[i];
                        if (s == null || !s.Alive || s.Length <= 0) continue;
                        Vector2 head = s.Head;
                        if (MathUtil.Dist2(x, y, head.x, head.y) < minD2)
                        {
                            ok = false;
                            break;
                        }
                    }
                }
                if (ok) return new Vector2(x, y);
            }

            // 兜底：世界中心附近，再夹回 [280, 世界尺寸 - 280]
            Vector2 center = GameConfig.World.Center;
            float fx = center.x + _rng.NextRange(-WorldConstants.SpawnFallbackRange, WorldConstants.SpawnFallbackRange);
            float fy = center.y + _rng.NextRange(-WorldConstants.SpawnFallbackRange, WorldConstants.SpawnFallbackRange);
            return new Vector2(
                MathUtil.Clamp(fx, m, w - m),
                MathUtil.Clamp(fy, m, h - m));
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
