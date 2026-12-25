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
2. Download `AutomateItemFilter` from [Releases](https://github.com/DereckAn/stardew-valley-mods/releases)
   and unzip it into the game's `Mods` folder.
3. Start the game once so Automate creates its settings, then close it.
4. In Automate's `config.json`, turn off its own mini shipping bin and make the filtered one run
   after the other machines:

   ```json
   "MachineOverrides": {
     "MiniShippingBin": { "Enabled": false },
     "DereckAn.AutomateItemFilter/MiniShippingBin": { "Priority": -2 }
   }
   ```

If step 4 is missing, Automate keeps selling everything, and the mod warns you each morning. If you
remove the mod, mini shipping bins stop taking items from chests until you enable Automate's again.

In co-op, the host needs the mod and these settings. Other players only need the mod to edit rules. Co-op
isn't tested yet.

## For developers

Players don't need this. To build the mod, install the .NET SDK, run `dotnet build mod` and copy `mod/bin`
into the game's `Mods` folder as `AutomateItemFilter`.

### How it works

- Automate doesn't let other mods replace its bin, so `FilteredBinFactory` adds one through the API's
  per-tile lookup while Automate's own is disabled. Nothing is patched.
- Rules are JSON in the bin's mod data, which the game saves and syncs in co-op.

### Test

`test/run.sh <save folder>` runs the real game on a temporary copy of a save and checks where the
items go. It takes about 40 seconds and opens a few game windows. Add `menu`, `night`,
`rules` or `speed` to run only that part.
