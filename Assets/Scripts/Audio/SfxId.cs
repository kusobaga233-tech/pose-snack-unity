namespace PoseSnake.Audio
{
    /// <summary>
    /// 一个音效的 id（纯数据，不依赖 UnityEngine：离线断言 / 文档可以直接引用）。
    /// 玩法职责：把「听什么」从「怎么合成」里分出来 —— 表现层只 <c>Sfx.Play(SfxId.Xxx)</c>；
    /// 波形参数全部在 <see cref="SfxSynth"/>，播放器 / 静音开关在 <see cref="Sfx"/>。
    /// **枚举顺序 = 播放器缓存槽的下标**，新增音效请往后加（插队会让缓存槽与日志口径错位）。
    /// </summary>
    public enum SfxId
    {
        /// <summary>
        /// 吃普通食物：三角波 440 → 1144 Hz（0.10s 指数上滑）+ 0.16s 带通噪声爆破，
        /// 音量 0.22 峰值，整段 0.24s（原版 fx.js <c>Sfx.eat(false)</c>）。
        /// </summary>
        Eat = 0,

        /// <summary>
        /// 金果：三角波 300 → 780 Hz + 更响的噪声（0.30，带通 1400Hz），音量 0.34 峰值，整段 0.24s
        /// （原版 fx.js <c>Sfx.eat(true)</c>：金果是**更低更响**，不是更高 —— 以原版代码为准，见 SfxSynth 注释）。
        /// </summary>
        EatBig = 1,

        /// <summary>
        /// 死亡：锯齿波 240 → 48 Hz 指数下坠（0.75s），音量 0.25 峰值，0.85s 归零、整段 0.90s
        /// （原版 fx.js <c>Sfx.die()</c>）。
        /// </summary>
        Death = 2,

        /// <summary>
        /// 拾取道具：两个三角波上滑短音，520 Hz 与 780 Hz（间隔 0.085s，各自 520→×1.7 / 0.11s），
        /// 音量 0.22 峰值，整段 0.305s（原版 fx.js <c>Sfx.powerup()</c>）。
        /// </summary>
        Pickup = 3,

        /// <summary>遥控器 / 鼠标确认：三角波 660 → 990 Hz，音量 0.11 峰值，整段 0.07s（很轻，原版没有，按 UI 口径新写）。</summary>
        UiClick = 4,

        /// <summary>遥控器 / 鼠标移动焦点：三角波 500 → 560 Hz，音量 0.055 峰值，整段 0.045s（比确认更轻）。</summary>
        UiMove = 5,

        /// <summary>最后 10 秒的每秒一声：三角波 880 Hz，音量 0.16 峰值，整段 0.14s（原版只有一次提示，这里按需求做成秒针）。</summary>
        Countdown = 6,

        /// <summary>实际玩家吃豆与金果专用；共享同一个原创音效。</summary>
        PlayerPellet = 7,
        PlayerGoldPellet = 8,

        Count = 9
    }
}
