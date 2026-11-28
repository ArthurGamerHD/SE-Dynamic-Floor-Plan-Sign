#!/usr/bin/env python3
"""Draws a chamfered-rectangle mask, the colored shape of the 2:1 white-plate signs, to tint in any color.

The small 2:1 signs (SmallWarningSign2, SmallWarningSign6) carry a header band, the large ones (LargeWarningSign7,
LargeWarningSign16) a full panel: the same rectangle with its four corners cut at 45 degrees. The mask is drawn on
the plate's own canvas at the measured offset, so it lays straight over the white plate base, anti-aliased by
supersampling. White is the shape, black outside, as a grayscale image (alpha for a tinted layer).

usage:
  make_chamfer_mask.py --canvas 548 272 --rect 8 8 532 256 --cut 14 --out Assets/SignAtlas/Source/Bases/WidePanel_Large_Mask.png
  make_chamfer_mask.py --canvas 445 220 --rect 9 9 427 83 --cut 9 --out Assets/SignAtlas/Source/Bases/HeaderBand_Small_Mask.png

Needs Pillow.
"""
import argparse

from PIL import Image, ImageDraw

SUPERSAMPLE = 4


def chamfer_mask(canvas, rect, cut):
    width, height = canvas
    x, y, w, h = rect
    s = SUPERSAMPLE
    image = Image.new('L', (width * s, height * s), 0)
    x0, y0, x1, y1, c = x * s, y * s, (x + w) * s, (y + h) * s, cut * s
    ImageDraw.Draw(image).polygon(
        [(x0 + c, y0), (x1 - c, y0), (x1, y0 + c), (x1, y1 - c), (x1 - c, y1), (x0 + c, y1), (x0, y1 - c), (x0, y0 + c)],
        fill=255)
    return image.resize((width, height), Image.LANCZOS)


def main():
    parser = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    parser.add_argument('--canvas', type=int, nargs=2, required=True, metavar=('W', 'H'), help='the plate image size')
    parser.add_argument('--rect', type=int, nargs=4, required=True, metavar=('X', 'Y', 'W', 'H'),
                        help='the shape on the plate')
    parser.add_argument('--cut', type=int, required=True, help='corner cut in pixels')
    parser.add_argument('--out', required=True)
    args = parser.parse_args()
    chamfer_mask(args.canvas, args.rect, args.cut).save(args.out)
    print('%s: %dx%d at %d,%d on %dx%d, cut %d' % ((args.out, args.rect[2], args.rect[3], args.rect[0], args.rect[1])
                                                    + tuple(args.canvas) + (args.cut,)))


if __name__ == '__main__':
    main()
