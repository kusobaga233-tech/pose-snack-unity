using UnityEngine;
using PoseSnake.Config;

namespace PoseSnake.Core
{
    /// <summary>
    /// 一帧体感输入采样结果（对应 pose.js 里每个识别槽位的 signal）。
    /// 玩法职责：把"看不看得见人 / 是不是沿用旧方向 / 举没举手 / 手腕角度 / 手腕远近"打包成蛇唯一的方向与油门来源。
    /// </summary>
    public struct PoseSignal
    {
        /// <summary>本帧是否真的检测到人体（false 时 AngleRad / SpeedScale 不可信）。</summary>
        public bool Seen;

        /// <summary>本帧丢了姿态，但在 Pose.LostTimeoutMs 以内，沿用上一次有效方向。</summary>
        public bool Hold;

        /// <summary>手腕是否高于圆心（举手判定用，连续保持 Pose.RaiseHoldSec 秒算准备完成）。</summary>
        public bool Raised;

        /// <summary>目标朝向（弧度）。屏幕坐标系、y 轴向下，0 = 向右、正角 = 顺时针（见 TECH_DESIGN 第 3 节）。</summary>
        public float AngleRad;

        /// <summary>手腕距离映射出的速度倍率（已低通 + 变化率限制，钳在 Pose.Speed 的限值内）。</summary>
        public float SpeedScale;

        /// <summary>
        /// 本帧的归一化伸展距离（手腕到圆心 ÷ 躯干长度；默认满速距离 = 0.75）。
        /// 玩法职责：给大魔王计分的「伸手保持高速」维度提供**与滑杆无关**的原始姿态量
        /// （<see cref="DemonScore.HighSpeedDistN"/> 就是拿它判档）；姿态丢失 / 键盘与脚本源为 0。
        /// 方向与速度**都不读它**，加这一项不改变任何现有手感。
        /// </summary>
        public float DistN;

        /// <summary>当前已连续举手的秒数（超过 Pose.RaiseHoldSec 即开局 / 再来一局）。</summary>
        public float RaiseTimerSec;
    }

    /// <summary>
    /// 体感输入源：每帧产出一份 PoseSignal，是玩家方向与油门的唯一入口。
    /// 玩法职责：封装"摄像头 + 姿态模型 / 键盘兜底"的差异，让规则层不关心数据从哪来。
    /// </summary>
    public interface IPoseSource
    {
        /// <summary>采样一帧。必须用 realDt（真实时间）推进内部计时：切标签页、顿帧都不能拉长举手计时。</summary>
        PoseSignal Sample(float realDt);

        /// <summary>清空所有内部状态（连续识别帧数、举手计时、速度平滑、圆心学习），换人 / 重开一局时调用。</summary>
        void Reset();
    }

    /// <summary>
    /// 交给蛇实体的控制量：玩家来自 PoseSignal，AI 来自 Brain。
    /// 玩法职责：把"想往哪走 + 想多快 + 转向倍率 + 航线摆动"这四件独立的事合成一个可传值的小结构。
    /// </summary>
    public struct ControlInput
    {
        /// <summary>目标朝向（弧度，y 轴向下）。蛇头以受限角速度追它，不会瞬移转向。</summary>
        public float AngleRad;

        /// <summary>速度倍率（只有玩家提供；AI 恒为 1）。</summary>
        public float SpeedScale;

        /// <summary>转向倍率（只有 AI 提供，等价旧版的伸展倍率；玩家恒为 1）。</summary>
        public float TurnEase;

        /// <summary>航线摆动（只有 AI 提供，玩家恒为 0 —— 玩家的位移方向只能由手腕角度决定）。</summary>
        public float Wobble;

        /// <summary>
        /// 本帧的归一化伸展距离（仅体感来源有值；AI / 键盘 / 脚本源的 <see cref="FromAi"/> / <see cref="None"/> 恒为 0）。
        /// 玩法职责：Snake 每帧拿它判「伸手保持高速」的累计时长（大魔王计分，<see cref="DemonScore"/>）；
        /// 它与 <see cref="SpeedScale"/> 是两个量：速度倍率被玩家滑杆夹过，distN 是原始姿态距离。
        /// </summary>
        public float DistN;

        /// <summary>
        /// 本帧是否有有效控制量。false 时蛇保持当前朝向与上一帧速度直行（等价原型里的 control = null），
        /// 实现 ISnake.Update 时必须先判这个标志。
        /// </summary>
        public bool HasValue;

        /// <summary>没有控制量（姿态丢失且已超过 Hold 时限）。</summary>
        public static ControlInput None
        {
            get { return default(ControlInput); }
        }

        /// <summary>由体感信号构造控制量：TurnEase = 1、Wobble = 0，HasValue = Seen || Hold。</summary>
        public static ControlInput FromPose(PoseSignal signal)
        {
            ControlInput c = default(ControlInput);
            c.AngleRad = signal.AngleRad;
            c.SpeedScale = signal.SpeedScale;
            c.TurnEase = 1f;
            c.Wobble = 0f;
            // distN 只透传、不参与方向 / 速度：大魔王计分要靠它判「伸手保持高速」。
            // 姿态丢失那一帧信号里的 DistN 已经是 0（PoseSourceBase.MarkLost），所以这里不需要再判 Seen。
            c.DistN = signal.DistN;
            c.HasValue = signal.Seen || signal.Hold;
            return c;
        }

        /// <summary>由 AI 决策构造控制量：SpeedScale = 1（AI 不吃体感倍率）。</summary>
        public static ControlInput FromAi(float angleRad, float turnEase, float wobble)
        {
            ControlInput c = default(ControlInput);
            c.AngleRad = angleRad;
            c.SpeedScale = 1f;
            c.TurnEase = turnEase;
            c.Wobble = wobble;
            c.HasValue = true;
            return c;
        }
    }

    /// <summary>
    /// 道具类型。玩法职责：加速 = 速度 ×1.65 持续 5 秒且不叠加（只刷新时长）；磁铁 = 吸 300 像素内食物持续 10 秒。
    /// </summary>
    public enum PowerupType
    {
        /// <summary>加速（倍率见 GameConfig.Powerups.Boost）。</summary>
        Boost = 0,

        /// <summary>磁铁（吸附半径 / 速度见 GameConfig.Powerups.Magnet）。</summary>
        Magnet = 1,
        Shield = 2,
        LightBody = 3,
        SharpTurn = 4,
        Gluttony = 5,
        PoisonSpike = 6,
        Repulsion = 7
    }

    /// <summary>
    /// 一条蛇的规则侧契约（玩家与 AI 共用同一实现）。
    /// 玩法职责：拥有身体链、朝向、速度曲线、增益与死亡/复活计时；规则层只通过本接口操作蛇，不碰具体类型。
    /// 坐标一律是模拟坐标（y 轴向下，1 单位 = 1 像素），转换只在表现层发生。
    /// </summary>
    public interface ISnake
    {
        /// <summary>世界内唯一 id（0..7）。id 的奇偶性还被 AI 用来决定围堵时往哪侧偏。</summary>
        int Id { get; }

        /// <summary>是否真人玩家。</summary>
        bool IsPlayer { get; }

        /// <summary>真人序号：0 = 玩家 1、1 = 玩家 2，AI 恒为 -1（双人分屏的配色 / 相机 / HUD 全按它分）。</summary>
        int PlayerIndex { get; }

        /// <summary>
        /// 本局分到的角色皮肤 id（= `Assets/Resources/Baked/skins.json` 里的 `id`）；**null = 不用皮肤，走现有程序化头**。
        /// 纯表现字段：不参与任何判定，复活 / 重生时保留（由世界层在开局统一分配，见 GameWorld.AssignSkins）。
        /// </summary>
        string SkinId { get; }

        /// <summary>当前节数（含头）。死亡期间为 0（身体已清空）。</summary>
        int Length { get; }

        /// <summary>是否存活（false 时处于复活倒计时，长度记 0）。</summary>
        bool Alive { get; }

        /// <summary>是否处于复活 / 开局的静止保护期：原地不动、只接收方向输入、不吃食物不拾道具。</summary>
        bool Frozen { get; }

        /// <summary>是否免疫致死判定。静止保护期内必然为 true（静止即无敌）。</summary>
        bool Immune { get; }

        /// <summary>蛇头位置（模拟坐标）。</summary>
        Vector2 Head { get; }

        /// <summary>当前朝向（弧度，-PI~PI）。头撞头裁决要用它算"朝对方冲"的程度。</summary>
        float Heading { get; }

        /// <summary>当前身体半径 = GameConfig.SnakeRadius(Length)，视觉与判定共用。</summary>
        float Radius { get; }

        /// <summary>本帧实际转过的角度（弧度，取绝对值）。只用于驱动蛇身视觉摆动，不参与任何规则。</summary>
        float TurnAmount { get; }

        /// <summary>本局到过的最大节数（只增不减；死亡清空身体也不影响它）。</summary>
        int PeakLength { get; }

        /// <summary>本局击杀次数（结算与同长度裁决用）。</summary>
        int Kills { get; set; }

        /// <summary>本局死亡次数（同长度裁决用）。</summary>
        int Deaths { get; set; }

        /// <summary>本局吃到的食物数量（内部统计，不进 HUD）。</summary>
        int FoodEaten { get; set; }

        /// <summary>取第 index 节的位置：0 = 头。index 必须落在 [0, Length) 内。</summary>
        Vector2 GetSegment(int index);

        /// <summary>头部是否撞墙（判定内缩 GameConfig.Snake.WallPad）。</summary>
        bool HitWall();

        /// <summary>把头部夹回世界边界内（死亡瞬间收束用）。</summary>
        void ClampToWorld();

        /// <summary>长 n 节（普通食物 1 节、金果 3 节、吞并 N 节）。同时刷新 PeakLength。</summary>
        void Grow(int n);

        /// <summary>小数成长：攒够整节才真正追加身体节点（AI 领跑压制用，避免"吃了却没长"的断裂感）。</summary>
        void GrowFractional(float amount);

        /// <summary>在指定位置重生：清空身体、按 heading 反推一条直线身体、清空增益、Alive = true。</summary>
        void Reset(float x, float y, float heading, int segments);

        /// <summary>死亡瞬间调用：置 Alive = false、清空身体、启动复活倒计时（秒）。调用方负责先读 Length、散落食物、结算击杀收益。</summary>
        void Kill(float respawnDelaySec);

        /// <summary>复活倒计时剩余秒数（0 = 不在倒计时）。</summary>
        float RespawnLeftSec { get; }

        /// <summary>静止保护期剩余秒数（0 = 不在保护期）。</summary>
        float FreezeLeftSec { get; }

        /// <summary>无敌剩余秒数（0 = 无无敌）。</summary>
        float ImmuneLeftSec { get; }

        /// <summary>挂上静止保护期（复活 / 开局）。时长由 TuningRules.FreezeSeconds 给出，玩家与 AI 共用。</summary>
        void SetFreeze(float seconds);

        /// <summary>挂上无敌（开局 1.4 秒 / 吞并后 500ms / AI 重生 900ms）。</summary>
        void SetImmune(float seconds);

        /// <summary>
        /// 用真实时间推进所有计时（静止保护 / 无敌 / 复活 / 道具增益），每帧调一次，先于 Update。
        /// 为什么单独一个方法：暂停时世界层不调它，这些"承诺时长"就自然冻结，与 2 分钟倒计时同口径。
        /// </summary>
        void TickRealTime(float realDt);

        /// <summary>
        /// 用物理 dt 推进一帧（转向限速、前进、身体跟随链、摆动相位）。
        /// control.HasValue = false 时保持当前朝向与上一帧速度直行；Frozen 期间只对齐朝向不位移。
        /// </summary>
        void Update(float dt, ControlInput control, Tuning tuning);

        /// <summary>某类增益是否生效。</summary>
        bool HasBuff(PowerupType type);

        /// <summary>某类增益剩余秒数（0 = 没生效）。</summary>
        float BuffLeft(PowerupType type);

        /// <summary>拾取道具：同类不叠乘倍率，只把时长刷新到满（剩余 3 秒时再吃加速 → 回到 5 秒）。</summary>
        void ApplyBuff(PowerupType type, float seconds);

        /// <summary>清空全部增益（死亡 / 重开 / 复活不带上一局的增益）。</summary>
        void ClearBuffs();
    }

    /// <summary>
    /// 屏幕反馈能级（对应 fx.js 的 impact(level) 表）。
    /// 玩法职责：把"吃普通食物 / 吃金果 / 吃掉别人 / 自己死亡"四档手感分开，且只有玩家自己的事才允许触发。
    /// </summary>
    public enum FxLevel
    {
        /// <summary>吃普通食物：震屏 5 / 闪白 0.09 / 推镜 +1.0% / 无顿帧。</summary>
        Food = 0,

        /// <summary>吃金果：震屏 11 / 闪白 0.22 / 推镜 +2.6% / 顿帧 0.05 秒。</summary>
        BigFood = 1,

        /// <summary>自己吃掉别人：震屏 30 / 闪白 0.48 / 推镜 +7.0% / 顿帧 0.14 秒。</summary>
        Kill = 2,

        /// <summary>自己死亡：震屏 34 / 闪白 0.55 / 推镜 +8.0% / 顿帧 0.16 秒。</summary>
        Death = 3
    }
}
