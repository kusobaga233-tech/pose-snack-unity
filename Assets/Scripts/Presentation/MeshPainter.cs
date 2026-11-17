using System.Collections.Generic;
using UnityEngine;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 立即模式网格绘制器：一帧内把整个世界（背景 / 墙 / 食物 / 道具 / 蛇 / 粒子 / 冲击波 / 星爆）
    /// 全部塞进同一份顶点 + 颜色 + 索引缓冲，最后一次性上传给一张 Mesh —— 1 个 draw call。
    /// 玩法职责：性能硬约束的落地点。
    ///   · 顶点 / 颜色 / 索引三个 List 在构造时按容量开好，之后只 Clear() 不重建 → 每帧 0 分配；
    ///   · 所有图元（圆、环、扇、条带、虚线、星）都由三角形拼出来，运行时零美术资源；
    ///   · 顶点数硬上限保护（PresConst.VertexHardLimit），超了宁可不画也不 realloc。
    /// 坐标口径：**世界坐标**（y 向上）。模拟坐标必须先过 SimSpace.ToWorld —— 全工程只有那一次翻 y。
    /// z 一律 0；叠放顺序 = 三角形提交顺序（材质 ZWrite Off + ZTest Always + 透明队列）。
    /// </summary>
    public sealed class MeshPainter
    {
        private readonly List<Vector3> _verts;
        private readonly List<Color32> _colors;
        private readonly List<int> _tris;

        public MeshPainter(int vertexCapacity, int indexCapacity)
        {
            if (vertexCapacity < 256) vertexCapacity = 256;
            if (indexCapacity < 384) indexCapacity = 384;
            _verts = new List<Vector3>(vertexCapacity);
            _colors = new List<Color32>(vertexCapacity);
            _tris = new List<int>(indexCapacity);
        }

        /// <summary>本帧已写入的顶点数。</summary>
        public int VertexCount { get { return _verts.Count; } }

        /// <summary>本帧已写入的索引数（= 三角形数 × 3）。</summary>
        public int IndexCount { get { return _tris.Count; } }

        /// <summary>顶点缓冲只读视图（ArenaCanvas 上传用）。</summary>
        public List<Vector3> Vertices { get { return _verts; } }

        /// <summary>颜色缓冲只读视图。</summary>
        public List<Color32> Colors { get { return _colors; } }

        /// <summary>索引缓冲只读视图。</summary>
        public List<int> Triangles { get { return _tris; } }

        /// <summary>开始新的一帧：清计数（容量保留，不释放）。</summary>
        public void Begin()
        {
            _verts.Clear();
            _colors.Clear();
            _tris.Clear();
        }

        /// <summary>预留容量（只在初始化 / 屏幕分辨率变化时调用，避免运行中扩容）。</summary>
        public void Reserve(int vertexCapacity, int indexCapacity)
        {
            if (vertexCapacity > 0 && _verts.Capacity < vertexCapacity)
            {
                _verts.Capacity = vertexCapacity;
                _colors.Capacity = vertexCapacity;
            }
            if (indexCapacity > 0 && _tris.Capacity < indexCapacity) _tris.Capacity = indexCapacity;
        }

        // ------------------------------------------------------------------
        // 底层
        // ------------------------------------------------------------------

        /// <summary>还能不能再塞 verts 个顶点、indices 个索引。</summary>
        public bool HasRoom(int verts, int indices)
        {
            return _verts.Count + verts <= PresConst.VertexHardLimit
                && _tris.Count + indices <= PresConst.VertexHardLimit * 3 / 2;
        }

        /// <summary>加一个顶点（z = 0）。</summary>
        public void AddVert(float x, float y, Color32 c)
        {
            _verts.Add(new Vector3(x, y, 0f));
            _colors.Add(c);
        }

        /// <summary>加一个三角形（顶点索引）。三角形绕序无关：材质 Cull Off。</summary>
        public void AddTri(int a, int b, int c)
        {
            _tris.Add(a);
            _tris.Add(b);
            _tris.Add(c);
        }

        // ------------------------------------------------------------------
        // 基本图元
        // ------------------------------------------------------------------

        /// <summary>逐顶点色的三角形。</summary>
        public void Tri(Vector2 a, Vector2 b, Vector2 c, Color32 ca, Color32 cb, Color32 cc)
        {
            if (!HasRoom(3, 3)) return;
            int i = _verts.Count;
            AddVert(a.x, a.y, ca);
            AddVert(b.x, b.y, cb);
            AddVert(c.x, c.y, cc);
            AddTri(i, i + 1, i + 2);
        }

        /// <summary>单色三角形。</summary>
        public void Tri(Vector2 a, Vector2 b, Vector2 c, Color32 c0)
        {
            Tri(a, b, c, c0, c0, c0);
        }

        /// <summary>单色四边形（p0 → p1 → p2 → p3 顺序绕一圈）。</summary>
        public void Quad(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, Color32 c)
        {
            if (!HasRoom(4, 6)) return;
            int i = _verts.Count;
            AddVert(p0.x, p0.y, c);
            AddVert(p1.x, p1.y, c);
            AddVert(p2.x, p2.y, c);
            AddVert(p3.x, p3.y, c);
            AddTri(i, i + 1, i + 2);
            AddTri(i, i + 2, i + 3);
        }

        /// <summary>逐顶点色四边形（背景渐变 / 高光条用）。</summary>
        public void QuadGrad(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, Color32 c0, Color32 c1, Color32 c2, Color32 c3)
        {
            if (!HasRoom(4, 6)) return;
            int i = _verts.Count;
            AddVert(p0.x, p0.y, c0);
            AddVert(p1.x, p1.y, c1);
            AddVert(p2.x, p2.y, c2);
            AddVert(p3.x, p3.y, c3);
            AddTri(i, i + 1, i + 2);
            AddTri(i, i + 2, i + 3);
        }

        /// <summary>轴对齐矩形（左下 / 右上）。</summary>
        public void Rect(float x0, float y0, float x1, float y1, Color32 c)
        {
            Quad(new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1), c);
        }

        /// <summary>实心圆盘（单色）。</summary>
        public void Disc(Vector2 center, float radius, int segments, Color32 c)
        {
            DiscGrad(center, Vector2.zero, radius, segments, c, c);
        }

        /// <summary>
        /// 径向渐变圆盘：inner 在圆心、outer 在圆周（render.js 的 createRadialGradient 都是这个形状）。
        /// innerOffset 是"圆心被推开的距离"，用来复刻食物本体那种偏心高光。
        /// </summary>
        public void DiscGrad(Vector2 center, Vector2 innerOffset, float radius, int segments, Color32 inner, Color32 outer)
        {
            if (segments < 3) segments = 3;
            // 圆周顶点不重复收尾（省 1 个顶点，也让圆盘的顶点质心严格等于圆心）
            if (!HasRoom(segments + 1, segments * 3)) return;
            int start = _verts.Count;
            AddVert(center.x + innerOffset.x, center.y + innerOffset.y, inner);
            float step = Mathf.PI * 2f / segments;
            for (int i = 0; i < segments; i++)
            {
                float a = step * i;
                AddVert(center.x + Mathf.Cos(a) * radius, center.y + Mathf.Sin(a) * radius, outer);
            }
            for (int i = 0; i < segments; i++)
            {
                AddTri(start, start + 1 + i, start + 1 + ((i + 1) % segments));
            }
        }

        /// <summary>旋转椭圆（单色）。sx / sy 是半轴。</summary>
        public void Ellipse(Vector2 center, float rx, float ry, float rotRad, int segments, Color32 c)
        {
            if (segments < 3) segments = 3;
            if (!HasRoom(segments + 1, segments * 3)) return;
            float cos = Mathf.Cos(rotRad);
            float sin = Mathf.Sin(rotRad);
            int start = _verts.Count;
            AddVert(center.x, center.y, c);
            float step = Mathf.PI * 2f / segments;
            for (int i = 0; i < segments; i++)
            {
                float a = step * i;
                float lx = Mathf.Cos(a) * rx;
                float ly = Mathf.Sin(a) * ry;
                AddVert(center.x + lx * cos - ly * sin, center.y + lx * sin + ly * cos, c);
            }
            for (int i = 0; i < segments; i++) AddTri(start, start + 1 + i, start + 1 + ((i + 1) % segments));
        }

        /// <summary>
        /// 径向渐变椭圆：inner 在中心（可被 innerOffset 推开）、outer 在椭圆周。
        /// 食物本体那种"左上高光、右下压暗 + 呼吸挤压"就靠它一次画完。
        /// </summary>
        public void EllipseGrad(Vector2 center, float rx, float ry, float rotRad, Vector2 innerOffset,
            int segments, Color32 inner, Color32 outer)
        {
            if (segments < 3) segments = 3;
            if (!HasRoom(segments + 1, segments * 3)) return;
            float cos = Mathf.Cos(rotRad);
            float sin = Mathf.Sin(rotRad);
            int start = _verts.Count;
            AddVert(center.x + innerOffset.x, center.y + innerOffset.y, inner);
            float step = Mathf.PI * 2f / segments;
            for (int i = 0; i < segments; i++)
            {
                float a = step * i;
                float lx = Mathf.Cos(a) * rx;
                float ly = Mathf.Sin(a) * ry;
                AddVert(center.x + lx * cos - ly * sin, center.y + lx * sin + ly * cos, outer);
            }
            for (int i = 0; i < segments; i++) AddTri(start, start + 1 + i, start + 1 + ((i + 1) % segments));
        }

        /// <summary>圆弧带：半径 radius、径向厚度 width，从 a0 扫到 a1（弧度，世界角度）。</summary>
        public void Arc(Vector2 center, float radius, float width, float a0, float a1, int segments, Color32 c)
        {
            Arc(center, radius, width, a0, a1, segments, 0f, c);
        }

        /// <summary>
        /// 带整体旋转的圆弧带：rotRad 把整段弧绕圆心转过去。
        /// 蛇头 / 食物的五官必须用它 —— 否则弧口永远朝世界 +x，头转到反方向时嘴会朝后。
        /// </summary>
        public void Arc(Vector2 center, float radius, float width, float a0, float a1, int segments, float rotRad, Color32 c)
        {
            if (segments < 1) segments = 1;
            if (!HasRoom((segments + 1) * 2, segments * 6)) return;
            float half = width * 0.5f;
            float inR = radius - half;
            float outR = radius + half;
            int start = _verts.Count;
            float step = (a1 - a0) / segments;
            for (int i = 0; i <= segments; i++)
            {
                float a = a0 + step * i + rotRad;
                float ca = Mathf.Cos(a);
                float sa = Mathf.Sin(a);
                AddVert(center.x + ca * inR, center.y + sa * inR, c);
                AddVert(center.x + ca * outR, center.y + sa * outR, c);
            }
            for (int i = 0; i < segments; i++)
            {
                int v = start + i * 2;
                AddTri(v, v + 2, v + 3);
                AddTri(v, v + 3, v + 1);
            }
        }

        /// <summary>实心圆环（annulus）：外半径 radius + width/2，内半径 radius - width/2。</summary>
        public void Ring(Vector2 center, float radius, float width, int segments, Color32 c)
        {
            Arc(center, radius, width, 0f, Mathf.PI * 2f, segments, c);
        }

        /// <summary>虚线圆环（道具的旋转光环 / 无敌环用）。</summary>
        public void DashedRing(Vector2 center, float radius, float width, int dashes, float duty, float phase, Color32 c)
        {
            if (dashes < 1) dashes = 1;
            float full = Mathf.PI * 2f;
            float slice = full / dashes;
            float on = slice * MathUtil01(duty);
            int segs = Mathf.Max(2, Mathf.RoundToInt(6f * duty));
            for (int i = 0; i < dashes; i++)
            {
                float a0 = phase + slice * i;
                Arc(center, radius, width, a0, a0 + on, segs, c);
            }
        }

        /// <summary>粗线段（方头）。宽度固定。</summary>
        public void Line(Vector2 a, Vector2 b, float width, Color32 c)
        {
            float dx = b.x - a.x;
            float dy = b.y - a.y;
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-5f) return;
            float nx = -dy / len * (width * 0.5f);
            float ny = dx / len * (width * 0.5f);
            Quad(new Vector2(a.x + nx, a.y + ny), new Vector2(b.x + nx, b.y + ny),
                 new Vector2(b.x - nx, b.y - ny), new Vector2(a.x - nx, a.y - ny), c);
        }

        /// <summary>虚线（3×3 分区接缝用）：从 a 到 b 铺 dash / gap。</summary>
        public void DashedLine(Vector2 a, Vector2 b, float width, float dash, float gap, Color32 c, float phase)
        {
            float dx = b.x - a.x;
            float dy = b.y - a.y;
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-5f) return;
            float ux = dx / len;
            float uy = dy / len;
            float period = Mathf.Max(0.001f, dash + gap);
            // phase 落在一个周期内，避免从屏幕外很远的地方开始逐段循环
            float start = -Mathf.Repeat(phase, period);
            for (float s = start; s < len; s += period)
            {
                float s0 = Mathf.Max(s, 0f);
                float s1 = Mathf.Min(s + dash, len);
                if (s1 <= s0) continue;
                Line(new Vector2(a.x + ux * s0, a.y + uy * s0), new Vector2(a.x + ux * s1, a.y + uy * s1), width, c);
            }
        }

        /// <summary>
        /// 宽条带（蛇身 / 蛇身光晕 / 内高光）：沿点列铺一条等宽的带子。
        /// 方向取相邻点的平均切线，拐弯处不会出现缺口（原型用 lineJoin = round）。
        /// </summary>
        public void Strip(Vector2[] pts, int count, float halfWidth, Color32 c)
        {
            if (count < 2) return;
            if (!HasRoom(count * 2, (count - 1) * 6)) return;
            int start = _verts.Count;
            for (int i = 0; i < count; i++)
            {
                float tx;
                float ty;
                if (i == 0)
                {
                    tx = pts[1].x - pts[0].x;
                    ty = pts[1].y - pts[0].y;
                }
                else if (i == count - 1)
                {
                    tx = pts[i].x - pts[i - 1].x;
                    ty = pts[i].y - pts[i - 1].y;
                }
                else
                {
                    tx = pts[i + 1].x - pts[i - 1].x;
                    ty = pts[i + 1].y - pts[i - 1].y;
                }
                float len = Mathf.Sqrt(tx * tx + ty * ty);
                if (len < 1e-5f)
                {
                    tx = 1f;
                    ty = 0f;
                    len = 1f;
                }
                float nx = -ty / len;
                float ny = tx / len;
                AddVert(pts[i].x + nx * halfWidth, pts[i].y + ny * halfWidth, c);
                AddVert(pts[i].x - nx * halfWidth, pts[i].y - ny * halfWidth, c);
            }
            for (int i = 0; i < count - 1; i++)
            {
                int v = start + i * 2;
                AddTri(v, v + 2, v + 3);
                AddTri(v, v + 3, v + 1);
            }
        }

        /// <summary>
        /// 逐点变色的宽条带：蛇身主体用它把四段渐变烘进顶点色（原型是 createLinearGradient，
        /// 这里换成"沿身体参数 t 取色"，视觉上比屏幕空间线性渐变更贴合身体走向）。
        /// </summary>
        public void StripGrad(Vector2[] pts, int count, float[] halfWidths, Color32[] colors)
        {
            if (count < 2) return;
            if (!HasRoom(count * 2, (count - 1) * 6)) return;
            int start = _verts.Count;
            for (int i = 0; i < count; i++)
            {
                float tx;
                float ty;
                if (i == 0)
                {
                    tx = pts[1].x - pts[0].x;
                    ty = pts[1].y - pts[0].y;
                }
                else if (i == count - 1)
                {
                    tx = pts[i].x - pts[i - 1].x;
                    ty = pts[i].y - pts[i - 1].y;
                }
                else
                {
                    tx = pts[i + 1].x - pts[i - 1].x;
                    ty = pts[i + 1].y - pts[i - 1].y;
                }
                float len = Mathf.Sqrt(tx * tx + ty * ty);
                if (len < 1e-5f)
                {
                    tx = 1f;
                    ty = 0f;
                    len = 1f;
                }
                float nx = -ty / len;
                float ny = tx / len;
                float hw = halfWidths != null && i < halfWidths.Length ? halfWidths[i] : 1f;
                Color32 c = colors != null && i < colors.Length ? colors[i] : new Color32(255, 255, 255, 255);
                AddVert(pts[i].x + nx * hw, pts[i].y + ny * hw, c);
                AddVert(pts[i].x - nx * hw, pts[i].y - ny * hw, c);
            }
            for (int i = 0; i < count - 1; i++)
            {
                int v = start + i * 2;
                AddTri(v, v + 2, v + 3);
                AddTri(v, v + 3, v + 1);
            }
        }

        /// <summary>
        /// 逐点变色的宽条带 + 一条**烘进条带内部**的高光脊（蛇身主体 + 内部高光一次画完）。
        /// 为什么不画成"主体条带 + 半透明高光条带"两层：半透明条带的每个四边形是独立三角形，
        /// 拐弯处左右两侧的四边形会互相重叠，alpha 叠成 2×（0.22 → 0.40），
        /// 沿身体就出现一片一片的亮格子 —— 真机上看到的就是"一节一节的色带"。
        /// 而**不透明**条带自身重叠不会产生任何叠加（颜色相同），所以把高光烘进同一个条带即彻底消除该现象。
        /// 几何：每节输出 5 个顶点，横截面偏移依次是 -1 / c-w / c / c+w / +1（单位 = 该节的半宽）。
        /// 脊心 c 按切线法线的"朝上分量"缩放（ridgeOffset × n.y）：它正好等于原型
        /// "把高光带沿屏幕 y 平移 0.36R"在**横截面上的投影** —— 水平段落在 0.06R…0.66R
        /// （与 render.js 逐像素一致），竖直段自动落回正中（该方向的平移本来就看不见）。
        /// 脊宽仍是原型的 0.6R，只是填充从"硬边色块"换成"以 c 为峰、两侧线性落到主体色"的渐变
        /// （顶点色插值天然给出三角剖面）—— 顺带把原型高光带的硬边也磨掉了。
        /// 高度连续：颜色是逐顶点插值的，沿长度没有任何离散台阶。
        /// </summary>
        /// <param name="halfWidths">逐点半宽（null / 越界按 1）。</param>
        /// <param name="colors">逐点主体色（null / 越界按白）。</param>
        /// <param name="ridgeColors">逐点高光脊色（null / 越界按白）。</param>
        /// <param name="ridgeOffset">脊心偏移（相对半宽，典型 0.36）。</param>
        /// <param name="ridgeWidth">脊宽（相对半宽，典型 0.6）。</param>
        public void StripGradRidge(Vector2[] pts, int count, float[] halfWidths, Color32[] colors,
            Color32[] ridgeColors, float ridgeOffset, float ridgeWidth)
        {
            if (count < 2) return;
            if (!HasRoom(count * 5, (count - 1) * 24)) return;

            int start = _verts.Count;
            float half = ridgeWidth * 0.5f;
            for (int i = 0; i < count; i++)
            {
                float tx;
                float ty;
                if (i == 0)
                {
                    tx = pts[1].x - pts[0].x;
                    ty = pts[1].y - pts[0].y;
                }
                else if (i == count - 1)
                {
                    tx = pts[i].x - pts[i - 1].x;
                    ty = pts[i].y - pts[i - 1].y;
                }
                else
                {
                    tx = pts[i + 1].x - pts[i - 1].x;
                    ty = pts[i + 1].y - pts[i - 1].y;
                }
                float len = Mathf.Sqrt(tx * tx + ty * ty);
                if (len < 1e-5f)
                {
                    tx = 1f;
                    ty = 0f;
                    len = 1f;
                }
                float nx = -ty / len;
                float ny = tx / len;

                float hw = halfWidths != null && i < halfWidths.Length ? halfWidths[i] : 1f;
                Color32 e = colors != null && i < colors.Length ? colors[i] : new Color32(255, 255, 255, 255);
                Color32 g = ridgeColors != null && i < ridgeColors.Length
                    ? ridgeColors[i] : new Color32(255, 255, 255, 255);

                // 脊心：把"世界 y 方向的上移"投影到法线上 —— n·(0,ridgeOffsetR) = ridgeOffset × n.y
                float c = ridgeOffset * ny;
                float lo = c - half;
                float hi = c + half;
                if (lo < -1f) lo = -1f;
                if (hi > 1f) hi = 1f;
                if (lo > hi) { float swap = lo; lo = hi; hi = swap; }

                AddVert(pts[i].x - nx * hw, pts[i].y - ny * hw, e);
                AddVert(pts[i].x + nx * hw * lo, pts[i].y + ny * hw * lo, e);
                AddVert(pts[i].x + nx * hw * c, pts[i].y + ny * hw * c, g);
                AddVert(pts[i].x + nx * hw * hi, pts[i].y + ny * hw * hi, e);
                AddVert(pts[i].x + nx * hw, pts[i].y + ny * hw, e);
            }
            for (int i = 0; i < count - 1; i++)
            {
                int v = start + i * 5;
                for (int k = 0; k < 4; k++)
                {
                    AddTri(v + k, v + 5 + k, v + 6 + k);
                    AddTri(v + k, v + 6 + k, v + 1 + k);
                }
            }
        }

        /// <summary>凸多边形填充（扇形展开，星形 / 皇冠 / 闪电 / 牙齿用）。</summary>
        public void Polygon(Vector2[] pts, int count, Color32 c)
        {
            if (count < 3) return;
            if (!HasRoom(count, (count - 2) * 3)) return;
            int start = _verts.Count;
            for (int i = 0; i < count; i++) AddVert(pts[i].x, pts[i].y, c);
            for (int i = 1; i < count - 1; i++) AddTri(start, start + i, start + i + 1);
        }

        /// <summary>星形（尖角爆发碎片 / 拾取星屑）：内外半径交替，中心扇形填充。</summary>
        public void Star(Vector2 center, float outer, float inner, int spikes, float rotRad, Color32 c)
        {
            if (spikes < 3) spikes = 3;
            int n = spikes * 2;
            if (!HasRoom(n + 1, n * 3)) return;
            int start = _verts.Count;
            AddVert(center.x, center.y, c);
            float step = Mathf.PI * 2f / n;
            for (int i = 0; i < n; i++)
            {
                float a = rotRad + step * i;
                float r = (i & 1) == 0 ? outer : inner;
                AddVert(center.x + Mathf.Cos(a) * r, center.y + Mathf.Sin(a) * r, c);
            }
            for (int i = 0; i < n; i++)
            {
                int v0 = start + 1 + i;
                int v1 = start + 1 + ((i + 1) % n);
                AddTri(start, v0, v1);
            }
        }

        /// <summary>
        /// 逐顶点色星形（尖角爆发：外圈半径随生命膨胀、alpha 随生命衰减，
        /// 用同一份顶点色即可，不需要中途换材质）。
        /// </summary>
        public void StarGrad(Vector2 center, float outer, float inner, int spikes, float rotRad, Color32 innerColor, Color32 outerColor)
        {
            if (spikes < 3) spikes = 3;
            int n = spikes * 2;
            if (!HasRoom(n + 1, n * 3)) return;
            int start = _verts.Count;
            AddVert(center.x, center.y, innerColor);
            float step = Mathf.PI * 2f / n;
            for (int i = 0; i < n; i++)
            {
                float a = rotRad + step * i;
                float r = (i & 1) == 0 ? outer : inner;
                AddVert(center.x + Mathf.Cos(a) * r, center.y + Mathf.Sin(a) * r, outerColor);
            }
            for (int i = 0; i < n; i++)
            {
                int v0 = start + 1 + i;
                int v1 = start + 1 + ((i + 1) % n);
                AddTri(start, v0, v1);
            }
        }

        /// <summary>把一组点按 heading 旋转后平移（局部坐标作画用；不分配）。</summary>
        public static Vector2 Local(Vector2 origin, float cos, float sin, float lx, float ly)
        {
            return new Vector2(origin.x + lx * cos - ly * sin, origin.y + lx * sin + ly * cos);
        }

        private static float MathUtil01(float v)
        {
            return v < 0f ? 0f : (v > 1f ? 1f : v);
        }
    }
}
