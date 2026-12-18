using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ADOFAI;

namespace Sapphire
{
    /* The pseudo tool's Flip direction (grace), Keep direction (stack) and Along path modes (math in ChordMath),
       sized by its Keys and tap angle, on the side its Up/Down switch picks. The game's own insert
       adds the floors, so events and decorations shift the way they do for hand-placed tiles; then
       the whole angle list is written back from the computed copy. */
    internal static class ChordInsert
    {
        private static double Angle => EditorToolbar.PseudoTapAngle;
        private static int Keys => EditorToolbar.PseudoKeys;
        private static string Deg(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        internal const double BigSpeedChange = 1.5;   // a Twirl on a SetSpeed at least this steep gets a warning

        internal static string GraceLabel() => string.Format(Loc.T("Flip direction, {0} hits {1}° apart"), Keys, Deg(Angle));

        // Why a flip can't run with the current Keys/Angle at all (null = it can): only an even run
        // of hairpins turns the path round, and keys × angle must stay under a half turn.
        internal static string GraceRefusal()
        {
            if (Keys % 2 != 0) return Loc.T("Flip direction needs an even number of keys");
            if (Keys * Angle >= 180.0) return string.Format(Loc.T("Flip direction needs keys × angle under 180° (now {0}°)"), Deg(Keys * Angle));
            return null;
        }

        internal static string StackLabel() => string.Format(Loc.T("Keep direction, {0} hits {1}° apart"), Keys, Deg(Angle));

        // The grace's Twirl puts it on the other side and mirrors the rest of the chart, so no Twirl back.
        internal static void Grace(scnEditor ed, List<int> seqs, bool up)
        {
            string no = GraceRefusal();
            if (no != null) { Say(ed, no); return; }
            Each(ed, seqs, (i, twirls) =>
            {
                bool flip = WrongSide(ed, i, up);
                var plan = new List<float>(ed.levelData.angleData);
                if (!ChordMath.Grace(plan, i, ed.floors[i].isCCW, Keys, Angle, flip)) return Why(ed, i);
                if (!Commit(ed, i, plan)) return Loc.T("the game refused the insert");
                if (flip) ToggleTwirl(ed, i, twirls);
                return null;
            });
        }

        // The other side = the stack mirrored, a Twirl on its tile and one on the tile after it.
        internal static void Stack(scnEditor ed, List<int> seqs, bool up)
            => Each(ed, seqs, (i, twirls) =>
            {
                var plan = new List<float>(ed.levelData.angleData);
                bool mirror = WrongSide(ed, i, up) && ChordMath.Straight(plan, i);
                int before = plan.Count;
                if (!ChordMath.Stack(plan, i, ed.floors[i].isCCW != mirror, Keys, Angle)) return Why(ed, i);
                if (!Commit(ed, i, plan)) return Loc.T("the game refused the insert");
                if (mirror) TwirlAround(ed, i, i + plan.Count - before + 1, twirls);
                return null;
            });

        /* Pseudo along a path (math in ChordMath.AlongRun): each picked tile of sweep S becomes
           [g, S − g], so every tile keeps its time and its pseudo lands g after it. Consecutive picked
           tiles form a run; Twirls on a run's tiles are replaced by the layout's (`first` on its first
           tile), the tiles after it turn with it, and a Twirl on the tile after it puts its spin back,
           so the rest of the level keeps its timing too. */
        internal static void Along(scnEditor ed, List<int> seqs, double g, ChordMath.AlongTwirls layout, bool first)
        {
            if (ed == null || seqs == null || seqs.Count == 0) return;
            if (ed.lockPathEditing || ADOBase.lm.isOldLevel) { Say(ed, Loc.T("Needs a modern (mesh-floor) level with path editing on")); return; }
            var why = new List<string>();
            var runs = AlongRuns(ed, seqs, g, why);
            var want = new List<double[]>();   // per run, its tiles' sweeps: read back after the rebuild
            var twirls = new List<LevelEvent>();
            int done = 0;
            if (runs.Count > 0)
                using (new SaveStateScope(ed))
                {
                    for (int r = runs.Count - 1; r >= 0; r--)   // high to low: an insert shifts only what is above it
                    {
                        int i0 = runs[r][0], i1 = runs[r][1], n = i1 - i0 + 1;
                        var sw = new double[n];
                        for (int k = 0; k < n; k++) sw[k] = ChordMath.Sweep(ed.levelData.angleData, i0 + k, ed.floors[i0 + k].isCCW);
                        want.Insert(0, sw);
                        bool ccwOld = ed.floors[i1].isCCW;
                        var plan = new List<float>(ed.levelData.angleData);
                        bool ccwOut = ChordMath.AlongRun(plan, i0, i1, sw, ed.floors[i0 - 1].isCCW, g, layout, first, out bool[] tw);
                        ed.events.RemoveAll(e => e != null && e.eventType == LevelEventType.Twirl && e.floor >= i0 && e.floor <= i1);
                        if (!InsertAfterEach(ed, i0, i1, plan))
                        {
                            string no = Loc.T("the game refused the insert");
                            if (!why.Contains(no)) why.Add(no);
                            break;
                        }
                        for (int k = 0; k < tw.Length; k++) if (tw[k]) ToggleTwirl(ed, i0 + k, twirls);
                        if (ccwOut != ccwOld && i1 + n + 1 < ed.floors.Count) ToggleTwirl(ed, i1 + n + 1, twirls);
                        done += n;
                    }
                    ed.RemakePath(true, true);
                    if (want.Count == runs.Count) CheckTiming(ed, runs, want, g);
                    try { ed.DeselectFloors(); ed.SelectFloor(ed.floors[runs[0][0]], false); } catch { }
                }
            var say = new List<string>();
            int skipped = seqs.Distinct().Count() - done;
            if (skipped > 0) say.Add(string.Format(Loc.T("{0} tile(s) skipped: {1}"), skipped, string.Join("; ", why)));
            string warn = SpeedTwirlWarning(ed, twirls);
            if (warn != null) say.Add(warn);
            if (say.Count > 0) Say(ed, string.Join("\n", say));
        }

        // The picked tiles that can take a pseudo g after them, as consecutive runs [first, last], low to high.
        private static List<int[]> AlongRuns(scnEditor ed, List<int> seqs, double g, List<string> why)
        {
            var ok = new List<int>();
            foreach (int i in seqs.Distinct().OrderBy(x => x))
            {
                string no = AlongWhy(ed, i, g);
                if (no == null) ok.Add(i);
                else if (why != null && !why.Contains(no)) why.Add(no);
            }
            var runs = new List<int[]>();
            for (int k = 0; k < ok.Count;)
            {
                int j = k;
                while (j + 1 < ok.Count && ok[j + 1] == ok[j] + 1) j++;
                runs.Add(new[] { ok[k], ok[j] });
                k = j + 1;
            }
            return runs;
        }

        /* After the rebuild, every pair must read g + (S − g) in the game's own floors; a miss means
           the spin model and the game disagree, so it is logged with the floor numbers. */
        private static void CheckTiming(scnEditor ed, List<int[]> runs, List<double[]> want, double g)
        {
            var a = ed.levelData.angleData;
            int shift = 0, bad = 0;
            for (int r = 0; r < runs.Count; r++)
            {
                int i0 = runs[r][0] + shift, n = runs[r][1] - runs[r][0] + 1;
                for (int k = 0; k < n; k++)
                {
                    int t = i0 + 2 * k;
                    if (t + 1 >= ed.floors.Count) break;
                    double s0 = ChordMath.Sweep(a, t, ed.floors[t].isCCW), s1 = ChordMath.Sweep(a, t + 1, ed.floors[t + 1].isCCW);
                    if (Math.Abs(s0 - g) > 0.01 || Math.Abs(s0 + s1 - want[r][k]) > 0.01)
                    {
                        bad++;
                        SapphireLog.Log("Along: floor " + t + " reads " + Deg(s0) + " + " + Deg(s1) + ", want " + Deg(g) + " + " + Deg(want[r][k] - g));
                    }
                }
                shift += n;
            }
            if (bad == 0) SapphireLog.Debug("Along: timing checked on " + shift + " tile(s)");
        }

        /* The ghost walk of what Along would make: from the first run's first tile through the last
           run and Tail tiles after it, as (sweep, Twirl-before) steps for GhostPreview, whose anchor
           is that first tile. Tiles between and after runs keep their sweep and spin. Null when
           nothing applies or the walk would pass a midspin first. */
        internal const int Tail = 6;
        internal static List<GhostStep> AlongGhost(scnEditor ed, List<int> seqs, double g, ChordMath.AlongTwirls layout, bool first, out int anchor)
        {
            anchor = -1;
            var runs = AlongRuns(ed, seqs, g, null);
            if (runs.Count == 0) return null;
            var a = ed.levelData.angleData;
            int i0 = runs[0][0], end = Math.Min(runs[runs.Count - 1][1] + Tail, Math.Min(a.Count, ed.floors.Count) - 1);
            var picked = new HashSet<int>();
            foreach (var r in runs) for (int i = r[0]; i <= r[1]; i++) picked.Add(i);
            bool onTile = layout == ChordMath.AlongTwirls.All || layout == ChordMath.AlongTwirls.Tiles;
            bool onPseudo = layout == ChordMath.AlongTwirls.All || layout == ChordMath.AlongTwirls.Pseudos;
            bool spin = ed.floors[i0 - 1].isCCW, shown = ed.floors[i0].isCCW;   // GhostPreview starts on the anchor's own spin
            var steps = new List<GhostStep>();
            for (int j = i0; j <= end && steps.Count < 200; j++)
            {
                double S = ChordMath.Sweep(a, j, ed.floors[j].isCCW);
                if (double.IsNaN(S)) break;
                if (picked.Contains(j))
                {
                    spin ^= !picked.Contains(j - 1) ? first : onTile;
                    steps.Add(new GhostStep(g, spin != shown)); shown = spin;
                    spin ^= onPseudo;
                    steps.Add(new GhostStep(S - g, spin != shown)); shown = spin;
                }
                else
                {
                    spin = ed.floors[j].isCCW;   // the tiles around keep their own spin
                    steps.Add(new GhostStep(S, spin != shown)); shown = spin;
                }
            }
            if (steps.Count == 0) return null;
            anchor = i0;
            return steps;
        }

        // One new tile after each of i0..i1 (high to low), then the whole angle list from `plan`.
        private static bool InsertAfterEach(scnEditor ed, int i0, int i1, List<float> plan)
        {
            for (int k = i1; k >= i0; k--)
            {
                try { ed.DeselectFloors(); } catch { }
                ed.SelectFloor(ed.floors[k], false);
                if (!EditorToolbar.AppendAbs(ed, ed.levelData.angleData[k])) { SapphireLog.Log("Along: insert after " + k + " refused"); return false; }
            }
            var angles = ed.levelData.angleData;
            if (angles.Count != plan.Count) { SapphireLog.Log("Along: " + angles.Count + " angles after insert, planned " + plan.Count); return false; }
            for (int k = 0; k < plan.Count; k++) angles[k] = plan[k];
            return true;
        }

        // Why tile i can't take a pseudo g after it (null: it can).
        private static string AlongWhy(scnEditor ed, int i, double g)
        {
            var a = ed.levelData.angleData;
            if (i < 1 || i >= a.Count || i >= ed.floors.Count || a[i] == ChordMath.Midspin || a[i - 1] == ChordMath.Midspin) return Why(ed, i);
            double S = ChordMath.Sweep(a, i, ed.floors[i].isCCW);
            if (!(g > 1e-3 && g < S - 1e-3)) return string.Format(Loc.T("the pseudo angle must be under the tile's sweep ({0}°)"), Deg(S));
            return null;
        }

        // The batch dialog's preview: the pair, when every selected tile sweeps alike, and the skips.
        internal static string AlongPreview(scnEditor ed, List<int> seqs, double g)
        {
            var a = ed.levelData.angleData;
            double first = double.NaN;
            bool same = true;
            int bad = 0;
            var why = new List<string>();
            foreach (int i in seqs)
            {
                string w = AlongWhy(ed, i, g);
                if (w != null) { bad++; if (!why.Contains(w)) why.Add(w); continue; }
                double S = ChordMath.Sweep(a, i, ed.floors[i].isCCW);
                if (double.IsNaN(first)) first = S;
                else if (Math.Abs(S - first) > 1e-3) same = false;
            }
            string s = double.IsNaN(first) ? Loc.T("No selected tile can take this pair")
                : same ? string.Format(Loc.T("Each tile → {0}° + {1}°"), Deg(g), Deg(first - g))
                : string.Format(Loc.T("Each tile → {0}° + the rest of its sweep"), Deg(g));
            return bad == 0 ? s : s + "\n" + string.Format(Loc.T("{0} tile(s) will be skipped: {1}"), bad, string.Join("; ", why));
        }

        /* Why tile i can't be split (the math leaves the list untouched when it refuses). Tile 0 is
           the start tile: never pressed, and the game gives it a fixed entry plus the countdown
           (scrLevelMaker.CalculateFloorAngleLengths), so it has no beat of its own. */
        private static string Why(scnEditor ed, int i)
        {
            var a = ed.levelData.angleData;
            if (i < 1) return Loc.T("tile 0 is the start tile, which is never pressed");
            if (i >= a.Count) return Loc.T("the last tile has no sweep to split");
            if (a[i] == ChordMath.Midspin || a[i - 1] == ChordMath.Midspin) return Loc.T("a midspin, or the tile right after one");
            return Loc.T("its sweep is not wider than all the gaps");
        }

        internal static bool WrongSide(scnEditor ed, int i, bool up)
        {
            var a = ed.levelData.angleData;
            double travel = i >= 1 && i - 1 < a.Count && a[i - 1] != ChordMath.Midspin ? a[i - 1] : 0.0;
            return ChordMath.WrongSide(travel, ed.floors[i].isCCW, up);
        }

        // Twirl on a mirrored pseudo's first tile and back on the tile after it (if there is one).
        internal static void TwirlAround(scnEditor ed, int first, int after, List<LevelEvent> twirls)
        {
            ToggleTwirl(ed, first, twirls);
            if (after < ed.floors.Count) ToggleTwirl(ed, after, twirls);
        }

        /* A Twirl already there comes off instead: two would cancel out. Added ones are kept as
           events, not floor numbers, because a later insert lower down shifts their floor. */
        private static void ToggleTwirl(scnEditor ed, int floor, List<LevelEvent> twirls)
        {
            var tw = ed.events.Find(e => e != null && e.floor == floor && e.eventType == LevelEventType.Twirl);
            if (tw != null) { ed.events.Remove(tw); twirls.Remove(tw); return; }
            tw = new LevelEvent(floor, LevelEventType.Twirl);
            ed.events.Add(tw);
            twirls.Add(tw);
        }

        /* A Twirl on the same tile as a steep SetSpeed is hard to read. Call after the rebuild (floor
           speeds come from it); null when every added Twirl is clear. */
        internal static string SpeedTwirlWarning(scnEditor ed, List<LevelEvent> twirls)
        {
            var bad = new List<string>();
            foreach (int f in twirls.Where(t => ed.events.Contains(t)).Select(t => t.floor).Distinct().OrderBy(x => x))
            {
                if (f < 1 || f >= ed.floors.Count) continue;
                if (!ed.events.Exists(e => e != null && e.floor == f && e.eventType == LevelEventType.SetSpeed)) continue;
                double prev = ed.floors[f - 1].speed, cur = ed.floors[f].speed;
                if (prev > 0.0 && cur > 0.0 && Math.Max(cur / prev, prev / cur) >= BigSpeedChange)
                    bad.Add(f + " (×" + Deg(cur / prev) + ")");
            }
            return bad.Count == 0 ? null : string.Format(Loc.T("Twirl added on a big speed change: tile {0}"), string.Join(", ", bad));
        }

        // High→low, so an insert never shifts a tile still to do; one undo step, one rebuild.
        // `one` returns null when the tile was done, else why it was skipped.
        private static void Each(scnEditor ed, List<int> seqs, Func<int, List<LevelEvent>, string> one)
        {
            if (ed == null || seqs == null || seqs.Count == 0) return;
            if (ed.lockPathEditing || ADOBase.lm.isOldLevel) { Say(ed, Loc.T("Needs a modern (mesh-floor) level with path editing on")); return; }
            var order = seqs.Distinct().OrderByDescending(x => x).ToList();
            var twirls = new List<LevelEvent>();
            var why = new List<string>();
            int done = 0;
            using (new SaveStateScope(ed))
            {
                foreach (int i in order)
                {
                    string no = i < 1 || i >= ed.floors.Count ? Why(ed, i) : one(i, twirls);
                    if (no == null) done++;
                    else if (!why.Contains(no)) why.Add(no);
                }
                ed.RemakePath(true, true);
                try { ed.DeselectFloors(); ed.SelectFloor(ed.floors[order[order.Count - 1]], false); } catch { }
            }
            var say = new List<string>();
            if (done < order.Count) say.Add(string.Format(Loc.T("{0} tile(s) skipped: {1}"), order.Count - done, string.Join("; ", why)));
            string warn = SpeedTwirlWarning(ed, twirls);
            if (warn != null) say.Add(warn);
            if (say.Count > 0) Say(ed, string.Join("\n", say));
        }

        // plan = the level's angles with floors inserted right after floor x; the game inserts that
        // many (placeholders it may nudge), then every angle is overwritten from the plan.
        private static bool Commit(scnEditor ed, int x, List<float> plan)
        {
            var angles = ed.levelData.angleData;
            int added = plan.Count - angles.Count;
            if (added < 1) return false;
            try { ed.DeselectFloors(); } catch { }
            ed.SelectFloor(ed.floors[x], false);
            for (int k = 1; k <= added; k++)
            {
                int at = Math.Min(x + k, plan.Count - 1);   // past the last tile the new angle is its own exit
                if (plan[at] == ChordMath.Midspin) EditorToolbar.AppendMidspin(ed);
                else if (!EditorToolbar.AppendAbs(ed, plan[at])) { SapphireLog.Log("Chord: insert " + k + "/" + added + " refused"); return false; }
            }
            angles = ed.levelData.angleData;
            if (angles.Count != plan.Count) { SapphireLog.Log("Chord: " + angles.Count + " angles after insert, planned " + plan.Count); return false; }
            for (int k = 0; k < plan.Count; k++) angles[k] = plan[k];
            return true;
        }

        internal static void Say(scnEditor ed, string msg)
        {
            SapphireLog.Log("Chord: " + msg);
            try { ed.ShowNotification(msg, null, 3f); } catch { }
        }
    }
}
