using System;
using System.Collections.Generic;
using UnityEngine;
using PoseSnake.Config;

namespace PoseSnake.Core
{
    /// <summary>
    /// 碰撞裁决：墙 → 自撞 → 头撞头 → 撞别人躯干，顺序与判定式逐条照搬 game.js 的 resolveCollisions。
    /// 玩法职责：每帧运动之后调一次 Resolve，它当场判定生死（调用 ISnake.Kill）并把每次死亡打包成 CollisionEvent；
    /// 散落食物 / 击杀收益 / 飘字 / 特效全部留给世界层按事件顺序结算 —— 本类不成长、不加击杀数、不碰表现。
    /// 玩家与 AI 走同一套判定：唯一的差别只剩自撞扫描的起点（玩家第 9 节 / AI 第 12 节）。
    ///
    /// **自撞免死**（手感修订，2026-11 起玩家与 AI 同一口径）：撞自己身体不再致死 —— 判定照跑
    ///（重叠信息从 Resolve 的 selfHits 参数交给世界层做边沿诊断），但不 Kill、不 ClampToWorld、
    /// 不产出 CollisionEvent、不记死亡，对玩法零副作用。扫描起点不变：玩家第 9 节、AI 第 12 节
    /// （GameConfig.Ai.SelfHit.Skip 只管"从第几节起扫"，与免不免死无关）。
    ///
    /// **撞墙判定线 = WallPad + 1.12r**（2026-11 手感修订）：头心到世界边界的距离 ≤ 这条线就算撞墙 ——
    /// 也就是"头的**边缘**贴到墙面"= 死，判定圈与画面上的头一样大，身体不参与。
    /// 这条线只从 <see cref="WallMargin"/> 派生；Snake.HitWall / Snake.ClampToWorld 也只读它，
    /// 别处不许再写一遍 1.12。
    ///
    /// **玩家撞墙默认免死**（设置开关「撞墙即死」，**默认关 = 不死**；2026-11 由「默认会死」改成不死）：
    /// 开关关着时玩家撞墙不致死 —— 头当场 ClampToWorld 贴住上面那条线（WallPad + 1.12r，保留本帧切向位移
    /// = 沿墙滑行），不 Kill、不产出 CollisionEvent、不记死亡 / 击杀 / 掉落；AI 完全不受这个开关影响，
    /// 撞墙照旧致死（墙只给玩家开免死；自撞则是两边都免死）。
    /// 老存档里的「会死」必须靠设置版本迁移清掉（<see cref="MigrateSettingsIfNeeded"/>，ver &lt; 2 → 强制 0）。
    ///
    /// **判定半径 = 视觉半径**（2026-11 手感修订，本类最重要的一条）：
    /// 以前三处判定都比画面小很多 —— 自撞 0.62r / AI 0.45r、撞别人躯干只有对方半径的 0.78、
    /// 头撞头 1.025(ra+rb)。现在全部改由**视觉半径**派生，只留一个边界容差
    /// GameConfig.Collide.HitTolerance(0.95)：
    ///   · 撞别人躯干 = 1.12ra + rb      （1.12 = 蛇头视觉放大，见 HeadRadiusMul）
    ///   · 头撞头     = 1.12ra + 1.12rb
    ///   · 自撞       = r                （只算身体半径，理由见 SelfHitRadius）
    /// 难度影响（改这一条就会变的东西，别当它是纯视觉修正）：
    ///   · 撞躯干判定距离 17.2 → 44.3（r=22 时 2.58 倍）：贴身穿过、逼对手撞身体都难得多，
    ///     玩家的"容错走廊"从 17 单位变成 44 单位，一局死亡数会明显上升，围杀更容易成立；
    ///   · 头撞头 45.1 → 46.8（+4%）：几乎没有手感变化（旧值本来就接近两圆相切）；
    ///   · AI 自撞 9.9 → 20.9（2.1 倍）：AI 更容易咬到自己 —— 对局更短、AI 平均长度更低，
    ///     Ai.SelfAvoid 那三项标定（162 / 66 / 1.77，目标"自撞占 AI 死亡 30%"）不再成立，需要重跑 diag 重标。
    /// </summary>
    public static class CollisionRules
    {
        /// <summary>
        /// 自撞从第 9 节开始扫（前 8 节必然贴着头，算进去等于刚出生就死）。
        /// 玩家 / AI 共用同一个起点；AI 例外从第 12 节起（GameConfig.Ai.SelfHit.Skip，只保留"擦边不死"的宽容）。
        /// 9 不在 config.js 里 —— 原型是 snake.js hitSelf(skip = 9) 的默认参数。
        /// </summary>
        public const int PlayerSelfHitSkip = 9;

        /// <summary>撞别人躯干从第 2 节开始扫（第 1 节基本都落在对方头部判定圈里）。</summary>
        public const int BodyHitSkip = 2;

        private static readonly Vector2[] EmptyBody = new Vector2[0];

        // ------------------------------------------------------------------
        // 玩家撞墙致死开关（PlayerPrefs.poseSnakeWallLethal）+ 设置版本迁移
        // ------------------------------------------------------------------

        /// <summary>
        /// 「撞墙即死」的存档键：1 = 会死，0 = 只是贴住墙；**缺键 = 0 = 不死**（默认值，2026-11 起）。
        /// </summary>
        public const string WallLethalPrefKey = "poseSnakeWallLethal";

        /// <summary>
        /// 设置版本号存档键（2026-11 新增）。装过旧版、没写过这个键的存档按 0 处理 → 走一次迁移；
        /// 迁移后写 <see cref="SettingsVer"/>，之后玩家再改设置就按自己的选择走，不会再被迁移覆盖。
        /// </summary>
        public const string SettingsVerPrefKey = "poseSnakeSettingsVer";

        /// <summary>
        /// 本次设置迁移的版本号：<b>2</b> = 「撞墙即死」的默认值从会死改成不死。
        /// （1 = 引入这个开关时的隐含版本，从来没有写过键。）
        /// </summary>
        public const int SettingsVer = 2;

        /// <summary>
        /// 存档读写的最小接口：真机实现就是 <see cref="PlayerPrefs"/>。
        /// 抽出来只为一件事 —— PlayerPrefs 是原生绑定，离线断言（mono + Assembly-CSharp.dll）里调不到，
        /// 而「老存档里存着 1 必须被迁成 0」这条正好只能用内存档验证（tools/wall-self-assert）。
        /// </summary>
        public interface IWallLethalStore
        {
            int GetInt(string key, int defaultValue);
            void SetInt(string key, int value);
            void Save();
        }

        /// <summary>真机存档源：原样转给 PlayerPrefs。</summary>
        private sealed class PlayerPrefsWallLethalStore : IWallLethalStore
        {
            public int GetInt(string key, int defaultValue) { return PlayerPrefs.GetInt(key, defaultValue); }
            public void SetInt(string key, int value) { PlayerPrefs.SetInt(key, value); }
            public void Save() { PlayerPrefs.Save(); }
        }

        /// <summary>当前存档源（离线断言会临时换成内存档，见 <see cref="SetWallLethalStoreForTest"/>）。</summary>
        private static IWallLethalStore _store = new PlayerPrefsWallLethalStore();

        /// <summary>开关缓存：-1 = 还没读过存档；0 / 1 = 已载入的值。</summary>
        private static int _wallLethal = -1;

        /// <summary>迁移是否已经跑过（进程内只跑一次；存档键本身是唯一真相源，重复跑也不会改错）。</summary>
        private static bool _settingsMigrated;

        /// <summary>
        /// 玩家撞墙是否致死（**默认 false = 不死**：撞墙只是贴住墙内沿沿墙滑行）。
        /// 只作用于玩家：AI 撞墙恒走致死分支（墙这条免死只给玩家开；自撞才是玩家与 AI 都免）。
        /// 首次读取时先跑一次设置迁移（见 <see cref="MigrateSettingsIfNeeded"/>），再从存档载入并缓存；
        /// 设置面板写 setter 后**下一帧**裁决即生效，不需要重开一局。
        /// </summary>
        public static bool PlayerWallLethal
        {
            get
            {
                if (_wallLethal < 0)
                {
                    MigrateSettingsIfNeeded();   // 老存档（ver < 2）先把键强制写成 0，再读
                    try { _wallLethal = _store.GetInt(WallLethalPrefKey, 0) != 0 ? 1 : 0; }
                    catch (Exception) { _wallLethal = 0; }   // 存档不可用 → 出厂默认（不死）
                }
                return _wallLethal != 0;
            }
            set
            {
                int next = value ? 1 : 0;
                _wallLethal = next;
                try
                {
                    // 玩家显式选择 = 设置已是最新版本：顺手写 ver，之后任何迁移都不会再覆盖它
                    _store.SetInt(WallLethalPrefKey, next);
                    _store.SetInt(SettingsVerPrefKey, SettingsVer);
                    _store.Save();
                    Debug.Log("[Wall] 玩家撞墙即死=" + (value ? "开（撞墙死）" : "关（贴墙不死）")
                        + " · 存档键 PlayerPrefs." + WallLethalPrefKey + " · 设置版本 " + SettingsVer);
                }
                catch (Exception e)
                {
                    Debug.Log("[Wall] 玩家撞墙即死=" + (value ? "开（撞墙死）" : "关（贴墙不死）")
                        + " · 存档写入失败（" + e.GetType().Name + "），本局内存值仍生效");
                }
            }
        }

        /// <summary>
        /// 设置版本迁移（幂等；进程内最多跑一次）。**为什么必须做**：测试时在设备上把
        /// poseSnakeWallLethal 写过 1（= 会死），只改「缺键默认值」对已装设备完全无效 ——
        /// 键还在、读出来还是 1。所以启动读档时按版本号清一次：
        ///   · ver &lt; 2（老存档没有这个键，按 0 算）→ 强制 poseSnakeWallLethal = 0，ver 写 2；
        ///   · ver ≥ 2 → 什么都不做，保留玩家自己的选择。
        /// 由 <see cref="PlayerWallLethal"/> 首次读取自动触发（设置面板 Build 就会读，早于 BootFlow 构造），
        /// BootFlow 的启动读档处再显式调一次（幂等，见 BootFlow 构造）。
        /// </summary>
        public static void MigrateSettingsIfNeeded()
        {
            if (_settingsMigrated) return;
            _settingsMigrated = true;
            try
            {
                int ver = _store.GetInt(SettingsVerPrefKey, 0);
                if (ver >= SettingsVer) return;
                _store.SetInt(WallLethalPrefKey, 0);
                _store.SetInt(SettingsVerPrefKey, SettingsVer);
                _store.Save();
                _wallLethal = 0;   // 已载入 / 即将载入的缓存都同步成迁移结果
                Debug.Log("[Wall] 设置迁移 v" + ver + " → v" + SettingsVer
                    + "：撞墙即死已重置为关（默认不死），老存档里的 1 已清掉");
            }
            catch (Exception e)
            {
                Debug.Log("[Wall] 设置迁移跳过（存档不可用：" + e.GetType().Name + "）");
            }
        }

        /// <summary>
        /// 离线断言 / 回放专用：只写内存值，**不读也不写存档**
        ///（纯 C# 断言用 UnityStubs 编译，里面没有真实的 PlayerPrefs 运行时）。
        /// </summary>
        public static void SetPlayerWallLethalForTest(bool lethal)
        {
            _wallLethal = lethal ? 1 : 0;
        }

        /// <summary>
        /// 离线断言专用：换掉存档源并清掉「已读过 / 已迁移」缓存（传 null = 回到真实 PlayerPrefs）。
        /// 迁移用例要在同一进程里模拟多次「首次启动」，所以必须能重置这两项进程内状态。
        /// </summary>
        public static void SetWallLethalStoreForTest(IWallLethalStore store)
        {
            _store = store != null ? store : new PlayerPrefsWallLethalStore();
            _wallLethal = -1;
            _settingsMigrated = false;
        }

        // ------------------------------------------------------------------
        // 入口
        // ------------------------------------------------------------------

        /// <summary>
        /// 裁决一帧的全部碰撞。events 会被先清空再按发生顺序填充（世界层复用同一个 List，避免每帧分配）。
        /// 复活倒计时用 GameConfig 的玩家 / AI 值；需要别的时长用下面那个重载。
        /// </summary>
        public static void Resolve(IReadOnlyList<ISnake> snakes, List<CollisionEvent> events)
        {
            Resolve(snakes, events, GameConfig.Player.RespawnDelay, GameConfig.Ai.RespawnDelay, null);
        }

        /// <summary>同 Resolve，但显式指定复活倒计时（离线统计 / 自动化用例用）。</summary>
        public static void Resolve(
            IReadOnlyList<ISnake> snakes,
            List<CollisionEvent> events,
            float playerRespawnSec,
            float aiRespawnSec)
        {
            Resolve(snakes, events, playerRespawnSec, aiRespawnSec, null);
        }

        /// <summary>
        /// 同 Resolve，并把「自撞被免死的蛇」填进 selfHits（null = 不收集，行为与 4 参重载完全一致）。
        /// 玩家与 AI 都会进（自撞两边都免死）；免死路径本身不产出任何事件，
        /// 世界层只拿它做边沿诊断（见 GameWorld.ReportSelfHits）。
        /// </summary>
        public static void Resolve(
            IReadOnlyList<ISnake> snakes,
            List<CollisionEvent> events,
            float playerRespawnSec,
            float aiRespawnSec,
            List<ISnake> selfHits)
        {
            Resolve(snakes, events, playerRespawnSec, aiRespawnSec, selfHits, null);
        }

        /// <summary>
        /// 同 Resolve（5 参），额外收集「撞墙被免死的玩家」：
        ///   · selfHits：自撞被免死的（玩家与 AI 都可能是，见 <see cref="HitSelf(ISnake)"/>）；
        ///   · playerWallHugs：玩家撞墙被免死、头已贴到 WallPad + 1.12r 判定线的（<see cref="PlayerWallLethal"/> 关掉时才可能非空）。
        /// 两条免死路径都不产出 CollisionEvent、不记死亡；null = 不收集，玩法行为完全一致。
        /// </summary>
        public static void Resolve(
            IReadOnlyList<ISnake> snakes,
            List<CollisionEvent> events,
            float playerRespawnSec,
            float aiRespawnSec,
            List<ISnake> selfHits,
            List<ISnake> playerWallHugs)
        {
            if (snakes == null || events == null) return;
            events.Clear();
            if (selfHits != null) selfHits.Clear();
            if (playerWallHugs != null) playerWallHugs.Clear();

            ResolveWallAndSelf(snakes, events, playerRespawnSec, aiRespawnSec, selfHits, playerWallHugs);
            ResolveHeadOn(snakes, events, playerRespawnSec, aiRespawnSec);
            ResolveBodyHit(snakes, events, playerRespawnSec, aiRespawnSec);
        }

        // ------------------------------------------------------------------
        // 判定量：全部只从这里出，别处不许再写一遍 1.12 / 0.95 / 9 / 0.78 / 2.05
        // ------------------------------------------------------------------

        /// <summary>
        /// 蛇头的**视觉**半径 = 身体半径 × HeadRadiusMul(1.12)。
        /// 渲染层画蛇头用的正是同一个派生量（GameConfig.SnakeHeadRadius），所以它就是判定该用的那一圈。
        /// </summary>
        public static float HeadRadius(ISnake snake)
        {
            return snake == null ? 0f : snake.Radius * GameConfig.HeadRadiusMul;
        }

        /// <summary>
        /// 撞墙判定线：头心到世界边界的距离 = GameConfig.Snake.WallPad + 头视觉半径（1.12r）。
        /// 语义：头的**边缘**贴到墙面就算撞墙 —— 判定圈与画面上那颗头一样大，身体不参与。
        /// 为什么要 +1.12r 而不是只留 WallPad：WallPad 是"墙体内沿"这条视觉线，头心走到那里时
        /// 半个头已经埋进墙里了。加上头半径，头边缘贴墙的那一帧才是死线，视觉与判定一致。
        /// 数值：r=22（16 节）→ 34.6；r=44（120 节满额加粗）→ 59.3。
        /// 这条线是**唯一**派生点：Snake.HitWall（判死）与 Snake.ClampToWorld（免死时贴墙）
        /// 都读它，不许各自再算一遍（1.12 只从 GameConfig.HeadRadiusMul 来）。
        /// </summary>
        public static float WallMargin(ISnake snake)
        {
            if (snake == null) return GameConfig.Snake.WallPad;
            return GameConfig.Snake.WallPad + HeadRadius(snake);
        }

        /// <summary>
        /// 头撞头的判定距离 = 两个蛇头的视觉半径之和 × HitTolerance(0.95)。
        /// 新旧对照：旧 (ra+rb)×0.5×2.05 = 1.025(ra+rb)，新 1.12×0.95(ra+rb) = 1.064(ra+rb) —— 只放大 4%，
        /// 因为旧值本来就接近"两个头相切"，这次改动对头撞头的手感几乎没有影响。
        /// </summary>
        public static float HeadOnRadius(ISnake a, ISnake b)
        {
            if (a == null || b == null) return 0f;
            return (HeadRadius(a) + HeadRadius(b)) * GameConfig.Collide.HitTolerance;
        }

        /// <summary>
        /// 头撞别人躯干的判定距离 = **撞的人的头半径 + 对方的身体半径**，再 × HitTolerance(0.95)。
        /// 为什么是"我的头 + 对方身体"而不是"双方身体半径之和"：这里移动的只有头，撞进去的也是头，
        /// 头比身体粗 12%（画面上就是如此），按头算才是"看起来多粗、判定就多粗"。
        /// 新旧对照（r=22）：旧 22×0.78 = 17.2 → 新 (24.64 + 22)×0.95 = 44.3，2.58 倍。
        /// </summary>
        public static float BodyHitRadius(ISnake attacker, ISnake other)
        {
            if (attacker == null || other == null) return 0f;
            return (HeadRadius(attacker) + other.Radius) * GameConfig.Collide.HitTolerance;
        }

        /// <summary>
        /// 自撞的判定距离 = 自己的身体半径 × HitTolerance(0.95)。
        /// 口径（为什么不是 1.12r + r）：自撞量的是"蛇头**中心** vs 身体第 k 节**中心**"的距离，
        /// 半径只取身体那一圈 r —— 蛇头那 12% 的放大在这里不计入，等价于把蛇头当成一个点，
        /// 在半径 = 视觉身体半径的管道里穿行。选择依据：
        ///   · 自撞对玩家与 AI **都不致死**（见 ResolveWallAndSelf），这条判定现在只服务诊断；
        ///   · 若按 1.12r + r（46.6）判，AI 满舵绕圈（最小转弯半径 77）时几乎每一帧都在自撞重叠，
        ///     诊断日志会被同一条航线刷满，"咬到自己"这个信号就没法读了；
        ///   · 取 r 把自撞阈值定在 0.95r = 20.9：擦到身体内侧才记一次重叠，与"边缘蹭到"的直觉一致。
        /// 要改成严格视觉相切只差一行：把返回值换成 (HeadRadius(snake) + snake.Radius) * HitTolerance。
        /// </summary>
        public static float SelfHitRadius(ISnake snake)
        {
            return snake == null ? 0f : snake.Radius * GameConfig.Collide.HitTolerance;
        }

        /// <summary>自撞扫描起点：玩家 9，AI 12（GameConfig.Ai.SelfHit.Skip，只保留"从更靠后的节开始扫"的宽容）。</summary>
        public static int SelfHitSkip(ISnake snake)
        {
            if (snake == null) return PlayerSelfHitSkip;
            return snake.IsPlayer ? PlayerSelfHitSkip : GameConfig.Ai.SelfHit.Skip;
        }

        /// <summary>
        /// 自撞判定半径倍率（× 自身身体半径）。玩家与 AI 现在**同一个值** = HitTolerance(0.95)。
        /// AI 的 0.45（GameConfig.Ai.SelfHit.RadiusMul）已停用：它与"判定 = 视觉"直接冲突（9.9 = 身体半径的 45%），
        /// 保留那个配置项只是为了让 AiConfig 不用改（AI 侧仍只用 SelfHit.Skip）。
        /// </summary>
        public static float SelfHitRadiusMul(ISnake snake)
        {
            return GameConfig.Collide.HitTolerance;
        }

        /// <summary>按蛇的身份（玩家 / AI）取规则的自撞判定。</summary>
        public static bool HitSelf(ISnake snake)
        {
            if (snake == null) return false;
            return HitSelf(snake, SelfHitSkip(snake), SelfHitRadiusMul(snake));
        }

        /// <summary>
        /// 自撞判定：头 vs 第 skip 节起的每一节，距离平方 &lt; (Radius × radiusMul)²。
        /// 半径按当前节数取（越长越粗），与视觉、头撞头、撞身共用同一条曲线；
        /// 正式玩法走无参重载（skip / 0.95 都从本类常量出），带参重载只给离线用例用。
        /// </summary>
        public static bool HitSelf(ISnake snake, int skip, float radiusMul)
        {
            if (snake == null) return false;
            int n = snake.Length;
            if (n <= 1) return false;

            Vector2 h = snake.Head;
            float r = snake.Radius * radiusMul;
            float r2 = r * r;
            // skip = 0 会让"头 vs 头"恒成立，这里兜到 1（正常调用只有 9 / 12）
            int from = skip < 1 ? 1 : skip;
            for (int i = from; i < n; i++)
            {
                Vector2 p = snake.GetSegment(i);
                if (MathUtil.Dist2(h.x, h.y, p.x, p.y) < r2) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------
        // 阶段 1：墙 + 自撞
        // ------------------------------------------------------------------

        /// <summary>
        /// 头撞墙 / 头撞自己身体 → 死，无凶手。
        /// 免疫期（复活无敌 / 吞并后 500ms / 静止保护）内完全不参与致死判定。
        /// **自撞免死**（玩家与 AI 同一口径）：只自撞（没同时撞墙）的蛇不进死亡流程 —— 判定照跑、
        /// 结果写进 selfHits，但不 ClampToWorld、不 Kill、不产出 CollisionEvent、不记死亡。
        /// **玩家撞墙可免死**（开关 <see cref="PlayerWallLethal"/>，**默认 false = 不死**；老存档由迁移清成 0）：
        /// 开关关着时墙也免死 —— 头当场贴回 WallPad + 1.12r 判定线（保留本帧切向位移 = 沿墙滑行），
        /// 同样不 Kill / 不出事件 / 不记死亡；被免死的玩家填进 playerWallHugs 供世界层打边沿诊断。
        /// AI 不管开关怎么设，撞墙一律走下面的致死分支（免死只给玩家开，而自撞是两边都免）。
        /// </summary>
        private static void ResolveWallAndSelf(
            IReadOnlyList<ISnake> snakes,
            List<CollisionEvent> events,
            float playerRespawnSec,
            float aiRespawnSec,
            List<ISnake> selfHits,
            List<ISnake> playerWallHugs)
        {
            for (int i = 0; i < snakes.Count; i++)
            {
                ISnake s = snakes[i];
                if (s == null || !s.Alive || s.Immune) continue;

                bool wall = s.HitWall();
                bool self = HitSelf(s);

                // 玩家撞墙免死（「撞墙即死」开关关闭时）：只夹头、不判死。
                // 为什么直接 clamp 而不是改 Snake.Update 做反射：本帧位移已经走完，越界量就是法向分量，
                // 夹回判定线等价于"去掉法向、保留切向"的贴墙滑行；不碰物理路径 = 不改已验证的运动手感。
                // ClampToWorld 现在夹的就是 WallPad + 1.12r（见 WallMargin），所以头正好停在"边缘贴墙"。
                // 夹头是这里**唯一**的副作用（诊断只读），不 Kill、不产事件、不改死亡数 / 击杀 / 掉落。
                bool settingAllowsWallHug = wall && s.IsPlayer && !PlayerWallLethal;
                if (wall && (settingAllowsWallHug || s.HasBuff(PowerupType.Shield)))
                {
                    s.ClampToWorld();
                    if (settingAllowsWallHug && playerWallHugs != null) playerWallHugs.Add(s);
                    wall = false;
                }

                if (!wall && !self) continue;

                // 自撞免死（玩家与 AI 都免）：只有"纯自撞"（没同时撞墙）才免疫。
                // 这里必须 continue 在 ClampToWorld / KillSnake 之前：免死路径不能留下任何副作用
                //（夹头会瞬移蛇头，Kill 会清空身体并按事件驱动散落 / 飘字 / 音效）。
                // 同时撞墙时仍按墙裁决（墙只对玩家可免、对 AI 恒定致死），所以判定式必须带 !wall。
                if (self && !wall)
                {
                    if (selfHits != null) selfHits.Add(s);
                    continue;
                }

                // 死亡瞬间把头收进世界内：尸体散落点、飘字、镜头都停在一个合法位置
                //（判定线在内缩量之外，所以这里通常已经是 no-op，只兜"一帧冲太远"的极端情况）
                s.ClampToWorld();
                KillSnake(events, s, null, false,
                    wall ? CollisionOutcome.Wall : CollisionOutcome.SelfHit,
                    playerRespawnSec, aiRespawnSec);
            }
        }

        // ------------------------------------------------------------------
        // 阶段 2：头撞头（按撞击角度裁决）
        // ------------------------------------------------------------------

        /// <summary>
        /// 头撞头：判定距离 = 两个蛇头的视觉半径之和 × 0.95（= 1.12ra + 1.12rb，两圆相切）。
        /// charge = 各自朝向与"指向对方"的夹角余弦：双方都 ≥ 0.55（约 57°）算正面相撞 → 长的吞并短的、等长同归于尽；
        /// 否则算侧面相撞 → 更主动地撞过去的一方死，被撞的一方记一次击杀。
        /// </summary>
        private static void ResolveHeadOn(
            IReadOnlyList<ISnake> snakes,
            List<CollisionEvent> events,
            float playerRespawnSec,
            float aiRespawnSec)
        {
            float headOnCos = GameConfig.Collide.HeadOnCos;

            for (int i = 0; i < snakes.Count; i++)
            {
                ISnake a = snakes[i];
                if (a == null || !a.Alive || a.Immune) continue;

                for (int j = i + 1; j < snakes.Count; j++)
                {
                    ISnake b = snakes[j];
                    if (b == null || !b.Alive || b.Immune) continue;
                    // 本帧内 a 可能已经被别人吃掉：原型在内层条件里重判 a.alive，这里等价地直接跳出
                    if (!a.Alive) break;

                    Vector2 ha = a.Head;
                    Vector2 hb = b.Head;
                    float headR = HeadOnRadius(a, b);
                    if (MathUtil.Dist2(ha.x, ha.y, hb.x, hb.y) > headR * headR) continue;

                    float dx = hb.x - ha.x;
                    float dy = hb.y - ha.y;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    // 两头顶在同一个点上：方向不可判，交给躯干判定去收
                    if (d < 1e-6f) continue;

                    float nx = dx / d;
                    float ny = dy / d;
                    // 1 = 正对着对方冲，0 = 横穿，-1 = 背着对方
                    float aCharge = Mathf.Cos(a.Heading) * nx + Mathf.Sin(a.Heading) * ny;
                    float bCharge = Mathf.Cos(b.Heading) * (-nx) + Mathf.Sin(b.Heading) * (-ny);

                    if (aCharge >= headOnCos && bCharge >= headOnCos)
                    {
                        // ===== 正面相撞：长度决胜 =====
                        if (a.Length == b.Length)
                        {
                            if (GameConfig.Collide.EvenLengthBothDie)
                            {
                                // 同归于尽：谁都没吃到，双方都没有凶手，不掉奖励
                                KillSnake(events, a, null, false, CollisionOutcome.HeadOnTie, playerRespawnSec, aiRespawnSec);
                                KillSnake(events, b, null, false, CollisionOutcome.HeadOnTie, playerRespawnSec, aiRespawnSec);
                            }
                            // EvenLengthBothDie = false 时视为擦身而过，两边都活着
                        }
                        else if (a.Length > b.Length)
                        {
                            ResolveSwallow(events, b, a, aCharge, bCharge, playerRespawnSec, aiRespawnSec);
                        }
                        else
                        {
                            ResolveSwallow(events, a, b, bCharge, aCharge, playerRespawnSec, aiRespawnSec);
                        }
                    }
                    else
                    {
                        // ===== 侧面相撞：主动撞人的一方死（相等时判 b 主动，与原型一致）=====
                        if (aCharge > bCharge)
                        {
                            KillSnake(events, a, b, false, CollisionOutcome.SideHit, playerRespawnSec, aiRespawnSec);
                        }
                        else
                        {
                            KillSnake(events, b, a, false, CollisionOutcome.SideHit, playerRespawnSec, aiRespawnSec);
                        }
                    }
                }
            }
        }

        private static void ResolveSwallow(List<CollisionEvent> events, ISnake victim, ISnake winner,
            float winnerCharge, float victimCharge, float playerRespawnSec, float aiRespawnSec)
        {
            // First-pass priority: an unspiked, more active attacker cannot swallow a spiked target.
            // Symmetric clashes, dual spikes, and the baseline tie branch use the original rules.
            if (winnerCharge > victimCharge + 1e-6f && victim.HasBuff(PowerupType.PoisonSpike)
                && !winner.HasBuff(PowerupType.PoisonSpike))
            {
                KillSnake(events, winner, victim, false, CollisionOutcome.PoisonSpike, playerRespawnSec, aiRespawnSec);
                return;
            }
            KillSnake(events, victim, winner, true, CollisionOutcome.HeadOnSwallow, playerRespawnSec, aiRespawnSec);
        }

        // ------------------------------------------------------------------
        // 阶段 3：头撞别人躯干
        // ------------------------------------------------------------------

        /// <summary>
        /// 头撞别人躯干 → 撞的人死，身体所属的蛇记一次击杀（这就是"逼对手撞进自己身体"的围杀口径）。
        /// 对方头部判定圈内的身体节由阶段 2 裁决，这里跳过，否则一次接触会死两次。
        /// 对方是否免疫不影响判定：免疫的蛇自己撞不死，但它的身体照样能撞死别人（原型如此）。
        /// </summary>
        private static void ResolveBodyHit(
            IReadOnlyList<ISnake> snakes,
            List<CollisionEvent> events,
            float playerRespawnSec,
            float aiRespawnSec)
        {
            for (int i = 0; i < snakes.Count; i++)
            {
                ISnake s = snakes[i];
                // Shield protects the owner as an attacker against bodies, including spiked bodies.
                if (s == null || !s.Alive || s.Immune || s.HasBuff(PowerupType.Shield)) continue;

                Vector2 h = s.Head;
                for (int j = 0; j < snakes.Count; j++)
                {
                    ISnake other = snakes[j];
                    if (other == null || ReferenceEquals(other, s) || !other.Alive) continue;

                    // 我的头已进入头撞头判定距离 → 这段关系归阶段 2 裁决，这里跳过（否则一次接触会死两次）。
                    // 必须与阶段 2 用**同一个** HeadOnRadius，否则两个阶段之间会出现一条"谁都不管"的缝。
                    float zoneR = HeadOnRadius(s, other);
                    Vector2 oh = other.Head;
                    if (MathUtil.Dist2(h.x, h.y, oh.x, oh.y) < zoneR * zoneR) continue;

                    float bodyR = BodyHitRadius(s, other);
                    float bodyR2 = bodyR * bodyR;
                    int n = other.Length;
                    bool hit = false;
                    for (int k = BodyHitSkip; k < n; k++)
                    {
                        Vector2 p = other.GetSegment(k);
                        if (MathUtil.Dist2(h.x, h.y, p.x, p.y) < bodyR2)
                        {
                            hit = true;
                            break;
                        }
                    }
                    if (!hit) continue;

                    KillSnake(events, s, other, false, CollisionOutcome.BodyHit, playerRespawnSec, aiRespawnSec);
                    // s 已死，本帧不再检查它与其余蛇的躯干关系
                    break;
                }
            }
        }

        // ------------------------------------------------------------------
        // 死亡落地
        // ------------------------------------------------------------------

        /// <summary>
        /// 判定死亡：先拷出输家的节数 / 头部 / 整条身体（Kill 会清空它们），再切换状态、记一次死亡、产出事件。
        /// 击杀后的 500ms 无敌在这里立刻挂上：它会影响同一帧后续的头撞头判定（原型也是当场挂）。
        /// 成长 / 击杀数 / 飘字属于奖励账，由世界层按事件顺序结算 —— 见 CollisionEvent 的字段说明。
        /// </summary>
        private static void KillSnake(
            List<CollisionEvent> events,
            ISnake victim,
            ISnake killer,
            bool eaten,
            CollisionOutcome outcome,
            float playerRespawnSec,
            float aiRespawnSec)
        {
            if (victim == null || !victim.Alive) return;

            int loserLen = victim.Length;
            Vector2 pos = victim.Head;
            Vector2[] body = SnapshotBody(victim);
            // 与原型一致：凶手必须活着、且不能是死者自己，才算一次击杀
            ISnake winner = (killer != null && !ReferenceEquals(killer, victim) && killer.Alive) ? killer : null;

            victim.Kill(victim.IsPlayer ? playerRespawnSec : aiRespawnSec);

            CollisionEvent evt = new CollisionEvent();
            evt.Outcome = outcome;
            evt.Victim = victim;
            evt.Killer = winner;
            evt.Eaten = eaten && winner != null;
            evt.LoserLength = loserLen;
            evt.Position = pos;
            evt.BodyPoints = body;
            events.Add(evt);

            // 死亡次数是裁决的副产品（谁死谁 +1），这里当场记账，世界层不要再加一次；
            // 击杀数不在这里加 —— 它与成长 / 收益结算绑定，属于世界层的奖励账。
            victim.Deaths++;

            if (winner != null)
            {
                // 击杀后的 500ms 无敌必须在裁决阶段挂上：它会影响同一帧后续的头撞头判定
                winner.SetImmune(GameConfig.Snake.KillReward.ImmunityMs * 0.001f);
            }
        }

        private static Vector2[] SnapshotBody(ISnake snake)
        {
            int n = snake.Length;
            if (n <= 0) return EmptyBody;
            Vector2[] pts = new Vector2[n];
            for (int i = 0; i < n; i++) pts[i] = snake.GetSegment(i);
            return pts;
        }
    }
}
