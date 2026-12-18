using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sapphire.UI
{
    internal static class SettingsSearch
    {
        // List.Sort is unstable; equal scores must keep build order (tab order) or results shuffle.
        internal static void StableSortByKey<T>(List<KeyValuePair<int, T>> items)
        {
            var idx = new int[items.Count];
            for (int i = 0; i < idx.Length; i++) idx[i] = i;
            var copy = items.ToArray();
            Array.Sort(idx, (a, b) => { int c = copy[a].Key.CompareTo(copy[b].Key); return c != 0 ? c : a.CompareTo(b); });
            for (int i = 0; i < idx.Length; i++) items[i] = copy[idx[i]];
        }
    }

    /* What the menu and the editor's uGUI panels share: the settings, the accent, the panel font,
       the one EventSystem, and the hotkey. */
    internal static class UICore
    {
        private static Action _onSettingsChanged;
        private static Settings _settings;

        public static Settings Settings { get { return _settings; } }
        public static Action OnSettingsChanged { get { return _onSettingsChanged; } }

        public static void Initialize(Settings settings, Action onChanged, List<FontLoader.FontEntry> fonts)
        {
            _settings = settings;
            _onSettingsChanged = onChanged;
            // Before any panel is built, so widgets pick up the right accent and font.
            Theme.Overlays.SetScale(settings.OverlayScale);
            settings.OverlayScale = Theme.Overlays.Scale;
            Theme.ApplyAccent(new Color(settings.UiAccentR, settings.UiAccentG, settings.UiAccentB, 1f));
            var font = FontLoader.Find(fonts, settings.UiFontName) ?? (fonts.Count > 0 ? fonts[0] : null);
            if (font != null && font.TmpFont != null) Theme.ApplyFont(font.TmpFont);
            EnsureEventSystem();
        }

        public static void ApplyAccent(Color color)
        {
            _settings.UiAccentR = color.r;
            _settings.UiAccentG = color.g;
            _settings.UiAccentB = color.b;
            Theme.ApplyAccent(color);
        }

        // Sapphire runs alongside the game's own EventSystem. Only add one if none exists.
        private static void EnsureEventSystem()
        {
            if (UnityEngine.Object.FindAnyObjectByType<EventSystem>() != null) return;
            var esGo = new GameObject("SapphireEventSystem");
            UnityEngine.Object.DontDestroyOnLoad(esGo);
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<StandaloneInputModule>();
        }

        // Two EventSystems in one scene (ours, DDOL, + the game's editor one) makes Unity flake
        // between them — dead TMP carets, lost typing. When the game provides one, drop ours.
        // Consecutive clean checks before we stop scanning (see below).
        private static int _dedupClean;

        // A scene load is the only thing that can introduce a second EventSystem — re-arm there.
        internal static void ArmDedup() => _dedupClean = 0;

        internal static void DedupEventSystem()
        {
            /* This solves a one-time startup race, but ran a whole-scene FindObjectsByType
               (plus its array allocation) 1.3×/sec for the entire session. Stand down once
               the scene has looked clean for a few consecutive checks; a scene load re-arms
               it, which is the only time a second EventSystem can appear. */
            if (_dedupClean >= 4) return;
            EventSystem[] all;
            try { all = UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None); }
            catch { return; }
            if (all == null || all.Length < 2) { _dedupClean++; return; }
            _dedupClean = 0;

            bool hasGameOwned = false;
            foreach (var e in all)
                if (e != null && e.gameObject.name != "SapphireEventSystem") { hasGameOwned = true; break; }
            if (!hasGameOwned) return;

            foreach (var e in all)
            {
                if (e != null && e.gameObject.name == "SapphireEventSystem")
                {
                    SapphireLog.Log("Dropping redundant SapphireEventSystem (game supplies one)");
                    UnityEngine.Object.Destroy(e.gameObject);
                }
            }
        }

        public static void HandleUpdate()
        {
            PrismBridge.TickMenu();
            if (PrismBridge.MenuCapturing) return;   // the key is being bound, not pressed
            // Alt+E, with the Prism chords (Alt+P settings, Alt+D debug). Through PrismBridge's
            // MacKeys wrappers: Unity drops letters while Option is held on macOS.
            bool alt = PrismBridge.KeyHeld(KeyCode.LeftAlt) || PrismBridge.KeyHeld(KeyCode.RightAlt);
            // Exactly Alt+E: Ctrl+Shift+E is the game's open-the-editor chord, and Windows reports
            // AltGr (AltGr+E types the euro sign) as Ctrl+Alt.
            bool extra = PrismBridge.KeyHeld(KeyCode.LeftShift) || PrismBridge.KeyHeld(KeyCode.RightShift)
                || PrismBridge.KeyHeld(KeyCode.LeftControl) || PrismBridge.KeyHeld(KeyCode.RightControl);
            if (PrismBridge.KeyDown(KeyCode.E) && alt && !extra) PrismBridge.ToggleMenu();
            TickScaleKeys();
        }

        // Ctrl/Cmd + = / - steps the editor panels' scale by 10%; + 0 puts it back to 100%.
        // The game's editor reads none of these keys (only level select reads 0, bare).
        private static void TickScaleKeys()
        {
            if (!Input.anyKeyDown || FieldNav.Typing) return;
            if (!(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand))) return;
            try { if (scnEditor.instance == null) return; } catch { return; }
            float s = Theme.Overlays.Scale;
            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) s += .1f;
            else if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) s -= .1f;
            else if (Input.GetKeyDown(KeyCode.Alpha0) || Input.GetKeyDown(KeyCode.Keypad0)) s = 1f;
            else return;
            Theme.Overlays.SetScale(Mathf.Round(s * 10f) / 10f);   // clamped to .5-2 there
            MainClass.Settings.OverlayScale = Theme.Overlays.Scale;
        }
    }

    // Search result rows navigate on pointer DOWN — the same event deselects the search
    // input, whose delayed-hide grace window this beats.
    internal class SearchRowDown : MonoBehaviour, IPointerDownHandler
    {
        public Action OnDown;
        public void OnPointerDown(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) OnDown?.Invoke();
        }
    }
}
