using System.Collections.Generic;

namespace Sapphire
{
    public class PresetEvent
    {
        public int Type;
        public List<string> Pairs = new List<string>();
    }

    public class EventPreset
    {
        public string Name = "Preset";
        public List<PresetEvent> Events = new List<PresetEvent>();
    }

    // A VFX stock effect's events as the user edited them (the game's own event JSON), by stock name.
    public class StockEdit
    {
        public string Name;
        public string Json;
    }

    // Shape-library custom shapes (persisted). A shape is a base angle with key-count variants;
    // each variant is relative charters + a per-tile twirl flag + a default repeat count.
    public class ShapeVariantDto
    {
        public int K;
        public List<double> Angles = new List<double>();
        public List<bool> Twirls = new List<bool>();
        public int N = 3;
    }

    public class CustomShapeDto
    {
        public string Name = "Shape";
        public string Category = "My shapes";
        public double Base;
        public List<ShapeVariantDto> Variants = new List<ShapeVariantDto>();
    }

    /* Sapphire's settings. Everything here has a consumer — the Topaz overlay / key-viewer /
       combo / judgement / game-HUD model that came across in the July 2026 split (~170 fields
       and five DTO classes, nothing read them) was stripped on Sept 8 2026. Old settings files
       still load: XmlSerializer ignores elements it has no member for. */
    public class Settings
    {
        // Inspector-tool event presets (user-named bundles of events applied per tile).
        public List<EventPreset> EventPresets = new List<EventPreset>();
        public List<StockEdit> StockEdits = new List<StockEdit>();

        // Shape library: user-created shapes + their category names (built-in category is implicit).
        public List<string> ShapeCategories = new List<string>();
        public List<CustomShapeDto> CustomShapes = new List<CustomShapeDto>();

        // Master switch for the whole editor suite — the top-right corner button flips it, so
        // everything can be killed/restored in-game without the Alt+E panel.
        public bool EditorSuiteOn = true;
        // UI language: 0 = auto (follow the game), 1 = English, 2 = Korean.
        public int UiLanguage = 0;
        // Flips the wheel direction on Sapphire's scroll surfaces (timeline, graph, docks).
        public bool InvertScroll = false;
        // Play mode draws the world this many pixels tall (0 = the screen's own); text stays full (RenderScalePatches).
        public int PlayRenderHeight = 0;
        // The editor's frame rate after a second without input (EditorIdle); 0 leaves it alone.
        public int EditorIdleFps = 60;
        public bool ParallelDecorationLoading = true;
        // While a play-test runs the timeline keeps only its chips and pitch (EditorEvents.Tick):
        // Show keeps all of it, HideAll takes the chips and pitch too.
        public bool ShowTimelineWhilePlaying = false;
        public bool HideAllWhilePlaying = false;
        // Tile select/deselect stops saving undo states: Ctrl+Z goes to the last edit, a click keeps redo.
        public bool UndoSkipSelection = true;

        // ── updater ──
        // Check GitHub releases once per session and toast when something newer exists.
        public bool AutoCheckUpdates = true;
        // Sapphire's own releases are prereleases today (1.0.0-aN), so defaulting this off
        // would mean the updater never finds anything for current users.
        public bool UpdateIncludePrerelease = true;
        // Tag the user pressed "skip" on; that exact release stays hidden.
        public string SkippedUpdateTag = "";

        /* ── Feature categories (July 18) ──────────────────────────────────────────────
           The settings model is now four categories, all default ON and all gated behind
           the in-editor master switch (EditorSuiteOn). The many granular Editor* flags
           below are kept as READ-ONLY FACADES over these categories, so every module's
           existing gate keeps working unchanged. To turn a feature group off, flip its
           category here (the Alt+E panel exposes exactly these). */
        public bool FeatTimeline = true;      // event timeline strip + transport + pitch + chips
        public bool FeatEventPanels = true;   // native event inspector + selector
        public bool FeatToolsSapphire = true; // toolbar's native tools + tile actions + presets
        public bool FeatToolsMods = true;     // MSM & MH tools (magic shape, track, deco)
        public bool FeatFileBar = true;       // Sapphire file chip / menu bar
        public bool FeatQuickChart = false;   // quick-chart mode (toolbar Q): keybinds + angle pad, hides timeline
        // Patterns panel + technical kit (retime, hide tiles, place segments). Off by default:
        // the tools are new and their UI will move once the navigation rework lands.
        public bool FeatExperimental = false;
        public bool EditorKeyHints = true;    // bottom-right on-screen keybind card
        // The filter picker's Favorites and Recent chips (class names), and its pictures.
        public List<string> FilterFavorites = new List<string>();
        public List<string> FilterRecent = new List<string>();
        public bool FilterPictures = true;
        public List<string> KeyHintsLearned = new List<string>();   // hint rows used enough to drop
        public string BackupDir = "";   // File menu backups; empty = <mod folder>/Backups
        // Presets window follows the Inspector tool by default; on, it stays up on its own.
        public bool EventPresetsFloating = false;
        // Hit rate beside the tile-angle readout: the tile's bpm x 180/angle.
        public bool EditorEffectiveBpm = true;
        // Angle from the selected tile's hit to the next beat, beside the tile-angle readout.
        public bool EditorBeatGap = true;
        public bool FeatTempoMap = true;      // tempo map: Audio window button, lane overlay, readout
        public bool EditorPadAngleInput = true;   // the game's angle-input field becomes a one-line angle pad
        public bool EditorPadAngleFixedSize;      // that pad keeps one screen size instead of zooming with the level
        // The game's flip/rotate of a tile selection also turns the selection's position/move offsets.
        public bool FlipMovesPositionEvents = true;

        // ── granular facades over the categories (do not assign; read only) ──
        // Passive tile-angle readout: NOT a tool — stays up whenever the suite is on (its
        // caller already gates on EditorSuiteOn), so disabling Sapphire tools keeps it.
        [System.Xml.Serialization.XmlIgnore] public bool EditorTileAngle => true;
        [System.Xml.Serialization.XmlIgnore] public bool EditorShowEvents => FeatTimeline;
        [System.Xml.Serialization.XmlIgnore] public bool EditorTimeline => FeatTimeline;
        [System.Xml.Serialization.XmlIgnore] public bool EditorTransport => FeatTimeline;
        [System.Xml.Serialization.XmlIgnore] public bool EditorPitchOverlay => FeatTimeline;
        [System.Xml.Serialization.XmlIgnore] public bool EditorNativeInspector => FeatEventPanels;
        [System.Xml.Serialization.XmlIgnore] public bool EditorEventDock => FeatEventPanels;
        [System.Xml.Serialization.XmlIgnore] public bool EditorEventInspector => FeatEventPanels;
        [System.Xml.Serialization.XmlIgnore] public bool EditorTileActions => FeatToolsSapphire;
        [System.Xml.Serialization.XmlIgnore] public bool EditorPopupBox => FeatToolsSapphire;
        [System.Xml.Serialization.XmlIgnore] public bool EditorFileChip => FeatFileBar;
        [System.Xml.Serialization.XmlIgnore] public bool EditorPanelRail => FeatFileBar;
        // Edit mode: clean-screen charting mode — while in the editor, Sapphire overlays
        // and the key viewer stand down, and the game's difficulty/no-fail/autoplay
        // icons, autoplay text and hit error meter hide (see EditorModeActive / the OR'd
        // Active* accessors). Doesn't touch any of the underlying settings.
        public bool EditorModeEnabled = true;
        // Edit mode turns autoplay ON so charting never means playing the chart. That used to be
        // escapable by selecting NO mode; with only two modes left, this is the escape hatch.
        public bool EditorModeAutoplay = true;
        public bool HitsoundsMuted = false;   // editor hitsound mute (mixer only; the game's volume pref is untouched)

        /* Play mode: the mirror of Edit mode, for PLAYTESTING rather than charting. Autoplay
           off (optional), no-fail on (optional — some charters want to feel the misses), and every Sapphire
           surface hidden except the pitch overlay. The two modes are mutually exclusive: they
           want opposite things from autoplay, so enabling one clears the other. */
        // Panel open/close motion. Off restores instant show/hide exactly.
        public bool UiAnimations = true;
        // Seconds an open/close takes. 0 is instant; the old fixed value was 0.11.
        public float UiAnimSeconds = 0.11f;
        /* Digits 1-0 pick a toolbar tool when no tile is selected. On by default because the
           digits are the most-pressed keys in charting and a stray one swapping the active tool
           mid-flow costs more than the shortcut saves; the toolbar is one click away. Only the
           TOOLBAR binding: with a tile selected the digits still pick dock events. */
        public bool RemoveToolbarShortcuts = true;
        public bool EditorWaveform = true;   // retired with the timeline audio track; kept so older Settings.xml loads
        public bool PlayModeEnabled = false;
        public bool PlayModeNoFail = true;
        // Play mode leaves autoplay as it is unless this is on (Tweaks.TickPlayMode).
        public bool PlayModeAutoplayOff = false;

        [System.Xml.Serialization.XmlIgnore] public bool PlayModeActive
        {
            get
            {
                if (!PlayModeEnabled) return false;
                try { return scnEditor.instance != null; } catch { return false; }
            }
        }
        // Edit mode only bites inside the editor scene (play-testing included), so
        // normal play is never affected by leaving it on.
        [System.Xml.Serialization.XmlIgnore] public bool EditorModeActive
        {
            get
            {
                if (!EditorModeEnabled) return false;
                try { return scnEditor.instance != null; } catch { return false; }
            }
        }

        /* Exactly one mode, always. A settings file written before the modes merged can carry
           neither (or, from a bad write, both); the chip toggles between two states and has no
           way to express a third, so normalise on load rather than rendering a lie. */
        internal void NormalizeModes()
        {
            if (PlayModeEnabled) { EditorModeEnabled = false; return; }
            EditorModeEnabled = true;
        }
        // Developer mode: shows [dbg] lines in the log viewer.
        public bool DebugMode = false;

        // Tweaks — key that pauses/resumes autoplay while play-testing in the editor
        // (the game hardcodes Space; rebindable + disableable from the Tweaks tab).
        public UnityEngine.KeyCode AutoplayPauseKey = UnityEngine.KeyCode.Space;

        // Rebindable editor hotkeys (Keybinds.All). Stored by id, defaults filled in on load —
        // an empty list means "everything default", so an old settings file needs no migration.
        public List<KeyBindDto> Keybinds = new List<KeyBindDto>();

        // OFF = a relaunch starts with every panel closed at its default spot (panel positions
        // already survive within a session on their own). ON = PanelLayout snapshots them.
        public bool PersistPanelLayout = false;
        public List<PanelStateDto> PanelStates = new List<PanelStateDto>();

        // The menu's (Alt+E) look. Scale + accent are exposed on its Misc page; the
        // font name is kept for the loader but has no picker — Sapphire ships one font.
        public float UiScale = 1.0f;
        public float OverlayScale = 1f;
        public string UiFontName = "Paperlogy-4Regular";
        public float UiAccentR = 0.231f;   // sapphire blue (the mod's namesake)
        public float UiAccentG = 0.451f;
        public float UiAccentB = 0.949f;

        // Chart helper's mischart check: how far a tile may sit from its onset before it is flagged.
        public float ChartCheckToleranceMs = 5f;

        // Multitrack Insert hits: mute the hold sounds of the split pieces inside a hold.
        public bool InsertQuietHolds = true;

        public void EnsureDefaults()
        {
            if (EventPresets == null) EventPresets = new List<EventPreset>();
            if (StockEdits == null) StockEdits = new List<StockEdit>();
            if (ShapeCategories == null) ShapeCategories = new List<string>();
            if (CustomShapes == null) CustomShapes = new List<CustomShapeDto>();
            if (Keybinds == null) Keybinds = new List<KeyBindDto>();
            if (PanelStates == null) PanelStates = new List<PanelStateDto>();
            if (FilterFavorites == null) FilterFavorites = new List<string>();
            if (FilterRecent == null) FilterRecent = new List<string>();

            // July 11: Sapphire's accent is blue now — migrate settings still on the old
            // Topaz-red default.
            if (System.Math.Abs(UiAccentR - 0.886f) < 0.005f
                && System.Math.Abs(UiAccentG - 0.404f) < 0.005f
                && System.Math.Abs(UiAccentB - 0.427f) < 0.005f)
            { UiAccentR = 0.231f; UiAccentG = 0.451f; UiAccentB = 0.949f; }
        }
    }
}
