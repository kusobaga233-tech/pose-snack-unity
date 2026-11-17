using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;

namespace PoseSnake.Core
{
    /// <summary>
    /// 一颗场上食物的只读数据（普通豆 / 金果 / 阵亡散落）。
    /// 玩法职责：把"位置、半径、是不是金果、颜色与表情、表现用种子"交给 AI 与表现层；规则侧用 Id 认身份（结构体不可按引用比较）。
    /// </summary>
    public struct FoodEntry
    {
        /// <summary>
        /// 本次刷新唯一 id（散落食物同样分配）。**创建时单调递增**（FoodField._nextId++），因此它同时是
        /// "食物出生顺序"的唯一稳定排序键：AI 的食物黑名单按它比对，不要缓存下标（列表用尾元素填补删除，下标会变）；
        /// 表现层的绘制顺序也按它升序排（见 ArenaRenderer.DrawFoods）—— 按下标画的话，
        /// 一次"尾元素填补"删除就会把两颗食物的前后层次换掉，真机表现就是"表情道具一直在刷新层级"。
        /// </summary>
        public int Id;

        public float X;
        public float Y;

        /// <summary>半径（普通 24，金果 24 × 1.22）。吃判定用它乘 Food.EatPadding。</summary>
        public float R;

        /// <summary>是否金果：+3 节、固定金色 + wide 表情、半径 ×1.22。</summary>
        public bool Big;

        /// <summary>是否由蛇尸散落而来（颜色沿用该蛇本色，表现层可据此走"尸体豆"样式）。</summary>
        public bool Scattered;

        /// <summary>颜色（#RRGGBB）：普通豆从 Palette.FoodColors 随机，金果固定 Palette.BigFoodColor，散落沿用死者本色。</summary>
        public string Color;

        /// <summary>表情 key：happy / wink / wide / tongue / sleepy（金果固定 wide）。</summary>
        public string Face;

        /// <summary>表现层摆动 / 闪烁相位种子（0~100），只影响长相，不影响任何判定。</summary>
        public float Seed;

        /// <summary>位置（模拟坐标，y 轴向下）。</summary>
        public Vector2 Pos
        {
            get { return new Vector2(X, Y); }
        }
    }

    /// <summary>
    /// 食物池：场上恒定 195 颗、每 0.2 秒最多补一批 8 颗、超过 195+70 才清理离玩家最远的一颗，以及蛇尸散落（≤64 颗）。
    /// 玩法职责：食物的数量、位置、金果判定与"缺口存续"节奏；不判定谁吃到了（那是世界层按蛇头半径做的），只负责命中后的移除与补位。
    /// **顺序契约（表现层依赖它）**：池子的先后顺序是"实现细节"，可以随时被尾元素填补打乱；
    /// 唯一稳定的次序是 <see cref="FoodEntry.Id"/> 的升序（= 出生顺序）。任何"要按稳定顺序画 / 按稳定顺序播特效"的地方
    /// 都必须按 Id 排，不能按下标 —— 否则一次吃食 / 清理就会让同一堆图元的层叠关系跳一下。
    /// 池子本身不做排序：排序只发生在表现层的复用下标缓冲里（<see cref="ArenaRenderer.DrawFoods"/>），世界层零成本。
    /// </summary>
    public sealed class FoodField
    {
        /// <summary>吃判定的包围盒预筛：原型用固定 90，而最大吃判定半径（大蛇 44 + 金果 29.28 × 0.82）约 68，等价且便宜。</summary>
        private const float EatBboxPad = 90f;

        /// <summary>磁铁吸附的保底速度系数：边缘食物也至少以 55% 的吸附速度飘过来（原型 applyMagnets 的 0.55 + 0.45）。</summary>
        private const float MagnetMinSpeedFactor = 0.55f;

        private readonly List<FoodEntry> _items;
        private readonly DeterministicRng _rng;
        private bool[] _claimed;
        private float _spawnCd;
        private int _nextId = 1;

        /// <summary>只读视图（AI 与表现层每帧遍历；结构体是拷贝，改不了池子）。</summary>
        public IReadOnlyList<FoodEntry> Items
        {
            get { return _items; }
        }

        /// <summary>当前场上食物数（正常应稳定在 195 附近，散落时短暂超过）。</summary>
        public int Count
        {
            get { return _items.Count; }
        }

        /// <summary>距离下一批补充冷却还剩多少秒（真实时间）。</summary>
        public float SpawnCooldownLeft
        {
            get { return _spawnCd; }
        }

        /// <summary>必须注入食物流（RngStreams.Food）：位置 / 金果 / 颜色 / 表情 / 散落都在这一条流上，禁止内部自建随机。</summary>
        public FoodField(DeterministicRng rng)
        {
            _rng = rng;
            _items = new List<FoodEntry>(GameConfig.Food.TargetCount + GameConfig.Food.TrimExtra + GameConfig.Food.ScatterMax);
            _claimed = new bool[0];
        }

        /// <summary>清空并回到"下一批可以立刻补"的状态（重开一局）。</summary>
        public void Reset()
        {
            _items.Clear();
            _spawnCd = 0f;
        }

        /// <summary>
        /// 开局铺满 TargetCount 颗。
        /// 与原型的一处有意差异：原型在重建危险点表之前铺食物，等于用上一局的蛇身位置做避让（首局完全不避让）；
        /// 这里要求调用方先 RebuildHazards 再铺，按"刷新时离蛇身至少 70"的规则本意执行。
        /// </summary>
        public void FillInitial(IReadOnlyList<HazardPoint> hazards)
        {
            for (int i = 0; i < GameConfig.Food.TargetCount; i++) _items.Add(SpawnRandom(hazards));
            // 开局是满的，冷却归零：第一处缺口出现时可以立刻补一批
            _spawnCd = 0f;
        }

        /// <summary>
        /// 维持总量（真实时间）：缺口存在时每 SpawnCooldownSec 秒补一批、一批最多 SpawnPerFrame 颗；
        /// 超过 TargetCount + TrimExtra 才清理，一次清一颗离 focus 最远的（优先视野外的）。
        /// 冷却每帧都走（哪怕这帧不缺口），归零后下一次缺口能立刻补，不会被白等。
        /// </summary>
        public void Ensure(float realDt, Vector2 focus, IReadOnlyList<HazardPoint> hazards)
        {
            _spawnCd = Mathf.Max(0f, _spawnCd - realDt);

            if (_items.Count < GameConfig.Food.TargetCount)
            {
                if (_spawnCd > 0f) return;
                int n = Mathf.Min(GameConfig.Food.SpawnPerFrame, GameConfig.Food.TargetCount - _items.Count);
                for (int i = 0; i < n; i++) _items.Add(SpawnRandom(hazards));
                _spawnCd = GameConfig.Food.SpawnCooldownSec;
                return;
            }

            if (_items.Count > GameConfig.Food.TargetCount + GameConfig.Food.TrimExtra) TrimFarthest(focus);
        }

        /// <summary>
        /// 收集某个蛇头这一帧吃到的全部食物（吃判定 = 蛇身半径 + 食物半径 × Food.EatPadding，带 90 包围盒预筛）。
        /// 会被吃掉的从池里按"尾元素填补"移除；一帧可以吃到多颗（磁铁把一串食物吸到嘴边时）。
        /// </summary>
        public void CollectEaten(Vector2 head, float snakeRadius, List<FoodEntry> eatenOut)
        {
            eatenOut.Clear();
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                FoodEntry f = _items[i];
                if (Mathf.Abs(f.X - head.x) > EatBboxPad || Mathf.Abs(f.Y - head.y) > EatBboxPad) continue;
                float hitR = snakeRadius + f.R * GameConfig.Food.EatPadding;
                if (MathUtil.Dist2(head.x, head.y, f.X, f.Y) > hitR * hitR) continue;

                eatenOut.Add(f);
                // 尾元素填补删除：**下标顺序会被打乱**，所以 Id 才是唯一的稳定身份 / 排序键
                _items[i] = _items[_items.Count - 1];
                _items.RemoveAt(_items.Count - 1);
            }
        }

        /// <summary>
        /// 蛇尸散落成食物：按上限 ScatterMax（64）均匀采样（步长 = ceil(点数 / 64)），颜色沿用该蛇本色。
        /// 调用方必须传入死亡瞬间的身体点（ISnake.Kill 会清空身体），并且这些点也用于死亡特效。
        /// </summary>
        public void ScatterBody(IReadOnlyList<Vector2> bodyPoints, string color)
        {
            int n = bodyPoints.Count;
            if (n <= 0) return;
            int step = Mathf.Max(1, Mathf.CeilToInt((float)n / GameConfig.Food.ScatterMax));
            for (int i = 0; i < n; i += step)
            {
                Vector2 p = bodyPoints[i];
                _items.Add(MakeEntry(p.x, p.y, false, color, true));
            }
        }

        /// <summary>
        /// 开始这一帧的磁铁吸附：清空"本帧已被认领"标记，保证一颗食物一帧只被一条蛇的磁铁拉（两条磁铁不会左右拉扯）。
        /// </summary>
        public void BeginMagnetFrame()
        {
            int n = _items.Count;
            if (_claimed.Length < n) _claimed = new bool[n];
            for (int i = 0; i < n; i++) _claimed[i] = false;
        }

        /// <summary>
        /// 把第 index 颗食物朝蛇头拉一步（用物理 dt，顿帧时食物与蛇一起慢下来）。
        /// 速度 = PullSpeed × (0.55 + 0.45 × (1 - 距离 / 半径))：越近越快，边缘也有 55% 保底。
        /// 返回是否真的认领并推动了它。
        /// </summary>
        public bool TryMagnetPull(int index, Vector2 head, float radius, float pullSpeed, float dt)
        {
            if (index < 0 || index >= _items.Count) return false;
            if (_claimed[index]) return false;

            FoodEntry f = _items[index];
            float dx = head.x - f.X;
            float dy = head.y - f.Y;
            float d2 = dx * dx + dy * dy;
            if (d2 > radius * radius || d2 < 1f) return false;

            _claimed[index] = true;
            float d = Mathf.Sqrt(d2);
            float speed = pullSpeed * (MagnetMinSpeedFactor + (1f - MagnetMinSpeedFactor) * (1f - d / radius));
            float step = Mathf.Min(d, speed * dt);
            f.X += (dx / d) * step;
            f.Y += (dy / d) * step;
            _items[index] = f;
            return true;
        }

        /// <summary>调试 / 自动化入口：在指定位置直接放一颗食物（金果判定照常按概率）。</summary>
        public FoodEntry SpawnAt(float x, float y, bool big, string color)
        {
            FoodEntry f = MakeEntry(x, y, big, color, false);
            _items.Add(f);
            return f;
        }

        /// <summary>随机取一个位置造一颗普通 / 金果（10 次尝试避开蛇身，失败就直接随便放，反正会被吃掉）。</summary>
        private FoodEntry SpawnRandom(IReadOnlyList<HazardPoint> hazards)
        {
            float m = GameConfig.Food.SpawnMargin;
            float minD2 = GameConfig.Food.MinDistFromSnake * GameConfig.Food.MinDistFromSnake;

            for (int t = 0; t < 10; t++)
            {
                float x = _rng.NextRange(m, GameConfig.World.Width - m);
                float y = _rng.NextRange(m, GameConfig.World.Height - m);
                bool ok = true;
                if (hazards != null)
                {
                    for (int i = 0; i < hazards.Count; i++)
                    {
                        HazardPoint hz = hazards[i];
                        if (MathUtil.Dist2(x, y, hz.X, hz.Y) < minD2)
                        {
                            ok = false;
                            break;
                        }
                    }
                }
                if (ok) return MakeEntry(x, y, _rng.Chance(GameConfig.Food.BigChance), null, false);
            }

            return MakeEntry(
                _rng.NextRange(m, GameConfig.World.Width - m),
                _rng.NextRange(m, GameConfig.World.Height - m),
                false, null, false);
        }

        /// <summary>
        /// 造一颗食物。随机消耗顺序与原型 makeFood 的对象字面量求值顺序一致（颜色 → 表情 → 种子），
        /// 金果不消耗颜色 / 表情两次抽取（原型对金果走的是常量分支）。
        /// </summary>
        private FoodEntry MakeEntry(float x, float y, bool big, string color, bool scattered)
        {
            FoodEntry f;
            f.Id = _nextId++;
            f.X = x;
            f.Y = y;
            f.Big = big;
            f.Scattered = scattered;
            f.R = GameConfig.Food.Radius * (big ? GameConfig.Palette.BigFoodRadiusMul : 1f);
            f.Color = string.IsNullOrEmpty(color)
                ? (big ? GameConfig.Palette.BigFoodColor : _rng.Pick(GameConfig.Palette.FoodColors))
                : color;
            f.Face = big ? "wide" : _rng.Pick(GameConfig.Palette.FoodFaces);
            f.Seed = _rng.NextFloat() * 100f;
            return f;
        }

        /// <summary>清理一颗离 focus（玩家蛇头 / 相机注视点）最远的食物。</summary>
        private void TrimFarthest(Vector2 focus)
        {
            int farIdx = -1;
            float farD2 = -1f;
            for (int i = 0; i < _items.Count; i++)
            {
                FoodEntry f = _items[i];
                float d2 = MathUtil.Dist2(f.X, f.Y, focus.x, focus.y);
                if (d2 > farD2)
                {
                    farD2 = d2;
                    farIdx = i;
                }
            }
            if (farIdx < 0) return;
            _items[farIdx] = _items[_items.Count - 1];
            _items.RemoveAt(_items.Count - 1);
        }
    }
}
