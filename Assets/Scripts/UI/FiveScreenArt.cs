using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    // Only the five approved screens call into this catalog. The shared UI atlas is unchanged.
    internal static class FiveScreenArt
    {
        private const string Root = "UI/FiveScreen/";
        internal static readonly Sprite ModeBackground = Load("bg-mode");
        internal static readonly Sprite SoloBackground = Load("bg-solo");
        internal static readonly Sprite DuoBackground = Load("bg-duo");
        internal static readonly Sprite ResultBackground = Load("bg-result");
        internal static readonly Sprite CardIdle = Load("card-idle");
        internal static readonly Sprite CardFocus = Load("card-focus");
        internal static readonly Sprite FrameCyan = Load("frame-cyan");
        internal static readonly Sprite FrameBlue = Load("frame-blue");
        internal static readonly Sprite PillIdle = Load("pill-idle");
        internal static readonly Sprite PillFocus = Load("pill-focus");

        private static Sprite Load(string name)
        {
            Sprite sprite = Resources.Load<Sprite>(Root + name);
            if (sprite == null) Debug.LogWarning("[FiveScreen] Missing " + Root + name);
            return sprite;
        }

        internal static void PillBody(Button button)
        {
            Image body = button.targetGraphic as Image;
            if (body == null || PillIdle == null) return;
            body.sprite = PillIdle;
            body.type = Image.Type.Sliced;
            body.color = Color.white;
            UiArt.FitSlicedExact(body, body.rectTransform.rect.height);
        }

        internal static void PillFocusLayer(Button button)
        {
            UiButtonFit fit = button.GetComponent<UiButtonFit>();
            if (fit != null && PillFocus != null) fit.UseFocusSkin(PillFocus);
        }
    }
}
