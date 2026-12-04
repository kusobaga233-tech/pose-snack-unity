using UnityEngine;
using PoseSnake.Presentation;

namespace PoseSnake.Boot
{
    /// <summary>
    /// M7 的进程入口：空场景（没有任何 GameObject）点 Play / 启动 Player 就能玩，靠的就是这一个引擎回调。
    /// 玩法职责（TECH_DESIGN 8.6「Boot/Boot.cs 的 [RuntimeInitializeOnLoadMethod] 入口」）：
    ///   · 用 [RuntimeInitializeOnLoadMethod(AfterSceneLoad)] 拿唯一的启动钩子，不需要场景 / 预制体 / .meta；
    ///   · 建一个常驻宿主节点（DontDestroyOnLoad），挂上 <see cref="GameLoop"/> 并**按序装配**：
    ///     世界 → 表现层 → UI → 输入（顺序写在 GameLoop.Assemble 里，入口只负责触发）；
    ///   · 生命周期与资源释放由 GameLoop 持有（OnDestroy / 退出时 presenter.Dispose + ui.Dispose + 输入源 Dispose + 日志导出）；
    ///   · 重复进 Play（关闭域重载）或场景里已经有 GameLoop 时不重复建节点；
    ///   · **仅编辑器**：Play 期间改 .cs 触发域重载后（GameLoop 变成半初始化空壳），由
    ///     <see cref="EditorRebuildIfNeeded"/> 清掉上一轮运行时根节点并原地重新装配（真机不编译这段）。
    /// 不做：不建 Camera / Canvas / EventSystem（presenter 与 UiRoot 各自会建），不写 .unity / .meta。
    /// </summary>
    public static class GameBootstrap
    {
        /// <summary>常驻宿主节点名（Hierarchy 里能直接找到，也是唯一的入口痕迹）。</summary>
        public const string HostName = "PoseSnakeBoot";

        /// <summary>UI 根节点名（UiRoot.Build 建的对象名）。</summary>
        private const string UiRootName = "PoseSnakeUI";

        private static GameObject _host;

        /// <summary>引擎入口：第一段场景加载完成后装配一次。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Launch()
        {
            // 编辑器自测（自动截图取证）：GameView 失去焦点时 Unity 会把 Play 循环停下来，
            // 12 秒回合会永远走不到结算、CaptureDevShot 也就永远不触发（本轮排查时被抓到）。
            // 只在编辑器里强制后台运行；真机是前台 kiosk，本来就不存在"失焦"。
            if (Application.isEditor) Application.runInBackground = true;

            // 锁帧必须赶在建任何东西之前：Android 不设 targetFrameRate 时引擎默认锁 30（见 ApplyFrameRate）。
            ApplyFrameRate();

            // 必须在建任何东西之前：清掉上一次 Play 残留的运行时对象（见 PurgeOrphanedRuntimeObjects）。
            PurgeOrphanedRuntimeObjects();

            if (_host != null) return;   // 已经装配过

            // 场景里已经手动放了 GameLoop（调试 / 复用）时不再建第二个宿主，但装配照样要跑。
            GameLoop existing = UnityEngine.Object.FindObjectOfType<GameLoop>();
#if UNITY_EDITOR
            if (existing == null && Application.isEditor)
            {
                // Play 期间改 .cs 的域重载会把这个入口**再跑一遍**：驻留宿主是运行时建的、带
                // HideFlags.DontSave，个别版本里 FindObjectOfType 不一定命中，这里按名字再找一次。
                GameObject hostGo;
                existing = FindHostLoop(out hostGo);
            }
#endif
            if (existing != null)
            {
                _host = existing.gameObject;
#if UNITY_EDITOR
                // 域重载后上一轮的表现层 / UI / 特效根节点还活在合法场景里（PurgeOrphanedRuntimeObjects 只清孤儿），
                // 先按运行时自己的节点名清掉，再让同一个 GameLoop 重建 —— 否则会建出第二套相机 / 画布。
                // 仅编辑器；第一次进 Play（场景里就摆着 GameLoop 的调试路径）时这里什么都清不到。
                if (Application.isEditor && !existing.IsAssembled) PurgeStaleRuntimeRoots(existing.gameObject);
#endif
                existing.Assemble();
                Debug.Log("[Boot] 场景里已有 GameLoop：" + existing.gameObject.name + "，直接装配");
                return;
            }

            GameObject host = new GameObject(HostName);
            host.hideFlags = HideFlags.DontSave;
            UnityEngine.Object.DontDestroyOnLoad(host);   // 切场景也不销毁（本作只有一个空场景，属于保险）
            GameLoop loop = host.AddComponent<GameLoop>();
            loop.Assemble();                              // 世界 → 表现层 → UI → 输入
            _host = host;

            Debug.Log("[Boot] GameBootstrap 已装配常驻宿主 " + HostName + "（世界 → 表现层 → UI → 输入）");
        }

        /// <summary>
        /// 关闭「域重载」（Enter Play Mode Options）时静态字段不会在重新进 Play 前清空，
        /// 这里显式清掉；否则第二次 Play 会拿到上一次已销毁的宿主引用而不再装配。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _host = null;
        }

        // ------------------------------------------------------------------
        // 帧率（30 → 60）
        // ------------------------------------------------------------------

        /// <summary>
        /// 解除引擎的默认 30 帧锁，并把目标定在 60（数值全部来自 <see cref="PresConst.Perf"/>）。
        /// 根因：Android 上不写 <c>Application.targetFrameRate</c> 时引擎默认就是 30 —— 性能面板读到
        /// `30 FPS (30~30) 33.4 ms ·vsync`，看着像 vsync 钉住，其实是"没人告诉引擎要 60"。全工程搜不到
        /// 一处 targetFrameRate / vSyncCount，就是这个状态。
        /// 为什么先设 vSyncCount = 0：移动端 vSyncCount 本来不生效，但编辑器 / 部分平台会用 1 去对齐刷新率，
        /// 0 才能让 targetFrameRate 成为唯一的节流器（本作只关心 60，不需要 vsync 的撕裂保护）。
        /// 为什么不是 120 / -1：设备 HDMI 只输出 1080p60，超出的帧只会空转耗电，还会让降档判定失真。
        /// 幂等：域重载后启动钩子会再跑一遍，重复设置不会有任何副作用。
        /// </summary>
        private static void ApplyFrameRate()
        {
            QualitySettings.vSyncCount = PresConst.Perf.VSyncCount;

            // 编辑器量预算时解除上限（真机不走这条）：锁 60 的话帧时间恒为 16.7ms，测不出余量。
            bool uncapped = Application.isEditor && PresConst.Perf.EditorUncapped;
            Application.targetFrameRate = uncapped ? -1 : PresConst.Perf.TargetFrameRate;

            // 真机日志口径（[Perf] 前缀是验收时 grep 的锚点）：真机恒为 60 / 0。
            Debug.Log("[Perf] targetFrameRate=" + PresConst.Perf.TargetFrameRate
                + " vsync=" + PresConst.Perf.VSyncCount
                + (uncapped ? "（编辑器实测不锁帧：targetFrameRate=-1，量真实帧预算）" : ""));
        }

#if UNITY_EDITOR
        // ------------------------------------------------------------------
        // 编辑器：Play 期间改 .cs 触发域重载后的重新装配
        // （真机不存在域重载，整段不参与打包；每一处入口都还有 Application.isEditor 兜底。）
        // ------------------------------------------------------------------

        /// <summary>
        /// 每次脚本加载（含 **Play 期间改 .cs 触发的域重载**）都会跑一次：当时正在 Play 就排一拍，
        /// 等场景对象都恢复后交给 <see cref="EditorRebuildIfNeeded"/> 判定要不要重建装配。
        /// 正常进 Play 时这里也会排一次，但那时 Launch（AfterSceneLoad）已经装配完毕、IsAssembled 为真 → 直接跳过，
        /// 所以不会和 Launch 抢着装配。
        /// </summary>
        [UnityEditor.InitializeOnLoadMethod]
        private static void EditorScheduleRebuildAfterReload()
        {
            if (!Application.isEditor) return;
            if (!UnityEditor.EditorApplication.isPlaying) return;
            UnityEditor.EditorApplication.delayCall += EditorRebuildIfNeeded;
        }

        /// <summary>
        /// 域重载后把**半初始化**的 GameLoop 重新装配起来（GameLoop 的 1 Hz 自愈路径也会调它；幂等）。
        /// 为什么不能直接 <c>Assemble()</c>：域重载只清托管字段，上一轮建出来的运行时根节点
        /// （PoseSnakePresentation / PoseSnakeUI / EventSystem / FxDebris / FxSpark）**还活在场景里**，
        /// 直接重建会得到第二套相机 / 画布（重复渲染 + 泄漏），所以先按名字清掉它们再重建。
        /// 宿主 GameObject **必须复用**：它正是当前 Update 的执行者，DestroyImmediate 自己会在调用栈中途
        /// 销毁脚本对象。清理范围只有运行时自己建的那几个名字（与 <see cref="OrphanRootNames"/> 同一份清单），
        /// 场景里手工摆的对象名字必然不同，不会被误删。真机不编译这段（#if UNITY_EDITOR + isEditor 双保险）。
        /// </summary>
        public static void EditorRebuildIfNeeded()
        {
            if (!Application.isEditor) return;
            if (!UnityEditor.EditorApplication.isPlaying) return;

            GameObject host;
            GameLoop loop = FindHostLoop(out host);
            if (loop == null) return;        // 没有本工程的宿主（别的 Play / 还没建）→ 什么都不做
            if (loop.IsAssembled) return;    // 正常进 Play，装配是完整的

            int purged = PurgeStaleRuntimeRoots(host);
            _host = host;
            // 先打这一行再装配：日志顺序读起来就是"清残留 → 世界/layer/UI 重建 → 装配完成"，
            // 而不是"装配完成"之后又冒出一句"重新装配"（虽然那两行本来就属于两次不同的装配）。
            Debug.Log("[Boot] 编辑器域重载后重新装配：清掉上一轮残留运行时根节点 " + purged
                + " 个 · 复用宿主 " + HostName + "（真机不执行这段）");
            loop.Assemble();
        }

        /// <summary>按名字找常驻宿主上的 GameLoop（域重载后 `_host` 静态字段已被清空，只能重新找）。</summary>
        private static GameLoop FindHostLoop(out GameObject host)
        {
            host = null;
            GameObject[] all = Resources.FindObjectsOfTypeAll<GameObject>();
            for (int i = 0; i < all.Length; i++)
            {
                GameObject go = all[i];
                if (go == null) continue;
                if (go.transform.parent != null) continue;
                if (go.name != HostName) continue;
                GameLoop loop = go.GetComponent<GameLoop>();
                if (loop == null) continue;
                host = go;
                return loop;
            }
            return null;
        }

        /// <summary>
        /// 清掉上一轮装配留下的运行时根节点。**不看场景是否合法** —— Play 中建的根节点都属于合法场景，
        /// 这正是它们躲过 <see cref="PurgeOrphanedRuntimeObjects"/>（只清孤儿）的原因。
        /// keep = 宿主，必须留着；子节点随根节点一起销毁，销毁前先释放它自己 new 的 Mesh / Material。
        /// </summary>
        private static int PurgeStaleRuntimeRoots(GameObject keep)
        {
            GameObject[] all = Resources.FindObjectsOfTypeAll<GameObject>();
            int purged = 0;
            for (int i = 0; i < all.Length; i++)
            {
                GameObject go = all[i];
                if (go == null) continue;
                if (go == keep) continue;
                if (go.transform.parent != null) continue;   // 只处理根：子节点跟着一起销毁
                if (!IsOrphanRootName(go.name)) continue;
                ReleaseOwnedAssets(go);
                Object.DestroyImmediate(go);
                purged++;
            }
            return purged;
        }
#endif

        // ------------------------------------------------------------------
        // 上一次 Play 的残留清理
        // ------------------------------------------------------------------

        /// <summary>本工程运行时创建的所有节点名（都是 HideFlags.DontSave；退出 Play 时不会被回收）。</summary>
        private static readonly string[] OrphanRootNames = new string[]
        {
            HostName,                 // PoseSnakeBoot（GameLoop 宿主）
            ArenaPresenter.RootName,  // PoseSnakePresentation（相机 / 画布 / 素材 bucket / 飘字画布）
            UiRootName,               // PoseSnakeUI（Overlay Canvas）
            "EventSystem",            // UiRoot.EnsureEventSystem 建的
            "FxDebris",               // FxParticles：建的时候没挂到表现层根节点下，是独立顶层对象
            "FxSpark"
        };

        /// <summary>
        /// 清掉上一次 Play 会话留在编辑器里的运行时对象。**这是"结算页每根蛇柱叠着好几个同皮肤的蛇头"的根因。**
        /// <para>为什么会有残留：所有运行时节点都带 <c>HideFlags.DontSave</c>，它 = DontSaveInBuild |
        /// DontSaveInEditor | <b>DontUnloadUnusedAsset</b>。退出 Play 时 Unity 用 UnloadUnusedAssets 回收
        /// 本场会话创建的东西，带 DontUnloadUnusedAsset 的对象会被跳过；于是每进一次 Play 就多留一整套
        /// （根节点 + 15 个子节点：ArenaSprites_0..N 的 Mesh、ArenaCamera_0/1、PoseSnakeArena 画布……）。
        /// 这些孤儿 <c>scene.IsValid() == false</c>（不属于任何场景），但 MeshRenderer / Camera 仍然活着，
        /// 继续把**它们最后一次上传的网格**画进新会话的画面：每根柱子多出 4~6 个同皮肤的蛇头，
        /// 而且各自停在不同的生长高度、看起来像"时间序列"；局内则是上一场结束时冻结的蛇头叠在场上。</para>
        /// <para>只处理"顶层 + 不属于任何场景"的对象：场景里手工摆的 GameLoop / EventSystem 一定在合法场景里，
        /// 永远不会被误删。真机上不存在"上一次 Play"，进 Play 前也不会有孤儿，所以这里在真机是空操作。</para>
        /// </summary>
        private static void PurgeOrphanedRuntimeObjects()
        {
            if (!Application.isEditor) return;

            GameObject[] all = Resources.FindObjectsOfTypeAll<GameObject>();
            int purged = 0;
            for (int i = 0; i < all.Length; i++)
            {
                GameObject go = all[i];
                if (go == null) continue;
                if (go.transform.parent != null) continue;   // 只处理根：子节点跟着一起销毁
                if (go.scene.IsValid()) continue;            // 属于合法场景的一律不碰
                if (!IsOrphanRootName(go.name)) continue;

                ReleaseOwnedAssets(go);
                Object.DestroyImmediate(go);
                purged++;
            }
            if (purged > 0)
            {
                Debug.Log("[Boot] 已清理上一次 Play 残留的运行时对象 " + purged
                    + " 个（它们会继续渲染最后上传的旧网格 → 结算页重复蛇头）");
            }
        }

        private static bool IsOrphanRootName(string name)
        {
            for (int i = 0; i < OrphanRootNames.Length; i++)
            {
                if (name == OrphanRootNames[i]) return true;
            }
            return false;
        }

        /// <summary>
        /// 销毁孤儿节点前先释放它自己 new 出来的 Mesh / Material。
        /// 它们同样是 HideFlags.DontSave（含 DontUnloadUnusedAsset），只销毁 GameObject 的话会一直留在内存里。
        /// 贴图不在这里销毁：素材层的皮肤 / 图标贴图来自 Resources（是工程资产，不能删）。
        /// </summary>
        private static void ReleaseOwnedAssets(GameObject root)
        {
            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                Mesh mesh = filters[i].sharedMesh;
                if (mesh != null) Object.DestroyImmediate(mesh);
            }
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material mat = renderers[i].sharedMaterial;
                if (mat != null) Object.DestroyImmediate(mat);
            }
        }
    }
}
