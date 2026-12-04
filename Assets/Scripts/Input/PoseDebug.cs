using System.Globalization;
using UnityEngine;

namespace PoseSnake.Input
{
    /// <summary>
    /// 一帧体感识别的诊断快照（pose.js 里 signal.debug 的 C# 版），HUD 的镜像框读数与体感日志共用同一份。
    /// 玩法职责：只做「输入来源 / 看不看得见 / 离圆心多远 / 朝哪 / 举多高 / 踩了多少油门 / 圆心在哪 / 为什么丢」
    /// 的读数出口，不参与任何判定；判定永远发生在 PoseSourceBase 的 StepPose / MarkLost 里，
    /// 避免 HUD 与判定两边各算一套。
    /// 坐标口径：镜像后的摄像头像素坐标（y 向下），与模拟坐标同向，镜像框可以按归一化后直接铺图。
    /// </summary>
    public struct PoseDebug
    {
        /// <summary>主循环帧号（同一帧里两人的诊断共用，便于把双人记录对齐）。</summary>
        public int Frame;

        /// <summary>本帧是否真的检测到并采信了这个人的姿态。</summary>
        public bool Seen;

        /// <summary>本帧丢了姿态，但在 Pose.LostTimeoutMs（1000ms）以内，方向与速度沿用上一帧。</summary>
        public bool Hold;

        /// <summary>手腕是否高于圆心（举手判定），与 PoseSignal.Raised 同源。</summary>
        public bool Raised;

        /// <summary>本帧是否有可用的圆心 / 手腕坐标（false 时下面几个坐标全是 NaN，HUD 应隐藏骨架）。</summary>
        public bool HasPose;

        /// <summary>本帧方向是否来自键盘兜底（日志里分析识别率时必须排除这些帧）。</summary>
        public bool Keyboard;

        /// <summary>归一化距离是否越过了死区（false = 角度没更新，仍沿用上一帧）。</summary>
        public bool DeadzonePass;

        /// <summary>腰部基准是否用了髋点（false = 只露上半身，已降级为肩宽估腰；HasPose = false 时无意义）。</summary>
        public bool UseHips;

        /// <summary>实际控制手：auto/right（按镜像后肩位自动选）| right | left。</summary>
        public string Hand;

        /// <summary>
        /// 姿态不可用的原因，正常帧为空串。取值：
        /// no-pose / low-shoulder / low-arm / one-person / infer-error /
        /// sdk-no-frame / sdk-unavailable / sdk-no-handle / keyboard-unavailable。
        /// </summary>
        public string Reason;

        /// <summary>左肩可见性。</summary>
        public float VisLeftShoulder;

        /// <summary>右肩可见性。</summary>
        public float VisRightShoulder;

        /// <summary>左髋可见性。</summary>
        public float VisLeftHip;

        /// <summary>右髋可见性。</summary>
        public float VisRightHip;

        /// <summary>控制手手肘可见性。</summary>
        public float VisElbow;

        /// <summary>控制手手腕可见性。</summary>
        public float VisWrist;

        /// <summary>躯干基准长度（像素），归一化的分母。</summary>
        public float TorsoPx;

        /// <summary>手腕离圆心的归一化距离（速度刻度的输入量）。</summary>
        public float DistN;

        /// <summary>目标方向角（度，屏幕坐标系：0 = 右、90 = 下、-90 = 上，正角顺时针）。</summary>
        public float AngleDeg;

        /// <summary>手腕高于圆心多少个躯干长度（&gt; 0.35 即举手）。</summary>
        public float RaiseRatio;

        /// <summary>已平滑 + 变化率限制后的速度倍率（0.65~1.80，HUD 的倍率条读它）。</summary>
        public float SpeedScale;

        /// <summary>平滑前的目标倍率（日志里对比 smSpeed 用）。</summary>
        public float SpeedTarget;

        /// <summary>当前已连续举手的秒数。</summary>
        public float RaiseTimerSec;

        /// <summary>本帧生效的圆心高度刻度（0 = 脖子 / 0.35 = 胸口 / 1 = 腰）。</summary>
        public float CenterT;

        /// <summary>实际生效的圆心横向偏移（归一化，= 自动值 + 手动微调）。</summary>
        public float CenterX;

        /// <summary>自动学习到的横向偏移（归一化）。</summary>
        public float CenterXAuto;

        /// <summary>手动微调量（归一化，设置面板滑块）。</summary>
        public float CenterXManual;

        /// <summary>学到的左向伸展极值（NaN = 还没采样到）。</summary>
        public float CenterXRangeMin;

        /// <summary>学到的右向伸展极值（NaN = 还没采样到）。</summary>
        public float CenterXRangeMax;

        /// <summary>圆心（镜像后像素坐标，已叠加横向偏移）。</summary>
        public Vector2 Center;

        /// <summary>脖子基准点（刻度 0）。</summary>
        public Vector2 Neck;

        /// <summary>腰部基准点（刻度 1）。</summary>
        public Vector2 Waist;

        /// <summary>控制手腕。</summary>
        public Vector2 Wrist;

        /// <summary>控制手手肘（只用于骨架绘制与可见性判定，不参与方向运算）。</summary>
        public Vector2 Elbow;

        /// <summary>相机帧宽（像素），骨架映射到镜像框时要用。</summary>
        public int FrameWidth;

        /// <summary>相机帧高（像素）。</summary>
        public int FrameHeight;

        /// <summary>
        /// 左肩的**未镜像**原始归一化 x（SDK 送来的原值，未做 1-x）。
        /// 诊断「SDK 到底有没有镜像」用：原值下 leftX &gt; rightX = 原始相机口径（还需要我们翻），
        /// leftX &lt; rightX = 已是镜像口径。判定不读它。
        /// </summary>
        public float RawLeftShoulderX;

        /// <summary>右肩的未镜像原始归一化 x（说明见 <see cref="RawLeftShoulderX"/>）。</summary>
        public float RawRightShoulderX;

        /// <summary>控制手腕的未镜像原始归一化坐标（x/y ∈ [0,1]，原点左上；y 贴 0 或 1 说明关键点在画面边缘）。</summary>
        public Vector2 RawWrist;

        /// <summary>
        /// 本帧真正拿去算方向的是不是「SDK 的 RightWrist 那一套」（解剖学右手）。
        /// false 且 Seen=1 = 自动选臂选中了左手：镜像口径反了时就会出现（诊断用，不影响判定）。
        /// </summary>
        public bool ArmIsRight;

        // ------------------------------------------------------------------
        // 以下为 SDK 接入时增补的字段（只增不改，上面的字段名一律保持稳定，HUD / 日志可以直接读）。
        // ------------------------------------------------------------------

        /// <summary>本帧输入来源（sdk / keyboard / scripted），HUD 的状态点与日志的过滤键读它。</summary>
        public PoseSourceKind SourceKind;

        /// <summary>本帧输入来源的字符串形式，取值固定为 "sdk" / "keyboard" / "scripted"，正常帧不会为空。</summary>
        public string Source;

        /// <summary>本帧采信的人体 id（SDK 的 PersonId；键盘 / 脚本 / 未检出时恒为 -1）。</summary>
        public int PersonId;

        /// <summary>本帧 SDK 骨架帧里检出的总人数（0 = 一个都没有；键盘 / 脚本帧恒为 0）。</summary>
        public int PersonCount;

        /// <summary>
        /// 准备阶段锁定的 track id（-1 = 未绑定）。局内 <see cref="PersonId"/> 只在**这个 id**上取人：
        /// 别人进画面 / 玩家走动都不会改它，只有连续 BindLossMs 没检测到才重新绑定。
        /// </summary>
        public int BindId;

        /// <summary>绑定状态（0 = 未绑定 / 1 = 确认中 / 2 = 已绑定，对应 PoseBindState）。</summary>
        public int BindState;

        /// <summary>本次会话里"换过人"的次数（丢骨骼重建才 +1，首次绑定不算）。</summary>
        public int BindSwitches;

        /// <summary>绑定的人连续丢失了多少毫秒（丢失宽限期内的进度）。</summary>
        public float BindMissMs;

        /// <summary>
        /// 绑定状态机本帧的结论，取值：
        /// hold / bind / rebind / grace / lost / locking / await-raise / no-candidate / claimed / stalled。
        /// await-raise = 候选已稳定、但举手进度条还没满（1.5s），此时还**没有**写绑定。
        /// </summary>
        public string BindReason;

        /// <summary>
        /// SDK 坐标是否已经是「镜像口径」（true = 直接当镜像坐标用；false = 本模块自己做了 x → 1-x）。
        /// 排查「玩家往左伸手蛇往右走」时先看这个，再决定是否切 PoseMirrorMode。
        /// </summary>
        public bool FrameMirrored;

        /// <summary>本槽位连续识别到人的秒数（丢帧超过保持时限后归零，供 ready 状态与日志分析）。</summary>
        public float SeenDurationSec;

        /// <summary>举手计时是否已达到 Pose.RaiseHoldSec（= 这个槽位「准备完成」）。</summary>
        public bool RaiseConfirmed;

        /// <summary>
        /// 本帧 18 个关节的镜像后像素坐标（骨架绘制用；长度固定 18，内容每帧被覆写，
        /// 需要跨帧保存请自行拷贝；丢帧时为 null，HUD 应隐藏骨架）。
        /// </summary>
        public Vector2[] Landmarks;

        /// <summary>
        /// 右手的 21 个手部关键点（**归一化镜像坐标** x/y ∈ [0,1]，原点左上；下标 = HandJoint：
        /// 0 = 腕 / 5,9,13,17 = 掌指 / 8,12,16,20 = 四指尖）。选角屏用它算「右手腕点位」与「握拳比例」。
        /// 长度固定 21，内容每帧被覆写；没有手部模型时为 null（<see cref="RightHandTracked"/> = false）。
        /// </summary>
        public Vector2[] RightHand;

        /// <summary>本帧是否有右手 21 点手部数据（false = 选角光标这一帧不动）。</summary>
        public bool RightHandTracked;

        /// <summary>SDK 报的右手静态手态（Fist = true）。为 true 时选角屏直接按握拳处理（与比例判据取或）。</summary>
        public bool RightHandFist;

        /// <summary>全 NaN / 空串的诊断快照：丢帧时从这里出发再覆盖已知字段，避免残留上一帧的几何。</summary>
        public static PoseDebug Empty()
        {
            PoseDebug d = new PoseDebug();
            float nan = float.NaN;
            d.Frame = 0;
            d.Hand = "";
            d.Reason = "";
            d.Source = "";
            d.SourceKind = PoseSourceKind.Auto;
            d.PersonId = -1;
            d.PersonCount = 0;
            d.BindId = -1;
            d.BindState = 0;
            d.BindSwitches = 0;
            d.BindMissMs = 0f;
            d.BindReason = "";
            d.FrameMirrored = false;
            d.SeenDurationSec = 0f;
            d.RaiseConfirmed = false;
            d.Landmarks = null;
            d.RightHand = null;
            d.RightHandTracked = false;
            d.RightHandFist = false;
            d.VisLeftShoulder = nan;
            d.VisRightShoulder = nan;
            d.VisLeftHip = nan;
            d.VisRightHip = nan;
            d.VisElbow = nan;
            d.VisWrist = nan;
            d.TorsoPx = nan;
            d.DistN = nan;
            d.AngleDeg = nan;
            d.RaiseRatio = nan;
            d.SpeedScale = nan;
            d.SpeedTarget = nan;
            d.RaiseTimerSec = 0f;
            d.CenterT = nan;
            d.CenterX = nan;
            d.CenterXAuto = nan;
            d.CenterXManual = nan;
            d.CenterXRangeMin = nan;
            d.CenterXRangeMax = nan;
            d.Center = new Vector2(nan, nan);
            d.Neck = new Vector2(nan, nan);
            d.Waist = new Vector2(nan, nan);
            d.Wrist = new Vector2(nan, nan);
            d.Elbow = new Vector2(nan, nan);
            d.FrameWidth = 0;
            d.FrameHeight = 0;
            d.RawLeftShoulderX = nan;
            d.RawRightShoulderX = nan;
            d.RawWrist = new Vector2(nan, nan);
            d.ArmIsRight = false;
            return d;
        }

        /// <summary>一行调试文本：HUD 的调试行与 Console 日志直接用，不用各处再拼格式。</summary>
        public string ToLogLine()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "src={0} seen={1} hold={2} raise={3} raiseOk={4} hand={5} hips={6} distN={7} ang={8} spd={9}/{10} raiseRatio={11} raiseT={12} center=({13},{14}) wrist=({15},{16}) torso={17} person={18}/{19} mirrored={20} seenT={21} reason={22}",
                string.IsNullOrEmpty(Source) ? "-" : Source,
                Seen ? 1 : 0,
                Hold ? 1 : 0,
                Raised ? 1 : 0,
                RaiseConfirmed ? 1 : 0,
                string.IsNullOrEmpty(Hand) ? "-" : Hand,
                UseHips ? 1 : 0,
                Format(DistN), Format(AngleDeg), Format(SpeedScale), Format(SpeedTarget),
                Format(RaiseRatio), Format(RaiseTimerSec),
                Format(Center.x), Format(Center.y),
                Format(Wrist.x), Format(Wrist.y), Format(TorsoPx),
                PersonId, PersonCount, FrameMirrored ? 1 : 0, Format(SeenDurationSec),
                string.IsNullOrEmpty(Reason) ? "-" : Reason);
        }

        private static string Format(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return "-";
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
