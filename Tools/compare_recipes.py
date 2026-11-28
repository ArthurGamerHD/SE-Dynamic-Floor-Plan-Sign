#!/usr/bin/env python3
"""Writes one comparison image per sign recipe: the vanilla sign, our recreation (compose_sign.py, from the atlas
only) and the pixels whose palette class differs, side by side at full size, with the scores in a caption.

usage:
  compare_recipes.py --atlas Assets/SignAtlas/SignAtlas.xml --source Assets/SignAtlas/Source
                     --out Assets/SignAtlas/Source/Compare [recipe.xml ...]
  (no recipes: every Recipes/*.xml beside the atlas; the vanilla signs are read from the source folder)

Needs Pillow and numpy.
"""
import argparse
import glob
import os
import sys
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import compose_sign  # noqa: E402

PALETTE = np.array([(240, 240, 240), (245, 185, 20), (18, 18, 18), (20, 140, 80), (30, 85, 150), (160, 30, 30)])
GAP = 16
CAPTION = 28
BACKGROUND = (48, 48, 48)


def classes(rgb):
    return ((rgb[:, :, None, :] - PALETTE[None, None]) ** 2).sum(-1).argmin(-1)


def compare(recipe, atlas, source_root):
    source = ET.parse(recipe).getroot().get('source')
    original = Image.open(os.path.join(source_root, source)).convert('RGB')
    made = compose_sign.compose(recipe, atlas)
    ours = Image.new('RGB', made.size, tuple(PALETTE[0]))
    ours.paste(made, (0, 0), made)
    a = np.asarray(original).astype(int)
    b = np.asarray(ours).astype(int)
    differs = classes(a) != classes(b)
    agreement = 1 - differs.mean()
    color = np.abs(a - b).mean()
    # The differences: the vanilla sign faded, the differing pixels in red.
    faded = (a * 0.3 + 255 * 0.7).astype('uint8')
    faded[differs] = (220, 30, 30)
    diff = Image.fromarray(faded)

    w, h = original.size
    name = os.path.splitext(os.path.basename(recipe))[0]
    sheet = Image.new('RGB', (w * 3 + GAP * 4, h + GAP * 2 + CAPTION * 2), BACKGROUND)
    draw = ImageDraw.Draw(sheet)
    draw.text((GAP, GAP), '%s    class agreement %.1f%%    mean color difference %.1f'
              % (name, agreement * 100, color), fill=(235, 235, 235), font_size=18)
    for i, (image, label) in enumerate(((original, 'vanilla'), (ours, 'ours'), (diff, 'differences'))):
        x = GAP + i * (w + GAP)
        draw.text((x, GAP + CAPTION), label, fill=(170, 170, 170), font_size=16)
        sheet.paste(image, (x, GAP + CAPTION * 2))
    return name, sheet, agreement, color


def main():
    parser = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    parser.add_argument('recipes', nargs='*')
    parser.add_argument('--atlas', required=True, help='the atlas map (SignAtlas.xml)')
    parser.add_argument('--source', required=True, help='the local source folder, with the vanilla signs')
    parser.add_argument('--out', required=True)
    args = parser.parse_args()
    recipes = args.recipes or sorted(glob.glob(os.path.join(os.path.dirname(args.atlas), 'Recipes', '*.xml')))
    os.makedirs(args.out, exist_ok=True)
    atlas = compose_sign.Atlas(args.atlas)
    for recipe in recipes:
        name, sheet, agreement, color = compare(recipe, atlas, args.source)
        sheet.save(os.path.join(args.out, name + '.png'))
        print('%-26s %5.1f%%  %4.1f' % (name, agreement * 100, color))
    print('%d comparisons in %s' % (len(recipes), args.out))


if __name__ == '__main__':
    main()
