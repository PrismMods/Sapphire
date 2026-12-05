using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Sapphire
{
    // One step of a previewed run: the relative charter and whether that tile twirls.
    internal struct GhostStep
    {
        public readonly double Angle;
        public readonly bool Twirl;
        // Jump applied BEFORE this tile — mirrors a PositionTrack, so a preview of separated
        // circles lands where the real ones will instead of stacking them all on one spot.
        public readonly Vector2 Offset;
        public readonly bool Mid;   // a midspin (999) right after this tile
        public GhostStep(double angle, bool twirl) { Angle = angle; Twirl = twirl; Offset = Vector2.zero; Mid = false; }
        public GhostStep(double angle, bool twirl, Vector2 offset) { Angle = angle; Twirl = twirl; Offset = offset; Mid = false; }
        public GhostStep(double angle, bool twirl, bool mid) { Angle = angle; Twirl = twirl; Offset = Vector2.zero; Mid = mid; }
    }

    /* Translucent tiles showing the run a tool WOULD place, drawn ahead of the anchor.

       MagicShapeMultiply's fake-floor trick — Instantiate lm.meshFloor, tint the renderer, hide
       the number — but for an APPEND rather than a range sweep, which makes it far simpler and
       safer: MSM mutates its neighbouring REAL tiles' exitangle/nextfloor and leans on MakeLevel
       to put them back, which here would leave the live track drawn wrong for as long as a panel
       is open. These ghosts chain only to each other; the first starts from the anchor's position
       and heading without writing to it, so the seam there is a hair off and nothing real moves.

       Single owner at a time (a string token), because two panels fighting for the same ghosts
       every frame would thrash. The walk mirrors PseudoBuild's anchor rules exactly — spin from
       the anchor's isCCW, flip BEFORE a twirled tap — so no preview can disagree with what the
       builder actually produces. */
    internal static class GhostPreview
    {
        private static readonly List<GameObject> _objs = new List<GameObject>();
        private static string _owner;
        // Cached: GameObject.Find walks the whole scene, and this ran on every rebuild.
        private static GameObject _host;

        internal static bool OwnedBy(string owner) => _owner != null && _owner == owner;

        internal static void Release(string owner) { if (OwnedBy(owner)) Clear(); }

        internal static void Clear()
        {
            for (int i = 0; i < _objs.Count; i++)
                if (_objs[i] != null) UnityEngine.Object.DestroyImmediate(_objs[i]);
            _objs.Clear();
            _owner = null;
        }

        /* Reuse the instances when only the SHAPE changed. Typing in a panel re-walks every
           frame, and tearing down plus re-instantiating a few hundred mesh floors per keystroke
           is most of what made a big run feel heavy. Same owner and same count = move them. */
        private static bool CanReuse(string owner, int count)
            => _owner == owner && _objs.Count == count && _host != null;

        // Ghost k: the reused instance moved to pos (null if it was torn down), or a new one.
        private static GameObject Ghost(int k, Vector3 pos, bool reuse, GameObject mesh, GameObject host)
        {
            if (reuse)
            {
                var o = _objs[k];
                if (o != null) o.transform.position = pos;
                return o;
            }
            var obj = UnityEngine.Object.Instantiate(mesh, pos, Quaternion.identity);
            obj.name = "SapphireGhost";
            obj.transform.parent = host.transform;
            _objs.Add(obj);
            return obj;
        }

        // Ghosts are positioned from the real tiles' transforms, so a level rebuild strands them.
        internal static void OnMakeLevel() { Clear(); }

        internal static void Dispose() { Clear(); if (_host != null) UnityEngine.Object.Destroy(_host); _host = null; }

        // The tile a run would be appended to, or -1.
        internal static int AnchorSeq(scnEditor ed)
        {
            try
            {
                var sel = ed != null ? ed.selectedFloors : null;
                if (sel != null && sel.Count > 0 && sel[sel.Count - 1] != null) return sel[sel.Count - 1].seqID;
            }
            catch { }
            return -1;
        }

        internal static void Show(string owner, scnEditor ed, int anchorSeq, IList<GhostStep> steps)
        {
            if (owner == null || ed == null || steps == null || steps.Count == 0 || anchorSeq < 0)
            { Clear(); return; }
            int count = 0;
            foreach (var st in steps) count += st.Mid ? 2 : 1;
            bool reuse = CanReuse(owner, count);
            if (!reuse) Clear();
            _owner = owner;
            try
            {
                var lm = ADOBase.lm;
                if (lm == null || lm.isOldLevel || lm.meshFloor == null) return;
                if (anchorSeq >= lm.listFloors.Count) return;
                var anchor = lm.listFloors[anchorSeq];
                if (anchor == null) return;

                float tile = scrController.instance.tileSize;
                if (_host == null) _host = GameObject.Find("SapphireGhosts") ?? new GameObject("SapphireGhosts");
                var host = _host;

                double dir = PseudoBuild.HeadingInto(anchorSeq);
                int localSign = anchor.isCCW ? -1 : 1;
                Vector3 pos = anchor.transform.position;
                var made = new List<scrFloor>();
                int k = 0;

                for (int i = 0; i < steps.Count; i++)
                {
                    /* PositionTrack's offset is in TILES, not world units — ApplyEventsToFloors
                       multiplies it by scrController.tileSize before adding (verified in the IL).
                       The preview was adding it raw, so separated circles previewed at the wrong
                       spacing and the ghosts disagreed with the placement. */
                    if (steps[i].Offset != Vector2.zero)
                        pos += new Vector3(steps[i].Offset.x, steps[i].Offset.y, 0f) * tile;
                    if (steps[i].Twirl) localSign = -localSign;
                    dir = (dir + localSign * (180.0 - steps[i].Angle)) % 360.0;
                    if (dir < 0) dir += 360.0;
                    // facing (clockwise degrees) -> world angle, MSM's conversion
                    double a = (-dir + 90.0) * Mathf.PI / 180.0;
                    Vector3 from = pos;
                    pos += scrMisc.getVectorFromAngle(a, tile);

                    var obj = Ghost(k++, pos, reuse, lm.meshFloor, host);
                    if (obj == null) { Clear(); return; }   // torn down under us
                    var f = obj.GetComponent<scrFloor>();
                    if (f == null) continue;
                    f.midSpin = false;
                    f.entryangle = (a + Mathf.PI) % (Mathf.PI * 2);
                    f.exitangle = a;                       // straight until the next one lands
                    if (made.Count > 0) { made[made.Count - 1].exitangle = a; made[made.Count - 1].nextfloor = f; }
                    made.Add(f);
                    if (!steps[i].Mid) continue;
                    /* A 999 after it (scrLevelMaker.InstantiateFloatFloors): this tile exits the way it
                       came in, a stub, and the next floor lies back on the tile before, its back toward
                       the stub. The heading carries straight through (PseudoBuild). */
                    f.midSpin = true;
                    f.exitangle = f.entryangle;
                    pos = from;
                    var mo = Ghost(k++, pos, reuse, lm.meshFloor, host);
                    if (mo == null) { Clear(); return; }
                    var m = mo.GetComponent<scrFloor>();
                    if (m == null) continue;
                    m.midSpin = false;
                    m.entryangle = a;
                    m.exitangle = (a + Mathf.PI) % (Mathf.PI * 2);
                    f.nextfloor = m;
                    made.Add(m);
                }

                foreach (var f in made)
                {
                    try
                    {
                        f.UpdateAngle();
                        if (f.floorRenderer != null) f.floorRenderer.color = new Color(0.55f, 0.75f, 1f, 0.45f);
                        if (f.editorNumText != null && f.editorNumText.letterText != null)
                            f.editorNumText.letterText.gameObject.SetActive(false);
                    }
                    catch { }
                }
            }
            catch (Exception ex) { SapphireLog.Log("GhostPreview: " + ex.Message); Clear(); }
        }
    }

    [HarmonyPatch(typeof(scrLevelMaker), "MakeLevel")]
    internal static class GhostPreviewMakeLevelPatch
    {
        private static void Postfix()
        {
            try { GhostPreview.OnMakeLevel(); }
            catch (Exception ex) { SapphireLog.Log("GhostPreview MakeLevel: " + ex.Message); }
        }
    }
}
