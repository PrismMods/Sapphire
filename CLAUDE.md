# Sapphire

ADOFAI editor-suite mod (UnityModManager) by QuartzTeam, split out of Topaz in July 2026.
Standalone: carries its own copy of Topaz's UI framework. Settings panel opens with Ctrl+E.

## Build & deploy

- `./deploy.sh` — builds with **xbuild** (Mono; NEVER `dotnet build`) and copies to
  `UMMMods/Sapphire`. The user reloads in-game (Ctrl+F10) and tests; iterate from their
  screenshots/reports.
- `./release.sh` — tester zip named with the git hash; `./release.sh <version>` bumps
  Info.json + VERSION.txt + `repository.json` (the UMM update feed). The USER decides
  versions; don't bump unprompted.
- The csproj uses an explicit `<Compile>` whitelist — every new .cs file must be added.
- **Public repo** (PrismMods/Sapphire). UMM auto-update is wired via `repository.json` +
  GitHub release assets — see the `update-feed` memory for the publish flow + landmines.

## Architecture

- `MainClass` — UMM entry; `SapphireTicker` (DDOL MonoBehaviour) drives every per-frame
  `Tick()`. **The call order in `SapphireTicker.Update` is the blast radius**: there is no
  per-module try/catch, so one throwing module kills every module ticked after it.
- `Editor/` is grouped by surface — one folder per area, namespace stays flat `Sapphire`:
  - `Chrome/` — the editor shell: toolbar, file chip / panel rail / event dock (`EditorChrome`
    proxies the game's own buttons; never reimplements game logic), master switch, tile menu,
    key hints, popups, handles, VFX preview, in-editor manual (`EditorHelp`/`EditorHelpKo`).
  - `Timeline/` — event timeline strip + transport + mode cluster (`EditorEvents`), pitch
    overlay, and the camera-keyframe stack (camera path, graph editor, bezier, ease picker).
  - `Events/` — event inspector/selector panels, copy + presets, bulk edit, timeline event
    rows, filter browser.
  - `Charting/` — tile geometry: `PseudoBuild` (the one builder for every pseudo/shape/angle
    run), shape library + store, quick chart, Hz tool.
  - `ModTools/` — the ported MSM / MappingHelper tools and their engines.
  - `Level/` — level settings menu, game settings, artist picker, decoration inspector.
- `UI/` — panel framework carried from Topaz (UICore/UIBuilder/TabRail/PageStack/Theme +
  `PanelKit`, the floating-window shell every palette is built on).
  Settings panel = four tabs, one file each under `UI/Pages/` (Features / Keybinds /
  Updates / Misc). Rebindable hotkeys: `Util/Keybinds.cs`.
- `Util/Tweaks.cs` — autoplay-pause key (transpiler target), Editor Mode, tile angle.
- Game types are researched from an IL dump: `monodis Assembly-CSharp.dll > /tmp/acs.il`,
  then grep. Verify field/method accessibility there before writing code.
- The game prints `Mods detected! Disabling exception capturing`, so a thrown exception is
  SILENT — not in Player.log, not in SapphireLog. Instrument; you cannot read the failure.

## Charting domain (ADOFAI)

Angles, spin, midspin, pseudo and the tile API: skill `sapphire-charting`. Load it before any
tile/pseudo/shape work; exhaustive detail lives in memory (`feature-backlog`, `game-il-facts`).

## Conventions

- Comments: terse "why" comments only; no banners, no narration of the diff. Keep
  landmine/gotcha substance.
- A user's reference `.adofai`/level proves a CONSTRUCTION, not which code path is broken.
  Confirm the exact path the user triggers (single-click vs batch, uniform vs custom) before
  "fixing" — a reference decoded as gospel led to reverting a correct single-click twice.
- Docs: keep `docs/FEATURES.md` ⇄ `docs/FEATURES.ko.md` in sync; both carry a top nav header
  (`| English | [한국어](FEATURES.ko.md) |`). Korean prose ends in `-니다` (no fragment+period);
  fixed terms — 동타 (pseudo), 드르륵 (zip), 소용돌이 (twirl), 도형 (shape), 빠른 차팅
  (quick chart), 각도 패드 (angle pad), 가감속 (ease). User-facing UI strings go through
  `Loc.T`; add EN→KO pairs in `Util/Loc.cs`.
- Credits: permission-based ports (named author + repo) live in README's Credits; acknowledge
  inspiration from mods whose author is unknown separately, and don't invent an author/URL.
- Mod UI glyphs: `Resources/SapphireSymbols.ttf` (DejaVu subset, built by
  `tools/build-symbol-font.py`) rides every panel font as a TMP fallback, so these blocks are
  SAFE in any label: arrows, Misc Technical, Control Pictures, Geometric Shapes (▲▼●○■), Misc
  Symbols (⚙ ♪), Dingbats (✓ ✕ ❚). Anything outside them (pictograms, emoji) still gets drawn
  procedurally. Adding a glyph = add it to `REQUIRED` in the script and rebuild the font.
  DejaVu stops short of the pictogram blocks — no 🔒 U+1F512 — so `PanelKit.DrawPadlock`
  and its `IconRect`/`IconBar`/`IconArc` primitives are the drawn path for that class.
- uGUI gotchas that have bitten: clicked Buttons stay selected and Space re-submits them
  (always deselect after click); `CanvasGroup.interactable=false` silently kills proxied
  Button clicks (fade with alpha 0 + blocksRaycasts false only); game code rewrites UI
  colors/text directly (use per-frame guards, not one-shot styling).
- Harmony: build against HarmonyX 2.10 but must run on native UMM's older Harmony — avoid
  2.10-only Patch overloads; attribute patches via PatchAll are safe.
