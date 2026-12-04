// Base tempo octave vote (Sapphire/Util/BaseTempo.cs). Run:
//   mcs -out:$TMPDIR/base.exe tools/base-check/BaseTest.cs Sapphire/Util/BaseTempo.cs && mono $TMPDIR/base.exe
using System;
using Sapphire;

static class BaseTest
{
  static int fails;
  static void Check(bool c, string m) { if (!c) { fails++; Console.WriteLine("FAIL " + m); } }

  // Test stand-ins for EditorChartAnalysis.KeepsBase/FoldRatio and AudioAnalysis.ToBand.
  static bool Keeps(double r) { double l = Math.Log(r, 2); return Math.Abs(l - Math.Round(l)) < 0.002; }
  static double Fold(double r) { return r / Math.Pow(2, Math.Round(Math.Log(r, 2))); }
  static double Band(double b) { while (b < 100) b *= 2; while (b > 200) b /= 2; return b; }

  static int Walk(double[] bpm, double[] secs, out double[] raw, out int[] seg)
  {
    raw = new double[bpm.Length]; seg = new int[bpm.Length];
    return BaseTempo.Raw(bpm, secs, Keeps, Fold, Band, raw, seg);
  }

  static bool Near(double a, double b) { return Math.Abs(a - b) < 1e-9; }
  static bool All(double[] a, double v) { foreach (var x in a) if (Math.Abs(x - v) > 1e-9) return false; return true; }

  static void Main()
  {
    double[] raw; int[] seg;
    // Hz charting: a buzz at odd speeds that comes back to 400 never moves the base.
    int n = Walk(new double[] { 400, 400, 2722, 3303, 3111, 400, 400 }, new double[] { 1, 1, 0.15, 0.16, 0.2, 1, 1 }, out raw, out seg);
    Check(n == 1 && All(raw, 200), "Hz run keeps the base: segs " + n + ", raw " + string.Join(",", raw));
    // A one-tile sync at 10 BPM, back on a family member (200 = 400/2).
    n = Walk(new double[] { 400, 10.111, 200, 200 }, new double[] { 1, 5.9, 1, 1 }, out raw, out seg);
    Check(n == 1 && All(raw, 200), "sync tile keeps the base: segs " + n + ", raw " + string.Join(",", raw));
    // A real change that stays.
    n = Walk(new double[] { 200, 200, 170, 170 }, new double[] { 1, 1, 1, 1 }, out raw, out seg);
    Check(n == 2 && raw[1] == 200 && Math.Abs(raw[2] - 170) < 1e-9 && seg[2] == 1, "real change rebases: segs " + n + ", raw " + string.Join(",", raw));
    // Back too late (past 32 beats): two real changes.
    n = Walk(new double[] { 200, 170, 170, 200 }, new double[] { 1, 40, 40, 1 }, out raw, out seg);
    Check(n == 3 && Math.Abs(raw[1] - 170) < 1e-9 && Math.Abs(raw[3] - 200) < 1e-9, "long section is a real change: segs " + n + ", raw " + string.Join(",", raw));

    // A rit that returns to tempo is real tempo, not an excursion.
    double[] q3 = { 0.3, 0.3, 0.3, 0.3, 0.3, 0.3, 0.3 };
    n = Walk(new double[] { 200, 190, 180, 170, 200, 200 }, q3, out raw, out seg);
    Check(n == 5 && Near(raw[1], 190) && Near(raw[3], 170) && Near(raw[4], 200), "rit-and-return is real: segs " + n + ", raw " + string.Join(",", raw));
    // Rit then accel back (one turn) is real too.
    n = Walk(new double[] { 200, 190, 180, 170, 180, 190, 200 }, q3, out raw, out seg);
    Check(Near(raw[3], 170) && Near(raw[4], 180) && Near(raw[6], 200), "rit then accel back is real: raw " + string.Join(",", raw));
    // A wobble between two speeds stays an excursion.
    n = Walk(new double[] { 200, 190, 200, 190, 200 }, q3, out raw, out seg);
    Check(n == 1 && All(raw, 200), "two-speed wobble stays an excursion: segs " + n + ", raw " + string.Join(",", raw));
    // Ramp groups: four falling steps a tile apart.
    var ones = new double[] { 1, 1, 1, 1, 1, 1, 1 };
    Walk(new double[] { 200, 200, 190, 180, 170, 160, 160 }, ones, out raw, out seg);
    var rs = BaseTempo.Ramps(ones, raw, seg);
    Check(rs.Count == 1 && rs[0].First == 2 && rs[0].Last == 5 && Near(rs[0].From, 200) && Near(rs[0].To, 160),
          "one ramp 2..5 200->160, got " + rs.Count + (rs.Count > 0 ? " " + rs[0].First + ".." + rs[0].Last + " " + rs[0].From + "->" + rs[0].To : ""));
    // Steps 30 beats apart are separate changes, not a ramp.
    var tens = new double[] { 10, 10, 10, 10 };
    Walk(new double[] { 200, 190, 180, 170 }, tens, out raw, out seg);
    Check(BaseTempo.Ramps(tens, raw, seg).Count == 0, "far-apart steps are no ramp");

    // A slow intro written at 100, the rest at 200 (x2): the chart lives at 200.
    var k = BaseTempo.Octaves(new double[] { 100, 100, 200, 200, 200 }, new double[] { 2, 2, 5, 5, 5 },
                              new[] { 0, 0, 0, 0, 0 }, new double[] { 100, 100, 100, 100, 100 }, 1);
    Check(k[0] == 1, "half-time intro: base is the doubled tempo, got 2^" + k[0]);
    // Short x2 streams in a 150 chart stay subdivisions.
    k = BaseTempo.Octaves(new double[] { 150, 300, 150 }, new double[] { 20, 4, 20 },
                          new[] { 0, 0, 0 }, new double[] { 150, 150, 150 }, 1);
    Check(k[0] == 0, "short double-speed burst keeps the base, got 2^" + k[0]);
    // A tie keeps the level's own octave.
    k = BaseTempo.Octaves(new double[] { 100, 200 }, new double[] { 3, 3 }, new[] { 0, 0 }, new double[] { 100, 100 }, 1);
    Check(k[0] == 0, "tie keeps the raw base, got 2^" + k[0]);
    // Magic-shape ratios (x1.5) don't vote; segments vote apart.
    k = BaseTempo.Octaves(new double[] { 120, 180, 180, 90, 180, 180 }, new double[] { 1, 9, 9, 9, 1, 1 },
                          new[] { 0, 0, 0, 1, 1, 1 }, new double[] { 120, 120, 120, 90, 90, 90 }, 2);
    Check(k[0] == 0 && k[1] == 0, "x1.5 tiles don't vote; each segment on its own, got " + k[0] + "," + k[1]);

    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    Environment.Exit(fails == 0 ? 0 : 1);
  }
}
