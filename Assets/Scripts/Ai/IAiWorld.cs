using System.Collections.Generic;
using PoseSnake.Config;
using PoseSnake.Core;
using UnityEngine;

namespace PoseSnake.Ai
{
    /// <summary>
    /// AI 的世界视图：Brain 决策时能读到的全部信息，世界层实现它来喂 AI。
    /// 玩法职责：把 ai.js 里 think(game, …) / findFood(game, …) 直接摸的那几个字段
    /// （snakes / foods / hazards / worldW / worldH / time / tuning）收成一个窄接口，只读、不反向写世界。
    /// 刻意保持小：AI 需要新的世界信息时先问「ai.js 真的读了吗」，不要为了顺手把整个世界塞进来。
    /// </summary>
    public interface IAiWorld
    {
        /// <summary>全部蛇（含玩家与正在复活倒计时的）。AI 自己也在里面，遍历时按引用跳过自己。</summary>
        IReadOnlyList<ISnake> Snakes { get; }

        /// <summary>场上食物（食物池的只读视图）。AI 用 Id 认身份（结构体不能按引用比较）。</summary>
        IReadOnlyList<FoodEntry> Foods { get; }

        /// <summary>
        /// 场上道具。ai.js 的决策完全不读道具（AI 抢道具是拾取规则，不是 Brain），
        /// 这里保留只是为了让「世界视图」语义完整、后续扩展不必改接口。
        /// </summary>
        IReadOnlyList<PowerupEntry> Powerups { get; }

        /// <summary>
        /// 危险点表：所有活蛇身体的采样点（原型每 2 节取一个，含头部），世界层每帧重建。
        /// 类型是 Core 的 HazardPoint（M3 原先的 AiHazardPoint 已并入它，见 docs/WORLD_NOTES.md）。
        /// </summary>
        IReadOnlyList<HazardPoint> Hazards { get; }

        /// <summary>世界宽（= GameConfig.World.Width，对应 ai.js 的 game.worldW）。</summary>
        float Width { get; }

        /// <summary>世界高（对应 ai.js 的 game.worldH）。</summary>
        float Height { get; }

        /// <summary>累计模拟时间（秒，对应 game.time）。Brain 的所有计时都用它，不用真实时间 / 帧计数。</summary>
        float Time { get; }

        /// <summary>本帧手感参数快照（对应 game.tuning）。Tuning 是结构体，按值取一份，面板改不到这一帧。</summary>
        Tuning Tune { get; }

        /// <summary>
        /// 某条蛇的当前速度（世界像素/秒）。ISnake 冻结时没有速度字段，而 ai.js 有两处必须读它：
        /// 防绕圈累计路程（s.speed × dt）与拦截点预判（other.speed × leadSec）。
        /// 世界层用具体 Snake.Speed 实现；蛇已死亡 / 取不到时返回 0 即可（Brain 会退回 BaseSpeed）。
        /// </summary>
        float SpeedOf(ISnake snake);
    }
}
