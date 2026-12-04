using System;
using System.Globalization;
using YoudooGame.Core;
using YoudooGame.Platform;

namespace PoseSnake.Core
{
    /// <summary>
    /// 云存档的**真机实现**：<c>YoudooAPI.GetPlatformGameSave()</c> / <c>SetPlatformGameSave(json)</c>
    /// + 平台通知轮询（<c>GetPlatformNotificationsSince</c>）取回执。
    /// 玩法职责：只做"命令 → 回执"的翻译，**不做任何合并 / 决策**（那在 <see cref="CloudMerge"/> 与
    /// <see cref="CloudSaveRuntime"/> 里），所以它能被整段替换成 <see cref="MemoryCloudStore"/> 而不影响逻辑。
    ///
    /// SDK 的四条硬事实（docs/SDK_SAVE_RULES.md，照它写、别猜）：
    ///   ① <c>Get</c>/<c>Set</c> 同步返回的 <c>Result.Ok</c> 只表示**命令已发出**，真实结果只在通知里；
    ///   ② 成功读档的原文在 <c>notification.Data</c>（**不是** <c>Message</c>，成功时 Message 是 null）；
    ///   ③ 通知没有 requestId，所以**一个请求在飞时不发第二个**（<see cref="_pending"/> 挡着）；
    ///   ④ 编辑器里永远拿不到（<c>NotInitialized</c> / <c>unsupported-by-editor-bridge</c>）——
    ///      所有分支都包在 try/catch 里，失败只返回原因，绝不抛给调用方、绝不阻塞界面。
    /// </summary>
    public sealed class SdkCloudStore : ICloudStore
    {
        /// <summary>已经消费到哪个平台通知序号（本类自己一份；通知是环形缓冲，多个消费者各自持有游标是合法的）。</summary>
        private long _seq;

        /// <summary>正在飞的动作（<see cref="CloudOp.None"/> = 没有）。</summary>
        private CloudOp _pending;

        /// <summary>已经拿到的回执（<see cref="_hasReply"/> 为 true 时才有效）。</summary>
        private CloudReply _reply;

        private bool _hasReply;

        /// <summary>日志用的实现名。</summary>
        public string Name
        {
            get { return "Sdk(Get/SetPlatformGameSave)"; }
        }

        /// <summary>发一次 <c>GetGameSave</c>。返回 false = 请求没受理（未登录 / 编辑器 / 异常），调用方直接走本地。</summary>
        public bool RequestPull(out string error)
        {
            error = null;
            if (_pending != CloudOp.None)
            {
                error = "上一个请求还在飞（" + _pending + "）";
                return false;
            }
            try
            {
                // 先把积压的旧通知吃掉：通知没有 requestId，不排空就可能把上一次的回执当成这次的答案
                DrainNotifications();
                Result<bool> result = YoudooGame.Framework.YoudooAPI.GetPlatformGameSave();
                if (!result.Success)
                {
                    error = Describe(result.Error, result.Message);
                    return false;
                }
            }
            catch (Exception e)
            {
                error = "异常 " + e.GetType().Name + ": " + e.Message;
                return false;
            }
            _pending = CloudOp.Pull;
            _hasReply = false;
            return true;
        }

        /// <summary>发一次 <c>SetGameSave</c>。返回 false 的语义同 <see cref="RequestPull"/>。</summary>
        public bool RequestPush(string json, out string error)
        {
            error = null;
            if (_pending != CloudOp.None)
            {
                error = "上一个请求还在飞（" + _pending + "）";
                return false;
            }
            if (string.IsNullOrEmpty(json))
            {
                error = "空 blob（拒绝写入，避免把云端清空）";
                return false;
            }
            try
            {
                DrainNotifications();
                Result<bool> result = YoudooGame.Framework.YoudooAPI.SetPlatformGameSave(json);
                if (!result.Success)
                {
                    error = Describe(result.Error, result.Message);
                    return false;
                }
            }
            catch (Exception e)
            {
                error = "异常 " + e.GetType().Name + ": " + e.Message;
                return false;
            }
            _pending = CloudOp.Push;
            _hasReply = false;
            return true;
        }

        /// <summary>轮询一回（没有在飞的请求时返回 <see cref="CloudOp.None"/> 的 Pending）。</summary>
        public CloudReply Poll()
        {
            if (_hasReply) return _reply;
            if (_pending == CloudOp.None) return CloudReply.Pending(CloudOp.None);

            PlatformNotificationBatch batch;
            try
            {
                batch = YoudooGame.Framework.YoudooAPI.GetPlatformNotificationsSince(_seq);
            }
            catch (Exception e)
            {
                return Finish(false, null, "读平台通知异常 " + e.GetType().Name + ": " + e.Message);
            }

            _seq = batch.NextSequence;
            if (batch.HistoryLost)
            {
                // 环形缓冲被冲掉：这次的回执永远等不到了 → 立刻降级（本地照旧，下一次变更再推）
                return Finish(false, null, "通知序号已过期（history lost）");
            }

            PlatformNotificationRecord[] items = batch.Items;
            if (items == null || items.Length == 0) return CloudReply.Pending(_pending);

            for (int i = 0; i < items.Length; i++)
            {
                PlatformNotification n = items[i].Notification;
                if (_pending == CloudOp.Pull && n.Kind == PlatformNotificationKind.GameSaveLoaded)
                {
                    if (!n.Success) return Finish(false, null, Describe(n.Code, n.Message, n.RawJson));
                    return Finish(true, TextOf(n), null);
                }
                if (_pending == CloudOp.Push && n.Kind == PlatformNotificationKind.GameSaveStored)
                {
                    if (!n.Success) return Finish(false, null, Describe(n.Code, n.Message, n.RawJson));
                    return Finish(true, null, null);
                }
            }
            return CloudReply.Pending(_pending);
        }

        /// <summary>把这个动作标成终态（<paramref name="ok"/> = 成功）。</summary>
        private CloudReply Finish(bool ok, string data, string error)
        {
            _reply = ok ? CloudReply.Success(_pending, data) : CloudReply.Failure(_pending, error);
            _hasReply = true;
            _pending = CloudOp.None;
            return _reply;
        }

        /// <summary>把当前积压的通知读掉、只推进序号（发请求前调一次，避免误认旧回执）。</summary>
        private void DrainNotifications()
        {
            try
            {
                PlatformNotificationBatch batch = YoudooGame.Framework.YoudooAPI.GetPlatformNotificationsSince(_seq);
                _seq = batch.NextSequence;
            }
            catch (Exception)
            {
                // 读不到就保持原序号：Poll 里还会再试，最坏情况是超时降级（本地档不受影响）
            }
        }

        /// <summary>成功读档的原文在 <c>Data</c>；拿不到就按空档处理（云端没档）。</summary>
        private static string TextOf(PlatformNotification n)
        {
            string text = n.Data as string;
            if (text != null) return text;
            if (n.TryGetData<string>(out text)) return text != null ? text : string.Empty;
            return string.Empty;
        }

        /// <summary>失败原因：错误码 + 文案（原生 <c>message</c> 可能为空）。</summary>
        private static string Describe(ErrorCode code, string message)
        {
            string text = code.ToString();
            if (!string.IsNullOrEmpty(message)) text = text + "：" + message;
            return text;
        }

        /// <summary>通知里的失败原因（原生 code / message / rawJson 任一有就带上）。</summary>
        private static string Describe(int code, string message, string rawJson)
        {
            string text = "code=" + code.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(message)) text = text + "：" + message;
            else if (!string.IsNullOrEmpty(rawJson)) text = text + " raw=" + rawJson;
            return text;
        }
    }
}
