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
        private static readonly PanelKit K = new PanelKit("SapphireVfx", 907, PanelKit.PaletteW, focusable: true) { EscCloses = true };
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
        private static string _search = "";
        private static float _listTop;
        private static TextMeshProUGUI _noMatch;

        /* One block of the list: a group heading, or an effect with its open event list. Search
           hides and restacks blocks in place, so typing never rebuilds the panel (a rebuild would
           take the field away mid-word). */
        private sealed class Block
        {
            internal Block Head;            // an effect's group heading; null for a heading
            internal string Hay;            // lower-case text a search must find every word in
            internal float Top, H;
            internal bool On = true;
            internal readonly List<RectTransform> Rts = new List<RectTransform>();
            internal readonly List<float> Ys = new List<float>();

            internal void Grab(Transform parent, int from)
            {
                for (int i = from; i < parent.childCount; i++)
                {
                    var r = parent.GetChild(i) as RectTransform;
                    if (r == null) continue;
                    Rts.Add(r); Ys.Add(r.anchoredPosition.y);
                }
            }

            internal void Place(bool on, float top)
            {
                for (int i = 0; i < Rts.Count; i++)
                {
                    var r = Rts[i];
                    if (r == null) continue;
                    if (r.gameObject.activeSelf != on) r.gameObject.SetActive(on);
                    if (on) r.anchoredPosition = new Vector2(r.anchoredPosition.x, Ys[i] + top - Top);
                }
            }
        }
        private static readonly List<Block> _blocks = new List<Block>();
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
            // Walks every event of a level without one, so not every frame.
            if (Time.frameCount % 15 == 0 || _sig == long.MinValue) _bright = FindBright(ed) != null;
            long sig = 17;
            sig = sig * 31 + Mathf.RoundToInt(K.W);
            sig = sig * 31 + (_loaded != null ? _loaded.GetHashCode() : 0);
            sig = sig * 31 + (_bright ? 1 : 0);
            if (K.SyncWidth()) _sig = long.MinValue;
            if (!K.Built || sig != _sig) { _sig = sig; Build(); }
            K.Show(true);
            if (EscKey.Closes(K)) { if (_detail != null) Up(); else Close(); return; }
            K.TickScroll();
            StockPreview.Tick();
        }

        internal static void Dispose()
        {
            StockPreview.Dispose();
            K.Dispose();
            _status = null; _sig = long.MinValue; _open = false; _loaded = null; _editing = null; _edit = null; _detail = null;
            _blocks.Clear(); _noMatch = null;
        }

        private static void Build()
        {
            StockPreview.Stop();   // the hovered cell is about to go without a pointer-exit
            K.LblW = PanelKit.PaletteLblW;
            K.Scrollable = true;
            K.DefaultH = PanelKit.PaletteDefaultH;
            bool detail = _detail != null && _edit != null && _edit.Contains(_detail);
            K.PinnedH = detail ? 0f : RowH + Gap;   // the list's search box stays put as it scrolls
            K.Rebuild(Loc.T("VFX"), Close, new Vector2(900f, -120f));
            ResizeHandle.AttachAll((RectTransform)K.PanelGo.transform, true, PanelKit.PaletteMinW, PanelKit.PaletteMinH);
            K.OnDragEnd = () => K.SnapDockOnDragEnd();

            float y = -34f, w = K.W - Pad * 2f;
            if (detail)
            {
                y = DetailPage(y, w);
                K.SetHeight(y);
                return;
            }
            _detail = null;
            SearchRow(y, w);
            y -= K.PinnedH;
            y = K.ToggleRow(y, Loc.T("Whole chart at 200% opacity"), _bright, v => ToggleBright());
            // Above the list, not under it: at the bottom it scrolled away and the key hints covered it.
            _status = K.Status(Loc.T("Hover an effect to preview it; click it to edit its values, then right-click tiles to stamp it."), y);
            y -= 34f;
            _blocks.Clear();
            _listTop = y;
            var parent = K.RowParent;
            string group = null;
            Block head = null;
            foreach (var sp in StockPresets.All)
            {
                if (sp.Group != group)
                {
                    group = sp.Group;
                    head = new Block { Top = y, Hay = "" };
                    int h0 = parent.childCount;
                    y -= Gap;
                    // The game's own icon for the kind of event the group is built from.
                    float lx = Pad;
                    var icon = EditorEventSelector.TypeIcon((int)GroupIcon(group));
                    if (icon != null)
                    {
                        var ig = Theme.Overlays.Place(parent, "GroupIcon", new Rect(Pad, y - 1f, 16f, 16f));
                        var img = ig.AddComponent<UnityEngine.UI.Image>();
                        img.sprite = icon;
                        img.preserveAspect = true;
                        img.color = Theme.TextMuted;
                        img.raycastTarget = false;
                        lx += 21f;
                    }
                    K.Label(Loc.T(group), lx, y, w - (lx - Pad), 18f, Theme.TextMuted);
                    y -= 18f + Gap;
                    head.Grab(parent, h0);
                    head.H = head.Top - y;
                    _blocks.Add(head);
                }
                var s = sp;
                var blk = new Block
                {
                    Head = head, Top = y,
                    Hay = (Loc.T(sp.Name) + " " + sp.Name + " " + Loc.T(sp.Description) + " " + Loc.T(sp.Group) + " " + sp.Group).ToLowerInvariant(),
                };
                int c0 = parent.childCount;
                var cell = K.Cell((sp == _editing ? "▾ " : "") + Loc.T(sp.Name), Pad, y, w, RowH, () => Click(s), true,
                    sp.Name == _loaded, TextAnchor.MiddleLeft);
                HoverTip.Attach(cell.gameObject, Loc.T(sp.Description));
                var hover = cell.gameObject.AddComponent<HoverHandler>();
                hover.OnEnter = () => StockPreview.Hover(s);
                hover.OnExit = () => StockPreview.Unhover(s);
                y -= RowH + Gap;
                if (sp == _editing && _edit != null) y = EventList(y, w);
                blk.Grab(parent, c0);
                blk.H = blk.Top - y;
                _blocks.Add(blk);
            }
            _noMatch = K.Label(Loc.T("No effects match"), Pad, _listTop - Gap, w, 18f, Theme.TextMuted);
            ApplySearch();
        }

        private static ADOFAI.LevelEventType GroupIcon(string group) =>
            group == StockPresets.Cam ? ADOFAI.LevelEventType.MoveCamera
            : group == StockPresets.Scr ? ADOFAI.LevelEventType.Flash
            : group == StockPresets.Loops ? ADOFAI.LevelEventType.RepeatEvents
            : ADOFAI.LevelEventType.MoveTrack;

        // Live: every keystroke filters the built rows; the field itself is never rebuilt. Pinned
        // above the scrolling list.
        private static void SearchRow(float y, float w)
        {
            var f = EventRows.InputRow((RectTransform)K.PinParent, Pad, y, w, _search, v => { });
            EventRows.Placeholder(f, Loc.T("Search effects"));
            f.onValueChanged.AddListener(v => { _search = v ?? ""; ApplySearch(); });
        }

        // Every word must appear in the effect's name, description or group (English or Korean).
        private static void ApplySearch()
        {
            var words = _search.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var b in _blocks)
            {
                if (b.Head == null) { b.On = false; continue; }
                b.On = true;
                foreach (var wd in words) if (b.Hay.IndexOf(wd, StringComparison.Ordinal) < 0) { b.On = false; break; }
                if (b.On) b.Head.On = true;
            }
            float y = _listTop;
            bool any = false;
            foreach (var b in _blocks)
            {
                b.Place(b.On, y);
                if (!b.On) continue;
                if (b.Head != null) any = true;
                y -= b.H;
            }
            if (_noMatch != null)
            {
                if (_noMatch.gameObject.activeSelf == any) _noMatch.gameObject.SetActive(!any);
                if (!any) y -= 18f + Gap * 2f;
            }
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
                try { ed.RemakePath(true, true); } catch { }
            }
            _sig = long.MinValue;
        }
    }
}
