#!/usr/bin/env python3
"""Renders a sign recipe (XML) into an image, from the sign atlas only (pack_sign_atlas.py).

A recipe stacks layers in order, positions in pixels of the sign:
  <SignRecipe name="..." width="437" height="438" source="WarningSigns/LargeWarningSign9.png">
    <Image sprite="Bases/YellowWarning_Triangle" x="0" y="0" />
    <Mask sprite="Icons/LargeWarningSign9_icon" color="#0A0A0A" x="37" y="161" />
    <Rect color="#FFFFFF" x="281" y="19" width="13" height="233" radius="6.5" />
    <Text font="SignBold" color="#F6BE0E" x="132" y="27" width="267" height="35" tracking="0.05">WARNING</Text>
  </SignRecipe>
Every layer's box (x, y, width, height) is before rotation; the optional rotation turns it about the box's center,
degrees counter-clockwise as seen. Image draws a color sprite, Mask a mask sprite (white, coverage in alpha) in a
color, both at their own size unless width and height are given. Text is laid out with the atlas font (advance and
bearing per glyph, plus the tracking: extra space after each character, in line heights), its ink scaled to the box's
height, squeezed by the optional scale (horizontal, along the line) and centered in the box; without tracking the ink
is stretched to the box instead. The mod draws designs the same way (Common/Warning/WarningTextLayout.cs). The source
names the vanilla sign the recipe recreates, under the local source folder (compare_recipes.py).

usage:
  compose_sign.py --atlas Assets/SignAtlas/SignAtlas.xml Assets/SignAtlas/Recipes/LargeWarningSign9.xml --out sign9.png

Needs Pillow.
"""
import argparse
import os
import xml.etree.ElementTree as ET

from PIL import Image, ImageDraw

FONT_NS = '{http://xna.microsoft.com/bitmapfont}'


class Font(object):
    """A bitmap font: per character its cell (coverage, line height tall; None for a blank), advance and bearing."""

    def __init__(self, height, glyphs):
        self.height = height
        self.glyphs = glyphs


def load_xna_font(path):
    """A font from an XNA bitmap font XML and its pages (make_font_atlas.py writes these)."""
    root = ET.parse(path).getroot()
    folder = os.path.dirname(path)
    pages = {int(b.get('id')): Image.open(os.path.join(folder, b.get('name'))).convert('RGBA')
             for b in root.iter(FONT_NS + 'bitmap')}
    glyphs = {}
    for g in root.iter(FONT_NS + 'glyph'):
        x, y = (int(v) for v in g.get('origin').split(','))
        w, h = (int(v) for v in g.get('size').split('x'))
        cell = pages[int(g.get('bm'))].crop((x, y, x + w, y + h)).getchannel('A') if w > 0 else None
        glyphs[g.get('ch')] = (cell, int(g.get('aw')), int(g.get('lsb')))
    return Font(int(root.get('height')), glyphs)


class Atlas(object):
    """The sign atlas: one texture with every sprite and font glyph, and its map (SignAtlas.xml)."""

    def __init__(self, path):
        root = ET.parse(path).getroot()
        self.texture = Image.open(os.path.join(os.path.dirname(path), root.get('texture'))).convert('RGBA')
        self.sprites = {}
        for s in root.iter('Sprite'):
            box = tuple(int(s.get(k)) for k in ('x', 'y', 'width', 'height'))
            self.sprites[s.get('name')] = (s.get('kind'), box)
        self.fonts = {}
        for f in root.iter('Font'):
            height = int(f.get('lineHeight'))
            glyphs = {}
            for g in f.iter('Glyph'):
                x, y, w = int(g.get('x', 0)), int(g.get('y', 0)), int(g.get('width', 0))
                cell = self.texture.crop((x, y, x + w, y + height)).getchannel('A') if w > 0 else None
                glyphs[g.get('ch')] = (cell, int(g.get('advance')), int(g.get('lsb', 0)))
            self.fonts[f.get('name')] = Font(height, glyphs)

    def sprite(self, name):
        kind, (x, y, w, h) = self.sprites[name]
        return kind, self.texture.crop((x, y, x + w, y + h))


def render_text(font, text, tracking=0.0):
    """
    The text's coverage at the font's own size, cropped to its ink. <tracking> is extra space after every character,
    in line heights (negative tightens).
    """
    height = font.height
    extra = tracking * height
    width = int(sum(font.glyphs[c][1] if c in font.glyphs else height // 3 for c in text)
                + max(0.0, extra) * len(text)) + height
    line = Image.new('L', (width, height), 0)
    pen = height / 2.0
    for c in text:
        if c not in font.glyphs:
            pen += height // 3 + extra
            continue
        cell, advance, lsb = font.glyphs[c]
        if cell is not None:
            line.paste(cell, (int(round(pen)) + lsb, 0), cell)
        pen += advance + extra
    box = line.getbbox()
    return line.crop(box) if box else line


def fit_tracking(font, text, width, height):
    """The tracking at which the text, scaled to <height>, is exactly <width> wide (its ink)."""
    plain = render_text(font, text)
    if len(text) < 2 or plain.height == 0:
        return 0.0
    scale = height / float(plain.height)
    # Each of the len - 1 gaps grows by the tracking; ink width is linear in it.
    return (width / scale - plain.width) / ((len(text) - 1) * font.height)


def hex_color(value):
    value = value.lstrip('#')
    return tuple(int(value[i:i + 2], 16) for i in (0, 2, 4))


def tint(alpha, color):
    image = Image.new('RGBA', alpha.size, hex_color(color) + (255,))
    image.putalpha(alpha)
    return image


def paste(canvas, image, x, y):
    """alpha_composite that also takes layers starting outside the canvas (a base cut a few pixels larger)."""
    left, top = max(0, -x), max(0, -y)
    if left or top:
        image = image.crop((left, top, image.width, image.height))
    canvas.alpha_composite(image, (max(0, x), max(0, y)))


def place(canvas, image, layer, box_w, box_h):
    """Pastes the image centered on the layer box's center, turned by the layer's rotation."""
    x, y = int(layer.get('x', 0)), int(layer.get('y', 0))
    rotation = int(layer.get('rotation', 0))
    if rotation:
        image = image.rotate(rotation, expand=True, resample=Image.BICUBIC)
    cx, cy = x + box_w / 2.0, y + box_h / 2.0
    paste(canvas, image, int(round(cx - image.width / 2.0)), int(round(cy - image.height / 2.0)))


def sized(image, layer):
    """A sprite at the layer's width and height, or its own size."""
    w, h = int(layer.get('width', 0)), int(layer.get('height', 0))
    if w > 0 and h > 0 and (w, h) != image.size:
        return image.resize((w, h), Image.LANCZOS)
    return image


def compose(recipe_path, atlas):
    root = ET.parse(recipe_path).getroot()
    canvas = Image.new('RGBA', (int(root.get('width')), int(root.get('height'))), (0, 0, 0, 0))
    for layer in root:
        if layer.tag == 'Image':
            _, image = atlas.sprite(layer.get('sprite'))
            image = sized(image, layer)
            place(canvas, image, layer, image.width, image.height)
        elif layer.tag == 'Mask':
            # A shape (white, coverage in alpha) in a color: a band, a panel, an icon.
            _, image = atlas.sprite(layer.get('sprite'))
            image = tint(sized(image, layer).getchannel('A'), layer.get('color'))
            place(canvas, image, layer, image.width, image.height)
        elif layer.tag == 'Rect':
            # A solid box; with a radius its corners are rounded (half the thickness: round caps).
            w, h = int(layer.get('width')), int(layer.get('height'))
            radius = float(layer.get('radius', 0))
            if radius > 0:
                # Drawn 4x and scaled down, for anti-aliased curves.
                big = Image.new('L', (w * 4, h * 4), 0)
                ImageDraw.Draw(big).rounded_rectangle((0, 0, w * 4 - 1, h * 4 - 1), radius * 4, fill=255)
                alpha = big.resize((w, h), Image.LANCZOS)
            else:
                alpha = Image.new('L', (w, h), 255)
            place(canvas, tint(alpha, layer.get('color')), layer, w, h)
        elif layer.tag == 'Text':
            w, h = int(layer.get('width')), int(layer.get('height'))
            tracking = layer.get('tracking')
            ink = render_text(atlas.fonts[layer.get('font')], layer.text or '', float(tracking) if tracking else 0.0)
            if tracking is None:
                # No tracking given: the ink is stretched to the box.
                ink = ink.resize((w, h), Image.LANCZOS)
            else:
                # Letters keep their proportions, one scale from the line's height, unless the line is squeezed.
                squeeze = float(layer.get('scale', 1))
                ink = ink.resize((max(1, int(round(ink.width * h / float(ink.height) * squeeze))), h), Image.LANCZOS)
            place(canvas, tint(ink, layer.get('color')), layer, w, h)
    return canvas


def main():
    parser = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    parser.add_argument('recipe')
    parser.add_argument('--atlas', required=True, help='the atlas map (SignAtlas.xml)')
    parser.add_argument('--out', required=True)
    args = parser.parse_args()
    compose(args.recipe, Atlas(args.atlas)).save(args.out)


if __name__ == '__main__':
    main()
