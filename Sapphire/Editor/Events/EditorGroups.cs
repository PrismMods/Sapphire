using System;
using System.Collections.Generic;
using ADOFAI;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* The level's event groups (EventGroups), a tab on the right rail: a click picks a group's events and
       goes to its first tile, ▾ has the rest. Its second page edits what Select events has picked, on any
       tiles, through a draft (MultiEdit) as the event panel's settings page does for one tile. */
    internal static class EditorGroups
    {
        private static readonly PanelKit K = new PanelKit("SapphireGroups", 907, PanelKit.PaletteW, focusable: true) { EscCloses = true };
        private const float Pad = PanelKit.Pad, RowH = PanelKit.RowH, Gap = PanelKit.Gap;

        private static bool _open, _editing;
        private static long _sig = long.MinValue;
        private static string _renaming, _lastError;
        private static TMPro.TMP_InputField _nameField;   // the row being renamed
        private static bool _focusName;                   // it was just built: it takes the keyboard once its panel is on screen
        private static int _only = -1;          // the Edit page: one event type, or all
        private static float _listScroll;
        private static readonly MultiEdit _multi = new MultiEdit();
        private static readonly EventRows.Ctx _ctx = new EventRows.Ctx
        {
            Scratch = true,   // the draft: nothing reaches the level until Apply edits
            MarkDirty = () => _sig = long.MinValue,
            AfterCommit = (ed, evt, pi) => _sig = long.MinValue,
            Mixed = key => _multi.Mixed(key),
            Has = key => _multi.Has(key),
            OpMode = key => _multi.OpMode(key),
            ToggleOpMode = key => _multi.ToggleOp(key),
            OpOf = bind => _multi.OpOf(bind),
            SetOp = (bind, text) => _multi.SetOp(bind, text),
            StepOf = key => _multi.StepOf(key),
            SetStep = (key, text) => _multi.SetStep(key, text),
            LabelBeside = true,
        };

        internal static PanelKit Kit => K;
        internal static bool IsOpen => _open;
        // Opened by the bar or a menu, not left open: only then it shows in the timeline's FILTER mode.
        internal static bool CalledUp;
        internal static void SetOpen(bool v) { if (!v) CalledUp = false; if (v != _open) { _open = v; _sig = long.MinValue; } }
        private static void Close() => SetOpen(false);
        internal static bool TabAvailable()
        {
            if (MainClass.Settings == null || !MainClass.EditorSuiteOn) return false;
            try { var ed = scnEditor.instance; return ed != null && !ed.playMode; } catch { return false; }
        }

        // A group just made: its row, ready to be named.
        internal static void Show(string id) { _editing = false; Name(id); Reveal(); }
        private static void Name(string id) { _renaming = id; _nameField = null; _sig = long.MinValue; }
        internal static void ShowEdit() { if (!_editing) _listScroll = K.Scroll; _editing = true; _only = -1; K.Scroll = 0f; Reveal(); }

        private static void Reveal() { _sig = long.MinValue; _open = CalledUp = true; PanelKit.Reveal(K); }

        // The settings page, docked or not: Esc goes back to the list, and Select events stays on.
        private static int _escFrame = -1;
        internal static bool OwnsEsc => (_open && _editing && K.LaidOut) || _escFrame == Time.frameCount;
        private static void Back() { _editing = false; _multi.Clear(); K.Scroll = _listScroll; _sig = long.MinValue; }

        internal static void Tick()
        {
            try { TickInner(); }
            catch (Exception e)
            {
                string m = e.GetType().Name + ": " + e.Message;
                if (m != _lastError) { _lastError = m; SapphireLog.Log("Groups: " + e); }
            }
        }

        private static void TickInner()
        {
            if (!_open || !TabAvailable()) { K.Show(false); return; }
            var ed = scnEditor.instance;
            if (_editing && EventSelect.Count == 0) Back();
            EventGroups.All(ed);   // Version follows
            long sig = 17;
            sig = sig * 31 + Mathf.RoundToInt(K.W);
            sig = sig * 31 + EventGroups.Version;
            sig = sig * 31 + EventSelect.Version;
            sig = sig * 31 + (_editing ? 1 : 0);
            if (K.SyncWidth()) _sig = long.MinValue;
            if (!K.Built || sig != _sig) { _sig = sig; Build(ed); }
            K.Show(true);
            if (_focusName && _nameField != null && _nameField.isActiveAndEnabled)
            {
                _focusName = false;
                _nameField.Select(); _nameField.ActivateInputField();   // type the name, Enter
            }
            if (EscKey.Down(EscKey.Layer.Page) && OwnsEsc && !EditorEventPanel.SwallowsEsc) { _escFrame = Time.frameCount; Back(); return; }
            if (EscKey.Closes(K)) { Close(); return; }
            K.TickScroll();
        }

        internal static void Dispose()
        {
            K.Dispose();
            _sig = long.MinValue; _open = _editing = false; _renaming = null; _multi.Clear();
        }

        private static void Build(scnEditor ed)
        {
            K.LblW = PanelKit.PaletteLblW;
            K.Scrollable = true;
            K.DefaultH = PanelKit.PaletteDefaultH;
            K.Rebuild(Loc.T("Event groups"), Close, new Vector2(900f, -160f));
            ResizeHandle.AttachAll((RectTransform)K.PanelGo.transform, true, PanelKit.PaletteMinW, PanelKit.PaletteMinH);
            K.OnDragEnd = () => K.SnapDockOnDragEnd();
            float y = -34f, w = K.W - Pad * 2f;
            K.SetHeight(_editing ? EditPage(ed, y, w) : ListPage(ed, y, w));
        }

        // ── the list ──

        private static float ListPage(scnEditor ed, float y, float w)
        {
            y = K.PrimaryRow(y, Loc.T(EventSelect.On ? "Done selecting" : "Select events"), EventSelect.Toggle,
                Loc.T("Group"), () => EventSelect.GroupPicked(ed));
            var all = EventGroups.All(ed);
            if (all.Count == 0)
                return K.Hint(y, Loc.T("Turn on Select events, click tiles or timeline marks to pick their events, then press Group."));
            const float dotW = 4f, onW = 40f, moreW = 26f;
            foreach (var group in all)
            {
                var g = group;
                var dot = Theme.Overlays.Place(K.RowParent, "Color", new Rect(Pad, y - 3f, dotW, RowH - 6f)).AddComponent<RoundedRectGraphic>();
                dot.Radius = dotW / 2f; dot.color = g.Color; dot.raycastTarget = false;
                float x = Pad + dotW + 6f, nameW = Pad + w - x - onW - moreW - Gap * 2f;
                if (_renaming == g.Id)
                {
                    // A rebuild destroys the box, and a box ends its edit as it goes: only the one on screen may name the group.
                    string typed = _nameField != null ? _nameField.text : g.Name;
                    TMPro.TMP_InputField field = null;
                    field = K.InputField(x, y, nameW, typed, v =>
                    {
                        if (field != _nameField) return;
                        _renaming = null; _nameField = null; _sig = long.MinValue;
                        EventGroups.Rename(ed, g.Id, v);
                    }).GetComponent<TMPro.TMP_InputField>();
                    _nameField = field;
                    _focusName = true;
                }
                else
                {
                    var name = K.Cell(g.Name + "  ×" + g.Events.Count, x, y, nameW, RowH, () => EventSelect.PickGroup(ed, g), true,
                        g.Events.Count > 0 && g.Events.TrueForAll(EventSelect.Has), TextAnchor.MiddleLeft);
                    HoverTip.Attach(name.gameObject, g.Name + "\n" + string.Format(Loc.T("{0} events on {1} tiles"), g.Events.Count, g.Tiles)
                        + " (#" + g.First + (g.Last > g.First ? "–" + g.Last : "") + ")\n" + Loc.T("Click to pick its events; Shift+click adds them"));
                }
                x += nameW + Gap;
                var on = K.Cell(Loc.T(g.On ? "On" : "Off"), x, y, onW, RowH, () => EventGroups.SetOn(ed, g.Id, !g.On), true, g.On);
                HoverTip.Attach(on.gameObject, Loc.T("Turn all of its events on or off"));
                K.Cell("▾", x + onW + Gap, y, moreW, RowH, () => EditorTileMenu.Open(Input.mousePosition, Menu(ed, g)), true);
                y -= RowH + Gap;
            }
            return y;
        }

        private static List<KeyValuePair<string, Action>> Menu(scnEditor ed, EventGroups.Group g)
        {
            var l = new List<KeyValuePair<string, Action>>();
            Action<string, Action> row = (label, act) => l.Add(new KeyValuePair<string, Action>(Loc.T(label), act));
            row("Edit settings", () => { EventSelect.Set(g.Events, false); ShowEdit(); });
            row("Rename", () => Name(g.Id));
            if (EventSelect.On && EventSelect.Count > 0)
            {
                var picked = EventSelect.Picked(ed);
                if (picked.Exists(e => !g.Events.Contains(e))) row("Add the picked events", () => EventGroups.Add(ed, g.Id, picked));
                if (picked.Exists(g.Events.Contains) && !g.Events.TrueForAll(picked.Contains))
                    row("Take the picked events out", () => EventGroups.Drop(ed, g.Id, picked));
            }
            if (EditorPatterns.TabAvailable()) row("Use in Ramp's Step", () => EditorPatterns.StepFrom(g.Events));
            row("Ungroup", () => EventGroups.Ungroup(ed, g.Id));
            row("Delete with its events", () => ConfirmBox.Ask(
                Loc.T("Delete this event group?") + "\n" + g.Name + " · " + g.Events.Count, Loc.T("Delete"), () => EventGroups.Delete(ed, g.Id)));
            return l;
        }

        // ── the picked events' settings ──

        private static float EditPage(scnEditor ed, float y, float w)
        {
            var parent = (RectTransform)K.RowParent;
            var picked = EventSelect.Picked(ed);
            FileBrowserKit.PathBar(parent, Pad, y, w, true, false, true, Back, () => { }, Back,
                string.Format(Loc.T("{0} selected"), picked.Count), null, Loc.T("Up one level") + " (Esc)");
            y -= RowH + Gap;

            var types = new List<LevelEventType>();
            foreach (var e in picked) if (!types.Contains(e.eventType)) types.Add(e.eventType);
            if (types.Count > 1)
            {
                var names = types.ConvertAll(t => EventSelect.TypeName(t) + "  ×" + picked.FindAll(e => e.eventType == t).Count);
                names.Insert(0, Loc.T("All types"));
                y = K.DropRow(y, Loc.T("Type"), names, types.FindIndex(t => (int)t == _only) + 1,
                    i => { _only = i == 0 ? -1 : (int)types[i - 1]; _multi.Unstage(); _sig = long.MinValue; });
            }
            var evs = picked.FindAll(e => _only < 0 || (int)e.eventType == _only);
            if (evs.Count == 0) { _only = -1; evs = picked; }
            if (evs.Count == 0) return y;

            _multi.Set(evs[0], evs);
            _multi.Snapshot();
            _multi.Stage();
            var info = EditorEventPanel.InfoOf(evs[0]);
            if (_multi.Draft == null || info == null) return K.Hint(y, Loc.T("Edited in the event panel"));
            y = Theme.Panels.ApplyEdits(parent, K.W, y, _multi.Changes().Count,
                () => { if (EditorEventPanel.ApplyDraft(ed, _multi, evs[0])) { _multi.Unstage(); _sig = long.MinValue; } });
            _ctx.Content = parent;
            _ctx.PanelW = K.W;
            float top = y;
            y = EventRows.Render(_ctx, ed, info, _multi.Draft, y);
            return y < top ? y : K.Hint(y, Loc.T("These types share no settings. Pick one type above."));
        }
    }
}
