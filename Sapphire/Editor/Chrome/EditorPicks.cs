using System.Collections.Generic;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* Option/Alt-click pick set: tiles added or removed one at a time, like Ctrl+click elsewhere. The
       game's selection is one contiguous range, so picks live here, ringed. The first pick starts from
       the game's selection and clears it (an Alt+click on a selected tile would drag it). Sapphire's
       tile tools act on the picks (Targets / Around); the game's own keys keep its range. A plain
       click on the level or Escape drops them. Left-Alt is also free angle (EditorToolbar): an
       Alt+click on a tile is a pick, so free angle stands down for it (ClaimsClick); on empty space
       it still commits. */
    internal static class EditorPicks
    {
        private static readonly SortedSet<int> _picks = new SortedSet<int>();
        private static readonly TileRings _rings =
            new TileRings("SapphirePick", new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.9f));

        internal static int Count => _picks.Count;
        internal static bool Has(int seq) => _picks.Contains(seq);
        internal static List<int> All => new List<int>(_picks);
        internal static void Clear() => _picks.Clear();

        // The selection's midspins as the picks (a range can't skip the tiles between them).
        internal static void PickMidspins(scnEditor ed)
        {
            var mids = new List<int>();
            try { foreach (var f in ed.selectedFloors) if (f != null && f.midSpin) mids.Add(f.seqID); } catch { }
            if (mids.Count == 0) { try { ed.ShowNotification(Loc.T("No midspins in the selection")); } catch { } return; }
            _picks.Clear();
            foreach (int s in mids) _picks.Add(s);
            try { ed.DeselectFloors(); } catch { }
            try { ed.ShowNotification(string.Format(Loc.T("Picked {0} midspins"), mids.Count)); } catch { }
        }

        // The tiles a tool acts on: the picks when there are any, else the game's selection.
        internal static List<int> Targets(scnEditor ed)
        {
            if (_picks.Count > 0) return All;
            var l = new List<int>();
            try { foreach (var f in ed.selectedFloors) if (f != null) l.Add(f.seqID); } catch { }
            return l;
        }

        // The tiles a click on `seq` acts on: every pick when it is one, else just it.
        internal static List<int> Around(int seq) => _picks.Contains(seq) ? All : new List<int> { seq };

        private static int _claimFrame = -1;
        private static scrFloor _claimed;

        // The tile this frame's Alt+click picks, or null. The game's free-angle hook asks first, before
        // the click reaches the editor, so the answer is kept for the frame.
        internal static scrFloor ClaimsClick(scnEditor ed)
        {
            if (_claimFrame == Time.frameCount) return _claimed;
            _claimFrame = Time.frameCount;
            _claimed = null;
            try
            {
                if (ed != null && Input.GetMouseButtonDown(0) && Keybinds.AltHeld && !EditorToolbar.FreeAngleTool
                    && !ed.playMode && MainClass.EditorSuiteOn && !MultitrackSwap.Active && !EditorToolbar.PointerOverSapphireUI())
                    _claimed = EditorToolbar.FloorUnderCursor(ed);
            }
            catch { }
            return _claimed;
        }

        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool on = ed != null && !ed.playMode && MainClass.EditorSuiteOn && !MultitrackSwap.Active;
            if (!on) { _picks.Clear(); Draw(null); return; }
            int n = 0;
            try { n = ed.floors.Count; } catch { }
            _picks.RemoveWhere(s => s >= n);
            if (_picks.Count > 0 && UI.EscKey.Down(UI.EscKey.Layer.None)) _picks.Clear();
            if (Input.GetMouseButtonDown(0) && !EditorToolbar.PointerOverSapphireUI())
            {
                if (Keybinds.AltHeld)
                {
                    var f = ClaimsClick(ed);
                    if (f != null)
                    {
                        if (_picks.Count == 0)
                        {
                            foreach (int s in Targets(ed)) _picks.Add(s);
                            try { ed.DeselectFloors(); } catch { }
                        }
                        if (!_picks.Remove(f.seqID)) _picks.Add(f.seqID);
                    }
                }
                else _picks.Clear();
            }
            Draw(ed);
        }

        private static void Draw(scnEditor ed) => _rings.Draw(ed, _picks.Count > 0 ? _picks : null);

        internal static void Dispose()
        {
            _picks.Clear();
            _rings.Dispose();
        }
    }

    // A pooled ring over each listed tile, drawn above the level. Draw(null, …) hides them all.
    internal sealed class TileRings
    {
        private readonly List<SpriteRenderer> _rings = new List<SpriteRenderer>();
        private readonly string _name;
        private readonly Color _color;
        private static Sprite _sprite;

        internal TileRings(string name, Color color) { _name = name; _color = color; }

        internal void Draw(scnEditor ed, IEnumerable<int> seqs)
        {
            int i = 0;
            if (ed != null && seqs != null)
            {
                if (_sprite == null) _sprite = EditorMultitrack.RingSprite();
                foreach (int s in seqs)
                {
                    scrFloor f = null;
                    try { f = ed.floors[s]; } catch { }
                    if (f == null) continue;
                    if (i == _rings.Count)
                    {
                        var go = new GameObject(_name);
                        Object.DontDestroyOnLoad(go);
                        var sr = go.AddComponent<SpriteRenderer>();
                        sr.sprite = _sprite;
                        sr.sortingOrder = 32001;
                        sr.color = _color;
                        go.transform.localScale = Vector3.one * 1.5f;
                        _rings.Add(sr);
                    }
                    var r = _rings[i++];
                    if (!r.gameObject.activeSelf) r.gameObject.SetActive(true);
                    var p = f.transform.position;
                    r.transform.position = new Vector3(p.x, p.y, 0f);
                }
            }
            for (int k = i; k < _rings.Count; k++)
                if (_rings[k] != null && _rings[k].gameObject.activeSelf) _rings[k].gameObject.SetActive(false);
        }

        internal void Dispose()
        {
            foreach (var r in _rings) if (r != null) Object.Destroy(r.gameObject);
            _rings.Clear();
        }
    }
}
