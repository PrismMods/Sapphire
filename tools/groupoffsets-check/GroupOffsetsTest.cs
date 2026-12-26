// Offsets that keep turned groups of tiles in one piece (Sapphire/Editor/Events/GroupOffsets.cs). Run:
//   mcs -r:System.Numerics.dll -out:$TMPDIR/go.exe tools/groupoffsets-check/GroupOffsetsTest.cs Sapphire/Editor/Events/GroupOffsets.cs && mono $TMPDIR/go.exe
// Prints ALL PASS or each failure.
using System;
using System.Numerics;
using Sapphire;

static class GroupOffsetsTest
{
  static int fails;
  static void Check(bool c, string m) { if (!c) { fails++; Console.WriteLine("FAIL " + m); } }
  static Complex J(double deg) { return Complex.FromPolarCoordinates(1, deg * Math.PI / 180); }

  // Where the game draws each tile: its own steps, plus carried and just-this-tile offsets.
  static Complex[] Draw(double[] sx, double[] sy, bool[] just, double[] ox, double[] oy)
  {
    var p = new Complex[sx.Length];
    Complex path = 0, carry = 0;
    for (int i = 0; i < p.Length; i++)
    {
      if (i > 0) path += new Complex(sx[i], sy[i]);
      var own = carry + new Complex(ox[i], oy[i]);
      p[i] = path + own;
      if (!just[i]) carry = own;
    }
    return p;
  }

  static void Run(string name, double[] facing, int groups, double turn0, double turn, Func<int, double> size, double gap, Func<int, bool> justThis, Complex own)
  {
    int n = facing.Length, count = n * groups;
    double[] sx = new double[count], sy = new double[count], rot = new double[count], ox = new double[count], oy = new double[count];
    var just = new bool[count];
    for (int i = 0; i < count; i++)
    {
      var step = J(facing[(i + n - 1) % n]) * size(i / n);   // along the previous tile's facing, as long as this tile's radius
      if (i > 0) { sx[i] = step.Real; sy[i] = step.Imaginary; }
      rot[i] = turn0 + turn * (i / n);
      just[i] = justThis(i);
    }
    ox[0] = own.Real; oy[0] = own.Imaginary;
    GroupOffsets.Solve(sx, sy, rot, just, n, gap, ox, oy);
    var p = Draw(sx, sy, just, ox, oy);

    Check((p[0] - own).Magnitude < 1e-9, name + ": first tile moved");
    for (int i = 1; i < count; i++)
    {
      // The planets leave tile i-1 along its turned facing, one radius out.
      var lands = p[i - 1] + J(facing[(i - 1) % n] + rot[i - 1]) * size(i / n) * (i % n == 0 ? gap : 1);
      Check((p[i] - lands).Magnitude < 1e-9, name + ": tile " + i + " is off the planets' path by " + (p[i] - lands).Magnitude);
    }
    for (int g = 1; g < groups; g++)
      for (int k = 1; k < n; k++)
      {
        var want = (p[k] - p[0]) * J(turn * g) * size(g) / size(0);
        Check((p[g * n + k] - p[g * n] - want).Magnitude < 1e-9, name + ": group " + g + " lost its shape");
      }
  }

  static void Main()
  {
    double[] steps = { 180, 270, 180 };   // 180 90t 90t
    Run("curved steps", steps, 8, 157.5, -22.5, g => 2 - g / 7.0, 1.6, i => false, Complex.Zero);
    Run("just this tile", steps, 8, 157.5, -22.5, g => 2 - g / 7.0, 1.6, i => true, new Complex(3, -2));
    Run("mixed carry", steps, 5, 0, 30, g => 1, 1, i => i % 3 == 1, new Complex(1, 1));
    Run("single tiles", new double[] { 0 }, 16, 0, -22.5, g => 1, 1, i => false, new Complex(-1, 0));

    double[] sx = { 0, 1, 1 }, sy = { 0, 0, 0 }, ox = new double[3], oy = new double[3];
    GroupOffsets.Solve(sx, sy, new double[3], new bool[3], 1, 1, ox, oy);
    Check(ox[1] == 0 && ox[2] == 0 && oy[1] == 0 && oy[2] == 0, "nothing turned, yet offsets were written");
    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    Environment.Exit(fails == 0 ? 0 : 1);
  }
}
