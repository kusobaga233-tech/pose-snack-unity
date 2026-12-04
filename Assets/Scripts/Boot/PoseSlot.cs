using System;
using PoseSnake.Core;
using PoseSnake.Input;

namespace PoseSnake.Boot
{
    /// <summary>
    /// 一个真人槽位的输入来源（产品路径只有 SDK 骨骼一条：没有键盘兜底）。
    /// 玩法职责：
    ///   · 产品路径：<see cref="CreateSdk"/> 申请这一槽位的 SDK 骨骼源；申请失败 → <see cref="HasSource"/> 为 false，
    ///     BootFlow 据此显示失败卡片 + 遥控器「重新尝试」，绝不偷偷换成键盘；
    ///   · 编辑器路径：<see cref="CreateDevKeyboard"/> 走 <c>DevKeyboard</c>（整文件 #if UNITY_EDITOR，打包后不存在），
    ///     让开发者没接摄像头也能自测 / 截图；
    ///   · 本类只做「持有 + 转发 + 失败原因」，状态机在 BootFlow。
    /// 为什么不再用 Input/PoseSourceRouter：那个路由器在 SDK 硬不可用时会**自动**落到键盘兜底，
    /// 而 TV 上没有键盘 —— 这条自动回落正是要拆掉的东西（Input/ 不在本任务可改范围内，所以 Boot 侧自建这一层）。
    /// </summary>
    internal sealed class PoseSlot : IDisposable
    {
        private SdkPoseSource _sdk;
        private PoseSourceBase _active;
        private PoseBinder _binder;
        private int _slotIndex;
        private string _unavailable = "";
        private bool _devKeyboard;
        private bool _disposed;

        private PoseSlot()
        {
        }

        /// <summary>
        /// 建一个 SDK 骨骼槽位（失败不抛：原因记在 <see cref="UnavailableReason"/> 里）。
        /// binder 由 BootFlow 按人数建一份、两个槽位共用：绑定表因此**跨槽位共享**，
        /// 天然保证 2P 时两个槽位不会绑到同一个 track id。
        /// </summary>
        public static PoseSlot CreateSdk(int slotIndex, int slotCount, PoseBinder binder)
        {
            PoseSlot slot = new PoseSlot();
            slot._slotIndex = slotIndex;
            try
            {
                slot._sdk = new SdkPoseSource(slotIndex, slotCount, binder);
                // 原版 pose.js 是**无条件** 1-x（预览也 scaleX(-1)）。
                // 真机上 SDK 从不 SetSourceMetadata → MirrorState=Unknown → 我们走 FollowMetadata 时一次都不翻，
                // 实测导致左右反 + 选臂反（真机日志 mir=1 / armR=0，双肩 x 只差 1.5%）。
                // 产品路径统一按原版口径强制镜像；编辑器开发路径不受影响。
                slot._sdk.MirrorStrategy = PoseMirrorMode.ForceMirror;
                slot._active = slot._sdk;
                slot._binder = binder;
            }
            catch (Exception e)
            {
                slot._sdk = null;
                slot._active = null;
                slot._unavailable = e.GetType().Name + ": " + e.Message;
            }
            return slot;
        }

        /// <summary>建一个开发键盘槽位（只有编辑器构建里 DevKeyboard 才存在；产品构建返回无来源）。</summary>
        public static PoseSlot CreateDevKeyboard(int slotIndex, int slotCount)
        {
            PoseSlot slot = new PoseSlot();
            slot._slotIndex = slotIndex;
            slot._active = CreateDevSource(slotIndex, slotCount);
            slot._devKeyboard = slot._active != null;
            if (slot._active == null) slot._unavailable = "dev-keyboard-unavailable";
            return slot;
        }

        private static PoseSourceBase CreateDevSource(int slotIndex, int slotCount)
        {
#if UNITY_EDITOR
            return DevKeyboard.Create(slotIndex, slotCount);
#else
            // 产品构建：DevKeyboard 类型不存在，这条分支恒为「没有来源」。
            // 调用方（BootFlow.EnterKeyboardMode）由 #if UNITY_EDITOR 挡住，产品路径根本走不到这里。
            return null;
#endif
        }

        /// <summary>这一槽位是否真的有一个输入源（false = SDK 申请失败）。</summary>
        public bool HasSource
        {
            get { return _active != null; }
        }

        /// <summary>是否跑在编辑器开发键盘上。</summary>
        public bool DevKeyboardMode
        {
            get { return _devKeyboard; }
        }

        /// <summary>没有来源时的原因（空串 = 正常）。</summary>
        public string UnavailableReason
        {
            get { return _unavailable; }
        }

        /// <summary>SDK 侧是否已有 Provider（false = 相机 / 适配器没起来）。</summary>
        public bool SdkProviderPresent
        {
            get { return _sdk != null && _sdk.ProviderPresent; }
        }

        /// <summary>SDK 侧最近一次调用失败原因（空串 = 正常）。</summary>
        public string TransportError
        {
            get { return _sdk != null ? _sdk.TransportError : ""; }
        }

        /// <summary>本帧诊断快照（无来源时是一份空快照）。</summary>
        public PoseDebug Debug
        {
            get { return _active != null ? _active.Debug : PoseDebug.Empty(); }
        }

        /// <summary>这一槽位当前是不是 SDK 骨骼源（false = 开发键盘 / 没有来源；绑定不适用）。</summary>
        public bool SdkMode
        {
            get { return _sdk != null; }
        }

        /// <summary>
        /// 本帧的绑定快照（绑定 id / 本帧采用的人 / 换人次数 / 丢失进度）。
        /// 开发键盘槽位返回"未绑定"（键盘没有 track id 这个说法）。
        /// </summary>
        public PoseBindSnapshot Bind
        {
            get { return _sdk != null ? _sdk.Bind : PoseBindSnapshot.Empty(_slotIndex); }
        }

        /// <summary>
        /// 本帧原始骨架帧（[JointDump] 一次性转储用；无来源时是默认帧，Detected 等数组为 null）。
        /// 只读：数组是输入源复用的同一份，调用方不要改。
        /// </summary>
        public PosePersonFrame Frame
        {
            get { return _active != null ? _active.Frame : default(PosePersonFrame); }
        }

        internal void SetReadySample(ReadySkeletonSample sample) { if (_sdk != null) _sdk.ReadySample = sample; }
        internal void ClearReadySeat() { if (_sdk != null) _sdk.InvalidatePreparedSeat(); }

        /// <summary>采样一帧（无来源时返回空信号）。</summary>
        public PoseSignal Sample(float realDt)
        {
            if (_disposed || _active == null) return default(PoseSignal);
            return _active.Sample(realDt);
        }

        /// <summary>
        /// 清空内部状态（换人 / 重开一局 / 发车）。
        /// **不动绑定表**：发车（StartRound）会调这里，而"准备阶段锁的那个人"必须延续到局内，
        /// 否则一开局就重新选人 = 又回到"局内绑到别人身上"。
        /// </summary>
        public void Reset()
        {
            if (_active != null) _active.Reset();
        }

        /// <summary>归还 SDK 骨骼句柄（键盘源没有原生资源）。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_sdk != null)
            {
                try
                {
                    _sdk.Dispose();
                }
                catch (Exception)
                {
                    // 释放失败不能打断 Dispose 链（SDK 侧已经不可用的常见表现）
                }
                _sdk = null;
            }
            // 顺手释放这一槽位在共享绑定表里的占位：否则"僵尸绑定"会一直挡住另一个槽位选人
            if (_binder != null)
            {
                try
                {
                    _binder.Release(_slotIndex);
                }
                catch (Exception)
                {
                    // 绑定表只是内存状态，释放失败无所谓
                }
                _binder = null;
            }
            _active = null;
        }
    }
}
