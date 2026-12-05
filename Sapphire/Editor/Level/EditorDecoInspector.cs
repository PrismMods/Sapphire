using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Property inspector for a decoration, in its own floating window. The deco browser
       (EditorDecoMenu) owns the selection and hands the event here; this
       panel renders it and nothing else. It used to render INLINE under the browser's list
       row, which reflowed the list on every select and buried it entirely for a particle
       (35+ properties). The game marks most AddParticle properties "control": "Hidden"
       because it edits them in a dedicated panel — this IS that panel, so EventRows
       renders them all. Rows flow into side-by-side columns (an object deco runs ~25 rows, a
       particle 35+, which as one column was mostly scrolling), under the deco's preview.
       With more decorations selected it edits them all: the settings every one has, shown with
       _evt's values (marked where they differ), and an edit goes to each of them. */
    internal static class EditorDecoInspector
    {
        private static readonly PanelKit K = new PanelKit("SapphireDecoInspector", 903, PanelW, focusable: true);
        // Three columns by default; the column count follows the window width.
        private const float PanelW = 720f, HeaderH = 28f, ColMinW = 230f, PreviewMax = 140f;
        private const float Pad = PanelKit.Pad, RowH = PanelKit.RowH, Gap = PanelKit.Gap;

        private static Vector2 _size = new Vector2(PanelW, 470f);   // tall enough for a tile object's three columns
        private static RectTransform _viewport, _content;
        private static float _scroll;
        private static ADOFAI.LevelEvent _evt;
        private static ADOFAI.LevelEvent _built;   // what the shell's title was built for
        private static int _builtN;
        private static readonly List<ADOFAI.LevelEvent> _group = new List<ADOFAI.LevelEvent>();   // the rest of the selection
        // _evt's settings as last rendered, to tell what an edit changed
        private static readonly Dictionary<string, object> _before = new Dictionary<string, object>();
        private static readonly Dictionary<string, bool> _beforeOff = new Dictionary<string, bool>();
        private static readonly HashSet<string> _mixed = new HashSet<string>();
        private static long _sig;
        private static int _scanCd;
        private static bool _dockInited;

        internal static bool IsOpen => _evt != null;

        internal static ADOFAI.LevelEvent Current => _evt;

        // evt leads; the rest of the game's selection, if it holds evt, is edited along with it.
        internal static void Show(ADOFAI.LevelEvent evt)
        {
            if (_evt != evt) _scroll = 0f;
            _evt = evt;
            _sig = 0;
        }

        // Nulling _built also drops the dead LevelEvent reference it was pinning after close.
        internal static void Close() { _evt = null; _built = null; _group.Clear(); _sig = 0; }

        private static readonly EventRows.Ctx _ctx = new EventRows.Ctx
        {
            PanelW = PanelW,
            MarkDirty = () => _sig = 0,
            // AfterCommit fires for every committed edit (toggle, enum, or text like `tag`) —
            // unlike MarkDirty, CommitText doesn't call that. Null _built here so a same-evt
            // edit still rebuilds the shell and picks up the new title (e.g. tag changed).
            AfterCommit = (ed, evt, pi) => { Spread(evt); try { ed.UpdateDecorationObjects(); } catch { } _built = null; },
            Mixed = key => _mixed.Contains(key),
        };

        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool live = _evt != null && ed != null && !ed.playMode && MainClass.EditorSuiteOn;
            if (!live) { K.Show(false); return; }

            bool dirty = _sig == 0 || !K.Built || _built != _evt;
            if (--_scanCd <= 0) { _scanCd = 12; dirty = true; }
            if (dirty)
            {
                // A delete or an undo can drop our event out of the level; don't render a
                // ghost. Gated on `dirty` (not every frame) — Contains is an O(n) scan with
                // no overridden Equals on LevelEvent, and this used to run unthrottled.
                bool present = false;
                try { present = ed.decorations != null && ed.decorations.Contains(_evt); } catch { }
                if (!present)
                {
                    Close();
                    EditorDecoMenu.ClearDecoSelection();
                    K.Show(false);
                    return;
                }

                Regroup(ed);
                if (!K.Built || _built != _evt || _builtN != _group.Count) { BuildShell(); _built = _evt; _builtN = _group.Count; }
                long sig = Sig();
                if (sig != _sig || _content == null || _content.childCount == 0)
                {
                    _sig = sig;
                    BuildContent(ed);
                }
            }

            K.Show(true);
            ClampIntoView();
            TickScroll();
            TickResize();
        }

        internal static void Dispose()
        {
            K.Dispose();
            _viewport = null; _content = null;
            _evt = null; _built = null; _group.Clear(); _sig = 0;
        }

        private static long Sig()
        {
            long h = 17;
            try
            {
                h = h * 31 + (int)_evt.eventType;
                h = h * 31 + DataHash(_evt);
                foreach (var g in _group) h = h * 31 + g.GetHashCode() + DataHash(g);
            }
            catch { }
            return h;
        }

        private static long DataHash(ADOFAI.LevelEvent e)
        {
            long h = 0;
            var d = EditorEvents.EventData(e);
            if (d != null)
                foreach (var kv in d)
                    h = h * 31 + (kv.Key?.GetHashCode() ?? 0) + (kv.Value?.GetHashCode() ?? 0);
            return h;
        }

        // The selected decorations other than _evt, while the selection holds _evt (a click in the
        // scene that drops it leaves _evt shown alone, as before).
        private static void Regroup(scnEditor ed)
        {
            _group.Clear();
            try
            {
                var sel = ed.selectedDecorations;
                if (sel == null || sel.Count < 2 || !sel.Contains(_evt)) return;
                var live = new HashSet<ADOFAI.LevelEvent>(ed.decorations);
                foreach (var e in sel) if (e != null && e != _evt && live.Contains(e)) _group.Add(e);
            }
            catch { }
        }

        private static bool Off(ADOFAI.LevelEvent e, string key)
        {
            try { return e.disabled != null && e.disabled.TryGetValue(key, out bool d) && d; }
            catch { return false; }
        }

        private static bool AllHave(string key)
        {
            foreach (var g in _group)
            {
                var gd = EditorEvents.EventData(g);
                if (gd == null || !gd.ContainsKey(key)) return false;
            }
            return true;
        }

        private static void Snapshot()
        {
            _before.Clear(); _beforeOff.Clear(); _mixed.Clear();
            var data = _evt != null ? EditorEvents.EventData(_evt) : null;
            if (data == null) return;
            foreach (var kv in data)
            {
                bool off = Off(_evt, kv.Key);
                _before[kv.Key] = kv.Value;
                _beforeOff[kv.Key] = off;
                foreach (var g in _group)
                {
                    var gd = EditorEvents.EventData(g);
                    object v;
                    if (gd != null && gd.TryGetValue(kv.Key, out v) && (!Equals(v, kv.Value) || Off(g, kv.Key) != off))
                    { _mixed.Add(kv.Key); break; }
                }
            }
        }

        /* An edit to _evt goes to the rest of the selection: only the part that changed (one axis
           of a Vector2, one half of a pair), so each keeps its own value in the rest. Runs right
           after the edit's SaveStateScope, which snapshots the level before it, so one undo takes
           back every decoration's change. */
        private static void Spread(ADOFAI.LevelEvent evt)
        {
            if (evt != _evt || _group.Count == 0) return;
            var data = EditorEvents.EventData(evt);
            if (data == null) return;
            foreach (var kv in data)
            {
                object old;
                bool wasOff, off = Off(evt, kv.Key);
                bool changed = _before.TryGetValue(kv.Key, out old) && !Equals(old, kv.Value);
                _beforeOff.TryGetValue(kv.Key, out wasOff);
                if (!changed && off == wasOff) continue;
                foreach (var g in _group)
                {
                    var gd = EditorEvents.EventData(g);
                    object theirs;
                    if (gd == null || !gd.TryGetValue(kv.Key, out theirs)) continue;
                    try
                    {
                        if (changed && (theirs == null || kv.Value == null || theirs.GetType() == kv.Value.GetType()))
                        {
                            g[kv.Key] = Merge(old, kv.Value, theirs);
                            if (kv.Value is Vector2 n && old is Vector2 o)
                            {
                                if (n.x != o.x) LevelVars.SetFormula(g, kv.Key + ".x", LevelVars.FormulaOf(evt, kv.Key + ".x"));
                                if (n.y != o.y) LevelVars.SetFormula(g, kv.Key + ".y", LevelVars.FormulaOf(evt, kv.Key + ".y"));
                            }
                            else LevelVars.SetFormula(g, kv.Key, LevelVars.FormulaOf(evt, kv.Key));
                        }
                        if (off != wasOff && g.disabled != null) g.disabled[kv.Key] = off;
                    }
                    catch (Exception ex) { SapphireLog.Log("Deco bulk edit failed: " + ex.Message); }
                }
            }
            Snapshot();
        }

        // nv where it differs from old, theirs elsewhere: per axis for a Vector2, per item for a pair.
        // ponytail: reference values (a particle gradient) are shared, not copied; clone if one ever gets edited in place
        private static object Merge(object old, object nv, object theirs)
        {
            if (nv is Vector2 n && old is Vector2 o && theirs is Vector2 t)
                return new Vector2(n.x != o.x ? n.x : t.x, n.y != o.y ? n.y : t.y);
            var ty = nv?.GetType();
            if (ty != null && ty.IsGenericType && ty.GetGenericTypeDefinition() == typeof(Tuple<,>)
                && old != null && old.GetType() == ty && theirs != null && theirs.GetType() == ty)
            {
                var p1 = ty.GetProperty("Item1"); var p2 = ty.GetProperty("Item2");
                object a = Equals(p1.GetValue(nv), p1.GetValue(old)) ? p1.GetValue(theirs) : p1.GetValue(nv);
                object b = Equals(p2.GetValue(nv), p2.GetValue(old)) ? p2.GetValue(theirs) : p2.GetValue(nv);
                return Activator.CreateInstance(ty, a, b);
            }
            return nv;
        }

        private static string Title()
        {
            if (_group.Count > 0) return Loc.T("Decoration") + " · " + (_group.Count + 1) + " " + Loc.T("selected");
            string type = "?";
            try { type = EditorDecoMenu.DecoTypeName(_evt.eventType); } catch { }
            string tag = "";
            try { tag = EditorDecoMenu.DecoTagOf(_evt); } catch { }
            return Loc.T("Decoration") + " · " + type + (tag.Length > 0 ? " · " + tag : "");
        }

        private static void BuildShell()
        {
            K.LblW = 118f;
            K.Rebuild(Title(), () =>
            {
                Close();
                try { scnEditor.instance.DeselectAllDecorations(); } catch { }
                EditorDecoMenu.ClearDecoSelection();
            }, new Vector2(760f, -80f));   // right edge where the old 360-wide window's was
            var panel = (RectTransform)K.PanelGo.transform;
            panel.sizeDelta = _size;
            ResizeHandle.AttachAll(panel, true, 280f, 240f);
            K.OnDragEnd = () => K.SnapDockOnDragEnd();
            if (!_dockInited) { _dockInited = true; }

            var vpGo = new GameObject("View", typeof(RectTransform));
            vpGo.transform.SetParent(K.PanelGo.transform, false);
            _viewport = (RectTransform)vpGo.transform;
            _viewport.anchorMin = new Vector2(0f, 0f);
            _viewport.anchorMax = new Vector2(1f, 1f);
            _viewport.offsetMin = new Vector2(0f, 3f);
            _viewport.offsetMax = new Vector2(0f, -HeaderH - 2f);
            vpGo.AddComponent<RectMask2D>();
            var vpImg = vpGo.AddComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0.01f);
            vpImg.raycastTarget = true;   // wheel target

            var cGo = new GameObject("Content", typeof(RectTransform));
            cGo.transform.SetParent(vpGo.transform, false);
            _content = (RectTransform)cGo.transform;
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private static void BuildContent(scnEditor ed)
        {
            if (_content == null) return;
            for (int i = _content.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_content.GetChild(i).gameObject);

            int cols = Mathf.Clamp(Mathf.FloorToInt(_size.x / ColMinW), 1, 6);
            float colW = _size.x / cols;
            var colRt = new RectTransform[cols];
            for (int k = 0; k < cols; k++)
            {
                var go = new GameObject("Col" + k, typeof(RectTransform));
                go.transform.SetParent(_content, false);
                var r = (RectTransform)go.transform;
                r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
                r.anchoredPosition = new Vector2(k * colW, 0f);
                r.sizeDelta = new Vector2(colW, 0f);
                colRt[k] = r;
            }
            _ctx.Content = colRt[0];
            _ctx.PanelW = colW;

            const float top = -2f;
            float y = top;
            _rows.Clear();
            Snapshot();
            try
            {
                float ps = Mathf.Min(colW - Pad * 2f, PreviewMax);
                DecoPreview.Thumb(colRt[0], _evt, new Vector2(0f, y), ps);
                _rows.Add(new Row { First = 0, End = colRt[0].childCount, Top = y, Bottom = y - ps - Gap * 2f });
                y -= ps + Gap * 2f;
            }
            catch (System.Exception ex) { SapphireLog.Log("Deco inspector preview failed: " + ex.Message); }

            ADOFAI.LevelEventInfo info = null;
            try { GCS.levelEventsInfo.TryGetValue(_evt.eventType.ToString(), out info); } catch { }
            if (info == null)
            {
                int first = colRt[0].childCount;
                EventRows.Label(colRt[0], Loc.T("(settings unavailable)"), Pad, y, colW - Pad * 2f, RowH, Theme.TextMuted);
                _rows.Add(new Row { First = first, End = colRt[0].childCount, Top = y, Bottom = y - RowH - Gap });
                y -= RowH + Gap;
            }
            else y = RenderRows(ed, info, colRt[0], y);

            float h = cols > 1 ? Flow(colRt, top, top - y) : top - y;
            _content.sizeDelta = new Vector2(0f, h + 6f);
            ClampScroll();
        }

        private struct Row { public int First, End; public float Top, Bottom; }
        private static readonly System.Collections.Generic.List<Row> _rows = new System.Collections.Generic.List<Row>();

        /* EventRows.Render's loop, one PropertyRow at a time, so each row's child range and height
           are known and rows can be dealt into columns afterwards.
           ponytail: duplicates Render's visibility filter; fold back once EventRows can hand out rows. */
        private static float RenderRows(scnEditor ed, ADOFAI.LevelEventInfo info, RectTransform col0, float y)
        {
            if (info.propertiesInfo == null) return y;
            var data = EditorEvents.EventData(_evt);
            if (data == null) return y;
            foreach (var kvp in info.propertiesInfo)
            {
                var pi = kvp.Value;
                if (pi == null) continue;
                try { if (pi.invisible) continue; } catch { }
                var pt = ADOFAI.PropertyType.NotAssigned;
                try { pt = pi.type; } catch { }
                if (pt == ADOFAI.PropertyType.Note || pt == ADOFAI.PropertyType.Export) continue;
                if (_group.Count > 0 && !AllHave(kvp.Key)) continue;   // only what every selected one has
                int first = col0.childCount;
                float top = y;
                if (pt == ADOFAI.PropertyType.ParticlePlayback)
                    y = EventRowsParticle.PlaybackRow(_ctx, _evt, Pad, _ctx.PanelW - Pad * 2f, y);
                else
                {
                    bool shown = true;
                    try { shown = pi.CheckIfShown(_evt, null); } catch { }
                    if (!shown) continue;
                    object val;
                    if (!data.TryGetValue(kvp.Key, out val)) continue;
                    y = EventRows.PropertyRow(_ctx, ed, _evt, pi, kvp.Key, val, y);
                }
                _rows.Add(new Row { First = first, End = col0.childCount, Top = top, Bottom = y });
            }
            return y;
        }

        /* Deal the rows rendered into column 0 across the columns, balanced by height: a row goes
           to the column its midpoint falls in, one column step at a time so no column is skipped.
           Rows are absolutely placed top-left children, so moving one is a re-parent plus a y shift.
           Returns the tallest column's height. */
        private static float Flow(RectTransform[] colRt, float top, float total)
        {
            int cols = colRt.Length, col = 0;
            float target = total / cols, shift = 0f, tallest = 0f;
            // Indices are column 0's as rendered; capture them before any re-parent shifts them.
            var kids = new Transform[colRt[0].childCount];
            for (int i = 0; i < kids.Length; i++) kids[i] = colRt[0].GetChild(i);
            foreach (var row in _rows)
            {
                float h = row.Top - row.Bottom;
                int want = Mathf.FloorToInt((top - row.Top + h * 0.5f) / Mathf.Max(1f, target));
                if (want > col && col < cols - 1) { col++; shift = top - row.Top; }
                if (col > 0)
                    for (int i = row.First; i < row.End && i < kids.Length; i++)
                    {
                        var rt = kids[i] as RectTransform;
                        if (rt == null) continue;
                        var p = rt.anchoredPosition;
                        rt.SetParent(colRt[col], false);
                        rt.anchoredPosition = new Vector2(p.x, p.y + shift);
                    }
                tallest = Mathf.Max(tallest, top - (row.Bottom + shift));
            }
            return tallest;
        }

        private static void TickScroll()
        {
            if (_viewport == null || _content == null) return;
            float wheel = MainClass.WheelY;
            if (Mathf.Abs(wheel) < 0.01f) return;
            if (!RectTransformUtility.RectangleContainsScreenPoint(_viewport, Input.mousePosition, null)) return;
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

        private static void TickResize()
        {
            if (!K.Built) return;
            var r = (RectTransform)K.PanelGo.transform;
            if ((r.sizeDelta - _size).sqrMagnitude > 1f)
            {
                _size = r.sizeDelta;
                _sig = 0;   // width changed → rows re-lay at the new content width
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
    }
}
