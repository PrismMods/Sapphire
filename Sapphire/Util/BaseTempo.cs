using System;
using System.Collections.Generic;

namespace Sapphire
{
    internal static class BaseTempo
    {
        // How long a speed may leave the base's family and still be an excursion, in base beats.
        internal const double ExcursionBeats = 32;

        /* Raw base per tile (before the octave vote) and its segment; returns the segment count.
           Speeds are judged against the anchor, the speed that set the base: a subdivision or magic
           shape of it keeps the base. Anything else is an EXCURSION if the speed comes back to the
           anchor's family within ExcursionBeats: Hz charting (a buzz at 2722 inside 400) or a
           one-tile sync at 10 BPM. The music never changed there, so the base holds. Otherwise
           it's a real tempo change: the base folds by that ratio and a new segment starts.
           A run that moves like a rit or accel (see IsRamp) is real tempo even when it comes back:
           every tile of it rebases, with no excursion re-check inside it. */
        internal static int Raw(double[] bpm, double[] secs, Func<double, bool> keeps, Func<double, double> fold,
                                Func<double, double> band, double[] raw, int[] seg)
        {
            double basis = 0, anchor = 0;
            int s = 0, back = -1, realUntil = -1;
            for (int i = 0; i < bpm.Length; i++)
            {
                if (anchor <= 0) { basis = band(bpm[i]); anchor = bpm[i]; }
                else if (i < realUntil)
                {
                    if (!keeps(bpm[i] / anchor)) { basis *= fold(bpm[i] / anchor); anchor = bpm[i]; s++; }
                }
                else if (i >= back && !keeps(bpm[i] / anchor))
                {
                    back = Return(bpm, secs, i, anchor, ExcursionBeats * 60 / basis, keeps);
                    if (back >= 0 && IsRamp(bpm, i, back, anchor)) { realUntil = back; back = -1; }
                    if (back < 0) { basis *= fold(bpm[i] / anchor); anchor = bpm[i]; s++; }
                }
                raw[i] = basis; seg[i] = s;
            }
            return s + 1;
        }

        internal struct Ramp { public int First, Last; public double From, To; }

        private const double RampStep = 1.15;     // a rit/accel step moves the tempo at most 15%
        private const double RampGapBeats = 8;    // and its steps come at most 8 base beats apart

        private static bool SmallStep(double r) => r >= 1 / RampStep && r <= RampStep;

        /* Tiles from..to-1 off the anchor: a rit or accel rather than an Hz run or sync tile when
           it has 3+ distinct speeds, turns at most once, and every step (the entry too) is small. */
        private static bool IsRamp(double[] bpm, int from, int to, double anchor)
        {
            var path = new List<double> { anchor };
            for (int j = from; j < to; j++)
                if (Math.Abs(bpm[j] / path[path.Count - 1] - 1) > 1e-6) path.Add(bpm[j]);
            var distinct = new List<double>();
            for (int j = 1; j < path.Count; j++)
            {
                bool seen = false;
                foreach (var d in distinct) if (Math.Abs(path[j] / d - 1) <= 1e-6) { seen = true; break; }
                if (!seen) distinct.Add(path[j]);
            }
            if (distinct.Count < 3) return false;
            int turns = 0, dir = 0;
            for (int j = 1; j < path.Count; j++)
            {
                if (!SmallStep(path[j] / path[j - 1])) return false;
                int d = path[j] > path[j - 1] ? 1 : -1;
                if (dir != 0 && d != dir) turns++;
                dir = d;
            }
            return turns <= 1;
        }

        /* Rits and accels among the real tempo changes (where seg steps): 3+ steps in one direction,
           each small and close to the last. First/Last = the first/last step's tile; From = the base
           before First, To = the base at Last. */
        internal static List<Ramp> Ramps(double[] secs, double[] raw, int[] seg)
        {
            var list = new List<Ramp>();
            int first = -1, last = -1, count = 0, dir = 0;
            for (int k = 1; k < raw.Length; k++)
            {
                if (seg[k] == seg[k - 1]) continue;
                double r = raw[k] / raw[k - 1];
                int d = r > 1 ? 1 : -1;
                double gap = 0;
                if (last >= 0) for (int j = last; j < k; j++) gap += secs[j] * raw[j] / 60;
                bool joins = count > 0 && SmallStep(r) && d == dir && gap <= RampGapBeats;
                if (!joins)
                {
                    if (count >= 3) list.Add(new Ramp { First = first, Last = last, From = raw[first - 1], To = raw[last] });
                    first = k; count = 0; dir = d;
                    if (!SmallStep(r)) { first = -1; last = -1; dir = 0; continue; }
                }
                last = k; count++;
            }
            if (count >= 3) list.Add(new Ramp { First = first, Last = last, From = raw[first - 1], To = raw[last] });
            return list;
        }

        // First tile from `from` back in the anchor's family within maxSecs, or -1.
        private static int Return(double[] bpm, double[] secs, int from, double anchor, double maxSecs, Func<double, bool> keeps)
        {
            double t = 0;
            for (int j = from; j < bpm.Length && t <= maxSecs; j++)
            {
                if (keeps(bpm[j] / anchor)) return j;
                t += secs[j];
            }
            return -1;
        }

        /* Which octave of its base a chart is written in. Within a segment (tiles between real tempo
           changes) every power-of-two speed is the same music, so the level bpm alone can't say which:
           a slow intro charted at half time would make the whole chart read at half time. Each tile
           whose bpm is raw·2^k votes k with its seconds; the most time wins, a tie keeps k = 0.
           Other ratios (magic shapes) don't vote. Returns k per segment. */
        internal static int[] Octaves(double[] bpm, double[] secs, int[] seg, double[] raw, int segCount)
        {
            var votes = new Dictionary<int, double>[segCount];
            for (int i = 0; i < bpm.Length; i++)
            {
                if (raw[i] <= 0 || bpm[i] <= 0 || secs[i] <= 0) continue;
                double r = bpm[i] / raw[i];
                int k = (int)Math.Round(Math.Log(r, 2));
                if (Math.Abs(r / Math.Pow(2, k) - 1) > 1e-3) continue;
                var v = votes[seg[i]] ?? (votes[seg[i]] = new Dictionary<int, double>());
                double w; v.TryGetValue(k, out w);
                v[k] = w + secs[i];
            }
            var best = new int[segCount];
            for (int s = 0; s < segCount; s++)
            {
                if (votes[s] == null) continue;
                double top; votes[s].TryGetValue(0, out top);
                foreach (var kv in votes[s]) if (kv.Value > top + 1e-9) { top = kv.Value; best[s] = kv.Key; }
            }
            return best;
        }
    }
}
