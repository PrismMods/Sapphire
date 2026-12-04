using System;
using System.Collections.Generic;

namespace Sapphire
{
    /* A first-draft tempo map from the audio tempo curve or from the chart's own speeds. The audio
       draft is meant to be corrected by hand: it finds plateaus and ramps, not exact corners. */
    internal static class TempoMapBuild
    {
        private const double Simplify = 0.015;   // Douglas-Peucker tolerance, relative BPM
        private const double FlatEnds = 0.01;    // a segment whose ends differ less is a plateau

        // Charters write round BPMs: an integer within 0.5%, else a half within 0.25%.
        internal static double SnapBpm(double b)
        {
            double r = Math.Round(b);
            if (r > 0 && Math.Abs(b / r - 1) <= 0.005) return r;
            double h = Math.Round(b * 2) / 2;
            if (h > 0 && Math.Abs(b / h - 1) <= 0.0025) return h;
            return b;
        }

        /* The power of two that brings the curve onto the chart's literal base, by the most chart
           seconds agreeing within 3%. The curve is folded into 80-300, the chart need not be. */
        internal static double OctaveFor(double[] curveT, double[] curveBpm, double[] chartT, double[] chartBase)
        {
            double best = 1, bestSecs = -1;
            for (int k = -3; k <= 3; k++)
            {
                double f = Math.Pow(2, k), secs = 0;
                for (int i = 0; i + 1 < chartT.Length; i++)
                {
                    double c = CurveAt(curveT, curveBpm, chartT[i]) * f;
                    if (c > 0 && chartBase[i] > 0 && Math.Abs(chartBase[i] / c - 1) <= 0.03) secs += chartT[i + 1] - chartT[i];
                }
                if (secs > bestSecs + 1e-9 || (Math.Abs(secs - bestSecs) <= 1e-9 && k == 0)) { bestSecs = secs; best = f; }
            }
            return best;
        }

        private static double CurveAt(double[] t, double[] b, double x)
        {
            int prev = -1;
            for (int i = 0; i < t.Length; i++)
            {
                if (b[i] <= 0) continue;
                if (t[i] >= x)
                {
                    if (prev < 0 || t[i] == x) return b[i];
                    return b[prev] + (b[i] - b[prev]) * (x - t[prev]) / (t[i] - t[prev]);
                }
                prev = i;
            }
            return prev >= 0 ? b[prev] : 0;
        }

        /* Samples (no reading = bpm <= 0, skipped) times octave, simplified Douglas-Peucker style;
           runs of near-level segments become one plateau at their time-weighted mean, snapped. */
        internal static TempoMap FromCurve(double[] t, double[] bpm, double octave)
        {
            var T = new List<double>(); var B = new List<double>();
            for (int i = 0; i < t.Length; i++) if (bpm[i] > 0) { T.Add(t[i]); B.Add(bpm[i] * octave); }
            if (T.Count == 0) return null;
            var map = new TempoMap();
            if (T.Count == 1) { map.Points.Add(new TempoPoint(T[0], SnapBpm(B[0]), TempoShape.Jump)); return map; }

            var keep = new List<int>();
            for (int i = 0; i < T.Count; i++) keep.Add(0);
            keep[0] = keep[T.Count - 1] = 1;
            var stack = new Stack<KeyValuePair<int, int>>();
            stack.Push(new KeyValuePair<int, int>(0, T.Count - 1));
            while (stack.Count > 0)
            {
                var r = stack.Pop();
                int a = r.Key, b = r.Value, worst = -1;
                double err = Simplify;
                for (int k = a + 1; k < b; k++)
                {
                    double line = B[a] + (B[b] - B[a]) * (T[k] - T[a]) / (T[b] - T[a]);
                    double e = Math.Abs(B[k] - line) / Math.Max(1e-9, line);
                    if (e > err) { err = e; worst = k; }
                }
                if (worst < 0) continue;
                keep[worst] = 1;
                stack.Push(new KeyValuePair<int, int>(a, worst));
                stack.Push(new KeyValuePair<int, int>(worst, b));
            }
            var v = new List<int>();
            for (int i = 0; i < T.Count; i++) if (keep[i] == 1) v.Add(i);

            // Each vertex starts a run: a plateau (one or more level segments) or one ramp segment.
            double carry = double.NaN;   // the plateau value a ramp starts from
            int s = 0;
            while (s + 1 < v.Count)
            {
                int e = s;
                while (e + 1 < v.Count && Math.Abs(B[v[e + 1]] / B[v[e]] - 1) < FlatEnds) e++;
                if (e > s)
                {
                    double area = 0, span = T[v[e]] - T[v[s]];
                    for (int k = v[s]; k < v[e]; k++) area += (B[k] + B[k + 1]) / 2 * (T[k + 1] - T[k]);
                    double level = SnapBpm(span > 0 ? area / span : B[v[s]]);
                    map.Points.Add(new TempoPoint(T[v[s]], level, TempoShape.Jump));
                    carry = level;
                    s = e;
                }
                else
                {
                    double from = double.IsNaN(carry) ? B[v[s]] : carry;
                    map.Points.Add(new TempoPoint(T[v[s]], from, TempoShape.Linear));
                    carry = double.NaN;
                    s++;
                }
            }
            double last = double.IsNaN(carry) ? B[v[v.Count - 1]] : carry;
            map.Points.Add(new TempoPoint(T[v[v.Count - 1]], last, TempoShape.Jump));
            Tidy(map);
            return map;
        }

        // Drop a Jump point that only repeats the Jump before it.
        private static void Tidy(TempoMap map)
        {
            for (int i = map.Points.Count - 1; i >= 1; i--)
            {
                var p = map.Points[i - 1]; var q = map.Points[i];
                if (p.Shape == TempoShape.Jump && q.Shape == TempoShape.Jump && p.Bpm == q.Bpm) map.Points.RemoveAt(i);
            }
        }

        /* The chart's literal base per tile (and the song time of each tile) as a map: a point where
           the base changes, a ramp (BaseTempo.Ramps) as one Linear stretch from the tile before its
           first step to its last step, which is where its stepped speeds meet a straight line. */
        internal static TempoMap FromChart(double[] t, double[] bases, List<BaseTempo.Ramp> ramps)
        {
            var map = new TempoMap();
            if (t.Length == 0) return map;
            map.Points.Add(new TempoPoint(t[0], bases[0], TempoShape.Jump));
            int r = 0;
            for (int i = 1; i < t.Length; i++)
            {
                while (r < ramps.Count && ramps[r].First < i) r++;
                if (r < ramps.Count && ramps[r].First == i && ramps[r].First >= 1 && ramps[r].Last < t.Length)
                {
                    map.Points.Add(new TempoPoint(t[i - 1], ramps[r].From, TempoShape.Linear));
                    map.Points.Add(new TempoPoint(t[ramps[r].Last], ramps[r].To, TempoShape.Jump));
                    i = ramps[r].Last;
                    continue;
                }
                if (Math.Abs(bases[i] / bases[i - 1] - 1) > 1e-6) map.Points.Add(new TempoPoint(t[i], bases[i], TempoShape.Jump));
            }
            map.Sort();
            Tidy(map);
            return map;
        }
    }
}
