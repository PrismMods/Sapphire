using UnityEngine;

namespace Sapphire.UI
{
    /* One Esc, one thing. Every surface used to read the key itself, so a press closed a dropdown,
       the window under it and the armed tool, and deselected the tile. The owner is picked once,
       before anything reacts: the topmost thing that is open. */
    internal static class EscKey
    {
        // Lowest first; the highest one open takes the press. None = the game's (deselect all).
        internal enum Layer { None, Graph, Window, Tool, Select, Page, Field, QuickEdit, Mode, Popup, Confirm }

        private static int _frame = -1, _playFrame = -10;
        private static Layer _owner;

        // First in the ticker's Update; the game's own key handler may ask before that.
        internal static void Poll()
        {
            try { var ed = scnEditor.instance; if (ed != null && ed.playMode) _playFrame = Time.frameCount; } catch { }
            if (Input.GetKeyDown(KeyCode.Escape)) Resolve();
        }

        internal static Layer Owner { get { Resolve(); return _owner; } }

        internal static bool Down(Layer layer) => Input.GetKeyDown(KeyCode.Escape) && Owner == layer;

        // A floating window: only the front one.
        internal static bool Closes(PanelKit k) => Down(Layer.Window) && PanelKit.TopEscWindow() == k;

        private static void Resolve()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            try { _owner = Find(); } catch { _owner = Layer.None; }
        }

        private static Layer Find()
        {
            var ed = scnEditor.instance;
            // The Esc that stops a play-test closes nothing, whichever Update saw it first.
            if (ed == null || ed.playMode || Time.frameCount - _playFrame <= 1 || !MainClass.EditorSuiteOn) return Layer.None;
            if (ConfirmBox.OwnsKeys) return Layer.Confirm;
            if (EditorDropdown.IsOpen || EditorEasePicker.IsOpen || EditorBezier.IsOpen || ColorWheel.IsOpen
                || EditorTileMenu.OwnsEsc || EditorChrome.OwnsEsc || EditorHelp.IsOpen) return Layer.Popup;
            if (EventDrag.Active || EditorDecoMenu.Dragging || EditorTrackKit.Armed || SelectionOps.Moving
                || EditorCameraPreview.Active || EditorVfxPreview.IsOn || EditorQuickChart.OwnsEsc) return Layer.Mode;
            if (EditorQuickEdit.SwallowsEsc) return Layer.QuickEdit;
            if (FieldNav.Typing) return Layer.Field;
            if (EditorEventPanel.SwallowsEsc || EditorGroups.OwnsEsc) return Layer.Page;
            if (EventSelect.On) return Layer.Select;
            if (EditorToolbar.EscDisarmsSomething) return Layer.Tool;
            if (PanelKit.TopEscWindow() != null) return Layer.Window;
            if (EditorGraph.IsOpen) return Layer.Graph;
            return Layer.None;
        }
    }
}
