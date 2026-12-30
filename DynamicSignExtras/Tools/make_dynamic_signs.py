"""Writes Content/Data/DynamicSigns.xml: what the Dynamic Floor Plan Sign mod needs to edit this mod's signs, each
with the design its editor starts from (the drawn default face as layers: make_textures.py).

usage: python3 make_dynamic_signs.py
"""
import math
import os
from xml.sax.saxutils import quoteattr

from make_textures import (COLORS, FRAME, HERE, MARGIN, RED, STOP, STOP_DESIGN, TRIANGLE_DROP, TRIANGLE_LINE, TRIANGLE_MARK,
                           WHITE, layout)
from signs import SIGNS, SMALL_SIGNS, TRIANGLE_RADIUS, triangle_corners

OUTPUT = os.path.join(HERE, "..", "Content", "Data", "DynamicSigns.xml")
# Any mask among the editor's bases: over the whole plate it is a plain color.
PLAIN_BASE = "Bases/WidePanel_Large_Mask"
ARROW = "Catalog/warning_arrow_up"
CIRCLE = "Shapes/Disc"


def color(rgb):
    return "#%02X%02X%02X" % rgb


class Recipe:
    def __init__(self, width, height):
        self.w, self.h = width, height
        self.layers = []

    def add(self, tag, cx, cy, width, height, **attributes):
        w, h = max(1, round(width)), max(1, round(height))
        values = dict(x=round(cx - w / 2), y=round(cy - h / 2), width=w, height=h, **attributes)
        self.layers.append("<%s %s />" % (tag, " ".join("%s=%s" % (k, quoteattr(str(v))) for k, v in values.items())))

    def box(self, width, height, rgb, radius=0.0, cx=None, cy=None, **more):
        self.add("Rect", self.w / 2 if cx is None else cx, self.h / 2 if cy is None else cy, width, height,
                 color=color(rgb), radius=round(radius, 2), **more)

    def text(self, line, rgb):
        w, h = math.ceil(layout(line)[-1][3]), line["height"]
        self.layers.append('<Text x="%d" y="%d" width="%d" height="%d" font="%s" color="%s" tracking="%s" scale="%s">%s</Text>' % (
            round((self.w - w) / 2), round((self.h - h) / 2), w, h, line["font"], color(rgb), line["tracking"],
            line["scale"], line["text"]))


def recipe(sign, width, height, scale):
    background, ink, _ = COLORS[sign.art]
    r = Recipe(width, height)
    r.add("Mask", width / 2, height / 2, width, height, sprite=PLAIN_BASE, color=color(background))
    plate = background
    if sign.shape == "rect":
        r.box(width - 0.1 * scale, height - 0.1 * scale, ink, 0.16 * scale)
        r.box(width - 0.19 * scale, height - 0.19 * scale, background, 0.115 * scale)
    elif sign.shape == "diamond":
        side = 2 * (((sign.width / 2 - MARGIN) * math.sqrt(2) + 0.07726) / 2 - FRAME)
        r.box((side - 0.1) * scale, (side - 0.1) * scale, ink, 0.12 * scale, rotation=45)
        r.box((side - 0.18) * scale, (side - 0.18) * scale, background, 0.08 * scale, rotation=45)
    elif sign.shape == "octagon":
        half, line = width / 2 - 0.07 * scale, 0.06 * scale
        for k in range(8):
            turn = math.radians(45 * k)
            # Laid along the edge, long enough to meet the next one's outer corner.
            r.box(2 * (half + line / 2) * math.tan(math.pi / 8), line, ink, cx=width / 2 + half * math.sin(turn),
                  cy=height / 2 - half * math.cos(turn), rotation=(-45 * k) % 360)
    elif sign.shape == "circle":
        inner = width - 0.52 * scale
        r.add("Mask", width / 2, height / 2, inner, inner, sprite=CIRCLE, color=color(WHITE))
        plate = WHITE
    elif sign.shape == "triangle":
        # The bars reach past the plate, over its rim.
        bleed = 0.03
        (x, y), _, _ = triangle_corners(sign)
        # From the triangle's middle, which is under its bounds' middle, to its plate's sides.
        middle, apothem = -y - x / math.sqrt(3), x / math.sqrt(3) + TRIANGLE_RADIUS - FRAME
        away = (apothem + (bleed - TRIANGLE_LINE) / 2) * scale
        for angle in (0, 120, 240):
            turn = math.radians(angle)
            r.box(2 * math.sqrt(3) * (apothem + bleed) * scale, (TRIANGLE_LINE + bleed) * scale, RED,
                  cx=width / 2 + away * math.sin(turn), cy=height / 2 + middle * scale + away * math.cos(turn),
                  rotation=angle)
        mark(r, ink, plate, TRIANGLE_MARK * scale, TRIANGLE_DROP * scale)
        return r.layers
    if sign.shape == "octagon":
        assert width == STOP_DESIGN
        r.text(STOP, ink)
        return r.layers
    mark(r, ink, plate, {"rect": 0.78 * min(width, height), "diamond": 1.2 * scale,
                         "circle": 1.45 * scale}[sign.shape])
    return r.layers


def mark(r, ink, plate, height, drop=0.0):
    """The vanilla screen's "this side up" mark (ScreenArea_cm), measured off it: shares of its outline's height."""
    cx, cy, line = r.w / 2, r.h / 2 + drop, max(2.0, height * 0.012)
    width, radius = 0.625 * height, 0.09 * height
    r.box(width, height, ink, radius, cy=cy, group=1)
    r.box(width - 2 * line, height - 2 * line, plate, radius - line, cy=cy, group=1)
    for side in (-1, 1):
        r.add("Mask", cx + side * 0.11 * height, cy - 0.05 * height, 0.14 * height, 0.38 * height, sprite=ARROW,
              color=color(ink), group=1)
    r.box(0.41 * height, 0.065 * height, ink, 0.01 * height, cx, cy + 0.23 * height, group=1)


def main():
    lines = ['<?xml version="1.0" encoding="utf-8"?>',
             '<!-- Written by Tools/make_dynamic_signs.py. Read by the Dynamic Floor Plan Sign mod: its editor and',
             '     designs work on these blocks. subtype, texture, width and height are all a sign needs. -->',
             '<DynamicSigns>']
    for sign in SIGNS + SMALL_SIGNS:
        w, h = sign.width - 2 * (MARGIN + FRAME), sign.height - 2 * (MARGIN + FRAME)
        scale = max(100.0, 600 / max(w, h))
        width, height = round(w * scale), round(h * scale)
        lines.append('  <Sign subtype="%s" texture="%s_cm" width="%d" height="%d">' % (sign.subtype, sign.material, width, height))
        lines.append('    <SignRecipe width="%d" height="%d">' % (width, height))
        lines += ["      " + layer for layer in recipe(sign, width, height, scale)]
        lines += ["    </SignRecipe>", "  </Sign>"]
    lines.append("</DynamicSigns>")
    with open(OUTPUT, "w") as f:
        f.write("\n".join(lines) + "\n")


if __name__ == "__main__":
    main()
