using System;
using UnityEngine;

namespace PoseSnake.Audio
{
    /// <summary>
    /// BGM：一段 8 秒、四和弦（Am–F–C–G）循环的合成垫底音，**纯代码生成，不读任何音频资源**。
    /// 玩法职责：
    ///   · 只在 <see cref="Sfx.PlayBgm"/> 第一次被调用时才生成（默认没人调用 = 完全不占启动时间；
    ///     这也满足「不要因为 BGM 增加启动延迟」的约束）；
    ///   · 每和弦 2 秒（120 BPM）：三个三角波声部（和弦音）+ 一个正弦低音（根音低八度），
    ///     包络 起音 0.25s / 保持到 1.2s / 收尾到 2.0s —— 每个和弦在自己的 2 秒内归零，
    ///     所以 8 秒整循环点上能量为 0，接回开头不会「咔」一下；
    ///   · 峰值约 0.11（远低于音效），只做背景；静音开关由 <see cref="Sfx"/> 统一处理（一起静）。
    /// 不做：不做节拍 / 旋律变化、不做多轨、不写盘。
    /// </summary>
    public static class SfxMusic
    {
        /// <summary>循环长度（秒）＝ 4 个和弦 × 2 秒。</summary>
        public const float LoopSec = 8f;

        /// <summary>单个和弦的时长（秒）。</summary>
        public const float ChordSec = 2f;

        /// <summary>起音时长（秒）：垫底音要"淡进来"，太陡会像音效。</summary>
        private const float AttackSec = 0.25f;

        /// <summary>保持到第几秒开始收尾。</summary>
        private const float SustainEndSec = 1.2f;

        /// <summary>和弦音（三角波）的单声部峰值。</summary>
        private const float TonePeak = 0.022f;

        /// <summary>低音（正弦）峰值。</summary>
        private const float BassPeak = 0.050f;

        /// <summary>
        /// 四个和弦，单位是「相对 A4 的半音数」：f = 440 × 2^(n/12)。
        /// Am / F / C / G 是流行歌最稳的一条循环，垫在贪吃蛇这种长时间对局里不抢戏。
        /// </summary>
        private static readonly int[][] Chords = new int[][]
        {
            new int[] { -12, -9, -5 },   // Am：A3 C4 E4
            new int[] { -16, -12, -9 },  // F ：F3 A3 C4
            new int[] { -9, -5, -2 },    // C ：C4 E4 G4
            new int[] { -14, -10, -6 }   // G ：G3 B3 D4
        };

        /// <summary>每个和弦的根音低八度（正弦低音）：A2 / F2 / C3 / G2。</summary>
        private static readonly int[] Bass = new int[] { -24, -28, -21, -26 };

        /// <summary>生成整段循环（初始化时一次；失败返回 null）。</summary>
        public static AudioClip Build()
        {
            int rate = SfxSynth.SampleRate();
            int chordCount = (int)(ChordSec * rate + 0.5f);
            int total = (int)(LoopSec * rate + 0.5f);
            float[] data = new float[total];

            for (int c = 0; c < Chords.Length; c++)
            {
                int start = c * chordCount;
                int[] tones = Chords[c];
                for (int v = 0; v < tones.Length; v++)
                {
                    AddTone(data, rate, start, chordCount, NoteHz(tones[v]), TonePeak);
                }
                AddBass(data, rate, start, chordCount, NoteHz(Bass[c]), BassPeak);
            }

            return SfxSynth.ToClip("bgm_pad_am_f_c_g", data);
        }

        /// <summary>一个三角波和弦音：相位连续、每个和弦自己起落。</summary>
        private static void AddTone(float[] data, int rate, int start, int count, float hz, float peak)
        {
            float dt = hz / rate;
            float phase = 0f;
            for (int i = 0; i < count; i++)
            {
                int index = start + i;
                if (index >= data.Length) break;
                phase += dt;
                if (phase >= 1f) phase -= 1f;
                data[index] += SfxSynth.Triangle(phase) * peak * PadEnv(i, rate);
            }
        }

        /// <summary>一个正弦低音：比三角波更"垫"，只在根音上给厚度。</summary>
        private static void AddBass(float[] data, int rate, int start, int count, float hz, float peak)
        {
            float dt = hz / rate;
            float phase = 0f;
            for (int i = 0; i < count; i++)
            {
                int index = start + i;
                if (index >= data.Length) break;
                phase += dt;
                if (phase >= 1f) phase -= 1f;
                data[index] += Mathf.Sin(phase * 2f * Mathf.PI) * peak * PadEnv(i, rate);
            }
        }

        /// <summary>垫底音包络：淡入 0.25s → 平到 1.2s → 收尾到 2.0s（smoothstep 抹平折角，循环点能量归零）。</summary>
        private static float PadEnv(int sample, int rate)
        {
            float t = (float)sample / rate;
            float value;
            if (t < AttackSec) value = t / AttackSec;
            else if (t < SustainEndSec) value = 1f;
            else
            {
                float tail = ChordSec - SustainEndSec;
                value = tail <= 0.0001f ? 0f : 1f - (t - SustainEndSec) / tail;
            }
            if (value < 0f) value = 0f;
            if (value > 1f) value = 1f;
            return value * value * (3f - 2f * value);
        }

        /// <summary>相对 A4 的半音 → 频率（十二平均律）。</summary>
        private static float NoteHz(int semitonesFromA4)
        {
            return (float)(440.0 * Math.Pow(2.0, semitonesFromA4 / 12.0));
        }
    }
}
