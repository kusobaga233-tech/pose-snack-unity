using System;
using PoseSnake.Core;

namespace PoseSnake.UI
{
    /// <summary>
    /// 右上角状态条的阶段（玩家看到的「待启动 / 正在启动 / 摄像头已连上 / 游戏中 / 本局结束 / 已取消」）。
    /// 玩法职责：把启动、对局、暂停、键盘兜底这几条状态机收敛成一份枚举，UI 与 Boot 只交换它，不各自拼文案。
    /// </summary>
    public enum HudPhase
    {
        /// <summary>还没开始启动（标题页默认）。</summary>
        Idle = 0,

        /// <summary>正在走启动六步。</summary>
        Booting = 1,

        /// <summary>摄像头链路已就绪（等举手 / 等识别到人）。</summary>
        CameraReady = 2,

        /// <summary>对局中。</summary>
        Playing = 3,

        /// <summary>本局结束（结算页）。</summary>
        Finished = 4,

        /// <summary>玩家取消启动。</summary>
        Cancelled = 5,

        /// <summary>暂停（遥控器 Back）。</summary>
        Paused = 6,

        /// <summary>编辑器开发键盘（产品路径不存在；GDD 3.12 的键盘出口现在只是自测后门）。</summary>
        Keyboard = 7
    }

    /// <summary>
    /// 启动六步（GDD 3.12-I 的 ①~⑥，与 Boot 的看门狗阶段一一对应）。
    /// </summary>
    public enum BootStage
    {
        /// <summary>没有在启动。</summary>
        None = 0,

        /// <summary>① 请求摄像头权限（硬超时 20s）。</summary>
        CameraPermission = 1,

        /// <summary>② 摄像头已连上，正在准备姿态模型（70s）。</summary>
        CameraReady = 2,

        /// <summary>③ 加载识别库（20s）。</summary>
        ImportLibrary = 3,

        /// <summary>④ 编译运行时（30s；浏览器是 WASM，Tuanjie 走 SDK 原生运行时）。</summary>
        CompileRuntime = 4,

        /// <summary>⑤ 创建姿态模型（GPU 25s / CPU 45s）。</summary>
        CreateModel = 5,

        /// <summary>⑥ 初始化姿态识别（70s）。</summary>
        InitTracking = 6
    }

    /// <summary>
    /// 体感启动失败的分类（GDD 3.12-II：摄像头被拒绝 / 无设备 / 被占用 / 模型加载失败 / 超时 / 未知）。
    /// </summary>
    public enum BootFailureKind
    {
        /// <summary>没有失败。</summary>
        None = 0,

        /// <summary>摄像头权限被拒绝。</summary>
        CameraDenied = 1,

        /// <summary>没有摄像头设备。</summary>
        CameraMissing = 2,

        /// <summary>摄像头被其他应用占用。</summary>
        CameraBusy = 3,

        /// <summary>姿态模型 / 识别库加载失败。</summary>
        ModelLoad = 4,

        /// <summary>某一步超时。</summary>
        Timeout = 5,

        /// <summary>其它未知错误。</summary>
        Unknown = 6,

        /// <summary>
        /// ⑥「初始化姿态识别」等不到人：相机 / 模型都在出帧，但画面里没有可信的人体。
        /// 与 <see cref="Timeout"/> 分开是因为处置完全不同 —— 这不是"哪一步卡住了"，而是"人不在画面里"：
        /// 卡片要说的是"站到镜头前、上半身完整入镜"，而不是"重启应用 / 检查权限"。
        /// </summary>
        TrackingMissing = 7
    }

    /// <summary>
    /// 一条失败提示：分类 + 一句话结论 + 可能原因 + 怎么修（GDD 3.12-II 要求「分类给出原因与解决建议」）。
    /// 玩法职责：让 UI 直接渲染现成的文案，不在视图里写 if 链，也方便离线断言分类是否齐全。
    /// </summary>
    public struct BootFailureInfo
    {
        /// <summary>失败分类。</summary>
        public BootFailureKind Kind;

        /// <summary>顶部结论（一句话）。</summary>
        public string Title;

        /// <summary>可能的原因（每条一行）。</summary>
        public string[] Reasons;

        /// <summary>解决建议（每条一行，最后一条指向遥控器的下一步操作）。</summary>
        public string[] Fixes;

        /// <summary>是否是一条真的失败（None = 没有失败）。</summary>
        public bool IsFailure
        {
            get { return Kind != BootFailureKind.None; }
        }

        /// <summary>按分类取一份写好的原因 / 建议；未知分类按 Unknown 处理，绝不返回空数组。</summary>
        public static BootFailureInfo For(BootFailureKind kind)
        {
            BootFailureInfo info = new BootFailureInfo();
            info.Kind = kind;
            switch (kind)
            {
                case BootFailureKind.None:
                    info.Kind = BootFailureKind.None;
                    info.Title = string.Empty;
                    info.Reasons = new string[0];
                    info.Fixes = new string[0];
                    break;

                case BootFailureKind.CameraDenied:
                    info.Title = "摄像头权限被拒绝";
                    info.Reasons = new[]
                    {
                        "系统没有允许本应用使用摄像头",
                        "权限弹窗还没点「允许」就被关掉了"
                    };
                    info.Fixes = new[]
                    {
                        "到系统设置里允许本应用的摄像头权限",
                        "回到标题页再点一次「开始游戏」会重新请求",
                        "确认摄像头接好后，用遥控器点「重新尝试」"
                    };
                    break;

                case BootFailureKind.CameraMissing:
                    info.Title = "没有找到摄像头";
                    info.Reasons = new[]
                    {
                        "这台设备没有接摄像头（电视上很常见）",
                        "摄像头驱动没有起来 / 设备被系统禁用"
                    };
                    info.Fixes = new[]
                    {
                        "接上 USB 摄像头后点「重新尝试」",
                        "换一个 USB 口 / 确认摄像头供电，再点「重新尝试」",
                        "电视自带摄像头需要在系统设置里打开允许本应用使用"
                    };
                    break;

                case BootFailureKind.CameraBusy:
                    info.Title = "摄像头被其他应用占用";
                    info.Reasons = new[]
                    {
                        "另一个应用正在使用摄像头",
                        "上一次启动的摄像头还没释放干净"
                    };
                    info.Fixes = new[]
                    {
                        "关掉视频会议 / 相机等占用摄像头的应用",
                        "点「重新尝试」重新申请一次"
                    };
                    break;

                case BootFailureKind.ModelLoad:
                    info.Title = "姿态模型加载失败";
                    info.Reasons = new[]
                    {
                        "识别库 / 模型资源缺失或损坏",
                        "设备不支持当前的推理后端（GPU 初始化失败）"
                    };
                    info.Fixes = new[]
                    {
                        "点「重新尝试」，系统会自动回退 CPU / 下一套模型资源",
                        "仍然失败请重启应用后再点「重新尝试」"
                    };
                    break;

                case BootFailureKind.Timeout:
                    info.Title = "启动超时";
                    info.Reasons = new[]
                    {
                        "某一步长时间没有返回（权限弹窗被系统吞掉 / 模型编译卡住）"
                    };
                    info.Fixes = new[]
                    {
                        "点「重新尝试」再走一遍启动六步",
                        "反复超时请重启应用，并把「设置 / 调试」诊断区的内容记下来"
                    };
                    break;

                case BootFailureKind.TrackingMissing:
                    info.Title = "没有识别到玩家";
                    info.Reasons = new[]
                    {
                        "镜头前没有人（开着「AI 代玩」时人常常不在画面里）",
                        "站得太远 / 只露出头部 / 背对镜头，模型认不出上半身",
                        "画面里有人但被别的物体挡住，或光线太暗"
                    };
                    info.Fixes = new[]
                    {
                        "站到离镜头 2 米左右，让上半身完整入镜（不用举手）",
                        "确认镜头没有被挡住 / 没有对着墙或沙发",
                        "准备好后点「重新尝试」；只想让 AI 玩可以打开标题页的「AI 代玩」"
                    };
                    break;

                default:
                    info.Kind = BootFailureKind.Unknown;
                    info.Title = "体感启动失败";
                    info.Reasons = new[]
                    {
                        "启动过程中出现了未分类的错误"
                    };
                    info.Fixes = new[]
                    {
                        "点「重新尝试」",
                        "重启应用后再试一次；仍然失败请记录诊断区内容"
                    };
                    break;
            }
            return info;
        }
    }

    /// <summary>
    /// 界面文案的唯一出处（index.html 的全部中文文案 + GDD 第 5 章 / 3.12 的状态与启动提示）。
    /// 玩法职责：把「玩家看到的字」集中到一处，视图只负责排版；改文案不用翻十几个文件。
    /// 注意：文案里的数值一律与 GameConfig 对齐（如速度上限 1.80×），不照抄 index.html 的旧值 1.40×。
    /// </summary>
    public static class UiTexts
    {
        // ---- 标题页 ----
        public const string Title = "体感贪吃蛇";
        public const string SubtitleSingle = "举起手就能玩 · 8 条蛇同场比长度";
        public const string SubtitleSplit = "两人左右分屏 · 各控一条蛇 · 8 条蛇同场";
        public const string BrandTag = "MOTION ARENA";
        public const string BrandVersion = "TV EDITION";

        /// <summary>四枚徽章：上排数值 + 下排标签（与 index.html 的 mode-badges 同内容）。</summary>
        public static readonly string[] BadgeValue = { "2:00", "8", "长度", "9 屏" };

        /// <summary>四枚徽章的标签。</summary>
        public static readonly string[] BadgeLabel = { "限时", "位玩家", "决胜", "地图" };

        public const string PlayerCountLabel = "游戏人数";
        public const string PlayerOneTitle = "1 人";
        public const string PlayerOneSub = "你 + 7 个 AI";
        public const string PlayerTwoTitle = "2 人";
        public const string PlayerTwoSub = "左右分屏 · 6 个 AI";
        public const string StartGame = "开始游戏";
        public const string KeyboardPlay = "先用方向键玩";
        public const string CancelBoot = "取消启动";
        public const string RetryBoot = "重新尝试";
        public const string BootReady = "已就绪";
        public const string RulesSummary = "玩法与操作说明";
        public const string AssetPrefetching = "正在准备体感资源 ";
        public const string AssetReady = "体感资源已就绪";
        public const string QuickPlay = "直接开玩";

        // ---- 标题页竖排列表（一行一个选项：↑/↓ 顺序走、OK 激活、←/→ 只给步进器改值） ----
        /// <summary>「玩家人数」这一行的行首标签。</summary>
        public const string PlayersRowLabel = "玩家人数";

        /// <summary>玩家人数 = 1 时的读数。</summary>
        public const string PlayersOne = "1 人";

        /// <summary>玩家人数 = 2 时的读数。</summary>
        public const string PlayersTwo = "2 人";

        /// <summary>「AI 代玩」这一行的行首标签。</summary>
        public const string AiPlayRowLabel = "AI 代玩";

        /// <summary>「设置 / 调试」这一行的行首标签。</summary>
        public const string SettingsRowLabel = "设置 / 调试";

        /// <summary>「设置 / 调试」这一行的读数：标题页打不开面板，先说清楚。</summary>
        public const string SettingsRowValue = "开局后可用";

        /// <summary>开关类行的读数：开。</summary>
        public const string ToggleOn = "开";

        /// <summary>开关类行的读数：关。</summary>
        public const string ToggleOff = "关";

        /// <summary>折叠类行的读数：展开（点下去会打开）。</summary>
        public const string RowExpand = "展开 ▼";

        /// <summary>折叠类行的读数：收起（点下去会关掉）。</summary>
        public const string RowCollapse = "收起 ▲";

        /// <summary>
        /// 标题页「设置 / 调试」按 OK 的一行回话：标题页不显示设置面板（UiRoot.ShowTitle 会把它整体收起），
        /// 所以这一行只负责「选得到 + 有明确回话」，并告诉玩家真去哪里开。
        /// </summary>
        public const string TitleSettingsHint = "设置 / 调试要在开局后才能打开：先按「开始游戏」，局内按菜单键（或暂停页的「设置」）";

        // ---- 标题页「AI 代玩」开关 ----
        /// <summary>AI 代玩：关（默认 = 现有流程：准备阶段要举手 + 绑定骨骼才发车，局内蛇听体感）。</summary>
        public const string AiPlayOff = "AI 代玩：关";

        /// <summary>AI 代玩：开（准备阶段自动就绪 + 局内 AI 操作角色，单人 / 双人都生效）。</summary>
        public const string AiPlayOn = "AI 代玩：开";

        /// <summary>标题页「AI 代玩」控件上的小字（一眼看清开/关到底改了什么）。</summary>
        public const string AiPlaySub = "自动准备 + AI 操作角色";

        /// <summary>打开 AI 代玩时的一行说明（按下后立刻看得到差异；下一局开始即按新值走）。</summary>
        public const string AiPlayHint = "AI 代玩：开 —— 准备阶段自动就绪（不用举手）· 局内所有玩家角色由 AI 操作 · 再来一局同样生效";

        /// <summary>关闭 AI 代玩时的一行说明（回到现有流程）。</summary>
        public const string AiPlayHintOff = "已关闭 AI 代玩：下一局恢复「举手 → 绑定骨骼 → 发车」，局内角色由你操作";

        /// <summary>标题页「角色」步进器的前缀（后面接角色名，例如「角色：震惊蛇」）。</summary>
        public const string SkinLabelPrefix = "角色：";

        /// <summary>设置面板「角色」段：玩家1 行首标签（面向玩家的座位称谓统一为「玩家1」）。</summary>
        public const string SkinLabel1P = "玩家1 角色";

        /// <summary>设置面板「角色」段：玩家2 行首标签。</summary>
        public const string SkinLabel2P = "玩家2 角色";

        /// <summary>角色步进器「◀ 上一个」（1P / 2P 两行共用）。</summary>
        public const string SkinPrev = "◀ 上一个";

        /// <summary>角色步进器「下一个 ▶」（1P / 2P 两行共用）。</summary>
        public const string SkinNext = "下一个 ▶";

        /// <summary>「玩法与操作说明」折叠区的 10 条（照 index.html rulesList，速度上限按 GDD 2.4 修正为 1.80×）。</summary>
        public static readonly string[] Rules =
        {
            "圆心默认在胸口（脖子→腰的 0.35 刻度），可在「设置 / 调试」里 0~1 拖动",
            "右手腕相对圆心的朝向 = 蛇头前进方向（方向只认这一个量）",
            "手腕离圆心越远跑得越快：速度在 0.65~1.80 倍之间平滑变化，镜像框下沿有实时倍率与速度条",
            "撞到别人的身体就死；正面撞头时长的活、短的被吞；侧着撞上别人的头 → 撞人的一方死",
            "越长越慢：大蛇靠身体封路，小蛇更灵活",
            "单局 2 分钟：时间到立刻结算，按结束瞬间的长度排名，第 1 名胜；复活途中长度记 0，最后一秒要保住蛇",
            "结算时 8 条小蛇横向排开按长度向上生长，超过屏幕后镜头随最高者升高，可点「跳过演出」直接看结果",
            "AI 每局随机分配风格：冒险 / 畏强 / 贪吃 / 好斗 / 稳健，也会偶尔走神失误（头顶冒黄色问号）；只吃豆子基本拿不到第一",
            "地图 3×3 共 9 屏，死后 3 秒复活，尸体化作食物",
            "场上有两种全场都能拾取的道具：加速（速度 ×1.65，5 秒）与磁铁（吸附 300px 内食物，10 秒）"
        };

        /// <summary>标题页底部三行 fineprint。</summary>
        public static readonly string[] Fineprint =
        {
            "需要允许摄像头权限 · 建议站在离镜头 2 米左右、上半身完整入镜",
            "等不到摄像头？用遥控器点「重新尝试」，并检查电视上的摄像头是否接好",
            "姿态模型随应用本地自带 · 体感日志开局后在「设置 / 调试」里导出"
        };

        /// <summary>标题页底部按键提示（遥控器：方向键移动焦点 / OK 确认 / 菜单设置 / 返回取消）。</summary>
        public static readonly string[] TitlePadKeys = { "OK", "← ↑ ↓ →", "菜单", "返回" };

        /// <summary>标题页底部按键提示的说明。</summary>
        public static readonly string[] TitlePadLabels = { "确认 / 开始", "移动焦点", "设置", "暂停 / 取消" };

        // ---- 状态 ----
        /// <summary>HudPhase → 右上角状态文案（六个基态 + 暂停 / 键盘模式）。</summary>
        public static string Status(HudPhase phase)
        {
            switch (phase)
            {
                case HudPhase.Booting: return "正在启动";
                case HudPhase.CameraReady: return "摄像头已连上";
                case HudPhase.Playing: return "游戏中";
                case HudPhase.Finished: return "本局结束";
                case HudPhase.Cancelled: return "已取消";
                case HudPhase.Paused: return "已暂停";
                case HudPhase.Keyboard: return "开发键盘";
                default: return "待启动";
            }
        }

        // ---- 启动六步 ----
        /// <summary>六步进度文案（①~⑥；Tuanjie 走 SDK 原生运行时，没有 WASM 那一步的措辞）。</summary>
        public static readonly string[] BootStep =
        {
            "① 正在请求摄像头权限… 系统若弹出提示，请点「允许」",
            "② 摄像头已连上，正在准备姿态模型（本地包优先，无需外网）…",
            "③ 加载识别库",
            "④ 初始化运行时（原生，无需下载 / 编译）",
            "⑤ 创建姿态模型（GPU 加速 / CPU）",
            "⑥ 初始化姿态识别"
        };

        /// <summary>六步的短名（诊断区 / 日志用）。</summary>
        public static readonly string[] BootStageName =
        {
            "请求摄像头权限", "准备姿态模型", "加载识别库", "编译运行时", "创建姿态模型", "初始化姿态识别"
        };

        /// <summary>
        /// ⑥「初始化姿态识别」的等待上限（秒）。与 <c>BootFlow.InitTrackingTimeoutSec</c> 同值 ——
        /// UI 只做展示（「还有 N 秒」/ 超时后由 Boot 出失败卡片 +「重新尝试」），真正判超时的是 Boot。
        /// 10s 而不是 70s：这一步等的是「人站进画面」，让玩家盯 70 秒只会以为游戏卡死。
        /// </summary>
        public const float InitTrackingTimeoutSec = 10f;

        /// <summary>启动看门狗的硬超时（秒，与 GameConfig.Boot 同值；UI 只做展示）。</summary>
        public static readonly float[] BootTimeout =
        {
            20f, 70f, 20f, 30f, 25f, InitTrackingTimeoutSec
        };

        /// <summary>阶段序号（1~6）→ 六步文案；越界返回空串。</summary>
        public static string BootStepText(int stage)
        {
            if (stage < 1 || stage > BootStep.Length) return string.Empty;
            return BootStep[stage - 1];
        }

        /// <summary>阶段序号 → 短名。</summary>
        public static string BootStageText(int stage)
        {
            if (stage < 1 || stage > BootStageName.Length) return string.Empty;
            return BootStageName[stage - 1];
        }

        /// <summary>
        /// 「已等待 N 秒」后缀：等待超过 2 秒才追加（GDD 3.12-I：超过 2 秒后追加，让玩家知道系统没死）。
        /// 0 / 1 秒返回空串，2 秒起返回「 · 已等待 2 秒」。
        /// </summary>
        public static string WaitSuffix(float waitedSec)
        {
            if (waitedSec < 2f || float.IsNaN(waitedSec)) return string.Empty;
            return " · 已等待 " + UiFormat.WaitSeconds(waitedSec) + " 秒";
        }

        /// <summary>六步里当前这一步的完整提示 = 步骤文案 + 「已等待 N 秒」。</summary>
        public static string BootProgress(int stage, float waitedSec)
        {
            return BootStepText(stage) + WaitSuffix(waitedSec);
        }

        /// <summary>
        /// ⑥ 等待期间的完整提示：讲清「在等什么 / 还剩多少秒 / 超时后会怎样」。
        /// 只有 ⑥ 需要这句话 —— ①② 在等 SDK 回调（玩家做不了什么），⑥ 是真的需要人站进画面；
        /// 以前这一行只有「已等待 N 秒」，玩家不知道自己在等什么，也不知道再等下去会失败。
        /// </summary>
        public static string WaitTrackingHint(float waitedSec)
        {
            float left = InitTrackingTimeoutSec - waitedSec;
            if (left < 0f) left = 0f;
            return BootStepText(6) + " · 请站到离镜头 2 米左右、上半身完整入镜 · 还有 "
                + UiFormat.WaitSeconds(left) + " 秒（超时会显示失败原因 +「重新尝试」）";
        }

        // ---- 诊断 ----
        /// <summary>圆心刻度 → 人话。</summary>
        public static string CenterTLabel(float t)
        {
            if (float.IsNaN(t)) return "-";
            if (t <= 0.08f) return "脖子";
            if (t < 0.45f) return "胸口";
            if (t < 0.62f) return "躯干正中（旧版）";
            if (t < 0.85f) return "上腹";
            return "腰";
        }

        /// <summary>AI 难度 → 人话档位（与 main.js 的 aiLabel 一致）。</summary>
        public static string AiLevelLabel(float level)
        {
            if (level >= 0.98f) return "原版满强度";
            if (level >= 0.80f) return "精明";
            if (level >= 0.60f) return "较强";
            if (level >= 0.35f) return "普通";
            if (level >= 0.15f) return "悠闲";
            return "菜鸟";
        }

        /// <summary>控制手模式 → 中文。</summary>
        public static string HandLabel(string hand)
        {
            if (string.IsNullOrEmpty(hand)) return "-";
            if (hand == "left") return "左手";
            if (hand == "right") return "右手";
            return "自动（画面右侧）";
        }

        /// <summary>输入来源字符串（sdk / keyboard / scripted）→ 中文。</summary>
        public static string SourceLabel(string source)
        {
            if (string.IsNullOrEmpty(source)) return "未启动";
            if (source == "sdk") return "SDK 骨骼";
            if (source == "keyboard") return "键盘兜底";
            if (source == "scripted") return "脚本回放";
            return "未启动";
        }

        /// <summary>PoseDebug.Reason 的稳定字符串 → 镜像框里给玩家看的一句话。</summary>
        public static string PoseReason(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return "未识别到人体";
            switch (reason)
            {
                case "no-pose": return "未检测到人体";
                case "low-shoulder": return "肩部不可见";
                case "low-arm": return "手臂不可见";
                case "one-person": return "这一侧没人";
                case "infer-error": return "识别异常，本帧已跳过";
                case "sdk-no-frame": return "等待 SDK 骨骼帧";
                case "sdk-unavailable": return "SDK 未就绪";
                case "sdk-no-handle": return "拿不到骨骼句柄";
                case "keyboard-unavailable": return "键盘不可用";
                default: return "未识别到人体";
            }
        }

        // ---- 局内 ----
        /// <summary>抬头带中央倒计时上方的小字（唯一还显示的倒计时标签）。</summary>
        public const string TimeKey = "剩余";

        // 下面三条是「卡头名次行」时代的文案：2026-11-30 第七轮起**抬头带只留超大数字**
        // （「3 / 8」），标签与小字一个都不显示，节点也不再建。常量保留给离线断言（tools/ui-seat-assert）——
        // 界面上再也搜不到这三个串，正是本轮验收项之一。
        public const string MyRankKey = "我的名次";
        public const string RankTotalSuffix = "共 8 位玩家";
        /// <summary>（已废弃）双人时右半屏的名次标题。</summary>
        public const string SecondRankKey = "玩家2 名次";
        public const string BuffBoost = "加速";
        public const string BuffMagnet = "磁铁";
        public const string InfoKicker = "OPTIONS / 局内信息";
        public const string InfoTitle = "设置与本局数据";
        public const string InfoLength = "长度";
        public const string InfoKills = "吞并";
        public const string InfoBest = "最长";
        public const string InfoBuffNone = "道具 · 无";
        public const string InfoBuffPrefix = "道具 · ";
        public const string LeaderboardHead = "本局排名 · 按长度";
        public const string MinimapHead = "3×3 地图";
        public const string RaiseReady = "举手准备";
        public const string CameraNotReady = "摄像头未就绪";
        public const string MirrorLabel = "右手 = 方向 · 远近 = 速度";
        public const string LiveTag = "LIVE";
        /// <summary>
        /// 取景框左上角的座位角标（参考图写法：`1P` / `2P`，两三个字符，26×16 的小角标里放得下）。
        /// 面向玩家的座位称谓仍是「玩家1 / 玩家2」（<see cref="SeatLabel"/>），这里只是**镜头角标**的缩写，
        /// 与参考图一致；单人也显示 1P（本轮口径：框内保留 1P 角标）。
        /// </summary>
        public const string CamTag1P = "1P";

        /// <summary>双人时右框那个角标。</summary>
        public const string CamTag2P = "2P";
        /// <summary>座位徽标（面向玩家）：玩家1 = 「玩家1」（HUD 镜头框 / 准备卡 / 选角角标 / 成绩牌共用）。</summary>
        public const string Player1Tag = "玩家1";
        /// <summary>座位徽标（面向玩家）：玩家2 = 「玩家2」。</summary>
        public const string Player2Tag = "玩家2";

        /// <summary>
        /// 座位号 → 面向玩家的座位称谓（0 → 「玩家1」、1 → 「玩家2」）。
        /// 全工程**只在这里**把座位号变成人话，其它 UI 一律调它，避免再出现 1P / 2P / P1 / P2 混用。
        /// </summary>
        public static string SeatLabel(int seat)
        {
            return seat >= 1 ? Player2Tag : Player1Tag;
        }

        public const string DeathLabel = "复活中";
        public const string FrozenLabel = "待命";
        // 局内底部按键提示条（那一整条底板 + 键帽 + 文案）已按产品要求**彻底删除**：
        // 文案常量、键位数组与 HudView 里的建条代码一起删，不留空节点、不留透明占位。

        // ---- 暂停 ----
        /// <summary>暂停层「继续游戏」。</summary>
        public const string PauseResume = "继续游戏";

        /// <summary>暂停层「设置」。</summary>
        public const string PauseSettings = "设置";

        /// <summary>暂停层「返回主界面」（结束本局 → 回标题页；下一局是全新会话）。</summary>
        public const string PauseLeave = "返回主界面";

        /// <summary>暂停卡副标题：继续。</summary>
        public const string PauseResumeSub = "回到战场";

        /// <summary>暂停卡副标题：设置。</summary>
        public const string PauseSettingsSub = "调参 / 诊断";

        /// <summary>暂停卡副标题：返回主界面。</summary>
        public const string PauseLeaveSub = "结束本局";

        /// <summary>暂停层提示行。</summary>
        public const string PauseTip = "OK / 返回继续 · 「返回主界面」会结束本局";

        // ---- 准备（等举手）：参照 1024 的 FindPlayerForm 信息层级 ----
        /// <summary>准备层大标题。</summary>
        public const string ReadyTitle = "准备开始";

        /// <summary>
        /// 准备层副标题（怎么算准备完成）。数值与 GameConfig.Pose.RaiseHoldSec 一致（1.5s）；
        /// 准备层实际显示的是 ReadyLayer.ReadySubtitleText()（按常量现拼，改常量文案自动变），
        /// 这里保留一份同值文案给将来的别处引用。
        /// </summary>
        public const string ReadySubtitle = "站到画面中间 · 举起一只手保持 1.5 秒即开局";

        /// <summary>准备层底部提示行（锁定 / 丢骨骼的反馈会覆盖它）。</summary>
        public const string ReadyHint = "按返回键可暂停 · 每名玩家各举一只手";

        /// <summary>卡片状态：还没识别到人。</summary>
        public const string ReadyWaiting = "请站进画面";

        /// <summary>卡片状态：识别到人，还没锁定骨骼。</summary>
        public const string ReadyLocking = "正在锁定…";

        /// <summary>卡片状态：已锁定，等举手。</summary>
        public const string ReadyLocked = "已锁定，请举手";

        /// <summary>卡片状态：举手计时已满。</summary>
        public const string ReadyDone = "准备完成";

        /// <summary>「已就绪」标签。</summary>
        public const string ReadyTag = "已就绪";

        /// <summary>准备状态文案（等待 → 锁定 → 已锁定 → 准备完成；与原作 WaitingPlayers / RaiseHand / Ready 同一信息层级）。</summary>
        public static string ReadyState(bool seen, bool bound, bool ready)
        {
            if (ready) return ReadyDone;
            if (!seen) return ReadyWaiting;
            if (!bound) return ReadyLocking;
            return ReadyLocked;
        }

        /// <summary>准备层大标题：按人数显示「模式 单人 / 模式 双人」（UI-v2 第 3/4 屏口径）。</summary>
        public static string ReadyModeTitle(int playerCount)
        {
            return playerCount >= 2 ? "模式 双人" : "模式 单人";
        }

        // ---- 选择模式（主页「任意键」之后的第一屏；原「选择人数」页合并进来的那一屏） ----
        /// <summary>选模式页大标题。</summary>
        public const string ModeTitle = "选择模式";

        /// <summary>选模式页副标题（一句话说清操作：左右选模式、OK 之后在卡上选人数）。</summary>
        public const string ModeSub = "左右选模式 · OK 后在卡上选人数";

        /// <summary>
        /// 「普通模式」卡标题 = **现在包内的规则**（2 分钟限时 + AI 现有强度）。
        /// </summary>
        public const string ModeNormalTitle = "普通模式";

        /// <summary>「普通模式」卡的一行说明（与现有规则逐条对得上，改规则时这句要跟着改）。</summary>
        public const string ModeNormalSub = "2 分钟限时 · AI 现有强度";

        /// <summary>
        /// 「大魔王模式」卡标题 = **原「竞技模式」改名后的正式叫法**（用户口径：竞技模式改名为大魔王模式）。
        /// </summary>
        public const string ModeDemonTitle = "大魔王模式";

        /// <summary>
        /// 「大魔王模式」卡副标题的**旧文案（已废弃，不再被任何界面读取）**：原文写的是「AI 更强 · 越打越难」，
        /// 但那套规则从没实现过。现在卡上写的是**真实的段位进度**（<see cref="DemonCardProgress"/>：
        /// `荧纹 1234 / 1500`），常量保留只为不打断外部引用 / 历史文档对照。
        /// </summary>
        public const string ModeDemonSubLegacy = "AI 更强 · 越打越难";

        /// <summary>人数选择器左箭头。</summary>
        public const string ModeCountPrev = "◀";

        /// <summary>人数选择器右箭头。</summary>
        public const string ModeCountNext = "▶";

        /// <summary>人数读数：1 人。</summary>
        public const string ModeCountOne = "1 人";

        /// <summary>人数读数：2 人。</summary>
        public const string ModeCountTwo = "2 人";

        /// <summary>Choose 态底部提示（返回键的去处：回主页）。</summary>
        public const string ModeBackHint = "返回键 → 回主页";

        /// <summary>准备页返回后落在 Choose 态时的一行提示。</summary>
        public const string ModeBackFromReadyHint = "已返回「选择模式」：重新选模式 / 人数即可再进准备（举手进度已清零）";

        // ---- 选角（UI-v2 第 8 屏，准备完成之后弹出） ----
        /// <summary>选角屏标题。</summary>
        public const string SelectTitle = "选择角色";

        /// <summary>选角屏副标题（= 用户口径逐字）。</summary>
        public const string SelectSubtitle = "准备完成后弹出 · 双人共用同一表格 · 右手腕点位各控一个光标";

        /// <summary>选角屏「开始游戏」按钮。</summary>
        public const string SelectStart = "开始游戏";

        /// <summary>开始按钮上方的提示（两人都确定后可用）。</summary>
        public const string SelectStartNote = "两位都确定后可用";

        /// <summary>状态区标题。</summary>
        public const string SelectStatusTitle = "状态";

        /// <summary>图例标题。</summary>
        public const string SelectLegendTitle = "操作图例";

        /// <summary>图例第 1 行。</summary>
        public const string SelectLegendMove = "移动手腕 → 移动光标";

        /// <summary>图例第 2 行。</summary>
        public const string SelectLegendFist = "握拳 → 确定选择";

        /// <summary>图例右侧规则：双人各选。</summary>
        public const string SelectRule1 = "双人：两人各自选择";

        /// <summary>图例右侧规则：都确定后开始。</summary>
        public const string SelectRule2 = "都确定后开始游戏";

        /// <summary>图例右侧规则：勾选角标说明（面向玩家的座位称谓 = 玩家1 / 玩家2）。</summary>
        public const string SelectRule3 = "√ 角标 = 已确定（玩家1 绿 / 玩家2 橙）";

        /// <summary>状态行：已选（玩家, 角色名）。</summary>
        public static string SelectPicked(int player, string name)
        {
            return SeatLabel(player) + " 已选：" + name + " √";
        }

        /// <summary>状态行：选择中。</summary>
        public static string SelectChoosing(int player)
        {
            return SeatLabel(player) + " 选择中…";
        }

        /// <summary>状态行：单人模式提示。</summary>
        public const string SelectSoloNote = "单人模式：只有玩家1 一个光标";

        /// <summary>开始按钮状态行：禁用原因 / 可用提示。</summary>
        public static string SelectStartState(int players, bool p1, bool p2)
        {
            if (players < 2) return p1 ? Player1Tag + " 已确定 → 可开始" : "当前：" + Player1Tag + " 未确定 → 禁用";
            if (p1 && p2) return "两位都确定 → 可开始";
            if (!p1 && !p2) return "当前：" + Player1Tag + " / " + Player2Tag + " 都未确定 → 禁用";
            return !p1 ? "当前：" + Player1Tag + " 未确定 → 禁用" : "当前：" + Player2Tag + " 未确定 → 禁用";
        }

        /// <summary>返回键提示（选角页左下角）。</summary>
        public const string SelectBackHint = "返回键 → 回准备（已选保留）";

        // ---- 结算 ----
        // 2026-11-27（用户口径「结算界面左上角这个框和文本删除，无意义」）：左上角那组节点整组删除，
        // 它专用的文案 key —— ResultWin（「第 1 名 · 本局获胜！」）/ ResultFallback（「本局结束」）/
        // ResultBestPrefix / ResultBestSuffix / ResultHistoryPrefix（统计行的那三段）—— 一并删除，不留死 key。
        public const string SkipStage = "跳过演出 ›";
        public const string NextRound = "再来一局";
        public const string NextRoundWait = "蛇还在长…";

        /// <summary>
        /// 结算页「返回主界面」：与暂停层同一个出口（结束本局 → 回标题页；下一局是全新会话）。
        /// 单独给结算页一个常量而不是复用 <see cref="PauseLeave"/>：两处文案今天相同，
        /// 但一个是"暂停里退出"、一个是"结算后退出"，将来说不定要分开改。
        /// </summary>
        public const string ResultLeave = "返回主界面";

        /// <summary>
        /// 结算页提示行：按钮与体感两条路径一起说。举手 = 结算页出现 1 秒后保持举手约 1.5 秒
        /// （判据是开局的 PoseDebug.RaiseConfirmed，即连续举手 ≥ Pose.RaiseHoldSec = 1.5s）。
        /// </summary>
        public const string ResultHint = "按 OK 或 举手 1.5 秒";

        // ---- 大魔王模式（计分 / 段位 / 模式卡进度） ----
        /// <summary>结算页大魔王一行的前缀（后面接「+37 · 荧纹 1234 → 1271」）。</summary>
        public const string DemonPrefix = "大魔王 ";

        /// <summary>不计分局（双人同屏 / 普通模式）的整行文案：不出现任何分数与段位。</summary>
        public const string DemonNoScore = "大魔王 · 本局不计分";

        /// <summary>结算页「大魔王」一行：**时长不足**（有效时长 &lt; 本局时长一半）时的写法（不是笼统的「不计分」）。</summary>
        public const string DemonNoScoreTimeShort = "大魔王 · 本局不计分（时长不足）";

        /// <summary>保底生效时的整行文案：**不显示被夹掉的负数**。</summary>
        public const string DemonFloored = "大魔王 ±0 · 已保底";

        /// <summary>晋级时标题的前缀（后面接段位名，例如「晋级 · 流霓」）。</summary>
        public const string DemonPromotePrefix = "晋级 · ";

        /// <summary>分数 → 分数的箭头（结算页那一段「1234 → 1271」）。</summary>
        public const string DemonArrow = " → ";

        /// <summary>
        /// 结算页的「大魔王」一行（计分口径唯一实现）：
        ///   · 计分局：<c>大魔王 +37 · 荧纹 1234 → 1271</c>（段位取**结算前**的段位；晋级时段位变化由标题表达）；
        ///   · 保底生效：<c>大魔王 ±0 · 已保底</c>（被夹掉的负数不显示）；
        ///   · 双人 / 普通模式：<c>大魔王 · 本局不计分</c>；
        ///   · 时长不足（打不满一半）：<c>大魔王 · 本局不计分（时长不足）</c>。
        /// 只展示**玩家**的段位，AI 没有段位。
        /// </summary>
        public static string DemonLine(DemonRoundScore score)
        {
            if (score == null) return DemonNoScore;
            if (!score.Scored) return score.TimeShort ? DemonNoScoreTimeShort : DemonNoScore;
            if (score.FloorApplied) return DemonFloored;
            return DemonPrefix + SignedInt(score.Delta) + " · " + DemonTier.NameOf(score.TierBefore) + " "
                + UiFormat.Int(score.PointsBefore) + DemonArrow + UiFormat.Int(score.PointsAfter);
        }

        /// <summary>晋级时的结算页标题（替换「第 N 名」）：<c>晋级 · 流霓</c>。</summary>
        public static string DemonPromoteTitle(DemonRoundScore score)
        {
            if (score == null) return string.Empty;
            return DemonPromotePrefix + DemonTier.NameOf(score.TierAfter);
        }

        /// <summary>
        /// 选模式页「大魔王模式」卡的副标题 = 当前段位进度：<c>荧纹 1234 / 1500</c>（微光段：<c>微光 0 / 500</c>）；
        /// 已经在最高段（天穹）时没有下一段，只写 <c>天穹 18000</c>。
        /// </summary>
        public static string DemonCardProgress(DemonProfile profile)
        {
            int points = profile != null && profile.Points > 0 ? profile.Points : 0;
            int tier = profile != null ? profile.Tier : DemonTier.OfPoints(points);
            int next = DemonTier.NextThresholdOf(tier);
            string head = DemonTier.NameOf(tier) + " " + UiFormat.Int(points);
            if (next <= 0) return head;
            return head + " / " + UiFormat.Int(next);
        }

        // ---- 大魔王积分面板（结算页之上的弹出层；内容口径 = 用户 2026-11-26 明确的那一份） ----

        /// <summary>面板标题。</summary>
        public const string DemonPanelTitle = "大魔王积分";

        /// <summary>面板底部唯一按钮（OK = 关闭面板回结算页）。</summary>
        public const string DemonPanelOk = "确定";

        /// <summary>面板右上角的关闭提示（返回键也能关）。</summary>
        public const string DemonPanelBackHint = "返回键关闭";

        /// <summary>满级（烛龙）已经封顶 50 星时，进度条右侧的读数。</summary>
        public const string DemonPanelStarFull = "已满星 50 / 50";

        /// <summary>满级提示（面板底部一行）：<c>已达最高段位 · 每 1000 分一颗星（上限 50）</c>。</summary>
        public const string DemonPanelFullHint = "已达最高段位 · 每 1000 分一颗星（上限 50）";

        /// <summary>本局不计分（双人 / 普通 / 时长不足）时「本局得分」那一行的读数。</summary>
        public const string DemonPanelNoScore = "本局 不计分";

        /// <summary>晋级时面板上的绿字提示（<c>晋级 · 流霓</c>）。</summary>
        public static string DemonPanelPromote(string tierName)
        {
            return DemonPromotePrefix + (string.IsNullOrEmpty(tierName) ? DemonTierName(0) : tierName);
        }

        /// <summary>段位名兜底（Core 的段位表永远有值，这里只防 null）。</summary>
        private static string DemonTierName(int tier)
        {
            return DemonTier.NameOf(tier);
        }

        /// <summary>「当前段位名 + 分数」一行：<c>荧纹 1271</c>。</summary>
        public static string DemonPanelTierLine(int tier, int points)
        {
            return DemonTier.NameOf(tier) + " " + UiFormat.Int(points >= 0 ? points : 0);
        }

        /// <summary>
        /// 进度条读数：普通段 <c>1271 / 1500</c>；满级（烛龙）改成「距下一颗星」的读数
        /// <c>距下一颗星 400 / 1000</c>，封顶 50 星写 <c>已满星 50 / 50</c>（星级规则见 <see cref="DemonScore.Stars"/>）。
        /// </summary>
        public static string DemonPanelProgress(int tier, int points)
        {
            int next = DemonTier.NextThresholdOf(tier);
            if (next <= 0) return DemonPanelStarProgress(points);
            return UiFormat.Int(points >= 0 ? points : 0) + " / " + UiFormat.Int(next);
        }

        /// <summary>满级读数：<c>距下一颗星 400 / 1000</c>；已封顶 50 星写 <c>已满星 50 / 50</c>。</summary>
        public static string DemonPanelStarProgress(int points)
        {
            if (DemonScore.Stars(points) >= DemonScore.StarMax) return DemonPanelStarFull;
            return "距下一颗星 " + UiFormat.Int(DemonScore.StarProgress(points)) + " / " + UiFormat.Int(DemonScore.StarStep);
        }

        /// <summary>星数文本（面板日志 / 截图取证用）：<c>3 星</c>。</summary>
        public static string DemonPanelStarCount(int stars)
        {
            return UiFormat.Int(stars > 0 ? stars : 0) + " 星";
        }

        /// <summary>本局得分一行：<c>本局 +37</c>（0 分写「本局 0」，不计分写「本局 不计分」）。</summary>
        public static string DemonPanelThisRound(int delta, bool scored)
        {
            if (!scored) return DemonPanelNoScore;
            return "本局 " + SignedInt(delta);
        }

        /// <summary>连胜 / 总场次一行：<c>连胜 3 · 已打 47 局</c>。</summary>
        public static string DemonPanelStreak(int streak, int games)
        {
            int s = streak > 0 ? streak : 0;
            int g = games > 0 ? games : 0;
            return "连胜 " + UiFormat.Int(s) + " · 已打 " + UiFormat.Int(g) + " 局";
        }

        /// <summary>
        /// 段位内进度 0~1（进度条填充）：<c>(分数 − 本段准入线) / (下一段准入线 − 本段准入线)</c>。
        /// 满级（烛龙，没有下一段）改成「下一颗星」的进度 <c>StarProgress / 1000</c>；
        /// 脏数据（下一段 &lt;= 本段）按 1 处理，绝不出现负宽度。
        /// </summary>
        public static float DemonPanelProgress01(int tier, int points)
        {
            int thr = DemonTier.ThresholdOf(tier);
            int next = DemonTier.NextThresholdOf(tier);
            if (next <= 0) return (float)DemonScore.StarProgress(points) / (float)DemonScore.StarStep;
            if (next <= thr) return 1f;
            int p = points < 0 ? 0 : points;
            if (p <= thr) return 0f;
            if (p >= next) return 1f;
            return (float)(p - thr) / (float)(next - thr);
        }

        /// <summary>带符号整数（正数带 +，负数带 -，0 不带符号）—— 结算页「大魔王 +37 / -35」的唯一写法。</summary>
        public static string SignedInt(int value)
        {
            if (value > 0) return "+" + UiFormat.Int(value);
            if (value < 0) return "-" + UiFormat.Int(-value);
            return UiFormat.Int(0);
        }

        // ---- 身份 UI（准备页头像框 / 选模式页「角色段位」/ 角色段位榜 / 双人两行结算） ----
        //
        // 口径（用户 2026-11-26）：平台「角色」= 账号下的玩家档案（Core/IdentityService 的 RoleRef），
        // **不是**本工程里「角色 = 皮肤」的那个角色；文案一律写「角色段位」，不写「皮肤段位」。

        /// <summary>选模式页「角色段位」按钮上的字，同时是角色段位榜的标题。</summary>
        public const string RoleTierTitle = "角色段位";

        /// <summary>选模式页那颗正式按钮的文字（与标题同一份口径）。</summary>
        public const string RoleTierButton = "角色段位";

        /// <summary>角色段位榜底部「返回」（该屏唯一可聚焦控件）。</summary>
        public const string RoleTierBack = "返回";

        /// <summary>角色段位榜的空态：账号无角色 / 未登录（游客）时居中显示。</summary>
        public const string RoleTierEmpty = "当前为游客，无角色档案";

        /// <summary>角色段位榜的副标题（说明排序与只读）。</summary>
        public const string RoleTierSub = "按段位从高到低 · 同段位按分数 · 只读（选角在准备页头像框）";

        /// <summary>角色段位榜行数超出可视区时的脚注（后面接剩余个数）。</summary>
        public const string RoleTierMorePrefix = "还有 ";

        /// <summary>角色段位榜行数超出可视区时的脚注后缀。</summary>
        public const string RoleTierMoreSuffix = " 个角色未显示（滚动版后续再做）";

        /// <summary>准备页头像框右下角的游客角标（16px、深底浅字，必须一眼可见）。</summary>
        public const string ReadyGuestBadge = "游客";

        /// <summary>准备页头像框「身份未解析」时的中性占位字符（灰底 + 这一笔，绝不复用上一人的头像）。</summary>
        public const string ReadyUnresolved = "—";

        /// <summary>角色段位榜一行的分数读数：<c>1234 分</c>。</summary>
        public static string RoleTierPoints(int points)
        {
            return UiFormat.Int(points >= 0 ? points : 0) + " 分";
        }

        /// <summary>满级星级：<c>7★</c>（压缩规则仍是 DemonScore 的 5 星 = 1 高级形象，这里只取文字形式）。</summary>
        public static string RoleTierStars(int stars)
        {
            return UiFormat.Int(stars > 0 ? stars : 0) + "★";
        }

        /// <summary>
        /// 准备页头像框按 OK 之后的一行回话（选角是**异步外部页**，请求受理 ≠ 已绑定）。
        /// 座位称谓走 <see cref="SeatLabel"/>（玩家1 / 玩家2）。
        /// </summary>
        public static string ReadyRoleHint(int seat, bool accepted)
        {
            string who = SeatLabel(seat);
            if (accepted)
            {
                return who + " 选角请求已发出：在平台选角页选好角色，回来自动刷新头像（不改当前身份直到选中）";
            }
            return who + " 选角请求未受理（编辑器没有平台选角页 / 未登录）—— 保持当前身份";
        }

        /// <summary>双人积分弹层的座位标题，角色名沿用座位绑定，游客走统一兜底。</summary>
        public static string DemonSeatIdentity(int seat, string name)
        {
            return SeatLabel(seat) + " " + (string.IsNullOrEmpty(name) ? ReadyGuestBadge : name);
        }

        /// <summary>双人积分弹层的该座成绩，沿用 Core 快照；不把名字与数字挤在同一行。</summary>
        public static string DemonSeatDetail(DemonRoundScore score)
        {
            if (score == null || !score.Scored)
                return score != null && score.TimeShort ? "本局不计分（时长不足）" : "本局不计分";

            string delta = (score.DeltaApplied > 0 ? "+" : string.Empty) + UiFormat.Int(score.DeltaApplied);
            return delta + " · " + UiFormat.Int(score.PointsBefore > 0 ? score.PointsBefore : 0)
                + DemonArrow + UiFormat.Int(score.PointsAfter > 0 ? score.PointsAfter : 0)
                + "（" + DemonTier.NameOf(score.TierAfter) + "）";
        }

        /// <summary>
        /// 结算页右上角段位摘要里的一段：<c>玩家1 +130 · 赤链蛇</c>；不计分写 <c>玩家2 · 不计分</c>。
        /// 双人局两段各占一行（见 ResultScreen 的双行胶囊）。
        /// </summary>
        public static string DemonSeatSummary(int seat, DemonRoundScore score)
        {
            string who = SeatLabel(seat);
            if (score == null || !score.Scored) return who + " · 不计分";
            return who + " " + SignedInt(score.DeltaApplied) + " · " + DemonTier.NameOf(score.TierAfter);
        }

        /// <summary>名字缺失时的兜底（结算成绩牌与蛇头名次牌共用；不能留空，否则那一格看起来像「没名字」）。</summary>
        public const string ResultNoName = "玩家";

        /// <summary>
        /// 名字超出可用宽度时截断并补「…」（ASCII 按 0.56 个字宽、中文按 1 个字宽估算）。
        /// 返回串保证非空：宁可显示「A…」，也不能让这一格的名字整个消失。
        /// </summary>
        public static string FitName(string name, float maxWidth, int fontSize)
        {
            if (string.IsNullOrEmpty(name)) return ResultNoName;
            if (maxWidth <= 0f || fontSize <= 0) return name;
            if (NameWidth(name, fontSize) <= maxWidth) return name;

            float budget = maxWidth - fontSize * 0.72f;   // 给「…」留位置
            float used = 0f;
            int n = 0;
            for (int i = 0; i < name.Length; i++)
            {
                float cw = NameCharWidth(name[i], fontSize);
                if (used + cw > budget) break;
                used += cw;
                n++;
            }
            if (n <= 0) n = 1;
            if (n >= name.Length) n = name.Length - 1;
            return name.Substring(0, n) + "…";
        }

        private static float NameCharWidth(char c, int fontSize)
        {
            if (c == '·' || c == '…') return fontSize * 0.72f;
            if (c < 128) return fontSize * (c == ' ' ? 0.32f : 0.56f);
            return fontSize;
        }

        private static float NameWidth(string s, int fontSize)
        {
            float w = 0f;
            for (int i = 0; i < s.Length; i++) w += NameCharWidth(s[i], fontSize);
            return w;
        }
    }
}
