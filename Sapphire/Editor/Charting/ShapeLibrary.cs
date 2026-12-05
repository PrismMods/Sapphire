namespace Sapphire
{
    /* Shape content. A shape is a BASE ANGLE (a charter sum) subdivided by KEY COUNT k into a
       pseudo UNIT: an nk pseudo is k tiles whose RELATIVE charters SUM to the base. The default
       decomposition is (k−1) grace 30s + a remainder (base − 30·(k−1)), but a KeyVariant may carry
       an explicit UnitOverride (e.g. 90° · 2-key = 33.75 / 56.25) and/or an N (default repeat).

       Inserting REPEATS the unit n times. The generic default n is 360 / gcd(360−base, 360) — the
       count that closes the base's 2-key star (90°→4, 120°→3, 240°→3, 270°→4) — overridable per
       variant.

       StepKind/PseudoStep remain only for ShapePathGraphic's renderer; the panel drives the preview
       through SetPath built from these. */
    internal enum StepKind { Tap, Midspin, Abs }

    internal struct PseudoStep
    {
        public double Angle;
        public StepKind Kind;
        public bool Swirl;
        public bool SwirlBlue;   // preview only: true = blue (CCW) swirl, false = red (CW)
        public PseudoStep(double angle, StepKind kind = StepKind.Tap, bool swirl = false)
        { Angle = angle; Kind = kind; Swirl = swirl; SwirlBlue = false; }
    }

    internal class KeyVariant
    {
        public readonly int K;
        public readonly double[] UnitOverride;   // null = generic decomposition
        public readonly bool[] TwirlMask;        // null = every tile twirls iff TwirlEvery(k)
        public readonly int NOverride;           // 0 = generic default n
        public KeyVariant(int k, double[] unit = null, bool[] twirls = null, int n = 0)
        { K = k; UnitOverride = unit; TwirlMask = twirls; NOverride = n; }
    }

    internal class ShapeDef
    {
        public readonly double Base;
        public readonly KeyVariant[] Variants;
        public string Category;
        public string Label;   // a figure's name instead of its angle sum
        public ShapeDef(double baseAngle, params KeyVariant[] variants) { Base = baseAngle; Variants = variants; }

        public string Name => Label ?? Base.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "°";

        private int GenericDefaultN
        {
            get { int d = ((int)System.Math.Round(Base)) % 360; int g = Gcd(360 - d, 360); return g == 0 ? 1 : 360 / g; }
        }

        public int DefaultN(int k)
        {
            foreach (var v in Variants) if (v.K == k && v.NOverride > 0) return v.NOverride;
            return GenericDefaultN;
        }

        // RELATIVE charters of the k-key unit (the user's notation, e.g. 30 90): the variant's
        // explicit override if any, else (k−1) grace 30s + a remainder that sums to Base.
        public double[] Unit(int k)
        {
            foreach (var v in Variants)
                if (v.K == k && v.UnitOverride != null) return (double[])v.UnitOverride.Clone();
            if (k < 1) k = 1;
            var u = new double[k];
            for (int i = 0; i < k - 1; i++) u[i] = 30.0;
            u[k - 1] = Base - 30.0 * (k - 1);
            return u;
        }

        // Default twirl for a variant with no explicit mask: a 2-key pseudo twirls both tiles when
        // that traces the gentler turn (90°→−30°, 120°→−60°); 240/270 and higher-k stay no-twirl.
        public bool TwirlEvery(int k)
        {
            if (k != 2) return false;
            return System.Math.Abs(Norm180(60 - Base)) < System.Math.Abs(Norm180(360 - Base));
        }

        // Per-tile twirl mask: the variant's explicit TwirlMask if set (e.g. 240° · 3k = t t .),
        // else every tile = TwirlEvery(k).
        public bool[] Twirls(int k)
        {
            foreach (var v in Variants)
                if (v.K == k && v.TwirlMask != null) return v.TwirlMask;
            bool tw = TwirlEvery(k);
            var m = new bool[k];
            for (int i = 0; i < k; i++) m[i] = tw;
            return m;
        }

        private static double Norm180(double a) { a %= 360.0; if (a > 180) a -= 360; if (a < -180) a += 360; return a; }

        private static int Gcd(int a, int b)
        { a = System.Math.Abs(a); b = System.Math.Abs(b); while (b != 0) { int t = a % b; a = b; b = t; } return a; }
    }

    internal static class ShapeLibrary
    {
        // Each entry is a base angle with the key variants it offers — angles AND per-tile twirls
        // hardcoded per variant (these shapes don't share one rule). Add a row = add a shape.
        internal static readonly ShapeDef[] All =
        {
            // 이하늘's charting guide (YouTube NcRde5kmTQ4); n = one half turn, as built there.
            // Curved path: n tiles per half turn at 180 − 180/n.
            Curve("8 per half turn · 157.5°", 157.5, 8), Curve("12 per half turn · 165°", 165, 12),
            Curve("16 per half turn · 168.75°", 168.75, 16), Curve("32 per half turn · 174.375°", 174.375, 32),
            // Pseudo along a curve turning r per tile: pairs [a, a + r], every tile twirled.
            // a = (90 − r)/2 makes each pair half a beat (the first three).
            PseudoCurve("22.5° pseudo · 4 per half turn", 22.5, 67.5, 4),
            PseudoCurve("30° pseudo · 6 per half turn", 30, 60, 6),
            PseudoCurve("33.75° pseudo · 8 per half turn", 33.75, 56.25, 8),
            PseudoCurve("30° pseudo · 3 per half turn", 30, 90, 3),
            PseudoCurve("30° pseudo · 16 per half turn", 30, 41.25, 16),
            // Untwirled [30, x] pairs: each turns 360 − sum, so n of them close a figure. The circles
            // are from 이하늘's charts (tuforums creator 2085); 348.75 traces the same path as the
            // 16-per-half-turn pseudo curve, but each pair lasts ~2 beats instead of 0.4.
            Polygon("Triangle · 240°", 210, 3), Polygon("Square · 270°", 240, 4),
            Polygon("Circle of 24 · 345°", 315, 24), Polygon("Circle of 32 · 348.75°", 318.75, 32),
            // Triplet 3-chords: a group sums to 240 (4/3 beat). Twirls on the group's 1st and 2nd
            // tile bend it 60 − 2a. The 15+15 bend (15 15 210) is left out: the builder flips
            // spin AFTER a twirled tile, which matches the game only when every tile after the
            // first twirl is twirled or 180.
            Triplet("Triplet ring", 30, 30, false), Triplet("Triplet line", 30, 30, true),
            Triplet("Triplet curve 15+45", 15, 45, true),
        };

        private static ShapeDef Curve(string label, double angle, int n) =>
            new ShapeDef(angle, new KeyVariant(1, new[] { angle }, new[] { false }, n)) { Label = label, Category = ShapeStore.CurvesCat };

        private static ShapeDef PseudoCurve(string label, double a, double b, int n) =>
            new ShapeDef(a + b, new KeyVariant(2, new[] { a, b }, new[] { true, true }, n))
            { Label = label, Category = ShapeStore.PseudoCurvesCat };

        private static ShapeDef Polygon(string label, double b, int n) =>
            new ShapeDef(30 + b, new KeyVariant(2, new[] { 30, b }, new[] { false, false }, n))
            { Label = label, Category = ShapeStore.PolygonsCat };

        private static ShapeDef Triplet(string label, double a, double b, bool twirled) =>
            new ShapeDef(240, new KeyVariant(3, new[] { a, b, 240 - a - b }, new[] { twirled, twirled, false }, 6))
            { Label = label, Category = ShapeStore.TripletsCat };
    }
}
