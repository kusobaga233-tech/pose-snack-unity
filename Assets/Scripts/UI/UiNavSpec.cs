using System;
using System.Collections.Generic;

namespace PoseSnake.UI
{
    /// <summary>
    /// 一个「屏幕」的身份（遥控器导航的焦点作用域）。
    /// 玩法职责：焦点永远只属于某一个屏幕 —— 标题 / 启动 / 暂停 / 结算 / 设置 / 设置模式弹层 / 局内；
    /// 局内是 NoFocus 屏幕（D-pad 不做事，方向键归体感）。
    /// 本枚举不依赖 UnityEngine：<see cref="UiNavSpec"/> 是纯数据表，离线断言可以直接跑。
    /// </summary>
    public enum UiScreenId
    {
        /// <summary>没有屏幕（启动中 / 已释放）。</summary>
        None = 0,

        /// <summary>标题页。</summary>
        Title = 1,

        /// <summary>启动层（六步卡片 / 失败卡片）。</summary>
        Boot = 2,

        /// <summary>暂停层。</summary>
        Pause = 3,

        /// <summary>结算页。</summary>
        Result = 4,

        /// <summary>设置 / 调试面板（对局中展开）。</summary>
        Settings = 5,

        /// <summary>设置里的「比赛模式」弹层。</summary>
        SettingsMode = 6,

        /// <summary>对局中（无焦点：体感操作，D-pad 不做事）。</summary>
        Game = 7
    }

    /// <summary>可聚焦控件的种类（决定 OK / 左右的行为）。</summary>
    public enum UiNavKind
    {
        /// <summary>按钮：OK = 点一下；左右 = 移动焦点。</summary>
        Button = 0,

        /// <summary>滑条：左右 = 调值（焦点不动）；OK = 不做事。</summary>
        Slider = 1,

        /// <summary>开关：OK = 切换；左右 = 移动焦点。</summary>
        Toggle = 2,

        /// <summary>通用可聚焦控件（人数卡片之类）：OK = 提交；左右 = 移动焦点。</summary>
        Focusable = 3,

        /// <summary>
        /// 步进器（单值控件，例如标题页「角色」）：左右 = 交给 <see cref="UiNav.StepRequested"/> 改值（焦点不动）；
        /// OK = 照常提交（等于"下一个"）。与滑条的区别：步进器的值是离散项，由注册方自己维护。
        /// </summary>
        Stepper = 4
    }

    /// <summary>四个方向（与 UGUI 的 Navigation 一一对应）。</summary>
    public enum UiNavDirection
    {
        /// <summary>上。</summary>
        Up = 0,

        /// <summary>下。</summary>
        Down = 1,

        /// <summary>左。</summary>
        Left = 2,

        /// <summary>右。</summary>
        Right = 3
    }

    /// <summary>
    /// 导航图里的一个可聚焦控件：key + 种类 + 四个方向的显式去向。
    /// 「边界」用 <see cref="UiNavSpec.Stay"/>（空串）显式声明 = 到了边上就不动，而不是没写。
    /// </summary>
    public sealed class UiNavNode
    {
        /// <summary>屏幕内唯一的控件 key（与 UI 里注册时用的 key 一致）。</summary>
        public readonly string Key;

        /// <summary>控件种类（决定 OK / 左右的语义）。</summary>
        public readonly UiNavKind Kind;

        /// <summary>可选控件：只有编辑器 / 特定条件才注册（例如「先用方向键玩」）。</summary>
        public bool Optional;

        /// <summary>上方向去向（key 或 <see cref="UiNavSpec.Stay"/>）。</summary>
        public string Up = UiNavSpec.Stay;

        /// <summary>下方向去向。</summary>
        public string Down = UiNavSpec.Stay;

        /// <summary>左方向去向。</summary>
        public string Left = UiNavSpec.Stay;

        /// <summary>右方向去向。</summary>
        public string Right = UiNavSpec.Stay;

        /// <summary>建一个节点（四个方向默认都是「停在原地」，必须显式再连）。</summary>
        public UiNavNode(string key, UiNavKind kind)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("导航节点 key 不能为空", "key");
            Key = key;
            Kind = kind;
        }

        /// <summary>左右是否用于调值 / 步进（滑条与步进器；其余控件左右 = 移动焦点）。</summary>
        public bool AdjustsWithLeftRight
        {
            get { return Kind == UiNavKind.Slider || Kind == UiNavKind.Stepper; }
        }

        /// <summary>OK 是否有动作（按钮 / 开关 / 通用控件 = 有；滑条 = 没有）。</summary>
        public bool SubmitsOnOk
        {
            get { return Kind != UiNavKind.Slider; }
        }

        /// <summary>取某个方向的去向（key 或 Stay）。</summary>
        public string Edge(UiNavDirection direction)
        {
            switch (direction)
            {
                case UiNavDirection.Up: return Up;
                case UiNavDirection.Down: return Down;
                case UiNavDirection.Left: return Left;
                case UiNavDirection.Right: return Right;
                default: return Up;
            }
        }

        /// <summary>连一条边（返回自身，方便链式写）。</summary>
        public UiNavNode Link(UiNavDirection direction, string target)
        {
            string dest = target == null ? UiNavSpec.Stay : target;
            switch (direction)
            {
                case UiNavDirection.Up: Up = dest; break;
                case UiNavDirection.Down: Down = dest; break;
                case UiNavDirection.Left: Left = dest; break;
                case UiNavDirection.Right: Right = dest; break;
            }
            return this;
        }

        /// <summary>标记成可选控件（默认焦点 / 可达性检查会放它一马）。</summary>
        public UiNavNode MarkOptional()
        {
            Optional = true;
            return this;
        }

        /// <summary>调试文本。</summary>
        public override string ToString()
        {
            return Key + "(" + Kind + ") up=" + Show(Up) + " down=" + Show(Down)
                + " left=" + Show(Left) + " right=" + Show(Right);
        }

        private static string Show(string key)
        {
            return string.IsNullOrEmpty(key) ? "-" : key;
        }
    }

    /// <summary>
    /// 一个屏幕的完整导航定义：默认焦点 + 备选焦点 + 控件表。
    /// 不依赖 UnityEngine，构造完就是一份可校验的数据。
    /// </summary>
    public sealed class UiScreenSpec
    {
        private readonly List<UiNavNode> _nodes = new List<UiNavNode>();

        /// <summary>屏幕 id。</summary>
        public readonly UiScreenId Id;

        /// <summary>屏幕中文名（日志 / 文档 / 断言消息用）。</summary>
        public readonly string Name;

        /// <summary>默认焦点 key（屏幕出现时落在这里）。</summary>
        public string DefaultKey = UiNavSpec.Stay;

        /// <summary>备选焦点 key：默认项不可交互时（例如结算演出未结束）落到这里。</summary>
        public string AlternateKey = UiNavSpec.Stay;

        /// <summary>无焦点屏幕（局内）：不选任何控件，D-pad 不做事。</summary>
        public bool Focusless;

        /// <summary>建一个屏幕定义。</summary>
        public UiScreenSpec(UiScreenId id, string name)
        {
            Id = id;
            Name = name;
        }

        /// <summary>控件表（顺序 = 从上到下的视觉顺序，断言按它走链）。</summary>
        public List<UiNavNode> Nodes
        {
            get { return _nodes; }
        }

        /// <summary>加一个控件。</summary>
        public UiScreenSpec Add(UiNavNode node)
        {
            if (node != null) _nodes.Add(node);
            return this;
        }

        /// <summary>声明默认焦点。</summary>
        public UiScreenSpec Default(string key)
        {
            DefaultKey = key == null ? UiNavSpec.Stay : key;
            return this;
        }

        /// <summary>声明备选焦点。</summary>
        public UiScreenSpec Alternate(string key)
        {
            AlternateKey = key == null ? UiNavSpec.Stay : key;
            return this;
        }

        /// <summary>标记为无焦点屏幕。</summary>
        public UiScreenSpec MarkFocusless()
        {
            Focusless = true;
            return this;
        }

        /// <summary>按键取控件（没有返回 null）。</summary>
        public UiNavNode Find(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < _nodes.Count; i++)
            {
                if (_nodes[i].Key == key) return _nodes[i];
            }
            return null;
        }

        /// <summary>是否声明了这个 key。</summary>
        public bool HasKey(string key)
        {
            return Find(key) != null;
        }

        /// <summary>常驻（非可选）控件 key 列表 —— 屏幕代码必须把它们全部注册上。</summary>
        public List<string> RequiredKeys()
        {
            List<string> keys = new List<string>(_nodes.Count);
            for (int i = 0; i < _nodes.Count; i++)
            {
                if (!_nodes[i].Optional) keys.Add(_nodes[i].Key);
            }
            return keys;
        }

        /// <summary>调试文本。</summary>
        public override string ToString()
        {
            return Name + " default=" + (string.IsNullOrEmpty(DefaultKey) ? "-" : DefaultKey)
                + " alternate=" + (string.IsNullOrEmpty(AlternateKey) ? "-" : AlternateKey)
                + " nodes=" + _nodes.Count + (Focusless ? " focusless" : string.Empty);
        }
    }

    /// <summary>
    /// 遥控器导航图（唯一出处）：每个屏幕的默认焦点、每个控件的四向去向、OK / 左右的语义，全部写在这里。
    /// 玩法职责：
    ///   · <see cref="UiNav"/> 只负责「读输入 → 查这张表 → 改 UGUI 的显式导航」，
    ///     不在视图代码里再写第二份「按什么键去哪里」，避免复杂布局里 UGUI 自动导航乱跳；
    ///   · 本文件不依赖 UnityEngine（只 using System / System.Collections.Generic），
    ///     离线断言可以把本文件单独编译成 exe 直接执行 <see cref="Validate"/>；
    ///   · 边界必须显式写成 <see cref="Stay"/>：漏写（null）= 断言失败，不是「碰巧不动」。
    /// 改动本文件 = 改遥控器体验，必须同步 docs/TV_INPUT_NOTES.md 的焦点图。
    /// </summary>
    public static class UiNavSpec
    {
        // ------------------------------------------------------------------
        // 常量
        // ------------------------------------------------------------------

        /// <summary>方向上的「边界」：到了屏幕上/下/左/右的边缘，焦点停在原地。</summary>
        public const string Stay = "";

        // ---- 标题页 ----
        /// <summary>「开始游戏 / 取消启动 / 重新尝试」。标题页默认焦点。</summary>
        public const string TitleStart = "title.start";

        /// <summary>「先用方向键玩」（仅编辑器有）。</summary>
        public const string TitleKeyboard = "title.keyboard";

        /// <summary>1 人卡片。</summary>
        public const string TitlePlayers1 = "title.players1";

        /// <summary>2 人卡片。</summary>
        public const string TitlePlayers2 = "title.players2";

        /// <summary>「玩法与操作说明」折叠头。</summary>
        public const string TitleRules = "title.rules";

        /// <summary>右上角「直接开玩」（仅编辑器有）。</summary>
        public const string TitleQuickPlay = "title.quickplay";

        /// <summary>标题页「角色」步进器（左右换角色 / OK 下一个）。</summary>
        public const string TitleSkin = "title.skin";

        // ---- 启动层 ----
        /// <summary>「取消启动 / 重新尝试」。启动层默认焦点。</summary>
        public const string BootAction = "boot.action";

        /// <summary>启动层的「先用方向键玩」（仅编辑器有）。</summary>
        public const string BootKeyboard = "boot.keyboard";

        // ---- 暂停层 ----
        /// <summary>「继续游戏」。暂停层默认焦点。</summary>
        public const string PauseResume = "pause.resume";

        /// <summary>「设置」。</summary>
        public const string PauseSettings = "pause.settings";

        /// <summary>「返回主界面」（新 id，不复用上面两个）。</summary>
        public const string PauseLeave = "pause.leave";

        // ---- 结算页 ----
        /// <summary>「再来一局」。结算页默认焦点（演出未结束时自动落到「跳过演出」）。</summary>
        public const string ResultAgain = "result.again";

        /// <summary>「跳过演出」（演出未结束时是备选焦点）。</summary>
        public const string ResultSkip = "result.skip";

        /// <summary>
        /// 「返回主界面」：结算后不必重启进程就能换人数 / 换角色（TODO_UNFINISHED B5）。
        /// key 必须与 <c>ResultScreen.LeaveNavKey</c>（"result.leave"）逐字一致 —— 结算页按
        /// 「图里声明了才注册」的方式绑定它，这条 id 一缺，D-pad 就永远走不到那个按钮。
        /// </summary>
        public const string ResultLeave = "result.leave";

        // ---- 设置面板（对局中） ----
        /// <summary>「收起」。</summary>
        public const string SettingsClose = "settings.close";

        /// <summary>「比赛模式」下拉按钮（打开模式弹层）。</summary>
        public const string SettingsMode = "settings.mode";

        /// <summary>「NPC 蛇头造型」开关。</summary>
        public const string SettingsHeadStyle = "settings.headstyle";

        /// <summary>角色皮肤「◀ 上一个」。</summary>
        public const string SettingsSkinPrev = "settings.skin.prev";

        /// <summary>角色皮肤「下一个 ▶」。</summary>
        public const string SettingsSkinNext = "settings.skin.next";

        /// <summary>控制手「自动」。</summary>
        public const string SettingsHand0 = "settings.hand.auto";

        /// <summary>控制手「右手」。</summary>
        public const string SettingsHand1 = "settings.hand.right";

        /// <summary>控制手「左手」。</summary>
        public const string SettingsHand2 = "settings.hand.left";

        /// <summary>「录制体感日志」开关。</summary>
        public const string SettingsLogToggle = "settings.log.toggle";

        /// <summary>「导出 JSON」。</summary>
        public const string SettingsLogJson = "settings.log.json";

        /// <summary>「导出 CSV」。</summary>
        public const string SettingsLogCsv = "settings.log.csv";

        /// <summary>「清空日志」。</summary>
        public const string SettingsLogClear = "settings.log.clear";

        /// <summary>「静音」（全部音效 + BGM 一起静）开关。</summary>
        public const string SettingsMute = "settings.mute";

        // ---- 设置 → 比赛模式弹层 ----
        /// <summary>「2 分钟限时排位」。模式弹层默认焦点。</summary>
        public const string SettingsModeTimed = "settings.popup.timed";

        /// <summary>「无尽练习」。</summary>
        public const string SettingsModeEndless = "settings.popup.endless";

        /// <summary>
        /// 设置面板里 15 条滑条的 key，顺序 = 面板从上到下的视觉顺序，
        /// 下标与 SettingsPanel.Kind 一一对应（枚举值就是视觉顺序）。
        /// </summary>
        public static readonly string[] SettingsSliderKeys =
        {
            "settings.centerT",      // 0 圆心高度
            "settings.centerX",      // 1 圆心左右
            "settings.turnRate",     // 2 转向角速度
            "settings.speedMin",     // 3 速度下限
            "settings.speedMax",     // 4 速度上限
            "settings.speedNear",    // 5 起速距离
            "settings.speedFar",     // 6 满速距离
            "settings.speedSmooth",  // 7 速度平滑
            "settings.slowStrength", // 8 体型减速强度
            "settings.slowScale",    // 9 减速尺度
            "settings.girth",        // 10 大蛇加粗
            "settings.respawnFreeze",// 11 复活静止保护
            "settings.aiLevel",      // 12 AI 难度系数
            "settings.aiMistake",    // 13 AI 失误频率
            "settings.aiPressure"    // 14 AI 压迫强度
        };

        /// <summary>设置面板里「比赛模式」行插在第几条滑条之后（= 12，插在 s11 与 s12 之间）。</summary>
        public const int SettingsModeAfterSlider = 11;

        // ------------------------------------------------------------------
        // 屏幕清单
        // ------------------------------------------------------------------

        private static readonly UiScreenId[] _screenOrder =
        {
            UiScreenId.Title,
            UiScreenId.Boot,
            UiScreenId.Pause,
            UiScreenId.Result,
            UiScreenId.Settings,
            UiScreenId.SettingsMode,
            UiScreenId.Game
        };

        private static Dictionary<UiScreenId, UiScreenSpec> _map;
        private static readonly object _buildLock = new object();

        /// <summary>全部屏幕（顺序 = 文档里的顺序）。</summary>
        public static UiScreenId[] Screens
        {
            get
            {
                UiScreenId[] copy = new UiScreenId[_screenOrder.Length];
                Array.Copy(_screenOrder, copy, _screenOrder.Length);
                return copy;
            }
        }

        /// <summary>取一个屏幕定义（没有返回 null）。</summary>
        public static UiScreenSpec Get(UiScreenId id)
        {
            EnsureBuilt();
            UiScreenSpec spec;
            return _map.TryGetValue(id, out spec) ? spec : null;
        }

        /// <summary>屏幕中文名（日志用）。</summary>
        public static string ScreenName(UiScreenId id)
        {
            UiScreenSpec spec = Get(id);
            return spec != null ? spec.Name : id.ToString();
        }

        // ------------------------------------------------------------------
        // 校验（离线断言直接调它；UiNav 也在 Commit 时自检）
        // ------------------------------------------------------------------

        /// <summary>
        /// 校验整张导航图。返回错误列表（空 = 通过）：
        ///   ① 每个屏幕都有默认焦点，且该焦点是常驻、可聚焦的控件；
        ///   ② 每个控件的四个方向都「显式声明」过（key 或 Stay），去向必须存在且不能指向自己；
        ///   ③ 滑条：左右必须是 Stay（留给调值），OK 不提交；按钮 / 开关 / 通用控件：OK 必须提交；
        ///   ④ 除可选控件外，所有控件都能从默认焦点走到（导航图闭合，没有孤岛）。
        /// </summary>
        public static List<string> Validate()
        {
            EnsureBuilt();
            List<string> errors = new List<string>();

            for (int i = 0; i < _screenOrder.Length; i++)
            {
                UiScreenSpec spec = Get(_screenOrder[i]);
                if (spec == null)
                {
                    errors.Add("导航图缺少屏幕 " + _screenOrder[i]);
                    continue;
                }
                ValidateScreen(spec, errors);
            }
            ValidateRequiredContent(errors);
            return errors;
        }

        private static void ValidateScreen(UiScreenSpec spec, List<string> errors)
        {
            if (spec.Focusless)
            {
                if (spec.Nodes.Count != 0) errors.Add(spec.Name + "：无焦点屏幕不该有可聚焦控件");
                if (!string.IsNullOrEmpty(spec.DefaultKey)) errors.Add(spec.Name + "：无焦点屏幕不该声明默认焦点");
                return;
            }
            if (spec.Nodes.Count == 0)
            {
                errors.Add(spec.Name + "：没有任何可聚焦控件");
                return;
            }
            if (string.IsNullOrEmpty(spec.DefaultKey))
            {
                errors.Add(spec.Name + "：没有声明默认焦点");
            }
            else
            {
                UiNavNode def = spec.Find(spec.DefaultKey);
                if (def == null) errors.Add(spec.Name + "：默认焦点 " + spec.DefaultKey + " 不在控件表里");
                else
                {
                    if (def.Optional) errors.Add(spec.Name + "：默认焦点不能是可选控件 " + spec.DefaultKey);
                    if (!def.SubmitsOnOk && def.Kind != UiNavKind.Slider)
                        errors.Add(spec.Name + "：默认焦点 " + spec.DefaultKey + " 不是可交互控件");
                }
            }
            if (!string.IsNullOrEmpty(spec.AlternateKey))
            {
                UiNavNode alt = spec.Find(spec.AlternateKey);
                if (alt == null) errors.Add(spec.Name + "：备选焦点 " + spec.AlternateKey + " 不在控件表里");
                else if (alt.Optional) errors.Add(spec.Name + "：备选焦点不能是可选控件 " + spec.AlternateKey);
            }

            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < spec.Nodes.Count; i++)
            {
                UiNavNode node = spec.Nodes[i];
                if (string.IsNullOrEmpty(node.Key))
                {
                    errors.Add(spec.Name + "：存在空 key 的控件");
                    continue;
                }
                if (!seen.Add(node.Key)) errors.Add(spec.Name + "：控件 key 重复 " + node.Key);

                ValidateEdge(spec, node, UiNavDirection.Up, node.Up, errors);
                ValidateEdge(spec, node, UiNavDirection.Down, node.Down, errors);
                ValidateEdge(spec, node, UiNavDirection.Left, node.Left, errors);
                ValidateEdge(spec, node, UiNavDirection.Right, node.Right, errors);

                if (node.Kind == UiNavKind.Slider || node.Kind == UiNavKind.Stepper)
                {
                    if (node.Left != Stay || node.Right != Stay)
                        errors.Add(spec.Name + "：" + node.Key + " 是" + node.Kind + "，左右必须留给调值 / 步进（Stay）");
                    if (node.Kind == UiNavKind.Slider && node.SubmitsOnOk)
                        errors.Add(spec.Name + "：" + node.Key + " 是滑条，OK 不应该提交");
                }
                else if (!node.SubmitsOnOk)
                {
                    errors.Add(spec.Name + "：" + node.Key + " 是 " + node.Kind + "，OK 必须有动作");
                }
            }

            // 可达性：从默认焦点出发，沿四向边能走遍所有常驻控件
            HashSet<string> reached = new HashSet<string>();
            Queue<string> queue = new Queue<string>();
            if (spec.HasKey(spec.DefaultKey))
            {
                queue.Enqueue(spec.DefaultKey);
                reached.Add(spec.DefaultKey);
            }
            while (queue.Count > 0)
            {
                UiNavNode node = spec.Find(queue.Dequeue());
                if (node == null) continue;
                for (int d = 0; d < 4; d++)
                {
                    UiNavDirection dir = (UiNavDirection)d;
                    string dest = node.Edge(dir);
                    if (string.IsNullOrEmpty(dest) || !spec.HasKey(dest)) continue;
                    if (reached.Add(dest)) queue.Enqueue(dest);
                }
            }
            for (int i = 0; i < spec.Nodes.Count; i++)
            {
                UiNavNode node = spec.Nodes[i];
                if (node.Optional) continue;
                if (!reached.Contains(node.Key))
                    errors.Add(spec.Name + "：" + node.Key + " 从默认焦点走不到（导航图不闭合）");
            }
        }

        private static void ValidateEdge(UiScreenSpec spec, UiNavNode node, UiNavDirection dir, string dest, List<string> errors)
        {
            if (dest == null)
            {
                errors.Add(spec.Name + "：" + node.Key + " 的 " + dir + " 方向没有声明（Stay 也要显式写）");
                return;
            }
            if (dest == Stay) return;   // 显式边界
            if (dest == node.Key)
            {
                errors.Add(spec.Name + "：" + node.Key + " 的 " + dir + " 指向自己（边界请写 Stay）");
                return;
            }
            if (!spec.HasKey(dest))
                errors.Add(spec.Name + "：" + node.Key + " 的 " + dir + " 指向不存在的控件 " + dest);
        }

        /// <summary>关键屏幕的关键控件必须都在（防止改布局时把整块控件遗忘了）。</summary>
        private static void ValidateRequiredContent(List<string> errors)
        {
            RequireKeys(errors, UiScreenId.Title, new string[]
            {
                TitleStart, TitlePlayers1, TitlePlayers2, TitleRules, TitleKeyboard, TitleQuickPlay, TitleSkin
            });
            RequireKeys(errors, UiScreenId.Boot, new string[] { BootAction, BootKeyboard });
            RequireKeys(errors, UiScreenId.Pause, new string[] { PauseResume, PauseSettings, PauseLeave });
            RequireKeys(errors, UiScreenId.Result, new string[] { ResultAgain, ResultSkip, ResultLeave });
            RequireKeys(errors, UiScreenId.SettingsMode, new string[] { SettingsModeTimed, SettingsModeEndless });
            RequireKeys(errors, UiScreenId.Settings, new string[]
            {
                SettingsClose, SettingsMode, SettingsHeadStyle, SettingsSkinPrev, SettingsSkinNext, SettingsMute,
                SettingsHand0, SettingsHand1, SettingsHand2,
                SettingsLogToggle, SettingsLogJson, SettingsLogCsv, SettingsLogClear
            });
            for (int i = 0; i < SettingsSliderKeys.Length; i++)
            {
                RequireKeys(errors, UiScreenId.Settings, new string[] { SettingsSliderKeys[i] });
            }

            // 语义断言：结算页默认「再来一局」、备选「跳过演出」；标题页默认「开始游戏」；
            // 暂停页默认「继续游戏」；启动层默认「取消 / 重试」；局内无焦点。
            UiScreenSpec result = Get(UiScreenId.Result);
            if (result != null)
            {
                if (result.DefaultKey != ResultAgain) errors.Add("结算页默认焦点必须是「再来一局」");
                if (result.AlternateKey != ResultSkip) errors.Add("结算页备选焦点必须是「跳过演出」");
            }
            UiScreenSpec title = Get(UiScreenId.Title);
            if (title != null && title.DefaultKey != TitleStart) errors.Add("标题页默认焦点必须是「开始游戏」");
            UiScreenSpec pause = Get(UiScreenId.Pause);
            if (pause != null && pause.DefaultKey != PauseResume) errors.Add("暂停页默认焦点必须是「继续游戏」");
            UiScreenSpec boot = Get(UiScreenId.Boot);
            if (boot != null && boot.DefaultKey != BootAction) errors.Add("启动层默认焦点必须是主操作按钮");
            UiScreenSpec game = Get(UiScreenId.Game);
            if (game == null || !game.Focusless) errors.Add("局内必须是无焦点屏幕（D-pad 不做事）");

            // 种类断言：滑条 / 开关的语义必须与控件类型对得上
            RequireKind(errors, UiScreenId.Result, ResultAgain, UiNavKind.Button);
            RequireKind(errors, UiScreenId.Result, ResultSkip, UiNavKind.Button);
            RequireKind(errors, UiScreenId.Result, ResultLeave, UiNavKind.Button);
            RequireKind(errors, UiScreenId.Settings, SettingsHeadStyle, UiNavKind.Toggle);
            RequireKind(errors, UiScreenId.Settings, SettingsMute, UiNavKind.Toggle);
            RequireKind(errors, UiScreenId.Settings, SettingsLogToggle, UiNavKind.Toggle);
            RequireKind(errors, UiScreenId.Settings, SettingsMode, UiNavKind.Button);
            for (int i = 0; i < SettingsSliderKeys.Length; i++)
            {
                RequireKind(errors, UiScreenId.Settings, SettingsSliderKeys[i], UiNavKind.Slider);
            }
        }

        private static void RequireKeys(List<string> errors, UiScreenId id, string[] keys)
        {
            UiScreenSpec spec = Get(id);
            if (spec == null)
            {
                errors.Add("导航图缺少屏幕 " + id);
                return;
            }
            for (int i = 0; i < keys.Length; i++)
            {
                if (!spec.HasKey(keys[i])) errors.Add(spec.Name + "：缺少控件 " + keys[i]);
            }
        }

        private static void RequireKind(List<string> errors, UiScreenId id, string key, UiNavKind kind)
        {
            UiScreenSpec spec = Get(id);
            if (spec == null) return;
            UiNavNode node = spec.Find(key);
            if (node == null) return;   // 缺控件已由 RequireKeys 报过
            if (node.Kind != kind) errors.Add(spec.Name + "：" + key + " 应该是 " + kind + "，实际是 " + node.Kind);
        }

        // ------------------------------------------------------------------
        // 建表
        // ------------------------------------------------------------------

        private static void EnsureBuilt()
        {
            if (_map != null) return;
            lock (_buildLock)
            {
                if (_map != null) return;
                Dictionary<UiScreenId, UiScreenSpec> map = new Dictionary<UiScreenId, UiScreenSpec>();
                UiScreenSpec[] screens = new UiScreenSpec[]
                {
                    BuildTitle(),
                    BuildBoot(),
                    BuildPause(),
                    BuildResult(),
                    BuildSettings(),
                    BuildSettingsMode(),
                    BuildGame()
                };
                for (int i = 0; i < screens.Length; i++) map[screens[i].Id] = screens[i];
                _map = map;
            }
        }

        /// <summary>
        /// 标题页焦点图（与 TitleScreen 的实际排布一致，从上到下）：
        ///   人数卡片 [1 人] [2 人]
        ///   [开始游戏]（编辑器里右边多一只「先用方向键玩」*）
        ///   [◀ 角色：X ▶]（左右直接换角色，OK = 下一个）
        ///   ▶ 玩法与操作说明
        ///   （右上角「直接开玩」*）
        ///   竖向：人数 → 开始 → 角色 → 折叠头；人数卡片左右相邻。
        /// 角色是 <see cref="UiNavKind.Stepper"/>：左右留给换角色（Stay），所以进出都走上下。
        /// </summary>
        private static UiScreenSpec BuildTitle()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Title, "标题页");

            // 人数卡片（同一行，左右相邻；上方是面板顶部 = 边界）
            s.Add(new UiNavNode(TitlePlayers1, UiNavKind.Focusable));
            s.Add(new UiNavNode(TitlePlayers2, UiNavKind.Focusable));
            s.Add(new UiNavNode(TitleStart, UiNavKind.Button));
            s.Add(new UiNavNode(TitleKeyboard, UiNavKind.Button).MarkOptional());
            s.Add(new UiNavNode(TitleRules, UiNavKind.Button));
            s.Add(new UiNavNode(TitleQuickPlay, UiNavKind.Button).MarkOptional());
            s.Add(new UiNavNode(TitleSkin, UiNavKind.Stepper));

            s.Find(TitlePlayers1)
                .Link(UiNavDirection.Right, TitlePlayers2)
                .Link(UiNavDirection.Up, TitleQuickPlay)
                .Link(UiNavDirection.Down, TitleStart);
            s.Find(TitlePlayers2)
                .Link(UiNavDirection.Left, TitlePlayers1)
                .Link(UiNavDirection.Up, TitleQuickPlay)
                .Link(UiNavDirection.Down, TitleStart);
            s.Find(TitleStart)
                .Link(UiNavDirection.Up, TitlePlayers1)
                .Link(UiNavDirection.Down, TitleSkin)
                .Link(UiNavDirection.Right, TitleKeyboard);
            // 角色：左右 = 换角色（Stay），上下 = 进出
            s.Find(TitleSkin)
                .Link(UiNavDirection.Up, TitleStart)
                .Link(UiNavDirection.Down, TitleRules);
            s.Find(TitleKeyboard)
                .Link(UiNavDirection.Up, TitlePlayers2)
                .Link(UiNavDirection.Down, TitleRules)
                .Link(UiNavDirection.Left, TitleStart);
            s.Find(TitleRules).Link(UiNavDirection.Up, TitleSkin);
            s.Find(TitleQuickPlay)
                .Link(UiNavDirection.Down, TitleStart)
                .Link(UiNavDirection.Left, TitlePlayers2);

            return s.Default(TitleStart);
        }

        /// <summary>启动层：主操作（取消 / 重试）+ 编辑器专属键盘出口。</summary>
        private static UiScreenSpec BuildBoot()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Boot, "启动层");
            s.Add(new UiNavNode(BootAction, UiNavKind.Button));
            s.Add(new UiNavNode(BootKeyboard, UiNavKind.Button).MarkOptional());
            s.Find(BootAction).Link(UiNavDirection.Right, BootKeyboard);
            s.Find(BootKeyboard).Link(UiNavDirection.Left, BootAction);
            return s.Default(BootAction);
        }

        /// <summary>暂停层：继续 / 设置 / 返回主界面（一行三个，左右相邻；默认焦点在「继续游戏」）。</summary>
        private static UiScreenSpec BuildPause()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Pause, "暂停层");
            s.Add(new UiNavNode(PauseResume, UiNavKind.Button));
            s.Add(new UiNavNode(PauseSettings, UiNavKind.Button));
            s.Add(new UiNavNode(PauseLeave, UiNavKind.Button));
            s.Find(PauseResume).Link(UiNavDirection.Right, PauseSettings);
            s.Find(PauseSettings)
                .Link(UiNavDirection.Left, PauseResume)
                .Link(UiNavDirection.Right, PauseLeave);
            s.Find(PauseLeave).Link(UiNavDirection.Left, PauseSettings);
            return s.Default(PauseResume);
        }

        /// <summary>
        /// 结算页焦点图（与 ResultScreen 的实际排布一致）：
        ///   顶部右侧 [跳过演出]
        ///   底部按钮组 [再来一局] [返回主界面]（同一行，左右相邻）
        ///   竖向：跳过 ⇅ 按钮行；横向：再来一局 ⇄ 返回主界面。
        /// 默认「再来一局」，演出未结束时自动落到「跳过演出」。
        /// 「返回主界面」与暂停层是同一个出口（UiRoot.LeaveToTitleRequested），这里只负责让遥控器走得到。
        /// </summary>
        private static UiScreenSpec BuildResult()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Result, "结算页");
            s.Add(new UiNavNode(ResultSkip, UiNavKind.Button));
            s.Add(new UiNavNode(ResultAgain, UiNavKind.Button));
            s.Add(new UiNavNode(ResultLeave, UiNavKind.Button));
            s.Find(ResultSkip).Link(UiNavDirection.Down, ResultAgain);
            s.Find(ResultAgain)
                .Link(UiNavDirection.Up, ResultSkip)
                .Link(UiNavDirection.Right, ResultLeave);
            s.Find(ResultLeave)
                .Link(UiNavDirection.Left, ResultAgain)
                .Link(UiNavDirection.Up, ResultSkip);
            return s.Default(ResultAgain).Alternate(ResultSkip);
        }

        /// <summary>
        /// 设置面板：一条竖链（关闭 → 15 条滑条 + 模式行 + 开关 → NPC 蛇头 → 角色 → 静音 → 控制手 → 日志行 → 导出按钮），
        /// 滑条左右调值，其余控件左右在「行内」移动（行首/行尾 = 边界）。
        /// 竖链的每组用一个 group（单元素 = 一行一个控件，多元素 = 一行多个控件）。
        /// </summary>
        private static UiScreenSpec BuildSettings()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Settings, "设置 / 调试");

            // 竖链按视觉顺序分组：每组是「同一行」的控件
            List<string[]> groups = new List<string[]>();
            groups.Add(new string[] { SettingsClose });
            for (int i = 0; i < SettingsSliderKeys.Length; i++)
            {
                groups.Add(new string[] { SettingsSliderKeys[i] });
                if (i == SettingsModeAfterSlider) groups.Add(new string[] { SettingsMode });
            }
            groups.Add(new string[] { SettingsHeadStyle });
            groups.Add(new string[] { SettingsSkinPrev, SettingsSkinNext });
            groups.Add(new string[] { SettingsMute });
            groups.Add(new string[] { SettingsHand0, SettingsHand1, SettingsHand2 });
            groups.Add(new string[] { SettingsLogToggle });
            groups.Add(new string[] { SettingsLogJson, SettingsLogCsv, SettingsLogClear });

            // 建节点
            for (int g = 0; g < groups.Count; g++)
            {
                string[] keys = groups[g];
                for (int i = 0; i < keys.Length; i++)
                {
                    s.Add(new UiNavNode(keys[i], KindOf(keys[i])));
                }
            }

            // 竖链：每组的 Up/Down 都指向相邻组的第一项（同一行内的三个按钮共享上下出口）
            for (int g = 0; g < groups.Count; g++)
            {
                string up = g > 0 ? groups[g - 1][0] : Stay;
                string down = g + 1 < groups.Count ? groups[g + 1][0] : Stay;
                for (int i = 0; i < groups[g].Length; i++)
                {
                    UiNavNode node = s.Find(groups[g][i]);
                    node.Link(UiNavDirection.Up, up);
                    node.Link(UiNavDirection.Down, down);
                }
                // 行内左右：相邻控件；行首/行尾 = 边界（滑条自身左右是 Stay，留给调值）
                for (int i = 0; i < groups[g].Length; i++)
                {
                    UiNavNode node = s.Find(groups[g][i]);
                    if (node.Kind == UiNavKind.Slider) continue;   // 左右留给调值
                    if (i > 0) node.Link(UiNavDirection.Left, groups[g][i - 1]);
                    if (i + 1 < groups[g].Length) node.Link(UiNavDirection.Right, groups[g][i + 1]);
                }
            }

            return s.Default(SettingsSliderKeys[0]);
        }

        /// <summary>设置里的「比赛模式」弹层：两项，上下排。</summary>
        private static UiScreenSpec BuildSettingsMode()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.SettingsMode, "比赛模式弹层");
            s.Add(new UiNavNode(SettingsModeTimed, UiNavKind.Button));
            s.Add(new UiNavNode(SettingsModeEndless, UiNavKind.Button));
            s.Find(SettingsModeTimed).Link(UiNavDirection.Down, SettingsModeEndless);
            s.Find(SettingsModeEndless).Link(UiNavDirection.Up, SettingsModeTimed);
            return s.Default(SettingsModeTimed);
        }

        /// <summary>局内：无焦点（体感操作，D-pad 不做事，只认「返回 = 暂停」「长按 OK = 设置」）。</summary>
        private static UiScreenSpec BuildGame()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Game, "局内");
            return s.MarkFocusless();
        }

        private static UiNavKind KindOf(string key)
        {
            if (key == SettingsClose) return UiNavKind.Button;
            if (key == SettingsMode) return UiNavKind.Button;
            if (key == SettingsHeadStyle) return UiNavKind.Toggle;
            if (key == SettingsMute) return UiNavKind.Toggle;
            if (key == SettingsLogToggle) return UiNavKind.Toggle;
            if (key == SettingsSkinPrev || key == SettingsSkinNext) return UiNavKind.Button;
            if (key == SettingsHand0 || key == SettingsHand1 || key == SettingsHand2) return UiNavKind.Button;
            if (key == SettingsLogJson || key == SettingsLogCsv || key == SettingsLogClear) return UiNavKind.Button;
            for (int i = 0; i < SettingsSliderKeys.Length; i++)
            {
                if (SettingsSliderKeys[i] == key) return UiNavKind.Slider;
            }
            return UiNavKind.Button;
        }
    }
}
