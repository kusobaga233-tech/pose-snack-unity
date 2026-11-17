# APK 构建口径（Android TV）

> 目标：**体感与遥控器只在 APK 装机后验**（PC/编辑器不验）。所以打包通道本身要先把坑排掉。
> 状态：配置已改，**尚未构建过**。最后更新 2026-11-13 15:10。

## 1. 参照工程

本机同厂商（Youdoo SDK）已配好的工程：`D:\CODEX-PROJ\yoodou\1027-pingpang-newmain`。
它的 Android 组合是**唯一已验证能跑 SDK 原生库的**：

| 设置 | 参照工程 | 本工程（已改） |
|---|---|---|
| `AndroidMinSdkVersion` | 30 | **30**（原 22，SDK 的 `skeletonbridge` 要求 ≥30） |
| `AndroidTargetSdkVersion` | 33 | **33**（原 0） |
| `AndroidTargetArchitectures` | 2（ARM64） | **2**（原 1 = 只有 ARMv7，装不上 SDK 原生库） |
| `scriptingBackend.Android` | 1（IL2CPP） | **1**（原空 = Mono；ARM64 必须 IL2CPP） |
| `AndroidMaxGradleVersion` / Gradle | 默认 | 默认 |
| `stripEngineCode` | 1 | 1（原本就是） |
| `applicationIdentifier.Android` | `com.youdoo.yd10270` | **`com.youdoo.posesnack`**（⚠️ 待确认） |
| `m_BuildTargetGraphicsAPIs` | 显式 Vulkan + GLES3 | **空 = 自动**（Unity 2022 默认 Vulkan→GLES3，可接受） |
| `AndroidTVCompatibility` | 0 | 0（参照工程也是 0；若要走 Leanback 桌面入口才改 1） |
| `m_ActiveColorSpace` | 1（Linear） | **0（Gamma）** ⚠️ 本工程 2D 无光照，保持 Gamma；但注意：若与 SDK 的相机纹理链路冲突，这是第一个要试的开关 |

## 2. 工具链

全部内置，无需外装：

```
D:\tuanjie_editor\2022.3.61t9\Editor\Data\PlaybackEngines\AndroidPlayer\
├─ SDK      D:\tuanjie_editor\2022.3.61t9\Editor\Data\PlaybackEngines\AndroidPlayer\SDK
├─ NDK      ...\AndroidPlayer\NDK
└─ OpenJDK  ...\AndroidPlayer\OpenJDK
```

## 3. 已知阻塞/待定

1. **构建场景列表为空**：`ProjectSettings/EditorBuildSettings.asset` 的 `m_Scenes: []`，工程里**没有任何 `.unity`**。这来自决策 #3「全运行时构建，不写 .unity」。
   - 需要实测：Unity 是否允许 0 场景构建并在启动时触发 `[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]`。
   - 若不允许：加**一个空场景** `Assets/Scenes/Boot.unity`（什么都不放）加入构建列表。这是对决策 #3 的最小偏离，需拍板。
2. **Bundle ID**：`com.youdoo.posesnack` 是占位，需确认正式包名。
3. **签名**：测试包用 Unity 默认 debug keystore 即可；上架前另配 release keystore。
4. **横竖屏**：当前 4 个 `allowedAutorotate*` 全为 1（参照工程也一样）。TV 建议锁横屏，但要与 UI 的 `LogicalViewport` 口径一起定（见 HANDOFF §11.4-1）。

## 4. 构建方式

- 编辑器内：`File → Build Settings → Android → Build`（首次会触发 IL2CPP 全量编译，预计 10~25 分钟）。
- 或用 MCP 的 `manage_build` 工具（已可用，需确认 action 名与参数）。
- 产物建议放 `Builds/android/pose-snack.apk`（**不要放进 `Assets/`**）。

## 5. 装机后必测清单（PC 不测，全部留到这里）

| # | 项 | 判据 |
|---|---|---|
| 1 | 安装与启动 | 4K 电视上能起、不黑屏、不缺 native lib（`arm64-v8a`） |
| 2 | 遥控器 D-pad | 焦点可见、上下左右不乱跳、OK 生效、Back 语义正确 |
| 3 | 体感 | 摄像头权限、2 人同时识别、`MirrorState` 左右是否正确 |
| 4 | 举手开局 | 举手 1 秒开始；超时 2.5 秒兜底 |
| 5 | 输出分辨率 | 4K 电视上 `Screen.width/height == 3840×2160` |
| 6 | 字体 | 中文不出方块（厂商裁 CJK 时的回退链） |
| 7 | 性能 | 4K 下帧率与粒子密度 |

## 6. 回滚

`ProjectSettings.asset` 的这 5 项改动是一次性的；要回滚就把上表右列改回括号里的原值（22 / 0 / 1 / 空 / 空）。

---

## 9. 设备操作协议（2026-11-14 起，用户明确要求）

**只装包，不启动。**

- ✅ 允许：`adb install -r Builds/android/pose-snack.apk`
- ❌ 禁止：`adb shell am start ...`（启动交给用户）
- ❌ 禁止：`adb shell am force-stop ...`（会杀掉用户正在玩的会话）
- ❌ 禁止：任何 `adb shell input ...`（遥控器/触摸注入）
- ✅ 允许（只读诊断）：`adb devices`、`adb logcat -d`、`adb shell dumpsys ...`、`adb shell pidof`、`adb exec-out screencap`

装完只回报「已安装 + lastUpdateTime」，然后等用户自己启动。