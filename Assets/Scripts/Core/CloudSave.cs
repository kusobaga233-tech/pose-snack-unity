using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PoseSnake.Core
{
    /// <summary>
    /// 云存档里「一个角色」的那 5 个 int（与 <see cref="DemonProfile"/> 一一对应，键名与 blob 里的一致）。
    /// 玩法职责：只做**线上形态**的载体 —— 夹取非法值、与 <see cref="DemonProfile"/> 互转、判断"是否等于 / 是否空档"。
    /// 不参与任何比较与取舍（那在 <see cref="CloudMerge"/> 里）。
    /// </summary>
    public sealed class CloudRole
    {
        /// <summary>当前分数（≥ 0）。</summary>
        public int Points;

        /// <summary>到达过的最高段位（0..<c>DemonTier.Top</c>）。</summary>
        public int TierBest;

        /// <summary>连续第一名场次（≥ 0）。</summary>
        public int Streak;

        /// <summary>累计计分局数（≥ 0）。</summary>
        public int Games;

        /// <summary>存档版本（<see cref="DemonSave.CurrentVer"/>；0 = 没有版本字段的旧档）。</summary>
        public int Ver;

        /// <summary>空角色（读不到 / 没玩过）。</summary>
        public CloudRole()
        {
        }

        /// <summary>全字段构造（脏数据在这里就被夹成合法值：负数 → 0，段位号夹到 0..5）。</summary>
        public CloudRole(int points, int tierBest, int streak, int games, int ver)
        {
            Points = points < 0 ? 0 : points;
            TierBest = DemonTier.Clamp(tierBest);
            Streak = streak < 0 ? 0 : streak;
            Games = games < 0 ? 0 : games;
            Ver = ver < 0 ? 0 : ver;
        }

        /// <summary>本地存档 → 线上形态（不抛、不改调用方那份）。</summary>
        public static CloudRole FromProfile(DemonProfile profile)
        {
            if (profile == null) return new CloudRole();
            return new CloudRole(profile.Points, profile.TierBest, profile.Streak, profile.Games, profile.Ver);
        }

        /// <summary>线上形态 → 本地存档（交给 <see cref="DemonSave.SaveScope"/> 写盘用）。</summary>
        public DemonProfile ToProfile()
        {
            return new DemonProfile(Points, TierBest, Streak, Games, Ver);
        }

        /// <summary>深拷贝。</summary>
        public CloudRole Clone()
        {
            return new CloudRole(Points, TierBest, Streak, Games, Ver);
        }

        /// <summary>
        /// 空档（5 个字段全 0 = 这个角色从来没在本机写过档，也从来没上过云）。
        /// 注意：真写过档的角色 <see cref="Ver"/> 至少是 1（<see cref="DemonSave.SaveScope"/> 会补），所以判空够用。
        /// </summary>
        public bool IsEmpty
        {
            get { return Ver == 0 && Points == 0 && TierBest == 0 && Streak == 0 && Games == 0; }
        }

        /// <summary>5 个字段全等（判"云那份和本地那份是不是同一份"用，不比较 <see cref="Ver"/> 之外的东西）。</summary>
        public bool SameAs(CloudRole other)
        {
            if (other == null) return false;
            return Points == other.Points && TierBest == other.TierBest && Streak == other.Streak
                && Games == other.Games && Ver == other.Ver;
        }

        /// <summary>日志用一行读数：<c>1000 分 / 王蛇 / 5 局 / Ver 1</c>。</summary>
        public string Brief()
        {
            return Points.ToString(CultureInfo.InvariantCulture) + " 分 / " + DemonTier.NameOf(TierBest)
                + " / " + Games.ToString(CultureInfo.InvariantCulture) + " 局 / Ver "
                + Ver.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// **整账号一份**的云存档 blob（<c>GetGameSave</c> / <c>SetGameSave</c> 认的那块不透明字符串的格式）。
    /// 形态（用户 2026-11-30 拍板，见 docs/CLOUD_SAVE.md）：
    /// <code>
    /// {"ver":1,"savedAtUnixMs":0,"roles":{"&lt;userId&gt;":{"Points":0,"TierBest":0,"Streak":0,"Games":0,"Ver":1}}}
    /// </code>
    /// 三条硬约束：
    ///   ① **只存大魔王档案** —— 设置 / 皮肤 / 音量等仍走本机 PlayerPrefs：它们是"这台盒子"的偏好，
    ///      换盒子应该回到默认，跟着账号飘反而更怪；而且 SDK 是整包覆盖，混进来会互相踩；
    ///   ② **key 是角色 userId**（&gt; 0）—— 账号是外层，角色是内层槽位（SDK 没有 per-role 通道）；
    ///   ③ <c>savedAtUnixMs</c> 是**本机写入时间**（设备时钟，只用于我们自己的新旧比较；跨设备靠系统侧兜底）。
    /// 纯 C#：不碰 PlayerPrefs、不碰 SDK、不碰 UnityEngine，所以能离线断言。
    /// </summary>
    public sealed class CloudBlob
    {
        /// <summary>本版本写进去的 blob 版本（与 <see cref="DemonSave.CurrentVer"/> 各管一层，不混用）。</summary>
        public const int CurrentVer = 1;

        /// <summary>blob 硬上限（字符数）：远超实际用量，只用来挡脏数据 / 截断后的畸形串。</summary>
        public const int MaxJsonChars = 65536;

        /// <summary>blob 版本（未知更高版本照常读写，只是我们不解它们的字段）。</summary>
        public int Ver;

        /// <summary>这份档的写入时间（Unix 毫秒；0 = 未知 / 老档）。</summary>
        public long SavedAtUnixMs;

        /// <summary>角色 userId → 5 个字段（**只会有 userId &gt; 0** 的项）。</summary>
        public readonly Dictionary<long, CloudRole> Roles;

        /// <summary>解析时被丢掉的非法 / 游客哨兵键个数（0 / -1 之类；验收「游客不参与」的读数）。</summary>
        public int DroppedKeys;

        /// <summary>空档。</summary>
        public CloudBlob()
        {
            Ver = CurrentVer;
            Roles = new Dictionary<long, CloudRole>(4);
        }

        /// <summary>有几个角色在档里。</summary>
        public int RoleCount
        {
            get { return Roles.Count; }
        }

        /// <summary>取一个角色的档（没有返回 null）。</summary>
        public CloudRole Get(long userId)
        {
            CloudRole role;
            return Roles.TryGetValue(userId, out role) ? role : null;
        }

        /// <summary>放一个角色的档（<paramref name="userId"/> ≤ 0 = 游客哨兵，**直接丢弃**，绝不进 blob）。</summary>
        public void Set(long userId, CloudRole role)
        {
            if (userId <= 0L || role == null) return;
            Roles[userId] = role;
        }

        /// <summary>按 userId 升序的键（写 JSON / 打日志都按它，保证输出稳定、字节数可复现）。</summary>
        public long[] SortedUserIds()
        {
            long[] ids = new long[Roles.Count];
            Roles.Keys.CopyTo(ids, 0);
            Array.Sort(ids);
            return ids;
        }

        /// <summary>深拷贝。</summary>
        public CloudBlob Clone()
        {
            CloudBlob copy = new CloudBlob();
            copy.Ver = Ver;
            copy.SavedAtUnixMs = SavedAtUnixMs;
            copy.DroppedKeys = DroppedKeys;
            long[] ids = SortedUserIds();
            for (int i = 0; i < ids.Length; i++) copy.Roles[ids[i]] = Roles[ids[i]].Clone();
            return copy;
        }

        /// <summary>两份档的角色内容是否完全一致（不比较 <see cref="SavedAtUnixMs"/>）。</summary>
        public bool SameRoles(CloudBlob other)
        {
            if (other == null) return Roles.Count == 0;
            if (other.Roles.Count != Roles.Count) return false;
            long[] ids = SortedUserIds();
            for (int i = 0; i < ids.Length; i++)
            {
                CloudRole mine = Roles[ids[i]];
                CloudRole theirs = other.Get(ids[i]);
                if (theirs == null || !mine.SameAs(theirs)) return false;
            }
            return true;
        }

        /// <summary>序列化成 SDK 认的那串 JSON（键序固定：ver → savedAtUnixMs → roles → 各角色字段）。</summary>
        public string ToJson()
        {
            StringBuilder sb = new StringBuilder(96 + Roles.Count * 80);
            sb.Append("{\"ver\":").Append(Ver.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"savedAtUnixMs\":").Append(SavedAtUnixMs.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"roles\":{");
            long[] ids = SortedUserIds();
            for (int i = 0; i < ids.Length; i++)
            {
                CloudRole role = Roles[ids[i]];
                if (i > 0) sb.Append(',');
                sb.Append('"').Append(ids[i].ToString(CultureInfo.InvariantCulture)).Append("\":{");
                sb.Append("\"Points\":").Append(role.Points.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"TierBest\":").Append(role.TierBest.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"Streak\":").Append(role.Streak.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"Games\":").Append(role.Games.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"Ver\":").Append(role.Ver.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
            }
            sb.Append("}}");
            return sb.ToString();
        }

        /// <summary>
        /// 解析云端 blob。**永不抛**；返回 false 表示这份数据不能用（脏 / 截断 / 结构不对），
        /// 调用方必须**丢弃云端那份、保留本地**。
        /// 空串 / null 视为「云端没有档」（合法，不是脏数据）。
        /// </summary>
        public static bool TryParse(string json, out CloudBlob blob, out string error)
        {
            blob = null;
            error = null;
            if (json == null)
            {
                blob = new CloudBlob();
                return true;
            }
            if (json.Length == 0)
            {
                blob = new CloudBlob();
                return true;
            }
            // 纯空白也当"云端没档"（有些平台实现会用空串 / 空格表示无档，别把它当成脏数据刷告警）
            bool blank = true;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (c != ' ' && c != '\t' && c != '\r' && c != '\n')
                {
                    blank = false;
                    break;
                }
            }
            if (blank)
            {
                blob = new CloudBlob();
                return true;
            }
            if (json.Length > MaxJsonChars)
            {
                error = "超长（" + json.Length.ToString(CultureInfo.InvariantCulture) + " 字符 > "
                    + MaxJsonChars.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }

            object root;
            string parseError;
            if (!JsonMini.TryParse(json, out root, out parseError))
            {
                error = "JSON 解析失败（" + parseError + "）";
                return false;
            }
            Dictionary<string, object> map = root as Dictionary<string, object>;
            if (map == null)
            {
                error = "顶层不是 JSON 对象";
                return false;
            }

            CloudBlob result = new CloudBlob();
            object raw;
            if (map.TryGetValue("ver", out raw))
            {
                int ver;
                if (JsonMini.TryInt(raw, out ver) && ver > 0) result.Ver = ver;
            }
            if (map.TryGetValue("savedAtUnixMs", out raw))
            {
                long stamp;
                if (JsonMini.TryLong(raw, out stamp) && stamp > 0L) result.SavedAtUnixMs = stamp;
            }

            if (map.TryGetValue("roles", out raw))
            {
                Dictionary<string, object> roles = raw as Dictionary<string, object>;
                if (roles == null)
                {
                    error = "roles 不是 JSON 对象";
                    return false;
                }
                foreach (KeyValuePair<string, object> item in roles)
                {
                    long userId;
                    if (!long.TryParse(item.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out userId))
                    {
                        result.DroppedKeys++;
                        continue;
                    }
                    if (userId <= 0L)
                    {
                        // 游客哨兵（0 / -1）或负数键：**绝不进档**（游客不参与云同步，见 docs/IDENTITY_AND_SAVE_DESIGN.md）
                        result.DroppedKeys++;
                        continue;
                    }
                    Dictionary<string, object> fields = item.Value as Dictionary<string, object>;
                    if (fields == null)
                    {
                        result.DroppedKeys++;
                        continue;
                    }
                    result.Roles[userId] = new CloudRole(
                        JsonMini.IntOf(fields, "Points"),
                        JsonMini.IntOf(fields, "TierBest"),
                        JsonMini.IntOf(fields, "Streak"),
                        JsonMini.IntOf(fields, "Games"),
                        JsonMini.IntOf(fields, "Ver"));
                }
            }

            blob = result;
            return true;
        }

        /// <summary>日志用一行读数：<c>ver=1 savedAt=1764500000000 roles=2</c>。</summary>
        public string Brief()
        {
            return "ver=" + Ver.ToString(CultureInfo.InvariantCulture)
                + " savedAt=" + SavedAtUnixMs.ToString(CultureInfo.InvariantCulture)
                + " roles=" + Roles.Count.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>合并时每个角色归谁（日志与验收都读它）。</summary>
    public enum CloudMergeSide
    {
        /// <summary>两边都没有（不会出现在决策表里）。</summary>
        None = 0,

        /// <summary>留本地那份。</summary>
        Local = 1,

        /// <summary>用云那份（写回本地）。</summary>
        Remote = 2
    }

    /// <summary>一个角色的合并决策（哪边赢 + 为什么赢 + 两边的读数）。</summary>
    public sealed class CloudMergeDecision
    {
        /// <summary>角色 userId。</summary>
        public long UserId;

        /// <summary>归谁。</summary>
        public CloudMergeSide Side;

        /// <summary>本地有没有这个角色。</summary>
        public bool LocalHad;

        /// <summary>云有没有这个角色。</summary>
        public bool RemoteHad;

        /// <summary>本地那份的 Ver（没有 = 0）。</summary>
        public int LocalVer;

        /// <summary>云那份的 Ver（没有 = 0）。</summary>
        public int RemoteVer;

        /// <summary>理由（日志 / 验收表格直接用这串）。</summary>
        public string Reason;
    }

    /// <summary>
    /// 一次「云 + 本地」合并的结果：<see cref="Merged"/> 是**该落地的最终档**，
    /// <see cref="Decisions"/> 是逐角色的取舍与理由（日志 / 调试命令照抄）。
    /// </summary>
    public sealed class CloudMergeResult
    {
        /// <summary>合并后的档（= 应写回本地、必要时推回云的内容）。</summary>
        public CloudBlob Merged;

        /// <summary>解析出来的云端档（null = 没解析出来 / 云端没档）。</summary>
        public CloudBlob Remote;

        /// <summary>逐角色决策（按 userId 升序）。</summary>
        public List<CloudMergeDecision> Decisions;

        /// <summary>云端有可用档（能解析且有内容）。</summary>
        public bool RemotePresent;

        /// <summary>云端有数据但解析失败（脏数据 / 截断）→ **已丢弃**，本地照旧。</summary>
        public bool RemoteDiscarded;

        /// <summary>解析失败的原因（<see cref="RemoteDiscarded"/> 时有值）。</summary>
        public string RemoteError;

        /// <summary>云那份有几个角色。</summary>
        public int RemoteRoles;

        /// <summary>本地那份有几个角色。</summary>
        public int LocalRoles;

        /// <summary>归云的角色数。</summary>
        public int FromRemote;

        /// <summary>归本地的角色数。</summary>
        public int FromLocal;

        /// <summary>需要**写回本地**的角色数（云胜且内容真的不同）。</summary>
        public int WriteLocal;

        /// <summary>合并结果和云不一样 → 需要把本地这份推回云（自愈）。</summary>
        public bool NeedPush;

        /// <summary>本地那份的时间戳（ms）。</summary>
        public long LocalSavedAtUnixMs;

        /// <summary>云那份的时间戳（ms）。</summary>
        public long RemoteSavedAtUnixMs;

        /// <summary>合并后这份档的时间戳（= 两边较新的那个）。</summary>
        public long MergedSavedAtUnixMs;

        /// <summary>日志用一行读数：<c>云 2 角色 / 本地 3 角色 → 云胜 1 · 本地胜 2 · 写回本地 1</c>。</summary>
        public string Brief()
        {
            return "云 " + RemoteRoles.ToString(CultureInfo.InvariantCulture) + " 角色 / 本地 "
                + LocalRoles.ToString(CultureInfo.InvariantCulture) + " 角色 → 云胜 "
                + FromRemote.ToString(CultureInfo.InvariantCulture) + " · 本地胜 "
                + FromLocal.ToString(CultureInfo.InvariantCulture) + " · 写回本地 "
                + WriteLocal.ToString(CultureInfo.InvariantCulture)
                + (RemoteDiscarded ? "（云端脏数据已丢弃）" : string.Empty)
                + (NeedPush ? " · 需回推" : string.Empty);
        }
    }

    /// <summary>
    /// 云存档的合并算法（**唯一实现**，纯 C#、可离线断言）。
    ///
    /// 规则（用户 2026-11-30 拍板，见 docs/CLOUD_SAVE.md §3）：
    /// <code>
    /// 逐角色取舍（本地没有 → 用云的；云没有 → 用本地的）：
    ///   ① Ver 大者胜（0 = 老档 / 没写过 → 最旧）
    ///   ② Ver 相同 → savedAtUnixMs 大者胜（云那份是 blob 的账号级时间戳，本地那份是本地镜面时间戳）
    ///   ③ Ver 相同且时间戳也打平 → **留本地**（绝不为了"看起来一样"去覆盖本地）
    /// 云端解析失败（脏数据 / 截断）→ 丢云端那份、整份用本地，并打一行告警
    /// </code>
    /// **为什么是「整角色」而不是「逐字段」**：每个角色只有一份 <c>Ver</c> + 账号级一个时间戳，
    /// 字段级取舍会把 Points 和 Games / TierBest 拆成两代数据（例：分数取本地 1000、局数取云 5），
    /// 产生"分数比局数还新"的不一致档；所以按角色整条取舍。这条与文档口径不冲突，是把「逐角色、逐字段」
    /// 落到可实现的粒度上（文档只给了每角色一个版本号）。
    /// </summary>
    public static class CloudMerge
    {
        /// <summary>
        /// 合并云端原文 + 本地那份。
        /// <paramref name="remoteJson"/> = <c>GetGameSave</c> 拿到的**原文**（null / 空串 = 云端没档）；
        /// <paramref name="local"/> = 本地各角色槽拼出来的档（null = 本地空）；
        /// <paramref name="localSavedAtUnixMs"/> = 本地镜面时间戳（≤ 0 = 未知，退化成 0 = 最旧）。
        /// 永不抛。
        /// </summary>
        public static CloudMergeResult Merge(string remoteJson, CloudBlob local, long localSavedAtUnixMs)
        {
            CloudMergeResult result = new CloudMergeResult();
            result.Decisions = new List<CloudMergeDecision>(4);
            result.Merged = new CloudBlob();
            result.Merged.Ver = CloudBlob.CurrentVer;

            CloudBlob localBlob = local != null ? local : new CloudBlob();
            long localMs = localSavedAtUnixMs > 0L ? localSavedAtUnixMs : localBlob.SavedAtUnixMs;
            result.LocalSavedAtUnixMs = localMs;
            result.LocalRoles = localBlob.RoleCount;

            CloudBlob remoteBlob = null;
            if (remoteJson != null && remoteJson.Length > 0)
            {
                string parseError;
                if (CloudBlob.TryParse(remoteJson, out remoteBlob, out parseError))
                {
                    result.Remote = remoteBlob;
                }
                else
                {
                    // 脏数据 / 截断：整份丢弃，本地照旧（绝不让坏数据覆盖好档）
                    result.RemoteDiscarded = true;
                    result.RemoteError = parseError;
                    remoteBlob = null;
                }
            }
            result.RemoteRoles = remoteBlob != null ? remoteBlob.RoleCount : 0;
            result.RemotePresent = remoteBlob != null && remoteBlob.RoleCount > 0;
            result.RemoteSavedAtUnixMs = remoteBlob != null ? remoteBlob.SavedAtUnixMs : 0L;
            result.MergedSavedAtUnixMs = remoteBlob != null && remoteBlob.SavedAtUnixMs > localMs
                ? remoteBlob.SavedAtUnixMs : localMs;
            result.Merged.SavedAtUnixMs = result.MergedSavedAtUnixMs;

            // 逐角色（并集，按 userId 升序；会话里不乱序，日志可复现）
            List<long> ids = new List<long>(localBlob.Roles.Count + (remoteBlob != null ? remoteBlob.Roles.Count : 0));
            long[] localIds = localBlob.SortedUserIds();
            for (int i = 0; i < localIds.Length; i++) ids.Add(localIds[i]);
            if (remoteBlob != null)
            {
                long[] remoteIds = remoteBlob.SortedUserIds();
                for (int i = 0; i < remoteIds.Length; i++)
                {
                    if (!ids.Contains(remoteIds[i])) ids.Add(remoteIds[i]);
                }
                ids.Sort();
            }

            for (int i = 0; i < ids.Count; i++)
            {
                long userId = ids[i];
                CloudRole localRole = localBlob.Get(userId);
                CloudRole remoteRole = remoteBlob != null ? remoteBlob.Get(userId) : null;

                CloudMergeDecision decision = new CloudMergeDecision();
                decision.UserId = userId;
                decision.LocalHad = localRole != null;
                decision.RemoteHad = remoteRole != null;
                decision.LocalVer = localRole != null ? localRole.Ver : 0;
                decision.RemoteVer = remoteRole != null ? remoteRole.Ver : 0;

                CloudRole chosen;
                if (remoteRole == null)
                {
                    decision.Side = CloudMergeSide.Local;
                    decision.Reason = "云没有这个角色 → 用本地的";
                    chosen = localRole;
                }
                else if (localRole == null)
                {
                    decision.Side = CloudMergeSide.Remote;
                    decision.Reason = "本地没有这个角色 → 用云的";
                    chosen = remoteRole;
                }
                else if (remoteRole.Ver > localRole.Ver)
                {
                    decision.Side = CloudMergeSide.Remote;
                    decision.Reason = "Ver 大者胜（云 " + decision.RemoteVer.ToString(CultureInfo.InvariantCulture)
                        + " > 本地 " + decision.LocalVer.ToString(CultureInfo.InvariantCulture) + "）";
                    chosen = remoteRole;
                }
                else if (remoteRole.Ver < localRole.Ver)
                {
                    decision.Side = CloudMergeSide.Local;
                    decision.Reason = "Ver 大者胜（本地 " + decision.LocalVer.ToString(CultureInfo.InvariantCulture)
                        + " > 云 " + decision.RemoteVer.ToString(CultureInfo.InvariantCulture) + "）";
                    chosen = localRole;
                }
                else if (remoteBlob.SavedAtUnixMs > localMs)
                {
                    decision.Side = CloudMergeSide.Remote;
                    decision.Reason = "Ver 相同（" + decision.LocalVer.ToString(CultureInfo.InvariantCulture)
                        + "）· 云时间戳新（" + remoteBlob.SavedAtUnixMs.ToString(CultureInfo.InvariantCulture)
                        + " > " + localMs.ToString(CultureInfo.InvariantCulture) + "）";
                    chosen = remoteRole;
                }
                else
                {
                    decision.Side = CloudMergeSide.Local;
                    decision.Reason = "Ver 相同（" + decision.LocalVer.ToString(CultureInfo.InvariantCulture)
                        + "）· 本地时间戳不旧（" + localMs.ToString(CultureInfo.InvariantCulture)
                        + " ≥ 云 " + (remoteBlob.SavedAtUnixMs)
                            .ToString(CultureInfo.InvariantCulture) + "）";
                    chosen = localRole;
                }

                if (chosen != null) result.Merged.Roles[userId] = chosen.Clone();
                if (decision.Side == CloudMergeSide.Remote)
                {
                    result.FromRemote++;
                    if (localRole == null || !localRole.SameAs(remoteRole)) result.WriteLocal++;
                }
                else
                {
                    result.FromLocal++;
                }
                result.Decisions.Add(decision);
            }

            // 是否需要把本地这份推回云：合并结果里有任何角色**云那份不一样 / 云没有** → 要推（自愈）
            if (remoteBlob == null)
            {
                result.NeedPush = result.Merged.RoleCount > 0;
            }
            else
            {
                for (int i = 0; i < result.Decisions.Count; i++)
                {
                    CloudMergeDecision d = result.Decisions[i];
                    CloudRole remoteRole = remoteBlob.Get(d.UserId);
                    CloudRole merged = result.Merged.Get(d.UserId);
                    if (merged == null) continue;
                    if (remoteRole == null || !remoteRole.SameAs(merged))
                    {
                        result.NeedPush = true;
                        break;
                    }
                }
            }
            return result;
        }
    }

    /// <summary>云存档的动作（一个时刻只有一个在飞，SDK 侧没有 requestId，连发分不清回执）。</summary>
    public enum CloudOp
    {
        /// <summary>没有请求在飞。</summary>
        None = 0,

        /// <summary>拉取（<c>GetGameSave</c>）。</summary>
        Pull = 1,

        /// <summary>写回（<c>SetGameSave</c>）。</summary>
        Push = 2
    }

    /// <summary>一次轮询的结果（<see cref="Done"/> = false 表示"命令已发出，还没有回执"）。</summary>
    public struct CloudReply
    {
        /// <summary>这是哪个动作的回执。</summary>
        public CloudOp Op;

        /// <summary>有终态了（成功或失败）。</summary>
        public bool Done;

        /// <summary>成功（<see cref="Done"/> 为 true 时才有意义）。</summary>
        public bool Ok;

        /// <summary>拉取成功时的存档原文（其它情况为 null）。</summary>
        public string Data;

        /// <summary>失败原因（<see cref="Ok"/> 为 false 时有值）。</summary>
        public string Error;

        /// <summary>还没有回执。</summary>
        public static CloudReply Pending(CloudOp op)
        {
            CloudReply reply = new CloudReply();
            reply.Op = op;
            reply.Done = false;
            return reply;
        }

        /// <summary>成功回执。</summary>
        public static CloudReply Success(CloudOp op, string data)
        {
            CloudReply reply = new CloudReply();
            reply.Op = op;
            reply.Done = true;
            reply.Ok = true;
            reply.Data = data;
            return reply;
        }

        /// <summary>失败回执。</summary>
        public static CloudReply Failure(CloudOp op, string error)
        {
            CloudReply reply = new CloudReply();
            reply.Op = op;
            reply.Done = true;
            reply.Ok = false;
            reply.Error = error;
            return reply;
        }
    }

    /// <summary>
    /// 云存档的传输口（**唯一的 SDK 依赖点**，实现只有两个：
    /// 真机的 <see cref="SdkCloudStore"/> 与内存假实现 <see cref="MemoryCloudStore"/>）。
    /// 玩法职责：把「异步命令 + 通知回执」压成"请求一次 + 每帧轮询"两件事，
    /// 让合并 / 防抖 / 降级这些逻辑**完全不需要 SDK 就能跑**（编辑器里也能验收）。
    /// </summary>
    public interface ICloudStore
    {
        /// <summary>日志用的实现名（<c>Sdk</c> / <c>Memory(fake)</c>）。</summary>
        string Name { get; }

        /// <summary>
        /// 发一次拉取。返回 false = 连请求都没受理（未登录 / 编辑器没有 bridge / 上一个还在飞），
        /// <paramref name="error"/> 给原因；调用方据此**直接走本地**，不阻塞任何界面。
        /// </summary>
        bool RequestPull(out string error);

        /// <summary>发一次写回（<paramref name="json"/> = blob 原文）；返回 false 的语义同上。</summary>
        bool RequestPush(string json, out string error);

        /// <summary>每帧轮询一次（没有在飞的请求时返回 <see cref="CloudReply.Pending"/> 的等价空值）。</summary>
        CloudReply Poll();
    }

    /// <summary>
    /// **内存假实现**（编辑器 / 离线断言用）：不开 SDK、不联网，`Data` 就是这个"云端"里的那份档。
    /// 用途：① 编辑器里验收合并 / 防抖 / flush；② <c>tools/cloud-save-assert</c> 的 7 个用例；
    /// ③ 注入失败（<see cref="FailPull"/> / <see cref="FailPush"/> / <see cref="Available"/>）验收降级。
    /// </summary>
    public sealed class MemoryCloudStore : ICloudStore
    {
        /// <summary>"云端"里的那份 blob 原文（null / 空串 = 云端没档）。</summary>
        public string Data;

        /// <summary>能不能用（false = 模拟"SDK 未登录 / 没有 provider"，请求直接不受理）。</summary>
        public bool Available;

        /// <summary>下一次拉取直接失败（失败后自动复位，便于"先失败一次再成功"的用例）。</summary>
        public bool FailPull;

        /// <summary>下一次写回直接失败（同上）。</summary>
        public bool FailPush;

        /// <summary><see cref="FailPull"/> / <see cref="FailPush"/> 用的失败原因。</summary>
        public string FailReason;

        /// <summary>请求到回执之间要经过几次 <see cref="Poll"/>（0 = 下一次轮询就有结果；模拟真机异步）。</summary>
        public int LatencyPolls;

        /// <summary>受理过的拉取次数（验收"一次启动只拉一次"）。</summary>
        public int Pulls;

        /// <summary>受理过的写回次数（**防抖验收的主读数**）。</summary>
        public int Pushes;

        /// <summary>每次写回收到的原文（按顺序；验收"写回内容 = 合并结果"）。</summary>
        public readonly List<string> Pushed;

        private CloudOp _pending;
        private int _waitPolls;
        private CloudReply _reply;
        private bool _hasReply;

        /// <summary>空"云端"（云端没有档）。</summary>
        public MemoryCloudStore()
        {
            Available = true;
            FailReason = "注入的失败（假实现）";
            Pushed = new List<string>(4);
        }

        /// <summary>带一份现成 blob 原文的"云端"。</summary>
        public MemoryCloudStore(string data)
            : this()
        {
            Data = data;
        }

        public string Name
        {
            get { return "Memory(fake)"; }
        }

        public bool RequestPull(out string error)
        {
            error = null;
            if (!Available)
            {
                error = "不可用（假实现：模拟未登录 / 没有 provider）";
                return false;
            }
            if (FailPull)
            {
                FailPull = false;
                error = FailReason;
                return false;
            }
            if (_pending != CloudOp.None)
            {
                error = "上一个请求还在飞（" + _pending + "）";
                return false;
            }
            Pulls++;
            _pending = CloudOp.Pull;
            _waitPolls = LatencyPolls;
            _hasReply = false;
            return true;
        }

        public bool RequestPush(string json, out string error)
        {
            error = null;
            if (!Available)
            {
                error = "不可用（假实现：模拟未登录 / 没有 provider）";
                return false;
            }
            if (FailPush)
            {
                FailPush = false;
                error = FailReason;
                return false;
            }
            if (_pending != CloudOp.None)
            {
                error = "上一个请求还在飞（" + _pending + "）";
                return false;
            }
            Pushes++;
            Pushed.Add(json);
            Data = json;
            _pending = CloudOp.Push;
            _waitPolls = LatencyPolls;
            _hasReply = false;
            return true;
        }

        public CloudReply Poll()
        {
            if (_hasReply) return _reply;
            if (_pending == CloudOp.None) return CloudReply.Pending(CloudOp.None);
            if (_waitPolls > 0)
            {
                _waitPolls--;
                return CloudReply.Pending(_pending);
            }
            _hasReply = true;
            _reply = _pending == CloudOp.Pull
                ? CloudReply.Success(CloudOp.Pull, Data)
                : CloudReply.Success(CloudOp.Push, null);
            _pending = CloudOp.None;
            return _reply;
        }
    }

    /// <summary>
    /// 极简 JSON 读取器（只为解析云存档 blob；不引第三方库 —— 离线编译关只引 netstandard + UnityEngine）。
    /// 支持对象 / 数组 / 字符串 / 数字 / true / false / null 与标准转义；**严格**：
    /// 尾部多余字符、括号不配对、非法字面量一律报错（脏数据必须能被识别成"不能用"）。
    /// </summary>
    internal static class JsonMini
    {
        private const int MaxDepth = 32;

        /// <summary>解析一段 JSON；失败返回 false 并给原因（永不抛）。</summary>
        public static bool TryParse(string text, out object value, out string error)
        {
            value = null;
            error = null;
            if (text == null)
            {
                error = "null 字符串";
                return false;
            }
            int index = 0;
            try
            {
                value = ParseValue(text, ref index, 0);
                SkipWhitespace(text, ref index);
                if (index != text.Length)
                {
                    error = "尾部有多余字符（位置 " + index.ToString(CultureInfo.InvariantCulture) + "）";
                    return false;
                }
            }
            catch (FormatException e)
            {
                error = e.Message;
                return false;
            }
            return true;
        }

        /// <summary>从对象里取一个 int 字段；缺字段 / 类型不对 → 0（脏数据自愈）。</summary>
        public static int IntOf(Dictionary<string, object> map, string key)
        {
            if (map == null || key == null) return 0;
            object raw;
            if (!map.TryGetValue(key, out raw)) return 0;
            int value;
            return TryInt(raw, out value) ? value : 0;
        }

        /// <summary>任意 JSON 数字 → int（double 截断；超范围 / 非数字 → false）。</summary>
        public static bool TryInt(object raw, out int value)
        {
            value = 0;
            if (raw is long)
            {
                long l = (long)raw;
                if (l > int.MaxValue || l < int.MinValue) return false;
                value = (int)l;
                return true;
            }
            if (raw is double)
            {
                double d = (double)raw;
                if (d > int.MaxValue || d < int.MinValue) return false;
                value = (int)d;
                return true;
            }
            return false;
        }

        /// <summary>任意 JSON 数字 → long（double 截断）。</summary>
        public static bool TryLong(object raw, out long value)
        {
            value = 0L;
            if (raw is long)
            {
                value = (long)raw;
                return true;
            }
            if (raw is double)
            {
                value = (long)(double)raw;
                return true;
            }
            return false;
        }

        private static void SkipWhitespace(string text, ref int index)
        {
            while (index < text.Length)
            {
                char c = text[index];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') { index++; continue; }
                break;
            }
        }

        private static object ParseValue(string text, ref int index, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("嵌套过深");
            SkipWhitespace(text, ref index);
            if (index >= text.Length) throw new FormatException("意外结束");
            char c = text[index];
            if (c == '{') return ParseObject(text, ref index, depth);
            if (c == '[') return ParseArray(text, ref index, depth);
            if (c == '"') return ParseString(text, ref index);
            if (c == 't') { Expect(text, ref index, "true"); return true; }
            if (c == 'f') { Expect(text, ref index, "false"); return false; }
            if (c == 'n') { Expect(text, ref index, "null"); return null; }
            if (c == '-' || c == '+' || (c >= '0' && c <= '9')) return ParseNumber(text, ref index);
            throw new FormatException("非法字符 '" + c + "'（位置 " + index.ToString(CultureInfo.InvariantCulture) + "）");
        }

        private static Dictionary<string, object> ParseObject(string text, ref int index, int depth)
        {
            Dictionary<string, object> map = new Dictionary<string, object>(8);
            index++;
            SkipWhitespace(text, ref index);
            if (index < text.Length && text[index] == '}')
            {
                index++;
                return map;
            }
            while (true)
            {
                SkipWhitespace(text, ref index);
                if (index >= text.Length) throw new FormatException("对象没有结束");
                if (text[index] != '"') throw new FormatException("对象键必须是字符串");
                string key = ParseString(text, ref index);
                SkipWhitespace(text, ref index);
                if (index >= text.Length || text[index] != ':') throw new FormatException("缺少 ':'");
                index++;
                map[key] = ParseValue(text, ref index, depth + 1);
                SkipWhitespace(text, ref index);
                if (index >= text.Length) throw new FormatException("对象没有结束");
                if (text[index] == ',') { index++; continue; }
                if (text[index] == '}') { index++; return map; }
                throw new FormatException("对象里出现意外字符 '" + text[index] + "'");
            }
        }

        private static List<object> ParseArray(string text, ref int index, int depth)
        {
            List<object> list = new List<object>(4);
            index++;
            SkipWhitespace(text, ref index);
            if (index < text.Length && text[index] == ']')
            {
                index++;
                return list;
            }
            while (true)
            {
                list.Add(ParseValue(text, ref index, depth + 1));
                SkipWhitespace(text, ref index);
                if (index >= text.Length) throw new FormatException("数组没有结束");
                if (text[index] == ',') { index++; continue; }
                if (text[index] == ']') { index++; return list; }
                throw new FormatException("数组里出现意外字符 '" + text[index] + "'");
            }
        }

        private static string ParseString(string text, ref int index)
        {
            index++;
            StringBuilder sb = new StringBuilder(16);
            while (true)
            {
                if (index >= text.Length) throw new FormatException("字符串没有结束");
                char c = text[index++];
                if (c == '"') return sb.ToString();
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                if (index >= text.Length) throw new FormatException("转义没有结束");
                char esc = text[index++];
                switch (esc)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (index + 4 > text.Length) throw new FormatException("\\u 转义不完整");
                        int code;
                        if (!int.TryParse(text.Substring(index, 4), NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture, out code))
                        {
                            throw new FormatException("\\u 转义不是十六进制");
                        }
                        sb.Append((char)code);
                        index += 4;
                        break;
                    default:
                        throw new FormatException("未知转义 '\\" + esc + "'");
                }
            }
        }

        private static object ParseNumber(string text, ref int index)
        {
            int start = index;
            bool fractional = false;
            while (index < text.Length)
            {
                char c = text[index];
                if (c >= '0' && c <= '9') { index++; continue; }
                if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') { fractional = true; index++; continue; }
                break;
            }
            if (index == start) throw new FormatException("缺少数字");
            string raw = text.Substring(start, index - start);
            if (!fractional)
            {
                long integer;
                if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out integer)) return integer;
            }
            double number;
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return number;
            throw new FormatException("非法数字 '" + raw + "'");
        }

        private static void Expect(string text, ref int index, string literal)
        {
            if (index + literal.Length > text.Length
                || string.CompareOrdinal(text, index, literal, 0, literal.Length) != 0)
            {
                throw new FormatException("缺少字面量 '" + literal + "'");
            }
            index += literal.Length;
        }
    }
}
