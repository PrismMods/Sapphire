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

        /* Pseudo along a path (math in ChordMath.AlongPath): each tile becomes a pair that still turns
           like it, so a curve stays a curve. Up = the pseudo on the inside of the turn, down = the
           outside. The level's last tile works too: it carries on the turn
           before it and gets its pseudo after it. `speed` adds SetSpeeds so each pair lasts as long
           as the tile it replaced, and puts the speed back on the tile after each run. */
        internal static void Along(scnEditor ed, List<int> seqs, bool up, double g, bool speed)
        {
            if (ed == null || seqs == null) return;
            bool outside = !up;
            var m = new Dictionary<int, double>();   // tile → pair length / old sweep
            if (speed)
                foreach (int i in seqs)
                {
                    double[] p = ChordMath.PairAt(ed.levelData.angleData, i, g, outside);
                    double S = i >= 1 && i < ed.floors.Count ? ChordMath.Sweep(ed.levelData.angleData, i, ed.floors[i].isCCW) : double.NaN;
                    if (p != null && !double.IsNaN(S)) m[i] = (p[0] + p[1]) / S;   // the last tile has no beat to keep
                }
            Each(ed, seqs, (i, twirls) =>
            {
                var plan = new List<float>(ed.levelData.angleData);
                bool onTile = ChordMath.TwirlsTile(plan, i, ed.floors[i].isCCW, outside);
                if (ChordMath.AlongPath(plan, i, ed.floors[i].isCCW, g, outside) == null) return AlongWhy(plan, i, g, outside) ?? Why(ed, i);
                if (!Commit(ed, i, plan)) return Loc.T("the game refused the insert");
                if (onTile) TwirlAround(ed, i, i + 1, twirls); else TwirlAround(ed, i + 1, i + 2, twirls);
                if (m.TryGetValue(i, out double mi))
                {
                    Speed(ed, i, mi / (m.TryGetValue(i - 1, out double mp) ? mp : 1.0), mi);
                    if (!m.ContainsKey(i + 1) && i + 2 < ed.floors.Count) Speed(ed, i + 2, 1.0 / mi, 1.0);
                }
                return null;
            });
        }

        // Why tile i's pair doesn't fit (null: it has no turn at all, so Why says why).
        private static string AlongWhy(List<float> a, int i, double g, bool outside)
        {
            double t = Math.Abs(ChordMath.Turn(a, i));
            if (double.IsNaN(t)) return null;
            if (outside && g <= t + 1e-3)
                return string.Format(Loc.T("outside needs a pseudo angle over the tile's turn ({0}°)"), Deg(t));
            return Loc.T("the pseudo angle doesn't fit the tile's bend");
        }

        // The batch dialog's preview: the pair, when every selected tile turns alike, and the skips.
        internal static string AlongPreview(scnEditor ed, List<int> seqs, double g, bool up)
        {
            var a = ed.levelData.angleData;
            double[] first = null;
            bool same = true;
            int bad = 0;
            var why = new List<string>();
            foreach (int i in seqs)
            {
                double[] p = ChordMath.PairAt(a, i, g, !up);
                if (p == null)
                {
                    bad++;
                    string w = AlongWhy(a, i, g, !up) ?? Why(ed, i);
                    if (!why.Contains(w)) why.Add(w);
                }
                else if (first == null) first = p;
                else if (Math.Abs(p[0] - first[0]) > 1e-3 || Math.Abs(p[1] - first[1]) > 1e-3) same = false;
            }
            string s = first == null ? Loc.T("No selected tile can take this pair")
                : !same ? Loc.T("Pairs vary: the tiles bend differently")
                : string.Format(Loc.T("Each tile → {0}° + {1}° ({2} beat)"), Deg(first[0]), Deg(first[1]), Deg((first[0] + first[1]) / 180.0));
            return bad == 0 ? s : s + "\n" + string.Format(Loc.T("{0} tile(s) will be skipped: {1}"), bad, string.Join("; ", why));
        }

        /* Scales the speed from `floor` on, one SetSpeed per tile: a Multiplier there takes `rel` on
           top, a BPM one `abs` (it resets the speed, so only this tile's own factor counts), and a
           tile without one gets a Multiplier of `rel`. */
        private static void Speed(scnEditor ed, int floor, double rel, double abs)
        {
            var ev = ed.events.Find(e => e != null && e.floor == floor && e.eventType == LevelEventType.SetSpeed);
            bool bpm = false;
            if (ev != null) try { bpm = (SpeedType)ev["speedType"] == SpeedType.Bpm; } catch { }
            double f = bpm ? abs : rel;
            if (Math.Abs(f - 1.0) < 1e-6) return;
            string key = bpm ? "beatsPerMinute" : "bpmMultiplier";
            double cur = 1.0;
            if (ev == null)
            {
                ev = new LevelEvent(floor, LevelEventType.SetSpeed);
                ev["speedType"] = SpeedType.Multiplier;
                ed.events.Add(ev);
            }
            else try { cur = Convert.ToDouble(ev[key]); } catch { }
            if (!EditorQuickChart.SetNum(ev, key, cur * f)) SapphireLog.Log("Along: SetSpeed has no " + key);
            EditorQuickChart.Enable(ev, key);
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
