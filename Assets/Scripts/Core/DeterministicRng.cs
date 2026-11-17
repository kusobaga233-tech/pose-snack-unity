using System.Collections.Generic;

namespace PoseSnake.Core
{
    /// <summary>
    /// 一条独立的 xorshift32 随机流（与 game.js 的 roundRandom / powerupRandom 完全同算法）。
    /// 玩法职责：所有可复现随机数的唯一来源；禁止在任何模块里使用 UnityEngine.Random / System.Random。
    /// 为什么必须分多条流：所有统计对照都在页面加载前锁定随机流，多消耗一次随机就会让整条轨迹分叉。
    /// </summary>
    public sealed class DeterministicRng
    {
        private const uint DefaultNonZeroState = 0x9E3779B9u;

        private uint _state;
        private uint _seed;

        public DeterministicRng(uint seed)
        {
            Seed = seed;
        }

        /// <summary>
        /// 初始种子。写入等价于重新播种（状态回到种子处），读到的始终是"这一局的种子"而不是当前状态。
        /// </summary>
        public uint Seed
        {
            get { return _seed; }
            set
            {
                _seed = value;
                // xorshift 的 0 是吸收态（永远产出 0），这里换成黄金比例常数，保证流不会死。
                _state = value == 0u ? DefaultNonZeroState : value;
            }
        }

        /// <summary>当前内部状态（做录像 / 快照回放时用它恢复流的位置）。</summary>
        public uint State
        {
            get { return _state; }
        }

        /// <summary>直接恢复内部状态（回放用；不要用它代替 Seed 做「换一局」）。</summary>
        public void RestoreState(uint state)
        {
            _state = state == 0u ? DefaultNonZeroState : state;
        }

        /// <summary>前进一格并返回 32 位原始值（xorshift32：x ^= x&lt;&lt;13; x ^= x&gt;&gt;17; x ^= x&lt;&lt;5）。</summary>
        public uint NextUInt()
        {
            unchecked
            {
                uint x = _state;
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                _state = x;
                return x;
            }
        }

        /// <summary>[0, 1) 均匀分布。用 double 参与除法，与 JS 的 state / 2^32 逐位等价。</summary>
        public float NextFloat()
        {
            return (float)(NextUInt() / 4294967296.0);
        }

        /// <summary>[min, max) 区间的浮点数（原型 randRange(a, b) 的等价物）。</summary>
        public float NextRange(float min, float max)
        {
            return min + NextFloat() * (max - min);
        }

        /// <summary>[minInclusive, maxExclusive) 区间的整数；maxExclusive ≤ minInclusive 时返回 minInclusive。</summary>
        public int NextInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            int span = maxExclusive - minInclusive;
            return minInclusive + (int)(NextUInt() % (uint)span);
        }

        /// <summary>以 probability 概率返回 true（probability ≤ 0 恒 false，≥ 1 恒 true）。</summary>
        public bool Chance(float probability)
        {
            if (probability <= 0f) return false;
            if (probability >= 1f) return true;
            return NextFloat() < probability;
        }

        /// <summary>从数组里等概率取一个（原型 pick(arr) 的等价物，但只消耗本流，不碰全局随机）。</summary>
        public T Pick<T>(IList<T> items)
        {
            if (items == null || items.Count == 0) return default(T);
            return items[NextInt(0, items.Count)];
        }
    }

    /// <summary>
    /// 三条互不干扰的随机流：食物 / 道具 / 单局。
    /// 玩法职责：把"哪条流负责哪类随机"钉死 —— 新增消耗只能加在自己那条流上，否则既有回归全部失准。
    /// </summary>
    public static class RngStreams
    {
        /// <summary>道具流种子（与 game.js 的 powerupRnd 一致，保证道具分布可对照）。</summary>
        public const uint PowerupSeed = 0x9E3779B9u;

        /// <summary>单局流种子（与 game.js 的 roundRnd 一致；每局再按局序号异或派生）。</summary>
        public const uint RoundSeed = 0x51ED270Bu;

        /// <summary>
        /// 食物流种子。原型用 Math.random 生成食物，这里给固定种子：先保证"同种子可复现"，
        /// 再谈与原型逐位一致（做不到，也不该为了它继续用不可复现的全局随机）。
        /// </summary>
        public const uint FoodSeed = 0x2545F491u;

        private static readonly DeterministicRng _food = new DeterministicRng(FoodSeed);
        private static readonly DeterministicRng _powerup = new DeterministicRng(PowerupSeed);
        private static readonly DeterministicRng _round = new DeterministicRng(RoundSeed);

        /// <summary>食物：数量补充、位置、金果判定、颜色 / 表情、死亡散落。</summary>
        public static DeterministicRng Food { get { return _food; } }

        /// <summary>道具：位置、类型、图标种子。绝不消耗到食物流或单局流。</summary>
        public static DeterministicRng Powerup { get { return _powerup; } }

        /// <summary>单局：AI 风格洗牌、NPC 蛇头造型洗牌、复活点/出生朝向等开局随机。</summary>
        public static DeterministicRng Round { get { return _round; } }

        /// <summary>
        /// 第 roundIndex 局的单局流种子：RoundSeed ^ (roundIndex × 2654435761)（32 位回绕，等价 JS 的 Math.imul）。
        /// 同一局序号可完整复现，换一局组合必然不同。
        /// </summary>
        public static uint RoundSeedFor(int roundIndex)
        {
            unchecked
            {
                return RoundSeed ^ ((uint)roundIndex * 2654435761u);
            }
        }

        /// <summary>
        /// 重新播种三条流（测试 / 录像入口）。baseSeed = 0 表示用各自的内置默认种子。
        /// 单局流的播种为 RoundSeedFor(roundIndex)，保证"第 N 局"的种子固定。
        /// </summary>
        public static void Reset(uint baseSeed, int roundIndex)
        {
            if (baseSeed == 0u)
            {
                _food.Seed = FoodSeed;
                _powerup.Seed = PowerupSeed;
            }
            else
            {
                // 三条流从同一种子派生但互不相同，避免"同一串随机被用两遍"
                unchecked
                {
                    _food.Seed = baseSeed ^ 0x85EBCA6Bu;
                    _powerup.Seed = baseSeed ^ 0xC2B2AE35u;
                }
            }
            _round.Seed = baseSeed == 0u ? RoundSeedFor(roundIndex) : (baseSeed ^ RoundSeedFor(roundIndex));
        }
    }
}
