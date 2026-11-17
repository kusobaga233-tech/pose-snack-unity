using System;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Config;

namespace PoseSnake.UI
{
    /// <summary>
    /// 暂停层（遥控器 Back）：一层压住战场的遮罩 + 「OPTIONS / 局内信息」标题 + 本局数据（长度 / 吞并 / 最长 / 道具）
    /// + 三个遥控器按钮（继续游戏 / 设置 / 返回主界面）。
    /// 玩法职责：暂停时世界不再 Tick（倒计时、复活、道具时长自然冻结，见 WORLD_NOTES §3.4），
    /// 这一层只负责把「已经暂停了」和「这一局打到哪」清楚地摆出来；默认焦点在「继续游戏」，
    /// OK = 继续、Back = 继续（遥控器只有一个返回键，按下就是退出暂停）。
    /// 「返回主界面」是唯一会结束本局的出口：本层只抛 <see cref="LeaveRequested"/>，
    /// 真正的停世界 / 清骨骼绑定 / 回标题由 BootFlow 做（见 BootFlow.LeaveToTitle）。
    /// 遮罩接收点击，避免暂停时误点到后面的镜像框 / 按钮。
    /// </summary>
    public sealed class PauseLayer
    {
        private sealed class StatBox
        {
            public Text Value;
            public UiTextSlot Slot;
        }

        private RectTransform _root;
        private Button _resume;
        private Button _settings;
        private Button _leave;
        private Text _buffText;
        private int _buffKey;
        private StatBox[] _boxes;
        private readonly System.Text.StringBuilder _buff = new System.Text.StringBuilder(48);

        /// <summary>点「继续游戏」（或按 OK / Back）。</summary>
        public event Action ResumeRequested;

        /// <summary>点「设置」。</summary>
        public event Action SettingsRequested;

        /// <summary>点「返回主界面」（结束本局回标题页；清理动作在 BootFlow）。</summary>
        public event Action LeaveRequested;

        /// <summary>根节点（铺满屏幕）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>建遮罩、数据条与遥控器按钮（nav = 遥控器导航层，暂停层默认焦点在「继续游戏」）。</summary>
        public void Build(RectTransform parent, UiNav nav)
        {
            _root = UiKit.NewRect("Pause", parent);
            UiKit.Stretch(_root);

            Image scrim = UiKit.NewImage("Scrim", _root, null, UiKit.ScrimBg);
            UiKit.Stretch(scrim.rectTransform);
            scrim.raycastTarget = true;

            // 面板尺寸对齐参照项目 PauseForm 的 frame（1148×556 @1920×1080 → 我们是 1000×560，
            // 保留自己的暗底面板风格，但把"一屏 60% 宽、三张大卡"的比例搬过来）
            RectTransform content = UiKit.NewRect("Content", _root);
            UiKit.Place(content, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1f), new Vector2(0f, 40f), new Vector2(1000f, 560f));

            Text kicker = UiKit.NewText("Kicker", content, UiTexts.InfoKicker, 18, UiKit.Cyan, TextAnchor.MiddleCenter);
            UiKit.Place(kicker.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(600f, 26f));
            Text title = UiKit.Bold(UiKit.NewText("Title", content, UiTexts.InfoTitle, 40, UiKit.TextMain, TextAnchor.MiddleCenter));
            UiKit.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -30f), new Vector2(700f, 52f));
            Text tip = UiKit.NewText("Tip", content, UiTexts.PauseTip, 16, new Color(0.72f, 0.86f, 0.94f, 0.75f), TextAnchor.MiddleCenter);
            UiKit.Place(tip.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -86f), new Vector2(600f, 22f));

            RectTransform stats = UiKit.NewRect("Stats", content);
            UiKit.Place(stats, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -120f), new Vector2(700f, 210f));
            Image panel = UiKit.NewPanel("Bg", stats, new Color(0.024f, 0.063f, 0.114f, 0.97f));
            UiKit.Stretch(panel.rectTransform);
            Image accent = UiKit.NewLine("Accent", stats, UiKit.Cyan);
            UiKit.Place(accent.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(4f, 210f));

            _boxes = new StatBox[6];
            for (int row = 0; row < 2; row++)
            {
                for (int i = 0; i < 3; i++)
                {
                    int idx = row * 3 + i;
                    float x = 18f + i * 222f;
                    float y = -14f - row * 88f;
                    Image box = UiKit.NewPanel("Box" + idx, stats, new Color(0.047f, 0.11f, 0.18f, 0.75f));
                    UiKit.Place(box.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(206f, 76f));
                    Text key = UiKit.NewText("K" + idx, box.transform, i == 0 ? UiTexts.InfoLength : (i == 1 ? UiTexts.InfoKills : UiTexts.InfoBest),
                        12, UiKit.TextDim, TextAnchor.MiddleLeft);
                    UiKit.Place(key.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -6f), new Vector2(120f, 16f));
                    StatBox b = new StatBox();
                    b.Value = UiKit.NewText("V" + idx, box.transform, "0", 30, UiKit.TextMain, TextAnchor.MiddleLeft);
                    UiKit.Place(b.Value.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -22f), new Vector2(170f, 36f));
                    b.Slot = new UiTextSlot(b.Value);
                    _boxes[idx] = b;
                    if (row == 1) UiKit.SetActive(box.gameObject, false);
                }
            }
            _buffText = UiKit.NewText("Buff", stats, UiTexts.InfoBuffNone, 12, UiKit.TextDim, TextAnchor.MiddleLeft);
            UiKit.Place(_buffText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -186f), new Vector2(660f, 18f));

            // 遥控器操作区：一行三张大卡（继续游戏 / 设置 / 返回主界面），默认焦点「继续游戏」（Back 也是继续）。
            // 尺寸参照 PauseForm：btnContinue 247×196 + 60 间距 → 我们用 260×130（同一"大卡 + 下方说明"的层级），
            // 卡片里上半是大字、下半是副标题，和原作"大图标 + 底部 label"的排版同构。
            RectTransform actions = UiKit.NewRect("Actions", content);
            UiKit.Place(actions, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -336f), new Vector2(840f, 130f));

            _resume = BuildPauseCard(actions, "Resume", UiTexts.PauseResume, UiTexts.PauseResumeSub, 26, 12,
                -290f, UiKit.Lime, UiKit.LimeInk, true);
            _resume.onClick.AddListener(delegate { if (ResumeRequested != null) ResumeRequested(); });

            _settings = BuildPauseCard(actions, "PauseSettings", UiTexts.PauseSettings, UiTexts.PauseSettingsSub, 26, 12,
                0f, new Color(0.031f, 0.086f, 0.157f, 0.96f), new Color(0.85f, 0.95f, 1f, 1f), false);
            _settings.onClick.AddListener(delegate { if (SettingsRequested != null) SettingsRequested(); });

            // 返回主界面：暗红底 + 危险色文字，视觉上与「继续 / 设置」分开（它会结束本局）
            _leave = BuildPauseCard(actions, "PauseLeave", UiTexts.PauseLeave, UiTexts.PauseLeaveSub, 20, 12,
                290f, new Color(0.145f, 0.055f, 0.085f, 0.96f), new Color(1f, 0.80f, 0.85f, 1f), false);
            _leave.onClick.AddListener(delegate { if (LeaveRequested != null) LeaveRequested(); });

            if (nav != null)
            {
                nav.BindButton(UiScreenId.Pause, UiNavSpec.PauseResume, _resume);
                nav.BindButton(UiScreenId.Pause, UiNavSpec.PauseSettings, _settings);
                nav.BindButton(UiScreenId.Pause, UiNavSpec.PauseLeave, _leave);
                nav.Commit(UiScreenId.Pause);
            }
        }

        /// <summary>
        /// 一张暂停大卡（260×150）：上半是大字（主操作），下半是副标题（说明这条会做什么）——
        /// 与参照项目 PauseForm 的「大图标 + 底部 label」同一层级，只是我们用文字代替图标（不搬它的美术）。
        /// </summary>
        private static Button BuildPauseCard(RectTransform row, string name, string label, string sub,
            int labelSize, int subSize, float x, Color bg, Color fg, bool topAccent)
        {
            Button b = UiKit.NewButton(name, row, string.Empty, labelSize, bg, fg);
            UiKit.Place((RectTransform)b.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(x, 0f), new Vector2(260f, 130f));

            Text main = UiKit.NewText("Main", b.transform, label, labelSize, fg, TextAnchor.MiddleCenter);
            UiKit.Place(main.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -24f), new Vector2(244f, 38f));
            UiKit.Bold(main);

            Text subText = UiKit.NewText("Sub", b.transform, sub, subSize,
                new Color(0.72f, 0.86f, 0.94f, 0.78f), TextAnchor.MiddleCenter);
            UiKit.Place(subText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -76f), new Vector2(244f, 24f));

            if (topAccent)
            {
                Image line = UiKit.NewLine("TopLine", b.transform, UiKit.Lime);
                UiKit.PlaceTopStretch(line.rectTransform, 2f, 3f);
            }
            return b;
        }

        /// <summary>显隐暂停层。</summary>
        public void Show(bool visible)
        {
            UiKit.SetActive(_root, visible);
        }

        /// <summary>每帧刷新数据（只在显示时由 UiRoot 调用）。</summary>
        public void Tick(HudModel model)
        {
            if (_root == null || model == null) return;

            _boxes[0].Slot.SetInt(model.Alive1 ? model.Length1 : 0);
            _boxes[1].Slot.SetInt(model.Kills1);
            _boxes[2].Slot.SetInt(model.BestLength);
            int rows = model.Split ? 2 : 1;
            for (int i = 0; i < 3; i++)
            {
                UiKit.SetActive(_boxes[i].Value.transform.parent.gameObject, true);
                if (_boxes[3 + i] != null) UiKit.SetActive(_boxes[3 + i].Value.transform.parent.gameObject, rows > 1);
            }
            if (rows > 1)
            {
                _boxes[3].Slot.SetInt(model.Alive2 ? model.Length2 : 0);
                _boxes[4].Slot.SetInt(model.Kills2);
                _boxes[5].Slot.SetInt(model.BestLength);
            }

            int tenthsB = model.BoostOn1 ? Mathf.RoundToInt(model.BoostLeftSec1 * 10f) : -1;
            int tenthsM = model.MagnetOn1 ? Mathf.RoundToInt(model.MagnetLeftSec1 * 10f) : -1;
            int key = tenthsB * 10000 + tenthsM;
            if (key != _buffKey)
            {
                _buffKey = key;
                _buff.Length = 0;
                _buff.Append(UiTexts.InfoBuffPrefix);
                bool any = false;
                if (tenthsB >= 0)
                {
                    _buff.Append(UiTexts.BuffBoost);
                    _buff.Append(' ');
                    _buff.Append(UiFormat.BuffSeconds(tenthsB * 0.1f));
                    any = true;
                }
                if (tenthsM >= 0)
                {
                    if (any) _buff.Append(" / ");
                    _buff.Append(UiTexts.BuffMagnet);
                    _buff.Append(' ');
                    _buff.Append(UiFormat.BuffSeconds(tenthsM * 0.1f));
                    any = true;
                }
                if (!any) _buff.Append("无");
                _buffText.text = _buff.ToString();
            }
        }
    }
}


