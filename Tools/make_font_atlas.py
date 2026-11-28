#!/usr/bin/env python3
"""Renders a TrueType font into a sign font atlas: a glyph page (white, coverage in alpha) and its font XML.

The XML is the XNA bitmap font format Space Engineers and this mod's sign fonts read (Content/SignFonts/*/FontData.xml):
one <bitmap> per page and per glyph its origin, size, advance (aw) and left bearing (lsb). Every glyph cell has the same
height, from the highest point any glyph of the set reaches (round letters overshoot the cap height) to the lowest
descender, because the sign builder scales each glyph's cell to the line height: a taller cell would be squashed.

usage:
  make_font_atlas.py --font NunitoSans.ttf --weight 900 --name SignBold --out Assets/SignAtlas/Source/Fonts/SignBold

Needs Pillow.
"""
import argparse
import os
from xml.sax.saxutils import quoteattr

from PIL import Image, ImageDraw, ImageFont

DEFAULT_CHARS = ('ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789'
                 ' !"#%&\'()*+,-./:;<=>?@_')
PADDING = 6
PAGE_WIDTH = 1024


def load_font(font_path, size, weight):
    font = ImageFont.truetype(font_path, size)
    if weight:
        # A variable font: its weight axis set, every other axis at its default.
        values = []
        for axis in font.get_variation_axes():
            name = axis['name'].decode() if isinstance(axis['name'], bytes) else axis['name']
            values.append(max(axis['minimum'], min(axis['maximum'], weight)) if name == 'Weight' else axis['default'])
        font.set_variation_by_axes(values)
    return font


def render(font_path, size, chars, weight=None):
    font = load_font(font_path, size, weight)
    ascent, _ = font.getmetrics()
    # The line: from the highest to the lowest point any glyph of the set reaches. Starting at the cap top (of 'H')
    # would cut the overshoot of O, G, S off.
    top = min(font.getbbox(c, anchor='ls')[1] for c in chars if c.strip())
    bottom = max(font.getbbox(c, anchor='ls')[3] for c in chars if c.strip())
    height = bottom - top
    glyphs = []
    for c in chars:
        advance = int(round(font.getlength(c)))
        if not c.strip():
            glyphs.append((c, None, advance, 0))
            continue
        # The ink's own extent, measured on the pixels: the cell is the ink, the bearing where it starts.
        pen = size
        canvas = Image.new('L', (size * 4, height), 0)
        ImageDraw.Draw(canvas).text((pen, -top), c, font=font, fill=255, anchor='ls')
        box = canvas.getbbox()
        if box is None:
            glyphs.append((c, None, advance, 0))
            continue
        cell = canvas.crop((box[0], 0, box[2], height))
        glyphs.append((c, cell, advance, box[0] - pen))
    return glyphs, height


def pack(glyphs, height):
    """Rows of cells, left to right, in a page as tall as needed (a power of two)."""
    x = y = PADDING
    placed = []
    for c, cell, advance, lsb in glyphs:
        width = cell.width if cell else 1
        if x + width + PADDING > PAGE_WIDTH:
            x = PADDING
            y += height + PADDING
        placed.append((c, cell, advance, lsb, x, y))
        x += width + PADDING
    page_height = 64
    while page_height < y + height + PADDING:
        page_height *= 2
    page = Image.new('RGBA', (PAGE_WIDTH, page_height), (255, 255, 255, 0))
    for c, cell, advance, lsb, px, py in placed:
        if cell is not None:
            white = Image.new('RGBA', cell.size, (255, 255, 255, 255))
            white.putalpha(cell)
            page.paste(white, (px, py))
    return page, placed


def write_xml(path, name, face, size, height, page_name, page, placed):
    lines = ['<?xml version="1.0" encoding="UTF-8" ?>',
             '<font xmlns="http://xna.microsoft.com/bitmapfont" name=%s base="%d" height="%d" face=%s size="%d">'
             % (quoteattr(name), height, height, quoteattr(face), size),
             '<bitmaps>',
             '<bitmap id="0" name=%s size="%dx%d" />' % (quoteattr(page_name), page.width, page.height),
             '</bitmaps>',
             '<glyphs>']
    for c, cell, advance, lsb, x, y in placed:
        width = cell.width if cell else 0
        lines.append('<glyph ch=%s code="%04x" bm="0" origin="%d,%d" size="%dx%d" aw="%d" lsb="%d" />'
                     % (quoteattr(c), ord(c), x, y, width, height, advance, lsb))
    lines += ['</glyphs>', '</font>']
    with open(path, 'w', encoding='utf-8') as f:
        f.write('\n'.join(lines) + '\n')


def main():
    parser = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    parser.add_argument('--font', required=True, help='TrueType font file')
    parser.add_argument('--name', required=True, help='the font\'s name, as [font="name"] tags use it')
    parser.add_argument('--out', required=True, help='output folder')
    parser.add_argument('--size', type=int, default=96, help='render size in pixels (default 96)')
    parser.add_argument('--chars', default=DEFAULT_CHARS, help='the characters to include')
    parser.add_argument('--weight', type=int, help='a variable font\'s weight (e.g. 900)')
    args = parser.parse_args()
    os.makedirs(args.out, exist_ok=True)
    glyphs, height = render(args.font, args.size, args.chars, args.weight)
    page, placed = pack(glyphs, height)
    page_name = args.name + '_0.png'
    page.save(os.path.join(args.out, page_name))
    face = os.path.splitext(os.path.basename(args.font))[0] + (' %d' % args.weight if args.weight else '')
    write_xml(os.path.join(args.out, 'FontData.xml'), args.name, face, args.size, height, page_name, page, placed)
    print('%s: %d glyphs, line height %d px, page %dx%d' % (args.name, len(placed), height, page.width, page.height))


if __name__ == '__main__':
    main()
