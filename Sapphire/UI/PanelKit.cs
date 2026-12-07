using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sapphire.UI
{
    /* Shared scaffolding for Sapphire's floating tool panels (Magic Shape, Track Tools,
       Deco Tools…): own overlay canvas + draggable rounded panel with title/close, plus
       the flat cell/label/input primitives, so each module only writes its rows. One
       instance per module; Rebuild() keeps the panel's dragged position across rebuilds. */
    internal class PanelKit
    {
        internal const float RowH = 24f, Gap = 5f, Pad = 10f;
        // Docked panels are square-edged; floating ones stay in the same family.
        internal const float PanelRadius = 4f;

        /* Shared TOOL-PALETTE geometry. Magic Shape, Track, Deco and the Hz tool were built at
           different times and drifted apart — 292 / 306 / 332 wide with 92 or 104 label columns —
           which is invisible alone and obvious the moment two are docked side by side and their
           label columns don't line up. One set of numbers, adopted by all four. */
        internal const float PaletteW = 320f, PaletteMinW = 240f, PaletteMinH = 180f;
        internal const float PaletteDefaultH = 400f, PaletteLblW = 104f;

        /* Trailing gap under a palette's commit button. Every one of them hand-wrote
           `y - (RowH + 2f) - 10f`; it lives here now so PrimaryRow and its callers agree. */
        private const float ActionH = RowH + 2f, ActionGap = 10f;

        private readonly string _canvasName;
        private readonly int _sortingOrder;
        /* LIVE template width every row helper lays out against. Not readonly: a panel can be
           resized by its width grips or stretched by the dock, and rows have to follow — a fixed
           W left the tool palettes drawing 292-wide rows inside a 700-wide window. */
        internal float W;
        private bool _wDirty;   // width moved; rebuild owed once the drag releases
        internal GameObject CanvasGo, PanelGo;
        internal bool ChipAlive;   // a collapse chip outlives the panel on the same canvas
        private Canvas _canvas;
        private GraphicRaycaster _raycaster;

        /* Set by owners that keep a widget (e.g. the selector's reopen chip) parented to the
           canvas while the panel itself is hidden — keeps the canvas rendering/raycasting for
           that widget even though PanelGo is inactive. */

        // Focusable panels take part in DE-style window z-ordering (see the focus block below).
        internal readonly bool Focusable;

        internal PanelKit(string canvasName, int sortingOrder, float width, bool focusable = false)
        {
            _canvasName = canvasName;
            _sortingOrder = sortingOrder;
            W = width;
            Focusable = focusable;
        }

        internal bool Built => CanvasGo != null && PanelGo != null;

        /* Saved geometry, for PanelLayout. Reading is only meaningful once built; writing before
           that stashes the rect until the first Rebuild (panels build lazily, on first show). */
        private Rect? _pendingRect;

        internal bool TryGetRect(out Rect rect)
        {
            rect = default(Rect);
            if (PanelGo == null) { if (!_pendingRect.HasValue) return false; rect = _pendingRect.Value; return true; }
            var r = (RectTransform)PanelGo.transform;
            var p = r.anchoredPosition; var sz = r.sizeDelta;
            rect = new Rect(p.x, p.y, sz.x, sz.y);
            return true;
        }

        internal void SetRect(Rect rect)
        {
            if (PanelGo == null) { _pendingRect = rect; return; }
            var r = (RectTransform)PanelGo.transform;
            r.anchoredPosition = new Vector2(rect.x, rect.y);
            if (rect.width > 40f && rect.height > 40f) { r.sizeDelta = new Vector2(rect.width, rect.height); W = rect.width; }
        }
        internal bool Visible => PanelGo != null && PanelGo.activeSelf;

        /* Still on screen, but on its way out. The open/close fade keeps the GameObject alive
           until its alpha reaches zero, and the dock layout counts visible panels to split the
           sidebar between them — so for the length of a tab switch BOTH tabs counted, the side
           split in two, each panel drew at half height, and then it snapped back. A panel that is
           leaving should keep the rect it had and take no part in the layout. */
        internal bool FadingOut => !_animWant && _anim > 0f;
        internal bool LaidOut => Visible && !FadingOut;

        // fired when a header drag releases — hook SnapDockOnDragEnd for edge docking
        internal Action OnDragEnd;

        /* Adobe-style edge docking. DockSide is a persistent STATE (0 float · 1 left ·
           2 right): the owner calls TickDock each frame with the chrome insets (below the
           file row/toolbar, above the timeline) and the docked panel keeps following them
           — timeline grows, panel shrinks. Releasing a header drag near an edge docks;
           releasing anywhere else undocks. Width stays user-resizable while docked. */
        internal int DockSide { get; private set; }   // 0 float · 1 left · 2 right — set via SetDock
        private float _dockWeight = 1f;                // vertical share within its side's stack
        private RoundedRectGraphic _panelBg, _headBg;  // for square-corners-when-docked
        private GameObject _dockAppliedGo; private int _dockAppliedSide = -1; // dock-visual cache
        private DragHandle _drag;

        internal bool HeaderDragging => _drag != null && _drag.Dragging;

        // Holds its sidebar outright: no title-bar drag, no ×, no tear-off, its tab won't fold.
        internal bool Pinned;

        internal void SnapDockOnDragEnd(float threshold = 28f)
        {
            if (PanelGo == null || CanvasGo == null) return;
            var r = (RectTransform)PanelGo.transform;
            var c = (RectTransform)CanvasGo.transform;
            float cw = c.rect.width;
            float w = r.sizeDelta.x;
            var p = r.anchoredPosition;
            int side;
            if (p.x <= threshold) side = 1;
            else if (p.x + w >= cw - threshold) side = 2;
            else side = 0;
            /* Dropped ON a rail → a tab. Dropped on a sidebar BODY → the usual split. An empty
               sidebar has no body, so a drop there joins its rail instead. */
            if (PointerOverRail(1) && JoinRail(this, 1)) return;
            if (PointerOverRail(2) && JoinRail(this, 2)) return;
            if (side != 0 && !SideHasVisiblePanel(side) && JoinRail(this, side)) return;
            SetDock(side);
            ClampSelf();   // a window dropped past the edge must stay reachable
        }

        /* DE-style window z-ordering. Focusable panels split into two sub-bands: DOCKED panels
           sit low (a backdrop) and FLOATING panels sit high, each ordered by focus recency, so
           the last-dragged/-clicked floating window is on top and a floating panel (e.g. the
           level-settings window) always renders above docked ones. The floating band stays
           below the fixed popups (filter 945 / ease 946 / bezier 947 / help 949). */
        private const int DockedZBase = 901;   // docked windows: 901.. (below the timeline chrome)
        private const int FloatZBase = 936;    // floating windows: 936.. (below filter popup at 945)
        private const int DropZoneZ = 948;     // dock chrome while a drop zone shows: over the dragged window
        private static int _focusClock;
        private int _focusStamp;
        private static readonly System.Collections.Generic.List<PanelKit> _focusReg =
            new System.Collections.Generic.List<PanelKit>();

        internal void BringToFront()
        {
            if (!Focusable) return;
            _focusStamp = ++_focusClock;
            ReRankFocus();
        }

        private static void ReRankFocus()
        {
            _focusReg.Sort((a, b) =>
            {
                bool af = a.DockSide == 0, bf = b.DockSide == 0; // floating?
                if (af != bf) return af ? 1 : -1;                // docked below floating
                return a._focusStamp.CompareTo(b._focusStamp);   // older below newer
            });
            int di = 0, fi = 0;
            for (int i = 0; i < _focusReg.Count; i++)
            {
                var p = _focusReg[i];
                if (p._canvas == null) continue;
                p._canvas.sortingOrder = p.DockSide == 0 ? FloatZBase + fi++ : DockedZBase + di++;
            }
            _gripZ = DockedZBase + di;
        }
        private static int _gripZ = DockedZBase + 1;   // just over the top docked window

        /* Screen-bottom clearance the LEFT sidebar must leave, in the same units as TickDocks'
           bottomInset. Bottom-left screen chrome (the pitch bar) publishes its own top here each
           frame so the dock ends above it instead of covering it; 0 when that chrome is hidden. */
        internal static float LeftBottomFloor;

        private static float BottomFor(int side, float bottomInset) =>
            side == 1 ? Mathf.Max(bottomInset, LeftBottomFloor) : bottomInset;

        /* Is any floating Sapphire window under the pointer right now? Overlays that draw at the
           cursor (the timeline's event tooltip) ask this so they don't print on top of a window
           the user is actually working in. Focusable panels only — that's every real window. */
        internal static bool AnyPanelHovered()
        {
            Vector2 m = Input.mousePosition;
            for (int i = 0; i < _focusReg.Count; i++)
            {
                var p = _focusReg[i];
                if (!p.Visible || p.PanelGo == null) continue;
                if (RectTransformUtility.RectangleContainsScreenPoint(
                        (RectTransform)p.PanelGo.transform, m, null)) return true;
            }
            return false;
        }

        // Called once per frame (MainClass ticker): a pointer-down over the top-most focusable
        // panel raises it — catches header drags, resizes, and clicks anywhere on the body.
        internal static void TickFocus()
        {
            if (!Input.GetMouseButtonDown(0)) return;
            Vector2 m = Input.mousePosition;
            PanelKit hit = null; int best = int.MinValue;
            for (int i = 0; i < _focusReg.Count; i++)
            {
                var p = _focusReg[i];
                if (!p.Visible || p.PanelGo == null || p._canvas == null || !p._canvas.enabled) continue;
                if (!RectTransformUtility.RectangleContainsScreenPoint((RectTransform)p.PanelGo.transform, m, null)) continue;
                if (p._canvas.sortingOrder > best) { best = p._canvas.sortingOrder; hit = p; }
            }
            if (hit != null) hit.BringToFront();
        }

        // ── multi-window sidebar docking ────────────────────────────────────────
        /* Focusable panels dock to either sidebar. Panels on the same side stack vertically,
           SHARE that side's width, and split its height by per-panel weights. A divider between
           two stacked panels retimes the split; a divider on the sidebar's inner edge sets the
           shared width. While a header drag hovers an edge a drop indicator previews the target.
           A central tick (MainClass) lays this out AFTER the modules' own Show/clamp, so docked
           geometry always wins. All dock chrome shares one overlay canvas whose full-screen
           DockRoot uses the SAME top-left coordinate space as the panels' own canvases. */
        /* SIDEBAR TAB RAILS. Either sidebar is a tab rail: the panels listed on it are its tabs
           and the user switches between them instead of stacking them. Drop a window ON a rail to
           add a tab; drag the tab off to float it again; drop on the sidebar BODY to split it the
           way docking always did.

           A tab has to survive its panel being closed AND never-built — the rail is the only way
           to open one — so the roster is a registry with its own Side flag rather than a read of
           the dock lists, which only ever contain built panels.

           Switching flips each panel's own open flag, so LayoutSide keeps seeing at most one
           visible tab per side and its existing "a lone panel takes the full height" path does
           the layout unchanged. */
        internal class DockTab
        {
            internal PanelKit Kit;
            internal string Label;   // Loc key, translated at draw
            internal System.Func<bool> Available;   // the owning feature is enabled
            internal System.Func<bool> IsOpen;
            internal System.Action<bool> SetOpen;
            internal int Side;                      // 0 = off the rails · 1 = left rail · 2 = right
        }

        private static readonly System.Collections.Generic.List<DockTab> _tabbable = new System.Collections.Generic.List<DockTab>();
        // index 0 = left, 1 = right. Everything about a rail is per-side.
        private static readonly System.Collections.Generic.List<DockTab>[] _tabs =
        {
            new System.Collections.Generic.List<DockTab>(), new System.Collections.Generic.List<DockTab>(),
        };
        private static readonly GameObject[] _stripGo = new GameObject[2];
        private static readonly System.Collections.Generic.List<RoundedRectGraphic>[] _tabBgs =
        {
            new System.Collections.Generic.List<RoundedRectGraphic>(), new System.Collections.Generic.List<RoundedRectGraphic>(),
        };
        private static readonly System.Collections.Generic.List<TMPro.TextMeshProUGUI>[] _tabLabels =
        {
            new System.Collections.Generic.List<TMPro.TextMeshProUGUI>(), new System.Collections.Generic.List<TMPro.TextMeshProUGUI>(),
        };
        private static readonly bool[][] _tabOpenTmp = { new bool[16], new bool[16] };
        // Accent edge bar per tab (bottom when horizontal, outer edge when folded) + hovered slot.
        private static readonly System.Collections.Generic.List<Image>[] _tabInds =
        {
            new System.Collections.Generic.List<Image>(), new System.Collections.Generic.List<Image>(),
        };
        private static readonly int[] _tabHover = { -1, -1 };
        private const float TabIndW = 3f;
        private static GameObject _tabCanvasGo;
        private static Canvas _tabCanvas;
        private static RectTransform _tabRoot;
        internal const float DockTabH = 26f;
        private const float RailW = 26f, RailTabLen = 104f;

        private static int Ix(int side) => side == 2 ? 1 : 0;

        /* A panel can only be a tab if something can open it while it is closed — that is the
           module's own open flag, not anything PanelKit owns. Panels absent from this table
           still dock to a sidebar the old way (stacked). */
        internal static void RegisterTabbable(PanelKit kit, string label, System.Func<bool> available,
            System.Func<bool> isOpen, System.Action<bool> setOpen, bool defaultTab = false, int side = 1)
        {
            if (kit == null) return;
            foreach (var t in _tabbable) if (t.Kit == kit) return;   // idempotent across rebuilds
            _tabbable.Add(new DockTab
            {
                Kit = kit, Label = label, Available = available, IsOpen = isOpen, SetOpen = setOpen,
                Side = defaultTab ? side : 0,   // 1 left rail, 2 right
            });
        }

        internal static bool OnRail(PanelKit kit) { var t = TabFor(kit); return t != null && t.Side != 0; }

        private static DockTab TabFor(PanelKit kit)
        {
            for (int i = 0; i < _tabbable.Count; i++) if (_tabbable[i].Kit == kit) return _tabbable[i];
            return null;
        }

        /* SetDock reports here so dragging a tab OUT of a sidebar takes it off that rail.
           Docking does NOT by itself put a panel on a rail — only JoinRail does. */
        private static void OnDockChanged(PanelKit kit, int side)
        {
            var t = TabFor(kit);
            if (t == null || t.Side == 0) return;
            if (t.Side != side) t.Side = 0;
        }

        /* A rail is a thin strip — 26px once collapsed — so the drop test is the POINTER over the
           strip, padded, rather than the dragged window's own edge. */
        internal static bool PointerOverRail(int side)
        {
            var go = _stripGo[Ix(side)];
            if (go == null || !go.activeSelf || _tabRoot == null) return false;
            Vector2 lp;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_tabRoot, Input.mousePosition, null, out lp))
                return false;
            var sr = (RectTransform)go.transform;
            Vector2 p = sr.anchoredPosition, sz = sr.sizeDelta;
            const float grow = 24f;
            return lp.x >= p.x - grow && lp.x <= p.x + sz.x + grow
                && lp.y <= p.y + grow && lp.y >= p.y - sz.y - grow;
        }

        /* An EMPTY sidebar has no body to split, so a drop there joins its rail. This is also
           what bootstraps a side that has no rail yet — the right one starts with no tabs, and
           without this its first drop could only ever stack. */
        // Canvas units a side's docks take from its screen edge (its column, or the folded rail; 0 with
        // neither), for overlays that sit beside the docks instead of over them.
        internal static float SideInset(int side)
        {
            if (SideHasVisiblePanel(side)) return (side == 1 ? _sideWL : _sideWR) + DockMargin;
            var g = _stripGo[Ix(side)];
            return g != null && g.activeSelf ? RailW + DockMargin : 0f;
        }

        internal static bool SideHasVisiblePanel(int side)
        {
            var list = SideList(side);
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].LaidOut && !list[i].HeaderDragging) return true;
            return false;
        }

        /* A window dropped on a rail is FILED there, not opened: the rail keeps showing whatever
           it was showing (nothing, if it was collapsed) and the newcomer becomes a closed tab.
           Opening it would expand a sidebar the user had deliberately folded away. */
        internal static bool JoinRail(PanelKit kit, int side)
        {
            var t = TabFor(kit);
            if (t == null) return false;      // no open flag to drive: it can only stack
            t.Side = side;
            kit.SetDock(side);
            try { t.SetOpen(false); } catch { }
            return true;
        }

        /* A layout that takes panels off screen for a while (the filter manager's FILTER mode).
           Asked with the side a panel is docked or listed on: a hidden panel draws nothing and
           its tab leaves the rail, but its module's open flag is untouched, so clearing the
           predicate puts everything back exactly as it was. */
        internal static System.Func<PanelKit, int, bool> Hide;

        private static bool Hidden(PanelKit kit, int side)
        {
            if (Hide == null || kit == null) return false;
            try { return Hide(kit, side); } catch { return false; }
        }

        /* Tear-off. The panel may not be built yet (a closed tab is just a roster entry), so this
           opens it and the drag poll positions it from whichever frame its module builds it in.

           The poll is why this is not driven by the tab button's own drag events: tearing shrinks
           the roster, LayoutRail deactivates the pooled button that lost its slot, and a
           deactivated GameObject stops receiving OnDrag — the window froze where it was torn. */
        private static PanelKit _tearKit;
        private static int _tearSide;

        /* Pulling a window out of a sidebar should not shut the sidebar: if tabs remain and the
           one that was showing is the one that left, fall back to the first of them. */
        private static void KeepRailOpen(int side)
        {
            if (side == 0) return;
            var list = _tabs[Ix(side)];
            if (list.Count == 0) return;
            for (int i = 0; i < list.Count; i++)
            {
                bool on = false;
                try { on = list[i].IsOpen(); } catch { }
                if (on) return;
            }
            try { list[0].SetOpen(true); } catch { }
        }

        internal static void BeginTear(int side, int slot)
        {
            var list = _tabs[Ix(side)];
            if (slot < 0 || slot >= list.Count) return;
            var t = list[slot];
            if (t.Kit == null || t.Kit.Pinned) return;
            try { t.SetOpen(true); } catch { }
            t.Side = 0;
            t.Kit.SetDock(0);
            t.Kit.BringToFront();
            _tearKit = t.Kit;
            _tearSide = side;
            TabDragFrame = Time.frameCount;
        }

        private static void TickTear()
        {
            if (_tearKit == null) return;
            TabDragFrame = Time.frameCount;
            if (Input.GetMouseButton(0)) { DragTornPanel(_tearKit, Input.mousePosition); return; }
            // released: back over a rail means "never mind"
            if (PointerOverRail(1)) JoinRail(_tearKit, 1);
            else if (PointerOverRail(2)) JoinRail(_tearKit, 2);
            else _tearKit.ClampSelf();
            _tearKit = null;
            KeepRailOpen(_tearSide);
            _tearSide = 0;
        }

        /* Carry a torn-off panel under the cursor, grabbed by the middle of its title bar, and
           trim a sidebar-tall panel to something window-shaped on the way out.

           ScreenPointToLocalPointInRectangle answers in the CANVAS rect's local space, whose
           origin is the canvas pivot (centre), while anchoredPosition is measured from the
           panel's ANCHOR (top-left). Treating one as the other put the window half a screen away
           from the cursor — hence the conversion through anchor and pivot rather than a raw
           assignment. DragHandle sidesteps all of this by capturing a delta at pointer-down,
           which a tear cannot do: the panel may not exist yet when the drag starts. */
        private static void DragTornPanel(PanelKit kit, Vector2 screenPos)
        {
            if (kit == null || kit.PanelGo == null || kit.CanvasGo == null) return;
            var r = (RectTransform)kit.PanelGo.transform;
            var parent = (RectTransform)kit.CanvasGo.transform;
            Vector2 lp;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenPos, null, out lp)) return;
            float maxH = parent.rect.height * 0.7f;
            if (r.sizeDelta.y > maxH) r.sizeDelta = new Vector2(r.sizeDelta.x, maxH);

            Vector2 psize = parent.rect.size;
            Vector2 anchorLocal = new Vector2((r.anchorMin.x - parent.pivot.x) * psize.x,
                                              (r.anchorMin.y - parent.pivot.y) * psize.y);
            Vector2 topCentre = new Vector2(lp.x, lp.y + 10f);
            Vector2 pivotPos = topCentre + new Vector2((r.pivot.x - 0.5f) * r.rect.width,
                                                       (r.pivot.y - 1f) * r.rect.height);
            r.anchoredPosition = pivotPos - anchorLocal;
        }

        /* A tear must not also toggle the tab. Stamped rather than a plain flag: uGUI does not
           promise a PointerClick after a drag, and a sticky flag would then eat the next real
           click — and the roster has already shifted under that slot. */
        internal static int TabDragFrame = -10;

        // Exactly one tab open per side; clicking the open one collapses that sidebar.
        private static void SelectTab(DockTab pick, int side)
        {
            for (int i = 0; i < _tabbable.Count; i++)
            {
                var t = _tabbable[i];
                if (t.Side != side) continue;
                bool on = false;
                try { on = t.IsOpen(); } catch { }
                bool want = t == pick && !(on && t == pick && _selecting);
                try { t.SetOpen(want); } catch { }
            }
        }

        private static bool _selecting;   // true only for a rail click, where re-clicking collapses

        private static void ClickTab(int side, int slot)
        {
            if (Time.frameCount - TabDragFrame <= 1) return;
            var list = _tabs[Ix(side)];
            if (slot < 0 || slot >= list.Count) return;
            if (list[slot].Kit != null && list[slot].Kit.Pinned) return;   // can't fold away
            _selecting = true;
            SelectTab(list[slot], side);
            _selecting = false;
        }

        /* Rebuilt every frame: cheap (a handful of entries) and it means a panel dragged in or
           out of a sidebar is reflected without any invalidation plumbing. */
        /* Rails follow the suite: a play test (or the master switch) takes them down like every
           other Sapphire surface. Per-tab Available predicates cover the panels registered with
           one, but a window dropped on a rail has none — so the gate lives here, once. */
        internal static bool RailsEnabled = true;

        private static int CollectTabs(int side)
        {
            var list = _tabs[Ix(side)];
            list.Clear();
            if (!RailsEnabled) return 0;
            for (int i = 0; i < _tabbable.Count; i++)
            {
                var t = _tabbable[i];
                if (t.Side != side || Hidden(t.Kit, side)) continue;
                bool ok = false;
                try { ok = t.Available == null || t.Available(); } catch { }
                if (!ok) continue;
                // A tab opened from the rail may be built floating (its module never docks
                // itself); pull it into the sidebar it is listed in.
                if (t.Kit != null && t.Kit != _tearKit && t.Kit.Built && t.Kit.DockSide != side) t.Kit.SetDock(side);
                list.Add(t);
                if (list.Count >= _tabOpenTmp[Ix(side)].Length) break;
            }
            return list.Count;
        }

        private static readonly System.Collections.Generic.List<PanelKit> _dockL = new System.Collections.Generic.List<PanelKit>();
        private static readonly System.Collections.Generic.List<PanelKit> _dockR = new System.Collections.Generic.List<PanelKit>();
        private static readonly System.Collections.Generic.List<PanelKit> _dockTmp = new System.Collections.Generic.List<PanelKit>();
        private static readonly System.Collections.Generic.List<PanelKit> _dockTmp2 = new System.Collections.Generic.List<PanelKit>();
        private static float _sideWL = 360f, _sideWR = 360f;
        internal static bool DockDragActive; // a dock divider is being dragged
        // DockGap 0: stacked docked panels butt FLUSH (no transparent seam bleeding the game
        // through). Their borders + the grip pill read as the divider, Photoshop-style.
        private const float SideMin = 220f, DockGap = 0f, DockMargin = 0f, DockPanelMinH = 120f, EdgeSnap = 28f;
        private const float DividerHit = 10f; // grab strip height on the flush seam (independent of DockGap)
        private static float _lastTop, _lastBottom, _lastCh, _lastCw; // for divider-drag geometry
        private static int _lastScreenW, _lastScreenH, _clampCd;                // ClampFloating runs only on resize
        // Divider components resolved once — GetComponent per divider per frame was pure overhead.
        private static DockDivider _wDivCompL, _wDivCompR;

        private static System.Collections.Generic.List<PanelKit> SideList(int side) => side == 1 ? _dockL : _dockR;

        /* Dragging a panel toward an edge must still raise the drop indicator even when nothing
           is docked yet — that is exactly the dock-your-first-panel case, so the dock early-out
           cannot key on the dock lists alone. */
        private static bool AnyHeaderDragging()
        {
            for (int i = 0; i < _focusReg.Count; i++)
                if (_focusReg[i].Focusable && _focusReg[i].HeaderDragging) return true;
            return false;
        }

        /* Floating focusable windows are user-placed by drag; nothing repositions them when the
           game window resizes, so a shrink can strand them off-screen. Clamp each so a usable
           slice (≥80px + its header) always stays reachable. Only writes when actually out of
           bounds (no per-frame canvas re-batch). Docked windows are handled by the dock layout. */
        private static void ClampFloating()
        {
            for (int i = 0; i < _focusReg.Count; i++)
            {
                var p = _focusReg[i];
                if (p.HeaderDragging || p == _tearKit) continue;
                p.ClampSelf();
            }
        }

        /* Keeps a floating window grabbable: enough of it stays on screen to have a header to
           drag back. Called on a screen resize, and at the END of every drag — a window dropped
           past the edge used to stay there until the resolution changed, which is to say never. */
        internal void ClampSelf()
        {
            if (DockSide != 0 || !Visible || PanelGo == null || CanvasGo == null) return;
            var c = (RectTransform)CanvasGo.transform;
            float cw = c.rect.width, ch = c.rect.height;
            if (cw < 1f || ch < 1f) return;
            var r = (RectTransform)PanelGo.transform;
            float w = r.sizeDelta.x;
            var pos = r.anchoredPosition;
            float nx = Mathf.Clamp(pos.x, -w + 80f, cw - 80f);
            float ny = Mathf.Clamp(pos.y, -(ch - 28f), 0f); // keep the 28px header on-screen
            if (!Mathf.Approximately(nx, pos.x) || !Mathf.Approximately(ny, pos.y))
                r.anchoredPosition = new Vector2(nx, ny);
        }

        /* A docked panel is resized to the sidebar, and the modules track that size as their own
           (TickResize syncs _size from the rect), so undocking used to leave a window still
           shaped like a sidebar. Remember the rect it had as a window and give it back. */
        private Rect _floatRect;
        private bool _hasFloatRect;

        internal void SetDock(int side)
        {
            if (DockSide == 0 && side != 0 && PanelGo != null)
            {
                var fr = (RectTransform)PanelGo.transform;
                _floatRect = new Rect(fr.anchoredPosition.x, fr.anchoredPosition.y, fr.sizeDelta.x, fr.sizeDelta.y);
                _hasFloatRect = _floatRect.width > 40f && _floatRect.height > 40f;
            }
            bool wasDocked = DockSide != 0;
            _dockL.Remove(this); _dockR.Remove(this);
            DockSide = side;
            if (side == 1) _dockL.Add(this);
            else if (side == 2) _dockR.Add(this);
            ReRankFocus();
            EnsureDockVisuals();
            if (wasDocked && side == 0 && _hasFloatRect && PanelGo != null)
            {
                var fr = (RectTransform)PanelGo.transform;
                fr.sizeDelta = new Vector2(_floatRect.width, _floatRect.height);
                fr.anchoredPosition = new Vector2(_floatRect.x, _floatRect.y);
                W = _floatRect.width;
            }
            OnDockChanged(this, side);
        }

        /* Docked panels sit FLUSH to the screen edge, so square their corners and drop the
           user-resize grips (the dock divider handles their size instead); floating panels get
           the rounded corners + grips back. Cached on (PanelGo, DockSide) so it only reworks the
           mesh / toggles on an actual change — a Rebuild (new PanelGo, re-added grips) re-applies. */
        private void EnsureDockVisuals()
        {
            if (_dockAppliedGo == PanelGo && _dockAppliedSide == DockSide) return;
            _dockAppliedGo = PanelGo; _dockAppliedSide = DockSide;
            bool docked = DockSide != 0;
            float rad = docked ? 0f : PanelRadius;
            if (_panelBg != null && _panelBg.Radius != rad) _panelBg.Radius = rad;
            if (_headBg != null && _headBg.Radius != rad) _headBg.Radius = rad;
            if (PanelGo != null)
            {
                var t = PanelGo.transform;
                for (int i = 0; i < t.childCount; i++)
                {
                    var ch = t.GetChild(i);
                    if (ch.name.StartsWith("Resize") && ch.gameObject.activeSelf == docked)
                        ch.gameObject.SetActive(!docked);
                }
            }
        }

        // Central per-frame dock layout (topMargin/bottomInset clear the top chrome + timeline).
        internal static void TickDocks(float topMargin, float bottomInset)
        {
            /* Only recovers floating windows from a window resize, so it only needs to run when
               the screen actually changed size — it was walking every registered panel with two
               native RectTransform.rect reads apiece, every frame. */
            if (Screen.width != _lastScreenW || Screen.height != _lastScreenH)
            {
                _lastScreenW = Screen.width; _lastScreenH = Screen.height;
                ClampFloating();
            }
            // Safety net for every other way a window can end up unreachable (a restored layout
            // from a bigger screen, a resize while hidden). Twice a second over ~12 panels.
            else if (--_clampCd <= 0) { _clampCd = 30; ClampFloating(); }
            /* EnsureDockChrome creates _dockChromeGo once and never destroys it, so keying the
               early-out on it meant that after ANY panel had ever docked, the whole layout path
               ran every frame forever — even with nothing docked. Key on the dock lists and
               idle the chrome canvas instead. */
            TickTear();
            int nTabsL = CollectTabs(1), nTabsR = CollectTabs(2);
            if (_dockL.Count == 0 && _dockR.Count == 0 && nTabsL == 0 && nTabsR == 0 && !AnyHeaderDragging())
            {
                if (_dockCanvas != null && _dockCanvas.enabled) _dockCanvas.enabled = false;
                if (_tabCanvas != null && _tabCanvas.enabled) _tabCanvas.enabled = false;
                return;
            }
            EnsureDockChrome();
            if (_dockRoot == null) return;
            float cw = _dockRoot.rect.width, ch = _dockRoot.rect.height;
            _lastTop = topMargin; _lastBottom = bottomInset; _lastCh = ch; _lastCw = cw;
            _hDivUsed = 0;
            float stripL = LayoutRail(1, nTabsL, cw, topMargin);
            float stripR = LayoutRail(2, nTabsR, cw, topMargin);
            LayoutSide(_dockL, 1, ref _sideWL, cw, ch, topMargin + stripL, bottomInset);
            LayoutSide(_dockR, 2, ref _sideWR, cw, ch, topMargin + stripR, bottomInset);
            for (int i = _hDivUsed; i < _hDivPool.Count; i++)
                if (_hDivPool[i].gameObject.activeSelf) _hDivPool[i].gameObject.SetActive(false);
            UpdateDropIndicator(cw, ch, topMargin, bottomInset);
            // Idle the chrome canvas (its raycaster) whenever nothing on it is showing.
            bool need = _hDivUsed > 0
                        || (_wDivL != null && _wDivL.activeSelf) || (_wDivR != null && _wDivR.activeSelf)
                        || (_dropInd != null && _dropInd.activeSelf);   // the rail has its own canvas
            if (_dockCanvas != null && _dockCanvas.enabled != need) _dockCanvas.enabled = need;
            /* Grips and dividers only have to clear DOCKED windows. Higher, they drew over every
               floating window, the filter manager (945) and the camera graph (909) wherever those
               overlapped a sidebar edge. Only the drop zone rises, so it stays visible under the
               window being dragged. */
            int z = _dropInd != null && _dropInd.activeSelf ? DropZoneZ : _gripZ;
            if (_dockCanvas != null && _dockCanvas.sortingOrder != z) _dockCanvas.sortingOrder = z;
        }

        /* The rails live on their OWN canvas, one order below the docked-window band, so they sit
           under every panel rather than painting over one. A rail survives its panels closing —
           it is the only way to reopen them. */
        private static float LayoutRail(int side, int nTabs, float cw, float topMargin)
        {
            int ix = Ix(side);
            if (nTabs == 0)
            {
                var g = _stripGo[ix];
                if (g != null && g.activeSelf) g.SetActive(false);
                return 0f;
            }
            EnsureRail(side, nTabs);
            var strip = _stripGo[ix];
            if (strip == null) return 0f;
            if (!strip.activeSelf) strip.SetActive(true);
            if (_tabCanvas != null && !_tabCanvas.enabled) _tabCanvas.enabled = true;

            /* A restored panel layout can bring two up at once; the rail is the invariant, so the
               open state is resolved here, before anything is laid out. */
            var list = _tabs[ix];
            var opens = _tabOpenTmp[ix];
            bool seenOpen = false;
            for (int i = 0; i < list.Count; i++)
            {
                var t = list[i];
                bool on = false;
                try { on = t.IsOpen(); } catch { }
                if (on && seenOpen) { try { t.SetOpen(false); } catch { } on = false; }
                seenOpen |= on;
                opens[i] = on;
            }

            /* Collapsed, a full-width horizontal tab bar with nothing under it reads as a broken
               panel. So the strip becomes an edge rail with the labels turned on their side —
               the shape itself says "the sidebar is folded away", the way an activity bar does. */
            bool collapsed = !seenOpen;
            float sideW = side == 1 ? _sideWL : _sideWR;
            float w = collapsed ? RailW : Mathf.Clamp(sideW, SideMin, cw * 0.6f);
            float stripH = collapsed ? nTabs * RailTabLen : DockTabH;
            float x = side == 1 ? DockMargin : cw - w - DockMargin;

            var stripBg = strip.GetComponent<RoundedRectGraphic>();
            if (stripBg != null)
            {
                var ac = Theme.Accent;
                bool armed = AnyHeaderDragging() && PointerOverRail(side);
                var sc = armed ? new Color(ac.r, ac.g, ac.b, 0.35f) : Theme.TitleBar;
                if (stripBg.color != sc) stripBg.color = sc;
            }
            var sr = (RectTransform)strip.transform;
            var wantPos = new Vector2(x, -topMargin);
            var wantSize = new Vector2(w, stripH);
            if ((sr.anchoredPosition - wantPos).sqrMagnitude > 1f) sr.anchoredPosition = wantPos;
            if ((sr.sizeDelta - wantSize).sqrMagnitude > 1f) sr.sizeDelta = wantSize;

            var bgs = _tabBgs[ix]; var labels = _tabLabels[ix];
            float tw = w / nTabs;
            for (int i = 0; i < bgs.Count; i++)
            {
                var bg = bgs[i];
                if (i >= nTabs) { if (bg.gameObject.activeSelf) bg.gameObject.SetActive(false); continue; }
                if (!bg.gameObject.activeSelf) bg.gameObject.SetActive(true);
                var r = (RectTransform)bg.transform;
                var bp = collapsed ? new Vector2(0f, -i * RailTabLen) : new Vector2(i * tw, 0f);
                var bs = collapsed ? new Vector2(RailW, RailTabLen - 2f) : new Vector2(tw - 2f, DockTabH);
                if ((r.anchoredPosition - bp).sqrMagnitude > 1f) r.anchoredPosition = bp;
                if ((r.sizeDelta - bs).sqrMagnitude > 1f) r.sizeDelta = bs;

                /* Tabs used to be the strip's own near-black with an 8% white active state — the
                   sidebar's tabs were easy to miss entirely. Every tab now reads as a button, and
                   the open one carries the accent plus an edge bar. */
                bool on = opens[i];
                bool hover = _tabHover[ix] == i;
                var ac = Theme.Accent;
                var want = on ? new Color(ac.r, ac.g, ac.b, hover ? 0.34f : 0.26f)
                              : new Color(1f, 1f, 1f, hover ? 0.13f : 0.07f);
                if (bg.color != want) bg.color = want;

                var ind = _tabInds[ix][i];
                if (ind.gameObject.activeSelf != on) ind.gameObject.SetActive(on);
                if (on)
                {
                    var ir = ind.rectTransform;
                    // Folded: the edge facing the screen border. Open: along the bottom, over the panel.
                    Vector2 amin, amax;
                    if (!collapsed) { amin = new Vector2(0f, 0f); amax = new Vector2(1f, 0f); }
                    else if (side == 1) { amin = new Vector2(0f, 0f); amax = new Vector2(0f, 1f); }
                    else { amin = new Vector2(1f, 0f); amax = new Vector2(1f, 1f); }
                    if (ir.anchorMin != amin) ir.anchorMin = amin;
                    if (ir.anchorMax != amax) ir.anchorMax = amax;
                    var isz = collapsed ? new Vector2(TabIndW, 0f) : new Vector2(0f, TabIndW);
                    if (ir.sizeDelta != isz) ir.sizeDelta = isz;
                    if (ind.color != ac) ind.color = ac;
                }

                var lbl = labels[i];
                string word = Loc.T(list[i].Label);   // per frame: follows a language switch
                if (lbl.text != word) lbl.text = word;
                var lc = on || hover ? Theme.Text : new Color(Theme.Text.r, Theme.Text.g, Theme.Text.b, 0.72f);
                if (lbl.color != lc) lbl.color = lc;
                var fs = on ? FontStyles.Bold : FontStyles.Normal;
                if (lbl.fontStyle != fs) lbl.fontStyle = fs;
                // The label rect is the tab's long axis either way; collapsed it is turned 90°.
                var lr = lbl.rectTransform;   // the TMP sits on the label object itself
                var ls = collapsed ? new Vector2(RailTabLen, RailW) : bs;
                if ((lr.sizeDelta - ls).sqrMagnitude > 1f) lr.sizeDelta = ls;
                var rot = collapsed ? Quaternion.Euler(0f, 0f, 90f) : Quaternion.identity;
                if (lr.localRotation != rot) lr.localRotation = rot;
            }
            return collapsed ? 0f : DockTabH;
        }

        private static void EnsureRail(int side, int nTabs)
        {
            if (_tabCanvasGo == null)
            {
                _tabCanvasGo = new GameObject("SapphireDockTabs", typeof(RectTransform));
                UnityEngine.Object.DontDestroyOnLoad(_tabCanvasGo);
                _tabCanvas = _tabCanvasGo.AddComponent<Canvas>();
                _tabCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                _tabCanvas.sortingOrder = DockedZBase - 1;   // the rails belong UNDER every window
                var scaler = _tabCanvasGo.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;   // same as the panels'
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                scaler.matchWidthOrHeight = 0.5f;
                _tabCanvasGo.AddComponent<GraphicRaycaster>();

                var rootGo = new GameObject("Root", typeof(RectTransform));
                rootGo.transform.SetParent(_tabCanvasGo.transform, false);
                _tabRoot = (RectTransform)rootGo.transform;
                _tabRoot.anchorMin = Vector2.zero; _tabRoot.anchorMax = Vector2.one;
                _tabRoot.offsetMin = Vector2.zero; _tabRoot.offsetMax = Vector2.zero;
                _tabRoot.pivot = new Vector2(0f, 1f);
            }
            int ix = Ix(side);
            if (_stripGo[ix] == null)
            {
                var go = new GameObject(side == 1 ? "LeftTabs" : "RightTabs", typeof(RectTransform));
                go.transform.SetParent(_tabRoot, false);
                var sr = (RectTransform)go.transform;
                sr.anchorMin = sr.anchorMax = new Vector2(0f, 1f);
                sr.pivot = new Vector2(0f, 1f);
                var sbg = go.AddComponent<RoundedRectGraphic>();
                sbg.Radius = 0f; sbg.color = Theme.TitleBar; sbg.raycastTarget = true;
                _stripGo[ix] = go;
            }
            // Buttons are a pool indexed by SLOT, not by panel: the roster changes whenever a
            // window is dragged into or out of the sidebar.
            var bgs = _tabBgs[ix]; var labels = _tabLabels[ix];
            while (bgs.Count < nTabs)
            {
                int slot = bgs.Count, sd = side;
                var go = new GameObject("Tab" + slot, typeof(RectTransform));
                go.transform.SetParent(_stripGo[ix].transform, false);
                var r = (RectTransform)go.transform;
                r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
                r.pivot = new Vector2(0f, 1f);
                var bg = go.AddComponent<RoundedRectGraphic>();
                bg.Radius = 3f; bg.color = Theme.TabRail; bg.raycastTarget = true;
                var lGo = new GameObject("L", typeof(RectTransform));
                lGo.transform.SetParent(go.transform, false);
                var lr = (RectTransform)lGo.transform;
                lr.anchorMin = lr.anchorMax = lr.pivot = new Vector2(0.5f, 0.5f);
                var lt = UIBuilder.Tmp(lGo, "", 12.5f, TextAnchor.MiddleCenter, Theme.TextMuted);
                lt.raycastTarget = false;
                var iGo = new GameObject("Ind", typeof(RectTransform));
                iGo.transform.SetParent(go.transform, false);
                var ir = (RectTransform)iGo.transform;
                ir.pivot = new Vector2(0.5f, 0.5f);
                ir.anchoredPosition = Vector2.zero;
                var ind = iGo.AddComponent<Image>();
                ind.sprite = Theme.White; ind.raycastTarget = false;
                iGo.SetActive(false);
                ClickHandler.Attach(go, () => ClickTab(sd, slot));
                var hv = go.AddComponent<HoverHandler>();
                int hix = Ix(side);
                hv.OnEnter = () => _tabHover[hix] = slot;
                hv.OnExit = () => { if (_tabHover[hix] == slot) _tabHover[hix] = -1; };
                var drag = go.AddComponent<RailTabDrag>(); drag.Side = sd; drag.Slot = slot;
                bgs.Add(bg); labels.Add(lt); _tabInds[Ix(side)].Add(ind);
            }
        }

        private static void LayoutSide(System.Collections.Generic.List<PanelKit> list, int side,
            ref float sideW, float cw, float ch, float topMargin, float bottomInset)
        {
            /* RemoveAll's lambda captures `side`, so the compiler cannot cache it: a display
               class plus a Predicate allocated on every call, twice per frame. Manual reverse
               sweep instead — same semantics, no allocation. */
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var q = list[i];
                if (q == null || q.DockSide != side || q.CanvasGo == null) list.RemoveAt(i);
            }
            _dockTmp.Clear();
            for (int i = 0; i < list.Count; i++)
                if (list[i].LaidOut && !list[i].HeaderDragging) _dockTmp.Add(list[i]);
            int n = _dockTmp.Count;
            var wDiv = side == 1 ? _wDivL : _wDivR;
            if (wDiv != null && wDiv.activeSelf != (n > 0)) wDiv.SetActive(n > 0);
            if (n == 0) return;

            sideW = Mathf.Clamp(sideW, SideMin, cw * 0.6f);
            float H = Mathf.Max(DockPanelMinH, ch - topMargin - BottomFor(side, bottomInset));
            float avail = H - (n - 1) * DockGap;
            float totW = 0f;
            for (int i = 0; i < n; i++) totW += _dockTmp[i]._dockWeight;
            if (totW <= 0.01f) totW = n;
            float x = side == 1 ? DockMargin : cw - sideW - DockMargin;
            float y = -topMargin;
            for (int i = 0; i < n; i++)
            {
                var p = _dockTmp[i];
                p.EnsureDockVisuals(); // re-square corners / re-hide grips after a Rebuild while docked
                float h = avail * (p._dockWeight / totW);
                var r = (RectTransform)p.PanelGo.transform;
                r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
                r.pivot = new Vector2(0f, 1f);
                var wantPos = new Vector2(x, y);
                var wantSize = new Vector2(sideW, h);
                if ((r.anchoredPosition - wantPos).sqrMagnitude > 1f) r.anchoredPosition = wantPos;
                if ((r.sizeDelta - wantSize).sqrMagnitude > 1f) r.sizeDelta = wantSize;
                if (i < n - 1)
                {
                    var div = GetHDiv();
                    div.Set(side, i, false);
                    var dr = (RectTransform)div.transform;
                    dr.sizeDelta = new Vector2(sideW, DividerHit);
                    dr.anchoredPosition = new Vector2(x + sideW * 0.5f, y - h - DockGap * 0.5f);
                }
                y -= h + DockGap;
            }
            if (wDiv != null)
            {
                var wComp = side == 1 ? _wDivCompL : _wDivCompR;
                if (wComp == null)
                {
                    wComp = wDiv.GetComponent<DockDivider>();
                    if (side == 1) _wDivCompL = wComp; else _wDivCompR = wComp;
                }
                wComp.Set(side, -1, true);
                var dr = (RectTransform)wDiv.transform;
                float dx = side == 1 ? x + sideW + 3f : x - 3f;
                dr.sizeDelta = new Vector2(12f, H); // wide hit target; the visible pill stays thin
                dr.anchoredPosition = new Vector2(dx, -topMargin - H * 0.5f);
            }
        }

        internal static void OnDockDivider(int side, int index, bool width, Vector2 local)
        {
            if (width)
            {
                float sw = side == 1 ? local.x - DockMargin : _lastCw - DockMargin - local.x;
                sw = Mathf.Clamp(sw, SideMin, _lastCw * 0.6f);
                if (side == 1) _sideWL = sw; else _sideWR = sw;
                return;
            }
            _dockTmp2.Clear();
            var list = SideList(side);
            for (int i = 0; i < list.Count; i++)
                if (list[i].LaidOut && !list[i].HeaderDragging) _dockTmp2.Add(list[i]);
            int n = _dockTmp2.Count;
            if (index < 0 || index + 1 >= n) return;
            var a = _dockTmp2[index]; var b = _dockTmp2[index + 1];
            float H = Mathf.Max(DockPanelMinH, _lastCh - _lastTop - _lastBottom);
            float avail = H - (n - 1) * DockGap;
            float totW = 0f; for (int i = 0; i < n; i++) totW += _dockTmp2[i]._dockWeight;
            if (totW <= 0.01f) totW = n;
            float yTop = -_lastTop;
            for (int i = 0; i < index; i++) yTop -= avail * (_dockTmp2[i]._dockWeight / totW) + DockGap;
            float combW = a._dockWeight + b._dockWeight;
            float combH = avail * (combW / totW);
            float botOfB = yTop - combH - DockGap;
            float ly = Mathf.Clamp(local.y, botOfB + DockPanelMinH, yTop - DockPanelMinH);
            float hA = yTop - ly, hB = ly - botOfB;
            if (hA + hB <= 0.01f) return;
            a._dockWeight = Mathf.Max(0.05f, combW * hA / (hA + hB));
            b._dockWeight = Mathf.Max(0.05f, combW - a._dockWeight);
        }

        private static void UpdateDropIndicator(float cw, float ch, float topMargin, float bottomInset)
        {
            PanelKit drag = null;
            for (int i = 0; i < _focusReg.Count; i++)
                if (_focusReg[i].Focusable && _focusReg[i].HeaderDragging && _focusReg[i].PanelGo != null)
                { drag = _focusReg[i]; break; }
            int side = 0;
            if (drag != null)
            {
                var pr = (RectTransform)drag.PanelGo.transform;
                var pos = pr.anchoredPosition; float w = pr.sizeDelta.x;
                if (pos.x <= EdgeSnap) side = 1;
                else if (pos.x + w >= cw - EdgeSnap) side = 2;
            }
            // Over a rail the strip itself lights up (LayoutRail), so the full-height sidebar
            // preview would just be a second, much louder highlight for the same drop.
            if (side == 0 || PointerOverRail(1) || PointerOverRail(2))
            {
                if (_dropInd != null && _dropInd.activeSelf) _dropInd.SetActive(false);
                return;
            }
            float sideW = side == 1 ? _sideWL : _sideWR;
            float H = Mathf.Max(DockPanelMinH, ch - topMargin - BottomFor(side, bottomInset));
            float x = side == 1 ? DockMargin : cw - sideW - DockMargin;
            var dr = (RectTransform)_dropInd.transform;
            dr.sizeDelta = new Vector2(sideW, H);
            dr.anchoredPosition = new Vector2(x + sideW * 0.5f, -topMargin - H * 0.5f);
            if (!_dropInd.activeSelf) _dropInd.SetActive(true);
        }

        // ── dock chrome (shared canvas hosting dividers + drop indicator) ────────
        private static GameObject _dockChromeGo, _dropInd, _wDivL, _wDivR;
        private static Canvas _dockCanvas;
        private static RectTransform _dockRoot;
        private static readonly System.Collections.Generic.List<DockDivider> _hDivPool = new System.Collections.Generic.List<DockDivider>();
        private static int _hDivUsed;

        // Full teardown (UMM disable/unload): the dock chrome is a static not owned by any
        // module's Dispose, so it must be torn down explicitly or it survives on screen.
        internal static void DisposeDockChrome()
        {
            if (_dockChromeGo != null) UnityEngine.Object.Destroy(_dockChromeGo);
            _dockChromeGo = null; _dockRoot = null; _dockCanvas = null;
            _dropInd = null; _wDivL = null; _wDivR = null;
            if (_tabCanvasGo != null) UnityEngine.Object.Destroy(_tabCanvasGo);
            _tabCanvasGo = null; _tabCanvas = null; _tabRoot = null;
            _tabCanvasGo = null; _tabCanvas = null; _tabRoot = null;
            for (int i = 0; i < 2; i++)
            { _stripGo[i] = null; _tabBgs[i].Clear(); _tabLabels[i].Clear(); _tabs[i].Clear(); _tabInds[i].Clear(); _tabHover[i] = -1; }
            _tearKit = null;
            _hDivPool.Clear(); _hDivUsed = 0;
            _dockL.Clear(); _dockR.Clear(); _focusReg.Clear();
            _sideWL = 360f; _sideWR = 360f; DockDragActive = false;
        }

        private static void EnsureDockChrome()
        {
            if (_dockChromeGo != null) return;
            _dockChromeGo = new GameObject("SapphireDockChrome", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_dockChromeGo);
            _dockCanvas = _dockChromeGo.AddComponent<Canvas>();
            var canvas = _dockCanvas;
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = FloatZBase - 1;   // TickDocks owns it from here
            var scaler = _dockChromeGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            _dockChromeGo.AddComponent<GraphicRaycaster>();
            // full-screen top-left-pivot root so dividers share the panels' coordinate space
            var rootGo = new GameObject("DockRoot", typeof(RectTransform));
            rootGo.transform.SetParent(_dockChromeGo.transform, false);
            _dockRoot = (RectTransform)rootGo.transform;
            _dockRoot.anchorMin = Vector2.zero; _dockRoot.anchorMax = Vector2.one;
            _dockRoot.offsetMin = Vector2.zero; _dockRoot.offsetMax = Vector2.zero;
            _dockRoot.pivot = new Vector2(0f, 1f);
            _wDivL = MakeDivider(false); _wDivL.SetActive(false); // sidebar-edge width handle → vertical grip
            _wDivR = MakeDivider(false); _wDivR.SetActive(false);
            _dropInd = new GameObject("DropZone", typeof(RectTransform));
            _dropInd.transform.SetParent(_dockRoot, false);
            var dr = (RectTransform)_dropInd.transform;
            dr.anchorMin = dr.anchorMax = new Vector2(0f, 1f);
            dr.pivot = new Vector2(0.5f, 0.5f);
            var di = _dropInd.AddComponent<Image>();
            di.sprite = Theme.White;
            di.color = new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.20f);
            di.raycastTarget = false;
            _dropInd.SetActive(false);
        }

        // Transparent hit strip with a small centered grip pill (short bar oriented across the
        // drag axis) — reads as a splitter handle without the heavy solid bar.
        private static GameObject MakeDivider(bool horizontalGrip)
        {
            var go = new GameObject("DockDivider", typeof(RectTransform));
            go.transform.SetParent(_dockRoot, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0.5f, 0.5f);
            var img = go.AddComponent<Image>();
            img.sprite = Theme.White;
            img.color = Color.clear;    // invisible; the pill is the only visible part
            img.raycastTarget = true;

            var pillGo = new GameObject("Grip", typeof(RectTransform));
            pillGo.transform.SetParent(go.transform, false);
            var pr = (RectTransform)pillGo.transform;
            pr.anchorMin = pr.anchorMax = new Vector2(0.5f, 0.5f);
            pr.pivot = new Vector2(0.5f, 0.5f);
            pr.anchoredPosition = Vector2.zero;
            pr.sizeDelta = horizontalGrip ? new Vector2(36f, 4f) : new Vector2(4f, 36f);
            var pill = pillGo.AddComponent<RoundedRectGraphic>();
            pill.Radius = 2f;
            pill.color = new Color(1f, 1f, 1f, 0.22f);
            pill.raycastTarget = false;

            go.AddComponent<DockDivider>();
            return go;
        }

        // Pools the DockDivider itself, not just its GameObject — the caller needed the
        // component every frame and was re-resolving it with GetComponent each time.
        private static DockDivider GetHDiv()
        {
            DockDivider div;
            if (_hDivUsed < _hDivPool.Count) div = _hDivPool[_hDivUsed];
            else // between stacked panels → horizontal grip
            {
                div = MakeDivider(true).GetComponent<DockDivider>();
                _hDivPool.Add(div);
            }
            _hDivUsed++;
            if (!div.gameObject.activeSelf) div.gameObject.SetActive(true);
            return div;
        }

        /* Open/close motion.

           Show is called every frame by the owning module, which makes it the natural clock for
           this — no extra tick, and a panel that stops being shown stops animating by definition.
           The GameObject stays active through a fade-OUT, or there would be nothing left to fade;
           it deactivates when the alpha reaches zero.

           Scale is on localScale rather than the rect, because the dock layout writes sizeDelta
           and anchoredPosition every frame and would fight anything that touched them. */
        private float _anim = 1f;                 // 0 hidden, 1 shown
        private bool _animWant = true;

        // Opening a floating window over a docked column slides it sideways clear (the left dock wins
        // when it can't clear both). Call before Show while hidden, so it never visibly jumps.
        internal void ClearOfDocks()
        {
            if (PanelGo == null || CanvasGo == null || DockSide != 0) return;
            _clearFrom = ((RectTransform)PanelGo.transform).anchoredPosition;
            _clearFrames = 10;
            ClearFrom();
        }

        /* A fresh canvas, or a dock opened in the same frame, measures 0 on the opening frame, so the
           window re-clears from the spot it was asked to open at for its first frames (Show). */
        private int _clearFrames;
        private Vector2 _clearFrom;

        private void ClearFrom()
        {
            var r = (RectTransform)PanelGo.transform;
            float left = SideInset(1), right = ((RectTransform)CanvasGo.transform).rect.width - SideInset(2);
            const float gap = 10f;   // DockMargin is 0: docks sit flush, a floating window shouldn't
            if (left > 0f) left += gap;
            if (SideInset(2) > 0f) right -= gap;
            var p = _clearFrom;
            float x = Mathf.Max(p.x, left);
            if (x + r.sizeDelta.x > right) x = Mathf.Max(left, right - r.sizeDelta.x);
            if (!Mathf.Approximately(x, r.anchoredPosition.x) || !Mathf.Approximately(p.y, r.anchoredPosition.y))
                r.anchoredPosition = new Vector2(x, p.y);
        }

        internal void Show(bool on)
        {
            if (PanelGo == null) return;
            if (on && Hidden(this, DockSide)) on = false;
            bool was = PanelGo.activeSelf;
            if (!on || HeaderDragging || DockSide != 0 || CanvasGo == null) _clearFrames = 0;
            else if (_clearFrames > 0) { _clearFrames--; ClearFrom(); }
            bool animate = UiAnim.Enabled;

            if (!animate)
            {
                _anim = on ? 1f : 0f; _animWant = on;
                ApplyAnim(1f);
                if (PanelGo.activeSelf != on) PanelGo.SetActive(on);
                SyncCanvasActive();
                if (on && !was && Focusable) BringToFront();
                return;
            }

            if (on != _animWant) { _animWant = on; if (on) _anim = Mathf.Min(_anim, 0.001f); }
            if (on && !PanelGo.activeSelf) PanelGo.SetActive(true);

            float step = Time.unscaledDeltaTime / UiAnim.Sec;
            _anim = Mathf.Clamp01(_anim + (on ? step : -step));
            // Ease-out on the way in, ease-in on the way out: the arrival is what reads as fluid.
            ApplyAnim(on ? 1f - (1f - _anim) * (1f - _anim) : _anim * _anim);

            if (!on && _anim <= 0f && PanelGo.activeSelf) PanelGo.SetActive(false);
            SyncCanvasActive();
            if (on && !was && Focusable) BringToFront(); // newly shown → raise to front
        }

        private void ApplyAnim(float k)
        {
            if (PanelGo == null) return;
            var cg = _animCg;
            if (cg == null)
            {
                cg = PanelGo.GetComponent<CanvasGroup>() ?? PanelGo.AddComponent<CanvasGroup>();
                _animCg = cg;
            }
            if (!Mathf.Approximately(cg.alpha, k)) cg.alpha = k;
            // Interactable must not be driven by alpha — a mid-fade panel that stops taking
            // clicks is worse than one that is briefly translucent.
            var t = (RectTransform)PanelGo.transform;
            float sc = 0.985f + 0.015f * k;
            if (!Mathf.Approximately(t.localScale.x, sc)) t.localScale = new Vector3(sc, sc, 1f);
        }

        private CanvasGroup _animCg;

        /* Disable the Canvas + GraphicRaycaster while nothing on this canvas is visible: an
           idle-but-active overlay canvas is still a render batch and a raycaster the EventSystem
           walks every pointer frame. Disabling the components (vs SetActive) skips rendering and
           raycasting without tearing down the built hierarchy, so re-showing is churn-free. */
        internal void SyncCanvasActive()
        {
            if (CanvasGo == null) return;
            bool need = (PanelGo != null && PanelGo.activeSelf) || ChipAlive;
            if (_canvas != null && _canvas.enabled != need) _canvas.enabled = need;
            if (_raycaster != null && _raycaster.enabled != need) _raycaster.enabled = need;
        }

        internal void Dispose()
        {
            _focusReg.Remove(this);
            _dockL.Remove(this); _dockR.Remove(this);
            if (CanvasGo != null) UnityEngine.Object.Destroy(CanvasGo);
            CanvasGo = null; PanelGo = null; _animCg = null; _anim = 1f; _animWant = true;
        }

        /* Rebuild REUSES PanelGo, clearing its children instead of destroying it. Destroying it
           took the resize handles (its children) down with it, so a rebuild triggered mid-drag —
           which is exactly what a live relayout-while-resizing needs — killed the drag on its
           first frame. Handles are named "Resize*" and are the one thing kept. */
        internal void Rebuild(string title, Action onClose, Vector2 defaultPos)
        {
            EnsureCanvas();
            Vector2 keepPos = defaultPos;
            bool fresh = PanelGo == null;
            if (fresh)
            {
                PanelGo = new GameObject("Panel", typeof(RectTransform));
                PanelGo.transform.SetParent(CanvasGo.transform, false);
                // A panel built on the frame it is first shown has no transition to detect, so
                // seed it closed and let the first Show play it open.
                _anim = 0f; _animWant = false; _animCg = null;
                // Dispose (language switch, leaving the editor) drops the panel from its side's
                // list but keeps DockSide; nothing else re-docks it, so it came back floating.
                if (DockSide != 0) { var sl = SideList(DockSide); if (!sl.Contains(this)) sl.Add(this); ReRankFocus(); }
            }
            else
            {
                keepPos = ((RectTransform)PanelGo.transform).anchoredPosition;
                var t = PanelGo.transform;
                for (int i = t.childCount - 1; i >= 0; i--)
                {
                    var ch = t.GetChild(i);
                    if (ch.name.StartsWith("Resize")) continue;
                    ch.SetParent(null, false);   // out of the hierarchy NOW; Destroy is deferred
                    UnityEngine.Object.Destroy(ch.gameObject);
                }
            }
            var r = (RectTransform)PanelGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = keepPos;
            if (fresh && DefaultH > 0f) r.sizeDelta = new Vector2(W, DefaultH);
            // A restored layout arrives before the panel is ever built, so it waits here.
            if (fresh && _pendingRect.HasValue)
            {
                var pr = _pendingRect.Value;
                r.anchoredPosition = new Vector2(pr.x, pr.y);
                if (pr.width > 40f && pr.height > 40f) r.sizeDelta = new Vector2(pr.width, pr.height);
                W = r.sizeDelta.x;
                _pendingRect = null;
            }
            var bg = PanelGo.GetComponent<RoundedRectGraphic>() ?? PanelGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = PanelRadius;
            bg.color = new Color(0.07f, 0.07f, 0.09f, 0.94f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.12f);
            bg.raycastTarget = true;
            _panelBg = bg;
            _dockAppliedGo = null; // re-apply dock visuals (square corners / grips)
            _view = null; _content = null;

            var headGo = new GameObject("Head", typeof(RectTransform));
            headGo.transform.SetParent(PanelGo.transform, false);
            var hr = (RectTransform)headGo.transform;
            hr.anchorMin = new Vector2(0f, 1f); hr.anchorMax = new Vector2(1f, 1f);
            hr.pivot = new Vector2(0.5f, 1f);
            hr.anchoredPosition = Vector2.zero;
            hr.sizeDelta = new Vector2(0f, 28f);
            var headBg = headGo.AddComponent<RoundedRectGraphic>();
            headBg.Radius = PanelRadius;
            headBg.color = new Color(1f, 1f, 1f, 0.04f);
            headBg.raycastTarget = true;
            _headBg = headBg;
            _drag = Pinned ? null : headGo.AddComponent<DragHandle>();
            // focusable windows are dockable by default: releasing a header drag near an edge docks
            if (Focusable && OnDragEnd == null) OnDragEnd = () => SnapDockOnDragEnd();
            if (_drag != null) _drag.DragEnd = () => OnDragEnd?.Invoke();
            var titleGo = new GameObject("T", typeof(RectTransform));
            titleGo.transform.SetParent(headGo.transform, false);
            var tr = (RectTransform)titleGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(Pad, 0f); tr.offsetMax = new Vector2(-30f, 0f);
            var titleTmp = UIBuilder.Tmp(titleGo, title, 13.5f, TextAnchor.MiddleLeft, Theme.Text);
            titleTmp.raycastTarget = false;

            if (!Pinned) HeadBtn(headGo, 2f, "×", null, Loc.T("Close"), onClose, close: true);

            if (Scrollable) BuildViewport();
        }

        /* Scrolling body, for palettes the user sizes vertically: rows go in a clipped viewport
           and the panel keeps the height it was dragged to, instead of SetHeight resizing the
           window to fit the content on every rebuild. */
        internal bool Scrollable;
        internal float DefaultH;         // height for the FIRST build only; the drag owns it after
        private RectTransform _view, _content;
        private float _scroll;

        // Set before a rebuild to open a page at its top, or to return to where a list was left.
        internal float Scroll
        {
            get => _scroll;
            set { _scroll = Mathf.Max(0f, value); if (_content != null) _content.anchoredPosition = new Vector2(0f, 28f + _scroll); }
        }

        // Rows parent here, so the same row helpers serve scrolling and content-sized panels.
        internal Transform RowParent => _content != null ? (Transform)_content : PanelGo.transform;

        private void BuildViewport()
        {
            var vpGo = new GameObject("View", typeof(RectTransform));
            vpGo.transform.SetParent(PanelGo.transform, false);
            _view = (RectTransform)vpGo.transform;
            _view.anchorMin = new Vector2(0f, 0f);
            _view.anchorMax = new Vector2(1f, 1f);
            _view.offsetMin = new Vector2(0f, 2f);
            _view.offsetMax = new Vector2(0f, -28f);   // clear the header
            vpGo.AddComponent<RectMask2D>();
            var img = vpGo.AddComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0.01f);
            img.raycastTarget = true;                  // wheel target

            var cGo = new GameObject("Content", typeof(RectTransform));
            cGo.transform.SetParent(vpGo.transform, false);
            _content = (RectTransform)cGo.transform;
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            /* Rows are laid out from the panel's top edge (y = -34 clears the header), but the
               viewport already starts below it — shift the content up by that much so the first
               row isn't pushed a header's worth further down. */
            _content.anchoredPosition = new Vector2(0f, 28f + _scroll);
        }

        internal void TickScroll()
        {
            if (_view == null || _content == null) return;
            float wheel = MainClass.WheelY;
            if (Mathf.Abs(wheel) < 0.01f) return;
            if (!RectTransformUtility.RectangleContainsScreenPoint(_view, Input.mousePosition, null)) return;
            if (UIBuilder.FieldTakesWheel(wheel)) return;
            // Wheel up (+) reveals what is above, as ScrollRect does: every hand-rolled list scroller
            // subtracts. Adding it read right only on a natural-scrolling Mac with Invert scroll on.
            _scroll = Mathf.Clamp(_scroll - wheel * 60f, 0f, MaxScroll());
            _content.anchoredPosition = new Vector2(0f, 28f + _scroll);
        }

        private float MaxScroll() =>
            Mathf.Max(0f, _content.sizeDelta.y - 28f - _view.rect.height);

        /* Adopt the panel's real width as the layout width. True when it changed, which is the
           caller's cue to rebuild its rows (these palettes are built imperatively, so a resize
           only shows up on the next build). Reports DURING a drag too — Rebuild reuses PanelGo,
           so the handle survives its own relayout. */
        internal bool SyncWidth()
        {
            if (PanelGo == null) return false;
            float w = ((RectTransform)PanelGo.transform).sizeDelta.x;
            if (w >= 1f && Mathf.Abs(w - W) >= 0.5f) { W = w; _wDirty = true; }
            if (!_wDirty) return false;
            _wDirty = false;
            return true;
        }

        internal void SetHeight(float yEnd)
        {
            if (PanelGo == null) return;
            float need = -yEnd + Pad;
            if (_content != null)
            {
                _content.sizeDelta = new Vector2(0f, need);
                _scroll = Mathf.Clamp(_scroll, 0f, MaxScroll());
                _content.anchoredPosition = new Vector2(0f, 28f + _scroll);
                return;
            }
            ((RectTransform)PanelGo.transform).sizeDelta = new Vector2(W, need);
        }

        internal RoundedRectGraphic Cell(string text, float x, float y, float w, float h,
            Action onClick, bool button, bool accent = false, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            var go = new GameObject("Cell", typeof(RectTransform));
            go.transform.SetParent(RowParent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = 5f;
            bg.color = accent
                ? new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.35f)
                : button ? new Color(1f, 1f, 1f, 0.08f) : new Color(1f, 1f, 1f, 0.05f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.1f);
            bg.raycastTarget = true;
            var lblGo = new GameObject("L", typeof(RectTransform));
            lblGo.transform.SetParent(go.transform, false);
            var lr = (RectTransform)lblGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = new Vector2(anchor == TextAnchor.MiddleLeft ? 8f : 0f, 0f);
            lr.offsetMax = Vector2.zero;
            var tmp = UIBuilder.Tmp(lblGo, text, 12f, anchor, Theme.Text);
            tmp.raycastTarget = false;
            ClickHandler.Attach(go, onClick);
            return bg;
        }

        internal TextMeshProUGUI Label(string text, float x, float y, float w, float h, Color color, float size = 12.5f)
        {
            var go = new GameObject("Lbl", typeof(RectTransform));
            go.transform.SetParent(RowParent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            var tmp = UIBuilder.Tmp(go, text, size, TextAnchor.MiddleLeft, color);
            tmp.enableWordWrapping = true;
            tmp.raycastTarget = false;
            return tmp;
        }

        internal RectTransform InputField(float x, float y, float w, string value, Action<string> commit,
                                          TextAnchor align = TextAnchor.MiddleLeft)
        {
            var go = new GameObject("F", typeof(RectTransform));
            go.transform.SetParent(RowParent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(w, RowH);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = 5f;
            bg.color = new Color(1f, 1f, 1f, 0.08f);
            bg.raycastTarget = true;
            var txtGo = new GameObject("T", typeof(RectTransform));
            txtGo.transform.SetParent(go.transform, false);
            var tr = (RectTransform)txtGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(7f, 0f); tr.offsetMax = new Vector2(-7f, 0f);
            var txt = UIBuilder.Tmp(txtGo, value, 12.5f, align, Theme.Text);
            txt.richText = false;
            var field = UIBuilder.BuildInputField(go, txt);
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.text = value;
            field.onEndEdit.AddListener(v => commit(v));
            return (RectTransform)go.transform;
        }

        // muted multi-line status block; caller keeps the returned TMP to update it live
        internal TextMeshProUGUI Status(string text, float y)
        {
            var go = new GameObject("Status", typeof(RectTransform));
            go.transform.SetParent(RowParent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(Pad, y);
            r.sizeDelta = new Vector2(W - Pad * 2f, 30f);
            var tmp = UIBuilder.Tmp(go, text, 11.5f, TextAnchor.UpperLeft, Theme.TextMuted);
            tmp.enableWordWrapping = true;
            return tmp;
        }

        // muted wrapped one-liner under a tool's mode tabs: what the mode does
        internal float Hint(float y, string text)
        {
            float w = W - Pad * 2f;
            var tmp = Label(text, Pad, y, w, 14f, Theme.TextMuted, 11f);
            tmp.alignment = TextAlignmentOptions.TopLeft;
            float h = 14f;
            try { h = Mathf.Max(14f, tmp.GetPreferredValues(text, w, 0f).y); } catch { }
            ((RectTransform)tmp.transform).sizeDelta = new Vector2(w, h);
            return y - h - 6f;
        }

        // column captions over the two number fields of RandRow / FloatPairRow
        internal float MinMaxHeader(float y, string a = null, string b = null)
        {
            float x = Pad + LblW + 4f;
            float fw = (W - Pad * 2f - LblW - 4f - Gap) * 0.5f;
            var c = new Color(0.55f, 0.55f, 0.6f, 1f);
            Label(a ?? Loc.T("min"), x + 4f, y, fw, 12f, c, 9.5f);
            Label(b ?? Loc.T("max"), x + fw + Gap + 4f, y, fw, 12f, c, 9.5f);
            return y - 13f;
        }

        internal void Footer(string text, float y)
            => Label(text, Pad, y, W - Pad * 2f, 12f, new Color(0.42f, 0.42f, 0.47f, 1f), 9.5f);

        /* Tab strip across the palette's width. `perRow` wraps (Track has six tabs in two rows
           of three); 0 means one row. Was copy-pasted three times with three slightly different
           width formulas, so a fourth palette got them subtly wrong by construction. */
        internal float TabRow(float y, string[] names, int current, Action<int> select, int perRow = 0)
        {
            if (names == null || names.Length == 0) return y;
            if (perRow <= 0) perRow = names.Length;
            float tabW = (W - Pad * 2f - Gap * (perRow - 1)) / perRow;
            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                var bg = Cell(names[i], Pad + (i % perRow) * (tabW + Gap),
                              y - (i / perRow) * (RowH + Gap), tabW, RowH,
                              () => select(idx), false);
                bg.color = Tint(current == i);
            }
            int rows = (names.Length + perRow - 1) / perRow;
            return y - (RowH + Gap) * rows - 4f;
        }

        // The panel's commit button: full width, accent, one per tab.
        internal float PrimaryRow(float y, string label, Action action)
        {
            Cell(label, Pad, y, W - Pad * 2f, ActionH, action, true, true);
            return y - ActionH - ActionGap;
        }

        // Commit plus a secondary action beside it (the Hz tool's Place / To angle pad).
        internal float PrimaryRow(float y, string primary, Action onPrimary, string secondary, Action onSecondary)
        {
            float w = (W - Pad * 2f - Gap) * 0.5f;
            Cell(primary, Pad, y, w, ActionH, onPrimary, true, true);
            Cell(secondary, Pad + w + Gap, y, w, ActionH, onSecondary, true);
            return y - ActionH - ActionGap;
        }

        /* Pictograms no font carries (SapphireSymbols stops at geometric shapes): drawn as SVGs on
           a 24x24 artboard in Resources/Icons, exported to 48px PNGs by tools/export-icons.sh and
           embedded in the DLL, tinted here. One texture per icon, loaded on first use and kept
           across scene loads. */
        private static readonly Dictionary<string, Sprite> _icons = new Dictionary<string, Sprite>();
        // Unity 6 added ReadOnlySpan overloads; net48's mscorlib has no Span, so a direct call
        // fails to bind (CS7069). The byte[] overload, by exact signature.
        private static readonly System.Reflection.MethodInfo _loadImage = typeof(ImageConversion).GetMethod(
            "LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });

        internal static Sprite IconSprite(string name)
        {
            Sprite sp;
            if (_icons.TryGetValue(name, out sp) && sp != null) return sp;
            sp = null;
            try
            {
                using (var s = typeof(PanelKit).Assembly.GetManifestResourceStream("Sapphire.Resources.Icons." + name + ".png"))
                {
                    if (s == null) { SapphireLog.Log("Icon missing from the DLL: " + name); return null; }
                    var bytes = new byte[s.Length];
                    s.Read(bytes, 0, bytes.Length);
                    // Mipmapped + trilinear: the 48px source is shown at 24-48px depending on the screen.
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true)
                    { filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
                    _loadImage.Invoke(null, new object[] { tex, bytes, false });
                    /* The PNG is used as an alpha mask. Exporters write black under transparent
                       pixels, which filtering and the mips would blend in as a dark fringe. */
                    var px = tex.GetPixels32();
                    for (int i = 0; i < px.Length; i++) { px[i].r = 255; px[i].g = 255; px[i].b = 255; }
                    tex.SetPixels32(px);
                    tex.Apply(true, true);
                    sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                    sp.hideFlags = HideFlags.DontUnloadUnusedAsset;
                }
            }
            catch (Exception e) { SapphireLog.Log("Icon " + name + " failed: " + e.Message); }
            _icons[name] = sp;
            return sp;
        }

        // A baked icon centred in `parent`; `size` is the 24-unit design box the icon was drawn in.
        internal static Image Icon(GameObject parent, string name, Color color, float size = 24f)
        {
            var g = new GameObject("Icon", typeof(RectTransform));
            g.transform.SetParent(parent.transform, false);
            var rt = (RectTransform)g.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(size, size);
            var img = g.AddComponent<Image>();
            img.sprite = IconSprite(name);
            img.enabled = img.sprite != null;   // a null sprite draws a white square
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        internal static void DrawPadlock(GameObject cell, bool locked) =>
            Icon(cell, locked ? "lock_closed" : "lock_open", Theme.Text);

        /* A title-bar button in the settings menu's style: nothing at rest but the glyph or icon,
           a wash on hover (red under a close ×). Full header height and butted against its
           neighbours, so a row of them reads as one strip rather than a crowd of boxed tiles.
           `right` is the gap from the header's right edge; neighbours step by HeadBtnW. Returns
           the wash, which a toggle lights through HeadBtnRest. */
        internal const float HeadBtnW = 26f;

        internal static RoundedRectGraphic HeadBtn(GameObject head, float right, string glyph, string icon,
                                                   string tip, Action onClick, bool close = false)
        {
            var go = new GameObject("HeadBtn", typeof(RectTransform));
            go.transform.SetParent(head.transform, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = new Vector2(1f, 0f); r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(1f, 0.5f);
            r.anchoredPosition = new Vector2(-right, 0f);
            // 2px clear of the header's top and bottom, so the wash sits inside its rounded corner.
            r.sizeDelta = new Vector2(HeadBtnW, -4f);
            var wash = go.AddComponent<RoundedRectGraphic>();
            wash.Radius = 5f;
            wash.color = Color.clear;
            wash.raycastTarget = true;
            Graphic fg;
            if (icon != null) fg = Icon(go, icon, Theme.Text);
            else
            {
                var lGo = new GameObject("L", typeof(RectTransform));
                lGo.transform.SetParent(go.transform, false);
                var lr = (RectTransform)lGo.transform;
                lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
                lr.offsetMin = lr.offsetMax = Vector2.zero;
                fg = UIBuilder.Tmp(lGo, glyph, close ? 16f : 14f, TextAnchor.MiddleCenter, Theme.Text);
            }
            fg.raycastTarget = false;
            go.AddComponent<HeadHover>().Init(wash, fg, close ? Theme.CloseHover : new Color(1f, 1f, 1f, 0.1f));
            ClickHandler.Attach(go, onClick);
            HoverTip.Attach(go, tip);
            return wash;
        }

        internal static void HeadBtnRest(RoundedRectGraphic wash, Color rest)
        {
            if (wash == null) return;
            wash.color = rest;
            var h = wash.GetComponent<HeadHover>();
            if (h != null) h.Rest = rest;
        }

        private sealed class HeadHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private Graphic _wash, _fg;
            private Color _hot;
            internal Color Rest = Color.clear;
            internal void Init(Graphic wash, Graphic fg, Color hot) { _wash = wash; _fg = fg; _hot = hot; }
            public void OnPointerEnter(PointerEventData e) { _wash.color = _hot; _fg.color = Color.white; }
            public void OnPointerExit(PointerEventData e) { _wash.color = Rest; _fg.color = Theme.Text; }
        }

        internal static Color Tint(bool on) => on
            ? new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.45f)
            : new Color(1f, 1f, 1f, 0.05f);

        // ── level helpers shared by the tool panels ──────────────────────────

        internal static int LevelLen()
        {
            try { return ADOBase.lm.floorAngles.Length; } catch { return 0; }
        }

        internal static int ResolveTile(int v) => v < 0 ? LevelLen() : v; // -1 = end of level

        internal static bool SelectionRange(out int min, out int max)
        {
            min = int.MaxValue; max = int.MinValue;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null || ed.selectedFloors == null) return false;
            foreach (var f in ed.selectedFloors)
            {
                if (f == null) continue;
                if (f.seqID < min) min = f.seqID;
                if (f.seqID > max) max = f.seqID;
            }
            return min != int.MaxValue;
        }

        // ── shared row builders (all return the next y) ──────────────────────

        internal float LblW = 104f;

        internal float FieldRow(float y, string label, string value, Action<string> commit)
        {
            Label(label, Pad, y, LblW, RowH, Theme.TextMuted);
            InputField(Pad + LblW + 4f, y, W - Pad * 2f - LblW - 4f, value, commit);
            return y - (RowH + Gap);
        }

        internal float FloatRow(float y, string label, float value, Action<float> set, string fmt = "0.###")
            => NumRow(y, label, value.ToString(fmt), v => { float f; if (ExprEval.TryParseFloat(v, out f)) set(f); }, false);

        internal float IntRow(float y, string label, int value, Action<int> set)
            => NumRow(y, label, value.ToString(), v => { int n; if (ExprEval.TryParseInt(v, out n)) set(n); }, true);

        // FieldRow whose label scrubs the number (drag) — see ScrubLabel.
        private float NumRow(float y, string label, string value, Action<string> commit, bool isInt)
        {
            var l = Label(label, Pad, y, LblW, RowH, Theme.TextMuted);
            var f = InputField(Pad + LblW + 4f, y, W - Pad * 2f - LblW - 4f, value, commit);
            ScrubLabel.Attach(l.gameObject, f.GetComponent<TMP_InputField>(), isInt);
            return y - (RowH + Gap);
        }

        // [label] [a] [b] — two int fields
        internal float PairRow(float y, string label, Func<int> getA, Func<int> getB, Action<int, int> set)
        {
            Label(label, Pad, y, LblW, RowH, Theme.TextMuted);
            float x = Pad + LblW + 4f;
            const float fw = 56f;
            InputField(x, y, fw, getA().ToString(), v => { int n; if (ExprEval.TryParseInt(v, out n)) set(n, getB()); });
            InputField(x + fw + Gap, y, fw, getB().ToString(), v => { int n; if (ExprEval.TryParseInt(v, out n)) set(getA(), n); });
            return y - (RowH + Gap);
        }

        // [label] [a] [b] — two float fields, no toggle
        internal float FloatPairRow(float y, string label, Func<float> getA, Func<float> getB, Action<float, float> set)
        {
            Label(label, Pad, y, LblW, RowH, Theme.TextMuted);
            float x = Pad + LblW + 4f;
            float fw = (W - Pad * 2f - LblW - 4f - Gap) * 0.5f;
            InputField(x, y, fw, getA().ToString("0.###"), v => { float f; if (ExprEval.TryParseFloat(v, out f)) set(f, getB()); });
            InputField(x + fw + Gap, y, fw, getB().ToString("0.###"), v => { float f; if (ExprEval.TryParseFloat(v, out f)) set(getA(), f); });
            return y - (RowH + Gap);
        }

        // [on-toggle label] [min] [max] — a disableable random range / from-to pair
        internal float RandRow(float y, string label, Func<bool> getOn, Action<bool> setOn,
            Func<float> getA, Func<float> getB, Action<float, float> set)
        {
            RoundedRectGraphic bgRef = null;
            bgRef = Cell(label, Pad, y, LblW, RowH, () =>
            {
                setOn(!getOn());
                if (bgRef != null) bgRef.color = Tint(getOn());
            }, false, false, TextAnchor.MiddleLeft);
            bgRef.color = Tint(getOn());
            float x = Pad + LblW + 4f;
            float fw = (W - Pad * 2f - LblW - 4f - Gap) * 0.5f;
            InputField(x, y, fw, getA().ToString("0.###"), v => { float f; if (ExprEval.TryParseFloat(v, out f)) set(f, getB()); });
            InputField(x + fw + Gap, y, fw, getB().ToString("0.###"), v => { float f; if (ExprEval.TryParseFloat(v, out f)) set(getA(), f); });
            return y - (RowH + Gap);
        }

        // [on-toggle label] [value]
        internal float ToggleFieldRow(float y, string label, Func<bool> getOn, Action<bool> setOn,
            Func<float> get, Action<float> set)
        {
            RoundedRectGraphic bgRef = null;
            bgRef = Cell(label, Pad, y, LblW, RowH, () =>
            {
                setOn(!getOn());
                if (bgRef != null) bgRef.color = Tint(getOn());
            }, false, false, TextAnchor.MiddleLeft);
            bgRef.color = Tint(getOn());
            InputField(Pad + LblW + 4f, y, W - Pad * 2f - LblW - 4f, get().ToString("0.###"),
                v => { float f; if (ExprEval.TryParseFloat(v, out f)) set(f); });
            return y - (RowH + Gap);
        }

        // full-width toggle cell
        internal float ToggleRow(float y, string label, bool value, Action<bool> set)
        {
            RoundedRectGraphic bgRef = null;
            bool cur = value;
            bgRef = Cell(label, Pad, y, W - Pad * 2f, RowH, () =>
            {
                cur = !cur;
                set(cur);
                if (bgRef != null) bgRef.color = Tint(cur);
            }, false, false, TextAnchor.MiddleLeft);
            bgRef.color = Tint(cur);
            return y - (RowH + Gap);
        }

        // [label] [current ▾] [extra] — one EditorDropdown pick; for lists too long for SegRow.
        internal float DropRow(float y, string label, IList<string> options, int cur, Action<int> set,
            string extraText = null, Action extra = null)
        {
            Label(label, Pad, y, LblW, RowH, Theme.TextMuted);
            float x = Pad + LblW + 4f, w = W - Pad - x;
            if (extra != null) { w -= RowH + Gap; Cell(extraText, x + w + Gap, y, RowH, RowH, extra, true); }
            cur = Mathf.Clamp(cur, 0, options.Count - 1);
            RoundedRectGraphic bg = null;
            bg = Cell(options[cur] + "  ▾", x, y, w, RowH,
                () => EditorDropdown.Open((RectTransform)bg.transform, options, cur, set), false, false, TextAnchor.MiddleLeft);
            return y - (RowH + Gap);
        }

        // [label] [opt0|opt1|…] — exclusive choice cells
        internal float SegRow(float y, string label, string[] options, Func<int> get, Action<int> set)
        {
            Label(label, Pad, y, LblW, RowH, Theme.TextMuted);
            float x = Pad + LblW + 4f;
            float w = (W - Pad * 2f - LblW - 4f - Gap * (options.Length - 1)) / options.Length;
            var cells = new RoundedRectGraphic[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                int idx = i;
                cells[i] = Cell(options[i], x, y, w, RowH, () =>
                {
                    set(idx);
                    for (int k = 0; k < cells.Length; k++) if (cells[k] != null) cells[k].color = Tint(get() == k);
                }, false);
                cells[i].color = Tint(get() == i);
                x += w + Gap;
            }
            return y - (RowH + Gap);
        }

        // [Tiles] [from] [to] [Sel] [All] — tile range with selection/whole-level fills
        internal float RangeRow(float y, Func<int> getA, Func<int> getB, Action<int, int> set,
            Action refresh, Action<string> status)
        {
            Label(Loc.T("Tiles"), Pad, y, 40f, RowH, Theme.TextMuted);
            float x = Pad + 44f;
            const float fw = 56f;
            InputField(x, y, fw, Mathf.Clamp(ResolveTile(getA()), 0, LevelLen()).ToString(), v =>
            { int n; if (ExprEval.TryParseInt(v, out n)) set(Math.Max(0, n), getB()); });
            x += fw + Gap;
            InputField(x, y, fw, Mathf.Clamp(ResolveTile(getB()), 0, LevelLen()).ToString(), v =>
            { int n; if (ExprEval.TryParseInt(v, out n)) set(getA(), Math.Max(0, n)); });
            x += fw + Gap;
            Cell(Loc.T("Sel"), x, y, 42f, RowH, () =>
            {
                if (SelectionRange(out int min, out int max)) { set(min, max); refresh(); }
                else status(Loc.T("Nothing selected"));
            }, true);
            x += 42f + Gap;
            Cell(Loc.T("All"), x, y, 42f, RowH, () => { set(0, -1); refresh(); }, true);
            return y - (RowH + Gap);
        }

        // [Ease] [name] — opens the shared curve-grid picker
        internal float EaseRow(float y, Func<DG.Tweening.Ease> get, Action<DG.Tweening.Ease> set, string label = null)
        {
            Label(label ?? Loc.T("Ease"), Pad, y, LblW, RowH, Theme.TextMuted);
            float x = Pad + LblW + 4f;
            float w = W - Pad * 2f - LblW - 4f;
            RoundedRectGraphic nameBg = null;
            TextMeshProUGUI nameTmp = null;
            nameBg = Cell(get().ToString(), x, y, w, RowH, () =>
            {
                Vector2 pos = nameBg != null ? (Vector2)nameBg.transform.position : (Vector2)Input.mousePosition;
                EditorEasePicker.Open(Loc.T("Ease"), get(), pos, e =>
                {
                    set(e);
                    if (nameTmp != null) nameTmp.text = e.ToString();
                });
            }, true);
            nameTmp = nameBg.GetComponentInChildren<TextMeshProUGUI>();
            return y - (RowH + Gap);
        }

        private void EnsureCanvas()
        {
            if (CanvasGo != null) return;
            CanvasGo = new GameObject(_canvasName, typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(CanvasGo);
            _canvas = CanvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = _sortingOrder;
            var scaler = CanvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            _raycaster = CanvasGo.AddComponent<GraphicRaycaster>();
            if (Focusable && !_focusReg.Contains(this)) { _focusReg.Add(this); ReRankFocus(); }
        }
    }

    /* Starts a tear; PanelKit.TickTear carries it from there. The button cannot own the whole
       gesture: tearing shrinks the roster, the pooled button that lost its slot is deactivated,
       and a deactivated GameObject stops receiving OnDrag. */
    internal class RailTabDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        internal int Slot, Side;
        private bool _armed;

        public void OnBeginDrag(PointerEventData e) { _armed = true; }

        public void OnDrag(PointerEventData e)
        {
            if (!_armed) return;
            if ((e.position - e.pressPosition).sqrMagnitude < 36f) return;   // 6px slop
            _armed = false;
            PanelKit.BeginTear(Side, Slot);
        }

        public void OnEndDrag(PointerEventData e) { _armed = false; }
    }

    /* Drag handle for the dock dividers. Reports the pointer in DockRoot's top-left space
       (the same space the dock layout uses) back to PanelKit, which resizes the shared sidebar
       width (inner-edge divider) or retimes a stacked pair's height split (between-panel divider). */
    internal class DockDivider : MonoBehaviour, IDragHandler, IBeginDragHandler, IEndDragHandler,
        IPointerEnterHandler, IPointerExitHandler
    {
        private int _side, _index;
        private bool _width;
        private Canvas _canvas;

        internal void Set(int side, int index, bool width) { _side = side; _index = index; _width = width; }

        private void Awake() { _canvas = GetComponentInParent<Canvas>(); }

        // Docked panels hide their own edge handles, so this is their only resize: same cursor.
        private int Kind => _width ? ResizeCursor.Horizontal : ResizeCursor.Vertical;
        public void OnPointerEnter(PointerEventData e) => ResizeCursor.Enter(this, Kind);
        public void OnPointerExit(PointerEventData e) => ResizeCursor.Exit(this);
        private void Update() => ResizeCursor.Tick(this, Kind);
        private void OnDisable() => ResizeCursor.Drop(this);

        public void OnBeginDrag(PointerEventData e) { PanelKit.DockDragActive = true; ResizeCursor.Begin(this); }
        public void OnEndDrag(PointerEventData e) { PanelKit.DockDragActive = false; ResizeCursor.End(this); }

        public void OnDrag(PointerEventData e)
        {
            var parent = transform.parent as RectTransform;
            if (parent == null) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                parent, e.position, _canvas != null ? _canvas.worldCamera : null, out Vector2 local);
            PanelKit.OnDockDivider(_side, _index, _width, local);
        }
    }
}
