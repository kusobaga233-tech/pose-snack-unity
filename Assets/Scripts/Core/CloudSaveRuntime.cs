using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace PoseSnake.Core
{
    /// <summary>
    /// 云存档的**运行时接线**（拉取 / 合并写回 / 防抖上云 / 降级 / flush）。
    /// 玩法职责：把 <see cref="ICloudStore"/>（传输）、<see cref="CloudMerge"/>（算法）、
    /// <see cref="DemonSave"/>/<see cref="DemonStore"/>（本地权威）三块拼成一条时序：
    /// <code>
    /// [启动 / 选中角色后]  OnIdentity → RequestPull → Tick 轮询 → pull ok → CloudMerge → 云胜的写回本地 → (若与云不一致) 排队回推
    /// [每次本地写档]        DemonStore.SaveFor → NotifyLocalWrite（记本地时间戳 + 置 dirty）
    /// [每帧]                Tick：dirty 满 1.8s 且没有请求在飞 → SetGameSave；5s 没回执 → 降级
    /// [退出 / 回主页]        Flush：dirty 立刻写回，不等防抖
    /// </code>
    ///
    /// 四条硬规则（用户 2026-11-30 拍板，见 docs/CLOUD_SAVE.md）：
    ///   ① **本地权威**：<see cref="IDemonStore"/> 那份永远能单独跑；云失败只是"这局不同步"，绝不丢本地；
    ///   ② **游客不参与**：<see cref="Identity.IsGuest"/> / 账号无角色 → 一次云调用都不发（游客只在内存）；
    ///   ③ **不覆盖更新的本地**：靠 <see cref="CloudMerge"/> 的 Ver + 时间戳；脏数据整份丢弃；
    ///   ④ **不刷盘**：变更只置 dirty，1.8s 防抖窗口内的改动合并成一次 <c>SetGameSave</c>；一个请求在飞时不发第二个。
    /// 纯静态 + 进程级状态（与 <see cref="DemonStore"/> 同一形态：GameLoop 每帧只碰一个入口）。
    /// </summary>
    public static class CloudSaveRuntime
    {
        /// <summary>日志前缀（真机 logcat / 编辑器控制台按 <c>[Cloud]</c> 搜）。</summary>
        public const string LogTag = "[Cloud] ";

        /// <summary>写回防抖（秒）：最后一次改动之后静默这么久才真正 <c>SetGameSave</c>（用户要求 1.5~2s）。</summary>
        public const float DebounceSec = 1.8f;

        /// <summary>
        /// 一个防抖窗口最长能拖多久（秒）：改动一直不停时不会永远不写盘（到点强制写一次）。
        /// 效果 = 常见情况是防抖（静默 1.8s 才写），极端情况退化成「最多每 6s 写一次」。
        /// </summary>
        public const float MaxWindowSec = 6f;

        /// <summary>一次请求等回执的上限（秒）：到点没等到 <c>GameSaveLoaded</c>/<c>GameSaveStored</c> 就降级。</summary>
        public const float OpTimeoutSec = 5f;

        /// <summary>blob 硬上限（字节；SDK 没有公开上限，按 docs/SDK_SAVE_RULES.md §3 我们自己定 4 KB）。</summary>
        public const int MaxPayloadBytes = 4096;

        /// <summary>写回失败后的退避（秒）：不要每帧重试（SDK 明确说"不要频繁调用"）。</summary>
        public const float RetryBackoffSec = 30f;

        /// <summary>连续失败几次就放弃本轮（等下一次变更 / 退出 flush 再试）。</summary>
        public const int MaxPushAttempts = 3;

        /// <summary>本地时间戳键的前缀：完整键 = <c>poseSnakeCloud.&lt;accountId&gt;.SavedAt</c>（Unix 秒）。</summary>
        public const string StampPrefix = "poseSnakeCloud";

        /// <summary>本地时间戳键的字段名。</summary>
        public const string StampField = "SavedAt";

        /// <summary>毫秒 → 秒的进位（时间戳键是 int 秒，见 docs/CLOUD_SAVE.md §2：IDemonStore 只有 int）。</summary>
        private const long MsPerSec = 1000L;

        // ---- 绑定 / 账号态 -----------------------------------------------------
        private static ICloudStore _store;
        private static string _accountId;
        private static RoleRef[] _roles = RoleRef.Empty;

        // ---- 本地时间戳（镜面）------------------------------------------------
        private static long _localSavedAtMs;
        private static long _lastStampMs;

        // ---- 拉取态 -----------------------------------------------------------
        private static bool _pullDone;
        private static bool _pullOk;

        // ---- 在飞 / 防抖 ------------------------------------------------------
        private static CloudOp _inflight;
        private static float _opSec;
        private static float _nowSec;
        private static bool _dirty;
        private static float _dirtySec;
        private static float _dirtyAgeSec;
        private static float _pushBlockedUntilSec;
        private static int _pushAttempts;
        private static int _windowChanges;
        private static int _inflightChanges;
        private static int _pendingBytes;
        private static int _pendingRoles;

        // ---- 读数（Describe / 调试命令 / 验收）--------------------------------
        private static int _pullAttempts;
        private static int _pullFails;
        private static int _pushOks;
        private static int _pushFails;
        private static string _lastRemoteJson;
        private static CloudMergeResult _lastMerge;
        private static string _lastPushJson;
        private static string _lastError;

        private static bool _guestLogged;
        private static bool _oldLocalLogged;

        /// <summary>绑定传输实现（<see cref="BootFlow"/> 构造时调一次；编辑器自测可换成 <see cref="MemoryCloudStore"/>）。</summary>
        public static void Bind(ICloudStore store)
        {
            if (ReferenceEquals(_store, store)) return;
            _store = store;
            ResetAccountState();
            Debug.Log(LogTag + "绑定传输实现：" + (store == null ? "无（纯本地）" : store.Name));
        }

        /// <summary>当前传输实现（调试 / 离线断言读它判"有没有云这条路"）。</summary>
        public static ICloudStore Store
        {
            get { return _store; }
        }

        /// <summary>清空全部运行态（等价于"新进程"；域重载 / 离线断言用）。</summary>
        public static void Reset()
        {
            _store = null;
            ResetAccountState();
            _pullAttempts = 0;
            _pullFails = 0;
            _pushOks = 0;
            _pushFails = 0;
            _guestLogged = false;
        }

        /// <summary>
        /// 这个身份要不要参与云同步：**游客 / 账号无角色 / 没有一个 userId &gt; 0 的角色 → 不参与**
        /// （用户 2026-11-30 拍板：游客只在内存 + 本地，不做转正，所以也没有游客档可上云）。
        /// 纯函数，离线断言与编辑器自测直接读它。
        /// </summary>
        public static bool SyncAllowed(Identity account, RoleRef[] roles)
        {
            if (account == null || account.IsGuest) return false;
            if (string.IsNullOrEmpty(account.AccountId)) return false;
            if (account.AccountId == Identity.GuestAccountId) return false;
            if (roles == null || roles.Length == 0) return false;
            for (int i = 0; i < roles.Length; i++)
            {
                if (roles[i] != null && roles[i].UserId > 0L) return true;
            }
            return false;
        }

        /// <summary>
        /// 身份 / 角色表变化时调（<see cref="BootFlow.SyncIdentity"/> 每帧调一次，幂等）：
        ///   · 游客 / 无角色 → 停止云同步（一次云调用都不发）；
        ///   · 换了账号 → 丢掉上一个账号的全部在飞状态，读本地时间戳，**拉取一次**；
        ///   · 同一账号、还没拉过 → 拉取（启动时的第一次）；
        ///   · 刚才选中了新角色、而上次拉取失败 → 再拉一次（"选中角色后拉一次"）。
        /// </summary>
        public static void OnIdentity(Identity account, RoleRef[] roles, bool roleChanged)
        {
            if (_store == null) return;
            RoleRef[] list = roles != null ? roles : RoleRef.Empty;

            if (!SyncAllowed(account, list))
            {
                if (_accountId != null)
                {
                    DropPending("账号变游客 / 没有角色");
                    ResetAccountState();
                    Debug.Log(LogTag + "游客 / 账号无角色 → 停止云同步（本地档照常，游客只写内存）");
                }
                else if (!_guestLogged)
                {
                    _guestLogged = true;
                    Debug.Log(LogTag + "游客 / 账号无角色 → 不参与云同步（本地档照常）");
                }
                return;
            }
            _guestLogged = false;

            if (_accountId != account.AccountId)
            {
                DropPending("账号=" + _accountId + " → " + account.AccountId);
                ResetAccountState();
                _accountId = account.AccountId;
                _roles = list;
                LoadLocalStamp();
                if (_localSavedAtMs <= 0L && BuildLocalBlob().RoleCount > 0)
                {
                    // 老档（接云之前就有的本地进度）没有云时间戳：记成"现在"，
                    // 免得一份更旧的云档在 Ver 打平时把它盖掉（安全规则：不覆盖更新的本地）
                    _localSavedAtMs = NextStampMs();
                    SaveLocalStamp(false);
                    if (!_oldLocalLogged)
                    {
                        _oldLocalLogged = true;
                        Debug.Log(LogTag + "本地老档没有云时间戳 → 记为当前时间（不让更旧的云档盖掉它）");
                    }
                }
                Debug.Log(LogTag + "账号=" + _accountId + " 角色 " + list.Length.ToString(CultureInfo.InvariantCulture)
                    + " 个 → 拉取云档（本地时间戳=" + StampText(_localSavedAtMs) + "）");
                RequestPull();
                return;
            }

            _roles = list;
            if (!_pullDone)
            {
                RequestPull();
                return;
            }
            if (roleChanged && !_pullOk)
            {
                Debug.Log(LogTag + "选中角色（上次拉取没成功）→ 再拉一次云档");
                RequestPull();
            }
        }

        /// <summary>
        /// 本地写了一份角色档（<see cref="DemonStore.SaveFor"/> 调）：记本地时间戳 + 置 dirty（走防抖）。
        /// **必须在 <see cref="DemonSave.SaveScope"/> 之前调** —— 它只 SetInt，靠随后的 Flush 一起落盘。
        /// 游客 / 别的账号的 scope 一律不认（绝不把别人的档推进这个账号的云）。
        /// </summary>
        public static void NotifyLocalWrite(string scope, DemonProfile profile)
        {
            if (_store == null || _accountId == null || string.IsNullOrEmpty(scope)) return;
            if (!scope.StartsWith(_accountId + DemonSave.ScopeSeparator, StringComparison.Ordinal)) return;
            _localSavedAtMs = NextStampMs();
            SaveLocalStamp(false);
            MarkDirty("本地写档 " + scope);
        }

        /// <summary>
        /// 每帧一次（<see cref="BootFlow.SampleInputs"/> 调）：推进在飞请求的轮询 / 超时，防抖到点就写回。
        /// <paramref name="realDt"/> 是真实帧间隔（暂停也照走：云同步与游戏暂停无关）。
        /// </summary>
        public static void Tick(float realDt)
        {
            float dt = realDt > 0f ? realDt : 0f;
            _nowSec += dt;
            if (_store == null || _accountId == null) return;

            if (_inflight != CloudOp.None)
            {
                _opSec += dt;
                CloudReply reply;
                try
                {
                    reply = _store.Poll();
                }
                catch (Exception e)
                {
                    reply = CloudReply.Failure(_inflight, "轮询异常 " + e.GetType().Name + ": " + e.Message);
                }
                if (reply.Done)
                {
                    Complete(reply);
                    return;
                }
                if (_opSec >= OpTimeoutSec)
                {
                    CloudOp stuck = _inflight;
                    _inflight = CloudOp.None;
                    _opSec = 0f;
                    if (stuck == CloudOp.Pull) FailPull("超时 " + OpTimeoutSec.ToString("F0", CultureInfo.InvariantCulture) + "s 没有回执");
                    else PushFailed("超时 " + OpTimeoutSec.ToString("F0", CultureInfo.InvariantCulture) + "s 没有回执");
                }
                return;
            }

            if (!_dirty) return;
            _dirtySec += dt;
            _dirtyAgeSec += dt;
            if (_dirtySec < DebounceSec && _dirtyAgeSec < MaxWindowSec) return;
            if (_nowSec < _pushBlockedUntilSec) return;
            TryPush(_dirtySec >= DebounceSec ? "防抖到点" : "窗口上限到点");
        }

        /// <summary>
        /// 强制写回（退出 / 暂停进主页调）：不等 1.8s 防抖，立刻 <c>SetGameSave</c>。
        /// 有请求在飞 / 没有改动时只打一行日志 —— **绝不阻塞**（退出路径上没有下一帧可以等回执）。
        /// </summary>
        public static void Flush(string reason)
        {
            string why = string.IsNullOrEmpty(reason) ? "未命名" : reason;
            if (_store == null || _accountId == null)
            {
                Debug.Log(LogTag + "flush（" + why + "）：没有云同步在跑（本地档已落盘）");
                return;
            }
            if (_inflight != CloudOp.None)
            {
                Debug.Log(LogTag + "flush（" + why + "）：有请求在飞（" + _inflight + "）→ 跳过（不阻塞；本地档不受影响）");
                return;
            }
            if (!_dirty)
            {
                Debug.Log(LogTag + "flush（" + why + "）：没有待写回的改动");
                return;
            }
            Debug.Log(LogTag + "flush（" + why + "）→ 立刻写回，不等 "
                + DebounceSec.ToString("F1", CultureInfo.InvariantCulture) + "s 防抖");
            TryPush("flush:" + why);
            if (_inflight == CloudOp.Push)
            {
                Debug.Log(LogTag + "flush 已发出（" + _pendingBytes.ToString(CultureInfo.InvariantCulture)
                    + " 字节）· 进程退出前可能收不到回执（本地档不受影响，下次启动由拉取自愈）");
            }
        }

        /// <summary>一行状态读数（日志 / 调试命令 / 验收）。</summary>
        public static string Describe()
        {
            StringBuilder sb = new StringBuilder(192);
            sb.Append("实现=").Append(_store == null ? "无（纯本地）" : _store.Name);
            sb.Append(" 账号=").Append(_accountId == null ? "游客/未绑定" : _accountId);
            sb.Append(" 角色=").Append(_roles.Length.ToString(CultureInfo.InvariantCulture));
            sb.Append(" 拉取=").Append(_pullDone ? (_pullOk ? "ok" : "失败") : (_inflight == CloudOp.Pull ? "进行中" : "未开始"));
            sb.Append(" 本地时间戳=").Append(StampText(_localSavedAtMs));
            sb.Append(" 待写回=").Append(_dirty
                ? "是（本窗口 " + _windowChanges.ToString(CultureInfo.InvariantCulture) + " 次改动）" : "否");
            sb.Append(" 在飞=").Append(_inflight.ToString());
            sb.Append(" 计数=拉取 ").Append(_pullAttempts.ToString(CultureInfo.InvariantCulture))
                .Append(" 次/失败 ").Append(_pullFails.ToString(CultureInfo.InvariantCulture))
                .Append(" 写回成功 ").Append(_pushOks.ToString(CultureInfo.InvariantCulture))
                .Append(" 次/失败 ").Append(_pushFails.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(_lastError)) sb.Append(" 最近错误=").Append(_lastError);
            return sb.ToString();
        }

        /// <summary>最后一次拉到的云端原文（调试命令打印「拉到的 blob」）。</summary>
        public static string LastRemoteJson
        {
            get { return _lastRemoteJson; }
        }

        /// <summary>最后一次合并的决策表（调试命令打印「合并决策」）。</summary>
        public static CloudMergeResult LastMerge
        {
            get { return _lastMerge; }
        }

        /// <summary>最后一次写回的原文（调试命令打印「写回结果」）。</summary>
        public static string LastPushJson
        {
            get { return _lastPushJson; }
        }

        /// <summary>最近一次失败原因（null = 没有）。</summary>
        public static string LastError
        {
            get { return _lastError; }
        }

        /// <summary>当前参与云同步的账号（null = 游客 / 未绑定）。</summary>
        public static string AccountId
        {
            get { return _accountId; }
        }

        /// <summary>本地镜面时间戳（ms；0 = 未知）。</summary>
        public static long LocalSavedAtMs
        {
            get { return _localSavedAtMs; }
        }

        // ------------------------------------------------------------------
        // 内部：请求 / 回执
        // ------------------------------------------------------------------

        /// <summary>发一次拉取（一个请求在飞时不发第二个）。</summary>
        private static bool RequestPull()
        {
            if (_store == null || _accountId == null) return false;
            if (_inflight != CloudOp.None) return false;
            string error;
            bool ok;
            try
            {
                ok = _store.RequestPull(out error);
            }
            catch (Exception e)
            {
                ok = false;
                error = "异常 " + e.GetType().Name + ": " + e.Message;
            }
            _pullAttempts++;
            if (!ok)
            {
                FailPull(error);
                return false;
            }
            _inflight = CloudOp.Pull;
            _opSec = 0f;
            return true;
        }

        /// <summary>拉取失败 / 超时：**本局完全走本地**，日志一行，不重试（等身份变化或选中角色再拉）。</summary>
        private static void FailPull(string reason)
        {
            _pullFails++;
            _pullDone = true;
            _pullOk = false;
            _inflight = CloudOp.None;
            _opSec = 0f;
            _lastError = Clean(reason);
            Debug.Log(LogTag + "pull failed → local · 拉取失败，本局用本地（原因：" + _lastError + "）");
        }

        /// <summary>处理一个终态回执。</summary>
        private static void Complete(CloudReply reply)
        {
            _inflight = CloudOp.None;
            _opSec = 0f;
            if (reply.Op == CloudOp.Pull)
            {
                if (!reply.Ok) FailPull(reply.Error);
                else ApplyRemote(reply.Data);
                return;
            }
            if (reply.Op == CloudOp.Push)
            {
                if (!reply.Ok) PushFailed(reply.Error);
                else PushOk();
            }
        }

        /// <summary>拿到云端原文：合并 → 云胜的写回本地 → 与云不一致就排队回推（自愈）。</summary>
        private static void ApplyRemote(string json)
        {
            _pullDone = true;
            _pullOk = true;
            _lastRemoteJson = json;

            CloudBlob local = BuildLocalBlob();
            CloudMergeResult merge = CloudMerge.Merge(json, local, _localSavedAtMs);
            _lastMerge = merge;

            Debug.Log(LogTag + "pull ok roles=" + merge.RemoteRoles.ToString(CultureInfo.InvariantCulture)
                + " savedAt=" + merge.RemoteSavedAtUnixMs.ToString(CultureInfo.InvariantCulture)
                + (merge.RemoteDiscarded ? "（脏数据）" : string.Empty));

            if (merge.RemoteDiscarded)
            {
                Debug.LogWarning(LogTag + "脏 JSON → 丢弃云端那份、保留本地（原因：" + Clean(merge.RemoteError) + "）");
            }

            for (int i = 0; i < merge.Decisions.Count; i++)
            {
                CloudMergeDecision d = merge.Decisions[i];
                CloudRole mine = local.Get(d.UserId);
                CloudRole theirs = merge.Remote != null ? merge.Remote.Get(d.UserId) : null;
                Debug.Log(LogTag + "合并 userId=" + d.UserId.ToString(CultureInfo.InvariantCulture)
                    + " → " + (d.Side == CloudMergeSide.Remote ? "云" : "本地")
                    + " · " + d.Reason
                    + " · 本地[" + (mine != null ? mine.Brief() : "无") + "]"
                    + " 云[" + (theirs != null ? theirs.Brief() : "无") + "]");
            }
            Debug.Log(LogTag + "合并结论：" + merge.Brief());

            if (merge.WriteLocal > 0) WriteMergedToLocal(merge);
            if (merge.NeedPush)
            {
                Debug.Log(LogTag + "合并结果与云不一致 → 排队回推（同一套 "
                    + DebounceSec.ToString("F1", CultureInfo.InvariantCulture) + "s 防抖）");
                MarkDirty("拉取后自愈");
            }
        }

        /// <summary>把「云胜」的那几个角色写回本地槽（本地权威的那几个字都不动）。</summary>
        private static void WriteMergedToLocal(CloudMergeResult merge)
        {
            IDemonStore disk = DemonStore.Disk;
            if (disk == null || merge == null || merge.Merged == null) return;
            int written = 0;
            for (int i = 0; i < merge.Decisions.Count; i++)
            {
                CloudMergeDecision d = merge.Decisions[i];
                if (d.Side != CloudMergeSide.Remote) continue;
                string scope = DemonSave.ScopeOf(_accountId, d.UserId);
                CloudRole role = merge.Merged.Get(d.UserId);
                if (scope == null || role == null) continue;
                DemonProfile profile = role.ToProfile();
                DemonSave.SaveScope(disk, scope, profile);
                written++;
                Debug.Log(LogTag + "写回本地 " + scope + " ← 云（" + profile.Points.ToString(CultureInfo.InvariantCulture)
                    + " 分 / " + DemonTier.NameOf(profile.Tier) + " / "
                    + profile.Games.ToString(CultureInfo.InvariantCulture) + " 局）");
            }
            if (written > 0)
            {
                if (merge.MergedSavedAtUnixMs > _localSavedAtMs) _localSavedAtMs = merge.MergedSavedAtUnixMs;
                SaveLocalStamp(true);
                Debug.Log(LogTag + "本地槽已写回 " + written.ToString(CultureInfo.InvariantCulture)
                    + " 个角色（下一次读档即生效；座位上的读档在下一帧按它读）");
            }
        }

        /// <summary>把本地各角色槽读成一份 blob（只含"真的写过档"的角色，空角色不占位、也不上云）。</summary>
        private static CloudBlob BuildLocalBlob()
        {
            CloudBlob blob = new CloudBlob();
            blob.SavedAtUnixMs = _localSavedAtMs;
            IDemonStore disk = DemonStore.Disk;
            if (disk == null || _accountId == null) return blob;
            RoleRef[] roles = _roles;
            for (int i = 0; i < roles.Length; i++)
            {
                RoleRef role = roles[i];
                if (role == null || role.UserId <= 0L) continue;
                string scope = DemonSave.ScopeOf(_accountId, role.UserId);
                if (scope == null) continue;
                CloudRole cloudRole = CloudRole.FromProfile(DemonSave.LoadScope(disk, scope));
                if (cloudRole.IsEmpty) continue;
                blob.Set(role.UserId, cloudRole);
            }
            return blob;
        }

        /// <summary>置 dirty（第一次打一行"入队"，同一窗口内的后续改动只打一行"合并"）。</summary>
        private static void MarkDirty(string why)
        {
            if (_windowChanges == 0)
            {
                _dirty = true;
                _dirtyAgeSec = 0f;
                Debug.Log(LogTag + "变更入队（" + why + "）· 防抖 "
                    + DebounceSec.ToString("F1", CultureInfo.InvariantCulture) + "s：窗口内的改动合并成一次写回");
            }
            else
            {
                Debug.Log(LogTag + "防抖合并：本窗口第 "
                    + (_windowChanges + 1).ToString(CultureInfo.InvariantCulture) + " 次改动（仍然只写一次）");
            }
            _dirtySec = 0f;      // 每一次改动都重新计时（trailing edge：静默满 1.8s 才写）
            _windowChanges++;
        }

        /// <summary>真正发一次 <c>SetGameSave</c>（体积超限 / 空档 / 请求在飞都在这里挡掉）。</summary>
        private static void TryPush(string why)
        {
            if (_store == null || _accountId == null) return;
            if (_inflight != CloudOp.None) return;

            CloudBlob blob = BuildLocalBlob();
            if (blob.RoleCount == 0)
            {
                _dirty = false;
                _dirtySec = 0f;
                _dirtyAgeSec = 0f;
                _windowChanges = 0;
                Debug.Log(LogTag + "没有可写回的角色档 → 跳过写回（绝不用空包清空云端）");
                return;
            }
            blob.SavedAtUnixMs = NextStampMs();
            string json = blob.ToJson();
            int bytes = Encoding.UTF8.GetByteCount(json);
            if (bytes > MaxPayloadBytes)
            {
                _dirty = false;
                _dirtySec = 0f;
                _dirtyAgeSec = 0f;
                _windowChanges = 0;
                Debug.LogWarning(LogTag + "写回取消：blob " + bytes.ToString(CultureInfo.InvariantCulture)
                    + " 字节 > 上限 " + MaxPayloadBytes.ToString(CultureInfo.InvariantCulture)
                    + "（云端那份保持不动，本地照旧）");
                return;
            }

            string error;
            bool ok;
            try
            {
                ok = _store.RequestPush(json, out error);
            }
            catch (Exception e)
            {
                ok = false;
                error = "异常 " + e.GetType().Name + ": " + e.Message;
            }
            if (!ok)
            {
                PushFailed(error);
                return;
            }

            _inflight = CloudOp.Push;
            _opSec = 0f;
            _dirty = false;
            _dirtySec = 0f;
            _dirtyAgeSec = 0f;
            _inflightChanges = _windowChanges;
            _windowChanges = 0;
            _lastPushJson = json;
            _pendingBytes = bytes;
            _pendingRoles = blob.RoleCount;
            if (_inflightChanges > 1)
            {
                Debug.Log(LogTag + "写回已发出（" + why + "）· 本窗口合并 "
                    + _inflightChanges.ToString(CultureInfo.InvariantCulture) + " 次改动");
            }
        }

        /// <summary>写回成功：更新本地时间戳（本地与云又一致了），日志带字节数。</summary>
        private static void PushOk()
        {
            _pushOks++;
            _pushAttempts = 0;
            _localSavedAtMs = _lastStampMs;
            SaveLocalStamp(true);
            string suffix = _inflightChanges > 1
                ? " · 合并 " + _inflightChanges.ToString(CultureInfo.InvariantCulture) + " 次改动"
                : string.Empty;
            Debug.Log(LogTag + "push ok bytes=" + _pendingBytes.ToString(CultureInfo.InvariantCulture)
                + " roles=" + _pendingRoles.ToString(CultureInfo.InvariantCulture) + suffix);
            _inflightChanges = 0;
        }

        /// <summary>写回失败：**本地一律不受影响**；退避 30s 重试，连续 3 次放弃本轮。</summary>
        private static void PushFailed(string reason)
        {
            _pushFails++;
            _inflight = CloudOp.None;
            _opSec = 0f;
            _lastError = Clean(reason);

            _dirty = true;
            _dirtySec = 0f;
            _dirtyAgeSec = 0f;
            _windowChanges += _inflightChanges;
            _inflightChanges = 0;
            _pushAttempts++;
            if (_pushAttempts >= MaxPushAttempts)
            {
                _pushAttempts = 0;
                _dirty = false;
                _dirtySec = 0f;
                _dirtyAgeSec = 0f;
                _windowChanges = 0;
                Debug.LogWarning(LogTag + "push failed → 本地不受影响（原因：" + _lastError + "）；连续 "
                    + MaxPushAttempts.ToString(CultureInfo.InvariantCulture)
                    + " 次失败 → 本轮放弃（下一次变更 / 退出 flush 再试）");
                return;
            }
            _pushBlockedUntilSec = _nowSec + RetryBackoffSec;
            Debug.LogWarning(LogTag + "push failed → 本地不受影响（原因：" + _lastError + "）；"
                + RetryBackoffSec.ToString("F0", CultureInfo.InvariantCulture) + "s 后重试（第 "
                + _pushAttempts.ToString(CultureInfo.InvariantCulture) + "/"
                + MaxPushAttempts.ToString(CultureInfo.InvariantCulture) + " 次）");
        }

        // ------------------------------------------------------------------
        // 内部：状态 / 时间戳 / 小工具
        // ------------------------------------------------------------------

        /// <summary>清掉"账号级运行态"（计数与"游客日志打过没"不清）。</summary>
        private static void ResetAccountState()
        {
            _accountId = null;
            _roles = RoleRef.Empty;
            _localSavedAtMs = 0L;
            _lastStampMs = 0L;
            _pullDone = false;
            _pullOk = false;
            _inflight = CloudOp.None;
            _opSec = 0f;
            _dirty = false;
            _dirtySec = 0f;
            _dirtyAgeSec = 0f;
            _pushBlockedUntilSec = 0f;
            _pushAttempts = 0;
            _windowChanges = 0;
            _inflightChanges = 0;
            _pendingBytes = 0;
            _pendingRoles = 0;
            _lastRemoteJson = null;
            _lastMerge = null;
            _lastPushJson = null;
        }

        /// <summary>账号变了 / 变游客：待写回的那份**不能**推给新账号（那是上一个账号的档），丢掉并告警。</summary>
        private static void DropPending(string why)
        {
            if (!_dirty && _inflight == CloudOp.None) return;
            Debug.LogWarning(LogTag + "丢弃待写回改动（" + why + "）· 上一个账号的档不能写进这个账号"
                + "（本机档仍在，下次进那个账号时会重新合并）");
        }

        /// <summary>本地时间戳键：<c>poseSnakeCloud.&lt;accountId&gt;.SavedAt</c>（Unix 秒）。</summary>
        public static string StampKey(string accountId)
        {
            if (string.IsNullOrEmpty(accountId)) return null;
            return StampPrefix + DemonSave.ScopeSeparator + accountId + DemonSave.ScopeSeparator + StampField;
        }

        /// <summary>读本地镜面时间戳（没有 = 0 = 未知）。</summary>
        private static void LoadLocalStamp()
        {
            _localSavedAtMs = 0L;
            _lastStampMs = 0L;
            IDemonStore disk = DemonStore.Disk;
            string key = StampKey(_accountId);
            if (disk == null || key == null) return;
            int sec = disk.Load(key);
            if (sec > 0)
            {
                _localSavedAtMs = (long)sec * MsPerSec;
                _lastStampMs = _localSavedAtMs;
            }
        }

        /// <summary>写本地镜面时间戳（<paramref name="flush"/> = 立刻落盘；false 表示靠随后的 SaveScope 一起落）。</summary>
        private static void SaveLocalStamp(bool flush)
        {
            IDemonStore disk = DemonStore.Disk;
            string key = StampKey(_accountId);
            if (disk == null || key == null) return;
            long sec = _localSavedAtMs / MsPerSec;
            if (sec < 0L) sec = 0L;
            if (sec > int.MaxValue) sec = int.MaxValue;
            disk.Save(key, (int)sec);
            if (flush) disk.Flush();
        }

        /// <summary>下一个"now"毫秒（设备时钟回拨时保证单调递增，绝不让新档比旧档看起来更旧）。</summary>
        private static long NextStampMs()
        {
            long now = DateTime.UtcNow.Ticks / 10000L - 62135596800000L;
            if (now <= _lastStampMs) now = _lastStampMs + 1L;
            _lastStampMs = now;
            if (now > _localSavedAtMs) _localSavedAtMs = now;
            return now;
        }

        /// <summary>时间戳读数：0 写成「0（未知）」，免得日志里看不出"没有时间戳"。</summary>
        private static string StampText(long ms)
        {
            if (ms <= 0L) return "0（未知）";
            return ms.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>失败原因归一：null / 空串 → 「未知」。</summary>
        private static string Clean(string reason)
        {
            return string.IsNullOrEmpty(reason) ? "未知" : reason;
        }

        /// <summary>域重载 / 重新进 Play：丢掉上一轮的云同步状态（与 <see cref="IdentityService"/> 同一处理）。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Reset();
        }
    }
}
