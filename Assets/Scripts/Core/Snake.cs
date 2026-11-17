using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;

namespace PoseSnake.Core
{
    /// <summary>
    /// M1 · 蛇实体：玩家与 AI 共用的唯一物理实现（跟随链身体 / 受限角速度转向 / 越大越慢 / 冻结与增益计时）。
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

        /// <summary>个体转向能力倍率（AI 的 0.62~0.96 技能值；玩家恒为 1），只乘在转向角速度上。</summary>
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

        /// <summary>亮度脉冲，与 _body 同长：世界层写头部，每帧指数衰减并向尾部传递（纯表现，不参与判定）。</summary>
        private readonly List<float> _pulse = new List<float>();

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
        private float _boostLeft;
        private float _magnetLeft;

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

        /// <summary>视觉与判定共用的唯一半径：直接问 GameConfig.SnakeRadius，不许缓存后再自行加减。</summary>
        public float Radius { get { return GameConfig.SnakeRadius(_body.Count); } }

        public float TurnAmount { get { return _turnAmount; } }

        public int PeakLength { get { return _peakLength; } }

        // ------------------------------------------------------------------
        // 本局统计（世界层结算；PeakLength 只增不减，死亡清空身体也不影响它）
        // ------------------------------------------------------------------
        public int Kills { get; set; }
        public int Deaths { get; set; }
        public int FoodEaten { get; set; }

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

        /// <summary>头部是否撞墙：世界边界内缩 GameConfig.Snake.WallPad（10）。</summary>
        public bool HitWall()
        {
            if (_body.Count == 0) return false;
            float pad = GameConfig.Snake.WallPad;
            Vector2 h = _body[0];
            return h.x < pad || h.x > GameConfig.World.Width - pad
                || h.y < pad || h.y > GameConfig.World.Height - pad;
        }

        /// <summary>把头部夹回世界内，用于死亡瞬间的收束（尸体、飘字、相机都停在一个合法位置）。</summary>
        public void ClampToWorld()
        {
            if (_body.Count == 0) return;
            float pad = GameConfig.Snake.WallPad;
            Vector2 h = _body[0];
            h.x = Mathf.Clamp(h.x, pad, GameConfig.World.Width - pad);
            h.y = Mathf.Clamp(h.y, pad, GameConfig.World.Height - pad);
            _body[0] = h;
            _lastHead = h;
        }

        // ------------------------------------------------------------------
        // 自撞（M1 交付项；判定式只存在一份，见 CollisionRules.HitSelf）
        // ------------------------------------------------------------------

        /// <summary>按自身身份取规则的自撞判定：玩家 skip 9 / 0.62，AI skip 12 / 0.45。</summary>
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
        }

        /// <summary>小数成长：攒够整节才真正追加身体节点（避免"吃了却没长"的断裂感）。</summary>
        public void GrowFractional(float amount)
        {
            if (!(amount > 0f)) return;
            _growthCarry += amount;
            int whole = (int)Mathf.Floor(_growthCarry);
            if (whole <= 0) return;
            _growthCarry -= whole;
            Grow(whole);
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
            _body.Clear();
            _pulse.Clear();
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
            if (_boostLeft > 0f) _boostLeft = Mathf.Max(0f, _boostLeft - realDt);
            if (_magnetLeft > 0f) _magnetLeft = Mathf.Max(0f, _magnetLeft - realDt);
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
            switch (type)
            {
                case PowerupType.Boost: return _boostLeft;
                case PowerupType.Magnet: return _magnetLeft;
                default: return 0f;
            }
        }

        /// <summary>同类不叠乘倍率，只把时长刷新到满（剩余 3 秒时再吃加速 → 回到 5 秒）。</summary>
        public void ApplyBuff(PowerupType type, float seconds)
        {
            if (!(seconds > 0f)) return;
            switch (type)
            {
                case PowerupType.Boost:
                    if (seconds > _boostLeft) _boostLeft = seconds;
                    break;
                case PowerupType.Magnet:
                    if (seconds > _magnetLeft) _magnetLeft = seconds;
                    break;
            }
        }

        public void ClearBuffs()
        {
            _boostLeft = 0f;
            _magnetLeft = 0f;
        }

        // ------------------------------------------------------------------
        // 每帧推进（物理 dt）
        // ------------------------------------------------------------------

        /// <summary>
        /// 一帧运动：体感倍率 → 速度重算 → 冻结分支 → 转向限速 → 前进 → 身体跟随链 → 摆动相位与脉冲衰减。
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

            if (control.HasValue)
            {
                // ---- 4. 转向：目标角 + AI 航线摆动，以受限角速度追过去 ----
                // 玩家的 Wobble 恒为 0，所以玩家的位移方向只由"手腕相对圆心的角度"决定。
                float targetAngle = control.AngleRad + control.Wobble;
                float diff = MathUtil.NormAngle(targetAngle - _heading);

                // TurnEase 只由 AI 提供（难度 / 风格的转向倍率），玩家恒为 1
                float rate = tuning.TurnRate * control.TurnEase * _turnMul;
                // 大角度掉头给补偿：diff 越大补偿越多，最多 ReverseBoost(1.35) 倍
                float reverse = 1f + (Mathf.Abs(diff) / Mathf.PI) * (GameConfig.Turn.ReverseBoost - 1f);
                float maxTurn = rate * reverse * dt;
                float turned = MathUtil.Clamp(diff, -maxTurn, maxTurn);
                _heading = MathUtil.NormAngle(_heading + turned);
                // 本帧实际转角：蛇身视觉摆动的唯一驱动量（没转就是 0，直行只留呼吸感）
                _turnAmount = Mathf.Abs(turned);
            }

            if (_body.Count == 0) return;

            // ---- 5. 前进 ----
            Vector2 head = _body[0];
            head.x += Mathf.Cos(_heading) * _speed * dt;
            head.y += Mathf.Sin(_heading) * _speed * dt;
            _body[0] = head;

            // ---- 6. 身体跟随链：每节被前一节拖着走，只在被拉长时拉回 ----
            // 不主动压缩、不做弹簧：头一动，后面几节的间距才超长，于是只拉不推，形成自然拖拽。
            float segDist = GameConfig.Snake.SegDist;
            for (int i = 1; i < _body.Count; i++)
            {
                Vector2 prev = _body[i - 1];
                Vector2 cur = _body[i];
                float dx = cur.x - prev.x;
                float dy = cur.y - prev.y;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d < 1e-6f)
                {
                    // 与原型一致：两节完全重合时按 +x 处理，避免除零把节点甩到 NaN
                    dx = 1f;
                    dy = 0f;
                    d = 1f;
                }
                if (d > segDist)
                {
                    float k = segDist / d;
                    _body[i] = new Vector2(prev.x + dx * k, prev.y + dy * k);
                }
            }

            // ---- 7. 摆动相位（转角越大推进越快）+ 亮度脉冲衰减 ----
            _wavePhase += (2.0f + Mathf.Min(3f, _turnAmount * 12f)) * dt;
            DecayPulse(dt);

            // ---- 8. 峰值长度：兜底刷新，死亡清空身体也不回退 ----
            if (_body.Count > _peakLength) _peakLength = _body.Count;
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

        /// <summary>亮度脉冲：整体指数衰减，再从头部向尾部逐节传递（原型同款 4.5 / 0.92 系数）。</summary>
        private void DecayPulse(float dt)
        {
            int n = _pulse.Count;
            if (n == 0) return;
            float k = Mathf.Exp(-4.5f * dt);
            for (int i = 0; i < n; i++) _pulse[i] *= k;
            for (int i = n - 1; i > 0; i--)
            {
                if (_pulse[i - 1] > _pulse[i]) _pulse[i] = _pulse[i - 1] * 0.92f;
            }
        }

        // ------------------------------------------------------------------
        // 本类额外公开：表现层脉冲与尸体散落采样
        // ------------------------------------------------------------------

        /// <summary>写头部亮度脉冲（吃到食物 1.3、吞并 1.5，与原型同值）；越界 / 已死亡时静默忽略。</summary>
        public void SetHeadPulse(float value)
        {
            if (_pulse.Count == 0) return;
            _pulse[0] = value;
        }

        /// <summary>读第 index 节的亮度脉冲，表现层画高光用。</summary>
        public float GetPulse(int index)
        {
            int n = _pulse.Count;
            if (n == 0 || index < 0 || index >= n) return 0f;
            return _pulse[index];
        }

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
