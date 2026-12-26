using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Bottom-right key hints — a plain TEXT OVERLAY, not a window: no plate, no header, no
       close button, no drag, and nothing raycastable, so it can never eat a click over the
       level. One TMP for the whole list rather than two labels per row.

       Bottom-anchored above the event timeline (EditorEvents.BottomStripTop), so the list
       grows UPWARD and is content-height-aware for free — no height math. Shows only the keys
       live in the CURRENT context; the table is hand-maintained here because EditorHelp's
       per-topic "Keys" sections are prose and would break on the first rewrite.

       A row leaves the card once its key has been used LearnUses times in a session (kept in
       Settings.KeyHintsLearned): the card shrinks to what the user hasn't picked up yet. The
       menu's own row never goes, since the full list lives there.

       Keys that belong to a button live on that button instead: toolbar cells show theirs in
       the hover line under the bar, and the Quickchart cell's hover card lists QuickKeys. The
       card keeps only keys with nothing on screen to hover. */
    internal static class EditorKeyHints
    {
        // context bits
        private const int Always = 0, NoSel = 1, Sel = 2;
        // Event inspector open: its rows are what ctrl/shift-click act on.
        private const int EventPanel = 64;
        // Select events is on: clicks and shortcuts are its own, so its rows stand alone.
        private const int Picking = 128;

        /* A row's key column is either a literal (game keys we don't own) or one/two Bind ids,
           rendered live so a rebind shows up here instead of leaving the card lying. */
        private struct Hint
        {
            public readonly int Ctx, Not; public readonly string Keys, What;
            public readonly Bind? Key, Key2;
            public readonly string Learn;   // id Used() reports for a literal row; null = never leaves
            public Hint(int ctx, string keys, string what, int not = 0, string learn = null)
            { Ctx = ctx; Not = not; Keys = keys; What = what; Key = null; Key2 = null; Learn = learn; }
            public Hint(int ctx, Bind key, string what, int not = 0, Bind? key2 = null)
            { Ctx = ctx; Not = not; Keys = null; What = what; Key = key; Key2 = key2; Learn = null; }
        }

        private static string KeyColumn(Hint h)
        {
            if (!h.Key.HasValue) return h.Keys ?? PrismBridge.MenuKey.Shown.Replace(" + ", "+");
            string a = Keybinds.Label(h.Key.Value);
            return h.Key2.HasValue ? a + " / " + Keybinds.Label(h.Key2.Value) : a;
        }

        private static readonly Hint[] Table =
        {
            new Hint(Always, null,     "Sapphire settings · all keys"),
            // Tweaks.PanEligible bails once anything is selected, so this is NoSel.
            new Hint(NoSel,  "WASD",     "Pan camera"),
            new Hint(Sel,    "1-9",      "Pick an event, again to add it", learn: "EventDigits"),
            new Hint(Sel,    Bind.EventSearch, "Find an event"),
            new Hint(Always, Bind.SelectEvents, "Select events", not: Picking),
            new Hint(Picking, "Click",       "Add or take out events"),
            new Hint(Picking, "Shift+click", "Everything up to that tile"),
            new Hint(Picking, "Drag",        "Box on the timeline"),
            new Hint(Picking, "Ctrl/Cmd+G",  "Group"),
            new Hint(Picking, "Esc",         "Done"),
            new Hint(Sel,    "Enter",    "Add the picked event", learn: "EventEnter"),
            // No button to hover for these. They work with a tile selected too; the rows above matter more there.
            new Hint(NoSel,  Bind.ToolPrev,     "Previous tool"),
            new Hint(NoSel,  Bind.ToolSlot,     "Saved tool slot"),
            new Hint(NoSel,  Bind.ToolSlotSave, "Save current tool to slot"),
            new Hint(EventPanel, "Ctrl+click",  "Add/remove event row", learn: "CtrlClick"),
            new Hint(EventPanel, "Shift+click", "Select event range", learn: "ShiftClick"),
        };

        // Shown on the toolbar's Quickchart cell (QuickChartTip), not on the card.
        private static readonly Hint[] QuickKeys =
        {
            new Hint(Always, Bind.QcSwirl,     "Swirl on/off"),
            new Hint(Always, Bind.QcSetSpeed,  "Set speed"),
            new Hint(Always, Bind.QcSpeedDown, "Halve / double speed", key2: Bind.QcSpeedUp),
            new Hint(Always, Bind.QcPause,     "Pause event"),
            new Hint(Always, Bind.QcLocate,    "Tile location event"),
            new Hint(Always, Bind.QcMoveTrack, "Move tile event"),
            new Hint(Always, Bind.QcHold,      "Hold event"),
            new Hint(Always, Bind.QcHoldHits,  "Hold + extra hits"),
            new Hint(Always, Bind.QcEdit,      "Edit this tile's event"),
            new Hint(Always, Bind.QcAnglePad,  "Angle pad"),
        };

        // Hover card for the Quickchart cell: its own key, then every key the mode adds. Read on
        // hover, so a rebind shows at once.
        internal static string QuickChartTip()
        {
            string keyHex = ColorUtility.ToHtmlStringRGB(Theme.Text);
            string descHex = ColorUtility.ToHtmlStringRGB(Theme.TextMuted);
            var sb = new StringBuilder();
            sb.Append("<color=#").Append(keyHex).Append('>').Append(Loc.T("Quickchart Mode")).Append("</color>  ")
              .Append("<color=#").Append(descHex).Append('>').Append(Keybinds.Label(Bind.QuickChart)).Append("</color>");
            foreach (var h in QuickKeys)
                sb.Append('\n').Append("<color=#").Append(keyHex).Append('>').Append(KeyColumn(h)).Append("</color>")
                  .Append("<pos=").Append(KeyCol.ToString("0")).Append('>')
                  .Append("<color=#").Append(descHex).Append('>').Append(Loc.T(h.What)).Append("</color>");
            return sb.ToString();
        }

        private const float BoxW = 260f, Margin = 12f, KeyCol = 74f, FontSize = 11f;
        private static GameObject _canvasGo, _textGo;
        private static RectTransform _plate;   // the card behind the text; Place moves it, Compose sizes it
        private const float PadX = 10f, PadY = 8f;
        private static TextMeshProUGUI _tmp;
        private static int _sig = int.MinValue;
        private static float _lastBottom = float.NaN, _lastRight = float.NaN;
        private static readonly StringBuilder _sb = new StringBuilder();

        private const int LearnUses = 3;
        private static readonly Dictionary<string, int> _uses = new Dictionary<string, int>();
        private static readonly Dictionary<string, int> _usedFrame = new Dictionary<string, int>();
        private static HashSet<string> _learned;
        private static int _learnRev;

        internal static void Used(Bind b) => Used(b.ToString());

        // One use per id per frame: several modules poll the same bind (QcSwirl, say).
        internal static void Used(string id)
        {
            var s = MainClass.Settings;
            if (s == null || id == null) return;
            int f = Time.frameCount;
            if (_usedFrame.TryGetValue(id, out var last) && last == f) return;
            _usedFrame[id] = f;
            _uses.TryGetValue(id, out var n);
            _uses[id] = ++n;
            if (n != LearnUses || Learned(id)) return;
            if (s.KeyHintsLearned == null) s.KeyHintsLearned = new List<string>();
            s.KeyHintsLearned.Add(id);
            _learned = null;
            _learnRev++;
            MainClass.SaveSettings();
        }

        internal static void ResetLearned()
        {
            var s = MainClass.Settings;
            if (s != null) { s.KeyHintsLearned = new List<string>(); MainClass.SaveSettings(); }
            _uses.Clear();
            _learned = null;
            _learnRev++;
        }

        private static bool Learned(string id)
        {
            if (_learned == null)
            {
                var list = MainClass.Settings?.KeyHintsLearned;
                _learned = list != null ? new HashSet<string>(list) : new HashSet<string>();
            }
            return _learned.Contains(id);
        }

        private static bool Learned(Hint h)
        {
            if (h.Key.HasValue)
                return Learned(h.Key.Value.ToString()) && (!h.Key2.HasValue || Learned(h.Key2.Value.ToString()));
            return h.Learn != null && Learned(h.Learn);
        }

        internal static void Tick()
        {
            var s = MainClass.Settings;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool want = ed != null && !ed.playMode && MainClass.EditorSuiteOn
                        && s != null && s.EditorKeyHints;
            // Menus outrank the hints: the difficulty menu and the timeline's dropdowns share this corner.
            if (want) { try { want = !EditorEvents.DiffMenuOpen && !UI.EditorDropdown.IsOpen; } catch { } }
            if (!want)
            {
                UI.UiAnim.Close(_canvasGo, false);
                return;
            }

            EnsureBuilt();
            if (_canvasGo == null) return;
            UI.UiAnim.Open(_canvasGo, false);   // a canvas root: fade only

            // Fold the keybind revision into the signature: a rebind changes the key column
            // without changing the context, and the card would otherwise keep the stale text.
            int ctx = Context(ed, s);
            int sig = unchecked((ctx | (Keybinds.Revision << 8)) * 31 + _learnRev + PrismBridge.MenuKey.Text.GetHashCode());
            if (sig != _sig) { _sig = sig; Compose(ctx); }
            Place();
        }

        internal static void Dispose()
        {
            if (_canvasGo != null) Object.Destroy(_canvasGo);
            _canvasGo = null; _textGo = null; _tmp = null; _plate = null;
            _sig = int.MinValue; _lastBottom = float.NaN; _lastRight = float.NaN;
        }

        private static int Context(scnEditor ed, Settings s)
        {
            if (EventSelect.On) return Picking;
            int ctx = 0;
            int sel = 0;
            try { sel = ed.selectedFloors != null ? ed.selectedFloors.Count : 0; } catch { }
            ctx |= sel == 0 ? NoSel : Sel;
            try { if (EditorEventPanel.IsOpen) ctx |= EventPanel; } catch { }
            return ctx;
        }

        private static void EnsureBuilt()
        {
            if (_canvasGo != null) return;
            _canvasGo = new GameObject("SapphireKeyHints", typeof(RectTransform));
            Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Above every Sapphire surface (help is 949, dock chrome 948, popups 945-947):
            // the hints are a reference you look at WHILE something else is open, so they must
            // never be buried. Nothing here raycasts, so sitting on top costs no interaction.
            canvas.sortingOrder = 960;
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            // No GraphicRaycaster: nothing here is interactive, so the EventSystem should never
            // walk this canvas.

            // A translucent panel-coloured card: grey text straight on a busy level read poorly.
            var plateGo = new GameObject("Plate", typeof(RectTransform));
            plateGo.transform.SetParent(_canvasGo.transform, false);
            _plate = (RectTransform)plateGo.transform;
            _plate.anchorMin = _plate.anchorMax = _plate.pivot = new Vector2(1f, 0f);
            var card = plateGo.AddComponent<RoundedRectGraphic>();
            var pc = Theme.Panel; pc.a = 0.86f;
            card.color = pc;
            card.Radius = Theme.Corner;
            card.raycastTarget = false;

            _textGo = new GameObject("Hints", typeof(RectTransform));
            _textGo.transform.SetParent(_plate, false);
            var r = (RectTransform)_textGo.transform;
            // Bottom-left inside the card: text is bottom-aligned, so the list grows upward and
            // the rect height never has to be recomputed.
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 0f);
            r.anchoredPosition = new Vector2(PadX, PadY);
            r.sizeDelta = new Vector2(BoxW, 0f);
            _tmp = UIBuilder.Tmp(_textGo, "", FontSize, TextAnchor.LowerLeft, Theme.Text);
            _tmp.enableWordWrapping = false;
            _tmp.lineSpacing = 6f;
        }

        private static void Compose(int ctx)
        {
            if (_tmp == null) return;
            string keyHex = ColorUtility.ToHtmlStringRGB(Theme.Text);
            string descHex = ColorUtility.ToHtmlStringRGB(Theme.TextMuted);
            _sb.Length = 0;
            foreach (var h in Table)
            {
                // Any-bit match on Ctx, but Not is a veto: a row whose keys are being consumed by
                // an active tool must not claim it still does its normal job.
                if (!(h.Ctx == Always || (ctx & h.Ctx) != 0) || (h.Not != 0 && (ctx & h.Not) != 0)) continue;
                if (Learned(h)) continue;
                if (_sb.Length > 0) _sb.Append('\n');
                _sb.Append("<color=#").Append(keyHex).Append('>').Append(KeyColumn(h)).Append("</color>")
                   .Append("<pos=").Append(KeyCol.ToString("0")).Append('>')
                   .Append("<color=#").Append(descHex).Append('>').Append(Loc.T(h.What)).Append("</color>");
            }
            _tmp.text = _sb.ToString();
            /* Right-flush with the mode chips below. The rect is right-anchored but the text is
               left-aligned inside it (the <pos> key column needs a left origin), so a fixed BoxW
               left a ragged gap on the right — shrink the rect to the text instead. Clamped: a
               bogus preferred width must never push the list off-screen. */
            _tmp.ForceMeshUpdate();
            float w = Mathf.Clamp(_tmp.preferredWidth, KeyCol + 80f, BoxW);
            ((RectTransform)_textGo.transform).sizeDelta = new Vector2(w, 0f);
            if (_plate != null) _plate.sizeDelta = new Vector2(w + PadX * 2f, _tmp.preferredHeight + PadY * 2f);
        }

        // Sits just above the timeline strip — and above the mode chips (EDIT / NO FAIL /
        // AUTO), which share this corner and used to sit under the hint text. Only writes when
        // the strip actually moved — an unconditional transform write per frame re-batches the
        // canvas.
        private static void Place()
        {
            float below = 0f;
            try { below = EditorEvents.BottomChromeTop; } catch { }
            // A gap above the timeline header: the header's top is flush, the hints are not.
            float bottom = (below > 0f ? below + 8f : 12f) + (EventSelect.On ? EventSelect.BarTop : 0f);
            // Its right edge lines up with the timeline header's last chip, and moves beside an open
            // right sidebar rather than over its last rows.
            float right = (EditorEvents.HeaderShown ? EditorEvents.HeadEndInset : Margin) + UI.PanelKit.DockedWidth(2);
            if (bottom == _lastBottom && right == _lastRight) return;
            _lastBottom = bottom; _lastRight = right;
            if (_plate != null) _plate.anchoredPosition = new Vector2(-right, bottom);
        }
    }
}
