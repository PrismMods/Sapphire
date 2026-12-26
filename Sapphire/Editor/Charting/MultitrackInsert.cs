using System;
using System.Collections.Generic;

namespace Sapphire
{
    // One main-track floor as the game reports it. Facing = its angleData value (exit, anticlockwise
    // from +x); Tail = the back it was entered from; Ccw = its spin, twirls applied.
    internal sealed class MainTile
    {
        public double Facing, Tail;
        public bool Ccw;
        public double Sec, Spb;
        public bool Hold;
        public double HoldEndSec;
        public int HoldTurns;
        public bool Midspin, Pause, FreeRoam;
    }

    internal enum InsertKind { Split, Chord, InHold, Skipped }

    // A tile edit (Facings replaces the tile's one facing) or, with Facings null, one hit that was
    // not inserted.
    internal sealed class InsertOp
    {
        public int Tile;
        public double Sec;
        public InsertKind Kind;
        public double[] Facings;
        public double OrigFacing;
        public int Hits, Chords;
        public int[] Turns;
        public double[] Cuts;   // a hold: degrees of its sweep at each hit
        public int Tight;
        public int Fingers;   // a hold started as this many keys, all of them to stay down (HoldLock)
    }

    // What an insert leaves on its head floor, to undo it: the tile's own facing and how many
    // floors were added after it.
    internal sealed class InsertMarker
    {
        public int Head;
        public double Orig;
        public int Added;
        public int Group = 1;                      // midspins per hit: 1 split/chord, 3 in a hold
        public int HoldTurns = -1, HoldDist = -1;  // the head's Hold before the insert
        public int Fingers;                        // keys the hold starts with and keeps down (fg=)
        public int Radius;                         // 1: a ScaleRadius 0 on the head; 2: and one restoring it on the next tile
        public double ShiftX = double.NaN, ShiftY; // the PositionTrack that undoes radius 0's shortfall
        public bool ShiftOnHead;                   // on the head (mvh=); older inserts put it on the next tile (mv=)
        public bool Stick;                         // a stickToFloors PositionTrack on the next tile (stk=1)
        public bool HideBack;                      // a Hide on the next tile putting the level's back (hid=1)
        public bool ColorBack;                     // a ColorTrack on the next tile putting the track colour back (col=1)
    }

    /* Hidden hits on the main track that move no visible tile and no main hit. A hit at fraction f
       of tile i's sweep: tile i's facing becomes the planet's heading at f, then a 999 (the stub
       is the extra press), then the tile's own facing again, which the stub's pivot-back puts at
       the tile's place, entered from the stub. A midspin keeps the spin, so the rest of the sweep
       runs on in the old direction and every later tile keeps place and time; a Twirl there would
       reverse it (game floor timing, 2026-11-30).
       More hits in one tile repeat [heading, 999]. A chord (a hit on a main hit) is the same split
       0.5° into the tile, the survey's construction. */
    internal static class MultitrackInsert
    {
        internal const double Tap = 0.5;   // degrees between presses that share an instant

        /* The floors a split hides with a clear ColorTrack: its head and pieces, all but a chord's last
           piece (that main hit itself). Three or more carry one ColorTrack from the head and get the
           colour back on `back`: the chord's last piece, else the next main tile (-1: the track ends).
           Fewer: one just-this-tile ColorTrack each (back -1). Returns how many floors hide. */
        internal static int ClearRun(int head, int n, bool chord, int after, out int back)
        {
            int len = chord ? n - 1 : n;
            back = len < 3 ? -1 : chord ? head + n - 1 : after;
            return len;
        }

        // The planet's whole turn on the tile, a hold's extra turns included.
        internal static double Sweep(MainTile t) =>
            Turn(t.Tail, t.Facing, t.Ccw) + (t.Hold ? 360 * Math.Max(0, t.HoldTurns) : 0);

        // Degrees from one direction to the next in the spin's sense, in (0, 360].
        internal static double Turn(double from, double to, bool ccw)
        {
            double s = ccw ? MultitrackLayout.Norm(to - from) : MultitrackLayout.Norm(from - to);
            return s < 1e-6 || 360 - s < 1e-6 ? 360 : s;
        }

        /* A Hold pushes the next tile (2·turns+1)·distanceMultiplier% of a tile along its exit, except
           a full-turn hold (none). Only the last piece of a split hold leaves along the tile's facing,
           so it carries the whole hold's push. */
        internal static int LastPieceDistance(int mult, int turns, int lastTurns, bool fullTurn) =>
            fullTurn ? 0 : (int)Math.Round(mult * (2.0 * turns + 1) / (2.0 * lastTurns + 1), MidpointRounding.AwayFromZero);

        // A track's end tile landing on a main hit is that hit, not a second press.
        internal static void DropEndOnMain(List<double> hits, IList<MainTile> main, double eps = 0.005)
        {
            if (hits.Count == 0) return;
            double h = hits[hits.Count - 1];
            foreach (var t in main)
                if (Math.Abs(t.Sec - h) <= eps) { hits.RemoveAt(hits.Count - 1); return; }
        }

        // The holds these hits tap, each to be started with n fingers (the most any track asks for).
        internal static void HoldFingers(IList<MainTile> main, IList<double> hits, int n, IDictionary<int, int> fingers, double eps = 0.005)
        {
            if (n < 2) return;
            for (int k = 0; k + 1 < main.Count; k++)
            {
                if (!main[k].Hold) continue;
                foreach (double h in hits)
                {
                    if (h < main[k].Sec - eps || h >= main[k + 1].Sec - eps) continue;
                    int was;
                    fingers[k] = fingers.TryGetValue(k, out was) ? Math.Max(was, n) : n;
                    break;
                }
            }
        }

        /* fingers[hold tile] = n: the hold starts as an n-key chord. Its n - 1 extra presses split the end
           of the tile before, so the hold's own press comes last: the game holds only the keys pressed
           in the frame that press lands. */
        internal static List<InsertOp> Plan(IList<MainTile> main, IList<double> hitSecs, double chordEps = 0.005,
                                            InsertKind holdKind = InsertKind.Skipped, IDictionary<int, int> fingers = null)
        {
            var ops = new List<InsertOp>();
            var perTile = new SortedDictionary<int, List<KeyValuePair<double, bool>>>(); // tile → (fraction, chord)
            var firstSec = new Dictionary<int, double>();
            int n = main.Count;
            var hits = new List<double>(hitSecs);
            hits.Sort();
            foreach (double h in hits)
            {
                int i = -1;
                for (int k = 0; k < n; k++) if (main[k].Sec <= h + 1e-9) i = k; else break;
                int tile; bool chord;
                if (i > 0 && h - main[i].Sec <= chordEps) { tile = i; chord = true; }
                else if (i + 1 < n && main[i + 1].Sec - h <= chordEps) { tile = i + 1; chord = true; }
                else { tile = i; chord = false; }

                InsertKind why = InsertKind.Split;
                if (tile <= 0 && chord || tile < 0 || tile >= n - 1) why = InsertKind.Skipped;      // before the level or past its end
                else if (main[tile].Midspin || chord && main[tile - 1].Midspin) why = InsertKind.Skipped;
                else if (main[tile].Pause || main[tile].FreeRoam) why = InsertKind.Skipped;
                else if (main[tile].Hold) why = holdKind;
                if (why == InsertKind.Skipped)
                {
                    ops.Add(new InsertOp { Tile = Math.Max(0, tile), Sec = h, Kind = why });
                    continue;
                }
                double sweep = Sweep(main[tile]);
                double f = chord ? Tap / sweep : (h - main[tile].Sec) / (main[tile + 1].Sec - main[tile].Sec);
                if (!perTile.TryGetValue(tile, out var list)) { perTile[tile] = list = new List<KeyValuePair<double, bool>>(); firstSec[tile] = h; }
                list.Add(new KeyValuePair<double, bool>(f, chord));
            }

            if (fingers != null)
                foreach (var kv in fingers)
                {
                    int p = kv.Key - 1;
                    bool room = p > 0 && !main[p].Hold && !main[p].Midspin && !main[p].Pause && !main[p].FreeRoam;
                    List<KeyValuePair<double, bool>> list = null;
                    if (room && !perTile.TryGetValue(p, out list))
                    { perTile[p] = list = new List<KeyValuePair<double, bool>>(); firstSec[p] = main[kv.Key].Sec; }
                    for (int k = kv.Value - 1; k > 0; k--)
                        if (room) list.Add(new KeyValuePair<double, bool>(1 - k * Tap / Sweep(main[p]), false));
                        else ops.Add(new InsertOp { Tile = Math.Max(0, p), Sec = main[kv.Key].Sec, Kind = InsertKind.Skipped });
                    if (room) list.Sort((a, b) => a.Key.CompareTo(b.Key));
                }

            foreach (var kv in perTile)
            {
                if (main[kv.Key].Hold) { PlanHold(main, kv.Key, kv.Value, firstSec[kv.Key], ops); continue; }
                var t = main[kv.Key];
                double sweep = Sweep(t), gap = Tap / sweep, s = t.Ccw ? 1 : -1;
                var fac = new List<double>();
                double last = 0;
                int hitsIn = 0, chords = 0;
                foreach (var hit in kv.Value)
                {
                    double f = Math.Max(hit.Key, last + gap);   // presses at one instant: 0.5° apart
                    if (f > 1 - gap + 1e-9)                     // no room before the next tile's hit
                    {
                        ops.Add(new InsertOp { Tile = kv.Key, Sec = firstSec[kv.Key], Kind = InsertKind.Skipped });
                        continue;
                    }
                    fac.Add(MultitrackLayout.Norm(t.Tail + s * f * sweep));
                    fac.Add(MultitrackLayout.MidspinAngle);
                    last = f; hitsIn++;
                    if (hit.Value) chords++;
                }
                if (hitsIn == 0) continue;
                fac.Add(t.Facing);
                ops.Add(new InsertOp
                {
                    Tile = kv.Key, Sec = firstSec[kv.Key], Kind = chords == hitsIn ? InsertKind.Chord : InsertKind.Split,
                    Facings = fac.ToArray(), OrigFacing = t.Facing, Hits = hitsIn, Chords = chords,
                });
            }
            // Only a whole chord is locked: a press skipped before the hold was never asked for.
            if (fingers != null)
                foreach (var o in ops)
                    if (o.Kind == InsertKind.InHold && fingers.TryGetValue(o.Tile, out int want)
                        && !ops.Exists(x => x.Facings == null && x.Tile == Math.Max(0, o.Tile - 1))) o.Fingers = want;
            ops.Sort((a, b) => a.Tile.CompareTo(b.Tile));
            return ops;
        }

        /* Taps inside a hold, kept on the first key: each tap is [heading, 999, 999, 999] and the hold
           goes on from the head tile. The press runs through two midspins and stops; the third is
           auto (AutoPlayTiles), so the game carries the planet onto the next piece without taking the
           hold key from the keys pressed that frame. That third midspin also holds 0 turns: an early
           tap leaves the planet waiting there, and the game's auto hop then goes one floor per pass;
           only an auto floor that is a hold keeps the last hop off the press path, which would
           re-track the hold key (Turns 0 there). Every piece is a Hold with its own extra turns.
           Tight: a tap closer to the one before than the Perfect window (45° at the hold's speed),
           or a chord with the hold's own start; pressed before the previous tap's moment it is lost,
           since presses while the planet waits for the auto tile are dropped. */
        private static void PlanHold(IList<MainTile> main, int tile, List<KeyValuePair<double, bool>> hits, double sec, List<InsertOp> ops)
        {
            var t = main[tile];
            double sweep = Sweep(t), gap = Tap / sweep, s = t.Ccw ? 1 : -1;
            double window = Math.Max(45 * (main[tile + 1].Sec - t.Sec) / sweep, 0.03);
            var xs = new List<double>();
            double last = 0;
            int chords = 0, tight = 0;
            foreach (var hit in hits)
            {
                double f = Math.Max(hit.Key, last + gap);
                if (f > 1 - gap) { ops.Add(new InsertOp { Tile = tile, Sec = sec, Kind = InsertKind.Skipped }); continue; }
                if (xs.Count == 0 ? hit.Value : (f - last) * (main[tile + 1].Sec - t.Sec) < window) tight++;
                if (hit.Value) chords++;
                xs.Add(f * sweep);
                last = f;
            }
            if (xs.Count == 0) return;
            // A last piece of whole turns can't push the next tile (the game gives it no distance).
            double rest = sweep - xs[xs.Count - 1];
            if (Turn(t.Tail, t.Facing, t.Ccw) < 360 && Math.Abs(rest - 360 * Math.Round(rest / 360)) < 1e-6)
            {
                if (rest > 2 * Tap) xs[xs.Count - 1] += Tap;
                else { xs.RemoveAt(xs.Count - 1); ops.Add(new InsertOp { Tile = tile, Sec = sec, Kind = InsertKind.Skipped }); }
                if (xs.Count == 0) return;
            }

            var fac = new List<double>();
            var turns = new List<int>();
            double dir = t.Tail, at = 0;
            foreach (double x in xs)
            {
                double d = MultitrackLayout.Norm(t.Tail + s * x);
                fac.Add(d); turns.Add(PieceTurns(x - at, dir, d, t.Ccw));
                for (int k = 0; k < 3; k++) { fac.Add(MultitrackLayout.MidspinAngle); turns.Add(k == 2 ? 0 : -1); }
                dir = d; at = x;
            }
            fac.Add(t.Facing); turns.Add(PieceTurns(sweep - at, dir, t.Facing, t.Ccw));
            ops.Add(new InsertOp
            {
                Tile = tile, Sec = sec, Kind = InsertKind.InHold, Facings = fac.ToArray(),
                Turns = turns.ToArray(), Cuts = xs.ToArray(), OrigFacing = t.Facing, Hits = xs.Count, Chords = chords, Tight = tight,
            });
        }

        private static int PieceTurns(double piece, double from, double to, bool ccw) =>
            Math.Max(0, (int)Math.Round((piece - Turn(from, to, ccw)) / 360));

        /* A Tile field (n, rel: 0 ThisTile, 1 Start, 2 End) of an event on oldFloor, after floors were
           added or removed. first/last[old floor] = its new first/last floor; a range's end takes the
           last, so it still covers a split tile's re-entry floors. Out of range: left as it was. */
        internal static int RemapTile(int oldFloor, int n, int rel, bool isEnd, int[] first, int[] last, int oldLast, int newLast)
        {
            int abs = rel == 1 ? n : rel == 2 ? oldLast + n : oldFloor + n;
            if (abs < 0 || abs > oldLast || oldFloor < 0 || oldFloor > oldLast) return n;
            int now = isEnd ? last[abs] : first[abs];
            return rel == 1 ? now : rel == 2 ? now - newLast : now - first[oldFloor];
        }

        /* Undo of Apply from the markers: each head gets its facing back, the floors added after it
           go (their twirls with them), the head's own twirl stays. map[floor] = new floor; a removed
           floor maps to its head. */
        internal static List<double> Restore(IList<double> angles, ICollection<int> twirls, IList<InsertMarker> marks,
                                             out HashSet<int> newTwirls, out int[] map)
        {
            int floors = angles.Count + 1;
            var removed = new bool[floors];
            var orig = new Dictionary<int, double>();
            foreach (var mk in marks)
            {
                if (mk.Head < 0 || mk.Head + mk.Added >= floors) continue;
                orig[mk.Head] = mk.Orig;
                for (int j = 1; j <= mk.Added; j++) removed[mk.Head + j] = true;
            }
            var outAngles = new List<double>();
            newTwirls = new HashSet<int>();
            map = new int[floors];
            int lastKept = 0;
            for (int i = 0; i < floors; i++)
            {
                if (removed[i]) { map[i] = lastKept; continue; }
                map[i] = lastKept = outAngles.Count;
                if (twirls != null && twirls.Contains(i)) newTwirls.Add(map[i]);
                if (i == angles.Count) break;
                outAngles.Add(orig.TryGetValue(i, out var o) ? o : angles[i]);
            }
            return outAngles;
        }

        /* The planned angleData: tile edits applied, Twirls moved to the new floor numbers. map[old floor] = new floor. */
        internal static List<double> Apply(IList<double> angles, ICollection<int> twirls, IList<InsertOp> ops,
                                           out HashSet<int> newTwirls, out int[] map)
        {
            var edit = new Dictionary<int, InsertOp>();
            foreach (var o in ops) if (o.Facings != null) edit[o.Tile] = o;
            var outAngles = new List<double>();
            newTwirls = new HashSet<int>();
            map = new int[angles.Count + 1];
            for (int i = 0; i <= angles.Count; i++)
            {
                map[i] = outAngles.Count;
                if (twirls != null && twirls.Contains(i)) newTwirls.Add(map[i]);
                if (i == angles.Count) break;
                if (edit.TryGetValue(i, out var o))
                {
                    foreach (double fc in o.Facings) outAngles.Add(fc);
                }
                else outAngles.Add(angles[i]);
            }
            return outAngles;
        }
    }
}
