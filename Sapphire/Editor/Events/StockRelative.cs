using System;
using System.Collections.Generic;
using ADOFAI;
using UnityEngine;

namespace Sapphire
{
    /* Stock effects are written for a default camera (Player, zoom 100, no tilt or offset) and a
       plain tile (100% opacity and scale, no offsets). Before a stamp lands, this rewrites them onto
       what the chart already has at that tile: zoom and scale multiply, rotation and position add.
       "Player" in stock data means "the camera's current mode", so a lock-then-release effect hands
       the camera back the way it found it. */
    internal static class StockRelative
    {
        internal struct Cam { public CamMovementType Rel; public Vector2 Pos; public float Rot, Zoom; }
        internal struct Look { public float Opacity, Rot; public Vector2 Scale, Pos; }

        internal static void Apply(scnEditor ed, int seq, List<LevelEvent> evs)
        {
            if (ed == null || seq < 0 || evs == null) return;
            Cam? cam = null;
            var looks = new Dictionary<int, Look>();
            foreach (var e in evs)
            {
                if (e == null) continue;
                try
                {
                    if (e.eventType == LevelEventType.MoveCamera)
                    {
                        if (cam == null) cam = CameraAt(ed, seq);
                        Camera(e, cam.Value);
                    }
                    else if (e.eventType == LevelEventType.MoveTrack && On(e, "startTile"))
                    {
                        int t = scnGame.IDFromTile((Tuple<int, TileRelativeTo>)e["startTile"], seq, ed.floors);
                        Look lk;
                        if (!looks.TryGetValue(t, out lk)) looks[t] = lk = TileAt(ed, t, seq);
                        Track(e, lk);
                    }
                }
                catch (Exception ex) { SapphireLog.Log("StockRelative: " + e.eventType + ": " + ex.Message); }
            }
        }

        private static void Camera(LevelEvent e, Cam c)
        {
            if (On(e, "zoom")) e["zoom"] = F(e, "zoom", 100f) * c.Zoom / 100f;
            if (On(e, "rotation")) e["rotation"] = F(e, "rotation", 0f) + c.Rot;
            bool named = On(e, "relativeTo") && e["relativeTo"] is CamMovementType;
            var rel = named ? (CamMovementType)e["relativeTo"] : c.Rel;
            if (named && rel != CamMovementType.Player) return;      // a lock onto a tile/global spot: absolute
            if (named) { e["relativeTo"] = c.Rel; rel = c.Rel; }
            // ponytail: LastPosition modes chain offsets, so they are left as written.
            if (rel == CamMovementType.LastPosition || rel == CamMovementType.LastPositionNoRotation) return;
            if (On(e, "position") && e["position"] is Vector2 p) e["position"] = Add(p, c.Pos);
        }

        private static void Track(LevelEvent e, Look lk)
        {
            if (On(e, "opacity")) e["opacity"] = F(e, "opacity", 100f) * lk.Opacity / 100f;
            if (On(e, "rotationOffset")) e["rotationOffset"] = F(e, "rotationOffset", 0f) + lk.Rot;
            if (On(e, "scale") && e["scale"] is Vector2 s)
                e["scale"] = new Vector2(s.x * lk.Scale.x / 100f, s.y * lk.Scale.y / 100f);
            if (On(e, "positionOffset") && e["positionOffset"] is Vector2 p) e["positionOffset"] = Add(p, lk.Pos);
        }

        // NaN means "leave this axis", in the stock data and in the result.
        private static Vector2 Add(Vector2 v, Vector2 by) => new Vector2(
            float.IsNaN(v.x) ? v.x : v.x + by.x, float.IsNaN(v.y) ? v.y : v.y + by.y);

        // The camera as the level leaves it at tile seq's hit: start settings, then every earlier
        // MoveCamera at its end value.
        internal static Cam CameraAt(scnEditor ed, int seq)
        {
            var c = new Cam { Rel = CamMovementType.Player, Zoom = 100f };
            try
            {
                var ld = scnGame.instance != null ? scnGame.instance.levelData : null;
                if (ld != null) { c.Rel = ld.camRelativeTo; c.Pos = ld.camPosition; c.Rot = ld.camRotation; c.Zoom = ld.camZoom; }
            }
            catch { }
            foreach (var e in Before(ed, seq, LevelEventType.MoveCamera))
            {
                if (On(e, "relativeTo") && e["relativeTo"] is CamMovementType m) c.Rel = m;
                if (On(e, "position") && e["position"] is Vector2 p)
                {
                    if (!float.IsNaN(p.x)) c.Pos.x = p.x;
                    if (!float.IsNaN(p.y)) c.Pos.y = p.y;
                }
                if (On(e, "rotation")) c.Rot = F(e, "rotation", c.Rot);
                if (On(e, "zoom")) c.Zoom = F(e, "zoom", c.Zoom);
            }
            return c;
        }

        // Tile `tile`'s MoveTrack look at tile seq's hit.
        internal static Look TileAt(scnEditor ed, int tile, int seq)
        {
            var lk = new Look { Opacity = 100f, Scale = new Vector2(100f, 100f) };
            foreach (var e in Before(ed, seq, LevelEventType.MoveTrack))
            {
                if (!Covers(ed, e, tile)) continue;
                if (On(e, "opacity")) lk.Opacity = F(e, "opacity", lk.Opacity);
                if (On(e, "rotationOffset")) lk.Rot = F(e, "rotationOffset", lk.Rot);
                if (On(e, "scale") && e["scale"] is Vector2 s) lk.Scale = s;
                if (On(e, "positionOffset") && e["positionOffset"] is Vector2 p)
                {
                    if (!float.IsNaN(p.x)) lk.Pos.x = p.x;
                    if (!float.IsNaN(p.y)) lk.Pos.y = p.y;
                }
            }
            return lk;
        }

        // A MoveTrack's tiles: start..end from its own floor, every (gapLength + 1)th.
        internal static bool Covers(scnEditor ed, LevelEvent e, int tile)
        {
            try
            {
                int a = scnGame.IDFromTile((Tuple<int, TileRelativeTo>)e["startTile"], e.floor, ed.floors);
                int b = scnGame.IDFromTile((Tuple<int, TileRelativeTo>)e["endTile"], e.floor, ed.floors);
                if (a > b) { int t = a; a = b; b = t; }
                int gap = On(e, "gapLength") ? Math.Max(0, (int)F(e, "gapLength", 0f)) : 0;
                return tile >= a && tile <= b && (tile - a) % (gap + 1) == 0;
            }
            catch { return false; }
        }

        // Events on floors before seq in play order (floor, then angle offset).
        // ponytail: a later floor's negative angle offset is ignored; it rarely lands before seq.
        private static List<LevelEvent> Before(scnEditor ed, int seq, LevelEventType type)
        {
            var list = new List<LevelEvent>();
            try { foreach (var e in ed.events) if (e != null && e.eventType == type && e.floor < seq) list.Add(e); }
            catch { }
            var idx = new Dictionary<LevelEvent, int>();
            for (int i = 0; i < list.Count; i++) idx[list[i]] = i;
            list.Sort((x, y) =>
            {
                int c = x.floor.CompareTo(y.floor);
                if (c == 0) c = F(x, "angleOffset", 0f).CompareTo(F(y, "angleOffset", 0f));
                return c != 0 ? c : idx[x].CompareTo(idx[y]);
            });
            return list;
        }

        internal static bool On(LevelEvent e, string key)
        {
            var d = e.Data();
            if (d == null || !d.ContainsKey(key)) return false;
            bool off;
            return e.disabled == null || !e.disabled.TryGetValue(key, out off) || !off;
        }

        internal static float F(LevelEvent e, string key, float def)
        {
            try { return Convert.ToSingle(e[key]); } catch { return def; }
        }
    }
}
