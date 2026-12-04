using System.Collections.Generic;
using UnityEngine;

namespace PoseSnake.UI
{
    /// <summary>
    /// UI 图像素材的唯一入口：`Resources/UI/*.png` → <see cref="Sprite"/>，一次加载、永久缓存。
    /// 玩法职责：
    ///   · **图集优先**：UI-v2 的小图（面板 / 按钮 / 牌 / 格底 / 图标 / 头像）已经打进
    ///     `Resources/UI/ui-atlas.png`（2048²，1:1 贴入、无缩放）。每张 sprite 由清单
    ///     `ui-atlas.json` 里的 **rect / pivot / border** 用 `Sprite.Create` 现场拼出来 ——
    ///     **只有被真正取用的那张才建**（懒加载），不会开机就建几十个 sprite；
    ///     `border` 原样带进去，所以 `Image.Type.Sliced` 的九宫格照旧生效（圆角不拉、内框线不重复）。
    ///   · **单图回退**：图集纹理 / 清单任何一个加载失败、或清单尺寸和纹理对不上，整层自动退回
    ///     逐张 `Resources.Load`（和换皮前一模一样的路径），界面**永远不会白**。
    ///   · **程序化图集**（第二步）：UiKit 原来用 `new Texture2D` 现场生成的 7 张
    ///     `ui_white` / `ui_circle` / `ui_round_*` / `ui_edge_fade_*` 已经烘进
    ///     `Resources/UI/ui-proc-atlas.png`（512²，19 条清单）。取用入口是 <see cref="Proc"/> /
    ///     <see cref="ProcRound"/> / <see cref="ProcEdgeFade"/>，命中后 UiKit 不再建贴图；
    ///     **九宫格 border 原样来自清单**（圆角半径），所以 `ui_round_2/3/6/8` 的 Sliced 切片不变。
    ///     清单 / 纹理缺失时 UiKit 退回运行时生成 —— 像素一样，只是 image 纹理从 2 张变回 8 张。
    ///   · **两代素材并存**：旧的奶油纸卡（<see cref="PaperPanel"/> / <see cref="PaperCard"/> /
    ///     <see cref="PaperPill"/> / <see cref="PaperButtonTail"/> / <see cref="BgTile"/>）继续服务老标题页，
    ///     它们**不进图集**（老标题页这一轮不显示，打包换不来任何 draw call）；
    ///     六张 1920×1080 背景也不进图集（各自整屏 1 个 draw call，打进去只会把图集撑到 4096²）。
    ///   · **贴的是原始像素**（原尺寸、原颜色，未调色、未重采样）；要换色只改 `Image.color` 的 tint。
    ///   · **加载失败不抛异常**：缺图只返回 null，由调用方决定退回程序化底色（界面永不空着）。
    ///     失败结果也会被记住，不会每帧重试 `Resources.Load`；
    ///   · **`.meta` 的 guid 必须是 32 位小写 hex**（本工程两次踩坑：手写的 42 字节 base64 guid 被引擎判为非法，
    ///     整个资源被忽略 → `Resources.Load` 全返回 null → 界面退回纯色兜底）。
    ///     自检：`.meta` 的 `guid:` 行必须是 32 个 [0-9a-f]。
    ///   · **运行时自检**：<see cref="VerifyAll"/> 逐个加载并返回失败列表，并统计有多少张走的是图集。
    /// </summary>
    public static class UiSprites
    {
        // ------------------------------------------------------------------
        // 图集
        // ------------------------------------------------------------------

        /// <summary>图集纹理（Resources 路径，不带扩展名）。</summary>
        public const string AtlasPath = "UI/ui-atlas";

        /// <summary>图集清单（Resources 路径，不带扩展名）—— 和纹理同基名，带扩展名 .json。</summary>
        public const string AtlasManifestPath = "UI/ui-atlas";

        /// <summary>
        /// **程序化图集**（512² 小图集，`ui-proc-atlas.png` + `.json`）：
        /// UiKit 原来用 `new Texture2D` 现场生成的 7 张纯白 / 圆角 / 圆形 / 四边渐隐贴图已经烘进这张图，
        /// 每张 sprite 由清单里的 rect / pivot / **border** 用 `Sprite.Create` 拼出来（border 原样带进去，
        /// 所以 `ui_round_2/3/6/8` 的九宫格照旧生效）。
        /// 为什么值得单独一张：那张 2048² 的图集装的是美术出的 38 张图，这 7 张是**代码生成的纯色遮罩**，
        /// 塞进美术图集会把 2048² 的 rect 挤走；而 UI 画布上的 image 纹理从 8 张变 2 张，
        /// 中间夹着 Text 的批次就不必每次换贴图重启（见 tools/ui-atlas/build-proc-atlas.py）。
        /// 路径同样不带扩展名。
        /// </summary>
        public const string ProcAtlasPath = "UI/ui-proc-atlas";

        /// <summary>程序化图集清单（同基名 + .json；键是 sprite 名 `ui_round_8` / `ui_circle` / `ui_edge_fade_168x245`）。</summary>
        public const string ProcAtlasManifestPath = "UI/ui-proc-atlas";

        /// <summary>图集是否可用（纹理 + 清单都加载成功且尺寸对得上）。</summary>
        public static bool AtlasEnabled
        {
            get
            {
                EnsureAtlas();
                return _atlasOk;
            }
        }

        /// <summary>程序化图集是否可用（纹理 + 清单都加载成功且尺寸对得上）。</summary>
        public static bool ProcAtlasEnabled
        {
            get
            {
                EnsureProcAtlas();
                return _procOk;
            }
        }

        /// <summary>
        /// **诊断开关**（默认 false，游戏逻辑不读它）：true 时 <see cref="Proc"/> 一律返回 null，
        /// UiKit 退回运行时生成那 7 张贴图。用途只有一个 —— A/B 像素取证：在同一帧里把画布上
        /// 所有程序化 sprite 换回「改前」的运行时贴图，再换进图集版，两张冻结帧逐像素对比。
        /// </summary>
        public static bool ProcAtlasDisabled;

        // ------------------------------------------------------------------
        // Resources 路径（不带扩展名）—— 旧奶油套
        // ------------------------------------------------------------------

        /// <summary>旧主界面 logo（蛇环 + Snake 字标，原色，非九宫格）。UI-v2 起改用 <see cref="Logo"/>。</summary>
        public const string LogoPath = "UI/logo_main_loop";

        /// <summary>黄纸底纹（268×268，`Image.Type.Tiled` 平铺，wrap = Repeat）。</summary>
        public const string TilePath = "UI/bg_paper_tile";

        /// <summary>大纸卡面板底（原始 1208×596，9-slice 56/56/56/56）。</summary>
        public const string PaperPanelPath = "UI/panel_paper";

        /// <summary>小卡片底（原始 344×352，9-slice 46/46/46/46）。</summary>
        public const string PaperCardPath = "UI/card";

        /// <summary>胶囊 / 进度槽底（原始 227×72，9-slice 30/30/30/30）。</summary>
        public const string PaperPillPath = "UI/pill";

        /// <summary>列表按钮底（原始 592×112，9-slice 52/46/70/46，右端带小尾巴）。</summary>
        public const string PaperButtonPath = "UI/btn_tail";

        // ------------------------------------------------------------------
        // Resources 路径 —— UI-v2 深蓝套（art-bake/ui-art/prod + prod2 成品）
        // ------------------------------------------------------------------

        /// <summary>主页背景 1920×1080。</summary>
        public const string BgHomePath = "UI/bg-home";

        /// <summary>菜单（人数选择）背景 1920×1080。</summary>
        public const string BgMenuPath = "UI/bg-menu";

        /// <summary>准备背景 1920×1080（下一阶段用）。</summary>
        public const string BgPreparePath = "UI/bg-prepare";

        /// <summary>选角背景 1920×1080（下一阶段用）。</summary>
        public const string BgSelectPath = "UI/bg-select";

        /// <summary>结算背景 1920×1080（下一阶段用）。</summary>
        public const string BgResultPath = "UI/bg-result";

        /// <summary>局内底图 1920×1080（比 bg-menu 更暗，下一阶段用）。</summary>
        public const string BgIngamePath = "UI/bg-ingame";

        /// <summary>主面板 1200×620，9-slice **44**（v2 换新卡：圆角 40 + 4，见 v2/nine-slice.json）。</summary>
        public const string PanelMainPath = "UI/panel-main";

        /// <summary>次级面板 640×448，9-slice 48。</summary>
        public const string PanelSubPath = "UI/panel-sub";

        /// <summary>小标签底 320×64，9-slice 24。</summary>
        public const string ChipPath = "UI/chip";

        /// <summary>主按钮 1200×240，9-slice 40。</summary>
        public const string BtnPrimaryPath = "UI/btn-primary";

        /// <summary>次按钮 1200×240，9-slice 40。</summary>
        public const string BtnSecondaryPath = "UI/btn-secondary";

        /// <summary>危险按钮 1200×240，9-slice 40。</summary>
        public const string BtnDangerPath = "UI/btn-danger";

        /// <summary>禁用按钮 1200×240，9-slice 40。</summary>
        public const string BtnDisabledPath = "UI/btn-disabled";

        // ------------------------------------------------------------------
        // 方形按钮（2026-11-28，用户口径「按钮形状要改成正方形 9slice 拉伸，现在四角有斜坡不好看」）
        //
        // 旧 btn-* 是 1200×240 的**圆角**图（r≈0.2875h），9-slice 拉到 176×38 / 320×40 这类
        // 小尺寸时圆角会被横向拉成斜坡 —— 这就是「四角有斜坡」的来源。新图 256×96 **直角**、
        // 整张矩形不透明到边，9-slice border=16，渐变 / 2px 描边 / 1px 顶部内高光沿用 v2 实测值
        // （`art-bake/ui-art/btn-ref/_tools/build_sq.py`，产物 `v3-sq/`）。
        // 旧常量保留：图集里的旧 rect 还引用同名资源，删文件会让图集清单落空；
        // 只是**不再有代码取用**它们（换装后按钮一律走下面这组的键）。
        // ------------------------------------------------------------------

        /// <summary>兼容资源键；GetWithSource 映射到 Snake2/button-normal（384×96，border46）。</summary>
        public const string BtnSqNormalPath = "UI/btn-sq_normal";

        /// <summary>兼容资源键；GetWithSource 映射到 Snake2/button-focus（384×96，border46）。</summary>
        public const string BtnSqFocusPath = "UI/btn-sq_focus";

        /// <summary>方形按钮按下态（填充 ×0.72 + 顶部内阴影）。</summary>
        public const string BtnSqPressedPath = "UI/btn-sq_pressed";

        /// <summary>方形按钮禁用态（灰阶）。</summary>
        public const string BtnSqDisabledPath = "UI/btn-sq_disabled";

        /// <summary>兼容资源键；映射到 Snake2/button-glow（416×128，border62，外扩16）。</summary>
        public const string BtnSqFocusGlowPath = "UI/btn-sq_focusglow";

        /// <summary>Snake2 胶囊按钮九宫格 border = 46；小尺寸按钮由 UGUI 收缩切片边界。</summary>
        public const float BtnSqBorder = 46f;

        /// <summary>焦点光层相对本体的外扩（px）——等于贴图里烘进去的 pad，additive 层按这个值向外铺。</summary>
        public const float BtnSqGlowPad = 16f;

        /// <summary>Snake2 焦点光层 border = 本体 46 + 外扩 16 = 62。</summary>
        public const float BtnSqGlowBorder = BtnSqBorder + BtnSqGlowPad;

        // ------------------------------------------------------------------
        // v2 HUD 组件（2026-11-27）：排名卡 / 取景框 / 行分隔线 / 玩家色圆点
        //   来源 `art-bake/ui-art/btn-ref/v2/`，尺寸与 border 见 `v2/hud-manifest.json`：
        //     panel-board 484×288（9-slice 24，排名卡底）· panel-live 370×220（9-slice 28，相机框）
        //     row-divider 1×2（行间 1px 淡青线）· dot-p1..p8 18×18（玩家色圆点 Ø18）
        //   四类都在 `Assets/Resources/UI/` 下，`.meta` 走 textureType 8 / alphaIsTransparency 1 /
        //   mipmap off / Android ASTC 6x6，与同目录其它 v2 面板同一套导入口径。
        // ------------------------------------------------------------------

        /// <summary>排名卡底 484×288，9-slice 24（v2；8 行时拉到 484×424，border 不变形）。</summary>
        public const string PanelBoardPath = "UI/panel-board";

        /// <summary>局内相机框 370×220，9-slice 28（v2；对角渐变描边 #2EA7F2→#4BB3BF）。</summary>
        public const string PanelLivePath = "UI/panel-live";

        /// <summary>行间 1px 淡青分隔线（1×2，1:1 不平铺）。</summary>
        public const string RowDividerPath = "UI/row-divider";

        /// <summary>玩家色圆点路径前缀：`UI/dot-p` + (玩家序号 1..8) = 18×18 柔光圆点。</summary>
        public const string DotPathPrefix = "UI/dot-p";

        /// <summary>名次牌 240×88，9-slice L72/B36/R36/T36。</summary>
        public const string BadgeRankSmPath = "UI/badge-rank-sm";

        /// <summary>称号 / 提示条 360×72，9-slice 28。</summary>
        public const string BadgeTitleSmPath = "UI/badge-title-sm";

        /// <summary>格底静止态 200×200，9-slice 32。</summary>
        public const string CellBasePath = "UI/cell-base";

        /// <summary>格底悬停 / 选中态 200×200，9-slice 32。</summary>
        public const string CellSelectedPath = "UI/cell-selected";

        /// <summary>格底已确定 200×200，9-slice 32。</summary>
        public const string CellLockedPath = "UI/cell-locked";

        // ------------------------------------------------------------------
        // Resources 路径 —— Snake2 补完的 8 张（2026-11-30）
        //   来源：`tools/build_snake2_ui.py` 从 `D:\assets\贪吃蛇` 的 7 张参考图**截图提取 / 重建**，
        //   **不是原始设计源**；尺寸与 9-slice border 见 `art-bake/snake2-ui/manifest.json`。
        //   和上面那批深蓝套一样，这里只写业务键，真正的贴图由 <see cref="ApplySnake2Override"/>
        //   映射到 `UI/Snake2/&lt;name&gt;`。总说明 / 失效清单 / 回退方式：`docs/art-bible/SNAKE2_SKIN.md`。
        // ------------------------------------------------------------------

        /// <summary>准备卡取景框 · 焦点玩家（376×558，9-slice 52；中心透明，只有一圈边线 + 外发光）。</summary>
        public const string FrameReadyCyanPath = "UI/frame-ready-cyan";

        /// <summary>准备卡取景框 · 非焦点玩家（352×518，9-slice 44）。</summary>
        public const string FrameReadyBluePath = "UI/frame-ready-blue";

        /// <summary>暂停页原生按钮（616×100，9-slice 49 = 高度一半 → 缩到 64 高仍是正胶囊）。</summary>
        public const string BtnPauseNativePath = "UI/button-pause-native";

        // ------------------------------------------------------------------
        // 统一按钮皮（2026-11-30 用户口径「按钮和形状都需要与暂停界面按钮统一」）
        //
        // 全工程**所有**按钮（含 110×40 / 176×38 这类小尺寸）都取 `button-pause-native` 一张图：
        //   · 形状口径：616×100、9-slice 49（= 半高）→ 画出来是**胶囊**，两端正半圆；
        //   · 配色口径：body #082345（顶部一条 #7F91A1 冷灰高光、底部 #54687D 压暗），只在指针悬停 /
        //     按下时由 UGUI 的 ColorTint 乘一个系数，不换贴图；
        //   · 尺寸口径：低/小于原生时由 <see cref="UiArt.FitSlicedExact"/> 反算
        //     pixelsPerUnitMultiplier（倍率 = 98 / 控件高），四角块恒 1:1 —— 任何高度都是同一枚胶囊的等比缩放。
        // 为什么不「按尺寸档出 2~3 张」：这张图圆角半径 = 半高（正胶囊），等比缩下去形状逐像素相同，
        // 38 高时圆角 19 = 19，不存在「圆角缩到明显不同」的问题；出一套档位反而会在档位边界上出现
        // 半径跳变（39 高和 40 高画出两种圆角），而且每张新图都要新 .meta + ASTC 覆盖。一张 + 等比倍率最稳。
        // ------------------------------------------------------------------

        /// <summary>统一按钮皮的 9-slice 边框（= 616×100 的半高；单图兜底 / 清单没写时用这个值）。</summary>
        public const float BtnPauseBorder = 49f;

        /// <summary>统一按钮皮的原生高度（100）：倍率 = 2 × 49 / 控件高，与它无关，只是文档口径。</summary>
        public const float BtnPauseNativeH = 100f;

        /// <summary>结算页原生按钮（510×126，9-slice 62 = 高度一半）。</summary>
        public const string BtnResultNativePath = "UI/button-result-native";

        /// <summary>排行榜普通行底（07 榜第 2..8 行；820×54，9-slice 26）。</summary>
        public const string RowNormalPath = "UI/row-normal";

        /// <summary>排行榜自己那行 · 07 宽榜版（820×62，9-slice 26；本工程没有 820 宽的行，留作 fallback）。</summary>
        public const string RowSelectedPath = "UI/row-selected";

        /// <summary>HUD 榜自己那行（05 YOU 行；390×54，9-slice 22）。</summary>
        public const string RowHudSelectedPath = "UI/row-hud-selected";

        /// <summary>
        /// 选角屏的手腕光标：**五指并拢的手形矢量图**（256×256 透明底，白面 #F2FBFF + 3px 青边 #63E4E4）。
        /// 来源 `art-bake/ui-art/cursor/hand-v1.png`（PIL 纯几何绘制，v1 实心手掌）。
        /// **故意不进图集**：整屏只出现 1~2 次，打进去要为它重烤 2048² 图集、挤走别的 rect，
        /// 换来的只是 1 个 draw call；单独一张 + <see cref="Get"/> 的单图回退更省事（与 LOGO 同一口径）。
        /// </summary>
        public const string CursorHandPath = "UI/cursor-hand";

        /// <summary>
        /// 主页 LOGO（双行「百变 / 贪吃蛇」新标，1918×1015 透明底，`art-bake/ui-art/logo-snake/v1-alpha.png`）。
        /// **故意不进图集**：一张全屏级的独立贴图，主页只出现 1 次（1 个 draw call），
        /// 打进去会占掉 2048² 图集 43% 的面积、把其它 sprite 的 rect 全挤走，收益为零。
        /// 主页仍按 (510,180,900×360) 等比 contain 居中（见 <see cref="UiArt.LogoDrawRect"/>）。
        /// </summary>
        public const string LogoFinalPath = "UI/logo-home";

        /// <summary>14 个图标的名字（不含 `icon-` 前缀，与 <see cref="Icon"/> 的入参一致）。</summary>
        public static readonly string[] IconNames =
        {
            "apple", "arrow-left", "arrow-right", "check", "close", "display", "gamepad",
            "gear", "hand", "play", "restart", "trophy", "volume", "volume-mute"
        };

        // ------------------------------------------------------------------
        // 清单结构（字段名 / 层次必须和 tools/ui-atlas/build-atlas.py 写出的 JSON 一致）
        //
        // 这里自带一个极简 JSON 读取器，而不是用 JsonUtility：工程的离线编译闸
        // （tools/offline-compile.ps1）只挂了 8 个 UnityEngine 模块，**没有 JSONSerializeModule**，
        // 用 JsonUtility 会直接 `error CS0103`。清单是固定格式、只解析一次，自己解也不吃亏。
        // ------------------------------------------------------------------

        /// <summary>清单里的一条：图集矩形（左下原点）+ 轴心 + 九宫格 border + ppu。</summary>
        private sealed class AtlasEntry
        {
            public string name;
            public string resource;
            public Rect rect;
            public Vector2 pivot;
            public Vector4 border;
            public float ppu;
        }

        /// <summary>极简 JSON 值（对象 / 数组 / 标量）。只服务图集清单，不做通用 JSON 库。</summary>
        private sealed class JsonValue
        {
            public List<string> keys;
            public List<JsonValue> values;
            public List<JsonValue> items;
            public string text;
            public bool isArray;

            public int Count { get { return items == null ? 0 : items.Count; } }

            public JsonValue Get(string key)
            {
                if (keys == null) return null;
                for (int i = 0; i < keys.Count; i++) if (keys[i] == key) return values[i];
                return null;
            }

            public string Str(string key, string fallback)
            {
                JsonValue v = Get(key);
                return (v == null || v.text == null) ? fallback : v.text;
            }

            public float Num(string key, float fallback)
            {
                JsonValue v = Get(key);
                float f;
                if (v == null || v.text == null) return fallback;
                if (!float.TryParse(v.text, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out f)) return fallback;
                return f;
            }

            public int Int(string key, int fallback)
            {
                return (int)Num(key, fallback);
            }
        }

        /// <summary>递归下降的极简 JSON 解析器（对象 / 数组 / 字符串 / 数字 / true,false,null）。</summary>
        private sealed class Json
        {
            private readonly string _s;
            private int _i;

            private Json(string s) { _s = s; _i = 0; }

            public static JsonValue Parse(string text)
            {
                if (string.IsNullOrEmpty(text)) return null;
                Json p = new Json(text);
                p.SkipWs();
                return p.ParseValue();
            }

            private void SkipWs()
            {
                while (_i < _s.Length)
                {
                    char c = _s[_i];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') { _i++; continue; }
                    break;
                }
            }

            private JsonValue ParseValue()
            {
                SkipWs();
                if (_i >= _s.Length) return null;
                char c = _s[_i];
                if (c == '{') return ParseObject();
                if (c == '[') return ParseArray();
                if (c == '"')
                {
                    JsonValue v = new JsonValue();
                    v.text = ParseString();
                    return v;
                }
                int start = _i;
                while (_i < _s.Length)
                {
                    char d = _s[_i];
                    if (d == ',' || d == '}' || d == ']' || d == ' ' || d == '\r' || d == '\n' || d == '\t') break;
                    _i++;
                }
                JsonValue scalar = new JsonValue();
                scalar.text = start == _i ? string.Empty : _s.Substring(start, _i - start);
                return scalar;
            }

            private JsonValue ParseObject()
            {
                JsonValue v = new JsonValue();
                v.keys = new List<string>();
                v.values = new List<JsonValue>();
                _i++;                       // '{'
                SkipWs();
                if (_i < _s.Length && _s[_i] == '}') { _i++; return v; }
                while (_i < _s.Length)
                {
                    SkipWs();
                    string key = ParseString();
                    SkipWs();
                    if (_i < _s.Length && _s[_i] == ':') _i++;
                    JsonValue val = ParseValue();
                    v.keys.Add(key);
                    v.values.Add(val);
                    SkipWs();
                    if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                    if (_i < _s.Length && _s[_i] == '}') _i++;
                    break;
                }
                return v;
            }

            private JsonValue ParseArray()
            {
                JsonValue v = new JsonValue();
                v.isArray = true;
                v.items = new List<JsonValue>();
                _i++;                       // '['
                SkipWs();
                if (_i < _s.Length && _s[_i] == ']') { _i++; return v; }
                while (_i < _s.Length)
                {
                    v.items.Add(ParseValue());
                    SkipWs();
                    if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                    if (_i < _s.Length && _s[_i] == ']') _i++;
                    break;
                }
                return v;
            }

            private string ParseString()
            {
                if (_i >= _s.Length || _s[_i] != '"') return null;
                _i++;
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                while (_i < _s.Length)
                {
                    char c = _s[_i++];
                    if (c == '"') break;
                    if (c != '\\') { sb.Append(c); continue; }
                    if (_i >= _s.Length) break;
                    char e = _s[_i++];
                    if (e == '"') sb.Append('"');
                    else if (e == '\\') sb.Append('\\');
                    else if (e == '/') sb.Append('/');
                    else if (e == 'b') sb.Append('\b');
                    else if (e == 'f') sb.Append('\f');
                    else if (e == 'n') sb.Append('\n');
                    else if (e == 'r') sb.Append('\r');
                    else if (e == 't') sb.Append('\t');
                    else if (e == 'u' && _i + 3 < _s.Length)
                    {
                        int code = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            char h = _s[_i + k];
                            int digit = (h >= '0' && h <= '9') ? h - '0'
                                : ((h >= 'a' && h <= 'f') ? h - 'a' + 10
                                : ((h >= 'A' && h <= 'F') ? h - 'A' + 10 : 0));
                            code = (code << 4) | digit;
                        }
                        _i += 4;
                        sb.Append((char)code);
                    }
                }
                return sb.ToString();
            }
        }

        // ------------------------------------------------------------------
        // 缓存
        // ------------------------------------------------------------------

        /// <summary>路径 → 贴图（命中就不用再问 Resources；空值也缓存，避免每帧重试）。</summary>
        private static Dictionary<string, Sprite> _cache;

        /// <summary>加载失败的路径（诊断用；同一进程内不再重试）。</summary>
        private static List<string> _failed;

        /// <summary>UI-v2 LOGO 的 alpha 裁剪版本（只建一次）。</summary>
        private static Sprite _logoTrimmed;

        /// <summary>模式卡底板（panel-sub + border 36，只建一次）。</summary>
        private static Sprite _modeCard;

        /// <summary>
        /// **固定只走单图、永不走图集**的路径：`UI/panel-main`（2026-11-27）。
        /// 由来：这张图本轮换成了 1200×620 / border 44 的新卡（顶边只有 2px 亮边、没有旧皮那条绿线），
        /// 但 2048² 的 `ui-atlas.png` 是**换卡之前**烤的，清单里那条还是旧的 640×448 / border 48（顶边一条绿线）。
        /// 图集优先会把新卡永久挡住 —— 换皮在真机上「看不见」的根因就在这里。
        /// 图集本身不动（重烤要动全部 38 条 rect + 一张 2048² 贴图，风险远大于收益）。
        /// </summary>
        private static readonly string[] StandaloneOnly = { PanelMainPath };

        /// <summary>路径是否在「固定走单图」清单里。</summary>
        private static bool IsStandaloneOnly(string path)
        {
            for (int i = 0; i < StandaloneOnly.Length; i++)
            {
                if (StandaloneOnly[i] == path) return true;
            }
            return false;
        }

        // ---- 图集 ----
        private static bool _atlasTried;                                   // 只尝试一次
        private static bool _atlasOk;                                      // 纹理 + 清单可用
        private static Texture2D _atlasTex;                                // 图集纹理
        private static Dictionary<string, AtlasEntry> _atlasDefs;          // resource → 定义
        private static Dictionary<string, Sprite> _atlasSprites;           // resource → 已建 sprite
        private static List<string> _atlasFallback;                        // 图集里没有 / 建失败的路径

        // ---- 程序化图集（键是 sprite 名，不是 Resources 路径）----
        private static bool _procTried;
        private static bool _procOk;
        private static Texture2D _procTex;
        private static Dictionary<string, AtlasEntry> _procDefs;           // name → 定义
        private static Dictionary<string, Sprite> _procSprites;            // name → 已建 sprite

        // ------------------------------------------------------------------
        // 取用 —— 旧奶油套
        // ------------------------------------------------------------------

        /// <summary>旧主界面 logo（缺图返回 null）。UI-v2 页面请用 <see cref="Logo"/>。</summary>
        public static Sprite LogoLegacy
        {
            get { return Get(LogoPath, Vector4.zero); }
        }

        /// <summary>黄纸底纹（不透明、无 border；调用方自己设 `Image.Type.Tiled`）。</summary>
        public static Sprite BgTile
        {
            get { return Get(TilePath, Vector4.zero); }
        }

        /// <summary>奶油大纸卡（9-slice）。</summary>
        public static Sprite PaperPanel
        {
            get { return Get(PaperPanelPath, new Vector4(56f, 56f, 56f, 56f)); }
        }

        /// <summary>奶油小卡（9-slice）。</summary>
        public static Sprite PaperCard
        {
            get { return Get(PaperCardPath, new Vector4(46f, 46f, 46f, 46f)); }
        }

        /// <summary>奶油胶囊（9-slice）。</summary>
        public static Sprite PaperPill
        {
            get { return Get(PaperPillPath, new Vector4(30f, 30f, 30f, 30f)); }
        }

        /// <summary>奶油列表按钮（9-slice；border 顺序 = 左 / 下 / 右 / 上）。</summary>
        public static Sprite PaperButtonTail
        {
            get { return Get(PaperButtonPath, new Vector4(52f, 46f, 70f, 46f)); }
        }

        /// <summary>旧名（结算页 <c>ResultScreen.cs</c> 的唯一调用点）：本轮**故意返回 null**。</summary>
        public static Sprite Panel
        {
            get { return null; }
        }

        /// <summary>旧名（结算页「跳过演出」胶囊）：同 <see cref="Panel"/>，本轮故意返回 null。</summary>
        public static Sprite Pill
        {
            get { return null; }
        }

        // ------------------------------------------------------------------
        // 取用 —— UI-v2 深蓝套
        // ------------------------------------------------------------------

        /// <summary>主页背景（全屏 1920×1080）。</summary>
        public static Sprite BgHome { get { return Get(BgHomePath, Vector4.zero); } }

        /// <summary>菜单背景。</summary>
        public static Sprite BgMenu { get { return Get(BgMenuPath, Vector4.zero); } }

        /// <summary>准备背景。</summary>
        public static Sprite BgPrepare { get { return Get(BgPreparePath, Vector4.zero); } }

        /// <summary>选角背景。</summary>
        public static Sprite BgSelect { get { return Get(BgSelectPath, Vector4.zero); } }

        /// <summary>结算背景。</summary>
        public static Sprite BgResult { get { return Get(BgResultPath, Vector4.zero); } }

        /// <summary>局内底图。</summary>
        public static Sprite BgIngame { get { return Get(BgIngamePath, Vector4.zero); } }

        /// <summary>主面板；Snake2 映射覆盖为 border48，旧参数仅用于兼容入口。</summary>
        public static Sprite PanelMain { get { return Get(PanelMainPath, new Vector4(44f, 44f, 44f, 44f)); } }

        /// <summary>次级面板（9-slice 48）。</summary>
        public static Sprite PanelSub { get { return Get(PanelSubPath, new Vector4(48f, 48f, 48f, 48f)); } }

        // ------------------------------------------------------------------
        // 模式卡（2026-11-27 第七轮，用户口径「选择模式 2 个卡牌要有厚度，要在画面中突出」）
        //   card-mode   360×420，9-slice 左 36 / 下 76 / 右 36 / 上 36（圆角 18）
        //               顶面渐变 #1B2A4A → #0C1526 + **10px 厚度侧面**（#05080F → #0A1220）+ 交界 1px 受光边
        //               + 外描边 2px #01050E。没有顶部亮线（上一轮删掉的）。
        //               bottom 76 ≥ 厚度 10 + 圆角 18 ⇒ 拉到 260×300 / 276×318 厚度都还是 10px。
        //   card-shadow 380×420，9-slice 80（= 模糊 24 + 圆角 30 + 余量）
        //               黑色圆角矩形（= 卡 + 12 外扩，圆角 30）+ 高斯模糊 σ=8（核半径 24）。
        //               峰值 alpha 烘成 1.0，浓度由 <see cref="UiArt.ModeCardShadowAlpha"/> 系列在运行时给。
        //   两张都**不进图集**：图集是换卡之前烤的，且这两张只在模式页出现（每个 1 draw call）。
        // ------------------------------------------------------------------

        /// <summary>模式卡本体贴图（360×420：顶面渐变 + 10px 厚度侧面）。</summary>
        public const string CardModePath = "UI/card-mode";

        /// <summary>模式卡投影贴图（380×420：圆角矩形 + 24px 高斯模糊，四周留 48px 透明边）。</summary>
        public const string CardShadowPath = "UI/card-shadow";

        /// <summary>
        /// 模式卡本体（9-slice **L36 / B76 / R36 / T36**）。
        /// bottom 76 比左右上大，是因为「厚度 10 + 圆角 18」整段住在底切片里 —— 切片区按 1:1 画，
        /// 所以卡在 260×300（和选中态 276×318）下厚度恒定 10px，不会随拉伸变厚 / 变薄。
        /// 缺图返回 null，调用方退回 <see cref="ModeCard"/>（上一轮的 panel-sub 薄框卡，只是没有厚度）。
        /// </summary>
        public static Sprite CardMode
        {
            get
            {
                return Get(CardModePath, new Vector4(UiArt.ModeCardBorderSide, UiArt.ModeCardBorderBottom,
                    UiArt.ModeCardBorderSide, UiArt.ModeCardBorderSide));
            }
        }

        /// <summary>
        /// 模式卡投影（9-slice 80）。贴图里烘的是「实体圆角矩形 = 卡外扩 12 + 24px 高斯模糊」，
        /// 四周留白 48 = 模糊 24 + 24 余量：摆放尺寸 = 卡 + 2×(12 + 48) = 卡 + 120，中心比卡低 14px。
        /// 缺图返回 null（调用方不画投影，卡本体不受影响）。
        /// </summary>
        public static Sprite CardShadow
        {
            get
            {
                return Get(CardShadowPath, new Vector4(UiArt.ModeCardShadowBorder, UiArt.ModeCardShadowBorder,
                    UiArt.ModeCardShadowBorder, UiArt.ModeCardShadowBorder));
            }
        }

        /// <summary>
        /// **模式卡底板**（上一轮的老底：`panel-sub` 本体 + **border 36** 的九宫格）。
        /// 本轮起不再作为首选（模式卡换 <see cref="CardMode"/>），**保留为缺图兜底**：
        /// 新贴图没导进来时卡片退回这张薄框卡，界面不空，只是没有厚度和投影。
        /// 为什么自己 `Sprite.Create`：`Image` 的切片值来自 sprite 本身（`.meta` / 图集清单），调参改不了；
        /// 图集清单里 panel-sub 烘的是 48，而 260×300 的模式卡要 36 才不至于圆角吃掉半个卡角。
        /// 贴图直接取 `Resources/UI/panel-sub`（不进内存第二份：`Sprite.Create` 共用同一张 Texture2D）。
        /// 连 panel-sub 都缺时再退回 <see cref="PanelSub"/>（border 48）—— 界面不会空，只是圆角大一档。
        /// </summary>
        public static Sprite ModeCard
        {
            get
            {
                if (_modeCard != null) return _modeCard;
                Texture2D tex = null;
                try { tex = Resources.Load<Texture2D>(PanelSubPath); }
                catch (System.Exception) { tex = null; }
                if (tex == null) return PanelSub;
                try
                {
                    _modeCard = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f),
                        100f, 0, SpriteMeshType.FullRect,
                        new Vector4(UiArt.ModeCardBorder, UiArt.ModeCardBorder, UiArt.ModeCardBorder, UiArt.ModeCardBorder));
                    _modeCard.name = "ui_mode_card_b36";
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning("[UI] 模式卡底板建 sprite 失败：" + e.Message + " → 退回 panel-sub（border 48）");
                    return PanelSub;
                }
                return _modeCard;
            }
        }

        // ------------------------------------------------------------------
        // v2 HUD 取用（2026-11-27）
        // ------------------------------------------------------------------

        /// <summary>排名卡底（v2 484×288，9-slice 24；运行时拉到 484×424 的 8 行卡）。</summary>
        public static Sprite PanelBoard { get { return Get(PanelBoardPath, new Vector4(24f, 24f, 24f, 24f)); } }

        /// <summary>局内相机框（v2 370×220，9-slice 28；对角渐变描边 + 圆角 24）。</summary>
        public static Sprite PanelLive { get { return Get(PanelLivePath, new Vector4(28f, 28f, 28f, 28f)); } }

        /// <summary>行间 1px 分隔线（1×2，1:1 直接贴，不进九宫格）。</summary>
        public static Sprite RowDivider { get { return Get(RowDividerPath, Vector4.zero); } }

        /// <summary>
        /// 玩家色圆点（`dot-p1..p8`，18×18，含柔光）。
        /// playerIndex 是**世界里的玩家序号 1..8**（= <c>HudRow.ColorIndex</c> / 名次榜色板下标），
        /// 越界 / 缺图返回 null（调用方回退到 <see cref="UiKit.CircleSprite"/> 的纯色圆）。
        /// </summary>
        public static Sprite Dot(int playerIndex)
        {
            if (playerIndex < 1) playerIndex = 1;
            if (playerIndex > 8) playerIndex = 8;
            return Get(DotPathPrefix + playerIndex, Vector4.zero);
        }

        /// <summary>小标签底（9-slice 24）。</summary>
        public static Sprite Chip { get { return Get(ChipPath, new Vector4(24f, 24f, 24f, 24f)); } }

        /// <summary>
        /// 主按钮 / 次按钮 / 危险按钮的**共用本体** = 方形直角 9-slice（border 16）。
        /// 三者在参考图里本体同色、差异只在焦点光层（危险色只用于文字 / 光层），所以共用一个键。
        /// </summary>
        public static Sprite BtnSq { get { return Get(BtnSqNormalPath, new Vector4(BtnSqBorder, BtnSqBorder, BtnSqBorder, BtnSqBorder)); } }

        /// <summary>方形按钮焦点态本体（与 <see cref="BtnSq"/> 同像素；本体不带发光，发光在 <see cref="BtnSqFocusGlow"/>）。</summary>
        public static Sprite BtnSqFocus { get { return Get(BtnSqFocusPath, new Vector4(BtnSqBorder, BtnSqBorder, BtnSqBorder, BtnSqBorder)); } }

        /// <summary>方形按钮按下态本体（填充 ×0.72 + 顶部内阴影）。</summary>
        public static Sprite BtnSqPressed { get { return Get(BtnSqPressedPath, new Vector4(BtnSqBorder, BtnSqBorder, BtnSqBorder, BtnSqBorder)); } }

        /// <summary>方形按钮禁用态本体（灰阶）。</summary>
        public static Sprite BtnSqDisabled { get { return Get(BtnSqDisabledPath, new Vector4(BtnSqBorder, BtnSqBorder, BtnSqBorder, BtnSqBorder)); } }

        /// <summary>
        /// 焦点外发光层（9-slice border 62 = 16 + 46）：本体区 alpha = 0，只有外圈暗缝 / 青环 / 光晕，
        /// 所以垫在本体下面（或叠在上面，本体区透明）都不会挡字。用法见 <c>UiNav</c> 的焦点发光。
        /// </summary>
        public static Sprite BtnSqFocusGlow { get { return Get(BtnSqFocusGlowPath, new Vector4(BtnSqGlowBorder, BtnSqGlowBorder, BtnSqGlowBorder, BtnSqGlowBorder)); } }

        /// <summary>主按钮 = 统一按钮皮（暂停页胶囊；2026-11-30 起 btn-primary 的方形深蓝底不再被取用）。</summary>
        public static Sprite BtnPrimary { get { return BtnPauseNative; } }

        /// <summary>次按钮 = 统一按钮皮（同一张；主次之分只由焦点光层与文字色表达）。</summary>
        public static Sprite BtnSecondary { get { return BtnPauseNative; } }

        /// <summary>危险按钮 = 统一按钮皮（危险色由文字色表达，见 SettingsPanel / ResultScreen 的 SkinDangerButton）。</summary>
        public static Sprite BtnDanger { get { return BtnPauseNative; } }

        /// <summary>
        /// 禁用按钮 = 统一按钮皮（形状与启用态**逐像素相同**）。
        /// 禁用态靠调用方的 <c>Image.color</c> 压暗表达（SelectScreen 的「开始游戏」：
        /// 未全确定 = 0.62 灰 × 0.85α，全确定 = 白），不再换一张灰阶贴图 ——
        /// 换贴图会让「禁用」变成另一种形状，与本轮「所有按钮同一套形状」的口径冲突。
        /// </summary>
        public static Sprite BtnDisabled { get { return BtnPauseNative; } }

        /// <summary>名次牌（9-slice；border 顺序 = 左 72 / 下 36 / 右 36 / 上 36）。</summary>
        public static Sprite BadgeRankSm { get { return Get(BadgeRankSmPath, new Vector4(72f, 36f, 36f, 36f)); } }

        /// <summary>称号 / 提示条（9-slice 28）。</summary>
        public static Sprite BadgeTitleSm { get { return Get(BadgeTitleSmPath, new Vector4(28f, 28f, 28f, 28f)); } }

        /// <summary>格底静止态（9-slice 32）。</summary>
        public static Sprite CellBase { get { return Get(CellBasePath, new Vector4(32f, 32f, 32f, 32f)); } }

        /// <summary>格底选中态（9-slice 32）。</summary>
        public static Sprite CellSelected { get { return Get(CellSelectedPath, new Vector4(32f, 32f, 32f, 32f)); } }

        /// <summary>格底已确定（9-slice 32）。</summary>
        public static Sprite CellLocked { get { return Get(CellLockedPath, new Vector4(32f, 32f, 32f, 32f)); } }

        // ------------------------------------------------------------------
        // Snake2 补完的 8 张（border 全部来自 art-bake/snake2-ui/manifest.json，不许自己编）
        //   贴图在 `Assets/Resources/UI/Snake2/`，.meta 的 spriteBorder 与清单一致；
        //   `Get` 传的 border 只是「单图兜底 / 清单没写 border」时用，切片真值以 sprite 自带为准。
        // ------------------------------------------------------------------

        /// <summary>
        /// 准备卡取景框 · 焦点玩家（青；9-slice 52）。**关掉 <see cref="Snake2Enabled"/> 时回退到
        /// <see cref="PanelSub"/>**（= 本轮之前的取景框），所以回退不会在准备页留一个空洞。
        /// </summary>
        public static Sprite FrameReadyCyan
        {
            get
            {
                Sprite s = Get(FrameReadyCyanPath, new Vector4(52f, 52f, 52f, 52f));
                return s == null ? PanelSub : s;
            }
        }

        /// <summary>准备卡取景框 · 非焦点玩家（蓝；9-slice 44）；缺图 / 关皮肤时回退 <see cref="PanelSub"/>。</summary>
        public static Sprite FrameReadyBlue
        {
            get
            {
                Sprite s = Get(FrameReadyBluePath, new Vector4(44f, 44f, 44f, 44f));
                return s == null ? PanelSub : s;
            }
        }

        /// <summary>暂停页原生胶囊（9-slice 49）；缺图 / 关皮肤时回退通用按钮 <see cref="BtnSq"/>。</summary>
        public static Sprite BtnPauseNative
        {
            get
            {
                Sprite s = Get(BtnPauseNativePath, new Vector4(49f, 49f, 49f, 49f));
                return s == null ? BtnSq : s;
            }
        }

        /// <summary>
        /// 结算页原生胶囊（510×126，9-slice 62）—— **2026-11-30 起与暂停页按钮统一成同一张**。
        /// 为什么放弃它自己的那张：两张逐像素比过，形状一致（都是圆角 = 半高的正胶囊），但**配色不一致** ——
        ///   本体中心  pause #082345 (8,35,69)  vs  result #0D2552 (13,37,82)   Δ=(5,2,13)
        ///   顶部高光  pause #7F91A1 (127,145,157) vs result #4A77B6 (74,119,182) Δ=(53,26,25)
        /// 摆在同一屏（结算页「跳过演出」是 176×38 的 pause 皮）会一眼看出是两种按钮，所以按用户口径
        /// 「不一致就一起统一到 button-pause-native」处理：键名保留（调用方零改动），像素统一成暂停页那张。
        /// </summary>
        public static Sprite BtnResultNative { get { return BtnPauseNative; } }

        // ------------------------------------------------------------------
        // 焦点外发光 · 按本体尺寸现生成（2026-11-30「光要贴合按钮形状」）
        //
        // 改之前：光层是一张固定 416×128 / border 62 的九宫格（button-glow）。九宫格只能保证
        //   「边上的光带厚度不随长度变」，一旦控件比贴图矮就被 UGUI 单轴压缩 —— 360×64 的按钮上，
        //   左右各留 16px、上下被压到 12.4px，圆角还变成椭圆（rx 62 / ry 48）。于是「光框」和
        //   「胶囊按钮」是两种形状，小按钮上尤其明显。
        // 改之后：光层贴图**按按钮的实际显示尺寸**生成 ——
        //   ① 用按钮皮的轮廓（圆角矩形，半径 = 按钮 border / 倍率；统一皮下恒为半高 = 正胶囊）做有符号距离场，
        //      d = 到本体边沿的距离（外部为正、内部为负）；
        //   ② 把暂停页原光层的**径向剖面**（<see cref="FocusGlowProfile"/>，逐像素量出来的
        //      暗缝 / 亮环 / 外圈衰减）套到 d 上 —— 所以光的「色与厚」和改前逐像素同族，
        //      但轮廓与本体**完全同心同形**：四向外扩恒等于 <see cref="UiArt.ButtonGlowPad"/>；
        //   ③ 贴图尺寸 = 本体 + 四周各 pad，Image.Type.Simple 1:1 铺（不切片 → 不可能被拉伸变形）。
        // 缓存：键 = (宽, 高, 圆角)，一屏最多几档尺寸，不会每帧生成。
        // ------------------------------------------------------------------

        /// <summary>光带径向 alpha 剖面：下标 = 离本体边沿的外扩像素，值 = alpha。
        /// 逐像素取自改前那张 `button-glow`（416×128 = 384×96 本体 + 四周 16）中线的实测剖面，
        /// 所以「亮环在第 5px、外圈到第 16px 衰减到 4/255」与改前是同一套视觉，只是形状跟着本体走。</summary>
        private static readonly byte[] FocusGlowProfile =
        {
            0, 87, 71, 74, 187, 255, 187, 74, 21, 17, 14, 11, 9, 7, 6, 5, 4
        };

        /// <summary>已生成的光层贴图（键 = 宽 | 高&lt;&lt;16 | 圆角×4&lt;&lt;32）。</summary>
        private static Dictionary<long, Sprite> _focusGlows;

        /// <summary>
        /// 生成一张**贴合按钮形状**的焦点外发光贴图（白色 alpha 已烘进贴图，Image 只用来做淡入淡出）。
        /// <paramref name="width"/> / <paramref name="height"/> = 按钮本体的实际显示像素尺寸；
        /// <paramref name="radius"/> = 本体圆角半径（px，统一皮下 = 高度一半）。
        /// 贴图比本体大 <see cref="UiArt.ButtonGlowPad"/> × 2，中心对齐 → 光层四周均匀外扩同一距离。
        /// 返回 null = 尺寸非法（调用方退回 Outline 描边）。
        /// </summary>
        public static Sprite FocusGlow(int width, int height, float radius)
        {
            int w = Mathf.Max(4, width);
            int h = Mathf.Max(4, height);
            int pad = Mathf.Max(1, Mathf.RoundToInt(UiArt.ButtonGlowPad));
            float maxR = Mathf.Min(w, h) * 0.5f;
            float rad = Mathf.Clamp(radius, 0f, maxR);
            int rq = Mathf.RoundToInt(rad * 4f);           // 圆角量化到 1/4 px，缓存键不会因浮点抖动分裂

            long key = ((long)w & 0xFFFFL) | (((long)h & 0xFFFFL) << 16) | (((long)rq & 0xFFFFL) << 32);
            if (_focusGlows == null) _focusGlows = new Dictionary<long, Sprite>();
            Sprite cached;
            if (_focusGlows.TryGetValue(key, out cached) && cached != null) return cached;

            int tw = w + pad * 2;
            int th = h + pad * 2;
            rad = rq / 4f;
            float cx = tw * 0.5f;
            float cy = th * 0.5f;
            float hx = Mathf.Max(0f, w * 0.5f - rad);
            float hy = Mathf.Max(0f, h * 0.5f - rad);

            Texture2D tex = new Texture2D(tw, th, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontSave;

            Color32[] px = new Color32[tw * th];
            Color32 clear = new Color32(38, 249, 255, 0);
            for (int y = 0; y < th; y++)
            {
                float py = y + 0.5f - cy;
                int row = y * tw;
                for (int x = 0; x < tw; x++)
                {
                    float pxx = x + 0.5f - cx;
                    float qx = Mathf.Abs(pxx) - hx;
                    float qy = Mathf.Abs(py) - hy;
                    float ox = qx > 0f ? qx : 0f;
                    float oy = qy > 0f ? qy : 0f;
                    // 圆角矩形的有符号距离：外部 = 到轮廓的最短距离（>0），内部 <0
                    float d = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - rad;
                    if (d <= 0f) { px[row + x] = clear; continue; }

                    float a = SampleFocusProfile(d);
                    if (a <= 0.004f) { px[row + x] = clear; continue; }
                    // 亮环处偏白（改前亮环 RGB 131,252,255；其余 38,249,255），外圈维持电光青
                    float peak = Mathf.Clamp01((a * 255f - 60f) / 195f);
                    px[row + x] = new Color32(
                        (byte)Mathf.RoundToInt(Mathf.Lerp(38f, 131f, peak)),
                        (byte)Mathf.RoundToInt(Mathf.Lerp(249f, 252f, peak)),
                        255,
                        (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);

            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, tw, th), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect);
            sp.name = "ui_btn_glow_" + w + "x" + h;
            _focusGlows[key] = sp;
            return sp;
        }

        /// <summary>按剖面取 alpha（线性插值）：<paramref name="d"/> = 离本体边沿的外扩像素。</summary>
        private static float SampleFocusProfile(float d)
        {
            int last = FocusGlowProfile.Length - 1;
            if (d <= 0f) return FocusGlowProfile[0] / 255f;
            if (d >= last) return 0f;
            int i = (int)d;
            float f = d - i;
            return Mathf.Lerp(FocusGlowProfile[i], FocusGlowProfile[i + 1], f) / 255f;
        }

        /// <summary>排行榜普通行底（9-slice 26）。</summary>
        public static Sprite RowNormal { get { return Get(RowNormalPath, new Vector4(26f, 26f, 26f, 26f)); } }

        /// <summary>排行榜自己那行 · 宽榜版（9-slice 26；本工程未取用，见 SNAKE2_SKIN.md 的失效清单）。</summary>
        public static Sprite RowSelected { get { return Get(RowSelectedPath, new Vector4(26f, 26f, 26f, 26f)); } }

        /// <summary>HUD 榜自己那行（9-slice 22；HUD 行是 332×34，切片由 UiArt.FitSlicedHeight 等比收缩）。</summary>
        public static Sprite RowHudSelected { get { return Get(RowHudSelectedPath, new Vector4(22f, 22f, 22f, 22f)); } }

        /// <summary>选角屏手形光标（五指并拢矢量手，单图，不进图集；缺图返回 null → 调用方打 warning 并只留光晕）。</summary>
        public static Sprite CursorHand { get { return Get(CursorHandPath, Vector4.zero); } }

        /// <summary>
        /// 主页 LOGO（新双行标 `logo-home` 1918×1015，图片本身已经贴边、没有透明留白，**整图直接用**）。
        /// 兼容旧素材：如果贴图恰好还是老的 1536×1024（四周有大片透明边），就走 <see cref="UiArt.LogoTrimRect"/>
        /// 的 alpha 裁剪框，免得退回旧图时 LOGO 被缩掉一半。
        /// LOGO 不进图集，所以 `full.texture` 就是那张独立贴图；万一以后有人把它打进图集，下面的尺寸
        /// 判断会当「素材变了」处理 —— 退回整张 sprite（不会把整张图集当 LOGO 贴）。
        /// 打一条一次性日志：真机 logcat 里能直接看到 `Resources.Load("UI/logo-home")` 是否成功。
        /// </summary>
        public static Sprite Logo
        {
            get
            {
                if (_logoTrimmed != null) return _logoTrimmed;
                Sprite full = Get(LogoFinalPath, Vector4.zero);
                if (full == null)
                {
                    Debug.LogWarning("[UI] 主页 LOGO 缺失：" + LogoFinalPath + " → 主页退回文本标题");
                    return null;
                }

                Rect r = full.rect;
                if (Mathf.Abs(r.width - 1536f) > 0.5f || Mathf.Abs(r.height - 1024f) > 0.5f)
                {
                    _logoTrimmed = full;       // 新标（1918×1015）或其它尺寸：整图等比 contain
                    Debug.Log("[UI] 主页 LOGO 已加载：" + LogoFinalPath + " " + (int)r.width + "×" + (int)r.height
                        + " → contain 到 " + (int)UiArt.LogoDrawRect.width + "×" + (int)UiArt.LogoDrawRect.height
                        + " @(" + (int)UiArt.LogoDrawRect.x + "," + (int)UiArt.LogoDrawRect.y + ")");
                    return _logoTrimmed;
                }

                try
                {
                    _logoTrimmed = Sprite.Create(full.texture, UiArt.LogoTrimRect, new Vector2(0.5f, 0.5f), 100f,
                        0, SpriteMeshType.FullRect);
                    _logoTrimmed.name = "ui_logo_v2_trimmed";
                    Debug.Log("[UI] 主页 LOGO 已加载（旧素材 alpha 裁剪）：" + (int)UiArt.LogoTrimRect.width + "×"
                        + (int)UiArt.LogoTrimRect.height);
                    return _logoTrimmed;
                }
                catch (System.Exception)
                {
                    _logoTrimmed = full;
                    return _logoTrimmed;
                }
            }
        }

        /// <summary>按名字取一个图标（例如 "gear"），路径 = `UI/icon-&lt;name&gt;`。</summary>
        public static Sprite Icon(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return Get("UI/icon-" + name, Vector4.zero);
        }

        /// <summary>按名字取一个头像（例如 "shocked" / "default"），路径 = `UI/avatar-&lt;name&gt;`。</summary>
        public static Sprite Avatar(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return Get("UI/avatar-" + name, Vector4.zero);
        }

        /// <summary>
        /// UI-v2 用到的全部 Resources 路径（自检 / 日志用）。顺序 = 背景 → 面板 → 按钮 → 牌 → 格底 → 图标 → 头像 → LOGO。
        /// </summary>
        public static string[] AllPaths()
        {
            List<string> all = new List<string>();
            all.AddRange(new string[]
            {
                BgHomePath, BgMenuPath, BgPreparePath, BgSelectPath, BgResultPath, BgIngamePath,
                PanelMainPath, PanelSubPath, PanelBoardPath, PanelLivePath, RowDividerPath, ChipPath,
                CardModePath, CardShadowPath,
                BtnSqNormalPath, BtnSqFocusPath, BtnSqPressedPath, BtnSqDisabledPath, BtnSqFocusGlowPath,
                BadgeRankSmPath, BadgeTitleSmPath,
                CellBasePath, CellSelectedPath, CellLockedPath,
                FrameReadyCyanPath, FrameReadyBluePath,
                BtnPauseNativePath, BtnResultNativePath,
                RowNormalPath, RowSelectedPath, RowHudSelectedPath,
                CursorHandPath,
                LogoFinalPath
            });
            for (int i = 1; i <= 8; i++) all.Add(DotPathPrefix + i);
            for (int i = 0; i < IconNames.Length; i++) all.Add("UI/icon-" + IconNames[i]);
            all.Add("UI/avatar-default");  // 账号头像缓存的独立兜底，不是角色选项
            for (int i = 0; i < Presentation.SkinCatalog.Count; i++) all.Add(Presentation.SkinCatalog.AvatarPathAt(i));
            return all.ToArray();
        }

        /// <summary>
        /// 逐个加载 UI-v2 的全部素材并返回**加载失败**的路径（空数组 = 全成功）。
        /// 新素材导入后跑一遍：任何一条失败都说明 `.meta` 的 guid / 导入类型有问题，界面会退回纯色兜底。
        /// 会打一行汇总日志（成功数 / 图集命中数 / 失败列表），失败时用 LogError 让真机 logcat 也能看见。
        /// </summary>
        public static string[] VerifyAll()
        {
            bool atlas = AtlasEnabled;
            string[] paths = AllPaths();
            List<string> bad = new List<string>();
            int fromAtlas = 0;
            for (int i = 0; i < paths.Length; i++)
            {
                bool usedAtlas;
                Sprite sp = GetWithSource(paths[i], Vector4.zero, out usedAtlas);
                if (usedAtlas) fromAtlas++;
                if (sp == null) bad.Add(paths[i]);
            }
            // LOGO 额外走一遍裁剪逻辑（它和上面那条路径不是同一个 Sprite）
            if (Logo == null && !bad.Contains(LogoFinalPath)) bad.Add(LogoFinalPath + "（Logo 裁剪版）");

            string atlasText = atlas
                ? ("图集 " + (_atlasDefs == null ? 0 : _atlasDefs.Count) + " 条清单 · 本次取用命中 " + fromAtlas)
                : "图集未启用（回退单图）";
            // 程序化图集（圆角 / 圆形 / 纯白 / 渐隐）：只报状态，不参与上面的路径自检 ——
            // 它的 sprite 由 UiKit 按名字取，没有对应 Resources 单图，缺了也只是退回运行时生成。
            bool proc = ProcAtlasEnabled;
            string procText = proc
                ? ("程序化图集 " + ProcAtlasManifestCount() + " 条清单 · 已建 " + ProcAtlasSpriteCount() + " 张")
                : "程序化图集未启用（退回运行时生成，像素不变、draw call 更多）";
            if (bad.Count == 0)
            {
                Debug.Log("[UI] 素材加载自检：全部成功（" + paths.Length + " 张）· " + atlasText + " · " + procText);
            }
            else
            {
                Debug.LogError("[UI] 素材加载自检：失败 " + bad.Count + " / " + paths.Length
                    + " · " + atlasText + " · " + procText
                    + " → " + string.Join(" | ", bad.ToArray()));
            }
            return bad.ToArray();
        }

        // ------------------------------------------------------------------
        // 基础
        // ------------------------------------------------------------------

        /// <summary>
        /// 按路径取一张 UI Sprite（带缓存）。图集里有这张图就用图集（rect / pivot / border 全部来自清单，
        /// **只有被取用时才建 sprite**）；图集没启用 / 清单里没有该图就退回逐张 `Resources.Load`。
        /// <paramref name="border"/> 只在「按 Texture2D 兜底」和「清单没写 border」两条路上用到。
        /// </summary>
        public static Sprite Get(string path, Vector4 border)
        {
            bool ignored;
            Sprite sprite = GetWithSource(path, border, out ignored);
            if (sprite != null || string.IsNullOrEmpty(path) || path == "UI/avatar-default" ||
                !path.StartsWith("UI/avatar-", System.StringComparison.Ordinal)) return sprite;
            // Missing character artwork may use another gallery head, never the account/default portrait.
            for (int i = 0; i < Presentation.SkinCatalog.Count; i++)
            {
                sprite = GetWithSource(Presentation.SkinCatalog.AvatarPathAt(i), border, out ignored);
                if (sprite != null) return sprite;
            }
            return null;
        }

        /// <summary>同 <see cref="Get"/>，额外告诉调用方这一张是「图集来的」（true）还是「单图来的」（false）。</summary>
        public static Sprite GetWithSource(string path, Vector4 border, out bool fromAtlas)
        {
            fromAtlas = false;
            if (string.IsNullOrEmpty(path)) return null;
            // Resolve the independent skin before cache / atlas lookup so old atlas pixels cannot win.
            ApplySnake2Override(ref path, ref border);
            if (_cache == null) _cache = new Dictionary<string, Sprite>();
            Sprite cached;
            if (_cache.TryGetValue(path, out cached))
            {
                if (cached != null && _atlasSprites != null && _atlasSprites.ContainsKey(path)) fromAtlas = true;
                return cached;
            }

            Sprite sprite = FromAtlas(path, border);
            if (sprite != null)
            {
                fromAtlas = true;
            }
            else
            {
                sprite = Load(path, border);
            }

            _cache[path] = sprite;
            if (sprite == null)
            {
                if (_failed == null) _failed = new List<string>();
                if (!_failed.Contains(path)) _failed.Add(path);
            }
            return sprite;
        }

        /// <summary>
        /// Snake2 皮肤总开关（本轮新增，默认 true）。false = 上面那个 override 直接返回，全部业务键
        /// 回到旧深蓝套 —— 这就是 <c>docs/art-bible/SNAKE2_SKIN.md</c> 里写的回退路径；
        /// 运行中热切会让已缓存的 sprite 混用新旧两套，所以回退请在**进 Play / 打包之前**置 false。
        /// </summary>
        public static bool Snake2Enabled = true;

        /// <summary>
        /// Snake2 皮肤的**唯一接管点**（2026-11-30）：把业务键改写成 `UI/Snake2/&lt;name&gt;`，并带上清单
        /// `art-bake/snake2-ui/manifest.json` 里的 9-slice border。皮肤来源、已失效 / fallback 素材清单、
        /// 以及「怎么退回旧皮」见 **`docs/art-bible/SNAKE2_SKIN.md`**：把 <see cref="Snake2Enabled"/> 设成
        /// false 就整体退回旧深蓝套 —— 旧素材一张都没删，回退不需要改任何界面代码。
        /// Keep business-facing keys stable; Snake2 sprites are standalone, outside the old atlas.
        /// </summary>
        private static void ApplySnake2Override(ref string path, ref Vector4 border)
        {
            if (!Snake2Enabled) return;
            string name;
            float slice;
            switch (path)
            {
                case BtnSqNormalPath: name = "button-normal"; slice = 46f; break;
                case BtnSqFocusPath: name = "button-focus"; slice = 46f; break;
                case BtnSqPressedPath: name = "button-pressed"; slice = 46f; break;
                case BtnSqDisabledPath: name = "button-disabled"; slice = 46f; break;
                case BtnSqFocusGlowPath: name = "button-glow"; slice = 62f; break;
                case PanelMainPath: name = "panel-main"; slice = 48f; break;
                case PanelSubPath: name = "panel-sub"; slice = 56f; break;
                case PanelBoardPath: name = "panel-board"; slice = 28f; break;
                case PanelLivePath: name = "panel-live"; slice = 28f; break;
                case CardModePath: name = "card-mode"; slice = 56f; break;
                case CellBasePath: name = "cell-base"; slice = 32f; break;
                case CellSelectedPath: name = "cell-selected"; slice = 32f; break;
                case CellLockedPath: name = "cell-locked"; slice = 32f; break;
                // ---- 本轮补完的 8 张（Chip 是接管旧键，其余是新增键）----
                case ChipPath: name = "chip"; slice = 30f; break;
                case FrameReadyCyanPath: name = "frame-ready-cyan"; slice = 52f; break;
                case FrameReadyBluePath: name = "frame-ready-blue"; slice = 44f; break;
                case BtnPauseNativePath: name = "button-pause-native"; slice = 49f; break;
                case BtnResultNativePath: name = "button-result-native"; slice = 62f; break;
                case RowNormalPath: name = "row-normal"; slice = 26f; break;
                case RowSelectedPath: name = "row-selected"; slice = 26f; break;
                case RowHudSelectedPath: name = "row-hud-selected"; slice = 22f; break;
                default: return;
            }
            path = "UI/Snake2/" + name;
            border = new Vector4(slice, slice, slice, slice);
        }

        /// <summary>已经尝试加载过的路径里失败的那些（诊断 / 断言用，返回内部列表的副本）。</summary>
        public static string[] FailedPaths()
        {
            if (_failed == null) return new string[0];
            return _failed.ToArray();
        }

        /// <summary>已从图集建出来的 sprite 数量（懒加载口径：只有取用过的才算）。</summary>
        public static int AtlasSpriteCount()
        {
            return _atlasSprites == null ? 0 : _atlasSprites.Count;
        }

        /// <summary>图集清单条数（0 = 图集没启用）。</summary>
        public static int AtlasManifestCount()
        {
            return _atlasDefs == null ? 0 : _atlasDefs.Count;
        }

        /// <summary>图集里拿不到、最后走了单图的路径（诊断用；空数组 = 全部命中图集）。</summary>
        public static string[] AtlasMisses()
        {
            if (_atlasFallback == null) return new string[0];
            return _atlasFallback.ToArray();
        }

        // ------------------------------------------------------------------
        // 取用 —— 程序化图集（UiKit 的 7 张运行时贴图）
        // ------------------------------------------------------------------

        /// <summary>
        /// 按 sprite 名从程序化图集取一张（`ui_white` / `ui_circle` / `ui_round_8` /
        /// `ui_edge_fade_168x245`）。返回 null = 图集没启用 / 没这张 / 建失败 → 调用方自己运行时生成。
        /// **只有被取用的那张才 Sprite.Create**（懒加载，和其它图集一路口径）。
        /// </summary>
        public static Sprite Proc(string name)
        {
            if (ProcAtlasDisabled || string.IsNullOrEmpty(name)) return null;
            EnsureProcAtlas();
            if (!_procOk || _procDefs == null || _procTex == null) return null;
            return FromProc(name);
        }

        /// <summary>圆角矩形（半径 = <paramref name="radius"/>，九宫格 border 同半径）。</summary>
        public static Sprite ProcRound(int radius)
        {
            return Proc("ui_round_" + radius);
        }

        /// <summary>四边渐隐遮罩（按面板像素尺寸，只有烘进图集的那两档命中）。</summary>
        public static Sprite ProcEdgeFade(int width, int height)
        {
            return Proc("ui_edge_fade_" + width + "x" + height);
        }

        /// <summary>已从程序化图集建出来的 sprite 数量（懒加载口径）。</summary>
        public static int ProcAtlasSpriteCount()
        {
            return _procSprites == null ? 0 : _procSprites.Count;
        }

        /// <summary>程序化图集清单条数（0 = 没启用）。</summary>
        public static int ProcAtlasManifestCount()
        {
            return _procDefs == null ? 0 : _procDefs.Count;
        }

        /// <summary>清空缓存（编辑器里重导素材后能让下一帧重新 Load；真机不需要调）。</summary>
        public static void ClearCache()
        {
            if (_cache != null) _cache.Clear();
            if (_failed != null) _failed.Clear();
            if (_atlasSprites != null) _atlasSprites.Clear();
            if (_atlasFallback != null) _atlasFallback.Clear();
            _logoTrimmed = null;
            _modeCard = null;
            _atlasTried = false;
            _atlasOk = false;
            _atlasTex = null;
            _atlasDefs = null;

            if (_procSprites != null) _procSprites.Clear();
            _procTried = false;
            _procOk = false;
            _procTex = null;
            _procDefs = null;
            if (_focusGlows != null) _focusGlows.Clear();
        }

        // ------------------------------------------------------------------
        // 图集
        // ------------------------------------------------------------------

        /// <summary>
        /// 加载图集纹理 + 清单（只做一次）。任何一步失败都只打一条 warning 并把 <see cref="_atlasOk"/>
        /// 置 false —— 之后所有取用自动走单图，**不会**半途花屏。
        /// </summary>
        private static void EnsureAtlas()
        {
            if (_atlasTried) return;
            _atlasTried = true;

            Texture2D tex;
            Dictionary<string, AtlasEntry> defs;
            int manifestCount;
            int skipped;
            if (!LoadAtlas(AtlasPath, "resource", out tex, out defs, out manifestCount, out skipped)) return;

            _atlasTex = tex;
            _atlasDefs = defs;
            _atlasSprites = new Dictionary<string, Sprite>(defs.Count);
            _atlasFallback = new List<string>();
            _atlasOk = true;
            Debug.Log("[UI] 图集已启用：" + tex.name + " " + tex.width + "x" + tex.height
                + " · 清单 " + manifestCount + " 条（可用 " + defs.Count + (skipped > 0 ? "，跳过 " + skipped : string.Empty)
                + "）· 懒加载：只有取用到的才 Sprite.Create");
        }

        /// <summary>
        /// 加载程序化图集（只做一次）。失败只打一条 warning 并保持 <c>_procOk = false</c> ——
        /// UiKit 随后退回运行时生成那 7 张贴图：**界面像素完全不变，只是多几张纹理、多几个 draw call**。
        /// </summary>
        private static void EnsureProcAtlas()
        {
            if (_procTried) return;
            _procTried = true;

            Texture2D tex;
            Dictionary<string, AtlasEntry> defs;
            int manifestCount;
            int skipped;
            if (!LoadAtlas(ProcAtlasPath, "name", out tex, out defs, out manifestCount, out skipped)) return;

            _procTex = tex;
            _procDefs = defs;
            _procSprites = new Dictionary<string, Sprite>(defs.Count);
            _procOk = true;
            Debug.Log("[UI] 程序化图集已启用：" + tex.name + " " + tex.width + "x" + tex.height
                + " · 清单 " + manifestCount + " 条（可用 " + defs.Count + (skipped > 0 ? "，跳过 " + skipped : string.Empty)
                + "）· 圆角 / 圆形 / 渐隐不再 new Texture2D");
        }

        /// <summary>
        /// 一张图集（纹理 + 同基名 .json 清单）的加载与解析：主图集和程序化图集共用这一份。
        /// <paramref name="keyField"/> = 清单里当查询键的字段名 —— 主图集用 "resource"
        /// （`UI/panel-main`），程序化图集用 "name"（`ui_round_8`）。
        /// 返回 false = 不可用（已打 warning），调用方保持各自的回退路径（单图 / 运行时生成）。
        /// </summary>
        private static bool LoadAtlas(string path, string keyField, out Texture2D tex,
            out Dictionary<string, AtlasEntry> defs, out int manifestCount, out int skipped)
        {
            tex = null;
            defs = null;
            manifestCount = 0;
            skipped = 0;

            TextAsset json = null;
            try
            {
                tex = Resources.Load<Texture2D>(path);
            }
            catch (System.Exception)
            {
                tex = null;
            }
            try
            {
                json = Resources.Load<TextAsset>(path);
                if (json == null)
                {
                    // 同名 png + json 在 Resources 里有可能是「只认一个」：退一步按类型全量扫那个目录
                    // （UI 目录里的 TextAsset 只有图集清单，代价可忽略），按名字精确命中。
                    string leaf = path;
                    int slash = leaf.LastIndexOf('/');
                    if (slash >= 0) leaf = leaf.Substring(slash + 1);
                    TextAsset[] all = Resources.LoadAll<TextAsset>("UI");
                    for (int i = 0; i < all.Length; i++)
                    {
                        if (all[i] != null && all[i].name == leaf) { json = all[i]; break; }
                    }
                }
            }
            catch (System.Exception)
            {
                json = null;
            }

            if (tex == null)
            {
                Debug.LogWarning("[UI] 图集纹理缺失：" + path + " → 回退逐张单图（界面不受影响，draw call 会多）");
                return false;
            }
            if (json == null)
            {
                Debug.LogWarning("[UI] 图集清单缺失：" + path + ".json → 回退逐张单图（界面不受影响，draw call 会多）");
                return false;
            }

            JsonValue root = null;
            try
            {
                root = Json.Parse(json.text);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[UI] 图集清单解析失败：" + e.Message + " → 回退逐张单图");
                return false;
            }
            JsonValue arr = root == null ? null : root.Get("sprites");
            if (arr == null || arr.Count == 0)
            {
                Debug.LogWarning("[UI] 图集清单为空：" + path + " → 回退逐张单图");
                return false;
            }
            int manifestW = root.Int("width", 0);
            int manifestH = root.Int("height", 0);
            if (tex.width != manifestW || tex.height != manifestH)
            {
                // 尺寸对不上 = rect 会指到别的图，宁可不用
                Debug.LogWarning("[UI] 图集尺寸不符（纹理 " + tex.width + "x" + tex.height
                    + " vs 清单 " + manifestW + "x" + manifestH + "）→ 回退逐张单图");
                return false;
            }

            Dictionary<string, AtlasEntry> built = new Dictionary<string, AtlasEntry>(arr.Count);
            int skip = 0;
            for (int i = 0; i < arr.Count; i++)
            {
                JsonValue item = arr.items[i];
                if (item == null) { skip++; continue; }
                string key = item.Str(keyField, null);
                JsonValue rectNode = item.Get("rect");
                if (string.IsNullOrEmpty(key) || rectNode == null) { skip++; continue; }

                float x = rectNode.Num("x", 0f);
                float y = rectNode.Num("y", 0f);
                float w = rectNode.Num("w", 0f);
                float h = rectNode.Num("h", 0f);
                if (w <= 0f || h <= 0f) { skip++; continue; }
                if (x < 0f || y < 0f || x + w > tex.width + 0.5f || y + h > tex.height + 0.5f)
                {
                    skip++;
                    continue;
                }

                AtlasEntry e = new AtlasEntry();
                e.name = item.Str("name", key);
                e.resource = item.Str("resource", key);
                e.rect = new Rect(x, y, w, h);

                JsonValue pivotNode = item.Get("pivot");
                e.pivot = pivotNode == null
                    ? new Vector2(0.5f, 0.5f)
                    : new Vector2(pivotNode.Num("x", 0.5f), pivotNode.Num("y", 0.5f));

                JsonValue borderNode = item.Get("border");
                e.border = borderNode == null
                    ? Vector4.zero
                    : new Vector4(borderNode.Num("l", 0f), borderNode.Num("b", 0f),
                                  borderNode.Num("r", 0f), borderNode.Num("t", 0f));

                e.ppu = item.Num("ppu", 100f);
                built[key] = e;
            }

            defs = built;
            manifestCount = arr.Count;
            skipped = skip;
            return true;
        }

        /// <summary>
        /// 从图集建（或取缓存）一张 sprite。<paramref name="border"/> 只在清单没写 border 时兜底。
        /// 返回 null = 图集没这张图 / 建失败 → 调用方走单图。
        /// </summary>
        private static Sprite FromAtlas(string path, Vector4 border)
        {
            EnsureAtlas();
            if (!_atlasOk || _atlasDefs == null || _atlasTex == null) return null;
            if (IsStandaloneOnly(path))
            {
                // 图集里这条是**换卡前**烤的（见 StandaloneOnly 的说明）：让这一张固定走单图。
                NoteAtlasMiss(path);
                return null;
            }

            AtlasEntry def;
            if (!_atlasDefs.TryGetValue(path, out def))
            {
                NoteAtlasMiss(path);
                return null;
            }

            Sprite built;
            if (_atlasSprites.TryGetValue(path, out built)) return built;

            try
            {
                Rect rect = def.rect;
                Vector2 pivot = def.pivot;

                Vector4 b = border;
                if (def.border.x != 0f || def.border.y != 0f || def.border.z != 0f || def.border.w != 0f)
                {
                    b = def.border;
                }
                // border 不能超过 sprite 本身（Unity 会直接抛异常）
                if (b.x < 0f || b.y < 0f || b.z < 0f || b.w < 0f
                    || b.x + b.z > rect.width + 0.5f
                    || b.y + b.w > rect.height + 0.5f)
                {
                    b = Vector4.zero;
                }
                if (pivot.x < 0f || pivot.x > 1f || pivot.y < 0f || pivot.y > 1f) pivot = new Vector2(0.5f, 0.5f);

                float ppu = def.ppu > 0f ? def.ppu : 100f;
                Sprite sp = Sprite.Create(_atlasTex, rect, pivot, ppu, 0, SpriteMeshType.FullRect, b);
                sp.name = "ui_atlas_" + def.name;
                _atlasSprites[path] = sp;
                return sp;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[UI] 图集建 sprite 失败：" + path + " → 回退单图（" + e.Message + "）");
                NoteAtlasMiss(path);
                return null;
            }
        }

        private static void NoteAtlasMiss(string path)
        {
            if (_atlasFallback == null) _atlasFallback = new List<string>();
            if (!_atlasFallback.Contains(path)) _atlasFallback.Add(path);
        }

        /// <summary>
        /// 从程序化图集建（或取缓存）一张 sprite。和 <see cref="FromAtlas"/> 的唯一区别：
        /// 键是 sprite 名、**border 一律取清单里的值**（圆角贴图的九宫格切片就是它的半径，
        /// 不能被调用方传进来的 0 覆盖），sprite 名字保持和运行时生成的那张一模一样
        /// （`ui_round_8`），这样日志 / A-B 取证工具都能按名字对上。
        /// </summary>
        private static Sprite FromProc(string name)
        {
            Sprite cached;
            if (_procSprites.TryGetValue(name, out cached)) return cached;

            AtlasEntry def;
            if (!_procDefs.TryGetValue(name, out def))
            {
                _procSprites[name] = null;      // 记住「没有」，不每帧重查
                return null;
            }

            try
            {
                Rect rect = def.rect;
                Vector2 pivot = def.pivot;
                Vector4 b = def.border;
                // border 不能超过 sprite 本身（Unity 会直接抛异常）
                if (b.x < 0f || b.y < 0f || b.z < 0f || b.w < 0f
                    || b.x + b.z > rect.width + 0.5f
                    || b.y + b.w > rect.height + 0.5f)
                {
                    b = Vector4.zero;
                }
                if (pivot.x < 0f || pivot.x > 1f || pivot.y < 0f || pivot.y > 1f) pivot = new Vector2(0.5f, 0.5f);

                float ppu = def.ppu > 0f ? def.ppu : 100f;
                Sprite sp = Sprite.Create(_procTex, rect, pivot, ppu, 0, SpriteMeshType.FullRect, b);
                sp.name = def.name;
                _procSprites[name] = sp;
                return sp;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[UI] 程序化图集建 sprite 失败：" + name + " → 回退运行时生成（" + e.Message + "）");
                _procSprites[name] = null;
                return null;
            }
        }

        /// <summary>真的去 Resources 取一次：先按 Sprite（带 .meta 的 border），再按 Texture2D + 显式 border。</summary>
        private static Sprite Load(string path, Vector4 border)
        {
            try
            {
                Sprite imported = Resources.Load<Sprite>(path);
                if (imported != null) return imported;
            }
            catch (System.Exception)
            {
                // 导入类型不是 Sprite / Resources 不可用：落到 Texture2D 兜底
            }

            try
            {
                Texture2D tex = Resources.Load<Texture2D>(path);
                if (tex == null) return null;
                Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f),
                    100f, 0, SpriteMeshType.FullRect, border);
                sp.name = "ui_" + path;
                return sp;
            }
            catch (System.Exception)
            {
                return null;
            }
        }
    }
}
