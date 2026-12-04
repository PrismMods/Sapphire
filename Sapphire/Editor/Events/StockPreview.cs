using System;
using System.Collections.Generic;
using ADOFAI;
using DG.Tweening;
using DG.Tweening.Core.Easing;
using UnityEngine;
using UnityEngine.UI;

namespace Sapphire
{
    /* Hover preview for the VFX window: plays a stock effect at the selected tile (else the one
       nearest the view centre) without touching the level. Stock values are written for a plain
       tile and a default camera, so they double as changes on top of what is on screen now.
       The camera is moved only between its cull and its render (Camera.onPreCull/onPostRender), so
       the editor's own pan and zoom never see it; floors are snapshotted and put back. Camera,
       MoveTrack, Flash, ShakeScreen and Beat/Floor RepeatEvents play; filters, bloom and recolours
       don't. A moved floor's icon is hidden for the preview: the event icons are the editor's, not
       the effect's. Loops while hovered. */
    internal static class StockPreview
    {
        private const float MaxSec = 8f, LoopGap = 0.6f;

        // One tween in seconds from the preview's start; From is the channel's value when it starts.
        private struct Seg { public float At, Dur, From, To; public Ease Ease; }

        private sealed class Chan
        {
            public readonly List<Seg> Segs = new List<Seg>();
            public float Def;
            public Chan(float def) { Def = def; }
            public void Add(float at, float dur, float to, Ease ease)
            {
                Segs.Add(new Seg { At = at, Dur = dur, From = Eval(at), To = to, Ease = ease });
            }
            // The last tween started by t wins, like the game killing the older tween of a kind.
            public float Eval(float t)
            {
                int k = -1;
                for (int i = 0; i < Segs.Count; i++) if (Segs[i].At <= t) k = i;
                if (k < 0) return Def;
                var s = Segs[k];
                float p = s.Dur > 0f ? Mathf.Clamp01((t - s.At) / s.Dur) : 1f;
                float e = s.Dur > 0f ? EaseManager.Evaluate(s.Ease, null, p * s.Dur, s.Dur, 1.70158f, 0f) : 1f;
                return s.From + (s.To - s.From) * e;
            }
            public bool Any => Segs.Count > 0;
        }

        private sealed class FloorFx
        {
            public scrFloor Floor;
            public Vector3 Pos, Scale; public float Rot, Opacity, Icon;
            public readonly Chan PX = new Chan(0f), PY = new Chan(0f), R = new Chan(0f),
                SX = new Chan(100f), SY = new Chan(100f), O = new Chan(100f);
        }

        private struct Shake { public float At, Dur, Strength; public bool Fade; }
        private struct FlashSeg { public float At, Dur; public Color From, To; public bool Back; public Ease Ease; }

        private static StockPresets.Stock _sp;
        private static float _t0, _start, _len;
        private static readonly Chan _zoom = new Chan(100f), _rot = new Chan(0f), _cx = new Chan(0f), _cy = new Chan(0f);
        private static readonly Dictionary<int, FloorFx> _floors = new Dictionary<int, FloorFx>();
        private static readonly List<Shake> _shakes = new List<Shake>();
        private static readonly List<FlashSeg> _flashes = new List<FlashSeg>();
        private static float _ts = 1.5f;

        private static Camera _cam;
        private static bool _hooked, _camApplied;
        private static Vector3 _camPos; private static Quaternion _camRot; private static float _camSize;
        private static float _now;   // preview seconds this frame

        private static GameObject _flashGo;
        private static Image _flashImg;

        internal static bool Playing => _sp != null;

        internal static void Hover(StockPresets.Stock sp)
        {
            Stop();
            try { Begin(sp); }
            catch (Exception ex) { SapphireLog.Log("StockPreview: " + sp.Name + ": " + ex.Message); Stop(); }
        }

        internal static void Unhover(StockPresets.Stock sp) { if (_sp == sp) Stop(); }

        internal static void Stop()
        {
            foreach (var f in _floors.Values) Restore(f);
            _floors.Clear();
            _zoom.Segs.Clear(); _rot.Segs.Clear(); _cx.Segs.Clear(); _cy.Segs.Clear();
            _shakes.Clear(); _flashes.Clear();
            if (_flashGo != null) _flashGo.SetActive(false);
            _sp = null;
        }

        internal static void Dispose()
        {
            Stop();
            if (_hooked) { Camera.onPreCull -= PreCull; Camera.onPostRender -= PostRender; _hooked = false; }
            if (_flashGo != null) UnityEngine.Object.Destroy(_flashGo);
            _flashGo = null; _flashImg = null;
        }

        internal static void Tick()
        {
            if (_sp == null) return;
            float t = Time.unscaledTime - _t0;
            if (t > _len + LoopGap) { _t0 = Time.unscaledTime; t = 0f; }
            _now = _start + Mathf.Min(t, _len);
            foreach (var f in _floors.Values) Apply(f, _now);
            TickFlash(_now);
        }

        private static void Begin(StockPresets.Stock sp)
        {
            var ed = scnEditor.instance;
            if (ed == null || ed.floors == null || ed.floors.Count == 0) return;
            var evs = StockPresets.Events(sp);
            if (evs == null || evs.Count == 0) return;
            int seq = TargetFloor(ed);
            if (seq < 0) return;
            try { _ts = ADOBase.controller.tileSize; } catch { _ts = 1.5f; }
            _cam = null;
            try { _cam = ed.camera; } catch { }
            if (_cam == null) _cam = Camera.main;

            // Every play of an event: its own floor plus Beat / Floor RepeatEvents copies.
            var plays = new List<KeyValuePair<LevelEvent, Play>>();
            foreach (var e in evs) if (e != null && e.eventType != LevelEventType.RepeatEvents)
                plays.Add(new KeyValuePair<LevelEvent, Play>(e, new Play { Floor = seq, Shift = 0f }));
            foreach (var r in evs)
            {
                if (r == null || r.eventType != LevelEventType.RepeatEvents) continue;
                string tag = StockRelative.On(r, "tag") ? r["tag"] as string : null;
                if (string.IsNullOrEmpty(tag)) continue;
                bool floorMode = StockRelative.On(r, "repeatType") && r["repeatType"] != null && r["repeatType"].ToString() == "Floor";
                int n = floorMode ? (int)StockRelative.F(r, "floorCount", 1f) : (int)StockRelative.F(r, "repetitions", 1f);
                float every = StockRelative.F(r, "interval", 1f);
                foreach (var e in evs)
                {
                    if (e == null || e == r || !HasTag(e, tag)) continue;
                    for (int k = 1; k <= Math.Min(n, 64); k++)
                    {
                        var p = floorMode ? new Play { Floor = seq + k, Shift = 0f } : new Play { Floor = seq, Shift = k * every };
                        if (p.Floor >= ed.floors.Count) break;
                        plays.Add(new KeyValuePair<LevelEvent, Play>(e, p));
                    }
                }
            }

            double hit0 = ed.floors[seq].entryTime;
            var timed = new List<Timed>();
            foreach (var kv in plays)
            {
                var f = ed.floors[kv.Value.Floor];
                float spb = Spb(f);
                float at = (float)(f.entryTime - hit0) + (StockRelative.F(kv.Key, "angleOffset", 0f) / 180f + kv.Value.Shift) * spb;
                float dur = StockRelative.On(kv.Key, "duration") ? StockRelative.F(kv.Key, "duration", 0f) * spb : 0f;
                timed.Add(new Timed { E = kv.Key, Floor = kv.Value.Floor, At = at, Dur = dur, Order = timed.Count });
            }
            if (timed.Count == 0) return;
            timed.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Order.CompareTo(b.Order));
            _start = timed[0].At;
            float end = _start;
            foreach (var x in timed)
            {
                if (x.At > _start + MaxSec) break;
                end = Mathf.Max(end, x.At + x.Dur);
                Add(ed, x);
            }
            _len = Mathf.Clamp(end - _start + 0.3f, 0.5f, MaxSec);
            _sp = sp;
            _t0 = Time.unscaledTime;
            _now = _start;
            if (!_hooked) { Camera.onPreCull += PreCull; Camera.onPostRender += PostRender; _hooked = true; }
        }

        private struct Play { public int Floor; public float Shift; }
        private struct Timed { public LevelEvent E; public int Floor, Order; public float At, Dur; }

        private static void Add(scnEditor ed, Timed x)
        {
            var e = x.E;
            var ease = e.Data() != null && e.Data().ContainsKey("ease") && e["ease"] is Ease ez ? ez : Ease.Linear;
            switch (e.eventType)
            {
                case LevelEventType.MoveCamera: AddCamera(ed, e, x, ease); break;
                case LevelEventType.MoveTrack: AddTrack(ed, e, x, ease); break;
                case LevelEventType.ShakeScreen:
                    _shakes.Add(new Shake { At = x.At, Dur = x.Dur, Strength = StockRelative.F(e, "strength", 100f),
                        Fade = !StockRelative.On(e, "fadeOut") || !(e["fadeOut"] is bool b) || b });
                    break;
                case LevelEventType.Flash:
                    bool back = StockRelative.On(e, "plane") && e["plane"] != null && e["plane"].ToString() == "Background";
                    _flashes.Add(new FlashSeg
                    {
                        At = x.At, Dur = x.Dur, Back = back, Ease = ease,
                        From = Col(e, "startColor", StockRelative.F(e, "startOpacity", 100f)),
                        To = Col(e, "endColor", StockRelative.F(e, "endOpacity", 0f)),
                    });
                    break;
            }
        }

        private static void AddCamera(scnEditor ed, LevelEvent e, Timed x, Ease ease)
        {
            if (StockRelative.On(e, "zoom")) _zoom.Add(x.At, x.Dur, StockRelative.F(e, "zoom", 100f), ease);
            if (StockRelative.On(e, "rotation")) _rot.Add(x.At, x.Dur, StockRelative.F(e, "rotation", 0f), ease);
            if (!StockRelative.On(e, "position") || !(e["position"] is Vector2 p)) return;
            var rel = StockRelative.On(e, "relativeTo") && e["relativeTo"] is CamMovementType m ? m : CamMovementType.Player;
            // Offsets in tiles from where the view is now; a Tile / Global lock aims at that spot.
            Vector2 lockAt = Vector2.zero;
            bool locked = rel == CamMovementType.Tile || rel == CamMovementType.Global;
            if (locked && _cam != null)
            {
                Vector2 spot = rel == CamMovementType.Tile ? (Vector2)ed.floors[x.Floor].transform.position : Vector2.zero;
                lockAt = (spot - (Vector2)_cam.transform.position) / _ts;
            }
            bool chain = rel == CamMovementType.LastPosition || rel == CamMovementType.LastPositionNoRotation;
            if (!float.IsNaN(p.x)) _cx.Add(x.At, x.Dur, (chain ? _cx.Eval(x.At) : lockAt.x) + p.x, ease);
            if (!float.IsNaN(p.y)) _cy.Add(x.At, x.Dur, (chain ? _cy.Eval(x.At) : lockAt.y) + p.y, ease);
        }

        private static void AddTrack(scnEditor ed, LevelEvent e, Timed x, Ease ease)
        {
            if (!StockRelative.On(e, "startTile")) return;
            int a, b;
            try
            {
                a = scnGame.IDFromTile((Tuple<int, TileRelativeTo>)e["startTile"], x.Floor, ed.floors);
                b = StockRelative.On(e, "endTile") ? scnGame.IDFromTile((Tuple<int, TileRelativeTo>)e["endTile"], x.Floor, ed.floors) : a;
            }
            catch { return; }
            if (a > b) { int t = a; a = b; b = t; }
            int gap = StockRelative.On(e, "gapLength") ? Math.Max(0, (int)StockRelative.F(e, "gapLength", 0f)) : 0;
            // ponytail: a to-the-end range stops 400 tiles on; a preview only needs what is in view.
            b = Math.Min(b, a + 400);
            for (int i = Math.Max(0, a); i <= b && i < ed.floors.Count; i += gap + 1)
            {
                var ff = FloorAt(ed, i);
                if (ff == null) continue;
                if (StockRelative.On(e, "positionOffset") && e["positionOffset"] is Vector2 p)
                {
                    if (!float.IsNaN(p.x)) ff.PX.Add(x.At, x.Dur, p.x, ease);
                    if (!float.IsNaN(p.y)) ff.PY.Add(x.At, x.Dur, p.y, ease);
                }
                if (StockRelative.On(e, "rotationOffset")) ff.R.Add(x.At, x.Dur, StockRelative.F(e, "rotationOffset", 0f), ease);
                if (StockRelative.On(e, "scale") && e["scale"] is Vector2 s)
                {
                    if (!float.IsNaN(s.x)) ff.SX.Add(x.At, x.Dur, s.x, ease);
                    if (!float.IsNaN(s.y)) ff.SY.Add(x.At, x.Dur, s.y, ease);
                }
                if (StockRelative.On(e, "opacity")) ff.O.Add(x.At, x.Dur, StockRelative.F(e, "opacity", 100f), ease);
            }
        }

        private static FloorFx FloorAt(scnEditor ed, int i)
        {
            FloorFx f;
            if (_floors.TryGetValue(i, out f)) return f;
            var fl = ed.floors[i];
            if (fl == null) return null;
            var tr = fl.transform;
            f = new FloorFx { Floor = fl, Pos = tr.position, Scale = tr.localScale, Rot = tr.eulerAngles.z, Opacity = fl.opacity,
                              Icon = IconScale(fl) };
            _floors[i] = f;
            return f;
        }

        private static void Apply(FloorFx f, float t)
        {
            if (f.Floor == null) return;   // remade under the preview
            var tr = f.Floor.transform;
            tr.position = f.Pos + new Vector3(f.PX.Eval(t), f.PY.Eval(t), 0f) * _ts;
            var eu = tr.eulerAngles; eu.z = f.Rot + f.R.Eval(t); tr.eulerAngles = eu;
            tr.localScale = new Vector3(f.Scale.x * f.SX.Eval(t) / 100f, f.Scale.y * f.SY.Eval(t) / 100f, f.Scale.z);
            if (f.O.Any) f.Floor.opacity = f.Opacity * f.O.Eval(t) / 100f;
            f.Floor.SetIconScale(0f);   // each frame: an editor redraw puts it back
        }

        private static void Restore(FloorFx f)
        {
            if (f.Floor == null) return;
            var tr = f.Floor.transform;
            tr.position = f.Pos;
            var eu = tr.eulerAngles; eu.z = f.Rot; tr.eulerAngles = eu;
            tr.localScale = f.Scale;
            f.Floor.opacity = f.Opacity;
            f.Floor.SetIconScale(f.Icon);
        }

        // Resolved on first use: a renamed field must not take the preview down at type init.
        private static HarmonyLib.AccessTools.FieldRef<scrFloor, float> _iconScale;

        private static float IconScale(scrFloor f)
        {
            try
            {
                if (_iconScale == null) _iconScale = HarmonyLib.AccessTools.FieldRefAccess<scrFloor, float>("iconScale");
                return _iconScale(f);
            }
            catch { return 1f; }
        }

        private static void PreCull(Camera c)
        {
            if (_sp == null || c == null || c != _cam) return;
            var tr = c.transform;
            _camPos = tr.position; _camRot = tr.rotation; _camSize = c.orthographicSize;
            Vector2 d = new Vector2(_cx.Eval(_now), _cy.Eval(_now)) * _ts + ShakeAt(_now);
            tr.position = _camPos + (Vector3)d;
            tr.rotation = _camRot * Quaternion.Euler(0f, 0f, _rot.Eval(_now));
            c.orthographicSize = _camSize * Mathf.Max(0.05f, _zoom.Eval(_now) / 100f);
            _camApplied = true;
        }

        private static void PostRender(Camera c)
        {
            if (!_camApplied || c == null || c != _cam) return;
            _camApplied = false;
            var tr = c.transform;
            tr.position = _camPos; tr.rotation = _camRot; c.orthographicSize = _camSize;
        }

        private static Vector2 ShakeAt(float t)
        {
            Vector2 d = Vector2.zero;
            foreach (var s in _shakes)
            {
                if (t < s.At || t > s.At + s.Dur) continue;
                float k = s.Fade && s.Dur > 0f ? 1f - (t - s.At) / s.Dur : 1f;
                d += UnityEngine.Random.insideUnitCircle * (s.Strength / 100f) * 0.25f * _ts * k;
            }
            return d;
        }

        private static void TickFlash(float t)
        {
            int k = -1;
            for (int i = 0; i < _flashes.Count; i++) if (_flashes[i].At <= t) k = i;
            if (k < 0) { if (_flashGo != null && _flashGo.activeSelf) _flashGo.SetActive(false); return; }
            var s = _flashes[k];
            float p = s.Dur > 0f ? EaseManager.Evaluate(s.Ease, null, Mathf.Clamp01((t - s.At) / s.Dur) * s.Dur, s.Dur, 1.70158f, 0f) : 1f;
            var c = Color.Lerp(s.From, s.To, p);
            if (s.Back) c.a *= 0.35f;   // behind the tiles in game; a light veil here
            EnsureFlash();
            _flashImg.color = c;
            if (!_flashGo.activeSelf) _flashGo.SetActive(true);
        }

        private static void EnsureFlash()
        {
            if (_flashGo != null) return;
            _flashGo = new GameObject("SapphireVfxPreviewFlash", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_flashGo);
            var cv = _flashGo.AddComponent<Canvas>();
            cv.renderMode = RenderMode.ScreenSpaceOverlay;
            cv.sortingOrder = 1;   // under every Sapphire panel
            var img = new GameObject("Fill", typeof(RectTransform));
            img.transform.SetParent(_flashGo.transform, false);
            var rt = (RectTransform)img.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
            _flashImg = img.AddComponent<Image>();
            _flashImg.raycastTarget = false;
        }

        private static Color Col(LevelEvent e, string key, float opacity)
        {
            Color c = Color.white;
            if (StockRelative.On(e, key) && e[key] is string s) ColorUtility.TryParseHtmlString("#" + s, out c);
            c.a = Mathf.Clamp01(opacity / 100f);
            return c;
        }

        private static bool HasTag(LevelEvent e, string tag)
        {
            var d = e.Data();
            object v;
            if (d == null || !d.TryGetValue("eventTag", out v) || !(v is string s)) return false;
            foreach (var t in s.Split(' ')) if (t == tag) return true;
            return false;
        }

        private static float Spb(scrFloor f)
        {
            float bpm = 100f;
            try { var ld = scnGame.instance != null ? scnGame.instance.levelData : null; if (ld != null && ld.bpm > 1f) bpm = ld.bpm; } catch { }
            float sp = f != null && f.speed > 0f ? f.speed : 1f;
            return 60f / (bpm * sp);
        }

        private static int TargetFloor(scnEditor ed)
        {
            try { if (ed.selectedFloors != null && ed.selectedFloors.Count > 0 && ed.selectedFloors[0] != null) return ed.selectedFloors[0].seqID; }
            catch { }
            Camera c = null;
            try { c = ed.camera; } catch { }
            if (c == null) c = Camera.main;
            if (c == null) return 0;
            Vector2 at = c.transform.position;
            int best = 0; float bd = float.MaxValue;
            for (int i = 0; i < ed.floors.Count; i++)
            {
                var f = ed.floors[i];
                if (f == null) continue;
                float d = ((Vector2)f.transform.position - at).sqrMagnitude;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }
    }
}
