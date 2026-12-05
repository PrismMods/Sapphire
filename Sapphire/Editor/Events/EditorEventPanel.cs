using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Sapphire-native EVENT INSPECTOR — replaces the game's event settings panel visuals.
       The game panel stays alive INVISIBLY as the model (its state, undo plumbing, and
       ShowPanel refreshes keep working, so every module that syncs through it still does);
       this window renders the view from the game's own PropertyInfo registry
       (GCS.levelEventsInfo): localized labels, showIf gating, per-property disable
       toggles, and control types matched to the value. Floating + resizable.

       Scope guard: shown only for a SINGLE selected floor. Decorations are NOT this
       panel's job — EditorDecoInspector owns them — but the game panel stays hidden for
       them too, so a selected decoration can't resurrect the vanilla inspector on top. */
    internal static class EditorEventPanel
    {
        private static readonly PanelKit K = new PanelKit("SapphireEventPanel", 902, PanelW, focusable: true);
        private const float PanelW = 370f;
        private const float Pad = PanelKit.Pad, RowH = PanelKit.RowH, Gap = PanelKit.Gap;
        private const float HeaderH = 28f;

        private static Vector2 _size = new Vector2(PanelW, 640f);
        private static RectTransform _viewport, _content;
        private static float _scroll;
        private static int _floor = -1;
        private static readonly HashSet<int> _expandedTypes = new HashSet<int>();   // tree: type nodes
        // Switching tiles fades the rebuilt list in.
        private static float _listAnim = 1f;
        private static bool _animList;
        /* Expand/collapse motion. Toggling rebuilds the whole tree, so the rows that move are NEW
           rows: the toggled header's y is recorded while building, every row below it starts
           where its predecessor sat (offset by the height change) and slides home, and an
           expand's body is uncovered by that slide rather than fading in under rows still
           passing over it. */
        private static long _motionKey = long.MinValue;   // node toggled; built rows are measured against it
        private static float _motionOldH, _motionHeadY, _motionT = 1f, _motionDelta, _motionCurtain;
        private static bool _motionHeadSeen;
        private static int _motionFirstChild;             // rows before this index are the destroyed old tree
        private static readonly List<RectTransform> _mRows = new List<RectTransform>();
        private static readonly List<Vector2> _mBase = new List<Vector2>();
        private static readonly List<float> _mBottom = new List<float>();   // NaN = slides; else body row, fades
        /* Keyboard rows: every visible header in display order (a group header selects its whole
           group, like a click), rebuilt with the content. The cursor is held by row KEY, not
           index, so it survives an expand shifting everything below it. */
        private static readonly List<List<ADOFAI.LevelEvent>> _rows = new List<List<ADOFAI.LevelEvent>>();
        private static readonly List<long> _rowKeys = new List<long>();
        private static readonly List<float> _rowY = new List<float>(), _rowH = new List<float>();
        private static long _cursorKey = long.MinValue, _rowAnchorKey = long.MinValue;
        private static bool _revealCursor;
        private static int _shownFrame = -10;
        private static long _sig;
        private const long EmptySig = -1L;     // _sig marker: scanned, tile has no events
        private static bool _empty;            // last scan found nothing on this floor
        private static bool _dirty;            // a scan/rebuild is pending
        private static int _scanCd;            // frames until the next external-change rescan
        private static CanvasGroup _gameCg;    // the hidden game panel
        /* Free selection across the tree: ctrl-click toggles a row, shift-click takes the range
           since the last anchor, in the flattened display order (_flat). A plain click selects
           one row; the +/› glyph expands. Selection drives the batch
           bar (copy / delete) and survives content rebuilds because it holds the LevelEvent
           references themselves, not row indices. */
        private static readonly HashSet<ADOFAI.LevelEvent> _sel = new HashSet<ADOFAI.LevelEvent>();
        private static readonly List<ADOFAI.LevelEvent> _flat = new List<ADOFAI.LevelEvent>();
        private static ADOFAI.LevelEvent _anchor;
        // Last row the user touched — mirrored onto the hidden game panel so ITS hotkeys act on
        // the same event (see SyncGameSelection).
        private static ADOFAI.LevelEvent _gameSel;
        /* Detail view: a picked event's fields replace the list (Esc back, Up/Down step through
           the tile's events). Null = the list. */
        private static ADOFAI.LevelEvent _detail;
        // A page opened on a selection of several edits them all, through _detail (MultiEdit).
        private static readonly MultiEdit _multi = new MultiEdit();

        /* Finder-style browsing, as in the decoration browser: an icon grid (a type with several
           events is a stack, opened into its events) or the type list, and an event's settings on
           a page of their own. A place is a page (Detail) or, in the icon view, a stack (Type,
           -1 = none), in a folder of the tile's (EventFolders; -1 = the tile itself); ← → walk the
           places visited. A level shows its folders first, then its own events by type. */
        private static bool _icons = true;
        private static int _vtype = -1, _vfolder = -1;
        private struct Place { public int Type, Folder; public ADOFAI.LevelEvent Detail; }
        private static readonly List<Place> _hist = new List<Place> { new Place { Type = -1, Folder = -1 } };
        private static EventFolders.Layout _layout = new EventFolders.Layout();
        private static List<ADOFAI.LevelEvent> _tile = new List<ADOFAI.LevelEvent>();   // the tile's events, folder markers too, in level order
        // Non-empty: the browser shows the tile's events that match, from every folder (Matches).
        private static string _search = "";
        // The user went up from the page of a tile's only event: it stays closed on this tile.
        private static bool _loneLeft;
        private static int _histAt;
        private static readonly FileBrowserKit.Marquee _mq = new FileBrowserKit.Marquee();
        private static readonly HashSet<ADOFAI.LevelEvent> _mqBase = new HashSet<ADOFAI.LevelEvent>(), _mqHit = new HashSet<ADOFAI.LevelEvent>();
        private static readonly List<KeyValuePair<RectTransform, int>> _cellHits = new List<KeyValuePair<RectTransform, int>>();   // a row's hit area, this build
        private static int _escFrame = -1;
        private static bool _userHidden;       // × collapsed the panel to the chip (tile stays selected)
        private static GameObject _chipGo;     // reopen chip while collapsed
        private static TextMeshProUGUI _chipLabel;

        internal static bool PointerOver() =>
            K.Visible && RectTransformUtility.RectangleContainsScreenPoint((RectTransform)K.PanelGo.transform, Input.mousePosition, null);

        internal static int CurrentFloor => _floor;

        /* A tab on the right rail with the VFX window. "Open" is what the user sees: not
           collapsed AND a tile with events on show, so a bare selection doesn't hold the rail
           open over nothing. */
        internal static PanelKit Kit => K;
        internal static bool IsOpen => !_userHidden && Time.frameCount - _shownFrame <= 1;
        internal static void SetOpen(bool v) { _userHidden = !v; _sig = 0; }
        internal static bool TabAvailable()
        {
            var s = MainClass.Settings;
            if (s == null || !MainClass.EditorSuiteOn || !s.EditorNativeInspector) return false;
            try { var ed = scnEditor.instance; return ed != null && !ed.playMode && TileHasEvents(ed); } catch { return false; }
        }

        private static int _availFloor = -2, _availFrame;
        private static bool _availHas;

        /* The rail lists the tab only for a single tile that has events (the panel itself already
           hides on an empty one). Rescanned on a floor change or every 20 frames, since an undo or
           the selector can add the first event; never per frame, which costs on a big level. */
        private static bool TileHasEvents(scnEditor ed)
        {
            int floor = -1;
            if (ed.selectedFloors != null && ed.selectedFloors.Count == 1 && ed.selectedFloors[0] != null)
                floor = ed.selectedFloors[0].seqID;
            if (floor < 0) return false;
            if (floor == _availFloor && Time.frameCount - _availFrame < 20) return _availHas;
            _availFloor = floor; _availFrame = Time.frameCount; _availHas = false;
            foreach (var e in ed.events) if (e != null && e.floor == floor) { _availHas = true; break; }
            return _availHas;
        }

        /* What a drag from `row` carries: the whole selection when the row is part of it (every
           type in it, display order), else just the row — the way a file manager drags. */
        internal static List<ADOFAI.LevelEvent> DragSet(List<ADOFAI.LevelEvent> row)
        {
            bool inSel = false;
            foreach (var e in row) if (_sel.Contains(e)) { inSel = true; break; }
            if (!inSel || _sel.Count <= 1) return row;
            var all = new List<ADOFAI.LevelEvent>();
            foreach (var e in _flat) if (_sel.Contains(e)) all.Add(e);
            return all;
        }

        // Values changed under the panel (a variable edit): redraw so formula fields show them.
        internal static void Refresh() => _sig = 0;

        // Esc that leaves the detail view keeps the tile selected (DeselectAll guard) and leaves
        // armed tools alone.
        internal static bool SwallowsEsc =>
            (_detail != null && Time.frameCount - _shownFrame <= 1) || _escFrame == Time.frameCount;

        // Select one event and open its details (a fresh insert, a number-key switch).
        internal static void Focus(ADOFAI.LevelEvent evt)
        {
            if (evt == null) return;
            _sel.Clear(); _sel.Add(evt); _anchor = evt; _gameSel = evt;
            Go(_vtype, evt);
        }

        internal static void Tick()
        {
            EditorJsonEdit.Tick();   // opened from a comment's page here
            var s = MainClass.Settings;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool active = s != null && MainClass.EditorSuiteOn && s.EditorNativeInspector
                       && ed != null && !ed.playMode;

            int floor = -1;
            if (active)
            {
                try
                {
                    if (ed.selectedFloors != null && ed.selectedFloors.Count == 1 && ed.selectedFloors[0] != null)
                        floor = ed.selectedFloors[0].seqID;
                }
                catch { }
            }

            if (active && Keybinds.Down(Bind.DeleteTileEvents) && !UI.FieldNav.Typing && !ConfirmBox.OwnsKeys
                && !(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                     || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)))
                DeleteSelectedTilesEvents(ed);

            // Sapphire owns the decoration inspector now (EditorDecoInspector) — a selected
            // decoration must not resurrect the game's panel behind it (SelectDecoration sets
            // decorationSelected, which un-hides it at alpha 1 with raycasts on).
            SyncGamePanelHidden(ed, active);

            // Collapsible like the event selector: × collapses to a reopen chip (keeping the tile
            // SELECTED — better chart visibility, esp. in quick-chart), the chip reopens it.
            bool baseWant = active && floor >= 0;
            ShowChip(baseWant && _userHidden && !PanelKit.OnRail(K), floor);
            if (!baseWant || _userHidden)
            {
                K.Show(false);
                _mq.End();
                // Don't close the SHARED dropdown here: it may belong to the level-settings panel,
                // not us. On a File>New level no floor is selected (NewLevel DeselectFloors), so this
                // path runs every frame and was killing the level-menu dropdown the instant it opened.
                // Our own dropdowns still close via EditorDropdown.Tick's backstop (hidden content →
                // trigger !activeInHierarchy), which runs later in the same frame.
                if (!baseWant) { _floor = -1; _sig = 0; _empty = false; } // real close resets; collapse keeps state
                return;
            }

            /* Per-frame cost control: FloorEvents (allocs a list, scans ALL level events) and
               Sig are only run when something might have changed — a floor change (cheap to
               detect above), one of OUR edits (which force _sig = 0), or a periodic rescan
               to catch external edits (undo). On a static selection the tick is nearly free;
               scanning every frame is what dropped a big level from 120 to ~80fps. */
            bool floorChanged = floor != _floor;
            if (floorChanged)
            {
                _floor = floor; SeedExpansion(); _scroll = 0f; _dirty = true; _animList = true;
                _sel.Clear(); _anchor = null; _gameSel = null; _detail = null;   // selection is per-tile
                _loneLeft = false;
                ResetNav();
                _mq.End();
            }
            TickMarquee();   // before the redraw: the cells it tests are this frame's
            if (Input.GetMouseButtonDown(1) && !_mq.Active && !EventDrag.Active) OpenContext(ed);
            if (_sig == 0) _dirty = true;                       // an edit / tab click asked to redraw
            if (--_scanCd <= 0) { _scanCd = 12; _dirty = true; } // ~1/12-frame external-change catch

            if (_dirty)
            {
                _dirty = false;
                var events = FloorEvents(ed, floor);
                /* Empty tile: latch it instead of clobbering _floor/_sig. Resetting those
                   made floorChanged (and the _sig == 0 redraw request) true again on the
                   very next frame, so FloorEvents — a list alloc plus a scan of EVERY event
                   in the level — re-ran every frame for as long as an eventless tile stayed
                   selected, which is most of the time while building. EmptySig is only a
                   "scanned, nothing here" marker; floor changes, our own edits (_sig = 0)
                   and the 12-frame external-change rescan all still force a re-scan. */
                if (events.Count == 0) { K.Show(false); _empty = true; _sig = EmptySig; return; }
                // A new tile, or the first event landing on an empty one.
                if (floorChanged || _empty) SeedSelection();
                _empty = false;
                // Shell (panel/header/viewport/resize) built once + on floor change; expanding
                // a section rebuilds only the CONTENT tree.
                bool rebuildContent = false;
                if (!K.Built || floorChanged) { BuildShell(ed); rebuildContent = true; }
                long sig = Sig(ed, floor, events);
                if (sig != _sig) { _sig = sig; rebuildContent = true; }
                if (rebuildContent) { BuildContent(ed, events); BeginMotion(); RevealCursor(); }
                if (_animList) { _animList = false; _listAnim = 0f; _motionKey = long.MinValue; }
            }
            // Nothing to show until the first scan, or when the latch says the tile is empty
            // (K may still be built from a previously selected tile).
            else if (!K.Built || _empty) { K.Show(false); return; }

            SyncGameSelection(ed);
            if (_content != null) UI.UiAnim.Step(_content.gameObject, true, ref _listAnim, false);
            TickMotion();
            K.Show(true);
            _shownFrame = Time.frameCount;
            if (_detail != null && Input.GetKeyDown(KeyCode.Escape) && !UI.FieldNav.Typing && !ConfirmBox.OwnsKeys)
            {
                CloseDetail();
                _escFrame = Time.frameCount;
            }
            TickArrows();
            ClampIntoView();
            TickScroll();
            TickResize();
        }

        /* The game's event hotkeys — Ctrl+C (copy this event), Ctrl+Shift+C (every event of its
           type), Ctrl+X — don't look at any UI: scnEditor.CopyOfFloor / CutFloor read
           InspectorPanel.selectedEvent + selectedEventType straight off the panel we keep hidden,
           which only ever moves when the GAME shows a panel. So a row picked in this window has
           to be written onto those two fields or the hotkey copies whatever tab the game last
           opened.

           Re-asserted every frame rather than once per click: the game rewrites both fields
           whenever it shows a panel itself (tile reselect, undo, our own AfterCommit refresh),
           and a stale pair silently copies the wrong event. */
        private static void SyncGameSelection(scnEditor ed)
        {
            if (_gameSel == null) return;
            try
            {
                var p = ed.levelEventsPanel;
                if (p == null) return;
                if (!ReferenceEquals(p.selectedEvent, _gameSel)) p.selectedEvent = _gameSel;
                if (p.selectedEventType != _gameSel.eventType) p.selectedEventType = _gameSel.eventType;
            }
            catch { }
        }

        private static bool _dockInited;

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
            EditorJsonEdit.Dispose();
            RestoreGamePanel();
            K.Dispose();
            if (_chipGo != null) UnityEngine.Object.Destroy(_chipGo);
            _chipGo = null; _chipLabel = null; _userHidden = false;
            _viewport = null; _content = null; _sig = 0; _floor = -1; _empty = false;
        }

        // ── game panel hide/restore (visuals only — it stays the model) ─────

        private static CanvasGroup _tabsCg;   // the tab strip lives on a SEPARATE root

        private static void SyncGamePanelHidden(scnEditor ed, bool hide)
        {
            try
            {
                var panel = ed != null ? ed.levelEventsPanel : null;
                if (panel == null) { _gameCg = null; _tabsCg = null; return; }
                var go = panel.gameObject;
                if (_gameCg == null || _gameCg.gameObject != go)
                    _gameCg = go.GetComponent<CanvasGroup>() ?? go.AddComponent<CanvasGroup>();
                float a = hide ? 0f : 1f;
                bool blk = !hide;
                // blocksRaycasts must track `hide` EVERY frame, not only when alpha changes:
                // the game can re-enable raycasts on its (invisible) panel, and a stuck-true
                // blocker on a hidden-but-onscreen panel silently eats tile clicks.
                if (_gameCg.alpha != a) _gameCg.alpha = a;
                if (_gameCg.blocksRaycasts != blk) _gameCg.blocksRaycasts = blk;
                // titleCanvas/messageCanvas are NESTED Canvas objects, so the parent CanvasGroup's
                // alpha=0 does NOT hide them (a child Canvas breaks alpha inheritance) — they keep
                // rendering (reskinned) and show through once docked panels stop occluding them.
                // Disable the Canvas component outright while hidden.
                SetCanvasEnabled(panel.titleCanvas, !hide);
                SetCanvasEnabled(panel.messageCanvas, !hide);
                // the event-type tab strip is its own root object — our sections replace it
                var tabs = ed.inspectorTabs;
                if (tabs != null)
                {
                    var tGo = tabs.gameObject;
                    if (_tabsCg == null || _tabsCg.gameObject != tGo)
                        _tabsCg = tGo.GetComponent<CanvasGroup>() ?? tGo.AddComponent<CanvasGroup>();
                    if (_tabsCg.alpha != a) _tabsCg.alpha = a;
                    if (_tabsCg.blocksRaycasts != blk) _tabsCg.blocksRaycasts = blk;
                }
            }
            catch { }
        }

        // Nested Canvas child (titleCanvas/messageCanvas): toggle its Canvas.enabled without
        // touching activeSelf, so we don't fight the game's own show/hide of these objects.
        private static void SetCanvasEnabled(GameObject go, bool enabled)
        {
            if (go == null) return;
            try { var c = go.GetComponent<Canvas>(); if (c != null && c.enabled != enabled) c.enabled = enabled; }
            catch { }
        }

        private static void RestoreGamePanel()
        {
            if (_gameCg != null)
            {
                try { _gameCg.alpha = 1f; _gameCg.blocksRaycasts = true; } catch { }
                _gameCg = null;
            }
            if (_tabsCg != null)
            {
                try { _tabsCg.alpha = 1f; _tabsCg.blocksRaycasts = true; } catch { }
                _tabsCg = null;
            }
            try
            {
                var p = scnEditor.instance != null ? scnEditor.instance.levelEventsPanel : null;
                if (p != null) { SetCanvasEnabled(p.titleCanvas, true); SetCanvasEnabled(p.messageCanvas, true); }
            }
            catch { }
        }

        // ── collapse chip (the way back after ×; the tile stays selected) ────
        private static void ShowChip(bool show, int floor)
        {
            K.ChipAlive = show; // keeps the panel's canvas alive for the chip while the panel is hidden
            if (!show)
            {
                if (_chipGo != null && _chipGo.activeSelf) _chipGo.SetActive(false);
                return;
            }
            if (_chipGo == null)
            {
                if (K.CanvasGo == null) return; // canvas exists once the shell was ever built
                _chipGo = new GameObject("Chip", typeof(RectTransform));
                _chipGo.transform.SetParent(K.CanvasGo.transform, false);
                var r = (RectTransform)_chipGo.transform;
                r.anchorMin = r.anchorMax = new Vector2(1f, 1f); // top-RIGHT (this is the right panel)
                r.pivot = new Vector2(1f, 1f);
                r.anchoredPosition = new Vector2(-10f, -64f);    // below the master switch
                r.sizeDelta = new Vector2(104f, 24f);
                var bg = _chipGo.AddComponent<RoundedRectGraphic>();
                bg.Radius = 7f;
                bg.color = new Color(0.10f, 0.10f, 0.12f, 0.94f);
                bg.BorderWidth = 1f;
                bg.BorderColor = new Color(1f, 1f, 1f, 0.12f);
                bg.raycastTarget = true;
                var lGo = new GameObject("L", typeof(RectTransform));
                lGo.transform.SetParent(_chipGo.transform, false);
                var lr = (RectTransform)lGo.transform;
                lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
                lr.offsetMin = lr.offsetMax = Vector2.zero;
                _chipLabel = UIBuilder.Tmp(lGo, "", 11.5f, TextAnchor.MiddleCenter, Theme.Text);
                _chipLabel.raycastTarget = false;
                UI.ClickHandler.Attach(_chipGo, () => { _userHidden = false; _sig = 0; });
            }
            if (_chipLabel != null)
            {
                string t = "› " + Loc.T("Events") + " #" + floor;
                if (_chipLabel.text != t) _chipLabel.text = t;
            }
            if (!_chipGo.activeSelf) _chipGo.SetActive(true);
        }

        // ── data ─────────────────────────────────────────────────────────────

        private static List<ADOFAI.LevelEvent> FloorEvents(scnEditor ed, int floor)
        {
            var list = new List<ADOFAI.LevelEvent>();
            try
            {
                foreach (var e in ed.events)
                    if (e != null && e.floor == floor) list.Add(e);
            }
            catch { }
            return list;
        }

        private static long Sig(scnEditor ed, int floor, List<ADOFAI.LevelEvent> events)
        {
            long h = 17;
            h = h * 31 + floor;
            foreach (var t in _expandedTypes) h += (t + 1) * 733;   // commutative — set order varies
            h = h * 31 + (_icons ? 1 : 0); h = h * 31 + _vtype; h = h * 31 + _vfolder; h = h * 31 + _search.GetHashCode(); h = h * 31 + _histAt; h = h * 31 + _hist.Count;
            if (_detail != null) h += 7919L * (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_detail) + 1L);
            foreach (var e in events)
            {
                h = h * 31 + (int)e.eventType;
                h = h * 31 + TargetTag(e).GetHashCode();
                h = h * 31 + (e.active ? 0 : 1);   // the off badge
                if (e.eventType == ADOFAI.LevelEventType.EditorComment && EventFolders.IsMarker(e))
                    h = h * 31 + (e["comment"] as string ?? "").GetHashCode();
                if (_sel.Contains(e)) h += 4099;   // commutative — selection tints the rows
            }
            return h;
        }

        private static void SeedExpansion()
        {
            _expandedTypes.Clear();
        }

        /* A tile opens with nothing selected and the tree collapsed (user call): a click or the
           first ↑/↓ picks a row. With _gameSel null the game keeps its own panel selection, as
           in vanilla, so its hotkeys behave as they do without Sapphire. */
        private static void SeedSelection()
        {
            _sel.Clear(); _anchor = null; _gameSel = null; _detail = null;
            _cursorKey = _rowAnchorKey = long.MinValue;
            ResetNav();
        }

        private static void ResetNav()
        {
            _vtype = -1; _vfolder = -1; _detail = null;
            _hist.Clear(); _hist.Add(new Place { Type = -1, Folder = -1 }); _histAt = 0;
        }

        internal static ADOFAI.LevelEventInfo InfoOf(ADOFAI.LevelEvent evt)
        {
            try
            {
                ADOFAI.LevelEventInfo info;
                if (GCS.levelEventsInfo.TryGetValue(evt.eventType.ToString(), out info)) return info;
            }
            catch { }
            return null;
        }

        internal static string EventTitle(ADOFAI.LevelEvent evt)
        {
            try
            {
                bool ex;
                var loc = GameCompat.StrCheck("editor." + evt.eventType, out ex, null);
                if (ex && !string.IsNullOrEmpty(loc)) return loc;
            }
            catch { }
            return evt.eventType.ToString();
        }

        // ── UI ───────────────────────────────────────────────────────────────

        // built once (+ on floor change): the window, header, resize handles, scroll viewport
        private static void BuildShell(scnEditor ed)
        {
            K.LblW = 118f;
            K.Rebuild(Loc.T("Events") + " · #" + _floor, () =>
            {
                _userHidden = true; // collapse to the reopen chip; keep the tile SELECTED
            }, new Vector2(1495f, -72f));
            var panel = (RectTransform)K.PanelGo.transform;
            panel.sizeDelta = _size;
            ResizeHandle.AttachAll(panel, true, 280f, 240f);
            K.OnDragEnd = () => K.SnapDockOnDragEnd(); // Adobe-style edge docking
            if (!_dockInited) { _dockInited = true; K.SetDock(2); } // docked right by default

            // masked scroll viewport between header and bottom pad
            var vpGo = new GameObject("View", typeof(RectTransform));
            vpGo.transform.SetParent(K.PanelGo.transform, false);
            _viewport = (RectTransform)vpGo.transform;
            _viewport.anchorMin = new Vector2(0f, 0f);
            _viewport.anchorMax = new Vector2(1f, 1f);
            _viewport.offsetMin = new Vector2(0f, 3f);
            // Flush to the header: the first row's own top gap is Gap, like every other row's.
            _viewport.offsetMax = new Vector2(0f, -HeaderH);
            vpGo.AddComponent<RectMask2D>();
            var vpImg = vpGo.AddComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0.01f);
            vpImg.raycastTarget = true; // wheel target
            // Clicks on empty space (and handler-less labels) bubble up here: deselect, like the chip.
            UI.ClickHandler.Attach(vpGo, () =>
            {
                if (_detail != null || _sel.Count == 0) return;
                _sel.Clear(); _anchor = null; _sig = 0;
            });
            MarqueeStart.Attach(vpGo, BeginMarquee);
            EventDropTarget.Attach(vpGo, Loc.T("to the end"), evs => _detail == null && _vtype < 0, evs =>
            {
                var f = _layout.Get(_vfolder);
                if (f != null && f.Close != null) MoveEvents(evs, f.Close, null);
                else MoveEvents(evs, null, Last());
            });

            var cGo = new GameObject("Content", typeof(RectTransform));
            cGo.transform.SetParent(vpGo.transform, false);
            _content = (RectTransform)cGo.transform;
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        // rebuilt on every expand/collapse — ONLY the scroll content, not the whole panel
        private static void BuildContent(scnEditor ed, List<ADOFAI.LevelEvent> events)
        {
            if (_content == null) return;
            _ctx.PanelW = _bulkCtx.PanelW = _size.x; // rows/dropdowns re-fit the current panel width (viewport = full width)
            for (int i = _content.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_content.GetChild(i).gameObject);
            // Destroy is deferred: the old rows stay children until the frame ends.
            _motionFirstChild = _content.childCount;
            _mRows.Clear(); _mBase.Clear(); _mBottom.Clear(); _motionT = 1f;
            _rows.Clear(); _rowKeys.Clear(); _rowY.Clear(); _rowH.Clear(); _cellHits.Clear();

            _tile = events;
            _layout = EventFolders.Read(events);
            if (_detail != null && !events.Contains(_detail)) _detail = null;
            // a tile with a single event shows its settings straight away, until the user goes up
            if (_detail == null && !_loneLeft && _search.Length == 0)
            {
                var real = events.FindAll(e => !EventFolders.IsMarker(e));
                if (real.Count == 1)
                {
                    _detail = real[0];
                    _sel.Clear(); _sel.Add(_detail); _anchor = _gameSel = _detail;
                    var lp = _hist[_histAt]; lp.Detail = _detail; _hist[_histAt] = lp;
                }
            }
            // a page shows in the folder its event is in (Focus from elsewhere, an undo)
            int df = _detail != null ? _layout.Of(_detail) : _vfolder;
            if (_layout.Get(df) == null) df = -1;
            if (df != _vfolder) { _vfolder = df; var hp = _hist[_histAt]; hp.Folder = df; _hist[_histAt] = hp; }
            bool searching = _search.Length > 0;
            var subs = searching ? new List<EventFolders.Folder>() : _layout.Folders.FindAll(f => f.Parent == _vfolder);

            // tree view: this level's events grouped by TYPE, instances as child nodes
            var order = new List<int>();
            var groups = new Dictionary<int, List<ADOFAI.LevelEvent>>();
            foreach (var e in events)
            {
                if (EventFolders.IsMarker(e) || (searching ? !Matches(e) : _layout.Of(e) != _vfolder)) continue;
                int t = (int)e.eventType;
                List<ADOFAI.LevelEvent> l;
                if (!groups.TryGetValue(t, out l)) { l = new List<ADOFAI.LevelEvent>(); groups[t] = l; order.Add(t); }
                l.Add(e);
            }
            // twirls last (user call): the rest reads first
            int twirl = (int)ADOFAI.LevelEventType.Twirl;
            if (order.Remove(twirl)) order.Add(twirl);
            // Flattened display order backs shift-range selection; group order, then instances.
            _flat.Clear();
            foreach (var t in order) _flat.AddRange(groups[t]);
            _sel.RemoveWhere(e => !_flat.Contains(e));   // deleted/undone events drop out
            if (_gameSel != null && !_flat.Contains(_gameSel)) _gameSel = null;
            if (_detail != null && !_flat.Contains(_detail)) _detail = null;
            // a stack down to one event is gone (and the list has no stacks to be in)
            List<ADOFAI.LevelEvent> open;
            if (_vtype >= 0 && (!_icons || !groups.TryGetValue(_vtype, out open) || open.Count < 2)) _vtype = -1;

            float y = -Gap;   // uniform: every row owns Gap above it, including the first
            if (_detail != null) y = DetailView(ed, y);
            else
            {
                _multi.Unstage();   // leaving the bulk page drops what wasn't applied
                y = TopBar(ed, events, y);
                y = NavBar(y, true);
                if (_vtype < 0) y = SearchRow(y);
                if (_vfolder >= 0 && _vtype < 0 && !searching) y = FolderBar(ed, y);
                if (_icons) y = IconView(order, groups, subs, y);
                else
                {
                    foreach (var f in subs) y = FolderRow(f, y);
                    foreach (var t in order)
                        y = TypeSection(ed, t, groups[t], y);
                }
                if (subs.Count == 0 && order.Count == 0 && (_vfolder >= 0 || searching))
                {
                    EventRows.Label(_content, Loc.T(searching ? "(no matches)" : "(empty folder)"), Pad, y, _size.x - Pad * 2f, RowH, Theme.TextMuted);
                    y -= RowH + Gap;
                }
            }
            _content.sizeDelta = new Vector2(0f, -y + 6f);
            ClampScroll();
        }

        /* One action per row, to the RIGHT of every header: [×]. Copy used to sit here too, on
           every row, which cost ~48px of title width on all of them to duplicate what the
           selection bar already does — ctrl-click rows, then Copy there. */
        private const float DelW = 22f, ActGap = 4f;

        private static float TypeSection(scnEditor ed, int type, List<ADOFAI.LevelEvent> list, float y)
        {
            bool tExp = _expandedTypes.Contains(type);
            bool single = list.Count == 1;
            // Groups carry a count; the toggle button in front of every header does the disclosing.
            string title = single
                ? EventTitle(list[0]) + TagSuffix(list[0])
                : EventTitle(list[0]) + "  ×" + list.Count;
            string preview = single ? Preview(list[0]) : TagList(list);
            long typeKey = -1L - type;   // instance keys are >= 0
            if (_motionKey == typeKey) { _motionHeadY = y; _motionHeadSeen = true; }

            float pw = _size.x; // live panel width — headers/× must track it like the value rows do
            float headW = pw - Pad * 2f - DelW - ActGap;
            AddRow(typeKey, list, y);
            Action toggleType = () =>
            {
                if (!_expandedTypes.Add(type)) _expandedTypes.Remove(type);
                ArmMotion(typeKey);
            };
            int headRow = _rows.Count - 1;
            var head = HeaderCell(title, preview, Pad, y, headW, tExp, EditorEventSelector.TypeIcon(type),
                () => SelectRow(list, typeKey, single ? () => Open(list[0]) : toggleType), single ? null : toggleType);
            _cellHits.Add(new KeyValuePair<RectTransform, int>(head.rectTransform, headRow));
            // Collapsed folders sit brighter than leaf rows so the two tiers separate at a glance.
            head.color = RowTint(list, tExp && !single, 0.4f, single ? 0.06f : 0.11f);
            RowBadge(head, list);
            head.gameObject.AddComponent<EventDragSource>().Events = () => DragSet(list);   // into the tray / onto a tile, or elsewhere in the list
            DropBefore(head.gameObject, list[0], EventTitle(list[0]));
            WhatItChanges(head.gameObject, list, title);
            var group = list;
            var delGroup = EventRows.TrashCell(_content, pw - Pad - DelW, y, DelW, RowH, () =>
            {
                if (single) { DeleteEvent(ed, group[0]); return; }
                // Deleting a whole group is the one destructive action here that isn't one row.
                ConfirmBox.Ask(Loc.T("Delete this event group?") + "\n" + EventTitle(group[0]) + " · " + group.Count,
                    Loc.T("Delete"), () => DeleteEvents(ed, group));
            });
            UI.HoverTip.Attach(delGroup.gameObject, Loc.T(single ? "Delete event" : "Delete all events in this group"));
            y -= RowH + Gap;
            if (!tExp || single) return y;

            // a type's events; a click opens one's settings page
            for (int i = 0; i < list.Count; i++)
            {
                var evt = list[i];
                long key = type * 1000L + i;
                string prev = Preview(evt);
                string label = (i + 1) + "." + TagSuffix(evt);
                if (_motionKey == key) { _motionHeadY = y; _motionHeadSeen = true; }
                var one = new List<ADOFAI.LevelEvent> { evt };
                int row = AddRow(key, one, y);
                var sub = HeaderCell(label, prev, Pad + 12f, y,
                    pw - Pad * 2f - 12f - DelW - ActGap, false, null,
                    () => SelectRow(one, key, () => Open(evt)), null);
                _cellHits.Add(new KeyValuePair<RectTransform, int>(sub.rectTransform, row));
                sub.gameObject.AddComponent<EventDragSource>().Events = () => DragSet(one);
                DropBefore(sub.gameObject, evt, EventTitle(evt) + " " + label);
                WhatItChanges(sub.gameObject, one, label);
                sub.color = _sel.Contains(evt) ? SelTint : new Color(1f, 1f, 1f, 0.04f);
                RowBadge(sub, one);
                UI.HoverTip.Attach(EventRows.TrashCell(_content, pw - Pad - DelW, y, DelW, RowH, () => DeleteEvent(ed, evt)).gameObject,
                    Loc.T("Delete event"));
                y -= RowH + Gap;
            }
            return y;
        }

        private static readonly Color SelTint = new Color(0.35f, 0.76f, 1f, 0.45f);

        // ── expand/collapse motion ─────────────────────────────────────────────

        private static void ArmMotion(long key)
        {
            _motionKey = key; _motionHeadSeen = false;
            _motionOldH = _content != null ? _content.sizeDelta.y : 0f;
            _sig = 0;
        }

        private static void BeginMotion()
        {
            bool seen = _motionHeadSeen;
            _motionKey = long.MinValue; _motionHeadSeen = false;
            if (!seen || _content == null || !UI.UiAnim.Enabled) return;
            float delta = _content.sizeDelta.y - _motionOldH;    // + opened, − closed
            if (Mathf.Abs(delta) < 1f) return;
            float pivot = _motionHeadY - RowH - Gap * 0.5f;      // between the header and what follows
            float curtain = pivot - Mathf.Max(delta, 0f);        // an expand's body sits above this
            var corners = new Vector3[4];
            for (int i = _motionFirstChild; i < _content.childCount; i++)
            {
                var rt = _content.GetChild(i) as RectTransform;
                if (rt == null) continue;
                rt.GetWorldCorners(corners);
                float top = _content.InverseTransformPoint(corners[1]).y;
                if (top > pivot) continue;                        // the header and everything above it stay
                bool body = top > curtain;
                if (body)
                {
                    var cg = rt.GetComponent<CanvasGroup>();
                    if (cg == null) rt.gameObject.AddComponent<CanvasGroup>();
                }
                _mRows.Add(rt);
                _mBase.Add(rt.anchoredPosition);
                _mBottom.Add(body ? _content.InverseTransformPoint(corners[0]).y : float.NaN);
            }
            _motionDelta = delta; _motionCurtain = curtain; _motionT = 0f;
            ApplyMotion(0f);
        }

        private static void TickMotion()
        {
            if (_motionT >= 1f) return;
            float sec = UI.UiAnim.Sec;
            _motionT = sec > 0f ? Mathf.Min(1f, _motionT + Time.unscaledDeltaTime / sec) : 1f;
            ApplyMotion(1f - (1f - _motionT) * (1f - _motionT));   // ease out
            if (_motionT >= 1f) { _mRows.Clear(); _mBase.Clear(); _mBottom.Clear(); }
        }

        private static void ApplyMotion(float k)
        {
            float off = _motionDelta * (1f - k);
            float curtain = _motionCurtain + off;   // top edge of the rows sliding over the body
            for (int i = 0; i < _mRows.Count; i++)
            {
                var rt = _mRows[i];
                if (rt == null) continue;
                if (float.IsNaN(_mBottom[i]))
                {
                    rt.anchoredPosition = _mBase[i] + new Vector2(0f, off);
                    continue;
                }
                var cg = rt.GetComponent<CanvasGroup>();
                if (cg != null) cg.alpha = k >= 1f ? 1f : Mathf.Clamp01((_mBottom[i] - curtain) / RowH + 1f);
            }
        }

        private static Color RowTint(List<ADOFAI.LevelEvent> list, bool expanded, float onA, float offA)
        {
            foreach (var e in list) if (_sel.Contains(e)) return SelTint;
            return expanded
                ? new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, onA)
                : new Color(1f, 1f, 1f, offA);
        }

        // ── browsing: places, the path bar, the icon grid, the rectangle ─────

        // Shows a place: an event's page, a type's stack or the tile. A new place goes on the
        // history, dropping anything ahead of it; a page reached from a page (▲ ▼, a delete)
        // takes that page's place, so stepping through a tile is one step back.
        private static void Go(int type, ADOFAI.LevelEvent detail) => GoTo(_vfolder, type, detail);

        private static void GoTo(int folder, int type, ADOFAI.LevelEvent detail)
        {
            var cur = _hist[_histAt];
            if (cur.Folder == folder && cur.Type == type && cur.Detail == detail) { _vfolder = folder; _vtype = type; _detail = detail; _sig = 0; return; }
            var p = new Place { Type = type, Folder = folder, Detail = detail };
            if (detail != null && cur.Detail != null) _hist[_histAt] = p;
            else
            {
                if (_histAt < _hist.Count - 1) _hist.RemoveRange(_histAt + 1, _hist.Count - _histAt - 1);
                _hist.Add(p);
                if (_hist.Count > 50) _hist.RemoveAt(0);
                _histAt = _hist.Count - 1;
            }
            _vfolder = folder; _vtype = type; _detail = detail; _scroll = 0f; _sig = 0;
        }

        private static void Open(ADOFAI.LevelEvent evt) => Go(_vtype, evt);

        private static void Step(int d)
        {
            int i = _histAt + d;
            if (i < 0 || i >= _hist.Count) return;
            _histAt = i;
            var p = _hist[i];
            _vtype = p.Type;
            _vfolder = _layout.Get(p.Folder) != null ? p.Folder : -1;
            _detail = p.Detail != null && _tile.Contains(p.Detail) ? p.Detail : null;   // a deleted event's page is gone
            if (_detail != null) { _sel.Clear(); _sel.Add(_detail); _anchor = _detail; _gameSel = _detail; }
            _scroll = 0f; _sig = 0;
        }

        private static void Up()
        {
            if (_detail != null) CloseDetail();
            else if (_vtype >= 0) Go(-1, null);
            else if (_vfolder >= 0) { var f = _layout.Get(_vfolder); GoTo(f != null ? f.Parent : -1, -1, null); }
        }

        // "#12 / Move Camera / 2": the tile, the type, and which of its events a page shows.
        private static string PathText()
        {
            string s = "#" + _floor;
            var names = new List<string>();
            for (var f = _layout.Get(_vfolder); f != null; f = _layout.Get(f.Parent)) names.Insert(0, f.Name);   // a parent's id is always lower
            foreach (var n0 in names) s += FileBrowserKit.PathSep + n0;
            var d = _detail;
            if (d != null && _multi.Lead == d && _multi.Rest.Count > 0)
                return s + FileBrowserKit.PathSep + (_multi.Rest.Count + 1) + " " + Loc.T("selected");
            int t = d != null ? (int)d.eventType : _vtype;
            if (t < 0) return s;
            int n = 0, idx = 0;
            ADOFAI.LevelEvent first = null;
            foreach (var e in _flat)
            {
                if ((int)e.eventType != t) continue;
                if (first == null) first = e;
                if (ReferenceEquals(e, d)) idx = n;
                n++;
            }
            if (first == null) return s;
            s += FileBrowserKit.PathSep + EventTitle(first);
            return d != null && n > 1 ? s + FileBrowserKit.PathSep + (idx + 1) : s;
        }

        // ← → ↑ and the path; on the browser (not a page) the view switch at its end.
        private static float NavBar(float y, bool viewSwitch)
        {
            float w = _size.x - Pad * 2f, vw = viewSwitch ? 84f : 0f;
            var cur = _detail == null && _vtype < 0 ? _layout.Get(_vfolder) : null;
            var bar = FileBrowserKit.PathBar(_content, Pad, y, w - (viewSwitch ? vw + Gap : 0f), _histAt > 0, _histAt < _hist.Count - 1,
                _detail != null || _vtype >= 0 || _vfolder >= 0, () => Step(-1), () => Step(1), Up, PathText(), null,
                Loc.T("Up one level") + (_detail != null ? " (Esc)" : cur != null ? " · " + Loc.T("drop here to move out of this folder") : ""));
            if (cur != null && bar.Up != null)
                EventDropTarget.Attach(bar.Up.gameObject, Loc.T("out of this folder"), evs => !evs.Contains(cur.Open),
                    evs => MoveEvents(evs, null, cur.Close ?? Last()));
            if (viewSwitch)
                EventRows.Cell(_content, Loc.T(_icons ? "View: Icons" : "View: List"), Pad + w - vw, y, vw, RowH,
                    () => { _icons = !_icons; Go(-1, null); }, true);
            return y - RowH - Gap;
        }

        // The tile's types as icons (a type with several events is a stack), or an open stack's events.
        private static float IconView(List<int> order, Dictionary<int, List<ADOFAI.LevelEvent>> groups,
            List<EventFolders.Folder> subs, float y)
        {
            var grid = FileBrowserKit.Layout(_size.x - Pad * 2f);
            int k = 0;
            if (_vtype >= 0)
            {
                var list = groups[_vtype];
                for (int i = 0; i < list.Count; i++)
                {
                    var evt = list[i];
                    EventCell(grid, k++, y, _vtype * 1000L + i, new List<ADOFAI.LevelEvent> { evt },
                        (i + 1) + "." + TagSuffix(evt), false, () => Open(evt));
                }
            }
            else
            {
                foreach (var f in subs) FolderCell(grid, k++, y, f);
                foreach (var t in order)
                {
                    var list = groups[t];
                    int type = t;
                    bool single = list.Count == 1;
                    EventCell(grid, k++, y, -1L - t, list,
                        single ? EventTitle(list[0]) + TagSuffix(list[0]) : EventTitle(list[0]) + "  ×" + list.Count, !single,
                        single ? (Action)(() => Open(list[0])) : () => Go(type, null));
                }
            }
            return FileBrowserKit.Below(grid, k, y) - Gap;
        }

        // A click opens (a stack, or an event's page); drags carry the
        // row (or the selection) to the tray or a tile, as from the list.
        private static void EventCell(FileBrowserKit.Grid grid, int k, float y0, long key, List<ADOFAI.LevelEvent> events,
            string name, bool stack, Action open)
        {
            int n = 0;
            foreach (var e in events) if (_sel.Contains(e)) n++;
            var pos = FileBrowserKit.CellPos(grid, k, Pad, y0);
            var c = FileBrowserKit.IconCell(_content, grid, pos, name, n == 0 ? 0 : n == events.Count ? 2 : 1);
            int type = (int)events[0].eventType;
            if (stack) FileBrowserKit.CardStack(c.Box, events.Count, (card, i, side) => TypeFace(card, type, false));
            else TypeFace(c.Box, type, true);
            OffBadge(c.Box, events, new Vector2(1f, 1f), new Vector2(2f, 2f), 18f);
            int row = AddRow(key, events, pos.y, grid.CellH);
            _cellHits.Add(new KeyValuePair<RectTransform, int>(c.Box, row));
            UI.ClickHandler.Attach(c.Go, () => SelectRow(events, key, open));
            c.Go.AddComponent<EventDragSource>().Events = () => DragSet(events);
            DropBefore(c.Go, events[0], name);
            WhatItChanges(c.Go, events, name);
        }

        // An event type's picture: its palette icon, on a soft plate unless a card is under it.
        private static void TypeFace(RectTransform box, int type, bool plate)
        {
            Transform host = plate ? FileBrowserKit.Part(box, 0.1f, 0.1f, 0.9f, 0.9f, new Color(1f, 1f, 1f, 0.07f), box.sizeDelta.x * 0.14f) : box;
            var sp = EditorEventSelector.TypeIcon(type);
            if (sp == null) return;
            var go = new GameObject("I", typeof(RectTransform));
            go.transform.SetParent(host, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = new Vector2(0.22f, 0.22f); r.anchorMax = new Vector2(0.78f, 0.78f);
            r.offsetMin = r.offsetMax = Vector2.zero;
            var img = go.AddComponent<Image>();
            img.sprite = sp; img.preserveAspect = true; img.raycastTarget = false;
        }

        // A drag from empty space selects every row and icon it touches (a type: all its events);
        // Shift / Ctrl / Cmd adds to the selection held when it began. Not on a page.
        private static void BeginMarquee()
        {
            if (_detail != null || _content == null) return;
            _mqBase.Clear();
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)
                || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)) _mqBase.UnionWith(_sel);
            _mq.Begin(_content, _viewport);
        }

        private static void TickMarquee()
        {
            Rect r;
            if (!_mq.Tick(_content, _viewport, ref _scroll, ClampScroll, out r)) return;
            _mqHit.Clear();
            _mqHit.UnionWith(_mqBase);
            foreach (var h in _cellHits)
                if (h.Value < _rows.Count && FileBrowserKit.Marquee.Touches(r, _content, h.Key))
                    foreach (var e in _rows[h.Value]) _mqHit.Add(e);
            if (_mqHit.SetEquals(_sel)) return;
            _sel.Clear();
            _sel.UnionWith(_mqHit);
            _anchor = null;
            _cursorKey = long.MinValue;
            foreach (var e in _flat) if (_sel.Contains(e)) { _gameSel = e; break; }
            _sig = 0;
        }

        // ── free selection (ctrl toggle · shift range) ───────────────────────

        /* A plain click opens (user call): an event's page, a stack, a type's row in the list.
           Ctrl/Shift and the rectangle select instead, a stack or type row all of its events. An
           event opened is the selection; a group opened selects none of its events (user call),
           unless it was selected that way first: then its events stay selected inside it. */
        private static void SelectRow(List<ADOFAI.LevelEvent> rowEvents, long key, Action open)
        {
            _cursorKey = key;
            if (SelectClick(rowEvents)) return;
            _rowAnchorKey = key;
            bool kept = rowEvents.Count > 1 && rowEvents.TrueForAll(_sel.Contains);
            if (!kept) _sel.Clear();
            if (rowEvents.Count == 1) _sel.Add(rowEvents[0]);
            _anchor = rowEvents[rowEvents.Count - 1];
            _gameSel = rowEvents[0];   // hand the game's hotkeys the row's first event
            open();
            _sig = 0;
        }

        private static int AddRow(long key, List<ADOFAI.LevelEvent> events, float y, float h = RowH)
        { _rows.Add(events); _rowKeys.Add(key); _rowY.Add(y); _rowH.Add(h); return _rows.Count - 1; }

        // ── Up / Down ──────────────────────────────────────────────────────────

        // Also read by the Harmony guards that stand the game's own Up/Down actions down.
        internal static bool OwnsArrows()
        {
            if (Time.frameCount - _shownFrame > 1 || (_rows.Count == 0 && _detail == null) || UI.FieldNav.Typing) return false;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)
                || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) return false;
            try { var ed = scnEditor.instance; return ed != null && !ed.playMode; } catch { return false; }
        }

        // Up/Down move one row; with Shift they extend from the row the selection started on.
        private static void TickArrows()
        {
            bool up = Input.GetKeyDown(KeyCode.UpArrow), down = Input.GetKeyDown(KeyCode.DownArrow);
            if ((!up && !down) || !OwnsArrows()) return;
            if (_detail != null)
            {
                int at = _flat.IndexOf(_detail);
                int to = Mathf.Clamp(at + (down ? 1 : -1), 0, _flat.Count - 1);
                if (at >= 0 && to != at) { Focus(_flat[to]); _scroll = 0f; }
                return;
            }
            int cur = _rowKeys.IndexOf(_cursorKey);
            int next = cur < 0 ? 0 : Mathf.Clamp(cur + (down ? 1 : -1), 0, _rows.Count - 1);
            if (next == cur) return;
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            int a = shift ? _rowKeys.IndexOf(_rowAnchorKey) : -1;
            if (a < 0) { a = next; _rowAnchorKey = _rowKeys[next]; }
            _sel.Clear();
            for (int i = Mathf.Min(a, next); i <= Mathf.Max(a, next); i++)
                foreach (var e in _rows[i]) _sel.Add(e);
            var row = _rows[next];
            _cursorKey = _rowKeys[next];
            _anchor = row[row.Count - 1];
            _gameSel = row[0];
            _revealCursor = true;
            _sig = 0;
        }

        // Scroll the keyboard cursor's row into view after the rebuild that moved it.
        private static void RevealCursor()
        {
            if (!_revealCursor || _viewport == null || _content == null) return;
            _revealCursor = false;
            int i = _rowKeys.IndexOf(_cursorKey);
            if (i < 0) return;
            float top = -_rowY[i], viewH = _viewport.rect.height;
            if (top - Gap < _scroll) _scroll = top - Gap;
            else if (top + _rowH[i] + Gap > _scroll + viewH) _scroll = top + _rowH[i] + Gap - viewH;
            ClampScroll();
        }

        // Returns true for a Ctrl/Shift gesture. A group row selects (or clears) all of its
        // instances at once.
        private static bool SelectClick(List<ADOFAI.LevelEvent> rowEvents)
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                     || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (!ctrl && !shift) return false;
            if (rowEvents == null || rowEvents.Count == 0) return false;
            var last = rowEvents[rowEvents.Count - 1];
            _gameSel = last;

            EditorKeyHints.Used(ctrl ? "CtrlClick" : "ShiftClick");
            if (ctrl)
            {
                bool allOn = true;
                foreach (var e in rowEvents) if (!_sel.Contains(e)) { allOn = false; break; }
                foreach (var e in rowEvents) { if (allOn) _sel.Remove(e); else _sel.Add(e); }
                _anchor = allOn ? null : last;
            }
            else
            {
                // the range takes in the whole row: a stack's first event to its last
                int lo = _flat.IndexOf(rowEvents[0]), hi = _flat.IndexOf(last);
                if (lo < 0 || hi < 0) return true;
                int a = _anchor != null ? _flat.IndexOf(_anchor) : -1;
                if (a >= 0) { lo = Mathf.Min(lo, a); hi = Mathf.Max(hi, a); }
                for (int i = lo; i <= hi; i++) _sel.Add(_flat[i]);
                _sel.UnionWith(rowEvents);
                _anchor = last;
            }
            _sig = 0;
            return true;
        }

        // Up from a page: to the stack its event is in (icon view), else the tile.
        private static void CloseDetail()
        {
            _loneLeft = true;
            var d = _detail;
            int t = -1;
            if (d != null && _icons)
            {
                int n = 0;
                foreach (var e in _flat) if (e.eventType == d.eventType) n++;
                if (n > 1) t = (int)d.eventType;
            }
            Go(t, null);
            if (d != null) { _cursorKey = _rowAnchorKey = KeyOf(d); _revealCursor = true; }
        }

        // The list row that holds this event: its group header when alone, else its instance row.
        private static long KeyOf(ADOFAI.LevelEvent evt)
        {
            int t = (int)evt.eventType, idx = 0, n = 0;
            foreach (var e in _flat)
            {
                if ((int)e.eventType != t) continue;
                if (ReferenceEquals(e, evt)) idx = n;
                n++;
            }
            return n <= 1 ? -1L - t : t * 1000L + idx;
        }

        private static float DetailView(scnEditor ed, float y)
        {
            var evt = _detail;
            float pw = _size.x, w = pw - Pad * 2f;
            const float stepW = 26f;
            int at = _flat.IndexOf(evt);
            var group = _sel.Count > 1 && _sel.Contains(evt) ? _flat.FindAll(_sel.Contains) : null;
            _multi.Set(evt, group);
            _multi.Snapshot();
            if (group != null) _multi.Stage(); else _multi.Unstage();
            bool bulk = group != null && _multi.Draft != null;
            int changes = bulk ? _multi.Changes().Count : 0;
            y = NavBar(y, false);
            // "3 / 12": type a number to go to that event; then ▲ ▼ step
            const float numW = 40f, ofW = 40f;
            var num = EventRows.InputRow(_content, Pad, y, numW, (at + 1).ToString(), sv =>
            {
                int n;
                if (int.TryParse(sv.Trim(), out n) && n >= 1 && n <= _flat.Count && n - 1 != at) Focus(_flat[n - 1]);
                else _sig = 0;   // put the shown number back
            });
            num.contentType = TMP_InputField.ContentType.IntegerNumber;
            EventRows.Label(_content, "/ " + _flat.Count, Pad + numW + 4f, y, ofW, RowH, Theme.TextMuted);
            float sx = Pad + numW + 4f + ofW;
            EventRows.Cell(_content, "▲", sx, y, stepW, RowH,
                () => { if (at > 0) Focus(_flat[at - 1]); }, at > 0);
            EventRows.Cell(_content, "▼", sx + stepW + Gap, y, stepW, RowH,
                () => { if (at < _flat.Count - 1) Focus(_flat[at + 1]); }, at < _flat.Count - 1);
            UI.HoverTip.Attach(EventRows.TrashCell(_content, pw - Pad - DelW, y, DelW, RowH, () =>
            {
                if (group != null)
                {
                    ConfirmBox.Ask(Loc.T("Delete selected events?") + "\n" + group.Count, Loc.T("Delete"), () => DeleteEvents(ed, group));
                    return;
                }
                // Stay in the detail view on a neighbour, so deleting down a tile is one key-free walk.
                var next = at + 1 < _flat.Count ? _flat[at + 1] : at - 1 >= 0 ? _flat[at - 1] : null;
                DeleteEvent(ed, evt);
                if (next != null) Focus(next);
            }).gameObject, Loc.T("Delete event"));
            y -= RowH + Gap;

            string title = EventTitle(evt) + TagSuffix(evt), preview = Preview(evt);
            if (group != null)
            {
                bool one = group.TrueForAll(e => e.eventType == evt.eventType);
                title = (one ? EventTitle(evt) + " · " : "") + group.Count + " " + Loc.T("selected");
                preview = null;
            }
            var head = HeaderCell(title, preview, Pad, y, w, false,
                EditorEventSelector.TypeIcon((int)evt.eventType), () => { }, null);
            head.color = SelTint;
            head.gameObject.AddComponent<EventDragSource>().Events = () => DragSet(new List<ADOFAI.LevelEvent> { evt });
            y -= RowH + Gap;
            if (!bulk) return InstanceBody(ed, evt, y, _ctx);
            // the bulk page edits a draft; Apply edits, under the title, writes it to all of them
            y = ApplyButton(ed, y, w, changes);
            return InstanceBody(ed, _multi.Draft, y, _bulkCtx);
        }

        private static readonly Color ApplyBlue = new Color(0.17f, 0.42f, 0.95f, 1f);

        // Full width and blue (user call), faded until something changed.
        private static float ApplyButton(scnEditor ed, float y, float w, int changes)
        {
            var b = EventRows.Cell(_content, Loc.T("Apply edits") + (changes > 0 ? " (" + changes + ")" : ""), Pad, y, w, RowH + 4f,
                () => ApplyBulk(ed), changes > 0);
            b.color = changes > 0 ? ApplyBlue : new Color(ApplyBlue.r, ApplyBlue.g, ApplyBlue.b, 0.3f);
            var t = b.GetComponentInChildren<TextMeshProUGUI>();
            if (t != null) { t.color = changes > 0 ? Color.white : new Color(1f, 1f, 1f, 0.5f); t.fontStyle = FontStyles.Bold; }
            UI.HoverTip.Attach(b.gameObject, Loc.T("Write these settings into every selected event (one undo step) and close this page"));
            return y - (RowH + 4f + Gap);
        }

        // The bulk page's draft into every selected event, a notice of what changed, back up a level.
        private static void ApplyBulk(scnEditor ed)
        {
            if (ed == null || _multi.Draft == null) return;
            List<string> keys;
            int n;
            try { keys = _multi.ApplyDraft(ed, out n); }
            catch (Exception ex) { SapphireLog.Log("Bulk edit: apply failed: " + ex.Message); return; }
            if (keys.Count == 0) return;
            bool path = false;
            var info = InfoOf(_detail);
            foreach (var k in keys)
            {
                ADOFAI.PropertyInfo pi;
                try { if (info != null && info.propertiesInfo.TryGetValue(k, out pi) && pi.affectsPath) path = true; } catch { }
            }
            try { if (path) ed.RemakePath(true, true); else ed.ApplyEventsToFloors(); } catch { }
            try { ed.UpdateDecorationObjects(); } catch { }
            try { ed.ShowNotification(string.Format(Loc.T("Edited {0} settings on {1} events"), keys.Count, n), null, 2f); } catch { }
            CloseDetail();
        }

        /* Tile-wide actions + the batch bar for the current selection. Both always show, so the
           rows below never jump; the bar's buttons fade (and do nothing) with nothing selected. */
        private static float TopBar(scnEditor ed, List<ADOFAI.LevelEvent> events, float y)
        {
            float w = _size.x - Pad * 2f;
            {
                bool live = _sel.Count > 0;
                float third = (w - Gap * 3f) / 4f;
                var selected = _flat.FindAll(_sel.Contains);
                var count = EventRows.Cell(_content, _sel.Count + " " + Loc.T("selected"), Pad, y, third, RowH,
                    () => { _sel.Clear(); _anchor = null; _sig = 0; }, false);
                if (live) count.color = SelTint;
                // one settings page for the lot: an edit there goes to every selected event
                var edit = EventRows.Cell(_content, Loc.T("Edit"), Pad + third + Gap, y, third, RowH, () =>
                {
                    var lead = _gameSel != null && _sel.Contains(_gameSel) ? _gameSel : _flat.Find(_sel.Contains);
                    if (lead != null) Open(lead);
                }, true);
                UI.HoverTip.Attach(edit.gameObject, Loc.T("Edit the selected events' settings together"));
                var copy = EventRows.Cell(_content, Loc.T("Copy"), Pad + (third + Gap) * 2f, y, third, RowH,
                    () => { if (selected.Count > 0) CopyEvents(selected); }, true);
                var del = EventRows.Cell(_content, Loc.T("Delete"), Pad + (third + Gap) * 3f, y, third, RowH, () =>
                {
                    if (selected.Count == 1) DeleteEvents(ed, selected);   // one event: no question, as its trash can
                    else if (selected.Count > 1)
                        ConfirmBox.Ask(Loc.T("Delete selected events?") + "\n" + selected.Count, Loc.T("Delete"), () => DeleteEvents(ed, selected));
                }, true);
                // red like the decoration browser's Delete
                del.color = live ? Theme.DangerHover : new Color(1f, 1f, 1f, 0.03f);
                var delTxt = del.GetComponentInChildren<TMP_Text>();
                if (delTxt != null) delTxt.color = live ? Theme.DangerText : new Color(1f, 0.48f, 0.48f, 0.35f);
                if (!live)
                    foreach (var c in new[] { edit, copy })
                    {
                        var t = c.GetComponentInChildren<TMP_Text>();
                        if (t != null) t.color = new Color(t.color.r, t.color.g, t.color.b, 0.35f);
                    }
                y -= RowH + Gap;
            }
            var all = new List<ADOFAI.LevelEvent>(events);
            /* Filter manager is reachable from EVERY tile, not just one that already has a
               filter event — it's how you add the first one. Opens on this tile's filter event
               when there is one, else unbound (Open handles null). */
            ADOFAI.LevelEvent filt = null;
            foreach (var e in events)
                if (e.eventType == ADOFAI.LevelEventType.SetFilterAdvanced
                    || e.eventType == ADOFAI.LevelEventType.SetFilter) { filt = e; break; }
            const float trayW = 56f, folderW = 76f;
            float half = (w - trayW - folderW - Gap * 3f) * 0.5f;
            int real = all.FindAll(e => !EventFolders.IsMarker(e)).Count;
            EventRows.Cell(_content, Loc.T("Filter manager"), Pad, y, half, RowH,
                () => EditorFilterPicker.Open(filt, _floor), true);
            UI.HoverTip.Attach(EventRows.Cell(_content, Loc.T("Tray"), Pad + half + Gap, y, trayW, RowH,
                EditorEventTray.Toggle, true).gameObject, Loc.T("Drag rows into the tray to keep them"));
            UI.HoverTip.Attach(EventRows.Cell(_content, Loc.T("+ Folder"), Pad + half + trayW + Gap * 2f, y, folderW, RowH,
                () => NewFolder(ed), true).gameObject, Loc.T("A new folder here, holding the selected events"));
            EventRows.Cell(_content, Loc.T("Delete all events") + " (" + real + ")",
                Pad + half + trayW + folderW + Gap * 3f, y, half, RowH,
                () => ConfirmBox.Ask(Loc.T("Delete all events on this tile?") + "\n#" + _floor + " · " + real,
                    Loc.T("Delete"), () => DeleteEvents(ed, all)), true)
                .color = new Color(0.80f, 0.22f, 0.26f, 0.4f);
            return y - (RowH + Gap);
        }

        // ── search ─────────────────────────────────────────────────────────────

        // Every word in the event's name, type, tags or summary; commits on Enter or leaving the field.
        private static float SearchRow(float y)
        {
            Action<string> commit = sv => { sv = (sv ?? "").Trim(); if (sv != _search) { _search = sv; _vtype = -1; _sig = 0; } };
            var sf = EventRows.InputRow(_content, Pad, y, _size.x - Pad * 2f, _search, commit);
            UI.TagComplete.Bind(sf, UI.TagComplete.LevelTags, commit, false);
            EventRows.Placeholder(sf, Loc.T("Search events"));
            return y - RowH - Gap;
        }

        private static bool Matches(ADOFAI.LevelEvent e)
        {
            string hay = (EventTitle(e) + " " + e.eventType + " " + TagSuffix(e) + " " + TargetTag(e) + " " + Preview(e)).ToLowerInvariant();
            foreach (var w in _search.ToLowerInvariant().Split(' '))
                if (w.Length > 0 && hay.IndexOf(w, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        // ── folders and moving events (EventFolders) ──────────────────────────

        private static ADOFAI.LevelEvent Last() => _tile.Count > 0 ? _tile[_tile.Count - 1] : null;

        // Reorders the level's events: evs go just before `before`, or just after `after`.
        private static void MoveEvents(List<ADOFAI.LevelEvent> evs, ADOFAI.LevelEvent before, ADOFAI.LevelEvent after)
        {
            var ed = scnEditor.instance;
            if (ed == null || evs == null || evs.Count == 0) return;
            if ((before != null && evs.Contains(before)) || (after != null && evs.Contains(after))) return;
            try
            {
                using (new SaveStateScope(ed))
                    if (EventFolders.Move(ed, evs, before, after)) ed.ApplyEventsToFloors();
            }
            catch (Exception ex) { SapphireLog.Log("Event move failed: " + ex.Message); }
            _sig = 0;
        }

        // Hovering an event (or a group) shows what it changes: its settings, built when shown.
        private static void WhatItChanges(GameObject go, List<ADOFAI.LevelEvent> evs, string name) =>
            UI.HoverTip.Attach(go, () => evs.Count == 1 ? EditorEventTray.EventTip(evs[0]) : EditorEventTray.EventsTip(name, evs));

        // A row or icon takes a drop: what's dragged moves in front of it.
        private static void DropBefore(GameObject go, ADOFAI.LevelEvent first, string name) =>
            EventDropTarget.Attach(go, string.Format(Loc.T("before {0}"), name), evs => !evs.Contains(first), evs => MoveEvents(evs, first, null));

        private static void NewFolder(scnEditor ed)
        {
            var members = _tile.FindAll(e => _sel.Contains(e));
            var cur = _layout.Get(_vfolder);
            try
            {
                using (new SaveStateScope(ed))
                {
                    EventFolders.Create(ed, _floor, EventFolders.UniqueName(_layout, _vfolder, Loc.T("New folder")), members,
                        cur != null ? cur.Close : null, cur != null && cur.Close != null ? null : Last());
                    ed.ApplyEventsToFloors();
                }
            }
            catch (Exception ex) { SapphireLog.Log("Event folder failed: " + ex.Message); }
            _sel.Clear(); _anchor = null; _sig = 0;
        }

        // Inside a folder: its name (type to rename) and Delete folder, which keeps its events.
        private static float FolderBar(scnEditor ed, float y)
        {
            var f = _layout.Get(_vfolder);
            if (f == null) return y;
            float w = _size.x - Pad * 2f, bw = 110f;
            EventRows.InputRow(_content, Pad, y, w - bw - Gap, f.Name, v =>
            {
                if ((v ?? "").Trim() == f.Name) return;
                try { using (new SaveStateScope(ed)) EventFolders.Rename(f, v); } catch { }
                _sig = 0;
            });
            var del = EventRows.Cell(_content, Loc.T("Delete folder"), Pad + w - bw, y, bw, RowH, () =>
            {
                try { using (new SaveStateScope(ed)) { EventFolders.Remove(ed, f); ed.ApplyEventsToFloors(); } } catch { }
                GoTo(f.Parent, -1, null);
            }, true);
            del.color = Theme.DangerHover;
            var t = del.GetComponentInChildren<TMP_Text>();
            if (t != null) t.color = Theme.DangerText;
            UI.HoverTip.Attach(del.gameObject, Loc.T("Its events stay, one level up"));
            return y - RowH - Gap;
        }

        private static void FolderClick(int id)
        {
            _cursorKey = -1000000L - id;
            GoTo(id, -1, null);
        }

        // Drags carry the folder with all it holds; a drop moves into it.
        private static void FolderDrag(GameObject go, EventFolders.Folder f)
        {
            var span = EventFolders.Span(_tile, f);
            go.AddComponent<EventDragSource>().Events = () => span;
            EventDropTarget.Attach(go, string.Format(Loc.T("into {0}"), f.Name), evs => !evs.Contains(f.Open),
                evs => MoveEvents(evs, f.Close, f.Close == null ? Last() : null));
        }

        private static void FolderCell(FileBrowserKit.Grid grid, int k, float y0, EventFolders.Folder f)
        {
            var pos = FileBrowserKit.CellPos(grid, k, Pad, y0);
            var c = FileBrowserKit.IconCell(_content, grid, pos, f.Name, 0);
            var front = FileBrowserKit.FolderShape(c.Box);
            var nGo = new GameObject("N", typeof(RectTransform));
            nGo.transform.SetParent(front, false);
            var nr = (RectTransform)nGo.transform;
            nr.anchorMin = Vector2.zero; nr.anchorMax = Vector2.one; nr.offsetMin = nr.offsetMax = Vector2.zero;
            var nt = UIBuilder.Tmp(nGo, f.Count.ToString(), Mathf.Max(10f, grid.Icon * 0.22f), TextAnchor.MiddleCenter,
                new Color(0.23f, 0.49f, 0.75f, 1f));
            nt.raycastTarget = false;
            UI.ClickHandler.Attach(c.Go, () => FolderClick(f.Id));
            FolderDrag(c.Go, f);
        }

        private static float FolderRow(EventFolders.Folder f, float y)
        {
            float w = _size.x - Pad * 2f;
            var bg = EventRows.Cell(_content, "", Pad, y, w, RowH, () => FolderClick(f.Id), false, TextAnchor.MiddleLeft);
            bg.color = new Color(1f, 1f, 1f, 0.11f);
            FileBrowserKit.FolderShape(FileBrowserKit.Box(bg.transform, new Vector2(0f, 0.5f), new Vector2(15f, 0f), 18f));
            EventRows.Label(_content, f.Name + "   (" + f.Count + ")", Pad + 30f, y, w - 34f, RowH, Theme.Text);
            FolderDrag(bg.gameObject, f);
            return y - RowH - Gap;
        }

        /* Right-click on an event, stack or row: it becomes the selection (unless it is in it
           already, as in the decoration browser), then a menu for what that click would drag. */
        private static void OpenContext(scnEditor ed)
        {
            var es = EventSystem.current;
            if (es == null || K.PanelGo == null) return;
            if (!RectTransformUtility.RectangleContainsScreenPoint((RectTransform)K.PanelGo.transform, Input.mousePosition, null)) return;
            EditorTileMenu.CloseStale();   // its canvas goes inactive at once, so the raycast passes through
            _hits.Clear();
            es.RaycastAll(new PointerEventData(es) { position = Input.mousePosition }, _hits);
            if (_hits.Count == 0 || _hits[0].gameObject == null || !_hits[0].gameObject.transform.IsChildOf(K.PanelGo.transform)) return;
            var src = _hits[0].gameObject.GetComponentInParent<EventDragSource>();
            var evs = src != null && src.Events != null ? src.Events() : null;
            if (evs == null || evs.Count == 0) return;
            if (_detail == null && !evs.TrueForAll(_sel.Contains))
            {
                _sel.Clear(); _sel.UnionWith(evs);
                _anchor = evs[evs.Count - 1]; _gameSel = evs[0]; _sig = 0;
            }
            bool off = evs.Exists(e => e.active);   // any on: switch them all off
            EditorTileMenu.Open(Input.mousePosition, new List<KeyValuePair<string, Action>>
            {
                new KeyValuePair<string, Action>(Loc.T(off ? "Disable" : "Enable"), () => SetActive(ed, evs, !off)),
                new KeyValuePair<string, Action>(Loc.T("Edit settings"), () => Open(evs[0])),
            });
        }

        // The game's own switch (scnEditor.EnableEvent: active + floors), as one undo step.
        private static void SetActive(scnEditor ed, List<ADOFAI.LevelEvent> evs, bool on)
        {
            try
            {
                using (new SaveStateScope(ed)) foreach (var e in evs) e.active = on;
                ed.ApplyEventsToFloors();
            }
            catch (Exception ex) { SapphireLog.Log("Event panel: enable failed: " + ex.Message); }
            _sig = 0;
        }

        /* A switched-off event's badge (a group's when all of it is off), as the decoration
           browser badges locked and hidden ones: a dark disc with a slashed ring. */
        private static void OffBadge(RectTransform parent, List<ADOFAI.LevelEvent> evs, Vector2 anchor, Vector2 pos, float size)
        {
            if (evs == null || evs.Count == 0 || evs.Exists(e => e.active)) return;
            var go = new GameObject("Off", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = anchor;
            r.pivot = new Vector2(1f, anchor.y);
            r.anchoredPosition = new Vector2(pos.x, anchor.y >= 1f ? pos.y : 0f);
            r.sizeDelta = new Vector2(size, size);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = size / 2f; bg.color = new Color(0f, 0f, 0f, 0.6f); bg.raycastTarget = false;
            float d = size * 0.62f;
            var ring = OffPart(go, d, d, 0f);
            ring.Radius = d / 2f; ring.color = Color.clear;
            ring.BorderWidth = 1.6f; ring.BorderColor = Theme.Text;
            OffPart(go, d, 1.6f, 45f).color = Theme.Text;
        }

        // at a list row's right end, the preview moved clear of it
        private static void RowBadge(RoundedRectGraphic row, List<ADOFAI.LevelEvent> evs)
        {
            if (evs.Exists(e => e.active)) return;
            OffBadge(row.rectTransform, evs, new Vector2(1f, 0.5f), new Vector2(-4f, 0f), 16f);
            var p = row.transform.Find("P") as RectTransform;
            if (p != null) p.offsetMax = new Vector2(-24f, 0f);
        }

        private static RoundedRectGraphic OffPart(GameObject parent, float w, float h, float angle)
        {
            var go = new GameObject("P", typeof(RectTransform));
            go.transform.SetParent(parent.transform, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(w, h);
            r.localRotation = Quaternion.Euler(0f, 0f, angle);
            var g = go.AddComponent<RoundedRectGraphic>();
            g.raycastTarget = false;
            return g;
        }

        // The panel's drop target under the pointer that takes evs, for EventDrag.
        private static readonly List<RaycastResult> _hits = new List<RaycastResult>();
        internal static EventDropTarget DropTargetUnder(List<ADOFAI.LevelEvent> evs)
        {
            var es = EventSystem.current;
            if (es == null || K.PanelGo == null) return null;
            _hits.Clear();
            es.RaycastAll(new PointerEventData(es) { position = Input.mousePosition }, _hits);
            foreach (var h in _hits)
            {
                if (h.gameObject == null || !h.gameObject.transform.IsChildOf(K.PanelGo.transform)) continue;
                var t = h.gameObject.GetComponentInParent<EventDropTarget>();
                return t != null && (t.Accepts == null || t.Accepts(evs)) ? t : null;
            }
            return null;
        }

        /* Copy = detached copies (LevelEvent.Copy, so later edits to the source don't rewrite the
           clipboard) that Ctrl+V pastes onto the selected tile(s). No tool is armed and no panel
           opens; the notification is the whole response. */
        private static void CopyEvents(List<ADOFAI.LevelEvent> list)
        {
            if (list == null || list.Count == 0) return;
            _gameSel = list[0];   // keep the game's own Ctrl+C on the same event we just copied
            int n = EditorToolbar.CopyEventsForPaste(list);
            try { scnEditor.instance.ShowNotification(Loc.T("Events copied") + " · " + n, null, 0f); } catch { }
        }

        // tag / filter-name shown beside the node — the tree stays scannable while collapsed
        private static string Preview(ADOFAI.LevelEvent evt)
        {
            try
            {
                var d = EditorEvents.EventData(evt);
                if (d == null) return "";
                object f;
                if (evt.eventType == ADOFAI.LevelEventType.SetFilterAdvanced
                    && d.TryGetValue("filter", out f) && f is string fs && fs.Length > 0)
                    return fs.StartsWith("CameraFilterPack_") ? fs.Substring("CameraFilterPack_".Length) : fs;
                if (evt.eventType == ADOFAI.LevelEventType.SetFilter
                    && d.TryGetValue("filter", out f) && f != null)
                    return f.ToString();
                object tag;
                if (d.TryGetValue("eventTag", out tag) && tag is string ts && ts.Length > 0)
                    return ts;
            }
            catch { }
            return "";
        }

        /* Decoration-targeting events (MoveDecorations, SetText, SetObject, SetParticle,
           EmitParticle) carry their target in `tag`. Seven MoveDecorations on one tile were
           seven identical "+ 1." rows without it. Kept separate from Preview() — Preview owns
           the RIGHT-hand slot (eventTag / filter), this owns the left label. */
        private static string TargetTag(ADOFAI.LevelEvent evt)
        {
            try
            {
                var d = EditorEvents.EventData(evt);
                object v;
                if (d != null && d.TryGetValue("tag", out v) && v is string s) return s;
            }
            catch { }
            return "";
        }

        internal static string TagSuffix(ADOFAI.LevelEvent evt)
        {
            string t = TargetTag(evt);
            return t.Length > 0 ? "  " + t : "";
        }

        // Distinct target tags across a collapsed group, first-seen order. No manual
        // truncation: the preview TMP is NoWrap + Ellipsis, so it clips to the panel width.
        private static string TagList(List<ADOFAI.LevelEvent> list)
        {
            var seen = new HashSet<string>();
            var sb = new System.Text.StringBuilder();
            foreach (var e in list)
            {
                string t = TargetTag(e);
                if (t.Length == 0 || !seen.Add(t)) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(t);
            }
            return sb.ToString();
        }

        private static float InstanceBody(scnEditor ed, ADOFAI.LevelEvent evt, float y, EventRows.Ctx ctx)
        {
            var info = InfoOf(evt);
            if (info == null || EditorEvents.EventData(evt) == null)
            {
                EventRows.Label(_content, Loc.T("Edited in the event panel"), Pad, y, _size.x - Pad * 2f, RowH, Theme.TextMuted);
                return y - (RowH + Gap);
            }

            ctx.Content = _content;
            y = EventRows.Render(ctx, ed, info, evt, y);
            if (ctx.Scratch) return y - 4f;   // the bulk draft: its JSON / filter windows would edit the copy

            // a comment holding JSON gets the JSON editor
            string note = null;
            try { if (evt.eventType == ADOFAI.LevelEventType.EditorComment) note = evt["comment"] as string; } catch { }
            if (note != null && EditorJsonEdit.LooksLikeJson(note))
            {
                var e1 = evt;
                EventRows.Cell(_content, Loc.T("Open in JSON editor"), Pad, y, _size.x - Pad * 2f, RowH,
                    () => EditorJsonEdit.Open(e1), true);
                y -= RowH + Gap;
            }

            // the filter manager (browser + parameter column) opens from here now — its
            // chip used to ride the game panel, which is hidden
            if (evt.eventType == ADOFAI.LevelEventType.SetFilterAdvanced
                || evt.eventType == ADOFAI.LevelEventType.SetFilter)
            {
                var e2 = evt;
                EventRows.Cell(_content, Loc.T("Filter manager"), Pad, y, _size.x - Pad * 2f, RowH,
                    () => EditorFilterPicker.Open(e2), true);
                y -= RowH + Gap;
            }
            y -= 4f;
            return y;
        }

        // shared row-engine context; MarkDirty forces a content-only rebuild next tick,
        // AfterCommit refreshes the (hidden) game panel so other modules stay in sync
        private static readonly EventRows.Ctx _ctx = new EventRows.Ctx
        {
            PanelW = PanelW,
            MarkDirty = () => _sig = 0,
            AfterCommit = EventAfterCommit,
            LabelBeside = true,
        };

        // The bulk page's rows: they edit the draft, a copy, so nothing reaches the level (and no
        // undo step is taken) until Apply edits.
        private static readonly EventRows.Ctx _bulkCtx = new EventRows.Ctx
        {
            PanelW = PanelW,
            Scratch = true,
            MarkDirty = () => _sig = 0,
            AfterCommit = (ed, evt, pi) => _sig = 0,   // the Apply button's count follows
            Mixed = key => _multi.Mixed(key),
            Has = key => _multi.Has(key),
            OpMode = key => _multi.OpMode(key),
            ToggleOpMode = key => _multi.ToggleOp(key),
            OpOf = bind => _multi.OpOf(bind),
            SetOp = (bind, text) => _multi.SetOp(bind, text),
            LabelBeside = true,
        };

        internal static void EventAfterCommit(scnEditor ed, ADOFAI.LevelEvent evt, ADOFAI.PropertyInfo pi)
        {
            bool path = false, floors = false;
            try { path = pi != null && pi.affectsPath; } catch { }
            try { floors = pi != null && pi.affectsFloors; } catch { }
            try
            {
                if (path) ed.RemakePath(true, true);
                else if (floors) ed.ApplyEventsToFloors();
            }
            catch { }
            try
            {
                int idx = 0;
                foreach (var e in ed.events)
                {
                    if (e == null || e.floor != evt.floor || e.eventType != evt.eventType) continue;
                    if (ReferenceEquals(e, evt)) break;
                    idx++;
                }
                ed.levelEventsPanel.ShowPanel(evt.eventType, idx);
            }
            catch { }
        }

        // [▸ icon | title .......... muted preview]
        private const float DiscW = 28f, DiscIconW = 48f, ChevW = 20f, IconSz = 16f;

        private static RoundedRectGraphic HeaderCell(string title, string preview, float x, float y,
            float w, bool expanded, Sprite icon, Action onSelect, Action onToggle)
        {
            var bg = EventRows.Cell(_content, title, x, y, w, RowH, onSelect, false, TextAnchor.MiddleLeft);
            bool disclose = onToggle != null;   // nothing to open in place: the icon alone, no button
            float dw = disclose ? (icon != null ? DiscIconW : DiscW) : (icon != null ? IconSz + 6f : 0f);
            var lbl = bg.transform.Find("L") as RectTransform;
            if (lbl != null) lbl.offsetMin = new Vector2(dw + 8f, lbl.offsetMin.y);
            if (!disclose)
            {
                if (icon != null)
                {
                    var iGo = new GameObject("I", typeof(RectTransform));
                    iGo.transform.SetParent(bg.transform, false);
                    var ir = (RectTransform)iGo.transform;
                    ir.anchorMin = ir.anchorMax = new Vector2(0f, 0.5f);
                    ir.pivot = new Vector2(0f, 0.5f);
                    ir.anchoredPosition = new Vector2(6f, 0f);
                    ir.sizeDelta = new Vector2(IconSz, IconSz);
                    var img = iGo.AddComponent<Image>();
                    img.sprite = icon; img.preserveAspect = true; img.raycastTarget = false;
                }
                AddPreview(bg, lbl, title, preview, dw, w);
                return bg;
            }
            // A visible button, not a glyph-sized hit zone. Its own handler takes the click before
            // the row's, so it expands without selecting.
            var dGo = new GameObject("D", typeof(RectTransform));
            dGo.transform.SetParent(bg.transform, false);
            var dr = (RectTransform)dGo.transform;
            dr.anchorMin = Vector2.zero; dr.anchorMax = new Vector2(0f, 1f);
            dr.offsetMin = new Vector2(2f, 2f); dr.offsetMax = new Vector2(2f + dw, -2f);
            var dbg = dGo.AddComponent<RoundedRectGraphic>();
            dbg.Radius = 4f;
            dbg.color = new Color(1f, 1f, 1f, expanded ? 0.16f : 0.09f);
            UI.ClickHandler.Attach(dGo, onToggle);
            UI.HoverTip.Attach(dGo, Loc.T(expanded ? "Collapse" : "Expand"));
            var cGo = new GameObject("V", typeof(RectTransform));
            cGo.transform.SetParent(dGo.transform, false);
            var cr = (RectTransform)cGo.transform;
            cr.anchorMin = Vector2.zero; cr.anchorMax = new Vector2(0f, 1f);
            cr.offsetMin = Vector2.zero; cr.offsetMax = new Vector2(ChevW, 0f);
            UIBuilder.Tmp(cGo, expanded ? "▾" : "▸", 13f, TextAnchor.MiddleCenter, Theme.Text).raycastTarget = false;
            if (icon != null)
            {
                var iGo = new GameObject("I", typeof(RectTransform));
                iGo.transform.SetParent(dGo.transform, false);
                var ir = (RectTransform)iGo.transform;
                ir.anchorMin = ir.anchorMax = new Vector2(0f, 0.5f);
                ir.pivot = new Vector2(0f, 0.5f);
                ir.anchoredPosition = new Vector2(ChevW, 0f);
                ir.sizeDelta = new Vector2(IconSz, IconSz);
                var img = iGo.AddComponent<Image>();
                img.sprite = icon;
                img.preserveAspect = true;
                img.raycastTarget = false;
            }
            AddPreview(bg, lbl, title, preview, dw, w);
            return bg;
        }

        // Right-aligned in the room after the title, so a long tag list ends in … instead of
        // running under the title; no preview where that room is too small to read.
        private static void AddPreview(RoundedRectGraphic bg, RectTransform lbl, string title, string preview, float dw, float w)
        {
            var tt = lbl != null ? lbl.GetComponent<TMP_Text>() : null;
            if (!string.IsNullOrEmpty(preview) && tt != null)
            {
                var pGo = new GameObject("P", typeof(RectTransform));
                pGo.transform.SetParent(bg.transform, false);
                var pr = (RectTransform)pGo.transform;
                pr.anchorMin = Vector2.zero; pr.anchorMax = Vector2.one;
                pr.offsetMax = new Vector2(-8f, 0f);
                var pt = UIBuilder.Tmp(pGo, preview, 11f, TextAnchor.MiddleRight, Theme.TextMuted);
                pt.enableWordWrapping = false;
                pt.overflowMode = TextOverflowModes.Ellipsis;
                pt.raycastTarget = false;
                var follow = bg.gameObject.AddComponent<PreviewAfterTitle>();
                follow.Title = tt; follow.Preview = pr; follow.Start0 = dw + 8f + 12f; follow.RowW = w;
                follow.Place(tt.GetPreferredValues(title).x);
            }
        }

        /* Keeps a header's tag preview clear of its title. The width measured while building can
           come out short (seen with Korean titles), and the preview then ran under the title; this
           re-places it from what the title actually renders. */
        private class PreviewAfterTitle : MonoBehaviour
        {
            internal TMP_Text Title;
            internal RectTransform Preview;
            internal float Start0, RowW;
            private float _w = -1f;

            internal void Place(float titleW)
            {
                if (Mathf.Abs(titleW - _w) < 0.5f) return;
                _w = titleW;
                float left = Start0 + Mathf.Min(titleW, RowW);
                Preview.offsetMin = new Vector2(left, 0f);
                bool room = RowW - 8f - left >= 28f;
                if (Preview.gameObject.activeSelf != room) Preview.gameObject.SetActive(room);
            }

            private void LateUpdate()
            {
                if (Title == null || Preview == null) return;
                float rw = Title.renderedWidth;
                if (rw > 0f) Place(Mathf.Max(rw, Title.preferredWidth));
            }
        }

        // ── commits (SaveStateScope, fidelity from the registry's affect flags) ──

        private static void DeleteEvent(scnEditor ed, ADOFAI.LevelEvent evt)
        {
            try
            {
                using (new SaveStateScope(ed))
                {
                    ed.events.Remove(evt);
                    ed.ApplyEventsToFloors();
                    ed.RemakePath(true, true);
                }
            }
            catch (Exception ex) { SapphireLog.Log("EventPanel: delete failed: " + ex.Message); }
            _sel.Remove(evt);
            _sig = 0;
        }

        // Alt+Backspace: every event on the selected (or picked) tiles, the tiles themselves stay.
        private static void DeleteSelectedTilesEvents(scnEditor ed)
        {
            var seqs = new HashSet<int>(EditorPicks.Targets(ed));
            if (seqs.Count == 0) return;
            var list = new List<ADOFAI.LevelEvent>();
            try { foreach (var e in ed.events) if (e != null && seqs.Contains(e.floor)) list.Add(e); } catch { }
            if (list.Count == 0) return;
            DeleteEvents(ed, list);
            _detail = null;
            try { ed.ShowNotification(Loc.T("Deleted events") + " · " + list.Count, null, 1.25f); } catch { }
        }

        // Batch delete (selection or whole tile): one SaveStateScope, one path remake — deleting
        // 40 events one call at a time meant 40 undo states and 40 full path rebuilds.
        private static void DeleteEvents(scnEditor ed, List<ADOFAI.LevelEvent> list)
        {
            if (list == null || list.Count == 0) return;
            try
            {
                using (new SaveStateScope(ed))
                {
                    foreach (var e in list) { try { ed.events.Remove(e); } catch { } }
                    ed.ApplyEventsToFloors();
                    ed.RemakePath(true, true);
                }
            }
            catch (Exception ex) { SapphireLog.Log("EventPanel: batch delete failed: " + ex.Message); }
            foreach (var e in list) _sel.Remove(e);
            _anchor = null;
            _sig = 0;
        }

        // ── scroll + resize ──────────────────────────────────────────────────

        private static void TickScroll()
        {
            if (_viewport == null || _content == null) return;
            float wheel = MainClass.WheelY;
            if (Mathf.Abs(wheel) < 0.01f) return;
            if (!RectTransformUtility.RectangleContainsScreenPoint(_viewport, Input.mousePosition, null)) return;
            if (UI.UIBuilder.FieldTakesWheel(wheel)) return;
            _scroll = Mathf.Clamp(_scroll + wheel * 60f, 0f,
                Mathf.Max(0f, _content.sizeDelta.y - _viewport.rect.height));
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private static void ClampScroll()
        {
            if (_viewport == null || _content == null) return;
            _scroll = Mathf.Clamp(_scroll, 0f, Mathf.Max(0f, _content.sizeDelta.y - _viewport.rect.height));
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        // the header must stay reachable — off-screen spawn/drag made the window unmovable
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

        private static void TickResize()
        {
            if (!K.Built) return;
            var r = (RectTransform)K.PanelGo.transform;
            if ((r.sizeDelta - _size).sqrMagnitude > 1f)
            {
                _size = r.sizeDelta;
                _sig = 0;  // width changed → rebuild rows/dropdowns at the new content width
                ClampScroll();
            }
        }

        // ── small builders parented to the scroll content ────────────────────

        // ── shared helpers (same semantics as the filter manager) ────────────

    }
}
