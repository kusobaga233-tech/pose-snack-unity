using System;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 体型镜头的档位规则（纯计算：不引用 UnityEngine，可离线断言）。
    /// 玩法职责：把「蛇越大，镜头越拉远」这件事收敛成一份可测的规则（产品文档 5.4「镜头」）：
    ///   · 三档：1.00 / 1.15 / 1.30（每次 +15%，满档 +30%；试玩后从 +10% / +20% 上调）；
    ///   · 升档看阈值（20 节 / 45 节），降档看「阈值 − 回差」（±4 节），临界长度来回抖动不会反复缩放；
    ///   · 换档不是指数逼近，而是**定时 ease-out**：0.26 秒从当前倍率推到目标倍率，
    ///     看得出「拉了一下」、且必然在 0.22~0.30 秒内结束（指数平滑永远差一点点，无法给出确定时长）；
    ///   · 死亡停住（保持当前档与当前倍率），复活由 <see cref="BodyZoomTrack.Respawn"/> 立刻重判档位并瞬切。
    /// CameraRig 只负责把 <see cref="BodyZoomTrack.Zoom"/> 乘到视野跨度上，数值与规则一个字都不另写。
    /// </summary>
    public static class BodyZoomRules
    {
        /// <summary>
        /// 档位数（含「不拉」那一档）。三档 = 小 / 中 / 大。
        /// 改这个数必须同时改 <see cref="SpanMul"/> 与 <see cref="EnterSegments"/> 的长度，否则钳位逻辑会越界。
        /// </summary>
        public const int Tiers = 3;

        /// <summary>
        /// 每一档的视野跨度倍率：1 = 不拉，越大看到的范围越广、画面里的东西越小。
        /// 口径：每次 +15%，满档累计 +30%（试玩反馈把产品文档 5.4 的「每次约一成、满档不到两成」上调）。
        /// </summary>
        public static readonly float[] SpanMul = { 1.00f, 1.15f, 1.30f };

        /// <summary>
        /// 升入该档所需的节数（下标 0 固定为 0）。
        /// 20 节 ≈ 开局刚过起始长度（16），45 节 ≈ 中盘 / 残局分界；
        /// 用长度分布实测校准过：开局 16、中盘 30~45、残局 60~80。
        /// </summary>
        public static readonly int[] EnterSegments = { 0, 20, 45 };

        /// <summary>
        /// 降档回差（节）：长度要跌到「阈值 − 该值」以下才退档（45 升、41 降；20 升、16 降）。
        /// 没有它，长度在阈值上下抖动（吃一颗豆跨过去、被撞一下又掉回来）会让镜头反复抽搐。
        /// </summary>
        public const int ExitPad = 4;

        /// <summary>
        /// 换档过渡时长（秒）。0.26 落在产品要求的 0.22~0.30 秒内：
        /// 比一帧跳切慢（看得出拉伸），又短到不会让人以为镜头在飘。
        /// </summary>
        public const float TransitionSec = 0.26f;

        /// <summary>倍率差小于它就直接吸附，避免浮点尾数让过渡永远结束不了。</summary>
        public const float SnapEpsilon = 0.0005f;

        /// <summary>
        /// 按当前长度与当前档位算出这一帧应该在的档位。
        /// 先试着往上升（够阈值就升），再试着往下降（跌破阈值减回差才降）—— 顺序保证「刚好在阈值上」时
        /// 不会同时满足升降条件而来回跳；循环允许一次跨多档，这样死亡（长度归零）能当帧退回第一档，
        /// 实际游玩里一次吃食或一次吞并最多只跨一档。
        /// </summary>
        /// <param name="segments">当前蛇长（节数，含头）。</param>
        /// <param name="currentTier">上一帧的档位（带回差的状态，不能由长度直接反推）。</param>
        public static int TierFor(int segments, int currentTier)
        {
            int tier = currentTier;
            if (tier < 0) tier = 0;
            if (tier > Tiers - 1) tier = Tiers - 1;

            while (tier < Tiers - 1 && segments >= EnterSegments[tier + 1]) tier++;
            while (tier > 0 && segments < EnterSegments[tier] - ExitPad) tier--;
            return tier;
        }

        /// <summary>取某一档的跨度倍率（越界夹回合法档位）。</summary>
        public static float SpanMulOf(int tier)
        {
            if (tier < 0) tier = 0;
            if (tier > Tiers - 1) tier = Tiers - 1;
            return SpanMul[tier];
        }

        /// <summary>ease-out cubic：起步快、收尾慢，镜头「拉一下」的手感来自收尾的减速。</summary>
        public static float EaseOut(float u)
        {
            if (!(u > 0f)) return 0f;
            if (u >= 1f) return 1f;
            float v = 1f - u;
            return 1f - v * v * v;
        }
    }

    /// <summary>
    /// 体型镜头的跨帧状态（档位 + 一次短促过渡）。纯数据，CameraRig 只读 <see cref="Zoom"/>。
    /// 单独成结构体是为了让它能在无引擎环境里被离线断言逐帧回放（与 CameraFollowRules 同一手法）。
    /// </summary>
    public struct BodyZoomTrack
    {
        /// <summary>当前档位（0 / 1 / 2，带回差的状态）。</summary>
        public int Tier;

        /// <summary>当前视野跨度倍率（1.00 ~ 1.30）。</summary>
        public float Zoom;

        /// <summary>本次过渡的起点 / 终点倍率。</summary>
        public float From;
        public float Target;

        /// <summary>本次过渡已推进的时间（秒，0 ~ TransitionSec）。</summary>
        public float Elapsed;

        /// <summary>是否正在过渡（false = 已停在某档上）。</summary>
        public bool Moving;

        /// <summary>开局状态：第一档、不拉、静止。</summary>
        public static BodyZoomTrack Create()
        {
            BodyZoomTrack t = default(BodyZoomTrack);
            t.Tier = 0;
            t.Zoom = BodyZoomRules.SpanMulOf(0);
            t.From = t.Zoom;
            t.Target = t.Zoom;
            t.Elapsed = 0f;
            t.Moving = false;
            return t;
        }

        /// <summary>
        /// 推进一步。anyAlive = false 时**整帧不动**（死亡停住：保持当前档位与当前倍率，连正在进行的过渡也冻结）。
        /// 返回 true 表示 Zoom 变了（调用方需要重算视野）；tierChanged 单独给出，用于打一行「换了第几档」。
        /// </summary>
        public bool Tick(int segments, float realDt, bool anyAlive, out bool tierChanged)
        {
            tierChanged = false;
            if (!anyAlive) return false;

            int tier = BodyZoomRules.TierFor(segments, Tier);
            if (tier != Tier)
            {
                Tier = tier;
                tierChanged = true;
                From = Zoom;
                Target = BodyZoomRules.SpanMulOf(tier);
                Elapsed = 0f;
                Moving = Math.Abs(Target - From) > BodyZoomRules.SnapEpsilon;
                if (!Moving)
                {
                    Zoom = Target;
                    return true;
                }
                // 起步这一帧不推进时间：换档的当下画面还没动，下一帧开始 ease-out。
                return false;
            }

            if (!Moving) return false;
            float dt = realDt > 0f ? realDt : 0f;
            Elapsed += dt;
            if (Elapsed >= BodyZoomRules.TransitionSec)
            {
                Zoom = Target;
                From = Target;
                Elapsed = BodyZoomRules.TransitionSec;
                Moving = false;
                return true;
            }
            float u = BodyZoomRules.EaseOut(Elapsed / BodyZoomRules.TransitionSec);
            Zoom = From + (Target - From) * u;
            return true;
        }

        /// <summary>
        /// 复活：按新长度**重新判档**并立刻切到该档倍率（不做过渡）。
        /// 用 TierFor(segments, 0) 从第一档重判，而不是沿用死亡前的档位 —— 否则长度归零的新蛇
        /// 会被回差卡在上一档（例如 16 节 &lt; 41 只降到第 2 档，画面回不到 1.00）。
        /// 返回 true 表示倍率变了。
        /// </summary>
        public bool Respawn(int segments)
        {
            float before = Zoom;
            Tier = BodyZoomRules.TierFor(segments, 0);
            Zoom = BodyZoomRules.SpanMulOf(Tier);
            From = Zoom;
            Target = Zoom;
            Elapsed = BodyZoomRules.TransitionSec;
            Moving = false;
            return Math.Abs(Zoom - before) > BodyZoomRules.SnapEpsilon;
        }

        /// <summary>重开一局 / 回局内：直接回第一档 1.00，不继承上一局的拉伸。</summary>
        public bool HardReset()
        {
            float before = Zoom;
            this = Create();
            return Math.Abs(Zoom - before) > BodyZoomRules.SnapEpsilon;
        }
    }
}
