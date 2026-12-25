# Greenhouse Colors

Content Patcher pack that lets you paint each greenhouse any color at Robin's, with the same
hue, saturation and brightness sliders the game uses for cabins and barns.

Works on the main greenhouse and on both sizes from
[More Greenhouses](https://www.nexusmods.com/stardewvalley/mods/21778) (optional). Only the
frame is painted; the glass keeps its look.

## Install

Copy `pack` into the game's `Mods` folder as `[CP] Greenhouse Colors`. In co-op, every player
needs it to see the colors.

Removing the pack is safe: greenhouses go back to the default look.

## How it works

- `Data/PaintData` says which buildings can be painted, and how dark or light they can get.
- `assets/*_PaintMask.png` marks the frame pixels in red. It matches the layout of the
  building's texture, so it must be redrawn if that layout changes.
