using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* The filter manager: SetFilterAdvanced's 207-entry dropdown as a searchable grid
       of pictures split by look, plus the tile's filter events, pinned to the left sidebar for as long as the timeline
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
        private static int _chip;                   // All, Favorites, Recent, then FilterLooks' names
        private const int ChipFavorites = 1, ChipRecent = 2, ChipLooks = 3, RecentMax = 12;
        private static int _picksSeen;              // Select events' version, to follow its picks
        private static long _sig = long.MinValue;
        private static int _sigCd;
        private static float _gridTop;              // where the list starts; typing re-lays only the list
        // The grid is laid a chunk per frame, top first: hundreds of text cells in one frame were
        // the stall on opening the manager (and on every search keystroke).
        private static List<ToolPalette.Filter> _gridPending, _grid;
        private static List<string> _gridNames;     // class names, cell for cell
        private static int _gridAt, _gridLaidFrame, _gridCols = 1;
        private static float _gridStep;
        private const int GridFirst = 48, GridChunk = 40;
        private static readonly List<GameObject> _gridCells = new List<GameObject>();
        private static string _lastError;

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
            FilterPictures.Clear();
        }

        // FILTER mode's layout: the manager alone on the left, its settings alone on the right,
        // and no palette, decorations or event settings floating either.
        private static bool HideInFilterMode(PanelKit k, int side) =>
            _open && _filterMode && k != K && k != KS && !(k == EditorGroups.Kit && EditorGroups.CalledUp)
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
                else FilterPreview.Unhover();   // a hover preview must not outlive the manager
                K.Show(false);
                KS.Show(false);
                return;
            }
            EnsureFilters();
            FollowUndo(ed);
            FollowSelection(ed);
            FollowPicks(ed);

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
                if (!K.Built || !KS.Built || s != _sig)
                {
                    _sig = s;
                    K.Show(true);   // first: text measures as nothing on a hidden panel, and the chips fit themselves to it
                    Build(ed); BuildSettings(ed);
                }
            }
            K.Show(true);
            KS.Show(true);
            K.TickScroll();
            KS.TickScroll();
            if (_gridLaidFrame != Time.frameCount) LayGridChunk(GridChunk);   // not on top of a fresh lay
            FilterPreview.Tick(ed);
            TickPictures();
        }

        internal static void Dispose()
        {
            if (FilterPreview.On) FilterPreview.Set(false);
            K.Dispose();
            KS.Dispose();
            _gridCells.Clear();
            _gridPending = _grid = null; _gridAt = 0;
            _params.Clear();   // labels follow the language
            FilterPictures.Clear();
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
            EditorGroups.CalledUp = false;
            _floor = evt != null ? evt.floor : floor;
            _selSeen = SelectedSeq(scnEditor.instance);
            _search = ""; _chip = 0;
            SetTarget(evt);
            FilterPictures.Refresh();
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

        // Undo and redo swap in a copy of the level: the event shown is the copy in the same place on the tile.
        private static List<ADOFAI.LevelEvent> _evs;
        private static void FollowUndo(scnEditor ed)
        {
            var was = _evs;
            _evs = ed.events;
            if (_target == null || was == null || ReferenceEquals(was, _evs)) return;
            int at = TileFilterEvents(was).IndexOf(_target);
            var now = TileFilterEvents(_evs);
            if (at >= 0) SetTarget(at < now.Count ? now[at] : now.Count > 0 ? now[0] : null);
        }

        private static void FollowSelection(scnEditor ed)
        {
            int sel = SelectedSeq(ed);
            if (sel < 0 || sel == _selSeen) return;
            _selSeen = sel;
            if (sel == _floor) return;
            _floor = sel;
            SetTarget(FirstFilterEventOnTile(ed));
            FilterPictures.Refresh();   // the view goes along
        }

        // Select events: its last picked filter event on this tile is the one shown.
        private static void FollowPicks(scnEditor ed)
        {
            if (EventSelect.Version == _picksSeen) return;
            _picksSeen = EventSelect.Version;
            if (!EventSelect.On) return;
            var here = EventSelect.Picked(ed).FindAll(e => e.floor == _floor
                && (e.eventType == ADOFAI.LevelEventType.SetFilterAdvanced || e.eventType == ADOFAI.LevelEventType.SetFilter));
            if (here.Count > 0 && !here.Contains(_target)) SetTarget(here[here.Count - 1]);
        }

        // What a pick or a setting changes: the event shown, and with it every filter event Select events has
        // picked when it is one of them. Never picks out of sight alone.
        private static List<ADOFAI.LevelEvent> Targets(scnEditor ed)
        {
            var type = _legacyMode ? ADOFAI.LevelEventType.SetFilter : ADOFAI.LevelEventType.SetFilterAdvanced;
            var list = EventSelect.On ? EventSelect.Picked(ed).FindAll(e => e.eventType == type) : new List<ADOFAI.LevelEvent>();
            if (!list.Contains(_target)) { list.Clear(); if (_target != null) list.Add(_target); }
            return list;
        }

        private static void SetTarget(ADOFAI.LevelEvent evt)
        {
            _target = evt;
            _targetCheckCd = 15;
            bool legacy = evt != null && evt.eventType == ADOFAI.LevelEventType.SetFilter;
            if (legacy != _legacyMode) { _legacyMode = legacy; _chip = 0; }
            _sig = long.MinValue;
        }

        private static long Sig(scnEditor ed)
        {
            long s = 17;
            s = s * 31 + Mathf.RoundToInt(K.W);
            s = s * 31 + Mathf.RoundToInt(KS.W);
            s = s * 31 + _floor;
            s = s * 31 + _chip;
            s = s * 31 + (PicturesOn ? 1 : 0);
            s = s * 31 + (EventSelect.On ? EventSelect.Version + 1 : 0);
            s = s * 31 + (FilterPreview.On ? 1 : 0);
            s = s * 31 + (_target != null ? RuntimeHelpers.GetHashCode(_target) : 0);
            foreach (var e in TileFilterEvents(ed))
                s = s * 31 + RuntimeHelpers.GetHashCode(e) * 7 + CurrentFilter(e).GetHashCode()
                    + (TurnsOn(e) ? 1 : 0) + LengthOf(e).GetHashCode();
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

            var events = new List<ToolPalette.FilterEvent>();
            if (_floor >= 0)
                foreach (var evt in TileFilterEvents(ed))
                {
                    var e = evt;
                    bool legacy = e.eventType == ADOFAI.LevelEventType.SetFilter;
                    string cur = CurrentFilter(e);
                    string disp = cur;
                    foreach (var f in legacy ? _legacyFilters : _filters)
                        if (f.full == cur) { disp = f.name; break; }
                    if (string.IsNullOrEmpty(disp)) disp = "—";
                    float beats = LengthOf(e);
                    events.Add(new ToolPalette.FilterEvent
                    {
                        Name = disp + (legacy ? "  ·  SetFilter" : ""),
                        Length = string.Format(Loc.T("{0} beats"), beats.ToString("0.##")),
                        Editing = ReferenceEquals(e, _target),
                        On = TurnsOn(e),
                        Edit = () => SetTarget(e),
                        Switch = () => SwitchEvent(ed, e),
                        Remove = () => DeleteEvent(e),
                    });
                }
            List<string> chips = null;
            if (!_legacyMode)
            {
                chips = new List<string> { Loc.T("All"), "★ " + Loc.T("Favorites"), Loc.T("Recent") };
                foreach (var look in FilterLooks.Names) chips.Add(Loc.T(look));
            }
            int targets = Targets(ed).Count;
            float y = Tools().FilterManager(-34f, new ToolPalette.Filters
            {
                Preview = FilterPreview.On,
                TogglePreview = () => { FilterPreview.Set(!FilterPreview.On); return FilterPreview.On; },
                Pictures = PicturesOn,
                TogglePictures = CanPicture ? (Action)TogglePictures : null,
                Tile = _floor >= 0,
                Events = events,
                Add = () => AddEvent(ed),
                Search = _search,
                Find = v => { _search = v; LayGrid(); },
                Categories = chips?.ToArray(),
                Category = _chip,
                PickCategory = i => { _chip = i; K.Scroll = 0f; _sig = long.MinValue; },
                Note = targets > 1 ? string.Format(Loc.T("A pick changes all {0} selected filter events"), targets) : null,
            }, HoverTip.Attach);
            if (_floor < 0) { K.SetHeight(y); return; }
            _gridTop = y;
            LayGrid();
        }

        private static ToolPalette Tools(PanelKit k = null)
        {
            var t = (k ?? K).Tools(() => _sig = long.MinValue, _ => { });
            t.Pictures = PicturesOn;
            return t;
        }

        // The legacy event's filters are the game's own scripts, with nothing to draw them from.
        private static bool CanPicture => !_legacyMode && GameCompat.EffectsReady && !FilterPictures.Broken;
        private static bool PicturesOn => CanPicture && MainClass.Settings.FilterPictures;

        private static void TogglePictures()
        {
            MainClass.Settings.FilterPictures = !MainClass.Settings.FilterPictures;
            MainClass.SaveSettings();
            FilterPictures.Refresh();
            _sig = long.MinValue;
        }

        // The cells in sight get their pictures, a few drawn each frame.
        private static void TickPictures()
        {
            if (!PicturesOn || _grid == null) return;
            FilterPictures.Tick();
            int draw = 2;
            for (int i = 0; i < _grid.Count && i < _gridAt; i++)
            {
                var image = _grid[i].Image;
                if (image == null || !K.InView(_gridTop - i / _gridCols * _gridStep, _gridStep)) continue;
                var pic = FilterPictures.Get(_gridNames[i], out bool current);
                if (!current && draw > 0)
                {
                    draw--;
                    FilterPictures.Draw(_gridNames[i]);
                    pic = FilterPictures.Get(_gridNames[i], out current);
                }
                if (pic == null || image.texture == pic) continue;
                image.texture = pic;
                image.color = Color.white;
            }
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

        // The letters as typed: a loose match found "vhs" in "ValueBrightness".
        private static bool Has(string text, string q) => text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

        private static float LayGrid()
        {
            FilterPreview.Unhover();   // the hovered cell is about to go without a pointer-exit
            foreach (var go in _gridCells) if (go != null) UnityEngine.Object.Destroy(go);
            _gridCells.Clear();
            if (K.PanelGo == null) return _gridTop;
            string cur = _target != null ? CurrentFilter(_target) : "";
            string q = (_search ?? "").Trim();
            var st = MainClass.Settings;
            var shown = new List<KeyValuePair<int, (string full, string cat, string name)>>();
            foreach (var f in Active)
            {
                if (_chip == ChipFavorites && !st.FilterFavorites.Contains(f.full)) continue;
                if (_chip == ChipRecent && !st.FilterRecent.Contains(f.full)) continue;
                int look = _legacyMode ? -1 : FilterLooks.Of(f.full.Substring(Prefix.Length));
                if (_chip >= ChipLooks && look != _chip - ChipLooks) continue;
                int sc = PrismBridge.ScoreAny(q, f.name, f.full);
                // After the names: its look, then its settings ("size" finds every filter with a size).
                if (sc < 0 && look >= 0 && PrismBridge.ScoreAny(q, FilterLooks.Names[look], Loc.T(FilterLooks.Names[look])) >= 0) sc = 100000;
                if (sc < 0 && !_legacyMode && q.Length > 1
                    && ParamsOf(f.full).Exists(p => Has(p.Label, q) || Has(p.Key.Substring(7), q))) sc = 200000;
                if (sc >= 0) shown.Add(new KeyValuePair<int, (string, string, string)>(sc, f));
            }
            if (q.Length > 0) SettingsSearch.StableSortByKey(shown);
            else if (_chip == ChipRecent)
                shown.Sort((a, b) => st.FilterRecent.IndexOf(a.Value.full).CompareTo(st.FilterRecent.IndexOf(b.Value.full)));

            var cells = new List<ToolPalette.Filter>();
            _gridNames = new List<string>();
            foreach (var kv in shown)
            {
                var f = kv.Value;
                string full = f.full, tipName = f.name, cat = f.cat;
                var cell = new ToolPalette.Filter
                {
                    Name = f.name,
                    Current = full == cur,
                    Starred = st.FilterFavorites.Contains(full),
                    Apply = () => Apply(full),
                    Hook = go =>
                    {
                        HoverTip.Attach(go, () =>
                        {
                            string p = _legacyMode ? "intensity" : string.Join(" · ", ParamsOf(full).ConvertAll(k => k.Label));
                            return tipName + (_legacyMode ? "" : "  ·  " + cat) + (p.Length > 0 ? "\n" + p : "");
                        });
                        var hover = go.AddComponent<HoverHandler>();
                        // With the preview switch off too: hovering shows that filter alone.
                        hover.OnEnter = () => FilterPreview.Hover(full, HoverEvent(full));
                        hover.OnExit = () => FilterPreview.Unhover(full);
                    },
                };
                if (!_legacyMode) cell.Star = () =>
                {
                    cell.Starred = !cell.Starred;
                    st.FilterFavorites.Remove(full);
                    if (cell.Starred) st.FilterFavorites.Add(full);
                    MainClass.SaveSettings();
                };
                cells.Add(cell);
                _gridNames.Add(full);
            }
            var tools = Tools();
            int cols = tools.FilterCols;
            int rows = (cells.Count + cols - 1) / cols;
            // The full height now, so the scroll range is right before the lower rows exist.
            float y = cells.Count == 0 ? tools.FilterGrid(_gridTop, cells, _gridCells, HoverTip.Attach) : _gridTop - rows * tools.FilterRowStep;
            K.SetHeight(y);
            _gridCols = cols; _gridStep = tools.FilterRowStep;
            _gridPending = _grid = cells; _gridAt = 0; _gridLaidFrame = Time.frameCount;
            LayGridChunk(GridFirst);
            return y;
        }

        // Lays the next `n` pending cells (whole rows) where they belong in the grid.
        private static void LayGridChunk(int n)
        {
            if (_gridPending == null || K.PanelGo == null) return;
            if (_gridAt >= _gridPending.Count) { _gridPending = null; return; }
            var tools = Tools();
            int cols = tools.FilterCols;
            n = Mathf.Min(_gridPending.Count - _gridAt, Mathf.Max(cols, n - n % cols));
            float y0 = _gridTop - (_gridAt / cols) * tools.FilterRowStep;
            tools.FilterGrid(y0, _gridPending.GetRange(_gridAt, n), _gridCells, HoverTip.Attach);
            _gridAt += n;
        }

        /* The event's own settings through the shared row engine (the event panel's rows), then the
           filter's: an empty field = the event leaves that setting as it is. */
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
            var data = EditorEvents.EventData(_target);
            var off = _target.disabled;
            var rows = new List<ToolPalette.FilterParam>();
            bool changed = false;
            var shown = _target;   // the colour wheel can outlive this page
            foreach (var param in ParamsOf(cur))
            {
                var p = param;
                object v = null;
                if (data == null || !data.TryGetValue(p.Key, out v) || off != null && off.TryGetValue(p.Key, out bool o) && o) v = null;
                string val = FormatVal(v), def = FormatVal(p.Default);
                bool isNew = val != def;
                changed |= isNew;
                var row = new ToolPalette.FilterParam
                {
                    Label = p.Label, Value = val, Default = def, Changed = isNew,
                    Ranged = p.Ranged, Whole = p.Type == typeof(int), Min = p.Min, Max = p.Max,
                    At = p.Ranged ? Convert.ToSingle(v is string || v == null ? p.Default : v) : 0f,
                    Tip = p.Label + (p.Ranged ? "  ·  " + p.Min.ToString("0.###") + " – " + p.Max.ToString("0.###") : "")
                        + "\n" + Loc.T("Default") + ": " + def
                        + "\n" + Loc.T("Empty: keeps the value it has, or 0 when the filter was off."),
                    Commit = raw => { if (_target == shown) CommitProp(p, raw); },
                    Drag = to => { if (_target == shown) DragProp(p, to); },
                };
                if (p.Type == typeof(Color))
                    row.Swatch = r => EventRows.Swatch((RectTransform)KS.RowParent, val.Length > 0 ? val : def, r.x, r.y, p.Label,
                        hex => { if (_target == shown) CommitProp(p, hex); });
                rows.Add(row);
            }
            if (rows.Count == 0) return y;
            return Tools(KS).FilterParams(y, rows, changed ? (Action)ResetProps : null, HoverTip.Attach);
        }

        // ── filter census ──────────────────────────────────────────────────────
        private const string Prefix = "CameraFilterPack_";

        internal static Type TypeOf(string filter) => Type.GetType(filter + ", Assembly-CSharp-firstpass");   // as the game finds it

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
                var blacklist = HarmonyLib.AccessTools.Field(typeof(ffxSetFilterAdvancedPlus), "blacklistedFilterKeywords")?.GetValue(null) as string[]
                                ?? new[] { "Blend2Camera_", "Antialiasing_FXAA", "Colors_Adjust_PreFilters" };
                var fpAsm = typeof(CameraFilterPack_AAA_SuperComputer).Assembly;
                {
                    Type[] types;
                    try { types = fpAsm.GetTypes(); } catch { types = new Type[0]; }
                    foreach (var t in types)
                    {
                        if (t == null || t.Name == null || !t.Name.StartsWith(Prefix)) continue;
                        if (!typeof(MonoBehaviour).IsAssignableFrom(t)) continue;
                        bool banned = false;
                        foreach (var kw in blacklist)
                            if (t.Name.Contains(kw)) { banned = true; break; }
                        if (banned) continue;
                        if (!seen.Add(t.Name)) continue;
                        string rest = t.Name.Substring(Prefix.Length);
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

        // One of a filter's settings: a public field of its script, in the editor's units.
        private sealed class Param
        {
            internal string Key, Label;      // "filter_" + the field's name
            internal Type Type;
            internal object Default;         // as the event stores it: colours are hex
            internal bool Ranged;
            internal float Min, Max;
        }

        private static readonly Dictionary<string, List<Param>> _params = new Dictionary<string, List<Param>>();

        // The settings the game's filter inspector offers, with its defaults and slider ends.
        private static List<Param> ParamsOf(string filter)
        {
            if (_params.TryGetValue(filter, out var cached)) return cached;
            var list = new List<Param>();
            try
            {
                var t = TypeOf(filter);
                // On an inactive object: nothing of it runs, and no "new MonoBehaviour" warning per filter.
                var host = new GameObject("SapphireFilterDefaults");
                host.SetActive(false);
                object inst = t != null ? host.AddComponent(t) : null;
                UnityEngine.Object.Destroy(host);   // at the end of the frame
                if (inst != null)
                    foreach (var f in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                    {
                        var ft = f.FieldType;
                        if (ft != typeof(float) && ft != typeof(int) && ft != typeof(Color) && ft != typeof(Vector2)) continue;
                        float unit = 1f;
                        try { unit = UnitOf(ft, f.Name); } catch { }   // before 2.8: no units
                        var p = new Param { Key = "filter_" + f.Name, Label = LabelOf(f.Name), Type = ft, Default = f.GetValue(inst) };
                        if (ft == typeof(float)) p.Default = (float)p.Default * unit;
                        else if (ft == typeof(int)) p.Default = (int)((int)p.Default * unit);
                        else if (ft == typeof(Color)) p.Default = RDUtils.ToHex((Color)p.Default, true, false);
                        var range = (RangeAttribute)Attribute.GetCustomAttribute(f, typeof(RangeAttribute));
                        if (range != null && (ft == typeof(float) || ft == typeof(int)) && range.max > range.min)
                        { p.Ranged = true; p.Min = range.min * unit; p.Max = range.max * unit; }
                        list.Add(p);
                    }
            }
            catch (Exception ex) { SapphireLog.Log("FilterManager: settings of " + filter + ": " + ex.Message); }
            _params[filter] = list;
            return list;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float UnitOf(Type t, string field) =>
            RDEditorUtils.UnitMultiplier(RDEditorUtils.FilterFieldToUnit(RDEditorUtils.TypeToPropertyType(t), field));

        private static string LabelOf(string field)
        {
            try
            {
                var loc = GameCompat.StrCheck("editor.CameraFilterPackFields." + field, out bool exists, null);
                if (exists && !string.IsNullOrEmpty(loc)) return loc;
            }
            catch { }
            return field.TrimStart('_').Replace('_', ' ');
        }

        // ── tile filter events ─────────────────────────────────────────────────
        private static List<ADOFAI.LevelEvent> TileFilterEvents(scnEditor ed) => TileFilterEvents(ed != null ? ed.events : null);

        private static List<ADOFAI.LevelEvent> TileFilterEvents(List<ADOFAI.LevelEvent> events)
        {
            var list = new List<ADOFAI.LevelEvent>();
            if (events == null || _floor < 0) return list;
            foreach (var e in events)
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
        // Every selected filter event gets the pick; one that finds no filter event on the tile adds it.
        private static void Apply(string fullName)
        {
            var ed = scnEditor.instance;
            if (ed == null || _floor < 0) return;
            var evs = Targets(ed);
            bool made = evs.Count == 0;
            try
            {
                using (new SaveStateScope(ed))
                {
                    if (made)
                    {
                        evs.Add(new ADOFAI.LevelEvent(_floor, ADOFAI.LevelEventType.SetFilterAdvanced));
                        ed.events.Add(evs[0]);
                    }
                    foreach (var e in evs) if (made || CurrentFilter(e) != fullName) WriteFilter(e, fullName);
                    if (made) ed.ApplyEventsToFloors();
                }
                if (made) SetTarget(evs[0]);
                EditorEventPanel.EventAfterCommit(ed, evs.Contains(_target) ? _target : evs[0], null);
                EditorEvents.RefreshLanes();   // a lane per filter
            }
            catch (Exception ex) { SapphireLog.Log("FilterPicker: apply failed: " + ex.Message); }
            if (!_legacyMode)
            {
                var recent = MainClass.Settings.FilterRecent;
                recent.Remove(fullName); recent.Insert(0, fullName);
                if (recent.Count > RecentMax) recent.RemoveRange(RecentMax, recent.Count - RecentMax);
                MainClass.SaveSettings();
            }
            _sig = long.MinValue;
        }

        /* The filter, with its settings at their defaults and the last filter's gone. The game plays a
           setting the event lacks as 0 (as whatever it was, once the filter has run), not as the default. */
        private static void WriteFilter(ADOFAI.LevelEvent evt, string fullName)
        {
            SetFilterValue(evt, fullName);
            var d = EditorEvents.EventData(evt);
            if (evt.eventType != ADOFAI.LevelEventType.SetFilterAdvanced || d == null) return;
            foreach (var key in new List<string>(d.Keys))
                if (key.StartsWith("filter_", StringComparison.Ordinal)) { d.Remove(key); evt.disabled?.Remove(key); }
            foreach (var p in ParamsOf(fullName)) SetProp(evt, p.Key, p.Default);
        }

        private static void SetProp(ADOFAI.LevelEvent evt, string key, object value)
        {
            evt[key] = value;
            if (evt.disabled != null) evt.disabled[key] = false;   // Decode reads every filter_ key's flag
        }

        private static float LengthOf(ADOFAI.LevelEvent evt)
        {
            var d = EditorEvents.EventData(evt);
            return d != null && d.TryGetValue("duration", out var v) && v is float f ? f : 0f;
        }

        // Whether the event turns its filter on. An enum on some older versions.
        private static bool TurnsOn(ADOFAI.LevelEvent evt)
        {
            var d = EditorEvents.EventData(evt);
            if (d == null || !d.TryGetValue("enabled", out var v) || v == null) return true;
            return v is bool b ? b : v.ToString() == "Enabled";
        }

        private static void SwitchEvent(scnEditor ed, ADOFAI.LevelEvent evt)
        {
            var d = EditorEvents.EventData(evt);
            if (ed == null || d == null || !d.TryGetValue("enabled", out var v) || v == null) return;
            bool on = !TurnsOn(evt);
            try
            {
                using (new SaveStateScope(ed)) evt["enabled"] = v is bool ? on : Enum.Parse(v.GetType(), on ? "Enabled" : "Disabled");
                EditorEventPanel.EventAfterCommit(ed, evt, null);
            }
            catch (Exception ex) { SapphireLog.Log("FilterPicker: switch failed: " + ex.Message); }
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

        /* What hovering `fullName` previews: the highlighted event's settings with the hovered filter
           switched on, and that filter's parameters at the values a new event of it gets (the
           highlighted event's own when it already uses that filter). StartEffect sets any parameter
           the event lacks to 0, which blanked most hover previews and threw ÷0 every frame in others
           (Blur_Blurry, FX_8bits, Blur_Movie, Blur_Tilt_Shift). */
        private static ADOFAI.LevelEvent HoverEvent(string fullName)
        {
            var type = _legacyMode ? ADOFAI.LevelEventType.SetFilter : ADOFAI.LevelEventType.SetFilterAdvanced;
            var evt = new ADOFAI.LevelEvent(Math.Max(0, _floor), type);
            bool same = _target != null && _target.eventType == type;
            var src = same ? EditorEvents.EventData(_target) : null;
            bool own = same && CurrentFilter(_target) == fullName;
            if (src != null)
                foreach (var kv in src)
                    if (!kv.Key.StartsWith("filter", StringComparison.Ordinal)) evt[kv.Key] = kv.Value;
            SetFilterValue(evt, fullName);
            var d = EditorEvents.EventData(evt);
            if (d != null && d.ContainsKey("enabled")) evt["enabled"] = true;
            if (!_legacyMode)
                foreach (var p in ParamsOf(fullName))
                {
                    object v = p.Default;
                    bool off = false;
                    if (own && src.TryGetValue(p.Key, out var mine))
                    {
                        v = mine;
                        if (_target.disabled != null) _target.disabled.TryGetValue(p.Key, out off);
                    }
                    evt[p.Key] = v;
                    if (evt.disabled != null) evt.disabled[p.Key] = off;   // Decode reads every filter_ key's flag
                }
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
                if (remaining > 0) EditorEventPanel.ShowPanel(ed, type, 0);
                else try { ed.levelEventsPanel.ShowInspector(false, true); } catch { }
            }
            catch (Exception ex) { SapphireLog.Log("FilterPicker: delete failed: " + ex.Message); }
            if (ReferenceEquals(evt, _target)) SetTarget(FirstFilterEventOnTile(ed));
            _sig = long.MinValue;
        }

        /* The decoder FLATTENS filterProperties into the event data as individual
           TYPED filter_* keys (data["filter_Size"] = 100f, data["filter_Speed"] = 0, …);
           data["filterProperties"] itself stays null. Read those keys directly and write typed
           values back. A key that is missing or flagged in `disabled` is not saved, and the event
           then leaves that setting alone. */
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

        private static void CommitProp(Param p, string raw)
        {
            if (_target == null) return;
            var now = EditorEvents.EventData(_target);
            object cur = null;
            if (now != null) now.TryGetValue(p.Key, out cur);
            bool off = cur == null || _target.disabled != null && _target.disabled.TryGetValue(p.Key, out bool o) && o;
            raw = (raw ?? "").Trim();
            if (raw == (off ? "" : FormatVal(cur))) { FilterPreview.Unhover(); return; }   // left as it was
            object value = null;
            if (raw.Length > 0)
            {
                value = p.Type == typeof(Color) ? raw.TrimStart('#') : CoerceTo(raw, p.Type);
                // A typo would be stored as text, and the game reads this setting as a number.
                string hex = value as string;   // the game reads 6 or 8 digits
                bool ok = p.Type == typeof(Color) ? (hex.Length == 6 || hex.Length == 8) && ColorUtility.TryParseHtmlString("#" + hex, out _) : value.GetType() == p.Type;
                if (!ok) { FilterPreview.Unhover(); _sig = long.MinValue; return; }
            }
            Edit(evt =>
            {
                if (value != null) SetProp(evt, p.Key, value);
                else if (evt.disabled != null) evt.disabled[p.Key] = true;
                else EditorEvents.EventData(evt)?.Remove(p.Key);
            });
        }

        private static void ResetProps() => Edit(evt => { foreach (var p in ParamsOf(CurrentFilter(evt))) SetProp(evt, p.Key, p.Default); });

        // One undo step on every selected filter event that shows the same filter.
        private static void Edit(Action<ADOFAI.LevelEvent> change)
        {
            var ed = scnEditor.instance;
            if (ed == null || _target == null) return;
            string filter = CurrentFilter(_target);
            try
            {
                using (new SaveStateScope(ed))
                    foreach (var evt in Targets(ed)) if (CurrentFilter(evt) == filter) change(evt);
                EditorEventPanel.EventAfterCommit(ed, _target, null);
            }
            catch (Exception ex) { SapphireLog.Log("FilterPicker: setting edit failed: " + ex.Message); }
            FilterPreview.Unhover();
            _sig = long.MinValue;
        }

        // The slider is moving: the filter alone on screen at that value, nothing written yet.
        private static void DragProp(Param p, float to)
        {
            if (_target == null) return;
            string filter = CurrentFilter(_target);
            var evt = HoverEvent(filter);
            SetProp(evt, p.Key, p.Type == typeof(int) ? (object)(int)to : to);
            FilterPreview.Hover(filter, evt);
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
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.Selected;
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
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            _canvasGo.AddComponent<GraphicRaycaster>();
            _canvasRect = (RectTransform)_canvasGo.transform;
        }
    }
}
