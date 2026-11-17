using System;

namespace PoseSnake.Input
{
    /// <summary>
    /// 骨骼绑定状态机的三种状态（对应参照项目 AndroidParseData 的「锁定 → 确认 → 玩家」两段式）。
    /// 玩法职责：把「这一帧选谁」从**按左右半屏现挑**改成**先锁定一个人、局内不换人**。
    /// </summary>
    public enum PoseBindState
    {
        /// <summary>还没锁定任何人（画面里没有可信的人 / 候选都被别的槽位占了）。</summary>
        Unbound = 0,

        /// <summary>候选已胜出、正在累积确认帧：本帧已经用这个人的骨架出数据，但还没写进绑定。</summary>
        Locking = 1,

        /// <summary>已锁定：之后只要这个人还在画面里就一直用他，别人出现 / 玩家走动都不换。</summary>
        Bound = 2
    }

    /// <summary>
    /// 一帧里某个候选人的「选人素材」（归一化 + 镜像后坐标，x/y ∈ [0,1]，原点左上）。
    /// 只放选人需要的四项（跨度 / 髋 / 置信度 / 位置），关节仍由 SdkPoseSource 自己填 PosePersonFrame。
    /// </summary>
    public struct PoseCandidate
    {
        /// <summary>SDK 的人体 track id（RawTrackedSkeleton.PersonId）。</summary>
        public int PersonId;

        /// <summary>这一帧骨架列表里的下标（选人结果要按它回到 skeletons[...]）。</summary>
        public int SourceIndex;

        /// <summary>双肩中点 x（镜像后归一化）。</summary>
        public float MidX;

        /// <summary>双肩中点 y（归一化，0 = 画面顶）。</summary>
        public float MidY;

        /// <summary>双肩归一化跨度 |right.x - left.x|（镜像不改变跨度）。</summary>
        public float SpanN;

        /// <summary>双髋是否都够可见（false = 只露上半身，完整度扣分）。</summary>
        public bool HipsVisible;

        /// <summary>双肩可见性的较小值（0~1，SDK 没给 confidence 时按 0.5 计）。</summary>
        public float Confidence;
    }

    /// <summary>
    /// 绑定调参。**故意不引用 GameConfig**：本文件要能被离线断言（纯 C# 控制台）直接编译运行，
    /// 产品侧的常量仍由 GameConfig.Pose 提供，BootFlow 用 <see cref="Create"/> 装进来。
    /// </summary>
    public struct PoseBindTuning
    {
        /// <summary>绑定的人连续多久没出现在骨架帧里就算「丢骨骼」并重新绑定（毫秒）。</summary>
        public float LostMs;

        /// <summary>同一个候选连续胜出多少帧才真正写进绑定（防单帧鬼影）。</summary>
        public int ConfirmFrames;

        /// <summary>候选人双肩跨度下限（与 GameConfig.Pose.MinShoulderSpan 同口径）。</summary>
        public float MinSpanN;

        /// <summary>候选人双肩可见性下限（与 GameConfig.Pose.MinVisibility 同口径）。</summary>
        public float MinConfidence;

        /// <summary>双肩中点 y 上限：超过它就说明人已经沉到画面底边，不选。</summary>
        public float MaxMidY;

        /// <summary>肩宽达到多少就算「完整」（打分归一化用；0.30 ≈ 2 米处正视镜头的肩宽占屏比）。</summary>
        public float SpanRefN;

        /// <summary>完整度：双肩跨度。</summary>
        public float WeightSpan;

        /// <summary>完整度：髋可见。</summary>
        public float WeightHips;

        /// <summary>完整度：置信度。</summary>
        public float WeightConfidence;

        /// <summary>位置：越靠画面中央越高（多人时优先中央那个）。</summary>
        public float WeightCenter;

        /// <summary>分屏侧向偏好（只有 2 个槽位时才用；见 <see cref="PoseBinder.Score"/> 的说明）。</summary>
        public float WeightSide;

        /// <summary>按产品常量装配一份调参（权重固定在这里，改权重是一项独立的产品决策）。</summary>
        public static PoseBindTuning Create(float lostMs, int confirmFrames, float minSpanN, float minConfidence)
        {
            PoseBindTuning t = new PoseBindTuning();
            t.LostMs = lostMs < 0f ? 0f : lostMs;
            t.ConfirmFrames = confirmFrames < 1 ? 1 : confirmFrames;
            t.MinSpanN = minSpanN < 0f ? 0f : minSpanN;
            t.MinConfidence = minConfidence < 0f ? 0f : minConfidence;
            t.MaxMidY = 0.95f;
            t.SpanRefN = 0.30f;
            t.WeightSpan = 0.40f;
            t.WeightHips = 0.20f;
            t.WeightConfidence = 0.15f;
            t.WeightCenter = 0.15f;
            t.WeightSide = 0.10f;
            return t;
        }

        /// <summary>
        /// 没接 GameConfig 时的产品默认值（旧 PoseSourceRouter 路径 / 断言用）。
        /// 与 GameConfig.Pose.BindLossMs / BindConfirmFrames 保持一致，改一处要改两处（离线编译关会立刻发现不一致的是行为不是编译）。
        /// </summary>
        public static PoseBindTuning ProductDefault()
        {
            return Create(900f, 3, 0.04f, 0.25f);
        }
    }

    /// <summary>
    /// 一个槽位的绑定快照（只读出口：PoseDebug / [Diag] / BootFlow 的提示文字都读它）。
    /// </summary>
    public struct PoseBindSnapshot
    {
        /// <summary>正常帧（已绑定且本帧看到人）。</summary>
        public const string ReasonHold = "hold";

        /// <summary>本帧胜出并写进绑定（首次）。</summary>
        public const string ReasonBind = "bind";

        /// <summary>丢骨骼后重新绑定成功。</summary>
        public const string ReasonRebind = "rebind";

        /// <summary>本帧没看到绑定的人，但还在 LostMs 宽限期内（绑定不变）。</summary>
        public const string ReasonGrace = "grace";

        /// <summary>本帧刚判定「丢骨骼」并解除了绑定（同帧会开始重新选人）。</summary>
        public const string ReasonLost = "lost";

        /// <summary>候选胜出、正在累积确认帧（还没写进绑定）。</summary>
        public const string ReasonLocking = "locking";

        /// <summary>没绑定，且本帧没有任何人过可信阈值。</summary>
        public const string ReasonNoCandidate = "no-candidate";

        /// <summary>没绑定，候选都已经被别的槽位绑走（2P 只有一个可信的人时就是它）。</summary>
        public const string ReasonClaimed = "claimed";

        /// <summary>没绑定，本帧连骨架帧都没有。</summary>
        public const string ReasonStalled = "stalled";

        /// <summary>状态机的本帧结论（取值见上面的常量，稳定字符串）。</summary>
        public string Reason;

        /// <summary>当前状态。</summary>
        public PoseBindState State;

        /// <summary>绑定的 track id（-1 = 未绑定）。</summary>
        public int BoundId;

        /// <summary>本帧实际采用的 track id（-1 = 本帧没有可用骨架）。</summary>
        public int CurrentId;

        /// <summary>槽位下标。</summary>
        public int Slot;

        /// <summary>绑定的人连续丢失了多少毫秒（丢失宽限期内的进度，便于真机看窗口）。</summary>
        public float MissMs;

        /// <summary>当前这次绑定已经持续多少秒。</summary>
        public float BoundSec;

        /// <summary>本次会话里「换过人」的次数（丢骨骼重建才 +1；首次绑定不算）。</summary>
        public int Switches;

        /// <summary>本次会话里绑定成功的总次数（含首次）。</summary>
        public int Binds;

        /// <summary>空快照（未绑定）。</summary>
        public static PoseBindSnapshot Empty(int slot)
        {
            PoseBindSnapshot s = new PoseBindSnapshot();
            s.Reason = "";
            s.State = PoseBindState.Unbound;
            s.BoundId = -1;
            s.CurrentId = -1;
            s.Slot = slot;
            s.MissMs = 0f;
            s.BoundSec = 0f;
            s.Switches = 0;
            s.Binds = 0;
            return s;
        }
    }

    /// <summary>
    /// 「准备阶段绑定骨骼」的核心状态机（参照 1024 项目 AndroidParseData 的 personPlayerLockIng / personPlayerIds 两段式，
    /// 但把「丢帧多久算丢」从帧数换成毫秒，并补上完整度打分）。
    ///
    /// 规则（按优先级）：
    ///   ① 已绑定 → 只在**这个 track id**上找人；找到了就继续用，别人再完整也不换；
    ///   ② 已绑定但本帧没有他 → 进入 LostMs 宽限期（默认 900ms），期内保留绑定（方向由 PoseSourceBase 的 Hold 兜住）；
    ///   ③ 宽限期满 → 判定「丢骨骼」→ 解除绑定，并在**同一帧**按 ④ 重新选人；
    ///   ④ 未绑定 → 选「完整度最高」的候选（肩宽 0.40 + 髋可见 0.20 + 置信度 0.15），
    ///      其次看「离画面中心多近」（0.15），2P 时再看「是不是自己这一侧的半屏」（0.10）；
    ///   ⑤ 候选要连续胜出 ConfirmFrames 帧才写进绑定（防单帧鬼影）；
    ///   ⑥ 同一个 track id 不会被两个槽位同时绑走（2P 只有一个可信的人时，第二槽位保持未绑定）。
    ///
    /// 为什么按「完整度」而不是「最近 / 首先」：摄像头同时看到多人时，选人要靠**人本身的可用性**，
    /// 而不是他在数组里的顺序（SDK 的人员顺序每帧都可能变，这正是"局内绑到别人身上"的根因）。
    /// 为什么中心优先只是"其次"：完整度不够的人（只露半身 / 贴边）就算在画面中央也不能当玩家。
    /// 为什么要 2P 侧向偏好：分屏时「左边的屏 = 左边的人」是产品的空间契约；它只是 0.10 的加分，
    /// 完整度差距超过它时仍以完整度为准，且**绝不硬过滤**（只有一个人在右边时，左槽位照样绑他）。
    ///
    /// 本类不引用 UnityEngine，也不引用 GameConfig：离线断言（.lark\bindassert）直接编译这个文件跑。
    /// </summary>
    public sealed class PoseBinder
    {
        /// <summary>一个槽位的内部状态（对外只通过 Snapshot 暴露，避免调用方改坏它）。</summary>
        private struct SlotState
        {
            public PoseBindState State;
            public int BoundId;
            public int CurrentId;
            public float MissMs;
            public float BoundMs;
            public int Switches;
            public int Binds;
            public string Reason;
            public int CandidateId;
            public int CandidateFrames;
        }

        private readonly int _slotCount;
        private readonly SlotState[] _slots;
        private PoseBindTuning _tuning;

        /// <summary>按槽位数与调参建一份绑定表（2P 时两个槽位共用同一份 = 天然能保证"不绑同一个人"）。</summary>
        public PoseBinder(int slotCount, PoseBindTuning tuning)
        {
            if (slotCount < 1) slotCount = 1;
            if (slotCount > 4) slotCount = 4;

            _slotCount = slotCount;
            _slots = new SlotState[slotCount];
            _tuning = Normalize(tuning);

            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i] = EmptySlot();
            }
        }

        /// <summary>槽位数（= 游戏人数）。</summary>
        public int SlotCount
        {
            get { return _slotCount; }
        }

        /// <summary>当前调参（写入时会做一次夹值）。</summary>
        public PoseBindTuning Tuning
        {
            get { return _tuning; }
            set { _tuning = Normalize(value); }
        }

        /// <summary>某个槽位的绑定快照（越界返回未绑定快照）。</summary>
        public PoseBindSnapshot Snapshot(int slot)
        {
            if (slot < 0 || slot >= _slotCount) return PoseBindSnapshot.Empty(slot);

            SlotState s = _slots[slot];
            PoseBindSnapshot snap = new PoseBindSnapshot();
            snap.Reason = s.Reason;
            snap.State = s.State;
            snap.BoundId = s.BoundId;
            snap.CurrentId = s.CurrentId;
            snap.Slot = slot;
            snap.MissMs = s.MissMs;
            snap.BoundSec = s.BoundMs;
            snap.Switches = s.Switches;
            snap.Binds = s.Binds;
            return snap;
        }

        /// <summary>清空所有槽位（新会话 / 换人数）。</summary>
        public void Reset()
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i] = EmptySlot();
            }
        }

        /// <summary>释放某个槽位的绑定（输入源被 Dispose 时调，避免"僵尸占位"挡住另一个槽位选人）。</summary>
        public void Release(int slot)
        {
            if (slot < 0 || slot >= _slotCount) return;
            _slots[slot] = EmptySlot();
        }

        /// <summary>
        /// 推进一个槽位的一帧。返回**候选数组下标**（本帧该用谁的骨架），-1 = 本帧没有可用骨架。
        /// haveFrame = false（SDK 这一帧没有骨架）时不做任何判定：绑定保持不变，也不累积丢失计时
        /// —— 整条骨骼链路断掉是另一种故障（reason 是 sdk-no-frame），不该被当成"人走了"。
        /// </summary>
        public int Update(int slot, bool haveFrame, PoseCandidate[] candidates, int count, float dtMs)
        {
            if (slot < 0 || slot >= _slotCount) return -1;
            if (dtMs < 0f || float.IsNaN(dtMs) || float.IsInfinity(dtMs)) dtMs = 0f;
            if (candidates == null) count = 0;
            else if (count > candidates.Length) count = candidates.Length;
            if (count < 0) count = 0;

            SlotState s = _slots[slot];
            s.CurrentId = -1;
            if (s.Reason == null) s.Reason = "";

            if (!haveFrame)
            {
                s.Reason = PoseBindSnapshot.ReasonStalled;
                _slots[slot] = s;
                return -1;
            }

            s.BoundMs += dtMs * 0.001f;

            // ---- ① 已绑定：只认这个 id ----
            if (s.BoundId >= 0)
            {
                int boundIndex = IndexOf(candidates, count, s.BoundId);
                if (boundIndex >= 0)
                {
                    s.MissMs = 0f;
                    s.CurrentId = s.BoundId;
                    s.State = PoseBindState.Bound;
                    s.Reason = PoseBindSnapshot.ReasonHold;
                    _slots[slot] = s;
                    return boundIndex;
                }

                // ---- ② 宽限期：绑定保留，只是这一帧没有骨架 ----
                s.MissMs += dtMs;
                if (s.MissMs < _tuning.LostMs)
                {
                    s.State = PoseBindState.Bound;
                    s.Reason = PoseBindSnapshot.ReasonGrace;
                    s.CurrentId = -1;
                    _slots[slot] = s;
                    return -1;
                }

                // ---- ③ 丢骨骼：解除绑定，同一帧落到 ④ 重新选人 ----
                s.BoundId = -1;
                s.State = PoseBindState.Unbound;
                s.MissMs = 0f;
                s.BoundMs = 0f;
                s.CandidateId = -1;
                s.CandidateFrames = 0;
            }

            // ---- ④ 选人：完整度优先，其次画面中心 ----
            int bestIndex = -1;
            float bestScore = 0f;
            float bestCentral = 1f;
            int bestId = int.MaxValue;
            bool anyTrusted = false;
            bool anyClaimed = false;

            for (int i = 0; i < count; i++)
            {
                PoseCandidate c = candidates[i];
                if (!IsTrustworthy(ref c)) continue;
                anyTrusted = true;

                if (ClaimOwner(slot, c.PersonId) >= 0)
                {
                    anyClaimed = true;
                    continue;
                }

                float score = Score(slot, c);
                float central = Math.Abs(c.MidX - 0.5f);

                bool better;
                if (bestIndex < 0) better = true;
                else if (score > bestScore + 1e-5f) better = true;
                else if (score < bestScore - 1e-5f) better = false;
                else if (central < bestCentral - 1e-5f) better = true;     // 同分：更靠画面中央
                else if (central > bestCentral + 1e-5f) better = false;
                else better = c.PersonId < bestId;                          // 再同分：id 小的（保证确定性）

                if (better)
                {
                    bestIndex = i;
                    bestScore = score;
                    bestCentral = central;
                    bestId = c.PersonId;
                }
            }

            if (bestIndex < 0)
            {
                s.CandidateId = -1;
                s.CandidateFrames = 0;
                s.State = PoseBindState.Unbound;
                // 有可信的人但一个都选不了 = 全被别的槽位绑走了（2P 只有一个可信的人时就是这一条）；
                // 连可信的人都没有 = 画面里没人 / 人都不可用（只露半身、贴边、肩塌成一点）。
                if (anyTrusted && anyClaimed) s.Reason = PoseBindSnapshot.ReasonClaimed;
                else s.Reason = PoseBindSnapshot.ReasonNoCandidate;
                _slots[slot] = s;
                return -1;
            }

            int candidateId = candidates[bestIndex].PersonId;
            if (s.CandidateId == candidateId) s.CandidateFrames++;
            else
            {
                s.CandidateId = candidateId;
                s.CandidateFrames = 1;
            }

            // 确认期内也照样用这个人的骨架出数据：否则候选出现后的最初几帧会变成"没有输入"
            s.CurrentId = candidateId;

            // ---- ⑤ 连续胜出够久才写进绑定 ----
            if (s.CandidateFrames < _tuning.ConfirmFrames)
            {
                s.State = PoseBindState.Locking;
                s.Reason = PoseBindSnapshot.ReasonLocking;
                _slots[slot] = s;
                return bestIndex;
            }

            bool rebound = s.Binds > 0;
            s.BoundId = candidateId;
            s.State = PoseBindState.Bound;
            s.Binds++;
            if (rebound) s.Switches++;
            s.MissMs = 0f;
            s.BoundMs = 0f;
            s.CandidateId = -1;
            s.CandidateFrames = 0;
            s.Reason = rebound ? PoseBindSnapshot.ReasonRebind : PoseBindSnapshot.ReasonBind;
            _slots[slot] = s;
            return bestIndex;
        }

        // ------------------------------------------------------------------
        // 内部：可信阈值 / 打分 / 占位
        // ------------------------------------------------------------------

        /// <summary>候选是否可信（不可信的永远不参与选人：这正是"别绑到半身 / 贴边的人"的那道闸）。</summary>
        private bool IsTrustworthy(ref PoseCandidate c)
        {
            if (c.PersonId < 0) return false;
            if (c.Confidence < _tuning.MinConfidence) return false;
            if (c.SpanN < _tuning.MinSpanN) return false;
            if (c.MidY < 0f) return false;
            if (c.MidY > _tuning.MaxMidY) return false;
            return true;
        }

        /// <summary>
        /// 候选打分（0~1）。完整度 = 肩宽（0.40）+ 髋可见（0.20）+ 置信度（0.15）；
        /// 位置 = 越靠画面中央越高（0.15）；2P 时再给"自己这一侧"加 0.10。
        /// </summary>
        private float Score(int slot, PoseCandidate c)
        {
            float span = _tuning.SpanRefN > 1e-4f ? Clamp01(c.SpanN / _tuning.SpanRefN) : 1f;
            float hips = c.HipsVisible ? 1f : 0f;
            float confidence = Clamp01(c.Confidence);
            float center = 1f - Clamp01(Math.Abs(c.MidX - 0.5f) * 2f);

            float side = 0f;
            if (_slotCount > 1)
            {
                bool preferLeft = slot == 0;
                bool onPreferredSide = preferLeft ? (c.MidX < 0.5f) : (c.MidX >= 0.5f);
                side = onPreferredSide ? 1f : 0f;
            }

            return _tuning.WeightSpan * span
                + _tuning.WeightHips * hips
                + _tuning.WeightConfidence * confidence
                + _tuning.WeightCenter * center
                + _tuning.WeightSide * side;
        }

        /// <summary>这个 track id 是否已经被**别的**槽位占了（已绑定的 id，或正在确认中的候选）。</summary>
        private int ClaimOwner(int slot, int personId)
        {
            if (personId < 0) return -1;
            for (int i = 0; i < _slotCount; i++)
            {
                if (i == slot) continue;
                SlotState other = _slots[i];
                if (other.BoundId == personId) return i;
                if (other.State == PoseBindState.Locking && other.CurrentId == personId) return i;
            }
            return -1;
        }

        private static int IndexOf(PoseCandidate[] candidates, int count, int personId)
        {
            for (int i = 0; i < count; i++)
            {
                if (candidates[i].PersonId == personId) return i;
            }
            return -1;
        }

        private static SlotState EmptySlot()
        {
            SlotState s = new SlotState();
            s.State = PoseBindState.Unbound;
            s.BoundId = -1;
            s.CurrentId = -1;
            s.MissMs = 0f;
            s.BoundMs = 0f;
            s.Switches = 0;
            s.Binds = 0;
            s.Reason = PoseBindSnapshot.ReasonStalled;
            s.CandidateId = -1;
            s.CandidateFrames = 0;
            return s;
        }

        private static PoseBindTuning Normalize(PoseBindTuning t)
        {
            if (float.IsNaN(t.LostMs) || float.IsInfinity(t.LostMs) || t.LostMs < 0f) t.LostMs = 900f;
            if (t.ConfirmFrames < 1) t.ConfirmFrames = 1;
            if (float.IsNaN(t.MinSpanN) || t.MinSpanN < 0f) t.MinSpanN = 0f;
            if (float.IsNaN(t.MinConfidence) || t.MinConfidence < 0f) t.MinConfidence = 0f;
            if (float.IsNaN(t.MaxMidY) || t.MaxMidY <= 0f || t.MaxMidY > 1f) t.MaxMidY = 0.95f;
            if (float.IsNaN(t.SpanRefN) || t.SpanRefN < 1e-4f) t.SpanRefN = 0.30f;
            return t;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }
    }
}
