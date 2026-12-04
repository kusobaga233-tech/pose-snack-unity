using System;
using PoseSnake.Config;
using PoseSnake.Presentation;
using UnityEngine;

namespace PoseSnake.Input
{
    /// <summary>
    /// 体感输入的来源种类（HUD 与体感日志按它区分「真骨架帧」和「兜底帧」，绝不能把兜底帧算进识别率）。
    /// </summary>
    public enum PoseSourceKind
    {
        /// <summary>还没定下来源（只在路由器解析出结果之前出现）。</summary>
        Auto = 0,

        /// <summary>官方 SDK 骨骼（com.youdoogame.framework 的 Skeleton 句柄）。</summary>
        Sdk = 1,

        /// <summary>键鼠兜底（摄像头/模型不可用时仍能完整玩）。</summary>
        Keyboard = 2,

        /// <summary>脚本回放（无摄像头时的确定性体感，自动化验收与对拍用）。</summary>
        Scripted = 3
    }

    /// <summary>
    /// 控制手模式（对应 config.js 的 pose.hand：'auto' | 'right' | 'left'）。
    /// auto 与 right 在 pose.js 里等价：都取「镜像画面里 x 更大的那条肩所连手臂」；left 取另一条。
    /// </summary>
    public enum PoseHandMode
    {
        /// <summary>按镜像后双肩 x 自动选右手（默认）。</summary>
        Auto = 0,

        /// <summary>强制右手（等于 auto 的选法，保留独立取值只为和设置面板一致）。</summary>
        Right = 1,

        /// <summary>强制左手（取另一条手臂）。</summary>
        Left = 2
    }

    /// <summary>
    /// SDK 骨骼坐标的镜像策略。
    /// 玩法职责：把「SDK 说这帧坐标是否已镜像」翻译成「我们还要不要再做一次 1-x」，
    /// 给真机现场留一个不改代码就能纠正左右反向的开关（默认完全跟随 SDK 元数据）。
    /// </summary>
    public enum PoseMirrorMode
    {
        /// <summary>跟随 FrameProvenance.MirrorState：NotMirrored 才自己翻，Unknown 按 SDK 内置约定当作已镜像。</summary>
        FollowMetadata = 0,

        /// <summary>强制当作「未镜像」，自己再做一次 1-x（现场发现左右反向时改这个）。</summary>
        ForceMirror = 1,

        /// <summary>强制当作「已镜像」，绝不翻（现场发现左右被翻了两次时改这个）。</summary>
        ForceKeep = 2
    }

    /// <summary>
    /// 体感可调参数快照（config.js 里 CONFIG.pose 会被设置面板就地改写，C# 用这份结构替代）。
    /// 玩法职责：把「圆心刻度 / 横向微调 / 控制手 / 距离→速度」这四组可调值收成一份；
    /// 其余阈值（可见性、死区、丢失保持、举手高度与时长）仍直接读 GameConfig.Pose 常量，
    /// 避免同一含义出现两份默认值。
    /// </summary>
    public struct PoseSettings
    {
        /// <summary>圆心沿「脖子(0) → 腰(1)」的插值刻度，默认 GameConfig.Pose.CenterT = 0.35。</summary>
        public float CenterT;

        /// <summary>圆心横向自动学习开关（关掉 = 圆心固定在躯干中线）。</summary>
        public bool CenterXAuto;

        /// <summary>圆心横向手动微调（叠加在自动值上，归一化，设置面板滑块）。</summary>
        public float CenterXManual;

        /// <summary>控制手模式。</summary>
        public PoseHandMode Hand;

        /// <summary>手收回时的速度倍率下限。</summary>
        public float SpeedMin;

        /// <summary>手伸远时的速度倍率上限。</summary>
        public float SpeedMax;

        /// <summary>归一化距离下界（小于它按 SpeedMin 算）。</summary>
        public float SpeedNear;

        /// <summary>归一化距离上界（大于它按 SpeedMax 算）。</summary>
        public float SpeedFar;

        /// <summary>速度低通时间常数（秒）。</summary>
        public float SpeedSmooth;

        /// <summary>速度每秒最大变化率。</summary>
        public float SpeedSlew;

        /// <summary>
        /// 玩家角色皮肤 id（`Assets/Resources/Baked/skins.json` 的 `id`）。
        /// </summary>
        public string SkinId;

        /// <summary>
        /// 2P 角色皮肤 id（`Assets/Resources/Baked/skins.json` 的 `id`）。
        /// </summary>
        public string SkinId2P;

        /// <summary>未显式选择 2P 时跟随当前 1P；显式选择经典则保存其独立 ID。</summary>
        public string EffectiveSkin2P { get { return string.IsNullOrEmpty(SkinId2P) ? SkinId : SkinId2P; } }

        /// <summary>
        /// 「AI 代玩」总开关（**标题页**的那一只，不是设置面板；存档键 <c>poseSnakeAiPlay</c>，默认关）。
        /// 开 = 准备阶段两个槽位都视为已就绪（不举手、不等绑定，进度条直接满）+ 局内所有玩家槽位由 AI 接管；
        /// 关 = 与加这个开关之前**完全一致**（举手 1.5s → 绑定 → 发车；双人 3s 宽限那条路径也原样保留）。
        /// 单人 / 双人都生效；切换后**下一局开始**就按新值走，不需要重启。
        /// </summary>
        public bool AiPlay;

        /// <summary>config.js 里的初值（每个字段都指回 GameConfig，不重复写字面量）。</summary>
        public static PoseSettings Default
        {
            get { return FromConfig(); }
        }

        /// <summary>从 GameConfig.Pose 读一份出厂设置。</summary>
        public static PoseSettings FromConfig()
        {
            PoseSettings s = new PoseSettings();
            s.CenterT = GameConfig.Pose.CenterT;
            s.CenterXAuto = GameConfig.Pose.CenterX.Auto;
            s.CenterXManual = GameConfig.Pose.CenterX.Manual;
            s.Hand = ParseHand(GameConfig.Pose.Hand);
            // 速度下限 / 上限的出厂值 = **当前模式的预设**（2026-11-27 用户口径：普通模式 1.00 / 1.00，
            // 大魔王维持现有 0.65 / 1.80）。这里只读静态的模式号，不摸 PlayerPrefs —— 静态初始化阶段也安全；
            // 「恢复默认（该段）」拿到的就是本模式的默认，不会把普通模式又还原成 0.65 / 1.80。
            float presetMin;
            float presetMax;
            ModeSpeedPreset(PoseSettingsStore.CurrentModeIsDemon, out presetMin, out presetMax);
            s.SpeedMin = presetMin;
            s.SpeedMax = presetMax;
            s.SpeedNear = GameConfig.Pose.Speed.Near;
            s.SpeedFar = GameConfig.Pose.Speed.Far;
            s.SpeedSmooth = GameConfig.Pose.Speed.Smooth;
            s.SpeedSlew = GameConfig.Pose.Speed.Slew;
            s.SkinId = SkinCatalog.DefaultId;
            s.SkinId2P = null;
            s.AiPlay = false;  // 出厂 = 关（旧存档没有 poseSnakeAiPlay 这个键时同样是关）
            return s.Clamped();
        }

        /// <summary>
        /// 某一模式的速度预设（2026-11-27 用户口径）：
        ///   普通模式 = <b>1.00 / 1.00</b>（下限上限同值 ⇒ 距离→速度退化成恒定 1.0×）；
        ///   大魔王模式 = **维持现有出厂值** = <see cref="GameConfig.Pose.Speed.Min"/> / <see cref="GameConfig.Pose.Speed.Max"/>。
        /// 只有这两个参数按模式分，其余（圆心 / 转弯半径 / 距离阈值 / AI …）仍是一套全局值。
        /// </summary>
        public static void ModeSpeedPreset(bool demon, out float min, out float max)
        {
            if (demon)
            {
                min = GameConfig.Pose.Speed.Min;
                max = GameConfig.Pose.Speed.Max;
            }
            else
            {
                min = PoseSettingsStore.NormalSpeedMin;
                max = PoseSettingsStore.NormalSpeedMax;
            }
        }

        /// <summary>
        /// 按 config.js 的滑块合法区间夹值（min/max/near/far 互相约束，far - near 恒 ≥ 0.10），
        /// NaN 一律退回出厂值 —— 设置面板写坏一个字段不该让方向全锁死。
        /// </summary>
        public PoseSettings Clamped()
        {
            PoseSettings s = this;

            s.CenterT = PoseMath.ClampCenterT(Safe(s.CenterT, GameConfig.Pose.CenterT));
            s.CenterXManual = PoseMath.ClampCenterXManual(Safe(s.CenterXManual, GameConfig.Pose.CenterX.Manual));

            if (s.Hand != PoseHandMode.Auto
                && s.Hand != PoseHandMode.Right
                && s.Hand != PoseHandMode.Left)
            {
                s.Hand = PoseHandMode.Right;   // 不做自动切换：存档里的 auto 一律归一到右手
            }

            s.SpeedMin = PoseMath.ClampSpeedMin(Safe(s.SpeedMin, GameConfig.Pose.Speed.Min), s.SpeedMax);
            s.SpeedMax = PoseMath.ClampSpeedMax(Safe(s.SpeedMax, GameConfig.Pose.Speed.Max), s.SpeedMin);
            if (s.SpeedMin > s.SpeedMax)
            {
                // 理论上被 MinLimit / MaxFloor 挡住不会发生，仍兜一层：区间反过来会让映射反向
                float swap = s.SpeedMin;
                s.SpeedMin = s.SpeedMax;
                s.SpeedMax = swap;
            }

            s.SpeedFar = PoseMath.ClampSpeedFar(Safe(s.SpeedFar, GameConfig.Pose.Speed.Far), s.SpeedNear);
            s.SpeedNear = PoseMath.ClampSpeedNear(Safe(s.SpeedNear, GameConfig.Pose.Speed.Near), s.SpeedFar);
            s.SpeedSmooth = PoseMath.ClampSpeedSmooth(Safe(s.SpeedSmooth, GameConfig.Pose.Speed.Smooth));

            s.SpeedSlew = Safe(s.SpeedSlew, GameConfig.Pose.Speed.Slew);
            if (s.SpeedSlew < 0f) s.SpeedSlew = GameConfig.Pose.Speed.Slew;

            if (string.IsNullOrEmpty(s.SkinId)) s.SkinId = SkinCatalog.DefaultId;
            if (string.IsNullOrEmpty(s.SkinId2P)) s.SkinId2P = null;
            return s;
        }

        /// <summary>把配置里的字符串（'auto' / 'right' / 'left'）解析成枚举，无法识别时按 auto。</summary>
        public static PoseHandMode ParseHand(string hand)
        {
            if (string.IsNullOrEmpty(hand)) return PoseHandMode.Auto;
            if (string.Equals(hand, "left", StringComparison.OrdinalIgnoreCase)) return PoseHandMode.Left;
            if (string.Equals(hand, "right", StringComparison.OrdinalIgnoreCase)) return PoseHandMode.Right;
            return PoseHandMode.Auto;
        }

        private static float Safe(float value, float fallback)
        {
            return (float.IsNaN(value) || float.IsInfinity(value)) ? fallback : value;
        }
    }

    /// <summary>
    /// 当前生效的体感参数（进程内唯一一份，对应 config.js「CONFIG.pose 是单一真相源」的约定）。
    /// 玩法职责：设置面板写这里，双人模式的两个输入源都读同一份，改滑块不会出现一人生效一人不生效。
    /// 持久化（2026-11-27，方案 B = **全局一份**，不分角色）：
    ///   ① 玩家显式选择：1P <see cref="PoseSettings.SkinId"/> / 2P <see cref="PoseSettings.SkinId2P"/> /
    ///      标题页「AI 代玩」<see cref="PoseSettings.AiPlay"/>（三个键，见下面 SkinPrefKey / Skin2PrefKey / AiPlayPrefKey）；
    ///   ② 体感调试滑块：圆心高度 / 圆心左右 / 距离→速度 5 项 —— 键名统一 <c>poseSnakePose.*</c>
    ///      （<see cref="PrefCenterT"/> … <see cref="PrefSpeedSmooth"/>），浮点走 PlayerPrefs.SetFloat，
    ///      第一次读 <see cref="Current"/> 时装一次，**缺键 = 现有默认**（出厂值），旧存档天然兼容；
    ///      写盘由设置面板防抖 300ms 后调 <see cref="SavePose"/>（不是每次 onValueChanged 都刷盘）。
    ///   其余字段（控制手 / SpeedSlew）仍是「本局内可调、不落盘」的现场参数。
    /// </summary>
    public static class PoseSettingsStore
    {
        /// <summary>1P 角色皮肤 id 的存档键（PlayerPrefs）。缺这个键 / 值是空串 → 默认震惊蛇。</summary>
        public const string SkinPrefKey = "poseSnakeSkinId";

        /// <summary>
        /// 2P 角色皮肤 id 的存档键（PlayerPrefs）。旧档只存了 1P 时沿用其已迁移的外观；
        /// 有键且非空 = 2P 单独选的角色（与 1P 相同也允许，不做强制去重）。
        /// </summary>
        public const string Skin2PrefKey = "poseSnakeSkin2";

        /// <summary>
        /// 「AI 代玩」开关的存档键（PlayerPrefs）。**缺这个键 = 关**（默认，旧存档天然如此）；
        /// 1 = 开（准备阶段自动就绪 + 局内 AI 操作角色，单人 / 双人都生效）。
        /// 只有标题页那只开关会写它，设置面板不碰。
        /// </summary>
        public const string AiPlayPrefKey = "poseSnakeAiPlay";

        // ---- 体感调试参数（全局一份；键名规则 poseSnakePose.<参数名>）----

        /// <summary>圆心高度（0 脖 → 1 腰）的存档键。</summary>
        public const string PrefCenterT = "poseSnakePose.CircleHeight";

        /// <summary>圆心左右（% 躯干，手动微调）的存档键。</summary>
        public const string PrefCenterX = "poseSnakePose.CircleOffset";

        /// <summary>速度下限（手收回时的速度倍率）的存档键 —— **按模式分**，见下面的 ModeKey*。</summary>
        public const string PrefSpeedMinLegacy = "poseSnakePose.SpeedMin";

        /// <summary>速度上限（手伸远时的速度倍率）的存档键 —— **按模式分**，见下面的 ModeKey*。</summary>
        public const string PrefSpeedMaxLegacy = "poseSnakePose.SpeedMax";

        /// <summary>起速距离（归一化距离下界）的存档键。</summary>
        public const string PrefSpeedNear = "poseSnakePose.SpeedNear";

        /// <summary>满速距离（归一化距离上界）的存档键。</summary>
        public const string PrefSpeedFar = "poseSnakePose.SpeedFar";

        /// <summary>速度低通时间常数（秒）的存档键。</summary>
        public const string PrefSpeedSmooth = "poseSnakePose.SpeedSmooth";

        // ---- 速度上下限：**按模式两套独立键**（2026-11-27 用户口径）----------------
        //   普通模式 SpeedMin/SpeedMax 默认都 = 1.00；大魔王模式维持现有默认（0.65 / 1.80）。
        //   取舍（为什么不是「全局键 + 用户覆盖标记」）：两套键各自独立，**键存在 = 用户在这个模式里
        //   手动改过**（尊重用户值），**键不存在 = 该模式仍是预设**（进模式时自动套预设）。
        //   好处：① 不需要额外维护一个容易写漏的 "custom" 标记（标记和值会不同步）；
        //         ② 设置面板的「恢复默认（该段）」= 删键 = 回到该模式预设，语义天然对齐；
        //         ③ 换模式只是换一套键，不会互相污染（在普通模式拖到 1.00 不会改到大魔王）。
        //   老存档里的全局键 poseSnakePose.SpeedMin/Max（PrefSpeedMinLegacy/PrefSpeedMaxLegacy）
        //   **有意不再读**：用户这次要的就是「普通模式默认 = 1.00」，把旧值迁进来会把这个默认又盖回去。
        //   旧键留在 PlayerPrefs 里不读不写，不影响其它参数。

        /// <summary>普通模式的速度键前缀。</summary>
        public const string ModeKeyNormal = "poseSnakePose.normal.";

        /// <summary>大魔王模式的速度键前缀。</summary>
        public const string ModeKeyDemon = "poseSnakePose.demon.";

        /// <summary>速度下限的键名后缀（拼在模式前缀后面）。</summary>
        public const string SpeedMinSuffix = "SpeedMin";

        /// <summary>速度上限的键名后缀。</summary>
        public const string SpeedMaxSuffix = "SpeedMax";

        /// <summary>普通模式速度下限预设 = 1.00。</summary>
        public const float NormalSpeedMin = 1.00f;

        /// <summary>普通模式速度上限预设 = 1.00（与下限同值 ⇒ 恒定 1.0×）。</summary>
        public const float NormalSpeedMax = 1.00f;

        private static PoseSettings _current = PoseSettings.FromConfig();
        private static bool _loaded;

        /// <summary>当前模式：false = 普通 / true = 大魔王（只影响速度上下限这一对参数的预设与存档键）。</summary>
        private static bool _modeDemon;

        /// <summary>当前是不是大魔王模式（只读；<see cref="SetMode"/> 是唯一写入口）。</summary>
        public static bool CurrentModeIsDemon
        {
            get { return _modeDemon; }
        }

        /// <summary>
        /// 切模式（BootFlow 只在「选模式页确定模式」那一处调）：把速度上下限换成该模式的值 ——
        /// **该模式的键存在 = 用户手动改过 → 用用户值；键不存在 → 套该模式预设**。
        /// 其余参数（圆心 / 转弯半径 / 距离阈值 / AI …）一个都不动，仍是全局一套。
        /// </summary>
        public static void SetMode(bool demon)
        {
            bool changed = demon != _modeDemon;
            _modeDemon = demon;
            Load();                       // 幂等；第一次进来时把存档装上
            PoseSettings s = _current;
            ApplyModeSpeed(ref s);
            _current = s.Clamped();
            if (!changed) return;
            Debug.Log("[Pose] 模式预设：" + (demon ? "大魔王" : "普通")
                + " 速度下限=" + _current.SpeedMin.ToString("0.00") + "× 速度上限=" + _current.SpeedMax.ToString("0.00")
                + "×（" + (HasModeSpeedKey(demon) ? "用户手动改过 → 用存档值" : "未改过 → 套该模式预设") + "）");
        }

        /// <summary>该模式的速度键是否已被用户写过（= 手动改过）。</summary>
        private static bool HasModeSpeedKey(bool demon)
        {
            try
            {
                string p = demon ? ModeKeyDemon : ModeKeyNormal;
                return PlayerPrefs.HasKey(p + SpeedMinSuffix) || PlayerPrefs.HasKey(p + SpeedMaxSuffix);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>把 <paramref name="s"/> 的速度上下限换成当前模式的值（缺键 = 预设）。</summary>
        private static void ApplyModeSpeed(ref PoseSettings s)
        {
            float min;
            float max;
            PoseSettings.ModeSpeedPreset(_modeDemon, out min, out max);
            try
            {
                string p = _modeDemon ? ModeKeyDemon : ModeKeyNormal;
                min = PlayerPrefs.GetFloat(p + SpeedMinSuffix, min);
                max = PlayerPrefs.GetFloat(p + SpeedMaxSuffix, max);
            }
            catch (Exception)
            {
                // 没有存档权限：按预设走
            }
            s.SpeedMin = min;
            s.SpeedMax = max;
        }

        /// <summary>当前生效的体感参数（写值时自动夹到合法区间）。第一次读取时顺带载入存档。</summary>
        public static PoseSettings Current
        {
            get
            {
                EnsureLoaded();
                return _current;
            }
            set
            {
                EnsureLoaded();
                value.SkinId = SkinCatalog.ResolveId(value.SkinId);
                value.SkinId2P = string.IsNullOrEmpty(value.SkinId2P) ? null : SkinCatalog.ResolveId(value.SkinId2P);
                _current = value.Clamped();
            }
        }

        /// <summary>
        /// 从 PlayerPrefs 载入存档（幂等；只在第一次读取 Current 时真正读一次）。
        /// 无存档时使用两个真实的默认角色；旧角色 id 按目录的 legacyIds 迁移。
        /// AI 代玩键缺失 / 0 → AiPlay = false → 关。
        /// 体感滑块 7 项缺失 → 保持出厂默认（<see cref="PoseSettings.FromConfig"/>），所以旧存档天然兼容。
        /// </summary>
        public static void Load()
        {
            if (_loaded) return;
            _loaded = true;

            string skinId = null;
            string skinId2 = null;
            int aiPlay = 0;
            PoseSettings s = _current;
            try
            {
                skinId = PlayerPrefs.GetString(SkinPrefKey, string.Empty);
                skinId2 = PlayerPrefs.GetString(Skin2PrefKey, string.Empty);
                aiPlay = PlayerPrefs.GetInt(AiPlayPrefKey, 0);

                // 体感调试参数：缺键 = 出厂默认（GetFloat 的默认值就是当前出厂值）
                s.CenterT = PlayerPrefs.GetFloat(PrefCenterT, s.CenterT);
                s.CenterXManual = PlayerPrefs.GetFloat(PrefCenterX, s.CenterXManual);
                s.SpeedNear = PlayerPrefs.GetFloat(PrefSpeedNear, s.SpeedNear);
                s.SpeedFar = PlayerPrefs.GetFloat(PrefSpeedFar, s.SpeedFar);
                s.SpeedSmooth = PlayerPrefs.GetFloat(PrefSpeedSmooth, s.SpeedSmooth);
            }
            catch (Exception)
            {
                // 离线断言 / 没有存档权限：按出厂值走，绝不抛给调用方
                s = PoseSettings.FromConfig();
                skinId = null;
                skinId2 = null;
                aiPlay = 0;
            }

            // 速度上下限按**当前模式**装（缺该模式的键 = 套该模式预设）
            ApplyModeSpeed(ref s);

            s.SkinId = SkinCatalog.ResolveId(skinId);
            // 旧档只存了 1P 时保留原来「同 1P」的外观；新安装两位均用经典。
            s.SkinId2P = string.IsNullOrEmpty(skinId2) ? null : SkinCatalog.ResolveId(skinId2);
            s.AiPlay = aiPlay != 0;                                        // 缺 AI 代玩键 = 关
            _current = s.Clamped();
        }

        /// <summary>
        /// 把 5 项全局体感调试参数 + **当前模式**的速度上下限写进 PlayerPrefs
        /// （滑块防抖 300ms 后 / 恢复默认时调）。速度上下限写的是
        /// <c>poseSnakePose.normal.*</c> / <c>poseSnakePose.demon.*</c> 里属于当前模式的那一套，
        /// 写进去就等于「用户在这个模式里手动改过」，下次进同一模式不会再被预设覆盖。
        /// 只写这一组键，不动角色皮肤与 AI 代玩；写失败只吞异常，本局内存值照常生效。
        /// </summary>
        public static void SavePose()
        {
            try
            {
                PoseSettings p = _current;
                PlayerPrefs.SetFloat(PrefCenterT, p.CenterT);
                PlayerPrefs.SetFloat(PrefCenterX, p.CenterXManual);
                string modePrefix = _modeDemon ? ModeKeyDemon : ModeKeyNormal;
                PlayerPrefs.SetFloat(modePrefix + SpeedMinSuffix, p.SpeedMin);
                PlayerPrefs.SetFloat(modePrefix + SpeedMaxSuffix, p.SpeedMax);
                PlayerPrefs.SetFloat(PrefSpeedNear, p.SpeedNear);
                PlayerPrefs.SetFloat(PrefSpeedFar, p.SpeedFar);
                PlayerPrefs.SetFloat(PrefSpeedSmooth, p.SpeedSmooth);
                PlayerPrefs.Save();
            }
            catch (Exception)
            {
                // 忽略：存档不是玩法关键路径
            }
        }

        /// <summary>
        /// 删掉体感调试键（= 回到「缺键 = 出厂默认」），只给「恢复默认」用。
        /// 速度上下限的**两个模式**键都删 —— 恢复默认就是把两套模式值都清回预设。
        /// </summary>
        public static void DeletePosePrefs()
        {
            try
            {
                PlayerPrefs.DeleteKey(PrefCenterT);
                PlayerPrefs.DeleteKey(PrefCenterX);
                PlayerPrefs.DeleteKey(ModeKeyNormal + SpeedMinSuffix);
                PlayerPrefs.DeleteKey(ModeKeyNormal + SpeedMaxSuffix);
                PlayerPrefs.DeleteKey(ModeKeyDemon + SpeedMinSuffix);
                PlayerPrefs.DeleteKey(ModeKeyDemon + SpeedMaxSuffix);
                PlayerPrefs.DeleteKey(PrefSpeedNear);
                PlayerPrefs.DeleteKey(PrefSpeedFar);
                PlayerPrefs.DeleteKey(PrefSpeedSmooth);
                PlayerPrefs.Save();
            }
            catch (Exception)
            {
                // 忽略
            }
        }

        /// <summary>
        /// 把 1P / 2P 角色皮肤写进 PlayerPrefs（**只在玩家显式改角色时调**）。
        /// 体感调试滑块走另一条路：<see cref="SavePose"/>（防抖 300ms 后写 <c>poseSnakePose.*</c>），
        /// 两套键互不影响，所以这里不顺手重写滑块，避免无谓刷盘。
        /// 写失败只吞掉异常：这一局内存里的选择照常生效，重开后会回到上一次成功的值。
        /// </summary>
        public static void Save()
        {
            try
            {
                string skinId = _current.SkinId;
                if (string.IsNullOrEmpty(skinId)) PlayerPrefs.DeleteKey(SkinPrefKey);
                else PlayerPrefs.SetString(SkinPrefKey, skinId);

                string skinId2 = _current.SkinId2P;
                if (string.IsNullOrEmpty(skinId2)) PlayerPrefs.DeleteKey(Skin2PrefKey);   // 跟随 1P：删键
                else PlayerPrefs.SetString(Skin2PrefKey, skinId2);
                PlayerPrefs.Save();
            }
            catch (Exception)
            {
                // 忽略：存档不是玩法关键路径
            }
        }

        /// <summary>
        /// 只把「AI 代玩」开关写进 PlayerPrefs（标题页那只开关切换时调；不顺手重写皮肤，避免无谓刷盘）。
        /// 关 = 删键（回到「缺键 = 关」的默认，旧存档语义一致）；写失败只吞异常，本局内存值照常生效。
        /// </summary>
        public static void SaveAiPlay()
        {
            try
            {
                if (_current.AiPlay) PlayerPrefs.SetInt(AiPlayPrefKey, 1);
                else PlayerPrefs.DeleteKey(AiPlayPrefKey);
                PlayerPrefs.Save();
            }
            catch (Exception)
            {
                // 忽略：存档不是玩法关键路径
            }
        }

        /// <summary>
        /// 恢复 config.js 里的默认值（设置面板「重置」/ 重开一局），并清掉已存的角色、AI 代玩开关
        /// 与 7 个体感调试参数键（全部回到「缺键 = 出厂默认」）。
        /// </summary>
        public static void Reset()
        {
            _current = PoseSettings.FromConfig();     // 速度上下限已经是当前模式的预设
            _loaded = true;
            DeletePosePrefs();
            try
            {
                PlayerPrefs.DeleteKey(SkinPrefKey);
                PlayerPrefs.DeleteKey(Skin2PrefKey);   // 2P 回到出厂角色
                PlayerPrefs.DeleteKey(AiPlayPrefKey);  // AI 代玩回到「关」
                PlayerPrefs.Save();
            }
            catch (Exception)
            {
                // 忽略
            }
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            Load();
        }
    }
}
