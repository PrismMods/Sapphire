| English | [한국어](#한국어) |
| --- | --- |

# Changelog

## 1.0.0-a13

**Requires ADOFAI 3.3 or later.** For ADOFAI 2.9.8, please continue to use [1.0.0-a11](https://github.com/PrismMods/Sapphire/releases/tag/v1.0.0-a11).

### New

- **MelonLoader version.** Sapphire now comes in two files. `Sapphire-<version>.zip` is for Unity Mod Manager and Celestine, and `ML-Sapphire-<version>.zip` is for MelonLoader. Install only one of them.
- **Select events** (`G`): pick events on any number of tiles, then edit, copy or delete them together.
- **Event groups:** press `Ctrl+G` (`Cmd+G` on a Mac) in Select events to make a named group. Groups are saved with the level, and the level still opens without Sapphire.
- **Lane tracks:** click the arrow beside a lane's name in the timeline to see each event as a bar as long as it lasts.
- **Reset lane heights:** `Alt+L`, or the button beside the timeline's zoom buttons, makes every lane the same height again.
- **Fingers per tapped hold:** a hold with multitrack hits in it can start as a chord of up to 10 keys. Letting any of them go before the hold ends is a death. Players without Sapphire still press the chord, but can let go of all but one key around each hit.
- **Filter manager:** each filter is shown on a small picture of your level, with categories, favorites and recent filters.
- **Step:** add the same amount to each following event, for example a rotation of 0, 15, 30. With **Experimental tools** on, it also works on groups of tiles.
- **Copy, cut, paste and delete** can take tiles, events or both.
- **Loading screen** (macOS): the Prism logo and a bar show while a level loads. You can turn each off in Prism settings (`Option+P`).
- **Performance options:** a lower render resolution, a lower frame rate while the editor is idle, and faster loading of decoration images.
- **Your own shortcut** for the settings menu, and Prism settings in its search.

### Fixes and Improvements

- **Along path** in the pseudo tool now keeps each tile's timing, so the path can turn another way. You choose which tiles get a Twirl, and faint tiles show the result.
- Editing large levels is faster: an edit rebuilds only what it changed.
- A hold with off-beat multitrack hits keeps its rainbow line. Sapphire saves that line as a picture beside your level (`sapphire-hold-….png`), so share it along with the level.
- One failing editor tool no longer stops the others.
- `Esc` closes one Sapphire window at a time.
- Settings are still saved when the settings file cannot be replaced.

Tested on ADOFAI 3.4.0 on macOS only. Mods may cause the game to crash or become unstable. If you experience problems, please try playing without mods, reinstall the mod loader, or contact the developers of the mod.

---

## 1.0.0-a12

**Requires ADOFAI 3.3 or later.** For ADOFAI 2.9.8, please continue to use [1.0.0-a11](https://github.com/PrismMods/Sapphire/releases/tag/v1.0.0-a11).

**The settings key has changed to `Alt+E`** (`Option+E` on a Mac). The previous key was `Ctrl+E`.

### Settings menu

- **Added a new settings menu** that matches the design of the other Prism mods and the Celestine loader. It replaces the previous panel and contains the same pages: Features, Keybinds, Updates and Misc.
- Features are now displayed as tiles, and a description appears when hovering over a setting.
- **UI scale** now changes when its button is pressed, rather than while the slider is being dragged.

### Other changes

- Update notifications now close automatically, except for the one showing a download.
- The label of a number field now keeps the resize cursor while the pointer moves over it.
- The game log now states that the game is modded, as requested by 7th Beat Games.
- PrismLib 1.0.1 and Facet 0.2 are included.

Tested on ADOFAI 3.4.0 on macOS only.

---

## 1.0.0-a11

### Event panel

- The **event panel** is now a file browser like the decoration browser. Each event type is an icon, and several events of one type form a stack; **View: List** keeps the type list. A click opens an event's settings on a page of their own, while `Shift` / `Cmd`/`Ctrl`-click or a drag from empty space selects. It is the **Event settings** tab on the right rail, grouped with the VFX window.
- A path bar (`#12 / Move Camera / 2`) replaces the Back button: `←` / `→` step through the places visited and `↑` (or `Esc` on a page) goes up. Type a number into a page's `3 / 12` to jump to that event. A tile with a single event opens straight on its settings.
- **Folders**: `+ Folder` wraps the selected events. Drag rows or icons to reorder them, into a folder, or out through `↑`. Folders save with the level and come along when the events are copied.
- **Search** lists the tile's events, from every folder, that match every word typed.
- **Edit several events at once**: select them and press **Edit**. Settings whose values differ are marked `· mixed`; changes wait for **Apply edits** and go in as one undo step, only where you made them. A mixed number has an **Override** / **Operation** switch (`+5`, `-5`, `*2`, `/2` on each event's own value).
- Right-click an event, stack or row for **Disable** / **Enable** and **Edit settings**. Switched-off events carry a slashed-ring badge.
- Hovering an event shows each setting it has on, with its value; hovering a group lists its events.
- The selection bar always shows, and deleting a single event no longer asks. On settings pages each field sits beside its label.
- An editor comment whose text is JSON gets **Open in JSON editor**: line numbers, colours, the parse error's line marked, and **Indent** / **Minify** / **Apply** (one undo step). Long comment fields scroll with the wheel and hand it back to the panel at either end.

### Events

- Event keys work like the game's: with a tile selected, `[` / `]` step through the event categories (`Shift` for first / last), a digit switches to that event and the same digit again inserts it, and `Alt+Backspace` deletes every event on the selected tiles.
- **One SetSpeed per tile**: adding a second selects the existing one, a paste keeps the pasted one, and Sapphire's tools fold their speed change into the tile's own.
- **Inspector window**: the event tray and the presets window are now one window that opens with the Inspector tool, **This session** (the tray's folders) over **Saved presets**. A folder's **Save** keeps it as a preset.
- **Bulk edit** in the copy panel: the tag filter takes `AND` / `OR` / `NOT` and parentheses, and the tiles it will change get an amber ring.
- **Tag autocomplete** in tag fields, the bulk-edit filter and the decoration search: `Tab` takes the first suggestion, and again cycles.
- The copy panel's **Delete** removes the checked event types from every selected tile in one undo step. The panel sits beside docked right-hand panels instead of over them.

### Decorations

- The decoration browser opens in a **Finder-style icon view**: folder icons, thumbnails, a path field with `←` / `→` / `↑`, and tag groups as stacks. A view button names cells by tag instead of file.
- **Your own folders**: **New folder**, **Rename**, **Delete folder** (what was inside moves up a level), and drag onto a folder or use **Move to ▾**. Folders save with the level.
- Selecting works like Finder in both views: `Shift` for a range, `Cmd`/`Ctrl` to toggle, a rectangle dragged from empty space, the arrow keys, and `Enter` to open.
- **Lock** / **Hide** from the right-click menu, or `L` / `H`. Locked and hidden decorations, and folders whose contents all are, wear badges.
- The **decoration inspector edits every selected decoration at once**, marking settings whose values differ; only the part you change is written, as one undo step. Its settings sit in columns under a preview.
- Object, text and particle decorations get live thumbnails. Multitrack, beat drop and hidden-midspin objects keep to their own folders, and **Group by tags** turns tag folders off. Decorations is a left-rail tab after Events.

### Filters

- The **filter manager** belongs to the timeline's FILTER mode: entering it pins the manager to the left sidebar and **Filter settings** to the right, and hides the other panels until you leave.
- Opening it no longer adds a filter event. The first filter picked on a tile adds one, and **+ New filter event** adds another.
- **◉ Preview** shows the filters play mode would have on at the selected tile; while it's on, hovering a filter in the list previews it alone.

### VFX

- **VFX window** on the right rail: ready-made camera, screen and tile effects distilled from charts that build them by hand. Hover one to preview it at the selected tile; click it, then right-click tiles to stamp it. Values are relative to what the chart already has there.
- A clicked effect lists its events like the event panel. Edits stay as that effect's default until **Reset to stock**.
- **Whole chart at 200% opacity**: the over-bright trick as one switch.
- **Camera path** preview runs the editor's real camera through the game's own camera code, with the song playing alongside (**Audio**, on by default).

### Charting

- The **pseudo** tool has a one-row menu: mode, side (▲ / ▼, with the Twirls added for you), **Keys** and **Angle**.
- New pseudo modes: **Flip direction** drops in a grace chord that turns the path, and **Keep direction** a near-instant stack that moves nothing after it. Select several tiles for a dialog with its own angle field.
- **Along path** puts a pseudo on every tile of a curve so the run still follows the curve.
- **Circular path** gets a **Pseudo circle** shape: a round of 2-hit pseudos, each pair's angles and beats shown as you type, with **Pair spacing**, **Keep BPM** and **Curve the other way**.
- **Shape library**: built-in **Curves**, **Pseudo curves**, **Pseudo polygons** and **Triplet chords**, most from 이하늘's charting guide. They start folded, and the library stacks its columns when docked or narrow.
- The game's flip and rotate of a multi-tile selection also turn its events' positions (MoveTrack, MoveCamera, MoveDecorations…) in the same undo step. Features → **Flip moves tile-position events too**, on by default.
- The multi-selection right-click menu works: **Delete (safe)** (bring the tiles back with **Restore deleted tiles…**), **Add twirls**, **Repeat…**, **Duplicate** and **Move**.
- **Picks**: Option/Alt-click tiles to pick any set of them. Stamping, pasting, `Alt+Backspace`, digit placement and bulk edit act on every pick.
- **Hide midspins** (right-click a midspin, or a selection holding some): they are gone in the editor and in play, with a stand-in tile where needed so the track reads straight through. **Show midspins** puts them back.
- **Beat drops…** (multi-selection or picks menu): falling-note lanes that land on the picked tiles' hits, plus **Pseudo rows** and **Particles** modes.
- The tile readout shows the angle to the next beat (`150° to next beat`; toggle **Angle to next beat**) and a note glyph for common sweeps (♩ ♪ ♬, triplets, dotted), in the chart's detected base tempo.
- **Track tools · Deco tools · Magic Shape**: a hint per mode, tile ranges that follow the selection, a result line, and **Try ▶**, which plays the change and undoes it when you stop. New **Stairs** track tool. A Magic Shape change now undoes with `Ctrl+Z`.
- Fixes: retuning a midspin pseudo rewrites it in place. A zip starts on the clicked tile. Free angle no longer stops working after `Ctrl+F10` or when another Prism mod loads first.

### Quick chart & angle pad

- **Angle pad as angle input** (Features, on by default): the game's angle-input field becomes a one-line angle pad that previews the run; `Enter` places it after the selected tile. **Fixed-size angle input** (off by default) keeps it one size instead of zooming with the level.
- Angle pads take `m` for a midspin (`90m 180`), wrap and scroll long runs, fold with `−`, and open at the bottom centre. The layout is compact: Place beside the field, then the repeat count, **Add to Shape Library** and the status under it.
- **`Shift+I` Hold + extra hits**: a hold cut into a chain of Hold tiles, each extra hit a fresh press.
- `Shift+O` on a tile that has a Hold changes it instead of adding a second. `Esc` closes the `U` edit window even while a field is focused.

### Timeline

- Always-visible **EVENTS / CAM / DECO / FILTER** tabs at the bottom-left, beside the pitch bar, replace the mode dropdown (Normal is now EVENTS).
- Zoom with the − / + buttons or `-` / `=`. Edit/play and hitsounds are icon chips, and `Alt+M` swaps edit and play mode.
- The strip slides off the bottom edge instead of fading, and docked panels grow into the space. In quick chart the mode tabs and the game's play controls stay, and the angle pads rise into place once the strip is gone.
- While Sapphire is on, the game's round play and rewind buttons are hidden (`Space` still plays).
- Fixes: the waveform lines up on levels with a separate countdown. The **AUDIO** button lights only for a shown or loading track, and clicking it unlit loads the song instead of switching the setting off.

### Audio & tempo

- Analysis no longer stalls the editor: it counts up a percentage, and **Re-analyse** skips the decode when the song hasn't changed.
- An **onset** strip on the waveform marks every attack, timed to within about 5 ms and with its pitch. Tempo and **Suggest offset** read the whole song, not just the first 40 s, and the readout shows the level's pitch %.
- **Chart helper** (**Helper** in the Audio window, or `Shift+U`): the angle that puts the next tile on the next onset, with **Place**; the onsets after the tile; and a **Mischart check** that flags tiles sitting off their onsets.
- **Tempo map**: the song's tempo as points saved in the level. Build it **From audio** or **From chart**, edit it on the tempo lane, **Add ramp** for a rit or accel, and apply it to re-time tiles while each keeps its beats. The readout, the metronome and **Chart analysis** (which now shows a rit or accel as one row) follow it. On by default (Features → **Tempo map**).

### Playback

- The **hitsounds** chip (or `Alt+H`) mutes the editor's hitsounds, PlaySound events included, without touching the game's volume. Every hitsound picker has a `▶` to listen.
- Autoplay pause and hiding the UI during autoplay now use the game's own editor settings; Features → **Autoplay pause** shows the same switches.
- Fixes: the autoplay icon no longer blinks back in while the corners are faded. In Play mode, editor notifications are centred and fade out instead of sticking partway on screen.

### Editor

- **Exclude tile selection from undo history** (Misc, on by default): `Ctrl+Z` goes straight to the last edit, and selecting tiles no longer wipes redo.
- File menu **backups**: **Back up .adofai only** or **Back up all files** copies the level as it stands, unsaved edits included; **Backup location…** picks the folder. Shortcuts sit in a gray column and the menu never truncates.
- **Key hints**: a key leaves the card once you've used it three times (**Show learned key hints again** in Keybinds), and toolbar tools show their key on hover.
- Settings rows explain themselves with a `?` badge and tooltip. Tabs, sidebar tabs and the unsaved-changes popup follow a language switch.
- Window edges and docked panel dividers show a resize cursor, and `Enter` confirms a confirmation popup.
- Fixes: the mouse wheel scrolls Sapphire's own lists the same way as the game's panels; they ran backwards on a plain wheel. Right-click menus open at the cursor the first time, and right-clicking another item moves the open menu to it. The decoration inspector's corner grip works.

### Multitrack

- **Multitrack is no longer experimental**: it works with **Experimental tools** off. Its **Multitrack: edit as track / back** key ships unbound (Keybinds → Tools).
- A **track editor** (**Edit multitrack**): the track swaps in as the level, so every game and Sapphire tool works on it, with the main track dimmed behind. **Back to main** writes it back as one undo step.
- **Press its hits on the main track** (on for new tracks): the track's beats become real presses, splitting main tiles with invisible midspins so nothing moves. Sapphire keeps them in sync when you press Play.
- **Create multitrack from selection** (or **from picked tiles**) moves the chosen main tiles onto a new track.
- Tracks get a hitsound, a position relative to the host tile or the camera, a tile animation (**Like the main track**, or custom **Start** / **End animation** presets), and layers above or below the main track. Flip, rotate and the tempo map carry hosted tracks along.

### Prism

- Prism windows wear the shared Prism suite look with Sapphire's accent, and follow PrismLib's animation duration and smooth-scrolling settings.
- `Ctrl+Z` in a Prism window undoes one step at a time again with other Prism mods installed.

## 1.0.0-a10

### Runs on ADOFAI 3.3.x and 2.9.8

- One download now works on **2.9.8**, **3.3.x** (the current stable build) and **3.4**. On 3.3.x Sapphire didn't load at all.
- If a game build is missing something a feature hooks into, only that feature turns off; the rest of Sapphire loads as usual.
- The settings panel opens on exactly `Ctrl+E`. On Linux, the game's open-editor shortcut `Ctrl+Shift+E` opened the panel as well.

### Updates

- Once an update has installed, a prompt offers **Restart now** or **Later**, with **Remember my choice**.
- Updating on Windows no longer fails on files the game keeps open. Unchanged files are skipped, and a PrismLib update that can't be replaced right away finishes on the next launch.
- The update notification uses Sapphire's font. It showed the game's own, which is unreadable at that size.
- Release notes in the Updates tab keep their blank lines around headings and lists.

### Editor

- **Drag a number field's label** to scrub its value: `Shift` for fine steps, `Ctrl`/`Cmd` for coarse, and middle-click resets it to the default. One drag is one undo step. Works in the event inspector and the tool palettes; fields holding a `$formula` are left alone.
- **Search ranks its results** in help, the event selector, the filter browser and settings: exact matches first, then prefixes, word starts and letters in order.
- Editor comments and other long-text fields get a multi-line box.
- While a Prism window is open, keys, `Esc` and the scroll wheel no longer reach the editor behind it. Sapphire's own panels stay clickable beside it.
- Pressing `Esc` to cancel a keybind capture no longer closes the window too.

### Experimental tools (off by default)

Turn on **Experimental tools** on the Features tab. Their keybinds ship unbound.

- **Patterns panel** — capture a tile's events, then write them as a **Train** (every N beats), a **Ramp** (fields moving start → end through an ease) or **Camera** pulses. **Retime** gives a free-angle run an even rhythm.
- **Tile menu** — hide / show a tile, and place a track segment.
- **Multitrack** — a decorative second track charted with the normal tile keys and played by two fake planets at its own BPM. It's saved inside the level, so the level plays without the mod.

### Prism

- An older PrismLib.UI in another mod's folder no longer takes precedence over a newer one; every copy is brought up to the newest.
- On ADOFAI 2.x, PrismLib stands Quartz down, since it breaks other mods' patches there.

---

## 1.0.0-a9

### Fixed: the camera stopped following the player in Edit mode

- On the first play-test of a session in Edit mode, cameras set to follow the player stayed put while the planets moved on, until one run in Play mode. Other camera motion was unaffected.
- The cause was the hidden hit error meter: Edit mode hides it, it never finished setting up, and every autoplay hit failed partway through — after moving the planet but before moving the camera. The meter now always has what it needs.

### Prism windows

- **`Alt+Shift+S`** (or `Ctrl+Shift+P`) opens the Prism settings window — the settings of every Prism mod you have installed, in one searchable place, including keybinds you can press to set.
- The shared debug window moves to **`Alt+Shift+D`** (`Ctrl+Shift+D` still works) and opens reliably on the first press.
- Both windows use Sapphire's colours, remember where you left them, close with `Esc`, and support `Ctrl+Z`.
- Scrolling over a Prism window or another Prism mod's panel no longer zooms the level behind it.

---

## 1.0.0-a8

### Effective BPM on the tile-angle readout

- The angle readout now reads `Angle 90° at 120 BPM (240 eff BPM)`: the tile's own pulse (its bpm after SetSpeed) and the rate it is actually hit at (bpm × 180/angle, so a 90° tile reads double). A multi-selection keeps its `Σ` and tile count after it.
- Toggle the bpm part in `Ctrl+E` → Features → **Effective BPM**. Both figures come from the timeline's chart walk, so with the event timeline off they fall back to the level's base bpm.

---

## 1.0.0-a7

### Script (new) — Level settings → Script

- **Runtime logic that plays in the unmodded game.** Variables (`flag`, `state`, `counter`), key handlers (`on key Up:`), `if` / `else`, conditions, `when` clauses and per-tile judgments (`on miss at 40:`) compile into ordinary events. The game's only runtime memory is its key → events table, which a key event can rewrite, so the script becomes a state machine on it.
- A **code editor** with line numbers, colouring and errors as you type; **Compile** writes the events, **Remove** clears them. `run tag` uses events you tagged as templates.

### Level variables (new) — Level settings → Variables

- Named values (`bpm = 180`, `beat = 60/$bpm`) and **`$name` formulas in any number field**. The event stores the result, so the level plays anywhere; the formulas are saved inside the level for editing and survive undo, copy/paste and the tray.

### Event tray (new) — `Tray` in the event panel

- A clipboard you can see: drag rows — or the whole selection, any mix of types — in as **folders**, open them to **edit events in place**, drag a folder or one event onto a tile (**Shift replaces** that tile's events).

### Audio window (new)

- Waveform with the level's beat grid, a **tempo curve** for the whole song, a **metronome** that follows it, an **offset suggestion** and **chart analysis** that sorts every SetSpeed into subdivision, magic shape or real tempo change.

### Event panel

- Click **selects**; the `▸` button with the event's icon **expands**. One event opens expanded; several select the first. **↑ / ↓** move the selection, rows slide open and closed.
- **Copy** confirms with a notification; **Ctrl+V replaces** the selected tiles' events, **Ctrl+Shift+V adds** on top.
- **Tab / Shift+Tab** move between fields; digits typed into a field no longer switch palette tools.

### Quick chart

- **`U` edits the selected tile's event** — one opens directly, several show a numbered list previewing every parameter. Opens centred; Esc keeps the tile selected.
- **`Shift+R` move tile**, **`Shift+O` hold**. Pads are optional (one opens when the mode turns on).
- Angle pad: Enter no longer places the run twice; runs after a mid-track corner start from the right heading.

### Editor

- The **tile right-click menu** works (it never opened), including Copy / Cut with an event filter for a single tile.
- **Sidebar tab rails and tear-off docking**; tabs are easier to see. **Decorations** has its own window.
- **Timeline**: lanes size independently, an audio track, and a smooth height drag.
- **Hover tips** on icon-only buttons. **Animation duration** from instant to slow. **Remove toolbar shortcuts** (on by default) frees the digit keys. Keybinds can include **Alt**.
- **Play mode** locks the path and hides the placement rings.

### Fixes

- The colour wheel shows the picked colour and opens beside its field. PlaySound's sound has its dropdown back.
- The filter manager opens on tiles without a filter event. Presets switch on the first click. The autoplay tip no longer flashes.
- Sidebar resize grips no longer draw over popups. English help showed lookup ids instead of sentences.

---

## 1.0.0-a6

### Play mode (new)

- The playtest mirror of Editor mode (`Ctrl+E` → Features): **autoplay off, no-fail on, timeline hidden, and every Sapphire surface hidden except the pitch overlay**. No-fail is optional — turn it off to feel the misses.
- Autoplay and no-fail are set when you switch the mode on and when a playtest starts, not every frame, so flipping autoplay mid-run still works. Mutually exclusive with Editor mode, which wants autoplay *on*.

### Settings, rebuilt

- **Four tabs** instead of one: **Features** (what Sapphire adds), **Keybinds** (every key on one screen, including the fixed ones), **Updates**, **Misc**.
- **Updates** shows installed vs latest side by side, a real progress bar, an **Install** button, and the release's **notes in the panel**.
- **UI scale** and **accent colour** are finally reachable — both were live settings with no control since the split.

### Smaller download

- **5.9 MB → 1.7 MB.** The old font bundle carried 19 fonts to use one; Sapphire now ships the two Paperlogy weights it actually needs. Upgrading removes the old bundle for you.

### Looks

- A **symbol font** rides every panel font, so arrows, ▲▼, ●○, ⚙ and ✓ render properly instead of borrowing metrics from the game's CJK font.
- **Real padlock icons** on the Hz tool's lock rows.
- The four tool palettes (Magic Shape, Track, Deco, Hz) share **one width, label column and button geometry** — their columns line up when docked side by side.

---

## 1.0.0-a5

### Hz tool (new) — toolbar `♪` or `Shift+F`

- **Chart by frequency.** Pick a note and a shape; the tool solves the BPM the run needs (`shape BPM = angle × Hz ÷ 3`) and writes the SetSpeed that makes it real.
- **Duration is exact** and takes priority over pitch — the tile count is a whole number, so reachable frequencies are quantised and the error is shown in cents.
- **Exact pitch** pads the remainder with a Pause, so duration *and* pitch can both be exact; with **Perfect circles**, so can a closed loop.
- **Full circle** builds a regular N-gon. **Laps** re-trace it, **Separate circles** spaces them with PositionTrack offsets you set, and **Suggest** picks the most accurate sides/laps for your duration.
- **Note picker** with configurable **EDO and tuning reference** (12-EDO, A4 = 440 by default).

### Angle pad

- Always one open in quick chart, top-right, with a **repeat count**, **clear**, and its own help page.
- The **swirl button** inverts the first tile's twirl for the *first repetition only*, without touching what you typed — so a repeated shape still closes.
- **Add to Shape Library** saves the run under *Non-repeating shapes*.
- **Ghost tile preview** of the run, here and in the Hz tool.

### Charting fixes

- **Angles came out inverted** — a `30` tap landed as a `330` beat, because the anchor's spin was read with the wrong sign. This changes angle-pad output.
- Shapes placed on a **twirled tile now mirror**, keeping their charters and beat.
- **Twirls are never stacked**: two on one tile cancel each other, so placement toggles instead.
- New shapes default to **one repeat**.

### Elsewhere

- **Rebindable keybinds** for quick chart, the tool slots and the Hz tool (settings ▸ Editor ▸ Keybinds).
- **Panel layout** can survive a restart (off by default).
- Scrolling over a Sapphire window no longer zooms the editor.
- Error text is readable again, and long runs place faster.

---

## 1.0.0-a4

### Decorations

- **Decoration inspector is its own window.** It used to render inline under the browser list, which reflowed the list on every selection and buried a particle's 35+ properties entirely.
- **Particles and objects are fully editable.** New rows for float pairs, Vector2 ranges, min/max gradients (mode, colours, stop lists) and the particle playback transport.
- Typed property values are no longer written back as strings — that was destroying particle values on any edit.
- Properties the game marks hidden are now shown. It hides them because *it* edits them in dedicated panels; Sapphire hides those panels, so 18 rows across 6 event types had no UI anywhere.
- Switching gradient mode backfills the empty slot, so the level still loads afterwards.
- The **browse** button now appears on every file property, including a particle's image path.
- Decoration target tags are listed in the event tree — collapsed and per-row — so they're readable without opening two dropdowns.
- Duplicate re-syncs the browser and inspector to the copy.

### Level settings

- **Artist approval status.** The verified-artist list is fetched on opening the Level tab; the approval chip shows the current artist's status with the game's own strings.
- **Artist autocomplete.** Typing in the artist field lists matching verified artists with their approval badge — the game's dropdown, on Sapphire's field.

### Events and timeline

- Bulk edit across a selection, with confirmation dialogs on destructive actions.
- Event groups can be deleted, and groups are visually distinct from single events.
- **Drag the timeline away.** Pull the height grip past its floor to fold the strip; pull back up to restore it.
- The tile-angle readout sums the angles of a multi-tile selection.
- The filter manager opens on any tile, including one with no filter event yet.
- The timeline's event tooltip no longer prints on top of a window you're working in.

### Windows and layout

- **Event presets are a real window** — dockable, resizable, scrolling — with a *Pin event presets* setting that keeps them up when the Inspector tool is off.
- **Vertical resize on the Magic Shape, Track and Deco palettes**, with a scrolling body so a dragged height sticks.
- Width now relayouts live while you drag, instead of catching up on release.
- Docked panels leave room for the timeline chips above the strip.
- The pitch bar keeps the screen edge; the left dock ends above it instead of covering it.
- **Key hints are a plain text overlay** — no window, no plate, nothing clickable. Context-aware, bottom-right, above everything except the difficulty dropdown.

### Toolbar

- **Icon set redrawn** on one stroke weight: a plain circle for circular path, an angle with its measure arc, an accordion for zip, a pentagon for the shape library, a magic circle for magic shape, a jointed path for track tools, a proper almond eye for the VFX toggle, and a lightning bolt for quick chart.

### Elsewhere

- Settings panel reorganised into feature cards and subpages, and fully localised.
- The game's own notification bar (audio device, calibration, cloud) routes through the editor splash instead of sliding over the toolbar.
- Removed: editor UI repositioning, and the update toast's preview.

---

<a name="한국어"></a>

| [English](#changelog) | 한국어 |
| --- | --- |

# 변경 사항

## 1.0.0-a13

**ADOFAI 3.3 이상이 필요합니다.** ADOFAI 2.9.8에서는 [1.0.0-a11](https://github.com/PrismMods/Sapphire/releases/tag/v1.0.0-a11)을 계속 사용하시기 바랍니다.

### 새로운 기능

- **MelonLoader 버전.** 이제 파일이 두 개입니다. `Sapphire-<version>.zip`은 Unity Mod Manager와 Celestine용, `ML-Sapphire-<version>.zip`은 MelonLoader용입니다. 둘 중 하나만 설치하시기 바랍니다.
- **이벤트 선택** (`G`): 여러 타일의 이벤트를 골라 한꺼번에 편집, 복사, 삭제할 수 있습니다.
- **이벤트 그룹:** 이벤트 선택에서 `Ctrl+G`(Mac은 `Cmd+G`)를 누르면 이름 있는 그룹이 됩니다. 그룹은 레벨에 함께 저장되며, Sapphire가 없어도 레벨을 열 수 있습니다.
- **레인 트랙:** 타임라인에서 레인 이름 옆의 화살표를 클릭하면 이벤트마다 지속 시간만큼 긴 막대로 표시됩니다.
- **레인 높이 초기화:** `Alt+L`이나 타임라인 확대 버튼 옆의 버튼을 누르면 모든 레인의 높이가 다시 같아집니다.
- **입력이 들어간 홀드의 손가락 수:** 멀티트랙 히트가 들어간 홀드를 최대 10개 키의 동시 입력으로 시작하게 할 수 있습니다. 홀드가 끝나기 전에 하나라도 떼면 죽습니다. Sapphire가 없는 플레이어도 동시 입력은 해야 하지만, 히트 무렵에 키 하나만 남기고 떼도 넘어갑니다.
- **필터 관리자:** 필터마다 현재 레벨에 적용한 작은 그림을 보여 주며, 분류, 즐겨찾기, 최근 사용을 제공합니다.
- **단계:** 뒤따르는 이벤트마다 같은 양을 더합니다. 예를 들어 회전을 0, 15, 30으로 만들 수 있습니다. **실험 기능 도구**를 켜면 타일 묶음에도 쓸 수 있습니다.
- **복사, 잘라내기, 붙여넣기, 삭제**를 타일, 이벤트 또는 둘 다에 적용할 수 있습니다.
- **로딩 화면** (macOS): 레벨을 불러오는 동안 Prism 로고와 막대를 표시합니다. Prism 설정(`Option+P`)에서 각각 끌 수 있습니다.
- **성능 설정:** 렌더링 해상도 낮추기, 대기 중 에디터 프레임 낮추기, 더 빠른 장식 이미지 불러오기.
- 설정 메뉴의 **단축키 변경**, 설정 검색에 Prism 설정 표시.

### 수정 및 개선

- 동타 도구의 **경로 따라**가 이제 타일마다 타이밍을 유지하므로, 경로가 꺾이는 방향은 달라질 수 있습니다. 회오리를 넣을 타일을 고를 수 있고, 결과가 흐린 타일로 미리 표시됩니다.
- 큰 레벨을 더 빠르게 편집할 수 있습니다. 바뀐 부분만 다시 만듭니다.
- 박자에서 벗어난 멀티트랙 히트가 들어간 홀드도 무지개색 선을 유지합니다. Sapphire가 이 선을 레벨 옆에 그림 파일(`sapphire-hold-….png`)로 저장하므로 레벨과 함께 공유하시기 바랍니다.
- 에디터 도구 하나에 문제가 생겨도 나머지 도구는 계속 작동합니다.
- `Esc`를 누르면 Sapphire 창이 하나씩 닫힙니다.
- 설정 파일을 교체할 수 없을 때도 설정을 저장합니다.

macOS의 ADOFAI 3.4.0에서만 테스트했습니다. 모드로 인해 게임이 충돌하거나 불안정해질 수 있습니다. 문제가 발생하면 모드 없이 실행하거나, 모드 로더를 다시 설치하거나, 모드 개발자에게 문의하시기 바랍니다.

---

## 1.0.0-a12

**ADOFAI 3.3 이상이 필요합니다.** ADOFAI 2.9.8에서는 [1.0.0-a11](https://github.com/PrismMods/Sapphire/releases/tag/v1.0.0-a11)을 계속 사용하시기 바랍니다.

**설정 키가 `Alt+E`로 변경되었습니다** (Mac은 `Option+E`). 기존 키는 `Ctrl+E`였습니다.

### 설정 메뉴

- 다른 Prism 모드 및 Celestine 로더와 동일한 디자인의 **새 설정 메뉴를 추가했습니다**. 기존 패널을 대체하며, 기능, 단축키, 업데이트, 기타 페이지 구성은 동일합니다.
- 기능을 타일로 표시하며, 설정에 마우스를 올리면 설명이 표시됩니다.
- **UI 크기**는 슬라이더를 움직이는 동안이 아니라 버튼을 누를 때 변경됩니다.

### 기타 변경 사항

- 업데이트 알림이 자동으로 닫힙니다. 다운로드 중인 알림은 제외됩니다.
- 숫자 입력란의 이름 위에서 마우스를 움직여도 크기 조절 커서가 유지됩니다.
- 7th Beat Games의 요청에 따라 게임 로그에 모드 사용 여부를 표시합니다.
- PrismLib 1.0.1과 Facet 0.2를 포함합니다.

macOS의 ADOFAI 3.4.0에서만 테스트했습니다.

---

## 1.0.0-a11

### 이벤트 패널

- **이벤트 패널**이 장식 브라우저 같은 파일 브라우저가 되었습니다. 이벤트 종류마다 아이콘이 하나씩 놓이고, 같은 종류의 이벤트가 여럿이면 스택이 됩니다. **보기: 목록**으로 종류별 목록을 쓸 수 있습니다. 이벤트를 누르면 그 설정이 별도 화면으로 열리고, `Shift` / `Cmd`/`Ctrl` 클릭이나 빈 곳에서 끄는 선택 사각형으로는 선택만 합니다. 오른쪽 레일에서 시각 효과 창과 묶인 **이벤트 설정** 탭입니다.
- 뒤로 버튼 대신 경로 막대(`#12 / Move Camera / 2`)가 생겼습니다. `←` / `→`로 다녀간 곳을 오가고 `↑`(설정 화면에서는 `Esc`도)로 한 단계 위로 갑니다. 설정 화면의 `3 / 12`에 번호를 입력하면 그 이벤트로 갑니다. 이벤트가 하나뿐인 타일은 바로 그 설정 화면으로 열립니다.
- **폴더**: `+ 폴더`는 선택한 이벤트를 폴더로 묶습니다. 행이나 아이콘을 끌어 순서를 바꾸거나, 폴더 안에 넣거나, `↑`로 밖으로 뺄 수 있습니다. 폴더는 레벨과 함께 저장되고, 이벤트를 복사하면 함께 복사됩니다.
- **검색**은 타일의 모든 폴더에서 입력한 단어가 모두 들어 있는 이벤트를 보여 줍니다.
- **여러 이벤트를 한꺼번에 편집합니다**. 이벤트를 선택하고 **편집**을 누르십시오. 값이 서로 다른 설정에는 `· 값이 다름`이 붙습니다. 바꾼 값은 **편집 적용**을 누를 때 바꾼 부분에만, 실행 취소 한 번으로 들어갑니다. 값이 다른 숫자 설정에는 **덮어쓰기** / **연산** 스위치가 있어 각 이벤트 자신의 값에 `+5`, `-5`, `*2`, `/2`를 적용합니다.
- 이벤트, 스택, 행을 우클릭하면 **비활성화** / **활성화**와 **설정 편집** 메뉴가 나옵니다. 비활성화된 이벤트에는 빗금 친 원 배지가 붙습니다.
- 이벤트에 마우스를 올리면 켜져 있는 설정과 그 값이 보이고, 묶음에 올리면 그 안의 이벤트 목록이 보입니다.
- 선택 막대가 항상 보이며, 이벤트 하나를 지울 때는 더 이상 묻지 않습니다. 설정 화면에서는 각 입력란이 이름 옆에 놓입니다.
- 텍스트가 JSON인 에디터 주석에는 **JSON 편집기로 열기**가 생깁니다. 줄 번호와 색이 있고 구문 오류가 난 줄을 표시하며, **들여쓰기** / **한 줄로** / **적용**(실행 취소 한 번)을 지원합니다. 긴 주석 입력란은 휠로 스크롤되고, 끝에 닿으면 휠을 다시 패널에 넘깁니다.

### 이벤트

- 이벤트 키가 게임과 같은 방식으로 동작합니다. 타일을 선택한 상태에서 `[` / `]`로 이벤트 카테고리를 넘기고(`Shift`는 처음 / 끝), 숫자 키는 그 이벤트로 바꾼 뒤 한 번 더 누르면 추가하며, `Alt+Backspace`는 선택한 타일의 이벤트를 모두 지웁니다.
- **타일당 SetSpeed 하나**: 두 번째를 추가하면 기존 이벤트가 선택되고, 붙여넣으면 붙여넣은 쪽이 남으며, Sapphire 도구는 속도 변경을 타일에 이미 있는 SetSpeed에 합칩니다.
- **인스펙터 창**: 이벤트 트레이와 프리셋 창이 인스펙터 도구를 켜면 열리는 창 하나로 합쳐졌습니다. 위에는 **이번 세션**(트레이의 폴더), 아래에는 **저장된 프리셋**이 있습니다. 폴더의 **저장**을 누르면 프리셋으로 남습니다.
- 복사 패널의 **일괄 편집**: 태그 필터에 `AND` / `OR` / `NOT`과 괄호를 쓸 수 있고, 바뀔 타일에는 주황색 고리가 표시됩니다.
- 태그 입력란, 일괄 편집 필터, 장식 검색에서 **태그 자동 완성**을 지원합니다. `Tab`은 첫 제안을 받고, 다시 누르면 다음 제안으로 넘어갑니다.
- 복사 패널의 **삭제**는 체크한 종류의 이벤트를 선택한 모든 타일에서 실행 취소 한 번으로 지웁니다. 복사 패널이 오른쪽에 도킹된 패널을 가리지 않고 그 옆에 놓입니다.

### 장식

- 장식 브라우저가 **Finder 같은 아이콘 보기**로 열립니다. 폴더 아이콘, 썸네일, `←` / `→` / `↑`가 붙은 경로 칸이 있고, 태그 묶음은 스택으로 보입니다. 보기 버튼으로 칸 이름을 파일명 대신 태그로 바꿀 수 있습니다.
- **직접 만드는 폴더**: **새 폴더**, **이름 변경**, **폴더 삭제**(안의 항목은 한 단계 위로 올라갑니다)를 지원하며, 폴더 위로 끌어 놓거나 **옮기기 ▾**로 옮깁니다. 폴더는 레벨과 함께 저장됩니다.
- 두 보기 모두 Finder처럼 선택합니다. `Shift`로 범위를, `Cmd`/`Ctrl`로 하나씩 고르고, 빈 곳에서 끌어 선택 사각형을 그리며, 화살표 키로 옮기고 `Enter`로 엽니다.
- 우클릭 메뉴나 `L` / `H`로 **잠그기** / **숨기기**를 합니다. 잠긴 장식과 숨긴 장식, 그리고 안의 장식이 모두 그런 폴더에는 배지가 붙습니다.
- **장식 인스펙터가 선택한 장식을 한꺼번에 편집합니다**. 값이 다른 설정을 표시하고, 바꾼 부분만 실행 취소 한 번으로 씁니다. 설정은 미리보기 아래에 여러 열로 놓입니다.
- 오브젝트, 텍스트, 파티클 장식의 썸네일이 실제 모습으로 그려집니다. 멀티트랙, 비트 드롭, 숨긴 미드스핀 오브젝트는 각자의 폴더에 모이며, **태그별 묶기**로 태그 폴더를 끌 수 있습니다. 장식은 왼쪽 레일에서 이벤트 다음 탭입니다.

### 필터

- **필터 관리자**가 타임라인의 FILTER 모드에 속합니다. FILTER에 들어가면 관리자가 왼쪽 사이드바에, **필터 설정**이 오른쪽 사이드바에 고정되고, 나올 때까지 다른 패널은 숨겨집니다.
- 열기만 해서는 필터 이벤트가 추가되지 않습니다. 타일에서 처음 필터를 고르면 이벤트가 추가되고, **+ 새 필터 이벤트**로 하나 더 추가합니다.
- **◉ 미리보기**는 선택한 타일에서 플레이 모드가 켜 둘 필터를 보여 줍니다. 켜져 있는 동안 목록의 필터에 마우스를 올리면 그 필터만 미리 봅니다.

### 시각 효과

- 오른쪽 레일의 **시각 효과 창**: 직접 손으로 만든 채보에서 추려 낸 카메라, 화면, 타일 효과가 준비되어 있습니다. 마우스를 올리면 선택한 타일에서 미리 보이고, 누른 뒤 타일을 우클릭하면 찍힙니다. 값은 그 타일에서 채보가 이미 가진 값에 상대적으로 적용됩니다.
- 누른 효과의 이벤트가 이벤트 패널처럼 목록으로 나옵니다. 편집한 내용은 **기본값으로 되돌리기**를 누를 때까지 그 효과의 기본값으로 남습니다.
- **차트 전체 불투명도 200%**: 과다 밝기 기법을 스위치 하나로 켭니다.
- **카메라 경로** 미리보기가 게임 자체의 카메라 코드로 에디터의 실제 카메라를 움직입니다. 노래도 함께 재생되며 **오디오**로 켜고 끌 수 있고, 기본값은 켜짐입니다.

### 차팅

- **동타** 도구 메뉴가 한 줄이 되었습니다. 모드, 방향(▲ / ▼, 소용돌이는 자동으로 추가됩니다), **키 수**, **각도**를 고릅니다.
- 새 동타 모드: **방향 뒤집기**는 길을 꺾는 꾸밈음 동타를 넣고, **방향 유지**는 뒤의 타일을 하나도 움직이지 않는 거의 동시의 겹친 타를 만듭니다. 여러 타일을 선택하면 각도 입력란이 있는 대화상자가 열립니다.
- **경로 따라**는 곡선의 모든 타일에 동타를 넣되 구간이 계속 곡선을 따라가게 합니다.
- **원형 경로**에 **동타 원** 모양이 생겼습니다. 2타 동타로 한 바퀴를 만들며, 입력하는 동안 동타마다 각도와 박을 보여 주고, **동타 간격**, **BPM 유지**, **반대로 휘기**를 지원합니다.
- **도형 라이브러리**: 기본 카테고리로 **곡선**, **동타 곡선**, **동타 다각형**, **셋잇단 3동타**가 생겼으며, 대부분 이하늘의 차팅 가이드에서 가져왔습니다. 기본 카테고리는 접힌 채로 시작하고, 도킹하거나 좁으면 라이브러리가 위아래로 쌓입니다.
- 여러 타일을 선택한 상태에서 게임의 뒤집기와 회전이 이벤트의 위치(MoveTrack, MoveCamera, MoveDecorations…)도 함께 돌리며, 실행 취소 한 번으로 되돌아갑니다. 기능 → **뒤집기 시 타일 위치 이벤트도 이동**이며 기본값은 켜짐입니다.
- 다중 선택 우클릭 메뉴의 **삭제 (안전)**, **소용돌이 추가**, **반복…**, **복제**, **이동**이 동작합니다. 안전하게 삭제한 타일은 **삭제한 타일 복원…**으로 되돌립니다.
- **타일 고르기**: 타일을 Option/Alt-클릭해 원하는 타일을 골라 둡니다. 이벤트 찍기, 붙여넣기, `Alt+Backspace`, 숫자 키 배치, 일괄 편집이 고른 타일 모두에 적용됩니다.
- **미드스핀 숨기기**(미드스핀이나 미드스핀이 든 선택을 우클릭): 미드스핀이 에디터와 플레이 모두에서 사라지며, 필요한 곳에는 대역 타일을 그려 트랙이 끊김 없이 이어져 보입니다. **미드스핀 보이기**로 되돌립니다.
- **비트 드롭…**(다중 선택 또는 고른 타일 메뉴): 고른 타일의 히트에 맞춰 노트가 떨어지는 레인을 만들며, **동타 줄**과 **파티클** 모드도 있습니다.
- 타일 각도 표시가 다음 박까지의 각도(`150° to next beat`, **다음 박까지 각도**로 켜고 끕니다)와 흔한 각도의 음표 기호(♩ ♪ ♬, 셋잇단, 점음표)를 채보에서 찾은 기준 템포로 보여 줍니다.
- **트랙 도구 · 장식 도구 · 마법진**: 모드마다 설명 한 줄이 붙고, 타일 범위가 선택을 따라가며, 결과 줄이 보이고, **시험 재생 ▶**은 변경을 적용해 재생한 뒤 멈추면 되돌립니다. 새 **계단** 트랙 도구가 생겼습니다. 마법진의 변경을 `Ctrl+Z`로 되돌릴 수 있습니다.
- 수정: 미드스핀 동타를 다시 조정하면 그 자리에서 다시 씁니다. 드르륵이 클릭한 타일에서 시작합니다. `Ctrl+F10` 이후나 다른 Prism 모드가 먼저 로드될 때 자유 각도가 동작하지 않던 문제를 고쳤습니다.

### 빠른 차팅 및 각도 패드

- **각도 입력을 각도 패드로**(기능, 기본값 켜짐): 게임의 각도 입력란이 구간을 미리 보여 주는 한 줄짜리 각도 패드로 바뀝니다. `Enter`를 누르면 선택한 타일 뒤에 배치합니다. **각도 입력 크기 고정**(기본값 꺼짐)을 켜면 레벨과 함께 확대되지 않고 한 크기로 유지됩니다.
- 각도 패드에서 `m`은 미드스핀을 뜻합니다(`90m 180`). 긴 구간은 줄을 바꿔 스크롤되고, `−`로 접으며, 화면 아래쪽 가운데에서 열립니다. 배치가 간결해져 배치 버튼은 입력란 옆에, 반복 횟수, **도형 라이브러리에 추가**, 상태 줄은 그 아래에 놓입니다.
- **`Shift+I` 홀드 + 추가타**: 홀드를 홀드 타일 사슬로 나누며, 추가타마다 새로 누르는 입력이 됩니다.
- 홀드가 있는 타일에서 `Shift+O`를 누르면 두 번째 홀드를 더하지 않고 기존 홀드를 바꿉니다. `U` 편집 창은 입력란에 커서가 있어도 `Esc`로 닫힙니다.

### 타임라인

- 모드 드롭다운 대신 항상 보이는 **EVENTS / CAM / DECO / FILTER** 탭이 왼쪽 아래 피치 막대 옆에 놓입니다(NORMAL은 EVENTS가 되었습니다).
- − / + 버튼이나 `-` / `=`로 확대·축소합니다. 편집/플레이와 히트사운드는 아이콘 칩이 되었고, `Alt+M`으로 편집 모드와 플레이 모드를 바꿉니다.
- 타임라인이 흐려지는 대신 화면 아래로 미끄러져 내려가고, 도킹된 패널이 그 자리를 채웁니다. 빠른 차팅에서는 모드 탭과 게임의 재생 버튼이 남고, 타임라인이 사라진 뒤 각도 패드가 아래에서 올라옵니다.
- Sapphire가 켜져 있으면 게임의 둥근 재생 / 되감기 버튼이 숨겨집니다(`Space`로는 여전히 재생됩니다).
- 수정: 카운트다운 시간이 분리된 레벨에서 파형이 맞게 놓입니다. **AUDIO** 버튼은 트랙이 보이거나 불러오는 중일 때만 켜지고, 꺼진 상태에서 누르면 설정을 끄는 대신 노래를 불러옵니다.

### 오디오 및 템포

- 분석 중에 에디터가 멈추지 않습니다. 진행률이 퍼센트로 표시되고, 노래가 바뀌지 않았으면 **다시 분석**이 디코딩을 건너뜁니다.
- 파형 위의 **온셋** 띠가 곡의 모든 어택을 약 5ms 이내로 표시하며 음 높이도 함께 보여 줍니다. 템포와 **오프셋 추천**이 앞 40초가 아닌 곡 전체를 읽고, 표시에 레벨의 피치 %가 나옵니다.
- **채보 도우미**(오디오 창의 **도우미** 또는 `Shift+U`): 다음 타일을 다음 온셋에 놓는 각도를 **배치** 버튼과 함께 보여 주고, 이 타일 뒤의 소리를 나열하며, **채보 오류 검사**로 온셋에서 벗어난 타일을 찾아냅니다.
- **템포 맵**: 노래의 템포를 점 목록으로 레벨에 저장합니다. **오디오에서**나 **채보에서** 만들고, 템포 레인에서 편집하며, **템포 변화 추가**로 리타르단도나 아첼레란도를 넣고, 적용하면 각 타일의 박은 그대로 둔 채 시간을 다시 맞춥니다. 각도 표시, 메트로놈, **채보 분석**(이제 리타르단도나 아첼레란도를 한 줄로 보여 줍니다)이 템포 맵을 따릅니다. 기능 → **템포 맵**으로 켜고 끄며, 기본값은 켜짐입니다.

### 재생

- **히트사운드** 칩(또는 `Alt+H`)은 게임의 음량 설정을 건드리지 않고 에디터 히트사운드를 끕니다. PlaySound 이벤트도 함께 꺼집니다. 히트사운드를 고르는 곳마다 미리 들어 보는 `▶`가 있습니다.
- 자동플레이 일시정지와 자동플레이 중 UI 숨기기가 게임 자체의 에디터 설정을 씁니다. 기능 → **자동플레이 일시정지**에 같은 스위치가 보입니다.
- 수정: 모서리가 흐려져 있는 동안 자동플레이 아이콘이 다시 깜빡이며 나타나지 않습니다. 플레이 모드에서 에디터 알림이 화면 중간에 걸려 있지 않고 가운데에 뜬 뒤 사라집니다.

### 편집기

- **타일 선택을 실행 취소 기록에서 제외**(기타, 기본값 켜짐): `Ctrl+Z`가 바로 마지막 편집으로 가고, 타일을 선택해도 다시 실행 기록이 지워지지 않습니다.
- 파일 메뉴 **백업**: **.adofai만 백업**이나 **모든 파일 백업**은 저장하지 않은 편집까지 포함해 에디터에 있는 그대로 레벨을 복사합니다. **백업 위치…**로 폴더를 고릅니다. 단축키는 회색 열에 놓이고 메뉴가 잘리지 않습니다.
- **단축키 도움말**: 세 번 쓴 키는 카드에서 빠지며(단축키 탭의 **익힌 단축키 도움말 다시 표시**로 되돌립니다), 툴바 도구에 마우스를 올리면 단축키가 보입니다.
- 설정 항목의 설명이 `?` 배지와 툴팁으로 바뀌었습니다. 언어를 바꾸면 탭, 사이드바 탭, 저장하지 않은 변경 사항 창도 바로 따라갑니다.
- 창 가장자리와 도킹된 패널의 경계선에 크기 조절 커서가 표시되며, 확인 창은 `Enter`로 확인합니다.
- 수정: 마우스 휠로 Sapphire 목록을 스크롤하는 방향이 게임 패널과 같아졌습니다. 일반 휠에서는 반대로 움직였습니다. 우클릭 메뉴가 처음에도 커서 위치에 열리고, 메뉴가 열린 상태에서 다른 항목을 우클릭하면 그 항목의 메뉴로 옮겨 갑니다. 장식 인스펙터의 모서리 크기 조절이 동작합니다.

### 멀티트랙

- **멀티트랙이 더 이상 실험 기능이 아닙니다**. **실험 기능 도구**를 꺼 두어도 동작하며, **멀티트랙: 트랙으로 편집 / 돌아가기** 단축키는 지정되지 않은 상태로 제공됩니다(단축키 → 도구).
- **트랙 편집기**(**멀티트랙 편집**)가 생겼습니다. 트랙을 레벨 자체로 바꿔 넣으므로 게임과 Sapphire의 모든 도구가 그대로 동작하며, 메인 트랙은 뒤에 흐리게 남습니다. **메인으로 돌아가기**는 실행 취소 한 번으로 트랙을 다시 써 넣습니다.
- **메인 트랙에서 히트 누르기**(새 트랙은 켜짐): 트랙의 박이 메인 트랙에서 실제로 누르는 입력이 됩니다. 보이지 않는 미드스핀으로 메인 타일을 나누므로 아무것도 움직이지 않으며, 재생을 누를 때 Sapphire가 동기화합니다.
- **선택한 타일로 멀티트랙 만들기**(또는 **고른 타일로 멀티트랙 만들기**)는 고른 메인 타일을 새 트랙으로 옮깁니다.
- 트랙마다 히트사운드, 호스트 타일이나 카메라 기준 위치, 타일 애니메이션(**메인 트랙과 같게**, 또는 **시작 애니메이션** / **끝 애니메이션** 프리셋을 쓰는 커스텀), 메인 트랙 위아래 레이어를 정할 수 있습니다. 뒤집기, 회전, 템포 맵 적용이 호스트에 붙은 트랙도 함께 옮깁니다.

### Prism

- Prism 창이 Sapphire의 강조색을 입힌 Prism 공통 디자인을 쓰며, PrismLib의 애니메이션 시간과 부드러운 스크롤 설정을 따릅니다.
- 다른 Prism 모드가 설치되어 있어도 Prism 창에서 `Ctrl+Z`를 누르면 다시 한 단계씩 되돌립니다.

## 1.0.0-a10

### ADOFAI 3.3.x 및 2.9.8 지원

- 파일 하나로 **2.9.8**, **3.3.x**(현재 안정 버전), **3.4**에서 모두 동작합니다. 3.3.x에서는 Sapphire가 아예 로드되지 않았습니다.
- 게임 버전에 어떤 기능이 연결할 대상이 없으면 그 기능만 꺼지고, 나머지는 평소대로 로드됩니다.
- 설정 패널은 정확히 `Ctrl+E`에서만 열립니다. Linux에서는 게임의 편집기 열기 단축키인 `Ctrl+Shift+E`를 눌러도 패널이 함께 열렸습니다.

### 업데이트

- 업데이트 설치가 끝나면 **Restart now**(지금 재시작) / **Later**(나중에)를 묻는 창이 뜨며, **Remember my choice**(선택 기억하기)를 지원합니다.
- Windows에서 게임이 열어 둔 파일 때문에 업데이트가 실패하지 않습니다. 바뀌지 않은 파일은 건너뛰고, 바로 교체할 수 없는 PrismLib 업데이트는 다음 실행 때 마무리됩니다.
- 업데이트 알림이 Sapphire의 글꼴을 씁니다. 이전에는 게임 자체 글꼴이 쓰여 그 크기에서 읽기 어려웠습니다.
- 업데이트 탭의 릴리스 노트에서 제목과 목록 주변의 빈 줄이 유지됩니다.

### 편집기

- **숫자 필드의 이름을 드래그**해 값을 조절합니다. `Shift`는 미세 조절, `Ctrl`/`Cmd`는 크게 조절하며, 가운데 클릭은 기본값으로 되돌립니다. 드래그 한 번이 실행 취소 한 번입니다. 이벤트 인스펙터와 도구 팔레트에서 동작하며, `$수식`이 든 필드는 건드리지 않습니다.
- 도움말, 이벤트 선택기, 필터 브라우저, 설정의 **검색 결과가 정렬됩니다**. 정확히 일치하는 항목이 먼저 오고, 그다음 접두어, 단어 첫머리, 순서대로 포함된 글자 순입니다.
- 편집기 메모처럼 긴 텍스트 필드는 여러 줄 입력 칸을 씁니다.
- Prism 창이 열려 있는 동안 키 입력, `Esc`, 스크롤 휠이 뒤의 편집기로 전달되지 않습니다. Sapphire 패널은 그 옆에서 계속 클릭할 수 있습니다.
- 단축키 지정을 `Esc`로 취소해도 창이 함께 닫히지 않습니다.

### 실험 기능 도구 (기본값 꺼짐)

기능 탭에서 **실험 기능 도구**를 켜십시오. 단축키는 지정되지 않은 상태로 제공됩니다.

- **패턴 패널** — 타일의 이벤트를 캡처한 뒤 **반복열**(N박마다), **램프**(필드를 가감속에 따라 시작 값에서 끝 값으로), **카메라** 펄스로 씁니다. **리타임**은 자유 각도 구간의 리듬을 고르게 맞춥니다.
- **타일 메뉴** — 타일 숨기기 / 보이기, 트랙 구간 배치를 지원합니다.
- **멀티트랙** — 일반 타일 키로 차팅하고 가짜 행성 두 개가 자체 BPM으로 연주하는 장식용 두 번째 트랙입니다. 레벨 안에 저장되므로 모드 없이도 레벨이 재생됩니다.

### Prism

- 다른 모드 폴더에 있는 오래된 PrismLib.UI가 더 새로운 버전보다 우선하지 않습니다. 모든 사본을 가장 새로운 버전으로 맞춥니다.
- ADOFAI 2.x에서는 Quartz가 다른 모드의 패치를 깨뜨리므로 PrismLib이 Quartz를 중지합니다.

---

## 1.0.0-a9

### 수정: 편집 모드에서 카메라가 플레이어를 따라가지 않던 문제

- 세션의 첫 편집 모드 플레이 테스트에서, 플레이어를 따라가도록 설정한 카메라가 행성이 움직이는 동안 제자리에 멈춰 있었습니다. 플레이 모드로 한 번 실행하면 그 뒤로는 정상이었습니다. 다른 카메라 움직임에는 영향이 없었습니다.
- 원인은 숨겨진 타격 오차 표시기였습니다. 편집 모드가 표시기를 숨기면서 초기화가 끝나지 않았고, 자동 플레이의 매 타격이 행성을 옮긴 뒤 카메라를 옮기기 전에 실패했습니다. 이제 표시기는 항상 필요한 값을 갖습니다.

### Prism 창

- **`Alt+Shift+S`**(또는 `Ctrl+Shift+P`)로 Prism 설정 창을 엽니다. 설치한 모든 Prism 모드의 설정을 한곳에서 검색할 수 있으며, 키를 눌러 단축키를 지정할 수도 있습니다.
- 공용 디버그 창은 **`Alt+Shift+D`**로 옮겼습니다(`Ctrl+Shift+D`도 계속 동작합니다). 처음 누를 때도 안정적으로 열립니다.
- 두 창 모두 Sapphire의 색을 쓰고, 마지막 위치를 기억하며, `Esc`로 닫히고 `Ctrl+Z`를 지원합니다.
- Prism 창이나 다른 Prism 모드의 패널 위에서 스크롤해도 뒤의 레벨이 더 이상 확대·축소되지 않습니다.

---

## 1.0.0-a8

### 타일 각도 표시의 체감 BPM

- 각도 표시가 `Angle 90° at 120 BPM (240 eff BPM)` 형태가 되었습니다. 타일 자체의 BPM(SetSpeed 적용값)과 실제로 치는 속도(BPM × 180/각도, 90° 타일은 두 배)를 함께 보여 주며, 여러 타일을 선택하면 `Σ`와 타일 수가 뒤에 이어집니다.
- BPM 부분은 `Ctrl+E` → 기능 → **체감 BPM**에서 켜고 끕니다. 두 값 모두 타임라인의 채보 계산에서 나오므로, 이벤트 타임라인을 끄면 레벨의 기본 BPM으로 대체됩니다.

---

## 1.0.0-a7

### 스크립트 (신규) — 레벨 설정 → 스크립트

- **모드 없는 게임에서도 동작하는 실행 중 로직입니다.** 변수(`flag`, `state`, `counter`), 키 처리(`on key Up:`), `if` / `else`, 조건, `when` 절, 타일별 판정(`on miss at 40:`)이 일반 이벤트로 컴파일됩니다. 게임이 실행 중에 기억하는 것은 키 → 이벤트 표뿐이고 키 이벤트가 이 표를 바꿀 수 있으므로, 스크립트는 그 위에서 동작하는 상태 기계가 됩니다.
- 줄 번호, 색 구분, 입력 중 오류 표시를 갖춘 **코드 편집기**를 제공합니다. **컴파일**은 이벤트를 기록하고 **제거**는 지웁니다. `run 태그`는 템플릿으로 태그해 둔 이벤트를 사용합니다.

### 레벨 변수 (신규) — 레벨 설정 → 변수

- 이름 붙은 값(`bpm = 180`, `beat = 60/$bpm`)과 **모든 숫자 입력란의 `$이름` 수식**을 지원합니다. 이벤트에는 계산 결과가 저장되므로 어디서나 플레이할 수 있고, 수식은 편집용으로 레벨 안에 함께 저장되어 되돌리기, 복사/붙여넣기, 트레이에서도 유지됩니다.

### 이벤트 트레이 (신규) — 이벤트 패널의 `트레이`

- 눈에 보이는 클립보드입니다. 행이나 선택 전체(종류가 섞여도 됩니다)를 **폴더**로 끌어다 넣고, 폴더를 열어 **그 자리에서 이벤트를 편집**하며, 폴더나 이벤트 하나를 타일로 끌어다 놓을 수 있습니다(**Shift를 누르면 교체**합니다).

### 오디오 창 (신규)

- 레벨의 박자 격자가 겹쳐진 파형, 곡 전체의 **템포 곡선**, 이를 따라가는 **메트로놈**, **오프셋 제안**, 그리고 모든 SetSpeed를 분할·마법진·실제 템포 변화로 분류하는 **채보 분석**을 제공합니다.

### 이벤트 패널

- 클릭하면 **선택**되고, 이벤트 아이콘이 있는 `▸` 버튼으로 **펼칩니다**. 이벤트가 하나면 펼쳐진 채로, 여러 개면 첫 이벤트가 선택된 채로 열립니다. **↑ / ↓**로 선택을 옮기며, 행은 부드럽게 열리고 닫힙니다.
- **복사**하면 알림으로 알려 주고, **Ctrl+V는 선택한 타일의 이벤트를 교체**하며 **Ctrl+Shift+V는 위에 추가**합니다.
- **Tab / Shift+Tab**으로 입력란을 이동하며, 입력란에 친 숫자가 더 이상 팔레트 도구를 바꾸지 않습니다.

### 빠른 차팅

- **`U`로 선택한 타일의 이벤트를 편집**합니다. 이벤트가 하나면 바로 열리고, 여러 개면 각 속성을 미리 보여 주는 번호 목록이 열립니다. 화면 가운데에 열리며, Esc로 닫아도 타일 선택이 유지됩니다.
- **`Shift+R`로 타일 이동**, **`Shift+O`로 홀드** 이벤트를 만듭니다. 패드는 선택 사항입니다(모드를 켤 때 하나 열립니다).
- 각도 패드: Enter가 더 이상 묶음을 두 번 배치하지 않으며, 트랙 중간 모서리 뒤의 묶음이 올바른 방향에서 시작합니다.

### 에디터

- **타일 우클릭 메뉴**가 동작합니다(한 번도 열리지 않았습니다). 단일 타일에서도 이벤트 필터로 복사 / 잘라내기를 할 수 있습니다.
- **사이드바 탭 레일과 떼어 내기 도킹**을 지원하며, 탭이 더 잘 보입니다. **장식**은 별도 창으로 열립니다.
- **타임라인**: 레인 높이를 따로 조절하고, 오디오 트랙이 생겼으며, 높이 조절이 부드러워졌습니다.
- 아이콘만 있는 버튼에 **호버 도움말**이 생겼습니다. **애니메이션 길이**를 즉시부터 느리게까지 조절합니다. **도구 모음 단축키 제거**(기본값 켜짐)로 숫자 키가 자유로워집니다. 단축키에 **Alt**를 넣을 수 있습니다.
- **플레이 모드**가 경로를 잠그고 배치 링을 숨깁니다.

### 수정

- 색상 휠이 고른 색을 보여 주며 입력란 옆에 열립니다. PlaySound의 소리 드롭다운이 돌아왔습니다.
- 필터 이벤트가 없는 타일에서도 필터 관리자가 열립니다. 프리셋이 한 번의 클릭으로 바뀝니다. 자동 재생 안내가 더 이상 깜빡이지 않습니다.
- 사이드바 크기 조절 손잡이가 더 이상 팝업 위에 그려지지 않습니다. 영어 도움말에 문장 대신 조회 ID가 보이던 문제를 고쳤습니다.

---

## 1.0.0-a6

### 플레이 모드 (신규)

- 에디터 모드의 반대편으로, 채보를 실제로 플레이하기 위한 모드입니다 (`Ctrl+E` → 기능). **자동 재생이 꺼지고, 노페일이 켜지며, 타임라인을 포함한 Sapphire UI가 음정 오버레이만 남기고 모두 숨겨집니다.** 노페일은 옵션이라 끄면 미스를 그대로 느낄 수 있습니다.
- 자동 재생과 노페일은 모드를 켤 때와 플레이를 시작할 때만 적용되므로 도중에 직접 바꾼 값은 유지됩니다. 자동 재생을 *켜는* 에디터 모드와는 서로 배타적입니다.

### 설정 개편

- 탭이 하나에서 **넷**으로 나뉘었습니다. **기능**(Sapphire가 더하는 것), **단축키**(고정 키를 포함한 모든 키를 한 화면에), **업데이트**, **기타**.
- **업데이트** 탭은 설치된 버전과 최신 버전을 나란히 보여 주고, 실제 진행 막대와 **설치** 버튼, 그리고 해당 릴리스의 **변경 사항**을 패널 안에 표시합니다.
- **UI 크기**와 **강조색**을 드디어 조절할 수 있습니다. 둘 다 분리 이후 조작 수단이 없던 설정이었습니다.

### 용량 감소

- **5.9 MB → 1.7 MB.** 기존 폰트 번들은 하나를 쓰려고 19개를 담고 있었습니다. 이제 실제로 필요한 Paperlogy 두 종만 포함하며, 업데이트하면 예전 번들은 자동으로 삭제됩니다.

### 모양

- **기호 폰트**가 모든 패널 폰트에 붙어, 화살표·▲▼·●○·⚙·✓가 게임 CJK 폰트에서 빌려온 어색한 크기 대신 제대로 표시됩니다.
- Hz 도구의 잠금 줄에 **실제 자물쇠 아이콘**이 들어갔습니다.
- 네 개의 도구 팔레트(Magic Shape·트랙·장식·Hz)가 **너비와 라벨 열, 버튼 형태를 공유**하여, 나란히 도킹했을 때 열이 정확히 맞습니다.

---

## 1.0.0-a5

### Hz 도구 (신규) — 툴바 `♪` 또는 `Shift+F`

- **주파수로 차팅합니다.** 음과 도형을 고르면 필요한 BPM(`도형 BPM = 각도 × Hz ÷ 3`)을 계산하고, 그 값을 실제로 만드는 SetSpeed까지 작성합니다.
- **길이는 정확히 맞으며** 음높이보다 우선합니다. 타일 수가 정수라 낼 수 있는 주파수가 띄엄띄엄해지며, 오차는 센트로 표시됩니다.
- **정확한 음높이**는 남는 시간을 정지(Pause)로 채워 길이와 음높이를 동시에 정확하게 만듭니다. **완전히 닫힌 원**까지 켜면 셋 다 정확해집니다.
- **완전한 원**은 정N각형을 만듭니다. **바퀴 수**로 다시 그리고, **원 간격 벌리기**로 길 위치 오프셋만큼 떨어뜨리며, **추천**이 지정한 길이에 가장 정확한 변 수·바퀴 수를 찾아 줍니다.
- **음 건반**과 함께 **EDO·기준 음높이**를 바꿀 수 있습니다 (기본값 12-EDO, A4 = 440).

### 각도 패드

- 빠른 차팅 중에는 항상 하나가 우측 상단에 떠 있으며, **반복 횟수**·**지우기**·전용 도움말이 있습니다.
- **소용돌이 버튼**은 첫 타일의 소용돌이를 *첫 회차에만* 반전하며, 입력한 표현식은 건드리지 않습니다. 그래서 반복되는 도형이 그대로 닫힙니다.
- **도형 라이브러리에 추가**로 묶음을 *반복 없는 도형*에 저장합니다.
- 묶음의 **미리보기 타일**이 표시됩니다. Hz 도구도 동일합니다.

### 차팅 관련 수정

- **각도가 뒤집혀 들어가던 문제** — 기준 타일의 회전 방향 부호를 잘못 읽어 `30` 탭이 `330` 박자로 들어갔습니다. 각도 패드의 결과가 이번에 바뀝니다.
- **소용돌이가 걸린 타일**에 도형을 놓으면 이제 상하로 반전되어, 각도와 박자가 유지됩니다.
- **소용돌이를 겹쳐 쌓지 않습니다.** 한 타일에 두 개면 서로 상쇄되므로 이제 토글합니다.
- 새로 만든 도형의 기본 반복은 **1**입니다.

### 그 밖에

- 빠른 차팅·도구 슬롯·Hz 도구의 **단축키를 다시 지정**할 수 있습니다 (설정 ▸ 에디터 ▸ 단축키).
- **패널 배치**를 재시작 후에도 유지할 수 있습니다 (기본 꺼짐).
- Sapphire 창 위에서 스크롤해도 에디터가 확대되지 않습니다.
- 오류 문구가 잘 보이고, 긴 묶음 배치가 빨라졌습니다.

---

## 1.0.0-a4

### 장식

- **장식 인스펙터가 독립 창이 되었습니다.** 이전에는 목록 아래에 인라인으로 그려져 선택할 때마다 목록이 밀렸고, 입자의 35개가 넘는 속성은 아예 묻혔습니다.
- **입자와 오브젝트를 전부 편집할 수 있습니다.** 실수 쌍, Vector2 범위, 최소/최대 그라디언트(모드·색상·색상 지점 목록), 입자 재생 조작 행이 새로 추가되었습니다.
- 타입이 있는 속성값을 문자열로 되돌려 쓰지 않습니다. 이전에는 편집할 때마다 입자 값이 망가졌습니다.
- 게임이 숨김으로 표시한 속성도 표시됩니다. 게임은 전용 패널에서 편집하기 때문에 숨기지만 Sapphire는 그 패널을 가리므로, 6개 이벤트 종류에 걸친 18개 행에 UI가 전혀 없었습니다.
- 그라디언트 모드를 바꿀 때 빈 슬롯을 채우므로 레벨이 정상적으로 열립니다.
- **찾아보기** 버튼이 모든 파일 속성에 표시됩니다. 입자의 이미지 경로도 포함됩니다.
- 장식 대상 태그를 이벤트 트리에 표시합니다. 접었을 때와 각 행 모두에 나오므로 드롭다운을 두 번 열지 않아도 됩니다.
- 복제하면 브라우저와 인스펙터의 선택이 사본으로 옮겨갑니다.

### 레벨 설정

- **작곡가 허가 상태.** 레벨 탭을 열 때 인증된 작곡가 목록을 불러오고, 게임의 문구 그대로 현재 작곡가의 상태를 칩으로 보여줍니다.
- **작곡가 자동 완성.** 작곡가 칸에 입력하면 조건에 맞는 인증 작곡가가 허가 배지와 함께 나열됩니다. 게임의 드롭다운을 Sapphire의 입력 칸에 옮겨 온 것입니다.

### 이벤트와 타임라인

- 선택 영역을 한 번에 편집할 수 있고, 되돌릴 수 없는 동작에는 확인 창이 뜹니다.
- 이벤트 그룹을 삭제할 수 있고, 그룹과 단일 이벤트를 눈으로 구분할 수 있습니다.
- **타임라인을 드래그해 숨깁니다.** 높이 손잡이를 최소 높이 아래로 더 끌면 접히고, 다시 위로 끌면 돌아옵니다.
- 여러 타일을 선택하면 타일 각도 표시에 각도의 합이 함께 나옵니다.
- 필터 이벤트가 없는 타일에서도 필터 관리자가 열립니다.
- 창 위에 마우스가 있을 때는 타임라인의 이벤트 툴팁이 그려지지 않습니다.

### 창과 배치

- **이벤트 프리셋이 정식 창이 되었습니다.** 도킹·크기 조절·스크롤을 지원하며, *이벤트 프리셋 표시 고정* 설정을 켜면 인스펙터 도구를 꺼도 계속 떠 있습니다.
- **도형·트랙·장식 도구 창의 세로 크기 조절.** 내용이 스크롤되므로 조절한 높이가 그대로 유지됩니다.
- 크기를 조절하는 동안 내용의 가로 배치가 실시간으로 따라옵니다. 이전에는 손을 뗀 뒤에야 반영되었습니다.
- 도킹된 패널이 타임라인 위쪽 칩을 가리지 않습니다.
- 피치 바가 화면 왼쪽 끝에 붙고, 왼쪽 도크가 그 위에서 끝납니다.
- **단축키 도움말이 단순한 텍스트 오버레이가 되었습니다.** 창도 배경도 없고 클릭도 가로채지 않습니다. 상황에 맞춰 오른쪽 아래에 표시되며, 난이도 드롭다운을 제외한 모든 요소 위에 그려집니다.

### 툴바

- **아이콘을 같은 굵기로 다시 그렸습니다.** 원형 경로는 단순한 원, 자유 각도는 각도 호를 더한 기호, 드르륵은 촘촘한 톱니, 도형 라이브러리는 오각형, 매직 셰이프는 마법진, 트랙 도구는 꺾인 경로, VFX 전환은 제대로 된 눈 모양, 빠른 차팅은 번개입니다.

### 그 밖에

- 설정 패널을 기능 카드와 하위 페이지로 정리하고 전부 번역했습니다.
- 게임 자체 알림 바(오디오 장치·보정·클라우드)가 툴바 위를 지나가지 않고 에디터 알림으로 표시됩니다.
- 삭제: 에디터 UI 위치 조정 기능, 업데이트 토스트 미리보기.
