using System;
using System.Collections.Generic;
using PoseSnake.Core;
using PoseSnake.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    internal sealed partial class DemonShopScreen
    {
        private const int OptionsPerPage = 2;
        private static readonly Color Border = new Color32(126, 148, 182, 212);
        private static readonly Dictionary<string, Sprite> Shapes = new Dictionary<string, Sprite>();

        private void LoadPreview()
        {
            string skin = SkinCatalog.IdAt(_character);
            _preview = HasWallet && skin != null ? _wallet.EquippedFor(skin) : null;
        }

        private void BuildWardrobe()
        {
            // Retire in the same frame so old controls cannot overlap raycasts while Destroy is deferred.
            if (_wardrobeOptions != null) Retire(_wardrobeOptions);
            _wardrobeOptions = Layer("WardrobeControls", _wardrobe);
            _closet.Clear();
            string selected = SkinCatalog.IdAt(_character);
            for (int i = 0; i < SkinCatalog.Count; i++)
            {
                int cell = i;
                string skin = SkinCatalog.IdAt(i);
                DemonShopProduct equipped = HasWallet ? _wallet.EquippedFor(skin) : null;
                Rect a = new Rect(124 + i % 4 * 213, 278 + i / 4 * 234, 192, 193);
                Surface("Snake_" + skin, _wardrobeOptions, a, 28, false);
                if (i == _character) Frame("Selected", _wardrobeOptions, Expand(a, 4f), 29, Green, 3, 0);
                Portrait(_wardrobeOptions, new Rect(a.x + 27, a.y + 14, 138, 132), equipped == null ? SkinCatalog.AvatarPathAt(i) : equipped.AvatarPath);
                Label(_wardrobeOptions, SkinCatalog.NameAt(i), new Rect(a.x + 3, a.y + 139, 186, 42), 26, Ink, true, TextAnchor.MiddleCenter);
                Add(_closet, _wardrobeOptions, a, delegate(int s)
                {
                    _character = cell; _optionPage = 0; LoadPreview(); BuildWardrobe();
                    SetFocus(_closet[cell], false); CancelPresses();
                }, false, 28);
            }
            if (selected == null) return;
            Label(_wardrobeOptions, SkinCatalog.NameAt(_character), new Rect(1030, 175, 678, 65), 36, Ink, true, TextAnchor.MiddleLeft);
            DemonShopProduct current = HasWallet ? _wallet.EquippedFor(selected) : null;
            List<DemonShopProduct> options = new List<DemonShopProduct>(); options.Add(null);
            for (int i = 0; i < DemonShopCatalog.Products.Count; i++)
            {
                DemonShopProduct item = DemonShopCatalog.Products[i];
                if (item.BaseSkinId == selected && Owns(item)) options.Add(item);
            }
            int pages = (options.Count + OptionsPerPage - 1) / OptionsPerPage;
            _optionPage = Mathf.Clamp(_optionPage, 0, pages - 1);
            for (int i = 0; i < OptionsPerPage; i++)
            {
                int idx = _optionPage * OptionsPerPage + i;
                if (idx >= options.Count) break;
                int local = i;
                DemonShopProduct option = options[idx];
                string text = (option == current ? "✓   " : "") + (option == null ? "原装" : ProductTitle(option));
                Target target = Button(_closet, _wardrobeOptions, new Rect(1031 + 351 * i, 258, 327, 70), text, 28,
                    delegate(int s) { _preview = option; BuildWardrobe(); SetFocus(_closet[SkinCatalog.Count + local], false); CancelPresses(); }, true, 35);
                if (option == current) target.Status.color = Green;
                if (option == _preview && option != current) target.Status.color = Cyan;
            }
            if (pages > 1)
            {
                Label(_wardrobeOptions, (_optionPage + 1) + " / " + pages, new Rect(1299, 333, 145, 42), 22, Muted, true, TextAnchor.MiddleCenter);
                if (_optionPage > 0) Button(_closet, _wardrobeOptions, new Rect(1217, 335, 72, 38), "‹", 29, delegate(int s) { Page(-1); }, true, 16);
                if (_optionPage + 1 < pages) Button(_closet, _wardrobeOptions, new Rect(1458, 335, 72, 38), "›", 29, delegate(int s) { Page(1); }, true, 16);
            }
            Surface("PreviewPanel", _wardrobeOptions, new Rect(1031, 387, 678, 337), 28, false);
            Image ribbon = UiKit.NewImage("PreviewBody", _wardrobeOptions, RibbonSprite(),
                _preview == null ? SkinCatalog.BodyColorAt(_character) : _preview.BodyColor);
            Place(ribbon.rectTransform, new Rect(1138, 470, 408, 150));
            Image face = Portrait(_wardrobeOptions, new Rect(1445, 443, 151, 151), _preview == null ? SkinCatalog.AvatarPathAt(_character) : _preview.AvatarPath);
            if (selected != SkinCatalog.DefaultId) { face.rectTransform.pivot = new Vector2(.5f, .5f); face.rectTransform.anchoredPosition += new Vector2(75.5f, -75.5f); face.rectTransform.localRotation = Quaternion.Euler(0, 0, 90); }
            _wardrobeApply = Button(_closet, _wardrobeOptions, new Rect(1031, 779, 678, 69), "应用外观", 31, Apply, true, 34);
            if (!HasWallet) _wardrobeApply.Status.color = Muted;
        }

        private void Page(int step)
        {
            _optionPage += step; BuildWardrobe(); SetFocus(_closet[SkinCatalog.Count], false); CancelPresses();
        }
        private void Apply(int source)
        {
            if (!ActorCanUse(source)) { Note("必须由明确选择的已绑定角色应用外观"); return; }
            string skin = SkinCatalog.IdAt(_character);
            DemonShopResult result = DemonShop.Equip(_account, _roleId, skin, _preview == null ? null : _preview.Id);
            Reload();
            if (result == DemonShopResult.Ok)
            {
                LoadPreview(); BuildWardrobe(); SetFocus(_wardrobeApply, false); CancelPresses();
                Note("已应用 · " + SkinCatalog.NameAt(_character) + " / " + (_preview == null ? "原装" : _preview.Name));
            }
            else Note(ErrorText(result));
        }

        private static RectTransform Place(RectTransform rt, Rect area)
        {
            UiKit.Place(rt, new Vector2(0, 1), new Vector2(0, 1), new Vector2(area.x, -area.y), area.size);
            return rt;
        }
        private static RectTransform Layer(string name, Transform parent)
        { RectTransform rt = UiKit.NewRect(name, parent); UiKit.Stretch(rt); return rt; }
        private static void Retire(RectTransform rt)
        {
            rt.gameObject.SetActive(false);
#if UNITY_EDITOR
            if (!Application.isPlaying) { UnityEngine.Object.DestroyImmediate(rt.gameObject); return; }
#endif
            UnityEngine.Object.Destroy(rt.gameObject);
        }
        private static Rect Expand(Rect r, float size) { return new Rect(r.x - size, r.y - size, r.width + size * 2, r.height + size * 2); }
        private static Text Label(Transform p, string text, Rect area, int size, Color color, bool bold, TextAnchor alignment)
        {
            Text t = UiKit.NewText("Label", p, text, size, color, alignment);
            if (bold) UiKit.Bold(t);
            Place(t.rectTransform, area);
            return t;
        }
        private static Image Portrait(Transform p, Rect a, string path)
        {
            Sprite sprite = string.IsNullOrEmpty(path) ? null : UiSprites.Get(path, Vector4.zero);
            Image icon = UiKit.NewImage("SnakeIcon", p, sprite, Color.white);
            if (sprite == null) icon.enabled = false;
            icon.preserveAspect = true;
            Place(icon.rectTransform, a);
            return icon;
        }
        private static Image Box(string name, Transform p, Rect a, int radius, Color tint)
        {
            Image image = UiKit.NewImage(name, p, radius > 0 ? Shape(radius, 0, 0) : UiKit.WhiteSprite(), tint);
            if (radius > 0) image.type = Image.Type.Sliced;
            Place(image.rectTransform, a);
            return image;
        }
        private static Image Frame(string name, Transform p, Rect a, int radius, Color tint, float width, float glow)
        {
            Image image = UiKit.NewImage(name, p, Shape(radius, width, glow), tint);
            image.type = Image.Type.Sliced;
            Place(image.rectTransform, a);
            return image;
        }
        private static Sprite Shape(int radius, float line, float glow)
        {
            // A signed-distance 9-slice, not a raster mockup. Independent fill/ring lets text and state stay live.
            string key = radius + ":" + line + ":" + glow;
            Sprite s;
            if (Shapes.TryGetValue(key, out s)) return s;
            int margin = Mathf.CeilToInt(glow) + 1, edge = radius + margin + 2, dim = edge * 2 + 2;
            Texture2D tex = new Texture2D(dim, dim, TextureFormat.RGBA32, false); tex.name = "ShopShape-" + key;
            tex.wrapMode = TextureWrapMode.Clamp; tex.filterMode = FilterMode.Bilinear;
            Color32[] bytes = new Color32[dim * dim];
            float ext = dim / 2f - margin - radius;
            for (int y = 0; y < dim; y++) for (int x = 0; x < dim; x++)
            {
                float qx = Mathf.Abs(x + .5f - dim / 2f) - ext, qy = Mathf.Abs(y + .5f - dim / 2f) - ext;
                float ax = Mathf.Max(0, qx), ay = Mathf.Max(0, qy);
                float d = Mathf.Sqrt(ax * ax + ay * ay) + Mathf.Min(0, Mathf.Max(qx, qy)) - radius;
                float a = line == 0 ? Mathf.Clamp01(.5f - d) : Mathf.Clamp01(line / 2 + .5f - Mathf.Abs(d));
                if (glow > 0) { float fall = Mathf.Clamp01(1f - Mathf.Abs(d) / glow); a = Mathf.Max(a, .42f * fall * fall); }
                bytes[y * dim + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
            tex.SetPixels32(bytes); tex.Apply(false, true);
            s = Sprite.Create(tex, new Rect(0, 0, dim, dim), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect, Vector4.one * edge);
            Shapes.Add(key, s);
            return s;
        }
        private static void Surface(string name, Transform parent, Rect r, int radius, bool dialog)
        {
            Image image = Box(name, parent, r, radius, Color.white);
            ShopGradient effect = image.gameObject.AddComponent<ShopGradient>();
            effect.Top = dialog ? new Color32(17, 42, 84, 255) : new Color32(27, 40, 75, 246);
            effect.Bottom = dialog ? new Color32(7, 24, 51, 255) : new Color32(14, 23, 46, 247);
            Frame("Edge", parent, r, radius, Border, 1.7f, 0);
        }
        private Target Add(List<Target> list, Transform parent, Rect a, Action<int> fire, bool scroll, float radius)
        {
            Target t = new Target(); t.Area = a; t.Fire = fire; t.Scrolls = scroll; t.Radius = radius;
            t.Focus = Frame("Focus", parent, Expand(a, 8), (int)radius + 4, Cyan, 3.2f, 8);
            t.Focus.enabled = false; list.Add(t); return t;
        }
        private Target Button(List<Target> list, Transform parent, Rect a, string text, int size, Action<int> action, bool surface, int radius)
        {
            if (surface) Surface("Button", parent, a, radius, true);
            Target t = Add(list, parent, a, action, false, radius);
            t.Status = Label(parent, text, a, size, Ink, true, TextAnchor.MiddleCenter);
            return t;
        }
        private static void LegendKey(Transform p, Rect a, int key)
        {
            Box("Keycap", p, a, 12, new Color32(22, 43, 70, 215));
            Frame("KeycapOutline", p, a, 12, Muted, 1.5f, 0);
            if (key == 1) { Label(p, "OK", a, 24, Ink, true, TextAnchor.MiddleCenter); return; }
            Image icon = UiKit.NewImage("KeyIcon", p, LegendSprite(key), Ink);
            icon.preserveAspect = true;
            Place(icon.rectTransform, new Rect(a.center.x - 17, a.center.y - 17, 34, 34));
        }

        private static Sprite RibbonSprite()
        {
            const string key = "preview-body";
            Sprite sprite;
            if (Shapes.TryGetValue(key, out sprite)) return sprite;
            const int w = 408, h = 150;
            Color32[] pixels = new Color32[w * h];
            for (int x = 0; x < w; x++)
            {
                float t = x / (w - 1f), axis = h * (.20f + .62f * Mathf.SmoothStep(0, 1, t));
                float half = Mathf.Sin(Mathf.PI * Mathf.Min(t, .68f) / 1.35f) * 31f + 2f;
                for (int y = 0; y < h; y++)
                {
                    float edge = Mathf.Clamp01(half + .45f - Mathf.Abs(y - axis));
                    float shade = Mathf.Lerp(.60f, 1f, Mathf.InverseLerp(axis - half, axis + half * .62f, y));
                    byte v = (byte)Mathf.RoundToInt(shade * 255f);
                    pixels[y * w + x] = new Color32(v, v, v, (byte)Mathf.RoundToInt(edge * 255f));
                }
            }
            return CacheArt(key, w, h, pixels);
        }

        private static Sprite LegendSprite(int keyCode)
        {
            string key = "legend-" + keyCode;
            Sprite sprite;
            if (Shapes.TryGetValue(key, out sprite)) return sprite;
            const int size = 34, scale = 2, n = size * scale;
            Color32[] pixels = new Color32[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float px = (x + .5f) / scale - 17, py = (y + .5f) / scale - 17, alpha = 0;
                if (keyCode == 0)
                {
                    float along = Mathf.Max(Mathf.Abs(px), Mathf.Abs(py));
                    float across = Mathf.Min(Mathf.Abs(px), Mathf.Abs(py));
                    alpha = Mathf.Min(along - 7.5f, Mathf.Min(14f - along, (14f - along) * .69f - across));
                    alpha = Mathf.Max(alpha, 3.1f - Mathf.Abs(px) - Mathf.Abs(py));
                }
                else
                {
                    float arrow = Mathf.Min(px + 12f, Mathf.Min(-4.5f - px, (px + 12f) * .88f - Mathf.Abs(py - 5f)));
                    float bar = Mathf.Min(1.3f - Mathf.Abs(py - 5f), Mathf.Min(px + 5f, 4f - px));
                    float curve = 1.3f - Mathf.Abs(new Vector2(px - 3.5f, py + 2f).magnitude - 7f);
                    if (px < 3.5f) curve = -1f;
                    float lower = Mathf.Min(1.3f - Mathf.Abs(py + 9f), Mathf.Min(px + 7f, 4f - px));
                    alpha = Mathf.Max(Mathf.Max(arrow, bar), Mathf.Max(curve, lower));
                }
                pixels[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha + .5f) * 255f));
            }
            return CacheArt(key, n, n, pixels);
        }

        private static Sprite CacheArt(string key, int w, int h, Color32[] pixels)
        {
            Texture2D texture = new Texture2D(w, h, TextureFormat.RGBA32, false);
            texture.name = "ShopArt-" + key;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            texture.SetPixels32(pixels); texture.Apply(false, true);
            Sprite sprite = Sprite.Create(texture, new Rect(0, 0, w, h), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect);
            Shapes.Add(key, sprite);
            return sprite;
        }
    }

    internal sealed class ShopGradient : BaseMeshEffect
    {
        internal Color Top, Bottom;
        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || vh.currentVertCount == 0) return;
            Rect r = graphic.rectTransform.rect;
            UIVertex v = UIVertex.simpleVert;
            for (int i = 0; i < vh.currentVertCount; i++)
            { vh.PopulateUIVertex(ref v, i); v.color = Color.Lerp(Bottom, Top, Mathf.InverseLerp(r.yMin, r.yMax, v.position.y)); vh.SetUIVertex(v, i); }
        }
    }

}
