using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ADOFAI;
using UnityEngine;

namespace Sapphire
{
    /* Create a multitrack from main tiles (Move, the reverse of Insert hits): the picked tiles become
       the multitrack's hits and leave the main track. They stay real floors, still pressed there, only
       hidden: a clear just-this-tile ColorTrack and a Hide of their icons. Each moved tile carries a
       marker comment naming its multitrack, so deleting the multitrack shows them again. */
    internal static class MultitrackMove
    {
        private const string Prefix = "#sapphire-mtmove ";
        private const string Clear = "00000000";
        internal const string Mark = "00000001";   // its secondary color: not Insert hits' hidden tile
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // The multitrack id, or -1 (nothing usable picked: floor 0, midspins and moved tiles are skipped).
        internal static int Create(scnEditor ed, IEnumerable<int> seqs)
        {
            var floors = ADOBase.lm != null ? ADOBase.lm.listFloors : null;
            if (floors == null || ed.levelData.isOldLevel) return -1;
            var set = new SortedSet<int>();
            foreach (int s in seqs)
                if (s >= 1 && s < floors.Count && !floors[s].midSpin && MovedBy(ed, s) < 0) set.Add(s);
            if (set.Count == 0) return -1;
            var picks = new List<int>(set);

            var secs = new List<double>(); var tails = new List<double>(); var exits = new List<double>(); var ccw = new List<bool>();
            foreach (int p in picks)
            {
                var f = floors[p];
                secs.Add(f.entryTime);
                tails.Add(MultitrackLayout.Norm(90 - f.entryangle * Mathf.Rad2Deg));
                exits.Add(MultitrackLayout.Norm(90 - f.exitangle * Mathf.Rad2Deg));
                ccw.Add(f.isCCW);
            }
            // The host is the last floor hit before the first pick (a midspin lands with its next floor).
            int host = picks[0] - 1;
            while (host > 0 && floors[host].entryTime >= secs[0] - 1e-4) host--;
            double hostBpm = MultitrackWriter.HostBpm(ed, host);
            double delta = secs[0] - floors[host].entryTime;
            var plan = MultitrackLayout.FromPicks(secs, tails, exits, ccw, hostBpm);
            // Tile 0's lead-in can't start before the host hit: a faster lead fits it in.
            if (plan.LeadSec > delta && delta > 1e-6) plan = MultitrackLayout.FromPicks(secs, tails, exits, ccw, hostBpm * plan.LeadSec / delta);

            var m = EditorMultitrack.NewModel(ed);
            m.Bpm = plan.Bpm[0];
            m.StartBeat = Math.Max(0, (delta - plan.LeadSec) * hostBpm / 60.0);
            m.Angles = plan.Angles;
            m.Twirls = plan.Twirls;
            m.Captured = new List<FakeTile>(plan.Tiles);
            m.FromMain = true;
            var speeds = new List<LevelEvent>();
            for (int k = 1; k + 1 < plan.Bpm.Count; k++)
            {
                if (Math.Abs(plan.Bpm[k] / plan.Bpm[k - 1] - 1) <= 1e-6) continue;
                var e = new LevelEvent(k, LevelEventType.SetSpeed);
                e["speedType"] = SpeedType.Bpm;
                e["beatsPerMinute"] = (float)plan.Bpm[k];
                speeds.Add(e);
            }
            m.EventsJson = MultitrackBake.Encode(speeds);
            m.TimingLocked = speeds.Count > 0;

            using (new SaveStateScope(ed))
            {
                MultitrackWriter.Write(ed, host, m);
                Hide(ed, picks, m.Id);
                try { ed.ApplyEventsToFloors(); } catch { }
            }
            return m.Id;
        }

        /* Each pick: hidden, its icons hidden by its own Hide (the level's judgment state kept), and the
           level's Hide state put back on the next floor when that one isn't moved and has none. */
        private static void Hide(scnEditor ed, List<int> picks, int id)
        {
            var moved = new HashSet<int>(picks);
            var was = new Dictionary<int, LevelEvent>();
            foreach (int p in picks) { was[p] = HideAt(ed, p); if (!moved.Contains(p + 1)) was[p + 1] = HideAt(ed, p + 1); }
            int last = ed.levelData.angleData.Count;
            foreach (int p in picks)
            {
                var sb = new StringBuilder(Prefix).Append("id=").Append(id.ToString(Inv));
                var e = new LevelEvent(p, LevelEventType.ColorTrack);
                e["trackColorType"] = TrackColorType.Single;
                e["trackColor"] = Clear;
                e["secondaryTrackColor"] = Mark;
                e["trackGlowIntensity"] = 0f;
                e["justThisTile"] = true;
                ed.events.Add(e);
                var own = FirstHide(ed, p);
                if (own != null) { sb.Append(" own=").Append(own.GetBool("hideTileIcon") ? 1 : 0); own["hideTileIcon"] = true; }
                else ed.events.Add(HideEvent(p, Judge(was[p]), true));
                int n = p + 1;
                if (n <= last && !moved.Contains(n) && FirstHide(ed, n) == null)
                {
                    var w = was[n];
                    ed.events.Add(HideEvent(n, Judge(w), w != null && w.GetBool("hideTileIcon")));
                    sb.Append(" back=1");
                }
                var mark = new LevelEvent(p, LevelEventType.EditorComment);
                mark["comment"] = sb.ToString();
                ed.events.Add(mark);
            }
        }

        // Shows multitrack `id`'s moved tiles again (its deletion). Inside the caller's undo step.
        internal static void Restore(scnEditor ed, int id)
        {
            var drop = new HashSet<LevelEvent>();
            foreach (var mk in ed.events.ToArray())
            {
                if (mk == null || Id(mk) != id) continue;
                int p = mk.floor;
                drop.Add(mk);
                foreach (var e in ed.events)
                    if (e != null && e.floor == p && e.eventType == LevelEventType.ColorTrack && Str(e, "secondaryTrackColor") == Mark && Str(e, "trackColor") == Clear) drop.Add(e);
                string c = Str(mk, "comment");
                var own = FirstHide(ed, p);
                if (c.Contains(" own=0")) { if (own != null) own["hideTileIcon"] = false; }
                else if (!c.Contains(" own=1") && own != null) drop.Add(own);
                if (c.Contains(" back=1")) { var b = FirstHide(ed, p + 1); if (b != null) drop.Add(b); }
            }
            if (drop.Count > 0) ed.events.RemoveAll(e => drop.Contains(e));
        }

        // The multitrack that moved this floor, or -1.
        internal static int MovedBy(scnEditor ed, int floor)
        {
            foreach (var e in ed.events)
                if (e != null && e.floor == floor) { int id = Id(e); if (id >= 0) return id; }
            return -1;
        }

        private static int Id(LevelEvent e)
        {
            if (e.eventType != LevelEventType.EditorComment) return -1;
            string c = Str(e, "comment");
            if (!c.StartsWith(Prefix, StringComparison.Ordinal)) return -1;
            int i = c.IndexOf("id=", StringComparison.Ordinal), j = i + 3;
            while (j < c.Length && char.IsDigit(c[j])) j++;
            int id;
            return i >= 0 && int.TryParse(c.Substring(i + 3, j - i - 3), NumberStyles.Integer, Inv, out id) ? id : -1;
        }

        internal static bool Judge(LevelEvent hide) => hide != null && hide.GetBool("hideJudgment");

        internal static LevelEvent HideEvent(int floor, bool judgment, bool icons)
        {
            var e = new LevelEvent(floor, LevelEventType.Hide);
            e["hideJudgment"] = judgment;
            e["hideTileIcon"] = icons;
            return e;
        }

        // The game carries a Hide to every later floor (ApplyEventsToFloors), so the state on a floor is its last one.
        internal static LevelEvent HideAt(scnEditor ed, int floor)
        {
            LevelEvent best = null;
            foreach (var e in ed.events)
                if (e != null && e.eventType == LevelEventType.Hide && e.floor <= floor && (best == null || e.floor >= best.floor))
                    best = e;
            return best;
        }

        internal static LevelEvent FirstHide(scnEditor ed, int floor)
        {
            foreach (var e in ed.events)
                if (e != null && e.floor == floor && e.eventType == LevelEventType.Hide) return e;
            return null;
        }

        private static string Str(LevelEvent e, string key)
        {
            try { return e[key] as string ?? ""; } catch { return ""; }
        }
    }
}
