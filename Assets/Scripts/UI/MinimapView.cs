using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Config;

namespace PoseSnake.UI
{
    /// <summary>
    /// 左下角小地图：3×3 九屏分区 + 食物点 + 道具点 + 8 条蛇的位置点 + 当前视野框。
    /// 尺寸 / 位置 / 配色口径 = Web 原版 <c>render.js drawMinimap</c>：W = 208、H = 208 × (worldH/worldW) = 117（16:9）、
    /// 左边距 22、距屏幕底 30，标题「3×3 地图」10px 画在框上方；玩家点是白绿大点 + 呼吸圈，AI 是本色小点。
    /// 玩法职责：9 屏世界里玩家只看得到一屏，没有小地图就会迷路；视野框让玩家知道自己正站在大地图的哪一格。
    /// 数据全部来自 <see cref="HudModel"/>（蛇点 = RosterSnapshot 的蛇头，食物 / 道具点 = GameWorld.Foods / Powerups 的抽稀快照，
    /// 视野框 = Boot 从 CameraRig 转好的模拟矩形），本类只做「模拟坐标 → 小地图像素」的一次线性缩放，不碰世界。
    /// 分层（UGUI 按层级顺序画）：食物 1.6px 米黄方块（原版 drawMinimap 隔一取一）→ 道具 3.4px 本色方块 → 视野框 → 蛇点，
    /// 所以玩家那颗白绿大点永远压在最上层。贴图全部复用（UiKit.WhiteSprite / CircleSprite + 本类自己的圆环），
    /// 每帧只写 RectTransform 的 anchoredPosition，不 new 贴图 / Image / 数组。
    /// </summary>
    public sealed class MinimapView
    {
        private const int MaxDots = HudModel.MaxRows;
        private const int MaxFrameEdges = 8;

        /// <summary>玩家点直径（Web drawMinimap：r 3.4 → 直径约 6.8）。</summary>
        private const float PlayerDotSize = 7f;

        /// <summary>AI 点直径（Web：r 2.4 → 直径约 4.8）。</summary>
        private const float AiDotSize = 5f;

        /// <summary>玩家呼吸圈直径（Web：r + 3 的描边圈 → 直径约 12.8）。</summary>
        private const float PlayerRingSize = 13f;

        /// <summary>食物点边长（Web drawMinimap：抽稀后的 1.6px 米黄方块）。</summary>
        private const float FoodDotSize = 1.6f;

        /// <summary>道具点边长（Web drawMinimap：3.4px 本色方块）。</summary>
        private const float PowerupDotSize = 3.4f;

        /// <summary>道具点透明度：小地图是"线索"不是"正文"，满不透明会跟玩家点抢视线。</summary>
        private const float PowerupAlpha = 0.9f;

        /// <summary>
        /// 食物点米黄（原版 drawMinimap 的米黄）。半透明是为了让密集区域（195 颗抽稀后约 98 点）
        /// 在深色底板上不糊成一片亮斑 —— 1.6px 的点本来就只是"那里有吃的"的密度感。
        /// </summary>
        private static readonly Color FoodDotColor = new Color(1f, 0.906f, 0.639f, 0.62f);

        private RectTransform _root;
        private RectTransform _map;
        private float _mapW;
        private float _mapH;
        private readonly Image[] _dots = new Image[MaxDots];
        private readonly Image[] _rings = new Image[MaxDots];
        private readonly Image[] _frameEdges = new Image[MaxFrameEdges];
        private Color[] _dotColors = new Color[MaxDots];
        // 食物 / 道具点：池子一次建满（上限 = HudModel 的缓冲容量），每帧只开关 + 挪位置，绝不 new Image
        private readonly Image[] _foodDots = new Image[HudModel.MaxFoodPoints];
        private readonly Image[] _powerDots = new Image[HudModel.MaxPowerupPoints];
        private readonly Color[] _powerColors = new Color[HudModel.MaxPowerupPoints];
        private readonly string[] _powerColorSrc = new string[HudModel.MaxPowerupPoints];

        /// <summary>根节点（含标题，由 HudView 摆放）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>建小地图（208×117 + 上方 16px 标题）。</summary>
        public void Build(RectTransform parent)
        {
            _root = UiKit.NewRect("Minimap", parent);
            _root.sizeDelta = new Vector2(UiLayout.MinimapW, UiLayout.MinimapH + UiLayout.MinimapHeadH);

            Text head = UiKit.NewText("Head", _root, UiTexts.MinimapHead, 12,
                new Color(0.59f, 0.82f, 0.92f, 0.78f), TextAnchor.MiddleLeft);
            UiKit.Place(head.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero,
                new Vector2(160f, UiLayout.MinimapHeadH));

            // 底板 + 描边（Web：rgba(5,12,24,.84) 底 + rgba(86,232,255,.32) 1px 边）；
            // 本轮底板压到 0.72、内层 0.78，边界仍然清楚但能透出一点战场。
            Image panel = UiKit.NewPanel("Panel", _root, new Color(0.02f, 0.047f, 0.094f, 0.72f), 3);
            UiKit.Place(panel.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero,
                new Vector2(UiLayout.MinimapW, UiLayout.MinimapH));
            Image border = UiKit.NewPanel("Border", panel.transform, new Color(0.337f, 0.910f, 1f, 0.32f), 3);
            UiKit.Stretch(border.rectTransform);
            Image inner = UiKit.NewPanel("Inner", border.transform, new Color(0.031f, 0.086f, 0.157f, 0.78f));
            UiKit.Stretch(inner.rectTransform, 1f, 1f, 1f, 1f);

            _map = UiKit.NewRect("Map", inner.transform);
            UiKit.Stretch(_map, 0f, 0f, 0f, 0f);
            _mapW = UiLayout.MinimapW - 2f;
            _mapH = UiLayout.MinimapH - 2f;

            // 3×3 分区线（Web 用 CONFIG.world.tileW/tileH 画的分屏网格）
            Color grid = new Color(0.337f, 0.910f, 1f, 0.13f);
            for (int i = 1; i < GameConfig.World.TilesX; i++)
            {
                Image line = UiKit.NewLine("V" + i, _map, grid);
                float x = _mapW * i / GameConfig.World.TilesX;
                UiKit.Place(line.rectTransform, new Vector2(0f, 1f), new Vector2(0.5f, 1f),
                    new Vector2(x, 0f), new Vector2(1f, _mapH));
            }
            for (int j = 1; j < GameConfig.World.TilesY; j++)
            {
                Image line = UiKit.NewLine("H" + j, _map, grid);
                float y = _mapH * j / GameConfig.World.TilesY;
                UiKit.Place(line.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0.5f),
                    new Vector2(0f, -y), new Vector2(_mapW, 1f));
            }

            // 食物点 / 道具点（Web drawMinimap 的两类点）：贴图复用 UiKit.WhiteSprite（4×4 纯白，缩到 1.6 / 3.4px 即实心方块），
            // 尺寸与锚点在 Build 时定死，Tick 只改 anchoredPosition —— 每帧零分配、零贴图生成。
            // 创建顺序在蛇点之前：UGUI 按层级顺序画，食物 / 道具永远压在玩家白绿大点与视野框下面。
            Sprite square = UiKit.WhiteSprite();
            for (int i = 0; i < _foodDots.Length; i++)
            {
                Image img = UiKit.NewImage("Food" + i, _map, square, FoodDotColor);
                img.rectTransform.sizeDelta = new Vector2(FoodDotSize, FoodDotSize);
                PreparePoint(img);
                img.enabled = false;
                _foodDots[i] = img;
            }
            for (int i = 0; i < _powerDots.Length; i++)
            {
                Image img = UiKit.NewImage("Power" + i, _map, square, Color.white);
                img.rectTransform.sizeDelta = new Vector2(PowerupDotSize, PowerupDotSize);
                PreparePoint(img);
                img.enabled = false;
                _powerDots[i] = img;
                _powerColors[i] = Color.white;
            }

            // 视野框：两块视口 × 4 条边（Web：1px 白 0.5）
            Color frameColor = new Color(1f, 1f, 1f, 0.5f);
            for (int i = 0; i < MaxFrameEdges; i++)
            {
                _frameEdges[i] = UiKit.NewLine("Frame" + i, _map, frameColor);
                _frameEdges[i].enabled = false;
            }

            // 蛇的位置：玩家 = 白绿实点 + 电光绿呼吸圈（Web r 3.4 + 描边 r+3），AI = 本色小点（r 2.4）
            Sprite ringSprite = RingSprite();
            for (int i = 0; i < MaxDots; i++)
            {
                _rings[i] = UiKit.NewImage("Ring" + i, _map, ringSprite, new Color(0.714f, 1f, 0.341f, 0.85f));
                _rings[i].rectTransform.sizeDelta = new Vector2(PlayerRingSize, PlayerRingSize);
                _rings[i].enabled = false;
                _dots[i] = UiKit.NewImage("Dot" + i, _map, UiKit.CircleSprite(), Color.white);
                _dots[i].rectTransform.sizeDelta = new Vector2(AiDotSize, AiDotSize);
                _dots[i].enabled = false;
                _dotColors[i] = Color.white;
            }
        }

        private static Sprite _ringSprite;

        /// <summary>
        /// 空心圆环贴图（Web 小地图里玩家那圈 1.4px 描边）：UiKit.CircleSprite 是实心圆，
        /// 直接拿它放大画「呼吸圈」会变成一大坨实心绿，所以这里单独生成一张圆环。
        /// </summary>
        private static Sprite RingSprite()
        {
            if (_ringSprite != null) return _ringSprite;
            const int size = 64;
            float half = size * 0.5f;
            float outer = half - 1f;
            float inner = outer - 7f;          // 7/64 ≈ 11% → 13px 显示时约 1.4px 描边
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontSave;
            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(outer - d + 0.5f) * Mathf.Clamp01(d - inner + 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            _ringSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _ringSprite.name = "ui_ring";
            _ringSprite.hideFlags = HideFlags.DontSave;
            return _ringSprite;
        }

        /// <summary>每帧刷新食物点 / 道具点 / 蛇点与视野框（纯位置写入，不产生 GC）。</summary>
        public void Tick(HudModel model)
        {
            if (_root == null || model == null) return;

            float scaleX = _mapW / GameConfig.World.Width;
            float scaleY = _mapH / GameConfig.World.Height;

            int n = model.RowCount < MaxDots ? model.RowCount : MaxDots;
            for (int i = 0; i < MaxDots; i++)
            {
                bool show = i < n && model.Rows[i].Alive;
                if (!show)
                {
                    if (_dots[i].enabled) _dots[i].enabled = false;
                    if (_rings[i].enabled) _rings[i].enabled = false;
                    continue;
                }

                HudRow row = model.Rows[i];
                float x = row.Position.x * scaleX;
                float y = row.Position.y * scaleY;
                PlaceAt(_dots[i], x, y, row.IsPlayer ? PlayerDotSize : AiDotSize);

                // 玩家点固定白绿（Web #EAFFC9），AI 用本色 —— 小地图上一眼分得出「哪个是我」
                Color want = row.IsPlayer ? new Color(0.918f, 1f, 0.788f, 1f) : row.Color;
                if (_dotColors[i] != want)
                {
                    _dotColors[i] = want;
                    _dots[i].color = want;
                }

                bool ring = row.IsPlayer;
                if (_rings[i].enabled != ring) _rings[i].enabled = ring;
                if (ring) PlaceAt(_rings[i], x, y, PlayerRingSize);
            }

            DrawFood(model, scaleX, scaleY);
            DrawPowerups(model, scaleX, scaleY);

            DrawView(0, model.ViewRect0, scaleX, scaleY, model.ViewCount > 0);
            DrawView(1, model.ViewRect1, scaleX, scaleY, model.ViewCount > 1);
        }

        /// <summary>食物点：抽稀（i += 2）已在 HudModel.CapturePoints 做掉，这里只按比例落点（1.6px 米黄方块）。</summary>
        private void DrawFood(HudModel model, float scaleX, float scaleY)
        {
            int n = model.FoodPointCount < _foodDots.Length ? model.FoodPointCount : _foodDots.Length;
            for (int i = 0; i < _foodDots.Length; i++)
            {
                Image img = _foodDots[i];
                if (i >= n)
                {
                    if (img.enabled) img.enabled = false;
                    continue;
                }
                Vector2 p = model.FoodPoints[i];
                MovePoint(img, p.x * scaleX, p.y * scaleY);
            }
        }

        /// <summary>
        /// 道具点：3.4px 本色方块。本色只在字符串真的变了才解析一次 —— UiKit.Hex 内部要拼 key 串，
        /// 每帧调一次就会分配，违反「HudModel 点缓冲复用、每帧零分配」的同一条约束。
        /// </summary>
        private void DrawPowerups(HudModel model, float scaleX, float scaleY)
        {
            int n = model.PowerupPointCount < _powerDots.Length ? model.PowerupPointCount : _powerDots.Length;
            for (int i = 0; i < _powerDots.Length; i++)
            {
                Image img = _powerDots[i];
                if (i >= n)
                {
                    if (img.enabled) img.enabled = false;
                    continue;
                }
                string hex = model.PowerupColors[i];
                if (!string.Equals(hex, _powerColorSrc[i]))
                {
                    _powerColorSrc[i] = hex;
                    _powerColors[i] = UiKit.Hex(hex, PowerupAlpha);
                    img.color = _powerColors[i];
                }
                Vector2 p = model.PowerupPoints[i];
                MovePoint(img, p.x * scaleX, p.y * scaleY);
            }
        }

        /// <summary>把一张点图钉到小地图的 (x, y)（左上原点、y 向下；尺寸 / 锚点已在 Build 时定死，这里只写位置）。</summary>
        private static void MovePoint(Image img, float x, float y)
        {
            if (!img.enabled) img.enabled = true;
            img.rectTransform.anchoredPosition = new Vector2(x, -y);
        }

        /// <summary>点的锚点 / 轴心（与 PlaceAt 同一画法：左上角 (0,1) 锚 + 中心轴心），只在 Build 时调一次。</summary>
        private static void PreparePoint(Image img)
        {
            RectTransform rt = img.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
        }

        private void DrawView(int pane, Rect rectSim, float scaleX, float scaleY, bool show)
        {
            int baseIndex = pane * 4;
            if (!show)
            {
                for (int i = 0; i < 4; i++) _frameEdges[baseIndex + i].enabled = false;
                return;
            }

            float x0 = Mathf.Clamp(rectSim.xMin * scaleX, 0f, _mapW);
            float x1 = Mathf.Clamp(rectSim.xMax * scaleX, 0f, _mapW);
            float y0 = Mathf.Clamp(rectSim.yMin * scaleY, 0f, _mapH);
            float y1 = Mathf.Clamp(rectSim.yMax * scaleY, 0f, _mapH);
            float w = Mathf.Max(1f, x1 - x0);
            float h = Mathf.Max(1f, y1 - y0);

            PlaceEdge(_frameEdges[baseIndex + 0], x0, y0, w, 1f);
            PlaceEdge(_frameEdges[baseIndex + 1], x0, y1, w, 1f);
            PlaceEdge(_frameEdges[baseIndex + 2], x0, y0, 1f, h);
            PlaceEdge(_frameEdges[baseIndex + 3], x1, y0, 1f, h);

            Color c = pane == 0 ? new Color(0.72f, 1f, 0.34f, 0.65f) : new Color(1f, 0.49f, 0.85f, 0.65f);
            for (int i = 0; i < 4; i++) _frameEdges[baseIndex + i].color = c;
        }

        private static void PlaceAt(Image img, float x, float y, float size)
        {
            if (!img.enabled) img.enabled = true;
            RectTransform rt = img.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(size, size);
        }

        private static void PlaceEdge(Image img, float x, float y, float w, float h)
        {
            if (!img.enabled) img.enabled = true;
            RectTransform rt = img.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }
    }
}
