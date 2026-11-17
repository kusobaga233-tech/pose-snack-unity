using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Config;

namespace PoseSnake.UI
{
    /// <summary>
    /// 左下角小地图：3×3 九屏分区 + 8 条蛇的位置点 + 当前视野框。
    /// 玩法职责：9 屏世界里玩家只看得到一屏，没有小地图就会迷路；视野框让玩家知道自己正站在大地图的哪一格。
    /// 数据全部来自 <see cref="HudModel"/>（位置是 RosterSnapshot 的蛇头，视野框是 Boot 从 CameraRig 转好的模拟矩形），
    /// 本类只做「模拟坐标 → 小地图像素」的一次线性缩放，不碰世界。
    /// </summary>
    public sealed class MinimapView
    {
        private const int MaxDots = HudModel.MaxRows;
        private const int MaxFrameEdges = 8;

        private RectTransform _root;
        private RectTransform _map;
        private readonly Image[] _dots = new Image[MaxDots];
        private readonly Image[] _halos = new Image[MaxDots];
        private readonly Image[] _frameEdges = new Image[MaxFrameEdges];
        private Color[] _dotColors = new Color[MaxDots];

        /// <summary>根节点（含标题，由 HudView 摆放）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>建小地图（尺寸固定 220×142：标题 18 + 地图 124）。</summary>
        public void Build(RectTransform parent)
        {
            _root = UiKit.NewRect("Minimap", parent);
            _root.sizeDelta = new Vector2(UiLayout.MinimapW, UiLayout.MinimapH + 18f);

            Text head = UiKit.NewText("Head", _root, UiTexts.MinimapHead, 10,
                new Color(0.59f, 0.82f, 0.92f, 0.68f), TextAnchor.MiddleLeft);
            UiKit.Place(head.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(160f, 16f));

            Image panel = UiKit.NewPanel("Panel", _root, new Color(0.02f, 0.047f, 0.094f, 0.88f));
            UiKit.Place(panel.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero,
                new Vector2(UiLayout.MinimapW, UiLayout.MinimapH));
            Image border = UiKit.NewPanel("Border", panel.transform, new Color(0.337f, 0.910f, 1f, 0.26f));
            UiKit.Stretch(border.rectTransform);
            Image inner = UiKit.NewPanel("Inner", border.transform, new Color(0.031f, 0.086f, 0.157f, 0.9f));
            UiKit.Stretch(inner.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);

            _map = UiKit.NewRect("Map", inner.transform);
            UiKit.Stretch(_map, 0f, 0f, 0f, 0f);

            // 3×3 分区线（2 竖 + 2 横）
            Color grid = new Color(0.337f, 0.910f, 1f, 0.14f);
            for (int i = 1; i < GameConfig.World.TilesX; i++)
            {
                Image line = UiKit.NewLine("V" + i, _map, grid);
                float x = UiLayout.MinimapW * i / GameConfig.World.TilesX;
                UiKit.Place(line.rectTransform, new Vector2(0f, 1f), new Vector2(0.5f, 1f), new Vector2(x, 0f), new Vector2(1f, UiLayout.MinimapH));
            }
            for (int j = 1; j < GameConfig.World.TilesY; j++)
            {
                Image line = UiKit.NewLine("H" + j, _map, grid);
                float y = UiLayout.MinimapH * j / GameConfig.World.TilesY;
                UiKit.Place(line.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(0f, -y), new Vector2(UiLayout.MinimapW, 1f));
            }

            // 视野框：两块视口 × 4 条边
            Color frameColor = new Color(1f, 1f, 1f, 0.55f);
            for (int i = 0; i < MaxFrameEdges; i++)
            {
                _frameEdges[i] = UiKit.NewLine("Frame" + i, _map, frameColor);
                _frameEdges[i].enabled = false;
            }

            // 蛇的位置：光晕 + 实点（玩家光晕更大，AI 只有小点）
            for (int i = 0; i < MaxDots; i++)
            {
                _halos[i] = UiKit.NewImage("Halo" + i, _map, UiKit.CircleSprite(), new Color(1f, 1f, 1f, 0.18f));
                _halos[i].rectTransform.sizeDelta = new Vector2(16f, 16f);
                _halos[i].enabled = false;
                _dots[i] = UiKit.NewImage("Dot" + i, _map, UiKit.CircleSprite(), Color.white);
                _dots[i].rectTransform.sizeDelta = new Vector2(6f, 6f);
                _dots[i].enabled = false;
                _dotColors[i] = Color.white;
            }
        }

        /// <summary>每帧刷新位置点与视野框（纯位置写入，不产生 GC）。</summary>
        public void Tick(HudModel model)
        {
            if (_root == null || model == null) return;

            float scaleX = UiLayout.MinimapW / GameConfig.World.Width;
            float scaleY = UiLayout.MinimapH / GameConfig.World.Height;

            int n = model.RowCount < MaxDots ? model.RowCount : MaxDots;
            for (int i = 0; i < MaxDots; i++)
            {
                bool show = i < n && model.Rows[i].Alive;
                if (!show)
                {
                    if (_dots[i].enabled) _dots[i].enabled = false;
                    if (_halos[i].enabled) _halos[i].enabled = false;
                    continue;
                }

                HudRow row = model.Rows[i];
                float x = row.Position.x * scaleX;
                float y = row.Position.y * scaleY;
                PlaceAt(_dots[i], x, y, row.IsPlayer ? 8f : 6f);
                if (_dotColors[i] != row.Color)
                {
                    _dotColors[i] = row.Color;
                    _dots[i].color = row.Color;
                }

                bool halo = row.IsPlayer;
                if (_halos[i].enabled != halo) _halos[i].enabled = halo;
                if (halo)
                {
                    PlaceAt(_halos[i], x, y, 17f);
                    _halos[i].color = new Color(row.Color.r, row.Color.g, row.Color.b, 0.22f);
                }
            }

            DrawView(0, model.ViewRect0, scaleX, scaleY, model.ViewCount > 0);
            DrawView(1, model.ViewRect1, scaleX, scaleY, model.ViewCount > 1);
        }

        private void DrawView(int pane, Rect rectSim, float scaleX, float scaleY, bool show)
        {
            int baseIndex = pane * 4;
            if (!show)
            {
                for (int i = 0; i < 4; i++) _frameEdges[baseIndex + i].enabled = false;
                return;
            }

            float x0 = Mathf.Clamp(rectSim.xMin * scaleX, 0f, UiLayout.MinimapW);
            float x1 = Mathf.Clamp(rectSim.xMax * scaleX, 0f, UiLayout.MinimapW);
            float y0 = Mathf.Clamp(rectSim.yMin * scaleY, 0f, UiLayout.MinimapH);
            float y1 = Mathf.Clamp(rectSim.yMax * scaleY, 0f, UiLayout.MinimapH);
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
