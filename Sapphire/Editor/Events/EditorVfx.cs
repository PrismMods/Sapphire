using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* The stock effects' own window, a tab on the RIGHT rail by default. Hovering an effect plays
       it (StockPreview); a click loads it into the Inspector buffer (the Presets path), so a
       right-click stamps it on each tile, and lists its events below it the way the event panel
       does: a click opens one event's settings page (↑ / Esc back, ▲ ▼ to the next). The pages edit
       scratch copies: every edit is saved as that effect's defaults (StockPresets.Save), for the
       preview and each stamp, until Reset to stock. The whole-chart 200% switch writes its one event
       directly. */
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
        private static ADOFAI.LevelEvent _detail;                // the one whose settings page is open
        private static float _listScroll;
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
            if (K.DockSide == 0 && Input.GetKeyDown(KeyCode.Escape)) { if (_detail != null) Up(); else Close(); return; }
            K.TickScroll();
            StockPreview.Tick();
        }

        internal static void Dispose()
        {
            StockPreview.Dispose();
            K.Dispose();
            _status = null; _sig = long.MinValue; _open = false; _loaded = null; _editing = null; _edit = null; _detail = null;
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
            if (_detail != null && _edit != null && _edit.Contains(_detail))
            {
                y = DetailPage(y, w);
                K.SetHeight(y);
                return;
            }
            _detail = null;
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
                if (sp == _editing && _edit != null) y = EventList(y, w);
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
            _detail = null;
            // an effect of one event shows its settings straight away, as a tile of one does
            var evs = Editable();
            if (evs.Count == 1) OpenDetail(evs[0]);
            _sig = long.MinValue;
        }

        private static List<ADOFAI.LevelEvent> Editable() =>
            _edit == null ? new List<ADOFAI.LevelEvent>() : _edit.FindAll(e => e != null && EditorEventPanel.InfoOf(e) != null);

        private static void OpenDetail(ADOFAI.LevelEvent e)
        {
            if (_detail == null) _listScroll = K.Scroll;
            _detail = e;
            K.Scroll = 0f;
            _sig = long.MinValue;
        }

        private static void Up()
        {
            _detail = null;
            K.Scroll = _listScroll;
            _sig = long.MinValue;
        }

        private static float EventList(float y, float w)
        {
            var parent = (RectTransform)K.RowParent;
            foreach (var e in Editable())
            {
                var ev = e;
                EditorEventPanel.HeaderCell(parent, EditorEventPanel.EventTitle(e), EditorEventPanel.Preview(e), Pad + 12f, y, w - 12f,
                    false, EditorEventSelector.TypeIcon((int)e.eventType), () => OpenDetail(ev), null);
                y -= RowH + Gap;
            }
            return ResetRow(y, w) - Gap;
        }

        // The event panel's settings page: path bar, "2 / 5" ▲ ▼, the event's header, its fields.
        private static float DetailPage(float y, float w)
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            var parent = (RectTransform)K.RowParent;
            var list = Editable();
            int at = list.IndexOf(_detail);
            FileBrowserKit.PathBar(parent, Pad, y, w, true, false, true, Up, () => { }, Up,
                Loc.T(_editing.Name) + " › " + EditorEventPanel.EventTitle(_detail), null, Loc.T("Up one level") + " (Esc)");
            y -= RowH + Gap;
            if (list.Count > 1)
            {
                const float numW = 48f, stepW = 26f;
                EventRows.Label(parent, (at + 1) + " / " + list.Count, Pad, y, numW, RowH, Theme.TextMuted);
                EventRows.Cell(parent, "▲", Pad + numW, y, stepW, RowH, () => { if (at > 0) OpenDetail(list[at - 1]); }, at > 0);
                EventRows.Cell(parent, "▼", Pad + numW + stepW + Gap, y, stepW, RowH,
                    () => { if (at < list.Count - 1) OpenDetail(list[at + 1]); }, at < list.Count - 1);
                y -= RowH + Gap;
            }
            var head = EditorEventPanel.HeaderCell(parent, EditorEventPanel.EventTitle(_detail), EditorEventPanel.Preview(_detail), Pad, y, w,
                false, EditorEventSelector.TypeIcon((int)_detail.eventType), () => { }, null);
            head.color = EditorEventPanel.SelTint;
            y -= RowH + Gap;
            _ctx.Content = parent;
            _ctx.PanelW = K.W;
            y = EventRows.Render(_ctx, ed, EditorEventPanel.InfoOf(_detail), _detail, y) - Gap;
            return ResetRow(y, w) - Gap;
        }

        private static float ResetRow(float y, float w)
        {
            if (StockPresets.EditOf(_editing) == null) return y;
            var sp = _editing;
            K.Cell(Loc.T("Reset to stock"), Pad, y, w, RowH, () =>
            {
                int at = Editable().IndexOf(_detail);
                StockPresets.Reset(sp);
                if (_editing == sp)
                {
                    _edit = StockPresets.Events(sp);
                    var evs = Editable();
                    _detail = _detail != null && at >= 0 && at < evs.Count ? evs[at] : null;   // the page stays on the same event
                }
                _sig = long.MinValue;
            }, true);
            return y - RowH - Gap;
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
