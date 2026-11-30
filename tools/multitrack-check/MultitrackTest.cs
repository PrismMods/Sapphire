// Offline check for the multitrack pure layer — no game needed:
//   mcs -out:/tmp/mt.exe tools/multitrack-check/MultitrackTest.cs Sapphire/Editor/Charting/MultitrackLayout.cs && mono /tmp/mt.exe
// Prints ALL PASS or each failure.
using System; using System.Collections.Generic; using Sapphire;
static class T {
  static int fails = 0;
  static void Check(bool c, string m) { if (!c) { fails++; Console.WriteLine("FAIL " + m); } }
  static bool Near(double a, double b) => Math.Abs(a - b) < 1e-3;
  static bool NearDeg(double a, double b) => Math.Abs(MultitrackLayout.Norm(a - b + 180) - 180) < 1e-3;
  static void Main() {
    // 1. Geometry reproduces Once Forgotten, Nothing Remains floor 4584, tags rz401..rz415 (size 1.5).
    var ofnr = new List<double> { 0, 0, 90, 90, 0, 225, 0, 225, 0, 0, 90, 90, 0, 0 };
    var t = MultitrackLayout.Build(ofnr, new HashSet<int>(), 1.5);
    double[,] pos = { {0,0},{1.5,0},{3,0},{3,1.5},{3,3},{4.5,3},{3.43934,1.93934},{4.93934,1.93934},
      {3.87868,0.87868},{5.37868,0.87868},{6.87868,0.87868},{6.87868,2.37868},{6.87868,3.87868},{8.37868,3.87868},{9.87868,3.87868} };
    double[] rot = { 0,0,0,90,90,0,225,0,225,0,0,90,90,0,0 };
    double[] ta = { 180,180,90,180,270,315,45,315,45,180,90,180,270,180,180 };
    Check(t.Length == 15, "OFNR tile count 15, got " + t.Length);
    for (int i = 0; i < 15 && i < t.Length; i++) {
      Check(Near(t[i].X, pos[i,0]) && Near(t[i].Y, pos[i,1]), "OFNR pos " + i + " got " + t[i].X + "," + t[i].Y);
      Check(NearDeg(t[i].Rotation, rot[i]), "OFNR rotation " + i + " got " + t[i].Rotation);
      Check(NearDeg(t[i].TrackAngle, ta[i]), "OFNR trackAngle " + i + " got " + t[i].TrackAngle);
    }
    // 2. Timing: beat = sweep / 180, clockwise from a tile's back to its exit.
    t = MultitrackLayout.Build(new List<double> { 0, 0 }, null, 1);
    Check(Near(t[1].Beat, 1) && Near(t[2].Beat, 2), "straight = 1 beat per tile");
    t = MultitrackLayout.Build(new List<double> { 0, 90 }, null, 1);
    Check(Near(t[2].Beat, 1.5), "quarter left on CW = 90 deg = 0.5 beat, got " + t[2].Beat);
    t = MultitrackLayout.Build(new List<double> { 0, 180 }, null, 1);
    Check(Near(t[2].Beat, 3), "U-turn = 360 deg = 2 beats, got " + t[2].Beat);
    // 3. A twirl turns the planet on its own tile.
    t = MultitrackLayout.Build(new List<double> { 0, 90 }, new HashSet<int> { 1 }, 1);
    Check(t[1].Ccw && Near(t[1].Sweep, 270) && Near(t[2].Beat, 2.5), "twirl on tile 1 makes 90 left a 270 sweep, got " + t[1].Sweep);
    // 4. Midspin: no time, next tile back on the one before it, spin kept (only Twirls flip it).
    t = MultitrackLayout.Build(new List<double> { 0, 999, 180 }, null, 1);
    Check(t[1].Midspin && Near(t[1].X, 1), "midspin stub at x=1");
    Check(Near(t[2].X, 0) && Near(t[2].Y, 0), "tile after midspin lands on tile 0, got " + t[2].X);
    Check(Near(t[2].Beat, t[1].Beat), "midspin takes no time");
    Check(!t[2].Ccw, "spin kept after a midspin");
    Check(NearDeg(t[2].Tail, 0), "back of tile 2 points at the stub, got " + t[2].Tail);
    Check(Near(t[3].X, -1) && Near(t[3].Beat, 2), "continues left, 1 beat later, got x=" + t[3].X + " beat=" + t[3].Beat);
    Check(Near(t[t.Length - 1].Sweep, 0) && NearDeg(t[t.Length - 1].TrackAngle, 180), "last tile rests, straight shape");
    // 4b. The game's own floor timing (holdtap-early A3, 2026-11-30 dump): 120, three midspins,
    //     60 with a Twirl, three midspins, 0 with a Twirl. The Twirl reverses the piece after the
    //     midspins: 60, 300, 60 degrees = 1/3, 5/3, 1/3 beat.
    t = MultitrackLayout.Build(new List<double> { 120, 999, 999, 999, 60, 999, 999, 999, 0, 0 }, new HashSet<int> { 4, 8 }, 1);
    Check(t[4].Ccw && !t[8].Ccw, "A3 spins: piece 1 ccw, piece 2 cw");
    Check(Near(t[4].Beat, 1 / 3.0) && Near(t[8].Beat, 2) && Near(t[9].Beat, 7 / 3.0),
          "A3 beats 1/3, 2, 7/3 as the game times them, got " + t[4].Beat + ", " + t[8].Beat + ", " + t[9].Beat);
    // 5. Planet keys: snap both on each hit, then sweep the orbiter; durations in HOST beats.
    t = MultitrackLayout.Build(new List<double> { 0 }, null, 1);
    var k = MultitrackLayout.Planets(t, 0, 120, 240);
    Check(k.Count == 3, "straight 2-tile track: snap, sweep, snap; got " + k.Count);
    Check(k[0].Both && Near(k[0].Offset, 0) && NearDeg(k[0].Rotation, 180), "tile 0 snap at 0, orbiter at the back");
    Check(!k[1].Both && Near(k[1].Rotation, 0) && Near(k[1].Duration, 0.5), "sweep 180 CW to 0 over 0.5 host beat at 2x");
    Check(k[2].Both && Near(k[2].Offset, 90) && Near(k[2].X, 1), "tile 1 snap at 90 deg, x=1");
    t = MultitrackLayout.Build(new List<double> { 90 }, new HashSet<int> { 0 }, 1);
    k = MultitrackLayout.Planets(t, 0, 120, 120);
    Check(Near(k[1].Rotation, 450) && Near(k[1].Duration, 1.5), "CCW sweep counts up: 180 -> 450 over 1.5, got " + k[1].Rotation);
    t = MultitrackLayout.Build(new List<double> { 0, 999, 180 }, null, 1);
    k = MultitrackLayout.Planets(t, 0, 120, 120);
    Check(k.Count == 5, "midspin tile emits nothing: 0 snap+sweep, 2 snap+sweep, 3 snap; got " + k.Count);
    Check(k[2].Both && Near(k[2].Offset, 180) && Near(k[2].X, 0), "tile after the midspin snaps back onto tile 0 at beat 1");
    Check(Near(MultitrackLayout.HostOffset(2, 1, 120, 240), 360), "offset = 180*(start + beat*host/fake)");
    Check(Near(MultitrackLayout.RevealOffset(1), 0) && Near(MultitrackLayout.RevealOffset(5), 540), "reveal 2 host beats early, clamped at 0");
    t = MultitrackLayout.Build(new List<double> { 0, 0 }, null, 1);
    Check(Near(MultitrackLayout.LeaveOffset(t, 0, 0, 120, 120), 180) && Near(MultitrackLayout.EndOffset(t, 0, 120, 120), 540), "leave = next hit; end = last hit + 1 beat");
    // 6. Tokens: smt1 is not a prefix match for smt12.
    Check(MultitrackLayout.HasToken("smt1 smt1f3", "smt1f3") && !MultitrackLayout.HasToken("smt12 smt12f3", "smt1"), "exact tag tokens");
    // 7. Edits mirror the editor: insert after the cursor, twirls ride their tiles.
    var m = new MultitrackModel();
    int c = m.Insert(0, 0); c = m.Insert(c, 90); c = m.Insert(c, 0);
    Check(c == 3 && m.TileCount == 4, "three inserts at the end make 4 tiles");
    m.ToggleTwirl(2);
    c = m.Insert(1, 45);
    Check(c == 2 && m.Angles[1] == 45 && m.Angles[2] == 90, "mid insert: cursor exit becomes 45, new tile keeps the old exit");
    Check(m.Twirls.Contains(3) && !m.Twirls.Contains(2), "twirl after the cursor shifts with its tile");
    Check(m.Delete(0) == -1 && m.TileCount == 5, "tile 0 cannot be deleted");
    c = m.Delete(3);
    Check(c == 2 && m.TileCount == 4 && !m.Twirls.Contains(3), "delete removes the tile and its twirl");
    c = m.Delete(m.TileCount - 1);
    Check(c == 2 && m.TileCount == 3, "deleting the last tile");
    c = m.Insert(m.TileCount - 1, 999);
    Check(m.Angles[m.Angles.Count - 1] == 999, "midspin key turns the cursor tile into a midspin");
    // 8. Persistence round trip and clamps.
    m.Id = 12; m.Bpm = 234; m.HostBpm = 117; m.StartBeat = 4; m.Size = 1.5; m.OriginX = -2; m.OriginY = 3.5;
    var back = MultitrackModel.Parse(m.Serialize());
    Check(back != null && back.Id == 12 && Near(back.Bpm, 234) && Near(back.HostBpm, 117) && Near(back.Size, 1.5) && Near(back.OriginY, 3.5), "round trip scalars");
    Check(back != null && back.Angles.Count == m.Angles.Count && back.Angles[back.Angles.Count - 1] == 999, "round trip angles");
    Check(back != null && back.Twirls.SetEquals(m.Twirls) && back.Tag == "smt12", "round trip twirls + tag");
    Check(MultitrackModel.Parse("113.5 BPM") == null && MultitrackModel.Parse(null) == null, "a normal editor comment is not ours");
    var bad = MultitrackModel.Parse(MultitrackModel.Prefix + " v1 id=1 bpm=0 start=-3 size=0");
    Check(bad != null && bad.Bpm >= 1 && bad.StartBeat >= 0 && bad.Size > 0, "bpm/start/size clamp");
    // 9. Hits the tag fires on: every landing (tile 1 on), a midspin and its follower count once.
    t = MultitrackLayout.Build(new List<double> { 0, 999, 180 }, null, 1);
    var hb = MultitrackLayout.HitBeats(t);
    Check(hb.Count == 2 && Near(hb[0], 1) && Near(hb[1], 2), "hit beats skip tile 0 and the midspin stub, got " + string.Join(",", hb));
    t = MultitrackLayout.Build(new List<double> { 0, 0 }, null, 1);
    hb = MultitrackLayout.HitBeats(t);
    Check(hb.Count == 2 && Near(hb[0], 1) && Near(hb[1], 2), "straight track hits at 1 and 2");
    // 10. End tile + hit tag persist; a tag cannot carry spaces (the saved line splits on them).
    var e2 = new MultitrackModel { EndTile = true, HitTag = "kick drum" };
    var eb = MultitrackModel.Parse(e2.Serialize());
    Check(eb != null && eb.EndTile && eb.HitTag == "kickdrum", "end tile + hit tag round trip, got " + (eb == null ? "null" : eb.HitTag));
    Check(MultitrackModel.Parse(new MultitrackModel().Serialize()).HitTag == "" && !MultitrackModel.Parse(new MultitrackModel().Serialize()).EndTile, "defaults: no tag, no end tile");
    var cm = new MultitrackModel { Camera = true };
    Check(MultitrackModel.Parse(cm.Serialize()).Camera && !MultitrackModel.Parse(new MultitrackModel().Serialize()).Camera, "camera placement round trip (default tile)");
    // Camera placement: positions in screen units (20 = screen height, ortho = 5 at zoom 100, so one
    // unit = ortho/10 world), offsets still x tileSize; one tile (tileSize world) at the level's zoom.
    double cpos, coff;
    MultitrackLayout.CameraUnits(100, 1.5, out cpos, out coff);
    Check(Near(cpos * 5.0 / 10, 1.5) && Near(coff * 1.5, cpos), "camera units at zoom 100, got " + cpos + "/" + coff);
    MultitrackLayout.CameraUnits(200, 1.5, out cpos, out coff);
    Check(Near(cpos * 10.0 / 10, 1.5), "camera units at zoom 200 (ortho 10), got " + cpos);
    // 10b. Hitsound + advanced fields persist and clamp; defaults keep the old 2-beat lead.
    var hm = new MultitrackModel { Hitsound = "Kick", HitVolume = 70, Lead = 4, RevealBeats = 2, FadeBeats = 0.25, Opacity = 60, Style = "Neon" };
    var hbk = MultitrackModel.Parse(hm.Serialize());
    Check(hbk != null && hbk.Hitsound == "Kick" && hbk.HitVolume == 70 && Near(hbk.Lead, 4) && Near(hbk.RevealBeats, 2)
          && Near(hbk.FadeBeats, 0.25) && hbk.Opacity == 60 && hbk.Style == "Neon", "hitsound + advanced round trip");
    var dflt = MultitrackModel.Parse(new MultitrackModel().Serialize());
    Check(dflt.Hitsound == "" && dflt.HitVolume == 100 && Near(dflt.Lead, 2) && dflt.Opacity == 100 && dflt.Style == "Standard", "advanced defaults");
    var clampHv = MultitrackModel.Parse(MultitrackModel.Prefix + " v1 id=1 hs=Kick hv=400 op=-5 lead=-1");
    Check(clampHv.HitVolume == 100 && clampHv.Opacity == 0 && Near(clampHv.Lead, 0), "volume/opacity/lead clamp");
    var oldLine = MultitrackModel.Parse(MultitrackModel.Prefix + " v1 id=3 bpm=150");
    Check(oldLine.Hitsound == "" && Near(oldLine.Lead, 2) && Near(oldLine.FadeBeats, 0.5), "a pre-hitsound line reads with the old behaviour");
    Check(Near(MultitrackLayout.RevealOffset(5, 4), 180) && Near(MultitrackLayout.RevealOffset(1, 4), 0), "reveal lead is configurable, clamped at 0");
    // 11. Press mirrors the editor: the key pointing back along the entry deletes, others insert.
    var pm = new MultitrackModel(); pm.Angles.Add(0);           // tile 1 entered moving right; back = 180
    Check(pm.Press(1, 90) == 2 && pm.TileCount == 3, "a side key inserts after the cursor");
    pm = new MultitrackModel(); pm.Angles.Add(0);
    Check(pm.Press(1, 180) == 0 && pm.TileCount == 1, "the back key deletes the cursor tile");
    Check(pm.Press(0, 180) == 1 && pm.TileCount == 2, "tile 0 has no tile behind it: back key inserts a U-turn");
    pm = new MultitrackModel(); pm.Angles.Add(0);
    Check(pm.Press(1, 999) == 2 && pm.Angles[1] == 999, "midspin key never deletes");
    Check(MultitrackModel.IsBack(MultitrackLayout.Build(new List<double> { 0 }, null, 1), 1, 180), "IsBack: 180 behind a rightward tile");
    // 12. v2: captured floors, own events, timing lock and insert signature survive a round trip.
    var v2 = new MultitrackModel { Id = 4, TimingLocked = true, InsertSig = "ab",
      EventsJson = "[{\"floor\":1,\"eventType\":\"MoveCamera\"}]" };
    v2.Captured = new List<FakeTile> {
      new FakeTile { X = 0, Y = 0, Rotation = 0, Tail = 180, TrackAngle = 180, Sweep = 180, Beat = 0 },
      new FakeTile { X = 1, Y = 0.5, Rotation = 90, Tail = 270, TrackAngle = 0, Midspin = true, Beat = 1.25 },
      new FakeTile { X = 1, Y = 0, Rotation = 45.5, Tail = 225.5, TrackAngle = 135, Sweep = 90, Beat = 1.25, Twirl = true, Ccw = true } };
    var v2b = MultitrackModel.Parse(v2.Serialize());
    Check(v2b != null && v2b.Id == 4 && v2b.TimingLocked && v2b.InsertSig == "ab" && v2b.EventsJson == v2.EventsJson,
      "v2 header + events round trip, got " + (v2b == null ? "null" : v2b.EventsJson));
    Check(v2b != null && v2b.Captured != null && v2b.Captured.Count == 3, "v2 captured count");
    for (int i = 0; v2b != null && v2b.Captured != null && i < 3; i++) {
      var a = v2.Captured[i]; var b = v2b.Captured[i];
      Check(Near(a.X, b.X) && Near(a.Y, b.Y) && Near(a.Rotation, b.Rotation) && Near(a.Tail, b.Tail) && Near(a.TrackAngle, b.TrackAngle)
        && Near(a.Sweep, b.Sweep) && Math.Abs(a.Beat - b.Beat) < 1e-6 && a.Midspin == b.Midspin && a.Twirl == b.Twirl && a.Ccw == b.Ccw,
        "v2 captured tile " + i);
    }
    // 13. A v1 line still parses: no captured floors, no events.
    var v1 = MultitrackModel.Parse(MultitrackModel.Prefix + " v1 id=2 bpm=150 a=0,90");
    Check(v1 != null && v1.Captured == null && v1.EventsJson == "" && !v1.TimingLocked && v1.InsertSig == "", "v1 still parses");
    // 14. Tiles prefers the captured floors, scaled by size; without them it is Build.
    var tm = new MultitrackModel { Size = 2 }; tm.Angles.Add(0); tm.Angles.Add(0);
    tm.Captured = new List<FakeTile> { new FakeTile { X = 0 }, new FakeTile { X = 1, Y = 0.5, Beat = 1 } };
    var tt = MultitrackLayout.Tiles(tm);
    Check(tt.Length == 2 && Near(tt[1].X, 2) && Near(tt[1].Y, 1) && Near(tt[1].Beat, 1), "Tiles scales captured by size");
    tm.Captured = null;
    Check(MultitrackLayout.Tiles(tm).Length == 3 && Near(MultitrackLayout.Tiles(tm)[1].X, 2), "Tiles falls back to Build");
    // 15. Orbit time comes from the next tile's beat (a SetSpeed halves a 180 sweep's tempo).
    var slow = new[] {
      new FakeTile { X = 0, Tail = 180, Sweep = 180, Beat = 0 },
      new FakeTile { X = 1, Tail = 180, Sweep = 180, Beat = 2 },
      new FakeTile { X = 2, Tail = 180, Beat = 3 } };
    var sk = MultitrackLayout.Planets(slow, 0, 120, 120);
    double orbit0 = -1; foreach (var kk in sk) if (!kk.Both) { orbit0 = kk.Duration; break; }
    Check(Near(orbit0, 2), "orbit duration from beat delta, got " + orbit0);
    var ofnrK = MultitrackLayout.Planets(MultitrackLayout.Build(ofnr, new HashSet<int>(), 1.5), 0, 100, 150);
    var ofnrT = MultitrackLayout.Build(ofnr, new HashSet<int>(), 1.5);
    int oi = 0; bool same = true;
    for (int i = 0; i < ofnrT.Length; i++) {
      if (ofnrT[i].Midspin) continue;
      oi++;   // the snap key
      if (ofnrT[i].Sweep <= 0) continue;
      same &= Math.Abs(ofnrK[oi].Duration - ofnrT[i].Sweep / 180.0 * 100 / 150) < 1e-6; oi++;
    }
    Check(same, "OFNR orbit durations unchanged");
    // 16. FromFloorMatchesBuild: a built track fed back as the game reports its floors (world units,
    //     clockwise-from-up degrees, seconds) gives the same tiles.
    var fa = new List<double>(ofnr); fa.InsertRange(3, new double[] { 999, 270 });
    var ft = MultitrackLayout.Build(fa, new HashSet<int> { 2, 7 }, 1);
    const double ts = 1.5, fbpm = 150;
    bool fsame = true;
    for (int i = 0; i < ft.Length; i++) {
      var b = ft[i];
      bool last = i == ft.Length - 1;
      double exitMath = b.Midspin ? b.Tail : MultitrackLayout.Norm(b.Tail - b.TrackAngle);
      double entryCw = MultitrackLayout.Norm(90 - b.Tail), exitCw = b.Midspin ? entryCw : MultitrackLayout.Norm(90 - exitMath);
      var g = MultitrackLayout.FromFloor(b.X * ts, b.Y * ts, entryCw, exitCw, b.Sweep, b.Beat * 60 / fbpm, fbpm,
                                         b.Midspin, b.Twirl, b.Ccw, ts);
      if (last) { g.TrackAngle = 180; g.Sweep = 0; }
      bool ok = Near(g.X, b.X) && Near(g.Y, b.Y) && NearDeg(g.Rotation, b.Rotation) && NearDeg(g.Tail, b.Tail)
                && NearDeg(g.TrackAngle, b.TrackAngle) && Near(g.Sweep, b.Sweep) && Near(g.Beat, b.Beat)
                && g.Midspin == b.Midspin && g.Twirl == b.Twirl;
      if (!ok) Console.WriteLine("  tile " + i + ": rot " + g.Rotation + "/" + b.Rotation + " ta " + g.TrackAngle + "/" + b.TrackAngle);
      fsame &= ok;
    }
    Check(fsame, "FromFloorMatchesBuild");
    // 16b. The game folds a 4-tick count-in into floor 0: 3 crotchets before every later floor
    //      (always), 3 more half turns of floor 0's sweep (only once play starts); stripped, the
    //      capture matches the build again.
    foreach (bool playing in new[] { false, true }) {
      var ci = new List<FakeTile>();
      for (int i = 0; i < ft.Length; i++) {
        var b = ft[i];
        double exitMath = b.Midspin ? b.Tail : MultitrackLayout.Norm(b.Tail - b.TrackAngle);
        double entryCw = MultitrackLayout.Norm(90 - b.Tail), exitCw = b.Midspin ? entryCw : MultitrackLayout.Norm(90 - exitMath);
        double sweep = b.Sweep + (i == 0 && playing ? 540 : 0), sec = (b.Beat + (i == 0 ? 0 : 3)) * 60 / fbpm;
        ci.Add(MultitrackLayout.FromFloor(b.X * ts, b.Y * ts, entryCw, exitCw, sweep, sec, fbpm, b.Midspin, b.Twirl, b.Ccw, ts));
      }
      MultitrackLayout.StripCountIn(ci, 4, playing);
      bool cis = true;
      for (int i = 0; i < ft.Length - 1; i++) cis &= Near(ci[i].Sweep, ft[i].Sweep) && Near(ci[i].Beat, ft[i].Beat);
      Check(cis, "count-in stripped (playing " + playing + "), got sweep0 " + ci[0].Sweep + "/" + ft[0].Sweep + " beat1 " + ci[1].Beat + "/" + ft[1].Beat);
    }
    var hbm = new MultitrackModel { StartBeat = 1, HostBpm = 100, Bpm = 200 };
    Check(Near(MultitrackLayout.HostBeat(2, hbm), 360), "HostBeat = host angle offset, got " + MultitrackLayout.HostBeat(2, hbm));
    // 17. A captured tile's speed survives the comment (event times need each floor's own tempo).
    var sm = new MultitrackModel { Captured = new List<FakeTile> { new FakeTile { X = 1, Beat = 1, Speed = 2 }, new FakeTile { X = 2, Beat = 2 } } };
    var sp = MultitrackModel.Parse(sm.Serialize());
    Check(sp != null && sp.Captured != null && Near(sp.Captured[0].Speed, 2) && Near(sp.Captured[1].Speed, 1), "captured speed round trip (unset = 1)");
    // 18. An event's angleOffset is in its own floor's beats: at speed 2, 180 degrees is half a base beat.
    var evb = new[] { new FakeTile { Beat = 0, Speed = 1 }, new FakeTile { Beat = 1, Speed = 2 }, new FakeTile { Beat = 1.5 } };
    Check(Near(MultitrackLayout.EventBeat(evb, 1, 180), 1.5), "EventBeat at speed 2, got " + MultitrackLayout.EventBeat(evb, 1, 180));
    Check(Near(MultitrackLayout.EventBeat(evb, 0, 90), 0.5), "EventBeat at speed 1");
    Check(Near(MultitrackLayout.EventBeat(evb, 2, 180), 2.5), "EventBeat unset speed = 1");
    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    Environment.Exit(fails == 0 ? 0 : 1);
  }
}
