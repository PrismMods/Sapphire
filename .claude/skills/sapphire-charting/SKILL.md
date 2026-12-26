---
name: sapphire-charting
description: "ADOFAI tile math for Sapphire's charting tools: absolute clockwise angleData vs relative charter angles, spin (isCCW, Twirl, swirl colour), midspin 999 rules, pseudo (\ub3d9\ud0c0) construction and where Twirls go, curve / pseudo-curve / triplet-chord recipes, the tile API (CreateFloorWithCharOrAngle, SaveStateScope, RemakePath, high-to-low batch order), and where the game DLL lives for IL research. Use before any tile, pseudo, shape, angle, twirl or midspin work (PseudoBuild, EditorShapeLibrary, EditorQuickChart, EditorHzTool, EditorToolbar)."
---

# ADOFAI charting domain for Sapphire (moved from CLAUDE.md)

Fundamentals for any tile/pseudo/shape work. Exhaustive detail lives in memory
(`feature-backlog`, `game-il-facts`); this is the working subset.

- **Angles.** `angleData[i]` = tile i's ABSOLUTE exit facing, anticlockwise from +x (0 right,
  90 up; IL 3.4.0: `exitangle = (90 − angleData)·deg2rad` and `scrMisc.getVectorFromAngle` =
  (sin, cos), so `scrFloor.entryangle/exitangle` are radians CLOCKWISE FROM UP; math degrees =
  `Norm(90 − deg)`; floor 0 enters at 270°). The game's turns run clockwise, which is what the
  charter angle measures. "Charter" is the RELATIVE hit angle: `turn = 180 − charter`,
  so `180` = straight, `90` = quarter, `0` = U-turn; `beat = charter / 180`. `999` = midspin.
- **Floor facts (IL, 3.4.0).** `scrFloor.holdLength` is −1 when not a Hold (`Reset`), `extraBeats`
  > 0 is a Pause, `freeroam` / `midSpin` flag those tiles. `Hide` (hideJudgment, hideTileIcon) is
  NOT per floor: `ApplyEventsToFloors` sets both once before its floor loop, so a Hide holds on every
  later floor until the next Hide (insert writer puts the level's state back on the next tile). `scrLevelMaker.MakeLevel` REUSES floor
  objects, so a held `scrFloor` may become another index after a rebuild. Undo/redo assign
  `customLevel.levelData = state.data` (the whole object). `LevelEvent.Encode` writes only keys in
  the event's info, so an `eventTag` on ColorTrack/Hide/Twirl/PositionTrack is lost on save.
- **Spin.** `scrFloor.isCCW` propagates tile→tile and FLIPS on every Twirl. In play (and for
  every floor's timing) it does NOT flip on a `999` midspin: `InstantiateFloatFloors` flips it,
  but `scnGame.ApplyEventsToFloors` (run after it by RemakePath / load / play) resets `isCCW` from
  Twirls alone and sets `angleLength`/`entryBeat` from that. A midspin's effect is geometric: the
  next tile's entry = the previous tile's exit, so the sweep just runs on around the same pivot
  (game floor dump 2026-11-30: a Twirl after midspins turned a 60° piece into 300°). Whether the
  editor's swirl icon follows the flip is unverified. The editor's swirl marker icon is `FloorIcon.Swirl` (CCW) vs `SwirlCW` (CW) — a
  **blue** swirl means the resulting spin is CCW. Build turns with the tile's own spin:
  `sign = isCCW ? -1 : +1` (the `AppendRel` convention `dir + (ccw ? -(180-rel) : 180-rel)`).
  Hardcoding `sign=1` ignores an incoming Twirl and renders the swirl the wrong colour.
- **Midspin (`999`).** Spins in place; reverses spin AND heading. Relative/charter math is
  INVALID across a `999` — write ABSOLUTE facings. A midspin excursion returns to the
  ABSOLUTE baseline facing, e.g. `[θ, 999, 360−θ, 180]` (the `360−θ` cancels the tap).
- **Hold on a midspin (IL, 3.4.0).** `ApplyCoreEventsToFloors` takes a Hold's `duration` into
  `holdLength` with no midspin check, and `CalculateSingleFloorAngleLength` adds
  `holdLength·2π` to the tile's own length (0 on a `999`), so a Hold on a midspin tile is legal:
  N full turns about the same pivot, then the midspin's reversal. `scrHoldRenderer.CreateMesh`
  returns early when its floor is a midspin, so no hold bar is drawn. Pause, by contrast, is
  skipped on a midspin (same method, the `extraBeats` branch).
- **Chart techniques seen in TUF levels (Nov 2026 survey of INVERSION 17017 + creator 2085).**
  - Chord on one real path = a pseudo tile with 0.5° travel (previous + 179.5 CW / + 180.5 CCW) plus
    a `999`, inserted before the main tile, which keeps its angle. They are hidden with
    `ColorTrack "00000000"` JTT, `PositionTrack scale 0` JTT on the `999`, and `Hide hideTileIcon`.
  - That chord's second sound comes from `SetHitsound gameSound "Midspin"`, not from PlaySound.
    `hitsoundVolume 1` on the "Hitsound" slot is used as a mute. Notes the player doesn't press use
    off-grid PlaySound (what Sapphire's multitrack hitsound writes).
  - Midspins during a hold, key held throughout (16643 8392–8399): `[0,999,0,999,…,0.5]` with
    `Hold duration 7` on every `0`. `scrPlayer.UpdateHoldKeys` picks up the held keys after the
    midspin's auto-hit.
  - Hold keys (IL, 3.4.0, `scrPlayer`). `UpdateHoldKeys` processes a press on a hold floor when
    the next non-midspin floor is also a hold (or holds aren't strict), so the press hits that next
    hold early-or-on-time; after the Hit it re-captures `holdKeys` via
    `IterateValidKeysHeld(holdKeys, onlyPressedKeys: true)` = `RDInput.GetMainPressKeys`, i.e. only
    the keys pressed THAT frame. Releasing any tracked key before the hold margin, in play
    (`gameworld`) with `requireHolding` (HoldBehavior < 2), is `Die`. So a hold chain cut at extra
    hits plays as "press to carry the hold on" (Sapphire's `HoldHits`, quick chart `Shift+I`), and
    a key still held from the earlier segment can be let go. Settings: `strictHolds` =
    HoldBehavior 0, `requireHolding` = HoldBehavior 0 or 1.
  - Hold input loop (IL, 3.4.0, `scrPlayer.Simulated_PlayerControl_Update`). A hold ENDS on the
    release of a tracked key (`UpdateHoldBehavior`, past `holdMargin` = 1 − margin/angleLength)
    unless the next non-midspin floor is also a hold; then it ends on a PRESS (`UpdateHoldKeys`) and
    the release does nothing. Releasing any tracked key earlier is `Die` (requireHolding). Default
    `holdBehavior` is 0 = strictHolds + requireHolding. `holdCompletion` = time fraction to the next
    floor's entryTime (a zero-length midspin hold divides by zero).
  - Count-in lives in floor 0 (IL, 3.4.0): `floors[0].entryTime = 0` and
    `floors[1].entryTime = crotchetAtStart·(adjustedCountdownTicks − 1) + floor 0's travel`
    (`CalculateFloorEntryTimes`, editor and play). `CalculateFloorAngleLengths` also adds
    `(ticks − 1)·π` to floor 0's angleLength, but only `Start_Rewind` (play) calls it; in the
    editor floor 0's angleLength is the bare travel. So floor 0 is NOT a normal tile in time:
    anything that treats it as "beat 0" must add that lead (`MultitrackLayout.StripCountIn`,
    the swap's song offset). `RemakePath` re-reads the level's bpm/offset into the conductor.
  - Midspin auto-hit: `Hit` landing on a midspin sets `midspinInfiniteMargin` and ADDS a synthetic
    key time; `UpdateHoldKeys` spends it at once. `UpdateHoldKeys` runs in `WhileKeyTimesConsumed`,
    which loops only while `keyTimes.Count` changes, so a press that runs through TWO midspins in a
    row ends with the count unchanged: the second midspin's key is spent on the NEXT frame.
  - Hold keys are re-tracked only in `UpdateHoldKeys`, after a press-path hit lands on a hold:
    `holdKeys` = keys pressed in THAT frame. A key held from before is never re-added; a
    release-path hit (`UpdateHoldBehavior`) doesn't re-track. So a tap during a hold either becomes
    the hold key (cut hold) or, landing a frame late (the double midspin above), leaves the hold
    with NO tracked key; strict holds then can't end it by release (user level2.adofai,
    `[…,90,999,999,180]` + Holds on 7, 8, 10: "extra input during the second hold").
  - Auto-hits never re-track: `OttoHoldHit` runs when `_nextTileIsAuto` (= `currFloor.nextfloor.auto`,
    read ONCE) or auto/benchmark or a current auto hold, then loops ≤5×: `keyTimes.Clear()` +
    `Hit(auto)` while `AutoShouldHitNow` (planet ≥0.5° past `targetExitAngle`). `Hit` ends with
    `Update_RefreshAngles` and `lastHit` is the ideal time, so the overshoot carries over: zero-length
    floors after an auto one chain in the SAME call, even when they are not auto. `floor.auto` comes
    from AutoPlayTiles `enabled` (a range: stays on until the next AutoPlayTiles; also
    `showStatusText`, `safetyTiles`; no eventTag). Hold-tap construction (game-verified
    2026-11-30, one and several taps, early and late, holdtap-early.adofai; repeat the group per
    tap, every piece a Hold whose duration = (piece sweep − its base sweep)/360): head hold
    `[…,heading,999,999,999(AutoPlayTiles on, Hold 0),facing(Hold, AutoPlayTiles off)]`, NO Twirl
    (see Spin) — the tap stops at the 2nd midspin, the 3rd is auto so the tap's leftover key is
    swallowed (`HitInputEvent`) and the auto chain lands on the rest-of-hold without re-tracking:
    the first key stays the hold key. Three midspins put the rest back at the head.
    WHY Hold 0 on the 3rd midspin: an early tap leaves the planet waiting on the 2nd midspin; when
    `OttoHoldHit` fires, the planet is barely past the angle and its ≤5 loop stops after ONE hit
    (`AutoShouldHitNow` false right after a hit); `WhileFloorNotChange` re-calls it, but it only runs
    if `_nextTileIsAuto` (`currFloor.nextfloor.auto`) or the current floor is auto AND a hold. On
    the 3rd midspin neither held without the Hold, so its leftover midspin key hit the piece by the
    press path → hold keys re-tracked from this frame's presses (none) → release ignored → death
    π later. Late or on-time taps chained in one call, which hid it. Probe log 2026-11-30.
    LIMIT: an early tap leaves the planet on the 2nd midspin until the tap's exact time (auto fires
    by angle, ≥ target − 0.5°; `lastHit` is the ideal time). Any press in that wait is lost: swallowed
    (`UpdateHoldKeys`: next tile auto ⇒ `HitInputEvent` + return) or wiped by `OttoHoldHit`'s
    `keyTimes.Clear()`. So a tap pressed before the previous tap's exact time is lost. No level-data
    fix: Pause `extraBeats` feeds entry times and the positive-only `HandlePause` lock, never `lastHit`;
    `holdLength` < 0 adds no angle. Hit windows are ANGLES (Pure 30°, Perfect 45°, floored at
    0.02/0.03 s), so on slow holds vanilla would accept a much earlier tap (60 BPM: Pure ±167 ms).
    AutoPlayTiles `safetyTiles` → `floor.isSafe` (`TryGetAndSet` in `ApplyEventsToFloors`), but in
    game the floor was NOT safe (probe: holdtap-safe5 piece had no isSafe) — dead end, and `Die` only
    acts as noFail there when the hitMarginLimit option is off anyway. `Die` returns at once (no
    death, no hit) when `currFloor.nextfloor.auto`. `CheckPostHoldFail` checks EVERY floor: overshoot
    past `targetExitAngle` > max(π, 2·minAngleMargin) (safe/noFail: minAngleMargin·1.01) ⇒ `Die`.
    Dropped presses
    still fire SetInputEvent (`HitInputEvent`), but no taggable event can move the planet.
  - A Hold pushes every later floor `(2·duration+1)·distanceMultiplier/100` tiles along its exit
    (`holdDistance`; 0 for a full-turn hold, `GetAngleMoved` ≈ 0 or 2π; duration < 0 = no hold).
    `MultitrackLayout` does NOT model this. The hold bar (`scrHoldRenderer`, own `holdContainer`)
    runs from the hold floor to the next floor. Its width at each end is the scale of the floor
    BEFORE the hold tile (`_StartWidth`, headFloor = prevfloor) and the floor AFTER it
    (`_EndWidth`, tailFloor), read live from `floorRenderer.transform.localScale.x`; FloorRenderer
    sits on the floor's own object, so that IS the PositionTrack scale. Scale 0 there pinches the
    bar to a point; both ends ≤ 0 (or both `opacity` ≤ 0) disable it. So a hidden floor beside a hold
    tile must keep its scale: ColorTrack clear (both colours, glow 0) hides it alone (Kikai split
    hold, 2026-12-04: scale-0 midspins made the path "disconnected"). Its arc radius is
    the floor's `radiusScale` (ScaleRadius `scale`/100, persists floor to floor), so ScaleRadius 0
    collapses every arc and leaves only the straight `holdDistance` line.
    Hold sounds: `scrConductor.PlayHitTimes` schedules start/loop/mid/end for every hold floor at
    level start with the SetHoldSound settings current at that floor (`holdSoundVolume` int %).
    Floor icons: Hold → HoldArrowShort/Long (holdLength 0 / >0); the next floor gets
    HoldReleaseShort/Long when it has no other icon. A Floor decoration's hold arrow is re-angled
    by `UpdateIconSprite` from its own floor's entry/exit after `trackIconAngle` is applied.
    Insert writer: pieces before the last get distanceMultiplier 0; the last (back on the head,
    original facing) gets `LastPieceDistance`; the whole split hold runs at ScaleRadius 0 (restored
    on the next tile) so it draws one straight path, not an arc with a gap at every tap. Radius
    also spaces floors: at 0 the next tile lands one radius short along the exit, so a PositionTrack
    (cumulative positionOffset, tile units) on the next tile moves the rest back. PositionTrack
    `scale` IS applied in the editor too: `ApplyEventsToFloors` sets the floor transform's
    `localScale` = (s, s, 0) and `startScale` (IL 3.4.0, 2026-12-04; Sapphire's hidden-midspin tint
    lifts it back to 1 while tinted). Floors draw earlier-on-top: `MakeLevel` gives floor i sorting
    order (100 + count − i)·5. The hold head's
    stand-in sits at depth -1 with the arrow; `scrObjectDecoration.SetFloorIcon` postfix re-applies
    its stored trackIconAngle (mesh icons turn by -_IconAngle; the decoration adds its rotation);
    a last piece of whole turns is nudged 0.5° (it could carry no distance).
    The bar's rainbow starts over on every hold tile and comes round every 180° (read off a screenshot,
    2026-12-26), so a hold cut by taps shows a seam unless each piece is a multiple of 180°. No level event
    recolours it. Its alpha at each end is the `opacity` of the same two floors (`_StartAlpha`/`_EndAlpha`),
    so PositionTrack opacity 0 on the pieces hides it and MoveTrack opacity brings it back. The insert does
    that where `HoldLine.Seams` says so, over a picture of the whole line (`HoldLine.Paint`, a decoration at
    depth 0). The user liked the hand-made version (`자작맵/Holdtap/holdtap-lines.adofai`, 2026-12-26).
    A hold tile's own floor is the headFloor of the NEXT hold's bar: never hide it.
  - PlaySound `hitsound` is a STRING (custom sound names allowed). `scnGame.ReloadCustomSounds`
    reads it with `GetString` on Play; a `HitSound` enum value there reads as null, throws in
    `Enum.IsDefined`, and the level never starts (silently — mods disable exception capture).
  - Floor-mode `RepeatEvents` ignores `repetitions` (it uses `floorCount`). `filterProperties` is a
    string in v15 files and an object in v18+.
  - Blocking a hand (IL, 3.4.0; NOT tried in game yet). `SetInputEvent` with `ignoreInput` makes
    `scrPlayer.Hit` drop the press (`HitInputEvent` returns false: no hit, no miss). Targets are not
    only arrows: `Action1` = `LeftKeys` (Q-T, A-G, Z-B, Caps, LShift), `Action2` = `RightKeys` (Y-P, [ ],
    H-L, ; ', N-/, RShift, Enter), same lists for async input. Number row, Space, Tab, Alt, Ctrl and the
    numpad are in neither. Only `WentDown` counts, so a key already held is not blocked. The check runs
    once per target per frame (`lastHitFrame`): a second press in the same frame gets through. The
    setting stays until the next SetInputEvent for that target and has an `angleOffset`; switched
    exactly on a tile it would eat that tile's late hits, so switch between presses.
    No path tracks more hold keys than those pressed in the frame the hold was hit (both
    `IterateValidKeysHeld` calls pass `onlyPressedKeys: true`), so a chord can't lock several fingers
    reliably, and the game never knows which finger pressed. Sapphire's *Fingers per tapped hold*
    (`MultitrackInsert.HoldFingers`, comment key `fg=`) charts n - 1 presses at the end of the tile before,
    the hold's own press last (played in game by the user, 1-5 fingers), and `HoldLock` (patch
    `HoldLockPatches`, `fg=` on the hold's insert marker) kills when one of them goes up before the end
    (the user's call, 2026-12-25, after finding the gap below; confirmed in game by the user the same day).
    Release gap at each tap (IL + the user in game, 2026-12-25): `ValidInputWasReleased` drops a released
    key from `holdKeys` and is true for that one frame; `UpdateHoldBehavior` turns it into a `Die` only on
    a hold floor, before `_holdMargin`, with no auto tile next. So from the margin before a tap (next
    non-midspin floor is a hold: returns) through the wait on the 2nd midspin (next tile auto) the key is
    forgotten for free. With `holdKeys` empty nothing dies at once (`CheckPreHoldFail` needs
    `_holdMargin` < 0.5), but a strict hold can't be ended by release, so it dies at its end: all but one
    finger can go. Nothing re-tracks or counts held keys later.
    Without a mod, a chart can still count fingers (from the IL; the user played it, "I think it's working", 2026-12-25; level
    `자작맵/Holdtap/holdtap-vanilla.adofai`): `SetInputEvent` on Any/Up and Any/Down runs the tagged events
    of its own floor, `SetInputEvent`s too, so tags make a counter of extra fingers; an Up at zero runs a
    `MoveDecorations` that puts a Kill-hitbox decoration (needs an image) on the planet, and
    `DieByHitbox` works while the next tile is auto. `KillPlayer` doesn't: it needs a conditional and goes
    through plain `Die`. Limit: `lastHitFrame` takes one press or release per target per frame, so a
    release and a press in one frame miscount (a wrong death, or a finger let go unseen).
    `Die` itself
    returns at once while the next tile is auto, so a mod has to remember the release and kill later.
- **Turned tiles (IL, 3.4.0, `ApplyEventsToFloors`).** PositionTrack `rotation` turns a floor about
  its own centre (`rotationOffset`, euler z, so + is anticlockwise) and carries to later floors, like
  `scale`, `opacity` and `stickToFloors`, unless `justThisTile`. It never moves the next floor. With
  `stickToFloor` the planets leave along the turned floor (`Update_RefreshAngles` subtracts
  `rotation.z − startRot.z`). A floor's place = `startPos` (one tileSize along the previous exit)
  + carried `positionOffset`s + `(radiusScale − 1)` along the entry line; the step INTO a floor is as
  long as that floor's own radius, and `cosmeticRadius` lerps to the next floor's. So a turned run
  stays in one piece when each step is turned by the floor it leaves (`GroupOffsets`).
- **Camera-placed decorations (IL, 3.4.0).** `relativeTo` Camera/CameraAspect: position is screen
  units, `(pos + pivotOffset)/20 + 0.5` of the screen (scrDecoration.UpdateScreenClamp → scrParallax
  `clampToScreen`), i.e. one unit = ortho/10 world (ortho 5 at zoom 100); plain Camera takes x as a
  fraction of the WIDTH (stretched by the aspect), CameraAspect doesn't. Not × tileSize, and the
  pivotOffset isn't either (Setup) and is ADDED, unrotated, to the screen spot. MoveDecorations
  `positionOffset` is still × tileSize. Sprite size follows the zoom only with `lockScale`
  (camScaleMultiplier = ortho·0.2/(camZoom/100)). Hierarchy: pivotTrans (scale × camScale) →
  decoration object (scrParallax sets its WORLD position) → object sprite at pivot/trueScale.
- **Multitrack swap palette.** While swapped, `ed.levelData` is the SUB-level, so never
  `EditorMultitrack.Apply`/`MultitrackWriter.Write` there (it would write the model into the
  sub). Palette edits go to `MultitrackSwap.Work` (a parsed copy), which `Leave` writes with
  the capture in one undo step. Song sync re-runs on start/BPM/count-in change (`Sync`).
- **Multitrack swap and insert (Sapphire, Nov 2026).** *Edit as track* stashes the main
  `LevelData` object, the undo/redo stacks and `unsavedChanges`, installs a settings-only copy built
  from the model, and restores all three on *Back to main* (save, autosave, open/new level and
  `CheckUnsavedChanges` leave first). *Insert hits* splits main tile i (tail T, spin s, sweep S) at
  hit fractions f1…fk into `[e1, 999, e2, 999, …, ek, 999, a]`, `e = Norm(T + s·f·S)`, no Twirl
  (until 2026-11-30 it put one after every `999`, from the wrong midspin-flips-spin rule: that
  reversed each later piece and, for an odd count, every later tile): every original tile keeps
  place and time. A chord is the same split at
  0.5°. The head carries `#sapphire-mtins v1 orig=<a> n=<added>` so a re-insert restores first;
  angleData is rewritten in one pass and every event/decoration remapped (Tile fields: a range's
  end takes the last new floor), instead of `CreateFloorWithCharOrAngle` per hit.
- **Pseudo (동타).** Beat-neutral: its charters SUM to 180 (K tiles = K hits). Twirls sit ONE
  tile BEFORE their tile; add ALL Twirls AFTER the tiles exist, then ONE `RemakePath` — a
  twirl written mid-build corrupts the arbitrary-angle writes. Midspin pseudo ground truth is
  `EditorToolbar.ApplyMidspinPseudo` (keep the clicked tile + interleaved tap+`999`, facings
  step down), used by BOTH single-click and batch-Inline — NOT the `PseudoBuild` core (whose
  `999` branch is dead). `PseudoBuild` drives the shape library + angle pad (no midspins).
- **Pseudo tool, Along path (Dec 2026).** Timing-keeping: tile of sweep S → `[g, S − g]`
  (`ChordMath.AlongRun`, per consecutive run, high to low). Twirls in the run are replaced by a
  layout (All / Pseudos / Tiles / None, plus the first tile's own switch); facings are rebuilt from
  sweeps + spins, every later facing is rotated by the run's exit change (rigid, so later sweeps
  hold), and a Twirl toggles on the tile after the run when the spin leaving it changed. No layout
  keeps the old heading in general, so the rest of the path may point another way. Offline check:
  `tools/chord-check`. The old pair `[a, a + r]` (keeps the curve, changes the beat) lives on in
  the shape library's pseudo curves.
- **Shape-library twirl masks (`PseudoBuild` Fixed mode).** The angle pad flips spin BEFORE a
  twirled token and puts the Twirl on that token's floor. That matches the game, where a Twirl on
  floor F flips F's own sweep (the 303.75 → 56.25 readout in the charting video). The shape
  library (Fixed) flips AFTER the token, puts the Twirl on the same floor, and skips the run's
  first Twirl. So a mask places correctly only if every token after the first twirled one is
  twirled or 180. Under a simulation of those rules (not yet tested in game), the
  former **Twirl ladder** (`330 210t 30 150t`, removed 2026-12-05) read back as 330 210 330 150 …. The 15+15 triplet bend
  was kept out of the library for the same reason.
- **Curves, pseudo curves, triplet chord runs** (video guide, 2026-05): `curves-pseudo-triplets.md`
  beside this file. In short: a curve of n tiles per half turn uses sweep `180 − 180/n`, with a
  SetSpeed of new/previous sweep. A pseudo along a curve (sweep `180 − r`) makes each tile the pair
  `[a, a + r]`, all twirled, which still bends `r`. `a = (90 − r)/2` makes each pair ½ beat. A
  triplet 3-chord group's sweeps sum to 240; with twirls on its 2nd tile and the next group's 1st,
  each group bends `60 − 2a`. Unlike the pseudo tool, these are NOT beat-neutral: the pair or
  group replaces the tile's beat.
- **Tile API.** Tap at absolute facing: `CreateFloorWithCharOrAngle((float)abs,(char)163,false,false)`;
  midspin: `(999f,'!',false,true)`; Twirl: `ed.events.Add(new ADOFAI.LevelEvent(seq, ADOFAI.LevelEventType.Twirl))`.
  One undo: `using (new SaveStateScope(ed))` (nests). Rebuild once at the end: `RemakePath(true,true)`.
  Batch mutation: process seqIDs HIGH→LOW so inserts/replaces don't shift unprocessed lower tiles.
- **Advanced filters (IL, 3.4.0).** 207 of the 239 `CameraFilterPack_*` types in
  Assembly-CSharp-firstpass are offered (`blacklistedFilterKeywords` drops the rest). A setting is a
  public float, int, Color or Vector2 field; the event stores it as `filter_<field>`, scaled by
  `RDEditorUtils.UnitMultiplier` (100 for `%`), and most fields carry a `[Range]`. `Decode` reads
  `evt.disabled[key]` for every `filter_` key and throws when the entry is missing. `Encode` skips
  disabled ones. In `StartEffect` a setting the event lacks (or has disabled) is NOT the default: it is
  0 the first time the filter runs and the filter's current value after that. So writing `filter`
  alone gives a broken look; write every default with `disabled[key] = false`. The game's inspector
  (`ReloadFilterProperties`) does so only for a filter picked there. None of the 207 asks for its
  camera or keeps statics, so `Start` + `OnRenderImage(src, dst)` by reflection on an inactive object
  draws one anywhere (`FilterPictures`; free its material with `OnDisable`).
- **Event groups (Sapphire).** A group is a folder (`EventFolders`) whose start comment has a third
  line, the group's id; one such run per stretch of its events on each tile (`GroupRuns`), so event
  order never changes. Undo copies every event: hold picks by ordinal, never by reference across it.
  Its comments are written with `active = false`: an active comment tints its tile purple
  (`UpdateCommentGlow`) and can become its icon; inactive events reach neither.
- **Effects while paused (IL, 3.4.0).** `scnGame.ApplyEventsToFloors` returns before it builds any
  effect when `scrController.instance.paused`, so in the editor `floor.plusEffects` is always empty.
  To preview an effect, decode the event on a component of your own (`FilterPreview.Show`).
- **The game's inspector and undo.** `InspectorPanel.ShowPanel` opens its own `SaveStateScope`, which
  adds an empty undo step after an edit: go through `EditorEventPanel.ShowPanel`.
- **Tile keys delete too.** `CreateFloorWithCharOrAngleEditorAction` with the key back the way the
  track came removes the selected tile. A mode with its own keys must block the `Create…Floor` /
  `Create…gon` actions, not only the delete and cut ones.
- **Hiding with `UiAnim.Step`.** It only fades: when it returns false, `SetActive(false)` the object
  yourself, or it keeps taking the mouse while invisible.
- **IL research (mac path).** The DLL lives at
  `…/A Dance of Fire and Ice/ADanceOfFireAndIce.app/Contents/Resources/Data/Managed/Assembly-CSharp.dll`.
