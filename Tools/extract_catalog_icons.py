#!/usr/bin/env python3
"""Cuts the floor plan editor's former icon catalog (Tools/sign_catalog_icons.json, the symbols the dev editor cut at
run time) out of the vanilla atlases as mask sprites for the sign atlas: pack_sign_atlas.py picks up
<source>/Catalog/*.png as "Catalog/<atlas>_<key>".

The rules are the runtime ones (MaskSources.AtlasSymbolMask): Dark keeps the pixels whose luminance is below the
threshold, Light those above it, Alphamask the atlas's own alphamask (decal stencils); excluded rectangles are cut
away. The stickers (whole vanilla panels) are left out: the warning sign templates already rebuild every one of them.

Also writes Catalog/names.json: sprite name -> the English display name, for the localization file.

usage: python3 -I Tools/extract_catalog_icons.py --content <SpaceEngineers/Content> --out Assets/SignAtlas/Source/Catalog
Needs Pillow and numpy.
"""
import argparse
import json
import os

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
# Longest side kept, so the atlas stays 4096 x 2048 (the dev runtime masks were about 200 px).
MAX_SIDE = 128


def find(content, path):
    """A content path, matching the file name's case on case-sensitive file systems."""
    full = os.path.join(content, *path.split('/'))
    if os.path.exists(full):
        return full
    folder, name = os.path.split(full)
    for entry in os.listdir(folder):
        if entry.lower() == name.lower():
            return os.path.join(folder, entry)
    raise SystemExit('not found: ' + full)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--content', required=True)
    ap.add_argument('--out', required=True)
    args = ap.parse_args()
    with open(os.path.join(HERE, 'sign_catalog_icons.json')) as f:
        catalog = json.load(f)
    atlases = {a['key']: a for a in catalog['atlases']}
    os.makedirs(args.out, exist_ok=True)
    cache = {}

    def load(path, mode):
        key = (path, mode)
        if key not in cache:
            cache[key] = np.asarray(Image.open(find(args.content, path)).convert(mode), dtype=np.float64)
        return cache[key]

    names = {}
    for entry in catalog['symbols']:
        atlas = atlases[entry['atlas']]
        x0, y0, x1, y1 = entry['rect']
        if entry['rule'] == 'Alphamask':
            mask = load(atlas['alphamask'], 'L')[y0:y1, x0:x1] >= entry['threshold']
            coverage = np.where(mask, load(atlas['alphamask'], 'L')[y0:y1, x0:x1], 0)
        else:
            rgb = load(atlas['cm'], 'RGB')[y0:y1, x0:x1]
            luminance = 0.2126 * rgb[..., 0] + 0.7152 * rgb[..., 1] + 0.0722 * rgb[..., 2]
            covered = luminance < entry['threshold'] if entry['rule'] == 'Dark' else luminance > entry['threshold']
            coverage = np.where(covered, 255.0, 0.0)
        for ex0, ey0, ex1, ey1 in entry['exclude']:
            coverage[max(0, ey0 - y0):max(0, ey1 - y0), max(0, ex0 - x0):max(0, ex1 - x0)] = 0
        alpha = Image.fromarray(coverage.astype(np.uint8), 'L')
        factor = MAX_SIDE / float(max(alpha.size))
        if factor < 1:
            alpha = alpha.resize((max(1, round(alpha.width * factor)), max(1, round(alpha.height * factor))),
                                 Image.LANCZOS)
        image = Image.new('RGBA', alpha.size, (255, 255, 255, 0))
        image.putalpha(alpha)
        stem = '%s_%s' % (entry['atlas'], entry['key'])
        image.save(os.path.join(args.out, stem + '.png'))
        names['Catalog/' + stem] = entry['name']
    with open(os.path.join(args.out, 'names.json'), 'w') as f:
        json.dump(names, f, indent=1, sort_keys=True)
    print('%d symbols' % len(names))


if __name__ == '__main__':
    main()
