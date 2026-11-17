using System;
using UnityEngine;

namespace PoseSnake.Audio
{
    /// <summary>
    /// 音效波形合成器：**全部用代码生成 AudioClip，工程里没有任何 wav/ogg 资源**。
    /// 玩法职责：
    ///   · 参数逐条对着原版 WebAudio 合成器抄（pose-snake/js/fx.js 的 <c>class Sfx</c>，第 242~342 行）：
    ///     三角波上滑 + 噪声爆破的「啵」声、双音上滑的道具声、锯齿下坠的死亡声 ——
    ///     频率 / 时长 / 指数包络 / 音量都取原值，没有重新调参；
    ///   · 波形：三角波按相位直接算（谐波按 1/n² 衰减，这几个频点上不用修正也听不出混叠）；
    ///     锯齿波（只有死亡用，最高 240 Hz）用 polyBLEP 修正，避免低频锯齿在 48 kHz 下的硬混叠；
    ///   · 噪声：固定种子的 xorshift（**不吃玩法随机流**，每次运行波形完全一致），
    ///     再过一颗 RBJ 带通 biquad（中心频率 / Q 取原版的 2200Hz·0.8 与 1400Hz·0.8）；
    ///   · 采样率跟随 <c>AudioSettings.outputSampleRate</c>（44.1k / 48k），避免 Unity 再重采样一次；
    ///   · 只在初始化时算一次（<see cref="Sfx"/> 预热 / 首次播放），之后走缓存，不参与每帧热路径。
    /// 不做：不读资源文件、不写盘、不改任何玩法数值。
    /// </summary>
    public static class SfxSynth
    {
        /// <summary>拿不到输出采样率时的兜底（WebAudio 的默认值）。</summary>
        public const int FallbackSampleRate = 44100;

        /// <summary>指数包络的起点：WebAudio 的 exponentialRamp 不能到 0，原版统一用 0.0001。</summary>
        private const float MinEnv = 0.0001f;

        private static int _sampleRate;

        /// <summary>实际合成用的采样率（第一次读到时缓存；AudioSettings 读不到就用 44100）。</summary>
        public static int SampleRate()
        {
            if (_sampleRate > 0) return _sampleRate;
            int rate = 0;
            try
            {
                rate = AudioSettings.outputSampleRate;
            }
            catch (Exception)
            {
                rate = 0;
            }
            if (rate < 8000) rate = FallbackSampleRate;
            _sampleRate = rate;
            return _sampleRate;
        }

        /// <summary>
        /// 按 id 合成一个 clip（初始化时每个 id 只调一次）。
        /// 合成失败 / id 越界返回 null —— 播放器会静默跳过，不会把异常带进热路径。
        /// </summary>
        public static AudioClip Create(SfxId id)
        {
            switch (id)
            {
                case SfxId.Eat: return ToClip("sfx_eat", BuildEat(false));
                case SfxId.EatBig: return ToClip("sfx_eat_big", BuildEat(true));
                case SfxId.Death: return ToClip("sfx_death", BuildDeath());
                case SfxId.Pickup: return ToClip("sfx_pickup", BuildPickup());
                case SfxId.UiClick: return ToClip("sfx_ui_click", BuildUiClick());
                case SfxId.UiMove: return ToClip("sfx_ui_move", BuildUiMove());
                case SfxId.Countdown: return ToClip("sfx_countdown", BuildCountdown());
                default: return null;
            }
        }

        // ------------------------------------------------------------------
        // 逐个音效（数值出处：fx.js 的对应方法）
        // ------------------------------------------------------------------

        /// <summary>
        /// 吃食物的「啵」：三角波从 base 指数上滑到 base×2.6（0.10s），
        /// 音量 0.0001 → peak（0.012s）→ 0.0001（0.22s），叠一段 0.16s 的带通噪声爆破，整段 0.24s。
        /// 金果（big）按原版用**更低**的基频 300（不是更高）+ 更响：峰值 0.34、噪声 0.30、带通 1400Hz。
        /// 任务描述里写的是「金果音高更高」，与 fx.js 的 <c>base = big ? 300 : 440</c> 相反；
        /// 本工程的口径是「以代码为准」（docs/HANDOFF.md §4 第 7 条），所以这里照原版来，听感上金果是更闷更响的一记。
        /// </summary>
        private static float[] BuildEat(bool big)
        {
            int rate = SampleRate();
            float[] data = new float[SampleCount(0.24f, rate)];
            float baseHz = big ? 300f : 440f;
            float peak = big ? 0.34f : 0.22f;

            float phase = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float t = (float)i / rate;
                float hz = ExpRamp(baseHz, baseHz * 2.6f, 0f, 0.10f, t);
                phase += hz / rate;
                if (phase >= 1f) phase -= 1f;
                data[i] = Triangle(phase) * ExpEnv(peak, 0.012f, 0.22f, t);
            }

            AddNoiseBurst(data, rate, big ? 0.30f : 0.18f, big ? 1400f : 2200f, 0.8f, 0.16f);
            return data;
        }

        /// <summary>
        /// 死亡：锯齿波 240 → 48 Hz 指数下坠（0.75s），音量 0.0001 → 0.25（0.02s）→ 0.0001（0.85s），整段 0.90s。
        /// 这是原版里最"沉"的一记，也是唯一用锯齿波的地方。
        /// </summary>
        private static float[] BuildDeath()
        {
            int rate = SampleRate();
            float[] data = new float[SampleCount(0.90f, rate)];

            float phase = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float t = (float)i / rate;
                float hz = ExpRamp(240f, 48f, 0f, 0.75f, t);
                float dt = hz / rate;
                phase += dt;
                if (phase >= 1f) phase -= 1f;
                data[i] = SawPoly(phase, dt) * ExpEnv(0.25f, 0.02f, 0.85f, t);
            }
            return data;
        }

        /// <summary>
        /// 拾取道具：两个三角波上滑短音。第 i 个基频 520 + i×260（= 520 / 780），
        /// 起点 t0 + i×0.085s，各自在 0.11s 内上滑到基频×1.7，
        /// 音量 0.0001 → 0.22（0.015s）→ 0.0001（0.20s）。整段 0.305s。
        /// 与原版一致：**这里不填噪声 buffer**（不需要"爆开"的质感，省一次噪声生成）。
        /// </summary>
        private static float[] BuildPickup()
        {
            int rate = SampleRate();
            const float gapSec = 0.085f;
            const float blipSec = 0.22f;
            float[] data = new float[SampleCount(gapSec + blipSec, rate)];
            int blipCount = SampleCount(blipSec, rate);

            for (int b = 0; b < 2; b++)
            {
                float baseHz = 520f + b * 260f;
                int start = (int)(gapSec * b * rate + 0.5f);
                float phase = 0f;
                for (int i = 0; i < blipCount; i++)
                {
                    int index = start + i;
                    if (index >= data.Length) break;
                    float t = (float)i / rate;
                    float hz = ExpRamp(baseHz, baseHz * 1.7f, 0f, 0.11f, t);
                    phase += hz / rate;
                    if (phase >= 1f) phase -= 1f;
                    data[index] += Triangle(phase) * ExpEnv(0.22f, 0.015f, 0.20f, t);
                }
            }
            return data;
        }

        /// <summary>遥控器确认 / 鼠标点击：三角波 660 → 990 Hz（0.02s），0.11 峰值、0.06s 收尾、整段 0.07s（很轻）。</summary>
        private static float[] BuildUiClick()
        {
            int rate = SampleRate();
            float[] data = new float[SampleCount(0.07f, rate)];
            float phase = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float t = (float)i / rate;
                float hz = ExpRamp(660f, 990f, 0f, 0.02f, t);
                phase += hz / rate;
                if (phase >= 1f) phase -= 1f;
                data[i] = Triangle(phase) * ExpEnv(0.11f, 0.004f, 0.06f, t);
            }
            return data;
        }

        /// <summary>遥控器移动焦点：三角波 500 → 560 Hz（0.012s），0.055 峰值、0.04s 收尾、整段 0.045s（比确认更轻）。</summary>
        private static float[] BuildUiMove()
        {
            int rate = SampleRate();
            float[] data = new float[SampleCount(0.045f, rate)];
            float phase = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float t = (float)i / rate;
                float hz = ExpRamp(500f, 560f, 0f, 0.012f, t);
                phase += hz / rate;
                if (phase >= 1f) phase -= 1f;
                data[i] = Triangle(phase) * ExpEnv(0.055f, 0.003f, 0.04f, t);
            }
            return data;
        }

        /// <summary>最后 10 秒的秒针：三角波 880 Hz 定音，0.16 峰值、0.12s 收尾、整段 0.14s（短促的一声"嘀"）。</summary>
        private static float[] BuildCountdown()
        {
            int rate = SampleRate();
            float[] data = new float[SampleCount(0.14f, rate)];
            const float hz = 880f;
            float phase = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float t = (float)i / rate;
                phase += hz / rate;
                if (phase >= 1f) phase -= 1f;
                data[i] = Triangle(phase) * ExpEnv(0.16f, 0.004f, 0.12f, t);
            }
            return data;
        }

        // ------------------------------------------------------------------
        // 波形 / 包络 / 噪声
        // ------------------------------------------------------------------

        /// <summary>指数上滑段（WebAudio 的 exponentialRampToValueAtTime）：t0→t1 内 from→to，两端之外保持不变。</summary>
        private static float ExpRamp(float from, float to, float t0, float t1, float t)
        {
            if (t <= t0) return from;
            if (t >= t1) return to;
            float k = (t - t0) / (t1 - t0);
            return (float)(from * Math.Pow(to / from, k));
        }

        /// <summary>
        /// 音效共用的音量包络：0.0001 →peak（attackSec 内）→0.0001（decayEndSec 内）→ 0。
        /// 终点写死 0（而不是 0.0001）是为了让 clip 末尾是绝对静音，循环 / 拼接到别的声音上不会有直流台阶。
        /// </summary>
        private static float ExpEnv(float peak, float attackSec, float decayEndSec, float t)
        {
            if (t <= 0f) return MinEnv;
            if (t < attackSec) return ExpRamp(MinEnv, peak, 0f, attackSec, t);
            if (t < decayEndSec) return ExpRamp(peak, MinEnv, attackSec, decayEndSec, t);
            return 0f;
        }

        /// <summary>
        /// 三角波：相位 0 处输出 0 并向上走（起振不炸），相位 0.25 处 +1、0.5 处回到 0、0.75 处 −1。
        /// 谐波按 1/n² 衰减，这几个频点上不做带限也听不出差别。
        /// </summary>
        internal static float Triangle(float phase)
        {
            float p = phase + 0.25f;
            if (p >= 1f) p -= 1f;
            return 1f - 4f * Math.Abs(p - 0.5f);
        }

        /// <summary>polyBLEP 修正的锯齿波（只给死亡的低频下坠用）：2·phase−1 再减掉一个单采样宽的 BLEP。</summary>
        private static float SawPoly(float phase, float dt)
        {
            float value = 2f * phase - 1f;
            if (dt <= 0f) return value;
            float t = phase;
            if (t < dt)
            {
                t = t / dt;
                value -= t + t - t * t - 1f;
            }
            else if (t > 1f - dt)
            {
                t = (t - 1f) / dt;
                value -= t * t + t + t + 1f;
            }
            return value;
        }

        /// <summary>
        /// 往缓冲区里叠一段带通噪声爆破（原版 <c>eat</c> 的做法）：
        /// 白噪声先乘 <c>pow(1 - i/N, 2.4)</c> 的衰减包络，再过一颗 RBJ 带通 biquad（Q = 0.8，0 dB 峰值），最后乘总电平。
        /// 噪声种子固定，所以每次运行的波形完全一致（可复现、不抢玩法随机流）。
        /// </summary>
        private static void AddNoiseBurst(float[] data, int rate, float level, float centerHz, float q, float seconds)
        {
            int count = SampleCount(seconds, rate);
            if (count > data.Length) count = data.Length;

            double w0 = 2.0 * Math.PI * centerHz / rate;
            double cosw = Math.Cos(w0);
            double alpha = Math.Sin(w0) / (2.0 * q);
            double a0 = 1.0 + alpha;
            double b0 = alpha / a0;
            double b2 = -alpha / a0;
            double a1 = (-2.0 * cosw) / a0;
            double a2 = (1.0 - alpha) / a0;

            double x1 = 0.0;
            double x2 = 0.0;
            double y1 = 0.0;
            double y2 = 0.0;
            uint seed = 0x9E3779B9u;
            for (int i = 0; i < count; i++)
            {
                double env = Math.Pow(1.0 - (double)i / count, 2.4);
                double x = NextNoise(ref seed) * env;
                double y = b0 * x + b2 * x2 - a1 * y1 - a2 * y2;   // b1 = 0（带通）
                x2 = x1;
                x1 = x;
                y2 = y1;
                y1 = y;
                data[i] += (float)(y * level);
            }
        }

        /// <summary>xorshift32 → [−1, 1)。固定种子，确定性噪声。</summary>
        private static float NextNoise(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0xFFFFFFu) / 8388608f - 1f;
        }

        // ------------------------------------------------------------------
        // 收尾
        // ------------------------------------------------------------------

        /// <summary>秒 → 采样数（至少 1 个）。</summary>
        private static int SampleCount(float seconds, int rate)
        {
            int n = (int)(seconds * rate + 0.5f);
            return n < 1 ? 1 : n;
        }

        /// <summary>float[] → AudioClip（单声道 / 非流式），顺便把超过 ±1 的采样掐掉，避免硬削波的爆音。</summary>
        internal static AudioClip ToClip(string name, float[] data)
        {
            if (data == null || data.Length == 0) return null;
            for (int i = 0; i < data.Length; i++)
            {
                float v = data[i];
                if (v > 1f) data[i] = 1f;
                else if (v < -1f) data[i] = -1f;
            }

            int rate = SampleRate();
            AudioClip clip = AudioClip.Create(name, data.Length, 1, rate, false);
            if (clip == null) return null;
            clip.SetData(data, 0);
            return clip;
        }
    }
}
