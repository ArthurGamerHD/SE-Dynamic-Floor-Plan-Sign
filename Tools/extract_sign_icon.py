#!/usr/bin/env python3
"""Extracts the main pictogram of signs as ink on transparency, from the per-sign images split_sign_atlas.py writes.

For each sign: the border and the header strip are found from the ink (as extract_sign_base.py does), the body inside
them is split into ink blobs, letter-sized blobs in rows are text and the rest are pictogram pieces. Pieces close
together are one pictogram, and small blobs inside it (details such as the "AI" on a chip) belong to it. The largest
pictogram is the sign's main icon. It is written in the ink's color with an anti-aliased alpha taken from each pixel's
place between the panel color and the ink, cropped to the icon.

usage:
  extract_sign_icon.py --out Assets/SignAtlas/Source/Icons Assets/SignAtlas/Source/WarningSigns/LargeWarningSign9.png ...

Needs Pillow, numpy and scipy.
"""
import argparse
import os

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

PALETTE = np.array([(240, 240, 240), (245, 185, 20), (18, 18, 18), (20, 140, 80), (30, 85, 150), (160, 30, 30)])
INK = 2
# Blobs at most this size are letters (the signs' text runs 20 to 70 px tall).
TEXT_HEIGHT = 75
TEXT_WIDTH = 90
# Pictogram pieces closer than this are one pictogram.
GAP = 30
PAD = 4
# A group smaller than this share of the largest is a stray mark, not part of the pictogram.
MIN_PART = 0.05
# A row with at most this share of ink across the panel is body, not strip.
BODY_INK = 0.15
# Small blobs this close to the pictogram's box are part of it.
TOUCH = 4


def luminance(rgb):
    return rgb[..., 0] * 0.2126 + rgb[..., 1] * 0.7152 + rgb[..., 2] * 0.0722


def body_region(ink):
    """Inside the border and below the header strip (or below the top border when there is none)."""
    h, w = ink.shape
    rows = np.nonzero(ink.mean(1) > 0.6)[0]
    cols = np.nonzero(ink.mean(0) > 0.6)[0]
    top, bottom, left, right = rows[0], rows[-1], cols[0], cols[-1]
    labels, _ = ndimage.label(ink)
    frame = labels == labels[top + 1, (left + right) // 2]
    cy, cx = (top + bottom) // 2, (left + right) // 2
    left_in = next(x for x in range(left, cx) if not frame[cy, x])
    right_in = next(x for x in range(right, cx, -1) if not frame[cy, x])
    bottom_in = next(y for y in range(bottom, cy, -1) if not frame[y, cx])
    # The strip, or the top border: rows from the top until the inner width is mostly panel. The header word's
    # letters leave a strip row barely half ink, so "mostly ink" would end the strip inside them.
    middle = ink[:, left_in + 20:right_in - 20].mean(1)
    strip_bottom = top
    while strip_bottom + 1 < cy and middle[strip_bottom + 1] > BODY_INK:
        strip_bottom += 1
    body = np.zeros_like(ink)
    body[strip_bottom + 1:bottom_in, left_in:right_in] = True
    # Keep the frame's chamfered corners and its anti-aliased inner edge out.
    return body & ~ndimage.binary_dilation(frame, iterations=3)


def main_icon(ink, body):
    """The largest pictogram in the body: its pixels, or None."""
    candidates = ink & body
    labels, count = ndimage.label(candidates)
    pieces, letters = [], []
    for index, region in enumerate(ndimage.find_objects(labels)):
        if region is None:
            continue
        h = region[0].stop - region[0].start
        w = region[1].stop - region[1].start
        box = [region[1].start, region[0].start, region[1].stop, region[0].stop, [index + 1]]
        area = int((labels[region] == index + 1).sum())
        if area < 30:
            continue
        (letters if h <= TEXT_HEIGHT and w <= TEXT_WIDTH else pieces).append(box)
    groups = [list(p) for p in pieces]
    merged = True
    while merged:
        merged = False
        for i in range(len(groups)):
            for j in range(i + 1, len(groups)):
                a, b = groups[i], groups[j]
                if a[0] - GAP <= b[2] and b[0] - GAP <= a[2] and a[1] - GAP <= b[3] and b[1] - GAP <= a[3]:
                    groups[i] = [min(a[0], b[0]), min(a[1], b[1]), max(a[2], b[2]), max(a[3], b[3]), a[4] + b[4]]
                    del groups[j]
                    merged = True
                    break
            if merged:
                break
    if not groups:
        return None
    # A sign's body holds one pictogram, sometimes in parts far apart (the radiation trefoil, the zero-G arrows):
    # every group is part of it unless it is much smaller than the largest (a stray mark).
    sizes = [sum(int((labels == i).sum()) for i in g[4]) for g in groups]
    largest = max(sizes)
    kept = [g for g, size in zip(groups, sizes) if size >= largest * MIN_PART]
    group = [min(g[0] for g in kept), min(g[1] for g in kept), max(g[2] for g in kept), max(g[3] for g in kept),
             [i for g in kept for i in g[4]]]
    # Small blobs inside the pictogram's box, or touching it (a helmet just above a figure), belong to it; the
    # signs' text keeps clear of their pictograms.
    for letter in letters:
        inside = letter[0] >= group[0] - 8 and letter[2] <= group[2] + 8 and \
            letter[1] >= group[1] - 8 and letter[3] <= group[3] + 8
        touching = letter[0] <= group[2] + TOUCH and letter[2] >= group[0] - TOUCH and \
            letter[1] <= group[3] + TOUCH and letter[3] >= group[1] - TOUCH
        if inside or (touching and not in_text_row(letter, letters)):
            group[4].extend(letter[4])
    return np.isin(labels, group[4])


def in_text_row(blob, blobs):
    """Another letter-sized blob sits beside this one on its row: it is a word, not a lone pictogram detail."""
    height = blob[3] - blob[1]
    for other in blobs:
        if other is blob:
            continue
        overlap = min(blob[3], other[3]) - max(blob[1], other[1])
        gap = max(other[0] - blob[2], blob[0] - other[2])
        if overlap >= 0.4 * min(height, other[3] - other[1]) and gap <= 2 * height:
            return True
    return False


def extract(path):
    rgb = np.asarray(Image.open(path).convert('RGB')).astype(float)
    classes = ((rgb[:, :, None, :] - PALETTE[None, None]) ** 2).sum(-1).argmin(-1)
    ink = classes == INK
    body = body_region(ink)
    icon = main_icon(ink, body)
    if icon is None:
        return None, None
    # Coverage from luminance between the panel and the ink, around the icon's pixels for its anti-aliased rim.
    lum = luminance(rgb)
    panel_lum = np.median(lum[body & ~ink])
    ink_lum = np.median(lum[ink])
    area = ndimage.binary_dilation(icon, iterations=2) & body
    alpha = np.clip((panel_lum - lum) / max(1.0, panel_lum - ink_lum), 0, 1)
    alpha[~area] = 0
    alpha[icon] = np.maximum(alpha[icon], 0.0)
    ys, xs = np.nonzero(alpha > 0.02)
    x0, y0 = max(0, xs.min() - PAD), max(0, ys.min() - PAD)
    x1, y1 = min(rgb.shape[1], xs.max() + 1 + PAD), min(rgb.shape[0], ys.max() + 1 + PAD)
    ink_rgb = np.median(rgb[ink], 0)
    out = np.zeros((y1 - y0, x1 - x0, 4), 'uint8')
    out[..., :3] = ink_rgb.astype('uint8')
    out[..., 3] = (alpha[y0:y1, x0:x1] * 255).round().astype('uint8')
    return Image.fromarray(out, 'RGBA'), (int(x0), int(y0), int(x1), int(y1))


def main():
    parser = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    parser.add_argument('images', nargs='+', help='sign images')
    parser.add_argument('--out', required=True, help='output folder')
    parser.add_argument('--sheet', help='also write a review sheet of the icons on the panel color')
    args = parser.parse_args()
    os.makedirs(args.out, exist_ok=True)
    results = []
    for path in args.images:
        name = os.path.splitext(os.path.basename(path))[0]
        icon, box = extract(path)
        if icon is None:
            print('%-28s no pictogram found' % name)
            continue
        target = os.path.join(args.out, name + '_icon.png')
        icon.save(target)
        results.append((name, icon))
        print('%-28s %3dx%-3d from %s' % (name, icon.width, icon.height, box))
    if args.sheet and results:
        cell = 220
        sheet = Image.new('RGB', (cell * min(6, len(results)), (cell + 16) * ((len(results) + 5) // 6)), (245, 185, 20))
        draw = ImageDraw.Draw(sheet)
        for i, (name, icon) in enumerate(results):
            thumb = icon.copy()
            thumb.thumbnail((cell - 12, cell - 12))
            x, y = (i % 6) * cell, (i // 6) * (cell + 16)
            sheet.paste(thumb, (x + 6, y + 6), thumb)
            draw.text((x + 4, y + cell - 2), name.replace('WarningSign', 'WS'), fill='black')
        sheet.save(args.sheet)


if __name__ == '__main__':
    main()
