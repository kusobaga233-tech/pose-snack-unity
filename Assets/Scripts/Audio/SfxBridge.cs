using System.Collections.Generic;
using PoseSnake.Core;
using UnityEngine;

namespace PoseSnake.Audio
{
    /// <summary>
    /// 世界事件 → 音效的接线层（**唯一需要别人调的一行**：<c>SfxBridge.Observe(world.Events)</c>）。
    /// 玩法职责：
    ///   · 口径与原版 <c>fx.js</c> 完全一致（第 480~573 行）：**只有玩家自己的事才出声**，
    ///     AI 吃豆 / AI 拾取 / AI 之间互杀一律静音 —— 画面干净，声音也不吵；
    ///   · 映射表：
    ///     <c>Food</c>(Own) → <see cref="SfxId.PlayerPellet"/>；<c>BigFood</c>(Own) → <see cref="SfxId.PlayerGoldPellet"/>；
    ///     <c>Pickup</c>(Own) → <see cref="SfxId.Pickup"/>；<c>Death</c>(Own) → <see cref="SfxId.Death"/>；
    ///     <c>Kill</c>(Own) → <see cref="SfxId.EatBig"/>（原版 <c>explodeDeath</c> 里 killerIsPlayer 走的正是 <c>sfx.eat(true)</c>）；
    ///     其余事件（FloatText / LastCall / RoundOver）不出声；
    ///   · <see cref="TickCountdown"/>：最后 10 秒每秒一声 —— 原版只有一次 LastCall，这里按需求做成秒针；
    ///   · 只做"事件 → 音效"的翻译：不碰 UI、不读世界内部状态、不改任何玩法数值。
    /// 性能：<see cref="Observe"/> 是「循环 + switch + bool」，不分配、不装箱；<see cref="TickCountdown"/> 每帧一次 int 比较。
    /// 不做：不自己 Tick 世界、不持世界引用（事件表由调用方给）。
    /// </summary>
    public static class SfxBridge
    {
        /// <summary>倒计时音效的窗口（秒）：与原版 Round.LastCallSec 一致（最后 10 秒）。</summary>
        public const float CountdownWindowSec = 10f;

        private static int _lastCountdownSecond = int.MinValue;

        /// <summary>
        /// 消费本帧的世界事件（在 <c>world.Tick</c> 之后、下一次 Tick 之前调一次）。
        /// 建议接在 <c>ArenaPresenter.ConsumeEvents()</c> 的同一个循环前（一行，见交付回报的接线清单）。
        /// </summary>
        public static void Observe(IReadOnlyList<WorldEvent> events)
        {
            if (events == null) return;
            for (int i = 0; i < events.Count; i++)
            {
                SfxId id;
                if (!Map(events[i], out id)) continue;
                Sfx.Play(id);
            }
        }

        /// <summary>
        /// 单条事件的音效映射：返回 false = 这条事件不出声（AI 的事 / 非反馈类事件）。
        /// 单独暴露出来是为了能离线断言（不需要 AudioSource / 不需要 Play）。
        /// </summary>
        public static bool Map(WorldEvent e, out SfxId id)
        {
            switch (e.Kind)
            {
                case WorldEventKind.Food:
                    id = SfxId.PlayerPellet;
                    return e.Own;
                case WorldEventKind.BigFood:
                    id = SfxId.PlayerGoldPellet;
                    return e.Own;
                case WorldEventKind.Pickup:
                    id = SfxId.Pickup;
                    return e.Own;
                case WorldEventKind.Death:
                    id = SfxId.Death;
                    return e.Own;
                case WorldEventKind.Kill:
                    // 世界层只在"玩家吃掉别人"时发这条（Own 恒为 true），音色与原版一致：金果那记"啵"
                    id = SfxId.EatBig;
                    return e.Own;
                default:
                    id = SfxId.UiClick;
                    return false;
            }
        }

        /// <summary>
        /// 最后 10 秒的秒针：每跨过一整秒响一声 <see cref="SfxId.Countdown"/>。
        /// 每帧调一次即可（暂停时世界时间不动 → 秒数不变 → 不会重复响）。
        /// </summary>
        public static void TickCountdown(float timeLeftSec)
        {
            if (timeLeftSec <= 0f || timeLeftSec > CountdownWindowSec)
            {
                _lastCountdownSecond = int.MinValue;
                return;
            }
            int second = Mathf.CeilToInt(timeLeftSec);
            if (second == _lastCountdownSecond) return;
            _lastCountdownSecond = second;
            Sfx.Play(SfxId.Countdown);
        }

        /// <summary>重开一局 / 离开对局时复位秒针（防止下一局从 10 秒处"接着"响）。</summary>
        public static void ResetCountdown()
        {
            _lastCountdownSecond = int.MinValue;
        }
    }
}
