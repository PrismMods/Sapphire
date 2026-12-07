using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* The stock effects' own window, a tab on the RIGHT rail by default. Hovering an effect plays
       it (StockPreview); a click loads it into the Inspector buffer (the Presets path), so a
       right-click stamps it on each tile, and opens its events below it as editable rows on scratch
       copies: every edit is saved as that effect's defaults (StockPresets.Save), for the preview and
       each stamp, until Reset to stock. The whole-chart 200% switch writes its one event directly. */
    internal static class EditorVfx
    {
        private static readonly PanelKit K = new PanelKit("SapphireVfx", 907, PanelKit.PaletteW, focusable: true);
        private const float Pad = PanelKit.Pad, RowH = PanelKit.RowH, Gap = PanelKit.Gap;
        internal const string BrightTag = "sapBright";

        private static bool _open;
        private static long _sig = long.MinValue;
        private static string _loaded;          // stock name in the buffer; cleared when the buffer moves on
        private static int _loadedVersion = -1;
        private static bool _bright;
        private static string _lastError;
        private static TextMeshProUGUI _status;
        private static StockPresets.Stock _editing;             // the effect open for editing
        private static List<ADOFAI.LevelEvent> _edit;            // its scratch events
        private static readonly EventRows.Ctx _ctx = new EventRows.Ctx
        {
            Scratch = true,   // stock events aren't in the chart: no undo step per edit
            MarkDirty = () => { if (_editing != null && _edit != null) StockPresets.Save(_editing, _edit); _sig = long.MinValue; },
        };

        internal static bool IsOpen => _open;
        internal static PanelKit Kit => K;
        internal static void SetOpen(bool v) { if (v != _open) { _open = v; _sig = long.MinValue; } }
        internal static void Close() => SetOpen(false);
        internal static bool TabAvailable()
        {
            if (MainClass.Settings == null || !MainClass.EditorSuiteOn) return false;
            try { var ed = scnEditor.instance; return ed != null && !ed.playMode; } catch { return false; }
        }

        internal static void Tick()
        {
            try { TickInner(); }
            catch (Exception e)
            {
                string m = e.GetType().Name + ": " + e.Message;
                if (m != _lastError) { _lastError = m; SapphireLog.Log("Vfx: " + e); }
            }
        }

        private static void TickInner()
        {
            if (!_open || !TabAvailable()) { if (StockPreview.Playing) StockPreview.Stop(); K.Show(false); return; }
            var ed = scnEditor.instance;
            if (_loaded != null && EditorToolbar.InspectorVersion != _loadedVersion) _loaded = null;
            _bright = FindBright(ed) != null;
            long sig = 17;
            sig = sig * 31 + Mathf.RoundToInt(K.W);
            sig = sig * 31 + (_loaded != null ? _loaded.GetHashCode() : 0);
            sig = sig * 31 + (_bright ? 1 : 0);
            if (K.SyncWidth()) _sig = long.MinValue;
            if (!K.Built || sig != _sig) { _sig = sig; Build(); }
            K.Show(true);
            if (K.DockSide == 0 && Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
            K.TickScroll();
            StockPreview.Tick();
        }

        internal static void Dispose()
        {
            StockPreview.Dispose();
            K.Dispose();
            _status = null; _sig = long.MinValue; _open = false; _loaded = null; _editing = null; _edit = null;
        }

        private static void Build()
        {
            StockPreview.Stop();   // the hovered cell is about to go without a pointer-exit
            K.LblW = PanelKit.PaletteLblW;
            K.Scrollable = true;
            K.DefaultH = PanelKit.PaletteDefaultH;
            K.Rebuild(Loc.T("VFX"), Close, new Vector2(900f, -120f));
            ResizeHandle.AttachAll((RectTransform)K.PanelGo.transform, true, PanelKit.PaletteMinW, PanelKit.PaletteMinH);
            K.OnDragEnd = () => K.SnapDockOnDragEnd();

            float y = -34f, w = K.W - Pad * 2f;
            y = K.ToggleRow(y, Loc.T("Whole chart at 200% opacity"), _bright, v => ToggleBright());
            string group = null;
            foreach (var sp in StockPresets.All)
            {
                if (sp.Group != group)
                {
                    group = sp.Group;
                    y -= Gap;
                    K.Label(Loc.T(group), Pad, y, w, 18f, Theme.TextMuted);
                    y -= 18f + Gap;
                }
                var s = sp;
                var cell = K.Cell((sp == _editing ? "▾ " : "") + Loc.T(sp.Name), Pad, y, w, RowH, () => Click(s), true,
                    sp.Name == _loaded, TextAnchor.MiddleLeft);
                HoverTip.Attach(cell.gameObject, Loc.T(sp.Description));
                var hover = cell.gameObject.AddComponent<HoverHandler>();
                hover.OnEnter = () => StockPreview.Hover(s);
                hover.OnExit = () => StockPreview.Unhover(s);
                y -= RowH + Gap;
                if (sp == _editing && _edit != null) y = EditRows(y, w);
            }
            _status = K.Status(Loc.T("Hover an effect to preview it; click it to edit its values, then right-click tiles to stamp it."), y);
            y -= 30f;
            K.SetHeight(y);
        }

        private static void Click(StockPresets.Stock sp)
        {
            Load(sp);
            bool open = _editing != sp;
            _editing = open ? sp : null;
            _edit = open ? StockPresets.Events(sp) : null;
            _sig = long.MinValue;
        }

        private static float EditRows(float y, float w)
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            _ctx.Content = (RectTransform)K.RowParent;
            _ctx.PanelW = K.W;
            bool first = true;
            foreach (var e in _edit)
            {
                var info = e != null ? EditorEventPanel.InfoOf(e) : null;
                if (info == null) continue;
                // A rule and an accent title per event: a muted title read as one more field label.
                if (!first) { y -= Gap; Rule(y, w); y -= 1f + Gap * 2f; }
                first = false;
                K.Label("<b>" + EditorEventPanel.EventTitle(e) + "</b>", Pad, y, w, 18f, Theme.Accent, 13f);
                y -= 18f + Gap;
                y = EventRows.Render(_ctx, ed, info, e, y) - Gap;
            }
            if (StockPresets.EditOf(_editing) != null)
            {
                var sp = _editing;
                K.Cell(Loc.T("Reset to stock"), Pad, y, w, RowH, () =>
                {
                    StockPresets.Reset(sp);
                    if (_editing == sp) _edit = StockPresets.Events(sp);
                    _sig = long.MinValue;
                }, true);
                y -= RowH + Gap;
            }
            return y - Gap;
        }

        private static void Rule(float y, float w)
        {
            var go = new GameObject("Rule", typeof(RectTransform));
            go.transform.SetParent(K.RowParent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(Pad, y);
            rt.sizeDelta = new Vector2(w, 1f);
            var img = go.AddComponent<UnityEngine.UI.Image>();
            img.color = new Color(1f, 1f, 1f, 0.16f);
            img.raycastTarget = false;
        }

        private static void Load(StockPresets.Stock sp)
        {
            List<ADOFAI.LevelEvent> evs = null;
            try { evs = StockPresets.Events(sp); }
            catch (Exception ex) { SapphireLog.Log("Vfx: stock " + sp.Name + " failed: " + ex.Message); }
            if (evs == null || evs.Count == 0) return;
            // Each stamp rebuilds the effect onto that tile's own camera and track state.
            EditorToolbar.LoadInspectorBuffer(evs, (ed, seq) =>
            {
                var l = StockPresets.Events(sp);
                StockRelative.Apply(ed, seq, l);
                return l;
            });
            EditorToolbar.ArmInspector();
            _loaded = sp.Name;
            _loadedVersion = EditorToolbar.InspectorVersion;
            try { scnEditor.instance.ShowNotification(Loc.T("Loaded") + " · " + Loc.T(sp.Name) + " — " + Loc.T("right-click tiles to stamp"), null, 1.6f); }
            catch { }
        }

        private static ADOFAI.LevelEvent FindBright(scnEditor ed)
        {
            try
            {
                foreach (var e in ed.events)
                {
                    if (e == null || e.floor != 0 || e.eventType != ADOFAI.LevelEventType.MoveTrack) continue;
                    var d = e.Data();
                    object t;
                    if (d != null && d.TryGetValue("eventTag", out t) && (t as string) == BrightTag) return e;
                }
            }
            catch { }
            return null;
        }

        private static void ToggleBright()
        {
            var ed = scnEditor.instance;
            if (ed == null) return;
            using (new SaveStateScope(ed))
            {
                var old = FindBright(ed);
                if (old != null) ed.events.Remove(old);
                else ed.events.Add(StockPresets.WholeChartBright(BrightTag));
                try { ed.ApplyEventsToFloors(); } catch { }
                try { ed.RemakePath(true, true); } catch { }
            }
            _sig = long.MinValue;
        }
    }
}
