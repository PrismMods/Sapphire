using System;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UIElements;
using C = Facet.Controls;

namespace Sapphire.UI.Menu
{
    /* The menu's pages, one method each. Every label is a Loc key. A key lives on the Keybinds
       page, everything else with its feature. */
    internal static class Pages
    {
        private static Settings S => MainClass.Settings;

        internal static void Build(VisualElement p, string key)
        {
            switch (key)
            {
                case "features": Features(p); break;
                case "keybinds": Binds(p); break;
                case "updates": Updates(p); break;
                case "misc": Misc(p); break;
            }
        }

        // ── rows ─────────────────────────────────────────────────────────

        private static Facet.Bind<T> Bind<T>(Func<T> get, Action<T> set)
            => Facet.Bind.To(get, v => { set(v); UICore.OnSettingsChanged?.Invoke(); });

        private static void Toggle(VisualElement p, string label, Func<bool> get, Action<bool> set, string help = null)
            => C.Toggle(p, label, Bind(get, set), o => o.Help = help);

        // As in Celestine, a switch with settings under it stands before its label; a plain one stays at the row's end.
        private static VisualElement Group(VisualElement p, string label, Func<bool> get, Action<bool> set)
        {
            var body = C.ToggleGroup(p, label, Bind(get, set), out var c);
            var s = c.Root.Q("control") ?? c.Input;
            c.Root.Insert(0, s);
            s.style.marginRight = 10f;
            return body;
        }

        private static VisualElement Page(VisualElement p, string title, string description = null)
        {
            PrismLib.UI.Toolkit.Suite.AlignHeader(C.PageHeader(p, title, null, o => o.Description = description).Root);
            return p;
        }

        // Lined up with the text of a card's rows.
        private static Label Note(VisualElement p, string text)
        {
            var t = Facet.Ui.Muted(p, text);
            t.style.whiteSpace = WhiteSpace.Normal;
            t.style.paddingLeft = t.style.paddingRight = Facet.Theme.For(p).Sizes.Pad;
            t.style.marginTop = t.style.marginBottom = 4f;
            return t;
        }

        // ── features ─────────────────────────────────────────────────────

        private sealed class Feature
        {
            internal string Label, Help;
            internal Facet.Bind<bool> On;
        }

        private static Feature F(string label, Func<bool> get, Action<bool> set, string help = null)
            => new Feature { Label = label, On = Bind(get, set), Help = help };

        // The game's own editor preferences; Sapphire keeps no copy of them.
        private static Feature GamePref(string label, Func<bool> get, Action<bool> set, string help = null)
            => new Feature { Label = label, Help = help, On = Facet.Bind.To(get, v =>
            {
                try { set(v); Persistence.Save(false); }
                catch (Exception ex) { SapphireLog.Log("Features: game setting failed: " + ex.Message); }
            }) };

        private static readonly (string Title, Feature[] Items)[] Groups =
        {
            ("Panels", new[]
            {
                F("Event timeline", () => S.FeatTimeline, v => S.FeatTimeline = v),
                F("Song waveform", () => S.EditorWaveform, v => S.EditorWaveform = v),
                F("Event panels", () => S.FeatEventPanels, v => S.FeatEventPanels = v),
                F("Pin event presets", () => S.EventPresetsFloating, v => S.EventPresetsFloating = v),
                F("File menu bar", () => S.FeatFileBar, v => S.FeatFileBar = v),
                F("Key hints", () => S.EditorKeyHints, v => S.EditorKeyHints = v),
            }),
            ("Tools", new[]
            {
                F("Sapphire tools", () => S.FeatToolsSapphire, v => S.FeatToolsSapphire = v),
                F("MSM & MH tools", () => S.FeatToolsMods, v => S.FeatToolsMods = v),
                F("Tempo map", () => S.FeatTempoMap, v => S.FeatTempoMap = v),
                F("Experimental tools", () => S.FeatExperimental, v => S.FeatExperimental = v),
            }),
            ("Tiles", new[]
            {
                F("Effective BPM", () => S.EditorEffectiveBpm, v => S.EditorEffectiveBpm = v),
                F("Angle to next beat", () => S.EditorBeatGap, v => S.EditorBeatGap = v),
                F("Angle pad as angle input", () => S.EditorPadAngleInput, v => S.EditorPadAngleInput = v),
                F("Fixed-size angle input", () => S.EditorPadAngleFixedSize, v => S.EditorPadAngleFixedSize = v),
                F("Flip moves tile-position events too", () => S.FlipMovesPositionEvents, v => S.FlipMovesPositionEvents = v),
            }),
            /* Edit mode and Play mode are switched from the mode chip above the timeline; a second
               switch here only let the two disagree. */
            ("Modes", new[]
            {
                F("Quick chart", () => S.FeatQuickChart, v => S.FeatQuickChart = v,
                    "A charting mode turned on with the Q button on the editor toolbar. While it is on, the event timeline is hidden to clear the screen and its shortcuts, listed on the Keybinds page, become active."),
                F("Autoplay in edit mode", () => S.EditorModeAutoplay, v => S.EditorModeAutoplay = v,
                    "Turns autoplay on when you start a play-test from edit mode. Off means you play it yourself."),
                F("No-fail in play mode", () => S.PlayModeNoFail, v => S.PlayModeNoFail = v,
                    "Off lets failure apply for real. Useful when you want to feel your misses as you check."),
            }),
            ("Autoplay pause", new[]
            {
                GamePref("Enable autoplay pause", () => !Persistence.disableLevelEditorPause, v => Persistence.disableLevelEditorPause = !v,
                    "Pauses and resumes autoplay while you play-test in the editor. Its key is on the Keybinds page."),
                GamePref("Hide editor UI during autoplay", () => Persistence.hideEditorUIDuringAutoplay, v => Persistence.hideEditorUIDuringAutoplay = v),
                GamePref("Hide game UI during autoplay", () => Persistence.hideGameplayUIDuringAutoplay, v => Persistence.hideGameplayUIDuringAutoplay = v),
            }),
        };

        // Filled while on, so a glance shows what is running.
        private static readonly Facet.Look FeatureTile = new Facet.Look
        {
            Bg = Facet.Role.RowHover, Text = Facet.Role.TextMuted, HoverBg = Facet.Role.RowAlt, HoverText = Facet.Role.Text,
            SelectedBg = Facet.Role.Accent, SelectedText = Facet.Role.Text, FocusBorder = Facet.Role.Focus,
        };

        private static int _shown;   // 0 all, 1 on, 2 off

        private static bool Listed(Feature f) => _shown == 0 || f.On.Get() == (_shown == 1);

        private static void Features(VisualElement p)
        {
            var all = Groups.SelectMany(g => g.Items).ToArray();
            var head = C.PageHeader(p, "Features", null, o =>
            {
                o.DescriptionText = () => string.Format(Loc.T("{0} of {1} on"), all.Count(f => f.On.Get()), all.Length);
                o.Tooltip = "Turns whole groups of features on and off. The master switch at the top right of the editor controls all of them together; here you choose which groups it switches.";
            });
            PrismLib.UI.Toolkit.Suite.AlignHeader(head.Root);
            C.Chips(head.Root, Facet.Bind.To(() => _shown, v => _shown = v), new[] { 0, 1, 2 }, v => v == 0 ? "All" : v == 1 ? "On" : "Off").Root.style.flexShrink = 0f;

            foreach (var g in Groups)
            {
                var items = g.Items;
                var c = C.Card(p, g.Title, o =>
                {
                    o.NoteText = () => items.Count(f => f.On.Get()) + " / " + items.Length;
                    o.VisibleWhen = () => items.Any(Listed);
                });
                if (g.Title == "Autoplay pause")
                    Note(c, "These are the game's own editor settings; changing them here changes them in the game's settings too.");
                var grid = C.Tiles(c, o => o.Columns = 3);
                Facet.Theme.Set(grid, SapphireMenu.Tiles());
                // Facet sizes tiles from the gap as written; at some screen sizes the gap is drawn a little wider, and the last column would wrap.
                Facet.Events.On<GeometryChangedEvent>(grid, e =>
                {
                    float w = Mathf.Floor((grid.contentRect.width - 1f) / 3f - grid[0].resolvedStyle.marginRight);
                    if (w > 0f) foreach (var t in grid.Children()) t.style.width = w;
                });
                foreach (var f in items)
                {
                    var feature = f;
                    var tile = C.Tile(grid, f.Label, f.On, o =>
                    {
                        o.Switch = false;
                        o.Tooltip = feature.Help;
                        o.VisibleWhen = () => Listed(feature);
                    });
                    Facet.Paint.Look(tile.Root, FeatureTile);
                }
            }
        }

        // ── keybinds ─────────────────────────────────────────────────────

        private static void Binds(VisualElement p)
        {
            Page(p, "Keybinds");
            Note(C.Card(p, null), "Click a key to rebind it. The Shift and Alt state at the moment you press is saved with it, so Shift+G binds Shift+G and a plain G binds G. The game editor registers 17 tile-placement keys (a b c d e h j m n q s t v w x y z) with and without Shift, so those letters clash even with Shift held — Alt+letter is free except Alt+A, Alt+B, Alt+F and Alt+N. The defaults use only keys that do not clash.");

            // The table lists a late addition apart from its group, so the groups are gathered here.
            var seen = new System.Collections.Generic.HashSet<string>();
            foreach (var head in Keybinds.All)
            {
                if (!seen.Add(head.Group)) continue;
                var c = C.Card(p, head.Group);
                foreach (var d in Keybinds.All)
                    if (d.Group == head.Group) BindRow(c, d);
            }

            var pause = C.Card(p, "Autoplay pause");
            C.Key(pause, "Pause key", Bind(() => KeyInput.Write(S.AutoplayPauseKey, false, false),
                v => { if (KeyInput.Parse(v, out var k, out _, out _)) S.AutoplayPauseKey = k; }), o => Listen(o, false));

            var bar = C.Card(p, "Toolbar");
            Toggle(bar, "Remove toolbar shortcuts", () => S.RemoveToolbarShortcuts, v => S.RemoveToolbarShortcuts = v,
                "With nothing selected, digits 1-0 no longer switch the active toolbar tool, so a stray keypress mid-chart cannot swap tools under you. With a tile selected they still pick dock events.");

            // Not rebindable, and listed so the map is complete.
            var f = C.Card(p, "Fixed keys");
            Fixed(f, "Sapphire settings", "Ctrl+E");
            Fixed(f, "Close panel / disarm tool", "ESC");
            Fixed(C.When(f, () => !S.RemoveToolbarShortcuts), "Select tool", "1-0");
            Fixed(f, "pick dock event", "1-0");
            Fixed(f, "Previous / next event group", "[ / ]");
            Fixed(f, "Hold: free-angle aim", "Alt");
            Fixed(f, "Pan camera", "WASD");

            var last = C.Card(p, null);
            C.Action(last, "Show learned key hints again", "Show", EditorKeyHints.ResetLearned);
            C.DangerButton(last, "Reset all keybinds", () =>
            {
                Keybinds.ResetAll();
                S.AutoplayPauseKey = KeyCode.Space;
                UICore.OnSettingsChanged?.Invoke();
            });
        }

        private static void BindRow(VisualElement p, Keybinds.Def d)
        {
            C.Key(p, d.Label, Bind(() => KeyInput.Write(Keybinds.Key(d.Id), Keybinds.Shift(d.Id), Keybinds.Alt(d.Id)), v =>
            {
                if (string.IsNullOrEmpty(v)) Keybinds.Set(d.Id, KeyCode.None, false);   // undoing a first bind
                else if (KeyInput.Parse(v, out var k, out bool shift, out bool alt)) Keybinds.Set(d.Id, k, shift, alt);
            }), o => Listen(o, true));
            C.Live(p, () => Keybinds.ConflictLabel(d.Id), box =>
            {
                string other = Keybinds.ConflictLabel(d.Id);
                if (other != null) Facet.Paint.Fg(Note(box, Loc.T("also") + " " + other), Facet.Role.Danger);
            });
        }

        private static void Listen(Facet.KeyOptions o, bool chord)
        {
            o.Chord = chord;
            o.Prompt = true;
            o.Capture = got => KeyInput.Start(chord, got);
            o.CancelCapture = KeyInput.Stop;
        }

        private static void Fixed(VisualElement p, string label, string keys) => C.Info(p, label, () => keys);

        // ── updates ──────────────────────────────────────────────────────

        private static bool _checked;

        private static void Updates(VisualElement p)
        {
            if (!_checked) { _checked = true; SelfCheck(); }
            Page(p, "Updates");
            Note(C.Card(p, null), "Sapphire checks GitHub releases once per session and shows a toast when a newer build is available. Clicking it downloads and installs the build over this copy; the new version takes effect after the game restarts. Downloads are verified against the checksum GitHub publishes.");

            var c = C.Card(p, null);
            C.Info(c, "Installed", () => "v" + MainClass.ModVersion);
            C.Info(c, "Latest", Latest);
            C.Action(C.When(c, () => !UpdateService.Busy && UpdateService.Status != UpdateStatus.Available),
                     "Check for updates", "Check now", () => UpdateService.Check(true));

            // UpdateService works on another thread and raises nothing, so the page polls what it says.
            C.Live(p, () => UpdateService.Status + "|" + UpdateService.Available?.Tag + "|" + S.SkippedUpdateTag, Release);

            c = C.Card(p, "Behaviour");
            Toggle(c, "Check for updates automatically", () => S.AutoCheckUpdates, v => S.AutoCheckUpdates = v);
            Toggle(c, "Include pre-release builds", () => S.UpdateIncludePrerelease, v => S.UpdateIncludePrerelease = v);
        }

        private static string Latest()
        {
            switch (UpdateService.Status)
            {
                case UpdateStatus.Available: return UpdateService.Available?.Tag ?? "?";
                case UpdateStatus.UpToDate: return Loc.T("Up to date");
                case UpdateStatus.Checking: return Loc.T("Checking…");
                case UpdateStatus.Installing:
                    float p = UpdateService.Progress;
                    return Loc.T("Downloading…") + (p >= 0f ? " " + Mathf.RoundToInt(p * 100f) + "%" : "");
                case UpdateStatus.Installed: return Loc.T("Installed — restart the game to apply");
                case UpdateStatus.Failed: return Loc.T("Failed") + ": " + UpdateService.Message;
                default: return Loc.T("Not checked yet");
            }
        }

        private static void Release(VisualElement p)
        {
            var info = UpdateService.Available;
            if (UpdateService.Status == UpdateStatus.Available && info != null)
            {
                var c = C.Card(p, null);
                string title = string.IsNullOrEmpty(info.Name) ? info.Tag : info.Tag + " — " + info.Name;
                C.Action(c, title, "Install", UpdateService.Install);
                C.Action(c, "Skip this version", "Skip", UpdateService.Skip);
                if (!string.IsNullOrEmpty(info.PageUrl))
                    C.Action(c, "Open release page", "Open", () => Application.OpenURL(info.PageUrl));
                if (!string.IsNullOrEmpty(info.Notes))
                {
                    // Set past the host's Translate, which joins lines.
                    var notes = Note(C.Card(p, "Release notes"), "");
                    notes.style.whiteSpace = WhiteSpace.PreWrap;
                    notes.text = MarkdownLite(info.Notes);
                }
            }
            if (!string.IsNullOrEmpty(S.SkippedUpdateTag))
                C.Action(C.Card(p, null), Loc.T("Skipped version") + ": " + S.SkippedUpdateTag, "Un-skip", UpdateService.ClearSkip);
        }

        /* GitHub release bodies are markdown; a label speaks rich text. This is the subset our own
           CHANGELOG uses: headings and bold become <b>, list markers become bullets, links keep
           their text, code spans lose their ticks. Anything else passes through as plain text. */
        internal static string MarkdownLite(string md)
        {
            if (string.IsNullOrEmpty(md)) return "";
            string t = md.Replace("\r\n", "\n");
            t = Regex.Replace(t, @"^#{1,6}[ \t]*(.+?)[ \t]*#*[ \t]*$", "<b>$1</b>", RegexOptions.Multiline);
            t = Regex.Replace(t, @"\*\*(.+?)\*\*", "<b>$1</b>");
            t = Regex.Replace(t, @"^[ \t]*[-*+][ \t]+", "• ", RegexOptions.Multiline);
            t = Regex.Replace(t, @"\[([^\]]+)\]\([^)]*\)", "$1");
            t = t.Replace("`", "");
            t = Regex.Replace(t, @"\n{3,}", "\n\n");
            return t.Trim();
        }

        internal static bool SelfCheck()
        {
            bool ok = MarkdownLite("## Title\n\n- **Bold** item\n* [link](http://x) `code`\n\n\n\nend")
                      == "<b>Title</b>\n\n• <b>Bold</b> item\n• link code\n\nend"
                   && MarkdownLite("") == "" && MarkdownLite(null) == ""
                   && KeyInput.Parse("Ctrl+Shift+Alt+G", out var k, out bool sh, out bool al) && k == KeyCode.G && sh && al
                   && KeyInput.Write(k, sh, al) == "Shift+Alt+G" && !KeyInput.Parse("", out _, out _, out _)
                   && KeyInput.Write(KeyCode.LeftBracket, true, false) == "Shift+[" && KeyInput.Parse("Shift+[", out k, out _, out _) && k == KeyCode.LeftBracket;
            SapphireLog.Log("Menu.SelfCheck: " + (ok ? "PASS" : "FAIL"));
            return ok;
        }

        // ── misc ─────────────────────────────────────────────────────────

        private static readonly string[] Languages = { "Auto (follow game)", "English", "한국어" };

        private static void Misc(VisualElement p)
        {
            Page(p, "Misc");
            var c = C.Card(p, "General");
            C.Choice(c, "Language", Bind(() => Mathf.Clamp(S.UiLanguage, 0, 2), v => S.UiLanguage = v), o =>
            {
                o.Items = Languages;
                o.Help = "Language for the Sapphire editor UI and help. Auto follows the game's setting.";
            });
            Toggle(c, "Invert scroll direction", () => S.InvertScroll, v => S.InvertScroll = v);
            Toggle(c, "Exclude tile selection from undo history", () => S.UndoSkipSelection, v => S.UndoSkipSelection = v,
                "Selecting tiles no longer adds undo steps: Ctrl+Z goes straight back to the last edit, and selecting does not clear redo. Undoing an edit still brings back the selection it was made with.");
            Toggle(c, "Keep panel layout after restart", () => S.PersistPanelLayout, v => { S.PersistPanelLayout = v; PanelLayout.OnOptionChanged(); },
                "Which panels are open, and where, is kept for the rest of the session. With this on it is restored after the game restarts too; with it off it resets on each launch.");

            c = C.Card(p, "Appearance");
            C.Slider(c, "UI scale", Bind(() => S.UiScale, v => { S.UiScale = Mathf.Clamp(v, 0.5f, 2f); SapphireMenu.Look(); }),
                o => { o.Min = 0.5f; o.Max = 2f; o.Format = "0.00"; o.Step = 0.05f; });
            C.Colour(c, "Accent colour", Bind(() => new Color(S.UiAccentR, S.UiAccentG, S.UiAccentB),
                v => { UICore.ApplyAccent(v); SapphireMenu.Dress(); }));
            var anim = Group(c, "Panel animations", () => S.UiAnimations, v => S.UiAnimations = v);
            Note(anim, "Panels fade briefly and grow slightly as they open and close. Off makes them appear and disappear instantly.");
            C.Slider(anim, "Animation duration (s)", Bind(() => S.UiAnimSeconds, v => S.UiAnimSeconds = v),
                o => { o.Min = 0f; o.Max = UiAnim.MaxSec; o.Format = "0.00"; o.Step = 0.01f; });

            c = C.Card(p, "Developer");
            Toggle(c, "Debug mode", () => S.DebugMode, v => S.DebugMode = v,
                "Shows [dbg] lines in the log viewer. Only needed when reporting a problem.");
        }
    }
}
