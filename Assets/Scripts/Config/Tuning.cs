using UnityEngine;

namespace PoseSnake.Config
{
    /// <summary>
    /// 运行时手感参数（对应 config.js 的 TUNING）：设置面板在这里改，规则代码每帧读。
    /// 玩法职责：唯一允许在局内被改写的数值集合；其余参数一律是 GameConfig 里的常量。
    /// 结构体按值传递，避免规则代码把引用泄漏出去、改到别的模块手里那一份。
    /// </summary>
    [System.Serializable]
    public struct Tuning
    {
        /// <summary>
        /// 最小转弯半径倍率（× 基准身体半径 22），对应 CONFIG.turn.minRadiusMul —— 取代旧的固定角速度 rate。
        /// 满舵轨迹半径 = GameConfig.TurnRadius(本值)，角速度 = 速度 / 半径（曲率上限 = 1 / 半径）。
        /// </summary>
        public float MinRadiusMul;

        /// <summary>「越大越慢」的最大减速比例，对应 CONFIG.slowdown.strength。</summary>
        public float SlowStrength;

        /// <summary>「越大越慢」的长度尺度（节），对应 CONFIG.slowdown.scale。</summary>
        public float SlowScale;

        /// <summary>复活 / 开局静止保护期（秒），对应 CONFIG.player.respawnFreeze。</summary>
        public float RespawnFreeze;

        /// <summary>AI 难度系数 0~1（≤0.5 = 旧版手感），对应 CONFIG.ai.difficulty.level。</summary>
        public float AiLevel;

        /// <summary>AI 走神失误频率 0~1，对应 CONFIG.ai.difficulty.mistakeRate。</summary>
        public float AiMistake;

        /// <summary>AI 压迫强度 0~1（0 = 关掉攻击 / 生存增强），对应 CONFIG.ai.pressure.default。</summary>
        public float AiPressure;

        /// <summary>大蛇最大加粗倍率 1.00~2.00（半径倍数），对应 CONFIG.snake.girth.default。</summary>
        public float GirthMax;


        /// <summary>config.js 里 TUNING 的初值（每个字段都指回 GameConfig 的默认值，不重复写字面量）。</summary>
        public static Tuning Default
        {
            get
            {
                Tuning t;
                t.MinRadiusMul = GameConfig.Turn.MinRadiusMul;
                t.SlowStrength = GameConfig.Slowdown.Strength;
                t.SlowScale = GameConfig.Slowdown.Scale;
                t.RespawnFreeze = GameConfig.Player.RespawnFreeze;
                t.AiLevel = GameConfig.Ai.Difficulty.Level;
                t.AiMistake = GameConfig.Ai.Difficulty.MistakeRate;
                t.AiPressure = GameConfig.Ai.Pressure.Default;
                t.GirthMax = GameConfig.Snake.Girth.Default;
                return t;
            }
        }

        /// <summary>
        /// 把每个字段夹回配置允许的区间（设置面板每次写值后调一次）。
        /// 夹值范围来自 config.js 的 *Min / *Max 字段，不允许在这里另造范围。
        /// </summary>
        public Tuning Clamped()
        {
            Tuning t = this;
            // 0 / 负数是"没有初始化"的手写 Tuning：退回默认倍率，别让它变成最急转弯
            t.MinRadiusMul = t.MinRadiusMul <= 0f
                ? GameConfig.Turn.MinRadiusMul
                : Mathf.Clamp(t.MinRadiusMul, GameConfig.Turn.MinRadiusMulMin, GameConfig.Turn.MinRadiusMulMax);
            t.SlowStrength = Mathf.Clamp(t.SlowStrength, GameConfig.Slowdown.StrengthMin, GameConfig.Slowdown.StrengthMax);
            t.SlowScale = Mathf.Clamp(t.SlowScale, GameConfig.Slowdown.ScaleMin, GameConfig.Slowdown.ScaleMax);
            t.RespawnFreeze = TuningRules.FreezeSeconds(this);
            t.AiLevel = Mathf.Clamp(t.AiLevel, GameConfig.Ai.Difficulty.LevelMin, GameConfig.Ai.Difficulty.LevelMax);
            t.AiMistake = Mathf.Clamp(t.AiMistake, GameConfig.Ai.Difficulty.MistakeMin, GameConfig.Ai.Difficulty.MistakeMax);
            t.AiPressure = Mathf.Clamp(t.AiPressure, GameConfig.Ai.Pressure.Min, GameConfig.Ai.Pressure.Max);
            t.GirthMax = Mathf.Clamp(t.GirthMax, GameConfig.Snake.Girth.Min, GameConfig.Snake.Girth.Max);
            return t;
        }
    }

    /// <summary>
    /// 当前生效的 Tuning（进程内唯一一份）。设置面板写这里，SnakeRadius(int) 等无参派生量读这里。
    /// 规则代码需要按帧快照时先取一份局部变量再传下去，防止一帧之内被面板改到一半。
    /// 持久化（2026-11-27，方案 B = **全局一份**，不分角色）：设置面板「体感 / 调试」那几个滑块
    /// 不再只活在内存里 —— 每次落盘写 <c>poseSnakePose.*</c>（键名见下面的 Pref* 常量，浮点走
    /// <see cref="PlayerPrefs.SetFloat"/>），第一次读 <see cref="Current"/> 时从 PlayerPrefs 装一次；
    /// **缺键 = 现有出厂默认**（<see cref="Tuning.Default"/>），所以旧存档天然兼容、不需要版本号。
    /// </summary>
    public static class TuningStore
    {
        /// <summary>体感调试参数的存档键前缀（全局一份，不分角色；全部键都在这个前缀下）。</summary>
        public const string PrefPrefix = "poseSnakePose.";

        /// <summary>最小转弯半径倍率（× 身体半径）的存档键。</summary>
        public const string PrefMinRadius = PrefPrefix + "MinTurnRadius";

        /// <summary>体型减速强度的存档键。</summary>
        public const string PrefSlowStrength = PrefPrefix + "SlowStrength";

        /// <summary>减速尺度的存档键。</summary>
        public const string PrefSlowScale = PrefPrefix + "SlowScale";

        /// <summary>复活静止保护的存档键（秒）。</summary>
        public const string PrefRespawnFreeze = PrefPrefix + "RespawnFreeze";

        /// <summary>AI 难度系数的存档键。</summary>
        public const string PrefAiLevel = PrefPrefix + "AiLevel";

        /// <summary>AI 失误频率的存档键。</summary>
        public const string PrefAiMistake = PrefPrefix + "AiMistake";

        /// <summary>AI 压迫强度的存档键。</summary>
        public const string PrefAiPressure = PrefPrefix + "AiPressure";

        /// <summary>大蛇加粗（满额）倍率的存档键。</summary>
        public const string PrefGirthMax = PrefPrefix + "GirthMax";


        private static Tuning _current = Tuning.Default;
        private static bool _loaded;

        /// <summary>当前生效的手感参数（写值时自动夹到合法区间）。第一次读取时顺带从 PlayerPrefs 装一次。</summary>
        public static Tuning Current
        {
            get
            {
                EnsureLoaded();
                return _current;
            }
            set { _current = value.Clamped(); }
        }

        /// <summary>
        /// 从 PlayerPrefs 读 <c>poseSnakePose.*</c>（幂等；只在第一次读取 <see cref="Current"/> 时真正读一次）。
        /// 缺键 → 保持出厂默认（<see cref="Tuning.Default"/>），所以旧存档 / 全新安装都是"现有默认值"。
        /// 读不到（没有存档权限）也按出厂值走，绝不抛给调用方。
        /// </summary>
        public static void Load()
        {
            if (_loaded) return;
            _loaded = true;

            Tuning t = _current;
            try
            {
                t.MinRadiusMul = PlayerPrefs.GetFloat(PrefMinRadius, t.MinRadiusMul);
                t.SlowStrength = PlayerPrefs.GetFloat(PrefSlowStrength, t.SlowStrength);
                t.SlowScale = PlayerPrefs.GetFloat(PrefSlowScale, t.SlowScale);
                t.RespawnFreeze = PlayerPrefs.GetFloat(PrefRespawnFreeze, t.RespawnFreeze);
                t.AiLevel = PlayerPrefs.GetFloat(PrefAiLevel, t.AiLevel);
                t.AiMistake = PlayerPrefs.GetFloat(PrefAiMistake, t.AiMistake);
                t.AiPressure = PlayerPrefs.GetFloat(PrefAiPressure, t.AiPressure);
                t.GirthMax = PlayerPrefs.GetFloat(PrefGirthMax, t.GirthMax);
            }
            catch (System.Exception)
            {
                // 忽略：没有存档权限时按出厂值走（本局照常玩，只是不记）
            }
            _current = t.Clamped();
        }

        /// <summary>
        /// 把 9 项手感参数写进 PlayerPrefs（键见上；**日志由调用方合并成一条**，这里不打日志）。
        /// 只在设置面板的防抖落盘 / 恢复默认时调，不参与每帧热路径；写失败只吞异常，本局内存值照常生效。
        /// </summary>
        public static void Save()
        {
            try
            {
                Tuning t = _current;
                PlayerPrefs.SetFloat(PrefMinRadius, t.MinRadiusMul);
                PlayerPrefs.SetFloat(PrefSlowStrength, t.SlowStrength);
                PlayerPrefs.SetFloat(PrefSlowScale, t.SlowScale);
                PlayerPrefs.SetFloat(PrefRespawnFreeze, t.RespawnFreeze);
                PlayerPrefs.SetFloat(PrefAiLevel, t.AiLevel);
                PlayerPrefs.SetFloat(PrefAiMistake, t.AiMistake);
                PlayerPrefs.SetFloat(PrefAiPressure, t.AiPressure);
                PlayerPrefs.SetFloat(PrefGirthMax, t.GirthMax);
                PlayerPrefs.Save();
            }
            catch (System.Exception)
            {
                // 忽略：存档不是玩法关键路径
            }
        }

        /// <summary>恢复 config.js 里的默认值（只改内存；要连存档一起回默认请配合 <see cref="Save"/>）。</summary>
        public static void ResetToDefault()
        {
            _current = Tuning.Default;
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            Load();
        }
    }

    /// <summary>
    /// config.js 里与 Tuning 相关的推导函数（原型放在 config.js 顶部，禁止各模块自己抄一份）。
    /// </summary>
    public static class TuningRules
    {
        /// <summary>
        /// 统一的「AI 压迫强度」计算（Brain 与世界规则共用，避免两处口径漂移）。
        /// 难度 ≤ Pressure.Start 时恒为 0 ⇒ 旧版行为逐位可复现；单独把 AiPressure 拉到 0 也能退回旧手感做 A/B。
        /// </summary>
        /// <returns>0~1</returns>
        public static float ComputeAiPressure(Tuning tune)
        {
            float start = GameConfig.Ai.Pressure.Start;
            float lv = IsFinite(tune.AiLevel) ? tune.AiLevel : GameConfig.Ai.Difficulty.Level;
            float pr = IsFinite(tune.AiPressure) ? tune.AiPressure : GameConfig.Ai.Pressure.Default;
            float a = Mathf.Clamp01((lv - start) / Mathf.Max(1e-3f, 1f - start));
            float b = Mathf.Clamp(pr, GameConfig.Ai.Pressure.Min, GameConfig.Ai.Pressure.Max);
            return a * b;
        }

        /// <summary>
        /// 静止保护期时长（秒）：玩家与 AI 共用同一个值，规则统一。
        /// Tuning.RespawnFreeze 由设置面板运行时覆盖，config 里的值只是默认值。
        /// </summary>
        public static float FreezeSeconds(Tuning tune)
        {
            float v = IsFinite(tune.RespawnFreeze) ? tune.RespawnFreeze : GameConfig.Player.RespawnFreeze;
            return Mathf.Clamp(v, GameConfig.Player.RespawnFreezeMin, GameConfig.Player.RespawnFreezeMax);
        }

        /// <summary>
        /// 「越大越慢」的速度倍率：1 - strength × (1 - e^(-额外节数 / scale))。
        /// extra = 当前节数 - StartSegments（负数按 0 处理）。
        /// 玩家与 AI 共用这条曲线；生长 / 吞并 / 复活都不需要额外同步（每帧按长度重算）。
        /// </summary>
        public static float SlowdownFactor(int length, Tuning tune)
        {
            int extra = Mathf.Max(0, length - GameConfig.Snake.StartSegments);
            float strength = IsFinite(tune.SlowStrength) ? tune.SlowStrength : GameConfig.Slowdown.Strength;
            strength = Mathf.Clamp(strength, 0f, 0.95f); // 与原型 updateSpeed 的 clamp(…, 0, 0.95) 一致
            float scale = Mathf.Max(1f, IsFinite(tune.SlowScale) ? tune.SlowScale : GameConfig.Slowdown.Scale);
            float k = 1f - Mathf.Exp(-extra / scale);
            return 1f - strength * k;
        }

        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }
    }
}
