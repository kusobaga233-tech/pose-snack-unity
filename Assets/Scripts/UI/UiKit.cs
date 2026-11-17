using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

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
        /// </summary>
        public static Font MainFont
        {
            get { return UiFont.Main; }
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
        /// </summary>
        public static Button NewButton(string name, Transform parent, string label, int fontSize, Color bg, Color fg)
        {
            Image img = NewImage(name, parent, RoundSprite(10), bg);
            img.raycastTarget = true;
            Button btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.ColorTint;
            ColorBlock cb = new ColorBlock();
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            cb.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            cb.selectedColor = new Color(1.14f, 1.14f, 1.06f, 1f);
            cb.disabledColor = new Color(0.5f, 0.5f, 0.55f, 0.55f);
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            btn.colors = cb;
            btn.navigation = Focusable();
            Text t = NewText("Label", img.transform, label, fontSize, fg, TextAnchor.MiddleCenter);
            Stretch(t.rectTransform, 8f, 2f, 8f, 2f);
            return btn;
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
        /// </summary>
        public static Slider NewSlider(string name, Transform parent, float min, float max, float value, Color fillColor)
        {
            RectTransform root = NewRect(name, parent);
            Slider slider = root.gameObject.AddComponent<Slider>();
            slider.transition = Selectable.Transition.None;
            slider.navigation = Focusable();
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;

            Image back = NewImage("Track", root, RoundSprite(6), new Color(0.09f, 0.18f, 0.26f, 1f));
            Stretch(back.rectTransform, 0f, 0f, 0f, 0f);

            RectTransform fillArea = NewRect("Fill Area", root);
            Stretch(fillArea, 0f, 0f, 0f, 0f);
            Image fill = NewImage("Fill", fillArea, RoundSprite(6), fillColor);
            Stretch(fill.rectTransform, 0f, 0f, 0f, 0f);

            RectTransform handleArea = NewRect("Handle Slide Area", root);
            Stretch(handleArea, 0f, 0f, 0f, 0f);
            Image handle = NewImage("Handle", handleArea, CircleSprite(), new Color(0.88f, 1f, 0.95f, 1f));
            handle.rectTransform.sizeDelta = new Vector2(20f, 20f);
            handle.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            handle.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            handle.rectTransform.pivot = new Vector2(0.5f, 0.5f);

            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.value = Mathf.Clamp(value, Mathf.Min(min, max), Mathf.Max(min, max));
            return slider;
        }

        /// <summary>新建一个方框勾选开关（用勾号贴图显隐，不依赖 Toggle 的淡入淡出；导航同按钮：可聚焦、待 UiNav 连线）。</summary>
        public static Toggle NewToggle(string name, Transform parent, bool on, Color onColor)
        {
            Image box = NewImage(name, parent, RoundSprite(5), new Color(0.06f, 0.13f, 0.2f, 1f));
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

        /// <summary>秒 → m:ss；无尽练习档显示 ∞（与 Web 版 formatRoundTime 一致）。</summary>
        public static string FormatRoundTime(float sec, bool timed)
        {
            if (!timed) return "∞";
            float v = Mathf.Max(0f, sec);
            int t = Mathf.CeilToInt(v);
            return (t / 60) + ":" + (t % 60).ToString("00");
        }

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
        // 程序化贴图（零美术资源：圆角矩形与圆形都在运行时生成并缓存）
        // ------------------------------------------------------------------

        private static Dictionary<int, Sprite> _roundCache;
        private static Sprite _circleSprite;
        private static Sprite _whiteSprite;
        private static Dictionary<string, Color> _hexCache;

        /// <summary>指定圆角半径的九宫格圆角贴图（同半径只生成一次）。</summary>
        public static Sprite RoundSprite(int radius)
        {
            int r = Mathf.Clamp(radius, 2, 64);
            if (_roundCache == null) _roundCache = new Dictionary<int, Sprite>();
            Sprite cached;
            if (_roundCache.TryGetValue(r, out cached) && cached != null) return cached;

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

        /// <summary>纯白 1:1 贴图（细线、色块）。</summary>
        public static Sprite WhiteSprite()
        {
            if (_whiteSprite != null) return _whiteSprite;
            Texture2D tex = NewTexture(4, 4);
            Color32[] px = new Color32[16];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
            tex.SetPixels32(px);
            tex.Apply(false, false);
            _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f), 100f);
            _whiteSprite.name = "ui_white";
            return _whiteSprite;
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
}

