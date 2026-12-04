using System;
using System.Collections.Generic;
using ADOFAI;
using DG.Tweening;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* Beat drops (the Kikai construct): a marker tile on screen, and per picked tile a fake midspin
       that falls into it, landing on that tile's hit. All camera-relative Floor objects, made once and
       reused. A dropper is added only while the others are still falling (DropLanes). Each pick gets
       four moves in its own beats: show and fall L beats early, fade over F, park back up. The marker
       fades in before the first drop and out after the last. Re-applying replaces the picks' moves. */
    internal static class BeatDrops
    {
        private const string Marker = "sapDropMarker", Dropper = "sapDrop", EventTag = "sapDrops";
        // Fall beats, drop height, fade beats, marker X, marker Y; kept for the session.
        private static readonly double[] _v = { 4, 4, 1, 3, -1 };
        private static readonly PanelKit K = new PanelKit("SapphireBeatDrops", 946, PanelKit.PaletteW, focusable: true);
        private static bool _open;
        private static string _sig;

        internal static void Open(scnEditor ed) { _open = true; _sig = null; }
        private static void Close() { _open = false; K.Show(false); }

        // Ticked by EditorTileMenu, beside the picks it acts on.
        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (!_open || ed == null || ed.playMode || !MainClass.EditorSuiteOn) { K.Show(false); return; }
            int n = EditorPicks.Count;
            if (n == 0) try { n = ed.selectedFloors.Count; } catch { }
            string sig = n + "|" + string.Join(",", _v);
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
            K.DefaultH = 250f;
            K.Rebuild(Loc.T("Beat drops"), Close, new Vector2(380f, -160f));
            ResizeHandle.AttachAll((RectTransform)K.PanelGo.transform, true, PanelKit.PaletteMinW, PanelKit.PaletteMinH);
            float y = -34f;
            // How fast they drop: the fall time, or the same thing as a speed (height / fall time).
            y = K.FloatRow(y, Loc.T("Fall time (beats)"), (float)_v[0], v => _v[0] = Math.Max(0, v));
            double speed = _v[0] > 1e-9 ? Math.Abs(_v[1]) / _v[0] : 0;
            y = K.FloatRow(y, Loc.T("Drop speed (tiles/beat)"), (float)speed, v => { if (v > 1e-6) _v[0] = Math.Abs(_v[1]) / v; });
            y = K.FloatRow(y, Loc.T("Drop height (tiles)"), (float)_v[1], v => _v[1] = v);
            y = K.FloatRow(y, Loc.T("Fade time (beats)"), (float)_v[2], v => _v[2] = Math.Max(0, v));
            y = K.FloatRow(y, Loc.T("Marker X"), (float)_v[3], v => _v[3] = v);
            y = K.FloatRow(y, Loc.T("Marker Y"), (float)_v[4], v => _v[4] = v);
            y = K.PrimaryRow(y, Loc.T("Apply to picked tiles"), () =>
            {
                scnEditor e = null;
                try { e = scnEditor.instance; } catch { }
                if (e != null) Apply(e, EditorPicks.Targets(e), _v);
            });
            K.Status(n > 0 ? string.Format(Loc.T("{0} tiles · applying again replaces their drops"), n)
                           : Loc.T("Pick tiles first (Option-click, or Select midspins)"), y);
            y -= 32f;
            K.SetHeight(y);
        }

        // vals: fall beats, drop height, fade beats, marker X, marker Y. Returns the drops written.
        internal static int Apply(scnEditor ed, List<int> seqs, double[] vals)
        {
            var floors = ADOBase.lm != null ? ADOBase.lm.listFloors : null;
            if (floors == null) return 0;
            var set = new SortedSet<int>();
            foreach (int s in seqs) if (s >= 1 && s < floors.Count) set.Add(s);
            if (set.Count == 0) return 0;
            var picks = new List<int>(set);
            double fall = Math.Max(0, vals[0]), half = vals[1] / 2, fade = Math.Max(0, vals[2]);
            float mx = (float)vals[3], my = (float)vals[4];

            var hits = new List<double>(); var spbs = new List<double>();
            foreach (int p in picks) { hits.Add(floors[p].entryTime); spbs.Add(60.0 / MultitrackWriter.HostBpm(ed, p)); }
            int[] lane = MultitrackLayout.DropLanes(hits, spbs, fall, fade);
            int n = 0;
            foreach (int k in lane) n = Math.Max(n, k + 1);
            var drops = new string[n];
            for (int k = 0; k < n; k++) drops[k] = Dropper + (k + 1);
            string color = ColorUtility.ToHtmlStringRGB(ed.levelData.trackColor).ToLowerInvariant();
            var picked = new HashSet<int>(picks);
            int first = picks[0], last = picks[picks.Count - 1];

            using (new SaveStateScope(ed))
            {
                ed.events.RemoveAll(e => e != null && picked.Contains(e.floor) && e.eventType == LevelEventType.MoveDecorations && Str(e, "eventTag") == EventTag);
                Obj(ed, first, Marker, TrackStyle.Neon, new Vector2(mx, my), 999, color);
                for (int k = 0; k < n; k++)
                    Obj(ed, first, drops[k], TrackStyle.Standard, new Vector2(mx, my + 1 + (float)half), 4 - k, color);

                Add(ed, first, Marker, -180 * (fall + 1), 1, "opacity", 100f);
                Add(ed, first, string.Join(" ", drops), -180 * (fall + 1), 0, "positionOffset", new Vector2(float.NaN, (float)half));
                for (int i = 0; i < picks.Count; i++)
                {
                    int f = picks[i];
                    string t = drops[lane[i]];
                    Add(ed, f, t, -180 * fall, 0, "opacity", 100f);
                    Add(ed, f, t, -180 * fall, fall, "positionOffset", new Vector2(0f, (float)-half));
                    Add(ed, f, t, 0, fade, "opacity", 0f);
                    Add(ed, f, t, 180 * fade, 0, "positionOffset", new Vector2(float.NaN, (float)half));
                }
                Add(ed, last, Marker, 180 * fade, 1, "opacity", 0f);
                try { ed.ApplyEventsToFloors(); } catch { }
            }
            Notify(ed, string.Format(Loc.T("Beat drops on {0} tiles ({1} droppers)"), picks.Count, n));
            return picks.Count;
        }

        private static void Add(scnEditor ed, int floor, string tag, double offset, double beats, string key, object v)
        {
            var e = MultitrackInsertWriter.Move(floor, tag, offset, beats, Ease.Linear, key, v);
            e["eventTag"] = EventTag;
            ed.events.Add(e);
        }

        // The tagged object, made when missing; its look follows this run's values either way.
        private static void Obj(scnEditor ed, int floor, string tag, TrackStyle style, Vector2 pos, int depth, string color)
        {
            LevelEvent d = null;
            foreach (var x in ed.levelData.decorations)
                if (x != null && x.eventType == LevelEventType.AddObject && MultitrackLayout.HasToken(Str(x, "tag"), tag)) { d = x; break; }
            bool add = d == null;
            if (add)
            {
                d = new LevelEvent(floor, LevelEventType.AddObject);
                d["tag"] = tag;
                d["objectType"] = ObjectDecorationType.Floor;
            }
            d["trackType"] = FloorDecorationType.Midspin;
            d["trackAngle"] = 180f;
            d["rotation"] = -90f;
            d["lockRotation"] = true;
            d["lockScale"] = true;
            d["relativeTo"] = DecPlacementType.Camera;
            d["parallax"] = Vector2.zero;
            d["trackOpacity"] = 0f;
            d["trackColorType"] = TrackColorType.Single;
            d["trackColor"] = color;
            d["trackStyle"] = style;
            d["position"] = pos;
            d["scale"] = new Vector2(100f, 100f);
            d["depth"] = depth;
            if (add) ed.AddDecoration(d, -1);
            else ed.UpdateDecorationObject(d);
        }

        // A beat drops object: the marker or a numbered dropper (the decoration menu's folder).
        internal static bool Owns(string tag)
        {
            foreach (var t in (tag ?? "").Split(' '))
            {
                if (t == Marker) return true;
                if (t.Length <= Dropper.Length || !t.StartsWith(Dropper, StringComparison.Ordinal)) continue;
                bool digits = true;
                for (int i = Dropper.Length; i < t.Length; i++) digits &= char.IsDigit(t[i]);
                if (digits) return true;
            }
            return false;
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
