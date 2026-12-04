// Tempo map maths, apply and build (Sapphire/Util/TempoMap.cs, TempoApply.cs, TempoMapBuild.cs). Run:
//   mcs -out:$TMPDIR/tm.exe tools/tempo-map-check/TempoMapTest.cs Sapphire/Util/TempoMap.cs Sapphire/Util/TempoApply.cs \
//        Sapphire/Util/TempoMapBuild.cs Sapphire/Util/BaseTempo.cs && mono $TMPDIR/tm.exe
using System;
using System.Collections.Generic;
using Sapphire;

static class TempoMapTest
{
  static int fails;
  static void Check(bool c, string m) { if (!c) { fails++; Console.WriteLine("FAIL " + m); } }
  static bool Near(double a, double b, double eps = 1e-9) { return Math.Abs(a - b) <= eps; }

  static TempoMap Map(params object[] p)
  {
    var m = new TempoMap();
    for (int i = 0; i < p.Length; i += 3) m.Points.Add(new TempoPoint(Convert.ToDouble(p[i]), Convert.ToDouble(p[i + 1]), (TempoShape)p[i + 2]));
    return m;
  }
  const TempoShape J = TempoShape.Jump, L = TempoShape.Linear, I = TempoShape.EaseIn, O = TempoShape.EaseOut;

  static bool Keeps(double r) { double l = Math.Log(r, 2); return Math.Abs(l - Math.Round(l)) < 1e-3; }
  static string Join(double[] a) { return string.Join(",", a); }

  static void ApplyTests()
  {
    var flat = Map(0, 200, J);
    var nb = TempoApply.Solve(flat, 0, new double[] { 200, 400, 200 }, new double[] { 0.3, 0.15, 0.3 }, new double[] { 1, 0.5, 1 });
    Check(Near(nb[0], 200) && Near(nb[1], 400) && Near(nb[2], 200), "solve flat keeps speeds: " + Join(nb));

    nb = TempoApply.Solve(Map(0, 100, J), 0, new double[] { 200, 400 }, new double[] { 0.3, 0.15 }, new double[] { 1, 0.5 });
    Check(Near(nb[0], 100) && Near(nb[1], 200), "solve jump halves: " + Join(nb));

    var ramp = Map(0, 200, L, 3, 100, J);
    double[] bpm = { 200, 200, 200 }, secs = { 0.3, 0.3, 0.3 };
    nb = TempoApply.Solve(ramp, 0, bpm, secs, new double[] { 1, 1, 1 });
    double t = 0; bool onBeats = true; string got = "";
    for (int k = 0; k < 3; k++) { t += secs[k] * bpm[k] / nb[k]; got += t + " "; onBeats &= Near(t, ramp.TimeAt(k + 1)); }
    Check(onBeats, "solve ramp lands hits on the map's beats: " + got);

    nb = TempoApply.Solve(Map(0, 160, J), 0, new double[] { 2722 }, new double[] { 0.154 }, new double[] { 0.154 * 200 / 60 });
    Check(Near(nb[0] / 160, 2722.0 / 200), "solve keeps an Hz factor: " + nb[0]);

    nb = TempoApply.Solve(Map(0, 150, J), 0, new double[] { 140, 140, 140 }, new double[] { 60.0 / 140, 0, 60.0 / 140 }, new double[] { 1, 0, 1 });
    Check(nb[1] == nb[0] && TempoApply.Writes(1, 140, nb, 140, false, Keeps).Count == 2,
          "solve: a midspin takes the tempo around it, no extra SetSpeeds: " + Join(nb));
    nb = TempoApply.Solve(flat, 0, new double[] { 300, 200 }, new double[] { 0, 0.3 }, new double[] { 0, 1 });
    Check(nb[0] == nb[1], "solve: a leading midspin takes the next tempo: " + Join(nb));
    nb = TempoApply.Solve(flat, 0, new double[] { 300 }, new double[] { 0 }, new double[] { 0 });
    Check(nb[0] == 300, "solve: a lone midspin keeps its bpm: " + nb[0]);

    // The game hands on the last offset's speed; floor.speed is only the tile's average.
    var evs = new List<SpeedEvent> { new SpeedEvent { Offset = 90, Value = 200 } };
    double s0;
    Check(TempoApply.Carried(100, evs, out s0) == 200 && s0 == 100, "carried: a mid-tile Bpm hands on its own speed");
    evs = new List<SpeedEvent> {
      new SpeedEvent { Offset = 90, Multiplier = true, Value = 2 },
      new SpeedEvent { Offset = 45, Value = 300 },
      new SpeedEvent { Offset = 0, Multiplier = true, Value = 1.5 },
      new SpeedEvent { Offset = 0, Multiplier = true, Value = 2 } };
    Check(Near(TempoApply.Carried(100, evs, out s0), 600) && Near(s0, 300), "carried: offsets ascending, level order within one: " + s0);
    Check(TempoApply.Carried(120, new List<SpeedEvent>(), out s0) == 120 && s0 == 120, "carried: no SetSpeed");

    Check(TempoApply.Octave(440, 220) == 2 && TempoApply.Octave(95, 300) == 0.25 && TempoApply.Octave(200, 190) == 1, "octave");

    Check(TempoApply.Writes(10, 200, new double[] { 200, 200, 200 }, 200, false, Keeps).Count == 0, "flat writes nothing");
    var w = TempoApply.Writes(10, 200, new double[] { 200, 400, 400, 180 }, 200, false, Keeps);
    Check(w.Count == 3 && w[0].Floor == 11 && w[0].Multiplier && Near(w[0].Value, 2)
          && w[1].Floor == 13 && !w[1].Multiplier && Near(w[1].Value, 180)
          && w[2].Floor == 14 && !w[2].Multiplier && Near(w[2].Value, 200), "writes: x2, 180, restore 200 (" + w.Count + ")");
    Check(TempoApply.Writes(0, 200, new double[] { 200.05 }, 200, true, Keeps).Count == 0, "writes tolerance 0.05%");
  }

  static void TrackTests()
  {
    var map = Map(0, 200, L, 10, 100, J);
    double tStart = map.TimeAt(map.BeatAt(1.0) + 2);
    double[] beats = { 0, 1, 2.5 };
    var tt = TempoApply.TrackTimes(map, tStart, beats, 1);
    bool ok = tt != null && tt.Length == 3;
    for (int k = 0; ok && k < 3; k++) ok &= Near(tt[k], map.TimeAt(map.BeatAt(tStart) + beats[k])) && (k == 0 || tt[k] > tt[k - 1]);
    Check(ok, "track times on the map's beats, increasing");

    double[] floorT = { 1, 1.3, 1.6, 1.9 }, fb = { 1, 1, 1 };
    var w = TempoApply.Warp(map, floorT, fb, new double[] { 0.5, 1, 1.15, 1.6, 2.5 });
    double b0 = map.BeatAt(1);
    Check(w != null && Near(w[0], 0.5) && Near(w[1], 1) && Near(w[2], map.TimeAt(b0 + 0.5)) && Near(w[3], map.TimeAt(b0 + 2))
          && Near(w[4], 2.5 + map.TimeAt(b0 + 3) - 1.9), "warp: before kept, inside on beats, after shifted");

    var tb = TempoApply.TileBpms(new double[] { 0, 1, 2, 2, 3 }, new double[] { 0, 0.5, 1.5, 1.5, 2 }, new double[] { 100, 100, 100, 100, 100 });
    Check(tb != null && Near(tb[0], 200) && Near(tb[1], 100) && Near(tb[2], 100) && Near(tb[3], 200) && Near(tb[4], 200),
          "tile bpms scale by old/new duration; midspin and last carry the factor: " + (tb == null ? "null" : Join(tb)));
  }

  // Parallel Universe Shifter's real tempo (tools/tempo-harness/pus_gt.py): (seconds, BPM), linear between.
  static readonly double[,] PUS = { {0,150},{52,150},{56,110},{72,110},{75,140},{79,175},{82,175},{132,175},
    {135,135},{144,135},{150,160},{156,198},{165,200},{172,225},{180,262},{185,262},{216,262},{220,100},
    {225,100},{230,145},{235,150},{260,150},{270,160},{278,220},{285,220},{288,222},{360,300},{365,360},
    {368,435},{372,440},{405,440},{410,190},{415,190},{432,190} };
  static double Gt(double t)
  {
    int n = PUS.GetLength(0);
    if (t <= PUS[0, 0]) return PUS[0, 1];
    for (int i = 0; i + 1 < n; i++)
      if (t <= PUS[i + 1, 0]) return PUS[i, 1] + (PUS[i + 1, 1] - PUS[i, 1]) * (t - PUS[i, 0]) / (PUS[i + 1, 0] - PUS[i, 0]);
    return PUS[n - 1, 1];
  }

  static void BuildTests()
  {
    Check(TempoMapBuild.SnapBpm(262.4) == 262 && TempoMapBuild.SnapBpm(100.4) == 100 && TempoMapBuild.SnapBpm(34.8) == 34.8
          && TempoMapBuild.SnapBpm(150.0) == 150, "snap: " + TempoMapBuild.SnapBpm(262.4) + "," + TempoMapBuild.SnapBpm(34.8));

    var ct = new List<double>(); var cb = new List<double>();
    for (double t = 0; t <= 60; t += 3) { ct.Add(t); cb.Add(199.8 + 0.3 * Math.Sin(t)); }
    var flat = TempoMapBuild.FromCurve(ct.ToArray(), cb.ToArray(), 1);
    Check(flat != null && flat.Points.Count == 1 && flat.Points[0].Bpm == 200, "flat curve is one point at 200: " + (flat == null ? "null" : flat.Encode()));

    ct.Clear(); cb.Clear();
    for (double t = 0; t <= 432; t += 3) { ct.Add(t); cb.Add(Gt(t)); }
    var pus = TempoMapBuild.FromCurve(ct.ToArray(), cb.ToArray(), 1);
    int bad = 0; string first = "";
    for (int t = 0; t <= 432 && pus != null; t++)
    {
      bool near = false;
      for (int i = 0; i < PUS.GetLength(0); i++) if (Math.Abs(t - PUS[i, 0]) <= 3) near = true;
      if (near) continue;
      double e = Math.Abs(pus.BpmAt(t) - Gt(t)) / Gt(t);
      if (e > 0.03) { bad++; if (first == "") first = "t=" + t + " map " + pus.BpmAt(t) + " truth " + Gt(t); }
    }
    Check(pus != null && bad == 0, "PUS within 3% away from corners: " + bad + " misses, first " + first);
    Check(pus != null && pus.BpmAt(20) == 150, "PUS opening flat snapped to 150: " + (pus == null ? 0 : pus.BpmAt(20)));

    var c95t = new List<double>(); var c95 = new List<double>();
    for (double t = 0; t <= 60; t += 3) { c95t.Add(t); c95.Add(95); }
    var cht = new List<double>(); var chb = new List<double>();
    for (double t = 0; t <= 60; t += 1) { cht.Add(t); chb.Add(190); }
    Check(TempoMapBuild.OctaveFor(c95t.ToArray(), c95.ToArray(), cht.ToArray(), chb.ToArray()) == 2, "octave: 95 curve, 190 chart -> x2");

    var ramps = new List<BaseTempo.Ramp> { new BaseTempo.Ramp { First = 2, Last = 5, From = 200, To = 160 } };
    var fc = TempoMapBuild.FromChart(new double[] { 0, 1, 2, 3, 4, 5, 6 }, new double[] { 200, 200, 190, 180, 170, 160, 160 }, ramps);
    Check(fc.Encode() == "sapphire-tempo v1 0,200,J;1,200,L;5,160,J", "from chart ramp: " + fc.Encode());
    fc = TempoMapBuild.FromChart(new double[] { 0, 1, 2 }, new double[] { 200, 200, 150 }, new List<BaseTempo.Ramp>());
    Check(fc.Encode() == "sapphire-tempo v1 0,200,J;2,150,J", "from chart jump: " + fc.Encode());
  }

  static void RampTests()
  {
    // A lane click on the line must not reshape it: the new point takes the split segment's shape.
    foreach (var s in new[] { J, L })
    {
      var line = Map(0, 150, s, 60, 200, J);
      double bpm45 = line.BpmAt(45), beat60 = line.BeatAt(60);
      line.AddOnLine(30);
      Check(line.Points.Count == 3 && Near(line.BpmAt(45), bpm45) && Near(line.BeatAt(60), beat60),
            "add on line keeps a " + s + " map: " + line.Encode());
    }
    var lone = Map(10, 150, L);
    lone.AddOnLine(4);
    lone.AddOnLine(40);
    // Beat 0 sits on the first point, so compare beats between two times.
    Check(lone.Points.Count == 3 && Near(lone.BeatAt(50) - lone.BeatAt(0), 50 * 150 / 60.0), "add on line before / after the ends: " + lone.Encode());

    Check(Near(TempoMap.RampSeconds(12, 200, 160, L), 4.0), "ramp seconds linear: " + TempoMap.RampSeconds(12, 200, 160, L));
    Check(Near(TempoMap.RampSeconds(12, 200, 160, I), 60 * 12 / (200 - 40 / 3.0)), "ramp seconds ease in");
    Check(Near(TempoMap.RampSeconds(12, 200, 160, O), 60 * 12 / (200 - 80 / 3.0)), "ramp seconds ease out");
    var m = Map(0, 200, J, 8, 300, J, 20, 250, J);
    m.PlaceRamp(6, 12, 200, 160, L, false);
    Check(m.Encode() == "sapphire-tempo v1 0,200,J;6,200,L;10,160,J;20,250,J", "place ramp, stay: " + m.Encode());
    Check(Near(m.BeatAt(10) - m.BeatAt(6), 12), "ramp spans the selection's 12 beats: " + (m.BeatAt(10) - m.BeatAt(6)));
    m = Map(0, 200, J, 8, 300, J, 20, 250, J);
    m.PlaceRamp(6, 12, 200, 160, L, true);
    Check(m.Encode() == "sapphire-tempo v1 0,200,J;6,200,L;10,200,J;20,250,J", "place ramp, back to old tempo: " + m.Encode());
  }

  static void Main()
  {
    var m = Map(0, 120, J, 10, 180, J);
    Check(Near(m.BpmAt(5), 120) && Near(m.BpmAt(10), 180), "jump bpm: " + m.BpmAt(5) + "," + m.BpmAt(10));
    Check(Near(m.BeatAt(10), 20) && Near(m.BeatAt(12), 26), "jump beats: " + m.BeatAt(10) + "," + m.BeatAt(12));
    Check(Near(m.TimeAt(26), 12), "jump inverse: " + m.TimeAt(26));

    m = Map(0, 100, L, 10, 200, J);
    Check(Near(m.BpmAt(5), 150) && Near(m.BeatAt(10), 25) && Near(m.TimeAt(25), 10), "linear: " + m.BpmAt(5) + "," + m.BeatAt(10) + "," + m.TimeAt(25));

    m = Map(0, 100, I, 10, 200, J);
    Check(Near(m.BpmAt(5), 125) && Near(m.BeatAt(10), 10 / 60.0 * (100 + 100 / 3.0)), "ease in: " + m.BpmAt(5) + "," + m.BeatAt(10));

    m = Map(0, 100, O, 10, 200, J);
    Check(Near(m.BpmAt(5), 175) && Near(m.BeatAt(10), 10 / 60.0 * (100 + 200 / 3.0)), "ease out: " + m.BpmAt(5) + "," + m.BeatAt(10));

    m = Map(2, 120, J);
    Check(Near(m.BeatAt(0), -4) && Near(m.TimeAt(-4), 0), "before first: " + m.BeatAt(0) + "," + m.TimeAt(-4));

    var rt = Map(0, 150, J, 52, 150, L, 56, 110, I, 72, 175, O, 90, 200, J);
    double worst = 0;
    for (double t = -5; t <= 120; t += 0.37) worst = Math.Max(worst, Math.Abs(rt.TimeAt(rt.BeatAt(t)) - t));
    Check(worst < 1e-6, "round trip worst " + worst);

    var back = TempoMap.Decode(rt.Encode());
    bool same = back != null && back.Points.Count == rt.Points.Count;
    for (int i = 0; same && i < rt.Points.Count; i++)
      same = back.Points[i].Time == rt.Points[i].Time && back.Points[i].Bpm == rt.Points[i].Bpm && back.Points[i].Shape == rt.Points[i].Shape;
    Check(same, "codec round trip: " + rt.Encode());
    Check(TempoMap.Decode("sapphire-tempo v2 0,120,J") == null, "codec: other version");
    Check(TempoMap.Decode("hello") == null, "codec: not ours");
    Check(TempoMap.Decode("sapphire-tempo v1 0,abc,J") == null, "codec: malformed");
    Check(TempoMap.Decode("sapphire-tempo v1 ") == null, "codec: no points");

    m = Map(10, 1, J, 0, 2, J, 10, 3, J);
    m.Sort();
    Check(m.Points.Count == 2 && m.Points[0].Time == 0 && m.Points[0].Bpm == 2 && m.Points[1].Time == 10 && m.Points[1].Bpm == 3,
          "sort: later duplicate wins, got " + m.Encode());

    ApplyTests();
    TrackTests();
    BuildTests();
    RampTests();
    var m1 = Map(0, 120, J); var m2 = Map(0, 140, J);
    Check(TempoMap.FirstOf(new[] { "x", m1.Encode(), m2.Encode() }) == 1 && TempoMap.FirstOf(new[] { "x" }) == -1,
          "store: the first decodable map wins");

    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    Environment.Exit(fails == 0 ? 0 : 1);
  }
}
