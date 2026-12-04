using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace PoseSnake.Core
{
    /// <summary>一条合并用例的结果（`tools/cloud-save-assert` 与编辑器日志共用这一份）。</summary>
    public sealed class CloudCaseResult
    {
        /// <summary>编号（①…⑦）。</summary>
        public string Id;

        /// <summary>用例名（中文，验收表格照抄）。</summary>
        public string Name;

        /// <summary>过了没有。</summary>
        public bool Pass;

        /// <summary>观测到的读数（失败时就是证据）。</summary>
        public string Detail;
    }

    /// <summary>
    /// 云存档的**自测 / 调试命令**（不碰界面、不改存档、不依赖 SDK 是否可用）。
    /// 玩法职责：
    ///   ① <see cref="CreateStore"/> —— 选传输实现：默认真机 <see cref="SdkCloudStore"/>，
    ///      编辑器里放 <c>Temp/dev-cloud.on</c> 就换成 <see cref="MemoryCloudStore"/>（不开 SDK 也能看整条时序）；
    ///   ② <see cref="Dump"/> —— 打印「拉到的 blob / 合并决策 / 写回结果」三段；
    ///   ③ <see cref="RunMergeCases"/> —— 7 个合并用例（**纯逻辑，离线可跑**，`tools/cloud-save-assert` 调的就是它）。
    /// </summary>
    public static class CloudSaveDebug
    {
        /// <summary>日志前缀（调试命令的输出按它搜）。</summary>
        public const string LogTag = "[CloudDbg] ";

        /// <summary>编辑器自测标记：存在就用内存假实现（与 <c>Temp/dev-identity-roles.on</c> 同一套约定）。</summary>
        public const string DevStoreMarker = "Temp/dev-cloud.on";

        /// <summary>可选的假云端数据（不存在就用 <see cref="DevRemoteJson"/> 里那份固定的）。</summary>
        public const string DevRemotePath = "Temp/dev-cloud.json";

        /// <summary>
        /// 选一个传输实现给 <see cref="CloudSaveRuntime.Bind"/>：
        /// 编辑器自测标记存在 → 内存假实现（带一份"云上已经有档"的数据，便于看合并）；
        /// 否则 → 真机 SDK（编辑器里会自己降级成"拉取失败，本局用本地"）。
        /// </summary>
        public static ICloudStore CreateStore()
        {
            if (DevFilePresent(DevStoreMarker))
            {
                string json = ReadDevRemote();
                Debug.Log(LogTag + "开发标记 " + DevStoreMarker + " → 用内存假云端（blob "
                    + (json == null ? 0 : json.Length) + " 字符）· 本进程不碰 SDK 存档");
                return new MemoryCloudStore(json);
            }
            return new SdkCloudStore();
        }

        /// <summary>一行状态（任何时候都能打，不含玩家可见文案）。</summary>
        public static string Describe()
        {
            return CloudSaveRuntime.Describe();
        }

        /// <summary>
        /// 三段调试打印：**拉到的 blob / 合并决策 / 写回结果**。
        /// 每段都有"没有"的明确说法，不会打出半行。
        /// </summary>
        public static string Dump()
        {
            StringBuilder sb = new StringBuilder(512);
            sb.Append(LogTag).Append("状态：").Append(CloudSaveRuntime.Describe()).Append('\n');

            sb.Append(LogTag).Append("拉到的 blob：");
            string remote = CloudSaveRuntime.LastRemoteJson;
            if (remote == null)
            {
                sb.Append("（还没拉到）");
            }
            else if (remote.Length == 0)
            {
                sb.Append("（云端没有档：空串）");
            }
            else
            {
                sb.Append(remote.Length).Append(" 字符\n");
                AppendBlobLines(sb, remote);
            }
            sb.Append('\n');

            CloudMergeResult merge = CloudSaveRuntime.LastMerge;
            sb.Append(LogTag).Append("合并决策：");
            if (merge == null)
            {
                sb.Append("（还没合并过）");
            }
            else
            {
                sb.Append(merge.Brief()).Append('\n');
                for (int i = 0; i < merge.Decisions.Count; i++)
                {
                    CloudMergeDecision d = merge.Decisions[i];
                    sb.Append("  userId=").Append(d.UserId.ToString(CultureInfo.InvariantCulture))
                        .Append(" → ").Append(d.Side == CloudMergeSide.Remote ? "云" : "本地")
                        .Append(" · ").Append(d.Reason)
                        .Append(" · 本地 Ver ").Append(d.LocalVer.ToString(CultureInfo.InvariantCulture))
                        .Append(" / 云 Ver ").Append(d.RemoteVer.ToString(CultureInfo.InvariantCulture))
                        .Append('\n');
                }
            }

            sb.Append(LogTag).Append("写回结果：");
            string pushed = CloudSaveRuntime.LastPushJson;
            if (pushed == null) sb.Append("（还没写回过）");
            else sb.Append(pushed).Append('\n');

            string error = CloudSaveRuntime.LastError;
            if (!string.IsNullOrEmpty(error)) sb.Append(LogTag).Append("最近错误：").Append(error).Append('\n');
            return sb.ToString();
        }

        /// <summary>把 <see cref="Dump"/> 的整段打出去（编辑器 / 真机 logcat 一次一行前缀，便于 grep）。</summary>
        public static void LogDump()
        {
            string dump = Dump();
            string[] lines = dump.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                Debug.Log(line);
            }
        }

        /// <summary>
        /// 7 个合并用例（①云空+本地有 ②本地空+云有 ③云 Ver 大 ④本地 Ver 大 ⑤Ver 相同云时间戳新
        /// ⑥脏 JSON ⑦游客不参与）+ 2 个附加（⑧Ver 与时间戳都打平 ⑨两边各有一个角色）。
        /// **纯逻辑**：只调 <see cref="CloudMerge"/> / <see cref="CloudBlob"/> / <see cref="CloudSaveRuntime.SyncAllowed"/>，
        /// 不读盘、不发请求、不改任何运行态，所以离线也能跑。
        /// </summary>
        public static List<CloudCaseResult> RunMergeCases()
        {
            List<CloudCaseResult> list = new List<CloudCaseResult>(9);
            list.Add(Case1RemoteEmpty());
            list.Add(Case2LocalEmpty());
            list.Add(Case3RemoteVerBigger());
            list.Add(Case4LocalVerBigger());
            list.Add(Case5RemoteNewer());
            list.Add(Case6DirtyJson());
            list.Add(Case7Guest());
            list.Add(Case8TieKeepsLocal());
            list.Add(Case9Union());
            return list;
        }

        /// <summary>跑一遍用例并逐行打到控制台（编辑器自测用；离线断言自己排版）。</summary>
        public static int LogMergeCases()
        {
            List<CloudCaseResult> cases = RunMergeCases();
            int failed = 0;
            for (int i = 0; i < cases.Count; i++)
            {
                CloudCaseResult c = cases[i];
                if (!c.Pass) failed++;
                Debug.Log(LogTag + (c.Pass ? "PASS " : "FAIL ") + c.Id + " " + c.Name
                    + (c.Pass ? string.Empty : " · " + c.Detail));
            }
            Debug.Log(LogTag + "合并用例：" + (cases.Count - failed).ToString(CultureInfo.InvariantCulture)
                + "/" + cases.Count.ToString(CultureInfo.InvariantCulture) + " 通过");
            return failed;
        }

        /// <summary>验收表格（一行一个用例；离线断言把它写进 UTF-8 日志）。</summary>
        public static string TableText(List<CloudCaseResult> cases)
        {
            if (cases == null) return string.Empty;
            StringBuilder sb = new StringBuilder(cases.Count * 120);
            for (int i = 0; i < cases.Count; i++)
            {
                CloudCaseResult c = cases[i];
                sb.Append(c.Id).Append(' ').Append(c.Name).Append("  ").Append(c.Pass ? "PASS" : "FAIL");
                if (!c.Pass) sb.Append("  [").Append(c.Detail).Append(']');
                else sb.Append("  ").Append(c.Detail);
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        // 用例（固定夹具；时间戳取两个相差很大的常量，跨时区 / 跨机器都稳定）
        // ------------------------------------------------------------------

        /// <summary>较旧的时间戳（2023-11-14 前后，只用于比较大小）。</summary>
        private const long TOld = 1700000000000L;

        /// <summary>较新的时间戳（比 <see cref="TOld"/> 晚 100 秒）。</summary>
        private const long TNew = 1700000100000L;

        /// <summary>① 云空 + 本地有 → 结果 = 本地（并把本地排进回推）。</summary>
        private static CloudCaseResult Case1RemoteEmpty()
        {
            CloudBlob local = new CloudBlob();
            local.Set(1001L, new CloudRole(1000, 2, 1, 5, 1));
            CloudMergeResult merge = CloudMerge.Merge(string.Empty, local, TOld);

            bool ok = merge.Merged.RoleCount == 1
                && merge.Merged.Get(1001L) != null
                && merge.Merged.Get(1001L).Points == 1000
                && merge.Decisions.Count == 1
                && merge.Decisions[0].Side == CloudMergeSide.Local
                && !merge.RemotePresent
                && !merge.RemoteDiscarded
                && merge.NeedPush;
            return Case("①", "云空 + 本地有 → 结果 = 本地", ok, merge);
        }

        /// <summary>② 本地空 + 云有 → 结果 = 云（要写回本地）。</summary>
        private static CloudCaseResult Case2LocalEmpty()
        {
            CloudBlob remote = new CloudBlob();
            remote.SavedAtUnixMs = TNew;
            remote.Set(1002L, new CloudRole(2000, 3, 0, 9, 1));
            CloudMergeResult merge = CloudMerge.Merge(remote.ToJson(), new CloudBlob(), 0L);

            bool ok = merge.Merged.RoleCount == 1
                && merge.Merged.Get(1002L) != null
                && merge.Merged.Get(1002L).Points == 2000
                && merge.FromRemote == 1
                && merge.WriteLocal == 1
                && merge.Decisions[0].Side == CloudMergeSide.Remote
                && !merge.NeedPush;
            return Case("②", "本地空 + 云有 → 结果 = 云", ok, merge);
        }

        /// <summary>③ 云 Ver 大 → 云胜（哪怕云时间戳更旧）。</summary>
        private static CloudCaseResult Case3RemoteVerBigger()
        {
            CloudBlob local = new CloudBlob();
            local.Set(1001L, new CloudRole(100, 1, 0, 1, 1));
            CloudBlob remote = new CloudBlob();
            remote.SavedAtUnixMs = TOld;
            remote.Set(1001L, new CloudRole(900, 2, 0, 4, 2));
            CloudMergeResult merge = CloudMerge.Merge(remote.ToJson(), local, TNew);

            bool ok = merge.Decisions.Count == 1
                && merge.Decisions[0].Side == CloudMergeSide.Remote
                && merge.Merged.Get(1001L).Points == 900
                && merge.WriteLocal == 1
                && !merge.NeedPush;
            return Case("③", "云 Ver 大 → 云胜", ok, merge);
        }

        /// <summary>④ 本地 Ver 大 → 本地胜（哪怕云时间戳更新）。</summary>
        private static CloudCaseResult Case4LocalVerBigger()
        {
            CloudBlob local = new CloudBlob();
            local.Set(1001L, new CloudRole(100, 1, 0, 1, 3));
            CloudBlob remote = new CloudBlob();
            remote.SavedAtUnixMs = TNew;
            remote.Set(1001L, new CloudRole(900, 2, 0, 4, 1));
            CloudMergeResult merge = CloudMerge.Merge(remote.ToJson(), local, TOld);

            bool ok = merge.Decisions.Count == 1
                && merge.Decisions[0].Side == CloudMergeSide.Local
                && merge.Merged.Get(1001L).Points == 100
                && merge.WriteLocal == 0
                && merge.NeedPush;
            return Case("④", "本地 Ver 大 → 本地胜", ok, merge);
        }

        /// <summary>⑤ Ver 相同、云时间戳新 → 云胜。</summary>
        private static CloudCaseResult Case5RemoteNewer()
        {
            CloudBlob local = new CloudBlob();
            local.Set(1001L, new CloudRole(500, 2, 1, 3, 1));
            CloudBlob remote = new CloudBlob();
            remote.SavedAtUnixMs = TNew;
            remote.Set(1001L, new CloudRole(800, 2, 2, 6, 1));
            CloudMergeResult merge = CloudMerge.Merge(remote.ToJson(), local, TOld);

            bool ok = merge.Decisions.Count == 1
                && merge.Decisions[0].Side == CloudMergeSide.Remote
                && merge.Merged.Get(1001L).Points == 800
                && merge.WriteLocal == 1
                && !merge.NeedPush;
            return Case("⑤", "Ver 相同、云时间戳新 → 云胜", ok, merge);
        }

        /// <summary>⑥ 脏 JSON → 丢弃云端那份、保本地。</summary>
        private static CloudCaseResult Case6DirtyJson()
        {
            CloudBlob local = new CloudBlob();
            local.Set(1001L, new CloudRole(1000, 2, 1, 5, 1));
            string broken = "{\"ver\":1,\"savedAtUnixMs\":" + TNew.ToString(CultureInfo.InvariantCulture)
                + ",\"roles\":{\"1001\":{\"Points\":700";
            CloudMergeResult merge = CloudMerge.Merge(broken, local, TOld);

            bool ok = merge.RemoteDiscarded
                && !string.IsNullOrEmpty(merge.RemoteError)
                && merge.FromRemote == 0
                && merge.WriteLocal == 0
                && merge.Merged.Get(1001L) != null
                && merge.Merged.Get(1001L).Points == 1000
                && merge.NeedPush;
            return Case("⑥", "脏 JSON → 丢弃云、保本地", ok, merge);
        }

        /// <summary>⑦ 游客 → 完全不参与（blob 里的游客哨兵键被丢弃 + 策略不放行）。</summary>
        private static CloudCaseResult Case7Guest()
        {
            string json = "{\"ver\":1,\"savedAtUnixMs\":" + TNew.ToString(CultureInfo.InvariantCulture)
                + ",\"roles\":{\"0\":{\"Points\":9999,\"TierBest\":5,\"Streak\":9,\"Games\":99,\"Ver\":9},"
                + "\"-1\":{\"Points\":8888,\"TierBest\":5,\"Streak\":9,\"Games\":99,\"Ver\":9},"
                + "\"1001\":{\"Points\":300,\"TierBest\":1,\"Streak\":0,\"Games\":2,\"Ver\":1}}}";
            CloudBlob blob;
            string error;
            bool parsed = CloudBlob.TryParse(json, out blob, out error);
            CloudMergeResult merge = CloudMerge.Merge(json, new CloudBlob(), 0L);

            bool noGuestRole = true;
            if (parsed && blob != null)
            {
                long[] ids = blob.SortedUserIds();
                for (int i = 0; i < ids.Length; i++) if (ids[i] <= 0L) noGuestRole = false;
                long[] mergedIds = merge.Merged.SortedUserIds();
                for (int i = 0; i < mergedIds.Length; i++) if (mergedIds[i] <= 0L) noGuestRole = false;
            }

            RoleRef[] roles = new RoleRef[] { new RoleRef(1001L, "小明", string.Empty) };
            bool guestAllowed = CloudSaveRuntime.SyncAllowed(Identity.Guest(), roles);
            bool noRoleAllowed = CloudSaveRuntime.SyncAllowed(new Identity("a123", false), RoleRef.Empty);
            bool roleAllowed = CloudSaveRuntime.SyncAllowed(new Identity("a123", false), roles);
            bool guestAccountAllowed = CloudSaveRuntime.SyncAllowed(new Identity(Identity.GuestAccountId, true), roles);

            bool ok = parsed && blob != null && blob.RoleCount == 1 && blob.DroppedKeys == 2
                && merge.Merged.Get(1001L) != null && merge.Merged.RoleCount == 1
                && noGuestRole && !guestAllowed && !noRoleAllowed && roleAllowed && !guestAccountAllowed;
            return Case("⑦", "游客 → 完全不参与", ok, merge,
                "blob 角色 " + (blob != null ? blob.RoleCount.ToString(CultureInfo.InvariantCulture) : "?")
                + " / 丢弃哨兵键 " + (blob != null ? blob.DroppedKeys.ToString(CultureInfo.InvariantCulture) : "?")
                + " / 游客放行=" + YesNo(guestAllowed)
                + " / 无角色放行=" + YesNo(noRoleAllowed)
                + " / 有角色放行=" + YesNo(roleAllowed)
                + (string.IsNullOrEmpty(error) ? string.Empty : " / 解析错误=" + error));
        }

        /// <summary>布尔读数写成「是 / 否」（表格里比 True/False 好读）。</summary>
        private static string YesNo(bool value)
        {
            return value ? "是" : "否";
        }

        /// <summary>⑧（附加）Ver 相同、时间戳也打平 → **留本地**（绝不为了"看起来一样"覆盖本地）。</summary>
        private static CloudCaseResult Case8TieKeepsLocal()
        {
            CloudBlob local = new CloudBlob();
            local.Set(1001L, new CloudRole(500, 2, 1, 3, 1));
            CloudBlob remote = new CloudBlob();
            remote.SavedAtUnixMs = TOld;
            remote.Set(1001L, new CloudRole(800, 2, 2, 6, 1));
            CloudMergeResult merge = CloudMerge.Merge(remote.ToJson(), local, TOld);

            bool ok = merge.Decisions.Count == 1
                && merge.Decisions[0].Side == CloudMergeSide.Local
                && merge.Merged.Get(1001L).Points == 500
                && merge.WriteLocal == 0;
            return Case("⑧", "Ver 与时间戳都打平 → 留本地", ok, merge);
        }

        /// <summary>⑨（附加）云有 A、本地有 B → 并集（各自保留，写回一个、回推一个）。</summary>
        private static CloudCaseResult Case9Union()
        {
            CloudBlob local = new CloudBlob();
            local.Set(1001L, new CloudRole(1000, 2, 1, 5, 1));
            CloudBlob remote = new CloudBlob();
            remote.SavedAtUnixMs = TNew;
            remote.Set(1002L, new CloudRole(2000, 3, 0, 9, 1));
            CloudMergeResult merge = CloudMerge.Merge(remote.ToJson(), local, TOld);

            bool ok = merge.Merged.RoleCount == 2
                && merge.Merged.Get(1001L).Points == 1000
                && merge.Merged.Get(1002L).Points == 2000
                && merge.FromLocal == 1 && merge.FromRemote == 1
                && merge.WriteLocal == 1 && merge.NeedPush;
            return Case("⑨", "云有 A、本地有 B → 并集", ok, merge);
        }

        private static CloudCaseResult Case(string id, string name, bool pass, CloudMergeResult merge)
        {
            return Case(id, name, pass, merge, null);
        }

        private static CloudCaseResult Case(string id, string name, bool pass, CloudMergeResult merge, string extra)
        {
            CloudCaseResult result = new CloudCaseResult();
            result.Id = id;
            result.Name = name;
            result.Pass = pass;
            result.Detail = (merge != null ? merge.Brief() : string.Empty)
                + (extra != null ? " · " + extra : string.Empty);
            return result;
        }

        // ------------------------------------------------------------------
        // 内部：开发标记 / bolt 打印
        // ------------------------------------------------------------------

        /// <summary>调试打印里把一份 blob 原文摊成"每角色一行"。</summary>
        private static void AppendBlobLines(StringBuilder sb, string json)
        {
            CloudBlob blob;
            string error;
            if (!CloudBlob.TryParse(json, out blob, out error))
            {
                sb.Append("  （解析失败：").Append(error).Append("）");
                return;
            }
            if (blob == null) return;
            sb.Append("  ").Append(blob.Brief()).Append('\n');
            long[] ids = blob.SortedUserIds();
            for (int i = 0; i < ids.Length; i++)
            {
                CloudRole role = blob.Get(ids[i]);
                sb.Append("  userId=").Append(ids[i].ToString(CultureInfo.InvariantCulture))
                    .Append(" ").Append(role.Brief()).Append('\n');
            }
        }

        /// <summary>开发标记文件是否存在（异常一律当不存在；打包产物上没有 Temp 目录 → 零影响）。</summary>
        private static bool DevFilePresent(string path)
        {
            try
            {
                return System.IO.File.Exists(path);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>读 <see cref="DevRemotePath"/>；没有 / 读不了就用固定的一份（两个角色，Ver 2 让云胜）。</summary>
        private static string ReadDevRemote()
        {
            try
            {
                if (System.IO.File.Exists(DevRemotePath)) return System.IO.File.ReadAllText(DevRemotePath);
            }
            catch (Exception)
            {
                // 读不了就用下面那份固定的
            }
            return DevRemoteJson();
        }

        /// <summary>开发用的"云上已经有档"：1001 Ver 2（云胜）+ 1002（本地没有 → 用云的）。</summary>
        public static string DevRemoteJson()
        {
            CloudBlob blob = new CloudBlob();
            blob.SavedAtUnixMs = 1764518400000L;
            blob.Set(1001L, new CloudRole(1800, 3, 2, 11, 2));
            blob.Set(1002L, new CloudRole(640, 1, 0, 4, 1));
            return blob.ToJson();
        }
    }
}
