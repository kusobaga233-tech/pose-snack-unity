using System;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Config;
using PoseSnake.Input;

namespace PoseSnake.UI
{
    /// <summary>
    /// 镜像框（摄像头画面占位 + 上半身骨架 + 四角取景框 + LIVE 呼吸点 + 1P/2P 徽标 + 速度倍率条 + 举手准备进度）。
    /// 玩法职责：把「识别到底有没有在工作」直接画给玩家看，同时是「点一下展开局内信息」的热区。
    /// 尺寸口径 = Web 原版 <c>#uiBar .cam-box</c>（单人 320×180 = 16:9，双人 268×150.75，同一个 16:9 比例），
    /// 由 <see cref="HudView"/> 按 <see cref="HudLayout"/> 传进来；画面本身由 SDK / Boot 通过 SetCameraTexture 注入，
    /// 没有画面就显示灰色占位与「摄像头未就绪」，绝不假装有画面。
    /// 骨架坐标来自 PoseDebug.Landmarks（已是镜像后的相机像素坐标），
    /// 这里按 object-fit: cover 的同一套映射铺进框里（对应 pose.js 的 drawSkeleton）。
    /// 所有线段 / 圆点都是预建的 Image，逐帧只改位置与显隐，不产生 GC。
    /// </summary>
    public sealed class MirrorPanel
    {
        private const int BoneCount = 8;
        private const int DotCount = 3;
        private const float BoneThickness = 3f;
        private const float RulerThickness = 1.8f;
        private const float ArmThickness = 2.6f;

        /// <summary>速度条底带高度（Web <c>#uiBar .cam-box .cam-speed height: 42px</c>）。</summary>
        private const float SpeedStripH = 42f;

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
        private RectTransform _overlay;
        private RawImage _feed;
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
        private float _w;
        private float _h;
        private bool _lastReadyDone;

        /// <summary>根节点（由 HudView 摆放）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>建一个镜像框。onClick 是「点镜像框展开 / 收起局内信息」的回调。</summary>
        public void Build(RectTransform parent, int playerIndex, bool split, float width, float height, Action onClick)
        {
            _root = UiKit.NewRect("Mirror" + (playerIndex + 1), parent);
            _w = width;
            _h = height;
            _root.sizeDelta = new Vector2(_w, _h);

            Image bg = UiKit.NewPanel("Bg", _root, new Color(0.02f, 0.04f, 0.07f, 0.96f));
            UiKit.Stretch(bg.rectTransform);
            // 边框：Web border 2px rgba(86,232,255,.55)；这里用「外圈描边 + 内层实底」模拟
            Image border = UiKit.NewPanel("Border", _root, new Color(0.337f, 0.910f, 1f, 0.55f));
            UiKit.Stretch(border.rectTransform);
            Image inner = UiKit.NewPanel("Inner", border.rectTransform, new Color(0.01f, 0.02f, 0.04f, 1f));
            UiKit.Stretch(inner.rectTransform, 2f, 2f, 2f, 2f);

            _placeholder = UiKit.NewImage("Placeholder", _root, null, UiKit.PlaceholderBg);
            UiKit.Stretch(_placeholder.rectTransform, 2f, 2f, 2f, 2f);
            _placeholderText = UiKit.NewText("PlaceholderText", _root, UiTexts.CameraNotReady, 14,
                new Color(0.62f, 0.70f, 0.76f, 1f), TextAnchor.MiddleCenter);
            UiKit.Stretch(_placeholderText.rectTransform, 8f, 8f, 8f, 8f);

            // 摄像头画面（RawImage；uvRect 的 cover 裁切 + 镜像方向统一走 UiKit.ApplyCameraUv）
            RectTransform feedRt = UiKit.NewRect("Feed", _root);
            UiKit.Stretch(feedRt, 2f, 2f, 2f, 2f);
            _feed = feedRt.gameObject.AddComponent<RawImage>();
            _feed.raycastTarget = false;
            _feed.color = new Color(0.72f, 0.78f, 0.82f, 1f);
            // uvRect：Android 的 SDK 原生纹理是 X/Y 双反（CameraImageOrientation.BottomLeftFlippedBoth），
            // 只翻 X 会变成"左右对、上下颠倒"。这里按平台给两种 UV：
            //   · Android：Rect(1,1,-1,-1) = 只翻 Y → 净效果与骨架（ForceMirror 后是水平镜像 + y 向下）一致
            //   · 其它（Editor Bridge JPEG）：保持原来的水平镜像
            _feed.uvRect = Application.platform == RuntimePlatform.Android
                ? new Rect(1f, 1f, -1f, -1f)
                : new Rect(1f, 0f, -1f, 1f);
            _feed.enabled = false;

            // 骨架层（相对中心定位，坐标为「框内像素 - 中心」）
            _overlay = UiKit.NewRect("Overlay", _root);
            UiKit.Stretch(_overlay, 2f, 2f, 2f, 2f);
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

            BuildCorners();

            // 摄像头录制点（Web .cam-rec：右上 9/9，14×14 呼吸红点）+ LIVE 文案（本工程补充）
            _liveDot = UiKit.NewImage("LiveDot", _root, UiKit.CircleSprite(), UiKit.Danger);
            UiKit.Place(_liveDot.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-9f, -9f), new Vector2(14f, 14f));
            Text liveText = UiKit.NewText("LiveText", _root, UiTexts.LiveTag, 10,
                new Color(1f, 0.62f, 0.72f, 0.95f), TextAnchor.MiddleRight);
            UiKit.Place(liveText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-27f, -8f), new Vector2(44f, 14f));

            // 1P / 2P 徽标（Web .cam-tag：左上 8/9，只有双人模式显示）
            _tagBg = UiKit.NewPanel("TagBg", _root, new Color(0.016f, 0.039f, 0.078f, 0.82f));
            _tag = UiKit.NewText("Tag", _tagBg.transform, playerIndex == 0 ? UiTexts.Player1Tag : UiTexts.Player2Tag,
                10, UiKit.Lime, TextAnchor.MiddleCenter);
            UiKit.Stretch(_tag.rectTransform, 2f, 0f, 2f, 0f);
            UiKit.Place(_tagBg.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(9f, -8f), new Vector2(32f, 20f));
            Image tagEdge = UiKit.NewPanel("TagEdge", _tagBg.transform, new Color(0.714f, 1f, 0.341f, 0.62f));
            UiKit.Stretch(tagEdge.rectTransform);
            tagEdge.raycastTarget = false;
            UiKit.SetActive(_tagBg, split);

            // 速度条：底部整条 42 高的暗带（Web .cam-speed），左侧 26px 读数 + 右侧 10px 轨道
            Image strip = UiKit.NewImage("SpeedStrip", _root, null, new Color(0.008f, 0.039f, 0.078f, 0.72f));
            RectTransform stripRt = strip.rectTransform;
            stripRt.anchorMin = new Vector2(0f, 0f);
            stripRt.anchorMax = new Vector2(1f, 0f);
            stripRt.pivot = new Vector2(0.5f, 0f);
            stripRt.offsetMin = new Vector2(2f, 2f);
            stripRt.offsetMax = new Vector2(-2f, 2f + SpeedStripH);
            Image track = UiKit.NewImage("SpeedTrack", strip.transform, UiKit.RoundSprite(2), new Color(0.024f, 0.086f, 0.141f, 0.86f));
            RectTransform trackRt = track.rectTransform;
            trackRt.anchorMin = new Vector2(0f, 0.5f);
            trackRt.anchorMax = new Vector2(1f, 0.5f);
            trackRt.pivot = new Vector2(0f, 0.5f);
            trackRt.offsetMin = new Vector2(104f, -5f);
            trackRt.offsetMax = new Vector2(-12f, 5f);
            Image fill = UiKit.NewImage("SpeedFill", track.transform, UiKit.RoundSprite(2), UiKit.Cyan);
            _speedFill = fill.rectTransform;
            UiKit.SetProgress(_speedFill, 0.4f);

            _speedValue = UiKit.NewText("SpeedValue", strip.transform, "1.00×", 26, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(_speedValue.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(12f, 0f), new Vector2(92f, 30f));
            UiKit.Bold(_speedValue);
            _speedSlot = new UiTextSlot(_speedValue);

            // 举手准备进度：只在等待开局时出现，压在速度条上方
            _readyRoot = UiKit.NewRect("Ready", _root);
            RectTransform readyRt = _readyRoot;
            readyRt.anchorMin = new Vector2(0f, 0f);
            readyRt.anchorMax = new Vector2(1f, 0f);
            readyRt.pivot = new Vector2(0.5f, 0f);
            readyRt.offsetMin = new Vector2(12f, SpeedStripH + 8f);
            readyRt.offsetMax = new Vector2(-12f, SpeedStripH + 24f);
            Image readyBg = UiKit.NewImage("ReadyBg", _readyRoot, UiKit.RoundSprite(3), new Color(0.05f, 0.1f, 0.15f, 0.9f));
            UiKit.Stretch(readyBg.rectTransform);
            _readyLabel = UiKit.NewText("ReadyLabel", _readyRoot, UiTexts.RaiseReady, 10,
                new Color(0.82f, 0.95f, 1f, 0.95f), TextAnchor.MiddleLeft);
            UiKit.Stretch(_readyLabel.rectTransform, 6f, 0f, 76f, 0f);
            Image readyTrack = UiKit.NewImage("ReadyTrack", _readyRoot, UiKit.RoundSprite(2), new Color(1f, 1f, 1f, 0.16f));
            RectTransform readyTrackRt = readyTrack.rectTransform;
            readyTrackRt.anchorMin = new Vector2(1f, 0.5f);
            readyTrackRt.anchorMax = new Vector2(1f, 0.5f);
            readyTrackRt.pivot = new Vector2(1f, 0.5f);
            readyTrackRt.anchoredPosition = new Vector2(-5f, 0f);
            readyTrackRt.sizeDelta = new Vector2(76f, 5f);
            _readyFillImage = UiKit.NewImage("ReadyFill", readyTrack.transform, UiKit.RoundSprite(2), UiKit.Lime);
            _readyFill = _readyFillImage.rectTransform;
            UiKit.SetProgress(_readyFill, 0f);
            UiKit.SetActive(_readyRoot, false);

            // 未识别原因（骨架画不出来时，至少知道是「没人」还是「肩不可见」）
            _reason = UiKit.NewText("Reason", _root, string.Empty, 13, new Color(1f, 0.72f, 0.80f, 1f), TextAnchor.MiddleCenter);
            UiKit.Place(_reason.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -34f),
                new Vector2(_w - 20f, 18f));

            // 点击热区：点镜像框 = 展开 / 收起局内信息（放在最上层，保证整块都能点）
            Image click = UiKit.NewImage("Click", _root, null, new Color(0f, 0f, 0f, 0f));
            UiKit.Stretch(click.rectTransform);
            click.raycastTarget = true;
            Button button = click.gameObject.AddComponent<Button>();
            button.targetGraphic = click;
            button.transition = Selectable.Transition.None;
            UiKit.NavOff(button);
            if (onClick != null) button.onClick.AddListener(delegate { onClick(); });
        }

        /// <summary>
        /// 改镜像框尺寸（单人 320×180 ↔ 双人 268×150.75 切换时由 HudView 调）。
        /// 骨架的 cover 映射与摄像头 uvRect 都按宽高实时算，所以这里必须同步 <see cref="_w"/> / <see cref="_h"/>，
        /// 否则会出现「画面裁切变了、骨架还按旧框算」的错位。
        /// </summary>
        public void SetSize(float width, float height)
        {
            if (width <= 1f || height <= 1f) return;
            if (Mathf.Abs(width - _w) < 0.01f && Mathf.Abs(height - _h) < 0.01f) return;
            _w = width;
            _h = height;
            if (_root != null) _root.sizeDelta = new Vector2(_w, _h);
            if (_reason != null) _reason.rectTransform.sizeDelta = new Vector2(_w - 20f, 18f);
            ApplyFeedUv();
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
        /// 按「cover」算 uvRect：保持相机画面比例、裁掉多余部分（不压扁）。
        /// 方向 / 裁切的算法统一在 <see cref="UiKit.ApplyCameraUv"/>（准备层的摄像头卡共用同一份）：
        ///   · Android 原生纹理是 X/Y 双反 → 负宽 + 负高（画面呈照镜子效果，与 ForceMirror 后的骨架一致）
        ///   · 其它平台（Editor Bridge JPEG / 合成相机图）只翻 X
        /// </summary>
        private void ApplyFeedUv()
        {
            if (_feed == null) return;

            float panelAspect = UiLayout.MirrorW / UiLayout.MirrorH;   // 16:9 兜底（单人与双人同一个比例）
            RectTransform feedRt = _feed.rectTransform;
            if (feedRt != null && feedRt.rect.height > 1f && feedRt.rect.width > 1f)
            {
                panelAspect = feedRt.rect.width / feedRt.rect.height;
            }

            UiKit.ApplyCameraUv(_feed, panelAspect);
        }

        /// <summary>
        /// 每帧刷新。speedScale = 当前体感倍率（0.65~1.80），raise01 = 举手进度 0~1，
        /// showReady = 是否处于「等待开局」阶段。
        /// </summary>
        public void Tick(PoseDebug pose, bool cameraReady, float speedScale, float raise01, bool showReady, bool split)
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

            UiKit.SetActive(_tagBg, split);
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
        /// 相机帧尺寸拿不到时用 GameConfig.Pose.CamWidth/Height 兜底。
        /// </summary>
        private bool MapPoint(PoseDebug pose, Vector2 px, out Vector2 local)
        {
            local = Vector2.zero;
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

            float x = (px.x - offX) * _w / sw;
            float y = (px.y - offY) * _h / sh;
            local = new Vector2(x - _w * 0.5f, _h * 0.5f - y);
            return true;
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

        private void BuildCorners()
        {
            // 四角取景框（Web .cam-frame i：22×22、3px 边框、内缩 5px）
            float len = 22f;
            float thick = 3f;
            float inset = 5f;
            Color c = new Color(0.34f, 0.91f, 1f, 0.9f);
            for (int corner = 0; corner < 4; corner++)
            {
                bool left = corner == 0 || corner == 2;
                bool top = corner == 0 || corner == 1;
                Vector2 anchor = new Vector2(left ? 0f : 1f, top ? 1f : 0f);
                Vector2 pivot = anchor;
                Vector2 sign = new Vector2(left ? 1f : -1f, top ? -1f : 1f);
                Image h = UiKit.NewLine("CornerH" + corner, _root, c);
                UiKit.Place(h.rectTransform, anchor, pivot, new Vector2(sign.x * inset, sign.y * inset), new Vector2(len, thick));
                Image v = UiKit.NewLine("CornerV" + corner, _root, c);
                UiKit.Place(v.rectTransform, anchor, pivot, new Vector2(sign.x * inset, sign.y * inset), new Vector2(thick, len));
            }
        }
    }
}
