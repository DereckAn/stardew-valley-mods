# Greenhouse Colors

Content Patcher pack that lets you paint each greenhouse any color at Robin's, with the same
hue, saturation and brightness sliders the game uses for cabins and barns.

![The main greenhouse in blue, and mini and large greenhouses in many colors](colors.jpg)

Works on the main greenhouse and on both sizes from
[More Greenhouses](https://www.nexusmods.com/stardewvalley/mods/21778) (optional). Only the
frame is painted; the glass keeps its look.

## Use

At Robin's, open the menu for constructing farm buildings, choose to paint a building and click a
greenhouse. Each one keeps its own color, in every season:

![The same greenhouses in summer, fall and winter](seasons.jpg)

This picture also uses mods that recolor the scenery.

## Install

1. Install [SMAPI](https://smapi.io) and
   [Content Patcher](https://www.nexusmods.com/stardewvalley/mods/1915) 2.8.0 or later.
2. Download `GreenhouseColors` from [Nexus Mods](https://www.nexusmods.com/stardewvalley/mods/58123)
   or [Releases](https://github.com/DereckAn/stardew-valley-mods/releases), and unzip it into the game's `Mods` folder.

In co-op, every player needs it to see the colors.

Removing the pack is safe: greenhouses go back to the default look.

## For developers

Players don't need this. There's nothing to build: copy `pack` into the game's `Mods` folder as
`[CP] Greenhouse Colors`.

### How it works

- `Data/PaintData` says which buildings can be painted, and how dark or light they can get.
- `assets/*_PaintMask.png` marks the frame pixels in red. It matches the layout of the
  building's texture, so it must be redrawn if that layout changes.
