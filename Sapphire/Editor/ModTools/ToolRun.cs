using System;
using System.Collections.Generic;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* Shared apply path for the ModTools windows (Track Tools, Deco Tools, Magic Shape): one save
       state, a before/after count for the result line, and Try — apply, play from the range's
       first tile, undo once the editor is back in edit mode.
       Landmine: SwitchToEditMode (and SelectFloor, unless UndoSkipSelection is on) push their own
       undo state (a copy of the already-applied level), so one Undo after a Try restores the
       applied level again. Try
       keeps the state its own apply pushed (by reference) and undoes until that one is gone. */
    internal static class ToolRun
    {
        private struct Snap { public int Events, Decos; public List<float> Angles; }

        private static Snap Take(scnEditor ed)
        {
            var s = new Snap();
            try { s.Events = ed.events.Count; } catch { }
            try { s.Decos = ed.decorations.Count; } catch { }
            try { s.Angles = new List<float>(ed.levelData.angleData); } catch { s.Angles = new List<float>(); }
            return s;
        }

        private static scnEditor.LevelState LastUndo(scnEditor ed)
            => ed.undoStates != null && ed.undoStates.Count > 0 ? ed.undoStates[ed.undoStates.Count - 1] : null;

        /* body returns null on success, or a message to show as-is (nothing to try). Returns the
           status line. Always the default SaveStateScope: dataHasChanged=false would push a
           selection-only LevelState (data null), so Undo, and Try's revert, keeps the edit. */
        internal static string Apply(string label, int from, int to, Func<string> body, bool tryIt,
            Action<string> status)
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return "";
            var before = Take(ed);
            var lastBefore = LastUndo(ed);
            scnEditor.LevelState pre = null;
            string msg;
            try
            {
                using (new SaveStateScope(ed))
                {
                    var last = LastUndo(ed);
                    if (last != lastBefore) pre = last;   // the scope's ctor pushed the pre-apply state
                    msg = body();
                }
            }
            catch (Exception ex)
            {
                SapphireLog.Log("ModTools " + label + ": " + ex);
                msg = string.Format(Loc.T("{0} failed — see log"), label);
            }
            if (msg != null)
            {
                // nothing applied: roll back a half-done body and leave no empty undo step
                if (pre != null && LastUndo(ed) == pre)
                {
                    int redo0 = ed.redoStates.Count;
                    try { ed.Undo(); } catch (Exception ex) { SapphireLog.Log("ModTools " + label + ": revert failed: " + ex); }
                    if (ed.redoStates.Count > redo0) ed.redoStates.RemoveRange(redo0, ed.redoStates.Count - redo0);
                }
                return msg;
            }
            if (tryIt)
            {
                if (pre == null) return Loc.T("Can't try this one — use Apply");
                StartTry(ed, from, pre, status);
                return Loc.T("Trying — stop playing to undo");
            }
            return Describe(before, Take(ed), from, to);
        }

        private static string Describe(Snap a, Snap b, int from, int to)
        {
            var parts = new List<string>();
            Count(parts, b.Events - a.Events, "{0} events added", "{0} events removed");
            Count(parts, b.Decos - a.Decos, "{0} decorations added", "{0} decorations removed");
            Count(parts, b.Angles.Count - a.Angles.Count, "{0} tiles added", "{0} tiles removed");
            if (a.Angles.Count == b.Angles.Count)   // inserted tiles shift every later angle
            {
                int changed = 0;
                for (int i = 0; i < a.Angles.Count; i++)
                    if (Mathf.Abs(a.Angles[i] - b.Angles[i]) > 1e-4f) changed++;
                if (changed > 0) parts.Add(string.Format(Loc.T("{0} tile angles changed"), changed));
            }
            string what = parts.Count > 0 ? string.Join(" · ", parts.ToArray()) : Loc.T("Applied");
            string where = from == to ? string.Format(Loc.T("tile {0}"), from)
                                      : string.Format(Loc.T("tiles {0}–{1}"), Math.Min(from, to), Math.Max(from, to));
            return string.Format(Loc.T("{0} on {1} · Ctrl+Z undoes"), what, where);
        }

        private static void Count(List<string> parts, int d, string added, string removed)
        {
            if (d > 0) parts.Add(string.Format(Loc.T(added), d));
            else if (d < 0) parts.Add(string.Format(Loc.T(removed), -d));
        }

        // ── Try ──────────────────────────────────────────────────────────────

        private static scnEditor.LevelState _tryPre;
        private static Action<string> _tryStatus;
        private static bool _trySawPlay;
        private static float _tryAt;
        private static int _tryEditFrame;   // first frame back in edit mode (Tick runs 3× a frame)

        internal static bool Trying => _tryPre != null;

        private static void StartTry(scnEditor ed, int from, scnEditor.LevelState pre, Action<string> status)
        {
            _tryPre = pre; _tryStatus = status; _trySawPlay = false; _tryAt = Time.realtimeSinceStartup;
            _tryEditFrame = -1;
            try
            {
                int f = Mathf.Clamp(from, 0, ed.floors.Count - 1);
                ed.DeselectFloors(true);
                ed.SelectFloor(ed.floors[f], false);
                ed.Play();
            }
            catch (Exception ex) { SapphireLog.Log("ModTools try: play failed: " + ex); _trySawPlay = true; }
        }

        // Called first in every ModTools window's Tick (each runs every frame, open or not).
        internal static void Tick()
        {
            if (_tryPre == null) return;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) { _tryPre = null; _tryStatus = null; return; }
            bool playing = false;
            try { playing = ed.playMode; } catch { }
            if (playing) { _trySawPlay = true; _tryEditFrame = -1; return; }
            // Play may take a few frames to unpause; undo only after it ran (or never started).
            if (!_trySawPlay && Time.realtimeSinceStartup - _tryAt < 3f) return;
            if (_tryEditFrame < 0) _tryEditFrame = Time.frameCount;
            if (Time.frameCount - _tryEditFrame < 2) return;   // let SwitchToEditMode finish settling

            var pre = _tryPre; var status = _tryStatus;
            _tryPre = null; _tryStatus = null;
            string msg = Loc.T("Couldn't undo the try — press Ctrl+Z");
            int steps = 0, depth = ed.undoStates.IndexOf(pre), states = ed.undoStates.Count;
            try
            {
                // Undo pushes the current state first, so at the 100-state cap it evicts the
                // oldest and indices shift: track `pre` by reference, stop once it was restored.
                int redo0 = ed.redoStates.Count;
                while (ed.undoStates.Contains(pre))
                {
                    bool restoring = LastUndo(ed) == pre;
                    int c = ed.undoStates.Count;
                    ed.Undo();
                    steps++;
                    if (restoring) { msg = Loc.T("Try undone"); break; }
                    if (ed.undoStates.Count >= c) break;   // Undo refused (changingState)
                }
                // the steps Try undid must not come back on redo
                if (ed.redoStates.Count > redo0) ed.redoStates.RemoveRange(redo0, ed.redoStates.Count - redo0);
            }
            catch (Exception ex) { SapphireLog.Log("ModTools try: undo failed: " + ex); }
            // one line per Try so a "didn't undo" report carries the evidence
            SapphireLog.Debug("ModTools try: pre at " + depth + "/" + states + ", " + steps
                + " undo step(s), changingState " + ed.changingState + " -> " + msg);
            status?.Invoke(msg);
        }

        // ── selection follow ─────────────────────────────────────────────────

        /* Poll once a frame; true when the editor selection changed to a non-empty one. Ranges take
           it only when min != max (a single tile — e.g. the one Try selects — leaves them alone). */
        internal sealed class SelWatch
        {
            private int _min = -1, _max = -1, _count = -1;

            internal void Reset() { _min = _max = _count = -1; }

            internal bool Poll(out int min, out int max)
            {
                int count = 0;
                try { var ed = scnEditor.instance; if (ed != null && ed.selectedFloors != null) count = ed.selectedFloors.Count; } catch { }
                // destroyed floors (a remade path) read as Unity-null: treat as no selection
                if (count == 0 || !PanelKit.SelectionRange(out min, out max)) { min = max = -1; _count = 0; return false; }
                if (count == _count && min == _min && max == _max) return false;
                _count = count; _min = min; _max = max;
                return true;
            }
        }
    }
}
