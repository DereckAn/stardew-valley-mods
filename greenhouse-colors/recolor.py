# /// script
# dependencies = ["pillow"]
# ///
"""Recolor the wood frame of a greenhouse image. Glass and plants keep their colors.

Usage: uv run recolor.py <source.png> <output.png>
"""
import colorsys
import sys
from pathlib import Path

from PIL import Image

# Target frame color: hue (0-1), saturation multiplier, brightness multiplier.
RED = (0.0, 1.3, 1.3)


def recolor(pixel, color=RED):
    r, g, b, a = pixel
    h, s, v = colorsys.rgb_to_hsv(r / 255, g / 255, b / 255)
    if a == 0 or not (15 <= h * 360 <= 45 and s >= 0.45):  # wood browns only
        return pixel
    hue, sat, val = color
    rgb = colorsys.hsv_to_rgb(hue, min(s * sat, 1), min(v * val, 1))
    return (*(round(c * 255) for c in rgb), a)


if __name__ == "__main__":
    # Self-check: wood turns red, glass and transparent pixels don't change.
    r, g, b, _ = recolor((142, 99, 61, 255))
    assert r > 150 and g == b < 80
    for keep in [(161, 204, 223, 255), (157, 226, 255, 172), (142, 99, 61, 0)]:
        assert recolor(keep) == keep

    source, output = sys.argv[1:]
    image = Image.open(source).convert("RGBA")
    pixels = image.load()
    for y in range(image.height):
        for x in range(image.width):
            pixels[x, y] = recolor(pixels[x, y])
    Path(output).parent.mkdir(parents=True, exist_ok=True)
    image.save(output)
