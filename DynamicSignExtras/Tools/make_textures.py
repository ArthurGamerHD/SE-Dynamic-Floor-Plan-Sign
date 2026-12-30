"""Draws the demo signs' faces (PNG), one texture over each sign's whole plate: the sign's colors and border with the
vanilla LCDs' "this side up" mark on them (STOP on the octagon), or sample highway wording instead.

usage: python3 make_textures.py [--highway] [out folder]
"""
import math
import os
import sys
import xml.etree.ElementTree as ET

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from signs import MARGIN, SIGNS, TRIANGLE_RADIUS, triangle_corners  # noqa: E402

FONT = os.path.join(HERE, "..", "..", "Assets", "SignAtlas", "Source", "Fonts", "SignBold", "NunitoSans.ttf")
ATLAS = os.path.join(HERE, "..", "..", "DynamicFloorPlanSign", "Content", "Data", "SignAtlas", "SignAtlas.xml")
# From the model's edge to its plate (WarningSignEaster2), metres.
FRAME = 0.72156 - 0.6653
SCREEN_AREA = os.path.expanduser("~/.local/share/Steam/steamapps/common/SpaceEngineers/Content/Textures/Models/Cubes/"
                                 "ScreenArea_cm.DDS")
SUPERSAMPLE = 2
GREEN, BLUE, WHITE, BLACK, YELLOW = (0, 96, 62), (0, 63, 135), (240, 240, 236), (18, 18, 18), (246, 190, 14)
RED = (178, 24, 32)


COLORS = {"5x3": (GREEN, WHITE, 192), "3x3": (GREEN, WHITE, 256), "2x3": (BLUE, WHITE, 256), "2x2": (WHITE, BLACK, 256),
          "Panel": (GREEN, WHITE, 512), "Diamond": (YELLOW, BLACK, 512), "Octagon": (RED, WHITE, 512),
          "Circle": (RED, BLACK, 512),
          "Triangle": (WHITE, BLACK, 512)}
# The triangle's border; the mark on it: its height and how far under the sign's centre it is, where the plate is wide.
TRIANGLE_LINE, TRIANGLE_MARK, TRIANGLE_DROP = 0.15, 0.9, 0.36

# The octagon's wording, in the sign editor's terms: heights in pixels of its 600 px design.
STOP = {"text": "STOP", "font": "SignBold", "height": 210, "scale": 0.6, "tracking": 0.085}
STOP_DESIGN = 600


def layout(line):
    """The line as the main mod lays it out (WarningTextLayout): (letter, x0, y0, x1, y1) of each letter's ink."""
    font = next(f for f in ET.parse(ATLAS).getroot().iter("Font") if f.get("name") == line["font"])
    glyphs = {g.get("ch"): g for g in font.iter("Glyph")}
    extra, pen, placed = line["tracking"] * int(font.get("lineHeight")), 0.0, []
    for ch in line["text"]:
        g = glyphs[ch]
        placed.append((ch, round(pen) + int(g.get("lsb")), g))
        pen += int(g.get("advance")) + extra
    top, bottom = min(int(g.get("inkTop")) for _, _, g in placed), max(int(g.get("inkBottom")) for _, _, g in placed)
    down = line["height"] / (bottom - top)
    across, left = down * line["scale"], placed[0][1]
    return [(ch, (x - left) * across, (int(g.get("inkTop")) - top) * down, (x - left + int(g.get("width"))) * across,
             (int(g.get("inkBottom")) - top) * down) for ch, x, g in placed]


class Face:
    def __init__(self, sign, background, ink, pixels_per_metre, border=True):
        self.w = sign.width - 2 * (MARGIN + FRAME)
        self.h = sign.height - 2 * (MARGIN + FRAME)
        self.size = tuple(int(round(v * pixels_per_metre / 4)) * 4 for v in (self.w, self.h))
        self.s = self.size[0] * SUPERSAMPLE / self.w
        self.image = Image.new("RGB", tuple(v * SUPERSAMPLE for v in self.size), background)
        self.draw = ImageDraw.Draw(self.image)
        self.ink, self.background = ink, background
        if border:
            self.panel(0, 0, self.w, self.h, 0.05, ink, background, 0.045, 0.16)

    def polygon(self, sides, inset, color):
        """A regular polygon standing on a side, inset from the plate's edge."""
        turn = math.pi / sides
        radius = (self.w / 2 - inset) / math.cos(turn)
        self.draw.polygon([((self.w / 2 + radius * math.sin(turn * (2 * i + 1))) * self.s,
                            (self.h / 2 + radius * math.cos(turn * (2 * i + 1))) * self.s) for i in range(sides)], color)

    def triangle(self, sign, inset, color):
        """The sign's triangle with sharp corners, its sides inset from the plate's edge."""
        reach = 2 * (TRIANGLE_RADIUS - FRAME - inset)
        self.draw.polygon([((self.w / 2 + x + reach * math.sin(turn)) * self.s,
                            (self.h / 2 - y - reach * math.cos(turn)) * self.s) for (x, y), turn in
                           zip(triangle_corners(sign), (math.radians(a) for a in (120, 0, 240)))], color)

    def diamond(self, half, radius, color):
        """A rounded square of the given half side, standing on its corner."""
        mask = Image.new("L", self.image.size, 0)
        c = self.image.size[0] / 2
        ImageDraw.Draw(mask).rounded_rectangle((c - half * self.s, c - half * self.s, c + half * self.s,
                                                c + half * self.s), radius * self.s, 255)
        self.image.paste(color, mask=mask.rotate(45, Image.BICUBIC))

    def rect(self, x0, y0, x1, y1, color, radius=0.0):
        s = self.s
        self.draw.rounded_rectangle((x0 * s, y0 * s, x1 * s, y1 * s), radius * s, color)

    def panel(self, x0, y0, x1, y1, inset, line, fill, thickness, radius):
        self.rect(x0 + inset, y0 + inset, x1 - inset, y1 - inset, line, radius)
        t = inset + thickness
        self.rect(x0 + t, y0 + t, x1 - t, y1 - t, fill, max(0.0, radius - thickness))

    def text(self, x, y, height, words, anchor="lm", color=None, fit=None):
        """Cap height in metres; fit: the widest it may be."""
        font = ImageFont.truetype(FONT, 100)
        font.set_variation_by_axes(self.axes(font))
        cap = -font.getbbox("H", anchor="ls")[1]
        size = height * self.s * 100 / cap
        width = font.getlength(words) * size / 100
        if fit and width > fit * self.s:
            size *= fit * self.s / width
        font = ImageFont.truetype(FONT, int(size))
        font.set_variation_by_axes(self.axes(font))
        box = font.getbbox("H", anchor="ls")
        # Centred on the capitals, not on the font's line.
        base = y * self.s - (box[1] + box[3]) / 2
        self.draw.text((x * self.s, base), words, color or self.ink, font=font, anchor=anchor[0] + "s")

    def line(self, line, design):
        """A line of the editor's lettering, centred, on a design this many pixels wide."""
        letters, scale = layout(line), self.image.size[0] / design
        x = self.image.size[0] / 2 - letters[-1][3] * scale / 2
        y = self.image.size[1] / 2 - line["height"] * scale / 2
        font = ImageFont.truetype(FONT, 1000)
        font.set_variation_by_axes(self.axes(font, 900))
        for ch, x0, y0, x1, y1 in letters:
            ink = Image.new("L", (1400, 1600), 0)
            ImageDraw.Draw(ink).text((200, 100), ch, 255, font=font)
            box = [round(v) for v in (x + x0 * scale, y + y0 * scale, x + x1 * scale, y + y1 * scale)]
            ink = ink.crop(ink.getbbox()).resize((box[2] - box[0], box[3] - box[1]), Image.LANCZOS)
            self.image.paste(self.ink, tuple(box[:2]), ink)

    @staticmethod
    def axes(font, weight=800):
        values = []
        for axis in font.get_variation_axes():
            name = axis["name"].decode() if isinstance(axis["name"], bytes) else axis["name"]
            values.append(weight if "eight" in name else axis["default"])
        return values

    def arrow(self, cx, cy, size, direction, color=None):
        points = [(0, -.5), (.4, -.05), (.12, -.05), (.12, .5), (-.12, .5), (-.12, -.05), (-.4, -.05)]
        turn = {"up": lambda x, y: (x, y), "right": lambda x, y: (-y, x), "left": lambda x, y: (y, -x),
                "down": lambda x, y: (-x, -y)}[direction]
        self.draw.polygon([((cx + turn(x, y)[0] * size) * self.s, (cy + turn(x, y)[1] * size) * self.s)
                           for x, y in points], color or self.ink)

    def this_side_up(self, height, drop=0.0):
        """The vanilla screen's mark in the sign's ink, its outline this high (metres), centred or this far under."""
        mark = Image.open(SCREEN_AREA).convert("L")
        mark = mark.crop(mark.point(lambda v: 255 if v > 24 else 0).getbbox())
        size = (round(height * self.s * mark.width / mark.height), round(height * self.s))
        mark = mark.resize(size, Image.LANCZOS)
        x, y = ((a - b) // 2 for a, b in zip(self.image.size, size))
        self.image.paste(self.ink, (x, y + round(drop * self.s)), mark)

    def save(self, path):
        image = self.image.resize(self.size, Image.LANCZOS).convert("RGBA")
        # Alpha is the metalness.
        image.putalpha(0)
        image.save(path)


def base(sign):
    """The sign's colors and border, nothing on it."""
    background, ink, density = COLORS[sign.key]
    f = Face(sign, background, ink, density, border=sign.shape == "rect")
    if sign.shape == "diamond":
        # The plate's half side: the vanilla corners cut the diamond's points (build_models.CORNER_CUT).
        side = ((sign.width / 2 - MARGIN) * math.sqrt(2) + 0.07726) / 2 - FRAME
        f.diamond(side - 0.05, 0.12, ink)
        f.diamond(side - 0.09, 0.08, background)
    elif sign.shape == "octagon":
        f.polygon(8, 0.04, ink)
        f.polygon(8, 0.1, background)
    elif sign.shape == "circle":
        f.polygon(128, 0.26, WHITE)
    elif sign.shape == "triangle":
        f.triangle(sign, -0.1, RED)
        f.triangle(sign, TRIANGLE_LINE, background)
    return f


def draw_default(sign):
    if sign.shape == "octagon":
        return draw_octagon(sign)
    f = base(sign)
    if sign.shape == "triangle":
        f.this_side_up(TRIANGLE_MARK, TRIANGLE_DROP)
        return f
    # As high as the outline fits, whatever the shape.
    f.this_side_up({"rect": 0.78 * min(f.w, f.h), "diamond": 1.2, "circle": 1.45}[sign.shape])
    return f


def draw_5x3(sign):
    f = base(sign)
    split = 7.7
    f.rect(split - 0.025, 0.095, split + 0.025, f.h - 0.095, WHITE)
    f.text(0.55, 1.0, 0.62, "Mars Base", fit=3.7)
    f.text(split - 0.45, 1.0, 0.62, "12 km", "rm")
    f.text(0.55, 2.3, 0.62, "Trade Hub", fit=3.7)
    f.text(split - 0.45, 2.3, 0.62, "28 km", "rm")
    f.rect(0.5, 3.25, split - 0.4, 3.3, WHITE)
    for x in (1.5, split / 2, split - 1.5):
        f.arrow(x, 5.2, 2.3, "up")
    f.rect(split + 0.45, 0.55, f.w - 0.45, 1.65, YELLOW, 0.1)
    centre = (split + f.w) / 2
    f.text(centre, 1.1, 0.6, "EXIT 42", "mm", BLACK)
    f.text(centre, 2.75, 0.62, "Ice Lake", "mm", fit=3.7)
    f.arrow(centre, 5.2, 2.3, "right")
    return f


def draw_3x3(sign):
    f = base(sign)
    f.rect(4.6, 0.42, 6.95, 1.22, YELLOW, 0.1)
    f.text(5.775, 0.82, 0.42, "EXIT 42", "mm", BLACK)
    f.text(0.45, 0.82, 0.42, "ORBITAL LOOP", fit=3.85)
    f.rect(0.4, 1.55, f.w - 0.4, 1.6, WHITE)
    for i, (place, distance) in enumerate((("Mars Base", "12 km"), ("Trade Hub", "28 km"), ("Ice Lake", "64 km"))):
        y = 2.3 + i * 1.12
        f.text(0.45, y, 0.55, place, fit=4.3)
        f.text(f.w - 0.45, y, 0.55, distance, "rm")
    f.rect(0.4, 5.25, f.w - 0.4, 5.3, WHITE)
    for x in (1.4, f.w / 2, f.w - 1.4):
        f.arrow(x, 6.25, 1.3, "up")
    return f


def draw_2x3(sign):
    f = base(sign)
    f.text(f.w / 2, 0.85, 0.48, "SERVICES", "mm", fit=4.0)
    f.rect(0.4, 1.4, f.w - 0.4, 1.45, WHITE)
    for i, (place, distance) in enumerate((("Hydrogen", "2 km"), ("Medbay", "5 km"), ("Repairs", "5 km"),
                                           ("Refinery", "9 km"))):
        y = 2.1 + i * 0.98
        f.text(0.4, y, 0.38, place, fit=2.6)
        f.text(f.w - 0.4, y, 0.38, distance, "rm")
    f.arrow(f.w / 2, 6.45, 1.1, "right")
    return f


def draw_2x2(sign):
    f = base(sign)
    f.text(f.w / 2, 0.75, 0.5, "SPEED", "mm")
    f.text(f.w / 2, 1.5, 0.5, "LIMIT", "mm")
    f.text(f.w / 2, 2.85, 1.45, "100", "mm", fit=4.0)
    f.text(f.w / 2, 4.2, 0.38, "m/s", "mm")
    return f


def draw_panel(sign):
    f = base(sign)
    f.text(0.2, 0.45, 0.28, "EXIT 42", fit=1.3)
    f.text(0.2, 0.95, 0.24, "500 m")
    f.arrow(1.9, f.h / 2, 0.6, "right")
    return f


def draw_diamond(sign):
    f = base(sign)
    f.text(f.w / 2, 0.83, 0.24, "SHIP", "mm")
    f.text(f.w / 2, 1.19, 0.24, "CROSSING", "mm", fit=1.55)
    f.text(f.w / 2, 1.55, 0.24, "AHEAD", "mm")
    return f


def draw_octagon(sign):
    f = base(sign)
    f.line(STOP, STOP_DESIGN)
    return f


def draw_circle(sign):
    f = base(sign)
    f.text(f.w / 2, f.h / 2, 0.85, "50", "mm", fit=1.45)
    return f


def draw_triangle(sign):
    f = base(sign)
    f.text(f.w / 2, f.h / 2 + 0.3, 0.8, "!", "mm")
    return f


DRAW = {"Triangle": draw_triangle, "Diamond": draw_diamond, "Octagon": draw_octagon, "Circle": draw_circle, "5x3": draw_5x3, "3x3": draw_3x3, "2x3": draw_2x3, "2x2": draw_2x2, "Panel": draw_panel}


def main():
    args = sys.argv[1:]
    highway = "--highway" in args
    args = [a for a in args if a != "--highway"]
    out = args[0] if args else os.path.join(HERE, "build", "textures")
    os.makedirs(out, exist_ok=True)
    for sign in SIGNS:
        face = DRAW[sign.key](sign) if highway else draw_default(sign)
        face.save(os.path.join(out, sign.material + "_cm.png"))
        print(sign.material, face.size)
    # Flat normals, gloss of painted sheet metal in alpha.
    Image.new("RGBA", (16, 16), (128, 128, 255, 90)).save(os.path.join(out, "DynamicSign_ng.png"))


if __name__ == "__main__":
    main()
