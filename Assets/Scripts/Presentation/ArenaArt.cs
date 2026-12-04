using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 一块"可替换素材"：一张图集贴图上的一个矩形 + 它在世界里的尺寸 / 轴心 / 朝向。
    /// 玩法职责：把「NPC 蛇头」「食物 / 金果 / 道具图标」的绘制与"素材从哪来"解耦 ——
    /// 现在没有任何实现（全程序化），将来把原版绘制代码离线烘焙成 PNG 图集后，
    /// 只需注入一个 <see cref="IArenaArtSource"/>，表现层立刻改用图集，程序化绘制自动退居回退分支。
    /// 不参与可替换的三样（见 docs/art-bible/PRESENTATION_NOTES.md「素材可替换性」）：
    /// 蛇身（任意长度连续路径 + 四段渐变）、冲击波（恒定线宽扩张环）、飘字（真文字）。
    /// </summary>
    public struct ArenaArtPart
    {
        /// <summary>图集贴图（null = 无效素材）。</summary>
        public Texture2D Texture;

        /// <summary>图集内的 UV 矩形（0~1，原点左下）。</summary>
        public Rect Uv;

        /// <summary>世界尺寸（宽 / 高，世界单位）；0 表示由绘制方按原型半径给默认值。</summary>
        public Vector2 Size;

        /// <summary>轴心（0~1，0.5/0.5 = 居中）。</summary>
        public Vector2 Pivot;

        /// <summary>素材自带的朝向偏移（弧度，0 = 素材朝 +x）。蛇头素材要跟着蛇头朝向旋转时给 0。</summary>
        public float RotationOffsetRad;

        /// <summary>是否拿到有效素材。</summary>
        public bool Valid;

        /// <summary>构造一块有效素材。</summary>
        public static ArenaArtPart Make(Texture2D tex, Rect uv, Vector2 size)
        {
            ArenaArtPart p = default(ArenaArtPart);
            p.Texture = tex;
            p.Uv = uv;
            p.Size = size;
            p.Pivot = new Vector2(0.5f, 0.5f);
            p.RotationOffsetRad = 0f;
            p.Valid = tex != null;
            return p;
        }
    }

    /// <summary>
    /// 素材来源（将来由"离线烘焙图集"实现）。key 约定见 <see cref="ArenaArt"/>。
    /// 实现方只需把 key 映射到图集上的 UV 矩形；拿不到就返回 false，绘制方自动回退程序化。
    /// </summary>
    public interface IArenaArtSource
    {
        bool TryGet(string key, out ArenaArtPart part);
    }

    /// <summary>
    /// 素材门面：全局唯一的注入点 + key 命名规则。
    /// 玩法职责：**默认状态 = Source == null → 全部程序化绘制**，与今天的行为逐像素一致；
    /// 注入之后只有"取到素材的那一部分"换成图集，其它部分不受影响（可逐件替换）。
    /// </summary>
    public static class ArenaArt
    {
        /// <summary>当前素材来源；null = 纯程序化（默认）。Boot 可以在 Build 之前注入。</summary>
        public static IArenaArtSource Source;

        /// <summary>
        /// 素材 key 命名规则（烘焙图集按这个 key 出图即可自动接管）。
        /// 头部固定四层 —— base / eyes / mouth / neck，每层独立取素材、独立回退（见 docs/art-bible/PRESENTATION_NOTES.md §6）。
        /// </summary>
        public static class Keys
        {
            /// <summary>玩家造型 key（玩家头不进 NPC 造型池）。</summary>
            public const string PlayerStyle = "player";

            /// <summary>
            /// 头底（白 / 中性色备用图）：决定轮廓与明暗，运行时按蛇主色**乘性着色**。
            /// 只有在拿不到"按颜色烘焙"的头底时才用这一张（见 <see cref="HeadBaseColored"/>）。
            /// </summary>
            public static string HeadBase(string styleKey)
            {
                return "head/" + StyleOf(styleKey) + "/base";
            }

            /// <summary>
            /// 头底（**按颜色烘焙**，首选）：`head/&lt;style&gt;/base#c&lt;idx&gt;`，idx = AI 颜色索引 0..7。
            /// 彩色底已经是最终色，运行时**不再乘色**（multiply 只能变暗，会把原版高光染平）。
            /// idx 必须来自 `RosterEntry.Color`（世界层分配的颜色），不能是渲染序号 —— 见 `PresColor.AiColorIndex`。
            /// </summary>
            public static string HeadBaseColored(string styleKey, int colorIndex)
            {
                return "head/" + StyleOf(styleKey) + "/base#c" + colorIndex;
            }

            /// <summary>从"按颜色烘焙"的 key 里取出颜色索引；不是这种 key 时返回 -1。</summary>
            public static int ParseBaseColorIndex(string key)
            {
                if (string.IsNullOrEmpty(key)) return -1;
                int at = key.LastIndexOf("#c", System.StringComparison.Ordinal);
                if (at < 0 || at + 2 >= key.Length) return -1;
                int value = 0;
                for (int i = at + 2; i < key.Length; i++)
                {
                    char ch = key[i];
                    if (ch < '0' || ch > '9') return -1;
                    value = value * 10 + (ch - '0');
                }
                return value;
            }

            /// <summary>眼睛层：可绕自身中心朝最近食物偏移 / 旋转。</summary>
            public static string HeadEyes(string styleKey)
            {
                return "head/" + StyleOf(styleKey) + "/eyes";
            }

            /// <summary>嘴部：嘴 / 牙 / 胡须（各造型差异最大的层）。</summary>
            public static string HeadMouth(string styleKey)
            {
                return "head/" + StyleOf(styleKey) + "/mouth";
            }

            /// <summary>尾部（颈）：头与蛇身衔接的遮缝段。</summary>
            public static string HeadNeck(string styleKey)
            {
                return "head/" + StyleOf(styleKey) + "/neck";
            }

            /// <summary>食物球体：普通食物与金果共用一张，靠 tint 区分颜色。</summary>
            public const string FoodOrb = "food/orb";

            /// <summary>食物表情覆盖层：face ∈ happy / wink / wide / tongue / sleepy。默认不着色。</summary>
            public static string FoodFace(string face)
            {
                return "food/face/" + (string.IsNullOrEmpty(face) ? "happy" : face);
            }

            /// <summary>金果皇冠（与 orb 同画布尺寸，皇冠画在应在的位置）。</summary>
            public const string FoodCrown = "food/crown";

            /// <summary>世界与 LIVE HUD 共同采样的道具图集（Baked/powerup_atlas）。</summary>
            public const string PowerupAtlas = "powerup/atlas";

            /// <summary>原有两张单图的资源 key；六技能单图是离线源稿，运行时只用图集。</summary>
            public static string Powerup(PowerupType type)
            {
                if (type == PowerupType.Boost) return "powerup/boost";
                if (type == PowerupType.Magnet) return "powerup/magnet";
                return null;
            }

            /// <summary>背景点阵图块（90×90 世界单位，圆点在正中）。</summary>
            public const string BackdropGrid = "backdrop/grid";

            /// <summary>
            /// 角色皮肤头像：`skin/&lt;id&gt;`（id 来自 <see cref="SkinCatalog"/>，例如 `skin/a1_spicy`）。
            /// 一张图就是整颗头（眼睛 / 嘴 / 信子 / 头巾都烘进去了），**优先覆盖**程序化头；
            /// 取不到就回落 <see cref="Heads.Draw"/>（SkinId 非空但图缺失 / 贴图槽满都算取不到）。
            /// </summary>
            public static string Skin(string skinId)
            {
                return string.IsNullOrEmpty(skinId) ? null : "skin/" + skinId;
            }

            /// <summary>造型 key → 目录名；空 / null 一律当玩家。</summary>
            public static string StyleOf(string styleKey)
            {
                return string.IsNullOrEmpty(styleKey) ? PlayerStyle : styleKey;
            }
        }

        /// <summary>是否有可替换素材来源（没有就整条素材通路都不建）。</summary>
        public static bool HasSource { get { return Source != null; } }

        /// <summary>
        /// 问 provider 有没有这一层（不建资源、不碰贴图）。逐层回退的判定用它，
        /// 与 <see cref="TryGet"/> 的区别：这里允许"登记了但贴图还不可用"也算有，便于逐层统计。
        /// </summary>
        public static bool Has(string key)
        {
            if (Source == null || string.IsNullOrEmpty(key)) return false;
            ArenaArtPart part;
            return Source.TryGet(key, out part) && part.Valid;
        }

        /// <summary>按 key 取素材；没有来源 / 取不到都返回 false（调用方必须能回退）。</summary>
        public static bool TryGet(string key, out ArenaArtPart part)
        {
            if (Source == null || string.IsNullOrEmpty(key))
            {
                part = default(ArenaArtPart);
                return false;
            }
            if (!Source.TryGet(key, out part)) return false;
            return part.Valid && part.Texture != null;
        }

        /// <summary>清空来源（测试 / 换素材集时用）。</summary>
        public static void Reset()
        {
            Source = null;
        }
    }

    /// <summary>
    /// 道具图标图集（`Assets/Resources/Baked/powerup_atlas.png` 的运行时门面）。
    ///
    /// **为什么图标要进图集**（层序问题的根因，别改回精灵层）：盘是程序化的、画在世界 Mesh 里，
    /// 而图标原来走 <see cref="ArtSpriteLayer"/>（独立 MeshRenderer，renderQueue 3001+）。
    /// 主网格（3000）里"谁盖谁"由三角形提交顺序决定，跨 MeshRenderer 只能整体在上或整体在下 ——
    /// 于是同一个道具的两半被拆到了两个层：**蛇头（也是 3001+ 的精灵）盖住盘、却被图标盖住**。
    /// 现在图标和盘都提交进同一张网格，层次由 `ArenaRenderer.DrawWorld` 的提交顺序一次决定。
    ///
    /// 图集布局见 tools/flat-powerups/bake_atlas.py：底行加速、磁铁、护盾、轻身，顶行锐角、贪食、毒刺、排斥。
    /// 每格 240²，可见最长边 210px（与原 LIVE 224/256 的比例一致），左下角白块供无贴图图元使用。
    /// </summary>
    public static class PowerupIcons
    {
        public const int AtlasWidth = 1024;
        public const int AtlasHeight = 512;
        public const int WhiteBlock = 8;
        private const int CellSize = 240;
        private const int CellStride = 256;
        private const int CellColumns = 4;
        public const float VisibleFraction = 210f / CellSize;
        public const int SkillCount = 6;

        /// <summary>纯白块中心（主网格里无贴图顶点统一采样）。</summary>
        public static readonly Vector2 WhiteUv =
            new Vector2(WhiteBlock * 0.5f / AtlasWidth, WhiteBlock * 0.5f / AtlasHeight);

        public static int SkillIndex(PowerupType type)
        {
            return (int)type - (int)PowerupType.Shield;
        }

        public static PowerupType SkillAt(int index)
        {
            return (PowerupType)((int)PowerupType.Shield + index);
        }

        public static string SkillName(PowerupType type)
        {
            switch (type)
            {
                case PowerupType.Shield: return "护盾";
                case PowerupType.LightBody: return "轻身";
                case PowerupType.SharpTurn: return "锐角";
                case PowerupType.Gluttony: return "贪食";
                case PowerupType.PoisonSpike: return "毒刺";
                case PowerupType.Repulsion: return "排斥";
                default: return string.Empty;
            }
        }

        private static bool _tried;
        private static Texture2D _texture;

        /// <summary>图集是否已装好（没装好时道具图标退化成类型色圆点，仍然与盘同层）。</summary>
        public static bool Installed { get { return _texture != null; } }

        /// <summary>图集贴图（没装好时 null）。</summary>
        public static Texture2D Texture { get { return _texture; } }

        /// <summary>
        /// 向素材来源要图集（只在 ArenaPresenter.Build 里调一次）。取不到 / 尺寸与布局不符都返回 false ——
        /// 尺寸校验是防"图集被重新导入成 POT 缩放后的尺寸"这类静默错位：宁可用类型色圆点，也不画错位的图标。
        /// </summary>
        public static bool Install()
        {
            if (_texture != null) return true;
            if (_tried) return false;
            _tried = true;

            ArenaArtPart part;
            if (!ArenaArt.TryGet(ArenaArt.Keys.PowerupAtlas, out part)) return false;
            if (part.Texture == null) return false;
            if (part.Texture.width != AtlasWidth || part.Texture.height != AtlasHeight) return false;

            // 采样口径显式钉死：与旧精灵层（图标各自的 PNG：双线性、Clamp、无 mip）一致。
            // 不依赖 .meta 的导入设置，重导一次也不会悄悄变成 Repeat / Point。
            part.Texture.filterMode = FilterMode.Bilinear;
            part.Texture.wrapMode = TextureWrapMode.Clamp;

            _texture = part.Texture;
            return true;
        }

        /// <summary>取某个道具类型的图标 uv 矩形（未安装时返回 false，调用方必须回退程序化圆点）。</summary>
        public static bool TryGet(PowerupType type, out Rect uv)
        {
            // PowerupType = 0..7 in the same order as the atlas (bottom row first in UV space).
            int index = (int)type;
            if (_texture != null && index >= 0 && index < CellColumns * 2)
            {
                int x = 8 + index % CellColumns * CellStride;
                int y = 12 + index / CellColumns * CellStride;
                uv = new Rect(x / (float)AtlasWidth, y / (float)AtlasHeight,
                    CellSize / (float)AtlasWidth, CellSize / (float)AtlasHeight);
                return true;
            }
            uv = default(Rect);
            return false;
        }
    }

    /// <summary>
    /// 素材四边形层：把 <see cref="ArenaArtPart"/> 画成带 UV 的四边形。
    /// 玩法职责：**只有注入素材之后才会被创建**（ArenaPresenter 里先问 ArenaArt.HasSource）；
    /// 与程序化网格分开的原因是材质不同（素材必须带贴图），而程序化那条路刻意保持"无贴图 + 单材质"。
    /// 每张贴图一个 bucket（各自一份 Mesh + 一个 renderQueue），bucket 懒创建，数量上限 24。
    /// **这一层整体盖在主网格（renderQueue 3000）之上**，所以只有"本来就该盖住一切"的东西能进来：
    /// 现在只剩角色皮肤头像（最多 11 张，见 SkinCatalog）；食物 / 道具盘 / 道具图标都已回到主网格
    /// （道具图标走 <see cref="PowerupIcons"/> 图集，理由见那个类的注释）。
    /// 槽满时 Push 返回 false，调用方逐件回落程序化（绝不出现"以为画了却没画"）。
    /// </summary>
    public sealed class ArtSpriteLayer
    {
        private const int MaxBuckets = 24;
        private const int QueueBase = 3001;

        private sealed class Bucket
        {
            public Texture2D Texture;
            public bool Additive;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public Material Material;
            public MeshFilter Filter;
            public readonly List<Vector3> Verts = new List<Vector3>(1024);
            public readonly List<Vector2> Uvs = new List<Vector2>(1024);
            public readonly List<Color32> Colors = new List<Color32>(1024);
            public readonly List<int> Tris = new List<int>(1536);
        }

        private readonly Bucket[] _buckets = new Bucket[MaxBuckets];
        private readonly Bounds _bounds;
        private Transform _parent;
        /// <summary>结算舞台用：把剔除包围盒临时搬到舞台视野，否则 y≈40000 的舞台会让整块素材被视锥剔除。</summary>
        private Bounds _boundsOverride;
        private bool _hasBoundsOverride;

        public ArtSpriteLayer()
        {
            Vector2 center = GameConfig.World.Center;
            _bounds = new Bounds(
                new Vector3(center.x, -center.y, 0f),
                new Vector3(GameConfig.World.Width * 2f, GameConfig.World.Height * 2f, 8f));
        }

        /// <summary>把剔除包围盒临时搬到给定世界矩形（结算舞台每帧调用）。</summary>
        public void SetWorldBounds(Rect viewWorld)
        {
            Vector2 c = new Vector2(viewWorld.center.x, viewWorld.center.y);
            _boundsOverride = new Bounds(new Vector3(c.x, c.y, 0f),
                new Vector3(viewWorld.width * 1.2f + 64f, viewWorld.height * 1.2f + 64f, 8f));
            _hasBoundsOverride = true;
        }

        /// <summary>还回战场包围盒（离开结算必须调，否则局内素材会被剔）。</summary>
        public void ResetWorldBounds()
        {
            _hasBoundsOverride = false;
        }
        /// <summary>挂到哪个父节点下（ArenaPresenter 的世界根节点）。</summary>
        public void SetParent(Transform parent)
        {
            _parent = parent;
        }

        /// <summary>本帧有没有真的画过素材（没画就不用提交）。</summary>
        public bool HasContent
        {
            get
            {
                for (int i = 0; i < _buckets.Length; i++)
                {
                    if (_buckets[i] != null && _buckets[i].Verts.Count > 0) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// 整层显示 / 隐藏（只切 MeshRenderer.enabled，不动 Mesh 数据）。
        /// 用途见 <see cref="ArenaPresenter.SuspendOtherPresenters"/>：这一层（renderQueue 3001+）盖在
        /// 主网格之上，相机全关时若还留在场景里，别人的相机就会把上一局的蛇头一起画到自己的画面上。
        /// </summary>
        public void SetRenderersEnabled(bool on)
        {
            for (int i = 0; i < _buckets.Length; i++)
            {
                Bucket b = _buckets[i];
                if (b == null || b.Renderer == null) continue;
                if (b.Renderer.enabled != on) b.Renderer.enabled = on;
            }
        }

        /// <summary>开始新的一帧。</summary>
        public void Begin()
        {
            for (int i = 0; i < _buckets.Length; i++)
            {
                Bucket b = _buckets[i];
                if (b == null) continue;
                b.Verts.Clear();
                b.Uvs.Clear();
                b.Colors.Clear();
                b.Tris.Clear();
            }
        }

        /// <summary>
        /// 压入一块素材。center 是世界坐标；rotationRad 是绕 +z 的旋转（0 = 素材原朝向）；
        /// scale 是整体缩放（呼吸 / 脉冲用）；tint 乘到顶点色上（食物颜色靠它，一张灰白素材就能出 6 色）。
        /// <para>返回 false = **真的没画出来**（素材无效 / 贴图槽已满）。调用方必须据此回退到程序化绘制 ——
        /// 之前这里是 void 且上层无脑 return true，导致"槽满被丢 + 以为画了 + 不回退"，
        /// 真机上表现为 AI 蛇头没有五官、部分食物没有表情。</para>
        /// </summary>
        public bool Push(ArenaArtPart part, Vector2 center, float rotationRad, float scale, Color tint)
        {
            return Push(part, center, rotationRad, new Vector2(scale, scale), tint);
        }

        /// <summary>逐轴缩放版（食物的呼吸是 x/y 反向挤压：sx = 1+beat·0.06、sy = 1-beat·0.06）。</summary>
        public bool Push(ArenaArtPart part, Vector2 center, float rotationRad, Vector2 scale, Color tint)
        {
            if (!part.Valid || part.Texture == null) return false;
            Bucket b = GetBucket(part.Texture);
            if (b == null) return false;   // 槽位满：明确失败，让调用方回退

            return PushTo(b, part, center, rotationRad, scale, tint);
        }

        // Reserve both blend modes before the first neon vertex. A full bucket table must leave no half-head.
        public bool PrepareWebMotion(Texture2D atlas, Material additiveTemplate)
        {
            if (atlas == null || additiveTemplate == null || additiveTemplate.shader == null || !additiveTemplate.shader.isSupported) return false;
            Bucket normal = null, add = null;
            int slots = 0;
            for (int i = 0; i < _buckets.Length; i++)
            {
                Bucket b = _buckets[i];
                if (b == null) { slots++; continue; }
                if (!ReferenceEquals(b.Texture, atlas)) continue;
                if (b.Additive) add = b; else normal = b;
            }
            if (slots < (normal == null ? 1 : 0) + (add == null ? 1 : 0)) return false;
            if (normal == null) normal = GetBucket(atlas);
            if (add == null)
            {
                for (int i = 0; i < _buckets.Length; i++) if (_buckets[i] == null)
                {
                    add = _buckets[i] = CreateBucket(atlas, i, additiveTemplate);
                    // Queue slots are spaced by two, even if the regular bucket was used by glitch first.
                    add.Material.renderQueue = normal.Material.renderQueue + 1;
                    break;
                }
            }
            return add != null;
        }

        public bool PushWebAdditive(ArenaArtPart part, Vector2 center, float rotationRad, float scale, Color tint)
        {
            if (!part.Valid || part.Texture == null) return false;
            for (int i = 0; i < _buckets.Length; i++)
            {
                Bucket b = _buckets[i];
                if (b != null && b.Additive && ReferenceEquals(b.Texture, part.Texture))
                    return PushTo(b, part, center, rotationRad, new Vector2(scale, scale), tint);
            }
            return false;
        }

        private static bool PushTo(Bucket b, ArenaArtPart part, Vector2 center, float rotationRad, Vector2 scale, Color tint)
        {
            float w = part.Size.x <= 0f ? 32f : part.Size.x;
            float h = part.Size.y <= 0f ? 32f : part.Size.y;
            w *= scale.x;
            h *= scale.y;

            float rot = rotationRad + part.RotationOffsetRad;
            float cos = Mathf.Cos(rot);
            float sin = Mathf.Sin(rot);
            float px = part.Pivot.x;
            float py = part.Pivot.y;

            // 局部四角（以轴心为原点）
            float lx0 = -w * px;
            float ly0 = -h * py;
            float lx1 = lx0 + w;
            float ly1 = ly0 + h;

            int baseIndex = b.Verts.Count;
            AddCorner(b, center, cos, sin, lx0, ly0, part.Uv.xMin, part.Uv.yMin, tint);
            AddCorner(b, center, cos, sin, lx1, ly0, part.Uv.xMax, part.Uv.yMin, tint);
            AddCorner(b, center, cos, sin, lx1, ly1, part.Uv.xMax, part.Uv.yMax, tint);
            AddCorner(b, center, cos, sin, lx0, ly1, part.Uv.xMin, part.Uv.yMax, tint);
            b.Tris.Add(baseIndex);
            b.Tris.Add(baseIndex + 1);
            b.Tris.Add(baseIndex + 2);
            b.Tris.Add(baseIndex);
            b.Tris.Add(baseIndex + 2);
            b.Tris.Add(baseIndex + 3);
            return true;
        }

        private static void AddCorner(Bucket b, Vector2 c, float cos, float sin, float lx, float ly, float u, float v, Color tint)
        {
            b.Verts.Add(new Vector3(c.x + lx * cos - ly * sin, c.y + lx * sin + ly * cos, 0f));
            b.Uvs.Add(new Vector2(u, v));
            b.Colors.Add(tint);
        }

        /// <summary>把各 bucket 的缓冲上传（顶点数 0 的 bucket 只清空）。</summary>
        public void Upload()
        {
            for (int i = 0; i < _buckets.Length; i++)
            {
                Bucket b = _buckets[i];
                if (b == null || b.Mesh == null) continue;
                b.Mesh.Clear();
                if (b.Verts.Count > 0 && b.Tris.Count > 0)
                {
                    b.Mesh.SetVertices(b.Verts);
                    b.Mesh.SetUVs(0, b.Uvs);
                    b.Mesh.SetColors(b.Colors);
                    b.Mesh.SetTriangles(b.Tris, 0);
                }
                b.Mesh.bounds = _hasBoundsOverride ? _boundsOverride : _bounds;
            }
        }

        /// <summary>释放全部 bucket。</summary>
        public void Dispose()
        {
            for (int i = 0; i < _buckets.Length; i++)
            {
                Bucket b = _buckets[i];
                if (b == null) continue;
                if (b.Mesh != null) Object.DestroyImmediate(b.Mesh);
                if (b.Material != null) Object.DestroyImmediate(b.Material);
                if (b.Renderer != null) Object.DestroyImmediate(b.Renderer.gameObject);
                _buckets[i] = null;
            }
        }

        private Bucket GetBucket(Texture2D tex)
        {
            for (int i = 0; i < _buckets.Length; i++)
            {
                if (_buckets[i] != null && !_buckets[i].Additive && ReferenceEquals(_buckets[i].Texture, tex)) return _buckets[i];
            }
            for (int i = 0; i < _buckets.Length; i++)
            {
                if (_buckets[i] == null)
                {
                    _buckets[i] = CreateBucket(tex, i);
                    return _buckets[i];
                }
            }
            // 槽位已满（MaxBuckets 张不同贴图）：后面的素材不画，让调用方回落程序化
            // （要彻底解决就把所有素材合并进一张图集，见 PRESENTATION_NOTES §6）。
            return null;
        }

        private Bucket CreateBucket(Texture2D tex, int index, Material additive = null)
        {
            Bucket b = new Bucket();
            b.Texture = tex;
            b.Mesh = new Mesh();
            b.Mesh.name = "ArenaSprites_" + index;
            b.Mesh.hideFlags = HideFlags.DontSave;
            b.Mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            b.Mesh.MarkDynamic();
            b.Mesh.bounds = _hasBoundsOverride ? _boundsOverride : _bounds;

            GameObject go = new GameObject("ArenaSprites_" + index);
            go.hideFlags = HideFlags.DontSave;
            if (_parent != null) go.transform.SetParent(_parent, false);
            b.Filter = go.AddComponent<MeshFilter>();
            b.Filter.sharedMesh = b.Mesh;
            b.Renderer = go.AddComponent<MeshRenderer>();
            b.Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            b.Renderer.receiveShadows = false;
            b.Renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            b.Renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            b.Additive = additive != null;
            b.Material = b.Additive ? new Material(additive) : ArenaCanvas.NewSpriteMaterial(tex, "ArenaSpriteMaterial_" + index);
            b.Material.mainTexture = tex;
            b.Material.hideFlags = HideFlags.DontSave;
            b.Material.renderQueue = QueueBase + index * 2;
            b.Renderer.sharedMaterial = b.Material;
            return b;
        }
    }

    /// <summary>
    /// 每帧的"素材出口"：程序化绘制走 <see cref="Painter"/>，可替换素材走 <see cref="Sprites"/>。
    /// 玩法职责：让每个元素只有一行判断 ——
    /// <c>if (art.PushSprite(key, center, rot, scale, tint)) return;</c> 取到素材就画素材，取不到就走下面的程序化绘制。
    /// 这样"程序化绘制"不会被写死在调用点里，将来换素材只需注入 <see cref="ArenaArt.Source"/>。
    /// </summary>
    public struct ArtPainter
    {
        /// <summary>程序化网格绘制器（永远有效）。</summary>
        public MeshPainter Painter;

        /// <summary>素材层（可能为 null：没有注入素材来源时连对象都不建）。</summary>
        public ArtSpriteLayer Sprites;

        public ArtPainter(MeshPainter painter, ArtSpriteLayer sprites)
        {
            Painter = painter;
            Sprites = sprites;
        }

        /// <summary>尝试用素材画一块（返回 true 表示已画，调用方直接 return）。</summary>
        public bool PushSprite(string key, Vector2 center, float rotationRad, float scale, Color tint)
        {
            return PushSprite(key, center, rotationRad, new Vector2(scale, scale), 0f, tint);
        }

        /// <summary>逐轴缩放的素材（食物呼吸挤压用）。</summary>
        public bool PushSprite(string key, Vector2 center, float rotationRad, Vector2 scale, float worldSize, Color tint)
        {
            if (Sprites == null) return false;
            ArenaArtPart part;
            if (!ArenaArt.TryGet(key, out part)) return false;
            FitSize(ref part, worldSize);
            // 透传真实结果：贴图槽满时 Push 返回 false，调用方必须回退程序化绘制
            return Sprites.Push(part, center, rotationRad, scale, tint);
        }

        /// <summary>尝试用素材画一块，并且素材自带尺寸（取不到返回 false）。</summary>
        public bool PushSpriteSized(string key, Vector2 center, float rotationRad, float worldSize, float scale, Color tint)
        {
            return PushSprite(key, center, rotationRad, new Vector2(scale, scale), worldSize, tint);
        }

        /// <summary>
        /// 素材没带世界尺寸时按"内接于 worldSize 见方"换算（保持 PNG 长宽比）。
        /// 四层头部 / 食物各层的图都按同一块方形画布出图，图层按这个规则自然对齐。
        /// </summary>
        private static void FitSize(ref ArenaArtPart part, float worldSize)
        {
            if (worldSize <= 0f) return;
            if (part.Size.x > 0f && part.Size.y > 0f) return;

            float aspect = 1f;
            if (part.Texture != null && part.Texture.height > 0)
            {
                aspect = part.Texture.width / (float)part.Texture.height;
            }
            if (aspect >= 1f) part.Size = new Vector2(worldSize, worldSize / aspect);
            else part.Size = new Vector2(worldSize * aspect, worldSize);
        }
    }
}
