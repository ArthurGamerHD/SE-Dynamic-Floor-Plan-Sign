#!/usr/bin/env python3
"""Extracts the blank panel several signs share, from the per-sign images split_sign_atlas.py writes.

Signs of one family (the yellow warning signs: LargeWarningSign8 to 13) are the same panel, a chamfered black border
and a black header strip, with different text and pictograms. This aligns them on their border, keeps what they all
share (the border's real, anti-aliased pixels), fills the body with the panel color and the header strip with the
border color, and writes the blank panel: plain, and with the header's shared symbol (the warning triangle) if
--symbol.

usage:
  extract_sign_base.py --out Assets/SignAtlas/Source/Bases/YellowWarning.png Assets/SignAtlas/Source/WarningSigns/LargeWarningSign{8..13}.png
  extract_sign_base.py --symbol --out Assets/SignAtlas/Source/Bases/YellowWarning_Triangle.png <same images>

Needs Pillow, numpy and scipy.
"""
import argparse

import numpy as np
from PIL import Image
from scipy import ndimage

INK = (18, 18, 18)
MARGIN = 8


def load_aligned(paths, panel):
    """The images aligned on their border's top-left corner, cut to the smallest border plus a margin."""
    palette = np.array([(240, 240, 240), panel, INK])
    images, inks, boxes = [], [], []
    for path in paths:
        rgb = np.asarray(Image.open(path).convert('RGB')).astype(int)
        ink = ((rgb[:, :, None, :] - palette[None, None]) ** 2).sum(-1).argmin(-1) == 2
        rows = np.nonzero(ink.mean(1) > 0.6)[0]
        cols = np.nonzero(ink.mean(0) > 0.6)[0]
        if len(rows) == 0 or len(cols) == 0:
            raise SystemExit('%s: no border found' % path)
        images.append(rgb)
        inks.append(ink)
        boxes.append((rows[0], cols[0], rows[-1] - rows[0] + 1, cols[-1] - cols[0] + 1))
    height = min(box[2] for box in boxes)
    width = min(box[3] for box in boxes)
    aligned_rgb, aligned_ink = [], []
    for rgb, ink, (top, left, _, _) in zip(images, inks, boxes):
        padded_rgb = np.pad(rgb, ((MARGIN, MARGIN), (MARGIN, MARGIN), (0, 0)), mode='edge')
        padded_ink = np.pad(ink, MARGIN)
        aligned_rgb.append(padded_rgb[top:top + height + 2 * MARGIN, left:left + width + 2 * MARGIN])
        aligned_ink.append(padded_ink[top:top + height + 2 * MARGIN, left:left + width + 2 * MARGIN])
    return np.array(aligned_rgb), np.array(aligned_ink).mean(0)


def extract(paths, panel, keep_symbol):
    rgbs, ink_share = load_aligned(paths, panel)
    median = np.median(rgbs, 0)
    all_ink, no_ink = ink_share == 1, ink_share == 0
    ink = np.median(median[all_ink], 0)
    fill = np.median(median[no_ink], 0)
    h, w = ink_share.shape
    cy, cx = h // 2, w // 2

    # The border: the shared ink component holding the frame (the header strip is part of it).
    labels, _ = ndimage.label(all_ink)
    frame = labels == labels[MARGIN + 1, cx]
    left_in = next(x for x in range(MARGIN, cx) if not frame[cy, x])
    right_in = next(x for x in range(w - MARGIN - 1, cx, -1) if not frame[cy, x])
    bottom_in = next(y for y in range(h - MARGIN - 1, cy, -1) if not frame[y, cx])
    row_ink = all_ink[:, left_in + 20:right_in - 20].mean(1)
    strip_bottom = max(y for y in range(MARGIN, cy) if row_ink[y] > 0.5)

    # Outside the panel: the non-ink pixels connected to the image edge, grown to keep the chamfer's anti-aliasing.
    outer, _ = ndimage.label(~all_ink)
    edge = np.unique(np.concatenate([outer[0], outer[-1], outer[:, 0], outer[:, -1]]))
    near_outside = ndimage.binary_dilation(np.isin(outer, edge) & (outer > 0), iterations=2)

    out = median.copy()
    body = np.zeros_like(frame)
    body[strip_bottom + 1:bottom_in + 1, left_in:right_in + 1] = True
    body &= ~ndimage.binary_dilation(frame, iterations=2)
    out[body] = fill

    strip = np.zeros_like(frame)
    strip[:strip_bottom + 1, :] = True
    strip &= ~near_outside
    symbol = None
    if keep_symbol:
        # The header's shared shape: a large panel-colored blob in the strip's left third, in every sign.
        blobs, count = ndimage.label(no_ink & strip)
        sizes = ndimage.sum(np.ones_like(blobs), blobs, range(1, count + 1))
        keep = [i + 1 for i, size in enumerate(sizes)
                if size > 200 and np.nonzero(blobs == i + 1)[1].mean() < left_in + (right_in - left_in) * 0.3]
        symbol = ndimage.binary_dilation(np.isin(blobs, keep), iterations=2)
    out[strip] = ink
    if symbol is not None:
        out[symbol] = median[symbol]
    return out.astype('uint8'), {
        'size': [w, h], 'border_inner': [left_in, right_in, bottom_in], 'strip_bottom': int(strip_bottom),
        'panel': [int(c) for c in fill], 'ink': [int(c) for c in ink]}


def main():
    parser = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    parser.add_argument('images', nargs='+', help='sign images of one family (at least 2)')
    parser.add_argument('--out', required=True, help='output image')
    parser.add_argument('--panel', default='245,185,20', help='the panel color, r,g,b (default: warning yellow)')
    parser.add_argument('--symbol', action='store_true', help='keep the header\'s shared symbol')
    args = parser.parse_args()
    if len(args.images) < 2:
        parser.error('a shared panel needs at least two signs')
    panel = tuple(int(c) for c in args.panel.split(','))
    image, info = extract(args.images, panel, args.symbol)
    Image.fromarray(image).save(args.out)
    print('%s: %dx%d, strip to row %d, panel rgb%s' % (args.out, info['size'][0], info['size'][1],
                                                       info['strip_bottom'], tuple(info['panel'])))


if __name__ == '__main__':
    main()
