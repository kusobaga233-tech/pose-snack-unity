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
    /// 命名映射见 <see cref="PathFor"/>（与 docs/art-bible/PRESENTATION_NOTES.md §6 的表格一一对应）。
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

        /// <summary>Return the packaged path for a live art key, or null.</summary>
        public static string PathFor(string key)
        {
            string[] list = PathCandidates(key);
            return list.Length > 0 ? list[0] : null;
        }

        /// <summary>Only current arena artwork is loadable. Retired skin and layered head keys have no mapping.</summary>
        public static string[] PathCandidates(string key)
        {
            if (string.IsNullOrEmpty(key)) return EmptyPaths;

            if (key == WebSixHeads.Reference) return One(Root + "web_six_reference");
            if (key == ArenaArt.Keys.FoodOrb) return One(Root + "food_orb");
            if (key == ArenaArt.Keys.FoodCrown) return One(Root + "food_crown");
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

        /// <summary>Warm the six-head sheet and shared arena art. Motion textures are loaded on first animated draw.</summary>
        public static string[] AllKeys()
        {
            List<string> keys = new List<string>(12);
            keys.Add(ArenaArt.Keys.FoodOrb);
            keys.Add(ArenaArt.Keys.FoodCrown);
            for (int i = 0; i < GameConfig.Palette.FoodFaces.Length; i++) keys.Add(ArenaArt.Keys.FoodFace(GameConfig.Palette.FoodFaces[i]));

            keys.Add(WebSixHeads.Reference);
            keys.Add(ArenaArt.Keys.PowerupAtlas);
            keys.Add(ArenaArt.Keys.BackdropGrid);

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
                // 皮肤头在屏上只有 ~91px（1080p：3.777 × 24.64 世界单位 × 0.978 px/单位）却采 256px 贴图
                // ⇒ 缩小采样 2.81×，**必须**有 mipmap 才能让 GPU 用 mip1/mip2 平均掉被跳过的纹素；
                // 关掉 mipmap 时每个目标像素只读 4 个纹素，α 轮廓会按纹素网格抖动 = 边缘锯齿（已实测 27.9% 硬跳变 → 0）。
                // mipmaps=1 表示只有 mip0（= 已关闭）；>1 表示 mip 链在（skin_*.png.meta enableMipMap: 1）。
                if (!logged && part.Texture != null)
                {
                    logged = true;
                    Texture2D t = part.Texture;
                    Debug.Log("[Art] " + keys[i] + " " + t.width + "x" + t.height
                        + " mipmaps=" + t.mipmapCount
                        + " filter=" + t.filterMode
                        + "（期望 mipmaps>1：256px 贴图缩到 ~91px 必须走 mip）");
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
