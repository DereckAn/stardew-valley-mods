# Stardew Valley mods

Five mods for Stardew Valley 1.6.15 on computers, tested on a Mac. Each one works on its own.

## [Greenhouse Colors](greenhouse-colors/)

Paint each greenhouse any color at Robin's. Needs
[Content Patcher](https://www.nexusmods.com/stardewvalley/mods/1915).

<img src="greenhouse-colors/colors.jpg" width="640" alt="Greenhouses in many colors">

## [Automate Item Filter](automate-item-filter/)

Choose what each mini shipping bin sells when it's connected to
[Automate](https://www.nexusmods.com/stardewvalley/mods/1063). Everything else stays in the chests.

<img src="automate-item-filter/menu.png" width="440" alt="The rules menu of a mini shipping bin">

## [Mega Kegs](mega-kegs/)

Three bigger kegs that process 10, 100 or 999 items at once, so you need fewer of them.

<img src="mega-kegs/kegs.png" width="440" alt="A normal keg next to the three bigger ones">

## [Big Farm Join](big-farm-join/)

Lets friends join very large farms through Steam, instead of being disconnected right away.

<img src="big-farm-join/progress.png" width="440" alt="The joining screen, with how much of the farm has loaded">

## [Smooth Tractor](smooth-tractor/)

Stops the freezes when [Tractor Mod](https://www.nexusmods.com/stardewvalley/mods/1401) harvests or waters a lot of land at once.

<img src="smooth-tractor/harvest.png" width="640" alt="Blueberries flying from the whole field to the tractor">

## Install

1. Install [SMAPI](https://smapi.io) 4.1.10 or later.
2. Download the mod's zip from Nexus Mods ([Greenhouse Colors](https://www.nexusmods.com/stardewvalley/mods/58123),
   [Automate Item Filter](https://www.nexusmods.com/stardewvalley/mods/58127),
   [Mega Kegs](https://www.nexusmods.com/stardewvalley/mods/58128)) or from [Releases](https://github.com/DereckAn/stardew-valley-mods/releases).
   In Releases it's under **Assets**, with the mod's name. You don't need "Source code".
3. Unzip it into the game's `Mods` folder.
4. Start the game with SMAPI.

You don't need to install .NET or build anything.

## Co-op

| Mod | Who needs it | Tested in co-op |
|---|---|---|
| Greenhouse Colors | Every player, to see the colors | Yes |
| Automate Item Filter | The host, and anyone who edits rules | Yes |
| Mega Kegs | Every player ([important](mega-kegs/#use)) | Yes |
| Big Farm Join | The host and the friend who joins | On one computer, not yet over the internet |
| Smooth Tractor | Everyone who drives a tractor | On one computer, not yet over the internet |

## For developers

Players don't need this. To build them, the C# mods need the .NET SDK and the game with SMAPI installed. `dotnet build <mod>/mod` builds one. If the
game isn't in the default Steam folder on a Mac, add `-p:GamePath=<folder>`.

`./pack.sh` builds the zips for a release in `dist/`.

Each C# mod has a `test/run.sh` that runs the real game on a temporary copy of a save.

## License

All rights reserved. You can use the mods in your own game, but ask before you change or reuse them. See the
[license](LICENSE) for the details. The pictures show art from Stardew Valley, which belongs to ConcernedApe, and
from other mods. This project isn't affiliated with ConcernedApe.
