using System.Collections.Generic;
using UnityEngine;
using Sapphire.UI.Pages;

namespace Sapphire
{
    /* One rebindable key: a KeyCode plus Shift / Alt flags. Serialized inside Settings, so public. */
    public class KeyBindDto
    {
        public string Id = "";
        public KeyCode Key = KeyCode.None;
        public bool Shift = false;
        public bool Alt = false;
    }

    // Stable ids. Persisted BY NAME, so the enum can be reordered freely; only renaming an entry
    // loses a user's binding (it falls back to the default).
    internal enum Bind
    {
        QuickChart,
        QcSwirl, QcSetSpeed, QcSpeedDown, QcSpeedUp, QcPause, QcLocate, QcAnglePad, QcMoveTrack, QcHold, QcHoldHits, QcEdit,
        ToolPrev, ToolSlot, ToolSlotSave, HzTool,
        ExPatterns, ExHideTile, ExPlaceSegment,
        DeleteTileEvents, HitsoundToggle,
        ChartHelper,
        MtSwap,
        ModeToggle,
        EventSearch,
        SelectEvents,
        LaneHeights,
    }

    /* Sapphire's rebindable keys.

       COLLISION RULE (verified in the scnEditor keybind-registration IL): the editor registers
       its 17 keyboard tile-placement keys — a b c d e h j m n q s t v w x y z — under BOTH
       KeyModifier.None AND Shift, matched by EXACT modifier equality. So Shift+<tile letter> is
       NOT free; only the letters the game never places a tile with are — f g i k l o p r u — plus
       any key under Ctrl/Cmd/Alt (which every Sapphire hotkey path returns on anyway, since those
       belong to game chords). Every default below sits inside that safe set. A user can rebind
       outside it; that is their call, and the settings page says so.

       Defaults match what Sapphire shipped with, so an existing install feels unchanged. */
    internal static class Keybinds
    {
        internal struct Def
        {
            public readonly Bind Id;
            public readonly string Group, Label;   // both are Loc keys
            public readonly KeyCode Key;
            public readonly bool Shift, Alt;
            public Def(Bind id, string group, string label, KeyCode key, bool shift, bool alt = false)
            { Id = id; Group = group; Label = label; Key = key; Shift = shift; Alt = alt; }
        }

        internal static readonly Def[] All =
        {
            // 'K' is not a tile-placement key, so Shift+K is free; the toolbar's Q cell toggles
            // the same mode (Shift+Q would collide — 'q' IS a tile key).
            new Def(Bind.QuickChart,   "Modes",       "Quick chart mode",           KeyCode.K, true),

            new Def(Bind.QcSwirl,      "Quick chart", "Swirl on/off",               KeyCode.I, false),
            new Def(Bind.QcSetSpeed,   "Quick chart", "Set speed",                  KeyCode.O, false),
            new Def(Bind.QcSpeedDown,  "Quick chart", "Halve speed",                KeyCode.LeftBracket, false),
            new Def(Bind.QcSpeedUp,    "Quick chart", "Double speed",               KeyCode.RightBracket, false),
            new Def(Bind.QcPause,      "Quick chart", "Pause event",                KeyCode.P, true),
            new Def(Bind.QcLocate,     "Quick chart", "Tile location event",        KeyCode.L, true),
            new Def(Bind.QcAnglePad,   "Quick chart", "Angle pad",                  KeyCode.G, true),
            // Ctrl+H is the game's shortcuts panel (and Cmd+H hides the app on macOS), and
            // Shift+H/M/T are tile keys, so these sit on free letters.
            new Def(Bind.QcMoveTrack,  "Quick chart", "Move tile event",            KeyCode.R, true),
            new Def(Bind.QcHold,       "Quick chart", "Hold event",                 KeyCode.O, true),
            // Bare I is the swirl toggle; Shift+I is free (i is not a tile key).
            new Def(Bind.QcHoldHits,   "Quick chart", "Hold + extra hits",          KeyCode.I, true),
            // U: not a tile key and unbound in the game (only Ctrl+U), so no modifier is needed.
            new Def(Bind.QcEdit,       "Quick chart", "Edit this tile's event",     KeyCode.U, false),

            new Def(Bind.ToolPrev,     "Tools",       "Previous tool",              KeyCode.Comma, false),
            new Def(Bind.ToolSlot,     "Tools",       "Saved tool slot",            KeyCode.Period, false),
            new Def(Bind.ToolSlotSave, "Tools",       "Save current tool to slot",  KeyCode.Period, true),
            // 'F' is one of the free letters (not a tile-placement key), so Shift+F is clear.
            new Def(Bind.HzTool,       "Tools",       "Hz tool",                    KeyCode.F, true),

            // Experimental tools ship unbound: no default can be proven clear of every chord a
            // charter already uses, and these only exist while the experimental switch is on.
            new Def(Bind.ExPatterns,     "Experimental", "Patterns panel",          KeyCode.None, false),
            new Def(Bind.ExHideTile,     "Experimental", "Hide / show tile",        KeyCode.None, false),
            new Def(Bind.ExPlaceSegment, "Experimental", "Place track segment",     KeyCode.None, false),

            // The game binds bare/Ctrl Backspace to deleting tiles; Alt+Backspace is unbound.
            new Def(Bind.DeleteTileEvents, "Events",   "Delete events on tile",     KeyCode.Backspace, false, true),
            // Alt+letter is free except Alt+A/B/F/N.
            new Def(Bind.HitsoundToggle, "Playback",   "Hitsounds on/off",          KeyCode.H, false, true),

            // Appended last: Down() indexes by enum value, so the enum and this table share order.
            // U is not a tile key and the game binds only Ctrl+U, so Shift+U is clear.
            new Def(Bind.ChartHelper,    "Tools",        "Chart helper",            KeyCode.U, true),
            new Def(Bind.MtSwap,         "Tools",        "Multitrack: edit as track / back", KeyCode.None, false),
            // Alt+M: no Prism mod or game chord uses it, and Option+M is no macOS dead key.
            new Def(Bind.ModeToggle,     "Playback",     "Edit / play mode",        KeyCode.M, false, true),
            // The game binds only Ctrl+/ (rotate 180).
            new Def(Bind.EventSearch,    "Events",       "Find an event",           KeyCode.Slash, false),
            // G: not a tile key, and the editor binds it to nothing.
            new Def(Bind.SelectEvents,   "Events",       "Select events",           KeyCode.G, false),
            // Alt+L: free in the game (it binds Alt+A/B/F/N) and in the other Prism mods; Option+L is no macOS dead key.
            new Def(Bind.LaneHeights,    "Events",       "Reset timeline lane heights", KeyCode.L, false, true),
        };

        // Bumped on every change. Per-frame consumers (the key-hint card) fold this into their
        // change signature instead of diffing every bind.
        internal static int Revision { get; private set; }

        private static readonly KeyCode[] _key = new KeyCode[All.Length];
        private static readonly bool[] _shift = new bool[All.Length];
        private static readonly bool[] _alt = new bool[All.Length];
        private static bool _loaded;

        internal static bool ShiftHeld =>
            PrismBridge.KeyHeld(KeyCode.LeftShift) || PrismBridge.KeyHeld(KeyCode.RightShift);

        // Option on a Mac keyboard.
        internal static bool AltHeld =>
            PrismBridge.KeyHeld(KeyCode.LeftAlt) || PrismBridge.KeyHeld(KeyCode.RightAlt);

        /* True on the frame this bind's key goes down WITH its exact Shift state. Callers must
           still filter Ctrl/Cmd/Alt themselves — matching Shift alone would let a game chord
           (Ctrl+I, say) fire a quick-chart action. */
        internal static bool Down(Bind b)
        {
            Ensure();
            int i = (int)b;
            var k = _key[i];
            if (k == KeyCode.None) return false;            // deliberately unbound
            // Unity drops some letters under Option on macOS; PrismBridge.KeyDown reads them there.
            bool down = _alt[i] ? PrismBridge.KeyDown(k) : Input.GetKeyDown(k);
            if (!down || ShiftHeld != _shift[i] || AltHeld != _alt[i]) return false;
            // Another mod is swallowing the keyboard game-wide (Topaz does it while its panel is
            // open, and its block exempts only its own key). Firing here would act on a keystroke
            // the user aimed at that panel.
            if (PrismBridge.Available && PrismBridge.InputHeldElsewhere()) return false;
            EditorKeyHints.Used(b);
            return true;
        }

        internal static KeyCode Key(Bind b) { Ensure(); return _key[(int)b]; }
        internal static bool Shift(Bind b) { Ensure(); return _shift[(int)b]; }
        internal static bool Alt(Bind b) { Ensure(); return _alt[(int)b]; }

        // "Shift+G" / "I" / "[" / "—" when unbound.
        internal static string Label(Bind b)
        {
            Ensure();
            int i = (int)b;
            if (_key[i] == KeyCode.None) return "—";
            string k = KeyTokens.PrettyTokenLabel(KeyTokens.TokenFromKeyCode(_key[i]));
            return (_alt[i] ? "Alt+" : "") + (_shift[i] ? "Shift+" : "") + k;
        }

        // The other bind sharing this key+Shift, or null. Two binds on one key isn't fatal (the
        // first match in a caller's chain wins) but it silently kills the second, so the settings
        // page flags it rather than letting a user wonder.
        internal static string ConflictLabel(Bind b)
        {
            Ensure();
            int i = (int)b;
            if (_key[i] == KeyCode.None) return null;
            for (int j = 0; j < All.Length; j++)
                if (j != i && _key[j] == _key[i] && _shift[j] == _shift[i] && _alt[j] == _alt[i])
                    return Loc.T(All[j].Label);
            return null;
        }

        internal static void Set(Bind b, KeyCode key, bool shift, bool alt = false)
        {
            Ensure();
            int i = (int)b;
            if (_key[i] == key && _shift[i] == shift && _alt[i] == alt) return;
            _key[i] = key; _shift[i] = shift; _alt[i] = alt;
            Revision++;
            Persist();
            if (PrismBridge.Available) PrismBridge.SyncKeys();   // so conflict reports track rebinds
        }

        internal static void ResetAll()
        {
            Ensure();
            for (int i = 0; i < All.Length; i++) { _key[i] = All[i].Key; _shift[i] = All[i].Shift; _alt[i] = All[i].Alt; }
            Revision++;
            Persist();
        }

        // ── storage ──────────────────────────────────────────────────────────

        private static void Ensure()
        {
            if (_loaded) return;
            for (int i = 0; i < All.Length; i++)
            {
                // Down() indexes by enum value; a def out of enum order silently fires another bind.
                if ((int)All[i].Id != i) SapphireLog.Log("Keybinds: table out of enum order at " + All[i].Id);
                _key[i] = All[i].Key; _shift[i] = All[i].Shift; _alt[i] = All[i].Alt;
            }
            var s = MainClass.Settings;
            // Don't latch on defaults if a tick beats settings loading — retry next call, or a
            // user's saved binds would be invisible for the rest of the session.
            if (s == null) return;
            _loaded = true;
            if (s.Keybinds == null) return;
            foreach (var dto in s.Keybinds)
            {
                if (dto == null || string.IsNullOrEmpty(dto.Id)) continue;
                for (int i = 0; i < All.Length; i++)
                {
                    if (All[i].Id.ToString() != dto.Id) continue;
                    _key[i] = dto.Key; _shift[i] = dto.Shift; _alt[i] = dto.Alt;
                    break;                                  // unknown ids just fall through
                }
            }
        }

        private static void Persist()
        {
            var s = MainClass.Settings;
            if (s == null) return;
            s.Keybinds = new List<KeyBindDto>();
            for (int i = 0; i < All.Length; i++)
                s.Keybinds.Add(new KeyBindDto { Id = All[i].Id.ToString(), Key = _key[i], Shift = _shift[i], Alt = _alt[i] });
            MainClass.SaveSettings();
        }

        // Modifier keys can't BE a bind — the rebind listener sees LeftShift before the real key
        // when a user presses Shift+G, and binding "LShift" there would be the wrong answer.
        internal static bool IsModifier(KeyCode kc)
        {
            switch (kc)
            {
                case KeyCode.LeftShift: case KeyCode.RightShift:
                case KeyCode.LeftControl: case KeyCode.RightControl:
                case KeyCode.LeftAlt: case KeyCode.RightAlt:
                case KeyCode.LeftCommand: case KeyCode.RightCommand:
                    return true;
                default: return false;
            }
        }
    }
}
