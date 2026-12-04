using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Sapphire
{
    // How a point's tempo goes to the NEXT point.
    internal enum TempoShape { Jump, Linear, EaseIn, EaseOut }

    internal struct TempoPoint
    {
        public double Time, Bpm;   // song-file seconds; the song's literal tempo there
        public TempoShape Shape;
        public TempoPoint(double time, double bpm, TempoShape shape) { Time = time; Bpm = bpm; Shape = shape; }
    }

    /* The song's tempo map: points in song-file seconds, each holding (Jump) or moving to the next
       one (Linear, or quadratic EaseIn/EaseOut), constant BPM outside them. Beats are counted from
       the first point. Game-free, so tools/tempo-map-check compiles it alone. */
    internal sealed class TempoMap
    {
        internal const string Prefix = "sapphire-tempo v1";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public readonly List<TempoPoint> Points = new List<TempoPoint>();

        // Share of the way from one point's BPM to the next at u in [0,1], and its integral from 0.
        private static double Frac(TempoShape s, double u)
        {
            switch (s)
            {
                case TempoShape.Linear: return u;
                case TempoShape.EaseIn: return u * u;
                case TempoShape.EaseOut: return 1 - (1 - u) * (1 - u);
                default: return 0;
            }
        }

        private static double FracInt(TempoShape s, double u)
        {
            switch (s)
            {
                case TempoShape.Linear: return u * u / 2;
                case TempoShape.EaseIn: return u * u * u / 3;
                case TempoShape.EaseOut: return u * u - u * u * u / 3;
                default: return 0;
            }
        }

        // Beats from point k's time to u of the way to point k+1.
        private double SegBeats(int k, double u)
        {
            var p = Points[k]; var q = Points[k + 1];
            double d = q.Time - p.Time;
            return d / 60 * (p.Bpm * u + (q.Bpm - p.Bpm) * FracInt(p.Shape, u));
        }

        internal double BpmAt(double t)
        {
            int n = Points.Count;
            if (n == 0) return 0;
            if (t <= Points[0].Time) return Points[0].Bpm;
            for (int k = 0; k + 1 < n; k++)
            {
                var p = Points[k]; var q = Points[k + 1];
                if (t >= q.Time) continue;
                double u = (t - p.Time) / (q.Time - p.Time);
                return p.Bpm + (q.Bpm - p.Bpm) * Frac(p.Shape, u);
            }
            return Points[n - 1].Bpm;
        }

        internal double BeatAt(double t)
        {
            int n = Points.Count;
            if (n == 0) return 0;
            if (t <= Points[0].Time) return (t - Points[0].Time) * Points[0].Bpm / 60;
            double beats = 0;
            for (int k = 0; k + 1 < n; k++)
            {
                var p = Points[k]; var q = Points[k + 1];
                if (t < q.Time) return beats + SegBeats(k, (t - p.Time) / (q.Time - p.Time));
                beats += SegBeats(k, 1);
            }
            return beats + (t - Points[n - 1].Time) * Points[n - 1].Bpm / 60;
        }

        internal double TimeAt(double beat)
        {
            int n = Points.Count;
            if (n == 0) return 0;
            if (beat <= 0) return Points[0].Time + beat * 60 / Points[0].Bpm;
            double beats = 0;
            for (int k = 0; k + 1 < n; k++)
            {
                double seg = SegBeats(k, 1);
                if (beat <= beats + seg) return Points[k].Time + SolveU(k, beat - beats) * (Points[k + 1].Time - Points[k].Time);
                beats += seg;
            }
            return Points[n - 1].Time + (beat - beats) * 60 / Points[n - 1].Bpm;
        }

        // u in [0,1] where segment k has gone `rem` beats.
        private double SolveU(int k, double rem)
        {
            var p = Points[k]; var q = Points[k + 1];
            double d = q.Time - p.Time;
            if (d <= 0) return 0;
            double r = rem * 60 / d;   // b0·u + (b1−b0)·FracInt(u) = r
            switch (p.Shape)
            {
                case TempoShape.Jump: return Math.Min(1, r / p.Bpm);
                case TempoShape.Linear:
                {
                    // ((b1−b0)/2)u² + b0·u − r = 0, the root form that has no cancellation.
                    double a = (q.Bpm - p.Bpm) / 2;
                    double disc = p.Bpm * p.Bpm + 4 * a * r;
                    return Math.Min(1, 2 * r / (p.Bpm + Math.Sqrt(Math.Max(0, disc))));
                }
                default:
                {
                    double lo = 0, hi = 1;
                    for (int i = 0; i < 60; i++)
                    {
                        double mid = (lo + hi) / 2;
                        if (p.Bpm * mid + (q.Bpm - p.Bpm) * FracInt(p.Shape, mid) < r) lo = mid; else hi = mid;
                    }
                    return (lo + hi) / 2;
                }
            }
        }

        // How long a ramp from→to takes to cover `beats`: beats over its mean tempo.
        internal static double RampSeconds(double beats, double from, double to, TempoShape shape)
        {
            double mean = from + (to - from) * FracInt(shape, 1);
            return mean > 0 ? 60 * beats / mean : 0;
        }

        /* A rit/accel over the selected tiles: it starts at the first tile's hit (tA) at `from` and
           reaches `to` exactly `beats` later (the selection's beats), so its end is solved, not
           taken from where the tiles sit now. Points inside are replaced. back = then jump back to
           the tempo before the ramp; otherwise hold `to` until the next point. */
        internal void PlaceRamp(double tA, double beats, double from, double to, TempoShape shape, bool back)
        {
            double end = tA + RampSeconds(beats, from, to, shape);
            double before = BpmAt(tA - 1e-9);
            Points.RemoveAll(p => p.Time >= tA && p.Time <= end);
            Points.Add(new TempoPoint(tA, from, shape));
            Points.Add(new TempoPoint(end, back ? before : to, TempoShape.Jump));
            Sort();
        }

        // Shape of the segment holding t (a point's shape runs to the next point; Jump outside them).
        internal TempoShape ShapeAt(double t)
        {
            var shape = TempoShape.Jump;
            for (int i = 0; i + 1 < Points.Count && Points[i].Time <= t; i++) shape = Points[i].Shape;
            return shape;
        }

        // A point on the line at t with the split segment's shape: a Jump or Linear map keeps its curve.
        internal void AddOnLine(double t)
        {
            Points.Add(new TempoPoint(t, BpmAt(t), ShapeAt(t)));
            Sort();
        }

        // Index of the first comment that decodes as a map, -1 if none (a copy-pasted tile 0 can hold two).
        internal static int FirstOf(IList<string> comments)
        {
            for (int i = 0; i < comments.Count; i++) if (Decode(comments[i]) != null) return i;
            return -1;
        }

        // By time; of two points at one time the later-added wins.
        internal void Sort()
        {
            var idx = new List<int>();
            for (int i = 0; i < Points.Count; i++) idx.Add(i);
            idx.Sort((x, y) => Points[x].Time != Points[y].Time ? Points[x].Time.CompareTo(Points[y].Time) : x.CompareTo(y));
            var sorted = new List<TempoPoint>();
            foreach (int i in idx)
            {
                if (sorted.Count > 0 && sorted[sorted.Count - 1].Time == Points[i].Time) sorted[sorted.Count - 1] = Points[i];
                else sorted.Add(Points[i]);
            }
            Points.Clear(); Points.AddRange(sorted);
        }

        internal TempoMap Clone()
        {
            var m = new TempoMap();
            m.Points.AddRange(Points);
            return m;
        }

        private static readonly char[] Codes = { 'J', 'L', 'I', 'O' };

        internal string Encode()
        {
            var sb = new StringBuilder(Prefix).Append(' ');
            for (int i = 0; i < Points.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(Points[i].Time.ToString("R", Inv)).Append(',')
                  .Append(Points[i].Bpm.ToString("R", Inv)).Append(',')
                  .Append(Codes[(int)Points[i].Shape]);
            }
            return sb.ToString();
        }

        // Null when the text isn't ours, is malformed, or has no points.
        internal static TempoMap Decode(string text)
        {
            if (text == null || !text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            string body = text.Substring(Prefix.Length);
            if (body.Length > 0 && body[0] != ' ') return null;
            var m = new TempoMap();
            foreach (var part in body.Split(';'))
            {
                string s = part.Trim();
                if (s.Length == 0) continue;
                var f = s.Split(',');
                if (f.Length != 3 || f[2].Length != 1) return null;
                double t, b;
                if (!double.TryParse(f[0], NumberStyles.Float, Inv, out t) || !double.TryParse(f[1], NumberStyles.Float, Inv, out b)) return null;
                int code = Array.IndexOf(Codes, f[2][0]);
                if (code < 0 || double.IsNaN(t) || double.IsInfinity(t) || !(b > 0) || double.IsInfinity(b)) return null;
                m.Points.Add(new TempoPoint(t, b, (TempoShape)code));
            }
            if (m.Points.Count == 0) return null;
            m.Sort();
            return m;
        }
    }
}
