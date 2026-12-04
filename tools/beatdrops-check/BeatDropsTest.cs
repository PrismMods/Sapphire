// Offline check for the beat drops pure layer — no game needed:
//   mcs -out:$TMPDIR/bd.exe tools/beatdrops-check/BeatDropsTest.cs Sapphire/Editor/Charting/BeatDropLayout.cs Sapphire/Editor/Charting/MultitrackLayout.cs && mono $TMPDIR/bd.exe
// Prints ALL PASS or each failure.
using System; using System.Collections.Generic; using System.Linq; using Sapphire;
static class T {
  static int fails = 0;
  static void Check(bool c, string m) { if (!c) { fails++; Console.WriteLine("FAIL " + m); } }
  static bool Near(double a, double b) => Math.Abs(a - b) < 1e-3;
  static string Lit(bool[] b) => new string(b.Select(x => x ? '1' : '0').ToArray());
  static void Main() {
    // lanes and names
    Check(Near(BeatDropLayout.LaneX(4, 1.2, 0, 1), -1.8) && Near(BeatDropLayout.LaneX(4, 1.2, 0, 4), 1.8), "4 lanes centred");
    Check(Near(BeatDropLayout.LaneX(1, 1.2, 3, 1), 3), "one lane sits on the centre");
    Check(BeatDropLayout.MarkerTag(1) == "sapDropMarker" && BeatDropLayout.MarkerTag(3) == "sapDropMarker3", "marker names");
    Check(BeatDropLayout.DropperTag(1, 2) == "sapDrop2" && BeatDropLayout.DropperTag(3, 2) == "sapDrop3-2", "dropper names");
    Check(BeatDropLayout.ParseDropper("sapDrop12", out var l1, out var k1) && l1 == 1 && k1 == 12, "legacy dropper is lane 1");
    Check(BeatDropLayout.ParseDropper("sapDrop3-2", out var l2, out var k2) && l2 == 3 && k2 == 2, "lane dropper");
    Check(!BeatDropLayout.ParseDropper("sapDrops", out _, out _) && !BeatDropLayout.ParseDropper("sapDrop", out _, out _), "not droppers");
    Check(BeatDropLayout.Owns("deco sapRow2-1") && BeatDropLayout.Owns("sapPart4") && BeatDropLayout.Owns("sapRowBar") && !BeatDropLayout.Owns("sapDropX"), "Owns");
    Check(BeatDropLayout.IsMarker("sapDropMarker") && BeatDropLayout.IsMarker("sapDropMarker3") && BeatDropLayout.IsMarker("sapRowBar")
          && !BeatDropLayout.IsMarker("sapDrop3-1") && !BeatDropLayout.IsMarker("sapPart2") && !BeatDropLayout.IsMarker("sapRow2-1"), "IsMarker");
    Check(BeatDropLayout.ParseRow("sapRow4-2", out var rc, out var rk) && rc == 4 && rk == 2 && BeatDropLayout.RowTag(4, 2) == "sapRow4-2"
          && !BeatDropLayout.ParseRow("sapRowBar", out _, out _) && !BeatDropLayout.ParseRow("sapRow4", out _, out _), "row tags");
    // read back: new 3-move format, legacy 4-move format
    Func<int, double> spb = f => 0.5;
    var neu = new[] {
      new DropEvent { Floor = 10, Tag = "sapDrop2-1", Key = "show", Offset = -720, Y = 6 },
      new DropEvent { Floor = 10, Tag = "sapDrop2-1", Key = "fall", Offset = -720, Duration = 4, Ease = 2, Y = 0 },
      new DropEvent { Floor = 10, Tag = "sapDrop2-1", Key = "fade", Offset = 0, Duration = 1 } };
    var n = BeatDropLayout.ReadNotes(neu, spb);
    Check(n.Count == 1 && n[0].Lane == 2 && n[0].Floor == 10 && Near(n[0].Fall, 4) && Near(n[0].Height, 6) && Near(n[0].Fade, 1) && n[0].Ease == 2, "new format");
    var legacy = new[] {
      new DropEvent { Floor = 7, Tag = "sapDrop1", Key = "show", Offset = -540 },
      new DropEvent { Floor = 7, Tag = "sapDrop1", Key = "fall", Offset = -540, Duration = 3, Y = -2 },
      new DropEvent { Floor = 7, Tag = "sapDrop1", Key = "fade", Offset = 0, Duration = 1 },
      new DropEvent { Floor = 7, Tag = "sapDrop1", Key = "park", Offset = 180, Y = 2 } };
    var lg = BeatDropLayout.ReadNotes(legacy, spb);
    Check(lg.Count == 1 && lg[0].Lane == 1 && Near(lg[0].Fall, 3) && Near(lg[0].Height, 4), "legacy: height = 2 × |fall Y|");
    var em = BeatDropLayout.ReadNotes(new[] { new DropEvent { Floor = 5, Tag = "sapPart2", Key = "emit", Offset = -720 } }, spb);
    Check(em.Count == 1 && em[0].Mode == DropMode.Particles && em[0].Lane == 2, "emit is a B note");
    // assign: picks leave other A/B lanes, B notes of the lane survive an A apply, rows untouched
    var cur = new List<DropNote> {
      new DropNote { Floor = 1, Lane = 1, Mode = DropMode.Drops }, new DropNote { Floor = 2, Lane = 2, Mode = DropMode.Particles },
      new DropNote { Floor = 3, Lane = 2, Mode = DropMode.Drops }, new DropNote { Floor = 1, Lane = 0, Mode = DropMode.Rows } };
    var after = BeatDropLayout.Assign(cur, new[] { 1 }, 2, DropMode.Drops, 4, 4, 1, 0, out var touched);
    Check(after.Count(x => x.Floor == 1 && x.Mode != DropMode.Rows) == 1 && after.Any(x => x.Floor == 1 && x.Lane == 2 && x.Mode == DropMode.Drops), "tile 1 moved to lane 2");
    Check(after.Any(x => x.Floor == 2 && x.Mode == DropMode.Particles), "lane 2's B note kept");
    Check(after.Any(x => x.Floor == 1 && x.Mode == DropMode.Rows), "row on tile 1 kept");
    Check(touched.SetEquals(new[] { 1, 2 }), "lanes 1 and 2 rebuild");
    var gone = BeatDropLayout.RemovePicks(cur, new[] { 1 }, out var t2, out bool rows);
    Check(!gone.Any(x => x.Floor == 1) && rows && t2.SetEquals(new[] { 1 }), "remove clears every mode on the pick");
    // per-note DropLanes: a long fall overlapping a short one takes another dropper
    var dl = MultitrackLayout.DropLanes(new[] { 10.0, 11.0 }, new[] { 1.0, 1.0 }, new[] { 8.0, 1.0 }, new[] { 1.0, 1.0 });
    Check(string.Join(",", dl) == "0,1", "per-note falls overlap: " + string.Join(",", dl));
    Check(string.Join(",", MultitrackLayout.DropLanes(new[] { 0.0, 3.0 }, new[] { 1.0, 1.0 }, new[] { 1.0, 1.0 }, new[] { 1.0, 1.0 })) == "0,0", "free dropper reused");
    // chords: gap ≤ 1/16 beat joins; picks inside one chord merge
    var secs = new[] { 0.0, 0.01, 0.02, 1.0, 1.0, 2.0 }; var spbs = Enumerable.Repeat(0.5, 6).ToArray();
    var ch = BeatDropLayout.Chords(secs, spbs, new[] { 0, 1, 3, 5 });
    Check(ch.Count == 3 && ch[0].Equals((0, 3)) && ch[1].Equals((3, 2)) && ch[2].Equals((5, 1)), "chords: " + string.Join(";", ch));   // .Equals: mcs lacks tuple ==
    Check(BeatDropLayout.Chords(new[] { 0.0, 0.0313 }, new[] { 0.5, 0.5 }, new[] { 0 })[0].size == 1, "gap just over 1/16 beat splits");
    // lit slots: outside-in pairs, odd count takes the left of the next pair
    Check(Lit(BeatDropLayout.LitSlots(2, 8)) == "10000001", "2 of 8");
    Check(Lit(BeatDropLayout.LitSlots(3, 8)) == "11000001", "3 of 8");
    Check(Lit(BeatDropLayout.LitSlots(4, 8)) == "11000011", "4 of 8");
    Check(Lit(BeatDropLayout.LitSlots(9, 8)) == "11111111", "over-full lights all");
    // particles: D-D-Dice bar 6.0 = 22.8 tiles over 4 beats at 210 BPM → ~600 %, lifetime ~6.86
    double T = 4 * 60.0 / 210;
    double sim = BeatDropLayout.ParticleSpeed(22.8, T);
    Check(Math.Abs(sim - 600) < 6 && Math.Abs(BeatDropLayout.ParticleLifetime(T, sim) - 6.86) < 0.07, "D-D-Dice speed " + sim);
    Check(Near(BeatDropLayout.EmitOffset(T, 60.0 / 210), -720) && Near(BeatDropLayout.EmitOffset(T, 60.0 / 105), -360), "emit T seconds early at any BPM");
    Check(BeatDropLayout.MaxInFlight(new[] { 0.0, 0.5, 1.0, 5.0 }, 1.2) == 3, "peak in flight");
    // review fixes: game FloatPair values are Tuple<float,float>; writes keep the default's type
    var pair = BeatDropLayout.Like(new Tuple<float, float>(1f, 2f), 3.0) as Tuple<float, float>;
    Check(pair != null && pair.Item1 == 3f && pair.Item2 == 3f, "number into a FloatPair sets both ends");
    Check(BeatDropLayout.Like(5f, 2.0) is float f2 && f2 == 2f && BeatDropLayout.Like(0, 4.0) is int i4 && i4 == 4, "float and int keep their type");
    Check((DayOfWeek)BeatDropLayout.Like(DayOfWeek.Monday, "Friday") == DayOfWeek.Friday && (string)BeatDropLayout.Like(null, "x") == "x", "enum parses, unknown passes");
    Check(Near(BeatDropLayout.PairFirst(new Tuple<float, float>(6.5f, 7f)), 6.5) && Near(BeatDropLayout.PairFirst(2.0), 2), "pair read back");
    // review fixes: lanes still in the legacy format, and lanes whose marker rests at 40 (hit flash)
    var lanesEv = new[] {
      new DropEvent { Floor = 3, Tag = "sapDrop1 sapDrop2", Key = "park", Y = 2 },
      new DropEvent { Floor = 4, Tag = "sapDrop2-1", Key = "fall" },
      new DropEvent { Floor = 4, Tag = "sapDropMarker2", Key = "marker", Opacity = 40 },
      new DropEvent { Floor = 4, Tag = "sapDropMarker", Key = "marker", Opacity = 100 },
      new DropEvent { Floor = 4, Tag = "sapRowBar", Key = "marker", Opacity = 40 } };
    Check(BeatDropLayout.LegacyLanes(lanesEv).SetEquals(new[] { 1 }), "legacy lanes: " + string.Join(",", BeatDropLayout.LegacyLanes(lanesEv)));
    Check(BeatDropLayout.FlashLanes(lanesEv).SetEquals(new[] { 2 }), "flash lanes: " + string.Join(",", BeatDropLayout.FlashLanes(lanesEv)));
    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
  }
}
