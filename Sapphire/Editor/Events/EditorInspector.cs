using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sapphire
{
    /* Sapphire replacement for the event inspector's tab column ("arrow soup"): one icon
       cell per InspectorTab, borders tinted with the timeline's category palette, clicks
       proxied to the game's own tabs (which fade out underneath, keeping their logic and
       shortcuts), plus a ‹ n/m › pill for tabs that cycle several events of one type.
       The rail tracks the game column's screen rect every frame, so it rides the
       inspector's slide tween — and follows any "paneltabs" layout override for free. */
    internal static class EditorInspector
    {
        private static GameObject _canvasGo;
        private static RectTransform _canvasRect;
        private static GameObject _railGo;
        private static RectTransform _railRect;
        private static CanvasGroup _fadedTabs;
        private static Canvas _gameCanvas;
        private static int _sig;
        private static int _cooldown;
        private static int _selected = -2;
        private static readonly List<RoundedRectGraphic> _cellBgs = new List<RoundedRectGraphic>();
        private static readonly List<Color> _cellColors = new List<Color>();
        private static readonly List<ADOFAI.InspectorTab> _tabs = new List<ADOFAI.InspectorTab>();
        private static GameObject _cycleGo;
        private static RectTransform _cycleRect;
        private static TextMeshProUGUI _cycleLabel;
        private static CycleButtons _cycleTarget;
        private static readonly Vector3[] _corners = new Vector3[4];

        private const float Cell = 34f, Gap = 6f, Pad = 7f;

        internal static void Tick()
        {
            // the native event inspector replaces the whole tab column — the icon rail
            // (grid preview of event types) is redundant beside its tree view
            try
            {
                var ns = MainClass.Settings;
                if (ns != null && ns.EditorNativeInspector && MainClass.EditorSuiteOn)
                {
                    HideRail();
                    RestoreTabs();
                    return;
                }
            }
            catch { }

            var s = MainClass.Settings;
            bool enabled = s != null && MainClass.EditorSuiteOn && s.EditorEventInspector;
            scnEditor ed = null;
            bool inEd = false;
            try
            {
                ed = scnEditor.instance;
                inEd = ed != null && !ed.playMode;
            }
            catch { }
            if (!inEd || !enabled)
            {
                HideRail();
                // Keep the game column faded through play-testing (restore→flash→refade);
                // restore only when leaving the editor or turning the toggle off.
                if (ed == null || !enabled) RestoreTabs();
                return;
            }

            ADOFAI.InspectorPanel panel = null;
            RectTransform tabsRt = null;
            try
            {
                panel = ed.levelEventsPanel;
                if (panel != null) tabsRt = panel.tabs;
            }
            catch { }
            if (tabsRt == null) { HideRail(); RestoreTabs(); return; }

            // Unthrottled like the other chrome fades: no flash when the game re-shows it.
            FadeTabs(tabsRt.gameObject);

            /* The rail lives with the TAB COLUMN, not the panel: clicking the selected
               tab collapses the panel (ShowInspector(false, force) → permaHideInspector,
               which then suppresses every auto-open), and the game's way back is clicking
               a tab again. Gating the rail on showInspector removed that way back — the
               "event menu never reappears" bug. */
            bool show = false;
            try { show = tabsRt.gameObject.activeInHierarchy; } catch { }
            if (!show) { HideRail(); return; }

            // No events on the tile → the game's (empty) column blinks in and out; showing an
            // empty rail just flickers along with it. Nothing to list = nothing to show.
            int tabCount = 0;
            try
            {
                for (int i = 0; i < tabsRt.childCount; i++)
                {
                    var c = tabsRt.GetChild(i);
                    if (c.gameObject.activeSelf && c.GetComponent<ADOFAI.InspectorTab>() != null) tabCount++;
                }
            }
            catch { }
            if (tabCount == 0) { HideRail(); return; }

            if (_canvasGo == null) BuildCanvas();
            if (!_canvasGo.activeSelf) _canvasGo.SetActive(true);

            if (--_cooldown <= 0)
            {
                _cooldown = 10;
                SyncStructure(tabsRt);
                if (_tabs.Count == 0) { HideRail(); return; }
                SyncSelection(panel);
            }
            if (_railGo != null && _railGo.activeSelf) TrackPosition(tabsRt);
        }

        internal static void Dispose()
        {
            RestoreTabs();
            if (_canvasGo != null) UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null; _canvasRect = null; _railGo = null; _railRect = null;
            _cycleGo = null; _cycleRect = null; _cycleLabel = null; _cycleTarget = null;
            _gameCanvas = null; _cellBgs.Clear(); _cellColors.Clear(); _tabs.Clear();
            _sig = 0; _selected = -2; _cooldown = 0;
        }

        private static void HideRail()
        {
            if (_canvasGo != null && _canvasGo.activeSelf) _canvasGo.SetActive(false);
        }

        // ── structure ───────────────────────────────────────────────────────

        private static void SyncStructure(RectTransform tabsRt)
        {
            _tabs.Clear();
            for (int i = 0; i < tabsRt.childCount; i++)
            {
                var c = tabsRt.GetChild(i);
                if (!c.gameObject.activeSelf) continue;
                var tab = c.GetComponent<ADOFAI.InspectorTab>();
                if (tab != null) _tabs.Add(tab);
            }
            // Tabs are pooled/retyped across floors, so the signature includes the event
            // type and icon sprite, not just instance ids.
            int sig = _tabs.Count;
            for (int i = 0; i < _tabs.Count; i++)
            {
                var t = _tabs[i];
                sig = sig * 31 + t.GetInstanceID();
                sig = sig * 31 + (int)t.levelEventType;
                var sp = t.icon != null ? t.icon.sprite : null;
                sig = sig * 31 + (sp != null ? sp.GetInstanceID() : 0);
            }
            if (sig == _sig && _railGo != null) return;
            _sig = sig;
            BuildRail(tabsRt);
        }

        private static void BuildRail(RectTransform tabsRt)
        {
            if (_railGo != null) UnityEngine.Object.Destroy(_railGo);
            _cellBgs.Clear();
            _cellColors.Clear();
            _selected = -2;
            _cycleGo = null; _cycleLabel = null; _cycleTarget = null;
            _instGo = null; _instRect = null; _instBgs.Clear(); _instSig = 0;
            try { _gameCanvas = tabsRt.GetComponentInParent<Canvas>()?.rootCanvas; } catch { _gameCanvas = null; }

            var tabs = new List<UI.EditorPanels.RailTab>();
            foreach (var tab in _tabs)
            {
                var cat = TabCategoryColor(tab.levelEventType);
                _cellColors.Add(cat);
                // The tab itself is the IPointerClickHandler (its Button's persistent onClick is
                // empty) — proxy the pointer click at the tab GameObject. Right-click parity: the
                // game deletes the tab's event on right click.
                var tabGo = tab.gameObject;
                tabs.Add(new UI.EditorPanels.RailTab
                {
                    Icon = tab.icon != null ? tab.icon.sprite : null,
                    Category = cat,
                    Pick = () => EditorChrome.ProxyClick(tabGo),
                    Hook = go => go.GetComponent<UI.ClickHandler>().OnRightClick =
                        () => EditorChrome.ProxyClick(tabGo, PointerEventData.InputButton.Right),
                });
            }
            var panels = UI.Theme.Panels;
            _railRect = panels.TabRail(_canvasGo.transform, tabs, _cellBgs);
            _railGo = _railRect.gameObject;
            _cycleLabel = panels.CyclePill(_railRect, () => Cycle(false), () => Cycle(true), out _cycleRect);
            _cycleGo = _cycleRect.gameObject;
            _cycleGo.SetActive(false);
        }

        private static void Cycle(bool next)
        {
            var cyc = _cycleTarget;
            if (cyc == null) return;
            var btn = next ? cyc.nextButton : cyc.prevButton;
            if (btn != null) EditorChrome.ProxyClick(btn.gameObject);
        }

        // ── selection + cycle pill ──────────────────────────────────────────

        private static void SyncSelection(ADOFAI.InspectorPanel panel)
        {
            // Collapsed panel = no filled cell (the rail is the drawer handle then);
            // clicking any cell proxies the tab, which force-reopens the panel.
            ADOFAI.InspectorTab sel = null;
            try { if (panel.showInspector) sel = panel.GetSelectedEventTab(); } catch { }
            int idx = sel != null ? _tabs.IndexOf(sel) : -1;
            if (idx != _selected)
            {
                _selected = idx;
                UI.Theme.Panels.PaintTabs(_cellBgs, _cellColors, idx);
            }

            // Several events of one type on the tile: numbered chips hang off the selected
            // tab for DIRECT selection (cycling one-by-one is slow) — the game's public
            // InspectorPanel.ShowPanel(type, index) jumps straight to instance i. The old
            // ‹ n/m › cycle pill stays as the fallback for absurd counts.
            CycleButtons cyc = null;
            try
            {
                if (idx >= 0 && sel.cycleButtons != null && sel.cycleButtons.gameObject.activeInHierarchy)
                    cyc = sel.cycleButtons;
            }
            catch { }
            _cycleTarget = cyc;

            int count = 0, cur = -1;
            if (cyc != null && sel != null)
            {
                try
                {
                    var evs = scnEditor.instance.GetSelectedFloorEvents(sel.levelEventType);
                    count = evs != null ? evs.Count : 0;
                }
                catch { }
                try { cur = sel.eventIndex; } catch { }
            }
            bool useChips = count >= 2 && count <= MaxChips;

            SyncInstanceChips(panel, useChips ? sel : null, count, cur, idx);

            if (_cycleGo == null) return;
            if (cyc == null || useChips)
            {
                if (_cycleGo.activeSelf) _cycleGo.SetActive(false);
                return;
            }
            if (!_cycleGo.activeSelf) _cycleGo.SetActive(true);
            _cycleRect.anchoredPosition = new Vector2(-6f, -Pad - idx * (Cell + Gap) - Cell * 0.5f);
            try
            {
                var txt = cyc.text != null ? cyc.text.text : null;
                if (!string.IsNullOrEmpty(txt) && _cycleLabel.text != txt) _cycleLabel.text = txt;
            }
            catch { }
        }

        // ── instance chips (direct pick among same-type events) ────────────
        private const int MaxChips = 12;
        private static GameObject _instGo;
        private static RectTransform _instRect;
        private static readonly List<RoundedRectGraphic> _instBgs = new List<RoundedRectGraphic>();
        private static int _instSig;

        private static void SyncInstanceChips(ADOFAI.InspectorPanel panel, ADOFAI.InspectorTab sel,
            int count, int cur, int idx)
        {
            if (sel == null)
            {
                if (_instGo != null && _instGo.activeSelf) _instGo.SetActive(false);
                return;
            }
            int sig = ((int)sel.levelEventType) * 1000 + count;
            foreach (var l in InstanceLabels(sel.levelEventType, count)) sig = sig * 31 + l.GetHashCode();
            if (sig != _instSig || _instGo == null) BuildInstanceChips(sel.levelEventType, count);
            _instSig = sig;
            if (!_instGo.activeSelf) _instGo.SetActive(true);
            _instRect.anchoredPosition = new Vector2(-6f, -Pad - idx * (Cell + Gap) - Cell * 0.5f);
            UI.Theme.Panels.PaintChips(_instBgs, cur);
        }

        // Filter events label their chips with the FILTER NAME instead of 1/2/3 —
        // "which of the four SetFilterAdvanced is Manga Flash" was unanswerable.
        private static List<string> InstanceLabels(ADOFAI.LevelEventType type, int count)
        {
            var labels = new List<string>();
            if (type == ADOFAI.LevelEventType.SetFilterAdvanced || type == ADOFAI.LevelEventType.SetFilter)
            {
                try
                {
                    var ed = scnEditor.instance;
                    var sel = ed.selectedFloors;
                    int seq = sel != null && sel.Count > 0 && sel[sel.Count - 1] != null
                        ? sel[sel.Count - 1].seqID : -1;
                    foreach (var e in ed.events)
                    {
                        if (e == null || e.floor != seq || e.eventType != type) continue;
                        string n = "";
                        var d = EditorEvents.EventData(e);
                        if (d != null && d.TryGetValue("filter", out var v) && v != null) n = v.ToString();
                        if (n.StartsWith("CameraFilterPack_")) n = n.Substring(17);
                        int us = n.IndexOf('_');
                        if (us > 0) n = n.Substring(us + 1).Replace('_', ' ');
                        labels.Add(string.IsNullOrEmpty(n) ? (labels.Count + 1).ToString() : n);
                    }
                }
                catch { }
            }
            while (labels.Count < count) labels.Add((labels.Count + 1).ToString());
            return labels;
        }

        private static void BuildInstanceChips(ADOFAI.LevelEventType type, int count)
        {
            if (_instGo != null) UnityEngine.Object.Destroy(_instGo);
            _instRect = UI.Theme.Panels.Chips(_railRect, InstanceLabels(type, count), n =>
            {
                try { EditorEventPanel.ShowPanel(scnEditor.instance, type, n); }
                catch (System.Exception ex) { SapphireLog.Log("Inspector: pick instance failed: " + ex.Message); }
            }, _instBgs);
            _instGo = _instRect.gameObject;
        }

        // ── helpers ─────────────────────────────────────────────────────────

        // Category tint for an event type, matching the timeline/dock palette. Favorites
        // is a UI shelf, never a real category.
        private static Color TabCategoryColor(ADOFAI.LevelEventType t)
        {
            try
            {
                ADOFAI.LevelEventInfo info;
                if (GCS.levelEventsInfo != null && GCS.levelEventsInfo.TryGetValue(t.ToString(), out info)
                    && info != null && info.categories != null)
                    foreach (var c in info.categories)
                        if (c != ADOFAI.LevelEventCategory.Favorites)
                            return EditorEvents.CategoryColor(c);
            }
            catch { }
            return new Color(1f, 1f, 1f, 0.35f);
        }

        // Pin the rail's top-right to the game tab column's top-right, converting through
        // whatever canvas/camera the game is using. Runs every frame: it's what makes the
        // rail ride the inspector's slide tween.
        private static void TrackPosition(RectTransform tabsRt)
        {
            try
            {
                tabsRt.GetWorldCorners(_corners);
                Camera cam = null;
                if (_gameCanvas != null && _gameCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
                    cam = _gameCanvas.worldCamera;
                Vector2 screen = RectTransformUtility.WorldToScreenPoint(cam, _corners[2]);
                Vector2 local;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screen, null, out local))
                    _railRect.anchoredPosition = local;
            }
            catch { }
        }

        private static void FadeTabs(GameObject tabsGo)
        {
            try
            {
                var cg = tabsGo.GetComponent<CanvasGroup>();
                if (cg == null) cg = tabsGo.AddComponent<CanvasGroup>();
                if (cg.alpha != 0f) { cg.alpha = 0f; cg.blocksRaycasts = false; } // interactable stays true
                _fadedTabs = cg;
            }
            catch { }
        }

        private static void RestoreTabs()
        {
            if (_fadedTabs == null) return;
            try { _fadedTabs.alpha = 1f; _fadedTabs.blocksRaycasts = true; _fadedTabs.interactable = true; }
            catch { }
            _fadedTabs = null;
        }

        private static void BuildCanvas()
        {
            _canvasGo = new GameObject("SapphireEventTabs", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 906;
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            _canvasGo.AddComponent<GraphicRaycaster>();
            _canvasRect = (RectTransform)_canvasGo.transform;
        }
    }
}
