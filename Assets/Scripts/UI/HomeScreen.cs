using System;
using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>
    /// 主页（UI-v2 第 1 屏，geometry: `home`）：背景 + LOGO + 「按任意键开始游戏」，**没有任何选项**。
    /// 玩法职责（用户口径）：
    ///   · **背景不铺图**：主页背后是真跑的观战世界（8 条全 AI 互相吞食，由 BootFlow 启停、ArenaPresenter 固定镜头渲染），
    ///     UI 画布是 ScreenSpaceOverlay（sortingOrder 100），LOGO / 提示 / 热区天然盖在实时画面上；
    ///   · LOGO 用 `logo-final-alpha`，**等比缩放居中放进原来的 900×360 区域（x510,y180），不撑满** ——
    ///     实际落位 404×360 @ (758,180)（素材 alpha 裁剪后 1045×931 的 contain 结果），坐标常量在 <see cref="UiArt"/>；
    ///   · 提示「按任意键开始游戏」36px、文本盒 x=660 y=736 w=600、1.2s 一次闪烁（alpha 呼吸，不闪到全黑）；
    ///   · **任意键 / OK / 点屏** → 抛 <see cref="AnyKey"/>，由 <see cref="UiRoot"/> 切到菜单页。
    ///     本类不读键（除了这个"任意键"的口径由 UiRoot 判），只提供控件与显隐。
    /// 遥控器：屏幕 <see cref="UiScreenId.Home"/> 只有一个节点 `home.anykey`（全屏热区，焦点可视化被刻意关掉，
    /// 否则整屏会套一圈描边）；四向都是显式边界，BFS 从默认焦点必然可达它自己。
    /// </summary>
    public sealed class HomeScreen
    {
        /// <summary>提示文案（与 geometry home.hint 的文本一致）。</summary>
        public const string HintText = "按任意键开始游戏";

        private RectTransform _root;
        private Text _hint;
        private Button _anyKey;
        private float _blinkSec;
        private bool _built;

        /// <summary>任意键 / OK / 点击屏幕。</summary>
        public event Action AnyKey;

        /// <summary>根节点（铺满屏幕）。</summary>
        public RectTransform Root
        {
            get { return _root; }
        }

        /// <summary>是否显示中。</summary>
        public bool Visible
        {
            get { return _root != null && _root.gameObject.activeSelf; }
        }

        /// <summary>建整页（nav 非空时把全屏热区注册成 `home.anykey`）。</summary>
        public void Build(RectTransform parent, UiNav nav)
        {
            _root = UiKit.NewRect("Home", parent);
            UiKit.Stretch(_root);

            // ① 背景：**不建任何 Image** —— 主页背景是实时渲染的观战世界（见类注释）。
            //    这里刻意保留根节点透明：任何铺满的不透明 / 半透明图都会把身后的观战画面盖掉；
            //    可读性由 LOGO 与提示文字自带的投影保证（UiKit.AddShadow）。

            // ② LOGO：等比居中放进 900×360（不撑满），素材缺失时退回文本标题
            BuildLogo();

            // ③ 提示：1.2s 闪烁
            _hint = UiKit.NewText("Hint", _root, HintText, UiArt.HintFontSize, UiArt.TextPrimary, TextAnchor.MiddleCenter);
            UiKit.Bold(_hint);
            UiArt.PlaceScreen(_hint.rectTransform, UiArt.HintBox);
            UiKit.AddShadow(_hint, new Color(0f, 0f, 0f, 0.72f), 2.2f);

            // ④ 全屏热区（最后建 = 最上层，透明不影响画面）：任意键 / 点击都走这里
            Image hit = UiKit.NewImage("AnyKey", _root, null, new Color(1f, 1f, 1f, 0f));
            UiKit.Stretch(hit.rectTransform);
            hit.raycastTarget = true;
            _anyKey = hit.gameObject.AddComponent<Button>();
            _anyKey.targetGraphic = hit;
            _anyKey.transition = Selectable.Transition.None;
            _anyKey.navigation = UiKit.Focusable();
            _anyKey.onClick.AddListener(Raise);

            if (nav != null)
            {
                nav.BindButton(UiScreenId.Home, UiNavSpec.HomeAnyKey, _anyKey);
                // 整屏热区不能有焦点可视化：Outline 会在屏幕四边画一圈亮绿描边（4 倍放大时尤其明显）
                nav.SuppressFocusVisual(UiScreenId.Home, UiNavSpec.HomeAnyKey);
            }

            _built = true;
            Hide();
        }

        /// <summary>LOGO：alpha 裁剪版 sprite，等比 contain 进 900×360。缺图退回文本标题（界面永不空着）。</summary>
        private void BuildLogo()
        {
            Sprite logo = UiSprites.Logo;
            if (logo == null)
            {
                WarnMissing("logo-final-alpha");
                Text fallback = UiKit.NewText("LogoFallback", _root, UiTexts.Title, 64, UiArt.TextPrimary, TextAnchor.MiddleCenter);
                UiKit.Bold(fallback);
                UiArt.PlaceScreen(fallback.rectTransform, UiArt.LogoBox);
                UiKit.AddShadow(fallback, new Color(0f, 0f, 0f, 0.8f), 3f);
                return;
            }

            Image img = UiKit.NewImage("Logo", _root, logo, Color.white);
            img.preserveAspect = true;               // 双保险：即使有人改了 RectTransform 比例也不变形
            UiArt.PlaceScreen(img.rectTransform, UiArt.LogoDrawRect);
            // 诊断：实际尺寸 / 原始尺寸 / 是否等比（截图对位时先看这一行）
            Debug.Log("[UI] 主页 LOGO：" + logo.rect.width + "×" + logo.rect.height
                + " → " + UiArt.LogoDrawRect.width + "×" + UiArt.LogoDrawRect.height
                + " @(" + UiArt.LogoDrawRect.x + "," + UiArt.LogoDrawRect.y + ")"
                + "（900×360 盒子内等比居中，未撑满）");
        }

        /// <summary>每帧：只做提示闪烁（页面本身没有动画）。</summary>
        public void Tick(float realDt)
        {
            if (!Visible || _hint == null) return;
            _blinkSec += realDt;

            // 1.2s 一个周期：t=0 时最亮，半周期最暗；用余弦保证首帧就是满亮度（截图不会抓到"半灭"）
            float phase = Mathf.Repeat(_blinkSec, UiArt.HintBlinkPeriodSec) / UiArt.HintBlinkPeriodSec;
            float k = 0.5f + 0.5f * Mathf.Cos(phase * 2f * Mathf.PI);
            Color c = UiArt.TextPrimary;
            c.a = Mathf.Lerp(UiArt.HintBlinkMinAlpha, 1f, k);
            _hint.color = c;
        }

        /// <summary>显示（重置闪烁相位，一回到主页提示就是亮的）。</summary>
        public void Show()
        {
            if (!_built) return;
            _blinkSec = 0f;
            if (_hint != null) _hint.color = UiArt.TextPrimary;
            UiKit.SetActive(_root, true);
            if (_hint != null) UiKit.SetActive(_hint.gameObject, true);
        }

        /// <summary>隐藏。</summary>
        public void Hide()
        {
            if (!_built) return;
            UiKit.SetActive(_root, false);
        }

        private void Raise()
        {
            if (AnyKey != null) AnyKey();
        }

        private static void WarnMissing(string what)
        {
            Debug.LogWarning("[UI] 主页素材缺失：" + what + "（Resources/UI 未导入或被裁）");
        }
    }
}
