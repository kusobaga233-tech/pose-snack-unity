using System;
using UnityEngine;

namespace PoseSnake.Audio
{
    /// <summary>
    /// 音效播放器（静态单例）：**首次用到时惰性建宿主 + 合成 clip 并缓存，之后每帧零分配**。
    /// 玩法职责：
    ///   · 内部维护 <see cref="SourceCount"/>（6）个 <see cref="AudioSource"/> 轮转：
    ///     优先挑一个空闲的，全都占着才从轮转指针处顶掉最早的那条 —— 同一帧连吃三颗豆 / 同时拾取 + 死亡都不会互相截断；
    ///   · clip 全部由 <see cref="SfxSynth"/> 用代码合成（工程里没有任何音频资源），只在初始化时算一次；
    ///   · 「静音」开关存在 <c>PlayerPrefs.poseSnakeMute</c>（1 = 静音），启动时读一次；
    ///     静音时 <see cref="Play"/> 直接返回（连 AudioSource 都不碰），并掐掉正在响的尾巴 + 把
    ///     <c>AudioListener.volume</c> 归零，BGM 也一起静；
    ///   · 宿主是 <c>DontDestroyOnLoad</c> 的 <c>[Sfx]</c> 对象；场景里没有 AudioListener 时顺手补一个
    ///     （本工程此前 0 个 AudioSource，也就没人加监听器 —— 没有监听器 = 全场无声 + 一条 warning）。
    /// 性能：<see cref="Play"/> 里只有 bool 判断、数组下标、一次原生 <c>isPlaying</c> 查询与 <c>Play()</c>，
    /// 没有 new / 没有装箱 / 没有 LINQ / 没有字符串拼接（日志只在初始化与静音切换时打）。
    /// 不做：不每帧 Tick（不需要）、不做 3D 摆位、不写音频文件、不碰 Resources。
    /// </summary>
    public static class Sfx
    {
        /// <summary>静音设置的 PlayerPrefs 键：1 = 静音，缺键 / 0 = 有声。</summary>
        public const string MutePrefKey = "poseSnakeMute";

        /// <summary>轮转的 AudioSource 个数（4~6 足够：一帧最多同时"吃 + 拾取 + 死"三档）。</summary>
        public const int SourceCount = 6;

        /// <summary>BGM 的播放音量（垫底用；音效自身峰值已经在合成时定好了）。</summary>
        private const float MusicVolume = 0.35f;

        /// <summary>音频宿主的对象名（Hierarchy 里一眼能找到；也是域重载后找回 / 清掉的依据）。</summary>
        public const string HostObjectName = "[Sfx]";

        private static GameObject _host;
        private static AudioClip[] _clips;
        private static AudioSource[] _sources;
        private static AudioSource _music;
        private static int _next;
        private static bool _ready;
        private static bool _failed;
        private static bool _muted;
        private static bool _prefsLoaded;
        private static bool _musicWanted;

        // ------------------------------------------------------------------
        // 生命周期
        // ------------------------------------------------------------------

        /// <summary>初始化完成时的 clip 数（0 = 还没初始化 / 初始化失败，诊断用）。</summary>
        public static int ClipCount
        {
            get
            {
                int count = 0;
                if (_clips == null) return 0;
                for (int i = 0; i < _clips.Length; i++)
                {
                    if (_clips[i] != null) count++;
                }
                return count;
            }
        }

        /// <summary>是否已经初始化成功（日志 / 断言用）。</summary>
        public static bool Ready
        {
            get { return _ready; }
        }

        /// <summary>宿主对象名（诊断用；没初始化 = 空串）。</summary>
        public static string HostName
        {
            get { return _host != null ? _host.name : string.Empty; }
        }

        /// <summary>
        /// 关掉 Domain Reload 时静态字段不会自动清空（宿主已经销毁，残留的 _ready 会让播放器变哑巴），
        /// 所以进 Play 前显式复位一次 —— 与 Input/ 里几个 Sdk 源的写法一致。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _host = null;
            _clips = null;
            _sources = null;
            _music = null;
            _next = 0;
            _ready = false;
            _failed = false;
            _muted = false;
            _prefsLoaded = false;
            _musicWanted = false;
        }

        /// <summary>
        /// 启动自检：读存档 + 合成 clip + 打一条 <c>[Sfx] 初始化完成：N 个 clip / 静音=false</c> 日志。
        /// 为什么在启动就做：不看代码的人也能"一进 Play 就确定有没有声音"；合成 7 个短音只占亚毫秒级，
        /// 而且**不含 BGM**（BGM 只在显式 <see cref="PlayBgm"/> 时才生成，不拖启动）。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoInit()
        {
            Prewarm();
        }

        /// <summary>预热：立刻把存档与 clip 准备好（Boot / 断言可以显式调；重复调用无副作用）。</summary>
        public static void Prewarm()
        {
            LoadPrefs();
            EnsureReady();
        }

        /// <summary>初始化：建 <c>[Sfx]</c> 宿主、补监听器、建 6 个 AudioSource、合成全部 clip。失败只报一次错并永久静默。</summary>
        private static bool EnsureReady()
        {
            if (_ready) return true;
            if (_failed) return false;

            // 幂等：保证"第一次 Play 之前"存档一定读过了（Play 可能先于 Prewarm 被调，极端情况下也不会漏静音）
            LoadPrefs();

            try
            {
                if (!Application.isPlaying)
                {
                    // 编辑模式（没进 Play）：不往当前场景里丢对象，也不建 AudioSource。播放直接跳过。
                    return false;
                }

                // Play 期间改 .cs 会触发域重载：静态字段被 SubsystemRegistration 清空，但旧宿主还活在场景里。
                // 不先清掉就会叠出第二套 AudioSource / 第二个 AudioListener（Unity 会报 "There are 2 audio listeners"）。
                GameObject stale = GameObject.Find(HostObjectName);
                if (stale != null)
                {
                    UnityEngine.Object.DestroyImmediate(stale);
                    Debug.Log("[Sfx] 清掉域重载残留的旧 [" + HostObjectName + "] 宿主，重新初始化");
                }

                _host = new GameObject(HostObjectName);
                UnityEngine.Object.DontDestroyOnLoad(_host);
                EnsureListener();

                _sources = new AudioSource[SourceCount];
                for (int i = 0; i < SourceCount; i++)
                {
                    AudioSource source = _host.AddComponent<AudioSource>();
                    source.playOnAwake = false;
                    source.loop = false;
                    source.spatialBlend = 0f;   // 纯 2D：不摆位、不随相机距离衰减
                    source.volume = 1f;
                    _sources[i] = source;
                }

                int count = (int)SfxId.Count;
                _clips = new AudioClip[count];
                int built = 0;
                for (int i = 0; i < count; i++)
                {
                    _clips[i] = SfxSynth.Create((SfxId)i);
                    if (_clips[i] != null) built++;
                }
                _ready = true;
                ApplyMute();
                Debug.Log("[Sfx] 初始化完成：" + built + " 个 clip / 静音=" + (_muted ? "true" : "false"));
                Debug.Log("[Sfx] 采样率 " + SfxSynth.SampleRate() + " Hz · AudioSource " + SourceCount
                    + " 个轮转 · 宿主 [" + _host.name + "]（全部音效代码合成，无音频资源）");
                return true;
            }
            catch (Exception e)
            {
                _failed = true;
                _ready = false;
                Debug.LogError("[Sfx] 音频初始化失败（本次运行无音效，玩法不受影响）："
                    + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 场景里没有 AudioListener 就补一个。本工程 0 个 AudioSource / 0 个 AudioListener，
        /// 不补的话 Unity 只会打一条 "There are no audio listeners in the scene" 然后全程无声。
        /// 已经有（比如以后 Boot 给相机挂上）就完全不动它。
        /// </summary>
        private static void EnsureListener()
        {
            if (UnityEngine.Object.FindObjectOfType<AudioListener>() != null) return;
            _host.AddComponent<AudioListener>();
            Debug.Log("[Sfx] 场景里没有 AudioListener，已在 [" + _host.name + "] 上补一个（2D 音效不需要摆位）");
        }

        // ------------------------------------------------------------------
        // 播放
        // ------------------------------------------------------------------

        /// <summary>
        /// 播一个音效。热路径：静音 / clip 缺失时立刻返回；正常情况只有一次原生 <c>Play()</c>。
        /// 同一帧连调多次会落到不同的 AudioSource 上（见 <see cref="PickSlot"/>），不会互相截断。
        /// </summary>
        public static void Play(SfxId id)
        {
            if (_muted) return;
            if (!EnsureReady()) return;

            int index = (int)id;
            if (index < 0 || index >= _clips.Length) return;
            AudioClip clip = _clips[index];
            if (clip == null) return;

            AudioSource source = _sources[PickSlot()];
            if (source == null) return;
            source.clip = clip;
            source.Play();
        }

        /// <summary>
        /// 挑一个 AudioSource：优先空闲的（从轮转指针往后找），全都占着才顶掉指针处那条最早的。
        /// 轮转指针只在挑中后前进一格，所以同一帧的连续调用一定落在不同槽位上。
        /// </summary>
        private static int PickSlot()
        {
            int count = _sources.Length;
            for (int i = 0; i < count; i++)
            {
                int index = _next + i;
                if (index >= count) index -= count;
                AudioSource source = _sources[index];
                if (source != null && !source.isPlaying)
                {
                    Advance(index);
                    return index;
                }
            }
            int fallback = _next;
            Advance(fallback);
            return fallback;
        }

        private static void Advance(int slot)
        {
            int next = slot + 1;
            if (next >= _sources.Length) next = 0;
            _next = next;
        }

        /// <summary>掐掉所有正在响的声音（切静音 / 整屏离开时用）。</summary>
        public static void StopAll()
        {
            if (_sources != null)
            {
                for (int i = 0; i < _sources.Length; i++)
                {
                    if (_sources[i] != null) _sources[i].Stop();
                }
            }
            if (_music != null) _music.Stop();
        }

        // ------------------------------------------------------------------
        // 静音开关（PlayerPrefs.poseSnakeMute）
        // ------------------------------------------------------------------

        /// <summary>当前是否静音（第一次读时从 PlayerPrefs 载入；缺键 = 有声）。</summary>
        public static bool Muted
        {
            get
            {
                LoadPrefs();
                return _muted;
            }
        }

        /// <summary>
        /// 设置静音并立刻落盘（只在玩家显式切换时调；别每帧调 —— 会每次 PlayerPrefs.Save 写盘）。
        /// 静音时同时掐掉正在响的音效与 BGM，并把 AudioListener 音量归零；
        /// 取消静音时恢复 BGM（如果之前要求过播）。
        /// </summary>
        public static void SetMuted(bool muted)
        {
            LoadPrefs();
            _muted = muted;
            try
            {
                PlayerPrefs.SetInt(MutePrefKey, muted ? 1 : 0);
                PlayerPrefs.Save();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Sfx] 静音设置写档失败（本次仍生效，下次启动会丢）："
                    + e.GetType().Name + ": " + e.Message);
            }
            ApplyMute();
            Debug.Log("[Sfx] 静音=" + (muted ? "true" : "false") + " · 存档键 PlayerPrefs." + MutePrefKey);
        }

        /// <summary>切换静音（遥控器 / 快捷键入口只需要这一行）。</summary>
        public static void ToggleMuted()
        {
            SetMuted(!Muted);
        }

        /// <summary>把当前静音状态落到音频输出：静音 = 停掉所有声源 + 监听器音量 0。</summary>
        private static void ApplyMute()
        {
            AudioListener.volume = _muted ? 0f : 1f;
            if (_muted)
            {
                StopAll();
                return;
            }
            if (_musicWanted) StartMusic();
        }

        /// <summary>从 PlayerPrefs 读一次静音（幂等；读失败 / 没有键都当"有声"）。</summary>
        private static void LoadPrefs()
        {
            if (_prefsLoaded) return;
            _prefsLoaded = true;
            try
            {
                _muted = PlayerPrefs.GetInt(MutePrefKey, 0) != 0;
            }
            catch (Exception)
            {
                _muted = false;
            }
            AudioListener.volume = _muted ? 0f : 1f;
        }

        // ------------------------------------------------------------------
        // BGM（可选；默认不启动，不占启动时间）
        // ------------------------------------------------------------------

        /// <summary>
        /// 开始循环 BGM（首次调用时才合成 8 秒垫底音，约几毫秒；之后复用）。
        /// **默认没人调用 = 完全没 BGM**：本工程的 Boot 不在音频模块的改动范围里，
        /// 需要的话在标题页 / 进局处各加一行 <c>Sfx.PlayBgm()</c>（详见交付回报的接线清单）。
        /// </summary>
        public static void PlayBgm()
        {
            LoadPrefs();
            _musicWanted = true;
            if (_muted) return;
            if (!EnsureReady()) return;
            StartMusic();
        }

        /// <summary>停 BGM（静音开关不调它：静音只是"暂时不出声"，取消静音会接着放）。</summary>
        public static void StopBgm()
        {
            _musicWanted = false;
            if (_music != null) _music.Stop();
        }

        /// <summary>是否"要求过"播 BGM（与是否正在响无关：静音期间仍然为 true）。</summary>
        public static bool BgmWanted
        {
            get { return _musicWanted; }
        }

        private static void StartMusic()
        {
            if (!_ready || _host == null) return;
            if (_music == null)
            {
                AudioClip clip = SfxMusic.Build();
                if (clip == null) return;
                _music = _host.AddComponent<AudioSource>();
                _music.playOnAwake = false;
                _music.loop = true;
                _music.spatialBlend = 0f;
                _music.volume = MusicVolume;
                _music.clip = clip;
                Debug.Log("[Sfx] BGM 已生成：" + SfxMusic.LoopSec + " 秒循环（Am-F-C-G 四和弦，代码合成）· 音量 " + MusicVolume);
            }
            if (!_music.isPlaying) _music.Play();
        }
    }
}
