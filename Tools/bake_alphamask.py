#!/usr/bin/env python3
"""Bakes the sign atlas's alphamask (SignAtlas_alphamask.dds) with coverage-preserving mipmaps, as BC4.

The sign layers are alpha-tested (ALPHA_MASKED: a texel draws when its coverage is at least half). A plain box-filtered
mip chain lets a sprite's coverage melt at a distance: its edge texels average with the transparent ones around it and
fall under the cut, so icons and letters thin out and their corners open. Here every level is filtered down from the
one above it (unscaled), then, per sprite and per font glyph, scaled so the share of its texels at or above the cut is
the share it has at full resolution (Castano's coverage-preserving mipmaps, what texconv -keepcoverage does for alpha;
it cannot be used here, the alphamask's coverage is gray, not alpha).

The smallest levels are left empty. The game draws them alone until the texture has streamed in (its low mip cache),
and a mask that coarse cuts blobs out of the signs; empty, it shows their bare plates. At a distance they are only
sampled where a whole sprite is a few pixels wide.

BC4 (one channel, as the vanilla alphamasks): 8 bytes a 4 x 4 block, half the BC7 file; every texel the nearest of the
block's 8 levels.

usage: python3 -I Tools/bake_alphamask.py --source Assets/SignAtlas/Source --map Assets/SignAtlas/SignAtlas.xml \\
           --out DynamicFloorPlanSign/Content/Textures/SignAtlas/SignAtlas_alphamask.dds
Needs Pillow and numpy.
"""
import argparse
import struct
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image

CUT = 127.5
NAME = 'SignAtlas_alphamask'


def regions(map_path):
    """(x, y, w, h) of every mask sprite and font glyph cell, the areas whose coverage is kept."""
    root = ET.parse(map_path).getroot()
    out = []
    for sprite in root.iter('Sprite'):
        if sprite.get('kind') == 'Mask':
            out.append(tuple(int(sprite.get(k)) for k in ('x', 'y', 'width', 'height')))
    for font in root.iter('Font'):
        line = int(font.get('lineHeight'))
        for glyph in font.iter('Glyph'):
            if glyph.get('x') is not None:
                out.append((int(glyph.get('x')), int(glyph.get('y')), int(glyph.get('width')), line))
    return out


def downsample(level):
    """Box filter to half size (odd sides keep their last row or column)."""
    h, w = level.shape
    nh, nw = max(1, h // 2), max(1, w // 2)
    if h == 1:
        level = np.repeat(level, 2, axis=0)
    if w == 1:
        level = np.repeat(level, 2, axis=1)
    level = level[:nh * 2, :nw * 2]
    return level.reshape(nh, 2, nw, 2).mean(axis=(1, 3))


def keep_coverage(plain, full, rects, shift):
    """plain (one level, unscaled) with each rect scaled to the coverage it has in full (level 0)."""
    out = plain.copy()
    scale = 1 << shift
    for x, y, w, h in rects:
        target = full[y:y + h, x:x + w]
        if target.size == 0:
            continue
        wanted = np.mean(target >= CUT)
        if wanted <= 0.0 or wanted >= 1.0:
            continue
        x0, y0 = x // scale, y // scale
        x1, y1 = -(-(x + w) // scale), -(-(y + h) // scale)
        region = plain[y0:y1, x0:x1]
        if region.size < 4:
            continue
        # The smallest factor (never below 1: coverage is only ever restored, not removed) that brings the share of
        # texels over the cut back to the full-resolution share.
        lo, hi = 1.0, 16.0
        if np.mean(region >= CUT) >= wanted:
            continue
        for _ in range(24):
            mid = (lo + hi) / 2
            if np.mean(np.clip(region * mid, 0, 255) >= CUT) >= wanted:
                hi = mid
            else:
                lo = mid
        out[y0:y1, x0:x1] = np.maximum(out[y0:y1, x0:x1], np.clip(region * hi, 0, 255))
    return out


def placeholder_levels(width, height, levels):
    """How many of the smallest levels the game keeps in its low mip cache (MyFileTexture.CreateTextureCacheItem)."""
    count = max(levels // 2, 3)
    if width >> (levels - count) < 4 or height >> (levels - count) < 4:
        count += 1
    return count


def bc4(level):
    """BC4_UNORM blocks of one level (uint8 array), row-major blocks."""
    h, w = level.shape
    bh, bw = -(-h // 4), -(-w // 4)
    padded = np.pad(level, ((0, bh * 4 - h), (0, bw * 4 - w)), mode='edge').astype(np.int32)
    blocks = padded.reshape(bh, 4, bw, 4).transpose(0, 2, 1, 3).reshape(-1, 16)
    r0 = blocks.max(axis=1)
    r1 = blocks.min(axis=1)
    # Eight levels: r0, r1, then six between (r0 > r1); a flat block uses index 0 throughout.
    steps = np.arange(8)
    weights0 = np.array([7, 0, 6, 5, 4, 3, 2, 1])
    palette = (r0[:, None] * weights0[None, :] + r1[:, None] * (7 - weights0)[None, :] + 3) // 7
    palette[:, 0] = r0
    palette[:, 1] = r1
    index = np.abs(blocks[:, :, None] - palette[:, None, :]).argmin(axis=2)
    index[r0 == r1] = 0
    bits = np.zeros(blocks.shape[0], dtype=np.uint64)
    for i in range(16):
        bits |= index[:, i].astype(np.uint64) << np.uint64(3 * i)
    out = np.zeros((blocks.shape[0], 8), dtype=np.uint8)
    out[:, 0] = r0
    out[:, 1] = r1
    for b in range(6):
        out[:, 2 + b] = ((bits >> np.uint64(8 * b)) & np.uint64(0xFF)).astype(np.uint8)
    del steps
    return out.tobytes()


def dds_header(width, height, mips, linear_size):
    flags = 0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | 0x80000
    pixel_format = struct.pack('<II4s5I', 32, 0x4, b'BC4U', 0, 0, 0, 0, 0)
    caps = 0x8 | 0x1000 | 0x400000
    header = struct.pack('<7I', 124, flags, height, width, linear_size, 0, mips) + b'\0' * 44 + pixel_format
    header += struct.pack('<4I', caps, 0, 0, 0) + b'\0' * 4
    return b'DDS ' + header


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--source', required=True)
    ap.add_argument('--map', required=True)
    ap.add_argument('--out', required=True)
    args = ap.parse_args()
    full = np.asarray(Image.open('%s/%s.png' % (args.source, NAME)).convert('L'), dtype=np.float64)
    rects = regions(args.map)
    levels = [full]
    plain = full
    shift = 0
    while plain.shape[0] > 1 or plain.shape[1] > 1:
        plain = downsample(plain)
        shift += 1
        levels.append(keep_coverage(plain, full, rects, shift))
    for i in range(len(levels) - placeholder_levels(full.shape[1], full.shape[0], len(levels)), len(levels)):
        levels[i] = np.zeros_like(levels[i])
    data = b''.join(bc4(np.clip(np.round(level), 0, 255).astype(np.uint8)) for level in levels)
    h, w = full.shape
    with open(args.out, 'wb') as f:
        f.write(dds_header(w, h, len(levels), (-(-w // 4)) * (-(-h // 4)) * 8))
        f.write(data)
    print('baked %s (BC4, %d mips, coverage kept for %d regions)' % (args.out, len(levels), len(rects)))


if __name__ == '__main__':
    main()
