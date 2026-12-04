using UnityEngine;
using UnityEngine.Rendering;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 竞技场画布：把 MeshPainter 一帧的顶点/颜色/索引上传到**一张** Mesh，挂在一个 MeshRenderer 上。
    /// 玩法职责：整个画面（背景 + 墙 + 食物 + 道具 + 蛇 + 粒子 + 冲击波 + 闪白）只有 1 个 draw call，
    /// 且运行时零美术资源 —— 材质用的是内置 shader（Sprites/Default → UI/Default → Hidden/Internal-Colored
    /// 三级回退），贴图默认是一张 4×4 纯白，构建时不会被剥离（TECH_DESIGN / 素材可替换性讨论的结论）。
    /// 唯一的例外是道具图标：<see cref="SetAtlas"/> 把主贴图换成 `Baked/powerup_atlas`（图集原点仍是纯白），
    /// 于是图标和底盘能在**同一张网格里**按提交顺序叠放（层次问题见 ArenaRenderer.DrawWorld）。
    /// z 排序：全部顶点 z = 0，依靠「三角形提交顺序 + ZWrite Off + 透明队列」定层次。
    /// </summary>
    public sealed class ArenaCanvas
    {
        private GameObject _go;
        private MeshFilter _filter;
        private MeshRenderer _renderer;
        private Mesh _mesh;
        private Material _material;
        private Texture2D _white;
        private Bounds _bounds;
        private Bounds _worldBounds;
        private readonly MeshPainter _painter;
        /// <summary>材质贴图是不是图集（= 需要逐帧上传 UV）。默认 false：4×4 纯白贴图下面 UV 没有意义。</summary>
        private bool _useUvs;

        public ArenaCanvas()
        {
            _painter = new MeshPainter(PresConst.VertexSeedCapacity, PresConst.IndexSeedCapacity);
            // 世界尺寸固定 4800×2700（模拟坐标 y 向下 → 世界 y ∈ [-2700, 0]），包围盒一次算好，
            // 每帧只赋值不重算（RecalculateBounds 要遍历全部顶点，是纯浪费）。
            Vector2 center = PoseSnake.Config.GameConfig.World.Center;
            _worldBounds = new Bounds(
                new Vector3(center.x, -center.y, 0f),
                new Vector3(PoseSnake.Config.GameConfig.World.Width * 2f, PoseSnake.Config.GameConfig.World.Height * 2f, 8f));
            _bounds = _worldBounds;
        }

        /// <summary>本帧的绘制器（每帧 Begin() → 加图元 → Upload()）。</summary>
        public MeshPainter Painter { get { return _painter; } }

        /// <summary>底层 MeshRenderer（需要改层级 / 关闭时用；正常情况下不用碰）。</summary>
        public MeshRenderer Renderer { get { return _renderer; } }

        /// <summary>运行时创建的共享材质（需要换贴图时用）。</summary>
        public Material Material { get { return _material; } }

        /// <summary>当前写回 Mesh 的剔除包围盒（诊断用）。</summary>
        public Bounds WorldBounds { get { return _bounds; } }

        /// <summary>
        /// 把剔除包围盒改成"这一帧真正画在哪里"的世界矩形（结算舞台在 y ≈ +40000，
        /// 离战场 40000 远；沿用它就整张网格被视锥剔除，画面只剩相机底色 —— 纯黑就是这么来的）。
        /// 每帧 Upload 前调一次；离开结算时用 <see cref="ResetWorldBounds"/> 还原。
        /// </summary>
        public void SetWorldBounds(Rect worldRect)
        {
            float w = Mathf.Max(1f, worldRect.width);
            float h = Mathf.Max(1f, worldRect.height);
            _bounds = new Bounds(
                new Vector3(worldRect.center.x, worldRect.center.y, 0f),
                new Vector3(w * 1.1f, h * 1.1f, 16f));
        }

        /// <summary>还原成战场包围盒（局内 / 重开一局）。</summary>
        public void ResetWorldBounds()
        {
            _bounds = _worldBounds;
        }

        /// <summary>建 GameObject 与 Mesh（只在初始化时调一次）。</summary>
        public void Build(Transform parent)
        {
            if (_go != null) return;

            _go = new GameObject(PresConst.MeshObjectName);
            _go.hideFlags = HideFlags.DontSave;
            if (parent != null) _go.transform.SetParent(parent, false);
            _go.transform.position = Vector3.zero;

            _mesh = new Mesh();
            _mesh.name = "ArenaMesh";
            _mesh.hideFlags = HideFlags.DontSave;
            _mesh.indexFormat = IndexFormat.UInt32;
            _mesh.MarkDynamic();
            _mesh.bounds = _bounds;

            _filter = _go.AddComponent<MeshFilter>();
            _filter.sharedMesh = _mesh;

            _renderer = _go.AddComponent<MeshRenderer>();
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.lightProbeUsage = LightProbeUsage.Off;
            _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

            _white = WhiteTexture();
            _material = NewSpriteMaterial(_white, "ArenaMaterial");
            _renderer.sharedMaterial = _material;
        }

        /// <summary>把本帧画好的缓冲传上去（顶点数 0 时只清空）。</summary>
        public void Upload()
        {
            if (_mesh == null) return;
            int vcount = _painter.VertexCount;
            int icount = _painter.IndexCount;

            _mesh.Clear();
            if (vcount > 0 && icount > 0)
            {
                _mesh.SetVertices(_painter.Vertices);
                _mesh.SetColors(_painter.Colors);
                if (_useUvs) _mesh.SetUVs(0, _painter.Uvs);
                _mesh.SetTriangles(_painter.Triangles, 0);
            }
            // Mesh.Clear() 会把 bounds 归零，而 MeshRenderer 靠 bounds 做剔除 —— 每帧必须写回去。
            _mesh.bounds = _bounds;
        }

        /// <summary>
        /// 把主网格材质换成道具图标图集（图集原点 (0,0) 处有一块纯白，见 PowerupIcons）。
        /// 换完之后 <see cref="MeshPainter.TexturedQuad"/> 才能画出图标；其余图元的顶点色照旧透传，
        /// 因为它们的 UV 全落在那一块纯白上（<see cref="MeshPainter.WhiteUv"/>）。
        /// **must be called before the first RenderFrame**（ArenaPresenter.Build 里）：
        /// 材质只有一个贴图槽，图集加载失败时保持 4×4 纯白 + 程序化兜底，画面不会出现空洞。
        /// </summary>
        public void SetAtlas(Texture2D atlas, Vector2 whiteUv)
        {
            if (atlas == null || _material == null) return;
            _material.mainTexture = atlas;
            _painter.WhiteUv = whiteUv;
            _useUvs = true;
        }

        /// <summary>释放（Boot 换场景 / 退出时调）。</summary>
        public void Dispose()
        {
            if (_mesh != null) Object.DestroyImmediate(_mesh);
            if (_material != null) Object.DestroyImmediate(_material);
            if (_white != null) Object.DestroyImmediate(_white);
            if (_go != null) Object.DestroyImmediate(_go);
            _mesh = null;
            _material = null;
            _white = null;
            _go = null;
        }

        // ------------------------------------------------------------------
        // 材质 / 贴图（运行时生成，零美术资源）
        // ------------------------------------------------------------------

        /// <summary>
        /// 内置 shader 的三级回退。为什么不自己写 shader：工程里不能带 .shader 资源文件，
        /// 而 Shader.Find 只能命中"内置 / 已包含"的 shader —— Sprites/Default 与 UI/Default
        /// 都在 Unity 默认的 Always Included Shaders 里，打包不会被剥离（Particles/Standard Unlit 会）。
        /// </summary>
        public static Shader ResolveSpriteShader()
        {
            Shader s = Shader.Find("Sprites/Default");
            if (s == null) s = Shader.Find("UI/Default");
            if (s == null) s = Shader.Find("Hidden/Internal-Colored");
            return s;
        }

        /// <summary>建一份透明队列的 sprite 材质（顶点色 × 贴图，ZWrite Off，双面）。</summary>
        public static Material NewSpriteMaterial(Texture texture, string name)
        {
            Shader shader = ResolveSpriteShader();
            if (shader == null)
            {
                // 只可能出现在"shader 被剥离的畸形构建"里；退到默认材质，画面会平但不会崩。
                return new Material(Shader.Find("Unlit/Texture"));
            }

            Material mat = new Material(shader);
            mat.name = name;
            mat.hideFlags = HideFlags.DontSave;
            if (texture != null) mat.mainTexture = texture;
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            mat.renderQueue = 3000;
            return mat;
        }

        /// <summary>4×4 纯白贴图（Sprites/Default 的 _MainTex 默认值就是 white，这里显式给一张更保险）。</summary>
        public static Texture2D WhiteTexture()
        {
            Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            tex.name = "ArenaWhite";
            tex.hideFlags = HideFlags.DontSave;
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            Color32[] px = new Color32[16];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }
    }
}
