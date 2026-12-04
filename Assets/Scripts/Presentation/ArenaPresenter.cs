using System.Globalization;
using UnityEngine;
using PoseSnake.Audio;
using PoseSnake.Config;
using PoseSnake.Core;
using PoseSnake.UI;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 表现层总装：Boot 只需要 new 一个它、每帧喂三个东西（WorldEvent / realDt / dt），画面就成立。
    /// 玩法职责：
    ///   · **创建**：CameraRig（1~2 台正交相机）+ ArenaCanvas（一张 Mesh）+ Backdrop + ArenaRenderer + Fx；
    ///   · **每帧**：先消费世界事件（<see cref="ConsumeEvents"/>，必须在 world.Tick 之后），
    ///     再推进特效、跟相机、重画一整张 Mesh（TECH_DESIGN 4.4 的 5~8 步）；
    ///   · **双人分屏**：两块视口各一台相机、各自一个注视点，背景 / 墙 / 闪白按块画，世界内容按块裁剪；
    ///   · 不改世界状态、不读配置以外的数值、不自己算半径（半径一律 GameConfig.SnakeRadius / SnakeHeadRadius）。
    /// 依赖方向：Presentation → Core / Config（+ 唯一的 UnityEngine.UI：飘字文本池）。
    /// 唯一的 UI 侧读数：<see cref="UiLayout.BandH"/>（顶部界面带高度 = Web 的 --ui-h），
    /// 只当数字用 —— 相机视口要让开这条带，战场才是"重新取景"而不是"上沿被遮住"。
    /// </summary>
    public sealed class ArenaPresenter
    {
        /// <summary>表现层根节点的对象名（GameBootstrap 用它清理上一次 Play 留下的 DontSave 孤儿）。</summary>
        public const string RootName = "PoseSnakePresentation";

        private readonly GameWorld _world;
        private readonly ArenaCanvas _canvas = new ArenaCanvas();
        private readonly ArenaRenderer _renderer = new ArenaRenderer();
        private readonly Backdrop _backdrop = new Backdrop();
        private readonly CameraRig _rig = new CameraRig();
        private readonly Fx _fx = new Fx();
        private readonly ResultStage _stage = new ResultStage();
        /// <summary>玩家像素剪影（背景之上的半透明影子；开关 = <see cref="Silhouette.Enabled"/>，默认开）。</summary>
        private readonly Silhouette _silhouette = new Silhouette();

        private ArtSpriteLayer _sprites;
        private Transform _root;
        private int _panes = 1;
        /// <summary>固定镜头模式（主页观战背景专用，默认关）：开启后不跟随 / 不缩放 / 不吸附，见 SetFixedCamera。</summary>
        private bool _fixedCamera;
        /// <summary>固定镜头的视野倍率（1 = 与常规单屏同大；&gt;1 = 看得更宽）。</summary>
        private float _fixedSpanMul = 1f;
        private float _time;
        private bool _built;
        private bool _firstFrame = true;
        private bool _roundOver;
        /// <summary>上一帧每块视口的"玩家是活的"状态：复活那一刻强制 Snap，不依赖距离阈值。</summary>
        private readonly bool[] _wasAlive = new bool[ViewRules.MaxPanes];
        /// <summary>每块视口的跟随状态（前瞻朝向 + 平滑角速度；纯数据，规则见 CameraFollowRules）。</summary>
        private readonly FollowState[] _follow = new FollowState[ViewRules.MaxPanes];

        // ==================================================================
        // 临时诊断（「镜头坐标跳变」验收用，收尾时整块删除）
        //   1 Hz 一行 [CamDiag] 汇总；单帧位移 > 80 世界单位单独一行 [CamJump]；
        //   相机 开/关（换镜）单独一行 [CamCut]；强制对准单独一行 [CamSnap]；
        //   复活后 0.25s 打一行 [CamRespawn]（头到画面中心的像素偏差 = 硬指标）。
        // 只读：不改任何相机 / 世界状态。

        /// <summary>建一个表现层总装（此时不碰任何 UnityEngine 对象，Boot 可以随时 new）。</summary>
        public ArenaPresenter(GameWorld world)
        {
            _world = world;
            _panes = world != null ? Mathf.Clamp(world.PlayerCount, ViewRules.MinPanes, ViewRules.MaxPanes) : 1;
        }

        /// <summary>相机机架（M6 做 HUD 投影 / 小地图视野框时读它）。</summary>
        public CameraRig CameraRig { get { return _rig; } }

        /// <summary>特效（Boot 读 TimeScale 决定这一帧的 dt；读 Flash / Zoom 也可以自己画屏幕反馈）。</summary>
        public Fx Fx { get { return _fx; } }

        /// <summary>竞技场画布（需要临时关闭渲染时用）。</summary>
        public ArenaCanvas Canvas { get { return _canvas; } }

        /// <summary>结算比高舞台（M6 画成绩牌 / 名次牌时读它的相机与列高）。</summary>
        public ResultStage ResultStage { get { return _stage; } }

        /// <summary>是否已经建好场景对象。</summary>
        public bool Built { get { return _built; } }

        /// <summary>累计时间（秒，物理 dt 口径；所有呼吸 / 旋转动画用它）。</summary>
        public float Time { get { return _time; } }

        /// <summary>是否已经看到结算事件（Boot 据此切结算页）。</summary>
        public bool RoundOver { get { return _roundOver; } }

        /// <summary>当前分屏块数。</summary>
        public int Panes { get { return _panes; } }

        /// <summary>
        /// 建场景对象。
        /// parent 为 null 时自建一个根节点；floatTextFont 传 null 就自己找系统中文字体
        /// （Boot 传 UiKit.MainFont 可避免解析两次）。
        /// </summary>
        public void Build(Transform parent, Font floatTextFont)
        {
            if (_built) return;

            GameObject rootGo = new GameObject(RootName);
            rootGo.hideFlags = HideFlags.DontSave;
            if (parent != null) rootGo.transform.SetParent(parent, false);
            _root = rootGo.transform;

            _canvas.Build(_root);
            _canvas.Painter.Reserve(PresConst.VertexSeedCapacity, PresConst.IndexSeedCapacity);

            _rig.Build(_root, _panes);

            // 启动时尝试注册烘焙素材（Assets/Resources/Baked/）：一张都没有就不注册，保持纯程序化。
            // Boot 也可以在这之前自己装配 ArenaArt.Source（换图集实现），这里只在为空时兜底。
            if (!ArenaArt.HasSource) BakedArtSource.InstallIfAvailable();

            // 只有真的注入了素材来源才建素材层（否则连对象都不存在，零开销）
            if (ArenaArt.HasSource)
            {
                _sprites = new ArtSpriteLayer();
                _sprites.SetParent(_root);
            }

            // 道具图标图集：装进主网格的材质（图标因此与盘同一个 draw call、同一个提交顺序，
            // 整个道具都在蛇身之下，见 ArenaRenderer.DrawWorld / PowerupIcons）。
            // 取不到就保持 4×4 纯白：图标退化成类型色圆点，但层次依然与盘一致。
            if (PowerupIcons.Install())
            {
                _canvas.SetAtlas(PowerupIcons.Texture, PowerupIcons.WhiteUv);
            }

            _fx.Build(_root, floatTextFont);
            _fx.Clear();

            // 屏幕尺寸口径：没显式喂过就用 Screen（设备像素），Boot 传"逻辑像素"更贴近原型的 CSS px
            if (_viewportW <= 0f || _viewportH <= 0f) SetViewport(Screen.width, Screen.height);

            _built = true;
            _firstFrame = true;
        }

        private float _viewportW;
        private float _viewportH;

        /// <summary>
        /// 屏幕尺寸变化（Boot 每帧喂一次即可，内部只在变化时重算视野）。
        /// 传进来的逻辑高是**整屏**高；扣掉顶部界面带（<see cref="UiLayout.BandH"/> = Web 的 --ui-h）
        /// 之后再交给相机机架，于是战场从界面带**下沿**开始取景 —— 与 Web 的 <c>#arena { top: var(--ui-h) }</c>
        /// 同一个口径，而不是"相机按全屏取景、上沿被界面带遮住"（那样纵向可视范围白少 200/1080 ≈ 18.5%）。
        /// _viewportH 仍然记整屏高：结算舞台要的是整屏（Web 的 body.result-mode 把 #arena 拉回 top:0）。
        /// </summary>
        public void SetViewport(float logicalWidth, float logicalHeight)
        {
            if (logicalWidth < 1f) logicalWidth = 1f;
            if (logicalHeight < 1f) logicalHeight = 1f;
            _viewportW = logicalWidth;
            _viewportH = logicalHeight;
            _rig.SetViewport(logicalWidth, logicalHeight, UiLayout.BandH);
        }

        /// <summary>换分屏块数（只允许在非 Playing 时改；世界层同样有这个限制）。</summary>
        public void SetPanes(int panes)
        {
            int before = _panes;
            _panes = Mathf.Clamp(panes, ViewRules.MinPanes, ViewRules.MaxPanes);
            _rig.SetPanes(_panes);
            _firstFrame = true;
            if (before != _panes) DiagMode("panes " + before + "->" + _panes);
        }

        /// <summary>当前是否固定镜头（诊断 / 验收日志用）。</summary>
        public bool FixedCamera
        {
            get { return _fixedCamera; }
        }

        /// <summary>
        /// 固定镜头模式（**只给主页观战背景用**，默认关）：开启后镜头不跟随 / 不缩放 / 不吸附，
        /// 永远钉在世界中心；spanMul = 视野相对常规单屏的倍率（1 = 同大，1.25 = 大 25%，夹在 1..MaxSpanMul）。
        /// 同时把顶部界面带收掉（主页没有 HUD 带，背景要铺满整屏），关掉时原样还原。
        /// 只改取景：不改世界、不改分屏块数、不碰渲染管线；对局表现层永远不调它（FixedCamera 恒 false）。
        /// </summary>
        public void SetFixedCamera(bool on, float spanMul)
        {
            if (!(spanMul >= 1f)) spanMul = 1f;
            if (spanMul > ViewRules.MaxSpanMul) spanMul = ViewRules.MaxSpanMul;
            bool changed = _fixedCamera != on || Mathf.Abs(_fixedSpanMul - spanMul) > 0.0001f;
            _fixedCamera = on;
            _fixedSpanMul = spanMul;

            // **主页接管的同一刻，把别的表现层整棵摘掉**（真机「中心暗区 + 只剩头」的唯一根因）：
            // 固定镜头只可能由主页观战调用，所以这里就是"这一层开始独占画面"的时机。
            // 不摘的后果见 SuspendOtherPresenters 的注释 —— 上一局的冻结网格会被**本层的相机**画出来。
            if (on) SuspendOtherPresenters();
            else ResumeSuspended();

            if (!changed) return;
            _rig.SetBandCollapsed(on);   // 主页整屏取景；关闭时还原局内界面带
            _firstFrame = true;
            DiagMode("fixed-camera " + (on ? "on ×" + spanMul.ToString("F2", CultureInfo.InvariantCulture) : "off"));
        }

        // ------------------------------------------------------------------
        // 「同一屏只能有一层在画」—— 别的表现层的摘除 / 还原
        // ------------------------------------------------------------------

        /// <summary>
        /// 本层亲手摘下来（SetActive(false)）的**别的**表现层根节点。原来就已经 inactive 的不进这张表，
        /// <see cref="ResumeSuspended"/> 也就绝不会替别人乱开回来。
        /// </summary>
        private readonly System.Collections.Generic.List<GameObject> _suspended =
            new System.Collections.Generic.List<GameObject>(2);

        /// <summary>
        /// 把**别的**竞技场表现层整棵摘出渲染（主页观战专用；<see cref="Dispose"/> 时原样还原）。
        ///
        /// 为什么必须有（2026-11-26 真机根因，两次没修好之后写死在这里，别删）：
        ///   · 回主页时 Boot 只调 <c>SetMatchCameras(false)</c> 把**对局相机关掉**，并明确"不 Dispose 对局表现层"
        ///     （见 BootFlow.SetMatchCameras 的注释：网格仍按原帧序在跑，进局即用）；
        ///   · 但 mesh 的 MeshRenderer / 素材层 / 粒子**都还是活的**，而主页观战的那台相机（cam0）会把
        ///     场景里**所有**可见网格一起渲进去 —— 于是上一局的冻结网格被当成"主页背景的一部分"画了出来；
        ///   · 那批网格的第一层就是 <see cref="Backdrop.DrawBase"/> "铺满上一局视口"的**不透明底色渐变**：
        ///     单人 1080p 的对局视口 = <c>ViewRules.Compute</c> 的 1600×900 **世界单位**，而主页固定镜头是
        ///     0.96 px/单位 ⇒ 屏幕上正好落成 **1536×864 像素**的一块暗色矩形（真机实测边缘 1535×866，误差 ≤2px）；
        ///   · 它画在主网格（renderQueue 3000）里、又在材质层（3001+）的蛇头**之下** ⇒
        ///     正在跑的主页蛇身被它盖住、蛇头照旧浮在上面 —— 用户报的「主页中心暗区」和「蛇只剩头没有身体」
        ///     是**同一个根因**的两个面，不是两个 bug。
        /// 为什么整棵 SetActive(false) 而不是逐个关 Renderer：网格 / 素材层 / 粒子 / 飘字 / 自带相机
        /// 一次全摘，少一处就漏一处；还原时 Boot 紧接着会 SetPanes 把相机重新打开。
        /// </summary>
        private void SuspendOtherPresenters()
        {
            UnityEngine.SceneManagement.Scene scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!scene.IsValid()) return;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject go = roots[i];
                if (go == null) continue;
                if (go.name != RootName) continue;                       // 只认表现层根节点
                if (_root != null && go.transform == _root) continue;     // 不摘自己
                if (!go.activeSelf) continue;                            // 本来就没画：不动它
                go.SetActive(false);
                _suspended.Add(go);
                Debug.Log("[Render] 主页观战接管：已摘掉另一个表现层根节点「" + go.name
                    + "」（原因：它的上一帧网格包含铺满视口的不透明底色四边形，会盖住主页蛇身、盖不住蛇头）");
            }
        }

        /// <summary>把 <see cref="SuspendOtherPresenters"/> 摘掉的根节点原样开回来（幂等）。</summary>
        private void ResumeSuspended()
        {
            if (_suspended.Count == 0) return;
            for (int i = 0; i < _suspended.Count; i++)
            {
                GameObject go = _suspended[i];
                if (go != null) go.SetActive(true);
            }
            _suspended.Clear();
        }

        /// <summary>本层的网格 / 素材层 / 粒子 / 飘字当前是否参与渲染（只用于避免每帧重复写 enabled）。</summary>
        private bool _ownRenderersOn = true;

        /// <summary>
        /// 相机一台都不开 ⇒ 本层不该出现在画面上：把网格 / 素材层 / 粒子 / 飘字一起摘掉。
        /// 每帧一次幂等检查（成本 = 遍历 1~2 台相机的 enabled），兜住"相机被关掉但没走
        /// <see cref="SetFixedCamera"/> 摘除路径"的漏网。网格数据照常每帧上传，进局那一刻立即就绪。
        /// </summary>
        private void SyncOwnRenderersToCameras()
        {
            bool on = _rig.AnyCameraEnabled;
            if (on == _ownRenderersOn) return;
            _ownRenderersOn = on;

            if (_canvas.Renderer != null) _canvas.Renderer.enabled = on;
            if (_sprites != null) _sprites.SetRenderersEnabled(on);
            _fx.Particles.SetRenderersEnabled(on);
            _fx.Texts.SetVisible(on);
            if (on) _firstFrame = true;   // 重新出画时相机先贴合，不从旧的跟随状态插值一帧
        }

        // ------------------------------------------------------------------
        // 事件
        // ------------------------------------------------------------------

        /// <summary>
        /// 消费本帧的 WorldEvent（**必须在 world.Tick 之后、下一次 Tick 之前**，事件表是"本帧"的）。
        /// 屏幕级反馈只对 e.Own 生效：AI 之间互杀只留粒子（GDD 6.4）。
        /// </summary>
        public void ConsumeEvents()
        {
            if (_world == null) return;
            System.Collections.Generic.IReadOnlyList<WorldEvent> events = _world.Events;
            if (events == null) return;

            // 音效与画面消费的是**同一份**事件表（同一次 world.Tick 之后、下一次之前），
            // 所以"吃到了"的声音和爆炸/拾取永远同帧，不需要第二条事件通道。
            // SfxBridge 只做「事件 → 音效」的翻译（只有 e.Own 才出声），不改任何玩法数值。
            SfxBridge.Observe(events);

            for (int i = 0; i < events.Count; i++)
            {
                WorldEvent e = events[i];
                switch (e.Kind)
                {
                    case WorldEventKind.Food:
                    case WorldEventKind.BigFood:
                    {
                        _fx.Explode(e.Position, PresColor.Hex(e.Color), e.Radius, e.Big, e.Own);
                        break;
                    }
                    case WorldEventKind.Kill:
                    {
                        // 只有玩家击杀才有这一条（世界层保证 Own = true）；死者爆开已由 Death 事件演过
                        if (e.Own) _fx.Impact(FxLevel.Kill);
                        break;
                    }
                    case WorldEventKind.Death:
                    {
                        _fx.ExplodeDeath(e.BodyPoints, e.Position, PresColor.Hex(e.Color), e.Own);
                        break;
                    }
                    case WorldEventKind.Pickup:
                    {
                        string label = e.Powerup == PowerupType.Boost ? Fx.LabelBoost
                            : e.Powerup == PowerupType.Magnet ? Fx.LabelMagnet : PowerupIcons.SkillName(e.Powerup);
                        _fx.Pickup(e.Position, PresColor.Hex(e.Color), e.Own, label);
                        break;
                    }
                    case WorldEventKind.FloatText:
                    {
                        int size = e.Big ? PresConst.FloatText.SizeBig : PresConst.FloatText.SizeNormal;
                        _fx.FloatText(e.Position, e.Text, PresColor.Hex(e.Color), size, PresConst.FloatText.Life);
                        break;
                    }
                    case WorldEventKind.LastCall:
                    {
                        // "最后 10 秒"的横幅 / 提示音归 M6，表现层不抢
                        break;
                    }
                    case WorldEventKind.RoundOver:
                    {
                        _roundOver = true;
                        break;
                    }
                }
            }
        }

        /// <summary>重开一局：清特效、清飘字、相机重新贴合（世界层的 Start 之后调）。</summary>
        public void CaptureShopAppearance(bool skipSecondSeat)
        {
            _renderer.CaptureShopAppearance(_world, skipSecondSeat);
        }

        public void OnRoundRestart()
        {
            _roundOver = false;
            _firstFrame = true;
            _fx.Clear();
            LeaveResult();
            _rig.ResetBodyZoom();   // 新局从第一档开始，不继承上一局的拉伸
        }

        /// <summary>
        /// 切结算演出：舞台在离战场很远的坐标里，整屏一台相机看它（GDD 5.3-III）。
        /// 之后每帧 RenderFrame 会自动走舞台分支。
        /// 传 world 只为了让舞台查角色皮肤 id（RoundResult 的行里没有 SkinId）。
        /// </summary>
        public void EnterResult(RoundResult result)
        {
            float vw = _viewportW > 1f ? _viewportW : 1920f;
            float vh = _viewportH > 1f ? _viewportH : 1080f;
            _stage.Begin(result, _world, vw, vh);
            _resultMode = true;
            // 结算演出整屏取景（= Web 的 body.result-mode #arena{top:0}）：界面带这一刻不存在，
            // 舞台按整屏高算列高，否则"冠军 1.55 屏"会被压进下方 81.5% 里。
            _rig.SetBandCollapsed(true);
            _rig.SetPanes(1);
            DiagMode("enter-result");
        }

        /// <summary>收起结算演出（再来一局时由 OnRoundRestart 调）。</summary>
        public void LeaveResult()
        {
            if (!_resultMode) return;
            _stage.End();
            _resultMode = false;
            _canvas.ResetWorldBounds();   // 剔除包围盒还回战场，否则局内整张网格会被剔掉
            if (_sprites != null) _sprites.ResetWorldBounds();
            _rig.SetBandCollapsed(false);   // 回局内：视口重新让开顶部界面带
            _rig.SetPanes(_panes);
            _firstFrame = true;
            DiagMode("leave-result");
        }

        private bool _resultMode;

        // ------------------------------------------------------------------
        // 每帧
        // ------------------------------------------------------------------

        /// <summary>
        /// 画一帧。realDt = 真实帧间隔（跟随 / 震屏 / 闪白 / 顿帧计时），dt = 缩放后的物理帧间隔（动画 / 粒子）。
        /// 顺序：特效推进 → 相机跟随 → 画背景墙 → 画世界 → 画特效 → 画闪白 → 上传网格。
        /// </summary>
        public void RenderFrame(float realDt, float dt)
        {
            if (!_built) return;

            // 超采样（PresConst.Render.SuperSampleScale）：屏幕尺寸 / 开关变化时重建内部缓冲。
            // 放在结算分支之前 —— 结算页也是同一批相机，同样要跟着缓冲走。
            // 关闭（默认 1.0）时这行只有几次整数比较，不碰相机、不建 RT。
            _rig.TickSuperSample();

            // **层次铁律（2026-11-26 定，两次踩坑后写死，别再绕过）**：
            // 任何**非蛇**的层都不得夹在「蛇身」（战场主网格，renderQueue 3000）与
            // 「蛇头」（材质层，renderQueue 3001+）之间 —— 夹在中间的东西一定表现为
            // 「蛇身没了、光剩一个头」，因为身体在主网格里、头在另一层预算里。
            // 由此推出两条硬约束：
            //   ① 背景 / 墙 / 点阵 / 接缝只准写进主网格（见 Backdrop.DrawGrid 的注释）；
            //   ② **相机全关的表现层必须整棵摘掉**，不能留一张冻结网格在场景里让别人的相机画
            //      （见 SuspendOtherPresenters：上一局那张铺满视口的底色四边形就是这么变成
            //        「主页中心暗区 + 只剩头」的）。
            SyncOwnRenderersToCameras();

            if (_resultMode)
            {
                RenderResultFrame(realDt);
                return;
            }

            _time += dt;

            _fx.Update(dt, realDt);

            // 镜头：常规路径原样（跟随 + 体型档 + 震屏 / 推镜）；固定镜头模式整段不执行跟随，
            // 相机与世界矩形都由 ApplyFixedCamera 给出（绘制与剔除共用同一份矩形，绝不另算）。
            Rect view0;
            Rect view1;
            if (_fixedCamera)
            {
                view0 = ApplyFixedCamera();
                view1 = view0;
            }
            else
            {
                UpdateCameras(realDt);
                _rig.SetScreenFx(_fx.Zoom, _fx.ShakeOffset);
                view0 = _rig.ViewRectWorld(0);
                view1 = _panes > 1 ? _rig.ViewRectWorld(1) : view0;
            }

            MeshPainter painter = _canvas.Painter;
            painter.Begin();
            _silhouette.BeginFrame();   // 清本帧的方块预算（关掉 / 暂停时它自己一个顶点都不写）
            if (_sprites != null) _sprites.Begin();

            ArtPainter art = new ArtPainter(painter, _sprites);

            // 1) 相机相关的"背景类"图层：**一律按两块视口的并集只画一次**。
            //    为什么不能按 pane 各画一份：两台相机渲的是**同一张 Mesh**、只靠视口分左右；
            //    凡是"铺满 view 的大四边形"（底色渐变 / 光斑 / 点阵 / 3×3 接缝 / 深空底 / 闪白），
            //    按 pane 各画一份时第二份就会落进第一块视口里。两个玩家相距 < 一格视宽（1350 世界单位）
            //    时两块视口在世界坐标里就**重叠**（实测重叠 150~870 单位，几乎每局都有），
            //    于是 1P 视口内多出一条整屏高的"2P 背景竖带" —— 起点正好在
            //    (view1.xMin - view0.xMin) / view0.width（实测 24.7%，与用户截图的 24.9% 吻合）。
            //    世界锚定的东西画一份 = 每台相机各看到自己那一份，天然不重叠，顶点还更少。
            Rect backdropView = _panes > 1 ? UnionRect(view0, view1) : view0;

            // 点阵相位：单人恒 0（与原型逐像素一致）。双人也用 0 = 纯世界锚定 ——
            // "每块视口各带一个屏幕接缝相位"和"只画一份"在重叠区无法共存，这里选"不双画"。
            // **层次铁律（2026-11-26 定）**：背景 / 墙 / 点阵 / 接缝**只能写进主网格**（ArenaCanvas = 3000），
            // 绝不许走素材层（ArtSpriteLayer = 3001+）。素材层在整张世界网格之上，只给"本来就应该盖住一切"
            // 的东西（蛇头皮肤头像）；一旦背景进了素材层，它就会夹在"蛇身（3000）"和"蛇头（3001+）"之间，
            // 真机表现 = 蛇穿过画面时只剩一个头。点阵曾经就是这么画的（Backdrop.DrawGrid 已改回主网格）。
            _backdrop.Draw(art, backdropView, _time, 0f);

            // 1.4) 世界之外那一圈：深色底 + 稀疏星点（Deadzone 模式放宽夹取后才会露出来）。
            // 只画在世界矩形之外，且只在 Deadzone 模式介入 —— 旧模式的像素一个都不动。
            DrawVoid(painter, backdropView);

            // 1.5) 边界墙：世界锚定的几何，双人同样按并集画一次。
            // 每侧亮度取"看得见这一侧墙"的那块视口里最近的蛇头（单人路径与改前逐像素一致）。
            if (_panes > 1)
            {
                Vector2 wallHead0, wallHead1;
                bool wallAlive0, wallAlive1;
                PaneWallDanger(0, out wallHead0, out wallAlive0);
                PaneWallDanger(1, out wallHead1, out wallAlive1);
                Backdrop.DrawWallsDual(painter, view0, view1, wallHead0, wallAlive0, wallHead1, wallAlive1, _time);
            }
            else
            {
                Vector2 wallHead;
                bool wallAlive;
                PaneWallDanger(0, out wallHead, out wallAlive);
                Backdrop.DrawWalls(painter, view0, wallHead, wallAlive, _time);
            }

            // 1.6) 玩家像素剪影：仍按 pane 各画一份（读各自槽位的姿态，属"世界内容"级），
            // 位置**在背景 / 墙之后、世界内容之前** —— 点阵与墙都盖不住它，蛇 / 食物仍然在它之上。
            // 用的是同一张 Mesh、同一个 painter，不新增 draw call；关掉时它一个顶点都不写。
            for (int pane = 0; pane < _panes; pane++)
            {
                _silhouette.Draw(painter, pane, _world, pane == 0 ? view0 : view1, dt);
            }

            // 2) 世界内容（食物 / 蛇 / 道具）只画一次：落在任意一块视口里就画
            _renderer.DrawWorld(art, _world, view0, view1, _time);

            // 3) 粒子 / 冲击波 / 尖角星
            _fx.Draw(painter);

            // 3.5) 贴墙暗角：必须盖在世界内容之上（蛇头贴墙时才有"压迫感"），每块视口各画自己那一侧。
            for (int pane = 0; pane < _panes; pane++)
            {
                Vector2 head;
                bool alive;
                PaneWallDanger(pane, out head, out alive);
                Backdrop.DrawWallVignette(painter, pane == 0 ? view0 : view1, head, alive);
            }

            // 4) 全屏闪白（屏幕空间：用一块盖住视口的四边形近似）。双人按并集画**一次** ——
            //    按 pane 各画一次会在两块视口重叠处叠成两倍亮度（同 1) 的竖带问题）。
            _fx.DrawFlash(painter, backdropView);

            _canvas.Upload();
            if (_sprites != null) _sprites.Upload();

            _firstFrame = false;
        }

        /// <summary>
        /// 结算演出的一帧：只画舞台，不看战场。
        /// 关键：舞台在 y ≈ +40000，而 Mesh 的剔除包围盒默认钉在战场（y ∈ [-4050, 1350]），
        /// 不先把包围盒搬到舞台视野上，整张网格会被视锥剔除 —— 画面只剩相机底色（纯黑），
        /// 这是「结算页世界层完全不画」的根因，见 ArenaCanvas.SetWorldBounds。
        /// </summary>
        private void RenderResultFrame(float realDt)
        {
            MeshPainter painter = _canvas.Painter;
            painter.Begin();
            if (_sprites != null) _sprites.Begin();

            Camera cam = _rig.CameraAt(0);
            float aspect = cam != null && cam.aspect > 0.0001f ? cam.aspect : (16f / 9f);

            // 逻辑视口高 = 一屏；宽由相机 aspect 推出，保证"1 世界单位 = 1 逻辑像素"，
            // 冠军 1.55 屏、刻度 10 节这些原版比值才成立。
            float vh = _viewportH > 1f ? _viewportH : (_stage.ViewHeight > 1f ? _stage.ViewHeight : 1080f);
            _stage.Resize(vh * aspect, vh);
            _stage.Tick(realDt);

            Rect view = _stage.ViewRect(aspect);
            _rig.ApplyWorldCenter(0, _stage.CenterX, _stage.CenterWorldY, _stage.ViewHeight);

            ArtPainter art = new ArtPainter(painter, _sprites);
            _stage.Draw(art, view);

            // 把剔除包围盒搬到这一帧的舞台视野（舞台远离战场，用战场包围盒会被整块剔除）
            _canvas.SetWorldBounds(view);
            // 素材层（皮肤蛇头）是独立的 Mesh，包围盒同样被钉在战场 —— 结算时必须一起搬，否则蛇柱全没头
            if (_sprites != null) _sprites.SetWorldBounds(view);
            _canvas.Upload();
            if (_sprites != null) _sprites.Upload();
        }

        /// <summary>释放全部场景对象（Boot 退出 / 换场景）。</summary>
        public void Dispose()
        {
            // 先把自己摘掉的**别人的**表现层开回来，再拆自己：Boot 紧接着会 SetMatchCameras(true)
            // 把对局相机重新打开，那一层必须已经是 active 的，否则回局内会整场不渲染。
            ResumeSuspended();

            _fx.Dispose();
            if (_sprites != null) _sprites.Dispose();
            _canvas.Dispose();
            _rig.Dispose();
            if (_root != null) Object.DestroyImmediate(_root.gameObject);
            _root = null;
            _built = false;
        }

        // ------------------------------------------------------------------
        // 内部
        // ------------------------------------------------------------------

        /// <summary>
        /// 固定镜头的每帧落点（主页观战背景）：把 0 号相机钉在世界中心，正交高 = 当前常规视野 × 固定倍率，
        /// 返回这一帧的世界矩形（y 向上；绘制 / 剔除共用）。不读蛇、不读 CamTargets、不叠加 Fx 的 zoom / shake。
        /// 只在 <see cref="SetFixedCamera"/> 打开时调用；关闭时这条路径整个不执行（走原来的 UpdateCameras）。
        /// </summary>
        private Rect ApplyFixedCamera()
        {
            float h = _rig.View.H * _fixedSpanMul;
            if (!(h > 1f)) h = 1f;

            float cx = GameConfig.World.Width * 0.5f;
            float cy = -GameConfig.World.Height * 0.5f;
            _rig.ApplyWorldCenter(0, cx, cy, h);

            Camera cam = _rig.CameraAt(0);
            float aspect = cam != null && cam.aspect > 0.0001f ? cam.aspect : (_viewportW / Mathf.Max(1f, _viewportH));
            float w = h * aspect;
            return Rect.MinMaxRect(cx - w * 0.5f, cy - h * 0.5f, cx + w * 0.5f, cy + h * 0.5f);
        }

        /// <summary>每块视口各自跟自己的注视点（死亡停在原地、复活瞬移由世界层的 CamTargets 保证）。</summary>
        private void UpdateCameras(float realDt)
        {
            System.Collections.Generic.IReadOnlyList<Vector2> targets = _world.CamTargets;
            System.Collections.Generic.IReadOnlyList<ISnake> players = _world.Players;

            // 体型镜头：蛇变长时镜头分三档拉远（产品文档 5.4「体型镜头」）。
            // 取所有真人的**最大**长度 —— 两块分屏共用同一个比例尺，否则接缝两侧的世界大小不一致。
            // 必须放在下面的循环之前：循环里用 ViewRectWorld 判「蛇头是否出画」，要的已经是拉远后的视野。
            // 死亡 / 复活口径（另一条硬约束）：
            //   · 全员死亡 → anyAlive = false，镜头**停住**（保持当前档与倍率，不缩回）；
            //   · 有真人从死到活 → 当帧按新长度重新判档并**瞬切**（不过渡），与复活帧相机 Snap 同一帧生效。
            int bodySegments = 0;
            bool anyAlive = false;
            bool anyRespawned = false;
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    ISnake sp = players[i];
                    if (sp == null || !sp.Alive || sp.Length <= 0) continue;
                    anyAlive = true;
                    if (i < _wasAlive.Length && !_wasAlive[i]) anyRespawned = true;
                    if (sp.Length > bodySegments) bodySegments = sp.Length;
                }
            }
            if (anyAlive && anyRespawned) _rig.SnapBodyZoom(bodySegments);
            else _rig.TickBodyZoom(bodySegments, realDt, anyAlive);

            for (int pane = 0; pane < _panes; pane++)
            {
                Vector2 target = targets != null && pane < targets.Count ? targets[pane] : GameConfig.World.Center;
                float speed = 0f;
                float heading = 0f;
                bool alive = false;
                bool frozen = false;
                if (players != null && pane < players.Count && players[pane] != null)
                {
                    ISnake p = players[pane];
                    alive = p.Alive && p.Length > 0;
                    heading = p.Heading;
                    speed = alive ? _world.SpeedOf(p) : 0f;
                    frozen = alive && p.Frozen;   // 开局 / 复活后的静止保护期：前瞻强制 0（见 CameraFollowRules.Desired）
                }

                // 贴墙时收掉前瞻：相机已经被 ClampCenter 钉在边界上，再往前推只会把玩家推到画面边缘乃至出画。
                // 距最近墙 < 400 单位时按比例把前瞻收到 0，玩家尽量留在画面中心。
                float laScale = 1f;
                if (alive)
                {
                    float edge = Mathf.Min(
                        Mathf.Min(target.x, GameConfig.World.Width - target.x),
                        Mathf.Min(target.y, GameConfig.World.Height - target.y));
                    if (edge < 400f) laScale = Mathf.Clamp01(edge / 400f);
                }
                // 复活的那一帧强制对准：距离阈值可能因为贴墙/CamTargets 复用了旧值而失效，
                // 这里用"上一帧是死的、这一帧活了"作为硬信号，保证镜头一定跳到新出生点。
                // 同时清空前瞻状态：新出生点与死亡点无关，不能把旧朝向 / 旧角速度带过来。
                bool justRespawned = alive && !_wasAlive[pane];
                _wasAlive[pane] = alive;

                // 注视点 = 蛇头 + 朝向低通后的前瞻；前瞻长度按角速度衰减（满舵转圈时 ≈ 0，见 CameraFollowRules）。
                // 复活帧例外：零前瞻、注视点就是蛇头本身；重生点由世界层约束在相机可居中矩形内，
                // 这一帧再 Snap，蛇头精确落在画面正中。**复活帧之后还有约 0.5s 冻结期**：
                // 只在复活帧清前瞻**不够**（实测反驳：冻结期头一动不动，若速度仍按巡航值算，相机在 ~0.3s 内
                // 就漂到蛇头前方 240 单位）。现在两道保险都在 —— 本类 frozen 分支强制 speed=0，
                // 且 GameWorld.SpeedOf 在 Frozen 期也返回 0；两者都在，任一成立即可保持 0px 偏差。
                Vector2 desired = justRespawned
                    ? CameraFollowRules.Respawn(ref _follow[pane], target)
                    : CameraFollowRules.Desired(ref _follow[pane], target, heading, speed, alive, frozen, laScale, realDt);
                // 出画兜底：只有当蛇头**确实离开视野**（且留 40 单位迟滞，避免在边界上反复触发）才对准。
                // 注意不能用"滞后距离超阈值"来判定：前瞻会把相机推到蛇头前方最多 240，
                // 稳态滞后再加前瞻很容易越过阈值，每越一次就硬对准一次 —— 表现就是画面剧烈抖动。
                bool offScreen = false;
                if (alive && !_firstFrame && !justRespawned)
                {
                    Rect view = _rig.ViewRectWorld(pane);          // 世界坐标（y 向上）
                    // target 是模拟坐标（y 向下），必须翻 y 再比，否则恒判为"出画"
                    Vector2 t = new Vector2(target.x, -target.y);
                    const float Margin = 40f;
                    offScreen = t.x < view.xMin - Margin || t.x > view.xMax + Margin
                             || t.y < view.yMin - Margin || t.y > view.yMax + Margin;
                }
                if (_firstFrame || justRespawned || offScreen) _rig.Snap(pane, desired);
                else _rig.Follow(pane, desired, target, realDt);   // 吸附只看蛇头，不看前瞻点
            }
        }

        /// <summary>取这块视口主人的蛇头（模拟坐标）与存活状态，喂给墙体预警。</summary>
        private void PaneWallDanger(int pane, out Vector2 head, out bool alive)
        {
            System.Collections.Generic.IReadOnlyList<ISnake> players = _world.Players;
            if (players != null && pane < players.Count && players[pane] != null)
            {
                ISnake p = players[pane];
                head = p.Head;
                alive = p.Alive && p.Length > 0;
                return;
            }
            head = GameConfig.World.Center;
            alive = false;
        }

        // ------------------------------------------------------------------
        // 世界之外（Deadzone 模式放宽夹取后露出来的那一圈）
        // ------------------------------------------------------------------

        /// <summary>墙外深空底色：比 Backdrop.BaseBottom（#040914）再深一档，保证不是"纯色空洞"。</summary>
        private static readonly Color32 VoidBase = new Color32(3, 6, 18, 255);

        /// <summary>亮星 / 暗星（冷白偏青，两种亮度让星点有层次）。</summary>
        private static readonly Color32 VoidStarBright = new Color32(214, 233, 255, 210);
        private static readonly Color32 VoidStarDim = new Color32(120, 170, 230, 120);

        /// <summary>星点格子边长（世界单位）：一格最多一颗星，位置 / 大小 / 亮度由格子坐标散列决定（确定性、零分配）。</summary>
        private const float VoidCellSize = 120f;

        /// <summary>
        /// 画世界矩形之外的那一圈：深色底 + 稀疏星点。
        /// 为什么要在表现层补：Backdrop 的三层背景只对"战场内"的观感负责（另一个 agent 在改墙），
        /// 而 Deadzone 模式允许视野最多一半出界 —— 墙外必须有东西看，不能是一片纯色。
        /// 只在 <see cref="CameraMode.Deadzone"/> 下介入：旧模式的夹取保证视野全在世界内，
        /// 这个函数直接 return，像素与改动前逐位一致。
        /// view 是这块视口的世界矩形（y 向上）。
        /// </summary>
        private static void DrawVoid(MeshPainter p, Rect view)
        {
            if (p == null) return;
            if (CameraModeRules.Current != CameraMode.Deadzone) return;

            float w = GameConfig.World.Width;
            float h = GameConfig.World.Height;

            // 画家坐标 y 向上：世界矩形 = [0, w] × [−h, 0]。
            if (view.xMax <= 0f || view.xMin >= w || view.yMax <= -h || view.yMin >= 0f)
            {
                // 整块视野都在世界外（极端情况）：整块铺深空。
                p.Rect(view.xMin, view.yMin, view.xMax, view.yMax, VoidBase);
            }
            else
            {
                if (view.xMin < 0f) p.Rect(view.xMin, view.yMin, 0f, view.yMax, VoidBase);
                if (view.xMax > w) p.Rect(w, view.yMin, view.xMax, view.yMax, VoidBase);
                float bx0 = Mathf.Max(0f, view.xMin);
                float bx1 = Mathf.Min(w, view.xMax);
                if (view.yMin < -h) p.Rect(bx0, view.yMin, bx1, -h, VoidBase);
                if (view.yMax > 0f) p.Rect(bx0, 0f, bx1, view.yMax, VoidBase);
            }

            DrawVoidStars(p, view);
        }

        /// <summary>稀疏星点：格子坐标散列决定一切（同一块世界永远同一批星，不闪不跳）。</summary>
        private static void DrawVoidStars(MeshPainter p, Rect view)
        {
            int cx0 = Mathf.FloorToInt(view.xMin / VoidCellSize) - 1;
            int cx1 = Mathf.FloorToInt(view.xMax / VoidCellSize) + 1;
            int cy0 = Mathf.FloorToInt(view.yMin / VoidCellSize) - 1;
            int cy1 = Mathf.FloorToInt(view.yMax / VoidCellSize) + 1;
            for (int cy = cy0; cy <= cy1; cy++)
            {
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    uint h0 = VoidHash(cx, cy, 17);
                    if ((h0 & 0xFFu) > 90u) continue;   // ≈35% 的格子有星 → 稀疏
                    uint h1 = VoidHash(cx, cy, 91);
                    uint h2 = VoidHash(cx, cy, 233);

                    float x = (cx + (h0 & 0xFFFFu) / 65535f) * VoidCellSize;
                    float y = (cy + (h1 & 0xFFFFu) / 65535f) * VoidCellSize;
                    if (x >= 0f && x <= GameConfig.World.Width && y >= -GameConfig.World.Height && y <= 0f) continue;
                    if (x < view.xMin || x > view.xMax || y < view.yMin || y > view.yMax) continue;

                    float size = 1.2f + (h2 & 0xFFu) / 255f * 1.6f;
                    Color32 c = (h2 & 0x100u) != 0u ? VoidStarBright : VoidStarDim;
                    // 竖向微微拉长（1.4×）—— 远看更像星点、近看也不会糊成方块。
                    p.Rect(x, y, x + size, y + size * 1.4f, c);
                }
            }
        }

        /// <summary>
        /// 两块分屏视口的并集（世界坐标）。用途：**背景类大四边形只画一次**（见 RenderFrame 1)）。
        /// 两台相机渲同一张 Mesh、只靠视口分左右，按 pane 各画一份会让第二份落进第一块视口；
        /// 画并集则每个相机各看到自己那一份，重叠区不会叠画。
        /// </summary>
        private static Rect UnionRect(Rect a, Rect b)
        {
            return Rect.MinMaxRect(
                Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin),
                Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));
        }

        /// <summary>格子散列（确定性，无 Random，无分配）。</summary>
        private static uint VoidHash(int cx, int cy, int salt)
        {
            unchecked
            {
                uint h = (uint)(cx * 73856093) ^ (uint)(cy * 19349663) ^ (uint)(salt * 83492791);
                h ^= h >> 13;
                h *= 1274126177u;
                h ^= h >> 16;
                return h;
            }
        }

        /// <summary>
        /// 镜头/分屏诊断：只在状态跃迁时调用（panes 变化、进出结算），不要每帧打。
        /// 说明：早期由镜头调试引入，保留以便定位"镜头跳变"类问题。
        /// </summary>
        private static void DiagMode(string what)
        {
            Debug.Log("[CamMode] " + what);
        }
    }
}
