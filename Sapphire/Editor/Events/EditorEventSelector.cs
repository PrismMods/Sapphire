using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Sapphire-native EVENT SELECTOR — the revamped palette replacing the old dock (which
       proxied the game's bottom-bar buttons). Persistent while editing, no selection
       required: a searchable, category-railed list of every event type, built from the
       game's own registries (ed.eventButtons for the catalog, GCS.levelEventIcons /
       eventCategoryIcons for art, RDString for names). Clicking arms the event as the
       stamp tool; digits pick the nth visible event while a tile is selected; Enter
       stamps — with the same input-field / angle-entry guards the old dock had.

       The SHELL (window, search field, category rail, viewport) is built once and
       persists; only the LIST rebuilds on search/category/armed changes — rebuilding the
       shell mid-keystroke destroyed the search field after every character. × collapses
       to a small reopen chip (and hands the game's bottom bar back). Dragging to a screen
       edge docks it Adobe-style. */
    internal static class EditorEventSelector
    {
        private static readonly PanelKit K = new PanelKit("SapphireEventSelector", 905, PanelW, focusable: true);
        private const float PanelW = 264f;
        private const float Pad = PanelKit.Pad;

        private static Vector2 _size = new Vector2(PanelW, 560f);
        private static RectTransform _viewport, _content;
        private static TMP_InputField _searchField;
        private static float _scroll;
        private static int _cat;
        private static readonly List<int> _recent = new List<int>();   // newest first, this session
        private const int RecentMax = 6;
        private static string _search = "";
        private static bool _userHidden;
        private static int _lastArmed = int.MinValue;
        private static bool _listDirty = true;
        private static CanvasGroup _barCg;

        private static readonly List<int> _catIds = new List<int>();
        private static readonly List<List<int>> _catTypes = new List<List<int>>();
        private static readonly List<RoundedRectGraphic> _railBgs = new List<RoundedRectGraphic>();
        private static readonly List<int> _visible = new List<int>();  // digit targets

        internal static bool Hovered
        {
            get
            {
                try
                {
                    return K.Visible && RectTransformUtility.RectangleContainsScreenPoint(
                        (RectTransform)K.PanelGo.transform, Input.mousePosition, null);
                }
                catch { return false; }
            }
        }

        // The left-dock tab strip owns open/close now — there is no chip to click back.
        internal static bool IsOpen => !_userHidden;
        internal static PanelKit Kit => K;
        internal static void SetOpen(bool v) { _userHidden = !v; }
        internal static bool TabAvailable()
        {
            var s = MainClass.Settings;
            if (s == null || !MainClass.EditorSuiteOn || !s.EditorEventDock) return false;
            try { var ed = scnEditor.instance; return ed != null && !ed.playMode; } catch { return false; }
        }

        internal static void Tick()
        {
            var s = MainClass.Settings;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool baseWant = s != null && MainClass.EditorSuiteOn && s.EditorEventDock
                         && ed != null && !ed.playMode;
            if (baseWant && !UI.FieldNav.Typing && !ConfirmBox.OwnsKeys && !CtrlOrCmd() && Keybinds.Down(Bind.EventSearch))
            {
                PanelKit.Reveal(K);
                _focusSearchAt = Time.frameCount + 1;   // a frame on, or the key types itself into the box
            }
            bool want = baseWant && !_userHidden;

            // A closed palette hands the vanilla bar back; one only tabbed away on the rail (Decorations
            // or Level settings took its slot) does not, since its tab is a click away.
            SyncGameBar(ed, want || (baseWant && PanelKit.OnRail(K)));
            if (!want)
            {
                K.Show(false);
                return;
            }

            EnsureCatalog(ed);
            if (_catIds.Count == 0) { K.Show(false); return; }

            if (!K.Built)
            {
                BuildShell();
                if (!_dockInited) { _dockInited = true; K.SetDock(1); } // docked left by default
                _listDirty = true;
            }
            int armed = EditorToolbar.CurrentEventTool;
            if (armed != _lastArmed) { _lastArmed = armed; _listDirty = true; }
            if (_listDirty) { _listDirty = false; BuildList(); }

            K.Show(true);
            ClampIntoView();
            if (_focusSearchAt >= 0 && Time.frameCount >= _focusSearchAt && _searchField != null)
            {
                _focusSearchAt = -1;
                _searchField.ActivateInputField();
            }
            TickKeys(ed);
            TickScroll();
            TickResize();
        }

        private static bool _dockInited;
        private static int _focusSearchAt = -1;

        // chrome-aware dock bounds: below the file row / toolbar, above the timeline strip
        private static float TopMargin() => 56f;

        private static float BottomInset()
        {
            // Measured top of the whole bottom chrome — strip plus the chip rows above it.
            float below = 0f;
            try { below = EditorEvents.BottomChromeTop; } catch { }
            return below > 0f ? below : 12f;
        }

        internal static void Dispose()
        {
            RestoreGameBar();
            K.Dispose();
            _viewport = null; _content = null; _searchField = null;
            _catIds.Clear(); _catTypes.Clear(); _visible.Clear(); _railBgs.Clear();
            _listDirty = true; _lastArmed = int.MinValue;
        }

        // ── the game's own bottom event bar is redundant while we're up ─────

        private static void SyncGameBar(scnEditor ed, bool hide)
        {
            try
            {
                var bar = ed != null ? ed.levelEventsBar : null;
                if (bar == null) { _barCg = null; return; }
                var go = bar.gameObject;
                if (_barCg == null || _barCg.gameObject != go)
                    _barCg = go.GetComponent<CanvasGroup>() ?? go.AddComponent<CanvasGroup>();
                float a = hide ? 0f : 1f;
                bool blk = !hide;
                // blocksRaycasts must track `hide` every frame, not only on an alpha change — the
                // game can re-enable raycasts on its (invisible) bar and a stuck-true blocker eats clicks.
                if (_barCg.alpha != a) _barCg.alpha = a;
                if (_barCg.blocksRaycasts != blk) _barCg.blocksRaycasts = blk;
            }
            catch { }
        }

        private static void RestoreGameBar()
        {
            if (_barCg != null)
            {
                try { _barCg.alpha = 1f; _barCg.blocksRaycasts = true; } catch { }
                _barCg = null;
            }
        }

        // ── catalog from the game's registry ────────────────────────────────

        private static void EnsureCatalog(scnEditor ed)
        {
            if (_catIds.Count > 0) return;
            try
            {
                foreach (var kv in ed.eventButtons)
                {
                    int cat = (int)kv.Key;
                    var types = new List<int>();
                    foreach (var leb in kv.Value)
                        if (leb != null && !types.Contains((int)leb.type)) types.Add((int)leb.type);
                    if (types.Count == 0) continue;
                    _catIds.Add(cat);
                    _catTypes.Add(types);
                }
            }
            catch { }
        }

        internal static string CatName(int cat)
        {
            switch (cat)
            {
                case 0: return Loc.T("Gameplay");
                case 1: return Loc.T("Track");
                case 2: return Loc.T("Decorations");
                case 3: return Loc.T("VFX");
                case 4: return Loc.T("Modifiers");
                case 5: return Loc.T("Conveniences");
                case 6: return Loc.T("DLC");
                case 7: return Loc.T("Favorites");
                default: return Loc.T("Other");
            }
        }

        internal static string TypeName(int type)
        {
            try
            {
                bool ex;
                var loc = GameCompat.StrCheck("editor." + (ADOFAI.LevelEventType)type, out ex, null);
                if (ex && !string.IsNullOrEmpty(loc)) return loc;
            }
            catch { }
            try { return ((ADOFAI.LevelEventType)type).ToString(); } catch { return type.ToString(); }
        }

        internal static Sprite TypeIcon(int type)
        {
            try
            {
                Sprite sp;
                if (GCS.levelEventIcons.TryGetValue((ADOFAI.LevelEventType)type, out sp)) return sp;
            }
            catch { }
            return null;
        }

        private static Sprite CatIcon(int cat)
        {
            try
            {
                Sprite sp;
                if (GCS.eventCategoryIcons.TryGetValue((ADOFAI.LevelEventCategory)cat, out sp)) return sp;
            }
            catch { }
            return null;
        }

        // ── shell: built once, survives list refreshes (and keystrokes) ─────

        private static void BuildShell()
        {
            K.Rebuild(Loc.T("Events"), () => { _userHidden = true; }, new Vector2(10f, -96f));
            var panel = (RectTransform)K.PanelGo.transform;
            panel.sizeDelta = _size;
            ResizeHandle.AttachAll(panel, true, 200f, 240f);
            K.OnDragEnd = () => K.SnapDockOnDragEnd();

            var cats = new List<EditorPanels.Category>();
            for (int i = 0; i < _catIds.Count; i++)
            {
                int idx = i;
                cats.Add(new EditorPanels.Category
                {
                    Name = CatName(_catIds[i]),
                    Icon = CatIcon(_catIds[i]),
                    Pick = () =>
                    {
                        _cat = idx;
                        _scroll = 0f;
                        // picking a category ends a search — matches Adobe palettes
                        _search = "";
                        if (_searchField != null) _searchField.SetTextWithoutNotify("");
                        _listDirty = true;
                    },
                });
            }
            _searchField = Theme.Panels.Selector(K.PanelGo.transform, Pad, _search, v =>
            {
                _search = v;
                _scroll = 0f;
                _listDirty = true;   // list only — the field itself must survive
            }, cats, _railBgs, _scroll, out _viewport, out _content);
            _searchField.onSubmit.AddListener(_ => SubmitSearch());
        }

        private static void Arm(int type)
        {
            EditorToolbar.SelectEventTool(type, TypeName(type));
            _recent.Remove(type); _recent.Insert(0, type);
            if (_recent.Count > RecentMax) _recent.RemoveAt(_recent.Count - 1);
            _listDirty = true; // re-tint the armed row
        }

        // Enter in the search box: the top result, onto the selected tile if there is one.
        private static void SubmitSearch()
        {
            if (string.IsNullOrEmpty(_search)) return;
            if (_listDirty) { _listDirty = false; BuildList(); }   // typed and entered in one frame
            if (_visible.Count == 0) return;
            Arm(_visible[0]);
            EditorToolbar.StampOnSelectedTile();
            _search = "";
            _scroll = 0f;
            _searchField.SetTextWithoutNotify("");
        }

        // ── list: the only part that rebuilds ───────────────────────────────

        private static void BuildList()
        {
            if (_content == null) return;
            for (int i = _content.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_content.GetChild(i).gameObject);

            bool searching = !string.IsNullOrEmpty(_search);
            var panels = Theme.Panels;
            panels.PaintRail(_railBgs, _cat, searching);

            _visible.Clear();
            if (searching)
            {
                string q = _search.Trim();
                var seen = new HashSet<int>();
                var scored = new List<KeyValuePair<int, int>>();
                foreach (var types in _catTypes)
                    foreach (var t in types)
                    {
                        if (!seen.Add(t)) continue;
                        int sc = PrismBridge.ScoreAny(q, TypeName(t), ((ADOFAI.LevelEventType)t).ToString());
                        if (sc >= 0) scored.Add(new KeyValuePair<int, int>(sc, t));
                    }
                UI.SettingsSearch.StableSortByKey(scored);
                foreach (var kv in scored) _visible.Add(kv.Value);
            }
            else if (_cat >= 0 && _cat < _catTypes.Count)
                _visible.AddRange(_catTypes[_cat]);

            int armed = EditorToolbar.CurrentEventTool;
            EditorPanels.Stamp Row(int type)
            {
                int t2 = type;
                return new EditorPanels.Stamp
                {
                    Name = TypeName(type),
                    Icon = TypeIcon(type),
                    Armed = type == armed,
                    // Like the digits: a second press adds it to the selected tile. With no tile to
                    // take it, it puts the tool down.
                    Arm = () =>
                    {
                        if (EditorToolbar.CurrentEventTool != t2) Arm(t2);
                        else if (!EditorToolbar.StampOnSelectedTile()) EditorToolbar.ClearEventTool();
                    },
                };
            }
            var rows = new List<EditorPanels.Stamp>();
            foreach (int type in _visible) rows.Add(Row(type));
            // Recent ones already in this list would only repeat it; a search shows none.
            List<EditorPanels.Stamp> recent = null;
            if (!searching)
                foreach (int type in _recent)
                    if (!_visible.Contains(type)) (recent ?? (recent = new List<EditorPanels.Stamp>())).Add(Row(type));
            string heading = searching ? string.Format(Loc.T("{0} results"), _visible.Count)
                           : _cat >= 0 && _cat < _catIds.Count ? CatName(_catIds[_cat]) : null;
            _content.sizeDelta = new Vector2(0f, panels.SelectorList(_content, rows,
                ShowsFilters() ? OpenFilterManager : (Action)null, heading, recent));
            ClampScroll();
        }

        /* The filter manager, pinned above the list whenever filter events are in it.

           It used to live only in the event PANEL's top bar, whose own comment says it has to
           be reachable from every tile because it is how the first filter gets added — but that
           panel hides itself on a tile with no events, so on exactly those tiles it was not.
           The palette is up whenever a tile is, and is where events get added.

           Deliberately outside _visible, so the digits still pick the same events they did. */
        private static bool ShowsFilters()
        {
            foreach (int t in _visible)
                if (t == (int)ADOFAI.LevelEventType.SetFilterAdvanced
                    || t == (int)ADOFAI.LevelEventType.SetFilter) return true;
            return false;
        }

        // Bound to the selected tile's filter event when it has one, else unbound — the same
        // rule the event panel's button uses.
        private static void OpenFilterManager()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            int floor = -1;
            ADOFAI.LevelEvent filt = null;
            try
            {
                if (ed != null && ed.selectedFloors != null && ed.selectedFloors.Count > 0)
                    floor = ed.selectedFloors[0].seqID;
                if (floor >= 0)
                    foreach (var e in ed.events)
                        if (e != null && e.floor == floor
                            && (e.eventType == ADOFAI.LevelEventType.SetFilterAdvanced
                                || e.eventType == ADOFAI.LevelEventType.SetFilter)) { filt = e; break; }
            }
            catch { }
            EditorFilterPicker.Open(filt, floor);
        }

        // ── keys: digits pick/insert the nth visible event, [ ] change group, Enter stamps ──

        private static int _keysFrame = -10;

        // The Harmony guards stand the game's [ / ] category nav down while these keys are ours.
        internal static bool OwnsBrackets =>
            Time.frameCount - _keysFrame <= 1 && !EditorQuickChart.BracketSpeedActive();

        private static void TickKeys(scnEditor ed)
        {
            _keysFrame = Time.frameCount;
            if (UI.FieldNav.Typing || EditorQuickEdit.Picking || ConfirmBox.OwnsKeys) return;
            bool mod = CtrlOrCmd()
                    || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            // [ / ] walk the groups like the game's event pages (Shift = first / last), unless
            // quick chart is using them on this tile's SetSpeed.
            bool prev = Input.GetKeyDown(KeyCode.LeftBracket), next = Input.GetKeyDown(KeyCode.RightBracket);
            if ((prev || next) && !mod && _catIds.Count > 0 && !EditorQuickChart.BracketSpeedActive())
            {
                int n = _catIds.Count;
                _cat = shift ? (prev ? 0 : n - 1) : ((_cat + (next ? 1 : -1)) % n + n) % n;
                _scroll = 0f;
                _search = "";
                if (_searchField != null) _searchField.SetTextWithoutNotify("");
                _listDirty = true;
            }

            try
            {
                if ((ed.selectedFloors == null || ed.selectedFloors.Count == 0) && EditorPicks.Count == 0) return;
            }
            catch { return; }

            /* Digits follow the game (insert the nth event and select it), with one guard: a
               digit for an event that isn't the picked one only switches to it — the tile's own
               event of that type opens in the panel — and the next press inserts. */
            if (!mod && !shift)
                for (int d = 0; d < 9 && d < _visible.Count; d++)
                {
                    if (!Input.GetKeyDown(KeyCode.Alpha1 + d)) continue;
                    int t = _visible[d];
                    EditorKeyHints.Used("EventDigits");
                    if (EditorToolbar.CurrentEventTool != t)
                    {
                        EditorToolbar.SelectEventTool(t, TypeName(t));
                        FocusOnTile(ed, t);
                    }
                    else EditorToolbar.StampOnSelectedTile();
                    _listDirty = true;
                    break;
                }
            if ((Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                && !ArbitraryAngleInputOpen(ed) && EditorToolbar.StampOnSelectedTile())
                EditorKeyHints.Used("EventEnter");
        }

        private static bool CtrlOrCmd() =>
            Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
            || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);

        private static void FocusOnTile(scnEditor ed, int type)
        {
            try
            {
                if (!ed.SelectionIsSingle()) return;
                int seq = ed.selectedFloors[0].seqID;
                foreach (var e in ed.events)
                    if (e != null && e.floor == seq && (int)e.eventType == type) { EditorEventPanel.Focus(e); return; }
            }
            catch { }
        }

        private static bool ArbitraryAngleInputOpen(scnEditor ed)
        {
            try
            {
                return ed.floorButtonArbitraryContainer != null
                    && ed.floorButtonArbitraryContainer.activeInHierarchy;
            }
            catch { return false; }
        }

        // ── scroll / resize / clamp ─────────────────────────────────────────

        private static void TickScroll()
        {
            if (_viewport == null || _content == null) return;
            float wheel = MainClass.WheelY;
            if (Mathf.Abs(wheel) < 0.01f) return;
            if (!RectTransformUtility.RectangleContainsScreenPoint(_viewport, Input.mousePosition, null)) return;
            _scroll = Mathf.Clamp(_scroll - wheel * 60f, 0f,
                Mathf.Max(0f, _content.sizeDelta.y - _viewport.rect.height));
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private static void ClampScroll()
        {
            if (_viewport == null || _content == null) return;
            _scroll = Mathf.Clamp(_scroll, 0f, Mathf.Max(0f, _content.sizeDelta.y - _viewport.rect.height));
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private static void TickResize()
        {
            if (!K.Built) return;
            var r = (RectTransform)K.PanelGo.transform;
            if ((r.sizeDelta - _size).sqrMagnitude > 1f)
            {
                _size = r.sizeDelta;
                ClampScroll();
            }
        }

        private static void ClampIntoView()
        {
            if (!K.Built) return;
            var r = (RectTransform)K.PanelGo.transform;
            var canvas = (RectTransform)K.CanvasGo.transform;
            var p = r.anchoredPosition;
            p.x = Mathf.Clamp(p.x, 0f, Mathf.Max(0f, canvas.rect.width - 80f));
            p.y = Mathf.Clamp(p.y, -(canvas.rect.height - 40f), 0f);
            if ((p - r.anchoredPosition).sqrMagnitude > 0.01f) r.anchoredPosition = p;
        }
    }
}
