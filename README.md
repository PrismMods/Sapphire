<div align="center">

  # Sapphire
  
  *An editor suite for A Dance of Fire and Ice (ADOFAI).*
  
  [![Latest Release](https://img.shields.io/github/v/release/PrismMods/Sapphire?include_prereleases&sort=date&label=release&logo=github&style=flat-square)](https://github.com/PrismMods/Sapphire/releases/latest)
  [![Downloads](https://img.shields.io/github/downloads/PrismMods/Sapphire/total?style=flat-square&logo=github&label=downloads)](https://github.com/PrismMods/Sapphire/releases)
</div>
<br>

Sapphire adds charting tools, an event timeline with camera keyframes, keyboard charting, song analysis and second tracks to the level editor. The mod is in alpha.

It needs ADOFAI 3.3 or later. On ADOFAI 2.9.8, use [1.0.0-a11](https://github.com/PrismMods/Sapphire/releases/tag/v1.0.0-a11).

### Install

Follow the [install guide](https://prismmods.github.io/sapphire/docs/install/). The [releases page](https://github.com/PrismMods/Sapphire/releases) has two downloads; install only one of them:

- `Sapphire-<version>.zip` for Celestine or UnityModManager
- `ML-Sapphire-<version>.zip` for MelonLoader

### Documentation

See [prismmods.github.io/sapphire/docs](https://prismmods.github.io/sapphire/docs/) and the [features page](docs/FEATURES.md).

### Notes

- **Unofficial.** Sapphire is not made by or affiliated with 7th Beat Games.
- **Stability.** Mods and mod loaders can crash the game or make it unstable. After the game updates, uninstall your mod loader, then install it again once your mods support the new version.
- **Major AI use.** AI tools wrote much of this project's code and documentation. People direct, review and test the work.

### Credits

Sapphire includes these projects with permission, with their interfaces rebuilt on its own framework:

- **MagicShapeMultiply** by [tjwogud](https://github.com/tjwogud/MagicShapeMultiply),
  continued by [JofoDuh](https://github.com/JofoDuh/MagicShapeMultiply): the engine that
  multiplies and creates magic shapes.
- **AdofaiMappingHelper** by [Sprout34](https://github.com/Sprout34/AdofaiMappingHelper):
  magic shape rotation, the track tools (fades, explosion, multi-track, size and generate)
  and the decoration tools (flipbook, video extraction, 3D stacks and lyrics). Sapphire
  renders the lyric images with TextMesh Pro instead of GDI+.

Other projects inspired specific features:

- **EditorCustomModules**: saving, copying and pasting events in the Inspector.
- **[Overlayer v5](https://github.com/modlist-org/Overlayer)** / **[O5Kit](https://github.com/modlist-org/O5Kit)**
  by modlist-org: label scrubbing with a wrapping cursor, middle-click reset and ranked search.
