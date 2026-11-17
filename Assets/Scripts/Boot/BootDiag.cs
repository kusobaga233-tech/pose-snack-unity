using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;
using PoseSnake.Input;
using PoseSnake.Presentation;

namespace PoseSnake.Boot
{
    /// <summary>
    /// 真机 1 Hz 诊断心跳：一行 `[Diag]` 直出 Debug.Log（**不包 #if UNITY_EDITOR**，打包后照样打）。
    /// 玩法职责：只读，不改任何状态；用一条日志回答三个现场问题——
    ///   ① 体感到底有没有在控制角色：PoseDebug 的 Seen/Hold/Raised/Hand/Reason + 角度 + 倍率，
    ///      以及世界侧蛇头的 Heading 与 ControlInput.AngleRad 的夹角 angErr（≈0 就是在跟着手走）；
    ///   ② 相机"乱跑"是哪种跑：camTgt（=玩家蛇头）与 camPos（实际 transform.position）的差、
    ///      前瞻后的期望点与会话中心的 lag，以及这一秒内**单帧最大位移** camStepMax
    ///      （尖峰 = CameraRig 的 SnapDistance 瞬移，不是平滑跟随）；
    ///   ③ 左右镜像对不对：mirrored（本帧有没有做 1-x）+ rawLShX/rawRShX/rawWrist
    ///      （未镜像的原始归一化坐标；rawLShX &gt; rawRShX = 原始相机口径，还需要我们翻）。
    /// 频率：累加 realDt，满 1 秒才打一条（绝不每帧打）；格式化复用同一个 StringBuilder，1 秒一次，不影响帧率。
    /// 调用点：GameLoop.Update 的 RenderFrame 之后（此时相机已经跟完，读到的是本帧实际值）。
    /// </summary>
    internal sealed class BootDiag
    {
        /// <summary>输出周期（秒）。</summary>
        private const float PeriodSec = 1f;

        /// <summary>复用缓冲区（1 Hz 才用一次，稳态零分配）。</summary>
        private readonly StringBuilder _sb = new StringBuilder(768);

        private float _elapsed;
        private float _camStepMax;
        private Vector2 _camPrev;
        private bool _hasCamPrev;

        /// <summary>
        /// 一次性 [JointDump] 的闸门（静态 = 整个进程只打一次；域重载后重新计）。
        /// 只在"进入 Playing 后第一帧真的拿到骨架"时置位，Reset() 清空的那些帧不会被误 dump。
        /// </summary>
        private static bool _jointDumpDone;

        /// <summary>18 个关节名（顺序 = SkeletonJoint，仅用于 [JointDump] 的可读性）。</summary>
        private static readonly string[] JointNames =
        {
            "00 Nose          ",
            "01 LeftEye       ",
            "02 RightEye      ",
            "03 LeftEar       ",
            "04 RightEar      ",
            "05 LeftShoulder  ",
            "06 RightShoulder ",
            "07 LeftElbow     ",
            "08 RightElbow    ",
            "09 LeftWrist     ",
            "10 RightWrist    ",
            "11 LeftHip       ",
            "12 RightHip      ",
            "13 LeftKnee      ",
            "14 RightKnee     ",
            "15 LeftAnkle     ",
            "16 RightAnkle    ",
            "17 Chest         "
        };

        /// <summary>每帧调用：内部按 realDt 累加，满 1 秒才输出一行。</summary>
        public void Tick(float realDt, BootFlow flow, GameWorld world, ArenaPresenter presenter, float fps)
        {
            if (realDt > 0f) _elapsed += realDt;

            // 相机单帧位移：只做两次 Vector2.Distance 量级的运算，用于抓"瞬移"（Snap）而非平滑跟随
            MeasureCameraStep(presenter);

            // 一次性全关节转储：不等 1 Hz 心跳，进 Playing 后第一帧拿到骨架就立刻打
            TryDumpJoints(flow);

            if (_elapsed < PeriodSec) return;
            _elapsed = 0f;

            if (flow == null || world == null || presenter == null) return;
            Debug.Log(Compose(flow, world, presenter, fps));
            _camStepMax = 0f;   // 每个统计窗口单独算，漏掉上一秒的尖峰会掩盖 Snap
        }

        // ------------------------------------------------------------------
        // 拼行
        // ------------------------------------------------------------------

        private string Compose(BootFlow flow, GameWorld world, ArenaPresenter presenter, float fps)
        {
            StringBuilder sb = _sb;
            sb.Length = 0;

            sb.Append("[Diag] state=").Append(flow.State)
              .Append(" stage=").Append(flow.Stage)
              .Append(" players=").Append(flow.PlayerCount)
              .Append(" world=").Append(world.State);

            // ---- 帧元数据：OrientationDegrees 到底能不能拿到，直接看这一格 ----
            // 真机运行时链路从不 SetSourceMetadata，所以这里预期是 orient=-1(known=0) ms=0（Unknown）。
            PosePersonFrame frame = flow.PlayerFrame(0);
            sb.Append(" orient=");
            if (frame.Detected != null)
            {
                sb.Append(frame.OrientationDegrees)
                  .Append("(known=").Append(Flag(frame.HasOrientation)).Append(')')
                  .Append(" ms=").Append(frame.MirrorStateRaw);
            }
            else
            {
                sb.Append("- ms=-");
            }

            AppendPose(sb, flow.Poses);

            // ---- 世界侧：玩家 1 的蛇头 / 朝向 / 相机注视点 ----
            IReadOnlyList<ISnake> players = world.Players;
            ISnake p1 = (players != null && players.Count > 0) ? players[0] : null;
            bool alive = p1 != null && p1.Alive && p1.Length > 0;
            Vector2 head = p1 != null ? p1.Head : GameConfig.World.Center;
            float heading = p1 != null ? p1.Heading : 0f;
            float speed = (p1 != null) ? world.SpeedOf(p1) : 0f;

            IReadOnlyList<Vector2> targets = world.CamTargets;
            Vector2 camTarget = (targets != null && targets.Count > 0) ? targets[0] : head;

            sb.Append(" | w0 alive=").Append(Flag(alive));
            sb.Append(" head=(");
            Num(sb, head.x, "0.0");
            sb.Append(',');
            Num(sb, head.y, "0.0");
            sb.Append(") heading=");
            Num(sb, heading * Mathf.Rad2Deg, "0.0");
            sb.Append("deg camTgt=(");
            Num(sb, camTarget.x, "0.0");
            sb.Append(',');
            Num(sb, camTarget.y, "0.0");
            sb.Append(')');

            // ---- 相机侧：实际 transform.position（Unity 坐标，y 已翻）+ 视野 + 前瞻 + 滞后 ----
            Vector2 center = presenter.CameraRig.CenterSim(0);
            ViewSize view = presenter.CameraRig.View;
            float la = alive ? ViewRules.Lookahead(speed) : 0f;
            Vector2 desired = alive ? ViewRules.WithLookahead(camTarget, heading, speed) : camTarget;
            float lag = Vector2.Distance(center, desired);

            Camera cam = presenter.CameraRig.CameraAt(0);
            sb.Append(" camPos=");
            if (cam != null)
            {
                Vector3 pos = cam.transform.position;
                sb.Append('(');
                Num(sb, pos.x, "0.0");
                sb.Append(',');
                Num(sb, pos.y, "0.0");
                sb.Append(',');
                Num(sb, pos.z, "0.0");
                sb.Append(')');
            }
            else
            {
                sb.Append("none");
            }

            sb.Append(" view=");
            Num(sb, view.W, "0.0");
            sb.Append('x');
            Num(sb, view.H, "0.0");
            // 相机中心换成模拟坐标再打一份：camPos 是 Unity 坐标（y 向上），camSim 才和 head / camTgt 同口径
            sb.Append(" camSim=(");
            Num(sb, center.x, "0.0");
            sb.Append(',');
            Num(sb, center.y, "0.0");
            sb.Append(") la=");
            Num(sb, la, "0.0");
            sb.Append(" lag=");
            Num(sb, lag, "0.0");
            sb.Append(" camStepMax=");
            Num(sb, _camStepMax, "0.0");

            AppendControl(sb, flow.Signals, heading);

            sb.Append(" | fps=");
            Num(sb, fps, "0.0");

            return sb.ToString();
        }

        /// <summary>槽位 0 的体感读数（pose.js signal.debug 的同名字段）。</summary>
        private static void AppendPose(StringBuilder sb, PoseDebug[] poses)
        {
            if (poses == null || poses.Length == 0)
            {
                sb.Append(" | p0=no-slot");
                return;
            }

            PoseDebug p = poses[0];
            sb.Append(" | p0 seen=").Append(Flag(p.Seen))
              .Append(" hold=").Append(Flag(p.Hold))
              .Append(" raised=").Append(Flag(p.Raised))
              .Append(" raiseOk=").Append(Flag(p.RaiseConfirmed))
              .Append(" hand=").Append(string.IsNullOrEmpty(p.Hand) ? "-" : p.Hand)
              .Append(" reason=").Append(string.IsNullOrEmpty(p.Reason) ? "-" : p.Reason);

            sb.Append(" ang=");
            Num(sb, p.AngleDeg * Mathf.Deg2Rad, "0.000");
            sb.Append("rad/");
            Num(sb, p.AngleDeg, "0.0");
            sb.Append("deg spd=");
            Num(sb, p.SpeedScale, "0.00");
            sb.Append(" tgt=");
            Num(sb, p.SpeedTarget, "0.00");
            sb.Append(" dz=").Append(Flag(p.DeadzonePass))
              .Append(" hips=").Append(Flag(p.UseHips))
              .Append(" mir=").Append(Flag(p.FrameMirrored))
              .Append(" armR=").Append(Flag(p.ArmIsRight))
              .Append(" persons=").Append(p.PersonCount)
              .Append(" id=").Append(p.PersonId);

            // ---- 绑定（准备阶段锁的那个人）：bind=锁定的 id / id=本帧实际采用的人 ----
            // 判读口径：bind 一旦出现就应该一直不变（bsw 不涨）；
            // id=-1 + bmiss 在涨 = 那个人暂时不在画面（宽限期内）；bind 变了 = 丢骨骼重建（bsw+1）。
            sb.Append(" bind=").Append(p.BindId)
              .Append(" bst=").Append(BindStateChar(p.BindState))
              .Append(" bsw=").Append(p.BindSwitches)
              .Append(" bmiss=");
            Num(sb, p.BindMissMs, "0");
            sb.Append(" breason=").Append(string.IsNullOrEmpty(p.BindReason) ? "-" : p.BindReason);

            // 归一化分母与死区输入：dz 长期为 0 说明躯干基准 / 圆心算坏了，方向会卡在旧角度
            sb.Append(" torso=");
            Num(sb, p.TorsoPx, "0");
            sb.Append(" distN=");
            Num(sb, p.DistN, "0.00");

            // 六个关键点可见性：全部恰好 0.5 = SDK 没给 confidence；某个为 0 = 该点没检出
            sb.Append(" vis=");
            Num(sb, p.VisLeftShoulder, "0.00");
            sb.Append('/');
            Num(sb, p.VisRightShoulder, "0.00");
            sb.Append('/');
            Num(sb, p.VisLeftHip, "0.00");
            sb.Append('/');
            Num(sb, p.VisRightHip, "0.00");
            sb.Append('/');
            Num(sb, p.VisElbow, "0.00");
            sb.Append('/');
            Num(sb, p.VisWrist, "0.00");

            // 未镜像的原始归一化坐标：判「SDK 到底翻没翻 / y 是不是贴边」的唯一证据
            sb.Append(" rawLShX=");
            Num(sb, p.RawLeftShoulderX, "0.000");
            sb.Append(" rawRShX=");
            Num(sb, p.RawRightShoulderX, "0.000");
            sb.Append(" rawWrist=(");
            Num(sb, p.RawWrist.x, "0.000");
            sb.Append(',');
            Num(sb, p.RawWrist.y, "0.000");
            sb.Append(')');

            // ---- 第二槽位：只打绑定三件套（2P 时用它验证"两个槽位没绑到同一个人"）----
            if (poses.Length > 1)
            {
                PoseDebug p1 = poses[1];
                sb.Append(" | p1 seen=").Append(Flag(p1.Seen))
                  .Append(" id=").Append(p1.PersonId)
                  .Append(" bind=").Append(p1.BindId)
                  .Append(" bst=").Append(BindStateChar(p1.BindState))
                  .Append(" bsw=").Append(p1.BindSwitches)
                  .Append(" breason=").Append(string.IsNullOrEmpty(p1.BindReason) ? "-" : p1.BindReason);
            }
        }

        /// <summary>绑定状态的单字符写法（0 = 未绑定 / 1 = 确认中 / 2 = 已绑定），日志里省宽度。</summary>
        private static char BindStateChar(int state)
        {
            if (state == 1) return 'L';
            if (state == 2) return 'B';
            return 'U';
        }

        /// <summary>ControlInput 的实际值（Seen||Hold 才 HasValue）+ 与蛇头朝向的夹角。</summary>
        private static void AppendControl(StringBuilder sb, PoseSignal[] signals, float heading)
        {
            if (signals == null || signals.Length == 0)
            {
                sb.Append(" | ctrl=no-slot");
                return;
            }

            PoseSignal signal = signals[0];
            ControlInput control = ControlInput.FromPose(signal);
            float err = MathUtil.NormAngle(control.AngleRad - heading) * Mathf.Rad2Deg;

            sb.Append(" | ctrl has=").Append(Flag(control.HasValue));
            sb.Append(" ang=");
            Num(sb, control.AngleRad, "0.000");
            sb.Append("rad spd=");
            Num(sb, control.SpeedScale, "0.00");
            sb.Append(" angErr=");
            Num(sb, err, "0.0");
            sb.Append("deg");
        }

        // ------------------------------------------------------------------
        // 一次性全关节转储（[JointDump]）
        // ------------------------------------------------------------------

        /// <summary>
        /// 进入 Playing 后第一帧真的拿到骨架时，把 18 个关节的原始数据全打出来（整个进程只打一次）。
        /// 为什么用 Available 而不是"进入 Playing 的第一帧"：StartRound() 里的 ResetSlots() 会把
        /// PersonFrame 清空，那一帧 RawJoints 全是 0；等下一帧（SampleCore 重新填过）才是真正的现场数据。
        /// </summary>
        private void TryDumpJoints(BootFlow flow)
        {
            if (_jointDumpDone) return;
            if (flow == null || flow.State != BootState.Playing) return;

            PosePersonFrame frame = flow.PlayerFrame(0);
            if (!frame.Available) return;      // 还没拿到骨架，等下一帧
            _jointDumpDone = true;
            DumpJoints(frame);
        }

        /// <summary>
        /// 18 个关节逐行转储 + 双肩/髋点结论行。
        /// 数据源就是 SdkPoseSource.FillJoints 填的 RawJoints / Visibility / Detected（未镜像原值）。
        /// </summary>
        private void DumpJoints(PosePersonFrame frame)
        {
            StringBuilder sb = _sb;

            // ---- 头：帧元数据（旋转 / 镜像到底有没有上报）----
            sb.Length = 0;
            sb.Append("[JointDump] person=").Append(frame.PersonId)
              .Append(" count=").Append(frame.PersonCount)
              .Append(" frame=").Append(frame.FrameWidth).Append('x').Append(frame.FrameHeight)
              .Append(" mirrored=").Append(Flag(frame.Mirrored))
              .Append(" orient=").Append(frame.OrientationDegrees)
              .Append("(known=").Append(Flag(frame.HasOrientation)).Append(')')
              .Append(" mirrorState=").Append(frame.MirrorStateRaw)
              .Append(" reason=").Append(string.IsNullOrEmpty(frame.Reason) ? "-" : frame.Reason);
            Debug.Log(sb.ToString());

            Vector2[] raw = frame.RawJoints;
            float[] vis = frame.Visibility;
            bool[] det = frame.Detected;

            // ---- 18 行关节：raw 归一化 / px 像素 / 可见性 / IsDetected ----
            for (int i = 0; i < PosePersonFrame.JointCount; i++)
            {
                sb.Length = 0;
                sb.Append("[JointDump] ").Append(JointNames[i]).Append(" raw=(");
                if (raw != null && i < raw.Length)
                {
                    Num(sb, raw[i].x, "0.000");
                    sb.Append(',');
                    Num(sb, raw[i].y, "0.000");
                }
                else
                {
                    sb.Append("-,-");
                }

                sb.Append(") px=(");
                if (raw != null && i < raw.Length && frame.FrameWidth > 0 && frame.FrameHeight > 0)
                {
                    Num(sb, raw[i].x * frame.FrameWidth, "0.0");
                    sb.Append(',');
                    Num(sb, raw[i].y * frame.FrameHeight, "0.0");
                }
                else
                {
                    sb.Append("-,-");
                }

                sb.Append(") v=");
                if (vis != null && i < vis.Length) Num(sb, vis[i], "0.00");
                else sb.Append('-');
                sb.Append(" det=").Append((det != null && i < det.Length) ? Flag(det[i]) : '-');
                Debug.Log(sb.ToString());
            }

            // ---- 双肩结论：一眼看出是 x 分开还是 y 分开（旋转 90° 的直接证据）----
            Vector2 ls = Joint(raw, PoseSourceBase.LeftShoulder);
            Vector2 rs = Joint(raw, PoseSourceBase.RightShoulder);
            float dx = rs.x - ls.x;
            float dy = rs.y - ls.y;
            sb.Length = 0;
            sb.Append("[JointDump] shoulders LSh=(");
            Num(sb, ls.x, "0.000");
            sb.Append(',');
            Num(sb, ls.y, "0.000");
            sb.Append(") RSh=(");
            Num(sb, rs.x, "0.000");
            sb.Append(',');
            Num(sb, rs.y, "0.000");
            sb.Append(") dx=");
            Num(sb, dx, "0.000");
            sb.Append(" dy=");
            Num(sb, dy, "0.000");
            sb.Append(" |dx|/|dy|=");
            Num(sb, Mathf.Abs(dx) / Mathf.Max(1e-4f, Mathf.Abs(dy)), "0.00");
            sb.Append(" => ").Append(ShoulderAxis(dx, dy));
            Debug.Log(sb.ToString());

            // ---- 髋点结论：没检出 vs 检出了但坐标是 (0,0) ----
            Vector2 lh = Joint(raw, PoseSourceBase.LeftHip);
            Vector2 rh = Joint(raw, PoseSourceBase.RightHip);
            bool detL = det != null && det.Length > PoseSourceBase.LeftHip && det[PoseSourceBase.LeftHip];
            bool detR = det != null && det.Length > PoseSourceBase.RightHip && det[PoseSourceBase.RightHip];
            sb.Length = 0;
            sb.Append("[JointDump] hips LH=(");
            Num(sb, lh.x, "0.000");
            sb.Append(',');
            Num(sb, lh.y, "0.000");
            sb.Append(") det=").Append(Flag(detL));
            sb.Append(" RH=(");
            Num(sb, rh.x, "0.000");
            sb.Append(',');
            Num(sb, rh.y, "0.000");
            sb.Append(") det=").Append(Flag(detR));
            sb.Append(" => ").Append(HipVerdict(lh, rh, detL, detR));
            Debug.Log(sb.ToString());
        }

        /// <summary>取 raw 数组里的一个关节；越界 / 空数组返回 NaN 向量（Num 会打成 "-"）。</summary>
        private static Vector2 Joint(Vector2[] raw, int index)
        {
            if (raw != null && index >= 0 && index < raw.Length) return raw[index];
            return new Vector2(float.NaN, float.NaN);
        }

        /// <summary>双肩分离轴：2 倍关系就很明确了，中间态标 ambiguous，不硬猜。</summary>
        private static string ShoulderAxis(float dx, float dy)
        {
            float ax = Mathf.Abs(dx);
            float ay = Mathf.Abs(dy);
            if (ax > ay * 2f) return "split on X (upright, normal)";
            if (ay > ax * 2f) return "split on Y (image rotated 90deg?)";
            return "ambiguous (dx ~= dy)";
        }

        /// <summary>髋点结论：区分"SDK 没检出"和"检出了但坐标是哨兵 (0,0)"。</summary>
        private static string HipVerdict(Vector2 lh, Vector2 rh, bool detL, bool detR)
        {
            if (!detL && !detR) return "neither hip detected (hipVis=0 -> shoulder-degrade path)";
            bool zeroL = Mathf.Abs(lh.x) < 1e-6f && Mathf.Abs(lh.y) < 1e-6f;
            bool zeroR = Mathf.Abs(rh.x) < 1e-6f && Mathf.Abs(rh.y) < 1e-6f;
            if (detL && detR && zeroL && zeroR) return "detected but both raw=(0,0) -> sentinel coords";
            if ((detL && zeroL) || (detR && zeroR)) return "partially detected, one side raw=(0,0)";
            return "detected with real coords";
        }

        // ------------------------------------------------------------------
        // 相机单帧位移
        // ------------------------------------------------------------------

        private void MeasureCameraStep(ArenaPresenter presenter)
        {
            if (presenter == null) return;

            Vector2 c = presenter.CameraRig.CenterSim(0);
            if (_hasCamPrev)
            {
                float step = Vector2.Distance(c, _camPrev);
                if (step > _camStepMax) _camStepMax = step;
            }
            _camPrev = c;
            _hasCamPrev = true;
        }

        // ------------------------------------------------------------------
        // 小工具（全部 InvariantCulture：日志的 0.0 不能被设备区域设置变成 0,0）
        // ------------------------------------------------------------------

        private static char Flag(bool value)
        {
            return value ? '1' : '0';
        }

        private static void Num(StringBuilder sb, float value, string format)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                sb.Append('-');
                return;
            }
            sb.Append(value.ToString(format, CultureInfo.InvariantCulture));
        }
    }
}
