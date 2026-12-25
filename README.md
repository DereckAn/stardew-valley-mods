# Stardew Valley mods

Three mods for Stardew Valley 1.6.15 on computers, tested on a Mac. Each one works on its own.

| | Mod | What it does | Also needs |
|---|---|---|---|
| <img src="greenhouse-colors/colors.jpg" width="260" alt="Greenhouses in many colors"> | **[Greenhouse Colors](greenhouse-colors/)** | Paint each greenhouse any color at Robin's. | [Content Patcher](https://www.nexusmods.com/stardewvalley/mods/1915) |
| <img src="automate-item-filter/menu.png" width="260" alt="The rules menu of a mini shipping bin"> | **[Automate Item Filter](automate-item-filter/)** | Choose what each mini shipping bin sells when it's connected to Automate. | [Automate](https://www.nexusmods.com/stardewvalley/mods/1063) |
| <img src="mega-kegs/kegs.png" width="260" alt="A normal keg and the three bigger ones"> | **[Mega Kegs](mega-kegs/)** | Three bigger kegs that process 10, 100 or 999 items at once. | |

## Install

1. Install [SMAPI](https://smapi.io) 4.1.10 or later.
2. Download the mod's zip from [Releases](https://github.com/DereckAn/stardew-valley-mods/releases).
3. Unzip it into the game's `Mods` folder.
4. Start the game with SMAPI.

**Automate Item Filter needs one more step**, or Automate keeps selling everything. See
[its readme](automate-item-filter/#install).

## Co-op

| Mod | Who needs it | Tested in co-op |
|---|---|---|
| Greenhouse Colors | Every player, to see the colors | Yes |
| Automate Item Filter | The host, and anyone who edits rules | Not yet |
| Mega Kegs | Every player | Not yet |

## Development

The C# mods need the .NET SDK and the game with SMAPI installed. `dotnet build <mod>/mod` builds one. If the
game isn't in the default Steam folder on a Mac, add `-p:GamePath=<folder>`.

Each C# mod has a `test/run.sh` that runs the real game on a temporary copy of a save.

## License

[MIT](LICENSE) for the mods. The pictures show art from Stardew Valley, which belongs to ConcernedApe, and
from other mods. This project isn't affiliated with ConcernedApe.
