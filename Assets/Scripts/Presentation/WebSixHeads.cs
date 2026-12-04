using UnityEngine;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>One identity dispatch for match, spectator and result; the submitted web atlas is the static source.</summary>
    public static class WebSixHeads
    {
        internal const string Reference = "websix/reference";

        public static int Cell(string style)
        {
            switch (style)
            {
                case "shocked": return 0; case "glitch": return 1; case "lowpoly": return 2;
                case "pixel": return 3; case "neon": return 4; case "block": return 5;
                default: return -1;
            }
        }

        public static string Resolve(string skinId, string styleKey)
        {
            return skinId == SkinCatalog.DefaultId || Cell(skinId) >= 0 ? skinId :
                styleKey == SkinCatalog.DefaultId || Cell(styleKey) >= 0 ? styleKey : "shocked";
        }

        // Integer sRGB half-up rounding (including .5, unlike RoundToInt's banker's rounding).
        internal static Color32 Shade(Color32 color, int percent, byte target)
        {
            int keep = 100 - percent, bias = target * percent + 50;
            return new Color32((byte)((color.r*keep+bias)/100), (byte)((color.g*keep+bias)/100),
                (byte)((color.b*keep+bias)/100), color.a);
        }

        internal static ColorRamp Body(Color32 main)
        {
            ColorRamp ramp = ColorRamp.Solid(main);
            ramp.B = Shade(main, 4, 0); ramp.C = Shade(main, 8, 0); ramp.D = Shade(main, 12, 0);
            return ramp;
        }

        // Bottom-left Unity UVs; outer two texels in every 144px tile are transparent, no mipmaps.
        // Use pixel EDGES (not first/last texel centres) to keep (72,72) and all 144 samples exact.
        private static bool TryStatic(ArtPainter art, Heads.Params hp, int cell, Color tint)
        {
            if (art.Sprites == null) return false;
            ArenaArtPart part;
            const int width = 432, height = 288;
            if (!ArenaArt.TryGet(Reference, out part) || part.Texture.width != width || part.Texture.height != height) return false;
            int x = cell % 3 * 144, top = cell / 3 * 144;
            part.Uv = new Rect(x/(float)width, (height-top-144)/(float)height, 144f/width, 144f/height);
            part.Size = Vector2.one * (3f * hp.Radius);
            part.RotationOffsetRad = Mathf.PI * 0.5f;
            return art.Sprites.Push(part, hp.Center, -hp.HeadingRad, 1f, tint);
        }

        /// <summary>The same fixed gallery cell used by live static heads and their UI portraits.</summary>
        public static bool TryReferencePreview(ArtPainter art, Heads.Params hp, string styleKey)
        {
            int cell = Cell(styleKey);
            return cell >= 0 && TryStatic(art, hp, cell, Color.white);
        }

        // Compatibility adapter for the offline draw recorder. Slot colors no longer select pigment.
        public static void Draw(ArtPainter art, Heads.Params hp, string styleKey, string skinId,
            int unusedSlot, bool ghost, Color staticTint)
        {
            string id = Resolve(skinId, styleKey);
            hp.BaseColor = ghost ? (Color)new Color32(148, 164, 178, 255) : SkinCatalog.BodyColorOf(id);
            Draw(art, hp, id, staticTint);
        }

        private static Texture2D _shopHeads;
        private static bool _triedShopHeads;
        private static bool TryShopStatic(ArtPainter art, Heads.Params hp, DemonShopProduct cosmetic)
        {
            if (art.Sprites == null || cosmetic.BaseSkinId == "glitch" || cosmetic.BaseSkinId == "neon") return false;
            if (!_triedShopHeads) { _triedShopHeads = true; _shopHeads = Resources.Load<Texture2D>("Baked/DemonShop/shop_static_heads"); }
            if (_shopHeads == null || _shopHeads.width != 1008 || _shopHeads.height != 432) return false;
            int index = DemonShopCatalog.Products.IndexOf(cosmetic);
            if (index < 0 || index >= 21) return false;
            Rect uv = new Rect((index % 7) / 7f, (2 - index / 7) / 3f, 1f/7f, 1f/3f);
            ArenaArtPart part = ArenaArtPart.Make(_shopHeads, uv, Vector2.one * (3f * hp.Radius));
            part.RotationOffsetRad = Mathf.PI * .5f;
            return art.Sprites.Push(part, hp.Center, -hp.HeadingRad, 1f, Color.white);
        }

        // Caller supplies the catalog pigment (or ghost pigment) in hp.BaseColor. The player
        // flag belongs to gameplay overlays; it must never opt a player out of styled motion.
        public static void Draw(ArtPainter art, Heads.Params hp, string styleKey, Color staticTint)
        { Draw(art, hp, styleKey, staticTint, null); }

        internal static void Draw(ArtPainter art, Heads.Params hp, string styleKey, Color staticTint, DemonShopProduct cosmetic)
        {
            string id = Resolve(styleKey, null);
            if (id == SkinCatalog.DefaultId)
            {
                Heads.DrawProcedural(art, hp, null);
                Heads.DrawOverhead(art, hp);
                return;
            }
            hp.LookDirWorld = Vector2.zero;
            hp.Open = 0f;
            if (!WebSixMotion.TryDraw(art, hp, id)
                && !(cosmetic != null && TryShopStatic(art, hp, cosmetic))
                && !TryStatic(art, hp, Cell(id), staticTint))
                Heads.DrawProcedural(art, hp, id);
            Heads.DrawOverhead(art, hp);
        }
    }
}
