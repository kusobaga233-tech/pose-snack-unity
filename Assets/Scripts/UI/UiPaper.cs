using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>
    /// 奶油纸卡配色（参考 UI 的原始用色）与「贴纸卡」的几个小助手。
    /// 为什么单独一份：本工程的**局内 HUD 仍然是深空配色**（<see cref="UiKit.TextMain"/> 冷白、青电光），
    /// 而标题 / 设置 / 暂停三张纸卡页面必须反过来用深棕。两套色不能混在同一组常量里，
    /// 否则改一处会把 HUD 一起带偏 —— 所以纸卡色只在这份文件里，HUD 继续用 UiKit 那套。
    ///
    /// 对比度（WCAG 2.x，实测值见 art-bake/ui-ref/analysis/paper_contrast.txt）：
    ///   · <see cref="Ink"/> #4A3320 on 奶油纸卡 #FDECBC ≈ 10.0:1，on 卡片 #FDF1C7 ≈ 10.4:1；
    ///   · <see cref="InkDim"/> #6B4E2E ≈ 6.5:1；<see cref="InkFaint"/> #7E6038 ≈ 4.9:1（10px 说明行，仍 ≥ 4.5）；
    ///   · 语义色：绿 <see cref="GreenInk"/> #2A5D2A ≈ 6.6:1，暗红 <see cref="DangerInk"/> #8E2230 ≈ 7.4:1 —— 语义不变，只是压深到能在亮底上读。
    /// 语义主操作 / 危险操作的**底色**不在这里改：主操作仍是 UiKit.Lime 绿底 + LimeInk 字，
    /// 危险操作仍是暗红底 + 粉字（纸卡上照样一眼区分）。
    /// </summary>
    public static class UiPaper
    {
        // ------------------------------------------------------------------
        // 表面（奶油纸系，全部来自参考 UI 的原始素材色）
        // ------------------------------------------------------------------

        /// <summary>最亮的奶油底（品牌胶囊内层、键帽）。</summary>
        public static readonly Color Cream = UiKit.Hex("#FFF6E0");

        /// <summary>浅奶油底（徽章条、说明块）。</summary>
        public static readonly Color CreamSoft = UiKit.Hex("#FBEFD0");

        /// <summary>内凹一块的奶油底（诊断框、勾选框）。</summary>
        public static readonly Color CreamInset = UiKit.Hex("#F7E3B4");

        /// <summary>纸卡上的叠色块（比纸卡再淡一点，用来分层）。</summary>
        public static readonly Color Chip = new Color(1f, 0.98f, 0.92f, 0.55f);

        // ------------------------------------------------------------------
        // 文字（深棕一套；对奶油底的实测对比度见类注释）
        // ------------------------------------------------------------------

        /// <summary>主文字（深棕 #4A3320，≈10:1）。</summary>
        public static readonly Color Ink = UiKit.Hex("#4A3320");

        /// <summary>次级文字（#6B4E2E，≈6.5:1）。</summary>
        public static readonly Color InkDim = UiKit.Hex("#6B4E2E");

        /// <summary>10px 说明字（#7E6038，≈4.9:1；仍 ≥ 4.5）。</summary>
        public static readonly Color InkFaint = UiKit.Hex("#7E6038");

        /// <summary>语义绿（值 / 已开启 / 识别中）压深到 #2A5D2A（≈6.6:1）。</summary>
        public static readonly Color GreenInk = UiKit.Hex("#2A5D2A");

        /// <summary>语义暗红（会死 / 静音 / 未识别）压深到 #8E2230（≈7.4:1）。</summary>
        public static readonly Color DangerInk = UiKit.Hex("#8E2230");

        /// <summary>告急橙压深到 #8A4A12（≈5.5:1）。</summary>
        public static readonly Color WarnInk = UiKit.Hex("#8A4A12");

        /// <summary>金 / 强调（段标题、◀▶、名次数字）。</summary>
        public static readonly Color GoldInk = UiKit.Hex("#7A5A0F");

        /// <summary>纸卡上的分隔线（深棕 20%）。</summary>
        public static readonly Color LineInk = new Color(0.29f, 0.20f, 0.125f, 0.20f);

        /// <summary>纸卡描边（深棕 45%，只给「需要一圈边」的胶囊用）。</summary>
        public static readonly Color EdgeInk = new Color(0.29f, 0.20f, 0.125f, 0.45f);

        // ------------------------------------------------------------------
        // 贴纸卡（素材缺失时全部返回 false，调用方保持原来的深色底）
        // ------------------------------------------------------------------

        /// <summary>把一块底换成奶油大纸卡 9-slice。</summary>
        public static bool Panel(Image img)
        {
            return UiKit.Paper(img, UiSprites.PaperPanel);
        }

        /// <summary>把一块底换成奶油小卡 9-slice。</summary>
        public static bool Card(Image img)
        {
            return UiKit.Paper(img, UiSprites.PaperCard);
        }

        /// <summary>把一块底换成奶油胶囊 9-slice。</summary>
        public static bool Pill(Image img)
        {
            return UiKit.Paper(img, UiSprites.PaperPill);
        }

        /// <summary>把一块底换成奶油列表按钮 9-slice（右端带小尾巴）。</summary>
        public static bool Row(Image img)
        {
            return UiKit.Paper(img, UiSprites.PaperButtonTail);
        }

        /// <summary>
        /// 整屏黄纸底：把一张铺满屏幕的 Image 换成 `bg_paper_tile` 平铺。
        /// 贴图导入时 wrap = Repeat、spriteMeshType = FullRect，`Image.Type.Tiled` 才能无缝重复。
        /// </summary>
        public static bool Tile(Image img)
        {
            Sprite sp = UiSprites.BgTile;
            if (img == null || sp == null) return false;
            img.sprite = sp;
            img.color = Color.white;
            img.type = Image.Type.Tiled;
            return true;
        }

        /// <summary>
        /// 把一颗已有按钮改成「奶油胶囊 + 深棕字」（中性按钮用；主操作 / 危险操作的彩色按钮不要走这里）。
        /// 素材缺失时按钮保持原样。
        /// </summary>
        public static Button Neutral(Button btn)
        {
            if (btn == null) return null;
            Image img = btn.targetGraphic as Image;
            if (img != null) Pill(img);
            Text label = btn.GetComponentInChildren<Text>();
            if (label != null) label.color = Ink;
            return btn;
        }

        /// <summary>
        /// 奶油键帽（纸卡页面上的 OK / 菜单 / 方向键提示）。
        /// 不复用 <see cref="UiKit.NewKeycap"/>：那只键帽是深色底 + 冷青描边（HUD / 结算页在用），
        /// 这里自建一层奶油底 + 淡棕描边 + 深棕字，画法完全相同（尺寸 / 圆角 / 高光位置一致）。
        /// </summary>
        public static RectTransform Keycap(string key, Transform parent, float height)
        {
            float w = UiKit.KeycapWidth(key);
            Image box = UiKit.NewImage("Keycap_" + key, parent, UiKit.RoundSprite(6), CreamSoft);
            box.rectTransform.sizeDelta = new Vector2(w, height);
            Image edge = UiKit.NewImage("Edge", box.transform, UiKit.RoundSprite(6), EdgeInk);
            UiKit.Stretch(edge.rectTransform, 0f, 0f, 0f, 0f);
            edge.color = new Color(0.29f, 0.20f, 0.125f, 0.12f);
            Image gloss = UiKit.NewImage("Gloss", box.transform, null, new Color(1f, 1f, 1f, 0.30f));
            gloss.rectTransform.anchorMin = new Vector2(0f, 1f);
            gloss.rectTransform.anchorMax = new Vector2(1f, 1f);
            gloss.rectTransform.pivot = new Vector2(0.5f, 1f);
            gloss.rectTransform.sizeDelta = new Vector2(-8f, 2f);
            gloss.rectTransform.anchoredPosition = new Vector2(0f, -3f);
            Text t = UiKit.NewText("Key", box.transform, key, Mathf.RoundToInt(height * 0.44f), Ink, TextAnchor.MiddleCenter);
            UiKit.Stretch(t.rectTransform, 2f, 0f, 2f, 0f);
            return box.rectTransform;
        }

        /// <summary>奶油底勾选框（深绿勾号）——设置面板的开关都走这里。</summary>
        public static Toggle ToggleBox(string name, Transform parent, bool on)
        {
            Toggle toggle = UiKit.NewToggle(name, parent, on, GreenInk, CreamInset);
            return toggle;
        }

        /// <summary>纸卡上的滑杆：奶油轨道 + 深绿已填充 + 深棕手柄。</summary>
        public static Slider SliderBar(string name, Transform parent, float min, float max, float value)
        {
            return UiKit.NewSlider(name, parent, min, max, value, GreenInk, CreamInset, Ink);
        }
    }
}
