using System;
using System.IO;
using UnityEngine;
using PoseSnake.Input;

namespace PoseSnake.Boot
{
    /// <summary>
    /// 每个真人槽位一份 <see cref="PoseLog"/>，并给每个槽位一个**独立的落盘子目录**。
    /// 玩法职责（堵 HANDOFF §6「双人两个 PoseLog 同秒导出会同名覆盖」这个已知缺口）：
    ///   · <see cref="PoseLog"/> 的文件名契约固定为 pose-snake-log-YYYYMMDD-HHMMSS.json，
    ///     文件名里没有槽位段，所以只能由调用方给不同目录 ——
    ///     Application.persistentDataPath/pose-log/slot0、.../pose-log/slot1；
    ///   · 采样仍然走 PoseLog.Sample（35 列 / 50ms 节流 / 30000 环形上限都是它自己的事），本类只管槽位与目录；
    ///   · 不参与任何判定；落盘失败只记 warning，绝不影响游戏。
    /// </summary>
    internal sealed class PoseLogSlots
    {
        /// <summary>落盘根目录名（在 Application.persistentDataPath 下）。</summary>
        public const string RootFolderName = "pose-log";

        /// <summary>每个槽位的子目录名前缀，最终目录 = …/pose-log/slot&lt;index&gt;。</summary>
        public const string SlotFolderPrefix = "slot";

        private readonly PoseLog[] _logs;
        private readonly string[] _directories;

        /// <summary>建 1~2 份槽位日志（只分配对象与目录，不开始录制；Start 由 Boot 在「摄像头就绪 / 开局」时调）。</summary>
        public PoseLogSlots(int playerCount)
        {
            int n = playerCount >= 2 ? 2 : 1;
            _logs = new PoseLog[n];
            _directories = new string[n];
            for (int i = 0; i < n; i++)
            {
                _logs[i] = new PoseLog();
                _directories[i] = EnsureSlotDirectory(i);
            }
        }

        /// <summary>槽位数量（1 / 2）。</summary>
        public int Count
        {
            get { return _logs.Length; }
        }

        /// <summary>取某个槽位的日志实例（越界返回 null；UI 的设置面板用 slot0）。</summary>
        public PoseLog Log(int slot)
        {
            if (slot < 0 || slot >= _logs.Length) return null;
            return _logs[slot];
        }

        /// <summary>某个槽位的落盘目录（导出时用；目录在构造时已确保存在）。</summary>
        public string DirectoryOf(int slot)
        {
            if (slot < 0 || slot >= _logs.Length) return null;
            return _directories[slot];
        }

        /// <summary>开一段新录制（摄像头就绪 / 开局 / 再来一局）：两个槽位各自开，互不影响。</summary>
        public void StartAll()
        {
            for (int i = 0; i < _logs.Length; i++) _logs[i].Start();
        }

        /// <summary>采样一帧（Boot 在输入采样之后调）；槽位越界直接忽略。</summary>
        public void Sample(int slot, PoseDebug debug, PoseLogWorld world)
        {
            if (slot < 0 || slot >= _logs.Length) return;
            _logs[slot].Sample(debug, world);
        }

        /// <summary>
        /// 把所有有记录的槽位导出为 JSON（各自落到 slot0 / slot1 子目录，同秒导出也不会互相覆盖）。
        /// 返回实际导出的槽位数；任何 IO 异常都被吞成 warning。
        /// </summary>
        public int ExportAll()
        {
            int exported = 0;
            for (int i = 0; i < _logs.Length; i++)
            {
                PoseLog log = _logs[i];
                if (log == null || log.Count <= 0) continue;
                try
                {
                    PoseLogExport export = log.ExportJson(_directories[i]);
                    exported++;
                    Debug.Log("[Boot] 体感日志 slot" + i + " → " + export.Path
                        + "（" + export.Records + " 条 / " + export.Bytes + " 字节）");
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Boot] 体感日志 slot" + i + " 导出失败："
                        + e.GetType().Name + ": " + e.Message);
                }
            }
            return exported;
        }

        /// <summary>
        /// 确保 …/pose-log/slot&lt;index&gt; 存在并返回它。
        /// 失败时退回 Application.persistentDataPath 根目录：宁可同名覆盖，也不能让日志功能整体不可用。
        /// </summary>
        private static string EnsureSlotDirectory(int slot)
        {
            string root = Application.persistentDataPath;
            string slotDir = null;
            try
            {
                slotDir = Path.Combine(Path.Combine(root, RootFolderName), SlotFolderPrefix + slot);
                if (!Directory.Exists(slotDir)) Directory.CreateDirectory(slotDir);
                return slotDir;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Boot] 体感日志目录创建失败（" + e.GetType().Name + ": " + e.Message
                    + "），slot" + slot + " 退回 persistentDataPath 根目录：" + root);
                return root;
            }
        }
    }
}
