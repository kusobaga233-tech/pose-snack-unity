using System;
using PoseSnake.Config;
using PoseSnake.Core;
using UnityEngine;

namespace PoseSnake.Input
{
    /// <summary>
    /// 本帧某个人的上半身骨架输入（镜像后像素坐标 + 0~1 可见性），由具体输入源填好交给基类。
    /// 玩法职责：把「SDK 骨骼 / 未来别家骨架」统一成 pose.js 里那一组 landmark（px/py/v），
    /// 让映射算法只认这一种数据形状，换数据源时公式一行都不用改。
    /// </summary>
    public struct PosePersonFrame
    {
        /// <summary>关节数（= SkeletonJoint.Count，顺序与 SkeletonJoint 完全一致）。</summary>
        public const int JointCount = 18;

        /// <summary>本帧是否拿到了可用骨架（false 时 Joints / Visibility 内容无意义）。</summary>
        public bool Available;

        /// <summary>不可用原因（写进 PoseDebug.Reason 的同一套字符串）。</summary>
        public string Reason;

        /// <summary>人体 id（SDK PersonId；未知 -1）。</summary>
        public int PersonId;

        /// <summary>本帧骨架帧里的总人数。</summary>
        public int PersonCount;

        /// <summary>坐标是否已是镜像口径（false = 输入源自己做过 x → 1-x）。</summary>
        public bool Mirrored;

        /// <summary>相机帧宽（像素），TorsoPx / 角度都按它换算。</summary>
        public int FrameWidth;

        /// <summary>相机帧高（像素）。</summary>
        public int FrameHeight;

        /// <summary>
        /// 本帧 FrameProvenance.OrientationDegrees 的原值（-1 = 未知，与 SDK 的
        /// FrameProvenance.UnknownOrientationDegrees 同值）。只给诊断读，判定不读。
        /// </summary>
        public int OrientationDegrees;

        /// <summary>本帧 FrameProvenance.HasOrientation（false = SDK 链路没填朝向）。</summary>
        public bool HasOrientation;

        /// <summary>本帧 FrameProvenance.MirrorState 的原始枚举值（0=Unknown / 1=NotMirrored / 2=Mirrored）。</summary>
        public int MirrorStateRaw;

        /// <summary>18 个关节的镜像后像素坐标（x 向右、y 向下）。</summary>
        public Vector2[] Joints;

        /// <summary>18 个关节的可见性 0~1（&lt; Pose.MinVisibility 视为不可用）。</summary>
        public float[] Visibility;

        /// <summary>手部关键点数（= YoudooGame.Core.HandJoint.Count，21 点：0 腕 / 5..17 掌指 / 8..20 指尖）。</summary>
        public const int HandJointCount = 21;

        /// <summary>
        /// 右手 21 个手部关键点的**归一化镜像坐标**（x/y ∈ [0,1]，原点左上；与 Joints 同一套镜像口径）。
        /// 只给选角屏的「手腕点位 + 握拳判据」用；没有手部模型时 <see cref="RightHandTracked"/> = false，内容无意义。
        /// </summary>
        public Vector2[] RightHand;

        /// <summary>本帧是否有右手 21 点数据（SDK 的 TrackedHand 至少有一个点 IsTracked）。</summary>
        public bool RightHandTracked;

        /// <summary>SDK 报的右手静态手态（HandStateType.Fist = true；Unknown / Open = false）。</summary>
        public bool RightHandFist;

        /// <summary>
        /// 18 个关节的**未镜像**原始归一化坐标（x/y ∈ [0,1]，原点左上）。
        /// 只给诊断日志判「SDK 到底有没有镜像 / y 是不是向下」用，任何判定都不读它。
        /// </summary>
        public Vector2[] RawJoints;

        /// <summary>
        /// 18 个关节的 IsDetected 原值（SDK 是否返回过该点，不看置信度阈值）。
        /// 只给 [JointDump] 判「髋点是没检出还是检出但坐标是 (0,0)」用，判定不读它。
        /// </summary>
        public bool[] Detected;

        /// <summary>分配一份可复用的帧缓冲（每个输入源一份，逐帧覆写，不产生 GC）。</summary>
        public static PosePersonFrame Create()
        {
            PosePersonFrame f = new PosePersonFrame();
            f.Joints = new Vector2[JointCount];
            f.Visibility = new float[JointCount];
            f.RawJoints = new Vector2[JointCount];
            f.Detected = new bool[JointCount];
            f.RightHand = new Vector2[HandJointCount];
            f.RightHandTracked = false;
            f.RightHandFist = false;
            f.Reason = "";
            f.PersonId = -1;
            f.PersonCount = 0;
            f.FrameWidth = 0;
            f.FrameHeight = 0;
            f.OrientationDegrees = -1;
            f.HasOrientation = false;
            f.MirrorStateRaw = 0;
            f.Available = false;
            f.Mirrored = false;
            return f;
        }
    }

    /// <summary>
    /// 体感输入源的公共底座：持有「一个玩家」的全部逐帧状态（方向 / 速度平滑 / 举手计时 / 圆心学习），
    /// 并把 pose.js 的 _processPose 与 _markLostSlot 逐条搬过来。
    /// 玩法职责：所有判定只在这里发生一次，键盘 / 脚本 / SDK 三种来源共用同一套信号与诊断出口；
    /// 双人模式 = 两个实例，状态天然互不影响（对应 pose.js 的 slots）。
    /// </summary>
    public abstract class PoseSourceBase : IPoseSource
    {
        // ---- 关节下标（与 SkeletonJoint 的稳定布局一一对应，SdkPoseSource 里有静态校验）----
        /// <summary>左肩下标（SkeletonJoint.LeftShoulder = 5）。</summary>
        public const int LeftShoulder = 5;
        /// <summary>右肩下标（SkeletonJoint.RightShoulder = 6）。</summary>
        public const int RightShoulder = 6;
        /// <summary>左肘下标（SkeletonJoint.LeftElbow = 7）。</summary>
        public const int LeftElbow = 7;
        /// <summary>右肘下标（SkeletonJoint.RightElbow = 8）。</summary>
        public const int RightElbow = 8;
        /// <summary>左腕下标（SkeletonJoint.LeftWrist = 9）。</summary>
        public const int LeftWrist = 9;
        /// <summary>右腕下标（SkeletonJoint.RightWrist = 10）。</summary>
        public const int RightWrist = 10;
        /// <summary>左髋下标（SkeletonJoint.LeftHip = 11）。</summary>
        public const int LeftHip = 11;
        /// <summary>右髋下标（SkeletonJoint.RightHip = 12）。</summary>
        public const int RightHip = 12;

        // ---- 丢失原因（写进 PoseDebug.Reason，字符串必须稳定，体感日志按它统计）----
        /// <summary>模型 / SDK 本帧没检出人。</summary>
        public const string ReasonNoPose = "no-pose";
        /// <summary>双肩可见性不足（整帧不可用）。</summary>
        public const string ReasonLowShoulder = "low-shoulder";
        /// <summary>控制手的肩 / 肘 / 腕可见性不足（保持上一帧方向）。</summary>
        public const string ReasonLowArm = "low-arm";
        /// <summary>双人模式下这个半屏没分到人（按半屏分人的旧逻辑；现在选人走绑定表，已不再产生，保留给旧日志兼容）。</summary>
        public const string ReasonOnePerson = "one-person";
        /// <summary>已绑定的人这一帧不在骨架帧里，但还在丢骨骼宽限期内（方向沿用上一帧）。</summary>
        public const string ReasonBindLost = "bind-lost";
        /// <summary>画面里有人，但没有一个人过"可信"阈值（只露半身 / 贴边 / 肩塌成一点），绑不上。</summary>
        public const string ReasonNoCandidate = "no-candidate";
        /// <summary>画面里唯一可信的人已经被另一个槽位绑走（2P 只有一个人时的第二槽位）。</summary>
        public const string ReasonBindClaimed = "bind-claimed";
        /// <summary>推理 / 映射过程抛异常，本帧按丢失处理（不打断游戏）。</summary>
        public const string ReasonInferError = "infer-error";
        /// <summary>SDK 句柄有效但这个 Unity 帧没有收到新的骨骼帧。</summary>
        public const string ReasonSdkNoFrame = "sdk-no-frame";
        /// <summary>SDK 还没注册骨骼 Provider（Editor 无 Bridge / 真机 Adapter 未启动）。</summary>
        public const string ReasonSdkUnavailable = "sdk-unavailable";
        /// <summary>连骨骼句柄都拿不到（SDK 模块异常）。</summary>
        public const string ReasonSdkNoHandle = "sdk-no-handle";
        /// <summary>项目切到「只用新输入系统」，UnityEngine.Input 读不到键。</summary>
        public const string ReasonKeyboardUnavailable = "keyboard-unavailable";

        private PoseSignal _signal;
        private float _clock;
        private bool _hasSeen;
        private float _lastSeenAt;
        private float _seenDuration;
        private float _speedTarget = 1f;
        private float _smSpeed = 1f;
        private bool _hasSpeedAt;
        private float _lastSpeedAt;
        private bool _hasLastAngle;
        private float _lastAngle;
        private float _raiseTimer;
        private bool _raised;
        /// <summary>正在累积举手进度的人（SDK track id；-1 = 还没记）。换人时进度必须归零，见 StepPose。</summary>
        private int _raisePersonId = -1;
        // 控制手固定后不再需要"是否已知归属"的状态位
        private bool _armOnRight;
        private bool _pickedArmIsRight = true;
        private string _armLabel = "auto/right";
        private PoseMath.CenterShiftState _centerShift;
        private string _lastFault = "";

        /// <summary>子类逐帧填写的骨架输入（每个实例一份，数组复用）。</summary>
        protected PosePersonFrame PersonFrame;

        /// <summary>
        /// 子类逐帧填写的绑定快照（SDK 源每帧更新；键盘 / 脚本源保持"未绑定"）。
        /// 由基类在 Sample() 末尾统一搬进 <see cref="DebugState"/>，子类不用各写一遍。
        /// </summary>
        protected PoseBindSnapshot BindSnapshot;

        /// <summary>
        /// 子类可写的诊断快照。约定：StepPose / MarkLost / EmitControl 会从 PoseDebug.Empty() 出发重填，
        /// 子类只补自己知道的那几个字段，避免残留上一帧的几何。
        /// </summary>
        protected PoseDebug DebugState;

        protected PoseSourceBase()
        {
            PersonFrame = PosePersonFrame.Create();
            DebugState = PoseDebug.Empty();
            BindSnapshot = PoseBindSnapshot.Empty(-1);
        }

        /// <summary>输入来源种类（sdk / keyboard / scripted）。</summary>
        public abstract PoseSourceKind Kind { get; }

        /// <summary>输入来源的稳定字符串名（写进 PoseDebug.Source，HUD 与日志都读它）。</summary>
        public virtual string SourceName
        {
            get { return "none"; }
        }

        /// <summary>最近一帧的输出信号（等同于最近一次 Sample 的返回值）。</summary>
        public PoseSignal Signal
        {
            get { return _signal; }
        }

        /// <summary>最近一帧的诊断快照（HUD 与体感日志读它，不参与任何判定）。</summary>
        public PoseDebug Debug
        {
            get { return DebugState; }
        }

        /// <summary>
        /// 最近一帧的原始骨架输入（数组是引用，内容随帧覆写）。
        /// 只给 Boot 的一次性 [JointDump] 读，判定仍走 StepPose。
        /// </summary>
        public PosePersonFrame Frame
        {
            get { return PersonFrame; }
        }

        /// <summary>内部真实时钟（秒，由 Sample 的 realDt 累加；Reset 归零）。</summary>
        public float Clock
        {
            get { return _clock; }
        }

        /// <summary>最近一帧手腕是否高于圆心（举手判定结果，与 PoseSignal.Raised 同源）。</summary>
        public bool Raised
        {
            get { return _raised; }
        }

        /// <summary>
        /// 最近一次采样结束时，举手是否已经保持满 <see cref="GameConfig.Pose"/> 的 RaiseHoldSec
        /// （= 准备卡进度条 100% = 绑定闸门打开）。绑定状态机读的是**上一帧**的这个值：
        /// 举手比例要用这个人的骨架才算得出来，而选人发生在此之前，所以绑定比进度条满晚一帧（16ms）。
        /// </summary>
        public bool RaiseHoldDone
        {
            get { return PoseRaiseHold.Done(_raiseTimer, GameConfig.Pose.RaiseHoldSec); }
        }

#if UNITY_EDITOR
        /// <summary>
        /// 编辑器专用「假装举手」开关（标记文件 <c>Temp/dev-raise.on</c>）：存在时举手判定强制为 true。
        /// 为什么需要：编辑器里的合成 SDK Provider 永远不举手，而「举手 1.5s → 进度条满 → 绑定」这条流程
        /// 必须有 Play 里的画面 / 日志证据；打包后整段不参与编译，产品行为不受影响
        /// （与 DevKeyboard 是同一个套路）。
        /// 文件内容可以写一个数字 = **进准备阶段后延迟这么多秒才开始"举手"**（0 = 立刻举）：
        /// 只有玩家晚抬手，才会走到「自动放行抢在进度条前面」那条路径上，用来复现 / 回归
        /// 「进度条没走满就进游戏」（见 BootFlow.TickReady 的 [ReadyGate] 日志）。
        /// </summary>
        private const string DevRaiseFile = "Temp/dev-raise.on";
        private static bool _devRaiseProbed;
        private static bool _devRaiseOn;
        private static float _devRaiseDelaySec;

        private static bool DevRaiseOn
        {
            get
            {
                ProbeDevRaise();
                return _devRaiseOn;
            }
        }

        /// <summary>延迟多少秒才开始假装举手（0 = 立刻；读不到 / 不是数字也按 0）。</summary>
        private static float DevRaiseDelaySec
        {
            get
            {
                ProbeDevRaise();
                return _devRaiseDelaySec;
            }
        }

        /// <summary>标记文件只读一次（Play 前建 / 删；Play 中改不会生效，避免半路改行为让证据失真）。</summary>
        private static void ProbeDevRaise()
        {
            if (_devRaiseProbed) return;
            _devRaiseProbed = true;
            try
            {
                if (!System.IO.File.Exists(DevRaiseFile)) return;
                _devRaiseOn = true;
                string text = System.IO.File.ReadAllText(DevRaiseFile);
                float delay;
                if (float.TryParse(text.Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out delay)
                    && delay > 0f && !float.IsNaN(delay) && !float.IsInfinity(delay))
                {
                    _devRaiseDelaySec = delay;
                }
                // 注意：本类有同名的实例属性 Debug（PoseDebug），静态上下文里必须写全 UnityEngine.Debug
                UnityEngine.Debug.Log("[DevRaise] 编辑器举手模拟：检测到 " + DevRaiseFile
                    + "，举手判定强制为 true" + (_devRaiseDelaySec > 0f
                        ? "（进准备阶段后延迟 " + _devRaiseDelaySec.ToString("0.##",
                            System.Globalization.CultureInfo.InvariantCulture) + "s 才开始举）"
                        : "（立刻举）") + "，只用于自测 / 截图，打包后不存在");
            }
            catch (Exception)
            {
                _devRaiseOn = false;
                _devRaiseDelaySec = 0f;
            }
        }
#endif

        /// <summary>最近一次采样里被吞掉的异常描述（空串 = 没出过错），排查用。</summary>
        public string LastFaultMessage
        {
            get { return _lastFault; }
        }

        /// <summary>
        /// 采样一帧（IPoseSource 的唯一入口）。realDt 必须是真实帧间隔：
        /// 举手计时、丢失保持、速度平滑全部按它推进，切标签页 / 顿帧都不能被拉长。
        /// </summary>
        public PoseSignal Sample(float realDt)
        {
            if (float.IsNaN(realDt) || float.IsInfinity(realDt) || realDt < 0f) realDt = 0f;
            _clock += realDt;

            try
            {
                _signal = SampleCore(realDt);
                _lastFault = "";
            }
            catch (Exception e)
            {
                // 推理异常不打断游戏（GDD 3.12）：本帧按丢失处理，方向在 Hold 期内沿用
                _lastFault = e.GetType().Name + ": " + e.Message;
                MarkLost(ReasonInferError + ":" + e.GetType().Name, realDt);
            }

            DebugState.Frame = Time.frameCount;
            DebugState.SourceKind = Kind;
            DebugState.Source = SourceName;
            DebugState.Keyboard = Kind == PoseSourceKind.Keyboard;
            DebugState.Seen = _signal.Seen;
            DebugState.Hold = _signal.Hold;
            DebugState.Raised = _signal.Raised;
            DebugState.RaiseTimerSec = _signal.RaiseTimerSec;
            DebugState.RaiseConfirmed = PoseRaiseHold.Done(_signal.RaiseTimerSec, GameConfig.Pose.RaiseHoldSec);
            DebugState.SeenDurationSec = _seenDuration;
            DebugState.PersonId = PersonFrame.PersonId;
            DebugState.PersonCount = PersonFrame.PersonCount;
            DebugState.FrameMirrored = PersonFrame.Mirrored;
            // 右手手腕 / 握拳（选角屏读）：只在「本帧有 21 点手部数据」时透出。
            // 数组是 PersonFrame 复用的同一份引用（逐帧覆写，不分配）；丢帧时置空，UI 自然让光标停住。
            DebugState.RightHand = PersonFrame.RightHandTracked ? PersonFrame.RightHand : null;
            DebugState.RightHandTracked = PersonFrame.RightHandTracked;
            DebugState.RightHandFist = PersonFrame.RightHandTracked && PersonFrame.RightHandFist;

            // ---- 绑定快照（准备阶段锁定的 track id / 本帧采用的人 / 是否刚换过人）----
            // 放在最后统一覆盖：StepPose / MarkLost 都会从 PoseDebug.Empty() 重填 DebugState，
            // 子类若在那里写绑定字段会被覆盖掉，所以只让基类在这里写一次。
            DebugState.BindId = BindSnapshot.BoundId;
            DebugState.BindState = (int)BindSnapshot.State;
            DebugState.BindSwitches = BindSnapshot.Switches;
            DebugState.BindMissMs = BindSnapshot.MissMs;
            DebugState.BindReason = BindSnapshot.Reason == null ? "" : BindSnapshot.Reason;
            return _signal;
        }

        /// <summary>子类的采样实现：填 PersonFrame 后调 StepPose，或直接调 MarkLost / EmitControl。</summary>
        protected abstract PoseSignal SampleCore(float realDt);

        /// <summary>
        /// pose.js `_processPose` 的逐条移植：可见性分级 → 脖子/腰基准 → 圆心（含横向自动偏移）
        /// → 手腕角度（唯一方向输入量）→ 距离映射速度（低通 + 变化率限制）→ 举手计时。
        /// 前置条件：PersonFrame 已填好本帧这个人的镜像后像素坐标与可见性。
        /// </summary>
        protected PoseSignal StepPose(float realDt, bool strictReady = false)
        {
            PoseSettings settings = PoseSettingsStore.Current;

            Vector2[] joints = PersonFrame.Joints;
            float[] vis = PersonFrame.Visibility;

            // ---- 选控制手臂（镜像后双肩 x 定左右，带 20px 迟滞）----
            int shoulderIndex;
            int elbowIndex;
            int wristIndex;
            PickArm(settings, out shoulderIndex, out elbowIndex, out wristIndex);

            Vector2 leftShoulder = joints[LeftShoulder];
            Vector2 rightShoulder = joints[RightShoulder];
            Vector2 leftHip = joints[LeftHip];
            Vector2 rightHip = joints[RightHip];
            Vector2 wrist = joints[wristIndex];
            Vector2 elbow = joints[elbowIndex];

            // ---- 可见性分级（肩必须有；髋缺失就降级；肘/腕太差保持旧方向）----
            float shoulderVis = Mathf.Min(vis[LeftShoulder], vis[RightShoulder]);
            float hipVis = Mathf.Min(vis[LeftHip], vis[RightHip]);
            float armVis = Mathf.Min(vis[shoulderIndex], Mathf.Min(vis[elbowIndex], vis[wristIndex]));

            if (shoulderVis < GameConfig.Pose.MinVisibility)
            {
                return MarkLost(ReasonLowShoulder, realDt);
            }

            // 骨架退化保护：人贴到画面边缘（或侧身）时，SDK 会把左右肩塌成同一个点
            // （真机实测 rawLShX=0.168 / rawRShX=0.182，只差 0.014 ≈13px），此时圆心与角度全是噪声，
            // 直接拿来驱动蛇就会表现成"蛇朝一个方向死冲、挥手没反应"。
            // 判据是归一化跨度（相对画面宽度）；太小就当作这一帧没有姿态：保持上一次朝向，等玩家站好。
            float shoulderSpanN = Mathf.Abs(rightShoulder.x - leftShoulder.x);
            if (shoulderSpanN < GameConfig.Pose.MinShoulderSpan)
            {
                return MarkLost(ReasonLowShoulder, realDt);
            }

            if (armVis < GameConfig.Pose.MinVisibility)
            {
                return MarkLost(ReasonLowArm, realDt);
            }

            bool useHips = hipVis >= GameConfig.Pose.HipVisibility;

            // ---- 圆心与归一化尺度：脖子(0) → 腰(1) 按 centerT 插值 ----
            PoseMath.BodyFrame body = PoseMath.ComputeBodyFrame(
                leftShoulder, rightShoulder, leftHip, rightHip, useHips, settings.CenterT);

            // ---- 圆心横向：右手左右伸展极限的中点（低通 learn，极值逐帧回缩）----
            float wristRelXN = (wrist.x - body.CenterBase.x) / body.TorsoPx;
            float preDistN = PoseMath.DistanceNorm(wrist, body.CenterBase, body.TorsoPx);
            float shiftAutoN;
            if (settings.CenterXAuto)
            {
                if (PoseMath.DeadzonePass(preDistN, GameConfig.Pose.Deadzone))
                {
                    // 只在死区外采样：手停在身前晃动不会把左右跨度学窄
                    shiftAutoN = _centerShift.Step(
                        wristRelXN,
                        GameConfig.Pose.CenterX.Decay,
                        GameConfig.Pose.CenterX.MinSamples,
                        GameConfig.Pose.CenterX.MinSpan,
                        GameConfig.Pose.CenterX.MaxShift,
                        GameConfig.Pose.CenterX.Learn);
                }
                else
                {
                    shiftAutoN = _centerShift.Shift;
                }
            }
            else
            {
                _centerShift.Shift = 0f;
                shiftAutoN = 0f;
            }

            float shiftTotalN = shiftAutoN + settings.CenterXManual;
            Vector2 center = PoseMath.ApplyCenterShift(body, shiftTotalN);

            // ---- 方向：手腕相对圆心（唯一输入量，手肘 / 身体倾斜都不参与）----
            float dx = wrist.x - center.x;
            float dy = wrist.y - center.y;
            float distN = PoseMath.DistanceNorm(wrist, center, body.TorsoPx);
            bool deadzonePass = PoseMath.DeadzonePass(distN, GameConfig.Pose.Deadzone);
            if (deadzonePass)
            {
                _lastAngle = PoseMath.ScreenAngle(dx, dy);
                _hasLastAngle = true;
            }
            float angle = _hasLastAngle ? _lastAngle : 0f;

            // ---- 距离 → 速度倍率（死区内保持上一帧目标）----
            if (deadzonePass)
            {
                _speedTarget = PoseMath.SpeedTargetFromDist(
                    distN, settings.SpeedNear, settings.SpeedFar, settings.SpeedMin, settings.SpeedMax);
            }

            // 防抖 1：与帧率无关的一阶低通；首帧 dt = 0 → alpha = 1（与原型一致）
            float dtSec = 0f;
            if (_hasSpeedAt)
            {
                dtSec = Mathf.Clamp(_clock - _lastSpeedAt, 0f, 0.1f);
            }
            _lastSpeedAt = _clock;
            _hasSpeedAt = true;
            _smSpeed = PoseMath.SmoothSpeed(
                _smSpeed, _speedTarget, dtSec, settings.SpeedSmooth, settings.SpeedSlew,
                settings.SpeedMin, settings.SpeedMax);

            // ---- 举手判定：手腕高于圆心超过 RaiseToStart 个躯干长度 ----
            float raiseRatio = PoseMath.RaiseRatio(center.y, wrist.y, body.TorsoPx);
            bool raised = raiseRatio > GameConfig.Pose.RaiseToStart;
#if UNITY_EDITOR
            // 编辑器截图 / 自测专用（Temp/dev-raise.on）：合成 Provider 不会举手，强制成"举着"，
            // 让真实的 1.5s 进度条与绑定闸门能走完一遍。文件内容写数字 = 延迟这么多秒才开始举（复现"晚抬手"）。
            // 打包后这段不存在。
            if (!strictReady && DevRaiseOn && _clock >= DevRaiseDelaySec) raised = true;
#endif

            // 换人（track id 变了）= 上一位玩家攒的举手进度不算数：进度条从 0 重新走。
            // 只认 SDK 给的 PersonId，键盘 / 脚本源恒为 -1，不参与这条。
            if (PersonFrame.PersonId >= 0 && PersonFrame.PersonId != _raisePersonId)
            {
                _raisePersonId = PersonFrame.PersonId;
                _raiseTimer = 0f;
            }

            // 正式准备须连续举手；局内/结算保留原回退手感。
            if (strictReady && !raised) ResetRaiseTimer();
            else _raiseTimer = PoseRaiseHold.Step(
                _raiseTimer, raised, strictReady && !_raised ? 0f : realDt, GameConfig.Pose.RaiseHoldSec, GameConfig.Pose.RaiseFalloff);
            _raised = raised;

            // ---- 组装输出 ----
            _signal.Seen = true;
            _signal.Hold = false;
            _signal.Raised = raised;
            _signal.AngleRad = angle;
            _signal.SpeedScale = _smSpeed;
            _signal.RaiseTimerSec = _raiseTimer;
            // 大魔王计分读数：暴露**原始**归一化伸展距离（0.75 = 默认满速距离）。
            // 方向 / 速度都不读它；用 DistN 而不是 SpeedScale，是因为后者被玩家的速度滑杆夹过。
            _signal.DistN = distN;

            _lastSeenAt = _clock;
            _hasSeen = true;
            _seenDuration += realDt;

            DebugState = PoseDebug.Empty();
            DebugState.HasPose = true;
            DebugState.DeadzonePass = deadzonePass;
            DebugState.UseHips = useHips;
            DebugState.Hand = _armLabel;
            DebugState.Reason = "";
            DebugState.VisLeftShoulder = vis[LeftShoulder];
            DebugState.VisRightShoulder = vis[RightShoulder];
            DebugState.VisLeftHip = vis[LeftHip];
            DebugState.VisRightHip = vis[RightHip];
            DebugState.VisElbow = vis[elbowIndex];
            DebugState.VisWrist = vis[wristIndex];
            DebugState.TorsoPx = body.TorsoPx;
            DebugState.DistN = distN;
            DebugState.AngleDeg = angle * Mathf.Rad2Deg;
            DebugState.RaiseRatio = raiseRatio;
            DebugState.SpeedScale = _smSpeed;
            DebugState.SpeedTarget = _speedTarget;
            DebugState.CenterT = settings.CenterT;
            DebugState.CenterX = shiftTotalN;
            DebugState.CenterXAuto = shiftAutoN;
            DebugState.CenterXManual = settings.CenterXManual;
            DebugState.CenterXRangeMin = _centerShift.Samples > 0 ? _centerShift.Min : float.NaN;
            DebugState.CenterXRangeMax = _centerShift.Samples > 0 ? _centerShift.Max : float.NaN;
            DebugState.Center = center;
            DebugState.Neck = body.Neck;
            DebugState.Waist = body.Waist;
            DebugState.Wrist = wrist;
            DebugState.Elbow = elbow;
            // 原始（未镜像）归一化坐标：只给诊断日志判「SDK 送来的到底是不是镜像口径」，
            // 方向 / 速度 / 举手判定一个都不读它。
            Vector2[] rawJoints = PersonFrame.RawJoints;
            if (rawJoints != null && rawJoints.Length > RightHip)
            {
                DebugState.RawLeftShoulderX = rawJoints[LeftShoulder].x;
                DebugState.RawRightShoulderX = rawJoints[RightShoulder].x;
                DebugState.RawWrist = rawJoints[wristIndex];
            }
            DebugState.ArmIsRight = _pickedArmIsRight;
            DebugState.FrameWidth = PersonFrame.FrameWidth;
            DebugState.FrameHeight = PersonFrame.FrameHeight;
            DebugState.Landmarks = joints;
            return _signal;
        }

        /// <summary>
        /// pose.js `_markLostSlot` 的移植：本帧这个人的姿态不可用。
        /// 1000ms 内保持旧方向与上一帧速度（Hold = true），超过就彻底松手（速度回到上一帧值但 ControlInput 没值）。
        /// </summary>
        protected PoseSignal MarkLost(string reason, float realDt)
        {
            PoseSettings settings = PoseSettingsStore.Current;

            bool hold = _hasLastAngle
                && _hasSeen
                && (_clock - _lastSeenAt) * 1000f < GameConfig.Pose.LostTimeoutMs;

            if (!hold)
            {
                // 人都不在画面里了，举手计时与连续识别时长必须归零
                _raiseTimer = 0f;
                _raisePersonId = -1;
                _seenDuration = 0f;
                _hasSeen = false;
            }

            _raised = false;
            _signal.Seen = false;
            _signal.Hold = hold;
            _signal.Raised = false;
            _signal.AngleRad = _hasLastAngle ? _lastAngle : 0f;
            _signal.SpeedScale = _smSpeed;
            _signal.RaiseTimerSec = _raiseTimer;
            // 这一帧没有可信姿态 → 伸展距离没有意义：写 0，让「伸手保持高速」的累计停住（不是沿用旧值）。
            _signal.DistN = 0f;

            DebugState = PoseDebug.Empty();
            DebugState.Hand = _armLabel;
            DebugState.SpeedScale = _smSpeed;
            DebugState.SpeedTarget = _speedTarget;
            DebugState.AngleDeg = _signal.AngleRad * Mathf.Rad2Deg;
            DebugState.CenterT = settings.CenterT;
            DebugState.CenterX = _centerShift.Shift + settings.CenterXManual;
            DebugState.CenterXAuto = _centerShift.Shift;
            DebugState.CenterXManual = settings.CenterXManual;
            DebugState.CenterXRangeMin = _centerShift.Samples > 0 ? _centerShift.Min : float.NaN;
            DebugState.CenterXRangeMax = _centerShift.Samples > 0 ? _centerShift.Max : float.NaN;
            DebugState.ArmIsRight = _pickedArmIsRight;
            DebugState.FrameWidth = PersonFrame.FrameWidth;
            DebugState.FrameHeight = PersonFrame.FrameHeight;
            DebugState.Reason = reason;
            return _signal;
        }

        /// <summary>
        /// 键盘 / 脚本这类「直接给控制量」的来源共用的输出口：只填方向、速度、举手与诊断，
        /// 不伪造圆心 / 骨架坐标（HasPose 恒为 false，HUD 据此不画骨架）。
        /// </summary>
        protected PoseSignal EmitControl(float angleRad, float speedScale, bool raised, float realDt)
        {
            // 与 StepPose 同一套举手计时口径：举着累加、松手按 RaiseFalloff 回退（键盘 / 脚本源也一致）。
            _raiseTimer = PoseRaiseHold.Step(
                _raiseTimer, raised, realDt, GameConfig.Pose.RaiseHoldSec, GameConfig.Pose.RaiseFalloff);
            _raised = raised;
            _lastSeenAt = _clock;
            _hasSeen = true;
            _seenDuration += realDt;

            _signal.Seen = true;
            _signal.Hold = false;
            _signal.Raised = raised;
            _signal.AngleRad = angleRad;
            _signal.SpeedScale = speedScale;
            _signal.RaiseTimerSec = _raiseTimer;
            // 键盘 / 脚本源没有姿态距离：恒 0 = 大魔王计分的「伸手保持高速」维度不计分（不伪造读数）。
            _signal.DistN = 0f;

            DebugState = PoseDebug.Empty();
            DebugState.HasPose = false;
            DebugState.AngleDeg = angleRad * Mathf.Rad2Deg;
            DebugState.SpeedScale = speedScale;
            DebugState.SpeedTarget = speedScale;
            return _signal;
        }

        /// <summary>
        /// 选控制手臂（pose.js pickArm）：镜像后 x 更大的那条肩所连手臂 = 玩家右手；
        /// 双肩 x 差在 ArmHysteresisPx（20px）以内时沿用上一次归属，肩部几乎重合也不会左右跳。
        /// </summary>
        private void PickArm(PoseSettings settings, out int shoulderIndex, out int elbowIndex, out int wristIndex)
        {
            // 产品口径：控制手**固定**，只有玩家在设置里改了才会变。
            // 不再按肩部 x 差或"谁伸得更远"做自动切换（真机上会导致挥右手时用了垂着的左手）。
            // 左 = 用 SDK 的 Left* 关节；右 / Auto（旧存档归一化后已不会出现）= 用 Right* 关节。
            _armOnRight = settings.Hand != PoseHandMode.Left;
            _armLabel = _armOnRight ? "right(fixed)" : "left(fixed)";

            bool useRightSet = _armOnRight;

            if (useRightSet)
            {
                shoulderIndex = RightShoulder;
                elbowIndex = RightElbow;
                wristIndex = RightWrist;
            }
            else
            {
                shoulderIndex = LeftShoulder;
                elbowIndex = LeftElbow;
                wristIndex = LeftWrist;
            }
            // 诊断：这一帧真正拿去算方向的是不是「SDK 的右手」。
            // 真机上如果看到 Seen=1 而这里恒为 false，就是镜像口径反了（自动选臂选到左手）。
            _pickedArmIsRight = wristIndex == RightWrist;
        }

        /// <summary>清空举手计时（对应 pose.js resetRaise：触发一次开局动作后防连触）。</summary>
        public void ResetRaiseTimer()
        {
            _raiseTimer = 0f;
            _raisePersonId = -1;
            _signal.RaiseTimerSec = 0f;
            DebugState.RaiseTimerSec = 0f;
            DebugState.RaiseConfirmed = false;
        }

        /// <summary>清空所有内部状态（方向 / 速度平滑 / 举手计时 / 圆心学习 / 连续识别时长）。</summary>
        public virtual void Reset()
        {
            _clock = 0f;
            _signal = default(PoseSignal);
            _signal.SpeedScale = 1f;

            _speedTarget = 1f;
            _smSpeed = 1f;
            _hasSpeedAt = false;
            _lastSpeedAt = 0f;

            _hasLastAngle = false;
            _lastAngle = 0f;

            _hasSeen = false;
            _lastSeenAt = 0f;
            _seenDuration = 0f;

            _raiseTimer = 0f;
            _raisePersonId = -1;
            _raised = false;

            _armOnRight = false;
            _armLabel = "auto/right";

            _centerShift.Reset();

            DebugState = PoseDebug.Empty();
            _lastFault = "";

            PersonFrame.Available = false;
            PersonFrame.Reason = "";
            PersonFrame.PersonId = -1;
            PersonFrame.PersonCount = 0;
            PersonFrame.Mirrored = false;
            PersonFrame.OrientationDegrees = -1;
            PersonFrame.HasOrientation = false;
            PersonFrame.MirrorStateRaw = 0;
            if (PersonFrame.Joints != null)
            {
                for (int i = 0; i < PersonFrame.Joints.Length; i++)
                {
                    PersonFrame.Joints[i] = Vector2.zero;
                }
            }
            if (PersonFrame.Visibility != null)
            {
                for (int i = 0; i < PersonFrame.Visibility.Length; i++)
                {
                    PersonFrame.Visibility[i] = 0f;
                }
            }
            if (PersonFrame.RawJoints != null)
            {
                for (int i = 0; i < PersonFrame.RawJoints.Length; i++)
                {
                    PersonFrame.RawJoints[i] = Vector2.zero;
                }
            }
            if (PersonFrame.Detected != null)
            {
                for (int i = 0; i < PersonFrame.Detected.Length; i++)
                {
                    PersonFrame.Detected[i] = false;
                }
            }
        }
    }
}
