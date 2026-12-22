using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sapphire
{
    /* Decoration thumbnails for the deco grid and the deco inspector. An image deco shows the
       sprite the game already loaded. Everything else has no sprite to show: an object is a floor
       MESH or a planet whose texture lives in its material, text is a world-space Canvas, a
       particle is a ParticleSystem. Those get a snapshot of the live deco instead, taken by a
       throwaway orthographic camera. One snapshot per event, re-taken only when the event's data
       changes; the game's type icon stands in when there is nothing to frame. */
    internal static class DecoPreview
    {
        private const int Px = 160;
        private static readonly Color Bg = new Color(0.13f, 0.13f, 0.16f, 1f);

        private class Shot { internal RenderTexture Rt; internal long Sig; }
        private static readonly Dictionary<ADOFAI.LevelEvent, Shot> _shots = new Dictionary<ADOFAI.LevelEvent, Shot>();
        private static Camera _cam;
        private static int _layer = -1;
        private static ADOFAI.ListItem_Decoration _icons;

        // 2 = live snapshot, 1 = the game's own sprite, 0 = type icon / blank plate.
        internal static int Thumb(Transform parent, ADOFAI.LevelEvent evt, Vector2 pos, float size)
        {
            var go = new GameObject("Thumb", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = pos;
            r.sizeDelta = new Vector2(size, size);

            var sp = GameSprite(evt);
            if (sp != null)
            {
                var img = go.AddComponent<Image>();
                img.raycastTarget = false;
                img.sprite = sp; img.preserveAspect = true; img.color = Color.white;
                return 1;
            }
            var tex = Snapshot(evt);
            if (tex != null)
            {
                var raw = go.AddComponent<RawImage>();
                raw.raycastTarget = false;
                raw.texture = tex;
                return 2;
            }
            var plate = go.AddComponent<Image>();
            plate.raycastTarget = false;
            plate.color = new Color(1f, 1f, 1f, 0.08f);
            var icon = TypeIcon(evt);
            if (icon != null)
            {
                var ig = new GameObject("Icon", typeof(RectTransform));
                ig.transform.SetParent(go.transform, false);
                var ir = (RectTransform)ig.transform;
                ir.anchorMin = new Vector2(0.25f, 0.25f); ir.anchorMax = new Vector2(0.75f, 0.75f);
                ir.offsetMin = ir.offsetMax = Vector2.zero;
                var ii = ig.AddComponent<Image>();
                ii.raycastTarget = false;
                ii.sprite = icon; ii.preserveAspect = true;
                ii.color = new Color(1f, 1f, 1f, 0.55f);
            }
            return 0;
        }

        // Image decos only: an object deco's first SpriteRenderer is a border or glow, not the deco.
        private static Sprite GameSprite(ADOFAI.LevelEvent evt)
        {
            try
            {
                var dec = scrDecorationManager.GetDecoration(evt) as scrVisualDecoration;
                if (dec == null) return null;
                var sr = dec.spriteRenderer != null ? dec.spriteRenderer : dec.GetComponentInChildren<SpriteRenderer>();
                return sr != null ? sr.sprite : null;
            }
            catch { return null; }
        }

        // Taken from the game's decoration list, which came with particles.
        private static Sprite TypeIcon(ADOFAI.LevelEvent evt) => GameCompat.HasParticles ? ListIcon(evt) : null;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Sprite ListIcon(ADOFAI.LevelEvent evt)
        {
            try
            {
                if (_icons == null)
                {
                    var pre = scnEditor.instance.propertyControlDecorationsList.listItemPool.itemPrefab;
                    _icons = pre != null ? pre.GetComponent<ADOFAI.ListItem_Decoration>() : null;
                }
                if (_icons == null) return null;
                switch (evt.eventType)
                {
                    case ADOFAI.LevelEventType.AddDecoration: return _icons.decorationSprite;
                    case ADOFAI.LevelEventType.AddText: return _icons.textSprite;
                    case ADOFAI.LevelEventType.AddObject: return _icons.objectSprite;
                    case ADOFAI.LevelEventType.AddParticle: return _icons.particleSprite;
                }
            }
            catch { }
            return null;
        }

        private static long DataSig(ADOFAI.LevelEvent evt)
        {
            long h = 17;
            var d = EditorEvents.EventData(evt);
            if (d != null)
                foreach (var kv in d)
                    h = h * 31 + (kv.Key?.GetHashCode() ?? 0) + (kv.Value?.GetHashCode() ?? 0);
            if (evt.disabled != null)
                foreach (var kv in evt.disabled) h = h * 31 + kv.Key.GetHashCode() + (kv.Value ? 1 : 0);
            return h;
        }

        // Cached unless the event's data changed or the GPU dropped the texture. A miss isn't
        // cached (a deco that wasn't built yet gets another try on the next rebuild) and costs
        // no texture: framing runs before anything is allocated.
        private static Texture Snapshot(ADOFAI.LevelEvent evt)
        {
            try
            {
                long sig = DataSig(evt);
                Shot s;
                _shots.TryGetValue(evt, out s);
                if (s != null && s.Rt != null && s.Rt.IsCreated() && s.Sig == sig) return s.Rt;
                var dec = scrDecorationManager.GetDecoration(evt);
                Bounds b;
                if (!Frame(dec, out b)) return null;
                if (s == null) { s = new Shot(); _shots[evt] = s; }
                if (s.Rt == null) s.Rt = new RenderTexture(Px, Px, 24, RenderTextureFormat.ARGB32);
                if (!s.Rt.IsCreated()) s.Rt.Create();
                Render(dec.transform, b, s.Rt);
                s.Sig = sig;
                return s.Rt;
            }
            catch (Exception ex) { SapphireLog.Log("Deco preview failed: " + ex.Message); return null; }
        }

        private static readonly List<KeyValuePair<GameObject, int>> _layers = new List<KeyValuePair<GameObject, int>>();
        private static readonly HashSet<Transform> _skip = new HashSet<Transform>();
        private static readonly List<KeyValuePair<Material, float>> _alphas = new List<KeyValuePair<Material, float>>();
        private static readonly Vector3[] _corners = new Vector3[4];

        /* Isolation by layer, not by position: other decos, floors and planets can sit exactly
           where this one is. The deco's hierarchy moves to an unnamed layer only this camera
           culls, renders, and every GameObject gets its own layer back in the same call — floors
           put children on their own layers, so it is per object, not one value for the tree.
           Selection borders, hitbox borders and gizmos stay put so a selected deco previews clean. */
        private static bool Frame(scrDecoration dec, out Bounds b)
        {
            b = new Bounds();
            if (dec == null || !dec.gameObject.activeInHierarchy) return false;
            var root = dec.transform;

            _skip.Clear();
            Skip(dec.selectionBordersObject);
            Skip(dec.hitboxBordersObject);
            if (dec is scrObjectDecoration od && od.bordersRenderer != null) Skip(od.bordersRenderer.gameObject);
            if (dec is scrVisualDecoration vd)
            {
                if (vd.bordersRenderer != null) Skip(vd.bordersRenderer.gameObject);
                if (vd.hitboxRenderer != null) Skip(vd.hitboxRenderer.gameObject);
            }
            if (dec is scrTextDecoration td && td.bordersRenderer != null) Skip(td.bordersRenderer.gameObject);
            if (GameCompat.HasParticles) SkipParticle(dec);

            bool any = false;
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || Skipped(r.transform, root)) continue;
                var sr = r as SpriteRenderer;
                if (sr != null && (sr.sprite == null || sr.color.a < 0.02f)) continue;   // draws nothing
                var rb = r.bounds;
                if (rb.size.x < 1e-4f && rb.size.y < 1e-4f) continue;
                if (!any) { b = rb; any = true; } else b.Encapsulate(rb);
            }
            foreach (var g in root.GetComponentsInChildren<Graphic>())   // text decos: a world-space Canvas
            {
                if (!g.enabled || g.color.a < 0.02f || Skipped(g.transform, root)) continue;
                g.rectTransform.GetWorldCorners(_corners);
                foreach (var c in _corners) { if (!any) { b = new Bounds(c, Vector3.zero); any = true; } else b.Encapsulate(c); }
            }
            return any && Mathf.Max(b.size.x, b.size.y) >= 1e-3f;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void SkipParticle(scrDecoration dec)
        {
            if (!(dec is scrParticleDecoration pd)) return;
            Skip(pd.gizmo);
            if (pd.selectionBorders != null) Skip(pd.selectionBorders.gameObject);
        }

        private static void Render(Transform root, Bounds b, RenderTexture rt)
        {
            int layer = Layer();
            var cam = Cam();
            float half = Mathf.Max(b.size.x, b.size.y) * 0.5f * 1.1f;
            cam.transform.SetPositionAndRotation(new Vector3(b.center.x, b.center.y, b.min.z - 50f), Quaternion.identity);
            cam.orthographicSize = half;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = b.size.z + 100f;
            cam.aspect = 1f;
            cam.cullingMask = 1 << layer;
            cam.targetTexture = rt;

            _layers.Clear();
            _alphas.Clear();
            try
            {
                SetLayer(root, layer);
                ShowFloors(root);
                cam.Render();
            }
            finally
            {
                foreach (var kv in _layers) if (kv.Key != null) kv.Key.layer = kv.Value;
                _layers.Clear();
                foreach (var kv in _alphas) if (kv.Key != null) kv.Key.SetFloat(scrFloor.ShaderProperty_Alpha, kv.Value);
                _alphas.Clear();
                cam.targetTexture = null;
            }
        }

        /* A fake tile (an object deco of type Floor) fades through its material's _Alpha, not a
           SpriteRenderer colour, and beat drops and hand-made midspin markers start at trackOpacity
           0 for MoveDecorations to fade in: shot as they are, they come out as an empty square. The
           shot is taken at full opacity; Render puts each alpha back. */
        private static void ShowFloors(Transform root)
        {
            foreach (var f in root.GetComponentsInChildren<scrFloor>())
            {
                var m = f.floorRenderer != null ? f.floorRenderer.material : null;
                if (m == null || !m.HasProperty(scrFloor.ShaderProperty_Alpha)) continue;
                float a = m.GetFloat(scrFloor.ShaderProperty_Alpha);
                if (a >= 0.99f) continue;
                _alphas.Add(new KeyValuePair<Material, float>(m, a));
                m.SetFloat(scrFloor.ShaderProperty_Alpha, 1f);
            }
        }

        private static void Skip(GameObject go) { if (go != null) _skip.Add(go.transform); }

        private static bool Skipped(Transform t, Transform root)
        {
            for (; t != null; t = t.parent)
            {
                if (_skip.Contains(t)) return true;
                if (t == root) return false;
            }
            return false;
        }

        private static void SetLayer(Transform t, int layer)
        {
            if (_skip.Contains(t)) return;
            _layers.Add(new KeyValuePair<GameObject, int>(t.gameObject, t.gameObject.layer));
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
        }

        // The highest layer the project left unnamed (skipping the deco hitbox layer): nothing in
        // the scene lives there, so a camera culling only it sees only the deco.
        private static int Layer()
        {
            if (_layer >= 0) return _layer;
            for (int i = 31; i >= 8; i--)
                if (i != scrDecoration.HitboxLayer && string.IsNullOrEmpty(LayerMask.LayerToName(i))) return _layer = i;
            return _layer = 31;
        }

        private static Camera Cam()
        {
            if (_cam != null) return _cam;
            var go = new GameObject("SapphireDecoPreviewCam");
            go.hideFlags = HideFlags.HideAndDontSave;
            _cam = go.AddComponent<Camera>();
            _cam.enabled = false;   // manual Render() only
            _cam.orthographic = true;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = Bg;
            _cam.allowHDR = false;
            _cam.allowMSAA = false;
            _cam.useOcclusionCulling = false;
            return _cam;
        }

        // Drop snapshots of events no longer in the level (deleted, or replaced by an undo).
        internal static void Prune(List<ADOFAI.LevelEvent> live)
        {
            if (_shots.Count == 0) return;
            var keep = live != null ? new HashSet<ADOFAI.LevelEvent>(live) : new HashSet<ADOFAI.LevelEvent>();
            List<ADOFAI.LevelEvent> dead = null;
            foreach (var kv in _shots) if (!keep.Contains(kv.Key)) (dead ?? (dead = new List<ADOFAI.LevelEvent>())).Add(kv.Key);
            if (dead == null) return;
            foreach (var e in dead) { Free(_shots[e]); _shots.Remove(e); }
        }

        internal static void ReleaseAll()
        {
            if (_shots.Count == 0 && _cam == null) return;
            foreach (var kv in _shots) Free(kv.Value);
            _shots.Clear();
            if (_cam != null) UnityEngine.Object.Destroy(_cam.gameObject);
            _cam = null;
            _icons = null;
        }

        private static void Free(Shot s)
        {
            if (s?.Rt == null) return;
            s.Rt.Release();
            UnityEngine.Object.Destroy(s.Rt);
            s.Rt = null;
        }
    }
}
