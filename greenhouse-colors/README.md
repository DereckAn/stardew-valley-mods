# Greenhouse Colors

Content Patcher pack that adds color choices to the greenhouses from
[More Greenhouses](https://www.nexusmods.com/stardewvalley/mods/21778). Pick one from
Robin's building appearance menu.

So far: a red mini greenhouse.

## Install

The recolored images aren't included, because they are based on another mod's art. Make them
from your own copy (needs [uv](https://docs.astral.sh/uv/)):

```bash
uv run recolor.py "<Mods>/[CP] ZZZ_MoreGreenhouses/assets/Greenhouse_Mini.png" pack/assets/mini_red.png
```

Then copy `pack` into the game's `Mods` folder as `[CP] Greenhouse Colors`.

Removing the pack is safe: greenhouses go back to the default look.
