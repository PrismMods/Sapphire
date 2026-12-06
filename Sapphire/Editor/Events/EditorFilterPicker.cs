using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* The filter manager: SetFilterAdvanced's ~300-entry dropdown as a searchable, category-split
       list, plus the tile's filter events, pinned to the left sidebar for as long as the timeline
       is in FILTER mode; the highlighted event's settings are pinned to the right sidebar. That
       mode is its layout: both columns' other tabs, the event palette and the decoration panel
       are hidden (PanelKit.Hide), not closed, so leaving FILTER shows them exactly as they were.
       It follows the selected tile and needs no other panel: events are added, picked, edited and
       deleted here. Opening it adds nothing; the first filter picked on a tile without a filter
       event adds one.

       A "Filters…" chip still rides the game's inspector when the vanilla panel shows a filter
       event. The filter list is enumerated from the game assembly at runtime (every
       CameraFilterPack_* MonoBehaviour), so game updates that add filters need nothing. */
    internal static class EditorFilterPicker
    {
        private static readonly PanelKit K = new PanelKit("SapphireFilterManager", 906, PanelKit.PaletteW, focusable: true) { Pinned = true };
        private static readonly PanelKit KS = new PanelKit("SapphireFilterSettings", 906, PanelKit.PaletteW, focusable: true) { Pinned = true };
        private const float Pad = PanelKit.Pad, RowH = PanelKit.RowH, Gap = PanelKit.Gap;

        private static bool _open, _tabReg, _filterMode;
        private static ADOFAI.LevelEvent _target;   // event the list applies to; null until one exists
        private static int _targetCheckCd;          // frames until the next _target liveness check
        private static int _floor = -1;             // tile whose filter events are listed
        private static int _selSeen = int.MinValue; // last selected tile seen, to follow the selection
        private static string _search = "";
        private static string _category;            // null = All
        private static long _sig = long.MinValue;
        private static int _sigCd;
        private static float _gridTop;              // where the list starts; typing re-lays only the list
        private static readonly List<GameObject> _gridCells = new List<GameObject>();
        private static string _lastError;

        private static readonly Dictionary<string, string> _paramCache = new Dictionary<string, string>();
        private static readonly Dictionary<string, List<string>> _paramKeysCache = new Dictionary<string, List<string>>();

        // (fullTypeName, category, displayName), sorted
        private static List<(string full, string cat, string name)> _filters;
        private static List<(string full, string cat, string name)> _legacyFilters;
        private static bool _legacyMode; // SetFilter (Filter enum) vs SetFilterAdvanced
        private static List<(string full, string cat, string name)> Active =>
            _legacyMode ? _legacyFilters : _filters;

        // The filter choice is the list and the filter_* overrides are the parameter rows below.
        private static readonly EventRows.Ctx _ctx = new EventRows.Ctx
        {
            MarkDirty = () => _sig = long.MinValue,
            AfterCommit = EditorEventPanel.EventAfterCommit,
            Has = key => key != "filter" && key != "filterProperties",
            LabelBeside = true,
        };

        internal static bool IsOpen => _open;
        internal static PanelKit Kit => K;

        // Pinned: the rail can't close it; only leaving FILTER mode does (Close).
        internal static void SetOpen(bool v)
        {
            if (v && !_open) { _open = true; _sig = long.MinValue; }
        }

        private static void Close()
        {
            _open = false;
            _sig = long.MinValue;
            FilterPreview.Set(false);
        }

        // FILTER mode's layout: the manager alone on the left, its settings alone on the right,
        // and no palette, decorations or event settings floating either.
        private static bool HideInFilterMode(PanelKit k, int side) =>
            _open && _filterMode && k != K && k != KS
            && (side != 0 || k == EditorEventSelector.Kit || k == EditorDecoMenu.Kit || k == EditorEventPanel.Kit);

        private static bool Available()
        {
            if (MainClass.Settings == null || !MainClass.EditorSuiteOn) return false;
            try { var ed = scnEditor.instance; return ed != null && !ed.playMode; } catch { return false; }
        }

        // Rail tabs only while open, the one tab left on each side in FILTER mode.
        private static void EnsureTab()
        {
            if (_tabReg) return;
            _tabReg = true;
            PanelKit.RegisterTabbable(K, "Filter manager", () => _open && Available(), () => _open, SetOpen, true, 1);
            PanelKit.RegisterTabbable(KS, "Filter settings", () => _open && Available(), () => _open, SetOpen, true, 2);
            PanelKit.Hide = HideInFilterMode;
        }

        internal static void Tick()
        {
            try { TickInner(); }
            catch (Exception e)
            {
                string m = e.GetType().Name + ": " + e.Message;
                if (m != _lastError) { _lastError = m; SapphireLog.Log("FilterManager: " + e); }
            }
        }

        private static void TickInner()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool inEditor = Available();
            SyncBrowseButton(ed, inEditor ? ChipEvent(ed) : null);

            // Lives with the timeline's FILTER mode; every other mode keeps the left column as it was.
            if (inEditor && (EditorEvents.TlMode == 3) != _filterMode)
            {
                _filterMode = !_filterMode;
                if (_filterMode && !_open) { _floor = SelectedSeq(ed); Open(FirstFilterEventOnTile(ed), _floor); }
                else if (!_filterMode && _open) Close();
            }

            if (!_open || !inEditor)
            {
                if (FilterPreview.On) FilterPreview.Set(false);
                K.Show(false);
                KS.Show(false);
                return;
            }
            EnsureFilters();
            FollowSelection(ed);

            /* LevelEvent has no Equals override, so List.Contains walks every event in the level
               with a virtual dispatch each; the target can only die on a user edit or undo, so a
               cadence check is as correct. A dead target falls back to the tile's first filter
               event, or none: nothing is ever added here. */
            if (_target != null && --_targetCheckCd <= 0)
            {
                _targetCheckCd = 15;
                if (!ed.events.Contains(_target)) SetTarget(FirstFilterEventOnTile(ed));
            }

            if (K.SyncWidth() | KS.SyncWidth()) _sig = long.MinValue;
            if (_sig == long.MinValue || !K.Built || --_sigCd <= 0)
            {
                _sigCd = 10;
                long s = Sig(ed);
                if (!K.Built || !KS.Built || s != _sig) { _sig = s; Build(ed); BuildSettings(ed); }
            }
            K.Show(true);
            KS.Show(true);
            K.TickScroll();
            KS.TickScroll();
            FilterPreview.Tick(ed);
        }

        internal static void Dispose()
        {
            if (FilterPreview.On) FilterPreview.Set(false);
            K.Dispose();
            KS.Dispose();
            _gridCells.Clear();
            _open = false; _target = null; _sig = long.MinValue;
            _filterMode = false;   // still in FILTER mode after a rebuild: reopens on the next tick
            if (_canvasGo != null) UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null; _canvasRect = null; _browseBtnGo = null;
        }

        internal static void Open(ADOFAI.LevelEvent evt) => Open(evt, evt != null ? evt.floor : -1);

        /* `floor` lets the manager open on a tile with no filter event yet; it lists none and the
           first pick adds one there. Opened from outside FILTER mode (event panel, palette, chip),
           it switches the timeline there, since the manager only lives in that mode. */
        internal static void Open(ADOFAI.LevelEvent evt, int floor)
        {
            EnsureFilters();
            EnsureTab();
            if (EditorEvents.TlMode != 3) EditorEvents.SetMode(3);
            _filterMode = true;
            _floor = evt != null ? evt.floor : floor;
            _selSeen = SelectedSeq(scnEditor.instance);
            _search = ""; _category = null;
            SetTarget(evt);
            _open = true;
            _sig = long.MinValue;
            K.BringToFront();
        }

        private static int SelectedSeq(scnEditor ed)
        {
            try { if (ed != null && ed.selectedFloors != null && ed.selectedFloors.Count > 0) return ed.selectedFloors[0].seqID; }
            catch { }
            return -1;
        }

        private static void FollowSelection(scnEditor ed)
        {
            int sel = SelectedSeq(ed);
            if (sel < 0 || sel == _selSeen) return;
            _selSeen = sel;
            if (sel == _floor) return;
            _floor = sel;
            SetTarget(FirstFilterEventOnTile(ed));
        }

        private static void SetTarget(ADOFAI.LevelEvent evt)
        {
            _target = evt;
            _targetCheckCd = 15;
            bool legacy = evt != null && evt.eventType == ADOFAI.LevelEventType.SetFilter;
            if (legacy != _legacyMode) { _legacyMode = legacy; _category = null; }
            _sig = long.MinValue;
        }

        private static long Sig(scnEditor ed)
        {
            long s = 17;
            s = s * 31 + Mathf.RoundToInt(K.W);
            s = s * 31 + Mathf.RoundToInt(KS.W);
            s = s * 31 + _floor;
            s = s * 31 + (_category != null ? _category.GetHashCode() : 0);
            s = s * 31 + (FilterPreview.On ? 1 : 0);
            s = s * 31 + (_target != null ? RuntimeHelpers.GetHashCode(_target) : 0);
            foreach (var e in TileFilterEvents(ed))
                s = s * 31 + RuntimeHelpers.GetHashCode(e) * 7 + CurrentFilter(e).GetHashCode();
            return s;
        }

        // ── panel ──────────────────────────────────────────────────────────────
        private static void Build(scnEditor ed)
        {
            K.LblW = PanelKit.PaletteLblW;
            K.Scrollable = true;
            K.DefaultH = 560f;
            string title = Loc.T(_legacyMode ? "Filter manager (legacy)" : "Filter manager")
                         + (_floor >= 0 ? " · #" + _floor : "");
            K.Rebuild(title, null, new Vector2(80f, -120f));
            ResizeHandle.AttachAll((RectTransform)K.PanelGo.transform, true, PanelKit.PaletteMinW, PanelKit.PaletteMinH);
            if (K.DockSide != 1) K.SetDock(1);
            _gridCells.Clear();

            float y = -34f, w = K.W - Pad * 2f;

            // Play-mode look: the filters play would have on at the selected tile.
            RoundedRectGraphic pv = null;
            pv = K.Cell("◉ " + Loc.T("Preview"), Pad, y, w, RowH, () =>
            {
                FilterPreview.Set(!FilterPreview.On);
                if (pv != null) pv.color = PanelKit.Tint(FilterPreview.On);
            }, false, false, TextAnchor.MiddleLeft);
            pv.color = PanelKit.Tint(FilterPreview.On);
            HoverTip.Attach(pv.gameObject, Loc.T("Show the filters as play mode would have them at the selected tile"));
            y -= RowH + Gap * 2f;

            if (_floor < 0)
            {
                K.Status(Loc.T("Select a tile first"), y);
                K.SetHeight(y - 30f);
                return;
            }

            y = EventList(ed, y, w);
            y = FilterList(y, w);
            K.SetHeight(y);
        }

        // The right sidebar: the highlighted filter event's fields and the filter's parameters.
        private static void BuildSettings(scnEditor ed)
        {
            KS.LblW = PanelKit.PaletteLblW;
            KS.Scrollable = true;
            KS.DefaultH = 560f;
            KS.Rebuild(Loc.T("Filter settings") + (_floor >= 0 ? " · #" + _floor : ""), null, new Vector2(80f, -120f));
            ResizeHandle.AttachAll((RectTransform)KS.PanelGo.transform, true, PanelKit.PaletteMinW, PanelKit.PaletteMinH);
            if (KS.DockSide != 2) KS.SetDock(2);
            float y = -34f;
            if (_floor < 0) { KS.Status(Loc.T("Select a tile first"), y); y -= 30f; }
            else y = SettingsRows(ed, y, KS.W - Pad * 2f);
            KS.SetHeight(y);
        }

        // One row per filter event on the tile (click = edit that one, × = delete) and an add row.
        private static float EventList(scnEditor ed, float y, float w)
        {
            var events = TileFilterEvents(ed);
            if (events.Count == 0)
            {
                K.Label(Loc.T("(no filter events on this tile)"), Pad, y, w, 18f, Theme.TextMuted);
                y -= 18f + Gap;
            }
            foreach (var evt in events)
            {
                var e = evt;
                bool legacy = e.eventType == ADOFAI.LevelEventType.SetFilter;
                string cur = CurrentFilter(e);
                string disp = cur;
                foreach (var f in legacy ? _legacyFilters : _filters)
                    if (f.full == cur) { disp = f.name; break; }
                if (string.IsNullOrEmpty(disp)) disp = "—";
                var cell = K.Cell(disp + (legacy ? "  ·  SetFilter" : ""), Pad, y, w - RowH - Gap, RowH,
                    () => SetTarget(e), true, ReferenceEquals(e, _target), TextAnchor.MiddleLeft);
                Ellipsis(cell);
                var del = K.Cell("×", Pad + w - RowH, y, RowH, RowH, () => DeleteEvent(e), true);
                HoverTip.Attach(del.gameObject, Loc.T("Delete event"));
                y -= RowH + Gap;
            }
            K.Cell("+ " + Loc.T("New filter event"), Pad, y, w, RowH, () => AddEvent(ed), true, false, TextAnchor.MiddleLeft);
            return y - (RowH + Gap * 3f);
        }

        // Search + category + the list. Typing re-lays only the list, so the field keeps focus.
        private static float FilterList(float y, float w)
        {
            var field = K.InputField(Pad, y, w, _search, _ => { });
            var input = field.GetComponentInChildren<TMP_InputField>();
            if (input != null)
            {
                var phGo = new GameObject("PH", typeof(RectTransform));
                phGo.transform.SetParent(field, false);
                var phr = (RectTransform)phGo.transform;
                phr.anchorMin = Vector2.zero; phr.anchorMax = Vector2.one;
                phr.offsetMin = new Vector2(7f, 0f); phr.offsetMax = new Vector2(-7f, 0f);
                var ph = UIBuilder.Tmp(phGo, Loc.T("Search filters"), 12.5f, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.28f));
                ph.raycastTarget = false;
                input.placeholder = ph;
                input.onValueChanged.AddListener(sv => { _search = sv ?? ""; LayGrid(); });
            }
            y -= RowH + Gap;

            if (!_legacyMode)
            {
                var cats = new List<string> { Loc.T("All") };
                foreach (var f in Active) if (!cats.Contains(f.cat)) cats.Add(f.cat);
                int cur = _category == null ? 0 : Mathf.Max(0, cats.IndexOf(_category));
                var names = cats;
                y = K.DropRow(y, Loc.T("Category"), cats, cur,
                    i => { _category = i <= 0 ? null : names[i]; _sig = long.MinValue; });
            }
            _gridTop = y - Gap;
            return LayGrid();
        }

        private static float LayGrid()
        {
            FilterPreview.Unhover();   // the hovered cell is about to go without a pointer-exit
            foreach (var go in _gridCells) if (go != null) UnityEngine.Object.Destroy(go);
            _gridCells.Clear();
            if (K.PanelGo == null) return _gridTop;
            string cur = _target != null ? CurrentFilter(_target) : "";
            string q = (_search ?? "").Trim();
            var shown = new List<KeyValuePair<int, (string full, string cat, string name)>>();
            foreach (var f in Active)
            {
                if (_category != null && f.cat != _category) continue;
                int sc = PrismBridge.ScoreAny(q, f.name, f.full);
                if (sc >= 0) shown.Add(new KeyValuePair<int, (string, string, string)>(sc, f));
            }
            if (q.Length > 0) SettingsSearch.StableSortByKey(shown);

            float w = K.W - Pad * 2f;
            int cols = w >= 260f ? 2 : 1;
            float cw = (w - Gap * (cols - 1)) / cols;
            float y = _gridTop;
            for (int i = 0; i < shown.Count; i++)
            {
                var f = shown[i].Value;
                string full = f.full;
                var cell = K.Cell(f.name, Pad + (i % cols) * (cw + Gap), y, cw, RowH, () => Apply(full), true,
                    full == cur, TextAnchor.MiddleLeft);
                Ellipsis(cell);
                string tipName = f.name, cat = f.cat;
                HoverTip.Attach(cell.gameObject, () =>
                {
                    string p = _legacyMode ? "intensity" : ParamsOf(full);
                    return tipName + (_legacyMode ? "" : "  ·  " + cat) + (p.Length > 0 ? "\n" + p : "");
                });
                var hover = cell.gameObject.AddComponent<HoverHandler>();
                hover.OnEnter = () => { if (FilterPreview.On) FilterPreview.Hover(full, HoverEvent(full)); };
                hover.OnExit = () => FilterPreview.Unhover(full);
                _gridCells.Add(cell.gameObject);
                if (i % cols == cols - 1 || i == shown.Count - 1) y -= RowH + Gap;
            }
            if (shown.Count == 0)
            {
                var none = K.Label("—", Pad, y, w, 18f, Theme.TextMuted);
                _gridCells.Add(none.gameObject);
                y -= 18f + Gap;
            }
            K.SetHeight(y);
            return y;
        }

        private static void Ellipsis(RoundedRectGraphic cell)
        {
            var t = cell.GetComponentInChildren<TextMeshProUGUI>();
            if (t == null) return;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
        }

        /* The event's own settings through the shared row engine (the event panel's rows), then the
           filter's parameter overrides: an empty field = not overridden. */
        private static float SettingsRows(scnEditor ed, float y, float w)
        {
            if (_target == null)
            {
                KS.Status(Loc.T("Pick a filter to add a filter event to this tile"), y);
                return y - 30f;
            }
            _ctx.Content = (RectTransform)KS.RowParent;
            _ctx.PanelW = KS.W;
            y = EventRows.Render(_ctx, ed, EditorEventPanel.InfoOf(_target), _target, y);

            string cur = CurrentFilter(_target);
            if (_legacyMode || cur.Length == 0) return y;
            y -= Gap;
            KS.Label(Loc.T("Filter parameters"), Pad, y, w, 18f, Theme.TextMuted);
            y -= 18f + Gap;
            var pairs = PropsPairsOf(_target);
            var keys = new List<string>(ParamKeys(cur));
            foreach (var kv in pairs) if (!keys.Contains(kv.Key)) keys.Add(kv.Key);
            foreach (var key in keys)
            {
                string val = "";
                foreach (var kv in pairs) if (kv.Key == key) { val = kv.Value; break; }
                string k = key;
                string lbl = key.StartsWith("filter_") ? key.Substring(7) : key;
                try
                {
                    bool ex2;
                    var loc = GameCompat.StrCheck("editor.CameraFilterPackFields." + lbl, out ex2, null);
                    if (ex2 && !string.IsNullOrEmpty(loc)) lbl = loc;
                }
                catch { }
                y = KS.FieldRow(y, lbl, val, sv => CommitProp(k, sv));
            }
            return y;
        }

        // ── filter census ──────────────────────────────────────────────────────
        private static void EnsureFilters()
        {
            if (_filters != null) return;
            _filters = new List<(string, string, string)>();
            var seen = new HashSet<string>();
            try
            {
                /* Match the game's own dropdown EXACTLY: types from Assembly-CSharp-
                   firstpass ONLY (level load resolves filters via
                   Type.GetType("{0}, Assembly-CSharp-firstpass") — anything elsewhere can
                   never run), minus ffxSetFilterAdvancedPlus.blacklistedFilterKeywords. */
                string[] blacklist;
                try { blacklist = ffxSetFilterAdvancedPlus.blacklistedFilterKeywords; }
                catch { blacklist = new[] { "Blend2Camera_", "Antialiasing_FXAA", "Colors_Adjust_PreFilters" }; }
                var fpAsm = typeof(CameraFilterPack_AAA_SuperComputer).Assembly;
                {
                    Type[] types;
                    try { types = fpAsm.GetTypes(); } catch { types = new Type[0]; }
                    foreach (var t in types)
                    {
                        if (t == null || t.Name == null || !t.Name.StartsWith("CameraFilterPack_")) continue;
                        if (!typeof(MonoBehaviour).IsAssignableFrom(t)) continue;
                        bool banned = false;
                        foreach (var kw in blacklist)
                            if (t.Name.Contains(kw)) { banned = true; break; }
                        if (banned) continue;
                        if (!seen.Add(t.Name)) continue;
                        string rest = t.Name.Substring("CameraFilterPack_".Length);
                        string cat, name;
                        if (rest.StartsWith("NewGlitch"))
                        {
                            // NewGlitch1..7 are one-filter categories — fold them together
                            cat = "NewGlitch";
                            name = "Glitch " + rest.Substring("NewGlitch".Length);
                        }
                        else
                        {
                            int us = rest.IndexOf('_');
                            cat = us > 0 ? rest.Substring(0, us) : rest;
                            name = us > 0 ? rest.Substring(us + 1).Replace('_', ' ') : rest;
                        }
                        // the game's dropdown recipe: strip the prefix, look up
                        // editor.CameraFilterPack.<stripped>, else UnCamelCase it
                        try
                        {
                            bool exists;
                            var loc = GameCompat.StrCheck("editor.CameraFilterPack." + rest, out exists, null);
                            if (exists && !string.IsNullOrEmpty(loc)) name = loc;
                        }
                        catch { }
                        _filters.Add((t.Name, cat, name));
                    }
                }
            }
            catch (Exception ex) { SapphireLog.Log("FilterPicker: census failed: " + ex.Message); }
            int Rank(string cat) => cat == "NewGlitch" ? 1 : 0; // grab-bag sinks to the bottom
            _filters.Sort((a, b) =>
            {
                int c = Rank(a.cat).CompareTo(Rank(b.cat));
                if (c != 0) return c;
                c = string.CompareOrdinal(a.cat, b.cat);
                return c != 0 ? c : string.CompareOrdinal(a.name, b.name);
            });
            SapphireLog.Log("FilterPicker: " + _filters.Count + " advanced filters found");

            // legacy set: the SetFilter event's Filter enum
            _legacyFilters = new List<(string, string, string)>();
            try
            {
                var ft = typeof(scnEditor).Assembly.GetType("Filter");
                if (ft != null && ft.IsEnum)
                    foreach (var v in Enum.GetNames(ft))
                    {
                        // the game localizes these — reuse its strings
                        string disp = v;
                        try
                        {
                            var loc = GameCompat.Str("enum.Filter." + v);
                            if (!string.IsNullOrEmpty(loc) && !loc.Contains("enum.Filter")) disp = loc;
                        }
                        catch { }
                        _legacyFilters.Add((v, "Legacy", disp));
                    }
            }
            catch (Exception ex) { SapphireLog.Log("FilterPicker: legacy census failed: " + ex.Message); }
        }

        // The adjustable parameters of a filter = its declared public fields — exactly
        // the filter_* keys SetFilterAdvanced's filterProperties accepts.
        private static List<string> ParamKeys(string fullTypeName)
        {
            if (_paramKeysCache.TryGetValue(fullTypeName, out var cached)) return cached;
            var keys = new List<string>();
            try
            {
                Type t = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { t = asm.GetType(fullTypeName); } catch { }
                    if (t != null) break;
                }
                if (t != null)
                    foreach (var f in t.GetFields(System.Reflection.BindingFlags.Public
                        | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
                    {
                        var ft = f.FieldType;
                        if (ft != typeof(float) && ft != typeof(int) && ft != typeof(bool)
                            && ft != typeof(Color) && ft != typeof(Vector2) && ft != typeof(Vector3)
                            && ft != typeof(Vector4) && ft != typeof(string)) continue;
                        keys.Add("filter_" + f.Name);
                    }
            }
            catch { }
            _paramKeysCache[fullTypeName] = keys;
            return keys;
        }

        private static string ParamsOf(string fullTypeName)
        {
            if (_paramCache.TryGetValue(fullTypeName, out var cached)) return cached;
            var keys = ParamKeys(fullTypeName);
            string result = keys.Count == 0 ? "" : string.Join(" · ", keys);
            _paramCache[fullTypeName] = result;
            return result;
        }

        // ── tile filter events ─────────────────────────────────────────────────
        private static List<ADOFAI.LevelEvent> TileFilterEvents(scnEditor ed)
        {
            var list = new List<ADOFAI.LevelEvent>();
            if (ed == null || _floor < 0) return list;
            foreach (var e in ed.events)
            {
                if (e == null || e.floor != _floor) continue;
                if (e.eventType == ADOFAI.LevelEventType.SetFilterAdvanced
                    || e.eventType == ADOFAI.LevelEventType.SetFilter) list.Add(e);
            }
            return list;
        }

        private static ADOFAI.LevelEvent FirstFilterEventOnTile(scnEditor ed)
        {
            var list = TileFilterEvents(ed);
            return list.Count > 0 ? list[0] : null;
        }

        private static string CurrentFilter(ADOFAI.LevelEvent evt)
        {
            try
            {
                var d = EditorEvents.EventData(evt);
                if (d != null && d.TryGetValue("filter", out var v) && v != null) return v.ToString();
            }
            catch { }
            return "";
        }

        // ── edits (each one undo step) ─────────────────────────────────────────
        // The pick that finds no filter event on the tile adds one, in the same undo step.
        private static void Apply(string fullName)
        {
            var ed = scnEditor.instance;
            if (ed == null || _floor < 0) return;
            var evt = _target;
            try
            {
                using (new SaveStateScope(ed))
                {
                    bool made = evt == null;
                    if (made)
                    {
                        evt = new ADOFAI.LevelEvent(_floor, ADOFAI.LevelEventType.SetFilterAdvanced);
                        ed.events.Add(evt);
                    }
                    SetFilterValue(evt, fullName);
                    if (made) ed.ApplyEventsToFloors();
                }
                if (!ReferenceEquals(evt, _target)) SetTarget(evt);
                EditorEventPanel.EventAfterCommit(ed, evt, null);
            }
            catch (Exception ex) { SapphireLog.Log("FilterPicker: apply failed: " + ex.Message); }
            _sig = long.MinValue;
        }

        // SetFilterAdvanced stores the filter as a string, SetFilter as an enum: stay type-faithful.
        private static void SetFilterValue(ADOFAI.LevelEvent evt, string fullName)
        {
            object cur = null;
            var d = EditorEvents.EventData(evt);
            if (d != null) d.TryGetValue("filter", out cur);
            evt["filter"] = cur != null && cur.GetType().IsEnum ? Enum.Parse(cur.GetType(), fullName) : (object)fullName;
        }

        // What hovering `fullName` previews: the highlighted event's settings (not its filter's
        // parameters, which belong to another filter) with the hovered filter switched on.
        private static ADOFAI.LevelEvent HoverEvent(string fullName)
        {
            var type = _legacyMode ? ADOFAI.LevelEventType.SetFilter : ADOFAI.LevelEventType.SetFilterAdvanced;
            var evt = new ADOFAI.LevelEvent(Math.Max(0, _floor), type);
            var src = _target != null && _target.eventType == type ? EditorEvents.EventData(_target) : null;
            if (src != null)
                foreach (var kv in src)
                    if (!kv.Key.StartsWith("filter", StringComparison.Ordinal)) evt[kv.Key] = kv.Value;
            SetFilterValue(evt, fullName);
            var d = EditorEvents.EventData(evt);
            if (d != null && d.ContainsKey("enabled")) evt["enabled"] = true;
            return evt;
        }

        private static void AddEvent(scnEditor ed)
        {
            if (ed == null || _floor < 0) return;
            try
            {
                ADOFAI.LevelEvent made;
                using (new SaveStateScope(ed))
                {
                    made = new ADOFAI.LevelEvent(_floor, ADOFAI.LevelEventType.SetFilterAdvanced);
                    ed.events.Add(made);
                    ed.ApplyEventsToFloors();
                }
                SetTarget(made);
                EditorEventPanel.EventAfterCommit(ed, made, null);
            }
            catch (Exception ex) { SapphireLog.Log("FilterPicker: could not add a filter event: " + ex.Message); }
        }

        private static void DeleteEvent(ADOFAI.LevelEvent evt)
        {
            var ed = scnEditor.instance;
            if (ed == null || evt == null) return;
            try
            {
                var type = evt.eventType;
                using (new SaveStateScope(ed))
                {
                    ed.events.Remove(evt);
                    ed.ApplyEventsToFloors();
                }
                int remaining = 0;
                foreach (var e in ed.events)
                    if (e != null && e.floor == _floor && e.eventType == type) remaining++;
                if (remaining > 0) ed.levelEventsPanel.ShowPanel(type, 0);
                else try { ed.levelEventsPanel.ShowInspector(false, true); } catch { }
            }
            catch (Exception ex) { SapphireLog.Log("FilterPicker: delete failed: " + ex.Message); }
            if (ReferenceEquals(evt, _target)) SetTarget(FirstFilterEventOnTile(ed));
            _sig = long.MinValue;
        }

        /* The decoder FLATTENS filterProperties into the event data as individual
           TYPED filter_* keys (data["filter_Size"] = 100f, data["filter_Speed"] = 0, …);
           data["filterProperties"] itself stays null. Read those keys directly; commits
           write typed values back (coerced to the existing value's type, or the filter
           field's reflected type when the key is new), and clearing a field REMOVES the
           key — an absent key means "not overridden", exactly like the level format. */
        private static string FormatVal(object v)
        {
            if (v == null) return "";
            if (v is string s) return s;
            if (v is bool b) return b ? "true" : "false";
            if (v is float f) return f.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            if (v is double db) return db.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            if (v is Vector2 p) return p.x + ", " + p.y;
            return v.ToString();
        }

        // Throws (not NaN) so CoerceTo's catch leaves a malformed pair as the original string.
        private static float ParseFloatOrThrow(string s)
        {
            float f;
            if (!ExprEval.TryParseFloat(s, out f)) throw new FormatException(s);
            return f;
        }

        private static object CoerceTo(string raw, Type target)
        {
            raw = raw.Trim();
            try
            {
                if (target == typeof(bool)) return raw == "true" || raw == "1";
                // Arithmetic allowed here too — these are user-typed filter property fields.
                if (target == typeof(int) || target == typeof(float) || target == typeof(double))
                {
                    double d;
                    if (!ExprEval.TryParseDouble(raw, out d)) throw new FormatException(raw);
                    if (target == typeof(int)) return (int)d;
                    if (target == typeof(float)) return (float)d;
                    return d;
                }
                if (target == typeof(Vector2))
                {
                    var parts = raw.Trim('[', ']').Split(',');
                    return new Vector2(
                        ParseFloatOrThrow(parts[0]),
                        ParseFloatOrThrow(parts[1]));
                }
            }
            catch { }
            return raw; // strings (hex colors etc.) pass through
        }

        private static Type FieldTypeOf(string filterFull, string paramKey)
        {
            try
            {
                string fieldName = paramKey.StartsWith("filter_") ? paramKey.Substring(7) : paramKey;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = null;
                    try { t = asm.GetType(filterFull); } catch { }
                    if (t == null) continue;
                    var fi = t.GetField(fieldName, System.Reflection.BindingFlags.Public
                        | System.Reflection.BindingFlags.Instance);
                    if (fi != null) return fi.FieldType;
                    break;
                }
            }
            catch { }
            return typeof(float);
        }

        private static List<KeyValuePair<string, string>> PropsPairsOf(ADOFAI.LevelEvent evt)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            var d = EditorEvents.EventData(evt);
            if (d == null) return pairs;
            foreach (var kv in d)
            {
                if (!kv.Key.StartsWith("filter_") || kv.Value == null) continue;
                pairs.Add(new KeyValuePair<string, string>(kv.Key, FormatVal(kv.Value)));
            }
            return pairs;
        }

        private static void CommitProp(string key, string raw)
        {
            var ed = scnEditor.instance;
            var evt = _target;
            if (ed == null || evt == null) return;
            try
            {
                var d = EditorEvents.EventData(evt);
                using (new SaveStateScope(ed))
                {
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        if (d != null && d.ContainsKey(key)) d.Remove(key); // absent = not overridden
                    }
                    else
                    {
                        Type target = d != null && d.TryGetValue(key, out var curV) && curV != null
                            ? curV.GetType()
                            : FieldTypeOf(CurrentFilter(evt), key);
                        evt[key] = CoerceTo(raw, target);
                    }
                }
                EditorEventPanel.EventAfterCommit(ed, evt, null);
            }
            catch (Exception ex) { SapphireLog.Log("FilterPicker: prop edit failed: " + ex.Message); }
            _sig = long.MinValue;
        }

        // ── "Filters…" chip riding the vanilla game panel ─────────────────────
        private static GameObject _canvasGo;
        private static RectTransform _canvasRect;
        private static GameObject _browseBtnGo;

        // The vanilla panel's open filter event, while it is actually showing (selectedEvent
        // lingers after close). The native inspector hides that panel and has its own button.
        private static ADOFAI.LevelEvent ChipEvent(scnEditor ed)
        {
            try
            {
                var st = MainClass.Settings;
                if (st != null && st.EditorNativeInspector) return null;
                var p = ed.levelEventsPanel;
                if (p != null && p.showInspector && p.gameObject.activeInHierarchy
                    && (p.selectedEventType == ADOFAI.LevelEventType.SetFilterAdvanced
                        || p.selectedEventType == ADOFAI.LevelEventType.SetFilter))
                    return p.selectedEvent;
            }
            catch { }
            return null;
        }

        private static void SyncBrowseButton(scnEditor ed, ADOFAI.LevelEvent evt)
        {
            if (evt == null)
            {
                if (_browseBtnGo != null && _browseBtnGo.activeSelf) _browseBtnGo.SetActive(false);
                if (_canvasGo != null && _canvasGo.activeSelf) _canvasGo.SetActive(false);
                return;
            }
            if (_canvasGo == null) BuildCanvas();
            else if (!_canvasGo.activeSelf) _canvasGo.SetActive(true);
            if (_browseBtnGo == null) BuildBrowseButton();
            if (!_browseBtnGo.activeSelf) _browseBtnGo.SetActive(true);
            // park at the panel's top-left corner, just outside it
            try
            {
                var prt = (RectTransform)ed.levelEventsPanel.gameObject.transform;
                var corners = new Vector3[4];
                prt.GetWorldCorners(corners); // 1 = top-left
                Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, corners[1]);
                Vector2 local;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screen, null, out local))
                {
                    // above the panel's top-left corner — the instance chips own the space
                    // hanging off its left edge
                    var br = (RectTransform)_browseBtnGo.transform;
                    br.pivot = new Vector2(1f, 0f);
                    var half = _canvasRect.rect.size * 0.5f;
                    float y = Mathf.Min(local.y + 6f, half.y - 36f);
                    br.anchoredPosition = new Vector2(local.x - 8f, y);
                }
            }
            catch { }
        }

        private static void BuildBrowseButton()
        {
            _browseBtnGo = new GameObject("FilterBrowseBtn", typeof(RectTransform));
            _browseBtnGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_browseBtnGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(1f, 1f);
            r.sizeDelta = new Vector2(120f, 30f);
            var bg = _browseBtnGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = 7f;
            bg.color = new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.45f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.16f);
            bg.raycastTarget = true;
            var lGo = new GameObject("L", typeof(RectTransform));
            lGo.transform.SetParent(_browseBtnGo.transform, false);
            var lr = (RectTransform)lGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = lr.offsetMax = Vector2.zero;
            var lt = UIBuilder.Tmp(lGo, Loc.T("Filters…"), 13f, TextAnchor.MiddleCenter, Theme.Text);
            lt.raycastTarget = false;
            ClickHandler.Attach(_browseBtnGo, () =>
            {
                ADOFAI.LevelEvent evt = null;
                try { evt = scnEditor.instance?.levelEventsPanel?.selectedEvent; } catch { }
                if (evt != null) Open(evt);
            });
        }

        private static void BuildCanvas()
        {
            _canvasGo = new GameObject("SapphireFilterPicker", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 945;
            var scaler = _canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            _canvasGo.AddComponent<GraphicRaycaster>();
            _canvasRect = (RectTransform)_canvasGo.transform;
        }
    }
}
