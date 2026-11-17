using System;

namespace PoseSnake.UI
{
    /// <summary>
    /// 一套 HUD 布局的开关与锚点（全部是 0~1 的屏幕归一化坐标，纯值类型，方便离线断言）。
    /// 玩法职责：单人与双人（左右镜像）的显示规则只在这里算一次 —— 谁是左、谁是右、
    /// 哪些 2P 元素该出现、镜像框和名次块各自的锚点在哪 —— 视图层照抄，不许自己再判人数。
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

        /// <summary>1P 镜像框中心 x（归一化）。</summary>
        public float Mirror1X;

        /// <summary>2P 镜像框中心 x（双人时与 1P 关于屏幕中心镜像，单人时等于 1P）。</summary>
        public float Mirror2X;

        /// <summary>1P 名次块中心 x。</summary>
        public float Rank1X;

        /// <summary>2P 名次块中心 x。</summary>
        public float Rank2X;

        /// <summary>剩余时间块中心 x（恒在屏幕中间）。</summary>
        public float TimeX;

        /// <summary>状态条右边缘 x（1 = 贴右）。</summary>
        public float StatusX;
    }

    /// <summary>
    /// 纯 C# 的界面尺寸 / 缩放 / 结算对位数学（不依赖 UnityEngine）。
    /// 玩法职责：
    ///   · 参考分辨率 1920×1080 的固定尺寸与边距；
    ///   · 逻辑像素 = 设备像素 / uiScale（约束：uiScale = min(w/1920, h/1080)），再交给相机视口；
    ///   · 结算成绩牌 8 个格子的中心必须与舞台 8 根蛇柱对齐（Web 用 --result-rows-w 做的同一件事）。
    /// </summary>
    public static class UiLayout
    {
        /// <summary>参考分辨率宽（CanvasScaler 与全部尺寸都以它为单位）。</summary>
        public const float RefW = 1920f;

        /// <summary>参考分辨率高。</summary>
        public const float RefH = 1080f;

        /// <summary>屏幕四边安全边距。</summary>
        public const float Edge = 24f;

        /// <summary>顶部界面带高度（镜像框 + 时间 + 名次都在这条带里）。</summary>
        public const float BandH = 148f;

        /// <summary>镜像框宽。</summary>
        public const float MirrorW = 240f;

        /// <summary>镜像框高。</summary>
        public const float MirrorH = 118f;

        /// <summary>剩余时间块宽。</summary>
        public const float TimeW = 320f;

        /// <summary>剩余时间块高。</summary>
        public const float TimeH = 92f;

        /// <summary>名次块宽。</summary>
        public const float RankW = 220f;

        /// <summary>名次块高。</summary>
        public const float RankH = 62f;

        /// <summary>道具条宽。</summary>
        public const float BuffW = 204f;

        /// <summary>单枚道具条高。</summary>
        public const float BuffH = 30f;

        /// <summary>小地图宽（4800:2700 = 16:9）。</summary>
        public const float MinimapW = 220f;

        /// <summary>小地图高。</summary>
        public const float MinimapH = 124f;

        /// <summary>实时榜单宽。</summary>
        public const float LeaderW = 348f;

        /// <summary>实时榜单单行高。</summary>
        public const float LeaderRowH = 30f;

        /// <summary>实时榜单表头高。</summary>
        public const float LeaderHeadH = 28f;

        /// <summary>局内信息卡宽（展开时）。</summary>
        public const float InfoW = 430f;

        /// <summary>局内信息卡高（单人）。</summary>
        public const float InfoH = 128f;

        /// <summary>底部按键提示条高。</summary>
        public const float PadH = 40f;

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

        /// <summary>单人 / 双人的 HUD 布局（双人全部左右镜像；单人隐藏 2P 元素）。</summary>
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
            h.TimeX = 0.5f;
            h.StatusX = 1f - Edge / RefW;
            h.Mirror1X = (Edge + MirrorW * 0.5f) / RefW;
            h.Mirror2X = 1f - h.Mirror1X;
            if (h.Split)
            {
                // 双人：[镜像1][1P 名次][时间][2P 名次][镜像2]，严格左右镜像
                h.Rank1X = 0.30f;
                h.Rank2X = 0.70f;
            }
            else
            {
                h.Rank1X = (RefW - Edge - RankW * 0.5f) / RefW;
                h.Rank2X = h.Rank1X;
            }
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

        /// <summary>提示条 / success toast 的居中 y（距底部）。</summary>
        public static float ToastY()
        {
            return Edge + PadH + 14f;
        }
    }
}
