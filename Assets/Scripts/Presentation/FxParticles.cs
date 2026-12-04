using UnityEngine;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 粒子池：**两个常驻 ParticleSystem**（碎片 / 火花），逐粒子注入，运行时生成图集贴图，零美术资源。
    /// 玩法职责（性能与手感双约束）：
    ///   · 不吃每帧 new：系统与图集只在 Build 时建一次，之后只 Emit；
    ///   · 数量精确可控：用 <see cref="ParticleSystem.Emit(ParticleSystem.EmitParams, int)"/> 逐颗给
    ///     位置 / 速度 / 颜色 / 起始尺寸 / 起始旋转，所以"吃普通食物 34 颗 / 金果 52 颗 / 削峰 ×0.55"
    ///     这类原型规则能一位不差地落地（不能用 rate over time 近似）；
    ///   · 总量 1600：碎片池 900 + 火花池 700，超限由 ParticleSystem 自己淘汰最老的（与原型"丢最老的"等价）；
    ///   · 形状：运行时生成 192×64 的三格图集（圆 / 方 / 星）+ 一张 32×8 的细长火花；
    ///     图集帧通过 <c>textureSheetAnimation.startFrame</c> 在每次 Emit 批次前切换
    ///     （EmitParams 没有 startFrame 字段 —— 已用真实 Tuanjie 程序集验证过，只能走批次切换）；
    ///   · 时间口径：顿帧期间 <c>main.simulationSpeed = 0.12</c>，粒子与自绘特效同一套缩放（TECH_DESIGN 4.1）。
    /// 随机流：只用 Fx 传进来的**美术随机流**，绝不消费食物 / 道具 / 单局那三条（否则 AI 统计基线会漂）。
    /// </summary>
    public sealed class FxParticles
    {
        private const int DebrisCapacity = 900;
        private const int SparkCapacity = 700;

        private ParticleSystem _debris;
        private ParticleSystem _sparks;
        private GameObject _debrisGo;
        private GameObject _sparksGo;
        private Texture2D _atlas;
        private Texture2D _sparkTex;
        private Material _debrisMat;
        private Material _sparkMat;
        private Transform _parent;
        private DeterministicRng _rng;

        /// <summary>是否已经建好（没建之前所有 Emit 都静默忽略，方便无渲染环境跑断言）。</summary>
        public bool Built { get { return _debris != null; } }

        /// <summary>碎片池 / 火花池的容量（断言用：合计必须 1600）。</summary>
        public int DebrisCapacityValue { get { return DebrisCapacity; } }
        public int SparkCapacityValue { get { return SparkCapacity; } }

        /// <summary>当前活着的粒子数（调试 / 断言用；系统没建时返回 0）。</summary>
        public int DebrisAlive { get { return _debris != null ? _debris.particleCount : 0; } }
        public int SparkAlive { get { return _sparks != null ? _sparks.particleCount : 0; } }

        /// <summary>
        /// 建两个粒子系统 + 两张运行时贴图。
        /// 材质 shader 只用 Sprites/Default（内置、默认在 Always Included Shaders 里，构建不会被剥离）；
        /// 不用 Particles/Standard Unlit（它依赖 Graphics Settings 配置，打包会丢）。
        /// </summary>
        public void Build(Transform parent, DeterministicRng rng)
        {
            if (Built) return;
            _parent = parent;
            _rng = rng;

            _atlas = BuildAtlasTexture();
            _sparkTex = BuildSparkTexture();

            _debrisMat = ArenaCanvas.NewSpriteMaterial(_atlas, "FxDebrisMaterial");
            _sparkMat = ArenaCanvas.NewSpriteMaterial(_sparkTex, "FxSparkMaterial");

            _debris = CreateSystem("FxDebris", _debrisMat, DebrisCapacity, PresConst.Particle.DebrisGravity,
                PresConst.Particle.DebrisDrag, false, out _debrisGo);
            _sparks = CreateSystem("FxSpark", _sparkMat, SparkCapacity, PresConst.Particle.SparkGravity,
                PresConst.Particle.SparkDrag, true, out _sparksGo);

            SetTimeScale(1f);
        }

        /// <summary>
        /// 顿帧时缩放粒子时间（0.12 = 原型 fx.js 的 hitStop 口径）。
        /// 我们不使用 Time.timeScale（那是全局的，会波及 UI），所以用 simulationSpeed 手动跟上物理 dt 的缩放。
        /// </summary>
        public void SetTimeScale(float scale)
        {
            if (scale < 0f) scale = 0f;
            if (_debris != null)
            {
                ParticleSystem.MainModule m = _debris.main;
                m.simulationSpeed = scale;
            }
            if (_sparks != null)
            {
                ParticleSystem.MainModule m = _sparks.main;
                m.simulationSpeed = scale;
            }
        }

        /// <summary>
        /// 整套粒子显示 / 隐藏（只切 ParticleSystemRenderer.enabled，不动模拟）。
        /// 用途见 <see cref="ArenaPresenter.SuspendOtherPresenters"/>：粒子材质也在 3000 队列，
        /// 相机全关时留在场景里就会被别人的相机画出来。
        /// </summary>
        public void SetRenderersEnabled(bool on)
        {
            if (_debrisGo != null)
            {
                ParticleSystemRenderer r = _debrisGo.GetComponent<ParticleSystemRenderer>();
                if (r != null && r.enabled != on) r.enabled = on;
            }
            if (_sparksGo != null)
            {
                ParticleSystemRenderer r = _sparksGo.GetComponent<ParticleSystemRenderer>();
                if (r != null && r.enabled != on) r.enabled = on;
            }
        }

        /// <summary>清空全部粒子（重开一局 / 换场景）。</summary>
        public void Clear()
        {
            if (_debris != null) _debris.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (_sparks != null) _sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (_debris != null) _debris.Play();
            if (_sparks != null) _sparks.Play();
        }

        // ------------------------------------------------------------------
        // Emit 接口（数量由 Fx 算好，这里只负责"发出去"）
        // ------------------------------------------------------------------

        /// <summary>
        /// 彩色碎片：圆 / 方 / 星三形状按 1:1:1 分成三批 Emit（图集帧只能按批次切）。
        /// speedMul / sizeMul / lifeMul 用来表达金果的 ×1.75 与削峰系数。
        /// </summary>
        public void EmitDebris(Vector2 simPos, Color color, int count, float speedMul, float sizeMul, float lifeMul)
        {
            if (_debris == null || count <= 0) return;

            Vector3 pos = SimSpace.ToWorld(simPos);
            float mult = speedMul;
            for (int shape = 0; shape < PresConst.Particle.AtlasTiles; shape++)
            {
                int part = count / PresConst.Particle.AtlasTiles + ((shape < count % PresConst.Particle.AtlasTiles) ? 1 : 0);
                if (part <= 0) continue;

                ParticleSystem.TextureSheetAnimationModule tsa = _debris.textureSheetAnimation;
                tsa.startFrame = new ParticleSystem.MinMaxCurve(shape);

                for (int i = 0; i < part; i++)
                {
                    float a = _rng.NextFloat() * Mathf.PI * 2f;
                    float speed = (PresConst.Particle.DebrisSpeedMin + _rng.NextFloat() * PresConst.Particle.DebrisSpeedSpan) * mult;

                    Vector2 vel = new Vector2(Mathf.Cos(a) * speed, Mathf.Sin(a) * speed - 80f * mult);
                    Color c = _rng.NextFloat() < PresConst.Particle.DebrisWhiteChance ? PresPalette.DebrisWhite : color;

                    ParticleSystem.EmitParams ep = new ParticleSystem.EmitParams();
                    ep.position = pos;
                    ep.velocity = new Vector3(vel.x, -vel.y, 0f);
                    ep.startLifetime = (PresConst.Particle.DebrisLifeMin + _rng.NextFloat() * PresConst.Particle.DebrisLifeSpan) * lifeMul;
                    ep.startSize = (PresConst.Particle.DebrisSizeMin + _rng.NextFloat() * PresConst.Particle.DebrisSizeSpan) * mult * 2f * sizeMul;
                    ep.startColor = c;
                    ep.rotation = _rng.NextFloat() * Mathf.PI * 2f;
                    ep.angularVelocity = (_rng.NextFloat() - 0.5f) * 14f * Mathf.Rad2Deg;
                    ep.randomSeed = _rng.NextUInt();
                    _debris.Emit(ep, 1);
                }
            }
        }

        /// <summary>高速火花：细长、朝速度方向，尺寸固定（fx.js 的 1.8~4.4）。</summary>
        public void EmitSparks(Vector2 simPos, Color color, int count, float speedMul, float sizeMul, float lifeMul)
        {
            if (_sparks == null || count <= 0) return;
            Vector3 pos = SimSpace.ToWorld(simPos);

            for (int i = 0; i < count; i++)
            {
                float a = _rng.NextFloat() * Mathf.PI * 2f;
                float speed = (PresConst.Particle.SparkSpeedMin + _rng.NextFloat() * PresConst.Particle.SparkSpeedSpan) * speedMul;
                float pick = _rng.NextFloat();
                Color c = pick < 0.4f ? PresPalette.SparkWhite : (pick < 0.72f ? PresPalette.SparkGold : color);

                Vector2 vel = new Vector2(Mathf.Cos(a) * speed, Mathf.Sin(a) * speed);
                ParticleSystem.EmitParams ep = new ParticleSystem.EmitParams();
                ep.position = pos;
                ep.velocity = new Vector3(vel.x, -vel.y, 0f);
                ep.startLifetime = (PresConst.Particle.SparkLifeMin + _rng.NextFloat() * PresConst.Particle.SparkLifeSpan) * lifeMul;
                ep.startSize = (PresConst.Particle.SparkSizeMin + _rng.NextFloat() * PresConst.Particle.SparkSizeSpan) * 2f * sizeMul;
                ep.startColor = c;
                ep.rotation = _rng.NextFloat() * Mathf.PI * 2f;
                ep.randomSeed = _rng.NextUInt();
                _sparks.Emit(ep, 1);
            }
        }

        /// <summary>死亡爆开：沿整条蛇身铺（头部 16 颗、其余每节 6 颗，fx.js 535-553 行）。</summary>
        public void EmitDeathBurst(Vector2[] simPoints, Color color)
        {
            if (_debris == null || simPoints == null) return;

            for (int i = 0; i < simPoints.Length; i++)
            {
                int n = i == 0 ? PresConst.Particle.DeathHeadCount : PresConst.Particle.DeathBodyCount;
                Vector3 pos = SimSpace.ToWorld(simPoints[i]);
                ParticleSystem.TextureSheetAnimationModule tsa = _debris.textureSheetAnimation;
                tsa.startFrame = new ParticleSystem.MinMaxCurve(i % PresConst.Particle.AtlasTiles);

                for (int k = 0; k < n; k++)
                {
                    float a = _rng.NextFloat() * Mathf.PI * 2f;
                    float speed = PresConst.Particle.DeathSpeedMin + _rng.NextFloat() * PresConst.Particle.DeathSpeedSpan;
                    Vector2 vel = new Vector2(Mathf.Cos(a) * speed, Mathf.Sin(a) * speed - 120f);
                    Color c = _rng.NextFloat() < PresConst.Particle.DeathWhiteChance ? Color.white : color;

                    ParticleSystem.EmitParams ep = new ParticleSystem.EmitParams();
                    ep.position = pos;
                    ep.velocity = new Vector3(vel.x, -vel.y, 0f);
                    ep.startLifetime = PresConst.Particle.DeathLifeMin + _rng.NextFloat() * PresConst.Particle.DeathLifeSpan;
                    ep.startSize = (PresConst.Particle.DeathSizeMin + _rng.NextFloat() * PresConst.Particle.DeathSizeSpan) * 2f;
                    ep.startColor = c;
                    ep.rotation = _rng.NextFloat() * Mathf.PI * 2f;
                    ep.angularVelocity = (_rng.NextFloat() - 0.5f) * 14f * Mathf.Rad2Deg;
                    ep.randomSeed = _rng.NextUInt();
                    _debris.Emit(ep, 1);
                }
            }
        }

        /// <summary>拾取道具：14 颗星屑朝八个方向均匀铺开（fx.js 493-512 行，角度按下标确定性生成）。</summary>
        public void EmitPickupShards(Vector2 simPos, Color color)
        {
            if (_sparks == null) return;
            Vector3 pos = SimSpace.ToWorld(simPos);
            int n = PresConst.Particle.PickupCount;
            for (int i = 0; i < n; i++)
            {
                float a = (i / (float)n) * Mathf.PI * 2f;
                float speed = PresConst.Particle.PickupSpeed;
                Color c = (i % 3) == 0 ? Color.white : color;

                ParticleSystem.EmitParams ep = new ParticleSystem.EmitParams();
                ep.position = pos;
                ep.velocity = new Vector3(Mathf.Cos(a) * speed, -Mathf.Sin(a) * speed, 0f);
                ep.startLifetime = PresConst.Particle.PickupLife;
                ep.startSize = PresConst.Particle.PickupSize * 2f;
                ep.startColor = c;
                ep.rotation = a;
                ep.angularVelocity = PresConst.Particle.PickupSpin * Mathf.Rad2Deg;
                ep.randomSeed = _rng.NextUInt();
                _sparks.Emit(ep, 1);
            }
        }

        /// <summary>释放。</summary>
        public void Dispose()
        {
            if (_debrisGo != null) Object.DestroyImmediate(_debrisGo);
            if (_sparksGo != null) Object.DestroyImmediate(_sparksGo);
            if (_debrisMat != null) Object.DestroyImmediate(_debrisMat);
            if (_sparkMat != null) Object.DestroyImmediate(_sparkMat);
            if (_atlas != null) Object.DestroyImmediate(_atlas);
            if (_sparkTex != null) Object.DestroyImmediate(_sparkTex);
            _debris = null;
            _sparks = null;
            _debrisGo = null;
            _sparksGo = null;
        }

        // ------------------------------------------------------------------
        // 建系统 / 建贴图
        // ------------------------------------------------------------------

        private static ParticleSystem CreateSystem(string name, Material mat, int maxParticles, float gravity,
            float drag, bool sparks, out GameObject go)
        {
            go = new GameObject(name);
            go.hideFlags = HideFlags.DontSave;

            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startSpeed = 0f;
            main.startSize = 1f;
            main.startLifetime = 1f;
            main.maxParticles = maxParticles;
            // 重力换算：原型 fx.js 的 gravity 是"世界单位/秒²"，Unity 的 gravityModifier 乘的是 Physics.gravity(9.81)
            main.gravityModifier = gravity / PresConst.Particle.UnityGravity;
            main.simulationSpeed = 1f;
            main.useUnscaledTime = false;

            ParticleSystem.EmissionModule em = ps.emission;
            em.enabled = false;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = false;

            // 阻力：Unity 的 LimitVelocityOverLifetime.drag 是"每秒衰减率"（v *= 1/(1+drag·dt) 的瞬时形式），
            // 与原型 exp(-drag·dt) 在 dt→0 时同阶，所以 direct 取原值即可（见 PRESENTATION_NOTES「drag 换算」）。
            ParticleSystem.LimitVelocityOverLifetimeModule lv = ps.limitVelocityOverLifetime;
            lv.enabled = true;
            lv.limit = 0f;
            lv.limitMultiplier = 0f;
            lv.drag = drag;
            lv.dampen = 0f;
            lv.multiplyDragByParticleSize = false;
            lv.multiplyDragByParticleVelocity = false;

            // 生命末期收缩 + 淡出（fx.js 70-76 行：t<0.35 收缩、t<0.625 淡出）
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            AnimationCurve shrink = new AnimationCurve();
            shrink.AddKey(0f, 1f);
            shrink.AddKey(PresConst.Particle.ShrinkStart, 1f);
            shrink.AddKey(1f, 0f);
            size.size = new ParticleSystem.MinMaxCurve(1f, shrink);

            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            Gradient g = new Gradient();
            g.SetKeys(
                new GradientColorKey[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(Color.white, 1f)
                },
                new GradientAlphaKey[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(1f, PresConst.Particle.FadeStart),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = new ParticleSystem.MinMaxGradient(g);

            if (!sparks)
            {
                // 碎片：三格图集（圆 / 方 / 星），帧在每次 Emit 批次前切
                ParticleSystem.TextureSheetAnimationModule tsa = ps.textureSheetAnimation;
                tsa.enabled = true;
                tsa.animation = ParticleSystemAnimationType.WholeSheet;
                tsa.numTilesX = PresConst.Particle.AtlasTiles;
                tsa.numTilesY = 1;
                tsa.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
                tsa.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
                tsa.startFrame = new ParticleSystem.MinMaxCurve(0f);
                tsa.cycleCount = 1;
            }

            ParticleSystemRenderer pr = go.GetComponent<ParticleSystemRenderer>();
            pr.renderMode = ParticleSystemRenderMode.Billboard;
            // 火花顺着速度方向躺下（等价 fx.js 的 ctx.rotate(atan2(vy, vx))）
            pr.alignment = sparks ? ParticleSystemRenderSpace.Velocity : ParticleSystemRenderSpace.View;
            pr.sortMode = ParticleSystemSortMode.None;
            pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            pr.receiveShadows = false;
            pr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            pr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            pr.sharedMaterial = mat;
            pr.material = mat;

            ps.Play();
            return ps;
        }

        /// <summary>三格图集：圆 / 方 / 星（每格 64×64，横向排列）。</summary>
        private static Texture2D BuildAtlasTexture()
        {
            int tile = PresConst.Particle.AtlasTilePixels;
            int w = tile * PresConst.Particle.AtlasTiles;
            Texture2D tex = new Texture2D(w, tile, TextureFormat.RGBA32, false);
            tex.name = "FxDebrisAtlas";
            tex.hideFlags = HideFlags.DontSave;
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            Color32[] px = new Color32[w * tile];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 0);

            float half = tile * 0.5f;
            // 五角星边界（用于第 3 格的点内测试）
            Vector2[] star = new Vector2[10];
            for (int i = 0; i < 10; i++)
            {
                float a = -Mathf.PI * 0.5f + i * Mathf.PI / 5f;
                float rr = (i & 1) == 0 ? half * 0.94f : half * 0.42f;
                star[i] = new Vector2(Mathf.Cos(a) * rr, Mathf.Sin(a) * rr);
            }

            for (int ty = 0; ty < tile; ty++)
            {
                for (int tx = 0; tx < tile; tx++)
                {
                    float x = tx + 0.5f - half;
                    float y = ty + 0.5f - half;

                    // 1) 圆
                    float d = Mathf.Sqrt(x * x + y * y);
                    float aCircle = Mathf.Clamp01((half * 0.92f - d) * 1.4f);
                    px[ty * w + tx] = AlphaByte(aCircle);

                    // 2) 方（圆角 2px）
                    float ax = Mathf.Abs(x);
                    float ay = Mathf.Abs(y);
                    float aSquare = Mathf.Clamp01((half * 0.80f - Mathf.Max(ax, ay)) * 1.4f);
                    px[ty * w + tile + tx] = AlphaByte(aSquare);

                    // 3) 星（3×3 超采样抗锯齿）
                    int hits = 0;
                    for (int sy = -1; sy <= 1; sy++)
                    {
                        for (int sx = -1; sx <= 1; sx++)
                        {
                            if (PointInPolygon(new Vector2(x + sx * 0.3f, y + sy * 0.3f), star)) hits++;
                        }
                    }
                    px[ty * w + tile * 2 + tx] = AlphaByte(hits / 9f);
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>火花贴图：横向细长条（中间亮、两端透明），配合 Velocity 对齐速度方向。</summary>
        private static Texture2D BuildSparkTexture()
        {
            int w = PresConst.Particle.SparkTextureWidth;
            int h = PresConst.Particle.SparkTextureHeight;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.name = "FxSparkStreak";
            tex.hideFlags = HideFlags.DontSave;
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            Color32[] px = new Color32[w * h];
            float halfW = w * 0.5f;
            float halfH = h * 0.5f;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float nx = (x + 0.5f - halfW) / halfW;   // -1..1
                    float ny = (y + 0.5f - halfH) / halfH;
                    float ax = 1f - Mathf.Abs(nx);
                    float ay = 1f - Mathf.Abs(ny);
                    float a = Mathf.Clamp01(ax * 1.6f) * Mathf.Clamp01(ay * 1.4f);
                    a = a * a;
                    px[y * w + x] = AlphaByte(a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static Color32 AlphaByte(float a)
        {
            return new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
        }

        private static bool PointInPolygon(Vector2 p, Vector2[] poly)
        {
            bool inside = false;
            int n = poly.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                if (((poly[i].y > p.y) != (poly[j].y > p.y)) &&
                    (p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x))
                {
                    inside = !inside;
                }
            }
            return inside;
        }
    }
}
