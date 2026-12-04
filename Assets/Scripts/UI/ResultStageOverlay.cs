using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using PoseSnake.Presentation;

namespace PoseSnake.UI
{
    /// <summary>
    /// 结算舞台的**文字层**：蛇头顶的名次牌、刻度尺上的「N 节」、「突破屏幕！」。
    /// 为什么单独一层：舞台本体走 MeshPainter（只有顶点色，没有字体），原版这些字是 canvas fillText，
    /// 移植后必须落到 UGUI 才读得清；位置由 <see cref="ResultStage.CollectLabels"/> 按归一化屏幕坐标给出，
    /// 这里只做对象池 + 摆放 + 描边，不做任何几何计算（几何的唯一真相源在 Presentation）。
    /// 层级：本层建在结算页根节点下、位于上下两条带之前（渲染在它们下面），与原版"字在 DOM 遮罩之下"一致。
    /// </summary>
    public sealed class ResultStageOverlay
    {
        /// <summary>
        /// 对象池大小：8 根柱子 × 3 行（名次 / 名称 / 节数）= 24，加上最多约 20 条刻度数字
        /// （长局每节像素小、可见刻度多）与 1 条「突破屏幕！」，64 是留足余量的上限。
        /// 池子不够时 Apply 会把多出来的标签直接丢掉（最后几条刻度 / 柱顶文字会消失），所以给宽一点。
        /// </summary>
        private const int PoolSize = 64;

        private sealed class Item
        {
            public RectTransform Root;
            public Image Capsule;
            public Text Text;
            public bool Visible;
            public int Size;
            public Color Tint;
            public TextAnchor Anchor;
        }

        private readonly Item[] _items = new Item[PoolSize];
        private readonly List<ResultStage.Label> _buffer = new List<ResultStage.Label>(PoolSize);

        /// <summary>建对象池（父节点是结算页根；调用顺序决定它画在上下两条带之下）。</summary>
        public void Build(RectTransform parent)
        {
            for (int i = 0; i < PoolSize; i++)
            {
                Item it = new Item();
                it.Root = UiKit.NewRect("StageLabel" + i, parent);
                it.Root.anchorMin = new Vector2(0.5f, 0.5f);
                it.Root.anchorMax = new Vector2(0.5f, 0.5f);
                it.Root.pivot = new Vector2(0.5f, 0.5f);
                it.Root.sizeDelta = new Vector2(120f, 24f);

                it.Capsule = UiKit.NewImage("Cap", it.Root, UiKit.WhiteSprite(), new Color(0f, 0f, 0f, 0f));
                UiKit.Stretch(it.Capsule.rectTransform);

                it.Text = UiKit.NewText("T", it.Root, string.Empty, 12, Color.white, TextAnchor.MiddleCenter);
                UiKit.Stretch(it.Text.rectTransform);
                UiKit.Bold(it.Text);
                it.Text.horizontalOverflow = HorizontalWrapMode.Overflow;
                it.Text.verticalOverflow = VerticalWrapMode.Overflow;
                Outline outline = it.Text.gameObject.AddComponent<Outline>();
                outline.effectColor = PresPalette.StageTagStroke;
                outline.effectDistance = new Vector2(1.4f, -1.4f);
                outline.useGraphicAlpha = true;
                it.Anchor = TextAnchor.MiddleCenter;

                UiKit.SetActive(it.Root, false);
                _items[i] = it;
            }
        }

        /// <summary>隐藏全部（离开结算 / 重开一局）。</summary>
        public void Clear()
        {
            for (int i = 0; i < PoolSize; i++)
            {
                Item it = _items[i];
                if (it == null || !it.Visible) continue;
                it.Visible = false;
                UiKit.SetActive(it.Root, false);
            }
        }

        /// <summary>按舞台给的标签刷新（每帧一次；数量变化时多余的自动隐藏）。</summary>
        public void Apply(ResultStage stage)
        {
            if (stage == null || !stage.Active)
            {
                Clear();
                return;
            }
            stage.CollectLabels(_buffer);
            Apply(_buffer);
        }

        /// <summary>按标签列表刷新（见 <see cref="Apply(ResultStage)"/>）。</summary>
        public void Apply(List<ResultStage.Label> labels)
        {
            int used = labels == null ? 0 : labels.Count;
            if (used > PoolSize) used = PoolSize;

            for (int i = 0; i < PoolSize; i++)
            {
                Item it = _items[i];
                if (it == null) continue;
                if (i >= used)
                {
                    if (it.Visible)
                    {
                        it.Visible = false;
                        UiKit.SetActive(it.Root, false);
                    }
                    continue;
                }
                ApplyOne(it, labels[i]);
            }
        }

        private static void ApplyOne(Item it, ResultStage.Label lab)
        {
            if (!it.Visible)
            {
                it.Visible = true;
                UiKit.SetActive(it.Root, true);
            }

            if (it.Text.text != lab.Text)
            {
                it.Text.text = lab.Text == null ? string.Empty : lab.Text;
            }
            if (it.Size != lab.SizePx)
            {
                it.Size = lab.SizePx;
                it.Text.fontSize = lab.SizePx;
            }
            if (it.Tint != lab.Color)
            {
                it.Tint = lab.Color;
                it.Text.color = lab.Color;
            }

            TextAnchor anchor = lab.RightAligned ? TextAnchor.MiddleRight : TextAnchor.MiddleCenter;
            if (it.Anchor != anchor)
            {
                it.Anchor = anchor;
                it.Text.alignment = anchor;
            }

            // 尺寸：文字实际宽度 + 两侧内缩（名次牌 7px / 「突破屏幕！」16px）。
            // 柱顶三行文字（LabelHeadTag）的行盒高 = 字号 × ResultStage.TagLineHeightMul = 1.15：
            // 三块行盒上下相贴，视觉行距就是 1.15 倍字号（用户 2026-11-26 口径）；行盒只是背板尺寸，
            // Text 是 stretch + Overflow，字形一个像素没动。
            // 柱顶文字不再垫胶囊底，左右内缩给 0：每行宽度 = 文字实际宽，舞台按「列距 − 6」截名字，
            // 留出的 6px 就是相邻两组之间的最小缝。
            float padX = lab.Kind == ResultStage.LabelBreak ? 16f
                : (lab.Kind == ResultStage.LabelHeadTag ? (lab.Capsule ? 7f : 0f) : (lab.Capsule ? 7f : 4f));
            float height = lab.Kind == ResultStage.LabelBreak ? 34f
                : (lab.Kind == ResultStage.LabelHeadTag ? lab.SizePx * ResultStage.TagLineHeightMul : lab.SizePx * 1.6f);
            float width = it.Text.preferredWidth + padX * 2f;
            if (width < 24f) width = 24f;
            it.Root.sizeDelta = new Vector2(width, height);

            // 锚点：居中（名次牌）或右下角（刻度数字；文字贴在刻度线上方）
            if (lab.RightAligned)
            {
                it.Root.pivot = new Vector2(1f, 0f);
                it.Root.anchoredPosition = new Vector2(0f, 3f);
            }
            else
            {
                it.Root.pivot = new Vector2(0.5f, 0.5f);
                it.Root.anchoredPosition = Vector2.zero;
            }
            it.Root.anchorMin = new Vector2(lab.U, lab.V);
            it.Root.anchorMax = new Vector2(lab.U, lab.V);

            // 胶囊底：只有"被挤到蛇头下方"的名次牌与「突破屏幕！」需要
            bool cap = lab.Capsule;
            if (it.Capsule.enabled != cap) it.Capsule.enabled = cap;
            if (cap)
            {
                Color c = lab.Kind == ResultStage.LabelBreak
                    ? PresColor.WithAlpha(PresPalette.StageBreakCapsule, Mathf.Clamp01(lab.Color.a))
                    : PresPalette.StageTagCapsule;
                if (it.Capsule.color != c) it.Capsule.color = c;
            }
        }

        /// <summary>当前可见的标签数（诊断用）。</summary>
        public int VisibleCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < PoolSize; i++)
                {
                    if (_items[i] != null && _items[i].Visible) n++;
                }
                return n;
            }
        }
    }
}
