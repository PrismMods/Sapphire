using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sapphire.UI
{
    internal static class UIBuilder
    {
        // ── TMP helpers ─────────────────────────────────────────────────────
        // The panel is built entirely from TextMeshPro. These map the legacy uGUI
        // vocabulary the builders were written against onto TMP equivalents.

        public static TextAlignmentOptions Align(TextAnchor a) => PrismLib.UI.Toolkit.OverlaySuite.Align(a);
        public static TextMeshProUGUI Tmp(GameObject go, string text, float size, TextAnchor anchor, Color color, bool wrap = false)
            => PrismLib.UI.Toolkit.OverlaySuite.Tmp(Theme.TmpFont, go, text, size, anchor, color, wrap);

        /* Mark a field as numeric-with-arithmetic. Deliberately NOT ContentType.DecimalNumber /
           IntegerNumber: those filter keystrokes, so '*', '/', '(' and ')' can never be typed and
           expressions are impossible. Every numeric commit path parses via ExprEval, which
           rejects malformed text anyway — so the keystroke filter bought nothing the parse
           doesn't already do, at the cost of the feature. */
        public static void MakeNumericField(TMP_InputField input)
        {
            if (input == null) return;
            input.contentType = TMP_InputField.ContentType.Standard;
            input.lineType = TMP_InputField.LineType.SingleLine;
        }

        // TMP_InputField factory. TMP needs a viewport RectTransform with the text
        // component nested inside it (the caret is spawned under the viewport), so the
        // field GO becomes the viewport and `txt` its child. Returns the field; caller
        // wires contentType / events / initial text.
        /* Tall multi-line fields (EventRows' editor comments) take the wheel while the pointer is on
           them and they overflow: panels scroll by polling the wheel themselves, so a field never got
           it. Panels ask here first. The position is read off the text itself, not the scrollbar:
           TMP scrolls the text to the caret without moving the bar, which left the bar at the top and
           a wheel-up a no-op. At either end the wheel goes back to the panel, so a field filling the
           view can't trap it. */
        private static readonly List<TMP_InputField> _wheelFields = new List<TMP_InputField>();
        internal static void WheelField(TMP_InputField f) { if (!_wheelFields.Contains(f)) _wheelFields.Add(f); }
        internal static bool FieldTakesWheel(float wheel)
        {
            for (int i = _wheelFields.Count - 1; i >= 0; i--)
            {
                var f = _wheelFields[i];
                if (f == null) { _wheelFields.RemoveAt(i); continue; }
                var sb = f.verticalScrollbar;
                var r = (RectTransform)f.transform;
                if (sb == null || !f.isActiveAndEnabled || !RectTransformUtility.RectangleContainsScreenPoint(r, Input.mousePosition, null)) continue;
                // TMP_InputField places the text at (preferredHeight - viewport height) * position
                var tr = f.textComponent.rectTransform;
                float span = f.textComponent.preferredHeight - r.rect.height;
                if (span <= 1f) return false;
                float cur = Mathf.Clamp01(tr.anchoredPosition.y / span);
                // Wheel up (+) reveals the lines above: cur falls (ScrollRect's direction).
                if ((wheel > 0f && cur <= 0.001f) || (wheel < 0f && cur >= 0.999f)) return false;
                float v = Mathf.Clamp01(cur - wheel * 60f / span);
                tr.anchoredPosition = new Vector2(tr.anchoredPosition.x, span * v);
                sb.SetValueWithoutNotify(v);
                return true;
            }
            return false;
        }

        public static TMP_InputField BuildInputField(GameObject fieldGo, TextMeshProUGUI txt)
            => PrismLib.UI.Toolkit.OverlaySuite.BuildInputField(Theme.Accent, fieldGo, txt);

        public static GameObject Rect(string name, Transform parent)
            => PrismLib.UI.Toolkit.OverlaySuite.Rect(name, parent);

    }

    // Hover state notifier. Implements only the pointer enter/exit interfaces — does NOT
    // implement IScrollHandler, so mouse-wheel events bubble through to a parent ScrollRect.
    // (EventTrigger absorbs scroll events even when no scroll trigger is wired.)
    internal class HoverHandler : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public Action OnEnter;
        public Action OnExit;
        public void OnPointerEnter(PointerEventData e) { OnEnter?.Invoke(); }
        public void OnPointerExit(PointerEventData e) { OnExit?.Invoke(); }
    }

    /* Scale about the button's CENTRE, whatever its pivot: about a top-left or left-middle pivot
       the button shrank into its corner. Multiplies whatever scale the button already has.
       The centring offset rides on anchoredPosition over a resting position captured when the
       press starts and written back EXACTLY when it ends, so repeated clicks cannot walk the
       button. anchoredPosition, not localPosition: Unity recomputes localPosition whenever the
       parent's rect changes, which read as a layout write and baked the offset in. A layout that
       moves the button mid-press wins on the axis it wrote; the other axis keeps its rest. */
    internal sealed class PressDip : MonoBehaviour
    {
        private const float Dip = 0.95f;
        private float _press = 1f, _want = 1f;
        private Vector2 _rest, _set;
        private bool _held;   // _rest/_set are live: the button is off its rest

        internal void Hold(bool down) { _want = down ? Dip : 1f; if (down || _press < 1f) enabled = true; }

        // LateUpdate: after the per-frame layouts, so a position they write is seen as the rest.
        private void LateUpdate()
        {
            float prev = _press;
            // Down in ~50 ms, back in ~120 ms: the sink should feel instant, the return soft.
            float rate = (1f - Dip) / (_want < _press ? .05f : .12f);
            _press = Mathf.MoveTowards(_press, _want, Time.unscaledDeltaTime * rate);
            Apply(prev, _press);
            if (_press >= 1f && _want >= 1f) enabled = false;
        }

        // Hidden mid-press: put scale and position back so it never shows up shrunk or shifted.
        private void OnDisable() { Apply(_press, 1f); _press = _want = 1f; }

        private void Apply(float from, float to)
        {
            var t = transform as RectTransform;
            if (t == null || from <= 0f || to <= 0f) return;
            if (!Mathf.Approximately(from, to))
                t.localScale = new Vector3(t.localScale.x / from * to, t.localScale.y / from * to, t.localScale.z);
            var cur = t.anchoredPosition;
            if (!_held) { _rest = cur; _held = true; }
            else
            {
                // Something else wrote the position since our last write: take its axis as rest.
                if (Mathf.Abs(cur.x - _set.x) > 1e-3f) _rest.x = cur.x;
                if (Mathf.Abs(cur.y - _set.y) > 1e-3f) _rest.y = cur.y;
            }
            if (to >= 1f)
            {
                _held = false;
                if (cur != _rest) t.anchoredPosition = _rest;
                return;
            }
            // Scaling about the pivot moves the centre by (1 - to) of its offset: put it back.
            Vector2 c = t.rect.center;
            var sc = t.localScale;
            float k = (1f - to) / to;
            _set = new Vector2(_rest.x + sc.x * c.x * k, _rest.y + sc.y * c.y * k);
            t.anchoredPosition = _set;
        }
    }

    // Lightweight click receiver — no Selectable state machine, no graphic transitions.
    // Distinguishes left vs right click via PointerEventData.button.
    internal class ClickHandler : MonoBehaviour, IPointerClickHandler, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public Action OnClick;       // left click
        public Action OnRightClick;  // right click (mouse2)

        /* Press dip: a button sinks a few percent while held and springs back on release. Only
           button-sized targets: the same handler sits on full-screen click-catchers, which must
           never move. The tween lives on its own component, since a disabled ClickHandler would
           stop getting clicks. */
        public void OnPointerDown(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left || !UiAnim.Enabled) return;
            var rt = transform as RectTransform;
            if (rt == null || rt.rect.width > 360f || rt.rect.height > 90f) return;
            (GetComponent<PressDip>() ?? gameObject.AddComponent<PressDip>()).Hold(true);
        }

        public void OnPointerUp(PointerEventData e) => GetComponent<PressDip>()?.Hold(false);
        public void OnPointerExit(PointerEventData e) => GetComponent<PressDip>()?.Hold(false);

        public void OnPointerClick(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Right) OnRightClick?.Invoke();
            else if (e.button == PointerEventData.InputButton.Left) OnClick?.Invoke();
        }

        public static ClickHandler Attach(GameObject go, Action onClick)
        {
            var c = go.GetComponent<ClickHandler>() ?? go.AddComponent<ClickHandler>();
            c.OnClick = onClick;
            return c;
        }
    }

}
