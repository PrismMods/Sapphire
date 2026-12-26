using System.Collections.Generic;
using ADOFAI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sapphire
{
    /* EVENTS mode: a category lane opens into tracks under it. Each event type gets its own
       track (more when its events overlap in time), and every event is a bar as long as it
       lasts. The lane's own row shrinks to its name and arrow and draws no marks while open. */
    internal static partial class EditorEvents
    {
        private struct TrackBar { public float From, To; public int Track; public LevelEvent Evt; }

        private sealed class LaneTracks
        {
            public readonly List<TrackBar> Bars = new List<TrackBar>();
            // The first track of each event type, top to bottom.
            public readonly List<KeyValuePair<int, LevelEventType>> Types = new List<KeyValuePair<int, LevelEventType>>();
            public int Count;
        }

        // Open lanes by category, so a rebuild keeps them. This session only.
        private static readonly HashSet<int> _openCats = new HashSet<int>();
        /* A lane shown alone (solo) is always open, with no arrow. Solo never touches _openCats, so
           leaving it puts every lane back as the user had it. */
        private static bool LaneOpen(int key) => Soloed || _openCats.Contains(key);
        private static LaneTracks[] _laneTracks;   // per lane; null = closed
        private const int TrackH = 18, MinTrackH = 5;
        private static int _trackH = TrackH;   // what the strip's cap allows; a tall lane's tracks are taller (TrackHOf)
        private const float OpenRowH = 20f;    // an open lane's own row
        private const float TwistyW = 14f;

        private static LaneTracks TracksOf(int i) =>
            TlMode == 0 && _laneTracks != null && i >= 0 && i < _laneTracks.Length ? _laneTracks[i] : null;

        // The room under lane i that is not the lane itself: CAM's keyframe sub-row, or an open lane's tracks.
        private static float SubH(int i)
        {
            if (CamMode) return i == _expandedLane ? SubRowH : 0f;
            var lt = TracksOf(i);
            return lt != null ? lt.Count * TrackHOf(i) : 0f;
        }

        // An open lane keeps the height it had closed when that is more than its tracks need: they share it.
        private static int TrackHOf(int i)
        {
            var lt = TracksOf(i);
            if (lt == null || lt.Count == 0) return _trackH;
            return Mathf.Max(_trackH, (int)((LaneFullH(i) - OpenRowH) / lt.Count));
        }

        private static float SubTotalH()
        {
            float h = 0f;
            for (int i = 0; i < _lanes.Count; i++) h += SubH(i);
            return h;
        }

        private static double Num(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0.0;
            try
            {
                double x = System.Convert.ToDouble(v);
                return double.IsNaN(x) || double.IsInfinity(x) ? 0.0 : x;
            }
            catch { return 0.0; }
        }

        /* Where an event starts and ends on the song axis. The start follows angleOffset as the
           game's ffxPlusBase.SetStartTime does (180° = one beat at the tile's speed); "duration" is
           in beats at that speed. Hold, Pause and Free Roam read "duration" as their own tile's
           extra length instead, so their bar is the tile. An event with no duration has no length. */
        private static void EventSpan(LevelEvent e, out float from, out float to)
        {
            from = to = FracOfFloor(e.floor);
            int fl = e.floor;
            if (_timePrefix == null || _tileBpmPrefix == null || _totalTime <= 0.001
                || fl < 0 || fl >= _timePrefix.Length || fl >= _tileBpmPrefix.Length) return;
            if (e.eventType == LevelEventType.Hold || e.eventType == LevelEventType.Pause
                || e.eventType == LevelEventType.FreeRoam)
            {
                if (fl + 1 < _timePrefix.Length) to = Mathf.Max(from, FracOfFloor(fl + 1));
                return;
            }
            Dictionary<string, object> d = null;
            try { d = EventData(e); } catch { }
            if (d == null) return;
            double spb = 60.0 / (_tileBpmPrefix[fl] > 1.0 ? _tileBpmPrefix[fl] : _levelBpm);
            double t0 = _timePrefix[fl] + Num(d, "angleOffset") / 180.0 * spb;
            double t1 = t0 + System.Math.Max(0.0, Num(d, "duration")) * spb;
            from = Mathf.Clamp01((float)(t0 / _totalTime));
            to = Mathf.Clamp01((float)(t1 / _totalTime));
        }

        /* Runs once _lanes is final and before the strip's geometry: the tracks are part of its
           height. room: what the strip's cap leaves for tracks, canvas units. */
        private static void BuildTracks(List<LevelEvent> events, int len, float room)
        {
            _laneTracks = null;
            _trackH = TrackH;
            if (TlMode != 0 || (!Soloed && _openCats.Count == 0)) return;
            _laneTracks = new LaneTracks[_lanes.Count];
            int total = 0, open = 0;
            for (int i = 0; i < _lanes.Count; i++)
            {
                if (!LaneOpen((int)_lanes[i])) continue;
                _laneTracks[i] = PackLane(events, len, _lanes[i]);
                total += _laneTracks[i].Count;
                open++;
            }
            if (total == 0) return;
            room = Mathf.Max(MinTrackH, room);
            _trackH = Mathf.Clamp((int)(room / total), MinTrackH, TrackH);
            if (total * MinTrackH <= room) return;
            /* ponytail: more tracks than the strip's cap holds at the smallest track height. Each
               open lane keeps its share and the rest lands on its last track, where bars can
               overlap. Scroll the tracks instead if a level ever gets here. */
            int cap = Mathf.Max(1, (int)(room / MinTrackH) / open);
            for (int i = 0; i < _laneTracks.Length; i++)
            {
                var lt = _laneTracks[i];
                if (lt == null || lt.Count <= cap) continue;
                lt.Count = cap;
                for (int k = 0; k < lt.Bars.Count; k++)
                {
                    var b = lt.Bars[k];
                    if (b.Track < cap) continue;
                    b.Track = cap - 1;
                    lt.Bars[k] = b;
                }
                lt.Types.RemoveAll(t => t.Key >= cap);
            }
        }

        private static LaneTracks PackLane(List<LevelEvent> events, int len, LevelEventCategory cat)
        {
            var lt = new LaneTracks();
            var bars = lt.Bars;
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                // The same events the lane's own row shows.
                if (e == null || e.floor < 0 || e.floor >= len
                    || e.eventType == LevelEventType.Twirl || EventFolders.IsMarker(e)
                    || PrimaryCategory(e) != cat) continue;
                TrackBar b;
                b.Evt = e; b.Track = 0;
                EventSpan(e, out b.From, out b.To);
                bars.Add(b);
            }
            // By type in the game's own order, so a new event never reshuffles the rows; then by start.
            bars.Sort((a, b) =>
            {
                int c = ((int)a.Evt.eventType).CompareTo((int)b.Evt.eventType);
                if (c == 0) c = a.From.CompareTo(b.From);
                return c != 0 ? c : a.To.CompareTo(b.To);
            });
            int n = bars.Count;
            var from = new float[n]; var to = new float[n]; var type = new int[n]; var track = new int[n];
            for (int i = 0; i < n; i++) { from[i] = bars[i].From; to[i] = bars[i].To; type[i] = (int)bars[i].Evt.eventType; }
            var firsts = new List<KeyValuePair<int, int>>();
            lt.Count = TrackPack.Pack(from, to, type, track, firsts);
            for (int i = 0; i < n; i++) { var b = bars[i]; b.Track = track[i]; bars[i] = b; }
            foreach (var f in firsts) lt.Types.Add(new KeyValuePair<int, LevelEventType>(f.Key, (LevelEventType)f.Value));
            return lt;
        }

        // Painted after the lanes' own marks, into the rows under each open lane.
        private static void PaintTracks(Color32[] px, int texH, float vs, float invSpan, float viewEnd)
        {
            var wash = new Color32(255, 255, 255, 10);
            for (int lane = 0; lane < _lanes.Count; lane++)
            {
                var lt = TracksOf(lane);
                if (lt == null) continue;
                var c = CategoryColor(_lanes[lane]);
                byte cr = (byte)(c.r * 255), cg = (byte)(c.g * 255), cb = (byte)(c.b * 255);
                int top = texH - TexLaneTop(lane) - TexRowsOf(lane);   // one past the tracks' top row
                int th = TrackHOf(lane);
                // A faint wash under every other event type, so its tracks read as one group.
                for (int k = 1; k < lt.Types.Count; k += 2)
                {
                    int t1 = k + 1 < lt.Types.Count ? lt.Types[k + 1].Key : lt.Count;
                    int yLo = Mathf.Max(0, top - t1 * th), yHi = Mathf.Min(texH, top - lt.Types[k].Key * th);
                    for (int y = yLo; y < yHi; y++)
                    {
                        int row = y * TexW;
                        for (int x = 0; x < TexW; x++)
                            if (px[row + x].a == 0) px[row + x] = wash;
                    }
                }
                for (int i = 0; i < lt.Bars.Count; i++)
                {
                    var b = lt.Bars[i];
                    if (b.To < vs || b.From > viewEnd) continue;
                    int yHi = top - b.Track * th - 1, yLo = yHi - (th - 2);   // rows [yLo, yHi)
                    if (yLo < 0 || yHi > texH) continue;
                    bool on = b.Evt.active;
                    var col = EventSelect.Has(b.Evt) ? new Color32(255, 255, 255, 255)
                        : new Color32(cr, cg, cb, on ? (byte)255 : (byte)90);
                    var body = new Color32(col.r, col.g, col.b, on ? (byte)120 : (byte)45);
                    int x0 = Mathf.Clamp((int)((b.From - vs) * invSpan * (TexW - 4)), 0, TexW - 4);
                    int x1 = Mathf.Clamp((int)((b.To - vs) * invSpan * (TexW - 4)), x0, TexW - 4);
                    for (int y = yLo; y < yHi; y++)
                    {
                        int row = y * TexW;
                        // No length: the same tick the lane's own row draws.
                        px[row + x0] = col;
                        px[row + x0 + 1] = col;
                        if (x1 <= x0 + 2) { px[row + x0 + 2] = col; continue; }
                        for (int x = x0 + 2; x < x1; x++) px[row + x] = body;
                        px[row + x1] = col;   // end cap
                    }
                }
            }
        }

        // The bar under the pointer. ySub: distance below the lane's own row, canvas units.
        private static LevelEvent TrackHit(int lane, float ySub, float frac, float tol)
        {
            var lt = TracksOf(lane);
            if (lt == null || ySub < 0f) return null;
            int track = (int)(ySub / TrackHOf(lane));
            LevelEvent best = null;
            float bestStart = float.NegativeInfinity;
            for (int i = 0; i < lt.Bars.Count; i++)
            {
                var b = lt.Bars[i];
                if (b.Track != track || frac < b.From - tol || frac > b.To + tol || b.From < bestStart) continue;
                best = b.Evt; bestStart = b.From;
            }
            return best;
        }

        // The Select events box over an open lane's tracks: every bar it touches. False: the lane is closed.
        private static bool BoxTracks(int lane, float f0, float f1, float y0, float y1, List<LevelEvent> evs)
        {
            var lt = TracksOf(lane);
            if (lt == null) return false;
            float top = LaneTop(lane) + LaneHOf(lane);
            int th = TrackHOf(lane);
            for (int i = 0; i < lt.Bars.Count; i++)
            {
                var b = lt.Bars[i];
                float y = top + b.Track * th;
                if (y > y1 || y + th < y0 || b.From > f1 || b.To < f0) continue;
                evs.Add(b.Evt);
            }
            return true;
        }

        // ── lane heights: the one-lane view's own, and the reset ──

        private const int SoloKeys = 1 << 20;   // LaneKey's offset in the one-lane view
        /* The one-lane (solo) view and the all-lanes view each keep their own strip height, as
           they keep their own lane heights (LaneKey). Which one is loaded, and the other's height. */
        private static bool _soloHeights;
        private static float _otherStripH;

        // From the rebuild, once solo is settled: on a change of view the strip takes the height that view had.
        private static void SyncViewHeights()
        {
            if (Soloed == _soloHeights || _stripRect == null) return;
            _soloHeights = Soloed;
            float h = _stripRect.sizeDelta.y;   // the view being left, as it stands
            // The first time in a view there is nothing to restore: it starts at this one's height.
            if (_otherStripH > 0f) { _userStripH = _otherStripH; _keepStripH = true; }
            _otherStripH = h;
        }

        // Every lane of this view back to the default height, so they are all equal again.
        private static void ResetLaneHeights()
        {
            for (int i = 0; i < _lanes.Count; i++) _laneExtra.Remove(LaneKey(i));
            _laneHExtra = 0f;
            _userStripH = 0f; _keepStripH = false;
            _tlSig = 0; _scanCooldown = 0; _viewDirty = true;
        }

        private static void TickLaneKeys()
        {
            if (UI.FieldNav.Typing || UI.ConfirmBox.OwnsKeys) return;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)) return;
            if (Keybinds.Down(Bind.LaneHeights)) ResetLaneHeights();
        }

        // In the header beside the zoom buttons.
        private static void BuildLaneResetButton(Transform parent)
        {
            var go = new GameObject("LaneReset", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 0.5f);
            r.sizeDelta = new Vector2(CtrlH, CtrlH);
            _viewItems.Add(r);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.ButtonBg;
            bg.raycastTarget = true;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            UI.Theme.SuiteTint(btn);
            btn.onClick.AddListener(ResetLaneHeights);
            btn.onClick.AddListener(Deselect);
            MakeGlyph(go.transform, "☰", 13).color = UI.Theme.Text;
            UI.HoverTip.Attach(go, () => Loc.T("Reset lane heights: every lane back to the default height")
                + " (" + Keybinds.Label(Bind.LaneHeights) + ")");
        }

        // The lane's open/close arrow, at the left of its name row, and the tracks' type names under it.
        private static void BuildLaneTracksUi(GameObject row, int i)
        {
            if (!Soloed) BuildLaneArrow(row, i);
            BuildTrackNames(row, i);
        }

        private static void BuildLaneArrow(GameObject row, int i)
        {
            int key = (int)_lanes[i];
            bool open = LaneOpen(key);
            var go = new GameObject("Open", typeof(RectTransform));
            go.transform.SetParent(row.transform, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = new Vector2(0f, 0f); r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = Vector2.zero;
            r.sizeDelta = new Vector2(TwistyW, 0f);
            var hit = go.AddComponent<Image>();
            hit.color = Color.clear;
            hit.raycastTarget = true;
            hit.raycastPadding = new Vector4(0f, 4.5f, 0f, 4.5f);   // the lane boundaries stay the grips'
            UI.ClickHandler.Attach(go, () =>
            {
                if (!_openCats.Remove(key)) _openCats.Add(key);
                _tlSig = 0; _scanCooldown = 0; _viewDirty = true;
            });
            UI.HoverTip.Attach(go, open ? Loc.T("Hide this lane's tracks") : Loc.T("Show every event on its own track"));

            var glyphGo = new GameObject("Glyph", typeof(RectTransform));
            glyphGo.transform.SetParent(go.transform, false);
            var gr = (RectTransform)glyphGo.transform;
            gr.anchorMin = gr.anchorMax = new Vector2(0.5f, 0.5f);
            gr.sizeDelta = new Vector2(16f, 16f);
            gr.anchoredPosition = new Vector2(0f, open ? -2f : 0f);
            gr.localEulerAngles = new Vector3(0f, 0f, open ? -90f : 0f);
            var g = glyphGo.AddComponent<TextMeshProUGUI>();
            g.font = UI.Theme.TmpFont;
            g.fontSize = 15;
            g.fontStyle = FontStyles.Bold;
            g.color = CategoryColor(_lanes[i]);
            g.alignment = TextAlignmentOptions.Center;
            g.raycastTarget = false;
            g.text = "›";
        }

        private static void BuildTrackNames(GameObject row, int i)
        {
            var lt = TracksOf(i);
            if (lt == null) return;
            int th = TrackHOf(i);
            for (int k = 0; k < lt.Types.Count; k++)
            {
                int t0 = lt.Types[k].Key;
                float h = ((k + 1 < lt.Types.Count ? lt.Types[k + 1].Key : lt.Count) - t0) * th;
                if (h < 9f) continue;   // too thin to read
                var nameGo = new GameObject("Track", typeof(RectTransform));
                nameGo.transform.SetParent(row.transform, false);
                // Hung from the row's bottom edge, so a lane-height drag carries them along.
                var nr = (RectTransform)nameGo.transform;
                nr.anchorMin = new Vector2(0f, 0f); nr.anchorMax = new Vector2(1f, 0f);
                nr.pivot = new Vector2(0.5f, 1f);
                nr.anchoredPosition = new Vector2(0f, -t0 * th);
                nr.sizeDelta = new Vector2(0f, Mathf.Min(h, Mathf.Max(th, TrackH)));   // on the type's first track
                var t = nameGo.AddComponent<TextMeshProUGUI>();
                t.font = UI.Theme.TmpFont;
                t.fontSize = 11;
                var tc = CategoryColor(_lanes[i]);
                t.color = new Color(tc.r, tc.g, tc.b, 0.8f);
                t.alignment = TextAlignmentOptions.Right;
                t.margin = new Vector4(LabelPad, 0f, LabelPad, 0f);
                t.enableWordWrapping = false;
                t.overflowMode = TextOverflowModes.Overflow;
                t.raycastTarget = false;
                t.text = EditorEventSelector.TypeName((int)lt.Types[k].Value);
                _laneNames.Add(t);   // the name column fits these too
            }
        }
    }
}
