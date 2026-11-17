using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 世界空间飘字池（fx.js FloatText 197-237 行的落地）。
    /// 玩法职责：
    ///   · 吃食物**不再**飘字（GDD 5.2-II），只有吞并 / 击杀 / 同归于尽 / 阵亡 / 被吃 / 复活 / 拾取道具会飘；
    ///   · 世界坐标锚定、上浮淡出、弹出缩放，全部与原型同参数；
    ///   · 池化：最多 24 条 UGUI Text 复用，超了顶掉最老的一条 —— 绝不每帧 new；
    ///   · 中文真文字只能靠字体渲染，所以这是表现层唯一用到 UnityEngine.UI 的地方（不引用 PoseSnake.UI）。
    /// Boot 可以把自己的字体传进来（<c>UiKit.MainFont</c>），避免两处各自解析一遍中文字体。
    /// </summary>
    public sealed class FloatTextPool
    {
        private sealed class Item
        {
            public Text Label;
            public Outline Stroke;
            public Vector2 SimPos;
            public float Life;
            public float MaxLife;
            public float Vy;
            public float BaseSize;
            public Color Color;
            public bool Active;
        }

        private readonly Item[] _items;
        private GameObject _canvasGo;
        private Canvas _canvas;
        private Font _font;
        private float _lastUse;

        public FloatTextPool()
        {
            _items = new Item[PresConst.FloatText.MaxItems];
        }

        /// <summary>当前是否已经建好（没建时 Add 会自动忽略）。</summary>
        public bool Built { get { return _canvasGo != null; } }

        /// <summary>当前活着的飘字条数。</summary>
        public int ActiveCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _items.Length; i++)
                {
                    if (_items[i] != null && _items[i].Active) n++;
                }
                return n;
            }
        }

        /// <summary>建世界空间画布 + 文本池（font 传 null 时自己找系统中文字体）。</summary>
        public void Build(Transform parent, Font font)
        {
            if (Built) return;
            _font = font != null ? font : ResolveCjkFont();

            _canvasGo = new GameObject("ArenaFloatText");
            _canvasGo.hideFlags = HideFlags.DontSave;
            if (parent != null) _canvasGo.transform.SetParent(parent, false);

            RectTransform canvasRt = _canvasGo.AddComponent<RectTransform>();
            // 画布铺满整个世界（pivot 放在世界中心），保证任何世界坐标的飘字都落在画布矩形内，
            // 不会被世界空间画布的包围盒剔除。子节点用 rt.position（世界坐标）摆放，与画布原点无关。
            Vector2 worldCenter = GameConfig.World.Center;
            canvasRt.position = new Vector3(worldCenter.x, -worldCenter.y, PresConst.FloatTextZ);
            canvasRt.pivot = new Vector2(0.5f, 0.5f);
            canvasRt.sizeDelta = new Vector2(GameConfig.World.Width * 1.4f, GameConfig.World.Height * 1.8f);

            _canvas = _canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            // 世界空间画布的排序：z 已经在相机前面，再抬 sortingOrder，保证盖在世界图元之上（HUD 是独立 Overlay Canvas）
            _canvas.overrideSorting = true;
            _canvas.sortingOrder = 10;
            _canvas.worldCamera = null;

            for (int i = 0; i < _items.Length; i++) _items[i] = CreateItem(i);
        }

        /// <summary>压入一条飘字（世界坐标由模拟坐标换算）。</summary>
        public void Add(Vector2 simPos, string text, Color color, int size, float life)
        {
            if (!Built || string.IsNullOrEmpty(text)) return;

            Item slot = null;
            for (int i = 0; i < _items.Length; i++)
            {
                Item it = _items[i];
                if (it == null) continue;
                if (!it.Active) { slot = it; break; }
                if (slot == null) slot = it;
                else if (it.Life < slot.Life) slot = it;   // 全满：顶掉剩余生命最短的（最老）
            }
            if (slot == null) return;

            slot.SimPos = simPos;
            slot.Color = color;
            slot.Life = life;
            slot.MaxLife = life;
            slot.Vy = PresConst.FloatText.RiseSpeed;
            slot.BaseSize = size <= 0 ? PresConst.FloatText.SizeNormal : size;
            slot.Active = true;
            slot.Label.text = text;
            slot.Label.fontSize = Mathf.RoundToInt(slot.BaseSize);
            slot.Label.color = color;
            slot.Stroke.effectColor = PresPalette.TextStroke;
            slot.Label.gameObject.SetActive(true);
            Apply(slot);
            _lastUse = Time.time;
        }

        /// <summary>每帧推进（上浮 / 缩放 / 淡出），用**缩放后的 dt**（与世界同步，顿帧时飘字也慢下来）。</summary>
        public void Tick(float dt)
        {
            if (!Built) return;
            for (int i = 0; i < _items.Length; i++)
            {
                Item it = _items[i];
                if (it == null || !it.Active) continue;
                it.Life -= dt;
                if (it.Life <= 0f)
                {
                    it.Active = false;
                    it.Label.gameObject.SetActive(false);
                    continue;
                }
                it.SimPos = new Vector2(it.SimPos.x, it.SimPos.y + it.Vy * dt);
                it.Vy *= Mathf.Exp(-PresConst.FloatText.RiseDrag * dt);
                Apply(it);
            }
        }

        /// <summary>整池显隐（进结算页 / 暂停时可整体关掉）。</summary>
        public void SetVisible(bool visible)
        {
            if (_canvasGo != null) _canvasGo.SetActive(visible);
        }

        /// <summary>清空全部飘字。</summary>
        public void Clear()
        {
            for (int i = 0; i < _items.Length; i++)
            {
                Item it = _items[i];
                if (it == null) continue;
                it.Active = false;
                if (it.Label != null) it.Label.gameObject.SetActive(false);
            }
        }

        /// <summary>释放。</summary>
        public void Dispose()
        {
            if (_canvasGo != null) Object.DestroyImmediate(_canvasGo);
            _canvasGo = null;
            _canvas = null;
            for (int i = 0; i < _items.Length; i++) _items[i] = null;
        }

        // ------------------------------------------------------------------
        // 内部
        // ------------------------------------------------------------------

        private Item CreateItem(int index)
        {
            Item it = new Item();

            GameObject go = new GameObject("FxText_" + index, typeof(RectTransform));
            go.hideFlags = HideFlags.DontSave;
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(_canvasGo.transform, false);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(400f, 80f);

            Text label = go.AddComponent<Text>();
            label.font = _font;
            label.fontSize = PresConst.FloatText.SizeNormal;
            label.alignment = TextAnchor.MiddleCenter;
            label.raycastTarget = false;
            label.supportRichText = false;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.lineSpacing = 1f;

            Outline stroke = go.AddComponent<Outline>();
            stroke.effectColor = PresPalette.TextStroke;
            stroke.effectDistance = new Vector2(1.6f, -1.6f);
            stroke.useGraphicAlpha = true;

            it.Label = label;
            it.Stroke = stroke;
            it.MaxLife = PresConst.FloatText.Life;
            it.BaseSize = PresConst.FloatText.SizeNormal;
            it.Active = false;
            go.SetActive(false);
            return it;
        }

        private static void Apply(Item it)
        {
            float t = 1f - Mathf.Clamp01(Mathf.Max(0f, it.Life) / Mathf.Max(0.0001f, it.MaxLife));
            // 弹出：前 18% 放大到 1.28，32% 回落到 1（fx.js 218-221 行）
            float scale;
            if (t < PresConst.FloatText.PopInEnd)
            {
                scale = Mathf.Lerp(0.3f, PresConst.FloatText.PopPeak, t / PresConst.FloatText.PopInEnd);
            }
            else if (t < PresConst.FloatText.PopSettle)
            {
                scale = Mathf.Lerp(PresConst.FloatText.PopPeak, 1f,
                    (t - PresConst.FloatText.PopInEnd) / (PresConst.FloatText.PopSettle - PresConst.FloatText.PopInEnd));
            }
            else
            {
                scale = 1f;
            }

            float alpha = t > PresConst.FloatText.FadeFrom
                ? 1f - (t - PresConst.FloatText.FadeFrom) / (1f - PresConst.FloatText.FadeFrom)
                : 1f;

            Vector3 world = SimSpace.ToWorld(it.SimPos, 0f);
            RectTransform rt = it.Label.rectTransform;
            rt.position = new Vector3(world.x, world.y, PresConst.FloatTextZ);
            rt.localScale = new Vector3(scale, scale, 1f);

            Color c = it.Color;
            c.a *= alpha;
            it.Label.color = c;
            Color stroke = PresPalette.TextStroke;
            stroke.a *= alpha;
            it.Stroke.effectColor = stroke;
        }

        /// <summary>
        /// 中文字体解析（与 UiKit.MainFont 同一份候选清单，但表现层不能引用 PoseSnake.UI，
        /// 所以这里独立实现；Boot 把 UiKit.MainFont 传进来即可避免真的解析两次）。
        /// </summary>
        private static Font ResolveCjkFont()
        {
            string[] names =
            {
                "Microsoft YaHei", "微软雅黑", "Noto Sans CJK SC", "Source Han Sans SC",
                "PingFang SC", "Hiragino Sans GB", "SimHei", "DengXian", "Arial Unicode MS"
            };
            for (int i = 0; i < names.Length; i++)
            {
                Font f = null;
                try { f = Font.CreateDynamicFontFromOSFont(names[i], 32); }
                catch (System.Exception) { f = null; }
                if (f != null) return f;
            }
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
    }
}
