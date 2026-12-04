using System;
using System.Collections.Generic;
using PoseSnake.Config;
using PoseSnake.Core;
using UnityEngine;
// 风格类型是 GameConfig 的嵌套类（config.js 的 CONFIG.ai.styles.pool 项），别名只为少写一截限定名
using AiStyle = PoseSnake.Config.GameConfig.AiStyle;

namespace PoseSnake.Ai
{
    /// <summary>
    /// AI 对手的大脑：每帧产出一份 ControlInput（只输出「想往哪走」，转向限速在蛇实体里）。
    /// 玩法职责：逐行复刻 pose-snake/js/ai.js 的 think() —— 按固定优先级
    /// 静止保护 → 走神失误 → 防绕圈 → 反应间隔 → 选目标食物 → 前方探路 → 主动进攻 →
    /// 合成方向 → 单帧 92° 兜底 → 低频瞄准抖动 → 自体避让 + 意图低通 → 航线摆动。
    /// 顺序本身就是规则：任何一步提前返回都不再往下走，重排会立刻改变自撞率与观感。
    /// 难度只削弱 5 个能力维度（不降速度），压迫档在此基础上加攻击性与生存能力，二者都由 Tuning 每帧重算，
    /// 所以拖滑块下一帧就生效、不需要重建 Brain。
    /// </summary>
    public sealed class Brain
    {
        /// <summary>「挑错食物」候选表的一项：排序键是加权距离（贪吃型会把金果「看近」一点）。</summary>
        private struct FoodCandidate
        {
            public FoodEntry Food;
            public float Score;

            public FoodCandidate(FoodEntry food, float score)
            {
                Food = food;
                Score = score;
            }
        }

        // ------------------------------------------------------------------
        // 身份与随机
        // ------------------------------------------------------------------
        private readonly ISnake _snake;

        /// <summary>本只 AI 的决策随机流（与食物 / 道具 / 单局流隔离，见 AiRandomStreams）。</summary>
        private readonly DeterministicRng _rng;

        /// <summary>个体转向能力 0.62~0.96。世界层构造 Snake 时必须把它作为 turnMul，Brain 不再重复乘。</summary>
        private readonly float _skill;

        /// <summary>
        /// true = 本大脑用**固定难度快照**（<see cref="_fixedTune"/>），不再每帧读 world.Tune。
        /// 目前只有一种用法：双人模式 2P 未准备 → AI 接管时固定「中档」，不被 1P 在设置里拖过的 AI 难度连带改变。
        /// </summary>
        private readonly bool _hasFixedTune;

        /// <summary>固定难度快照（_hasFixedTune = false 时是 default(Tuning)，不会被读取）。</summary>
        private readonly Tuning _fixedTune;

        /// <summary>本局游戏风格（null = 中性参数）。</summary>
        private AiStyle _style;

        // ------------------------------------------------------------------
        // 航线摆动 / 游走（构造时定相位的长期状态）
        // ------------------------------------------------------------------
        private float _wanderAngle;
        private float _wobblePhase;
        private float _wobbleAmp;

        // ------------------------------------------------------------------
        // 反应间隔 / 走神 / 瞄准抖动
        // ------------------------------------------------------------------
        private ControlInput _lastControl;
        private float _nextDecisionAt;
        private float _aimBias;
        private float _aimBiasTarget;
        private float _biasAt;
        private float _lapseUntil;
        private ControlInput _lapseControl;
        private float _nextLapseAt;

        // ------------------------------------------------------------------
        // 意图低通
        // ------------------------------------------------------------------
        private float _smoothAngle;
        private bool _hasSmooth;

        // ------------------------------------------------------------------
        // 目标食物与黑名单
        // ------------------------------------------------------------------
        private bool _hasTarget;
        private FoodEntry _target;
        private float _retargetAt;
        private bool _hasAvoidFood;
        private int _avoidFoodId;
        private float _avoidFoodUntil;

        // ------------------------------------------------------------------
        // 子模块
        // ------------------------------------------------------------------
        private readonly LoopGuard _loopGuard = new LoopGuard();
        private readonly SelfAvoidance _selfAvoid = new SelfAvoidance();
        private readonly List<FoodCandidate> _near = new List<FoodCandidate>(AiConstants.FoodCandidates + 1);

        // ------------------------------------------------------------------
        // 累计统计（重开一局不清零，调试 / 事后分析用）
        // ------------------------------------------------------------------
        private int _lapses;
        private int _mistakeFrames;
        private bool _mistake;

        // ------------------------------------------------------------------
        // 最近一次 Think 派生出来的读数（CaptureDebug 用；构造时先填默认值）
        // ------------------------------------------------------------------
        private float _lastLevel;
        private float _lastPressure;
        private float _lastHunt;
        private float _lastMaturity;
        private float _lastSense;
        private float _lastGuard;
        private float _lastTurnFactor;

        /// <summary>
        /// 用决策流自己抽一个个体的转向能力（ai.js 构造函数的顺序：skill → wanderAngle → wobblePhase → wobbleAmp）。
        /// 世界层若已经在建蛇前用 AiIndividual.Roll 取过 skill，请改用三参构造，避免同一条流被多抽一次。
        /// </summary>
        public Brain(ISnake snake, DeterministicRng rng)
            : this(snake, rng, float.NaN)
        {
        }

        /// <summary>
        /// 普通构造：难度每帧跟 world.Tune（设置面板拖滑块下一帧生效）。
        /// </summary>
        /// <param name="snake">要控制的蛇（AI 对手；AI 接管玩家蛇时改用四参重载）。</param>
        /// <param name="rng">本只 AI 的决策随机流，见 AiRandomStreams.CreateDecisionStream。</param>
        /// <param name="skill">个体转向能力；传 NaN / ≤0 表示「没提供」，由 rng 现抽一个（消耗 1 个随机数）。</param>
        public Brain(ISnake snake, DeterministicRng rng, float skill)
            : this(snake, rng, skill, false, default(Tuning))
        {
        }

        /// <summary>
        /// 完整构造 + **固定难度快照**：之后 Think 用这份 Tuning 派生难度 / 压迫强度，不再跟 world.Tune。
        /// 只给「AI 接管玩家蛇」这种需要独立难度档的场景用；普通 AI 仍走上面的三参构造，逐位保持原行为。
        /// </summary>
        public Brain(ISnake snake, DeterministicRng rng, float skill, Tuning fixedTune)
            : this(snake, rng, skill, true, fixedTune.Clamped())
        {
        }

        /// <summary>
        /// 真正的构造函数（两种公开重载都汇到这里）。skill 传 NaN / ≤0 表示「没提供」，由 rng 现抽一个。
        /// </summary>
        private Brain(ISnake snake, DeterministicRng rng, float skill, bool hasFixedTune, Tuning fixedTune)
        {
            if (snake == null) throw new ArgumentNullException("snake");
            if (rng == null) throw new ArgumentNullException("rng");

            _snake = snake;
            _rng = rng;
            _hasFixedTune = hasFixedTune;
            _fixedTune = fixedTune;
            _skill = (AiDifficulty.IsFinite(skill) && skill > 0f)
                ? skill
                : rng.NextRange(GameConfig.Ai.SkillMin, GameConfig.Ai.SkillMax);

            _wanderAngle = rng.NextRange(0f, Mathf.PI * 2f);
            _wobblePhase = rng.NextRange(0f, Mathf.PI * 2f);
            _wobbleAmp = rng.NextRange(AiConstants.WobbleAmpMin, AiConstants.WobbleAmpMax);

            _lastControl = ControlInput.None;
            _lapseControl = ControlInput.None;
            _style = null;

            // CaptureDebug 在首次 Think 之前也要给出有意义的读数：先按「本大脑实际会用的那份 Tuning」派生一次
            Tuning initial = _hasFixedTune ? _fixedTune : Tuning.Default;
            _lastLevel = AiDifficulty.ResolveLevel(initial);
            _lastTurnFactor = AiDifficulty.TurnFactorForLevel(_lastLevel);
            _lastPressure = TuningRules.ComputeAiPressure(initial);
            _lastHunt = GameConfig.Ai.Hunt.Enabled ? _lastPressure : 0f;
            _lastSense = AiDifficulty.SenseForLevel(_lastLevel) * StyleRuntime.Neutral.SenseMul;
            _lastGuard = 1f - _lastLevel;
            _lastMaturity = 0f;
        }

        // ------------------------------------------------------------------
        // 对外只读量
        // ------------------------------------------------------------------

        /// <summary>被控制的蛇。</summary>
        public ISnake Snake
        {
            get { return _snake; }
        }

        /// <summary>个体转向能力（0.62~0.96）。世界层构造 Snake 时用的 turnMul 必须与它一致。</summary>
        public float Skill
        {
            get { return _skill; }
        }

        /// <summary>本局风格（可能为 null；读乘数请用 StyleRuntime.Or）。</summary>
        public AiStyle Style
        {
            get { return _style; }
        }

        /// <summary>本帧是否在走神（HUD 在蛇头画 "?" 用）。</summary>
        public bool Mistake
        {
            get { return _mistake; }
        }

        /// <summary>走神累计次数。</summary>
        public int Lapses
        {
            get { return _lapses; }
        }

        /// <summary>处于走神状态的累计帧数。</summary>
        public int MistakeFrames
        {
            get { return _mistakeFrames; }
        }

        /// <summary>防绕圈累计触发次数。</summary>
        public int LoopTriggers
        {
            get { return _loopGuard.Triggers; }
        }

        /// <summary>自体避让累计改写方向的次数。</summary>
        public int EscapeHits
        {
            get { return _selfAvoid.EscapeHits; }
        }

        /// <summary>自体避让中「两侧都堵死」的累计次数。</summary>
        public int EscapeStuck
        {
            get { return _selfAvoid.EscapeStuck; }
        }

        /// <summary>当前是否锁着食物。</summary>
        public bool HasTarget
        {
            get { return _hasTarget; }
        }

        /// <summary>当前锁定的食物（HasTarget = false 时无意义）。</summary>
        public FoodEntry TargetFood
        {
            get { return _target; }
        }

        // ------------------------------------------------------------------
        // 风格 / 重置
        // ------------------------------------------------------------------

        /// <summary>
        /// 设置本局游戏风格（每局开局由 AiRoster.AssignStyles 洗牌后逐只调用）。
        /// 同时让 HUD / 结算能从这里读出「这条蛇是什么性格」——原型是把 style 写回 snake.style，本工程不往 ISnake 上加字段。
        /// </summary>
        public AiStyle SetStyle(AiStyle style)
        {
            _style = style;
            return _style;
        }

        /// <summary>
        /// 重开一局 / 复活：清掉目标、决策缓存、走神状态、防绕圈窗口与自避让偏好，
        /// 避免沿用上一局的方向或上一个身体的左右习惯（ai.js 的 resetForNewRound）。
        /// 累计统计（走神次数 / 绕圈次数 / 自避让次数）与个体差异（skill / 摆动相位）不清。
        /// </summary>
        public void ResetForNewRound()
        {
            _hasTarget = false;
            _target = default(FoodEntry);
            _retargetAt = 0f;
            _lastControl = ControlInput.None;
            _nextDecisionAt = 0f;
            _aimBias = 0f;
            _aimBiasTarget = 0f;
            _biasAt = 0f;
            _lapseUntil = 0f;
            _lapseControl = ControlInput.None;
            _nextLapseAt = 0f;
            _hasSmooth = false;
            _smoothAngle = 0f;
            _hasAvoidFood = false;
            _avoidFoodId = 0;
            _avoidFoodUntil = 0f;
            _loopGuard.ResetForNewRound();
            _selfAvoid.ResetForNewRound();
            _mistake = false;
        }

        /// <summary>清空累计统计（自动化用例比较前后差值时用；只清走神两项，与原型一致）。</summary>
        public void ResetStats()
        {
            _lapses = 0;
            _mistakeFrames = 0;
        }

        /// <summary>目标被吃掉后清掉引用，下一帧会重新选（世界层在移除食物时调）。</summary>
        public void ForgetTarget(int foodId)
        {
            if (_hasTarget && _target.Id == foodId)
            {
                _hasTarget = false;
                _target = default(FoodEntry);
                _retargetAt = 0f;
            }
        }

        // ------------------------------------------------------------------
        // 决策主流程
        // ------------------------------------------------------------------

        /// <summary>
        /// 产出一帧的控制指令。返回 ControlInput.None 表示「这条蛇已经死了，这帧不该被驱动」。
        /// dt 用物理秒（与 Snake.Update 同一个 dt），now 用世界模拟时间（对应 ai.js 的 game.time）。
        /// </summary>
        public ControlInput Think(IAiWorld world, float dt, float now)
        {
            if (world == null) return ControlInput.None;

            ISnake s = _snake;
            if (!s.Alive) return ControlInput.None;
            if (!(dt >= 0f)) dt = 0f;   // 负值 / NaN 一律当 0：世界层传坏数据不该把摆动相位打成 NaN

            // ---------- 1. 静止保护期（ai.js 第 371~377 行）----------
            // 身体不动，但 Snake.Update 会把 heading 直接对齐到指令角；这时还照常思考，
            // 重生瞬间就会「甩头」。直接输出当前航向，静止期结束的一刻再开始正常决策。
            if (s.Frozen)
            {
                _mistake = false;
                _lastMaturity = 0f;
                return ControlInput.FromAi(s.Heading, AiConstants.TurnEase, 0f);
            }

            Tuning tune = _hasFixedTune ? _fixedTune : world.Tune;
            AiDifficulty diff = AiDifficulty.Derive(tune);
            AiStyle ST = StyleRuntime.Or(_style);

            // ---------- 压迫强度：难度 ≤ 0.5 时严格为 0（旧版行为逐位可复现）----------
            float pressure = TuningRules.ComputeAiPressure(tune);
            float hunt = GameConfig.Ai.Hunt.Enabled ? pressure : 0f;
            float surv = GameConfig.Ai.Survival.Enabled ? pressure : 0f;

            // 「大蛇守成」：领跑的长蛇不再冒险冲撞，并进一步强化自体 / 墙体 / 身体避让
            // 归一跨度 60 节是 ai.js 第 396 行的硬编码，见 AiConstants.MaturitySpanSegments
            float maturity = MathUtil.Clamp01(
                (s.Length - GameConfig.Snake.StartSegments) / AiConstants.MaturitySpanSegments) * surv;

            // 感知 / 避让力度倍率：难度是总开关，风格再乘一层（畏强看得更远、冒险看得更近）
            float sense = diff.SenseBase * ST.SenseMul;

            // 自体避让强度：旧值 1-level 会随难度升高而消失（越聪明越自杀）。
            // 这里用 pressure 把它平滑地拉向 level；在 level = 0.5 处两者相等，
            // 所以低难度档与旧版完全一致，高难度档则越聪明越会保护自己。
            float oldGuard = 1f - diff.Level;
            float guard = MathUtil.Clamp(
                oldGuard + (diff.Level - oldGuard) * surv + AiConstants.MaturityGuardAdd * maturity, 0f, 1f);

            // 转向能力：Snake 的 turnMul 由世界层用个体 skill 构造（构造后不可变），
            // 所以难度因子必须每帧跟着控制量走 —— 等价于 ai.js 每帧重写 s.turnMul = skill × turnFactor。
            float turnEase = AiConstants.TurnEase * diff.TurnFactor;

            _lastLevel = diff.Level;
            _lastPressure = pressure;
            _lastHunt = hunt;
            _lastMaturity = maturity;
            _lastSense = sense;
            _lastGuard = guard;
            _lastTurnFactor = diff.TurnFactor;
            _mistake = false;

            // ---------- 2. 走神失误（最高优先级，ai.js 第 414~445 行）----------
            // 失误期间完全跳过探路与觅食，固定沿用一条「打偏」的指令，
            // 于是 AI 会真的撞墙 / 撞身体 / 错过食物，而不是只做做样子。
            if (_lapseUntil > 0f && now < _lapseUntil)
            {
                _mistake = true;
                _mistakeFrames++;
                return _lapseControl;
            }
            if (_lapseUntil > 0f)
            {
                // 刚回神：立刻重新决策，并给一小段冷却避免连续走神
                _lapseUntil = 0f;
                _lapseControl = ControlInput.None;
                _nextLapseAt = now + _rng.NextRange(AiConstants.LapseCooldownMin, AiConstants.LapseCooldownMax);
                _nextDecisionAt = 0f;
            }
            // 冒险型更容易走神、畏强 / 贪吃型更专注（只改频率，不改失误的表现形式）。
            // 注意：原型用 `Math.random() < p` 而不是「按概率返回布尔」，p ≥ 1 时也要消耗一次随机，
            // 所以这里必须用 NextFloat() 比较，不能换成 Chance()。
            if (now >= _nextLapseAt && diff.MistakeRate > 0f
                && _rng.NextFloat() < GameConfig.Ai.Difficulty.LapsePerSec * diff.MistakeRate * dt * ST.LapseMul)
            {
                float dur = _rng.NextRange(GameConfig.Ai.Difficulty.LapseMinSec, GameConfig.Ai.Difficulty.LapseMaxSec);
                int dir = _rng.NextFloat() < 0.5f ? -1 : 1;
                float off = _rng.NextRange(
                    GameConfig.Ai.Difficulty.LapseTurnMax * AiConstants.LapseOffMinRatio,
                    GameConfig.Ai.Difficulty.LapseTurnMax) * dir;
                _lapseUntil = now + dur;
                _lapseControl = ControlInput.FromAi(MathUtil.NormAngle(s.Heading + off), turnEase, 0f);
                _lapses++;
                _mistakeFrames++;
                _mistake = true;
                return _lapseControl;
            }

            // ---------- 3. 防绕圈（ai.js 第 447~451 行）----------
            // 必须在「反应间隔」之前：反应间隔分支会沿用上一条指令直接 return，
            // 如果绕圈检测放在后面，蛇就可能一直沿用绕圈指令而不自觉。
            LoopGuardResult loop = _loopGuard.Update(
                s.Head, s.Heading, world.SpeedOf(s), now, dt, _hasTarget, _target.Id);
            if (loop.DroppedTarget)
            {
                _hasAvoidFood = true;
                _avoidFoodId = loop.BlacklistedFoodId;
                _avoidFoodUntil = loop.BlacklistUntilSec;
                _hasTarget = false;
                _target = default(FoodEntry);
                _retargetAt = 0f;
            }
            bool loopEscaping = _loopGuard.IsEscaping(now);

            // ---------- 4. 反应间隔（ai.js 第 453~463 行）----------
            // 难度低时隔一段时间才准重新算，中间沿用上一条指令，看起来就是「反应慢半拍」。
            // 但自体避让每帧都做：反应慢不能成为「一头撞进自己身体」的理由。
            // 脱离绕圈期间不沿用旧指令 —— 旧指令正是让人转圈的那条。
            if (!loopEscaping && now < _nextDecisionAt && _lastControl.HasValue)
            {
                ControlInput baseControl = _lastControl;
                float safe = _selfAvoid.Escape(s, baseControl.AngleRad, guard);
                float a = Lowpass(safe, dt);
                ControlInput held = baseControl;
                held.AngleRad = a;
                // 难度因子每帧刷新（ai.js 的 s.turnMul 也是每帧重写，这里等价地挂在 TurnEase 上）
                held.TurnEase = turnEase;
                return held;
            }

            // ---------- 5. 选目标食物（ai.js 第 465~471 行）----------
            // 脱离绕圈期间不选新目标（刚放弃的那个已进黑名单），专心把直线跑出来
            if (!loopEscaping && (!_hasTarget || now >= _retargetAt))
            {
                FoodEntry picked;
                bool found = FindFood(world, s.Head, diff, ST, now, out picked);
                _hasTarget = found;
                _target = found ? picked : default(FoodEntry);
                // 难度低时锁定同一个目标更久，食物被抢走了也不及时改道
                _retargetAt = now
                    + _rng.NextRange(AiConstants.RetargetMin, AiConstants.RetargetMax)
                    + diff.RetargetExtraSec;
            }

            // ---------- 6. 期望方向：目标食物 / 游走 / 绕圈脱离（ai.js 第 473~499 行）----------
            float desiredX;
            float desiredY;
            Vector2 head = s.Head;
            if (loopEscaping)
            {
                // 脱离期朝「最近身体节点」的反方向跑，而不是沿当前航向硬冲：
                // 绕圈时正前方往往正是自己那一圈身体，直冲等于撞上去。
                // 反方向若与当前航向夹角过大（身体在正后方），退回沿航向直行。
                float a = s.Heading;
                float near = NearestBodyAngle(s);
                if (!float.IsNaN(near))
                {
                    float away = MathUtil.NormAngle(near + Mathf.PI);
                    if (Mathf.Abs(MathUtil.NormAngle(away - s.Heading)) < AiConstants.EscapeKeepHeadingMax) a = away;
                }
                a = MathUtil.NormAngle(a + _loopGuard.EscapeDir * GameConfig.Ai.AntiLoop.EscapeTurn);
                desiredX = Mathf.Cos(a);
                desiredY = Mathf.Sin(a);
            }
            else if (_hasTarget)
            {
                desiredX = _target.X - head.x;
                desiredY = _target.Y - head.y;
            }
            else
            {
                _wanderAngle += _rng.NextRange(-1f, 1f) * dt * AiConstants.WanderDriftPerSec;
                desiredX = Mathf.Cos(_wanderAngle);
                desiredY = Mathf.Sin(_wanderAngle);
            }
            float dl = Mathf.Sqrt(desiredX * desiredX + desiredY * desiredY);
            if (!(dl > 0f)) dl = 1f;
            desiredX /= dl;
            desiredY /= dl;

            // ---------- 7. 前方探路（ai.js 第 501~548 行）----------
            float ax = Mathf.Cos(s.Heading);
            float ay = Mathf.Sin(s.Heading);
            // 生存能力：压迫档下探路更长、危险感知半径更大，墙与别人的身体都更早被发现
            float probeDist = (GameConfig.Ai.ProbeDist + GameConfig.Ai.Survival.WallProbeAdd * surv) * sense;
            // 大蛇身体更粗：避让半径按「自己半径多出来的部分」同步外扩，
            // 否则判定变粗了 AI 还按旧距离绕，长蛇会显得突然变笨、频繁擦到别人的身体。
            float girthExtra = s.Radius - GameConfig.Snake.Radius;
            float avoidR = (GameConfig.Ai.AvoidRadius + girthExtra)
                * (1f + GameConfig.Ai.Survival.SenseAdd * surv) * sense;
            float wallPush = sense * (1f + GameConfig.Ai.Survival.WallPushAdd * surv)
                * (1f + AiConstants.MaturityWallPushAdd * maturity);

            float avoidX = 0f;
            float avoidY = 0f;

            // 7.1 撞墙预判：把探针点往世界里「推」回来（难度低时探针更短、推力更弱）
            float wallMargin = GameConfig.Snake.WallPad + AiConstants.WallProbePadExtra;
            float probeNear = probeDist * AiConstants.WallProbeNearMul;
            for (int pass = 0; pass < 2; pass++)
            {
                float d = pass == 0 ? probeNear : probeDist;
                float px = head.x + ax * d;
                float py = head.y + ay * d;
                if (px < wallMargin) avoidX += ((wallMargin - px) / AiConstants.WallPushRange) * wallPush;
                if (px > world.Width - wallMargin) avoidX -= ((px - (world.Width - wallMargin)) / AiConstants.WallPushRange) * wallPush;
                if (py < wallMargin) avoidY += ((wallMargin - py) / AiConstants.WallPushRange) * wallPush;
                if (py > world.Height - wallMargin) avoidY -= ((py - (world.Height - wallMargin)) / AiConstants.WallPushRange) * wallPush;
            }

            // 7.2 别人的身体 / 蛇头：越近斥力越大（感知半径随难度缩短）
            // 自己的身体不进斥力（会互相抵消），改由 SelfAvoidance 做航线级避让。
            IReadOnlyList<HazardPoint> hazards = world.Hazards;
            if (hazards != null)
            {
                float avoidR2 = avoidR * avoidR;
                for (int i = 0; i < hazards.Count; i++)
                {
                    HazardPoint hz = hazards[i];
                    if (ReferenceEquals(hz.Owner, s)) continue;
                    // 只关心前方半圆内的危险，身后的不用管
                    float vx = hz.X - head.x;
                    float vy = hz.Y - head.y;
                    float d2 = vx * vx + vy * vy;
                    if (d2 > avoidR2 || d2 < AiConstants.HazardMinDist2) continue;
                    float d = Mathf.Sqrt(d2);
                    if (vx * ax + vy * ay < 0f) continue;
                    float push = (1f - d / avoidR) / d;
                    // 风格两层修正：avoidMul（冒险敢贴身）× fleeMul（畏强：对方明显更长时躲得更远）
                    bool bigger = hz.Owner != null && hz.Owner.Length > s.Length * AiConstants.FleeBiggerRatio;
                    float k = AiConstants.HazardPushGain * sense * ST.AvoidMul * (bigger ? ST.FleeMul : 1f);
                    avoidX -= vx * push * k;
                    avoidY -= vy * push * k;
                }
            }

            // 7.3 贴墙斥力（径向）：离世界边界越近，越想把航线拽回场内。
            // 和 7.1 互补：探针只沿航向看，沿墙平行游、或刚被别人的身体挤偏而航向还没指向墙时，
            // 探针点始终落在世界内、7.1 一声不吭；这里不看朝向，只看「头离撞墙判定线还剩多远」。
            // 权重 = clamp01(1 - d / WallAvoidDist)²，随距离减小按平方增大；只作为第 9 节合成方向里的
            // 加权项，不改朝向、不做「到边界强制转向」。四侧分别累加，贴角时两个方向同时生效。
            float wallRepX = 0f;
            float wallRepY = 0f;
            // 玩家蛇不吃这条（正式局里 Brain 只驱动 AI，玩家走输入）；脚本 / 回放里若有人拿 Brain 代打玩家，
            // 也保持与改动前逐位一致 —— 这样 A/B 只变 AI，不变对手。
            if (!s.IsPlayer && GameConfig.Ai.WallAvoidDist > 0f)
            {
                float pad = GameConfig.Snake.WallPad;
                wallRepX += WallWeight(head.x - pad);
                wallRepX -= WallWeight(world.Width - pad - head.x);
                wallRepY += WallWeight(head.y - pad);
                wallRepY -= WallWeight(world.Height - pad - head.y);
            }

            // ---------- 8. 主动进攻（ai.js 第 550~593 行）----------
            // 难度低时门槛更高、发现距离更短、冲撞意愿更弱；压迫档把门槛 / 距离 / 权重整体拉到「敢围杀」，
            // 并改用拦截点预判：追对手「将要到的位置」而不是当前蛇头。
            float attackRatio = (diff.AttackRatioBase + (GameConfig.Ai.Hunt.Ratio - diff.AttackRatioBase) * hunt) * ST.AttackMul;
            float attackRange = AiConstants.AttackRangeBase * (AiConstants.AttackRangeFloor + AiConstants.AttackRangeLevelGain * diff.Level)
                + GameConfig.Ai.Hunt.RangeAdd * hunt;
            float attackX = 0f;
            float attackY = 0f;

            IReadOnlyList<ISnake> snakes = world.Snakes;
            if (snakes != null)
            {
                for (int i = 0; i < snakes.Count; i++)
                {
                    ISnake other = snakes[i];
                    if (other == null || ReferenceEquals(other, s) || !other.Alive) continue;
                    if (s.Length < other.Length * attackRatio) continue;

                    Vector2 oh = other.Head;
                    if (MathUtil.Dist2(head.x, head.y, oh.x, oh.y) > attackRange * attackRange) continue;

                    // 拦截点：按对手当前速度与朝向，追它「将要到的位置」。
                    // hunt = 0 时 travel = 0、cut = 0、focus = 1，严格退回旧版追头逻辑。
                    float otherSpeed = world.SpeedOf(other);
                    if (!(otherSpeed > 0f)) otherSpeed = GameConfig.Snake.BaseSpeed;
                    float travel = Mathf.Min(GameConfig.Ai.Hunt.LeadMax, otherSpeed * GameConfig.Ai.Hunt.LeadSec * hunt);
                    float ox = Mathf.Cos(other.Heading);
                    float oy = Mathf.Sin(other.Heading);
                    // 沿对手航线法线侧偏：把身体横在它前面（封路），左右由蛇 id 奇偶决定
                    float cut = travel * GameConfig.Ai.Hunt.CutIn * ((s.Id % 2) != 0 ? 1f : -1f);
                    float tx = oh.x + ox * travel - oy * cut;
                    float ty = oh.y + oy * travel + ox * cut;

                    // 「迎面检查」：从侧后方贴上去容易被判成「主动撞人的一方」而白送人头，
                    // 所以正对目标时才全力冲，斜着追时收敛冲撞权重。hunt = 0 时恒为 1。
                    float toX = oh.x - head.x;
                    float toY = oh.y - head.y;
                    float tl = Mathf.Sqrt(toX * toX + toY * toY);
                    if (!(tl > 0f)) tl = 1f;
                    float facing = (ax * toX + ay * toY) / tl;   // 1 = 正对，-1 = 背对
                    float charge = 1f - hunt + hunt * (AiConstants.ChargeFloor
                        + AiConstants.ChargeGain * MathUtil.Clamp01((facing + 1f) * 0.5f));

                    float vx = tx - head.x;
                    float vy = ty - head.y;
                    float il = Mathf.Sqrt(vx * vx + vy * vy);
                    if (!(il > 0f)) il = 1f;
                    // 玩家是主要压迫目标：满压迫时 AI 更愿意绕过来堵玩家
                    float focus = other.IsPlayer ? 1f + (GameConfig.Ai.Hunt.PlayerFocus - 1f) * hunt : 1f;
                    float k = focus * charge * (1f - AiConstants.MaturityChargeCut * maturity);   // 大蛇守成：不拿领先去冒险
                    attackX += (vx / il) * k;
                    attackY += (vy / il) * k;
                }
            }

            // ---------- 9. 合成期望方向（ai.js 第 595~615 行）----------
            float avLen = Mathf.Sqrt(avoidX * avoidX + avoidY * avoidY);
            float mixX = desiredX;
            float mixY = desiredY;

            if (avLen > AiConstants.AvoidMixThreshold)
            {
                // 危险越大，避让权重越高；难度低时这份「警觉」整体打折。
                // foodWeight 是风格里「追食物」的基础权重：贪吃型几乎不理会避让，好斗型更愿意为了冲撞偏离食物。
                float w = MathUtil.Clamp(avLen, 0f, AiConstants.AvoidWeightMax) * sense
                    * (1f + AiConstants.MaturityAvoidAdd * maturity);
                mixX = desiredX * ST.FoodWeight + (avoidX / avLen) * w;
                mixY = desiredY * ST.FoodWeight + (avoidY / avLen) * w;
            }
            // 贴墙斥力单独合成：不并进 avoid 向量，否则会被别人的身体按比例归一化稀释掉
            //（沿墙平行时 7.1 恒为 0，径向项是唯一还在起作用的信号）。
            // 峰值 1.5 与食物权重（0.55~1.60）/ 危险避让上限（2.2×sense）同量级，见 AiConstants.WallAvoidGain。
            if (wallRepX != 0f || wallRepY != 0f)
            {
                mixX += wallRepX * AiConstants.WallAvoidGain;
                mixY += wallRepY * AiConstants.WallAvoidGain;
            }
            if (attackX != 0f || attackY != 0f)
            {
                float aggression = (AiConstants.AggressionBase + GameConfig.Ai.Hunt.AggressionAdd * hunt)
                    * (AiConstants.AggressionFloor + AiConstants.AggressionLevelGain * diff.Level) * ST.AggressionMul;
                mixX += attackX * aggression;
                mixY += attackY * aggression;
            }

            float ml = Mathf.Sqrt(mixX * mixX + mixY * mixY);
            if (!(ml > 0f)) ml = 1f;
            float angle = Mathf.Atan2(mixY / ml, mixX / ml);

            // ---------- 10. 转向幅度约束（ai.js 第 617~623 行）----------
            // 只做一道很宽的兜底（92°），防止方向在一帧内直接反号；真正的平滑交给第 12 步的低通。
            float delta = MathUtil.NormAngle(angle - s.Heading);
            angle = MathUtil.NormAngle(s.Heading
                + MathUtil.Clamp(delta, -AiConstants.MaxDeltaPerFrame, AiConstants.MaxDeltaPerFrame));

            // ---------- 11. 低频瞄准抖动（ai.js 第 625~635 行）----------
            // 每帧白噪声会被转向控制器平均掉，所以改成 0.45~1.1s 才换一次的偏置；目标值插值逼近，避免阶跃「啪」地跳一下。
            if (now >= _biasAt)
            {
                _aimBiasTarget = _rng.NextRange(-1f, 1f) * diff.AimNoise;
                _biasAt = now + _rng.NextRange(AiConstants.AimBiasMinSec, AiConstants.AimBiasMaxSec);
            }
            _aimBias += (_aimBiasTarget - _aimBias) * MathUtil.Clamp01(dt * AiConstants.AimBiasRate);
            angle = MathUtil.NormAngle(angle + _aimBias);

            // ---------- 12. 自体避让 + 意图低通（ai.js 第 637~642 行）----------
            // 顺序很关键：先让安全兜底即时生效，再统一过一遍低通。
            // 反过来（先低通再避让）会让避让每帧直接跳到另一个方向，实测方向反转高达 7~9 次/秒。
            angle = _selfAvoid.Escape(s, angle, guard);
            angle = Lowpass(angle, dt);

            // ---------- 13. 航线摆动（ai.js 第 644~649 行）----------
            // 与旧版完全等价：原来 bend 在 Snake.update 里乘 elbowWeight × elbowBiasGain，
            // 这里直接算成同一个弧度值交给 control.wobble。随机流消耗顺序不变（仍是每帧一次 randRange）。
            _wobblePhase += dt * _rng.NextRange(AiConstants.WobbleFreqMin, AiConstants.WobbleFreqMax);
            float wobble = Mathf.Sin(_wobblePhase) * _wobbleAmp * AiConstants.WobbleGain;

            ControlInput control = ControlInput.FromAi(angle, turnEase, wobble);
            _lastControl = control;
            _nextDecisionAt = now + diff.ReactionSec;
            return control;
        }

        /// <summary>
        /// 单侧贴墙斥力权重：clamp01(1 - d / GameConfig.Ai.WallAvoidDist)²。
        /// d ≤ 0（头已经贴到撞墙判定线）时为 1，越往场内衰减越快，于是只有真的离墙很近才被掰一下，
        /// 场中央完全不受影响（不做「到边界强制转向」，也不改物理朝向上限）。
        /// </summary>
        private static float WallWeight(float distance)
        {
            float w = 1f - MathUtil.Clamp01(distance / GameConfig.Ai.WallAvoidDist);
            return w * w;
        }

        // ------------------------------------------------------------------
        // 觅食
        // ------------------------------------------------------------------

        /// <summary>
        /// 找最近的食物（太远就直接放弃，交给游走）。
        /// 难度低时有一定概率故意挑第 2~6 近的，而不是最优解 —— 这是「不聪明」最直观的表现；
        /// 只追前方 ±FoodFov 的食物：身后的要掉头，而掉头就是绕圈的前奏。
        /// </summary>
        /// <param name="world">世界视图</param>
        /// <param name="head">蛇头位置</param>
        /// <param name="diff">本帧难度派生量</param>
        /// <param name="ST">本局风格（中性 = 完全等价原逻辑）</param>
        /// <param name="now">当前模拟时间（原型 findFood 直接读 game.time，这里用同一时刻避免两个时间源漂移）</param>
        /// <param name="result">选中的食物</param>
        /// <returns>是否选到了食物；false = 交给游走</returns>
        private bool FindFood(IAiWorld world, Vector2 head, AiDifficulty diff, AiStyle ST, float now, out FoodEntry result)
        {
            result = default(FoodEntry);

            bool hasBest = false;
            FoodEntry best = default(FoodEntry);
            float bestScore = float.PositiveInfinity;   // 加权距离（贪吃型会把金果「看近」一点）
            float bestD2 = float.PositiveInfinity;      // 真实距离平方，用于「太远就放弃」的判断

            _near.Clear();

            IReadOnlyList<FoodEntry> foods = world.Foods;
            if (foods != null)
            {
                float fov = GameConfig.Ai.FoodFov;
                for (int i = 0; i < foods.Count; i++)
                {
                    FoodEntry f = foods[i];
                    // 刚被判定「追不到」而放弃的食物：黑名单期内跳过。
                    // 不跳过的话，脱离期一结束它又会成为最近的目标，蛇立刻回到同一个死角。
                    if (_hasAvoidFood && f.Id == _avoidFoodId && now < _avoidFoodUntil) continue;

                    float dx = f.X - head.x;
                    float dy = f.Y - head.y;
                    if (Mathf.Abs(MathUtil.NormAngle(Mathf.Atan2(dy, dx) - _snake.Heading)) > fov) continue;

                    float d2 = dx * dx + dy * dy;
                    float score = d2 * (f.Big ? ST.BigFoodBias : 1f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestD2 = d2;
                        best = f;
                        hasBest = true;
                    }
                    // near 里存的是「加权分数」，排序用它，挑错食物也按它
                    if (_near.Count < AiConstants.FoodCandidates || score < _near[_near.Count - 1].Score)
                    {
                        InsertCandidate(f, score);
                        if (_near.Count > AiConstants.FoodCandidates) _near.RemoveAt(_near.Count - 1);
                    }
                }
            }

            // 最近的食物太远就不追了，改成朝世界外侧游走探索，避免全场抢同一个
            float wander = GameConfig.Ai.WanderRadius;
            if (!hasBest || bestD2 > wander * wander)
            {
                _wanderAngle = Mathf.Atan2(head.y - world.Height * 0.5f, head.x - world.Width * 0.5f) + Mathf.PI
                    + _rng.NextRange(-AiConstants.WanderOutwardJitter, AiConstants.WanderOutwardJitter);
                return false;
            }

            // 难度 1 时概率为 0，严格返回原来的「最近食物」；风格只调整「挑错食物」的概率
            if (diff.Weak > 0f && _near.Count > 1
                && _rng.NextFloat() < diff.SloppyChance * ST.SloppyMul)
            {
                int idx = 1 + (int)(_rng.NextFloat() * (_near.Count - 1));
                if (idx < 1) idx = 1;
                else if (idx >= _near.Count) idx = _near.Count - 1;
                result = _near[idx].Food;
                return true;
            }

            result = best;
            return true;
        }

        /// <summary>把一项按加权分数插进候选表（稳定插入排序：同分时先来的排前面，与 JS 稳定排序一致）。</summary>
        private void InsertCandidate(FoodEntry food, float score)
        {
            int i = _near.Count;
            _near.Add(new FoodCandidate(food, score));
            while (i > 0 && _near[i - 1].Score > score)
            {
                _near[i] = _near[i - 1];
                i--;
            }
            _near[i] = new FoodCandidate(food, score);
        }

        /// <summary>
        /// 找距离头部最近的身体节点，返回它相对头部的方位角（弧度）；没有则返回 NaN。
        /// 脱离绕圈时用它来「背对着自己身体跑」——沿当前航向硬冲很可能正是冲向自己才收窄的那一圈身体。
        /// 从第 6 节开始找：太靠前的颈部必然跟着自己走，拿它做方位参考会让蛇一直往回缩。
        /// </summary>
        private static float NearestBodyAngle(ISnake s)
        {
            int n = s.Length;
            Vector2 head = s.Head;
            float bestD2 = float.PositiveInfinity;
            float best = float.NaN;
            for (int k = AiConstants.NearestBodySkip; k < n; k += AiConstants.NearestBodyStep)
            {
                Vector2 p = s.GetSegment(k);
                float dx = p.x - head.x;
                float dy = p.y - head.y;
                float d2 = dx * dx + dy * dy;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = Mathf.Atan2(dy, dx);
                }
            }
            return best;
        }

        // ------------------------------------------------------------------
        // 意图低通
        // ------------------------------------------------------------------

        /// <summary>
        /// 指令角一阶低通（τ = 0.09s）。决策频率约 13Hz、物理角速度上限 297~460°/s，
        /// 指令直接阶跃会让身体长期贴着上限追（实测六成帧如此），看起来就是「一抖一抖地急转」。
        /// 注意：这是意图层平滑，物理限速仍在 Snake.Update，不会导致瞬移转向。
        /// </summary>
        private float Lowpass(float angle, float dt)
        {
            if (!_hasSmooth)
            {
                _hasSmooth = true;
                _smoothAngle = angle;
                return angle;
            }
            float k = dt > 0f ? (1f - Mathf.Exp(-dt / AiConstants.LowpassTau)) : 0f;
            _smoothAngle = MathUtil.NormAngle(
                _smoothAngle + MathUtil.NormAngle(angle - _smoothAngle) * k);
            return _smoothAngle;
        }

        // ------------------------------------------------------------------
        // 调试快照
        // ------------------------------------------------------------------

        /// <summary>取本只 AI 的调试快照（风格 / 压迫 / 难度 / 走神 / 绕圈 / 自避让 / 当前目标）。</summary>
        public AiDebug CaptureDebug()
        {
            AiDebug d = default(AiDebug);
            d.SnakeId = _snake.Id;
            d.StyleKey = StyleRuntime.KeyOf(_style);
            d.StyleLabel = StyleRuntime.LabelOf(_style);
            d.Level = _lastLevel;
            d.Pressure = _lastPressure;
            d.Hunt = _lastHunt;
            d.Maturity = _lastMaturity;
            d.Sense = _lastSense;
            d.Guard = _lastGuard;
            d.Skill = _skill;
            d.TurnMul = _skill * _lastTurnFactor;
            d.Frozen = _snake.Frozen;
            d.Mistake = _mistake;
            d.Lapses = _lapses;
            d.MistakeFrames = _mistakeFrames;
            d.LoopTriggers = _loopGuard.Triggers;
            d.EscapeHits = _selfAvoid.EscapeHits;
            d.EscapeStuck = _selfAvoid.EscapeStuck;
            d.HasTarget = _hasTarget;
            d.Target = _hasTarget ? _target : default(FoodEntry);
            if (_hasTarget)
            {
                float dx = _target.X - _snake.Head.x;
                float dy = _target.Y - _snake.Head.y;
                d.TargetDistance = Mathf.Sqrt(dx * dx + dy * dy);
            }
            else
            {
                d.TargetDistance = 0f;
            }
            return d;
        }
    }
}
