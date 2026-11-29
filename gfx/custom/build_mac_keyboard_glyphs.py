#!/usr/bin/env python3
"""Generate Control (caret) and Option keycaps at the prompt atlas's two scales.

Uses vector strokes matching the existing monochrome outline keycap system.
Run from any directory with the visual-test Python environment.
"""
from pathlib import Path

from PIL import Image, ImageDraw


def atlas(cell_size):
    # Supersample the vector strokes rather than enlarging the 1x bitmap.
    scale = 8
    unit = cell_size * scale / 22
    image = Image.new("RGBA", (2 * cell_size * scale, cell_size * scale))
    draw = ImageDraw.Draw(image)
    for index in range(2):
        offset = index * 22
        draw.rounded_rectangle(
            tuple(round(v * unit) for v in (offset + 1, 1, offset + 21, 21)),
            radius=round(3 * unit), outline="white", width=round(1.25 * unit))
        strokes = ([[(5, 13), (11, 8), (17, 13)]] if index == 0 else
                   [[(5, 8), (9, 8), (14, 14), (18, 14)], [(13, 8), (18, 8)]])
        for stroke in strokes:
            draw.line([(round((x + offset) * unit), round(y * unit)) for x, y in stroke],
                      fill="white", width=round(1.5 * unit), joint="curve")
    return image.resize((2 * cell_size, cell_size), Image.Resampling.LANCZOS)


if __name__ == "__main__":
    output = Path(__file__).resolve().parents[2] / "resources/game/classic/gfx/ui"
    for size, suffix in [(22, ""), (44, "2x")]:
        path = output / f"input_glyphs_mac{suffix}.png"
        atlas(size).save(path, optimize=True)
        print(path)
