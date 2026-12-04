using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Audio;
using PoseSnake.Config;
using PoseSnake.Input;

namespace PoseSnake.UI
{
    /// <summary>
    /// 镜头框（摄像头画面 + 上半身骨架 + LIVE 呼吸点 + 1P/2P 徽标 + 速度倍率条 + 举手准备进度）。
    /// 玩法职责：把「识别到底有没有在工作」直接画给玩家看，同时是「点一下展开局内信息」的热区。
    /// 线框图版：**竖版 168×245（单人）/ 140×204（双人）** 贴在左上角 (0,0)，宽高比 0.6859 ——
    /// 与准备界面那张镜头卡同一档比例（428×624×0.9 = 385.2×561.6 → 0.68590），局内不再是 16:9 横条。
    /// **无边框、无底图、无外边距** —— 画面直接铺满整块 rect（骨架坐标同步按新尺寸换算），
    /// 没有画面时才是灰色占位 +「摄像头未就绪」。
    /// **四边内 6% 渐隐**（实现见 <see cref="UiKit.EdgeFadeSprite"/>）：聚焦窗口是矩形 uvRect 裁切，两个人靠得近时
    /// 另一个人会出现在窗口边缘、被硬切成半截；这里用一张四边 alpha 渐隐的贴图把画面在框边淡出到
    /// 竞技场底色，框边因此没有硬切痕（不压暗中心、不加描边、不新增 shader）。
    /// 由 <see cref="HudView"/> 按 <see cref="HudLayout"/> 传尺寸；
    /// 画面本身由 SDK / Boot 通过 SetCameraTexture 注入，绝不假装有画面。
    /// 骨架坐标来自 PoseDebug.Landmarks（已是镜像后的相机像素坐标），
    /// 这里按 object-fit: cover 的同一套映射铺进框里（对应 pose.js 的 drawSkeleton）。
    /// **始终只看自己（单人也聚焦）**：<see cref="SetFocus"/> 打开后，uvRect 收到该槽位绑定玩家的
    /// **上半身** bbox（鼻 / 双肩 / 双肘 / 双腕 + 颈点，外扩 25%、正方形窗口、10Hz 低通、越界只平移），
    /// 未绑定 / 本帧没检测到 → 回全画面（降级，绝不黑屏）。
    /// 窗口是在 <see cref="UiKit.ApplyCameraUv"/> 算出的全画面 uvRect 上做线性子窗口，cover 裁切与平台方向
    /// （Android 的负宽负高）全部由基准继承；骨架与窗口走同一个映射，不会与画面错位。
    /// 所有线段 / 圆点都是预建的 Image，逐帧只改位置与显隐，不产生 GC。
    /// </summary>
    public sealed class MirrorPanel
    {
        /// <summary>
        /// v2 `panel-live` 外框四边的**内缩量**：框贴图本身在 370×220 上画了一圈 2.6px 渐变描边 + 24 圆角，
        /// 画面 / 骨架 / 边沿渐隐都往里收 4px —— 描边完整露出，画面又不会盖掉它（框内剩下的 1.4px 就是描边内侧的暗缝）。
        /// </summary>
        public const float FramePad = 4f;

        private const int BoneCount = 8;
        private const int DotCount = 3;
        private const float BoneThickness = 3f;
        private const float RulerThickness = 1.8f;
        private const float ArmThickness = 2.6f;

        /// <summary>
        /// 速度条底带高度（竖版下框只有 168 宽，底带太厚会吃掉画面，取 20；双人 140 宽同样适用）。
        /// 带内：左侧 12px 读数（x 8..54），右侧轨道（x 56 .. 宽-8）。
        /// </summary>
        private const float SpeedStripH = 20f;

        /// <summary>速度读数盒宽（左对齐，12px 的「1.00×」约 33px，留到 46 不压右侧轨道）。</summary>
        private const float SpeedValueW = 46f;

        /// <summary>速度读数左边距。</summary>
        private const float SpeedValueLeft = 8f;

        /// <summary>速度轨道左右内缩：左边从读数盒右沿 +2 起，右边留 8。</summary>
        private const float SpeedTrackLeft = SpeedValueLeft + SpeedValueW + 2f;
        private const float SpeedTrackRight = 8f;

        /// <summary>举手准备条高（压在速度条上方 6~20）。</summary>
        private const float ReadyRowLeft = 6f;
        private const float ReadyRowBottom = SpeedStripH + 6f;
        private const float ReadyRowTop = SpeedStripH + 20f;
        /// <summary>举手进度轨道宽（竖版下收到 64，双人 140 宽时仍放得下）。</summary>
        private const float ReadyTrackW = 64f;
        /// <summary>举手进度轨道离右边。</summary>
        private const float ReadyTrackRight = 8f;

        /// <summary>未识别原因的文本框（居中、顶边下移 22，与 LIVE 点不撞）。</summary>
        private const float ReasonTop = 22f;
        private const float ReasonH = 14f;

        // ---- 边缘软化（消除聚焦窗口 uvRect 的矩形硬裁切）----
        // 贴图与 6% 渐隐公式已经收口到 <see cref="UiKit.EdgeFadeSprite"/>：
        // 168×245 / 140×204 两档烘进了 `Resources/UI/ui-proc-atlas`，其它尺寸由 UiKit 运行时生成。

        /// <summary>
        /// 渐隐终点的颜色 = 竞技场背景色（左上角实测 <c>#08162B</c>，竞技场底色渐变 #081226 → #040914）。
        /// 取实测值是为了让画面边沿和身后的战场无缝接上（框边处 alpha 已到 1，等于直接画背景色）。
        /// 换战场配色时只改这一处；这不是描边，中心区域 alpha 恒为 0，不会压暗画面。
        /// </summary>
        private static readonly Color EdgeFadeColor = new Color(0.031f, 0.086f, 0.173f, 1f);

        // ---- 始终聚焦（单人也聚焦）：全部与准备层 ReadyLayer 的聚焦同一套口径 / 同一组常量 ----

        /// <summary>
        /// bbox 外扩：**总外扩 25%**（每边 12.5%），窗口 = bbox 的 1.25 倍 ——
        /// 人占框约 80%、四周留一圈边。与 <see cref="ReadyLayer"/> 的 FocusPadRatio 同值。
        /// </summary>
        private const float FocusPadRatio = 0.125f;

        /// <summary>聚焦窗口的最小边长（显示归一化）：bbox 再小也不放到超过这个倍数，免得糊成马赛克。</summary>
        private const float FocusMinSide = 0.30f;

        /// <summary>窗口低通截止频率（Hz）：8~12Hz 能压掉真人关节抖动，站定后 0.2s 内收敛。</summary>
        private const float FocusLowPassHz = 10f;

        /// <summary>uvRect 写入阈值：小于它就不写（<c>RawImage.uvRect</c> 变了会重建网格）。</summary>
        private const float FocusUvEpsilon = 0.0004f;

        /// <summary>
        /// 取 bbox 的**相机帧关节下标**（不是骨架连线那套）：**只取上半身** —— 鼻尖 / 双肩 / 双肘 / 双腕，
        /// 双髋（11/12）刻意去掉：髋以下不进 bbox，窗口才会明显变小、画面才会真正推到上半身上。
        /// 颈点不在 Landmarks 里（PoseDebug.Neck 是双肩中点现算），在 <see cref="TryFocusWindow"/> 里单独并入。
        /// </summary>
        private static readonly int[] FocusJoints =
        {
            0,
            PoseSourceBase.LeftShoulder,
            PoseSourceBase.RightShoulder,
            PoseSourceBase.LeftElbow,
            PoseSourceBase.RightElbow,
            PoseSourceBase.LeftWrist,
            PoseSourceBase.RightWrist
        };

        /// <summary>上半身骨架连线（关节下标与 PoseSourceBase 的稳定布局一致，与 pose.js 的 SKELETON_EDGES 同序）。</summary>
        private static readonly int[] BoneA =
        {
            PoseSourceBase.LeftShoulder, PoseSourceBase.LeftShoulder, PoseSourceBase.LeftElbow,
            PoseSourceBase.RightShoulder, PoseSourceBase.RightElbow, PoseSourceBase.LeftShoulder,
            PoseSourceBase.RightShoulder, PoseSourceBase.LeftHip
        };

        private static readonly int[] BoneB =
        {
            PoseSourceBase.RightShoulder, PoseSourceBase.LeftElbow, PoseSourceBase.LeftWrist,
            PoseSourceBase.RightElbow, PoseSourceBase.RightWrist, PoseSourceBase.LeftHip,
            PoseSourceBase.RightHip, PoseSourceBase.RightHip
        };

        private RectTransform _root;
        private Image _frame;
        private RectTransform _overlay;
        private RawImage _feed;
        private Image _edgeFade;
        private Image _placeholder;
        private Text _placeholderText;
        private Image _liveDot;
        private Image _tagBg;
        private Text _tag;
        private RectTransform _speedFill;
        private Text _speedValue;
        private UiTextSlot _speedSlot;
        private RectTransform _readyRoot;
        private RectTransform _readyFill;
        private Image _readyFillImage;
        private Text _readyLabel;
        private Text _reason;
        private readonly Image[] _bones = new Image[BoneCount];
        private readonly Image[] _dots = new Image[DotCount];
        private Image _armLine;
        private Image _rulerLine;
        private Text _neckLabel;
        private Text _waistLabel;
        /// <summary>框（含 v2 描边）尺寸 = root.sizeDelta（370×220）。</summary>
        private float _rootW;
        private float _rootH;
        /// <summary>画面尺寸 = 框 - 2×<see cref="FramePad"/>（362×212）；骨架 / cover / 边沿渐隐都按它算。</summary>
        private float _w;
        private float _h;
        private bool _lastReadyDone;

        // ---- 双人分屏聚焦（坐标全部是「可见画面」归一化：0 = 左/上，1 = 右/下）----

        /// <summary>这个镜头框对应的槽位下标（0 = 1P / 1 = 2P，= <see cref="ReadyPoseFeed"/> 的下标）。</summary>
        private int _paneIndex;

        /// <summary>
        /// 是否启用「只看自己」的 bbox 聚焦。**单人也打开**（HudView 恒传 true）：局内镜头框始终把画面
        /// 收到自己上半身的 bbox 上；传 false 只在调试对照时用（立刻回全画面，与改前逐像素一致）。
        /// </summary>
        private bool _focusEnabled;

        /// <summary>全画面 uvRect（<see cref="UiKit.ApplyCameraUv"/> 的 cover + 平台方向结果）—— 聚焦窗口的基准。</summary>
        private Rect _baseUv;

        /// <summary>平滑后的可见窗口（显示归一化）。</summary>
        private float _winX0;
        private float _winY0;
        private float _winX1 = 1f;
        private float _winY1 = 1f;

        /// <summary>是否已经有过一帧窗口（false = 下一帧直接落到目标，不做低通）。</summary>
        private bool _hasWindow;

        /// <summary>根节点（由 HudView 摆放）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>建一个镜像框。onClick 是「点镜像框展开 / 收起局内信息」的回调。</summary>
        public void Build(RectTransform parent, int playerIndex, bool split, float width, float height, Action onClick)
        {
            _root = UiKit.NewRect("Mirror" + (playerIndex + 1), parent);
            _paneIndex = playerIndex;

            // ---- v2 换装：外框 = `panel-live` 九宫格（370×220、border 28、对角渐变描边 #2EA7F2→#4BB3BF）----
            // 建在**所有内容之前** = 画在最下面；框贴图内部是不透明的深底（#080C14 α0.96），
            // 所以画面必须内缩 <see cref="FramePad"/>，否则整圈描边会被画面糊掉。
            _frame = UiKit.NewNine("Frame", _root, UiSprites.PanelLive, Color.white);
            UiKit.NineSlice(_frame, UiSprites.PanelLive, new Vector4(28f, 28f, 28f, 28f));
            UiKit.Stretch(_frame.rectTransform);
            _frame.raycastTarget = false;
            if (_frame.sprite == null) Debug.LogWarning("[UI] 取景框素材缺失：UI/panel-live");

            // 尺寸口径：root = 框（370×220），_w/_h = 画面（362×212）
            ApplyFrameSize(width, height);

            // 线框图版：无底图 —— 占位 / 画面直接内缩 4px 铺在框里。
            _placeholder = UiKit.NewImage("Placeholder", _root, null, UiKit.PlaceholderBg);
            UiKit.Stretch(_placeholder.rectTransform, FramePad, FramePad, FramePad, FramePad);
            _placeholderText = UiKit.NewText("PlaceholderText", _root, UiTexts.CameraNotReady, 11,
                new Color(0.62f, 0.70f, 0.76f, 1f), TextAnchor.MiddleCenter);
            UiKit.Stretch(_placeholderText.rectTransform, FramePad + 8f, FramePad + 8f, FramePad + 8f, FramePad + 8f);

            // 摄像头画面（RawImage；uvRect 的 cover 裁切 + 镜像方向统一走 UiKit.ApplyCameraUv）
            RectTransform feedRt = UiKit.NewRect("Feed", _root);
            UiKit.Stretch(feedRt, FramePad, FramePad, FramePad, FramePad);
            _feed = feedRt.gameObject.AddComponent<RawImage>();
            _feed.raycastTarget = false;
            _feed.color = new Color(0.72f, 0.78f, 0.82f, 1f);
            // uvRect 不在这里手写平台分支：cover 裁切 + 方向（Android 原生纹理是 X/Y 双反 → 负宽 + 负高）
            // 统一在 UiKit.ApplyCameraUv 里算一次，_baseUv 就是之后聚焦窗口的基准。
            // 纹理注入时 SetCameraTexture 会按真实宽高比再算一遍（编辑器合成相机 960×540 / 真机 4:3 同一条路）。
            ApplyFeedUv();
            _feed.enabled = false;

            // 边缘软化层：在画面之上、骨架之下盖一张「四边 alpha 渐隐」的贴图，颜色 = 竞技场底色。
            // 中心 alpha 恒 0（不压暗画面），只有最外 6% 逐渐变成背景色 —— 聚焦窗口的四条硬边因此消失；
            // 另一个人被窗口裁到的半截身体也就跟着淡出，而不是一条直线切断。
            ApplyEdgeFade();

            // 骨架层（相对中心定位，坐标为「框内像素 - 中心」）
            _overlay = UiKit.NewRect("Overlay", _root);
            UiKit.Stretch(_overlay, FramePad, FramePad, FramePad, FramePad);
            // 聚焦后窗口外的关节点会算出框外坐标：给骨架一层矩形裁剪，别把线画到 HUD 其它元素上
            _overlay.gameObject.AddComponent<RectMask2D>();
            for (int i = 0; i < BoneCount; i++)
            {
                _bones[i] = UiKit.NewImage("Bone" + i, _overlay, null, new Color(0.63f, 1f, 0.75f, 0.8f));
                _bones[i].enabled = false;
            }
            _rulerLine = UiKit.NewImage("Ruler", _overlay, null, new Color(0.75f, 0.63f, 1f, 0.65f));
            _armLine = UiKit.NewImage("Arm", _overlay, null, new Color(1f, 0.88f, 0.43f, 0.9f));
            for (int i = 0; i < DotCount; i++)
            {
                _dots[i] = UiKit.NewImage("Dot" + i, _overlay, UiKit.CircleSprite(),
                    i == 0 ? new Color(1f, 0.88f, 0.43f, 1f) : new Color(0.75f, 0.63f, 1f, 1f));
                _dots[i].rectTransform.sizeDelta = new Vector2(i == 0 ? 8f : 6f, i == 0 ? 8f : 6f);
                _dots[i].enabled = false;
            }
            _neckLabel = UiKit.NewText("NeckLabel", _overlay, "0", 10, new Color(0.8f, 0.72f, 1f, 1f), TextAnchor.MiddleCenter);
            _waistLabel = UiKit.NewText("WaistLabel", _overlay, "1", 10, new Color(0.8f, 0.72f, 1f, 1f), TextAnchor.MiddleCenter);
            _neckLabel.enabled = false;
            _waistLabel.enabled = false;

            // 四角取景框已随「无边框」一起去掉（线框图：镜头就是一块 168×245 的竖版画面，没有任何描边）。

            // 摄像头录制点（Web .cam-rec：右上，14×14 呼吸红点）+ LIVE 文案（本工程补充，缩到 8×8 / 9px）
            // v2：框在四边留了 4px 描边，点 / 文案整体内移 6px，不再压在渐变描边上。
            _liveDot = UiKit.NewImage("LiveDot", _root, UiKit.CircleSprite(), UiKit.Danger);
            UiKit.Place(_liveDot.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-12f, -10f), new Vector2(8f, 8f));
            Text liveText = UiKit.NewText("LiveText", _root, UiTexts.LiveTag, 9,
                new Color(1f, 0.62f, 0.72f, 0.9f), TextAnchor.MiddleRight);
            UiKit.Place(liveText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-23f, -9f), new Vector2(34f, 10f));

            // 1P / 2P 徽标（Web .cam-tag：左上）。**本轮常驻**：单人局也显示「1P」——
            // 抬头带里的取景框现在与参考图一样带座位角标（见 UiTexts.CamTag1P / CamTag2P），
            // 双人时右框自然是「2P」。角标只有两个字符，26×16 的底衬里放得下。
            _tagBg = UiKit.NewPanel("TagBg", _root, new Color(0.016f, 0.039f, 0.078f, 0.5f));
            _tag = UiKit.NewText("Tag", _tagBg.transform, playerIndex == 0 ? UiTexts.CamTag1P : UiTexts.CamTag2P,
                10, UiKit.Lime, TextAnchor.MiddleCenter);
            UiKit.Stretch(_tag.rectTransform, 2f, 0f, 2f, 0f);
            UiKit.Place(_tagBg.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(12f, -10f), new Vector2(26f, 16f));
            Image tagEdge = UiKit.NewPanel("TagEdge", _tagBg.transform, new Color(0.714f, 1f, 0.341f, 0.62f));
            UiKit.Stretch(tagEdge.rectTransform);
            tagEdge.raycastTarget = false;
            UiKit.SetActive(_tagBg, true);

            // 速度条：底部一条 20 高的半透暗带（无边框版的唯一压底元素），左侧读数 + 右侧轨道。
            // 竖版只有 168 / 140 宽，所以读数盒收到 46、轨道从 56 起、右边留 8 —— 两档比例都不会溢出。
            Image strip = UiKit.NewImage("SpeedStrip", _root, null, new Color(0.008f, 0.039f, 0.078f, 0.38f));
            RectTransform stripRt = strip.rectTransform;
            stripRt.anchorMin = new Vector2(0f, 0f);
            stripRt.anchorMax = new Vector2(1f, 0f);
            stripRt.pivot = new Vector2(0.5f, 0f);
            stripRt.offsetMin = new Vector2(FramePad, FramePad);
            stripRt.offsetMax = new Vector2(-FramePad, FramePad + SpeedStripH);
            Image track = UiKit.NewImage("SpeedTrack", strip.transform, UiKit.RoundSprite(2), new Color(0.024f, 0.086f, 0.141f, 0.7f));
            RectTransform trackRt = track.rectTransform;
            trackRt.anchorMin = new Vector2(0f, 0.5f);
            trackRt.anchorMax = new Vector2(1f, 0.5f);
            trackRt.pivot = new Vector2(0f, 0.5f);
            trackRt.offsetMin = new Vector2(SpeedTrackLeft, -3f);
            trackRt.offsetMax = new Vector2(-SpeedTrackRight, 3f);
            Image fill = UiKit.NewImage("SpeedFill", track.transform, UiKit.RoundSprite(2), UiKit.Cyan);
            _speedFill = fill.rectTransform;
            UiKit.SetProgress(_speedFill, 0.4f);

            _speedValue = UiKit.NewText("SpeedValue", strip.transform, "1.00×", 12, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(_speedValue.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(SpeedValueLeft, 0f), new Vector2(SpeedValueW, 18f));
            UiKit.Bold(_speedValue);
            _speedSlot = new UiTextSlot(_speedValue);

            // 举手准备进度：只在等待开局时出现，压在速度条上方（竖版：左右各收 6，轨道 64 贴右）
            _readyRoot = UiKit.NewRect("Ready", _root);
            RectTransform readyRt = _readyRoot;
            readyRt.anchorMin = new Vector2(0f, 0f);
            readyRt.anchorMax = new Vector2(1f, 0f);
            readyRt.pivot = new Vector2(0.5f, 0f);
            readyRt.offsetMin = new Vector2(ReadyRowLeft + FramePad, ReadyRowBottom + FramePad);
            readyRt.offsetMax = new Vector2(-ReadyRowLeft - FramePad, ReadyRowTop + FramePad);
            Image readyBg = UiKit.NewImage("ReadyBg", _readyRoot, UiKit.RoundSprite(3), new Color(0.05f, 0.1f, 0.15f, 0.55f));
            UiKit.Stretch(readyBg.rectTransform);
            _readyLabel = UiKit.NewText("ReadyLabel", _readyRoot, UiTexts.RaiseReady, 9,
                new Color(0.82f, 0.95f, 1f, 0.95f), TextAnchor.MiddleLeft);
            // 右边让出轨道（64）+ 轨道右边距（8）+ 4 的气口 → 标签再长也压不到轨道上
            UiKit.Stretch(_readyLabel.rectTransform, 5f, 0f, ReadyTrackW + ReadyTrackRight + 4f, 0f);
            Image readyTrack = UiKit.NewImage("ReadyTrack", _readyRoot, UiKit.RoundSprite(2), new Color(1f, 1f, 1f, 0.16f));
            RectTransform readyTrackRt = readyTrack.rectTransform;
            readyTrackRt.anchorMin = new Vector2(1f, 0.5f);
            readyTrackRt.anchorMax = new Vector2(1f, 0.5f);
            readyTrackRt.pivot = new Vector2(1f, 0.5f);
            readyTrackRt.anchoredPosition = new Vector2(-ReadyTrackRight, 0f);
            readyTrackRt.sizeDelta = new Vector2(ReadyTrackW, 4f);
            _readyFillImage = UiKit.NewImage("ReadyFill", readyTrack.transform, UiKit.RoundSprite(2), UiKit.Lime);
            _readyFill = _readyFillImage.rectTransform;
            UiKit.SetProgress(_readyFill, 0f);
            UiKit.SetActive(_readyRoot, false);

            // 未识别原因（骨架画不出来时，至少知道是「没人」还是「肩不可见」）
            _reason = UiKit.NewText("Reason", _root, string.Empty, 11, new Color(1f, 0.72f, 0.80f, 1f), TextAnchor.MiddleCenter);
            UiKit.Place(_reason.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -(ReasonTop + FramePad)), new Vector2(_w - 16f, ReasonH));

            // 点击热区：点镜头框 = 展开 / 收起局内信息（放在最上层，保证整块都能点）
            Image click = UiKit.NewImage("Click", _root, null, new Color(0f, 0f, 0f, 0f));
            UiKit.Stretch(click.rectTransform);
            click.raycastTarget = true;
            Button button = click.gameObject.AddComponent<Button>();
            button.targetGraphic = click;
            button.transition = Selectable.Transition.None;
            UiKit.NavOff(button);
            // 手搓 Button 不走 UiKit.NewButton：点击音自己补一声（点整块镜头框 = 展开 / 收起局内信息）
            if (onClick != null) button.onClick.AddListener(delegate { Sfx.Play(SfxId.UiClick); onClick(); });
        }

        /// <summary>
        /// 改框尺寸（单人 / 双人切换时由 HudView 调；v2 两档都是 370×220）。
        /// 画面 = 框 - 2×<see cref="FramePad"/>，骨架的 cover 映射与摄像头 uvRect 都按画面宽高实时算，
        /// 所以这里必须同步 <see cref="_w"/> / <see cref="_h"/>，否则会出现「画面裁切变了、骨架还按旧框算」的错位。
        /// </summary>
        public void SetSize(float width, float height)
        {
            if (width <= 1f || height <= 1f) return;
            if (Mathf.Abs(width - _rootW) < 0.01f && Mathf.Abs(height - _rootH) < 0.01f) return;
            ApplyFrameSize(width, height);
        }

        /// <summary>框 / 画面尺寸的唯一写入点（Build 与 SetSize 共用，保证两处口径一致）。</summary>
        private void ApplyFrameSize(float width, float height)
        {
            _rootW = width < FramePad * 3f ? FramePad * 3f : width;
            _rootH = height < FramePad * 3f ? FramePad * 3f : height;
            _w = _rootW - FramePad * 2f;
            _h = _rootH - FramePad * 2f;
            if (_root != null) _root.sizeDelta = new Vector2(_rootW, _rootH);
            if (_reason != null) _reason.rectTransform.sizeDelta = new Vector2(_w - 16f, ReasonH);
            ApplyFeedUv();
            // 渐隐贴图按新尺寸取（缓存命中就直接换引用，不重建）
            ApplyEdgeFade();
        }

        /// <summary>注入摄像头画面；传 null 回到灰色占位。</summary>
        public void SetCameraTexture(Texture texture)
        {
            if (_feed == null) return;
            _feed.texture = texture;
            _feed.enabled = texture != null;
            ApplyFeedUv();
            UiKit.SetActive(_placeholder, texture == null);
            UiKit.SetActive(_placeholderText, texture == null);
        }

        /// <summary>
        /// 指定这个镜头框对应哪个槽位（0 = 1P / 1 = 2P）。Build 已按 playerIndex 设过一次，
        /// 这里留一个显式入口，供 HudView 把 pane 序号再确认一遍（读错槽位 = 双人时看到对方）。
        /// </summary>
        public void SetPaneIndex(int paneIndex)
        {
            _paneIndex = paneIndex < 0 ? 0 : paneIndex;
            _hasWindow = false;
        }

        /// <summary>
        /// 开关「只看自己」的 bbox 聚焦。**HudView 恒传 true**（单人也聚焦）；传 false 只用于调试对照，
        /// 立刻回全画面（与改前逐像素一致，不做回弹动画）。该槽位未绑定 / 本帧没检测到人时同样回全画面（见 TickFocus）。
        /// </summary>
        public void SetFocus(bool enabled)
        {
            _focusEnabled = enabled;
            _hasWindow = false;
            if (enabled) return;
            _winX0 = 0f;
            _winY0 = 0f;
            _winX1 = 1f;
            _winY1 = 1f;
            ApplyFeedUv();
        }

        /// <summary>
        /// 按「cover」算 uvRect：保持相机画面比例、裁掉多余部分（不压扁）。
        /// 方向 / 裁切的算法统一在 <see cref="UiKit.ApplyCameraUv"/>（准备层的摄像头卡共用同一份）：
        ///   · Android 原生纹理是 X/Y 双反 → 负宽 + 负高（画面呈照镜子效果，与 ForceMirror 后的骨架一致）
        ///   · 其它平台（Editor Bridge JPEG / 合成相机图）只翻 X
        /// 算出的结果同时留作 <see cref="_baseUv"/>：聚焦只在它上面做线性子窗口，不重算方向。
        /// 竖版面板的 cover 会左右各裁掉一大块（960×540 的帧只留中间 ~38% 宽）—— 这是「取景框比例与准备界面一致」
        /// 的必然后果；聚焦窗口进来后画面才是真正对准人的那一块。
        /// </summary>
        private void ApplyFeedUv()
        {
            if (_feed == null) return;

            float panelAspect = _h > 1f ? _w / _h : 16f / 9f;   // 画面（框内 362×212）的宽高比兜底
            RectTransform feedRt = _feed.rectTransform;
            if (feedRt != null && feedRt.rect.height > 1f && feedRt.rect.width > 1f)
            {
                panelAspect = feedRt.rect.width / feedRt.rect.height;
            }

            UiKit.ApplyCameraUv(_feed, panelAspect);
            // 全画面 uvRect = 聚焦窗口的基准：换纹理 / 改尺寸后要重算，下一帧聚焦直接落到目标
            _baseUv = _feed.uvRect;
            _hasWindow = false;
        }

        /// <summary>
        /// 建 / 换边缘软化层。图层位置固定在画面之上、骨架之下（Build 里紧跟 <c>_feed</c> 创建），
        /// 只改尺寸时换贴图引用即可；cache 命中时单人 ↔ 双人来回切也不重建贴图。
        /// </summary>
        private void ApplyEdgeFade()
        {
            if (_root == null) return;
            Sprite sprite = EdgeFadeSprite(Mathf.RoundToInt(_w), Mathf.RoundToInt(_h));
            if (_edgeFade == null)
            {
                _edgeFade = UiKit.NewImage("EdgeFade", _root, sprite, EdgeFadeColor);
                UiKit.Stretch(_edgeFade.rectTransform, FramePad, FramePad, FramePad, FramePad);
                return;
            }
            _edgeFade.sprite = sprite;
        }

        /// <summary>
        /// 四边渐隐遮罩贴图 —— 实现已收口到 <see cref="UiKit.EdgeFadeSprite"/>（图集优先 + 运行时兜底，
        /// 按面板像素尺寸缓存）。这里只留一个同名私有壳，调用点（<see cref="ApplyEdgeFade"/>）不用改；
        /// 单人 168×245 / 双人 140×204 两档命中程序化图集，换分辨率时自动退回运行时生成。
        /// </summary>
        private static Sprite EdgeFadeSprite(int width, int height)
        {
            return UiKit.EdgeFadeSprite(width, height);
        }

        /// <summary>
        /// 每帧刷新。speedScale = 当前体感倍率（0.65~1.80），raise01 = 举手进度 0~1，
        /// showReady = 是否处于「等待开局」阶段；realDt = 真实帧间隔（聚焦窗口的 10Hz 低通用）。
        /// </summary>
        public void Tick(PoseDebug pose, bool cameraReady, float speedScale, float raise01, bool showReady,
            bool split, float realDt)
        {
            if (_root == null) return;

            // 速度倍率：读数走脏检查，进度条按当前滑块的上下限归一化
            PoseSettings settings = PoseSettingsStore.Current;
            _speedSlot.SetSpeedScale(speedScale);
            UiKit.SetProgress(_speedFill, UiRules.SpeedFill(speedScale, settings.SpeedMin, settings.SpeedMax));

            // 举手准备
            UiKit.SetActive(_readyRoot, showReady);
            if (showReady)
            {
                UiKit.SetProgress(_readyFill, raise01);
                bool done = raise01 >= 0.999f;
                if (done != _lastReadyDone)
                {
                    _lastReadyDone = done;
                    _readyFillImage.color = done ? UiKit.Gold : UiKit.Lime;
                    _readyLabel.color = done ? UiKit.Gold : new Color(0.82f, 0.95f, 1f, 0.95f);
                }
            }
            else if (_lastReadyDone)
            {
                _lastReadyDone = false;
                _readyFillImage.color = UiKit.Lime;
                _readyLabel.color = new Color(0.82f, 0.95f, 1f, 0.95f);
            }

            // LIVE 呼吸点：暂停时也继续呼吸（用 unscaledTime）
            float pulse = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 2.2f);
            Color live = UiKit.Danger;
            live.a = pulse;
            _liveDot.color = live;

            // 镜头聚焦（始终「只看自己」）：先推进这一帧的窗口，骨架随后用同一个窗口映射 ——
            // 顺序不能反，否则骨架会按上一帧的窗口画，切窗口时和画面错位。
            TickFocus(realDt);

            // 骨架 / 未识别原因
            bool drawSkeleton = cameraReady && pose.HasPose && pose.Landmarks != null && pose.Landmarks.Length > PoseSourceBase.RightHip;
            if (drawSkeleton) DrawSkeleton(pose);
            else HideSkeleton();

            if (!cameraReady)
            {
                _reason.text = UiTexts.CameraNotReady;
                UiKit.SetActive(_reason, true);
            }
            else if (!pose.Seen)
            {
                _reason.text = UiTexts.PoseReason(pose.Reason);
                UiKit.SetActive(_reason, true);
            }
            else
            {
                UiKit.SetActive(_reason, false);
            }

            // 1P / 2P 角标常驻（本轮口径：单人局也显示「1P」；split 参数不再用来藏它，
            // 留着是为了 HudView 的调用点不必改签名）。
            UiKit.SetActive(_tagBg, true);
        }

        // ------------------------------------------------------------------
        // 始终聚焦（只看自己，单人也聚焦）
        //
        // 与准备层 ReadyLayer 的聚焦算法同一套：**上半身**关键点 bbox → 外扩 25% → 正方形窗口 → 越界只平移 →
        // 10Hz 一阶低通 → 写进 uvRect。差别只在于“基准”：这里的基准是 ApplyCameraUv 的全画面 uvRect，
        // 以及边长按竖版取「纵向刚好放下」。
        // 为什么窗口是正方形：显示归一化坐标的 1.0 x = 可见画面宽、1.0 y = 可见画面高，而 cover 之后
        // 可见画面的宽高比就等于面板的 0.6859，所以归一化正方形窗口 = 像素上不拉伸（等比例放大）。
        // ------------------------------------------------------------------

        /// <summary>
        /// 每帧推进聚焦窗口：目标 → 一阶低通 → 写进 <c>RawImage.uvRect</c>。
        /// 目标 = 该槽位**已绑定玩家**的上半身 bbox；以下情况目标 = 全画面（降级，绝不黑屏）：
        ///   · 聚焦被显式关掉（只有调试对照会传 false）；
        ///   · 该 pane 还没绑定 / 本帧没检测到人 / 上半身关节不够 4 个。
        /// </summary>
        private void TickFocus(float realDt)
        {
            float x0 = 0f;
            float y0 = 0f;
            float x1 = 1f;
            float y1 = 1f;
            bool focused = _focusEnabled && TryFocusWindow(out x0, out y0, out x1, out y1);
            if (!focused)
            {
                x0 = 0f;
                y0 = 0f;
                x1 = 1f;
                y1 = 1f;
            }

            if (!_hasWindow)
            {
                // 第一帧（刚开局 / 刚换纹理 / 刚切人数）直接落到目标，不从全画面慢慢推
                _winX0 = x0;
                _winY0 = y0;
                _winX1 = x1;
                _winY1 = y1;
                _hasWindow = true;
            }
            else
            {
                // 一阶低通：alpha = 1 - exp(-2π·fc·dt)。10Hz @60fps ≈ 0.65，
                // 真人站立时 1~2px 的关节抖动会被压掉，蹲下 / 走开时窗口仍然跟得上（0.2s 内收敛）。
                float alpha = 1f - Mathf.Exp(-6.2831853f * FocusLowPassHz * realDt);
                alpha = Mathf.Clamp01(alpha);
                if (alpha > 0f)
                {
                    _winX0 += (x0 - _winX0) * alpha;
                    _winY0 += (y0 - _winY0) * alpha;
                    _winX1 += (x1 - _winX1) * alpha;
                    _winY1 += (y1 - _winY1) * alpha;
                }
            }

            ApplyFocusUv();
        }

        /// <summary>
        /// 算这一帧的目标窗口（显示归一化）。false = 该 pane 应显示全画面。
        /// 步骤：**上半身**关键点（鼻 / 双肩 / 双肘 / 双腕 + 颈点）求 bbox → 每边外扩 12.5%（总 25%）
        /// → 竖版按「纵向刚好放下」定边长（横向放得下才让宽度参与）→ 平移进 [0,1]。
        /// 取点里**没有双髋**：把髋以下排除后 bbox 明显变矮，窗口变小 → 画面真正推到上半身 / 手臂上
        /// （这就是「只聚焦上半身」的落点；髋点不是靠置信度过滤，而是从一开始就不取）。
        /// 数据源 = <see cref="ReadyPoseFeed"/>（BootFlow 每帧原地覆写）：按下标 = 槽位取，双人时不会串人；
        /// 绑定门控与剪影 / 准备层一致 —— <c>BindState == Bound &amp;&amp; BindId &gt;= 0</c>。
        /// </summary>
        private bool TryFocusWindow(out float x0, out float y0, out float x1, out float y1)
        {
            x0 = 0f;
            y0 = 0f;
            x1 = 1f;
            y1 = 1f;

            PoseDebug pose = ReadyPoseFeed.At(_paneIndex);
            if (pose.BindState != (int)PoseBindState.Bound || pose.BindId < 0) return false;
            if (!pose.Seen || pose.Landmarks == null) return false;

            float minX = float.MaxValue;
            float minY = float.MaxValue;
            float maxX = float.MinValue;
            float maxY = float.MinValue;
            int used = 0;
            for (int i = 0; i < FocusJoints.Length; i++)
            {
                float dx;
                float dy;
                if (!JointToDisplay(pose, FocusJoints[i], out dx, out dy)) continue;
                Expand(ref minX, ref minY, ref maxX, ref maxY, dx, dy);
                used++;
            }
            // 颈点：PoseDebug.Neck 是双肩中点现算的，不在 Landmarks 里；有就并进来（缺了不影响）。
            // 它恒在双肩之间，正常情况下不会把 bbox 撑大，只是把「头 - 颈 - 肩」这一段也认下来。
            float nx;
            float ny;
            if (PointToDisplay(pose, pose.Neck, out nx, out ny))
            {
                Expand(ref minX, ref minY, ref maxX, ref maxY, nx, ny);
                used++;
            }
            // 少于 4 个点说明这一帧的上半身骨架不完整：宁可给全画面，也别把镜头怼到一条胳膊上
            if (used < 4) return false;

            float w = maxX - minX;
            float h = maxY - minY;
            if (w <= 1e-4f || h <= 1e-4f) return false;

            // 外扩 25% 边距：左右 / 上下各加 12.5%（窗口 = bbox 的 1.25 倍，人不会顶到框边）
            minX -= w * FocusPadRatio;
            maxX += w * FocusPadRatio;
            minY -= h * FocusPadRatio;
            maxY += h * FocusPadRatio;

            float paddedW = maxX - minX;
            float paddedH = maxY - minY;

            // 窗口边长：**竖版取景以「纵向刚好放下上半身」为准**。
            // 为什么不再无脑取 max(宽, 高)：竖版面板的可见宽度只有相机帧的 ~38%（cover 左右各裁掉一大块），
            // 张手站姿的上半身横向常常比这块可见宽度还宽（paddedW > 1）；这时取 max 会把窗口顶到全画面
            // （side = 1），永远不放大 —— 与「始终聚焦、只聚焦上半身」直接冲突。
            // 现在：横向放得下（paddedW ≤ 1）才让宽度参与，放不下就按高度定窗口，宁可把张开的手裁到框外。
            // 窗口仍然在归一化坐标里是正方形（像素上不拉伸），只是边长改由纵向决定。
            float side = paddedH;
            if (paddedW <= 1f && paddedW > side) side = paddedW;
            if (side < FocusMinSide) side = FocusMinSide;
            if (side > 1f) side = 1f;

            float centerX = (minX + maxX) * 0.5f;
            float centerY = (minY + maxY) * 0.5f;
            // 放不下就整体平移进 [0,1]（只平移、不缩放）：窗口大小由 bbox 决定，贴边的人不会被压小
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

        /// <summary>
        /// 把窗口写进 <c>RawImage.uvRect</c>。基准是全画面 uvRect（<see cref="_baseUv"/>），
        /// 窗口只在它上面做线性缩放 + 平移 —— cover 的裁切比例与平台方向（Android 的 X/Y 双翻）
        /// **全部由基准继承**，这里不判平台、也不重算方向：
        ///   u(x) = base.x + x·base.width，v(y) = base.y + (1-y)·base.height（y 是可见画面从上往下的 0..1）。
        /// 全画面时 x0=0,x1=1,y0=0,y1=1，算出结果与 ApplyCameraUv 完全一致（聚焦是它的严格推广）。
        /// </summary>
        private void ApplyFocusUv()
        {
            if (_feed == null) return;
            float x0 = Mathf.Clamp01(_winX0);
            float y0 = Mathf.Clamp01(_winY0);
            float x1 = Mathf.Clamp01(_winX1);
            float y1 = Mathf.Clamp01(_winY1);
            if (x1 - x0 < 1e-3f || y1 - y0 < 1e-3f) return;

            Rect baseUv = _baseUv;
            if (Mathf.Abs(baseUv.width) < 1e-4f || Mathf.Abs(baseUv.height) < 1e-4f) return;
            float ux = baseUv.x + x0 * baseUv.width;
            float uw = (x1 - x0) * baseUv.width;         // 保留基准的符号（Android 负宽 / 负高同理）
            float vy = baseUv.y + (1f - y1) * baseUv.height;
            float vh = (y1 - y0) * baseUv.height;

            // 已经收敛在同一个窗口就别写：uvRect 变化会重建 UGUI 网格，站定时不该每帧重建
            Rect prev = _feed.uvRect;
            if (Mathf.Abs(prev.x - ux) < FocusUvEpsilon
                && Mathf.Abs(prev.y - vy) < FocusUvEpsilon
                && Mathf.Abs(prev.width - uw) < FocusUvEpsilon
                && Mathf.Abs(prev.height - vh) < FocusUvEpsilon)
            {
                return;
            }
            _feed.uvRect = new Rect(ux, vy, uw, vh);
        }

        private void DrawSkeleton(PoseDebug pose)
        {
            for (int i = 0; i < BoneCount; i++)
            {
                Vector2 a = pose.Landmarks[BoneA[i]];
                Vector2 b = pose.Landmarks[BoneB[i]];
                if (!MapPoint(pose, a, out a) || !MapPoint(pose, b, out b))
                {
                    _bones[i].enabled = false;
                    continue;
                }
                PlaceLine(_bones[i], a, b, BoneThickness);
            }

            // 圆心刻度尺：脖子(0) → 腰(1)，拖「圆心高度」滑块时能直接看到圆心停在哪
            Vector2 neck;
            Vector2 waist;
            if (MapPoint(pose, pose.Neck, out neck) && MapPoint(pose, pose.Waist, out waist))
            {
                PlaceLine(_rulerLine, neck, waist, RulerThickness);
                PlaceDot(_dots[1], neck);
                PlaceDot(_dots[2], waist);
                PlaceLabel(_neckLabel, neck, 12f, -7f);
                PlaceLabel(_waistLabel, waist, 12f, -7f);
            }
            else
            {
                _rulerLine.enabled = false;
                _dots[1].enabled = false;
                _dots[2].enabled = false;
                _neckLabel.enabled = false;
                _waistLabel.enabled = false;
            }

            // 圆心 → 手腕的「方向盘」连线
            Vector2 center;
            Vector2 wrist;
            if (MapPoint(pose, pose.Center, out center) && MapPoint(pose, pose.Wrist, out wrist))
            {
                PlaceLine(_armLine, center, wrist, ArmThickness);
                PlaceDot(_dots[0], center);
            }
            else
            {
                _armLine.enabled = false;
                _dots[0].enabled = false;
            }
        }

        private void HideSkeleton()
        {
            for (int i = 0; i < BoneCount; i++) _bones[i].enabled = false;
            _rulerLine.enabled = false;
            _armLine.enabled = false;
            for (int i = 0; i < DotCount; i++) _dots[i].enabled = false;
            _neckLabel.enabled = false;
            _waistLabel.enabled = false;
        }

        /// <summary>
        /// 相机像素 → 框内中心坐标（复制 pose.js drawSkeleton 的 object-fit: cover 映射）。
        /// 聚焦时再把显示归一化坐标收进当前窗口（与 uvRect 用同一组 [x0,x1]×[y0,y1]），
        /// 所以骨架和画面永远贴在同一个位置上，不会各算一套。相机帧尺寸拿不到时用 GameConfig 兜底。
        /// </summary>
        private bool MapPoint(PoseDebug pose, Vector2 px, out Vector2 local)
        {
            local = Vector2.zero;
            float dx;
            float dy;
            if (!ToDisplay(pose, px, out dx, out dy)) return false;

            float spanX = _winX1 - _winX0;
            float spanY = _winY1 - _winY0;
            if (spanX <= 1e-4f || spanY <= 1e-4f) return false;

            float sx = (dx - _winX0) / spanX;
            float sy = (dy - _winY0) / spanY;
            local = new Vector2(sx * _w - _w * 0.5f, _h * 0.5f - sy * _h);
            return true;
        }

        /// <summary>
        /// 相机像素 → 可见画面归一化（0 = 可见画面左 / 上，1 = 右 / 下）：cover 的裁切量按 pose 帧尺寸算，
        /// targetRatio 就是面板的 0.6859 竖版比例，所以竖版只留相机画面中间那条竖带（左右各裁掉一大块）。
        /// NaN 直接判失败（丢帧时 Center / Wrist 等字段是 NaN）。
        /// </summary>
        private bool ToDisplay(PoseDebug pose, Vector2 px, out float dx, out float dy)
        {
            dx = 0f;
            dy = 0f;
            if (float.IsNaN(px.x) || float.IsNaN(px.y)) return false;

            int fw = pose.FrameWidth > 0 ? pose.FrameWidth : GameConfig.Pose.CamWidth;
            int fh = pose.FrameHeight > 0 ? pose.FrameHeight : GameConfig.Pose.CamHeight;
            if (fw <= 0 || fh <= 0 || _w <= 0f || _h <= 0f) return false;

            float targetRatio = _w / _h;
            float srcRatio = (float)fw / fh;
            float sw = fw;
            float sh = fh;
            if (srcRatio > targetRatio) sw = fh * targetRatio;
            else sh = fw / targetRatio;
            float offX = (fw - sw) * 0.5f;
            float offY = (fh - sh) * 0.5f;

            dx = (px.x - offX) / sw;
            dy = (px.y - offY) / sh;
            return true;
        }

        /// <summary>
        /// 关节下标 → 可见画面归一化（bbox 用）：未检出的关节在 Landmarks 里是 (0,0) 哨兵（不是 NaN），
        /// 这里连同「跑出画面 1/4 之外」的坏点一起挡掉；其余走 <see cref="ToDisplay"/> 同一套 cover 映射。
        /// </summary>
        private bool JointToDisplay(PoseDebug pose, int joint, out float dx, out float dy)
        {
            dx = 0f;
            dy = 0f;
            Vector2[] landmarks = pose.Landmarks;
            if (landmarks == null || joint < 0 || joint >= landmarks.Length) return false;
            return PointToDisplay(pose, landmarks[joint], out dx, out dy);
        }

        /// <summary>
        /// 单个相机像素点 → 可见画面归一化（bbox 用）：NaN / Inf / (0,0) 哨兵 / 跑出画面 1/4 之外一律判失败，
        /// 其余走 <see cref="ToDisplay"/> 同一套 cover 映射。颈点（PoseDebug.Neck）不经过 Landmarks，走这里。
        /// </summary>
        private bool PointToDisplay(PoseDebug pose, Vector2 px, out float dx, out float dy)
        {
            dx = 0f;
            dy = 0f;
            if (float.IsNaN(px.x) || float.IsNaN(px.y)) return false;
            if (float.IsInfinity(px.x) || float.IsInfinity(px.y)) return false;
            if (px.x == 0f && px.y == 0f) return false;
            if (!ToDisplay(pose, px, out dx, out dy)) return false;

            if (dx < -0.25f || dx > 1.25f || dy < -0.25f || dy > 1.25f) return false;
            return true;
        }

        /// <summary>把一个合法点并进 bbox（纯 min/max 比较，无分配）。</summary>
        private static void Expand(ref float minX, ref float minY, ref float maxX, ref float maxY, float dx, float dy)
        {
            if (dx < minX) minX = dx;
            if (dx > maxX) maxX = dx;
            if (dy < minY) minY = dy;
            if (dy > maxY) maxY = dy;
        }

        private static void PlaceLine(Image img, Vector2 a, Vector2 b, float thickness)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 1f)
            {
                img.enabled = false;
                return;
            }
            img.enabled = true;
            RectTransform rt = img.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = a + d * 0.5f;
            rt.sizeDelta = new Vector2(len, thickness);
            rt.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        }

        private static void PlaceDot(Image dot, Vector2 p)
        {
            dot.enabled = true;
            RectTransform rt = dot.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = p;
        }

        private static void PlaceLabel(Text label, Vector2 p, float dx, float dy)
        {
            label.enabled = true;
            RectTransform rt = label.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(p.x + dx, p.y + dy);
        }
    }
}
