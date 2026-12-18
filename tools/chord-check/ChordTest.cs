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
  /* Pseudo along a path the way ChordInsert.Along runs it: consecutive picked tiles form runs,
     high to low; Twirls on a run's tiles come off, later ones shift up by the run's length, the
     layout's go on, and one toggles on the tile after the run when the spin leaving it changed.
     Every picked tile must become [g, S - g] and every other tile keep its sweep. */
  static List<float> Along(string name, float[] start, int[] sel, double g, ChordMath.AlongTwirls layout, bool first, bool startCcw, int[] twirls, HashSet<int> twOut = null) {
    var a = new List<float>(start); var tw = new HashSet<int>(twirls);
    var before = Sweeps(a, tw, startCcw);
    var s = new List<int>(sel); s.Sort();
    var runs = new List<int[]>();
    for (int k = 0; k < s.Count; ) { int j = k; while (j + 1 < s.Count && s[j + 1] == s[j] + 1) j++; runs.Add(new[] { s[k], s[j] }); k = j + 1; }
    runs.Reverse();
    foreach (var r in runs) {
      int i0 = r[0], i1 = r[1], n = i1 - i0 + 1;
      var cur = Sweeps(a, tw, startCcw);
      var sw = new double[n]; for (int k = 0; k < n; k++) sw[k] = cur[i0 + k];
      bool ccwIn = CcwAt(tw, startCcw, i0 - 1), ccwOld = CcwAt(tw, startCcw, i1);
      var moved = new HashSet<int>(); foreach (int t in tw) { if (t > i1) moved.Add(t + n); else if (t < i0) moved.Add(t); } tw = moved;
      bool[] f;
      bool ccwOut = ChordMath.AlongRun(a, i0, i1, sw, ccwIn, g, layout, first, out f);
      for (int k = 0; k < f.Length; k++) if (f[k]) tw.Add(i0 + k);
      int after = i1 + n + 1;
      if (ccwOut != ccwOld && after <= a.Count && !tw.Remove(after)) tw.Add(after);
    }
    var res = Sweeps(a, tw, startCcw);
    Check(a.Count == start.Length + sel.Length, name + ": " + a.Count + " angles, want " + (start.Length + sel.Length));
    int shift = 0;
    for (int j = 1; j < start.Length; j++) {
      int k = j + shift; bool picked = Array.IndexOf(sel, j) >= 0;
      if (!picked) { Check(Near(res[k], before[j]), name + ": tile " + j + " sweeps " + res[k] + ", was " + before[j]); continue; }
      Check(Near(res[k], g) && Near(res[k + 1], before[j] - g),
        name + ": tile " + j + " pair " + res[k] + " + " + res[k + 1] + ", want " + g + " + " + (before[j] - g));
      shift++;
    }
    if (twOut != null) foreach (int t in tw) twOut.Add(t);
    return a;
  }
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
    // Pseudo along a path keeps every tile's timing: four 90s with 30-degree pseudos play 30 60 x4.
    var sq = new float[] { 0, 90, 180, 270, 0, 90, 180 };   // CW, every floor sweeps 90
    var sqSel = new[] { 1, 2, 3, 4 };
    foreach (ChordMath.AlongTwirls lay in Enum.GetValues(typeof(ChordMath.AlongTwirls)))
      foreach (bool first in new[] { false, true })
        foreach (bool ccw in new[] { false, true })
          Along("90s, 30 pseudos, " + lay + (first ? ", first twirled" : "") + (ccw ? ", CCW" : ""), sq, sqSel, 30, lay, first, ccw, new int[0]);
    var twAll = new HashSet<int>();
    Along("all-tile layout, first off", sq, sqSel, 30, ChordMath.AlongTwirls.All, false, false, new int[0], twAll);
    for (int k = 2; k <= 8; k++) Check(twAll.Contains(k), "all-tile layout twirls floor " + k);
    Check(!twAll.Contains(1), "first tile left alone when first is off");
    var curve = new float[10]; for (int k = 0; k < 10; k++) curve[k] = (float)((k * 22.5) % 360);
    Along("157.5 curve, 33.75", curve, new[] { 1, 2, 3, 4, 5, 6, 7, 8 }, 33.75, ChordMath.AlongTwirls.All, false, false, new int[0]);
    Along("gaps in the selection", curve, new[] { 2, 3, 6 }, 30, ChordMath.AlongTwirls.Pseudos, true, false, new int[0]);
    Along("Twirls already in and after the run", curve, new[] { 3, 4, 5 }, 30, ChordMath.AlongTwirls.Tiles, false, true, new[] { 4, 6 });
    var snake = new float[] { 0, 0, 0, 0, 90, 180, 180, 180, 90, 0, 0, 0 };
    Along("snake (270 corners), 90 pseudos", snake, new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, 90, ChordMath.AlongTwirls.None, false, false, new int[0]);
    var spun = new float[] { 0, 0, 90, 999, 90, 180, 270 };
    Along("run ending before a midspin", spun, new[] { 1, 2 }, 30, ChordMath.AlongTwirls.All, false, false, new int[0]);
    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
  }
}
