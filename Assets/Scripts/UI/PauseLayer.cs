using System;
using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>
    /// 暂停层（遥控器 Back）：一层压住战场的遮罩 + **三个竖排按钮**（继续游戏 / 回到主页 / 设置）。
    /// 玩法职责：暂停时世界不再 Tick（倒计时、复活、道具时长自然冻结，见 WORLD_NOTES §3.4），
    /// 这一层只负责把「已经暂停了」摆出来；默认焦点在「继续游戏」，
    /// OK = 继续、Back = 继续（遥控器只有一个返回键，按下就是退出暂停）。
    /// 「回到主页」是唯一会结束本局的出口：本层只抛 <see cref="LeaveRequested"/>，
    /// 真正的停世界 / 清骨骼绑定 / 回标题由 BootFlow 做（见 BootFlow.LeaveToTitle）。
    /// 遮罩接收点击，避免暂停时误点到后面的镜像框 / 按钮。
    ///
    /// 暂停精简（本轮）：**删掉原来那张 `panel-main` 卡片** —— 卡片底、「设置与本局数据」标题、
    /// 「OPTIONS / 局内信息」、提示行、长度 / 吞并 / 最长数据格与「道具」行全部不再创建，
    /// 暂停层只剩暗幕 + 三颗按钮。按钮仍 360×64、纵向间距 24，整组中心 = 屏幕中心上移 24px
    /// （y = 1080/2 - 24 = 516）；HUD 底部现在没有常驻元素（按键提示条已删除），这是纯视觉配平。
    /// 暗幕 / 置顶 / 暂停时隐藏榜单 / 返回键行为都不变（后三者分别在本类 BringToFront 与 UiRoot）。
    /// </summary>
    public sealed class PauseLayer
    {
        /// <summary>遮罩色：压住战场但仍看得见蛇与镜头框（用户口径 0.72）。</summary>
        private static readonly Color ScrimColor = new Color(0.008f, 0.02f, 0.035f, 0.72f);

        /// <summary>
        /// 竖排第 2 颗按钮的文案（用户口径「回到主页」）。
        /// 为什么不复用 <c>UiTexts.PauseLeave</c>：文案表里**没有**「回到主页」这个键 ——
        /// <c>UiTexts.PauseLeave</c> 的值是「返回主界面」（标题页 / 结算页共用，含义是"结束本局回标题页"）；
        /// 暂停页这颗按用户口径叫「回到主页」（行为同样是结束本局 → 回主页）。两者语义不同，不合并；
        /// 文案表将来补了正式键再换回来。
        /// </summary>
        private const string LeaveHomeLabel = "回到主页";

        // 1920×1080 左上坐标，按结构框（不含焦点光晕）。
        private static readonly Rect ResumeBox = new Rect(597f, 321f, 725f, 142f);
        private static readonly Rect HomeBox = new Rect(604f, 482f, 710f, 117f);
        private static readonly Rect SettingsBox = new Rect(604f, 619f, 710f, 116f);

        private RectTransform _root;
        private Button _resume;
        private Button _settings;
        private Button _leave;

        /// <summary>点「继续游戏」（或按 OK / Back）。</summary>
        public event Action ResumeRequested;

        /// <summary>点「设置」。</summary>
        public event Action SettingsRequested;

        /// <summary>点「回到主页」（结束本局回标题页；清理动作在 BootFlow）。</summary>
        public event Action LeaveRequested;

        /// <summary>根节点（铺满屏幕）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>建遮罩与竖排按钮（nav = 遥控器导航层，暂停层默认焦点在「继续游戏」）。</summary>
        public void Build(RectTransform parent, UiNav nav)
        {
            _root = UiKit.NewRect("Pause", parent);
            UiKit.Stretch(_root);

            Image scrim = UiKit.NewImage("Scrim", _root, null, ScrimColor);
            UiKit.Stretch(scrim.rectTransform);
            scrim.raycastTarget = true;

            RectTransform actions = UiKit.NewRect("Actions", _root);
            UiKit.Place(actions, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(ResumeBox.center.x - UiArt.RefW * 0.5f, -ResumeBox.y),
                new Vector2(ResumeBox.width, SettingsBox.yMax - ResumeBox.y));

            _resume = BuildPauseButton(actions, "Resume", UiTexts.PauseResume, ResumeBox, UiArt.ButtonInk, 62);
            _resume.onClick.AddListener(delegate { if (ResumeRequested != null) ResumeRequested(); });

            // 回到主页：它会结束本局，所以排在主操作之后、用次按钮（btn-secondary）而不是主按钮
            _leave = BuildPauseButton(actions, "PauseLeave", LeaveHomeLabel, HomeBox, UiKit.TextPrimary, 49);
            _leave.onClick.AddListener(delegate { if (LeaveRequested != null) LeaveRequested(); });

            _settings = BuildPauseButton(actions, "PauseSettings", UiTexts.PauseSettings, SettingsBox, UiKit.TextPrimary, 49);
            _settings.onClick.AddListener(delegate { if (SettingsRequested != null) SettingsRequested(); });

            if (nav != null)
            {
                nav.BindButton(UiScreenId.Pause, UiNavSpec.PauseResume, _resume);
                nav.BindButton(UiScreenId.Pause, UiNavSpec.PauseSettings, _settings);
                nav.BindButton(UiScreenId.Pause, UiNavSpec.PauseLeave, _leave);
                FiveScreenArt.PillFocusLayer(_resume);
                FiveScreenArt.PillFocusLayer(_leave);
                FiveScreenArt.PillFocusLayer(_settings);
                nav.Commit(UiScreenId.Pause);
            }
        }

        /// <summary>
        /// 一颗竖排按钮（360×64）：底 = Snake2 暂停页原生按钮（`button-pause-native`，616×100 / border 49）。
        /// 控件比原生小，所以交给 <see cref="UiArt.FitSlicedHeight"/> 把切片按高度等比缩到 32/32 ——
        /// 端点仍是正半圆，不会被 UGUI「只压上下」拉成椭圆。文案单行居中；y = 相对 Actions 顶边的偏移。
        /// </summary>
        private static Button BuildPauseButton(RectTransform stack, string name, string label, Rect box,
            Color fg, int fontSize)
        {
            Button b = UiKit.NewButton(name, stack, label, fontSize, new Color(0.055f, 0.086f, 0.129f, 1f), fg);
            UiKit.Place((RectTransform)b.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(box.center.x - ResumeBox.center.x, ResumeBox.y - box.y), box.size);

            Image img = b.targetGraphic as Image;
            if (img != null)
            {
                img.color = Color.white;
                UiKit.NineSlice(img, UiSprites.BtnPauseNative, new Vector4(49f, 49f, 49f, 49f));
                UiArt.FitSlicedExact(img, box.height);
                FiveScreenArt.PillBody(b);
            }
            Text t = b.GetComponentInChildren<Text>();
            if (t != null)
            {
                t.color = fg;
                UiKit.Bold(t);
                UiKit.Stretch(t.rectTransform, 92f, 14f, 92f, 14f);
            }
            return b;
        }

        /// <summary>
        /// 暂停层置顶：挪到画布根最后一条兄弟 = 最后绘制，压住 HUD 的所有元素
        /// （两块实时榜 / 名次块 / 设置胶囊 / 按键条 / 性能面板）。双人 1P 榜本来就压在暂停卡上，
        /// 光靠隐藏榜单还不够 —— 设置胶囊 / 按键条 / 状态条也要一起被遮罩压住，否则层级还是反的。
        /// </summary>
        public void BringToFront()
        {
            if (_root != null) _root.SetAsLastSibling();
        }

        /// <summary>显隐暂停层（显示时顺手置顶；恢复游戏后由 UiRoot 把性能面板还原到最上）。</summary>
        public void Show(bool visible)
        {
            UiKit.SetActive(_root, visible);
            if (visible) BringToFront();
        }

        /// <summary>
        /// 暂停层已没有要刷新的数据（卡片 / 数据条删掉了）；保留空实现是因为 UiRoot.Tick 每帧
        /// 在暂停时仍会调它 —— 删掉会动到 UiRoot，本轮只改暂停层。
        /// </summary>
        public void Tick(HudModel model)
        {
        }
    }
}
