using System;
using System.Collections.Generic;
using ADOFAI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Standalone DECORATIONS window — the browser that used to be the level-settings panel's
       seventh tab. Decorations are not a flat settings object like the other six (they are a
       LIST of AddDecoration events with their own selection, folders, icon view and add /
       duplicate / delete verbs), so sharing that panel's tab body meant a list view competing
       with six inspector views for the same width and scroll state. It gets its own window; the
       level panel's Decorations rail entry opens it.

       Per-item editing still belongs to EditorDecoInspector — this is the browser only. */
    internal static class EditorDecoMenu
    {
        private static readonly PanelKit K = new PanelKit("SapphireDecoMenu", 903, PanelW, focusable: true) { EscCloses = true };
        private const float PanelW = 380f, HeaderH = 28f + Gap;
        private const float Pad = PanelKit.Pad, RowH = PanelKit.RowH, Gap = PanelKit.Gap;

        private static Vector2 _size = new Vector2(PanelW, 560f);
        private static RectTransform _viewport, _content;
        private static float _scroll;
        private static bool _open;
        private static long _sig;
        private static int _scanCd;
        private static string _search = "";

        internal static bool IsOpen => _open;
        internal static PanelKit Kit => K;
        internal static void SetOpen(bool v) { if (v) Open(); else Close(); }
        internal static void Open() { _open = true; _sig = 0; }
        internal static void Close() { _open = false; _sig = 0; }
        internal static void Toggle() { if (_open) Close(); else Open(); }
        internal static bool TabAvailable()
        {
            if (MainClass.Settings == null || !MainClass.EditorSuiteOn) return false;
            try { var ed = scnEditor.instance; return ed != null && !ed.playMode; } catch { return false; }
        }

        private static readonly EventRows.Ctx _ctx = new EventRows.Ctx
        {
            PanelW = PanelW,
            MarkDirty = () => _sig = 0,
        };

        internal static void Tick()
        {
            var s = MainClass.Settings;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool inEditor = ed != null && !ed.playMode && s != null && MainClass.EditorSuiteOn;
            if (inEditor) TickKeys(ed);
            if (!_open || !inEditor)
            {
                K.Show(false);
                EndDrag();
                EndMarquee();
                if (!inEditor) _sig = 0;
                // The inspector shows the same snapshot textures; free them once neither is up.
                if (!_open && !EditorDecoInspector.IsOpen) DecoPreview.ReleaseAll();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                // Esc cancels a drag or a folder rename (the field restores its name) before closing
                if (_dragging && UI.EscKey.Down(UI.EscKey.Layer.Mode)) { EndDrag(); return; }
                if (_marquee && UI.EscKey.Down(UI.EscKey.Layer.Mode)) { EndMarquee(); return; }
                if (_renaming == 0 && _renameEnd != Time.frameCount && UI.EscKey.Closes(K)) { Close(); return; }
            }
            // Before the rebuild: cells it replaces linger until frame end with stale row numbers.
            Reveal();
            TickArrows(ed);
            TickEnter(ed);
            TickMarquee(ed);
            bool dirty = _sig == 0 || !K.Built;
            if (--_scanCd <= 0) { _scanCd = 12; dirty = true; }
            if (dirty)
            {
                bool rebuild = false;
                if (!K.Built) { BuildShell(); rebuild = true; }
                long sig = Sig(ed);
                if (sig != _sig) { _sig = sig; rebuild = true; }
                if (!rebuild) { int d = SelDelta(ed); if (d == 2) rebuild = true; else if (d == 1) RepaintSel(ed); }
                if (rebuild) BuildContent(ed);
            }
            // After any rebuild, so the folder lit under a drag is the one on screen.
            TickDrag(ed);
            if (Input.GetMouseButtonDown(1) && !_dragging && !_marquee) OpenContext(ed);

            K.Show(true);
            ClampIntoView();
            TickScroll();
            TickResize();
            BuildLazy();
        }

        internal static void Dispose()
        {
            K.Dispose();
            DecoPreview.ReleaseAll();
            _viewport = null; _content = null;
            _open = false; _sig = 0;
        }

        /* Same throttle as the level panel: hash what is on screen (folder state, tags) so a
           rebuild only happens on a real change. The selection is SelDelta's: it mostly repaints. */
        private static long Sig(scnEditor ed)
        {
            long h = 17;
            h = h * 31 + (_icons ? 1 : 0);
            h = h * 31 + _search.GetHashCode();
            h = h * 31 + _cwd; h = h * 31 + _selFolder; h = h * 31 + _renaming;
            h = h * 31 + (_vdir ?? "\u0003").GetHashCode();
            h = h * 31 + _histAt; h = h * 31 + _hist.Count; h = h * 31 + (_pathErr ?? "\u0003").GetHashCode();
            try
            {
                var decos = DecoList(ed);
                h = h * 31 + (decos != null ? decos.Count : 0);
                h = h * 31 + DecoFolders.Text(ed).GetHashCode();
                foreach (var t in _decoExpanded) h = h * 31 + t.GetHashCode();
                if (decos != null)
                    for (int i = 0; i < decos.Count; i++)
                        h = h * 31 + DecoDataStr(decos[i], "tag").GetHashCode() + (decos[i].locked ? 7 : 0) + (decos[i].visible ? 0 : 13);
            }
            catch { }
            return h;
        }

        private static long _selSig = 17;
        private static int _selN;
        private static ADOFAI.LevelEvent _dataEvt;
        private static long _dataHash;

        /* The game's selection is the browser's, so a scene click shows here too. 0: as drawn;
           1: only which cells are lit changed (RepaintSel); 2: rebuild, for the toolbar's
           selection-only buttons, a picked folder, or an edit to the one selected decoration
           (its name may show). Rebuilding the whole browser per change was the lag in selecting. */
        private static int SelDelta(scnEditor ed)
        {
            long h = 17, dh = 0;
            int n = 0;
            ADOFAI.LevelEvent one = null;
            try
            {
                var sel = ed.selectedDecorations;
                if (sel != null)
                {
                    n = sel.Count;
                    foreach (var e in sel) h = h * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(e);
                    if (n == 1 && sel[0] != null)
                    {
                        one = sel[0];
                        var dd = EditorEvents.EventData(one);
                        if (dd != null) foreach (var kv in dd) dh = dh * 31 + (kv.Value != null ? kv.Value.GetHashCode() : 0);
                    }
                }
            }
            catch { }
            int r = 0;
            if (h != _selSig || n != _selN) r = (n > 0) != (_selN > 0) || _selFolder != 0 ? 2 : 1;
            if (one != null && ReferenceEquals(one, _dataEvt) && dh != _dataHash) r = 2;
            _selSig = h; _selN = n; _dataEvt = one; _dataHash = dh;
            return r;
        }

        // Cells and rows whose tint follows the selection, as drawn by the last build.
        private struct Paint { public Graphic G; public ADOFAI.LevelEvent[] M; public int User; public int Kind; public Color Rest; }
        private static readonly List<Paint> _paint = new List<Paint>();

        private static void RepaintSel(scnEditor ed)
        {
            _sel.Clear();
            try { foreach (var e in ed.selectedDecorations) if (e != null) _sel.Add(e); } catch { }
            foreach (var p in _paint)
            {
                if (p.G == null) continue;
                int n = CountSel(p.M);
                bool picked = p.User != 0 && _selFolder == p.User;
                p.G.color = p.Kind == 0 ? FileBrowserKit.SelColor(picked || (n > 0 && n == p.M.Length) ? 2 : n > 0 ? 1 : 0)
                          : p.Kind == 1 ? Theme.Panels.Picked(picked ? p.M.Length : n, p.M.Length)
                          : n > 0 ? Theme.Selected : p.Rest;
            }
        }

        // Icon cells are made as they come within a screen of the view: hundreds of decorations,
        // each a snapshot render, were the stall on opening the tab and on every rebuild.
        private struct Lazy { public IconItem It; public int Vi; public Vector2 Pos; public bool Built; }
        private static readonly List<Lazy> _lazy = new List<Lazy>();
        private static FileBrowserKit.Grid _lazyGrid;
        private static float _lazyScroll = float.NaN, _lazyH;

        private static void BuildLazy(bool force = false)
        {
            if (_lazy.Count == 0 || _viewport == null || _content == null) return;
            float h = _viewport.rect.height;
            if (!force && _scroll == _lazyScroll && h == _lazyH) return;
            _lazyScroll = _scroll; _lazyH = h;
            float top = _scroll - h, bottom = _scroll + 2f * h;
            var ed = scnEditor.instance;
            for (int k = 0; k < _lazy.Count; k++)
            {
                var l = _lazy[k];
                float y = -l.Pos.y;
                if (l.Built || y > bottom || y + _lazyGrid.CellH < top) continue;
                BuildCell(ed, k);
            }
        }

        private static void BuildCell(scnEditor ed, int k)
        {
            var l = _lazy[k];
            if (l.Built) return;
            l.Built = true;
            _lazy[k] = l;
            IconCell(ed, l.It, l.Vi, _lazyGrid, l.Pos);
        }

        private static void BuildShell()
        {
            K.Rebuild(Loc.T("Decorations"), Close, new Vector2(560f, -96f));
            var panel = (RectTransform)K.PanelGo.transform;
            panel.sizeDelta = _size;
            ResizeHandle.AttachAll(panel, true, 280f, 260f);
            K.OnDragEnd = () => K.SnapDockOnDragEnd();

            var vpGo = new GameObject("View", typeof(RectTransform));
            vpGo.transform.SetParent(K.PanelGo.transform, false);
            _viewport = (RectTransform)vpGo.transform;
            _viewport.anchorMin = new Vector2(0f, 0f);
            _viewport.anchorMax = new Vector2(1f, 1f);
            _viewport.offsetMin = new Vector2(Pad, 3f);
            _viewport.offsetMax = new Vector2(-Pad, -HeaderH);
            vpGo.AddComponent<RectMask2D>();
            var vpImg = vpGo.AddComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0.01f);
            vpImg.raycastTarget = true;
            // Clicks on empty space (and handler-less labels) bubble up here: Finder-style deselect.
            UI.ClickHandler.Attach(vpGo, () =>
            {
                var ed = scnEditor.instance;
                if (ed == null || (_sel.Count == 0 && _selFolder == 0)) return;
                _sel.Clear(); _anchor = null; _cursor = null; _selFolder = 0;
                ApplySelection(ed, true);
            });
            MarqueeStart.Attach(vpGo, BeginMarquee);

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
            _ctx.Content = _content;
            _ctx.PanelW = Mathf.Max(120f, _size.x - Pad * 2f);
            _paint.Clear(); _lazy.Clear();
            DecoPreview.Prune(DecoList(ed));
            float y = RenderDecoBrowser(ed, -2f);
            _content.sizeDelta = new Vector2(0f, -y + 6f);
            ClampScroll();
            BuildLazy(true);
            SelDelta(ed);   // drawn as of now
        }

        // ── decoration browser (Sapphire-native; replaces the game's deco panel) ──
        // The selection IS the game's selectedDecorations (what Delete, Duplicate, Bulk edit and
        // the gizmos act on); _sel is its copy as of the last render, for highlighting.
        private static readonly System.Collections.Generic.HashSet<ADOFAI.LevelEvent> _sel =
            new System.Collections.Generic.HashSet<ADOFAI.LevelEvent>();
        // Finder-style rows in screen order, each a decoration or a folder header standing for all
        // it holds, for Shift ranges; _anchor is the key of the last row clicked without Shift.
        private struct VisRow { public object Key; public ADOFAI.LevelEvent[] Members; }
        private static readonly System.Collections.Generic.List<VisRow> _vis = new System.Collections.Generic.List<VisRow>();
        private static object _anchor;
        private static object _cursor;   // the row the arrow keys move from: the last clicked or reached by key
        private static int _cols = 1;    // icon-view columns this build (1 in the list), for Up / Down
        private static object _reveal;   // a row to scroll into view once its cell is built
        private static bool _icons = true;   // false = grouped list, true = Finder icon grid (the default)
        private static bool _byTag = true;   // false: plain decorations in level order (Sapphire's folders stay)
        private static bool _nameTag;        // cells named by tag (the file name when untagged), not by file
        // Icon view shows one level: user folder _cwd (0 = top), or a built-in group (_vdir: a tag,
        // Multitracks, one track) inside it. _selFolder is the user folder last clicked, the one
        // Rename / Delete folder / Move to act on; _renaming has its name field open.
        private static int _cwd, _selFolder, _renaming, _renameEnd = -1;
        private static string _vdir;
        // Folders are COLLAPSED by default — track the ones the user has expanded.
        private static readonly System.Collections.Generic.HashSet<string> _decoExpanded =
            new System.Collections.Generic.HashSet<string>();

        private static System.Collections.Generic.List<ADOFAI.LevelEvent> DecoList(scnEditor ed)
        {
            try { return ed.decorations; } catch { return null; }   // DecorationsArray<LevelEvent> : List<LevelEvent>
        }

        private static string DecoDataStr(ADOFAI.LevelEvent evt, string key)
        {
            try
            {
                var d = EditorEvents.EventData(evt);
                object v;
                if (d != null && d.TryGetValue(key, out v) && v is string s) return s;
            }
            catch { }
            return "";
        }

        private static string DecoTag(ADOFAI.LevelEvent evt) => DecoFolders.Strip(DecoDataStr(evt, "tag"));
        internal static string DecoTagOf(ADOFAI.LevelEvent evt) => DecoTag(evt);

        // The inspector's × clears the browser's selection too, so "which decoration is
        // selected" never has two answers.
        internal static void ClearDecoSelection()
        {
            _sel.Clear();
            _anchor = null;
            _sig = 0;
        }

        internal static string DecoTypeName(ADOFAI.LevelEventType type)
        {
            switch (type)
            {
                case ADOFAI.LevelEventType.AddDecoration: return Loc.T("image");
                case ADOFAI.LevelEventType.AddText: return Loc.T("text");
                case ADOFAI.LevelEventType.AddObject: return Loc.T("object");
                case ADOFAI.LevelEventType.AddParticle: return Loc.T("particle");
                case ADOFAI.LevelEventType.AddComponent: return Loc.T("component");
            }
            return type.ToString();
        }

        private static string DecoType(ADOFAI.LevelEvent evt)
        {
            try { return DecoTypeName(evt.eventType); }
            catch { return "?"; }
        }

        // Every event type AddDecoration accepts. Filtered through the game's own
        // LevelEventInfo.isDecoration so a game version that drops or renames one just
        // drops it from the menu instead of producing an event nothing can render.
        private static readonly ADOFAI.LevelEventType[] DecoAddTypes =
        {
            ADOFAI.LevelEventType.AddDecoration,
            ADOFAI.LevelEventType.AddText,
            ADOFAI.LevelEventType.AddObject,
            ADOFAI.LevelEventType.AddParticle,
            ADOFAI.LevelEventType.AddComponent,
        };

        private static System.Collections.Generic.List<ADOFAI.LevelEventType> AddableDecoTypes()
        {
            var list = new System.Collections.Generic.List<ADOFAI.LevelEventType>(DecoAddTypes.Length);
            foreach (var t in DecoAddTypes)
            {
                var info = EditorLevelMenu.InfoOf(t);
                if (info == null) continue;
                bool isDeco;
                try { isDeco = info.isDecoration; } catch { isDeco = false; }
                if (isDeco) list.Add(t);
            }
            if (list.Count == 0) list.Add(ADOFAI.LevelEventType.AddDecoration);
            return list;
        }

        // Tile the deco is anchored to, if any: data["relativeTo"] is a Tuple<int, TileRelativeTo>
        // whose Item1 is the tile number. Null when not tile-relative.
        private static int? DecoTile(ADOFAI.LevelEvent evt)
        {
            try
            {
                var d = EditorEvents.EventData(evt);
                object v;
                if (d != null && d.TryGetValue("relativeTo", out v) && v != null)
                {
                    var p = v.GetType().GetProperty("Item1");
                    if (p != null) { object o = p.GetValue(v, null); if (o is int) return (int)o; }
                }
            }
            catch { }
            return null;
        }

        private static string DecoLabel(ADOFAI.LevelEvent evt, int i)
        {
            string name;
            string img = DecoDataStr(evt, "decorationImage");
            string txt = DecoDataStr(evt, "decText");
            if (_nameTag && DecoTag(evt).Length > 0) name = "#" + DecoTag(evt);
            else if (!string.IsNullOrEmpty(img)) name = System.IO.Path.GetFileName(img);
            else if (!string.IsNullOrEmpty(txt)) name = "“" + (txt.Length > 16 ? txt.Substring(0, 16) : txt) + "”";
            else name = "#" + i;
            int? tile = DecoTile(evt);
            return DecoType(evt) + "  " + name + (tile.HasValue ? "   · T" + tile.Value : "");
        }

        // Finder rules: a click selects the row (a folder row = everything in it), Cmd/Ctrl+click
        // adds or removes it, Shift+click selects every row from the last clicked one to this.
        private static void ClickRow(scnEditor ed, int vi)
        {
            if (vi < 0 || vi >= _vis.Count) return;
            var row = _vis[vi];
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool add = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                    || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
            // Rows rebuild between clicks, so Unity's clickCount resets: track the pair by key.
            bool dbl = !shift && !add && Equals(row.Key, _lastClickKey)
                    && Time.unscaledTime - _lastClickT < DoubleClickS;
            _lastClickKey = dbl ? null : row.Key;
            _lastClickT = Time.unscaledTime;
            // a double-click opens a folder: icon view goes into it, the list expands it
            if (dbl && !(row.Key is ADOFAI.LevelEvent)) { OpenRow(ed, vi); return; }
            _selFolder = !shift && !add && row.Key is int f ? f : 0;
            _cursor = row.Key;
            int a = -1;
            if (shift && _anchor != null)
                for (int k = 0; k < _vis.Count; k++) if (Equals(_vis[k].Key, _anchor)) { a = k; break; }
            if (a >= 0)
            {
                _sel.Clear();
                for (int k = Mathf.Min(a, vi); k <= Mathf.Max(a, vi); k++)
                    foreach (var e in _vis[k].Members) _sel.Add(e);
            }
            else if (add)
            {
                bool all = true;
                foreach (var e in row.Members) if (!_sel.Contains(e)) { all = false; break; }
                foreach (var e in row.Members) { if (all) _sel.Remove(e); else _sel.Add(e); }
                _anchor = row.Key;
            }
            else
            {
                _sel.Clear();
                foreach (var e in row.Members) _sel.Add(e);
                _anchor = row.Key;
            }
            ApplySelection(ed, true, dbl);
        }

        // The decoration the inspector shows for the selection: the cursor's, else the one it
        // already shows, else any.
        private static ADOFAI.LevelEvent Lead()
        {
            var c = _cursor as ADOFAI.LevelEvent;
            if (c != null && _sel.Contains(c)) return c;
            var cur = EditorDecoInspector.Current;
            if (cur != null && _sel.Contains(cur)) return cur;
            foreach (var e in _sel) return e;
            return null;
        }

        private static void SelectOnly(scnEditor ed, ADOFAI.LevelEvent evt)
        {
            _sel.Clear(); _sel.Add(evt); _anchor = evt;
            ApplySelection(ed, true, true);
        }

        // Makes the game's selection exactly _sel, one SelectDecoration each like its own paste
        // and range select. One decoration also opens the inspector; more (or none) close it.
        // By LevelEvent, never by index: the int overload indexes scrDecorationManager.allDecorations,
        // a DIFFERENT list from levelData.decorations that drifts whenever a deco fails to
        // instantiate. No camera jump, no game panel.
        private const float DoubleClickS = 0.35f;
        private static object _lastClickKey;
        private static float _lastClickT;

        // inspector: a selection retargets an open inspector (open: opens it), none closes it.
        // Before 2.8 the game has no such list to refresh.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void RefreshGameList(scnEditor ed) => ed.propertyControlDecorationsList.RefreshItemsList(false);

        private static void ApplySelection(scnEditor ed, bool inspector, bool open = false)
        {
            Batching = true;
            try
            {
                ed.DeselectAllDecorations();   // a held Ctrl would otherwise toggle the first one off
                bool first = true;
                foreach (var e in _sel) { ed.SelectDecoration(e, false, false, !first, true); first = false; }
            }
            catch (Exception ex) { SapphireLog.Log("Deco select failed: " + ex.Message); }
            finally { Batching = false; }
            try { RefreshGameList(ed); } catch { }
            if (inspector)
            {
                var lead = Lead();
                if (lead == null) EditorDecoInspector.Close();
                else if (open || EditorDecoInspector.IsOpen) EditorDecoInspector.Show(lead);
            }
            int d = SelDelta(ed);
            if (d == 2) _sig = 0;
            else if (d == 1) RepaintSel(ed);
            _scanCd = 0;   // the caller may have picked a folder too: check the rest next frame
        }

        // While true, the game's decoration list skips its per-call refresh (Patches.DecoListBatchPatch).
        internal static bool Batching;

        private static void AddDeco(scnEditor ed, ADOFAI.LevelEventType type)
        {
            try
            {
                var dec = ed.AddDecoration(type);   // append at end, returns the new event
                if (dec != null && _icons && _cwd != 0) DecoFolders.Put(ed, dec, _cwd);   // made in the open folder
                ed.UpdateDecorationObjects();
                // A fresh deco is untagged and tag folders start COLLAPSED — without this the
                // new item (and its inspector) is invisible and the add looks like a no-op.
                if (dec != null) { ExpandFor(ed, dec); SelectOnly(ed, dec); }
            }
            catch (Exception ex) { SapphireLog.Log("Deco add failed: " + ex.Message); }
            _sig = 0;
        }

        // DuplicateDecorations() -> MultiCopyDecorations() + PasteDecorations(true): it copies what
        // the game has selected and ends with the copies selected, so re-assert ours first and
        // read the copies back after. One copy also gets its folder opened and the inspector.
        private static void DuplicateDeco(scnEditor ed)
        {
            if (_sel.Count == 0) return;
            try
            {
                ApplySelection(ed, false);
                ed.DuplicateDecorations();
                _sel.Clear();
                foreach (var e in ed.selectedDecorations) if (e != null) _sel.Add(e);
                if (_sel.Count == 1) foreach (var e in _sel) { _anchor = e; ExpandFor(ed, e); EditorDecoInspector.Show(e); }
            }
            catch (Exception ex) { SapphireLog.Log("Deco duplicate failed: " + ex.Message); }
            _sig = 0;
        }

        private static void DeleteDeco(scnEditor ed)
        {
            if (_sel.Count == 0) return;
            try
            {
                // The game deletes whatever sits in selectedDecorations: re-assert exactly the
                // rows shown selected first, so nothing else goes with them.
                ApplySelection(ed, false);
                ed.DeleteMultiSelectionDecorations();   // same path the game's Delete keybind uses
            }
            catch (Exception ex) { SapphireLog.Log("Deco delete failed: " + ex.Message); }
            _sel.Clear(); _anchor = null;
            EditorDecoInspector.Close();
            _sig = 0;
        }

        private static float RenderDecoBrowser(scnEditor ed, float y)
        {
            var decos = DecoList(ed);
            _sel.Clear();
            try { foreach (var e in ed.selectedDecorations) if (e != null) _sel.Add(e); } catch { }
            _vis.Clear();
            _cols = 1;
            // a folder an undo (or another level) took away can't stay open, picked or renaming
            if (_cwd != 0 && DecoFolders.Get(ed, _cwd) == null) { _cwd = 0; _vdir = null; }
            if (DecoFolders.Get(ed, _selFolder) == null) _selFolder = 0;
            if (DecoFolders.Get(ed, _renaming) == null) _renaming = 0;
            Index(ed, decos);
            // selecting something outside the picked folder (say, in the scene) unpicks it
            if (_selFolder != 0)
            {
                var inside = new HashSet<LevelEvent>(Events(decos, Deep(_selFolder)));
                foreach (var e in _sel) if (!inside.Contains(e)) { _selFolder = 0; break; }
            }
            bool hasSel = _sel.Count > 0, folderSel = _selFolder != 0, live = hasSel || folderSel;

            float w = _ctx.PanelW - Pad * 2f;
            Action<string> commitSearch = sv => { _search = (sv ?? "").Trim(); _sig = 0; };
            // Add is a type picker, not an image-only button — image/text/object/particle all
            // route through the same scnEditor.AddDecoration(type).
            var types = AddableDecoTypes();
            var typeLabels = new List<string>(types.Count);
            foreach (var t in types) typeLabels.Add(DecoTypeName(t));
            y = Theme.Panels.DecoToolbar(_content, _ctx.PanelW, y, new EditorPanels.DecoBar
            {
                Search = _search,
                Find = commitSearch,
                // a list on focus alone lay over ← and turned a back click into a "beat" search
                Bind = sf => UI.TagComplete.Bind(sf, () =>
                {
                    var l = new List<string>();
                    var all = DecoList(scnEditor.instance);
                    if (all != null) foreach (var d in all) l.Add(DecoFolders.Strip(UI.TagComplete.Str(d, "tag")));
                    return l;
                }, commitSearch, false),
                Live = live,
                FolderPicked = folderSel,
                Icons = _icons,
                ByTag = _byTag,
                NameTag = _nameTag,
                Add = cell => UI.EditorDropdown.Open(cell, typeLabels, 0, i => AddDeco(ed, types[i])),
                Duplicate = () => DuplicateDeco(ed),
                // A picked user folder is deleted as a folder (its contents move up), not its decorations.
                Delete = () => { if (_selFolder != 0) DeleteFolder(ed); else DeleteDeco(ed); },
                ToggleIcons = () => { _icons = !_icons; Go(_cwd, null); _sig = 0; },
                ToggleTags = () => { _byTag = !_byTag; Go(_cwd, null); _sig = 0; },
                ToggleNames = () => { _nameTag = !_nameTag; _sig = 0; },
                NewFolder = () => NewFolder(ed),
                MoveTo = cell => OpenMoveTo(ed, cell),
                Rename = () => { if (_selFolder != 0) { _renaming = _selFolder; _sig = 0; } },
            });

            if ((decos == null || decos.Count == 0) && DecoFolders.Children(ed, 0).Count == 0)
            {
                EventRows.Label(_content, Loc.T("(no decorations)"), Pad, y, w, RowH, Theme.TextMuted);
                return y - RowH - Gap;
            }
            return _icons ? RenderIcons(ed, decos, w, y) : ListLevel(ed, decos, 0, 0f, w, y);
        }

        private static Color Accent(float a) => new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, a);


        // ── what each folder holds, this build ──

        // Decorations the search lets through: directly in each user folder (0 = top level), and
        // anywhere below it (a folder row stands for all of those).
        private static readonly Dictionary<int, List<int>> _here = new Dictionary<int, List<int>>(), _deep = new Dictionary<int, List<int>>();
        private static readonly List<int> NoRows = new List<int>();

        private static void Index(scnEditor ed, List<LevelEvent> decos)
        {
            _here.Clear(); _deep.Clear();
            if (decos == null) return;
            for (int i = 0; i < decos.Count; i++)
            {
                if (decos[i] == null || !Matches(decos[i], i)) continue;
                int f = DecoFolders.Of(ed, decos[i]);
                AddTo(_here, f, i);
                for (int n = 0; f != 0 && n < 64; n++)
                {
                    AddTo(_deep, f, i);
                    var p = DecoFolders.Get(ed, f);
                    f = p != null ? p.Parent : 0;
                }
            }
        }

        private static void AddTo(Dictionary<int, List<int>> d, int k, int i)
        {
            List<int> l;
            if (!d.TryGetValue(k, out l)) { l = new List<int>(); d[k] = l; }
            l.Add(i);
        }

        private static List<int> Here(int f) { List<int> l; return _here.TryGetValue(f, out l) ? l : NoRows; }
        private static List<int> Deep(int f) { List<int> l; return _deep.TryGetValue(f, out l) ? l : NoRows; }
        // searching hides the folders with nothing that matches
        private static bool Shown(int f) => _search.Length == 0 || _deep.ContainsKey(f);

        private static LevelEvent[] Events(List<LevelEvent> decos, List<int> idx)
        {
            var a = new LevelEvent[idx.Count];
            for (int k = 0; k < a.Length; k++) a[k] = decos[idx[k]];
            return a;
        }

        private static int CountSel(LevelEvent[] arr)
        {
            int n = 0;
            foreach (var e in arr) if (_sel.Contains(e)) n++;
            return n;
        }

        // Opens the user folder and every folder above it in the list.
        private static void ExpandUp(scnEditor ed, int f)
        {
            for (int n = 0; f != 0 && n < 64; n++)
            {
                _decoExpanded.Add(UKey(f));
                var p = DecoFolders.Get(ed, f);
                f = p != null ? p.Parent : 0;
            }
        }

        // One level's decorations in the built-in groups, first-seen order: a multitrack's many
        // tile/planet tags go in one Multitracks folder, one group per track, instead of flooding
        // the list; the beat drops' marker and droppers in one Beat drops folder, hidden midspins'
        // stand-in tiles in one Hidden midspins folder. With grouping by tag off, every other
        // decoration is one headerless run (FlatRun) in level order.
        private class Groups
        {
            public readonly List<string> Order = new List<string>(), MtOrder = new List<string>();
            public readonly Dictionary<string, List<int>> Of = new Dictionary<string, List<int>>(), Mt = new Dictionary<string, List<int>>();
            public List<int> MtAll()
            {
                var l = new List<int>();
                foreach (var k in MtOrder) l.AddRange(Mt[k]);
                return l;
            }
        }

        private static Groups GroupLevel(List<LevelEvent> decos, List<int> idx)
        {
            var r = new Groups();
            foreach (int i in idx)
            {
                string tag = DecoTag(decos[i]), mt = MultitrackGroup(decos[i], tag);
                if (mt != null && !r.Of.ContainsKey(MtFolder)) { r.Of[MtFolder] = null; r.Order.Add(MtFolder); }
                var o = mt != null ? r.MtOrder : r.Order;
                var g = mt != null ? r.Mt : r.Of;
                string key = mt ?? GroupKey(tag);
                List<int> lst;
                if (!g.TryGetValue(key, out lst)) { lst = new List<int>(); g[key] = lst; o.Add(key); }
                lst.Add(i);
            }
            // A tag only one decoration carries is no group: it sits loose, after the groups.
            List<int> flat = null;
            for (int k = r.Order.Count - 1; k >= 0; k--)
            {
                string key = r.Order[k];
                if (!IsTagGroup(key) || r.Of[key].Count != 1) continue;
                if (flat == null && !r.Of.TryGetValue(FlatRun, out flat)) { flat = new List<int>(); r.Of[FlatRun] = flat; r.Order.Add(FlatRun); }
                flat.Add(r.Of[key][0]);
                r.Of.Remove(key);
                r.Order.RemoveAt(k);
            }
            if (flat != null) flat.Sort();
            return r;
        }

        private static bool IsTagGroup(string key) => key != MtFolder && key != DropFolder && key != HideMidFolder && key != FlatRun;

        private static string GroupKey(string tag) =>
            BeatDrops.Owns(tag) ? DropFolder : EditorTrackKit.Owns(tag) ? HideMidFolder : _byTag ? tag : FlatRun;

        private static string GroupName(string key) =>
            key == MtFolder ? Loc.T("Multitracks") : key == DropFolder ? Loc.T("Beat drops")
            : key == HideMidFolder ? Loc.T("Hidden midspins") : key.Length == 0 ? Loc.T("(untagged)") : key;

        // \u0001 can't be typed into a tag, so the folder keys never clash with a real tag group.
        private const string MtFolder = "\u0001multitracks", DropFolder = "\u0001beatdrops", HideMidFolder = "\u0001hidemid", FlatRun = "\u0001flat";
        // A user folder's list-expansion key; the built-in groups inside it carry it as a prefix.
        private static string UKey(int id) => "\u0002" + id;
        private static string Pre(int folder) => folder == 0 ? "" : UKey(folder) + "/";

        private static string MultitrackGroup(ADOFAI.LevelEvent evt, string tag)
        {
            int id = MultitrackWriter.IdOf(evt);
            if (id >= 0) return Loc.T("Multitrack") + " " + id;
            return MultitrackLayout.HasToken(tag, MultitrackInsertWriter.Token) ? Loc.T("Inserted hit tiles") : null;
        }

        // Whether tag group g in user folder f holds more than one decoration (one is no group).
        private static bool Shared(scnEditor ed, int f, string g)
        {
            if (!IsTagGroup(g)) return true;
            int n = 0;
            foreach (var d in DecoList(ed))
            {
                string tag = DecoTag(d);
                if (MultitrackGroup(d, tag) == null && GroupKey(tag) == g && DecoFolders.Of(ed, d) == f && ++n > 1) return true;
            }
            return false;
        }

        // Opens what a decoration sits in, so a new or duplicated one is on screen: its folders and
        // group in the list, its folder and group in the icon view.
        private static void ExpandFor(scnEditor ed, ADOFAI.LevelEvent evt)
        {
            int f = DecoFolders.Of(ed, evt);
            ExpandUp(ed, f);
            string tag = DecoTag(evt), mt = MultitrackGroup(evt, tag), g = mt != null ? MtFolder : GroupKey(tag);
            _decoExpanded.Add(Pre(f) + g);
            if (mt != null) _decoExpanded.Add(Pre(f) + MtFolder + mt);
            if (_icons) Go(f, mt != null ? MtFolder + mt : g == FlatRun || !Shared(ed, f, g) ? null : g);
        }

        // ── list view: user folders, then the level's built-in groups, at every level ──

        private static float ListLevel(scnEditor ed, List<LevelEvent> decos, int folder, float indent, float w, float y)
        {
            foreach (var f in DecoFolders.Children(ed, folder))
                if (Shown(f.Id) && UserHeader(ed, decos, f, indent, w, ref y))
                    y = ListLevel(ed, decos, f.Id, indent + 10f, w, y);
            var here = Here(folder);
            if (here.Count == 0) return y;
            var g = GroupLevel(decos, here);
            string pre = Pre(folder);
            foreach (var tag in g.Order)
            {
                if (tag == MtFolder)
                {
                    if (!GroupHeader(Loc.T("Multitracks") + "   (" + g.MtOrder.Count + ")", pre + MtFolder, indent, w, ref y, ed, decos, g.MtAll(), folder))
                        continue;
                    foreach (var k in g.MtOrder)
                        if (GroupHeader(k + "   (" + g.Mt[k].Count + ")", pre + MtFolder + k, indent + 10f, w, ref y, ed, decos, g.Mt[k], folder))
                            y = GroupRows(ed, decos, g.Mt[k], indent + 20f, w, y, folder);
                    continue;
                }
                var lst = g.Of[tag];
                if (tag == FlatRun) { y = GroupRows(ed, decos, lst, indent, w, y, folder); continue; }
                if (GroupHeader(GroupName(tag) + "   (" + lst.Count + ")", pre + tag, indent, w, ref y, ed, decos, lst, folder))
                    y = GroupRows(ed, decos, lst, indent + 10f, w, y, folder);
            }
            return y;
        }

        // A user folder's row: arrow, folder icon, name and how many decorations are in it. Clicking
        // selects them all (and picks the folder for Rename / Delete folder / Move to); a drag onto
        // it moves what's dragged inside.
        private static bool UserHeader(scnEditor ed, List<LevelEvent> decos, DecoFolders.Folder f, float indent, float w, ref float y)
        {
            string key = UKey(f.Id);
            bool expanded = _decoExpanded.Contains(key);
            var deep = Deep(f.Id);
            var arr = Events(decos, deep);
            int n = CountSel(arr), vi = _vis.Count;
            _vis.Add(new VisRow { Key = f.Id, Members = arr });
            float x = Pad + indent, rw = w - indent;
            var hbg = EventRows.Cell(_content, "", x, y, rw, RowH, () => ClickRow(ed, vi), false, TextAnchor.MiddleLeft);
            hbg.color = Theme.Panels.Picked(_selFolder == f.Id ? arr.Length : n, arr.Length);
            _paint.Add(new Paint { G = hbg, M = arr, User = f.Id, Kind = 1 });
            DecoDragSource.Attach(hbg.gameObject, vi);
            DecoDropTarget.Attach(hbg.gameObject, f.Id, hbg);
            Badges(hbg.rectTransform, arr, new Vector2(1f, 0.5f), new Vector2(-6f, 0f), 16f);
            EventRows.Label(_content, expanded ? "▾" : "▸", x + 8f, y, 14f, RowH, Theme.Text);
            FolderIcon(FileBrowserKit.Box(hbg.transform, new Vector2(0f, 0.5f), new Vector2(33f, 0f), 18f), null);
            if (_renaming == f.Id) RenameField(ed, f.Id, f.Name, _content, x + 46f, y, rw - 50f);
            else EventRows.Label(_content, f.Name + "   (" + deep.Count + ")", x + 46f, y, rw - 50f, RowH, Theme.Text);
            // the arrow's own hit area, over the row's left end
            var arrow = EventRows.Cell(_content, "", x, y, 26f, RowH,
                () => { if (!_decoExpanded.Remove(key)) _decoExpanded.Add(key); _sig = 0; }, false);
            arrow.color = new Color(0f, 0f, 0f, 0f);
            DecoDropTarget.Attach(arrow.gameObject, f.Id, hbg);
            y -= RowH + Gap;
            return expanded;
        }

        // Collapsed by default; returns whether it is open. Finder-style: the arrow opens and
        // closes it, the rest of the row selects everything in it.
        private static bool GroupHeader(string label, string key, float indent, float w, ref float y,
                                        scnEditor ed, List<LevelEvent> decos, List<int> members, int level)
        {
            bool expanded = _decoExpanded.Contains(key);
            var arr = Events(decos, members);
            int n = CountSel(arr);
            int vi = _vis.Count;
            _vis.Add(new VisRow { Key = key, Members = arr });
            var hbg = EventRows.Cell(_content, (expanded ? "▾  " : "▸  ") + label, Pad + indent, y, w - indent, RowH,
                () => ClickRow(ed, vi), false, TextAnchor.MiddleLeft);
            hbg.color = Theme.Panels.Picked(n, arr.Length);
            _paint.Add(new Paint { G = hbg, M = arr, Kind = 1 });
            DecoDragSource.Attach(hbg.gameObject, vi);
            DecoDropTarget.Attach(hbg.gameObject, level, hbg);
            Badges(hbg.rectTransform, arr, new Vector2(1f, 0.5f), new Vector2(-6f, 0f), 16f);
            // the arrow's own hit area, over the row's left end
            var arrow = EventRows.Cell(_content, "", Pad + indent, y, 26f, RowH,
                () => { if (!_decoExpanded.Remove(key)) _decoExpanded.Add(key); _sig = 0; }, false);
            arrow.color = new Color(0f, 0f, 0f, 0f);
            y -= RowH + Gap;
            return expanded;
        }

        // Decoration rows; dropping on one drops into the folder it sits in.
        private static float GroupRows(scnEditor ed, List<LevelEvent> decos, List<int> lst, float indent, float w, float y, int level)
        {
            foreach (int i in lst)
            {
                var e = decos[i];
                int vi = _vis.Count;
                _vis.Add(new VisRow { Key = e, Members = new[] { e } });
                var rbg = EventRows.Cell(_content, "    " + DecoLabel(e, i), Pad + indent, y, w - indent, RowH,
                    () => ClickRow(ed, vi), false, TextAnchor.MiddleLeft);
                _paint.Add(new Paint { G = rbg, M = _vis[vi].Members, Kind = 2, Rest = rbg.color });
                if (_sel.Contains(e)) rbg.color = Theme.Selected;
                DecoDragSource.Attach(rbg.gameObject, vi);
                DecoDropTarget.Attach(rbg.gameObject, level, rbg);
                Badges(rbg.rectTransform, _vis[vi].Members, new Vector2(1f, 0.5f), new Vector2(-6f, 0f), 16f);
                UI.HoverTip.Attach(rbg.gameObject, KeyHelp);
                y -= RowH + Gap;
            }
            return y;
        }

        /* Search matches the label the row shows (type, file, tile) plus the tag, so what you
           type is what you see rather than a hidden field nobody knows about. */
        private static bool Matches(ADOFAI.LevelEvent evt, int i)
        {
            if (_search.Length == 0) return true;
            string q = _search.ToLowerInvariant();
            if (DecoTag(evt).ToLowerInvariant().Contains(q)) return true;
            if (DecoLabel(evt, i).ToLowerInvariant().Contains(q)) return true;
            return DecoDataStr(evt, "decorationImage").ToLowerInvariant().Contains(q);
        }

        // ── icon view: one level at a time, like a Finder window ──

        private struct IconItem
        {
            public object Key;              // user folder id, built-in group key, or the decoration
            public string Name;
            public LevelEvent[] Members;
            public LevelEvent Face;         // the thumbnail: the decoration, or a folder's first one
            public int Drop, UserId;        // Drop: the folder a drag onto it lands in (-1: none)
            public bool Folder, Stack;      // Stack: a tag group, drawn as a macOS stack of its first decorations
            public string Glyph;            // a Sapphire group's own icon on its folder, in place of a preview
        }


        private static float RenderIcons(scnEditor ed, List<LevelEvent> decos, float w, float y)
        {
            var g = GroupLevel(decos, Here(_cwd));
            // a group down to one decoration (or none) is gone; a search may only be hiding it
            if (_vdir != null && IsTagGroup(_vdir) && !_vdir.StartsWith(MtFolder, StringComparison.Ordinal)
                && !g.Of.ContainsKey(_vdir) && _search.Length == 0) _vdir = null;
            y = PathBar(ed, w, y);
            var items = new List<IconItem>();
            List<int> lst;
            if (_vdir == null)
            {
                foreach (var f in DecoFolders.Children(ed, _cwd))
                {
                    if (!Shown(f.Id)) continue;
                    var here = Here(f.Id);
                    var deep = Deep(f.Id);
                    items.Add(new IconItem { Key = f.Id, Name = f.Name, Members = Events(decos, deep), Face = First(decos, here.Count > 0 ? here : deep),
                                             Drop = f.Id, UserId = f.Id, Folder = true });
                }
                foreach (var k in g.Order)
                {
                    if (k == FlatRun) continue;
                    var m = k == MtFolder ? g.MtAll() : g.Of[k];
                    bool tagGroup = k != MtFolder && k != DropFolder && k != HideMidFolder;
                    items.Add(new IconItem { Key = k, Name = GroupName(k), Members = Events(decos, m), Face = First(decos, m), Drop = -1,
                                             Folder = true, Stack = tagGroup, Glyph = GroupGlyph(k) });
                }
                if (g.Of.TryGetValue(FlatRun, out lst)) AddFiles(items, decos, lst);
            }
            else if (_vdir == MtFolder)
            {
                foreach (var k in g.MtOrder)
                    items.Add(new IconItem { Key = MtFolder + k, Name = k, Members = Events(decos, g.Mt[k]), Face = First(decos, g.Mt[k]), Drop = -1,
                                             Folder = true, Glyph = GroupGlyph(MtFolder) });
            }
            else if (_vdir.StartsWith(MtFolder, StringComparison.Ordinal))
            {
                if (g.Mt.TryGetValue(_vdir.Substring(MtFolder.Length), out lst)) AddFiles(items, decos, lst);
            }
            else if (g.Of.TryGetValue(_vdir, out lst) && lst != null) AddFiles(items, decos, lst);

            if (items.Count == 0)
            {
                EventRows.Label(_content, _search.Length > 0 ? Loc.T("(no matches)") : Loc.T("(empty folder)"), Pad, y, w, RowH, Theme.TextMuted);
                return y - RowH - Gap;
            }
            var grid = FileBrowserKit.Layout(w);
            _cols = grid.Cols;
            _lazyGrid = grid;
            for (int k = 0; k < items.Count; k++)
            {
                int vi = _vis.Count;
                _vis.Add(new VisRow { Key = items[k].Key, Members = items[k].Members });
                _lazy.Add(new Lazy { It = items[k], Vi = vi, Pos = FileBrowserKit.CellPos(grid, k, Pad, y) });
            }
            return FileBrowserKit.Below(grid, items.Count, y) - Gap;
        }

        private static LevelEvent First(List<LevelEvent> decos, List<int> idx) => idx.Count > 0 ? decos[idx[0]] : null;

        private static void AddFiles(List<IconItem> items, List<LevelEvent> decos, List<int> idx)
        {
            foreach (int i in idx)
                items.Add(new IconItem { Key = decos[i], Name = DecoName(decos[i], i), Members = new[] { decos[i] }, Face = decos[i], Drop = -1 });
        }

        // An icon's name, as Finder names a file: the image's file name, the text, else the tag or type.
        private static string DecoName(LevelEvent evt, int i)
        {
            string img = DecoDataStr(evt, "decorationImage"), txt = DecoDataStr(evt, "decText");
            if (_nameTag && DecoTag(evt).Length > 0) return DecoTag(evt);
            if (img.Length > 0) { try { return System.IO.Path.GetFileName(img); } catch { return img; } }
            if (txt.Length > 0) return "“" + txt.Replace('\n', ' ') + "”";
            string tag = DecoTag(evt);
            return tag.Length > 0 ? tag : DecoType(evt) + " #" + i;
        }

        private static void IconCell(scnEditor ed, IconItem it, int vi, FileBrowserKit.Grid grid, Vector2 pos)
        {
            int n = CountSel(it.Members);
            bool picked = it.UserId != 0 && _selFolder == it.UserId;
            bool renaming = it.UserId != 0 && _renaming == it.UserId;
            var c = FileBrowserKit.IconCell(_content, grid, pos, renaming ? null : it.Name,
                picked || (n > 0 && n == it.Members.Length) ? 2 : n > 0 ? 1 : 0);
            c.Go.name = it.Folder ? "FolderCell" : "DecoCell";
            _paint.Add(new Paint { G = c.Bg, M = it.Members, User = it.UserId, Kind = 0 });
            UI.ClickHandler.Attach(c.Go, () => ClickRow(ed, vi));
            DecoDragSource.Attach(c.Go, vi);
            if (it.Drop >= 0) DecoDropTarget.Attach(c.Go, it.Drop, c.Bg);

            var box = c.Box;
            if (it.Stack) StackIcon(box, it.Members);
            else if (it.Folder) FolderIcon(box, it.Face, it.Glyph);
            else
            {
                DecoPreview.Thumb(box, it.Face, Vector2.zero, grid.Icon);
                if (!it.Face.visible) box.gameObject.AddComponent<CanvasGroup>().alpha = 0.4f;   // hidden: faded, as Finder fades hidden files
                UI.HoverTip.Attach(c.Go, KeyHelp);
            }
            Badges(box, it.Members, new Vector2(1f, 1f), new Vector2(2f, 2f), 18f);
            if (renaming) RenameField(ed, it.UserId, it.Name, (RectTransform)c.Go.transform, 1f, -FileBrowserKit.NameTop(grid), grid.Cw - 2f);
        }



        // A tag group as a macOS stack of its first decorations' thumbnails.
        private static void StackIcon(RectTransform box, LevelEvent[] members) =>
            FileBrowserKit.CardStack(box, members.Length, (card, k, c) => DecoPreview.Thumb(card, members[k], new Vector2(0f, -c * 0.05f), c * 0.9f));

        private static readonly Color FolderGlyph = new Color(0.23f, 0.49f, 0.75f, 1f);

        // Sapphire's own groups wear an icon, like a macOS system folder, so they never pass for a user folder.
        private static string GroupGlyph(string key) =>
            key == MtFolder ? "folder_multitrack" : key == DropFolder ? "folder_beatdrop" : key == HideMidFolder ? "folder_hiddenmid" : null;

        // A macOS-style folder (FileBrowserKit.FolderShape), and on the front a small preview of
        // what's inside, like an app's icon on its folder.
        private static void FolderIcon(RectTransform box, LevelEvent face, string glyph = null)
        {
            float s = box.sizeDelta.x;
            var front = FileBrowserKit.FolderShape(box);
            float fh = s * 0.56f;
            if (glyph != null) { PanelKit.Icon(front.gameObject, glyph, FolderGlyph, fh * 0.62f); return; }
            if (face == null || s < 32f) return;
            DecoPreview.Thumb(front, face, new Vector2(0f, -fh * 0.15f), fh * 0.7f);
        }


        // ── where the icon view is: back / forward / up, and the path as one editable field ──

        private struct Place { public int Cwd; public string Vdir; }
        private static readonly List<Place> _hist = new List<Place> { new Place() };
        private static int _histAt, _submitFrame = -1;
        private static string _pathErr;   // a typed path that leads nowhere: kept in the field, red border
        private const string PathSep = " / ";

        // Browser-style: ← → step through the places visited, ↑ goes up one level and takes a drop
        // (moving it out of the folder shown, into the one above), and Enter in the field goes to
        // the typed path.
        private static float PathBar(scnEditor ed, float w, float y)
        {
            const float bw = 26f;
            string full = PathText(ed);
            var p = FileBrowserKit.PathBar(_content, Pad, y, w, _histAt > 0, _histAt < _hist.Count - 1, _cwd != 0 || _vdir != null,
                () => Step(ed, -1), () => Step(ed, 1), () => Up(ed), _pathErr ?? full, v => PathEdited(v),
                Loc.T("Up one level · drop here to move out of this folder"));
            var cur = DecoFolders.Get(ed, _cwd);
            if (cur != null) DecoDropTarget.Attach(p.Up.gameObject, cur.Parent, p.Up);
            float x = Pad + (bw + Gap) * 3f;
            var f = p.Field;
            if (f == null) return y - RowH - Gap * 2f;
            f.onSubmit.AddListener(v => PathSubmit(ed, v));
            // too long for the field: its front gives way to "…" (InputRow pads the text 7 px a side);
            // clicking in edits the whole path, and hovering shows it
            string shown = _pathErr == null ? FileBrowserKit.FitFront(f.textComponent, full, Pad + w - x - 14f) : full;
            if (shown != full)
            {
                f.text = shown;
                f.onSelect.AddListener(_ => f.text = full);
                UI.HoverTip.Attach(f.gameObject, full);
            }
            if (_pathErr != null)
            {
                var bg = f.GetComponent<RoundedRectGraphic>();
                if (bg != null) { bg.BorderWidth = 1.5f; bg.BorderColor = Theme.DangerText; }
                try { EventSystem.current.SetSelectedGameObject(f.gameObject); f.ActivateInputField(); } catch { }
            }
            return y - RowH - Gap * 2f;
        }

        private static string PathText(scnEditor ed)
        {
            string s = Loc.T("Decorations");
            if (_cwd != 0) s += PathSep + DecoFolders.PathOf(ed, _cwd);
            if (_vdir == null) return s;
            bool track = _vdir.StartsWith(MtFolder, StringComparison.Ordinal) && _vdir.Length > MtFolder.Length;
            s += PathSep + GroupName(track ? MtFolder : _vdir);
            return track ? s + PathSep + _vdir.Substring(MtFolder.Length) : s;
        }

        private static void PathSubmit(scnEditor ed, string v)
        {
            _submitFrame = Time.frameCount;
            int cwd; string vdir;
            if (ParsePath(ed, v, out cwd, out vdir)) { _pathErr = null; Nav(ed, cwd, vdir); }
            else _pathErr = v;
            _sig = 0;
        }

        // Leaving the field without Enter (clicking away, Esc) puts the current path back.
        private static void PathEdited(string v)
        {
            if (_submitFrame == Time.frameCount) return;
            _pathErr = null;
            _sig = 0;
        }

        // "Decorations / Sky / Clouds", case-insensitive, the leading Decorations optional: user
        // folders first, then at most one built-in group (and, in Multitracks, one track).
        private static bool ParsePath(scnEditor ed, string text, out int cwd, out string vdir)
        {
            cwd = 0; vdir = null;
            var segs = new List<string>();
            foreach (var s in (text ?? "").Split('/')) { var t = s.Trim(); if (t.Length > 0) segs.Add(t); }
            int i = segs.Count > 0 && (Same(segs[0], Loc.T("Decorations")) || Same(segs[0], "Decorations")) ? 1 : 0;
            for (; i < segs.Count; i++)
            {
                string seg = segs[i];
                var child = DecoFolders.Children(ed, cwd).Find(c => Same(c.Name, seg));
                if (child == null) break;
                cwd = child.Id;
            }
            if (i == segs.Count) return true;
            var g = GroupLevel(DecoList(ed), Here(cwd));
            string gs = segs[i];
            string key = g.Order.Find(k => k != FlatRun && Same(GroupName(k), gs));
            if (key == null) return false;
            vdir = key;
            if (++i == segs.Count) return true;
            if (key != MtFolder || i != segs.Count - 1) return false;
            string ts = segs[i];
            string trk = g.MtOrder.Find(k => Same(k, ts));
            if (trk == null) return false;
            vdir = MtFolder + trk;
            return true;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

        // Moves the icon view; a new place goes on the history, dropping anything ahead of it.
        private static void Go(int cwd, string vdir)
        {
            if (_cwd == cwd && _vdir == vdir) return;
            _cwd = cwd; _vdir = vdir; _scroll = 0f; _pathErr = null; _sig = 0;
            if (_histAt < _hist.Count - 1) _hist.RemoveRange(_histAt + 1, _hist.Count - _histAt - 1);
            _hist.Add(new Place { Cwd = cwd, Vdir = vdir });
            if (_hist.Count > 50) _hist.RemoveAt(0);
            _histAt = _hist.Count - 1;
        }

        // Going into a folder (or back up) starts with nothing selected, as in Finder.
        private static void Nav(scnEditor ed, int folder, string vdir)
        {
            Go(folder, vdir);
            _selFolder = 0;
            _sel.Clear(); _anchor = null;
            ApplySelection(ed, true);
        }

        private static void Step(scnEditor ed, int d)
        {
            int i = _histAt + d;
            if (i < 0 || i >= _hist.Count) return;
            _histAt = i;
            _cwd = _hist[i].Cwd; _vdir = _hist[i].Vdir; _scroll = 0f; _pathErr = null; _selFolder = 0;
            _sel.Clear(); _anchor = null;
            ApplySelection(ed, true);
        }

        // Out of a track to Multitracks, out of a built-in group to its folder, else to the folder above.
        private static void Up(scnEditor ed)
        {
            if (_vdir != null)
                Nav(ed, _cwd, _vdir.StartsWith(MtFolder, StringComparison.Ordinal) && _vdir.Length > MtFolder.Length ? MtFolder : null);
            else if (_cwd != 0)
            {
                var f = DecoFolders.Get(ed, _cwd);
                Nav(ed, f != null ? f.Parent : 0, null);
            }
        }

        // ── folder verbs (each one undo step) ──

        private static void NewFolder(scnEditor ed)
        {
            int parent = _icons ? _cwd : _selFolder;
            int id;
            using (new SaveStateScope(ed))
                id = DecoFolders.Create(ed, parent, DecoFolders.UniqueName(ed, parent, Loc.T("untitled folder")));
            Go(_cwd, null);
            ExpandUp(ed, parent);
            _renaming = id;   // named in place right away, as in Finder
            _sig = 0;
        }

        // The folder's name, editable in place: Enter or clicking away renames, Esc keeps the name.
        private static void RenameField(scnEditor ed, int id, string name, RectTransform parent, float x, float y, float w)
        {
            var field = EventRows.InputRow(parent, x, y, w, name, v => CommitRename(ed, id, v));
            if (field == null) return;
            try { EventSystem.current.SetSelectedGameObject(field.gameObject); field.ActivateInputField(); } catch { }
        }

        private static void CommitRename(scnEditor ed, int id, string text)
        {
            if (_renaming != id) return;
            _renaming = 0; _renameEnd = Time.frameCount; _sig = 0;
            var f = DecoFolders.Get(ed, id);
            text = (text ?? "").Trim();
            if (f == null || text.Length == 0 || text == f.Name) return;
            using (new SaveStateScope(ed)) DecoFolders.Rename(ed, id, text);
        }

        private static void DeleteFolder(scnEditor ed)
        {
            int id = _selFolder;
            _selFolder = 0; _sig = 0;
            if (DecoFolders.Get(ed, id) == null) return;
            using (new SaveStateScope(ed)) DecoFolders.Delete(ed, id);
        }

        // Every folder but the moving one and those inside it; the picked folder moves as a whole,
        // otherwise the selected decorations do.
        private static void OpenMoveTo(scnEditor ed, RectTransform trigger)
        {
            int moving = _selFolder;
            if (moving == 0 && _sel.Count == 0) return;
            var ids = new List<int> { 0 };
            foreach (int id in DecoFolders.Tree(ed))
                if (moving == 0 || !DecoFolders.IsWithin(ed, id, moving)) ids.Add(id);
            var labels = new List<string>(ids.Count);
            foreach (int id in ids) labels.Add(id == 0 ? Loc.T("Top level") : DecoFolders.PathOf(ed, id));
            var decos = new List<LevelEvent>(_sel);
            var mf = DecoFolders.Get(ed, moving);
            int cur = mf != null ? mf.Parent : decos.Count > 0 ? DecoFolders.Of(ed, decos[0]) : 0;
            UI.EditorDropdown.Open(trigger, labels, ids.IndexOf(cur), i =>
            {
                if (moving != 0) MoveFolder(ed, moving, ids[i]);
                else MoveDecos(ed, decos, ids[i]);
            });
        }

        private static void MoveDecos(scnEditor ed, List<LevelEvent> decos, int target)
        {
            var move = decos.FindAll(e => e != null && DecoFolders.Of(ed, e) != target);
            if (move.Count == 0) return;
            using (new SaveStateScope(ed))
                foreach (var e in move) DecoFolders.Put(ed, e, target);
            _sig = 0;
        }

        private static void MoveFolder(scnEditor ed, int id, int target)
        {
            var f = DecoFolders.Get(ed, id);
            if (f == null || f.Parent == target || DecoFolders.IsWithin(ed, target, id)) return;
            using (new SaveStateScope(ed)) DecoFolders.Move(ed, id, target);
            _sig = 0;
        }

        // ── drag & drop into folders ──
        // ── lock / hide: the game's own per-decoration flags, saved with the level ──

        private static string KeyHelp() => Loc.T("L: lock / unlock · H: hide / show · right-click: menu");

        private static List<LevelEvent> Targets(scnEditor ed)
        {
            var l = new List<LevelEvent>();
            try { foreach (var e in ed.selectedDecorations) if (e != null) l.Add(e); } catch { }
            return l;
        }

        // Any unlocked: lock them all, else unlock, as the game's own lock key does. No undo, like
        // the game's lock and eye buttons.
        private static void ToggleLock(scnEditor ed)
        {
            var l = Targets(ed);
            if (l.Count == 0) return;
            bool to = l.Exists(e => !e.locked);
            foreach (var e in l) ed.LockEvent(e, to);
            SapphireLog.Log("[deco] lock " + l.Count + " -> " + to);
            _sig = 0;
        }

        // Any shown: hide them all, else show.
        private static void ToggleHide(scnEditor ed)
        {
            var l = Targets(ed);
            if (l.Count == 0) return;
            bool show = !l.Exists(e => e.visible);
            // UpdateEventVisibility reads the scene object without a null check: one missing must not stop the rest.
            foreach (var e in l) { try { ed.ShowEvent(e, show); } catch { } }
            SapphireLog.Log("[deco] show " + l.Count + " -> " + show);
            _sig = 0;
        }

        /* L / H act on the selected decorations, the browser open or not. Never while typing, with
           a modifier (Shift+L and Alt+H are Sapphire's), or with a tile selected (H is a tile key). */
        private static void TickKeys(scnEditor ed)
        {
            bool lk = Input.GetKeyDown(KeyCode.L), hk = Input.GetKeyDown(KeyCode.H);
            if (!lk && !hk) return;
            if (FieldNav.Typing || UI.ConfirmBox.OwnsKeys) return;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) || Input.GetKey(KeyCode.LeftControl)
                || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)) return;
            try { if (ed.userIsEditingAnInputField || ed.selectedFloors.Count > 0 || ed.selectedDecorations.Count == 0) return; }
            catch { return; }
            if (lk) ToggleLock(ed); else ToggleHide(ed);
        }

        // Right-click on a decoration, group or folder: it becomes the selection (unless already
        // in it), then a menu for the selection.
        private static void OpenContext(scnEditor ed)
        {
            var es = EventSystem.current;
            if (es == null || K.PanelGo == null) return;
            if (!RectTransformUtility.RectangleContainsScreenPoint((RectTransform)K.PanelGo.transform, Input.mousePosition, null)) return;
            EditorTileMenu.CloseStale();   // its canvas goes inactive at once, so the raycast passes through
            _hits.Clear();
            es.RaycastAll(new PointerEventData(es) { position = Input.mousePosition }, _hits);
            if (_hits.Count == 0 || _hits[0].gameObject == null || !_hits[0].gameObject.transform.IsChildOf(K.PanelGo.transform)) return;
            var src = _hits[0].gameObject.GetComponentInParent<DecoDragSource>();
            if (src == null) return;
            SelectRow(ed, src.Row);
            var l = Targets(ed);
            if (l.Count == 0) return;
            bool lockTo = l.Exists(e => !e.locked), hideTo = l.Exists(e => e.visible);
            EditorTileMenu.Open(Input.mousePosition, new List<KeyValuePair<string, Action>>
            {
                new KeyValuePair<string, Action>(Loc.T(lockTo ? "Lock" : "Unlock"), () => ToggleLock(ed)),
                new KeyValuePair<string, Action>(Loc.T(hideTo ? "Hide" : "Show"), () => ToggleHide(ed)),
                new KeyValuePair<string, Action>(Loc.T("Edit settings"), () => { var l0 = Lead(); if (l0 != null) EditorDecoInspector.Show(l0); }),
            }, new[] { "L", "H", "Enter" });
        }

        // As in Finder, acting on something unselected (a drag, a right-click) selects just it first.
        private static void SelectRow(scnEditor ed, int vi)
        {
            if (vi < 0 || vi >= _vis.Count) return;
            var row = _vis[vi];
            int folder = row.Key is int ? (int)row.Key : 0;
            bool all = row.Members.Length > 0;
            foreach (var e in row.Members) if (!_sel.Contains(e)) { all = false; break; }
            if (folder != 0 ? _selFolder != folder : !all)
            {
                _sel.Clear();
                foreach (var e in row.Members) _sel.Add(e);
                _anchor = row.Key; _selFolder = folder;
                ApplySelection(ed, false);
            }
            _cursor = row.Key;
        }

        /* Arrow keys move the selection as in Finder: a row in the list; a cell (Left / Right) or a
           grid row (Up / Down) in the icon view. Shift extends from the anchor. Only with no tile
           selected (the game's own arrows act on tiles) and nothing else taking keys. */
        private static void TickArrows(scnEditor ed)
        {
            int dx = !_icons ? 0 : Input.GetKeyDown(KeyCode.RightArrow) ? 1 : Input.GetKeyDown(KeyCode.LeftArrow) ? -1 : 0;
            int dy = Input.GetKeyDown(KeyCode.DownArrow) ? 1 : Input.GetKeyDown(KeyCode.UpArrow) ? -1 : 0;
            if ((dx == 0 && dy == 0) || !KeysFree(ed)) return;
            int at = CursorRow();
            int to;
            if (at < 0) to = dx + dy > 0 ? 0 : _vis.Count - 1;   // nothing picked: Down / Right start at the top
            else
            {
                to = at + dx + dy * _cols;
                // Down from the row above a short last row lands on its last cell
                if (dy > 0 && to >= _vis.Count && at / _cols < (_vis.Count - 1) / _cols) to = _vis.Count - 1;
                if (to < 0 || to >= _vis.Count) return;
            }
            ClickRow(ed, to);
            _reveal = _vis[to].Key;
        }

        // Enter opens the row the arrows are on, as a double-click does: a folder or group goes in
        // (icon view) or expands (list), a decoration opens its inspector.
        private static void TickEnter(scnEditor ed)
        {
            if (!Input.GetKeyDown(KeyCode.Return) && !Input.GetKeyDown(KeyCode.KeypadEnter)) return;
            if (_renameEnd == Time.frameCount || !KeysFree(ed)) return;
            int at = CursorRow();
            if (at >= 0) OpenRow(ed, at);
        }

        // Nothing else takes the key and no tile is selected (the game's own arrows and our Enter
        // stamp act on tiles).
        private static bool KeysFree(scnEditor ed)
        {
            if (_vis.Count == 0 || _dragging || _marquee || _renaming != 0) return false;
            if (FieldNav.Typing || UI.ConfirmBox.OwnsKeys || UI.EditorDropdown.IsOpen || EditorTileMenu.OwnsEsc || EditorEventPanel.OwnsArrows()) return false;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftAlt)
                || Input.GetKey(KeyCode.RightAlt) || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)) return false;
            try { return !ed.userIsEditingAnInputField && ed.selectedFloors.Count == 0; }
            catch { return false; }
        }

        // The cursor's row, else the anchor's, else the first fully selected row; -1 for none.
        private static int CursorRow()
        {
            int at = RowOf(_cursor);
            if (at < 0) at = RowOf(_anchor);
            for (int k = 0; at < 0 && k < _vis.Count; k++)
                if (_vis[k].Members.Length > 0 && CountSel(_vis[k].Members) == _vis[k].Members.Length) at = k;
            return at;
        }

        private static void OpenRow(scnEditor ed, int vi)
        {
            var key = _vis[vi].Key;
            if (key is ADOFAI.LevelEvent e)
            {
                if (_sel.Count > 1 && _sel.Contains(e)) EditorDecoInspector.Show(e);   // all of them, edited together
                else SelectOnly(ed, e);
                return;
            }
            string fk = key is int uf ? UKey(uf) : key as string;
            if (fk == null) return;
            if (_icons) { if (key is int f) Nav(ed, f, null); else Nav(ed, _cwd, fk); }
            else if (!_decoExpanded.Remove(fk)) _decoExpanded.Add(fk);
            _sig = 0;
        }

        private static int RowOf(object key)
        {
            if (key != null)
                for (int k = 0; k < _vis.Count; k++) if (Equals(_vis[k].Key, key)) return k;
            return -1;
        }

        // Scrolls the row asked for into view; a frame after the move, when the old cells are gone.
        private static void Reveal()
        {
            if (_reveal == null || _content == null || _viewport == null) return;
            var key = _reveal;
            _reveal = null;
            for (int k = 0; k < _lazy.Count; k++)
                if (!_lazy[k].Built && Equals(_vis[_lazy[k].Vi].Key, key)) { BuildCell(scnEditor.instance, k); break; }
            _content.GetComponentsInChildren(_mqSrc);
            foreach (var src in _mqSrc)
            {
                if (src.Row < 0 || src.Row >= _vis.Count || !Equals(_vis[src.Row].Key, key)) continue;
                ((RectTransform)src.transform).GetWorldCorners(_corners);
                float bottom = _content.InverseTransformPoint(_corners[0]).y, top = _content.InverseTransformPoint(_corners[1]).y;
                float h = _viewport.rect.height;
                if (top > -_scroll) _scroll = -top;
                else if (bottom < -_scroll - h) _scroll = -bottom - h;
                else return;
                ClampScroll();
                return;
            }
        }

        // Lock and hidden-eye badges, right to left from pos at the parent's anchor corner.
        // A decoration by its own flags; a folder or group when everything in it shares the flag.
        private static void Badges(RectTransform parent, LevelEvent[] members, Vector2 anchor, Vector2 pos, float size)
        {
            if (members == null || members.Length == 0) return;
            bool locked = true, hidden = true;
            foreach (var e in members) { locked &= e.locked; hidden &= !e.visible; }
            float x = pos.x;
            if (locked) { Badge(parent, "lock_closed", anchor, new Vector2(x, pos.y), size); x -= size + 2f; }
            if (hidden) Badge(parent, "tool_vfx", anchor, new Vector2(x, pos.y), size);
        }

        private static void Badge(RectTransform parent, string icon, Vector2 anchor, Vector2 pos, float size)
        {
            var go = new GameObject("Badge", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = anchor;
            r.pivot = new Vector2(1f, anchor.y);
            r.anchoredPosition = new Vector2(pos.x, anchor.y >= 1f ? pos.y : 0f);
            r.sizeDelta = new Vector2(size, size);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = size / 2f;
            bg.color = new Color(0f, 0f, 0f, 0.6f);
            bg.raycastTarget = false;
            // The eye art fills its square, the lock only half of its own: both end up ~60% of the badge.
            PanelKit.Icon(go, icon, Theme.Text, (size - 4f) * (icon == "tool_vfx" ? 0.78f : 1.15f));
        }

        // DecoDragSource starts it; from then on the mouse is followed here and the drop happens
        // on release, so a rebuild that destroys the dragged row can't lose it.
        private static bool _dragging;
        internal static bool Dragging => _dragging || _marquee;
        private static int _dragFolder;   // the user folder being dragged; 0 = the selected decorations are
        private static readonly List<LevelEvent> _dragDecos = new List<LevelEvent>();
        private static GameObject _ghost;
        private static DecoDropTarget _over;
        private static readonly List<RaycastResult> _hits = new List<RaycastResult>();

        internal static void BeginDrag(int vi)
        {
            var ed = scnEditor.instance;
            if (ed == null || vi < 0 || vi >= _vis.Count) return;
            var row = _vis[vi];
            int folder = row.Key is int ? (int)row.Key : 0;
            SelectRow(ed, vi);
            _dragFolder = folder;
            _dragDecos.Clear();
            if (folder == 0) _dragDecos.AddRange(_sel);
            if (folder == 0 && _dragDecos.Count == 0) return;
            _dragging = true;

            var df = DecoFolders.Get(ed, folder);
            string label = df != null ? df.Name
                : _dragDecos.Count == 1 ? DecoName(_dragDecos[0], ed.decorations.IndexOf(_dragDecos[0]))
                : string.Format(Loc.T("{0} decorations"), _dragDecos.Count);
            if (K.CanvasGo == null) return;
            _ghost = new GameObject("DecoDrag", typeof(RectTransform));
            var canvas = (RectTransform)K.CanvasGo.transform;
            _ghost.transform.SetParent(canvas, false);
            _ghost.transform.SetAsLastSibling();
            var gr = (RectTransform)_ghost.transform;
            gr.anchorMin = gr.anchorMax = canvas.pivot;
            gr.pivot = new Vector2(0f, 1f);
            var gbg = _ghost.AddComponent<RoundedRectGraphic>();
            gbg.Radius = UI.Theme.Corner; gbg.color = Accent(0.9f); gbg.raycastTarget = false;
            var t = UIBuilder.Tmp(new GameObject("L", typeof(RectTransform)), label, 11f, TextAnchor.MiddleCenter, Color.white);
            t.rectTransform.SetParent(gr, false);
            t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one;
            t.rectTransform.offsetMin = t.rectTransform.offsetMax = Vector2.zero;
            t.enableWordWrapping = false; t.richText = false; t.raycastTarget = false;
            gr.sizeDelta = new Vector2(Mathf.Min(220f, t.GetPreferredValues(label).x + 16f), 22f);
            TickDrag(ed);
        }

        private static void TickDrag(scnEditor ed)
        {
            if (!_dragging) return;
            var over = DropUnderMouse();
            if (over != _over) { Light(_over, false); _over = over; }
            Light(_over, true);
            if (_ghost != null && K.CanvasGo != null)
            {
                Vector2 lp;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)K.CanvasGo.transform, Input.mousePosition, null, out lp))
                    ((RectTransform)_ghost.transform).anchoredPosition = lp + new Vector2(14f, -8f);
            }
            if (Input.GetMouseButton(0)) return;
            int target = _over != null ? _over.Folder : -1;
            EndDrag();
            if (target < 0 || ed == null) return;
            if (_dragFolder != 0) MoveFolder(ed, _dragFolder, target);
            else MoveDecos(ed, new List<LevelEvent>(_dragDecos), target);
        }

        // Only the topmost thing under the mouse counts, so nothing drops through an overlay.
        private static DecoDropTarget DropUnderMouse()
        {
            var es = EventSystem.current;
            if (es == null) return null;
            _hits.Clear();
            es.RaycastAll(new PointerEventData(es) { position = Input.mousePosition }, _hits);
            return _hits.Count > 0 && _hits[0].gameObject != null ? _hits[0].gameObject.GetComponentInParent<DecoDropTarget>() : null;
        }

        // The target under a drag: tinted and ringed, so a folder tile reads as lit past its icon.
        private static void Light(DecoDropTarget t, bool on)
        {
            if (t == null || t.G == null) return;
            t.G.color = on ? Accent(0.55f) : t.Rest;
            var rr = t.G as RoundedRectGraphic;
            if (rr == null) return;
            float bw = on ? 2f : t.RestBorder;
            if (rr.BorderWidth != bw) rr.BorderWidth = bw;
            if (on && rr.BorderColor != Theme.Accent) rr.BorderColor = Theme.Accent;
        }

        private static void EndDrag()
        {
            Light(_over, false);
            _over = null;
            _dragging = false;
            if (_ghost != null) UnityEngine.Object.Destroy(_ghost);
            _ghost = null;
        }

        // ── rectangle select ────────────────────────────────────────────────
        // A drag that starts on empty space selects everything it touches (a folder or group: all
        // it holds, as a Shift range does); Shift / Ctrl / Cmd adds to the selection held when it began. The start point is kept in content space so it holds
        // while the view scrolls; the box lives on the viewport so a rebuild doesn't take it.
        private static readonly FileBrowserKit.Marquee _mq = new FileBrowserKit.Marquee();
        private static bool _marquee => _mq.Active;
        private static readonly HashSet<LevelEvent> _mqBase = new HashSet<LevelEvent>();
        private static readonly HashSet<LevelEvent> _mqHit = new HashSet<LevelEvent>();
        private static readonly List<DecoDragSource> _mqSrc = new List<DecoDragSource>();
        private static readonly Vector3[] _corners = new Vector3[4];

        internal static void BeginMarquee()
        {
            if (scnEditor.instance == null || _content == null || _viewport == null || _dragging) return;
            bool add = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)
                    || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                    || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
            _mqBase.Clear();
            if (add) _mqBase.UnionWith(_sel);
            _selFolder = 0;
            _cursor = null;
            _mq.Begin(_content, _viewport);
        }

        private static void TickMarquee(scnEditor ed)
        {
            Rect r;
            if (!_mq.Tick(_content, _viewport, ref _scroll, ClampScroll, out r)) return;
            _mqHit.Clear();
            _mqHit.UnionWith(_mqBase);
            _content.GetComponentsInChildren(_mqSrc);
            foreach (var src in _mqSrc)
            {
                if (src.Row < 0 || src.Row >= _vis.Count) continue;
                var st = (RectTransform)src.transform;
                if (FileBrowserKit.Marquee.Touches(r, _content, (st.Find("Box") as RectTransform) ?? st))   // an icon cell by its icon
                    foreach (var e in _vis[src.Row].Members) _mqHit.Add(e);
            }
            if (_mqHit.SetEquals(_sel)) return;
            _sel.Clear();
            _sel.UnionWith(_mqHit);
            _anchor = _cursor = null;
            ApplySelection(ed, true);
        }

        private static void EndMarquee() => _mq.End();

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
            if ((r.sizeDelta - _size).sqrMagnitude > 1f) { _size = r.sizeDelta; _sig = 0; }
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

    // A browser row or icon that can be dragged onto a folder; EditorDecoMenu takes it from there.
    internal class DecoDragSource : MonoBehaviour, IBeginDragHandler, IDragHandler
    {
        public int Row;

        internal static void Attach(GameObject go, int row)
        {
            var s = go.GetComponent<DecoDragSource>() ?? go.AddComponent<DecoDragSource>();
            s.Row = row;
        }

        public void OnBeginDrag(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            e.eligibleForClick = false;   // else the release also clicks, reselecting just this row
            EditorDecoMenu.BeginDrag(Row);
        }

        public void OnDrag(PointerEventData e) { }   // a drag only starts on an IDragHandler
    }

    // Where a drag can land: user folder Folder (0 = top level). G lights up while a drag is over it.
    internal class DecoDropTarget : MonoBehaviour
    {
        public int Folder;
        public Graphic G;
        public Color Rest;
        public float RestBorder;

        internal static void Attach(GameObject go, int folder, Graphic g)
        {
            var t = go.GetComponent<DecoDropTarget>() ?? go.AddComponent<DecoDropTarget>();
            t.Folder = folder; t.G = g; t.Rest = g != null ? g.color : Color.clear;
            var rr = g as RoundedRectGraphic;
            t.RestBorder = rr != null ? rr.BorderWidth : 0f;
        }
    }
}
