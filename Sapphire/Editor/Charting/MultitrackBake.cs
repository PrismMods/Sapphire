using System;
using System.Collections.Generic;
using ADOFAI;
using DG.Tweening;
using UnityEngine;

namespace Sapphire
{
    internal sealed class BakeReport
    {
        public int Converted, PlayerCamera, Skipped, Holds, FreeRoam;
        internal bool Worth => PlayerCamera + Skipped + Holds + FreeRoam > 0;
        internal string Text() => string.Format(
            Loc.T("Baked {0} events · player camera {1} · skipped {2} · holds {3} · free roam {4}"),
            Converted, PlayerCamera, Skipped, Holds, FreeRoam);
    }

    /* The multitrack's own events (edited while swapped in, kept as JSON in the model) turned into
       what the main level can show: tile moves become MoveDecorations on the fake tiles, screen
       events go to the host with their time converted, decorations made in the swap are placed
       relative to the host. Everything written carries eventTag smt{Id} (decorations the token
       smt{Id}x), so every Write replaces the previous bake. Times: an angleOffset counts its own
       floor's beats; it becomes fake beats from tile 0, then a host angle offset. */
    internal static class MultitrackBake
    {
        // Already in the captured floors, or nothing to draw.
        private static readonly HashSet<LevelEventType> Layout = new HashSet<LevelEventType>
        {
            LevelEventType.Twirl, LevelEventType.SetSpeed, LevelEventType.Pause, LevelEventType.PositionTrack,
            LevelEventType.EditorComment, LevelEventType.Bookmark,
        };

        // Timed only by their floor (no tile they point at), so they can sit on any floor at the same
        // time. A camera move relative to its tile and other kinds stay on the host.
        internal static bool TimeOnly(LevelEvent e)
        {
            if (!ToHost.Contains(e.eventType) || !e.HasKey("angleOffset")) return false;
            return e.eventType != LevelEventType.MoveCamera || !(On(e, "relativeTo") && e["relativeTo"] is CamMovementType cm && cm == CamMovementType.Tile);
        }

        private static readonly HashSet<LevelEventType> ToHost = new HashSet<LevelEventType>
        {
            LevelEventType.MoveCamera, LevelEventType.Flash, LevelEventType.SetFilter, LevelEventType.SetFilterAdvanced,
            LevelEventType.Bloom, LevelEventType.ShakeScreen, LevelEventType.HallOfMirrors, LevelEventType.ScreenTile,
            LevelEventType.ScreenScroll, LevelEventType.CustomBackground, LevelEventType.PlaySound, LevelEventType.SetText,
            LevelEventType.MoveDecorations,
        };

        // Layout events beyond what the palette's own layout can redo: the track needs a swap to re-time.
        internal static bool LocksTiming(LevelEventType t) =>
            t == LevelEventType.SetSpeed || t == LevelEventType.Pause || t == LevelEventType.Hold
            || t == LevelEventType.PositionTrack || t == LevelEventType.FreeRoam || t == LevelEventType.MultiPlanet;

        internal static string Marker(MultitrackModel m) => m.Tag + "x";

        internal static List<LevelEvent> Decode(string json)
        {
            var list = new List<LevelEvent>();
            if (string.IsNullOrEmpty(json)) return list;
            if (!(GDMiniJSON.Json.Deserialize(json) is List<object> arr)) return list;
            foreach (var o in arr)
            {
                if (!(o is Dictionary<string, object> d)) continue;
                try { list.Add(new LevelEvent(d)); }
                catch (Exception ex) { SapphireLog.Log("Multitrack: event skipped: " + ex.Message); }
            }
            return list;
        }

        internal static string Encode(IEnumerable<LevelEvent> evs)
        {
            var arr = new List<object>();
            foreach (var e in evs) if (e != null) arr.Add(GameCompat.EncodeEvent(e));
            return arr.Count == 0 ? "" : GDMiniJSON.Json.Serialize(arr);
        }

        internal static BakeReport ConvertEvents(scnEditor ed, int host, MultitrackModel m, FakeTile[] t)
        {
            var r = new BakeReport();
            var decos = new List<LevelEvent>();
            if (t.Length == 0) return r;
            foreach (var e in Decode(m.EventsJson))
            {
                var type = e.eventType;
                try
                {
                    if (e.IsDecoration) { decos.Add(Decoration(e, host, m, t)); r.Converted++; }
                    else if (Layout.Contains(type)) { }
                    else if (type == LevelEventType.Hold) r.Holds++;
                    else if (type == LevelEventType.FreeRoam || type == LevelEventType.FreeRoamTwirl
                             || type == LevelEventType.FreeRoamRemove || type == LevelEventType.FreeRoamWarning) r.FreeRoam++;
                    else if (type == LevelEventType.ColorTrack && e.floor == 0) r.Converted++; // the track colour (Capture)
                    else if (type == LevelEventType.MoveTrack) { ed.events.Add(MoveTrack(e, host, m, t)); r.Converted++; }
                    else if (type == LevelEventType.AnimateTrack && m.Mimic) r.Converted++;   // TileAnims
                    else if (ToHost.Contains(type)) { ed.events.Add(Copied(e, host, m, t, r)); r.Converted++; }
                    else r.Skipped++;
                }
                catch (Exception ex) { r.Skipped++; SapphireLog.Log("Multitrack: bake skipped " + type + ": " + ex.Message); }
            }
            SyncDecorations(ed, m, decos);
            return r;
        }

        /* The game's tile animation per fake tile: the main track's at the host (its level settings,
           then each AnimateTrack up to the host), then the track's own AnimateTrack from its tile on. */
        internal static TileAnim[] TileAnims(scnEditor ed, int host, MultitrackModel m, FakeTile[] t)
        {
            var cur = MainAnim(ed, host);
            var own = Decode(m.EventsJson).FindAll(e => e.eventType == LevelEventType.AnimateTrack);
            own.Sort((x, y) => x.floor.CompareTo(y.floor));
            var r = new TileAnim[t.Length];
            double last = cur.Bpm;
            for (int i = 0, k = 0; i < t.Length; i++)
            {
                while (k < own.Count && own[k].floor <= i)
                {
                    double sp = t[K(t, own[k].floor)].Speed;
                    Animate(ref cur, own[k++], ref last, m.Bpm * (sp > 0 ? sp : 1));
                }
                r[i] = cur;
            }
            return r;
        }

        internal static TileAnim MainAnim(scnEditor ed, int host)
        {
            var ld = ed.levelData;
            var cur = new TileAnim { In = (int)ld.trackAnimation, Out = (int)ld.trackDisappearAnimation,
                                     Ahead = ld.trackBeatsAhead, Behind = ld.trackBeatsBehind, Bpm = ld.bpm };
            var main = ed.events.FindAll(e => e != null && e.eventType == LevelEventType.AnimateTrack && e.floor <= host);
            main.Sort((x, y) => x.floor.CompareTo(y.floor));
            var fl = ADOBase.lm.listFloors;
            double last = ld.bpm;
            foreach (var e in main)
            {
                float sp = e.floor < fl.Count ? fl[e.floor].speed : 1f;
                Animate(ref cur, e, ref last, ld.bpm * (sp > 0 ? sp : 1));
            }
            return cur;
        }

        /* scnGame.ApplyEventsToFloors: each half only when its type is on. Ahead and Behind count beats
           of the tempo at this event's floor, or (appear half off) at the AnimateTrack before it.
           last: that tempo so far, moved on to bpm (this floor's) either way. */
        private static void Animate(ref TileAnim a, LevelEvent e, ref double last, double bpm)
        {
            bool off;
            double prev = last;
            last = bpm;
            try
            {
                bool appear = !(e.disabled != null && e.disabled.TryGetValue("trackAnimation", out off) && off);
                a.Bpm = appear ? bpm : prev;
                if (appear)
                { a.In = Convert.ToInt32(e["trackAnimation"]); a.Ahead = e.GetFloat("beatsAhead"); }
                if (!(e.disabled != null && e.disabled.TryGetValue("trackDisappearAnimation", out off) && off))
                { a.Out = Convert.ToInt32(e["trackDisappearAnimation"]); a.Behind = e.GetFloat("beatsBehind"); }
            }
            catch { }
        }

        // ── timing and placement ───────────────────────────────────────

        private static int K(FakeTile[] t, int floor) => Math.Max(0, Math.Min(floor, t.Length - 1));

        private static double HostAt(FakeTile[] t, MultitrackModel m, int floor, double own)
            => MultitrackLayout.HostBeat(MultitrackLayout.EventBeat(t, K(t, floor), own), m);

        private static double HostBeats(FakeTile[] t, MultitrackModel m, int floor, double beats)
        {
            double sp = t[K(t, floor)].Speed;
            return beats / (sp > 0 ? sp : 1) * m.HostBpm / m.Bpm;
        }

        // A fake tile's offset from the host, in tiles (t is already scaled by Size).
        private static Vector2 Off(MultitrackModel m, FakeTile f) => new Vector2((float)(m.OriginX + f.X), (float)(m.OriginY + f.Y));

        private static float F(LevelEvent e, string key, float def = 0f)
        {
            try { return Convert.ToSingle(e[key]); } catch { return def; }
        }

        private static string S(LevelEvent e, string key)
        {
            try { return e[key] as string; } catch { return null; }
        }

        private static bool On(LevelEvent e, string key)
        {
            try { return e.HasKey(key) && StockRelative.On(e, key); } catch { return false; }
        }

        private static void ScaleVec(LevelEvent e, string key, float by)
        {
            if (On(e, key) && e[key] is Vector2 v) e[key] = v * by;
        }

        // A position from the track's own events, placed in the track's frame on the level (Turn/Mirror).
        private static void WorldVec(LevelEvent e, string key, MultitrackModel m, float by)
        {
            if (On(e, key) && e[key] is Vector2 v) e[key] = W(m, v) * by;
        }

        private static Vector2 W(MultitrackModel m, Vector2 v)
        {
            double x = v.x, y = v.y;
            m.ToWorld(ref x, ref y);
            return new Vector2((float)x, (float)y);
        }

        // Tags of decorations made in the swap get the track's prefix, so they never meet the level's.
        private static string Retag(MultitrackModel m, string tags)
        {
            if (string.IsNullOrEmpty(tags)) return "";
            var parts = tags.Split(' ');
            var keep = new List<string>();
            foreach (var p in parts) if (p.Length > 0) keep.Add(Marker(m) + "_" + p);
            return string.Join(" ", keep.ToArray());
        }

        // ── conversions ────────────────────────────────────────────────

        private static LevelEvent Copied(LevelEvent e, int host, MultitrackModel m, FakeTile[] t, BakeReport r)
        {
            var c = e.Copy();
            c.floor = host;
            c["eventTag"] = m.Tag;
            c["angleOffset"] = (float)HostAt(t, m, e.floor, F(e, "angleOffset"));
            if (c.HasKey("duration")) c["duration"] = (float)HostBeats(t, m, e.floor, F(e, "duration"));
            float size = (float)m.Size;
            if (e.eventType == LevelEventType.MoveCamera)
            {
                var rel = On(e, "relativeTo") && e["relativeTo"] is CamMovementType cm ? cm : (CamMovementType?)null;
                Vector2 p = On(e, "position") && e["position"] is Vector2 pv ? pv : Vector2.zero;
                if (rel == CamMovementType.Tile || rel == CamMovementType.Global)
                {
                    // A multitrack tile (or its floor 0, for Global) is a fixed spot relative to the host.
                    var anchor = Off(m, t[rel == CamMovementType.Tile ? K(t, e.floor) : 0]);
                    c["relativeTo"] = CamMovementType.Tile;
                    c["position"] = anchor + W(m, p) * size;
                    if (c.disabled != null) c.disabled["position"] = false;
                }
                else
                {
                    if (rel == CamMovementType.Player) r.PlayerCamera++;
                    WorldVec(c, "position", m, size);
                }
                if (On(e, "zoom")) c["zoom"] = F(e, "zoom", 100f) * size;
            }
            else if (e.eventType == LevelEventType.MoveDecorations)
            {
                c["tag"] = Retag(m, S(e, "tag"));
                WorldVec(c, "positionOffset", m, size * MultitrackWriter.OffUnit);
                ScaleVec(c, "scale", size);
            }
            return c;
        }

        // The fake tiles a MoveTrack moves: startTile..endTile, every (gapLength+1)th.
        private static List<int> Range(LevelEvent e, FakeTile[] t)
        {
            int a = TileIndex(e, "startTile", t), b = TileIndex(e, "endTile", t);
            if (b < a) { int x = a; a = b; b = x; }
            int step = Math.Max(0, (int)F(e, "gapLength")) + 1;
            var list = new List<int>();
            for (int j = a; j <= b; j += step) list.Add(j);
            return list;
        }

        // Every MoveTrack's position part per fake tile, in host time, so the planets ride along.
        internal static List<TileMove> TileMoves(MultitrackModel m, FakeTile[] t)
        {
            var list = new List<TileMove>();
            if (t.Length == 0) return list;
            foreach (var e in Decode(m.EventsJson))
            {
                if (e.eventType != LevelEventType.MoveTrack || !On(e, "positionOffset") || !(e["positionOffset"] is Vector2 po)) continue;
                var ease = e["ease"] is Ease ez ? ez : Ease.Linear;
                double at = HostAt(t, m, e.floor, F(e, "angleOffset")), beats = HostBeats(t, m, e.floor, F(e, "duration"));
                Func<double, double> curve = f => DG.Tweening.Core.Easing.EaseManager.Evaluate(ease, null, (float)f, 1f, 1.70158f, 0f);
                po = W(m, po);
                foreach (int j in Range(e, t))
                    list.Add(new TileMove { Tile = j, Offset = at, Beats = beats, X = po.x * m.Size, Y = po.y * m.Size,
                                            Ease = (int)ease, Linear = ease == Ease.Linear, Curve = curve });
            }
            return list;
        }

        private static LevelEvent MoveTrack(LevelEvent e, int host, MultitrackModel m, FakeTile[] t)
        {
            var tags = new List<string>();
            foreach (int j in Range(e, t)) tags.Add(m.Tag + "f" + j);
            float size = (float)m.Size;
            var kv = new List<object>();
            if (On(e, "positionOffset") && e["positionOffset"] is Vector2 po) { kv.Add("positionOffset"); kv.Add(W(m, po) * size * MultitrackWriter.OffUnit); }
            if (On(e, "rotationOffset")) { kv.Add("rotationOffset"); kv.Add(m.Mirror ? -F(e, "rotationOffset") : F(e, "rotationOffset")); }
            if (On(e, "scale") && e["scale"] is Vector2 sc) { kv.Add("scale"); kv.Add(sc * size); }
            if (On(e, "opacity")) { kv.Add("opacity"); kv.Add(F(e, "opacity", 100f)); }
            var ease = e["ease"] is Ease ez ? ez : Ease.Linear;
            return MultitrackWriter.Move(host, m, string.Join(" ", tags.ToArray()),
                HostAt(t, m, e.floor, F(e, "angleOffset")), HostBeats(t, m, e.floor, F(e, "duration")), ease, kv.ToArray());
        }

        // A Tile field: (n, ThisTile/Start/End).
        private static int TileIndex(LevelEvent e, string key, FakeTile[] t)
        {
            int n = 0; var rel = TileRelativeTo.ThisTile;
            try { var tp = (Tuple<int, TileRelativeTo>)e[key]; n = tp.Item1; rel = tp.Item2; } catch { }
            int at = rel == TileRelativeTo.Start ? n : rel == TileRelativeTo.End ? t.Length - 1 + n : e.floor + n;
            return K(t, at);
        }

        private static LevelEvent Decoration(LevelEvent e, int host, MultitrackModel m, FakeTile[] t)
        {
            var d = e.Copy();
            int floor = e.floor;
            d.floor = host;
            string own = Retag(m, S(e, "tag"));
            d["tag"] = (own.Length > 0 ? own + " " : "") + Marker(m);
            var rel = e["relativeTo"] is DecPlacementType dp ? dp : DecPlacementType.Global;
            if (rel == DecPlacementType.Tile || rel == DecPlacementType.Global)
            {
                float size = (float)m.Size;
                var anchor = Off(m, t[rel == DecPlacementType.Tile ? K(t, floor) : 0]);
                d["relativeTo"] = MultitrackWriter.Place(m);
                if (m.Camera) d["lockScale"] = true;
                if (d["position"] is Vector2 p) d["position"] = (anchor + W(m, p) * size) * MultitrackWriter.PosUnit;
                if (d["scale"] is Vector2 s) d["scale"] = s * size;
            }
            return d;
        }

        // Replace the baked decorations only when they changed: each add or removal costs a reload.
        private static void SyncDecorations(scnEditor ed, MultitrackModel m, List<LevelEvent> want)
        {
            string marker = Marker(m);
            var have = new List<LevelEvent>();
            foreach (var d in ed.levelData.decorations)
                if (d != null && MultitrackLayout.HasToken(S(d, "tag"), marker)) have.Add(d);
            if (Encode(have) == Encode(want)) return;
            bool sel = false;
            for (int i = have.Count - 1; i >= 0; i--) sel |= MultitrackWriter.RemoveDecoration(ed, have[i]);
            if (have.Count > 0) MultitrackWriter.AfterRemovals(ed, sel);
            int at = MultitrackWriter.InsertIndex(ed, m);
            foreach (var d in want) { ed.AddDecoration(d, at); if (at >= 0) at++; }
        }
    }
}
