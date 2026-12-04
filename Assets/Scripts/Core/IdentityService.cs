using System;
using System.Collections.Generic;
using UnityEngine;
using YoudooGame.Core;
using YoudooGame.Platform;

namespace PoseSnake.Core
{
    /// <summary>
    /// 一个平台角色（= 账号下的「玩家档案」，**不是**本工程里「角色 = 皮肤」的那个角色）。
    /// 玩法职责：只装**身份**（userId / 昵称 / 头像地址），不装任何分数 ——
    /// 分数按 userId 存在 <see cref="DemonStore"/> 的槽里（键 <c>poseSnakeDemon.&lt;accountId&gt;.&lt;userId&gt;.&lt;field&gt;</c>）。
    /// 头像口径与 SDK 的 <c>PlayerAvatarImage</c> 一致：<c>AvatarUri</c> 优先、<c>FacePhotoPath</c> 兜底（本轮只留 Uri）。
    /// </summary>
    public sealed class RoleRef
    {
        /// <summary>平台用户 id（SDK 的游客哨兵是 -1；&gt;0 才是真角色）。</summary>
        public readonly long UserId;

        /// <summary>昵称（可能为空串，显示时走 <see cref="DisplayName"/> 兜底）。</summary>
        public readonly string Nickname;

        /// <summary>头像地址（http / content / file 都可能有；空 = 没有，界面用默认头像）。</summary>
        public readonly string AvatarUri;

        /// <summary>空角色表（共享的一份，避免每帧分配）。</summary>
        public static readonly RoleRef[] Empty = new RoleRef[0];

        /// <summary>建一个角色引用（两个字符串允许 null，内部统一成空串）。</summary>
        public RoleRef(long userId, string nickname, string avatarUri)
        {
            UserId = userId;
            Nickname = nickname ?? string.Empty;
            AvatarUri = avatarUri ?? string.Empty;
        }

        /// <summary>是否是一个可用角色（userId &gt; 0）。</summary>
        public bool IsBound
        {
            get { return UserId > 0L; }
        }

        /// <summary>显示名：昵称 → 空时「玩家 + userId」（绝不返回空串，界面上不许出现无名行）。</summary>
        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrEmpty(Nickname)) return Nickname;
                return "玩家" + UserId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        /// <summary>诊断 / 日志用的短标签：<c>小明(userId=1001)</c>。</summary>
        public override string ToString()
        {
            return DisplayName + "(userId=" + UserId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
        }

        /// <summary>SDK 角色 → 角色引用（info 为 null / userId 非法时返回 null，绝不抛）。</summary>
        public static RoleRef From(RoleInfo info)
        {
            if (info == null || info.UserId <= 0L) return null;
            return new RoleRef(info.UserId, info.Nickname, info.AvatarUri);
        }

        /// <summary>SDK 角色数组 → 角色引用数组（跳过空项；null / 空输入 = <see cref="Empty"/>）。</summary>
        public static RoleRef[] FromArray(RoleInfo[] infos)
        {
            if (infos == null || infos.Length == 0) return Empty;
            List<RoleRef> list = new List<RoleRef>(infos.Length);
            for (int i = 0; i < infos.Length; i++)
            {
                RoleRef role = From(infos[i]);
                if (role != null) list.Add(role);
            }
            return list.Count == 0 ? Empty : list.ToArray();
        }
    }

    /// <summary>
    /// 账号级身份：一台盒子一个账号，账号下 0..N 个角色；**没有账号（未登录）或账号下没有角色 = 游客**。
    /// 玩法职责：只回答「这个账号是谁、它是不是游客态」，座位绑定与存档槽在
    /// <see cref="IdentityService"/> / <see cref="DemonStore"/> 里。
    /// </summary>
    public sealed class Identity
    {
        /// <summary>游客账号段（存档键里不会出现它 —— 游客根本不写 PlayerPrefs）。</summary>
        public const string GuestAccountId = "guest";

        /// <summary>存档键里的账号段（<c>a123</c>；游客恒为 <see cref="GuestAccountId"/>）。</summary>
        public readonly string AccountId;

        /// <summary>
        /// 游客态（唯一口径）：未登录 / 读账号失败 / <c>IsGuest == true</c> / 角色表为空 —— 四条中任一条成立。
        /// 游客的分数只活在进程内存里（<see cref="DemonStore"/> 的 <c>Dictionary&lt;seat, DemonProfile&gt;</c>），
        /// 进程退出即清零（用户 2026-11-26 拍板：不转正）。
        /// </summary>
        public readonly bool IsGuest;

        /// <summary>建一份身份（accountId 为空 → 记成游客段）。</summary>
        public Identity(string accountId, bool isGuest)
        {
            AccountId = string.IsNullOrEmpty(accountId) ? GuestAccountId : accountId;
            IsGuest = isGuest;
        }

        /// <summary>游客身份（未登录 / 读账号失败 / 没有角色的兜底）。</summary>
        public static Identity Guest()
        {
            return new Identity(GuestAccountId, true);
        }

        /// <summary>日志读数：<c>账号=a123 登录</c> / <c>游客（未登录或无角色）</c>。</summary>
        public override string ToString()
        {
            return IsGuest ? "游客（未登录或无角色）" : ("账号=" + AccountId + " 登录");
        }
    }

    /// <summary>
    /// 身份服务（唯一出入口）：**账号 → 角色 → 座位**。
    /// 用户 2026-11-26 拍板（见 docs/IDENTITY_AND_SAVE_DESIGN.md + docs/SESSION_HANDOFF.md）：
    ///   · **同步读账号**：<c>YoudooAPI.GetPlatformAccountInfo()</c> 是同步读缓存（Runtime/YoudooAPI.cs:217），
    ///     失败 / 未登录 / <c>IsGuest</c> / 没有角色 一律退化为 <see cref="Identity.Guest"/> —— 绝不抛、绝不阻塞界面；
    ///   · **通知**：工程里没有现成的 C# 事件，用平台的现成轮询口
    ///     <c>YoudooAPI.GetPlatformNotificationsSince(seq)</c>（SDK 侧平台通知环形缓冲），
    ///     每帧 <see cref="Poll"/> 一次，处理 AccountChanged / RolesLoaded / RoleSelected / RoleSelectionState；
    ///   · **座位绑定**：<see cref="RoleOf"/> 给出这个座位是谁（null = 游客）；同 userId **不能占两个座位**
    ///     （SDK 侧也互斥，我方再拦一道并打日志）；
    ///   · **选角**：<see cref="RequestSelectRole"/> 调一次 <c>SelectPlatformRole(excluded)</c> 就返回
    ///     —— 它只是「请求已受理」，真正的绑定发生在 RoleSelected 终态（异步外部页；Editor 无真机 bridge 会失败）；
    ///   · **不做的事**：不写存档、不读分数、不碰界面 → 存档归属全在 <see cref="DemonStore"/>。
    /// 静态类 + 进程级单例状态：UI 建得比 BootFlow 早（GameLoop 先 UiRoot.Create 再 new BootFlow），
    /// 两边必须拿到同一份缓存，所以状态只能有一份。
    /// </summary>
    public static class IdentityService
    {
        /// <summary>座位数（本游戏最多 2 个座位：P1 / P2）。</summary>
        public const int MaxSeats = 2;

        /// <summary>日志前缀（真机 logcat / 编辑器控制台按它搜）。</summary>
        public const string LogTag = "[Identity] ";

        /// <summary>
        /// 编辑器自测标记：<c>Temp/dev-identity-roles.on</c> 存在即注入一个 3 角色账号
        /// （与 <see cref="BootFlow"/> 的 DevFileMarker 同一套约定）。打包产物上没有这个文件 → 零影响。
        /// </summary>
        private const string DevMarkerPath = "Temp/dev-identity-roles.on";

        /// <summary>当前账号身份（账号级，不含座位绑定）。</summary>
        private static Identity _current = Identity.Guest();

        /// <summary>当前账号下的角色表（只读；游客 = <see cref="RoleRef.Empty"/>）。</summary>
        private static RoleRef[] _roles = RoleRef.Empty;

        /// <summary>座位 → 角色（null = 该座位是游客，走内存档）。</summary>
        private static readonly RoleRef[] _seats = new RoleRef[MaxSeats];

        /// <summary>每个座位是否已经发过选角请求、正在等 RoleSelected 终态。</summary>
        private static readonly bool[] _selecting = new bool[MaxSeats];

        /// <summary>已经消费到哪个平台通知序号（每帧推进，绝不重复消费）。</summary>
        private static long _notifySeq;

        /// <summary>首帧是否已经同步读过一次账号。</summary>
        private static bool _firstPollDone;

        /// <summary>
        /// 游客态下"重试同步读账号"的节流：真机上账号可能比游戏界面晚到（IYMS 还在连），
        /// 首帧读失败不能就此定死成游客 —— 每 <see cref="RetryEveryPolls"/> 次 Poll 重试一次，
        /// 最多 <see cref="MaxRefreshRetries"/> 次（约 20 秒覆盖），平台调用总共十次，很便宜。
        /// 通知（AccountChanged）到了会立刻生效，重试只是兜底。
        /// </summary>
        private const int RetryEveryPolls = 120;
        private const int MaxRefreshRetries = 10;
        private static int _pollTicks;
        private static int _refreshRetries;

        /// <summary>账号是否由 <see cref="DebugSetAccount"/> 注入（true = 完全不碰 SDK，离线断言用）。</summary>
        private static bool _accountInjected;

        /// <summary>SDK 不可用的告警是否已经打过（编辑器无 bridge 时不刷屏）。</summary>
        private static bool _sdkUnavailableLogged;

        /// <summary>游客那一行日志是否已经打过（避免每次读账号都刷一行）。</summary>
        private static bool _guestLogged;

        /// <summary>开发注入标记是否已经查过 / 查到了什么（一次文件探测，之后只读字段）。</summary>
        private static bool _devMarkerChecked;
        private static bool _devMarkerOn;

        /// <summary>身份 / 角色表 / 座位绑定变化时广播（界面收它刷新头像与名单）。</summary>
        public static event Action Changed;

        /// <summary>当前账号身份（游客时 <see cref="Identity.IsGuest"/> 为 true）。</summary>
        public static Identity Current
        {
            get { return _current; }
        }

        /// <summary>当前账号下的全部角色（只读引用，调用方不要改；游客 = 空表）。</summary>
        public static RoleRef[] Roles
        {
            get { return _roles; }
        }

        /// <summary>座位 → 角色（越界 / 该座位是游客 → null）。</summary>
        public static RoleRef RoleOf(int seat)
        {
            if (seat < 0 || seat >= MaxSeats) return null;
            return _seats[seat];
        }

        /// <summary>这个座位是不是游客（没有绑定角色 → 分数只写内存档）。</summary>
        public static bool IsSeatGuest(int seat)
        {
            return RoleOf(seat) == null;
        }

        /// <summary>
        /// 座位 → 存档作用域（<c>&lt;accountId&gt;.&lt;userId&gt;</c>，例 <c>a123.1001</c>）；游客返回 null。
        /// 存档键形如 <c>poseSnakeDemon.a123.1001.Points</c>，**不带座位号**（换座位不丢档）。
        /// </summary>
        public static string SeatScope(int seat)
        {
            RoleRef role = RoleOf(seat);
            if (role == null) return null;
            return DemonSave.ScopeOf(_current.AccountId, role.UserId);
        }

        /// <summary>除 <paramref name="exceptSeat"/> 以外，其它座位已经占掉的 userId（传给平台做排除项）。</summary>
        public static long[] UsedUserIds(int exceptSeat)
        {
            List<long> used = new List<long>(MaxSeats);
            for (int i = 0; i < MaxSeats; i++)
            {
                if (i == exceptSeat) continue;
                if (_seats[i] != null && _seats[i].IsBound) used.Add(_seats[i].UserId);
            }
            return used.ToArray();
        }

        // ------------------------------------------------------------------
        // 每帧：通知 + 首帧同步读账号
        // ------------------------------------------------------------------

        /// <summary>
        /// 每帧一次（<see cref="BootFlow.ProcessRequests"/> 调）：
        ///   ① 首帧同步读一次账号（读不到 = 游客）；
        ///   ② 处理上一帧攒下的平台通知（AccountChanged / RolesLoaded / RoleSelected / RoleSelectionState）。
        /// 幂等、不抛；没有通知时只做一次长度判断，返回 false = 身份没变化。
        /// </summary>
        public static bool Poll()
        {
            bool changed = false;
            if (!_firstPollDone)
            {
                _firstPollDone = true;
                TryDevInjectAccount();
                if (!_accountInjected) changed |= Refresh();
            }
            if (!_accountInjected) changed |= ConsumeNotifications();

            _pollTicks++;
            if (!_accountInjected && _current.IsGuest
                && _refreshRetries < MaxRefreshRetries && _pollTicks % RetryEveryPolls == 0)
            {
                _refreshRetries++;
                changed |= Refresh();
            }
            return changed;
        }

        /// <summary>
        /// 同步读一次账号（<c>YoudooAPI.GetPlatformAccountInfo()</c>，Runtime/YoudooAPI.cs:217）。
        /// 返回 true = 身份 / 角色表发生变化。
        /// 失败路径（没有 provider / 未登录 / 读异常）→ <see cref="Identity.Guest"/>；
        /// **不清空**已绑座位（同一账号下 RolesLoaded 的短暂失败不该把玩家踢成游客）。
        /// </summary>
        public static bool Refresh()
        {
            if (_accountInjected) return false;

            AccountInfo info = null;
            string reason = string.Empty;
            try
            {
                Result<AccountInfo> result = YoudooGame.Framework.YoudooAPI.GetPlatformAccountInfo();
                if (result.Success) info = result.Value;
                else reason = DescribeError(result.Error, result.Message);
            }
            catch (Exception e)
            {
                reason = e.GetType().Name + ": " + e.Message;
            }

            if (info == null || info.IsGuest)
            {
                LogSdkUnavailable(reason);
                return Apply(Identity.Guest(), RoleRef.Empty);
            }

            string accountId = AccountKeyOf(info.AccountId);
            RoleRef[] roles = RoleRef.FromArray(info.Roles);
            if (roles.Length == 0)
            {
                // 账号在、但一个角色都没有（家庭场景最常见）：全员游客，绝不把旧档 / 分数落成"账号档"
                return Apply(new Identity(accountId, true), roles);
            }
            return Apply(new Identity(accountId, false), roles);
        }

        // ------------------------------------------------------------------
        // 座位绑定
        // ------------------------------------------------------------------

        /// <summary>
        /// 把 <paramref name="userId"/> 这个角色绑到座位上。
        /// 返回 false = 拒绝（座位越界 / 该 userId 不在本账号角色表里 / 已经被别的座位占着）。
        /// <b>同 userId 不许占两个座位</b>（用户口径；SDK 侧也互斥，这里再拦一道并打日志）。
        /// </summary>
        public static bool BindRole(int seat, long userId)
        {
            if (seat < 0 || seat >= MaxSeats)
            {
                Debug.LogWarning(LogTag + "座位越界：" + seat + "（有效 0.." + (MaxSeats - 1) + "）");
                return false;
            }

            RoleRef role = FindRole(userId);
            if (role == null)
            {
                Debug.LogWarning(LogTag + "拒绝：userId " + userId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " 不在本账号角色表里（账号=" + _current.AccountId + " · 角色 " + _roles.Length + " 个）");
                return false;
            }

            for (int i = 0; i < MaxSeats; i++)
            {
                if (i == seat) continue;
                RoleRef other = _seats[i];
                if (other != null && other.UserId == userId)
                {
                    Debug.LogWarning(LogTag + "拒绝：userId " + userId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " 已占用 P" + (i + 1));
                    return false;
                }
            }

            RoleRef already = _seats[seat];
            _selecting[seat] = false;
            if (already != null && already.UserId == userId)
            {
                _seats[seat] = role;    // 同一个人、只刷新昵称 / 头像，不重复打日志
                return false;
            }

            _seats[seat] = role;
            Debug.Log(LogTag + "P" + (seat + 1) + " 绑定角色 " + role);
            RaiseChanged();
            return true;
        }

        /// <summary>解绑一个座位（回游客：分数只写进程内存，退出即清零）。</summary>
        public static void Unbind(int seat)
        {
            if (seat < 0 || seat >= MaxSeats)
            {
                Debug.LogWarning(LogTag + "座位越界：" + seat + "（有效 0.." + (MaxSeats - 1) + "）");
                return;
            }
            _selecting[seat] = false;
            if (_seats[seat] == null) return;
            _seats[seat] = null;
            Debug.Log(LogTag + "P" + (seat + 1) + " 游客（内存档）");
            RaiseChanged();
        }

        /// <summary>
        /// 请求平台选角（进 SDK 的选角页）：<c>SelectPlatformRole(excluded)</c> **只发请求、不阻塞**，
        /// 成功只代表「请求已受理」，真正的绑定要等 <c>RoleSelected</c> 终态（见 <see cref="ConsumeNotifications"/>）。
        /// 返回 false = 连请求都没受理（Editor 没真机 bridge / provider 未注册 / 平台未登录）——
        /// 调用方**不许因此卡住界面**，当前身份照旧（游客继续写内存档）。
        /// </summary>
        public static bool RequestSelectRole(int seat, long[] excludeUserIds)
        {
            if (seat < 0 || seat >= MaxSeats)
            {
                Debug.LogWarning(LogTag + "选角请求：座位越界 " + seat);
                return false;
            }
            long[] exclude = excludeUserIds != null ? excludeUserIds : new long[0];
            try
            {
                Result<bool> result = YoudooGame.Framework.YoudooAPI.SelectPlatformRole(exclude);
                if (!result.Success)
                {
                    _selecting[seat] = false;
                    Debug.LogWarning(LogTag + "P" + (seat + 1) + " 选角请求未受理（"
                        + DescribeError(result.Error, result.Message) + "）→ 保持当前身份（"
                        + (_seats[seat] == null ? "游客照旧写内存档" : "仍是 " + _seats[seat]) + "）");
                    return false;
                }
            }
            catch (Exception e)
            {
                _selecting[seat] = false;
                Debug.LogWarning(LogTag + "P" + (seat + 1) + " 选角请求异常：" + e.GetType().Name + ": " + e.Message);
                return false;
            }
            _selecting[seat] = true;
            Debug.Log(LogTag + "P" + (seat + 1) + " 选角请求已受理（排除 "
                + exclude.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " 个 userId）→ 等 RoleSelected 终态");
            return true;
        }

        // ------------------------------------------------------------------
        // 平台通知（轮询 YoudooAPI.GetPlatformNotificationsSince）
        // ------------------------------------------------------------------

        /// <summary>
        /// 拉一次平台通知并处理身份相关的四种；其它通知（GameSave / Leaderboard / FaceRecognized…）
        /// 本轮不处理，但序号照样推进（不会重复消费）。返回 true = 身份有变化。
        /// </summary>
        private static bool ConsumeNotifications()
        {
            PlatformNotificationBatch batch;
            try
            {
                batch = YoudooGame.Framework.YoudooAPI.GetPlatformNotificationsSince(_notifySeq);
            }
            catch (Exception e)
            {
                LogSdkUnavailable(e.GetType().Name + ": " + e.Message);
                return false;
            }

            _notifySeq = batch.NextSequence;
            if (batch.HistoryLost)
            {
                // 通知环形缓冲被冲掉了（长暂停 / 卡顿）：直接同步重读一次账号，别指望补齐通知
                Debug.LogWarning(LogTag + "通知序号已过期（history lost）→ 同步重读账号");
                return Refresh();
            }

            PlatformNotificationRecord[] items = batch.Items;
            if (items == null || items.Length == 0) return false;

            bool changed = false;
            for (int i = 0; i < items.Length; i++)
            {
                PlatformNotification n = items[i].Notification;
                switch (n.Kind)
                {
                    case PlatformNotificationKind.AccountChanged:
                        changed |= HandleAccountChanged(n);
                        break;
                    case PlatformNotificationKind.RolesLoaded:
                        changed |= HandleRolesLoaded(n);
                        break;
                    case PlatformNotificationKind.RoleSelected:
                        changed |= HandleRoleSelected(n);
                        break;
                    case PlatformNotificationKind.RoleSelectionState:
                        Debug.Log(LogTag + "选角状态 state=" + n.Code
                            + (string.IsNullOrEmpty(n.Message) ? string.Empty : " " + n.Message));
                        break;
                }
            }
            return changed;
        }

        /// <summary>AccountChanged（Data = AccountInfo）：整份账号换掉，座位绑定按新角色表重校验。</summary>
        private static bool HandleAccountChanged(PlatformNotification n)
        {
            AccountInfo info = n.Data as AccountInfo;
            if (info == null && !n.TryGetData<AccountInfo>(out info)) return Refresh();
            if (info == null) return Refresh();
            if (info.IsGuest) return Apply(Identity.Guest(), RoleRef.Empty);
            RoleRef[] roles = RoleRef.FromArray(info.Roles);
            return Apply(new Identity(AccountKeyOf(info.AccountId), roles.Length == 0), roles);
        }

        /// <summary>RolesLoaded（Data = RoleInfo[] / 只读列表）：账号不变、只换角色表。</summary>
        private static bool HandleRolesLoaded(PlatformNotification n)
        {
            RoleInfo[] raw = n.Data as RoleInfo[];
            if (raw == null)
            {
                IReadOnlyList<RoleInfo> list = n.Data as IReadOnlyList<RoleInfo>;
                if (list != null)
                {
                    raw = new RoleInfo[list.Count];
                    for (int i = 0; i < list.Count; i++) raw[i] = list[i];
                }
            }
            if (raw == null && !n.TryGetData<RoleInfo[]>(out raw)) return Refresh();
            if (raw == null) return Refresh();
            RoleRef[] roles = RoleRef.FromArray(raw);
            return Apply(new Identity(_current.AccountId, _current.IsGuest || roles.Length == 0), roles);
        }

        /// <summary>
        /// RoleSelected（Data = RoleInfo）：选角终态。
        /// 成功 → 先同步重读账号（新角色可能刚在平台页里创建），再绑到「正在等终态」的那个座位
        /// （没有等待中的座位时取第一个游客座位）；失败 / 取消 → 保持原身份。
        /// </summary>
        private static bool HandleRoleSelected(PlatformNotification n)
        {
            RoleInfo info = n.Data as RoleInfo;
            if (info == null && !n.TryGetData<RoleInfo>(out info)) info = null;
            RoleRef role = RoleRef.From(info);
            int seat = PendingSeat();

            if (!n.Success || role == null)
            {
                if (seat >= 0) _selecting[seat] = false;
                Debug.Log(LogTag + "选角终态：未选中（success=" + n.Success + " code=" + n.Code
                    + (string.IsNullOrEmpty(n.Message) ? string.Empty : " message=" + n.Message) + "）→ 保持原身份");
                return false;
            }

            // 新角色可能还没进本地的角色表（平台页里刚创建）：先同步刷一次账号
            if (FindRole(role.UserId) == null)
            {
                _accountInjected = false;       // 让 Refresh 真的去读一次平台账号
                Refresh();
            }
            if (FindRole(role.UserId) == null)
            {
                Debug.LogWarning(LogTag + "选角回来但角色表里没有 userId "
                    + role.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "（账号=" + _current.AccountId + "）→ 该座位保持游客");
                if (seat >= 0) _selecting[seat] = false;
                return false;
            }

            if (seat < 0) seat = FirstGuestSeat();
            _selecting[seat] = false;
            bool bound = BindRole(seat, role.UserId);
            Debug.Log(LogTag + "选角成功：" + role + " → P" + (seat + 1)
                + (bound ? string.Empty : "（绑定被拒，保持原身份）"));
            return bound;
        }

        /// <summary>当前「等终态」的座位（没有返回 -1）。</summary>
        private static int PendingSeat()
        {
            for (int i = 0; i < MaxSeats; i++)
            {
                if (_selecting[i]) return i;
            }
            return -1;
        }

        /// <summary>第一个游客座位（都有人 = 0）。</summary>
        private static int FirstGuestSeat()
        {
            for (int i = 0; i < MaxSeats; i++)
            {
                if (_seats[i] == null) return i;
            }
            return 0;
        }

        // ------------------------------------------------------------------
        // 内部：身份落地 / 默认绑定 / 小工具
        // ------------------------------------------------------------------

        /// <summary>
        /// 写入一份新身份（角色表 / 登录态变了才广播）。
        /// 账号变了 → 旧账号的座位绑定全部作废（绝不能把 A 的角色带进 B 的账号）；
        /// 只是角色表刷新 → 座位上的角色若已不在表里就回游客。
        /// 账号有角色时把**第一个角色**默认绑到空着的 P1（省掉「一进游戏谁都是游客」的死局，
        /// 同时这也是旧档迁移的落点：<see cref="DemonStore.MigrateLegacyOnce"/> 迁到 Roles[0]）。
        /// </summary>
        private static bool Apply(Identity next, RoleRef[] roles)
        {
            if (next == null) return false;
            RoleRef[] list = roles != null ? roles : RoleRef.Empty;

            bool accountChanged = _current == null
                || _current.AccountId != next.AccountId
                || _current.IsGuest != next.IsGuest;
            bool rolesChanged = accountChanged || !SameRoles(_roles, list);
            if (!rolesChanged) return false;

            _current = next;
            _roles = list;

            if (accountChanged)
            {
                for (int i = 0; i < MaxSeats; i++)
                {
                    _selecting[i] = false;
                    if (_seats[i] == null) continue;
                    _seats[i] = null;
                    Debug.Log(LogTag + "P" + (i + 1) + " 游客（内存档）");
                }
            }
            else
            {
                for (int i = 0; i < MaxSeats; i++)
                {
                    if (_seats[i] == null) continue;
                    RoleRef fresh = FindRoleIn(list, _seats[i].UserId);
                    if (fresh != null)
                    {
                        _seats[i] = fresh;              // 只刷新昵称 / 头像
                        continue;
                    }
                    _seats[i] = null;
                    Debug.Log(LogTag + "P" + (i + 1) + " 游客（内存档）");
                }
            }

            Debug.Log(LogTag + DescribeAccount(next, list));

            if (next.IsGuest)
            {
                if (!_guestLogged)
                {
                    _guestLogged = true;
                    Debug.Log(LogTag + "游客身份：所有座位写内存档（进程退出即清零，按用户口径不转正）");
                }
            }
            else
            {
                _guestLogged = false;
            }

            EnsureDefaultBinding();
            RaiseChanged();
            return true;
        }

        /// <summary>账号有角色时，把第一个角色默认绑到还没人坐的 P1（只补空座位，绝不抢占已选过的）。</summary>
        private static void EnsureDefaultBinding()
        {
            if (_current.IsGuest) return;
            if (_roles.Length == 0) return;
            RoleRef first = _roles[0];
            if (first == null) return;
            if (_seats[0] != null) return;
            if (!IsFree(first.UserId, 0)) return;
            _seats[0] = first;
            _selecting[0] = false;
            Debug.Log(LogTag + "P1 绑定角色 " + first + "（账号第一个角色 · 默认）");
        }

        /// <summary>这个 userId 除了 <paramref name="exceptSeat"/> 之外还有没有别的座位占着。</summary>
        private static bool IsFree(long userId, int exceptSeat)
        {
            for (int i = 0; i < MaxSeats; i++)
            {
                if (i == exceptSeat) continue;
                if (_seats[i] != null && _seats[i].UserId == userId) return false;
            }
            return true;
        }

        /// <summary>按 userId 在本账号角色表里找（找不到返回 null）。</summary>
        private static RoleRef FindRole(long userId)
        {
            return FindRoleIn(_roles, userId);
        }

        private static RoleRef FindRoleIn(RoleRef[] roles, long userId)
        {
            if (roles == null || userId <= 0L) return null;
            for (int i = 0; i < roles.Length; i++)
            {
                if (roles[i] != null && roles[i].UserId == userId) return roles[i];
            }
            return null;
        }

        private static bool SameRoles(RoleRef[] a, RoleRef[] b)
        {
            if (a == null || a.Length == 0) return b == null || b.Length == 0;
            if (b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == null && b[i] == null) continue;
                if (a[i] == null || b[i] == null) return false;
                if (a[i].UserId != b[i].UserId) return false;
                if (a[i].Nickname != b[i].Nickname) return false;
                if (a[i].AvatarUri != b[i].AvatarUri) return false;
            }
            return true;
        }

        /// <summary>账号行日志：<c>账号=a123 登录 · 角色 3 个</c> / 未登录 / 有账号无角色。</summary>
        private static string DescribeAccount(Identity account, RoleRef[] roles)
        {
            int count = roles != null ? roles.Length : 0;
            if (account.IsGuest)
            {
                if (account.AccountId != Identity.GuestAccountId)
                {
                    return "账号=" + account.AccountId + " 未登录或无角色 · 角色 " + count + " 个 → 游客（内存档）";
                }
                return "游客（未登录）· 角色 " + count + " 个";
            }
            return "账号=" + account.AccountId + " 登录 · 角色 " + count + " 个";
        }

        /// <summary>平台账号 id → 存档键里的账号段（<c>123 → a123</c>；0 / 负数 = guest）。</summary>
        public static string AccountKeyOf(int accountId)
        {
            if (accountId <= 0) return Identity.GuestAccountId;
            return "a" + accountId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string DescribeError(ErrorCode error, string message)
        {
            string text = error.ToString();
            if (!string.IsNullOrEmpty(message)) text = text + "：" + message;
            return text;
        }

        /// <summary>SDK 不可用只警告一次（Editor 没真机 bridge 时每帧都会失败，不能刷屏）。</summary>
        private static void LogSdkUnavailable(string reason)
        {
            if (_sdkUnavailableLogged) return;
            _sdkUnavailableLogged = true;
            Debug.Log(LogTag + "平台账号不可用（" + reason + "）→ 游客态（所有人写内存档）· 后续同类失败不再重复打印");
        }

        private static void RaiseChanged()
        {
            Action handler = Changed;
            if (handler != null) handler();
        }

        // ------------------------------------------------------------------
        // 调试 / 离线断言的注入桩（不碰 SDK、不碰界面）
        //   · 离线断言（tools/identity-assert）直接调 DebugSetAccount 造 3 角色账号；
        //   · 编辑器里放 Temp/dev-identity-roles.on 即自动注入（见 TryDevInjectAccount）。
        //   · 注入后本进程不再读 SDK（否则真实账号会立刻把注入的假账号覆盖掉）。
        // ------------------------------------------------------------------

        /// <summary>
        /// 注入一份账号（调试 / 离线断言用）：<paramref name="roles"/> 为空或 <paramref name="isGuest"/> = 游客。
        /// 注入后 <see cref="Refresh"/> / <see cref="Poll"/> **不再访问 SDK**，直到 <see cref="DebugClearAccount"/>。
        /// </summary>
        public static bool DebugSetAccount(string accountId, bool isGuest, RoleRef[] roles)
        {
            _accountInjected = true;
            RoleRef[] list = roles != null ? roles : RoleRef.Empty;
            bool guest = isGuest || list.Length == 0;
            if (guest) return Apply(new Identity(accountId, true), list);
            return Apply(new Identity(accountId, false), list);
        }

        /// <summary>撤掉注入（回到「读真实 SDK 账号」；下一次 <see cref="Refresh"/> 生效）。</summary>
        public static bool DebugClearAccount()
        {
            _accountInjected = false;
            return Apply(Identity.Guest(), RoleRef.Empty);
        }

        /// <summary>是否存在 <see cref="DevMarkerPath"/>（整个进程只探测一次；异常一律当没有）。</summary>
        private static bool DevMarkerPresent()
        {
            if (_devMarkerChecked) return _devMarkerOn;
            _devMarkerChecked = true;
            try
            {
                _devMarkerOn = System.IO.File.Exists(DevMarkerPath);
            }
            catch (Exception)
            {
                _devMarkerOn = false;
            }
            return _devMarkerOn;
        }

        /// <summary>
        /// 编辑器自测：<c>Temp/dev-identity-roles.on</c> 存在时造一个 3 角色账号（小明 1001 / 小红 1002 / 爸爸 1003），
        /// 用来在**没有真机、没有平台账号**的编辑器里验收「角色列表 / 座位绑定 / 分槽存档 / 旧档迁移」。
        /// 打包产物上没有这个文件 → 一行也不执行。
        /// </summary>
        private static void TryDevInjectAccount()
        {
            if (!DevMarkerPresent()) return;
            RoleRef[] roles = new RoleRef[]
            {
                new RoleRef(1001L, "小明", string.Empty),
                new RoleRef(1002L, "小红", string.Empty),
                new RoleRef(1003L, "爸爸", string.Empty)
            };
            Debug.Log(LogTag + "开发注入（" + DevMarkerPath + " · 3 个角色）");
            DebugSetAccount("a123", false, roles);
        }

        /// <summary>域重载 / 重新进 Play：丢掉上一轮的账号缓存与座位绑定（否则会带着上一局的身份进新会话）。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _current = Identity.Guest();
            _roles = RoleRef.Empty;
            for (int i = 0; i < MaxSeats; i++)
            {
                _seats[i] = null;
                _selecting[i] = false;
            }
            _notifySeq = 0L;
            _firstPollDone = false;
            _pollTicks = 0;
            _refreshRetries = 0;
            _accountInjected = false;
            _sdkUnavailableLogged = false;
            _guestLogged = false;
            _devMarkerChecked = false;
            _devMarkerOn = false;
            Changed = null;
        }
    }
}
