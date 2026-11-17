using System.Text;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Config;
using PoseSnake.Input;

namespace PoseSnake.UI
{
    /// <summary>
    /// 局内 HUD 总装：顶部界面带（镜像框 ×1/×2 + 剩余时间 + 我的名次 ×1/×2）、
    /// 界面带下方的状态与展开信息层、右侧实时榜单、左下小地图、底部按键提示条与道具条、提示 toast。
    /// 玩法职责：
    ///   · 只按 <see cref="HudModel"/> 画，不直接读 GameWorld 内部；所有读数走 UiTextSlot 的脏检查；
    ///   · 界面带尺寸 / 字号 / 三栏栅格全部对着 Web 原版 style.css 2181-2690 行：
    ///     带高 200（--ui-h）、左栏 340（--ui-side）、右栏 300（--ui-rank-w）、左右内边距 90（--arena-safe-x）、
    ///     镜像框 320×180、倒计时 120px/900、名次 96px/900、共 N 位玩家 24px；双人档按 data-split=2 的覆盖值；
    ///   · 界面带是**整屏宽实底**：战场只在 y=200 以下可见（相机视口归 Presentation，见交付报告）；
    ///   · 双人模式按照 <see cref="HudLayout"/> 左右镜像、单人隐藏全部 2P 元素；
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
            public Image Border;
            public Image Ramp;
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
        private RectTransform _band;
        private HudLayout _layout;
        private int _playerCount = 1;

        private MirrorPanel _mirror1;
        private MirrorPanel _mirror2;
        private RankBlock _rank1;
        private RankBlock _rank2;
        private BuffChip _boost1;
        private BuffChip _magnet1;
        private BuffChip _boost2;
        private BuffChip _magnet2;
        private RectTransform _timeDock;
        private Text _timeKey;
        private RectTransform _timeValueRect;
        private UiTextSlot _timeSlot;
        private Image _timeDiamond;
        private RectTransform _status;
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

        private Sprite _sprBand;
        private Sprite _sprDock;
        private Sprite _sprRank;
        private Sprite _sprSeam;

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
            _playerCount = playerCount >= 2 ? 2 : 1;
            _layout = UiLayout.Hud(_playerCount);

            _root = UiKit.NewRect("Hud", parent);
            UiKit.Stretch(_root);

            BuildBand();

            _mirror1 = new MirrorPanel();
            _mirror1.Build(_root, 0, _layout.Split, _layout.MirrorW, _layout.MirrorH, delegate { ToggleInfo(); });
            _mirror2 = new MirrorPanel();
            _mirror2.Build(_root, 1, true, _layout.MirrorW, _layout.MirrorH, delegate { ToggleInfo(); });

            BuildTime();
            // 性能面板**不建在 HUD 根下**：HUD 在标题 / 准备 / 结算会被整块关掉（UiRoot.ShowReady 等），
            // 而产品口径是「一直显示」。它由 UiRoot 在所有层都建完之后挂到画布根的最上层，见 BuildPerf。
            _rank1 = BuildRank(false);
            _rank2 = BuildRank(true);
            BuildBuffs();
            BuildStatus();
            BuildInfo();
            BuildBottomBar();

            SetInfoOpen(false);
            SetPlayerCount(_playerCount);
            SetVisible(true);
        }

        // ------------------------------------------------------------------
        // 搭界面
        // ------------------------------------------------------------------

        private void BuildBand()
        {
            RectTransform band = UiKit.NewRect("Band", _root);
            UiKit.PlaceTopStretch(band, 0f, UiLayout.BandH);
            _band = band;

            // 实底：Web #uiBar 的 180deg 渐变（#0c1d30 → #091524 58% → #050c16），alpha = 1。
            // 这是「物理占位」而不是浮层：界面带以下的战场才是可见区（相机视口的收缩不在 UI 侧，见报告）。
            _sprBand = RampSprite(
                new Color[] { UiKit.Hex("#0C1D30"), UiKit.Hex("#091524"), UiKit.Hex("#050C16") },
                new float[] { 0f, 0.58f, 1f }, true);
            Image bg = UiKit.NewImage("BandBg", band, _sprBand, Color.white);
            UiKit.Stretch(bg.rectTransform);

            // 顶部 6px 能量条（Web .ui-energy: rgba(86,232,255,.16)）
            Image energy = UiKit.NewLine("BandEnergy", band, new Color(0.337f, 0.910f, 1f, 0.16f));
            UiKit.PlaceTopStretch(energy.rectTransform, 0f, 6f);

            // 底部 3px 电光青分隔（Web #uiBar border-bottom: 3px solid var(--tv-cyan)）+ 中间亮缝
            Image seam = UiKit.NewLine("BandSeam", band, UiKit.Cyan);
            UiKit.PlaceBottomStretch(seam.rectTransform, 0f, 3f);
            _sprSeam = RampSprite(
                new Color[] { new Color(0.337f, 0.910f, 1f, 0f), new Color(0.337f, 0.910f, 1f, 0.95f),
                              new Color(0.9f, 0.985f, 1f, 1f), new Color(0.337f, 0.910f, 1f, 0.95f),
                              new Color(0.337f, 0.910f, 1f, 0f) },
                new float[] { 0f, 0.36f, 0.5f, 0.64f, 1f }, true);
            Image seamCore = UiKit.NewImage("BandSeamCore", band, _sprSeam, Color.white);
            UiKit.PlaceBottomStretch(seamCore.rectTransform, 0f, 3f);

            // 名次块渐变只生成一次（两套名次块共用同一张图）
            _sprRank = RankSprite();

            // 两角缺口（Web .ui-notch：左下 / 右下 30×14 的斜切块，这里用 30×5 的短条近似）
            Image notchL = UiKit.NewLine("BandNotchL", band, new Color(0.337f, 0.910f, 1f, 0.55f));
            UiKit.Place(notchL.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 3f), new Vector2(30f, 5f));
            Image notchR = UiKit.NewLine("BandNotchR", band, new Color(0.337f, 0.910f, 1f, 0.55f));
            UiKit.Place(notchR.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(0f, 3f), new Vector2(30f, 5f));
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
            // 界面带下方右侧：榜单（top 204）与右下道具条之间那块稳定空区
            UiKit.Place(_perfText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-UiLayout.Safe, 112f), new Vector2(380f, 22f));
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
            // 倒计时舱（Web #uiBar #hud）：占满中间栏、150 高、垂直居中，左 4px 电光绿边
            _timeDock = UiKit.NewRect("TimeDock", _root);
            _sprDock = RampSprite(
                new Color[] { new Color(0.337f, 0.910f, 1f, 0.10f), new Color(0.337f, 0.910f, 1f, 0.01f),
                              new Color(0.337f, 0.910f, 1f, 0.10f) },
                new float[] { 0f, 0.62f, 1f }, false);
            Image dockBg = UiKit.NewImage("Bg", _timeDock, _sprDock, Color.white);
            UiKit.Stretch(dockBg.rectTransform);
            Image dockEdge = UiKit.NewLine("Edge", _timeDock, UiKit.Lime);
            UiKit.Place(dockEdge.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero,
                new Vector2(4f, UiLayout.TimeH));

            _timeKey = UiKit.NewText("TimeKey", _timeDock, UiTexts.TimeKey, UiLayout.TimeKeySize,
                new Color(0.776f, 0.910f, 0.973f, 0.82f), TextAnchor.MiddleCenter);
            UiKit.Place(_timeKey.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -2f),
                new Vector2(UiLayout.TimeW, 44f));

            Text value = UiKit.NewText("TimeValue", _timeDock, "2:00", UiLayout.TimeValueSize, UiKit.TextMain, TextAnchor.MiddleCenter);
            _timeValueRect = value.rectTransform;
            // 竖向位置：120px 数字的墨迹底边落在界面带下沿上方约 25px（原版 #hud 里 .v 也是贴着带底、但不压到分隔线）
            UiKit.Place(_timeValueRect, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -26f),
                new Vector2(UiLayout.TimeW, 120f));
            UiKit.Bold(value);
            UiKit.AddShadow(value, new Color(0f, 0f, 0f, 0.65f), 2f);
            _timeSlot = new UiTextSlot(value);

            // 底部菱形（Web .ui-diamond：bottom 3 / left 50% / 13×13 旋转 45°），同时兼作最后 10 秒的告急指示
            _timeDiamond = UiKit.NewImage("TimeDiamond", _band, UiKit.RoundSprite(2), new Color(0.78f, 0.96f, 1f, 0.9f));
            UiKit.Place(_timeDiamond.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 4f), new Vector2(13f, 13f));
            _timeDiamond.rectTransform.localEulerAngles = new Vector3(0f, 0f, 45f);
        }

        private RankBlock BuildRank(bool second)
        {
            RankBlock b = new RankBlock();
            b.Root = UiKit.NewRect(second ? "Rank2" : "Rank1", _root);

            // 背景：Web .rank-block 的 270deg 渐变（右端 rgba(182,255,87,.09) → 70% 处透明）
            b.Ramp = UiKit.NewImage("Ramp", b.Root, _sprRank, Color.white);
            UiKit.Stretch(b.Ramp.rectTransform);

            b.Key = UiKit.NewText("Key", b.Root, second ? UiTexts.SecondRankKey : UiTexts.MyRankKey,
                UiLayout.RankKeySize, new Color(0.776f, 0.910f, 0.973f, 0.82f), TextAnchor.MiddleRight);
            b.Value = UiKit.NewText("Value", b.Root, "1 / 8", UiLayout.RankValueSize, UiKit.Lime, TextAnchor.MiddleRight);
            UiKit.Bold(b.Value);
            b.ValueSlot = new UiTextSlot(b.Value);

            b.Arrow = UiKit.NewText("Arrow", b.Root, string.Empty, UiLayout.ArrowSize, UiKit.Lime, TextAnchor.MiddleCenter);
            b.ArrowSlot = new UiTextSlot(b.Arrow);

            b.Total = UiKit.NewText("Total", b.Root, UiTexts.RankTotalSuffix, UiLayout.RankTotalSize,
                new Color(0.745f, 0.882f, 0.941f, 0.62f), TextAnchor.MiddleRight);

            // 右侧 4px 电光绿边（Web .rank-block border-right: 4px solid var(--tv-lime)）
            b.Border = UiKit.NewLine("Border", b.Root, UiKit.Lime);
            return b;
        }

        private void BuildBuffs()
        {
            _boost1 = BuildBuffChip(UiTexts.BuffBoost, 0);
            _magnet1 = BuildBuffChip(UiTexts.BuffMagnet, 1);
            _boost2 = BuildBuffChip(UiTexts.BuffBoost, 0);
            _magnet2 = BuildBuffChip(UiTexts.BuffMagnet, 1);
        }

        private BuffChip BuildBuffChip(string name, int index)
        {
            BuffChip c = new BuffChip();
            c.Root = UiKit.NewRect("Buff" + name, _root);
            // 原版局内不常驻道具条（body.in-round #buffs 淡出）；本工程保留，放右下角这条稳定空区，
            // 不占界面带的三栏，也不压榜单 / 小地图 / 按键条。
            UiKit.Place(c.Root, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-UiLayout.Safe, UiLayout.Safe + index * (UiLayout.BuffH + 4f)),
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
            _status = UiKit.NewRect("Status", _root);
            Image bg = UiKit.NewPanel("Bg", _status, new Color(0.024f, 0.055f, 0.102f, 0.94f));
            UiKit.Stretch(bg.rectTransform);
            _statusDot = UiKit.NewImage("Dot", _status, UiKit.CircleSprite(), UiKit.TextDim);
            UiKit.Place(_statusDot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(10f, 10f));
            _statusText = UiKit.NewText("Text", _status, UiTexts.Status(HudPhase.Idle), 13, UiKit.TextMain, TextAnchor.MiddleRight);
            UiKit.Place(_statusText.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(200f, 22f));
            _statusSlot = new UiTextSlot(_statusText);
        }

        private void BuildInfo()
        {
            _info = UiKit.NewRect("Info", _root);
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
            UiKit.Place(_minimap.Root, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(UiLayout.MinimapLeft, UiLayout.MinimapBottom),
                new Vector2(UiLayout.MinimapW, UiLayout.MinimapH + UiLayout.MinimapHeadH));

            _leader = new LeaderboardView();
            _leader.Build(_root);
            UiKit.Place(_leader.Root, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-UiLayout.Safe, -UiLayout.LeaderTop),
                new Vector2(UiLayout.LeaderW, UiLayout.LeaderHeight(HudModel.MaxRows)));

            _padSingle = BuildPadBar(false);
            _padSplit = BuildPadBar(true);
            UiKit.Place(_padSingle, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(UiLayout.PadBarLeft, UiLayout.PadBarBottom), new Vector2(620f, UiLayout.PadH));
            UiKit.Place(_padSplit, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(UiLayout.PadBarLeft, UiLayout.PadBarBottom), new Vector2(700f, UiLayout.PadH));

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
        // 布局（单人 / 双人切换时整体重排；所有 px 值都来自 UiLayout 的 Web 口径）
        // ------------------------------------------------------------------

        /// <summary>按当前布局把界面带里的元素摆好：镜像框、倒计时舱、名次块与字号。</summary>
        private void ApplyBandLayout()
        {
            float mirrorY = -(UiLayout.BandH - _layout.MirrorH) * 0.5f;
            _mirror1.SetSize(_layout.MirrorW, _layout.MirrorH);
            _mirror2.SetSize(_layout.MirrorW, _layout.MirrorH);
            UiKit.Place(_mirror1.Root, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(_layout.SafeX, mirrorY), new Vector2(_layout.MirrorW, _layout.MirrorH));
            UiKit.Place(_mirror2.Root, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-_layout.SafeX, mirrorY), new Vector2(_layout.MirrorW, _layout.MirrorH));

            // 倒计时舱 = 中间栏（原版 #hud 占满 minmax(0,1fr) 那一栏），高 150、在 200 的带里垂直居中
            float dockX = _layout.TimeBandX0 * UiLayout.RefW;
            float dockW = (_layout.TimeBandX1 - _layout.TimeBandX0) * UiLayout.RefW;
            UiKit.Place(_timeDock, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(dockX, -(UiLayout.BandH - UiLayout.TimeH) * 0.5f), new Vector2(dockW, UiLayout.TimeH));

            ApplyRankLayout(_rank1, _layout.Rank1X, false);
            ApplyRankLayout(_rank2, _layout.Rank2X, true);

            // 状态条 / 信息卡：界面带下方左侧（原版局内没有这两块，是本工程的补充信息）。
            // 左边距让开设置面板的「设置 / 调试」胶囊（SettingsPanel 在 (Edge, -(BandH+10)) 占 280×34）。
            float bandTop = -UiLayout.BandH;
            float statusX = UiLayout.Edge + 280f + 12f;
            UiKit.Place(_status, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(statusX, bandTop - 10f), new Vector2(UiLayout.StatusW, UiLayout.StatusH));
            float infoH = _layout.Split ? 182f : UiLayout.InfoH;
            UiKit.Place(_info, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(UiLayout.SafeX, bandTop - 10f - UiLayout.StatusH - 8f), new Vector2(UiLayout.InfoW, infoH));

            // 字号：原版 120 / 96 / 36 / 24（双人按 data-split=2 的 96 / 66 / 28 / 19）
            SetFontSize(_timeKey, _layout.TimeKeySize);
            SetFontSize(_timeSlot.Text, _layout.TimeValueSize);
            _timeValueRect.sizeDelta = new Vector2(UiLayout.TimeW, _layout.TimeValueSize + 4f);
            ApplyRankFonts(_rank1);
            ApplyRankFonts(_rank2);
        }

        private void ApplyRankLayout(RankBlock b, float anchorX, bool second)
        {
            float w = _layout.RankColW;
            UiKit.Place(b.Root, new Vector2(anchorX, 1f), new Vector2(0.5f, 1f), Vector2.zero,
                new Vector2(w, UiLayout.BandH));

            // 右对齐：原版 .rank-block 是 flex-end + padding-right 8 + 4px 右边框；
            // 竖向按原版 justify-content:center 的节奏分布（k 43 + v 94 + total 29 ≈ 166，居中在 200 的带里）
            float right = -10f;
            UiKit.Place(b.Key.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(right, -8f),
                new Vector2(w - 56f, 44f));
            UiKit.Place(b.Value.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(right, -50f),
                new Vector2(w - 30f, _layout.RankValueSize + 8f));
            UiKit.Place(b.Total.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(right, -160f),
                new Vector2(w - 30f, 28f));
            // 升降箭头贴着名次块左沿、垂直居中（原版 .rank-arrow left 4px / top 50%）
            UiKit.Place(b.Arrow.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f),
                new Vector2(48f, 48f));
            // 右边框 4px（高 150，与 .rank-block 同高，在 200 的带里垂直居中）
            UiKit.Place(b.Border.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero,
                new Vector2(4f, UiLayout.RankH));
            UiKit.Stretch(b.Ramp.rectTransform);
            if (b.Border != null) b.Border.color = second ? new Color(1f, 0.478f, 0.851f, 1f) : UiKit.Lime;
        }

        private void ApplyRankFonts(RankBlock b)
        {
            SetFontSize(b.Key, _layout.RankKeySize);
            SetFontSize(b.Value, _layout.RankValueSize);
            SetFontSize(b.Total, _layout.RankTotalSize);
            SetFontSize(b.Arrow, _layout.ArrowSize);
        }

        private static void SetFontSize(Text t, int size)
        {
            if (t == null) return;
            if (t.fontSize == size) return;
            t.fontSize = size;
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
            _playerCount = playerCount >= 2 ? 2 : 1;
            _layout = UiLayout.Hud(_playerCount);

            UiKit.SetActive(_mirror2.Root, _layout.ShowMirror2);
            UiKit.SetActive(_rank2.Root, _layout.ShowRank2);
            UiKit.SetActive(_boost2.Root, _layout.ShowBuff2);
            UiKit.SetActive(_magnet2.Root, _layout.ShowBuff2);
            UiKit.SetActive(_padSplit, _layout.Split);
            UiKit.SetActive(_padSingle, !_layout.Split);

            ApplyBandLayout();
            _leader.SetSplit(_layout.Split);

            // 信息卡：双人加一行 2P，卡片加高（Buff1 行跟着下移）
            _infoRows = _layout.Split ? 2 : 1;
            UiKit.Place(_infoAccent.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero,
                new Vector2(3f, _layout.Split ? 182f : UiLayout.InfoH));
            UiKit.Place(_infoBuff1.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(12f, _layout.Split ? -140f : -94f), new Vector2(UiLayout.InfoW - 24f, 16f));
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
            block.ValueSlot.SetColor(rank <= 0 ? UiKit.TextDim : UiKit.Lime);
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

        // ------------------------------------------------------------------
        // 程序化渐变贴图（零美术资源；Web 的 linear-gradient 在 UGUI 里就是一张 1D 渐变图）
        // ------------------------------------------------------------------

        /// <summary>名次块渐变（Web .rank-block 270deg）：左透明 → 30% 起透明 → 右端 rgba(182,255,87,.09)。</summary>
        private static Sprite RankSprite()
        {
            return RampSprite(
                new Color[] { new Color(0.714f, 1f, 0.341f, 0f), new Color(0.714f, 1f, 0.341f, 0f), new Color(0.714f, 1f, 0.341f, 0.09f) },
                new float[] { 0f, 0.30f, 1f }, false);
        }

        /// <summary>
        /// 生成一张 1D 渐变贴图（stops / at 一一对应，at 是 0~1 的位置）。
        /// vertical = true 时贴图沿竖直方向渐变（第 0 个 stop 在顶部），否则沿水平方向（第 0 个 stop 在左侧）。
        /// </summary>
        private static Sprite RampSprite(Color[] stops, float[] at, bool vertical)
        {
            if (stops == null || at == null || stops.Length < 2 || stops.Length != at.Length) return null;

            int len = 256;
            int w = vertical ? 2 : len;
            int h = vertical ? len : 2;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontSave;
            Color32[] px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                // 贴图行 0 在底部：竖直渐变要让 stops[0] 落在顶部，所以把 t 翻过来
                float tv = vertical ? 1f - (y + 0.5f) / h : 0.5f;
                for (int x = 0; x < w; x++)
                {
                    float t = vertical ? tv : (x + 0.5f) / w;
                    px[y * w + x] = SampleRamp(stops, at, t);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f);
            sp.name = "ui_ramp_" + w + "x" + h;
            sp.hideFlags = HideFlags.DontSave;
            return sp;
        }

        private static Color SampleRamp(Color[] stops, float[] at, float t)
        {
            if (t <= at[0]) return stops[0];
            for (int i = 1; i < stops.Length; i++)
            {
                if (t <= at[i])
                {
                    float span = at[i] - at[i - 1];
                    float k = span <= 0.0001f ? 0f : (t - at[i - 1]) / span;
                    return Color.Lerp(stops[i - 1], stops[i], k);
                }
            }
            return stops[stops.Length - 1];
        }
    }
}
