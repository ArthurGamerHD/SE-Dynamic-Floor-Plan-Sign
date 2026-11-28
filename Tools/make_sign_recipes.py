#!/usr/bin/env python3
"""Writes a recipe (see compose_sign.py) recreating each vanilla sign from atlas sprites: its blank base, its icons
(extract_sign_icon.py, or cut here) and its text lines in the sign font.

The base is placed on the sign's border, the icon where it was cut from, and the text lines are found on the sign:
the header word (panel-colored letters in the black strip, the warning triangle left out) and the body's ink letters
outside the icon, grouped into rows. The words come from SIGNS below, in reading order, since nothing here reads text.
Signs whose rows and words disagree are reported and written with the rows they have.

Everything it reads and the sprites it cuts (Bases/Signs, Icons) are in the local source folder; pack_sign_atlas.py
then packs them for the recipes.

usage:
  make_sign_recipes.py --source Assets/SignAtlas/Source --out Assets/SignAtlas/Recipes

Needs Pillow, numpy and scipy.
"""
import argparse
import os
import sys

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import compose_sign  # noqa: E402
import extract_sign_icon as icons  # noqa: E402

FONT = 'SignBold'
_font = []


def sign_font(source):
    if not _font:
        _font.append(compose_sign.load_xna_font(os.path.join(source, 'Fonts', FONT, 'FontData.xml')))
    return _font[0]

# Base images keep a margin of this many pixels outside the border (extract_sign_base.py).
BASE_MARGIN = 8

# sign image (relative to the assets), base, header word (None: no strip), body lines top to bottom.
SIGNS = [
    ('WarningSigns/LargeWarningSign8.png', 'Bases/YellowWarning_Triangle', 'CAUTION', ['LANDING AREA', 'SHIPS/DRONES']),
    ('WarningSigns/LargeWarningSign9.png', 'Bases/YellowWarning_Triangle', 'WARNING', ['NO ATMOSPHERE', 'BEYOND THIS POINT']),
    ('WarningSigns/LargeWarningSign10.png', 'Bases/YellowWarning_Triangle', 'WARNING', ['CONSTRUCTION', 'SITE']),
    ('WarningSigns/LargeWarningSign11.png', 'Bases/YellowWarning_Triangle', 'WARNING', ['ZERO-G', 'ZONE']),
    ('WarningSigns/LargeWarningSign12.png', 'Bases/YellowWarning_Triangle', 'DANGER', ['AIRLOCK', 'MECHANISM']),
    ('WarningSigns/LargeWarningSign13.png', 'Bases/YellowWarning_Triangle', 'WARNING', ['HAZARDOUS', 'ENVIRONMENT!']),
    ('WarningSignsEaster/LargeWarningSignEaster10.png', 'Bases/YellowWarning_Triangle', 'CAUTION', ['AI POWERED']),
    ('WarningSignsEaster/LargeWarningSign14.png', 'Bases/YellowWarning_Triangle', 'WARNING', []),
    ('WarningSignsEaster/LargeWarningSign15.png', 'Bases/YellowWarning_Triangle', 'CAUTION', []),
    ('WarningSignsEaster/LargeWarningSignEaster9.png', 'Bases/YellowPlain', None, []),
    ('WarningSignsEaster/LargeWarningSignEaster13.png', 'Bases/YellowPlain', None, ['MEMETIC BADGER', 'ARCHITECTURE']),
]

PANEL = 1
CLASS = {'white': 0, 'yellow': 1, 'black': 2, 'green': 3, 'blue': 4, 'red': 5}
# Colors a few signs add to the palette (classes past the shared six), only for those signs: added to every sign they
# would pull the yellow/black anti-aliasing (a dark olive) away from black.
EXTRA_COLORS = {'gray': (93, 100, 89), 'lime': (126, 188, 66)}
CLASS.update((c, 6 + i) for i, c in enumerate(EXTRA_COLORS))

# Signs laid out by hand, for layouts the yellow analysis above does not cover. Each element names its palette class
# and a rough region (x0, y0, x1, y1) on the sign; the exact box, color, tracking and icon cut-out are measured there.
#   ('image', src, x, y)                      a base, as it is
#   ('mask', src, class, sample, x, y)        a shape tinted in the class's color, measured in the sample region
#   ('rect', class, region[, 'round'])        a solid bar; 'round' caps its ends (radius half its thickness)
#   ('icon', class, region[, 'fill'])         the class's pixels cut out as an icon (Icons/<sign>_icon.png); 'fill'
#                                             completes it under the sign's prohibition slash
#   ('ring', class, region), ('slash', ...)   a prohibition sign's ring and slash, measured on the class's pixels
#                                             and drawn whole (Icons/<sign>_ring.png, _slash.png): the ring goes
#                                             under a pictogram, the slash over it
#   ('text', words, class, region, rotation)  a line of text; rotation 90 reads bottom to top
#   ('autobase',)                             the sign itself with every text and icon element erased (filled with
#                                             the color around it), as Bases/Signs/<sign>_base.png
# An entry may name EXTRA_COLORS its sign uses as a third item.
SPEC_SIGNS = [
    ('WarningSigns/LargeWarningSign4.png', [
        ('autobase',),
        ('text', 'STORAGE', 'black', (55, 80, 470, 158), 0),
        ('text', 'AREA', 'black', (140, 162, 390, 242), 0)]),
    ('WarningSigns/LargeWarningSign5.png', [
        ('autobase',),
        ('icon', 'yellow', (45, 20, 145, 105)),
        ('text', 'CAUTION', 'yellow', (235, 30, 575, 100), 0),
        ('text', 'EXPLOSIVE', 'black', (22, 148, 452, 216), 0),
        ('text', 'DANGER', 'black', (75, 218, 400, 284), 0),
        ('text', 'NO FIRE', 'black', (42, 302, 315, 364), 0),
        ('text', 'NO SPARKS', 'black', (42, 370, 412, 432), 0),
        ('text', 'WATCH OUT!', 'black', (42, 438, 448, 500), 0),
        ('icon', 'black', ((452, 142, 776, 502), (436, 220, 452, 502)))]),
    ('WarningSignsEaster/LargeWarningSignEaster3.png', [
        ('autobase',),
        ('text', 'WARNING', 'yellow', (70, 15, 450, 88), 0),
        ('text', 'AI GRID BLOCKS', 'black', (55, 105, 460, 158), 0),
        ('icon', 'black', (28, 165, 492, 608)),
        ('text', 'ADVANCED', 'black', (100, 622, 420, 676), 0),
        ('text', 'GENERAL AI IN USE', 'black', (25, 680, 495, 732), 0)]),
    ('WarningSignsEaster/LargeWarningSignEaster11.png', [
        ('autobase',),
        ('icon', 'gray', (95, 30, 235, 337)),
        ('icon', 'lime', (215, 15, 345, 337)),
        ('text', 'POWERED BY', 'lime', (70, 338, 365, 377), 0),
        ('text', 'GoodAI', 'lime', (130, 377, 305, 416), 0)], ('gray', 'lime')),
    ('WarningSigns/LargeWarningSign1.png', [
        ('autobase',),
        ('text', 'NOTICE', 'white', (40, 25, 480, 112), 0),
        ('text', 'OFFERS CHANGE OVER TIME', 'black', (10, 118, 512, 162), 0),
        ('icon', 'black', (55, 205, 475, 515)),
        ('text', 'TRADING', 'white', (30, 530, 490, 610), 0),
        ('text', 'STATION', 'white', (30, 608, 490, 692), 0),
        ('text', 'NO WEAPONS ALLOWED', 'black', (5, 700, 518, 742), 0),
        ('text', 'WITHIN THIS STATION', 'black', (5, 742, 518, 784), 0)]),
    ('WarningSigns/LargeWarningSign3.png', [
        ('autobase',),
        ('text', 'SAFETY FIRST', 'white', (25, 30, 492, 112), 0),
        ('text', 'ACCIDENTS ARE AVOIDABLE', 'black', (40, 133, 480, 178), 0),
        ('text', 'WE', 'white', (190, 218, 330, 268), 0),
        ('text', 'HAVE WORKED', 'white', (55, 272, 475, 322), 0),
        ('rect', 'white', (72, 352, 290, 472)),
        ('icon', 'black', (112, 328, 248, 498)),
        ('text', 'DAYS', 'white', (292, 383, 488, 442), 0),
        ('text', 'WITHOUT A', 'white', (90, 498, 430, 552), 0),
        ('text', 'CLANG INCIDENT', 'white', (22, 553, 498, 612), 0),
        ('text', 'WEAR PROTECTIVE', 'black', (50, 668, 470, 712), 0),
        ('text', 'EQUIPMENT', 'black', (125, 712, 395, 762), 0)]),
    ('WarningSigns/LargeWarningSign6.png', [
        ('autobase',),
        ('text', 'NOTICE', 'white', (418, 205, 505, 585), 270),
        ('text', 'AUTHORIZED', 'black', (325, 25, 392, 492), 270),
        ('text', 'PERSONNEL', 'black', (265, 28, 328, 458), 270),
        ('text', 'ONLY', 'black', (205, 132, 266, 338), 270),
        ('text', 'VISITORS MUST BE', 'black', (136, 28, 170, 308), 270),
        ('text', 'ACCOMPANIED BY A CERTIFIED', 'black', (87, 28, 122, 494), 270),
        ('text', 'ENGINEER AT ALL TIMES!', 'black', (37, 28, 75, 400), 270),
        ('ring', 'red', (45, 450, 412, 765)),
        ('icon', 'black', (30, 495, 412, 765), 'fill'),
        ('slash', 'red', (45, 450, 412, 765))]),
    ('WarningSignsEaster/LargeWarningSignEaster2.png', [
        ('autobase',),
        ('text', 'NOTICE', 'white', (80, 20, 445, 112), 0),
        ('text', 'MEMORY BASED MULTI-AGENT', 'black', (12, 120, 508, 162), 0),
        ('icon', 'black', (85, 188, 432, 502)),
        ('text', 'MEMETIC', 'white', (65, 523, 460, 602), 0),
        ('text', 'BADGER', 'white', (85, 600, 440, 678), 0),
        ('text', 'OUR UNITS USE AN', 'black', (95, 688, 420, 724), 0),
        ('text', 'ADVANCED AI ARCHITECTURE', 'black', (15, 724, 505, 762), 0)]),
    ('WarningSigns/LargeWarningSign2.png', [
        ('autobase',),
        ('text', 'NO', 'white', (130, 15, 390, 105), 0),
        ('text', 'ACCESS', 'white', (40, 105, 480, 200), 0),
        ('icon', 'black', (60, 215, 460, 508)),
        ('text', 'AUTOMATED TURRETS', 'black', (45, 515, 475, 556), 0),
        ('text', 'BEYOND THIS POINT', 'black', (45, 556, 475, 602), 0),
        ('text', 'TRESPASSERS', 'white', (40, 625, 480, 690), 0),
        ('text', 'WILL BE SHOT!', 'white', (40, 690, 480, 762), 0)]),
    ('WarningSigns/SmallWarningSign2.png', [
        ('image', 'Bases/WhitePlate_Small', 0, 0),
        ('mask', 'Bases/HeaderBand_Small_Mask', 'red', (12, 12, 433, 90), 0, 0),
        ('text', 'NO ACCESS', 'white', (18, 18, 432, 86), 0),
        ('text', 'TRESPASSERS', 'black', (25, 100, 425, 153), 0),
        ('text', 'WILL BE SHOT!', 'black', (25, 157, 425, 210), 0)]),
    ('WarningSigns/SmallWarningSign6.png', [
        ('image', 'Bases/WhitePlate_Small', -2, -3),
        ('mask', 'Bases/HeaderBand_Small72_Mask', 'blue', (10, 9, 431, 75), -2, -3),
        ('text', 'NOTICE', 'white', (85, 14, 365, 75), 0),
        ('text', 'AUTHORIZED', 'black', (4, 82, 324, 124), 0),
        ('text', 'PERSONNEL', 'black', (20, 124, 318, 165), 0),
        ('text', 'ONLY', 'black', (78, 164, 256, 214), 0),
        ('icon', 'black', (324, 80, 422, 216))]),
    ('WarningSigns/LargeWarningSign7.png', [
        ('image', 'Bases/WhitePlate_Large', 0, 0),
        ('mask', 'Bases/WidePanel_Large_Mask', 'green', (20, 20, 528, 252), 0, 0),
        ('icon', 'white', (48, 46, 228, 226)),
        ('rect', 'white', (276, 14, 299, 258), 'round'),
        ('text', 'MEDICAL', 'white', (346, 10, 400, 262), 90),
        ('text', 'ROOMS', 'white', (427, 30, 481, 242), 90)]),
    ('WarningSignsEaster/LargeWarningSign16.png', [
        ('image', 'Bases/WhitePlate_Large', 0, -3),
        ('mask', 'Bases/WidePanel_Large_Mask', 'blue', (20, 20, 528, 248), 0, -3),
        ('icon', 'white', (48, 43, 228, 222)),
        ('rect', 'white', (276, 10, 299, 255), 'round'),
        ('text', 'MESS', 'white', (331, 30, 400, 233), 90),
        ('text', 'HALL', 'white', (426, 33, 494, 229), 90)]),
]


def rows_of(mask, min_area=20):
    """Ink blobs grouped into text rows: their boxes (x0, y0, x1, y1), top to bottom."""
    labels, _ = ndimage.label(mask)
    blobs = []
    for region in ndimage.find_objects(labels):
        if region is None:
            continue
        y0, y1, x0, x1 = region[0].start, region[0].stop, region[1].start, region[1].stop
        if (labels[region] > 0).sum() >= min_area:
            blobs.append([x0, y0, x1, y1])
    blobs.sort(key=lambda b: (b[1] + b[3]) / 2)
    rows = []
    for b in blobs:
        for r in rows:
            overlap = min(r[3], b[3]) - max(r[1], b[1])
            if overlap >= 0.4 * min(r[3] - r[1], b[3] - b[1]):
                r[0], r[1], r[2], r[3] = min(r[0], b[0]), min(r[1], b[1]), max(r[2], b[2]), max(r[3], b[3])
                break
        else:
            rows.append(list(b))
    rows.sort(key=lambda r: r[1])
    return rows


# A line this much shorter than our font sets it was squeezed by the sign's designer (the turned words of the 2:1
# signs, about 0.89), not spaced tighter: it gets a horizontal scale instead of a negative tracking.
CONDENSED = 0.93


def text_layer(assets, color, x, y, w, h, words, rotation=0):
    # The tracking that spaces the words across the line's measured length, letters at their own proportions; or,
    # for a squeezed line, the scale that squeezes them. A turned line runs along the box's height.
    font = sign_font(assets)
    length, thickness = (h, w) if rotation % 180 else (w, h)
    ink = compose_sign.render_text(font, words)
    ratio = length / (ink.width * thickness / float(ink.height))
    turn = ' rotation="%d"' % rotation if rotation else ''
    if rotation % 180:
        # The recipe's box is before rotation, about the same center: the measured (turned) box's sides swap.
        cx, cy = x + w / 2.0, y + h / 2.0
        w, h = h, w
        x, y = int(round(cx - w / 2.0)), int(round(cy - h / 2.0))
    if ratio < CONDENSED:
        fit = 'tracking="0" scale="%.3f"' % ratio
    else:
        fit = 'tracking="%.4f"' % compose_sign.fit_tracking(font, words, length, thickness)
    return ('  <Text font="%s" color="%s" x="%d" y="%d" width="%d" height="%d" %s%s>%s</Text>'
            % (FONT, color, x, y, w, h, fit, turn, words))


def color_of(rgb, mask):
    return '#%02X%02X%02X' % tuple(int(c) for c in np.median(rgb[mask], 0))


def recipe(assets, sign, base, header, lines):
    path = os.path.join(assets, sign)
    rgb = np.asarray(Image.open(path).convert('RGB')).astype(float)
    classes = ((rgb[:, :, None, :] - icons.PALETTE[None, None]) ** 2).sum(-1).argmin(-1)
    ink = classes == icons.INK
    rows = np.nonzero(ink.mean(1) > 0.6)[0]
    cols = np.nonzero(ink.mean(0) > 0.6)[0]
    top, left = int(rows[0]), int(cols[0])
    name = os.path.splitext(os.path.basename(sign))[0]
    layers = ['  <Image sprite="%s" x="%d" y="%d" />' % (base, left - BASE_MARGIN, top - BASE_MARGIN)]
    problems = []

    body = icons.body_region(ink)
    _, icon_box = icons.extract(path)
    icon_path = os.path.join(assets, 'Icons', name + '_icon.png')
    icon_mask = np.zeros_like(ink)
    if icon_box and os.path.exists(icon_path):
        # The icon's own color: its solid pixels.
        icon = np.asarray(Image.open(icon_path).convert('RGBA'))
        color = color_of(icon[..., :3].astype(float), icon[..., 3] > 200)
        layers.append('  <Mask sprite="Icons/%s_icon" color="%s" x="%d" y="%d" />'
                      % (name, color, icon_box[0], icon_box[1]))
        # Only the icon's own pixels (a little grown), not its box: text can sit inside the box's corner (sign 10's
        # SITE over the helmet).
        icon_mask[icon_box[1]:icon_box[3], icon_box[0]:icon_box[2]] = icon[..., 3] > 0
        icon_mask = ndimage.binary_dilation(icon_mask, iterations=2)

    if header:
        # The strip: above the body, inside the border; its panel-colored blobs minus the triangle (the largest, left).
        body_rows = np.nonzero(body.any(1))[0]
        strip = np.zeros_like(ink)
        strip[top:body_rows[0], left:int(cols[-1])] = True
        letters = (classes == PANEL) & strip
        labels, count = ndimage.label(letters)
        # Letters are holes in the strip's ink: blobs reaching the strip box's edge are the margin past the chamfers.
        sy0, sy1 = top, int(body_rows[0])
        sx0, sx1 = left, int(cols[-1])
        for index, region in enumerate(ndimage.find_objects(labels)):
            if region is not None and (region[0].start <= sy0 or region[0].stop >= sy1 or
                                       region[1].start <= sx0 or region[1].stop >= sx1):
                letters &= labels != index + 1
        labels, count = ndimage.label(letters)
        if count:
            sizes = ndimage.sum(letters, labels, range(1, count + 1))
            triangle = int(np.argmax(sizes)) + 1
            tri = ndimage.find_objects(labels)[triangle - 1]
            if tri[1].stop < left + (cols[-1] - left) * 0.35:
                letters &= labels != triangle
        found = rows_of(letters)
        if found:
            x0, y0, x1, y1 = min(r[0] for r in found), min(r[1] for r in found), max(r[2] for r in found), max(r[3] for r in found)
            layers.append(text_layer(assets, color_of(rgb, letters), x0, y0, x1 - x0, y1 - y0, header))
        else:
            problems.append('no header letters')

    text = ink & body & ~icon_mask
    found = rows_of(text)
    if len(found) != len(lines):
        problems.append('%d body rows for %d lines' % (len(found), len(lines)))
    for words, (x0, y0, x1, y1) in zip(lines, found):
        layers.append(text_layer(assets, color_of(rgb, text), x0, y0, x1 - x0, y1 - y0, words))

    h, w = ink.shape
    xml = ['<?xml version="1.0" encoding="utf-8"?>',
           '<SignRecipe name="%s" width="%d" height="%d" source="%s">' % (name, w, h, sign)] + layers + ['</SignRecipe>']
    return name, '\n'.join(xml) + '\n', problems


def region_box(region):
    """A region is a box (x0, y0, x1, y1), or a tuple of boxes for a shape no single box covers without taking
    in its neighbors (an explosion's spike reaching past the text beside it). Returns the box around it all and the
    region's pixels inside that box."""
    boxes = region if isinstance(region[0], tuple) else (region,)
    x0, y0 = min(b[0] for b in boxes), min(b[1] for b in boxes)
    x1, y1 = max(b[2] for b in boxes), max(b[3] for b in boxes)
    inside = np.zeros((y1 - y0, x1 - x0), bool)
    for bx0, by0, bx1, by1 in boxes:
        inside[by0 - y0:by1 - y0, bx0 - x0:bx1 - x0] = True
    return (x0, y0, x1, y1), inside


def class_ink(classes, cls, region):
    """The region's box, and the class's pixels in the region within it."""
    box, inside = region_box(region)
    x0, y0, x1, y1 = box
    return box, (classes[y0:y1, x0:x1] == cls) & inside


def class_box(classes, cls, region):
    """The box (x0, y0, x1, y1) of the class's pixels inside the region, or None."""
    (x0, y0, _, _), ink = class_ink(classes, cls, region)
    ys, xs = np.nonzero(ink)
    if len(xs) == 0:
        return None
    return x0 + int(xs.min()), y0 + int(ys.min()), x0 + int(xs.max()) + 1, y0 + int(ys.max()) + 1


def region_color(rgb, classes, cls, region):
    (x0, y0, x1, y1), ink = class_ink(classes, cls, region)
    return color_of(rgb[y0:y1, x0:x1], ink)


def cut_icon(assets, name, rgb, classes, palette, cls, region, index=1, fill=None):
    """The class's pixels in the region as an icon in the class's color; alpha from each pixel's place between the
    region's background color and the icon's color, so its edges stay anti-aliased. <fill>, pixels of the sign, are
    solid icon too (what another element covers). Returns its top-left and color."""
    (x0, y0, x1, y1), ink = class_ink(classes, cls, region)
    part = rgb[y0:y1, x0:x1]
    labels = classes[y0:y1, x0:x1]
    background = np.bincount(labels[~ink].ravel()).argmax()
    # Solid pixels of another color than the icon's and the background's (the gray half beside a lime half) are not
    # the icon's, however close. Blends are: the dark olive between black and yellow is nearest to red.
    solid = np.sqrt(((part - palette[labels]) ** 2).sum(-1)) < SOLID
    other = (labels != cls) & (labels != background) & solid
    ink_rgb = np.median(part[ink], 0)
    back_rgb = np.median(part[labels == background], 0)
    direction = ink_rgb - back_rgb
    alpha = np.clip(((part - back_rgb) * direction).sum(-1) / max(1.0, (direction ** 2).sum()), 0, 1)
    alpha[~ndimage.binary_dilation(ink, iterations=2) | other] = 0
    if fill is not None:
        alpha[fill[y0:y1, x0:x1]] = 1
    ys, xs = np.nonzero(alpha > 0.02)
    ax0, ay0 = max(0, xs.min() - 2), max(0, ys.min() - 2)
    ax1, ay1 = min(alpha.shape[1], xs.max() + 3), min(alpha.shape[0], ys.max() + 3)
    out = np.zeros((ay1 - ay0, ax1 - ax0, 4), 'uint8')
    out[..., :3] = ink_rgb.astype('uint8')
    out[..., 3] = (alpha[ay0:ay1, ax0:ax1] * 255).round().astype('uint8')
    Image.fromarray(out, 'RGBA').save(os.path.join(assets, icon_sprite(name, index) + '.png'))
    return x0 + int(ax0), y0 + int(ay0), '#%02X%02X%02X' % tuple(int(c) for c in ink_rgb)


def icon_sprite(name, index):
    # A sign's icons: <sign>_icon, then <sign>_icon2... for pictograms in several colors.
    return 'Icons/%s_icon%s' % (name, '' if index == 1 else index)


# Drawn this many times larger, then reduced: anti-aliased edges.
SUPERSAMPLE = 4
_prohibitions = {}


def prohibition(assets, name, rgb, classes, cls, region):
    """
    A prohibition sign's ring and slash, measured on the class's pixels and drawn whole as two sprites of the same
    box: the pictogram under the slash hides parts of the ring, so the vanilla pixels have gaps. The ring's outer
    radius comes from the pixels' extent, its inner radius from where the ring stops covering most of each circle;
    the slash is the principal axis of the red inside the ring, as wide as its pixels reach, ending in the ring.
    Returns (x, y, color, slash pixels of the sign).
    """
    if name in _prohibitions:
        return _prohibitions[name]
    (rx0, ry0, _, _), ink = class_ink(classes, cls, region)
    ys, xs = np.nonzero(ink)
    xs, ys = xs + rx0 + 0.5, ys + ry0 + 0.5
    cx, cy = (xs.min() + xs.max()) / 2.0, (ys.min() + ys.max()) / 2.0
    outer = (xs.max() - xs.min() + ys.max() - ys.min() + 2) / 4.0
    d = np.hypot(xs - cx, ys - cy)
    inner = outer
    while inner > 2:
        r = inner - 1
        share = ((d >= r) & (d < r + 1)).sum() / (2 * np.pi * (r + 0.5))
        if share < 0.4:
            break
        inner = r
    inside = d < inner - 3
    sx, sy = xs[inside], ys[inside]
    mx, my = sx.mean(), sy.mean()
    _, vectors = np.linalg.eigh(np.cov(np.vstack([sx - mx, sy - my])))
    ux, uy = vectors[:, 1]
    half = np.percentile(np.abs((sx - mx) * -uy + (sy - my) * ux), 99) + 0.5

    size = int(np.ceil(outer * 2)) + 4
    x0, y0 = int(np.floor(cx - size / 2.0)), int(np.floor(cy - size / 2.0))
    k = SUPERSAMPLE
    ring = Image.new('L', (size * k, size * k), 0)
    draw = ImageDraw.Draw(ring)
    ox, oy = (cx - x0) * k, (cy - y0) * k
    draw.ellipse((ox - outer * k, oy - outer * k, ox + outer * k, oy + outer * k), fill=255)
    draw.ellipse((ox - inner * k, oy - inner * k, ox + inner * k, oy + inner * k), fill=0)
    slash = Image.new('L', ring.size, 0)
    px, py = (mx - x0) * k, (my - y0) * k
    long_ = outer * 2 * k
    ImageDraw.Draw(slash).polygon([(px + ux * long_ - uy * half * k, py + uy * long_ + ux * half * k),
                                   (px + ux * long_ + uy * half * k, py + uy * long_ - ux * half * k),
                                   (px - ux * long_ + uy * half * k, py - uy * long_ - ux * half * k),
                                   (px - ux * long_ - uy * half * k, py - uy * long_ + ux * half * k)], fill=255)
    # The slash ends in the middle of the ring.
    disk = Image.new('L', ring.size, 0)
    middle = (outer + inner) / 2.0 * k
    ImageDraw.Draw(disk).ellipse((ox - middle, oy - middle, ox + middle, oy + middle), fill=255)
    slash = Image.fromarray(np.minimum(np.asarray(slash), np.asarray(disk)))
    for part, image in (('ring', ring), ('slash', slash)):
        white = Image.new('RGBA', (size, size), (255, 255, 255, 255))
        white.putalpha(image.resize((size, size), Image.BOX))
        white.save(os.path.join(assets, 'Icons', '%s_%s.png' % (name, part)))
    # The slash on the sign, a little wider: what it covers of the pictogram under it.
    gy, gx = np.mgrid[0:rgb.shape[0], 0:rgb.shape[1]] + 0.5
    across = np.abs((gx - mx) * -uy + (gy - my) * ux)
    covered = (across <= half + 1) & (np.hypot(gx - cx, gy - cy) <= inner)
    color = region_color(rgb, classes, cls, region)
    _prohibitions[name] = (x0, y0, color, covered)
    return _prohibitions[name]


# A pixel this close to its palette color is solid, not an anti-aliased edge: only those fill erased pixels.
SOLID = 40


def auto_base(assets, name, rgb, classes, palette, elements):
    """The sign with its text and icon elements erased, written as Bases/Signs/<name>_base.png. Every element's
    pixels, with their anti-aliased rim, go at once and take the nearest solid pixel left: an element crossing two
    panels (a scribble over a box's edge) leaves both panels and their edge whole, and no erased pixel or blended rim
    color fills another."""
    gone = np.zeros(classes.shape, bool)
    for element in elements:
        # Rects go too: drawn as layers, they would otherwise be in the base twice.
        if element[0] in ('text', 'icon', 'rect', 'ring', 'slash'):
            cls, region = (element[2], element[3]) if element[0] == 'text' else (element[1], element[2])
            (x0, y0, x1, y1), ink = class_ink(classes, CLASS[cls], region)
            gone[y0:y1, x0:x1] |= ndimage.binary_dilation(ink, iterations=3)
    solid = np.sqrt(((rgb - palette[classes]) ** 2).sum(-1)) < SOLID
    source = solid & ~gone
    base = rgb.copy()
    _, (ys, xs) = ndimage.distance_transform_edt(~source, return_indices=True)
    base[gone] = rgb[ys[gone], xs[gone]]
    folder = os.path.join(assets, 'Bases', 'Signs')
    if not os.path.isdir(folder):
        os.makedirs(folder)
    Image.fromarray(base.round().astype('uint8')).save(os.path.join(folder, name + '_base.png'))
    return 'Bases/Signs/%s_base' % name


def spec_recipe(assets, sign, elements, extra=()):
    rgb = np.asarray(Image.open(os.path.join(assets, sign)).convert('RGB')).astype(float)
    # The shared palette, then the sign's extra colors; classes the sign does not use stay unreachable.
    palette = np.array(list(icons.PALETTE) + [EXTRA_COLORS[c] if c in extra else (-1000, -1000, -1000)
                                               for c in EXTRA_COLORS], float)
    classes = ((rgb[:, :, None, :] - palette[None, None]) ** 2).sum(-1).argmin(-1)
    name = os.path.splitext(os.path.basename(sign))[0]
    layers, problems = [], []
    icon_count = 0
    for element in elements:
        kind = element[0]
        if kind == 'autobase':
            layers.append('  <Image sprite="%s" x="0" y="0" />'
                          % auto_base(assets, name, rgb, classes, palette, elements))
        elif kind == 'image':
            layers.append('  <Image sprite="%s" x="%d" y="%d" />' % element[1:])
        elif kind == 'mask':
            _, src, cls, sample, x, y = element
            layers.append('  <Mask sprite="%s" color="%s" x="%d" y="%d" />'
                          % (src, region_color(rgb, classes, CLASS[cls], sample), x, y))
        elif kind in ('ring', 'slash'):
            x, y, color, _ = prohibition(assets, name, rgb, classes, CLASS[element[1]], element[2])
            layers.append('  <Mask sprite="Icons/%s_%s" color="%s" x="%d" y="%d" />' % (name, kind, color, x, y))
        elif kind == 'rect':
            cls, region = element[1], element[2]
            box = class_box(classes, CLASS[cls], region)
            w, h = box[2] - box[0], box[3] - box[1]
            radius = ' radius="%g"' % (min(w, h) / 2.0) if element[3:] == ('round',) else ''
            layers.append('  <Rect color="%s" x="%d" y="%d" width="%d" height="%d"%s />'
                          % (region_color(rgb, classes, CLASS[cls], region), box[0], box[1], w, h, radius))
        elif kind == 'icon':
            cls, region = element[1], element[2]
            fill = None
            if element[3:] == ('fill',):
                # What the slash covers of this pictogram, where the pictogram reaches on both sides of it.
                slash = next(e for e in elements if e[0] == 'slash')
                covered = prohibition(assets, name, rgb, classes, CLASS[slash[1]], slash[2])[3]
                box, own = class_ink(classes, CLASS[cls], region)
                figure = np.zeros(classes.shape, bool)
                figure[box[1]:box[3], box[0]:box[2]] = own
                closed = ndimage.binary_closing(figure, structure=np.ones((3, 3)), iterations=20)
                fill = covered & closed
            icon_count += 1
            x, y, color = cut_icon(assets, name, rgb, classes, palette, CLASS[cls], region, icon_count, fill)
            layers.append('  <Mask sprite="%s" color="%s" x="%d" y="%d" />'
                          % (icon_sprite(name, icon_count), color, x, y))
        elif kind == 'text':
            _, words, cls, region, rotation = element
            box = class_box(classes, CLASS[cls], region)
            if box is None:
                problems.append('no %s text in %s' % (cls, region))
                continue
            x0, y0, x1, y1 = box
            layers.append(text_layer(assets, region_color(rgb, classes, CLASS[cls], region), x0, y0, x1 - x0,
                                     y1 - y0, words, rotation))
    h, w = classes.shape
    xml = ['<?xml version="1.0" encoding="utf-8"?>',
           '<SignRecipe name="%s" width="%d" height="%d" source="%s">' % (name, w, h, sign)] + layers + ['</SignRecipe>']
    return name, '\n'.join(xml) + '\n', problems


def main():
    parser = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    parser.add_argument('--source', required=True, help='the local source folder')
    parser.add_argument('--out', required=True, help='the recipes folder')
    args = parser.parse_args()
    os.makedirs(args.out, exist_ok=True)
    results = [recipe(args.source, sign, base, header, lines) for sign, base, header, lines in SIGNS]
    results += [spec_recipe(args.source, *spec) for spec in SPEC_SIGNS]
    for name, xml, problems in results:
        with open(os.path.join(args.out, name + '.xml'), 'w', encoding='utf-8') as f:
            f.write(xml)
        print('%-26s %s' % (name, '; '.join(problems) if problems else 'ok'))


if __name__ == '__main__':
    main()
