using System;
using System.Collections.Generic;
using System.Linq;

namespace Sapphire
{
    internal enum DropMode { Drops, Particles, Rows }   // A, B, C

    // One note as the level holds it. Lane is 1-based for Drops/Particles, 0 for Rows.
    internal struct DropNote
    {
        public int Floor, Lane;
        public DropMode Mode;
        public double Fall, Height, Fade;
        public int Ease;
    }

    /* One sapDrops event as plain data. Key: "show" (opacity 100 at the fall start; may carry Y),
       "fall" (positionOffset), "fade" (opacity 0 at the hit), "park" (legacy positionOffset after the
       fade), "emit" (EmitParticle), "marker" (any marker move). */
    internal struct DropEvent
    {
        public int Floor;
        public string Tag, Key;
        public double Offset, Duration, Y;
        public double Opacity;   // the move's opacity; NaN when it sets none
        public int Ease;
    }

    /* Beat drops, the pure part: object names, lane geometry, reading the notes back out of the
       level's events, which picks join a chord, and the particle maths. No Unity types, so the
       offline test (tools/beatdrops-check) runs it as is. */
    internal static class BeatDropLayout
    {
        internal const double LandAbove = 1;                 // droppers land 1 tile above the marker
        internal const double TilesPerSecAt100 = 10.0 / 3.0; // particle base speed at simulationSpeed 100
        internal const string RowBar = "sapRowBar";
        private const string Marker = "sapDropMarker", Dropper = "sapDrop", Emitter = "sapPart", Row = "sapRow";

        internal static double LaneX(int lanes, double spacing, double centerX, int lane)
            => centerX + (lane - 1 - (lanes - 1) / 2.0) * spacing;

        // Lane 1 keeps the names levels made before lanes existed.
        internal static string MarkerTag(int lane) => lane <= 1 ? Marker : Marker + lane;
        internal static string DropperTag(int lane, int k) => lane <= 1 ? Dropper + k : Dropper + lane + "-" + k;
        internal static string EmitterTag(int lane) => Emitter + lane;
        internal static string RowTag(int lit, int k) => Row + lit + "-" + k;

        // sapDrop{k} (lane 1) or sapDrop{lane}-{k}.
        internal static bool ParseDropper(string tag, out int lane, out int k)
        {
            lane = k = 0;
            if (tag == null || !tag.StartsWith(Dropper, StringComparison.Ordinal)) return false;
            string rest = tag.Substring(Dropper.Length);
            int dash = rest.IndexOf('-');
            if (dash < 0) { lane = 1; return Digits(rest, out k); }
            return Digits(rest.Substring(0, dash), out lane) && Digits(rest.Substring(dash + 1), out k);
        }

        // sapRow{lit}-{k}: the k-th pooled row with that many lit slots.
        internal static bool ParseRow(string tag, out int lit, out int k)
        {
            lit = k = 0;
            if (tag == null || !tag.StartsWith(Row, StringComparison.Ordinal)) return false;
            string rest = tag.Substring(Row.Length);
            int dash = rest.IndexOf('-');
            return dash > 0 && Digits(rest.Substring(0, dash), out lit) && Digits(rest.Substring(dash + 1), out k);
        }

        // The lane of a dropper, marker or emitter token (the first that has one); 0 if none.
        internal static int LaneOf(string tag)
        {
            foreach (var t in Tokens(tag))
            {
                if (ParseDropper(t, out int lane, out _)) return lane;
                if (t == Marker) return 1;
                if (Suffix(t, Marker, out int m)) return m;
                if (Suffix(t, Emitter, out int e)) return e;
            }
            return 0;
        }

        internal static bool Owns(string tag)
        {
            foreach (var t in Tokens(tag))
                if (ParseDropper(t, out _, out _) || t == Marker || t == RowBar || Suffix(t, Marker, out _)
                    || Suffix(t, Emitter, out _) || IsRow(t)) return true;
            return false;
        }

        // A lane marker or the rows' judge bar: its moves are never notes.
        internal static bool IsMarker(string tag)
        {
            foreach (var t in Tokens(tag))
                if (t == Marker || t == RowBar || Suffix(t, Marker, out _)) return true;
            return false;
        }

        /* Notes back out of the level's tagged events: an A or C note per (floor, object) that falls,
           a B note per emit. Legacy (4-move) drops carried the height in the fall itself (fall to −h/2
           from a park at +h/2); the 3-move format shows at Y = height and falls to 0. */
        internal static List<DropNote> ReadNotes(IEnumerable<DropEvent> evs, Func<int, double> spbAt)
        {
            var notes = new List<DropNote>();
            var groups = new Dictionary<(int, string), List<DropEvent>>();
            var order = new List<(int, string)>();
            foreach (var e in evs)
            {
                if (e.Key == "marker") continue;
                if (e.Key == "emit")
                {
                    notes.Add(new DropNote { Floor = e.Floor, Lane = LaneOf(e.Tag), Mode = DropMode.Particles, Fall = -e.Offset / 180 });
                    continue;
                }
                bool row = IsRow(e.Tag);
                if (!row && !ParseDropper(e.Tag, out _, out _)) continue;
                var key = (e.Floor, e.Tag);
                if (!groups.TryGetValue(key, out var g)) { groups[key] = g = new List<DropEvent>(); order.Add(key); }
                g.Add(e);
            }
            foreach (var key in order)
            {
                var g = groups[key];
                int fi = g.FindIndex(x => x.Key == "fall");
                if (fi < 0) continue;
                var fall = g[fi];
                int si = g.FindIndex(x => x.Key == "show"), di = g.FindIndex(x => x.Key == "fade");
                bool row = IsRow(key.Item2);
                ParseDropper(key.Item2, out int lane, out _);
                notes.Add(new DropNote
                {
                    Floor = key.Item1,
                    Lane = row ? 0 : lane,
                    Mode = row ? DropMode.Rows : DropMode.Drops,
                    Fall = fall.Duration,
                    Ease = fall.Ease,
                    Fade = di >= 0 ? g[di].Duration : 0,
                    Height = Math.Abs(fall.Y) < 1e-9 ? (si >= 0 ? g[si].Y : 0) : 2 * Math.Abs(fall.Y),
                });
            }
            return notes.OrderBy(x => x.Floor).ThenBy(x => x.Lane).ToList();
        }

        // Lanes that still hold legacy (4-move) drops: their moves assume the old dropper placement,
        // so the lane must be rebuilt before its droppers move.
        internal static HashSet<int> LegacyLanes(IEnumerable<DropEvent> evs)
        {
            var res = new HashSet<int>();
            foreach (var e in evs) if (e.Key == "park" && LaneOf(e.Tag) > 0) res.Add(LaneOf(e.Tag));
            return res;
        }

        // Lanes built with hit flash: their marker rests at FlashRest instead of 100.
        internal const double FlashRest = 40;
        internal static HashSet<int> FlashLanes(IEnumerable<DropEvent> evs)
        {
            var res = new HashSet<int>();
            foreach (var e in evs)
                if (e.Key == "marker" && Math.Abs(e.Opacity - FlashRest) < 1e-3 && LaneOf(e.Tag) > 0) res.Add(LaneOf(e.Tag));
            return res;
        }

        /* v in the type of a property's current value (cur), for LevelEvent keys: the game reads
           FloatPair keys (particleLifetime, emissionRate) back as Tuple<float, float> and throws on
           anything else, so a number sets both ends. A string into an enum parses. */
        internal static object Like(object cur, object v)
        {
            if (cur is Tuple<float, float> && !(v is Tuple<float, float>)) { float f = Convert.ToSingle(v); return new Tuple<float, float>(f, f); }
            if (cur is Enum && v is string s) return Enum.Parse(cur.GetType(), s);
            if (cur is float) return Convert.ToSingle(v);
            if (cur is int) return Convert.ToInt32(v);
            if (cur is bool) return Convert.ToBoolean(v);
            return v;
        }

        internal static double PairFirst(object v) => v is Tuple<float, float> t ? t.Item1 : Convert.ToDouble(v);

        // A and B are one per tile: picks leave whatever A/B lane they were in. Rows are left alone.
        internal static List<DropNote> Assign(List<DropNote> notes, IEnumerable<int> picks, int lane, DropMode mode,
                                              double fall, double height, double fade, int ease, out HashSet<int> touchedLanes)
        {
            var set = new HashSet<int>(picks);
            touchedLanes = new HashSet<int> { lane };
            var res = new List<DropNote>();
            foreach (var x in notes)
            {
                if (x.Mode != DropMode.Rows && set.Contains(x.Floor)) { touchedLanes.Add(x.Lane); continue; }
                res.Add(x);
            }
            foreach (int p in set.OrderBy(p => p))
                res.Add(new DropNote { Floor = p, Lane = lane, Mode = mode, Fall = fall, Height = height, Fade = fade, Ease = ease });
            return res;
        }

        internal static List<DropNote> RemovePicks(List<DropNote> notes, IEnumerable<int> picks,
                                                   out HashSet<int> touchedLanes, out bool rowsTouched)
        {
            var set = new HashSet<int>(picks);
            touchedLanes = new HashSet<int>();
            rowsTouched = false;
            var res = new List<DropNote>();
            foreach (var x in notes)
            {
                if (!set.Contains(x.Floor)) { res.Add(x); continue; }
                if (x.Mode == DropMode.Rows) rowsTouched = true;
                else touchedLanes.Add(x.Lane);
            }
            return res;
        }

        /* Rows: a chord is a run of consecutive floors whose hits sit within 1/16 beat of the one
           before. Each pick starts one, unless an earlier pick's chord already covers it.
           hitSecs and spbs are indexed by floor. */
        internal static List<(int first, int size)> Chords(IList<double> hitSecs, IList<double> spbs, IEnumerable<int> picks)
        {
            var res = new List<(int, int)>();
            int covered = -1;
            foreach (int p in picks.Where(p => p >= 0 && p < hitSecs.Count).Distinct()
                                   .OrderBy(p => hitSecs[p]).ThenBy(p => p))
            {
                if (p <= covered) continue;
                int end = p;
                while (end + 1 < hitSecs.Count && hitSecs[end + 1] - hitSecs[end] <= spbs[end] / 16 + 1e-6) end++;
                res.Add((p, end - p + 1));
                covered = Math.Max(covered, end);
            }
            return res;
        }

        // Outside-in pairs: slot 0, slot n−1, slot 1, slot n−2, …, until size are lit.
        internal static bool[] LitSlots(int size, int slots)
        {
            var lit = new bool[slots];
            int n = 0;
            for (int i = 0; n < size && i < slots; i++)
            {
                if (!lit[i]) { lit[i] = true; n++; }
                int j = slots - 1 - i;
                if (n < size && !lit[j]) { lit[j] = true; n++; }
            }
            return lit;
        }

        internal static double ParticleSpeed(double heightTiles, double travelSecs)
            => travelSecs > 1e-9 ? heightTiles / travelSecs / TilesPerSecAt100 * 100 : 0;

        // Lifetime counts simulation seconds, which run simSpeed/100 times real ones.
        internal static double ParticleLifetime(double travelSecs, double simSpeed) => travelSecs * simSpeed / 100;

        // Emitted on the note's own tile this many degrees early (ffxPlusBase.SetStartTime takes negatives).
        internal static double EmitOffset(double travelSecs, double spb) => -travelSecs / spb * 180;

        // The most notes in flight at once: hits within one travel time of each other.
        internal static int MaxInFlight(IList<double> hitSecs, double travelSecs)
        {
            var h = hitSecs.OrderBy(x => x).ToArray();
            int best = 0;
            for (int i = 0, j = 0; i < h.Length; i++)
            {
                while (h[i] - h[j] > travelSecs + 1e-9) j++;
                best = Math.Max(best, i - j + 1);
            }
            return best;
        }

        private static IEnumerable<string> Tokens(string tag) => (tag ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

        private static bool IsRow(string t) => ParseRow(t, out _, out _);

        private static bool Suffix(string t, string head, out int n)
        {
            n = 0;
            return t.Length > head.Length && t.StartsWith(head, StringComparison.Ordinal) && Digits(t.Substring(head.Length), out n);
        }

        private static bool Digits(string s, out int v)
        {
            v = 0;
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s) if (c < '0' || c > '9') return false;
            return int.TryParse(s, out v);
        }
    }
}
