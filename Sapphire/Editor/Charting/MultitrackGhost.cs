using System.Collections.Generic;
using UnityEngine;

namespace Sapphire
{
    /* A still picture of the main track while a multitrack is swapped in as the level: every
       floor and decoration object cloned with its scripts stripped, so nothing ticks, registers
       or takes clicks. MakeLevel REUSES floor objects and their materials for the swapped track,
       so floor materials are copied; decoration objects are destroyed, not reused, so theirs are
       shared. */
    internal static class MultitrackGhost
    {
        private const float Dim = 0.6f;
        private static GameObject _root;
        private static readonly List<Object> _owned = new List<Object>();

        internal static bool Showing => _root != null;

        // World point W of the main track draws at offset + scale·W.
        internal static void Show(scnEditor ed, string excludeTag, Vector3 rootOffset, float scale)
        {
            Hide();
            _root = new GameObject("SapphireMultitrackGhost");
            var copies = new Dictionary<Object, Object>();
            try
            {
                foreach (var f in ADOBase.lm.listFloors)
                    if (f != null) Clone(f.gameObject, copies, true);
            }
            catch (System.Exception ex) { SapphireLog.Log("Multitrack ghost: floors failed: " + ex); }
            try
            {
                foreach (var d in scrDecorationManager.instance.allDecorations)
                {
                    if (d == null) continue;
                    var src = d.sourceLevelEvent;
                    string tag = null;
                    try { tag = src?["tag"] as string; } catch { }
                    if (MultitrackLayout.HasToken(tag, excludeTag) || MultitrackLayout.HasToken(tag, excludeTag + "x")) continue;
                    Clone(d.gameObject, copies, false);
                }
            }
            catch (System.Exception ex) { SapphireLog.Log("Multitrack ghost: decorations failed: " + ex); }
            var t = _root.transform;
            t.localScale = new Vector3(scale, scale, 1f);
            t.position = rootOffset;
        }

        internal static void Place(Vector3 rootOffset, float scale)
        {
            if (_root == null) return;
            _root.transform.position = rootOffset;
            _root.transform.localScale = new Vector3(scale, scale, 1f);
        }

        internal static void Hide()
        {
            if (_root != null) Object.Destroy(_root);
            _root = null;
            foreach (var o in _owned) if (o != null) Object.Destroy(o);
            _owned.Clear();
        }

        private static void Clone(GameObject src, Dictionary<Object, Object> copies, bool ownAssets)
        {
            if (!src.activeInHierarchy) return;
            // Inactive while cloning: no Awake/OnEnable on the copy, so it never registers itself.
            bool was = src.activeSelf;
            src.SetActive(false);
            GameObject c;
            try { c = Object.Instantiate(src, _root.transform, true); }
            finally { src.SetActive(was); }
            Strip(c);
            foreach (var r in c.GetComponentsInChildren<Renderer>(true))
            {
                if (ownAssets)
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = (Material)Own(mats[i], copies);
                    r.sharedMaterials = mats;
                }
                DimRenderer(r);
            }
            // Meshes always: a text decoration's TMP destroys its mesh with the original.
            foreach (var mf in c.GetComponentsInChildren<MeshFilter>(true))
                mf.sharedMesh = (Mesh)Own(mf.sharedMesh, copies);
            c.SetActive(true);
        }

        private static Object Own(Object a, Dictionary<Object, Object> copies)
        {
            if (a == null) return null;
            if (copies.TryGetValue(a, out var have)) return have;
            var copy = Object.Instantiate(a);
            copies[a] = copy;
            _owned.Add(copy);
            return copy;
        }

        // Keep only what draws. Several passes: a component another one requires can't go first.
        private static void Strip(GameObject c)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                bool left = false;
                foreach (var comp in c.GetComponentsInChildren<Component>(true))
                {
                    if (comp == null || comp is Transform || comp is MeshFilter
                        || comp is SpriteRenderer || comp is MeshRenderer) continue;
                    left = true;
                    try { Object.DestroyImmediate(comp); } catch { }
                }
                if (!left) return;
            }
        }

        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int OpacityId = Shader.PropertyToID("_Opacity");

        private static void DimRenderer(Renderer r)
        {
            if (r is SpriteRenderer sr) { var col = sr.color; col.a *= Dim; sr.color = col; return; }
            var m = r.sharedMaterial;
            if (m == null) return;
            var mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            if (m.HasProperty(ColorId)) { var col = m.GetColor(ColorId); col.a *= Dim; mpb.SetColor(ColorId, col); }
            if (m.HasProperty(OpacityId)) mpb.SetFloat(OpacityId, m.GetFloat(OpacityId) * Dim);
            r.SetPropertyBlock(mpb);
        }
    }
}
