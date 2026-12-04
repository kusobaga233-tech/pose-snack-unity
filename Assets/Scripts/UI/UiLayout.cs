using System;

namespace PoseSnake.UI
{
    /// <summary>
    /// 一套 HUD 布局的开关与尺寸（纯值类型，方便离线断言）。
    /// 玩法职责：单人与双人（左右镜像）的显示规则只在这里算一次 ——
    /// 谁是左、谁是右、哪些 2P 元素该出现、镜头框多大、倒计时用哪一档字号 —— 视图层照抄，不许自己再判人数。
    /// </summary>
    public struct HudLayout
    {
        /// <summary>实际参与布局的真人数量（1 / 2）。</summary>
        public int PlayerCount;

        /// <summary>是否双人左右分屏。</summary>
        public bool Split;

        /// <summary>是否显示 2P 镜头框。</summary>
        public bool ShowMirror2;

        /// <summary>是否显示抬头带里玩家2 的大字号名次（双人 64px；单人整块不建）。</summary>
        public bool ShowRank2;

        /// <summary>是否显示 2P 道具条。</summary>
        public bool ShowBuff2;

        /// <summary>镜头框宽（竖版 0.6859）。</summary>
        public float MirrorW;

        /// <summary>镜头框高（竖版 0.6859）。</summary>
        public float MirrorH;

        /// <summary>抬头带中央倒计时的数字字号（单双人同为 <see cref="UiLayout.TopBandTimeValueSize"/> = 72 Bold）。</summary>
        public int TimeSize;

        /// <summary>抬头带里的大字号名次字号（单人 72 / 双人 64，见 UiLayout.TopBandRankSize*）。</summary>
        public int RankSize;
    }

    /// <summary>
    /// 纯 C# 的界面尺寸 / 缩放 / 结算对位数学（不依赖 UnityEngine）。
    /// 玩法职责：
    ///   · 参考分辨率 1920×1080 的固定尺寸与边距，全部对着用户线框图（镜头 / 倒计时 / 名次 / 榜单四块）；
    ///   · 逻辑像素 = 设备像素 / uiScale（约束：uiScale = min(w/1920, h/1080)），再交给相机视口；
    ///   · 结算成绩牌 8 个格子的中心必须与舞台 8 根蛇柱对齐（Web 用 --result-rows-w 做的同一件事）。
    /// 本轮布局（2026-11-30 第七轮：**顶部抬头带 = 网页版那套版式**，1P / 2P 同一套结构）：
    ///   · **抬头带**：全宽 1920 × 高 <see cref="TopBandH"/>（198 = 取景框 170 + 上下各 14）贴屏幕顶，竖向微渐变 + 底边 1px 亮线，
    ///     四角 L 形角标、带内 2 条（单人）/ 4 条（双人）竖直分隔线、中央下方一枚 8×8 菱形；
    ///   · **中央倒计时**：小字「剩余」20 + 数字「2:00」72 Bold，数字垂直居中于带内（竖直账见 TopBand*）；
    ///   · **大字号名次**（本轮重点）：单人只在屏幕右侧留一个右对齐的 `3 / 8`（72px、玩家1 色）；
    ///     双人左右各一个、分居中央倒计时两侧（左半屏右侧 `4 / 8` 右对齐、右半屏左侧 `5 / 8` 左对齐，64px）；
    ///     「1P 名次 / 2P 名次 / 我的名次 / 共 8 位玩家」这些标签与小字**一个都不显示**（节点也不再建）；
    ///   · LIVE 取景框 300×170 塞进带的左角 @(24,14)；双人右上同理（1596,14）——
    ///     HUD 实测尺寸的唯一出处是本文件的 LiveFrameW / LiveFrameH / LiveFrameTop（HudView.LiveW / LiveH 只是别名）；
    ///   · 左侧一列自上而下：**抬头带（含取景框）→ 道具条 206..302 → 设置胶囊 310..336 → 信息卡 344..（单人 448 / 双人 504）→ 状态胶囊（单人 456 / 双人 512）**；
    ///   · 框内提示文本留在取景框内、16px、底边距框底 34（= 让开框底 24 高的速度条后 10，见 HintBottomInset）；
    ///   · 实时榜右下角、右对齐（本轮不动）：前 3 名 30px / 不透明 1.0 / 行高 38，4~8 名 22px / 不透明 0.55 / 行高 30；
    ///   · 左下角只剩性能读数（默认隐藏）；按键条 / 小地图常量保留但不建节点。
    /// </summary>
    public static class UiLayout
    {
        /// <summary>参考分辨率宽（CanvasScaler 与全部尺寸都以它为单位）。</summary>
        public const float RefW = 1920f;

        /// <summary>参考分辨率高。</summary>
        public const float RefH = 1080f;

        /// <summary>屏幕四边安全边距（标题 / 设置 / 启动层用）。</summary>
        public const float Edge = 24f;

        // ------------------------------------------------------------------
        // 界面带
        // ------------------------------------------------------------------

        /// <summary>
        /// 顶部界面带高度 = <b>0</b>（线框图版本：那条 150px 的界面带整块取消）。
        /// 相机视口直接读本常量（ArenaPresenter → CameraRig.SetViewport 传的就是 BandH），
        /// 所以 150 → 0 会让战场从 1920×930 自动恢复成 1920×1080 全屏，相机代码一行都不用改。
        /// **不要再拿它当「抬头带有多高」**：本轮那条抬头带是 HUD 的**覆盖层**（战场仍是全屏 1920×1080），
        /// 高度见 <see cref="TopBandH"/>。两者刻意分开 —— 改 BandH 会改相机视口（本轮不许动 Presentation）。
        /// </summary>
        public const float BandH = 0f;

        // ------------------------------------------------------------------
        // 顶部抬头带（2026-11-30 第七轮：网页版那套版式；1P / 2P 同一套结构，只是双人左右各一份名次）
        //   **带高 = 取景框高 + 上下各 14**：参考图（Web `#uiBar`：带 200 / 相机 180 / 上下各 10）里
        //   相机是**整块装进带内**的，所以带高必须跟着相机走 —— 相机 300×170 → 带 14 + 170 + 14 = 198。
        //   用户原话里的「105」是按 2662 宽的参考图折算的估计值，装不下 170 高的相机；本轮按
        //   「能容纳摄像框、比例接近参考」为准（见 live 第 0 条例外说明）。
        //   竖向账（屏幕坐标，y 从头往下算）：
        //     0 .. 198    抬头带本体（全宽 1920）
        //     14 .. 184   取景框（左角 24 / 右角 1596，上下各留 14）
        //     197 .. 198  底边 1px 亮线
        //     四角 L 形角标：横 28×2 / 竖 2×28（左上 / 右上 / 左下 / 右下各一组）
        //     中央小菱形 8×8 旋转 45°，圆心 (960, 192) —— 下角正好压在 198 这条线上
        //     中央倒计时：数字墨迹 73..125（中点 99 = 带中心），「剩余」墨迹 53..67（与数字间隙 6）
        //   横向账（分组 = 相机 | 名次 | 中央 | 名次 | 相机）：
        //     分隔线 1px：单人 2 条（348 / 1572）；双人 4 条（348 / 790 / 1130 / 1572）
        //     中央倒计时块：810 .. 1110（宽 300，数字墨迹约 140 居中 → 890..1030）
        //     单人名次：右沿 1896（= 1920 - 24，与左侧相机左沿 24 对称），右对齐
        //     双人名次：玩家1 右沿 770 / 玩家2 左沿 1150（各离最近的分隔线 20），左右镜像
        //   为什么单人也是 2 条分隔线：348 把相机框那 348px 切出去，1572 是它的镜像 ——
        //   单人右端放名次的那块区域（1572..1896）宽度与左侧相机区完全一致。
        // ------------------------------------------------------------------

        /// <summary>抬头带高 = 198（= 取景框 14 + 170 + 14，贴屏幕顶、全宽 1920；战场不缩，仍是全屏）。</summary>
        public const float TopBandH = 198f;

        /// <summary>抬头带底边那条亮线的厚度（1px）。</summary>
        public const float TopBandLineH = 1f;

        /// <summary>L 形角标臂长（横臂 28 宽 / 竖臂 28 高）。</summary>
        public const float TopBandCornerLen = 28f;

        /// <summary>L 形角标线宽（2px）。</summary>
        public const float TopBandCornerThick = 2f;

        /// <summary>带内竖直分隔线宽（1px）。</summary>
        public const float TopBandDivW = 1f;

        /// <summary>带内竖直分隔线条数：单人 2 / 双人 4。</summary>
        public static int TopBandDivCount(bool split)
        {
            return split ? 4 : 2;
        }

        /// <summary>第 index 条竖直分隔线的左沿（屏幕 x）：单人取 {348, 1572}，双人取 {348, 790, 1130, 1572}。</summary>
        public static float TopBandDivX(int index, bool split)
        {
            if (split)
            {
                if (index <= 0) return TopBandDivCamX;
                if (index == 1) return TopBandDivLeftX;
                if (index == 2) return TopBandDivRightX;
                return TopBandDivCamRightX;
            }
            return index <= 0 ? TopBandDivCamX : TopBandDivCamRightX;
        }

        /// <summary>相机框右沿 + 24 = 348（双人时也是玩家1 名次区与相机之间的那条）。</summary>
        public const float TopBandDivCamX = 348f;

        /// <summary>单人 / 双人右端那条分隔线 = 1920 - 24 - 300 - 24 = 1572（与 <see cref="TopBandDivCamX"/> 镜像）。</summary>
        public const float TopBandDivCamRightX = 1572f;

        /// <summary>中央倒计时块宽 300（810..1110）。</summary>
        public const float TopBandTimeW = 300f;

        /// <summary>中央倒计时块左沿 = 960 - 150 = 810。</summary>
        public const float TopBandTimeLeft = RefW * 0.5f - TopBandTimeW * 0.5f;

        /// <summary>分隔线离中央倒计时块的横向间距（20）。</summary>
        public const float TopBandDivGap = 20f;

        /// <summary>中央块左侧那条分隔线 = 810 - 20 = 790。</summary>
        public const float TopBandDivLeftX = TopBandTimeLeft - TopBandDivGap;

        /// <summary>中央块右侧那条分隔线 = 1110 + 20 = 1130。</summary>
        public const float TopBandDivRightX = TopBandTimeLeft + TopBandTimeW + TopBandDivGap;

        /// <summary>名次文本离最近那条分隔线的横向间距（20）。</summary>
        public const float TopBandRankGap = 20f;

        /// <summary>单人名次的右沿 = 1920 - 24 = 1896（右对齐，数字只往左长，右沿恒定 → 名次变化不抖）。</summary>
        public const float TopBandRankSingleRight = RefW - Edge;

        /// <summary>双人玩家1 名次的右沿 = 790 - 20 = 770（左半屏右侧、右对齐）。</summary>
        public const float TopBandRankLeftRight = TopBandDivLeftX - TopBandRankGap;

        /// <summary>双人玩家2 名次的左沿 = 1130 + 20 = 1150（右半屏左侧、左对齐）。</summary>
        public const float TopBandRankRightLeft = TopBandDivRightX + TopBandRankGap;

        /// <summary>名次文本框宽（280：72px 的 `3 / 8` 实测约 140，两位数的 `10 / 8` 也放得下）。</summary>
        public const float TopBandRankW = 280f;

        /// <summary>单人名次字号 72（参考图那个超大数字）。</summary>
        public const int TopBandRankSize1P = 72;

        /// <summary>双人名次字号 64（两块并排 + 中央倒计时，同一带里放得下）。</summary>
        public const int TopBandRankSizeSplit = 64;

        /// <summary>倒计时数字字号 72 Bold（数字垂直居中于带内）。</summary>
        public const int TopBandTimeValueSize = 72;

        /// <summary>「剩余」小字字号 20。</summary>
        public const int TopBandTimeKeySize = 20;

        /// <summary>「剩余」文本框高（20px 一行）。</summary>
        public const float TopBandTimeKeyH = 20f;

        /// <summary>
        /// 「剩余」文本框中心离带顶 = 52：72px 数字墨迹（抬正后 71..127、中点 = 带中心 99）上方 6px 是
        /// 小字墨迹 47..65；20px 字的墨迹比它自己的盒中心低 4px（实测盒 39..59 → 墨迹 44..62），
        /// 所以盒中心 = 56 - 4 = 52。
        /// </summary>
        public const float TopBandTimeKeyCenterY = TopBandH * 0.5f - 47f;

        /// <summary>
        /// 大数字的**墨迹抬正量**（正数 = 在 UGUI 里往上抬）：实测 band-1p 的「9:58」72px 墨迹是 82..138，
        /// 而它的文本框中心在 99 —— 墨迹中心 110，比盒中心低 11px（第二次实测把文本框往下挪 11px 后墨迹变成
        /// 93..149、中心 121，正好坐实这个 11px 的口径与方向）。UGUI legacy Text 按**行盒**
        /// （ascent + descent）垂直居中，数字墨迹只占 cap 高度，于是整体下沉；要让「数字本身」居中于带内，
        /// 就把文本框按这个比例抬回去（72px → +11px，64px → +9.8px）。
        /// </summary>
        public static float TopBandDigitLift(int size)
        {
            return (size * 11f) / 72f;
        }

        /// <summary>中央小菱形边长 8（旋转 45° 后视觉外接 11.3）。</summary>
        public const float TopBandDiamondSize = 8f;

        /// <summary>小菱形圆心离带顶 = 带高 - 6：下角压在带底那条线上、正对倒计时。</summary>
        public const float TopBandDiamondCenterY = TopBandH - 6f;

        // ------------------------------------------------------------------
        // 镜头（左上角贴边；**竖版**，宽高比与准备界面同一档 0.6859）
        //   准备层镜头框 = 428×624 × frame 的 0.9 = 385.2×561.6 → 385.2 / 561.6 = 0.68590
        //   局内取 168×245 = 0.68571（差 0.0002）、双人 140×204 = 0.68627（差 0.0004），
        //   两档都在 0.6859 ± 0.01 内；高度 245 / 204 都远低于屏幕的 1/4（270），不压左上角其它 HUD。
        // ------------------------------------------------------------------

        /// <summary>镜头框宽：竖版 168（准备界面 0.6859 的同一档比例）。</summary>
        public const float MirrorW = 168f;

        /// <summary>镜头框高 = 168 / 0.68571 = 245（屏幕 1080 的 22.7%，不到 1/4）。</summary>
        public const float MirrorH = 245f;

        /// <summary>双人档镜头框宽：两人各占一角时再收一点，140。</summary>
        public const float SplitMirrorW = 140f;

        /// <summary>双人档镜头框高 = 140 / 0.68627 = 204（同一档比例，不重新算比例）。</summary>
        public const float SplitMirrorH = 204f;

        // ------------------------------------------------------------------
        // 倒计时（本轮搬到抬头带中央：小字「剩余」20 + 数字 72 Bold，数字垂直居中于带内）
        //   具体尺寸见上面「顶部抬头带」一节：TopBandTimeW / TopBandTimeValueSize / TopBandTimeKeySize。
        //   旧的顶部独立倒计时块（420×100、顶边距 12、字号 110/100）已整块取消。
        // ------------------------------------------------------------------

        // ------------------------------------------------------------------
        // 名次（本轮搬到抬头带：超大数字，没有任何标签 / 小字；尺寸见 TopBandRank*）
        //   下面这几个只服务已废弃的「卡头名次行」与 UiLayout 里的旧半屏口径（LeaderPane*），
        //   节点不再建，常量保留给离线断言，下一轮可整组删除。
        // ------------------------------------------------------------------

        /// <summary>（已废弃）卡头名次数字字号 28。</summary>
        public const int RankValueSize = 28;

        /// <summary>（已废弃）卡头名次小标题字号 16。</summary>
        public const int RankKeySize = 16;

        /// <summary>（已废弃）升降箭头字号 16。</summary>
        public const int ArrowSize = 16;

        /// <summary>（已废弃）卡头名次行高。</summary>
        public const float RankLineH = 36f;

        /// <summary>名次行与榜单之间的间隙（LeaderPaneTop 仍在用）。</summary>
        public const float RankGap = 10f;

        /// <summary>双人分屏：名次贴各自半屏右沿的边距（PaneRightInset 仍在用）。</summary>
        public const float RankPaneRight = 24f;

        /// <summary>（已废弃）名次底衬宽。</summary>
        public const float RankBackW = 260f;

        /// <summary>（已废弃）名次底衬高。</summary>
        public const float RankBackH = 32f;

        /// <summary>（已废弃）名次底衬右沿溢出量。</summary>
        public const float RankBackInset = 4f;

        // ------------------------------------------------------------------
        // 实时榜（右下角、右对齐）
        // ------------------------------------------------------------------
        //
        // 四列的横向账（全部以榜单块左边缘为 0，向右为正；块右边缘 = 屏幕右边 - LeaderRight）：
        //   名次   0                        .. LeaderRankColW(30)    右对齐
        //   色点   LeaderDotX(44)           .. +8(LeaderDotSize)     实心圆
        //   名字   LeaderNameX(66)          .. +LeaderNameW(302)     左对齐，超宽截断成「…」
        //   节数   LeaderLenRight(384)      .. +LeaderLenColW(96)    右对齐
        // 列间距：名次→色点 14 / 色点→名字 14 / 名字→节数 16（要求 ≥10；名字与节数之间尤其要分开）。
        // 名字列宽 302 是「8 个中文字 × 30px = 240」的实测预算：8 字最长的名字整串放得下，
        // 从第 9 个字起才截断，截断后不会越进节数列。
        // 节数列右边缘距屏幕右边 = LeaderRight(32)：满足 ≥24，并给电视过扫描留一点余量。

        /// <summary>榜单整块宽 = 名次 30 + 14 + 色点 8 + 14 + 名字 302 + 16 + 节数 96。</summary>
        public const float LeaderW = 480f;

        /// <summary>榜单（含名次行）右边距：节数列右边缘离屏幕右边 32（要求 ≥24）。</summary>
        public const float LeaderRight = 32f;

        /// <summary>名次列宽（右对齐；30px 下放得下 1~2 位数）。</summary>
        public const float LeaderRankColW = 30f;

        /// <summary>名次列 → 色点列间距。</summary>
        public const float LeaderRankGap = 14f;

        /// <summary>颜色点直径（原版 .lb-dot 8×8）。</summary>
        public const float LeaderDotSize = 8f;

        /// <summary>色点列 → 名字列间距。</summary>
        public const float LeaderDotGap = 14f;

        /// <summary>名字列 → 节数列间距（要求 ≥10；名字再长也只能截断，不许挤过来）。</summary>
        public const float LeaderNameGap = 16f;

        /// <summary>节数列宽（右对齐；30px 下「200 节」也放得下）。</summary>
        public const float LeaderLenColW = 96f;

        /// <summary>颜色点列左沿（相对榜单块左边缘）。</summary>
        public const float LeaderDotX = LeaderRankColW + LeaderRankGap;

        /// <summary>名字列左沿（相对榜单块左边缘；双人时再让出 LeaderBadgeW 给玩家1 / 玩家2 徽标）。</summary>
        public const float LeaderNameX = LeaderDotX + LeaderDotSize + LeaderDotGap;

        /// <summary>节数列右沿（相对榜单块左边缘）= 块宽 - 列宽。</summary>
        public const float LeaderLenRight = LeaderW - LeaderLenColW;

        /// <summary>名字列宽（单人）= 节数列左沿 - 间距 - 名字列左沿 = 384 - 16 - 66 = 302。</summary>
        public const float LeaderNameW = LeaderLenRight - LeaderNameGap - LeaderNameX;

        /// <summary>座位徽标宽（双人时名字列让出的宽度）：22 → 34，容纳「玩家1」三个字（12 号字实测约 31px）。</summary>
        public const float LeaderBadgeW = 34f;

        /// <summary>榜单下边距。</summary>
        public const float LeaderBottom = 24f;

        /// <summary>前 3 名行高：线框图 38。</summary>
        public const float LeaderTopRowH = 38f;

        /// <summary>4~8 名行高：线框图 30。</summary>
        public const float LeaderRowH = 30f;

        /// <summary>前 3 名字号：线框图 30px。</summary>
        public const int LeaderTopSize = 30;

        /// <summary>4~8 名字号：线框图 22px。</summary>
        public const int LeaderRowSize = 22;

        /// <summary>前 3 名不透明度：1.0。</summary>
        public const float LeaderTopAlpha = 1f;

        /// <summary>4~8 名不透明度：0.55。</summary>
        public const float LeaderRowAlpha = 0.55f;

        /// <summary>1P / 2P 徽标字号（原版没有，分屏时才出现）。</summary>
        public const int LeaderBadgeSize = 14;

        /// <summary>第 index 行（0 起）的行高。</summary>
        public static float LeaderRowHeight(int index)
        {
            return index < 3 ? LeaderTopRowH : LeaderRowH;
        }

        /// <summary>第 index 行（0 起）的字号。</summary>
        public static int LeaderRowFontSize(int index)
        {
            return index < 3 ? LeaderTopSize : LeaderRowSize;
        }

        /// <summary>第 index 行（0 起）的不透明度。</summary>
        public static float LeaderRowAlphaAt(int index)
        {
            return index < 3 ? LeaderTopAlpha : LeaderRowAlpha;
        }

        /// <summary>第 index 行（0 起）相对榜单顶边的 y 偏移（向下为正）。</summary>
        public static float LeaderRowY(int index)
        {
            if (index <= 0) return 0f;
            if (index < 3) return index * LeaderTopRowH;
            return 3f * LeaderTopRowH + (index - 3) * LeaderRowH;
        }

        /// <summary>榜单总高 = 前 3 行 × 38 + 其余行 × 30。</summary>
        public static float LeaderHeight(int rows)
        {
            int n = rows < 0 ? 0 : rows;
            float h = 0f;
            for (int i = 0; i < n; i++) h += LeaderRowHeight(i);
            return h;
        }

        // ------------------------------------------------------------------
        // 双人分屏：榜单 / 名次的半屏归属（1P 左半屏、2P 右半屏；单人只有一块）
        //   双人两块榜单**同宽同高同内容**，只有贴的右沿不同（尺寸口径全部来自上面 Leader*）：
        //     1P 榜 456..936（左半屏右沿 960 内收 24）  2P 榜 1416..1896（屏右沿 1920 内收 24）
        //   名次行与同 pane 的榜单走**同一条右沿**（936 / 1896），榜单在名次行正下方（间隙 RankGap 10）。
        //   单人仍走旧口径：名次与榜单都贴屏右沿内收 32（1888），逐像素不变。
        // ------------------------------------------------------------------

        /// <summary>
        /// 第 pane 块（0 = 1P，1 = 2P）贴哪条右沿（Canvas 归一化 x）：
        /// 双人 1P = 左半屏右沿 0.5、2P = 屏幕右沿 1.0；**单人恒为 1.0**（只有一块，贴屏幕右沿）。
        /// </summary>
        public static float PaneRightAnchor(int pane, bool split)
        {
            return split && pane <= 0 ? 0.5f : 1f;
        }

        /// <summary>
        /// 榜单 / 名次行右沿的内收：单人贴屏幕右沿收 32（LeaderRight），
        /// 双人各贴自己半屏右沿收 24（RankPaneRight）。两者共用一条内收，标题与榜单才在同一条竖线上。
        /// </summary>
        public static float PaneRightInset(bool split)
        {
            return split ? RankPaneRight : LeaderRight;
        }

        /// <summary>第 pane 块榜单的右沿（参考像素，从屏幕左边算）= 半屏右沿 - 内收。</summary>
        public static float LeaderPaneRight(int pane, bool split)
        {
            return RefW * PaneRightAnchor(pane, split) - PaneRightInset(split);
        }

        /// <summary>第 pane 块榜单的左沿 = 右沿 - LeaderW（两块同宽）。</summary>
        public static float LeaderPaneLeft(int pane, bool split)
        {
            return LeaderPaneRight(pane, split) - LeaderW;
        }

        /// <summary>榜单顶边 = 底边（LeaderBottom 24）+ 总高（8 行 = 264）；名次行的底边 = 它 + RankGap。</summary>
        public static float LeaderPaneTop(int rows)
        {
            return LeaderBottom + LeaderHeight(rows);
        }

        // ------------------------------------------------------------------
        // 左下角：只剩性能读数（默认隐藏，设置面板「调试」区打开）
        //   按键提示条已整条删除，常量保留（PadH / PadBar* 仍决定性能读数的历史下边距口径）。
        //   性能面板 60..80、左边距 24；道具条已搬到 LIVE 框下方（见下一节），左下角不再有它。
        // ------------------------------------------------------------------

        /// <summary>底部按键提示条高（按键条已删，仅用于换算性能读数的下边距）。</summary>
        public const float PadH = 26f;

        /// <summary>底部按键条左边距（按键条已删，保留口径）。</summary>
        public const float PadBarLeft = 24f;

        /// <summary>底部按键条下边距（按键条已删，保留口径）。</summary>
        public const float PadBarBottom = 24f;

        /// <summary>按键条顶边 → 性能面板底边的垂直间隙（8~12，取 10）。</summary>
        public const float PadPerfGap = 10f;

        /// <summary>性能面板左边距（左下角，贴边）。</summary>
        public const float PerfX = 24f;

        /// <summary>性能面板下边距 = 按键条 24 + 条高 26 + 间隙 10 = 60。</summary>
        public const float PerfBottom = PadBarBottom + PadH + PadPerfGap;

        /// <summary>性能面板宽（380 → 460：一行要塞下 `30 FPS (29~30)  33.33 ms (32.9~33.6)  DC 20  VTX 8k`）。</summary>
        public const float PerfW = 460f;

        /// <summary>性能面板高。</summary>
        public const float PerfH = 20f;

        /// <summary>性能面板字号（缩小到 13，仍是最上层常显）。</summary>
        public const int PerfSize = 13;

        // ------------------------------------------------------------------
        // LIVE 取景框（HUD 实测尺寸的唯一出处；HudView.LiveW / LiveH 只是别名）
        //   本轮 370×220 → **300×170**（整块装进 198 高的抬头带左角：上下各留 14，与 Web `#uiBar` 同一套版式）；
        //   1P 左上 @(24,14)；2P 右上 @(1596,14)（= 1920 - 24 - 300）—— 顶边距 14 与带的四角角标同一条气口。
        //   宽高比 300/170 = 1.765（接近 16:9，摄像头 cover 裁切更少）；框内仍留 1P 角标 / 红点 / 速度条。
        // ------------------------------------------------------------------

        /// <summary>LIVE 取景框宽 300（单双人同一档）。</summary>
        public const float LiveFrameW = 300f;

        /// <summary>LIVE 取景框高 170（单双人同一档）。</summary>
        public const float LiveFrameH = 170f;

        /// <summary>取景框到屏幕左右边 24（1P 左 / 2P 右）。</summary>
        public const float LiveFrameMargin = 24f;

        /// <summary>取景框到屏幕顶边 14（与带底到框底同样是 14 —— 相机在带内上下居中）。</summary>
        public const float LiveFrameTop = 14f;

        /// <summary>2P 右上框的左沿 = 1920 - 24 - 300 = 1596（1P 道具条与 2P 道具条各对齐这条左沿）。</summary>
        public const float LiveFrameRight = RefW - LiveFrameMargin - LiveFrameW;

        /// <summary>取景框下沿的 y（从屏幕顶边向下算）= 14 + 170 = 184。</summary>
        public const float LiveFrameBottom = LiveFrameTop + LiveFrameH;

        // ------------------------------------------------------------------
        // 限时道具倒计时（加速 / 磁铁）：挂在各自取景框**正下方（带外）**
        //   · 左沿与框左沿对齐、宽 = 框宽 300；
        //   · 第一枚顶边 = **抬头带下沿 198 + 8 = 206**（框底 184 还在带内，所以对齐带下沿而不是框下沿）；
        //     chip 高 44、枚间 8 → 206..250 / 258..302；
        //   · 2P：玩家1 用 pane 0（左框 x=24）、玩家2 用 pane 1（右框 x=1596），各挂各的框；
        //   · chip 内部：左侧 3px 色条 + 16px 名称（左）+ 16px 剩余时间（右）+ 6px 进度条（底，左右各缩 8）。
        // ------------------------------------------------------------------

        /// <summary>道具条宽 = LIVE 框同宽 300（左沿与框左沿对齐）。</summary>
        public const float BuffW = LiveFrameW;

        /// <summary>单枚道具条高（44：16px 字 + 6px 条 + 内边距）。</summary>
        public const float BuffH = 44f;

        /// <summary>道具条与抬头带下沿的间隙（8）。</summary>
        public const float BuffGapToFrame = 8f;

        /// <summary>两枚道具条（加速 / 磁铁）之间的竖直间距（8）。</summary>
        public const float BuffGap = 8f;

        /// <summary>第一枚道具条的顶边（从屏幕顶边算）= 198 + 8 = 206。</summary>
        public const float BuffTop = TopBandH + BuffGapToFrame;

        /// <summary>两枚道具条占到的底边 = 206 + 44 + 8 + 44 = 302（设置胶囊从它下面 8px 起）。</summary>
        public const float BuffBottomY = BuffTop + BuffH * 2f + BuffGap;

        /// <summary>道具条左侧强调条宽（色条：加速金 / 磁铁青）。</summary>
        public const float BuffAccentW = 3f;

        /// <summary>道具名称字号（16，远处可读）。</summary>
        public const int BuffNameSize = 16;

        /// <summary>剩余时间字号（16，与名称同档）。</summary>
        public const int BuffTimeSize = 16;

        /// <summary>名称 / 时间文字的左右内缩。</summary>
        public const float BuffTextInset = 14f;

        /// <summary>名称 / 时间文字的顶边距与行高。</summary>
        public const float BuffTextTop = 4f;
        public const float BuffTextH = 24f;

        /// <summary>名称盒宽（300 宽的 chip：14 + 150 = 164，右侧时间盒 100 从 186 起，中间还留 22 气口）。</summary>
        public const float BuffNameW = 150f;

        /// <summary>剩余时间盒宽（16px 下「10.0s」约 45，100 足够右对齐）。</summary>
        public const float BuffTimeW = 100f;

        /// <summary>进度条左右内缩：要求「chip 内宽 - 2×8」。</summary>
        public const float BuffBarInset = 8f;

        /// <summary>进度条高（6，远处也看得到剩余量）。</summary>
        public const float BuffBarH = 6f;

        /// <summary>进度条底边距（条底 7px，与上面 24 高的文字留 3px 气口）。</summary>
        public const float BuffBarBottom = 7f;

        /// <summary>道具条底衬不透明度（0.55：远处也看得清，但不至于变成实心黑板）。</summary>
        public const float BuffBackAlpha = 0.55f;

        /// <summary>第 index 枚（0 = 加速 / 1 = 磁铁）道具条的顶边 y。</summary>
        public static float BuffTopAt(int index)
        {
            return BuffTop + index * (BuffH + BuffGap);
        }

        /// <summary>第 pane 块（0 = 1P 左框 / 1 = 2P 右框）道具条的左沿 = 各自 LIVE 框的左沿。</summary>
        public static float BuffPaneLeft(int pane)
        {
            return pane <= 0 ? LiveFrameMargin : LiveFrameRight;
        }

        // New skills use a packed two-column grid after any visible legacy rows.
        public const float SkillChipGap = 6f;
        public const float SkillChipW = (LiveFrameW - SkillChipGap) * 0.5f;
        public const float SkillChipH = 36f;
        public const float SkillIconSize = 28f;

        public static float SkillChipTopAt(int legacyRows, int slot)
        {
            return BuffTopAt(legacyRows) + (slot / 2) * (SkillChipH + SkillChipGap);
        }

        public static float SkillChipLeftAt(int pane, int slot)
        {
            return BuffPaneLeft(pane) + (slot % 2) * (SkillChipW + SkillChipGap);
        }

        public static float SkillStackOverflow(int legacyRows, int activeCount)
        {
            return activeCount <= 0 ? 0f : System.Math.Max(0f, SkillChipTopAt(legacyRows, activeCount - 1)
                + SkillChipH - BuffBottomY);
        }

        // ------------------------------------------------------------------
        // LIVE 框内提示文本（站位提示 / 最后 10 秒 / 导出提示，都走这一块）
        //   · 水平居中于框：框中心 x = 24 + 300/2 = 174；
        //   · 垂直：**框内下半部**，底边距框底 <see cref="HintBottomInset"/> = 34
        //     = 10（气口）+ 24（框底速度条 4 内缩 + 20 高）—— 框变小了，提示离框底只留 10，但绝不压速度条；
        //   · 宽 ≤ 276（框宽 - 24），**16px**（20 → 16：框从 370 收到 300，长句仍能两行放下）；
        //     长句两行（高 44），短句一行（高 26，按文字宽自适应）；
        //   · 1P 只有左框一份；**2P 左右框各一份**（同一句文案、同样尺寸，右份中心 1746）。
        // ------------------------------------------------------------------

        /// <summary>提示文本最大宽 = 框宽 - 24 = 276。</summary>
        public const float HintW = LiveFrameW - 24f;

        /// <summary>提示文本两行时的高（16px × 2 行 + 上下留白）。</summary>
        public const float HintH = 44f;

        /// <summary>提示文本一行时的高。</summary>
        public const float HintHOneLine = 26f;

        /// <summary>提示文本字号（20 → 16：取景框 370×220 → 300×170）。</summary>
        public const int HintSize = 16;

        /// <summary>短句底板的最小宽。</summary>
        public const float HintMinW = 120f;

        /// <summary>文字左右内边距（底板宽 = 文字宽 + 这两段）。</summary>
        public const float HintPadLeft = 14f;
        public const float HintPadRight = 12f;

        /// <summary>一行 / 两行判定余量：文字宽离可用宽太近就按两行排，免得最后一个字被挤下去后裁掉。</summary>
        public const float HintTwoLineSlack = 8f;

        /// <summary>
        /// 长句判定（文字宽 &gt; 可用宽的 80%）：长句按 **框宽 - 24 = 276** 铺满（左右各留 12），
        /// 短句（「已导出 3 条」这种）底板才收窄到文字宽 + 26 —— 既不是固定 600，也不会长短句一样宽。
        /// </summary>
        public const float HintLongRatio = 0.8f;

        /// <summary>
        /// 提示底边距框下沿 = 10（用户口径「距框底 10」）+ 24（框底速度条：FramePad 4 + SpeedStripH 20）= 34。
        /// 为什么不是裸的 10：框底 4..24 是速度条（1.00× + 轨道），提示压上去会直接盖掉那个读数。
        /// </summary>
        public const float HintBottomInset = 10f + 24f;

        /// <summary>提示块在屏幕上的水平中心 = 左框中心 174。</summary>
        public const float HintCenterX = LiveFrameMargin + LiveFrameW * 0.5f;

        /// <summary>2P 右框那份提示的水平中心 = 右框左沿 1596 + 150 = 1746（与左份完全对称）。</summary>
        public const float HintRightCenterX = LiveFrameRight + LiveFrameW * 0.5f;

        /// <summary>第 pane 块取景框里那份提示的水平中心：0 = 左框（1P 唯一一份）、1 = 右框（仅 2P）。</summary>
        public static float HintPaneCenterX(int pane)
        {
            return pane <= 0 ? HintCenterX : HintRightCenterX;
        }

        /// <summary>提示块底边的屏幕 y（从屏幕底边算）= 1080 - 184 + 34 = 930。</summary>
        public const float HintBottomY = RefH - LiveFrameBottom + HintBottomInset;

        /// <summary>局内设置胶囊（SettingsPanel 建的那块）顶边 = 道具条底边 302 + 8 = 310（UiRoot 摆放）。</summary>
        public const float SettingsCapsuleTop = BuffBottomY + 8f;

        /// <summary>局内设置胶囊宽 240（贴着左侧一列，不压中间的战场）。</summary>
        public const float SettingsCapsuleW = 240f;

        /// <summary>局内设置胶囊高 26（半透小胶囊）。</summary>
        public const float SettingsCapsuleH = 26f;

        // ------------------------------------------------------------------
        // 左上角补充层：信息卡 / 状态胶囊
        //   本轮抬头带占掉 0..198，状态胶囊（原来贴 24,6 在顶部）没地方了，整列顺延到信息卡下面：
        //   单人 456..476 / 双人 512..532（左侧一列的下端，仍然只占左边 24..276）。
        // ------------------------------------------------------------------

        /// <summary>状态胶囊尺寸（160×20）。</summary>
        public const float StatusW = 160f;
        public const float StatusH = 20f;

        /// <summary>状态胶囊左边距（与左侧一列同一条左沿 24）。</summary>
        public const float StatusX = 24f;

        /// <summary>
        /// 局内信息卡宽 252：252 是给座位称谓「玩家1 / 玩家2」腾的 12px
        /// （标签盒 30 + 数值框左沿 40；右沿 24 + 252 = 276，仍在中心视野区之外）。
        /// </summary>
        public const float InfoW = 252f;

        /// <summary>局内信息卡高（单人；双人档加一行玩家2 到 160）。</summary>
        public const float InfoH = 104f;

        /// <summary>局内信息卡双人档高。</summary>
        public const float InfoHSplit = 160f;

        /// <summary>局内信息卡左边距。</summary>
        public const float InfoLeft = 24f;

        /// <summary>局内信息卡顶边距 = 设置胶囊下沿 336 + 8 = 344（单人卡底 448 / 双人卡底 504）。</summary>
        public const float InfoTop = SettingsCapsuleTop + SettingsCapsuleH + 8f;

        /// <summary>状态胶囊顶边 = 信息卡底边 + 8：单人 344 + 104 + 8 = 456 / 双人 344 + 160 + 8 = 512。</summary>
        public static float StatusTopAt(bool split)
        {
            return InfoTop + (split ? InfoHSplit : InfoH) + 8f;
        }

        // ------------------------------------------------------------------
        // 小地图（本轮隐藏，常量保留给 MinimapView 编译）
        // ------------------------------------------------------------------

        /// <summary>小地图宽。</summary>
        public const float MinimapW = 168f;

        /// <summary>小地图高（16:9）。</summary>
        public const float MinimapH = 94.5f;

        /// <summary>小地图左边距。</summary>
        public const float MinimapLeft = 22f;

        /// <summary>小地图下边距。</summary>
        public const float MinimapBottom = 30f;

        /// <summary>小地图标题行高。</summary>
        public const float MinimapHeadH = 16f;

        // ------------------------------------------------------------------
        // 标题页（木质招牌 + 竖排选项列表）
        // 招牌原图 2000×800（2.5:1），显示 900×360 —— 宽高比与原图完全一致，不许拉伸。
        // 竖向账（面板内坐标 → 屏上坐标，面板顶边距 24）：
        //   品牌条     8 ..  28
        //   招牌      36 .. 396   → 屏上 60 .. 420（顶部距 60，落在 40~70 里）
        //   副标题   408 .. 426
        //   徽章     436 .. 460
        //   竖排列表（一行一个选项，见 UiNavSpec.TitleRows / TitleScreen 的竖向节奏常量）：
        //   双人（7 行）：
        //     [玩家人数]  480 .. 518   ←/→ 切换 1 / 2 人
        //     [1P 角色]   524 .. 562   ←/→ 换角色
        //     [2P 角色]   568 .. 606   仅双人时显示（单人时焦点跳过、**也不占位**）
        //     [AI 代玩]   612 .. 650   OK 切换
        //     [玩法说明]  656 .. 694   OK 展开 / 收起
        //     [设置/调试] 700 .. 738   OK 一行提示（标题页不显示设置面板）
        //     [开始游戏]  744 .. 800（56 高，主操作压底，默认焦点）
        //   单人（6 行）：删掉 [2P 角色] 那一行，它下面的行整体上移一格（AI 568 / 说明 612 /
        //     设置 656 / 开始 700 .. 756）—— 不在中间留空槽，见 TitleScreen.LayoutRows()。
        //   预取进度 850 .. 864 / 提示 868 .. 882 / 三行小字 886 .. 926 / 按键提示 930 .. 950
        //   折叠高 960 → 屏上底边 984；展开时说明区 850 .. 1032 → 展开高 1042 → 屏上底边 1066（1080 内留 14）
        // ------------------------------------------------------------------

        /// <summary>标题画面主面板宽。</summary>
        public const float TitlePanelW = 980f;

        /// <summary>标题画面主面板顶边距（贴顶居中；招牌顶边 = 它 + 36）。</summary>
        public const float TitlePanelTop = 24f;

        /// <summary>标题画面主面板高（折叠态，与 TitleScreen.PanelHClosed 同值）。</summary>
        public const float TitlePanelH = 960f;

        /// <summary>
        /// 标题 logo 显示宽 = 360 × 1024 / 584 = 631（新 logo 是透明底抠图，比例 1.753:1，不是原来木牌的 2.5:1）。
        /// 适配口径：**高度吃满原布局区**（面板内 36..396 的 360 高），宽度按原图比例算再水平居中 ——
        /// 旧的 900×360 木牌方框就是「现有布局区」，logo 换图后退到它里面等比摆放，下面的副标题（408）不动。
        /// </summary>
        public const float TitleLogoW = 631f;

        /// <summary>标题 logo 显示高 = 原布局区高度 360（900×360 → 631×360，垂直位置与旧的完全相同）。</summary>
        public const float TitleLogoH = 360f;

        /// <summary>
        /// 招牌底下那块深色圆角盘比招牌每边多出来的像素。
        /// **2026-11 起不再引用**：新 logo 是透明底抠图，垫一块圆角盘会露成黑斑（旧木牌才需要它）。下一轮删。
        /// </summary>
        public const float TitleLogoShadowOutset = 7f;

        /// <summary>招牌圆角盘的圆角半径（同上，保留但不再引用）。</summary>
        public const int TitleLogoShadowRadius = 40;

        /// <summary>
        /// 标题 logo 贴图的 Resources 路径（不带扩展名）：Resources/UI/logo_main_loop.png。
        /// 旧的木牌 logo_title.png 仍留在 Resources/UI 里但已无引用（下一轮删）。
        /// </summary>
        public const string TitleLogoResource = "UI/logo_main_loop";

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
        /// 单人 / 双人的 HUD 布局：抬头带里名次的字号两档（单人 72 / 双人 64）、2P 元素开关，
        /// 其余点位全部是 1920×1080 上的固定边距（抬头带贴顶、取景框贴左上角、榜单右下）。
        /// </summary>
        public static HudLayout Hud(int playerCount)
        {
            int n = playerCount >= 2 ? 2 : 1;
            HudLayout h = new HudLayout();
            h.PlayerCount = n;
            h.Split = n > 1;
            h.ShowMirror2 = h.Split;
            h.ShowRank2 = h.Split;
            h.ShowBuff2 = h.Split;
            h.MirrorW = h.Split ? SplitMirrorW : MirrorW;
            h.MirrorH = h.Split ? SplitMirrorH : MirrorH;
            h.TimeSize = TopBandTimeValueSize;
            h.RankSize = h.Split ? TopBandRankSizeSplit : TopBandRankSize1P;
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
    }
}
