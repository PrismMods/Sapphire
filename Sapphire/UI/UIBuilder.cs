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

        // uGUI TextAnchor → TMP alignment. TMP's Left/Center/Right are the
        // vertically-centered ("Middle*") variants.
        public static TextAlignmentOptions Align(TextAnchor a)
        {
            switch (a)
            {
                case TextAnchor.UpperLeft:    return TextAlignmentOptions.TopLeft;
                case TextAnchor.UpperCenter:  return TextAlignmentOptions.Top;
                case TextAnchor.UpperRight:   return TextAlignmentOptions.TopRight;
                case TextAnchor.MiddleLeft:   return TextAlignmentOptions.Left;
                case TextAnchor.MiddleCenter: return TextAlignmentOptions.Center;
                case TextAnchor.MiddleRight:  return TextAlignmentOptions.Right;
                case TextAnchor.LowerLeft:    return TextAlignmentOptions.BottomLeft;
                case TextAnchor.LowerCenter:  return TextAlignmentOptions.Bottom;
                case TextAnchor.LowerRight:   return TextAlignmentOptions.BottomRight;
                default:                      return TextAlignmentOptions.Left;
            }
        }

        // Add a configured TMP label to an existing GameObject. Matches the legacy
        // Text defaults the builders assumed: no wrap, overflow, rich text on,
        // non-interactive.
        public static TextMeshProUGUI Tmp(GameObject go, string text, float size,
            TextAnchor anchor, Color color, bool wrap = false)
        {
            var t = go.AddComponent<TextMeshProUGUI>();
            t.text = text;
            t.font = Theme.TmpFont;
            t.fontSize = size;
            t.color = color;
            t.alignment = Align(anchor);
            t.enableWordWrapping = wrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            return t;
        }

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
        {
            var input = fieldGo.AddComponent<TMP_InputField>();
            input.textViewport = (RectTransform)fieldGo.transform;
            input.textComponent = txt;
            input.caretWidth = 1;
            input.customCaretColor = true;
            input.caretColor = Theme.Text;
            input.selectionColor = new Color(Theme.ToggleOn.r, Theme.ToggleOn.g, Theme.ToggleOn.b, 0.45f);
            // AddComponent runs OnEnable BEFORE textComponent is assigned, so on an active
            // canvas the caret object is never created — a re-enable builds it properly.
            input.enabled = false;
            input.enabled = true;
            return input;
        }

        public static GameObject Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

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

    // Lightweight click receiver — no Selectable state machine, no graphic transitions.
    // Distinguishes left vs right click via PointerEventData.button.
    internal class ClickHandler : MonoBehaviour, IPointerClickHandler
    {
        public Action OnClick;       // left click
        public Action OnRightClick;  // right click (mouse2)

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
