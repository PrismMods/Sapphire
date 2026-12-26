// Offline check for the hit insert planner — no game needed:
//   mcs -out:/tmp/ins.exe tools/insert-check/InsertTest.cs Sapphire/Editor/Charting/MultitrackInsert.cs Sapphire/Editor/Charting/MultitrackLayout.cs Sapphire/Editor/Charting/HoldLock.cs Sapphire/Editor/Charting/HoldLine.cs && mono /tmp/ins.exe
// Prints ALL PASS or each failure.
using System; using System.Collections.Generic; using Sapphire;
static class T {
  static int fails = 0;
  static void Check(bool c, string m) { if (!c) { fails++; Console.WriteLine("FAIL " + m); } }
  static bool Near(double a, double b, double eps = 1e-3) => Math.Abs(a - b) < eps;
  static bool Seq(double[] a, params double[] b) {
    if (a == null || a.Length != b.Length) return false;
    for (int i = 0; i < a.Length; i++) if (!Near(a[i], b[i])) return false;
    return true;
  }

  // Main tiles as the game reports them, from the layout (constant tempo unless spb says otherwise).
  static List<MainTile> Main(List<double> facings, double[] spb) {
    var t = MultitrackLayout.Build(facings, null, 1);
    var list = new List<MainTile>();
    double sec = 0;
    for (int i = 0; i < t.Length; i++) {
      list.Add(new MainTile { Facing = i < facings.Count ? facings[i] : t[i].Tail + 180, Tail = t[i].Tail, Ccw = t[i].Ccw,
                              Sec = sec, Spb = spb[Math.Min(i, spb.Length - 1)], Midspin = t[i].Midspin });
      if (i + 1 < t.Length) sec += (t[i + 1].Beat - t[i].Beat) * list[i].Spb;
    }
    return list;
  }

  static void Main() {
    var f = new List<double> { 0, 0, 90, 90, 0 };
    var orig = MultitrackLayout.Build(f, null, 1);

    // 1. SplitKeepsGeometry
    var main = Main(f, new[] { 1.0 });
    var ops = MultitrackInsert.Plan(main, new List<double> { 0.5, 2.25 });
    Check(ops.Count == 2 && ops.TrueForAll(o => o.Kind == InsertKind.Split), "two splits, got " + ops.Count);
    int[] map;
    HashSet<int> tw;
    var nf = MultitrackInsert.Apply(f, new HashSet<int>(), ops, out tw, out map);
    var nt = MultitrackLayout.Build(nf, tw, 1);
    bool geo = true;
    for (int i = 0; i < orig.Length; i++) {
      var a = orig[i]; var b = nt[map[i]];
      geo &= Near(a.X, b.X) && Near(a.Y, b.Y) && Near(a.Beat, b.Beat);
      if (!(Near(a.X, b.X) && Near(a.Y, b.Y) && Near(a.Beat, b.Beat)))
        Console.WriteLine("  tile " + i + " -> " + map[i] + ": " + b.X + "," + b.Y + " @" + b.Beat + " want " + a.X + "," + a.Y + " @" + a.Beat);
    }
    Check(geo, "SplitKeepsGeometry: original tiles keep place and beat");
    var stubBeats = new List<double>();
    for (int i = 0; i < nt.Length; i++) if (nt[i].Midspin) stubBeats.Add(nt[i].Beat);
    Check(stubBeats.Count == 2 && Near(stubBeats[0], 0.5) && Near(stubBeats[1], 2.25),
          "SplitKeepsGeometry: taps land on their hits, got " + string.Join(",", stubBeats));

    // 2. ChordWithin5ms: 3 ms after tile 2's hit (beat 2 at 1 s/beat).
    ops = MultitrackInsert.Plan(main, new List<double> { 2.003 });
    Check(ops.Count == 1 && ops[0].Kind == InsertKind.Chord && ops[0].Tile == 2, "chord on tile 2");
    if (ops.Count == 1 && ops[0].Facings != null) {
      var o = ops[0];
      double tap = main[2].Ccw ? MultitrackLayout.Norm(o.Facings[0] - main[2].Tail) : MultitrackLayout.Norm(main[2].Tail - o.Facings[0]);
      Check(o.Facings.Length == 3 && Near(tap, 0.5) && o.Facings[1] == 999 && Near(o.Facings[2], 90),
            "chord = 0.5 deg tap + 999, tile keeps its facing: " + string.Join(",", o.Facings));
      nf = MultitrackInsert.Apply(f, new HashSet<int>(), ops, out tw, out map);
      nt = MultitrackLayout.Build(nf, tw, 1);
      bool same = true;
      for (int i = 0; i < orig.Length; i++) same &= Near(orig[i].X, nt[map[i]].X) && Near(orig[i].Beat, nt[map[i]].Beat);
      Check(same, "chord keeps every tile");
    }

    // 3. SpeedChange: tiles 3+ at twice the speed; a hit halfway through tile 4.
    var fast = Main(new List<double> { 0, 0, 0, 0, 0, 0, 0 }, new[] { 1.0, 1, 1, 0.5 });
    double mid = (fast[4].Sec + fast[5].Sec) / 2;
    ops = MultitrackInsert.Plan(fast, new List<double> { mid });
    Check(ops.Count == 1 && ops[0].Tile == 4 && ops[0].Kind == InsertKind.Split, "speed: split on tile 4");
    if (ops.Count == 1 && ops[0].Facings != null)
      Check(Near(MultitrackLayout.Norm(fast[4].Tail - ops[0].Facings[0]), 90), "speed: tap at half the sweep, got " + ops[0].Facings[0]);

    // 4. SkipsPauseMidspinFreeRoam
    var sk = Main(new List<double> { 0, 0, 0, 0, 0, 0 }, new[] { 1.0 });
    sk[1].Pause = true; sk[3].FreeRoam = true;
    ops = MultitrackInsert.Plan(sk, new List<double> { 1.5, 3.5 });
    Check(ops.Count == 2 && ops.TrueForAll(o => o.Kind == InsertKind.Skipped), "pause and free roam skipped");
    var ms = Main(new List<double> { 0, 0, 999, 180, 0 }, new[] { 1.0 });
    int stub = -1; for (int i = 0; i < ms.Count; i++) if (ms[i].Midspin) stub = i;
    ops = MultitrackInsert.Plan(ms, new List<double> { ms[stub].Sec + 0.0005 });
    Check(ops.Count == 1 && ops[0].Kind == InsertKind.Skipped, "hit on a midspin skipped, got " + (ops.Count > 0 ? ops[0].Kind.ToString() : "none"));

    // 5. HoldDefaultSkipped
    var hd = Main(new List<double> { 0, 0, 0, 0 }, new[] { 1.0 });
    hd[1].Hold = true; hd[1].HoldEndSec = hd[2].Sec;
    ops = MultitrackInsert.Plan(hd, new List<double> { 1.5 });
    Check(ops.Count == 1 && ops[0].Kind == InsertKind.Skipped, "hit in a hold skipped by default");

    // 6. ReinsertRestores: insert, then two tiles added before everything (+2), then restore from the
    //    markers (head, original facing, floors added) -> the original list with those two tiles.
    ops = MultitrackInsert.Plan(main, new List<double> { 0.5, 2.003, 2.25 });
    var ins = MultitrackInsert.Apply(f, new HashSet<int> { 3 }, ops, out tw, out map);
    var marks = new List<InsertMarker>();
    foreach (var o in ops) if (o.Facings != null) marks.Add(new InsertMarker { Head = map[o.Tile] + 2, Orig = o.OrigFacing, Added = o.Facings.Length - 1 });
    ins.InsertRange(0, new double[] { 0, 0 });
    var shiftedTw = new HashSet<int>(); foreach (int k in tw) shiftedTw.Add(k + 2);
    int[] back;
    HashSet<int> rtw;
    var restored = MultitrackInsert.Restore(ins, shiftedTw, marks, out rtw, out back);
    var want = new List<double> { 0, 0 }; want.AddRange(f);
    bool eq = restored.Count == want.Count;
    for (int i = 0; eq && i < want.Count; i++) eq = Near(restored[i], want[i]);
    Check(eq, "ReinsertRestores: facings back, got " + string.Join(",", restored));
    Check(rtw.Count == 1 && rtw.Contains(5), "ReinsertRestores: only the original twirl, moved by 2, got " + string.Join(",", rtw));
    Check(back.Length == ins.Count + 1 && back[marks[0].Head + 1] == marks[0].Head, "ReinsertRestores: removed floors map to their head");
    // 7. Tile references: a range over a split tile keeps covering the same visible tiles.
    //    Old floors 0..5; tile 2 gained 2 floors after it: first = {0,1,2,5,6,7}, last = {0,1,4,5,6,7}.
    int[] fst = { 0, 1, 2, 5, 6, 7 }, lst = { 0, 1, 4, 5, 6, 7 };
    Check(MultitrackInsert.RemapTile(1, 1, 0, false, fst, lst, 5, 7) == 1, "ThisTile start 1->2 stays +1");
    Check(MultitrackInsert.RemapTile(1, 1, 0, true, fst, lst, 5, 7) == 3, "ThisTile end on the split tile takes its last floor");
    Check(MultitrackInsert.RemapTile(0, 3, 0, true, fst, lst, 5, 7) == 5, "ThisTile end after the split moves by 2");
    Check(MultitrackInsert.RemapTile(4, 3, 1, false, fst, lst, 5, 7) == 5, "Start-relative 3 -> 5");
    Check(MultitrackInsert.RemapTile(4, -1, 2, false, fst, lst, 5, 7) == -1, "End-relative -1 stays on the last-but-one");
    Check(MultitrackInsert.RemapTile(5, 4, 0, false, fst, lst, 5, 7) == 4, "out of range keeps its value");
    // 8. InHoldKeepsHold: a 1-beat hold on tile 1 (tail 180 → 0, cw), taps a third and two thirds in.
    var hf = new List<double> { 0, 0, 0, 0 };
    var hm = Main(hf, new[] { 1.0 });
    hm[1].Hold = true; hm[1].HoldEndSec = hm[2].Sec;
    ops = MultitrackInsert.Plan(hm, new List<double> { 1 + 1 / 3.0, 1 + 2 / 3.0 }, holdKind: InsertKind.InHold);
    Check(ops.Count == 1 && ops[0].Kind == InsertKind.InHold && ops[0].Hits == 2 && ops[0].Tight == 0,
          "InHold: one op, two hits, none tight, got " + ops.Count + (ops.Count > 0 ? " " + ops[0].Kind + " t" + ops[0].Tight : ""));
    if (ops.Count == 1 && ops[0].Facings != null) {
      var o = ops[0];
      Check(Seq(o.Facings, 120, 999, 999, 999, 60, 999, 999, 999, 0), "InHold facings, got " + string.Join(",", o.Facings));
      // The third midspin holds 0 turns: auto + hold keeps the game's last hop off the press path.
      Check(o.Turns != null && string.Join(",", o.Turns) == "0,-1,-1,0,0,-1,-1,0,0",
            "InHold turns, got " + (o.Turns == null ? "null" : string.Join(",", o.Turns)));
      nf = MultitrackInsert.Apply(hf, new HashSet<int>(), ops, out tw, out map);
      Check(tw.Count == 0, "InHold adds no Twirl (a midspin keeps the spin), got " + string.Join(",", tw));
      nt = MultitrackLayout.Build(nf, tw, 1);
      var ho = MultitrackLayout.Build(hf, null, 1);
      bool keep = true, home = true;
      for (int i = 0; i < ho.Length; i++) keep &= Near(ho[i].X, nt[map[i]].X) && Near(ho[i].Y, nt[map[i]].Y) && Near(ho[i].Beat, nt[map[i]].Beat);
      for (int j = 0; j < o.Facings.Length; j++)
        if (o.Facings[j] != 999) home &= Near(nt[map[1] + j].X, ho[1].X) && Near(nt[map[1] + j].Y, ho[1].Y) && !nt[map[1] + j].Ccw;
      Check(keep, "InHold: original tiles keep place and beat");
      Check(home, "InHold: every hold piece sits on the head tile, spinning cw");
      var hk = new List<InsertMarker> { new InsertMarker { Head = map[1], Orig = o.OrigFacing, Added = o.Facings.Length - 1 } };
      var hr = MultitrackInsert.Restore(nf, tw, hk, out rtw, out back);
      Check(Seq(hr.ToArray(), 0, 0, 0, 0), "InHold: restore gives the tile back, got " + string.Join(",", hr));
    }

    // 9. InHoldTurns: tile 1 holds 3 beats (one extra turn); a tap in the 2nd turn, then one in the 1st.
    var ht = Main(hf, new[] { 1.0 });
    ht[1].Hold = true; ht[1].HoldTurns = 1;
    for (int i = 2; i < ht.Count; i++) ht[i].Sec += 2;
    ops = MultitrackInsert.Plan(ht, new List<double> { 3.5 }, holdKind: InsertKind.InHold);
    Check(ops.Count == 1 && ops[0].Turns != null && Seq(ops[0].Facings, 90, 999, 999, 999, 0) && string.Join(",", ops[0].Turns) == "1,-1,-1,0,0",
          "turns: tap at 2.5 beats, head keeps the extra turn, got " + (ops.Count > 0 && ops[0].Facings != null ? string.Join(",", ops[0].Facings) + " / " + string.Join(",", ops[0].Turns ?? new int[0]) : "none"));
    ops = MultitrackInsert.Plan(ht, new List<double> { 1.5 }, holdKind: InsertKind.InHold);
    Check(ops.Count == 1 && ops[0].Turns != null && string.Join(",", ops[0].Turns) == "0,-1,-1,0,1",
          "turns: tap at 0.5 beats, the rest keeps the extra turn");

    // 10. InHoldTight: taps 18° apart on a hold whose Perfect window is 45° → the second is tight;
    //     a chord with the hold's own start is tight too.
    ops = MultitrackInsert.Plan(hm, new List<double> { 1.4, 1.5 }, holdKind: InsertKind.InHold);
    Check(ops.Count == 1 && ops[0].Hits == 2 && ops[0].Tight == 1, "tight: 0.1 s apart at 0.25 s window, got " + (ops.Count > 0 ? ops[0].Tight.ToString() : "none"));
    ops = MultitrackInsert.Plan(hm, new List<double> { 1.002 }, holdKind: InsertKind.InHold);
    Check(ops.Count == 1 && ops[0].Kind == InsertKind.InHold && ops[0].Tight == 1, "tight: chord with the hold start");

    // 11. FullTurnNudge: a 3-beat hold tapped exactly one turn before its end; a piece of exactly
    //     360° can't carry the hold's distance, so the tap moves 0.5° later.
    ops = MultitrackInsert.Plan(ht, new List<double> { 2.0 }, holdKind: InsertKind.InHold);
    Check(ops.Count == 1 && ops[0].Facings != null && Near(ops[0].Facings[0], 359.5) && string.Join(",", ops[0].Turns) == "0,-1,-1,0,0",
          "nudge: tap at 180.5°, got " + (ops.Count > 0 && ops[0].Facings != null ? string.Join(",", ops[0].Facings) : "none"));

    // 12. LastPieceDistance: the rest of the hold pushes the next tile as far as the whole hold did.
    Check(MultitrackInsert.LastPieceDistance(100, 1, 0, false) == 300, "dist 100·3/1");
    Check(MultitrackInsert.LastPieceDistance(100, 2, 1, false) == 167, "dist 100·5/3 rounded");
    Check(MultitrackInsert.LastPieceDistance(150, 0, 0, false) == 150, "dist unchanged");
    Check(MultitrackInsert.LastPieceDistance(100, 1, 0, true) == 0, "full-turn hold has no distance");

    // 13. EndOnMainMerges: a track's end tile landing on a main hit is that hit, not a second press;
    //     an end tile between main hits stays a hit, and earlier coinciding hits stay chords.
    var eh = new List<double> { 0.5, 1.0, 2.002 };
    MultitrackInsert.DropEndOnMain(eh, main);
    Check(eh.Count == 2 && Near(eh[1], 1.0), "end on main hit dropped, got " + string.Join(",", eh));
    eh = new List<double> { 1.0, 2.25 };
    MultitrackInsert.DropEndOnMain(eh, main);
    Check(eh.Count == 2, "end between main hits kept, got " + string.Join(",", eh));

    // 14. HoldFingers: a tapped hold on tile 2 starts as a 3-key chord: two presses 1° and 0.5° before it,
    //     at the end of tile 1. The hold's own press stays last (the game tracks that one) and in time.
    var ff = new List<double> { 0, 0, 0, 0, 0 };
    var fm = Main(ff, new[] { 1.0 });
    fm[2].Hold = true;
    var taps = new List<double> { 2.5 };
    var fing = new Dictionary<int, int>();
    MultitrackInsert.HoldFingers(fm, taps, 1, fing);
    Check(fing.Count == 0, "fingers: 1 adds nothing");
    MultitrackInsert.HoldFingers(fm, new List<double> { 0.5, 1.0, 3.0 }, 3, fing);
    Check(fing.Count == 0, "fingers: hits outside the hold add nothing");
    MultitrackInsert.HoldFingers(fm, taps, 3, fing);
    MultitrackInsert.HoldFingers(fm, taps, 2, fing);
    Check(fing.Count == 1 && fing[2] == 3, "fingers: the higher of two tracks wins");
    ops = MultitrackInsert.Plan(fm, taps, holdKind: InsertKind.InHold, fingers: fing);
    Check(ops.Count == 2 && ops[0].Tile == 1 && ops[0].Kind == InsertKind.Split && ops[0].Hits == 2 && ops[1].Kind == InsertKind.InHold && ops[1].Hits == 1,
          "fingers: a split before the hold, the tap still in it, got " + ops.Count);
    Check(ops.Count == 2 && ops[0].Fingers == 0 && ops[1].Fingers == 3, "fingers: the hold is locked to its chord");
    Check(ops.Count == 2 && Seq(ops[0].Facings, 1, 999, 0.5, 999, 0), "fingers: presses at 1° and 0.5° before the hold, got " + (ops.Count > 0 && ops[0].Facings != null ? string.Join(",", ops[0].Facings) : "none"));
    nf = MultitrackInsert.Apply(ff, new HashSet<int>(), ops, out tw, out map);
    nt = MultitrackLayout.Build(nf, tw, 1);
    var fo = MultitrackLayout.Build(ff, null, 1);
    bool stay = true;
    for (int i = 0; i < fo.Length; i++) stay &= Near(fo[i].X, nt[map[i]].X) && Near(fo[i].Y, nt[map[i]].Y) && Near(fo[i].Beat, nt[map[i]].Beat);
    Check(stay, "fingers: every main tile keeps place and beat");
    //     Counter-clockwise, most fingers, and a track hit in the same tile: all presses fit, in order.
    var fc = Main(ff, new[] { 1.0 });
    fc[1].Ccw = true; fc[2].Hold = true;
    ops = MultitrackInsert.Plan(fc, new List<double> { 1.5, 2.5 }, holdKind: InsertKind.InHold, fingers: new Dictionary<int, int> { { 2, 10 } });
    Check(ops.Count == 2 && ops[0].Hits == 10 && Near(ops[0].Facings[0], 270) && Near(ops[0].Facings[2], 355.5) && Near(ops[0].Facings[18], 359.5),
          "fingers: 9 presses after the tile's own hit, ccw, got " + (ops.Count > 0 && ops[0].Facings != null ? string.Join(",", ops[0].Facings) : "none"));
    //     No tile to put them on: skipped and counted, the tap still goes in.
    foreach (int bad in new[] { 0, 1, 2, 3, 4 }) {
      var fb = Main(ff, new[] { 1.0 });
      int hold = bad == 0 ? 1 : 2;
      fb[hold].Hold = true;
      if (bad == 1) fb[1].Midspin = true; else if (bad == 2) fb[1].Pause = true; else if (bad == 3) fb[1].FreeRoam = true; else if (bad == 4) fb[1].Hold = true;
      ops = MultitrackInsert.Plan(fb, new List<double> { hold + 0.5 }, holdKind: InsertKind.InHold, fingers: new Dictionary<int, int> { { hold, 3 } });
      Check(ops.FindAll(o => o.Kind == InsertKind.Skipped && o.Facings == null).Count == 2 && ops.FindAll(o => o.Facings != null).Count == 1,
            "fingers: no room before the hold, case " + bad);
      Check(ops.TrueForAll(o => o.Fingers == 0), "fingers: no chord, no lock, case " + bad);
    }

    // 15. HoldLock: a hold on floors 10-16 (two taps) started with 3 fingers. Floor 12 waits for an auto tile.
    var hl = new HoldLock();
    hl.Load(new List<InsertMarker> { new InsertMarker { Head = 4, Added = 2 }, new InsertMarker { Head = 10, Added = 6, Fingers = 3 } });
    Func<int, string, bool, bool> step = (floor, keys, ending) => {
      var held = new List<object>(); foreach (char c in keys) held.Add(c);
      return hl.At(floor) != null && hl.Step(floor, 0, false, ending, floor != 12, held);
    };
    Check(hl.At(9) == null && hl.At(17) == null && hl.At(5) == null && hl.At(10) != null && hl.At(16) != null, "lock: only the hold's floors");
    Check(!step(10, "abc", false) && !step(11, "abcj", false) && !step(12, "abcj", false) && !step(16, "abc", false) && !step(16, "", true) && !step(16, "", true),
          "lock: chord kept to the end, taps with other fingers, then let go");
    hl.Reset();
    Check(!step(10, "abc", false) && step(11, "ab", false) && !step(11, "ab", false), "lock: a finger let go kills, once");
    hl.Reset();
    Check(!step(10, "abc", false) && !step(12, "abj", false) && !step(12, "abcj", false) && step(13, "abc", false),
          "lock: let go at a tap and pressed again kills after the auto tile");
    hl.Reset();
    Check(!step(10, "abc", false) && step(13, "abj", false), "lock: another finger doesn't stand in");
    hl.Reset();
    Check(!step(10, "xabc", false) && !step(11, "abc", false) && step(11, "ab", false), "lock: an extra key down at the start may go");
    hl.Reset();
    Check(step(10, "ab", false), "lock: a chord finger already up when the hold starts kills");
    hl.Reset();
    Check(!step(10, "abc", false) && hl.At(3) == null && !hl.Step(3, 0, false, false, true, new List<object>()) && !step(10, "def", false) && !step(11, "def", false),
          "lock: a second pass starts afresh");
    hl.Reset();
    Check(!hl.Step(11, 10, false, false, true, new List<object>()) && !hl.Step(13, 10, false, false, true, new List<object>()), "lock: a start inside the hold is free");
    hl.Reset();
    Check(!hl.Step(10, 0, true, false, true, new List<object>()) && !step(13, "", false), "lock: autoplay frees the rest of the hold");

    // Hidden floors: one carried clear ColorTrack for 3+, the colour back after the run.
    int cb;
    Check(MultitrackInsert.ClearRun(10, 4, false, 14, out cb) == 4 && cb == 14, "split of 4: colour back on the next main tile");
    Check(MultitrackInsert.ClearRun(10, 4, true, 14, out cb) == 3 && cb == 13, "chord of 4: its last piece (the main hit) shows, colour back there");
    Check(MultitrackInsert.ClearRun(10, 5, false, -1, out cb) == 5 && cb == -1, "track ends with the run: nothing to restore");
    Check(MultitrackInsert.ClearRun(10, 2, false, 12, out cb) == 2 && cb == -1, "two floors: just-this-tile each, no restore");

    // The line drawn under a hold whose hits would break the game's rainbow (it comes round every 180 degrees).
    Check(!HoldLine.Seams(new double[] { 180, 360.5, 900 }), "line: hits on the beat leave no seam");
    Check(HoldLine.Seams(new double[] { 90, 180 }) && HoldLine.Seams(new double[] { 180, 300 }), "line: a hit off the beat does");
    var hp = MultitrackInsert.Plan(new List<MainTile> {
        new MainTile { Facing = 0, Tail = 180, Sec = 0, Spb = 1 },
        new MainTile { Facing = 0, Tail = 180, Sec = 1, Spb = 1, Hold = true, HoldTurns = 3, HoldEndSec = 8 },
        new MainTile { Facing = 0, Tail = 180, Sec = 8, Spb = 1 } }, new List<double> { 1.5, 3, 7 }, holdKind: InsertKind.InHold);
    Check(hp.Count == 1 && Seq(hp[0].Cuts, 90, 360, 1080), "line: the plan tells where a hold is cut");
    var ln = HoldLine.For(new double[] { 90, 360, 1080 }, 1260, 180, false, 7, 0, 1, 1);
    double bx, by, bw, bh; ln.Bounds(out bx, out by, out bw, out bh);
    Check(Near(bx, 3.5, 0.01) && Near(by, 0, 0.01) && bw > 9 && bw < 9.5 && bh > 2 && bh < 2.5, "line: the picture sits around the path");
    for (double d = 0; d <= 1260; d += 45) Check(Near(ln.Phase(d), d), "line: on the beat the rainbow runs as in the game, at " + d);
    var od = HoldLine.For(new double[] { 90, 1125 }, 1260, 180, false, 7, 0, 1, 1);
    Check(Near(od.Phase(20), 20) && Near((od.Phase(1250) - 125) % 180, 0), "line: off the beat it still meets the first and the last piece");
    for (double d = 1; d <= 1260; d++) Check(od.Phase(d) > od.Phase(d - 1) && od.Phase(d) - od.Phase(d - 1) < 1.5, "line: and never jumps, at " + d);
    var upward = HoldLine.For(new double[] { 90 }, 1260, 270, false, 0, 7, 1, 1); var mirrored = HoldLine.For(new double[] { 90 }, 1260, 180, true, 7, 0, 1, 1);
    Check(Near(upward.Turned, 90) && !upward.Flip && Near(upward.Tail, 180) && mirrored.Flip && Near(mirrored.Tail, 180) && Near(mirrored.Turned, 0), "line: one picture serves every heading and spin");
    Check(upward.Name == mirrored.Name && upward.Name != ln.Name && upward.Name.EndsWith(".png"), "line: named after its shape");
    int pw, ph; var pic = ln.Paint(100, out pw, out ph);
    Func<double, int, double, int> dot = (d, k, r) => { double a = (180 - d) * Math.PI / 180;
      return pic[4 * ((int)((r * Math.Sin(a) - by + bh / 2) * 100) * pw + (int)((7 * d / 1260 + r * Math.Cos(a) - bx + bw / 2) * 100)) + k]; };
    Check(pic.Length == 4 * pw * ph && dot(200, 3, 1) > 240 && dot(200, 0, 1) > 200 && dot(700, 3, 1) > 240, "line: white and solid along the path");
    Check(dot(700, 3, 1.05) > 90 && dot(3, 3, 1.05) < 30 && dot(1257, 3, 1.05) < 30, "line: its glow is gone at both ends, where the game's own pieces show");
    var fade = HoldLine.For(new double[] { 90, 360, 1080 }, 1260, 180, false, 7, 0, 1, 0.5); double fx, fy, fw, fh; fade.Bounds(out fx, out fy, out fw, out fh);
    Check(fw < bw && fade.Name != ln.Name, "line: a small track's line is thinner");

    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    Environment.Exit(fails == 0 ? 0 : 1);
  }
}
