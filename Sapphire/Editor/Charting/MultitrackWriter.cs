using System;
using System.Collections.Generic;
using ADOFAI;
using DG.Tweening;
using UnityEngine;

namespace Sapphire
{
    /* Turns a MultitrackModel into the level: AddObject floors + two planets, MoveDecorations on
       the host, and the EditorComment that stores the model.

       Never reloads the level's decorations. Every vanilla removal (scnEditor.RemoveEvent) calls
       UpdateDecorationObjects(), which rebuilds ALL of them — thousands on a VFX level — so this
       diffs only its own: a changed tile re-runs Setup on its one object, an added one goes through
       AddDecoration (inserts into levelData.decorations AND allDecorations at the same index), and
       a removed one is unhooked from the manager's lists by RemoveDecoration below. Decoration
       identity is the tile index: tile k always carries token smt{Id}f{k}, so tags never change on a
       live object and taggedDecorations never goes stale. */
    internal static class MultitrackWriter
    {
        internal sealed class Entry
        {
            public int Host;
            public MultitrackModel Model;
            public LevelEvent Comment;
        }

        internal static List<Entry> FindAll(scnEditor ed)
        {
            var list = new List<Entry>();
            foreach (var e in ed.events)
            {
                if (e == null || e.eventType != LevelEventType.EditorComment) continue;
                MultitrackModel m = null;
                try { m = MultitrackModel.Parse(e["comment"] as string); } catch { }
                if (m != null) list.Add(new Entry { Host = e.floor, Model = m, Comment = e });
            }
            return list;
        }

        internal static Entry Find(scnEditor ed, int id)
        {
            foreach (var x in FindAll(ed)) if (x.Model.Id == id) return x;
            return null;
        }

        internal static int NextId(scnEditor ed)
        {
            int max = 0;
            foreach (var x in FindAll(ed)) max = Math.Max(max, x.Model.Id);
            return max + 1;
        }

        internal static double HostBpm(scnEditor ed, int host)
        {
            float speed = 1f;
            try { speed = ADOBase.lm.listFloors[host].speed; } catch { }
            return ed.levelData.bpm * speed;
        }

        // Fake floor index carried by a decoration, or -1. id = the multitrack it belongs to.
        internal static int TileOf(LevelEvent deco, out int id)
        {
            id = -1;
            string tags = null;
            try { tags = deco["tag"] as string; } catch { }
            if (string.IsNullOrEmpty(tags)) return -1;
            foreach (var tok in tags.Split(' '))
            {
                if (!tok.StartsWith("smt")) continue;
                int f = tok.IndexOf('f');
                if (f < 4) continue;
                int a, k;
                if (int.TryParse(tok.Substring(3, f - 3), out a) && int.TryParse(tok.Substring(f + 1), out k)) { id = a; return k; }
            }
            return -1;
        }

        // The multitrack a decoration belongs to (its bare "smt<id>" token), or -1.
        internal static int IdOf(LevelEvent deco)
        {
            string tags = null;
            try { tags = deco["tag"] as string; } catch { }
            if (string.IsNullOrEmpty(tags)) return -1;
            foreach (var tok in tags.Split(' '))
            {
                int a;
                if (tok.StartsWith("smt") && int.TryParse(tok.Substring(3), out a)) return a;
            }
            return -1;
        }

        internal static LevelEvent FloorDeco(scnEditor ed, MultitrackModel m, int k)
        {
            string tok = m.Tag + "f" + k;
            foreach (var d in ed.levelData.decorations)
                if (d != null && MultitrackLayout.HasToken(Str(d, "tag"), tok)) return d;
            return null;
        }

        internal static scrDecoration ObjectOf(LevelEvent e)
        {
            try { return scrDecorationManager.instance.allDecorations.Find(d => d != null && d.sourceLevelEvent == e); }
            catch { return null; }
        }

        internal static BakeReport Write(scnEditor ed, int host, MultitrackModel m)
        {
            var tiles = MultitrackLayout.Tiles(m);
            double hostBpm = HostBpm(ed, host);
            m.HostBpm = hostBpm;
            Units(ed, m, out PosUnit, out OffUnit);
            BakeReport report;
            using (new SaveStateScope(ed))
            {
                ReadBackOrigin(ed, m);
                SyncFloors(ed, host, m, tiles);
                SyncPlanets(ed, host, m);
                ReplaceEvents(ed, host, m, tiles, hostBpm);
                report = MultitrackBake.ConvertEvents(ed, host, m, tiles);
                Rehome(ed, host, m);
                WriteComment(ed, host, m);
                Restack(ed);
            }
            return report;
        }

        internal static void Delete(scnEditor ed, int host, MultitrackModel m)
        {
            using (new SaveStateScope(ed))
            {
                var mine = new List<LevelEvent>();
                foreach (var d in ed.levelData.decorations)
                    if (d != null && Own(d, m)) mine.Add(d);
                bool sel = false;
                for (int i = mine.Count - 1; i >= 0; i--) sel |= RemoveDecoration(ed, mine[i]);
                if (mine.Count > 0) AfterRemovals(ed, sel);
                ed.events.RemoveAll(e => e != null && IsOurs(e, m));
                if (m.FromMain) { MultitrackMove.Restore(ed, m.Id); try { ed.ApplyEventsToFloors(); } catch { } }
            }
        }

        // ── decorations ────────────────────────────────────────────────

        // Dragging fake tile 0 in the editor moves the whole track. Only a drag: tile 0 still where
        // the last write put it means the model's own origin (the Position rows) wins.
        private static void ReadBackOrigin(scnEditor ed, MultitrackModel m)
        {
            var d0 = FloorDeco(ed, m, 0);
            if (d0 == null) return;
            var was = Find(ed, m.Id)?.Model ?? m;
            try
            {
                // Written in another placement (a build before CameraAspect): nothing to read back.
                if (!Equals(d0["relativeTo"], Place(was))) return;
                float u, _;
                Units(ed, was, out u, out _);
                var p = (Vector2)d0["position"] / u;
                if (Math.Abs(p.x - was.OriginX) < 1e-4 && Math.Abs(p.y - was.OriginY) < 1e-4) return;
                m.OriginX = p.x; m.OriginY = p.y;
            }
            catch { }
        }

        // Tile units to placement units for the write in progress (MultitrackLayout.CameraUnits).
        internal static float PosUnit = 1f, OffUnit = 1f;

        private static void Units(scnEditor ed, MultitrackModel m, out float pos, out float off)
        {
            pos = off = 1f;
            if (!m.Camera) return;
            double p, o;
            MultitrackLayout.CameraUnits(ed.levelData.camZoom, GameCompat.TileSize, out p, out o);
            pos = (float)p; off = (float)o;
        }

        internal static DecPlacementType Place(MultitrackModel m) => m.Camera ? DecPlacementType.CameraAspect : DecPlacementType.Tile;

        private static void SyncFloors(scnEditor ed, int host, MultitrackModel m, FakeTile[] tiles)
        {
            var have = new Dictionary<int, LevelEvent>();
            foreach (var d in ed.levelData.decorations)
            {
                if (d == null) continue;
                int id; int k = TileOf(d, out id);
                if (k >= 0 && id == m.Id) have[k] = d;
            }
            for (int k = 0; k < tiles.Length; k++)
            {
                LevelEvent d;
                if (have.TryGetValue(k, out d))
                {
                    if (ApplyFloor(d, m, tiles, k)) ed.UpdateDecorationObject(d);
                    continue;
                }
                d = new LevelEvent(host, LevelEventType.AddObject);
                d["tag"] = m.Tag + " " + m.Tag + "f" + k;
                d["objectType"] = ObjectDecorationType.Floor;
                ApplyFloor(d, m, tiles, k);
                ed.AddDecoration(d, InsertIndex(ed, m));
            }
            var gone = new List<int>();
            foreach (var kv in have) if (kv.Key >= tiles.Length) gone.Add(kv.Key);
            gone.Sort();
            bool sel = false;
            for (int i = gone.Count - 1; i >= 0; i--) sel |= RemoveDecoration(ed, have[gone[i]]);
            if (gone.Count > 0) AfterRemovals(ed, sel);
        }

        // Returns true when any field changed, so an unchanged tile costs no Setup call.
        private static bool ApplyFloor(LevelEvent d, MultitrackModel m, FakeTile[] tiles, int k)
        {
            int count = tiles.Length;
            var t = tiles[k];
            bool ch = false, last = k == count - 1;
            // Depth: Restack, after every track is written.
            Set(d, "relativeTo", Place(m), ref ch);
            Set(d, "lockScale", m.Camera, ref ch);
            Set(d, "trackType", t.Midspin ? FloorDecorationType.Midspin : FloorDecorationType.Normal, ref ch);
            Set(d, "trackAngle", (float)t.TrackAngle, ref ch);
            Set(d, "rotation", (float)t.Rotation, ref ch);
            Set(d, "position", new Vector2((float)(m.OriginX + t.X), (float)(m.OriginY + t.Y)) * PosUnit, ref ch);
            Set(d, "scale", new Vector2((float)(100 * m.Size), (float)(100 * m.Size)), ref ch);
            Set(d, "trackColorType", TrackColorType.Single, ref ch);
            Set(d, "trackColor", m.TrackColor, ref ch);
            TrackStyle style;
            if (!Enum.TryParse(m.Style, out style)) style = TrackStyle.Standard;
            Set(d, "trackStyle", style, ref ch);
            // A track sits at its own opacity (hidden, a level-start event takes it to 0 in play). A camera
            // track floats over the editor's view, so the file keeps it at 0 (a level-start event or the
            // reveal shows it in play; Sapphire's editor shows it while its span is selected).
            Set(d, "opacity", m.Camera ? 0f : (float)m.Opacity, ref ch);
            // The end tile is the game's own Portal icon, like a real level's last tile.
            // A speed change shows the game's rabbit/snail over a twirl, as on a real floor.
            // A hold arrow or release is the game's own choice for that floor, so it wins over both.
            int speed = MultitrackLayout.SpeedIcon(k > 0 ? tiles[k - 1].Speed : 1, t.Speed);
            var icon = last && m.EndTile ? CustomFloorIcon.Portal : t.Hold != 0 ? (CustomFloorIcon)t.Hold
                     : speed > 0 ? (CustomFloorIcon)speed : t.Twirl ? CustomFloorIcon.Swirl : CustomFloorIcon.None;
            Set(d, "trackIcon", icon, ref ch);
            if (icon == (CustomFloorIcon)t.Hold && t.Hold != 0)
            {
                // World angle as captured; HoldStandInIconPatch puts it back after the game re-angles it.
                Set(d, "trackIconAngle", (float)MultitrackLayout.Norm(-(t.Rotation + t.IconAngle)), ref ch);
                Set(d, "trackIconFlipped", false, ref ch);
            }
            else if (speed > 0 && icon == (CustomFloorIcon)speed)
            {
                // Upright on screen like a real floor's; the BPM drives the animated icon's pace.
                Set(d, "trackIconAngle", (float)MultitrackLayout.Norm(-t.Rotation), ref ch);
                Set(d, "trackIconFlipped", false, ref ch);
                Set(d, "trackSetSpeedIconBpm", (float)(m.Bpm * (t.Speed > 0 ? t.Speed : 1)), ref ch);
            }
            if (icon == CustomFloorIcon.Swirl)
            {
                // Swirl points at the middle of the sweep, like a real twirl tile.
                double mid = t.Tail + (t.Ccw ? 1 : -1) * t.Sweep / 2;
                Set(d, "trackIconFlipped", t.Ccw, ref ch);
                Set(d, "trackRedSwirl", t.Sweep < 180, ref ch);
                Set(d, "trackIconAngle", (float)MultitrackLayout.Norm(mid - 90 - t.Rotation), ref ch);
            }
            return ch;
        }

        private static void SyncPlanets(scnEditor ed, int host, MultitrackModel m)
        {
            for (int p = 0; p < 2; p++)
            {
                string tok = m.Tag + "p" + p;
                LevelEvent d = null;
                foreach (var x in ed.levelData.decorations)
                    if (x != null && MultitrackLayout.HasToken(Str(x, "tag"), tok)) { d = x; break; }
                bool add = d == null;
                if (add)
                {
                    d = new LevelEvent(host, LevelEventType.AddObject);
                    d["tag"] = m.Tag + " " + tok;
                    d["objectType"] = ObjectDecorationType.Planet;
                    d["planetColorType"] = PlanetDecorationColorType.Custom;
                }
                bool ch = false;   // depth over its tiles: Restack
                // Base rotation 0: the MoveDecorations rotationOffsets are absolute headings.
                Set(d, "rotation", 0f, ref ch);
                Set(d, "relativeTo", Place(m), ref ch);
                Set(d, "lockScale", m.Camera, ref ch);
                /* The orbit pivot: on a camera placement it is in screen units instead of tiles (not
                   x tileSize, scrDecoration.Setup) AND shifts the decoration's screen spot by itself
                   (UpdateScreenClamp adds it unrotated), so the position takes that back. */
                float pivot = p == 1 ? (m.Camera ? GameCompat.TileSize : 1f) : 0f;
                var at = new Vector2((float)m.OriginX, (float)m.OriginY) * PosUnit;
                if (m.Camera) at.x -= pivot;
                Set(d, "position", at, ref ch);
                Set(d, "pivotOffset", new Vector2(pivot, 0f), ref ch);
                Set(d, "scale", new Vector2((float)(100 * m.Size), (float)(100 * m.Size)), ref ch);
                Set(d, "planetColor", m.PlanetColor + "ff", ref ch);
                Set(d, "planetTailColor", m.PlanetColor + "00", ref ch);
                // A Planet ignores opacity: a camera track's are saved hidden instead (see ApplyFloor).
                if (d.visible == m.Camera) { d.visible = !m.Camera; ch = true; }
                if (add) ed.AddDecoration(d, InsertIndex(ed, m));
                else if (ch) ed.UpdateDecorationObject(d);
            }
        }

        // Just after the multitrack's last decoration, so the track stays grouped in the list.
        // AddDecoration inserts at index + 1; -1 appends.
        internal static int InsertIndex(scnEditor ed, MultitrackModel m)
        {
            var list = ed.levelData.decorations;
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i] != null && MultitrackLayout.HasToken(Str(list[i], "tag"), m.Tag)) return i;
            return -1;
        }

        /* One decoration out, with no reload. levelData.decorations and the manager's allDecorations
           are index-aligned (GetDecoration(int) is how the editor's list selects), so both lose the
           same index. Fake floors and planets are object decorations, so the private texture cache
           (visual decorations only) never held them. Returns true when it was selected; the caller
           then runs AfterRemovals once for the batch. */
        internal static bool RemoveDecoration(scnEditor ed, LevelEvent e)
        {
            var list = ed.levelData.decorations;
            int idx = list.IndexOf(e);
            if (idx < 0) return false;
            list.RemoveAt(idx);
            bool wasSelected = false;
            try { wasSelected = ed.selectedDecorations.Remove(e); } catch { }
            var mgr = scrDecorationManager.instance;
            var obj = ObjectOf(e);
            if (mgr == null || obj == null) return wasSelected;
            int oi = mgr.allDecorations.IndexOf(obj);
            if (oi != idx) SapphireLog.Log("Multitrack: decoration index drift " + oi + " vs " + idx);
            mgr.allDecorations.Remove(obj);
            foreach (var l in mgr.taggedDecorations.Values) l.Remove(obj);
            foreach (var l in mgr.hitboxEventTagDecorations.Values) l.Remove(obj);
            UnityEngine.Object.DestroyImmediate(obj.gameObject);
            return wasSelected;
        }

        /* What vanilla RemoveEvent does besides the reload: DecorationsArray flags the editor's
           decoration list only on Add/Insert, so a removal leaves a stale row whose click selects a
           shifted index; and a removed selected decoration leaves the gizmo and inspector on an
           orphan LevelEvent. */
        internal static void AfterRemovals(scnEditor ed, bool selectionChanged)
        {
            // each names a member that older builds lack, so each is a method of its own: the miss stays inside its try
            try { ListChanged(ed); } catch { }
            if (!selectionChanged) return;
            try { GizmoChanged(ed); } catch { }
            try { ed.levelEventsPanel.HideAllInspectorTabs(); } catch { }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ListChanged(scnEditor ed) => ed.propertyControlDecorationsList.OnDecorationUpdate();
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void GizmoChanged(scnEditor ed) => ed.decTransformGizmo.UpdateGizmosVisibility();

        // ── events ─────────────────────────────────────────────────────

        private static bool IsOurs(LevelEvent e, MultitrackModel m)
        {
            if (e.eventType == LevelEventType.EditorComment)
            {
                var p = MultitrackModel.Parse(Str(e, "comment"));
                return p != null && p.Id == m.Id;
            }
            return Str(e, "eventTag") == m.Tag;
        }

        /* Events own no scene objects, so the whole set is replaced. No ApplyEventsToFloors per
           edit: editor Play runs RemakePath, which applies every event (verified in IL). */
        private static void ReplaceEvents(scnEditor ed, int host, MultitrackModel m, FakeTile[] t, double hostBpm)
        {
            // Every generated event carries eventTag smt{Id}: planet moves, fades, and hit copies.
            ed.events.RemoveAll(e => e != null && e.eventType != LevelEventType.EditorComment && Str(e, "eventTag") == m.Tag);
            string both = m.Tag + "p0 " + m.Tag + "p1", orbit = m.Tag + "p1";
            // Like the main track: the game's own tile animation replaces the per-tile reveal and passed-tile fade.
            var anims = m.Mimic ? MultitrackBake.TileAnims(ed, host, m, t) : null;
            if (m.Camera && !m.HideOutside)
            {
                // Saved at opacity 0 and planets hidden (ApplyFloor, SyncPlanets): on from level start in play.
                string shown = anims != null ? TilesTag(m, t.Length, anims, false) : m.Tag;
                if (shown.Length > 0) Add(ed, Move(0, m, shown, 0, 0, Ease.Linear, "opacity", (float)m.Opacity));
                Add(ed, Move(0, m, both, 0, 0, Ease.Linear, "visible", true));
            }
            double spinUntil = LevelEndOffset(host, hostBpm);   // the end tile's planets turn until the track hides
            if (m.HideOutside)
            {
                Ease inE = EaseOf(m.InEase);
                float op = m.Opacity;
                bool motion = anims == null && (m.InScale != 100 || m.InX != 0 || m.InY != 0 || m.InSpin != 0);
                string tiles = TilesTag(m, t.Length);
                double start = MultitrackLayout.RevealOffset(m.StartBeat, m.Lead);
                // OFNR's own trick: opacity 0 (and the appear pose) at level start, so the editor still shows the track.
                Add(ed, Move(0, m, m.Tag, 0, 0, Ease.Linear, "opacity", 0f));
                // A Planet decoration ignores opacity (scrObjectDecoration.ApplyColor only fades floors):
                // the planets are switched off instead, on with the reveal, off when the fade-out starts.
                Add(ed, Move(0, m, both, 0, 0, Ease.Linear, "visible", false));
                Add(ed, Move(host, m, both, start, 0, Ease.Linear, "visible", true));
                if (motion) Add(ed, Move(0, m, tiles, 0, 0, Ease.Linear, Pose(m, m.InScale, m.InX, m.InY, m.InSpin)));
                if (anims != null)
                {
                    // A tile that fades in on its own stays out of the track's reveal.
                    Add(ed, Move(host, m, TilesTag(m, t.Length, anims, true), start, m.RevealBeats, inE, "opacity", op));
                }
                else if (!m.TileReveal)
                {
                    Add(ed, Move(host, m, m.Tag, start, m.RevealBeats, inE, "opacity", op));
                    if (motion) Add(ed, Move(host, m, tiles, start, m.RevealBeats, inE, Pose(m, 100, 0, 0, 0)));
                }
                else
                {
                    // Each tile Lead host beats before its planet arrives; the planets with the first.
                    Add(ed, Move(host, m, both, start, m.RevealBeats, inE, "opacity", op));
                    for (int i = 0; i < t.Length; i++)
                    {
                        double at = Math.Max(0, MultitrackLayout.HostOffset(t[i].Beat, m.StartBeat, hostBpm, m.Bpm) - 180.0 * m.Lead);
                        var kv = new List<object> { "opacity", op };
                        if (motion) kv.AddRange(Pose(m, 100, 0, 0, 0));
                        Add(ed, Move(host, m, m.Tag + "f" + i, at, m.RevealBeats, inE, kv.ToArray()));
                    }
                }
                double end = MultitrackLayout.HostOffset(t[t.Length - 1].Beat, m.StartBeat, hostBpm, m.Bpm) + 180.0 * m.OutDelay;
                Add(ed, Move(host, m, m.Tag, end, m.OutBeats, EaseOf(m.OutEase), "opacity", 0f));
                Add(ed, Move(host, m, both, end, 0, Ease.Linear, "visible", false));
                // The end tile is never passed: it takes the passed-tile pose as the track fades out.
                if (anims == null && m.FadePassed && (m.PassScale != 100 || m.PassX != 0 || m.PassY != 0 || m.PassSpin != 0))
                    Add(ed, Move(host, m, m.Tag + "f" + (t.Length - 1), end, m.OutBeats, EaseOf(m.OutEase),
                        Pose(m, m.PassScale, m.PassX, m.PassY, m.PassSpin)));
                spinUntil = end;
            }
            var moves = MultitrackBake.TileMoves(m, t);
            foreach (var k in MultitrackLayout.Follow(MultitrackLayout.Planets(t, m.StartBeat, hostBpm, m.Bpm, spinUntil), moves))
            {
                if (k.Slide)
                    Add(ed, Move(host, m, both, k.Offset, k.Duration, k.Move >= 0 ? (Ease)moves[k.Move].Ease : Ease.Linear,
                        "positionOffset", new Vector2((float)k.X, (float)k.Y) * OffUnit));
                else if (k.Both)
                    Add(ed, Move(host, m, both, k.Offset, 0, Ease.Linear,
                        "positionOffset", new Vector2((float)k.X, (float)k.Y) * OffUnit, "rotationOffset", (float)k.Rotation));
                else
                    Add(ed, Move(host, m, orbit, k.Offset, k.Duration, Ease.Linear, "rotationOffset", (float)k.Rotation));
            }
            if (m.HitTag.Length > 0) CopyHitEvents(ed, host, m, t, hostBpm);
            HitSound hs;
            if (m.Hitsound.Length > 0 && Enum.TryParse(m.Hitsound, out hs) && hs != HitSound.None)
                foreach (double beat in MultitrackLayout.HitBeats(t))
                {
                    var s = new LevelEvent(host, LevelEventType.PlaySound);
                    // A string field: scnGame.ReloadCustomSounds reads it with GetString, and an enum
                    // there reads as null and throws in Enum.IsDefined, so Play never starts.
                    s["hitsound"] = hs.ToString();
                    s["hitsoundVolume"] = m.HitVolume;
                    s["angleOffset"] = (float)MultitrackLayout.HostOffset(beat, m.StartBeat, hostBpm, m.Bpm);
                    s["eventTag"] = m.Tag;
                    Add(ed, s);
                }
            // A lead may start before the host floor, back to the song's start (angleOffset may go negative).
            double songStart = 0;
            try { songStart = -180 * ADOBase.lm.listFloors[host].entryTime * hostBpm / 60; } catch { }
            if (anims != null)
                foreach (var a in MultitrackLayout.AnimMoves(t, anims, m.StartBeat, hostBpm, m.Bpm, m.Size, m.Id, songStart))
                {
                    var kv = new List<object>();
                    if (a.Opacity.HasValue) { kv.Add("opacity"); kv.Add((float)(a.Opacity.Value * m.Opacity)); }
                    if (a.Scale.HasValue) { float sc = (float)(m.Size * a.Scale.Value); kv.Add("scale"); kv.Add(new Vector2(sc, sc)); }
                    if (a.Pos != null) { kv.Add("positionOffset"); kv.Add(new Vector2((float)a.Pos[0], (float)a.Pos[1]) * OffUnit); }
                    if (a.Spin.HasValue) { kv.Add("rotationOffset"); kv.Add((float)a.Spin.Value); }
                    string tag = m.Tag + "f" + a.Tile;
                    Add(ed, a.Start ? Move(0, m, tag, 0, 0, Ease.Linear, kv.ToArray())
                                    : Move(host, m, tag, a.Offset, a.Beats, EaseOf(a.Ease), kv.ToArray()));
                }
            else if (m.FadePassed)
            {
                bool motion = m.PassScale != 100 || m.PassX != 0 || m.PassY != 0 || m.PassSpin != 0;
                for (int i = 0; i < t.Length - 1; i++)
                {
                    var kv = new List<object> { "opacity", 0f };
                    if (motion) kv.AddRange(Pose(m, m.PassScale, m.PassX, m.PassY, m.PassSpin));
                    Add(ed, Move(host, m, m.Tag + "f" + i, MultitrackLayout.LeaveOffset(t, i, m.StartBeat, hostBpm, m.Bpm),
                        m.FadeBeats, EaseOf(m.PassEase), kv.ToArray()));
                }
            }
        }

        // The level's last floor plus 8 beats, as a host angleOffset: how long a never-hidden track's end planets turn.
        private static double LevelEndOffset(int host, double hostBpm)
        {
            try
            {
                var fl = ADOBase.lm.listFloors;
                return (fl[fl.Count - 1].entryTime - fl[host].entryTime) * hostBpm / 60.0 * 180.0 + 8 * 180.0;
            }
            catch { return 0; }
        }

        // Every fake tile's own tag, so a move skips the planets.
        private static string TilesTag(MultitrackModel m, int count)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < count; i++) sb.Append(i > 0 ? " " : "").Append(m.Tag).Append('f').Append(i);
            return sb.ToString();
        }

        // The tiles that don't fade in on their own (TrackAnimationType.Fade = 6), and the planets
        // when asked (a Planet ignores opacity, so that only keeps the tag list whole).
        private static string TilesTag(MultitrackModel m, int count, TileAnim[] anims, bool planets)
        {
            var sb = new System.Text.StringBuilder(planets ? m.Tag + "p0 " + m.Tag + "p1" : "");
            for (int i = 0; i < count; i++)
                if (anims[i].In != 6) sb.Append(sb.Length > 0 ? " " : "").Append(m.Tag).Append('f').Append(i);
            return sb.ToString();
        }

        // A tile pose: scale % of its own size, offset in its own tiles, spin in degrees.
        private static object[] Pose(MultitrackModel m, double scale, double x, double y, double spin)
        {
            float s = (float)(m.Size * scale);
            return new object[] { "scale", new Vector2(s, s),
                                  "positionOffset", new Vector2((float)x, (float)y) * (float)m.Size * OffUnit,
                                  "rotationOffset", (float)spin };
        }

        internal static Ease EaseOf(string name)
        {
            Ease e;
            return !string.IsNullOrEmpty(name) && Enum.TryParse(name, out e) ? e : Ease.OutSine;
        }

        /* "Trigger on hit": every event tagged m.HitTag is copied onto the host at each fake hit,
           keeping its own angleOffset on top. A decoration hitbox can't do this: fake floors and
           planets are object decorations, which have no hitbox, and an imageless decoration gets no
           collider. Copies are re-made on every write, so they follow the track; editing a template
           shows up on the next write (Rebuild forces one). Only timed events (with an angleOffset)
           are copied — a Twirl or SetSpeed copied onto the host would rewrite the real chart.
           Copies are enabled even when the template is switched off, so templates can stay off. */
        private static void CopyHitEvents(scnEditor ed, int host, MultitrackModel m, FakeTile[] t, double hostBpm)
        {
            var templates = new List<LevelEvent>();
            foreach (var e in ed.events)
            {
                if (e == null || e.eventType == LevelEventType.EditorComment) continue;
                string et = Str(e, "eventTag");
                if (et == m.Tag || !MultitrackLayout.HasToken(et, m.HitTag)) continue;
                bool timed = false;
                try { timed = e.HasKey("angleOffset"); } catch { }
                if (timed) templates.Add(e);
            }
            if (templates.Count == 0) return;
            foreach (double beat in MultitrackLayout.HitBeats(t))
            {
                double at = MultitrackLayout.HostOffset(beat, m.StartBeat, hostBpm, m.Bpm);
                foreach (var tp in templates)
                {
                    var c = tp.Copy();
                    c.floor = host;
                    float own = 0f;
                    try { own = Convert.ToSingle(tp["angleOffset"]); } catch { }
                    c["angleOffset"] = (float)(at + own);
                    c["eventTag"] = m.Tag;
                    c.active = true;
                    ed.events.Add(c);
                }
            }
        }

        // A MoveDecorations with ONLY the named fields enabled; every other optional field off.
        internal static LevelEvent Move(int floor, MultitrackModel m, string target, double offset, double duration,
                                       Ease ease, params object[] kv)
        {
            var e = new LevelEvent(floor, LevelEventType.MoveDecorations);
            e["tag"] = target;
            e["eventTag"] = m.Tag;
            e["angleOffset"] = (float)offset;
            e["duration"] = (float)duration;
            e["ease"] = ease;
            var on = new HashSet<string>();
            for (int i = 0; i + 1 < kv.Length; i += 2) { e[(string)kv[i]] = kv[i + 1]; on.Add((string)kv[i]); }
            if (e.disabled != null)
                foreach (var key in new List<string>(e.disabled.Keys)) e.disabled[key] = !on.Contains(key);
            return e;
        }

        private static void Add(scnEditor ed, LevelEvent e) => ed.events.Add(e);

        // Each of the track's events on the main tile playing at its time, not all on the host.
        private static void Rehome(scnEditor ed, int host, MultitrackModel m)
        {
            var floors = ADOBase.lm.listFloors;
            if (host < 0 || host >= floors.Count) return;
            var main = MultitrackInsertWriter.MainTiles(ed.levelData, floors);
            var secs = main.ConvertAll(x => x.Sec);
            var spb = main.ConvertAll(x => x.Spb);
            foreach (var e in ed.events)
            {
                if (e == null || e.floor != host || Str(e, "eventTag") != m.Tag || !MultitrackBake.TimeOnly(e)) continue;
                try
                {
                    bool hasDur = e.HasKey("duration");
                    int k; double off, dur;
                    MultitrackLayout.Rehome(secs, spb, host, Convert.ToDouble(e["angleOffset"]),
                        hasDur ? Convert.ToDouble(e["duration"]) : 0, out k, out off, out dur);
                    if (k == host) continue;
                    e.floor = k;
                    e["angleOffset"] = (float)off;
                    if (hasDur) e["duration"] = (float)dur;
                }
                catch { }
            }
        }

        private static void WriteComment(scnEditor ed, int host, MultitrackModel m)
        {
            LevelEvent c = null;
            foreach (var e in ed.events)
                if (e != null && e.eventType == LevelEventType.EditorComment)
                {
                    var p = MultitrackModel.Parse(Str(e, "comment"));
                    if (p != null && p.Id == m.Id) { c = e; break; }
                }
            if (c == null) { c = new LevelEvent(host, LevelEventType.EditorComment); ed.events.Add(c); }
            c["comment"] = m.Serialize();
        }

        /* Every track's tile and planet depths from its Layer / OverMain (MultitrackLayout.Depths): any
           write restacks them all, so tracks stay next to the main track and never share a depth. */
        internal static void Restack(scnEditor ed)
        {
            var items = new Dictionary<int, StackItem>();
            foreach (var en in FindAll(ed))
                items[en.Model.Id] = new StackItem { Id = en.Model.Id, Layer = en.Model.Layer, Over = en.Model.OverMain };
            var decos = ed.levelData.decorations;
            foreach (var d in decos)
            {
                if (d == null) continue;
                int id; StackItem s;
                int k = TileOf(d, out id);
                if (k >= 0 && items.TryGetValue(id, out s)) s.Count = Math.Max(s.Count, k + 1);
            }
            var depths = MultitrackLayout.Depths(new List<StackItem>(items.Values));
            foreach (var d in decos)
            {
                if (d == null) continue;
                int id; int[] dep;
                int slot = TileOf(d, out id) + 1;
                if (slot == 0)
                {
                    id = IdOf(d);
                    string tag = Str(d, "tag");
                    if (id < 0 || !(MultitrackLayout.HasToken(tag, "smt" + id + "p0") || MultitrackLayout.HasToken(tag, "smt" + id + "p1"))) continue;
                }
                if (!depths.TryGetValue(id, out dep) || slot >= dep.Length) continue;
                bool ch = false;
                Set(d, "depth", dep[slot], ref ch);
                if (ch) ed.UpdateDecorationObject(d);
            }
        }

        // ── helpers ────────────────────────────────────────────────────

        private static void Set(LevelEvent e, string key, object v, ref bool changed)
        {
            object cur = null;
            try { cur = e[key]; } catch { }
            if (Equals(cur, v)) return;
            e[key] = v;
            changed = true;
        }

        // The track's tiles and planets, and decorations baked from the swap.
        internal static bool Own(LevelEvent d, MultitrackModel m)
        {
            string tag = Str(d, "tag");
            return MultitrackLayout.HasToken(tag, m.Tag) || MultitrackLayout.HasToken(tag, MultitrackBake.Marker(m));
        }

        private static string Str(LevelEvent e, string key)
        {
            try { return e[key] as string; } catch { return null; }
        }
    }
}
