using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PoseSnake.Audio;

namespace PoseSnake.UI
{
    /// <summary>
    /// 遥控器导航层（TV 输入的唯一入口）：把 D-pad / OK / Back 变成 UGUI 的焦点移动与提交。
    /// 玩法职责：
    ///   · **输入**：同时接「轴」和「键」两条路 —— <c>UnityEngine.Input.GetAxisRaw("Vertical"/"Horizontal")</c>
    ///     （InputManager 里同名轴既有键盘也挂着手柄轴，见 docs/TV_INPUT_NOTES.md）、<c>GetButtonDown("Submit"/"Cancel")</c>，
    ///     以及 UpArrow/DownArrow/LeftArrow/RightArrow/Return/KeypadEnter/Escape 与 JoystickButton0/1 的键码兜底
    ///     （Android TV 的 D-pad 在不同机型上既可能走手柄轴，也可能走方向键码，两条都接）；
    ///   · **手感**：按住方向先等 <see cref="RepeatDelaySec"/>，之后每 <see cref="RepeatRateSec"/> 走一格（电视 UI 的连续移动）；
    ///   · **焦点**：每个屏幕的默认焦点 / 四向去向 / OK 语义全部来自 <see cref="UiNavSpec"/>（纯数据、可离线断言）；
    ///     本类只负责把表写成 UGUI 的 <c>Navigation.Mode.Explicit</c>，绝不依赖 UGUI 自动导航（复杂布局会乱跳）；
    ///   · **兜底**：焦点为空 / 选中项被禁用 / 选中项属于别的屏幕时，自动回到当前屏幕的默认焦点（再退备选、再退第一个可用项）；
    ///   · **可见焦点**：选中项加一圈亮青绿描边（Outline）+ 轻微放大 + 滑条手柄换色，保证坐在 3 米外也看得出焦点在哪；
    ///   · **滚动区**：焦点移动后把选中项滚进可视区（设置面板 1500 高的列表）。
    /// 不做：不改任何玩法状态、不读鼠标（鼠标点击照旧能用）、不写预制体 / 场景。
    /// 注意：本命名空间就在 <c>PoseSnake</c> 下，裸写 <c>Input</c> 会被解析成 <c>PoseSnake.Input</c> 命名空间（CS0234），
    /// 所以下面一律写全 <c>UnityEngine.Input</c>。
    /// </summary>
    public sealed class UiNav
    {
        // ------------------------------------------------------------------
        // 手感常量（真机手感未验证，见 docs/TV_INPUT_NOTES.md「已知限制」）
        // ------------------------------------------------------------------

        /// <summary>按住方向键后，第一次重复前的等待（秒）。</summary>
        public const float RepeatDelaySec = 0.45f;

        /// <summary>连续移动的重复间隔（秒）。</summary>
        public const float RepeatRateSec = 0.12f;

        /// <summary>轴的判定阈值（手柄轴不是布尔量，0.35 能吃掉廉价遥控器的抖动）。</summary>
        public const float AxisThreshold = 0.35f;

        /// <summary>局内长按 OK 打开设置的时间（秒）；只有无焦点屏幕（对局中）才认。</summary>
        public const float HoldMenuSec = 0.75f;

        /// <summary>滑条一次左右 = 量程的 5%。</summary>
        public const float SliderStepFraction = 0.05f;

        /// <summary>按钮 / 卡片 / 开关的焦点放大倍数（滑条不缩放整条，只放大手柄）。</summary>
        private const float ScaleButton = 1.025f;
        private const float ScaleToggle = 1.16f;

        /// <summary>
        /// 滑条焦点手柄放大倍数 = **1.4**：手柄直径 20 × 1.4 = **28**（用户口径「焦点态只允许放大到
        /// Ø28 且保持正圆」）。放大是整条手柄的等比 localScale，所以永远正圆，不会像旧版那样被
        /// UGUI Slider 的锚点驱动拉成 20×40 的椭圆（那是 UiKit.NewBarSlider 的几何问题，已修）。
        /// </summary>
        private const float ScaleHandle = 1.4f;

        /// <summary>焦点外发光淡入时长（秒，ease-out）。用户口径 0.20s → **0.10s**。</summary>
        private const float GlowFadeInSec = 0.10f;

        /// <summary>焦点外发光淡出时长（秒）。</summary>
        private const float GlowFadeOutSec = 0.08f;

        /// <summary>
        /// 焦点光层节点名（= <see cref="UiKit.FocusGlowNodeName"/>）：挂在按钮本体下、铺满本体 + 四周外扩
        /// <see cref="UiArt.ButtonGlowPad"/>。节点与贴图都由 <see cref="UiKit.AddFocusGlow"/> 建，本类只管淡入淡出。
        /// </summary>
        private const string GlowNodeName = UiKit.FocusGlowNodeName;

        private sealed class Entry
        {
            public UiScreenId Screen;
            public string Key;
            public UiNavKind Kind;
            public Selectable Sel;
            public Outline Ring;
            public Transform FocusTransform;
            public Vector3 BaseScale;
            public Image Tint;
            public Color TintBase;
            /// <summary>不给焦点可视化（全屏热区这类控件：Outline 会在屏幕四边画一圈亮边）。</summary>
            public bool NoVisual;
            /// <summary>
            /// 焦点外发光层（只有 Button / Stepper 建）。2026-11-30 起贴图按本体尺寸现生成
            /// （<see cref="UiSprites.FocusGlow"/>）：本体区 alpha=0、外圈是「暗缝 + 亮环 + 外圈衰减」，
            /// 外轮廓 = 本体轮廓向外均匀外扩 <see cref="UiArt.ButtonGlowPad"/>。
            /// </summary>
            public Image Glow;
            /// <summary>光层动画进度 0..1（**不是** alpha：alpha 由 ease-out / ease-in 曲线从这里算）。</summary>
            public float GlowLevel;
            /// <summary>光层目标 0 / 1。</summary>
            public float GlowTarget;
            /// <summary>本次淡入已累计的游戏时间 / 帧数（只服务编辑器日志：证明 0.10s 到位）。</summary>
            public float GlowInSec;
            public int GlowInFrames;
        }

        private readonly Dictionary<UiScreenId, Dictionary<string, Entry>> _screens =
            new Dictionary<UiScreenId, Dictionary<string, Entry>>();

        private readonly Dictionary<GameObject, Entry> _byObject = new Dictionary<GameObject, Entry>();
        private readonly HashSet<string> _warned = new HashSet<string>();

        /// <summary>建过焦点光层的控件（每帧只推进这一小撮的淡入淡出，不扫全表）。</summary>
        private readonly List<Entry> _glowEntries = new List<Entry>();

        private UiScreenId _activeScreen = UiScreenId.None;
        private Entry _focused;

        private bool _inputProbed;
        private bool _legacyOk = true;
        private bool _hasSubmitAxis;
        private bool _hasCancelAxis;
        private bool _hasVerticalAxis;
        private bool _hasHorizontalAxis;

        private int _repeatCode;
        private float _repeatHeldSec;
        private int _repeatPhase;

        private bool _submitHeld;
        private float _submitHoldSec;
        private bool _menuFired;
        private float _submitLockUntil;
        /// <summary>切屏后忽略提交的时长（秒）：防止"发起切屏的那次 OK"落到新屏默认按钮上。</summary>
        public const float SubmitLockAfterActivateSec = 0.35f;

        // 真机自检用：第一次收到某类输入时打一条日志，确认「这台电视的 D-pad 走的是轴还是键码」
        private bool _loggedAxisDirection;
        private bool _loggedKeyDirection;
        private bool _loggedSubmit;
        private bool _loggedCancel;

        /// <summary>建导航层：启动时把整张导航图自检一遍（失败只报错，不抛，界面照样能操作）。</summary>
        public UiNav()
        {
            List<string> errors = UiNavSpec.Validate();
            if (errors.Count > 0)
            {
                Debug.LogError("[UI] 遥控器导航图自检失败（" + errors.Count + " 条）：" + string.Join(" | ", errors.ToArray()));
            }
            else
            {
                // 通过也要留一行：验收要的是「0 error」这条**正面**证据，光看「没有失败日志」说不清是没跑还是跑过了
                Debug.Log("[UI] 遥控器导航图自检通过：0 error（屏幕 " + UiNavSpec.Screens.Length + " 个）");
            }
        }

        // ------------------------------------------------------------------
        // 事件（UiRoot 负责解释成界面语义）
        // ------------------------------------------------------------------

        /// <summary>返回键（Back / Escape / Cancel 轴）：暂停、关闭面板、取消启动都走它。</summary>
        public event Action BackRequested;

        /// <summary>菜单键 / 局内长按 OK：打开或收起设置面板。</summary>
        public event Action MenuRequested;

        /// <summary>
        /// 这一帧是否有**确认类**按键按下（OK）：Return / KeypadEnter / JoystickButton0 / Submit 轴。
        /// **不含**方向键、返回键、鼠标或其它任意键 —— 标题页的「按 OK 开始游戏」只认这一种。
        /// 历史坑：这里原名 <c>AnyInputDown</c> 且实现是 <c>Input.anyKeyDown</c>，D-pad 也算"任意键"，
        /// 于是标题页按 ←/→ 会直接开局（见 UiRoot.TickNav 的注释）。名字与语义一起改成确认类，
        /// 谁要"任意键"必须自己明确写清楚，不能靠这个名字误导。
        /// </summary>
        public bool AnyConfirmDown { get; private set; }
        internal Action<UiNavDirection> DynamicMove;
        internal Action DynamicSubmit;
        internal bool Focus(string key)
        {
            Entry entry = FindUsable(_activeScreen, key);
            if (entry == null) return false;
            Select(entry, false); return true;
        }

        /// <summary>
        /// 左右步进请求（<see cref="UiNavKind.Stepper"/> 专用）：key = 控件 key，delta = -1（左）/ +1（右）。
        /// 滑条自己调值（<see cref="Slider"/>），不走这里；步进器的值由注册方维护（例如标题页「角色」）。
        /// </summary>
        public event Action<string, int> StepRequested;

        /// <summary>导出体感日志（仅编辑器：L 键；打包后没有键位入口）。</summary>
        public event Action DevLogRequested;

        /// <summary>请求导出一次体感日志（编辑器里由 L 键触发；调试 / 自动化也可以直接调）。</summary>
        public void RequestDevLog()
        {
            if (DevLogRequested != null) DevLogRequested();
        }

        /// <summary>当前焦点屏幕。</summary>
        public UiScreenId ActiveScreen
        {
            get { return _activeScreen; }
        }

        /// <summary>当前焦点控件的 key（没有焦点 = 空串，诊断用）。</summary>
        public string FocusedKey
        {
            get { return _focused != null ? _focused.Key : string.Empty; }
        }

        /// <summary>旧版 Input 是否可用（false = 项目切成「只用新输入系统」，遥控器导航无法工作）。</summary>
        public bool LegacyInputAvailable
        {
            get { return _legacyOk; }
        }

        // ------------------------------------------------------------------
        // 注册 + 提交导航图
        // ------------------------------------------------------------------

        /// <summary>注册一个按钮。</summary>
        public void BindButton(UiScreenId screen, string key, Button button)
        {
            Bind(screen, key, button, UiNavKind.Button);
        }

        /// <summary>注册一个可提交的通用控件（人数卡片这类没有 Button 语义的 Selectable）。</summary>
        public void BindFocusable(UiScreenId screen, string key, Selectable selectable)
        {
            Bind(screen, key, selectable, UiNavKind.Focusable);
        }

        /// <summary>注册一个开关。</summary>
        public void BindToggle(UiScreenId screen, string key, Toggle toggle)
        {
            Bind(screen, key, toggle, UiNavKind.Toggle);
        }

        /// <summary>注册一条滑条（左右调值）。</summary>
        public void BindSlider(UiScreenId screen, string key, Slider slider)
        {
            Bind(screen, key, slider, UiNavKind.Slider);
        }

        private void Bind(UiScreenId screen, string key, Selectable selectable, UiNavKind kind)
        {
            if (selectable == null)
            {
                Warn("控件 " + key + " 是 null（" + screen + "），跳过注册");
                return;
            }
            if (string.IsNullOrEmpty(key))
            {
                Warn("控件 key 为空（" + screen + "），跳过注册");
                return;
            }

            UiScreenSpec spec = UiNavSpec.Get(screen);
            UiNavNode node = spec != null ? spec.Find(key) : null;
            if (node == null)
            {
                Warn(screen + "：控件 " + key + " 没有写进 UiNavSpec（遥控器不会有焦点）");
            }
            else if (node.Kind == UiNavKind.Slider && !(selectable is Slider))
            {
                Warn(screen + "：" + key + " 在导航图里是滑条，但注册的不是 Slider");
            }
            else if (node.Kind == UiNavKind.Toggle && !(selectable is Toggle))
            {
                Warn(screen + "：" + key + " 在导航图里是开关，但注册的不是 Toggle");
            }

            Dictionary<string, Entry> map;
            if (!_screens.TryGetValue(screen, out map))
            {
                map = new Dictionary<string, Entry>();
                _screens[screen] = map;
            }
            if (map.ContainsKey(key))
            {
                Warn(screen + "：控件 " + key + " 被重复注册，后一个覆盖前一个");
            }

            Entry entry = new Entry();
            entry.Screen = screen;
            entry.Key = key;
            entry.Kind = node != null ? node.Kind : kind;
            entry.Sel = selectable;
            BuildFocusVisual(entry);
            map[key] = entry;
            _byObject[selectable.gameObject] = entry;
        }

        /// <summary>
        /// 把一个屏幕的导航图落到 UGUI：写 <c>Navigation.Mode.Explicit</c> 的四个去向。
        /// 可以在所有控件注册完之后重复调用（后注册的控件会被补上）。
        /// </summary>
        public void Commit(UiScreenId screen)
        {
            UiScreenSpec spec = UiNavSpec.Get(screen);
            if (spec == null)
            {
                Warn("导航图里没有屏幕 " + screen);
                return;
            }

            Dictionary<string, Entry> map;
            _screens.TryGetValue(screen, out map);

            // 1) 导航图要求常驻的控件必须注册过
            List<string> required = spec.RequiredKeys();
            for (int i = 0; i < required.Count; i++)
            {
                if (map == null || !map.ContainsKey(required[i]))
                {
                    Warn(spec.Name + "：控件 " + required[i] + " 没有注册（遥控器走不到）");
                }
            }

            // 2) 逐控件写显式导航
            for (int i = 0; i < spec.Nodes.Count; i++)
            {
                UiNavNode node = spec.Nodes[i];
                Entry entry;
                if (map == null || !map.TryGetValue(node.Key, out entry) || entry == null || entry.Sel == null) continue;

                Navigation nav = new Navigation();
                nav.mode = Navigation.Mode.Explicit;
                nav.selectOnUp = Resolve(screen, entry, map, node.Up);
                nav.selectOnDown = Resolve(screen, entry, map, node.Down);
                nav.selectOnLeft = Resolve(screen, entry, map, node.Left);
                nav.selectOnRight = Resolve(screen, entry, map, node.Right);
                entry.Sel.navigation = nav;
            }

            // 3) 注册了但没写进导航图的控件：给出提示（说明有人加了控件忘了补焦点图）
            if (map != null)
            {
                foreach (KeyValuePair<string, Entry> pair in map)
                {
                    if (!spec.HasKey(pair.Key)) Warn(spec.Name + "：控件 " + pair.Key + " 不在 UiNavSpec 里");
                }
            }
        }

        /// <summary>
        /// 关掉某个控件的焦点可视化（描边 + 放大）。只给「整屏热区」这种控件用：
        /// 主页的「任意键」是一块铺满 1920×1080 的透明按钮，Outline 会在屏幕四边画一圈亮绿描边。
        /// 焦点本身照常落上去（OK / 任意键判定不变），只是看不见 —— 它本来也没有"选中的内容"。
        /// 必须在 <see cref="BindButton"/> 之后调用；控件没注册时静默返回（不抛）。
        /// </summary>
        public void SuppressFocusVisual(UiScreenId screen, string key)
        {
            Dictionary<string, Entry> map;
            Entry entry;
            if (string.IsNullOrEmpty(key)) return;
            if (!_screens.TryGetValue(screen, out map) || map == null) return;
            if (!map.TryGetValue(key, out entry) || entry == null) return;
            entry.NoVisual = true;
            if (entry.Ring != null) entry.Ring.enabled = false;
            if (entry.FocusTransform != null) entry.FocusTransform.localScale = entry.BaseScale;
            if (entry.Glow != null)
            {
                entry.GlowTarget = 0f;
                entry.GlowLevel = 0f;
                Color c = entry.Glow.color;
                c.a = 0f;
                entry.Glow.color = c;
                UiKit.SetActive(entry.Glow.gameObject, false);
            }
        }

        private Selectable Resolve(UiScreenId screen, Entry self, Dictionary<string, Entry> map, string key)        {
            if (string.IsNullOrEmpty(key)) return self.Sel;   // 显式边界：指向自己 = 停住
            Entry target;
            if (map != null && map.TryGetValue(key, out target) && target != null && target.Sel != null) return target.Sel;
            return self.Sel;                                   // 可选控件没注册：按边界处理
        }

        // ------------------------------------------------------------------
        // 屏幕激活 / 焦点
        // ------------------------------------------------------------------

        /// <summary>切到某个屏幕：立刻把焦点放到它的默认焦点上（无焦点屏幕 = 清空选择）。</summary>
        public void Activate(UiScreenId screen)
        {
            _activeScreen = screen;
            _repeatCode = 0;
            _repeatHeldSec = 0f;
            _repeatPhase = 0;
            _submitHeld = false;
            _submitHoldSec = 0f;
            _menuFired = false;
            // 切屏后短暂锁提交：发起这次切屏的那个 OK 不能立刻落到新屏幕的默认按钮上。
            // 真机上踩到过：标题按 OK 开始启动 → 启动层默认焦点是「取消启动」→ 200ms 后自己把自己取消。
            _submitLockUntil = Time.unscaledTime + SubmitLockAfterActivateSec;
            ResolveFocus(true);
        }

        /// <summary>清空焦点（无焦点屏幕 / 释放时用）。</summary>
        public void ClearFocus()
        {
            ApplyFocus(null);
            EventSystem es = EventSystem.current;
            if (es != null && es.currentSelectedGameObject != null) es.SetSelectedGameObject(null);
        }

        private void ResolveFocus(bool force)
        {
            EventSystem es = EventSystem.current;
            if (es == null) return;

            UiScreenSpec spec = UiNavSpec.Get(_activeScreen);
            if (spec == null || spec.Focusless)
            {
                if (force || es.currentSelectedGameObject != null) ClearFocus();
                return;
            }

            if (force)
            {
                // 回到同一个屏幕（例如关掉「比赛模式」弹层回到设置面板）：保留原焦点，别把人弹回列表顶部
                if (_focused != null && _focused.Screen == _activeScreen && IsUsable(_focused))
                {
                    Select(_focused, false);
                    return;
                }
            }
            else
            {
                GameObject current = es.currentSelectedGameObject;
                Entry entry;
                if (current != null && _byObject.TryGetValue(current, out entry)
                    && entry.Screen == _activeScreen && IsUsable(entry))
                {
                    ApplyFocus(entry);
                    return;
                }
            }

            Entry target = FindUsable(_activeScreen, spec.DefaultKey);
            if (target == null) target = FindUsable(_activeScreen, spec.AlternateKey);
            if (target == null)
            {
                Dictionary<string, Entry> map;
                if (_screens.TryGetValue(_activeScreen, out map) && map != null)
                {
                    foreach (KeyValuePair<string, Entry> pair in map)
                    {
                        if (IsUsable(pair.Value)) { target = pair.Value; break; }
                    }
                }
            }
            if (target == null)
            {
                ClearFocus();
                return;
            }
            Select(target, false);   // 切屏落到默认焦点：不响（见 Select 的注释）
        }

        private Entry FindUsable(UiScreenId screen, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            Dictionary<string, Entry> map;
            if (!_screens.TryGetValue(screen, out map) || map == null) return null;
            Entry entry;
            if (!map.TryGetValue(key, out entry)) return null;
            return IsUsable(entry) ? entry : null;
        }

        private static bool IsUsable(Entry entry)
        {
            if (entry == null || entry.Sel == null) return false;
            GameObject go = entry.Sel.gameObject;
            if (go == null || !go.activeInHierarchy) return false;
            if (!entry.Sel.IsActive() || !entry.Sel.IsInteractable()) return false;
            return true;
        }

        /// <summary>
        /// 把焦点落到某个控件上。
        /// <paramref name="audible"/> = 这次是玩家**自己按方向键走过来**的（要响一声 <see cref="SfxId.UiMove"/>）；
        /// 切屏落到默认焦点 / 恢复原焦点一律传 false —— 「进屏就响一声」会被当成误触，也是一进设置就吵。
        /// 另外焦点没真的变化（previous == entry）也不响：按住方向键顶在边界上不会连响。
        /// </summary>
        private void Select(Entry entry, bool audible)
        {
            if (entry == null) return;
            Entry previous = _focused;
            EventSystem es = EventSystem.current;
            if (es != null && es.currentSelectedGameObject != entry.Sel.gameObject)
            {
                es.SetSelectedGameObject(entry.Sel.gameObject);
            }
            ApplyFocus(entry);
            EnsureVisible(entry.Sel);
            if (audible && previous != entry) Sfx.Play(SfxId.UiMove);
        }

        private void ApplyFocus(Entry entry)
        {
            if (_focused == entry) return;
            SetFocusVisual(_focused, false);
            _focused = entry;
            SetFocusVisual(_focused, true);
        }

        private void BuildFocusVisual(Entry entry)
        {
            if (entry == null || entry.Sel == null) return;
            Graphic graphic = entry.Sel.targetGraphic;
            if (graphic == null) graphic = entry.Sel.GetComponent<Graphic>();
            if (graphic == null) return;

            float distance = entry.Kind == UiNavKind.Slider || entry.Kind == UiNavKind.Toggle ? 3f : 4f;
            Outline ring = graphic.gameObject.AddComponent<Outline>();
            ring.effectColor = new Color(UiKit.Lime.r, UiKit.Lime.g, UiKit.Lime.b, 0.95f);
            ring.effectDistance = new Vector2(distance, -distance);
            ring.useGraphicAlpha = false;
            ring.enabled = false;
            entry.Ring = ring;

            if (entry.Kind == UiNavKind.Slider)
            {
                // 滑条不缩放整条（会把轨道也拉粗），只放大手柄 + 换色
                entry.FocusTransform = graphic.transform;
                entry.Tint = graphic as Image;
                if (entry.Tint != null) entry.TintBase = entry.Tint.color;
            }
            else if (entry.Kind == UiNavKind.Toggle)
            {
                entry.FocusTransform = graphic.transform;
            }
            else if (entry.Kind == UiNavKind.Button || entry.Kind == UiNavKind.Stepper)
            {
                entry.FocusTransform = entry.Sel.transform;
                // 按钮的焦点可视化 = 独立光层（btn-sq_focusglow：本体区 alpha=0、外扩 46px、自带暗缝 + 青环 + 光晕）
                BuildFocusGlow(entry);
            }
            // Focusable（人数卡片）：只描边，不缩放（卡片里的文字是兄弟节点，缩放会错位）
            if (entry.FocusTransform != null) entry.BaseScale = entry.FocusTransform.localScale;
        }

        /// <summary>
        /// 建按钮的焦点外发光层（2026-11-30 改版：**贴合按钮形状**）。
        /// 旧实现是一张固定 416×128 / border 62 的九宫格（`button-glow`）铺满本体 + 16px：控件比贴图矮时
        /// UGUI 只压上下两个切片 → 左右留 16px、上下被压到 12.4px、圆角还变成椭圆（rx 62 / ry 48），
        /// 于是「光框」和「胶囊按钮」是两种形状，小按钮上尤其明显。
        /// 现在交给 <see cref="UiKit.AddFocusGlow"/>：光层贴图按本体**实际显示尺寸**现生成
        /// （圆角矩形距离场套原光层径向剖面，见 <see cref="UiSprites.FocusGlow"/>），
        /// 所以光的外轮廓 = 本体轮廓向外均匀外扩 <see cref="UiArt.ButtonGlowPad"/>，任意尺寸都贴合；
        /// 尺寸变化（切分辨率 / 布局调整）由 <see cref="UiButtonFit"/> 跟着重生成，不是每帧。
        /// </summary>
        private void BuildFocusGlow(Entry entry)
        {
            Image img = UiKit.AddFocusGlow(entry.Sel);
            if (img == null) return;                 // 缺图 / 还没布局：退回 Outline 描边（SetFocusVisual 里判断）
            entry.Glow = img;
            entry.GlowLevel = 0f;
            entry.GlowTarget = 0f;
            _glowEntries.Add(entry);
        }

        private void SetFocusVisual(Entry entry, bool on)
        {
            if (entry == null) return;
            if (entry.NoVisual) return;      // 全屏热区（主页「任意键」）刻意不画焦点：整屏描边没有任何信息量
            // 有光层时不再叠 Outline：光层自带暗缝 + 青环，再叠一圈 4px 亮绿描边会把暗缝糊掉
            if (entry.Ring != null) entry.Ring.enabled = on && entry.Glow == null;
            if (entry.FocusTransform != null)
            {
                if (on) entry.FocusTransform.localScale = entry.BaseScale * FocusScale(entry.Kind);
                else entry.FocusTransform.localScale = entry.BaseScale;
            }
            if (entry.Tint != null) entry.Tint.color = on ? UiKit.Lime : entry.TintBase;
            if (entry.Glow != null)
            {
                entry.GlowTarget = on ? 1f : 0f;
                if (on) UiKit.SetActive(entry.Glow.gameObject, true);
            }
        }

        /// <summary>
        /// 推进焦点光层的淡入淡出（每帧在 <see cref="Tick"/> 最前面调，**不受输入可用性影响**：
        /// 输入探测失败时界面照样要有焦点高亮）。
        /// 淡入 0.10s / ease-out（1-(1-t)³，用户口径 0.20s → 0.10s）；淡出 0.08s / ease-in（t²，先快后慢）。
        /// level 归零后把节点 SetActive(false)，不留一个全透明 Image 在画布上。
        /// </summary>
        private void TickGlow(float dt)
        {
            for (int i = 0; i < _glowEntries.Count; i++)
            {
                Entry entry = _glowEntries[i];
                if (entry == null || entry.Glow == null) continue;
                if (Mathf.Approximately(entry.GlowLevel, entry.GlowTarget))
                {
                    if (entry.GlowTarget <= 0f && entry.Glow.gameObject.activeSelf)
                        UiKit.SetActive(entry.Glow.gameObject, false);
                    continue;
                }
                bool fadingIn = entry.GlowTarget > entry.GlowLevel;
                float duration = fadingIn ? GlowFadeInSec : GlowFadeOutSec;
                float stepSec = Mathf.Max(0.0001f, duration);
                float delta = Mathf.Max(0f, dt);
                entry.GlowLevel = Mathf.MoveTowards(entry.GlowLevel, entry.GlowTarget, delta / stepSec);
                float alpha = fadingIn
                    ? 1f - Mathf.Pow(1f - entry.GlowLevel, 3f)          // ease-out
                    : entry.GlowLevel * entry.GlowLevel;                // ease-in（淡出）
                Color c = entry.Glow.color;
                c.a = alpha;
                entry.Glow.color = c;
                if (fadingIn)
                {
                    entry.GlowInSec += delta;
                    entry.GlowInFrames++;
                }
                else
                {
                    entry.GlowInSec = 0f;
                    entry.GlowInFrames = 0;
                }
                if (entry.GlowLevel <= 0f) UiKit.SetActive(entry.Glow.gameObject, false);
#if UNITY_EDITOR
                // 只服务验收取证（打包后这段不参与编译）：淡入到 1 时打一行「累计 dt / 帧数」，
                // 这是「0.10s 内到位」的运行时实测值 —— 不靠肉眼也不靠编辑器墙钟。
                if (fadingIn && entry.GlowLevel >= 1f)
                {
                    Debug.Log("[UiNav] 焦点发光淡入完成 key=" + entry.Key
                        + " 累计dt=" + entry.GlowInSec.ToString("0.000")
                        + "s/" + GlowFadeInSec.ToString("0.00") + "s 帧=" + entry.GlowInFrames);
                    entry.GlowInSec = 0f;
                    entry.GlowInFrames = 0;
                }
#endif
            }
        }

        private static float FocusScale(UiNavKind kind)
        {
            switch (kind)
            {
                case UiNavKind.Button: return ScaleButton;
                case UiNavKind.Stepper: return ScaleButton;
                case UiNavKind.Toggle: return ScaleToggle;
                case UiNavKind.Slider: return ScaleHandle;
                default: return 1f;
            }
        }

        /// <summary>把焦点项滚进滚动区（设置面板的 1500 高列表）。</summary>
        private static void EnsureVisible(Selectable selectable)
        {
            if (selectable == null) return;
            ScrollRect scroll = selectable.GetComponentInParent<ScrollRect>();
            if (scroll == null || scroll.viewport == null || scroll.content == null) return;

            RectTransform target = selectable.transform as RectTransform;
            RectTransform viewport = scroll.viewport;
            RectTransform content = scroll.content;
            if (target == null) return;

            float scaleY = content.lossyScale.y;
            if (scaleY < 0.0001f) return;

            Vector3[] targetCorners = new Vector3[4];
            target.GetWorldCorners(targetCorners);
            Vector3[] viewCorners = new Vector3[4];
            viewport.GetWorldCorners(viewCorners);

            const float pad = 8f;
            float targetTop = targetCorners[1].y;
            float targetBottom = targetCorners[0].y;
            float viewTop = viewCorners[1].y;
            float viewBottom = viewCorners[0].y;

            float delta = 0f;
            if (targetTop > viewTop - pad) delta = targetTop - (viewTop - pad);
            else if (targetBottom < viewBottom + pad) delta = targetBottom - (viewBottom + pad);
            if (Mathf.Abs(delta) < 0.5f) return;

            Vector2 position = content.anchoredPosition;
            position.y -= delta / scaleY;

            // 夹在滚动范围内（content 顶部对齐、pivot 在顶部）
            float minY = Mathf.Min(0f, viewport.rect.height - content.rect.height);
            position.y = Mathf.Clamp(position.y, minY, 0f);
            content.anchoredPosition = position;
        }

        // ------------------------------------------------------------------
        // 每帧
        // ------------------------------------------------------------------

        /// <summary>每帧唯一入口：焦点兜底 → 读 D-pad / OK / Back → 更新高亮。</summary>
        public void Tick(float realDt)
        {
            // 焦点光层动画先推进：即使输入探测失败 / 当前无屏幕，已经在淡的光也要收干净
            TickGlow(realDt);
            if (_activeScreen == UiScreenId.None) return;
            if (!_inputProbed) ProbeInput();
            if (!_legacyOk) return;

            ResolveFocus(false);

            try
            {
                // 只认确认类（OK）：方向键 / 返回键 / 鼠标都不是开局信号
                AnyConfirmDown = ReadSubmitDown();
                if (ReadCancelDown())
                {
                    _submitHeld = false;
                    _submitHoldSec = 0f;
                    _menuFired = false;
                    if (BackRequested != null) BackRequested();
                    return;
                }

                ReadDirectional(realDt);
                if (DynamicSubmit != null)
                {
                    if (AnyConfirmDown && Time.unscaledTime >= _submitLockUntil) DynamicSubmit();
                }
                else HandleSubmit(realDt);

#if UNITY_EDITOR
                // 开发后门（仅编辑器）：L = 立刻导出体感日志。打包后这段不参与编译。
                if (UnityEngine.Input.GetKeyDown(KeyCode.L)) RequestDevLog();
#endif
            }
            catch (Exception e)
            {
                _legacyOk = false;
                Warn("读不到旧版 Input（Active Input Handling 可能只开了新输入系统）：遥控器导航停用 · "
                    + e.GetType().Name + ": " + e.Message);
            }
        }

        private void ProbeInput()
        {
            _inputProbed = true;
            try
            {
                UnityEngine.Input.GetKey(KeyCode.None);
                _legacyOk = true;
            }
            catch (Exception)
            {
                _legacyOk = false;
                Warn("旧版 Input 不可用：遥控器导航停用（把 Project Settings → Player → Active Input Handling 设为 Both）");
                return;
            }
            _hasSubmitAxis = HasAxis("Submit");
            _hasCancelAxis = HasAxis("Cancel");
            _hasVerticalAxis = HasAxis("Vertical");
            _hasHorizontalAxis = HasAxis("Horizontal");
            if (!_hasSubmitAxis) Warn("InputManager 里没有 Submit 轴：OK 只认 Return / KeypadEnter / JoystickButton0");
            if (!_hasCancelAxis) Warn("InputManager 里没有 Cancel 轴：Back 只认 Escape / JoystickButton1");
            if (!_hasVerticalAxis || !_hasHorizontalAxis)
            {
                Warn("InputManager 里缺 Vertical / Horizontal 轴：D-pad 只认方向键码（Android TV 上可能整块失效）");
            }
        }

        private static bool HasAxis(string name)
        {
            try
            {
                UnityEngine.Input.GetAxisRaw(name);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ------------------------------------------------------------------
        // 方向 / 重复
        // ------------------------------------------------------------------

        private void ReadDirectional(float realDt)
        {
            int code = ReadDirectionCode();
            if (code == 0)
            {
                _repeatCode = 0;
                _repeatHeldSec = 0f;
                _repeatPhase = 0;
                return;
            }

            UiNavDirection dir = (UiNavDirection)(code - 1);
            if (code != _repeatCode)
            {
                // 换方向：立刻走一格，然后重新开始等首次重复
                _repeatCode = code;
                _repeatHeldSec = 0f;
                _repeatPhase = 0;
                Step(dir);
                return;
            }

            _repeatHeldSec += realDt;
            if (_repeatPhase == 0)
            {
                if (_repeatHeldSec >= RepeatDelaySec)
                {
                    _repeatPhase = 1;
                    _repeatHeldSec = 0f;
                    Step(dir);
                }
            }
            else if (_repeatHeldSec >= RepeatRateSec)
            {
                _repeatHeldSec = 0f;
                Step(dir);
            }
        }

        /// <summary>1 = 上 / 2 = 下 / 3 = 左 / 4 = 右 / 0 = 没按。</summary>
        private int ReadDirectionCode()
        {
            float vertical = _hasVerticalAxis ? AxisRaw("Vertical") : 0f;
            if (vertical >= AxisThreshold) return AxisDirection((int)UiNavDirection.Up + 1);
            if (vertical <= -AxisThreshold) return AxisDirection((int)UiNavDirection.Down + 1);

            float horizontal = _hasHorizontalAxis ? AxisRaw("Horizontal") : 0f;
            if (horizontal <= -AxisThreshold) return AxisDirection((int)UiNavDirection.Left + 1);
            if (horizontal >= AxisThreshold) return AxisDirection((int)UiNavDirection.Right + 1);

            // 键码兜底：Android TV 的 D-pad 有些机型只报方向键码，不进食体轴
            if (UnityEngine.Input.GetKey(KeyCode.UpArrow)) return KeyDirection((int)UiNavDirection.Up + 1);
            if (UnityEngine.Input.GetKey(KeyCode.DownArrow)) return KeyDirection((int)UiNavDirection.Down + 1);
            if (UnityEngine.Input.GetKey(KeyCode.LeftArrow)) return KeyDirection((int)UiNavDirection.Left + 1);
            if (UnityEngine.Input.GetKey(KeyCode.RightArrow)) return KeyDirection((int)UiNavDirection.Right + 1);
            return 0;
        }

        private int AxisDirection(int code)
        {
            if (!_loggedAxisDirection)
            {
                _loggedAxisDirection = true;
                Debug.Log("[UI] D-pad 输入来自轴（Vertical / Horizontal）· 首个方向=" + (UiNavDirection)(code - 1));
            }
            return code;
        }

        private int KeyDirection(int code)
        {
            if (!_loggedKeyDirection)
            {
                _loggedKeyDirection = true;
                Debug.Log("[UI] D-pad 输入来自方向键码（UpArrow / DownArrow / LeftArrow / RightArrow）· 首个方向="
                    + (UiNavDirection)(code - 1));
            }
            return code;
        }

        private static float AxisRaw(string axis)
        {
            try
            {
                return UnityEngine.Input.GetAxisRaw(axis);
            }
            catch (Exception)
            {
                return 0f;
            }
        }

        private void Step(UiNavDirection dir)
        {
            if (DynamicMove != null) { DynamicMove(dir); return; }
            UiScreenSpec spec = UiNavSpec.Get(_activeScreen);
            if (spec == null || spec.Focusless) return;

            Entry current = _focused;
            if (current == null)
            {
                ResolveFocus(true);
                return;
            }

            UiNavNode node = spec.Find(current.Key);
            if (node == null) return;

            if (node.AdjustsWithLeftRight && (dir == UiNavDirection.Left || dir == UiNavDirection.Right))
            {
                int step = dir == UiNavDirection.Right ? 1 : -1;
                if (node.Kind == UiNavKind.Slider)
                {
                    AdjustSlider(current.Sel as Slider, step);
                    return;
                }
                // 步进器（例如标题页「角色」）：左右改值、焦点不动；值由注册方维护
                if (StepRequested != null) StepRequested(current.Key, step);
                return;
            }

            string dest = node.Edge(dir);
            if (string.IsNullOrEmpty(dest)) return;

            Entry target;
            Dictionary<string, Entry> map;
            if (!_screens.TryGetValue(_activeScreen, out map) || map == null || !map.TryGetValue(dest, out target))
            {
                return;
            }
            if (!IsUsable(target))
            {
                ResolveFocus(true);
                return;
            }
            Select(target, true);   // 玩家按方向键真的走了一格：响一声 UiMove
        }

        private static void AdjustSlider(Slider slider, int sign)
        {
            if (slider == null || !slider.IsInteractable()) return;
            float range = slider.maxValue - slider.minValue;
            if (range <= 0.0001f) return;
            float next = slider.value + range * SliderStepFraction * sign;
            slider.value = Mathf.Clamp(next, slider.minValue, slider.maxValue);
        }

        // ------------------------------------------------------------------
        // OK / 长按
        // ------------------------------------------------------------------

        private void HandleSubmit(float realDt)
        {
            if (Time.unscaledTime < _submitLockUntil)
            {
                // 锁定期内既不提交、也不累计长按；但要把按键状态吃掉，避免解锁瞬间补一次提交。
                _submitHeld = ReadSubmitHeld();
                _submitHoldSec = 0f;
                return;
            }
            if (ReadSubmitDown())
            {
                Submit();
                _submitHeld = true;
                _submitHoldSec = 0f;
                _menuFired = false;
                return;
            }

            if (!_submitHeld) return;
            if (!ReadSubmitHeld())
            {
                _submitHeld = false;
                _submitHoldSec = 0f;
                _menuFired = false;
                return;
            }

            _submitHoldSec += realDt;
            if (_menuFired || _submitHoldSec < HoldMenuSec) return;

            // 只有无焦点屏幕（局内）才把长按当菜单：有焦点的屏幕上长按 = 一直按住 OK，不该跳出设置
            UiScreenSpec spec = UiNavSpec.Get(_activeScreen);
            if (spec == null || !spec.Focusless) return;

            _menuFired = true;
            if (MenuRequested != null) MenuRequested();
        }

        /// <summary>OK：把提交事件发给当前焦点控件（Button / Toggle 都实现 ISubmitHandler）。滑条不提交。</summary>
        private void Submit()
        {
            Entry entry = _focused;
            if (entry == null || entry.Sel == null) return;
            if (!IsUsable(entry)) return;
            if (entry.Kind == UiNavKind.Slider) return;

            EventSystem es = EventSystem.current;
            if (es == null) return;
            BaseEventData data = new BaseEventData(es);
            ExecuteEvents.Execute(entry.Sel.gameObject, data, ExecuteEvents.submitHandler);
        }

        private bool ReadSubmitDown()
        {
            bool down = false;
            if (UnityEngine.Input.GetKeyDown(KeyCode.Return)) down = true;
            else if (UnityEngine.Input.GetKeyDown(KeyCode.KeypadEnter)) down = true;
            else if (UnityEngine.Input.GetKeyDown(KeyCode.JoystickButton0)) down = true;
            else if (_hasSubmitAxis && UnityEngine.Input.GetButtonDown("Submit")) down = true;
            if (down && !_loggedSubmit)
            {
                _loggedSubmit = true;
                Debug.Log("[UI] OK 输入已收到（Submit 轴 / Return / KeypadEnter / JoystickButton0）");
            }
            return down;
        }

        private bool ReadSubmitHeld()
        {
            if (UnityEngine.Input.GetKey(KeyCode.Return)) return true;
            if (UnityEngine.Input.GetKey(KeyCode.KeypadEnter)) return true;
            if (UnityEngine.Input.GetKey(KeyCode.JoystickButton0)) return true;
            if (_hasSubmitAxis && UnityEngine.Input.GetButton("Submit")) return true;
            return false;
        }

        private bool ReadCancelDown()
        {
            bool down = false;
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape)) down = true;
            else if (UnityEngine.Input.GetKeyDown(KeyCode.JoystickButton1)) down = true;
            else if (_hasCancelAxis && UnityEngine.Input.GetButtonDown("Cancel")) down = true;
            if (down && !_loggedCancel)
            {
                _loggedCancel = true;
                Debug.Log("[UI] Back 输入已收到（Cancel 轴 / Escape / JoystickButton1）");
            }
            return down;
        }

        // ------------------------------------------------------------------
        // 诊断
        // ------------------------------------------------------------------

        private void Warn(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (!_warned.Add(message)) return;
            Debug.LogWarning("[UI] 遥控器导航：" + message);
        }

        /// <summary>当前屏幕已注册的控件数（断言 / 诊断用）。</summary>
        public int BoundCount(UiScreenId screen)
        {
            Dictionary<string, Entry> map;
            return _screens.TryGetValue(screen, out map) && map != null ? map.Count : 0;
        }
    }
}
