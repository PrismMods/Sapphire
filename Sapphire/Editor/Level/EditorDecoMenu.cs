using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Standalone DECORATIONS window — the browser that used to be the level-settings panel's
       seventh tab. Decorations are not a flat settings object like the other six (they are a
       LIST of AddDecoration events with their own selection, tag folders, grid view and add /
       duplicate / delete verbs), so sharing that panel's tab body meant a list view competing
       with six inspector views for the same width and scroll state. It gets its own window; the
       level panel's Decorations rail entry opens it.

       Per-item editing still belongs to EditorDecoInspector — this is the browser only. */
    internal static class EditorDecoMenu
    {
        private static readonly PanelKit K = new PanelKit("SapphireDecoMenu", 903, PanelW, focusable: true);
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
            if (!_open || !inEditor)
            {
                K.Show(false);
                if (!inEditor) _sig = 0;
                // The inspector shows the same snapshot textures; free them once neither is up.
                if (!_open && !EditorDecoInspector.IsOpen) DecoPreview.ReleaseAll();
                return;
            }
            if (K.DockSide == 0 && Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }

            bool dirty = _sig == 0 || !K.Built;
            if (--_scanCd <= 0) { _scanCd = 12; dirty = true; }
            if (dirty)
            {
                bool rebuild = false;
                if (!K.Built) { BuildShell(); rebuild = true; }
                long sig = Sig(ed);
                if (sig != _sig) { _sig = sig; rebuild = true; }
                if (rebuild) BuildContent(ed);
            }

            K.Show(true);
            ClampIntoView();
            TickScroll();
            TickResize();
        }

        internal static void Dispose()
        {
            K.Dispose();
            DecoPreview.ReleaseAll();
            _viewport = null; _content = null;
            _open = false; _sig = 0;
        }

        /* Same throttle as the level panel: hash what is on screen (selection, folder state,
           tags, and the selected item's own data) so a rebuild only happens on a real change. */
        private static long Sig(scnEditor ed)
        {
            long h = 17;
            h = h * 31 + (_decoGrid ? 1 : 0);
            h = h * 31 + _search.GetHashCode();
            try
            {
                var decos = DecoList(ed);
                h = h * 31 + (decos != null ? decos.Count : 0);
                foreach (var t in _decoExpanded) h = h * 31 + t.GetHashCode();
                if (decos != null) for (int i = 0; i < decos.Count; i++) h = h * 31 + DecoTag(decos[i]).GetHashCode();
                // the game's selection is the browser's, so a scene click shows here too
                var sel = ed.selectedDecorations;
                if (sel != null)
                {
                    h = h * 31 + sel.Count;
                    foreach (var e in sel) h = h * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(e);
                    if (sel.Count == 1 && sel[0] != null)
                    {
                        var dd = EditorEvents.EventData(sel[0]);
                        if (dd != null) foreach (var kv in dd) h = h * 31 + (kv.Value != null ? kv.Value.GetHashCode() : 0);
                    }
                }
            }
            catch { }
            return h;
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
                if (ed == null || _sel.Count == 0) return;
                _sel.Clear(); _anchor = null;
                ApplySelection(ed, true);
            });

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
            DecoPreview.Prune(DecoList(ed));
            float y = RenderDecoBrowser(ed, -2f);
            _content.sizeDelta = new Vector2(0f, -y + 6f);
            ClampScroll();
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
        private static bool _decoGrid;       // false = grouped list, true = thumbnail grid
        private static bool _byTag = true;   // false: plain decorations in level order (Sapphire's folders stay)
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

        private static string DecoTag(ADOFAI.LevelEvent evt) => DecoDataStr(evt, "tag");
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
            if (!string.IsNullOrEmpty(img)) name = System.IO.Path.GetFileName(img);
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
            if (dbl && row.Key is string folder)
            {
                if (!_decoExpanded.Remove(folder)) _decoExpanded.Add(folder);
                _sig = 0;
                return;
            }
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

        // inspector: a lone selection retargets an open inspector (open: opens it), else closes it.
        private static void ApplySelection(scnEditor ed, bool inspector, bool open = false)
        {
            try
            {
                ed.DeselectAllDecorations();   // a held Ctrl would otherwise toggle the first one off
                bool first = true;
                foreach (var e in _sel) { ed.SelectDecoration(e, false, false, !first, false); first = false; }
            }
            catch (Exception ex) { SapphireLog.Log("Deco select failed: " + ex.Message); }
            if (inspector)
            {
                ADOFAI.LevelEvent one = null;
                if (_sel.Count == 1) foreach (var e in _sel) one = e;
                if (one == null) EditorDecoInspector.Close();
                else if (open || EditorDecoInspector.IsOpen) EditorDecoInspector.Show(one);
            }
            _sig = 0;
        }

        private static void AddDeco(scnEditor ed, ADOFAI.LevelEventType type)
        {
            try
            {
                var dec = ed.AddDecoration(type);   // append at end, returns the new event
                ed.UpdateDecorationObjects();
                // A fresh deco is untagged and tag folders start COLLAPSED — without this the
                // new item (and its inspector) is invisible and the add looks like a no-op.
                if (dec != null) { ExpandFor(dec); SelectOnly(ed, dec); }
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
                if (_sel.Count == 1) foreach (var e in _sel) { _anchor = e; ExpandFor(e); EditorDecoInspector.Show(e); }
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
            bool hasSel = _sel.Count > 0;

            float w = _ctx.PanelW - Pad * 2f;
            float bw = (w - Gap * 2f) / 3f;
            Action<string> commitSearch = sv => { _search = (sv ?? "").Trim(); _sig = 0; };
            var sf = EventRows.InputRow(_content, Pad, y, w, _search, commitSearch);
            UI.TagComplete.Bind(sf, () =>
            {
                var l = new System.Collections.Generic.List<string>();
                var all = DecoList(scnEditor.instance);
                if (all != null) foreach (var d in all) l.Add(UI.TagComplete.Str(d, "tag"));
                return l;
            }, commitSearch);
            if (sf != null && string.IsNullOrEmpty(_search))
            {
                var ph = UIBuilder.Tmp(new GameObject("PH", typeof(RectTransform)), Loc.T("Search decorations"),
                    12f, TextAnchor.MiddleLeft, new Color(0.5f, 0.5f, 0.55f, 1f));
                var pr = ph.rectTransform;
                pr.SetParent(sf.transform, false);
                pr.anchorMin = Vector2.zero; pr.anchorMax = Vector2.one;
                pr.offsetMin = new Vector2(7f, 0f); pr.offsetMax = new Vector2(-7f, 0f);
                ph.raycastTarget = false;
            }
            y -= RowH + Gap;
            // Add is a type picker, not an image-only button — image/text/object/particle all
            // route through the same scnEditor.AddDecoration(type).
            var types = AddableDecoTypes();
            var typeLabels = new System.Collections.Generic.List<string>(types.Count);
            foreach (var t in types) typeLabels.Add(DecoTypeName(t));
            RoundedRectGraphic addBg = null;
            addBg = EventRows.Cell(_content, Loc.T("+ Decoration") + "  ▾", Pad, y, bw, RowH,
                () => UI.EditorDropdown.Open((RectTransform)addBg.transform, typeLabels, 0,
                    i => AddDeco(ed, types[i])), true);
            EventRows.Cell(_content, Loc.T("Duplicate"), Pad + bw + Gap, y, bw, RowH,
                () => { DuplicateDeco(ed); }, true);
            var delBg = EventRows.Cell(_content, Loc.T("Delete"), Pad + (bw + Gap) * 2f, y, bw, RowH,
                () => DeleteDeco(ed), true);
            // Red like the event panel's deletes; faded when nothing is selected (inert).
            delBg.color = hasSel ? Theme.DangerHover : new Color(1f, 1f, 1f, 0.03f);
            var delTxt = delBg.GetComponentInChildren<TMPro.TMP_Text>();
            if (delTxt != null) delTxt.color = hasSel ? Theme.DangerText : new Color(1f, 0.48f, 0.48f, 0.35f);
            y -= RowH + Gap;
            float hw = (w - Gap) / 2f;
            EventRows.Cell(_content, _decoGrid ? Loc.T("View: Grid (thumbnails)") : Loc.T("View: List"), Pad, y, hw, RowH,
                () => { _decoGrid = !_decoGrid; _sig = 0; }, true);
            EventRows.Cell(_content, _byTag ? Loc.T("Group by tags: on") : Loc.T("Group by tags: off"), Pad + hw + Gap, y, hw, RowH,
                () => { _byTag = !_byTag; _sig = 0; }, true);
            y -= RowH + Gap * 2f;

            if (decos == null || decos.Count == 0)
            {
                EventRows.Label(_content, Loc.T("(no decorations)"), Pad, y, w, RowH, Theme.TextMuted);
                return y - RowH - Gap;
            }

            // group indices by tag, preserving first-seen order; a multitrack's many tile/planet
            // tags go in one Multitracks folder, one group per track, instead of flooding the list,
            // and the beat drops' marker and droppers in one Beat drops folder. With grouping by
            // tag off, every other decoration is one headerless run in level order.
            var order = new System.Collections.Generic.List<string>();
            var groups = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>>();
            var mtOrder = new System.Collections.Generic.List<string>();
            var mtGroups = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>>();
            for (int i = 0; i < decos.Count; i++)
            {
                if (!Matches(decos[i], i)) continue;
                string tag = DecoTag(decos[i]);
                string mt = MultitrackGroup(decos[i], tag);
                var o = mt != null ? mtOrder : order;
                var g = mt != null ? mtGroups : groups;
                if (mt != null) { if (!groups.ContainsKey(MtFolder)) { groups[MtFolder] = null; order.Add(MtFolder); } tag = mt; }
                else if (BeatDrops.Owns(tag)) tag = DropFolder;
                else if (EditorTrackKit.Owns(tag)) tag = HideMidFolder;
                else if (!_byTag) tag = FlatRun;
                System.Collections.Generic.List<int> lst;
                if (!g.TryGetValue(tag, out lst)) { lst = new System.Collections.Generic.List<int>(); g[tag] = lst; o.Add(tag); }
                lst.Add(i);
            }

            foreach (var tag in order)
            {
                if (tag == MtFolder)
                {
                    var mtAll = new System.Collections.Generic.List<int>();
                    foreach (var k in mtOrder) mtAll.AddRange(mtGroups[k]);
                    bool open = GroupHeader(Loc.T("Multitracks") + "   (" + mtOrder.Count + ")", MtFolder, 0f, w, ref y, ed, decos, mtAll);
                    if (!open) continue;
                    foreach (var k in mtOrder)
                        if (GroupHeader(k + "   (" + mtGroups[k].Count + ")", MtFolder + k, 10f, w, ref y, ed, decos, mtGroups[k]))
                            y = Members(ed, decos, mtGroups[k], 20f, w, y);
                    continue;
                }
                var lst = groups[tag];
                if (tag == FlatRun) { y = Members(ed, decos, lst, 0f, w, y); continue; }
                if (tag == DropFolder || tag == HideMidFolder)
                {
                    if (GroupHeader(Loc.T(tag == DropFolder ? "Beat drops" : "Hidden midspins") + "   (" + lst.Count + ")", tag, 0f, w, ref y, ed, decos, lst))
                        y = Members(ed, decos, lst, 10f, w, y);
                    continue;
                }
                if (GroupHeader((tag.Length == 0 ? Loc.T("(untagged)") : tag) + "   (" + lst.Count + ")", tag, 0f, w, ref y, ed, decos, lst))
                    y = Members(ed, decos, lst, 10f, w, y);
            }
            return y;
        }

        // \u0001 can't be typed into a tag, so the folder keys never clash with a real tag group.
        private const string MtFolder = "\u0001multitracks", DropFolder = "\u0001beatdrops", HideMidFolder = "\u0001hidemid", FlatRun = "\u0001flat";

        private static string MultitrackGroup(ADOFAI.LevelEvent evt, string tag)
        {
            int id = MultitrackWriter.IdOf(evt);
            if (id >= 0) return Loc.T("Multitrack") + " " + id;
            return MultitrackLayout.HasToken(tag, MultitrackInsertWriter.Token) ? Loc.T("Inserted hit tiles") : null;
        }

        private static void ExpandFor(ADOFAI.LevelEvent evt)
        {
            string tag = DecoTag(evt), mt = MultitrackGroup(evt, tag);
            if (mt == null) { _decoExpanded.Add(BeatDrops.Owns(tag) ? DropFolder : EditorTrackKit.Owns(tag) ? HideMidFolder : tag); return; }
            _decoExpanded.Add(MtFolder); _decoExpanded.Add(MtFolder + mt);
        }

        // Collapsed by default; returns whether it is open. Finder-style: the arrow opens and
        // closes it, the rest of the row selects everything in it.
        private static bool GroupHeader(string label, string key, float indent, float w, ref float y,
                                        scnEditor ed, System.Collections.Generic.List<ADOFAI.LevelEvent> decos,
                                        System.Collections.Generic.List<int> members)
        {
            bool expanded = _decoExpanded.Contains(key);
            var arr = new ADOFAI.LevelEvent[members.Count];
            int n = 0;
            for (int k = 0; k < arr.Length; k++) { arr[k] = decos[members[k]]; if (_sel.Contains(arr[k])) n++; }
            int vi = _vis.Count;
            _vis.Add(new VisRow { Key = key, Members = arr });
            var hbg = EventRows.Cell(_content, (expanded ? "▾  " : "▸  ") + label, Pad + indent, y, w - indent, RowH,
                () => ClickRow(ed, vi), false, TextAnchor.MiddleLeft);
            hbg.color = n == 0 ? new Color(1f, 1f, 1f, 0.06f)
                : new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, n == arr.Length ? 0.4f : 0.18f);
            // the arrow's own hit area, over the row's left end
            var arrow = EventRows.Cell(_content, "", Pad + indent, y, 26f, RowH,
                () => { if (!_decoExpanded.Remove(key)) _decoExpanded.Add(key); _sig = 0; }, false);
            arrow.color = new Color(0f, 0f, 0f, 0f);
            y -= RowH + Gap;
            return expanded;
        }

        private static float GroupRows(scnEditor ed, System.Collections.Generic.List<ADOFAI.LevelEvent> decos,
                                       System.Collections.Generic.List<int> lst, float indent, float w, float y)
        {
            foreach (int i in lst)
            {
                var e = decos[i];
                int vi = _vis.Count;
                _vis.Add(new VisRow { Key = e, Members = new[] { e } });
                var rbg = EventRows.Cell(_content, "    " + DecoLabel(e, i), Pad + indent, y, w - indent, RowH,
                    () => ClickRow(ed, vi), false, TextAnchor.MiddleLeft);
                if (_sel.Contains(e)) rbg.color = new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.4f);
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

        // List and grid share the folders; only how a folder's decorations show differs.
        private static float Members(scnEditor ed, System.Collections.Generic.List<ADOFAI.LevelEvent> decos,
                                     System.Collections.Generic.List<int> lst, float indent, float w, float y)
            => _decoGrid ? GridRows(ed, decos, lst, indent, w, y) : GroupRows(ed, decos, lst, indent, w, y);

        // One folder's thumbnails (DecoPreview: sprite, live snapshot, or type icon), indented
        // under its header. Click a cell = same select+inspect as the list.
        private static float GridRows(scnEditor ed, System.Collections.Generic.List<ADOFAI.LevelEvent> decos,
                                      System.Collections.Generic.List<int> lst, float indent, float w, float y)
        {
            float gw = w - indent;
            const float gap = 6f, lblH = 16f, target = 76f;
            int cols = Mathf.Max(1, Mathf.FloorToInt((gw + gap) / (target + gap)));
            float cw = (gw - gap * (cols - 1)) / cols;
            float cellH = cw + lblH;   // square thumb + label strip
            for (int k = 0; k < lst.Count; k++)
            {
                int i = lst[k], col = k % cols, row = k / cols;
                var e = decos[i];
                int vi = _vis.Count;
                _vis.Add(new VisRow { Key = e, Members = new[] { e } });
                DecoGridCell(ed, e, vi, Pad + indent + col * (cw + gap), y - row * (cellH + gap), cw, cellH, lblH,
                    _sel.Contains(e));
            }
            int rows = (lst.Count + cols - 1) / cols;
            return y - rows * (cellH + gap) - Gap;
        }

        private static void DecoGridCell(scnEditor ed, ADOFAI.LevelEvent evt, int vi,
            float x, float yTop, float cw, float cellH, float lblH, bool sel)
        {
            var cellGo = new GameObject("DecoCell", typeof(RectTransform));
            cellGo.transform.SetParent(_content, false);
            var cr = (RectTransform)cellGo.transform;
            cr.anchorMin = cr.anchorMax = new Vector2(0f, 1f);
            cr.pivot = new Vector2(0f, 1f);
            cr.anchoredPosition = new Vector2(x, yTop);
            cr.sizeDelta = new Vector2(cw, cellH);
            var bg = cellGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = 5f;
            bg.color = sel ? new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.4f)
                           : new Color(1f, 1f, 1f, 0.05f);
            UI.ClickHandler.Attach(cellGo, () => ClickRow(ed, vi));

            // thumbnail (square, top of the cell)
            float pad = 5f, thumb = cw - pad * 2f;
            int kind = DecoPreview.Thumb(cellGo.transform, evt, new Vector2(0f, -pad), thumb);
            bool sp = kind == 1;

            // label strip (type + name), one line, ellipsis-ish via truncation in DecoLabel
            var lblGo = new GameObject("Lbl", typeof(RectTransform));
            lblGo.transform.SetParent(cellGo.transform, false);
            var lr = (RectTransform)lblGo.transform;
            lr.anchorMin = new Vector2(0f, 0f); lr.anchorMax = new Vector2(1f, 0f);
            lr.pivot = new Vector2(0.5f, 0f);
            lr.offsetMin = new Vector2(3f, 1f); lr.offsetMax = new Vector2(-3f, lblH);
            var lbl = lblGo.AddComponent<TextMeshProUGUI>();
            lbl.font = UI.Theme.TmpFont;
            lbl.fontSize = 9.5f;
            lbl.color = kind != 0 ? new Color(0.85f, 0.85f, 0.88f, 1f) : Theme.TextMuted;
            lbl.alignment = TextAlignmentOptions.Center;
            lbl.enableWordWrapping = false;
            lbl.overflowMode = TextOverflowModes.Ellipsis;
            lbl.raycastTarget = false;
            lbl.text = sp ? System.IO.Path.GetFileName(DecoDataStr(evt, "decorationImage")) : DecoType(evt);
        }

        // ── scroll / resize / clamp ─────────────────────────────────────────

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
}
