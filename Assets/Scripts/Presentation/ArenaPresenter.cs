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

        private ArtSpriteLayer _sprites;
        private Transform _root;
        private int _panes = 1;
        private float _time;
        private bool _built;
        private bool _firstFrame = true;
        private bool _roundOver;
        /// <summary>上一帧每块视口的"玩家是活的"状态：复活那一刻强制 Snap，不依赖距离阈值。</summary>
        private readonly bool[] _wasAlive = new bool[ViewRules.MaxPanes];
        /// <summary>前瞻方向的低通时间常数（秒）：越大越稳，掉头时前瞻点转得越慢，相机不甩。</summary>
        private const float LookaheadSmoothSec = 0.22f;
        private readonly float[] _laHeading = new float[ViewRules.MaxPanes];
        private readonly bool[] _laValid = new bool[ViewRules.MaxPanes];
        /// <summary>跟随允许的最大滞后（世界单位）：超过就硬对准，避免高速时玩家偏出画面中心。</summary>
        private const float MaxFollowLag = 350f;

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
            _panes = Mathf.Clamp(panes, ViewRules.MinPanes, ViewRules.MaxPanes);
            _rig.SetPanes(_panes);
            _firstFrame = true;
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
                        string label = e.Powerup == PowerupType.Boost ? Fx.LabelBoost : Fx.LabelMagnet;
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
        public void OnRoundRestart()
        {
            _roundOver = false;
            _firstFrame = true;
            _fx.Clear();
            LeaveResult();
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

            if (_resultMode)
            {
                RenderResultFrame(realDt);
                return;
            }

            _time += dt;

            _fx.Update(dt, realDt);
            UpdateCameras(realDt);
            _rig.SetScreenFx(_fx.Zoom, _fx.ShakeOffset);

            MeshPainter painter = _canvas.Painter;
            painter.Begin();
            if (_sprites != null) _sprites.Begin();

            ArtPainter art = new ArtPainter(painter, _sprites);

            // 1) 与相机相关的东西每块视口画一次：背景三层 + 3×3 接缝 + 边界墙
            Rect view0 = _rig.ViewRectWorld(0);
            Rect view1 = _panes > 1 ? _rig.ViewRectWorld(1) : view0;
            for (int pane = 0; pane < _panes; pane++)
            {
                Rect view = pane == 0 ? view0 : view1;

                // 点阵是"屏幕上的纹理"：pane i 的相位接在 pane i-1 后面（视口世界宽度对 90 取模），
                // 接缝两侧的点阵在屏幕上连续；pane 0 的相位为 0，与原型单人逐像素一致。
                float gridPhase = _panes > 1 ? Mathf.Repeat(pane * view.width, PresConst.Backdrop.GridTile) : 0f;
                _backdrop.Draw(art, view, _time, gridPhase);

                // 边界墙：用这块视口主人的蛇头算预警强度
                Vector2 head;
                bool alive;
                PaneWallDanger(pane, out head, out alive);
                Backdrop.DrawWalls(painter, view, head, alive, _time);
            }

            // 2) 世界内容（食物 / 蛇 / 道具）只画一次：落在任意一块视口里就画
            _renderer.DrawWorld(art, _world, view0, view1, _time);

            // 3) 粒子 / 冲击波 / 尖角星
            _fx.Draw(painter);

            // 4) 全屏闪白（屏幕空间：每块视口各盖一次，两块互不重叠）
            for (int pane = 0; pane < _panes; pane++) _fx.DrawFlash(painter, pane == 0 ? view0 : view1);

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

        /// <summary>每块视口各自跟自己的注视点（死亡停在原地、复活瞬移由世界层的 CamTargets 保证）。</summary>
        private void UpdateCameras(float realDt)
        {
            System.Collections.Generic.IReadOnlyList<Vector2> targets = _world.CamTargets;
            System.Collections.Generic.IReadOnlyList<ISnake> players = _world.Players;

            for (int pane = 0; pane < _panes; pane++)
            {
                Vector2 target = targets != null && pane < targets.Count ? targets[pane] : GameConfig.World.Center;
                float speed = 0f;
                float heading = 0f;
                bool alive = false;
                if (players != null && pane < players.Count && players[pane] != null)
                {
                    ISnake p = players[pane];
                    alive = p.Alive && p.Length > 0;
                    heading = p.Heading;
                    speed = alive ? _world.SpeedOf(p) : 0f;
                }

                // 前瞻方向低通：蛇掉头时 heading 会在 1~2 帧内翻 180°，前瞻点跟着瞬移 ±2×240 单位，
                // 相机被拽得猛甩 —— 真机主观感受就是"变向时画面剧烈晃动、会晕"。
                // 这里只平滑**用于前瞻**的朝向（跟随律本身不变），掉头时前瞻点绕弧线转过去。
                if (alive)
                {
                    if (!_laValid[pane])
                    {
                        _laHeading[pane] = heading;
                        _laValid[pane] = true;
                    }
                    else
                    {
                        float k = 1f - Mathf.Exp(-realDt / LookaheadSmoothSec);
                        float deg = Mathf.LerpAngle(_laHeading[pane] * Mathf.Rad2Deg, heading * Mathf.Rad2Deg, k);
                        _laHeading[pane] = deg * Mathf.Deg2Rad;
                    }
                }
                else
                {
                    _laValid[pane] = false;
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
                Vector2 desired = alive ? ViewRules.WithLookahead(target, _laHeading[pane], speed * laScale) : target;
                // 复活的那一帧强制对准：距离阈值可能因为贴墙/CamTargets 复用了旧值而失效，
                // 这里用"上一帧是死的、这一帧活了"作为硬信号，保证镜头一定跳到新出生点。
                bool justRespawned = alive && !_wasAlive[pane];
                _wasAlive[pane] = alive;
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
    }
}
