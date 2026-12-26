using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Sapphire
{
    /* The filter picker's pictures: every filter drawn over one small copy of the current view. The
       game's filters are camera scripts whose OnRenderImage sets a material and blits, and none of the
       ones it offers asks for the camera itself, so each runs by hand on a hidden, inactive object: no
       camera, no floor and no level is touched, and its settings are the ones a new event gets.

       The picker draws only the cells in sight, a few a frame. A filter that can't be drawn keeps its
       name alone; if none can, Broken puts the picker back to names. */
    internal static class FilterPictures
    {
        // Drawn larger than shown: many effects are sized in pixels, and far too coarse at picture size.
        private const int W = 160, H = 90, ViewW = 640, ViewH = 360;

        private static RenderTexture _view;      // the current view, without the editor's panels
        private static bool _hasView;
        private static int _version;             // bumped with each new view
        private static float _viewAt;            // when to take it; 0 = nothing due
        private static readonly Dictionary<string, KeyValuePair<int, RenderTexture>> _pics =
            new Dictionary<string, KeyValuePair<int, RenderTexture>>();
        private static readonly HashSet<string> _failed = new HashSet<string>();
        private static GameObject _host;

        internal static bool Broken { get; private set; }

        // The view changed (or is still moving there): take it again shortly.
        internal static void Refresh() => _viewAt = Time.unscaledTime + 0.4f;

        internal static void Tick()
        {
            // A shown filter would be in the picture, under every other one.
            if (_viewAt <= 0f || Time.unscaledTime < _viewAt || FilterPreview.Showing || Broken) return;
            _viewAt = 0f;
            try { TakeView(); }
            catch (Exception ex) { Fail("the view", ex); Broken = true; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TakeView()
        {
            var cam = scrCamera.instance != null ? scrCamera.instance.camobj : null;   // where the game puts filters
            if (cam == null) return;
            if (_view == null) _view = Texture(ViewW, ViewH);
            cam.gameObject.AddComponent<ViewCopy>().To = _view;
        }

        // One frame on the camera, last in its chain: copies what it drew and leaves.
        private sealed class ViewCopy : MonoBehaviour
        {
            internal RenderTexture To;
            private void OnRenderImage(RenderTexture src, RenderTexture dst)
            {
                if (To != null) { Graphics.Blit(src, To); To = null; _hasView = true; _version++; }
                Graphics.Blit(src, dst);
                Destroy(this);
            }
        }

        // The filter's picture of the last view it was drawn on; null without one. `current`: of this view.
        internal static Texture Get(string filter, out bool current)
        {
            current = !_hasView || _failed.Contains(filter);   // nothing to draw now, or ever
            if (!_pics.TryGetValue(filter, out var pic) || pic.Value == null) return null;
            current |= pic.Key == _version;
            return pic.Value;
        }

        internal static void Draw(string filter)
        {
            if (!_hasView || Broken || _failed.Contains(filter)) return;
            var was = RenderTexture.active;
            RenderTexture full = null, half = null;
            MonoBehaviour fx = null;
            try
            {
                if (_host == null)
                {
                    _host = new GameObject("SapphireFilterPictures");
                    _host.SetActive(false);   // no Start, Update or OnRenderImage but the calls below
                }
                var type = EditorFilterPicker.TypeOf(filter);
                fx = (MonoBehaviour)_host.AddComponent(type);
                Call(fx, "Start");
                // Animated ones start blank (snow, waves): draw them a little way in.
                type.GetField("TimeX", Any)?.SetValue(fx, 2f);
                full = RenderTexture.GetTemporary(ViewW, ViewH, 0);
                half = RenderTexture.GetTemporary(ViewW / 2, ViewH / 2, 0);
                Graphics.Blit(_view, full);   // a filter without its shader draws nothing
                Call(fx, "OnRenderImage", _view, full);
                Graphics.Blit(full, half);    // in two steps, or thin lines drop out
                var pic = _pics.TryGetValue(filter, out var had) && had.Value != null ? had.Value : Texture(W, H);
                Graphics.Blit(half, pic);
                _pics[filter] = new KeyValuePair<int, RenderTexture>(_version, pic);
            }
            catch (Exception ex)
            {
                _failed.Add(filter);
                Fail(filter, ex.InnerException ?? ex);
                if (_pics.Count == 0 && _failed.Count >= 6) Broken = true;
            }
            finally
            {
                if (fx != null)
                {
                    try { Call(fx, "OnDisable"); } catch { }   // frees its material; Unity skips it on an inactive object
                    UnityEngine.Object.Destroy(fx);
                }
                if (full != null) RenderTexture.ReleaseTemporary(full);
                if (half != null) RenderTexture.ReleaseTemporary(half);
                RenderTexture.active = was;
            }
        }

        internal static void Clear()
        {
            foreach (var p in _pics.Values) Free(p.Value);
            _pics.Clear();
            Free(_view); _view = null; _hasView = false; _viewAt = 0f;
            if (_host != null) UnityEngine.Object.Destroy(_host);
            _host = null;
        }

        private static void Free(RenderTexture t)
        {
            if (t == null) return;
            t.Release();
            UnityEngine.Object.Destroy(t);
        }

        // No alpha: what the filters leave there would let the panel show through.
        private static RenderTexture Texture(int w, int h)
        {
            var f = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float)
                ? RenderTextureFormat.RGB111110Float : RenderTextureFormat.Default;
            return new RenderTexture(w, h, 0, f) { name = "SapphireFilterPicture" };
        }

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static void Call(MonoBehaviour fx, string method, params object[] args) =>
            fx.GetType().GetMethod(method, Any)?.Invoke(fx, args);

        private static void Fail(string what, Exception ex) =>
            SapphireLog.Log("FilterPictures: could not draw " + what + ": " + ex.GetType().Name + ": " + ex.Message);
    }
}
