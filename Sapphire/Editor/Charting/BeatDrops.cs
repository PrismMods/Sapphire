using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ADOFAI;
using DG.Tweening;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* Beat drops (the Kikai construct), in lanes. Each lane has a marker tile on the judge line and
       fake midspins that fall into it, landing on each note's hit; all camera-relative Floor objects,
       made once and reused. Applying picks to a lane rebuilds that whole lane from the level: its
       notes are read back from their own moves (each keeps the fall, height, fade and ease it was
       applied with), droppers are pooled so no two overlap, and every move is written again. The
       names and the pure maths live in BeatDropLayout. */
    internal static class BeatDrops
    {
        private const string EventTag = "sapDrops";
        private static readonly string[] Modes = { "Drops", "Particles", "Pseudo rows" };
        private static readonly string[] Eases = { "Linear", "InQuad" };
        private static readonly Ease[] EaseOf = { Ease.Linear, Ease.InQuad };

        // Window state, kept for the session. Lane geometry is read back from the level on Open.
        private static DropMode _mode = DropMode.Drops;
        private static int _lanes = 1;
        private static double _spacing = 1.2;
        private static readonly double[] _judge = { 3, -1 };
        private static double _fall = 4, _height = 4, _fade = 1;
        private static int _ease;
        private static bool _flash;
        private static int _slots = 8;              // C: slots per row
        private static double _rowSpacing = 0.6;   // C: its own spacing (lanes default to 1.2)
        private static string _image = "";          // B: note image in the level folder; empty = built-in
        private const string NoteImageName = "sapphire_note.png";
        private static string _last = "";

        private static readonly PanelKit K = new PanelKit("SapphireBeatDrops", 946, PanelKit.PaletteW, focusable: true);
        private static bool _open;
        private static string _level;           // the level the window's geometry was read from
        private static bool _removed, _selGone;  // decorations deleted during this apply
        private static string _sig;

        internal static void Open(scnEditor ed) { _open = true; _sig = null; _last = ""; ReadGeometry(ed); _level = LevelKey(ed); }

        private static string LevelKey(scnEditor ed)
        {
            string path = "";
            try { path = ADOBase.levelPath ?? ""; } catch { }
            return path + "|" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ed.levelData);
        }
        private static void Close() { _open = false; K.Show(false); }

        // Ticked by EditorTileMenu, beside the picks it acts on.
        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (!_open || ed == null || ed.playMode || !MainClass.EditorSuiteOn) { K.Show(false); return; }
            // Another level: its lanes, not the last level's, are what an apply must keep in place.
            string level = LevelKey(ed);
            if (level != _level) { _level = level; _last = ""; ReadGeometry(ed); }
            int n = EditorPicks.Count;
            if (n == 0) try { n = ed.selectedFloors.Count; } catch { }
            string sig = string.Join("|", n, _mode, _lanes, _spacing, _judge[0], _judge[1], _fall, _height, _fade, _ease, _flash, _slots, _rowSpacing, _image, _last);
            if (K.SyncWidth()) _sig = null;
            if (!K.Built || sig != _sig) { _sig = sig; Build(n); }
            K.Show(true);
            K.TickScroll();
        }

        internal static void Dispose() { _open = false; K.Dispose(); }

        private static void Build(int n)
        {
            K.LblW = PanelKit.PaletteLblW;
            K.Scrollable = true;
            K.DefaultH = 330f;
            K.Rebuild(Loc.T("Beat drops"), Close, new Vector2(380f, -160f));
            ResizeHandle.AttachAll((RectTransform)K.PanelGo.transform, true, PanelKit.PaletteMinW, PanelKit.PaletteMinH);
            float y = -34f;
            y = K.SegRow(y, Loc.T("Mode"), Modes.Select(Loc.T).ToArray(), () => (int)_mode, v => _mode = (DropMode)v);
            bool rows = _mode == DropMode.Rows;
            if (rows)
            {
                y = K.IntRow(y, Loc.T("Slots"), _slots, v => _slots = Math.Max(1, Math.Min(16, v)));
                y = K.FloatRow(y, Loc.T("Spacing (tiles)"), (float)_rowSpacing, v => _rowSpacing = v);
            }
            else
            {
                y = K.IntRow(y, Loc.T("Lanes"), _lanes, v => _lanes = Math.Max(1, Math.Min(8, v)));
                y = K.FloatRow(y, Loc.T("Spacing (tiles)"), (float)_spacing, v => _spacing = v);
            }
            y = K.FloatRow(y, Loc.T("Judge X"), (float)_judge[0], v => _judge[0] = v);
            y = K.FloatRow(y, Loc.T("Judge Y"), (float)_judge[1], v => _judge[1] = v);
            // How fast they drop: the fall time, or the same thing as a speed (height / fall time).
            y = K.FloatRow(y, Loc.T("Fall time (beats)"), (float)_fall, v => _fall = Math.Max(0, v));
            double speed = _fall > 1e-9 ? Math.Abs(_height) / _fall : 0;
            y = K.FloatRow(y, Loc.T("Drop speed (tiles/beat)"), (float)speed, v => { if (v > 1e-6) _fall = Math.Abs(_height) / v; });
            y = K.FloatRow(y, Loc.T("Drop height (tiles)"), (float)_height, v => _height = v);
            bool parts = _mode == DropMode.Particles;
            if (!parts)
            {
                y = K.FloatRow(y, Loc.T("Fade time (beats)"), (float)_fade, v => _fade = Math.Max(0, v));
                y = K.SegRow(y, Loc.T("Ease"), Eases, () => _ease, v => _ease = v);
            }
            else y = K.FieldRow(y, Loc.T("Image"), _image, v => _image = (v ?? "").Trim());
            if (!rows) y = K.ToggleRow(y, Loc.T("Hit flash"), _flash, v => _flash = v);
            if (parts)
            {
                K.Status(Loc.T("Travel time is in seconds at the level's BPM"), y);
                y -= 32f;
            }
            if (!rows)
            {
                var names = new string[_lanes];
                for (int i = 0; i < _lanes; i++) names[i] = string.Format(Loc.T("Lane {0}"), i + 1);
                y = K.TabRow(y, names, -1, i => Run((ed, picks) => ApplyLane(ed, picks, i + 1)), Math.Min(_lanes, 4));
            }
            else y = K.PrimaryRow(y, Loc.T("Apply to picked tiles"), () => Run(ApplyRows));
            y = K.PrimaryRow(y, Loc.T("Remove picks' drops"), () => Run(RemovePicks));
            string status = n > 0 ? string.Format(Loc.T("{0} tiles · applying again replaces their drops"), n)
                                  : Loc.T("Pick tiles first (Option-click, or Select midspins)");
            K.Status(_last.Length > 0 ? _last : status, y);
            y -= 32f;
            K.SetHeight(y);
        }

        private static void Run(Func<scnEditor, List<int>, string> act)
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return;
            _removed = _selGone = false;
            string msg = act(ed, EditorPicks.Targets(ed));
            if (_removed) MultitrackWriter.AfterRemovals(ed, _selGone);
            if (msg == null) return;
            _last = msg;
            Notify(ed, msg);
        }

        // Lane geometry from the level's lane markers; the defaults when there are none.
        private static void ReadGeometry(scnEditor ed)
        {
            var xs = new Dictionary<int, Vector2>();
            try
            {
                foreach (var d in ed.levelData.decorations)
                {
                    if (d == null || d.eventType != LevelEventType.AddObject) continue;
                    string tag = Str(d, "tag");
                    for (int l = 1; l <= 8; l++)
                        if (MultitrackLayout.HasToken(tag, BeatDropLayout.MarkerTag(l)) && d["position"] is Vector2 p) xs[l] = p;
                }
            }
            catch { }
            try { if (BeatDropLayout.FlashLanes(Collect(ed)).Count > 0) _flash = true; else if (xs.Count > 0) _flash = false; } catch { }
            ReadRowGeometry(ed, xs.Count == 0);
            if (xs.Count == 0) { _lanes = 1; _spacing = 1.2; return; }
            _lanes = xs.Keys.Max();
            if (xs.TryGetValue(1, out var a) && xs.TryGetValue(2, out var b)) _spacing = b.x - a.x;
            _judge[0] = xs.Values.Average(v => v.x);
            _judge[1] = xs.OrderBy(kv => kv.Key).First().Value.y;
        }

        // Slots and row spacing from one pooled row's objects; the judge too when no lane has a marker.
        private static void ReadRowGeometry(scnEditor ed, bool judgeFromRows)
        {
            List<Vector2> row = null;
            try
            {
                var byTag = new Dictionary<string, List<Vector2>>();
                foreach (var d in ed.levelData.decorations)
                    if (d != null && d.eventType == LevelEventType.AddObject && BeatDropLayout.ParseRow(Str(d, "tag"), out _, out _) && d["position"] is Vector2 p)
                    {
                        if (!byTag.TryGetValue(Str(d, "tag"), out var l)) byTag[Str(d, "tag")] = l = new List<Vector2>();
                        l.Add(p);
                    }
                row = byTag.Values.FirstOrDefault();
            }
            catch { }
            if (row == null || row.Count == 0)
            {
                _slots = 8; _rowSpacing = 0.6;
                if (judgeFromRows) { _judge[0] = 3; _judge[1] = -1; }
                return;
            }
            _slots = row.Count;
            if (row.Count > 1) _rowSpacing = (row.Max(v => v.x) - row.Min(v => v.x)) / (row.Count - 1);
            if (judgeFromRows) { _judge[0] = row.Average(v => v.x); _judge[1] = row[0].y - BeatDropLayout.LandAbove; }
        }

        private static List<int> Picks(List<int> seqs, int floorCount)
        {
            var set = new SortedSet<int>();
            foreach (int s in seqs) if (s >= 1 && s < floorCount) set.Add(s);
            return new List<int>(set);
        }

        private static Func<int, double> SpbAt(scnEditor ed) => f => 60.0 / MultitrackWriter.HostBpm(ed, f);

        // Picks onto one lane in the window's mode and values; every lane they leave is rebuilt too.
        internal static string ApplyLane(scnEditor ed, List<int> seqs, int lane)
        {
            var floors = ADOBase.lm != null ? ADOBase.lm.listFloors : null;
            if (floors == null) return null;
            var picks = Picks(seqs, floors.Count);
            if (picks.Count == 0) return Loc.T("Pick tiles first (Option-click, or Select midspins)");
            int droppers, inLane;
            bool wrote = false, kept = false;
            using (new SaveStateScope(ed))
            {
                var notes = BeatDropLayout.Assign(BeatDropLayout.ReadNotes(Collect(ed), SpbAt(ed)), picks, lane, _mode,
                                                  _fall, _height, _mode == DropMode.Particles ? 0 : _fade, (int)EaseOf[_ease], out var touched);
                inLane = notes.Count(x => x.Lane == lane && x.Mode != DropMode.Rows);
                LaneParticles b = null;
                if (_mode == DropMode.Particles)
                {
                    // A lane that already has notes keeps its speed, height and image: the emitter is
                    // shared, so the window's values would re-time every note already in the lane.
                    kept = EmitterValues(Emitter(ed, lane), out double t0, out double h0);
                    b = kept ? new LaneParticles { Lane = lane, T = t0, H = h0, Image = _image.Length > 0 ? _image : null }
                             : new LaneParticles { Lane = lane, T = _fall * 60.0 / ed.levelData.bpm, H = _height, Image = NoteImage(out wrote) };
                }
                droppers = Rewrite(ed, notes, touched, lane, b)[lane];
                try { ed.ApplyEventsToFloors(); } catch { }
            }
            string msg = string.Format(Loc.T("Lane {0}: {1} notes, {2} droppers"), lane, inLane, droppers);
            if (kept) msg += " · " + Loc.T("kept the lane's particle speed and height");
            return wrote ? msg + " · " + string.Format(Loc.T("wrote {0}"), NoteImageName) : msg;
        }

        internal static string RemovePicks(scnEditor ed, List<int> seqs)
        {
            var floors = ADOBase.lm != null ? ADOBase.lm.listFloors : null;
            if (floors == null) return null;
            var picks = Picks(seqs, floors.Count);
            if (picks.Count == 0) return Loc.T("Pick tiles first (Option-click, or Select midspins)");
            using (new SaveStateScope(ed))
            {
                var notes = BeatDropLayout.RemovePicks(BeatDropLayout.ReadNotes(Collect(ed), SpbAt(ed)), picks, out var touched, out bool rowsTouched);
                Rewrite(ed, notes, touched, 0);
                // A row sits on its chord's first floor; picking any tile of the chord removes it.
                Timing(ed, out var hit, out var spb);
                var set = new HashSet<int>(picks);
                var rows = new List<(DropNote, int)>();
                foreach (var x in notes.Where(x => x.Mode == DropMode.Rows))
                {
                    int size = Size(hit, spb, x.Floor);
                    if (Enumerable.Range(x.Floor, size).Any(set.Contains)) rowsTouched = true;
                    else rows.Add((x, size));
                }
                if (rowsTouched) RebuildRows(ed, rows, hit, spb);
                try { ed.ApplyEventsToFloors(); } catch { }
            }
            return string.Format(Loc.T("Removed drops from {0} tiles"), picks.Count);
        }

        /* C: each pick grows to its whole chord; picks and existing rows inside one chord merge, and a
           chord holding a pick takes the window's values. Then every row is rebuilt. */
        internal static string ApplyRows(scnEditor ed, List<int> seqs)
        {
            var floors = ADOBase.lm != null ? ADOBase.lm.listFloors : null;
            if (floors == null) return null;
            var picks = Picks(seqs, floors.Count);
            if (picks.Count == 0) return Loc.T("Pick tiles first (Option-click, or Select midspins)");
            int rowCount, objects;
            using (new SaveStateScope(ed))
            {
                Timing(ed, out var hit, out var spb);
                var old = BeatDropLayout.ReadNotes(Collect(ed), SpbAt(ed)).Where(x => x.Mode == DropMode.Rows).ToList();
                var fresh = new HashSet<int>(picks);
                var rows = new List<(DropNote, int)>();
                foreach (var c in BeatDropLayout.Chords(hit, spb, picks.Concat(old.Select(x => x.Floor))))
                {
                    DropNote n;
                    if (Enumerable.Range(c.first, c.size).Any(fresh.Contains))
                        n = new DropNote { Mode = DropMode.Rows, Fall = _fall, Height = _height, Fade = _fade, Ease = (int)EaseOf[_ease] };
                    else n = old.First(x => x.Floor >= c.first && x.Floor < c.first + c.size);
                    n.Floor = c.first;
                    rows.Add((n, c.size));
                }
                rowCount = rows.Count;
                objects = RebuildRows(ed, rows, hit, spb);
                try { ed.ApplyEventsToFloors(); } catch { }
            }
            return string.Format(Loc.T("{0} rows, {1} pooled row objects"), rowCount, objects);
        }

        /* Rewrites every row: pooled per lit count (DropLanes), S slot objects per pooled row lit
           outside-in, the same 3 moves as a drop, and the judge bar growing in before the first row
           and shrinking after the last. Returns the pooled row count. */
        private static int RebuildRows(scnEditor ed, List<(DropNote note, int size)> rows, List<double> hit, List<double> spb)
        {
            string color = ColorUtility.ToHtmlStringRGB(ed.levelData.trackColor).ToLowerInvariant();
            int S = _slots;
            ed.events.RemoveAll(e => e != null && e.eventType == LevelEventType.MoveDecorations && Str(e, "eventTag") == EventTag
                && Str(e, "tag").Split(' ').Any(t => t == BeatDropLayout.RowBar || BeatDropLayout.ParseRow(t, out _, out _)));
            var need = new Dictionary<string, int>();   // pooled row tag → lit count
            foreach (var g in rows.GroupBy(r => Math.Min(r.size, S)))
            {
                var list = g.OrderBy(r => r.note.Floor).ToList();
                int[] pool = MultitrackLayout.DropLanes(list.Select(r => hit[r.note.Floor]).ToList(), list.Select(r => spb[r.note.Floor]).ToList(),
                                                        list.Select(r => r.note.Fall).ToList(), list.Select(r => r.note.Fade).ToList());
                for (int i = 0; i < list.Count; i++)
                {
                    var x = list[i].note;
                    string t = BeatDropLayout.RowTag(g.Key, pool[i] + 1);
                    need[t] = g.Key;
                    Add(ed, x.Floor, t, -180 * x.Fall, 0, Ease.Linear, "opacity", 100f, "positionOffset", new Vector2(0f, (float)x.Height));
                    Add(ed, x.Floor, t, -180 * x.Fall, x.Fall, x.Ease == 0 ? Ease.Linear : (Ease)x.Ease, "positionOffset", Vector2.zero);
                    Add(ed, x.Floor, t, 0, x.Fade, Ease.Linear, "opacity", 0f);
                }
            }

            // Slot objects: reuse what each pooled tag already has, add the missing, drop the rest.
            var have = new Dictionary<string, List<LevelEvent>>();
            LevelEvent bar = null;
            foreach (var d in ed.levelData.decorations)
            {
                if (d == null || d.eventType != LevelEventType.AddObject) continue;
                string tag = Str(d, "tag");
                if (tag == BeatDropLayout.RowBar) bar = d;
                else if (BeatDropLayout.ParseRow(tag, out _, out _))
                {
                    if (!have.TryGetValue(tag, out var l)) have[tag] = l = new List<LevelEvent>();
                    l.Add(d);
                }
            }
            float y = (float)(_judge[1] + BeatDropLayout.LandAbove);
            foreach (var kv in need)
            {
                have.TryGetValue(kv.Key, out var mine);
                mine = mine ?? new List<LevelEvent>();
                bool[] lit = BeatDropLayout.LitSlots(kv.Value, S);
                for (int i = 0; i < S; i++)
                {
                    var pos = new Vector2((float)BeatDropLayout.LaneX(S, _rowSpacing, _judge[0], i + 1), y);
                    Put(ed, i < mine.Count ? mine[i] : null, 1, kv.Key, FloorDecorationType.Normal, TrackStyle.Minimal, 0f,
                        pos, new Vector2(100f, 100f), 4, lit[i] ? color : "000000");
                }
                for (int i = mine.Count - 1; i >= S; i--) Remove(ed, mine[i]);
            }
            foreach (var kv in have)
                if (!need.ContainsKey(kv.Key))
                    for (int i = kv.Value.Count - 1; i >= 0; i--) Remove(ed, kv.Value[i]);

            if (rows.Count == 0)
            {
                if (bar != null) Remove(ed, bar);
                return 0;
            }
            Put(ed, bar, 1, BeatDropLayout.RowBar, FloorDecorationType.Normal, TrackStyle.Minimal, 0f,
                new Vector2((float)_judge[0], y), new Vector2(0f, 100f), 999, color);
            var first = rows.Select(r => r.note).OrderBy(x => hit[x.Floor] - x.Fall * spb[x.Floor]).First();
            var last = rows.Select(r => r.note).OrderBy(x => hit[x.Floor] + x.Fade * spb[x.Floor]).Last();
            Add(ed, first.Floor, BeatDropLayout.RowBar, -180 * (first.Fall + 1), 1, Ease.InOutCirc,
                "opacity", 100f, "scale", new Vector2((float)(S * _rowSpacing * 100), 100f));
            Add(ed, last.Floor, BeatDropLayout.RowBar, 180 * last.Fade, 1, Ease.InOutCirc, "scale", new Vector2(0f, 100f));
            return need.Count;
        }

        // Every floor's hit (seconds) and seconds per beat, indexed by floor.
        private static void Timing(scnEditor ed, out List<double> hit, out List<double> spb)
        {
            var floors = ADOBase.lm.listFloors;
            hit = new List<double>(floors.Count);
            spb = new List<double>(floors.Count);
            for (int i = 0; i < floors.Count; i++) { hit.Add(floors[i].entryTime); spb.Add(60.0 / MultitrackWriter.HostBpm(ed, i)); }
        }

        private static int Size(List<double> hit, List<double> spb, int floor)
            => BeatDropLayout.Chords(hit, spb, new[] { floor })[0].size;

        // Rebuilds the touched lanes from the new note set, then re-places every lane's objects.
        // Returns each touched lane's dropper count.
        // A B apply's lane values: travel seconds, drop height, note image.
        private class LaneParticles { public int Lane; public double T, H; public string Image; }

        /* B notes of a lane share its one emitter, so they share its travel time and height: the B
           apply's lane takes the window's, any other lane keeps what its emitter holds. Every B note
           then carries its fall in its own floor's beats, as it reads back, so the marker timing
           matches the emits. */
        private static Dictionary<int, int> Rewrite(scnEditor ed, List<DropNote> notes, HashSet<int> touched, int applied, LaneParticles b = null)
        {
            var counts = new Dictionary<int, int>();
            var spbAt = SpbAt(ed);
            var events = Collect(ed);
            // Legacy lanes are rebuilt too: PlaceLanes moves their droppers, which their old moves don't expect.
            touched = new HashSet<int>(touched);
            touched.UnionWith(BeatDropLayout.LegacyLanes(events));
            var flashes = BeatDropLayout.FlashLanes(events);   // each lane keeps its own hit flash
            foreach (int l in touched)
            {
                var lane = notes.Where(x => x.Lane == l && x.Mode != DropMode.Rows).ToList();
                var em = Emitter(ed, l);
                double T, H;
                string image = null;
                if (b != null && b.Lane == l) { T = b.T; H = b.H; image = b.Image; }
                else if (!EmitterValues(em, out T, out H)) { T = _fall * 60.0 / ed.levelData.bpm; H = _height; }
                for (int i = 0; i < lane.Count; i++)
                    if (lane[i].Mode == DropMode.Particles) { var x = lane[i]; x.Fall = T / spbAt(x.Floor); lane[i] = x; }
                RemoveLaneEvents(ed, l);
                counts[l] = RebuildLane(ed, l, lane, l == applied ? _flash : flashes.Contains(l));
                RebuildEmits(ed, l, em, lane.Where(x => x.Mode == DropMode.Particles).ToList(), T, H, image);
            }
            PlaceLanes(ed, notes);
            return counts;
        }

        private static LevelEvent Emitter(scnEditor ed, int lane)
        {
            string tag = BeatDropLayout.EmitterTag(lane);
            foreach (var d in ed.levelData.decorations)
                if (d != null && d.eventType == LevelEventType.AddParticle && MultitrackLayout.HasToken(Str(d, "tag"), tag)) return d;
            return null;
        }

        // Travel seconds and drop height back from an emitter: lifetime runs in simulation seconds,
        // and particles cover 10/3 tiles per simulation second.
        private static bool EmitterValues(LevelEvent em, out double T, out double H)
        {
            T = H = 0;
            if (em == null) return false;
            double life = 0, sim = 0;
            try { life = BeatDropLayout.PairFirst(em["particleLifetime"]); sim = Num(em, "simulationSpeed"); } catch { }
            if (life <= 0 || sim <= 0) return false;
            T = life * 100 / sim;
            H = BeatDropLayout.TilesPerSecAt100 * life;
            return true;
        }

        /* One emitter per lane (an AddParticle, camera-relative, emitting only on EmitParticle), and
           one emit per B note on its own floor, fired T seconds before the hit. image null keeps the
           emitter's image. The emitter goes when the lane has no B notes. */
        private static void RebuildEmits(scnEditor ed, int lane, LevelEvent em, List<DropNote> b, double T, double H, string image)
        {
            string tag = BeatDropLayout.EmitterTag(lane);
            if (b.Count == 0)
            {
                if (em != null) Remove(ed, em);
                return;
            }
            var floors = ADOBase.lm.listFloors;
            var spbAt = SpbAt(ed);
            T = Math.Max(T, 1e-3);
            double sim = BeatDropLayout.ParticleSpeed(H, T);
            bool add = em == null;
            if (add)
            {
                em = new LevelEvent(b[0].Floor, LevelEventType.AddParticle);
                em["tag"] = tag;
                image = image ?? NoteImage(out _);
            }
            if (image != null) Set(em, "decorationImage", image);
            Set(em, "position", LanePos(lane, BeatDropLayout.LandAbove + H));
            Set(em, "relativeTo", DecPlacementType.Camera);
            Set(em, "rotation", -90.0);
            Set(em, "shapeType", "Circle");
            Set(em, "shapeRadius", 0.0);
            Set(em, "arc", 0.0);
            Set(em, "autoPlay", false);
            Set(em, "loop", false);
            Set(em, "emissionRate", 0.0);
            Set(em, "simulationSpeed", sim);
            Set(em, "particleLifetime", BeatDropLayout.ParticleLifetime(T, sim));
            Set(em, "maxParticles", BeatDropLayout.MaxInFlight(b.Select(x => floors[x.Floor].entryTime).ToList(), T) + 4);
            Set(em, "playDuration", 9999.0);
            if (add) ed.AddDecoration(em, -1);
            else ed.UpdateDecorationObject(em);
            foreach (var x in b)
            {
                var e = new LevelEvent(x.Floor, LevelEventType.EmitParticle);
                Set(e, "tag", tag);
                Set(e, "count", 1);
                e["angleOffset"] = (float)BeatDropLayout.EmitOffset(T, spbAt(x.Floor));
                e["eventTag"] = EventTag;
                ed.events.Add(e);
            }
        }

        // Writes v in the type the key's default already has (see BeatDropLayout.Like).
        private static void Set(LevelEvent d, string key, object v)
        {
            object cur = null;
            try { cur = d[key]; } catch { }
            try
            {
                if (cur is Vector2 && !(v is Vector2)) { float f = Convert.ToSingle(v); d[key] = new Vector2(f, f); }
                else d[key] = BeatDropLayout.Like(cur, v);
            }
            catch (Exception ex) { SapphireLog.Log("BeatDrops: " + key + " = " + v + ": " + ex.Message); }
        }

        /* The B note image: the window's file name, or a built-in white rounded bar written once
           beside the level (never over an existing file). An unsaved level gets the name only. */
        private static string NoteImage(out bool wrote)
        {
            wrote = false;
            if (_image.Length > 0) return _image;
            string dir = null;
            try { dir = Path.GetDirectoryName(ADOBase.levelPath); } catch { }
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return NoteImageName;
            string path = Path.Combine(dir, NoteImageName);
            if (File.Exists(path)) return NoteImageName;
            const int w = 128, h = 32;
            const float r = 15f;
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, r + 1, w - r - 1), dx = x + 0.5f - cx, dy = y + 0.5f - h / 2f;
                    float a = Mathf.Clamp01(r + 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
                    px[y * w + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            try
            {
                tex.SetPixels32(px);
                File.WriteAllBytes(path, tex.EncodeToPNG());
                wrote = true;
            }
            catch (Exception ex) { SapphireLog.Log("BeatDrops: note image: " + ex.Message); }
            finally { UnityEngine.Object.Destroy(tex); }
            return NoteImageName;
        }

        /* Every sapDrops event as plain data, its Key read from its fields. A zero-length move that
           sets a non-zero offset is a reset (legacy drops parked their droppers up that way), not a
           fall: the 3-move format always falls to (0, 0). */
        internal static List<DropEvent> Collect(scnEditor ed)
        {
            var res = new List<DropEvent>();
            foreach (var e in ed.events)
            {
                if (e == null || Str(e, "eventTag") != EventTag) continue;
                var d = new DropEvent { Floor = e.floor, Tag = Str(e, "tag"), Offset = Num(e, "angleOffset"), Duration = Num(e, "duration"), Opacity = double.NaN };
                try { if (e["ease"] is Ease ease) d.Ease = (int)ease; } catch { }
                if (e.eventType == LevelEventType.EmitParticle) d.Key = "emit";
                else if (e.eventType != LevelEventType.MoveDecorations) continue;
                else if (BeatDropLayout.IsMarker(d.Tag)) { d.Key = "marker"; if (On(e, "opacity")) d.Opacity = Num(e, "opacity"); }
                else
                {
                    bool op = On(e, "opacity"), pos = On(e, "positionOffset");
                    if (pos) d.Y = OffsetY(e);
                    if (op && Math.Abs(Num(e, "opacity")) < 1e-3) d.Key = "fade";
                    else if (op && Math.Abs(Num(e, "opacity") - 100) < 1e-3) d.Key = "show";
                    else if (pos) d.Key = d.Offset > 0 || (d.Duration <= 0 && Math.Abs(d.Y) > 1e-9) ? "park" : "fall";
                    else continue;
                }
                res.Add(d);
            }
            return res;
        }

        // Every drop, marker move and emit of the lane (legacy shared moves name several of its droppers).
        internal static void RemoveLaneEvents(scnEditor ed, int lane)
        {
            string marker = BeatDropLayout.MarkerTag(lane);
            string emitter = BeatDropLayout.EmitterTag(lane);
            ed.events.RemoveAll(e => e != null && Str(e, "eventTag") == EventTag
                && (e.eventType == LevelEventType.EmitParticle ? Str(e, "tag") == emitter
                    : e.eventType == LevelEventType.MoveDecorations
                      && Str(e, "tag").Split(' ').Any(t => t == marker || (BeatDropLayout.ParseDropper(t, out int l, out _) && l == lane))));
        }

        /* Writes the lane's A notes (3 moves each on its droppers) and its marker moves, which cover
           A and B notes alike. Returns the dropper count; droppers past it are deleted. */
        internal static int RebuildLane(scnEditor ed, int lane, List<DropNote> laneNotes, bool flash)
        {
            var floors = ADOBase.lm.listFloors;
            var spbAt = SpbAt(ed);
            laneNotes = laneNotes.Where(x => x.Floor >= 1 && x.Floor < floors.Count).OrderBy(x => x.Floor).ToList();
            var a = laneNotes.Where(x => x.Mode == DropMode.Drops).ToList();
            int[] pool = MultitrackLayout.DropLanes(a.Select(x => floors[x.Floor].entryTime).ToList(), a.Select(x => spbAt(x.Floor)).ToList(),
                                                    a.Select(x => x.Fall).ToList(), a.Select(x => x.Fade).ToList());
            int count = pool.Length == 0 ? 0 : pool.Max() + 1;
            int home = laneNotes.Count > 0 ? laneNotes[0].Floor : 1;
            string color = ColorUtility.ToHtmlStringRGB(ed.levelData.trackColor).ToLowerInvariant();
            var land = LanePos(lane, BeatDropLayout.LandAbove);

            for (int k = 1; k <= count; k++)
                Obj(ed, home, BeatDropLayout.DropperTag(lane, k), TrackStyle.Standard, land, 5 - k, color);
            foreach (var d in ed.levelData.decorations.ToList())
                if (d != null && d.eventType == LevelEventType.AddObject && BeatDropLayout.ParseDropper(Str(d, "tag"), out int l, out int dk) && l == lane && dk > count)
                    Remove(ed, d);

            for (int i = 0; i < a.Count; i++)
            {
                var x = a[i];
                string t = BeatDropLayout.DropperTag(lane, pool[i] + 1);
                Add(ed, x.Floor, t, -180 * x.Fall, 0, Ease.Linear, "opacity", 100f, "positionOffset", new Vector2(0f, (float)x.Height));
                Add(ed, x.Floor, t, -180 * x.Fall, x.Fall, x.Ease == 0 ? Ease.Linear : (Ease)x.Ease, "positionOffset", Vector2.zero);
                Add(ed, x.Floor, t, 0, x.Fade, Ease.Linear, "opacity", 0f);
            }
            if (laneNotes.Count == 0) return count;

            // Marker: in one beat before the earliest fall starts, out one beat after the last fade.
            string m = BeatDropLayout.MarkerTag(lane);
            Obj(ed, home, m, TrackStyle.Neon, LanePos(lane, 0), 999, color);   // a lane past the window's count keeps its marker
            float rest = flash ? (float)BeatDropLayout.FlashRest : 100f;
            var first = laneNotes.OrderBy(x => floors[x.Floor].entryTime - x.Fall * spbAt(x.Floor)).First();
            var last = laneNotes.OrderBy(x => floors[x.Floor].entryTime + x.Fade * spbAt(x.Floor)).Last();
            Add(ed, first.Floor, m, -180 * (first.Fall + 1), 1, Ease.Linear, "opacity", rest);
            if (flash)
                foreach (var x in laneNotes)
                {
                    Add(ed, x.Floor, m, 0, 0, Ease.Linear, "opacity", 100f);
                    Add(ed, x.Floor, m, 0, x.Fade > 0 ? x.Fade : 1, Ease.Linear, "opacity", rest);
                }
            Add(ed, last.Floor, m, 180 * last.Fade, 1, Ease.Linear, "opacity", 0f);
            return count;
        }

        // Every lane 1…N: its marker on the judge line (made when missing), its droppers above it,
        // its emitter at its drop height.
        private static void PlaceLanes(scnEditor ed, List<DropNote> notes)
        {
            string color = ColorUtility.ToHtmlStringRGB(ed.levelData.trackColor).ToLowerInvariant();
            for (int l = 1; l <= _lanes; l++) Obj(ed, 1, BeatDropLayout.MarkerTag(l), TrackStyle.Neon, LanePos(l, 0), 999, color);
            // Markers past a lowered lane count, with no notes left: gone, or reopening reads them as lanes.
            var used = new HashSet<int>(notes.Where(x => x.Mode != DropMode.Rows).Select(x => x.Lane));
            foreach (var d in ed.levelData.decorations.ToList())
                if (d != null && d.eventType == LevelEventType.AddObject && BeatDropLayout.IsMarker(Str(d, "tag"))
                    && BeatDropLayout.LaneOf(Str(d, "tag")) is int ml && ml > _lanes && !used.Contains(ml))
                    Remove(ed, d);
            foreach (var d in ed.levelData.decorations.ToList())
                if (d != null && d.eventType == LevelEventType.AddObject && BeatDropLayout.ParseDropper(Str(d, "tag"), out int l, out _) && l <= _lanes)
                {
                    d["position"] = LanePos(l, BeatDropLayout.LandAbove);
                    ed.UpdateDecorationObject(d);
                }
            for (int l = 1; l <= _lanes; l++)
            {
                var em = Emitter(ed, l);
                if (!EmitterValues(em, out _, out double h)) continue;
                Set(em, "position", LanePos(l, BeatDropLayout.LandAbove + h));
                ed.UpdateDecorationObject(em);
            }
        }

        // Every deletion goes through here so Run can refresh the editor's decoration list once.
        private static void Remove(scnEditor ed, LevelEvent d)
        {
            _removed = true;
            _selGone |= MultitrackWriter.RemoveDecoration(ed, d);
        }

        private static Vector2 LanePos(int lane, double above)
            => new Vector2((float)BeatDropLayout.LaneX(_lanes, _spacing, _judge[0], lane), (float)(_judge[1] + above));

        private static void Add(scnEditor ed, int floor, string tag, double offset, double beats, Ease ease, params object[] kv)
        {
            var e = MultitrackInsertWriter.Move(floor, tag, offset, beats, ease, kv);
            e["eventTag"] = EventTag;
            ed.events.Add(e);
        }

        // The tagged midspin object, made when missing; its look follows this run's values either way.
        private static void Obj(scnEditor ed, int floor, string tag, TrackStyle style, Vector2 pos, int depth, string color)
        {
            LevelEvent d = null;
            foreach (var x in ed.levelData.decorations)
                if (x != null && x.eventType == LevelEventType.AddObject && MultitrackLayout.HasToken(Str(x, "tag"), tag)) { d = x; break; }
            Put(ed, d, floor, tag, FloorDecorationType.Midspin, style, -90f, pos, new Vector2(100f, 100f), depth, color);
        }

        // Writes one Floor object (d, or a new one when null): camera-relative, hidden until moved.
        private static void Put(scnEditor ed, LevelEvent d, int floor, string tag, FloorDecorationType type, TrackStyle style,
                                float rotation, Vector2 pos, Vector2 scale, int depth, string color)
        {
            bool add = d == null;
            if (add)
            {
                d = new LevelEvent(floor, LevelEventType.AddObject);
                d["tag"] = tag;
                d["objectType"] = ObjectDecorationType.Floor;
            }
            d["trackType"] = type;
            d["trackAngle"] = 180f;
            d["rotation"] = rotation;
            d["lockRotation"] = true;
            d["lockScale"] = true;
            d["relativeTo"] = DecPlacementType.Camera;
            d["parallax"] = Vector2.zero;
            d["trackOpacity"] = 0f;
            d["trackColorType"] = TrackColorType.Single;
            d["trackColor"] = color;
            d["trackStyle"] = style;
            d["position"] = pos;
            d["scale"] = scale;
            d["depth"] = depth;
            if (add) ed.AddDecoration(d, -1);
            else ed.UpdateDecorationObject(d);
        }

        // A beat drops object: any lane's marker, dropper or emitter, a row or the rows' bar.
        internal static bool Owns(string tag) => BeatDropLayout.Owns(tag);

        private static bool On(LevelEvent e, string key)
            => e.disabled == null || !e.disabled.TryGetValue(key, out bool off) || !off;

        private static double OffsetY(LevelEvent e)
        {
            try { if (e["positionOffset"] is Vector2 v && !float.IsNaN(v.y)) return v.y; } catch { }
            return 0;
        }

        private static double Num(LevelEvent e, string key)
        {
            try { return Convert.ToDouble(e[key]); } catch { return 0; }
        }

        private static void Notify(scnEditor ed, string msg)
        {
            try { ed.ShowNotification(msg, null, 0f); } catch { }
        }

        private static string Str(LevelEvent e, string key)
        {
            try { return e[key] as string ?? ""; } catch { return ""; }
        }
    }
}
