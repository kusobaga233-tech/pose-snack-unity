using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;

namespace PoseSnake.Core
{
    /// <summary>
    /// 一个场上道具的只读数据。
    /// 玩法职责：把"位置、类型、图标半径、配色与标签、表现用种子"交给表现层；拾取规则由世界层用蛇身半径 + Powerups.PickupRadius 判定。
    /// </summary>
    public struct PowerupEntry
    {
        /// <summary>唯一 id（表现层做"被拿走了"扩散环时可以对上号）。</summary>
        public int Id;

        public float X;
        public float Y;

        /// <summary>图标半径（Powerups.Radius，纯表现；拾取判定不看它）。</summary>
        public float Radius;

        /// <summary>道具类型。</summary>
        public PowerupType Type;

        /// <summary>配色（#RRGGBB）：加速 #FFD93D、磁铁 #5BC8FF。</summary>
        public string Color;

        /// <summary>中文标签（"加速" / "磁铁"），飘字用。</summary>
        public string Label;

        /// <summary>本次拾取生效的持续秒数（加速 5 / 磁铁 10），飘字"加速 5s"直接取它。</summary>
        public float DurationSec;

        /// <summary>表现层旋转相位种子（0~100），不影响判定。</summary>
        public float Seed;

        /// <summary>位置（模拟坐标，y 轴向下）。</summary>
        public Vector2 Pos
        {
            get { return new Vector2(X, Y); }
        }
    }

    /// <summary>
    /// 道具池：场上目标 9 个、被拿走后隔 5 秒补一个、优先补场上较少的那一类，全场（含 AI）都能拾取。
    /// 玩法职责：道具的刷新节奏与拾取判定；加速 / 磁铁的数值效果由蛇实体（增益计时）与世界层（磁铁拉食物）分别落实。
    /// </summary>
    public sealed class PowerupField
    {
        /// <summary>刷新尝试次数：12 次都找不到远离所有蛇头的位置就放宽距离要求（原型同款）。</summary>
        private const int SpawnTries = 12;

        private readonly List<PowerupEntry> _items;
        private readonly DeterministicRng _rng;
        private readonly int[] _typeCounts = new int[GameConfig.Powerups.TypeCount];
        private float _spawnTimer;
        private int _nextId = 1;

        /// <summary>只读视图（表现层遍历画图标）。</summary>
        public IReadOnlyList<PowerupEntry> Items
        {
            get { return _items; }
        }

        /// <summary>当前场上道具数（被拿走后会短暂低于目标量）。</summary>
        public int Count
        {
            get { return _items.Count; }
        }

        /// <summary>距离补下一个道具还剩多少秒（真实时间，暂停时冻结）。</summary>
        public float SpawnCountdown
        {
            get { return _spawnTimer; }
        }

        /// <summary>必须注入道具流（RngStreams.Powerup）：位置 / 类型 / 图标种子都在这条流上，绝不消耗食物流或单局流。</summary>
        public PowerupField(DeterministicRng rng)
        {
            _rng = rng;
            _items = new List<PowerupEntry>(GameConfig.Powerups.TargetCount + 2);
        }

        /// <summary>清空并把补位倒计时重置为 SpawnSec（重开一局：开局直接铺满，开局后第一次补位仍等满 5 秒）。</summary>
        public void Reset()
        {
            _items.Clear();
            _spawnTimer = GameConfig.Powerups.SpawnSec;
        }

        /// <summary>开局铺满 TargetCount 个（Powerups.Enabled = false 时一个都不铺，现场 A/B 对照用）。</summary>
        public void FillInitial(IReadOnlyList<ISnake> snakes)
        {
            if (!GameConfig.Powerups.Enabled) return;
            for (int i = 0; i < GameConfig.Powerups.TargetCount; i++) _items.Add(SpawnRandom(snakes));
        }

        /// <summary>
        /// 维持总量（真实时间）：满员时把倒计时压回 SpawnSec，不满则每 SpawnSec 秒补一个。
        /// 补位优先选场上数量较少的那一类，保证所有道具都能见到。
        /// </summary>
        public void Ensure(float realDt, IReadOnlyList<ISnake> snakes)
        {
            if (!GameConfig.Powerups.Enabled) return;

            if (_items.Count >= GameConfig.Powerups.TargetCount)
            {
                _spawnTimer = GameConfig.Powerups.SpawnSec;
                return;
            }

            _spawnTimer -= realDt;
            if (_spawnTimer > 0f) return;
            _spawnTimer = GameConfig.Powerups.SpawnSec;
            _items.Add(SpawnRandom(snakes));
        }

        /// <summary>
        /// 拾取判定：蛇头进入「蛇身半径 + Powerups.PickupRadius」就吃到（大蛇的嘴更宽）。
        /// 静止保护期不拾取；一条蛇一帧最多吃一个（重叠道具不会被一次吞掉）；AI 同样可以拾取。
        /// 命中会直接调用 ISnake.ApplyBuff（同类只刷新时长，不叠乘）。
        /// </summary>
        public bool TryCollect(ISnake snake, out PowerupEntry picked)
        {
            picked = default(PowerupEntry);
            if (!GameConfig.Powerups.Enabled || _items.Count == 0) return false;
            if (!snake.Alive || snake.Frozen) return false;
            if (!snake.IsPlayer && !GameConfig.Powerups.AiCanPickup) return false;

            float hit = snake.Radius + GameConfig.Powerups.PickupRadius;
            float hit2 = hit * hit;
            Vector2 h = snake.Head;

            for (int i = _items.Count - 1; i >= 0; i--)
            {
                PowerupEntry p = _items[i];
                if (MathUtil.Dist2(h.x, h.y, p.X, p.Y) > hit2) continue;

                snake.ApplyBuff(p.Type, p.DurationSec);
                picked = p;
                // 尾元素填补删除：倒序遍历保证不会漏掉换过来的那个
                _items[i] = _items[_items.Count - 1];
                _items.RemoveAt(_items.Count - 1);
                return true;
            }
            return false;
        }

        /// <summary>调试 / 自动化入口：在指定位置放一个指定类型的道具。</summary>
        public PowerupEntry SpawnAt(PowerupType type, float x, float y)
        {
            PowerupEntry p = MakeEntry(type, x, y);
            _items.Add(p);
            return p;
        }

        /// <summary>随机造一个：先定类型（优先补较少的一类），再找位置，最后抽图标种子。</summary>
        private PowerupEntry SpawnRandom(IReadOnlyList<ISnake> snakes)
        {
            PowerupType type = PickType();
            Vector2 pos = RandomPosition(snakes);
            return MakeEntry(type, pos.x, pos.y);
        }

        /// <summary>在场数量最少的类里均匀抽签。所有类型都由一条独立的道具随机流抽出。</summary>
        private PowerupType PickType()
        {
            System.Array.Clear(_typeCounts, 0, _typeCounts.Length);
            for (int i = 0; i < _items.Count; i++) _typeCounts[(int)_items[i].Type]++;
            int min = int.MaxValue;
            int ties = 0;
            for (int i = 0; i < _typeCounts.Length; i++)
            {
                int count = _typeCounts[i];
                if (count < min) { min = count; ties = 1; }
                else if (count == min) ties++;
            }
            int pick = ties > 1 ? Mathf.Min(ties - 1, (int)(_rng.NextFloat() * ties)) : 0;
            for (int i = 0; i < _typeCounts.Length; i++)
            {
                if (_typeCounts[i] == min && pick-- == 0) return (PowerupType)i;
            }
            throw new System.InvalidOperationException("Powerup pool has no types.");
        }
        /// <summary>刷新位置：离边界至少 SpawnMargin、离所有蛇头至少 MinDistFromSnake，12 次失败就放宽距离要求。</summary>
        private Vector2 RandomPosition(IReadOnlyList<ISnake> snakes)
        {
            float m = GameConfig.Powerups.SpawnMargin;
            float minD2 = GameConfig.Powerups.MinDistFromSnake * GameConfig.Powerups.MinDistFromSnake;

            for (int t = 0; t < SpawnTries; t++)
            {
                float x = _rng.NextRange(m, GameConfig.World.Width - m);
                float y = _rng.NextRange(m, GameConfig.World.Height - m);
                bool ok = true;
                if (snakes != null)
                {
                    for (int i = 0; i < snakes.Count; i++)
                    {
                        ISnake s = snakes[i];
                        if (!s.Alive) continue;
                        Vector2 h = s.Head;
                        if (MathUtil.Dist2(x, y, h.x, h.y) < minD2)
                        {
                            ok = false;
                            break;
                        }
                    }
                }
                if (ok) return new Vector2(x, y);
            }

            return new Vector2(
                _rng.NextRange(m, GameConfig.World.Width - m),
                _rng.NextRange(m, GameConfig.World.Height - m));
        }

        /// <summary>造一个道具对象：配色 / 标签 / 时长按类型读配置，最后抽图标种子（与原型 makePowerup 消耗顺序一致）。</summary>
        private PowerupEntry MakeEntry(PowerupType type, float x, float y)
        {
            PowerupEntry p;
            p.Id = _nextId++;
            p.X = x;
            p.Y = y;
            p.Type = type;
            p.Radius = GameConfig.Powerups.Radius;
            switch (type)
            {
                case PowerupType.Boost:
                    p.Color = GameConfig.Powerups.Boost.Color;
                    p.Label = GameConfig.Powerups.Boost.Label;
                    p.DurationSec = GameConfig.Powerups.Boost.DurationSec;
                    break;
                case PowerupType.Magnet:
                    p.Color = GameConfig.Powerups.Magnet.Color;
                    p.Label = GameConfig.Powerups.Magnet.Label;
                    p.DurationSec = GameConfig.Powerups.Magnet.DurationSec;
                    break;
                case PowerupType.Shield:
                    p.Color = GameConfig.Powerups.Shield.Color;
                    p.Label = GameConfig.Powerups.Shield.Label;
                    p.DurationSec = GameConfig.Powerups.Shield.DurationSec;
                    break;
                case PowerupType.LightBody:
                    p.Color = GameConfig.Powerups.LightBody.Color;
                    p.Label = GameConfig.Powerups.LightBody.Label;
                    p.DurationSec = GameConfig.Powerups.LightBody.DurationSec;
                    break;
                case PowerupType.SharpTurn:
                    p.Color = GameConfig.Powerups.SharpTurn.Color;
                    p.Label = GameConfig.Powerups.SharpTurn.Label;
                    p.DurationSec = GameConfig.Powerups.SharpTurn.DurationSec;
                    break;
                case PowerupType.Gluttony:
                    p.Color = GameConfig.Powerups.Gluttony.Color;
                    p.Label = GameConfig.Powerups.Gluttony.Label;
                    p.DurationSec = GameConfig.Powerups.Gluttony.DurationSec;
                    break;
                case PowerupType.PoisonSpike:
                    p.Color = GameConfig.Powerups.PoisonSpike.Color;
                    p.Label = GameConfig.Powerups.PoisonSpike.Label;
                    p.DurationSec = GameConfig.Powerups.PoisonSpike.DurationSec;
                    break;
                case PowerupType.Repulsion:
                    p.Color = GameConfig.Powerups.Repulsion.Color;
                    p.Label = GameConfig.Powerups.Repulsion.Label;
                    p.DurationSec = GameConfig.Powerups.Repulsion.DurationSec;
                    break;
                default: throw new System.ArgumentOutOfRangeException("type");
            }
            p.Seed = _rng.NextFloat() * 100f;
            return p;
        }
    }
}
