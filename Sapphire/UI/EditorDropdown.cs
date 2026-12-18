using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sapphire.UI
{
    /* Floating option list for the editor overlay panels (event inspector / level settings).
       Replaces click-to-cycle value cells: clicking opens the FULL list (current value marked)
       so you can see and pick, instead of stepping blind. Own high-order canvas above the
       panels; a full-screen blocker closes it on click-outside. Anchored under the trigger cell,
       flips above it when there's no room, scrolls past ~12 rows. */
    internal static class EditorDropdown
    {
        private const float RowH = 24f, Pad = 4f, MaxRows = 12f;
        private static GameObject _canvasGo, _rootGo;
        private static RectTransform _dropRoot;
        private static RectTransform _trigger;   // the cell it dropped from; drives auto-close

        /* A dropdown is destroyed when it closes, so fading it out needs the destroy deferred
           until the fade finishes. _closing says "on the way out": it stops counting as open for
           everyone else immediately, while Tick keeps painting it until there is nothing left. */
        private static float _anim;
        private static GameObject _listGo;   // what unfolds; the root is the click-catcher
        private static UiAnim.Kind _kind = UiAnim.Kind.Drop;
        private static bool _closing;
        private static bool _openUp;

        internal static bool IsOpen => _rootGo != null && !_closing;

        // The blocker is full-screen and raycast-catching (order 957), so a stranded dropdown eats
        // the next world/tile click. It self-closes only on pick or blocker-click — so also close it
        // here the moment its trigger goes away: panel hidden (SetActive false → not activeInHierarchy),
        // selection changed / content rebuilt (cell destroyed → == null), or Esc. One backstop covers
        // every opener (event inspector, level settings) without each needing to remember to close it.
        internal static void Tick()
        {
            if (_rootGo == null) return;
            if (!_closing)
            {
                bool gone = _trigger == null || !_trigger.gameObject.activeInHierarchy;
                if (gone || Input.GetKeyDown(KeyCode.Escape)) Close();
            }
            if (!_closing) Place();
            if (!UiAnim.Step(_rootGo, !_closing, ref _anim, _kind, _listGo)) CloseNow();
        }

        /* Pins the list to its trigger, in screen pixels (both canvases are screen-space overlays,
           so world space is screen space), every frame it is open: a list placed once in canvas
           units landed away from its chip, off the bottom of the screen. Kept on screen sideways. */
        private static void Place()
        {
            if (_trigger == null || _listGo == null) return;
            var pr = (RectTransform)_listGo.transform;
            var c = new Vector3[4];
            _trigger.GetWorldCorners(c);   // 0 BL, 1 TL
            float k = Mathf.Max(0.01f, _dropRoot.lossyScale.x);
            float w = pr.rect.width * k;
            float x = Mathf.Clamp(c[0].x, 4f, Mathf.Max(4f, Screen.width - 4f - w));
            var at = new Vector3(x, _openUp ? c[1].y : c[0].y, pr.position.z);
            var pivot = new Vector2(0f, _openUp ? 0f : 1f);
            if (pr.pivot != pivot) pr.pivot = pivot;
            if ((pr.position - at).sqrMagnitude > 0.01f) pr.position = at;
        }

        // Begins the fade. The trigger is released at once so nothing keeps driving it.
        internal static void Close()
        {
            if (_rootGo == null) return;
            _closing = true;
            _trigger = null;
            /* Stop catching clicks the instant it starts leaving. The full-screen blocker lives
               under this root, and a dropdown that is merely fading would otherwise swallow the
               next click for the length of the fade — the one place where animating something
               can cost an input. */
            var cg = _rootGo.GetComponent<CanvasGroup>() ?? _rootGo.AddComponent<CanvasGroup>();
            cg.blocksRaycasts = false;
            cg.interactable = false;
            if (!UiAnim.Enabled) CloseNow();
        }

        // No fade: the dropdown is being replaced, or the whole module is going away.
        private static void CloseNow()
        {
            if (_rootGo != null) UnityEngine.Object.Destroy(_rootGo);
            _rootGo = null;
            _trigger = null;
            _closing = false;
            _anim = 0f;
        }

        internal static void Dispose()
        {
            CloseNow();
            if (_canvasGo != null) UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null; _dropRoot = null;
        }

        // trigger = the value cell the dropdown drops from. options/optionLabels are 1:1.
        internal static void Open(RectTransform trigger, IList<string> options, int current, Action<int> onPick)
        {
            CloseNow();
            if (trigger == null || options == null || options.Count == 0) return;
            EnsureCanvas();
            _trigger = trigger;

            _anim = 0f; _closing = false;
            _rootGo = new GameObject("Dropdown", typeof(RectTransform));
            var openCg = _rootGo.AddComponent<CanvasGroup>();
            openCg.blocksRaycasts = true; openCg.interactable = true;
            _rootGo.transform.SetParent(_dropRoot, false);
            var rr = (RectTransform)_rootGo.transform;
            rr.anchorMin = Vector2.zero; rr.anchorMax = Vector2.one;
            rr.offsetMin = Vector2.zero; rr.offsetMax = Vector2.zero;
            var blk = _rootGo.AddComponent<Image>();
            blk.sprite = Theme.White; blk.color = new Color(0f, 0f, 0f, 0f); blk.raycastTarget = true;
            ClickHandler.Attach(_rootGo, Close);

            // Trigger geometry in the dropRoot's top-left space (SSO world corners == screen px).
            var corners = new Vector3[4];
            trigger.GetWorldCorners(corners); // 0 BL, 1 TL, 2 TR, 3 BR
            Vector2 bl, tl;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_dropRoot, corners[0], null, out bl);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_dropRoot, corners[1], null, out tl);
            float width = Mathf.Abs(tl.x - bl.x) < 1f ? trigger.rect.width : Mathf.Max(120f, corners[3].x - corners[0].x);
            // width from screen px → local units via the difference of two screen X mapped to local
            Vector2 br;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_dropRoot, corners[3], null, out br);
            width = Mathf.Max(120f, br.x - bl.x);

            int n = options.Count;
            float natural = n * RowH + Pad * 2f;
            float h = Mathf.Min(natural, MaxRows * RowH + Pad * 2f);
            // Below unless there's no room there and more above (screen pixels, y up).
            float hpx = h * Mathf.Max(0.01f, _dropRoot.lossyScale.y);
            bool openUp = _openUp = corners[0].y - hpx < 4f && Screen.height - corners[1].y > corners[0].y;
            float topY = openUp ? tl.y + h : bl.y;    // panel top edge (y negative-down space)

            var panelGo = new GameObject("List", typeof(RectTransform));
            panelGo.transform.SetParent(_rootGo.transform, false);
            _listGo = panelGo; _kind = openUp ? UiAnim.Kind.Rise : UiAnim.Kind.Drop;
            var pr = (RectTransform)panelGo.transform;
            pr.anchorMin = pr.anchorMax = new Vector2(0f, 1f);
            pr.pivot = new Vector2(0f, 1f);
            pr.anchoredPosition = new Vector2(bl.x, topY);
            pr.sizeDelta = new Vector2(width, h);
            var pbg = panelGo.AddComponent<RoundedRectGraphic>();
            pbg.Radius = UI.Theme.Corner;
            pbg.color = Theme.Panel;
            pbg.BorderWidth = 1f;
            pbg.BorderColor = Theme.PanelBorder;
            pbg.raycastTarget = true; // swallow clicks on the panel chrome

            // viewport (clips) + content (scrolls)
            var vpGo = new GameObject("VP", typeof(RectTransform));
            vpGo.transform.SetParent(panelGo.transform, false);
            var vp = (RectTransform)vpGo.transform;
            vp.anchorMin = Vector2.zero; vp.anchorMax = Vector2.one;
            vp.offsetMin = new Vector2(1f, 1f); vp.offsetMax = new Vector2(-1f, -1f);
            var vpImg = vpGo.AddComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0f); vpImg.raycastTarget = true;
            vpGo.AddComponent<RectMask2D>();

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(vpGo.transform, false);
            var content = (RectTransform)contentGo.transform;
            content.anchorMin = new Vector2(0f, 1f); content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = new Vector2(0f, 0f); content.offsetMax = new Vector2(0f, 0f);
            content.sizeDelta = new Vector2(0f, natural);

            float textW = 0f;
            for (int i = 0; i < n; i++)
            {
                int oi = i;
                var row = new GameObject("Opt", typeof(RectTransform));
                row.transform.SetParent(contentGo.transform, false);
                var rt = (RectTransform)row.transform;
                rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.offsetMin = new Vector2(0f, 0f); rt.offsetMax = new Vector2(0f, 0f);
                rt.anchoredPosition = new Vector2(0f, -Pad - oi * RowH);
                rt.sizeDelta = new Vector2(0f, RowH);
                var rbg = row.AddComponent<RoundedRectGraphic>();
                rbg.Radius = UI.Theme.Corner;
                rbg.color = oi == current ? Theme.Selected : Color.clear;
                rbg.raycastTarget = true;
                row.AddComponent<HoverTint>().Init(rbg, oi == current);

                var lGo = new GameObject("L", typeof(RectTransform));
                lGo.transform.SetParent(row.transform, false);
                var lr = (RectTransform)lGo.transform;
                lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
                lr.offsetMin = new Vector2(10f, 0f); lr.offsetMax = new Vector2(-8f, 0f);
                var lt = UIBuilder.Tmp(lGo, options[oi], 12f, TextAnchor.MiddleLeft,
                    oi == current ? Theme.Text : Theme.TextMuted);
                lt.raycastTarget = false;
                textW = Mathf.Max(textW, lt.GetPreferredValues(options[oi]).x);

                ClickHandler.Attach(row, () => { onPick?.Invoke(oi); Close(); });
            }

            // As wide as the longest option (a narrow trigger cut "1440p · 2560×1440" short).
            float fitW = Mathf.Ceil(textW) + 18f + 2f;
            if (fitW > width) pr.sizeDelta = new Vector2(width = fitW, h);
            Place();

            if (natural > h)
            {
                var sr = panelGo.AddComponent<ScrollRect>();
                sr.viewport = vp; sr.content = content;
                sr.horizontal = false; sr.movementType = ScrollRect.MovementType.Clamped;
                sr.scrollSensitivity = 22f;
                // start scrolled so the current option is in view
                float maxScroll = Mathf.Max(0f, natural - h);
                float want = Mathf.Clamp(current * RowH - h * 0.5f, 0f, maxScroll);
                content.anchoredPosition = new Vector2(content.anchoredPosition.x, want);
            }
        }

        private static void EnsureCanvas()
        {
            if (_canvasGo != null) return;
            _canvasGo = new GameObject("SapphireDropdown", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 957; // above panels/popups/top chrome, below the master switch
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            _canvasGo.AddComponent<GraphicRaycaster>();
            var rootGo = new GameObject("Root", typeof(RectTransform));
            rootGo.transform.SetParent(_canvasGo.transform, false);
            _dropRoot = (RectTransform)rootGo.transform;
            _dropRoot.anchorMin = Vector2.zero; _dropRoot.anchorMax = Vector2.one;
            _dropRoot.offsetMin = Vector2.zero; _dropRoot.offsetMax = Vector2.zero;
            _dropRoot.pivot = new Vector2(0f, 1f); // top-left space, matching anchoredPosition math
            // A just-created ScreenSpaceOverlay canvas hasn't been sized yet, so _dropRoot.rect is
            // (0,0) until the next canvas update — the FIRST Open would then read a zero rect and
            // place the list off-screen (looked like "the dropdown doesn't open"). Force the layout
            // now so the very first positioning math sees the real screen-sized root.
            Canvas.ForceUpdateCanvases();
        }

        // Row hover highlight: brightens on pointer-enter unless it's the selected row.
        private class HoverTint : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private RoundedRectGraphic _bg;
            private Color _rest;
            private static Color Hover => Theme.ButtonBg;

            internal void Init(RoundedRectGraphic bg, bool selected)
            {
                _bg = bg;
                _rest = bg.color;
                if (selected) return; // keep the accent tint at rest
            }

            public void OnPointerEnter(PointerEventData e) { if (_bg != null) _bg.color = Hover; }
            public void OnPointerExit(PointerEventData e) { if (_bg != null) _bg.color = _rest; }
        }
    }
}
