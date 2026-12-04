using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;

namespace PoseSnake.Core
{
    /// <summary>
    /// M1 · 蛇实体：玩家与 AI 共用的唯一物理实现（跟随链身体 / 曲率上限转向（最小转弯半径） / 越大越慢 / 冻结与增益计时）。
    /// 玩法职责：吃下 ControlInput 后推进一条蛇的朝向与位置，并对外暴露半径、朝向、本帧转角这些判定量；
    /// 判定生死（墙 / 自撞 / 头撞头 / 撞身）在 CollisionRules，奖励与散落食物在世界层 —— 本类只管"这条蛇怎么动"。
    /// 纯 C# 类，不继承 MonoBehaviour：Update / Reset / Kill 与 Unity 消息同名，挂在组件上会被编辑器按消息派发。
    /// </summary>
    public sealed class Snake : ISnake
    {
        // ------------------------------------------------------------------
        // 身份与个体差异（构造时定死：玩家与 AI 走同一条构造路径，AI 没有任何物理后门）
        // ------------------------------------------------------------------
        private readonly int _id;
        private readonly bool _isPlayer;
        private readonly int _playerIndex;

        /// <summary>个体转向能力倍率（AI 的 0.62~0.96 技能值；玩家恒为 1）：等价于把最小转弯半径除以它（越大越灵活）。</summary>
        private readonly float _turnMul;

        /// <summary>个体速度浮动（AI 的 1±10%；玩家恒为 1），只乘在基准速度上，不改「越大越慢」曲线。</summary>
        private readonly float _speedMul;

        // ------------------------------------------------------------------
        // 身体与表现量
        // ------------------------------------------------------------------
        /// <summary>
        /// 角色皮肤 id（null = 默认经典 = 程序化头）。纯表现，不参与任何判定；
        /// 由世界层在开局分配，**Snake.Reset（复活 / 重生）绝不碰它**，所以一局之内换不了皮、死亡也不会丢。
        /// </summary>
        private string _skinId;

        /// <summary>身体节点：0 = 头，末尾 = 尾。每节被前一节拖着走，只在被拉长时拉回。</summary>
        private readonly List<Vector2> _body = new List<Vector2>();

        /// <summary>
        /// 亮度脉冲（扫光），与 _body 同长：世界层在吃到 / 吞并时写一次触发（SetHeadPulse），
        /// 之后每帧按"波前从头推进到尾 + 短拖尾"重算每一节的值（纯表现，不参与判定）。
        /// 旧实现是"整体乘 exp(-4.5dt) 衰减 + 每帧只往尾传一节"：传递速度跟着帧率走
        /// （240fps 下 ≈240 节/秒，17 节的身体 0.07 秒就整条亮完），峰值还按 0.853^idx 衰减，
        /// 视觉上只是一下闪，读不出"从头扫到尾"。
        /// </summary>
        private readonly List<float> _pulse = new List<float>();

        /// <summary>扫光波前已经走了多少秒（&lt; 0 = 当前没有扫光在播）。</summary>
        private float _pulseAge = -1f;

        /// <summary>本次扫光"波前从 idx=0 走到 idx=n-1"的总时长（秒；触发时按节数自适应，与帧率无关）。</summary>
        private float _pulseDur = 0.45f;

        /// <summary>本次扫光的拖尾长度（节）：波前后方线性衰减到 0 的节数。</summary>
        private float _pulseTrail = 6f;

        /// <summary>本次扫光的峰值倍率：普通食物 1、金果 1.4、吞并 / 击杀 1.25。</summary>
        private float _pulseAmp = 1f;

        /// <summary>头部张嘴脉冲（原型 pulse[0]）：吃到 1.3 / 吞并 1.5，按 4.5/秒指数衰减。</summary>
        private float _headChomp;

        /// <summary>上一次脉冲之后长了几节（含小数；金果一次 +3 节，是"这是金果"最可靠的表现层信号）。</summary>
        private float _growSincePulse;

        /// <summary>小数成长累积器：不足一节的加成先攒着，攒满才追加身体（AI 领跑压制用）。</summary>
        private float _growthCarry;

        private float _heading;

        /// <summary>当前速度（世界像素/秒），每帧按长度 + 增益 + 体感倍率重算。</summary>
        private float _speed;

        /// <summary>体感距离倍率（只有玩家提供；AI 恒为 1）。丢帧时保持上一帧值，不回到 1。</summary>
        private float _poseSpeed = 1f;

        /// <summary>本帧实际转过的角度（绝对值），驱动蛇身视觉摆动。</summary>
        private float _turnAmount;

        /// <summary>身体摆动相位：由本帧实际转角给出推进速度（转得越急摆得越快）。</summary>
        private float _wavePhase;

        // ------------------------------------------------------------------
        // 状态与真实时间计时（全部由 TickRealTime 推进，暂停时世界层不调它，承诺时长就自然冻结）
        // ------------------------------------------------------------------
        private bool _alive;
        private float _respawnLeft;
        private float _freezeLeft;
        private float _immuneLeft;
        private readonly float[] _buffLeft = new float[GameConfig.Powerups.TypeCount];

        private int _peakLength;

        /// <summary>死亡后身体被清空，Head 仍要给出"最后一次头部位置"（相机停留 / 飘字 / 结算演出用）。</summary>
        private Vector2 _lastHead;

        // ------------------------------------------------------------------
        // 构造
        // ------------------------------------------------------------------

        /// <summary>最省事的构造：AI（isPlayer = false）拿 PlayerIndex = -1，玩家拿 0，个体倍率都是 1。</summary>
        public Snake(int id, bool isPlayer)
            : this(id, isPlayer, isPlayer ? 0 : -1, 1f, 1f)
        {
        }

        /// <summary>
        /// 完整构造。turnMul / speedMul 是个体差异（AI 的转向技能与速度浮动），玩家传 1；
        /// 非法值（NaN / 非正数）一律按 1 处理，避免一条坏数据把整局物理打飞。
        /// </summary>
        public Snake(int id, bool isPlayer, int playerIndex, float turnMul, float speedMul)
        {
            _id = id;
            _isPlayer = isPlayer;
            _playerIndex = playerIndex;
            _turnMul = IsUsableMul(turnMul) ? turnMul : 1f;
            _speedMul = IsUsableMul(speedMul) ? speedMul : 1f;
            _speed = GameConfig.Snake.BaseSpeed * _speedMul;
            _wavePhase = InitialWavePhase(id);
        }

        // ------------------------------------------------------------------
        // ISnake：只读状态
        // ------------------------------------------------------------------

        public int Id { get { return _id; } }

        public bool IsPlayer { get { return _isPlayer; } }

        public int PlayerIndex { get { return _playerIndex; } }

        /// <summary>
        /// 本局分到的角色皮肤 id（null / 空 = 默认经典，走程序化头）。
        /// 写法只允许世界层（开局分配）；空串一律归一成 null，渲染层因此只需判一次 IsNullOrEmpty。
        /// </summary>
        public string SkinId
        {
            get { return _skinId; }
            set { _skinId = string.IsNullOrEmpty(value) ? null : value; }
        }

        /// <summary>当前节数（含头）。死亡期间为 0（身体已清空）。</summary>
        public int Length { get { return _body.Count; } }

        public bool Alive { get { return _alive; } }

        /// <summary>静止保护期：原地不动、只接收方向输入、不吃食物不拾道具。</summary>
        public bool Frozen { get { return _freezeLeft > 0f; } }

        /// <summary>静止期必然无敌（还没起步就不会被撞死），之外再加无敌计时。</summary>
        public bool Immune { get { return _freezeLeft > 0f || _immuneLeft > 0f; } }

        /// <summary>蛇头位置；死亡后给出死亡瞬间的位置（身体已清空）。</summary>
        public Vector2 Head { get { return _body.Count > 0 ? _body[0] : _lastHead; } }

        public float Heading { get { return _heading; } }

        /// <summary>视觉与判定共用的唯一半径：基础体型乘轻身倍率，所有消费者统一读这里。</summary>
        public float Radius
        {
            get
            {
                float radius = GameConfig.SnakeRadius(_body.Count);
                return HasBuff(PowerupType.LightBody) ? radius * GameConfig.Powerups.LightBody.RadiusMul : radius;
            }
        }

        public float TurnAmount { get { return _turnAmount; } }

        public int PeakLength { get { return _peakLength; } }

        // ------------------------------------------------------------------
        // 本局统计（世界层结算；PeakLength 只增不减，死亡清空身体也不影响它）
        // ------------------------------------------------------------------
        public int Kills { get; set; }

        /// <summary>
        /// 本局正面吞并次数：只有「头撞头 + 长短分明」这一种（长的吃掉短的）才算，与 <see cref="Kills"/>
        /// 的「全部击杀」**分开记** —— 侧撞、围杀让对手死得再多也只加 Kills，不加这里。
        /// 名次裁决的第三级只读它（飞书 3.4 / 3.7），所以它必须只随吞并事件 +1。
        /// 只在 Snake 上而不在 ISnake 上：ISnake 是 AI 侧只认的只读契约，这份统计只服务世界层裁决 / 展示。
        /// </summary>
        public int Swallows { get; set; }
        public int Deaths { get; set; }
        public int FoodEaten { get; set; }

        /// <summary>
        /// 本局"伸手保持高速"的累计秒数（大魔王计分读数，见 <see cref="DemonScore.HighSpeedDistN"/>）：
        /// 世界层每帧判一次——玩家蛇这一帧的 distN ≥ 0.75 就 <c>+= dt</c>；死亡 / 键盘源 / AI 都不累加。
        /// 只服务计分，**不参与任何判定**；每局由 <see cref="GameWorld.Reset"/> 归零（复活不归零）。
        /// </summary>
        public float HighSpeedSec { get; set; }

        /// <summary>
        /// 本局拾取道具数量（大魔王计分读数）：<see cref="GameWorld"/> 的拾取分支自增，吃豆不算。
        /// 只服务计分，不参与任何判定；每局由 <see cref="GameWorld.Reset"/> 归零。
        /// </summary>
        public int Pickups { get; set; }

        // ------------------------------------------------------------------
        // 本类额外公开的只读量（ISnake 已冻结，这些只服务表现层 / 调试，不参与判定）
        // ------------------------------------------------------------------

        /// <summary>当前速度（世界像素/秒）。AI 的预判（追拦截点）与 HUD 的速度读数读它。</summary>
        public float Speed { get { return _speed; } }

        /// <summary>体感距离倍率（0.65~1.80）；镜像框下沿的实时倍率读它。</summary>
        public float PoseSpeed { get { return _poseSpeed; } }

        /// <summary>身体摆动相位。表现层画 S 形摆动时读它（TurnAmount 决定摆幅，相位决定节奏）。</summary>
        public float WavePhase { get { return _wavePhase; } }

        // ------------------------------------------------------------------
        // 身体访问
        // ------------------------------------------------------------------

        /// <summary>取第 index 节；越界自动收到 [0, Length-1]，死亡后返回死亡瞬间的头部位置（避免判定循环抛异常）。</summary>
        public Vector2 GetSegment(int index)
        {
            int n = _body.Count;
            if (n == 0) return _lastHead;
            if (index <= 0) return _body[0];
            if (index >= n) return _body[n - 1];
            return _body[index];
        }

        // ------------------------------------------------------------------
        // 墙
        // ------------------------------------------------------------------

        /// <summary>
        /// 头部是否撞墙：判定线 = GameConfig.Snake.WallPad + 头视觉半径（1.12r，见 CollisionRules.WallMargin）——
        /// 头的**边缘**贴到墙面就算撞墙；边界本身（≤）算撞，"恰好到线"即死。
        /// </summary>
        public bool HitWall()
        {
            if (_body.Count == 0) return false;
            float pad = CollisionRules.WallMargin(this);
            Vector2 h = _body[0];
            return h.x <= pad || h.x >= GameConfig.World.Width - pad
                || h.y <= pad || h.y >= GameConfig.World.Height - pad;
        }

        /// <summary>
        /// 把头部夹回世界内，用于死亡瞬间的收束（尸体、飘字、相机都停在一个合法位置）与「撞墙免死」的贴墙。
        /// 夹的仍是 CollisionRules.WallMargin 那条判定线（WallPad + 1.12r），所以头正好停在"边缘贴住墙面"，
        /// 不会像以前那样半个头埋进墙体。
        /// </summary>
        public void ClampToWorld()
        {
            if (_body.Count == 0) return;
            float pad = CollisionRules.WallMargin(this);
            Vector2 h = _body[0];
            h.x = Mathf.Clamp(h.x, pad, GameConfig.World.Width - pad);
            h.y = Mathf.Clamp(h.y, pad, GameConfig.World.Height - pad);
            _body[0] = h;
            _lastHead = h;
        }

        // ------------------------------------------------------------------
        // 自撞（M1 交付项；判定式只存在一份，见 CollisionRules.HitSelf）
        // ------------------------------------------------------------------

        /// <summary>
        /// 按自身身份取规则的自撞判定（现行口径，别再写旧常数 9/0.62、12/0.45）：
        ///   · 判定半径 = 当前身体半径 × GameConfig.Collide.HitTolerance(0.95)，玩家与 AI 同一个值；
        ///   · **玩家与 AI 自撞均免死**：判到只填重叠诊断（GameWorld.ReportSelfHits 的 [SelfHit] 行），
        ///     不 Kill、不产事件、不记死亡、不改长度；
        ///   · GameConfig.Ai.SelfHit.Skip 只控制"从第几节起扫"（玩家 9 / AI 12），与半径、生死都无关。
        /// </summary>
        public bool HitSelf()
        {
            return CollisionRules.HitSelf(this);
        }

        /// <summary>显式指定规则的自撞判定（调试 / 离线统计用，正式玩法请用无参重载）。</summary>
        public bool HitSelf(int skip, float radiusMul)
        {
            return CollisionRules.HitSelf(this, skip, radiusMul);
        }

        // ------------------------------------------------------------------
        // 生长
        // ------------------------------------------------------------------

        /// <summary>长 n 节：沿尾节指向再铺节点（原型同款），同时刷新峰值长度。</summary>
        public void Grow(int n)
        {
            if (n <= 0 || _body.Count == 0) return;
            float segDist = GameConfig.Snake.SegDist;
            for (int i = 0; i < n; i++)
            {
                Vector2 tail = _body[_body.Count - 1];
                Vector2 prev = _body.Count >= 2 ? _body[_body.Count - 2] : tail;
                float dx = tail.x - prev.x;
                float dy = tail.y - prev.y;
                // 与原型 Math.hypot(...) || 1 一致：只有一节时 d 兜底为 1，新节直接叠在尾节点上
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d < 1e-6f) d = 1f;
                _body.Add(new Vector2(tail.x + (dx / d) * segDist, tail.y + (dy / d) * segDist));
                _pulse.Add(0f);
            }
            if (_body.Count > _peakLength) _peakLength = _body.Count;
            // 扫光记账：EatOne 先 Grow 再 SetHeadPulse，所以这次脉冲对应"刚长了多少节"
            _growSincePulse += n;
        }

        /// <summary>小数成长：攒够整节才真正追加身体节点（避免"吃了却没长"的断裂感）。</summary>
        public void GrowFractional(float amount)
        {
            if (!(amount > 0f)) return;
            _growthCarry += amount;
            int whole = (int)Mathf.Floor(_growthCarry);
            if (whole <= 0)
            {
                // 不足一节：脉冲记账按本次真实增量（金果对 AI 是 1.8 节左右，不能只看整节）
                _growSincePulse += amount;
                return;
            }
            _growthCarry -= whole;
            Grow(whole);                        // 内部记账 += whole
            _growSincePulse += amount - whole;  // 补上小数部分 ⇒ 总增量恰好 = amount
        }

        /// <summary>
        /// 每局清零峰值长度（ISnake 的 PeakLength 只读，没有 setter）。
        /// 重开一局时由世界层在重置蛇群时调用；复活不要调它，否则同长度裁决用的本局峰值会被抹掉。
        /// </summary>
        public void ResetPeakLength(int segments)
        {
            _peakLength = segments < 0 ? 0 : segments;
        }

        /// <summary>
        /// 峰值长度兜底刷新：世界层在每帧统计（帧末）调一次，保证"本局到过的最大节数"只增不减。
        /// Grow / Update / Reset 内部已经会刷新，这里是给世界层的帧序留一个显式、可断言的落点
        /// （M2 的 stats 步骤不能读到手写的另一份峰值）。
        /// </summary>
        public void RefreshPeakLength()
        {
            if (_body.Count > _peakLength) _peakLength = _body.Count;
        }

        // ------------------------------------------------------------------
        // 出生 / 死亡
        // ------------------------------------------------------------------

        /// <summary>在指定位置重生：身体按 heading 反推成一条直线，清空增益，回到未冻结状态。</summary>
        public void Reset(float x, float y, float heading, int segments)
        {
            _body.Clear();
            _pulse.Clear();
            _growthCarry = 0f;
            _growSincePulse = 0f;
            _pulseAge = -1f;
            _pulseDur = 0.45f;
            _pulseTrail = SweepTrailSegs;
            _pulseAmp = SweepAmpFood;
            _headChomp = 0f;

            int n = segments < 1 ? 1 : segments;
            float segDist = GameConfig.Snake.SegDist;
            float dx = Mathf.Cos(heading);
            float dy = Mathf.Sin(heading);
            for (int i = 0; i < n; i++)
            {
                _body.Add(new Vector2(x - dx * i * segDist, y - dy * i * segDist));
                _pulse.Add(0f);
            }

            _lastHead = new Vector2(x, y);
            _heading = MathUtil.NormAngle(heading);
            // 复活 / 重开不带上一局的任何道具增益
            ClearBuffs();
            // 角色皮肤（_skinId）**有意不清**：复活 / 重生要保留同一个角色；换不换皮由世界层每局重新分配。
            _speed = GameConfig.Snake.BaseSpeed * _speedMul;
            _alive = true;
            _respawnLeft = 0f;
            _freezeLeft = 0f;
            _poseSpeed = 1f;
            _turnAmount = 0f;
            _wavePhase = InitialWavePhase(_id);
            if (n > _peakLength) _peakLength = n;
        }

        /// <summary>
        /// 死亡瞬间调用（调用方必须先读 Length 并取走身体：本方法会清空身体）。
        /// 只做状态切换与复活倒计时，不做散落 / 飘字 / 奖励 —— 那些属于世界层。
        /// </summary>
        public void Kill(float respawnDelaySec)
        {
            if (!_alive) return;
            if (_body.Count > 0) _lastHead = _body[0];
            _alive = false;
            ClearBuffs();
            _body.Clear();
            _pulse.Clear();
            _pulseAge = -1f;
            _headChomp = 0f;
            _growSincePulse = 0f;
            _turnAmount = 0f;
            _freezeLeft = 0f;
            _respawnLeft = respawnDelaySec > 0f ? respawnDelaySec : 0f;
        }

        // ------------------------------------------------------------------
        // ISnake：真实时间计时
        // ------------------------------------------------------------------

        public float RespawnLeftSec { get { return _respawnLeft; } }

        public float FreezeLeftSec { get { return _freezeLeft; } }

        public float ImmuneLeftSec { get { return _immuneLeft; } }

        /// <summary>挂静止保护期（开局 / 复活）：时长由 TuningRules.FreezeSeconds 给出，玩家与 AI 共用。</summary>
        public void SetFreeze(float seconds)
        {
            _freezeLeft = seconds > 0f ? seconds : 0f;
        }

        /// <summary>
        /// 挂无敌。与原型一致是"覆盖"而不是"取较长"：吞并后的 500ms 可以短于开局 1.4 秒，
        /// 因为原型写的就是绝对截止时刻，这里不擅自改成只增不减。
        /// </summary>
        public void SetImmune(float seconds)
        {
            _immuneLeft = seconds > 0f ? seconds : 0f;
        }

        /// <summary>
        /// 用真实时间推进复活 / 冻结 / 无敌 / 道具增益。暂停时世界层不调本方法，这些"承诺时长"就冻结，
        /// 与 120 秒倒计时同口径（有意区别于原型的墙钟，见 TECH_DESIGN 4.3）。
        /// </summary>
        public void TickRealTime(float realDt)
        {
            if (!(realDt > 0f)) return;
            if (_respawnLeft > 0f) _respawnLeft = Mathf.Max(0f, _respawnLeft - realDt);
            if (_freezeLeft > 0f) _freezeLeft = Mathf.Max(0f, _freezeLeft - realDt);
            if (_immuneLeft > 0f) _immuneLeft = Mathf.Max(0f, _immuneLeft - realDt);
            for (int i = 0; i < _buffLeft.Length; i++)
                if (_buffLeft[i] > 0f) _buffLeft[i] = Mathf.Max(0f, _buffLeft[i] - realDt);
        }

        // ------------------------------------------------------------------
        // 道具增益
        // ------------------------------------------------------------------

        public bool HasBuff(PowerupType type)
        {
            return BuffLeft(type) > 0f;
        }

        public float BuffLeft(PowerupType type)
        {
            int i = (int)type;
            return i >= 0 && i < _buffLeft.Length ? _buffLeft[i] : 0f;
        }

        /// <summary>Same type refreshes to the longer duration. Types are independent.</summary>
        public void ApplyBuff(PowerupType type, float seconds)
        {
            int i = (int)type;
            if (!_alive || i < 0 || i >= _buffLeft.Length || float.IsInfinity(seconds)) return;
            if (seconds > _buffLeft[i]) _buffLeft[i] = seconds;
        }

        public void ClearBuffs()
        {
            System.Array.Clear(_buffLeft, 0, _buffLeft.Length);
        }

        // ------------------------------------------------------------------
        // 每帧推进（物理 dt）
        // ------------------------------------------------------------------

        /// <summary>
        /// 一帧运动：体感倍率 → 速度重算 → 冻结分支 → 转向（曲率上限，必要时拆子步）→ 前进 → 身体跟随链 → 摆动相位与脉冲衰减。
        /// 顺序不能换：转向必须在前进之前（否则方向晚一帧），身体跟随链必须在前进之后（否则头被自己拽住）。
        /// </summary>
        public void Update(float dt, ControlInput control, Tuning tuning)
        {
            if (!_alive) return;

            // ---- 1. 体感距离倍率：只有本帧有有效控制量才更新 ----
            // 丢帧时沿用上一帧倍率（不是回到 1），否则姿态一断速度就会突然跳一档。
            if (control.HasValue) _poseSpeed = control.SpeedScale;

            // ---- 2. 速度：每帧按当前节数重算，吃食物 / 吞并 / 复活都不需要额外同步 ----
            RecomputeSpeed(tuning);

            // ---- 3. 静止保护期：真的"静止"，不是慢慢爬 ----
            // 位置、身体节点、摆动相位、脉冲全不动，但方向输入照常接收：
            // 每帧把朝向直接对齐到玩家此刻给的角度，保护期一结束就朝那个方向出发。
            if (Frozen)
            {
                if (control.HasValue) _heading = MathUtil.NormAngle(control.AngleRad);
                _turnAmount = 0f;
                return;
            }

            _turnAmount = 0f;

            if (_body.Count == 0) return;

            // ---- 4+5. 转向与前进：曲率上限（最小转弯半径）+ 大转角子步 ----
            // 转向必须在前进之前（否则方向晚一帧）。子步解决"一帧转一次再直行"在满舵时画出的多边形：
            // 一帧转角 Δθ 超过 Turn.MaxStepAngle 就拆成 k 步，每步转 Δθ/k、走进 v·dt/k，轨迹于是落回同一个圆。
            Vector2 head = _body[0];
            float targetAngle = 0f;
            float omega = 0f;          // 本帧角速度上限（弧度/秒）
            int subSteps = 1;
            float subDt = dt;

            if (control.HasValue)
            {
                // 玩家的 Wobble 恒为 0，所以玩家的位移方向只由"手腕相对圆心的角度"决定。
                targetAngle = control.AngleRad + control.Wobble;

                // 曲率上限是硬上限：不再乘旧版的固定角速度 Rate / 掉头补偿 ReverseBoost ——
                // 任何"角度差越大转得越快"的补偿都会让最小半径随目标角度变小，这里只认 MinRadiusMul。
                // 半径 = 基准身体半径 × MinRadiusMul ÷ 个体转向倍率（_turnMul 越大 ⇒ 半径越小 = 越灵活）；
                // ω = 速度 / 半径：与速度成正比，所以满舵轨迹半径恒定，不再随体感倍率 / 长度 / 加速道具变化。
                // TurnEase 只由 AI 提供（难度 / 风格的转向倍率，玩家恒为 1），等价于"把半径除以它"。
                float radius = GameConfig.TurnRadius(tuning.MinRadiusMul) / _turnMul;
                if (HasBuff(PowerupType.SharpTurn)) radius *= GameConfig.Powerups.SharpTurn.TurnRadiusMul;
                omega = _speed / radius * control.TurnEase;

                // 本帧真正要转的角度（未拆分）= min(目标差, 上限)
                float diff = MathUtil.NormAngle(targetAngle - _heading);
                float deltaFrame = Mathf.Min(Mathf.Abs(diff), omega * dt);
                if (deltaFrame > GameConfig.Turn.MaxStepAngle)
                {
                    subSteps = Mathf.CeilToInt(deltaFrame / GameConfig.Turn.MaxStepAngle);
                    if (subSteps < 1) subSteps = 1;
                    subDt = dt / subSteps;
                }
            }

            float turned = 0f;
            for (int step = 0; step < subSteps; step++)
            {
                if (control.HasValue)
                {
                    float diff = MathUtil.NormAngle(targetAngle - _heading);
                    float stepMax = omega * subDt;
                    float stepTurn = MathUtil.Clamp(diff, -stepMax, stepMax);
                    _heading = MathUtil.NormAngle(_heading + stepTurn);
                    turned += Mathf.Abs(stepTurn);
                }
                head.x += Mathf.Cos(_heading) * _speed * subDt;
                head.y += Mathf.Sin(_heading) * _speed * subDt;
            }

            _body[0] = head;
            // 本帧实际转过的总角度：蛇身视觉摆动的唯一驱动量（没转就是 0，直行只留呼吸感）。
            // 与拆分前同口径（整帧转角之和）；数值本身跟着曲率上限变小（满舵每帧转得更少），
            // 所以 SnakePath 的摆幅/相位推进都比旧版小一档，若要回到原来的扭动感改 PresConst 的增益即可。
            _turnAmount = turned;

            // ---- 6. 身体跟随链：每节被前一节拖着走，只在被拉长时拉回 ----
            FollowBody();

            // ---- 7. 摆动相位（转角越大推进越快）+ 亮度脉冲衰减 ----
            _wavePhase += (2.0f + Mathf.Min(3f, _turnAmount * 12f)) * dt;
            AdvancePulse(dt);

            // ---- 8. 峰值长度：兜底刷新，死亡清空身体也不回退 ----
            if (_body.Count > _peakLength) _peakLength = _body.Count;
        }

        private void FollowBody()
        {
            for (int i = 1; i < _body.Count; i++)
                _body[i] = FollowSegment(_body[i - 1], _body[i]);
        }

        private static Vector2 FollowSegment(Vector2 prev, Vector2 cur)
        {
            float dx = cur.x - prev.x;
            float dy = cur.y - prev.y;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            if (d < 1e-6f) { dx = 1f; dy = 0f; d = 1f; }
            float segDist = GameConfig.Snake.SegDist;
            if (d <= segDist) return cur;
            float k = segDist / d;
            return new Vector2(prev.x + dx * k, prev.y + dy * k);
        }

        /// <summary>External push only: no steering change, unsafe extra movement is dropped.</summary>
        internal void TryRepulsionMove(Vector2 delta, IReadOnlyList<Snake> snakes)
        {
            if (!Alive || Frozen || HitWall()) return;
            Vector2 start = Head;
            // HitWall treats exact equality as a hit. Leave a tiny gap so the force never kills at the clamp.
            float pad = CollisionRules.WallMargin(this) + 0.01f;
            Vector2 end = new Vector2(Mathf.Clamp(start.x + delta.x, pad, GameConfig.World.Width - pad),
                Mathf.Clamp(start.y + delta.y, pad, GameConfig.World.Height - pad));
            if (MathUtil.Dist2(start.x, start.y, end.x, end.y) < 1e-8f) return;

            for (int i = 0; i < snakes.Count; i++)
            {
                Snake other = snakes[i];
                if (other == this || !other.Alive) continue;
                Vector2 oh = other.Head;
                float headR = CollisionRules.HeadOnRadius(this, other);
                // Leave existing head contacts to baseline collision arbitration (including coincident heads).
                if (MathUtil.Dist2(start.x, start.y, oh.x, oh.y) <= headR * headR
                    || EntersCircle(start, end, oh, headR)) return;
                float bodyR = CollisionRules.BodyHitRadius(this, other);
                for (int k = CollisionRules.BodyHitSkip; k < other.Length; k++)
                    if (EntersCircle(start, end, other.GetSegment(k), bodyR)) return;

                // Moving the head can also drag this snake's body into the other snake's head.
                bodyR = CollisionRules.BodyHitRadius(other, this);
                Vector2 prev = end;
                for (int k = 1; k < _body.Count; k++)
                {
                    Vector2 cur = _body[k];
                    Vector2 next = FollowSegment(prev, cur);
                    if (k >= CollisionRules.BodyHitSkip && EntersCircle(cur, next, oh, bodyR)) return;
                    prev = next;
                }
            }
            _body[0] = end;
            FollowBody();
        }

        private static bool EntersCircle(Vector2 from, Vector2 to, Vector2 center, float radius)
        {
            float dx = to.x - from.x, dy = to.y - from.y;
            float movement2 = dx * dx + dy * dy;
            if (movement2 < 1e-8f) return false;
            float x = from.x - center.x, y = from.y - center.y;
            // For an existing overlap, only movement farther in is unsafe. Moving away can clear it.
            float t = Mathf.Clamp01(-(x * dx + y * dy) / movement2);
            if (t <= 0f) return false;
            float nearX = x + t * dx, nearY = y + t * dy;
            return nearX * nearX + nearY * nearY <= radius * radius;
        }

        /// <summary>
        /// 速度 = BaseSpeed × speedMul × (1 - strength × (1 - e^(-额外节数/scale))) × boost × clamp(poseSpeed)。
        /// 倍率只做"最后一乘"，不改「越大越慢」曲线本身：大蛇吃了加速照样比小蛇慢，只是整体快一档。
        /// </summary>
        private void RecomputeSpeed(Tuning tuning)
        {
            float slow = TuningRules.SlowdownFactor(_body.Count, tuning);
            float boost = HasBuff(PowerupType.Boost) ? GameConfig.Powerups.Boost.SpeedMul : 1f;
            // 注意夹的是 MinLimit / MaxLimit（0.40~1.80），不是体感侧平滑目标 Min / Max（0.65~1.80）
            float pose = MathUtil.Clamp(_poseSpeed, GameConfig.Pose.Speed.MinLimit, GameConfig.Pose.Speed.MaxLimit);
            _speed = GameConfig.Snake.BaseSpeed * _speedMul * slow * boost * pose;
        }

        // ------------------------------------------------------------------
        // 扫光参数（纯表现：只决定 _pulse 的波形，不参与任何判定）
        // ------------------------------------------------------------------

        /// <summary>扫完整条身体的基础时长（秒/节）：0.018 × 节数，再夹到 [0.35, 0.55] 秒。</summary>
        private const float SweepSecPerSeg = 0.018f;

        /// <summary>扫光时长下限（秒）：短蛇也至少要看得出"光在走"。</summary>
        private const float SweepMinSec = 0.35f;

        /// <summary>扫光时长上限（秒）：长蛇扫得更快，保证体感一致（而不是越长越慢）。</summary>
        private const float SweepMaxSec = 0.55f;

        /// <summary>波前**前方**的爬升宽度（节）：还没扫到的地方提前 3 节起亮，边缘不会是一刀硬边。</summary>
        private const float SweepLeadSegs = 3f;

        /// <summary>波前**后方**的拖尾长度（节）：亮过之后线性衰减到 0（普通食物）。</summary>
        private const float SweepTrailSegs = 6f;

        /// <summary>金果拖尾倍率（×1.5）：更亮也拖得更长。</summary>
        private const float SweepTrailBigMul = 1.5f;

        /// <summary>吞并 / 击杀拖尾倍率（×1.2）：比普通食物长一点，但不抢金果。</summary>
        private const float SweepTrailKillMul = 1.2f;

        /// <summary>普通食物峰值倍率。</summary>
        private const float SweepAmpFood = 1f;

        /// <summary>金果峰值倍率（×1.4）。</summary>
        private const float SweepAmpBig = 1.4f;

        /// <summary>吞并 / 击杀峰值倍率。</summary>
        private const float SweepAmpKill = 1.25f;

        /// <summary>张嘴脉冲的衰减速度（原型 decayPulse 的 4.5）。</summary>
        private const float HeadChompDecay = 4.5f;

        /// <summary>
        /// 一次脉冲前长了 ≥ 1.5 节 ⇒ 吃的是金果。
        /// 普通食物 +1（AI 折扣后 ≤0.9），金果 +3（AI 折扣后 ≥1.8），两者不会混淆。
        /// </summary>
        private const float BigGrowThreshold = 1.5f;

        /// <summary>吞并 / 击杀的脉冲值（1.5）与吃食物（1.3）的分界。</summary>
        private const float KillPulseThreshold = 1.45f;

        /// <summary>
        /// 推进扫光：时间驱动、与帧率无关；每帧把波前位置写进 _pulse 供渲染层逐顶点取色。
        /// 旧实现"每帧只往尾传一节"在 240fps 下 17 节只要 0.07 秒 —— 这正是"看不出扫光、只觉头闪一下"的根因。
        /// </summary>
        private void AdvancePulse(float dt)
        {
            int n = _pulse.Count;
            if (n == 0) return;

            if (_headChomp > 0.001f) _headChomp *= Mathf.Exp(-HeadChompDecay * dt);
            else _headChomp = 0f;

            if (_pulseAge < 0f) return;

            _pulseAge += dt;
            float denom = n > 1 ? n - 1 : 1f;
            // 拖尾 + 前导都扫出尾巴外才算结束，否则尾端会"亮到一半突然全灭"
            if (_pulseAge >= _pulseDur * (1f + (_pulseTrail + SweepLeadSegs) / denom))
            {
                _pulseAge = -1f;
                for (int i = 0; i < n; i++) _pulse[i] = 0f;
                return;
            }
            FillPulse();
        }

        /// <summary>
        /// 按当前波前位置重算每一节的亮度（0.._pulseAmp）：
        ///   · 波前 = (n-1) × age/dur，从 idx=0 线性推进到 idx=n-1（全段 0.35~0.55 秒，按长度自适应）；
        ///   · 波前前方 3 节：smoothstep 爬升 0→1，亮光前沿是软的；
        ///   · 波前后方 trail 节：线性衰减到 0，形成短拖尾 —— 绝不会整条同时亮。
        /// 只写已有的 List&lt;float&gt;，不新增数组、不分配。
        /// </summary>
        private void FillPulse()
        {
            int n = _pulse.Count;
            if (n == 0) return;
            if (_pulseAge < 0f)
            {
                for (int i = 0; i < n; i++) _pulse[i] = 0f;
                return;
            }
            float denom = n > 1 ? n - 1 : 1f;
            float front = denom * (_pulseAge / _pulseDur);
            for (int i = 0; i < n; i++)
            {
                float d = front - i;      // > 0 = 已扫过（头侧），< 0 = 还没扫到（尾侧）
                float v = 0f;
                if (d >= 0f)
                {
                    if (d < _pulseTrail) v = 1f - d / _pulseTrail;
                }
                else if (d >= -SweepLeadSegs)
                {
                    float t = (d + SweepLeadSegs) / SweepLeadSegs;
                    v = t * t * (3f - 2f * t);
                }
                _pulse[i] = v * _pulseAmp;
            }
        }

        // ------------------------------------------------------------------
        // 本类额外公开：表现层脉冲与尸体散落采样
        // ------------------------------------------------------------------

        /// <summary>
        /// 触发一次扫光（吃到食物 1.3、吞并 1.5，与原型同值）：记下本次波形参数并立刻算一帧，
        /// 所以吃到的**那一帧**渲染层就能看到光（不用等到下一帧）。越界 / 已死亡时静默忽略。
        /// 金果识别：吃之前刚长了 ≥1.5 节（普通 +1、金果 +3）—— 不需要世界层多传一个参数。
        /// </summary>
        public void SetHeadPulse(float value)
        {
            int n = _pulse.Count;
            if (n == 0) return;

            bool kill = value >= KillPulseThreshold;
            bool big = !kill && _growSincePulse >= BigGrowThreshold;
            _growSincePulse = 0f;

            _headChomp = value > 0f ? value : 0f;
            if (kill)
            {
                _pulseAmp = SweepAmpKill;
                _pulseTrail = SweepTrailSegs * SweepTrailKillMul;
            }
            else if (big)
            {
                _pulseAmp = SweepAmpBig;
                _pulseTrail = SweepTrailSegs * SweepTrailBigMul;
            }
            else
            {
                _pulseAmp = SweepAmpFood;
                _pulseTrail = SweepTrailSegs;
            }
            _pulseDur = Mathf.Clamp(n * SweepSecPerSeg, SweepMinSec, SweepMaxSec);
            _pulseAge = 0f;
            FillPulse();
        }

        /// <summary>读第 index 节的亮度脉冲（0..1.4，波前附近最高），表现层逐顶点提亮用。</summary>
        public float GetPulse(int index)
        {
            int n = _pulse.Count;
            if (n == 0 || index < 0 || index >= n) return 0f;
            return _pulse[index];
        }

        /// <summary>头部张嘴脉冲（0..1.5）：吃到 / 吞并后按 4.5/秒衰减，渲染层用它决定嘴张多大。</summary>
        public float HeadPulse { get { return _headChomp; } }

        /// <summary>当前是否有扫光在播（调试 / 探针用）。</summary>
        public bool PulseActive { get { return _pulseAge >= 0f; } }

        /// <summary>
        /// 死亡散落采样：按"步长 = ceil(节数/上限)"均匀取样，最多 max 个（原型 scatterPositions 同款）。
        /// 输入是 CollisionEvent.BodyPoints（死亡瞬间的身体快照），因为 Snake 的身体此时已被清空。
        /// </summary>
        public static void SampleScatterPositions(IReadOnlyList<Vector2> bodyPoints, int max, List<Vector2> outPositions)
        {
            if (outPositions == null || bodyPoints == null) return;
            int n = bodyPoints.Count;
            if (n == 0) return;
            int cap = max < 1 ? 1 : max;
            int step = Mathf.Max(1, Mathf.CeilToInt((float)n / cap));
            for (int i = 0; i < n; i += step) outPositions.Add(bodyPoints[i]);
        }

        // ------------------------------------------------------------------
        // 内部工具
        // ------------------------------------------------------------------

        private static bool IsUsableMul(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v) && v > 0f;
        }

        /// <summary>
        /// 摆动初相位。原型用 Math.random()*10 只为"每条蛇摆得不同步"，纯表现；
        /// 本工程禁止全局随机、又不许为表现消耗共享随机流，所以改成 id 派生的固定偏移（黄金角递推，肉眼同样错开）。
        /// </summary>
        private static float InitialWavePhase(int id)
        {
            const float GoldenAngle = 2.399963f;
            float phase = id * GoldenAngle;
            float tau = Mathf.PI * 2f;
            phase = phase - Mathf.Floor(phase / tau) * tau;
            return phase;
        }
    }
}
