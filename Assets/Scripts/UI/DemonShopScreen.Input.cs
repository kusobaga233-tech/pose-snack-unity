using System.Collections.Generic;
using PoseSnake.Audio;
using PoseSnake.Input;
using PoseSnake.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    internal sealed partial class DemonShopScreen
    {
        private const int Remote = -1, Mouse = -2;
        private int _changedFrame = -1, _remotePriorityFrame = -1;
        private float _lastRemote;
        private readonly List<Target> _candidates = new List<Target>();
        private sealed class Hand
        {
            internal readonly float[] X = new float[21], Y = new float[21];
            internal readonly PoseHandRange Range = new PoseHandRange();
            internal readonly PoseFreeCursor Free = new PoseFreeCursor();
            internal readonly PoseFistState Fist = new PoseFistState();
            internal Image Dot;
            internal int Person = -1, Generation;
            internal bool Ready, Drag, SawFist;
            internal Target Capture;
            internal float Open, YStart, ScrollStart;
        }
        private static Target First(List<Target> list) { return list.Count == 0 ? null : list[0]; }
        private Rect OnScreen(Target t) { return t.Scrolls ? new Rect(t.Area.x + View.x, t.Area.y + View.y - _scroll, t.Area.width, t.Area.height) : t.Area; }
        private void SetFocus(Target t, bool ensureVisible)
        {
            if (_focus != null && _focus.Focus != null) _focus.Focus.enabled = false;
            _focus = t;
            if (t == null) return;
            if (ensureVisible && t.Scrolls)
            {
                if (t.Area.y < _scroll + 7f) ScrollTo(t.Area.y - 7f);
                else if (t.Area.yMax > _scroll + View.height - 7f) ScrollTo(t.Area.yMax - View.height + 7f);
            }
            t.Focus.enabled = true;
        }

        private void CancelPresses()
        {
            _generation++; _changedFrame = Time.frameCount;
            _press = null; _mouseReady = false;
            for (int i = 0; i < _hands.Length; i++) CancelHand(_hands[i]);
        }
        private static void CancelHand(Hand h)
        {
            h.Ready = false; h.Open = 0; h.Capture = null; h.Drag = false; h.SawFist = false; h.Fist.Reset();
        }
        private bool FrameArmed { get { return _changedFrame != Time.frameCount && Time.unscaledTime - _openedAt >= .13f; } }
        private void Fire(Target t, int source)
        {
            if (t == null || !FrameArmed) return;
            if (_modal != null && !_dialog.Contains(t)) return;
            SetFocus(t, false);
            Sfx.Play(SfxId.UiClick);
            t.Fire(source);
        }
        internal void Submit()
        {
            if (!Visible || !FrameArmed) return;
            _remotePriorityFrame = Time.frameCount; _lastRemote = Time.unscaledTime;
            if (_focus != null && _focus.Scrolls && !OnScreen(_focus).Overlaps(View)) { SetFocus(_focus, true); return; }
            Fire(_focus, Remote);
        }
        internal void Move(UiNavDirection direction)
        {
            if (!Visible || !FrameArmed || _focus == null) return;
            _remotePriorityFrame = Time.frameCount; _lastRemote = Time.unscaledTime;
            if (_modal != null)
            {
                if (_dialog.Count > 1 && direction == UiNavDirection.Left) SetFocus(_dialog[0], false);
                if (_dialog.Count > 1 && direction == UiNavDirection.Right) SetFocus(_dialog[1], false);
                return;
            }
            // Catalog navigation is grid-based in content space: uneven rows and offscreen rows are reachable.
            if (_focus.Scrolls)
            {
                int i = _catalog.IndexOf(_focus);
                int sign = direction == UiNavDirection.Left || direction == UiNavDirection.Up ? -1 : 1;
                if (direction == UiNavDirection.Left || direction == UiNavDirection.Right)
                {
                    int adjacent = i + sign;
                    if (adjacent >= 0 && adjacent < _catalog.Count && _catalog[adjacent].Area.y == _focus.Area.y)
                        SetFocus(_catalog[adjacent], true);
                    return;
                }
                Target next = null; float row = float.MaxValue, col = float.MaxValue;
                for (int j = i + sign; j >= 0 && j < _catalog.Count; j += sign)
                {
                    Target t = _catalog[j]; float dy = (t.Area.y - _focus.Area.y) * sign;
                    float dx = Mathf.Abs(t.Area.x - _focus.Area.x);
                    if (dy > 1 && (dy < row || (dy == row && dx < col))) { row = dy; col = dx; next = t; }
                    else if (dy > row) break;
                }
                if (next == null && direction == UiNavDirection.Up) SetFocus(_common[0], false);
                else if (next != null) SetFocus(next, true);
                return;
            }
            if (!_isWardrobe && direction == UiNavDirection.Down && _common.Contains(_focus))
            { SetFocus(_shopFocus ?? First(_catalog), true); return; }
            _candidates.Clear(); _candidates.AddRange(_common);
            if (_isWardrobe) _candidates.AddRange(_closet);
            Vector2 here = _focus.Area.center;
            Target best = null; float score = float.MaxValue;
            for (int j = 0; j < _candidates.Count; j++)
            {
                Target t = _candidates[j]; Vector2 d = t.Area.center - here;
                bool vert = direction == UiNavDirection.Up || direction == UiNavDirection.Down;
                float a = (vert ? d.y : d.x) * (direction == UiNavDirection.Up || direction == UiNavDirection.Left ? -1f : 1f);
                float b = Mathf.Abs(vert ? d.x : d.y);
                if (a < 15) continue;
                float rank = a + b * 2.35f;
                if (rank < score) { score = rank; best = t; }
            }
            if (best != null) SetFocus(best, true);
        }

        private Target Hit(Vector2 p)
        {
            if (_modal != null) return HitList(_dialog, p);
            Target t = HitList(_common, p);
            if (t != null) return t;
            if (_isWardrobe) return HitList(_closet, p);
            return View.Contains(p) ? HitList(_catalog, p) : null;
        }
        private Target HitList(List<Target> list, Vector2 p)
        {
            for (int i = 0; i < list.Count; i++)
            {
                Rect r = OnScreen(list[i]);
                if (r.Contains(p)) return list[i];
            }
            return null;
        }

        internal void Tick(float dt, PoseDebug[] poses)
        {
            if (!Visible) return;
            SyncOwner(false);
            TickMouse();
            UpdateTracking(dt, poses);
            for (int i = 0; i < _hands.Length; i++)
                TickHand(i, dt, poses != null && i < poses.Length ? poses[i] : PoseDebug.Empty());
        }
        private void TickMouse()
        {
            try
            {
                Vector2 local;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvas, UnityEngine.Input.mousePosition, null, out local)) return;
                Vector2 p = new Vector2(local.x - _canvas.rect.xMin, _canvas.rect.yMax - local.y);
                if (!UnityEngine.Input.GetMouseButton(0) && !UnityEngine.Input.GetMouseButtonUp(0)) _mouseReady = true;
                if (_modal == null && !_isWardrobe && View.Contains(p) && FrameArmed)
                {
                    float wheel = UnityEngine.Input.mouseScrollDelta.y;
                    if (Mathf.Abs(wheel) > .01f) { _press = null; ScrollTo(_scroll - wheel * 95f); }
                }
                if (!_mouseReady || !FrameArmed) return;
                if (UnityEngine.Input.GetMouseButtonDown(0)) { _pressGeneration = _generation; _press = Hit(p); }
                if (UnityEngine.Input.GetMouseButtonUp(0))
                {
                    Target pressed = _press; _press = null;
                    if (_pressGeneration == _generation && pressed == Hit(p)) Fire(pressed, Mouse);
                }
            }
            catch (System.InvalidOperationException) { /* Existing legacy input fallback can be unavailable. */ }
        }
        private void TickHand(int i, float dt, PoseDebug pose)
        {
            Hand h = _hands[i];
            PoseHandPoint hand = PoseHandProbe.Read(pose, h.X, h.Y);
            if (h.Person != pose.PersonId)
            {
                h.Person = pose.PersonId; h.Range.Reset(); h.Free.Reset(); CancelHand(h);
            }
            if (!hand.WristValid || h.Person < 0)
            {
                h.Range.Hold(dt); h.Dot.gameObject.SetActive(false); CancelHand(h); return;
            }
            float x, y;
            PoseHandMath.NormalizeWrist(hand.WristX, hand.WristY, pose.FrameWidth, pose.FrameHeight, out x, out y);
            float gx, gy;
            h.Range.Step(x, y, dt, pose.VisWrist, out gx, out gy);
            h.Free.Update(gx, gy, dt);
            ProcessHand(i, dt, new Vector2(h.Free.X * 1920f, h.Free.Y * 1080f), hand.Tracked, hand.SdkFist, hand.Ratio, pose.VisWrist);
        }
        private void ProcessHand(int i, float dt, Vector2 p, bool tracked, bool sdkFist, float ratio, float visibility)
        {
            Hand h = _hands[i];
            h.Dot.gameObject.SetActive(true);
            Place(h.Dot.rectTransform, new Rect(p.x - 8, p.y - 8, 16, 16));
            bool open = tracked && !sdkFist && !float.IsNaN(ratio) && ratio > PoseHandMath.ExitRatio
                && (float.IsNaN(visibility) || visibility > PoseHandMath.FistMinVisibility);
            if (!h.Ready)
            {
                h.Open = open ? h.Open + dt : 0;
                if (h.Open < .16f || !FrameArmed) return;
                h.Ready = true;
            }
            bool confirm = h.Fist.Step(tracked, sdkFist, ratio, visibility, dt);
            if (h.Fist.Raw && !h.SawFist)
            {
                h.Generation = _generation;
                h.Capture = Hit(p);
                h.Drag = _modal == null && !_isWardrobe && h.Capture == null && View.Contains(p)
                    && (_seat < 0 || _seat == i);
                h.ScrollStart = _scroll; h.YStart = p.y;
            }
            h.SawFist = h.Fist.Raw;
            h.Dot.color = h.Fist.Raw ? Gold : i == 0 ? Cyan : Green;
            if (_remotePriorityFrame == Time.frameCount)
            {
                // A remote action takes over this gesture; a continuing fist must not undo its scroll/focus.
                h.Drag = false;
                h.Capture = null;
                return;
            }
            if (h.Drag && h.Fist.Raw && h.Generation == _generation) ScrollTo(h.ScrollStart - (p.y - h.YStart));
            if (!h.Fist.Raw) h.Drag = false;
            if (!FrameArmed) return;
            Target hit = Hit(p);
            bool ownsFocus = (_seat == i || _seat < 0) && (_modal == null || _transactionSource == i);
            if (ownsFocus && !h.Fist.Raw && hit != null && Time.unscaledTime - _lastRemote > .55f) SetFocus(hit, false);
            if (confirm && h.Generation == _generation && !h.Drag && h.Capture == hit) Fire(hit, i);
        }
        private void BringDotsForward()
        { for (int i = 0; i < _hands.Length; i++) if (_hands[i].Dot != null) _hands[i].Dot.transform.SetAsLastSibling(); }

        private void UpdateTracking(float dt, PoseDebug[] poses)
        {
            int p0 = poses != null && poses.Length > 0 ? poses[0].PersonId : -1;
            int p1 = poses != null && poses.Length > 1 ? poses[1].PersonId : -1;
            _retryTracking -= dt;
            if (p0 == _handId0 && p1 == _handId1 && (_trackingOn || _retryTracking > 0f)) return;
            _handId0 = p0; _handId1 = p1;
            if (p0 < 0 && p1 < 0) { if (_trackingOn) StopTracking(); return; }
            try
            {
                YouDooSDK.Native.AndroidServerInfo host = YouDooSDK.Native.AndroidServerInfo.Instance;
                if (host != null)
                {
                    int[] ids = p0 < 0 ? new int[] { p1 } : p1 < 0 || p1 == p0 ? new int[] { p0 } : new int[] { p0, p1 };
                    if (host.SetTrackHandsAndFace(null, ids, null) == 0) { _trackingOn = true; return; }
                }
            }
            catch (System.Exception) { /* Standalone/bridge may not have a native SDK host. */ }
            _retryTracking = 1f;
        }
        private void StopTracking()
        {
            if (_trackingOn)
            {
                try { YouDooSDK.Native.AndroidServerInfo host = YouDooSDK.Native.AndroidServerInfo.Instance; if (host != null) host.SetTrackHandsAndFace(null, null, null); }
                catch (System.Exception) { }
            }
            _trackingOn = false; _handId0 = _handId1 = -2;
            for (int i = 0; i < _hands.Length; i++)
            {
                Hand h = _hands[i]; h.Person = -1; h.Range.Reset(); h.Free.Reset();
                if (h.Dot != null) h.Dot.gameObject.SetActive(false);
            }
        }
    }
}
