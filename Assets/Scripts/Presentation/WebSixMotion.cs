using UnityEngine;

namespace PoseSnake.Presentation
{
    /// <summary>Continuous-time web character motion. Only the base pigment and emitted light use
    /// the resolved identity color. Ink, eye whites, channel outlines and stray pixels don't.</summary>
    public static class WebSixMotion
    {
        internal const string AdditiveShaderName = "PoseSnake/WebSixAdditive";
        // tools/web-six-motion/bake.mjs replays heads.js into right-facing 300px tiles (r=100).
        // The six-head static preview instead faces down. Do NOT add its +π/2 here.
        private const int Cols = 4, Rows = 3, Cell = 300;
        private const int Ghost = 0, Body = 1, Ink = 2, RingWide = 3, RingMid = 4, RingCore = 5,
                          EyeWhite = 6, EyeColor = 7, MouthCore = 8, MouthBlur = 9, Solid = 10, GlitchBody = 11;
        private static readonly Color32[] PixelColors = {
            new Color32(0,255,225,204), new Color32(255,0,200,204), new Color32(255,244,92,204)
        };
        private static Texture2D _atlas;
        private static Material _add;
        private static bool _triedAtlas, _triedAdd;
        private static int _warnings;

        private static bool Fallback(int reason, string message)
        {
            if ((_warnings & reason) == 0)
            {
                _warnings |= reason;
                Debug.LogWarning("[WebSixMotion] " + message + "; using the static/procedural web-head fallback.");
            }
            return false;
        }

        /// <summary>Atomic miss (missing atlas, absent/unsupported additive material, full bucket table):
        /// no partial head. Caller can draw the static atlas cell, then its ordinary fallback.</summary>
        public static bool TryDraw(ArtPainter art, Heads.Params hp, string styleKey)
        {
            // Seven-character identity is independent of whether this is a player or an NPC.
            if (!(hp.Radius > 0f) || (styleKey != "glitch" && styleKey != "neon")) return false;
            if (art.Sprites == null) return Fallback(1, "sprite layer unavailable");
            if (!_triedAtlas) { _triedAtlas = true; _atlas = Resources.Load<Texture2D>("Baked/web_six_motion"); }
            if (_atlas == null || _atlas.width != Cols * Cell || _atlas.height != Rows * Cell)
                return Fallback(2, "motion atlas missing or resized (expected 1200x900)");
            if (styleKey == "glitch") return DrawGlitch(art.Sprites, hp) || Fallback(4, "glitch sprite bucket unavailable");
            if (!_triedAdd) { _triedAdd = true; _add = Resources.Load<Material>("Baked/web_six_motion_add"); }
            // The error shader may also report support; verify the actual blend contract by name.
            if (_add == null || _add.shader == null || _add.shader.name != AdditiveShaderName || !_add.shader.isSupported)
                return Fallback(8, "neon additive shader unavailable");
            if (!art.Sprites.PrepareWebMotion(_atlas, _add)) return Fallback(16, "neon sprite buckets unavailable");
            DrawNeon(art.Sprites, hp);
            return true;
        }

        // Source tile spans [-1.5r,+1.5r] on both axes; y0/y1 are in web (down-positive)
        // coordinates and need reversing for Unity's bottom-left UV origin. Bands cut into
        // a continuous image, so do not inset the UVs at internal boundaries.
        private static ArenaArtPart Band(int tile, float r, float y0, float y1)
        {
            int col = tile % Cols, row = tile / Cols;
            Rect uv = new Rect((float)col / Cols, (Rows - row - .5f - y1 / 3f) / Rows,
                               1f / Cols, (y1 - y0) / (3f * Rows));
            return ArenaArtPart.Make(_atlas, uv, new Vector2(3f*r, (y1-y0)*r));
        }

        private static bool DrawGlitch(ArtSpriteLayer sprites, Heads.Params hp)
        {
            float r = hp.Radius, rot = -hp.HeadingRad;
            Heads.Frame f = new Heads.Frame(hp.Center, hp.HeadingRad);
            int bands = hp.Detail ? 5 : 3;
            float bh = 2.4f / bands;
            for (int i = 0; i < bands; ++i)
            {
                float y0 = -1.2f + i*bh, y1 = y0 + bh;
                float j = Mathf.Sin(hp.Time*6.5f + i*2.1f) * r * .22f;
                Vector2 c = f.P(j, (y0 + y1)*.5f*r);
                // Only the first Push can fail: every quad from here uses this same ordinary bucket.
                // Behind: cyan+magenta outline AND their displaced faces. Center: C fill, then ink/face.
                if (!sprites.Push(Band(Ghost,r,y0,y1), c, rot, 1f, Color.white)) return false;
                sprites.Push(Band(GlitchBody,r,y0,y1), c, rot, 1f, hp.BaseColor);
                sprites.Push(Band(Ink,r,y0,y1), c, rot, 1f, Color.white);
            }
            // fillRect is specified by its top-left in the web. The Unity quad uses its center.
            float side = .10f*r;
            Rect swatch = new Rect((Solid % Cols + .5f)/Cols, (Rows - Solid/Cols - .5f)/Rows, 0f, 0f);
            ArenaArtPart pixel = ArenaArtPart.Make(_atlas, swatch, new Vector2(side, side));
            for (int i = 0; i < 3; ++i)
            {
                float px = r * (.55f + .45f*Mathf.Sin(hp.Time*3f + i*1.7f));
                float py = r * (1.05f + .28f*Mathf.Cos(hp.Time*2f + i));
                sprites.Push(pixel, f.P(px + side*.5f, py + side*.5f), rot, 1f, PixelColors[i]);
            }
            return true;
        }

        private static void DrawNeon(ArtSpriteLayer sprites, Heads.Params hp)
        {
            float r = hp.Radius, rot = -hp.HeadingRad;
            Color c = hp.BaseColor;
            float pulse = .78f + .22f * Mathf.Sin(hp.Time*3f);
            Color32 bytes = c;
            Color32 dark = new Color32(Darken(bytes.r), Darken(bytes.g), Darken(bytes.b), bytes.a);
            sprites.Push(Band(Body,r,-1.5f,1.5f), hp.Center, rot, 1f, dark);
            // JS uses 'lighter': RGB = clamp(dst + src.rgb * src.a), not a bright src-over sprite.
            // Line widths are 16/8/3 at design r=50. Only these three opacities breathe.
            Add(sprites, hp, RingWide, c, .09f*pulse);
            Add(sprites, hp, RingMid, c, .20f*pulse);
            Add(sprites, hp, RingCore, c, pulse);
            Add(sprites, hp, EyeWhite, Color.white, 1f);
            Add(sprites, hp, EyeColor, c, 1f);
            Add(sprites, hp, MouthBlur, c, 1f);
            Add(sprites, hp, MouthCore, c, 1f);
        }

        private static byte Darken(byte v) { return (byte)((34*v + 50) / 100); }

        private static void Add(ArtSpriteLayer sprites, Heads.Params hp, int tile, Color c, float a)
        {
            c.a *= a;
            sprites.PushWebAdditive(Band(tile,hp.Radius,-1.5f,1.5f), hp.Center, -hp.HeadingRad, 1f, c);
        }
    }
}
