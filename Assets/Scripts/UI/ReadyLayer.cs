using System;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Config;
using PoseSnake.Core;
using PoseSnake.Input;

namespace PoseSnake.UI
{
    /// <summary>
    /// 准备层的逐帧姿态通道：BootFlow 每帧把 <c>PoseDebug[]</c> 的数组引用写进来，准备层按**卡下标 = 槽位下标**读同一格。
    /// 为什么不走 UiRoot.SetReadySlot：那个签名只有 seen/bound/ready/fill 四个值（HUD 那条线在用，本轮不允许动 UiRoot），
    /// 而「骨架叠加 + 镜头聚焦」需要整帧 PoseDebug（18 个关节的像素坐标、帧尺寸、绑定态）。
    /// 为什么用静态：一个进程只有一份 UiRoot / 一份 BootFlow，卡 i 永远只读槽位 i，
    /// 双人时两张卡各看各的人（已绑定 = 绑定 id，未绑定 = 当前候选），绝不跨槽位取数据
    /// （串人的根因就是"按屏幕位置现挑"）。
    /// </summary>
    public static class ReadyPoseFeed
    {
        private static PoseDebug[] _poses;

        /// <summary>BootFlow 每帧写一次（传 null = 清空）。只存引用，不拷贝、不分配。</summary>
        public static void Set(PoseDebug[] poses)
        {
            _poses = poses;
        }

        /// <summary>读某个槽位本帧的姿态；越界 / 还没写过时返回空快照（Landmarks = null，骨架自然不画）。</summary>
        public static PoseDebug At(int slot)
        {
            PoseDebug[] poses = _poses;
            if (poses == null || slot < 0 || slot >= poses.Length) return PoseDebug.Empty();
            return poses[slot];
        }
    }

    /// <summary>
    /// 准备层（等举手）：参照 1024《蟹蟹大冒险》KinestheticInfoForm.FindPlayerForm 的信息层级做的 —
    /// **每名玩家一张竖卡**（摄像头画面 + 1P/2P 角标 + 状态文案 + 举手进度条 + 「已就绪」标签），
    /// 整层从屏幕下方滑入（0.3s OutQuad，与原作 DOAnchorPosY(0, 0.3f).SetEase(Ease.OutQuad) 同参数）。
    /// 玩法职责：
    ///   · 把「未识别 → 请举手（识别到可信候选）→ 进度条 0→100%（松手回退）→ 已就绪」这条状态链
    ///     **每名玩家各显示一份**，玩家不用猜"我现在算不算数"；绑定由 PoseBinder 在进度条满之后写，
    ///     本层只显示「已锁定」的结果，绝不提前把候选画成"已绑定"（骨架只在 bound 时才画）；
    ///   · **镜头聚焦**：该卡本帧认到人（已绑定 = 绑定 id；**未绑定 = 当前候选**，即 PoseDebug.PersonId）→ 把
    ///     <c>RawImage.uvRect</c> 收到这个人的骨架 bbox（外扩 25%）；没认到人 → 回全画面（= <see cref="UiKit.ApplyCameraUv"/>
    ///     的 cover 结果）。同一个 id 一帧只给一张卡，两卡绝不怼同一个人。只动 UV，不动相机；
    ///   · **骨骼叠加**：在（可能已聚焦的）画面上画头 / 颈 / 双肩 / 双肘 / 双腕 / 双髋（9 段线 + 10 个点），
    ///     点线都是 Build 时一次建满的 UGUI Image 池，逐帧只改位置与显隐，不产生 GC；
    ///   · 只显示、不判定：绑定态来自 PoseBinder（PoseDebug.BindState / BootFlow 传的 bound），
    ///     举手进度来自 PoseDebug.RaiseTimerSec；本层只做归一化（UiRules.RaiseFill）与显示，绝不改世界 / 输入状态；
    ///   · **头像位（2026-11-27 定稿）**：每张卡顶部一个 Ø120 圆形空位（<see cref="AvatarSize"/>）——
    ///     骑在取景框上边线上（外露 60 / 内露 60），内容**留空**：深底 + 2px 青环，不加载任何头像、
    ///     不画游客角标 / 「—」；焦点只表现成这枚圆环（2px → 3px + 淡青柔光），没有方形焦点光；
    ///   · **交互**：头像位仍是可聚焦按钮（<see cref="UiNavSpec.ReadyP1"/> / <see cref="UiNavSpec.ReadyP2"/>），
    ///     OK = <c>IdentityService.RequestSelectRole(seat, 另一座位已占的 userId)</c>（只发请求，等 RoleSelected 终态）；
    ///   · **结构**：一张卡上只有**一层**边框 = 取景框（Snake2 `frame-ready-cyan` / `frame-ready-blue`，
    ///     焦点玩家青、其它蓝；本轮由 `panel-sub` 接管）；旧卡面板与卡顶 Accent 线已去掉，
    ///     画面 / 骨架都按取景框内沿（CameraW×CameraH）撑满，避免两道横线与黑边。
    /// </summary>
    public sealed partial class ReadyLayer
    {
        /// <summary>一张玩家卡（原作 player_1 / player_2 的等价物）。</summary>
        private sealed class SlotCard
        {
            public RectTransform Root;
            public RawImage Camera;
            public RectTransform CameraBg;
            public RectTransform StateBand;
            public RectTransform ProgressTrack;
            /// <summary>取景框（Snake2 `frame-ready-cyan` / `frame-ready-blue`：焦点在谁身上换谁的肤色）。</summary>
            public Image Bezel;
            public RectTransform Skeleton;
            public Image[] Joints;
            public Image[] Bones;
            public Text Tag;
            public Text State;
            public RectTransform Fill;
            public GameObject ReadyTag;
            public Text ReadyLabel;

            // ---- 身份头像框（Ø120，圆心压在取景框上边线正中：外露 60 / 内露 60；用户 2026-11-27 版式）----
            /// <summary>头像框容器（= 可聚焦按钮的 transform；UiNav 的焦点缩放会被每帧按回 1，见 TickAvatarFocus）。</summary>
            public RectTransform AvatarRoot;
            /// <summary>圆形淡外发光（Ø168 径向渐隐，常态很淡、焦点时变亮 = 「淡青色柔光」）。</summary>
            public Image AvatarGlow;
            /// <summary>圆形深底（头像位留空，这一层就是空位的底色；也是 Button 的 targetGraphic）。</summary>
            public Image AvatarBg;
            /// <summary>
            /// 头像图：**本轮留空**（用户 2026-11-27：框里不显示效果图头像）。
            /// 节点保留只为取证（dump 能读到「sprite = 无 / alpha = 0」），构建时就不加载任何贴图。
            /// </summary>
            public Image AvatarImage;
            /// <summary>外圈青环（常态 2px / 焦点 3px，两枚程序化贴图互换）。</summary>
            public Image AvatarRing;
            /// <summary>头像框按钮（OK = 请求平台选角；头像内容为空不影响点击）。</summary>
            public Button AvatarButton;
            /// <summary>常态圆环贴图（2px）。</summary>
            public Sprite AvatarRingNormal;
            /// <summary>焦点态圆环贴图（3px；外径不变，只加粗）。</summary>
            public Sprite AvatarRingFocus;
            /// <summary>当前是否焦点态（只用于避免每帧重复写 sprite / color）。</summary>
            public bool AvatarFocused;

            public bool Seen;
            public bool Bound;
            public bool Ready;
            public float FillValue;
            public float Pop;
            public bool WasReady;

            /// <summary>
            /// 本帧这张卡画的是谁（= PoseDebug.PersonId：**已绑定 = 绑定 id，未绑定 = 当前候选**；-1 = 未识别）。
            /// 聚焦与 1Hz 核对日志都读它 —— 不再拿"是否已绑定"当聚焦闸门：那样准备阶段（还没绑）两张卡
            /// 都会退回全画面，两张取景框里就是同一批人，这正是「两张卡必须聚焦不同玩家」要修的那个洞。
            /// </summary>
            public int FocusId;

            // ---- 镜头聚焦（全部是「显示归一化」坐标：0 = 可见画面左/上，1 = 右/下）----
            /// <summary>全画面 uvRect（<see cref="UiKit.ApplyCameraUv"/> 的结果）——聚焦窗口的基准。</summary>
            public Rect BaseUv;
            /// <summary>平滑后的可见窗口。</summary>
            public float WinX0;
            public float WinY0;
            public float WinX1;
            public float WinY1;
            /// <summary>是否已经有过一帧窗口（false = 下一帧直接落到目标，不做低通）。</summary>
            public bool HasWindow;
            public bool FullFrameCoordinates;
            public int WindowId = -1;

            // ---- 本帧的画面尺寸 / 线宽（按镜头框宽度缩放，基准 288 宽时 2px）----
            public float ViewW;
            public float ViewH;
            public float BoneThickness;
            public float JointSize;
        }

        // ------------------------------------------------------------------
        // 常量
        // ------------------------------------------------------------------

        /// <summary>滑入时长（秒）——与参照项目 FindPlayerForm 的 0.3s 一致。</summary>
        public const float SlideSec = 0.3f;

        /// <summary>「已就绪」标签的弹出时长（秒）——与参照项目 0.3s OutBack 一致。</summary>
        public const float PopSec = 0.3f;

        /// <summary>
        /// 滑入起点（像素）：卡高 620、卡片中心 -49，卡顶在 +261 → 要整张藏到屏幕下沿（-540）之外
        /// 需要 offset ≤ -801；取 -900 留 99 余量（卡 540 高时用 -900 也行，本轮卡变高后仍够）。
        /// </summary>
        private const float SlideFromY = -900f;

        // ------------------------------------------------------------------
        // 镜头框尺寸与排布：**底子**来自参照项目 1024《蟹蟹大冒险》
        //   Assets/AGame/UIPrefab/UIForms/KinestheticInfoForm.prefab → findPlayerRoot/player_1
        //   · cameraTex 的 sizeDelta = 428 x 624（竖版，宽高比 0.686 = 428:624）；
        //   · 它挂在 frame 层下，frame 的 localScale = 0.9，所以参照里看到的是 385.2 x 561.6；
        //   · **本工程的取景框已经不再照搬这个尺寸**：2026-11-26 收到 385.2x420（给卡顶头像腾地方），
        //     2026-11-27 用户「太短」→ 高 500、宽 420（见 CameraW / CameraH 的注释）。参照值只作历史留档。
        //   · 卡片位置仍照搬：双人 player_1/player_2 = (±388, -49)；单人把 player_1 的 x 归零、y 保持 -49。
        //   · 卡内其它元素（相对镜头框中心 y = 40.6）：头像 +357.4、名字 +462.4、角色 -457.6；
        //     我们没有头像 / 立绘，只保留「名字」「状态」「进度」「已就绪」四行，按同一竖向次序贴框排。
        // ------------------------------------------------------------------

        /// <summary>
        /// 取景框（摄像头画面）宽度 **420**。2026-11-27：高度按用户口径 420 → 500（拉高 +80），
        /// 宽度同轮 385.2 → 420 微调 —— 原因是 4:3 摄像头走 cover 裁剪，只加高会把横向放大到
        /// 0.578（改前 0.688）；把宽度一起加到 420 后裁切量 0.630，与改前基本一致，手臂不会被切掉太多。
        /// 宽高比 420:500 = 0.84（介于 3:4 与 1:1 之间，仍是竖版取景，不是异形长条）。
        /// </summary>
        public const float CameraW = 420f;
        /// <summary>
        /// 镜头框高度 500（旧值 420；再早是参照 prefab 的 561.6 —— 2026-11-26 为卡顶头像收到 420，
        /// 2026-11-27 用户「太短」又拉回 500）。实际值只在 <see cref="UiArt.ReadyCameraH"/> 一处。
        /// </summary>
        public const float CameraH = UiArt.ReadyCameraH;

        /// <summary>取景框（唯一一层边框）在画面四周各外扩 8px：436 x 516。</summary>
        public const float FrameInset = 8f;
        /// <summary>取景框外框宽 = 画面宽 + 2×8（画面正好铺满框内，不靠肉眼对齐）。</summary>
        public const float FrameW = CameraW + FrameInset * 2f;
        /// <summary>取景框外框高 = 画面高 + 2×8。</summary>
        public const float FrameH = CameraH + FrameInset * 2f;

        /// <summary>卡内左右内缩（镜头框两侧留白：卡宽 = 镜头框宽 + 2*PadX）。</summary>
        public const float PadX = 14f;
        /// <summary>卡底内缩（「玩家N」下沿到卡底）。</summary>
        public const float PadBottom = 6f;

        // ==================================================================
        // 已确认版式（用户 2026-11-27，坐标全部相对「卡」的左上角，向下为正）
        //   · 头像 Ø120、圆心 = **取景框上边线正中**（上半个 60 露在框外、下半个 60 压在框内）
        //     → 头像框顶边 = 卡顶(y=0)，圆心 y = 60 = 框上边线；
        //   · 「请举手」在**框内**、中心距框底 60（24px）；
        //   · 进度条在框内「请举手」下方、260×8、中心距框底 30；
        //   · 「玩家1 / 玩家2」在**框外**下方 24（24px、水平居中）；
        //   · 昵称不加（用户已确认）；标题 / 副标题 / 设置 / 返回 / 底部状态文本一律不动。
        // ==================================================================

        /// <summary>头像直径 Ø120（UiArt.ReadyAvatarSize 同值）。</summary>
        public const float AvatarSize = UiArt.ReadyAvatarSize;
        /// <summary>头像外圈青环常态宽 2px（焦点态 3px，见 <see cref="AvatarRingFocusW"/>）。</summary>
        public const float AvatarRingW = 2f;
        /// <summary>头像外圈青环焦点宽 3px（用户口径：环宽实测 2 → 3px，外径不变）。</summary>
        public const float AvatarRingFocusW = 3f;
        /// <summary>头像淡外发光的半径外扩：光晕 Ø120+2×24 = 168。</summary>
        public const float AvatarGlowPad = 24f;

        /// <summary>框内状态文案（「请举手 / 未识别 / 已就绪」）字号 24。</summary>
        public const int StateSize = 32;
        /// <summary>状态文案行高 30。</summary>
        public const float StateH = 42f;
        /// <summary>状态文案中心距**框底** 60。</summary>
        public const float StateInsetBottom = 60f;

        /// <summary>举手进度条宽 260。</summary>
        public const float ProgressW = 260f;
        /// <summary>举手进度条高 8（圆角 4 = 半高，胶囊）。</summary>
        public const float ProgressH = 8f;
        /// <summary>举手进度条中心距**框底** 30。</summary>
        public const float ProgressInsetBottom = 30f;

        /// <summary>框内底部压条高 96：「请举手 + 进度条」背后那层深色带，画面上压出可读的文字底。</summary>
        public const float BandH = 96f;

        /// <summary>「玩家1 / 玩家2」字号 24。</summary>
        public const int SeatSize = 34;
        /// <summary>「玩家1 / 玩家2」行高 30。</summary>
        public const float SeatH = 30f;
        /// <summary>取景框底边 →「玩家N」顶边 24。</summary>
        public const float GapCameraSeat = 24f;

        /// <summary>「已就绪」标签高（弹出动画沿用）。</summary>
        public const float ReadyTagH = 46f;

        // 1920×1080 左上坐标：外框与双人标签沿用参考的结构 bbox。
        private const float ViewInset = 10f; // 圆角画面与镂空边框交叠约 1–3px，边框盖住接缝。
        private static readonly Rect SoloFrame = new Rect(744f, 212f, 432f, 641f);
        private static readonly Rect DuoFrame1 = new Rect(433f, 235f, 406f, 595f);
        private static readonly Rect DuoFrame2 = new Rect(1081f, 235f, 407f, 595f);
        private static readonly Rect DuoTag1 = new Rect(566f, 792f, 140f, 69f);
        private static readonly Rect DuoTag2 = new Rect(1214f, 792f, 140f, 69f);

        /// <summary>骨架点 / 线池的容量上限（需求：点 ≤ 12、线 ≤ 10；Build 时一次建满，之后只复用）。</summary>
        private const int MaxJoints = 12;
        private const int MaxBones = 10;

        /// <summary>真正画出来的点数（头 / 颈 / 双肩 / 双肘 / 双腕 / 双髋 = 10）。</summary>
        private const int JointCount = 10;
        /// <summary>真正画出来的线段数（肩-肘 ×2 / 肘-腕 ×2 / 肩-颈 ×2 / 颈-头 ×1 / 肩-髋 ×2 = 9）。</summary>
        private const int BoneCount = 9;

        // ---- 点槽位（顺序 = PointJoint 表，颈点是双肩中点现算，没有对应关节）----
        private const int JointHead = 0;
        private const int JointNeck = 1;
        private const int JointLeftShoulder = 2;
        private const int JointRightShoulder = 3;
        private const int JointLeftElbow = 4;
        private const int JointRightElbow = 5;
        private const int JointLeftWrist = 6;
        private const int JointRightWrist = 7;
        private const int JointLeftHip = 8;
        private const int JointRightHip = 9;

        /// <summary>点槽位 → 相机帧关节下标（-1 = 不属于任何单个关节，由画法现算）。</summary>
        private static readonly int[] PointJoint =
        {
            0,                                          // 头 = 鼻尖（SkeletonJoint.Nose）
            -1,                                         // 颈 = 双肩中点
            PoseSourceBase.LeftShoulder,
            PoseSourceBase.RightShoulder,
            PoseSourceBase.LeftElbow,
            PoseSourceBase.RightElbow,
            PoseSourceBase.LeftWrist,
            PoseSourceBase.RightWrist,
            PoseSourceBase.LeftHip,
            PoseSourceBase.RightHip
        };

        /// <summary>线段两端（点槽位下标；与 pose.js 的 SKELETON_EDGES 同一套上半身连接）。</summary>
        private static readonly int[] BoneFrom =
        {
            JointLeftShoulder, JointLeftElbow, JointRightShoulder, JointRightElbow,
            JointLeftShoulder, JointRightShoulder, JointNeck,
            JointLeftShoulder, JointRightShoulder
        };

        private static readonly int[] BoneTo =
        {
            JointLeftElbow, JointLeftWrist, JointRightElbow, JointRightWrist,
            JointNeck, JointNeck, JointHead,
            JointLeftHip, JointRightHip
        };

        /// <summary>
        /// 取包围盒的**相机帧关节下标**（不是上面那套点槽位）：头 = 鼻尖 0 / 双肩 5,6 / 双腕 9,10 / 双髋 11,12。
        /// 需求指定的就是这 7 个点；肘点不算（挥手时肘部会把 bbox 撑大，反而把画面推远）。
        /// </summary>
        private static readonly int[] BboxJoint =
        {
            0,
            PoseSourceBase.LeftShoulder,
            PoseSourceBase.RightShoulder,
            PoseSourceBase.LeftWrist,
            PoseSourceBase.RightWrist,
            PoseSourceBase.LeftHip,
            PoseSourceBase.RightHip
        };

        /// <summary>
        /// bbox 外扩比例：**总外扩 25%**（每边 12.5%），即窗口 = bbox 的 1.25 倍 —— 人占卡片约 80%、四周留一圈边，
        /// 与"外扩 25% 边距"的相机取景口径一致。要改成"每边 25%"只需把这个常量改成 0.25（窗口 = 1.5 倍，
        /// 站远的小 bbox 会缩得更狠，但张臂的宽 bbox 会直接顶满全画面）。
        /// </summary>
        private const float FocusPadRatio = 0.125f;

        /// <summary>聚焦窗口的最小边长（显示归一化）：bbox 再小也不放到超过这个倍数，免得糊成马赛克。</summary>
        private const float FocusMinSide = 0.30f;

        /// <summary>窗口低通截止频率（Hz）：8~12Hz 能压掉真人的关节抖动，站定后 0.2s 内收敛。</summary>
        private const float FocusLowPassHz = 10f;

        /// <summary>uvRect 写入阈值：小于它就不写（<c>RawImage.uvRect</c> 变了会重建网格，站定时不该每帧重建）。</summary>
        private const float FocusUvEpsilon = 0.0004f;

        /// <summary>真机核对日志的节流（1 Hz）：一行给出两卡同一帧的 id 与取景框占比。</summary>
        private const float FocusLogSec = 1f;

        /// <summary>线宽 / 关节点的基准：卡片画面 288 宽时线 2px、点 6px，其余尺寸按比例缩放。</summary>
        private const float BoneThicknessRef = 2f;
        private const float JointSizeRef = 6f;
        private const float SizeRefWidth = 288f;

        // ------------------------------------------------------------------
        // 状态文案（四个真实状态，来源见 StateText）
        // ------------------------------------------------------------------

        /// <summary>
        /// 本帧这个槽位没认到人（2P 只有一个人时，另一个槽位就是它）。
        /// 文案用设计文档的原话「未识别」（docs/POSE_INTEGRATION.md：双人局只有一人上镜时，另一侧标成"未识别"），
        /// 而不是旧版的"未检测到" —— 两张卡必须一眼看出哪张没分到人。
        /// </summary>
        private const string StateUnknown = "未识别";
        /// <summary>识别到可信人（候选）→ 请举手；进度条从这里开始 0→100%（满 = 绑定骨骼）。</summary>
        private const string StateRaise = "请举手";
        private const string StateLocked = "已锁定，请举手";
        private const string StateReady = "已就绪";

        // ------------------------------------------------------------------
        // 头像位（用户 2026-11-27 定稿）
        //   · **内容留空**：不加载角色头像、不画游客角标、也不画「—」；
        //     空白圆位 = 深底 + 青环，焦点只表现在这枚**圆形环**上（2px → 3px + 淡青柔光）。
        //   · 为什么不留三种身份态：效果图里头像框是空的，身份差异本轮不在这块表达；
        //     选角按钮仍然保留（点/OK 仍发 RequestSelectRole），只是不再把结果显示成头像。
        // ------------------------------------------------------------------

        /// <summary>头像位常态青环（2px，青色 α0.85）。</summary>
        private static readonly Color AvatarRingIdle = new Color(0.42f, 0.96f, 1f, 0.85f);
        /// <summary>头像位焦点青环（3px，更亮：只加粗 + 提亮，外径不变）。</summary>
        private static readonly Color AvatarRingFocus = new Color(0.72f, 1f, 1f, 1f);

        /// <summary>头像框内所有圆形子节点共用的锚点 / 轴心（居中）。</summary>
        private static readonly Vector2 AvatarCenter = new Vector2(0.5f, 0.5f);

        /// <summary>常态淡外发光（圆形径向，α0.16：只做「这块是头像位」的暗示）。</summary>
        private static readonly Color AvatarGlowIdle = new Color(0.42f, 0.96f, 1f, 0.16f);
        /// <summary>焦点态柔光（同一枚圆形径向光，α0.50 = 「淡青色柔光」）。</summary>
        private static readonly Color AvatarGlowFocus = new Color(0.42f, 0.96f, 1f, 0.50f);

        private RectTransform _root;
        private RectTransform _cardsRoot;
        private Text _title;
        private Image _background;
        private Text _subtitle;
        private Text _hint;
        private SlotCard[] _cards;
        private int _playerCount = 1;
        private bool _visible;
        private float _slide;
        private bool _hasShown;
        private YoudooGame.Core.CameraImageFrame _sdkCameraFrame;
        private Rect _readyMirrorUv;

        internal void SetSdkCameraFrame(YoudooGame.Core.CameraImageFrame frame)
        {
            bool changed = _sdkCameraFrame.Texture != frame.Texture || _sdkCameraFrame.Orientation != frame.Orientation
                || _sdkCameraFrame.Width != frame.Width || _sdkCameraFrame.Height != frame.Height;
            _sdkCameraFrame = frame;
            if (!changed) return;
            // Use the SDK orientation contract, not the OS: an already mirrored Android RT needs +U.
            _readyMirrorUv = YoudooGame.CameraImage.CameraImageUvRegionUtility.CalculateUvRect(
                new Rect(0f, 0f, 1f, 1f), frame, 0f, YoudooGame.CameraImage.CameraImageFitMode.Stretch, true);
            if (_cards == null) return;
            foreach (SlotCard c in _cards)
            {
                c.Camera.enabled = _playerCount == 1 && frame.Texture != null;
                c.HasWindow = false;
                HideSkeleton(c);
            }
        }

        // ---- 两卡同人的显示兜底：绑定表（PoseBinder.ClaimOwner）已从选人侧保证互斥，这里是最后一道闸 ----
        /// <summary>本帧已经被哪几张卡占掉的 id（最多两张卡；一次分配、逐帧复用）。</summary>
        private readonly int[] _frameIds = new int[2];
        /// <summary>「两卡认到同一个人」只报一次，不刷屏。</summary>
        private bool _dupFocusWarned;
        /// <summary>1 Hz 核对日志的计时器（每次 Show 清零）。</summary>
        private float _focusLogTimer;

        // ---- 逐卡复用的骨架临时缓冲（一帧内按卡顺序复用，不每帧 new）----
        private readonly Vector2[] _pointPx = new Vector2[MaxJoints];
        private readonly bool[] _pointOk = new bool[MaxJoints];

        // ---- 颜色（沿用我们的 UI 配色，不搬参照项目的贴图）----
        private static readonly Color TagDim = new Color(0.66f, 0.82f, 0.92f, 0.85f);

        /// <summary>骨架线颜色：已绑定 = 亮青，未绑定 = 白（都跟卡片状态一致）。</summary>
        private static readonly Color BoneCyan = new Color(0.42f, 0.96f, 1f, 0.92f);
        private static readonly Color BoneWhite = new Color(1f, 1f, 1f, 0.92f);
        private static readonly Color JointWhite = new Color(1f, 1f, 1f, 0.96f);

        /// <summary>根节点（铺满屏幕；无焦点层，不进 UiNav）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>是否显示中。</summary>
        public bool Visible
        {
            get { return _visible; }
        }

        /// <summary>
        /// 建准备层（父节点 = Canvas 根；本层在 HUD 之上、暂停层之上）。
        /// nav 非空时把两张卡的头像框注册成 <see cref="UiScreenId.Ready"/> 的可聚焦控件
        /// （<see cref="UiNavSpec.ReadyP1"/> / <see cref="UiNavSpec.ReadyP2"/>）并落一次显式导航。
        /// </summary>
        public void Build(RectTransform parent, UiNav nav = null)
        {
            _root = UiKit.NewRect("Ready", parent);
            UiKit.Stretch(_root);

            // UI-v2 换皮：整屏 `bg-prepare`（1920×1080 原图铺满）+ 一层很薄的暗幕（只压亮度，不压掉背景的图案）。
            _background = UiKit.NewImage("Bg", _root, FiveScreenArt.SoloBackground ?? UiSprites.BgPrepare, Color.white);
            UiKit.Stretch(_background.rectTransform);

            Image scrim = UiKit.NewImage("Scrim", _root, null, new Color(0.012f, 0.026f, 0.045f, 0.34f));
            UiKit.Stretch(scrim.rectTransform);
            scrim.raycastTarget = true;

            // 标题按人数换文案：「模式 单人 / 模式 双人」（Show 里还会按真实人数再写一次）。
            _title = UiKit.Bold(UiKit.NewText("Title", _root, UiTexts.ReadyModeTitle(1), 58,
                Color.Lerp(UiKit.Lime, UiKit.Cyan, 0.35f), TextAnchor.MiddleCenter));
            UiKit.Place(_title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -65f), new Vector2(900f, 78f));
            // 副标题下移 16px：40px 标题的行盒 92..144，副标题 160..184 —— 不再和大标题的降部叠在一起。
            _subtitle = UiKit.NewText("Subtitle", _root, ReadySubtitleText(), 25,
                new Color(0.80f, 0.92f, 0.98f, 0.85f), TextAnchor.MiddleCenter);
            UiKit.Place(_subtitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -146f), new Vector2(1400f, 36f));

            _cardsRoot = UiKit.NewRect("Cards", _root);
            UiKit.Stretch(_cardsRoot);

            _cards = new SlotCard[2];
            for (int i = 0; i < 2; i++) _cards[i] = BuildCard(i, nav);

            _hint = UiKit.NewText("Hint", _root, string.Empty, 21, new Color(0.78f, 0.92f, 0.98f, 0.9f), TextAnchor.MiddleCenter);
            UiKit.Place(_hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 53f), new Vector2(1300f, 32f));
            _hint.text = UiTexts.ReadyHint;

            if (nav != null) nav.Commit(UiScreenId.Ready);
            Hide();
        }

        private SlotCard BuildCard(int index, UiNav nav)
        {
            SlotCard c = new SlotCard();
            c.Root = UiKit.NewRect("Player" + (index + 1), _cardsRoot);

            // 结构修订（用户 2026-11-27）：卡上**只保留一层边框 = 取景框**。
            // 旧的 `panel-sub` 卡面板（Border + 内缩 3px 的 Inner）和卡顶自绘 Accent 线全部不再建：
            // 它们和取景框的边线在画面上叠成「两道横线」，而版式要的就是取景框那一层。
            // panel-sub 素材本身不换（取景框仍在用同一张图）。
            // 卡根节点只做排布容器，不再画任何底 / 描边。

            // ① 取景框（唯一的一层边框）：Snake2 `frame-ready-cyan`（焦点玩家）/ `frame-ready-blue`（其它），
            //    本轮接管，原来是 `panel-sub`；框比画面四周各大 FrameInset(8px)；
            //    画面 / 骨架的矩形 = 取景框内沿（宽高都由 CameraW/CameraH 推出），换框时不会漂。
            Image bezel = UiKit.NewImage("CameraFrame", c.Root, FiveScreenArt.FrameBlue ?? UiSprites.FrameReadyBlue, Color.white);
            bezel.type = Image.Type.Sliced;
            c.Bezel = bezel;
            if (bezel.sprite == null) Debug.LogWarning("[UI] 准备卡素材缺失：UI/Snake2/frame-ready-blue");
            Image viewBg = UiKit.NewImage("CameraBg", c.Root, null, new Color(0.03f, 0.06f, 0.10f, 1f));
            c.CameraBg = viewBg.rectTransform;
            viewBg.gameObject.AddComponent<ReadyAperture>();
            RectTransform view = UiKit.NewRect("Camera", c.Root);
            c.Camera = view.gameObject.AddComponent<RawImage>();
            view.gameObject.AddComponent<ReadyAperture>();
            // uvRect 与局内镜像框共用同一套算法（UiKit.ApplyCameraUv）：Android 的 SDK 原生纹理是 X/Y 双反，
            // 只翻 X 会变成「上下颠倒」；同时按 cover 裁切，保持相机画面比例、不压扁。
            // 框从 288x218（4:3 视口）换成竖版后，cover 从「上下裁」变成「左右裁」：4:3 的相机帧只留中间
            // 约 63% 宽（(420/500) / (4/3) = 0.630；改前的 385.2x420 是 0.688）。骨架用同一份 BaseUv 反算（JointToDisplay），
            // 所以点线跟着裁切一起动，仍然贴在人身上——这是换框后必须复核的那条链路。
            UiKit.ApplyCameraUv(c.Camera, CameraW / CameraH);
            c.BaseUv = c.Camera.uvRect;          // 聚焦窗口的基准（全画面 cover）
            c.Camera.color = Color.white;
            c.Camera.enabled = false;

            BuildSkeleton(c);

            // ② 框内底部压条 + 「请举手」（24px，中心距框底 60）+ 举手进度条（260×8，中心距框底 30）。
            //    压条高 96：画面上压出一层深色带，文字与细条不会被亮画面吃掉；
            //    三者都建在骨架之后 = 画在骨架之上（骨架只在画面里，不遮字）。
            Image band = UiKit.NewImage("StateBand", c.Root, null, new Color(0.008f, 0.024f, 0.043f, 0.62f));
            c.StateBand = band.rectTransform;
            bezel.rectTransform.SetAsLastSibling(); // lip above camera, skeleton and dark feedback strip

            c.State = UiKit.Bold(UiKit.NewText("State", c.Root, StateUnknown, StateSize, UiKit.TextMain,
                TextAnchor.MiddleCenter));

            // 进度条：260×8 胶囊（RoundSprite(4) = 半高圆角），轨道深蓝、填充亮绿
            Image track;
            c.Fill = UiKit.NewProgress("Progress", c.Root, new Color(0.09f, 0.18f, 0.26f, 0.92f), UiArt.TextAccent, out track);
            c.ProgressTrack = track.rectTransform;
            UiKit.SetProgress(c.Fill, 0f);

            // 「已就绪」标签：默认隐藏，准备完成时弹出（scale 0→1 + 旋转一圈）；位置在「请举手」上方，
            // 仍落在框内 —— 版式里框下方只有「玩家N」一行，没有第二个位置放它。
            RectTransform tagRoot = UiKit.NewRect("ReadyTag", c.Root);
            Image tagBg = UiKit.NewPanel("Bg", tagRoot, new Color(0.10f, 0.22f, 0.12f, 0.95f));
            UiKit.Stretch(tagBg.rectTransform);
            Image tagBorder = UiKit.NewPanel("Border", tagRoot, new Color(0.71f, 1f, 0.34f, 0.9f));
            UiKit.Stretch(tagBorder.rectTransform);
            Image tagInner = UiKit.NewImage("Inner", tagBorder.transform, null, new Color(0.10f, 0.22f, 0.12f, 0.98f));
            UiKit.Stretch(tagInner.rectTransform, 2f, 2f, 2f, 2f);
            c.ReadyLabel = UiKit.Bold(UiKit.NewText("Text", tagRoot, UiTexts.ReadyTag, 18, UiKit.Lime, TextAnchor.MiddleCenter));
            UiKit.Stretch(c.ReadyLabel.rectTransform);
            c.ReadyTag = tagRoot.gameObject;
            UiKit.SetActive(c.ReadyTag, false);

            // ③ 「玩家1 / 玩家2」仍为原文字节点，不建标签底。
            c.Tag = UiKit.Bold(UiKit.NewText("Tag", c.Root, index == 0 ? UiTexts.Player1Tag : UiTexts.Player2Tag,
                SeatSize, UiKit.Lime, TextAnchor.MiddleCenter));

            // ④ 仍最后建空头像位（Ø120），保持原遮盖层序。
            BuildAvatarFrame(c, index, 0f, nav);

            ApplyCardLayout(c, index, false);
            return c;
        }

        /// <summary>
        /// 头像位（Ø120，圆心压在取景框上边线正中）：**内容留空** —— 深底 + 青环（常态 2px / 焦点 3px）+ 圆形柔光。
        /// 整块挂一个 Button（targetGraphic = 深底圆）：遥控器 OK / 鼠标点击都走 <see cref="RequestSelectRole"/>。
        /// 焦点可视化**只在本类**：UiNav 给 Button 默认建的方形焦点光（btn-sq_focusglow）会在建完后摘掉，
        /// 描边 Outline 透明化；焦点落在这一格时由 <see cref="TickAvatarFocus"/> 把圆环换 3px + 提亮加柔光。
        /// 坐标：卡片原点是「卡顶中心」，所以头像框顶边 = top（本轮恒为 0）、圆心 = (0, top − 60) = 框上边线。
        /// </summary>
        private void BuildAvatarFrame(SlotCard c, int index, float top, UiNav nav)
        {
            c.AvatarRoot = UiKit.NewRect("Avatar", c.Root);
            UiKit.Place(c.AvatarRoot, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, top), new Vector2(AvatarSize, AvatarSize));

            // 圆形柔光：Ø168 的径向渐隐（UiKit.GlowSprite），常态很淡、焦点时提亮 —— 形状永远是圆，不会出方角
            float glowSize = AvatarSize + AvatarGlowPad * 2f;
            c.AvatarGlow = UiKit.NewImage("Glow", c.AvatarRoot, UiKit.GlowSprite(), AvatarGlowIdle);
            c.AvatarGlow.raycastTarget = false;
            UiKit.Place(c.AvatarGlow.rectTransform, AvatarCenter, AvatarCenter, Vector2.zero,
                new Vector2(glowSize, glowSize));

            // 圆形深底（空位的底色）：用 UiArt.ReadyAvatarBg（#101B2B），比原来的占位灰更深，青环更清楚
            c.AvatarBg = UiKit.NewImage("Bg", c.AvatarRoot, UiKit.CircleSprite(), UiArt.ReadyAvatarBg);
            c.AvatarBg.raycastTarget = true;
            UiKit.Place(c.AvatarBg.rectTransform, AvatarCenter, AvatarCenter, Vector2.zero,
                new Vector2(AvatarSize, AvatarSize));

            // 头像图节点保留但**永远为空**：不加载角色头像 / 默认头像（用户 2026-11-27 决定），
            // sprite = null、color.a = 0、不激活 —— dump 里能直接读到「无 sprite / alpha=0」。
            c.AvatarImage = UiKit.NewImage("Image", c.AvatarRoot, null, new Color(1f, 1f, 1f, 0f));
            c.AvatarImage.preserveAspect = true;
            c.AvatarImage.raycastTarget = false;
            UiKit.Place(c.AvatarImage.rectTransform, AvatarCenter, AvatarCenter, Vector2.zero,
                new Vector2(AvatarSize, AvatarSize));
            UiKit.SetActive(c.AvatarImage, false);

            // 青环：两枚程序化圆环（同一外径，环宽 2px / 3px），焦点时整枚替换 → 环宽实测 2 → 3px
            c.AvatarRingNormal = UiArt.RingSprite(Mathf.RoundToInt(AvatarSize), AvatarRingW);
            c.AvatarRingFocus = UiArt.RingSprite(Mathf.RoundToInt(AvatarSize), AvatarRingFocusW);
            c.AvatarRing = UiKit.NewImage("Ring", c.AvatarRoot, c.AvatarRingNormal, AvatarRingIdle);
            c.AvatarRing.raycastTarget = false;
            UiKit.Place(c.AvatarRing.rectTransform, AvatarCenter, AvatarCenter, Vector2.zero,
                new Vector2(AvatarSize, AvatarSize));

            // 头像框 = 按钮：OK（UiNav Submit）/ 鼠标点击同一条 onClick
            c.AvatarButton = c.AvatarRoot.gameObject.AddComponent<Button>();
            c.AvatarButton.targetGraphic = c.AvatarBg;
            c.AvatarButton.transition = Selectable.Transition.None;
            c.AvatarButton.navigation = UiKit.Focusable();
            c.AvatarFocused = false;
            int seat = index;
            c.AvatarButton.onClick.AddListener(delegate { RequestSelectRole(seat); });
            if (nav != null)
            {
                nav.BindButton(UiScreenId.Ready, index == 0 ? UiNavSpec.ReadyP1 : UiNavSpec.ReadyP2, c.AvatarButton);
            }

            // 摘掉 UiNav 的方形焦点光：`btn-sq_focusglow` 是给方形按钮的，套在圆头像上就是那个很扎眼的圆角方块；
            // 本类的圆形焦点反馈接管（圆环 2→3px + 柔光）。Outline 只是透明化 —— UiNav 仍会 toggle 它，
            // 但 effectColor 的 α=0，画不出来（不改 UiNav，其他屏幕的焦点表现完全不受影响）。
            Transform squareGlow = c.AvatarRoot.Find("FocusGlow");
            if (squareGlow != null) UnityEngine.Object.Destroy(squareGlow.gameObject);
            Outline navOutline = c.AvatarBg.GetComponent<Outline>();
            if (navOutline != null)
            {
                navOutline.effectColor = new Color(0f, 0f, 0f, 0f);
                navOutline.enabled = false;
            }
        }

        /// <summary>
        /// 头像位焦点反馈（每帧对每张可见卡）：焦点在 → 圆环 3px + 提亮 + 柔光；离开 → 回 2px 常态。
        /// 同时把按钮根节点的 localScale 按回 1：UiNav 对 Button 有 1.025 的焦点缩放，
        /// 而头像圆心必须严格留在取景框上边线上（用户版式「保持不动」）。
        /// </summary>
        private static void TickAvatarFocus(SlotCard c, bool soloCard)
        {
            if (c == null || c.AvatarRoot == null || c.AvatarRing == null) return;
            if (c.AvatarRoot.localScale != Vector3.one) c.AvatarRoot.localScale = Vector3.one;

            // 焦点玩家 = 遥控器焦点落在这一格头像上（UiNav 的选中对象）；单人局唯一那张卡恒算焦点玩家
            bool focused = IsAvatarFocused(c) || soloCard;
            // 取景框跟着换肤色：青 = 焦点玩家 / 蓝 = 非焦点玩家（两张素材就是这两种状态）。
            // 只在 sprite 真的不同时写，避免每帧走 Image.sprite 的 setter。
            Sprite wantFrame = focused ? (FiveScreenArt.FrameCyan ?? UiSprites.FrameReadyCyan)
                : (FiveScreenArt.FrameBlue ?? UiSprites.FrameReadyBlue);
            if (c.Bezel != null && c.Bezel.sprite != wantFrame) c.Bezel.sprite = wantFrame;
            if (focused == c.AvatarFocused) return;
            c.AvatarFocused = focused;
            c.AvatarRing.sprite = focused ? c.AvatarRingFocus : c.AvatarRingNormal;
            c.AvatarRing.color = focused ? AvatarRingFocus : AvatarRingIdle;
            if (c.AvatarGlow != null) c.AvatarGlow.color = focused ? AvatarGlowFocus : AvatarGlowIdle;
        }

        /// <summary>当前焦点是否在这一格头像框上（UiNav 的焦点都落到 EventSystem 的选中对象上）。</summary>
        private static bool IsAvatarFocused(SlotCard c)
        {
            if (c == null || c.AvatarButton == null) return false;
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            return es != null && es.currentSelectedGameObject == c.AvatarButton.gameObject;
        }

        /// <summary>
        /// 请求平台选角（头像框 OK / 点击）：**只发请求，不绑定** —— 真正的绑定发生在 RoleSelected 终态
        /// （<c>IdentityService.ConsumeNotifications → HandleRoleSelected</c>）。返回后本层每帧按
        /// <c>RoleOf(seat)</c> 刷新头像，不需要回调、也不会把"请求已受理"画成"已经是这个人"。
        /// excludeUserIds = 另一座位已占的 userId（同一个人不能坐两个座位）。
        /// </summary>
        public void RequestSelectRole(int seat)
        {
            if (_cards == null || seat < 0 || seat >= _cards.Length) return;
            RoleRef before = IdentityService.RoleOf(seat);
            long[] exclude = IdentityService.UsedUserIds(seat);
            bool accepted = IdentityService.RequestSelectRole(seat, exclude);
            SetHint(UiTexts.ReadyRoleHint(seat, accepted));
            Debug.Log("[Ready] P" + (seat + 1) + " 头像框 OK → 选角请求（排除 "
                + exclude.Length + " 个已占 userId）· 受理=" + accepted
                + " · 当前=" + (before == null ? "游客" : before.ToString())
                + " · 本轮头像位留空，不把选角结果画成头像");
        }

        /// <summary>
        /// 骨架图层：与摄像头画面同位置同尺寸，画在画面之上、卡片文字之下。
        /// 点 / 线在这里**一次建满**（12 点 + 10 线），之后每帧只改 position / sizeDelta / enabled —— 绝不 new。
        /// 外面挂 RectMask2D：骨架一旦算出界（贴边的人）也不会画到卡片文字上。
        /// </summary>
        private void BuildSkeleton(SlotCard c)
        {
            RectTransform overlay = UiKit.NewRect("Skeleton", c.Root);
            overlay.gameObject.AddComponent<RectMask2D>();
            c.Skeleton = overlay;

            // 先建线、后建点：UGUI 按子节点顺序绘制，点才会压在线上
            c.Bones = new Image[MaxBones];
            for (int i = 0; i < MaxBones; i++)
            {
                Image line = UiKit.NewImage("Bone" + i, overlay, UiKit.WhiteSprite(), BoneCyan);
                line.enabled = false;
                c.Bones[i] = line;
            }

            c.Joints = new Image[MaxJoints];
            for (int i = 0; i < MaxJoints; i++)
            {
                Image dot = UiKit.NewImage("Joint" + i, overlay, UiKit.CircleSprite(), JointWhite);
                dot.enabled = false;
                c.Joints[i] = dot;
            }
        }

        private void ApplyCardLayout(SlotCard c, int index, bool solo)
        {
            Rect frame = solo ? SoloFrame : (index == 0 ? DuoFrame1 : DuoFrame2);
            Rect inner = new Rect(frame.x + ViewInset, frame.y + ViewInset,
                frame.width - ViewInset * 2f, frame.height - ViewInset * 2f);
            Rect seat = solo ? new Rect(frame.center.x - CameraW * 0.5f, frame.yMax - FrameInset + GapCameraSeat, CameraW, 44f)
                : (index == 0 ? DuoTag1 : DuoTag2);
            // 保留空头像圆位、框内压条与举手反馈：上边避开副标题，双人反馈让开标签盒。
            float avatarY = frame.y - (solo ? 24f : 44f);
            float feedbackBottom = frame.yMax - (solo ? 18f : 36f);
            Vector2 origin = new Vector2(frame.x - PadX, avatarY);
            UiArt.PlaceScreen(c.Root, origin.x, origin.y, frame.width + PadX * 2f,
                Mathf.Max(frame.yMax, seat.yMax) - origin.y + PadBottom);
            PlaceInCard(c.Bezel.rectTransform, frame, origin);
            PlaceInCard(c.CameraBg, inner, origin);
            bool resized = c.Camera.rectTransform.sizeDelta != inner.size;
            PlaceInCard(c.Camera.rectTransform, inner, origin);
            PlaceInCard(c.Skeleton, inner, origin);
            PlaceInCard(c.StateBand, new Rect(frame.x + 18f, frame.yMax - 18f - BandH, frame.width - 36f, BandH), origin);
            PlaceInCard(c.State.rectTransform, new Rect(inner.x, feedbackBottom - StateInsetBottom - StateH * 0.5f,
                inner.width, StateH), origin);
            PlaceInCard(c.ProgressTrack, new Rect(frame.center.x - ProgressW * 0.5f,
                feedbackBottom - ProgressInsetBottom - ProgressH * 0.5f, ProgressW, ProgressH), origin);
            PlaceInCard((RectTransform)c.ReadyTag.transform, new Rect(frame.center.x - 84f,
                feedbackBottom - StateInsetBottom - StateH * 0.5f - 8f - ReadyTagH, 168f, ReadyTagH), origin);
            PlaceInCard(c.Tag.rectTransform, seat, origin);
            // 双人参考标签盒横跨框底；现有标签没有底壳，文字靠盒底避免框线穿字。
            c.Tag.alignment = solo ? TextAnchor.MiddleCenter : TextAnchor.LowerCenter;
            c.AvatarRoot.anchoredPosition = Vector2.zero;
            // 同一条原有 cover 路径按新矩形取宽高；不改方向、选人、投影或聚焦算法。
            if (resized) ApplyCameraTexture(c, c.Camera.texture, solo && c.Camera.texture == _sdkCameraFrame.Texture);
            UpdateViewSize(c);
        }

        private static void PlaceInCard(RectTransform rect, Rect screen, Vector2 origin)
        {
            UiArt.PlaceScreen(rect, screen.x - origin.x, screen.y - origin.y, screen.width, screen.height);
        }

        // ------------------------------------------------------------------
        // 对外（全部由 UiRoot / BootFlow 驱动）
        // ------------------------------------------------------------------

        /// <summary>显示准备层（playerCount = 1 / 2；重新滑入并清空上一轮的状态）。</summary>
        public void Show(int playerCount)
        {
            _playerCount = playerCount >= 2 ? 2 : 1;
            // 第一次（启动六步结束）滑入；暂停恢复时不重播滑入动画（直接到位，避免画面抖一下）
            _slide = _hasShown ? SlideSec : 0f;
            _hasShown = true;
            _visible = true;
            _focusLogTimer = 0f;          // 每次进准备阶段重新计时：1s 后出第一行 [Ready]
            _dupFocusWarned = false;
            UiKit.SetActive(_root, true);

            for (int i = 0; i < _cards.Length; i++)
            {
                SlotCard c = _cards[i];
                bool on = i < _playerCount;
                UiKit.SetActive(c.Root, on);
                if (!on) continue;
                ApplyCardLayout(c, i, _playerCount == 1);
            }

            for (int i = 0; i < _cards.Length; i++) ResetCard(_cards[i]);
            // UI-v2：大标题按人数写「模式 单人 / 模式 双人」（第 3/4 屏的口径）。
            if (_title != null) _title.text = UiTexts.ReadyModeTitle(_playerCount);
            if (_subtitle != null) _subtitle.text = ReadySubtitleText(_playerCount);
            if (_background != null) _background.sprite = (_playerCount == 1 ? FiveScreenArt.SoloBackground : FiveScreenArt.DuoBackground) ?? UiSprites.BgPrepare;
            _hint.text = UiTexts.ReadyHint;
            ApplySlide();
        }

        /// <summary>隐藏准备层（开局 / 取消 / 回标题）。</summary>
        public void Hide()
        {
            _visible = false;
            if (_root != null) UiKit.SetActive(_root, false);
        }

        /// <summary>
        /// 写入一个槽位的准备状态（每帧由 BootFlow 推；值不变时不重绘文字）。
        /// 状态链（新流程）：「未识别 → 请举手（识别到可信候选，进度条开始走）→
        /// 进度条满 → PoseBinder 写绑定 → 已就绪」，四个状态见 <see cref="StateText"/>：
        ///   ready = PoseDebug.RaiseConfirmed（举手满 Pose.RaiseHoldSec），bound = PoseBinder.BoundId ≥ 0，
        ///   seen = PoseDebug.Seen，fill01 = PoseRaiseHold.Fill(RaiseTimerSec, RaiseHoldSec)（松手会回退）。
        /// </summary>
        public void SetSlot(int index, bool seen, bool bound, bool ready, float fill01)
        {
            if (_cards == null || index < 0 || index >= _cards.Length) return;
            SlotCard c = _cards[index];
            if (c == null) return;

            c.Seen = seen;
            c.Bound = bound;
            c.Ready = ready;
            c.FillValue = fill01;
            UiKit.SetProgress(c.Fill, fill01);

            string text = StateText(seen, bound, ready);
            if (c.State.text != text)
            {
                c.State.text = text;
                c.State.color = ready ? UiKit.Lime : (bound ? UiKit.TextMain : TagDim);
            }

            if (ready && !c.WasReady)
            {
                c.Pop = 0f;
                UiKit.SetActive(c.ReadyTag, true);
            }
            else if (!ready && c.WasReady)
            {
                UiKit.SetActive(c.ReadyTag, false);
            }
            c.WasReady = ready;
        }

        /// <summary>底部一行提示（锁定 / 丢骨骼 / 请站位这类玩家看得懂的话）。</summary>
        public void SetHint(string text)
        {
            if (_hint != null && !string.IsNullOrEmpty(text)) _hint.text = text;
        }

        /// <summary>把摄像头画面挂到对应玩家的卡片上（null = 回深色占位）。</summary>
        public void SetCameraTexture(int index, Texture texture)
        {
            if (_cards == null || index < 0 || index >= _cards.Length) return;
            ApplyCameraTexture(_cards[index], texture, _playerCount == 1 && _sdkCameraFrame.Texture == texture);
        }

        /// <summary>把纹理写进一张卡（含 cover 口径的 uvRect 重算；换纹理 = 新的聚焦基准）。</summary>
        private static void ApplyCameraTexture(SlotCard c, Texture texture, bool allowPreview)
        {
            if (c == null || c.Camera == null) return;
            c.Camera.enabled = allowPreview && texture != null;
            c.Camera.texture = texture;
            // 纹理一换（首帧 / 分辨率变化）就重算一次 uvRect：保比例 + 平台方向，不每帧重算。
            float aspect = CameraW / CameraH;
            RectTransform rt = c.Camera.rectTransform;
            if (rt != null && rt.rect.height > 1f && rt.rect.width > 1f) aspect = rt.rect.width / rt.rect.height;
            UiKit.ApplyCameraUv(c.Camera, aspect);
            c.BaseUv = c.Camera.uvRect;      // 换纹理 = 新的全画面基准，聚焦窗口按它重算
            c.HasWindow = false;
        }

        internal int PreviewMask()
        {
            if (_sdkCameraFrame.Texture == null || _cards == null) return 0;
            ResolveFocusIds();
            int mask = 0;
            for (int i = 0; i < _playerCount; i++)
            {
                SlotCard c = _cards[i];
                if (c == null || c.FocusId < 0 || c.Camera.texture != _sdkCameraFrame.Texture) continue;
                UpdateViewSize(c);
                PoseDebug pose = ReadyPoseFeed.At(i);
                Rect window;
                float lo, hi;
                if (_playerCount == 1 || TrySeatWindow(i, c, pose, out window, out lo, out hi)) mask |= 1 << i;
            }
            return mask;
        }

        /// <summary>
        /// 每帧：滑入 + 聚焦窗口（低通 → uvRect）+ 骨架 + 「已就绪」弹出（只在显示时由 UiRoot 调用）。
        /// 一个卡只读自己那一格 PoseDebug（<see cref="ReadyPoseFeed"/> 按下标取），双人时不会串人。
        /// </summary>
        public void Tick(float realDt)
        {
            if (!_visible || _root == null) return;
            if (realDt < 0f) realDt = 0f;

            if (_slide < SlideSec)
            {
                _slide += realDt;
                if (_slide > SlideSec) _slide = SlideSec;
                ApplySlide();
            }

            // 先定「这一帧每张卡画谁」：已绑定优先，未绑定的卡用当前候选；同一个 id 一帧只给一张卡
            ResolveFocusIds();

            for (int i = 0; i < _cards.Length; i++)
            {
                SlotCard c = _cards[i];
                if (c == null || c.Root == null) continue;
                if (!c.Root.gameObject.activeSelf) continue;

                UpdateViewSize(c);
                TickAvatarFocus(c, _playerCount == 1 && i == 0);
                PoseDebug pose = ReadyPoseFeed.At(i);
                if (_playerCount == 2) TickSeatFocus(i, c, pose, realDt);
                else TickFocus(c, pose, realDt);
                DrawSkeleton(c, pose);
                TickReadyPop(c, realDt);
            }

            TickFocusLog(realDt);
        }

        // ------------------------------------------------------------------
        // 镜头聚焦
        // ------------------------------------------------------------------

        /// <summary>
        /// 算这一帧的目标窗口（显示归一化）。false = 该卡应显示全画面（未识别到人 / 点数不够）。
        /// 步骤：7 个关键点（头 / 双肩 / 双腕 / 双髋）求 bbox → 每边外扩 25% → 补成**正方形**（见下）→ 平移进可见范围。
        /// 为什么"正方形"就是不拉伸：显示坐标是「当前可见画面」的归一化值（1.0 x = 画面宽、1.0 y = 画面高），
        /// 而可见画面本身已经是 cover 后的画布宽高比（420:500），所以正方形窗口 = 与画布同比 = 画面不会被拉伸。
        /// </summary>
        private static bool TryFocusWindow(SlotCard c, PoseDebug pose, out float x0, out float y0, out float x1, out float y1)
        {
            x0 = 0f;
            y0 = 0f;
            x1 = 1f;
            y1 = 1f;
            // 需求：本帧这张卡认到人就聚焦 —— **未绑定也算**（用当前候选的 bbox），只有"没认到人"才回全画面。
            // FocusId 由 ResolveFocusIds 每帧算好：已绑定 = 绑定 id，未绑定 = 当前候选，-1 = 未识别 / 两卡同人兜底。
            if (c.FocusId < 0 || !pose.Seen || pose.Landmarks == null) return false;

            float minX = float.MaxValue;
            float minY = float.MaxValue;
            float maxX = float.MinValue;
            float maxY = float.MinValue;
            int used = 0;
            for (int i = 0; i < BboxJoint.Length; i++)
            {
                float dx;
                float dy;
                if (!JointToDisplay(c, pose, BboxJoint[i], out dx, out dy)) continue;
                // 画面里看不见的关节不参与取景：人贴边站位 / 张臂时，画面外的腕点会把 bbox 撑得比画面还宽，
                // 取景窗口于是被夹回 1.0 = 全画面 —— 那正是"两张卡都看全画面、里面是同一个人"的老毛病。
                // 只统计落在可见窗口 [0,1]² 里的关节（边界留 2% 容差防抖），卡片才会真的收到这个人身上。
                if (dx < -0.02f || dx > 1.02f || dy < -0.02f || dy > 1.02f) continue;
                if (dx < 0f) dx = 0f;
                if (dx > 1f) dx = 1f;
                if (dy < 0f) dy = 0f;
                if (dy > 1f) dy = 1f;
                if (dx < minX) minX = dx;
                if (dx > maxX) maxX = dx;
                if (dy < minY) minY = dy;
                if (dy > maxY) maxY = dy;
                used++;
            }
            // 少于 4 个点说明这一帧的骨架（在可见范围内）不完整：宁可给全画面，也别把镜头怼到一条胳膊上
            if (used < 4) return false;

            float w = maxX - minX;
            float h = maxY - minY;
            if (w <= 1e-4f || h <= 1e-4f) return false;

            // 外扩 25% 边距：左右各加 25% 宽、上下各加 25% 高（bbox 变成 1.5 倍，人不会顶到卡片边缘）
            minX -= w * FocusPadRatio;
            maxX += w * FocusPadRatio;
            minY -= h * FocusPadRatio;
            maxY += h * FocusPadRatio;

            float side = Mathf.Max(maxX - minX, maxY - minY);
            if (side < FocusMinSide) side = FocusMinSide;
            if (side > 1f) side = 1f;

            float centerX = (minX + maxX) * 0.5f;
            float centerY = (minY + maxY) * 0.5f;
            // 先按 bbox 中心放；放不下就整体平移进 [0,1]（宁可不居中，也不裁掉玩家的关节）
            x0 = ClampWindowStart(centerX - side * 0.5f, side);
            y0 = ClampWindowStart(centerY - side * 0.5f, side);
            x1 = x0 + side;
            y1 = y0 + side;
            return true;
        }

        /// <summary>把窗口起点夹进 [0, 1-side]（side ≥ 1 时只能是 0 = 全画面）。</summary>
        private static float ClampWindowStart(float start, float side)
        {
            float maxStart = 1f - side;
            if (maxStart <= 0f) return 0f;
            if (start < 0f) return 0f;
            if (start > maxStart) return maxStart;
            return start;
        }

        /// <summary>逐帧推进窗口：目标 → 一阶低通 → 写进 RawImage.uvRect。</summary>
        private void TickFocus(SlotCard c, PoseDebug pose, float realDt)
        {
            float x0;
            float y0;
            float x1;
            float y1;
            if (!TryFocusWindow(c, pose, out x0, out y0, out x1, out y1))
            {
                // 未绑定 / 没检测到：回到全画面
                x0 = 0f;
                y0 = 0f;
                x1 = 1f;
                y1 = 1f;
            }

            if (!c.HasWindow)
            {
                // 第一帧（刚显示 / 刚换纹理）直接落到目标，不从全画面慢慢推
                c.WinX0 = x0;
                c.WinY0 = y0;
                c.WinX1 = x1;
                c.WinY1 = y1;
                c.HasWindow = true;
            }
            else
            {
                // 一阶低通：alpha = 1 - exp(-2π·fc·dt)。10Hz @60fps ≈ 0.65，
                // 真人站立时 1~2px 的关节抖动会被压掉，蹲下 / 走开时窗口仍然跟得上（0.2s 内收敛）。
                float alpha = 1f - Mathf.Exp(-6.2831853f * FocusLowPassHz * realDt);
                alpha = Mathf.Clamp01(alpha);
                if (alpha > 0f)
                {
                    c.WinX0 += (x0 - c.WinX0) * alpha;
                    c.WinY0 += (y0 - c.WinY0) * alpha;
                    c.WinX1 += (x1 - c.WinX1) * alpha;
                    c.WinY1 += (y1 - c.WinY1) * alpha;
                }
            }

            ApplyFocusUv(c, c.BaseUv);
        }

        /// <summary>
        /// 把窗口写进 <c>RawImage.uvRect</c>。基准是全画面 uvRect（<see cref="SlotCard.BaseUv"/>），
        /// 窗口只在它上面做线性缩放 + 平移 —— cover 的裁切比例与平台方向（Android 的 X/Y 双翻）**全部由基准继承**，
        /// 所以这里的 y 只按「窗口上边 / 下边」换算：
        ///   u(x) = base.x + x·base.width，v(y) = base.y + (1-y)·base.height（y 是可见画面从上往下的 0..1）。
        /// 全画面时 x0=0,x1=1,y0=0,y1=1，算出结果与 ApplyCameraUv 完全一致（聚焦是它的严格推广）。
        /// </summary>
        private static void ApplyFocusUv(SlotCard c, Rect baseUv)
        {
            if (c.Camera == null) return;
            float x0 = Mathf.Clamp01(c.WinX0);
            float y0 = Mathf.Clamp01(c.WinY0);
            float x1 = Mathf.Clamp01(c.WinX1);
            float y1 = Mathf.Clamp01(c.WinY1);
            if (x1 - x0 < 1e-3f || y1 - y0 < 1e-3f) return;

            float ux = baseUv.x + x0 * baseUv.width;
            float uw = (x1 - x0) * baseUv.width;         // 保留基准的符号（Android 负高同理）
            float vy = baseUv.y + (1f - y1) * baseUv.height;
            float vh = (y1 - y0) * baseUv.height;

            // 已经收敛在同一个窗口就别写：uvRect 变化会重建 UGUI 网格，站定时不该每帧重建
            Rect prev = c.Camera.uvRect;
            if (Mathf.Abs(prev.x - ux) < FocusUvEpsilon
                && Mathf.Abs(prev.y - vy) < FocusUvEpsilon
                && Mathf.Abs(prev.width - uw) < FocusUvEpsilon
                && Mathf.Abs(prev.height - vh) < FocusUvEpsilon)
            {
                return;
            }
            c.Camera.uvRect = new Rect(ux, vy, uw, vh);
        }

        // ------------------------------------------------------------------
        // 每帧「这张卡画谁」+ 1Hz 真机核对日志
        // ------------------------------------------------------------------

        /// <summary>
        /// 定这一帧每张卡画谁：**已绑定优先**（绑定是承诺），其次**未绑定的卡用本帧候选**
        /// （PoseDebug.PersonId = PoseBinder 本帧采用的人；Locking / await-raise 阶段就是候选）。
        /// 同一个 id 一帧只给一张卡：PoseBinder.ClaimOwner 已经从选人侧保证两个槽位不会认到同一个人，
        /// 这里再兜一道显示层的闸 —— 万一真重了，后分到的那张卡退回全画面并按「未识别」记录，
        /// **绝不两张取景框怼同一个人**。
        /// </summary>
        private void ResolveFocusIds()
        {
            int taken = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < _cards.Length; i++)
                {
                    SlotCard c = _cards[i];
                    if (c == null || c.Root == null) continue;
                    if (!c.Root.gameObject.activeSelf) continue;
                    if ((pass == 0) != c.Bound) continue;     // pass0 = 已绑定，pass1 = 未绑定（候选）

                    int id = FocusIdentity(ReadyPoseFeed.At(i));
                    if (id >= 0 && IdTaken(id, taken))
                    {
                        if (!_dupFocusWarned)
                        {
                            _dupFocusWarned = true;
                            Debug.LogWarning("[Ready] 两个槽位认到同一个人 id=" + id
                                + " → 槽位" + i + " 这张卡退回全画面（未识别）：两张卡的 id 必须不同");
                        }
                        id = -1;
                    }
                    c.FocusId = id;
                    if (id >= 0 && taken < _frameIds.Length) _frameIds[taken++] = id;
                }
            }
        }

        /// <summary>这一格姿态属于哪个 track id（-1 = 本帧没认到人 / 骨架不完整，不能拿来做 bbox）。</summary>
        private static int FocusIdentity(PoseDebug pose)
        {
            if (!pose.Seen || pose.Landmarks == null) return -1;
            return pose.PersonId;
        }

        /// <summary>这个 id 是不是已经被本帧前面的卡占掉了。</summary>
        private bool IdTaken(int id, int taken)
        {
            for (int k = 0; k < taken && k < _frameIds.Length; k++)
            {
                if (_frameIds[k] == id) return true;
            }
            return false;
        }

        /// <summary>
        /// 1 Hz 一行真机核对日志（两卡同一帧、同一行）：
        ///   [Ready] slot0 id=1 focus=0.52x0.52 slot1 id=-1（未识别）
        /// id = 这张卡本帧画的人（**未绑定 = 当前候选**，已绑定 = 绑定 id，-1 = 未识别）；
        /// focus = 取景框占可见画面的宽 x 高（1.00x1.00 = 全画面，越小越近）。
        /// 验收口径：同一行里两个 id 必须不同（或后一个是 -1）—— 未识别的那张不会也怼到同一个人身上。
        /// </summary>
        private void TickFocusLog(float realDt)
        {
            _focusLogTimer += realDt;
            if (_focusLogTimer < FocusLogSec) return;
            _focusLogTimer = 0f;

            string line = "[Ready]";
            for (int i = 0; i < _cards.Length; i++)
            {
                SlotCard c = _cards[i];
                if (c == null || c.Root == null || !c.Root.gameObject.activeSelf) continue;
                if (c.FocusId >= 0)
                {
                    float w = Mathf.Abs(c.WinX1 - c.WinX0);
                    float h = Mathf.Abs(c.WinY1 - c.WinY0);
                    line += " slot" + i + " id=" + c.FocusId
                        + " focus=" + LogFloat(w) + "x" + LogFloat(h);
                }
                else
                {
                    line += " slot" + i + " id=-1（未识别）";
                }
            }
            Debug.Log(line);
        }

        /// <summary>日志里的两位小数（InvariantCulture：真机日志不受系统区域设置影响）。</summary>
        private static string LogFloat(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
            return v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------
        // 骨架叠加
        // ------------------------------------------------------------------

        /// <summary>
        /// 关节（相机帧镜像后像素坐标）→ 显示归一化（0 = 可见画面左/上）：
        /// x 走 cover 的左右裁切，y 走上下裁切；与 MirrorPanel.MapPoint 同一套口径。
        /// 未检出的关节在 PosePersonFrame.Joints 里是 (0,0) 哨兵值（不是 NaN），这里一并挡掉。
        /// </summary>
        private static bool JointToDisplay(SlotCard c, PoseDebug pose, int joint, out float dx, out float dy)
        {
            dx = 0f;
            dy = 0f;
            Vector2[] landmarks = pose.Landmarks;
            if (landmarks == null || joint < 0 || joint >= landmarks.Length) return false;

            Vector2 px = landmarks[joint];
            if (float.IsNaN(px.x) || float.IsNaN(px.y)) return false;
            if (float.IsInfinity(px.x) || float.IsInfinity(px.y)) return false;
            if (px.x == 0f && px.y == 0f) return false;

            int fw = pose.FrameWidth > 0 ? pose.FrameWidth : GameConfig.Pose.CamWidth;
            int fh = pose.FrameHeight > 0 ? pose.FrameHeight : GameConfig.Pose.CamHeight;
            if (fw <= 0 || fh <= 0) return false;

            float jx = px.x / fw;
            float jy = px.y / fh;
            if (jx < -0.25f || jx > 1.25f || jy < -0.25f || jy > 1.25f) return false;

            if (c.FullFrameCoordinates)
            {
                dx = jx;
                dy = jy;
                return true;
            }

            float cropW = Mathf.Abs(c.BaseUv.width);
            float cropH = Mathf.Abs(c.BaseUv.height);
            if (cropW <= 1e-4f || cropH <= 1e-4f) return false;
            float cropX = (1f - cropW) * 0.5f;
            float cropY = (1f - cropH) * 0.5f;

            dx = (jx - cropX) / cropW;
            dy = (jy - cropY) / cropH;
            return true;
        }

        /// <summary>关节 → 卡片画面内的像素（左上原点）；落在当前窗口之外的点不画（遮挡卡片文字）。</summary>
        private static bool JointToCardPx(SlotCard c, PoseDebug pose, int joint, out Vector2 px)
        {
            px = Vector2.zero;
            float dx;
            float dy;
            if (!JointToDisplay(c, pose, joint, out dx, out dy)) return false;

            float spanX = c.WinX1 - c.WinX0;
            float spanY = c.WinY1 - c.WinY0;
            if (spanX <= 1e-4f || spanY <= 1e-4f) return false;

            float sx = (dx - c.WinX0) / spanX;
            float sy = (dy - c.WinY0) / spanY;
            if (sx < -0.02f || sx > 1.02f || sy < -0.02f || sy > 1.02f) return false;

            px = new Vector2(sx * c.ViewW, sy * c.ViewH);
            return true;
        }

        /// <summary>
        /// 画这一帧的骨架：10 个点（头 / 颈 / 双肩 / 双肘 / 双腕 / 双髋）+ 9 条线（肩-肘-腕、肩-颈-头、肩-髋）。
        /// 点线都来自 Build 时建好的池子，这里只改坐标 / 尺寸 / enabled，点数是固定的，不新建任何对象。
        /// </summary>
        private void DrawSkeleton(SlotCard c, PoseDebug pose)
        {
            bool show = c.Bound && pose.Seen && pose.Landmarks != null
                && (_playerCount != 2 || (c.FocusId >= 0 && c.Camera.enabled));

            for (int i = 0; i < MaxJoints; i++) _pointOk[i] = false;
            if (show)
            {
                for (int i = 0; i < JointCount; i++)
                {
                    int joint = PointJoint[i];
                    if (joint < 0) continue;
                    Vector2 px;
                    if (JointToCardPx(c, pose, joint, out px))
                    {
                        _pointPx[i] = px;
                        _pointOk[i] = true;
                    }
                }
                // 颈点 = 双肩中点（不是 pose.Neck：直接取画出来的那两个点，脖子永远落在肩线正中）
                if (_pointOk[JointLeftShoulder] && _pointOk[JointRightShoulder])
                {
                    _pointPx[JointNeck] = (_pointPx[JointLeftShoulder] + _pointPx[JointRightShoulder]) * 0.5f;
                    _pointOk[JointNeck] = true;
                }
            }

            Color boneColor = BoneColor(c);
            Color jointColor = c.Ready ? UiKit.Lime : JointWhite;

            for (int i = 0; i < MaxJoints; i++)
            {
                Image dot = c.Joints[i];
                if (dot == null) continue;
                if (i < JointCount && _pointOk[i])
                {
                    dot.enabled = true;
                    dot.color = jointColor;
                    RectTransform rt = dot.rectTransform;
                    rt.anchorMin = new Vector2(0.5f, 0.5f);
                    rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = new Vector2(c.JointSize, c.JointSize);
                    rt.anchoredPosition = ToLocal(_pointPx[i], c.ViewW, c.ViewH);
                }
                else if (dot.enabled)
                {
                    dot.enabled = false;
                }
            }

            for (int i = 0; i < MaxBones; i++)
            {
                Image line = c.Bones[i];
                if (line == null) continue;
                bool draw = false;
                if (i < BoneCount)
                {
                    int a = BoneFrom[i];
                    int b = BoneTo[i];
                    draw = _pointOk[a] && _pointOk[b];
                    if (draw && !PlaceBone(line, ToLocal(_pointPx[a], c.ViewW, c.ViewH), ToLocal(_pointPx[b], c.ViewW, c.ViewH), c.BoneThickness, boneColor))
                    {
                        draw = false;
                    }
                }
                if (!draw && line.enabled) line.enabled = false;
            }
        }

        /// <summary>骨架当前该用的颜色：已就绪 = 亮绿（跟卡片一致），已绑定 = 亮青，其余 = 白。</summary>
        private static Color BoneColor(SlotCard c)
        {
            if (c.Ready) return UiKit.Lime;
            if (c.Bound) return BoneCyan;
            return BoneWhite;
        }

        /// <summary>卡片画面内的像素（左上原点）→ 骨架层局部坐标（层中心为原点、y 向上）。</summary>
        private static Vector2 ToLocal(Vector2 px, float viewW, float viewH)
        {
            return new Vector2(px.x - viewW * 0.5f, viewH * 0.5f - px.y);
        }

        /// <summary>把一条线放到 a→b 上（长度 / 角度 / 粗细），返回 false = 太短不画。</summary>
        private static bool PlaceBone(Image line, Vector2 a, Vector2 b, float thickness, Color color)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 1f) return false;
            line.enabled = true;
            line.color = color;
            RectTransform rt = line.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = a + d * 0.5f;
            rt.sizeDelta = new Vector2(len, thickness);
            rt.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            return true;
        }

        /// <summary>线宽 / 点径按镜头框宽度缩放（基准仍是 288 宽：线 2px、点 6px；现在 420 宽 → 线 2.9px、点 8.8px）。</summary>
        private static void UpdateViewSize(SlotCard c)
        {
            float w = CameraW;
            float h = CameraH;
            if (c.Camera != null)
            {
                Rect r = c.Camera.rectTransform.rect;
                if (r.width > 1f) w = r.width;
                if (r.height > 1f) h = r.height;
            }
            c.ViewW = w;
            c.ViewH = h;
            float scale = w / SizeRefWidth;
            c.BoneThickness = Mathf.Max(1f, BoneThicknessRef * scale);
            c.JointSize = Mathf.Max(3f, JointSizeRef * scale);
        }

        // ------------------------------------------------------------------
        // 内部
        // ------------------------------------------------------------------

        /// <summary>
        /// 准备层副标题：把手举保持时长直接写进文案，值来自 GameConfig.Pose.RaiseHoldSec
        /// —— 与卡片进度条、PoseBinder 的绑定闸门是同一个常量，改常量文案自动跟着变。
        /// </summary>
        private static string ReadySubtitleText(int playerCount = 1)
        {
            return (playerCount == 2 ? "玩家1站镜像左侧、玩家2站镜像右侧 · 举起一只手保持 " : "站到画面中间 · 举起一只手保持 ")
                + GameConfig.Pose.RaiseHoldSec.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                + " 秒（进度条满才锁定骨骼）";
        }

        /// <summary>
        /// 准备状态文案：只在四个真实状态之间切换，来源是 PoseBinder + PoseDebug，没有假进度。
        ///   已就绪   ← PoseDebug.RaiseConfirmed（举手保持满 Pose.RaiseHoldSec = 进度条 100%）
        ///   已锁定   ← PoseBinder.BoundId ≥ 0（这个人已经被认下；此时松手，条会往回退）
        ///   请举手   ← 本帧有这个槽位的可信骨架（PoseDebug.Seen），但还没绑定 —— 新流程里
        ///              识别到人只是**候选**，要举满 1.5s 进度条才写绑定
        ///   未识别   ← 本帧 PoseDebug.Seen == false（画面里没有属于这个槽位的人；2P 只有一个人时另一个槽位就是它）
        /// </summary>
        private static string StateText(bool seen, bool bound, bool ready)
        {
            if (ready) return StateReady;
            if (bound) return StateLocked;
            if (seen) return StateRaise;
            return StateUnknown;
        }

        /// <summary>「已就绪」标签的弹出（scale 0→1 + 旋转一圈，0.3s OutBack）。</summary>
        private void TickReadyPop(SlotCard c, float realDt)
        {
            if (c.ReadyTag == null || !c.ReadyTag.activeSelf) return;
            if (c.Pop >= PopSec) return;
            c.Pop += realDt;
            float t = c.Pop >= PopSec ? 1f : c.Pop / PopSec;
            float eased = EaseOutBack(t);
            c.ReadyTag.transform.localScale = new Vector3(eased, eased, 1f);
            c.ReadyTag.transform.localRotation = Quaternion.Euler(0f, 0f, -360f * (1f - t));
        }

        private void ResetCard(SlotCard c)
        {
            if (c == null) return;
            c.Seen = false;
            c.Bound = false;
            c.Ready = false;
            c.WasReady = false;
            c.FocusId = -1;
            c.FullFrameCoordinates = _playerCount == 2;
            c.Pop = PopSec;
            c.FillValue = 0f;
            // 聚焦窗口回全画面（换一局 / 重开准备层时不该接着上一张卡的镜头）
            c.HasWindow = false;
            c.WinX0 = 0f;
            c.WinY0 = 0f;
            c.WinX1 = 1f;
            c.WinY1 = 1f;
            if (c.Camera != null)
            {
                c.Camera.uvRect = c.BaseUv;
                c.Camera.enabled = _playerCount == 1 && c.Camera.texture != null;
            }
            HideSkeleton(c);
            if (c.Fill != null) UiKit.SetProgress(c.Fill, 0f);
            if (c.State != null)
            {
                c.State.text = StateUnknown;
                c.State.color = TagDim;
            }
            // 头像位回空（深底 + 2px 常态青环 + 常态柔光）：头像图永远无 sprite、α0、不激活
            c.AvatarFocused = false;
            if (c.AvatarRoot != null) c.AvatarRoot.localScale = Vector3.one;
            if (c.AvatarImage != null)
            {
                c.AvatarImage.sprite = null;
                c.AvatarImage.color = new Color(1f, 1f, 1f, 0f);
                UiKit.SetActive(c.AvatarImage, false);
            }
            if (c.AvatarBg != null) c.AvatarBg.color = UiArt.ReadyAvatarBg;
            if (c.AvatarRing != null)
            {
                c.AvatarRing.sprite = c.AvatarRingNormal;
                c.AvatarRing.color = AvatarRingIdle;
            }
            if (c.AvatarGlow != null) c.AvatarGlow.color = AvatarGlowIdle;
            if (c.ReadyTag != null)
            {
                UiKit.SetActive(c.ReadyTag, false);
                c.ReadyTag.transform.localScale = Vector3.one;
                c.ReadyTag.transform.localRotation = Quaternion.identity;
            }
        }

        /// <summary>藏掉整副骨架（点 + 线）。重置 / 没绑定时走这里，保持"不画假骨架"。</summary>
        private void HideSkeleton(SlotCard c)
        {
            if (c == null) return;
            if (c.Joints != null)
            {
                for (int i = 0; i < c.Joints.Length; i++)
                {
                    if (c.Joints[i] != null) c.Joints[i].enabled = false;
                }
            }
            if (c.Bones != null)
            {
                for (int i = 0; i < c.Bones.Length; i++)
                {
                    if (c.Bones[i] != null) c.Bones[i].enabled = false;
                }
            }
        }

        private void ApplySlide()
        {
            if (_cardsRoot == null) return;
            float t = SlideSec <= 0.0001f ? 1f : _slide / SlideSec;
            float eased = EaseOutQuad(t);
            // 从屏幕下方 900 进来（0.3s，OutQuad）——与参照项目 findPlayerRootOpenPosY=1400 → 0 的手法一致。
            // 卡变高到 753.6 之后，起点要 ≤ -868 才藏得住整张卡（见 SlideFromY）。
            _cardsRoot.anchoredPosition = new Vector2(0f, SlideFromY * (1f - eased));
        }

        private static float EaseOutQuad(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            return 1f - (1f - t) * (1f - t);
        }

        private static float EaseOutBack(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float p = t - 1f;
            return 1f + c3 * p * p * p + c1 * p * p;
        }
    }
}
