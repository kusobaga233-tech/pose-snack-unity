using System;
using UnityEngine;
using PoseSnake.UI;
using CameraImageApi = YoudooGame.CameraImage.CameraImage;
using CameraFrame = YoudooGame.Core.CameraImageFrame;
using CameraFrameResult = YoudooGame.Core.Result<YoudooGame.Core.CameraImageFrame>;
using CameraStatus = YoudooGame.Core.CameraImageStatus;
using CameraOrientation = YoudooGame.Core.CameraImageOrientation;

namespace PoseSnake.Boot
{
    /// <summary>
    /// 相机实时画面 → 镜像框的唯一注入通道（Boot 内部类，不碰 UI 内部结构）。
    /// 玩法职责：
    ///   · 用官方公开 API <c>YoudooGame.CameraImage.CameraImage.GetFrame()</c> 取当前帧的
    ///     <c>CameraImageFrame.Texture</c>（SDK 自己拥有该纹理，本类只读引用、绝不 Destroy）；
    ///   · <b>只在纹理引用变化时</b>调 <see cref="UiRoot.SetCameraTexture"/>：Android 原生 RT 与
    ///     Editor JPEG 解码纹理都是复用同一个 Texture 对象、只更新内容，所以正常运行时整个会话只 set 一次；
    ///   · 双人：同一帧整幅画面同时给 1P / 2P 两个镜像框。镜像框的骨架映射用的是「整幅相机像素坐标 +
    ///     object-fit: cover」，按槽位裁半边会让骨架和画面错位，所以这里不做槽位 UV 裁切；
    ///   · 拿不到帧时先等宽限，再给 UI 传 null（回灰色占位），并打一条带 SDK Status 的 warning，绝不静默；
    ///   · 生命周期：<see cref="End"/> / <see cref="Dispose"/> 先把 UI 纹理引用清空，再调
    ///     <c>CameraImage.Stop()</c> 释放 SDK 侧桥接；不销毁 SDK 拥有的纹理。
    /// 普通 HUD 不读回像素；Ready 另以低频 16x16 探针验证图像。SDK 纹理由 SDK 持有；方向见
    /// <see cref="LogPresentationContractOnce"/> 的一次性日志。
    /// </summary>
    internal sealed class CameraFeed : IDisposable
    {
        /// <summary>产品只有 1P / 2P 两个镜像框（与 UiRoot.SetCameraTexture 的下标范围一致）。</summary>
        private const int MaxSlots = 2;

        /// <summary>
        /// 开始等画面的宽限秒数：超过它还没有第一帧才打「没有相机画面」的 warning。
        /// 启动瞬间 Provider 刚注册、原生桥接还在绑定纹理是正常现象，不能一上来就误报。
        /// </summary>
        private const float FirstFrameWarnSec = 3f;

        /// <summary>
        /// 运行中丢帧的宽限秒数：只有持续丢这么久才把 UI 退回灰色占位，
        /// 避免切前后台 / 单帧解码失败时画面闪一下占位图。
        /// </summary>
        private const float LostFrameClearSec = 1f;

        private readonly UiRoot _ui;
        private readonly ReadyCameraPixels _pixels = new ReadyCameraPixels();
        private CameraFrame _lastFrame;
        private bool _readyPhase;
        private bool _readyAdvanced;
        private double _clock;
        private double _advancedAt = double.NegativeInfinity;
        internal bool ReadyFresh { get; private set; }
        internal long ReadyRevision { get { return _pixels.Revision; } }
        internal string ReadyStatus { get; private set; }
        internal long ReadyFrameId { get { return ReadyFresh ? _lastFrame.FrameId : -1; } }

        internal void BeginReadyPhase()
        {
            _readyPhase = true;
            InvalidateReady();
            // Read the phase-boundary cache without treating it as a new frame.
            var baseline = CameraImageApi.GetFrame();
            if (baseline.Success && ValidStamp(baseline.Value)) _lastFrame = baseline.Value;
            PushReadyFrame(default(CameraFrame));
        }

        internal void EndReadyPhase()
        {
            _readyPhase = false;
            InvalidateReady();
            PushReadyFrame(default(CameraFrame));
        }

        private void InvalidateReady()
        {
            _readyAdvanced = false;
            ReadyFresh = false;
            _advancedAt = double.NegativeInfinity;
            ReadyStatus = "waiting";
            _pixels.Reset();
        }

        private static bool ValidStamp(CameraFrame frame)
        {
            return frame.Texture != null && frame.Width > 0 && frame.Height > 0
                && frame.Texture.width > 0 && frame.Texture.height > 0 && frame.FrameId >= 0
                && frame.TimestampSec > 0 && !double.IsInfinity(frame.TimestampSec);
        }

        private void PushReadyFrame(CameraFrame frame)
        {
            if (_ui != null) _ui.SetReadyCameraFrame(frame);
        }

        private void InspectReadyFrame(CameraFrame frame)
        {
            ReadyFresh = false;
            if (!ValidStamp(frame))
            {
                InvalidateReady();
                ReadyStatus = "no-image";
                PushReadyFrame(default(CameraFrame));
                return;
            }
            bool sameSource = string.Equals(frame.SourceId, _lastFrame.SourceId, StringComparison.Ordinal);
            bool newStamp = frame.TimestampSec > _lastFrame.TimestampSec;
            if (newStamp)
            {
                if (_lastFrame.Texture == null || !sameSource || frame.FrameId <= _lastFrame.FrameId
                    || frame.Texture != _lastFrame.Texture || _clock - _advancedAt > 0.25)
                {
                    // New provider/texture epoch or a delivery gap: establish a new baseline.
                    // The first sample after a gap cannot itself attest continuity.
                    if (_lastFrame.Texture == null || !sameSource || frame.FrameId <= _lastFrame.FrameId
                        || frame.Texture != _lastFrame.Texture || _readyAdvanced) InvalidateReady();
                    else _readyAdvanced = true;
                }
                else _readyAdvanced = true;
                _lastFrame = frame;
                _advancedAt = _clock;
            }
            else if (!sameSource || frame.FrameId != _lastFrame.FrameId || frame.TimestampSec != _lastFrame.TimestampSec
                || frame.Texture != _lastFrame.Texture)
            {
                InvalidateReady();
                ReadyStatus = "regressed-image";
                PushReadyFrame(default(CameraFrame));
                return;
            }
            bool advancing = _readyAdvanced && _clock - _advancedAt <= 0.25;
            bool pixels = _pixels.Poll(frame.Texture, _clock, newStamp);
            ReadyFresh = advancing && pixels;
            ReadyStatus = ReadyFresh ? "fresh" : (advancing ? "image-unverified" : "cached-image");
            PushReadyFrame(ReadyFresh ? frame : default(CameraFrame));
        }

        /// <summary>已推给 UI 的纹理引用（按槽位），用于「只在变化时 set」。</summary>
        private readonly Texture[] _pushed = new Texture[MaxSlots];

        /// <summary>该槽位是否推过非 null 纹理（Unity 纹理被销毁时 == null，不能只靠引用判断）。</summary>
        private readonly bool[] _pushedAny = new bool[MaxSlots];

        private int _slotCount;
        private bool _active;
        private bool _startRequested;
        private bool _disposed;
        private float _waitSec;
        private float _missSec;
        private bool _warned;
        private bool _loggedFirstFrame;
        private bool _loggedContract;
        private string _startFailDetail = string.Empty;

        public CameraFeed(UiRoot ui)
        {
            _ui = ui;
            ReadyStatus = "waiting";
        }

        /// <summary>当前是否在把相机画面往镜像框推（Begin 之后、End 之前）。</summary>
        public bool Active
        {
            get { return _active; }
        }

        /// <summary>
        /// 开始一局启动流程时调用：请求 SDK 开相机画面，并同步本次真人槽位数。
        /// 幂等：重复 Begin 不会重复 Start（只更新槽位数与计时）。
        /// </summary>
        public void Begin(int slotCount)
        {
            if (_disposed) return;

            _slotCount = slotCount < 1 ? 1 : (slotCount > MaxSlots ? MaxSlots : slotCount);
            _active = true;
            _waitSec = 0f;
            _missSec = 0f;
            _warned = false;
            _loggedFirstFrame = false;
            _loggedContract = false;
            _startFailDetail = string.Empty;

            // 1P 时把 2P 的旧纹理清掉：否则从双人切回单人再切回双人，右侧镜像框会闪一帧旧画面。
            for (int i = _slotCount; i < MaxSlots; i++) ClearSlot(i);

            if (_startRequested) return;
            _startRequested = true;

            // CameraImage.Start() 是公开 API；它同时会把业务层注册成 CameraImageService 的持有者。
            // 失败不一定致命（例如 Provider 稍后才注册，Service 会记住请求并在 Provider 出现时自动补启动），
            // 所以这里只记录原因，真正没画面的 warning 由 Tick 的宽限逻辑统一打，避免启动瞬间误报。
            YoudooGame.Core.Result<bool> start = CameraImageApi.Start();
            if (!start.Success)
            {
                _startFailDetail = Describe(start.Error, start.Message);
            }
        }

        /// <summary>
        /// 每帧调用。Ready 查看 SDK 帧序列并检查图像；局内 HUD 仍只缓存纹理引用。
        /// </summary>
        public void Tick(float realDt)
        {
            if (_disposed || !_active) return;
            if (!(realDt >= 0f) || float.IsInfinity(realDt)) realDt = 0f;

            _clock += realDt;
            CameraFrameResult result = CameraImageApi.GetFrame();
            if (_readyPhase) InspectReadyFrame(result.Success ? result.Value : default(CameraFrame));
            if (result.Success && result.Value.Texture != null)
            {
                PushFrame(result.Value);
                return;
            }

            // Ready immediately blanks both modes on a provider failure; only the in-game HUD retains its visual grace period.
            if (_ui != null) _ui.SetReadyCameraFrame(default(CameraFrame));
            _waitSec += realDt;

            // 已经显示过画面：持续丢帧超过宽限才退回占位，且一次丢帧只 warning 一次。
            if (HasPushedTexture())
            {
                _missSec += realDt;
                if (_missSec >= LostFrameClearSec)
                {
                    ClearAll();
                    WarnNoFrame(result, "相机画面中断");
                }
                return;
            }

            // 从启动到现在一帧都没有：宽限期到了再报一次明确原因。
            if (!_warned && _waitSec >= FirstFrameWarnSec)
            {
                WarnNoFrame(result, "拿不到相机画面纹理");
            }
        }

        /// <summary>
        /// 结束当前启动 / 对局（失败、取消、换人数、释放）时调用：
        /// 先清 UI 引用（避免 UI 指向随后被 SDK 销毁的 RT），再 Stop SDK 侧相机画面桥接。
        /// </summary>
        public void End()
        {
            if (_disposed) return;

            _active = false;
            _slotCount = 0;
            if (_ui != null) _ui.SetReadyCameraFrame(default(CameraFrame));
            ClearAll();
            StopCamera();

            _waitSec = 0f;
            _missSec = 0f;
            _warned = false;
            _loggedFirstFrame = false;
            _loggedContract = false;
            _startFailDetail = string.Empty;
        }

        /// <summary>整类释放（GameLoop.Dispose 时调）：等价于 End，且之后不再响应 Tick。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            End();
            _disposed = true;
        }

        // ------------------------------------------------------------------
        // 推纹理
        // ------------------------------------------------------------------

        private void PushFrame(CameraFrame frame)
        {
            _waitSec = 0f;
            _missSec = 0f;
            _warned = false;

            Texture texture = frame.Texture;
            if (_ui != null) _ui.SetReadyCameraFrame(frame);

            // 每个槽位各自一份引用：1P/2P 都用同一帧整幅画面（按槽位裁半边会破坏骨架的整幅坐标映射）。
            for (int i = 0; i < _slotCount; i++)
            {
                if (_pushedAny[i] && ReferenceEquals(_pushed[i], texture)) continue;
                _pushed[i] = texture;
                _pushedAny[i] = true;
                if (_ui != null) _ui.SetCameraTexture(i, texture);
            }

            for (int i = _slotCount; i < MaxSlots; i++) ClearSlot(i);

            if (!_loggedFirstFrame)
            {
                _loggedFirstFrame = true;
                Debug.Log("[CameraFeed] SDK 已返回相机纹理（不等于有新画面）：" + DescribeFrame(frame)
                    + "；镜像框=" + UiLayout.MirrorW + "x" + UiLayout.MirrorH
                    + "（整幅画面同时给 " + _slotCount + " 个镜像框；只在纹理引用变化时重设）");
            }

            LogPresentationContractOnce(frame);
        }

        private void ClearSlot(int index)
        {
            if (index < 0 || index >= MaxSlots) return;
            if (!_pushedAny[index]) return;

            _pushedAny[index] = false;
            _pushed[index] = null;
            if (_ui != null) _ui.SetCameraTexture(index, null);
        }

        private void ClearAll()
        {
            for (int i = 0; i < MaxSlots; i++) ClearSlot(i);
        }

        private bool HasPushedTexture()
        {
            for (int i = 0; i < MaxSlots; i++)
            {
                if (_pushedAny[i]) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------
        // 失败诊断（真机日志能看到「为什么没有画面」）
        // ------------------------------------------------------------------

        private void WarnNoFrame(CameraFrameResult result, string what)
        {
            if (_warned) return;
            _warned = true;

            CameraStatus status = CameraImageApi.Status;
            string statusMessage = status.Message;
            string detail = DescribeFrameResult(result);

            // 官方 Service 在没有 ICameraImageProvider 时给出的固定文案：
            // "No ICameraImageProvider is registered. Install a YoudooGame SDK adapter package."
            if (!string.IsNullOrEmpty(statusMessage)
                && statusMessage.IndexOf("No ICameraImageProvider", StringComparison.Ordinal) >= 0)
            {
                detail = "CameraImage provider 未注册（" + statusMessage + "）";
            }
            else if (!string.IsNullOrEmpty(statusMessage))
            {
                detail = statusMessage + "；last=" + detail;
            }

            if (!string.IsNullOrEmpty(_startFailDetail))
            {
                detail = detail + "；Start=" + _startFailDetail;
            }

            Debug.LogWarning("[CameraFeed] " + what + "：status=" + status.State
                + " / api=" + status.GraphicsApi
                + " / error=" + status.Error
                + " / " + detail
                + " → 镜像框保持灰色占位；骨骼叠加不受影响（走 PoseDebug 独立链路）。"
                + " 请确认 ICameraImageProvider 已由适配器注册、且设备相机链路正在出帧。");
        }

        /// <summary>
        /// 第一帧时把「方向 / 宽高比」这两条呈现契约打一次日志（含真机预期缺陷）：
        ///   · Android 原生 RT 的官方方向是 BottomLeftFlippedBoth：显存里的画面相对「正立、未镜像」
        ///     已经同时做了 X 反向和 Y 反向。MirrorPanel 的 uvRect=Rect(1,0,-1,1) 只翻 X，
        ///     所以真机上画面会相对骨架「左右反 + 上下颠倒」。
        ///     按 SDK 的 CameraImageUvRegionUtility.CalculateUvRect，mirror 显示（本游戏骨架已 ForceMirror）
        ///     对应的正立 UV 是 Rect(0,1,1,-1)；要保留现有 UI，则 Boot 必须先把纹理 X/Y 各翻一次。
        ///   · 本帧 4:3 与镜像框 240x118（约 2.03:1）不同：RawImage 会把整幅拉满，
        ///     而骨架用 object-fit: cover 映射，纵向会错位。
        /// 本轮按任务要求「先按现状（UI 翻 X、整幅不裁切）实现」，不在 Boot 里二次翻转 / 裁切。
        /// </summary>
        private void LogPresentationContractOnce(CameraFrame frame)
        {
            if (_loggedContract) return;
            _loggedContract = true;

            CameraOrientation orientation = frame.Orientation;
            Texture texture = frame.Texture;
            int width = frame.Width > 0 ? frame.Width : (texture != null ? texture.width : 0);
            int height = frame.Height > 0 ? frame.Height : (texture != null ? texture.height : 0);

            bool providerFlippedBoth = orientation == CameraOrientation.BottomLeftFlippedBoth;
            bool providerFlippedVertically = orientation == CameraOrientation.BottomLeftFlippedVertically;
            bool providerMirroredX = providerFlippedBoth
                || orientation == CameraOrientation.BottomLeftMirrored
                || orientation == CameraOrientation.TopLeftMirrored;
            bool directionWarning = providerFlippedBoth || providerFlippedVertically || providerMirroredX;

            float panelAspect = UiLayout.MirrorW / UiLayout.MirrorH;
            float frameAspect = height > 0 ? (float)width / height : 0f;
            bool aspectMismatch = frameAspect > 0f && Mathf.Abs(panelAspect - frameAspect) > 0.02f;

            if (!directionWarning && !aspectMismatch)
            {
                Debug.Log("[CameraFeed][构图契约] 方向=" + orientation
                    + "；镜像框 " + UiLayout.MirrorW + "x" + UiLayout.MirrorH
                    + "；UI uvRect 翻 X（照镜子效果），与 ForceMirror 后的骨架坐标一致。");
                return;
            }

            string detail = "[CameraFeed][构图契约] 方向=" + orientation
                + "；镜像框 " + UiLayout.MirrorW + "x" + UiLayout.MirrorH
                + "（" + panelAspect.ToString("F2") + ":1）";

            if (width > 0 && height > 0)
            {
                detail = detail + " / 帧 " + width + "x" + height
                    + "（" + frameAspect.ToString("F2") + ":1）";
            }

            if (providerFlippedBoth)
            {
                detail = detail + "；SDK 原生 RT 相对正立画面已同时 X/Y 反向，"
                    + "而 UI 只翻 X：真机上画面会相对骨架「左右反 + 上下颠倒」。"
                    + "SDK 对 mirror 显示（骨架已 ForceMirror）的正确 UV 是 Rect(0,1,1,-1)；"
                    + "要保留现有 UI，需要 Boot 先把纹理 X/Y 各翻一次";
            }
            else if (providerFlippedVertically)
            {
                detail = detail + "；SDK 纹理仅 Y 反向，UI 未翻 Y：上下颠倒；"
                    + "X 本来是正像、UI 又翻一次 X：左右也会反。"
                    + "正确 UV 是 Rect(1,1,-1,-1)，或 Boot 先翻 X/Y 各一次";
            }
            else if (providerMirroredX)
            {
                detail = detail + "；SDK 纹理已水平镜像，UI 又翻一次 X：画面被还原成正像，"
                    + "与已镜像的骨架左右相反；应让 UI 不翻 X，或 Boot 先翻一次 X";
            }

            if (aspectMismatch)
            {
                detail = detail + "；帧宽高比与镜像框不一致：RawImage 会把整幅拉满，"
                    + "骨架按 cover 映射，纵向会对不齐";
            }

            Debug.LogWarning(detail + "。本轮按现状（UI 只翻 X、整幅不裁切）注入原始纹理；"
                + "待真机确认后再决定：改 UI 的 uvRect（方向 + cover），或让 Boot 先做一次呈现适配。");
        }

        // ------------------------------------------------------------------
        // 小工具
        // ------------------------------------------------------------------

        private void StopCamera()
        {
            if (!_startRequested) return;
            _startRequested = false;

            // Provider 可能已经先一步没了（例如 SDK 适配器整体释放）：Stop 的失败没有补救动作，
            // 也不该再刷一条 warning（真正原因在 Tick 的 WarnNoFrame 里已经报过）。
            CameraImageApi.Stop();
        }

        private static string DescribeFrame(CameraFrame frame)
        {
            Texture texture = frame.Texture;
            int width = frame.Width > 0 ? frame.Width : (texture != null ? texture.width : 0);
            int height = frame.Height > 0 ? frame.Height : (texture != null ? texture.height : 0);
            string typeName = texture != null ? texture.GetType().Name : "null";

            return typeName + " " + width + "x" + height
                + " · frameId=" + frame.FrameId
                + " · orientation=" + frame.Orientation
                + " · ownership=" + frame.Ownership
                + " · source=" + (string.IsNullOrEmpty(frame.SourceId) ? "(空)" : frame.SourceId)
                + " · mirrorState=" + frame.Provenance.MirrorState;
        }

        private static string DescribeFrameResult(CameraFrameResult result)
        {
            if (result.Success)
            {
                return result.Value.Texture == null ? "Result.Success=true 但 Texture=null" : "未知原因";
            }
            return Describe(result.Error, result.Message);
        }

        private static string Describe(YoudooGame.Core.ErrorCode error, string message)
        {
            return error + ": " + (string.IsNullOrEmpty(message) ? "(无 message)" : message);
        }
    }
}
