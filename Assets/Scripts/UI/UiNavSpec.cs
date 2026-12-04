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
        Game = 7,

        /// <summary>
        /// 主页（UI-v2 第 1 屏）：背景 + LOGO + 「按任意键开始游戏」，没有选项。
        /// 只有一个全屏热区节点 <see cref="UiNavSpec.HomeAnyKey"/>（四向都是显式边界）。
        /// </summary>
        Home = 8,

        /// <summary>
        /// 选择模式（主页之后的第一屏，原「菜单 / 人数选择」屏改造而来）：两张模式卡 + 卡上的人数选择器。
        ///   · Choose 态（默认）：焦点在两张模式卡上，←/→ 换卡，OK = 进该模式的 Count 态；
        ///   · Count 态：焦点在 <see cref="UiNavSpec.ModeCount"/>（卡上展开的人 数选择器），←/→ 切人数、OK = 确定进准备；
        ///     另一张卡不可交互（UiNav 会跳过它，←/→ 走不过去）；
        ///   · 返回：Count → Choose（默认态）；Choose → 主页。
        /// 「选择人数」原先的独立界面已取消，合并进本屏（见 UI/ModeScreen.cs）。
        /// </summary>
        Mode = 9,

        /// <summary>
        /// 选角（UI-v2 第 8 屏，准备完成之后弹出）：6 个角色格 + 「开始游戏」。
        /// **双人共用一个表格**：遥控器焦点 = 当前遥控玩家的光标（DPAD 移动、OK 确定），
        /// 两位玩家各自的体感光标由腕部点位驱动（见 UI/SelectScreen.cs）。
        /// 返回 = 回准备页（已选保留）。
        /// </summary>
        Select = 10,

        /// <summary>
        /// 角色段位榜（选模式页「角色段位」按钮进来，UI-v2 之后新增）：只读列表 + 底部「返回」。
        /// 该屏**只有一个可聚焦控件** <see cref="UiNavSpec.RoleTierBack"/>（默认焦点，四向显式边界）：
        /// 行本身不可聚焦（只读，不能在这里切角色），DPAD 走到「返回」就不再往下走。
        /// 返回键同样回选模式页（UiRoot.Back 先看它）。
        /// </summary>
        RoleTier = 11,

        /// <summary>
        /// 准备页（等举手）：两张玩家卡**顶部的圆形头像框**可聚焦（用户 2026-11-26 口径）。
        /// 焦点落在 `ready.p1` / `ready.p2` 上按 OK = 请求平台选角（进外部选角页）；
        /// ←/→ 在两张卡之间移动、↑/↓ 是显式边界；单人局第二张卡不显示（节点仍在图里，
        /// 只在双人时有实体控件 —— UiNav 对不可用的目标按边界处理，焦点留在 1P）。
        /// 与「局内（Game）」的区别：这里的 OK **不**开局、也不进暂停；返回键照旧回选模式页。
        /// </summary>
        Ready = 12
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

        // ---- 标题页（单一垂直列表：↑/↓ 顺序走一圈、OK 激活、←/→ 只给步进器改值） ----
        //
        // 2026-11 重做前的坑（用户反馈「有些选项难选或者选不到」）：
        //   · 原标题页是一张二维四向图（人数卡片 / 开始 / 角色 / AI 代玩 / 折叠头 / 右上角开发按钮散在五个区域），
        //     某些控件要绕很远才到（「练习模式」入口已彻底删除，2026-11-25）；
        //   · 二维图上「条件出现的控件」（2P 角色）没有办法既隐藏又不把链断开。
        // 现在的口径（唯一一份，界面照抄）：
        //   · 所有可选项排成**一条竖链**，顺序就是屏幕上从上到下的顺序（见 <see cref="TitleRows"/>）；
        //   · 首尾相扣：最后一行 ↓ 回到第一行、第一行 ↑ 绕到最后一行 —— 任何一项都能一路按 ↓ 走到；
        //   · 条件行（双人才有的「2P 角色」）不在时由 <see cref="ApplyTitlePlayerCount"/> 把链重新扣起来，
        //     隐藏项不占焦点、也不会把链断开；
        //   · 左右只给步进器（人数 / 1P 角色 / 2P 角色）改值，其余行的左右是显式边界（开发出口除外）；
        //   · 行序按用户给的结构逐条落地：人数 → 1P 角色 → 2P 角色 → AI 代玩 → 玩法说明 → 设置 → 开始游戏，
        //     主操作「开始游戏」压在最下面，同时仍是默认焦点（一进标题页就落在它上面）。

        /// <summary>「开始游戏 / 取消启动 / 重新尝试」。标题页最后一行（主操作压底），也是默认焦点。</summary>
        public const string TitleStart = "title.start";

        /// <summary>玩家人数步进器（←/→ 切换 1 人 / 2 人；OK = 在两者之间切一下）。</summary>
        public const string TitlePlayers = "title.players";

        /// <summary>1P 角色步进器（←/→ 换角色 / OK 下一个）。</summary>
        public const string TitleSkin = "title.skin";

        /// <summary>
        /// 2P 角色步进器（←/→ 换角色 / OK 下一个）。
        /// **只在双人时显示**：单人时控件被隐藏（SetActive(false)），焦点链由
        /// <see cref="ApplyTitlePlayerCount"/> 直接跨过它 —— 隐藏项不占焦点。
        /// </summary>
        public const string TitleSkin2 = "title.skin2";

        /// <summary>「AI 代玩」开关（OK 切换；存档键 <c>poseSnakeAiPlay</c>，默认关；单人 / 双人都生效）。</summary>
        public const string TitleAiPlay = "title.aiplay";

        /// <summary>
        /// 「设置 / 调试」入口（OK 给一行提示：设置面板要在开局后才能打开，见 <c>UiTexts.TitleSettingsHint</c>）。
        /// 标题页本身不显示设置面板（<c>UiRoot.ShowTitle</c> 会整体收起它），所以这一行只负责
        /// 「一定选得到 + 按了有明确回话」，不假装能打开面板。位置是列表倒数第二行，紧挨着「开始游戏」。
        /// </summary>
        public const string TitleSettings = "title.settings";

        /// <summary>
        /// 「玩法与操作说明」（OK 展开 / 收起）。展开区画在整条列表的下方（「开始游戏」之下）：
        /// 展开时只有面板向下长高，列表里没有任何一行会跳动，焦点框也不会被人推着走。
        /// </summary>
        public const string TitleRules = "title.rules";

        /// <summary>「先用方向键玩」（仅编辑器构建；列表外的开发出口：焦点在「开始游戏」时按 ←）。</summary>
        public const string TitleKeyboard = "title.keyboard";

        /// <summary>右上角「直接开玩」（仅编辑器构建；焦点在「开始游戏」时按 →）。</summary>
        public const string TitleQuickPlay = "title.quickplay";

        /// <summary>
        /// 标题页竖链的行顺序（从上到下）。<see cref="TitleSkin2"/> 只在双人时出现；
        /// 其余行两种构建都会出现。改顺序 = 改屏幕上从上到下的顺序，界面里的行也要按同一顺序摆。
        /// 与用户给的结构逐条一致：人数 → 1P 角色 → 2P 角色 → AI 代玩 → 玩法说明 → 设置 → 开始游戏；
        /// 主操作「开始游戏」压在最下面，同时是默认焦点。
        /// </summary>
        public static readonly string[] TitleRows =
        {
            TitlePlayers,
            TitleSkin,
            TitleSkin2,
            TitleAiPlay,
            TitleRules,
            TitleSettings,
            TitleStart
        };

        // ---- 主页（UI-v2 第 1 屏） ----
        //
        // 主页没有选项：整页就是一块"任意键开始"的热区。它仍然是一个**可聚焦节点**，
        // 而不是无焦点屏幕 —— 这样 Validate 的「默认焦点必须是可聚焦控件」/ BFS 可达性对新屏同样成立，
        // 也留出了下一阶段往主页加设置 / 退出入口的位置。
        // 焦点可视化由 UiNav.SuppressFocusVisual 关掉（整屏描边没有信息量）。

        /// <summary>主页的「任意键 / 点屏」热区（默认焦点，四向显式边界）。</summary>
        public const string HomeAnyKey = "home.anykey";

        // ---- 选择模式（主页之后的第一屏；原「菜单 / 人数选择」） ----
        //
        // 焦点图 = 两张模式卡 + 卡上的人数选择器：
        //   模 式 卡：←/→ 在两张卡之间移动（卡 1 左 / 卡 2 右是显式边界），OK = 进该模式的 Count 态；
        //   人 数 器：Stepper —— ←/→ 交给 UiNav.StepRequested 改人数（焦点不动），OK = 确定进准备；
        //            Count 态才可见，且只出现在**当前那张卡**上（另一张卡变灰不可选）。
        // 可达性：默认焦点（普通模式卡）→ 右 = 大魔王卡、↓ = 人数选择器，三个常驻节点全可达。
        // 为什么人数器要连在两张卡的 ↓ 上：Validate 的 BFS 从默认焦点出发，图里不能有孤岛；
        // Choose 态下这个控件是收起的，UiNav 按「目标不可用 = 边界」处理（焦点留在原卡，不会飞走）。

        /// <summary>模式卡「普通模式」（= 现在包内的规则；默认焦点）。</summary>
        public const string ModeCardNormal = "mode.card_normal";

        /// <summary>模式卡「大魔王模式」（= 原「竞技模式」改名）。</summary>
        public const string ModeCardDemon = "mode.card_demon";

        /// <summary>
        /// 卡上的人数选择器 `◀ 1 人 ▶`（Stepper：←/→ 切人数、OK 确定）。Count 态才可见。
        /// </summary>
        public const string ModeCount = "mode.count";

        /// <summary>
        /// 「角色段位」按钮（**正式包也建**，用户 2026-11-26 口径）：两张模式卡下方独立一行，
        /// 点 / OK = 进角色段位榜（<see cref="UiScreenId.RoleTier"/>）。位置 260×56 @ (830,734)（见 UI/ModeScreen.cs）。
        /// 焦点：两张卡 ↓ 都落到它，它 ↑ 回「普通模式」卡、↓ 到人数选择器（只为 BFS 闭合；Count 态收起时按下 = 停住）。
        /// </summary>
        public const string ModeRoleTier = "mode.roletier";
        public const string ModeShop = "mode.shop";

        // ---- 角色段位榜（选模式页「角色段位」进来；只读） ----
        //
        // 这一屏**只有一个可聚焦控件**：底部「返回」。列表行一律不可聚焦（用户口径：只读，不能在这里切角色），
        // 所以焦点图 = 单节点 + 四条显式边界；四个方向都不会把焦点甩到看不见的地方。
        // 可达性：默认焦点就是它自己 —— BFS 平凡可达；ValidateRequiredContent 另外断言它必须是 Button。

        /// <summary>角色段位榜底部「返回」（该屏唯一可聚焦控件 / 默认焦点）。</summary>
        public const string RoleTierBack = "roletier.back";

        // ---- 准备页头像框（等举手阶段；用户 2026-11-26） ----
        //
        // 每张玩家卡顶部一个 Ø96 圆形头像框 = 一个可聚焦按钮：
        //   · OK = <c>IdentityService.RequestSelectRole(seat, 另一座位已占的 userId)</c>（只发请求，等 RoleSelected 终态）；
        //   · ←/→ 在两张卡之间移动；↑/↓ 是显式边界（准备页竖向没有别的控件）。
        // 单人局只有 1P 那张卡显示：`ready.p2` 的控件处于 inactive，UiNav 的 IsUsable 会跳过它，
        // 按 → 等于撞边界（焦点留在 1P），不会出现"焦点跑到看不见的卡上"。
        // 为什么需要这一屏：准备阶段以前是"无焦点屏幕"（只剩返回键），头像框要能按 OK 就必须有焦点作用域。

        /// <summary>准备页 1P 头像框（默认焦点）。</summary>
        public const string ReadyP1 = "ready.p1";

        /// <summary>准备页 2P 头像框（只在双人局显示）。</summary>
        public const string ReadyP2 = "ready.p2";

        // ---- 选择模式页上的开发版「测试功能」按钮 ×7（仅开发版注册；正式包一个都不进图） ----
        //
        // 这些按钮原来住在已删除的 UI/MenuScreen.cs 上（2026-11-25 随「选择人数」并进本页时一起删了），
        // 本轮搬回本页；「练习:开/关」那只随练习模式一起彻底删除（2026-11-25），剩下 7 只：
        //   · 顺序 = 屏幕上的视觉顺序：上排 3 只（AI / 说明 / 设置）+ 下排 4 只（1P◀ 1P▶ 2P◀ 2P▶）；
        //   · 全部 MarkOptional()：正式包不建控件、也不该让 BFS 把「常驻节点没注册」当成错误；
        //   · 只有开发版（<see cref="DevTestButtons"/> = `#if UNITY_EDITOR || DEVELOPMENT_BUILD`）才被 Add 进图；
        //     正式包里这些 key 在图中**根本不存在**（不是"注册了但隐藏"）—— 遥控器走不到，也不占焦点。
        // 焦点图（仅开发版追加的边，产品三条边完全不变）：
        //   上排：←/→ 相邻（两端 Stay），↓ = 对应那张模式卡（左 → 普通，右 → 大魔王），↑ 是边界；
        //   下排：←/→ 相邻（两端 Stay），↑ = 人数选择器（它就画在两张卡下方、底排正上方），↓ 是边界；
        //   两张卡 ↑ = 上排对应的一只（普通 → AI、大魔王 → 设置）、人数选择器 ↓ = 下排第一只。
        // 这样从默认焦点（普通模式卡）出发，↑/↓/←/→ 能一次不漏地走遍 7 只，且不会把产品的「卡 ←/→ 换模式」打乱。

        /// <summary>开发版「测试功能」按钮的 7 个 key（顺序 = 屏幕上的视觉顺序，上排 3 + 下排 4）。</summary>
        public static readonly string[] ModeTestKeys =
        {
            "mode.dev.ai",             // AI:开/关
            "mode.dev.rules",          // 说明（玩法与操作说明浮层）
            "mode.dev.settings",       // 设置（只给"开局后才能打开"的回话，与旧页一致）
            "mode.dev.skin1.prev",     // 1P◀
            "mode.dev.skin1.next",     // 1P▶
            "mode.dev.skin2.prev",     // 2P◀
            "mode.dev.skin2.next"      // 2P▶
        };

        /// <summary>
        /// 开发版开关（唯一口径）：`#if UNITY_EDITOR || DEVELOPMENT_BUILD`。
        /// 与 <see cref="PoseSnake.UI.UiDevPolicy.TestButtons"/> 是**同一个条件**，这里用字段而不是去引用
        /// UiDevPolicy，是为了让本文件保持"零依赖、可单独编译跑 Validate"（离线闸直接 `csc UiNavSpec.cs`）。
        /// **必须是 static readonly 而不是 const**：const false 会让 `if (DevTestButtons) …` 后面整段代码
        /// 被判成 CS0162（无法访问的代码），编译闸要求 0 warning —— 与 GameLoop 的 DevPanes 同一个理由。
        /// </summary>
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public static readonly bool DevTestButtons = true;
#else
        public static readonly bool DevTestButtons = false;
#endif

        // ---- 选角（UI-v2 第 8 屏，准备完成之后） ----
        //
        // 焦点图 = 4 + 3 个角色格 + 右下角「开始游戏」：
        //   · 格子之间 ↑/↓/←/→ 走邻格，右下留空；第 4 格 ↓ 转到第 7 格；
        //   · 第 2 行 ↓ = 「开始游戏」，从「开始游戏」↑ 回到 7 号格；
        //   · 7 个格子是 Focusable（不是 Button 语义）：UiNav 只描边、不缩放，焦点可视化再由
        //     SelectScreen 关掉 —— 屏幕上只该看到 1P/2P 那两个 216×216 的手腕光标。
        //   · OK = 确定（格子上的 Button 组件负责提交）；「开始游戏」在两人都确定前不可交互
        //     （UiNav.IsUsable 会跳过它，DPAD 走不过去 —— 与「按钮禁用」是同一个状态）。

        /// <summary>选角屏 6 个角色格的 key（下标 = 格子编号 0..5，行优先，左上 = 0）。</summary>
        public static readonly string[] SelectCellKeys = BuildSelectCellKeys();

        /// <summary>「开始游戏」（两位玩家都确定后才可交互）。</summary>
        public const string SelectStart = "select.start";

        /// <summary>选角屏的默认焦点（左上第一格）。</summary>
        public const string SelectCell0 = "select.cell0";

        private static string[] BuildSelectCellKeys()
        {
            string[] keys = new string[PoseSnake.Input.PoseHandMath.CellCount];
            for (int i = 0; i < keys.Length; i++) keys[i] = "select.cell" + i;
            return keys;
        }

        // ---- 启动层 ----
        /// <summary>「取消启动 / 重新尝试」。启动层默认焦点。</summary>
        public const string BootAction = "boot.action";

        /// <summary>启动层的「先用方向键玩」（仅编辑器有）。</summary>
        public const string BootKeyboard = "boot.keyboard";

        // ---- 暂停层 ----
        //
        // 第三阶段把暂停按钮改成**竖排 3 颗**（UI/UI_LAYOUT_V2 §暂停）：视觉顺序从上到下 =
        //   继续游戏(`pause.resume`) → 回到主页(`pause.leave`) → 设置(`pause.settings`)。
        // 所以导航也必须是**竖链**，不能再沿用第一阶段的「一行三颗左右相邻」：
        //   · ↓ 往下走、↑ 往上走，首尾环绕（Resume ↓ Leave ↓ Settings ↓ Resume；反向同理）；
        //   · 左右是显式边界（竖列没有横向邻居，←/→ 不该把焦点甩到看不见的地方）。
        // 「方向键语义 = 视觉顺序」这条与标题页竖链是同一个口径，测试见 ValidatePauseList。

        /// <summary>「继续游戏」。暂停层默认焦点，也是竖链第一颗（最上面）。</summary>
        public const string PauseResume = "pause.resume";

        /// <summary>「设置」。竖链第三颗（最下面）。</summary>
        public const string PauseSettings = "pause.settings";

        /// <summary>
        /// 「回到主页」。竖链第二颗（中间；新 id，不复用上面两个）。
        /// 文案是 <c>PauseLayer.LeaveHomeLabel</c>（"回到主页"）：文案表里没有这个键 ——
        /// <c>UiTexts.PauseLeave</c> 是"返回主界面"（标题页 / 结算页共用），两者含义不同，不合并。
        /// </summary>
        public const string PauseLeave = "pause.leave";

        /// <summary>
        /// 暂停层竖链的行顺序（从上到下的视觉顺序）。<see cref="BuildPause"/> 按它连边，
        /// <see cref="ValidatePauseList"/> 按它断言「↓ = 下一行、↑ = 上一行、首尾环绕」。
        /// 改顺序 = 改屏幕上从上到下的顺序，<c>PauseLayer.Build</c> 的 y 偏移也要同步。
        /// </summary>
        public static readonly string[] PauseRows =
        {
            PauseResume,
            PauseLeave,
            PauseSettings
        };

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

        /// <summary>
        /// 「大魔王积分」弹出层里的**唯一**按钮（确定 / 关闭）。**可选节点**：
        /// 面板只在「大魔王计分局的结算演出播完」那一刻自动弹出（见 ResultScreen.SetSettled），
        /// 其它时候这个控件是隐藏的、UiNav 的 IsUsable 会跳过它。
        /// 四条边都是显式边界 —— 面板打开期间焦点被锁在这一个控件里（D-pad 走不出去），
        /// 关闭时 ResultScreen 把 UGUI 选中项交回「再来一局」。
        /// 可达性：图上给「再来一局」补了一条 ↓ → 它（面板关着时按 ↓ 是空操作，因为控件隐藏），
        /// <c>ValidateResultDemonOk</c> 就是按这条边做的 BFS 断言。
        /// </summary>
        public const string ResultDemonOk = "result.demon.ok";

        // ---- 设置面板（对局中） ----
        /// <summary>「收起」。</summary>
        public const string SettingsClose = "settings.close";

        /// <summary>「比赛模式」下拉按钮（打开模式弹层）。</summary>
        public const string SettingsMode = "settings.mode";


        /// <summary>1P 角色皮肤「◀ 上一个」。</summary>
        public const string SettingsSkinPrev = "settings.skin.prev";

        /// <summary>1P 角色皮肤「下一个 ▶」。</summary>
        public const string SettingsSkinNext = "settings.skin.next";

        /// <summary>
        /// 2P 角色皮肤「◀ 上一个」/「下一个 ▶」。
        /// 插在 1P 角色行之后（视觉上紧挨着的那一行），**新增 id，不改动上面任何已有 id**；
        /// 1P、2P 分别循环同一份六角色目录。
        /// </summary>
        public const string SettingsSkin2Prev = "settings.skin2.prev";

        /// <summary>2P 角色皮肤「下一个 ▶」。</summary>
        public const string SettingsSkin2Next = "settings.skin2.next";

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

        /// <summary>「背景音乐」开关（默认开；存档键 <c>PlayerPrefs.poseSnakeBgm</c>，见 <c>Sfx.BgmPrefKey</c>）。</summary>
        public const string SettingsBgm = "settings.bgm";

        /// <summary>
        /// 「玩家剪影」开关（默认开；存档键 <c>PlayerPrefs.poseSnakeSilhouette</c>，见 <c>Silhouette.PrefKey</c>）。
        /// 插在「背景音乐」之后 —— 新增 id，不改动上面任何已有 id。
        /// </summary>
        public const string SettingsSilhouette = "settings.silhouette";

        /// <summary>
        /// 「镜头模式」切换按钮（跟随 / 死区）：按一次在两种模式之间切，读数是当前模式。
        /// 存档键 <c>PlayerPrefs.poseSnakeCameraMode</c>（见 <c>CameraModeRules.PrefKey</c>）。
        /// 新增 id，不改动上面任何已有 id。
        /// </summary>
        public const string SettingsCameraMode = "settings.cameramode";

        /// <summary>
        /// 「撞墙即死」开关（默认开 = 玩家撞墙死；关掉后玩家撞墙只是贴住墙内沿，AI 照旧死）。
        /// 存档键 <c>PlayerPrefs.poseSnakeWallLethal</c>（见 <c>CollisionRules.WallLethalPrefKey</c>）。
        /// 新增 id，插在「镜头模式」之后；不改动上面任何已有 id。
        /// </summary>
        public const string SettingsWallLethal = "settings.walllethal";

        /// <summary>「显示排行榜」开关（默认关），位于设置的「画面」段。</summary>
        public const string SettingsLeaderboard = "settings.leaderboard";

        /// <summary>
        /// 「性能读数」调试开关（**开发版才建**：<see cref="UiDevPolicy.TestButtons"/>，与 <see cref="DevTestButtons"/> 同一口径）。
        /// 位置 = 设置面板「体感识别诊断」调试区末尾（导出 / 清空日志之后，见 <c>SettingsPanel.AddPerfRow</c>）。
        /// 种类是 Button（不是 Toggle）：控件本身就是一颗 Button，OK = 点一下（Button.onClick → TogglePerf），
        /// 由它写存档 <c>poseSnakeShowPerf</c> + 立即作用到局内 HUD（<c>HudView.SetPerfEnabled</c>）。
        /// 正式包不执行 BuildSettings 里的追加段：key 根本不在图里 —— 遥控器走不到，也不占焦点。
        /// </summary>
        public const string SettingsPerf = "settings.perf";

        /// <summary>
        /// 「显示碰撞盒」调试开关（**常驻节点，正式版也建**：用户 2026-11-26 要求「设置里能控制碰撞盒显示」）。
        /// 位置 = 「体感识别诊断」调试区，紧挨「性能读数」那个开关（导出 / 清空日志之后、性能读数之前，
        /// 见 <c>SettingsPanel.AddHitboxRow</c>）。种类是 Toggle（OK = 切换），存档键
        /// <c>poseSnakeShowHitbox</c>（缺省 0 = 关，见 <c>Presentation.Renderer.HitboxDebug</c>）。
        /// 焦点链：↑ = 导出 JSON（调试区上一组），↓ = 性能读数（开发版）/ 关闭（正式版）。
        /// </summary>
        public const string SettingsHitbox = "settings.hitbox";

        // ---- 设置 → 模式弹层（只剩「2 分钟限时排位」；练习 / 无尽项已删除） ----
        /// <summary>
        /// 「2 分钟限时排位」（模式弹层的唯一一项 / 默认焦点）。
        /// 玩家看到的「大魔王模式」入口在主页之后的选择模式页，见 <see cref="ModeCardDemon"/>。
        /// </summary>
        public const string SettingsModeTimed = "settings.popup.timed";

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
            UiScreenId.Home,
            UiScreenId.Mode,
            UiScreenId.RoleTier,
            UiScreenId.Select,
            UiScreenId.Title,
            UiScreenId.Boot,
            UiScreenId.Ready,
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
            // 先按「所有行都在」的完整图校验：2P 角色是常驻节点，不该因为运行期停在单人配置就被判成孤岛。
            ApplyTitlePlayerCount(2);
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
            // 「性能读数」调试节点：开发版必须在图里且 BFS 可达；正式版必须不在图里（两态各一条硬要求）。
            ValidatePerfNode(errors);
            // 「显示碰撞盒」：常驻节点（两态都在），Toggle，↑ = 导出 JSON、↓ = 性能读数（开发版）/ 关闭（正式版）。
            ValidateHitboxNode(errors);
            // 大魔王积分面板的唯一按钮：可选节点 + 四条边都是边界 + 从结算页默认焦点 BFS 走得到。
            ValidateResultDemonOk(errors);
            // 标题页竖链按两套配置（单人 / 双人）各验一遍：闭合、可达、隐藏项不占焦点。
            ValidateTitleList(errors);
            // 暂停层竖链：视觉顺序「继续游戏 → 回到主页 → 设置」，↑/↓ 首尾环绕、左右是边界。
            ValidatePauseList(errors);
            return errors;
        }

        /// <summary>
        /// 标题页竖链的两套配置（单人 / 双人）都要成立（对应「隐藏项不占焦点」这条要求）：
        ///   ① 可见行首尾相扣：第 i 行的 ↓ = 下一行、↑ = 上一行（首行 ↑ = 末行、末行 ↓ = 首行）；
        ///   ② 只按 ↑/↓（UiNav.Step 的语义：边指向没注册的控件 = 不动）从默认焦点出发能走遍所有可见行；
        ///   ③ 单人配置下「2P 角色」必须走不到 —— 它不占焦点。
        /// 结束时恢复到「所有行都在」的图；运行期由 TitleScreen.SetPlayerCount 按真实人数再重连一次。
        /// </summary>
        private static void ValidateTitleList(List<string> errors)
        {
            for (int players = 1; players <= 2; players++)
            {
                ApplyTitlePlayerCount(players);
                UiScreenSpec s = Get(UiScreenId.Title);
                if (s == null) return;
                List<string> rows = TitleVisibleRows(players);

                for (int i = 0; i < rows.Count; i++)
                {
                    UiNavNode node = s.Find(rows[i]);
                    if (node == null)
                    {
                        errors.Add("标题页（" + players + " 人）：缺少行 " + rows[i]);
                        continue;
                    }
                    string next = rows[(i + 1) % rows.Count];
                    string prev = rows[(i - 1 + rows.Count) % rows.Count];
                    if (node.Down != next)
                        errors.Add("标题页（" + players + " 人）：" + rows[i] + " 的 ↓ 必须指向 " + next + "，实际是 " + Show(node.Down));
                    if (node.Up != prev)
                        errors.Add("标题页（" + players + " 人）：" + rows[i] + " 的 ↑ 必须指向 " + prev + "，实际是 " + Show(node.Up));
                }

                HashSet<string> visible = new HashSet<string>();
                for (int i = 0; i < rows.Count; i++) visible.Add(rows[i]);

                HashSet<string> reached = new HashSet<string>();
                Queue<string> queue = new Queue<string>();
                if (visible.Contains(s.DefaultKey))
                {
                    reached.Add(s.DefaultKey);
                    queue.Enqueue(s.DefaultKey);
                }
                while (queue.Count > 0)
                {
                    UiNavNode node = s.Find(queue.Dequeue());
                    if (node == null) continue;
                    string[] dests = { node.Up, node.Down };
                    for (int d = 0; d < dests.Length; d++)
                    {
                        string dest = dests[d];
                        if (string.IsNullOrEmpty(dest) || !visible.Contains(dest)) continue;
                        if (reached.Add(dest)) queue.Enqueue(dest);
                    }
                }

                for (int i = 0; i < rows.Count; i++)
                {
                    if (!reached.Contains(rows[i]))
                        errors.Add("标题页（" + players + " 人）：" + rows[i] + " 从默认焦点只按 ↑/↓ 走不到（竖链不闭合）");
                }
                if (players == 1 && reached.Contains(TitleSkin2))
                    errors.Add("标题页（单人）：隐藏的「2P 角色」不该占焦点，却能从 ↑/↓ 走到");
            }
            ApplyTitlePlayerCount(2);
        }

        private static string Show(string key)
        {
            return string.IsNullOrEmpty(key) ? "边界" : key;
        }

        /// <summary>
        /// 暂停层竖链断言（与标题页竖链同一个口径，规模是 3 颗）：
        ///   ① 视觉顺序 = <see cref="PauseRows"/>：第 i 颗的 ↓ = 下一颗、↑ = 上一颗，首尾环绕；
        ///   ② 左右必须是显式边界（竖列没有横向邻居，←/→ 不该把焦点甩走）；
        ///   ③ 只按 ↑/↓ 从默认焦点出发，三颗全可达（导航图闭合，没有孤岛）。
        /// 改布局 / 改文案时这一条会立刻把「方向键与视觉不一致」顶出来。
        /// </summary>
        private static void ValidatePauseList(List<string> errors)
        {
            UiScreenSpec s = Get(UiScreenId.Pause);
            if (s == null) return;
            if (s.DefaultKey != PauseResume) errors.Add("暂停层：默认焦点必须是「继续游戏」");

            for (int i = 0; i < PauseRows.Length; i++)
            {
                UiNavNode node = s.Find(PauseRows[i]);
                if (node == null)
                {
                    errors.Add("暂停层：缺少竖排行 " + PauseRows[i]);
                    continue;
                }
                string next = PauseRows[(i + 1) % PauseRows.Length];
                string prev = PauseRows[(i - 1 + PauseRows.Length) % PauseRows.Length];
                if (node.Down != next)
                    errors.Add("暂停层：" + PauseRows[i] + " 的 ↓ 必须指向 " + next + "，实际是 " + Show(node.Down));
                if (node.Up != prev)
                    errors.Add("暂停层：" + PauseRows[i] + " 的 ↑ 必须指向 " + prev + "，实际是 " + Show(node.Up));
                if (node.Left != Stay || node.Right != Stay)
                    errors.Add("暂停层：" + PauseRows[i] + " 是竖排按钮，左右必须是显式边界（Stay）");
            }

            // 只按 ↑/↓ 走（= UiNav.Step 对竖排按钮的语义），三颗必须全可达。
            HashSet<string> reached = new HashSet<string>();
            Queue<string> queue = new Queue<string>();
            if (s.HasKey(s.DefaultKey))
            {
                reached.Add(s.DefaultKey);
                queue.Enqueue(s.DefaultKey);
            }
            while (queue.Count > 0)
            {
                UiNavNode node = s.Find(queue.Dequeue());
                if (node == null) continue;
                string[] dests = { node.Up, node.Down };
                for (int d = 0; d < dests.Length; d++)
                {
                    string dest = dests[d];
                    if (string.IsNullOrEmpty(dest) || !s.HasKey(dest)) continue;
                    if (reached.Add(dest)) queue.Enqueue(dest);
                }
            }
            for (int i = 0; i < PauseRows.Length; i++)
            {
                if (!reached.Contains(PauseRows[i]))
                    errors.Add("暂停层：" + PauseRows[i] + " 从默认焦点只按 ↑/↓ 走不到（竖链不闭合）");
            }
        }

        /// <summary>
        /// 「性能读数」调试节点（settings.perf）的两态断言：
        ///   · 开发版（<see cref="DevTestButtons"/>）：key 必须在设置屏图里、是 Button（OK = 点一下）、是可选节点，
        ///     且从默认焦点 BFS 走得到（D-pad 真的能走到，不是"画在图里却断链"）；
        ///   · 正式版：key 根本不在图里 —— 遥控器走不到、也不占焦点（不是"注册了但隐藏"）。
        /// 竖链口径与 BuildSettings 的组链一致：↑ = 上一组第一项（导出 JSON），↓ = 最后一组「关闭」
        /// （关闭按钮按矢量稿搬到面板底部之后，它是竖链末尾那一行，不再有"↓ 是边界"这回事）。
        /// </summary>
        private static void ValidatePerfNode(List<string> errors)
        {
            UiScreenSpec s = Get(UiScreenId.Settings);
            if (s == null) return;
            UiNavNode perf = s.Find(SettingsPerf);
            if (!DevTestButtons)
            {
                if (perf != null) errors.Add("设置面板（正式版）：调试节点 " + SettingsPerf + " 不该出现在导航图里");
                return;
            }
            if (perf == null)
            {
                errors.Add("设置面板（开发版）：缺少调试节点 " + SettingsPerf);
                return;
            }
            if (perf.Kind != UiNavKind.Button)
                errors.Add("设置面板（开发版）：" + SettingsPerf + " 必须是 Button（OK = 点一下），实际是 " + perf.Kind);
            if (!perf.Optional)
                errors.Add("设置面板（开发版）：" + SettingsPerf + " 必须是可选节点（正式包不注册它）");
            if (perf.Up != SettingsHitbox)
                errors.Add("设置面板（开发版）：" + SettingsPerf + " 的 ↑ 必须接回上一行「显示碰撞盒」（" + SettingsHitbox + "），实际是 " + Show(perf.Up));
            if (perf.Down != SettingsClose)
                errors.Add("设置面板（开发版）：" + SettingsPerf + " 的 ↓ 必须接到竖链末尾的「关闭」，实际是 " + Show(perf.Down));
            if (perf.Left != Stay || perf.Right != Stay)
                errors.Add("设置面板（开发版）：" + SettingsPerf + " 独占一行，左右必须是显式边界（Stay）");
            if (!IsReachable(s, SettingsPerf))
                errors.Add("设置面板（开发版）：" + SettingsPerf + " 从默认焦点走不到（BFS 不可达）");
        }

        /// <summary>
        /// 「显示碰撞盒」调试节点（settings.hitbox）的断言（**两种构建都成立**，与性能读数不同 —— 它常驻）：
        ///   · 节点必须在设置屏图里、是 Toggle（OK = 切换）、**不是**可选节点（正式包也要建这一行）；
        ///   · ↑ = 调试区上一组（导出 JSON），↓ = 性能读数（开发版）/ 竖链末尾的「关闭」（正式版）；
        ///   · 从默认焦点 BFS 走得到（遥控器能真的拨到它，不是画在图里却断链）。
        /// 任何一条不成立都说明「设置里能看到碰撞盒开关，但遥控器走不到 / 类型不对」，这里拦成 error。
        /// </summary>
        private static void ValidateHitboxNode(List<string> errors)
        {
            UiScreenSpec s = Get(UiScreenId.Settings);
            if (s == null) return;
            UiNavNode hitbox = s.Find(SettingsHitbox);
            if (hitbox == null)
            {
                errors.Add("设置面板：缺少「显示碰撞盒」节点 " + SettingsHitbox);
                return;
            }
            if (hitbox.Kind != UiNavKind.Toggle)
                errors.Add("设置面板：" + SettingsHitbox + " 必须是 Toggle（OK = 切换开关），实际是 " + hitbox.Kind);
            if (hitbox.Optional)
                errors.Add("设置面板：" + SettingsHitbox + " 是常驻控件（正式包也建），不该标成可选节点");
            if (hitbox.Up != SettingsLogJson)
                errors.Add("设置面板：" + SettingsHitbox + " 的 ↑ 必须是调试区上一组（" + SettingsLogJson + "），实际是 " + Show(hitbox.Up));
            string expectedDown = DevTestButtons ? SettingsPerf : SettingsClose;
            if (hitbox.Down != expectedDown)
                errors.Add("设置面板：" + SettingsHitbox + " 的 ↓ 必须是 " + expectedDown + "，实际是 " + Show(hitbox.Down));
            if (hitbox.Left != Stay || hitbox.Right != Stay)
                errors.Add("设置面板：" + SettingsHitbox + " 独占一行，左右必须是显式边界（Stay）");
            if (!IsReachable(s, SettingsHitbox))
                errors.Add("设置面板：" + SettingsHitbox + " 从默认焦点走不到（BFS 不可达）");
        }

        /// <summary>
        /// 结算页「大魔王积分」面板的唯一按钮（<see cref="ResultDemonOk"/>）的四条硬要求：
        ///   ① 节点在图里、是 Button（OK = 点一下 = 关闭面板回结算页）；
        ///   ② 是**可选节点**：面板没弹出时它隐藏，正式路径也不该被 Commit 判成「常驻控件没注册」；
        ///   ③ 四条边都是显式边界（Stay）—— 面板打开期间焦点必须锁在这一个控件里，D-pad 走不出去；
        ///   ④ 从结算页默认焦点（再来一局）出发 BFS 走得到（「再来一局」的 ↓ 就是那条入口边）。
        /// 任何一条不成立都说明「面板打开后遥控器会卡住 / 关不掉」，这里全部拦成 error。
        /// </summary>
        private static void ValidateResultDemonOk(List<string> errors)
        {
            UiScreenSpec s = Get(UiScreenId.Result);
            if (s == null) return;
            UiNavNode ok = s.Find(ResultDemonOk);
            if (ok == null)
            {
                errors.Add("结算页：缺少大魔王积分面板的按钮节点 " + ResultDemonOk);
                return;
            }
            if (ok.Kind != UiNavKind.Button)
                errors.Add("结算页：" + ResultDemonOk + " 必须是 Button（OK = 关闭面板），实际是 " + ok.Kind);
            if (!ok.Optional)
                errors.Add("结算页：" + ResultDemonOk + " 必须是可选节点（面板弹出时才可见可聚焦）");
            if (ok.Up != Stay || ok.Down != Stay || ok.Left != Stay || ok.Right != Stay)
                errors.Add("结算页：" + ResultDemonOk + " 的四条边必须是显式边界（面板打开期间焦点锁在面板内）");
            if (!IsReachable(s, ResultDemonOk))
                errors.Add("结算页：" + ResultDemonOk + " 从默认焦点走不到（BFS 不可达）");
        }

        /// <summary>从屏幕默认焦点出发沿四向边 BFS，判断某个 key 是否可达（只用于断言）。</summary>
        private static bool IsReachable(UiScreenSpec spec, string key)
        {
            if (spec == null || string.IsNullOrEmpty(key) || !spec.HasKey(key)) return false;
            if (!spec.HasKey(spec.DefaultKey)) return false;
            HashSet<string> reached = new HashSet<string>();
            Queue<string> queue = new Queue<string>();
            reached.Add(spec.DefaultKey);
            queue.Enqueue(spec.DefaultKey);
            while (queue.Count > 0)
            {
                UiNavNode node = spec.Find(queue.Dequeue());
                if (node == null) continue;
                for (int d = 0; d < 4; d++)
                {
                    string dest = node.Edge((UiNavDirection)d);
                    if (string.IsNullOrEmpty(dest) || !spec.HasKey(dest)) continue;
                    if (reached.Add(dest)) queue.Enqueue(dest);
                }
            }
            return reached.Contains(key);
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
            // 主页 / 选择模式：主页热区是常驻；模式屏两张卡 + 人数选择器都是常驻（人数器 Count 态才显示，
            // 但节点本身是常驻：Validate 的 BFS 要求它可达，Commit 也要求它被注册过）。
            RequireKeys(errors, UiScreenId.Home, new string[] { HomeAnyKey });
            RequireKeys(errors, UiScreenId.Mode, new string[] { ModeCardNormal, ModeCardDemon, ModeCount, ModeRoleTier, ModeShop });
            RequireKind(errors, UiScreenId.Home, HomeAnyKey, UiNavKind.Button);
            RequireKind(errors, UiScreenId.Mode, ModeCardNormal, UiNavKind.Focusable);
            RequireKind(errors, UiScreenId.Mode, ModeCardDemon, UiNavKind.Focusable);
            // 人数选择器必须是 Stepper：←/→ 交给 UiNav.StepRequested 改人数（换成 Button/Focusable 的话，
            // ←/→ 会变成"移动焦点"，Count 态就切不了人数了）。
            RequireKind(errors, UiScreenId.Mode, ModeCount, UiNavKind.Stepper);
            // 「角色段位」是**常驻按钮**（正式包也建）：Button 语义（OK = 点一下进榜）。
            RequireKind(errors, UiScreenId.Mode, ModeRoleTier, UiNavKind.Button);
            RequireKind(errors, UiScreenId.Mode, ModeShop, UiNavKind.Button);
            // 语义断言：主页的默认焦点就是那块「任意键」热区；模式屏的默认焦点是「普通模式」卡（默认态 = 普通模式）。
            UiScreenSpec home = Get(UiScreenId.Home);
            if (home != null && home.DefaultKey != HomeAnyKey) errors.Add("主页默认焦点必须是「任意键」热区");
            UiScreenSpec mode = Get(UiScreenId.Mode);
            if (mode != null)
            {
                if (mode.DefaultKey != ModeCardNormal) errors.Add("选择模式默认焦点必须是「普通模式」卡");
                // 常驻（非 Optional）控件必须正是「两张卡 + 人数选择器 + 角色段位按钮」这四只：
                // 开发版追加的 7 只测试按钮全部是 Optional，所以这条断言在**两态**下都成立
                // （正式版 = 4，开发版 = 4 + 7）。
                int requiredCount = 0;
                for (int n = 0; n < mode.Nodes.Count; n++)
                {
                    if (!mode.Nodes[n].Optional) requiredCount++;
                }
                if (requiredCount != 5)
                    errors.Add("选择模式常驻控件数必须是两张卡 + 人数选择器 + 角色段位 + 商店 = 5，实际 " + requiredCount);
                UiNavNode normal = mode.Find(ModeCardNormal);
                UiNavNode demon = mode.Find(ModeCardDemon);
                if (normal != null && normal.Right != ModeCardDemon)
                    errors.Add("选择模式：普通模式卡的 → 必须指向大魔王卡");
                if (demon != null && demon.Left != ModeCardNormal)
                    errors.Add("选择模式：大魔王卡的 ← 必须指向普通模式卡");
                // 两张卡的下方一行 = 「角色段位」（方向键语义 = 视觉顺序：卡下面就是这颗按钮）。
                if (normal != null && normal.Down != ModeRoleTier)
                    errors.Add("选择模式：普通模式卡的 ↓ 必须指向「角色段位」按钮");
                if (demon != null && demon.Down != ModeShop)
                    errors.Add("选择模式：大魔王卡的 ↓ 必须指向「商店」按钮");
                ValidateModeTestButtons(mode, errors);
            }

            // 角色段位榜：唯一控件 = 底部「返回」，必须是 Button、是默认焦点、且从默认焦点可达。
            RequireKeys(errors, UiScreenId.RoleTier, new string[] { RoleTierBack });
            RequireKind(errors, UiScreenId.RoleTier, RoleTierBack, UiNavKind.Button);
            UiScreenSpec roletier = Get(UiScreenId.RoleTier);
            if (roletier != null)
            {
                if (roletier.DefaultKey != RoleTierBack) errors.Add("角色段位榜默认焦点必须是「返回」");
                if (!IsReachable(roletier, RoleTierBack)) errors.Add("角色段位榜：返回按钮从默认焦点走不到（BFS 不可达）");
                if (roletier.Nodes.Count != 1)
                    errors.Add("角色段位榜只允许一个可聚焦控件（返回），实际 " + roletier.Nodes.Count
                        + "：列表行必须只读、不可聚焦");
            }

            // 准备页：两张玩家卡的头像框都必须在图里（Button），默认焦点 = 1P。
            RequireKeys(errors, UiScreenId.Ready, new string[] { ReadyP1, ReadyP2 });
            RequireKind(errors, UiScreenId.Ready, ReadyP1, UiNavKind.Button);
            RequireKind(errors, UiScreenId.Ready, ReadyP2, UiNavKind.Button);
            UiScreenSpec ready = Get(UiScreenId.Ready);
            if (ready != null)
            {
                if (ready.DefaultKey != ReadyP1) errors.Add("准备页默认焦点必须是 1P 头像框");
                if (!IsReachable(ready, ReadyP2)) errors.Add("准备页：2P 头像框从默认焦点走不到（BFS 不可达）");
            }

            // 选角屏（第 8 屏）：6 个角色格 + 开始按钮都必须在；格子是 Focusable（焦点只描边不缩放），
            // 开始按钮是 Button（OK = 开局）。默认焦点 = 0 号格（DPAD 从左上第一格开始移动光标）。
            RequireKeys(errors, UiScreenId.Select, SelectCellKeys);
            RequireKeys(errors, UiScreenId.Select, new string[] { SelectStart });
            for (int i = 0; i < SelectCellKeys.Length; i++)
            {
                RequireKind(errors, UiScreenId.Select, SelectCellKeys[i], UiNavKind.Focusable);
            }
            RequireKind(errors, UiScreenId.Select, SelectStart, UiNavKind.Button);
            UiScreenSpec select = Get(UiScreenId.Select);
            if (select != null)
            {
                if (select.DefaultKey != SelectCell0) errors.Add("选角屏默认焦点必须是 0 号角色格");
                if (select.Nodes.Count != SelectCellKeys.Length + 1)
                    errors.Add("选角屏控件数必须是 6 格 + 开始按钮 = 7，实际 " + select.Nodes.Count);
                UiNavNode startNode = select.Find(SelectStart);
                if (startNode != null && startNode.Up != SelectCellKeys[SelectCellKeys.Length - 1])
                    errors.Add("选角屏「开始游戏」的 ↑ 必须回到 5 号角色格");
            }

            RequireKeys(errors, UiScreenId.Title, new string[]
            {
                TitleStart, TitlePlayers, TitleSkin, TitleSkin2, TitleAiPlay, TitleSettings,
                TitleRules, TitleKeyboard, TitleQuickPlay
            });
            RequireKeys(errors, UiScreenId.Boot, new string[] { BootAction, BootKeyboard });
            RequireKeys(errors, UiScreenId.Pause, new string[] { PauseResume, PauseSettings, PauseLeave });
            RequireKeys(errors, UiScreenId.Result, new string[] { ResultAgain, ResultSkip, ResultLeave });
            RequireKeys(errors, UiScreenId.SettingsMode, new string[] { SettingsModeTimed });
            RequireKeys(errors, UiScreenId.Settings, new string[]
            {
                SettingsClose, SettingsMode, SettingsSkinPrev, SettingsSkinNext,
                SettingsSkin2Prev, SettingsSkin2Next, SettingsMute, SettingsBgm,
                SettingsCameraMode, SettingsWallLethal, SettingsLeaderboard,
                SettingsHand0, SettingsHand1, SettingsHand2,
                SettingsLogToggle, SettingsLogJson, SettingsLogCsv, SettingsLogClear,
                SettingsHitbox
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
            if (TitleRows.Length == 0 || TitleRows[TitleRows.Length - 1] != TitleStart)
                errors.Add("标题页竖链的最后一行必须是「开始游戏」（主操作压底）");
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
            // 标题页竖链的每一行：步进器（人数 / 1P 角色 / 2P 角色）左右留给改值，其余行是按钮（OK 有动作）。
            // 「AI 代玩」从 UGUI Toggle 改成列表里的一只按钮（OK = 切换）：
            //   · 竖链里所有行长得一样、焦点框也一样，Toggle 的 1.16 倍聚焦放大在整行上会压到邻行；
            //   · 行为不变 —— OK 仍然只是「切换开 / 关」，onClick → ToggleAiPlay → AiPlayToggled 交给 Boot。
            RequireKind(errors, UiScreenId.Title, TitleStart, UiNavKind.Button);
            RequireKind(errors, UiScreenId.Title, TitlePlayers, UiNavKind.Stepper);
            RequireKind(errors, UiScreenId.Title, TitleSkin, UiNavKind.Stepper);
            RequireKind(errors, UiScreenId.Title, TitleSkin2, UiNavKind.Stepper);
            RequireKind(errors, UiScreenId.Title, TitleAiPlay, UiNavKind.Button);
            RequireKind(errors, UiScreenId.Title, TitleSettings, UiNavKind.Button);
            RequireKind(errors, UiScreenId.Title, TitleRules, UiNavKind.Button);
            RequireKind(errors, UiScreenId.Settings, SettingsMute, UiNavKind.Toggle);
            RequireKind(errors, UiScreenId.Settings, SettingsBgm, UiNavKind.Toggle);
            RequireKind(errors, UiScreenId.Settings, SettingsCameraMode, UiNavKind.Button);
            RequireKind(errors, UiScreenId.Settings, SettingsWallLethal, UiNavKind.Toggle);
            RequireKind(errors, UiScreenId.Settings, SettingsLeaderboard, UiNavKind.Toggle);
            // 玩家剪影已封存：运行期不注册（Optional），id 由下面的可选节点保证存在；控件种类照样校验，
            // 防止将来恢复时写错类型。
            RequireKind(errors, UiScreenId.Settings, SettingsSilhouette, UiNavKind.Toggle);
            RequireKind(errors, UiScreenId.Settings, SettingsLogToggle, UiNavKind.Toggle);
            RequireKind(errors, UiScreenId.Settings, SettingsMode, UiNavKind.Button);
            for (int i = 0; i < SettingsSliderKeys.Length; i++)
            {
                RequireKind(errors, UiScreenId.Settings, SettingsSliderKeys[i], UiNavKind.Slider);
            }
        }

        /// <summary>
        /// 选择模式页上那 7 只开发版「测试功能」按钮的两态断言（要求：**开发版可达、正式版不注册**）：
        ///   · 开发版（<see cref="DevTestButtons"/>）：7 个 key 必须都在图里、都是 Optional 的 Button，
        ///     并且从默认焦点（普通模式卡）沿四向边全部走得到 —— 遥控器在开发版上选得到每一只；
        ///   · 正式版：7 个 key 一个都不许出现（是"不注册"，不是"注册了但隐藏"）。
        /// 两态都必须 0 error —— 这条断言自己就是「正式包焦点链不含这些按钮」的离线证据。
        /// </summary>
        private static void ValidateModeTestButtons(UiScreenSpec mode, List<string> errors)
        {
            if (!DevTestButtons)
            {
                for (int i = 0; i < ModeTestKeys.Length; i++)
                {
                    if (mode.HasKey(ModeTestKeys[i]))
                        errors.Add("正式版：开发版测试按钮 " + ModeTestKeys[i] + " 不该注册进导航图");
                }
                return;
            }

            for (int i = 0; i < ModeTestKeys.Length; i++)
            {
                UiNavNode node = mode.Find(ModeTestKeys[i]);
                if (node == null)
                {
                    errors.Add("开发版：缺少测试按钮节点 " + ModeTestKeys[i]);
                    continue;
                }
                if (!node.Optional) errors.Add("开发版：测试按钮 " + ModeTestKeys[i] + " 必须是 Optional（正式包不注册）");
                if (node.Kind != UiNavKind.Button)
                    errors.Add("开发版：测试按钮 " + ModeTestKeys[i] + " 应该是 Button，实际是 " + node.Kind);
            }

            // 从默认焦点出发的四向 BFS（显式边界 = 停住，不参与 BFS；可选节点照常参与 —— 它们是路径本身）。
            HashSet<string> reached = new HashSet<string>();
            Queue<string> queue = new Queue<string>();
            if (mode.HasKey(mode.DefaultKey))
            {
                reached.Add(mode.DefaultKey);
                queue.Enqueue(mode.DefaultKey);
            }
            while (queue.Count > 0)
            {
                UiNavNode node = mode.Find(queue.Dequeue());
                if (node == null) continue;
                for (int d = 0; d < 4; d++)
                {
                    string dest = node.Edge((UiNavDirection)d);
                    if (string.IsNullOrEmpty(dest) || !mode.HasKey(dest)) continue;
                    if (reached.Add(dest)) queue.Enqueue(dest);
                }
            }
            for (int i = 0; i < ModeTestKeys.Length; i++)
            {
                if (!reached.Contains(ModeTestKeys[i]))
                    errors.Add("开发版：测试按钮 " + ModeTestKeys[i] + " 从默认焦点走不到（遥控器选不到）");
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
                    BuildHome(),
                    BuildMode(),
                    BuildRoleTier(),
                    BuildSelect(),
                    BuildTitle(),
                    BuildBoot(),
                    BuildReady(),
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

        /// <summary>标题页在某个玩家人数下的可见行（单人时去掉「2P 角色」这一行）。</summary>
        public static List<string> TitleVisibleRows(int playerCount)
        {
            bool two = playerCount >= 2;
            List<string> rows = new List<string>(TitleRows.Length);
            for (int i = 0; i < TitleRows.Length; i++)
            {
                if (!two && TitleRows[i] == TitleSkin2) continue;
                rows.Add(TitleRows[i]);
            }
            return rows;
        }

        /// <summary>
        /// 按人数重连标题页竖链：可见行首尾相扣，隐藏行（单人时的「2P 角色」）被摘掉。
        /// 界面改完人数后必须再调 <see cref="UiNav.Commit"/>，把 UGUI 的显式导航按新链刷新一遍。
        /// </summary>
        public static void ApplyTitlePlayerCount(int playerCount)
        {
            EnsureBuilt();
            UiScreenSpec title;
            if (!_map.TryGetValue(UiScreenId.Title, out title) || title == null) return;
            ChainTitle(title, playerCount);
        }

        /// <summary>把标题页的可见行首尾相扣地连起来（首行 ↑ = 末行、末行 ↓ = 首行）。</summary>
        private static void ChainTitle(UiScreenSpec s, int playerCount)
        {
            List<string> rows = TitleVisibleRows(playerCount);
            for (int i = 0; i < rows.Count; i++)
            {
                UiNavNode node = s.Find(rows[i]);
                if (node == null) continue;
                node.Link(UiNavDirection.Down, rows[(i + 1) % rows.Count]);
                node.Link(UiNavDirection.Up, rows[(i - 1 + rows.Count) % rows.Count]);
            }
            // 隐藏行自己照样指向可见邻居：万一它被临时显示出来，或者断言直接遍历到它，四向也不是空边。
            UiNavNode skin2 = s.Find(TitleSkin2);
            if (skin2 != null)
            {
                skin2.Link(UiNavDirection.Up, TitleSkin);
                skin2.Link(UiNavDirection.Down, TitleAiPlay);
            }
        }

        /// <summary>
        /// 主页（UI-v2 第 1 屏）：只有一个全屏热区节点，四向都是显式边界。
        /// 「任意键」的判定不在本表里 —— D-pad / OK / 鼠标任意一种都能过（见 UiRoot.TickNav），
        /// 表里只保证「有默认焦点、且它可达」这条硬性验收。
        /// </summary>
        private static UiScreenSpec BuildHome()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Home, "主页");
            s.Add(new UiNavNode(HomeAnyKey, UiNavKind.Button));
            s.Find(HomeAnyKey)
                .Link(UiNavDirection.Up, Stay)
                .Link(UiNavDirection.Down, Stay)
                .Link(UiNavDirection.Left, Stay)
                .Link(UiNavDirection.Right, Stay);
            return s.Default(HomeAnyKey);
        }

        /// <summary>
        /// 选择模式（主页之后的第一屏）：两张模式卡（←/→ 相邻）+ 卡上的人数选择器（Stepper）。
        /// 竖向：两张卡 ↓ 都能到人数选择器（BFS 要求它可达；Choose 态下它是收起的，UiNav 按边界处理）；
        /// 横向：卡 1 ⇄ 卡 2；人数选择器 ←/→ 留给改人数（Stay），∈ Stepper 的硬性校验。
        /// 开发版（<see cref="DevTestButtons"/>）额外接 7 只「测试功能」按钮（见 <see cref="AddModeTestButtons"/>）：
        /// 正式包里这些节点根本不存在，产品三条边与上面写的完全一致。
        /// 返回键不进表（UiNav.BackRequested → UiRoot.Back）：Choose → 主页、Count → Choose。
        /// </summary>
        private static UiScreenSpec BuildMode()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Mode, "选择模式");

            // 两张卡是**通用可聚焦控件**（不是 Button）：UiNav 对 Focusable 只描边、不缩放，
            // 这样选中态的 1.06 倍是唯一的尺寸变化源，卡的实际矩形严格等于 geometry（276×318）。
            s.Add(new UiNavNode(ModeCardNormal, UiNavKind.Focusable));
            s.Add(new UiNavNode(ModeCardDemon, UiNavKind.Focusable));
            // 人数选择器 = Stepper：←/→ 由 UiNav 交给 StepRequested（改人数、焦点不动），OK = 确定。
            s.Add(new UiNavNode(ModeCount, UiNavKind.Stepper));
            // 「角色段位」按钮（正式包也建）：独立一行摆在两张卡下方（260×56 @830,734）。
            s.Add(new UiNavNode(ModeRoleTier, UiNavKind.Button));
            s.Add(new UiNavNode(ModeShop, UiNavKind.Button));

            s.Find(ModeCardNormal)
                .Link(UiNavDirection.Left, Stay)
                .Link(UiNavDirection.Right, ModeCardDemon)
                .Link(UiNavDirection.Up, Stay)
                .Link(UiNavDirection.Down, ModeRoleTier);
            s.Find(ModeCardDemon)
                .Link(UiNavDirection.Left, ModeCardNormal)
                .Link(UiNavDirection.Right, Stay)
                .Link(UiNavDirection.Up, Stay)
                .Link(UiNavDirection.Down, ModeShop);
            // 人数选择器：只有在 Count 态才显示，四向都是显式边界（←/→ 已被 StepRequested 拿走）。
            s.Find(ModeCount)
                .Link(UiNavDirection.Up, Stay)
                .Link(UiNavDirection.Down, Stay)
                .Link(UiNavDirection.Left, Stay)
                .Link(UiNavDirection.Right, Stay);
            // 「角色段位」：↑ 回默认焦点那张卡（普通模式）；↓ 指向人数选择器 —— 这条边只为让 BFS 能走到
            // mode.count（Choose 态选择器收起 → UiNav 视为边界，焦点留在按钮上，不会跳到看不见的控件）。
            s.Find(ModeRoleTier)
                .Link(UiNavDirection.Up, ModeCardNormal)
                .Link(UiNavDirection.Down, ModeCount)
                .Link(UiNavDirection.Left, Stay)
                .Link(UiNavDirection.Right, Stay);

            s.Find(ModeRoleTier).Link(UiNavDirection.Right, ModeShop);
            s.Find(ModeShop)
                .Link(UiNavDirection.Up, ModeCardDemon)
                .Link(UiNavDirection.Down, Stay)
                .Link(UiNavDirection.Left, ModeRoleTier)
                .Link(UiNavDirection.Right, Stay);

            // 开发版测试按钮 ×7（正式包不执行这一段：图里没有这些 key，控件也不会建）。
            if (DevTestButtons) AddModeTestButtons(s);

            return s.Default(ModeCardNormal);
        }

        /// <summary>
        /// 把开发版「测试功能」按钮接进选择模式页的焦点图（只在 <see cref="DevTestButtons"/> 为 true 时被调用）。
        /// 产品那三条边（卡 ⇄ 卡、卡 ↓ 人数器、人数器四向 Stay）保持不动，这里只追加边：
        ///   上排 3 只 ←/→ 相邻（两端边界）、↓ 落回对应模式卡；下排 4 只 ←/→ 相邻（两端边界）、↑ 回人数选择器；
        ///   两张卡 ↑ 到上排、人数选择器 ↓ 到下排 —— 于是从默认焦点出发 7 只全可达，且不破坏「←/→ 换模式卡」。
        /// 7 只都是 Optional（正式包不注册也不会被判成「常驻节点没注册」）。
        /// </summary>
        private static void AddModeTestButtons(UiScreenSpec s)
        {
            for (int i = 0; i < ModeTestKeys.Length; i++)
            {
                s.Add(new UiNavNode(ModeTestKeys[i], UiNavKind.Button).MarkOptional());
            }

            // 上排（0..2，屏幕 y=48）：3 只。
            for (int i = 0; i < 3; i++)
            {
                s.Find(ModeTestKeys[i])
                    .Link(UiNavDirection.Left, i > 0 ? ModeTestKeys[i - 1] : Stay)
                    .Link(UiNavDirection.Right, i < 2 ? ModeTestKeys[i + 1] : Stay)
                    .Link(UiNavDirection.Up, Stay)
                    .Link(UiNavDirection.Down, i < 2 ? ModeCardNormal : ModeCardDemon);
            }

            // 下排（3..6，屏幕 y=976，贴底）：它的正上方就是卡下方的人数选择器。
            for (int i = 3; i < ModeTestKeys.Length; i++)
            {
                s.Find(ModeTestKeys[i])
                    .Link(UiNavDirection.Left, i > 3 ? ModeTestKeys[i - 1] : Stay)
                    .Link(UiNavDirection.Right, i < ModeTestKeys.Length - 1 ? ModeTestKeys[i + 1] : Stay)
                    .Link(UiNavDirection.Up, ModeCount)
                    .Link(UiNavDirection.Down, Stay);
            }

            // 两条「向上/向下」的回边：卡片 ↑ 落到上排对应的一只，人数选择器 ↓ 落到下排第一只。
            // 卡的 ←/→（换模式）与人数器的 ←/→（Stepper 改人数）一个字都没动。
            // 注意：卡的 ↓ 现在落「角色段位」按钮（见 BuildMode），不再直连人数选择器；
            // 下排测试按钮仍从人数选择器下去（Count 态才显示，Choose 态按 ↓ 是空操作）。
            s.Find(ModeCardNormal).Link(UiNavDirection.Up, ModeTestKeys[0]);
            s.Find(ModeCardDemon).Link(UiNavDirection.Up, ModeTestKeys[2]);
            s.Find(ModeCount).Link(UiNavDirection.Down, ModeTestKeys[3]);
        }

        /// <summary>
        /// 角色段位榜（选模式页「角色段位」按钮进来）：**只有底部「返回」一个可聚焦控件**。
        /// 列表行是只读文本，不进焦点图（用户口径：不能在这里切角色）；四向全是显式边界。
        /// 返回键（UiNav.BackRequested → UiRoot.Back）也回选模式页，与按钮同一个出口。
        /// </summary>
        private static UiScreenSpec BuildRoleTier()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.RoleTier, "角色段位");
            s.Add(new UiNavNode(RoleTierBack, UiNavKind.Button));
            s.Find(RoleTierBack)
                .Link(UiNavDirection.Up, Stay)
                .Link(UiNavDirection.Down, Stay)
                .Link(UiNavDirection.Left, Stay)
                .Link(UiNavDirection.Right, Stay);
            return s.Default(RoleTierBack);
        }

        /// <summary>
        /// 准备页（等举手）：两张玩家卡顶部的头像框各是一个可聚焦按钮（OK = 请求平台选角）。
        /// ←/→ 在两张卡之间移动，↑/↓ 是显式边界；单人局 2P 卡不显示（按 → 撞边界，焦点留在 1P）。
        /// 默认焦点 = 1P 头像框（准备阶段一进来焦点就落在自己那张卡上，按 OK 才进选角页）。
        /// </summary>
        private static UiScreenSpec BuildReady()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Ready, "准备页");
            s.Add(new UiNavNode(ReadyP1, UiNavKind.Button));
            s.Add(new UiNavNode(ReadyP2, UiNavKind.Button));
            s.Find(ReadyP1)
                .Link(UiNavDirection.Up, Stay)
                .Link(UiNavDirection.Down, Stay)
                .Link(UiNavDirection.Left, Stay)
                .Link(UiNavDirection.Right, ReadyP2);
            s.Find(ReadyP2)
                .Link(UiNavDirection.Up, Stay)
                .Link(UiNavDirection.Down, Stay)
                .Link(UiNavDirection.Left, ReadyP1)
                .Link(UiNavDirection.Right, Stay);
            return s.Default(ReadyP1);
        }

        /// <summary>
        /// 选角屏（UI-v2 第 8 屏）：4 + 3 个角色格 + 右下角「开始游戏」。
        /// 格子之间是网格邻接（首行 ↑ / 首列 ← 是显式边界）；第 2 行 ↓ = 开始按钮、开始按钮 ↑ = 7 号格。
        /// 从默认焦点 0 号格出发，7 格全部可达，「开始游戏」从第 2 行也能走到 —— 图闭合。
        /// 语义：DPAD = 移动光标（焦点 = 遥控玩家的格子），OK = 确定（格子上的 Button 提交）。
        /// </summary>
        private static UiScreenSpec BuildSelect()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Select, "选角");

            for (int i = 0; i < SelectCellKeys.Length; i++)
            {
                s.Add(new UiNavNode(SelectCellKeys[i], UiNavKind.Focusable));
            }
            s.Add(new UiNavNode(SelectStart, UiNavKind.Button));

            const int cols = PoseSnake.Input.PoseHandMath.GridCols, rows = PoseSnake.Input.PoseHandMath.GridRows;
            for (int row = 0; row < rows; row++)
            {
                for (int col = 0; col < cols; col++)
                {
                    int index = row * cols + col;
                    if (index >= SelectCellKeys.Length) break;
                    UiNavNode node = s.Find(SelectCellKeys[index]);
                    node.Link(UiNavDirection.Up, row > 0 ? SelectCellKeys[index - cols] : Stay);
                    node.Link(UiNavDirection.Down, row < rows - 1 ? SelectCellKeys[Math.Min(index + cols, SelectCellKeys.Length - 1)] : SelectStart);
                    node.Link(UiNavDirection.Left, col > 0 ? SelectCellKeys[index - 1] : Stay);
                    node.Link(UiNavDirection.Right, col < cols - 1 && index + 1 < SelectCellKeys.Length ? SelectCellKeys[index + 1] : Stay);
                }
            }

            // 开始按钮在网格右下方的留白里：↑ 回 7 号格（第 2 行第 3 列），其余三个方向是边界。
            s.Find(SelectStart)
                .Link(UiNavDirection.Up, SelectCellKeys[SelectCellKeys.Length - 1])
                .Link(UiNavDirection.Down, Stay)
                .Link(UiNavDirection.Left, Stay)
                .Link(UiNavDirection.Right, Stay);

            return s.Default(SelectCellKeys[0]);
        }

        /// <summary>
        /// 标题页焦点图 = 一条竖链（见 <see cref="TitleRows"/>）+ 两个开发出口。
        /// 竖向：人数 ↓ 1P 角色 ↓ 2P 角色 ↓ AI 代玩 ↓ 玩法说明 ↓ 设置 / 调试 ↓ 开始 ↓（绕回）人数。
        /// 首尾相扣，所以每一项都在「一路按 ↓」的路径上；左右留给步进器改值，其余行左右是显式边界。
        /// 开发出口（仅编辑器构建注册，产品构建根本不建）：焦点在「开始游戏」上时 ← 去「先用方向键玩」、
        /// → 去右上角「直接开玩」，两只的 Left/Right 都指回「开始游戏」；Up/Down 是显式边界。
        /// </summary>
        private static UiScreenSpec BuildTitle()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Title, "标题页");

            for (int i = 0; i < TitleRows.Length; i++)
            {
                s.Add(new UiNavNode(TitleRows[i], TitleKindOf(TitleRows[i])));
            }
            s.Add(new UiNavNode(TitleKeyboard, UiNavKind.Button).MarkOptional());
            s.Add(new UiNavNode(TitleQuickPlay, UiNavKind.Button).MarkOptional());

            // 建表默认按「所有行都在」连一遍：2P 角色是常驻节点，Validate 走的就是这张完整图；
            // 运行期由 TitleScreen.SetPlayerCount → ApplyTitlePlayerCount 按真实人数重连。
            ChainTitle(s, 2);

            // 开发出口：左边「先用方向键玩」、右边右上角「直接开玩」，两只都回「开始游戏」。
            s.Find(TitleStart)
                .Link(UiNavDirection.Left, TitleKeyboard)
                .Link(UiNavDirection.Right, TitleQuickPlay);
            s.Find(TitleKeyboard).Link(UiNavDirection.Right, TitleStart);
            s.Find(TitleQuickPlay).Link(UiNavDirection.Left, TitleStart);

            return s.Default(TitleStart);
        }

        /// <summary>标题页每一行的控件种类：步进器 = 人数 / 1P 角色 / 2P 角色，其余都是按钮（OK 有动作）。</summary>
        private static UiNavKind TitleKindOf(string key)
        {
            if (key == TitlePlayers || key == TitleSkin || key == TitleSkin2) return UiNavKind.Stepper;
            return UiNavKind.Button;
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

        /// <summary>
        /// 暂停层焦点图 = **一列三颗**（视觉：继续游戏 → 回到主页 → 设置），默认焦点在最上面的「继续游戏」。
        ///   · ↓：Resume → Leave → Settings → Resume（末颗绕回首颗）；
        ///   · ↑：Resume → Settings → Leave → Resume（首颗绕回末颗）；
        ///   · ←/→：三颗都是显式边界（Stay）—— 竖列没有横向邻居。
        /// 为什么不写成「一行三颗左右连」：第三阶段已经把按钮改成竖排，方向键必须跟着视觉走，
        /// 否则玩家按 ↓ 需要「往右」才能走到下面那颗（方向键语义与画面对不上）。
        /// </summary>
        private static UiScreenSpec BuildPause()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Pause, "暂停层");
            for (int i = 0; i < PauseRows.Length; i++)
            {
                s.Add(new UiNavNode(PauseRows[i], UiNavKind.Button));
            }

            // 竖排链：节点表顺序 = 视觉顺序，↓ 顺序、↑ 逆序，首尾相扣。
            for (int i = 0; i < PauseRows.Length; i++)
            {
                string next = PauseRows[(i + 1) % PauseRows.Length];
                string prev = PauseRows[(i - 1 + PauseRows.Length) % PauseRows.Length];
                s.Find(PauseRows[i])
                    .Link(UiNavDirection.Down, next)
                    .Link(UiNavDirection.Up, prev);
                // 左右保持构造时的 Stay（显式边界）：这里不写 = ValidateEdge 会报「没有声明」。
            }

            return s.Default(PauseResume);
        }

        /// <summary>
        /// 结算页焦点图（与 ResultScreen 的实际排布一致）：
        ///   顶部右侧 [跳过演出]
        ///   底部按钮组 [再来一局] [返回主界面]（同一行，左右相邻）
        ///   竖向：跳过 ⇅ 按钮行；横向：再来一局 ⇄ 返回主界面。
        /// 默认「再来一局」，演出未结束时自动落到「跳过演出」。
        /// 「返回主界面」与暂停层是同一个出口（UiRoot.LeaveToTitleRequested），这里只负责让遥控器走得到。
        /// **大魔王积分面板**（可选节点 <see cref="ResultDemonOk"/>）：只有面板弹出时才可见可聚焦，
        /// 四条边都是显式边界（焦点锁在面板里）；图上只给「再来一局」补一条 ↓ → 它，
        /// 目的是让 BFS 从默认焦点出发也能走到这个可选节点（面板关着时按 ↓ 是空操作）。
        /// </summary>
        private static UiScreenSpec BuildResult()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Result, "结算页");
            s.Add(new UiNavNode(ResultSkip, UiNavKind.Button));
            s.Add(new UiNavNode(ResultAgain, UiNavKind.Button));
            s.Add(new UiNavNode(ResultLeave, UiNavKind.Button));
            s.Add(new UiNavNode(ResultDemonOk, UiNavKind.Button).MarkOptional());
            s.Find(ResultSkip).Link(UiNavDirection.Down, ResultAgain);
            s.Find(ResultAgain)
                .Link(UiNavDirection.Up, ResultSkip)
                .Link(UiNavDirection.Down, ResultDemonOk)
                .Link(UiNavDirection.Right, ResultLeave);
            s.Find(ResultLeave)
                .Link(UiNavDirection.Left, ResultAgain)
                .Link(UiNavDirection.Up, ResultSkip);
            // 面板按钮：四条边全部指回自己（显式边界）= 打开期间焦点出不去。
            s.Find(ResultDemonOk)
                .Link(UiNavDirection.Up, Stay)
                .Link(UiNavDirection.Down, Stay)
                .Link(UiNavDirection.Left, Stay)
                .Link(UiNavDirection.Right, Stay);
            return s.Default(ResultAgain).Alternate(ResultSkip);
        }

        /// <summary>
        /// 设置面板：一条竖链（15 条滑条 + 模式行 + 开关 → NPC 蛇头 → 角色 1P/2P → 静音 → 背景音乐 →
        /// 控制手 → 日志行 → 导出按钮 → [开发版性能读数] → **关闭**），
        /// 滑条左右调值，其余控件左右在「行内」移动（行首/行尾 = 边界）。
        /// 竖链的每组用一个 group（单元素 = 一行一个控件，多元素 = 一行多个控件）。
        /// 「关闭」在竖链**末尾**：矢量稿把它放在面板底部（settings.close），↓ 一路走到底才到它（方向键 = 视觉顺序）。
        /// 列表比视口长（内容高 ≈ 2.3k / 视口 398），焦点移动时由 SettingsPanel + UiScrollList 把焦点行滚进视口。
        /// </summary>
        private static UiScreenSpec BuildSettings()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.Settings, "设置 / 调试");

            // 竖链按视觉顺序分组：每组是「同一行」的控件。
            // **「关闭」排在最后**：矢量稿把它放到了面板底部（settings.close 600×64 @660,720），
            // 而本工程的硬规矩是「方向键语义 = 视觉顺序」——↓ 必须一路走到底才到「关闭」，
            // 所以它从旧版的第一组挪到了最后一组；**其余设置行的顺序一个都没动**，只是多了滚动。
            List<string[]> groups = new List<string[]>();
            for (int i = 0; i < SettingsSliderKeys.Length; i++)
            {
                groups.Add(new string[] { SettingsSliderKeys[i] });
                if (i == SettingsModeAfterSlider) groups.Add(new string[] { SettingsMode });
            }
            groups.Add(new string[] { SettingsSkinPrev, SettingsSkinNext });
            groups.Add(new string[] { SettingsSkin2Prev, SettingsSkin2Next });   // 2P 角色：紧接 1P 角色行之后
            groups.Add(new string[] { SettingsMute });
            groups.Add(new string[] { SettingsBgm });
            // 玩家剪影已封存（Silhouette.Sealed = true）：设置面板不再构建这一行，焦点链因此跳过它。
            // settings.silhouette 这个 id 仍然保留为"可选节点"（见下面 build 完竖链后补的那段）；
            // 恢复时把这行注释打开、并删掉"已封存"那段手工连边即可 —— 竖链会自动把它插回背景音乐与镜头模式之间。
            // groups.Add(new string[] { SettingsSilhouette });
            groups.Add(new string[] { SettingsCameraMode });
            groups.Add(new string[] { SettingsWallLethal });
            groups.Add(new string[] { SettingsLeaderboard });   // 「画面」段末尾，紧接「撞墙即死」
            groups.Add(new string[] { SettingsHand0, SettingsHand1, SettingsHand2 });
            groups.Add(new string[] { SettingsLogToggle });
            groups.Add(new string[] { SettingsLogJson, SettingsLogCsv, SettingsLogClear });
            // 「显示碰撞盒」：调试可视化开关（常驻，正式版也建），紧挨「性能读数」那只开关。
            groups.Add(new string[] { SettingsHitbox });
            // 「性能读数」调试开关（开发版）：跟随「体感识别诊断」这一组，排在导出 / 清空日志之后 ——
            // 面板里它就是调试区最后一行（见 SettingsPanel.AddPerfRow）。正式包不走这一段：key 根本不进图。
            if (DevTestButtons) groups.Add(new string[] { SettingsPerf });
            // 「关闭」：面板底部那颗 600×64（settings.close），竖链最后一行（见 SettingsPanel.BuildPanel）。
            groups.Add(new string[] { SettingsClose });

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

            // 「性能读数」是开发版的最后一行：标成可选（正式包不注册也不会被 Commit 判成「常驻控件没注册」）。
            // 竖链到这里结束：↑ = 上一组第一项（导出 JSON），↓ / 左右都是显式边界。
            if (DevTestButtons) s.Find(SettingsPerf).MarkOptional();

            // 已封存的「玩家剪影」：id / 种类 / 焦点图都保留，但标成可选 —— 运行期不注册时 Commit 不再报
            // "控件没有注册"，Validate 也放它一马（可达性检查跳过可选节点）。
            // 四条边显式连到现行竖链的邻居（上=背景音乐，下=镜头模式），恢复时删掉这一整段并把 groups 里那行注释打开。
            UiNavNode silhouette = new UiNavNode(SettingsSilhouette, UiNavKind.Toggle).MarkOptional();
            silhouette.Link(UiNavDirection.Up, SettingsBgm);
            silhouette.Link(UiNavDirection.Down, SettingsCameraMode);
            s.Add(silhouette);

            return s.Default(SettingsSliderKeys[0]);
        }

        /// <summary>设置里的「比赛模式」弹层：只剩「2 分钟限时排位」一项，四向都是显式边界。</summary>
        private static UiScreenSpec BuildSettingsMode()
        {
            UiScreenSpec s = new UiScreenSpec(UiScreenId.SettingsMode, "比赛模式弹层");
            s.Add(new UiNavNode(SettingsModeTimed, UiNavKind.Button));
            s.Find(SettingsModeTimed)
                .Link(UiNavDirection.Up, Stay)
                .Link(UiNavDirection.Down, Stay)
                .Link(UiNavDirection.Left, Stay)
                .Link(UiNavDirection.Right, Stay);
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
            if (key == SettingsMute) return UiNavKind.Toggle;
            if (key == SettingsBgm) return UiNavKind.Toggle;
            if (key == SettingsSilhouette) return UiNavKind.Toggle;
            if (key == SettingsCameraMode) return UiNavKind.Button;
            if (key == SettingsWallLethal) return UiNavKind.Toggle;
            if (key == SettingsLeaderboard) return UiNavKind.Toggle;
            if (key == SettingsLogToggle) return UiNavKind.Toggle;
            // 「显示碰撞盒」在 UI 上是一只 Toggle（SettingsPanel.AddHitboxRow 里 SkinToggle 建的）
            if (key == SettingsHitbox) return UiNavKind.Toggle;
            // 「性能读数」在 UI 上是一颗 Button（SettingsPanel 里 NewButton 建的），不是 Toggle：
            // 写成 Toggle 会让 BindButton 报「图里是开关、注册的不是 Toggle」的告警。
            if (key == SettingsPerf) return UiNavKind.Button;
            if (key == SettingsSkinPrev || key == SettingsSkinNext
                || key == SettingsSkin2Prev || key == SettingsSkin2Next) return UiNavKind.Button;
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
