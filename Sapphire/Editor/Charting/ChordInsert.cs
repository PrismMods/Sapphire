using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ADOFAI;

namespace Sapphire
{
    /* The pseudo tool's Flip direction (grace) and Keep direction (stack) modes (math in ChordMath),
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
                if (plan[x + k] == ChordMath.Midspin) EditorToolbar.AppendMidspin(ed);
                else if (!EditorToolbar.AppendAbs(ed, plan[x + k])) { SapphireLog.Log("Chord: insert " + k + "/" + added + " refused"); return false; }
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
