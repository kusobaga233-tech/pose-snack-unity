using System;
using UnityEngine;

namespace PoseSnake.Core
{
    /// <summary>
    /// 段位表（2026-11-26 用户拍板「方案 A」：6 阶、阈值不变，只把 6 个名字换成蛇 / 神蛇）。
    /// 小小蛇 0 / 赤链蛇 500 / 王蛇 1500 / 巴蛇 4000 / 相柳 9000 / 烛龙 18000。
    /// 玩法职责：只回答"多少分 = 哪一段"与"这一段的准入线 / 下一段门槛是多少"，
    /// 不含任何玩法规则（保底、晋级由 <see cref="DemonScore"/> 判）；纯 C#，可离线断言。
    /// </summary>
    public static class DemonTier
    {
        /// <summary>段位数量。</summary>
        public const int Count = 6;

        /// <summary>最高段位下标（烛龙）。</summary>
        public const int Top = Count - 1;

        /// <summary>段位名（下标即段位号，0 = 小小蛇）。</summary>
        public static readonly string[] Names = { "小小蛇", "赤链蛇", "王蛇", "巴蛇", "相柳", "烛龙" };

        /// <summary>每段的准入分（= 达到该段所需的最低分；下标 0 恒为 0）。</summary>
        public static readonly int[] Thresholds = { 0, 500, 1500, 4000, 9000, 18000 };

        /// <summary>把任意整数夹成合法段位号（0..Top）。</summary>
        public static int Clamp(int tier)
        {
            if (tier < 0) return 0;
            if (tier > Top) return Top;
            return tier;
        }

        /// <summary>分数 → 段位号（不含"到达过最高段位"的保底，那条在 <see cref="DemonScore"/> 里合成）。</summary>
        public static int OfPoints(int points)
        {
            for (int i = Top; i > 0; i--)
            {
                if (points >= Thresholds[i]) return i;
            }
            return 0;
        }

        /// <summary>段位号 → 段位名（越界自动夹）；缺名兜底为最末段，绝不会返回空串。</summary>
        public static string NameOf(int tier)
        {
            return Names[Clamp(tier)];
        }

        /// <summary>段位号 → 该段准入分。</summary>
        public static int ThresholdOf(int tier)
        {
            return Thresholds[Clamp(tier)];
        }

        /// <summary>段位号 → 下一段准入分；最高段（烛龙）没有下一段，返回 -1。</summary>
        public static int NextThresholdOf(int tier)
        {
            int t = Clamp(tier);
            if (t >= Top) return -1;
            return Thresholds[t + 1];
        }
    }

    /// <summary>
    /// 大魔王模式的跨局进度（存档的那 5 个 int）。
    /// 玩法职责：只装"跨局"的量 —— 分数 / 到达过的最高段位 / 连胜 / 计分局数 / 存档版本；
    /// 本局的名次与六维读数不进这里（见 <see cref="DemonRoundInput"/>）。
    /// </summary>
    public sealed class DemonProfile
    {
        /// <summary>当前分数（≥ 0）。</summary>
        public int Points;

        /// <summary>到达过的最高段位（只升不降；段位 = max(按分数派生, 它)）。</summary>
        public int TierBest;

        /// <summary>连续第一名场次（跨局；未拿第 1 名即清零）。</summary>
        public int Streak;

        /// <summary>累计计分局数（只有真正记账的局才 +1）。</summary>
        public int Games;

        /// <summary>存档版本（<see cref="DemonSave.CurrentVer"/>；0 = 没有版本字段的旧档）。</summary>
        public int Ver;

        /// <summary>空档（新玩家：0 分 / 小小蛇 / 无连胜 / 0 局）。</summary>
        public DemonProfile()
        {
        }

        /// <summary>全字段构造（离线断言直接摆一份存档用）。</summary>
        public DemonProfile(int points, int tierBest, int streak, int games, int ver)
        {
            Points = points;
            TierBest = tierBest;
            Streak = streak;
            Games = games;
            Ver = ver;
        }

        /// <summary>当前段位 = max(按分数派生, 到达过的最高段位) —— 段位保底的唯一算法。</summary>
        public int Tier
        {
            get
            {
                int derived = DemonTier.OfPoints(Points);
                int best = DemonTier.Clamp(TierBest);
                return derived > best ? derived : best;
            }
        }

        /// <summary>深拷贝（写盘前算"下一份存档"时用，绝不改调用方手里那份）。</summary>
        public DemonProfile Clone()
        {
            return new DemonProfile(Points, TierBest, Streak, Games, Ver);
        }
    }

    /// <summary>
    /// 大魔王存档的读写口（形态与 <see cref="IBestLengthStore"/> 一致：Load / Save 各认一把键）。
    /// 玩法职责：把"存哪儿"从计分里抽出去 —— 正式运行用 PlayerPrefs（<see cref="PlayerPrefsDemonStore"/>），
    /// 离线断言用 <see cref="MemoryDemonStore"/>；Flush 是"5 个键写完统一落盘"的那一次。
    /// </summary>
    public interface IDemonStore
    {
        /// <summary>读一个键；没有存档返回 0。</summary>
        int Load(string key);

        /// <summary>写一个键（只改内存 / 平台缓存，不保证立刻落盘）。</summary>
        void Save(string key, int value);

        /// <summary>把本局写的全部键落盘（每局结算只调一次）。</summary>
        void Flush();
    }

    /// <summary>
    /// 内存版存档（离线断言 / 没有 PlayerPrefs 的环境用）：与 PlayerPrefs 版同语义，只活在进程里。
    /// </summary>
    public sealed class MemoryDemonStore : IDemonStore
    {
        private readonly System.Collections.Generic.Dictionary<string, int> _values =
            new System.Collections.Generic.Dictionary<string, int>(8);

        /// <summary>Flush 被调用的次数（断言"每局只写一次盘"用）。</summary>
        public int Flushes { get; private set; }

        /// <summary>已经写过的键数。</summary>
        public int Count { get { return _values.Count; } }

        public int Load(string key)
        {
            int v;
            return key != null && _values.TryGetValue(key, out v) ? v : 0;
        }

        public void Save(string key, int value)
        {
            if (key == null) return;
            _values[key] = value;
        }

        public void Flush()
        {
            Flushes++;
        }

        /// <summary>某个键是否写过（断言 5 个键齐全用）。</summary>
        public bool Has(string key)
        {
            return key != null && _values.ContainsKey(key);
        }
    }

    /// <summary>
    /// 大魔王存档的键形态与读写规则（**按「账号 + 角色」分槽**，见 docs/IDENTITY_AND_SAVE_DESIGN.md）。
    /// 玩法职责：定死键形态、定死"读出来的脏数据怎么自愈"、定死"一局只落一次盘"、定死旧档迁移的一次性。
    ///
    /// 键形态（用户 2026-11-26 拍板）：
    /// <code>
    /// poseSnakeDemon.&lt;accountId&gt;.&lt;userId&gt;.Points   / TierBest / Streak / Games / Ver
    /// </code>
    /// 例：<c>poseSnakeDemon.a123.1001.Points</c>。**key = 角色 userId，不是座位号、不是账号** ——
    /// 同一个角色换座位不丢档，两个人（两个 userId）也不会互相污染。
    ///
    /// 旧档（5 个全局键 <see cref="PointsKey"/>…）：只作为**迁移源**保留，产品路径不再写它们；
    /// 迁移在「账号 + 至少一个角色就绪」时做一次（<see cref="MigrateLegacy"/>），迁完写
    /// <see cref="MigratedKey"/> = 1，**绝不允许写进游客槽**（游客只写进程内存，见 <see cref="DemonStore"/>）。
    ///
    /// 纯 C#：不直接碰 PlayerPrefs（实现留给注入的 <see cref="IDemonStore"/>），所以能离线断言。
    /// </summary>
    public static class DemonSave
    {
        /// <summary>新档键的公共前缀（完整键 = <c>poseSnakeDemon.&lt;accountId&gt;.&lt;userId&gt;.&lt;field&gt;</c>）。</summary>
        public const string Prefix = "poseSnakeDemon";

        /// <summary>作用域（<c>&lt;accountId&gt;.&lt;userId&gt;</c>）与字段名之间的分隔符。</summary>
        public const string ScopeSeparator = ".";

        /// <summary>旧档：当前分数（**只作为迁移源**，产品路径不再写它）。</summary>
        public const string PointsKey = "poseSnakeDemonPoints";

        /// <summary>旧档：到达过的最高段位（只读一次，见 <see cref="MigrateLegacy"/>）。</summary>
        public const string TierBestKey = "poseSnakeDemonTierBest";

        /// <summary>旧档：连续第一名场次。</summary>
        public const string StreakKey = "poseSnakeDemonStreak";

        /// <summary>旧档：累计计分局数。</summary>
        public const string GamesKey = "poseSnakeDemonGames";

        /// <summary>旧档：存档版本（0 / 缺键 = 本版本之前的旧档，读出来按 0 分处理）。</summary>
        public const string VerKey = "poseSnakeDemonVer";

        /// <summary>
        /// 旧档迁移标记：写过 1 之后**永不**再迁移（幂等，一次）。
        /// 注意它**不带** <see cref="Prefix"/> 的点号形态，所以「注册表里没有任何 <c>poseSnakeDemon.*</c>」这条
        /// 验收读数不会被它污染。
        /// </summary>
        public const string MigratedKey = "poseSnakeDemonMigrated";

        /// <summary>新档字段名：当前分数。</summary>
        public const string FieldPoints = "Points";

        /// <summary>新档字段名：到达过的最高段位。</summary>
        public const string FieldTierBest = "TierBest";

        /// <summary>新档字段名：连续第一名场次。</summary>
        public const string FieldStreak = "Streak";

        /// <summary>新档字段名：累计计分局数。</summary>
        public const string FieldGames = "Games";

        /// <summary>新档字段名：存档版本。</summary>
        public const string FieldVer = "Ver";

        /// <summary>本版本写进去的存档版本。</summary>
        public const int CurrentVer = 1;

        /// <summary>
        /// 角色槽 → 存档作用域：<c>&lt;accountId&gt;.&lt;userId&gt;</c>（例 <c>a123.1001</c>）。
        /// accountId 为空 / userId ≤ 0 时返回 null（= 没有可写的角色槽，调用方必须走游客内存档）。
        /// </summary>
        public static string ScopeOf(string accountId, long userId)
        {
            if (string.IsNullOrEmpty(accountId)) return null;
            if (userId <= 0L) return null;
            return accountId + ScopeSeparator
                + userId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>作用域 + 字段名 → 完整键（<c>poseSnakeDemon.a123.1001.Points</c>）；作用域为空返回 null。</summary>
        public static string KeyOf(string scope, string field)
        {
            if (string.IsNullOrEmpty(scope) || string.IsNullOrEmpty(field)) return null;
            return Prefix + ScopeSeparator + scope + ScopeSeparator + field;
        }

        /// <summary>
        /// 读一份**角色槽**存档（scope = <see cref="ScopeOf"/> 的结果）。
        /// 缺键 / 脏数据一律自愈，永不抛、永不返回 null；scope 为空 → 空档（绝不回退去读旧全局键，
        /// 那样会让换账号后的第一局读到别人的档）。
        /// </summary>
        public static DemonProfile LoadScope(IDemonStore store, string scope)
        {
            if (store == null || string.IsNullOrEmpty(scope)) return new DemonProfile();
            return LoadKeys(store,
                KeyOf(scope, FieldPoints), KeyOf(scope, FieldTierBest), KeyOf(scope, FieldStreak),
                KeyOf(scope, FieldGames), KeyOf(scope, FieldVer));
        }

        /// <summary>
        /// 写一份**角色槽**存档：5 个键逐个写 → 统一 Flush（<b>每局结算只调一次</b>，绝不每帧写盘）。
        /// scope 为空时**什么都不写**（游客绝不能落盘）。
        /// </summary>
        public static void SaveScope(IDemonStore store, string scope, DemonProfile profile)
        {
            if (store == null || profile == null || string.IsNullOrEmpty(scope)) return;
            SaveKeys(store,
                KeyOf(scope, FieldPoints), KeyOf(scope, FieldTierBest), KeyOf(scope, FieldStreak),
                KeyOf(scope, FieldGames), KeyOf(scope, FieldVer), profile);
        }

        /// <summary>
        /// 读一份**旧档**存档（5 个全局键；迁移与离线断言用）。
        /// 自愈规则：分 / 连胜 / 局数 &lt; 0 夹到 0；段位号夹到 0..5；
        /// <see cref="DemonProfile.TierBest"/> 至少等于"当前分数所在段位"（删掉过键 / 老档也能自愈）。
        /// </summary>
        public static DemonProfile Load(IDemonStore store)
        {
            if (store == null) return new DemonProfile();
            return LoadKeys(store, PointsKey, TierBestKey, StreakKey, GamesKey, VerKey);
        }

        /// <summary>写一份**旧档**存档（5 个全局键；只有离线断言 / 迁移工具会用到）。</summary>
        public static void Save(IDemonStore store, DemonProfile profile)
        {
            if (store == null || profile == null) return;
            SaveKeys(store, PointsKey, TierBestKey, StreakKey, GamesKey, VerKey, profile);
        }

        /// <summary>旧档里到底有没有数据（5 个键全 0 / 全缺 = 没有）。</summary>
        public static bool HasLegacyData(IDemonStore store)
        {
            if (store == null) return false;
            return store.Load(PointsKey) != 0 || store.Load(TierBestKey) != 0
                || store.Load(StreakKey) != 0 || store.Load(GamesKey) != 0
                || store.Load(VerKey) != 0;
        }

        /// <summary>旧档是否已经迁移过（<see cref="MigratedKey"/> 非 0）。</summary>
        public static bool IsMigrated(IDemonStore store)
        {
            return store != null && store.Load(MigratedKey) != 0;
        }

        /// <summary>
        /// 旧档迁移（幂等，一生只做一次）：把 5 个全局键迁到 <paramref name="targetScope"/>
        /// （= 当前账号的第一个角色），然后写 <see cref="MigratedKey"/> = 1。
        /// 返回 true = 这一次真的走了迁移动作（无论有没有旧数据，标记都写了）。
        /// <paramref name="targetScope"/> 为空（游客 / 未登录 / 账号没有角色）时**什么都不写，连标记也不写** ——
        /// 等下一次账号 + 角色就绪再迁，绝不把旧档落进游客槽。
        /// </summary>
        public static bool MigrateLegacy(IDemonStore store, string targetScope)
        {
            string detail;
            return MigrateLegacy(store, targetScope, out detail);
        }

        /// <summary>同 <see cref="MigrateLegacy(IDemonStore,string)"/>，<paramref name="detail"/> 给出日志用的一行读数。</summary>
        public static bool MigrateLegacy(IDemonStore store, string targetScope, out string detail)
        {
            detail = string.Empty;
            if (store == null)
            {
                detail = "没有存档实现";
                return false;
            }
            if (IsMigrated(store))
            {
                detail = "已迁移过（" + MigratedKey + "=1）";
                return false;
            }
            if (string.IsNullOrEmpty(targetScope))
            {
                detail = "没有角色槽（游客 / 未登录 / 账号无角色）→ 不迁移、不写标记";
                return false;
            }

            DemonProfile legacy = Load(store);
            bool hasAny = HasLegacyData(store);

            // 先落标记再写槽：即使写槽中途断电，也只会"少迁一次"，不会每次进游戏都重写一遍
            store.Save(MigratedKey, 1);
            if (hasAny)
            {
                SaveScope(store, targetScope, legacy);      // 内部带一次 Flush
                detail = "旧档 " + legacy.Points + " 分 / " + legacy.Games + " 局 → " + targetScope;
            }
            else
            {
                store.Flush();
                detail = "没有旧档数据，只写迁移标记";
            }
            return true;
        }

        /// <summary>按 5 个具体键读（自愈规则见 <see cref="Load"/>）。</summary>
        private static DemonProfile LoadKeys(IDemonStore store, string pointsKey, string tierBestKey,
            string streakKey, string gamesKey, string verKey)
        {
            DemonProfile p = new DemonProfile();
            p.Points = NotNegative(store.Load(pointsKey));
            p.TierBest = DemonTier.Clamp(store.Load(tierBestKey));
            p.Streak = NotNegative(store.Load(streakKey));
            p.Games = NotNegative(store.Load(gamesKey));
            p.Ver = store.Load(verKey);

            // 自愈：段位保底 = "到达过的最高段位"，而"到达过"至少包含"现在分数所在的段位"。
            int derived = DemonTier.OfPoints(p.Points);
            if (derived > p.TierBest) p.TierBest = derived;
            return p;
        }

        /// <summary>按 5 个具体键写（写进去的值先夹成合法值；版本号恒为本版本）。</summary>
        private static void SaveKeys(IDemonStore store, string pointsKey, string tierBestKey,
            string streakKey, string gamesKey, string verKey, DemonProfile profile)
        {
            store.Save(pointsKey, NotNegative(profile.Points));
            store.Save(tierBestKey, DemonTier.Clamp(profile.TierBest));
            store.Save(streakKey, NotNegative(profile.Streak));
            store.Save(gamesKey, NotNegative(profile.Games));
            store.Save(verKey, profile.Ver > CurrentVer ? profile.Ver : CurrentVer);
            store.Flush();
        }

        private static int NotNegative(int value)
        {
            return value < 0 ? 0 : value;
        }
    }

    /// <summary>
    /// 大魔王存档的**按座位分槽**读写口（<see cref="BootFlow"/> 每局结算按座位各调一次；
    /// 「角色段位」榜按角色读 —— 都只走 <see cref="LoadFor"/> / <see cref="SaveFor"/>，谁也不自己拼键）。
    ///
    /// 三条硬规则（用户 2026-11-26 拍板，见 docs/SESSION_HANDOFF.md）：
    ///   ① **角色**：写 <c>PlayerPrefs</c> 的 <c>poseSnakeDemon.&lt;accountId&gt;.&lt;userId&gt;.&lt;field&gt;</c>；
    ///   ② **游客**：只写进程内存 <c>Dictionary&lt;int seat, DemonProfile&gt;</c>，**绝不写 PlayerPrefs**，
    ///      进程退出即清零（"不转正"，不做继承入口）；
    ///   ③ **旧档迁移**：账号 + 至少一个角色就绪时迁到该账号的**第一个角色**，迁完打标记，只做一次；游客态不迁移。
    /// </summary>
    public static class DemonStore
    {
        /// <summary>日志前缀（真机 logcat / 编辑器控制台按它搜）。</summary>
        public const string LogTag = "[DemonStore] ";

        /// <summary>真正落盘的实现（正式运行 = <see cref="PlayerPrefsDemonStore"/>；离线断言 = 内存 / 注册表实现）。</summary>
        private static IDemonStore _disk;

        /// <summary>游客档：座位 → 一份只活在本进程的存档（**永不落盘**）。</summary>
        private static readonly System.Collections.Generic.Dictionary<int, DemonProfile> _guest =
            new System.Collections.Generic.Dictionary<int, DemonProfile>(IdentityService.MaxSeats);

        /// <summary>座位 → 角色槽作用域（null = 游客）；由 <see cref="SyncSeat"/> 按身份重绑。</summary>
        private static readonly string[] _scopes = new string[IdentityService.MaxSeats];

        /// <summary>座位当前绑的账号段 / userId（每帧比对用；**不为每帧拼字符串**，避免每秒上百次小分配）。</summary>
        private static readonly string[] _scopeAccounts = new string[IdentityService.MaxSeats];
        private static readonly long[] _scopeUsers = new long[IdentityService.MaxSeats];

        /// <summary>本进程是否已经尝试过旧档迁移（成功或"已迁移过"都算，避免每帧读盘）。</summary>
        private static bool _legacyDone;

        /// <summary>
        /// 绑定落盘实现（<see cref="BootFlow"/> 构造时调一次）。
        /// 只绑定实现，**不绑定身份** —— 身份随时会变（登录 / 换角色），座位槽由 <see cref="SyncSeat"/> 跟着改。
        /// </summary>
        public static void Bind(IDemonStore disk)
        {
            _disk = disk;
        }

        /// <summary>
        /// 绑定的落盘实现（<see cref="CloudSaveRuntime"/> 读它把本地槽拼成云存档 blob；没绑 = null）。
        /// 只读：换实现只能走 <see cref="Bind"/>。
        /// </summary>
        public static IDemonStore Disk
        {
            get { return _disk; }
        }

        /// <summary>清空全部运行时状态（换账号 / 离线断言模拟"重启进程"用：游客档必须一起消失）。</summary>
        public static void Reset()
        {
            _disk = null;
            _guest.Clear();
            for (int i = 0; i < _scopes.Length; i++)
            {
                _scopes[i] = null;
                _scopeAccounts[i] = null;
                _scopeUsers[i] = 0L;
            }
            _legacyDone = false;
        }

        /// <summary>这个座位现在是不是游客档（true = 只写内存，退出即清零）。</summary>
        public static bool IsGuestSeat(int seat)
        {
            return ScopeOf(seat) == null;
        }

        /// <summary>这个座位当前的存档作用域（<c>a123.1001</c>）；游客 / 越界 = null。</summary>
        public static string ScopeOf(int seat)
        {
            if (seat < 0 || seat >= _scopes.Length) return null;
            return _scopes[seat];
        }

        /// <summary>
        /// 读某个座位的存档：角色槽 → 按 <c>poseSnakeDemon.&lt;acct&gt;.&lt;userId&gt;.*</c> 读盘；
        /// 游客 → 只读进程里的 <see cref="_guest"/>（没有就是空档）。永不抛、永不返回 null。
        /// </summary>
        public static DemonProfile LoadFor(int seat)
        {
            if (seat < 0 || seat >= _scopes.Length) return new DemonProfile();
            string scope = _scopes[seat];
            if (scope == null)
            {
                DemonProfile cached;
                if (_guest.TryGetValue(seat, out cached) && cached != null) return cached.Clone();
                return new DemonProfile();
            }
            return DemonSave.LoadScope(_disk, scope);
        }

        /// <summary>
        /// 写某个座位的存档：角色槽 → 5 个键 + 一次 Flush；游客 → **只写 <see cref="_guest"/>，一个键都不碰**。
        /// 存进来的对象先深拷贝（调用方手里的那份不会被后续改动影响）。
        /// **角色槽**在写盘前先通知 <see cref="CloudSaveRuntime"/>：记一次本地时间戳 + 置脏（它随后按 1.8s 防抖上云；
        /// 顺序不能反 —— 时间戳只 SetInt，靠 <see cref="DemonSave.SaveScope"/> 里那次 Flush 一起落盘）。
        /// </summary>
        public static void SaveFor(int seat, DemonProfile profile)
        {
            if (profile == null) return;
            if (seat < 0 || seat >= _scopes.Length) return;
            string scope = _scopes[seat];
            if (scope == null)
            {
                _guest[seat] = profile.Clone();
                return;
            }
            CloudSaveRuntime.NotifyLocalWrite(scope, profile);
            DemonSave.SaveScope(_disk, scope, profile);
        }

        /// <summary>
        /// 按 <see cref="IdentityService"/> 的当前身份重绑一个座位的槽（角色 → 该 userId 的槽；游客 → 内存槽）。
        /// 只有真的换了身份才返回 true 并打一行日志：
        /// <c>[DemonStore] P1 存档槽 = a123.1001（小明(userId=1001)）· 读到 0 分 / 小小蛇 / 0 局</c>。
        /// </summary>
        public static bool SyncSeat(int seat)
        {
            if (seat < 0 || seat >= _scopes.Length) return false;
            RoleRef role = IdentityService.RoleOf(seat);
            string account = role == null ? null : IdentityService.Current.AccountId;
            long userId = role != null ? role.UserId : 0L;
            if (_scopeAccounts[seat] == account && _scopeUsers[seat] == userId) return false;

            _scopeAccounts[seat] = account;
            _scopeUsers[seat] = userId;
            string want = (account == null || userId <= 0L) ? null : DemonSave.ScopeOf(account, userId);
            _scopes[seat] = want;
            DemonProfile profile = LoadFor(seat);
            if (want == null)
            {
                Debug.Log(LogTag + "P" + (seat + 1) + " 存档槽 = 游客（内存档）· 读到 " + profile.Points + " 分");
            }
            else
            {
                Debug.Log(LogTag + "P" + (seat + 1) + " 存档槽 = " + want + "（" + role + "）· 读到 "
                    + profile.Points + " 分 / " + DemonTier.NameOf(profile.Tier) + " / " + profile.Games + " 局");
            }
            return true;
        }

        /// <summary>两个座位都重绑一次（每帧调；没有变化时只是一次字符串比较）。返回 true = 有座位换了身份。</summary>
        public static bool SyncSeats()
        {
            bool any = false;
            for (int i = 0; i < IdentityService.MaxSeats; i++)
            {
                if (SyncSeat(i)) any = true;
            }
            return any;
        }

        /// <summary>
        /// 一个座位的完整结算（<see cref="BootFlow"/> 双人局对 seat 0 / 1 各调一次，**唯一的计分入口**）：
        /// 读该座位自己的存档 → <see cref="DemonScore.Evaluate"/> → 计分才写回该座位自己的槽。
        /// 双人时两个座位各自排名 / 各自六维 / 各自 Δ / 各自段位 / 各自连胜，各写各槽，互不影响。
        /// </summary>
        public static DemonRoundScore SettleFor(int seat, RoundResult result, string mode,
            float elapsedSec, float roundSec)
        {
            DemonRoundInput input;
            return SettleFor(seat, result, mode, elapsedSec, roundSec, out input);
        }

        /// <summary>
        /// 同 <see cref="SettleFor(int,RoundResult,string,float,float)"/>，并把本局读数（名次 / 长度 / 死亡 /
        /// 高速 / 道具 / 吞并）带出来 —— 结算日志要打全六维，不能为了打日志再算一遍。
        /// </summary>
        public static DemonRoundScore SettleFor(int seat, RoundResult result, string mode,
            float elapsedSec, float roundSec, out DemonRoundInput input)
        {
            input = DemonScore.InputForSeat(result, seat, mode, elapsedSec, roundSec);
            DemonProfile before = LoadFor(seat);
            DemonRoundScore score = DemonScore.Evaluate(input, before);
            if (score.Scored) SaveFor(seat, score.NextProfile());
            LogSettle(seat, mode, score, input, elapsedSec, roundSec);
            return score;
        }

        /// <summary>
        /// 一个座位一行结算日志（**唯一的结算日志点**，每局每座位恰好一行）：
        /// 不计分 → 写原因与「分数 / 段位 / 连胜不动」；计分 → 打全六维 + Δ + 新旧分 / 段位 / 连胜 + **该座位的存档键**。
        /// 双人局就是两行、两个不同的槽键 —— 验收双人各算各的依据。
        /// </summary>
        private static void LogSettle(int seat, string mode, DemonRoundScore score, DemonRoundInput input,
            float elapsedSec, float roundSec)
        {
            string scope = ScopeOf(seat);
            RoleRef role = IdentityService.RoleOf(seat);
            string who = "P" + (seat + 1) + (scope == null ? "（游客·内存档）" : "（角色 " + role + "）");

            if (!score.Scored)
            {
                Debug.Log("[Demon] " + who + " 本局不计分（模式="
                    + (mode == GameWorld.ModeDemon ? "大魔王" : "普通")
                    + " 有效时长=" + elapsedSec.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "s/"
                    + roundSec.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "s"
                    + " 原因=" + (string.IsNullOrEmpty(score.NoScoreReason) ? "模式不符 / 该座位没有真人" : score.NoScoreReason)
                    + "）· 分数 / 段位 / 连胜不动 · 连胜保持 " + score.StreakBefore);
                return;
            }

            Debug.Log("[Demon] " + who + " 结算：名次=" + score.Rank + "(" + score.RankPoints + ")"
                + " 长度=" + input.Length + "(" + score.LengthPoints + ")"
                + " 死亡=" + input.Deaths + "(" + score.DeathsPoints + ")"
                + " 高速=" + input.HighSpeedSec.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "s(" + score.HighSpeedPoints + ")"
                + " 连胜=" + score.StreakAfter + "连(" + score.StreakPoints + ")"
                + " 道具=" + input.Pickups + "(" + score.PickupPoints + ")"
                + " 吞=" + input.Swallows + "(" + score.SwallowPoints + ")"
                + " · 行为分=" + score.BehaviorPoints + " + 名次分=" + score.RankPoints
                + " → Δ=" + (score.Delta >= 0 ? "+" : "") + score.Delta
                + " · " + score.TierNameBefore + " " + score.PointsBefore + " → " + score.PointsAfter
                + (score.FloorApplied ? "（保底生效：夹在最高段准入线）" : "")
                + " · 段位=" + score.TierNameAfter + (score.Promoted ? "（晋级）" : "")
                + " 连胜=" + score.StreakBefore + "→" + score.StreakAfter
                + " 局数=" + score.GamesAfter
                + " · 槽=" + (scope == null
                    ? "内存档 P" + (seat + 1)
                    : DemonSave.KeyOf(scope, DemonSave.FieldPoints)));
        }

        /// <summary>
        /// 旧档迁移（每帧可调，真正的动作只做一次）：账号 + 至少一个角色就绪时，
        /// 把 5 个旧全局键迁到**该账号的第一个角色**槽，迁完写 <see cref="DemonSave.MigratedKey"/> = 1。
        /// 游客 / 未登录 / 账号没有角色 → **什么都不做、连标记都不写**（等角色就绪再迁）。
        /// </summary>
        public static bool MigrateLegacyOnce()
        {
            if (_legacyDone || _disk == null) return false;

            Identity account = IdentityService.Current;
            RoleRef[] roles = IdentityService.Roles;
            if (account == null || account.IsGuest || roles == null || roles.Length == 0) return false;

            RoleRef first = roles[0];
            if (first == null) return false;
            string scope = DemonSave.ScopeOf(account.AccountId, first.UserId);
            if (string.IsNullOrEmpty(scope)) return false;

            _legacyDone = true;
            DemonProfile legacy = DemonSave.Load(_disk);
            string detail;
            bool done = DemonSave.MigrateLegacy(_disk, scope, out detail);
            if (done)
            {
                Debug.Log(LogTag + "旧档迁移 → 角色 " + first + "：points=" + legacy.Points + " · " + detail);
            }
            else
            {
                Debug.Log(LogTag + "旧档迁移跳过：" + detail);
            }
            return done;
        }
    }


    /// <summary>
    /// 一局大魔王结算的**输入**（本局读数 + 这一局算不算数）。
    /// 玩法职责：把"算分要用到的 6 个数"与"跨局状态（连胜 / 分数）"分开 —— 跨局状态在 <see cref="DemonProfile"/> 里，
    /// 本结构只装本局：名次 / 结算长度 / 死亡次数 / 伸手高速秒数 / 道具数 / 正面吞并数 + 是否计分。
    /// </summary>
    public struct DemonRoundInput
    {
        /// <summary>
        /// **模式条件**是否满足（大魔王 = true；普通模式 = false）。**人数不再是判据**：
        /// 双人局两个座位各自计分（游客座位也算，只是写内存档）。
        /// 注意：这不是最终裁决 —— 最终是否计分还要过时长门槛，合成在 <see cref="DemonScore.Evaluate"/> 里做
        /// （这里只回答"这个模式有没有资格计分"）。
        /// </summary>
        public bool Scored;

        /// <summary>本局有效时长（秒）：世界在 Playing 里按真实时间累积的秒数（暂停 / 结算后不再增长）。</summary>
        public float ElapsedSec;

        /// <summary>
        /// 本局时长（秒）：标准 120s（编辑器自测覆盖时按覆盖值）；≤0 / 未知 = 不做时长门槛。
        /// 门槛判据见 <see cref="DemonScore.MinPlayedFraction"/>。
        /// </summary>
        public float RoundSec;

        /// <summary>名次（1~8；越界由 <see cref="DemonScore"/> 夹）。</summary>
        public int Rank;

        /// <summary>结算长度（结束瞬间的节数，死亡期间记 0 —— 与排行榜同一口径）。</summary>
        public int Length;

        /// <summary>本局死亡次数。</summary>
        public int Deaths;

        /// <summary>本局"伸手保持高速"的累计秒数（每帧 distN ≥ 0.75 就 += dt，见 <see cref="DemonScore.HighSpeedDistN"/>）。</summary>
        public float HighSpeedSec;

        /// <summary>本局拾取道具数量（吃豆不算）。</summary>
        public int Pickups;

        /// <summary>本局正面吞并次数（头撞头、长的吃掉短的；侧撞 / 围杀不算）。</summary>
        public int Swallows;
    }

    /// <summary>
    /// 一局大魔王结算的**输出**（结算页与写盘都只读它）。
    /// 玩法职责：把"名次分 + 六维明细 + 行为分 + Δ + 新旧分数 / 段位 / 连胜"一次算完并留档，
    /// 让 UI 只负责把字段拼成一行字，绝不在 UI 里重算公式。
    /// </summary>
    public sealed class DemonRoundScore
    {
        /// <summary>这一局是否计分（false 时下面所有分数都是 0、分数 / 段位 / 连胜一律不动）。</summary>
        public bool Scored;

        /// <summary>
        /// 本局是否**只因时长不足**而不计分（有效时长 &lt; 本局时长 × <see cref="DemonScore.MinPlayedFraction"/>）。
        /// 结算页据此写「大魔王 · 本局不计分（时长不足）」而不是笼统的「本局不计分」。
        /// </summary>
        public bool TimeShort;

        /// <summary>不计分的原因（Scored = false 时有值）：<see cref="DemonScore.ReasonTimeShort"/> 或空（模式 / 快照不满足）。</summary>
        public string NoScoreReason;

        /// <summary>本局名次（1~8）。</summary>
        public int Rank;

        /// <summary>名次分：+50 / +30 / +20 / 0 / −10 / −20 / −30 / −50。</summary>
        public int RankPoints;

        /// <summary>结算长度维（30 分档）。</summary>
        public int LengthPoints;

        /// <summary>死亡次数维（20 分档）。</summary>
        public int DeathsPoints;

        /// <summary>伸手高速维（10 分档）。</summary>
        public int HighSpeedPoints;

        /// <summary>连续第一名维（20 分档；首胜不给分）。</summary>
        public int StreakPoints;

        /// <summary>获取道具维（5 分档）。</summary>
        public int PickupPoints;

        /// <summary>正面吞食维（15 分档）。</summary>
        public int SwallowPoints;

        /// <summary>行为分 = 六维之和（0~100，实际下限 15：长度维最低档）。</summary>
        public int BehaviorPoints;

        /// <summary>本局得分 Δ = 名次分 + 行为分（−35 ~ +150）。</summary>
        public int Delta;

        /// <summary>结算前的分数。</summary>
        public int PointsBefore;

        /// <summary>结算后的分数（已含 max(0,…) 与段位保底夹取）。</summary>
        public int PointsAfter;

        /// <summary>实际生效的分数变化（= PointsAfter − PointsBefore；保底夹住时为 0）。</summary>
        public int DeltaApplied;

        /// <summary>结算前的段位（= max(按旧分派生, 旧最高段)）。</summary>
        public int TierBefore;

        /// <summary>结算后的段位（= max(按新分派生, 新最高段)）。</summary>
        public int TierAfter;

        /// <summary>结算前的"到达过的最高段位"。</summary>
        public int TierBestBefore;

        /// <summary>结算后的"到达过的最高段位"（只升不降）。</summary>
        public int TierBestAfter;

        /// <summary>本局是否晋级（段位号变大）。</summary>
        public bool Promoted;

        /// <summary>保底是否生效（输局被夹在最高段准入线上；此时结算页只写「±0 · 已保底」）。</summary>
        public bool FloorApplied;

        /// <summary>结算前的连胜。</summary>
        public int StreakBefore;

        /// <summary>结算后的连胜（本局第 1 名 → +1，否则清零；不计分局原样不动）。</summary>
        public int StreakAfter;

        /// <summary>结算前的计分局数。</summary>
        public int GamesBefore;

        /// <summary>结算后的计分局数（计分局 +1，不计分局不动）。</summary>
        public int GamesAfter;

        /// <summary>结算前段位名（「小小蛇」…「烛龙」）。</summary>
        public string TierNameBefore { get { return DemonTier.NameOf(TierBefore); } }

        /// <summary>结算后段位名。</summary>
        public string TierNameAfter { get { return DemonTier.NameOf(TierAfter); } }

        /// <summary>按本局结果写出的"下一份存档"（不计分时 = 原样，Version 为 0 由写盘口补）。</summary>
        public DemonProfile NextProfile()
        {
            return new DemonProfile(PointsAfter, TierBestAfter, StreakAfter, GamesAfter, DemonSave.CurrentVer);
        }
    }

    /// <summary>
    /// 大魔王模式的计分与段位（v1）：**唯一的公式实现**，纯 C#、无 Unity 依赖、可离线断言。
    /// 玩法职责：吃一份 <see cref="DemonRoundInput"/> + 一份 <see cref="DemonProfile"/>，输出
    /// <see cref="DemonRoundScore"/>（名次分 / 六维明细 / 行为分 / Δ / 新分 / 新段位 / 是否晋级）。
    ///
    /// 最终口径（用户已拍板，**不要再改公式**）：
    /// <code>
    /// 本局得分 Δ = 名次分 + 局内行为分                        （无任何系数、无段位差、无取整）
    /// 名次分（1~8 名）: +50 / +30 / +20 / 0 / −10 / −20 / −30 / −50
    /// 局内行为分（0~100，六维）：
    ///   结算长度 30 : ≥200→30 | [150,200)→25 | [100,150)→20 | &lt;100→15
    ///   死亡次数 20 : 0→20 | 1~2→10 | ≥3→0
    ///   伸手高速 10 : ≥60s→10 | [30,60)→5 | &lt;30→0
    ///   连续第一 20 : 1连→0 | 2连→5 | 3连→10 | 4连→15 | ≥5连→20   （首胜不给分）
    ///   获取道具  5 : [0,5)→0 | ≥5→5
    ///   正面吞食 15 : 0→0 | 1→5 | 2→10 | ≥3→15
    /// Δ ∈ [−35, +150]（行为分最低 15 + 名次 −50 = −35；最高 100 + 50 = 150）
    /// 新分 = max(0, 旧分 + Δ)
    /// 段位保底：到达过的最高段位不会掉；保底分：输局最多掉回「最高段位」的准入线（不是当前段位准入线）
    /// 段位 = max(按分数派生, 已到达最高段位)
    /// 满级星级（只在最高段「烛龙」）：stars = clamp(floor((分数 − 18000) / 1000), 0, 50)，每 5 星压成 1 个高级形象
    /// </code>
    /// 只有大魔王模式计分（<see cref="ShouldScore"/>）：**与人数无关** —— 双人局两个座位各自计分
    /// （游客座位写内存档，角色座位写各自的 userId 槽），普通模式不计分。
    /// **时长门槛**（<see cref="MinPlayedFraction"/>）：模式合格了也要打满一半时长，否则整局不计分、原因「时长不足」——
    /// 防止开局几秒就撞死的局靠名次分刷分。门槛只由 <see cref="Evaluate"/> 一处判，UI / 日志都读 <see cref="DemonRoundScore.TimeShort"/>。
    /// </summary>
    public static class DemonScore
    {
        /// <summary>
        /// 时长门槛：本局有效时长必须 ≥ 本局时长 × 这个比例（0.5 = 一半），否则整局不计分（原因「时长不足」）。
        /// 120s 的局 = 打满 60s 才计分。
        /// </summary>
        public const float MinPlayedFraction = 0.5f;

        /// <summary>不计分原因：时长不足（<see cref="MinPlayedFraction"/> 门槛没过）。结算页与日志共用这一串。</summary>
        public const string ReasonTimeShort = "时长不足";

        /// <summary>
        /// 「伸手保持高速」的判定阈值：归一化伸展距离 distN ≥ 0.75（= 默认满速距离）。
        /// **写死成计分常量，绝不读玩家的起速 / 满速滑杆**：否则同一套动作会因滑杆不同而得分不同。
        /// </summary>
        public const float HighSpeedDistN = 0.75f;

        /// <summary>行为分下限（长度维最低档 15 + 其余五维最低档 0）。</summary>
        public const int BehaviorMin = 15;

        /// <summary>行为分上限（30+20+10+20+5+15）。</summary>
        public const int BehaviorMax = 100;

        /// <summary>单局 Δ 下限（行为分 15 + 名次分 −50）。</summary>
        public const int DeltaMin = -35;

        /// <summary>单局 Δ 上限（行为分 100 + 名次分 +50）。</summary>
        public const int DeltaMax = 150;

        /// <summary>名次分表下标 0 = 第 1 名；合计恒为 −10。</summary>
        public static readonly int[] RankPointTable = { 50, 30, 20, 0, -10, -20, -30, -50 };

        // ------------------------------------------------------------------
        // 满级星级（只在最高段「烛龙」启用；用户 2026-11-26 拍板）
        //   stars = clamp(floor((points − 18000) / 1000), 0, 50)       每 1000 分一颗，最多 50 颗
        //   展示压缩：每 5 星合成 1 个「高级形象」，余数用小星          例 7 星 = 1 大 + 2 小
        //   **不新增存档键**：星级全部由分数派生（旧档 TierBest 仍是 0~5，无需迁移）
        // ------------------------------------------------------------------

        /// <summary>一颗星要多少分（1000）。</summary>
        public const int StarStep = 1000;

        /// <summary>星级上限（50 颗）。</summary>
        public const int StarMax = 50;

        /// <summary>几颗小星合成一个「高级形象」（5 颗 = 1 个高级形象，省展示空间）。</summary>
        public const int StarPerGrand = 5;

        /// <summary>
        /// 星级的起始分 = 最高段位（烛龙）的准入线（18000；跟随段位表，绝不另写一个数）。
        /// </summary>
        public static int StarFromPoints
        {
            get { return DemonTier.ThresholdOf(DemonTier.Top); }
        }

        /// <summary>
        /// 分数 → 星数：<c>clamp(floor((points − 18000) / 1000), 0, 50)</c>。
        /// 18000 → 0；18999 → 0；19000 → 1；21400 → 3；68000 → 50；70000 → 仍 50（封顶）。
        /// 负数 / 未满级一律 0（floor 对非负整数就是整除）。
        /// </summary>
        public static int Stars(int points)
        {
            int from = StarFromPoints;
            if (points < from) return 0;
            int stars = (points - from) / StarStep;
            if (stars < 0) return 0;
            return stars > StarMax ? StarMax : stars;
        }

        /// <summary>星数 → 高级形象个数（每 5 星 1 个；越界自动夹到 0..50）。例：7 → 1；50 → 10；4 → 0。</summary>
        public static int GrandStars(int stars)
        {
            return ClampStars(stars) / StarPerGrand;
        }

        /// <summary>星数 → 剩余小星个数（0~4）。例：7 → 2；50 → 0；4 → 4。</summary>
        public static int RemainderStars(int stars)
        {
            return ClampStars(stars) % StarPerGrand;
        }

        /// <summary>
        /// 当前这一颗星的进度 0~1000（满级进度条用）：<c>(points − 18000) % 1000</c>；
        /// 未满级 → 0；已经封顶 50 星 → 1000（进度条满格，不再往前推）。
        /// </summary>
        public static int StarProgress(int points)
        {
            if (Stars(points) >= StarMax) return StarStep;
            int from = StarFromPoints;
            if (points <= from) return 0;
            return (points - from) % StarStep;
        }

        /// <summary>星数夹到 0..50（<see cref="GrandStars"/> / <see cref="RemainderStars"/> 的唯一夹取口）。</summary>
        private static int ClampStars(int stars)
        {
            if (stars < 0) return 0;
            return stars > StarMax ? StarMax : stars;
        }

        /// <summary>本帧 distN 是否算"高速"（GameWorld 每帧拿它决定要不要给玩家蛇累加 dt）。</summary>
        public static bool CountsHighSpeed(float distN)
        {
            // NaN 一律不算（!(NaN >= x) = true）
            return distN >= HighSpeedDistN;
        }

        /// <summary>名次分（1~8 名；越界夹到 1 / 8）。</summary>
        public static int RankPoints(int rank)
        {
            int r = rank < 1 ? 1 : (rank > 8 ? 8 : rank);
            return RankPointTable[r - 1];
        }

        /// <summary>结算长度维：≥200→30 | [150,200)→25 | [100,150)→20 | &lt;100→15。</summary>
        public static int LengthPoints(int length)
        {
            if (length >= 200) return 30;
            if (length >= 150) return 25;
            if (length >= 100) return 20;
            return 15;
        }

        /// <summary>死亡次数维：0→20 | 1~2→10 | ≥3→0。</summary>
        public static int DeathsPoints(int deaths)
        {
            if (deaths <= 0) return 20;
            if (deaths <= 2) return 10;
            return 0;
        }

        /// <summary>伸手高速维：≥60s→10 | [30,60)→5 | &lt;30→0（NaN / 负数按 0）。</summary>
        public static int HighSpeedPoints(float seconds)
        {
            if (!(seconds > 0f)) return 0;
            if (seconds >= 60f) return 10;
            if (seconds >= 30f) return 5;
            return 0;
        }

        /// <summary>连续第一名维：1连→0（首胜不给分）| 2连→5 | 3连→10 | 4连→15 | ≥5连→20。</summary>
        public static int StreakPoints(int streak)
        {
            if (streak <= 1) return 0;
            if (streak >= 5) return 20;
            return (streak - 1) * 5;
        }

        /// <summary>获取道具维：[0,5)→0 | ≥5→5（0~4 个同分，有意为之）。</summary>
        public static int PickupPoints(int pickups)
        {
            return pickups >= 5 ? 5 : 0;
        }

        /// <summary>正面吞食维：0→0 | 1→5 | 2→10 | ≥3→15。</summary>
        public static int SwallowPoints(int swallows)
        {
            if (swallows <= 0) return 0;
            if (swallows >= 3) return 15;
            return swallows * 5;
        }

        /// <summary>
        /// 这个模式有没有资格计分：**只有大魔王模式**。**与人数无关** ——
        /// 双人局两个座位各自计分（用户 2026-11-26 拍板），游客座位也算（只是写内存档）。
        /// 座位级的最终裁决在 <see cref="InputForSeat"/>：该座位没有真人行时 `Scored` 会被置 false。
        /// 普通模式一律不计分（练习模式已删除，不再参与判定）。
        /// </summary>
        public static bool ShouldScore(string mode)
        {
            return mode == GameWorld.ModeDemon;
        }

        /// <summary>
        /// 旧签名（带人数）：**人数已经不再是判据**，只为兼容旧调用点保留。
        /// 新代码请用 <see cref="ShouldScore(string)"/>，或按座位走 <see cref="InputForSeat"/>。
        /// </summary>
        public static bool ShouldScore(string mode, int playerCount)
        {
            return ShouldScore(mode);
        }

        /// <summary>
        /// 旧签名（不带时长读数）= <c>ElapsedSec = 0 / RoundSec = 0</c> = **不做时长门槛**，读数取 P1。
        /// 保留它是为了离线断言（tools/demon-assert 的 T20 组仍按旧参数调用）；
        /// 产品路径（<see cref="DemonStore.SettleFor"/>）走 <see cref="InputForSeat"/>。
        /// </summary>
        public static DemonRoundInput InputFromResult(RoundResult result, int playerCount, string mode)
        {
            return InputForSeat(result, 0, mode, 0f, 0f);
        }

        /// <summary>不带时长读数（<c>ElapsedSec = 0 / RoundSec = 0</c> = 不做时长门槛）的座位版输入。</summary>
        public static DemonRoundInput InputForSeat(RoundResult result, int seat, string mode)
        {
            return InputForSeat(result, seat, mode, 0f, 0f);
        }

        /// <summary>旧签名（带时长读数）：读数固定取 P1，只为兼容旧调用点保留。</summary>
        public static DemonRoundInput InputFromResult(RoundResult result, int playerCount, string mode,
            float elapsedSec, float roundSec)
        {
            return InputForSeat(result, 0, mode, elapsedSec, roundSec);
        }

        /// <summary>
        /// 从结算快照构造**某个座位**的输入（唯一入口：<see cref="DemonStore.SettleFor"/> 双人结算按座位各建一份）。
        /// 读数来源：该座位的那一行（<see cref="RoundResult.PlayerOf"/>，0 = P1 / 1 = P2）——
        /// 名次 / 结算长度 / 死亡次数 / 正面吞并来自排行快照，伸手高速 / 道具数来自本局累计读数；
        /// 时长由调用方从本局时钟取（<c>Clock.ElapsedSec</c> / <c>Clock.DurationSec</c>），≤0 = 不做时长门槛。
        /// 没有这个座位的真人行（异常快照 / 单人局问 P2）时按不计分处理，绝不抛。
        /// </summary>
        public static DemonRoundInput InputForSeat(RoundResult result, int seat, string mode,
            float elapsedSec, float roundSec)
        {
            DemonRoundInput input = default(DemonRoundInput);
            input.Scored = ShouldScore(mode);
            // 时长读数（调用方 = BootFlow，取本局时钟：有效秒数 / 本局时长）；≤0 / NaN = 不做时长门槛
            input.ElapsedSec = elapsedSec > 0f ? elapsedSec : 0f;
            input.RoundSec = roundSec > 0f ? roundSec : 0f;

            Ranking.Row row = result != null ? result.PlayerOf(seat) : null;
            if (row == null)
            {
                input.Scored = false;
                return input;
            }

            input.Rank = row.Rank;
            input.Length = row.Length;
            input.Deaths = row.Deaths;
            input.Swallows = row.Swallows;
            input.HighSpeedSec = row.HighSpeedSec;
            input.Pickups = row.Pickups;
            return input;
        }

        /// <summary>
        /// 结算：输入本局读数 + 当前存档 → 输出完整明细（**纯函数**，不改 <paramref name="profile"/>）。
        /// 第 ⓪ 步先判时长门槛：<c>ElapsedSec &lt; RoundSec × MinPlayedFraction</c> → Scored = false、
        /// <see cref="DemonRoundScore.TimeShort"/> = true、<see cref="DemonRoundScore.NoScoreReason"/> = 「时长不足」。
        /// 顺序（与 docs/DEMON_MODE_CONSISTENCY.md §6 的不变量一致，不得重排）：
        ///   ① 连胜先结算（第 1 名 +1，否则清零）→ ② 六维 + 名次分 → Δ → ③ 新分 = max(0, 旧分 + Δ)
        ///   → ④ 输局且低于「最高段位」准入线时夹回该线（保底）→ ⑤ 段位 = max(按新分派生, 最高段位)。
        /// </summary>
        public static DemonRoundScore Evaluate(DemonRoundInput input, DemonProfile profile)
        {
            int pointsBefore = profile != null && profile.Points > 0 ? profile.Points : 0;
            int tierBestBefore = profile != null ? DemonTier.Clamp(profile.TierBest) : 0;
            int streakBefore = profile != null && profile.Streak > 0 ? profile.Streak : 0;
            int gamesBefore = profile != null && profile.Games > 0 ? profile.Games : 0;

            DemonRoundScore s = new DemonRoundScore();
            s.Rank = input.Rank;
            s.Scored = input.Scored;

            // 时长门槛：模式合格（大魔王）也要打满 RoundSec × MinPlayedFraction，否则整局不计分。
            // 只对"这一座位本来能计分"的局生效 —— 普通局 / 该座位没有真人 照旧是「本局不计分」，
            // 不会被写成「时长不足」。
            if (s.Scored && input.RoundSec > 0f && input.ElapsedSec < input.RoundSec * MinPlayedFraction)
            {
                s.Scored = false;
                s.TimeShort = true;
                s.NoScoreReason = ReasonTimeShort;
            }
            s.PointsBefore = pointsBefore;
            s.TierBestBefore = tierBestBefore;
            s.StreakBefore = streakBefore;
            s.GamesBefore = gamesBefore;
            s.TierBefore = Max(DemonTier.OfPoints(pointsBefore), tierBestBefore);

            if (!s.Scored)
            {
                // 不计分：明细全 0、Δ = 0、分数 / 段位 / 连胜 / 局数一律不动（双人同屏、普通模式、时长不足）
                s.PointsAfter = pointsBefore;
                s.TierBestAfter = tierBestBefore;
                s.TierAfter = s.TierBefore;
                s.StreakAfter = streakBefore;
                s.GamesAfter = gamesBefore;
                s.DeltaApplied = 0;
                return s;
            }

            // ① 连胜：只有本局第 1 名才 +1，其余清零（死亡不清零 —— 它是场次口径）
            s.StreakAfter = input.Rank == 1 ? streakBefore + 1 : 0;

            // ② 名次分 + 六维
            s.RankPoints = RankPoints(input.Rank);
            s.LengthPoints = LengthPoints(input.Length);
            s.DeathsPoints = DeathsPoints(input.Deaths);
            s.HighSpeedPoints = HighSpeedPoints(input.HighSpeedSec);
            s.StreakPoints = StreakPoints(s.StreakAfter);
            s.PickupPoints = PickupPoints(input.Pickups);
            s.SwallowPoints = SwallowPoints(input.Swallows);
            s.BehaviorPoints = s.LengthPoints + s.DeathsPoints + s.HighSpeedPoints
                + s.StreakPoints + s.PickupPoints + s.SwallowPoints;
            s.Delta = s.RankPoints + s.BehaviorPoints;

            // ③ 新分 = max(0, 旧分 + Δ)
            int raw = pointsBefore + s.Delta;
            int next = raw < 0 ? 0 : raw;

            // ④ 保底分：**输局**最多掉回「到达过的最高段位」的准入线（不是当前段位准入线）
            if (s.Delta < 0)
            {
                int floor = DemonTier.ThresholdOf(tierBestBefore);
                if (next < floor)
                {
                    next = floor;
                    s.FloorApplied = true;
                }
            }
            s.PointsAfter = next;
            s.DeltaApplied = next - pointsBefore;

            // ⑤ 段位 = max(按分数派生, 已到达最高段位)；段位保底 = 只升不降
            int derived = DemonTier.OfPoints(next);
            s.TierBestAfter = derived > tierBestBefore ? derived : tierBestBefore;
            s.TierAfter = derived > s.TierBestAfter ? derived : s.TierBestAfter;
            s.Promoted = s.TierAfter > s.TierBefore;
            s.GamesAfter = gamesBefore + 1;
            return s;
        }

        private static int Max(int a, int b)
        {
            return a > b ? a : b;
        }
    }

    /// <summary>
    /// 大魔王进度的读写口（BootFlow 每局结算调一次 <see cref="Settle"/>；选模式页读 <see cref="Profile"/>）。
    /// 玩法职责：把"读存档 → 算这一局 → 写存档 → 记住新进度"这四步收在一个对象里，
    /// 保证**每局只写一次盘**、且不算分的局一个键都不写。
    /// </summary>
    public sealed class DemonProgress
    {
        private readonly IDemonStore _store;
        private readonly string _scope;
        private DemonProfile _profile;

        /// <summary>旧签名（读 / 写旧全局键）：只为离线断言与迁移工具保留。</summary>
        public DemonProgress(IDemonStore store)
            : this(store, null)
        {
        }

        /// <summary>
        /// 构造 = 立刻读一次存档（store 为 null 时按空档处理，不抛）。
        /// <paramref name="scope"/> = 角色槽（<see cref="DemonSave.ScopeOf"/>）；null = 旧全局键。
        /// 产品路径不再用它 —— 座位分槽走 <see cref="DemonStore.SettleFor"/>，本类只是兼容层。
        /// </summary>
        public DemonProgress(IDemonStore store, string scope)
        {
            _store = store;
            _scope = scope;
            Reload();
        }

        /// <summary>这个读写口对应的存档作用域（null = 旧全局键）。</summary>
        public string Scope
        {
            get { return _scope; }
        }

        /// <summary>当前进度（只读引用：外部不要改它，改进度只能走 <see cref="Settle"/>）。</summary>
        public DemonProfile Profile
        {
            get { return _profile; }
        }

        /// <summary>重新读一次存档（换人 / 外部改过键时用）。</summary>
        public void Reload()
        {
            _profile = string.IsNullOrEmpty(_scope) ? DemonSave.Load(_store) : DemonSave.LoadScope(_store, _scope);
        }

        /// <summary>
        /// 结算一局：算分明细 → 计分局才写盘（5 键 + 一次 Flush）→ 记住新进度。返回的明细给结算页用。
        /// **只允许每局调一次**（BootFlow 在 TickResult 里调，那里每局只进一次）。
        /// </summary>
        public DemonRoundScore Settle(DemonRoundInput input)
        {
            DemonRoundScore score = DemonScore.Evaluate(input, _profile);
            if (score.Scored)
            {
                DemonProfile next = score.NextProfile();
                if (string.IsNullOrEmpty(_scope)) DemonSave.Save(_store, next);
                else DemonSave.SaveScope(_store, _scope, next);
                _profile = next;
            }
            return score;
        }
    }
}
