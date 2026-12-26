using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using PrismLib.UI.Toolkit;
using UnityEngine;

namespace Sapphire
{
    /* Sapphire's side of PrismLib (github.com/PrismMods/PrismLib).

       Sapphire, Topaz and Quartz write the same globals and read the same keyboard, and neither
       can see the other doing it. PrismLib is where they say so. It installs itself — see
       PrismBootstrap — so there is nothing for the user to add.

       EVERY PrismLib type stays inside this file, in METHOD BODIES only, and every method here that
       touches one is called solely after Available has been checked. Two separate rules, both
       load-bearing on a machine where the library never arrived — which is exactly the machine that
       must keep working:

         - No PrismLib type may appear in a FIELD, because field types are part of the class layout
           and are resolved when the type itself loads, before any method runs. A `ModHandle _me`
           field made this whole class unloadable and took the mod down with it:
           "TypeLoadException - Could not load type of field 'Sapphire.PrismBridge:_me'". Hence the
           object fields and the casts.
         - No caller outside this file may mention a PrismLib type, because the CLR resolves a
           method's types when that method is JITted. */
    internal static class PrismBridge
    {
        internal static bool Available { get; private set; }

        internal static void Init()
        {
            try { UseWords(); } catch { }   // Words is new in PrismLib.UI 0.3.12: an older copy stays English
            try
            {
                // Paths from the loader, not guessed from where the code loaded: under UMMBridge the guess
                // put PrismLib in steamapps/. The bundle is the PrismLib.dll release.sh ships.
                var host = MainClass.Host;
                if (!PrismLib.Bootstrap.PrismBootstrap.Ensure(SapphireLog.Log, new Version(0, 3, 9), host.ModsRoot,
                        System.IO.Path.Combine(host.Payload, PrismLib.Bootstrap.PrismBootstrap.BundleName))) return;
                Wire();
                Available = true;
            }
            catch (Exception e) { SapphireLog.Log("PrismLib unavailable: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Wire()
        {
            Version v;
            Version.TryParse((MainClass.ModVersion ?? "0.0.0").Split('-')[0], out v);
            var me = PrismLib.Prism.Register("Sapphire", v ?? new Version(0, 0, 0));
            _me = me;
            PrismLib.Prism.Log = SapphireLog.Log;
            PrismLib.Keys.KeyName = i => ((KeyCode)i).ToString();
            // So the other mods' scroll-zoom and click handling can stand down over our panels.
            me.ReportPointerOverUi(() => UI.PanelKit.AnyPanelHovered());
            RegisterKeys(me);
            me.DescribeSettings(new[] { new PrismLib.SettingEntry {
                Id = MenuSlot, Kind = PrismLib.SettingKind.Shortcut, Label = "Sapphire menu", Page = "Shortcuts", Tooltip = MenuKeyTip,
                Keywords = new[] { "shortcut", "hotkey", "key", "keybind" }, Get = () => MenuKey.Text, Set = v => ChooseMenuKey((string)v),
            } });

            // What this mod contributes to the shared debug window. Pulled, never pushed: the
            // delegates only run while someone is looking at that tab.
            TakeDebugClaim(me);
            me.AddLog("log", () => SapphireLog.ReadTail().Split('\n'), SapphireLog.LogPath, SapphireLog.Clear);
            me.AddFields("Editor", EditorFields);
        }

        // ── shortcuts ────────────────────────────────────────────────────────

        private const string MenuSlot = "keys.Sapphire.SettingsPanel";
        internal const string MenuKeyLabel = "Sapphire settings", MenuKeyTip = "The keys that open and close this menu. Click, then press a key together with Ctrl, Alt or Cmd, or one of F1 to F15.";
        internal static readonly PrismLib.Bootstrap.PrismShortcut MenuKey = Shortcut("Alt+E", MenuSlot);
        private static readonly PrismLib.Bootstrap.PrismShortcut SettingsKey = Shortcut("Alt+P", "keys.SettingsPanelPrism"), DebugKey = Shortcut("Alt+D", "keys.DebugPanel");
        private static PrismLib.Bootstrap.PrismShortcut Shortcut(string preset, string slot)
            => new PrismLib.Bootstrap.PrismShortcut(preset, () => Available ? Chosen(slot) : null);
        [MethodImpl(MethodImplOptions.NoInlining)] private static string Chosen(string slot) => PrismLib.Config.Get(slot);

        // Keys.Choose is newer than a PrismLib another mod may have loaded: there the shortcut stays as it is.
        internal static void ChooseMenuKey(string chord)
        {
            if (Available) try { Choose(MenuSlot, chord); } catch (Exception e) { SapphireLog.Log("[prism] shortcut not changed: " + e.Message); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static void Choose(string slot, string chord) => PrismLib.Keys.Choose(slot, chord);

        /// Register the EFFECTIVE binds (Keybinds.Def carries defaults, the user rebinds them), so
        /// a conflict report is about the keys actually live.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SyncKeys() => RegisterKeys(_me as PrismLib.ModHandle);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RegisterKeys(PrismLib.ModHandle me)
        {
            if (me == null) return;
            try
            {
                foreach (var d in Keybinds.All)
                {
                    var key = Keybinds.Key(d.Id);
                    if (key == KeyCode.None) continue;
                    var m = PrismLib.KeyMods.None;
                    if (Keybinds.Shift(d.Id)) m |= PrismLib.KeyMods.Shift;
                    if (Keybinds.Alt(d.Id)) m |= PrismLib.KeyMods.Alt;
                    me.BindKey(d.Id.ToString(), (int)key, m, Loc.T(d.Label));
                }
                // Not in the Bind table. PrismLib puts the player's own choice in place of any of these.
                me.BindKey("SettingsPanel", (int)KeyCode.E, PrismLib.KeyMods.Alt, "Open the settings panel");
                me.BindKey("DebugPanel", (int)KeyCode.D, PrismLib.KeyMods.Alt, "Open the debug panel");
                me.BindKey("SettingsPanelPrism", (int)KeyCode.P, PrismLib.KeyMods.Alt, "Open the Prism settings panel");
            }
            catch { }
        }

        // Opaque on purpose — see the class comment. Cast at use, never in the field type.
        private static object _me;
        private static object _hud;

        /* Editor Mode owns the gameplay HUD: the mode cluster carries difficulty / no-fail /
           autoplay itself, so the game's own corner icons come down. Topaz's overlays sit in the
           same corner, hence the claim — and hence Tweaks' older reflection hook into
           Topaz.Settings.ExternalEditorSuppress, which stays for Topaz builds that predate
           PrismLib. */
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ClaimHud(bool on)
        {
            try
            {
                var me = _me as PrismLib.ModHandle;
                if (on) { if (_hud == null && me != null) _hud = me.ClaimState(PrismLib.StateKey.GameHud, "Editor Mode"); }
                else if (_hud != null) { ((PrismLib.Claim)_hud).Release(); _hud = null; }
            }
            catch { }
        }

        /// True when the pointer is over ANY mod's interface — ours, another Prism mod's, or a
        /// PrismLib window. What the editor needs before it acts on a scroll or a click.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool PointerOverAnyUi()
        {
            try { return PrismLib.Prism.PointerOverModUi(); }
            catch { return false; }
        }

        /* Ranked search match, lower is better, -1 for none. PrismLib's shared scorer: exact >
           prefix > word start > letters in order, so "mvcam" finds Move Camera and Sapphire's
           pickers rank the way the Prism settings window does. Without the library it is the plain
           substring test every picker used before. Idea from Overlayer v5's completion popups, which
           rank; PrismLib's scorer was already the house answer, so nothing new was written. */
        internal static int Score(string text, string query)
        {
            if (string.IsNullOrEmpty(query) || query.Trim().Length == 0) return 0;
            if (string.IsNullOrEmpty(text)) return -1;
            if (Available) try { return SharedScore(text, query); } catch { }
            return text.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int SharedScore(string text, string query) => PrismLib.Search.Score(text, query);

        /// Best of several fields; -1 when none match.
        internal static int ScoreAny(string query, params string[] fields)
        {
            int best = -1;
            foreach (var f in fields)
            {
                int sc = Score(f, query);
                if (sc >= 0 && (best < 0 || sc < best)) best = sc;
            }
            return best;
        }

        /// True while ANOTHER mod is swallowing the keyboard game-wide (Topaz does it while its
        /// panel is open). Sapphire's hotkeys stand down rather than firing on keys meant for it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool InputHeldElsewhere()
        {
            try
            {
                var owner = PrismLib.Claims.OwnerOf(PrismLib.StateKey.InputCapture);
                return owner != null && owner != "Sapphire";
            }
            catch { return false; }
        }

        // ── shared debug window ──────────────────────────────────────────────

        /* Alt+D, the SAME chord in every Prism mod, because the window itself is shared: it
           shows every registered mod's log and fields, not just this one's. Both mods poll the
           chord; the StateKey.DebugPanel claim decides which one actually draws, so the user gets
           one window instead of two identical ones.

           A typed PrismLib.UI field is fine here. That assembly ships inside the mod folder, unlike
           PrismLib.dll, which may never install — which is why the handles above stay object. */
        private static DebugPanel _debug;
        private static SettingsPanel _settings;
        private static object _debugClaim;
        // Plain bool, so TickDebug can consult it without touching a PrismLib type.
        private static bool _ownsDebug;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool FpsShown() => PrismLib.Config.GetBool(PrismLib.Prism.FpsKey);

        /* PrismLib's stand-down of mods that break this game build (Quartz on 2.x). Guards is
           newer than PrismLib 0.3.9, so an older installed copy throws here — once, then never
           again; the loss is only that guard. */
        private static bool _guardsGone;

        private static void TickGuards()
        {
            if (_guardsGone || !Available) return;
            try { TickGuardsShared(); }
            catch (Exception) { _guardsGone = true; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TickGuardsShared() => PrismLib.Guards.Tick();

        // PrismLib's animation duration and smooth scrolling -> every Facet window. Each copy is newer than a
        // PrismLib or PrismLib.UI another mod may have loaded, so each has its own guard: a miss stops only that
        // copy for the session (an old PrismLib without AnimDuration must not stop the smooth copy).
        private static bool _animGone, _smoothGone, _sizesGone, _loadGone;
        internal static void TickAnim()
        {
            if (!Available) return;
            if (!_animGone) { try { SetAnim(AnimMs()); } catch (Exception) { _animGone = true; } }
            if (!_smoothGone) { try { SetSmooth(SmoothOn(SmoothRaw())); } catch (Exception) { _smoothGone = true; } }
            if (!_sizesGone) { try { CopySizes(); } catch (Exception) { _sizesGone = true; } }
            if (!_loadGone) { try { CopyLoading(); } catch (Exception) { _loadGone = true; } }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static int AnimMs() => PrismLib.Prism.AnimDuration;
        [MethodImpl(MethodImplOptions.NoInlining)] private static void SetAnim(int ms) => PrismLib.UI.Toolkit.Anim.Duration = ms;
        // Through Config, never Prism.SmoothScroll, which a published 0.3.12 lacks (the key const compiles to its literal).
        [MethodImpl(MethodImplOptions.NoInlining)] private static string SmoothRaw() => PrismLib.Config.Get(PrismLib.Prism.SmoothKey);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void SetSmooth(bool on) => PrismLib.UI.Toolkit.Anim.SmoothScroll = on;
        // Null when never set, which WindowSizes reads as its default list.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CopySizes()
        {
            PrismLib.UI.Toolkit.WindowSizes.List = PrismLib.Config.Get(PrismLib.Prism.WindowSizesKey);
            PrismLib.UI.Toolkit.WindowSizes.Ratio = PrismLib.Config.Get(PrismLib.Prism.WindowRatioKey);
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CopyLoading()
        {
            PrismLib.UI.Toolkit.LoadBar.Logo = PrismLib.Prism.LoadingLogo;
            PrismLib.UI.Toolkit.LoadBar.Bar = PrismLib.Prism.LoadingBar;
        }
        // PrismLib's rule: off only for a trimmed "0" or "false" (any case); missing, empty or anything else is on,
        // so not Config.GetBool, which reads garbage as off.
        private static bool SmoothOn(string stored)
        {
            string v = (stored ?? "").Trim();
            return v != "0" && !v.Equals("false", StringComparison.OrdinalIgnoreCase);
        }

        internal static void TickDebug()
        {
            TickGuards();
            PrismLib.UI.Toolkit.FpsCounter.Tick(Available && FpsShown());
            TickAnim();

            /* Alt+D (debug) and Alt+P (Prism settings) until the player chooses others, the same in
               every Prism mod. Alt is the Prism modifier: the game and its editor use Ctrl chords
               (Ctrl+S saves the level), never Alt. Read before any early return: on macOS the
               letter's edge comes from a per-frame poll, because Unity drops letters while Option
               is held. */
            bool settings = SettingsKey.Pressed(), debug = DebugKey.Pressed();
            PrismLib.Bootstrap.PrismSettingRows.Tick();
            TickStore();
            // The wheel has to be polled: this game's input module does not forward it to UI
            // Toolkit panels, so a log would otherwise be unscrollable.
            PrismLib.UI.Toolkit.Ui.TickWheel(Input.mousePosition, Input.mouseScrollDelta.y);

            /* Undo and redo, only while a Prism window is open so the editor keeps its own Ctrl+Z
               the rest of the time. GetKeyDown on Z is fine here: the chord needs no Alt, so none
               of the macOS composition that broke Alt+letter applies. History is shared by every
               Prism mod, so exactly one poller may act on a press or one Ctrl+Z undoes two steps:
               the debug window's owner (Sapphire alone without PrismLib), and nobody while a shared
               layout editor is open, which reads Ctrl+Z itself. */
            if ((!Available || _ownsDebug) && PrismLib.UI.Toolkit.Ui.AnyWindowOpen && Input.GetKeyDown(KeyCode.Z)
                && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                 || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand))
                && !LayoutEditorOpen())
            {
                if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                    PrismLib.UI.Toolkit.History.Redo();
                else PrismLib.UI.Toolkit.History.Undo();
            }

            /* Escape closes the top Prism window. Only consumed when one was actually open, so the
               editor keeps its own Escape the rest of the time. */
            if (Input.GetKeyDown(KeyCode.Escape) && PrismLib.UI.Toolkit.Ui.AnyWindowOpen)
                PrismLib.UI.Toolkit.Ui.CloseTop();
            if (Available && !_ownsDebug) { if (_debug != null) _debug.Tick(); return; }

            /* Build it before it is wanted. Creating the panel costs a UIDocument, the first OS
               font atlas and the list's first layout — perhaps a frame and a half, which is a
               visible hitch if it lands on the keypress. Paying it once a few seconds into the
               session, while nobody is waiting, makes the first open instant. */
            if (_debug == null && Time.frameCount > 300) BuildDebug();
            // The settings window was still built on its keypress, which is the hitch coming back
            // by another door. Staggered so the two builds never land on the same frame.
            else if (_settings == null && Available && Time.frameCount > 420) BuildSettings();
            // Alt+P: every Prism mod's settings, drawn from the schema they describe.
            // A capture in progress owns the keyboard: do not also open a window with it.
            bool capturing = PrismLib.Bootstrap.PrismSettingRows.Capturing || MenuCapturing;
            if (settings && !capturing) ToggleSettings();
            if (_settings != null) _settings.Tick();
            if (capturing) return;
            if (debug && !UI.FieldNav.Typing) ToggleDebug();
            if (_debug != null) _debug.Tick();
        }

        /* PrismLib has no "a layout editor is open" signal, and the editor's host is another mod.
           Its surface is the UIDocument PrismLib.UI names PrismLayoutEditor, hidden with
           display:none. Asked only on a Ctrl+Z press. */
        private static bool LayoutEditorOpen()
        {
            foreach (var d in UnityEngine.Object.FindObjectsByType<UnityEngine.UIElements.UIDocument>(FindObjectsSortMode.None))
                if (d.name == "PrismLayoutEditor" && d.rootVisualElement != null
                    && d.rootVisualElement.style.display.value != UnityEngine.UIElements.DisplayStyle.None) return true;
            return false;
        }

        /* Unity drops some letters' keydowns while Option is held on macOS, depending on the key
           (in-game: Option+Shift+D and S arrive, K and P never do), so these read through MacKeys,
           which asks the window server there. MacKeys is new in PrismLib.UI 0.3.11 and another mod's
           older copy may be the one loaded; that falls back to Input, where a Mac has only the
           Ctrl+Shift chords. Keybinds reads its Alt binds through here too. */
        private static bool _noMacKeys;
        internal static bool KeyDown(KeyCode k)
        {
            if (!_noMacKeys) try { return MacKeyDown(k); } catch (Exception) { _noMacKeys = true; }
            return Input.GetKeyDown(k);
        }
        internal static bool KeyHeld(KeyCode k)
        {
            if (!_noMacKeys) try { return MacKeyHeld(k); } catch (Exception) { _noMacKeys = true; }
            return Input.GetKey(k);
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool MacKeyDown(KeyCode k) => MacKeys.Down(k);
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool MacKeyHeld(KeyCode k) => MacKeys.Held(k);

        internal static void ToggleDebug()
        {
            /* Everything here is logged, because the game disables exception capturing: without
               these lines a broken panel and a hotkey that never fired look identical. */
            try
            {
                if (Available && !_ownsDebug)
                {
                    // Another mod owns the window. Our button still works; it drives theirs.
                    RequestToggle();
                    return;
                }
                if (_debug == null) BuildDebug();
                if (_debug != null) _debug.Toggle();
            }
            catch (Exception e) { SapphireLog.Log("[prism] debug window FAILED: " + e); }
        }

        /* Window geometry outlives the session. A flat key=value file beside the mod's own data,
           not XML through the settings class: this is written on every drag frame, and it must not
           be able to corrupt real settings if the game dies mid-write. */
        private static string _storePath;
        private static Dictionary<string, string> _store;

        private static void WireWindowStore()
        {
            if (_store != null) return;
            _store = new Dictionary<string, string>();
            try
            {
                _storePath = System.IO.Path.Combine(MainClass.ModPath, "PrismWindows.txt");
                if (System.IO.File.Exists(_storePath))
                    foreach (var line in System.IO.File.ReadAllLines(_storePath))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0) _store[line.Substring(0, eq)] = line.Substring(eq + 1);
                    }
            }
            catch (Exception e) { SapphireLog.Log("[prism] window store unreadable: " + e.Message); }

            PrismLib.UI.Toolkit.Window.Read = k =>
            {
                string v;
                return _store.TryGetValue(k, out v) ? v : null;
            };
            PrismLib.UI.Toolkit.Window.Write = (k, v) =>
            {
                string had;
                if (_store.TryGetValue(k, out had) && had == v) return;   // dragging writes every frame
                _store[k] = v;
                _storeDirty = true;
            };
        }

        private static bool _storeDirty;
        private static float _storeFlushAt;

        /// Flush at most once a second: a drag would otherwise write the file on every frame.
        private static void TickStore()
        {
            if (!_storeDirty || _store == null || _storePath == null) return;
            if (Time.unscaledTime < _storeFlushAt) return;
            _storeFlushAt = Time.unscaledTime + 1f;
            _storeDirty = false;
            try
            {
                var lines = new List<string>();
                foreach (var kv in _store) lines.Add(kv.Key + "=" + kv.Value);
                System.IO.File.WriteAllLines(_storePath, lines.ToArray());
            }
            catch (Exception e) { SapphireLog.Log("[prism] window store unwritable: " + e.Message); }
        }

        internal static void ToggleSettings()
        {
            try
            {
                if (!Available) { SapphireLog.Log("[prism] settings window needs PrismLib"); return; }
                if (_settings == null) BuildSettings();
                if (_settings != null) _settings.Toggle();
            }
            catch (Exception e) { SapphireLog.Log("[prism] settings window FAILED: " + e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BuildSettings()
        {
            try
            {
                UI.Theme.PushTokens();
                WireWindowStore();
                PrismLib.UI.Toolkit.Ui.Log = m => SapphireLog.Log("[prism] " + m);
                _settings = Wearing(() => new SettingsPanel("Prism · Settings", SettingRows));
                if (!UiOnFacet()) try { UseSharedMatcher(_settings); } catch { }
                // Same as the debug window: the OS font reads better than the game's display face.
            }
            catch (Exception e) { SapphireLog.Log("[prism] settings window build FAILED: " + e); }
        }

        /* A PrismLib.UI from before Facet (0.3.12, or an older copy another mod loaded first)
           searches by plain substring unless handed PrismLib's matcher; one standing on Facet
           searches better on its own (both languages, Korean initials), and a matcher would
           override that. Asked once, of whichever PrismLib.UI loaded. */
        private static bool? _uiOnFacet;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool UiOnFacet()
        {
            if (_uiOnFacet == null)
            {
                try
                {
                    _uiOnFacet = Array.Exists(typeof(SettingsPanel).Assembly.GetReferencedAssemblies(),
                                              a => a.Name.StartsWith("Facet.", StringComparison.Ordinal));
                }
                catch { _uiOnFacet = true; }
            }
            return _uiOnFacet.Value;
        }

#pragma warning disable CS0618 // PrismLib.Search: obsolete beside Facet, still what a pre-Facet PrismLib.UI needs
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UseSharedMatcher(SettingsPanel p)
            => p.Matcher = (r, q) => PrismLib.Search.ScoreAny(q, r.Label, r.Group, r.Page, r.Owner) != PrismLib.Search.NoMatch;
#pragma warning restore CS0618

        /* PrismLib.SettingEntry -> the panel's own row type. The conversion is the price of
           PrismLib.UI not referencing PrismLib.dll, and it is worth paying: the UI half ships with
           the mod and has to work when the other one never installed. */
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IEnumerable<SettingRow> SettingRows() => PrismLib.Bootstrap.PrismSettingRows.Rows();

        private static void BuildDebug()
        {
            try
            {
                if (_debug != null) return;
                WireWindowStore();
                UI.Theme.PushTokens();   // of this mod's palette only the accent reaches a Prism window; the suite skin dresses the rest
                PrismLib.UI.Toolkit.Ui.Log = m => SapphireLog.Log("[prism] " + m);
                _debug = Wearing(() => new DebugPanel("Prism · Debug", DebugTabs));
                if (Available) UseSharedMatcher(_debug);
                /* No SetFont: a mod's TMP asset is built from the GAME's display font, which is
                   the wrong face for a wall of log text and was unreadable at size. Surface's own
                   OS font is the readable default, and the log list uses a monospace. */
            }
            catch (Exception e) { SapphireLog.Log("[prism] debug window build FAILED: " + e); }
        }


        /* Ownership is settled ONCE, at registration, not on the first keypress.

           Both mods used to poll the chord and the loser would ask the winner to toggle — in the
           same frame the winner had already toggled it, so the window opened and shut again and the
           hotkey looked dead while the settings button worked. Now only the owner watches the
           keyboard; everyone else routes through RequestToggle, which is a single call. */
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TakeDebugClaim(PrismLib.ModHandle me)
        {
            try
            {
                if (me == null) return;
                _debugClaim = me.ClaimState(PrismLib.StateKey.DebugPanel, "shared debug window");
                if (_debugClaim == null) return;
                _ownsDebug = true;
                PrismLib.Diagnostics.ToggleRequested += ToggleDebug;   // answer everyone else
            }
            catch { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RequestToggle() => PrismLib.Diagnostics.RequestToggle();

        /* The filter uses PrismLib's matcher when it is there, so typing "efbpm" finds
           "Effective BPM" in the debug window exactly as it does in a settings search. Injected
           rather than referenced, because PrismLib.UI must not depend on PrismLib.dll — the UI half
           ships with the mod and has to work when the other one never installed. */
        /* Built inside this mod's scheme (UI.Theme.PrismTheme: the suite skin plus this mod's accent), so
           the window keeps its accent while another mod's are open. Theme is newer than PrismLib.UI 0.3.10: with an older copy loaded the
           panel is still built, in Tokens. */
        private static T Wearing<T>(Func<T> build)
        {
            IDisposable scope = null;
            try { scope = UseOwnTheme(); } catch { }
            try { return build(); }
            finally { if (scope != null) scope.Dispose(); }
        }

        // Prism windows in Sapphire's language, its own labels from its own table.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UseWords()
        {
            PrismLib.UI.Toolkit.Words.Language = () => Loc.Korean ? "ko" : "en";
            PrismLib.UI.Toolkit.Words.AddTranslator(s => Loc.T(s));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IDisposable UseOwnTheme()
            => PrismLib.UI.Toolkit.Theme.Use(UI.Theme.PrismTheme as PrismLib.UI.Toolkit.Theme);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UseSharedMatcher(DebugPanel p)
            => p.Matcher = (line, query) => PrismLib.Search.Matches(line, query);



        private static IEnumerable<DebugTab> DebugTabs()
        {
            var tabs = new List<DebugTab>();
            if (Available) AddPrismTabs(tabs);
            // Standalone: nothing registered anywhere because PrismLib never installed. Show ours.
            if (tabs.Count == 0)
                tabs.Add(new DebugTab { Name = "Sapphire · log", Lines = () => SapphireLog.ReadTail().Split('\n') });
            return tabs;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddPrismTabs(List<DebugTab> tabs)
        {
            foreach (var log in PrismLib.Diagnostics.Logs)
            {
                var src = log;
                tabs.Add(new DebugTab { Name = src.Owner + " · " + src.Name, Lines = src.Tail });
            }
            foreach (var group in PrismLib.Diagnostics.Fields)
            {
                var g = group;
                tabs.Add(new DebugTab { Name = g.Owner + " · " + g.Name, Lines = () => Pairs(g.Read()) });
            }
            tabs.Add(new DebugTab { Name = "Prism", Lines = PrismState });
        }

        private static IEnumerable<string> Pairs(IEnumerable<KeyValuePair<string, string>> src)
        {
            foreach (var kv in src) yield return kv.Key + " = " + kv.Value;
        }

        /// Who is loaded, who owns what, and which hotkeys collide — the answer to "autoplay is
        /// broken" that used to take three log files to guess at.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IEnumerable<string> PrismState()
        {
            var outp = new List<string>();
            try
            {
                outp.Add("PrismLib " + PrismLib.Prism.Version);
                foreach (var id in PrismLib.Prism.LoadedMods)
                {
                    Version v;
                    PrismLib.Prism.IsLoaded(id, out v);
                    outp.Add("  mod  " + id + " " + v);
                }
                outp.Add("");
                outp.Add("— state claims —");
                foreach (var kv in PrismLib.Claims.Held) outp.Add("  " + kv.Key + "  ->  " + kv.Value);
                outp.Add("");
                outp.Add("— key conflicts —");
                bool any = false;
                foreach (var c in PrismLib.Keys.Conflicts()) { outp.Add("  " + c.Key + "  vs  " + c.Value); any = true; }
                if (!any) outp.Add("  (none)");
                outp.Add("");
                outp.Add("— registered keys —");
                foreach (var k in PrismLib.Keys.All) outp.Add("  " + k);
            }
            catch (Exception e) { outp.Add("(unavailable: " + e.Message + ")"); }
            return outp;
        }

        private static IEnumerable<KeyValuePair<string, string>> EditorFields()
        {
            var outp = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (k, v) => outp.Add(new KeyValuePair<string, string>(k, v));
            try
            {
                add("Sapphire", MainClass.ModVersion ?? "?");
                add("editor suite", MainClass.EditorSuiteOn ? "on" : "off");
                var ed = scnEditor.instance;
                add("editor", ed != null ? "open" : "not open");
                if (ed != null)
                {
                    add("play mode", ed.playMode ? "playing" : "editing");
                    add("selected tiles", (ed.selectedFloors != null ? ed.selectedFloors.Count : 0).ToString());
                }
                add("scene", UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
                add("autoplay", RDC.auto ? "on" : "off");
            }
            catch (Exception e) { add("(read failed)", e.Message); }
            return outp;
        }

        /* An update finished installing: offer to restart. RestartPrompt is new in PrismLib.UI
           0.3.10 and another mod's older copy may be the one loaded this session, so it sits behind
           its own NoInlining call and a catch. The remembered choice is PrismLib's Config key, read
           through Config directly so a 0.3.9 PrismLib.dll serves it too. */
        internal static void PromptRestart(string mod)
        {
            try { if (Available) PromptRestartRemembered(mod); else PromptRestartUi(mod, null, null); }
            catch (Exception e) { SapphireLog.Log("[prism] restart prompt unavailable: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PromptRestartRemembered(string mod) => PromptRestartUi(mod,
            () => { int v; return int.TryParse(PrismLib.Config.Get(PrismLib.Prism.RestartKey), out v) ? v : 0; },
            v => PrismLib.Config.Set(PrismLib.Prism.RestartKey, v.ToString()));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PromptRestartUi(string mod, Func<int> read, Action<int> write)
            => RestartPrompt.Request(mod, read, write);

        // ── the menu ─────────────────────────────────────────────────────────

        /* SapphireMenu stands on PrismLib.UI's suite shell, which an older copy loaded first by
           another mod does not have. Only the NoInlining methods name it; when one throws there is
           no menu for the rest of the session, and Alt+E says why. */
        private static bool _menuUp, _noMenu;

        internal static void ToggleMenu()
        {
            if (_noMenu) { UI.UpdateToast.MenuNotice++; return; }
            try
            {
                WireWindowStore();
                _menuUp = true;
                MenuToggle();
            }
            catch (Exception e)
            {
                _menuUp = false;
                _noMenu = true;
                UI.UpdateToast.MenuNotice++;
                SapphireLog.Log("[menu] could not open: " + e);
            }
        }

        internal static bool MenuCapturing { get { return _menuUp && MenuCapturingNow(); } }

        internal static void TickMenu() { if (_menuUp) MenuTick(); }

        [MethodImpl(MethodImplOptions.NoInlining)] private static void MenuToggle() => UI.Menu.SapphireMenu.Toggle();
        [MethodImpl(MethodImplOptions.NoInlining)] private static void MenuTick() => UI.Menu.SapphireMenu.Tick();
        [MethodImpl(MethodImplOptions.NoInlining)] private static void MenuDispose() => UI.Menu.SapphireMenu.Dispose();
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool MenuCapturingNow() => UI.Menu.KeyInput.Active;

        /* Callable with PrismLib absent, so it mentions no PrismLib type: the debug window is a
           PrismLib.UI object that exists either way, and everything else is behind Available in a
           method that is only ever JITted when the library is there. */
        internal static void Shutdown()
        {
            if (_menuUp) { _menuUp = false; try { MenuDispose(); } catch { } }
            if (_debug != null) { _debug.Dispose(); _debug = null; }
            if (_settings != null) { _settings.Dispose(); _settings = null; }
            PrismLib.Bootstrap.PrismSettingRows.Cancel();
            if (!Available) return;
            Available = false;
            ReleasePrism();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReleasePrism()
        {
            try
            {
                _hud = null; _debugClaim = null; _ownsDebug = false;
                PrismLib.Claims.ReleaseAll("Sapphire");
                PrismLib.Keys.Unregister("Sapphire");
                PrismLib.Settings.Unregister("Sapphire");
                PrismLib.Diagnostics.ToggleRequested -= ToggleDebug;
                PrismLib.Diagnostics.Unregister("Sapphire");
            }
            catch { }
        }
    }
}
