# Automate Item Filter

SMAPI mod that lets you choose what each mini shipping bin sells when it's connected to
[Automate](https://www.nexusmods.com/stardewvalley/mods/1063) 2.6.1 or later. Anything that doesn't
match a bin's rules stays in the connected chests.

![The rules menu of a bin](menu.png)

## Use

Point at a mini shipping bin, or stand facing it, and press `R` (change it in `config.json`).

- Click an item in your inventory to add a rule for it.
- Click a rule's name to switch between one flavor, any flavor and the whole category.
- Click the quality to set the lowest one to sell.
- Use `-` and `+` to choose how many to keep.

Changes are saved right away. The bin doesn't sell while its menu is open.

### Who can edit

The host sees a button at the top of the menu, for co-op:

- **Everyone can edit** (default): every player who has the mod can change the rules.
- **Only the host can edit**: other players can open the menu and see the rules, but not change them.

It applies to every bin on the farm, and is saved with the farm.

## Rules

A bin sells an item if it matches any of its rules. A rule has:

- an item (any wine, or one flavor like grape wine) or a category (like fruit);
- optionally, a minimum quality;
- optionally, how many to keep in the connected chests. If several rules match an item, each one's
  amount is kept. Kegs and other machines can still use the kept items.

A bin with no rules sells nothing. Rules are saved on the bin, and are lost if you pick it up.

The normal shipping bin isn't filtered: Automate sells everything from chests connected to it.

## Install

1. Install [SMAPI](https://smapi.io) and [Automate](https://www.nexusmods.com/stardewvalley/mods/1063)
   2.6.1 or later.
2. Download `AutomateItemFilter` from [Nexus Mods](https://www.nexusmods.com/stardewvalley/mods/58127)
   or [Releases](https://github.com/DereckAn/stardew-valley-mods/releases), and unzip it into the game's `Mods` folder.

There's nothing to set up. While the mod is installed, it turns off Automate's own mini shipping bin, which
sells everything. Automate's settings menu may still show that bin as enabled, but it has no effect.

Automate's settings file isn't changed, so its bin works like before if you remove the mod. If you edited
those settings for version 0.1.0, set `MiniShippingBin` back to `"Enabled": true` when you remove it.

If an Automate update ever breaks this, the mod shows an error each morning, because Automate would sell
everything again.

In co-op, the host needs the mod. Other players only need the mod and Automate to see or edit rules.

## For developers

Players don't need this. To build the mod, install the .NET SDK, run `dotnet build mod` and copy `mod/bin`
into the game's `Mods` folder as `AutomateItemFilter`.

### How it works

- Automate always prefers its own bin over one from another mod. `FilteredBinFactory` adds one through the
  API's per-tile lookup, and a small Harmony patch makes Automate read its own bin as disabled.
- Rules are JSON in the bin's mod data, which the game saves and syncs in co-op.

### Test

`test/run.sh <save folder>` runs the real game on temporary copies of a save and checks where the items go.
It takes about a minute and opens a few game windows. The co-op test connects two games on the same computer.
Add `coop`, `menu`, `night`, `rules`, `settings` or `speed` to run only that part.
