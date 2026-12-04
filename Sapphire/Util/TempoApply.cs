using System;
using System.Collections.Generic;

namespace Sapphire
{
    // One SetSpeed to write: Value is a BPM, or a ratio when Multiplier.
    internal struct SpeedWrite { public int Floor; public bool Multiplier; public double Value; }

    // One SetSpeed on a floor as the game reads it: Value is a BPM, or a ratio when Multiplier.
    internal struct SpeedEvent { public double Offset; public bool Multiplier; public double Value; }

    /* Re-timing tiles to a tempo map. A tile keeps its length in beats (its rhythm, and with it any
       ×2, magic-shape or Hz factor); only how long a beat lasts changes. Game-free. */
    internal static class TempoApply
    {
        private const double Tolerance = 0.0005;   // a SetSpeed only for a change over 0.05%

        /* New bpm per tile of a range that starts at song time tA. beats[i] = the tile's length in
           map beats, secs[i] = its current duration at bpm[i]. A zero-length tile (midspin) times
           nothing: it takes the tempo around it, so it costs no SetSpeed (alone it keeps its bpm). */
        internal static double[] Solve(TempoMap map, double tA, double[] bpm, double[] secs, double[] beats)
        {
            var nb = new double[bpm.Length];
            double t = tA;
            for (int i = 0; i < bpm.Length; i++)
            {
                if (secs[i] <= 0 || beats[i] <= 0) { nb[i] = double.NaN; continue; }
                double next = map.TimeAt(map.BeatAt(t) + beats[i]);
                double d = next - t;
                nb[i] = d > 0 ? bpm[i] * secs[i] / d : bpm[i];
                t = next;
            }
            double fill = Array.Find(nb, x => !double.IsNaN(x));   // leading midspins take the first tempo
            for (int i = 0; i < nb.Length; i++)
                if (double.IsNaN(nb[i])) nb[i] = fill != 0 ? fill : bpm[i];
                else fill = nb[i];
            return nb;
        }

        /* The speed a floor hands on, by scnGame.ApplyEventsToFloors: its SetSpeeds run by ascending
           angleOffset, in level order within one offset; a Bpm sets the speed, a Multiplier scales the
           one in force. With an offset inside the tile floor.speed is only the tile's average, so it
           is not what the next floor starts at. afterStart = the speed once offset ≤ 0 has run. */
        internal static double Carried(double entry, IList<SpeedEvent> evs, out double afterStart)
        {
            var order = new List<int>();
            for (int i = 0; i < evs.Count; i++) order.Add(i);
            order.Sort((x, y) => { int c = evs[x].Offset.CompareTo(evs[y].Offset); return c != 0 ? c : x.CompareTo(y); });
            double v = entry;
            afterStart = entry;
            foreach (int i in order)
            {
                v = evs[i].Multiplier ? v * evs[i].Value : evs[i].Value;
                if (evs[i].Offset <= 0) afterStart = v;
            }
            return v;
        }

        // The power of two that brings a chart base into the map's octave.
        internal static double Octave(double mapBpm, double baseBpm)
            => mapBpm > 0 && baseBpm > 0 ? Math.Pow(2, Math.Round(Math.Log(mapBpm / baseBpm, 2))) : 1;

        /* SetSpeeds for new bpms on floors a.. (bpmBefore = the speed in force before a), then the one
           that puts the floor after the range back to its own speed when it has no SetSpeed of its own.
           A subdivision or magic ratio of the speed in force is written as a Multiplier, else a Bpm. */
        internal static List<SpeedWrite> Writes(int a, double bpmBefore, double[] newBpm, double nextOrigBpm,
                                                bool nextHasSpeed, Func<double, bool> keeps)
        {
            var list = new List<SpeedWrite>();
            double inForce = bpmBefore;
            for (int i = 0; i < newBpm.Length; i++)
            {
                if (Math.Abs(newBpm[i] / inForce - 1) <= Tolerance) continue;
                list.Add(Write(a + i, newBpm[i], inForce, keeps));
                inForce = newBpm[i];
            }
            if (!nextHasSpeed && nextOrigBpm > 0 && Math.Abs(nextOrigBpm / inForce - 1) > Tolerance)
                list.Add(Write(a + newBpm.Length, nextOrigBpm, inForce, keeps));
            return list;
        }

        // Hit time of each track tile, beats[k]·scale map beats after tStart.
        internal static double[] TrackTimes(TempoMap map, double tStart, double[] beats, double scale)
        {
            var t = new double[beats.Length];
            double b0 = map.BeatAt(tStart);
            for (int k = 0; k < beats.Length; k++) t[k] = map.TimeAt(b0 + beats[k] * scale);
            return t;
        }

        /* Song times moved the way Apply moves the range's floors, for multitrack tiles. floorT = the
           old hits of the range's floors plus the one after; floorBeats = each floor's map beats.
           Before the range a time stays, inside it lands on the map (linear in beats within a floor),
           after it shifts by however much the range grew. */
        internal static double[] Warp(TempoMap map, double[] floorT, double[] floorBeats, double[] times)
        {
            int n = floorBeats.Length;
            var cum = new double[n + 1];
            for (int i = 0; i < n; i++) cum[i + 1] = cum[i] + floorBeats[i];
            double tA = floorT[0], tEnd = floorT[n];
            double shift = map.TimeAt(map.BeatAt(tA) + cum[n]) - tEnd;
            var c = new double[times.Length];
            for (int k = 0; k < times.Length; k++)
            {
                double T = times[k];
                if (T <= tA || T > tEnd) continue;
                int i = 0;
                while (i + 1 < n && floorT[i + 1] <= T) i++;
                double d = floorT[i + 1] - floorT[i];
                c[k] = cum[i] + (d > 0 ? (T - floorT[i]) / d * floorBeats[i] : 0);
            }
            var inside = TrackTimes(map, tA, c, 1);
            var w = new double[times.Length];
            for (int k = 0; k < times.Length; k++)
                w[k] = times[k] <= tA ? times[k] : times[k] > tEnd ? times[k] + shift : inside[k];
            return w;
        }

        // Each tile's tempo scaled by how much shorter its time to the next hit got. A tile with no
        // time (midspin) or no next hit (the last) carries the factor of the tile before.
        internal static double[] TileBpms(double[] oldT, double[] newT, double[] oldBpm)
        {
            int n = oldBpm.Length;
            var nb = new double[n];
            double f = 1;
            for (int k = 0; k < n; k++)
            {
                if (k + 1 < n)
                {
                    double dOld = oldT[k + 1] - oldT[k], dNew = newT[k + 1] - newT[k];
                    if (dOld > 1e-9 && dNew > 1e-9) f = dOld / dNew;
                }
                nb[k] = oldBpm[k] * f;
            }
            return nb;
        }

        private static SpeedWrite Write(int floor, double bpm, double inForce, Func<double, bool> keeps)
        {
            double r = bpm / inForce;
            return keeps(r) ? new SpeedWrite { Floor = floor, Multiplier = true, Value = r }
                            : new SpeedWrite { Floor = floor, Multiplier = false, Value = bpm };
        }
    }
}
