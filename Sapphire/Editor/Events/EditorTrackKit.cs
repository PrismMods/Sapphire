using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sapphire
{
    /* Technical-charting kit (experimental): one-key tile hiding and visual track-segment
       placement — the two jobs Once Forgotten, Nothing Remains does by hand hundreds of times
       (PositionTrack scale/opacity 0 on helper tiles; positionOffsets worked out elsewhere and
       noted as x/y in editor comments).

       Hidden tiles stay findable: while editing, every tile this kit hid gets a dotted ring.
       Placement is "move, then click" rather than press-and-drag, so it never competes with the
       editor's own drag-select. */
    internal static class EditorTrackKit
    {
        private static int _armSeq = -1;
        private static Vector2 _snapTiles;
        private static GameObject _root;
        private static readonly List<SpriteRenderer> _pool = new List<SpriteRenderer>();
        private static int _used;
        private static Sprite _dot;
        private static readonly HashSet<int> _hidden = new HashSet<int>();
        private static readonly HashSet<int> _midHidden = new HashSet<int>();   // every 999 and its pseudo tile; tinted while clear
        private static readonly Dictionary<scrFloor, Color> _faint = new Dictionary<scrFloor, Color>();   // tinted floor -> its own colour
        private static int _scanCd, _lastEventCount = -1;

        internal static bool Armed => _armSeq >= 0;

        private static bool Available(scnEditor ed)
            => ed != null && !ed.playMode && EditorPatterns.TabAvailable();

        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            BeginDraw();
            try
            {
                if (ed != null && ed.playMode) Probe();   // TEMP: stand-in timing probe
                else { _probeLast = null; EdProbe(); }
                if (!Available(ed)) { _armSeq = -1; Unfaint(); return; }
                if (Keybinds.Down(Bind.ExPatterns)) EditorPatterns.Toggle();
                if (Keybinds.Down(Bind.ExHideTile)) ToggleHideSelection(ed);
                if (Keybinds.Down(Bind.ExPlaceSegment)) ArmPlace(ed);
                TickHidden(ed);
                if (Armed) TickPlace(ed);
            }
            finally { EndDraw(); }
        }

        internal static void Dispose()
        {
            _armSeq = -1;
            if (_root != null) UnityEngine.Object.Destroy(_root);
            _root = null; _pool.Clear(); _used = 0;
            Unfaint();
            _hidden.Clear(); _midHidden.Clear(); _lastEventCount = -1;
        }

        // ── hide / show ─────────────────────────────────────────────────────

        // Ours = a PositionTrack that hides only its own tile. Any other PositionTrack on the
        // tile (an offset, a scale) is the charter's and is left alone.
        private static bool IsHideEvent(ADOFAI.LevelEvent e)
        {
            if (e == null || e.eventType != ADOFAI.LevelEventType.PositionTrack) return false;
            try
            {
                bool off = e.disabled != null && e.disabled.TryGetValue("opacity", out bool d) && d;
                return !off && Convert.ToBoolean(e["justThisTile"]) && Convert.ToDouble(e["opacity"]) <= 0.0;
            }
            catch { return false; }
        }

        internal static void ToggleHideSelection(scnEditor ed)
        {
            var seqs = new List<int>();
            try { foreach (var f in ed.selectedFloors) if (f != null) seqs.Add(f.seqID); } catch { }
            if (seqs.Count == 0) { Notify(ed, Loc.T("Nothing selected")); return; }
            ToggleHide(ed, seqs);
        }

        // The midspins among these tiles: the picks' menu passes the picks, the others the
        // selection (a right-clicked tile is selected first).
        internal static List<int> Midspins(IEnumerable<int> seqs)
        {
            var l = new List<int>();
            try
            {
                var floors = ADOBase.lm.listFloors;
                foreach (int s in seqs) if (s >= 0 && s < floors.Count && floors[s].midSpin) l.Add(s);
            }
            catch { }
            return l;
        }

        private static bool IsHidden(scnEditor ed, int seq) => ed.events.Exists(e => e != null && e.floor == seq && IsHideEvent(e));

        private static void ToggleHide(scnEditor ed, List<int> seqs)
        {
            // One direction for the whole set: if the first tile is hidden, show them all.
            bool show = IsHidden(ed, seqs[0]);
            using (new SaveStateScope(ed))
            {
                var set = new HashSet<int>(seqs);
                ed.events.RemoveAll(e => e != null && set.Contains(e.floor) && IsHideEvent(e));
                if (!show)
                    foreach (int s in seqs)
                    {
                        var e = new ADOFAI.LevelEvent(s, ADOFAI.LevelEventType.PositionTrack);
                        EditorQuickChart.SetNum(e, "opacity", 0); EditorQuickChart.Enable(e, "opacity");
                        try { e["justThisTile"] = true; } catch { }
                        ed.events.Add(e);
                    }
                try { ed.ApplyEventsToFloors(); } catch { }
                try { ed.RemakePath(true, true); } catch { }
            }
            _lastEventCount = -1;
            Notify(ed, string.Format(show ? Loc.T("Showed {0} tiles") : Loc.T("Hid {0} tiles"), seqs.Count));
        }

        // Rescan on a cadence or when the event count moves; drawing is per frame (cheap: only
        // tiles inside the camera view get a ring).
        private static void TickHidden(scnEditor ed)
        {
            int count = ed.events.Count;
            if (--_scanCd <= 0 || count != _lastEventCount)
            {
                _scanCd = 30; _lastEventCount = count;
                _hidden.Clear(); _midHidden.Clear();
                foreach (var e in ed.events) if (IsHideEvent(e)) _hidden.Add(e.floor);
                // Sapphire's hidden midspins and the level's own (chord charts clear them with their
                // own ColorTrack) alike: every 999 and a chord's ~0° pseudo tile before it. Faint
                // tints only those the editor draws clear.
                var fl = ADOBase.lm.listFloors;
                for (int k = 1; k < fl.Count; k++)
                {
                    if (fl[k] == null || !fl[k].midSpin) continue;
                    _midHidden.Add(k);
                    if (k >= 2 && fl[k - 1] != null && !fl[k - 1].midSpin && fl[k - 1].angleLength < PseudoMax) _midHidden.Add(k - 1);
                }
            }
            var floors = ADOBase.lm.listFloors;
            Faint(ed, floors);
            if (_hidden.Count == 0) return;
            var view = ViewRect(ed);
            float r = Tile() * 0.42f;
            int drawn = 0;
            var col = new Color(1f, 1f, 1f, 0.55f);
            foreach (int s in _hidden)
            {
                if (s < 0 || s >= floors.Count || floors[s] == null) continue;
                Vector2 p = floors[s].transform.position;
                if (!view.Contains(p)) continue;
                Ring(p, r, col);
                if (++drawn >= 300) break;   // ponytail: cap rings; cull smarter if dense hide sections need all of them
            }
        }

        /* Hidden midspins (Sapphire's or the level's own) show while editing in the UI accent colour (the track colour over a tile of
           the same colour can't be told apart): their floors' renderers only, never the level.
           The clear ColorTrack is the game's colour; a floor still clear gets the tint, every frame
           (the editor recolours floors on rebuild, select and deselect), is drawn over every
           floor (MakeLevel orders floor i (100 + count - i) * 5, earlier on top, so a split hold's
           midspins sit under its head) and at full size (ApplyEventsToFloors gives a floor its
           PositionTrack scale in the editor too, and hidden 999s carry scale 0). Leaving edit mode
           puts back the colours still ours, the order and the scale; play also recolours every floor at its start (scnGame.PrepVfx ->
           ffxChangeTrack.PrepFloor). */
        // The 999 near solid; a chord's pseudo tile lighter, since it lies over the next tile. The
        // alphas also tell our tint from the game's own colours (0 or 1).
        private const float FaintA = 0.45f, MidA = 0.6f;   // see-through; the 999 a little stronger than its pseudo tile
        private static bool OurTint(Color c) => Mathf.Abs(c.a - FaintA) < 0.005f || Mathf.Abs(c.a - MidA) < 0.005f;

        private static int TopOrder(int count) => (100 + count) * 5 + 5;

        // A lifted floor back to MakeLevel's order and the level's scale.
        private static void Lower(scrFloor f, int count)
        {
            if (f == null || f.floorRenderer == null) return;
            if (f.floorRenderer.sortingOrder >= TopOrder(count) - 4) f.SetSortingOrder((100 + count - f.seqID) * 5);
            f.transform.localScale = f.startScale;
        }

        private static void Faint(scnEditor ed, List<scrFloor> floors)
        {
            int top = TopOrder(floors.Count);
            var keep = new HashSet<scrFloor>();
            foreach (int s in _midHidden)
            {
                if (s < 0 || s >= floors.Count || floors[s] == null || floors[s].floorRenderer == null) continue;
                var f = floors[s];
                keep.Add(f);
                Color tint = UI.Theme.Accent; tint.a = f.midSpin ? MidA : FaintA;
                Color c = f.floorRenderer.color;
                if (c != tint)
                {
                    bool ours = _faint.ContainsKey(f) && OurTint(c);   // an older accent colour
                    if (!ours && c.a > 0.01f)   // the game shows it (selected, or recoloured)
                    {
                        if (_faint.Remove(f)) Lower(f, floors.Count);
                        continue;
                    }
                    if (!ours) _faint[f] = c;
                    f.floorRenderer.color = tint;
                }
                if (f.floorRenderer.sortingOrder != top) f.SetSortingOrder(top);   // again after a rebuild
                if (f.transform.localScale.x < 0.99f) f.transform.localScale = new Vector3(1f, 1f, 0f);
            }
            if (_faint.Count > keep.Count) Unfaint(keep);
        }

        // Every tint not in keep goes back, if the floor still shows it.
        private static void Unfaint(HashSet<scrFloor> keep = null)
        {
            if (_faint.Count == 0) return;
            foreach (var kv in new List<KeyValuePair<scrFloor, Color>>(_faint))
            {
                if (keep != null && keep.Contains(kv.Key)) continue;
                _faint.Remove(kv.Key);
                try
                {
                    var r = kv.Key != null ? kv.Key.floorRenderer : null;
                    if (r != null && OurTint(r.color)) r.color = kv.Value;
                    Lower(kv.Key, ADOBase.lm.listFloors.Count);
                }
                catch { }
            }
        }

        // ── hide / show midspins (chords) ───────────────────────────────────

        /* "As if the midspin was never there", in play too: the TUF chord hide. A clear
           just-this-tile ColorTrack on the 999 and, when the tile before it is the chord's pseudo
           tile (a near-zero turn), on that too; PositionTrack scale 0 on the 999 (not beside a hold
           tile, see BarEnd); and the icons
           hidden from the first of them to the 999, the level's Hide state put back on the next
           tile (a Hide carries forward). A 999 exits back along its own entry, so it sits on the
           tile before the pseudo tile and the pseudo tile sits where the next one does: with both
           gone the track reads as if neither were there. Opacity alone isn't enough: the track's
           appear animation sets it again in play. A comment on the 999 records what was added, so
           Show takes back exactly that. */
        private const string MidPrefix = "#sapphire-hidemid";
        private const string Clear = "00000000", MidMark = "00000002";   // MidMark: the ColorTrack's secondary colour
        private const double PseudoMax = 5.0 * Math.PI / 180.0;          // a chord's pseudo tile turns ~0.5–1°

        private static bool IsMidMarker(ADOFAI.LevelEvent e)
            => e != null && e.eventType == ADOFAI.LevelEventType.EditorComment && Str(e, "comment").StartsWith(MidPrefix, StringComparison.Ordinal);

        private static ADOFAI.LevelEvent MidMarker(scnEditor ed, int seq) => ed.events.Find(e => e != null && e.floor == seq && IsMidMarker(e));

        internal static bool IsMidspinHidden(scnEditor ed, int seq) => MidMarker(ed, seq) != null;

        // One direction for the whole set, from the first midspin; one undo step.
        internal static void ToggleHideMidspins(scnEditor ed, List<int> mids)
        {
            if (mids.Count == 0) return;
            mids = new List<int>(new SortedSet<int>(mids));
            bool show = IsMidspinHidden(ed, mids[0]);
            int n = 0;
            using (new SaveStateScope(ed))
            {
                var set = new HashSet<int>(mids);
                foreach (int m in mids) if (show ? ShowMidspin(ed, m) : HideMidspin(ed, m, set)) n++;
                try { Dress(ed); } catch (Exception ex) { SapphireLog.Log("Hide midspins: dress failed: " + ex); }
                try { ed.ApplyEventsToFloors(); } catch { }
                try { ed.RemakePath(true, true); } catch { }
            }
            _lastEventCount = -1;
            Notify(ed, string.Format(show ? Loc.T("Showed {0} midspins") : Loc.T("Hid {0} midspins"), n));
        }

        private static bool HideMidspin(scnEditor ed, int m, HashSet<int> hiding)
        {
            var floors = ADOBase.lm.listFloors;
            if (m < 1 || m >= floors.Count || !floors[m].midSpin || IsMidspinHidden(ed, m)) return false;
            int p = m - 1;
            bool pseudo = p >= 1 && !floors[p].midSpin && floors[p].angleLength < PseudoMax;
            int first = pseudo ? p : m, next = m + 1;
            // The level's Hide state where the icons go off and where they come back, read first.
            var wasFirst = MultitrackMove.HideAt(ed, first);
            var wasNext = MultitrackMove.HideAt(ed, next);
            var sb = new System.Text.StringBuilder(MidPrefix);
            if (pseudo) sb.Append(" p=1");
            for (int f = first; f <= m; f++)
            {
                var c = new ADOFAI.LevelEvent(f, ADOFAI.LevelEventType.ColorTrack);
                c["trackColorType"] = TrackColorType.Single;
                c["trackColor"] = Clear;
                c["secondaryTrackColor"] = MidMark;
                c["trackGlowIntensity"] = 0f;
                c["justThisTile"] = true;
                ed.events.Add(c);
            }
            if (BarEnd(floors, m)) sb.Append(" keep=1");
            else
            {
                var s = new ADOFAI.LevelEvent(m, ADOFAI.LevelEventType.PositionTrack);
                EditorQuickChart.SetNum(s, "scale", 0); EditorQuickChart.Enable(s, "scale");
                try { s["justThisTile"] = true; } catch { }
                ed.events.Add(s);
            }
            var own = MultitrackMove.FirstHide(ed, first);
            if (own != null) { sb.Append(" own=").Append(own.GetBool("hideTileIcon") ? 1 : 0); own["hideTileIcon"] = true; }
            else ed.events.Add(MultitrackMove.HideEvent(first, MultitrackMove.Judge(wasFirst), true));
            // Not when the next tile is hidden in this pass too (as a 999, or the pseudo tile of one).
            bool nextHidden = hiding.Contains(next) || (hiding.Contains(next + 1) && next < floors.Count && floors[next].angleLength < PseudoMax);
            if (next < floors.Count && !nextHidden && MultitrackMove.FirstHide(ed, next) == null)
            {
                ed.events.Add(MultitrackMove.HideEvent(next, MultitrackMove.Judge(wasNext), wasNext != null && wasNext.GetBool("hideTileIcon")));
                sb.Append(" back=1");
            }
            var mark = new ADOFAI.LevelEvent(m, ADOFAI.LevelEventType.EditorComment);
            mark["comment"] = sb.ToString();
            ed.events.Add(mark);
            return true;
        }

        private static bool ShowMidspin(scnEditor ed, int m)
        {
            var mk = MidMarker(ed, m);
            if (mk == null) return false;
            string c = Str(mk, "comment");
            int first = c.Contains(" p=1") ? m - 1 : m;
            var drop = new HashSet<ADOFAI.LevelEvent> { mk };
            ADOFAI.LevelEvent scale = null;
            foreach (var e in ed.events)
            {
                if (e == null || e.floor < first || e.floor > m) continue;
                if (e.eventType == ADOFAI.LevelEventType.ColorTrack && Str(e, "secondaryTrackColor") == MidMark && Str(e, "trackColor") == Clear) drop.Add(e);
                else if (e.floor == m && e.eventType == ADOFAI.LevelEventType.PositionTrack && IsScaleZero(e)) scale = e;   // the last one: ours
            }
            if (scale != null && !c.Contains(" keep=1")) drop.Add(scale);
            var own = MultitrackMove.FirstHide(ed, first);
            if (c.Contains(" own=0")) { if (own != null) own["hideTileIcon"] = false; }
            else if (!c.Contains(" own=1") && own != null) drop.Add(own);
            if (c.Contains(" back=1")) { var b = MultitrackMove.FirstHide(ed, m + 1); if (b != null) drop.Add(b); }
            ed.events.RemoveAll(e => drop.Contains(e));
            return true;
        }

        /* The tiles around hidden midspins. A plain 999 (no pseudo tile) sends the next tile back
           onto the one before it, so both stack there with their own turns (the notch and bump the
           midspin leaves), and a Twirl on a hidden tile loses its icon. A stand-in floor decoration
           (the insert writer's, with the track's appear/disappear moves) redraws each stack from its
           first tile's entry to its last one's exit over the real tiles, hidden like the 999 (clear
           ColorTrack and PositionTrack scale 0, just this tile). After a chord whose hidden tiles
           twirl, the next tile gets one too, so the swirl shows where the spin turns. A stand-in
           shows the swirl when the twirls it stands for don't cancel. Rebuilt whole on every
           hide/show, from the 999s' markers. */
        private const string PieceMark = "00000003", DressTag = "sapHideMid";

        private static void Dress(scnEditor ed)
        {
            var floors = ADOBase.lm.listFloors;
            var pieces = new HashSet<int>();
            foreach (var e in ed.events)
                if (e != null && e.eventType == ADOFAI.LevelEventType.ColorTrack && Str(e, "secondaryTrackColor") == PieceMark) pieces.Add(e.floor);
            ed.events.RemoveAll(e => e != null && (
                (e.eventType == ADOFAI.LevelEventType.ColorTrack && Str(e, "secondaryTrackColor") == PieceMark)
                || (e.eventType == ADOFAI.LevelEventType.PositionTrack && pieces.Contains(e.floor) && IsScaleZero(e))
                || (e.eventType == ADOFAI.LevelEventType.MoveDecorations && Str(e, "tag").StartsWith(DressTag, StringComparison.Ordinal))));
            var old = ed.levelData.decorations.FindAll(d => d != null && MultitrackLayout.HasToken(Str(d, "tag"), DressTag));
            bool sel = false;
            for (int i = old.Count - 1; i >= 0; i--) sel |= MultitrackWriter.RemoveDecoration(ed, old[i]);
            if (old.Count > 0) MultitrackWriter.AfterRemovals(ed, sel);
            ed.ApplyEventsToFloors();   // colours and spins without the old dressing

            var spans = new List<int[]>();   // first and last tile of a stack (every other floor)
            var carry = new HashSet<int>();  // tiles after a 999 whose hidden tiles twirl an odd number of times
            var marks = new SortedDictionary<int, bool>();   // 999 -> has a pseudo tile
            foreach (var e in ed.events) if (IsMidMarker(e)) marks[e.floor] = Str(e, "comment").Contains(" p=1");
            foreach (var kv in marks)
            {
                int m = kv.Key;
                if (m < 1 || m + 1 >= floors.Count || !floors[m].midSpin || floors[m + 1].midSpin) continue;
                if ((Twirls(ed, m) + (kv.Value ? Twirls(ed, m - 1) : 0)) % 2 == 1) carry.Add(m + 1);
                if (kv.Value || floors[m - 1].midSpin) continue;
                if (spans.Count > 0 && spans[spans.Count - 1][1] == m - 1) spans[spans.Count - 1][1] = m + 1;
                else spans.Add(new[] { m - 1, m + 1 });
            }
            foreach (int k in carry)
                if (!spans.Exists(s => k >= s[0] && k <= s[1] && (k - s[0]) % 2 == 0)) spans.Add(new[] { k, k });
            if (spans.Count == 0) return;

            var main = MultitrackInsertWriter.MainTiles(ed.levelData, floors);
            var secs = main.ConvertAll(t => t.Sec);
            var same = new int[floors.Count];
            for (int i = 0; i < same.Length; i++) same[i] = i;
            float ts = 1.5f;
            try { ts = scrController.instance.tileSize; } catch { }
            foreach (var s in spans)
            {
                int h = s[0], l = s[1];
                if (l + 1 >= floors.Count) continue;
                int tw = 0;
                for (int k = h; k <= l; k += 2)
                {
                    tw += Twirls(ed, k) + (carry.Contains(k) ? 1 : 0);
                    var c = new ADOFAI.LevelEvent(k, ADOFAI.LevelEventType.ColorTrack);
                    c["trackColorType"] = TrackColorType.Single;
                    c["trackColor"] = Clear;
                    c["secondaryTrackColor"] = PieceMark;
                    c["trackGlowIntensity"] = 0f;
                    c["justThisTile"] = true;
                    ed.events.Add(c);
                    if (BarEnd(floors, k)) continue;
                    var z = new ADOFAI.LevelEvent(k, ADOFAI.LevelEventType.PositionTrack);
                    EditorQuickChart.SetNum(z, "scale", 0); EditorQuickChart.Enable(z, "scale");
                    try { z["justThisTile"] = true; } catch { }
                    ed.events.Add(z);
                }
                scrFloor fh = floors[h], fl = floors[l];
                var d = MultitrackInsertWriter.StandIn(fh, new MainTile { Tail = main[h].Tail, Facing = MultitrackLayout.Norm(90 - fl.exitangle * Mathf.Rad2Deg) });
                bool picked = false;
                try { picked = ed.selectedFloors.Contains(fh); } catch { }
                if (picked) d["trackColor"] = ColorUtility.ToHtmlStringRGBA(fh.floorRenderer.deselectedColor).ToLowerInvariant();
                if (tw % 2 == 1)
                {
                    // The game's own swirl: red under half a turn, mirrored on a counter-clockwise tile.
                    double moved = scrMisc.GetAngleMoved((float)fh.entryangle, (float)fl.exitangle, !fl.isCCW);
                    if (Math.Abs(moved) <= 1e-6) moved = 2 * Math.PI;
                    d["trackIcon"] = CustomFloorIcon.Swirl;
                    d["trackRedSwirl"] = moved < 3.14159179;
                    d["trackIconFlipped"] = fl.isCCW;
                }
                string id = DressTag + h;
                d.floor = h;
                d["tag"] = DressTag + " " + id;
                Vector2 at = fh.transform.position;
                double[] prev = h > 0 ? MultitrackInsertWriter.V(((Vector2)floors[h - 1].transform.position - at) / ts) : null;
                double[] next = MultitrackInsertWriter.V(((Vector2)floors[l + 1].transform.position - at) / ts);
                foreach (var a in MultitrackLayout.StandInMoves(MultitrackBake.MainAnim(ed, h), prev, next, new double[] { 0, 0 },
                             main[h].Sec, main[l + 1].Sec, main[h].Spb, h + 1))
                    ed.events.Add(MultitrackInsertWriter.Animate(id, a, secs, main, same));
                ed.AddDecoration(d, -1);
            }
        }

        // TEMP probe: in the editor, the first frames after the stand-ins are (re)built: does a fresh
        // floor's material _Alpha lag its opacity (the deco menu snapshots it then and keeps it)?
        private static int _edSig, _edFrames;
        private static void EdProbe()
        {
            try
            {
                var mgr = scrDecorationManager.instance;
                List<scrDecoration> list;
                if (mgr == null || mgr.taggedDecorations == null || !mgr.taggedDecorations.TryGetValue(DressTag, out list) || list.Count == 0) return;
                int sig = list.Count;
                foreach (var d in list) if (d != null) sig = sig * 31 + d.GetInstanceID();
                if (sig != _edSig) { _edSig = sig; _edFrames = 4; }
                if (_edFrames <= 0) return;
                _edFrames--;
                var sb = new System.Text.StringBuilder("[edprobe] f=").Append(Time.frameCount);
                foreach (var d in list)
                {
                    var od = d as scrObjectDecoration;
                    if (od == null || od.floor == null) continue;
                    var m = od.floor.floorRenderer.material;
                    sb.Append(" | ").Append(d.parentFloorNum).Append(" op=").Append(od.floor.opacity.ToString("0.00"))
                      .Append(" a=").Append(m != null ? m.GetFloat(scrFloor.ShaderProperty_Alpha).ToString("0.00") : "-")
                      .Append(od.floor.isFading ? " fading" : "");
                }
                SapphireLog.Log(sb.ToString());
            }
            catch (Exception ex) { _edFrames = 0; SapphireLog.Log("[edprobe] " + ex.Message); }
        }

        // TEMP probe: in play, near the stand-ins, every change of a stand-in's or its real tile's opacity.
        private static string _probeLast;
        private static void Probe()
        {
            try
            {
                var mgr = scrDecorationManager.instance;
                List<scrDecoration> list;
                if (mgr == null || !mgr.taggedDecorations.TryGetValue(DressTag, out list) || list.Count == 0) return;
                int cur = scrController.instance.currentSeqID, lo = int.MaxValue, hi = -1;
                foreach (var d in list) { lo = Math.Min(lo, d.parentFloorNum); hi = Math.Max(hi, d.parentFloorNum); }
                if (cur < lo - 40 || cur > hi + 10) return;
                var floors = ADOBase.lm.listFloors;
                var sb = new System.Text.StringBuilder();
                foreach (var d in list)
                {
                    var od = d as scrObjectDecoration;
                    int n = d.parentFloorNum;
                    sb.Append(" | ").Append(n).Append(' ').Append((od != null && od.floor != null ? od.floor.opacity : d.opacity).ToString("0.00"));
                    if (n >= 0 && n < floors.Count) sb.Append(" real ").Append(floors[n].opacity.ToString("0.00"));
                }
                string st = sb.ToString();
                if (st == _probeLast) return;
                _probeLast = st;
                SapphireLog.Log("[probe] t=" + scrConductor.instance.songposition_minusi.ToString("0.000") + " cur=" + cur + st);
            }
            catch (Exception ex) { SapphireLog.Log("[probe] " + ex.Message); }
        }

        // A hidden midspin's stand-in (the decoration menu's folder).
        internal static bool Owns(string tag) => MultitrackLayout.HasToken(tag, DressTag);

        private static int Twirls(scnEditor ed, int floor)
        {
            int n = 0;
            foreach (var e in ed.events) if (e != null && e.floor == floor && e.eventType == ADOFAI.LevelEventType.Twirl) n++;
            return n;
        }

        // A hold bar takes its width at each end from the floors before and after its hold tile
        // (scrHoldRenderer _StartWidth/_EndWidth = their scale): those keep their scale, clear hides them.
        private static bool BarEnd(List<scrFloor> f, int k)
        {
            for (int i = k - 1; i <= k + 1; i += 2)
                if (i >= 0 && i < f.Count && f[i] != null && !f[i].midSpin && f[i].holdLength > -1) return true;
            return false;
        }

        private static bool IsScaleZero(ADOFAI.LevelEvent e)
        {
            try
            {
                bool off = e.disabled != null && e.disabled.TryGetValue("scale", out bool d) && d;
                return !off && Convert.ToBoolean(e["justThisTile"]) && Convert.ToDouble(e["scale"]) <= 0.0;
            }
            catch { return false; }
        }

        private static string Str(ADOFAI.LevelEvent e, string key)
        {
            try { return e[key] as string ?? ""; } catch { return ""; }
        }

        // ── place track segment ─────────────────────────────────────────────

        internal static void ArmPlace(scnEditor ed)
        {
            if (!UI.PanelKit.SelectionRange(out int seq, out _)) { Notify(ed, Loc.T("Nothing selected")); return; }
            if (seq <= 0) { Notify(ed, Loc.T("The first tile cannot move")); return; }
            _armSeq = seq;
            Notify(ed, Loc.T("Move to place the segment, click to drop · Esc cancels · Alt = no snap"));
        }

        private static void TickPlace(scnEditor ed)
        {
            var floors = ADOBase.lm.listFloors;
            if (_armSeq >= floors.Count || floors[_armSeq] == null || Input.GetKeyDown(KeyCode.Escape)) { _armSeq = -1; return; }
            float tile = Tile();
            Vector2 anchor = floors[_armSeq].transform.position;
            Vector2 d = (MouseWorld(ed) - anchor) / tile;
            _snapTiles = Keybinds.AltHeld ? d : new Vector2(Mathf.Round(d.x * 2f) / 2f, Mathf.Round(d.y * 2f) / 2f);
            Vector2 shift = _snapTiles * tile;

            // Ghost of the segment: the next tiles, shifted as they will be.
            var col = new Color(Sapphire.UI.Theme.Accent.r, Sapphire.UI.Theme.Accent.g, Sapphire.UI.Theme.Accent.b, 0.85f);
            for (int i = _armSeq; i < floors.Count && i < _armSeq + 128; i++)
                if (floors[i] != null) Dot((Vector2)floors[i].transform.position + shift, 0.22f, col);
            Ring(anchor + shift, tile * 0.45f, col);

            if (Input.GetMouseButtonDown(0) && !OverUi()) Commit(ed);
        }

        // An existing segment offset on this tile is extended, not stacked on.
        private static void Commit(scnEditor ed)
        {
            int seq = _armSeq;
            _armSeq = -1;
            if (_snapTiles.sqrMagnitude < 1e-6f) return;
            using (new SaveStateScope(ed))
            {
                ADOFAI.LevelEvent existing = null;
                foreach (var e in ed.events)
                    if (e != null && e.floor == seq && e.eventType == ADOFAI.LevelEventType.PositionTrack && !IsHideEvent(e)
                        && !(e.disabled != null && e.disabled.TryGetValue("positionOffset", out bool off) && off))
                    { existing = e; break; }
                if (existing != null)
                {
                    Vector2 cur = Vector2.zero;
                    try { cur = (Vector2)existing["positionOffset"]; } catch { }
                    existing["positionOffset"] = new Vector2(cur.x + _snapTiles.x, cur.y + _snapTiles.y);
                    try { ed.ApplyEventsToFloors(); } catch { }
                    try { ed.RemakePath(true, true); } catch { }
                }
                else
                {
                    EditorQuickChart.AddPositionTrack(ed, seq, _snapTiles.x, _snapTiles.y);
                    try { ed.ApplyEventsToFloors(); } catch { }
                    try { ed.RemakePath(true, true); } catch { }
                }
            }
            Notify(ed, string.Format(Loc.T("Segment moved by {0}, {1} tiles"), _snapTiles.x.ToString("0.##"), _snapTiles.y.ToString("0.##")));
        }

        // ── helpers ─────────────────────────────────────────────────────────

        private static float Tile()
        {
            try { return scrController.instance.tileSize; } catch { return 1.5f; }
        }

        private static Camera Cam(scnEditor ed)
        {
            Camera c = null;
            try { c = ed.camera; } catch { }
            return c != null ? c : Camera.main;
        }

        private static Vector2 MouseWorld(scnEditor ed)
        {
            var c = Cam(ed);
            return c != null ? (Vector2)c.ScreenToWorldPoint(Input.mousePosition) : Vector2.zero;
        }

        private static Rect ViewRect(scnEditor ed)
        {
            var c = Cam(ed);
            if (c == null) return new Rect(-1e6f, -1e6f, 2e6f, 2e6f);
            float h = c.orthographicSize, w = h * c.aspect;
            Vector2 p = c.transform.position;
            return new Rect(p.x - w - 2f, p.y - h - 2f, (w + 2f) * 2f, (h + 2f) * 2f);
        }

        private static bool OverUi()
        {
            try
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                return es != null && es.IsPointerOverGameObject();
            }
            catch { return false; }
        }

        private static void Notify(scnEditor ed, string msg)
        {
            try { ed.ShowNotification(msg); } catch { }
        }

        // Pooled sprite dots — the one world primitive proven to render in this build (see
        // EditorCameraPath: LineRenderers and stretched bars do not).
        private static void BeginDraw() { _used = 0; }

        private static void EndDraw()
        {
            for (int i = _used; i < _pool.Count; i++)
                if (_pool[i] != null && _pool[i].gameObject.activeSelf) _pool[i].gameObject.SetActive(false);
        }

        private static void Ring(Vector2 c, float r, Color col)
        {
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                Dot(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r, 0.12f, col);
            }
        }

        private static void Dot(Vector2 p, float scale, Color col)
        {
            if (_root == null) { _root = new GameObject("SapphireTrackKit"); UnityEngine.Object.DontDestroyOnLoad(_root); }
            SpriteRenderer sr;
            if (_used < _pool.Count && _pool[_used] != null) sr = _pool[_used];
            else
            {
                var go = new GameObject("Dot");
                go.transform.SetParent(_root.transform, false);
                sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = DotSprite();
                sr.sortingOrder = 32001;
                if (_used < _pool.Count) _pool[_used] = sr; else _pool.Add(sr);
            }
            _used++;
            if (!sr.gameObject.activeSelf) sr.gameObject.SetActive(true);
            var t = sr.transform;
            t.position = new Vector3(p.x, p.y, 0f);
            t.localScale = Vector3.one * scale;
            if (sr.color != col) sr.color = col;
        }

        private static Sprite DotSprite()
        {
            if (_dot != null) return _dot;
            const int S = 32;
            var tex = new Texture2D(S, S, TextureFormat.ARGB32, false);
            float rad = S * 0.5f - 1f, cx = S * 0.5f - 0.5f;
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cx) * (y - cx));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(rad - d)));
                }
            tex.Apply();
            _dot = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
            return _dot;
        }
    }
}
