using System;
using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>
    /// 体感启动层：六个可见步骤（①~⑥）+「已等待 N 秒」+ 主操作按钮（取消启动 / 重新尝试），
    /// 失败时给分类原因与解决建议（GDD 3.12-I / II）。
    /// 玩法职责：绝不让玩家面对一个静止画面 —— 每走一步都有进度、等久了有秒数、任何一步卡死都有出口，
    /// 而且产品路径上这个出口**只有遥控器**：OK = 取消 / 重试，Back = 取消；
    /// 「先用方向键玩」这只按钮只在编辑器构建里出现（产品路径上没有键盘）。
    /// 本层只显示与转发点击，真正的启动 / 超时 / 取消由 Boot 决定。
    /// </summary>
    public sealed class BootPanel
    {
        /// <summary>启动中 / 重试后的副标题（遥控器口径，不提键盘）。</summary>
        private const string SubtitleIdle = "站到离镜头 2 米左右、上半身完整入镜；按返回键可取消启动";

        private RectTransform _root;
        private RectTransform _card;
        private Text _title;
        private Text _subtitle;
        private Text _wait;
        private Text[] _markers;
        private Text[] _steps;
        private RectTransform _failure;
        private Text _failureBody;
        private Button _action;
        private Text _actionLabel;
        private Button _keyboard;
        private BootStage _stage;
        private bool _failed;

        /// <summary>点「取消启动」/「重新尝试」。</summary>
        public event Action ActionRequested;

        /// <summary>点「先用方向键玩」。</summary>
        public event Action KeyboardRequested;

        /// <summary>根节点（铺满屏幕）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>是否显示中。</summary>
        public bool Visible
        {
            get { return _root != null && _root.gameObject.activeSelf; }
        }

        /// <summary>建启动层（nav = 遥控器导航层）。</summary>
        public void Build(RectTransform parent, UiNav nav)
        {
            _root = UiKit.NewRect("Boot", parent);
            UiKit.Stretch(_root);
            Image scrim = UiKit.NewImage("Scrim", _root, null, new Color(0.008f, 0.02f, 0.035f, 0.88f));
            UiKit.Stretch(scrim.rectTransform);
            scrim.raycastTarget = true;

            _card = UiKit.NewRect("Card", _root);
            UiKit.Place(_card, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(780f, 470f));
            Image bg = UiKit.NewPanel("Bg", _card, new Color(0.024f, 0.052f, 0.09f, 0.98f));
            UiKit.Stretch(bg.rectTransform);
            Image border = UiKit.NewPanel("Border", _card, new Color(0.337f, 0.910f, 1f, 0.55f));
            UiKit.Stretch(border.rectTransform);
            Image inner = UiKit.NewImage("Inner", border.transform, null, new Color(0.024f, 0.052f, 0.09f, 0.99f));
            UiKit.Stretch(inner.rectTransform, 2f, 2f, 2f, 2f);
            Image top = UiKit.NewLine("Top", _card, UiKit.Cyan);
            UiKit.PlaceTopStretch(top.rectTransform, 0f, 3f);

            Text kicker = UiKit.NewText("Kicker", _card, "MOTION ARENA · 体感启动", 10, UiKit.Cyan, TextAnchor.MiddleLeft);
            UiKit.Place(kicker.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -18f), new Vector2(400f, 16f));
            _title = UiKit.Bold(UiKit.NewText("Title", _card, "正在准备体感…", 24, UiKit.TextMain, TextAnchor.MiddleLeft));
            UiKit.Place(_title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -38f), new Vector2(700f, 32f));
            _subtitle = UiKit.NewText("Sub", _card, SubtitleIdle, 11,
                new Color(0.66f, 0.80f, 0.90f, 0.8f), TextAnchor.MiddleLeft);
            UiKit.Place(_subtitle.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -72f), new Vector2(720f, 18f));

            _markers = new Text[6];
            _steps = new Text[6];
            for (int i = 0; i < 6; i++)
            {
                float y = -104f - i * 38f;
                _markers[i] = UiKit.NewText("Mark" + i, _card, "○", 14, new Color(0.45f, 0.58f, 0.68f, 1f), TextAnchor.MiddleCenter);
                UiKit.Place(_markers[i].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, y), new Vector2(22f, 24f));
                _steps[i] = UiKit.NewText("Step" + i, _card, UiTexts.BootStepText(i + 1), 12,
                    new Color(0.55f, 0.68f, 0.78f, 1f), TextAnchor.MiddleLeft);
                UiKit.Place(_steps[i].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(56f, y), new Vector2(690f, 24f));
            }

            _wait = UiKit.NewText("Wait", _card, string.Empty, 12, UiKit.Gold, TextAnchor.MiddleLeft);
            UiKit.Place(_wait.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(56f, -340f), new Vector2(660f, 18f));

            _failure = UiKit.NewRect("Failure", _card);
            UiKit.Place(_failure, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -356f), new Vector2(724f, 150f));
            Image failureBg = UiKit.NewPanel("Bg", _failure, new Color(0.16f, 0.06f, 0.10f, 0.72f));
            UiKit.Stretch(failureBg.rectTransform);
            Image failureAccent = UiKit.NewLine("Accent", _failure, UiKit.Danger);
            UiKit.Place(failureAccent.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 150f));
            _failureBody = UiKit.NewWrappedText("Body", _failure, string.Empty, 11,
                new Color(1f, 0.82f, 0.87f, 0.95f), TextAnchor.UpperLeft);
            UiKit.Place(_failureBody.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -8f), new Vector2(700f, 136f));
            UiKit.SetActive(_failure, false);

            _action = UiKit.NewButton("Action", _card, UiTexts.CancelBoot, 18, UiKit.Lime, UiKit.LimeInk);
            UiKit.Place((RectTransform)_action.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(28f, 24f), new Vector2(300f, 56f));
            _actionLabel = _action.GetComponentInChildren<Text>();
            _action.onClick.AddListener(delegate { if (ActionRequested != null) ActionRequested(); });
            if (nav != null) nav.BindButton(UiScreenId.Boot, UiNavSpec.BootAction, _action);

            BuildDevKeyboardButton(nav);

            if (nav != null) nav.Commit(UiScreenId.Boot);
            Hide();
        }

        /// <summary>
        /// 启动层的「先用方向键玩」：只有编辑器构建 + 开发开关打开才建。
        /// 产品路径上启动失败只有一个出口 —— 遥控器 OK / Back（失败卡片 + 重新尝试）。
        /// </summary>
        private void BuildDevKeyboardButton(UiNav nav)
        {
            if (!UiDevPolicy.KeyboardFallbackAllowed) return;

            _keyboard = UiKit.NewButton("Keyboard", _card, UiTexts.KeyboardPlay, 16, new Color(0.031f, 0.086f, 0.157f, 0.96f), new Color(0.85f, 0.95f, 1f, 1f));
            UiKit.Place((RectTransform)_keyboard.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-28f, 24f), new Vector2(280f, 56f));
            _keyboard.onClick.AddListener(delegate { if (KeyboardRequested != null) KeyboardRequested(); });
            if (nav != null) nav.BindButton(UiScreenId.Boot, UiNavSpec.BootKeyboard, _keyboard);
        }

        /// <summary>开始一轮启动：回到六步清单的初始状态。</summary>
        public void Begin()
        {
            _stage = BootStage.CameraPermission;
            _failed = false;
            _card.sizeDelta = new Vector2(780f, 470f);
            _title.text = "正在准备体感…";
            _title.color = UiKit.TextMain;
            _subtitle.text = SubtitleIdle;
            UiKit.SetActive(_failure, false);
            UiKit.SetActive(_wait, true);
            _wait.text = string.Empty;
            _actionLabel.text = UiTexts.CancelBoot;
            for (int i = 0; i < 6; i++) SetRow(i, i == 0 ? 1 : 0);
            UiKit.SetActive(_root, true);
        }

        /// <summary>推进到第 stage 步（1~6）并给出已等待秒数。</summary>
        public void SetStage(BootStage stage, float waitedSec)
        {
            if (_root == null) return;
            int index = (int)stage;
            if (index < 1) index = 1;
            if (index > 6) index = 6;
            if ((int)stage != (int)_stage || Mathf.Abs(waitedSec - _lastWait) >= 0.5f)
            {
                _stage = stage;
                _lastWait = waitedSec;
                for (int i = 0; i < 6; i++) SetRow(i, i + 1 < index ? 2 : (i + 1 == index ? 1 : 0));
                // ⑥ 等的不是 SDK 回调，而是「人站进画面」：必须把「在等什么 / 还剩几秒 / 超时会怎样」
                // 直接写在等待行里（只写「已等待 N 秒」玩家不知道自己在等什么，也不知道再等下去会失败）。
                // ①② 仍旧只给秒数：那两步玩家做不了任何事，写攻略只会增加噪音。
                _wait.text = stage == BootStage.InitTracking
                    ? UiTexts.WaitTrackingHint(waitedSec)
                    : UiTexts.WaitSuffix(waitedSec).TrimStart(' ', '·');
            }
        }

        private float _lastWait;

        private void SetRow(int index, int state)
        {
            // state: 0 = 未开始 / 1 = 进行中 / 2 = 已完成 / 3 = 失败
            Text marker = _markers[index];
            Text text = _steps[index];
            if (state == 2)
            {
                marker.text = "√";
                marker.color = UiKit.Lime;
                text.color = new Color(0.70f, 1f, 0.55f, 0.85f);
            }
            else if (state == 1)
            {
                marker.text = "▶";
                marker.color = UiKit.Cyan;
                text.color = UiKit.TextMain;
            }
            else if (state == 3)
            {
                marker.text = "×";
                marker.color = UiKit.Danger;
                text.color = UiKit.Danger;
            }
            else
            {
                marker.text = "○";
                marker.color = new Color(0.45f, 0.58f, 0.68f, 1f);
                text.color = new Color(0.55f, 0.68f, 0.78f, 1f);
            }
        }

        /// <summary>启动失败：分类原因 + 解决建议 + 遥控器出口（OK = 重新尝试，Back = 取消回标题）。</summary>
        public void ShowFailure(BootFailureKind kind, string detail)
        {
            _failed = true;
            BootFailureInfo info = BootFailureInfo.For(kind);
            _card.sizeDelta = new Vector2(780f, 650f);
            _title.text = info.Title;
            _title.color = UiKit.Danger;
            _subtitle.text = "先定位原因，再决定怎么玩";
            int stageIndex = Mathf.Clamp((int)_stage, 1, 6);
            for (int i = 0; i < 6; i++) SetRow(i, i + 1 < stageIndex ? 2 : (i + 1 == stageIndex ? 3 : 0));
            UiKit.SetActive(_wait, false);

            System.Text.StringBuilder sb = new System.Text.StringBuilder(320);
            sb.Append("可能的原因\n");
            for (int i = 0; i < info.Reasons.Length; i++) sb.Append("· ").Append(info.Reasons[i]).Append('\n');
            sb.Append("怎么修\n");
            for (int i = 0; i < info.Fixes.Length; i++) sb.Append("· ").Append(info.Fixes[i]).Append('\n');
            if (!string.IsNullOrEmpty(detail)) sb.Append("诊断：").Append(detail);
            _failureBody.text = sb.ToString();
            UiKit.SetActive(_failure, true);
            _actionLabel.text = UiTexts.RetryBoot;
            UiKit.SetActive(_root, true);
        }

        /// <summary>收起启动层。</summary>
        public void Hide()
        {
            UiKit.SetActive(_root, false);
        }

        /// <summary>当前是否处于失败态（决定 Action 按钮发的是重试还是取消）。</summary>
        public bool Failed
        {
            get { return _failed; }
        }

        /// <summary>当前步骤。</summary>
        public BootStage Stage
        {
            get { return _stage; }
        }

        /// <summary>重新尝试后回到进行中的外观。</summary>
        public void ClearFailure()
        {
            _failed = false;
            _card.sizeDelta = new Vector2(780f, 470f);
            _title.text = "正在准备体感…";
            _title.color = UiKit.TextMain;
            _subtitle.text = SubtitleIdle;
            UiKit.SetActive(_failure, false);
            UiKit.SetActive(_wait, true);
            _actionLabel.text = UiTexts.CancelBoot;
        }
    }
}



