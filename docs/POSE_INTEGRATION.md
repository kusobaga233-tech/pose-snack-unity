# 体感输入模块（M4）SDK 接入说明

> 对应任务：把 `pose-snake/js/pose.js` 的体感映射接到官方 SDK `com.youdoogame.framework`，
> 并保留键盘 / 脚本两种兜底来源。本文只记录**结论与证据**，实现细节以代码注释为准。
>
> 代码位置：`Assets/Scripts/Input/`
> 规则真值：`docs/GDD.md` 2.2 / 2.4 / 3.12　接口真值：`Assets/Scripts/Core/Contracts.cs`
> 行为真值：`pose-snake/js/pose.js`（1229 行，逐行对照过）

---

## 1. 一句话结论

| 问题 | 结论 |
|---|---|
| SDK 坐标是什么 | **左上角归一化坐标**：x∈[0,1] 向右、y∈[0,1] 向下、原点左上、与分辨率无关；z 是相对深度（不使用） |
| 需要自己镜像吗 | **默认不需要**。内置 YouDoo Provider 的坐标已是镜像口径（`MirrorState != NotMirrored`，Unknown 也算已镜像）；只有明确 `NotMirrored` 时才补一次 `x → 1-x` |
| 要翻 y 吗 | **不要翻**。SDK 的 y 向下，`pose.js` 的 `py = y*H` 也向下，模拟坐标同样向下（TECH_DESIGN 3.2），`atan2(dy,dx)` 可直接用 |
| 分辨率相关吗 | 坐标无关，但**像素换算要真实宽高比**。真机运行时链路的 `SourceWidth/Height` 恒为 0，默认按 960×720（4:3）换算，非 4:3 设备需 `SetFrameSizeOverride` |
| 双人能不能做 | **代码路径可以**（`RawSkeletonFrame` 是多人体列表，原生桥接按 `perSonNumber` 逐个建骨架，容量 32）。**真机是否同时吐 2 人待确认**，已写退化路径 |
| 需要 asmdef 吗 | **不需要**。SDK 的三个 asmdef 都是 `autoReferenced: true`，工程本身没有 asmdef，代码进 `Assembly-CSharp` 即可直接引用 |

---

## 2. 依赖接入

### 2.1 `Packages/manifest.json`

```json
"com.youdoogame.framework": "file:../../sdk",
```

> ⚠️ **这里与任务书写法不同，是有意纠正的**：任务书给的是 `file:../sdk`。
> Tuanjie / Unity 的本地包相对路径是**以 `Packages` 文件夹为基准**的
> （官方手册《本地文件夹或 tarball 路径》：*"您可以使用绝对路径，也可以使用相对于项目的 `Packages` 文件夹
> （即项目清单的根文件夹）的路径……如 `../another_folder` 是 `Packages` 文件夹的同级文件夹"*，
> <https://docs.unity.cn/cn/tuanjiemanual/Manual/upm-localpath.html>）。
> 因此 `file:../sdk` 会解析到 `D:\CODEX-PROJ\yoodou\pose-snack-unity\sdk`（**不存在**），
> 引擎会报包解析失败；`file:../../sdk` 才指向真正的同级目录 `D:\CODEX-PROJ\yoodou\sdk`。
> 已实测两条路径的 `Test-Path`：`..\sdk` = False，`..\..\sdk` = True（见 `package.json` 存在性）。
> 如果后续把 SDK 挪进工程根目录（`pose-snack-unity/sdk`），再改回 `file:../sdk`。

传递依赖 `com.unity.inputsystem 1.14.1` 由 SDK 的 `package.json` 自动带入；
本机 `C:\Users\Admin\AppData\Local\Tuanjie\cache\packages\packages.tuanjie.cn\com.unity.inputsystem@1.14.1`
命中缓存，离线可解析，**未修改 SDK**。

### 2.2 为什么没有 `PoseSnake.Input.asmdef`

- SDK 侧：`YoudooGame.Core` / `YoudooGame.Skeleton` / `YoudooGame.Player` 三个 asmdef 均为 `autoReferenced: true`，
  预定义程序集（`Assembly-CSharp`）可以直接 `using YoudooGame.*`。
- 工程侧：`Assets/Scripts` 下**当前没有任何 asmdef**，`Config` / `Core` 都编译进 `Assembly-CSharp`。
  asmdef 程序集**不能反向引用** `Assembly-CSharp`；此时只给 `Input` 加 asmdef 会立刻失去
  `PoseSnake.Core.IPoseSource` / `PoseSnake.Config.GameConfig`，直接编译不过。
- 结论：现在加 asmdef 是负收益。等 M1 把 `Config`/`Core` 也拆出 asmdef 后，再给 `Input` 加
  `PoseSnake.Input`（引用 `PoseSnake.Core`、`PoseSnake.Config`、`YoudooGame.Core`、`YoudooGame.Skeleton`）即可，
  代码不用改。

---

## 3. SDK 坐标系结论（本模块最关键的不确定项）

### 3.1 证据链

| 结论 | 证据（文件:行） |
|---|---|
| 关节是**左上角归一化坐标** | `Modules/core/Runtime/Models/SkeletonTracking.cs:66-80`（`RawSkeletonJointSample.Position`）；`Modules/core/Runtime/Models/PlayerTracking.cs:153`（"A joint sample in provider coordinates, normally normalized image space"）；`Modules/core/Runtime/Models/PlayerTracking.cs:10-11`（`TrackingCoordinateSpace.TopLeftNormalized`） |
| 原生关键点就是 [0,1] 归一化 | `Modules/sdk-adapter.youdoo/Runtime/Bridge/YouDooFrameBridge.cs:967-974`（`IsFiniteNormalizedPoint` 校验 `x,y ∈ [0,1]`）；`:768-804`（`BuildSkeleton` 直接写 `frame.Points[kp] = new Vector3(x,y,z)`，没有任何缩放/翻转） |
| 合成数据源口径相同 | `Modules/sdk-adapter/Runtime/SyntheticSkeletonProvider.cs:84-91`（"same top-left normalized image coordinates as the provider contract"） |
| **镜像语义**：内置 YouDoo Provider 默认"坐标已镜像" | `Modules/sdk-adapter.youdoo/Runtime/Adapter/YouDooSkeletonProvider.cs:96-99`（`mirrored: batch.MirrorState != TrackingMirrorState.NotMirrored`）；`Modules/sdk-adapter.youdoo/Runtime/Adapter/YouDooPlayerTrackingProvider.cs:96-103`（"the built-in source convention is mirrored in that case"）；`Documentation~/sdk-framework-integration.zh-CN.md:497`（"内置 YouDoo Provider 默认使用镜像坐标"） |
| 真机运行时链路**不填**宽高 / 镜像原始值 | `Modules/sdk-adapter.youdoo/Runtime/Adapter/YouDooSkeletonBatch.cs:26-39`（`Reset()` 把 `SourceWidth/Height=0`、`MirrorState=Unknown`）；全仓库只有 `Modules/sdk-adapter.youdoo/Editor/Bridge/YouDooEditorBridgeTransport.cs:2155` 调用过 `SetSourceMetadata`（Editor 真机桥才有元数据） |
| 因此真机上 `MirrorState` 实际值 = `Mirrored` | 由上一条 + `YouDooSkeletonProvider.cs:97`：`Unknown != NotMirrored` → `true` → `FrameProvenance.FromBridge(..., mirrored:true, ...)` → `TrackingMirrorState.Mirrored` |
| 多人体是 API 设计内的事 | `SkeletonTracking.cs:236-285`（`RawSkeletonFrame.Skeletons` + `TryGetSkeleton(personId)`）；`YouDooFrameBridge.cs:716-741`（`TraversePersion` 按 `perSonNumber` 逐个 `BuildSkeleton`）；`YouDooSkeletonBatch.cs:6`（`Capacity = 32`）；`YouDooFrameBridge.cs:31/39`（`int[32]` 的 personId 缓冲） |
| 句柄是"按需解码"的租约 | `Modules/tracking/Skeleton/Runtime/Api/Skeleton.cs:9-11`；`SkeletonHandle.cs:26-37`；`Modules/tracking/Skeleton/Runtime/Services/SkeletonService.cs:38-39`（只有存在句柄时才更新骨骼）、`:82-92`（没有 Provider 时返回 `ErrorCode.NotInitialized`） |

### 3.2 本模块的换算公式（`SdkPoseSource` 类注释里有同一份）

```
已镜像 = (frame.Provenance.MirrorState != TrackingMirrorState.NotMirrored)   // Unknown 也算已镜像
nx     = 已镜像 ? p.x : (1 - p.x)                 // 只有明确 NotMirrored 才翻
ny     = p.y                                       // 绝不翻 y
W,H    = SourceWidth>0 ? (SourceWidth,SourceHeight)
                  : (GameConfig.Pose.CamWidth=960, GameConfig.Pose.CamHeight=720)
px     = nx * W ,  py = ny * H                     // 与 pose.js 的 px/py 同一口径
vis    = IsDetected ? Clamp01(Confidence>0 ? Confidence : 0.5) : 0
```

- 可见性映射：pose.js 的 `visibility` 在 SDK 侧对应 `Confidence`；`IsDetected == false` 记 0。
  `IsDetected == true` 但没有分数（`Confidence <= 0`）时按 `UnknownConfidence = 0.5` 处理，
  这样仍能越过 `MinVisibility = 0.25`，不会因为"提供方没报分"整帧作废（**待确认**：真机是否恒有分数）。
- 现场纠错开关：`SdkPoseSource.MirrorStrategy = PoseMirrorMode.ForceMirror | ForceKeep`。
  真机上如果出现"玩家往左伸手、蛇往右走"，先看 `PoseDebug.FrameMirrored`，再切 `ForceMirror`。

### 3.3 已知风险（写进「待确认」）

1. **宽高比**：真机拿不到 `SourceWidth/Height`，默认按 4:3 换算。角度是 `atan2(dy*H, dx*W)`，
   宽高比错了斜向方向就会偏（纯上/下/左/右不受影响）。若设备画面是 16:9，需要调用
   `sdkPoseSource.SetFrameSizeOverride(1280, 720)`（`SdkPoseSource` 上）。
2. **镜像方向**：`Mirrored` 的语义是"坐标已按前置摄像头镜像处理"。若 SDK 实际给的是"原始传感器坐标 + 只是告诉你画面是镜像的"，
   方向就会整体左右反。代码已把判断收敛到一个布尔，验一次即可确定（切 `ForceMirror` 对照）。
3. **`OrientationDegrees`**：真机链路同样不填（= -1）。本模块**不做旋转补偿**，与 pose.js 相同
   （pose.js 只用 `video.videoWidth/Height`）。横屏固定设备预期无影响，竖屏设备**待确认**。

---

## 4. `pose.js` → C# 逐条映射表

文件对应：`pose.js` 的 `PoseTracker` 槽位 → 本模块「一个 `PoseSourceBase` 实例」；
`slots[i]` → 两个实例（`SdkPoseSource(0,2)` / `SdkPoseSource(1,2)`）。

| # | pose.js 做法（行号） | 本模块实现位置 |
|---|---|---|
| 1 | 归一化 → 镜像 → 像素：`nx=1-p.x, px=(1-p.x)*W, py=p.y*H`（L715-721） | `SdkPoseSource.FillJoints`：按 `FrameProvenance.MirrorState` 决定是否 `1-x`，再乘 `W/H` |
| 2 | 选控制手：`gap=pts[12].px-pts[11].px`，`|gap|>20` 才更新归属，否则沿用；`hand==='left'` 取另一套（L724, L943-958） | `PoseSourceBase.PickArm`（`PoseMath.ArmHysteresisPx=20`） |
| 3 | 可见性分级：`min(双肩)`、`min(髋)`、`min(肩/肘/腕)`；肩 <0.25 → `low-shoulder`；手臂 <0.25 → `low-arm`；髋 ≥0.35 才用髋（L737-742） | `PoseSourceBase.StepPose` 开头（`GameConfig.Pose.MinVisibility/HipVisibility`） |
| 4 | 脖子 = 双肩中点；腰 = 双髋中点；`torsoPx = max(40, (|LS-LH|+|RS-RH|)/2)`（L749-760） | `PoseMath.ComputeBodyFrame(..., useHips:true, centerT)` |
| 5 | 髋不可用：`shoulderW=max(40,|LS-RS|)`，`waist=neck.y+1.5*shoulderW`，`torso=shoulderW*1.35`（L761-769） | `PoseMath.ComputeBodyFrame` 的降级分支（注释里写了与旧版四点平均的等价性） |
| 6 | `centerT = clamp(cfg.centerT, centerTMin, centerTMax)`；`cxBase=neck+(waist-neck)*t`（L770-773） | `PoseSettings.CenterT`（默认 `GameConfig.Pose.CenterT=0.35`）+ `ComputeBodyFrame` |
| 7 | 圆心横向自动偏移：`wristRelXN=(wrist.px-cxBase)/torso`；`preDistN` 过死区才采样；`min/max` 每帧按 `decay` 回缩；`samples>=45` 且 `max-min>=0.5` 才采用；`target=clamp(mid,0,maxShift)`；`shift += (target-shift)*learn`（L775-789, L1027-1055） | `PoseSourceBase.StepPose` 的圆心横向段 + `PoseMath.CenterShiftState.Step` |
| 8 | 手动微调叠加：`shiftTotal = shift + cfg.centerX.manual`；`cx = cxBase + shiftTotal*torso`（L786-789） | `PoseSettings.CenterXManual` + `PoseMath.ApplyCenterShift` |
| 9 | 方向：`dx=wrist.px-cx, dy=wrist.py-cy`；`distN=hypot/torso`；`deadzonePass=distN>=0.05`；通过才更新 `lastAngle`，否则沿用（L794-803） | `PoseSourceBase.StepPose` 方向段（`PoseMath.ScreenAngle / DeadzonePass`） |
| 10 | 距离→速度：`span=max(0.05, far-near)`；`t=clamp01((distN-near)/span)`；`target=min+(max-min)*t`；**只有死区外才更新 target**（L806-816） | `PoseMath.SpeedTargetFromDist` + `StepPose` 的 `if (deadzonePass)` |
| 11 | 速度防抖：`dtSec=clamp((now-lastAt)/1000,0,0.1)`，首帧 `dt=0` → `alpha=1`；`alpha=1-exp(-dt/smooth)`；`maxStep=slew*dt` 限幅；最终 `clamp(min,max)`（L817-831） | `PoseMath.SmoothSpeed`（时间口径改成 `Sample(realDt)` 累加的内部时钟，见 §6.1） |
| 12 | 举手：`raiseRatio=(cy-wrist.py)/torso`，`>0.35` 为举手；连续保持 1.0 秒确认（L834-841 + `raiseConfirmedOf`） | `StepPose` 举手段（`RaiseToStart`）+ `PoseDebug.RaiseConfirmed`（`RaiseTimerSec >= RaiseHoldSec`） |
| 13 | 丢帧：`hold = now-lastSeenAt < lostTimeoutMs && lastAngle!==null`；`!hold` 时清 `_seenSince`、举手计时归零、几何清空；`hold` 时速度沿用（L897-932） | `PoseSourceBase.MarkLost`（`LostTimeoutMs=1000`） |
| 14 | 举手防连触 `resetRaise()`（L1101-1108） | `PoseSourceBase.ResetRaiseTimer()` |
| 15 | 连续识别时长 `seenDurationOf`（L1071-1078） | `PoseDebug.SeenDurationSec`（内部 `_seenDuration`，`!hold` 归零） |
| 16 | 双人分屏：`mx=1-肩中点x`，按 `mx` 升序；`mx<0.5 → slot0`、`else slot1`；同侧第二个人 `continue`；未分到人的槽位 `markLost('one-person'/'no-pose')`（L674-694） | `SdkPoseSource.SelectPersonIndex`（两趟取极值，零分配，等价于排序分配）+ `SampleCore` 的 `ReasonOnePerson/ReasonNoPose` |
| 17 | 单人模式只认 `raws[0]`（L667-672） | `SelectPersonIndex`：`_slotCount<=1` 时恒取第 0 个人 |
| 18 | 每槽位独立状态：`speedTarget/smSpeed/lastAngle/raiseTimer/armCache/cxState/cxShift`（L328-359） | 每个 `PoseSourceBase` 实例各自持有这些字段；两个 `SdkPoseSource` 只共享 **只读** 的 `SkeletonFeed` 句柄 |
| 19 | 诊断打包 `signal.debug`（L859-890） | `PoseDebug`（字段见 §8），由 `Sample()` 统一收口 |

---

## 5. 双人分屏：可行性与退化路径

### 5.1 可行（代码路径）

- `RawSkeletonFrame.Skeletons` 是 `IReadOnlyList<RawTrackedSkeleton>`，每项带 `PersonId`；
  `SkeletonHandle.TryGetRawSkeleton(int personId, out …)` 就是为多人准备的（`SkeletonHandle.cs:31-37`）。
- 原生桥接层每帧枚举全部 personId（`int[32]` 缓冲），**逐个** `BuildSkeleton`，批量容量 32；
  并且用 `SetPlayerID(ids)` 把所有人一起白名单授权（`YouDooFrameBridge.cs:242-345, 716-741`）。
- 我们的分屏规则不依赖 `PersonId` 稳定（每帧按镜像后肩中点重新分配），所以 SDK 复用 / 更换 PersonId
  （`Documentation~/releases/v1.0.2` 提过 ID 是临时身份）不会导致"人换了一半屏幕"。

### 5.2 待确认（必须真机验）

- **设备的人体检测是否会同时输出 2 个 personId 的骨骼**。SDK 侧没有 numPoses 之类的配置项，
  由原生姿态模型决定。验收方法：两人并排站，看 `PoseDebug.PersonCount` 是否为 2、
  两个槽位的 `PersonId` 是否不同。
- 若实际只给 1 人：**不会崩**，退化行为是——
  1. 该人按站位落到自己那半屏的槽位（左半屏 → 槽位 0，右半屏 → 槽位 1），另一半屏的槽位
     1000ms 后没有控制量（蛇保持朝向直行，GDD 3.12 的"不突然转向也不突然掉速"）；
  2. 单人模式（`playerCount=1`）永远取帧内第一个人，不受站位影响；
  3. 双人局若只有一人上镜，本质就是"一个人玩两个槽位里的一个"，UI 层应把另一侧标成"未识别"。

### 5.3 同侧两个人的规则

与 pose.js 完全一致：按镜像后肩中点升序占位；左半屏只认"全体最靠左且 x<0.5"的那个人，
右半屏只认"x≥0.5 里最靠左"的那个人；同侧第二个人直接忽略（`Reason = one-person`）。
等价实现见 `SelectPersonIndex` 的注释。

---

## 6. 有意偏离 `pose.js` 的地方（每一处都有理由）

### 6.1 映射每帧都算，而不是"只有新视频帧才算"

pose.js 的 `update()` 在 `video.currentTime` 未变时直接 return，所以槽位状态只在**推理帧**推进。
本模块每个 Unity 帧都用**最新一帧**骨架重算一次。

- 为什么：`IPoseSource.Sample(realDt)` 的契约要求用 realDt 推进计时（`Contracts.cs:35-42`），
  举手 1 秒 / 丢失保持 1000ms 不能被"推理帧率"拉长；低通与 slew 本来就是时间常数（与帧率无关），
  每帧重算结果一致且更稳。
- 副作用：同一帧骨架被重复喂时，`speedTarget` 不变、`smSpeed` 只会更平滑地靠近目标 —— 行为等价，
  不会产生"多算一次就更快"的问题（`SmoothSpeed` 是收敛式的）。

### 6.2 丢帧期间 `Raised` 置 false

pose.js 的 `_markLostSlot` 不动 `s.raised`，所以保持期内会残留上一帧的 `true`。
本模块置 `false`：判定只看 `RaiseTimerSec`（pose.js 的 `raiseConfirmedOf` 同样只看计时），
残留 `true` 只会让 HUD 把"人已经不在画面里"显示成"正在举手"。

### 6.3 举手计时用累加而不是时间戳

`_raiseTimer += realDt`（连续举手时），松手立即归零。与 pose.js 的 `(now-startAt)/1000` 等价，
但天然满足"必须用 realDt"的契约。

### 6.4 分屏时跳过"肩点未检出"的骨骼

pose.js 的 MediaPipe 永远给坐标（可能带低 visibility），双人分支不看 visibility；
SDK 的 `RawSkeletonJointSample` 有 `IsDetected`，未检出时坐标可能是垃圾。
本模块要求**双肩都 `IsDetected`** 才参与分屏，否则当作"这个人本帧没分到槽位"（`one-person`）。

### 6.5 控制手模式的 `auto` 与 `right`

与 pose.js 相同：`auto` 与 `right` 行为一致（都取镜像后 x 更大的那条肩所连手臂），
只有 `left` 取另一套。保留三个取值只为与设置面板/`config.js` 的字符串一一对应。

---

## 7. 无法还原 / 存疑（明确「待确认」）

| # | 事项 | 现状 | 影响 |
|---|---|---|---|
| 1 | 真机 2 人同时识别 | **待确认** | 只有 1 人时按 §5.2 退化，功能不崩 |
| 2 | `MirrorState` 语义（坐标已镜像 vs 仅画面镜像） | **待确认**，默认按 SDK 约定"已镜像" | 左右反向；用 `MirrorStrategy` 一次对照即可定 |
| 3 | 真机相机宽高比 | **待确认**（`SourceWidth/Height` 恒 0） | 斜向角度偏差；`SetFrameSizeOverride` 可修 |
| 4 | `OrientationDegrees` / 设备旋转 | **待确认**（真机链路 -1） | 竖屏设备上 x/y 轴可能整体旋转 |
| 5 | `Confidence` 在真机上是否恒有值 | **待确认**（`<=0` 时按 0.5） | 无分数时可见性门槛可能误判 |
| 6 | 推理帧率与 `realDt` 的关系 | 每帧重算（§6.1） | 无功能影响，但日志里 `SeenDurationSec` 是墙钟时间 |
| 7 | `Pose.ForceStartSec 2.5s` / `RaiseWaitMaxSec 8s` 的兜底计时 | **本模块不实现** | 属 Boot/UI 的开局状态机（GDD 2.2 III / 3.12），输入源只提供 `RaiseTimerSec` 与"看不看得见" |
| 8 | `PoseLog`（`Input/PoseLog.cs`，TECH_DESIGN 8.4 列的） | **已补**（本轮 C2 + PoseLog 清账） | 采样 / 30000 环形上限 / 35 列 / summary / JSON / CSV 落盘；逐项对照见 `docs/LOGGING_NOTES.md` |
| 9 | SDK 的 `YoudooGame.Player` 正式槽位 / `CanOperate` | **未使用** | 我们走原始骨骼句柄：本工程没有 SDK 匹配流程（自建 ready/分屏），用正式槽位会额外依赖 `MatchSessionHost`。`Player` 与 `Skeleton` 给的是同一份关节数据（`YouDooPlayerTrackingProvider` 与 `YouDooSkeletonProvider` 都来自同一批 `YouDooSkeletonBatch`） |
| 10 | `YoudooGame.Action` 动作引擎 | **未使用** | pose.js 的举手是"手腕高于圆心 0.35 躯干 + 保持 1 秒"，与 SDK 的 Action 规则 Profile 不是同一套阈值；为保证与 Web 版手感一致，这里逐条复刻 pose.js |
| 11 | 设置面板的体感滑块 | 接口已备好（`PoseSettingsStore.Current`） | UI 模块改这里即可，`PoseMath.Clamp*` 负责夹值；不需要改输入模块 |

---

## 8. 诊断字段（HUD / 体感日志共用的稳定命名）

`PoseDebug`（`Assets/Scripts/Input/PoseDebug.cs`）—— 原有字段名一个没改，只在尾部**增补**：

| 字段 | 含义 |
|---|---|
| `SourceKind` / `Source` | 输入来源：`Sdk`/`Keyboard`/`Scripted`，字符串 `"sdk"/"keyboard"/"scripted"` |
| `PersonId` / `PersonCount` | 本帧采信的人体 id（无 = -1）/ SDK 帧内总人数 |
| `FrameMirrored` | 坐标是否已是镜像口径（false = 我们做了 `1-x`） |
| `SeenDurationSec` | 本槽位连续识别秒数（丢帧超时归零） |
| `RaiseConfirmed` | 举手计时是否达到 `RaiseHoldSec`（= 准备完成） |
| `Landmarks` | 18 个关节的镜像后像素坐标（骨架绘制；丢帧为 null，内容每帧覆写） |
| `Seen/Hold/Raised/HasPose/UseHips/DeadzonePass` | 是否检出 / 是否沿用旧方向 / 是否举手 / 有几何 / 腰部是否用髋 / 是否过死区 |
| `DistN` `AngleDeg` `RaiseRatio` `SpeedScale` `SpeedTarget` | 速度与方向读数 |
| `Center` `Neck` `Waist` `Wrist` `Elbow` `TorsoPx` | 几何读数（丢帧全 NaN） |
| `CenterT` `CenterX` `CenterXAuto` `CenterXManual` `CenterXRangeMin/Max` | 圆心刻度与横向偏移，极值可看学习是否真的学开 |
| `VisLeftShoulder/VisRightShoulder/VisLeftHip/VisRightHip/VisElbow/VisWrist` | 六个关键点可见性 |
| `Reason` | `no-pose` / `low-shoulder` / `low-arm` / `one-person` / `infer-error:<类型>` / `sdk-no-frame` / `sdk-unavailable` / `sdk-no-handle` / `keyboard-unavailable`，正常帧为空串 |

`PoseDebug.ToLogLine()` 已把这些拼成一行，日志模块直接调用即可。

---

## 9. 接入方式（Boot 侧最小代码）

```csharp
// 一个玩家一个入口；playerCount 必须与实际分屏人数一致
IPoseSource[] sources = new IPoseSource[playerCount];
PoseSourceRouter[] routers = new PoseSourceRouter[playerCount];
for (int i = 0; i < playerCount; i++)
{
    routers[i] = new PoseSourceRouter(playerIndex: i, playerCount: playerCount);
    sources[i] = routers[i];
}

// 每帧：realDt 用真实帧间隔（TECH_DESIGN 4.1：钳在 [0, 0.05]）
PoseSignal signal = sources[i].Sample(realDt);
ControlInput control = ControlInput.FromPose(signal);

// HUD / 日志
PoseDebug debug = routers[i].Debug;      // 来源、是否检出、distN、角度、倍率、圆心…
string line = debug.ToLogLine();
```

- 换人 / 重开一局：`sources[i].Reset()`（按任务要求**归还骨骼句柄**：两个槽位都归还后
  SDK 才停止解码，下一帧采样自动重新申请，不会因为一局结束就把摄像头链路彻底关掉）。
- 想强制键盘（比如"先用方向键玩"入口）：`new PoseSourceRouter(i, n, PoseSourceKind.Keyboard)`。
- 想回放固定体感：`new PoseSourceRouter(i, n, PoseSourceKind.Scripted)`，
  或直接 `new ScriptedPoseSource()`（默认 8 秒一圈 + 首尾举手）。
- 安全时机切回 SDK：`routers[i].TryRecoverSdk()`（局内不自动切，避免操控方式突变）。
- 释放：`routers[i].Dispose()`（引用计数归零后 SDK 侧停止骨骼解码）。

---

## 10. 人工 / 离线自查结果

### 10.1 离线编译（无编辑器）

用 Windows 自带的 `csc.exe`（C# 5 语法下限）+ 一份**签名桩**（`UnityEngine`、`YoudooGame.Core`、
`YoudooGame.Skeleton` 的公开成员按真实源码逐条抄写）编译了：

- `Assets/Scripts/Input/*.cs`（8 个文件，含 `PoseMath.cs`）
- `Assets/Scripts/Core/Contracts.cs`、`Assets/Scripts/Config/{GameConfig,Tuning,AiConfig}.cs`

结果：`exit 0`，`/warn:4` 下**零错误零警告**。
这一步抓到一个真实缺陷并已修掉：`PoseSnake.Input` 命名空间会把裸写的 `Input.GetKey(...)`
解析成命名空间（CS0234），已改成 `UnityEngine.Input.GetKey(...)`（`KeyboardPoseSource.Key`）。

> 桩文件与测试脚本放在系统临时目录，**没有进工程**。

### 10.2 无引擎逻辑自测（90 条断言全过）

用同一套桩驱动真实输入模块（`FakePoseSource` 派生自真实 `PoseSourceBase`；SDK 源用可编程的假 Provider）：

| 组 | 覆盖 |
|---|---|
| mapping | `torsoPx` / `neck` / `waist` / `center.y=neck+(waist-neck)*0.35` / `distN` / `angleDeg` / `raiseRatio` / 首帧 `alpha=1` 的速度映射 |
| raise | 手举到正上方 = -90°、满速钳 1.80、举手判定、1.1s 计时、`RaiseConfirmed` |
| lost | 首帧进入 Hold、角度与速度不变、`HasValue=true`、950ms 仍保持、>1000ms 松手、`HasValue=false`、几何清 NaN |
| degraded | 髋可见性 0 → 双肩模式、`torso=肩宽*1.35`、`waist=neck+1.5*肩宽`、仍算看得见 |
| learn | 200 帧左右摆动后 `CenterXAuto≈0.10`、左右极值入档、不超 0.40 上限 |
| split | 两人分左右槽、`PersonCount=2`、`Reset` 不串人、同侧两人只取最左、`one-person`、空帧 `no-pose` |
| mirror | `NotMirrored` 帧自动 `1-x` 并落到正确槽位、`FrameMirrored` 标记、像素坐标正确、`ForceKeep` 生效、缺肩点不参与分屏 |
| single | 单人模式取帧内第一个、非法槽位号被夹回 |
| lease | 构造申请句柄、`Reset` 归还、下一帧自动重申请并继续工作、`Dispose` 归还、重复 `Dispose` 幂等、释放后稳定返回 `sdk-no-handle` |
| router | 先试 SDK、探测超时回落键盘、释放句柄、`UsingFallback`/`FallbackReason`/`Debug.Source`、SDK 恢复后可切回 |

### 10.3 还没做的验证（明确写下来）

- **没有跑过 Tuanjie 编辑器编译与 Play**：本机没有装编辑器（只有 Tuanjie Hub 和 "Tuanjie AI"），
  `csc` 静态检查只能证明语法/签名自洽，不能代替引擎编译。
- **没有真机**：坐标系结论是"源码 + 文档推出来的"，第 3.3 / 7 节的 5 项必须真机复验。
- UI 模块尚未写：`PoseDebug` 的字段就是给它的 HUD 读数契约，字段名不要再改。
