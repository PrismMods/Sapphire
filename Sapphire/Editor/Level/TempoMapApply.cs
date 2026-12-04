using System;
using System.Collections.Generic;
using ADOFAI;

namespace Sapphire
{
    /* Re-times main-track floors a..b to the tempo map: each floor keeps its length in beats and gets
       the speed that lands its next hit on the map's beat. Every SetSpeed on a..b is replaced (any
       count, any angleOffset: floor.speed is the tile's timed average), and floor b+1's offset-0
       ones are replaced by the speed they gave, so nothing after the range moves. Multitracks hosted in the range, or running into it,
       move with the same warp of song time (TempoApply.Warp); one undo step for all of it. */
    internal static class TempoMapApply
    {
        private sealed class Track
        {
            public MultitrackWriter.Entry En;
            public List<FakeTile> Tiles;
            public double[] OldT;
        }

        internal static string Apply(scnEditor ed, TempoMap map, int a, int b)
        {
            try
            {
                if (MultitrackSwap.Active) return Loc.T("Leave the multitrack edit first");
                if (ed == null || map == null || map.Points.Count == 0) return Loc.T("No tempo map");
                var lm = ADOBase.lm;
                var ld = ed.levelData;
                // Floor 0's travel is the countdown's, not a timed tile (LiteralBase gives it 0 s).
                if (a < 1) a = 1;
                if (lm.listFloors == null || b < a || b >= lm.listFloors.Count) return Loc.T("Nothing selected");
                lm.CalculateFloorEntryTimes();
                double shift = AudioAnalysis.SongShift(ld);

                string status;
                bool unpressed = false;
                using (new SaveStateScope(ed))
                try
                {
                    var all = MultitrackWriter.FindAll(ed);
                    if (all.Exists(e => e.Model.Hits) && Affected(ed, all, a, b, shift).Count > 0)
                    {
                        // Pressed hits are floors of their own: take them out, find the range again by time.
                        double ta = lm.listFloors[a].entryTime, tb = lm.listFloors[b].entryTime;
                        unpressed = MultitrackInsertWriter.RemoveAll(ed) > 0;
                        lm.CalculateFloorEntryTimes();
                        var fl = lm.listFloors;
                        a = fl.Count; b = -1;
                        for (int i = 1; i < fl.Count; i++)
                        {
                            if (fl[i].entryTime >= ta - 1e-6 && i < a) a = i;
                            if (fl[i].entryTime <= tb + 1e-6) b = i;
                        }
                        if (b < a) return Loc.T("Nothing selected");
                        all = MultitrackWriter.FindAll(ed);
                    }
                    var tracks = Affected(ed, all, a, b, shift);

                    var floors = lm.listFloors;
                    if (!Tweaks.LiteralBase(floors, ld.bpm, out var bpm, out var secs, out var lit, out var seg))
                        return Loc.T("Nothing to apply");
                    int n = b - a + 1;
                    var beats = MapBeats(map, floors, secs, lit, seg, a, b, shift, out var floorT);
                    var bp = new double[n]; var sc = new double[n];
                    Array.Copy(bpm, a, bp, 0, n); Array.Copy(secs, a, sc, 0, n);

                    var nb = TempoApply.Solve(map, floorT[0], bp, sc, beats);
                    // Floor a starts at what a-1 hands on; b+1 keeps its mid-tile SetSpeeds and gets back
                    // the speed it had once its offset-0 ones ran, so nothing after the range moves.
                    double before = Carried(ed, bpm, a - 1);
                    double nextOrig = 0;
                    if (b + 1 < floors.Count) TempoApply.Carried(Carried(ed, bpm, b), SpeedsOn(ed, b + 1), out nextOrig);
                    var writes = TempoApply.Writes(a, before, nb, nextOrig, false, r => EditorChartAnalysis.KeepsBase((float)r));

                    int removed = ed.events.RemoveAll(e => e != null && e.eventType == LevelEventType.SetSpeed && e.floor >= a
                                                           && (e.floor <= b || e.floor == b + 1 && Offset(e) <= 0));
                    foreach (var w in writes)
                    {
                        if (w.Floor >= floors.Count) continue;
                        var ev = new LevelEvent(w.Floor, LevelEventType.SetSpeed);
                        string key = w.Multiplier ? "bpmMultiplier" : "beatsPerMinute";
                        ev["speedType"] = w.Multiplier ? SpeedType.Multiplier : SpeedType.Bpm;
                        if (!EditorQuickChart.SetNum(ev, key, w.Value)) ev[key] = (float)w.Value;
                        EditorQuickChart.Enable(ev, key);
                        ed.events.Add(ev);
                    }
                    try { ed.ApplyEventsToFloors(); } catch { }
                    try { ed.RemakePath(true, true); } catch { }
                    status = string.Format(Loc.T("Applied: {0} tiles, {1} SetSpeeds written, {2} removed"), n, writes.Count, removed);

                    if (tracks.Count > 0)
                    {
                        lm.CalculateFloorEntryTimes();
                        foreach (var t in tracks) Retime(ed, map, t, floorT, beats, shift);
                        status += " · " + string.Format(Loc.T("{0} multitracks re-timed"), tracks.Count);
                    }
                }
                finally
                {
                    // Back in even when the range came up empty: hits removed here are ours to restore.
                    if (unpressed) MultitrackInsertWriter.InsertAll(ed);
                }
                return status;
            }
            catch (Exception ex)
            {
                SapphireLog.Log("TempoMapApply: " + ex);
                return Loc.T("Apply failed (see SapphireLog)");
            }
        }

        private static double Offset(LevelEvent e) { try { return e.GetFloat("angleOffset"); } catch { return 0; } }

        // A floor's SetSpeeds in level order, as scnGame.ApplyEventsToFloors reads them.
        private static List<SpeedEvent> SpeedsOn(scnEditor ed, int floor)
        {
            var list = new List<SpeedEvent>();
            foreach (var e in ed.events)
            {
                if (e == null || e.eventType != LevelEventType.SetSpeed || e.floor != floor) continue;
                bool mult = (SpeedType)e["speedType"] == SpeedType.Multiplier;
                list.Add(new SpeedEvent { Offset = Offset(e), Multiplier = mult, Value = e.GetFloat(mult ? "bpmMultiplier" : "beatsPerMinute") });
            }
            return list;
        }

        /* The bpm floor i hands on. floor.speed is it unless a SetSpeed sits mid-tile (angleOffset > 0):
           then walk back to a floor without one and replay the SetSpeeds from there. */
        private static double Carried(scnEditor ed, double[] bpm, int i)
        {
            int j = i;
            while (j > 0 && SpeedsOn(ed, j).Exists(s => s.Offset > 0)) j--;
            double v = bpm[j];
            for (int k = j + 1; k <= i; k++) v = TempoApply.Carried(v, SpeedsOn(ed, k), out _);
            return v;
        }

        /* Each floor's length in map beats over a..b and the old hits of a..b+1 (song seconds). A
           floor keeps its beats in the chart's literal base; the map may sit an octave off it, which
           is settled once per tempo segment. */
        private static double[] MapBeats(TempoMap map, List<scrFloor> floors, double[] secs, double[] lit, int[] seg,
                                         int a, int b, double shift, out double[] floorT)
        {
            int n = b - a + 1;
            var beats = new double[n];
            floorT = new double[n + 1];
            double oct = 1;
            for (int k = 0; k < n; k++)
            {
                int i = a + k;
                floorT[k] = floors[i].entryTime + shift;
                if (k == 0 || seg[i] != seg[i - 1]) oct = TempoApply.Octave(map.BpmAt(floorT[k]), lit[i]);
                beats[k] = secs[i] * lit[i] * oct / 60.0;
            }
            floorT[n] = b + 1 < floors.Count ? floors[b + 1].entryTime + shift : floorT[n - 1] + secs[b];
            return beats;
        }

        // Song time of floor a's hit and the map beats from it to floor b's hit: a ramp's anchors.
        internal static bool Measure(scnEditor ed, TempoMap map, int a, int b, out double tA, out double beats)
        {
            tA = beats = 0;
            var lm = ADOBase.lm;
            if (ed == null || map == null || a < 1 || b <= a || b >= lm.listFloors.Count) return false;
            lm.CalculateFloorEntryTimes();
            if (!Tweaks.LiteralBase(lm.listFloors, ed.levelData.bpm, out _, out var secs, out var lit, out var seg)) return false;
            var bt = MapBeats(map, lm.listFloors, secs, lit, seg, a, b - 1, AudioAnalysis.SongShift(ed.levelData), out var floorT);
            tA = floorT[0];
            foreach (var x in bt) beats += x;
            return beats > 0;
        }

        // Tracks the range moves: hosted inside it, or hosted before it with tiles after its start.
        // Later hosts carry their tracks along untouched.
        private static List<Track> Affected(scnEditor ed, List<MultitrackWriter.Entry> all, int a, int b, double shift)
        {
            var list = new List<Track>();
            var floors = ADOBase.lm.listFloors;
            double tA = floors[a].entryTime + shift;
            foreach (var en in all)
            {
                if (en.Host < 0 || en.Host > b || en.Host >= floors.Count) continue;
                var m = en.Model;
                var tiles = m.Captured != null && m.Captured.Count > 0
                    ? new List<FakeTile>(m.Captured)
                    : new List<FakeTile>(MultitrackLayout.Build(m.Angles, m.Twirls, 1));
                if (tiles.Count == 0 || m.Bpm <= 0) continue;
                double hb = MultitrackWriter.HostBpm(ed, en.Host);
                double t0 = floors[en.Host].entryTime + shift + m.StartBeat * 60.0 / hb;
                var oldT = new double[tiles.Count];
                for (int k = 0; k < tiles.Count; k++) oldT[k] = t0 + tiles[k].Beat * 60.0 / m.Bpm;
                if (en.Host < a && oldT[oldT.Length - 1] <= tA) continue;
                list.Add(new Track { En = en, Tiles = tiles, OldT = oldT });
            }
            return list;
        }

        // Moves one track's tiles with the warp; tile 0 keeps Speed 1, so m.Bpm becomes its new tempo
        // and the other tiles' tempos go back as Bpm SetSpeeds the way MultitrackMove.Create writes them.
        private static void Retime(scnEditor ed, TempoMap map, Track t, double[] floorT, double[] beats, double shift)
        {
            var m = t.En.Model;
            int host = t.En.Host;
            var newT = TempoApply.Warp(map, floorT, beats, t.OldT);
            int L = t.Tiles.Count;
            var oldBpm = new double[L];
            for (int k = 0; k < L; k++) oldBpm[k] = m.Bpm * (t.Tiles[k].Speed > 0 ? t.Tiles[k].Speed : 1);
            var tb = TempoApply.TileBpms(t.OldT, newT, oldBpm);
            double lead = tb[0];
            for (int k = 0; k < L; k++)
            {
                var f = t.Tiles[k];
                f.Speed = tb[k] / lead;
                f.Beat = (newT[k] - newT[0]) * lead / 60.0;
                t.Tiles[k] = f;
            }
            var evs = MultitrackBake.Decode(m.EventsJson);
            evs.RemoveAll(e => e != null && e.eventType == LevelEventType.SetSpeed);
            int speeds = 0;
            for (int k = 1; k < L; k++)
            {
                if (Math.Abs(tb[k] / tb[k - 1] - 1) <= 1e-6) continue;
                var e = new LevelEvent(k, LevelEventType.SetSpeed);
                e["speedType"] = SpeedType.Bpm;
                e["beatsPerMinute"] = (float)tb[k];
                evs.Add(e);
                speeds++;
            }
            var floors = ADOBase.lm.listFloors;
            double th = floors[host].entryTime + shift;
            double hb = MultitrackWriter.HostBpm(ed, host);
            m.Bpm = lead;
            m.StartBeat = Math.Max(0, (newT[0] - th) * hb / 60.0);
            m.Captured = t.Tiles;
            m.EventsJson = MultitrackBake.Encode(evs);
            m.TimingLocked |= speeds > 0;
            MultitrackWriter.Write(ed, host, m);
        }
    }
}
