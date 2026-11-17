using System.Text;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Config;
using PoseSnake.Input;

namespace PoseSnake.UI
{
    /// <summary>
    /// 局内 HUD 总装：顶部界面带（镜像框 ×1/×2 + 剩余时间 + 我的名次 ×1/×2 + 道具条）、
    /// 右上状态与展开信息层、左下实时榜单与小地图、底部常驻按键提示条、提示 toast。
    /// 玩法职责：
    ///   · 只按 <see cref="HudModel"/> 画，不直接读 GameWorld 内部；所有读数走 UiTextSlot 的脏检查；
    ///   · 双人模式按照 <see cref="HudLayout"/> 左右镜像、单人隐藏全部 2P 元素；
    ///   · 界面带整条是半透明叠加层（不重排相机视口），所以不遮挡战场中央；
    ///   · 「最后 10 秒」的提示在这里只弹一次（不依赖世界事件，重开由 ResetRound 复位）。
    /// </summary>
    public sealed class HudView
    {
        private sealed class RankBlock
        {
            public RectTransform Root;
            public Text Key;
            public Text Value;
            public Text Arrow;
            public Text Total;
            public UiTextSlot ValueSlot;
            public UiTextSlot ArrowSlot;
            public RankTrend Trend;
        }

        private sealed class BuffChip
        {
            public RectTransform Root;
            public Image Accent;
            public Text TimeText;
            public UiTextSlot TimeSlot;
            public RectTransform Fill;
        }

        private RectTransform _root;
        private HudLayout _layout;

        private MirrorPanel _mirror1;
        private MirrorPanel _mirror2;
        private Text _mirrorCaption1;
        private Text _mirrorCaption2;
        private RankBlock _rank1;
        private RankBlock _rank2;
        private BuffChip _boost1;
        private BuffChip _magnet1;
        private BuffChip _boost2;
        private BuffChip _magnet2;
        private UiTextSlot _timeSlot;
        private Image _timeDiamond;
        private Image _statusDot;
        private Text _statusText;
        private UiTextSlot _statusSlot;
        private HudPhase _lastPhase;

        private RectTransform _info;
        private Text[] _infoTags;
        private Text[] _infoLabels;
        private Text[] _infoValues;
        private UiTextSlot[] _infoSlots;
        private Image _infoAccent;
        private Text _infoBuff1;
        private Text _infoBuff2;
        private int _buffKey1;
        private int _buffKey2;
        private readonly StringBuilder _buffBuilder = new StringBuilder(48);

        private LeaderboardView _leader;
        private MinimapView _minimap;
        private RectTransform _padSingle;
        private RectTransform _padSplit;
        private RectTransform _hintRoot;
        private Text _hintText;
        private Text _perfText;
        private float _perfAccum;
        private int _perfFrames;
        private Unity.Profiling.ProfilerRecorder _perfDrawCalls;
        private Unity.Profiling.ProfilerRecorder _perfVerts;
        private bool _perfRecordersReady;
        private float _hintTimer;

        private bool _infoOpen;
        private bool _lastCallShown;
        private float _lastTimeLeft;
        private bool _visible;
        private int _infoRows;

        /// <summary>根节点（铺满屏幕，自身不接收点击）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>局内信息层是否展开（按 O / 点镜像框切换）。</summary>
        public bool InfoOpen
        {
            get { return _infoOpen; }
        }

        /// <summary>建整套 HUD（1 人或 2 人都建好两套，2P 元素按布局显隐）。</summary>
        public void Build(RectTransform parent, int playerCount)
        {
            int count = playerCount >= 2 ? 2 : 1;
            _layout = UiLayout.Hud(count);

            _root = UiKit.NewRect("Hud", parent);
            UiKit.Stretch(_root);

            BuildBand();

            _mirror1 = new MirrorPanel();
            _mirror1.Build(_root, 0, _layout.Split, delegate { ToggleInfo(); });
            UiKit.Place(_mirror1.Root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(UiLayout.Edge, -10f),
                new Vector2(UiLayout.MirrorW, UiLayout.MirrorH));
            _mirrorCaption1 = MakeMirrorCaption(UiLayout.Hud(1).Mirror1X, UiTexts.MirrorLabel);

            _mirror2 = new MirrorPanel();
            _mirror2.Build(_root, 1, true, delegate { ToggleInfo(); });
            UiKit.Place(_mirror2.Root, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-UiLayout.Edge, -10f),
                new Vector2(UiLayout.MirrorW, UiLayout.MirrorH));
            _mirrorCaption2 = MakeMirrorCaption(UiLayout.Hud(2).Mirror2X, UiTexts.MirrorLabel);

            BuildTime();
            // 性能面板**不建在 HUD 根下**：HUD 在标题 / 准备 / 结算会被整块关掉（UiRoot.ShowReady 等），
            // 而产品口径是「一直显示」。它由 UiRoot 在所有层都建完之后挂到画布根的最上层，见 BuildPerf。
            _rank1 = BuildRank(UiLayout.Hud(1).Rank1X, false);
            _rank2 = BuildRank(UiLayout.Hud(2).Rank2X, true);
            BuildBuffs();
            BuildStatus();
            BuildInfo();
            BuildBottomBar();

            SetInfoOpen(false);
            SetPlayerCount(count);
            SetVisible(true);
        }

        // ------------------------------------------------------------------
        // 搭界面
        // ------------------------------------------------------------------

        private void BuildBand()
        {
            RectTransform band = UiKit.NewRect("Band", _root);
            UiKit.PlaceTopStretch(band, 0f, UiLayout.BandH);
            Image bg = UiKit.NewPanel("BandBg", band, UiKit.BandBg);
            UiKit.Stretch(bg.rectTransform);
            Image bottom = UiKit.NewLine("BandLine", band, new Color(0.337f, 0.910f, 1f, 0.22f));
            UiKit.PlaceBottomStretch(bottom.rectTransform, 0f, 2f);
            Image left = UiKit.NewLine("BandLeft", band, UiKit.Lime);
            UiKit.Place(left.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, new Vector2(3f, UiLayout.BandH));
            Image notch = UiKit.NewLine("BandNotch", band, new Color(0.337f, 0.910f, 1f, 0.35f));
            UiKit.Place(notch.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-6f, -6f), new Vector2(22f, 2f));
            Image notch2 = UiKit.NewLine("BandNotch2", band, new Color(0.337f, 0.910f, 1f, 0.18f));
            UiKit.Place(notch2.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-6f, -12f), new Vector2(12f, 2f));
        }

        private Text MakeMirrorCaption(float anchorX, string text)
        {
            Text t = UiKit.NewText("MirrorCaption", _root, text, 10, new Color(0.72f, 0.90f, 0.97f, 0.72f), TextAnchor.MiddleCenter);
            UiKit.Place(t.rectTransform, new Vector2(anchorX, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -131f),
                new Vector2(UiLayout.MirrorW, 14f));
            return t;
        }

        /// <summary>
        /// 性能面板：FPS、帧耗时、DrawCall、顶点数。这些是判断"卡不卡、是不是渲染瓶颈"最直接的四个数；
        /// DrawCall/顶点靠 ProfilerRecorder 取，取不到（非开发包 / 平台不支持）就自动只显示 FPS 与 ms。
        /// parent 必须是画布根，且**在所有层建完之后**才调：性能面板要永远压在最上面
        /// （准备层的 0.72 遮罩 / 暂停层 / 启动层都盖不住它），也不跟局内 HUD 一起显隐。
        /// </summary>
        public void BuildPerf(RectTransform parent)
        {
            if (parent == null) return;
            _perfText = UiKit.NewText("Perf", parent, string.Empty, 14,
                new Color(0.62f, 0.88f, 0.72f, 0.85f), TextAnchor.MiddleRight);
            UiKit.Place(_perfText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-24f, -132f), new Vector2(380f, 22f));
            // 产品口径：性能面板**一直显示**（正式包也不隐藏），只有明确要求时才关。
            UiKit.SetActive(_perfText.gameObject, true);
        }

        /// <summary>
        /// 每帧刷新性能文本（由 UiRoot 每帧调，与 HUD 根节点的显隐无关）。
        /// 0.25s 聚合一次：太频繁会让文本每帧重排，读数反而跳得没法看。
        /// </summary>
        public void TickPerf(float realDt)
        {
            if (_perfText == null) return;

            if (!_perfRecordersReady)
            {
                _perfRecordersReady = true;
                try
                {
                    _perfDrawCalls = Unity.Profiling.ProfilerRecorder.StartNew(
                        Unity.Profiling.ProfilerCategory.Render, "Draw Calls Count");
                    _perfVerts = Unity.Profiling.ProfilerRecorder.StartNew(
                        Unity.Profiling.ProfilerCategory.Render, "Vertices Count");
                }
                catch (System.Exception)
                {
                    // 平台不支持就直接不显示这两项
                }
            }

            _perfAccum += realDt;
            _perfFrames++;
            if (_perfAccum < 0.25f) return;

            float fps = _perfFrames / Mathf.Max(0.0001f, _perfAccum);
            float ms = 1000f * _perfAccum / Mathf.Max(1, _perfFrames);
            string s = Mathf.RoundToInt(fps) + " FPS   " + ms.ToString("F1") + " ms";
            if (_perfDrawCalls.Valid) s = s + "   DC " + _perfDrawCalls.LastValue;
            if (_perfVerts.Valid)
            {
                long v = _perfVerts.LastValue;
                s = s + "   VTX " + (v >= 1000 ? (v / 1000) + "k" : v.ToString());
            }
            _perfText.text = s;
            _perfAccum = 0f;
            _perfFrames = 0;
        }
        private void BuildTime()
        {
            RectTransform block = UiKit.NewRect("TimeBlock", _root);
            UiKit.Place(block, new Vector2(UiLayout.Hud(1).TimeX, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -4f),
                new Vector2(UiLayout.TimeW, UiLayout.TimeH));
            Text key = UiKit.NewText("TimeKey", block, UiTexts.TimeKey, 18, UiKit.TextDim, TextAnchor.MiddleCenter);
            UiKit.Place(key.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(200f, 18f));
            Text value = UiKit.NewText("TimeValue", block, "2:00", 76, UiKit.TextMain, TextAnchor.MiddleCenter);
            UiKit.Place(value.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(UiLayout.TimeW, 96f));
            UiKit.Bold(value);
            UiKit.AddShadow(value, new Color(0f, 0f, 0f, 0.65f), 2f);
            _timeSlot = new UiTextSlot(value);

            _timeDiamond = UiKit.NewImage("TimeDiamond", _root, UiKit.RoundSprite(2), new Color(0.78f, 0.96f, 1f, 0.9f));
            UiKit.Place(_timeDiamond.rectTransform, new Vector2(UiLayout.Hud(1).TimeX, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -128f), new Vector2(11f, 11f));
            _timeDiamond.rectTransform.localEulerAngles = new Vector3(0f, 0f, 45f);
        }

        private RankBlock BuildRank(float anchorX, bool second)
        {
            RankBlock b = new RankBlock();
            b.Root = UiKit.NewRect(second ? "Rank2" : "Rank1", _root);
            UiKit.Place(b.Root, new Vector2(anchorX, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -10f),
                new Vector2(UiLayout.RankW, 100f));

            b.Key = UiKit.NewText("Key", b.Root, second ? UiTexts.SecondRankKey : UiTexts.MyRankKey, 17, UiKit.TextDim, TextAnchor.MiddleLeft);
            UiKit.Place(b.Key.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(180f, 16f));
            b.Value = UiKit.NewText("Value", b.Root, "1 / 8", 52, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(b.Value.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -18f), new Vector2(190f, 62f));
            UiKit.Bold(b.Value);
            b.ValueSlot = new UiTextSlot(b.Value);
            b.Arrow = UiKit.NewText("Arrow", b.Root, string.Empty, 18, UiKit.Lime, TextAnchor.MiddleLeft);
            UiKit.Place(b.Arrow.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(112f, -24f), new Vector2(44f, 24f));
            b.ArrowSlot = new UiTextSlot(b.Arrow);
            b.Total = UiKit.NewText("Total", b.Root, UiTexts.RankTotalSuffix, 13, new Color(0.62f, 0.75f, 0.84f, 0.6f), TextAnchor.MiddleLeft);
            UiKit.Place(b.Total.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -70f), new Vector2(180f, 18f));
            return b;
        }

        private void BuildBuffs()
        {
            _boost1 = BuildBuffChip(UiLayout.Hud(1).Rank1X, true, UiTexts.BuffBoost, 0);
            _magnet1 = BuildBuffChip(UiLayout.Hud(1).Rank1X, true, UiTexts.BuffMagnet, 1);
            _boost2 = BuildBuffChip(UiLayout.Hud(2).Rank2X, true, UiTexts.BuffBoost, 0);
            _magnet2 = BuildBuffChip(UiLayout.Hud(2).Rank2X, true, UiTexts.BuffMagnet, 1);
        }

        private BuffChip BuildBuffChip(float anchorX, bool top, string name, int index)
        {
            BuffChip c = new BuffChip();
            float y = -86f - index * 32f;
            c.Root = UiKit.NewRect("Buff" + name, _root);
            UiKit.Place(c.Root, new Vector2(anchorX, 1f), new Vector2(0.5f, 1f), new Vector2(0f, y),
                new Vector2(UiLayout.BuffW, UiLayout.BuffH));
            Image bg = UiKit.NewPanel("Bg", c.Root, new Color(0.024f, 0.055f, 0.102f, 0.96f));
            UiKit.Stretch(bg.rectTransform);
            c.Accent = UiKit.NewLine("Accent", c.Root, UiKit.Gold);
            UiKit.Place(c.Accent.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, UiLayout.BuffH));
            Text nm = UiKit.NewText("Name", c.Root, name, 12, UiKit.Gold, TextAnchor.MiddleLeft);
            UiKit.Place(nm.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 2f), new Vector2(80f, 20f));
            c.TimeText = UiKit.NewText("Time", c.Root, "5.0s", 12, UiKit.Gold, TextAnchor.MiddleRight);
            UiKit.Place(c.TimeText.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 2f), new Vector2(70f, 20f));
            c.TimeSlot = new UiTextSlot(c.TimeText);
            Image track = UiKit.NewImage("Bar", c.Root, UiKit.RoundSprite(2), new Color(1f, 1f, 1f, 0.14f));
            UiKit.Place(track.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(6f, 3f), new Vector2(UiLayout.BuffW - 12f, 3f));
            Image fill = UiKit.NewImage("Fill", track.transform, UiKit.RoundSprite(2), UiKit.Gold);
            c.Fill = fill.rectTransform;
            UiKit.SetProgress(c.Fill, 1f);
            if (name == UiTexts.BuffMagnet)
            {
                c.Accent.color = UiKit.Cyan;
                nm.color = UiKit.Cyan;
                c.TimeText.color = UiKit.Cyan;
                fill.color = UiKit.Cyan;
            }
            UiKit.SetActive(c.Root, false);
            return c;
        }

        private void BuildStatus()
        {
            RectTransform block = UiKit.NewRect("Status", _root);
            UiKit.Place(block, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-UiLayout.Edge, -(UiLayout.BandH + 10f)),
                new Vector2(240f, 28f));
            Image bg = UiKit.NewPanel("Bg", block, new Color(0.024f, 0.055f, 0.102f, 0.94f));
            UiKit.Stretch(bg.rectTransform);
            _statusDot = UiKit.NewImage("Dot", block, UiKit.CircleSprite(), UiKit.TextDim);
            UiKit.Place(_statusDot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(10f, 10f));
            _statusText = UiKit.NewText("Text", block, UiTexts.Status(HudPhase.Idle), 13, UiKit.TextMain, TextAnchor.MiddleRight);
            UiKit.Place(_statusText.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(200f, 22f));
            _statusSlot = new UiTextSlot(_statusText);
        }

        private void BuildInfo()
        {
            _info = UiKit.NewRect("Info", _root);
            UiKit.Place(_info, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-UiLayout.Edge, -(UiLayout.BandH + 46f)),
                new Vector2(UiLayout.InfoW, 128f));
            Image bg = UiKit.NewPanel("Bg", _info, new Color(0.016f, 0.035f, 0.055f, 0.97f));
            UiKit.Stretch(bg.rectTransform);
            _infoAccent = UiKit.NewLine("Accent", _info, UiKit.Cyan);
            UiKit.Place(_infoAccent.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 128f));
            Text kicker = UiKit.NewText("Kicker", _info, UiTexts.InfoKicker, 9, UiKit.Cyan, TextAnchor.MiddleLeft);
            UiKit.Place(kicker.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -5f), new Vector2(300f, 14f));
            Text title = UiKit.NewText("Title", _info, UiTexts.InfoTitle, 17, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -18f), new Vector2(320f, 22f));

            _infoTags = new Text[2];
            _infoLabels = new Text[6];
            _infoValues = new Text[6];
            _infoSlots = new UiTextSlot[6];
            for (int row = 0; row < 2; row++)
            {
                float y = -46f - row * 48f;
                _infoTags[row] = UiKit.NewText("PTag" + row, _info, row == 0 ? "1P" : "2P", 10, UiKit.Lime, TextAnchor.MiddleLeft);
                UiKit.Place(_infoTags[row].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, y - 12f), new Vector2(26f, 16f));
                for (int i = 0; i < 3; i++)
                {
                    int idx = row * 3 + i;
                    float x = 38f + i * 126f;
                    Image box = UiKit.NewPanel("Box" + idx, _info, new Color(0.047f, 0.11f, 0.18f, 0.75f));
                    UiKit.Place(box.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(118f, 40f));
                    _infoLabels[idx] = UiKit.NewText("L" + idx, box.transform, i == 0 ? UiTexts.InfoLength : (i == 1 ? UiTexts.InfoKills : UiTexts.InfoBest),
                        10, UiKit.TextDim, TextAnchor.MiddleLeft);
                    UiKit.Place(_infoLabels[idx].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(8f, -3f), new Vector2(80f, 14f));
                    _infoValues[idx] = UiKit.NewText("V" + idx, box.transform, "0", 19, UiKit.TextMain, TextAnchor.MiddleLeft);
                    UiKit.Place(_infoValues[idx].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(8f, -17f), new Vector2(100f, 22f));
                    _infoSlots[idx] = new UiTextSlot(_infoValues[idx]);
                }
            }

            _infoBuff1 = UiKit.NewText("Buff1", _info, UiTexts.InfoBuffNone, 11, UiKit.TextDim, TextAnchor.MiddleLeft);
            UiKit.Place(_infoBuff1.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -94f), new Vector2(UiLayout.InfoW - 24f, 16f));
            _infoBuff2 = UiKit.NewText("Buff2", _info, UiTexts.InfoBuffNone, 11, UiKit.TextDim, TextAnchor.MiddleLeft);
            UiKit.Place(_infoBuff2.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -158f), new Vector2(UiLayout.InfoW - 24f, 16f));
            _infoRows = 1;
        }

        private void BuildBottomBar()
        {
            _minimap = new MinimapView();
            _minimap.Build(_root);
            UiKit.Place(_minimap.Root, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(UiLayout.Edge, UiLayout.Edge),
                new Vector2(UiLayout.MinimapW, UiLayout.MinimapH + 18f));

            _leader = new LeaderboardView();
            _leader.Build(_root);
            UiKit.Place(_leader.Root, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(UiLayout.Edge, UiLayout.Edge + UiLayout.MinimapH + 18f + 10f),
                new Vector2(UiLayout.LeaderW, UiLayout.LeaderHeadH + UiLayout.LeaderRowH * HudModel.MaxRows + 12f));

            _padSingle = BuildPadBar(false);
            _padSplit = BuildPadBar(true);
            UiKit.Place(_padSingle, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(UiLayout.Edge + UiLayout.MinimapW + 16f, UiLayout.Edge), new Vector2(620f, UiLayout.PadH));
            UiKit.Place(_padSplit, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(UiLayout.Edge + UiLayout.MinimapW + 16f, UiLayout.Edge), new Vector2(700f, UiLayout.PadH));

            _hintRoot = UiKit.NewRect("Hint", _root);
            UiKit.Place(_hintRoot, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, UiLayout.ToastY()),
                new Vector2(760f, 34f));
            Image hintBg = UiKit.NewPanel("Bg", _hintRoot, new Color(0.024f, 0.055f, 0.102f, 0.95f));
            UiKit.Stretch(hintBg.rectTransform);
            Image hintAccent = UiKit.NewLine("Accent", _hintRoot, UiKit.Lime);
            UiKit.Place(hintAccent.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, 34f));
            _hintText = UiKit.NewText("Text", _hintRoot, string.Empty, 13, new Color(0.86f, 1f, 0.88f, 1f), TextAnchor.MiddleLeft);
            UiKit.Stretch(_hintText.rectTransform, 14f, 0f, 12f, 0f);
            UiKit.SetActive(_hintRoot, false);
        }

        private RectTransform BuildPadBar(bool split)
        {
            RectTransform bar = UiKit.NewRect(split ? "PadSplit" : "PadSingle", _root);
            Image bg = UiKit.NewPanel("Bg", bar, new Color(0.024f, 0.055f, 0.102f, 0.86f));
            UiKit.Stretch(bg.rectTransform);
            Image accent = UiKit.NewLine("Accent", bar, UiKit.Cyan);
            UiKit.Place(accent.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, UiLayout.PadH));

            string[] keys = split ? UiTexts.PadKeysSplit : UiTexts.PadKeysSingle;
            string[] labels = split ? UiTexts.PadLabelsSplit : UiTexts.PadLabelsSingle;
            float x = 12f;
            for (int i = 0; i < keys.Length && i < labels.Length; i++)
            {
                RectTransform cap = UiKit.NewKeycap(keys[i], bar, 24f);
                UiKit.Place(cap, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x, 0f),
                    new Vector2(UiKit.KeycapWidth(keys[i]), 24f));
                x += UiKit.KeycapWidth(keys[i]) + 6f;
                Text label = UiKit.NewText("Label" + i, bar, labels[i], 11, new Color(0.84f, 0.92f, 0.98f, 0.8f), TextAnchor.MiddleLeft);
                float labelWidth = 10f + labels[i].Length * 12f;
                UiKit.Place(label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(labelWidth, 20f));
                x += labelWidth + 14f;
            }
            return bar;
        }

        // ------------------------------------------------------------------
        // 对外
        // ------------------------------------------------------------------

        /// <summary>整块 HUD 的显隐（标题页 / 结算页隐藏）。</summary>
        public void SetVisible(bool visible)
        {
            _visible = visible;
            UiKit.SetActive(_root, visible);
        }

        /// <summary>是否可见。</summary>
        public bool Visible
        {
            get { return _visible; }
        }

        /// <summary>切单 / 双人布局（双人左右镜像，单人隐藏全部 2P 元素）。</summary>
        public void SetPlayerCount(int playerCount)
        {
            int count = playerCount >= 2 ? 2 : 1;
            _layout = UiLayout.Hud(count);

            UiKit.SetActive(_mirror2.Root, _layout.ShowMirror2);
            UiKit.SetActive(_mirrorCaption2, _layout.ShowMirror2);
            UiKit.SetActive(_rank2.Root, _layout.ShowRank2);
            _rank2.Root.anchorMin = new Vector2(_layout.Split ? _layout.Rank1X : 0.5f, 1f);
            _rank2.Root.anchorMax = _rank2.Root.anchorMin;
            UiKit.SetActive(_boost2.Root, _layout.ShowBuff2);
            UiKit.SetActive(_magnet2.Root, _layout.ShowBuff2);
            UiKit.SetActive(_padSplit, _layout.Split);
            UiKit.SetActive(_padSingle, !_layout.Split);

            // 1P 名次块 / 道具条的锚点跟着布局走（单人贴右、双人靠左半屏）
            SetAnchorX(_rank1.Root, _layout.Rank1X);
            SetAnchorX(_boost1.Root, _layout.Rank1X);
            SetAnchorX(_magnet1.Root, _layout.Rank1X);
            SetAnchorX(_rank2.Root, _layout.Rank2X);
            SetAnchorX(_boost2.Root, _layout.Rank2X);
            SetAnchorX(_magnet2.Root, _layout.Rank2X);
            SetAnchorX(_mirrorCaption1.rectTransform, _layout.Mirror1X);
            SetAnchorX(_mirrorCaption2.rectTransform, _layout.Mirror2X);

            // 信息卡：双人加一行 2P，卡片加高；榜单 / 小地图位置不变
            float infoH = _layout.Split ? 182f : 128f;
            _info.sizeDelta = new Vector2(UiLayout.InfoW, infoH);
            UiKit.Place(_infoAccent.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, infoH));
            UiKit.Place(_infoBuff1.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, _layout.Split ? -140f : -94f), new Vector2(UiLayout.InfoW - 24f, 16f));
            _infoRows = _layout.Split ? 2 : 1;
            for (int row = 0; row < 2; row++)
            {
                bool show = row < _infoRows;
                for (int i = 0; i < 3; i++)
                {
                    UiKit.SetActive(_infoLabels[row * 3 + i].transform.parent.gameObject, show);
                }
                UiKit.SetActive(_infoTags[row], show);
            }
            UiKit.SetActive(_infoBuff2, _layout.Split);
        }

        private static void SetAnchorX(RectTransform rt, float x)
        {
            if (rt == null) return;
            rt.anchorMin = new Vector2(x, rt.anchorMin.y);
            rt.anchorMax = new Vector2(x, rt.anchorMax.y);
        }

        /// <summary>展开 / 收起局内信息层（按 O 或点镜像框）。</summary>
        public void ToggleInfo()
        {
            SetInfoOpen(!_infoOpen);
        }

        /// <summary>直接设定信息层开合。</summary>
        public void SetInfoOpen(bool open)
        {
            _infoOpen = open;
            UiKit.SetActive(_info, open);
        }

        /// <summary>换局复位：最后 10 秒提示、名次缓存、提示条全部清掉。</summary>
        public void ResetRound()
        {
            _lastCallShown = false;
            _lastTimeLeft = 0f;
            _hintTimer = 0f;
            UiKit.SetActive(_hintRoot, false);
            SetInfoOpen(false);
        }

        /// <summary>显示一条底部提示（秒后自动消失；传空串立即收起）。</summary>
        public void ShowToast(string text, float seconds)
        {
            if (string.IsNullOrEmpty(text))
            {
                _hintTimer = 0f;
                UiKit.SetActive(_hintRoot, false);
                return;
            }
            _hintText.text = text;
            _hintTimer = seconds > 0f ? seconds : 2.5f;
            UiKit.SetActive(_hintRoot, true);
        }

        /// <summary>注入某个玩家镜像框的摄像头画面（null = 灰色占位）。</summary>
        public void SetCameraTexture(int playerIndex, Texture texture)
        {
            if (playerIndex <= 0) _mirror1.SetCameraTexture(texture);
            else _mirror2.SetCameraTexture(texture);
        }

        /// <summary>每帧刷新整套 HUD。</summary>
        public void Tick(HudModel model, float realDt)
        {
            if (_root == null || model == null) return;

            bool cameraReady = UiRules.CameraReady(model.Phase);

            // ---- 剩余时间 ----
            _timeSlot.SetRoundTime(model.TimeLeftSec, model.Timed);
            bool lastCall = UiRules.IsLastCall(model.Timed, model.Phase, model.TimeLeftSec, GameConfig.Round.LastCallSec);
            _timeSlot.SetColor(lastCall ? UiKit.Warn : UiKit.TextMain);
            _timeDiamond.color = lastCall ? UiKit.Warn : new Color(0.78f, 0.96f, 1f, 0.9f);

            // ---- 名次 ----
            UpdateRank(_rank1, model.Rank1, model.TotalPlayers, model.Trend1);
            if (model.Split) UpdateRank(_rank2, model.Rank2, model.TotalPlayers, model.Trend2);

            // ---- 状态点 ----
            UpdateStatus(model.Phase);

            // ---- 道具条 ----
            UpdateBuff(_boost1, model.BoostOn1, model.BoostLeftSec1, GameConfig.Powerups.Boost.DurationSec);
            UpdateBuff(_magnet1, model.MagnetOn1, model.MagnetLeftSec1, GameConfig.Powerups.Magnet.DurationSec);
            if (model.Split)
            {
                UpdateBuff(_boost2, model.BoostOn2, model.BoostLeftSec2, GameConfig.Powerups.Boost.DurationSec);
                UpdateBuff(_magnet2, model.MagnetOn2, model.MagnetLeftSec2, GameConfig.Powerups.Magnet.DurationSec);
            }

            // ---- 镜像框 ----
            float speed1 = float.IsNaN(model.Pose1.SpeedScale) ? 1f : model.Pose1.SpeedScale;
            float raise1 = RaiseProgress(model.Pose1);
            bool showReady1 = UiRules.ShowReady(model.RoundReady, model.Phase);
            _mirror1.Tick(model.Pose1, cameraReady, speed1, raise1, showReady1, model.Split);
            if (model.Split)
            {
                float speed2 = float.IsNaN(model.Pose2.SpeedScale) ? 1f : model.Pose2.SpeedScale;
                _mirror2.Tick(model.Pose2, cameraReady, speed2, RaiseProgress(model.Pose2), showReady1, true);
            }

            // ---- 实时榜 / 小地图 ----
            _leader.Tick(model);
            _minimap.Tick(model);

            // ---- 信息层 ----
            if (_infoOpen) UpdateInfo(model);

            // ---- 最后 10 秒只提示一次 ----
            if (!_lastCallShown && model.Phase == HudPhase.Playing
                && _lastTimeLeft > GameConfig.Round.LastCallSec
                && UiRules.IsLastCall(model.Timed, model.Phase, model.TimeLeftSec, GameConfig.Round.LastCallSec))
            {
                _lastCallShown = true;
                ShowToast("最后 10 秒 · 保住蛇！复活途中长度记 0", 3.2f);
            }
            _lastTimeLeft = model.TimeLeftSec;

            // ---- 提示条倒计时 ----
            if (_hintTimer > 0f)
            {
                _hintTimer -= realDt;
                if (_hintTimer <= 0f) UiKit.SetActive(_hintRoot, false);
            }
        }

        private static float RaiseProgress(PoseDebug pose)
        {
            return UiRules.RaiseFill(pose.RaiseTimerSec, GameConfig.Pose.RaiseHoldSec);
        }

        private void UpdateRank(RankBlock block, int rank, int total, RankTrend trend)
        {
            int r = rank <= 0 ? 1 : rank;
            int t = total <= 0 ? GameConfig.Round.TotalPlayers : total;
            block.ValueSlot.SetRank(r, t);
            if (block.Trend != trend)
            {
                block.Trend = trend;
                block.ArrowSlot.SetText(UiFormat.Arrow(trend));
                block.ArrowSlot.SetColor(trend == RankTrend.Down ? UiKit.Warn : UiKit.Lime);
            }
            block.ValueSlot.SetColor(rank <= 0 ? UiKit.TextDim : UiKit.TextMain);
        }

        private void UpdateStatus(HudPhase phase)
        {
            if (phase == _lastPhase) return;
            _lastPhase = phase;
            _statusSlot.SetText(UiTexts.Status(phase));
            Color dot;
            switch (phase)
            {
                case HudPhase.Playing:
                case HudPhase.CameraReady:
                case HudPhase.Finished:
                    dot = UiKit.Lime;
                    break;
                case HudPhase.Booting:
                case HudPhase.Cancelled:
                case HudPhase.Paused:
                    dot = UiKit.Warn;
                    break;
                case HudPhase.Keyboard:
                    dot = UiKit.Gold;
                    break;
                default:
                    dot = UiKit.TextDim;
                    break;
            }
            _statusDot.color = dot;
        }

        private void UpdateBuff(BuffChip chip, bool on, float left, float duration)
        {
            if (chip == null) return;
            bool visible = UiRules.ShowBuff(on, left);
            UiKit.SetActive(chip.Root, visible);
            if (!visible) return;
            chip.TimeSlot.SetBuffSeconds(left);
            UiKit.SetProgress(chip.Fill, UiRules.BuffFill(left, duration));
        }

        private void UpdateInfo(HudModel model)
        {
            if (_infoSlots == null) return;
            _infoSlots[0].SetInt(model.Alive1 ? model.Length1 : 0);
            _infoSlots[1].SetInt(model.Kills1);
            _infoSlots[2].SetInt(model.BestLength);
            if (_infoRows > 1)
            {
                _infoSlots[3].SetInt(model.Alive2 ? model.Length2 : 0);
                _infoSlots[4].SetInt(model.Kills2);
                _infoSlots[5].SetInt(model.BestLength);
            }
            RefreshBuffLine(_infoBuff1, model.BoostOn1, model.BoostLeftSec1, model.MagnetOn1, model.MagnetLeftSec1, true);
            if (_infoRows > 1)
            {
                RefreshBuffLine(_infoBuff2, model.BoostOn2, model.BoostLeftSec2, model.MagnetOn2, model.MagnetLeftSec2, false);
            }
        }

        private void RefreshBuffLine(Text target, bool boostOn, float boostLeft, bool magnetOn, float magnetLeft, bool first)
        {
            int tenthsB = boostOn ? Mathf.RoundToInt(boostLeft * 10f) : -1;
            int tenthsM = magnetOn ? Mathf.RoundToInt(magnetLeft * 10f) : -1;
            int key = tenthsB * 10000 + tenthsM;
            if (first)
            {
                if (key == _buffKey1) return;
                _buffKey1 = key;
            }
            else
            {
                if (key == _buffKey2) return;
                _buffKey2 = key;
            }

            _buffBuilder.Length = 0;
            _buffBuilder.Append(UiTexts.InfoBuffPrefix);
            bool any = false;
            if (tenthsB >= 0)
            {
                _buffBuilder.Append(UiTexts.BuffBoost);
                _buffBuilder.Append(' ');
                _buffBuilder.Append(UiFormat.BuffSeconds(tenthsB * 0.1f));
                any = true;
            }
            if (tenthsM >= 0)
            {
                if (any) _buffBuilder.Append(" / ");
                _buffBuilder.Append(UiTexts.BuffMagnet);
                _buffBuilder.Append(' ');
                _buffBuilder.Append(UiFormat.BuffSeconds(tenthsM * 0.1f));
                any = true;
            }
            if (!any) _buffBuilder.Append("无");
            if (target != null) target.text = _buffBuilder.ToString();
        }
    }
}







