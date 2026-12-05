using UnityEngine;

namespace Sapphire.UI.Pages
{
    /* "Features" tab: what Sapphire adds, as toggles. A card per feature category (all default
       ON, all gated behind the in-editor master switch), then the three MODES, each with its own
       drill-in page for the paragraph of explanation it needs. Feature-level settings live with
       their feature; anything that is a KEY lives on the Keybinds tab, so a mode's page
       describes what it does and never repeats the rebind rows. */
    internal static class PageFeatures
    {
        public static void Build(PageStack stack)
        {
            var content = stack.Root;
            var s = UICore.Settings;
            var notify = UICore.OnSettingsChanged;

            UIBuilder.SectionHeaderWithHelp(content, Loc.T("Features"), Loc.T("Turns whole groups of features on and off. The master switch at the top right of the editor controls all of them together; here you choose which groups it switches."));
            var grid = UIBuilder.CardGrid(content).transform;
            UIBuilder.ToggleCard(grid, Loc.T("Event timeline"), s.FeatTimeline,
                v => { s.FeatTimeline = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Event panels"), s.FeatEventPanels,
                v => { s.FeatEventPanels = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Sapphire tools"), s.FeatToolsSapphire,
                v => { s.FeatToolsSapphire = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("MSM & MH tools"), s.FeatToolsMods,
                v => { s.FeatToolsMods = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("File menu bar"), s.FeatFileBar,
                v => { s.FeatFileBar = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Song waveform"), s.EditorWaveform,
                v => { s.EditorWaveform = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Key hints"), s.EditorKeyHints,
                v => { s.EditorKeyHints = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Pin event presets"), s.EventPresetsFloating,
                v => { s.EventPresetsFloating = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Effective BPM"), s.EditorEffectiveBpm,
                v => { s.EditorEffectiveBpm = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Angle to next beat"), s.EditorBeatGap,
                v => { s.EditorBeatGap = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Tempo map"), s.FeatTempoMap,
                v => { s.FeatTempoMap = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Angle pad as angle input"), s.EditorPadAngleInput,
                v => { s.EditorPadAngleInput = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Fixed-size angle input"), s.EditorPadAngleFixedSize,
                v => { s.EditorPadAngleFixedSize = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Flip moves tile-position events too"), s.FlipMovesPositionEvents,
                v => { s.FlipMovesPositionEvents = v; notify?.Invoke(); });
            UIBuilder.ToggleCard(grid, Loc.T("Experimental tools"), s.FeatExperimental,
                v => { s.FeatExperimental = v; notify?.Invoke(); });

            UIBuilder.Spacer(content);
            UIBuilder.SectionHeader(content, Loc.T("Modes"));
            UIBuilder.NavRow(content, Loc.T("Quick chart"), s.FeatQuickChart,
                v => { s.FeatQuickChart = v; notify?.Invoke(); },
                () => stack.Push(Loc.T("Quick chart"), QuickChartPage),
                "swirl, set speed, pause event, tile location, angle pad, hz tool");
            /* Edit mode / Play mode are toggled from the mode chip above the timeline —
               a second switch here just invited the two to disagree. Only the no-fail option,
               which has no chip of its own, stays. */
            UIBuilder.Collapsible(content, Loc.T("Autoplay in edit mode"), s.EditorModeAutoplay,
                v => { s.EditorModeAutoplay = v; notify?.Invoke(); },
                b => UIBuilder.Label(b, Loc.T("Turns autoplay on when you start a play-test from edit mode. Off means you play it yourself.")));
            UIBuilder.Collapsible(content, Loc.T("No-fail in play mode"), s.PlayModeNoFail,
                v => { s.PlayModeNoFail = v; notify?.Invoke(); },
                b => UIBuilder.Label(b, Loc.T("Off lets failure apply for real. Useful when you want to feel your misses as you check.")));
            UIBuilder.NavRow(content, Loc.T("Autoplay pause"), !Persistence.disableLevelEditorPause,
                v => SetGamePref(() => Persistence.disableLevelEditorPause = !v),
                () => stack.Push(Loc.T("Autoplay"), AutoplayPage),
                "pause, autoplay, space, hide ui");
        }

        private static void QuickChartPage(Transform body)
        {
            var s = UICore.Settings;
            var notify = UICore.OnSettingsChanged;
            UIBuilder.Collapsible(body, Loc.T("Quick chart mode"), s.FeatQuickChart,
                v => { s.FeatQuickChart = v; notify?.Invoke(); }, null);
            UIBuilder.Label(body, Loc.T("A charting mode turned on with the Q button on the editor toolbar. While it is on, the event timeline is hidden to clear the screen and the shortcuts below become active."));
            UIBuilder.Label(body, Loc.T("Its keys are on the Keybinds tab."));
        }

        /* These three are the GAME's own editor preferences (Persistence), shown here so they
           sit beside Sapphire's modes; Sapphire keeps no copy of them. */
        private static void AutoplayPage(Transform body)
        {
            UIBuilder.Label(body, Loc.T("These are the game's own editor settings; changing them here changes them in the game's settings too."));
            UIBuilder.Collapsible(body, Loc.T("Enable autoplay pause"), !Persistence.disableLevelEditorPause,
                v => SetGamePref(() => Persistence.disableLevelEditorPause = !v), null);
            UIBuilder.Label(body, Loc.T("Pauses and resumes autoplay while you play-test in the editor. Its key is on the Keybinds tab."));
            UIBuilder.Collapsible(body, Loc.T("Hide editor UI during autoplay"), Persistence.hideEditorUIDuringAutoplay,
                v => SetGamePref(() => Persistence.hideEditorUIDuringAutoplay = v), null);
            UIBuilder.Collapsible(body, Loc.T("Hide game UI during autoplay"), Persistence.hideGameplayUIDuringAutoplay,
                v => SetGamePref(() => Persistence.hideGameplayUIDuringAutoplay = v), null);
        }

        private static void SetGamePref(System.Action set)
        {
            try { set(); Persistence.Save(false); }
            catch (System.Exception ex) { SapphireLog.Log("Features: game setting failed: " + ex.Message); }
        }
    }
}
