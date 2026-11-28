#!/usr/bin/env python3
"""Packs every sign asset into one atlas: a texture and its map (SignAtlas.png, SignAtlas.xml), plus the two
inputs of the mod's textures, in the source folder (bake_sign_atlas.sh turns them into DDS): SignAtlas_cm.png (the colors, metalness 0
in alpha) and SignAtlas_alphamask.png (the coverage in gray).

From the local source folder (not in git; see its README):
  Bases/**/*.png    color sprites (plates, sign bases), as they are; *_Mask.png are mask sprites
  Icons/*.png       mask sprites: white, the icon's coverage in alpha, tinted by the recipe
  Catalog/*.png     mask sprites as Icons/: the former floor plan icon catalog (extract_catalog_icons.py)
  FloorPlan/*.png   color sprites: the floor plan marker pieces; *_Mask.png masks: its frame (extract_floor_plan.py)
  Fonts/*/FontData.xml   bitmap fonts (make_font_atlas.py): every glyph cell, as a mask, named after its folder
and two drawn here: Shapes/Solid (a full mask, for boxes) and Shapes/Disc (an anti-aliased disc, for round caps).
Sprites are named by their path without the extension ("Bases/YellowWarning", "Icons/LargeWarningSign9_icon").
Each is padded with copies of its edge pixels so filtering at its border never reads a neighbor. The texture is the
smallest of a few power-of-two sizes it fits in.

The map:
  <SignAtlas texture="SignAtlas.png" width="4096" height="2048" padding="2">
    <Sprite name="Bases/YellowWarning" kind="Color" x=".." y=".." width=".." height=".." />
    <Font name="SignBold" face="NunitoSans 900" lineHeight="89">
      <Glyph ch="A" x=".." y=".." width=".." advance=".." lsb=".." inkTop=".." inkBottom=".." />
      (cells are lineHeight tall; inkTop/inkBottom bound the ink's rows in the cell; blanks have no box)
    </Font>
  </SignAtlas>

usage:
  pack_sign_atlas.py --source Assets/SignAtlas/Source --out Assets/SignAtlas

Needs Pillow and numpy.
"""
import argparse
import glob
import os
import sys
import xml.etree.ElementTree as ET
from xml.sax.saxutils import quoteattr

import numpy as np
from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import compose_sign  # noqa: E402

PADDING = 2
DISC = 64
SIZES = [(2048, 2048), (4096, 2048), (4096, 4096), (8192, 4096)]
NAME = 'SignAtlas'


def mask_sprite(alpha):
    image = Image.new('RGBA', alpha.size, (255, 255, 255, 255))
    image.putalpha(alpha)
    return image


def collect(source):
    """(name, kind, image) for every sprite, and the fonts as (name, face, Font)."""
    sprites = []
    for path in sorted(glob.glob(os.path.join(source, 'Bases', '**', '*.png'), recursive=True)):
        name = os.path.splitext(os.path.relpath(path, source))[0].replace(os.sep, '/')
        image = Image.open(path)
        if name.endswith('_Mask'):
            sprites.append((name, 'Mask', mask_sprite(image.convert('L'))))
        else:
            sprites.append((name, 'Color', image.convert('RGBA')))
    for folder in ('Icons', 'Catalog'):
        for path in sorted(glob.glob(os.path.join(source, folder, '*.png'))):
            name = os.path.splitext(os.path.relpath(path, source))[0].replace(os.sep, '/')
            sprites.append((name, 'Mask', mask_sprite(Image.open(path).convert('RGBA').getchannel('A'))))
    for path in sorted(glob.glob(os.path.join(source, 'FloorPlan', '*.png'))):
        name = os.path.splitext(os.path.relpath(path, source))[0].replace(os.sep, '/')
        if name.endswith('_Mask'):
            sprites.append((name, 'Mask', mask_sprite(Image.open(path).convert('L'))))
        else:
            sprites.append((name, 'Color', Image.open(path).convert('RGBA')))
    sprites.append(('Shapes/Solid', 'Mask', mask_sprite(Image.new('L', (8, 8), 255))))
    big = Image.new('L', (DISC * 4, DISC * 4), 0)
    ImageDraw.Draw(big).ellipse((0, 0, DISC * 4 - 1, DISC * 4 - 1), fill=255)
    sprites.append(('Shapes/Disc', 'Mask', mask_sprite(big.resize((DISC, DISC), Image.BOX))))
    fonts = []
    for path in sorted(glob.glob(os.path.join(source, 'Fonts', '*', 'FontData.xml'))):
        name = os.path.basename(os.path.dirname(path))
        face = ET.parse(path).getroot().get('face', name)
        fonts.append((name, face, compose_sign.load_xna_font(path)))
    return sprites, fonts


class Skyline(object):
    """Bottom-left skyline packing: each box goes where its top ends lowest."""

    def __init__(self, width, height):
        self.width, self.height = width, height
        self.line = [[0, 0, width]]  # segments: x, y, width

    def place(self, w, h):
        best = None
        for i, (x, _, _) in enumerate(self.line):
            if x + w > self.width:
                break
            y, right, j = 0, x + w, i
            while self.line[j][0] < right:
                y = max(y, self.line[j][1])
                j += 1
                if j == len(self.line):
                    break
            if y + h <= self.height and (best is None or (y + h, x) < (best[1] + h, best[0])):
                best = (x, y)
        if best is None:
            return None
        x, y = best
        # The new segment, then what is left of the ones it covers.
        line = []
        for sx, sy, sw in self.line:
            if sx + sw <= x or sx >= x + w:
                line.append([sx, sy, sw])
                continue
            if sx < x:
                line.append([sx, sy, x - sx])
            if sx + sw > x + w:
                line.append([x + w, sy, sx + sw - x - w])
        line.append([x, y + h, w])
        line.sort()
        merged = [line[0]]
        for s in line[1:]:
            if s[1] == merged[-1][1] and merged[-1][0] + merged[-1][2] == s[0]:
                merged[-1][2] += s[2]
            else:
                merged.append(s)
        self.line = merged
        return best


def pack(items):
    """Places (key, image) items, largest first, in the smallest size that holds them all: {key: (x, y)}, size."""
    order = sorted(items, key=lambda item: (-item[1].height, -item[1].width))
    for size in SIZES:
        skyline = Skyline(*size)
        places = {}
        for key, image in order:
            spot = skyline.place(image.width + 2 * PADDING, image.height + 2 * PADDING)
            if spot is None:
                break
            places[key] = (spot[0] + PADDING, spot[1] + PADDING)
        else:
            return places, size
    raise SystemExit('the sprites do not fit in %dx%d' % SIZES[-1])


COVER_CELLS = 16


def cover(image):
    """The sprite's drawn area as a COVER_CELLS x COVER_CELLS grid (a cell drawn when any of its pixels passes the
    alpha cut), one hex row of COVER_CELLS bits each, bit 0 the left cell; None when every cell is drawn. The model
    builder stacks layers by it, so a layer only steps in front of what it really overlaps."""
    alpha = np.asarray(image)[..., 3] >= 128
    h, w = alpha.shape
    xs = np.linspace(0, w, COVER_CELLS + 1).round().astype(int)
    ys = np.linspace(0, h, COVER_CELLS + 1).round().astype(int)
    rows = []
    full = True
    for r in range(COVER_CELLS):
        bits = 0
        for c in range(COVER_CELLS):
            y0, y1 = ys[r], max(ys[r + 1], ys[r] + 1)
            x0, x1 = xs[c], max(xs[c + 1], xs[c] + 1)
            if alpha[y0:min(y1, h), x0:min(x1, w)].any():
                bits |= 1 << c
            else:
                full = False
        rows.append('%04X' % bits)
    return None if full else ''.join(rows)


def padded(image):
    """The image with its edge pixels repeated PADDING times around it."""
    a = np.pad(np.asarray(image), ((PADDING, PADDING), (PADDING, PADDING), (0, 0)), mode='edge')
    return Image.fromarray(a, 'RGBA')


def main():
    parser = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    parser.add_argument('--source', required=True, help='the local source folder')
    parser.add_argument('--out', required=True, help='where SignAtlas.png and SignAtlas.xml go')
    args = parser.parse_args()
    sprites, fonts = collect(args.source)
    items = [(('sprite', name), image) for name, _, image in sprites]
    for font_name, _, font in fonts:
        items += [(('glyph', font_name, ch), mask_sprite(cell))
                  for ch, (cell, _, _) in font.glyphs.items() if cell is not None]
    places, (width, height) = pack(items)

    texture = Image.new('RGBA', (width, height), (255, 255, 255, 0))
    for key, image in items:
        x, y = places[key]
        texture.paste(padded(image), (x - PADDING, y - PADDING))
    texture.save(os.path.join(args.out, NAME + '.png'), optimize=True)
    # The DDS inputs: colors with metalness 0, and the coverage as gray.
    rgba = np.asarray(texture)
    color = rgba.copy()
    color[..., 3] = 0
    Image.fromarray(color, 'RGBA').save(os.path.join(args.source, NAME + '_cm.png'))
    Image.fromarray(np.repeat(rgba[..., 3:4], 3, axis=2), 'RGB').save(os.path.join(args.source, NAME + '_alphamask.png'))

    lines = ['<?xml version="1.0" encoding="utf-8"?>',
             '<SignAtlas texture="%s.png" width="%d" height="%d" padding="%d">' % (NAME, width, height, PADDING)]
    for name, kind, image in sprites:
        x, y = places[('sprite', name)]
        grid = cover(image)
        lines.append('  <Sprite name=%s kind="%s" x="%d" y="%d" width="%d" height="%d"%s />'
                     % (quoteattr(name), kind, x, y, image.width, image.height,
                        '' if grid is None else ' cover="%s"' % grid))
    for font_name, face, font in fonts:
        lines.append('  <Font name=%s face=%s lineHeight="%d">' % (quoteattr(font_name), quoteattr(face), font.height))
        for ch in sorted(font.glyphs):
            cell, advance, lsb = font.glyphs[ch]
            if cell is None:
                lines.append('    <Glyph ch=%s advance="%d" />' % (quoteattr(ch), advance))
            else:
                x, y = places[('glyph', font_name, ch)]
                rows = np.nonzero(np.asarray(cell).max(1) > 0)[0]
                lines.append('    <Glyph ch=%s x="%d" y="%d" width="%d" advance="%d" lsb="%d" inkTop="%d" inkBottom="%d" />'
                             % (quoteattr(ch), x, y, cell.width, advance, lsb, rows[0], rows[-1] + 1))
        lines.append('  </Font>')
    lines.append('</SignAtlas>')
    with open(os.path.join(args.out, NAME + '.xml'), 'w', encoding='utf-8') as f:
        f.write('\n'.join(lines) + '\n')
    used = sum(image.width * image.height for _, image in items)
    print('%s: %d sprites, %d glyphs in %dx%d (%.0f%% used)'
          % (NAME, len(sprites), len(items) - len(sprites), width, height, 100.0 * used / (width * height)))


if __name__ == '__main__':
    main()
