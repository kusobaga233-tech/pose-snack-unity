using System.Collections.Generic;
using PoseSnake.Ai;
using PoseSnake.Config;
using PoseSnake.Input;
using PoseSnake.Presentation;
using UnityEngine;
// 风格类型是 GameConfig 的嵌套类（config.js 的 CONFIG.ai.styles.pool 项），别名只为少写一截限定名
using AiStyle = PoseSnake.Config.GameConfig.AiStyle;

namespace PoseSnake.Core
{
    /// <summary>
    /// 世界与单局规则的唯一实体：把 Snake / FoodField / PowerupField / RoundClock / CollisionRules / Ranking / Brain
    /// 串成一局能跑的 2 分钟比赛，并实现 IAiWorld 把「AI 能看到的只读世界」喂给 Brain。
    /// 玩法职责：蛇群（1~2 真人 + 补满 8 条）、固定帧序、碰撞后的散落与击杀收益、复活与出生点、食物 / 道具维持、
    /// 120 秒倒计时与结算快照、历史最长长度、每局风格与蛇头洗牌、角色皮肤分配；不读输入设备、不画东西、不管暂停（不调 Tick 即冻结）。
    /// 命名空间仍是 PoseSnake.Core（TECH_DESIGN 8.2 约定 Core/GameWorld.cs）：本文件单向引用 PoseSnake.Ai 的
    /// IAiWorld / Brain，AI 侧只认 IAiWorld、从不反向引用本类，依赖没有闭环（见 docs/WORLD_NOTES.md）。
    /// </summary>
    public sealed class GameWorld : IAiWorld
    {
        // ------------------------------------------------------------------
        // 蛇群与元信息
        // ------------------------------------------------------------------

        /// <summary>场上全部蛇：真人排在前（id 0..n-1），AI 排在后（id n..7）。顺序即 AI 的遍历顺序，不要改。</summary>
        private readonly List<Snake> _snakes = new List<Snake>(GameConfig.Round.TotalPlayers);

        /// <summary>真人蛇（_snakes 的前 _playerCount 条），players[0] 恒为玩家 1。</summary>
        private readonly List<Snake> _players = new List<Snake>(WorldConstants.MaxPlayers);

        /// <summary>AI 大脑，顺序与 _snakes 里的 AI 段一致。</summary>
        private readonly List<Brain> _brains = new List<Brain>(GameConfig.Round.TotalPlayers);

        /// <summary>每条蛇的昵称（ISnake 上没有昵称 / 颜色，展示元信息由世界层持有）。</summary>
        private readonly string[] _snakeNames = new string[GameConfig.Round.TotalPlayers];

        /// <summary>每条蛇的主色（#RRGGBB）：真人取 Round.PlayerColors，AI 取 Palette.AiColors。</summary>
        private readonly string[] _snakeColors = new string[GameConfig.Round.TotalPlayers];

        /// <summary>每局洗牌分到的 NPC 蛇头造型 key（玩家恒 null；开关关闭时全 null）。</summary>
        private readonly string[] _headStyles = new string[GameConfig.Round.TotalPlayers];

        /// <summary>
        /// 每局分到的角色皮肤 id（null = 默认经典）。玩家取设置里选的角色，AI 从目录里洗牌后不重复取；
        /// 与 _headStyles 并行，只用于查询 / 调试 —— 渲染层直接读 Snake.SkinId。
        /// </summary>
        private readonly string[] _skinIds = new string[GameConfig.Round.TotalPlayers];

        /// <summary>每条真人蛇一个相机注视点（双人分屏各跟各的；死亡时停在原地）。</summary>
        private readonly List<Vector2> _camTargets = new List<Vector2>(WorldConstants.MaxPlayers);

        // ------------------------------------------------------------------
        // 零件（全部复用，不每帧 new）
        // ------------------------------------------------------------------

        private readonly FoodField _foods;
        private readonly PowerupField _powerups;
        private readonly RoundClock _clock = new RoundClock();
        private readonly RosterSnapshot _roster;
        private readonly SpawnPlanner _spawner;

        /// <summary>单局随机流：风格 / 蛇头两套洗牌、出生点、复活朝向都走它，每局 Reset 重新播种。</summary>
        private readonly DeterministicRng _roundRng;

        /// <summary>本帧危险点表：每帧 Clear + 复用同一个 List（AI 每帧读它，新 List 会直接变成 GC 压力）。</summary>
        private readonly List<HazardPoint> _hazards = new List<HazardPoint>(GameConfig.Round.TotalPlayers * 64);

        /// <summary>本帧碰撞裁决产出的死亡事件（复用，不每帧分配）。</summary>
        private readonly List<CollisionEvent> _deathEvents = new List<CollisionEvent>(GameConfig.Round.TotalPlayers);

        /// <summary>某个蛇头这一帧吃到的食物（FoodField 填、世界层逐个结算）。</summary>
        private readonly List<FoodEntry> _eatenFood = new List<FoodEntry>(GameConfig.Round.TotalPlayers);

        /// <summary>本帧给表现层的事件表（Boot 每帧消费一次）。</summary>
        private readonly List<WorldEvent> _events = new List<WorldEvent>(GameConfig.Round.TotalPlayers * 4);

        /// <summary>排行榜行对象池：一条蛇一个，跨帧复用（排序只动指针，不产生垃圾）。</summary>
        private readonly Ranking.Row[] _rowBySnake = new Ranking.Row[GameConfig.Round.TotalPlayers];

        /// <summary>已排序的实时榜（Ranking.SortAndRank 原地排序这个 List）。</summary>
        private readonly List<Ranking.Row> _liveRows = new List<Ranking.Row>(GameConfig.Round.TotalPlayers);

        /// <summary>结算快照（深拷贝，活过局内缓冲的复用）。</summary>
        private readonly List<Ranking.Row> _settlement = new List<Ranking.Row>(GameConfig.Round.TotalPlayers);

        /// <summary>结算快照里的真人行（单人 1 行 / 双人 2 行，按名次升序）。</summary>
        private readonly List<Ranking.Row> _playerRows = new List<Ranking.Row>(WorldConstants.MaxPlayers);

        private readonly IBestLengthStore _bestStore;

        // ------------------------------------------------------------------
        // 可变状态
        // ------------------------------------------------------------------

        /// <summary>本帧的手感参数快照。默认每帧从 TuningStore 取一份（面板改值下一帧生效）。</summary>
        private Tuning _tuning;

        /// <summary>是否每帧跟随 TuningStore.Current（离线断言 / 回放时关掉，直接写 Tuning）。</summary>
        private bool _followTuningStore = true;

        private WorldState _state = WorldState.Ready;
        private float _time;
        private int _roundIndex;
        private int _playerCount;
        private int _bestLength;
        private RoundResult _result;

        // ------------------------------------------------------------------
        // 构造
        // ------------------------------------------------------------------

        /// <summary>最省事的构造：手感参数取 TuningStore.Current，历史最长长度存 PlayerPrefs。</summary>
        public GameWorld(int playerCount)
            : this(playerCount, TuningStore.Current, new PlayerPrefsBestLengthStore())
        {
        }

        /// <summary>
        /// 完整构造。tuning 是初始快照（之后每帧跟 TuningStore，除非关掉 FollowTuningStore）；
        /// bestStore 是历史最长长度的存档（测试传 MemoryBestLengthStore）。
        /// 构造完就已经摆好一局（state = Ready，蛇在出生点、食物铺满），等 Boot 调 Start()。
        /// </summary>
        public GameWorld(int playerCount, Tuning tuning, IBestLengthStore bestStore)
        {
            _playerCount = ClampPlayerCount(playerCount);
            _tuning = tuning;
            _bestStore = bestStore != null ? bestStore : new MemoryBestLengthStore();

            // 首局序号 0：建蛇时用它派生 AI 决策流（之后每局 Reset 只换单局流，个体差异跨局保留）
            _roundIndex = 0;
            _roundRng = new DeterministicRng(RngStreams.RoundSeedFor(_roundIndex));
            _spawner = new SpawnPlanner(_roundRng);
            _foods = new FoodField(RngStreams.Food);
            _powerups = new PowerupField(RngStreams.Powerup);
            _roster = new RosterSnapshot(GameConfig.Round.TotalPlayers);

            for (int i = 0; i < _rowBySnake.Length; i++) _rowBySnake[i] = new Ranking.Row();

            // 历史最长长度：新玩家至少按 16 节（GDD 3.10-II：不该显示"历史最长 0 节"）
            _bestLength = Mathf.Max(GameConfig.Snake.StartSegments, _bestStore.Load(GameConfig.Round.BestLengthKey));

            BuildSnakes();
            Reset();
        }

        /// <summary>
        /// 建蛇群（只在构造 / 切换真人数时调）：真人 id 0..n-1，AI 用 id n..7 补满 totalPlayers。
        /// AI 的构造顺序与 AI_NOTES §3.2 完全一致：个体 skill / speedMul → Snake(id, …, turnMul = skill) → Brain。
        /// </summary>
        private void BuildSnakes()
        {
            _snakes.Clear();
            _players.Clear();
            _brains.Clear();
            _camTargets.Clear();
            for (int i = 0; i < GameConfig.Round.TotalPlayers; i++)
            {
                _snakeNames[i] = null;
                _snakeColors[i] = null;
                _headStyles[i] = null;
                _skinIds[i] = null;
            }

            // ---- 真人：个体倍率恒为 1（玩家不吃 AI 的 skill / 速度浮动）----
            for (int i = 0; i < _playerCount; i++)
            {
                GameConfig.PlayerColorSpec spec = null;
                if (GameConfig.Round.PlayerColors.Length > 0)
                {
                    spec = GameConfig.Round.PlayerColors[i % GameConfig.Round.PlayerColors.Length];
                }
                Snake s = new Snake(i, true, i, 1f, 1f);
                _players.Add(s);
                _snakes.Add(s);
                _snakeNames[i] = (i < GameConfig.Round.PlayerNames.Length && !string.IsNullOrEmpty(GameConfig.Round.PlayerNames[i]))
                    ? GameConfig.Round.PlayerNames[i]
                    : "玩家 " + (i + 1);
                _snakeColors[i] = spec != null ? spec.Color : null;
                _camTargets.Add(GameConfig.World.Center);
            }

            // ---- AI：补满 totalPlayers ----
            int aiCount = GameConfig.Round.TotalPlayers - _playerCount;
            for (int i = 0; i < aiCount; i++)
            {
                int id = _playerCount + i;
                // 每只 AI 一条独立决策流（与食物 / 道具 / 单局流隔离，见 AiRandomStreams）
                DeterministicRng decisionRng = AiRandomStreams.CreateDecisionStream(_roundIndex, id);
                AiIndividual individual = AiIndividual.Roll(decisionRng);

                // ★ turnMul = 个体 skill，绝不再乘 turnFactor：难度因子由 Brain 每帧放进 ControlInput.TurnEase。
                //   两侧乘积才与原型 s.turnMul = skill × turnFactor 逐位等价（AI_NOTES §3.2 明确写死）。
                Snake snake = new Snake(id, false, -1, individual.Skill, individual.SpeedMul);
                Brain brain = new Brain(snake, decisionRng, individual.Skill);

                _snakes.Add(snake);
                _brains.Add(brain);
                _snakeNames[id] = "AI " + (i + 1);
                _snakeColors[id] = GameConfig.Palette.AiColors.Length > 0
                    ? GameConfig.Palette.AiColors[i % GameConfig.Palette.AiColors.Length]
                    : null;
            }
        }

        // ------------------------------------------------------------------
        // 单局生命周期
        // ------------------------------------------------------------------

        /// <summary>
        /// 摆好一局但不发车（state = Ready，对应 game.js 的 reset()）：
        /// 统计归零 → 真人固定出生点 → AI 撒远处 → 风格 / 蛇头洗牌 → 角色皮肤分配 → 铺食物 → 铺道具 → 相机回中。
        /// 每局单局随机流重新播种（roundIndex 递增），所以同一局序号可完整复现风格 / 蛇头 / 皮肤组合。
        /// </summary>
        public void Reset()
        {
            _state = WorldState.Ready;
            _events.Clear();
            _deathEvents.Clear();
            _eatenFood.Clear();
            _settlement.Clear();
            _playerRows.Clear();
            _result = null;

            RefreshTuning();

            // 每局一条新的单局随机流：风格 / 蛇头 / 出生点 / 复活朝向每局不同，同一局序号可复现
            _roundIndex++;
            _roundRng.Seed = RngStreams.RoundSeedFor(_roundIndex);
            _clock.Reset();

            // ---- 本局统计归零（复活用的 Snake.Reset 不清这些，否则死一次就把峰值 / 死亡数抹掉）----
            for (int i = 0; i < _snakes.Count; i++)
            {
                Snake s = _snakes[i];
                s.Kills = 0;
                s.FoodEaten = 0;
                s.Deaths = 0;
                s.ResetPeakLength(GameConfig.Snake.StartSegments);
                s.ClearBuffs();
                s.SetFreeze(0f);
                s.SetImmune(0f);
            }
            for (int i = 0; i < _brains.Count; i++) _brains[i].ResetForNewRound();

            // ---- 真人：固定出生点（双人左右分开 620），朝向 0 与原型一致 ----
            for (int i = 0; i < _players.Count; i++)
            {
                Vector2 spawn = PlayerSpawnPoint(i);
                _players[i].Reset(spawn.x, spawn.y, 0f, GameConfig.Snake.StartSegments);
                if (i < _camTargets.Count) _camTargets[i] = spawn;
            }

            // ---- AI：撒在远处。逐个放：Reset 之后 alive 才为 true，后面的出生点才能把它算进"要避开的蛇" ----
            for (int i = 0; i < _brains.Count; i++)
            {
                Snake s = _brains[i].Snake as Snake;
                if (s == null) continue;
                Vector2 spawn = _spawner.SpawnPoint(_snakes, WorldConstants.AiInitialSpawnMinDist);
                s.Reset(spawn.x, spawn.y, _spawner.InwardHeading(spawn), GameConfig.Snake.StartSegments);
            }

            // ---- 每局洗牌：风格与蛇头是两套独立洗牌，都只消耗单局随机流 ----
            AiStyle[] styles = AiRoster.AssignStyles(_roundRng, _brains.Count);
            string[] heads = AiRoster.AssignHeadStyles(_roundRng, _brains.Count, _tuning.HeadStyleOn);
            for (int i = 0; i < _brains.Count; i++)
            {
                _brains[i].SetStyle(styles != null && i < styles.Length ? styles[i] : null);
                int id = _brains[i].Snake.Id;
                _headStyles[id] = (heads != null && i < heads.Length) ? heads[i] : null;
            }
            for (int i = 0; i < _players.Count; i++) _headStyles[_players[i].Id] = null;

            // ---- 每局分配角色皮肤：玩家 = 设置里选的（下一局生效），AI = 目录洗牌不重复（详见 AssignSkins）----
            AssignSkins();

            // ---- 食物：先按当前蛇身重建危险点再铺满（FoodField 的约定：不许用上一局的身体位置避让）----
            RebuildHazards();
            _foods.Reset();
            _foods.FillInitial(_hazards);

            // ---- 道具：开局直接铺满 7 个（之后每被拿一个隔 5 秒补一个）----
            _powerups.Reset();
            _powerups.FillInitial(_snakes);

            // ---- 相机注视点回到玩家 1 的蛇头 ----
            if (_players.Count > 0 && _camTargets.Count > 0) _camTargets[0] = _players[0].Head;

            RefreshRanking();
            RebuildRoster();
        }

        /// <summary>
        /// 每局分配角色皮肤（只在 Reset 里调一次；与风格 / 蛇头同段，且只消耗单局随机流，所以每局可复现）：
        ///   · **玩家**：用设置面板里选的角色（<see cref="PoseSettingsStore"/>.SkinId）。目录里查不到（旧存档 / 资源没导进来）
        ///     就退回「默认（经典）」= null，绝不把一条坏 id 带进渲染层；
        ///   · **AI**：把目录里剩下的角色洗牌后顺次发，一局之内不重复（与 <see cref="AiRoster.AssignHeadStyles"/> 同思路），
        ///     并且**尽量避开玩家已选的角色** —— 10 个角色 ≥ 7 只 AI + 1 名玩家，躲得开。
        /// 依赖方向说明：这是 Core 里唯一读表现层目录的地方（只读 id 列表），读不到就全 null，与加皮肤之前一致。
        /// </summary>
        private void AssignSkins()
        {
            // ---- 1. 玩家：设置里选的皮肤（null = 默认经典）----
            string playerSkin = NormalizeSkinId(PoseSettingsStore.Current.SkinId);
            for (int i = 0; i < _players.Count; i++)
            {
                Snake player = _players[i];
                player.SkinId = playerSkin;
                _skinIds[player.Id] = playerSkin;
            }

            // ---- 2. AI 候选池：去掉玩家已占用的角色，再洗牌 ----
            int catalogCount = SkinCatalog.Count;
            List<string> pool = new List<string>(catalogCount);
            for (int i = 0; i < catalogCount; i++)
            {
                string skinId = SkinCatalog.IdAt(i);
                if (string.IsNullOrEmpty(skinId)) continue;
                if (!string.IsNullOrEmpty(playerSkin) && skinId == playerSkin) continue;
                pool.Add(skinId);
            }
            AiRoster.Shuffle(pool, _roundRng);

            // ---- 3. 顺次发给 AI（池子空 = 全部默认经典）----
            for (int i = 0; i < _brains.Count; i++)
            {
                Snake snake = _brains[i].Snake as Snake;
                if (snake == null) continue;
                string skin = pool.Count > 0 ? pool[i % pool.Count] : null;
                snake.SkinId = skin;
                _skinIds[snake.Id] = skin;
            }
        }

        /// <summary>皮肤 id 归一：空串 → null；目录里没有的 id 也当 null（旧存档 / 删过角色时安全降级）。</summary>
        private static string NormalizeSkinId(string skinId)
        {
            if (string.IsNullOrEmpty(skinId)) return null;
            return SkinCatalog.Contains(skinId) ? skinId : null;
        }

        /// <summary>
        /// 开局（game.js 的 start()）：先 Reset 摆一局，再给真人挂 1.4 秒无敌 + 0.5 秒静止保护，然后发车。
        /// 双人模式两位玩家各算各的，互不影响。
        /// </summary>
        public void Start()
        {
            Reset();
            float freezeSec = TuningRules.FreezeSeconds(_tuning);
            for (int i = 0; i < _players.Count; i++)
            {
                _players[i].SetImmune(GameConfig.Player.Immunity);
                _players[i].SetFreeze(freezeSec);
            }
            _state = WorldState.Playing;
        }

        /// <summary>
        /// 切换真人数（1 / 2），会重建蛇群并重摆一局。只允许在未开局 / 结算后调用 —— 局内调等于换一局。
        /// 返回是否真的重建了（人数没变返回 false）。
        /// </summary>
        public bool ChangePlayerCount(int count)
        {
            int n = ClampPlayerCount(count);
            if (n == _playerCount) return false;
            _playerCount = n;
            BuildSnakes();
            Reset();
            return true;
        }

        // ------------------------------------------------------------------
        // 每帧推进（帧序即规则，不得重排）
        // ------------------------------------------------------------------

        /// <summary>
        /// 推进一帧。realDt = 真实秒（倒计时 / 复活 / 保护期 / 道具时长），dt = 物理秒（运动 / 磁铁 / 碰撞）。
        /// 信号不足时右半屏退回玩家 1 的那一份；整个列表为空则按"没有控制量"直行（ControlInput.None）。
        /// </summary>
        public void Tick(float realDt, float dt, IReadOnlyList<PoseSignal> signals)
        {
            TickCore(realDt, dt, signals, null);
        }

        /// <summary>
        /// 同上，但直接收 ControlInput 列表（离线断言 / 录像回放 / 非体感输入源用）。
        /// </summary>
        public void TickControls(float realDt, float dt, IReadOnlyList<ControlInput> controls)
        {
            TickCore(realDt, dt, null, controls);
        }

        /// <summary>
        /// 帧序（与 game.js 的 Game.update 逐段对应，TECH_DESIGN 4.4 同一份）：
        /// 4.1 倒计时(realDt) → 4.2 time += dt + 重建危险点 → 4.3 真实时间计时 → 4.4 玩家控制 → 4.5 AI think+update
        /// → 4.6 碰撞裁决 → 4.7 磁铁 → 道具 → 吃食物 → 补食物 → 补道具 → 4.8 相机注视点 → 4.9 统计。
        /// 两处顺序不能换：碰撞必须在运动之后（否则穿墙一帧）；磁铁 → 道具 → 吃食（吸到嘴边的食物当帧就能吃到）。
        /// </summary>
        private void TickCore(float realDt, float dt, IReadOnlyList<PoseSignal> signals, IReadOnlyList<ControlInput> controls)
        {
            // 事件是"这一帧"的：Boot 每帧 Tick 完立刻消费，下一帧清空（结算后也会清）
            _events.Clear();
            if (_state != WorldState.Playing) return;

            RefreshTuning();

            float rdt = !(realDt >= 0f) ? 0f : realDt;   // 负值 / NaN 一律当 0（坏数据不该把倒计时打飞）
            float sdt = !(dt >= 0f) ? 0f : dt;

            // ---- 4.1 单局倒计时（真实秒）：到点立刻冻结并结算，不管玩家是否在复活 / 静止保护期 ----
            RoundClock.Signal signal = _clock.Tick(rdt);
            if ((signal & RoundClock.Signal.LastCall) != 0) EmitLastCall();
            if ((signal & RoundClock.Signal.Expired) != 0)
            {
                FinishRound();
                return;
            }

            // ---- 4.2 模拟时间 + 危险点表（先于 AI 与食物刷新；game.js 的 time += dt; rebuildHazards() 同序）----
            _time += sdt;
            RebuildHazards();

            // ---- 4.3 真实时间计时：静止保护 / 无敌 / 复活 / 道具增益（统一在蛇实体里累减）----
            for (int i = 0; i < _snakes.Count; i++) _snakes[i].TickRealTime(rdt);

            // ---- 4.4 玩家：存活 → 控制 + 运动；死亡 → 复活倒计时 ----
            StepPlayers(sdt, signals, controls);

            // ---- 4.5 AI：死亡 → 复活倒计时；存活 → Think 再 Update（Think 必须在 Update 之前）----
            StepAi(sdt);

            // ---- 4.6 碰撞裁决：墙 → 自撞 → 头撞头 → 撞别人躯干，然后按事件顺序落地散落 / 收益 / 反馈 ----
            StepCollisions();

            // ---- 4.7 磁铁吸附(dt) → 拾取道具 → 吃食物 → 补食物(realDt) → 补道具(realDt) ----
            StepMagnets(sdt);
            StepPowerupPickups();
            StepEatFood();
            _foods.Ensure(rdt, FocusPoint, _hazards);
            _powerups.Ensure(rdt, _snakes);

            // ---- 4.8 相机注视点（每条真人蛇各跟各的；死亡停在原地，复活瞬移）----
            StepCameraTargets();

            // ---- 4.9 本帧统计（峰值长度 / 历史最长长度）----
            StepStats();
        }

        // ------------------------------------------------------------------
        // 4.4 玩家
        // ------------------------------------------------------------------

        private void StepPlayers(float dt, IReadOnlyList<PoseSignal> signals, IReadOnlyList<ControlInput> controls)
        {
            for (int i = 0; i < _players.Count; i++)
            {
                Snake p = _players[i];
                if (p.Alive)
                {
                    p.Update(dt, ResolvePlayerControl(i, signals, controls), _tuning);
                }
                else if (p.RespawnLeftSec <= 0f)
                {
                    RespawnPlayer(p);
                }
            }
        }

        /// <summary>
        /// 取第 playerIndex 位真人的控制量：信号不足时退回第 0 份（双人右半屏不许变成 NaN 方向）；
        /// 一份都没有时给 ControlInput.None —— 契约里 None 的语义就是"保持当前朝向与上一帧速度直行"。
        /// </summary>
        private ControlInput ResolvePlayerControl(int playerIndex, IReadOnlyList<PoseSignal> signals, IReadOnlyList<ControlInput> controls)
        {
            if (controls != null)
            {
                if (controls.Count == 0) return ControlInput.None;
                return playerIndex < controls.Count ? controls[playerIndex] : controls[0];
            }
            if (signals == null || signals.Count == 0) return ControlInput.None;
            PoseSignal signal = playerIndex < signals.Count ? signals[playerIndex] : signals[0];
            return ControlInput.FromPose(signal);
        }

        // ------------------------------------------------------------------
        // 4.5 AI
        // ------------------------------------------------------------------

        private void StepAi(float dt)
        {
            for (int i = 0; i < _brains.Count; i++)
            {
                Brain brain = _brains[i];
                Snake s = brain.Snake as Snake;
                if (s == null) continue;
                if (!s.Alive)
                {
                    // 死亡期间不 Think（原型 think 里 !alive → return null）；复活计时走真实时间
                    if (s.RespawnLeftSec <= 0f) RespawnAI(s, brain);
                    continue;
                }
                ControlInput control = brain.Think(this, dt, _time);
                s.Update(dt, control, _tuning);
                // 走神标记（原型 ai.js:412/418/443 写 snake.mistake，render.js:612-630 画黄色 "?"）：
                // 之前没有任何调用者，Roster.Mistake 恒为 false，气泡永远不出现。
                // 这里在 AI 决策后立刻同步一次，展示层当帧就能读到。
                _roster.SetMistake(s.Id, brain.Mistake);
            }
        }

        // ------------------------------------------------------------------
        // 4.6 碰撞 + 死亡落地
        // ------------------------------------------------------------------

        private void StepCollisions()
        {
            // 复用 CollisionRules：墙 / 自撞（玩家 9 / 0.62、AI 12 / 0.45）→ 头撞头 → 头撞他人躯干。
            // 它当场判定生死并挂 500ms 无敌；成长 / 散落 / 击杀数 / 反馈留给下面按事件顺序结算。
            CollisionRules.Resolve(_snakes, _deathEvents, GameConfig.Player.RespawnDelay, GameConfig.Ai.RespawnDelay);
            for (int i = 0; i < _deathEvents.Count; i++) SettleDeath(_deathEvents[i]);
        }

        /// <summary>
        /// 一条死亡事件的落地（game.js killSnake 的后半段）：散落尸体 → 出反馈事件 → 结算击杀收益。
        /// 顺序不能换：散落必须在 Snake.Kill 之后（身体已清空，点位在事件里）、收益必须在散落之后（散落只看身体不看长度）。
        /// </summary>
        private void SettleDeath(CollisionEvent death)
        {
            ISnake victim = death.Victim;
            if (victim == null) return;

            string victimColor = ColorOf(victim.Id);

            // ---- 1. 身体按最多 64 点均匀采样散落成食物，颜色沿用该蛇本色 ----
            _foods.ScatterBody(death.BodyPoints, victimColor);

            // ---- 2. 死亡反馈（只有玩家自己死才允许震屏 / 闪白 / 推镜 / 顿帧）----
            WorldEvent dead = new WorldEvent();
            dead.Kind = WorldEventKind.Death;
            dead.Level = FxLevel.Death;
            dead.Position = death.Position;
            dead.Color = victimColor;
            dead.Own = victim.IsPlayer;
            dead.Big = death.Outcome == CollisionOutcome.HeadOnSwallow || death.Outcome == CollisionOutcome.HeadOnTie;
            dead.BodyPoints = death.BodyPoints;
            _events.Add(dead);

            bool playerKilled = death.Killer != null && death.Killer.IsPlayer && !victim.IsPlayer;

            if (playerKilled)
            {
                // ---- 3a. 玩家让别人死：击杀档屏幕反馈 + 飘字（正面吞并「吞并！」在赢家头上，其余「击杀」在死者头上）----
                WorldEvent kill = new WorldEvent();
                kill.Kind = WorldEventKind.Kill;
                kill.Level = FxLevel.Kill;
                kill.Position = death.Position;
                kill.Color = ColorOf(death.Killer.Id);
                kill.Own = true;
                kill.Big = death.Eaten;
                _events.Add(kill);

                WorldEvent text = new WorldEvent();
                text.Kind = WorldEventKind.FloatText;
                text.Own = true;
                text.Big = death.Eaten;
                if (death.Eaten)
                {
                    text.Text = WorldConstants.TextSwallow;
                    text.Color = WorldConstants.TextWinColor;
                    text.Position = death.Killer.Head;
                }
                else
                {
                    text.Text = WorldConstants.TextKill;
                    text.Color = WorldConstants.TextWinColor;
                    text.Position = death.Position;
                }
                _events.Add(text);
            }
            else if (victim.IsPlayer)
            {
                // ---- 3b. 玩家自己死：飘「被吃掉了」（有凶手）/「阵亡」（撞墙、自撞、同归于尽）----
                WorldEvent text = new WorldEvent();
                text.Kind = WorldEventKind.FloatText;
                text.Own = true;
                text.Text = death.Killer != null ? WorldConstants.TextEaten : WorldConstants.TextDied;
                text.Color = WorldConstants.TextDeathColor;
                text.Position = death.Position;
                _events.Add(text);

                // 等长同归于尽额外提示一次（原型在头撞头分支里单独飘，AI 互撞不飘）
                if (death.Outcome == CollisionOutcome.HeadOnTie)
                {
                    WorldEvent tie = new WorldEvent();
                    tie.Kind = WorldEventKind.FloatText;
                    tie.Own = true;
                    tie.Text = WorldConstants.TextTie;
                    tie.Color = WorldConstants.TextTieColor;
                    tie.Position = death.Position;
                    _events.Add(tie);
                }
            }

            // ---- 4. 击杀收益：撞墙 / 自撞 / 同归于尽没有凶手 → 不成长、不记击杀 ----
            if (death.Killer != null) RewardKill(death.Killer, death.LoserLength, death.Eaten);
        }

        /// <summary>
        /// 统一的击杀收益（game.js rewardKill）：三种"让对手死亡"的情形同一口径。
        /// 成长 = round(输家节数 × Absorb)，夹在 [MinGain, MaxGain]；玩家 ×2.00、AI ×0.30（至少 1 节）。
        /// 500ms 无敌由 CollisionRules 在裁决阶段当场挂上（会影响同一帧后续判定），这里不再重复设置。
        /// </summary>
        private void RewardKill(ISnake winner, int loserLength, bool eaten)
        {
            if (winner == null || !winner.Alive) return;

            int gain;
            if (GameConfig.Snake.KillReward.Enabled)
            {
                gain = Mathf.Clamp(
                    RoundHalfUp(loserLength * GameConfig.Snake.KillReward.Absorb),
                    GameConfig.Snake.KillReward.MinGain,
                    GameConfig.Snake.KillReward.MaxGain);
            }
            else
            {
                gain = GameConfig.Snake.GrowPerKill;
            }

            if (winner.IsPlayer)
            {
                gain = RoundHalfUp(gain * GameConfig.Snake.KillReward.PlayerMul);
            }
            else
            {
                gain = Mathf.Max(1, RoundHalfUp(gain * GameConfig.Snake.KillReward.AiMul));
            }

            winner.Grow(gain);
            winner.Kills++;

            Snake snake = winner as Snake;
            if (snake != null) snake.SetHeadPulse(WorldConstants.KillPulse);
        }

        // ------------------------------------------------------------------
        // 5. 死亡 / 复活
        // ------------------------------------------------------------------

        /// <summary>
        /// 真人复活（game.js respawnPlayer）：离所有活蛇 ≥1100 的远处出生，朝向世界中心 ±0.85，
        /// 1.4 秒无敌 + 0.5 秒静止保护，相机注视点瞬移过去，飘字「复活」。
        /// </summary>
        private void RespawnPlayer(Snake p)
        {
            Vector2 spawn = _spawner.SpawnPoint(_snakes, WorldConstants.PlayerRespawnMinDist);
            p.Reset(spawn.x, spawn.y, _spawner.InwardHeading(spawn), GameConfig.Snake.StartSegments);
            p.SetImmune(GameConfig.Player.Immunity);
            p.SetFreeze(TuningRules.FreezeSeconds(_tuning));

            if (p.PlayerIndex >= 0 && p.PlayerIndex < _camTargets.Count) _camTargets[p.PlayerIndex] = spawn;

            WorldEvent text = new WorldEvent();
            text.Kind = WorldEventKind.FloatText;
            text.Own = true;
            text.Text = WorldConstants.TextRespawn;
            text.Color = ColorOf(p.Id);
            text.Position = spawn;
            _events.Add(text);
        }

        /// <summary>
        /// AI 重生（game.js respawnAI）：离所有活蛇 ≥1200，朝向世界中心 ±0.85，900ms 无敌 + 静止保护，
        /// 并清空目标 / 决策缓存 / 走神状态（Brain.ResetForNewRound + LoopGuard + SelfAvoidance）。
        /// </summary>
        private void RespawnAI(Snake s, Brain brain)
        {
            Vector2 spawn = _spawner.SpawnPoint(_snakes, WorldConstants.AiRespawnMinDist);
            s.Reset(spawn.x, spawn.y, _spawner.InwardHeading(spawn), GameConfig.Snake.StartSegments);
            s.SetImmune(WorldConstants.AiRespawnImmunitySec);
            s.SetFreeze(TuningRules.FreezeSeconds(_tuning));
            if (brain != null) brain.ResetForNewRound();
        }

        // ------------------------------------------------------------------
        // 6. 危险点表
        // ------------------------------------------------------------------

        /// <summary>
        /// 重建危险点表：所有活蛇身体每 2 节采样一个点（含第 0 节头部），每帧 Clear 后复用同一个 List。
        /// AI 的斥力探路与食物刷新判重共用它；AI 侧按 ReferenceEquals(Owner, self) 跳过自己。
        /// </summary>
        private void RebuildHazards()
        {
            _hazards.Clear();
            for (int i = 0; i < _snakes.Count; i++)
            {
                Snake s = _snakes[i];
                if (!s.Alive) continue;
                int n = s.Length;
                for (int k = 0; k < n; k += WorldConstants.HazardSampleStep)
                {
                    Vector2 p = s.GetSegment(k);
                    _hazards.Add(new HazardPoint(p.x, p.y, s));
                }
            }
        }

        // ------------------------------------------------------------------
        // 7. 磁铁 / 道具 / 食物
        // ------------------------------------------------------------------

        /// <summary>
        /// 磁铁吸附（game.js applyMagnets）：用物理 dt，一顿帧食物和蛇一起慢下来；
        /// 一个食物一帧只被一条蛇认领（两条磁铁不会左右拉扯）；静止保护期不吸。
        /// </summary>
        private void StepMagnets(float dt)
        {
            if (!GameConfig.Powerups.Enabled || !(dt > 0f)) return;

            _foods.BeginMagnetFrame();
            float radius = GameConfig.Powerups.Magnet.Radius;
            float pullSpeed = GameConfig.Powerups.Magnet.PullSpeed;

            for (int i = 0; i < _snakes.Count; i++)
            {
                Snake s = _snakes[i];
                if (!s.Alive || s.Frozen || !s.HasBuff(PowerupType.Magnet)) continue;
                Vector2 head = s.Head;
                int count = _foods.Count;
                for (int f = 0; f < count; f++) _foods.TryMagnetPull(f, head, radius, pullSpeed, dt);
            }
        }

        /// <summary>
        /// 道具拾取（game.js collectPowerups）：全场都能拾取（含 AI），静止保护期不拾取，
        /// 一条蛇一帧最多吃一个；拾取半径 = 蛇头半径 + Powerups.PickupRadius。
        /// </summary>
        private void StepPowerupPickups()
        {
            if (_powerups.Count == 0) return;

            for (int i = 0; i < _snakes.Count; i++)
            {
                PowerupEntry picked;
                if (!_powerups.TryCollect(_snakes[i], out picked)) continue;

                WorldEvent e = new WorldEvent();
                e.Kind = WorldEventKind.Pickup;
                e.Position = picked.Pos;
                e.Color = picked.Color;
                e.Powerup = picked.Type;
                e.DurationSec = picked.DurationSec;
                e.Radius = picked.Radius;
                e.Own = _snakes[i].IsPlayer;
                _events.Add(e);
            }
        }

        /// <summary>
        /// 吃食物（game.js eatFood）：吃判定 = 蛇头半径 + 食物半径 × 0.82（FoodField 里），
        /// 本方法只负责"吃到之后"的成长、统计、AI 折扣 / 领跑压制与反馈。
        /// </summary>
        private void StepEatFood()
        {
            for (int i = 0; i < _snakes.Count; i++)
            {
                Snake s = _snakes[i];
                // 静止保护期连食物都不吃：否则脚下有食物就会长身体，与"原地不动"的承诺不符
                if (!s.Alive || s.Frozen) continue;

                _foods.CollectEaten(s.Head, s.Radius, _eatenFood);
                for (int k = 0; k < _eatenFood.Count; k++) EatOne(s, _eatenFood[k]);
            }
        }

        /// <summary>
        /// 一颗食物的落地：玩家保持旧版整数成长；AI 吃豆折扣走小数累积，领跑压制再额外攒一点。
        /// 顺序与 game.js 一致：先记长度、再刷脉冲 / 统计，最后统一让所有 Brain 忘掉这颗食物。
        /// </summary>
        private void EatOne(Snake snake, FoodEntry food)
        {
            int grow = food.Big ? GameConfig.Snake.GrowPerBigFood : GameConfig.Snake.GrowPerFood;

            if (snake.IsPlayer)
            {
                // 玩家保持旧版整数成长，吃食物手感一字未改
                snake.Grow(grow);
            }
            else
            {
                // AI 吃豆折扣：×（1 - (1 - FoodMul) × pressure），走小数累积（Snake 已有 GrowFractional）
                float pressure = TuningRules.ComputeAiPressure(_tuning);
                float mul = 1f - (1f - GameConfig.Ai.FoodMul) * pressure;
                snake.GrowFractional(grow * mul);

                // 领跑压制：比玩家长得越多，每颗食物额外攒得越多（只在压迫档生效，走小数累积）
                if (GameConfig.Ai.Leader.Enabled && pressure > 0f)
                {
                    float baseLength = Mathf.Max(LeaderPlayerLength(), GameConfig.Snake.StartSegments);
                    float edge = MathUtil.Clamp01((snake.Length - baseLength) / GameConfig.Ai.Leader.EdgeScale);
                    snake.GrowFractional(GameConfig.Ai.Leader.MaxBonus * pressure * edge);
                }
            }

            snake.SetHeadPulse(WorldConstants.FoodPulse);
            snake.FoodEaten++;

            WorldEvent e = new WorldEvent();
            e.Kind = food.Big ? WorldEventKind.BigFood : WorldEventKind.Food;
            e.Level = food.Big ? FxLevel.BigFood : FxLevel.Food;
            e.Position = food.Pos;
            e.Color = food.Color;
            e.Radius = food.R;
            e.Big = food.Big;
            e.Own = snake.IsPlayer;
            _events.Add(e);

            // 食物被吃掉：所有 Brain 忘掉这颗（否则 AI 会继续追一颗不存在的食物）
            for (int i = 0; i < _brains.Count; i++) _brains[i].ForgetTarget(food.Id);
        }

        /// <summary>
        /// 领跑压制的参照长度：所有真人蛇里最长的一条（原型只取 players[0]；双人模式取最长更公平，见 WORLD_NOTES 偏差表）。
        /// 死亡期间长度记 0，所以会被 Mathf.Max(…, 16) 兜到起始节数。
        /// </summary>
        private float LeaderPlayerLength()
        {
            int best = 0;
            for (int i = 0; i < _players.Count; i++)
            {
                if (_players[i].Length > best) best = _players[i].Length;
            }
            return best;
        }

        // ------------------------------------------------------------------
        // 8. 相机注视点 / 9. 统计
        // ------------------------------------------------------------------

        /// <summary>相机注视点 = 玩家蛇头（GDD 5.3-I / 原型 game.js 526-531：t = p.body[0]），死亡停在原地，复活瞬移；双人各一份。</summary>
        private void StepCameraTargets()
        {
            for (int i = 0; i < _players.Count; i++)
            {
                Snake p = _players[i];
                if (!p.Alive || p.Length <= 0) continue;
                int idx = p.PlayerIndex;
                if (idx < 0 || idx >= _camTargets.Count) continue;
                _camTargets[idx] = p.Head;
            }
        }

        /// <summary>
        /// 帧末统计：峰值长度兜底刷新 + 历史最长长度（所有真人里最长的那条，双人谁破纪录都算数）+ 展示快照。
        /// 放在帧末是有意的：吃食物 / 吞并 / 碰撞都在前面结算完了，这里读到的是最终长度。
        /// </summary>
        private void StepStats()
        {
            for (int i = 0; i < _snakes.Count; i++) _snakes[i].RefreshPeakLength();

            for (int i = 0; i < _players.Count; i++)
            {
                int peak = _players[i].PeakLength;
                if (peak > _bestLength)
                {
                    _bestLength = peak;
                    if (_bestStore != null) _bestStore.Save(GameConfig.Round.BestLengthKey, _bestLength);
                }
            }

            RebuildRoster();
        }

        // ------------------------------------------------------------------
        // 10. 结算
        // ------------------------------------------------------------------

        /// <summary>
        /// 时间到：立刻冻结（state = Finished）并生成结算快照；不管玩家此刻在复活倒计时还是静止保护期。
        /// 排名按「结束瞬间长度降序 → 死亡少 → 吞并多 → 峰值长 → id 小」，死亡期间长度记 0。
        /// </summary>
        private void FinishRound()
        {
            if (_state == WorldState.Finished) return;
            _state = WorldState.Finished;
            _events.Clear();   // 只保留本帧的 RoundOver（到点的那一帧不该再弹出别的反馈）

            RefreshRanking();

            _settlement.Clear();
            for (int i = 0; i < _liveRows.Count; i++) _settlement.Add(_liveRows[i].Clone());

            _playerRows.Clear();
            Ranking.Row player1 = null;
            for (int i = 0; i < _settlement.Count; i++)
            {
                Ranking.Row row = _settlement[i];
                if (!row.IsPlayer) continue;
                _playerRows.Add(row);
                // 玩家 1 按真人序号取（本工程 id 0 恒为 P1，但 PlayerIndex 才是语义字段）
                if (row.PlayerIndex == 0) player1 = row;
            }

            // game.js 的 mine[0]：_playerRows 已随 _settlement 按名次升序 → 第一行就是「名次最好的真人」。
            // 双人时它可能是玩家 2；Player1 仍单独给出玩家 1，避免把「最好的真人」与「玩家 1」混为一谈。
            Ranking.Row bestPlayer = _playerRows.Count > 0 ? _playerRows[0] : null;

            RoundResult result = new RoundResult();
            result.Total = _settlement.Count;
            result.Rows = _settlement;
            result.Players = _playerRows;
            result.Player = bestPlayer;
            result.Player1 = player1;
            result.PlayerRank = bestPlayer != null ? bestPlayer.Rank : _settlement.Count;
            result.Won = bestPlayer != null && bestPlayer.Rank == 1;
            result.BestLength = _bestLength;
            result.Mode = GameConfig.Round.Mode;
            result.DurationSec = GameConfig.Round.DurationSec;
            _result = result;

            WorldEvent over = new WorldEvent();
            over.Kind = WorldEventKind.RoundOver;
            over.Own = true;
            _events.Add(over);

            RebuildRoster();
        }

        // ------------------------------------------------------------------
        // 11. 排名 / 展示快照
        // ------------------------------------------------------------------

        /// <summary>
        /// 重算实时榜：一条蛇一行，按四重裁决排序并写 Rank；行对象跨帧复用。
        /// 死亡期间长度记 0（与结算口径完全一致，局内"我现在第几"与结算名次永不打架）。
        /// </summary>
        private void RefreshRanking()
        {
            _liveRows.Clear();
            for (int i = 0; i < _snakes.Count; i++)
            {
                Snake s = _snakes[i];
                Ranking.Row row = _rowBySnake[i];
                row.Id = s.Id;
                row.Name = NameOf(s.Id);
                row.Color = ColorOf(s.Id);
                row.IsPlayer = s.IsPlayer;
                row.PlayerIndex = s.PlayerIndex;
                row.StyleKey = StyleKeyOf(s.Id);
                row.StyleLabel = StyleLabelOf(s.Id);
                row.HeadStyle = HeadStyleOf(s.Id);
                row.Length = s.Alive ? s.Length : 0;
                row.PeakLength = s.PeakLength;
                row.Kills = s.Kills;
                row.Deaths = s.Deaths;
                row.FoodEaten = s.FoodEaten;
                row.Alive = s.Alive;
                row.RespawnLeftSec = s.RespawnLeftSec;
                _liveRows.Add(row);
            }
            Ranking.SortAndRank(_liveRows);
        }

        /// <summary>
        /// 重建展示快照（M5/M6 的唯一展示数据源）。走神标记由 Boot 用 SetMistake 写入，这里逐行保留。
        /// </summary>
        private void RebuildRoster()
        {
            _roster.Begin();
            for (int i = 0; i < _snakes.Count; i++)
            {
                Snake s = _snakes[i];
                RosterEntry e = new RosterEntry();
                e.Id = s.Id;
                e.Name = NameOf(s.Id);
                e.Color = ColorOf(s.Id);
                e.IsPlayer = s.IsPlayer;
                e.PlayerIndex = s.PlayerIndex;
                e.Alive = s.Alive;
                e.Frozen = s.Frozen;
                e.Immune = s.Immune;
                e.Length = s.Alive ? s.Length : 0;
                e.PeakLength = s.PeakLength;
                e.Kills = s.Kills;
                e.Deaths = s.Deaths;
                e.FoodEaten = s.FoodEaten;
                e.RespawnLeftSec = s.RespawnLeftSec;
                e.FreezeLeftSec = s.FreezeLeftSec;
                e.ImmuneLeftSec = s.ImmuneLeftSec;
                e.Head = s.Head;
                e.Heading = s.Heading;
                e.Radius = s.Radius;
                e.HasBoost = s.HasBuff(PowerupType.Boost);
                e.HasMagnet = s.HasBuff(PowerupType.Magnet);
                e.BoostLeftSec = s.BuffLeft(PowerupType.Boost);
                e.MagnetLeftSec = s.BuffLeft(PowerupType.Magnet);
                e.StyleKey = StyleKeyOf(s.Id);
                e.StyleLabel = StyleLabelOf(s.Id);
                e.HeadStyle = HeadStyleOf(s.Id);
                e.Mistake = _roster.MistakeOf(s.Id);
                _roster.Add(e);
            }
        }

        // ------------------------------------------------------------------
        // 12. 事件
        // ------------------------------------------------------------------

        private void EmitLastCall()
        {
            WorldEvent e = new WorldEvent();
            e.Kind = WorldEventKind.LastCall;
            e.Own = true;
            _events.Add(e);
        }

        // ------------------------------------------------------------------
        // 13. 只读视图（IAiWorld）
        // ------------------------------------------------------------------

        /// <summary>场上全部蛇（真人在前、AI 在后，含正在复活倒计时的）。AI 按引用跳过自己，顺序即遍历顺序。</summary>
        public IReadOnlyList<ISnake> Snakes
        {
            get { return _snakes; }
        }

        /// <summary>场上食物（食物池的只读视图）。</summary>
        public IReadOnlyList<FoodEntry> Foods
        {
            get { return _foods.Items; }
        }

        /// <summary>场上道具（AI 决策不读，保留语义完整）。</summary>
        public IReadOnlyList<PowerupEntry> Powerups
        {
            get { return _powerups.Items; }
        }

        /// <summary>危险点表（每帧重建、复用同一个 List；每 2 节一个采样点，含头部）。</summary>
        public IReadOnlyList<HazardPoint> Hazards
        {
            get { return _hazards; }
        }

        /// <summary>世界宽（= GameConfig.World.Width）。</summary>
        public float Width
        {
            get { return GameConfig.World.Width; }
        }

        /// <summary>世界高（= GameConfig.World.Height）。</summary>
        public float Height
        {
            get { return GameConfig.World.Height; }
        }

        /// <summary>累计模拟时间（秒）。Brain 的所有计时都用它。</summary>
        public float Time
        {
            get { return _time; }
        }

        /// <summary>本帧手感参数快照（结构体，按值取一份，面板改不到这一帧）。</summary>
        public Tuning Tune
        {
            get { return _tuning; }
        }

        /// <summary>某条蛇的当前速度（世界像素/秒）；死亡 / 取不到时返回 0（Brain 会退回 BaseSpeed）。</summary>
        public float SpeedOf(ISnake snake)
        {
            Snake s = snake as Snake;
            if (s == null || !s.Alive) return 0f;
            return s.Speed;
        }

        // ------------------------------------------------------------------
        // 14. 世界状态 / 只读查询（Boot / M5 / M6 用）
        // ------------------------------------------------------------------

        /// <summary>单局状态（Ready / Playing / Finished）。</summary>
        public WorldState State
        {
            get { return _state; }
        }

        /// <summary>是否对局中。</summary>
        public bool IsPlaying
        {
            get { return _state == WorldState.Playing; }
        }

        /// <summary>是否已结算（世界已冻结）。</summary>
        public bool IsFinished
        {
            get { return _state == WorldState.Finished; }
        }

        /// <summary>真人数量（1 / 2）。</summary>
        public int PlayerCount
        {
            get { return _playerCount; }
        }

        /// <summary>本局序号（从 1 起，每 Reset 一次 +1；风格 / 蛇头 / 出生点的复现键）。</summary>
        public int RoundIndex
        {
            get { return _roundIndex; }
        }

        /// <summary>单局时钟（剩余秒 / 最后 10 秒是否已提示 / 是否到点）。</summary>
        public RoundClock Clock
        {
            get { return _clock; }
        }

        /// <summary>本局剩余秒数（HUD 的 2:00 直接读它）。</summary>
        public float RoundLeftSec
        {
            get { return _clock.LeftSec; }
        }

        /// <summary>最后 10 秒的提示是否已经发过（每局只发一次）。</summary>
        public bool LastCallIssued
        {
            get { return _clock.LastCallIssued; }
        }

        /// <summary>历史最长长度（本地存档；新玩家至少 16 节）。</summary>
        public int BestLength
        {
            get { return _bestLength; }
        }

        /// <summary>本帧手感参数快照（可写：写入口会夹到合法区间；要立刻生效请同时关掉 FollowTuningStore）。</summary>
        public Tuning Tuning
        {
            get { return _tuning; }
            set { _tuning = value.Clamped(); }
        }

        /// <summary>是否每帧跟随 TuningStore.Current（默认 true，设置面板拖滑块下一帧生效；离线断言请关掉）。</summary>
        public bool FollowTuningStore
        {
            get { return _followTuningStore; }
            set { _followTuningStore = value; }
        }

        /// <summary>真人蛇（players[0] 恒为玩家 1）。</summary>
        public IReadOnlyList<ISnake> Players
        {
            get { return _players; }
        }

        /// <summary>玩家 1 的蛇（单人 / 双人都有；理论上不会为 null）。</summary>
        public ISnake Player1
        {
            get { return _players.Count > 0 ? _players[0] : null; }
        }

        /// <summary>每条真人蛇的相机注视点（双人分屏各跟各的）。</summary>
        public IReadOnlyList<Vector2> CamTargets
        {
            get { return _camTargets; }
        }

        /// <summary>玩家 1 的相机注视点（旧代码 / 单相机相机直接用这个）。</summary>
        public Vector2 CamTarget
        {
            get { return FocusPoint; }
        }

        /// <summary>AI 大脑（M6 的调试 HUD / 体感日志用，例如 AiDebug.Collect）。</summary>
        public IReadOnlyList<Brain> Brains
        {
            get { return _brains; }
        }

        /// <summary>展示快照（M5 的 HUD / 小地图 / 结算页读它；每帧重建、零 GC）。</summary>
        public RosterSnapshot Roster
        {
            get { return _roster; }
        }

        /// <summary>本帧事件表（Tick 后立刻消费；下一帧 Tick 会清空）。</summary>
        public IReadOnlyList<WorldEvent> Events
        {
            get { return _events; }
        }

        /// <summary>结算结果（state = Finished 之后才有；未结算为 null）。</summary>
        public RoundResult Result
        {
            get { return _result; }
        }

        /// <summary>食物池（只读用途：表现层遍历 Items；调试 / 自动化可以 SpawnAt 摆位置）。</summary>
        public FoodField FoodPool
        {
            get { return _foods; }
        }

        /// <summary>道具池（只读用途：表现层遍历 Items；调试 / 自动化可以 SpawnAt 摆位置）。</summary>
        public PowerupField PowerupPool
        {
            get { return _powerups; }
        }

        /// <summary>
        /// 实时榜（已排序、已写 Rank）。每访问一次就重算一遍，行对象跨帧复用；
        /// 要长期持有请用 RankSnapshot()（深拷贝）。死亡期间长度记 0。
        /// </summary>
        public IReadOnlyList<Ranking.Row> LiveRanking
        {
            get
            {
                RefreshRanking();
                return _liveRows;
            }
        }

        /// <summary>生成一份独立的排名快照（深拷贝，8 行；结算页 / 录像存盘用）。</summary>
        public List<Ranking.Row> RankSnapshot()
        {
            RefreshRanking();
            List<Ranking.Row> copy = new List<Ranking.Row>(_liveRows.Count);
            for (int i = 0; i < _liveRows.Count; i++) copy.Add(_liveRows[i].Clone());
            return copy;
        }

        /// <summary>某条蛇的当前名次（1 起；找不到返回行数，与原型 rankOf 的兜底一致）。</summary>
        public int RankOf(ISnake snake)
        {
            if (snake == null) return 0;
            RefreshRanking();
            for (int i = 0; i < _liveRows.Count; i++)
            {
                if (_liveRows[i].Id == snake.Id) return _liveRows[i].Rank;
            }
            return _liveRows.Count;
        }

        /// <summary>某条蛇的实时榜行（找不到返回 null）。</summary>
        public Ranking.Row RowOf(ISnake snake)
        {
            if (snake == null) return null;
            RefreshRanking();
            for (int i = 0; i < _liveRows.Count; i++)
            {
                if (_liveRows[i].Id == snake.Id) return _liveRows[i];
            }
            return null;
        }

        /// <summary>按 id 取蛇（找不到返回 null）。</summary>
        public ISnake SnakeById(int snakeId)
        {
            for (int i = 0; i < _snakes.Count; i++)
            {
                if (_snakes[i].Id == snakeId) return _snakes[i];
            }
            return null;
        }

        /// <summary>昵称（"你" / "玩家 2" / "AI 1"）；越界返回 null。</summary>
        public string NameOf(int snakeId)
        {
            return InRange(snakeId) ? _snakeNames[snakeId] : null;
        }

        /// <summary>主色（#RRGGBB）；越界返回 null。</summary>
        public string ColorOf(int snakeId)
        {
            return InRange(snakeId) ? _snakeColors[snakeId] : null;
        }

        /// <summary>本局 NPC 蛇头造型 key（玩家恒 null）；越界返回 null。</summary>
        public string HeadStyleOf(int snakeId)
        {
            return InRange(snakeId) ? _headStyles[snakeId] : null;
        }

        /// <summary>本局角色皮肤 id（玩家 = 设置里选的，AI = 洗牌分到的；null = 默认经典）；越界返回 null。</summary>
        public string SkinIdOf(int snakeId)
        {
            return InRange(snakeId) ? _skinIds[snakeId] : null;
        }

        /// <summary>本局性格 key（玩家 / 越界返回 null）。</summary>
        public string StyleKeyOf(int snakeId)
        {
            Brain brain = BrainOfId(snakeId);
            return (brain != null && brain.Style != null) ? brain.Style.Key : null;
        }

        /// <summary>本局性格中文标签（玩家 / 越界返回 null）。</summary>
        public string StyleLabelOf(int snakeId)
        {
            Brain brain = BrainOfId(snakeId);
            return (brain != null && brain.Style != null) ? brain.Style.Label : null;
        }

        /// <summary>
        /// 写入某条蛇的"正在走神"标记（Boot 每帧从 Brain.Mistake / AiDebug 取，转手喂给展示快照）。
        /// Core 不依赖 Ai 的运行时字段，所以这一项由外部注入，世界层每帧重建快照时保留它。
        /// </summary>
        public void SetMistake(int snakeId, bool mistake)
        {
            _roster.SetMistake(snakeId, mistake);
        }

        // ------------------------------------------------------------------
        // 内部工具
        // ------------------------------------------------------------------

        /// <summary>每帧手感快照：跟 TuningStore 时取一份新的（结构体按值，一帧之内不会被面板改到一半）。</summary>
        private void RefreshTuning()
        {
            if (_followTuningStore) _tuning = TuningStore.Current;
        }

        /// <summary>食物 trim 的焦点：玩家 1 的相机注视点（没有真人时退回世界中心）。</summary>
        private Vector2 FocusPoint
        {
            get { return _camTargets.Count > 0 ? _camTargets[0] : GameConfig.World.Center; }
        }

        /// <summary>真人出生点：世界中心；双人模式左右各偏 310（合计间距 620）。</summary>
        private Vector2 PlayerSpawnPoint(int playerIndex)
        {
            Vector2 center = GameConfig.World.Center;
            float gap = _playerCount > 1 ? WorldConstants.PlayerSpawnGap : 0f;
            float x = center.x + (playerIndex == 0 ? -gap * 0.5f : gap * 0.5f);
            return new Vector2(x, center.y);
        }

        private static int ClampPlayerCount(int count)
        {
            if (count < WorldConstants.MinPlayers) return WorldConstants.MinPlayers;
            if (count > WorldConstants.MaxPlayers) return WorldConstants.MaxPlayers;
            return count;
        }

        private bool InRange(int snakeId)
        {
            return snakeId >= 0 && snakeId < _snakeNames.Length;
        }

        /// <summary>按蛇 id 找 Brain（AI 的 id 从 _playerCount 起连续；找不到返回 null）。</summary>
        private Brain BrainOfId(int snakeId)
        {
            for (int i = 0; i < _brains.Count; i++)
            {
                ISnake s = _brains[i].Snake;
                if (s != null && s.Id == snakeId) return _brains[i];
            }
            return null;
        }

        /// <summary>
        /// JS Math.round 的等价舍入（.5 向上）。击杀收益在 AI ×0.30 时会踩到 .5（例如 15 × 0.3 = 4.5），
        /// 而 Mathf.RoundToInt 是银行家舍入（4.5 → 4），会平白少长 1 节，所以这里自己写。
        /// </summary>
        private static int RoundHalfUp(float value)
        {
            if (!(value > 0f)) return 0;
            return (int)Mathf.Floor(value + 0.5f);
        }
    }
}
