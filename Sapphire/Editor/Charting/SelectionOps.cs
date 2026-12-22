using System;
using System.Collections.Generic;
using System.IO;
using ADOFAI;
using UnityEngine;

namespace Sapphire
{
    /* The multi-selection menu's verbs. Copy and cut are the game's own. Duplicate, repeat and
       restore go through the game's floor clipboard (MultiCopyFloors fills it with FloorData,
       PasteFloors inserts it after the one selected tile), and the user's own clipboard is put
       back afterwards. Safe delete writes what it removes to a file first, so it can come back
       in a later session too. */
    internal static class SelectionOps
    {
        internal static void Copy(scnEditor ed) => ed.MultiCopyFloors(false);
        internal static void Cut(scnEditor ed) => ed.MultiCutFloors();

        // ── tiles / events / both ───────────────────────────────────────────
        /* What a copy, cut, paste or delete takes. The clipboard stays the game's: a tiles-only copy
           strips the events from it, an events-only copy keeps the tiles (FloorData needs a
           direction) but is remembered, so Ctrl+V pastes just its events, as Ctrl+Shift+V would. A
           tiles-only cut or delete keeps the removed tiles' events at their tile numbers, on the
           tiles that move up into the gap, so a re-drawn path picks them back up. */
        internal enum Part { Both, Tiles, Events }

        private static int _eventsClip;       // the clipboard's stamp while it is an events-only copy
        internal static bool Explicit;        // a menu paste runs the game's action: the paste patches stand down

        private static int ClipStamp(scnEditor ed)
        {
            var c = ed.clipboard;
            return c == null || c.Count == 0 ? 0 : c.Count * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c[0]);
        }

        internal static void Copy(scnEditor ed, Part p)
        {
            if (!Span(ed, out _, out _)) { Say(ed, Loc.T("Nothing selected")); return; }
            ed.MultiCopyFloors(false);
            if (p == Part.Tiles) StripClip(ed);
            _eventsClip = p == Part.Events ? ClipStamp(ed) : 0;
        }

        internal static void Cut(scnEditor ed, Part p)
        {
            if (p == Part.Both) { if (CanEdit(ed, out _, out _)) { _eventsClip = 0; ed.MultiCutFloors(); } return; }
            if (p == Part.Events ? !Span(ed, out _, out _) : !CanEdit(ed, out _, out _)) return;
            Copy(ed, p);
            Delete(ed, p);
        }

        internal static void Delete(scnEditor ed, Part p)
        {
            if (p == Part.Both) { SafeDelete(ed); return; }
            if (p == Part.Events)
            {
                if (!Span(ed, out int a, out int b)) { Say(ed, Loc.T("Nothing selected")); return; }
                int n;
                using (new SaveStateScope(ed))
                {
                    n = ed.events.RemoveAll(e => e != null && e.floor >= a && e.floor <= b);
                    Refresh(ed);
                }
                Say(ed, string.Format(Loc.T("{0} events removed"), n));
                return;
            }
            if (!CanEdit(ed, out int first, out int last)) return;
            if (first == 0) { Say(ed, Loc.T("The first tile cannot be deleted")); return; }
            using (new SaveStateScope(ed))
            {
                // Out of the list first, or the game's delete takes them with their tiles.
                var kept = ed.events.FindAll(e => e != null && e.floor >= first && e.floor <= last);
                ed.events.RemoveAll(e => e != null && e.floor >= first && e.floor <= last);
                ed.DeleteMultiSelection(false);
                int max = ed.floors.Count - 1;
                foreach (var e in kept) { e.floor = Math.Min(e.floor, max); ed.events.Add(e); }
                Refresh(ed);
            }
        }

        internal static void Paste(scnEditor ed, Part p)
        {
            if (ed.clipboard == null || ed.clipboard.Count == 0 || ed.clipboardContent != scnEditor.ClipboardContent.Floors)
            { Say(ed, Loc.T("Nothing to paste")); return; }
            if (ed.SelectionIsEmpty()) { Say(ed, Loc.T("Nothing selected")); return; }
            if (p == Part.Events) { Run(ed, new ADOFAI.Editor.Actions.PasteEventsEditorAction(false)); return; }
            if (p == Part.Both) { Run(ed, new ADOFAI.Editor.Actions.PasteFloorEditorAction()); return; }
            var keep = SaveClip(ed, out var content);
            try { StripClip(ed); Run(ed, new ADOFAI.Editor.Actions.PasteFloorEditorAction()); }
            finally { RestoreClip(ed, keep, content); }
        }

        // Ctrl+V while the clipboard is an events-only copy: paste its events, not its tiles.
        internal static bool PasteEventsCopy(scnEditor ed)
        {
            if (Explicit || _eventsClip == 0 || ed == null) return false;
            if (ClipStamp(ed) != _eventsClip) { _eventsClip = 0; return false; }
            Run(ed, new ADOFAI.Editor.Actions.PasteEventsEditorAction(false));
            return true;
        }

        private static void Run(scnEditor ed, ADOFAI.Editor.Actions.EditorAction a)
        {
            Explicit = true;
            try { a.Execute(ed); }
            finally { Explicit = false; }
        }

        private static void StripClip(scnEditor ed)
        {
            var c = ed.clipboard;
            for (int i = 0; i < c.Count; i++)
                if (c[i] is scnEditor.FloorData fd)
                {
                    fd.levelEventData = new List<LevelEvent>();
                    fd.attachedDecorations = new List<LevelEvent>();
                    c[i] = fd;
                }
        }

        private static void Refresh(scnEditor ed)
        {
            try { ed.ApplyEventsToFloors(); } catch { }
            try { ed.RemakePath(true, true); } catch { }
        }

        // Selections are contiguous spans (click + shift-click).
        private static bool Span(scnEditor ed, out int first, out int last)
        {
            first = int.MaxValue; last = -1;
            try { foreach (var f in ed.selectedFloors) if (f != null) { first = Math.Min(first, f.seqID); last = Math.Max(last, f.seqID); } }
            catch { }
            return last >= 0;
        }

        private static bool CanEdit(scnEditor ed, out int first, out int last)
        {
            if (!Span(ed, out first, out last)) { Say(ed, Loc.T("Nothing selected")); return false; }
            if (ed.lockPathEditing) { Say(ed, Loc.T("Path editing is locked")); return false; }
            return true;
        }

        // ── game clipboard ──────────────────────────────────────────────────

        private static List<object> SaveClip(scnEditor ed, out scnEditor.ClipboardContent content)
        {
            content = ed.clipboardContent;
            return new List<object>(ed.clipboard);
        }

        private static void RestoreClip(scnEditor ed, List<object> items, scnEditor.ClipboardContent content)
        {
            ed.clipboard.Clear();
            ed.clipboard.AddRange(items);
            ed.clipboardContent = content;
        }

        private static List<scnEditor.FloorData> CopySpan(scnEditor ed)
        {
            ed.MultiCopyFloors(false);
            var l = new List<scnEditor.FloorData>();
            foreach (var o in ed.clipboard) if (o is scnEditor.FloorData fd) l.Add(fd);
            return l;
        }

        // Inserts `data` after tile `seq`; false when the game refused (no tiles were added).
        private static bool PasteAfter(scnEditor ed, int seq, List<scnEditor.FloorData> data, bool decorations)
        {
            ed.clipboard.Clear();
            foreach (var d in data) ed.clipboard.Add(d);
            ed.clipboardContent = scnEditor.ClipboardContent.Floors;
            int before = ed.floors.Count;
            ed.SelectFloor(ed.floors[seq], false);
            ed.PasteFloors(decorations);
            return ed.floors.Count == before + data.Count;
        }

        // ── duplicate / repeat ──────────────────────────────────────────────

        internal static void Duplicate(scnEditor ed) => Repeat(ed, 1, true, 0.0);

        /* `count` more copies of the span right after it. Without events the copies are bare
           tiles; `rotate` turns copy k by k × rotate degrees (the Magic Shape idea), midspins
           excepted. One undo step for the lot. */
        internal static void Repeat(scnEditor ed, int count, bool events, double rotate)
        {
            if (!CanEdit(ed, out int first, out int last)) return;
            if (Math.Abs(rotate) > 1e-9 && ADOBase.lm.isOldLevel) { Say(ed, Loc.T("Rotating copies needs an angle-based level")); return; }
            count = Mathf.Clamp(count, 1, 64);
            int n = last - first + 1, made = 0;
            var keep = SaveClip(ed, out var content);
            try
            {
                using (new SaveStateScope(ed))
                {
                    var unit = CopySpan(ed);
                    if (unit.Count != n) { Say(ed, Loc.T("Couldn't copy the selection")); return; }
                    for (int k = 1; k <= count; k++)
                    {
                        if (!PasteAfter(ed, last + (k - 1) * n, Variant(unit, events, rotate * k), false)) break;
                        made++;
                    }
                }
            }
            finally { RestoreClip(ed, keep, content); }
            if (made == 0) return;
            try { ed.MultiSelectFloors(ed.floors[last + 1], ed.floors[last + made * n], true); } catch { }
            if (made < count) Say(ed, string.Format(Loc.T("Stopped after {0} of {1} copies"), made, count));
        }

        private static List<scnEditor.FloorData> Variant(List<scnEditor.FloorData> unit, bool events, double rotate)
        {
            var l = new List<scnEditor.FloorData>(unit.Count);
            foreach (var u in unit)
            {
                var d = u;
                if (!events) { d.levelEventData = new List<LevelEvent>(); d.attachedDecorations = new List<LevelEvent>(); }
                if (Math.Abs(rotate) > 1e-9 && Math.Abs(d.floatDirection - 999f) > 0.01f)
                    d.floatDirection = (float)(((d.floatDirection + rotate) % 360.0 + 360.0) % 360.0);
                l.Add(d);
            }
            return l;
        }

        // ── twirls ──────────────────────────────────────────────────────────

        // A twirl on every selected tile that has none; tiles already twirling keep theirs.
        internal static void AddTwirls(scnEditor ed)
        {
            if (!CanEdit(ed, out int first, out int last)) return;
            int added = 0;
            using (new SaveStateScope(ed))
            {
                for (int i = Math.Max(first, 1); i <= last; i++)
                {
                    bool has = false;
                    foreach (var e in ed.events) if (e != null && e.floor == i && e.eventType == LevelEventType.Twirl) { has = true; break; }
                    if (has) continue;
                    ed.events.Add(new LevelEvent(i, LevelEventType.Twirl));
                    added++;
                }
                if (added > 0) ed.RemakePath(true, true);
            }
            Say(ed, added > 0 ? string.Format(Loc.T("{0} twirls added"), added) : Loc.T("Every selected tile already twirls"));
        }

        // ── safe delete + restore ───────────────────────────────────────────

        private const int StashMax = 20;
        private static List<object> _stash;
        private static string StashPath => Path.Combine(MainClass.ModPath ?? "", "SafeDeletes.json");

        private static List<object> Stash()
        {
            if (_stash != null) return _stash;
            _stash = new List<object>();
            try
            {
                if (File.Exists(StashPath) && GDMiniJSON.Json.Deserialize(File.ReadAllText(StashPath)) is List<object> l) _stash = l;
            }
            catch (Exception ex) { SapphireLog.Log("SelectionOps: stash unreadable: " + ex.Message); }
            // Kept aside: the next delete writes the file anew.
            if (_stash.Count == 0)
                try { if (File.Exists(StashPath) && File.ReadAllText(StashPath).Trim().Length > 2) File.Copy(StashPath, StashPath + ".bad", true); }
                catch (Exception ex) { SapphireLog.Log("SelectionOps: stash not kept: " + ex.Message); }
            return _stash;
        }

        // The only copy of deleted tiles: a crash half way through a write must not lose the others.
        private static void WriteStash(List<object> all)
        {
            string tmp = StashPath + ".tmp";
            File.WriteAllText(tmp, GDMiniJSON.Json.Serialize(all));
            if (File.Exists(StashPath)) File.Replace(tmp, StashPath, null); else File.Move(tmp, StashPath);
        }

        internal static bool HasStash => Stash().Count > 0;

        /* The span, with its events and attached decorations, goes to SafeDeletes.json (newest
           first, last StashMax kept) BEFORE the game deletes it: if the write fails nothing is
           deleted. */
        internal static void SafeDelete(scnEditor ed)
        {
            if (!CanEdit(ed, out int first, out int last)) return;
            if (first == 0) { Say(ed, Loc.T("The first tile cannot be deleted")); return; }
            List<scnEditor.FloorData> data;
            var keep = SaveClip(ed, out var content);
            try { data = CopySpan(ed); }
            finally { RestoreClip(ed, keep, content); }
            if (data.Count == 0) return;

            var tiles = new List<object>();
            foreach (var d in data)
                tiles.Add(new Dictionary<string, object>
                {
                    ["angle"] = (double)d.floatDirection,
                    ["char"] = d.stringDirection == '\0' ? "" : d.stringDirection.ToString(),
                    ["events"] = Enc(d.levelEventData),
                    ["decorations"] = Enc(d.attachedDecorations),
                });
            var entry = new Dictionary<string, object>
            {
                ["time"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                ["level"] = LevelName(),
                ["tiles"] = tiles,
            };
            var all = Stash();
            all.Insert(0, entry);
            while (all.Count > StashMax) all.RemoveAt(all.Count - 1);
            try { WriteStash(all); }
            catch (Exception ex)
            {
                all.Remove(entry);
                SapphireLog.Log("SelectionOps: stash write failed: " + ex);
                Say(ed, Loc.T("Couldn't save the tiles, so nothing was deleted"));
                return;
            }
            ed.DeleteMultiSelection(false);
            Say(ed, string.Format(Loc.T("{0} tiles deleted · right-click a tile → Restore deleted tiles"), data.Count));
        }

        // Rows for the restore submenu: one per stashed delete, newest first.
        internal static List<KeyValuePair<string, Action>> RestoreRows()
        {
            var rows = new List<KeyValuePair<string, Action>>();
            var all = Stash();
            for (int i = 0; i < all.Count; i++)
            {
                if (!(all[i] is Dictionary<string, object> e)) continue;
                int n = e.TryGetValue("tiles", out var t) && t is List<object> tl ? tl.Count : 0;
                string label = string.Format(Loc.T("{0} tiles"), n) + " · " + Str(e, "time");
                string lvl = Str(e, "level");
                if (lvl.Length > 0) label += " · " + lvl;
                var entry = e;
                rows.Add(new KeyValuePair<string, Action>(label, () =>
                {
                    scnEditor ed = null;
                    try { ed = scnEditor.instance; } catch { }
                    if (ed != null) Restore(ed, entry);
                }));
            }
            return rows;
        }

        private static void Restore(scnEditor ed, Dictionary<string, object> entry)
        {
            if (!Span(ed, out _, out int at)) { Say(ed, Loc.T("Select the tile to restore after")); return; }
            if (ed.lockPathEditing) { Say(ed, Loc.T("Path editing is locked")); return; }
            var data = new List<scnEditor.FloorData>();
            if (entry.TryGetValue("tiles", out var t) && t is List<object> tl)
                foreach (var o in tl)
                {
                    if (!(o is Dictionary<string, object> d)) continue;
                    string c = Str(d, "char");
                    if (ADOBase.lm.isOldLevel && c.Length == 0) { Say(ed, Loc.T("These tiles can't go into a pathData level")); return; }
                    data.Add(new scnEditor.FloorData
                    {
                        floatDirection = d.TryGetValue("angle", out var a) ? Convert.ToSingle(a) : 0f,
                        stringDirection = c.Length > 0 ? c[0] : '\0',
                        levelEventData = Dec(d, "events"),
                        attachedDecorations = Dec(d, "decorations"),
                    });
                }
            if (data.Count == 0) return;
            bool ok;
            var keep = SaveClip(ed, out var content);
            try { using (new SaveStateScope(ed)) ok = PasteAfter(ed, at, data, true); }
            finally { RestoreClip(ed, keep, content); }
            if (!ok) return;
            try { ed.MultiSelectFloors(ed.floors[at + 1], ed.floors[at + data.Count], true); } catch { }
            // Restored tiles live in the level (and its undo history) now; the saved copy goes.
            var all = Stash();
            all.Remove(entry);
            try { WriteStash(all); }
            catch (Exception ex) { SapphireLog.Log("SelectionOps: stash write failed: " + ex); }
        }

        private static List<object> Enc(List<LevelEvent> evs)
        {
            var l = new List<object>();
            if (evs != null) foreach (var e in evs) if (e != null) l.Add(GameCompat.EncodeEvent(e));
            return l;
        }

        private static List<LevelEvent> Dec(Dictionary<string, object> d, string key)
        {
            var l = new List<LevelEvent>();
            if (!d.TryGetValue(key, out var v) || !(v is List<object> arr)) return l;
            foreach (var o in arr)
            {
                if (!(o is Dictionary<string, object> ed)) continue;
                try { l.Add(new LevelEvent(ed)); }
                catch (Exception ex) { SapphireLog.Log("SelectionOps: event skipped: " + ex.Message); }
            }
            return l;
        }

        private static string Str(Dictionary<string, object> d, string key) =>
            d.TryGetValue(key, out var v) && v != null ? v.ToString() : "";

        private static string LevelName()
        {
            try { string p = ADOBase.levelPath; return string.IsNullOrEmpty(p) ? "" : Path.GetFileNameWithoutExtension(p); }
            catch { return ""; }
        }

        // ── move (MoveTrack to a spot on the grid) ──────────────────────────

        private static int _moveFirst = -1, _moveLast = -1;
        internal static bool Moving => _moveFirst >= 0;
        private static Vector2 _moveTiles;

        internal static void ArmMove(scnEditor ed)
        {
            if (!CanEdit(ed, out int first, out int last)) return;
            _moveFirst = first; _moveLast = last;
            Say(ed, Loc.T("Move to place the tiles, click to drop · Esc cancels · Alt = no snap"));
        }

        // Ghost of the span at the cursor, snapped to half tiles; a click drops it.
        internal static void Tick()
        {
            _used = 0;
            try
            {
                if (_moveFirst < 0) return;
                scnEditor ed = null;
                try { ed = scnEditor.instance; } catch { }
                var floors = ed != null ? ed.floors : null;
                if (ed == null || ed.playMode || floors == null || _moveLast >= floors.Count || Input.GetKeyDown(KeyCode.Escape))
                { _moveFirst = -1; return; }
                float tile = TileSize();
                Vector2 anchor = floors[_moveFirst].transform.position;
                Vector2 d = (MouseWorld(ed) - anchor) / tile;
                _moveTiles = Keybinds.AltHeld ? d : new Vector2(Mathf.Round(d.x * 2f) / 2f, Mathf.Round(d.y * 2f) / 2f);
                Vector2 shift = _moveTiles * tile;
                var col = new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.85f);
                for (int i = _moveFirst; i <= _moveLast && i < _moveFirst + 256; i++)
                    if (floors[i] != null) Dot((Vector2)floors[i].transform.position + shift, 0.22f, col);
                if (Input.GetMouseButtonDown(0) && !OverUi()) CommitMove(ed);
            }
            finally
            {
                for (int i = _used; i < _pool.Count; i++)
                    if (_pool[i] != null && _pool[i].gameObject.activeSelf) _pool[i].gameObject.SetActive(false);
            }
        }

        private static void CommitMove(scnEditor ed)
        {
            int first = _moveFirst, last = _moveLast;
            _moveFirst = -1;
            if (_moveTiles.sqrMagnitude < 1e-6f) return;
            using (new SaveStateScope(ed))
            {
                var ev = new LevelEvent(first, LevelEventType.MoveTrack);
                ev.disabled["positionOffset"] = false;
                ev.disabled["rotationOffset"] = true;
                ev.disabled["scale"] = true;
                ev.disabled["opacity"] = true;
                ev["startTile"] = Tuple.Create(0, TileRelativeTo.ThisTile);
                ev["endTile"] = Tuple.Create(last - first, TileRelativeTo.ThisTile);
                ev["duration"] = 0f;
                ev["positionOffset"] = new Vector2(_moveTiles.x, _moveTiles.y);
                ed.events.Add(ev);
                try { ed.ApplyEventsToFloors(); } catch { }
            }
            Say(ed, string.Format(Loc.T("Move Track added: {0}, {1} tiles"), _moveTiles.x.ToString("0.##"), _moveTiles.y.ToString("0.##")));
        }

        internal static void Dispose()
        {
            _moveFirst = -1;
            if (_root != null) UnityEngine.Object.Destroy(_root);
            _root = null; _pool.Clear(); _used = 0;
            _stash = null;
        }

        private static float TileSize()
        {
            try { return scrController.instance.tileSize; } catch { return 1.5f; }
        }

        private static Vector2 MouseWorld(scnEditor ed)
        {
            Camera c = null;
            try { c = ed.camera; } catch { }
            if (c == null) c = Camera.main;
            return c != null ? (Vector2)c.ScreenToWorldPoint(Input.mousePosition) : Vector2.zero;
        }

        private static bool OverUi()
        {
            try
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                return es != null && es.IsPointerOverGameObject();
            }
            catch { return false; }
        }

        // Pooled sprite dots, the world primitive EditorTrackKit's segment ghost uses.
        private static GameObject _root;
        private static readonly List<SpriteRenderer> _pool = new List<SpriteRenderer>();
        private static int _used;
        private static Sprite _dot;

        private static void Dot(Vector2 p, float scale, Color col)
        {
            if (_root == null) { _root = new GameObject("SapphireSelectionOps"); UnityEngine.Object.DontDestroyOnLoad(_root); }
            SpriteRenderer sr;
            if (_used < _pool.Count && _pool[_used] != null) sr = _pool[_used];
            else
            {
                var go = new GameObject("Dot");
                go.transform.SetParent(_root.transform, false);
                sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = DotSprite();
                sr.sortingOrder = 32001;
                if (_used < _pool.Count) _pool[_used] = sr; else _pool.Add(sr);
            }
            _used++;
            if (!sr.gameObject.activeSelf) sr.gameObject.SetActive(true);
            sr.transform.position = new Vector3(p.x, p.y, 0f);
            sr.transform.localScale = Vector3.one * scale;
            if (sr.color != col) sr.color = col;
        }

        private static Sprite DotSprite()
        {
            if (_dot != null) return _dot;
            const int S = 32;
            var tex = new Texture2D(S, S, TextureFormat.ARGB32, false);
            float rad = S * 0.5f - 1f, cx = S * 0.5f - 0.5f;
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cx) * (y - cx));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(rad - d)));
                }
            tex.Apply();
            _dot = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
            return _dot;
        }

        private static void Say(scnEditor ed, string msg)
        {
            try { ed.ShowNotification(msg, null, 3f); } catch { }
        }
    }
}
