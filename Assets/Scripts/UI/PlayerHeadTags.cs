using System.Collections.Generic;
using System.Globalization;
using PoseSnake.Core;
using PoseSnake.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>每个玩家座位一张头标；只通过对应战场相机投影到 UGUI，不进入世界网格。</summary>
    internal sealed class PlayerHeadTags
    {
        // 画布逻辑像素（1920×1080 时 1:1）；头圆心到头像+昵称整块的中心，沿屏幕上方。
        private const float OffsetY = 100f;
        private const float Height = 44f;
        private const float Padding = 8f;
        private const float AvatarSize = 34f;
        private const float Gap = 8f;
        private const float MaxNameWidth = 200f;
        private const int NameSize = 24;
        private const string Ellipsis = "…";

        private sealed class Tag
        {
            public RectTransform Rect;
            public Image Avatar;
            public Text Placeholder;
            public Text Name;
            public string SourceName;
            public float Width;
        }

        private readonly Tag[] _tags = new Tag[ViewRules.MaxPanes];
        private readonly RectTransform _root;

        public PlayerHeadTags(RectTransform canvas)
        {
            _root = UiKit.NewRect("PlayerHeadTags", canvas);
            UiKit.Stretch(_root);
            for (int seat = 0; seat < _tags.Length; seat++)
            {
                Image panel = UiKit.NewPanel("PlayerHeadTag" + (seat + 1), _root, new Color32(14, 22, 36, 228), 12);
                RectTransform rect = panel.rectTransform;
                Image ring = UiKit.NewImage("AvatarBacking", rect, UiKit.CircleSprite(), new Color32(76, 90, 111, 255));
                Vector2 left = new Vector2(0f, 0.5f);
                UiKit.Place(ring.rectTransform, left, left, new Vector2(Padding, 0f), Vector2.one * AvatarSize);
                Text placeholder = UiKit.NewText("Placeholder", ring.transform, "—", 18, Color.white, TextAnchor.MiddleCenter);
                UiKit.Stretch(placeholder.rectTransform);
                Image avatar = UiKit.NewImage("Avatar", ring.transform, null, Color.white);
                UiKit.Stretch(avatar.rectTransform, 1f, 1f, 1f, 1f);
                Text name = UiKit.Bold(UiKit.NewText("RoleNickname", rect, string.Empty, NameSize, Color.white, TextAnchor.MiddleLeft));
                UiKit.Place(name.rectTransform, left, left, new Vector2(Padding + AvatarSize + Gap, 0f), new Vector2(1f, Height));
                _tags[seat] = new Tag { Rect = rect, Avatar = avatar, Placeholder = placeholder, Name = name };
                rect.gameObject.SetActive(false);
            }
        }

        public void Tick(GameWorld world, ArenaPresenter presenter, bool show)
        {
            bool inRound = show && world != null && world.IsPlaying && presenter != null && presenter.Built;
            IReadOnlyList<ISnake> players = inRound ? world.Players : null;
            if (inRound) UiArt.AvatarCache.Pump();
            Rect canvasRect = _root.rect;
            for (int seat = 0; seat < _tags.Length; seat++)
            {
                Tag tag = _tags[seat];
                ISnake snake = players != null && seat < players.Count ? players[seat] : null;
                Camera camera = inRound && seat < presenter.Panes ? presenter.CameraRig.CameraAt(seat) : null;
                if (snake == null || !snake.IsPlayer || !snake.Alive || snake.Length < 2 || camera == null || !camera.isActiveAndEnabled)
                {
                    UiKit.SetActive(tag.Rect, false);
                    continue;
                }

                // BootFlow 已同步平台身份；不读账号昵称、角色列表首项、皮肤或 AI 名称。
                RoleRef role = IdentityService.Current.IsGuest ? null : IdentityService.RoleOf(seat);
                string name = role != null && !string.IsNullOrWhiteSpace(role.Nickname) ? role.Nickname : UiTexts.SeatLabel(seat);
                UpdateName(tag, name);

                // 与 ArenaRenderer 的 hp.Center 同源；真实相机矩阵已经含本帧跟随、缩放和震屏。
                Vector3 head = camera.WorldToViewportPoint(SimSpace.ToWorld(snake.Head));
                // ViewportPoint 是本台相机归一化坐标。用 rect 放回整屏（不读内部超采样 RT 的像素宽高），
                // 再映射为画布逻辑坐标。锚点用画布左下，不因标签宽度或屏幕高宽比移动。
                Rect pane = camera.rect;
                float left = pane.xMin * canvasRect.width;
                float right = pane.xMax * canvasRect.width;
                float bottom = pane.yMin * canvasRect.height;
                float top = pane.yMax * canvasRect.height;
                float x = left + head.x * (right - left);
                float y = bottom + head.y * (top - bottom) + OffsetY;
                bool visible = head.z >= camera.nearClipPlane && head.z <= camera.farClipPlane
                    && head.x >= 0f && head.x <= 1f && head.y >= 0f && head.y <= 1f
                    && x - tag.Width * 0.5f >= left && x + tag.Width * 0.5f <= right
                    && y - Height * 0.5f >= bottom && y + Height * 0.5f <= top;
                if (visible)
                {
                    UiKit.Place(tag.Rect, Vector2.zero, new Vector2(0.5f, 0.5f), new Vector2(x, y), new Vector2(tag.Width, Height));
                    // 每次只查当前座位的 URI（缓存未就绪或失败返回 null），旧角色异步完成也不会写进新头标。
                    Sprite avatar = role != null ? UiArt.AvatarCache.Get(role.AvatarUri) : null;
                    // 通用默认头像素材外观像经典蛇；头标改用现有的灰底「—」中性占位，不让它被误认成皮肤头像。
                    if (tag.Avatar.sprite != avatar) tag.Avatar.sprite = avatar;
                    tag.Avatar.enabled = avatar != null;
                    tag.Placeholder.enabled = avatar == null;
                }
                UiKit.SetActive(tag.Rect, visible);   // 出界就整块收起；绝不 clamp 跟随位置。
            }
        }

        private static void UpdateName(Tag tag, string source)
        {
            if (tag.SourceName == source) return;
            tag.SourceName = source;
            string line = source.Trim().Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ')
                .Replace('\u0085', ' ').Replace('\u2028', ' ').Replace('\u2029', ' ');
            tag.Name.text = line;
            // 实测字体宽度，避免全宽拉长短昵称；超宽在文本元素边界截断，不劈开代理对或组合音标。
            if (tag.Name.preferredWidth > MaxNameWidth)
            {
                int[] boundaries = StringInfo.ParseCombiningCharacters(line);
                int low = 0;
                int high = boundaries.Length - 1;
                while (low < high)
                {
                    int mid = (low + high + 1) / 2;
                    tag.Name.text = line.Substring(0, boundaries[mid]).TrimEnd() + Ellipsis;
                    if (tag.Name.preferredWidth <= MaxNameWidth) low = mid;
                    else high = mid - 1;
                }
                tag.Name.text = line.Substring(0, boundaries[low]).TrimEnd() + Ellipsis;
            }
            float nameWidth = Mathf.Ceil(tag.Name.preferredWidth) + 2f;
            tag.Name.rectTransform.sizeDelta = new Vector2(nameWidth, Height);
            tag.Width = 2f * Padding + AvatarSize + Gap + nameWidth;
        }
    }
}
