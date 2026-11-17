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
    ///   · 重复进 Play（关闭域重载）或场景里已经有 GameLoop 时不重复建节点。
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

            // 必须在建任何东西之前：清掉上一次 Play 残留的运行时对象（见 PurgeOrphanedRuntimeObjects）。
            PurgeOrphanedRuntimeObjects();

            if (_host != null) return;   // 已经装配过

            // 场景里已经手动放了 GameLoop（调试 / 复用）时不再建第二个宿主，但装配照样要跑
            GameLoop existing = UnityEngine.Object.FindObjectOfType<GameLoop>();
            if (existing != null)
            {
                _host = existing.gameObject;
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
