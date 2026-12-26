using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace PrismLib.Bootstrap
{
    /// <summary>
    /// A window's shortcut the player can change, as text: a key with the modifiers held ("Alt+P", "Ctrl+Shift+F5").
    /// Copy this file into the mod unchanged. It names no PrismLib.dll type: the mod hands over where the choice is
    /// read from (PrismLib.Config, or its own settings).
    /// </summary>
    internal sealed class PrismShortcut
    {
        private const int Shift = 1, Ctrl = 2, Alt = 4, Cmd = 8;   // PrismLib.KeyMods
        private readonly string _preset;
        private readonly Func<string> _chosen;
        private string _parsed;
        private int _mods;
        private KeyCode _key;

        /// <summary>chosen: the player's choice, or null or nothing for none, which leaves the preset.</summary>
        internal PrismShortcut(string preset, Func<string> chosen) { _preset = preset; _chosen = chosen; }

        internal string Text { get { string t = _chosen(); return string.IsNullOrEmpty(t) ? _preset : t; } }
        /// <summary>As the player reads it: "Option + P" on a Mac.</summary>
        internal string Shown { get { return Show(Text); } }

        /// <summary>It went down this frame, with its own modifiers and no other. Ask every frame, before any early return:
        /// on a Mac a letter's press is a change since the frame before.</summary>
        internal bool Pressed()
        {
            string text = Text;
            if (text != _parsed)
            {
                _parsed = text;
                if (!Parse(text, out _mods, out _key)) Parse(_preset, out _mods, out _key);
            }
            return Down(_key) && HeldMods() == _mods;
        }

        /// <summary>The key that went down this frame with the modifiers held, "" for Escape, null for none yet: a modifier
        /// alone is no shortcut. Ask every frame while one is being recorded.</summary>
        internal static string Read(Func<KeyCode, bool> usable = null)
        {
            var hit = KeyCode.None;
            foreach (KeyCode k in Keys)   // all of them, whatever was hit: see Pressed
                if (Down(k) && hit == KeyCode.None && (usable == null || usable(k))) hit = k;
            // Unity's own Escape, which every window closes on: a Mac's window server has it a frame before, and the
            // recording would be over by the frame Unity closes the window it was in.
            if (Input.GetKeyDown(KeyCode.Escape)) return "";
            return hit == KeyCode.None ? null : Join(HeldMods(), "+", "Ctrl", "Cmd", "Alt", "Shift") + hit;
        }

        /// <summary>Text that is no shortcut comes back as it is.</summary>
        internal static string Show(string text)
        {
            int mods; KeyCode key;
            if (!Parse(text, out mods, out key)) return text ?? "";
            bool mac = Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.OSXEditor;
            string name = key.ToString();
            int mark = Array.IndexOf(Marked, key);
            if (mark >= 0) name = Marks[mark].ToString();
            else if (name.Length == 6 && name.StartsWith("Alpha", StringComparison.Ordinal)) name = name.Substring(5);
            else if (key == KeyCode.Return) name = "Enter";
            return Join(mods, " + ", "Ctrl", mac ? "Cmd" : "Win", mac ? "Option" : "Alt", "Shift") + name;
        }

        internal static bool Parse(string text, out int mods, out KeyCode key)
        {
            mods = 0; key = KeyCode.None;
            string[] parts = (text ?? "").Split('+');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                int m = parts[i] == "Shift" ? Shift : parts[i] == "Ctrl" ? Ctrl : parts[i] == "Alt" ? Alt : parts[i] == "Cmd" ? Cmd : 0;
                if (m == 0) return false;
                mods |= m;
            }
            string name = parts[parts.Length - 1];
            // A number would parse as the key of that code.
            return name.Length > 0 && !char.IsDigit(name[0]) && Enum.TryParse(name, out key) && key != KeyCode.None;
        }

        private static readonly KeyCode[] Marked = { KeyCode.LeftBracket, KeyCode.RightBracket, KeyCode.Comma, KeyCode.Period, KeyCode.Slash,
            KeyCode.Backslash, KeyCode.Semicolon, KeyCode.Quote, KeyCode.Minus, KeyCode.Equals, KeyCode.BackQuote };
        private const string Marks = "[],./\\;'-=`";

        private static readonly KeyCode[] Keys = AllKeys();
        // The keyboard's, without Escape and the modifiers (RightShift to AltGr); every one once, as some have two names.
        private static KeyCode[] AllKeys()
        {
            var keys = new List<KeyCode>();
            foreach (KeyCode k in Enum.GetValues(typeof(KeyCode)))
                if (k > KeyCode.None && k < KeyCode.Mouse0 && k != KeyCode.Escape && (k < KeyCode.RightShift || k > KeyCode.AltGr) && !keys.Contains(k)) keys.Add(k);
            return keys.ToArray();
        }

        private static string Join(int mods, string by, string ctrl, string cmd, string alt, string shift)
        {
            return ((mods & Ctrl) != 0 ? ctrl + by : "") + ((mods & Cmd) != 0 ? cmd + by : "")
                 + ((mods & Alt) != 0 ? alt + by : "") + ((mods & Shift) != 0 ? shift + by : "");
        }

        private static int HeldMods()
        {
            return (Held(KeyCode.LeftShift) || Held(KeyCode.RightShift) ? Shift : 0)
                 | (Held(KeyCode.LeftControl) || Held(KeyCode.RightControl) ? Ctrl : 0)
                 | (Held(KeyCode.LeftAlt) || Held(KeyCode.RightAlt) || Held(KeyCode.AltGr) ? Alt : 0)
                 | (Held(KeyCode.LeftCommand) || Held(KeyCode.RightCommand) || Held(KeyCode.LeftWindows) || Held(KeyCode.RightWindows) ? Cmd : 0);
        }

        // Unity drops letters while Option is held on a Mac, so they are asked of PrismLib.UI's MacKeys, which an older
        // copy that another mod loaded may lack.
        private static bool _noMacKeys;
        private static bool Down(KeyCode k)
        {
            if (!_noMacKeys) try { return MacDown(k); } catch (Exception) { _noMacKeys = true; }
            return Input.GetKeyDown(k);
        }
        private static bool Held(KeyCode k)
        {
            if (!_noMacKeys) try { return MacHeld(k); } catch (Exception) { _noMacKeys = true; }
            return Input.GetKey(k);
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool MacDown(KeyCode k) { return PrismLib.UI.Toolkit.MacKeys.Down(k); }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool MacHeld(KeyCode k) { return PrismLib.UI.Toolkit.MacKeys.Held(k); }
    }
}
