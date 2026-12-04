using System.Collections.Generic;
using System.Globalization;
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
    /// 玩法职责：蛇群（1~2 真人 + 补满 8 条；0 真人 = 主页观战世界，8 条全 AI）、固定帧序、碰撞后的散落与击杀收益、
    /// 复活与出生点、食物 / 道具维持、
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

        /// <summary>
        /// 真人蛇的 AI 接管（下标 = 真人序号 0/1；null = 该真人仍由体感输入控制）。
        /// **不能塞进 _brains**：_brains 的语义是「AI 对手」，它的 Count / 顺序被补位、风格 / 皮肤洗牌、
        /// [Spawn]/[AiDeath] 的 AI 编号依赖；接管 2P 只是把**控制来源**换成 Brain，
        /// 2P 仍然是真人蛇（IsPlayer / PlayerIndex / 昵称 / 皮肤 / 相机 / 结算身份全都不变）。
        /// </summary>
        private readonly Brain[] _playerAutopilot = new Brain[WorldConstants.MaxPlayers];

        /// <summary>每条蛇的昵称（ISnake 上没有昵称 / 颜色，展示元信息由世界层持有）。</summary>
        private readonly string[] _snakeNames = new string[GameConfig.Round.TotalPlayers];

        /// <summary>头部主色同步给局内名册与结算色点。</summary>
        private readonly string[] _snakeColors = new string[GameConfig.Round.TotalPlayers];

        /// <summary>玩家与 NPC 共用同一个角色 id，HeadStyleOf 也从这里读取。</summary>
        private readonly string[] _skinIds = new string[GameConfig.Round.TotalPlayers];

        /// <summary>每条真人蛇一个相机注视点（双人分屏各跟各的；死亡时停在原地）。</summary>
        private readonly List<Vector2> _camTargets = new List<Vector2>(WorldConstants.MaxPlayers);

        private readonly Vector2[] _repulsionHeads = new Vector2[GameConfig.Round.TotalPlayers];
        private readonly bool[] _repulsionSources = new bool[GameConfig.Round.TotalPlayers];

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

        /// <summary>
        /// 本帧"自撞被免死"的蛇（玩家与 AI 都可能是；CollisionRules 填、本类只读；复用同一个 List，不每帧分配）。
        /// 自撞不产生任何事件，这里只服务 1 Hz 的边沿诊断 —— 见 <see cref="ReportSelfHits"/>。
        /// </summary>
        private readonly List<ISnake> _selfHits = new List<ISnake>(GameConfig.Round.TotalPlayers);

        /// <summary>每条蛇上一帧是否处于"自撞重叠"（按 Snake.Id 索引；诊断只在"不重叠 → 重叠"的上升沿记一行）。</summary>
        private readonly bool[] _selfHitOverlap = new bool[GameConfig.Round.TotalPlayers];

        /// <summary>
        /// 攒着待打的一批上升沿（1 Hz 闸门关着时先存这里，开闸时合成一行）—— 见 <see cref="ReportSelfHits"/>。
        /// 两条 List 并行（昵称 / 当时的节数），只在"刚咬到自己"那一帧写，一局几十次，不是每帧分配。
        /// </summary>
        private readonly List<string> _selfHitWho = new List<string>(GameConfig.Round.TotalPlayers);

        private readonly List<int> _selfHitLens = new List<int>(GameConfig.Round.TotalPlayers);

        /// <summary>
        /// 本帧"撞墙被免死、头已贴到 WallPad + 1.12r 判定线"的玩家（CollisionRules 填、本类只读；复用同一个 List，不每帧分配）。
        /// 只有设置里「撞墙即死」关掉时才可能非空，服务 1 Hz 的边沿诊断 —— 见 <see cref="ReportPlayerWallHugs"/>。
        /// </summary>
        private readonly List<ISnake> _playerWallHugs = new List<ISnake>(WorldConstants.MaxPlayers);

        /// <summary>每个真人槽位上一帧是否"贴着墙"（诊断只在"未贴墙 → 贴墙"的上升沿打一行）。</summary>
        private readonly bool[] _wallHug = new bool[WorldConstants.MaxPlayers];

        /// <summary>
        /// 重生选点的复用缓冲（所有存活蛇的头 + 每一节身体）。一次重生算一次，不是每帧路径；
        /// 仍然复用同一个 List，避免"每次死亡都抛一次几百点的数组"。
        /// </summary>
        private readonly List<Vector2> _respawnPoints = new List<Vector2>(GameConfig.Round.TotalPlayers * 64);

        /// <summary>上一条自撞诊断的模拟时刻（秒；&lt; 0 = 还没打过）。1 Hz 上限用。</summary>
        private float _selfHitLogSec = -1f;

        /// <summary>上一条撞墙免疫诊断的模拟时刻（秒；&lt; 0 = 还没打过）。1 Hz 上限用。</summary>
        private float _wallLogSec = -1f;

        /// <summary>上一条 [Swallow] 正面吞并读数的模拟时刻（秒；&lt; 0 = 还没打过）。1 Hz 上限用。</summary>
        private float _swallowLogSec = -1f;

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
                // 昵称不跟槽位走：真名在 Reset 的 AssignSkins 里按本局皮肤定（见 AssignAiNames），这里只是占位
                _snakeNames[id] = SnakeNames.DefaultName;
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

            // 每局重新摆人 = 2P 回到体感控制；本会话若仍要 AI 接管，由 BootFlow 在 Start / 再来一局之后重新 Enable。
            ClearAiTakeover();

            // 自撞 / 贴墙诊断的边沿状态与 1 Hz 闸门一起归零：上一局末尾的重叠不该吞掉新一局的第一次上升沿
            _selfHits.Clear();
            _selfHitWho.Clear();
            _selfHitLens.Clear();
            _playerWallHugs.Clear();
            for (int i = 0; i < _selfHitOverlap.Length; i++) _selfHitOverlap[i] = false;
            for (int i = 0; i < _wallHug.Length; i++) _wallHug[i] = false;
            _selfHitLogSec = -1f;
            _wallLogSec = -1f;
            _swallowLogSec = -1f;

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
                s.Swallows = 0;
                s.FoodEaten = 0;
                s.Deaths = 0;
                // 大魔王计分的两个局内读数（复活用的 Snake.Reset 同样不清，否则死一次就把读数抹掉）
                s.HighSpeedSec = 0f;
                s.Pickups = 0;
                s.ResetPeakLength(GameConfig.Snake.StartSegments);
                s.ClearBuffs();
                s.SetFreeze(0f);
                s.SetImmune(0f);
            }
            for (int i = 0; i < _brains.Count; i++) _brains[i].ResetForNewRound();

            // ---- 清场：抹掉上一条命留下的身体，让出生点只避"本局已经摆上场的蛇" ----
            // 不这么做，第 2 局及以后所有蛇在各自 Reset 之前都还是活的，第 1 条 AI 就会去避上一局的 7 具尸体
            //（同一块位置只该避一次，而且"第 1 条没有避让对象"的渐进语义会直接消失）。
            // Kill 只切状态 / 清身体 / 留 _lastHead，下面每条蛇都会被 Reset 重新摆位，所以表现层无感。
            for (int i = 0; i < _snakes.Count; i++) _snakes[i].Kill(0f);

            // ---- 真人：固定出生点（双人左右分开 620），朝向 0 与原型一致 ----
            for (int i = 0; i < _players.Count; i++)
            {
                Vector2 spawn = PlayerSpawnPoint(i);
                _players[i].Reset(spawn.x, spawn.y, 0f, GameConfig.Snake.StartSegments);
                if (i < _camTargets.Count) _camTargets[i] = spawn;
            }

            // ---- AI：与复活共用 RespawnPlanner（避所有存活蛇的头 + 全身 ≥ SafeRadius；无解取网格最远点）----
            // 逐个放：Reset 之后 alive 才为 true，所以第 1 条只避真人、第 8 条要避前 7 条 —— 渐进避让天然成立。
            // 与旧 SpawnPlanner.SpawnPoint 的三点差别：避全身（不只头）、可用区收在"相机能居中"的矩形内、
            // 无解不再退回中心 ±300 而是取整张网格的最远点（见 RespawnPlanner 类注释）。
            for (int i = 0; i < _brains.Count; i++)
            {
                Snake s = _brains[i].Snake as Snake;
                if (s == null) continue;
                RespawnPlanner.Result pick = RespawnPlanner.Pick(
                    _snakes, GameConfig.Respawn.SafeRadius, _roundRng, _respawnPoints);
                Vector2 spawn = pick.Point;
                s.Reset(spawn.x, spawn.y, _spawner.InwardHeading(spawn), GameConfig.Snake.StartSegments);
                LogSpawn(s, pick, spawn);
            }

            // ---- 每局洗牌：风格与蛇头是两套独立洗牌，都只消耗单局随机流 ----
            AiStyle[] styles = AiRoster.AssignStyles(_roundRng, _brains.Count);
            for (int i = 0; i < _brains.Count; i++)
                _brains[i].SetStyle(styles != null && i < styles.Length ? styles[i] : null);
            AssignSkins();

            // ---- 食物：先按当前蛇身重建危险点再铺满（FoodField 的约定：不许用上一局的身体位置避让）----
            RebuildHazards();
            _foods.Reset();
            _foods.FillInitial(_hazards);

            // ---- 道具：开局直接铺满目标量（缺位时每隔 5 秒补一个）----
            _powerups.Reset();
            _powerups.FillInitial(_snakes);

            // ---- 相机注视点回到玩家 1 的蛇头 ----
            if (_players.Count > 0 && _camTargets.Count > 0) _camTargets[0] = _players[0].Head;

            RefreshRanking();
            RebuildRoster();
        }

        /// <summary>每六只 NPC 完整覆盖一轮角色；只分配外观，不动 AI 数量或行为风格。</summary>
        private void AssignSkins()
        {
            PoseSettings settings = PoseSettingsStore.Current;
            for (int i = 0; i < _players.Count; i++)
                ApplySkin(_players[i], i == 0 ? SkinCatalog.ResolveId(settings.SkinId)
                    : SkinCatalog.ResolveId(settings.EffectiveSkin2P));

            List<string> pool = new List<string>(SkinCatalog.Count);
            for (int i = 0; i < SkinCatalog.Count; i++)
            {
                string id = SkinCatalog.IdAt(i);
                if (id != SkinCatalog.DefaultId) pool.Add(id);
            }
            AiRoster.Shuffle(pool, _roundRng);
            for (int i = 0; i < _brains.Count; i++)
                ApplySkin((Snake)_brains[i].Snake, pool.Count > 0 ? pool[i % pool.Count] : "shocked");
            AssignAiNames();
        }

        private void ApplySkin(Snake snake, string id)
        {
            snake.SkinId = id;
            _skinIds[snake.Id] = id;
            _snakeColors[snake.Id] = "#" + ColorUtility.ToHtmlStringRGB(SkinCatalog.BodyColorOf(id));
        }

        /// <summary>
        /// 按本局皮肤给 AI 起名（<see cref="SnakeNames"/> 是唯一名字表）：
        /// 名字跟着**皮肤**走而不是跟着 AI 槽位走 —— 同一只 AI 下一局换了皮，榜上的名字也跟着换；
        /// 同一局两条 AI 撞皮时由名字表顺延备选名（再撞才加序号），保证 6~7 条名字互不重复。
        /// 只写 _snakeNames（纯展示），不碰皮肤 / 蛇 / 任何玩法判定；玩家名仍是 GameConfig.Round.PlayerNames。
        /// </summary>
        private void AssignAiNames()
        {
            SnakeNames.Assign(_skinIds, _playerCount, _brains.Count, _snakeNames);

            // 日志证据（验收口径）：每条 AI「皮肤 → 名字」一行 + 一行本局汇总
            for (int i = 0; i < _brains.Count; i++)
            {
                int id = _playerCount + i;
                Debug.Log("[Names] AI 皮肤=" + (_skinIds[id] == null ? "-" : _skinIds[id])
                    + " → 名=" + _snakeNames[id]);
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder(96);
            for (int i = 0; i < _brains.Count; i++)
            {
                if (i > 0) sb.Append(" / ");
                sb.Append(_snakeNames[_playerCount + i]);
            }
            bool unique = SnakeNames.AllUnique(_snakeNames, _playerCount, _brains.Count);
            Debug.Log("[Names] 本局 AI 名字 " + _brains.Count + " 个：" + sb + " · 互不重复=" + (unique ? "是" : "否"));
        }


        /// <summary>
        /// 开局（game.js 的 start()）：先 Reset 摆一局，再给真人挂 1.4 秒无敌 + 0.5 秒静止保护，然后发车。
        /// 双人模式两位玩家各算各的，互不影响。
        /// </summary>
        public void Start()
        {
            Reset();
            // 无玩家观战世界（主页动态背景）：8 条全是 AI，开局只把状态推到 Playing。
            // 没有真人可保护，也就不挂无敌 / 静止保护；计时与结算由 TickCore 的 IsSpectator 分支整段跳过。
            if (IsSpectator)
            {
                _state = WorldState.Playing;
                Debug.Log("[Spectator] 观战世界开局：" + _brains.Count + " 条全 AI · 真人 0 · 不计时 · 不结算 · 局序 "
                    + _roundIndex + " · 食物 " + _foods.Count);
                return;
            }
            float freezeSec = TuningRules.FreezeSeconds(_tuning);
            for (int i = 0; i < _players.Count; i++)
            {
                _players[i].SetImmune(GameConfig.Player.Immunity);
                _players[i].SetFreeze(freezeSec);
            }
            _state = WorldState.Playing;
            // 模式标记的落点日志：一局只有这一行，字符串口径固定（[Mode] 本局=普通 / 大魔王），
            // 用 grep 就能把「这一局到底开了哪个模式」从真机日志里捞出来。
            // 注意：大魔王模式的**规则差异本轮留空待填**，所以这里只报标记，不假装有额外效果。
            Debug.Log("[Mode] 本局=" + ModeLabel() + "（mode=" + _mode + " · 规则差异留空待填）");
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
        // 双人模式 · 2P 未准备 → AI 接管（只换控制来源，不换蛇）
        // ------------------------------------------------------------------

        /// <summary>
        /// 2P 未准备时 AI 接管的难度档（0~1）：0.5 = **中档**（设置面板文案「0.5 旧版手感」；
        /// 压迫机制在 level ≤ 0.5 时恒为 0，所以接管 AI 不会突然比玩家选的难度更凶）。
        /// 为什么固定中档而不是跟随设置：玩家没在操作 2P，接管强度不该被 1P 调过的「AI 对手难度」连带改变。
        /// </summary>
        public const float TakeoverAiLevel = 0.5f;

        /// <summary>
        /// 接管 AI 的个体转向能力：skill 区间 [0.62, 0.96] 的中值（写进日志 / AiDebug）。
        /// 注意玩家蛇的 turnMul 构造时恒为 1（Brain 的实际转向由每帧 TurnEase × 曲率上限决定），
        /// 所以这个值不会改物理，只作为「中档」的读数。
        /// </summary>
        public const float TakeoverAiSkill = (GameConfig.Ai.SkillMin + GameConfig.Ai.SkillMax) * 0.5f;

        /// <summary>
        /// 「AI 代玩」总开关（标题页 <c>poseSnakeAiPlay</c>，默认关）：true 时 <see cref="EnableAiTakeover"/>
        /// **允许接管单人模式的 1P**（默认只允许接管双人模式的 2P：那是「2P 3 秒没准备」的兜底路径）。
        /// 只放宽这一条守卫，不改任何一局规则 —— 接管本身仍走同一个 Brain / 同一条「只换控制来源」的路径
        /// （蛇、皮肤、昵称、相机、结算身份一概不动）。由 BootFlow 在每局 Start 之前写入。
        /// </summary>
        public bool AiPlayMode { get; set; }

        // ------------------------------------------------------------------
        // 模式标记（普通 / 大魔王）：本局"开的是哪个模式"的唯一世界层读数
        // ------------------------------------------------------------------

        /// <summary>模式 id：普通模式（= 现在包内的规则；2 分钟限时 + AI 现有强度）。</summary>
        public const string ModeNormal = "normal";

        /// <summary>模式 id：大魔王模式（= 原「竞技模式」改名；v1 = 跨局计分 + 段位，只有本模式计分）。</summary>
        public const string ModeDemon = "demon";

        private string _mode = ModeNormal;

        /// <summary>
        /// 本局模式标记（<see cref="ModeNormal"/> / <see cref="ModeDemon"/>）。
        /// 由 BootFlow 在选择模式页确定后写入、每局 <see cref="Start"/> 之前落一次（跨局保留）；
        /// <see cref="Reset"/> **不清**它（模式是"这一场怎么打"的设定，不是"这一局打到哪"的进度）。
        /// 读它的地方：BootFlow 的结算接线（<see cref="DemonScore.ShouldScore"/>：只有大魔王 + 单人才计分）。
        /// 局内规则本身不变（2 分钟限时 + AI 现有强度），v1 的差异全部在跨局计分与段位。
        /// </summary>
        public string Mode
        {
            get { return _mode; }
            set { _mode = string.IsNullOrEmpty(value) ? ModeNormal : value; }
        }

        /// <summary>本局是否大魔王模式（计分分支 / 日志从这里取）。</summary>
        public bool DemonMode
        {
            get { return _mode == ModeDemon; }
        }

        /// <summary>模式 id → 中文读数（日志 / 诊断用）。</summary>
        public string ModeLabel()
        {
            return _mode == ModeDemon ? "大魔王" : "普通";
        }

        /// <summary>
        /// 让第 playerIndex 位真人改由 AI 接管（双人模式 1P 已准备、2P 3 秒没准备 → BootFlow 调这里；
        /// 或者标题页「AI 代玩」开着 → BootFlow 对每个玩家槽位都调一次）。
        /// 复用 Ai/Brain：与 AI 对手完全同一套决策（觅食 / 探路 / 避让 / 防绕圈），
        /// 只是每帧的控制量从 Brain.Think 取，不再读 PoseSlot；蛇本身、皮肤、昵称、相机、结算身份一概不动。
        /// **单人模式默认拒绝**（打 warning 返回 false）：只有标题页「AI 代玩」开着（<see cref="AiPlayMode"/>）时
        /// 才会接管 1P —— 单人的 1P 不能被悄悄换成 AI，必须由玩家在标题页显式打开。
        /// 幂等；每局 Reset 会清掉，跨局保持由 BootFlow 在每局 Start 之后重新调用。
        /// </summary>
        public bool EnableAiTakeover(int playerIndex)
        {
            if (playerIndex < 0 || playerIndex >= _players.Count) return false;
            if (_playerCount < 2 && !AiPlayMode)
            {
                Debug.LogWarning("[AiTakeover] 单人模式不接管：EnableAiTakeover(" + playerIndex + ") 被拒绝（只有双人模式的 2P 会被接管；"
                    + "标题页「AI 代玩」打开后才允许接管单人 1P）");
                return false;
            }
            if (_playerAutopilot[playerIndex] != null) return true;

            Snake snake = _players[playerIndex];
            if (snake == null) return false;

            // 固定中档：只有这个 Brain 读这份 Tuning（Brain 的 fixedTune 重载），全局 TuningStore / 其他 AI 不受影响。
            Tuning mid = Tuning.Default.Clamped();
            mid.AiLevel = TakeoverAiLevel;

            DeterministicRng decisionRng = AiRandomStreams.CreateDecisionStream(_roundIndex, snake.Id);
            Brain brain = new Brain(snake, decisionRng, TakeoverAiSkill, mid);
            _playerAutopilot[playerIndex] = brain;

            Debug.Log("[AiTakeover] player" + playerIndex + " 由 AI 接管（P" + (playerIndex + 1) + " · id=" + snake.Id
                + "）· 难度=中(" + TakeoverAiLevel.ToString("F2", CultureInfo.InvariantCulture) + ")"
                + " · 昵称=" + NameOf(snake.Id)
                + " · 皮肤=" + (string.IsNullOrEmpty(snake.SkinId) ? "-" : snake.SkinId)
                + " · 外观 / 相机 / 结算身份不变，只把控制来源换成 Brain");
            return true;
        }

        /// <summary>第 playerIndex 位真人当前是否由 AI 接管（越界 / 未接管 = false）。</summary>
        public bool IsAiControlled(int playerIndex)
        {
            return playerIndex >= 0 && playerIndex < _playerAutopilot.Length && _playerAutopilot[playerIndex] != null;
        }

        /// <summary>第 playerIndex 位真人当前的接管 Brain（null = 仍由体感输入控制）；离线断言 / 调试 HUD 用。</summary>
        public Brain AiControllerOf(int playerIndex)
        {
            if (playerIndex < 0 || playerIndex >= _playerAutopilot.Length) return null;
            return _playerAutopilot[playerIndex];
        }

        /// <summary>清掉全部 AI 接管（每局 Reset 调；是否重新接管由 BootFlow 的会话状态决定）。</summary>
        private void ClearAiTakeover()
        {
            for (int i = 0; i < _playerAutopilot.Length; i++) _playerAutopilot[i] = null;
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
            // 观战世界（playerCount = 0）**不计时**：这一段整段跳过，_clock 一直停在 DurationSec，
            // 因此永远不会有 Expired → 不会走到 FinishRound（不结算）。除此外帧序一字未改。
            if (!IsSpectator)
            {
                RoundClock.Signal signal = _clock.Tick(rdt);
                if ((signal & RoundClock.Signal.LastCall) != 0) EmitLastCall();
                if ((signal & RoundClock.Signal.Expired) != 0)
                {
                    FinishRound();
                    return;
                }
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
            StepRepulsion(sdt);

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
                    // 控制来源二选一：2P 被 AI 接管时走 Brain（与 AI 对手同一套决策），否则走体感信号。
                    // 只在这里分流，Snake / 碰撞 / 相机 / 结算都不知道也不关心是谁在操作。
                    Brain autopilot = (i < _playerAutopilot.Length) ? _playerAutopilot[i] : null;
                    ControlInput control;
                    if (autopilot != null)
                    {
                        control = autopilot.Think(this, dt, _time);
                        _roster.SetMistake(p.Id, autopilot.Mistake);
                    }
                    else
                    {
                        control = ResolvePlayerControl(i, signals, controls);
                    }
                    p.Update(dt, control, _tuning);
                    // 大魔王计分读数（第 3 个新读数）：伸手保持高速的累计时长。
                    // 判据是**姿态量** distN ≥ DemonScore.HighSpeedDistN（写死的 0.75，绝不读玩家的起速 / 满速滑杆）；
                    // 每帧只加一个 float。distN 只有体感来源有值（AI 接管 / 键盘源 / 姿态丢失都是 0 → 自然不累加），
                    // 而且它与吃道具加速是两个独立量（道具加速是 Snake.RecomputeSpeed 里的另一个乘子）。
                    if (DemonScore.CountsHighSpeed(control.DistN)) p.HighSpeedSec += dt;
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

        /// <summary>Apply the strongest eligible radial field, once per target per simulation step.</summary>
        private void StepRepulsion(float dt)
        {
            if (!(dt > 0f)) return;
            bool hasSource = false;
            for (int i = 0; i < _snakes.Count; i++)
            {
                Snake s = _snakes[i];
                _repulsionHeads[i] = s.Head;
                _repulsionSources[i] = s.Alive && !s.Frozen && s.HasBuff(PowerupType.Repulsion);
                hasSource |= _repulsionSources[i];
            }
            if (!hasSource) return;
            float radius = GameConfig.Powerups.Repulsion.Radius;
            for (int i = 0; i < _snakes.Count; i++)
            {
                Snake target = _snakes[i];
                if (!target.Alive || target.Frozen) continue;
                Vector2 head = _repulsionHeads[i];
                float best2 = radius * radius;
                int source = -1;
                for (int j = 0; j < _snakes.Count; j++)
                {
                    if (i == j || !_repulsionSources[j]) continue;
                    Vector2 center = _repulsionHeads[j];
                    float d2 = MathUtil.Dist2(head.x, head.y, center.x, center.y);
                    if (d2 >= best2) continue;
                    best2 = d2;
                    source = j;
                }
                if (source < 0) continue;
                float distance = Mathf.Sqrt(best2);
                // Coincident heads have no radial direction. Don't create an artificial head-on contact.
                if (distance <= 1e-4f) continue;
                Vector2 dir = (head - _repulsionHeads[source]) / distance;
                float maxStep = GameConfig.Powerups.Repulsion.MaxSpeed * dt;
                float step = Mathf.Min(radius - distance, maxStep * (1f - distance / radius));
                target.TryRepulsionMove(dir * step, _snakes);
            }
        }

        // ------------------------------------------------------------------
        // 4.6 碰撞 + 死亡落地
        // ------------------------------------------------------------------

        private void StepCollisions()
        {
            // 复用 CollisionRules：墙 / 自撞（玩家从第 9 节扫、AI 从第 12 节扫，判定半径都是 0.95r）
            // → 头撞头 → 头撞他人躯干。三处判定都按视觉半径算（见 CollisionRules 类注释的难度说明）。
            // 它当场判定生死并挂 500ms 无敌；成长 / 散落 / 击杀数 / 反馈留给下面按事件顺序结算。
            // 自撞免死（玩家与 AI 同一口径）：判定照跑，但 CollisionRules 不 Kill、不出 CollisionEvent
            //（因此这里也不会散落 / 飘字 / 震屏），只把"被免死的蛇"填进 _selfHits 供下面补一行边沿诊断。
            // 玩家撞墙免死（「撞墙即死」开关关掉时）同理：裁决层只把头顶回 WallPad + 1.12r 判定线，
            // 被免死的玩家填进 _playerWallHugs，下面补一行 [Wall] 边沿诊断（同样 1 Hz 上限）。
            CollisionRules.Resolve(_snakes, _deathEvents, GameConfig.Player.RespawnDelay, GameConfig.Ai.RespawnDelay,
                _selfHits, _playerWallHugs);
            for (int i = 0; i < _deathEvents.Count; i++) SettleDeath(_deathEvents[i]);
            ReportSelfHits();
            ReportPlayerWallHugs();
        }

        /// <summary>自撞诊断的最小间隔（秒）：同一秒内无论抖几次重叠都只留一行。</summary>
        private const float SelfHitLogIntervalSec = 1f;

        /// <summary>
        /// 自撞免死的诊断（玩家与 AI 同一口径）：**只在"不重叠 → 重叠"的那一帧**记一次，
        /// 合成一行 `[SelfHit] 自撞已免疫 P1/AI3 · 78/54 节（t=12.3s）`，全局最多 1 Hz。
        /// 为什么这么抠：自撞判定每帧都跑（O(节数)），AI 还会反复蹭自己的身体，无条件打就是几百行/秒刷屏，
        /// 信息量却只有"刚咬到自己"那一次。1 Hz 闸门关着时把上升沿攒进 _selfHitWho / _selfHitLens、
        /// 开闸后一次打出，所以既不刷屏也不丢事件（节数取的是上升沿那一帧的值）。
        /// 这里不产出 WorldEvent、不播音效、不改任何蛇 / 世界状态 —— 免死路径对玩法（HUD / 结算 / 音效）零副作用。
        /// </summary>
        private void ReportSelfHits()
        {
            // 玩家与 AI 一起扫：_snakes 的顺序是真人在前、AI 在后，所以一行的顺序稳定可读
            for (int i = 0; i < _snakes.Count; i++)
            {
                Snake s = _snakes[i];
                int slot = s.Id;
                if (slot < 0 || slot >= _selfHitOverlap.Length) continue;

                bool overlap = false;
                for (int k = 0; k < _selfHits.Count; k++)
                {
                    if (ReferenceEquals(_selfHits[k], s))
                    {
                        overlap = true;
                        break;
                    }
                }

                bool rise = overlap && !_selfHitOverlap[slot];
                // 死亡 / 复活期间 overlap 必为 false，所以下一次重叠仍算上升沿（不需要额外清状态）
                _selfHitOverlap[slot] = overlap;
                if (!rise) continue;

                // 昵称口径与 [AiDeath] / [Spawn] 一致：真人 P1/P2，AI AI1..AI7
                string name = s.IsPlayer ? "P" + (s.PlayerIndex + 1) : "AI" + (s.Id - _playerCount + 1);
                // 同一个 1 秒窗口里先合后分再合（AI 蹭自己身体会抖）也只留一次，别把自己写成一串
                if (_selfHitWho.Contains(name)) continue;
                _selfHitWho.Add(name);
                _selfHitLens.Add(s.Length);
            }

            if (_selfHitWho.Count == 0) return;
            if (_selfHitLogSec >= 0f && _time - _selfHitLogSec < SelfHitLogIntervalSec) return;

            _selfHitLogSec = _time;
            string who = _selfHitWho[0];
            string lens = _selfHitLens[0].ToString(CultureInfo.InvariantCulture);
            for (int i = 1; i < _selfHitWho.Count; i++)
            {
                who += "/" + _selfHitWho[i];
                lens += "/" + _selfHitLens[i].ToString(CultureInfo.InvariantCulture);
            }
            Debug.Log("[SelfHit] 自撞已免疫 " + who + " · " + lens + " 节（t="
                + _time.ToString("F1", CultureInfo.InvariantCulture) + "s）");
            _selfHitWho.Clear();
            _selfHitLens.Clear();
        }

        /// <summary>撞墙免疫诊断的最小间隔（秒）：同一秒内无论贴墙多少次都只留一行。</summary>
        private const float WallLogIntervalSec = 1f;

        /// <summary>
        /// 玩家撞墙免死的诊断：**只在"未贴墙 → 贴墙"的那一帧**打一行
        /// `[Wall] 玩家撞墙已免疫（P1 · 78 节）`，且全局最多 1 Hz。
        /// 为什么这么抠：贴墙时每一帧都会命中判定并被夹回来，无条件打就是 60 行/秒刷屏，信息量却只有"刚贴上墙"那一次。
        /// 这里不产出 WorldEvent、不播音效、不改任何蛇 / 世界状态 —— 免死路径对玩法（HUD / 结算 / 音效）零副作用。
        /// </summary>
        private void ReportPlayerWallHugs()
        {
            for (int i = 0; i < _players.Count; i++)
            {
                Snake p = _players[i];
                bool hug = false;
                for (int k = 0; k < _playerWallHugs.Count; k++)
                {
                    if (ReferenceEquals(_playerWallHugs[k], p))
                    {
                        hug = true;
                        break;
                    }
                }

                int slot = (p.PlayerIndex >= 0 && p.PlayerIndex < _wallHug.Length) ? p.PlayerIndex : 0;
                bool rise = hug && !_wallHug[slot];
                // 死亡 / 复活期间 hug 必为 false，所以下一次贴墙仍算上升沿（不需要额外清状态）
                _wallHug[slot] = hug;
                if (!rise) continue;

                if (_wallLogSec >= 0f && _time - _wallLogSec < WallLogIntervalSec) continue;
                _wallLogSec = _time;
                Debug.Log("[Wall] 玩家撞墙已免疫（P" + (slot + 1) + " · " + p.Length + " 节）");
            }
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

            // ---- 0. AI 死亡原因一行读数（[AiDeath]）----
            // 只记 AI：玩家死亡的反馈已经由 WorldEvent / 飘字 / 震屏承担，日志再记一遍没有信息量。
            // 为什么要这一行：AI 自撞率（GDD 3.8-VI，目标「自撞死亡 / AI 全部死亡 ≈ 30%」）以前只能靠离线统计，
            // 在编辑器 / 真机跑一局从日志里读不到任何死因；而 CollisionOutcome 只在世界层这一层可读。
            // 频率 = 每次 AI 死亡一行（实测 26 行/局，约 4.6 秒一行），不是每帧路径。
            if (!victim.IsPlayer)
            {
                Debug.Log("[AiDeath] t=" + _time.ToString("F1", CultureInfo.InvariantCulture)
                    + " id=" + victim.Id
                    + " cause=" + death.Outcome
                    + " len=" + death.LoserLength
                    + " killer=" + (death.Killer == null
                        ? "-"
                        : ((death.Killer.IsPlayer ? "P" : "AI") + death.Killer.Id)));
            }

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
        /// eaten = 正面吞并（头撞头、长短分明）→ 额外记一次 <see cref="Snake.Swallows"/> 并打一行 [Swallow]；
        /// eaten = false（侧撞 / 围杀）→ 只记 Kills，Swallows 不动。两个计数就是这么分开的，不靠 Kills 反推。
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
            winner.Kills++;   // 全部击杀：侧撞 / 围杀 / 正面吞并都算（只做统计，不参与名次裁决）

            Snake snake = winner as Snake;
            if (snake != null)
            {
                // 正面吞并 = 独立计数，只按**事件类型**（eaten = HeadOnSwallow）加，绝不从 Kills 反推。
                // 名次裁决第三级只读 Swallows：侧撞 / 围杀再多也换不来名次（飞书 3.4 / 3.7）。
                if (eaten)
                {
                    snake.Swallows++;
                    LogSwallow(snake);
                }
                snake.SetHeadPulse(WorldConstants.KillPulse);
            }
        }

        /// <summary>[Swallow] 读数的最小间隔（秒）：同一秒内最多一行。</summary>
        private const float SwallowLogIntervalSec = 1f;

        /// <summary>
        /// 正面吞并一行读数（1 Hz 上限）：<c>[Swallow] P1 正面吞并 +1（累计 3）</c>。
        /// 只记正面吞并（<see cref="CollisionOutcome.HeadOnSwallow"/>）；侧撞 / 围杀只加 Kills，不打这一行。
        /// 被 1 Hz 闸门丢掉的那几次不会丢信息：下一次读数里的「累计」是本局累计值。
        /// </summary>
        private void LogSwallow(Snake winner)
        {
            if (winner == null) return;
            if (_swallowLogSec >= 0f && _time - _swallowLogSec < SwallowLogIntervalSec) return;
            _swallowLogSec = _time;

            string who = winner.IsPlayer
                ? "P" + (winner.PlayerIndex + 1).ToString(CultureInfo.InvariantCulture)
                : "AI" + winner.Id.ToString(CultureInfo.InvariantCulture);
            Debug.Log("[Swallow] " + who + " 正面吞并 +1（累计 "
                + winner.Swallows.ToString(CultureInfo.InvariantCulture) + "）");
        }

        // ------------------------------------------------------------------
        // 5. 死亡 / 复活
        // ------------------------------------------------------------------

        /// <summary>
        /// 真人复活：选点交给 <see cref="RespawnPlanner"/> —— 到**所有**活蛇（头 + 每一节身体）都 ≥
        /// GameConfig.Respawn.SafeRadius(900)，并且落点收在"相机能把蛇头摆在画面正中"的矩形里
        ///（否则 CameraRig.ClampCenter 会把镜头钉在墙边，蛇头永远偏出正中）。
        /// 朝向世界中心 ±0.85，1.4 秒无敌 + 0.5 秒静止保护；**相机注视点当场换成新蛇头**，
        /// 配合同一帧 ArenaPresenter 的 Snap（"上一帧死的、这一帧活了"是硬信号），镜头不做平滑过渡。
        /// 飘字「复活」。
        /// </summary>
        private void RespawnPlayer(Snake p)
        {
            RespawnPlanner.Result pick = RespawnPlanner.Pick(
                _snakes, GameConfig.Respawn.SafeRadius, _roundRng, _respawnPoints);
            Vector2 spawn = pick.Point;
            p.Reset(spawn.x, spawn.y, _spawner.InwardHeading(spawn), GameConfig.Snake.StartSegments);
            p.SetImmune(GameConfig.Player.Immunity);
            p.SetFreeze(TuningRules.FreezeSeconds(_tuning));

            // 2P 由 AI 接管时，复活也要清掉上一个身体留下的目标 / 决策缓存（与 RespawnAI 同一口径），
            // 否则重生后第一秒会继续朝死前的食物点走。
            Brain autopilot = (p.PlayerIndex >= 0 && p.PlayerIndex < _playerAutopilot.Length)
                ? _playerAutopilot[p.PlayerIndex]
                : null;
            if (autopilot != null) autopilot.ResetForNewRound();

            if (p.PlayerIndex >= 0 && p.PlayerIndex < _camTargets.Count) _camTargets[p.PlayerIndex] = spawn;

            LogRespawn("P" + (p.PlayerIndex + 1), p, pick, spawn);

            WorldEvent text = new WorldEvent();
            text.Kind = WorldEventKind.FloatText;
            text.Own = true;
            text.Text = WorldConstants.TextRespawn;
            text.Color = ColorOf(p.Id);
            text.Position = spawn;
            _events.Add(text);
        }

        /// <summary>
        /// AI 重生：与玩家走**同一个**选点器（到所有活蛇全身 ≥ SafeRadius、相机可居中的矩形内），
        /// 朝向世界中心 ±0.85，900ms 无敌 + 静止保护，并清空目标 / 决策缓存 / 走神状态
        ///（Brain.ResetForNewRound + LoopGuard + SelfAvoidance）。AI 不占相机，所以不写 _camTargets。
        /// </summary>
        private void RespawnAI(Snake s, Brain brain)
        {
            RespawnPlanner.Result pick = RespawnPlanner.Pick(
                _snakes, GameConfig.Respawn.SafeRadius, _roundRng, _respawnPoints);
            Vector2 spawn = pick.Point;
            s.Reset(spawn.x, spawn.y, _spawner.InwardHeading(spawn), GameConfig.Snake.StartSegments);
            s.SetImmune(WorldConstants.AiRespawnImmunitySec);
            s.SetFreeze(TuningRules.FreezeSeconds(_tuning));
            if (brain != null) brain.ResetForNewRound();
            LogRespawn("AI " + (s.Id - _playerCount + 1), s, pick, spawn);
        }

        /// <summary>
        /// `[Respawn]` 一行读数：选点坐标 / 到最近敌人的距离 / 是否降级 / 参与避让的敌人条数与点数。
        /// 真人再加"相机注视点 vs 蛇头"的偏移 —— 必须是 0.00，不为 0 就说明镜头没贴住蛇头（要求 1 的硬指标）。
        /// 只在重生时打（一局大约 10~40 行），不在每帧路径上。
        /// </summary>
        private void LogRespawn(string who, Snake s, RespawnPlanner.Result pick, Vector2 spawn)
        {
            string nearest = pick.LivingPoints > 0
                ? pick.NearestDist.ToString("F1", CultureInfo.InvariantCulture)
                : "∞";

            string line = "[Respawn] " + who
                + " 选点=(" + spawn.x.ToString("F0", CultureInfo.InvariantCulture)
                + "," + spawn.y.ToString("F0", CultureInfo.InvariantCulture) + ")"
                + " 最近敌人=" + nearest
                + " 阈值=" + pick.MinAllowed.ToString("F0", CultureInfo.InvariantCulture)
                + " 路径=" + (pick.GridUsed ? "网格最远点" : "随机撒点")
                + (pick.Degraded ? " 降级=是(无满足点)" : " 降级=否")
                + " 候选=" + pick.Candidates
                + " 敌人=" + pick.LivingSnakes + "条/" + pick.LivingPoints + "点";

            int pane = s.PlayerIndex;
            if (pane >= 0 && pane < _camTargets.Count)
            {
                Vector2 cam = _camTargets[pane];
                Vector2 head = s.Head;
                float off = Mathf.Sqrt(MathUtil.Dist2(cam.x, cam.y, head.x, head.y));
                line += " 镜头目标=(" + cam.x.ToString("F0", CultureInfo.InvariantCulture)
                    + "," + cam.y.ToString("F0", CultureInfo.InvariantCulture) + ")"
                    + " 与蛇头偏移=" + off.ToString("F2", CultureInfo.InvariantCulture);
            }

            Debug.Log(line);
        }

        /// <summary>
        /// `[Spawn]` 一行读数（只在开局摆位时打，一局 7 行，不是每帧路径）：
        /// 「敌人=1条/16点 → 7条/112点」就是"已在场蛇渐进加入避让"的证据；路径 / 降级 与 [Respawn] 同一口径。
        /// 开局点由 RespawnPlanner 出（与复活同一条选点器），所以两处日志的阈值 / 路径 / 降级含义完全一致。
        /// </summary>
        private void LogSpawn(Snake s, RespawnPlanner.Result pick, Vector2 spawn)
        {
            string nearest = pick.LivingPoints > 0
                ? pick.NearestDist.ToString("F1", CultureInfo.InvariantCulture)
                : "∞";

            Debug.Log("[Spawn] AI " + (s.Id - _playerCount + 1)
                + " 选点=(" + spawn.x.ToString("F0", CultureInfo.InvariantCulture)
                + "," + spawn.y.ToString("F0", CultureInfo.InvariantCulture) + ")"
                + " 最近敌人=" + nearest
                + " 阈值=" + pick.MinAllowed.ToString("F0", CultureInfo.InvariantCulture)
                + " 路径=" + (pick.GridUsed ? "网格最远点" : "随机撒点")
                + (pick.Degraded ? " 降级=是(无满足点)" : " 降级=否")
                + " 候选=" + pick.Candidates
                + " 敌人=" + pick.LivingSnakes + "条/" + pick.LivingPoints + "点");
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

                // 大魔王计分读数（第 2 个新读数）：道具拾取次数（吃豆不算 —— 吃豆走 EatOne，不经过这里）。
                // 只做大魔王计分的读数，AI 也照常 +1（结算只读真人那一行），对玩法零影响。
                _snakes[i].Pickups++;

                WorldEvent e = new WorldEvent();
                e.Kind = WorldEventKind.Pickup;
                e.Position = picked.Pos;
                e.Color = picked.Color;
                e.Powerup = picked.Type;
                e.DurationSec = picked.DurationSec;
                e.Radius = picked.Radius;
                e.Own = _snakes[i].IsPlayer;
                e.SnakeId = _snakes[i].Id;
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

            if (snake.HasBuff(PowerupType.Gluttony))
            {
                // Absolute total increments while active, including for AI. FoodEaten still increments only once.
                snake.Grow(food.Big ? GameConfig.Powerups.Gluttony.BigFoodGrowth : GameConfig.Powerups.Gluttony.FoodGrowth);
            }
            else if (snake.IsPlayer)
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
        /// 排名按「结束瞬间长度降序 → 死亡少 → 正面吞并多 → 峰值长 → id 小」，死亡期间长度记 0。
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
                row.Swallows = s.Swallows;
                row.Deaths = s.Deaths;
                row.FoodEaten = s.FoodEaten;
                // 大魔王计分的两个读数跟着结算快照走（结算页 / DemonScore.InputFromResult 只读快照，不反查活蛇）
                row.HighSpeedSec = s.HighSpeedSec;
                row.Pickups = s.Pickups;
                row.Alive = s.Alive;
                row.RespawnLeftSec = s.RespawnLeftSec;
                _liveRows.Add(row);
            }
            Ranking.SortAndRank(_liveRows);
        }

        /// <summary>
        /// 重建展示快照（M5/M6 的唯一展示数据源）。走神标记由 Boot 用 SetMistake 写入，这里逐行保留。
        /// **按名次升序生成**（第 1 名在第 0 行）：名次的唯一真相源是 <see cref="RefreshRanking"/>，
        /// 这里先用它把当前名次算好，再照顺序逐条写快照并把 Rank 一起带过去。
        /// 为什么必须排：HUD 的实时榜照抄快照的下标当"从上往下第几行"，按蛇 id 顺序生成时，
        /// 榜只在左边挂一个名次数字、行不跟着名次动，「前 3 名高亮」也会高亮到固定位置的那三条蛇
        /// （GDD 3.10-I / 飞书 6.1 的「实时榜单」是可读的名次表，不是固定花名册）。
        /// </summary>
        private void RebuildRoster()
        {
            RefreshRanking();

            _roster.Begin();
            for (int i = 0; i < _liveRows.Count; i++)
            {
                Ranking.Row row = _liveRows[i];
                Snake s = SnakeOfId(row.Id);
                if (s == null) continue;
                RosterEntry e = new RosterEntry();
                e.Id = s.Id;
                e.Rank = row.Rank;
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
                e.Swallows = s.Swallows;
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

        /// <summary>按 id 找蛇实体（场上恒 8 条，线性扫描；只给展示快照重建用，不参与任何玩法判定）。</summary>
        private Snake SnakeOfId(int id)
        {
            for (int i = 0; i < _snakes.Count; i++)
            {
                if (_snakes[i].Id == id) return _snakes[i];
            }
            return null;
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

        /// <summary>
        /// 某条蛇的当前速度（世界像素/秒）；死亡 / 取不到时返回 0（Brain 会退回 BaseSpeed）。
        /// **静止保护期（Frozen）也返回 0**：复活 / 开局这 0.5 秒里蛇是被钉住的，它的真实位移速度就是 0。
        /// 为什么必须这样（真机 + 编辑器实测，不是推测）：
        ///   相机的前瞻长度 = ViewRules.Lookahead(speed)（满速 240 单位）。如果这里返回"按长度算出来的速度"，
        ///   那么复活后的每一帧（玩家还在静止保护期、头一动不动）相机会在 ~0.3 秒内漂到蛇头前方 240 单位 ——
        ///   实测症状：重生后第一个 1 Hz [Diag] 采样里 head 仍等于重生点（说明还在冻结中），
        ///   而 camPos 已经领先头 240.0 单位，蛇头被顶到画面边缘。相机侧只在"复活那一帧"把前瞻清零，
        ///   往后帧仍按 speed 算前瞻，所以必须在**速度的口径**上就把冻结期算成 0。
        /// 副作用核对（改之前逐个查过）：全工程只有三处读它 ——
        ///   ArenaPresenter（前瞻，本意）、BootDiag 的 1 Hz 读数、Brain 的拦截预判 / 防绕圈积分。
        ///   HUD 的速度条 / 减速动画读的是 Snake.Speed 与 PoseSpeed，不经过本方法，因此不受影响。
        /// 静止期结束后速度回到正常值，前瞻随之回来（相机平滑跟出去，不是跳变）。
        /// </summary>
        public float SpeedOf(ISnake snake)
        {
            Snake s = snake as Snake;
            if (s == null || !s.Alive || s.Frozen) return 0f;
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

        /// <summary>
        /// 是否是**无玩家观战世界**（主页背景：8 条全 AI 真跑一局，不计时、不结算）。
        /// 判定只看 playerCount = 0 这一档配置（见 <see cref="ClampPlayerCount"/>），它只影响三处：
        ///   ① 建蛇时 8 条全是 AI（BuildSnakes 的真人段为空，AI 的 id 从 0 起）；
        ///   ② TickCore 不推进单局时钟 → 永远不会 Expired → 永不结算（"不计时 / 不结算"就在这里落地）；
        ///   ③ StepStats 的「历史最长长度」只统计真人，所以天然不写存档 —— 观战不污染玩家存档。
        /// </summary>
        public bool IsSpectator
        {
            get { return _playerCount <= 0; }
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

        /// <summary>昵称（"你" / "玩家 2" / AI 按本局皮肤起的名字，如「辣条蛇」「奥斯卡蛇」）；越界返回 null。</summary>
        public string NameOf(int snakeId)
        {
            return InRange(snakeId) ? _snakeNames[snakeId] : null;
        }

        /// <summary>主色（#RRGGBB）；越界返回 null。</summary>
        public string ColorOf(int snakeId)
        {
            return InRange(snakeId) ? _snakeColors[snakeId] : null;
        }

        /// <summary>局内名册和结算快照的造型 key 与蛇的皮肤 id 完全相同（包括玩家）。</summary>
        public string HeadStyleOf(int snakeId)
        {
            return SkinIdOf(snakeId);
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

        /// <summary>
        /// 真人数夹取：**0 = 无玩家观战世界**（主页动态背景的特殊配置，8 条全 AI、不计时、不结算），
        /// 其余照旧夹在 [MinPlayers, MaxPlayers]（1~2）。0 只能由创建观战世界的一方显式传入 ——
        /// 界面上的人数选择永远只产生 1 / 2，不会走到这里。
        /// </summary>
        private static int ClampPlayerCount(int count)
        {
            if (count <= 0) return 0;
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

    /// <summary>
    /// 重生选点（GameWorld.RespawnPlayer / RespawnAI 的唯一实现，与 GameWorld 同文件便于一起读）。
    /// 玩法职责：回答"这次重生放哪" —— 两条硬约束：
    ///   1) 到**所有**存活蛇的**头 + 每一节身体**的中心距离 ≥ safeRadius（GameConfig.Respawn.SafeRadius = 900）；
    ///   2) 落点必须在"相机能把蛇头摆在画面正中"的矩形里（躲开世界边缘 SpawnMargin + 视野半宽/半高内缩），
    ///      否则 CameraRig.ClampCenter 会把镜头钉在墙边，蛇头永远偏出正中 —— 这是要求 1 的几何前提。
    /// 流程：先随机撒点（命中约束就采用，保留随机感）→ 撒点全落空则改用**网格最远点采样**
    ///（取"到最近敌人距离最大"的格点）。语义上"降级"只有一个含义：**整张网格上也没有点满足门槛**，
    /// 此时选中的就是最远点；网格找到了满足点则只是换了搜索方式（日志里 路径=网格最远点 / 降级=否）。
    /// 纯 C#：只读 ISnake 的位置与 DeterministicRng，不碰任何 UnityEngine 对象，所以能离线断言
    ///（tools/respawn-assert）。随机只走单局随机流，不许 UnityEngine.Random。
    /// </summary>
    public static class RespawnPlanner
    {
        /// <summary>一次选点的结果（字段全部进 [Respawn] 日志）。</summary>
        public struct Result
        {
            /// <summary>重生点（世界坐标，已收在可用矩形内）。</summary>
            public Vector2 Point;

            /// <summary>该点到最近敌人（头或任一节身体）的中心距离；场上没有敌人时为 +∞。</summary>
            public float NearestDist;

            /// <summary>本次使用的门槛（= 调用方传入的 safeRadius；日志用）。</summary>
            public float MinAllowed;

            /// <summary>
            /// true = 实际走的是"网格最远点"搜索（随机撒点没命中，或命中了但需要比最远点更保险）。
            /// 注意它与 Degraded 不是一回事：网格也可能找到满足门槛的点。
            /// </summary>
            public bool GridUsed;

            /// <summary>true = 没有任何候选满足 ≥ MinAllowed（"降级"的唯一含义），此时 Point 是全场最远点。</summary>
            public bool Degraded;

            /// <summary>实际评估过的候选点数量（随机撒点 + 降级网格）。</summary>
            public int Candidates;

            /// <summary>参与避让的存活蛇条数（死亡 / 复活倒计时中的不算）。</summary>
            public int LivingSnakes;

            /// <summary>参与避让的身体点数（每蛇 Length 个，含头）。</summary>
            public int LivingPoints;
        }

        /// <summary>
        /// 可用矩形：世界边界内缩 = max(WorldConstants.SpawnMargin, 视野半宽 / 半高)。
        /// 视野那一项更严（800 / 450 &gt; 280），所以实际生效的永远是"相机能居中"这一条。
        /// </summary>
        public static Rect Area()
        {
            float edge = WorldConstants.SpawnMargin;
            float insetX = Mathf.Max(edge, GameConfig.Respawn.ViewInsetX);
            float insetY = Mathf.Max(edge, GameConfig.Respawn.ViewInsetY);
            float w = GameConfig.World.Width;
            float h = GameConfig.World.Height;

            float x0 = insetX;
            float y0 = insetY;
            float x1 = w - insetX;
            float y1 = h - insetY;

            // 世界被调小到"两边内缩都放不下"时退回纯 SpawnMargin，保证矩形永远非空（调试改配置时不许抛）
            if (!(x1 > x0)) { x0 = edge; x1 = Mathf.Max(x0 + 1f, w - edge); }
            if (!(y1 > y0)) { y0 = edge; y1 = Mathf.Max(y0 + 1f, h - edge); }
            return new Rect(x0, y0, x1 - x0, y1 - y0);
        }

        /// <summary>降级网格的列数（含两端）；离线断言用它复算同一层格点。</summary>
        public static int GridCountX(Rect area)
        {
            return Mathf.Max(1, Mathf.CeilToInt(area.width / GridStepSafe())) + 1;
        }

        /// <summary>降级网格的行数（含两端）。</summary>
        public static int GridCountY(Rect area)
        {
            return Mathf.Max(1, Mathf.CeilToInt(area.height / GridStepSafe())) + 1;
        }

        /// <summary>网格第 index 个坐标（把 [lo, hi] 等分 count-1 段；count ≤ 1 时取中点）。</summary>
        public static float GridCoord(float lo, float hi, int index, int count)
        {
            if (count <= 1) return (lo + hi) * 0.5f;
            return lo + (hi - lo) * (index / (float)(count - 1));
        }

        /// <summary>
        /// 网格步长（容错）：配置被改成 0 / 负数 / NaN / 小于 25（那会铺出上万×上万格的点阵、一帧卡死）
        /// 时一律退回 100。选点质量只跟"格点密度 vs 900 门槛"有关，25 已经远小于任何可控误差。
        /// </summary>
        private static float GridStepSafe()
        {
            float step = GameConfig.Respawn.GridStep;
            return step >= 25f ? step : 100f;
        }

        /// <summary>
        /// 选一个重生点。scratch 是复用的身体点缓冲（世界层传自己的 List；离线用例传 null 也行）。
        /// 返回的 Point 一定落在 <see cref="Area"/> 内；Degraded = true 时它一定是整张网格上的最远点
        ///（= 到最近敌人最远的那个格点），Degraded = false 时它一定满足 ≥ safeRadius。
        /// GridUsed 只说明"这次是靠网格找到的"，与是否降级无关。
        /// </summary>
        public static Result Pick(IReadOnlyList<ISnake> snakes, float safeRadius, DeterministicRng rng, List<Vector2> scratch)
        {
            Rect area = Area();
            Result r = default(Result);
            r.MinAllowed = safeRadius > 0f ? safeRadius : 0f;
            r.Point = new Vector2((area.xMin + area.xMax) * 0.5f, (area.yMin + area.yMax) * 0.5f);

            // ---- 收集避让点：所有存活蛇的头 + 每一节身体（18 单位的节点间距，900 的门槛下不需要加密）----
            List<Vector2> points = scratch != null ? scratch : new List<Vector2>(256);
            points.Clear();
            r.LivingSnakes = 0;
            if (snakes != null)
            {
                for (int i = 0; i < snakes.Count; i++)
                {
                    ISnake s = snakes[i];
                    if (s == null || !s.Alive || s.Length <= 0) continue;
                    r.LivingSnakes++;
                    int n = s.Length;
                    for (int k = 0; k < n; k++) points.Add(s.GetSegment(k));
                }
            }
            r.LivingPoints = points.Count;

            // ---- 场上没有敌人（开局摆位 / 全员死亡）：没有约束，随机给一个点，不算降级 ----
            if (r.LivingPoints == 0)
            {
                float rx = rng != null ? rng.NextRange(area.xMin, area.xMax) : r.Point.x;
                float ry = rng != null ? rng.NextRange(area.yMin, area.yMax) : r.Point.y;
                r.Point = new Vector2(rx, ry);
                r.NearestDist = float.PositiveInfinity;
                r.Degraded = false;
                r.Candidates = 1;
                return r;
            }

            // ---- 阶段 1：随机撒点（一次命中就采用；24 次全落空才进降级）----
            float need = r.MinAllowed;
            float need2 = need * need;
            if (rng != null)
            {
                for (int t = 0; t < GameConfig.Respawn.RandomTries; t++)
                {
                    float x = rng.NextRange(area.xMin, area.xMax);
                    float y = rng.NextRange(area.yMin, area.yMax);
                    r.Candidates++;
                    float d2 = NearestSqr(x, y, points);
                    if (d2 >= need2)
                    {
                        r.Point = new Vector2(x, y);
                        r.NearestDist = Mathf.Sqrt(d2);
                        r.Degraded = false;
                        return r;
                    }
                }
            }

            // ---- 阶段 2：降级 —— 网格最远点采样（"到最近敌人距离最大"的格点）----
            // 只在选点这一帧算一次：33×19 ≈ 600 个候选 × 场上身体点数，毫秒级，且不在每帧路径上。
            int nx = GridCountX(area);
            int ny = GridCountY(area);
            float best2 = -1f;
            Vector2 best = r.Point;
            for (int iy = 0; iy < ny; iy++)
            {
                float y = GridCoord(area.yMin, area.yMax, iy, ny);
                for (int ix = 0; ix < nx; ix++)
                {
                    float x = GridCoord(area.xMin, area.xMax, ix, nx);
                    r.Candidates++;
                    float d2 = NearestSqr(x, y, points);
                    // 严格大于：并列时取扫描顺序最靠前的那个点，保证同一布局每次重生选点一致
                    if (d2 > best2)
                    {
                        best2 = d2;
                        best = new Vector2(x, y);
                    }
                }
            }

            r.Point = best;
            r.NearestDist = Mathf.Sqrt(best2);
            r.GridUsed = true;
            // 降级的唯一含义是"没有候选满足门槛"：网格找到了满足点（RandomTries 次撒点只是没抽中）不算降级，
            // 否则日志会出现"最近敌人=932.6 阈值=900 降级=是"这种自相矛盾的行。
            r.Degraded = !(best2 >= need2);
            return r;
        }

        /// <summary>
        /// (x, y) 到 points 里最近一个点的**距离平方**（空集合返回 +∞，调用方据此判无约束）。
        /// 用距离平方做比较，只在最后开一次根号 —— 一次选点要算 600 个候选 × 几百个点。
        /// </summary>
        public static float NearestSqr(float x, float y, IReadOnlyList<Vector2> points)
        {
            if (points == null || points.Count == 0) return float.PositiveInfinity;
            float best = float.PositiveInfinity;
            for (int i = 0; i < points.Count; i++)
            {
                Vector2 p = points[i];
                float d = MathUtil.Dist2(x, y, p.x, p.y);
                if (d < best) best = d;
            }
            return best;
        }
    }

    /// <summary>准备阶段的发车决策（见 <see cref="ReadyStartGate"/>）。</summary>
    public enum ReadyStartKind
    {
        /// <summary>还没到发车条件，继续等。</summary>
        Wait = 0,

        /// <summary>正常发车：单人 1P 准备完成，或双人两人都准备完成。</summary>
        StartNormal = 1,

        /// <summary>1P 已准备、2P 超时未准备：照常发车，但 2P 由 AI 接管。</summary>
        StartWithAi = 2
    }

    /// <summary>
    /// 准备阶段的发车闸门（纯 C#，不依赖 Unity / UI；BootFlow 与离线断言共用同一份规则）：
    ///   · **单人**：1P 准备完成（举手满 RaiseHoldSec + 已绑定）就发车 —— 与加双人模式之前逐位一致；
    ///   · **双人**：两人都准备完成 → 立即正常发车；
    ///   · **双人 + 只有 1P 准备完成**：给 2P <see cref="P2GraceSec"/> 秒宽限，期间 2P 也准备 → 正常双人发车；
    ///     宽限到点 2P 仍未准备 → 返回 <see cref="ReadyStartKind.StartWithAi"/>（照常发车 + AI 接管 2P）。
    /// 计时锚点严格是「**1P 完成准备的这一刻**」（不是进入准备画面），所以 1P 早举手就会早开始等 2P；
    /// 1P 失效 / 2P 现身时调用方清零；达到时限也必须等到一个新的相机证据才转换。
    /// </summary>
    public struct ReadyStartGate
    {
        /// <summary>1P 准备完成后等 2P 的宽限秒数（产品需求：3 秒）。</summary>
        public const float P2GraceSec = 3f;

        /// <summary>本轮已经等了多久（秒；只在 Waiting = true 时有意义）。</summary>
        private float _waitSec;

        /// <summary>是否正处在「1P 已准备、等 2P」的宽限期。</summary>
        private bool _waiting;

        /// <summary>已等待秒数（日志 / 提示读数）。</summary>
        public float WaitSec
        {
            get { return _waitSec; }
        }

        /// <summary>是否正在等 2P 空席宽限。</summary>
        public bool Waiting
        {
            get { return _waiting; }
        }

        /// <summary>宽限剩余秒数（不在等待中返回 0）。</summary>
        public float GraceLeftSec
        {
            get
            {
                if (!_waiting) return 0f;
                float left = P2GraceSec - _waitSec;
                return left > 0f ? left : 0f;
            }
        }

        /// <summary>清空计时（每个准备阶段开始 / 发车后调）。</summary>
        public void Reset()
        {
            _waitSec = 0f;
            _waiting = false;
        }

        /// <summary>
        /// 推进一帧并给出本帧的发车决策。realDt 用真实秒（与举手计时同口径），负数 / NaN 当 0。
        /// dual = 双人模式；p1Ready / p2Ready = 该槽位「举手满 + 已绑定」（单人时 p2Ready 传 false 即可）。
        /// </summary>
        public ReadyStartKind Tick(float realDt, bool dual, bool p1Ready, bool p2Ready, bool newCameraEvidence = true)
        {
            float dt = (realDt > 0f && !float.IsNaN(realDt) && !float.IsInfinity(realDt)) ? realDt : 0f;

            // 正常发车：单人只要 1P；双人要两人都满足。
            if (p1Ready && (!dual || p2Ready))
            {
                Reset();
                return newCameraEvidence ? ReadyStartKind.StartNormal : ReadyStartKind.Wait;
            }

            // 还没轮到「只有 1P 已准备」的形态（单人 / 1P 自己都没准备）→ 不启动宽限。
            if (!dual || !p1Ready)
            {
                Reset();
                return ReadyStartKind.Wait;
            }

            // 双人 + 1P 已准备 + 2P 未准备：开始 / 继续 3 秒宽限。
            _waiting = true;
            _waitSec += dt;
            if (_waitSec > P2GraceSec) _waitSec = P2GraceSec;
            if (_waitSec >= P2GraceSec && newCameraEvidence)
            {
                _waiting = false;
                return ReadyStartKind.StartWithAi;
            }
            return ReadyStartKind.Wait;
        }
    }
}
