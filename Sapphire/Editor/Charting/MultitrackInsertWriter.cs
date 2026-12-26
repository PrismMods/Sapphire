using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ADOFAI;
using UnityEngine;

namespace Sapphire
{
    internal sealed class InsertReport
    {
        public int Inserted, Chords, InHold, Skipped, Tight;
        internal string Text() => string.Format(Loc.T("Inserted {0} · chords {1} · in holds {2} · skipped {3}"),
            Inserted, Chords, InHold, Skipped) + (Tight > 0 ? " · " + string.Format(Loc.T("{0} too close in holds"), Tight) : "");
    }

    /* Multitrack beats as real presses on the main track, planned by MultitrackInsert. Each edited
       tile (the head) carries an EditorComment "#sapphire-mtins v1 orig=<facing> n=<added>", so the
       next insert, or RemoveAll, puts the tile back first. ColorTrack, Hide and Twirl encode only
       their own properties (no eventTag survives a save), so what is ours is known by place: the
       floors after a marked head, the head's see-through ColorTrack, and the next tile's Hide that
       turns icons back on (marker "hid=1"; Hide carries floor to floor), or the track colour (marker
       "col=1", after a run cleared by one carried ColorTrack). The head and the floors
       after it are hidden; a split tile is drawn again by a stand-in floor decoration, a chord's
       last floor (the tile itself, half a degree off) is left showing. A split hold (marker adds
       "g=3 hold=<turns> dist=<distanceMultiplier>", the head's own Hold before it was cut down to
       the first piece, and "fg=<fingers>" when it starts as a chord that HoldLock keeps down) adds a Hold per piece and AutoPlayTiles on/off around each third midspin;
       its last piece keeps its colour (only shrunk) so its hold bar, drawn to the next tile, shows.
       Where the cuts would break the bar's rainbow, a HoldLine picture (a decoration with our tag)
       shows instead, and the pieces fade in by MoveTracks with our eventTag. */
    internal static class MultitrackInsertWriter
    {
        internal const string Token = "sapphire-mtins";
        private const string Prefix = "#sapphire-mtins v1 ";
        private const string Clear = "00000000";

        // null: refused (old-format level, or the floors don't match the angles).
        internal static InsertReport InsertAll(scnEditor ed)
        {
            var ld = ed.levelData;
            if (ld.isOldLevel || ADOBase.lm == null) return null;
            try { ed.DeselectFloors(true); } catch { }
            var r = new InsertReport();
            using (new SaveStateScope(ed))
            {
                if (Remove(ed) > 0) ed.RemakePath(true, true);
                var floors = ADOBase.lm.listFloors;
                var angles = ld.angleData;
                if (floors.Count != angles.Count + 1) return null;

                var main = MainTiles(ld, floors);
                var hits = new List<double>();
                var fingers = new Dictionary<int, int>();
                foreach (var en in MultitrackWriter.FindAll(ed))
                {
                    if (!en.Model.Hits) continue;
                    var hs = HitSecs(ed, en);
                    // Made from main tiles: those hits are pressed there already.
                    if (en.Model.FromMain) hs.RemoveAll(s => main.Exists(t => Math.Abs(t.Sec - s) < 0.005));
                    MultitrackInsert.DropEndOnMain(hs, main);
                    MultitrackInsert.HoldFingers(main, hs, en.Model.Fingers, fingers);
                    hits.AddRange(hs);
                }
                var ops = MultitrackInsert.Plan(main, hits, holdKind: InsertKind.InHold, fingers: fingers);
                var holds = new Dictionary<int, LevelEvent>();
                foreach (var e in ed.events)
                    if (e != null && e.eventType == LevelEventType.Hold && e.floor >= 0) holds[e.floor] = e;
                foreach (var o in ops)
                    if (o.Kind == InsertKind.InHold && o.Facings != null && !holds.ContainsKey(o.Tile))
                    { o.Facings = null; o.Kind = InsertKind.Skipped; }

                // Stand-ins take the tile's look from before it is hidden.
                var standIns = new List<LevelEvent>();
                var reach = new List<Vector2>();   // head to the next tile, in tiles, before the split
                var before = new List<Vector2>();  // head to the tile before
                var looks = new List<Vector2>();   // opacity and scale of a hold and both its neighbours, zero when they differ
                float ts = 1.5f;
                ts = GameCompat.TileSize;
                foreach (var o in ops)
                    if (o.Facings != null && o.Kind != InsertKind.Chord)
                    {
                        standIns.Add(StandIn(floors[o.Tile], main[o.Tile]));
                        looks.Add(o.Kind == InsertKind.InHold ? Look(floors, o.Tile) : Vector2.zero);
                        reach.Add(o.Tile + 1 < floors.Count
                            ? (Vector2)(floors[o.Tile + 1].transform.position - floors[o.Tile].transform.position) / ts
                            : Vector2.zero);
                        before.Add(o.Tile > 0
                            ? (Vector2)(floors[o.Tile - 1].transform.position - floors[o.Tile].transform.position) / ts
                            : Vector2.zero);
                    }
                var secs = new List<double>();
                foreach (var mt in main) secs.Add(mt.Sec);

                int oldLast = angles.Count;
                HashSet<int> tw; int[] first;
                var next = MultitrackInsert.Apply(ToDoubles(angles), null, ops, out tw, out first);
                int newLast = next.Count;
                var last = new int[oldLast + 1];
                for (int k = 0; k <= oldLast; k++) last[k] = k < oldLast ? first[k + 1] - 1 : newLast;
                SetAngles(ld, next);
                Remap(ed, first, last, oldLast, newLast);

                int si = 0;
                var glides = new List<Glide>();
                bool quiet = MainClass.Settings == null || MainClass.Settings.InsertQuietHolds;
                foreach (var o in ops)
                {
                    if (o.Facings == null) { r.Skipped++; continue; }
                    r.Inserted += o.Hits; r.Chords += o.Chords; r.Tight += o.Tight;
                    int h = first[o.Tile], n = o.Facings.Length;
                    bool inHold = o.Kind == InsertKind.InHold;
                    var shift = Vector2.zero;
                    var mark = new LevelEvent(h, LevelEventType.EditorComment);
                    mark["comment"] = Prefix + "orig=" + o.OrigFacing.ToString("R", CultureInfo.InvariantCulture) + " n=" + (n - 1);
                    LevelEvent he = null;
                    int turns = 0, dist = 100;
                    bool landing = false;
                    if (inHold)
                    {
                        r.InHold += o.Hits;
                        he = holds[o.Tile];
                        turns = Int(he, "duration", 0); dist = Int(he, "distanceMultiplier", 100);
                        try { landing = Equals(he["landingAnimation"], true); } catch { }
                        mark["comment"] = (string)mark["comment"] + " g=3 hold=" + turns + " dist=" + dist
                            + (o.Fingers > 1 ? " fg=" + o.Fingers : "");
                        he["duration"] = o.Turns[0];
                        he["distanceMultiplier"] = 0;
                    }
                    ed.events.Add(mark);
                    int after = o.Tile + 1 < main.Count ? first[o.Tile + 1] : -1;
                    int colorAt, cleared = MultitrackInsert.ClearRun(h, n, o.Kind == InsertKind.Chord, after, out colorAt);
                    string colorBack = cleared >= 3 ? CarriedColor(ed, h, h + cleared - 1) : null;   // null: clear floor by floor
                    ed.events.Add(Hidden(h, colorBack != null));
                    if (inHold && quiet)
                    {
                        // Every piece is a hold with its own start/end sounds, all at the player's taps.
                        var was = HoldSoundAt(ed, h);
                        var mute = was.Copy(); mute.floor = h + 1; mute["holdSoundVolume"] = 0;
                        var back = was.Copy(); back.floor = h + n - 1;
                        ed.events.Add(mute);
                        ed.events.Add(back);
                    }
                    if (inHold)
                    {
                        // The planets keep the level's orbit radius: the pivot at the end of the hold sits
                        // one radius short of the next tile, so the slide stops there.
                        double a = o.OrigFacing * Math.PI / 180, len = RadiusAt(ed, h) / 100.0;
                        shift = new Vector2((float)(Math.Cos(a) * len), (float)(Math.Sin(a) * len));
                    }
                    // Hide carries floor to floor (ApplyEventsToFloors never resets it): the pieces keep the
                    // level's judgment setting, and the next real tile gets the level's icons back.
                    var hid = HideAt(ed, h);
                    bool hideJudge = hid != null && hid.GetBool("hideJudgment"), iconsHidden = hid != null && hid.GetBool("hideTileIcon");
                    var pieces = new List<LevelEvent>();
                    for (int j = 1; j < n; j++)
                    {
                        int fl = h + j;
                        if (j == 1)
                        {
                            // One Hide on the first piece holds for the rest (a Hide carries forward);
                            // the next main tile shows the icons again.
                            var hide = new LevelEvent(fl, LevelEventType.Hide);
                            hide["hideJudgment"] = hideJudge;
                            hide["hideTileIcon"] = true;
                            ed.events.Add(hide);
                        }
                        if (inHold)
                        {
                            bool mid = o.Facings[j] == MultitrackLayout.MidspinAngle;
                            if (mid && j + 1 < n && o.Facings[j + 1] != MultitrackLayout.MidspinAngle) ed.events.Add(Auto(fl, true));
                            if (mid && o.Turns[j] >= 0) ed.events.Add(HoldEvent(fl, o.Turns[j], 0, false));
                            if (!mid)
                            {
                                bool end = j == n - 1;
                                ed.events.Add(Auto(fl, false));
                                int d = end ? MultitrackInsert.LastPieceDistance(dist, turns, o.Turns[j],
                                    MultitrackInsert.Turn(main[o.Tile].Tail, main[o.Tile].Facing, main[o.Tile].Ccw) >= 360) : 0;
                                ed.events.Add(HoldEvent(fl, o.Turns[j], d, end && landing));
                            }
                            // Clear only, never scale 0: a hold bar takes its width at each end from the
                            // floors before and after its hold tile (scrHoldRenderer _StartWidth/_EndWidth).
                            if (colorBack == null) ed.events.Add(Hidden(fl));
                            pieces.Add(Sticky(fl));
                            ed.events.Add(pieces[pieces.Count - 1]);
                            continue;
                        }
                        if (j == n - 1 && o.Kind == InsertKind.Chord) continue;
                        if (colorBack == null) ed.events.Add(Hidden(fl));
                        if (o.Facings[j] == MultitrackLayout.MidspinAngle) ed.events.Add(Shrunk(fl));
                    }
                    if (colorBack != null && colorAt >= 0)
                    {
                        // Ahead of the tile's own ColorTracks (a floor applies its events in list order), so theirs still win.
                        var cb = ColorBack(colorAt, colorBack);
                        int at = ed.events.FindIndex(e => e != null && e.floor == colorAt && e.eventType == LevelEventType.ColorTrack);
                        if (at < 0) ed.events.Add(cb); else ed.events.Insert(at, cb);
                        if (colorAt == after) mark["comment"] = (string)mark["comment"] + " col=1";
                    }
                    if (n > 1 && !iconsHidden && after >= 0 && FirstHide(ed, after) == null)
                    {
                        var shown = new LevelEvent(after, LevelEventType.Hide);
                        shown["hideJudgment"] = hideJudge;
                        shown["hideTileIcon"] = false;
                        ed.events.Add(shown);
                        mark["comment"] = (string)mark["comment"] + " hid=1";
                    }
                    if (o.Kind != InsertKind.Chord)
                    {
                        var d = standIns[si]; d.floor = h;
                        string id = Token + si;
                        d["tag"] = Token + " " + id;
                        bool hasNext = o.Tile + 1 < main.Count;
                        var spot = Vector2.zero;
                        // The hold tile rides with the planets to the end of the straight path (one
                        // radius short of the next tile) over the hold, so the hold reads as progressing.
                        if (inHold && hasNext)
                        {
                            spot = reach[si] - shift;
                            ed.events.Add(Slide(h, id, spot, (main[o.Tile + 1].Sec - main[o.Tile].Sec) / main[o.Tile].Spb));
                            // The last piece slides toward the next tile; that slide follows the floors only
                            // with the next tile sticky too.
                            int nextFloor = first[o.Tile + 1];
                            ed.events.Add(Sticky(nextFloor));
                            mark["comment"] = (string)mark["comment"] + " stk=1";
                            glides.Add(new Glide { Head = h, Next = nextFloor, Way = spot, Pieces = pieces });
                            var line = Line(ed, o, main[o.Tile], h, spot, looks[si], ts);
                            if (line != null)
                            {
                                // All but the last: the next tile's own hold line hangs on it.
                                foreach (var p in pieces)
                                    if (p.floor < h + n - 1) { p["opacity"] = 0f; EditorQuickChart.Enable(p, "opacity"); }
                                // A piece's line has the opacity of the tiles before and after its own.
                                double at = 0;
                                for (int j = 0; j < n; j += 4)
                                {
                                    double to = j / 4 < o.Cuts.Length ? o.Cuts[j / 4] : MultitrackInsert.Sweep(main[o.Tile]);
                                    if (j > 0) ed.events.Add(FadeIn(h + j, -1, (to - at) / 180, looks[si].x));
                                    if (j + 1 < n) ed.events.Add(FadeIn(h + j, 1, (to - at) / 180, looks[si].x));
                                    at = to;
                                }
                                ed.AddDecoration(line, -1);
                            }
                        }
                        // The hidden floor's own appear/disappear animation (the level's, at this tile) runs on its stand-in.
                        foreach (var a in MultitrackLayout.StandInMoves(MultitrackBake.MainAnim(ed, h), o.Tile > 0 ? V(before[si]) : null,
                                     hasNext ? V(reach[si]) : null, V(spot), main[o.Tile].Sec, hasNext ? main[o.Tile + 1].Sec : 0,
                                     main[o.Tile].Spb, si + 1))
                            ed.events.Add(Animate(id, a, secs, main, first));
                        si++;
                        ed.AddDecoration(d, -1);
                    }
                }
                ed.RemakePath(true, true);
                if (Spread(glides)) ed.RemakePath(true, true);
                Resign(ed, true);
                ed.UpdateDecorationObjects();
            }
            return r;
        }

        // Every insert undone; returns the tiles put back.
        internal static int RemoveAll(scnEditor ed)
        {
            if (ed.levelData.isOldLevel) return 0;
            try { ed.DeselectFloors(true); } catch { }
            using (new SaveStateScope(ed))
            {
                int n = Remove(ed);
                if (n > 0) ed.RemakePath(true, true);
                Resign(ed, false);
                if (n > 0) ed.UpdateDecorationObjects();
                return n;
            }
        }

        // The track's beats or the main tiles under the inserted hits moved since the last insert.
        internal static bool Stale(scnEditor ed, MultitrackModel m)
        {
            if (string.IsNullOrEmpty(m.InsertSig)) return false;
            foreach (var en in MultitrackWriter.FindAll(ed))
                if (en.Model.Id == m.Id) return Sig(ed, en) != m.InsertSig;
            return false;
        }

        // ── remove ─────────────────────────────────────────────────────

        private static int Remove(scnEditor ed)
        {
            var ld = ed.levelData;
            var angles = ld.angleData;
            var marks = new List<InsertMarker>();
            var comments = new HashSet<LevelEvent>();
            foreach (var e in ed.events)
            {
                var mk = Marker(e);
                if (mk == null) continue;
                comments.Add(e);
                if (Valid(angles, mk)) marks.Add(mk);
            }
            var standIns = new List<LevelEvent>();
            foreach (var d in ld.decorations)
                if (d != null && MultitrackLayout.HasToken(Str(d, "tag"), Token)) standIns.Add(d);
            if (comments.Count == 0 && standIns.Count == 0) return 0;

            var heads = new HashSet<int>();
            var added = new HashSet<int>();
            foreach (var mk in marks) { heads.Add(mk.Head); for (int j = 1; j <= mk.Added; j++) added.Add(mk.Head + j); }
            foreach (var mk in marks)
            {
                if (mk.HoldTurns < 0) continue;
                foreach (var e in ed.events)
                    if (e != null && e.floor == mk.Head && e.eventType == LevelEventType.Hold)
                    { e["duration"] = mk.HoldTurns; e["distanceMultiplier"] = mk.HoldDist; }
            }
            // The head's ScaleRadius 0 and the restoring one after the hold (the last non-zero there).
            foreach (var mk in marks)
            {
                if (mk.Radius >= 1) { var z = LastRadius(ed, mk.Head, true); if (z != null) comments.Add(z); }
                if (mk.Radius >= 2) { var b = LastRadius(ed, mk.Head + mk.Added + 1, false); if (b != null) comments.Add(b); }
                if (mk.Stick) { var k = LastSticky(ed, mk.Head + mk.Added + 1); if (k != null) comments.Add(k); }
                if (mk.HideBack) { var k = FirstHide(ed, mk.Head + mk.Added + 1); if (k != null) comments.Add(k); }
                if (mk.ColorBack) { var k = FirstColorBack(ed, mk.Head + mk.Added + 1); if (k != null) comments.Add(k); }
                if (!double.IsNaN(mk.ShiftX)) { var s = LastShift(ed, mk.ShiftOnHead ? mk.Head : mk.Head + mk.Added + 1, mk.ShiftX, mk.ShiftY); if (s != null) comments.Add(s); }
            }
            ed.events.RemoveAll(e => e != null && (comments.Contains(e) || Ours(e, heads, added)));
            bool sel = false;
            for (int i = standIns.Count - 1; i >= 0; i--) sel |= MultitrackWriter.RemoveDecoration(ed, standIns[i]);
            if (standIns.Count > 0) MultitrackWriter.AfterRemovals(ed, sel);

            int oldLast = angles.Count;
            HashSet<int> tw; int[] map;
            var back = MultitrackInsert.Restore(ToDoubles(angles), null, marks, out tw, out map);
            SetAngles(ld, back);
            Remap(ed, map, map, oldLast, back.Count);
            return marks.Count;
        }

        private static LevelEvent LastSticky(scnEditor ed, int floor)
        {
            LevelEvent last = null;
            foreach (var e in ed.events)
            {
                if (e == null || e.floor != floor || e.eventType != LevelEventType.PositionTrack) continue;
                try { if (Equals(e["justThisTile"], true) && Equals(e["stickToFloors"], true)) last = e; } catch { }
            }
            return last;
        }

        private static LevelEvent LastShift(scnEditor ed, int floor, double x, double y)
        {
            LevelEvent last = null;
            foreach (var e in ed.events)
            {
                if (e == null || e.floor != floor || e.eventType != LevelEventType.PositionTrack) continue;
                // Inserts before the fix left the offset switched off: a no-op of ours, also removed.
                bool off;
                if (e.disabled != null && e.disabled.TryGetValue("positionOffset", out off) && off && !Equals(e["justThisTile"], true)) { last = e; continue; }
                Vector2 v;
                try { v = (Vector2)e["positionOffset"]; } catch { continue; }
                if (Math.Abs(v.x - x) < 1e-3 && Math.Abs(v.y - y) < 1e-3) last = e;
            }
            return last;
        }

        // The game re-angles a Floor decoration's hold arrow from its own floor's (unset) entry and
        // exit; a hold stand-in or multitrack fake tile puts back the angle stored in its trackIconAngle.
        internal static void FixHoldIcon(scrObjectDecoration d, CustomFloorIcon icon)
        {
            if (icon != CustomFloorIcon.HoldArrowShort && icon != CustomFloorIcon.HoldArrowLong) return;
            var src = d.sourceLevelEvent;
            if (src == null || d.floor == null) return;
            int id;
            if (!MultitrackLayout.HasToken(Str(src, "tag"), Token) && MultitrackWriter.TileOf(src, out id) < 0) return;   // nor a fake tile
            d.floor.SetIconAngle(-d.floorIconAngle * Mathf.Deg2Rad);
        }

        /* A split hold's stand-in sits where a lit floor goes (scrFloor.LightUp): FloorTop, over the
           hold bars (FloorCover) and under the planets. A decoration depth only reaches Bg or Default,
           and Default is over Planet. Sorting layers: Bg, Floor, FloorCover, FloorTop, Ring, Planet, Default. */
        internal static void FixStandInLayer(scrObjectDecoration d)
        {
            if (HasParentFloor) FixLayer(d);
        }

        // Before 2.8 a decoration doesn't know its floor.
        private static readonly bool HasParentFloor = HarmonyLib.AccessTools.Property(typeof(scrDecoration), "parentFloor") != null
                                                   || HarmonyLib.AccessTools.Field(typeof(scrDecoration), "parentFloor") != null;

        // The enum (and the field) came after 2.6.3; before it a decoration's floor has one colour anyway.
        private static readonly Type ColorType = typeof(scnEditor).Assembly.GetType("FloorDecorationColorType");
        private static void SetColorType(LevelEvent d)
        {
            if (ColorType != null) d["trackColorType"] = Enum.Parse(ColorType, "Single");
        }

        private static void FixLayer(scrObjectDecoration d)
        {
            var src = d.sourceLevelEvent;
            if (src == null || d.floor == null || d.parentFloor == null || !MultitrackLayout.HasToken(Str(src, "tag"), Token)) return;
            object icon;
            try { icon = src["trackIcon"]; } catch { return; }
            if (!Equals(icon, CustomFloorIcon.HoldArrowShort) && !Equals(icon, CustomFloorIcon.HoldArrowLong)) return;
            d.floor.floorRenderer.renderer.sortingLayerName = "FloorTop";
            d.floor.SetSortingOrder(d.parentFloor.floorRenderer.sortingOrder);
        }

        private static LevelEvent LastRadius(scnEditor ed, int floor, bool zero)
        {
            LevelEvent last = null;
            foreach (var e in ed.events)
                if (e != null && e.floor == floor && e.eventType == LevelEventType.ScaleRadius && (e.GetFloat("scale") == 0f) == zero) last = e;
            return last;
        }

        // An added floor's Twirl/Hide/ColorTrack/PositionTrack/Hold/AutoPlayTiles/SetHoldSound, or the head's see-through ColorTrack.
        private static bool Ours(LevelEvent e, HashSet<int> heads, HashSet<int> added)
        {
            var t = e.eventType;
            if (t == LevelEventType.MoveDecorations && (Str(e, "tag") ?? "").StartsWith(Token, StringComparison.Ordinal)) return true;
            if (t == LevelEventType.MoveTrack && Str(e, "eventTag") == Token) return true;
            if (added.Contains(e.floor))
                return t == LevelEventType.Twirl || t == LevelEventType.Hide || t == LevelEventType.ColorTrack
                    || t == LevelEventType.PositionTrack || t == LevelEventType.Hold || t == LevelEventType.AutoPlayTiles
                    || t == LevelEventType.SetHoldSound;
            return heads.Contains(e.floor) && t == LevelEventType.ColorTrack && IsHidden(e);
        }

        private static bool IsHidden(LevelEvent e)
        {
            try { return (Equals(e["justThisTile"], true) || ColorOnly(e)) && Str(e, "trackColor") == Clear && Str(e, "secondaryTrackColor") != MultitrackMove.Mark; } catch { return false; }
        }

        // A carried ColorTrack that sets the colour alone (ours: a run's clear and the colour back after it).
        private static bool ColorOnly(LevelEvent e)
        {
            if (e == null || e.eventType != LevelEventType.ColorTrack || e.disabled == null) return false;
            try { if (Equals(e["justThisTile"], true)) return false; } catch { return false; }
            foreach (var kv in e.disabled)
                if (kv.Key != "justThisTile" && kv.Value == (kv.Key == "trackColor")) return false;
            return true;
        }

        private static LevelEvent FirstColorBack(scnEditor ed, int floor)
        {
            foreach (var e in ed.events)
                if (e != null && e.floor == floor && ColorOnly(e) && Str(e, "trackColor") != Clear) return e;
            return null;
        }

        /* The colour a run's carried clear hands back: the level's, then each carried ColorTrack's up to
           the head (ours left out). null when that colour is not Single there (a ColorTrack setting the
           type restarts an animated colour's phase: scnGame.ApplyEventsToFloors, tempStartOfColorChange)
           or another ColorTrack sits on the run's later floors: those clear floor by floor. */
        private static string CarriedColor(scnEditor ed, int head, int last)
        {
            try
            {
                var ld = ed.levelData;
                var type = ld.trackColorType;
                string color = ColorUtility.ToHtmlStringRGBA(ld.trackColor).ToLowerInvariant();
                int typeAt = int.MinValue, colorAt = int.MinValue;
                bool off;
                foreach (var e in ed.events)
                {
                    if (e == null || !e.active || e.eventType != LevelEventType.ColorTrack) continue;
                    if (e.floor > head && e.floor <= last) return null;
                    if (e.floor > head || Equals(e["justThisTile"], true) || IsHidden(e)) continue;
                    if (e.floor >= typeAt && !(e.disabled.TryGetValue("trackColorType", out off) && off))
                    { typeAt = e.floor; type = (TrackColorType)Convert.ToInt32(e["trackColorType"]); }
                    if (e.floor >= colorAt && !(e.disabled.TryGetValue("trackColor", out off) && off))
                    { colorAt = e.floor; color = Str(e, "trackColor"); }
                }
                return type == TrackColorType.Single && !string.IsNullOrEmpty(color) ? color : null;
            }
            catch { return null; }
        }

        internal static InsertMarker Marker(LevelEvent e)
        {
            if (e == null || e.eventType != LevelEventType.EditorComment) return null;
            string c = Str(e, "comment");
            if (c == null || !c.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            double orig = double.NaN, mx = double.NaN, my = double.NaN; int n = -1, g = 1, hold = -1, dist = -1, rad = 0, fg = 0; bool onHead = false, stick = false, hideBack = false, colorBack = false;
            foreach (var p in c.Substring(Prefix.Length).Split(' '))
            {
                if (p.StartsWith("orig=", StringComparison.Ordinal))
                    double.TryParse(p.Substring(5), NumberStyles.Float, CultureInfo.InvariantCulture, out orig);
                else if (p.StartsWith("n=", StringComparison.Ordinal)) n = ParseInt(p.Substring(2), -1);
                else if (p.StartsWith("g=", StringComparison.Ordinal)) g = ParseInt(p.Substring(2), -1);
                else if (p.StartsWith("hold=", StringComparison.Ordinal)) hold = ParseInt(p.Substring(5), -1);
                else if (p.StartsWith("dist=", StringComparison.Ordinal)) dist = ParseInt(p.Substring(5), -1);
                else if (p.StartsWith("fg=", StringComparison.Ordinal)) fg = ParseInt(p.Substring(3), 0);
                else if (p.StartsWith("rad=", StringComparison.Ordinal)) rad = ParseInt(p.Substring(4), 0);
                else if (p == "stk=1") stick = true;
                else if (p == "hid=1") hideBack = true;
                else if (p == "col=1") colorBack = true;
                else if (p.StartsWith("mv=", StringComparison.Ordinal) || p.StartsWith("mvh=", StringComparison.Ordinal))
                {
                    onHead = p[2] == 'h';
                    var xy = p.Substring(onHead ? 4 : 3).Split(',');
                    if (xy.Length == 2)
                    {
                        double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out mx);
                        double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out my);
                    }
                }
            }
            return new InsertMarker { Head = e.floor, Orig = orig, Added = n, Group = g, HoldTurns = hold, HoldDist = dist, Radius = rad, Fingers = fg,
                                      ShiftX = mx, ShiftY = my, ShiftOnHead = onHead, Stick = stick, HideBack = hideBack,
                                      ColorBack = colorBack };
        }

        // [heading, 999×g]… then the tile's facing: 999 exactly where the pattern puts it, before the last floor.
        private static bool Valid(List<float> angles, InsertMarker mk)
        {
            int step = mk.Group + 1;
            if (double.IsNaN(mk.Orig) || mk.Group < 1 || mk.Added < step || mk.Added % step != 0) return false;
            if (mk.Group > 1 && (mk.HoldTurns < 0 || mk.HoldDist < 0)) return false;
            if (mk.Head < 0 || mk.Head + mk.Added >= angles.Count) return false;
            for (int j = 1; j <= mk.Added; j++)
                if ((angles[mk.Head + j] == MultitrackLayout.MidspinAngle) != (j % step != 0)) return false;
            return true;
        }

        private static int ParseInt(string s, int fallback) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

        private static int Int(LevelEvent e, string key, int fallback)
        {
            try { return Convert.ToInt32(e[key], CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        // ── events ─────────────────────────────────────────────────────

        // Clear on its own floor, or (carry) from it on, setting the colour alone (the type stays Single).
        private static LevelEvent Hidden(int floor, bool carry = false)
        {
            var e = new LevelEvent(floor, LevelEventType.ColorTrack);
            e["trackColorType"] = TrackColorType.Single;
            e["trackColor"] = Clear;
            e["secondaryTrackColor"] = Clear;
            e["trackGlowIntensity"] = 0f;
            e["justThisTile"] = !carry;
            if (carry) SetColorOnly(e);
            return e;
        }

        private static LevelEvent ColorBack(int floor, string color)
        {
            var e = new LevelEvent(floor, LevelEventType.ColorTrack);
            e["trackColor"] = color;
            e["justThisTile"] = false;
            SetColorOnly(e);
            return e;
        }

        private static void SetColorOnly(LevelEvent e)
        {
            foreach (var k in new List<string>(e.disabled.Keys)) if (k != "justThisTile") e.disabled[k] = k != "trackColor";
        }

        private static LevelEvent Auto(int floor, bool on)
        {
            var e = new LevelEvent(floor, LevelEventType.AutoPlayTiles);
            e["enabled"] = on;
            e["showStatusText"] = false;
            e["safetyTiles"] = false;
            return e;
        }

        private static LevelEvent HoldEvent(int floor, int turns, int dist, bool landing)
        {
            var e = new LevelEvent(floor, LevelEventType.Hold);
            e["duration"] = turns;
            e["distanceMultiplier"] = dist;
            e["landingAnimation"] = landing;
            return e;
        }

        // The orbit radius (percent) in effect on a floor: its last ScaleRadius at or before it, else 100.
        internal static float RadiusAt(scnEditor ed, int floor)
        {
            LevelEvent best = null;
            foreach (var e in ed.events)
                if (e != null && e.eventType == LevelEventType.ScaleRadius && e.floor <= floor && (best == null || e.floor >= best.floor))
                    best = e;
            return best != null ? best.GetFloat("scale") : 100f;
        }

        // The Hide in effect on a floor: its last Hide at or before it, else none.
        private static LevelEvent HideAt(scnEditor ed, int floor)
        {
            LevelEvent best = null;
            foreach (var e in ed.events)
                if (e != null && e.eventType == LevelEventType.Hide && e.floor <= floor && (best == null || e.floor >= best.floor))
                    best = e;
            return best;
        }

        private static LevelEvent FirstHide(scnEditor ed, int floor)
        {
            foreach (var e in ed.events)
                if (e != null && e.floor == floor && e.eventType == LevelEventType.Hide) return e;
            return null;
        }

        // The hold sounds in effect on a floor: its last SetHoldSound at or before it, else the defaults.
        private static LevelEvent HoldSoundAt(scnEditor ed, int floor)
        {
            LevelEvent best = null;
            foreach (var e in ed.events)
                if (e != null && e.eventType == LevelEventType.SetHoldSound && e.floor <= floor && (best == null || e.floor >= best.floor))
                    best = e;
            return best ?? new LevelEvent(floor, LevelEventType.SetHoldSound);
        }

        private static LevelEvent Slide(int floor, string tag, Vector2 to, double beats) =>
            Move(floor, tag, 0, beats, DG.Tweening.Ease.Linear, "positionOffset", to);

        // A MoveDecorations with ONLY the named fields enabled.
        internal static LevelEvent Move(int floor, string tag, double offset, double beats, DG.Tweening.Ease ease, params object[] kv)
        {
            var e = new LevelEvent(floor, LevelEventType.MoveDecorations);
            e["tag"] = tag;
            e["angleOffset"] = (float)offset;
            e["duration"] = (float)Math.Max(0, beats);
            e["ease"] = ease;
            var on = new HashSet<string>();
            for (int i = 0; i + 1 < kv.Length; i += 2) { e[(string)kv[i]] = kv[i + 1]; on.Add((string)kv[i]); }
            if (e.disabled != null)
                foreach (var key in new List<string>(e.disabled.Keys)) e.disabled[key] = !on.Contains(key);
            return e;
        }

        // ── a cut hold's line ───────────────────────────────────────────

        private static readonly System.Reflection.FieldInfo OpacityVal = HarmonyLib.AccessTools.Field(typeof(scrFloor), "opacityVal");

        // The level's opacity: a paused editor shows a hidden floor at a tenth.
        private static float Opacity(scrFloor f) => OpacityVal != null ? (float)OpacityVal.GetValue(f) : f.opacity;

        private static Vector2 Look(List<scrFloor> floors, int i)
        {
            if (i < 1 || i + 1 >= floors.Count) return Vector2.zero;
            var v = new Vector2(Opacity(floors[i]), floors[i].floorRenderer.transform.localScale.x);
            foreach (int k in new[] { i - 1, i + 1 })
                if (Mathf.Abs(Opacity(floors[k]) - v.x) > 0.01f || Mathf.Abs(floors[k].floorRenderer.transform.localScale.x - v.y) > 0.01f) return Vector2.zero;
            return v;
        }

        /* The HoldLine decoration, or null where the game's own lines stay: no seam, a hidden or uneven
           track, or an unsaved level (no folder for the picture).
           ponytail: also null on a track that animates in or out, the picture would stand there alone. */
        private static LevelEvent Line(scnEditor ed, InsertOp o, MainTile t, int head, Vector2 way, Vector2 look, float tileSize)
        {
            if (look.x < 0.01f || look.y < 0.01f || !HoldLine.Seams(o.Cuts)) return null;
            var anim = MultitrackBake.MainAnim(ed, head);
            if (anim.In != 0 || anim.Out != 0) return null;
            var l = HoldLine.For(o.Cuts, MultitrackInsert.Sweep(t), t.Tail, t.Ccw, way.x, way.y, RadiusAt(ed, head) / 100.0, look.y);
            double x, y, w, h;
            l.Bounds(out x, out y, out w, out h);
            double perTile = Math.Min(300, 4000 / Math.Max(w, h));
            if (!Save(l, perTile)) return null;
            if (l.Flip) y = -y;
            double a = l.Turned * Math.PI / 180;
            float s = (float)(tileSize * 100 / perTile * 100);   // sprites are 100 pixels per unit
            var d = new LevelEvent(head, LevelEventType.AddDecoration);
            d["decorationImage"] = l.Name;
            d["tag"] = Token + " " + Token + "-line";
            d["relativeTo"] = DecPlacementType.Tile;
            d["position"] = new Vector2((float)(x * Math.Cos(a) - y * Math.Sin(a)), (float)(x * Math.Sin(a) + y * Math.Cos(a)));
            d["rotation"] = (float)l.Turned;
            d["scale"] = new Vector2(s, l.Flip ? -s : s);
            d["opacity"] = look.x * 100;
            d["depth"] = 0;   // right behind the track
            return d;
        }

        // Beside the level; the name says the shape, so a file already there is this picture.
        private static bool Save(HoldLine l, double perTile)
        {
            Texture2D tex = null;
            try
            {
                string dir = Path.GetDirectoryName(ADOBase.levelPath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
                string path = Path.Combine(dir, l.Name);
                if (File.Exists(path)) return true;
                int w, h;
                var px = l.Paint(perTile, out w, out h);
                tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.LoadRawTextureData(px);
                File.WriteAllBytes(path, tex.EncodeToPNG());
                return true;
            }
            catch (Exception ex) { SapphireLog.Log("Multitrack: hold line: " + ex.Message); return false; }
            finally { if (tex != null) UnityEngine.Object.Destroy(tex); }
        }

        private static LevelEvent FadeIn(int floor, int tile, double beats, float opacity)
        {
            var e = new LevelEvent(floor, LevelEventType.MoveTrack);
            foreach (var key in new List<string>(e.disabled.Keys)) e.disabled[key] = key != "opacity";
            e["startTile"] = Tuple.Create(tile, TileRelativeTo.ThisTile);
            e["endTile"] = Tuple.Create(tile, TileRelativeTo.ThisTile);
            e["duration"] = (float)beats;
            e["opacity"] = opacity * 100;
            e["ease"] = DG.Tweening.Ease.InQuad;
            e["eventTag"] = Token;
            return e;
        }

        // One stand-in move: its time (seconds) onto the main floor entered by then.
        internal static LevelEvent Animate(string tag, AnimMove a, List<double> secs, List<MainTile> main, int[] first)
        {
            var kv = new List<object>();
            if (a.Opacity.HasValue) { kv.Add("opacity"); kv.Add((float)(100 * a.Opacity.Value)); }
            if (a.Scale.HasValue) { float s = (float)a.Scale.Value; kv.Add("scale"); kv.Add(new Vector2(s, s)); }
            if (a.Pos != null) { kv.Add("positionOffset"); kv.Add(new Vector2((float)a.Pos[0], (float)a.Pos[1])); }
            if (a.Spin.HasValue) { kv.Add("rotationOffset"); kv.Add((float)a.Spin.Value); }
            if (a.Start) return Move(0, tag, 0, 0, DG.Tweening.Ease.Linear, kv.ToArray());
            double rel;
            int k = MultitrackLayout.FloorAt(secs, a.Offset, out rel);
            return Move(first[k], tag, 180 * rel / main[k].Spb, a.Beats / main[k].Spb, MultitrackWriter.EaseOf(a.Ease), kv.ToArray());
        }

        internal static double[] V(Vector2 v) => new double[] { v.x, v.y };

        private static LevelEvent Shrunk(int floor)
        {
            var e = new LevelEvent(floor, LevelEventType.PositionTrack);
            e["scale"] = 0f;
            EditorQuickChart.Enable(e, "scale");
            e["justThisTile"] = true;
            return e;
        }

        // A holding planet slides from its floor toward the next one, read live (not from the laid
        // path) only when the next floor sticks: scrPlanet.Update checks nextfloor.stickToFloor.
        private static LevelEvent Sticky(int floor)
        {
            var e = new LevelEvent(floor, LevelEventType.PositionTrack);
            e["stickToFloors"] = true;
            EditorQuickChart.Enable(e, "stickToFloors");
            e["justThisTile"] = true;
            if (e.disabled != null)
                foreach (var key in new List<string>(e.disabled.Keys)) e.disabled[key] = key != "stickToFloors";
            return e;
        }

        private sealed class Glide { public int Head, Next; public Vector2 Way; public List<LevelEvent> Pieces; }

        /* A split hold's pieces all lie on the head (radius 0, distance 0 but the last), so the planets
           waited there and crossed the whole hold in the last piece. Each piece now sits its share of
           the way, by its entry time, and the planets glide with the stand-in's slide. Times come from
           the remade path, so this runs after it and the path is remade once more. */
        private static bool Spread(List<Glide> glides)
        {
            var fl = ADOBase.lm.listFloors;
            bool any = false;
            foreach (var g in glides)
            {
                if (g.Next >= fl.Count) continue;
                double t0 = fl[g.Head].entryTime, span = fl[g.Next].entryTime - t0;
                if (!(span > 1e-6)) continue;
                foreach (var p in g.Pieces)
                {
                    if (p.floor >= fl.Count) continue;
                    double tau = Math.Max(0, Math.Min(1, (fl[p.floor].entryTime - t0) / span));
                    p["positionOffset"] = g.Way * (float)tau;
                    EditorQuickChart.Enable(p, "positionOffset");
                    any = true;
                }
            }
            return any;
        }

        // Every floor as a main tile: its facing, entry, spin, time and beat length.
        internal static List<MainTile> MainTiles(LevelData ld, List<scrFloor> floors)
        {
            var angles = ld.angleData;
            var main = new List<MainTile>();
            for (int k = 0; k < floors.Count; k++)
            {
                var f = floors[k];
                main.Add(new MainTile
                {
                    Facing = k < angles.Count ? angles[k] : 0,
                    Tail = MultitrackLayout.Norm(90 - f.entryangle * Mathf.Rad2Deg),
                    Ccw = f.isCCW,
                    Sec = f.entryTime,
                    Spb = 60.0 / (ld.bpm * (f.speed > 0 ? f.speed : 1)),
                    Hold = f.holdLength > -1,
                    HoldTurns = Math.Max(0, f.holdLength),
                    Pause = f.extraBeats > 0,
                    FreeRoam = f.freeroam,
                    Midspin = f.midSpin,
                });
            }
            return main;
        }

        // The tile as it was drawn, laid over its hidden floor (floor set by the caller).
        internal static LevelEvent StandIn(scrFloor f, MainTile t)
        {
            var d = new LevelEvent(0, LevelEventType.AddObject);
            d["tag"] = Token;
            d["objectType"] = ObjectDecorationType.Floor;
            d["relativeTo"] = DecPlacementType.Tile;
            d["position"] = Vector2.zero;
            d["trackType"] = FloorDecorationType.Normal;
            d["trackAngle"] = (float)MultitrackLayout.Norm(t.Tail - t.Facing);
            d["rotation"] = (float)MultitrackLayout.Norm(t.Tail + 180);
            d["scale"] = new Vector2(100f, 100f);
            d["syncFloorDepth"] = true;
            SetColorType(d);
            string hex = "ffffff";
            try { hex = ColorUtility.ToHtmlStringRGBA(f.floorRenderer.color).ToLowerInvariant(); } catch { }
            d["trackColor"] = hex;
            d["trackStyle"] = f.initialTrackStyle;
            // A split hold's tile shows a hold arrow at the game's world angle, even where the game
            // gives the floor a speed or twirl icon instead: the stand-in marks the hold start. It keeps
            // its floor's depth (under the planets); Sapphire lifts it over the hold bars (FixStandInLayer).
            // A tile ending a hold keeps its release mark.
            bool release = !t.Hold && (f.floorIcon == FloorIcon.HoldReleaseShort || f.floorIcon == FloorIcon.HoldReleaseLong);
            if (t.Hold || release)
            {
                d["trackIcon"] = release ? (f.floorIcon == FloorIcon.HoldReleaseShort ? CustomFloorIcon.HoldReleaseShort : CustomFloorIcon.HoldReleaseLong)
                    : f.holdLength == 0 ? CustomFloorIcon.HoldArrowShort : CustomFloorIcon.HoldArrowLong;
                try
                {
                    // Mesh icons turn by -_IconAngle (UV rotation); the decoration adds its own rotation.
                    float aH = release ? f.floorRenderer.material.GetFloat("_IconAngle") : HoldIconAngle(f);
                    float rotH = f.floorRenderer.transform.eulerAngles.z * Mathf.Deg2Rad;
                    float aD = (float)d["rotation"] * Mathf.Deg2Rad - rotH + aH;
                    d["trackIconAngle"] = (float)MultitrackLayout.Norm(-aD * Mathf.Rad2Deg);
                }
                catch { }
            }
            return d;
        }

        // A hold arrow's _IconAngle as scrFloor.UpdateIconSprite sets it on a mesh floor, computed so
        // it holds where the floor shows another icon.
        internal static float HoldIconAngle(scrFloor f)
        {
            double moved = scrMisc.GetAngleMoved(f.entryangle, f.exitangle, !f.isCCW);
            return -(float)(Math.PI / 2 - f.entryangle - moved * (f.isCCW ? -1 : 1));
        }

        /* Every event and decoration onto the new floor numbers: its floor takes the old floor's
           first new floor, Tile fields go through RemapTile (a range's end takes the last). */
        private static void Remap(scnEditor ed, int[] first, int[] last, int oldLast, int newLast)
        {
            foreach (var e in ed.events) RemapOne(e, first, last, oldLast, newLast);
            foreach (var d in ed.levelData.decorations) RemapOne(d, first, last, oldLast, newLast);
        }

        private static void RemapOne(LevelEvent e, int[] first, int[] last, int oldLast, int newLast)
        {
            if (e == null) return;
            int old = e.floor;
            var data = e.Data();
            if (data != null)
            {
                var keys = new List<string>();
                foreach (var kv in data) if (kv.Value is Tuple<int, TileRelativeTo>) keys.Add(kv.Key);
                foreach (var k in keys)
                {
                    var t = (Tuple<int, TileRelativeTo>)data[k];
                    int n = MultitrackInsert.RemapTile(old, t.Item1, (int)t.Item2, k == "endTile", first, last, oldLast, newLast);
                    if (n != t.Item1) data[k] = new Tuple<int, TileRelativeTo>(n, t.Item2);
                }
            }
            if (old >= 0 && old <= oldLast) e.floor = first[old];
        }

        // ── models ─────────────────────────────────────────────────────

        // After an insert every switched-on track's beats are real presses (a hitsound the track keeps
        // plays over them); a removal forgets the insert. Rewrites every track at its host's new floor,
        // its events on the floors as they now are.
        private static void Resign(scnEditor ed, bool inserted)
        {
            foreach (var en in MultitrackWriter.FindAll(ed))
            {
                var m = en.Model;
                m.InsertSig = inserted && m.Hits ? Sig(ed, en) : "";
                MultitrackWriter.Write(ed, en.Host, m);
            }
        }

        private static List<double> HitSecs(scnEditor ed, MultitrackWriter.Entry en)
        {
            var list = new List<double>();
            var floors = ADOBase.lm.listFloors;
            if (en.Host < 0 || en.Host >= floors.Count) return list;
            var m = en.Model;
            double t0 = floors[en.Host].entryTime + m.StartBeat * 60.0 / MultitrackWriter.HostBpm(ed, en.Host);
            foreach (double b in MultitrackLayout.HitBeats(MultitrackLayout.Tiles(m))) list.Add(t0 + b * 60.0 / m.Bpm);
            return list;
        }

        // FNV-1a over the track's hit times and the marked heads' times, in ms, and its fingers.
        private static string Sig(scnEditor ed, MultitrackWriter.Entry en)
        {
            var ms = new List<long>();
            foreach (double s in HitSecs(ed, en)) ms.Add((long)Math.Round(s * 1000));
            var floors = ADOBase.lm.listFloors;
            var heads = new List<long>();
            foreach (var e in ed.events)
                if (Marker(e) != null && e.floor >= 0 && e.floor < floors.Count) heads.Add((long)Math.Round(floors[e.floor].entryTime * 1000));
            heads.Sort();
            ms.Add(-1);
            ms.AddRange(heads);
            if (en.Model.Fingers > 1) ms.Add(-en.Model.Fingers);
            uint h = 2166136261;
            foreach (long v in ms)
                for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (8 * i)); h *= 16777619; }
            return h.ToString("x8");
        }

        // ── helpers ────────────────────────────────────────────────────

        private static List<double> ToDoubles(List<float> a)
        {
            var l = new List<double>(a.Count);
            foreach (float f in a) l.Add(f);
            return l;
        }

        private static void SetAngles(LevelData ld, List<double> a)
        {
            ld.angleData.Clear();
            foreach (double v in a) ld.angleData.Add((float)v);
        }

        private static string Str(LevelEvent e, string key)
        {
            try { return e[key] as string; } catch { return null; }
        }
    }
}
