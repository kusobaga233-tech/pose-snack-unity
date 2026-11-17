using System;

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
        Unknown = 6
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

        /// <summary>标题页「角色」步进器的前缀（后面接角色名，例如「角色：熬夜熊猫」）。</summary>
        public const string SkinLabelPrefix = "角色：";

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

        /// <summary>启动看门狗的硬超时（秒，与 GameConfig.Boot 同值；UI 只做展示）。</summary>
        public static readonly float[] BootTimeout =
        {
            20f, 70f, 20f, 30f, 25f, 70f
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
        public const string TimeKey = "剩余";
        public const string MyRankKey = "我的名次";
        public const string RankTotalSuffix = "共 8 位玩家";
        public const string SecondRankKey = "2P 名次";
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
        public const string Player1Tag = "1P";
        public const string Player2Tag = "2P";
        public const string DeathLabel = "复活中";
        public const string FrozenLabel = "待命";
        public const string PadMove = "移动";
        public const string PadStart = "开始 / 重开";
        public const string PadSettings = "设置";
        public const string PadPause = "暂停";

        /// <summary>底部提示条：键位 + 说明（单人；全是遥控器 / 体感，没有键盘）。</summary>
        public static readonly string[] PadKeysSingle = { "体感", "举手", "返回", "菜单" };
        public static readonly string[] PadLabelsSingle = { "转手腕控方向", "开局", "暂停", "设置" };

        /// <summary>底部提示条（双人：两条蛇各认自己的半边画面）。</summary>
        public static readonly string[] PadKeysSplit = { "体感", "举手", "返回", "菜单" };
        public static readonly string[] PadLabelsSplit = { "1P / 2P 各控一条", "开局", "暂停", "设置" };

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

        /// <summary>准备层副标题（怎么算准备完成）。</summary>
        public const string ReadySubtitle = "站到画面中间 · 举起一只手保持 1 秒即开局";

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

        // ---- 结算 ----
        public const string ResultWin = "第 1 名 · 本局获胜！";
        public const string ResultFallback = "本局结束";
        public const string SkipStage = "跳过演出 ›";
        public const string NextRound = "再来一局";
        public const string NextRoundWait = "蛇还在长…";

        /// <summary>
        /// 结算页「返回主界面」：与暂停层同一个出口（结束本局 → 回标题页；下一局是全新会话）。
        /// 单独给结算页一个常量而不是复用 <see cref="PauseLeave"/>：两处文案今天相同，
        /// 但一个是"暂停里退出"、一个是"结算后退出"，将来说不定要分开改。
        /// </summary>
        public const string ResultLeave = "返回主界面";

        public const string ResultHint = "按 OK 或 举手";
        public const string ResultBestPrefix = "最长 ";
        public const string ResultBestSuffix = " 节";
        public const string ResultHistoryPrefix = " · 历史最佳 ";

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
