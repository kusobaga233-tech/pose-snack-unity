using UnityEngine;
using PoseSnake.Config;
using PoseSnake.Core;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 特效总控（fx.js 670 行逐条对照）：
    ///   粒子（交给两个常驻 ParticleSystem）、冲击波（自绘恒定线宽环）、尖角爆发（自绘三角形扇）、
    ///   飘字（UGUI 文本池）、屏幕级反馈（震屏 / 闪白 / 推镜 / 顿帧）。
    /// 玩法职责与硬约束：
    ///   · **只有玩家自己的事**才触发屏幕级反馈（AI 互杀只出粒子）—— 由调用方用 e.Own 决定，这里不自作主张；
    ///   · **同类反馈取最大值，不叠加**（连续吃两颗食物不该震成两倍）；
    ///   · **头部可读性削峰**：只削"玩家自己吃普通食物"这条最高频路径（跳星爆、碎片 ×0.55、火花 ×0.50、冲击波 ×0.62）；
    ///   · 随机数走独立的**美术随机流**，绝不消费食物 / 道具 / 单局三条玩法流；
    ///   · 构造不碰任何 UnityEngine 对象（数组 + 定长结构体），所以在没有引擎的环境里也能跑断言。
    /// </summary>
    public sealed class Fx
    {
        /// <summary>一条扩散圆环（fx.js Shockwave 113-147 行）。</summary>
        public struct WaveInfo
        {
            public Vector2 SimPos;
            public float R0;
            public float R1;
            public float Width;
            public float Life;
            public float MaxLife;
            public float Delay;
            public Color Color;
        }

        /// <summary>一次尖角爆发（fx.js BurstStar 152-191 行）。</summary>
        public struct StarInfo
        {
            public Vector2 SimPos;
            public float Radius;
            public float Life;
            public float MaxLife;
            public float Rot;
            public int Spikes;
            public Color Color;
        }

        /// <summary>拾取道具的飘字文案（只建一次，避免每次拾取拼字符串）。</summary>
        public static readonly string LabelBoost = GameConfig.Powerups.Boost.Label + " " + (int)GameConfig.Powerups.Boost.DurationSec + "s";

        /// <summary>磁铁飘字文案。</summary>
        public static readonly string LabelMagnet = GameConfig.Powerups.Magnet.Label + " " + (int)GameConfig.Powerups.Magnet.DurationSec + "s";

        private readonly WaveInfo[] _waves = new WaveInfo[PresConst.Wave.MaxWaves];
        private readonly StarInfo[] _stars = new StarInfo[PresConst.Star.MaxStars];
        private int _waveCount;
        private int _starCount;

        private readonly DeterministicRng _rng;
        private float _shake;
        private float _shakeX;
        private float _shakeY;
        private float _flash;
        private Color _flashColor = PresPalette.FlashWhite;
        private float _zoom = 1f;
        private float _hitStop;

        /// <summary>粒子池（碎片 / 火花）。</summary>
        public readonly FxParticles Particles = new FxParticles();

        /// <summary>世界空间飘字池。</summary>
        public readonly FloatTextPool Texts = new FloatTextPool();

        /// <summary>用固定的美术随机流种子构造（与原型 fx.js 的 fxSeed 同值）。</summary>
        public Fx()
            : this(PresConst.Particle.Seed)
        {
        }

        /// <summary>指定美术随机流种子（同种子可复现，便于回放 / 断言）。</summary>
        public Fx(uint artSeed)
        {
            _rng = new DeterministicRng(artSeed);
        }

        // ------------------------------------------------------------------
        // 状态（只读给 Boot / HUD / 结算页）
        // ------------------------------------------------------------------

        /// <summary>当前震屏幅度（世界单位 = 像素）。</summary>
        public float ShakeAmp { get { return _shake; } }

        /// <summary>本帧震屏偏移（模拟坐标口径，直接喂给 CameraRig.SetScreenFx）。</summary>
        public Vector2 ShakeOffset { get { return new Vector2(_shakeX, _shakeY); } }

        /// <summary>当前闪白强度 0~1。</summary>
        public float Flash { get { return _flash; } }

        /// <summary>当前闪白色（击杀 / 死亡 = 粉红，金果 = 暖黄，其余 = 纯白）。</summary>
        public Color FlashColor { get { return _flashColor; } }

        /// <summary>当前推镜倍率（1 = 正常）。</summary>
        public float Zoom { get { return _zoom; } }

        /// <summary>顿帧剩余秒数（真实时间）。</summary>
        public float HitStop { get { return _hitStop; } }

        /// <summary>顿帧期间的时间缩放：0.12 或 1（TECH_DESIGN 4.1 的 fxTimeScale）。</summary>
        public float TimeScale { get { return _hitStop > 0f ? PresConst.Screen.HitStopTimeScale : 1f; } }

        /// <summary>当前存活的冲击波数量（断言 / 调试）。</summary>
        public int WaveCount { get { return _waveCount; } }

        /// <summary>当前存活的尖角爆发数量（断言 / 调试）。</summary>
        public int StarCount { get { return _starCount; } }

        /// <summary>当前活着的粒子总数（碎片 + 火花）。</summary>
        public int ParticleCount { get { return Particles.DebrisAlive + Particles.SparkAlive; } }

        /// <summary>取一条冲击波（断言 / 调试；越界返回默认值）。</summary>
        public WaveInfo GetWave(int index)
        {
            if (index < 0 || index >= _waveCount) return default(WaveInfo);
            return _waves[index];
        }

        /// <summary>取一次尖角爆发（断言 / 调试）。</summary>
        public StarInfo GetStar(int index)
        {
            if (index < 0 || index >= _starCount) return default(StarInfo);
            return _stars[index];
        }

        // ------------------------------------------------------------------
        // 建造 / 释放（这几步才碰 UnityEngine 对象）
        // ------------------------------------------------------------------

        /// <summary>建粒子池与飘字池。</summary>
        public void Build(Transform parent, Font floatTextFont)
        {
            Particles.Build(parent, _rng);
            Texts.Build(parent, floatTextFont);
        }

        /// <summary>清空全部特效（重开一局）。</summary>
        public void Clear()
        {
            _waveCount = 0;
            _starCount = 0;
            _shake = 0f;
            _shakeX = 0f;
            _shakeY = 0f;
            _flash = 0f;
            _zoom = 1f;
            _hitStop = 0f;
            _flashColor = PresPalette.FlashWhite;
            Particles.Clear();
            Particles.SetTimeScale(1f);
            Texts.Clear();
        }

        /// <summary>释放。</summary>
        public void Dispose()
        {
            Particles.Dispose();
            Texts.Dispose();
        }

        // ------------------------------------------------------------------
        // 规则（纯函数，断言直接打这里）
        // ------------------------------------------------------------------

        /// <summary>是不是"玩家自己吃普通食物"这条要削峰的路径（fx.js 413 行）。</summary>
        public static bool IsCalm(bool own, bool big)
        {
            return own && !big && GameConfig.Fx.HeadClarity.Enabled;
        }

        /// <summary>碎片数量：普通 34 / 金果 52，削峰 ×0.55（fx.js 415 行；JS Math.round = 四舍五入）。</summary>
        public static int DebrisCountFor(bool big, bool calm)
        {
            // 金果 / 击杀 / 死亡完全不削峰：调用方即使误传 calm=true 也不会被削
            float raw = (big ? PresConst.Particle.DebrisCountBig : PresConst.Particle.DebrisCount)
                * (calm && !big ? GameConfig.Fx.HeadClarity.ParticleMul : 1f);
            return (int)(raw + 0.5f);
        }

        /// <summary>火花数量：普通 26 / 金果 40，削峰 ×0.50（fx.js 435 行）。</summary>
        public static int SparkCountFor(bool big, bool calm)
        {
            float raw = (big ? PresConst.Particle.SparkCountBig : PresConst.Particle.SparkCount)
                * (calm && !big ? GameConfig.Fx.HeadClarity.SparkMul : 1f);
            return (int)(raw + 0.5f);
        }

        /// <summary>冲击波半径倍率：削峰 0.62（fx.js 455 行）。</summary>
        public static float WaveMulFor(bool calm)
        {
            return calm ? GameConfig.Fx.HeadClarity.WaveMul : 1f;
        }

        /// <summary>削峰时整层跳过尖角爆发（fx.js 468 行）。</summary>
        public static bool SkipStarFor(bool calm)
        {
            return calm && GameConfig.Fx.HeadClarity.SkipStar;
        }

        /// <summary>四档冲击参数（直接读 GameConfig.Fx.Impact，不另抄一份）。</summary>
        public static GameConfig.Fx.ImpactProfile ProfileOf(FxLevel level)
        {
            switch (level)
            {
                case FxLevel.BigFood: return GameConfig.Fx.Impact.BigFood;
                case FxLevel.Kill: return GameConfig.Fx.Impact.Kill;
                case FxLevel.Death: return GameConfig.Fx.Impact.Death;
                default: return GameConfig.Fx.Impact.Food;
            }
        }

        /// <summary>该档位的闪白色（fx.js 393-395 行）。</summary>
        public static Color FlashColorOf(FxLevel level)
        {
            if (level == FxLevel.Kill || level == FxLevel.Death) return PresPalette.FlashPink;
            if (level == FxLevel.BigFood) return PresPalette.FlashWarm;
            return PresPalette.FlashWhite;
        }

        /// <summary>
        /// 触发一档屏幕反馈：**取最大值，不叠加**（fx.js 383-396 行）。
        /// 闪白色只在"这一档的强度不小于当前值"时才换 —— 原型的无条件覆盖会让击杀的粉红
        /// 被紧接着的一颗食物刷成纯白（GDD 6.4 要求击杀 / 死亡用粉红），这里按 GDD 修正。
        /// </summary>
        public void Impact(FxLevel level)
        {
            GameConfig.Fx.ImpactProfile p = ProfileOf(level);
            float prevFlash = _flash;
            _shake = Mathf.Max(_shake, p.Shake);
            _flash = Mathf.Max(_flash, p.Flash);
            _hitStop = Mathf.Max(_hitStop, p.HitStop);
            _zoom = Mathf.Max(_zoom, 1f + p.Zoom);
            if (p.Flash >= prevFlash) _flashColor = FlashColorOf(level);
        }

        // ------------------------------------------------------------------
        // 事件 → 特效
        // ------------------------------------------------------------------

        /// <summary>
        /// 吃到食物（fx.js explode 403-485 行）。
        /// own = 玩家自己吃的（才触发震屏 / 闪白）；big = 金果（尺寸 ×1.75、尖角 16）。
        /// </summary>
        public void Explode(Vector2 simPos, Color color, float radius, bool big, bool own)
        {
            bool calm = IsCalm(own, big);
            float mult = big ? 1.75f : 1f;

            int debris = DebrisCountFor(big, calm);
            int sparks = SparkCountFor(big, calm);
            Particles.EmitDebris(simPos, color, debris, mult, mult, 1f);
            Particles.EmitSparks(simPos, color, sparks, 1f, 1f, 1f);

            float waveMul = WaveMulFor(calm);
            float r = radius <= 0f ? GameConfig.Food.Radius : radius;

            WaveInfo fast = default(WaveInfo);
            fast.SimPos = simPos;
            fast.R0 = r * PresConst.Wave.FastR0;
            fast.R1 = r * PresConst.Wave.FastR1 * mult * waveMul;
            fast.Width = PresConst.Wave.FastWidth * mult;
            fast.Life = PresConst.Wave.FastLife;
            fast.MaxLife = PresConst.Wave.FastLife;
            fast.Color = PresPalette.WaveWhite;
            AddWave(fast);

            WaveInfo slow = default(WaveInfo);
            slow.SimPos = simPos;
            slow.R0 = r * PresConst.Wave.SlowR0;
            slow.R1 = r * PresConst.Wave.SlowR1 * mult * waveMul;
            slow.Width = PresConst.Wave.SlowWidth * mult;
            slow.Life = PresConst.Wave.SlowLife;
            slow.MaxLife = PresConst.Wave.SlowLife;
            slow.Delay = PresConst.Wave.SlowDelay;
            slow.Color = color;
            AddWave(slow);

            if (!SkipStarFor(calm))
            {
                StarInfo st = default(StarInfo);
                st.SimPos = simPos;
                st.Radius = r * PresConst.Star.RadiusMul * mult;
                st.Life = PresConst.Star.LifeFood;
                st.MaxLife = PresConst.Star.LifeFood;
                st.Rot = _rng.NextFloat() * Mathf.PI;
                st.Spikes = big ? PresConst.Star.SpikesBig : PresConst.Star.SpikesFood;
                st.Color = PresPalette.StarWarm;
                AddStar(st);
            }

            if (own) Impact(big ? FxLevel.BigFood : FxLevel.Food);
        }

        /// <summary>
        /// 蛇死亡爆开（fx.js explodeDeath 532-573 行）：沿整条蛇身炸开 + 520 半径冲击波 + 18 尖角星。
        /// own = 死的是玩家（走 Death 档）；击杀档由世界层的 Kill 事件另外触达（避免同一件事响两次）。
        /// </summary>
        public void ExplodeDeath(Vector2[] simPoints, Vector2 headSim, Color color, bool own)
        {
            if (simPoints != null && simPoints.Length > 0) Particles.EmitDeathBurst(simPoints, color);

            Vector2 head = simPoints != null && simPoints.Length > 0 ? simPoints[0] : headSim;

            WaveInfo w = default(WaveInfo);
            w.SimPos = head;
            w.R0 = 20f;
            w.R1 = 520f;
            w.Width = 12f;
            w.Life = 0.8f;
            w.MaxLife = 0.8f;
            w.Color = PresPalette.DeathWave;
            AddWave(w);

            StarInfo st = default(StarInfo);
            st.SimPos = head;
            st.Radius = PresConst.Star.DeathRadius;
            st.Life = PresConst.Star.LifeDeath;
            st.MaxLife = PresConst.Star.LifeDeath;
            st.Rot = _rng.NextFloat() * Mathf.PI;
            st.Spikes = PresConst.Star.SpikesDeath;
            st.Color = PresPalette.DeathStar;
            AddStar(st);

            if (own) Impact(FxLevel.Death);
        }

        /// <summary>
        /// 拾取道具（fx.js pickup 493-520 行）：14 颗星屑 + 双层扩散环，**不震屏不闪白**；
        /// 只有玩家拾取才飘字。
        /// </summary>
        public void Pickup(Vector2 simPos, Color color, bool own, string label)
        {
            Particles.EmitPickupShards(simPos, color);

            WaveInfo a = default(WaveInfo);
            a.SimPos = simPos;
            a.R0 = 12f;
            a.R1 = 110f;
            a.Width = 6f;
            a.Life = 0.36f;
            a.MaxLife = 0.36f;
            a.Color = PresPalette.WaveWhite;
            AddWave(a);

            WaveInfo b = default(WaveInfo);
            b.SimPos = simPos;
            b.R0 = 8f;
            b.R1 = 170f;
            b.Width = 4f;
            b.Life = 0.6f;
            b.MaxLife = 0.6f;
            b.Delay = 0.06f;
            b.Color = color;
            AddWave(b);

            if (own && !string.IsNullOrEmpty(label))
            {
                Texts.Add(new Vector2(simPos.x, simPos.y - PresConst.FloatText.PickupOffsetY), label, color,
                    PresConst.FloatText.SizeNormal, PresConst.FloatText.LifePickup);
            }
        }

        /// <summary>世界内飘字（世界层 Text / Color 直接透传）。</summary>
        public void FloatText(Vector2 simPos, string text, Color color, int size, float life)
        {
            if (string.IsNullOrEmpty(text)) return;
            Texts.Add(simPos, text, color, size <= 0 ? PresConst.FloatText.SizeNormal : size,
                life <= 0f ? PresConst.FloatText.Life : life);
        }

        // ------------------------------------------------------------------
        // 每帧
        // ------------------------------------------------------------------

        /// <summary>推进特效：粒子 / 冲击波 / 尖角 / 飘字用 dt，震屏闪白推镜顿帧用 realDt（fx.js 585-638 行）。</summary>
        public void Update(float dt, float realDt)
        {
            // 顿帧：粒子系统跟着同一套缩放走（不允许粒子在顿帧时继续飞）
            Particles.SetTimeScale(TimeScale);
            Texts.Tick(dt);

            for (int i = _waveCount - 1; i >= 0; i--)
            {
                WaveInfo w = _waves[i];
                if (w.Delay > 0f)
                {
                    w.Delay -= dt;
                    _waves[i] = w;
                    continue;
                }
                w.Life -= dt;
                if (w.Life <= 0f)
                {
                    _waveCount--;
                    _waves[i] = _waves[_waveCount];
                }
                else
                {
                    _waves[i] = w;
                }
            }

            for (int i = _starCount - 1; i >= 0; i--)
            {
                StarInfo s = _stars[i];
                s.Life -= dt;
                s.Rot += PresConst.Star.SpinSpeed * dt;
                if (s.Life <= 0f)
                {
                    _starCount--;
                    _stars[i] = _stars[_starCount];
                }
                else
                {
                    _stars[i] = s;
                }
            }

            // 震屏：用真实时间衰减（否则顿帧会把震感拖长），大震衰减更慢
            float decayK = _shake > PresConst.Screen.ShakeBigThreshold
                ? PresConst.Screen.ShakeDecayBig
                : PresConst.Screen.ShakeDecaySmall;
            _shake *= Mathf.Exp(-decayK * realDt);
            if (_shake < PresConst.Screen.ShakeEpsilon) _shake = 0f;
            float a = _rng.NextFloat() * Mathf.PI * 2f;
            _shakeX = Mathf.Cos(a) * _shake * PresConst.Screen.ShakeWorldScale;
            _shakeY = Mathf.Sin(a) * _shake * PresConst.Screen.ShakeWorldScale;

            _flash *= Mathf.Exp(-PresConst.Screen.FlashDecay * realDt);
            if (_flash < PresConst.Screen.FlashEpsilon) _flash = 0f;

            _zoom = 1f + (_zoom - 1f) * Mathf.Exp(-PresConst.Screen.ZoomDecay * realDt);
            if (Mathf.Abs(_zoom - 1f) < PresConst.Screen.ZoomEpsilon) _zoom = 1f;

            if (_hitStop > 0f)
            {
                _hitStop -= realDt;
                if (_hitStop < 0f) _hitStop = 0f;
            }
        }

        /// <summary>画自绘特效：冲击波环（恒定线宽）+ 尖角爆发（三角形扇）。粒子由 ParticleSystem 自己画。</summary>
        public void Draw(MeshPainter p)
        {
            if (p == null) return;

            for (int i = 0; i < _waveCount; i++)
            {
                WaveInfo w = _waves[i];
                if (w.Delay > 0f) continue;
                float t = 1f - Mathf.Clamp01(w.Life / Mathf.Max(0.0001f, w.MaxLife));
                float r = Mathf.Lerp(w.R0, w.R1, MathUtil.EaseOutCubic(t));
                float alpha = Mathf.Pow(1f - t, PresConst.Wave.AlphaPow);
                float width = w.Width * (1f - t * PresConst.Wave.WidthShrink);
                if (r <= 0.5f || width <= 0.05f || alpha <= 0.004f) continue;
                p.Ring(SimSpace.ToWorld(w.SimPos), r, width, PresConst.Wave.Segments, PresColor.WithAlpha(w.Color, alpha));
            }

            for (int i = 0; i < _starCount; i++)
            {
                StarInfo s = _stars[i];
                float t = 1f - Mathf.Clamp01(s.Life / Mathf.Max(0.0001f, s.MaxLife));
                float outer = s.Radius * (PresConst.Star.GrowBase + MathUtil.EaseOutCubic(t) * PresConst.Star.GrowSpan);
                float inner = outer * PresConst.Star.InnerRatio;
                float alpha = Mathf.Pow(1f - t, PresConst.Star.AlphaPow);
                if (outer <= 0.5f || alpha <= 0.004f) continue;
                p.StarGrad(SimSpace.ToWorld(s.SimPos), outer, inner, s.Spikes, s.Rot,
                    PresColor.WithAlpha(s.Color, alpha * 0.85f), PresColor.WithAlpha(s.Color, alpha));
            }
        }

        /// <summary>全屏闪白（屏幕空间：用一块盖住视口的四边形近似，取粉色 / 暖黄 / 纯白）。</summary>
        public void DrawFlash(MeshPainter p, Rect view)
        {
            if (p == null || _flash <= 0f) return;
            p.Rect(view.xMin, view.yMin, view.xMax, view.yMax, PresColor.WithAlpha(_flashColor, Mathf.Clamp01(_flash)));
        }

        // ------------------------------------------------------------------
        // 内部
        // ------------------------------------------------------------------

        private void AddWave(WaveInfo w)
        {
            if (_waveCount >= _waves.Length)
            {
                // 满了丢最老的（下标 0 是最早加入的）
                for (int i = 1; i < _waves.Length; i++) _waves[i - 1] = _waves[i];
                _waveCount = _waves.Length - 1;
            }
            _waves[_waveCount++] = w;
        }

        private void AddStar(StarInfo s)
        {
            if (_starCount >= _stars.Length)
            {
                for (int i = 1; i < _stars.Length; i++) _stars[i - 1] = _stars[i];
                _starCount = _stars.Length - 1;
            }
            _stars[_starCount++] = s;
        }
    }
}
