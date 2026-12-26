using System;
using System.Collections.Generic;
using System.Globalization;

namespace Sapphire
{
    /* The line drawn under a hold that hits cut into pieces. The game starts its rainbow over with every
       piece, and no event recolours it, so off the beat each cut shows a colour jump. The pieces' own
       lines are hidden (tile opacity) and come in as the planet crosses them; until then this picture
       shows. Only the first piece's line still fades out into it, and the last one's in: those two
       hang on visible tiles. Colours and glow read off a screenshot (2026-12-26). */
    internal sealed class HoldLine
    {
        // Hue by degrees travelled; it comes round every 180.
        private static readonly double[] HueAt = { 0, 10, 18, 26, 34, 50, 58, 66, 74, 82, 90, 98, 106, 114, 122, 130, 138, 146, 180 };
        private static readonly double[] Hue = { 290, 267, 251, 238, 223, 195, 171, 150, 128, 115, 96, 77, 62, 48, 36, 22, 4, -15, -70 };
        // Opacity and whiteness by distance from the middle, in 1/158 tile.
        private static readonly double[] Glow = { 1, .98, .86, .62, .53, .50, .48, .45, .41, .37, .34, .30, .26, .21, .17, .12, .08, .05, .035, .02, .01, 0 };
        private static readonly double[] Core = { 1, .96, .72, .26, .06, 0 };
        private const double Unit = 158, Colour = 0.55;

        internal double Sweep, First, Last;   // degrees: the whole turn, the first piece, the last
        internal double Tail;                 // where the planet starts, the slide being +x and the turn clockwise
        internal double Slide, Radius, Width; // tiles; the track's scale
        internal double Turned;               // degrees the picture is turned back by
        internal bool Flip;                   // and mirrored first: an anticlockwise turn

        // A cut away from a whole number of beats, more than the half degree that keeps presses apart.
        internal static bool Seams(IList<double> cuts)
        {
            double at = 0;
            foreach (double c in cuts)
            {
                double len = c - at;
                if (Math.Abs(len - 180 * Math.Round(len / 180)) > 2) return true;
                at = c;
            }
            return false;
        }

        internal static HoldLine For(IList<double> cuts, double sweep, double tail, bool ccw, double wayX, double wayY, double radius, double width)
        {
            double slide = Math.Sqrt(wayX * wayX + wayY * wayY), turned = slide < 1e-6 ? 0 : Math.Atan2(wayY, wayX) * 180 / Math.PI;
            return new HoldLine
            {
                Sweep = sweep, First = cuts[0], Last = sweep - cuts[cuts.Count - 1], Slide = slide, Radius = radius, Width = width,
                Turned = turned, Flip = ccw, Tail = MultitrackLayout.Norm(ccw ? turned - tail : tail - turned),
            };
        }

        // The rainbow's place at d degrees: the game's own on the outer half of both end pieces, evenly between.
        internal double Phase(double d)
        {
            double a = First / 2, b = Sweep - Last / 2, off = 180 * Math.Round((Sweep - Last) / 180) - (Sweep - Last);
            return d <= a ? d : d >= b ? d + off : a + (d - a) * (b + off - a) / (b - a);
        }

        internal string Name
        {
            get
            {
                uint x = 2166136261;
                foreach (double v in new[] { 1, Sweep, First, Last, Tail, Slide * 100, Radius * 100, Width * 100 })
                    foreach (char c in v.ToString("0.0", CultureInfo.InvariantCulture) + "|") x = (x ^ c) * 16777619;
                return "sapphire-hold-" + x.ToString("x8") + ".png";
            }
        }

        private double Reach => (Glow.Length - 1) / Unit * Width;

        private void Point(double d, out double x, out double y)
        {
            double a = (Tail - d) * Math.PI / 180;
            x = Slide * d / Sweep + Radius * Math.Cos(a);
            y = Radius * Math.Sin(a);
        }

        // The picture's middle and size in tiles, from the hold's tile (before Flip and Turned).
        internal void Bounds(out double x, out double y, out double w, out double h)
        {
            double x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9;
            for (double d = 0; ; d = Math.Min(Sweep, d + 1))
            {
                double px, py;
                Point(d, out px, out py);
                x0 = Math.Min(x0, px); x1 = Math.Max(x1, px); y0 = Math.Min(y0, py); y1 = Math.Max(y1, py);
                if (d >= Sweep) break;
            }
            double m = Reach + 0.02;
            x = (x0 + x1) / 2; y = (y0 + y1) / 2; w = x1 - x0 + 2 * m; h = y1 - y0 + 2 * m;
        }

        // Straight-alpha RGBA, bottom row first.
        internal byte[] Paint(double perTile, out int w, out int h)
        {
            double cx, cy, bw, bh;
            Bounds(out cx, out cy, out bw, out bh);
            w = (int)Math.Ceiling(bw * perTile); h = (int)Math.Ceiling(bh * perTile);
            double left = cx - w / perTile / 2, low = cy - h / perTile / 2;
            var sum = new float[w * h * 4];   // colour times alpha, alpha
            var near = new float[w * h];
            var deg = new float[w * h];
            int box = (int)(Reach * perTile) + 3;
            var rgb = new double[3];
            // A quarter turn at a time: it never crosses itself, and a later one lies over an earlier.
            for (double p = 0; p < Sweep; p += 90)
            {
                double q = Math.Min(Sweep, p + 90), px, py, nx, ny, run = 0;
                Point(p, out px, out py);
                for (int i = 1; i <= 20; i++) { Point(p + (q - p) * i / 20, out nx, out ny); run += Math.Sqrt((nx - px) * (nx - px) + (ny - py) * (ny - py)); px = nx; py = ny; }
                int steps = Math.Max(1, (int)(run * perTile / 2));
                double step = (q - p) / steps;
                for (int i = 0; i < near.Length; i++) near[i] = float.MaxValue;
                for (int s = -2; s <= steps + 2; s++)
                {
                    double d = p + s * step;
                    Point(d, out px, out py);
                    double X = (px - left) * perTile, Y = (py - low) * perTile;
                    for (int j = Math.Max(0, (int)Y - box); j <= Math.Min(h - 1, (int)Y + box); j++)
                        for (int i = Math.Max(0, (int)X - box); i <= Math.Min(w - 1, (int)X + box); i++)
                        {
                            double ex = i + 0.5 - X, ey = j + 0.5 - Y;
                            float e = (float)(ex * ex + ey * ey);
                            int k = j * w + i;
                            if (e < near[k]) { near[k] = e; deg[k] = (float)d; }
                        }
                }
                for (int k = 0; k < near.Length; k++)
                {
                    if (near[k] == float.MaxValue) continue;
                    // From the nearest sample to the nearest point, along the path there.
                    double d = deg[k];
                    Point(d, out px, out py); Point(d + 0.01, out nx, out ny);
                    double tx = (nx - px) * 100, ty = (ny - py) * 100, v = Math.Sqrt(tx * tx + ty * ty);   // tiles per degree
                    double along = v < 1e-9 ? 0 : (((k % w) + 0.5) / perTile + left - px) * tx / v + ((k / w + 0.5) / perTile + low - py) * ty / v;
                    double r = Math.Sqrt(Math.Max(0, near[k] / perTile / perTile - along * along)) / Width * Unit;
                    d += v < 1e-9 ? 0 : Math.Max(-step, Math.Min(step, along / v));
                    if (d < p || d >= q || r >= Glow.Length - 1) continue;
                    double a = At(Glow, r), game = d < First ? 1 - d / First : d > Sweep - Last ? (d - Sweep + Last) / Last : 0;
                    a = game * a > 0.999 ? 0 : 1 - (1 - a) / (1 - game * a);   // with the game's line over it: a
                    double white = r >= Core.Length - 1 ? 0 : At(Core, r);
                    Rainbow(Phase(d), rgb);
                    for (int c = 0; c < 3; c++) sum[4 * k + c] = (float)((rgb[c] + (1 - rgb[c]) * white) * a + sum[4 * k + c] * (1 - a));
                    sum[4 * k + 3] = (float)(a + sum[4 * k + 3] * (1 - a));
                }
            }
            var res = new byte[sum.Length];
            for (int k = 0; k < sum.Length; k += 4)
            {
                float a = sum[k + 3];
                if (a <= 0) continue;
                for (int c = 0; c < 3; c++) res[k + c] = (byte)Math.Min(255, sum[k + c] / a * 255 + 0.5f);
                res[k + 3] = (byte)(a * 255 + 0.5f);
            }
            return res;
        }

        private static double At(double[] t, double r) { int i = (int)r; return t[i] + (t[i + 1] - t[i]) * (r - i); }

        private static void Rainbow(double phase, double[] rgb)
        {
            double d = phase - 180 * Math.Floor(phase / 180);
            int i = 0;
            while (i + 2 < HueAt.Length && d > HueAt[i + 1]) i++;
            double h = Hue[i] + (Hue[i + 1] - Hue[i]) * (d - HueAt[i]) / (HueAt[i + 1] - HueAt[i]);
            for (int c = 0; c < 3; c++)
            {
                // Red, green and blue sit 120 degrees apart: full within 60 of their own hue, gone past 120.
                double off = Math.Abs(MultitrackLayout.Norm(h - 120 * c + 180) - 180);
                rgb[c] = 1 - Colour + Colour * Math.Max(0, Math.Min(1, 2 - off / 60));
            }
        }
    }
}
