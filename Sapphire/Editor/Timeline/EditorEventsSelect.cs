using System.Collections.Generic;
using ADOFAI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* The timeline's part in Select events (its button, clicks on marks, the box) and the event groups'
       bars over the lanes. */
    internal static partial class EditorEvents
    {
        private static RoundedRectGraphic _selectBtnBg;

        // The picks changed: marks are painted white when picked.
        internal static void RepaintMarks() => _viewDirty = true;
        // Events came, went or moved.
        internal static void RefreshLanes() { _tlSig = 0; _scanCooldown = 0; _viewDirty = true; }

        private static void BuildSelectButton(Transform parent)
        {
            var go = new GameObject("SelectBtn", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 0.5f);
            _viewItems.Add(r);
            _selectBtnBg = go.AddComponent<RoundedRectGraphic>();
            _selectBtnBg.Radius = Theme.Corner;
            _selectBtnBg.color = Theme.ButtonBg;
            _selectBtnBg.raycastTarget = true;
            Theme.SuiteTint(go.AddComponent<Button>());   // hover only; ClickHandler acts
            var t = MakeGlyph(go.transform, Loc.T("Select"), 12);
            t.color = Theme.Text;
            Track(r, t);
            ClickHandler.Attach(go, EventSelect.Toggle);
            HoverTip.Attach(go, () => Loc.T("Select events: click tiles and marks to add or remove them, drag a box here")
                + " (" + Keybinds.Label(Bind.SelectEvents) + ")");
        }

        // ── clicks and the box ──

        private static bool _boxOn;
        private static float _boxFrac, _boxY;   // where it started: song position, distance from the lanes' top
        private static RectTransform _box;

        private static void PressSelecting(scnEditor ed, List<scrFloor> floors, LevelEvent hit, int lane, float frac, float yFromTop, bool single = false)
        {
            if (hit == null) { _boxOn = true; _boxFrac = frac; _boxY = yFromTop; return; }
            // Outside the keyframe modes a tile's events of one lane share one mark; a track's bar is one event.
            var evs = new List<LevelEvent>();
            if (KeyframeMode || single) evs.Add(hit);
            else foreach (var kv in _laneEvents[lane]) if (kv.Value.floor == hit.floor) evs.Add(kv.Value);
            EventSelect.FlipMarks(evs);
            if (hit.floor >= 0 && hit.floor < floors.Count) try { ed.SelectFloor(floors[hit.floor], false); } catch { }
        }

        // True while the box is drawn or just let go: the rest of the pointer handling waits.
        private static bool TickBox(scnEditor ed, List<scrFloor> floors, Vector2 mouse, bool playing)
        {
            if (!_boxOn) return false;
            Vector2 p;
            if (playing || !EventSelect.On || _laneEvents == null
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(_markerArea, mouse, null, out p))
            { EndBox(); return false; }
            var rect = _markerArea.rect;
            float w = Mathf.Max(1f, rect.width);
            float frac = _viewStart + Mathf.Clamp01((p.x - rect.xMin) / w) / _zoom;
            float y = Mathf.Clamp(rect.yMax - p.y, 0f, rect.height);
            float f0 = Mathf.Min(_boxFrac, frac), f1 = Mathf.Max(_boxFrac, frac);
            float y0 = Mathf.Min(_boxY, y), y1 = Mathf.Max(_boxY, y);
            float x0 = Mathf.Clamp((f0 - _viewStart) * _zoom * w, 0f, w), x1 = Mathf.Clamp((f1 - _viewStart) * _zoom * w, 0f, w);
            bool drag = (f1 - f0) * _zoom * w > 4f || y1 - y0 > 4f;
            if (Input.GetMouseButton(0))
            {
                if (_box == null) MakeBox();
                if (_box.gameObject.activeSelf != drag) _box.gameObject.SetActive(drag);
                _box.anchoredPosition = new Vector2(x0, -y0);
                _box.sizeDelta = new Vector2(x1 - x0, y1 - y0);
                return true;
            }
            EndBox();
            if (!drag)
            {
                // A plain click still moves the playhead.
                int at = FloorAtFrac(frac);
                if (at >= 0 && at < floors.Count) try { ed.SelectFloor(floors[at], true); } catch { }
                return true;
            }
            var evs = new List<LevelEvent>();
            for (int i = 0; i < _laneEvents.Length && i < _lanes.Count; i++)
            {
                float top = LaneTop(i);
                if (BoxTracks(i, f0, f1, y0, y1, evs)) continue;
                if (top > y1 || top + LaneHOf(i) < y0) continue;
                foreach (var kv in _laneEvents[i])
                {
                    if (kv.Key > f1) break;   // sorted by start
                    if ((KeyframeMode ? CamDurationFracEnd(kv.Value, kv.Key) : kv.Key) >= f0) evs.Add(kv.Value);
                }
            }
            EventSelect.FlipMarks(evs);
            // As a click does: the panels follow to a tile that has some of them.
            var got = evs.Find(EventSelect.Has);
            if (got != null && got.floor >= 0 && got.floor < floors.Count) try { ed.SelectFloor(floors[got.floor], false); } catch { }
            return true;
        }

        private static void EndBox()
        {
            _boxOn = false;
            if (_box != null && _box.gameObject.activeSelf) _box.gameObject.SetActive(false);
        }

        private static void MakeBox()
        {
            var go = new GameObject("SelectBox", typeof(RectTransform));
            go.transform.SetParent(_markerArea, false);
            _box = (RectTransform)go.transform;
            _box.anchorMin = _box.anchorMax = _box.pivot = new Vector2(0f, 1f);
            var g = go.AddComponent<RoundedRectGraphic>();
            var c = Theme.Accent;
            g.Radius = 2f; g.color = new Color(c.r, c.g, c.b, 0.18f);
            g.BorderWidth = 1f; g.BorderColor = new Color(c.r, c.g, c.b, 0.9f);
            g.raycastTarget = false;
        }

        // ── the groups' bars ──

        private const float GroupRowH = 15f;
        private const int GroupRows = 3;

        private sealed class GroupBar { public RectTransform Rt; public RoundedRectGraphic Bg; public TextMeshProUGUI Text; public float From, To; public int Row; public string Id; }

        private static readonly List<GroupBar> _groupBars = new List<GroupBar>();
        private static RectTransform _groupBand;
        private static int _groupVersion = -1, _groupRows, _groupSelVersion = -1;
        private static float _groupView = -1f, _groupZoom, _groupW, _groupTop;

        private static float GroupBandH() => _groupRows > 0 ? _groupRows * GroupRowH + 3f : 0f;

        private static void DisposeGroupBars()
        {
            _groupBars.Clear(); _groupBand = null; _box = null; _boxOn = false;
            _groupVersion = -1; _groupRows = 0;
        }

        private static void TickGroupBars(scnEditor ed)
        {
            var all = EventGroups.All(ed);
            if (EventGroups.Version != _groupVersion)
            {
                _groupVersion = EventGroups.Version;
                int rows = LayGroups(all);
                _groupView = -1f;
                if (rows != _groupRows) { _groupRows = rows; RefreshLanes(); return; }   // the lanes make room first
            }
            if (_groupRows == 0) { if (_groupBand != null && _groupBand.gameObject.activeSelf) _groupBand.gameObject.SetActive(false); return; }
            if (_groupBand == null) MakeGroupBand();
            if (!_groupBand.gameObject.activeSelf) { _groupBand.gameObject.SetActive(true); _groupView = -1f; }

            float w = _markerArea.rect.width;
            if (_groupView == _viewStart && _groupZoom == _zoom && _groupW == w && _groupTop == _lastInspH
                && _groupSelVersion == EventSelect.Version && _groupTime == _totalTime) return;
            bool retime = _groupTime != _totalTime;
            _groupView = _viewStart; _groupZoom = _zoom; _groupW = w; _groupTop = _lastInspH;
            _groupSelVersion = EventSelect.Version; _groupTime = _totalTime;
            if (retime) LayGroups(all);
            _groupBand.offsetMin = new Vector2(HeaderW + 6f, -StripPad - _lastInspH - GroupBandH());
            _groupBand.offsetMax = new Vector2(-StripPad, -StripPad - _lastInspH);
            foreach (var b in _groupBars)
            {
                float x = (b.From - _viewStart) * _zoom * w;
                float bw = Mathf.Max(14f, (b.To - b.From) * _zoom * w);
                bool on = b.Id != null && x < w && x + bw > 0f;
                if (b.Rt.gameObject.activeSelf != on) b.Rt.gameObject.SetActive(on);
                if (!on) continue;
                b.Rt.anchoredPosition = new Vector2(x, -b.Row * GroupRowH);
                b.Rt.sizeDelta = new Vector2(bw, GroupRowH - 2f);
                // the name stays in sight while its bar runs off the left edge
                b.Text.rectTransform.offsetMin = new Vector2(Mathf.Clamp(-x, 0f, Mathf.Max(0f, bw - 30f)) + 5f, 0f);
                var g = all.Find(k => k.Id == b.Id);
                bool picked = g != null && g.Events.Count > 0 && g.Events.TrueForAll(EventSelect.Has);
                b.Bg.BorderWidth = picked ? 1.5f : 0f;
            }
        }
        private static double _groupTime = -1.0;

        // Each group on the first row with room from its first tile to its last; returns the rows used.
        // ponytail: a fourth overlapping group shares the last row; the Groups window lists them all.
        private static int LayGroups(List<EventGroups.Group> all)
        {
            if (all.Count > 0 && _groupBand == null) MakeGroupBand();
            var free = new float[GroupRows];
            for (int i = 0; i < GroupRows; i++) free[i] = -1f;
            int used = 0;
            for (int i = 0; i < all.Count; i++)
            {
                var g = all[i];
                if (i == _groupBars.Count) _groupBars.Add(MakeGroupBar());
                var b = _groupBars[i];
                b.Id = g.Id;
                b.From = Mathf.Max(0f, FracOfFloor(g.First));
                b.To = Mathf.Max(b.From, FracOfFloor(g.Last));
                b.Row = GroupRows - 1;
                for (int r = 0; r < GroupRows; r++) if (free[r] < b.From) { b.Row = r; break; }
                free[b.Row] = Mathf.Max(free[b.Row], b.To);
                used = Mathf.Max(used, b.Row + 1);
                var c = g.Color; c.a = g.On ? 0.62f : 0.22f;
                b.Bg.color = c;
                b.Text.text = g.Name;
            }
            for (int i = all.Count; i < _groupBars.Count; i++) { _groupBars[i].Id = null; _groupBars[i].Rt.gameObject.SetActive(false); }
            return used;
        }

        private static void MakeGroupBand()
        {
            var go = new GameObject("Groups", typeof(RectTransform));
            go.transform.SetParent(_stripRect, false);
            _groupBand = (RectTransform)go.transform;
            _groupBand.anchorMin = new Vector2(0f, 1f); _groupBand.anchorMax = new Vector2(1f, 1f);
            _groupBand.pivot = new Vector2(0f, 1f);
            go.AddComponent<RectMask2D>();
        }

        private static GroupBar MakeGroupBar()
        {
            var b = new GroupBar();
            var go = new GameObject("Group", typeof(RectTransform));
            go.transform.SetParent(_groupBand, false);
            b.Rt = (RectTransform)go.transform;
            b.Rt.anchorMin = b.Rt.anchorMax = b.Rt.pivot = new Vector2(0f, 1f);
            b.Bg = go.AddComponent<RoundedRectGraphic>();
            b.Bg.Radius = 3f; b.Bg.BorderColor = Color.white; b.Bg.raycastTarget = true;
            var tGo = new GameObject("Name", typeof(RectTransform));
            tGo.transform.SetParent(go.transform, false);
            var tr = (RectTransform)tGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(5f, 0f); tr.offsetMax = new Vector2(-3f, 0f);
            b.Text = UIBuilder.Tmp(tGo, "", 10f, TextAnchor.MiddleLeft, Color.white);
            b.Text.enableWordWrapping = false;
            b.Text.overflowMode = TextOverflowModes.Truncate;
            b.Text.raycastTarget = false;
            ClickHandler.Attach(go, () =>
            {
                var ed = scnEditor.instance;
                var g = b.Id != null && ed != null && !ed.playMode ? EventGroups.Get(ed, b.Id) : null;
                if (g != null) EventSelect.PickGroup(ed, g);
            });
            HoverTip.Attach(go, () =>
            {
                var g = b.Id != null ? EventGroups.Get(scnEditor.instance, b.Id) : null;
                return g == null ? "" : g.Name + "\n" + string.Format(Loc.T("{0} events on {1} tiles"), g.Events.Count, g.Tiles)
                    + "\n" + Loc.T("Click to pick its events; Shift+click adds them");
            });
            return b;
        }
    }
}
