using UnityEngine;
using PoseSnake.Input;

namespace PoseSnake.UI
{
    public sealed partial class ReadyLayer
    {
        private void TickSeatFocus(int index, SlotCard card, PoseDebug pose, float realDt)
        {
            Rect window;
            float lo, hi;
            if (_sdkCameraFrame.Texture == null || card.Camera.texture != _sdkCameraFrame.Texture
                || !TrySeatWindow(index, card, pose, out window, out lo, out hi))
            {
                card.HasWindow = false;
                card.Camera.enabled = false;
                return;
            }

            // On a different ID or after an empty frame, do not ease through stale pixels.
            bool continuing = card.HasWindow && card.WindowId == card.FocusId;
            float alpha = continuing ? 1f - Mathf.Exp(-6.2831853f * FocusLowPassHz * realDt) : 1f;
            float width = Mathf.Min(hi - lo, Mathf.Lerp(card.WinX1 - card.WinX0, window.width, alpha));
            float height = Mathf.Min(1f, width * window.height / window.width);
            float cx = Mathf.Lerp((card.WinX0 + card.WinX1) * 0.5f, window.center.x, alpha);
            float cy = Mathf.Lerp((card.WinY0 + card.WinY1) * 0.5f, window.center.y, alpha);
            card.WinX0 = Mathf.Clamp(cx - width * 0.5f, lo, hi - width);
            card.WinY0 = ClampWindowStart(cy - height * 0.5f, height);
            card.WinX1 = card.WinX0 + width;
            card.WinY1 = card.WinY0 + height;
            float mid;
            if (!TryShoulderMid(card, pose, out mid) || mid <= card.WinX0 || mid >= card.WinX1)
            {
                card.WinX0 = window.xMin;
                card.WinY0 = window.yMin;
                card.WinX1 = window.xMax;
                card.WinY1 = window.yMax;
            }
            card.HasWindow = true;
            card.WindowId = card.FocusId;
            ApplyFocusUv(card, _readyMirrorUv);
            card.Camera.enabled = true;
        }

        private bool TrySeatWindow(int index, SlotCard card, PoseDebug pose, out Rect window, out float lo, out float hi)
        {
            window = default(Rect);
            // Disjoint source intervals, with a gutter at the center seam.
            lo = index == 0 ? 0f : 0.506f;
            hi = index == 0 ? 0.494f : 1f;
            float mid;
            if (card.FocusId < 0 || !TryShoulderMid(card, pose, out mid)) return false;

            // Avoid the other selected player's known head/torso even when overlapping the seam.
            // This is geometric exclusion on a shared camera frame, not person segmentation.
            SlotCard other = _cards[1 - index];
            PoseDebug otherPose = ReadyPoseFeed.At(1 - index);
            float otherMid;
            if (other.FocusId >= 0 && TryShoulderMid(other, otherPose, out otherMid))
            {
                float otherLo = otherMid, otherHi = otherMid;
                foreach (int joint in TorsoJoints)
                {
                    float x, y;
                    if (!JointToDisplay(other, otherPose, joint, out x, out y)) continue;
                    otherLo = Mathf.Min(otherLo, x);
                    otherHi = Mathf.Max(otherHi, x);
                }
                if (index == 0) hi = Mathf.Min(hi, otherLo - 0.02f);
                else lo = Mathf.Max(lo, otherHi + 0.02f);
            }
            if (mid <= lo || mid >= hi || hi - lo < 0.10f) return false;

            float xLo = mid, xHi = mid;
            float yLo = 1f, yHi = 0f;
            int used = 0;
            foreach (int joint in BboxJoint)
            {
                float x, y;
                if (!JointToDisplay(card, pose, joint, out x, out y)) continue;
                xLo = Mathf.Min(xLo, Mathf.Clamp(x, lo, hi));
                xHi = Mathf.Max(xHi, Mathf.Clamp(x, lo, hi));
                yLo = Mathf.Min(yLo, Mathf.Clamp01(y));
                yHi = Mathf.Max(yHi, Mathf.Clamp01(y));
                used++;
            }
            if (used < 4 || yHi - yLo < 0.01f) return false;

            float texAspect = (float)_sdkCameraFrame.Texture.width / _sdkCameraFrame.Texture.height;
            float ratio = (card.ViewW / card.ViewH) / texAspect;
            // Preserve aspect in pixels, limiting size to the current safe interval.
            float h = Mathf.Min(Mathf.Max(FocusMinSide, (1f + 2f * FocusPadRatio)
                * Mathf.Max(yHi - yLo, (xHi - xLo) / ratio)), Mathf.Min(1f, (hi - lo) / ratio));
            float w = h * ratio;
            float startX = Mathf.Clamp((xLo + xHi - w) * 0.5f, lo, hi - w);
            float startY = ClampWindowStart((yLo + yHi - h) * 0.5f, h);
            window = new Rect(startX, startY, w, h);
            return mid > startX && mid < startX + w;
        }

        private static readonly int[] TorsoJoints =
        {
            0, PoseSourceBase.LeftShoulder, PoseSourceBase.RightShoulder, PoseSourceBase.LeftHip, PoseSourceBase.RightHip
        };

        private static bool TryShoulderMid(SlotCard card, PoseDebug pose, out float x)
        {
            x = 0f;
            float left, right, y;
            if (!JointToDisplay(card, pose, PoseSourceBase.LeftShoulder, out left, out y)
                || !JointToDisplay(card, pose, PoseSourceBase.RightShoulder, out right, out y)) return false;
            x = (left + right) * 0.5f;
            return true;
        }
    }
}
