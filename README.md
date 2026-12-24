<div align="center">

  English | [한국어](README_kr.md)
  
  # Sapphire
  
  *ADOFAI editor suite.*
  
  [![Latest Release](https://img.shields.io/github/v/release/PrismMods/Sapphire?include_prereleases&sort=date&label=release&logo=github&style=flat-square)](https://github.com/PrismMods/Sapphire/releases/latest)
  [![Downloads](https://img.shields.io/github/downloads/PrismMods/Sapphire/total?style=flat-square&logo=github&label=downloads)](https://github.com/PrismMods/Sapphire/releases)
  
  See the [features page](docs/FEATURES.md).
</div>
<br>

Needs ADOFAI 3.3 or later. On ADOFAI 2.9.8, use [1.0.0-a11](https://github.com/PrismMods/Sapphire/releases/tag/v1.0.0-a11).

### Install

Two builds, on the [releases page](https://github.com/PrismMods/Sapphire/releases). Install one, not both.

| Your mod loader | Download |
|---|---|
| Unity Mod Manager, or Celestine | `Sapphire-<version>.zip` |
| MelonLoader | `ML-Sapphire-<version>.zip` |

The [install guide](https://prismmods.github.io/sapphire/docs/install/) has the Unity Mod Manager steps.

#### MelonLoader

1. Install MelonLoader. On macOS and Linux, [Celestine Client](https://prismmods.github.io/celestine/) does it for you. UMMBridge is not needed.
2. Start the game once, then close it: MelonLoader makes its `Mods` folder on that start. In Steam, right-click **A Dance of Fire and Ice**, then **Manage**, **Browse local files**. The game folder opens.
3. Open the zip you downloaded, and open the `Mods` folder inside it. It holds `Sapphire.dll` and `SapphireFiles`.
4. Copy those two into the `Mods` folder in the game folder. Copy the two items, not the zip's `Mods` folder: macOS would replace yours, with every mod in it.
5. Start the game and open the level editor. The power button is in the top-right corner.

Your settings are in `UserData/Sapphire`, which no update touches. On its first start, this build copies the settings of a Unity Mod Manager Sapphire and turns that copy off in `UMMMods`.

To go back, close the game, delete `Sapphire.dll` and `SapphireFiles` from `Mods`, and install `Sapphire-<version>.zip` again. It keeps the settings it had before; changes made in the MelonLoader build stay in `UserData/Sapphire`.

### Notes

- **Unofficial.** Sapphire isn't made by or affiliated with 7th Beat Games.
- **Stability.** Mods and mod loaders can crash the game or make it unstable. After the game updates, uninstall your mod loader, then install it again once your mods support the new version.
- **Major AI use.** AI tools wrote much of this project's code and documentation. People direct, review and test the work.

### Credits

Integrated with permission, UI rebuilt on Sapphire's framework:

- **MagicShapeMultiply** by [tjwogud](https://github.com/tjwogud/MagicShapeMultiply),
  continued by [JofoDuh](https://github.com/JofoDuh/MagicShapeMultiply) — magic-shape
  multiply/create engine
- **AdofaiMappingHelper** by [Sprout34](https://github.com/Sprout34/AdofaiMappingHelper) —
  magic-shape rotate, track tools (fades/explosion/multi-track/size/generate), deco tools
  (flipbook/video extraction/3D stacks/lyrics; lyric PNG rendering rebuilt on TMP instead
  of GDI+)

Also thanks to:

- **EditorCustomModules** — inspiration for the Inspector's event save/copy/paste feature.
- **[Overlayer v5](https://github.com/modlist-org/Overlayer)** / **[O5Kit](https://github.com/modlist-org/O5Kit)**
  by modlist-org — inspiration for label scrubbing with a wrapping cursor, middle-click reset and
  ranked search.
