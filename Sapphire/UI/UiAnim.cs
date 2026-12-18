using UnityEngine;

namespace Sapphire.UI
{
    /* Open/close motion for surfaces that are not PanelKit windows — dropdowns, the timeline
       strip, anything that used to appear with a bare SetActive.

       PanelKit animates itself because Show is already called every frame by its owner, which
       gives it a clock for free. Everything else needs one, and the cheapest correct one is the
       caller: pass the state you want each frame and get back whether the object should still
       exist. No coroutines, nothing to cancel, and a surface that stops being ticked stops
       animating rather than hanging half-faded.

       Alpha and localScale only. Several of these live inside layouts that rewrite size and
       position every frame, and anything touching the rect would be overwritten or, worse, fight
       for it. */
    internal static class UiAnim
    {
        /* The single source of truth for UI motion. PanelKit windows used to keep their own
           copy of both the duration and the on/off check, so a setting could only ever reach
           half the surfaces. Everything reads these two now. */
        internal const float MaxSec = 0.6f;

        internal static float Sec
        {
            get
            {
                var s = MainClass.Settings;
                return s == null ? 0.11f : Mathf.Clamp(s.UiAnimSeconds, 0f, MaxSec);
            }
        }

        // Off, or a duration too short to see, is instant — and keeps every caller clear of a
        // divide by zero, since none of them reaches the step maths when this is false.
        internal static bool Enabled
        {
            get
            {
                var s = MainClass.Settings;
                return s == null || (s.UiAnimations && s.UiAnimSeconds > 0.005f);
            }
        }

        /* What a surface does on its way in (the way out runs it backwards, a little faster).
           Each one says where the thing came from:
             Fade    hints (tooltips, key hints, the help frame): nothing to arrive from, and quick.
             Window  floating panels: a barely-there grow, since 1.5% of a big panel is plenty.
             Drop    a menu under its button: unfolds downward from its top edge.
             Rise    a menu over its button (above the timeline): unfolds upward from its bottom.
             Pop     a right-click menu: grows out of the click (From sets the point).
             Zoom    a dialog card: grows from its centre while its dimmed backdrop fades.
             Slide*  a panel at a screen edge: slides in from that edge.
             Glide   a tab marker: travels from the tab that was open (Mark sets it up). */
        internal enum Kind { Fade, Window, Drop, Rise, Pop, Zoom, SlideLeft, SlideRight, SlideUp, Glide }

        private static float Speed(Kind k)
        {
            switch (k)
            {
                case Kind.Fade: return 0.7f;
                case Kind.Drop: case Kind.Rise: case Kind.Glide: return 1.2f;
                case Kind.Zoom: case Kind.SlideLeft: case Kind.SlideRight: case Kind.SlideUp: return 1.5f;
                default: return 1f;
            }
        }

        /* Advance `t` (0 hidden … 1 shown) toward `want` and paint it. Returns whether the object
           should remain active — false only once a close has finished, so the caller can keep
           deactivating it exactly where it used to. */
        internal static bool Step(GameObject go, bool want, ref float t, bool scale = true)
            => Step(go, want, ref t, scale ? Kind.Window : Kind.Fade);

        /* `mover`: the part that travels, when `go` is a full-screen click-catcher holding it.
           The catcher fades (taking the mover's alpha with it); only the mover scales and moves,
           since moving the catcher would carry the menu off its button. */
        internal static bool Step(GameObject go, bool want, ref float t, Kind kind, GameObject mover = null)
        {
            if (go == null) return want;
            bool keep = Advance(go, want, ref t, out float k, Speed(kind));
            Paint(go, Enabled ? k : 1f, kind, mover);
            return keep;
        }

        /* Step without painting, for a surface that moves instead of fading: `k` is the eased
           0…1 the caller turns into a position. */
        internal static bool Advance(GameObject go, bool want, ref float t, out float k)
            => Advance(go, want, ref t, out k, 1f);

        private static bool Advance(GameObject go, bool want, ref float t, out float k, float speed)
        {
            if (go == null || !Enabled)
            {
                t = k = want ? 1f : 0f;
                return want;
            }
            if (want && !go.activeSelf) { go.SetActive(true); t = 0f; }
            // Leaving is a third quicker than arriving: the eye follows what comes, not what goes.
            float d = Time.unscaledDeltaTime / (Sec * speed) * (want ? 1f : 1.33f);
            t = Mathf.Clamp01(t + (want ? d : -d));
            // Ease out on the way in, in on the way out — the arrival is what reads as fluid.
            k = want ? 1f - (1f - t) * (1f - t) : t * t;
            return want || t > 0f;
        }

        /* For a surface shown and dropped from one-off calls (a click, a hover) rather than a
           per-frame tick: Open instead of SetActive(true), Close instead of Destroy /
           SetActive(false). A Fade component then ticks itself. The caller forgets a closed
           object at once (null its field); it stops taking clicks at once and goes when faded. */
        internal static void Open(GameObject go, bool scale = true) => Open(go, scale ? Kind.Window : Kind.Fade);

        internal static void Open(GameObject go, Kind kind, GameObject mover = null)
        {
            if (go == null) return;
            var f = go.GetComponent<Fade>();
            if (f != null && f.Want && go.activeSelf) { if (mover != null) f.Mover = mover; return; }   // shown or showing: safe every frame
            if (f == null) f = go.AddComponent<Fade>();
            if (!go.activeSelf) { go.SetActive(true); f.T = 0f; }
            f.Want = true; f.Kind = kind; f.Mover = mover; f.Kill = false; f.enabled = true;
            Clickable(go, true);
            Step(go, true, ref f.T, kind, mover);   // painted now: no full-strength first frame
        }

        // A just-built object (still active from its constructor): fade it in from clear.
        internal static void Appear(GameObject go, bool scale = true) => Appear(go, scale ? Kind.Window : Kind.Fade);

        internal static void Appear(GameObject go, Kind kind, GameObject mover = null)
        {
            if (go == null) return;
            go.SetActive(false);
            Open(go, kind, mover);
        }

        // The screen point a Pop grows out of (a right-click's position).
        internal static void From(GameObject go, Vector2 screen)
        {
            if (go == null) return;
            var m = go.GetComponent<Motion>() ?? go.AddComponent<Motion>();
            m.Screen = screen; m.HasScreen = true;
        }

        /* Tab markers, one per tab with only the open tab's shown: call for each tab in place of
           SetActive(on). The one turning on glides over from `last` (the strip's previous open
           marker, kept by the caller), so the line travels instead of blinking across. */
        internal static void Mark(GameObject go, bool on, ref GameObject last)
        {
            if (go == null) return;
            if (!on) { if (go.activeSelf) go.SetActive(false); return; }
            if (!go.activeSelf)
            {
                var m = go.GetComponent<Motion>() ?? go.AddComponent<Motion>();
                m.GlideFrom = last != null && last != go ? last.transform as RectTransform : null;
                m.GlidePending = m.GlideFrom != null;
                Open(go, Kind.Glide);
            }
            last = go;
        }

        // scale false for a full-screen blocker root: shrinking it would slide the menu on it.
        // A surface opened with a kind closes with that kind; the flag only picks one for others.
        internal static void Close(GameObject go, bool destroy, bool scale = true)
        {
            if (go == null || !go.activeSelf) return;
            if (!Enabled || !go.activeInHierarchy)
            {
                if (destroy) Object.Destroy(go); else go.SetActive(false);
                return;
            }
            var f = go.GetComponent<Fade>();
            if (f == null) { f = go.AddComponent<Fade>(); f.Kind = scale ? Kind.Window : Kind.Fade; }
            else if (!f.Want && f.Kill == destroy) return;   // already closing
            // Enabled BEFORE Want drops: OnEnable reads a closing Fade as "shown again" otherwise,
            // and a settled surface faded back in instead of closing (stacked right-click menus).
            f.enabled = true;
            f.Want = false; f.Kill |= destroy;
            Clickable(go, false);
        }

        // Textures and the like that `go` draws: destroyed with it, after its fade, not under it.
        internal static void Own(GameObject go, System.Collections.Generic.IEnumerable<Object> assets)
        {
            if (go == null || assets == null) return;
            var o = go.GetComponent<Owned>() ?? go.AddComponent<Owned>();
            foreach (var a in assets) if (a != null) o.Assets.Add(a);
        }

        private sealed class Owned : MonoBehaviour
        {
            internal readonly System.Collections.Generic.List<Object> Assets = new System.Collections.Generic.List<Object>();
            private void OnDestroy() { foreach (var a in Assets) if (a != null) Object.Destroy(a); }
        }

        private static void Clickable(GameObject go, bool on)
        {
            var cg = go.GetComponent<CanvasGroup>() ?? go.AddComponent<CanvasGroup>();
            if (cg.blocksRaycasts != on) cg.blocksRaycasts = on;
            if (cg.interactable != on) cg.interactable = on;
        }

        private sealed class Fade : MonoBehaviour
        {
            internal bool Want = true, Kill;
            internal Kind Kind = Kind.Window;
            internal GameObject Mover;
            internal float T = 1f;

            private bool _parked;

            private void OnEnable()
            {
                // Its canvas hid it mid-close: stay gone, and finish hiding on the next tick.
                if (_parked) { _parked = false; T = 0f; var cg = GetComponent<CanvasGroup>(); if (cg != null) cg.alpha = 0f; return; }
                // Shown again with a plain SetActive(true) after a close: fade in from clear.
                if (!Want) { Want = true; T = 0f; Clickable(gameObject, true); }
            }

            private void OnDisable()
            {
                if (Want || !gameObject.activeSelf) return;   // settled, or our own SetActive(false)
                // A parent went inactive mid-close: a doomed object goes now, others stay closed.
                if (Kill) { Object.Destroy(gameObject); return; }
                _parked = true;
            }

            private void Update()
            {
                if (Step(gameObject, Want, ref T, Kind, Mover))
                {
                    if (Want && T >= 1f) enabled = false;   // settled: nothing to tick
                    return;
                }
                if (Kill) { Object.Destroy(gameObject); return; }
                gameObject.SetActive(false);   // OnEnable turns the next show into a fade-in
            }
        }

        /* Alpha goes on at once; scale and travel go on in Motion's LateUpdate, after every
           Update has placed the surface. The travel is an offset ON TOP of wherever the owner put
           it: Motion remembers what it added and takes it back off, unless the owner has since
           written a fresh position (then that is the base). So owners that place once and owners
           that place every frame both keep their placement. */
        private static void Paint(GameObject go, float k, Kind kind, GameObject mover = null)
        {
            var cg = go.GetComponent<CanvasGroup>();
            if (cg == null) cg = go.AddComponent<CanvasGroup>();
            float a = kind == Kind.Glide ? 1f : k;   // a marker travels at full strength
            if (!Mathf.Approximately(cg.alpha, a)) cg.alpha = a;
            if (kind == Kind.Fade) return;
            if (!ReferenceEquals(mover, null)) { if (mover == null) return; go = mover; }   // a mover since rebuilt: never move the catcher
            var m = go.GetComponent<Motion>() ?? go.AddComponent<Motion>();
            m.Kind = kind; m.K = k; m.enabled = true;
            m.Apply(false);   // now too, for a surface painted after this frame's LateUpdate
        }

        private sealed class Motion : MonoBehaviour
        {
            internal Kind Kind;
            internal float K = 1f;
            internal Vector2 Screen;
            internal bool HasScreen;
            internal RectTransform GlideFrom;
            internal bool GlidePending;
            private Vector2 _glide, _glideSize = Vector2.one;
            private Vector3 _off, _set;
            private bool _placed;

            private void LateUpdate()
            {
                Apply(true);
                if (K >= 1f) enabled = false;
            }

            internal void Apply(bool late)
            {
                var rt = transform as RectTransform;
                if (rt == null) return;
                if (GlidePending)
                {
                    // Measured after the owner has laid the marker out (LateUpdate), not before.
                    if (!late) return;
                    GlidePending = false;
                    _glide = Vector2.zero; _glideSize = Vector2.one;
                    if (GlideFrom != null && rt.parent != null)
                    {
                        var p = rt.parent;
                        Vector3 here = p.InverseTransformPoint(rt.TransformPoint(rt.rect.center));
                        Vector3 there = p.InverseTransformPoint(GlideFrom.TransformPoint(GlideFrom.rect.center));
                        Vector3 applied = _placed && rt.localPosition == _set ? _off : Vector3.zero;   // ours, not the layout's
                        _glide = there - (here - applied);
                        var a = rt.rect.size; var b = GlideFrom.rect.size;
                        _glideSize = new Vector2(a.x > 0.5f ? b.x / a.x : 1f, a.y > 0.5f ? b.y / a.y : 1f);
                    }
                }
                float k = K, s = 1f, sy = 1f;
                Vector2 o = new Vector2(.5f, .5f), slide = Vector2.zero;
                switch (Kind)
                {
                    case Kind.Window: s = sy = 0.985f + 0.015f * k; break;
                    case Kind.Drop: sy = 0.88f + 0.12f * k; o = new Vector2(.5f, 1f); slide.y = 6f * (1f - k); break;
                    case Kind.Rise: sy = 0.88f + 0.12f * k; o = new Vector2(.5f, 0f); slide.y = -6f * (1f - k); break;
                    case Kind.Pop: s = sy = 0.86f + 0.14f * k; o = new Vector2(0f, 1f); break;
                    case Kind.Zoom: s = sy = 0.94f + 0.06f * k; break;
                    case Kind.SlideLeft: slide.x = 28f * (1f - k); break;
                    case Kind.SlideRight: slide.x = -28f * (1f - k); break;
                    case Kind.SlideUp: slide.y = -28f * (1f - k); break;
                    case Kind.Glide:
                        s = Mathf.Lerp(_glideSize.x, 1f, k); sy = Mathf.Lerp(_glideSize.y, 1f, k);
                        slide = _glide * (1f - k); break;
                }
                var r = rt.rect;
                // The grow point, from the pivot, in the surface's own units.
                Vector2 q = new Vector2((o.x - rt.pivot.x) * r.width, (o.y - rt.pivot.y) * r.height);
                if (Kind == Kind.Pop && HasScreen)
                {
                    var c = rt.GetComponentInParent<Canvas>();
                    var cam = c != null && c.renderMode != RenderMode.ScreenSpaceOverlay ? c.worldCamera : null;
                    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, Screen, cam, out var lp))
                        q = new Vector2(Mathf.Clamp(lp.x, r.xMin, r.xMax), Mathf.Clamp(lp.y, r.yMin, r.yMax));
                }
                var scale = new Vector3(s, sy, 1f);
                if (rt.localScale != scale) rt.localScale = scale;
                // Scaling about the pivot moves the grow point by (1 − s)·q: put it back, then travel.
                var off = new Vector3((1f - s) * q.x + slide.x, (1f - sy) * q.y + slide.y, 0f);
                var cur = rt.localPosition;
                var bas = _placed && cur == _set ? cur - _off : cur;
                _off = off; _set = bas + off; _placed = true;
                if (cur != _set) rt.localPosition = _set;
            }
        }
    }
}
