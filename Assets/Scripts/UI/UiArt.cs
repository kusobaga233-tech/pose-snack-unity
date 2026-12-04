using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>
    /// UI-v2 美术口径的唯一出处：颜色、字号、以及 **docs/ui-v2/geometry.json 里的屏幕坐标**。
    /// 职责边界：
    ///   · 页面代码（<see cref="HomeScreen"/> / <see cref="MenuScreen"/>）只引用这里的常量，
    ///     不再在 Place(...) 里写魔法数字 —— 几何表一改只需要动这一处；
    ///   · 坐标系 = 设计稿坐标：**左上原点、y 向下、1920×1080**（与 geometry.json 完全一致）。
    ///     UGUI 的原点在画布中心、y 向上，转换只在 <see cref="PlaceScreen"/> 一处做；
    ///   · 颜色只用本文件的两组：<see cref="UiSprites"/> 那张深蓝 UI 的**文字四色**（主 / 次 / 强调 / 危险）。
    ///     底色不在这里 —— 底色来自素材本身（bg-*、panel-*、cell-*），一律白色 tint 贴原图。
    /// 不做：不加载素材、不建控件、不读设置。
    /// </summary>
    public static class UiArt
    {
        // ------------------------------------------------------------------
        // 设计稿画布
        // ------------------------------------------------------------------

        /// <summary>设计稿宽（px）。</summary>
        public const float RefW = 1920f;

        /// <summary>设计稿高（px）。</summary>
        public const float RefH = 1080f;

        // ------------------------------------------------------------------
        // 文字四色（用户口径：#EAF2FF / #9FB0C8 / #7DE07D / #FF6B66）
        // ------------------------------------------------------------------

        /// <summary>主文字色 #EAF2FF（标题、大数字、主要读数）。</summary>
        public static readonly Color TextPrimary = Hex("#EAF2FF");

        /// <summary>次文字色 #9FB0C8（副标题、说明、未选中项）。</summary>
        public static readonly Color TextSecondary = Hex("#9FB0C8");

        /// <summary>强调色 #7DE07D（选中数字、可操作态、绿色描边）。</summary>
        public static readonly Color TextAccent = Hex("#7DE07D");

        /// <summary>更亮的强调绿 #A8FFA8：只给「晋级」这类比常规强调再亮一档的状态用（结算页段位胶囊）。</summary>
        public static readonly Color TextAccentBright = Hex("#A8FFA8");

        /// <summary>危险色 #FF6B66（删除 / 退出 / 失败）。</summary>
        public static readonly Color TextDanger = Hex("#FF6B66");

        /// <summary>
        /// 焦点框色 #63E4E4（游戏里的光晕青）。语义：**只有遥控器焦点**用它；
        /// 红色 / 橙红只留给危险操作，不做焦点色（用户 2026-11 口径）。
        /// </summary>
        public static readonly Color FocusCyan = Hex("#63E4E4");

        // ------------------------------------------------------------------
        // 顶部抬头带（2026-11-30 第七轮：网页版 .ui-bar 那套配色，1P / 2P 同一套）
        //   带身 = #061220 → #0A1A2E 竖向微渐变（贴图见 BandGradientSprite）；
        //   底边 1px 亮线青 α0.35 / 四角 L 形角标青 α0.55 / 带内竖直分隔线青 α0.25；
        //   中央小菱形 = 亮青白（压在那条亮线上）；「剩余」小字 #C6E8F8 α0.85。
        // ------------------------------------------------------------------

        /// <summary>抬头带渐变上端 #061220（比战场底色更深，带和战场一眼分得开）。</summary>
        public static readonly Color BandTop = Hex("#061220");

        /// <summary>抬头带渐变下端 #0A1A2E（稍亮一档，给底边那条亮线做承接）。</summary>
        public static readonly Color BandBottom = Hex("#0A1A2E");

        /// <summary>底边 1px 亮线 #63E4E4 α0.35。</summary>
        public static readonly Color BandLine = Hex("#63E4E4", 0.35f);

        /// <summary>四角 L 形角标 #63E4E4 α0.55。</summary>
        public static readonly Color BandCorner = Hex("#63E4E4", 0.55f);

        /// <summary>带内竖直分隔线 #63E4E4 α0.25。</summary>
        public static readonly Color BandDivider = Hex("#63E4E4", 0.25f);

        /// <summary>中央小菱形（正对倒计时、压在底边亮线上的那枚）= 亮青白，比亮线更抢眼一档。</summary>
        public static readonly Color BandDiamond = Hex("#E6FBFF", 0.9f);

        /// <summary>「剩余」小字 #C6E8F8 α0.85。</summary>
        public static readonly Color BandTimeKey = Hex("#C6E8F8", 0.85f);

        /// <summary>
        /// 按钮上的文字色 **#FFFFFF（纯白）**。深蓝按钮（btn-sq 本体）上唯一能读的一档；
        /// 2026-11-27 用户口径：「继续游戏的文本颜色不对（深蓝按钮上是暗绿色，几乎看不见），把所有用到这个颜色的文本都改掉」。
        /// 背景由来：深蓝皮之前主按钮是**绿底**，当时用的是 <c>InkOnAccent</c>（#16351A 深绿）；
        /// btn-primary 换成深蓝方底（<see cref="UiSprites.BtnSq"/>）之后，那 6 处深绿字全部落到了深蓝底上。
        /// 现在一律走这一档 —— 别再把深色墨色压回按钮上。
        /// </summary>
        public static readonly Color ButtonInk = Hex("#FFFFFF");

        /// <summary>开发期「测试功能」按钮的文字（比次文字色更暗一点，强调它不是产品控件）。</summary>
        public static readonly Color TestLabel = Hex("#7E8CA6");

        /// <summary>
        /// 焦点外发光相对**按钮本体**向外的均匀外扩（px，2026-11-30 按钮统一）。
        /// 值来自暂停页原来那张 `button-glow`（416×128 = 384×96 + 四周各 16），也就是「光带外沿离本体边沿
        /// 最多 16px」这条已经验证过的视觉；用户本轮口径 14~16，取上界 16 保持与现有观感一致。
        /// 光层贴图现在按本体的**实际显示尺寸 + 这个 pad** 逐尺寸生成（见 <see cref="UiSprites.FocusGlow"/>），
        /// 所以这个值同时是「光层节点比本体大多少」和「贴图四周留多少」的唯一口径。
        /// </summary>
        public const float ButtonGlowPad = 16f;

        // ------------------------------------------------------------------
        // 主页（geometry: home.*）
        // ------------------------------------------------------------------

        /// <summary>LOGO 摆放区 (510,180,900×360) —— **坐标按用户口径不改**，新 LOGO 等比缩放居中放进去（不撑满）。</summary>
        public static readonly Rect LogoBox = new Rect(510f, 180f, 900f, 360f);

        /// <summary>
        /// 旧 LOGO 素材的透明边裁剪框（`logo-final-alpha.png` 1536×1024 的 alpha bbox，Unity 左下原点）。
        /// 裁剪后 1045×931，按 900×360 等比 contain = 404×360 @ (758,180)。
        /// 主页已换成新双行标 `logo-home`（1918×1015，图片贴边无留白），这条只在「退回旧素材」时生效。
        /// </summary>
        public static readonly Rect LogoTrimRect = new Rect(272f, 63f, 1045f, 931f);

        /// <summary>
        /// LOGO 在屏上的实际矩形 = 素材按 900×360 盒子**等比 contain 居中**的结果。
        /// 新标 `logo-home` 1918×1015（比例 1.890）高度吃满：360 × 1.890 = **680×360**，
        /// 横向居中于盒子：x = 510 + (900-680)/2 = **620**，y = 180（= geometry 的 contain 结果）。
        /// </summary>
        public static readonly Rect LogoDrawRect = new Rect(620f, 180f, 680f, 360f);

        /// <summary>「按任意键开始游戏」文本盒 (660,736,600×52)，字号 36。</summary>
        public static readonly Rect HintBox = new Rect(660f, 736f, 600f, 52f);

        /// <summary>提示文字字号。</summary>
        public const int HintFontSize = 36;

        /// <summary>提示闪烁周期（秒）—— 用户口径 1.2s。</summary>
        public const float HintBlinkPeriodSec = 1.2f;

        /// <summary>闪烁时的最低不透明度（不闪到全黑，读得出「还在」）。</summary>
        public const float HintBlinkMinAlpha = 0.28f;

        // ------------------------------------------------------------------
        // 菜单（geometry: menu.*）
        // ------------------------------------------------------------------

        /// <summary>菜单标题文本盒 (660,176,600×60)（mockup screen-2 实测；geometry 未收录标题）。</summary>
        public static readonly Rect MenuTitleBox = new Rect(660f, 176f, 600f, 60f);

        /// <summary>
        /// 选择模式页标题字号 **34**（2026-11-27 新皮口径：标题 34 Bold #EAF2FF）。
        /// 本常量现在**只被 <see cref="ModeScreen"/> 用**（旧人数页已合并进模式页）；44 是旧皮的字号。
        /// </summary>
        public const int MenuTitleFontSize = 34;

        /// <summary>菜单副标题文本盒 (520,246,880×32)。</summary>
        public static readonly Rect MenuSubBox = new Rect(520f, 246f, 880f, 32f);

        /// <summary>选择模式页副标题字号 **20**（新皮口径：副标题 20 #9FB0C8；旧皮 22）。</summary>
        public const int MenuSubFontSize = 20;

        /// <summary>
        /// 人数卡 1 基准框 (620,390,260×300)（geometry: menu.card1_base）。
        /// 两卡中心 x = 750 / 1170（= 960 ± (半卡宽 130 + 半间隙 80)），**间隙 160**，整体仍严格对称于屏幕中心 960：
        /// 左留白 620、右留白 1920 - 1300 = 620。
        /// 旧口径 680 / 980（中心 810 / 1110、间隙仅 40）——用户反馈"两卡几乎贴在一起"，本轮拉开到 160。
        /// 注意：用户建议里的「960 ± (130 + 80) = 720 / 1200」是笔误 —— 该式等于 960 ± 210 = 750 / 1170；
        /// 720 / 1200 对应的是间隙 220。
        /// </summary>
        public static readonly Rect Card1Base = new Rect(420f, 278f + ModeCardFocusLift, 508f, 554f);

        /// <summary>人数卡 2 (1040,390,260×300)（geometry: menu.card2）；与卡 1 的间隙 160。</summary>
        public static readonly Rect Card2 = new Rect(984f, 292f, 502f, 531f);

        /// <summary>选中态放大倍数 1.06（260×300 → 276×318）。</summary>
        public const float CardSelectedScale = 1.06f;

        /// <summary>人数卡圆角（素材自带 r16，这里只用于信息；9-slice 由 spriteBorder 决定）。</summary>
        public const float CardRadius = 16f;

        // ------------------------------------------------------------------
        // 模式卡的焦点框（遥控器焦点 = 卡上**唯一**一层框）
        //   2026-11-27 用户口径：「这有 2 个选中框，把里面的选中框删除」——
        //   卡内侧那层 6px 绿边 + 12px 绿光晕（原 CardEdgeW / CardEdgeGlow / CardEdgeGlowAlpha）
        //   整层删除，节点都不再创建；选中态改由**卡本体**表达（cell-selected 自带 1px 边 +
        //   1.06 倍放大 + 标题变强调绿），焦点仍由这一层青框表达。
        //   几何：青框在卡片外侧 12..18px（内沿离卡边 12px），青光晕再向外 8px。
        // ------------------------------------------------------------------

        /// <summary>焦点青框宽度 6px（旧实现 4px 深绿描边）。</summary>
        public const float CardFocusW = 6f;

        /// <summary>焦点青框内沿离卡片边缘的距离 12px（要求 10~14）。</summary>
        public const float CardFocusInset = 12f;

        /// <summary>焦点青框外的青色光晕宽度 8px。</summary>
        public const float CardFocusGlow = 8f;

        /// <summary>青光晕峰值不透明度 0.30。</summary>
        public const float CardFocusGlowAlpha = 0.30f;

        /// <summary>焦点框贴图相对卡片边缘的每边外扩量 = 内沿 12 + 框宽 6 + 光晕 8 = 26。</summary>
        public const float CardFocusOutset = CardFocusInset + CardFocusW + CardFocusGlow;

        /// <summary>卡内大数字字号 120。</summary>
        public const int CardNumberFontSize = 120;

        /// <summary>卡内大数字基线（mockup: baseline=565 → 盒中心 565-120*0.36=521.8）。</summary>
        public const float CardNumberCenterY = 521.8f;

        /// <summary>卡内小字「单人 / 双人」字号 28。</summary>
        public const int CardLabelFontSize = 28;

        /// <summary>卡内小字基线（mockup: baseline=627 → 盒中心 627-28*0.36=616.9）。</summary>
        public const float CardLabelCenterY = 616.9f;

        /// <summary>数字与小字之间的细分隔线：120×2 @ y=596。</summary>
        public static readonly Rect CardDivider = new Rect(0f, 596f, 120f, 2f);

        /// <summary>「测试功能」按钮尺寸 212×56。</summary>
        public static readonly Vector2 TestButtonSize = new Vector2(212f, 56f);

        /// <summary>上排测试按钮顶边 y=48（geometry: menu.test_top_*）。</summary>
        public const float TestTopY = 48f;

        /// <summary>下排测试按钮顶边 y=976（geometry: menu.test_bot_*）。</summary>
        public const float TestBottomY = 976f;

        /// <summary>测试按钮左起 x=60、间距 24（geometry: x = 60 + i*(212+24)）。</summary>
        public const float TestLeftX = 60f;

        /// <summary>测试按钮横向步距。</summary>
        public const float TestStepX = 236f;

        /// <summary>测试按钮字号 24。</summary>
        public const int TestFontSize = 22;

        /// <summary>「玩法与操作说明」浮层面板（9-slice panel-main 实际拉伸到 1000×760，用于 9-slice 大尺寸验证）。</summary>
        public static readonly Rect RulesPanel = new Rect(460f, 160f, 1000f, 760f);

        // ------------------------------------------------------------------
        // 选模式页「角色段位」按钮（正式包也建，用户 2026-11-26）
        //   位置：两张模式卡（390..690）下方的独立一行，260×56 @ (830,734) —— 屏幕中心 960 居中。
        //   为什么是 y=734：卡底 690 下 44px；开发版下排测试按钮顶边 976（212×56），中间还有 186px 空档，
        //   两态都不会与任何控件重叠（开发版下排按钮 / 正式版底部提示行都不在 690..976 里）。
        //   字号 22（与开发版测试按钮同一档；比卡内标题 34 小、比卡内说明 18 大）。
        // ------------------------------------------------------------------

        /// <summary>「角色段位」按钮矩形 (830,734,260×56)。</summary>
        public static readonly Rect ModeRoleTierBox = new Rect(830f, 900f, 260f, 56f);

        /// <summary>「角色段位」按钮字号 22。</summary>
        public const int ModeRoleTierFontSize = 22;

        /// <summary>浮层标题字号。</summary>
        public const int RulesTitleFontSize = 34;

        /// <summary>浮层正文行高。</summary>
        public const float RulesLineHeight = 34f;

        // ------------------------------------------------------------------
        // 选角屏「自由光标」（跟随右手腕连续移动的手形光标）
        //   形态 = 玩家色光晕（84，α0.32，外）+ **手形矢量图**（72，白面 #F2FBFF + 3px 青边 #63E4E4，内）
        //   1P 光晕用 TextAccent 绿、2P 用 SelectScreen.Color2P 橙；手形图贴原色（不染色），
        //   和「只给遥控器焦点用青色」的语义分开：玩家色只出现在光晕上。
        //   旧形态（白面 48 + 青环 56 + icon-hand 30 三层叠加）2026-11-24 退役：
        //   用户口径「组合出来的圆点不像手」，改成一张五指并拢的矢量手形（UI/cursor-hand）。
        // ------------------------------------------------------------------

        /// <summary>自由光标光晕直径 84（最外圈，玩家色，低 alpha）。</summary>
        public const float FreeCursorGlowSize = 84f;

        /// <summary>玩家色光晕不透明度 0.32（够亮能读出 1P / 2P，又不盖住格子）。</summary>
        public const float FreeCursorGlowAlpha = 0.32f;

        /// <summary>
        /// 手形光标边长 72（素材 256² 四周留白 → 实际墨迹约 159×214，换算到屏上约 45×60）。
        /// 素材是方图、手形居中，所以 72×72 贴上去视觉中心就是 <see cref="FreeCursorGlowSize"/> 圆心的位置。
        /// </summary>
        public const float FreeCursorHandSize = 72f;

        // ------------------------------------------------------------------
        // 选角屏「握拳 = 确认」的进度环 / 确认闪光（2026-11-25 用户口径）
        //   进度环：青色 #63E4E4，顺时针填充 0→100%，只在握拳时出现、松手立刻消失；
        //   确认闪光：光标闪一下绿 0.15s + 目标格亮绿边 + 勾选角标（角标由 SelectScreen 现有逻辑画）。
        // ------------------------------------------------------------------

        /// <summary>进度环外径 84（= 自由光标光晕直径，环正好套在手形外侧）。</summary>
        public const float FistRingSize = 84f;

        /// <summary>进度环线宽 7px（84 外径下既看得清又不压住手形）。</summary>
        public const float FistRingThickness = 7f;

        /// <summary>进度环颜色 #63E4E4（游戏里的光晕青，与 <see cref="FocusCyan"/> 同源）。</summary>
        public static readonly Color FistRingColor = FocusCyan;

        /// <summary>进度环底圈颜色（深蓝黑，α0.38）：亮格子上也能读出「环走到哪」。</summary>
        public static readonly Color FistRingBackColor = new Color(0.02f, 0.05f, 0.09f, 0.38f);

        /// <summary>确认闪光的绿色 #7DE07D（与 <see cref="TextAccent"/> 同源）。</summary>
        public static readonly Color ConfirmFlashColor = TextAccent;

        /// <summary>确认闪光时长 0.15s（光标绿闪 + 目标格绿边同步）。</summary>
        public const float ConfirmFlashSec = 0.15f;

        // ------------------------------------------------------------------
        // 结算页（换新皮）
        // ------------------------------------------------------------------

        /// <summary>
        /// 结算成绩牌左侧头像的边长 40。
        /// 槽位是 `badge-rank-sm` 贴图自带的（图内 (11,20)、49×49 的圆角空位，原版放摄像头裁出来的头像）；
        /// 本工程没有相机纹理读回通路（HANDOFF「结算头像」），改用**角色头像** `UI/avatar-*` 填满它 ——
        /// 空着就是用户在结算页看到的那颗纯黑圆角方块。
        /// </summary>
        public const float ResultAvatarSize = 40f;

        /// <summary>头像在成绩牌内的左上角 x（槽位圆心 35.5，40 宽 → 15.5，取 16）。</summary>
        public const float ResultAvatarX = 16f;

        /// <summary>头像在成绩牌内的左上角 y（槽位圆心 44，40 高 → 24）。</summary>
        public const float ResultAvatarY = 24f;

        /// <summary>
        /// 节数文字为头像让位的右移量 14：槽位右沿在 58，23px 的「25 节」居中时左沿约 47 会压到头像；
        /// 右移后左沿约 61，与槽位留 3px 空隙（名字 15px 最多仍只压到槽位右沿 2px，且文字画在头像之上）。
        /// </summary>
        public const float ResultLengthShift = 14f;

        /// <summary>结算页「大魔王」段位胶囊的高度 48：chip 九宫格的上下 border 各 24，再矮圆角会被压扁。</summary>
        public const float DemonChipH = 48f;

        /// <summary>结算页「大魔王」段位胶囊的左右内边距 12（文字 RectTransform 不动，胶囊按文字宽 + 24 算）。</summary>
        public const float DemonChipPadX = 12f;

        // ------------------------------------------------------------------
        // 结算页版式（设计图硬坐标 · docs/ui-v2/geometry.json 的 result.* 同一份数值）
        //   **计分板面板（360..1560 × 280..840 的圆角半透底）已按用户 2026-11-26 口径整块删除**：
        //     节点与贴图都不建，柱子背后直接露出结算背景 bg-result。它的几何只剩下面两条还活着：
        //     · 柱脚线 = 底板顶边 y=840（<see cref="ResultBoardBottom"/>，ResultStage 的地平线用它）；
        //     · 蛇柱区 1104 宽（<see cref="ResultBarsArea"/>，决定 8 根柱子的水平跨度 0.575）。
        //   两钮 300×64、间距 40、整组居中：x 640..1280 → 再来一局 640 / 回到主页 980，y=872（在底板上层）
        //   提示行：屏幕水平居中（中心 960,970）、600×40、字号 30、#C8D6EA；在两颗按钮（底 936）下方 14px
        // ------------------------------------------------------------------

        /// <summary>
        /// 柱脚线 / 底板顶边 y = 840（原计分板面板的板底）：蛇柱的柱脚就落在这条线上，与底板顶边重合。
        /// 面板已删，这条线仍是 <see cref="PoseSnake.Presentation.ResultStage"/> 地平线（HorizonLiftToBoard）的唯一口径。
        /// </summary>
        public const float ResultBoardBottom = 840f;

        /// <summary>原计分板内「蛇柱区」内区 (408,320,1104×440)（geometry: result.bars_area）——3D 柱的水平跨度仍按它（0.575）。</summary>
        public static readonly Rect ResultBarsArea = new Rect(408f, 320f, 1104f, 440f);

        /// <summary>「再来一局」(640,872,300×64)：底板顶边 840 起，上沿留 32px。</summary>
        public static readonly Rect ResultAgain = new Rect(349f, 836f, 597f, 145f);

        /// <summary>「回到主页」(980,872,300×64)；与左边那只间距 = 980 − 940 = 40。</summary>
        public static readonly Rect ResultHome = new Rect(974f, 836f, 587f, 144f);

        /// <summary>结算按钮宽 300（几何表 result.again / result.home 的 w）。</summary>
        public const float ResultButtonW = 300f;

        /// <summary>结算按钮高 64。</summary>
        public const float ResultButtonH = 64f;

        /// <summary>两钮间距 40（940 → 980）。</summary>
        public const float ResultButtonGap = 40f;

        /// <summary>结算按钮顶边 y = 872（底板顶边 840 + 32；按钮整组 872..936 落在底板上）。</summary>
        public const float ResultButtonY = 872f;

        /// <summary>结算按钮字号 24（300×64 的按钮上，22 偏小、26 会顶到键帽）。</summary>
        public const int ResultButtonFontSize = 24;

        /// <summary>
        /// 提示行「按 OK 或 举手 1.5 秒」的盒宽 600（中心锚点摆放，宽度只决定左右余量；30 号字实际墨宽约 300）。
        /// 盒高见 <see cref="ResultHintBoxH"/>，中心见 <see cref="ResultHintCenterX"/> / <see cref="ResultHintCenterY"/>。
        /// </summary>
        public const float ResultHintBoxW = 600f;

        /// <summary>提示行盒高 40：30 号字的字形高约 38，MiddleCenter 上下各留 1px，顶不到按钮（按钮底 936）。</summary>
        public const float ResultHintBoxH = 40f;

        /// <summary>提示行中心 x = 屏幕中心 960（用户 2026-11-26 口径：水平居中，实测包围盒中心必须 960±2）。</summary>
        public const float ResultHintCenterX = RefW * 0.5f;

        /// <summary>
        /// 提示行中心 y = 970（盒 950..990）：按钮底 936 下 14px，仍在用户给的 950~990 区间，且不压按钮。
        /// 用中心锚点摆放（<see cref="PlaceScreenCenterAnchor"/>），改字号 / 盒高都不会把中心带偏。
        /// </summary>
        public const float ResultHintCenterY = 1040f;

        /// <summary>提示行字号 30（用户 2026-11-26：原 15 号看不清；28~32 档取中，电视上 1 参考像素 = 1 设备像素）。</summary>
        public const int ResultHintFontSize = 30;

        /// <summary>提示行墨色 #C8D6EA（用户口径「#C8D6EA 或更亮」；原来的次文字色 #9FB0C8 @α0.85 偏暗）。</summary>
        public static readonly Color ResultHintInk = Hex("#C8D6EA");

        // ------------------------------------------------------------------
        // 结算页底部底板（用户 2026-11-26 口径）
        //   全屏等宽（x 0..1920）、从 y=840 一直铺到页面最底部（y=1080）；
        //   顶边正好接住计分板底边 = 蛇柱柱脚线（840），
        //   两钮 872..936 与提示行 950..976 整组落在底板之上（建在底板之后 = 画在它上层）；
        //   深色半透明 #0B1220 α0.85 + 顶部一条 1px 亮边 #7DE07D α0.35；**不要圆角**（等宽贴边）。
        // ------------------------------------------------------------------

        /// <summary>
        /// 底板高度 240 = 1080 − 840：从底板顶边一直铺到页面最底部。
        /// 摆放用「贴屏幕底边 + 横向铺满」（UiKit.PlaceBottomStretch），非 16:9 的电视上也永远是
        /// 「与屏幕等宽 + 到页面最底部」，不会在画面下方留缝。
        /// </summary>
        public const float ResultPlateH = 240f;

        /// <summary>底板顶边的设计坐标 y = 1080 − 240 = 840：和计分板底边重合，两颗按钮 872..936 整组压在底板上。</summary>
        public const float ResultPlateTopY = RefH - ResultPlateH;

        /// <summary>底板底色 #0B1220 @ α0.85（深色半透明：蛇柱透一点点，字压在上面仍读得清）。</summary>
        public static readonly Color ResultPlateTint = Hex("#0B1220", 0.85f);

        /// <summary>
        /// 底板顶部 1px 亮边 —— **2026-11-27 用户口径「各个底板顶部两条线都删除」后改为全透明**
        /// （节点还在、位置不变，只是画不出来；要回滚把 α 改回 0.35f 即可）。
        /// 原值 <c>#7DE07D @ α0.35</c>：只做一条分隔线，不做圆角。
        /// 底板与舞台的界线现在由 <see cref="ResultPlateTint"/> 的色差本身表达，不再叠亮边。
        /// </summary>
        public static readonly Color ResultPlateEdgeTint = Hex("#7DE07D", 0f);

        /// <summary>底板顶部亮边的厚度 1px。</summary>
        public const float ResultPlateEdgeH = 1f;

        // ------------------------------------------------------------------
        // 大魔王积分面板（结算页之上的弹出层；设计稿没给坐标，按「居中面板」自定）
        //   面板 760×560 居中 = (580,260)；徽章 200×200 居中在面板上半部（324..524）；
        //   进度条 520×18；底部「确定」300×64（726..790，离板底 30）；面板下垫一层 alpha 0.55 的暗幕。
        // ------------------------------------------------------------------

        /// <summary>积分面板矩形 (580,280,760×520)：屏幕居中。</summary>
        public static readonly Rect DemonPanelBox = new Rect(580f, 260f, 760f, 560f);

        /// <summary>面板下暗幕的不透明度 0.55（暂停页那一套暗幕风格，压暗但不遮死结算页）。</summary>
        public const float DemonScrimAlpha = 0.55f;

        /// <summary>段位徽章直径 200（结算页档：徽章规范里「结算用 96」的 2 倍档，占位框要足够大）。</summary>
        public const float DemonBadgeSize = 200f;

        /// <summary>段位徽章圆心 x（面板水平居中）。</summary>
        public const float DemonBadgeCenterX = 960f;

        /// <summary>段位徽章圆心 y（面板上半部：徽章 200 高 → 344..544）。</summary>
        public const float DemonBadgeCenterY = 424f;

        /// <summary>面板标题 (600,300,420×38)（面板左边 20 / 顶边 20）。</summary>
        public static readonly Rect DemonPanelTitleBox = new Rect(600f, 280f, 420f, 38f);

        /// <summary>右上角「返回键关闭」(980,302,340×34)，右沿 1320 = 面板右沿 − 20。</summary>
        public static readonly Rect DemonPanelBackHintBox = new Rect(980f, 282f, 340f, 34f);

        /// <summary>晋级提示 (600,546,720×28)，居中在徽章正下方。</summary>
        public static readonly Rect DemonPromoteBox = new Rect(600f, 528f, 720f, 28f);

        /// <summary>「段位名 + 分数」(600,576,720×34)，34px 居中。</summary>
        public static readonly Rect DemonTierLineBox = new Rect(600f, 560f, 720f, 36f);

        /// <summary>积分进度条 (700,618,520×18)。</summary>
        public static readonly Rect DemonProgressBox = new Rect(700f, 606f, 520f, 18f);

        /// <summary>进度读数「1271 / 1500」（满级时「距下一颗星 400 / 1000」）(700,640,520×24)。</summary>
        public static readonly Rect DemonProgressLabelBox = new Rect(700f, 628f, 520f, 24f);

        /// <summary>本局得分「本局 +37」(600,668,720×28)。</summary>
        public static readonly Rect DemonThisRoundBox = new Rect(600f, 658f, 720f, 28f);

        /// <summary>连胜 / 总场次「连胜 3 · 已打 47 局」(600,698,720×24)。</summary>
        public static readonly Rect DemonStreakBox = new Rect(600f, 690f, 720f, 24f);

        /// <summary>面板底部「确定」按钮 300×64 居中 @ (810,728)。</summary>
        public static readonly Rect DemonOkBox = new Rect(810f, 726f, 300f, 64f);

        // ------------------------------------------------------------------
        // 大魔王积分面板 · 满级（烛龙）布局（用户 2026-11-26：满级要显示「星级」）
        //   普通段 = 上面那套 760×560 @ (580,260)（**一个像素都不动**）；
        //   满级（Tier == 烛龙）= 760×620 @ (580,230)（仍是屏幕居中：230..850，中心 540），
        //   多出的 60px 全部给「星级行 + 满级提示」：标题 / 徽章 / 晋级整体上移 30，
        //   进度条 / 读数 / 本局 / 连胜 / 确定整体下移 22~44（每行间隙与原版同口径 4~8px）。
        //   一行放 10 个高级形象的实际宽度（见 DemonStar* 常量）：
        //     10x40 + 9x8 = 472；最坏再 + 组间 10 + 4 小星 (4x24+3x8 = 120) → 602 <= 720（星区宽 720），
        //     所以 10 个高级形象永远一行放得下，不换行、不缩比；余下 118px 是两侧居中留白。
        // ------------------------------------------------------------------

        /// <summary>满级面板矩形 (580,230,760×620)：屏幕居中（230..850）。</summary>
        public static readonly Rect DemonPanelBoxFull = new Rect(580f, 230f, 760f, 620f);

        /// <summary>满级面板标题 (600,250,420×38)（面板顶边 230 + 20）。</summary>
        public static readonly Rect DemonPanelTitleBoxFull = new Rect(600f, 250f, 420f, 38f);

        /// <summary>满级面板右上角「返回键关闭」(980,252,340×34)，右沿仍是面板右沿 − 20。</summary>
        public static readonly Rect DemonPanelBackHintBoxFull = new Rect(980f, 252f, 340f, 34f);

        /// <summary>满级面板徽章圆心 y = 394（面板顶边 230 + 64 = 294 起，200 高 → 294..494）。</summary>
        public const float DemonBadgeCenterYFull = 394f;

        /// <summary>满级面板晋级提示 (600,498,720×28)（徽章底 494 + 4）。</summary>
        public static readonly Rect DemonPromoteBoxFull = new Rect(600f, 498f, 720f, 28f);

        /// <summary>满级面板「段位名 + 分数」(600,530,720×36)。</summary>
        public static readonly Rect DemonTierLineBoxFull = new Rect(600f, 530f, 720f, 36f);

        /// <summary>星级行 (600,572,720×48)：小星 / 高级形象在这一行里水平居中，行高 48 &gt; 高级形象 40。</summary>
        public static readonly Rect DemonStarRowBox = new Rect(600f, 572f, 720f, 48f);

        /// <summary>满级进度条 (700,628,520×18)：满级时它是「距下一颗星」的进度条。</summary>
        public static readonly Rect DemonProgressBoxFull = new Rect(700f, 628f, 520f, 18f);

        /// <summary>满级进度读数 (700,650,520×24)：<c>距下一颗星 400 / 1000</c> / <c>已满星 50 / 50</c>。</summary>
        public static readonly Rect DemonProgressLabelBoxFull = new Rect(700f, 650f, 520f, 24f);

        /// <summary>满级本局得分 (600,680,720×28)。</summary>
        public static readonly Rect DemonThisRoundBoxFull = new Rect(600f, 680f, 720f, 28f);

        /// <summary>满级连胜 / 总场次 (600,712,720×24)。</summary>
        public static readonly Rect DemonStreakBoxFull = new Rect(600f, 712f, 720f, 24f);

        /// <summary>满级提示行 (600,740,720×20)：<c>已达最高段位 · 每 1000 分一颗星（上限 50）</c>。</summary>
        public static readonly Rect DemonFullHintBox = new Rect(600f, 740f, 720f, 20f);

        /// <summary>满级面板底部「确定」300×64 @ (810,770)（面板底 850 − 16）。</summary>
        public static readonly Rect DemonOkBoxFull = new Rect(810f, 770f, 300f, 64f);

        /// <summary>高级形象（5 星合一）的尺寸 40：小星 24 的 1.67 倍（规范要求 1.6~1.8 倍）。</summary>
        public const float DemonGrandStarSize = 40f;

        /// <summary>单颗小星尺寸 24。</summary>
        public const float DemonSmallStarSize = 24f;

        /// <summary>高级形象背后的柔光晕直径 56（= 40 × 1.4，只做发光，不计入"星体尺寸"）。</summary>
        public const float DemonGrandStarGlowSize = 56f;

        /// <summary>同类星之间的间隙 8。</summary>
        public const float DemonStarGap = 8f;

        /// <summary>高级形象组与剩余小星之间的间隙 10（比同类间隙大 2，一眼看出"5 星压成 1 个"）。</summary>
        public const float DemonStarGroupGap = 10f;

        /// <summary>小星色 #FFD93D（金）。</summary>
        public static readonly Color DemonStarInk = Hex("#FFD93D");

        /// <summary>高级形象色 #FFF3C4（白金：比小星更亮，与烛龙段位色同源）。</summary>
        public static readonly Color DemonGrandStarInk = Hex("#FFF3C4");

        // ------------------------------------------------------------------
        // 大魔王积分弹层 · 双人左右列（仅 2P；普通结算舞台和 1P 沿用各自坐标）
        // 以面板两半各自的中心对齐；面板可视宽 1360，列宽 552，面板外缘留 64，中缝留 128。
        // ------------------------------------------------------------------

        public static readonly Rect DemonPanelBox2P = new Rect(280f, 300f, 1360f, 480f);
        public static readonly Rect DemonPanelTitleBox2P = new Rect(300f, 320f, 420f, 38f);
        public static readonly Rect DemonPanelBackHintBox2P = new Rect(1280f, 322f, 340f, 34f);
        public static readonly Rect DemonOkBox2P = new Rect(810f, 700f, 300f, 64f);

        public const int DemonSeatNameFontSize = 24;
        public const int DemonSeatDetailFontSize = 24;
        public const int DemonSeatLabelFontSize = 18;

        private static Rect DemonSeatBox2P(int seat, float y, float w, float h)
        {
            float cx = DemonPanelBox2P.x + DemonPanelBox2P.width * (seat == 0 ? 0.25f : 0.75f);
            return new Rect(cx - w * 0.5f, y, w, h);
        }

        public static Rect DemonSeatNameBox2P(int seat) { return DemonSeatBox2P(seat, 410f, 552f, 92f); }
        public static Rect DemonSeatDetailBox2P(int seat) { return DemonSeatBox2P(seat, 508f, 552f, 64f); }
        public static Rect DemonSeatBarBox2P(int seat) { return DemonSeatBox2P(seat, 588f, 520f, 18f); }
        public static Rect DemonSeatLabelBox2P(int seat) { return DemonSeatBox2P(seat, 616f, 552f, 28f); }


        /// <summary>2P 结算页右上角胶囊的高度（两行 16 号字：48 的九宫格下界压不住两行，抬到 52）。</summary>
        public const float DemonChipH2P = 52f;

        /// <summary>2P 结算页胶囊里两行文字相对胶囊中心的 y 偏移（±11 = 两行 22 高的行盒上下排开）。</summary>
        public const float DemonChipLineOffsetY = 11f;

        // ------------------------------------------------------------------
        // 大魔王积分面板 · 进度条程序动画（用户 2026-11-26：「显示时进度条要有涨的过程，做程序动画」）
        //   只有时间常量 + 曲线，零美术资源；面板自己按 Time.unscaledDeltaTime 推进。
        // ------------------------------------------------------------------

        /// <summary>非满级：旧位置 → 新位置的增长时长 0.80s（数字滚动同一时长，ease-out 三次曲线）。</summary>
        public const float DemonAnimProgressSec = 0.80f;

        /// <summary>晋级 A 段：旧段进度涨到满 0.50s。</summary>
        public const float DemonAnimPromoteFillSec = 0.50f;

        /// <summary>晋级 B 段：段位名 + 徽章淡入新段 0.20s。</summary>
        public const float DemonAnimPromoteFadeSec = 0.20f;

        /// <summary>晋级 C 段：新段内从 0 涨到本局进度 0.50s（A+B+C = 1.20s，不超用户要求的 1.2s）。</summary>
        public const float DemonAnimPromoteGrowSec = 0.50f;

        /// <summary>满级：星进度条（距下一颗星 0..1000）的推进时长 0.60s。</summary>
        public const float DemonAnimFullBarSec = 0.60f;

        /// <summary>满级：分数数字的滚动时长 0.80s（与非满级同一口径）。</summary>
        public const float DemonAnimFullNumberSec = 0.80f;

        /// <summary>满级：相邻两颗新星弹出的间隔 0.06s。</summary>
        public const float DemonAnimStarPopGapSec = 0.06f;

        /// <summary>满级：单颗新星弹出的时长 0.20s（0.6 → 1.15 → 1.0）。</summary>
        public const float DemonAnimStarPopSec = 0.20f;

        /// <summary>满级：新星弹出的起始缩放 0.6。</summary>
        public const float DemonAnimStarPopFrom = 0.60f;

        /// <summary>满级：新星弹出的过冲缩放 1.15。</summary>
        public const float DemonAnimStarPopPeak = 1.15f;

        /// <summary>晋级：切换段位时徽章环的短促高亮时长 0.30s（1.0 → 1.25 → 1.0）。</summary>
        public const float DemonAnimHighlightSec = 0.30f;

        /// <summary>晋级：徽章环高亮的峰值倍数 1.25。</summary>
        public const float DemonAnimHighlightPeak = 1.25f;

        /// <summary>六个段位的主色（§11.2 段位表：小小蛇冷灰蓝 / 赤链蛇青 / 王蛇品红 / 巴蛇金 / 相柳紫 / 烛龙白金）。</summary>
        private static readonly Color[] DemonTierPalette =
        {
            Hex("#A9B6C8"),   // 0 小小蛇
            Hex("#63E4E4"),   // 1 赤链蛇
            Hex("#F06BD6"),   // 2 王蛇
            Hex("#FFD93D"),   // 3 巴蛇
            Hex("#B07CFF"),   // 4 相柳
            Hex("#FFF3C4")    // 5 烛龙（白金；渐变做不了，取白金亮端）
        };

        /// <summary>段位号 → 徽章主色（越界自动夹，绝不返回 null）。</summary>
        public static Color DemonTierColor(int tier)
        {
            int i = tier < 0 ? 0 : (tier >= DemonTierPalette.Length ? DemonTierPalette.Length - 1 : tier);
            return DemonTierPalette[i];
        }

        // ------------------------------------------------------------------
        // 局内设置弹窗（docs/ui-v2/geometry.json 的 settings.* · 设计坐标 1920×1080）
        //   面板 820×620 @(550,230) —— 屏幕正中（左右 550、上下 230 都是居中余量）；
        //   头部 820×72；底部「关闭」600×64 @(660,720)；视口 (590,302) 740×398。
        //   **2026-11-27「调试区 UI 美化」后内容改为单列**：视口内左右内边距 16 → 可用宽 708，
        //   标题 x=16、数值右对齐到 724、滑条 16..724（详见 SettingsPanel 顶部「内容排版规格」）；
        //   下面 SettingsRowW / SettingsColLeftX / SettingsColRightX / SettingsRowH / SettingsRowHButton
        //   是 2026-11-26 两栏版（左栏名称 / 右栏控件）的历史口径，新版代码已不再引用它们
        //   —— 保留是为了不破坏别的页面 / 离线脚本对这个命名块的引用。
        // ------------------------------------------------------------------

        /// <summary>设置弹窗 (550,230,820×620)（geometry: settings.panel，半透明压层 · 暂停仍可见）。</summary>
        public static readonly Rect SettingsPanelBox = new Rect(550f, 230f, 820f, 620f);

        /// <summary>设置弹窗头部 (550,230,820×72)（geometry: settings.header）。</summary>
        public static readonly Rect SettingsHeaderBox = new Rect(550f, 230f, 820f, 72f);

        /// <summary>底部「关闭」(660,720,600×64)（geometry: settings.close，返回暂停）。</summary>
        public static readonly Rect SettingsCloseBox = new Rect(660f, 720f, 600f, 64f);

        /// <summary>行宽 350（geometry: settings.* 的 w）。</summary>
        public const float SettingsRowW = 350f;

        /// <summary>左栏 x = 590（geometry: settings.mute / silhouette / wall_death 的 x）。</summary>
        public const float SettingsColLeftX = 590f;

        /// <summary>右栏 x = 980（geometry: settings.bgm / cam_mode / ai_auto / character 的 x）。</summary>
        public const float SettingsColRightX = 980f;

        /// <summary>开关 / 滑条行高 52（geometry: settings.mute / bgm 的 h）。</summary>
        public const float SettingsRowH = 52f;

        /// <summary>按钮行高 48（geometry: settings.wall_death / character 的 h）。</summary>
        public const float SettingsRowHButton = 48f;

        /// <summary>滚动视口 (590,302,740×398)：顶边 = 头部底 302，底边 = 关闭顶 720 再留 20 间隙 = 700。</summary>
        public static readonly Rect SettingsViewport = new Rect(SettingsColLeftX, 302f, 740f, 398f);

        /// <summary>滚动指示条（4px 细条）在面板右内边距里：x=1338，宽 4，纵向与视口齐平。</summary>
        public const float SettingsScrollBarX = 1338f;

        /// <summary>滚动指示条宽 4px。</summary>
        public const float SettingsScrollBarW = 4f;

        /// <summary>焦点驱动的自动滚动：焦点行与视口上下边至少留 44px（2026-11-27 从 16 加到 44 —— 焦点行上面还压着小节标题 + 分隔线，16 会把它切掉）。</summary>
        public const float SettingsScrollMargin = 44f;

        /// <summary>滚动插值时间常数 τ=0.08s（指数平滑，与帧率无关）。</summary>
        public const float SettingsScrollTau = 0.08f;

        /// <summary>小节分隔线色 #2A3444（2026-11-27「调试区 UI 美化」；比正文弱一档，只做分组提示）。</summary>
        public static readonly Color SettingsSectionLine = Hex("#2A3444");

        /// <summary>头部标题字号 24（UI_NOTES §9.2 的字号档位之一；整屏主标题 58 / 正文 30 是 UI_ART §5.6 的整屏口径，820 宽面板用它会溢出）。</summary>
        public const int SettingsTitleFontSize = 24;

        /// <summary>行标题字号 15（UI_NOTES §9.2 档位；13 个汉字的行标题 = 195px，在 350 栏内不换行不溢出）。</summary>
        public const int SettingsLabelFontSize = 15;

        /// <summary>行内值的字号 15（与行标题同档，右对齐在右栏内）。</summary>
        public const int SettingsValueFontSize = 15;

        /// <summary>行内说明字号 11（UI_NOTES §9.2 档位；整行 740 宽 ≈ 67 个汉字，现有说明都不截断）。</summary>
        public const int SettingsDescFontSize = 11;

        /// <summary>小节标题字号 13（UI_NOTES §9.2 档位）。</summary>
        public const int SettingsSectionFontSize = 13;

        /// <summary>诊断读数 / 小标签字号 11。</summary>
        public const int SettingsReadoutFontSize = 11;

        /// <summary>行内按钮字号 13（350 栏里最长的「导出 JSON」= 84px，按钮 110 宽不溢出）。</summary>
        public const int SettingsButtonFontSize = 13;

        /// <summary>底部「关闭」按钮字号 20（UI_NOTES §9.2 档位；64 高的主操作按钮上，40 号的整屏按钮口径放不下）。</summary>
        public const int SettingsCloseFontSize = 20;

        // ---- 滑杆（BGM 音量 / 全部调参滑条共用一套） ----
        // 矢量稿只给了「BGM 音量」这一行的外框（350×52），没有画轨道与手柄；
        // 下面的像素值按「与 820 宽面板协调」定，出处 = 本文件的 SettingsRowW 与 UI_NOTES §9.2 的颜色四色：
        //   · 轨道 350−2×10 = 330 宽、8 高（行高 52 里占 1/6，读得清又不喧宾夺主）；
        //   · 手柄 20×20 圆形；两端各留 10（= 手柄半径）= 「两端留白」，手柄永远不会戳出轨道；
        //   · 轨道 #12283D（深蓝，压在深蓝面板上仍能看出槽），已填充 #7DE07D（强调绿），手柄 #EAF2FF（主文字色）；
        //   · 焦点时 UiNav 把手柄放大 1.5 倍并换成亮绿、加描边（原有焦点口径不变）。

        /// <summary>滑杆轨道高 8px。</summary>
        public const float SettingsSliderTrackH = 8f;

        /// <summary>滑杆手柄直径 20px（UiKit.NewSlider 的圆形手柄同尺寸）。</summary>
        public const float SettingsSliderHandle = 20f;

        /// <summary>滑杆两端留白 10px（= 手柄半径，保证手柄在两端不越出轨道）。</summary>
        public const float SettingsSliderEndPad = 10f;

        /// <summary>滑杆轨道色 #12283D。</summary>
        public static readonly Color SettingsSliderTrack = Hex("#12283D");

        // ------------------------------------------------------------------
        // 准备页头像框（用户 2026-11-26：「每张玩家卡顶部一个圆形头像框 Ø96，卡内水平居中」）
        //   · 卡宽 413.2（= 镜头框 385.2 + 2×14），Ø96 装得下 → **不缩**；
        //   · 卡内竖向排布（自上而下）：头像 96 → 昵称 24 → 「1P/2P」28 → 镜头框 420 → 状态 → 进度 → 已就绪；
        //     为腾出 96+24 的高度，镜头框从 561.6 收到 **420**（卡高 769.6 → 756，卡顶 / 卡底几乎不变，
        //     不会压到标题 / 副标题 / 底部提示行）；
        //   · 头像圆心 = 卡内水平中心（卡 x = ±388 时圆心 x 也是 ±388）；游客角标挂在圆心右下 (24,-28)。
        // ------------------------------------------------------------------

        /// <summary>
        /// 准备页头像直径 **Ø120**（2026-11-27 已确认版式：圆心压在取景框上边线正中，外露 60 / 内露 60）。
        /// 旧值为 Ø96（卡顶独立一行）；本轮头像上移到框线上，直径放大到 120，卡宽 413.2 仍装得下。
        /// </summary>
        public const float ReadyAvatarSize = 120f;

        /// <summary>头像外圈青环宽 2px（v2 版式：2px 青环 + 淡外发光；旧值 4px 甜甜圈环已不用）。</summary>
        public const float ReadyAvatarRingW = 2f;

        /// <summary>头像 → 昵称的行距 4px。</summary>
        public const float ReadyAvatarGapName = 4f;

        /// <summary>昵称行高 24（18 号字一行）。</summary>
        public const float ReadyAvatarNameH = 24f;

        /// <summary>昵称字号 18（「下方小字」：比 1P/2P 标签的 20 小一号）。</summary>
        public const int ReadyAvatarNameFontSize = 18;

        /// <summary>昵称盒宽 220（超出按 <see cref="UiTexts.FitName"/> 截断加 …）。</summary>
        public const float ReadyAvatarNameW = 220f;

        /// <summary>昵称 → 「1P/2P」标签的间距 4px。</summary>
        public const float ReadyAvatarGapTag = 4f;

        /// <summary>游客角标尺寸 46×24（16 号「游客」两个字 + 左右各 7 内边距）。</summary>
        public const float ReadyGuestBadgeW = 46f;
        public const float ReadyGuestBadgeH = 24f;

        /// <summary>游客角标字号 16（用户口径：16px，深底浅字，必须一眼可见）。</summary>
        public const int ReadyGuestBadgeFontSize = 16;

        /// <summary>游客角标圆心相对头像圆心的偏移（右下象限，压在圆环上）。</summary>
        public static readonly Vector2 ReadyGuestBadgeOffset = new Vector2(24f, -28f);

        /// <summary>游客角标底色 #0B1220 @ α0.94（深底）+ 浅字 #EAF2FF（浅字）。</summary>
        public static readonly Color ReadyGuestBadgeBg = Hex("#0B1220", 0.94f);

        /// <summary>头像占位底色（未解析身份 / 加载失败时的中性灰蓝 #2A3444）。</summary>
        public static readonly Color ReadyAvatarPlaceholderBg = Hex("#2A3444");

        /// <summary>头像正常底色（有角色 / 游客头像背后的深蓝，圆形裁切下的边衬）。</summary>
        public static readonly Color ReadyAvatarBg = Hex("#101B2B");

        /// <summary>
        /// 准备界面取景框高度 **500**（2026-11-27 用户口径：「准备镜面的镜像框上下拉高，现在太短」）。
        /// 旧值 420（2026-11-26 给卡顶头像腾地方时从 561.6 收下来的），本轮 +80 拉回 500；
        /// 宽度同轮微调 385.2 → 420（见 <c>ReadyLayer.CameraW</c> 的说明：让 4:3 摄像头的横向裁切量
        /// 与改前基本一致 0.688 → 0.630，画面不被过度放大）。
        /// </summary>
        public const float ReadyCameraH = 500f;

        // ------------------------------------------------------------------
        // 角色段位榜（选模式页「角色段位」进来；1920×1080 设计坐标）
        //   · 标题居中 y 96..156；副标题 160..186；
        //   · 行区从 y=212 起、每行 84 高、行距 8（一行 = 900 宽的 chip 底 + Ø56 头像 + 昵称 + 段位名 + 分数 + 星级）；
        //     最多 7 行（7×92 = 644 → 212..848 收住；下面 858 脚注、940 返回按钮，互不重叠）；
        //   · 返回按钮 300×64 @ (810,940)。
        // ------------------------------------------------------------------

        /// <summary>角色段位榜标题盒 (560,96,800×60)，44 号字居中。</summary>
        public static readonly Rect RoleTierTitleBox = new Rect(560f, 96f, 800f, 60f);

        /// <summary>角色段位榜标题字号 44（与选模式页标题同一档）。</summary>
        public const int RoleTierTitleFontSize = 44;

        /// <summary>角色段位榜副标题盒 (460,160,1000×26)，18 号字居中。</summary>
        public static readonly Rect RoleTierSubBox = new Rect(460f, 160f, 1000f, 26f);

        /// <summary>角色段位榜副标题字号 18。</summary>
        public const int RoleTierSubFontSize = 18;

        /// <summary>一行宽 900（屏幕水平居中：x 510..1410）。</summary>
        public const float RoleTierRowW = 900f;

        /// <summary>一行高 84。</summary>
        public const float RoleTierRowH = 84f;

        /// <summary>行距 8（84 + 8 = 92 的步距）。</summary>
        public const float RoleTierRowGap = 8f;

        /// <summary>第一行的顶边 y = 212。</summary>
        public const float RoleTierRowTopY = 212f;

        /// <summary>最多显示 7 行（第 7 行 764..848；脚注 858..882；「返回」940..1004 三者互不重叠）。</summary>
        public const int RoleTierMaxRows = 7;

        /// <summary>行内头像直径 56。</summary>
        public const float RoleTierAvatarSize = 56f;

        /// <summary>行内头像左边距 18（行内左边 → 头像左沿）。</summary>
        public const float RoleTierAvatarLeft = 18f;

        /// <summary>行内昵称字号 20。</summary>
        public const int RoleTierNameFontSize = 20;

        /// <summary>行内昵称盒宽 220（超出截断加 …）。</summary>
        public const float RoleTierNameW = 220f;

        /// <summary>行内段位名字号 24（比昵称大一号：段位是这一屏的主角）。</summary>
        public const int RoleTierTierFontSize = 24;

        /// <summary>行内分数 / 星级字号 20。</summary>
        public const int RoleTierPointsFontSize = 20;

        /// <summary>底部「返回」按钮 300×64 @ (810,940)。</summary>
        public static readonly Rect RoleTierBackBox = new Rect(810f, 940f, 300f, 64f);

        /// <summary>「返回」按钮字号 24。</summary>
        public const int RoleTierBackFontSize = 24;

        /// <summary>空态提示盒 (460,500,1000×40)，24 号字居中。</summary>
        public static readonly Rect RoleTierEmptyBox = new Rect(460f, 500f, 1000f, 40f);

        /// <summary>空态字号 24。</summary>
        public const int RoleTierEmptyFontSize = 24;

        /// <summary>脚注（行数超限 / 空态补充）盒 (460,858,1000×24)，16 号字居中。</summary>
        public static readonly Rect RoleTierFootnoteBox = new Rect(460f, 858f, 1000f, 24f);

        /// <summary>脚注字号 16。</summary>
        public const int RoleTierFootnoteFontSize = 16;

        // ------------------------------------------------------------------
        // 选择模式页 · 新皮（2026-11-27 用户口径「最后两个旧皮界面」）
        //   卡底板 = `panel-sub` 本体 + **border 36** 的九宫格切片（取用口 <see cref="UiSprites.ModeCard"/>）：
        //     `panel-main` 的 border 44 在 260 宽的卡上会把「顶部 44px 的竖向渐变」原样切进四个角，
        //     实测角上出现一块比中心亮的矩形（art-bake/probe/card-base-options.png 三选一对比图），
        //     所以按用户给的回退项走 panel-sub（36）。**没有替换任何素材**，只是换了一张已有的图 + 切片值。
        //   卡内字号：标题 24 Bold / 副标题 16（旧 34 / 18 在 260×300 的卡上会顶满）。
        //   焦点：卡 = 外圈青框 0.10s 淡入（本文件 ModeFocusFade*）；按钮 = UiNav 的 btn-sq 焦点光（同样 0.10s）。
        // ------------------------------------------------------------------

        /// <summary>模式卡底板的九宫格切片 36（panel-sub 本体；<see cref="UiSprites.ModeCard"/> 用这个值建 sprite）。</summary>
        public const float ModeCardBorder = 36f;

        /// <summary>卡内标题字号 24（Bold）。</summary>
        public const int ModeCardNameFontSize = 24;

        /// <summary>卡内副标题字号 16。</summary>
        public const int ModeCardSubFontSize = 16;

        /// <summary>人数选择器里 ◀ / ▶ 的字号 24（比读数 26 小一号，箭头不抢读数）。</summary>
        public const int ModeCountArrowFontSize = 24;

        /// <summary>开发版玩家角色步进按钮 160×40（新方形按钮；只有开发版建）。</summary>
        public static readonly Vector2 ModeDevBottomSize = new Vector2(160f, 40f);

        /// <summary>开发版下排 4 只的横向步距 176（= 160 + 16；整排 60..748，不压右下角的状态提示行）。</summary>
        public const float ModeDevBottomStep = 176f;

        /// <summary>开发版下排字号 18（40 高的方按钮上，22 会顶到键帽）。</summary>
        public const int ModeDevBottomFontSize = 18;

        /// <summary>卡焦点框淡入 0.10s（与 UiNav 的焦点发光同一个口径）。</summary>
        public const float ModeFocusFadeInSec = 0.10f;

        /// <summary>卡焦点框淡出 0.08s（与 UiNav 的焦点发光淡出同值）。</summary>
        public const float ModeFocusFadeOutSec = 0.08f;

        // ---- 模式卡的「厚度 + 投影 + 抬起」（2026-11-27 第七轮，用户口径「选择模式 2 个卡牌要有厚度，要在画面中突出」）----
        //   **卡本体换新贴图** `UI/card-mode`（360×420，九宫格 L36 / B76 / R36 / T36，圆角 18）：
        //     · 顶面 y 0..410：竖向渐变 #1B2A4A → #0C1526（旧底是 panel-sub 的平色 #0E1424，新的顶面更亮、
        //       下沿更沉，所以卡从背景里跳出来）；
        //     · 厚度侧面 y 410..420：**10px**（#05080F → #0A1220，最外 2px 是 #01050E 外描边）；
        //     · 顶面/侧面交界 1px 受光边 #9FEAF8 α0.35；
        //     · **没有顶部亮线**（上一轮刚删，这一轮没有加回来）。
        //   **为什么 bottom 切片是 76**：厚度 10 + 圆角 18 = 28 必须整段住在 bottom 切片里，
        //   切片区 1:1 绘制 ⇒ 260×300（和选中 276×318）下厚度都还是 10px，不会被拉伸变厚 / 变薄。
        //   厚度往卡的**下方**长，卡内内容（标题 / 说明 / 分隔线 / 人数器）坐标一个都不动。
        /// <summary>卡底贴上/左/右的九宫格切片 36（圆角 18 住在这一圈里，放大不糊角）。</summary>
        public const float ModeCardBorderSide = 36f;

        /// <summary>卡底贴的下切片 76 = 厚度 10 + 圆角 18 + 余量（九宫格按 1:1 画，所以厚度恒定）。</summary>
        public const float ModeCardBorderBottom = 76f;

        /// <summary>厚度侧面可见高度 10px（验收口径：卡底边到侧面底边的像素距离）。</summary>
        public const float ModeCardThickness = 10f;

        /// <summary>投影贴图的九宫格切片 80 = 高斯模糊 24 + 圆角 30 + 余量（拉伸时模糊边不被拉花）。</summary>
        public const float ModeCardShadowBorder = 80f;

        /// <summary>投影的高斯模糊半径 24px（σ=8，核半径 24 = 3σ）。</summary>
        public const float ModeCardShadowBlur = 24f;

        /// <summary>投影比卡外扩 12px（每一边；贴图里烘成「实体圆角矩形 = 卡 + 12」）。</summary>
        public const float ModeCardShadowOutset = 12f;

        /// <summary>投影贴图四周的透明留白 48px（= 模糊 24 + 24 余量）：绘制尺寸 = 卡 + 2×(12+48)。</summary>
        public const float ModeCardShadowPad = 48f;

        /// <summary>投影向下偏移 14px（贴图中心比卡中心低这么多，所以影子落在卡的下方）。</summary>
        public const float ModeCardShadowOffsetY = 14f;

        /// <summary>普通卡投影不透明度 0.45（贴图峰值 alpha = 1，浓度全部由 Image.color 给）。</summary>
        public const float ModeCardShadowAlpha = 0.45f;

        /// <summary>焦点卡投影略强 0.55（抬起来的那张影子更实）。</summary>
        public const float ModeCardShadowAlphaFocus = 0.55f;

        /// <summary>Count 态被压灰的那张卡投影更淡 0.40（它退到后面去了）。</summary>
        public const float ModeCardShadowAlphaDim = 0.40f;

        /// <summary>焦点抬起高度 6px（只抬 Shadow / Body / 青框三层，Content 不动）。</summary>
        public const float ModeCardFocusLift = 6f;

        /// <summary>焦点抬起过渡 0.12s（ease-out：快起慢收，不瞬跳）。</summary>
        public const float ModeCardFocusLiftSec = 0.12f;

        // ---- 大魔王积分面板 · 新皮（2026-11-27 用户口径：面板底 panel-main / 内盘 / 轨道三色）----

        /// <summary>积分面板底板的九宫格切片 44（panel-main 新卡；与 .meta 的 spriteBorder 一致）。</summary>
        public const float DemonPanelBorder = 44f;

        /// <summary>段位徽章内盘 #101B2B（新皮深蓝；旧值 0.03/0.06/0.11 偏黑，与新卡放一起发灰）。</summary>
        public static readonly Color DemonBadgeDisc = Hex("#101B2B");

        /// <summary>进度条轨道 #172E42（新皮深蓝轨道；填充仍是段位色，满级 #FFD93D）。</summary>
        public static readonly Color DemonProgressTrack = Hex("#172E42");

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        /// <summary>
        /// 9-slice「等比收缩」修正（2026-11-30，Snake2 补完）：控件**矮于**贴图上下切片之和时，
        /// UGUI 的 <c>Image.GetAdjustedBorders</c> 只按各自轴把切片压小（横轴不动，横轴装得下就不压）——
        /// 结果四个角块被单轴压扁，圆角变椭圆。这里按 sprite 自带的上下 border 反算一个
        /// <c>pixelsPerUnitMultiplier</c>，让**整块贴图**等比缩小：切片正好填满高度，形状不变形。
        /// height = 控件实际高度（px，取布局后的值）；装得下（倍率 ≤ 1）时什么都不做，保持旧口径。
        /// </summary>
        public static void FitSlicedHeight(Image img, float height)
        {
            if (img == null || img.sprite == null || height <= 0.01f) return;
            Vector4 b = img.sprite.border;              // 左 / 下 / 右 / 上（= .meta 里那份清单值）
            float vertical = b.y + b.w;
            if (vertical <= 0.01f) return;
            float m = vertical / height;
            if (m <= 1.001f) return;
            img.pixelsPerUnitMultiplier = m;
        }

        /// <summary>
        /// 9-slice「等比收缩」的**精确版**（2026-11-30 按钮统一）：倍率算法同 <see cref="FitSlicedHeight"/>，
        /// 但**两个轴共用一个倍率**、且**控件比原生贴图高时也照算**（倍率可以 &lt; 1）。
        /// 为什么另开一个方法而不是改老方法：
        ///   · 老方法按「圆角半径 &lt; 半高」的控件（排行榜行 / chip）设计 —— 控件比上下切片之和矮才需要缩，
        ///     高了就返回，让 UGUI 照原样拉中间带，形状仍是对的；
        ///   · 按钮皮是**胶囊**（圆角 = 半高 = 49/98），控件比原生 100 高时如果直接返回，
        ///     端点会从正半圆退化成「圆角矩形」（左右切片仍 49、中间被拉长），与暂停页的形状不一致；
        ///   · 两轴取**同一个**倍率 m = max(上下切片和 / 高, 左右切片和 / 宽)：
        ///     UGUI 只在「该轴装不下切片」时单轴压缩，m 取大的那个就保证两个轴都装得下、四角块按 1:1 缩放
        ///     （本工程按钮皮四边等值 49 → 四角块恒为正方形），端点恒为正半圆。
        /// 结论：任何高度 / 宽度下画出来的都是**同一枚胶囊**的等比缩放，不会出现椭圆角。
        /// </summary>
        public static void FitSlicedExact(Image img, float height)
        {
            if (img == null || img.sprite == null || height <= 0.01f) return;
            Vector4 b = img.sprite.border;
            float vertical = b.y + b.w;
            if (vertical <= 0.01f) return;
            float m = vertical / height;
            float width = img.rectTransform != null ? img.rectTransform.rect.width : 0f;
            float horizontal = b.x + b.z;
            if (horizontal > 0.01f && width > 0.5f)
            {
                float mh = horizontal / width;
                if (mh > m) m = mh;                    // 两轴取同一倍率：窄按钮也不会被单轴压成椭圆角
            }
            if (m < 0.02f) m = 0.02f;                  // Image 的 setter 自己也会夹到 0.01，这里对齐一下
            img.pixelsPerUnitMultiplier = m;
        }

        /// <summary>设计稿坐标 → UGUI 摆放：锚点 / 轴心都取父节点的左上角，位置 (x, -y)、尺寸 w×h。</summary>
        public static void PlaceScreen(RectTransform rt, float x, float y, float w, float h)
        {
            if (rt == null) return;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, -y);
        }

        /// <summary>同 <see cref="PlaceScreen"/>，直接吃一个 Rect。</summary>
        public static void PlaceScreen(RectTransform rt, Rect r)
        {
            PlaceScreen(rt, r.x, r.y, r.width, r.height);
        }

        /// <summary>以 (cx, cy) 为中心摆放（卡内文字这类「按中心定位」的元素用）。</summary>
        public static void PlaceScreenCenter(RectTransform rt, float cx, float cy, float w, float h)
        {
            PlaceScreen(rt, cx - w * 0.5f, cy - h * 0.5f, w, h);
        }

        /// <summary>
        /// 以 (cx, cy) 为**中心锚点**摆放：锚点取父节点上边中点、轴心取几何中心，尺寸 w×h。
        /// 与 <see cref="PlaceScreen"/>（左上锚点）的区别：父节点宽度变化 / 改盒宽时**中心不动** ——
        /// 结算页的提示行要求水平居中于屏幕中心 960，就靠这一条保证（不是「算好左边 660 再左对齐」）。
        /// </summary>
        public static void PlaceScreenCenterAnchor(RectTransform rt, float cx, float cy, float w, float h)
        {
            if (rt == null) return;
            RectTransform parent = rt.parent as RectTransform;
            float parentW = parent != null && parent.rect.width > 1f ? parent.rect.width : RefW;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(cx - parentW * 0.5f, -cy);
        }

        /// <summary>把 rect 按 1.06 放大（保持中心不变）—— 选中卡的矩形容器用。</summary>
        public static Rect Scaled(Rect r, float scale)
        {
            float w = r.width * scale;
            float h = r.height * scale;
            return new Rect(r.x + (r.width - w) * 0.5f, r.y + (r.height - h) * 0.5f, w, h);
        }

        /// <summary>#RRGGBB → Color（本文件自带，避免和 <see cref="UiKit.Hex"/> 形成静态初始化环）。</summary>
        private static Color Hex(string hex)
        {
            Color c;
            if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out c)) return c;
            return Color.white;
        }

        /// <summary>#RRGGBB + 指定 α → Color（底部底板这类「半透明色块」用；其余仍走 <see cref="Hex(string)"/>）。</summary>
        private static Color Hex(string hex, float alpha)
        {
            Color c = Hex(hex);
            c.a = alpha;
            return c;
        }

        // ------------------------------------------------------------------
        // 程序化贴图：握拳进度环（白色甜甜圈，运行时 tint 成青色）
        //   · 只生成一次（静态缓存），整个选角屏两个玩家共用；
        //   · 环的像素是白色 + alpha，Image 用 Filled / Radial360 / 顺时针 来填充；
        //   · 边缘做 1px 抗锯齿，84px 显示时不毛糙。
        // ------------------------------------------------------------------

        private static Sprite _fistRingSprite;

        /// <summary>握拳进度环贴图（白色圆环，外径 - 线宽 = <see cref="FistRingThickness"/>）。</summary>
        public static Sprite FistRingSprite()
        {
            if (_fistRingSprite != null) return _fistRingSprite;

            const int size = 96;
            const float half = size * 0.5f;
            float outer = half - 1f;
            float inner = outer - FistRingThickness;

            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontSave;

            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = (float)System.Math.Sqrt(dx * dx + dy * dy);
                    float a = Clamp01(outer - d + 0.5f) * Clamp01(d - inner + 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)UnityEngine.Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);

            _fistRingSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _fistRingSprite.name = "ui_fist_ring";
            return _fistRingSprite;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        // ------------------------------------------------------------------
        // 程序化贴图：抬头带竖向微渐变（1×64，两档色线性插值）
        //   · 为什么必须贴图：UGUI 的 Image 只能单色，105 高的带要做「微渐变」只能走一张 1×N 的贴图；
        //   · 全工程只生成一次（静态缓存），1920 宽的带也只花一次 SetPixels32；
        //   · 方向按 Unity 纹理约定：第 0 行 = 贴图底边 = <see cref="BandBottom"/>，最后一行 = 顶边 = <see cref="BandTop"/>。
        // ------------------------------------------------------------------

        private static Sprite _bandGradientSprite;

        /// <summary>抬头带竖向微渐变贴图（顶 #061220 → 底 #0A1A2E）。</summary>
        public static Sprite BandGradientSprite()
        {
            if (_bandGradientSprite != null) return _bandGradientSprite;

            const int h = 64;
            Texture2D tex = new Texture2D(1, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontSave;

            Color32[] px = new Color32[h];
            for (int y = 0; y < h; y++)
            {
                float t = (float)y / (h - 1);           // y = 0 → 底边（BandBottom），y = h-1 → 顶边（BandTop）
                float r = BandBottom.r + (BandTop.r - BandBottom.r) * t;
                float g = BandBottom.g + (BandTop.g - BandBottom.g) * t;
                float b = BandBottom.b + (BandTop.b - BandBottom.b) * t;
                px[y] = new Color32(
                    (byte)Mathf.RoundToInt(Clamp01(r) * 255f),
                    (byte)Mathf.RoundToInt(Clamp01(g) * 255f),
                    (byte)Mathf.RoundToInt(Clamp01(b) * 255f),
                    255);
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);

            _bandGradientSprite = Sprite.Create(tex, new Rect(0f, 0f, 1f, h), new Vector2(0.5f, 0.5f), 100f);
            _bandGradientSprite.name = "ui_band_gradient";
            return _bandGradientSprite;
        }

        // ------------------------------------------------------------------
        // 程序化贴图（2026-11-27 v2 换装）：
        //   · SoftDotSprite —— 排名行「玩家色圆点 Ø18」：白底 + alpha 软边，
        //     形状对齐 v2 的 `dot-p1..8`（Ø18、中心实心、外圈化开），但**不上参考图的固定色**：
        //     本工程的蛇色来自 PlayerColors / Palette.AiColors，与参考图那张 8 色调色板
        //     (#ADF74D #FF5796 #0EB2FD ...)对不上（实测 dot-p4 是橙、本工程 4 号是蓝紫），
        //     所以圆点用 row.Color 染色，颜色才是真「玩家色」。资产 dot-p*.png 仍随包导入，
        //     由 <see cref="UiSprites.Dot"/> 取用（色板与参考图完全一致时可以直接换回去）。
        //   · RingSprite —— 准备界面头像的 2px 青环（Ø120 时环宽 2），按外径/环宽生成一次。
        // 两张都是白色 + alpha，颜色由 Image.color 给，和 FistRingSprite 同一套做法。
        // ------------------------------------------------------------------

        private static Sprite _softDotSprite;

        /// <summary>
        /// 排名行玩家色圆点贴图（白色柔光圆，显示 Ø18）。中心半径 56% 实心，外面 smoothstep 化开到边缘。
        /// </summary>
        public static Sprite SoftDotSprite()
        {
            if (_softDotSprite != null) return _softDotSprite;

            const int size = 32;
            const float half = size * 0.5f;
            const float core = 0.56f;                 // 实心核半径（相对外半径）
            float outer = half - 1f;                  // 留 1px 余量，18px 显示时不会削边

            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontSave;

            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = (float)System.Math.Sqrt(dx * dx + dy * dy) / outer;
                    float a = d <= core ? 1f : Clamp01(1f - (d - core) / (1f - core));
                    a = a * a * (3f - 2f * a);        // smoothstep：边长不毛糙
                    px[y * size + x] = new Color32(255, 255, 255, (byte)UnityEngine.Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);

            _softDotSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _softDotSprite.name = "ui_soft_dot";
            return _softDotSprite;
        }

        /// <summary>圆环贴图缓存（键 = 外径 × 环宽；准备界面 Ø120/2px 环 + 角色段位榜都可能取用）。</summary>
        private static readonly System.Collections.Generic.Dictionary<string, Sprite> _ringCache =
            new System.Collections.Generic.Dictionary<string, Sprite>();

        /// <summary>
        /// 白色圆环贴图（外径 <paramref name="sizePx"/> 像素、环宽 <paramref name="thicknessPx"/> 像素，1:1 显示）。
        /// 边缘 1px 抗锯齿；圆心以内全透明，所以垫在头像图上只露出一圈环。
        /// </summary>
        public static Sprite RingSprite(int sizePx, float thicknessPx)
        {
            int size = sizePx < 8 ? 8 : (sizePx > 256 ? 256 : sizePx);
            float th = thicknessPx < 1f ? 1f : thicknessPx;
            string key = size + "x" + th.ToString("0.##");
            Sprite cached;
            if (_ringCache.TryGetValue(key, out cached) && cached != null) return cached;

            float half = size * 0.5f;
            float outer = half - 0.5f;
            float inner = outer - th;

            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontSave;

            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = (float)System.Math.Sqrt(dx * dx + dy * dy);
                    float a = Clamp01(outer - d + 0.5f) * Clamp01(d - inner + 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)UnityEngine.Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);

            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            sp.name = "ui_ring_" + key;
            _ringCache[key] = sp;
            return sp;
        }

        // ------------------------------------------------------------------
        // 角色头像异步加载（准备页 Ø96 / 角色段位榜 Ø56 共用）
        //   · **不阻塞任何界面**：下载在后台线程，主线程每帧 <see cref="AvatarCache.Pump"/> 收结果 → 解码成 Sprite；
        //   · **2s 超时**：超过 <see cref="AvatarCache.TimeoutSec"/> 还没回来 → 记失败并回退默认头像（打一行 warning）；
        //   · **三级兜底**：AvatarUri →（解码 / 下载失败）→ `UI/avatar-default`；
        //     FacePhotoPath 这一级本轮**不在 UI 侧**：Core/RoleRef 只暴露 AvatarUri（Core/IdentityService.cs:13 注明「本轮只留 Uri」），
        //     数据层补上字段后只需在调用点（ReadyLayer / RoleTierScreen）多试一个候选 uri，本类不用改；
        //   · 支持 http(s) / file:// / 本地路径；content://（Android 相册）需要 ContentResolver，本轮不支持 → 直接回退默认头像；
        //   · 缓存键 = 原始 uri；同一 uri 只下一次。贴图不缩放的代价 = 一张原始尺寸贴图，角色数很少（≤ 账号角色数）。
        // 为什么不走 UnityWebRequest：离线编译闸（tools/offline-compile.ps1）的引用集里没有 UnityEngine.UnityWebRequestModule，
        // 用它会直接把 0/0 的编译门禁打破；System.Net / System.IO 在 netstandard 2.1 与真机 IL2CPP 上都在。
        // ------------------------------------------------------------------

        /// <summary>角色头像异步加载器（无 MonoBehaviour：由使用方每帧 <see cref="Pump"/> 一次）。</summary>
        public static class AvatarCache
        {
            /// <summary>日志前缀（真机 logcat / 编辑器控制台搜 <c>[Avatar]</c>）。</summary>
            public const string LogTag = "[Avatar] ";

            /// <summary>加载超时（秒）：超时即回退默认头像，绝不卡住准备流程。</summary>
            public const float TimeoutSec = 2f;

            /// <summary>圆形头像烘培的目标边长 192（Ø96 的显示尺寸下足够清晰；192² = 37k 像素，主线程开销可控）。</summary>
            public const int TargetSize = 192;

            /// <summary>一个 uri 的加载状态（线程写 <see cref="Bytes"/> / <see cref="Error"/> / <see cref="Done"/>，主线程读）。</summary>
            private sealed class Entry
            {
                public string Uri;
                public byte[] Bytes;
                public string Error;
                /// <summary>后台线程最后写它（volatile：保证 Bytes / Error 先可见）。</summary>
                public volatile bool Done;
                public Sprite Sprite;
                public bool Failed;
                public float StartSec;
                public bool TimedOutLogged;
            }

            private static readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(8);
            private static readonly List<Entry> _loading = new List<Entry>(4);
            private static Sprite _defaultSprite;
            private static bool _defaultMissingLogged;
            private static int _pumpFrame = -1;

            /// <summary>默认头像（`UI/avatar-default`；素材缺失返回 null，界面按灰底「—」兜底）。</summary>
            public static Sprite Default
            {
                get
                {
                    if (_defaultSprite != null) return _defaultSprite;
                    _defaultSprite = UiSprites.Avatar("default");
                    if (_defaultSprite == null && !_defaultMissingLogged)
                    {
                        _defaultMissingLogged = true;
                        Debug.LogWarning(LogTag + "默认头像素材缺失：UI/avatar-default → 头像位置显示灰底「—」");
                    }
                    return _defaultSprite;
                }
            }

            /// <summary>
            /// 取一个 uri 的头像：命中缓存立刻返回；首次调用启动后台下载并返回 null
            /// （调用方此时先用 <see cref="Default"/>，下一帧 <see cref="Pump"/> 收完就能换上新头像）。
            /// uri 为空 / content:// → 直接 null（调用方走默认头像）。
            /// </summary>
            public static Sprite Get(string uri)
            {
                if (string.IsNullOrEmpty(uri)) return null;

                Entry e;
                if (_entries.TryGetValue(uri, out e))
                {
                    return e.Sprite;      // 加载中 / 失败 / 成功：null = 用默认头像
                }

                e = new Entry();
                e.Uri = uri;
                e.StartSec = Time.realtimeSinceStartup;
                _entries[uri] = e;

                string unsupported = UnsupportedReason(uri);
                if (unsupported != null)
                {
                    e.Failed = true;
                    Debug.LogWarning(LogTag + "不支持的头像地址 → 回退默认头像 · " + unsupported);
                    return null;
                }

                _loading.Add(e);
                StartThread(e);
                return null;
            }

            /// <summary>
            /// 每帧一次（准备层 / 角色段位榜的 Tick 调；同帧重复调用直接返回）：
            /// 收后台线程的结果 → 主线程解码成 Sprite；超时的直接判失败。
            /// </summary>
            public static void Pump()
            {
                int frame = Time.frameCount;
                if (_pumpFrame == frame) return;
                _pumpFrame = frame;

                for (int i = _loading.Count - 1; i >= 0; i--)
                {
                    Entry e = _loading[i];
                    if (e.Done)
                    {
                        _loading.RemoveAt(i);
                        Complete(e);
                        continue;
                    }
                    if (e.TimedOutLogged) continue;
                    if (Time.realtimeSinceStartup - e.StartSec < TimeoutSec) continue;
                    e.TimedOutLogged = true;
                    e.Failed = true;
                    _loading.RemoveAt(i);
                    Debug.LogWarning(LogTag + "超时 " + TimeoutSec.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                        + "s 未返回 → 回退默认头像");
                }
            }

            /// <summary>诊断：已缓存条目数（断言 / 日志用）。</summary>
            public static int Count
            {
                get { return _entries.Count; }
            }

            private static string UnsupportedReason(string uri)
            {
                string lower = uri.ToLowerInvariant();
                if (lower.StartsWith("content://")) return "content:// 需要 Android ContentResolver";
                return null;
            }

            private static void StartThread(Entry e)
            {
                try
                {
                    System.Threading.Thread t = new System.Threading.Thread(new System.Threading.ThreadStart(delegate { Download(e); }));
                    t.IsBackground = true;
                    t.Name = "avatar-load";
                    t.Start();
                }
                catch (Exception ex)
                {
                    e.Error = ex.GetType().Name;
                    e.Done = true;
                }
            }

            /// <summary>后台线程：只做 IO，不碰任何 UnityEngine 对象（贴图必须在主线程建）。</summary>
            private static void Download(Entry e)
            {
                try
                {
                    byte[] bytes = ReadAll(e.Uri);
                    e.Bytes = bytes;
                    if (bytes == null || bytes.Length == 0) e.Error = "空数据";
                }
                catch (Exception ex)
                {
                    e.Error = ex.GetType().Name;
                }
                e.Done = true;
            }

            /// <summary>按 scheme 取字节：http(s) / file:// / 本地路径；其余抛（由调用方记失败）。</summary>
            private static byte[] ReadAll(string uri)
            {
                string lower = uri.ToLowerInvariant();
                if (lower.StartsWith("http://") || lower.StartsWith("https://"))
                {
                    System.Net.WebRequest req = System.Net.WebRequest.Create(uri);
                    req.Timeout = (int)(TimeoutSec * 1000f);
                    using (System.Net.WebResponse resp = req.GetResponse())
                    using (System.IO.Stream stream = resp.GetResponseStream())
                    {
                        if (stream == null) return null;
                        System.IO.MemoryStream memory = new System.IO.MemoryStream();
                        byte[] buffer = new byte[8192];
                        int read;
                        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            memory.Write(buffer, 0, read);
                        }
                        return memory.ToArray();
                    }
                }
                if (lower.StartsWith("content://"))
                {
                    throw new NotSupportedException("content:// 需要 Android ContentResolver");
                }
                if (lower.StartsWith("jar:") || lower.StartsWith("res://"))
                {
                    throw new NotSupportedException("不支持的 scheme");
                }

                string path = uri;
                if (lower.StartsWith("file://") || lower.StartsWith("file:/"))
                {
                    try
                    {
                        path = new Uri(uri).LocalPath;
                    }
                    catch (Exception)
                    {
                        path = uri.Substring(lower.IndexOf("file:") + 5).TrimStart('/');
                    }
                }
                if (!System.IO.File.Exists(path)) throw new System.IO.FileNotFoundException("找不到文件", path);
                return System.IO.File.ReadAllBytes(path);
            }

            /// <summary>主线程：字节 → Texture2D → Sprite；失败回退默认头像并打一行 warning。</summary>
            private static void Complete(Entry e)
            {
                if (e.Error != null || e.Bytes == null || e.Bytes.Length == 0)
                {
                    e.Failed = true;
                    e.Bytes = null;
                    Debug.LogWarning(LogTag + "加载失败 → 回退默认头像 · "
                        + (e.Error != null ? e.Error : "空数据"));
                    return;
                }

                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.hideFlags = HideFlags.DontSave;
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                bool ok;
                try
                {
                    ok = tex.LoadImage(e.Bytes);
                }
                catch (Exception ex)
                {
                    ok = false;
                    e.Error = ex.GetType().Name;
                }
                e.Bytes = null;
                if (!ok || tex.width <= 1 || tex.height <= 1)
                {
                    e.Failed = true;
                    Debug.LogWarning(LogTag + "解码失败 → 回退默认头像"
                        + (string.IsNullOrEmpty(e.Error) ? string.Empty : " · " + e.Error));
                    UnityEngine.Object.Destroy(tex);
                    return;
                }

                // 圆形头像在这里烘进贴图（中心正方形裁切 → 缩到 192 → 圆外 alpha 清 0）
                Texture2D round = MakeRound(tex, TargetSize);
                int srcW = tex.width;
                int srcH = tex.height;
                UnityEngine.Object.Destroy(tex);
                if (round == null)
                {
                    e.Failed = true;
                    Debug.LogWarning(LogTag + "圆形裁切失败 → 回退默认头像");
                    return;
                }

                e.Sprite = Sprite.Create(round, new Rect(0f, 0f, round.width, round.height), new Vector2(0.5f, 0.5f), 100f);
                e.Sprite.name = "avatar_uri";
                Debug.Log(LogTag + "已加载 " + srcW + "×" + srcH + " → 圆形 " + round.width + "×" + round.height);
            }

            /// <summary>
            /// 把任意尺寸的贴图烘成 n×n 的**圆形头像**：中心正方形裁切（cover）→ 双线性缩到 n → 圆外 alpha 清零（1px 抗锯齿）。
            /// 为什么在加载时做、而不是用 UGUI 的 <c>Mask</c>：Mask 是按**网格**（矩形）走模板缓冲裁切的，
            /// 不会按 sprite 的 alpha 裁圆 —— 套在圆头像上得到的仍是方头像 + 一圈圆环，四个角会露出来。
            /// 直接把圆烘进贴图，任何 Image（准备页 Ø96 / 段位榜 Ø56）都能显示成圆头像，也省掉 Mask 的额外 draw call。
            /// 返回 null = 贴图不可读（理论上不会：LoadImage 出来的 Texture2D 默认可读）。
            /// </summary>
            private static Texture2D MakeRound(Texture2D src, int size)
            {
                if (src == null) return null;
                int w = src.width;
                int h = src.height;
                if (w <= 1 || h <= 1) return null;

                Color32[] sp;
                try
                {
                    sp = src.GetPixels32();
                }
                catch (Exception)
                {
                    return null;
                }
                if (sp == null || sp.Length < w * h) return null;

                int side = w < h ? w : h;
                int n = size < 32 ? 32 : size;
                if (n > side) n = side;
                float ox = (w - side) * 0.5f;
                float oy = (h - side) * 0.5f;
                float scale = (float)side / (float)n;
                float half = n * 0.5f;
                Color32[] dp = new Color32[n * n];
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        float fx = ox + (x + 0.5f) * scale - 0.5f;
                        float fy = oy + (y + 0.5f) * scale - 0.5f;
                        Color32 c = SampleBilinear(sp, w, h, fx, fy);
                        float dx = x + 0.5f - half;
                        float dy = y + 0.5f - half;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = Mathf.Clamp01(half - d + 0.5f);
                        if (a < 1f) c.a = (byte)Mathf.RoundToInt(c.a * a);
                        dp[y * n + x] = c;
                    }
                }

                Texture2D dst = new Texture2D(n, n, TextureFormat.RGBA32, false);
                dst.hideFlags = HideFlags.DontSave;
                dst.filterMode = FilterMode.Bilinear;
                dst.wrapMode = TextureWrapMode.Clamp;
                dst.SetPixels32(dp);
                dst.Apply(false, false);
                return dst;
            }

            /// <summary>双线性采样一个像素（越界自动夹到边上；源图是 Color32 缓冲，避免逐像素走 native）。</summary>
            private static Color32 SampleBilinear(Color32[] px, int w, int h, float fx, float fy)
            {
                int x0 = Mathf.FloorToInt(fx);
                int y0 = Mathf.FloorToInt(fy);
                float tx = fx - x0;
                float ty = fy - y0;
                int x1 = x0 + 1;
                int y1 = y0 + 1;
                if (x0 < 0) x0 = 0;
                if (y0 < 0) y0 = 0;
                if (x1 < 0) x1 = 0;
                if (y1 < 0) y1 = 0;
                if (x0 >= w) x0 = w - 1;
                if (y0 >= h) y0 = h - 1;
                if (x1 >= w) x1 = w - 1;
                if (y1 >= h) y1 = h - 1;

                Color32 c00 = px[y0 * w + x0];
                Color32 c10 = px[y0 * w + x1];
                Color32 c01 = px[y1 * w + x0];
                Color32 c11 = px[y1 * w + x1];
                int r = Mathf.RoundToInt(Lerp4(c00.r, c10.r, c01.r, c11.r, tx, ty));
                int g = Mathf.RoundToInt(Lerp4(c00.g, c10.g, c01.g, c11.g, tx, ty));
                int b = Mathf.RoundToInt(Lerp4(c00.b, c10.b, c01.b, c11.b, tx, ty));
                int a = Mathf.RoundToInt(Lerp4(c00.a, c10.a, c01.a, c11.a, tx, ty));
                return new Color32((byte)(r < 0 ? 0 : (r > 255 ? 255 : r)),
                    (byte)(g < 0 ? 0 : (g > 255 ? 255 : g)),
                    (byte)(b < 0 ? 0 : (b > 255 ? 255 : b)),
                    (byte)(a < 0 ? 0 : (a > 255 ? 255 : a)));
            }

            /// <summary>双线性权重（左上 / 右上 / 左下 / 右下）。</summary>
            private static float Lerp4(byte v00, byte v10, byte v01, byte v11, float tx, float ty)
            {
                float top = v00 + (v10 - v00) * tx;
                float bottom = v01 + (v11 - v01) * tx;
                return top + (bottom - top) * ty;
            }
        }
    }
}
