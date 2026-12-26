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
                case "appearance":
                    Appearance.Build(p,
                        card => Appearance.MenuScale(card, "UI scale", Bind(() => S.UiScale, v => S.UiScale = Mathf.Clamp(v, .5f, 2f)), .5f, 2f, SapphireMenu.Shell.ApplyLook),
                        Bind(() => S.OverlayScale, v => { Theme.Overlays.SetScale(v); S.OverlayScale = Theme.Overlays.Scale; }),
                        Bind(() => new Color(S.UiAccentR, S.UiAccentG, S.UiAccentB), v => { UICore.ApplyAccent(v); SapphireMenu.Dress(); }),
                        Bind(() => S.UiAnimations, v => S.UiAnimations = v),
                        Bind(() => S.UiAnimSeconds, v => S.UiAnimSeconds = v), UiAnim.MaxSec,
                        Bind(() => Mathf.Clamp(S.UiLanguage, 0, 2), v => S.UiLanguage = v));
                    break;
                case "misc": Misc(p); break;
            }
        }

        // ── rows ─────────────────────────────────────────────────────────

        private static Facet.Bind<T> Bind<T>(Func<T> get, Action<T> set)
            => Facet.Bind.To(get, v => { set(v); UICore.OnSettingsChanged?.Invoke(); });

        private static void Toggle(VisualElement p, string label, Func<bool> get, Action<bool> set, string help = null)
            => C.Toggle(p, label, Bind(get, set), o => o.Tooltip = help);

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

        private static readonly (string Title, Feature[] Items)[] Groups = new (string Title, Feature[] Items)[]
        {
            ("Panels", new[]
            {
                F("Event timeline", () => S.FeatTimeline, v => S.FeatTimeline = v),
                F("Timeline while playing", () => S.ShowTimelineWhilePlaying, v => S.ShowTimelineWhilePlaying = v,
                    "Keeps the whole event timeline up while a play-test runs, its playhead following the run. Off leaves only the mode, hitsound, resolution, difficulty, no-fail and autoplay chips and the pitch bar."),
                F("Hide everything while playing", () => S.HideAllWhilePlaying, v => S.HideAllWhilePlaying = v,
                    "With Timeline while playing off, also hides the chips and the pitch bar while a play-test runs. They come back when the run stops."),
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
                F("Autoplay off in play mode", () => S.PlayModeAutoplayOff, v => S.PlayModeAutoplayOff = v,
                    "Turns autoplay off when you switch to play mode or start a play-test in it. Off leaves autoplay as you set it."),
                F("No-fail in play mode", () => S.PlayModeNoFail, v => S.PlayModeNoFail = v,
                    "Off lets failure apply for real. Useful when you want to feel your misses as you check."),
            }),
            // these came to the game in 3.3
            ("Autoplay", typeof(Persistence).GetProperty("disableLevelEditorPause") == null ? new Feature[0] : new[]
            {
                GamePref("Enable autoplay pause", () => !Persistence.disableLevelEditorPause, v => Persistence.disableLevelEditorPause = !v,
                    "Pauses and resumes autoplay while you play-test in the editor. Its key is on the Keybinds page."),
                GamePref("Hide editor UI during autoplay", () => Persistence.hideEditorUIDuringAutoplay, v => Persistence.hideEditorUIDuringAutoplay = v),
                GamePref("Hide game UI during autoplay", () => Persistence.hideGameplayUIDuringAutoplay, v => Persistence.hideGameplayUIDuringAutoplay = v),
            }),
        }.Where(g => g.Items.Length > 0).ToArray();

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
                o.Tooltip = "Turns whole groups of features on and off. The power button at the top right of the editor controls all of them together; here you choose which groups it switches.";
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
                var grid = C.Tiles(c, o => o.Columns = 3);
                Facet.Theme.Set(grid, SapphireMenu.Tiles());
                // Facet sizes tiles from the gap as written; at some screen sizes the gap is drawn a little wider, and the last column would wrap.
                Facet.Events.On<GeometryChangedEvent>(grid, e =>
                {
                    float w = Mathf.Floor(10f * ((grid.contentRect.width - 1f) / 3f - grid[0].resolvedStyle.marginRight)) / 10f;
                    if (w > 0f) foreach (var t in grid.Children()) t.style.width = w;
                });
                foreach (var f in items)
                {
                    var feature = f;
                    var tile = C.Tile(grid, f.Label, f.On, o =>
                    {
                        o.Tooltip = feature.Help;
                        o.VisibleWhen = () => Listed(feature);
                    });
                    Facet.Paint.Look(tile.Root, FeatureTile);
                    // The switch says on or off without the fill. In the menu's full accent: the tiles' sunk one is the fill of a tile that is on.
                    Facet.Theme.Set(tile.Input, Facet.Theme.For(p));
                    Facet.Paint.Apply(tile.Input);
                    // A tile with more to say on hover shows it.
                    if (f.Help != null)
                    {
                        var mark = Facet.Ui.Muted(tile.Root, "?");
                        mark.style.flexShrink = 0f;
                        mark.pickingMode = PickingMode.Ignore;
                        tile.Root.Insert(tile.Root.IndexOf(tile.Input), mark);
                    }
                }
            }
        }

        // ── keybinds ─────────────────────────────────────────────────────

        private static void Binds(VisualElement p)
        {
            Page(p, "Keybinds");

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
            // The stored setting is the negative one (Settings.RemoveToolbarShortcuts); the switch reads the positive way.
            Toggle(bar, "Toolbar shortcuts", () => !S.RemoveToolbarShortcuts, v => S.RemoveToolbarShortcuts = !v,
                "With nothing selected, digits 1-0 switch the active toolbar tool. Off by default, so a stray keypress mid-chart cannot swap tools under you. With a tile selected they always pick dock events.");

            // PrismLib keeps the choice; without it the shortcut is Alt+E.
            if (PrismBridge.Available)
                C.Key(C.Card(p, null), PrismBridge.MenuKeyLabel, Bind(() => PrismBridge.MenuKey.Shown, _ => { }), o =>
                {
                    o.Tooltip = PrismBridge.MenuKeyTip;
                    o.Capture = PrismLib.Bootstrap.PrismSettingRows.Capturer(() => PrismBridge.MenuKey.Shown, v => PrismBridge.ChooseMenuKey((string)v), true);
                    o.CancelCapture = PrismLib.Bootstrap.PrismSettingRows.Cancel;
                });

            // Not rebindable, and listed so the map is complete.
            var f = C.Card(p, "Fixed keys");
            if (!PrismBridge.Available) Fixed(f, PrismBridge.MenuKeyLabel, PrismBridge.MenuKey.Shown);
            Fixed(f, "Close panel / disarm tool", "ESC");
            Fixed(C.When(f, () => !S.RemoveToolbarShortcuts), "Select tool", "1-0");
            Fixed(f, "Pick dock event", "1-0");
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

            var c = C.Card(p, null);
            C.Info(c, "Installed", () => "v" + MainClass.ModVersion);
            C.Info(c, "Latest", Latest);
            C.Action(C.When(c, () => !UpdateService.Busy && UpdateService.Status != UpdateStatus.Available),
                     "Check for updates", "Check now", () => UpdateService.Check(true));

            // UpdateService works on another thread and raises nothing, so the page polls what it says.
            C.Live(p, () => UpdateService.Status + "|" + UpdateService.Available?.Tag + "|" + S.SkippedUpdateTag, Release);

            c = C.Card(p, "Behavior");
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

        private static readonly int[] IdleFps = { 0, 60, 30, 15 };
        private static readonly string[] IdleFpsNames = { "Off", "60 fps", "30 fps", "15 fps" };
        private static readonly int[] RenderHeights = { 0, 2160, 1440, 1080, 900, 720, 540 };
        private static readonly string[] RenderHeightNames = { "Auto", "2160p", "1440p", "1080p", "900p", "720p", "540p" };

        private static void Misc(VisualElement p)
        {
            Page(p, "Misc");
            var c = C.Card(p, "General");
            Toggle(c, "Invert scroll direction", () => S.InvertScroll, v => S.InvertScroll = v);
            C.Choice(c, "Render resolution", Bind(() => Mathf.Max(0, System.Array.IndexOf(RenderHeights, S.PlayRenderHeight)),
                v => S.PlayRenderHeight = RenderHeights[v]), o =>
            {
                o.Items = RenderHeightNames;
                o.Tooltip = "Draws the level at a lower resolution in the editor and while playing, so heavy levels run lighter; text and menus stay sharp. Auto is the screen's own size. Filters sized in screen pixels (blur, pixelate, glow) look a little different below it. Also on the timeline, beside the hitsound chip.";
            });
            C.Choice(c, "Idle editor frame rate", Bind(() => Mathf.Max(0, System.Array.IndexOf(IdleFps, S.EditorIdleFps)),
                v => S.EditorIdleFps = IdleFps[v]), o =>
            {
                o.Items = IdleFpsNames;
                o.Tooltip = "After a second without input, the editor redraws this often, so it uses less power while you read or think. Any key, click, scroll or mouse move brings the full frame rate back at once. Play-tests are never limited.";
            });
            Toggle(c, "Parallel decoration loading", () => S.ParallelDecorationLoading, v => S.ParallelDecorationLoading = v,
                "Decodes a level's decoration images on several threads before it opens, instead of one by one while the game stands still, so decoration-heavy levels open much faster. Off loads them the game's own way. Quartz's copy of this takes over when Quartz is on.");
            Toggle(c, "Exclude tile selection from undo history", () => S.UndoSkipSelection, v => S.UndoSkipSelection = v,
                "Selecting tiles no longer adds undo steps: Ctrl+Z goes straight back to the last edit, and selecting does not clear redo. Undoing an edit still brings back the selection it was made with.");
            Toggle(c, "Keep panel layout after restart", () => S.PersistPanelLayout, v => { S.PersistPanelLayout = v; PanelLayout.OnOptionChanged(); },
                "Which panels are open, and where, is kept for the rest of the session. With this on it is restored after the game restarts too; with it off it resets on each launch.");

            c = C.Card(p, "Developer");
            Toggle(c, "Debug mode", () => S.DebugMode, v => S.DebugMode = v,
                "Shows [dbg] lines in the log viewer. Only needed when reporting a problem.");
            // A developer's button: out of a player's way until Debug mode is on.
            var dev = C.When(c, () => S.DebugMode);
            C.Action(dev, "Reload Sapphire", "Reload", () =>
            {
                var reload = MainClass.Host.Reload;
                _reloadNote = reload != null ? reload() : PrismLib.Bootstrap.PrismModHost.NoReload;
                if (_reloadNote == null && SapphireMenu.Visible) SapphireMenu.Toggle();
            }, o => o.Tooltip = "Loads Sapphire again from its files, so a new version runs without restarting the game.");
            C.Live(dev, () => _reloadNote ?? "", q => { if (!string.IsNullOrEmpty(_reloadNote)) Note(q, _reloadNote); });
        }

        // Why the last Reload press didn't reload; null after one that did.
        private static string _reloadNote;
    }
}
