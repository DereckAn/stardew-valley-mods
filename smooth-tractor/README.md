# Smooth Tractor

SMAPI mod that stops the freezes when [Tractor Mod](https://www.nexusmods.com/stardewvalley/mods/1401) works a lot of
land at once, without lowering its distance.

With a distance of 16, the tractor works on 1,089 tiles in a single moment. A field of blueberries drops about
3,300 single berries, and the game moves, collects and sends each one to the other players on its own. This mod drops
a few full stacks instead, and shows some of the items flying to you.

![Blueberries flying from the whole field to the tractor](harvest.png)

One action on a 33×33 field, in co-op through Steam:

| | Without the mod | With it |
|---|---|---|
| Watering | The other player is disconnected | Both stay connected |
| Breaking stones | 1.1 s freeze, then the other player is disconnected | 0.05 s |
| Cutting trees | The other player is disconnected | 0.1 s |
| Harvesting blueberries, other player* | 0.6 s freeze | 0.05 s |
| Harvesting blueberries, driver | 0.3 s | 0.15 s |

\* Measured with [Big Farm Join](https://github.com/DereckAn/stardew-valley-mods/pull/22), which keeps the connection open.

## Use

There's nothing to set up. Use the tractor like always.

- You get the same items, quality and XP. The drops appear next to the tractor, in stacks.
- The items that fly to you are only pictures, up to 150 at a time. The real ones are in the stacks. Other players don't
  see the pictures.
- If your bag is full, the stacks wait on the ground.
- Every tile is watered, but only some of the splashes are shown.
- Small areas, and everything you do without the tractor, look like before.

To turn off the flying items, set `FlyingItems` to `false` in the mod's `config.json`, which appears after you start the
game once.

In co-op, everyone who drives a tractor needs the mod.

**Trees in co-op:** without this mod, the lag can make both players' games drop the wood of the same tree. With it you
get the normal amount, which can look like less than before.

## Install

1. Install [SMAPI](https://smapi.io) and [Tractor Mod](https://www.nexusmods.com/stardewvalley/mods/1401).
2. Download `SmoothTractor` from [Releases](https://github.com/DereckAn/stardew-valley-mods/releases), and unzip it
   into the game's `Mods` folder.

You can remove it at any time. It doesn't change your save.

This is a separate mod. Please don't ask Tractor Mod's author for help with it.

## For developers

Players don't need this. To build the mod, install the .NET SDK, run `dotnet build mod` and copy `mod/bin`
into the game's `Mods` folder as `SmoothTractor`.

### How it works

While Tractor Mod works, or a tree it cut lands, a Harmony patch points the location's list of drops to a temporary
one. After that, equal items are stacked and go in the real list. This covers every way the game creates drops.
Artifacts and quest items stay as they are, because they do more when they're picked up.

The flying items are in `FlyingItems.cs`. They're drawn on the screen and never touch the real ones.

### Test

`test/run.sh <save folder>` runs a real tractor in the real game, on temporary copies of a save. It waters, harvests, breaks stones,
cuts trees and weeds, and harvests with a full bag: alone, and in co-op with each player driving. It compares the
result with a run without the mod. Steam must be running, and Tractor Mod must be in your `Mods` folder. Set
`JOBS` to run only some jobs, and use the test `allmods` to include all your mods.
