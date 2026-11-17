using System;

namespace PoseSnake.UI
{
    /// <summary>
    /// 一套 HUD 布局的开关、栅格尺寸与锚点（锚点全部是 0~1 的屏幕归一化坐标，尺寸是画布参考像素，纯值类型，方便离线断言）。
    /// 玩法职责：单人与双人（左右镜像）的显示规则只在这里算一次 —— 谁是左、谁是右、
    /// 哪些 2P 元素该出现、镜像框和名次块各自的锚点在哪、字号该用哪一档 —— 视图层照抄，不许自己再判人数。
    /// 尺寸口径 = Web 原版 style.css 2181-2690 行（--ui-h / --arena-safe-x / --ui-cam-w / --ui-rank-w 与 data-split=2 覆盖）。
    /// </summary>
    public struct HudLayout
    {
        /// <summary>实际参与布局的真人数量（1 / 2）。</summary>
        public int PlayerCount;

        /// <summary>分屏块数（= PlayerCount）。</summary>
        public int Panes;

        /// <summary>是否双人左右分屏。</summary>
        public bool Split;

        /// <summary>是否显示 2P 镜像框（双人才有）。</summary>
        public bool ShowMirror2;

        /// <summary>是否显示 2P 名次块。</summary>
        public bool ShowRank2;

        /// <summary>是否显示 2P 道具条。</summary>
        public bool ShowBuff2;

        /// <summary>界面带左右内边距（单人 90 / 双人 56）。</summary>
        public float SafeX;

        /// <summary>栅格列间距（单人 18 / 双人 14）。</summary>
        public float Gap;

        /// <summary>镜像框宽（单人 320 / 双人 268）。</summary>
        public float MirrorW;

        /// <summary>镜像框高（16:9）。</summary>
        public float MirrorH;

        /// <summary>名次栏宽（单人 300 / 双人 250）。</summary>
        public float RankColW;

        /// <summary>倒计时「剩余」字号（单人 36 / 双人 28）。</summary>
        public int TimeKeySize;

        /// <summary>倒计时数字字号（单人 120 / 双人 96）。</summary>
        public int TimeValueSize;

        /// <summary>名次标题字号（单人 36 / 双人 24）。</summary>
        public int RankKeySize;

        /// <summary>名次数字字号（单人 96 / 双人 66）。</summary>
        public int RankValueSize;

        /// <summary>「共 N 位玩家」字号（单人 24 / 双人 19）。</summary>
        public int RankTotalSize;

        /// <summary>升降箭头字号（单人 36 / 双人 26）。</summary>
        public int ArrowSize;

        /// <summary>1P 镜像框中心 x（归一化）。</summary>
        public float Mirror1X;

        /// <summary>2P 镜像框中心 x（双人时与 1P 关于屏幕中心镜像，单人时等于 1P）。</summary>
        public float Mirror2X;

        /// <summary>1P 名次块中心 x。</summary>
        public float Rank1X;

        /// <summary>2P 名次块中心 x。</summary>
        public float Rank2X;

        /// <summary>剩余时间块中心 x（栅格中间栏的中心）。</summary>
        public float TimeX;

        /// <summary>倒计时舱（原版 #hud）左边缘 x（归一化）。</summary>
        public float TimeBandX0;

        /// <summary>倒计时舱右边缘 x（归一化）。</summary>
        public float TimeBandX1;

        /// <summary>状态条右边缘 x（1 = 贴右）。</summary>
        public float StatusX;
    }

    /// <summary>
    /// 纯 C# 的界面尺寸 / 缩放 / 结算对位数学（不依赖 UnityEngine）。
    /// 玩法职责：
    ///   · 参考分辨率 1920×1080 的固定尺寸与边距（HUD 的每一项都对着 Web 原版 style.css 的 px 值）；
    ///   · 逻辑像素 = 设备像素 / uiScale（约束：uiScale = min(w/1920, h/1080)），再交给相机视口；
    ///   · 结算成绩牌 8 个格子的中心必须与舞台 8 根蛇柱对齐（Web 用 --result-rows-w 做的同一件事）。
    /// </summary>
    public static class UiLayout
    {
        /// <summary>参考分辨率宽（CanvasScaler 与全部尺寸都以它为单位）。</summary>
        public const float RefW = 1920f;

        /// <summary>参考分辨率高。</summary>
        public const float RefH = 1080f;

        /// <summary>屏幕四边安全边距（标题 / 设置 / 启动层用；界面带另有一套 Web 的 --arena-safe-x）。</summary>
        public const float Edge = 24f;

        // ------------------------------------------------------------------
        // 界面带（Web style.css 2181-2690：--ui-h / --arena-safe-x / --safe / --ui-cam-w / --ui-rank-w）
        // ------------------------------------------------------------------

        /// <summary>
        /// 顶部界面带高度 = Web <c>--ui-h: 200px</c>。
        /// 原版 <c>#arena { top: var(--ui-h) }</c>，界面带是**整屏宽、实底、物理占位**的一条，
        /// 战场只在它下面渲染；本工程相机视口仍铺满全屏（Presentation 不归 UI 管），
        /// 所以这里先用 200px 实底带把画面上沿物理遮住，等相机视口按这条线收缩后战场可视区才与 Web 完全一致。
        /// </summary>
        public const float BandH = 200f;

        /// <summary>界面带左右内边距 = Web <c>--arena-safe-x: 90px</c>。</summary>
        public const float SafeX = 90f;

        /// <summary>悬浮控件安全边距 = Web <c>--safe: clamp(18px, 2.4vw, 44px)</c> 在 1920 宽下的上界。</summary>
        public const float Safe = 44f;

        /// <summary>单人三栏栅格间距 = Web <c>column-gap: 18px</c>。</summary>
        public const float BandGap = 18f;

        /// <summary>双人五栏栅格间距 = Web <c>body[data-split="2"] column-gap: 14px</c>。</summary>
        public const float BandGapSplit = 14f;

        /// <summary>单人左栏宽 = Web <c>--ui-side: 340px</c>。</summary>
        public const float CamColW = 340f;

        /// <summary>单人右栏宽 = Web <c>--ui-rank-w: 300px</c>。</summary>
        public const float RankColW = 300f;

        /// <summary>双人左右内边距 = Web <c>body[data-split="2"] padding: 0 56px</c>。</summary>
        public const float SplitSafeX = 56f;

        /// <summary>双人名次栏宽 = Web <c>body[data-split="2"] --ui-rank-w: 250px</c>。</summary>
        public const float SplitRankColW = 250f;

        /// <summary>镜像框宽 = Web <c>--ui-cam-w: 320px</c>（单人）。</summary>
        public const float MirrorW = 320f;

        /// <summary>镜像框高 = 320 × 0.5625 = 180（16:9；Web <c>height: calc(var(--ui-cam-w) * 0.5625)</c>）。</summary>
        public const float MirrorH = 180f;

        /// <summary>双人镜像框宽 = Web <c>body[data-split="2"] --ui-cam-w: 268px</c>。</summary>
        public const float SplitMirrorW = 268f;

        /// <summary>双人镜像框高 = 268 × 0.5625 = 150.75。</summary>
        public const float SplitMirrorH = 150.75f;

        /// <summary>剩余时间块宽（原版 #hud 占满中间栏；这里取够放下 120px 数字的宽度，居中摆放不受影响）。</summary>
        public const float TimeW = 520f;

        /// <summary>倒计时舱高 = Web <c>#uiBar #hud height: 150px</c>。</summary>
        public const float TimeH = 150f;

        /// <summary>剩余时间数字字号 = Web <c>#uiBar #hud .stat .v 120px/900</c>。</summary>
        public const int TimeValueSize = 120;

        /// <summary>「剩余」字号 = Web <c>#uiBar #hud .stat .k 36px/700</c>。</summary>
        public const int TimeKeySize = 36;

        /// <summary>双人档倒计时数字字号 = Web <c>body[data-split="2"] .stat .v 96px</c>。</summary>
        public const int TimeValueSizeSplit = 96;

        /// <summary>双人档「剩余」字号 = Web <c>body[data-split="2"] .stat .k 28px</c>。</summary>
        public const int TimeKeySizeSplit = 28;

        /// <summary>名次块宽（单人）= Web <c>--ui-rank-w: 300px</c>。</summary>
        public const float RankW = 300f;

        /// <summary>名次块高 = Web <c>.rank-block height: 150px</c>。</summary>
        public const float RankH = 150f;

        /// <summary>名次数字字号 = Web <c>.rank-v 96px/900</c>。</summary>
        public const int RankValueSize = 96;

        /// <summary>名次标题字号 = Web <c>.rank-k 36px/700</c>。</summary>
        public const int RankKeySize = 36;

        /// <summary>「共 N 位玩家」字号 = Web <c>.rank-total 24px</c>。</summary>
        public const int RankTotalSize = 24;

        /// <summary>双人档名次数字字号 = Web <c>body[data-split="2"] .rank-v 66px</c>。</summary>
        public const int RankValueSizeSplit = 66;

        /// <summary>双人档名次标题字号 = Web <c>body[data-split="2"] .rank-k 24px</c>。</summary>
        public const int RankKeySizeSplit = 24;

        /// <summary>双人档「共 N 位玩家」字号 = Web <c>body[data-split="2"] .rank-total 19px</c>。</summary>
        public const int RankTotalSizeSplit = 19;

        /// <summary>名次升降箭头字号 = Web <c>.rank-arrow 36px/900</c>。</summary>
        public const int ArrowSize = 36;

        /// <summary>双人档箭头字号（按名次数字同比例缩一档）。</summary>
        public const int ArrowSizeSplit = 26;

        /// <summary>实时榜单宽 = Web <c>.leaderboard</c> TV skin <c>width: 226px</c>。</summary>
        public const float LeaderW = 226f;

        /// <summary>实时榜单单行高（原版 .lb-row 12px 字 + padding 4/6 + 行距 3 ≈ 17px）。</summary>
        public const float LeaderRowH = 17f;

        /// <summary>实时榜单表头高（原版 .lb-head 10px 字 + margin-bottom 7px + 上内边距 11px 的一半）。</summary>
        public const float LeaderHeadH = 22f;

        /// <summary>
        /// 实时榜单距屏幕上沿。原版 <c>.leaderboard { top: calc(var(--safe) + 204px) }</c>：204 是那条规则的偏移量，
        /// 在 1920 宽下 --safe = 44，实际落点是 248。审计口径给了「top: 204px」，
        /// 这里按 204 落地（= 界面带 200 的下沿 + 4），一个常量就能改成 248。
        /// </summary>
        public const float LeaderTop = 204f;

        /// <summary>榜单上内边距（Web <c>.leaderboard padding: 11px 12px 10px</c>）。</summary>
        public const float LeaderPadTop = 10f;

        /// <summary>榜单下内边距。</summary>
        public const float LeaderPadBottom = 11f;

        /// <summary>榜单左右内边距（Web padding 12px；行内再各留 6px）。</summary>
        public const float LeaderPadX = 12f;

        /// <summary>榜单总高 = 上内边距 + 表头 + rows 行 + 下内边距。</summary>
        public static float LeaderHeight(int rows)
        {
            int n = rows < 0 ? 0 : rows;
            return LeaderPadTop + LeaderHeadH + LeaderRowH * n + LeaderPadBottom;
        }

        /// <summary>榜单表头字号 = Web <c>.lb-head 10px</c>。</summary>
        public const int LeaderHeadSize = 10;

        /// <summary>榜单时间字号 = Web <c>.lb-head span:last-child 12px</c>。</summary>
        public const int LeaderTimeSize = 12;

        /// <summary>榜单行字号 = Web <c>.lb-row 12px</c>。</summary>
        public const int LeaderRowSize = 12;

        /// <summary>榜单性格标签字号 = Web <c>.lb-row .lb-style 10px</c>。</summary>
        public const int LeaderStyleSize = 10;

        /// <summary>榜单玩家徽标字号（1P / 2P，原版没有，分屏时才出现）。</summary>
        public const int LeaderBadgeSize = 9;

        /// <summary>小地图宽 = Web <c>render.js drawMinimap const W = 208</c>。</summary>
        public const float MinimapW = 208f;

        /// <summary>小地图高 = 208 × (worldH / worldW) = 117（世界 4800×2700，恰好 16:9）。</summary>
        public const float MinimapH = 117f;

        /// <summary>小地图左边距 = Web <c>drawMinimap const x = 22</c>。</summary>
        public const float MinimapLeft = 22f;

        /// <summary>小地图下边距 = Web <c>drawMinimap y = cssH - H - 30</c>。</summary>
        public const float MinimapBottom = 30f;

        /// <summary>小地图标题行高（原版画在小地图上方 10px 处的那行「3×3 地图」）。</summary>
        public const float MinimapHeadH = 16f;

        /// <summary>道具条宽（右下角「加速 / 磁铁」小条）。</summary>
        public const float BuffW = 204f;

        /// <summary>单枚道具条高。</summary>
        public const float BuffH = 30f;

        /// <summary>局内信息卡宽（展开时）。</summary>
        public const float InfoW = 430f;

        /// <summary>局内信息卡高（单人）。</summary>
        public const float InfoH = 128f;

        /// <summary>底部按键提示条高。</summary>
        public const float PadH = 40f;

        /// <summary>底部按键条左边距 = Web <c>.pad-bar left: calc(var(--safe) + 230px)</c>。</summary>
        public const float PadBarLeft = 274f;

        /// <summary>底部按键条下边距 = Web <c>.pad-bar bottom: var(--safe)</c>。</summary>
        public const float PadBarBottom = 44f;

        /// <summary>状态条尺寸（右上角「键盘模式 / 已暂停」小胶囊，原版没有，本工程放在界面带下方左侧）。</summary>
        public const float StatusW = 240f;
        public const float StatusH = 28f;

        /// <summary>标题画面主面板宽。</summary>
        public const float TitlePanelW = 980f;

        /// <summary>标题画面主面板高。</summary>
        public const float TitlePanelH = 900f;

        /// <summary>
        /// 结算顶部标题带高。原版 .result-top 是 padding 10 + 标题 34×1.15 + padding 16 ≈ 66px
        /// （style.css 1207 行 / index.html 457-465 行），中间整块留给蛇生长。
        /// </summary>
        public const float ResultTopH = 66f;

        /// <summary>结算底部成绩牌区域高（12 上留白 + 88 格 + 14 + 54 按钮 + 8 = 176，style.css 1243-1319 行）。</summary>
        public const float ResultBottomH = 176f;

        /// <summary>结算成绩牌单个格子高（3 色条 + 5 上留白 + 19/15/23 三行 + 6 下留白，原版一节行高）。</summary>
        public const float ResultCellH = 88f;

        /// <summary>成绩牌格子距底部带的底边（下面是「再来一局」+ 提示）。</summary>
        public const float ResultCellBottomY = 80f;

        /// <summary>结算标题字号（原版 clamp(24px, 2.4vw, 34px) 在 1920 宽度下的上界）。</summary>
        public const int ResultTitleSize = 34;

        /// <summary>结算副标题（最长 / 历史最佳）字号（style.css 2529 行 15px × uiScale）。</summary>
        public const int ResultStatsSize = 15;

        /// <summary>成绩牌三行字号（style.css 2535-2538 行：rank 19 / len 23 / name 15 / extra 11）。</summary>
        public const int ResultRankSize = 19;
        public const int ResultNameSize = 15;

        /// <summary>成绩牌名字一行的最大宽度（格子宽约 173，两侧各留 6；超长名字按它截断，不许溢出到隔壁格）。</summary>
        public const float ResultNameMaxW = 160f;
        public const int ResultLengthSize = 23;
        public const int ResultExtraSize = 11;

        /// <summary>成绩牌顶部色条厚度（style.css 1269 行 border-top: 3px）。</summary>
        public const float ResultBarH = 3f;

        /// <summary>默认成绩牌跨度（占屏宽的比例；与 Web 的 laneSpan 60% 一致）。</summary>
        public const float DefaultLaneSpan = 0.60f;

        /// <summary>逻辑像素换算用的 uiScale：min(w/1920, h/1080)，钳在 0.01 以上防止除零。</summary>
        public static float UiScale(float width, float height)
        {
            if (width < 1f) width = 1f;
            if (height < 1f) height = 1f;
            float s = Math.Min(width / RefW, height / RefH);
            return s < 0.01f ? 0.01f : s;
        }

        /// <summary>
        /// 逻辑像素视口（Boot 必须把它传给 ArenaPresenter.SetViewport）：
        /// 1920×1080 → 1920×1080；1280×720 → 1920×1080；1080×2340 → 1920×4160。
        /// 注意：这是「Canvas 参考空间」的像素，不是 Web 的 CSS px，见 CssLikeViewport 的说明。
        /// </summary>
        public static void LogicalViewport(float screenW, float screenH, out float logicalW, out float logicalH)
        {
            float scale = UiScale(screenW, screenH);
            logicalW = Math.Max(1f, screenW / scale);
            logicalH = Math.Max(1f, screenH / scale);
        }

        /// <summary>
        /// 与 Web 的 CSS px 同口径的逻辑尺寸（设备像素 → dp：px × 160 / dpi）。
        /// 为什么另给一份：GDD 5.3-II 的「视口短边 ≤ 620 进手机档」是按 CSS px 标定的；
        /// 1080×2340 的手机按 LogicalViewport 会得到 1920×4160（短边 1920 → 桌面档），
        /// 只有按 dpi 折算成 432×936 才会正确进手机档。dpi 不可用时退回 160（1:1）。
        /// </summary>
        public static void CssLikeViewport(float screenW, float screenH, float dpi, out float logicalW, out float logicalH)
        {
            if (dpi < 40f || float.IsNaN(dpi)) dpi = 160f;
            float density = dpi / 160f;
            logicalW = Math.Max(1f, screenW / density);
            logicalH = Math.Max(1f, screenH / density);
        }

        /// <summary>视口短边 ≤ 620 视为手机档（与 GameConfig.View.PhoneBreakCss 同值）。</summary>
        public static bool IsPhoneViewport(float width, float height)
        {
            return Math.Min(width, height) <= 620f;
        }

        /// <summary>
        /// 单人 / 双人的 HUD 布局。栅格与 Web 原版一一对应：
        ///   单人 = <c>340px | minmax(0,1fr) | 300px</c>，column-gap 18，padding 0 90；
        ///   双人 = <c>268 | 250 | 1fr | 250 | 268</c>，column-gap 14，padding 0 56。
        /// 全部按「左上角为原点、箭头右/下为正」的原版 px 算好后，再换成锚点归一化坐标。
        /// </summary>
        public static HudLayout Hud(int playerCount)
        {
            int n = playerCount >= 2 ? 2 : 1;
            HudLayout h = new HudLayout();
            h.PlayerCount = n;
            h.Panes = n;
            h.Split = n > 1;
            h.ShowMirror2 = h.Split;
            h.ShowRank2 = h.Split;
            h.ShowBuff2 = h.Split;
            h.StatusX = 1f - Safe / RefW;

            if (h.Split)
            {
                h.SafeX = SplitSafeX;
                h.Gap = BandGapSplit;
                h.MirrorW = SplitMirrorW;
                h.MirrorH = SplitMirrorH;
                h.RankColW = SplitRankColW;
                h.TimeKeySize = TimeKeySizeSplit;
                h.TimeValueSize = TimeValueSizeSplit;
                h.RankKeySize = RankKeySizeSplit;
                h.RankValueSize = RankValueSizeSplit;
                h.RankTotalSize = RankTotalSizeSplit;
                h.ArrowSize = ArrowSizeSplit;

                // 五栏：cam | rank | 1fr | rank2 | cam2 —— 两侧镜像框贴边，名次靠着中间倒计时
                float left = h.SafeX;
                float col = h.MirrorW + h.Gap + h.RankColW + h.Gap;
                h.Mirror1X = (left + h.MirrorW * 0.5f) / RefW;
                h.Rank1X = (left + h.MirrorW + h.Gap + h.RankColW * 0.5f) / RefW;
                h.Mirror2X = 1f - h.Mirror1X;
                h.Rank2X = 1f - h.Rank1X;
                h.TimeBandX0 = (left + col) / RefW;
                h.TimeBandX1 = 1f - h.TimeBandX0;
            }
            else
            {
                h.SafeX = SafeX;
                h.Gap = BandGap;
                h.MirrorW = MirrorW;
                h.MirrorH = MirrorH;
                h.RankColW = RankColW;
                h.TimeKeySize = TimeKeySize;
                h.TimeValueSize = TimeValueSize;
                h.RankKeySize = RankKeySize;
                h.RankValueSize = RankValueSize;
                h.RankTotalSize = RankTotalSize;
                h.ArrowSize = ArrowSize;

                // 三栏：cam(340) | 1fr | rank(300)。中间栏从「左栏宽 = --ui-side 340」后开始，
                // 不是从镜像框宽 320 后开始（320 只是 cam-box，栏里还留 20 的余量）。
                h.Mirror1X = (h.SafeX + h.MirrorW * 0.5f) / RefW;
                h.Rank1X = (RefW - h.SafeX - h.RankColW * 0.5f) / RefW;
                h.Mirror2X = h.Mirror1X;
                h.Rank2X = h.Rank1X;
                h.TimeBandX0 = (h.SafeX + CamColW + h.Gap) / RefW;
                h.TimeBandX1 = (RefW - h.SafeX - h.RankColW - h.Gap) / RefW;
            }

            h.TimeX = (h.TimeBandX0 + h.TimeBandX1) * 0.5f;
            return h;
        }

        /// <summary>成绩牌宽度 = 列距 × 8 / 7：这样 8 个等宽格子的中心刚好落在 8 根蛇柱的列心上。</summary>
        public static float ResultBoardWidth(float laneSpan)
        {
            if (laneSpan <= 0.0001f) return 1f;
            float step = laneSpan / 7f;
            float w = step * 8f;
            if (w < 0.5f) w = 0.5f;
            if (w > 1f) w = 1f;
            return w;
        }

        /// <summary>第 index 列（0 起）的列心 x（归一化；共 8 列，列距 = laneSpan / 7）。</summary>
        public static float ResultLaneCenter(float laneSpan, int index)
        {
            return 0.5f + (index - 3.5f) * (laneSpan / 7f);
        }

        /// <summary>成绩牌第 index 格（0 起）的中心 x（归一化；格子等宽，牌宽 = boardWidth）。</summary>
        public static float ResultCellCenter(float boardWidth, int index)
        {
            return 0.5f + (index - 3.5f) * (boardWidth / 8f);
        }

        /// <summary>舞台 8 根蛇柱在屏幕上的列距（占屏宽的比例）：列宽 × 7 / 视野宽。</summary>
        public static float ResultLaneSpan(float columnWidth, float viewWidth, int lanes)
        {
            if (viewWidth <= 0.0001f || lanes < 2) return DefaultLaneSpan;
            return (lanes - 1) * columnWidth / viewWidth;
        }

        /// <summary>提示条 / success toast 的居中 y（距底部；压在按键条上方，两者不重叠）。</summary>
        public static float ToastY()
        {
            return PadBarBottom + PadH + 10f;
        }
    }
}
