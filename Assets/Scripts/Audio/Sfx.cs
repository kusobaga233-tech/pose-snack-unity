using System;
using UnityEngine;

namespace PoseSnake.Audio
{
    /// <summary>
    /// 音效播放器（静态单例）：**首次用到时惰性建宿主 + 合成 clip 并缓存，之后每帧零分配**。
    /// 玩法职责：
    ///   · 内部维护 <see cref="SourceCount"/>（6）个 <see cref="AudioSource"/> 轮转：
    ///     优先挑一个空闲的，全都占着才从轮转指针处顶掉最早的那条 —— 同时拾取 + 死亡不会互相截断；
    ///   · 旧音效仍由 <see cref="SfxSynth"/> 合成；吃豆和音乐使用原创资源，独立声源；
    ///   · 「静音」开关存在 <c>PlayerPrefs.poseSnakeMute</c>（1 = 静音），启动时读一次；
    ///     静音时 <see cref="Play"/> 直接返回（连 AudioSource 都不碰），并掐掉正在响的尾巴 + 把
    ///     <c>AudioListener.volume</c> 归零，BGM 也一起静；
    ///   · 「背景音乐」开关存在 <c>PlayerPrefs.poseSnakeBgm</c>（1 = 开，**缺键 = 1 = 开**），启动时读一次并按存档恢复
    ///     （<see cref="BgmWanted"/>）；静音只是"暂时不出声"（<c>AudioListener.volume = 0</c>），取消静音会接着播；
    ///   · 宿主是 <c>DontDestroyOnLoad</c> 的 <c>[Sfx]</c> 对象；场景里没有 AudioListener 时顺手补一个
    ///     （本工程此前 0 个 AudioSource，也就没人加监听器 —— 没有监听器 = 全场无声 + 一条 warning）。
    /// 性能：<see cref="Play"/> 里只有 bool 判断、数组下标、一次原生 <c>isPlaying</c> 查询与 <c>Play()</c>，
    /// 没有 new / 没有装箱 / 没有 LINQ / 没有字符串拼接（日志只在初始化与静音切换时打）。
    /// 不做：不每帧 Tick（不需要）、不做 3D 摆位、不写音频文件。
    /// </summary>
    public static class Sfx
    {
        /// <summary>静音设置的 PlayerPrefs 键：1 = 静音，缺键 / 0 = 有声。</summary>
        public const string MutePrefKey = "poseSnakeMute";

        /// <summary>背景音乐开关的 PlayerPrefs 键：1 = 开，**缺键 = 1 = 开**（默认开，首次启动就播）；0 = 玩家显式关掉。</summary>
        public const string BgmPrefKey = "poseSnakeBgm";

        /// <summary>轮转的 AudioSource 个数（4~6 足够：一帧最多同时"吃 + 拾取 + 死"三档）。</summary>
        public const int SourceCount = 6;

        private const double PelletMinInterval = 0.075;
        private static AudioClip _pellet;
        private static AudioSource _pelletVoice;
        private static double _pelletNext;

        /// <summary>音频宿主的对象名（Hierarchy 里一眼能找到；也是域重载后找回 / 清掉的依据）。</summary>
        public const string HostObjectName = "[Sfx]";

        private static GameObject _host;
        private static AudioClip[] _clips;
        private static AudioSource[] _sources;
        private static SfxMusic _music;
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
            _pellet = null;
            _pelletVoice = null;
            _pelletNext = 0;
            _next = 0;
            _ready = false;
            _failed = false;
            _muted = false;
            _prefsLoaded = false;
            _musicWanted = false;
        }

        /// <summary>
        /// 启动自检：读存档 + 合成 clip + 打一条 <c>[Sfx] 初始化完成：N 个 clip / 静音=false</c> 日志。
        /// 为什么在启动就做：不看代码的人也能"一进 Play 就确定有没有声音"；合成 7 个短音只占亚毫秒级。
        /// BGM 默认开（缺键 = 1），初始化末尾按静音和开关起播。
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

                _music = new SfxMusic(_host);
                _pellet = Resources.Load<AudioClip>(SfxMusic.ResourceRoot + "Pellet");
                if (_pellet == null) Debug.LogError("[SnakeAudio] missing pellet clip");
                _pelletVoice = _host.AddComponent<AudioSource>();
                _pelletVoice.playOnAwake = false;
                _pelletVoice.spatialBlend = 0f;
                _pelletVoice.clip = _pellet;

                int count = (int)SfxId.PlayerPellet;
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
                    + " 个轮转 · 宿主 [" + _host.name + "]（另有独立 BGM 和吃豆声源）");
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
            if (Muted || !EnsureReady()) return;

            if (id == SfxId.PlayerPellet || id == SfxId.PlayerGoldPellet)
            {
                PlayPellet(id == SfxId.PlayerGoldPellet);
                return;
            }

            int index = (int)id;
            if (index < 0 || index >= _clips.Length) return;
            AudioClip clip = _clips[index];
            if (clip == null) return;

            AudioSource source = _sources[PickSlot()];
            if (source == null) return;
            source.clip = clip;
            source.Play();
        }

        private static void PlayPellet(bool gold)
        {
            // 不抢普通音效的声道，也不截掉前一记；同帧只接收一次，防高频叠加。
            double now = AudioSettings.dspTime;
            if (_pellet == null || _pelletVoice.isPlaying || now < _pelletNext) return;
            _pelletNext = now + PelletMinInterval;
            _pelletVoice.volume = gold ? 0.68f : 0.50f;
            _pelletVoice.Play();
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
            StopEffects();
            if (_music != null) _music.Stop();
        }

        private static void StopEffects()
        {
            if (_sources != null)
            {
                for (int i = 0; i < _sources.Length; i++)
                {
                    if (_sources[i] != null) _sources[i].Stop();
                }
            }
            if (_pelletVoice != null) _pelletVoice.Stop();
            _pelletNext = 0;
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
        /// 静音时掐掉正在响的音效、暂停 BGM，并把 AudioListener 音量归零；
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

        /// <summary>
        /// 把当前静音状态落到音频输出：静音 = 停掉音效、暂停音乐 + 监听器音量 0。
        /// 取消静音 = 音量回 1，并且如果 BGM 开关是开的（<see cref="BgmWanted"/>）就把 BGM 接着放。
        /// </summary>
        private static void ApplyMute()
        {
            AudioListener.volume = _muted ? 0f : 1f;
            if (_muted) StopEffects();
            if (_music != null) _music.Refresh(_musicWanted, _muted);
        }

        /// <summary>
        /// 从 PlayerPrefs 读一次静音 + BGM 开关（幂等；读失败 / 没有键都当"有声 + BGM 开"）。
        /// BGM 只在这里把 <c>_musicWanted</c> 恢复成存档值：<see cref="EnsureReady"/> 的末尾会调
        /// <see cref="ApplyMute"/>，那里在 <c>_ready</c> 已就绪的情况下顺手把 BGM 起起来（= 缺键默认开，进游戏就响）。
        /// </summary>
        private static void LoadPrefs()
        {
            if (_prefsLoaded) return;
            _prefsLoaded = true;
            try
            {
                _muted = PlayerPrefs.GetInt(MutePrefKey, 0) != 0;
                _musicWanted = PlayerPrefs.GetInt(BgmPrefKey, 1) != 0;   // 缺键 = 1 = 开（首次进游戏就有 BGM）
            }
            catch (Exception)
            {
                _muted = false;
                _musicWanted = true;    // 与缺键默认一致：读档失败也按"首次启动 = BGM 开"
            }
            AudioListener.volume = _muted ? 0f : 1f;
        }

        // ------------------------------------------------------------------
        // BGM（保留原存档开关）
        // ------------------------------------------------------------------

        /// <summary>
        /// 打开当前阶段的循环 BGM。
        /// 默认开（缺键 = 1）：启动时由 <see cref="LoadPrefs"/> + <see cref="ApplyMute"/> 自动走到这里，
        /// 玩家显式开关的入口是 <see cref="SetBgm"/>，正常流程不需要别人手动调本方法。
        /// </summary>
        public static void PlayBgm()
        {
            LoadPrefs();
            _musicWanted = true;
            if (_muted) return;
            if (!EnsureReady()) return;
            _music.Refresh(_musicWanted, _muted);
        }

        /// <summary>停 BGM（静音开关不调它：静音只是"暂时不出声"，取消静音会接着放）。</summary>
        public static void StopBgm()
        {
            _musicWanted = false;
            if (_music != null) _music.Stop();
        }

        /// <summary>
        /// 设置「背景音乐」开关并立刻落盘（设置面板 / 以后别的入口都只走这一处）。
        /// 打开 = <see cref="PlayBgm"/>（静音期间只记下"想要"，取消静音会接着放）；关闭 = <see cref="StopBgm"/>。
        /// 默认开：没有存档键时读出来是 1，所以第一次进游戏就会自动响（静音开着时仍不出声，见 <see cref="ApplyMute"/>）。
        /// </summary>
        public static void SetBgm(bool on)
        {
            LoadPrefs();
            if (on) PlayBgm();
            else StopBgm();
            try
            {
                PlayerPrefs.SetInt(BgmPrefKey, on ? 1 : 0);
                PlayerPrefs.Save();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Sfx] 背景音乐设置写档失败（本次仍生效，下次启动会丢）："
                    + e.GetType().Name + ": " + e.Message);
            }
            Debug.Log("[Sfx] BGM=" + (on ? "开" : "关") + " · 存档键 PlayerPrefs." + BgmPrefKey);
        }

        /// <summary>
        /// BGM 开关的当前值（= 存档值；第一次读时从 PlayerPrefs 载入，缺键 = 开）。
        /// 与"是否正在响"无关：静音期间仍然为 true —— 面板显示的就是玩家的意图。
        /// </summary>
        public static bool BgmWanted
        {
            get
            {
                LoadPrefs();
                return _musicWanted;
            }
        }

        internal static void EnterMenuMusic()
        {
            if (!EnsureReady()) return;
            _music.Select(MusicTrack.Menu, false, _musicWanted, _muted);
        }

        internal static void EnterRoundMusic(bool demon)
        {
            if (!EnsureReady()) return;
            _music.Select(demon ? MusicTrack.Demon : MusicTrack.Classic, true, _musicWanted, _muted);
        }

        internal static void SetRoundMusicPaused(bool paused)
        {
            if (!EnsureReady()) return;
            _music.SetPaused(paused, _musicWanted, _muted);
        }
    }
}
