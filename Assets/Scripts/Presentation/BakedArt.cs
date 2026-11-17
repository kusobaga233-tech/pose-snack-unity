using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 烘焙素材的 Resources 实现：把 `Assets/Resources/Baked/` 下由"离线烘焙"产出的 PNG 注册进 <see cref="ArenaArt.Source"/>。
    /// 玩法职责：
    ///   · **批量预载**：<see cref="InstallIfAvailable"/> 启动时把已知 key 全问一遍（`Resources.Load` 自带缓存），
    ///     一张都没有就**不注册**、保持纯程序化 —— 素材没到位时工程照常跑，连素材层对象都不建；
    ///   · **逐件回退**：任何一张取不到（文件缺失 / 导入失败 / 大小写不符）就返回 false，
    ///     绘制方只回退那一层的程序化绘制，绝不让画面出现空洞；
    ///   · **静默**：加载失败不抛异常、不打日志（`Resources.Load` 缺失只会返回 null；内部调用异常也被吞掉）；
    ///   · **否定结果也缓存**：缺件的 key 只尝试一次，不会每帧重试 I/O。
    /// 命名映射见 <see cref="PathFor"/>（与 docs/PRESENTATION_NOTES.md §6 的表格一一对应）。
    /// 注意：PNG 的 `.meta` 由 Unity 自动导入生成，本文件不碰任何资源文件。
    /// </summary>
    public sealed class BakedArtSource : IArenaArtSource
    {
        /// <summary>Resources 根目录（`Assets/Resources/` 下必须有 `Baked/`）。</summary>
        public const string Root = "Baked/";

        /// <summary>贴图加载委托：默认走 `Resources.Load`，离线断言 / 换渠道时注入。</summary>
        public delegate Texture2D TextureLoader(string resourcesPath);

        private readonly TextureLoader _loader;
        private readonly Dictionary<string, ArenaArtPart> _cache = new Dictionary<string, ArenaArtPart>(64);

        private int _attempts;
        private int _loaded;

        /// <summary>真正发起过多少次加载尝试（断言：缺件的 key 只试一次）。</summary>
        public int LoadAttempts { get { return _attempts; } }

        /// <summary>成功拿到多少张（0 = 素材没到位）。</summary>
        public int LoadedCount { get { return _loaded; } }

        /// <summary>默认走 Resources。</summary>
        public BakedArtSource()
            : this(LoadFromResources)
        {
        }

        /// <summary>注入加载器（测试 / 换渠道）。loader 为 null 时退回 Resources。</summary>
        public BakedArtSource(TextureLoader loader)
        {
            _loader = loader != null ? loader : LoadFromResources;
        }

        // ------------------------------------------------------------------
        // key → 文件名
        // ------------------------------------------------------------------

        /// <summary>
        /// 素材 key → Resources 路径（不含扩展名）的**首选**一条。取不到映射返回 null（调用方据此静默回退）。
        /// 规则：`head/&lt;style&gt;/base#c&lt;idx&gt;`（按颜色烘焙的头底，首选）；
        /// `head/&lt;style&gt;/{base|eyes|mouth|neck}`；`food/orb`、`food/face/&lt;face&gt;`、`food/crown`；
        /// `powerup/{plate|boost|magnet}`；`backdrop/grid`；`skin/&lt;id&gt;`（角色皮肤头像）。
        /// 完整的有序候选见 <see cref="PathCandidates"/>（头底会多一条"同款共用"的退路）。
        /// </summary>
        public static string PathFor(string key)
        {
            string[] list = PathCandidates(key);
            return list.Length > 0 ? list[0] : null;
        }

        /// <summary>
        /// key → 有序的 Resources 路径候选（第一个是首选）。
        /// 头底有两条退路：
        ///   1. `head_base_&lt;style&gt;_c&lt;idx&gt;`（该造型自己的彩色底）
        ///   2. `head_base_&lt;共用造型&gt;_c&lt;idx&gt;`（googly / bucktooth / moustache / shocked 四款是同一个圆头轮廓，
        ///      烘焙侧只出一套彩色底，于是这四款在**同一颜色索引**下读到同一张贴图 —— 同一条路径 ⇒
        ///      `Resources.Load` 返回同一个实例，断言里用"路径字符串相等"来验证这一点）
        /// 白底备用图（`head_base_&lt;style&gt;`）同样有"同款共用"的退路。
        /// 角色皮肤只有一条：`skin/&lt;id&gt;` → `Baked/skin_&lt;id&gt;`（id 里带下划线，不能再按 `/` 切分）。
        /// </summary>
        public static string[] PathCandidates(string key)
        {
            if (string.IsNullOrEmpty(key)) return EmptyPaths;

            if (key.StartsWith("skin/", System.StringComparison.Ordinal))
            {
                string skinId = key.Substring(5);
                if (skinId.Length == 0) return EmptyPaths;
                return One(Root + "skin_" + skinId);
            }

            if (key.StartsWith("head/", System.StringComparison.Ordinal))
            {
                int slash = key.IndexOf('/', 5);
                if (slash < 0) return EmptyPaths;
                string style = key.Substring(5, slash - 5);
                string layer = key.Substring(slash + 1);

                if (layer.StartsWith("base#c", System.StringComparison.Ordinal))
                {
                    int colorIndex = ArenaArt.Keys.ParseBaseColorIndex(layer);
                    if (colorIndex < 0) return EmptyPaths;
                    string shared = Heads.SharedBaseStyle(style);
                    if (shared == style)
                    {
                        return new string[] { Root + "head_base_" + style + "_c" + colorIndex };
                    }
                    return new string[]
                    {
                        Root + "head_base_" + style + "_c" + colorIndex,
                        Root + "head_base_" + shared + "_c" + colorIndex
                    };
                }
                if (layer == "base")
                {
                    string shared = Heads.SharedBaseStyle(style);
                    if (shared == style) return new string[] { Root + "head_base_" + style };
                    return new string[] { Root + "head_base_" + style, Root + "head_base_" + shared };
                }
                if (layer == "eyes") return new string[] { Root + "eyes_" + style };
                if (layer == "mouth") return new string[] { Root + "mouth_" + style };
                if (layer == "neck") return new string[] { Root + "neck_" + style };
                return EmptyPaths;
            }

            if (key == ArenaArt.Keys.FoodOrb) return One(Root + "food_orb");
            if (key == ArenaArt.Keys.FoodCrown) return One(Root + "food_crown");
            if (key == ArenaArt.Keys.PowerupPlate) return One(Root + "powerup_plate");
            if (key == ArenaArt.Keys.BackdropGrid) return One(Root + "bg_grid_tile");

            if (key.StartsWith("food/face/", System.StringComparison.Ordinal))
            {
                return One(Root + "food_face_" + key.Substring(10));
            }
            if (key.StartsWith("powerup/", System.StringComparison.Ordinal))
            {
                return One(Root + "powerup_" + key.Substring(8));
            }
            return EmptyPaths;
        }

        private static readonly string[] EmptyPaths = new string[0];

        private static string[] One(string path)
        {
            return new string[] { path };
        }

        /// <summary>
        /// 全部已知 key（启动批量预载 / 断言用）。
        /// **不含 `head/&lt;style&gt;/neck`**：Neck 层已从 <see cref="Heads"/> 整体删除、绘制期 0 引用，
        /// 再预载就是白占一次启动时的 Texture2D 加载（`Assets/Resources/Baked/neck_*.png` 文件与
        /// <see cref="ArenaArt.Keys.HeadNeck"/> 常量都保留，只是不再预载）。
        /// 9 款 NPC × 3 层 + 9 款 × 8 色的彩色头底 + 玩家 × 3 层 + 食物 3 类 + 5 张脸 + 道具 3 张 + 背景点阵 1 = 113；
        /// 再加角色皮肤 `skin/&lt;id&gt;`（有几个加几个，当前 skins.json 里 11 个）= 124。
        /// </summary>
        public static string[] AllKeys()
        {
            List<string> keys = new List<string>(160);
            for (int i = 0; i < Heads.StyleKeys.Length; i++)
            {
                keys.Add(ArenaArt.Keys.HeadBase(Heads.StyleKeys[i]));
                keys.Add(ArenaArt.Keys.HeadEyes(Heads.StyleKeys[i]));
                keys.Add(ArenaArt.Keys.HeadMouth(Heads.StyleKeys[i]));
            }
            // 按颜色烘焙的头底（9 造型 × 8 色 = 72 张；烘焙侧会用"同款共用"把它们压到更少）
            for (int i = 0; i < Heads.StyleKeys.Length; i++)
            {
                for (int c = 0; c < GameConfig.Palette.AiColors.Length; c++)
                {
                    keys.Add(ArenaArt.Keys.HeadBaseColored(Heads.StyleKeys[i], c));
                }
            }

            keys.Add(ArenaArt.Keys.HeadBase(null));
            keys.Add(ArenaArt.Keys.HeadEyes(null));
            keys.Add(ArenaArt.Keys.HeadMouth(null));

            keys.Add(ArenaArt.Keys.FoodOrb);
            keys.Add(ArenaArt.Keys.FoodCrown);
            for (int i = 0; i < GameConfig.Palette.FoodFaces.Length; i++) keys.Add(ArenaArt.Keys.FoodFace(GameConfig.Palette.FoodFaces[i]));

            keys.Add(ArenaArt.Keys.PowerupPlate);
            keys.Add(ArenaArt.Keys.Powerup(PowerupType.Boost));
            keys.Add(ArenaArt.Keys.Powerup(PowerupType.Magnet));
            keys.Add(ArenaArt.Keys.BackdropGrid);

            // 角色皮肤头像：目录里有几个角色就预载几张（256×256，10 张 ≈ 2.5MB，换来换皮时零卡顿）
            int skinCount = SkinCatalog.Count;
            for (int i = 0; i < skinCount; i++) keys.Add(ArenaArt.Keys.Skin(SkinCatalog.IdAt(i)));
            return keys.ToArray();
        }

        // ------------------------------------------------------------------
        // 加载
        // ------------------------------------------------------------------

        /// <summary>按 key 取素材；缺件返回 false（不抛异常、不打日志）。</summary>
        public bool TryGet(string key, out ArenaArtPart part)
        {
            ArenaArtPart cached;
            if (_cache.TryGetValue(key, out cached))
            {
                part = cached;
                return cached.Valid && cached.Texture != null;
            }

            // 按候选顺序加载：彩色底 → 同款共用 → 白底备用 → 放弃
            Texture2D tex = null;
            string[] candidates = PathCandidates(key);
            for (int i = 0; i < candidates.Length && tex == null; i++)
            {
                _attempts++;
                try
                {
                    tex = _loader(candidates[i]);
                }
                catch (System.Exception)
                {
                    // 素材没到位 / 贴图未导入 / 无引擎环境：一律静默回退，绝不打断游戏
                    tex = null;
                }
            }

            ArenaArtPart made = default(ArenaArtPart);
            if (tex != null)
            {
                made = ArenaArtPart.Make(tex, new Rect(0f, 0f, 1f, 1f), Vector2.zero);
                _loaded++;
            }
            _cache[key] = made;   // 否定结果也缓存：缺件时不会每帧重试
            part = made;
            return made.Valid && made.Texture != null;
        }

        /// <summary>
        /// 启动时预载并注册：全部已知 key 问一遍，**一张都没有就不注册**（保持纯程序化、不建素材层）。
        /// 返回注册进去的来源（没注册时为 null）。
        /// </summary>
        public static BakedArtSource InstallIfAvailable()
        {
            if (ArenaArt.Source != null) return null;

            BakedArtSource source = new BakedArtSource();
            string[] keys = AllKeys();
            int found = 0;
            bool logged = false;
            for (int i = 0; i < keys.Length; i++)
            {
                ArenaArtPart part;
                if (!source.TryGet(keys[i], out part)) continue;
                found++;
                // 一次性把"烘焙贴图到底有没有 mipmap"打进日志（只看第一张，启动时一行）：
                // 皮肤头在屏上只有 ~100px 却采 256px 贴图，若 mipmap 还开着，GPU 会掉到 mip1/mip2 → 直接糊。
                // mipmaps=1 表示只有 mip0（= 已关闭，Baked/*.png.meta enableMipMap: 0），>1 表示仍在掉 mip。
                if (!logged && part.Texture != null)
                {
                    logged = true;
                    Texture2D t = part.Texture;
                    Debug.Log("[Art] " + keys[i] + " " + t.width + "x" + t.height
                        + " mipmaps=" + t.mipmapCount
                        + " filter=" + t.filterMode
                        + "（期望 mipmaps=1 = 只用 mip0）");
                }
            }
            if (found <= 0) return null;

            ArenaArt.Source = source;
            return source;
        }

        private static Texture2D LoadFromResources(string path)
        {
            try
            {
                return Resources.Load<Texture2D>(path);
            }
            catch (System.Exception)
            {
                return null;
            }
        }
    }
}
