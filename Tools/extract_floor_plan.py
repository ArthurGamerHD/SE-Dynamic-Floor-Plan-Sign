#!/usr/bin/env python3
"""Cuts the floor plan sign's marker pieces out of the vanilla WarningSignsEaster atlas, as color sprites for the
sign atlas (pack_sign_atlas.py picks up <source>/FloorPlan/*.png):

  FloorPlan/Marker       the chevron quad (template vertices 2493..2496), its texture rectangle
  FloorPlan/MarkerArrow  the same quad showing the native '~' glyph, as the live mod's arrow marker
  FloorPlan/Brackets     the two brackets (2517..2556): their texture rectangle, cut to the template's triangles
  FloorPlan/Frame_Mask   the template's black bracket frame (2497..2516) as a mask over the whole face rectangle
  Bases/FloorPlan_Plate_Mask  the plate's hazard stripes as coverage (the background's tintable stripes; the plate
                         itself is drawn as a solid backing in the tint, the stripes 0.748 of it as vanilla)

Each is sampled SCALE times finer than the vanilla texels (bilinear, as the GPU filters them), its alpha the vanilla
alphamask times the pieces' coverage, so a quad over the sprite draws what the template's geometry drew (the
brackets' rectangle also holds unrelated atlas texels between the two pieces, which the coverage removes). The check
at the end renders the template pieces directly and compares.

usage: python3 -I Tools/extract_floor_plan.py --content <SpaceEngineers/Content> --out Assets/SignAtlas/Source/FloorPlan
Needs Pillow and numpy.
"""
import argparse
import os
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import measure_floor_plan as mfp  # noqa: E402

SCALE = 4
SUPERSAMPLE = 4
ATLAS = os.path.join('Textures', 'Models', 'Cubes')
# The native font's '~' (SignFonts/Native/FontData.xml: origin 295,890 size 23x21 on a bitmap it declares 1024 wide,
# so its texture coordinates are those over 1024): in the real 2048 atlas, twice that.
ARROW_RECT = (295 * 2, 890 * 2, (295 + 23) * 2, (890 + 21) * 2)


def bilinear(image, u, v):
    """image (H, W[, C]) float, sampled at pixel coordinates u, v (arrays), texel centers at k + 0.5, clamped."""
    h, w = image.shape[:2]
    x = np.clip(u - 0.5, 0, w - 1)
    y = np.clip(v - 0.5, 0, h - 1)
    x0 = np.floor(x).astype(int)
    y0 = np.floor(y).astype(int)
    x1 = np.minimum(x0 + 1, w - 1)
    y1 = np.minimum(y0 + 1, h - 1)
    fx = x - x0
    fy = y - y0
    if image.ndim == 3:
        fx = fx[..., None]
        fy = fy[..., None]
    top = image[y0, x0] * (1 - fx) + image[y0, x1] * fx
    bottom = image[y1, x0] * (1 - fx) + image[y1, x1] * fx
    return top * (1 - fy) + bottom * fy


def coverage(triangles, x0, y0, width, height):
    """Share of each output pixel (SCALE per texel over the rect at x0, y0) inside the triangles (texel space)."""
    n = SUPERSAMPLE
    ys, xs = np.mgrid[0:height * n, 0:width * n]
    px = x0 + (xs + 0.5) / (SCALE * n)
    py = y0 + (ys + 0.5) / (SCALE * n)
    inside = np.zeros(px.shape, bool)
    for (ax, ay), (bx, by), (cx, cy) in triangles:
        d1 = (bx - ax) * (py - ay) - (by - ay) * (px - ax)
        d2 = (cx - bx) * (py - by) - (cy - by) * (px - bx)
        d3 = (ax - cx) * (py - cy) - (ay - cy) * (px - cx)
        neg = (d1 < 0) | (d2 < 0) | (d3 < 0)
        pos = (d1 > 0) | (d2 > 0) | (d3 > 0)
        inside |= ~(neg & pos)
    return inside.reshape(height, n, width, n).mean(axis=(1, 3))


def cut(color, alpha, rect, triangles=None):
    """The sprite for a texture rectangle (x0, y0, x1, y1 in texels): RGBA uint8, SCALE times the texel size."""
    x0, y0, x1, y1 = rect
    width = int(round((x1 - x0) * SCALE))
    height = int(round((y1 - y0) * SCALE))
    ys, xs = np.mgrid[0:height, 0:width]
    u = x0 + (xs + 0.5) / SCALE
    v = y0 + (ys + 0.5) / SCALE
    rgb = bilinear(color[..., :3], u, v)
    a = bilinear(alpha, u, v)
    if triangles is not None:
        a = a * coverage(triangles, x0, y0, width, height)
    out = np.dstack([rgb, a[..., None]])
    return np.clip(np.round(out), 0, 255).astype(np.uint8)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--content', required=True)
    ap.add_argument('--out', required=True)
    args = ap.parse_args()
    os.makedirs(args.out, exist_ok=True)

    color = np.asarray(Image.open(os.path.join(args.content, ATLAS, 'WarningSignsEaster_cm.DDS')).convert('RGBA'),
                       dtype=np.float64)
    alpha = np.asarray(Image.open(os.path.join(args.content, ATLAS, 'WarningSignsEaster_alphamask.DDS')).convert('L'),
                       dtype=np.float64)

    with open(os.path.join(args.content, mfp.TEMPLATE), 'rb') as f:
        data = f.read()
    version, chunks = mfp.read_container(data)
    uvs = [(mfp.half(x & 0xFFFF) * mfp.ATLAS_SIZE, mfp.half(x >> 16) * mfp.ATLAS_SIZE)
           for x in mfp.stream(chunks['TexCoords0'], 'TexCoords0', mfp.Reader.u32)]
    parts = mfp.read_parts(chunks['MeshParts'], version)
    indices = [ix for name, ix in parts if name == mfp.SIGN_MATERIAL][0]
    brackets = set(mfp.MARKER_BRACKETS)
    bracket_tris = [[uvs[i] for i in indices[t:t + 3]] for t in range(0, len(indices), 3)
                    if all(i in brackets for i in indices[t:t + 3])]

    def rect_of(vertices):
        us = [uvs[i][0] for i in vertices]
        vs = [uvs[i][1] for i in vertices]
        return min(us), min(vs), max(us), max(vs)

    marker_rect = rect_of(mfp.MARKER_QUAD)
    bracket_rect = rect_of(mfp.MARKER_BRACKETS)
    sprites = {
        'Marker': cut(color, alpha, marker_rect),
        'MarkerArrow': cut(color, alpha, ARROW_RECT),
        'Brackets': cut(color, alpha, bracket_rect, bracket_tris),
    }
    # The stripes: the plate's texture rectangle (602.5..970 x 1975..2031, measure_floor_plan.py), coverage from
    # its light yellow (246, 190, 14) down to its stripes' (184, 142, 10), at twice the texel density.
    px0, py0, px1, py1 = 602.5, 1975.0, 970.0, 2031.0
    width, height = int(round((px1 - px0) * 2)), int(round((py1 - py0) * 2))
    ys, xs = np.mgrid[0:height, 0:width]
    lum = bilinear(color[..., :3], px0 + (xs + 0.5) / 2, py0 + (ys + 0.5) / 2).mean(axis=2)
    light, dark = np.mean([246, 190, 14]), np.mean([184, 142, 10])
    stripes = np.clip((light - lum) / (light - dark), 0, 1) * 255
    bases = os.path.join(os.path.dirname(os.path.abspath(args.out)), 'Bases')
    os.makedirs(bases, exist_ok=True)
    Image.fromarray(stripes.round().astype(np.uint8), 'L').save(os.path.join(bases, 'FloorPlan_Plate_Mask.png'))
    print('%-12s %dx%d' % ('Plate stripes', width, height))

    # The frame: the template's black bracket frame (vertices 2497..2516), as a mask over the whole face rectangle
    # (the floor plan design's own rectangle, FloorPlanFace), supersampled.
    frame = set(range(2497, 2517))
    positions = [(mfp.half(x & 0xFFFF), mfp.half((x >> 16) & 0xFFFF))
                 for x in mfp.stream(chunks['Vertices'], 'Vertices', mfp.Reader.u64)]
    frame_tris = [[positions[i] for i in indices[t:t + 3]] for t in range(0, len(indices), 3)
                  if all(i in frame for i in indices[t:t + 3])]
    fx0, fx1, fy0, fy1 = -0.59619140625, 0.59619140625, 0.927734375, 1.1279296875
    # Half a pixel a millimetre: its strokes are 13 mm and wider, and the atlas stays 4096 x 2048.
    ppm = 500
    fw, fh = int(round((fx1 - fx0) * ppm)), int(round((fy1 - fy0) * ppm))
    # Model metres -> mask pixels (x right, y down), each pixel the share of its SUPERSAMPLE^2 samples inside.
    n = SUPERSAMPLE
    ys, xs = np.mgrid[0:fh * n, 0:fw * n]
    sx = (xs + 0.5) / n
    sy = (ys + 0.5) / n
    inside = np.zeros(sx.shape, bool)
    for tri in frame_tris:
        (ax, ay), (bx, by), (cx, cy) = [((x - fx0) * ppm, (fy1 - y) * ppm) for x, y in tri]
        d1 = (bx - ax) * (sy - ay) - (by - ay) * (sx - ax)
        d2 = (cx - bx) * (sy - by) - (cy - by) * (sx - bx)
        d3 = (ax - cx) * (sy - cy) - (ay - cy) * (sx - cx)
        inside |= ~(((d1 < 0) | (d2 < 0) | (d3 < 0)) & ((d1 > 0) | (d2 > 0) | (d3 > 0)))
    frame_mask = inside.reshape(fh, n, fw, n).mean(axis=(1, 3)) * 255
    Image.fromarray(frame_mask.round().astype(np.uint8), 'L').save(os.path.join(args.out, 'Frame_Mask.png'))
    print('%-12s %dx%d (%d triangles)' % ('Frame mask', fw, fh, len(frame_tris)))

    for name, pixels in sprites.items():
        Image.fromarray(pixels, 'RGBA').save(os.path.join(args.out, name + '.png'))
        print('%-12s %dx%d' % (name, pixels.shape[1], pixels.shape[0]))

    # The check: the brackets as the template draws them (alpha cut at 0.5, as ALPHA_MASKED does) against the
    # sprite sampled at the same points.
    ref = cut(color, alpha, bracket_rect, bracket_tris)
    sprite = np.asarray(sprites['Brackets'], dtype=np.float64)
    drawn_ref = ref[..., 3] >= 128
    drawn = sprite[..., 3] >= 128
    mismatch = np.count_nonzero(drawn_ref != drawn)
    print('brackets: %d of %d sample points differ in coverage' % (mismatch, drawn.size))


if __name__ == '__main__':
    main()
