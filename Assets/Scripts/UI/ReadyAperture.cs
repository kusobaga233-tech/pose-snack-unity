using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    // Clips the existing Camera / CameraBg graphic to the audited hole; no extra canvas nodes.
    internal sealed class ReadyAperture : BaseMeshEffect
    {
        private const float Radius = 31f;
        private const int Segments = 12;

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || vh.currentVertCount != 4) return;
            UIVertex bottomLeft = default(UIVertex);
            UIVertex topRight = default(UIVertex);
            vh.PopulateUIVertex(ref bottomLeft, 0);
            vh.PopulateUIVertex(ref topRight, 2);
            Vector3 lo = bottomLeft.position, hi = topRight.position;
            float w = hi.x - lo.x, h = hi.y - lo.y;
            if (w <= 0f || h <= 0f) return;
            float r = Mathf.Min(Radius, Mathf.Min(w, h) * 0.5f);
            vh.Clear();
            Add(vh, bottomLeft, topRight, w * 0.5f, h * 0.5f);
            for (int corner = 0; corner < 4; corner++)
            {
                float cx = corner < 2 ? w - r : r;
                float cy = corner == 0 || corner == 3 ? r : h - r;
                for (int j = 0; j <= Segments; j++)
                {
                    float angle = (corner - 1 + (float)j / Segments) * Mathf.PI * .5f;
                    Add(vh, bottomLeft, topRight, cx + r * Mathf.Cos(angle), cy + r * Mathf.Sin(angle));
                }
            }
            for (int i = 1; i < vh.currentVertCount; i++)
                vh.AddTriangle(0, i == vh.currentVertCount - 1 ? 1 : i + 1, i);
        }

        private static void Add(VertexHelper vh, UIVertex a, UIVertex b, float x, float y)
        {
            float u = x / (b.position.x - a.position.x), v = y / (b.position.y - a.position.y);
            a.position += new Vector3(x, y, 0f);
            a.uv0 = new Vector4(Mathf.Lerp(a.uv0.x, b.uv0.x, u), Mathf.Lerp(a.uv0.y, b.uv0.y, v), 0f, 0f);
            vh.AddVert(a);
        }
    }
}
