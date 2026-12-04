using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Audio;

namespace PoseSnake.UI
{
    /// <summary>
    /// 运行时 UI 工具箱：中文字体、程序化圆角/圆形贴图、主题色，以及标题 / HUD / 设置 / 结算共用的控件工厂。
    /// 玩法职责：整套界面不依赖场景、预制体与美术资源，全部由代码搭出来，并且保持「深蓝黑竞技场 + 冷青电光」的同一套可读性口径。
    /// </summary>
    public static class UiKit
    {
        // ------------------------------------------------------------------
        // 主题色（与 Web 版 style.css 的 --tv-* / 视觉笔记 1.2 同值，不另造一套）
        // ------------------------------------------------------------------

        /// <summary>电光青：界面层常规色（边框、常规数字、装饰线）。</summary>
        public static readonly Color Cyan = Hex("#56E8FF");

        /// <summary>能量绿：玩家主色 / 名次 / 可执行按钮 / 冠军。</summary>
        public static readonly Color Lime = Hex("#B6FF57");

        /// <summary>金：名次数字、金果、冠军标签与「突破屏幕」闪光。</summary>
        public static readonly Color Gold = Hex("#FFD93D");

        /// <summary>粉红：死亡、名次下降、危险提示（不是纯白，暗场里不刺眼）。</summary>
        public static readonly Color Danger = Hex("#FF6B8A");

        /// <summary>橙：最后 10 秒告急与名次下降的次级色。</summary>
        public static readonly Color Warn = Hex("#FF9A72");

        /// <summary>结算舞台底色 / 面板底色基色。</summary>
        public static readonly Color Ink = Hex("#040912");

        /// <summary>深蓝面板色。</summary>
        public static readonly Color Night = Hex("#071426");

        /// <summary>主文本色（冷白）。</summary>
        public static readonly Color TextMain = Hex("#D7F7FF");

        /// <summary>次级文本色。</summary>
        public static readonly Color TextDim = new Color(0.62f, 0.75f, 0.84f, 1f);

        /// <summary>弱化文本色（说明、细字）。</summary>
        public static readonly Color TextFaint = new Color(0.62f, 0.75f, 0.84f, 0.52f);

        /// <summary>面板底：深蓝黑半透明，保证压住任何画面仍然读得清。</summary>
        public static readonly Color PanelBg = new Color(0.024f, 0.063f, 0.114f, 0.94f);

        /// <summary>更深的实底（结算成绩牌、抽屉）。</summary>
        public static readonly Color PanelDeep = new Color(0.016f, 0.035f, 0.055f, 0.97f);

        /// <summary>分隔线 / 描边（冷青低透明）。</summary>
        public static readonly Color Line = new Color(0.337f, 0.910f, 1f, 0.22f);

        /// <summary>界面带底（比面板更透一点，压住战场但仍能看见蛇）。</summary>
        public static readonly Color BandBg = new Color(0.024f, 0.063f, 0.114f, 0.88f);

        /// <summary>暂停遮罩（盖住战场，HUD 仍在其上）。</summary>
        public static readonly Color ScrimBg = new Color(0.008f, 0.02f, 0.035f, 0.82f);

        /// <summary>按钮上的深色字（亮绿底上的文字）。</summary>
        public static readonly Color LimeInk = new Color(0.03f, 0.11f, 0.05f, 1f);

        /// <summary>摄像头未就绪时的灰色占位底。</summary>
        public static readonly Color PlaceholderBg = new Color(0.10f, 0.12f, 0.15f, 1f);

        /// <summary>滑杆 / 进度槽的底。</summary>
        public static readonly Color TrackBg = new Color(0.09f, 0.18f, 0.26f, 1f);

        /// <summary>标题画面的主标题文案（与 Web 版 index.html 一致）。</summary>
        public const string TitleText = "体感贪吃蛇";

        /// <summary>标题画面的副标题文案（单人模式）。</summary>
        public const string TitleSubSingle = "举起手就能玩 · 8 条蛇同场比长度";

        /// <summary>标题画面的副标题文案（双人模式）。</summary>
        public const string TitleSubSplit = "两人左右分屏 · 各控一条蛇 · 8 条蛇同场";

        // ------------------------------------------------------------------
        // 字体
        // ------------------------------------------------------------------

        /// <summary>
        /// 中文动态字体（实现见 <see cref="UiFont"/>）：先按系统字体名单挑中文系统字体，
        /// 一个都拿不到才退回内置字体（内置字体不含 CJK，会显示方块）。
        /// 入口走 <see cref="UiTextHealth.CurrentFont"/>：UiFont 那份 Font 对象万一被释放（fake null），
        /// 它自己会另建一份补上，保证 Text 永远挂得到字体 —— 见 UiTextHealth 里的长会话文字失效说明。
        /// </summary>
        public static Font MainFont
        {
            get { return UiTextHealth.CurrentFont; }
        }

        // ------------------------------------------------------------------
        // 控件工厂
        // ------------------------------------------------------------------

        /// <summary>新建一个只带 RectTransform 的空节点。</summary>
        public static RectTransform NewRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.localScale = Vector3.one;
            rt.anchoredPosition3D = Vector3.zero;
            return rt;
        }

        /// <summary>新建一张图片（默认不接收点击，避免挡住按钮）。</summary>
        public static Image NewImage(string name, Transform parent, Sprite sprite, Color color)
        {
            RectTransform rt = NewRect(name, parent);
            Image img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            if (sprite != null && sprite.border != Vector4.zero) img.type = Image.Type.Sliced;
            return img;
        }

        /// <summary>新建一段文本（单行溢出裁剪由调用方按需改写）。</summary>
        public static Text NewText(string name, Transform parent, string content, int size, Color color, TextAnchor anchor)
        {
            RectTransform rt = NewRect(name, parent);
            Text t = rt.gameObject.AddComponent<Text>();
            t.font = MainFont;
            t.fontSize = size;
            t.text = content;
            t.color = color;
            t.alignment = anchor;
            t.raycastTarget = false;
            t.supportRichText = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.lineSpacing = 1f;
            return t;
        }

        /// <summary>把文本设成粗体（UGUI 用字体合成粗体；标题 / 大数字用，弥补没有 900 字重的差距）。</summary>
        public static Text Bold(Text t)
        {
            if (t != null) t.fontStyle = FontStyle.Bold;
            return t;
        }

        /// <summary>新建一段会自动换行的文本（说明文字 / fineprint / 规则列表）。</summary>
        public static Text NewWrappedText(string name, Transform parent, string content, int size, Color color, TextAnchor anchor)
        {
            Text t = NewText(name, parent, content, size, color, anchor);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            return t;
        }

        /// <summary>新建一块圆角面板（默认不可点，需要点击时调用方自己打开 raycastTarget）。</summary>
        public static Image NewPanel(string name, Transform parent, Color color, int radius = 3)
        {
            Image img = NewImage(name, parent, RoundSprite(radius), color);
            img.type = Image.Type.Sliced;
            return img;
        }

        // ------------------------------------------------------------------
        // 深色纸卡（参考 UI 的「圆角厚纸卡 + 光泽」形态，用色仍是本工程那套深蓝黑）
        // 素材入口只有 <see cref="UiSprites"/> 一处；这里只负责「贴上去」并保证 Sliced。
        // 为什么单独几个方法而不是改 NewPanel / NewButton 的默认行为：
        //   本工程的底色不止一种语义 —— 深蓝黑是「面」，绿 / 金 / 暗红是「状态与主操作」。
        //   纸卡只替换前者（面），状态色保持原样，否则「开 / 关」「可执行 / 危险」这些
        //   一眼就能读的信息会被一起抹平。所以纸卡是**显式**贴的，不做全局替换。
        // ------------------------------------------------------------------

        /// <summary>
        /// 把一张已有的底色 Image 换成纸卡 9-slice（tint = 白，即贴图原色）。
        /// sprite 缺失（Resources 被裁）时原样不动并返回 false —— 调用方继续用原来的程序化圆角底。
        /// </summary>
        public static bool Paper(Image img, Sprite sprite)
        {
            return Paper(img, sprite, Color.white);
        }

        /// <summary>同 <see cref="Paper(Image,Sprite)"/>，可指定 tint（乘在贴图上，白 = 原色）。</summary>
        public static bool Paper(Image img, Sprite sprite, Color tint)
        {
            if (img == null || sprite == null) return false;
            img.sprite = sprite;
            img.color = tint;
            if (sprite.border != Vector4.zero) img.type = Image.Type.Sliced;
            return true;
        }

        /// <summary>新建一张纸卡底（默认不接收点击；需要点击时调用方自己开 raycastTarget）。</summary>
        public static Image NewPaper(string name, Transform parent, Sprite sprite, Color tint)
        {
            Image img = NewImage(name, parent, sprite, tint);
            if (sprite != null && sprite.border != Vector4.zero) img.type = Image.Type.Sliced;
            return img;
        }

        /// <summary>
        /// 新建一颗纸卡按钮：点击音 / 导航默认值 / 高亮过渡全部沿用 <see cref="NewButton"/>，
        /// 只是底从程序化圆角换成品纸卡。sprite 缺失时自动退回 <see cref="NewButton"/> 原来的深色圆角底。
        /// </summary>
        public static Button NewPaperButton(string name, Transform parent, string label, int fontSize, Sprite skin, Color fg)
        {
            Button btn = NewButton(name, parent, label, fontSize, Color.white, fg);
            Image img = btn.targetGraphic as Image;
            if (img != null && skin != null) Paper(img, skin);
            return btn;
        }

        // ------------------------------------------------------------------
        // UI-v2 深蓝套：文字四色 + 九宫格统一入口
        // ------------------------------------------------------------------

        /// <summary>主文字色 #EAF2FF（口径在 <see cref="UiArt"/>，这里只是给页面代码一个短名字）。</summary>
        public static Color TextPrimary
        {
            get { return UiArt.TextPrimary; }
        }

        /// <summary>次文字色 #9FB0C8。</summary>
        public static Color TextSecondary
        {
            get { return UiArt.TextSecondary; }
        }

        /// <summary>强调色 #7DE07D。</summary>
        public static Color TextAccent
        {
            get { return UiArt.TextAccent; }
        }

        /// <summary>危险色 #FF6B66。</summary>
        public static Color TextDanger
        {
            get { return UiArt.TextDanger; }
        }

        /// <summary>
        /// **九宫格贴图的统一入口**（UI-v2 的面板 / 按钮 / 牌 / 格底全部走这里）：
        ///   · 贴 sprite + `Image.Type.Sliced`；
        ///   · 拉伸尺寸由调用方给 RectTransform，这里不管尺寸 —— 九宫格的定义就是「任意尺寸都不变形」；
        ///   · `border` 是**期望的**切片值（来自 manifest），真正的切片值在 sprite 的 `.meta` 里。
        ///     两者不一致（例如 `.meta` 被覆盖成 0）时打一条一次性告警，然后照样贴 —— 界面不会空，
        ///     但日志会明确指出是哪张图，不用再靠肉眼看「圆角被拉长了」。
        ///   · sprite 为 null（Resources 缺图）返回 false，调用方自己退回程序化圆角底。
        /// </summary>
        public static bool NineSlice(Image img, Sprite sprite, Vector4 border)
        {
            if (img == null || sprite == null) return false;
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            if (sprite.border == Vector4.zero && border != Vector4.zero)
            {
                WarnOnce("九宫格 border 缺失：" + sprite.name + "（期望 " + border + "，实际 0 —— .meta 的 spriteBorder 没生效）");
            }
            return true;
        }

        /// <summary>新建一张九宫格底（默认不接收点击）。</summary>
        public static Image NewNine(string name, Transform parent, Sprite sprite, Color tint)
        {
            Image img = NewImage(name, parent, sprite, tint);
            NineSlice(img, sprite, Vector4.zero);
            return img;
        }

        private static HashSet<string> _warned;

        /// <summary>同一条告警只打一次（每帧重复刷日志会把 logcat 冲掉）。</summary>
        private static void WarnOnce(string message)
        {
            if (_warned == null) _warned = new HashSet<string>();
            if (!_warned.Add(message)) return;
            Debug.LogWarning("[UI] " + message);
        }

        /// <summary>新建一条细线（方向 / 长度由调用方用 Place 设定，锚点默认左上）。</summary>
        public static Image NewLine(string name, Transform parent, Color color)
        {
            return NewImage(name, parent, WhiteSprite(), color);
        }

        /// <summary>按需显隐一个组件（内部先判状态，避免每帧 SetActive 触发重建）。</summary>
        public static void SetActive(Component component, bool on)
        {
            if (component == null) return;
            SetActive(component.gameObject, on);
        }

        /// <summary>按需显隐一个对象。</summary>
        public static void SetActive(GameObject go, bool on)
        {
            if (go == null) return;
            if (go.activeSelf == on) return;
            go.SetActive(on);
        }

        /// <summary>
        /// 新建一个圆角按钮。返回 Button，文案在 GetComponentInChildren&lt;Text&gt;() 上改。
        /// 导航默认 **可聚焦但未连线**（Navigation.Mode.Explicit，四向都为 null）：
        /// 真正的四向去向由 <see cref="UiNav.Commit"/> 按 <see cref="UiNavSpec"/> 写进来，
        /// 既不会退回 UGUI 自动导航，也不会出现「按钮能聚焦但乱跳」。装饰性控件请显式调 <see cref="NavOff"/>。
        /// **点击音也在这里统一接**：鼠标点击与遥控器 OK 都最终走 <c>Button.onClick</c>，所以全工程只此一处
        /// <c>Sfx.Play(UiClick)</c>；调用方**不要**再在自己的 onClick 里补一声（会双响）。
        /// **按钮皮也在这里统一贴**（2026-11-30 用户口径「按钮和形状都需要与暂停界面按钮统一」）：
        /// 所有按钮 = 暂停页那张胶囊（见 <see cref="SkinButton"/>），尺寸自适应见 <see cref="UiButtonFit"/>；
        /// <paramref name="bg"/> 从此只在「贴图缺失」时当兜底底色，<paramref name="fg"/> 里的深色墨色会自动提亮
        /// （<see cref="ReadableOnSkin"/>），否则深绿字压在深蓝胶囊上读不出来。
        /// </summary>
        public static Button NewButton(string name, Transform parent, string label, int fontSize, Color bg, Color fg)
        {
            Image img = NewImage(name, parent, RoundSprite(10), bg);
            img.raycastTarget = true;
            SkinButton(img);                       // 统一皮；贴图缺失时保持上面那层程序化圆角底
            Button btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.ColorTint;
            ColorBlock cb = new ColorBlock();
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            cb.pressedColor = new Color(0.72f, 0.72f, 0.72f, 1f);   // = 按下态贴图的 ×0.72（btn-sq_pressed 同口径）
            cb.selectedColor = new Color(1.14f, 1.14f, 1.06f, 1f);
            cb.disabledColor = new Color(0.5f, 0.5f, 0.55f, 0.55f);
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            btn.colors = cb;
            btn.navigation = Focusable();
            Text t = NewText("Label", img.transform, label, fontSize, ReadableOnSkin(fg), TextAnchor.MiddleCenter);
            Stretch(t.rectTransform, 8f, 2f, 8f, 2f);
            // 统一 UI 点击音：这里是全工程唯一的 UiClick 接线点（静音时 Sfx.Play 自己直接 return）
            btn.onClick.AddListener(delegate { Sfx.Play(SfxId.UiClick); });
            return btn;
        }

        // ------------------------------------------------------------------
        // 统一按钮皮（2026-11-30）
        //   用户口径：「按钮和形状都需要与暂停界面按钮统一」「按钮选中外发光要与按钮形状贴合」「过一遍有按钮的界面」。
        //   做法：全工程（9 个界面 + 启动面板 + 主页「直接开玩」+ 设置面板全部按钮）都取**同一张**
        //   `button-pause-native`（616×100 / border 49 = 半高 → 正胶囊），尺寸差异全部交给
        //   <see cref="UiArt.FitSlicedExact"/> 的等比倍率 —— 见 <see cref="UiButtonFit"/>。
        // ------------------------------------------------------------------

        /// <summary>统一按钮皮 = 暂停页原生胶囊（`button-pause-native`）。</summary>
        public static Sprite ButtonSkin
        {
            get { return UiSprites.BtnPauseNative; }
        }

        /// <summary>焦点光层节点名（与 UiNav 的 GlowNodeName 同一字符串；光层由 <see cref="AddFocusGlow"/> 建）。</summary>
        public const string FocusGlowNodeName = "FocusGlow";

        /// <summary>
        /// 把一张**已有的按钮底图**换成统一按钮皮，并挂上尺寸自适应（<see cref="UiButtonFit"/>）。
        /// 返回 false = 贴图缺失（调用方保留原来的程序化圆角底，界面不会空）。
        /// 用途：手搓 Button 的界面（模式页开发按钮、设置 / 结算 / 段位页的换皮helper）不必再各自
        /// <c>NineSlice(img, BtnXxx, border)</c> + <c>FitSlicedHeight</c> 两行，一次调这个就统一了。
        /// </summary>
        public static bool SkinButton(Image img)
        {
            if (img == null) return false;
            Sprite skin = ButtonSkin;
            if (skin == null) return false;
            img.sprite = skin;
            img.type = Image.Type.Sliced;
            img.color = Color.white;
            FitButton(img);
            return true;
        }

        /// <summary>
        /// 只挂「按高度等比收缩」的自适应（贴图沿用调用方给的）。给「禁用态自己改 color」这类按钮用：
        /// 形状不动，只是变暗，所以仍然需要同一套九宫格倍率。
        /// </summary>
        public static void FitButton(Image img)
        {
            if (img == null) return;
            if (img.GetComponent<UiButtonFit>() != null) return;
            img.gameObject.AddComponent<UiButtonFit>();
        }

        /// <summary>
        /// 统一皮之后的文字可读性：按钮底一律是深蓝胶囊，原来给「亮绿底」配的深色字
        /// （<see cref="LimeInk"/>、<c>#16351A</c> 这类）会直接看不见。按亮度把深色字提成纯白
        /// <see cref="UiArt.ButtonInk"/>，亮色字（绿 / 青 / 浅蓝）原样保留 —— 语义色仍由文字表达，
        /// 所有调用方零改动。
        /// </summary>
        public static Color ReadableOnSkin(Color fg)
        {
            float luma = 0.299f * fg.r + 0.587f * fg.g + 0.114f * fg.b;
            return luma < 0.55f ? UiArt.ButtonInk : fg;
        }

        /// <summary>
        /// 给一颗按钮（或任意 Selectable）加**贴合形状**的焦点外发光层：挂在控件本体下、铺满本体并四周各外扩
        /// <see cref="UiArt.ButtonGlowPad"/>，贴图由 <see cref="UiButtonFit"/> 按本体**实际显示尺寸**生成
        /// （<see cref="UiSprites.FocusGlow"/>）—— 光的外轮廓 = 本体轮廓向外均匀外扩，任意尺寸都贴合。
        /// 返回 null = 底图缺失 / 生成失败（调用方退回 Outline 描边）。初始 alpha = 0，淡入淡出由 UiNav 做。
        /// </summary>
        public static Image AddFocusGlow(Selectable owner)
        {
            if (owner == null) return null;
            Image body = owner.targetGraphic as Image;
            if (body == null) body = owner.GetComponent<Image>();
            if (body == null || body.sprite == null) return null;

            RectTransform rt = NewRect(FocusGlowNodeName, owner.transform);
            float pad = UiArt.ButtonGlowPad;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(-pad, -pad);
            rt.offsetMax = new Vector2(pad, pad);
            rt.localScale = Vector3.one;

            Image img = rt.gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            img.type = Image.Type.Simple;          // 1:1 铺满 = 光带不可能被拉伸变形
            img.color = new Color(1f, 1f, 1f, 0f);
            rt.SetAsFirstSibling();                // 垫在本体 / 文字之后绘制（本体区 alpha=0，不挡任何东西）

            UiButtonFit fit = body.GetComponent<UiButtonFit>();
            if (fit == null) fit = body.gameObject.AddComponent<UiButtonFit>();
            fit.AttachGlow(rt);

            if (img.sprite == null)
            {
                // 本体还没布局（rect = 0）或生成失败：不留一个永远空的光层节点，退回 Outline 描边
                Object.Destroy(rt.gameObject);
                return null;
            }
            rt.gameObject.SetActive(false);
            return img;
        }

        /// <summary>把按钮文案改成指定内容并（可选）改文字颜色。</summary>
        public static void SetButtonLabel(Button btn, string label, Color? color = null)
        {
            if (btn == null) return;
            Text t = btn.GetComponentInChildren<Text>();
            if (t == null) return;
            t.text = label;
            if (color.HasValue) t.color = color.Value;
        }

        /// <summary>
        /// 新建一条横向滑杆（左低右高）。返回 Slider，调用方自己挂 onValueChanged。
        /// 导航同样默认「可聚焦但未连线」：遥控器上滑条不吃方向键移动，左右由 UiNav 改成调值。
        /// 默认配色是局内的深色轨道 + 冷青填充；纸卡页面用带颜色参数的重载（见 <see cref="UiPaper"/>）。
        /// </summary>
        public static Slider NewSlider(string name, Transform parent, float min, float max, float value, Color fillColor)
        {
            return NewSlider(name, parent, min, max, value, fillColor,
                new Color(0.09f, 0.18f, 0.26f, 1f), new Color(0.88f, 1f, 0.95f, 1f));
        }

        /// <summary>同 <see cref="NewSlider(string,Transform,float,float,float,Color)"/>，轨道色 / 手柄色可指定。</summary>
        public static Slider NewSlider(string name, Transform parent, float min, float max, float value,
            Color fillColor, Color trackColor, Color handleColor)
        {
            RectTransform root = NewRect(name, parent);
            Slider slider = root.gameObject.AddComponent<Slider>();
            slider.transition = Selectable.Transition.None;
            slider.navigation = Focusable();
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;

            Image back = NewImage("Track", root, RoundSprite(6), trackColor);
            Stretch(back.rectTransform, 0f, 0f, 0f, 0f);

            RectTransform fillArea = NewRect("Fill Area", root);
            Stretch(fillArea, 0f, 0f, 0f, 0f);
            Image fill = NewImage("Fill", fillArea, RoundSprite(6), fillColor);
            Stretch(fill.rectTransform, 0f, 0f, 0f, 0f);

            RectTransform handleArea = NewRect("Handle Slide Area", root);
            // 同 NewBarSlider：手柄滑动区**高度固定 = 直径**，否则 Slider 把 y 锚点拉成 0..1 后
            // 手柄高度 = 区高 + sizeDelta.y，20 高的条会得到 20×40 的椭圆（用户报过的问题）。
            handleArea.anchorMin = new Vector2(0f, 0.5f);
            handleArea.anchorMax = new Vector2(1f, 0.5f);
            handleArea.pivot = new Vector2(0.5f, 0.5f);
            handleArea.sizeDelta = new Vector2(0f, 20f);
            handleArea.anchoredPosition = Vector2.zero;
            Image handle = NewImage("Handle", handleArea, CircleSprite(), handleColor);
            handle.rectTransform.sizeDelta = new Vector2(20f, 0f);
            handle.rectTransform.anchorMin = new Vector2(0f, 0f);
            handle.rectTransform.anchorMax = new Vector2(0f, 1f);
            handle.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            handle.preserveAspect = true;

            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.value = Mathf.Clamp(value, Mathf.Min(min, max), Mathf.Max(min, max));
            return slider;
        }

        /// <summary>
        /// 新建一条**定尺**横向滑杆（设置面板的调参滑条）：轨道高 / 手柄直径 / 两端留白都由调用方给像素，
        /// 与 <see cref="NewSlider(string,Transform,float,float,float,Color,Color,Color)"/> 的区别只在几何 ——
        /// 原版轨道铺满整条、手柄贴边（半径会戳到父节点外），定尺版的 Fill / Handle 两个滑动区都向内缩
        /// <paramref name="endPad"/>（= 手柄半径），所以手柄到两端时恰好骑在轨道端点上、不会越界。
        /// 尺寸口径见 <see cref="UiArt.SettingsSliderTrackH"/> / <see cref="UiArt.SettingsSliderHandle"/>。
        /// </summary>
        public static Slider NewBarSlider(string name, Transform parent, float min, float max, float value,
            Color fillColor, Color trackColor, Color handleColor, float trackHeight, float handleSize, float endPad)
        {
            float trackH = Mathf.Max(2f, trackHeight);
            float handleS = Mathf.Max(trackH, handleSize);
            float pad = Mathf.Max(0f, endPad);

            RectTransform root = NewRect(name, parent);
            Slider slider = root.gameObject.AddComponent<Slider>();
            slider.transition = Selectable.Transition.None;
            slider.navigation = Focusable();
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;

            // 轨道：上下居中、左右各留 pad（anchorMin/Max 横向拉伸，sizeDelta.x 吃掉两端的留白）
            Image back = NewImage("Track", root, RoundSprite(Mathf.RoundToInt(trackH * 0.5f)), trackColor);
            RectTransform br = back.rectTransform;
            br.anchorMin = new Vector2(0f, 0.5f);
            br.anchorMax = new Vector2(1f, 0.5f);
            br.pivot = new Vector2(0.5f, 0.5f);
            br.sizeDelta = new Vector2(-pad * 2f, trackH);
            br.anchoredPosition = Vector2.zero;

            // 已填充：滑动区同样内缩 pad；高度靠上下 offset 收成 trackH（Slider 只改 x 锚点，y 偏移保留）
            RectTransform fillArea = NewRect("Fill Area", root);
            Stretch(fillArea);
            fillArea.offsetMin = new Vector2(pad, 0f);
            fillArea.offsetMax = new Vector2(-pad, 0f);
            Image fill = NewImage("Fill", fillArea, RoundSprite(Mathf.RoundToInt(trackH * 0.5f)), fillColor);
            RectTransform fr = fill.rectTransform;
            fr.anchorMin = Vector2.zero;
            fr.anchorMax = Vector2.one;
            fr.pivot = new Vector2(0.5f, 0.5f);
            float padY = Mathf.Max(0f, (handleS - trackH) * 0.5f);
            fr.offsetMin = new Vector2(0f, padY);
            fr.offsetMax = new Vector2(0f, -padY);

            RectTransform handleArea = NewRect("Handle Slide Area", root);
            // 手柄滑动区：**高度固定 = 手柄直径、竖直居中**。这不是排版偏好 —— UGUI 的
            // Slider.UpdateVisuals 每帧把 handleRect 的锚点改写成 (value,0)-(value,1)，
            // 所以手柄高度 = 区高 + sizeDelta.y。旧版这里是「区铺满 20 高的整条 + sizeDelta 20」，
            // 结果手柄实际 20×40，焦点再 ×1.5 → 30×60 的**绿色大椭圆**（用户报的「40×70 绿块」）。
            // 现在区高 = handleS，手柄 sizeDelta.y = 0 → 任何值下都是 handleS × handleS 的正圆。
            handleArea.anchorMin = new Vector2(0f, 0.5f);
            handleArea.anchorMax = new Vector2(1f, 0.5f);
            handleArea.pivot = new Vector2(0.5f, 0.5f);
            handleArea.sizeDelta = new Vector2(-pad * 2f, handleS);
            handleArea.anchoredPosition = Vector2.zero;
            Image handle = NewImage("Handle", handleArea, CircleSprite(), handleColor);
            RectTransform hr = handle.rectTransform;
            hr.anchorMin = new Vector2(0f, 0f);
            hr.anchorMax = new Vector2(0f, 1f);       // Slider 会重写 x 为当前值，y 保持 0..1（= 区高）
            hr.pivot = new Vector2(0.5f, 0.5f);
            hr.sizeDelta = new Vector2(handleS, 0f);   // 宽度 = 直径，高度交给锚点（区高 = 直径）
            hr.anchoredPosition = Vector2.zero;
            // 兜底：万一以后有人把滑动区改成非正方形，圆形贴图也不会被拉成椭圆
            handle.preserveAspect = true;

            slider.fillRect = fr;
            slider.handleRect = hr;
            slider.targetGraphic = handle;
            slider.value = Mathf.Clamp(value, Mathf.Min(min, max), Mathf.Max(min, max));
            return slider;
        }

        /// <summary>新建一个方框勾选开关（用勾号贴图显隐，不依赖 Toggle 的淡入淡出；导航同按钮：可聚焦、待 UiNav 连线）。</summary>
        public static Toggle NewToggle(string name, Transform parent, bool on, Color onColor)
        {
            return NewToggle(name, parent, on, onColor, new Color(0.06f, 0.13f, 0.2f, 1f));
        }

        /// <summary>同 <see cref="NewToggle(string,Transform,bool,Color)"/>，勾选框底色可指定（纸卡页面用奶油底）。</summary>
        public static Toggle NewToggle(string name, Transform parent, bool on, Color onColor, Color boxColor)
        {
            Image box = NewImage(name, parent, RoundSprite(5), boxColor);
            box.raycastTarget = true;
            Toggle toggle = box.gameObject.AddComponent<Toggle>();
            toggle.transition = Selectable.Transition.None;
            toggle.navigation = Focusable();
            toggle.targetGraphic = box;
            toggle.toggleTransition = Toggle.ToggleTransition.None;

            Image check = NewImage("Check", box.transform, RoundSprite(4), onColor);
            Stretch(check.rectTransform, 5f, 5f, 5f, 5f);
            toggle.graphic = check;
            toggle.isOn = on;
            check.enabled = on;
            return toggle;
        }

        /// <summary>把 Toggle 的勾号显隐同步到 isOn（ToggleTransition.None 时不会自动做）。</summary>
        public static void SyncToggle(Toggle toggle)
        {
            if (toggle == null || toggle.graphic == null) return;
            toggle.graphic.enabled = toggle.isOn;
        }

        /// <summary>新建一条进度条底 + 填充，返回填充条的 RectTransform（用 SetProgress 写值）。</summary>
        public static RectTransform NewProgress(string name, Transform parent, Color backColor, Color fillColor, out Image track)
        {
            Image back = NewImage(name, parent, RoundSprite(4), backColor);
            track = back;
            Image fill = NewImage("Fill", back.transform, RoundSprite(4), fillColor);
            RectTransform fr = fill.rectTransform;
            fr.anchorMin = new Vector2(0f, 0f);
            fr.anchorMax = new Vector2(1f, 1f);
            fr.pivot = new Vector2(0f, 0.5f);
            fr.offsetMin = Vector2.zero;
            fr.offsetMax = Vector2.zero;
            return fr;
        }

        /// <summary>按 0~1 写进度条（用 anchorMax 而不是宽度，父节点缩放时不会失真）。</summary>
        public static void SetProgress(RectTransform fill, float t)
        {
            if (fill == null) return;
            float v = Mathf.Clamp01(t);
            fill.anchorMax = new Vector2(v, 1f);
            fill.offsetMin = Vector2.zero;
            fill.offsetMax = Vector2.zero;
        }

        /// <summary>ease-out 三次曲线 1-(1-t)^3：大魔王积分面板的进度条增长 / 数字滚动共用（t 自动夹到 0~1）。</summary>
        public static float EaseOutCubic(float t)
        {
            float u = 1f - Mathf.Clamp01(t);
            return 1f - u * u * u;
        }

        /// <summary>键帽宽度：OK / 菜单 / 方向键这类长短不一的遥控件要按字数算宽度，提示条才不会挤在一起。</summary>
        public static float KeycapWidth(string key)
        {
            int n = string.IsNullOrEmpty(key) ? 1 : key.Length;
            return 16f + n * 9f;
        }

        /// <summary>新建一枚键帽（圆角深底 + 顶部高光 + 字母），返回容器。</summary>
        public static RectTransform NewKeycap(string key, Transform parent, float height = 30f)
        {
            float w = KeycapWidth(key);
            Image box = NewImage("Keycap_" + key, parent, RoundSprite(6), new Color(0.07f, 0.14f, 0.21f, 1f));
            box.rectTransform.sizeDelta = new Vector2(w, height);
            Image edge = NewImage("Edge", box.transform, RoundSprite(6), new Color(0.34f, 0.91f, 1f, 0.55f));
            Stretch(edge.rectTransform, 0f, 0f, 0f, 0f);
            edge.color = new Color(0.34f, 0.91f, 1f, 0.14f);
            // 上沿一条亮线，模仿主机按键的实体感
            Image gloss = NewImage("Gloss", box.transform, null, new Color(0.8f, 0.97f, 1f, 0.22f));
            gloss.rectTransform.anchorMin = new Vector2(0f, 1f);
            gloss.rectTransform.anchorMax = new Vector2(1f, 1f);
            gloss.rectTransform.pivot = new Vector2(0.5f, 1f);
            gloss.rectTransform.sizeDelta = new Vector2(-8f, 2f);
            gloss.rectTransform.anchoredPosition = new Vector2(0f, -3f);
            Text t = NewText("Key", box.transform, key, Mathf.RoundToInt(height * 0.44f), new Color(0.9f, 0.99f, 1f, 1f), TextAnchor.MiddleCenter);
            Stretch(t.rectTransform, 2f, 0f, 2f, 0f);
            return box.rectTransform;
        }

        /// <summary>给文本加一层深色描边，暗场与亮场都能读（大标题、飘字、结算标签用）。</summary>
        public static void AddShadow(Text t, Color color, float distance = 1.4f)
        {
            if (t == null) return;
            Shadow s = t.gameObject.AddComponent<Shadow>();
            s.effectColor = color;
            s.effectDistance = new Vector2(distance, -distance);
            s.useGraphicAlpha = true;
        }

        // ------------------------------------------------------------------
        // 布局
        // ------------------------------------------------------------------

        /// <summary>铺满父节点并留四边内缩（单位：参考像素）。</summary>
        public static void Stretch(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            if (rt == null) return;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>按锚点 + 轴心 + 位置 + 尺寸摆放（默认锚点与轴心同点，便于右下/左上对齐）。</summary>
        public static void Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            if (rt == null) return;
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
        }

        /// <summary>
        /// 摄像头 RawImage 的 uvRect：按「cover」裁切（保比例、不拉伸）+ 按平台合并镜像方向。
        /// 局内镜像框（<see cref="MirrorPanel"/>）与准备层摄像头卡（<see cref="ReadyLayer"/>）共用这一份，
        /// 两处方向必须一致，否则会出现「局内是对的、准备页上下颠倒」这种只在真机才暴露的差异：
        ///   · Android：SDK 原生纹理是 X/Y 双反（CameraImageOrientation.BottomLeftFlippedBoth）→ 负宽 + 负高；
        ///   · 其它平台（Editor Bridge JPEG / 合成相机图）只翻 X（照镜子）。
        /// panelAspect = 显示区的宽高比（面板 rect 的 width / height）。
        /// </summary>
        public static void ApplyCameraUv(RawImage img, float panelAspect)
        {
            if (img == null) return;
            if (panelAspect <= 0.0001f || float.IsNaN(panelAspect)) panelAspect = 4f / 3f;

            float texAspect = 4f / 3f;
            Texture tex = img.texture;
            if (tex != null && tex.height > 0) texAspect = (float)tex.width / tex.height;

            float cw = 1f, ch = 1f, cx = 0f, cy = 0f;
            if (texAspect > panelAspect)
            {
                cw = panelAspect / texAspect;                // 画面更宽 → 左右裁
                cx = (1f - cw) * 0.5f;
            }
            else if (texAspect < panelAspect)
            {
                ch = texAspect / panelAspect;                // 画面更高 → 上下裁
                cy = (1f - ch) * 0.5f;
            }

            bool flipY = Application.platform == RuntimePlatform.Android;
            float x = cx + cw;                               // 负宽时原点要挪到右边
            float y = flipY ? cy + ch : cy;
            img.uvRect = new Rect(x, y, -cw, flipY ? -ch : ch);
        }

        /// <summary>水平/垂直拉伸：anchorMin/anchorMax 相同轴按拉伸，另一轴固定尺寸。</summary>
        public static void PlaceStretchX(RectTransform rt, float anchorY, float pivotY, float y, float width, float height)
        {
            if (rt == null) return;
            rt.anchorMin = new Vector2(0f, anchorY);
            rt.anchorMax = new Vector2(1f, anchorY);
            rt.pivot = new Vector2(0.5f, pivotY);
            rt.offsetMin = new Vector2(0f, rt.offsetMin.y);
            rt.offsetMax = new Vector2(0f, rt.offsetMax.y);
            rt.sizeDelta = new Vector2(0f, height);
            rt.anchoredPosition = new Vector2(0f, y);
        }

        /// <summary>贴顶横向铺满（界面带底 / 顶部分隔线）。</summary>
        public static void PlaceTopStretch(RectTransform rt, float y, float height)
        {
            if (rt == null) return;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, height);
            rt.anchoredPosition = new Vector2(0f, y);
        }

        /// <summary>贴底横向铺满（结算底带 / 遮罩）。</summary>
        public static void PlaceBottomStretch(RectTransform rt, float y, float height)
        {
            if (rt == null) return;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(0f, height);
            rt.anchoredPosition = new Vector2(0f, y);
        }

        /// <summary>把 UI 节点按父节点的实际矩形（参考像素）对齐到某条边。</summary>
        public static Vector2 BottomLeft(float insetX, float insetY)
        {
            return new Vector2(insetX, insetY);
        }

        // ------------------------------------------------------------------
        // 数值 / 角度
        // ------------------------------------------------------------------

        /// <summary>
        /// 模拟角度（y 轴向下、正角顺时针）→ UI 绕 z 轴角度。
        /// 全 UI 目录里只有这一处做角度口径转换（与 Presentation/SimSpace 的 ToUnityRotationDeg 同式），
        /// 其他文件一律调它，不许自己写第二份。
        /// </summary>
        public static float AngleToUiDeg(float headingRad)
        {
            return -headingRad * Mathf.Rad2Deg;
        }

        // ------------------------------------------------------------------
        // 程序化贴图（零美术资源：圆角矩形 / 圆形 / 四边渐隐）
        //
        // 第一步之后：这 7 张图已经**烘进 `Resources/UI/ui-proc-atlas`（512²，19 条清单）**，
        // 这里先问 <see cref="UiSprites.ProcRound"/> / <see cref="UiSprites.ProcEdgeFade"/> 要图集版，
        // 拿不到才走下面的运行时生成（同一套公式、同一批像素）。
        // 为什么要换：UI 画布上的 image 纹理从 8 张降到 2 张（美术图集 + 这张程序化图集），
        // 中间夹着 Text 的批次就不用每次换贴图重启；对外 API（RoundSprite / CircleSprite /
        // WhiteSprite）一个都没变，调用方零改动。
        // ------------------------------------------------------------------

        private static Dictionary<int, Sprite> _roundCache;
        private static Sprite _circleSprite;
        private static Sprite _whiteSprite;
        private static Sprite _starSprite;
        private static Sprite _glowSprite;
        private static Dictionary<int, Sprite> _edgeFadeCache;
        private static Dictionary<string, Color> _hexCache;

        /// <summary>指定圆角半径的九宫格圆角贴图（同半径只生成一次；图集里有就直接用图集那张）。</summary>
        public static Sprite RoundSprite(int radius)
        {
            int r = Mathf.Clamp(radius, 2, 64);
            if (_roundCache == null) _roundCache = new Dictionary<int, Sprite>();
            Sprite cached;
            if (_roundCache.TryGetValue(r, out cached) && cached != null) return cached;

            // 图集命中：rect / pivot / border 全部来自清单，border = 半径（九宫格口径不变）
            Sprite baked = UiSprites.ProcRound(r);
            if (baked != null)
            {
                _roundCache[r] = baked;
                return baked;
            }

            int size = r * 2 + 8;
            Texture2D tex = NewTexture(size, size);
            Color32[] px = new Color32[size * size];
            float half = size * 0.5f;
            float inner = half - r;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(Mathf.Abs(x + 0.5f - half) - inner, 0f);
                    float dy = Mathf.Max(Mathf.Abs(y + 0.5f - half) - inner, 0f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(r - d + 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(r, r, r, r));
            sp.name = "ui_round_" + r;
            _roundCache[r] = sp;
            return sp;
        }

        /// <summary>圆形贴图（小地图玩家点、LIVE 点、滑杆手柄用）。</summary>
        public static Sprite CircleSprite()
        {
            if (_circleSprite != null) return _circleSprite;
            Sprite baked = UiSprites.Proc("ui_circle");
            if (baked != null)
            {
                _circleSprite = baked;
                return baked;
            }

            int size = 64;
            Texture2D tex = NewTexture(size, size);
            Color32[] px = new Color32[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(half - d + 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            _circleSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _circleSprite.name = "ui_circle";
            return _circleSprite;
        }

        /// <summary>
        /// 五角星贴图（**大魔王满级星级**专用；结算积分面板的小星 / 高级形象的星体都是这一张，纯白 → 由 Image 染色）。
        /// 程序化生成，零美术资源：10 个顶点（外半径 45 / 内半径 18.9，经典五角星比例 0.42）在 96² 里
        /// 3×3 超采样算覆盖率，边缘自带 1/3 像素抗锯齿；贴图最外留 2px 余量，缩到 24 / 40 时四个尖角不会削平。
        /// 与 <see cref="CircleSprite"/> 一样是独立贴图（没进 ui-proc-atlas），只在积分面板出现，不影响其它屏的合批。
        /// </summary>
        public static Sprite StarSprite()
        {
            if (_starSprite != null) return _starSprite;

            const int size = 96;
            Texture2D tex = NewTexture(size, size);
            Color32[] px = new Color32[size * size];
            float half = size * 0.5f;
            float outer = half - 2f;          // 外半径 46 → 留 2px 余量
            float inner = outer * 0.42f;      // 内半径：经典五角星比例
            Vector2[] pts = new Vector2[10];
            for (int i = 0; i < 10; i++)
            {
                float r = (i & 1) == 0 ? outer : inner;
                float a = Mathf.PI * 0.5f + i * Mathf.PI / 5f;   // 从正上方起，每 36° 一个顶点
                pts[i] = new Vector2(half + Mathf.Cos(a) * r, half + Mathf.Sin(a) * r);
            }

            const int samples = 3;
            const float step = 1f / samples;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int hit = 0;
                    for (int sy = 0; sy < samples; sy++)
                    {
                        for (int sx = 0; sx < samples; sx++)
                        {
                            float fx = x + (sx + 0.5f) * step;
                            float fy = y + (sy + 0.5f) * step;
                            if (InStarPolygon(pts, fx, fy)) hit++;
                        }
                    }
                    byte a = (byte)Mathf.RoundToInt(hit * 255f / (samples * samples));
                    px[y * size + x] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);

            _starSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _starSprite.name = "ui_star";
            return _starSprite;
        }

        /// <summary>点在多边形内（奇偶环绕；星形贴图 3×3 超采样用，只看几何，不做"边框"）。</summary>
        private static bool InStarPolygon(Vector2[] pts, float x, float y)
        {
            bool inside = false;
            for (int i = 0, j = pts.Length - 1; i < pts.Length; j = i++)
            {
                if (((pts[i].y > y) != (pts[j].y > y)) &&
                    (x < (pts[j].x - pts[i].x) * (y - pts[i].y) / (pts[j].y - pts[i].y) + pts[i].x))
                {
                    inside = !inside;
                }
            }
            return inside;
        }

        /// <summary>
        /// 柔光晕贴图（**大魔王满级「高级形象」**背光专用）：白色径向渐隐（中心 α1 → 边缘 0，平方衰减），
        /// 由 Image 染成金色后就是"更亮的一枚"的外圈光；与 <see cref="CircleSprite"/>（实心硬边）区别在于边缘化开，
        /// 一排 10 个叠在一起是连续的金光带，而不是 10 枚硬币。
        /// </summary>
        public static Sprite GlowSprite()
        {
            if (_glowSprite != null) return _glowSprite;

            const int size = 64;
            Texture2D tex = NewTexture(size, size);
            Color32[] px = new Color32[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / half;   // 0 = 圆心，1 = 边缘
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a;                                        // 平方衰减：中心亮、边缘化开
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);

            _glowSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _glowSprite.name = "ui_glow";
            return _glowSprite;
        }

        /// <summary>纯白 1:1 贴图（细线、色块）。</summary>
        public static Sprite WhiteSprite()
        {
            if (_whiteSprite != null) return _whiteSprite;
            Sprite baked = UiSprites.Proc("ui_white");
            if (baked != null)
            {
                _whiteSprite = baked;
                return baked;
            }

            Texture2D tex = NewTexture(4, 4);
            Color32[] px = new Color32[16];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
            tex.SetPixels32(px);
            tex.Apply(false, false);
            _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f), 100f);
            _whiteSprite.name = "ui_white";
            return _whiteSprite;
        }

        // ------------------------------------------------------------------
        // 四边渐隐遮罩（原 MirrorPanel 私有实现，收口到这里：图集优先 + 运行时兜底）
        // ------------------------------------------------------------------

        /// <summary>渐隐宽度占该边边长的比例（0.06；MirrorPanel 的文档口径，未被任何调用方改过）。</summary>
        private const float EdgeFadeRatio = 0.06f;

        /// <summary>
        /// 生成「四边渐隐」遮罩贴图（RGB 全白 + 逐像素 alpha），按面板像素尺寸缓存。
        /// 168×245（单人镜头面板）与 140×204（双人分屏每半屏）已经烘进程序化图集；
        /// 其它尺寸（换分辨率 / 别的宽高比）走下面的运行时生成 —— 公式与原来的 MirrorPanel 实现逐行一致，
        /// 所以像素不会有第二种口径。
        /// alpha 的算法：分别算到左右边 / 上下边的距离，各走一条 smoothstep 斜坡（宽度 = 6% 边长），
        /// 再把两条轴用 <c>a = 1-(1-ax)(1-ay)</c> 合成 —— 中心恒 0（不压暗画面），四边到 1（画成背景色），
        /// 四角平滑过渡（没有对角接缝、也没有矩形描边），且两端斜率为 0，不会出现折线拐点。
        /// </summary>
        public static Sprite EdgeFadeSprite(int width, int height)
        {
            int w = Mathf.Max(8, width);
            int h = Mathf.Max(8, height);
            int key = (w & 0xFFFF) | ((h & 0xFFFF) << 16);
            if (_edgeFadeCache == null) _edgeFadeCache = new Dictionary<int, Sprite>();
            Sprite cached;
            if (_edgeFadeCache.TryGetValue(key, out cached) && cached != null) return cached;

            Sprite baked = UiSprites.ProcEdgeFade(w, h);
            if (baked != null)
            {
                _edgeFadeCache[key] = baked;
                return baked;
            }

            float fx = Mathf.Max(2f, w * EdgeFadeRatio);
            float fy = Mathf.Max(2f, h * EdgeFadeRatio);
            Texture2D tex = NewTexture(w, h);
            Color32[] px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                // 到上 / 下边的距离（像素中心），取小者：上下对称
                float ay = EdgeFadeAlpha(Mathf.Min(y + 0.5f, h - y - 0.5f), fy);
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float ax = EdgeFadeAlpha(Mathf.Min(x + 0.5f, w - x - 0.5f), fx);
                    byte a = (byte)Mathf.RoundToInt((ax + ay - ax * ay) * 255f);
                    px[row + x] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);

            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect);
            sp.name = "ui_edge_fade_" + w + "x" + h;
            sp.hideFlags = HideFlags.DontSave;
            _edgeFadeCache[key] = sp;
            return sp;
        }

        /// <summary>
        /// 单边渐隐曲线：<paramref name="distance"/>（像素，0 = 框边）→ alpha（框边 1、到
        /// <paramref name="feather"/> 宽处 0）。减 0.5px 是让最外那一列 / 一行像素正好压到 1.0，
        /// 框边不会漏出 0.7% 的画面（否则白底画面在边界还会留 1~2/255 的台阶）。
        /// </summary>
        private static float EdgeFadeAlpha(float distance, float feather)
        {
            float span = Mathf.Max(1f, feather - 0.5f);
            float t = Mathf.Clamp01((distance - 0.5f) / span);
            t = t * t * (3f - 2f * t);
            return 1f - t;
        }

        /// <summary>
        /// 丢掉程序化贴图的缓存：下一次取用按**当前**来源重建（图集或运行时）。
        /// 只给诊断 / A-B 像素取证用（同一帧里把画布换回运行时贴图再换回来），游戏逻辑不调。
        /// </summary>
        public static void ResetProceduralSprites()
        {
            _roundCache = null;
            _circleSprite = null;
            _whiteSprite = null;
            _starSprite = null;
            _glowSprite = null;
            _edgeFadeCache = null;
        }

        private static Texture2D NewTexture(int w, int h)
        {
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontSave;
            return tex;
        }

        // ------------------------------------------------------------------
        // 颜色
        // ------------------------------------------------------------------

        /// <summary>HTML 色值（#RRGGBB）→ Color，带 alpha；解析失败退回白色，绝不抛异常打断 UI。</summary>
        public static Color Hex(string hex, float alpha = 1f)
        {
            if (_hexCache == null) _hexCache = new Dictionary<string, Color>();
            string key = (hex ?? string.Empty) + "|" + alpha.ToString("0.###");
            Color cached;
            if (_hexCache.TryGetValue(key, out cached)) return cached;

            Color c = Color.white;
            if (!string.IsNullOrEmpty(hex))
            {
                Color parsed;
                string h = hex[0] == '#' ? hex : "#" + hex;
                if (ColorUtility.TryParseHtmlString(h, out parsed)) c = parsed;
            }
            c.a = alpha;
            _hexCache[key] = c;
            return c;
        }

        /// <summary>给颜色换一个 alpha（保留 RGB），用于同一色阶的底/边/光。</summary>
        public static Color Alpha(Color c, float a)
        {
            c.a = a;
            return c;
        }

        /// <summary>两色线性插值（alpha 也一起插）。</summary>
        public static Color Mix(Color a, Color b, float t)
        {
            return Color.Lerp(a, b, Mathf.Clamp01(t));
        }

        /// <summary>
        /// 可聚焦但未连线的导航默认值（Explicit + 四向 null）。
        /// 控件可以先拿焦点，但在 <see cref="UiNav.Commit"/> 按 <see cref="UiNavSpec"/> 连好四个方向之前不会自己跳 ——
        /// 这是「不依赖 UGUI 自动导航」的开关：默认显式，去向由导航图给。
        /// </summary>
        public static Navigation Focusable()
        {
            Navigation nav = new Navigation();
            nav.mode = Navigation.Mode.Explicit;
            return nav;
        }

        /// <summary>
        /// 显式关掉导航：只给真正不需要焦点的装饰性控件用
        /// （HUD 镜像框的点击热区、局内设置胶囊、面板标题条这类只有鼠标才点得到的东西）。
        /// 遥控器路径上它们永远拿不到焦点 —— 「局内 D-pad 不做事」靠的就是这条。
        /// </summary>
        public static void NavOff(Selectable s)
        {
            if (s == null) return;
            Navigation nav = new Navigation();
            nav.mode = Navigation.Mode.None;
            s.navigation = nav;
        }
    }

    /// <summary>
    /// 统一按钮皮的**尺寸自适应组件**（由 <see cref="UiKit.SkinButton"/> / <see cref="UiKit.FitButton"/> 自动挂上，
    /// 界面代码不直接用）。两个职责，都在 RectTransform 尺寸变化时按**当前**尺寸重算：
    ///   ① **本体**：按高度反算九宫格等比倍率（<see cref="UiArt.FitSlicedExact"/>）——
    ///      四角块恒为 1:1、两端恒为正半圆。110×40 与 600×64 画出来是同一枚胶囊的等比缩放，见 UiArt 的说明；
    ///   ② **焦点光层**（有子节点 FocusGlow 时）：按新尺寸重生成贴合的发光贴图
    ///      （<see cref="UiSprites.FocusGlow"/>），尺寸 = 本体 + 四周各 <see cref="UiArt.ButtonGlowPad"/>。
    /// 为什么不用每帧 Update：按钮尺寸只在建屏 / 切分辨率 / 窗口变化时变，全工程 40+ 颗按钮每帧重算
    /// 相当于白烧 CPU；<c>OnRectTransformDimensionsChange</c> 正好只在「尺寸真的变了」时来一次。
    /// </summary>
    public sealed class UiButtonFit : MonoBehaviour
    {
        /// <summary>本体底图（Awake 里缓存一次；中途换 sprite 也仍从它取 border / 倍率）。</summary>
        private Image _img;

        /// <summary>焦点光层节点（没加光层时为空，走第 ① 条）。</summary>
        private RectTransform _glow;

        /// <summary>光层 Image（贴图由本组件按尺寸换）。</summary>
        private Image _glowImg;
        private Sprite _focusSkin;

        // Opt-in only: reuse the existing animated layer, aligned exactly with the button face.
        internal void UseFocusSkin(Sprite skin)
        {
            _focusSkin = skin;
            Apply();
        }

        private void Awake()
        {
            _img = GetComponent<Image>();
        }

        private void OnEnable()
        {
            Apply();
        }

        private void OnRectTransformDimensionsChange()
        {
            Apply();
        }

        /// <summary>挂上焦点光层节点（<see cref="UiKit.AddFocusGlow"/> 建完调一次）。</summary>
        internal void AttachGlow(RectTransform glow)
        {
            _glow = glow;
            _glowImg = glow != null ? glow.GetComponent<Image>() : null;
            Apply();
        }

        /// <summary>按当前 rect 重算「本体九宫格倍率」与「光层贴图」。</summary>
        public void Apply()
        {
            if (_img == null) _img = GetComponent<Image>();
            if (_img == null || _img.sprite == null) return;

            Rect rect = _img.rectTransform.rect;
            float w = rect.width;
            float h = rect.height;
            if (w <= 0.5f || h <= 0.5f) return;      // 还没布局：等下一次尺寸变化

            UiArt.FitSlicedExact(_img, h);

            if (_glow == null || _glowImg == null) return;
            if (_focusSkin != null)
            {
                StretchFocusSkin(h);
                return;
            }
            float pad = UiArt.ButtonGlowPad;
            _glow.anchorMin = Vector2.zero;
            _glow.anchorMax = Vector2.one;
            _glow.pivot = new Vector2(0.5f, 0.5f);
            _glow.offsetMin = new Vector2(-pad, -pad);
            _glow.offsetMax = new Vector2(pad, pad);
            Sprite glow = UiSprites.FocusGlow(Mathf.RoundToInt(w), Mathf.RoundToInt(h), GlowRadius(w, h));
            if (glow != null && _glowImg.sprite != glow)
            {
                _glowImg.sprite = glow;
                _glowImg.type = Image.Type.Simple;
            }
        }

        /// <summary>
        /// 本体圆角半径（px）：统一皮（border 49 / 倍率 98÷高）下恒为**半高**；
        /// 万一以后按钮换了别的 border，就按 border ÷ 倍率反算（与 UGUI 切片同一口径，不是硬编码 62）。
        /// </summary>
        private void StretchFocusSkin(float h)
        {
            _glow.anchorMin = Vector2.zero;
            _glow.anchorMax = Vector2.one;
            _glow.offsetMin = Vector2.zero;
            _glow.offsetMax = Vector2.zero;
            _glowImg.sprite = _focusSkin;
            _glowImg.type = Image.Type.Sliced;
            UiArt.FitSlicedExact(_glowImg, h);
        }

        private float GlowRadius(float w, float h)
        {
            float r = Mathf.Min(w, h) * 0.5f;
            Vector4 b = _img.sprite.border;
            float m = _img.pixelsPerUnitMultiplier > 0.01f ? _img.pixelsPerUnitMultiplier : 1f;
            float rr = Mathf.Min(b.x / m, b.w / m);
            if (rr > 0.5f) r = Mathf.Min(r, rr);
            return r;
        }
    }

    /// <summary>
    /// 设置面板的滚动列表（纯 C# 状态机，**不挂 MonoBehaviour**：由 <see cref="SettingsPanel.Tick"/> 每帧驱动）。
    /// 玩法职责：
    ///   · **焦点驱动**：把当前焦点行滚进视口，上下各留 <c>margin</c>（16px），不越界、不循环；
    ///   · **平滑**：指数插值（τ=0.08s，<c>1-exp(-dt/τ)</c>，与帧率无关），不是瞬跳；
    ///   · **指示条**：滑块长度按 视口/内容 比例，触顶 / 触底时滑块正好顶到轨道两端；
    ///   · **滚轮**：<see cref="ScrollBy"/> 给鼠标滚轮用（可选入口，触屏 / 遥控器不依赖它）。
    /// 为什么不用 ScrollRect：UgUI 的 ScrollRect 只在拖动 / 滚轮时改 offset，遥控器焦点移动那一下是
    /// <c>UiNav.EnsureVisible</c> 直接写 content.anchoredPosition（瞬跳），两条路互相抢同一个值；
    /// 这里把「谁改 offset」收成一处（本类），UiNav 那条瞬跳路径因为控件不在 ScrollRect 里自然不再触发。
    /// 不做：不建控件、不读输入、不碰业务状态。
    /// </summary>
    public sealed class UiScrollList
    {
        /// <summary>滑块最短像素（内容极长时也要看得见 / 摸得到）。</summary>
        private const float MinThumbPx = 24f;

        private RectTransform _viewport;
        private RectTransform _content;
        private RectTransform _thumb;
        private RectTransform _focused;
        private float _offset;
        private float _target;
        private float _margin = 16f;
        private float _tau = 0.08f;
        private bool _snap = true;
        private readonly Vector3[] _corners = new Vector3[4];

        /// <summary>绑定视口 / 内容 / 指示条滑块（都必须在同一个 Canvas 下；滑块可传 null）。</summary>
        public void Configure(RectTransform viewport, RectTransform content, RectTransform thumb,
            float margin, float tau)
        {
            _viewport = viewport;
            _content = content;
            _thumb = thumb;
            _margin = Mathf.Max(0f, margin);
            _tau = Mathf.Max(0.005f, tau);
            _offset = 0f;
            _target = 0f;
            _focused = null;
            _snap = true;
            Apply();
        }

        /// <summary>当前滚动偏移（参考像素，0 = 顶部，越大越往下）。</summary>
        public float Offset
        {
            get { return _offset; }
        }

        /// <summary>目标偏移（平滑插值正在追的值）。</summary>
        public float Target
        {
            get { return _target; }
        }

        /// <summary>视口高（参考像素）。</summary>
        public float ViewportHeight
        {
            get { return _viewport != null ? _viewport.rect.height : 0f; }
        }

        /// <summary>内容总高（参考像素）。</summary>
        public float ContentHeight
        {
            get { return _content != null ? _content.rect.height : 0f; }
        }

        /// <summary>可滚动距离 = 内容高 − 视口高（≤ 0 = 不需要滚）。</summary>
        public float ScrollRange
        {
            get { return Mathf.Max(0f, ContentHeight - ViewportHeight); }
        }

        /// <summary>当前焦点行（null = 不跟随）。</summary>
        public void SetFocused(RectTransform row)
        {
            _focused = row;
        }

        /// <summary>鼠标滚轮 / 拖动：按像素改目标偏移（正 = 往下看后面的内容）。</summary>
        public void ScrollBy(float delta)
        {
            _target = Mathf.Clamp(_target + delta, 0f, ScrollRange);
        }

        /// <summary>下一次 Tick 直接落在焦点行上（开面板 / 换焦点场景想要瞬移时用）。</summary>
        public void SnapToFocus()
        {
            _snap = true;
        }

        /// <summary>回到顶部（0 偏移，立刻生效）。</summary>
        public void SnapToTop()
        {
            _target = 0f;
            _offset = 0f;
            _snap = false;
            Apply();
        }

        /// <summary>每帧：算目标 → 插值 → 写 content.anchoredPosition → 刷指示条。</summary>
        public void Tick(float dt)
        {
            if (_viewport == null || _content == null) return;
            float viewH = _viewport.rect.height;
            float contentH = _content.rect.height;
            if (viewH <= 1f || contentH <= 1f) return;   // 面板刚 SetActive、布局还没算出来

            float range = Mathf.Max(0f, contentH - viewH);
            float target = _target;
            if (_focused != null && _focused.gameObject != null && _focused.gameObject.activeInHierarchy)
            {
                float top;
                float bottom;
                RowSpan(_focused, out top, out bottom);
                if (top - _margin < target) target = top - _margin;
                if (bottom + _margin > target + viewH) target = bottom + _margin - viewH;
            }
            _target = Mathf.Clamp(target, 0f, range);

            float step = Mathf.Clamp(dt, 0f, 0.1f);
            if (_snap)
            {
                _offset = _target;
                _snap = false;
            }
            else if (step > 0.0001f)
            {
                float k = 1f - Mathf.Exp(-step / _tau);
                _offset += (_target - _offset) * k;
                if (Mathf.Abs(_target - _offset) < 0.25f) _offset = _target;
            }
            Apply();
            UpdateThumb(viewH, contentH, range);
        }

        /// <summary>把一行（控件的 rect）换算成「离内容顶边多远」的上下沿。</summary>
        private void RowSpan(RectTransform row, out float top, out float bottom)
        {
            row.GetWorldCorners(_corners);
            Vector3 t = _content.InverseTransformPoint(_corners[1]);
            Vector3 b = _content.InverseTransformPoint(_corners[0]);
            top = -t.y;
            bottom = -b.y;
            if (bottom < top)
            {
                float swap = top;
                top = bottom;
                bottom = swap;
            }
        }

        private void Apply()
        {
            if (_content == null) return;
            // 内容 pivot 在顶边、y 向上：**往下看后面的行 = 内容整体上移 = anchoredPosition.y 取正**。
            // （取负会把内容推下去，焦点行反而跑到屏幕下面 —— 首版踩过这个符号。）
            Vector2 pos = _content.anchoredPosition;
            _content.anchoredPosition = new Vector2(pos.x, _offset);
        }

        /// <summary>指示条：长度 = 视口/内容 比例（最短 24px），位置 = 偏移/可滚动距离，顶到底各贴一端。</summary>
        private void UpdateThumb(float viewH, float contentH, float range)
        {
            if (_thumb == null) return;
            RectTransform track = _thumb.parent as RectTransform;
            if (track == null) return;
            float trackH = track.rect.height;
            if (trackH <= 1f) return;

            float ratio = contentH > 1f ? viewH / contentH : 1f;
            float thumbH = Mathf.Clamp(ratio * trackH, MinThumbPx, trackH);
            _thumb.sizeDelta = new Vector2(_thumb.sizeDelta.x, thumbH);

            float t = range > 0.5f ? Mathf.Clamp01(_offset / range) : 0f;
            _thumb.anchoredPosition = new Vector2(_thumb.anchoredPosition.x, -t * (trackH - thumbH));
        }
    }
}

