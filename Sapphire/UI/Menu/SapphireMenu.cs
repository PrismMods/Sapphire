using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using PrismLib.UI.Toolkit;
using UnityEngine;
using UnityEngine.UIElements;

namespace Sapphire.UI.Menu
{
    /* Sapphire's settings on PrismLib's suite shell, opened with Alt+E. Only PrismBridge's
       NoInlining doors reach this class, because the shell is newer than some PrismLib.UI copies
       another mod may have loaded first. */
    internal static class SapphireMenu
    {
        private static SuiteShell _shell;
        private static bool _korean;

        internal static SuiteShell Shell
        {
            get
            {
                if (_shell != null) return _shell;
                _shell = new SuiteShell(new Adapter());
                _shell.Hidden += MainClass.SaveSettings;   // UMM saves only from its own window and on quit
                _korean = Loc.Korean;
                Dress();
                return _shell;
            }
        }

        internal static bool Visible => _shell != null && _shell.Visible;

        internal static void Toggle() { if (Visible) _shell.Hide(); else Open(); }

        internal static void Open(string page = null) { Dress(); Shell.Open(page); }

        internal static void Tick()
        {
            if (_shell == null) return;
            KeyInput.Tick();
            // The language also changes from the game's settings and from the Prism menu.
            if (Loc.Korean != _korean)
            {
                _korean = !_korean;
                _shell.Adapter.Host.RelabelSurfaces();
                _shell.Nav?.Refresh();
            }
            _shell.Tick();
        }

        internal static void Dispose()
        {
            KeyInput.Stop();
            if (_shell != null) { _shell.Dispose(); _shell = null; }
        }

        internal static void Dress()
        {
            if (_shell != null && _shell.Adapter.Host.Theme[Facet.Role.Accent] != Theme.Accent)
                Suite.SetAccent(_shell.Adapter.Host.Theme, Theme.Accent);
            if (_tiles != null) MuteTiles();
        }

        private static Facet.Theme _tiles;

        /// The menu's look with the accent sunk into the grey: a page of filled tiles in the full accent glares.
        internal static Facet.Theme Tiles()
        {
            if (_tiles == null) { _tiles = Suite.Wear(new Facet.Theme()); MuteTiles(); }
            return _tiles;
        }

        private static void MuteTiles()
        {
            var c = Color.Lerp(_tiles[Facet.Role.RowHover], Theme.Accent, 0.4f);
            if (_tiles[Facet.Role.Accent] != c) Suite.SetAccent(_tiles, c);
        }

        // Suite.SansFonts is newer than the shell: without it the menu keeps Facet's own faces.
        private static string[][] Fonts() { try { return SuiteFonts(); } catch { return null; } }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string[][] SuiteFonts() => Suite.SansFonts();

        private sealed class Adapter : SuiteAdapter
        {
            private static Settings S => MainClass.Settings;

            // Send in the page buttons' sunk accent, not the full one beside them.
            public override Facet.Theme ReportTheme { get { return Tiles(); } }
            // And the slider bars: a page of them in the full accent glares as the tiles would.
            public override Facet.Theme BarTheme { get { return Tiles(); } }

            // Made once for the process: Host.Named keeps the first host of a name.
            private static readonly Facet.Host _host = Facet.Host.Create("Sapphire", o =>
            {
                o.Log = m => SapphireLog.Log("[menu] " + m);
                // Korean help was broken into lines by hand for the old panel; this menu wraps it.
                o.Translate = s => Loc.T(s).Replace('\n', ' ');
                o.Language = () => Loc.Korean ? "ko" : "en";
                /* Where a window was dragged lasts the run (Facet keeps it in memory), not past it: each
                   game start opens the menu centred. Here, not in the store: whichever mod wired
                   Window.Read last serves every mod's windows. */
                o.Read = k => Window.Read != null && !Geometry(k) ? Window.Read("sapphire." + k) : null;
                o.Write = (k, v) => { if (Window.Write != null && !Geometry(k)) Window.Write("sapphire." + k, v); };
                o.SansFonts = Fonts();
                o.LabelIds = true;
            });

            private static bool Geometry(string k) => k.StartsWith("window.", StringComparison.Ordinal);

            private List<SuiteCategory> _categories;
            private Background? _crystal;

            private static Texture2D LoadLogo(string name)
            {
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = name, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Trilinear };
                using (var s = typeof(SapphireMenu).Assembly.GetManifestResourceStream(name))
                using (var m = new System.IO.MemoryStream())
                {
                    s.CopyTo(m);
                    PanelKit.LoadImage.Invoke(null, new object[] { t, m.ToArray(), true });
                }
                return t;
            }

            public override Facet.Host Host => _host;
            public override string WindowId => "sapphire.settings";
            public override string Title => "Sapphire";
            public override Background? HeaderLogo => _crystal ?? (_crystal = Background.FromTexture2D(LoadLogo("Sapphire.Crystal.png")));
            public override string Version => "v" + MainClass.ModVersion;
            public override bool SidebarButton => false;
            public override string HomePage => "features";
            public override float Scale => Suite.FullSize * Mathf.Clamp(S.UiScale, 0.5f, 2f);
            public override bool KeepEscape => KeyInput.Active;
            public override bool BlockRows => true;
            // The same switch as the one in the editor's top right corner.
            public override Facet.Bind<bool> Master => Facet.Bind.To(() => S.EditorSuiteOn, v => S.EditorSuiteOn = v);
            public override string MasterLabel => "Editor features";
            public override string HotkeyText => PrismBridge.MenuKey.Shown;

            public override IList<SuiteCategory> Categories() => _categories ?? (_categories = new List<SuiteCategory>
            {
                Cat("features", "Features", 0, Icons.Features),
                Cat("keybinds", "Keybinds", 0, Icons.Keys),
                Cat("appearance", "Appearance", 0, Icons.Appearance),
                Cat("updates", "Updates", 1, Icons.Updates),
                Cat("misc", "Misc", 1, Icons.Misc),
            });

            private static SuiteCategory Cat(string key, string label, int group, Texture2D icon)
            {
                var pages = new List<SuitePage> { new SuitePage { Key = key, Label = label } };
                return new SuiteCategory
                {
                    Key = key, Label = label, Group = group, Pages = () => pages,
                    Icon = Background.FromTexture2D(icon),
                };
            }

            public override void BuildPage(VisualElement panel, SuitePage page) => Pages.Build(panel, page.Key);
        }
    }

    /* The key a Keybinds row waits for. Polled rather than read from a UI event: the panel would
       take Tab and the arrows as navigation. */
    internal static class KeyInput
    {
        private static Action<string> _got;
        private static bool _chord;
        private static int _ended = -1;

        // Still true on the frame the key arrives, so the key that was bound opens nothing.
        internal static bool Active => _got != null || _ended == Time.frameCount;

        internal static void Start(bool chord, Action<string> got) { _got = got; _chord = chord; }
        internal static void Stop() { _got = null; }

        internal static void Tick()
        {
            if (_got == null) return;
            string name = Facet.Input.ReadChord(PrismBridge.KeyDown, PrismBridge.KeyHeld, _chord);
            // A modifier pressed and released alone is no bind.
            if (name == null || (Parse(name, out var key, out _, out _) && Keybinds.IsModifier(key))) return;
            var got = _got;
            _got = null;
            _ended = Time.frameCount;
            got(name);
        }

        // Keys a player knows by their mark, not by Unity's name for them.
        private static readonly KeyCode[] Marked = { KeyCode.LeftBracket, KeyCode.RightBracket, KeyCode.Comma, KeyCode.Period, KeyCode.Slash,
            KeyCode.Backslash, KeyCode.Semicolon, KeyCode.Quote, KeyCode.Minus, KeyCode.Equals, KeyCode.BackQuote };
        private const string Marks = "[],./\\;'-=`";

        internal static string Write(KeyCode key, bool shift, bool alt)
        {
            if (key == KeyCode.None) return "";
            int i = Array.IndexOf(Marked, key);
            return (shift ? "Shift+" : "") + (alt ? "Alt+" : "") + (i >= 0 ? Marks[i].ToString() : key.ToString());
        }

        /// Sapphire's binds know Shift and Alt only, so a held Ctrl is dropped, as it always was.
        internal static bool Parse(string chord, out KeyCode key, out bool shift, out bool alt)
        {
            var parts = (chord ?? "").Split('+');
            shift = Array.IndexOf(parts, "Shift") >= 0;
            alt = Array.IndexOf(parts, "Alt") >= 0;
            string name = parts[parts.Length - 1];
            int i = name.Length == 1 ? Marks.IndexOf(name[0]) : -1;
            if (i >= 0) { key = Marked[i]; return true; }
            return Enum.TryParse(name, out key);
        }
    }
}
