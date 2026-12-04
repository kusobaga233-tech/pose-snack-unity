using UnityEngine;

namespace PoseSnake.Presentation
{
    /// <summary>Continuation of one strip layer across its head-end diameter.</summary>
    internal static class WebSixHeadGlow
    {
        private const int Segments = 12;
        internal const int VertexCost = 1 + 2 * (Segments + 1);
        internal const int IndexCost = 9 * Segments;
        private static readonly Vector2[] Arc = MakeArc();

        private static Vector2[] MakeArc()
        {
            var samples = new Vector2[Segments + 1];
            samples[0] = new Vector2(1f, 0f);
            samples[Segments] = new Vector2(-1f, 0f);
            for (int i = 1; i < Segments; ++i)
            {
                float a = Mathf.PI * i / Segments;
                samples[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            }
            return samples;
        }

        internal static void DrawLayer(MeshPainter p, Vector2 anchor, Vector2 firstSegment,
            float halfWidth, float feather, Color32 color)
        {
            if (!p.HasRoom(VertexCost, IndexCost)) return;
            // Identical to StripNormal at i=0, including its degenerate fallback.
            // Width and packed vertex color also come from that exact strip sample.
            float tx = firstSegment.x, ty = firstSegment.y;
            float len = Mathf.Sqrt(tx * tx + ty * ty);
            if (len < 1e-5f) { tx = 1f; ty = 0f; len = 1f; }
            float nx = -ty / len, ny = tx / len;
            float fx = -tx / len, fy = -ty / len;
            int first = p.VertexCount;
            p.AddVert(anchor.x, anchor.y, color);
            for (int ring = 0; ring < 2; ++ring)
            {
                float width = ring == 0 ? halfWidth : halfWidth + feather;
                if (ring != 0) color.a = 0;
                for (int i = 0; i <= Segments; ++i)
                {
                    Vector2 a = Arc[i];
                    // No back hemisphere: the strip already owns those pixels.
                    p.AddVert(anchor.x + (nx * a.x + fx * a.y) * width,
                        anchor.y + (ny * a.x + fy * a.y) * width, color);
                }
            }
            for (int i = 0; i < Segments; ++i)
            {
                int a = first + 1 + i, b = a + 1, c = a + Segments + 1, d = c + 1;
                p.AddTri(first, a, b);
                p.AddTri(a, c, d);
                p.AddTri(a, d, b);
            }
        }
    }
}
