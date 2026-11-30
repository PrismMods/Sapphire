// Offline check for the hold + extra hits planner — no game needed:
//   mcs -out:/tmp/hh.exe tools/holdhits-check/HoldHitsTest.cs Sapphire/Editor/Charting/HoldHits.cs Sapphire/Editor/Charting/MultitrackLayout.cs && mono /tmp/hh.exe
// Prints ALL PASS or each failure.
using System; using System.Collections.Generic; using Sapphire;
static class T {
  static int fails = 0;
  static void Check(bool c, string m) { if (!c) { fails++; Console.WriteLine("FAIL " + m); } }
  static bool Near(double a, double b, double tol = 1e-3) => Math.Abs(a - b) < tol;
  static void Main() {
    // 1. Hits sit strictly inside the hold.
    var h = HoldHits.Hits(4, 1, 1);
    Check(h.Count == 3 && Near(h[0], 1) && Near(h[2], 3), "hits 4/1/1 = 1,2,3: " + string.Join(",", h));
    Check(HoldHits.Hits(4, 1, 1.5).Count == 2, "hits 4/1/1.5 = 1,2.5");
    Check(HoldHits.Hits(4, 4, 1).Count == 0, "first hit at the end is no hit");
    Check(HoldHits.Hits(4, 1, 0).Count == 0 && HoldHits.Hits(0, 1, 1).Count == 0, "zero every/hold refused");
    Check(HoldHits.Hits(1000, 0.001, 0.001).Count == HoldHits.MaxHits, "capped");

    // 2. Each segment's beats come back out of angle + turns, and angles stay off 0/360.
    foreach (double b in new[] { 0.25, 0.5, 1, 1.5, 2, 2.5, 3, 4, 7, 8.75 })
    {
      var s = HoldHits.Split(b);
      Check(Near(HoldHits.Beats(s), b, 1e-4), "split " + b + " -> " + s.Angle + "+" + s.Turns + " turns");
      Check(s.Angle >= HoldHits.MinAngle && s.Angle <= 360 - HoldHits.MinAngle, "angle in range at " + b);
      Check(s.Turns >= 0, "turns >= 0 at " + b);
    }
    Check(HoldHits.Split(3).Turns == 1 && Near(HoldHits.Split(3).Angle, 180), "3 beats = straight + one turn");
    Check(HoldHits.Split(2).Turns == 0, "2 beats = hairpin, no turn");

    // 3. The plan covers the whole hold.
    var plan = HoldHits.Plan(4, h);
    double sum = 0; foreach (var s in plan) sum += HoldHits.Beats(s);
    Check(plan.Count == 4 && Near(sum, 4, 1e-3), "plan 4 segments summing 4: " + plan.Count + " " + sum);
    Check(HoldHits.Plan(5, new List<double>()).Count == 1, "no hits = one hold");

    // 4. The lane's fake hits land on the hits, measured from the first.
    var hits = new List<double> { 1, 1.5, 2.25, 4.25, 4.5 };
    var lane = HoldHits.LaneAngles(hits);
    var t = MultitrackLayout.Build(lane, null, 1);
    var hb = MultitrackLayout.HitBeats(t);
    Check(hb.Count == hits.Count - 1, "lane tiles " + hb.Count);
    for (int i = 0; i < hb.Count && i + 1 < hits.Count; i++)
      Check(Near(hb[i], hits[i + 1] - hits[0]), "lane hit " + i + " at " + hb[i]);
    Check(HoldHits.LaneAngles(new List<double> { 1, 3.5 }) == null, "gap over two beats has no lane");

    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL(S)");
  }
}
