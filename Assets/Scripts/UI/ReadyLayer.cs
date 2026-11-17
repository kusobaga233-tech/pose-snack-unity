using System;
using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>
    /// 准备层（等举手）：参照 1024《蟹蟹大冒险》KinestheticInfoForm.FindPlayerForm 的信息层级做的 —
    /// **每名玩家一张竖卡**（摄像头画面 + 1P/2P 角标 + 状态文案 + 举手进度条 + 「已就绪」标签），
    /// 整层从屏幕下方滑入（0.3s OutQuad，与原作 DOAnchorPosY(0, 0.3f).SetEase(Ease.OutQuad) 同参数）。
    /// 玩法职责：
    ///   · 把「正在准备 → 请站进画面 → 正在锁定 → 已锁定请举手 → 准备完成」这条状态链**每名玩家各显示一份**，
    ///     玩家不用猜"我现在算不算数"（原作 KinestheticForm.WaitingPlayers / RaiseHand / Ready 三个文案的同一件事）；
    ///   · 只显示、不判定：锁定与否由 BootFlow 的 PoseBinder 决定，举手进度来自 PoseDebug.RaiseTimerSec，
    ///     本层只做归一化（UiRules.RaiseFill）与显示，绝不改世界 / 输入状态；
    ///   · 本层是「无焦点」的（不注册到 UiNav）：准备阶段遥控器只剩返回键（暂停），没有可聚焦控件。
    /// </summary>
    public sealed class ReadyLayer
    {
        /// <summary>一张玩家卡（原作 player_1 / player_2 的等价物）。</summary>
        private sealed class SlotCard
        {
            public RectTransform Root;
            public Image Border;
            public Image Accent;
            public RawImage Camera;
            public Text Tag;
            public Text State;
            public RectTransform Fill;
            public GameObject ReadyTag;
            public Text ReadyLabel;
            public bool Seen;
            public bool Bound;
            public bool Ready;
            public float FillValue;
            public float Pop;
            public bool WasReady;
        }

        /// <summary>滑入时长（秒）——与参照项目 FindPlayerForm 的 0.3s 一致。</summary>
        public const float SlideSec = 0.3f;

        /// <summary>「已就绪」标签的弹出时长（秒）——与参照项目 0.3s OutBack 一致。</summary>
        public const float PopSec = 0.3f;

        /// <summary>卡片尺寸（参照项目 cameraTex 428x624 的 0.75 缩放，保持竖卡比例）。</summary>
        public const float CardW = 320f;
        public const float CardH = 440f;

        /// <summary>卡片里摄像头显示区的尺寸（Camera / CameraBg 两个节点都用它，uvRect 的 cover 也按它算）。</summary>
        public const float CameraW = 288f;
        public const float CameraH = 218f;

        /// <summary>双人卡片中心距（参照项目 ±388，按我们 320 宽的卡片收到 ±200）。</summary>
        public const float CardHalfGap = 200f;

        private RectTransform _root;
        private RectTransform _cardsRoot;
        private Text _title;
        private Text _subtitle;
        private Text _hint;
        private SlotCard[] _cards;
        private int _playerCount = 1;
        private bool _visible;
        private float _slide;
        private bool _hasShown;

        // ---- 颜色（沿用我们的 UI 配色，不搬参照项目的贴图）----
        private static readonly Color CardBg = new Color(0.024f, 0.052f, 0.09f, 0.94f);
        private static readonly Color CardBorderIdle = new Color(0.337f, 0.910f, 1f, 0.28f);
        private static readonly Color CardBorderBound = new Color(0.337f, 0.910f, 1f, 0.75f);
        private static readonly Color CardBorderReady = new Color(0.71f, 1f, 0.34f, 0.95f);
        private static readonly Color TagDim = new Color(0.66f, 0.82f, 0.92f, 0.85f);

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

        /// <summary>建准备层（父节点 = Canvas 根；本层在 HUD 之上、暂停层之上）。</summary>
        public void Build(RectTransform parent)
        {
            _root = UiKit.NewRect("Ready", parent);
            UiKit.Stretch(_root);

            Image scrim = UiKit.NewImage("Scrim", _root, null, new Color(0.012f, 0.026f, 0.045f, 0.72f));
            UiKit.Stretch(scrim.rectTransform);
            scrim.raycastTarget = true;

            _title = UiKit.Bold(UiKit.NewText("Title", _root, UiTexts.ReadyTitle, 40,
                Color.Lerp(UiKit.Lime, UiKit.Cyan, 0.35f), TextAnchor.MiddleCenter));
            UiKit.Place(_title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -96f), new Vector2(900f, 52f));
            _subtitle = UiKit.NewText("Subtitle", _root, UiTexts.ReadySubtitle, 15,
                new Color(0.80f, 0.92f, 0.98f, 0.85f), TextAnchor.MiddleCenter);
            UiKit.Place(_subtitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -140f), new Vector2(1100f, 24f));

            _cardsRoot = UiKit.NewRect("Cards", _root);
            UiKit.Stretch(_cardsRoot);

            _cards = new SlotCard[2];
            for (int i = 0; i < 2; i++) _cards[i] = BuildCard(i);

            _hint = UiKit.NewText("Hint", _root, string.Empty, 14, new Color(0.78f, 0.92f, 0.98f, 0.9f), TextAnchor.MiddleCenter);
            UiKit.Place(_hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 56f), new Vector2(1300f, 22f));
            _hint.text = UiTexts.ReadyHint;

            Hide();
        }

        private SlotCard BuildCard(int index)
        {
            SlotCard c = new SlotCard();
            c.Root = UiKit.NewRect("Player" + (index + 1), _cardsRoot);
            UiKit.Place(c.Root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -18f), new Vector2(CardW, CardH));

            Image bg = UiKit.NewPanel("Bg", c.Root, CardBg);
            UiKit.Stretch(bg.rectTransform);
            c.Border = UiKit.NewPanel("Border", c.Root, CardBorderIdle);
            UiKit.Stretch(c.Border.rectTransform);
            Image inner = UiKit.NewImage("Inner", c.Border.transform, null, CardBg);
            UiKit.Stretch(inner.rectTransform, 2f, 2f, 2f, 2f);
            c.Accent = UiKit.NewLine("Accent", c.Root, UiKit.Cyan);
            UiKit.PlaceTopStretch(c.Accent.rectTransform, 0f, 3f);

            // 摄像头画面（与镜像框同一份 Texture，UI 翻 X = 照镜子）。
            // 背景与 RawImage 必须平级：UGUI 里子节点画在父节点之上，把背景做成子节点会把画面盖掉。
            Image viewBg = UiKit.NewImage("CameraBg", c.Root, null, new Color(0.03f, 0.06f, 0.10f, 1f));
            UiKit.Place(viewBg.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(CameraW, CameraH));
            RectTransform view = UiKit.NewRect("Camera", c.Root);
            UiKit.Place(view, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(CameraW, CameraH));
            c.Camera = view.gameObject.AddComponent<RawImage>();
            // uvRect 与局内镜像框共用同一套算法（UiKit.ApplyCameraUv）：Android 的 SDK 原生纹理是 X/Y 双反，
            // 只翻 X 会变成「上下颠倒」；同时按 cover 裁切，保持相机画面比例、不压扁。
            UiKit.ApplyCameraUv(c.Camera, CameraW / CameraH);
            c.Camera.color = Color.white;
            c.Camera.enabled = false;

            c.Tag = UiKit.Bold(UiKit.NewText("Tag", c.Root, index == 0 ? UiTexts.Player1Tag : UiTexts.Player2Tag,
                18, UiKit.Lime, TextAnchor.MiddleLeft));
            UiKit.Place(c.Tag.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -16f), new Vector2(60f, 24f));

            c.State = UiKit.NewText("State", c.Root, UiTexts.ReadyWaiting, 17, UiKit.TextMain, TextAnchor.MiddleCenter);
            UiKit.Place(c.State.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -248f), new Vector2(290f, 24f));

            Image track;
            c.Fill = UiKit.NewProgress("Progress", c.Root, new Color(0.09f, 0.18f, 0.26f, 1f), UiKit.Lime, out track);
            UiKit.Place(track.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -282f), new Vector2(260f, 10f));
            UiKit.SetProgress(c.Fill, 0f);

            // 「已就绪」标签：默认隐藏，准备完成时弹出（原作 tag 的 scale 0→1 + 旋转一圈）
            RectTransform tagRoot = UiKit.NewRect("ReadyTag", c.Root);
            UiKit.Place(tagRoot, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -344f), new Vector2(150f, 46f));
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

            return c;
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
            UiKit.SetActive(_root, true);

            for (int i = 0; i < _cards.Length; i++)
            {
                SlotCard c = _cards[i];
                bool on = i < _playerCount;
                UiKit.SetActive(c.Root, on);
                if (!on) continue;
                c.Root.anchoredPosition = new Vector2(i == 0 ? -CardHalfGap : CardHalfGap, -18f);
            }
            if (_playerCount == 1) _cards[0].Root.anchoredPosition = new Vector2(0f, -18f);

            for (int i = 0; i < _cards.Length; i++) ResetCard(_cards[i]);
            _hint.text = UiTexts.ReadyHint;
            ApplySlide();
        }

        /// <summary>隐藏准备层（开局 / 取消 / 回标题）。</summary>
        public void Hide()
        {
            _visible = false;
            if (_root != null) UiKit.SetActive(_root, false);
        }

        /// <summary>写入一个槽位的准备状态（每帧由 BootFlow 推；值不变时不重绘文字）。</summary>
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

            string text = UiTexts.ReadyState(seen, bound, ready);
            if (c.State.text != text)
            {
                c.State.text = text;
                c.State.color = ready ? UiKit.Lime : (bound ? UiKit.TextMain : TagDim);
            }
            c.Border.color = ready ? CardBorderReady : (bound ? CardBorderBound : CardBorderIdle);
            c.Accent.color = ready ? UiKit.Lime : UiKit.Cyan;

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
            SlotCard c = _cards[index];
            if (c == null || c.Camera == null) return;
            c.Camera.texture = texture;
            c.Camera.enabled = texture != null;
            // 纹理一换（首帧 / 分辨率变化）就重算一次 uvRect：保比例 + 平台方向，不每帧重算。
            float aspect = CameraW / CameraH;
            RectTransform rt = c.Camera.rectTransform;
            if (rt != null && rt.rect.height > 1f && rt.rect.width > 1f) aspect = rt.rect.width / rt.rect.height;
            UiKit.ApplyCameraUv(c.Camera, aspect);
        }

        /// <summary>每帧：滑入 + 「已就绪」弹出（只在显示时由 UiRoot 调用）。</summary>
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

            for (int i = 0; i < _cards.Length; i++)
            {
                SlotCard c = _cards[i];
                if (c == null || !c.ReadyTag.activeSelf) continue;
                if (c.Pop >= PopSec) continue;
                c.Pop += realDt;
                float t = c.Pop >= PopSec ? 1f : c.Pop / PopSec;
                float eased = EaseOutBack(t);
                c.ReadyTag.transform.localScale = new Vector3(eased, eased, 1f);
                c.ReadyTag.transform.localRotation = Quaternion.Euler(0f, 0f, -360f * (1f - t));
            }
        }

        // ------------------------------------------------------------------
        // 内部
        // ------------------------------------------------------------------

        private void ResetCard(SlotCard c)
        {
            if (c == null) return;
            c.Seen = false;
            c.Bound = false;
            c.Ready = false;
            c.WasReady = false;
            c.Pop = PopSec;
            c.FillValue = 0f;
            if (c.Fill != null) UiKit.SetProgress(c.Fill, 0f);
            if (c.State != null)
            {
                c.State.text = UiTexts.ReadyWaiting;
                c.State.color = TagDim;
            }
            if (c.Border != null) c.Border.color = CardBorderIdle;
            if (c.Accent != null) c.Accent.color = UiKit.Cyan;
            if (c.ReadyTag != null)
            {
                UiKit.SetActive(c.ReadyTag, false);
                c.ReadyTag.transform.localScale = Vector3.one;
                c.ReadyTag.transform.localRotation = Quaternion.identity;
            }
        }

        private void ApplySlide()
        {
            if (_cardsRoot == null) return;
            float t = SlideSec <= 0.0001f ? 1f : _slide / SlideSec;
            float eased = EaseOutQuad(t);
            // 从屏幕下方 760 进来（0.3s，OutQuad）——与参照项目 findPlayerRootOpenPosY=1400 → 0 的手法一致
            _cardsRoot.anchoredPosition = new Vector2(0f, -760f * (1f - eased));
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