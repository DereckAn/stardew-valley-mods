# Mega Kegs

SMAPI mod that adds three bigger kegs. Each one does the work of many normal kegs at once, so you need
fewer of them. Normal kegs aren't changed.

![The three kegs next to a normal keg](kegs.png)

| Keg | Holds | Recipe | Unlocks at | Robin's price |
|---|---|---|---|---|
| Large Keg | 10 | 5 Kegs, 10 Iron Bars, 5 Oak Resin | Farming 9 | 10,000g |
| Giant Keg | 100 | 5 Large Kegs, 25 Gold Bars, 50 Hardwood | Farming 10 | 100,000g |
| Mega Keg | 999 | 5 Giant Kegs, 50 Iridium Bars, 200 Hardwood | Farming 10 | 1,000,000g |

## Use

Put a stack in, like you would with a normal keg. 100 starfruit in a Giant Keg give 100 starfruit wine,
in the same time and for the same price as 100 normal kegs.

- Smaller stacks work too, but the keg is busy until they're done.
- It takes everything a normal keg does, including crops added by other mods.
- Items that need several per drink count per drink: a Large Keg turns 50 coffee beans into 10 coffee.
  One stack of drinks is the most a keg can make, and a held stack is the most you can put in by hand.
- If you pick up a keg while it's working, you get the ingredients back.
- [Automate](https://www.nexusmods.com/stardewvalley/mods/1063) fills and empties them. It uses every stack
  of the same item and quality in a chest, but doesn't wait for more if there's less than the keg holds.

In co-op, every player needs the mod.

> [!WARNING]
> A player without the mod sees the new kegs as error items. If they hit one with a tool, the game destroys
> it with everything inside. The host sees a warning when a player joins without the mod.

## Install

1. Install [SMAPI](https://smapi.io).
2. Download `MegaKegs` from [Nexus Mods](https://www.nexusmods.com/stardewvalley/mods/58128) or
   [Releases](https://github.com/DereckAn/stardew-valley-mods/releases), and unzip it into the game's `Mods` folder.

If you remove the mod, the kegs show as error items. They and their contents come back when you reinstall it,
but don't hit them with a tool before that: the game destroys them.

## For developers

Players don't need this. To build the mod, install the .NET SDK, run `dotnet build mod` and copy `mod/bin`
into the game's `Mods` folder as `MegaKegs`.

### How it works

The kegs use the normal keg's own `Data/Machines` entry, so other mods' keg recipes apply to them. The game
loads one keg's worth of items, then a Harmony patch loads the rest of the stack.

Their sprites are the game's own keg, recolored when the game starts, so the mod doesn't include a copy of the art.

### Test

`test/run.sh <save folder>` runs the real game on temporary copies of a save, which takes about a minute.
The co-op test connects two games on the same computer. Add the path of a mods folder to test with those mods too.
