// Offline check for the grace insert, stack and pseudo-along-path math — no game needed:
//   mcs -out:$TMPDIR/ch.exe tools/chord-check/ChordTest.cs Sapphire/Util/ChordMath.cs && mono $TMPDIR/ch.exe
// Prints ALL PASS or each failure.
using System; using System.Collections.Generic; using Sapphire;
static class T {
  static int fails = 0;
  static void Check(bool c, string m) { if (!c) { fails++; Console.WriteLine("FAIL " + m); } }
  static bool Near(double a, double b) { double d = ((a - b) % 360 + 540) % 360 - 180; return Math.Abs(d) < 1e-3; }
  // Sweep of every floor 1..n-1 as the game plays it: a Twirl on floor i flips floor i's own spin;
  // after a midspin the entry is the last real exit (no +180); a midspin itself sweeps 0.
  static double[] Sweeps(List<float> a, HashSet<int> tw, bool startCcw) {
    var s = new double[a.Count]; bool ccw = startCcw;
    for (int i = 1; i < a.Count; i++) {
      if (tw.Contains(i)) ccw = !ccw;
      if (a[i] == 999f) continue;
      double e = a[i - 1] == 999f ? a[i - 2] : a[i - 1] + 180.0;
      double x = (ccw ? a[i] - e : e - a[i]) % 360.0; if (x < 0) x += 360; if (x < 1e-6) x = 360;
      s[i] = x;
    }
    return s;
  }
  static List<int> All(List<float> a) { var l = new List<int>(); for (int i = 0; i <= a.Count; i++) l.Add(i); return l; }
  static bool Same(List<float> a, params float[] want) { if (a.Count != want.Length) return false; for (int i = 0; i < want.Length; i++) if (!Near(a[i], want[i]) || (want[i] == 999f) != (a[i] == 999f)) return false; return true; }
  static bool CcwAt(HashSet<int> tw, bool startCcw, int i) { bool c = startCcw; for (int k = 1; k <= i; k++) if (tw.Contains(k)) c = !c; return c; }
  static void Stack(string name, float[] start, int x, int hits, double eps, bool startCcw, int[] twirls) {
    var a = new List<float>(start); var tw = new HashSet<int>(twirls);
    var before = Sweeps(a, tw, startCcw);
    Check(ChordMath.Stack(a, x, CcwAt(tw, startCcw, x), hits, eps), name + ": applied");
    int n = hits - 1; bool mid = n % 2 == 1; int added = n - 1 + (mid ? 1 : 0) + 1;
    Check(a.Count == start.Length + added, name + ": adds " + added + " floors, got " + (a.Count - start.Length));
    if (a.Count != start.Length + added) return;
    var tw2 = new HashSet<int>(); foreach (var t in tw) tw2.Add(t > x ? t + added : t);
    var after = Sweeps(a, tw2, startCcw);
    for (int k = 1; k < x; k++) Check(a[k] == start[k] && Near(after[k], before[k]), name + ": floor " + k + " untouched");
    for (int k = 0; k < n; k++) Check(Near(after[x + k], eps), name + ": stack hit " + k + " sweeps " + after[x + k]);
    Check(mid == (a[x + n] == 999f), name + ": midspin only for an odd stack");
    int land = x + added;
    Check(a[land] == start[x], name + ": landing keeps the old facing");
    Check(Near(after[land], before[x] - n * eps), name + ": landing sweeps " + after[land] + " want " + (before[x] - n * eps));
    for (int k = x + 1; k < start.Length; k++)
      Check(a[k + added] == start[k] && Near(after[k + added], before[k]), name + ": later floor " + k + " unchanged");
  }
  static void Case(string name, float[] start, int i, double g, bool flip, bool startCcw, int[] twirls) {
    Case(name, start, i, 2, g, flip, startCcw, twirls);
  }
  // A flip of `keys` hits: keys-1 tiles sweep g, the last sweeps what is left; every later floor keeps its sweep.
  static void Case(string name, float[] start, int i, int keys, double g, bool flip, bool startCcw, int[] twirls) {
    var a = new List<float>(start); var tw = new HashSet<int>(twirls);
    var before = Sweeps(a, tw, startCcw);
    bool ccwAtI = startCcw; for (int k = 1; k <= i; k++) if (tw.Contains(k)) ccwAtI = !ccwAtI;
    int add = keys - 1;
    Check(ChordMath.Grace(a, i, ccwAtI, keys, g, flip), name + ": applied");
    var tw2 = new HashSet<int>(); foreach (var t in tw) tw2.Add(t > i ? t + add : t);
    if (flip && !tw2.Remove(i)) tw2.Add(i);
    var after = Sweeps(a, tw2, startCcw);
    Check(a.Count == start.Length + add, name + ": " + add + " tile(s) added");
    if (a.Count != start.Length + add) return;
    for (int k = 1; k < i; k++) Check(Near(after[k], before[k]) && a[k] == start[k], name + ": floor " + k + " untouched");
    for (int k = 0; k < add; k++) Check(Near(after[i + k], g), name + ": hit " + (k + 1) + " sweep " + after[i + k]);
    Check(Near(after[i + add], before[i] - add * g), name + ": landing sweep " + after[i + add] + " want " + (before[i] - add * g));
    for (int k = i + 1; k < start.Length; k++)
      Check(Near(after[k + add], before[k]), name + ": later floor " + k + " keeps sweep " + before[k] + " got " + after[k + add]);
  }
  /* Pseudo along a path the way ChordInsert.Along runs it: high to low, the insert shifts later
     Twirls up one, then Twirls toggle on (new tile, tile after), or on (tile, new tile) when the
     pseudo only fits tile i's sweep with tile i's spin flipped. Every old tile must keep its facing
     and sweep; each pair must open to the inside of the bend ([g, g + |r|]) or, `outside`, the
     other way ([g, g − |r|]). The level's last tile (index start.Length) carries on the turn of the
     tile before it and gets one new tile after it. */
  static void Along(string name, float[] start, int[] sel, double g, bool outside, bool startCcw, int[] twirls, double[][] want) {
    var a = new List<float>(start); var tw = new HashSet<int>(twirls);
    var before = Sweeps(a, tw, startCcw);
    var order = new List<int>(sel); order.Sort(); order.Reverse();
    foreach (int i in order) {
      bool ccw = CcwAt(tw, startCcw, i);
      double[] p = ChordMath.AlongPath(a, i, ccw, g, outside);
      Check(p != null, name + ": tile " + i + " refused"); if (p == null) return;
      double own = ((ccw ? a[i] - a[i - 1] - 180 : a[i - 1] + 180 - a[i]) % 360 + 360) % 360;
      bool twTile = !Near(own, p[0]);
      var moved = new HashSet<int>(); foreach (int t in tw) moved.Add(t > i ? t + 1 : t); tw = moved;
      foreach (int t in twTile ? new[] { i, i + 1 } : new[] { i + 1, i + 2 })
        if (t <= a.Count && !tw.Remove(t)) tw.Add(t);
    }
    var after = Sweeps(a, tw, startCcw);
    Check(a.Count == start.Length + sel.Length, name + ": " + a.Count + " angles, want " + (start.Length + sel.Length));
    var map = new int[start.Length + 1]; int shift = 0;   // old floor -> new floor
    for (int j = 0; j <= start.Length; j++) { map[j] = j + shift; if (Array.IndexOf(sel, j) >= 0) shift++; }
    for (int j = 1; j <= start.Length; j++) {
      int k = map[j]; bool picked = Array.IndexOf(sel, j) >= 0, end = j == start.Length;
      if (!end) Check(Near(a[picked ? k + 1 : k], start[j]), name + ": tile " + j + " lost its facing");
      if (!picked) { if (!end) Check(Near(after[k], before[j]), name + ": tile " + j + " sweeps " + after[k] + ", was " + before[j]); continue; }
      double r = Math.Abs(180 - before[end ? j - 1 : j]), b = outside ? -r : r;
      double gg = g > 0 ? g : (90 - b) / 2;
      Check(Near(after[k], gg) && (end || Near(after[k + 1], gg + b)),
        name + ": tile " + j + " pair " + after[k] + " + " + (end ? "end" : after[k + 1].ToString()) + ", want " + gg + " + " + (gg + b));
    }
    if (want != null) for (int w = 0; w < want.Length; w++)
      Check(Near(after[(int)want[w][0]], want[w][1]), name + ": floor " + want[w][0] + " sweeps " + after[(int)want[w][0]] + ", want " + want[w][1]);
  }
  static double Fill(float[] start, int[] sel, bool outside) => ChordMath.HalfBeatAngle(new List<float>(start), new List<int>(sel), outside);
  static void Main() {
    var line = new float[] { 0, 0, 0, 0, 0, 0 };
    Case("straight CW", line, 2, 30, false, false, new int[0]);
    var a = new List<float>(line); ChordMath.Grace(a, 2, false, 2, 30, false);
    Check(a[2] == 150f && a[3] == 180f && a[4] == 180f, "matches haneul's 0 0 150 180 180");
    Case("straight CW, other side", line, 2, 30, true, false, new int[0]);
    Case("straight CCW, other side", line, 2, 30, true, true, new int[0]);
    var b = new List<float>(line); ChordMath.Grace(b, 2, true, 2, 30, true);
    Check(b[2] == 150f && b[3] == 180f && b[4] == 180f, "matches haneul's twirled 0 0 150t 180 180");
    var bend = new float[] { 0, 0, 90, 45, 300, 300, 120, 10 };
    Case("turns after, CW", bend, 1, 22.5, false, false, new[] { 5 });
    Case("turns after, flipped", bend, 1, 15, true, false, new[] { 5, 6 });
    Case("on a 90 tile", bend, 2, 30, false, false, new int[0]);
    Case("on an existing twirl", bend, 3, 30, true, false, new[] { 3 });
    var mid = new List<float>(new float[] { 0, 0, 0, 999, 180, 180 });
    Check(ChordMath.Grace(mid, 4, false, 2, 30, false) == false, "refuses the tile after a midspin");
    Check(ChordMath.Grace(new List<float>(line), 0, false, 2, 30, false) == false, "refuses floor 0");
    Check(ChordMath.Grace(new List<float>(new float[] { 0, 0, 150 }), 2, false, 2, 30, false) == false, "refuses a sweep of 30 or less");
    var withMid = new List<float>(new float[] { 0, 0, 0, 0, 999, 180, 180 });
    Check(ChordMath.Grace(withMid, 1, false, 2, 30, false) && withMid[5] == 999f, "keeps a later midspin");
    // Flips with more keys: an even count turns the path round; keys x angle must stay under 180.
    Case("4 keys straight CW", line, 2, 4, 30, false, false, new int[0]);
    Case("4 keys other side", line, 2, 4, 30, true, false, new int[0]);
    Case("4 keys CCW other side", line, 2, 4, 40, true, true, new int[0]);
    Case("4 keys on a 90 tile", bend, 2, 4, 22.5, false, false, new int[0]);
    Case("6 keys, turns after", bend, 1, 6, 15, true, false, new[] { 5, 6 });
    Check(!ChordMath.Grace(new List<float>(line), 2, false, 3, 30, false), "refuses an odd key count");
    Check(!ChordMath.Grace(new List<float>(line), 2, false, 6, 30, false), "refuses keys x angle = 180");
    Check(!ChordMath.Grace(new List<float>(bend), 2, false, 4, 30, false), "refuses 3 gaps of 30 on a 90 sweep");
    // Stacks: the tile turns into near-instant hairpins; an odd stack closes on a midspin.
    var kisa = new float[] { 0, 0, 0, 315, 135, 135 };
    Stack("kisaragi 8 hits", kisa, 3, 8, 0.1, false, new int[0]);
    var k8 = new List<float>(kisa); ChordMath.Stack(k8, 3, false, 8, 0.1);
    Check(Near(k8[3], 179.9) && Near(k8[4], 359.8) && Near(k8[9], 179.3) && k8[10] == 999f && k8[11] == 315f,
          "matches Kisaragi's 0 179.9 359.8 ... 1259.3 M 315");
    Stack("3 hits, no midspin", kisa, 3, 3, 1, false, new int[0]);
    Stack("2 hits = 30 M 150", line, 2, 2, 30, false, new int[0]);
    Stack("CCW with twirls around", bend, 2, 6, 0.5, false, new[] { 2, 5 });
    Stack("on a twirled tile", bend, 4, 5, 1, true, new[] { 4 });
    Check(!ChordMath.Stack(new List<float>(line), 2, false, 8, 30), "refuses a stack wider than the sweep");
    Check(!ChordMath.Stack(new List<float>(line), 2, false, 1, 0.1), "refuses one hit");
    Check(!ChordMath.Stack(new List<float>(new float[] { 0, 0, 999, 180, 180 }), 3, false, 4, 0.1), "refuses the tile after a midspin");
    // Retune: the pseudo tool's midspin pseudo on floor 2 of a straight line is [tap, 999] after it
    // (30° = 150 M); retuning to 15° re-aims only the taps and never bends the line before them.
    var m2 = new List<float>(new float[] { 0, 0, 150, 999, 0, 0, 0, 0 });
    Check(ChordMath.Retune(m2, All(m2), 15) == 1, "retunes a 2-key midspin pseudo");
    Check(Same(m2, 0, 0, 165, 999, 0, 0, 0, 0), "2-key midspin pseudo 30 to 15: " + string.Join(" ", m2));
    var s2 = Sweeps(m2, new HashSet<int>(), false);
    Check(Near(s2[2], 15) && Near(s2[4], 165), "2-key hits 15 apart, landing 165");
    var m3 = new List<float>(new float[] { 0, 0, 210, 999, 240, 999, 0, 0 });
    Check(ChordMath.Retune(m3, All(m3), 15) == 1, "retunes a 3-key CCW midspin pseudo");
    Check(Same(m3, 0, 0, 195, 999, 210, 999, 0, 0), "3-key CCW 30 to 15: " + string.Join(" ", m3));
    var s3 = Sweeps(m3, new HashSet<int>(), true);
    Check(Near(s3[2], 15) && Near(s3[4], 15) && Near(s3[6], 150), "3-key CCW hits 15, 15, landing 150");
    var wide = new List<float>(new float[] { 0, 0, 210, 999, 240, 999, 0, 0 });
    Check(ChordMath.Retune(wide, All(wide), 90) == 0 && wide[2] == 210f, "refuses taps that reach 180");
    // Up/Down: a clockwise tile opens its pseudo to the left of travel; the other side is the same
    // build mirrored, with a Twirl on its first tile and one right after it, and every sweep holds.
    Check(!ChordMath.WrongSide(0, false, true) && ChordMath.WrongSide(0, false, false), "east CW opens up");
    Check(ChordMath.WrongSide(0, true, true), "east CCW opens down");
    Check(ChordMath.WrongSide(180, false, true) && !ChordMath.WrongSide(180, true, true), "west CW opens down, CCW up");
    Check(!ChordMath.WrongSide(90, false, true), "north: left of travel counts as up");
    Check(ChordMath.Straight(new List<float>(new float[] { 0, 0, 0 }), 2) && ChordMath.Straight(new List<float>(new float[] { 0, 0, 180 }), 2)
          && !ChordMath.Straight(new List<float>(new float[] { 0, 0, 90 }), 2), "straight = exit in line with entry");
    var road = new float[] { 0, 0, 0, 0, 90, 90, 300, 300 };
    var up = new List<float>(road); ChordMath.Stack(up, 2, false, 3, 10);
    var dn = new List<float>(road); ChordMath.Stack(dn, 2, true, 3, 10);
    int addK = dn.Count - road.Length;
    var sUp = Sweeps(up, new HashSet<int>(), false);
    var sDn = Sweeps(dn, new HashSet<int> { 2, 2 + addK + 1 }, false);
    bool keepSame = true; for (int k = 1; k < up.Count; k++) if (!Near(sUp[k], sDn[k])) keepSame = false;
    Check(keepSame && Near(dn[2], 360 - up[2]), "keep direction mirrored + twirl back: every sweep holds");
    var mUp = new List<float>(new float[] { 0, 0, 150, 999, 120, 999, 0, 0, 90, 90 });
    var mDn = new List<float>(new float[] { 0, 0, 210, 999, 240, 999, 0, 0, 90, 90 });
    var smUp = Sweeps(mUp, new HashSet<int>(), false);
    var smDn = Sweeps(mDn, new HashSet<int> { 2, 7 }, false);
    bool midSame = true; for (int k = 1; k < mUp.Count; k++) if (!Near(smUp[k], smDn[k])) midSame = false;
    Check(midSame, "midspin mirrored + twirl back: every sweep holds");
    var fold = new List<float>(new float[] { 0, 0, 150, 180, 180 });
    Check(ChordMath.Retune(fold, All(fold), 15) == 1 && Same(fold, 0, 0, 165, 180, 180), "retunes a 2-tile fold: " + string.Join(" ", fold));
    // Pseudo along a path. The video's run: 8 tiles per half turn (157.5) with 33.75 pseudos.
    var curve = new float[10]; for (int k = 0; k < 10; k++) curve[k] = (float)((k * 22.5) % 360);
    var all = new[] { 1, 2, 3, 4, 5, 6, 7, 8 };
    Along("video 157.5 + 33.75", curve, all, 33.75, false, false, new int[0],
      new[] { new double[] { 1, 33.75 }, new double[] { 2, 56.25 }, new double[] { 3, 33.75 }, new double[] { 16, 56.25 } });
    Along("Angle pre-filled to half a beat on the same curve", curve, all, Fill(curve, all, false), false, false, new int[0], null);
    Along("outside", curve, all, 45, true, false, new int[0], null);
    Along("outside, Angle pre-filled", curve, all, Fill(curve, all, true), true, false, new int[0], null);
    Along("CCW curve, Twirl already on tile 3", curve, all, 30, false, true, new[] { 3 }, null);
    Along("gaps in the selection", curve, new[] { 2, 3, 6 }, 30, false, false, new int[0], null);
    Along("outside, gaps", curve, new[] { 2, 8 }, 30, true, true, new int[0], null);
    // The level's last tile: no sweep of its own, so it carries on the curve and gets one new tile.
    Along("end tile alone", curve, new[] { 10 }, 30, false, false, new int[0], null);
    Along("run to the end tile, Angle pre-filled", curve, new[] { 7, 8, 9, 10 }, Fill(curve, new[] { 7, 8, 9, 10 }, false), false, false, new int[0], null);
    Along("end tile, outside", curve, new[] { 9, 10 }, 45, true, true, new int[0], null);
    // The snake in the user's screenshot: straight runs joined by 90° corners. Without a Twirl the
    // left-hand corners sweep 270 (they turn against the spin); a 90° pseudo still fits inside.
    var snake = new float[] { 0, 0, 0, 0, 90, 180, 180, 180, 90, 0, 0, 0 };
    var snakeAll = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
    Along("snake corners, 90° pseudos", snake, new[] { 4, 5, 8, 9 }, 90, false, false, new int[0], null);
    Along("snake, 90° pseudos", snake, snakeAll, 90, false, false, new int[0], null);
    Along("snake with the corner Twirl, 90° pseudos", snake, snakeAll, 90, false, false, new[] { 8 }, null);
    Along("snake, Angle pre-filled", snake, snakeAll, Fill(snake, snakeAll, false), false, false, new int[0], null);
    Check(ChordMath.Pair(90, 0, false) == null && ChordMath.Pair(270, 0, false) == null,
      "a 90° corner has no half-beat pseudo: it is already half a beat, so the pseudo would be 0°");
    Check(Near(Fill(curve, all, false), 33.75) && Near(Fill(curve, all, true), 56.25),
      "pre-fill on the 8-tile half circle: 33.75 inside, 56.25 outside");
    Check(Near(Fill(snake, new[] { 6, 4, 5 }, false), 45), "pre-fill skips corners to the first tile that has a half-beat angle: " + Fill(snake, new[] { 6, 4, 5 }, false));
    Check(double.IsNaN(Fill(snake, new[] { 4, 5 }, false)), "no pre-fill when every tile is a 90° corner");
    Check(ChordMath.Pair(90, 90, true) == null, "a 90° pseudo can't open outside a 90° corner (partner 0°)");
    var tight = new float[] { 0, 0, 30, 75, 135, 210, 270 };   // bends 0, 30, 45, 60, 75, 60
    Along("tightening curve, first tile's half-beat angle", tight, new[] { 1, 2, 3, 4, 5, 6 }, Fill(tight, new[] { 1, 2, 3, 4, 5, 6 }, false), false, false, new int[0], null);
    Check(Near(ChordMath.Pair(157.5, 0, false)[0], 33.75) && Near(ChordMath.Pair(150, 0, false)[0], 30) && Near(ChordMath.Pair(135, 0, false)[0], 22.5),
      "half beat is 33.75 / 30 / 22.5 for 8 / 6 / 4 tiles per half turn");
    Check(ChordMath.Pair(157.5, 1, true) == null, "mirrored 1° pseudo on a 22.5 bend can't fit (1 − 22.5 < 0)");
    Check(ChordMath.Pair(80, 0, false) == null, "half beat needs a sweep over 90");
    var spun = new List<float>(new float[] { 0, 0, 999, 90, 90 });
    Check(ChordMath.AlongPath(spun, 3, false, 30, false) == null && spun.Count == 5, "refuses the tile after a midspin");
    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
  }
}
