using System;
using PoseSnake.Config;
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
        /// **null / 空串 = 「默认（经典）」**（不用皮肤，走现有程序化头）—— 这也是旧存档缺字段时的取值。
        /// </summary>
        public string SkinId;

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
            s.SpeedMin = GameConfig.Pose.Speed.Min;
            s.SpeedMax = GameConfig.Pose.Speed.Max;
            s.SpeedNear = GameConfig.Pose.Speed.Near;
            s.SpeedFar = GameConfig.Pose.Speed.Far;
            s.SpeedSmooth = GameConfig.Pose.Speed.Smooth;
            s.SpeedSlew = GameConfig.Pose.Speed.Slew;
            s.SkinId = null;   // 出厂 = 「默认（经典）」，与旧存档缺字段同值
            return s.Clamped();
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

            // 角色皮肤：空串一律归一成 null（= 默认经典）。id 是否存在于目录里由 SkinCatalog 校验
            // （本文件不依赖表现层；坏 id 在世界层分配 / 设置面板刷新时降级，渲染层不会拿到它）
            s.SkinId = string.IsNullOrEmpty(s.SkinId) ? null : s.SkinId;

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
    /// 持久化：PoseSettings 里只有**角色皮肤**（<see cref="PoseSettings.SkinId"/>）是玩家选择、需要跨进程保留；
    /// 其余字段仍是「本局内可调、不落盘」的调试参数（与加皮肤之前一致）。所以存档只用一个 PlayerPrefs 键，
    /// 且**缺键 = 空串 = 默认（经典）** —— 旧存档天然兼容。
    /// </summary>
    public static class PoseSettingsStore
    {
        /// <summary>角色皮肤 id 的存档键（PlayerPrefs）。缺这个键 / 值是空串 → 默认（经典）。</summary>
        public const string SkinPrefKey = "poseSnakeSkinId";

        private static PoseSettings _current = PoseSettings.FromConfig();
        private static bool _loaded;

        /// <summary>当前生效的体感参数（写值时自动夹到合法区间）。第一次读取时顺带载入存档。</summary>
        public static PoseSettings Current
        {
            get
            {
                EnsureLoaded();
                return _current;
            }
            set { _current = value.Clamped(); }
        }

        /// <summary>
        /// 从 PlayerPrefs 载入存档（幂等；只在第一次读取 Current 时真正读一次）。
        /// 读不到键 / 空串 / 无 PlayerPrefs 的环境 → SkinId = null → 「默认（经典）」。
        /// </summary>
        public static void Load()
        {
            if (_loaded) return;
            _loaded = true;

            string skinId = null;
            try
            {
                skinId = PlayerPrefs.GetString(SkinPrefKey, string.Empty);
            }
            catch (Exception)
            {
                skinId = null;   // 离线断言 / 没有存档权限：按出厂值走，绝不抛给调用方
            }

            PoseSettings s = _current;
            s.SkinId = string.IsNullOrEmpty(skinId) ? null : skinId;
            _current = s.Clamped();
        }

        /// <summary>
        /// 把角色皮肤写进 PlayerPrefs（**只在玩家显式改角色时调**；滑块写 Current 不落盘，避免每帧刷盘）。
        /// 写失败只吞掉异常：这一局内存里的选择照常生效，重开后会回到上一次成功的值。
        /// </summary>
        public static void Save()
        {
            try
            {
                string skinId = _current.SkinId;
                if (string.IsNullOrEmpty(skinId)) PlayerPrefs.DeleteKey(SkinPrefKey);
                else PlayerPrefs.SetString(SkinPrefKey, skinId);
                PlayerPrefs.Save();
            }
            catch (Exception)
            {
                // 忽略：存档不是玩法关键路径
            }
        }

        /// <summary>恢复 config.js 里的默认值（设置面板「重置」/ 重开一局），并清掉已存的角色（回到默认经典）。</summary>
        public static void Reset()
        {
            _current = PoseSettings.FromConfig();
            _loaded = true;
            try
            {
                PlayerPrefs.DeleteKey(SkinPrefKey);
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
