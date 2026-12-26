using System;
using System.Collections.Generic;
using ADOFAI;
using TMPro;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* Select events: a mode where clicks add and remove events instead of replacing the selection, across
       any tiles. A tile takes all its events (Shift: everything from the last tile clicked to it), a
       timeline mark or an event panel row that event, a drag on empty timeline what is inside the box;
       clicking what is all picked already drops it. The bar over the timeline acts on the lot. While it is
       on, a left press on a tile never reaches the game (HoldsMouse, from HandleMouseActions' prefix). */
    internal static class EventSelect
    {
        private static readonly HashSet<LevelEvent> _sel = new HashSet<LevelEvent>();
        private static readonly HashSet<LevelEventType> _types = new HashSet<LevelEventType>();   // empty: any
        private static readonly SortedSet<int> _tiles = new SortedSet<int>();
        private static readonly TileRings _rings =
            new TileRings("SapphireEventSelect", new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.9f));
        private static int _anchor = -1;      // the last tile clicked
        private static int _escFrame = -1;

        internal static bool On { get; private set; }
        internal static int Version { get; private set; }   // the mode, the picks or the types changed
        internal static int Count => _sel.Count;
        internal static bool Has(LevelEvent e) => On && _sel.Contains(e);
        // The Esc that leaves the mode keeps the tile selected.
        internal static bool OwnsEsc => On || _escFrame == Time.frameCount;

        private static bool Allowed(LevelEvent e) =>
            e != null && (_types.Count == 0 || _types.Contains(e.eventType)) && !EventFolders.IsMarker(e);

        // In level order.
        internal static List<LevelEvent> Picked(scnEditor ed)
        {
            var l = new List<LevelEvent>();
            if (ed != null) foreach (var e in ed.events) if (_sel.Contains(e)) l.Add(e);
            return l;
        }

        internal static void Enter()
        {
            if (On) return;
            EditorToolbar.DeactivateAllTools();
            EditorPicks.Clear();
            On = true; _anchor = -1; _list = null;
            Ring();
            Changed();
        }

        // The direction buttons around the selected tile: away while tiles are being clicked, back after.
        private static readonly System.Reflection.MethodInfo _ringOf =
            HarmonyLib.AccessTools.Method(typeof(scnEditor), "UpdateFloorDirectionButtons");
        private static void Ring()
        {
            try
            {
                var ed = scnEditor.instance;
                if (ed != null && !ed.playMode && ed.SelectionIsSingle()) _ringOf?.Invoke(ed, new object[] { !On });
            }
            catch { }
        }

        internal static void Leave()
        {
            if (!On) return;
            On = false; _types.Clear(); _sel.Clear();
            Ring();
            Changed();
        }

        internal static void Toggle() { if (On) Leave(); else Enter(); }

        private static void Changed()
        {
            Version++;
            _nextCheck = 0;
            EditorEvents.RepaintMarks();
            EditorEventPanel.Refresh();
        }

        // ── picking ──

        // Adds what isn't picked yet; when all of it is, drops it.
        internal static void Flip(ICollection<LevelEvent> evs)
        {
            if (evs.Count == 0) return;
            bool all = true;
            foreach (var e in evs) if (!_sel.Contains(e)) { all = false; break; }
            foreach (var e in evs) if (all) _sel.Remove(e); else _sel.Add(e);
            Changed();
        }

        // From the timeline: marks under a click or in a box. The type filter applies.
        internal static void FlipMarks(List<LevelEvent> evs) => Flip(evs.FindAll(Allowed));

        // Replaces the picks, or adds to them.
        internal static void Set(IEnumerable<LevelEvent> evs, bool add)
        {
            Enter();
            if (!add) _sel.Clear();
            _sel.UnionWith(evs);
            Changed();
        }

        // A group's name was clicked. Shift, Ctrl or Cmd adds it to the picks.
        internal static void PickGroup(scnEditor ed, EventGroups.Group g)
        {
            bool add = On && (Keybinds.ShiftHeld || CtrlOrCmd());
            Set(g.Events, add);
            if (add) return;
            try { ed.SelectFloor(ed.floors[g.First], true); } catch { }
        }

        private static void ClickTile(scnEditor ed, scrFloor tile, bool range)
        {
            int seq = tile.seqID, from = range && _anchor >= 0 ? _anchor : seq;
            int lo = Math.Min(from, seq), hi = Math.Max(from, seq);
            var evs = new List<LevelEvent>();
            foreach (var e in ed.events) if (e != null && e.floor >= lo && e.floor <= hi && Allowed(e)) evs.Add(e);
            _anchor = seq;
            if (evs.Count == 0) Say(ed, Loc.T(_types.Count > 0 ? "No events of the chosen types there" : "No events there"));
            else if (range) Set(evs, true);
            else Flip(evs);
            // so the event panel lists the tile's events, to pick them one by one
            try { ed.SelectFloor(tile, false); } catch { }
        }

        // ── the mouse on tiles ──

        private static int _pollFrame = -1;
        private static bool _held;
        private static scrFloor _pressed;

        // The game's mouse handling stands down from a press on a tile to its release.
        internal static bool HoldsMouse(scnEditor ed)
        {
            if (!On && !_held) return false;
            Poll(ed);
            return _held;
        }

        private static void Poll(scnEditor ed)
        {
            if (_pollFrame == Time.frameCount) return;
            _pollFrame = Time.frameCount;
            _pressed = null;
            if (Input.GetMouseButtonDown(0))
            {
                if (On && !Keybinds.AltHeld && !EditorToolbar.PointerOverSapphireUI()) _pressed = EditorToolbar.FloorUnderCursor(ed);
                _held = _pressed != null;
            }
            else if (_held && !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0)) _held = false;
        }

        // ── keeping the picks alive ──

        private static object _list;
        private static int _nextCheck, _real;
        private static readonly Dictionary<LevelEvent, int> _at = new Dictionary<LevelEvent, int>();

        /* Undo and redo swap in a copy of the level, so the picked objects are gone: while the level holds
           as many events as before, each pick moves to the event in its place. Folder markers don't count,
           so undoing a grouping keeps the picks. */
        private static void KeepPicks(scnEditor ed)
        {
            var evs = ed.events;
            bool swapped = _list != null && !ReferenceEquals(evs, _list);
            if (_sel.Count == 0 || (!swapped && Time.frameCount < _nextCheck)) { if (_sel.Count == 0) { _list = evs; _tiles.Clear(); } return; }
            _nextCheck = Time.frameCount + 15;
            _list = evs;
            var real = new List<LevelEvent>(evs.Count);
            foreach (var e in evs) if (e != null && !EventFolders.IsMarker(e)) real.Add(e);
            int before = _sel.Count;
            if (swapped)
            {
                var old = new List<LevelEvent>(_sel);
                _sel.Clear();
                if (real.Count == _real)
                    foreach (var e in old)
                        if (_at.TryGetValue(e, out int i) && real[i].floor == e.floor && real[i].eventType == e.eventType) _sel.Add(real[i]);
            }
            _at.Clear();
            _tiles.Clear();
            for (int i = 0; i < real.Count; i++) if (_sel.Contains(real[i])) { _at[real[i]] = i; _tiles.Add(real[i].floor); }
            _real = real.Count;
            _sel.RemoveWhere(e => !_at.ContainsKey(e));
            if (swapped || _sel.Count != before) { int next = _nextCheck; Changed(); _nextCheck = next; }
        }

        // ── tick ──

        private static bool CtrlOrCmd() =>
            Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
            || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);

        private static bool Available(scnEditor ed) =>
            ed != null && !ed.playMode && MainClass.EditorSuiteOn && !MultitrackSwap.Active && !EditorMultitrack.Editing;

        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (!Available(ed)) { Leave(); _held = false; _rings.Draw(null, null); ShowBar(null); return; }
            if (!FieldNav.Typing && !ConfirmBox.OwnsKeys)
            {
                if (CtrlOrCmd()) { if (Input.GetKeyDown(KeyCode.G) && !Keybinds.ShiftHeld && !Keybinds.AltHeld) GroupPicked(ed); }
                else if (Keybinds.Down(Bind.SelectEvents)) Toggle();
            }
            if (On && EditorToolbar.AnyToolActive) Leave();   // a tool was armed: the clicks are its
            if (On && EscKey.Down(EscKey.Layer.Select)) { _escFrame = Time.frameCount; Leave(); }
            if (On || _held)
            {
                Poll(ed);
                if (On && _pressed != null) ClickTile(ed, _pressed, Keybinds.ShiftHeld);
            }
            if (On) KeepPicks(ed);
            _rings.Draw(ed, On && _sel.Count > 0 ? _tiles : null);
            ShowBar(ed);
        }

        internal static void Dispose()
        {
            Leave();
            _held = false; _list = null; _at.Clear();
            _rings.Dispose();
            if (_canvasGo != null) UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null; _bar = null; _barSig = 0; _typesPending = false;
        }

        // ── actions ──

        private static void Say(scnEditor ed, string text) { try { ed.ShowNotification(text, null, 1.5f); } catch { } }

        // Ctrl/Cmd+G and the bar. Outside the mode: the event panel's selected rows, else every event on the selected tiles.
        internal static void GroupPicked(scnEditor ed)
        {
            var evs = On ? Picked(ed) : EditorEventPanel.Selected();
            if (!On && evs.Count == 0)
            {
                var tiles = new HashSet<int>(EditorPicks.Targets(ed));
                foreach (var e in ed.events) if (e != null && tiles.Contains(e.floor) && !EventFolders.IsMarker(e)) evs.Add(e);
            }
            if (evs.Count == 0) { Say(ed, Loc.T("Pick events to group first")); return; }
            string id = EventGroups.Create(ed, evs);
            if (id == null) return;
            EditorGroups.Show(id);
        }

        // The Delete keys while the mode is on: the picked events, never the tile.
        internal static bool TakesDelete()
        {
            if (!On) return false;
            AskDelete(scnEditor.instance);
            return true;
        }

        private static void AskDelete(scnEditor ed)
        {
            var evs = Picked(ed);
            if (evs.Count == 1) EventGroups.DeleteEvents(ed, evs);
            else if (evs.Count > 1)
                ConfirmBox.Ask(Loc.T("Delete selected events?") + "\n" + evs.Count, Loc.T("Delete"), () => EventGroups.DeleteEvents(ed, evs));
        }

        // Ctrl/Cmd+C while the mode is on. The next click is where it goes, so the mode ends.
        internal static bool TakesCopy()
        {
            if (!On || _sel.Count == 0) return false;
            Copy(scnEditor.instance);
            return true;
        }

        private static int _clipVersion = -1;
        private static List<List<string>> _clipGroups;   // per copied event: the groups it was in
        private static readonly Dictionary<string, string> _clipNames = new Dictionary<string, string>();   // by group id

        // Ctrl/Cmd+X while the mode is on: the picked events, never the tile.
        internal static bool TakesCut()
        {
            if (!On) return false;
            var ed = scnEditor.instance;
            var evs = Picked(ed);
            if (evs.Count > 0) { Copy(ed); EventGroups.DeleteEvents(ed, evs); }
            return true;
        }

        private static void Copy(scnEditor ed)
        {
            var evs = Picked(ed);
            if (evs.Count == 0) return;
            var groups = evs.ConvertAll(e => EventGroups.IdsOf(ed, e));
            _clipNames.Clear();
            foreach (var g in EventGroups.All(ed)) _clipNames[g.Id] = g.Name;
            if (EditorToolbar.CopyEventsForPaste(evs) != evs.Count) groups = null;
            _clipGroups = groups;
            _clipVersion = EditorToolbar.InspectorVersion;
            Leave();
            Say(ed, Loc.T("Events copied") + " · " + evs.Count + " — " + Loc.T("select a tile and paste"));
        }

        internal static bool OwnsClip => _clipVersion == EditorToolbar.InspectorVersion;

        /* Copies keep their distance from the first copied tile and always add: the tiles they land on may
           hold twirls and speeds. They join the groups their originals are in. */
        internal static void Paste(scnEditor ed, List<LevelEvent> clip, List<int> tiles)
        {
            int first = int.MaxValue, last = -1, floors = ed.floors.Count, lost = 0;
            foreach (var e in clip) { first = Math.Min(first, e.floor); last = Math.Max(last, e.floor); }
            if (last > first && tiles.Count > 1) tiles = tiles.GetRange(0, 1);
            var added = new List<LevelEvent>();
            var join = new Dictionary<string, List<LevelEvent>>();
            try
            {
                using (new SaveStateScope(ed))
                {
                    foreach (int seq in tiles)
                        for (int i = 0; i < clip.Count; i++)
                        {
                            int at = seq + clip[i].floor - first;
                            if (at >= floors) { lost++; continue; }
                            var c = clip[i].Copy();
                            c.floor = at;
                            ed.events.Add(c);
                            added.Add(c);
                            if (_clipGroups == null || i >= _clipGroups.Count) continue;
                            foreach (var id in _clipGroups[i])
                            {
                                if (!join.TryGetValue(id, out var l)) join[id] = l = new List<LevelEvent>();
                                l.Add(c);
                            }
                        }
                    foreach (var j in join) EventGroups.Add(ed, j.Key, j.Value, _clipNames[j.Key]);
                    ed.RemakePath(true, true);
                }
            }
            catch (Exception ex) { SapphireLog.Log("Event select: paste failed: " + ex); }
            EventGroups.Dirty();
            EditorEventPanel.Refresh();
            Say(ed, Loc.T("Events pasted") + " · " + added.Count
                + (lost > 0 ? " · " + string.Format(Loc.T("{0} past the last tile"), lost) : ""));
        }

        // ── the bar ──

        private const float Pad = 6f, H = 26f, BarGap = 5f, BarRise = 10f;
        // How far the bar reaches above the timeline: the key hints sit on top of it.
        internal const float BarTop = BarRise + H + Pad * 2f;
        private static GameObject _canvasGo;
        private static RectTransform _bar;
        private static long _barSig;
        private static float _barAnim;
        private static RectTransform _typesCell;
        private static bool _typesPending;

        private static void ShowBar(scnEditor ed)
        {
            bool want = On && ed != null;
            if (_canvasGo == null)
            {
                if (!want) return;
                _canvasGo = new GameObject("SapphireEventSelect", typeof(RectTransform));
                UnityEngine.Object.DontDestroyOnLoad(_canvasGo);
                var canvas = _canvasGo.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 946;   // above the panels, below the toolbar and the popups
                Theme.Overlays.Attach(_canvasGo);
                _canvasGo.AddComponent<UnityEngine.UI.GraphicRaycaster>();
                var go = new GameObject("Bar", typeof(RectTransform));
                go.transform.SetParent(_canvasGo.transform, false);
                _bar = (RectTransform)go.transform;
                _bar.anchorMin = _bar.anchorMax = _bar.pivot = new Vector2(0.5f, 0f);
                var bg = go.AddComponent<RoundedRectGraphic>();
                bg.Radius = Theme.Corner + 2f; bg.color = Theme.PanelGlass;
                bg.BorderWidth = 1f; bg.BorderColor = Theme.PanelBorder;
                bg.raycastTarget = true;
                _barSig = 0; _barAnim = 0f;
            }
            // Faded out it still takes the mouse, over whatever the timeline has grown into.
            if (!UiAnim.Step(_bar.gameObject, want, ref _barAnim)) { if (_bar.gameObject.activeSelf) _bar.gameObject.SetActive(false); return; }
            if (!want) return;
            long sig = 17;
            sig = sig * 31 + Version; sig = sig * 31 + (Loc.Korean ? 1 : 0); sig = sig * 31 + _tiles.Count;
            if (sig != _barSig) { _barSig = sig; BuildBar(ed); }
            _bar.anchoredPosition = new Vector2(0f, EditorEvents.BottomChromeTop + BarRise);
            if (_typesPending && !EditorDropdown.IsOpen) { _typesPending = false; OpenTypes(ed); }
        }

        private static void BuildBar(scnEditor ed)
        {
            for (int i = _bar.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(_bar.GetChild(i).gameObject);
            bool any = _sel.Count > 0;
            string text = any ? string.Format(Loc.T("{0} events on {1} tiles"), _sel.Count, _tiles.Count)
                              : Loc.T("Click tiles or timeline marks to pick their events");
            var label = Theme.Overlays.Label(_bar, new Rect(Pad + 6f, -Pad, 600f, H), Theme.TmpFont, text, any ? Theme.Text : Theme.TextMuted);
            float w = Mathf.Ceil(label.GetPreferredValues(text).x) + 2f;
            label.rectTransform.sizeDelta = new Vector2(w, H);
            float x = Pad + 6f + w + 12f;
            string types = _types.Count == 0 ? Loc.T("All types") : _types.Count == 1 ? TypeName(First(_types)) : string.Format(Loc.T("{0} types"), _types.Count);
            _typesCell = Button(ref x, types + "  ▾", "Which types a click takes", () => OpenTypes(ed), true);
            x += 6f;
            Button(ref x, Loc.T("Group"), "Make a named group of the picked events (Ctrl/Cmd+G)", () => GroupPicked(ed), any);
            Button(ref x, Loc.T("Edit"), "Edit the selected events' settings together", EditorGroups.ShowEdit, any);
            Button(ref x, Loc.T("Copy"), "Copy them; pasting keeps their distances and groups", () => Copy(ed), any);
            var del = Button(ref x, Loc.T("Delete"), "Delete the picked events", () => AskDelete(ed), any);
            var dt = del.GetComponentInChildren<TextMeshProUGUI>();
            var dc = Theme.DangerText; dc.a = dt.color.a; dt.color = dc;
            x += 6f;
            Button(ref x, Loc.T("Done"), "Leave Select events (Esc)", Leave, true);
            _bar.sizeDelta = new Vector2(x - BarGap + Pad, H + Pad * 2f);
        }

        private static RectTransform Button(ref float x, string text, string tip, Action act, bool live)
        {
            var bg = Theme.Overlays.Cell(_bar, new Rect(x, -Pad, 60f, H), Theme.TmpFont, text, TextAnchor.MiddleCenter, true, false);
            var t = bg.GetComponentInChildren<TextMeshProUGUI>();
            float w = Mathf.Max(48f, Mathf.Ceil(t.GetPreferredValues(text).x) + 20f);
            bg.rectTransform.sizeDelta = new Vector2(w, H);
            if (live) ClickHandler.Attach(bg.gameObject, act);
            else { bg.color = Theme.RowBg; var c = t.color; c.a = 0.35f; t.color = c; }
            HoverTip.Attach(bg.gameObject, Loc.T(tip));
            x += w + BarGap;
            return bg.rectTransform;
        }

        private static LevelEventType First(HashSet<LevelEventType> set) { foreach (var t in set) return t; return default(LevelEventType); }

        internal static string TypeName(LevelEventType type) => EditorEventSelector.TypeName((int)type);

        // Every type in the level, the most used first; the list opens again after each pick until it is dismissed.
        private static void OpenTypes(scnEditor ed)
        {
            if (_typesCell == null) return;
            var n = new Dictionary<LevelEventType, int>();
            foreach (var e in ed.events)
            {
                if (e == null || EventFolders.IsMarker(e)) continue;
                n.TryGetValue(e.eventType, out int c);
                n[e.eventType] = c + 1;
            }
            var types = new List<LevelEventType>(n.Keys);
            types.Sort((a, b) => n[a] != n[b] ? n[b].CompareTo(n[a]) : a.CompareTo(b));
            var options = types.ConvertAll(t => (_types.Contains(t) ? "● " : "○ ") + TypeName(t) + "  ×" + n[t]);
            options.Insert(0, (_types.Count == 0 ? "● " : "○ ") + Loc.T("All types"));
            EditorDropdown.Open(_typesCell, options, -1, i =>
            {
                if (i == 0) _types.Clear();
                else { if (!_types.Remove(types[i - 1])) _types.Add(types[i - 1]); _typesPending = true; }
                Changed();
            });
        }
    }
}
