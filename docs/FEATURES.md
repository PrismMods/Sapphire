| English | [한국어](FEATURES.ko.md) |

# Features

Sapphire is an editor-suite mod for **A Dance of Fire and Ice** (UnityModManager).
It layers a modern, tool-rich charting/VFX environment on top of the game's built-in editor.

This page is a running summary of what Sapphire does. It will be updated as features land.

---

## Getting started

- **Master switch** — the power button (top-right) gates the entire suite. Off = vanilla editor, with
  the button still there to turn it back on.
- **Settings** — `Alt+E`, or the shortcut you choose under Keybinds, opens the settings menu (skin accent, toggles, module options, search).
- **Manual** — the `?` button in the top bar opens the in-editor instruction manual.

---

## Toolbar tools

An Adobe-style toolbar replaces the event palette; thin dividers separate its tool groups and an
armed tool lights in the suite's muted accent. Digit keys
`1`–`0` pick the tools under the current selected category when nothing is selected; each cell has a hover tooltip.
The Events palette names the category it shows (or how many events a search found) above its list,
shows each row's digit key as a muted hint at the row's right edge, and lists the events you placed
lately from other categories under **Recently used** (this session, up to six). Its search box carries
a magnifier, like every Sapphire search box. With a tile selected, `/` jumps to that box and `Enter`
adds the top result to the tile; clicking a picked row again adds it too, or puts it down when no
tile is selected.

| Tool | What it does |
|---|---|
| **Circular path** | Build arcs / circles / stars as midspin sequences. |
| **Free angle** | Free-rotate a tile by dragging (hold **Left-Alt** or arm the tool; an Alt-click *on* a tile picks it instead); right-click stays free for the tile menu. |
| **Pseudo (동타)** | Turn a tile into a beat-neutral pseudo (single-click or multi-select batch), with midspin/twirl constructions and retune. One-row menu: mode (Flip direction / Keep direction / Insert / Midspin / Along path), side (▲ Upwards / ▼ Downwards), Keys, Angle (one number or a per-tap list, ▾ presets). The other side adds a Twirl on the tile and, unless the mode flips direction, one back on the tile after the pseudo, so later tiles keep their spin and timing; a tile that turns keeps its own side. A Twirl that lands on a SetSpeed of ×1.5 or more (either way) gets a warning. |
| **Camera path** | On-screen FreeCamera path overlay: click-inspect keyframes; ▶ preview and play-all (with beat gaps) move the editor's real camera through the moves with the game's own camera code, with the song playing alongside (**Audio**, on by default), then put it back. |
| **Zip** | Replace a tile with a zip: 360° total split evenly across N keys (min 4) |
| **VFX preview** | VFX only mode — hides all UI (including the game's) to preview visuals; persists into play mode, ESC to exit. |
| **Inspector** | Eyedropper: left-click captures a tile's events, right-click pastes onto tiles. The copy panel also works as a paste filter. |
| **Quick chart (Q)** | Toggle fast in-place charting mode (see below). |
| **Shape library** | Dockable palette of reusable shapes (see below). |
| **Hz tool (♪)** | Chart by frequency, with a note picker (see below). |

Other QoL tools:

- **Selective copy + mirror** panel (multi-select, top-right, beside any panels docked on the right) — copy multiple tiles, mirror geometry.
  Its `Delete` button removes the checked event types from every selected tile in one undo step.
- **Flip and rotate turn the events too** (Features → **Flip moves tile-position events too**, on by
  default) — the game's own flip and rotate of a multi-tile selection (`Ctrl+L`, `Ctrl+Shift+L`,
  `Ctrl+,`, `Ctrl+.`, `Ctrl+/` and the selection menu's buttons) also turn the `position` /
  `positionOffset` of the selected tiles' events (PositionTrack, MoveTrack, MoveCamera,
  MoveDecorations…), in the same undo step. A single selected tile is left as the game flips it.
  Multitracks hosted on a selected tile flip or turn with it about their host: their position, fake
  tiles, planets' spin and the track's own events follow, and their timing stays as it was (a mirror
  spins the other way round, as a mirror image does). *Edit as track* still opens the track the way it
  was built, tile 0 entered moving right.
  The copy panel's **Mirror** buttons always do this, setting or not, and **Preserve beats** adds a
  twirl on the first tile. With Quartz's *Adjust Position Track when flipping / rotating* on, Quartz
  keeps turning PositionTrack and Sapphire turns the rest; with Quartz's *Use a custom rotation
  angle* on, the 90° rotations are left to Quartz.
- **Event panel** — a file browser for the tile's events, like the decoration browser. The icon
  view (the default) shows each event type as an icon, and a type with several events as a stack
  (`Move Camera  ×3`) that a click opens into its events; `View: List` switches to the type
  list, where a click opens and closes a type's row in place. Twirls come last. A click on an event
  opens its settings on a page of their own; `Shift` / `Cmd`/`Ctrl`-click and a drag from empty
  space (a selection rectangle) select instead; selecting a stack or a type's row that way selects
  every event in it, and they stay selected when you then open it. Right-clicking an event, a
  stack or a row selects it (unless it is already in the selection) and offers **Disable** /
  **Enable** (one undo step for all of them) and **Edit settings**. A switched-off event, and a
  stack whose events are all off, carries a slashed-ring badge, like the decoration browser's
  lock and hidden badges. Opening a stack or a type's
  row that isn't selected selects none of its events.
  Hovering an event shows what it changes (each setting it has on, with its value); hovering a
  group lists its events that way, a few settings each. The path bar on top reads `#12 / Move Camera /
  2`: `←` / `→` step through the places visited and `↑` (or `Esc` on a page) goes up one level.
  `↑` / `↓` step through the tile's events while no text field has the keyboard. A tile with a
  single event opens straight on its settings, and stays there until you go up (`↑` or `Esc`).
  A page starts
  with `3 / 12`: type a number into it to go to that event, or step with `▲` / `▼` beside it.
  The selection bar (`N selected · Edit · Copy · Delete`, Delete in red) always shows, its buttons
  faded while nothing is selected; Delete asks first only for more than one event.
  **Folders**: `+ Folder` makes a folder at the level shown, holding the selected events; a
  click opens it, and inside it a row renames it or deletes it (its events stay, one level
  up). A level shows its folders first, then its events. **Drag to reorder**: drop a row or icon
  on another to move it in front of that one, on a folder to move it in, on `↑` to move it out of
  the folder shown, or on empty space to move it to the end. A folder is a run of the tile's
  events between two editor comments, so it saves with the level and comes along when the tile's
  events are copied. **Search** (the field under the path) shows the tile's events, from every
  folder, whose name, type, tags or values contain every word typed; it applies on Enter.
  A long text field (an editor comment) scrolls with the wheel
  while the pointer is on it, and past its top or bottom the wheel scrolls the panel again. An
  editor comment whose text is JSON gets `Open in JSON editor` on its page: a window with line
  numbers and colours that marks the line a parse error is on and says where, with `Indent`,
  `Minify` and `Apply` (one undo step; closing the window applies too).
  `Alt+Backspace` deletes every event on the selected tile(s) and keeps the tiles. It is the
  **Event settings** tab on the right rail, grouped with the VFX window: one of the two shows at a
  time, and its tab reopens it after `×`.
- **One SetSpeed per tile** — adding a second one selects the existing one instead, a paste keeps
  the pasted one, and Sapphire's tools fold their speed change into the tile's own.
- **Select events** (`G`, or **Select** in the timeline's header) — clicks add events to a selection
  or take them out, on any number of tiles. A tile stands for all its events (`Shift`+click takes
  everything up to that tile), a timeline mark or an event panel row for that event, and dragging
  over empty timeline boxes marks. The bar counts what is picked and has **All types** (limits what a
  click takes), **Group**, **Edit** (the settings the picked events share), **Copy**, **Delete** and
  **Done** (`Esc`). Pasting such a copy onto a tile keeps the distances between the events. While the
  mode is on, the game neither selects a second tile nor drags tiles, and the keys that place tiles
  do nothing.
- **Event groups** — `Ctrl/Cmd+G` in Select events makes the picked events a named group. Groups are
  listed in the **Event groups** tab on the right rail and drawn as named bars above the timeline's
  lanes; clicking either picks the whole group (`Shift` adds it). The list turns a group's events on or
  off, edits their shared settings, renames, adds or takes out the picked events, ungroups, deletes,
  and hands the group to the Ramp's **Step** mode. A pasted copy joins its group. On each tile a group
  is a folder in the event panel: a run of events between two editor comments carrying the group's id,
  so it saves with the level, the level opens without Sapphire, and no event changes its place. Groups
  can nest and overlap.
- **Filter manager** — the game's 207 `SetFilterAdvanced` filters, each drawn on a small picture of
  the current view (**Pictures** turns that off), with buttons for what they look like (Blur, Glitch &
  TV, Color, Distort, Edges & comics, Light, Weather, Film, Pixel), **★ Favorites** and **Recent**.
  The search looks in names, looks and settings. Above them are the tile's filter events, each with
  its length and whether it turns its filter on or off; their settings are in a second panel. It
  belongs to the timeline's FILTER mode: entering FILTER pins the manager to the left sidebar and
  **Filter settings** to the right sidebar, each the only tab on its side (no `×`, no dragging them
  out), and hides the event palette, the decoration panel and the event settings panel. Leaving FILTER
  closes both and brings every one of them back as it was; other modes never
  touch the layout. The Events palette and a filter event's page in the event panel open it too,
  switching the timeline to FILTER. It follows the tile selection. Opening it adds
  nothing: a click on a filter applies it to the highlighted event, or to every filter event picked in
  Select events, with the filter's default settings; on a tile with no filter event it
  adds one first. **+ New filter event** adds another, **×** on a row deletes it, and **Filter settings**
  on the right edits the event's fields and the filter's own settings: a slider over the game's range
  shows the change while it is dragged, `↺` goes back to the default, and an empty field keeps the
  value the filter already has. **◉ Preview** shows,
  in the editor, the filters play mode would have on at the selected tile (every filter event up
  to that hit, at its end value); it follows the selection and edits, and turns off when the
  manager closes. Hovering a filter in the list, with Preview on or off, shows that filter alone, with
  the highlighted event's settings, like the VFX window's hover previews; moving off it goes back.
- **Event presets** — save named bundles of events and stamp them back: the **Saved presets** half
  of the Inspector window (see *Inspector window* below).
- **Track tools · Deco tools · Magic Shape** (ports of MappingHelper and MagicShapeMultiply) — a line
  under the mode tabs says what each mode does. Selecting 2+ tiles in the editor fills every tile range in
  the open window (typed numbers stand until the selection changes; Generate's *after tile* follows the
  last selected tile). After **Apply** the status line counts what changed (events, decorations, tiles,
  tile angles) and on which tiles. **Try ▶** beside Apply applies the change, plays from the range's first
  tile, and undoes it when you stop playing — press Apply to keep it. Try leaves Lyrics' rendered PNGs in
  the level folder; Extract has no Try.
- **Track tools → Stairs** — breaks a straight run into steps, the way TAKIO does its `30 210` runs: a
  PositionTrack offset (default 1.5, 0.75) on every Nth tile of the range (default 6), carried onward.
  The range's first tile stays put; applying again rewrites those events instead of stacking.
- **Flip direction** (pseudo tool mode, a grace note: click the selected tile, or select several and press Enter or right-click → *Pseudos…* for a dialog) — splits the tile's beat into a quick chord, the way
  charters drop one into a straight line: Keys hits the pseudo tool's tap angle apart (30° by default; 15 /
  22.5 / … from the pseudo menu, or the dialog's own angle field), the last new tile sweeping the rest, so at
  2 keys `180` becomes `30 150`.
  Each short sweep is a hairpin, so an even run turns the path around: the rest of the chart turns with it
  and every later tile keeps its timing. Needs an even Keys count and Keys × angle under 180°. When the
  grace would open on the other side from the menu's ▲/▼, a Twirl is toggled on the tile, which puts it on
  the mirror side and mirrors the rest of the chart. Skips the first tile, midspins and tiles whose sweep is
  not wider than all the gaps.
- **Keep direction** (pseudo tool mode, a stack, used like *Flip direction*) — turns the tile into a near-instant stack, as in
  Kisaragi: N presses land where the tile's one hit was, hairpins the pseudo tool's tap angle apart (its Keys
  count is the number of presses; 8 keys at 0.1° gives `179.9 359.8 … M 315`). An odd run of hairpins
  closes on a midspin, and a last tile keeps the old facing and sweeps what is left, so nothing after the
  tile moves or shifts in time. 2 keys at 30° gives the `30 M 150` midspin grace.
- **Along path** (pseudo tool mode: click the selected tile, or select a run and press Enter or right-click → *Pseudos…* for a dialog) — puts a
  pseudo `a` (the Angle box) after every tile without changing any timing: a tile that sweeps `S`
  becomes `a`, `S − a`, so four 90s with 30° pseudos play 30 60 30 60 30 60 30 60. The same sweeps
  can be laid out several ways depending on where the Twirls go, so the dialog offers **Twirls**:
  *All* (both tiles of every pair), *Pseudos* (only the pseudo), *Tiles* (only the original tile) or
  *None*, plus **Twirl on the first tile** for the run's first tile. Twirls already on the picked
  tiles are replaced by the layout's. Tiles after the run turn with it and keep their own sweeps (a
  Twirl on the tile after the run puts its spin back when needed), so the rest of the level keeps
  its timing too, though its path may point another way. The preview shows the pair and which
  tiles it skips and why (the start tile, the level's last tile, midspins, or a pseudo angle not
  under the tile's sweep). A single click uses the dialog's last layout. While the dialog is open,
  translucent ghost tiles show the run it would make (and a few tiles after it) for the current
  angle and layout, and the dialog follows the selection: select another range and it updates.
  The batch dialog no longer pops up on every multi-selection: select the tiles, then press
  **Enter** (pseudo tool on) or right-click → **Pseudos…**. After applying, the game's own floors are
  read back and any pair that doesn't add up to its tile's sweep is written to `SapphireLog.txt`.
- **VFX window** — a tab on the right rail (drag it off or onto the left rail like any rail panel)
  with a search box at the top (it filters as you type, by name, description or group) and ready-made camera, screen and tile effects distilled from charts that build them by hand: zoom kick, kick sway, zoom breathe, elastic tilt
  settle, wind-up release, freeze-frame tile lock, flash zoom-out drop, impact, section drop, filter
  kick loop, approach blink + streak, twist reveal, exit trail and slash reveal. Tile effects act on the stamped
  tile and the next few: rainbow pseudo (a chord tile stretches in over-bright with a rainbow neon
  cycle and bursts into a beam on the hit), over-bright from here (200% opacity), staggered pop-in,
  staggered rise (200%), spin-in, rainbow section, hit flash, beam burst, neon burst, side beam and
  fade in ahead (from INVERSION's and TAKIO's charts). Hovering one plays it
  at the selected tile (or the one nearest the view centre) on a loop, without touching the level:
  camera, tile moves, flashes and shakes show; filters, bloom and recolours don't, and a moved tile's
  icon hides while it plays. A click loads one into the Inspector; right-click tiles to stamp it. The
  click also opens the effect's events below it as editable rows: an edit stays as that effect's
  default, for the preview and every stamp, until **Reset to stock**. Timing rides on each event's angle offset, so an effect
  keeps its rhythm on any tile. Values are relative to what the chart already has at the stamped
  tile: zoom and tile scale and opacity multiply, rotation and position add, and a lock-then-release
  hands the camera back in the mode it found it. **Whole chart at 200%
  opacity** at the top is the over-bright trick as a switch: one instant MoveTrack on the first tile
  draws every tile at 200%, and switching it off takes that event out again.

---

## Timeline & camera

The bottom-docked **event timeline** puts events on a song-time axis with a playhead, scrub,
zoom (the − / + buttons, the `-` / `=` keys while the timeline is open, or Ctrl/Cmd + wheel over the
strip; the plain wheel pans when zoomed in), transport controls, and a mode cluster.

- **Lanes** — drag the thin line under a lane's name to change that lane's height; the strip keeps
  the height you set when you switch modes. Click a lane's name to show only that lane (it fills the
  strip and its name stays lit); click it again to bring every lane back. Each mode (EVENTS / DECO /
  FILTER) remembers its own solo lane until the game closes. The one-lane view keeps its own
  heights: making the strip or the lane taller there leaves the all-lanes view as it was, and coming
  back to one lane brings that height back. The **☰** button beside the zoom buttons (or `Alt+L`,
  rebindable) puts every lane of the current view back to the default height, so they are all equal
  again.
- **Event chips** — the selected tile's events show as chips above the level, under the angle
  readout. Hover a chip to read that event's properties; click it to open that event in the event
  settings.
- **Lane tracks (EVENTS)** — click the small arrow left of a lane's name to open that lane into
  tracks under it; click it again to close them. While open, the lane's own row shrinks to its name
  and arrow and draws no marks, and the tracks share the height the lane had. Each event type in the lane gets its own named
  track, and every event is drawn as a bar as long as it lasts: it starts at the tile plus the
  event's angle offset and runs for its duration. Events of one type that overlap in time get extra
  tracks, so no bar covers another. An event with no duration is a thin tick; Hold, Pause and Free
  Roam span their whole tile. Click a bar to select its tile and open that event, as clicking a mark
  does; in **Select events** a click picks that one event and the box picks every bar it touches.
  Twirls stay hidden, as in the lane itself. Lanes stay open until the game closes. A lane shown
  alone (click its name) is always open and has no arrow; bringing every lane back returns each
  lane to how you left it. Dragging the
  line under an open lane makes its tracks taller or shorter. With very many tracks open they get
  thinner so the strip still fits its share of the screen.

- **Transport / mode cluster** — play/scrub; the timeline's mode tabs (**EVENTS / CAM / DECO /
  FILTER**) stay reachable with the strip folded away or in quick chart. Clicking one while the strip
  is folded opens it. Entering FILTER mode pins the filter manager to the left sidebar and its
  settings to the right on the selected tile, and hides the event palette, decorations and event
  settings until you leave it.
  While Sapphire is on, the game's own round play and rewind buttons are hidden (Space still plays).
- **Camera keyframe timeline (CAM)** — a proper workspace for `MoveCamera`:
  - Property lanes: **Position / Rotation / Zoom**; tween bars from start+duration beats.
  - **Ease picker** — grid of eases with live-plotted curves (right-click a keyframe).
  - **Custom bezier** — two draggable control points; decomposed into Linear segments on apply.
  - **Graph editor** — AE-style value-over-time graph (tabs X/Y/Rotation/Zoom), diamonds you
    can select / value-drag / retime / right-click for eases; musical-beat X axis, own zoom/pan.
  - Keyframe **drag to retime**, inline inspector row, X·Y link toggle, split-on-retime.
- **Deco / Filter modes** — lanes per decoration tag / per active filter, for quick navigation.

---

## Quick chart mode (`Q`)

A fast, tool-less charting mode. While on, the timeline hides (the mode chips and the game's own
play controls stay on screen) and these keys are live
(gated to the editor, not typing). **Every key below is rebindable** — settings ▸ Keybinds:

| Key | Action |
|---|---|
| `I` | Toggle a **twirl** on the selected tile(s). |
| `O` | **Set speed** — prompt (BPM or Multiplier) → SetSpeed event. |
| `[` / `]` | **Halve / double** the selected tile's SetSpeed value. |
| `Shift+P` | **Pause** — prompt beats → Pause event. |
| `Shift+L` | **Tile location** — prompt X/Y → PositionTrack event. |
| `Shift+R` | **Move tile** — prompt beats + X/Y → MoveTrack event on the selected tile. |
| `Shift+O` | **Hold** — prompt duration → Hold event. |
| `Shift+I` | **Hold + extra hits** — prompt hold length, first hit, spacing and lane (beats). The hold is cut at each extra hit into a chain of Hold tiles after the selected one: each extra hit is a fresh press that carries the hold on, so letting go of the earlier key is safe. Lane `1` also draws the hits on a multitrack lane beside the hold (gaps up to 2 beats). |
| `U` | **Edit** the selected tile's event: one event opens its parameters; several open a numbered list previewing every parameter (pick with `1`–`9` or a click). `Enter` applies and closes, `Esc` closes, `Tab` moves between fields. |
| `Shift+G` | **Angle pad** — a floating field that appends a whole run of tiles. `−` in its header folds it to the title bar. |
| `Shift+K` | Toggle quick chart mode itself (works while the mode is off). |
| `Shift+F` | **Hz tool** — charting by frequency (see below); works with the mode off too. |

### Angle pad syntax

Space-separated **relative** angles (charter convention: `180` = straight, `90` = quarter turn):

- **Math** per token — `180-30`, `360/8`, `2*45`.
- **Twirl** — a trailing `t` twirls that tile: `30t 30t 180`.
- **Midspin** — a trailing `m` follows that tile with a midspin: `90m 180` (`90tm` does both).
  A run with midspins can't be stored as a shape.
- **Group repeat** — parenthesise and multiply: `(30t 150 180 180 180)*4`. Groups can nest.

`t` and `m` are the only letters the field takes; other letters are ignored as you type. A long run wraps
onto more lines and scrolls, with a scrollbar once it outgrows the field (resize the pad taller
for more room).

**Angle pad as angle input** (Features, on by default): in the editor's own angle-input mode (the
round button at the bottom right of a selected tile swaps the letter pads for an angle field), the
game's field and its create / create-midspin buttons give way to a one-line pad in the same spot.
It takes the whole syntax above, previews the run as ghost tiles, and `Enter` (or ↵) places it
after the selected tile and keeps the text. Focus goes back to the tile, as with the game's own field,
so `Backspace` deletes the tile and the next `Enter` places the run again. The bin
clears the field and the swirl flips the first tile's twirl, as on a floating pad. A
red border means the expression doesn't parse. Works with quick chart off. The pad zooms with the
level like the game's own field; **Fixed-size angle input** (Features, off by default) keeps it one
size on screen instead.

Angle pads **are duplicable** (each keeps its own value as a scratch preset) and draggable.
Turning the mode on opens a pad at the **bottom centre** of the screen, just above the timeline. Every pad can be closed, including the last; `Shift+G`
opens a new one.

**Swirl button — invert the first tile's twirl, first repetition only.** It does *not* edit what
you typed. A twirl in the expression is part of the **shape**: `30t 30t 120t` is a unit whose three
twirls make it close, so rewriting it to `30 30t 120t` would change every repetition and the run
would stop being that shape. What the toggle says is narrower — the path already enters turning the
right way, so the leading twirl is redundant *this once*. That's a property of the entry, not of the
pattern, so it can only apply to the first pass. Lights up while it's on.

**Ghost preview** — the run the pad would place is drawn ahead of the selected tile at half
alpha, updating as you type. The **Hz tool** shows the same preview for its own run; when its
panel is open it takes over the ghosts, since two panels competing for them every frame would
just thrash. It walks the same spin rules the builder does, so it can't disagree
with what Place produces. Ghosts are chained only to each other rather than to the surrounding
real tiles (MSM's fake-floor preview edits its neighbours; that would leave the live track drawn
wrong for as long as a pad is open), so the seam at the anchor is a hair off. Capped at 200 tiles.

**`× n` repeat count** — lays the expression down *n* times. Hover it for **▲▼ nudge arrows**. Deliberately separate from the
`(…)*n` group syntax: baking the repetition into the text would make the `t` button flip the first
tile of *every* copy, whereas as a count the expression stays one **unit**, so flipping its leading
twirl costs only the first pass — which is the point when the path already enters turning the way
you want. The spin carries across repetitions, so the rest continue correctly from there.

The bin at the field's top-right **clears** it, and **`?`** in the header opens the pad's help page.
Place sits beside the field; under it are the repeat count, **Add to Shape Library** and a status
line. The syntax hint sits in the empty field.

**Add to Shape Library** — the grey button beside the repeat count saves the pad's expression (repeats
included) into the shape
library's **From Angle Pad** category with a repeat of 1, since a pad expression already
spells out the whole run (`(…)*n` groups are flattened before saving).

---

## Hz tool (♪ toolbar cell · `Shift+F`)

Chart by **frequency** instead of by angle. A tile of charter A° lasts `A/180` beats, so at B BPM:

```
H = 180·B / A     hits per minute        A = 180·B / H = 3·B / F
F = H / 60        hits per second (Hz)   H = F · 60
```

A 20 Hz buzz at 175 BPM is `3 × 175 / 20` = **26.25°** per tile.

There are **two BPMs**, and the difference is the whole tool:

- **Shape BPM** is the tempo the run has to play at, and it's an **output**: pick the note and
  the angle the shape needs, and `shape BPM = angle × Hz ÷ 3` follows. You don't know it in
  advance — the tool tells you. A 20 Hz buzz on a 16-sided circle needs 1050 BPM.
- **Base BPM** is what the chart is already at (level BPM × the anchor tile's speed), detected
  from the selection. Its **padlock pins it** so it stops mirroring the selection (typing a value
  pins it too — a base BPM the next click silently wiped would be a trap). It never feeds the pitch maths; it does two jobs — it's the denominator of
  the **SetSpeed** shown beneath it, and the clock the run's length is quoted in
  (`beats = tiles × base BPM ÷ (60 × Hz)`, i.e. tiles/Hz seconds in section beats).
- **Hz / angle / shape BPM are bound by one equation**, so two of the three are free. Each row
  has a **padlock**: the locked value is held and, with nothing locked, the shape BPM absorbs
  every edit. Lock the shape BPM (for "this is all the speed I have") and the angle moves
  instead. Hits-per-minute is Hz × 60 and tracks either.
- **Exact pitch (pad with a pause)** makes duration *and* pitch exact at once. They only
  conflict because the tile count is a whole number, so a **Pause** event absorbs the remainder:
  the run is deliberately floored short, plays at the target frequency to the cent, then holds
  for what's left of the duration you asked for. In circle mode you get all three — closed loop,
  exact pitch, exact duration. At 175 BPM over 4 beats, a 16-sided circle at 20 Hz is one closed
  lap of 16 tiles running 2.333 beats, plus a 1.667-beat pause. The pause rides the run's last
  tile, with the restoring SetSpeed forced onto that same tile so the hold is counted in section
  beats rather than the run's fast ones.
- **Duration (beats)** is exact, and takes priority over pitch. A run of N tiles at F Hz lasts
  N/F seconds whatever the geometry, so filling exactly the beats you asked for means
  `actual Hz = tiles × base BPM ÷ (60 × beats)` — and since the tile count is a whole number,
  only a *ladder* of frequencies is reachable for a given duration. **Actual Hz** shows the one
  you'll get, with the error in **cents** beside it (highlighted past ±5; a semitone is 100).
  Duration is never nudged to make the pitch come out.
- **Full circle** — close the run into a loop. A tile of charter A turns the heading by
  `180 − A`, so N of them close exactly when `N × (180 − A) = 360`: the run is a regular N-gon
  and the angle is pinned at `180 − 360/N`. Drive it from **Sides** and the tool reports the
  BPM (or Hz, per the padlock) that circle costs — a smooth many-sided circle needs tiles that
  each turn very little, which at buzz frequencies means a very fast section, which is exactly
  what the SetSpeed below can write. **Laps** re-traces the same polygon: 10 laps of a 16-gon is
  160 tiles over ten circles, *not* one 160-sided circle (that would be a different, much wider
  angle).
- **Perfect circles** (on by default) is what forces that closure. With it on the tile count must
  be a whole number of laps, which is a coarse ladder and makes the pitch pay — the error is
  shown in cents so you can see the cost. Switch it **off** and the run keeps the same curvature
  but may stop partway round: the tile count is free to be the one nearest ideal, so the pitch is
  as accurate as an integer count allows and the shape ends as an arc. At 175 BPM over 4 beats, a
  16-sided circle at 1 lap is 16 tiles and nearly an octave flat; the same curvature stopped at
  27 tiles (1.69 laps) is −27 cents. **Duration is exact either way** — this option only chooses
  which of the other two gives.
- **Suggest sides & laps** (closed loops only — with the constraint off the count is already
  pitch-optimal) finds the most accurate pair for the duration you set: the
  pitch error depends only on the *product* sides × laps, so it takes the product nearest the
  ideal tile count — the best any closed loop can do for that duration — then splits it into the
  factor pair whose side count is closest to the circle you asked for. A longer duration buys
  accuracy: at 175 BPM a 20 Hz circle is 7×1 and +36 cents over one beat, 9×3 and −27 cents over
  four. The duration is exact in both.
- **Write SetSpeed for this BPM** — the angle was solved for your base BPM, so if the anchor
  isn't already playing at it the run is the wrong frequency however right the geometry is.
  On by default. A floor's speed governs the traversal *out* of it, so the multiplier
  (shape ÷ base) rides the **anchor tile** — the one you had selected — and the restore rides the
  run's **last tile**, which covers the exit while all of the run stays fast. At the end of the
  track there's nothing after, so nothing is restored. No event is written when the two BPMs
  already match. The status line after Place says which happened.
- **Note keyboard** — piano keys (`−`/`+` shift octave), as many octaves as the panel is wide enough for: widening the window adds whole octaves rather than padding empty space beside a fixed keyboard, and keys are never drawn narrower than they can be hit. Clicking a key sets the
  target frequency to that note's pitch, for charting a melody as a buzz. It is a note picker,
  not MIDI hardware input.
- **Tuning submenu** (`Tuning +`) — **EDO** (equal divisions of the octave, 1–72) plus the
  reference pitch that pins the grid: `f = ref · 2^((oct − refOct) + (step − refStep)/EDO)`.
  Defaults are 12-EDO with step 9 of octave 4 at 440 Hz, i.e. ordinary concert tuning, so the
  keyboard is a normal piano until you change something. Any other EDO swaps the piano for a
  strip of equal degrees (octave landmark tinted) and labels notes in `steps\edo` notation —
  letter names would be a lie outside 12. Wide divisions show one octave instead of two.
- **Place** appends the run onto the selected tile (one undo), following the path's own turn
  direction and any twirl already in effect; **To angle pad** hands it over as `(26.25)*16` so
  you can add twirls or a tail before committing.

---

## Shape library

A dockable, resizeable palette of reusable **shapes** — each a base angle subdivided into
key-count variants, inserted as a repeating pseudo. Docked in a side panel, or narrower than
480, it stacks the category list above the shape instead of beside it, and the angle fields wrap.

- **Categories** — a collapsible rail of four built-in categories plus your own. The built-in
  ones start folded and stay open for the session once you unfold them. `+ Category` /
  `+ Shape`; rename inline; `×` deletes (with a confirmation popup). Each shape's repeat count makes
  one half turn or closes the figure, and most come from 이하늘's charting guide.
  - **Curves** — curved paths of 8, 12, 16 or 32 tiles per half turn (157.5° / 165° / 168.75° /
    174.375°).
  - **Pseudo curves** — a curve where every tile became a twirled pair `a`, `a + r` (unlike the pseudo
    tool's *Along path*, which keeps each tile's timing, these pairs replace the tile's beat). The 22.5°, 30° and 33.75° pseudos at 4, 6 and 8 per
    half turn each last half a beat, so they play as 8th-note chords; 30° at 3 per half turn turns
    sharply, and 30° at 16 per half turn is the wide one.
  - **Pseudo polygons** — untwirled `30` + `x` pairs, each turning 360° − sum, that close a figure:
    triangle (240°), square (270°) and 이하늘's circles of 24 (345°) and 32 (348.75°) pairs. The
    32-pair circle traces the same path as the 16-per-half-turn pseudo curve, but each pair lasts
    about 2 beats instead of 0.4.
  - **Triplet chords** — 3-tile groups that sum to 240° (4/3 beat, half-note triplets).
    **Triplet ring** has no twirls and six groups close a hexagon. **Triplet line** twirls the
    first two tiles of each group and runs straight. **Triplet curve 15+45** turns 30° per group.
    The guide's 15+15 bend (`15 15t 210`, then a twirl on each group's first tile) needs the
    **angle pad**: `15 15t 210 (15t 15t 210)*5`.

  Shapes you saved in the old **Built-in** or **Circles** category keep that category as one of
  your own.
- **Variants** — each shape offers key-count variants (e.g. 2-key, 3-key). Per variant:
  - **Editable angles** — each tile's charter is a field; editing one rebalances the others so
    the run still sums to the base angle. `t` marks twirled tiles.
  - **Repeats (n)** — how many units to append. Built-ins keep their curated default (the
    count that closes the star); **anything you make defaults to 1** — placed exactly as written.
  - **Preview** — a live path render: rounded ADOFAI-style tiles, red/blue swirl markers
    (blue when a tile's resulting angle ≥ 180°), planet at the start.
  - **Insert** — appends the run onto the selected tile (one undo). With no tile selected it
    does nothing and says so — there is no anchor to build from.
  - **Rotate** — mirrors the shape along its x-axis (the other of the two valid twirl parities).
- **Twirls are never stacked.** The game toggles a spin flag per event, so two Twirls on one
  floor cancel each other while still drawing a swirl marker — and the run's first twirl lands on
  the anchor tile, exactly where you are most likely to have put one. Every Sapphire build now
  *toggles* rather than appends: it removes the existing event instead of adding a second, which
  gives the same spin and leaves valid data.
- **Twirled anchors mirror automatically** — insert onto a tile whose spin is counter-clockwise
  (it or an earlier tile carries a twirl) and the shape lands **vertically mirrored**, with the
  same charters and the same twirls as on a fresh track. Keeping the original orientation there
  would read every angle back as `360 − angle`, so a 30° grace would become a 330° beat.
- **Custom shapes** — `+ Shape` opens a form: name, category, and an **angle expression**
  (same `30t 30t 180` notation), or **From selection** to capture the selected editor tiles'
  angles + twirls. Custom shapes and categories **persist** across restarts.
- **Resizeable** — drag any edge/corner; the rail and preview columns reflow to the new size,
  and to docking.

---

## Level settings & decorations

The level-settings panel is Sapphire-native, rendered from the game's own property registry.
**New level** in the File menu opens it on the song settings.
It lives in the left sidebar as a tab next to the event palette — the tab strip above the
sidebar switches between them, and clicking the open tab collapses the sidebar to a vertical
edge rail carrying the tab names (Korean names stand upright, one syllable per line; English
ones are turned on their side). Drop a window **on the rail** to add it as a tab (shape
library, Magic Shape, track tools, deco tools, Hz tool) — the rail lights up as you hover it —
and drag the tab itself off the rail to turn it back into a floating window (release it back
over the rail to change your mind). Dropping on a sidebar *body* still splits it the way docking
always did — but an **empty** sidebar has no body to split, so a drop there joins its rail. The
right sidebar works the same way; it just starts with no tabs on it.

- **Audio window** — the `Audio` button beside the song offset opens it. Nothing is analysed
  until you press **Analyse**: a full decode and tempo pass on every level open is felt as the
  editor being slow to open, and most sessions never need one. Until then the window is just that
  button; afterwards it becomes `Re-analyse` and the rest appears. The analysis never stalls the
  editor: the samples are copied out a few milliseconds per frame (Unity only hands them over on
  the main thread) and everything after that runs on a background thread, with the button counting
  up a percentage. `Re-analyse` reuses the decoded song unless the file changed on disk, so it
  skips the decode. **Advanced** exposes the
  analysis parameters — window, step, smoothness λ and tempo bins — for a song that defeats the
  defaults. The waveform: drag the
  scrub anywhere on it, read the position in milliseconds, and press ▶ to audition from there.
  A strip along its top marks every **onset** in the song, taller for stronger ones. They come
  from log-magnitude spectral flux, so a soft note under a loud mix still registers. Each is then
  timed by a 1 ms attack search instead of the 46 ms FFT frame, which lands within 5 ms on the
  offline check (`tools/onset-check`), and each carries a pitch where there is one. Faint ticks
  are the ones that could only be timed from the frame. The tempo readout also shows the level's
  **pitch** %, since the analysis reads the unpitched song file.
  Under the waveform is a **tempo curve** for the whole song, on the same time axis and the same
  zoom, so acceleration, deceleration and base-BPM shifts are visible where they happen and the
  readout shows the tempo under the scrub. Every tempo is scored in every window and the line is then
  decoded as a **path** — the sequence maximising total score minus a cost that is *linear* in how
  far the tempo moves. Linear matters: a quadratic cost charges L·d² for one jump but only L·d²/N
  for N small steps summing to the same distance, so it rewards smearing every change into a slow
  ramp, and a song going 250→270 read as a wander through 256, 260 and 264. A linear cost charges
  the same total however a change is split, so the audio decides whether it is a step or a ramp.
  Neither is each window asked separately. Asking separately, even with a bias toward the
  previous answer, drifts: each step is only marginally better than staying put, nothing pulls
  the line back, and a song holding one tempo for three minutes wandered 14% off it. A global
  anchor then folds the result into one octave, since autocorrelation cannot tell a beat from a
  half-beat. PP BREAKER, which steps 250→270, resolves into plateaus at 250.0
  and 269.2; 初音ミクの激唱, which holds one tempo throughout, reads flat to within 0.9%; Second Revolution, charted at 240, reads flat at
  240.0 within half a percent across three minutes; Megantus — whose single
  global estimate was hopeless — resolves into a real curve dipping to 215 and peaking at 268
  before settling at 242, which is why one number could never describe it. On the two hardest
  maps to hand it holds up too: *Parallel Universe Shifter* traces a continuous journey from 95
  up to 131 and back down through 85 to 70, and *TremENDouS* opens at twice its charted base and
  climbs 33%, matching the accelerandi its own speed events spell out. The line is **shaded by
  confidence**: a tempo that is moving cannot pile onto one phase inside the analysis window, so
  dim means "moving or unclear here", not "wrong". The lane's vertical scale is fixed at a
  minimum of ±12% around the detected tempo, with a guide line at it — a steady song reads as a
  steady line rather than having its last half-percent stretched across the whole lane — and the
  readout gives the actual spread as a percentage.

  The window also reports a single global **tempo** — autocorrelation of the onset flux for the
  period, then a fine sweep that maximises how tightly the onsets fold onto one beat, which is
  what makes it precise enough for a chart. Both run over the whole song. The sweep is pooled
  over 30 s windows, so a tempo that wanders by a hair still folds tightly inside each one. (The
  figures below were measured when both read only the first 40 s.) It never writes on its own: the buttons apply it, and only while the
  readout says *confident* or *steady*. Concentration alone was too strict a gate — it measures
  how peaked the onset histogram is, a property of the music's texture rather than of whether the
  tempo is right, so a song holding 250 BPM end to end was read as 249.90 and still called
  unsure. A reading also counts when it is **corroborated**: the global estimate and the tempo
  curve are different routes through the same envelope, so a curve that stays flat and lands on
  the tempo the global sweep found is two independent methods agreeing. Measured on 49 songs from one library and 157 from
  a second, held-out one, that gate fires for about a quarter of songs and lands within 0.1% of
  the charter's own BPM about three quarters of the time, within 0.5% nine times in ten; ungated
  it would be right barely a third of the time. Once the curve confirms the tempo is steady, the estimate is
  re-swept against **every onset in the song** rather than the first 30 s: a tempo 0.05% off has
  drifted only a sixteenth of a beat in 30 s and still folds tightly, but half a beat across four
  minutes, which pulls the two apart. It is then snapped to a round number when it is within
  0.04% of one — charters write round BPMs (83% of 89 distinct level BPMs are integers, another
  10% end in .5), so 249.96 becomes 250. The genuinely odd ones are left alone, and they are
  deliberate rather than sloppy: they cluster in old levels where a nudged BPM was how you filled
  a pause or absorbed an irregular intro before Pause events existed, and the nearest of them sits
  0.070% from an integer. Autocorrelation cannot tell a beat from a
  half-beat, so the multiple is a `÷4 ÷2 Use ×2 ×4` ladder plus `×1.5 ÷1.5` rather than a guess — powers of two
  are what charters actually use (78.5% of 31,220 speed multipliers across 429 published charts
  are exact powers of two, and every confident hit in the held-out set was one). Most of the rest
  are magic-shape compensation — ×3, ×1.5, ×4⁄3, ×6⁄5 — which hold the input tempo steady while
  the angles change, so they are not tempo changes either. A ratio that is neither is the signal
  that the base BPM really moved.
  `Click` turns on a **metronome** on the level's own grid — its BPM and offset, not the detected
  ones — so playing it over the song is the direct test of whether those two values are right:
  if the clicks sit on the music, they are. Bar downbeats are accented. The grid **follows the
  detected tempo** rather than repeating one interval — each beat's length is read from the tempo
  curve where that beat falls, and the grid is integrated forward from the offset rather than
  multiplied out from it, so a song that accelerates does not leave the click behind within a few
  bars. The curve is folded into the level's own octave first, so the click density stays
  comparable to the grid being verified even when the detection sits at half or double it. The clicks are
  *scheduled* against the audio clock rather than fired from the frame loop, because a frame
  boundary is up to 16 ms from where the beat actually falls, which is the same order as the
  offset error you would be listening for.
  Scroll to zoom about the cursor (down to 50 ms across the window), shift-scroll or drag with
  the right or middle button to pan, and `− / + / Fit` do the same from the button row; playback
  pulls the view along when it leaves the window, and dragging the scrub past an edge pans rather
  than stopping, so a zoomed-in scrub can still reach the rest of the song. `Music` and `Click`
  sliders set the two levels independently — judging whether a click sits on a transient is a
  balance problem before it is a timing one.
  Playback runs on Sapphire's own audio source, never the conductor's, so scrubbing cannot
  desync the editor's clock. The waveform carries the **beat grid** drawn from the level's own BPM and
  offset (bar lines brighter than beats), which is the quickest way to judge an offset: if the
  lines sit on the transients, it is right. `Suggest offset` lives here too. On a level with no
  offset yet it finds the song's first onset (marked on the waveform) and writes it; on one that
  already has an offset it gives a **correction** from two estimators at once: the nearest attack
  and the beat grid *measured from the audio* (every onset within 15 s either side of the
  current offset votes on where the grid sits, so a grid measured at the far end of the song
  cannot drift into it). It works anywhere in the song, not just the first 40 s, and the attack is
  moved onto a precisely timed onset when one sits within 12 ms. Whether they agree is the tell — within 25 ms of each other means the attack was
  the right one and its precision is taken, otherwise the grid is the safer answer. Measured on
  115 levels and again on a held-out 317, the pair beats either alone on both, landing within
  30 ms 88% and 76% of the time —
  so a chart that starts three minutes into a long song is never dragged back to the song's
  opening sound. Detection is log-domain energy flux against a local median rather than an
  absolute level, which is what lets one rule serve both a song that starts at full tilt and one
  that opens on ambience. Measured against 115 published levels' own offsets: median error 9 ms,
  68% within 30 ms, and it always answers.
- **Right-click on a multi-selection** — right-clicking *inside* a selection of two or more
  tiles opens Sapphire's own menu (copy, cut, paste, delete, add twirls, pseudos, repeat, duplicate, move)
  and leaves the selection intact; clicking outside it re-selects and gives the single-tile menu
  as before. *Copy*, *Cut*, *Paste* and *Delete* each ask what they take: *Tiles and events*,
  *Tiles only* or *Events only*.
  - *Copy → Tiles only* leaves the events out of the clipboard. *Copy → Events only* is remembered,
    so `Ctrl+V` then pastes just its events onto the selected tiles, as the game's `Ctrl+Shift+V` does.
  - *Paste → Tiles and events* is the game's `Ctrl+V` (it replaces a multi-selection). *Tiles only*
    pastes the tiles without their events. *Events only* is the game's `Ctrl+Shift+V`.
  - *Cut* / *Delete → Events only* removes the events and keeps the tiles. *Tiles only* removes the
    tiles and keeps their events at the same tile numbers, on the tiles that move up into the gap,
    so a path you draw again there picks them back up.
  - *Cut → Tiles and events* is the game's own cut. *Delete → Tiles and events* is the safe delete:
    it first saves the tiles, with
  their events and attached decorations, to `SafeDeletes.json` in the mod folder (the last 20
  deletes, kept across sessions); right-click a single tile → *Restore deleted tiles…* lists
  them and puts the one you pick back after that tile, then drops its saved copy. *Add twirls* puts a twirl on every
  selected tile that has none. *Repeat…* asks how many copies, whether events come along, and
  an optional turn per copy (copy k turns k × the angle, as in Magic Shape; midspins stay put;
  angle-based levels only); the copies go right after the selection and become the selection.
  *Duplicate* is one full copy with events. *Move* shows the tiles as dots under the cursor,
  snapped to half tiles (hold Alt for free placement); a click adds a Move Track on the first
  tile that moves the whole span there (duration 0), Esc cancels. Each verb is one undo step,
  and the ones that borrow the game's tile clipboard put yours back afterwards. *Select
  midspins* turns the selection's midspins into picks (below).
- **Picks (Option/Alt-click)** — Option-click (Alt-click) a tile to add it to a pick set, again to
  drop it, like Ctrl+click elsewhere; picked tiles get a ring. The first pick starts from the
  current selection. The game's own selection is one unbroken range, so its keys (delete, copy,
  paste) keep acting on that; Sapphire's act on the picks: right-clicking a picked tile opens their
  menu (*Create multitrack from picked tiles*, *Clear picks*), the event tool's right-click stamp
  and the inspector's paste land on every pick, as do event paste (`Ctrl+V`), *Delete events on
  tile* (`Alt+Backspace`), digit-key placement and bulk edit. A plain click on the level or Esc
  drops the picks. An Alt-click on empty space is still free angle.
- **Beat drops** — *Beat drops…* (at the bottom of the picks' and the multi-selection's menu, under
  *Select midspins*) opens a window that builds note lanes: per lane a marker tile on the judge
  line and, for each note, a fake midspin that falls into it and lands on that tile's hit (pick the
  chord tiles or their midspins). Set the lane count, spacing and judge position (defaults 1 lane,
  1.2 tiles, (3, −1)); how fast notes drop — the fall time in beats, or the same as a drop speed
  in tiles per beat — plus drop height, fade time, ease (Linear / InQuad) and *Hit flash* (the
  marker rests at 40% and flashes on each hit; set per lane, by the lane you apply to). Each *Lane N* button puts the picks in that lane;
  a tile holds one lane note, so a pick in another lane moves over. Applying rebuilds the whole
  lane from the level: every note keeps the fall, height, fade and ease it was applied with, so a
  chart can mix fall times, and droppers are reused so none overlap. *Remove picks' drops* takes
  the picks out. Opening the window reads the lanes back from the level's markers, so an apply
  never moves existing lanes unless you change spacing or judge position. The objects are
  camera-relative Floor objects in the level's track colour (lane 1 keeps `sapDropMarker`,
  `sapDrop1`…; lane L is `sapDropMarker{L}`, `sapDrop{L}-{k}`); each note gets three moves (show,
  fall, fade; event tag `sapDrops`), all one undo step. Levels made with the old four-move drops
  read back as lane 1. *Pseudo rows* mode draws a pseudo chord as one falling row instead (the
  Lost Requiem look): a row of *Slots* tiles (default 8, spacing 0.6) whose first slots light
  outside-in in pairs, one lit slot per chord tile, the rest black. Each pick grows to its whole
  chord (the following tiles within 1/16 beat); *Apply to picked tiles* rebuilds every row, reusing
  row objects with the same lit count, and a judge bar (`sapRowBar`) widens in before the first row
  and shrinks after the last. Rows (`sapRow{lit}-{k}`) can sit on tiles that also carry a lane note.
  *Particles* mode is for charts that are mostly notes (the D-D-Dice look): each lane gets one
  particle emitter (`sapPart{L}`) above its marker and each note one `EmitParticle` on its own
  tile, fired the fall time early, so a whole chart costs one decoration per lane. The fall time is
  converted to seconds at the level's BPM, so notes scroll at a constant speed through BPM changes;
  a lane's notes share its emitter's fall time and height, set by the lane's first apply and kept
  by later ones (remove the lane's drops to re-time it). *Image* names a picture in the level
  folder; left empty, Sapphire writes a white rounded bar there once as `sapphire_note.png`. A tile
  holds one lane note in either mode, and lane markers and hit flashes cover both.
- **Timeline heights** — drag the strip's top edge to scale the event lanes (now up to 400 units
  rather than a fixed ceiling).
- **Overlay scale** — Open `Alt+E` → **Appearance** to resize Sapphire’s editor panels, toolbar,
  menus and timeline together. Changes apply live from 50% to 200% in 5% steps. **Reset** returns
  to 100%. **UI scale** controls the settings window separately and takes effect with **Apply**.
  In the editor, `Ctrl` + `=` / `-` (`Cmd` on Mac) steps the overlay scale by 10%, and `Ctrl` + `0`
  resets it to 100%.
- **Panel animations** — every surface eases in instead of snapping, and each kind moves the way it
  arrives: tooltips, key hints and the help frame just fade (quickest); the file menu, dropdowns,
  the toolbar's pseudo / camera / zip menus and the artist list unfold down from their button
  (up, for the difficulty menu, the ease picker and a dropdown with no room below); right-click
  menus grow out of the click; the bezier editor and Sapphire's game popups grow from their centre
  while the background dims; the copy panel slides in from the right and the graph panel up off
  the timeline; floating windows keep a slight grow. Tab markers (docks, timeline modes) travel
  from the old tab to the new one, and buttons dip a little while pressed. The base length is
  0.11 s (`Animation duration`, 0–0.6 s, in `Alt+E` → Appearance; fades run shorter, dialogs
  and slides longer), arrivals ease out and exits ease in a third quicker. `Alt+E` → Appearance
  turns it off and restores the instant show/hide exactly. The motion is alpha, `localScale` and
  an offset added on top of where the owner placed the surface (taken back off afterwards), never
  the rect, because the dock layout writes size and position every frame and would fight anything
  that touched them. A panel on its way out takes no part in the dock layout,
  so switching sidebar tabs no longer splits the sidebar between the outgoing and incoming panel
  for the length of the fade, and a closing dropdown stops catching clicks the instant it starts
  leaving rather than swallowing the next one.
  The timeline strip slides down off the bottom edge instead (switching to quick chart mode, or
  folding it), and back up when it returns; docked side panels, the mode chips and the fold grip
  ride its top edge, so the panels grow into the space as it leaves and shrink as it comes back.
  Entering quick chart mode, the angle pads then rise from below the bottom edge into place once
  the strip is fully gone; leaving it, they drop away first and the strip comes back after.
  In the event panel's list, opening a type's row slides the rows below it down and uncovers its
  events as they move; closing slides them back up, and switching tiles fades the list in.
- **Hover tips** — icon-only buttons name themselves after a short hover: the angle pad's
  buttons and repeat stepper, the event panel's expand / delete buttons, the event dock's icons,
  the palette's category rail and every window's close button.
- **Chart analysis** — the `Chart` button in the Audio window opens a reading of every speed
  change the level makes, classified against what the song is doing. A **subdivision** (a
  power-of-two ratio) and a **magic shape** (a `180/angle` ratio — odd angles with a compensating
  speed change that holds the input tempo) are not tempo changes; anything else is the base BPM
  genuinely moving. Each row is then checked against the audio tempo curve, and the rows worth
  your attention are the disagreements — a base change where the song is steady, or a steady
  chart where the song moves. `Showing: to check` filters to exactly those. It reads
  `scrFloor.speed` and `scrFloor.entryTime`, which the game has already folded every SetSpeed
  into, so it cannot drift from the game's own semantics. A level with *separate countdown time*
  is shifted back by its count-in, as the game shifts it. A rit or accel (three or more small steps
  in one direction) is one row, `rit 200 → 160 · 12 tiles`. With a tempo map each row also shows the
  map's BPM, and a chart base more than 2% off it (compared modulo an octave) is a finding.
- **Chart helper** — the `Helper` button in the Audio window (or `Shift+U`) opens it, and it
  reads the analysed onsets against the chart, starting from the selected tile:
  - **Next tile.** This is the charter angle that puts a new tile on the next onset. A tile is
    struck `charter/180 + pause + 2·hold` beats after the one before it, so the angle is solved
    from the gap. It is then snapped to the coarsest of ½, ⅓, ¼, ⅙, ⅛ or 1⁄12 beat that lands
    within about 12 ms. The raw and snapped angles are both shown, a ghost tile previews it, and
    `Place` builds it with the angle pad's builder, so it follows the tile's spin and twirls. After
    a midspin, and with three or more planets, it says why it cannot answer instead of guessing.
  - **Onsets after this tile.** This is a short transcription of the next few beats: each onset's
    distance in ms and beats, the angle that would reach it, its note name, and its strength.
    `♩` and `♪` mark onsets on the beat and the half beat. Clicking a row makes that onset the
    target.
  - **Mischart check.** Every tile's song time is compared with the nearest precisely timed
    onset. A sliding median over 17 tiles separates a **stretch** that sits off, which points to
    a BPM or offset error, from a **single tile** that does, which points to a mis-set angle. The
    tolerance (default 5 ms) is editable in the window and saved. Clicking a finding selects that
    tile and moves the camera to it. The check never edits the level.
- **Tempo map** — the song's tempo as a list of points, saved in the level (an editor comment on
  tile 0, so it travels with the .adofai). The `Tempo` button in the Audio window opens its window;
  **Tempo map** in `Alt+E` → Features turns off the button, the lane drawing and the readout's use of it.
  - **Sources.** `From audio` builds it from the tempo curve: flat stretches become steps at a round
    BPM, slopes become ramps, and the curve is first moved into the chart's octave. `From chart` reads
    the chart's own base tempo: a step at each base change, a ramp for each rit or accel. Both ask
    before replacing a map; `Clear` removes it.
  - **Editing.** The map is drawn on the Audio window's tempo lane in the accent colour, a dot per
    point. Click the lane to add a point on the line, drag a dot to move it (Shift: BPM only, Alt:
    time only), right-click a dot to set its shape (Jump, Linear, Ease in, Ease out) or delete it. The
    window lists the points too: time (drag the m:ss.mmm label to scrub), BPM, shape and delete;
    `+ Add point` adds one after the picked point.
  - **Rit / accel.** Select the tiles it spans, set From and To BPM and a shape, then `Add ramp`. It
    starts at the first selected tile's hit at From and reaches To at the last one's; its length comes
    from the beats between them, so the tiles keep their rhythm. By default the map stays at To and the
    chart up to the next map point follows it; **then back to old tempo** returns to the earlier tempo
    after the ramp and re-times only the selection. With no map yet, one is built from the chart first,
    in the same undo step.
  - **Apply.** `Apply to selection` and `Apply to whole chart` re-time tiles to the map. Each tile keeps
    its length in beats (its rhythm, ×2 sections, magic shapes, Hz factors); only how long a beat lasts
    changes. Every SetSpeed in the range is rewritten and the tile after it gets its own speed back, so
    nothing later moves. Multitracks hosted in the range or running into it move with it, and inserted
    hits are re-inserted. It is all one undo step, and it is unavailable while you edit a multitrack.
  - **With a map** the tile readout counts beats on the map (`° to next beat` follows a rit), the Audio
    window's metronome clicks the map's beats, and Chart analysis checks every row against it.
- **Seed from the song** — `Seed` in the Audio window writes BPM *and* offset from the audio
  alone, for a level that has neither: the tempo estimate never looks at the chart, and feeding
  it back into the phase fold gives the grid too.
- **Colour wheel** — every colour value in Sapphire (level settings, event inspector,
  decorations and particles) opens an HSV wheel with an SV square,
  RGB and HSV fields, a hex field and an alpha slider when the value carries one. Click the
  swatch beside the hex field to open it; the value commits when you release the drag, so a drag
  costs one undo step rather than one per frame.
- **Ctrl+Z from a Sapphire field** — the game refuses every editor hotkey while a text field has
  focus, which silently swallowed undo after any edit made in a Sapphire panel. Ctrl+Z and
  Ctrl+Shift+Z now drop the caret and reach the editor's own undo stack.
- **Artist permission status** — a colour-coded chip at the top of the Level tab shows the
  artist's approval status; click it to expand the full condition text. Hidden when no artist
  is set.
- **Decoration browser** — a list grouped in collapsible folders, or a Finder-style icon view. A
  multitrack's tiles and planets sit in one **Multitracks** folder, one group per track, with the
  tiles under inserted hits in their own group; the beat drops' marker and droppers sit in one
  **Beat drops** folder, and the stand-in tiles of hidden midspins in one **Hidden midspins**
  folder. *Group by tags* turns tag folders off: every other decoration is then one list in level
  order, while the Multitracks, Beat drops and Hidden midspins folders stay. An open folder's arrow
  points down (`▾`), a closed one right (`▸`).
  Selecting works like Finder, in the list and the icon view alike: click a folder's arrow to open
  or close it, click a row to select it (a folder row selects everything in it), Shift+click to
  select a range, Cmd/Ctrl+click to add or remove a row, and click empty space to deselect.
  Dragging from empty space (the padding around an icon counts) draws a selection rectangle that
  picks everything it touches, a folder or group standing for all it holds as in a Shift range;
  hold Shift or Cmd/Ctrl to add to the selection, and drag past the top or bottom edge to scroll.
  The arrow keys move the selection too (Up / Down in the list; Left / Right by one icon and
  Up / Down by a row in the icon view), Shift extending it, and the view scrolls to follow. They
  work while the browser is open and no tile is selected, since the game's own arrows act on tiles.
  Double-clicking a folder opens or closes it, and so does Enter on the selected one; Enter on a
  decoration opens its inspector, as a double-click does. The selection is the game's own, so
  decorations picked in the scene show here too, and `Duplicate`, `Delete` and bulk edit act on
  all of it.
  `+ Decoration` picks the type (**image / text / object / particle / component**), `Duplicate`
  copies the selection, and `Delete` removes it. Double-clicking a decoration opens the
  **decoration inspector** in its own floating, resizable, dockable window (closing it also clears
  the selection); while it is open it follows the selection — the browser list itself never
  reflows. With several decorations selected it **edits them all at once**: it shows the settings
  every one of them has, marked `· mixed` where their values differ, and a change goes to each of
  them — only the part changed, so setting a position's X leaves every Y as it was. One undo
  takes the whole change back. Enter on a selected decoration, or `Edit settings` in the
  right-click menu, opens it for the selection. The inspector lays its rows out in
  side-by-side columns (more columns as the window widens) with the decoration's preview on top.
  Each setting's field sits on its label's row, to the right, as on the event panel's pages, so
  a switched-on setting takes no more height than a switched-off one; a long text, the particle
  settings and a column too narrow for the field keep the label above.
  Object, text and particle decorations get a live snapshot as their thumbnail. Decorations is a
  left-rail tab right after Events by default.
  - **Icon view** (*View: Icons*, the view it opens in) — a grid of big light-blue folder icons with the name centred
    under each (a long name wraps to two lines), then the loose decorations with their own
    thumbnails, as many per row as the window is wide. A folder's front shows a small preview of
    the first decoration inside. Double-click a folder to go into it. Above the grid, a path field
    (`Decorations / Sky / Clouds`) shows where you are: type a path and press Enter to go there
    (the leading `Decorations` and letter case don't matter); a path that leads nowhere stays in
    the field with a red border, and Esc or clicking away puts the current path back. A path too
    long for the field loses its front steps to `…` (`… / Multitracks / Multitrack 2`); hovering
    shows the whole path, and clicking in edits it. `←` and `→`
    step back and forward through the folders visited, like a browser, and grey out when there is
    nowhere to go; `↑` goes up one level. Multitracks, Beat drops and Hidden midspins are folders
    here too, each with its own icon on the front instead of a preview (a main track and a floating one, falling notes,
    a struck-through midspin tile), like a macOS system folder, so they never pass for your own. With *Group by tags* on, each tag group is a stack, like a macOS desktop stack: the
    thumbnails of its first two or three decorations piled up as white-outlined cards, each a
    little offset and turned, with the tag underneath. A tag only one decoration carries is no
    group: that decoration sits loose after the groups, in both views. Double-click a stack to
    open it.
  - **Your own folders** — `New folder` makes one in the folder the icon view shows (in the list:
    inside the picked folder, else at the top) and opens its name for editing; Enter or clicking
    away keeps the name, Esc cancels. Folders can sit inside folders. Click a folder to pick it,
    then `Rename` edits its name and `Delete folder` removes it: what was inside moves up one
    level, so no decoration is ever deleted with a folder. To move decorations, drag them onto a
    folder (in either view), onto `↑` to move them out of the folder shown (into the one above it), or use
    `Move to ▾`, which lists every folder plus *Top level* and moves the selection (or the picked
    folder, with everything in it). A new decoration is made in the folder the icon view shows.
    Every folder change is one undo step. The folders save with the level: the list is an editor
    comment on tile 0, and a decoration in a folder carries a `sfolderN` token in its tag,
    so it stays in its folder when duplicated or copied, and events that target its other tags are
    unaffected. The token is hidden from the browser's tag groups, the inspector's title and tag
    suggestions; deleting it from the tag field takes the decoration out of its folder.
  - **Lock and hide** — right-click a decoration (either view) for `Lock` / `Unlock` (L) and
    `Hide` / `Show` (H); the menu acts on the selection, picking the clicked decoration first if it
    is not selected. L and H work the same while decorations are selected and no tile is, with no
    modifier held and no text field in use; hovering a decoration names the keys. If any selected
    decoration is unlocked (or visible), the key locks (or hides) them all, otherwise it undoes
    that. Locked decorations wear a padlock badge and hidden ones an eye badge (the VFX preview's
    eye), as does a folder or group whose decorations all are; hidden thumbnails are faded in the
    icon view. These are the game's own lock and visibility flags, so they save with the level and,
    like the game's, are not undoable.
  - **Drop highlight** — while dragging, the folder (or `↑`) under the cursor is tinted and ringed
    in the accent colour, so it is clear where the drop lands.
- **Particle and object decorations are fully editable** — gradient colours (mode: single /
  two colours / gradient / two gradients / random, plus colour-stop and alpha-stop editors),
  float-pair and velocity-range fields, and a Play / Stop / Restart particle preview. Object
  decorations expose their full property set, including the `objectType`-dependent rows.
- **Decoration event target tags** — the event tree shows each decoration event's target tag:
  beside the number on every expanded row, and as a list of the group's distinct tags on a
  collapsed group's header (a tile with seven `MoveDecorations` events no longer renders as
  seven identical rows).
- **Event tree selection** — clicking a row selects it (Ctrl toggles, Shift extends) and
  double-clicking opens it: an event opens its settings, a group of several events opens or
  closes. Clicking empty space deselects. The `▸` button at a row's left — which also carries the
  event's icon — expands it in place. A tile opens with
  no event selected and the tree collapsed; a click or the first `↑` / `↓` picks a row.
  `↑` / `↓` move the selection one row (`Shift` extends it) whenever you aren't typing in a field.
- **Bulk edit** — `Bulk edit` on a type row in the copy panel edits one setting across every
  event of that type in the selection. Its tag filter is a search: words match the event's tag or
  eventTag, and `AND` / `OR` / `NOT` (the buttons beside it insert them) and parentheses combine
  them; words side by side mean OR. While the panel is open, the tiles it will change get an
  amber ring, since the game's green selection covers every selected tile.
  For the events on one tile, select them in the event panel (Shift / Cmd-click, or drag a
  rectangle) and press `Edit` in its selection bar: one settings page edits them all. It shows
  the settings every selected event has, marked `· mixed` in yellow where their values differ.
  Changes wait on the page until **Apply edits** (the blue button under the page's title, with
  the number of settings changed) writes them into every selected event as one undo step, shows
  a notice of what was edited and closes the page; leaving the page without it drops them. A
  change goes in only where it was made (a position's X leaves every Y). A number setting marked
  `· mixed` has an **Override / Operation** switch beside its field: Override gives every event
  the value typed; Operation works what is typed on each event's own value — `+10` or `10` adds
  10, `-5` takes 5 off, `*2` doubles, `/2` halves (a position: per box). A number, position or
  colour has **Step** on that switch too, mixed or not: the first event, in tile order, gets the
  value in the field and each one after it the amount typed under it more, so rotation `0` with
  `15` gives 0, 15, 30… (`-` to go down). A position takes `10, -5` for X and Y (`-, 5` moves Y
  alone, and a box with no amount keeps each event's own value); a colour takes a signed hex, e.g.
  `-101010`. A blank amount changes nothing; one that cannot be read shows a notice and nothing is
  written. The copy panel's `Bulk edit` has the same switch as **Override / Step**, and so do the
  **Edit** pages of Select events and of an event group. The page's trash deletes the
  whole selection. On every settings page here a field sits beside its label, not under it.
- **Tag autocomplete** — tag fields (a decoration's tag, `eventTag`, the tags RepeatEvents and
  conditional events point at), the bulk-edit filter and the decoration search suggest matching
  tags as you type. `Tab` takes the first suggestion, `Tab` again cycles; with nothing to
  complete, `Tab` moves to the next field as before. The bulk-edit filter suggests the tags in the
  selection, the rest every tag in the level.
- **Copy / paste events** — `Copy` in the panel's selection bar copies the selected events and
  confirms with a notification. `Ctrl+V` (or `Paste` in the tile menu) REPLACES every selected
  tile's events with them; `Ctrl+Shift+V` adds them on top. Copying tiles afterwards hands both keys
  back to the game.
- **Inspector window** — the Inspector tool's window, which opens when you arm the tool (× puts
  it away until the next arm; dock it as a sidebar tab to keep it up). It has two halves:
  **This session**, a visible clipboard of folders that last until the game closes, and **Saved
  presets**, kept for good. In **This session**, every drop becomes a **folder** of what that drag carried: drag a row, a group
  header, or — with several rows selected — the whole selection, any mix of types. Dropping onto an
  existing folder adds to it. Click a folder to list its events; click an event to edit its
  properties right there (on the folder's copy). Hover an event to see what it is set to (its shown,
  switched-on properties), or a folder to see the first few of each of its events, so a folder of
  one type many times reads without opening it. Drag a folder, or one event out of it, onto a tile
  (or onto the event panel, meaning its tile) to add; hold `Shift` while dropping to replace that
  tile's events. Rows can also be dragged straight from the event panel onto another tile. A card
  follows the cursor naming the target; `Esc` cancels. Everything in a folder is a copy and lasts
  for the session; a folder's `Save` keeps it as a saved preset. **Saved presets**: `+ Save capture`
  saves what the tool last captured; click a preset to load it as the capture (the tool arms, then
  right-click tiles to paste), right-click to rename, × to delete.
- **Level variables** — `Variables` on the Level settings rail opens the level's table of named
  values (`bpm = 180`, `beat = 60/$bpm`; a variable can use the ones above it). Type a formula
  such as `$beat*2` into ANY number field — event properties, X/Y components, level settings — and
  the field keeps the formula (tinted; hover shows its current value) while the event stores the
  result. Editing a variable re-evaluates every formula in the level as one undo step, and renaming
  one rewrites the formulas that use it. The saved `.adofai` holds plain numbers, so the level plays
  in the unmodded game; the formulas ride along in a `sapphire` section the game ignores. Re-saving
  in the unmodded editor keeps the numbers and drops the formulas.
- **Script (runtime logic that plays unmodded)** — `Script` on the Level settings rail opens a
  code editor (line numbers, colouring, errors as you type). `Compile` turns the script into
  ordinary events, so the level plays in the unmodded game. The game's only runtime memory is
  `SetInputEvent`'s key → events table, which a fired `SetInputEvent` rewrites; the compiler builds a
  state machine on it, one tagged event group per state and key on a host tile.

  ```
  flag lights                    # off / on
  counter hits 0..3 wrap         # clamps at the ends unless wrap
  on key Up nohit:               # Up Down Left Right Action1 Action2 Confirm Any · release · nohit
      toggle lights
      hits += 1
      if hits == 3:
          run flash              # copies every event tagged "flash"
  when lights:                   # runs each time the condition becomes true
      run grey
  on miss at 40:                 # hit judgments fire per tile; they can only run
      run shake
  ```

  `state mode = calm, wild` declares named states; conditions use `== != < > <= >=`, `and`, `or`,
  `not`. Events used by `run` are **templates**: tag them, and Compile places active copies on the
  host tile (`host N`, default 0) and switches the originals off. Path and timing events (SetSpeed,
  Twirl, Pause, …) can't be triggered and are skipped. Keys are also hits unless `nohit`. All
  variables together may reach at most 256 combinations. `Remove` deletes the compiled events and
  switches the templates back on. Test from the start of the level.

---

## Numeric fields

Every numeric field in Sapphire accepts **arithmetic**, the way the vanilla inspector does:
type `180*2`, `100/3`, `(1+2)*45` or `360/8` and the field evaluates on commit. Also supports
`^`, `%` and the constants `pi` / `tau` / `e`. Unlike vanilla, division is not integer division
— `10/4` is `2.5`, not `2`. Text fields (tags, image paths) are never evaluated.

**Tab** / **Shift+Tab** commits the field and moves to the next / previous one in the same
window. While a field has the keyboard, digits and Enter never reach palette or toolbar
shortcuts.

**Drag a number's label to scrub it** — in the event, level and decoration inspectors and the
palettes' number rows. Hold **Shift** for fine steps, **Ctrl/Cmd** for coarse ones; the cursor
wraps at the window edge, so a drag never runs out of room. The value commits once on release,
as one undo step. **Middle-click** an inspector label to restore the game's default. Fields
driven by a formula don't scrub.

**Search boxes rank their results** — event picker, filter manager, settings search and the
manual's index. Letters in order are enough (`mvcam` finds *Move Camera*), and exact and prefix
matches come first.

---

## Updates

Sapphire checks its GitHub releases once per session and shows a toast when a newer build
exists. Clicking it downloads and installs over the current copy; the new version loads after
a game restart. Downloads are checked against the SHA-256 digest GitHub publishes for the
release asset, and archive entries that would escape the mods folder are rejected.

- **Settings → Updates** — installed version, live status, automatic-check and pre-release
  toggles, `Check now`, and a toast preview.
- **Plays nicely with other mods** — the toast parks top-right, the same corner Quartz uses.
  Sapphire detects another mod's update toast there and stacks below it instead of drawing on
  top, so both stay readable.

---

## Skin & chrome

- **Dark reskin** of the game's editor UI (reversible, guard-based) with a Sapphire-blue accent.
- **File chip / menu**, panel rail, event dock — modern chrome that proxies the game's own
  buttons (never reimplements game logic).
- **Backups** (File menu) — **Back up .adofai only** or **Back up all files** (the whole level
  folder) copies the level as it stands in the editor, unsaved edits included, into
  `Backups` in the Sapphire mod folder with a date-and-time name. **Backup location…** picks
  another folder; the menu shows the current one.
- **Floating windows** — level-settings popup and dialogs are blocker-less, draggable, and
  remember their position (some also resize). The first time one opens, it opens clear of the
  docked side panels.
- **One `Esc` closes one thing** — the topmost: a dropdown or picker first, then the field you are
  typing in, an event's page, the picked tool, and the front floating window. Only with nothing of
  Sapphire's open does `Esc` deselect the tile. Docked panels stay, and the `Esc` that stops a
  play-test closes nothing. The JSON editor closes with its own buttons only.
- **Panel layout memory** — open/closed state and position stick for the whole session. A
  relaunch starts clean by default; `Alt+E` → Misc → **Keep panel layout after restart**
  turns that reset off (covers the shape library, level settings, Magic Shape, Track tools,
  Deco tools and the Hz tool).
- **Tile selection out of undo history** (on by default; `Alt+E` → Misc → **Exclude tile selection
  from undo history**) — the game saves an undo step on every tile click, so Ctrl+Z walks back through
  selections and a click wipes redo. With this on, Ctrl+Z goes straight to the last edit and selecting
  keeps redo; undoing an edit still restores the selection it was made with.
- **On-screen key hints** — a translucent card in the bottom-right lists the keys live in the current
  context that have no button of their own. Keys that belong to a button sit on the button:
  hovering a toolbar tool shows its key after its name (`1`–`0`, `Shift+F` for the Hz tool),
  and hovering the Quickchart button lists every quick-chart key. The card rides above the
  event timeline and sizes itself to its content. A key leaves the card once you have used it
  three times in a session, so the card shrinks to what you haven't picked up yet; `Alt+E`
  stays and opens the full list. **Show learned key hints again**
  (`Alt+E` → Keybinds) brings every row back, and the card can be turned off
  (`Alt+E` → Features).

---

## Experimental: patterns & technical kit

Off by default — turn on **Experimental tools** on the Features tab. Built from a scan of 295
published charts (`tools/chart-scan`): most repeated events there are placed one at a time.
Everything below writes ordinary game events, one undo per write.

- **Patterns panel** (panel rail · *Patterns*). Build events on a tile with the game's inspector,
  select it, **Capture**, then:
  - **Train** — the captured events every N beats across a tile range. Beats are musical:
    subdivisions and magic shapes keep the spacing, a real tempo change re-derives it.
  - **Ramp** — copies of one captured event with fields moving start → end through an ease;
    one per tile, or all on its own tile (a cascade, e.g. MoveTrack angle offsets stepping by 25).
    **Step** instead takes a *group* of tiles and repeats its events on the groups after it, adding
    the same amount to a field each time: any number, position or colour, `-` to go down (a colour
    takes a signed hex, e.g. `-101010`). A tile that already has the event (same type, tag,
    angle offset and tile range) gets its values changed,
    so writing again after a tweak never doubles anything.
    With a PositionTrack in the group, **Keep each group in one piece** works out the position
    offsets from the rotation and radius, so turned groups hold their shape and the planets land on
    every tile (it switches Stick to Floors on where needed). **Gap between groups** is the
    distance into the next group in tiles: 1 touches, 1.6 leaves space.
    Example, steps curling along an arc: rotation 157.5 and scale 200 on the first tile of a
    3-tile group plus a ScaleRadius of 200, 8 groups, -22.5 per group for rotation, -14 for both
    scales, gap 1.6. Tiles after the last group keep its rotation and scale until the next event.
  - **Camera** — zoom punch / rotation sway pulses (a set plus a tween back) every N beats.
  - **Retime** — one BPM SetSpeed per tile so a free-angle run keeps an even rhythm: uniform 1/N
    beat, or *Fit run* (keeps the run's length). The tile after the range gets its old speed back;
    holds, pauses and free-roam in the range are refused.
- **Tile menu** (right-click) — *Hide / show tile* (PositionTrack opacity 0 on just that tile;
  hidden tiles get a dotted ring while editing), *Place track segment* (move the mouse, click to
  drop; snaps to ½ tile, Alt for free, Esc cancels), and on a multi-selection *Retime…* /
  *Patterns…* (*Create multitrack from selection* sits there too, outside Experimental). Right-clicking a midspin, or a selection or picks
  holding midspins, adds *Hide midspin(s)* at the bottom: the midspin goes in the editor and in
  play, as if it was never there. A chord's midspin takes its ~0° pseudo tile with it (the tile
  before, when it turns under 5°), the way chord levels hide them: a clear just-this-tile
  ColorTrack on both, PositionTrack scale 0 on the 999 and the tile icons off (the level's Hide
  state back on the next tile). A 999 beside a hold tile keeps its size and is hidden by the clear
  colour alone: the hold bar takes its width from the tiles on either side. The 999 sits on the tile before and the pseudo tile under the
  next, so the track reads straight through. A plain midspin (no pseudo tile) sends the next tile
  back onto the one before it, so the two would stack with their own turns: both are hidden the
  same way and one stand-in tile (a floor decoration that fades in and out with the track) is drawn
  there from the first tile's entry to the last one's exit, across runs of hidden midspins. A Twirl
  on a hidden tile keeps its swirl: the stand-in shows it, and after a chord the next tile gets a
  stand-in carrying it (twirls that cancel show none). While editing, hidden midspins (and their
  pseudo tiles) still show, tinted in Sapphire's accent colour and drawn over the tiles around
  them, so they can be seen and picked, midspins the level hides itself with its own clear
  ColorTrack included (the dotted ring is only for tiles hidden with *Hide / show tile*); that
  tint is Sapphire's alone and never reaches play or the saved level.
  *Show midspin(s)* takes back exactly what was added, and every hide or show redraws the
  stand-ins for the whole level.
- Keybinds for both ship **unbound** (Keybinds tab → Experimental).

## Multitrack

No longer behind **Experimental tools** (since 1.0.0-a11): it works whenever the editor suite is on.
Its *Multitrack: edit as track / back* key ships **unbound** (Keybinds tab → Tools).

- **Multitrack** (tile menu · *Create multitrack here*, then *Edit multitrack*). A decorative
  second track. Creating or editing one, or clicking any of its objects (a fake tile or planet),
  opens it in the track editor (below); picked from the decorations menu instead, an object stays
  there to edit as a decoration. **Quick edit (tile keys)** in its palette charts it with the
  normal tile keys instead:
  they add fake tiles after a cursor ring, Backspace deletes, ←/→ move, **I** twirls, Esc leaves.
  Two fake planets play it at its own BPM, starting a set number of host beats after the host tile.
  **Create multitrack from selection** (or *from picked tiles*) is the reverse of Insert hits
  below: the chosen main tiles move onto a new multitrack, each at its own time (a SetSpeed in the
  track wherever the gap to the next tile changes), above the tile before the first one. They stay
  real presses on the main track, only hidden there with their icons, and Insert hits leaves their
  beats alone; deleting the multitrack shows them again. The first tile, midspins and tiles already
  moved are skipped, holds become plain tiles on the track, and the main planets still pass over the
  hidden tiles.
  The palette sets BPM, start, **position X/Y** (one edit moves every fake tile, both planets and
  the decorations made inside), **relative to** the host tile or the **camera** (the whole track
  then stays put on screen; it is saved at opacity 0 with its planets hidden, so the editor without
  Sapphire doesn't show it over the level, and play turns it on), size, colours (a new track starts with the game's default track colour, #debb7b,
  and the level's track style), hiding outside the run (the planets hide with it), the **tile animation** (*Like the main
  track*, the default: each fake tile appears and goes as the game's AnimateTrack makes the main
  track's tiles do at the host (the lead counted in the tempo where that AnimateTrack sits, as the
  game counts it, so a fast or slow fake tile keeps the main track's timing), then as the track's own AnimateTrack says, in the track editor's
  playtest too; *Custom*: fading passed tiles and the reveal and appear rows below), a **fake end tile** (Portal icon on the last tile; a SetSpeed in the track shows the game's
  rabbit/snail on its tile) and a **hit event tag**:
  events carrying that event tag are copied onto every fake hit (keep the originals off). A
  **hitsound** (with `▶` to listen, and its volume) plays on every fake hit, so the second track is
  heard as well as seen. **Advanced** opens the track style and the opacity it fades in to. With
  hiding on: how early, how slowly and with which ease it fades in, and the **fade-out** delay,
  length and ease after its last beat; with a *Custom* tile animation also whether to **reveal**
  the whole track at once or **tile by tile** (each tile fades in its lead ahead of its own beat)
  and the **appear** scale, X/Y offset and spin it grows from (a **Start animation** preset fills
  them: Fade, Grow, Grow and spin, Drop, Rise, Slide from left or right). With passed-tile fade on: its length and ease, and the scale, offset and spin passed
  tiles move to (an **End animation** preset: Fade, Shrink, Shrink and spin, Fall, Float up, Slide
  left or right); the end tile takes that pose as the track fades out. Earlier tiles draw on top of later ones, so a path that crosses itself stays
  readable; the planets draw above every tile. On the end tile the planets keep orbiting, as at a
  real level's end, until the track hides (or the level ends). A track draws **under the main track** unless
  **Over the main track** is on (then over its planets too); among tracks, the higher **Layer**
  goes on top, and the later track on a tie. The
  editor's direction-button ring follows the cursor, and the key pointing back deletes, as on a
  real tile. Each edit touches only that track's decorations, never the level's others,
  and stays one undo step. It is saved in an editor comment on the host, so the level plays
  without the mod. In the editor a tile-placed track always shows; a camera-placed one shows only
  while it is open or a selected tile falls inside its run, so it does not cover the screen on every
  tile. Play shows a track by its own hiding setting.
  The **track editor** (*Edit multitrack*, or *Edit as track* in the quick palette) swaps the
  multitrack in as the level itself, so every game and Sapphire tool works on it (SetSpeed, Pause,
  pseudo, shapes, quick chart, tile events). The main track stays on screen as a dimmed still copy,
  in place (not for a camera-placed track). Undo there only undoes multitrack edits, and playtest
  plays it in sync with the song, count-in included. The palette stays on screen with the same
  settings except BPM, which is the level's own song setting; changing the start or the BPM
  re-syncs the song at once. *Back to main* (palette, the chip at the top, or Esc with nothing
  selected) brings the main level
  back, writes the edited track and its settings into it as one undo step and syncs it with the main
  track; Quick edit and Delete go back first.
  The fake track is drawn from the game's own floors (SetSpeed, Pause and PositionTrack included).
  MoveTrack becomes MoveDecorations on the fake tiles, and the planets ride the tiles it moves; camera, flash, filter, bloom, shake, screen,
  background, sound and text events move to the host at the same moment in the song; decorations
  made inside are placed next to the fake track. A camera relative to the player, RecolorTrack,
  holds and free roam can't be drawn there and are counted in the message; a hold's tiles still
  show the hold arrow and release icon, the arrow even where the game shows a speed or twirl icon. Once the track has a
  SetSpeed, Pause, Hold or PositionTrack, its BPM and tile keys in the palette say *Edit as track
  to change this*.
  **Press its hits on the main track** (palette switch, on for a new track; a track from an older
  Sapphire is on if its hits were inserted) makes the track's beats real presses on the main track:
  each hit splits its main tile with an invisible midspin, so no main tile moves in place or time.
  Sapphire keeps the multitracks in step with the main track when you press Play, when you leave the
  track editor and when you flip the switch, if a tile's time or a track changed since (no sync while
  you edit; until then the switch reads *updates on Play*). A sync rebuilds every multitrack first,
  so a level made with an older Sapphire comes fully up to date, and is not an undo step of its own:
  undo goes back to before your edit, and the next sync brings that up to date. Every event a track
  writes (its decoration moves, sounds and baked events) sits on the main tile playing at its time,
  a hit's on that hit's tile, instead of all on the host; a camera move relative to its tile stays on
  the host. A hit within 5 ms of a main hit becomes a chord (a second press half a degree later), except
  a track's end tile, which is that main hit and adds no press. Split
  tiles are hidden and drawn again by a floor decoration that appears and goes with the level's tile
  animation at that tile, its lead counted in the tempo where the AnimateTrack sits, as the game
  counts it. Three or more hidden floors in a row share one clear ColorTrack carried from the first,
  with the track colour back on the next tile (when that colour is a single one; an animated colour
  gets one just-this-tile ColorTrack per floor, so its pattern never restarts); every sync first puts every
  tile back. The track's own hitsound stays and plays over the presses (pick None for the presses alone). Hits inside a hold keep
  the hold on its first key: the tap runs through two invisible midspins and an auto one
  (AutoPlayTiles) carries the planet onto the rest of the hold, so letting go of that key still
  ends it. There, a tap pressed before the previous tap's exact moment is lost (the game drops
  presses while the planet waits for the auto tile); the message counts taps closer than the
  Perfect window at the hold's speed as *too close in holds*. A split hold keeps its hold arrow and
  the level's orbit radius; its tile is drawn over the pieces' hold bars and under the planets, with its hold arrow (even over a
  SetSpeed's rabbit/snail), and slides over the hold to one radius short of the next tile, the planets
  sliding with it, and **Mute hold sounds in tapped holds** (palette, on by default) silences the hold sounds of
  every piece from the first tap to the last, so only the hold's own start and end are heard.
  A tap off the beat would break the rainbow of the hold's line, so there Sapphire hides the pieces' lines behind one
  drawn line, and each piece's own line fades in as the planet crosses it. The drawn line is a picture saved beside the
  level (`sapphire-hold-….png`): share it with the level. An unsaved level, or a track that is hidden or animates in or
  out, keeps the game's lines.
  **Fingers per tapped hold** (palette, 1–10, 1 by default) starts every hold the track taps as a chord of that many
  keys, half a degree apart with the hold's own press last, so the player holds with that many fingers, on either hand,
  and plays the hits with the rest. Letting any of those fingers go before the hold ends is a death, also at a hit in the hold. Sapphire
  does that check, in the editor and in play; without it the level still plays, but the game lets all but one of the
  fingers go around each hit. The extra presses sit at the end of the tile before
  the hold; when that is the level's first tile, a hold, a midspin, a Pause or free roam, they are counted as skipped. Hits
  on a midspin, Pause or
  free-roam tile are counted and skipped. Switching every track off puts the main track back. A
  RecolorTrack or MoveTrack opacity over the range
  can show the hidden floors.

## Playback & misc tweaks

- **Loading screen** (macOS) — now part of PrismLib, with a switch each for the logo and the bar in Prism settings
  (`Alt+P` → Screen → Loading screen); while the game enters a level, leaves one, or opens one in the editor, a
  thin bar fills in the middle of the screen under the Prism logo, so a long load no longer looks like a freeze. It keeps
  moving while the game itself is stuck. The game can't report progress mid-load, so the bar fills over
  the time the same load took last time (a level never loaded is guessed from its file size), slows
  near the end if the load runs long, and fills the rest once the level runs smoothly.
- **Parallel decoration loading** (`Alt+E` → Misc, on by default; ported from Quartz) — before a level
  opens, in the editor or from the level list, its decoration images are decoded on several threads at
  once and handed to the game ready-made, instead of the game reading them one by one while it stands
  still. Decoration-heavy levels open much faster, and the loading bar counts them ("120/386
  decorations loaded"). An image that can't be decoded this way loads the
  game's own way. When Quartz is installed with its own copy on, Quartz's does the work.
- **Render resolution** — the resolution chip on the timeline, beside the hitsound chip (or `Alt+E` →
  Misc → **Render resolution**), draws the level below the screen's resolution, in the editor and while
  playing, so heavy levels run lighter on big screens; text and menus stay at full resolution. **Auto**
  is the screen's own size; the common heights under it (2160p, 1440p, 1080p, 900p, 720p, 540p) keep
  the screen's shape, and the list shows the size each comes to. The chip shows the height in use and
  lights while it is below the screen's. The game already draws play mode into an off-screen image
  stretched over the screen; this makes that image smaller, and draws the editor the same way while
  the setting is below Auto (clicks still land on the tile under the mouse). Filters sized in screen
  pixels (blur, pixelate, glow) look a little different below Auto.
- **Practice pitch** — `scnEditor.playbackSpeed` (the game's native lever; hitsounds follow).
- **Non-destructive pitch overlay**.
- **WASD** camera pan.
- **Hitsounds** — the ringing-tile chip beside the edit/play mode chip (a pencil while editing,
  the two planets while playing) (or `Alt+H`) mutes the editor's hitsounds without touching the
  game's saved volume, PlaySound events included; muted, the tile's sound waves turn into a ✕. Every hitsound picker has a `▶` to listen to it first.
- **Autoplay pause and hide-UI-during-autoplay** are the game's own editor settings; `Alt+E` →
  Features → **Autoplay** shows the same three switches. Sapphire only adds a rebindable key.
- **Autoplay-pause key**, live **tile-angle readout** — `Angle 90° at 120 BPM (240 eff BPM)`: the
  tile's bpm after SetSpeed, and the rate it is actually hit at (bpm × 180/angle, so a 90° tile
  reads double). Toggle the bpm part in `Alt+E` → Features → **Effective BPM**. It also shows how far
  the tile's sweep starts from the beat (its hit, plus its own pause or hold): `150° to next beat` after
  a 30° grace, or `on beat`. Beats count in the chart's base tempo from tile 1, pauses and holds
  included, and the degrees are at the tile's own speed, so the number is the angle that lands the next
  tile on the beat. Toggle it with **Angle to next beat**. Common sweeps also show the note they play in
  the base tempo: 180° ♩, 90° ♪, 45° ♬, 120° ♩³ and 60° ♪³ (triplets), 30° ♬³, 270° ♩. and 135° ♪.
  (dotted), so 90° at double speed reads ♬. The base tempo is detected from the chart: the level BPM
  (folded into 80-300), moved only by a speed change **Chart analysis** calls a tempo change; a power-of-two
  or magic-shape change is a subdivision and keeps it. Between tempo changes the base takes the
  power-of-two octave the chart spends the most time in, so a slow intro charted at half time (100 before
  a ×2 to 200) doesn't halve the rest: the base is 200 there too. A speed that leaves the base and
  comes back to it (or a subdivision of it) within 32 beats is an excursion, not a tempo change: Hz
  charting (a buzz at 2722 inside 400) and one-tile sync tiles keep the base, and the beats they take
  count at it. A rit or accel (three or more distinct speeds, each step within 15%) is real tempo even
  when it comes back, so the grid follows it. With a **tempo map** the grid is the map's: the beat and
  `° to next beat` count the map's beats from tile 1.
- **Edit / Play mode** — one chip above the timeline, left of the difficulty chip; clicking it
  swaps the two (or `Alt+M`). There is no third state, so the chip always reads the mode you are in.
  - **Edit** is the clean charting screen: Sapphire overlays and the key viewer stand down, and
    the game's difficulty / no-fail / autoplay icons and hit error meter hide. Starting a
    playtest turns autoplay on — uncheck **Autoplay in edit mode** (`Alt+E` → Features) if you
    would rather play it yourself.
  - **Play** is the playtest mirror: no-fail on (optional — turn it off to feel the misses),
    autoplay left as you set it (turn on **Autoplay off in play mode** in `Alt+E` → Features to have
    it switched off), timeline hidden, every Sapphire surface hidden **except the pitch overlay**, and
    tile placement and deletion refused so a stray key cannot edit the level you are auditioning.
    The corner master switch hides too, so the mode chip (or `Alt+E`) is the way back.
- **Timeline while playing** — while a play-test runs, the timeline keeps only the chips (edit/play
  mode, hitsounds, resolution, difficulty, no-fail, autoplay) and the pitch bar; the strip, tabs and
  transport come back when the run stops. In `Alt+E` → Features → Panels, **Timeline while playing**
  keeps all of it up (its playhead following the run), and **Hide everything while playing** takes
  the chips and pitch bar away too.
- **Idle editor frame rate** — `Alt+E` → Misc (Off, 60, 30, 15 fps; 60 by default). After a second
  without input the editor redraws only that often, so it uses less power while you read or think;
  any key, click, scroll or mouse move brings the full frame rate back at once. Play-tests, the audio
  window's preview and the camera preview are never limited. The memory cleanup the game runs each
  time a play-test stops (a freeze of about 0.2 s with a big level) also waits for that idle second.

  Autoplay and no-fail are asserted when you switch the mode on and when a playtest starts, not
  every frame, so flipping autoplay mid-run still works.

---

## Keybindings reference

| Key | Context | Action |
|---|---|---|
| `Alt+E` | anywhere | Open settings |
| `digits` | no tool/selection | Pick toolbar tool |
| `digits` | tile selected | Nth event of the dock category: switches to it if it isn't the picked one, else inserts it; `Enter` stamps |
| `/` | editor | Find an event: type its name, and `Enter` adds the top result to the selected tile |
| `G` | editor | Select events on / off; in it, `Ctrl/Cmd+G` groups the picked events |
| `Alt+L` | editor, timeline open | Reset the timeline's lane heights to the default |
| `[` / `]` | tile selected | Previous / next event category (`Shift` = first / last) |
| `Alt+Backspace` | tile selected | Delete every event on the selected tile(s) |
| `Alt+H` | editor | Hitsounds on / off |
| `Alt+M` | editor | Edit / play mode |
| `,` / `.` | editor | Previous tool / saved slot (`Shift+.` saves slot) |
| `Shift+K` | editor | Toggle Quick chart mode (the toolbar `Q` cell does the same) |
| `Shift+F` | editor | Toggle the Hz tool |
| `Shift+U` | editor | Toggle the chart helper |
| `I` `O` `[` `]` | Quick chart | Swirl / set speed / halve / double |
| `Shift+P` `Shift+L` `Shift+R` `Shift+O` `Shift+I` `Shift+G` `U` | Quick chart | Pause / location / move tile / hold / hold + extra hits / angle pad / edit |

The quick-chart and tool-slot rows above are **defaults**; rebind them in settings ▸ Keybinds. Defaults avoid the editor's 17 tile-placement letters (`a b c d e h j m n q s t v w
x y z`), which the game binds with **and** without `Shift` — so a bind on one of those steals
tile placement.
| `A` `N` | editor | Autoplay pan / no-fail toggle |
| `Esc` | editor | Close the topmost Sapphire surface, one per press |

---

## For developers

- **Build:** `./deploy.sh` — builds with **dotnet build** (SDK-style net48) and copies to
  `UMMMods/Sapphire`. Reload in-game with `Ctrl+F10`.
- **Release:** `./release.sh [version]` — tester zip; version bumps are user-driven.
- The SDK includes new C# files under `Sapphire/` automatically.
- Game types are researched from an IL dump (`monodis Assembly-CSharp.dll`), then grepped;
  verify field/method accessibility there before writing code.

See `CLAUDE.md` for architecture and conventions.
