using System;
using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;
using YoudooGame.Core;
using YoudooGame.Skeleton;

namespace PoseSnake.Input
{
    /// <summary>
    /// 官方 SDK 骨骼句柄的共享租约：多个槽位共用一个 SkeletonHandle，引用计数归零才释放。
    /// 玩法职责：保证「双人 = 两个输入源」时不会各自打开一条骨骼解码链路（省电、也避免两槽位看到不同帧）。
    /// </summary>
    internal static class SkeletonFeed
    {
        private static SkeletonHandle _handle;
        private static bool _hasHandle;
        private static int _refCount;
        private static string _lastError = "";

        /// <summary>最近一次 SDK 调用失败的原因（空串 = 正常），供诊断与回落说明引用。</summary>
        public static string LastError
        {
            get { return _lastError; }
        }

        /// <summary>
        /// Provider 是否已经注册（粘性）。false = SDK 侧根本没有骨骼数据源（Editor 没开 Bridge / 真机 Adapter 未启动），
        /// 这是「硬不可用」；true 但没帧只是「这帧没人/还没来数据」，不能据此回落键盘。
        /// </summary>
        public static bool ProviderPresent { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            // 域重载 / 重新进入 Play 时必须丢掉旧句柄，否则会一直拿到已释放的 slot
            if (_hasHandle)
            {
                try { _handle.Release(); }
                catch (Exception e) { _lastError = e.Message; }
            }
            _hasHandle = false;
            _refCount = 0;
            ProviderPresent = false;
            _lastError = "";
        }

        /// <summary>占用一次租约（首次占用时才真的向 SDK 申请句柄）。</summary>
        public static void Acquire()
        {
            _refCount++;
            if (_refCount == 1)
            {
                ProviderPresent = false;
                EnsureHandle();
            }
        }

        /// <summary>归还租约（归零时释放句柄，SDK 侧随即停止骨骼解码）。</summary>
        public static void Release()
        {
            if (_refCount <= 0) return;
            _refCount--;
            if (_refCount == 0)
            {
                ReleaseHandle();
                ProviderPresent = false;
            }
        }

        /// <summary>
        /// 会话边界强制归零（回标题 / 取消启动 / 新建槽位时由 BootFlow 调）。
        /// 为什么需要：引用计数是**进程级静态**状态，任何一条异常路径漏掉一次 Release，下一次会话
        /// 就会带着「refs&gt;0 + 句柄其实已失效」的组合进启动流程 —— ① 可能靠粘性的 ProviderPresent
        /// 假通过，而 ⑥ 永远等不到新帧。这里不管前面怎么漂，一律把租约、句柄、Provider 标记清零，
        /// 下一帧采样会重新申请（<see cref="SdkPoseSource.SampleCore"/> 的 !_holdsLease 分支）。
        /// 只在没有存活槽位时调用（BootFlow.DisposeSlots 已经先把槽位全部 Dispose）。
        /// </summary>
        public static void ForceReset()
        {
            _refCount = 0;
            ReleaseHandle();
            ProviderPresent = false;
            _lastError = "";
        }

        /// <summary>一行诊断读数（⑥ 日志 / 卡住排查用）：引用计数、句柄是否有效、Provider 是否在、最近错误。</summary>
        public static string Describe()
        {
            string handle = !_hasHandle ? "none" : (_handle.IsValid ? "valid" : "stale");
            return "refs=" + _refCount + " handle=" + handle
                + " provider=" + (ProviderPresent ? "yes" : "no")
                + (string.IsNullOrEmpty(_lastError) ? string.Empty : " err=" + _lastError);
        }

        private static void EnsureHandle()
        {
            if (_hasHandle)
            {
                if (_handle.IsValid) return;
                _hasHandle = false;
            }

            try
            {
                _handle = Skeleton.RequestHandle();
                _hasHandle = true;
                _lastError = "";
            }
            catch (Exception e)
            {
                _hasHandle = false;
                _lastError = e.GetType().Name + ": " + e.Message;
            }
        }

        private static void ReleaseHandle()
        {
            if (!_hasHandle) return;
            try
            {
                _handle.Release();
            }
            catch (Exception e)
            {
                _lastError = e.GetType().Name + ": " + e.Message;
            }
            _hasHandle = false;
        }

        /// <summary>
        /// 取最新的一帧原始骨架。返回 false 时 reason 是写进 PoseDebug.Reason 的稳定字符串。
        /// 注意：这里不复制帧、不做坐标换算，只做失败分类（NotInitialized = 没有 Provider）。
        /// </summary>
        private static bool _shareSample;
        private static bool _sampled;
        private static RawSkeletonFrame _sampleFrame;
        private static string _sampleReason;
        private static bool _sampleOk;

        // Both ready seats must observe the same snapshot even if SDK publishes between slot samples.
        internal static void BeginSharedSample() { _shareSample = true; _sampled = false; }
        internal static void EndSharedSample() { _shareSample = false; _sampleFrame = null; }

        public static bool TryGetFrame(out RawSkeletonFrame frame, out string reason)
        {
            if (!_shareSample) return ReadFrame(out frame, out reason);
            if (!_sampled)
            {
                _sampleOk = ReadFrame(out _sampleFrame, out _sampleReason);
                _sampled = true;
            }
            frame = _sampleFrame;
            reason = _sampleReason;
            return _sampleOk;
        }

        private static bool ReadFrame(out RawSkeletonFrame frame, out string reason)
        {
            frame = null;

            EnsureHandle();
            if (!_hasHandle)
            {
                reason = PoseSourceBase.ReasonSdkNoHandle;
                return false;
            }

            Result<RawSkeletonFrame> result;
            try
            {
                result = _handle.GetRawOriginalData();
            }
            catch (Exception e)
            {
                _lastError = e.GetType().Name + ": " + e.Message;
                reason = PoseSourceBase.ReasonSdkNoFrame;
                return false;
            }

            if (!result.Success)
            {
                _lastError = string.IsNullOrEmpty(result.Message) ? result.Error.ToString() : result.Message;
                if (result.Error == ErrorCode.NotInitialized)
                {
                    // 没有任何 ISkeletonProvider：SDK 骨架链路根本没起来
                    reason = PoseSourceBase.ReasonSdkUnavailable;
                    return false;
                }

                // Provider 在，只是这一帧还没有数据（真机刚连上 / 没人进入画面）
                ProviderPresent = true;
                reason = PoseSourceBase.ReasonSdkNoFrame;
                return false;
            }

            ProviderPresent = true;
            frame = result.Value;
            if (frame == null)
            {
                reason = PoseSourceBase.ReasonSdkNoFrame;
                return false;
            }

            reason = "";
            return true;
        }
    }

    /// <summary>
    /// 官方 SDK（com.youdoogame.framework）骨骼输入源：一个实例 = 一个玩家槽位。
    /// 玩法职责：把 SDK 的归一化骨架换算成 pose.js 那套「镜像后像素坐标」，
    /// **按准备阶段锁定的 track id 取人**（<see cref="PoseBinder"/>：多人时按完整度 + 画面中心选一个人并锁住，
    /// 局内只有丢骨骼才重绑；以前是按镜像后双肩中点分左右半屏，玩家一走就换人），
    /// 再交给 PoseSourceBase 做方向 / 速度 / 举手判定；拿不到帧时按 pose.js 的丢失保持规则处理。
    ///
    /// 坐标系结论（详细证据见 docs/POSE_INTEGRATION.md）：
    /// · RawSkeletonJointSample.Position = 源画面「左上角归一化坐标」：x∈[0,1] 向右、y∈[0,1] 向下、原点左上，
    ///   与相机分辨率无关；z 是相对深度（本模块不使用）。依据：core 模型注释 + 桥接层 IsFiniteNormalizedPoint 的
    ///   [0,1] 校验 + SyntheticSkeletonProvider 注释。
    /// · 是否已镜像由 FrameProvenance.MirrorState 描述；内置 YouDoo Provider 默认认为「坐标已是镜像口径」
    ///   （YouDooSkeletonProvider: batch.MirrorState != NotMirrored，Unknown 也按已镜像）。pose.js 的口径同样是
    ///   「镜像后」（它自己做 1-x），所以这里默认不翻；只有明确 NotMirrored 时才补一次 x → 1-x。
    /// · y 不翻转：SDK 的 y 向下，pose.js 的 py = y*H 也向下，模拟坐标同样 y 向下（TECH_DESIGN 3.2），角度可直接用。
    /// · 像素：px = 镜像后 x × W、py = y × H。W/H 优先取 FrameProvenance.SourceWidth/Height，其次取
    ///   GameConfig.Pose.CamWidth/CamHeight（960×720）；两者都不可用时按 4:3 处理。真机运行时链路的
    ///   SourceWidth/Height 恒为 0（只有 Editor Bridge 会填），所以实际默认就是 960×720；若设备画面不是 4:3，
    ///   用 SetFrameSizeOverride 填真实宽高，否则斜向角度会有偏差。
    /// </summary>
    public sealed class SdkPoseSource : PoseSourceBase, IDisposable
    {
        /// <summary>未知人体 id（SDK 没给 / 本帧没分到人）。</summary>
        public const int NoPersonId = -1;

        /// <summary>支持的玩家槽位数上限（GDD 双人分屏 = 2）。</summary>
        public const int MaxPlayers = 2;

        /// <summary>一帧里最多参与选人的候选数（SDK 真机见过 persons=2；留 8 个余量，数组一次分配复用）。</summary>
        public const int MaxCandidates = 8;

        /// <summary>Provider 报 IsDetected 却没给置信度时采用的可见性（0 会被当成「看不见」而整帧作废）。</summary>
        public const float UnknownConfidence = 0.5f;

        private static bool _layoutChecked;

        private readonly int _slotIndex;
        private readonly int _slotCount;
        private readonly PoseBinder _binder;
        private readonly PoseCandidate[] _candidates = new PoseCandidate[MaxCandidates];
        private PoseBindSnapshot _bind;
        private PoseMirrorMode _mirrorMode = PoseMirrorMode.FollowMetadata;
        private int _frameWidthOverride;
        private int _frameHeightOverride;
        private bool _disposed;
        private bool _holdsLease;
        internal ReadySkeletonSample ReadySample { get; set; }

        internal void InvalidatePreparedSeat()
        {
            ResetRaiseTimer();
            _binder.Release(_slotIndex);
            _bind = _binder.Snapshot(_slotIndex);
            BindSnapshot = _bind;
        }

        /// <summary>
        /// 构造一个槽位的 SDK 输入源。slotIndex = 槽位下标（0 / 1，只用于绑定表与跨槽位去重）；
        /// binder 由 BootFlow 按「游戏人数」建一份、两个槽位共用（这样天然保证两个槽位不会绑到同一个 id）；
        /// 传 null 时本实例自建一份单人绑定表（旧 PoseSourceRouter 路径，没有跨槽位去重）。
        /// </summary>
        public SdkPoseSource(int slotIndex = 0, int slotCount = 1, PoseBinder binder = null)
        {
            VerifyJointLayout();

            if (slotCount < 1) slotCount = 1;
            if (slotCount > MaxPlayers) slotCount = MaxPlayers;
            if (slotIndex < 0) slotIndex = 0;
            if (slotIndex >= slotCount) slotIndex = slotCount - 1;

            _slotIndex = slotIndex;
            _slotCount = slotCount;
            _binder = binder != null ? binder : new PoseBinder(slotCount, PoseBindTuning.ProductDefault());
            _bind = _binder.Snapshot(_slotIndex);
            SkeletonFeed.Acquire();
            _holdsLease = true;
        }

        /// <summary>本实例负责的槽位下标（0 = 主视角槽位，1 = 第二槽位；只影响绑定表里的位置，不再按半屏分人）。</summary>
        public int SlotIndex
        {
            get { return _slotIndex; }
        }

        /// <summary>构造时声明的人数（决定绑定表的槽位数；1P 也走同一套绑定，谁在中央 / 谁最完整就锁谁）。</summary>
        public int SlotCount
        {
            get { return _slotCount; }
        }

        /// <summary>最近一帧的绑定快照（未绑定 / 确认中 / 已绑定 + 本帧采用的人是谁）。</summary>
        public PoseBindSnapshot Bind
        {
            get { return _bind; }
        }

        /// <summary>输入来源种类，恒为 Sdk。</summary>
        public override PoseSourceKind Kind
        {
            get { return PoseSourceKind.Sdk; }
        }

        /// <summary>来源字符串名，恒为 "sdk"。</summary>
        public override string SourceName
        {
            get { return "sdk"; }
        }

        /// <summary>SDK 侧是否已有骨骼 Provider（false = 硬不可用，路由器据此回落键盘）。</summary>
        public bool ProviderPresent
        {
            get { return SkeletonFeed.ProviderPresent; }
        }

        /// <summary>最近一次 SDK 调用失败的原因（空串 = 正常）。</summary>
        public string TransportError
        {
            get { return SkeletonFeed.LastError; }
        }

        /// <summary>镜像策略（默认跟随 SDK 元数据；现场发现左右反向时切 ForceMirror / ForceKeep）。</summary>
        public PoseMirrorMode MirrorStrategy
        {
            get { return _mirrorMode; }
            set { _mirrorMode = value; }
        }

        /// <summary>是否已释放（释放后再采样会稳定返回「丢失」而不会碰已释放的句柄）。</summary>
        public bool Disposed
        {
            get { return _disposed; }
        }

        /// <summary>
        /// 覆盖像素换算用的帧宽高。真机画面不是 4:3 时必须填真实值，否则手腕角度会被拉伸
        /// （角度是 atan2(dy×H, dx×W)，宽高比错了斜向方向就偏）。传 0 恢复自动。
        /// </summary>
        public void SetFrameSizeOverride(int width, int height)
        {
            _frameWidthOverride = width > 0 ? width : 0;
            _frameHeightOverride = height > 0 ? height : 0;
        }

        /// <summary>采样一帧：取帧 → 按绑定的 track id 选人 → 换算坐标 → 交给基类做 pose.js 映射。</summary>
        protected override PoseSignal SampleCore(float realDt)
        {
            PersonFrame.Available = false;
            PersonFrame.Reason = "";
            PersonFrame.PersonId = NoPersonId;
            PersonFrame.PersonCount = 0;
            PersonFrame.RightHandTracked = false;
            PersonFrame.RightHandFist = false;

            if (_disposed)
            {
                return MarkLost(ReasonSdkNoHandle, realDt);
            }

            if (!_holdsLease)
            {
                // Reset() 会把句柄还回去（换人 / 重开一局时不再占着解码链路），下一帧按需重新申请
                SkeletonFeed.Acquire();
                _holdsLease = true;
            }

            RawSkeletonFrame frame;
            string reason = ReasonSdkNoFrame;
            bool readySeats = _slotCount == 2 && _binder.ReadySeatMode;
            bool strictReady = ReadySample != null;
            bool haveFrame;
            if (strictReady)
            {
                frame = ReadySample.Frame;
                haveFrame = frame != null;
                realDt = ReadySample.ContinuousSec;
            }
            else haveFrame = SkeletonFeed.TryGetFrame(out frame, out reason);
            if (!haveFrame)
            {
                // 整条骨骼链路这一帧没有数据：绑定保持不变，也不累积"丢骨骼"计时
                // （链路断了是 sdk-no-frame / sdk-unavailable，和"人走出画面"是两件事，不能拿它去解绑）。
                if (readySeats || strictReady)
                {
                    _binder.Update(_slotIndex, false, null, 0, 0f, false);
                    ResetRaiseTimer();
                }
                _bind = _binder.Snapshot(_slotIndex);
                BindSnapshot = _bind;
                return MarkLost(reason, realDt);
            }

            // ---- 帧元数据（每收到一帧就记，哪怕 0 人）：诊断 [JointDump] / [Diag] 的唯一来源 ----
            // 真机运行时链路从不调 SetSourceMetadata（只有 Editor bridge 会），所以这三个值
            // 在 APK 上实际恒为 Unknown / -1 —— 这里只是把「SDK 到底报了什么」如实带出来。
            FrameProvenance provenance = frame.Provenance;
            PersonFrame.OrientationDegrees = provenance.OrientationDegrees;
            PersonFrame.HasOrientation = provenance.HasOrientation;
            PersonFrame.MirrorStateRaw = (int)provenance.MirrorState;

            IReadOnlyList<RawTrackedSkeleton> skeletons = frame.Skeletons;
            int count = skeletons != null ? skeletons.Count : 0;
            PersonFrame.PersonCount = count;

            bool mirrored = ResolveMirrored(frame);
            PersonFrame.Mirrored = mirrored;

            int frameWidth;
            int frameHeight;
            ResolveFrameSize(frame, out frameWidth, out frameHeight);
            PersonFrame.FrameWidth = frameWidth;
            PersonFrame.FrameHeight = frameHeight;

            // ---- 选人：按绑定表取（只有丢骨骼才会换人；见 PoseBinder 的规则表）----
            // 举手闸门：候选稳定后还要等**这个槽位的举手进度条满**（RaiseHoldDone，Pose.RaiseHoldSec = 1.5s）
            // 才真正写绑定。读的是上一帧的举手结果 —— 举手比例要用选中的骨架才算得出来，选人发生在此之前，
            // 所以绑定比进度条满晚一帧（16ms）。
            int candidateCount = BuildCandidates(skeletons, count, mirrored, readySeats || strictReady, strictReady);
            int previousId = _bind.CurrentId;
            int index = _binder.Update(_slotIndex, true, _candidates, candidateCount, realDt * 1000f,
                RaiseHoldDone, !strictReady || ReadySample.NewFrame);
            _bind = _binder.Snapshot(_slotIndex);
            BindSnapshot = _bind;

            if ((readySeats || strictReady) && (index < 0 || previousId != _bind.CurrentId))
            {
                ResetRaiseTimer();
                if (strictReady) realDt = 0f; // First valid sample is the onset, not a full interval.
            }
            if (index < 0)
            {
                // 一个人都没有 → 沿用 no-pose（体感日志的丢失原因统计按它分类）；
                // 有人在但没绑上 / 绑的人暂时不在 → 用绑定侧的专用原因，方便真机日志一眼区分。
                if (count <= 0) return MarkLost(ReasonNoPose, realDt);
                return MarkLost(BindLossReason(_bind.Reason), realDt);
            }

            RawTrackedSkeleton skeleton = skeletons[_candidates[index].SourceIndex];
            if (skeleton == null)
            {
                return MarkLost(ReasonSdkNoFrame, realDt);
            }

            PersonFrame.PersonId = skeleton.PersonId;
            PersonFrame.Available = true;
            FillJoints(skeleton, mirrored, frameWidth, frameHeight, strictReady);
            FillRightHand(skeleton, mirrored);
            PoseSignal signal;
            try { signal = StepPose(realDt, strictReady); }
            catch
            {
                if (strictReady) InvalidatePreparedSeat();
                throw;
            }
            if (strictReady && !signal.Seen)
            {
                ResetRaiseTimer();
                signal.RaiseTimerSec = 0f;
            }
            return signal;
        }

        /// <summary>绑定状态机的结论 → 写进 PoseDebug.Reason 的稳定字符串。</summary>
        private static string BindLossReason(string bindReason)
        {
            if (bindReason == PoseBindSnapshot.ReasonGrace) return ReasonBindLost;
            if (bindReason == PoseBindSnapshot.ReasonLost) return ReasonBindLost;
            if (bindReason == PoseBindSnapshot.ReasonClaimed) return ReasonBindClaimed;
            return ReasonNoCandidate;
        }

        /// <summary>释放句柄租约（引用计数归零时 SDK 停止骨骼解码）。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            PersonFrame.Available = false;
            ReleaseLease();
        }

        /// <summary>
        /// 清空逐帧状态（换人 / 重开一局）。按任务要求同时**归还骨骼句柄**：
        /// 引用计数归零才真的释放，双人模式下另一个槽位还占着就不会断流；下一帧采样会自动重新申请。
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            PersonFrame.Reason = "";
            ReleaseLease();
        }

        private void ReleaseLease()
        {
            if (!_holdsLease) return;
            _holdsLease = false;
            SkeletonFeed.Release();
        }

        // ------------------------------------------------------------------
        // 内部：镜像 / 帧尺寸 / 分屏选人 / 坐标换算
        // ------------------------------------------------------------------

        private bool ResolveMirrored(RawSkeletonFrame frame)
        {
            // Unknown 按已镜像处理：与内置 YouDoo Provider 的默认约定一致（见类注释）
            bool alreadyMirrored = frame.Provenance.MirrorState != TrackingMirrorState.NotMirrored;
            if (_mirrorMode == PoseMirrorMode.ForceMirror) alreadyMirrored = false;
            else if (_mirrorMode == PoseMirrorMode.ForceKeep) alreadyMirrored = true;
            return alreadyMirrored;
        }

        private void ResolveFrameSize(RawSkeletonFrame frame, out int width, out int height)
        {
            if (_frameWidthOverride > 0 && _frameHeightOverride > 0)
            {
                width = _frameWidthOverride;
                height = _frameHeightOverride;
                return;
            }

            FrameProvenance provenance = frame.Provenance;
            if (provenance.SourceWidth > 0 && provenance.SourceHeight > 0)
            {
                width = provenance.SourceWidth;
                height = provenance.SourceHeight;
                return;
            }

            // 真机运行时链路不填 SourceWidth/Height，退回原型相机的 960×720（4:3）
            width = GameConfig.Pose.CamWidth;
            height = GameConfig.Pose.CamHeight;
        }

        /// <summary>
        /// 把这一帧的骨架列表整理成「选人素材」（归一化 + 镜像后坐标），供 <see cref="PoseBinder"/> 打分。
        /// 不分配对象：目标缓冲 _candidates 在构造时分配一次，逐帧覆写。
        /// 双肩没检出的直接跳过（连左右肩都没有的人，连"完整度"都谈不上，不该参与选人）。
        /// </summary>
        private int BuildCandidates(IReadOnlyList<RawTrackedSkeleton> skeletons, int count, bool mirrored, bool readySeats, bool strictReady)
        {
            int n = count;
            if (n > _candidates.Length) n = _candidates.Length;

            int used = 0;
            for (int i = 0; i < n; i++)
            {
                RawTrackedSkeleton skeleton = skeletons[i];
                PoseCandidate candidate;
                if (!TryBuildCandidate(skeleton, i, mirrored, strictReady, out candidate)) continue;
                // A malformed callback can list one ID multiple times, even in opposite halves.
                // Do not pick one of the ambiguous skeletons by callback order.
                if (readySeats && HasDuplicateId(skeletons, count, i, candidate.PersonId)) continue;
                _candidates[used] = candidate;
                used++;
            }
            return used;
        }

        private static bool HasDuplicateId(IReadOnlyList<RawTrackedSkeleton> skeletons, int count, int index, int id)
        {
            for (int i = 0; i < count; i++)
                if (i != index && skeletons[i] != null && skeletons[i].PersonId == id) return true;
            return false;
        }

        /// <summary>单个候选人的素材：双肩中点 / 跨度 / 髋可见 / 置信度。双肩任一侧没检出就返回 false。</summary>
        private static bool TryBuildCandidate(
            RawTrackedSkeleton skeleton, int sourceIndex, bool mirrored, bool strictReady, out PoseCandidate candidate)
        {
            candidate = default(PoseCandidate);
            if (skeleton == null) return false;

            IReadOnlyList<RawSkeletonJointSample> joints = skeleton.Joints;
            if (joints == null || joints.Count <= RightHip) return false;

            RawSkeletonJointSample leftShoulder = joints[LeftShoulder];
            RawSkeletonJointSample rightShoulder = joints[RightShoulder];
            if (!leftShoulder.IsDetected || !rightShoulder.IsDetected) return false;
            if (strictReady && (!ValidReadyJoint(leftShoulder) || !ValidReadyJoint(rightShoulder))) return false;

            float leftX = leftShoulder.Position.x;
            float rightX = rightShoulder.Position.x;
            float leftY = leftShoulder.Position.y;
            float rightY = rightShoulder.Position.y;
            if (!mirrored)
            {
                leftX = 1f - leftX;
                rightX = 1f - rightX;
            }

            candidate.PersonId = skeleton.PersonId;
            candidate.SourceIndex = sourceIndex;
            candidate.MidX = (leftX + rightX) * 0.5f;
            candidate.MidY = (leftY + rightY) * 0.5f;
            candidate.SpanN = Mathf.Abs(rightX - leftX);
            candidate.Confidence = Mathf.Min(ToVisibility(leftShoulder), ToVisibility(rightShoulder));

            RawSkeletonJointSample leftHip = joints[LeftHip];
            RawSkeletonJointSample rightHip = joints[RightHip];
            candidate.HipsVisible = leftHip.IsDetected
                && rightHip.IsDetected
                && Mathf.Min(ToVisibility(leftHip), ToVisibility(rightHip)) >= GameConfig.Pose.HipVisibility;
            return true;
        }

        private void FillJoints(RawTrackedSkeleton skeleton, bool mirrored, int frameWidth, int frameHeight, bool strictReady)
        {
            Vector2[] destination = PersonFrame.Joints;
            float[] visibility = PersonFrame.Visibility;
            Vector2[] raw = PersonFrame.RawJoints;
            bool[] detected = PersonFrame.Detected;
            IReadOnlyList<RawSkeletonJointSample> source = skeleton.Joints;
            int sourceCount = source != null ? source.Count : 0;

            for (int i = 0; i < PosePersonFrame.JointCount; i++)
            {
                if (i >= sourceCount)
                {
                    destination[i] = Vector2.zero;
                    visibility[i] = 0f;
                    if (detected != null) detected[i] = false;
                    // NaN = 这一帧没有这个关节（诊断日志里显示 "-"），不要拿 0 冒充坐标
                    if (raw != null) raw[i] = new Vector2(float.NaN, float.NaN);
                    continue;
                }

                RawSkeletonJointSample sample = source[i];
                float rawX = sample.Position.x;
                float rawY = sample.Position.y;
                // 诊断用的原值：翻转之前存一份，日志据此判断 SDK 的镜像口径
                if (raw != null) raw[i] = new Vector2(rawX, rawY);
                if (detected != null) detected[i] = sample.IsDetected;

                float nx = rawX;
                if (!mirrored) nx = 1f - nx;

                destination[i] = new Vector2(nx * frameWidth, rawY * frameHeight);
                visibility[i] = strictReady && !ValidReadyJoint(sample) ? 0f : ToVisibility(sample);
            }
        }

        private static bool ValidReadyJoint(RawSkeletonJointSample sample)
        {
            return sample.IsDetected && sample.Confidence > 0f && sample.Confidence <= 1f
                && sample.Position.x >= 0f && sample.Position.x <= 1f
                && sample.Position.y >= 0f && sample.Position.y <= 1f;
        }

        private static float ToVisibility(RawSkeletonJointSample sample)
        {
            if (!sample.IsDetected) return 0f;
            float confidence = sample.Confidence;
            if (float.IsNaN(confidence) || confidence <= 0f) return UnknownConfidence;
            return Mathf.Clamp01(confidence);
        }

        /// <summary>
        /// 把 SDK 的右手 21 点（RawTrackedHand）换算成**归一化镜像坐标**，供选角屏的「手腕点位 + 握拳」用。
        /// 口径与 <see cref="FillJoints"/> 完全一致（同一套 mirrored 开关、y 不翻），只是不乘像素尺寸：
        /// 选角屏做的是 [0,1] → 4×3 的格子映射，越像素反而多一次除法。
        /// 没检出的点写 NaN（不是 0）：FistRatio 会整体返回 NaN，调用方按「无数据」处理，不会把 0 当握拳。
        /// </summary>
        private void FillRightHand(RawTrackedSkeleton skeleton, bool mirrored)
        {
            PersonFrame.RightHandTracked = false;
            PersonFrame.RightHandFist = false;

            RawTrackedHand hand = skeleton.RightHand;
            if (hand == null) return;
            IReadOnlyList<RawHandJointSample> joints = hand.Joints;
            if (joints == null || joints.Count < PosePersonFrame.HandJointCount) return;

            Vector2[] destination = PersonFrame.RightHand;
            if (destination == null) return;

            bool any = false;
            for (int i = 0; i < PosePersonFrame.HandJointCount; i++)
            {
                RawHandJointSample sample = joints[i];
                if (!sample.IsDetected)
                {
                    destination[i] = new Vector2(float.NaN, float.NaN);
                    continue;
                }

                float nx = sample.Position.x;
                if (!mirrored) nx = 1f - nx;
                destination[i] = new Vector2(nx, sample.Position.y);
                any = true;
            }

            PersonFrame.RightHandTracked = any;
            PersonFrame.RightHandFist = any && hand.Type == HandStateType.Fist;
        }

        /// <summary>
        /// 校验「PoseSourceBase 的关节下标」与 SDK 的 SkeletonJoint 稳定布局一致。
        /// 不一致时必须立刻炸掉（路由器会接住并回落键盘），否则会把左右手 / 髋部悄悄接反。
        /// </summary>
        private static void VerifyJointLayout()
        {
            if (_layoutChecked) return;

            bool ok = (int)SkeletonJoint.Count == PosePersonFrame.JointCount
                && (int)SkeletonJoint.LeftShoulder == LeftShoulder
                && (int)SkeletonJoint.RightShoulder == RightShoulder
                && (int)SkeletonJoint.LeftElbow == LeftElbow
                && (int)SkeletonJoint.RightElbow == RightElbow
                && (int)SkeletonJoint.LeftWrist == LeftWrist
                && (int)SkeletonJoint.RightWrist == RightWrist
                && (int)SkeletonJoint.LeftHip == LeftHip
                && (int)SkeletonJoint.RightHip == RightHip;

            if (!ok)
            {
                throw new InvalidOperationException(
                    "YoudooGame SkeletonJoint 布局与 PoseSnake.Input.PoseSourceBase 的下标常量不一致，" +
                    "SDK 体感输入已禁用，请先核对 SkeletonTracking.cs 的枚举顺序。");
            }

            // 校验通过才落标记：布局不一致时每次构造都会重新报错，不会被一次失败永久吞掉
            _layoutChecked = true;
        }
    }
}
