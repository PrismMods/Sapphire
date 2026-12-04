using System;
using System.Collections.Generic;
using ADOFAI;
using UnityEngine;

namespace Sapphire
{
    /* Built-in VFX presets, distilled from charts that do these by hand (TUF creator 2085's
       camera work, INVERSION's and TAKIO's track effects). Each builds a fresh event list on one tile; timing
       rides on angleOffset (180° = one beat), so the stamp keeps its rhythm on any tile.
       Values are given as plain data: enums by name, Vector2 as float[2]. Optional fields the
       preset does not name are switched off, so a camera move never snaps a field it didn't mean. */
    internal static class StockPresets
    {
        internal sealed class Stock
        {
            public string Group, Name, Description;
            public Func<List<LevelEvent>> Build;
        }

        // Zooms assume the game's default camera (100); edit the stamped events for a level that
        // sits elsewhere. Each effect ends where it started unless it says otherwise.
        internal static readonly Stock[] All =
        {
            // ── camera ──
            S(Cam, "Zoom kick", "Camera snaps 10% closer on the hit and eases back over 2 beats; repeats every 2 beats for 30 kicks.", () => new[] {
                E(LevelEventType.MoveCamera, 0, "duration", 0, "zoom", 90, "ease", "Linear", "eventTag", "sapKick"),
                E(LevelEventType.MoveCamera, 0, "duration", 2, "zoom", 100, "ease", "OutCubic", "eventTag", "sapKick"),
                E(LevelEventType.RepeatEvents, 0, "repeatType", "Beat", "repetitions", 29, "interval", 2, "tag", "sapKick") }),
            S(Cam, "Kick sway", "Two zoom kicks 2 beats apart, tilting the camera left then right.", () => new[] {
                E(LevelEventType.MoveCamera, 0, "duration", 0, "zoom", 96, "ease", "Linear"),
                E(LevelEventType.MoveCamera, 0, "duration", 2, "rotation", 2, "zoom", 100, "ease", "OutCirc"),
                E(LevelEventType.MoveCamera, 2, "duration", 0, "zoom", 96, "ease", "Linear"),
                E(LevelEventType.MoveCamera, 2, "duration", 2, "rotation", -2, "zoom", 100, "ease", "OutCirc"),
                E(LevelEventType.MoveCamera, 4, "duration", 2, "rotation", 0, "ease", "OutCirc") }),
            S(Cam, "Zoom breathe", "Camera drifts out with a small offset and tilt, then drifts back two beats later.", () => new[] {
                E(LevelEventType.MoveCamera, 0, "duration", 2, "position", V(-1.5f, 1.5f), "rotation", 3, "ease", "OutCubic"),
                E(LevelEventType.MoveCamera, 0, "duration", 2, "zoom", 114, "ease", "OutCirc"),
                E(LevelEventType.MoveCamera, 2, "duration", 2, "position", V(0f, 0f), "rotation", 0, "ease", "InCubic"),
                E(LevelEventType.MoveCamera, 2, "duration", 2, "zoom", 100, "ease", "InCirc") }),
            S(Cam, "Elastic tilt settle", "Camera snaps to a 3° tilt and wobbles back to level over 26 beats.", () => new[] {
                E(LevelEventType.MoveCamera, 0, "duration", 0, "rotation", -3, "ease", "Linear"),
                E(LevelEventType.MoveCamera, 0, "duration", 26, "rotation", 0, "ease", "OutElastic") }),
            S(Cam, "Wind-up release", "Two beats before the hit the camera leans and pulls in, then throws out with an overshooting tilt and settles.", () => new[] {
                E(LevelEventType.MoveCamera, -2, "duration", 2, "rotation", -2, "ease", "InCirc"),
                E(LevelEventType.MoveCamera, -1, "duration", 1, "zoom", 92, "ease", "InCirc"),
                E(LevelEventType.MoveCamera, 0, "duration", 4, "zoom", 110, "ease", "OutCirc"),
                E(LevelEventType.MoveCamera, 0, "duration", 4, "rotation", 4, "ease", "OutBack"),
                E(LevelEventType.MoveCamera, 4, "duration", 4, "rotation", 0, "zoom", 100, "ease", "InOutSine") }),
            S(Cam, "Freeze-frame tile lock", "Hard cut: the background flashes, the camera locks onto the tile and pushes in for 4 beats, then follows the player again.", () => new[] {
                E(LevelEventType.Flash, 0, "duration", 0, "plane", "Background", "startColor", "ffffff", "startOpacity", 100, "endColor", "000000", "endOpacity", 100, "ease", "Linear"),
                E(LevelEventType.MoveCamera, 0, "duration", 0, "relativeTo", "Tile", "position", V(0f, 0f), "rotation", 0, "zoom", 100, "ease", "Linear"),
                E(LevelEventType.MoveCamera, 0, "duration", 4, "zoom", 75, "ease", "OutCirc"),
                E(LevelEventType.Flash, 4, "duration", 0, "plane", "Background", "startColor", "ffffff", "startOpacity", 0, "endColor", "ffffff", "endOpacity", 0, "ease", "Linear"),
                E(LevelEventType.MoveCamera, 4, "duration", 0, "relativeTo", "Player", "position", V(0f, 0f), "rotation", 0, "zoom", 100, "ease", "Linear") }),

            // ── screen ──
            S(Scr, "Flash zoom-out drop", "Drop hit: a white flash fades over 16 beats while the camera pulls out to 160% over 8. Stays out: the new section's zoom.", () => new[] {
                E(LevelEventType.MoveCamera, 0, "duration", 8, "relativeTo", "Player", "zoom", 160, "ease", "OutCirc"),
                E(LevelEventType.Flash, 0, "duration", 16, "plane", "Foreground", "startColor", "ffffff", "startOpacity", 50, "endColor", "ffffff", "endOpacity", 0, "ease", "OutCirc") }),
            S(Scr, "Impact", "Heavy hit: shake, a faint flash, a slow zoom out and an elastic tilt; the next two tiles squash and spring back.", () => new[] {
                E(LevelEventType.ShakeScreen, 0, "duration", 2, "strength", 60, "intensity", 300, "ease", "Linear", "fadeOut", true),
                E(LevelEventType.Flash, 0, "duration", 2, "plane", "Foreground", "startColor", "ffffff", "startOpacity", 12, "endColor", "ffffff", "endOpacity", 0, "ease", "Linear"),
                E(LevelEventType.MoveCamera, 0, "duration", 6, "zoom", 112, "ease", "OutCirc"),
                E(LevelEventType.MoveCamera, 0, "duration", 0, "rotation", -3, "ease", "Linear"),
                E(LevelEventType.MoveCamera, 0, "duration", 26, "rotation", 0, "ease", "OutElastic"),
                E(LevelEventType.MoveCamera, 6, "duration", 4, "zoom", 100, "ease", "InOutSine"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(1), "endTile", R(2), "gapLength", 0, "duration", 1, "scale", V(5f, 600f), "ease", "Linear"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(1), "endTile", R(2), "gapLength", 0, "duration", 2, "scale", V(100f, 100f), "ease", "OutExpo") }),
            S(Scr, "Section drop", "New section: a tilted close cut that settles, blur and a black flash clearing in under 2 beats, then bloom and contrast stay on.", () => new[] {
                E(LevelEventType.MoveCamera, 0, "duration", 0, "position", V(-1.5f, 0f), "rotation", 1.5, "zoom", 120, "ease", "Linear"),
                E(LevelEventType.MoveCamera, 0, "duration", 0.25, "zoom", 100, "ease", "OutCirc"),
                E(LevelEventType.MoveCamera, 0, "duration", 4, "position", V(0f, 0f), "ease", "InOutCirc"),
                E(LevelEventType.MoveCamera, 0, "duration", 3, "rotation", 0, "ease", "OutElastic"),
                E(LevelEventType.SetFilter, 0, "filter", "Blur", "enabled", true, "intensity", 200, "duration", 0, "ease", "Linear", "disableOthers", false),
                E(LevelEventType.SetFilter, 0, "filter", "Blur", "enabled", true, "intensity", 0, "duration", 0.5, "ease", "Linear", "disableOthers", false),
                E(LevelEventType.Flash, 0, "duration", 2, "plane", "Foreground", "startColor", "000000", "startOpacity", 100, "endColor", "000000", "endOpacity", 0, "ease", "OutCubic"),
                E(LevelEventType.Bloom, 0, "enabled", true, "threshold", 1, "intensity", 125, "color", "90a8e1c8", "duration", 0, "ease", "Linear"),
                E(LevelEventType.SetFilter, 0, "filter", "Contrast", "enabled", true, "intensity", 50, "duration", 0, "ease", "Linear", "disableOthers", false) }),
            S(Scr, "Filter kick loop", "Every 4 beats chromatic aberration and a sepia tint spike and ease off; 16 kicks.", () => new[] {
                E(LevelEventType.SetFilter, 0, "filter", "Aberration", "enabled", true, "intensity", 60, "duration", 0, "ease", "Linear", "disableOthers", false, "eventTag", "sapFilterKick"),
                E(LevelEventType.SetFilter, 1 / 180.0, "filter", "Aberration", "enabled", true, "intensity", 0, "duration", 3, "ease", "OutCirc", "disableOthers", false, "eventTag", "sapFilterKick"),
                E(LevelEventType.SetFilter, 0, "filter", "Sepia", "enabled", true, "intensity", 15, "duration", 0, "ease", "Linear", "disableOthers", false, "eventTag", "sapFilterKick"),
                E(LevelEventType.SetFilter, 1 / 180.0, "filter", "Sepia", "enabled", true, "intensity", 0, "duration", 3, "ease", "OutCirc", "disableOthers", false, "eventTag", "sapFilterKick"),
                E(LevelEventType.RepeatEvents, 0, "repeatType", "Beat", "repetitions", 15, "interval", 4, "tag", "sapFilterKick") }),

            // ── tiles: MoveTrack / RecolorTrack on this tile and the next few ──
            S(Tiles, "Rainbow pseudo", "Stamp on a chord's first tile: 4 beats early it and the next two stretch in over-bright, settle at 200% with a rainbow neon cycle, turn once and bob up and back; on the hit the tile flashes and bursts into a tall beam.", () => new[] {
                E(LevelEventType.MoveTrack, -4, "startTile", R(0), "endTile", R(2), "gapLength", 0, "duration", 0, "scale", V(50f, 1000f), "opacity", 10000, "ease", "Linear"),
                E(LevelEventType.MoveTrack, -4, "startTile", R(0), "endTile", R(2), "gapLength", 0, "duration", 2, "scale", V(100f, 100f), "opacity", 200, "ease", "OutElastic"),
                E(LevelEventType.RecolorTrack, -4, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 0, "trackColorType", "Rainbow", "trackColorAnimDuration", 0.5, "trackStyle", "NeonLight", "ease", "Linear"),
                E(LevelEventType.RecolorTrack, -4, "startTile", R(2), "endTile", R(2), "gapLength", 0, "duration", 0, "trackColorType", "Rainbow", "trackColorAnimDuration", 0.5, "trackStyle", "Neon", "ease", "Linear"),
                E(LevelEventType.MoveTrack, -4, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 4, "rotationOffset", -360, "ease", "OutCirc"),
                E(LevelEventType.MoveTrack, -4, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 2, "positionOffset", V(float.NaN, 1.5f), "ease", "OutCirc"),
                E(LevelEventType.MoveTrack, -2, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 2, "positionOffset", V(float.NaN, 0f), "ease", "InQuad"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 0, "opacity", 10000, "ease", "Linear"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 2, "opacity", 0, "ease", "OutElastic"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 2, "scale", V(0f, 10000f), "ease", "OutCirc") }),
            S(Tiles, "Over-bright from here (200%)", "This tile and every tile after it draw at 200% opacity, brighter than their colour alone. Instant; stamp on the first tile for the whole chart.", () => new[] {
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", Tuple.Create(0, TileRelativeTo.End), "gapLength", 0, "duration", 0, "opacity", 200, "ease", "Linear") }),
            S(Tiles, "Staggered pop-in", "On the hit the next 8 tiles vanish, then spring back one by one an eighth of a beat apart.", () => Stagger(8, 0.125,
                E(LevelEventType.MoveTrack, 0, "startTile", R(1), "endTile", R(8), "gapLength", 0, "duration", 0, "scale", V(0f, 0f), "opacity", 0, "ease", "Linear"),
                (i, b) => E(LevelEventType.MoveTrack, b, "startTile", R(i), "endTile", R(i), "gapLength", 0, "duration", 2, "scale", V(100f, 100f), "opacity", 100, "ease", "OutElastic"))),
            S(Tiles, "Staggered rise (200%)", "On the hit the next 6 tiles drop out of sight, then rise back a sixth of a beat apart and settle over-bright at 200%.", () => Stagger(6, 1 / 6.0,
                E(LevelEventType.MoveTrack, 0, "startTile", R(1), "endTile", R(6), "gapLength", 0, "duration", 0, "positionOffset", V(float.NaN, -1f), "opacity", 0, "ease", "Linear"),
                (i, b) => E(LevelEventType.MoveTrack, b, "startTile", R(i), "endTile", R(i), "gapLength", 0, "duration", 3, "positionOffset", V(float.NaN, 0f), "opacity", 200, "ease", "OutCirc"))),
            S(Tiles, "Spin-in", "On the hit the next 4 tiles shrink to nothing turned half round, then spin back in a quarter beat apart.", () => Stagger(4, 0.25,
                E(LevelEventType.MoveTrack, 0, "startTile", R(1), "endTile", R(4), "gapLength", 0, "duration", 0, "rotationOffset", 180, "scale", V(0f, 0f), "ease", "Linear"),
                (i, b) => E(LevelEventType.MoveTrack, b, "startTile", R(i), "endTile", R(i), "gapLength", 0, "duration", 2, "rotationOffset", 0, "scale", V(100f, 100f), "ease", "OutBack"))),
            S(Tiles, "Rainbow section", "This tile and the next 16 turn into a rainbow neon-light track with a forward pulse.", () => new[] {
                E(LevelEventType.RecolorTrack, 0, "startTile", R(0), "endTile", R(16), "gapLength", 0, "duration", 0, "trackColorType", "Rainbow", "trackColorAnimDuration", 1, "trackColorPulse", "Forward", "trackPulseLength", 10, "trackStyle", "NeonLight", "ease", "Linear") }),
            S(Tiles, "Hit flash", "This tile and the next 3 flash at 1000% on the hit and fade back to 100% over a beat.", () => new[] {
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(3), "gapLength", 0, "duration", 0, "opacity", 1000, "ease", "Linear"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(3), "gapLength", 0, "duration", 1, "opacity", 100, "ease", "OutCubic") }),
            S(Tiles, "Beam burst", "On the hit the tile flashes and stretches into a tall thin beam as it fades out.", () => new[] {
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 0, "opacity", 10000, "ease", "Linear"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 2, "opacity", 0, "ease", "OutElastic"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 2, "scale", V(0f, 10000f), "ease", "OutCirc") }),
            S(Tiles, "Neon burst", "On the hit this tile and the next 9 snap to 250% size at 444% opacity and spring back over 6 beats, staying at 300% with a gold neon glow.", () => new[] {
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(9), "gapLength", 0, "duration", 0, "scale", V(250f, 250f), "opacity", 444, "ease", "Linear"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(9), "gapLength", 0, "duration", 6, "scale", V(100f, 100f), "opacity", 300, "ease", "OutElastic"),
                E(LevelEventType.RecolorTrack, 0, "startTile", R(0), "endTile", R(9), "gapLength", 0, "duration", 0, "trackColor", "debb7b", "trackStyle", "Neon", "trackGlowIntensity", 100, "ease", "Linear") }),
            // The tile itself is the marker: parked 4 left and hidden, it flies in and becomes the beam.
            S(Tiles, "Side beam", "The tile waits hidden 4 tiles to the left; 8 beats before its hit it springs in to 150% and slides 3 tiles right. On the hit it becomes a screen-wide gold neon line that collapses over 8 beats.", () => new[] {
                E(LevelEventType.PositionTrack, 0, "positionOffset", V(-4f, 0f), "relativeTo", R(0), "scale", 0, "justThisTile", true, "editorOnly", false),
                E(LevelEventType.ColorTrack, 0, "trackColor", "debb7b", "trackStyle", "NeonLight", "trackGlowIntensity", 100, "justThisTile", true),
                E(LevelEventType.MoveTrack, -8, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 8, "scale", V(150f, 150f), "opacity", 200, "ease", "OutElastic"),
                E(LevelEventType.MoveTrack, -8, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 8, "positionOffset", V(3f, float.NaN), "ease", "InBack"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 0, "scale", V(10000f, 75f), "opacity", 1000, "ease", "Linear"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 8, "scale", V(float.NaN, 0f), "opacity", 1000, "ease", "OutElastic") }),
            S(Tiles, "Fade in ahead", "From here on, tiles fade in 34 beats before they are reached and stay after they are passed.", () => new[] {
                E(LevelEventType.AnimateTrack, 0, "trackAnimation", "Fade", "beatsAhead", 34, "trackDisappearAnimation", "None", "beatsBehind", 4) }),

            // ── tile loops (stamped onto the following tiles by a Floor RepeatEvents) ──
            S(Loops, "Approach blink + streak", "Each upcoming tile flickers 16, 14 and 10 beats before it is reached, and the tile just passed stretches into a white streak. Runs for 40 tiles.", () => new[] {
                E(LevelEventType.MoveTrack, -16, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 2, "opacity", 25, "ease", "InOutSine", "eventTag", "sapBlink"),
                E(LevelEventType.MoveTrack, -14, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 2, "opacity", 2222, "ease", "InOutSine", "eventTag", "sapBlink"),
                E(LevelEventType.MoveTrack, -10, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 2, "opacity", 400, "ease", "InOutSine", "eventTag", "sapBlink"),
                E(LevelEventType.MoveTrack, 0, "startTile", R(-1), "endTile", R(-1), "gapLength", 0, "duration", 4, "scale", V(500f, 0f), "opacity", 1000, "ease", "OutCirc", "eventTag", "sapBlink"),
                E(LevelEventType.RecolorTrack, 0, "startTile", R(-1), "endTile", R(-1), "gapLength", 0, "duration", 0, "trackColor", "ffffffff", "trackStyle", "Minimal", "trackGlowIntensity", 100, "ease", "Linear", "eventTag", "sapBlink"),
                E(LevelEventType.RepeatEvents, 0, "repeatType", "Floor", "floorCount", 40, "executeOnCurrentFloor", true, "tag", "sapBlink") }),
            S(Loops, "Twist reveal", "Each tile appears 5 beats early, turned 45° and over-bright with a rainbow pulse, springs into place and turns gold. Runs for 29 tiles.", () => new[] {
                E(LevelEventType.MoveTrack, -5, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 0, "rotationOffset", 45, "opacity", 1000, "ease", "Linear", "eventTag", "sapTwist"),
                E(LevelEventType.MoveTrack, -5, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 8, "rotationOffset", 0, "opacity", 400, "ease", "OutElastic", "eventTag", "sapTwist"),
                E(LevelEventType.RecolorTrack, -5, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 0, "trackColorType", "Rainbow", "trackColor", "debb7b", "secondaryTrackColor", "ffffff",
                    "trackColorAnimDuration", 0.5, "trackColorPulse", "Forward", "trackPulseLength", 100, "trackStyle", "Minimal", "trackGlowIntensity", 100, "ease", "Linear", "eventTag", "sapTwist"),
                E(LevelEventType.RecolorTrack, -4, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 0, "trackColorType", "Single", "trackColor", "debb7b", "secondaryTrackColor", "ffffff",
                    "trackColorAnimDuration", 2, "trackColorPulse", "None", "trackPulseLength", 10, "trackStyle", "Neon", "trackGlowIntensity", 0, "ease", "Linear", "eventTag", "sapTwist"),
                E(LevelEventType.RepeatEvents, 0, "repeatType", "Floor", "floorCount", 29, "executeOnCurrentFloor", true, "tag", "sapTwist") }),
            S(Loops, "Exit trail", "Each tile drifts down-left and fades as soon as it is passed. Runs for 32 tiles.", () => new[] {
                E(LevelEventType.MoveTrack, 0, "startTile", R(-1), "endTile", R(-1), "gapLength", 0, "duration", 2, "positionOffset", V(-0.2f, -0.5f), "opacity", 0, "ease", "InCirc", "eventTag", "sapTrail"),
                E(LevelEventType.RepeatEvents, 0, "repeatType", "Floor", "floorCount", 32, "executeOnCurrentFloor", true, "tag", "sapTrail") }),
            S(Loops, "Slash reveal", "Each tile flashes in 4 beats early as a thin white slash turned 30°, then springs back into shape at 300% with a gold neon-light glow. Runs for 16 tiles.", () => new[] {
                E(LevelEventType.MoveTrack, -4, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 2, "positionOffset", V(0.1f, float.NaN), "rotationOffset", -30, "scale", V(25f, 200f), "opacity", 999, "ease", "OutCirc", "eventTag", "sapSlash"),
                E(LevelEventType.MoveTrack, -4, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 6, "rotationOffset", 0, "scale", V(100f, 100f), "opacity", 300, "ease", "OutElastic", "eventTag", "sapSlash"),
                E(LevelEventType.RecolorTrack, -4, "startTile", R(0), "endTile", R(0), "gapLength", 0, "duration", 0, "trackColor", "debb7b", "trackStyle", "NeonLight", "trackGlowIntensity", 100, "ease", "Linear", "eventTag", "sapSlash"),
                E(LevelEventType.RepeatEvents, 0, "repeatType", "Floor", "floorCount", 16, "executeOnCurrentFloor", true, "tag", "sapSlash") }),
        };

        // Built on click, never at type init: a field a game update renamed must not take the
        // whole Presets window down with a TypeInitializationException.
        internal const string Cam = "Camera", Scr = "Screen", Tiles = "Tiles", Loops = "Tile loops";

        // The effect as the user last edited it in the VFX panel, else its stock build.
        internal static List<LevelEvent> Events(Stock sp)
        {
            var edit = EditOf(sp);
            if (edit != null)
            {
                var l = MultitrackBake.Decode(edit.Json);
                if (l.Count > 0) return l;
            }
            return sp.Build();
        }

        internal static StockEdit EditOf(Stock sp) => MainClass.Settings?.StockEdits?.Find(x => x != null && x.Name == sp.Name);

        // Stores the edited events; an edit that matches the stock again is dropped.
        internal static void Save(Stock sp, List<LevelEvent> evs)
        {
            var list = MainClass.Settings?.StockEdits;
            if (list == null) return;
            list.RemoveAll(x => x == null || x.Name == sp.Name);
            string json = MultitrackBake.Encode(evs);
            if (json != MultitrackBake.Encode(sp.Build())) list.Add(new StockEdit { Name = sp.Name, Json = json });
        }

        internal static void Reset(Stock sp) => MainClass.Settings?.StockEdits?.RemoveAll(x => x == null || x.Name == sp.Name);

        private static Stock S(string group, string name, string desc, Func<LevelEvent[]> evs)
            => new Stock { Group = group, Name = name, Description = desc, Build = () => new List<LevelEvent>(evs()) };

        // The whole-chart 200% switch: tile 1 to the last, instant, tagged so it can be found again.
        internal static LevelEvent WholeChartBright(string tag)
            => E(LevelEventType.MoveTrack, 0, "startTile", Tuple.Create(0, TileRelativeTo.Start),
                "endTile", Tuple.Create(0, TileRelativeTo.End), "gapLength", 0, "duration", 0,
                "opacity", 200, "ease", "Linear", "eventTag", tag);

        // A hide on tiles 1..n, then each tile's return `step` beats after the last.
        private static LevelEvent[] Stagger(int n, double step, LevelEvent hide, Func<int, double, LevelEvent> back)
        {
            var list = new List<LevelEvent> { hide };
            for (int i = 1; i <= n; i++) list.Add(back(i, (i - 1) * step));
            return list.ToArray();
        }

        // One event at `beats` after the tile's hit, with ONLY the named optional fields on.
        private static LevelEvent E(LevelEventType type, double beats, params object[] kv)
        {
            var e = new LevelEvent(0, type);
            var data = e.Data();
            var on = new HashSet<string>();
            if (data != null && data.ContainsKey("angleOffset")) e["angleOffset"] = (float)(beats * 180.0);
            for (int i = 0; i + 1 < kv.Length; i += 2)
            {
                string key = (string)kv[i];
                object v = kv[i + 1];
                object cur = null;
                if (data == null || !data.TryGetValue(key, out cur)) continue; // field gone in this game version
                try
                {
                    if (cur != null && cur.GetType().IsEnum && v is string s) v = Enum.Parse(cur.GetType(), s);
                    else if (v is float[] xy) v = new Vector2(xy[0], xy[1]);
                    else if (cur is float && !(v is float)) v = Convert.ToSingle(v);
                    else if (cur is int && !(v is int)) v = Convert.ToInt32(v);
                    e[key] = v;
                    on.Add(key);
                }
                catch (Exception ex) { SapphireLog.Log("StockPresets: " + type + "." + key + ": " + ex.Message); }
            }
            if (e.disabled != null)
                foreach (var key in new List<string>(e.disabled.Keys)) e.disabled[key] = !on.Contains(key);
            return e;
        }

        private static float[] V(float x, float y) => new[] { x, y };
        private static Tuple<int, TileRelativeTo> R(int offset) => Tuple.Create(offset, TileRelativeTo.ThisTile);
    }
}
