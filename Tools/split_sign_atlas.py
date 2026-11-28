#!/usr/bin/env python3
"""Splits a Space Engineers sign atlas into one image per sign.

The vanilla signs draw from shared atlases (WarningSigns_cm.DDS holds every large warning sign): each block's model
samples one rectangle of it. This finds those rectangles and writes each as its own image, plus a JSON map.

Rectangles come from the game's models by default: every model whose material samples the atlas gives its UV
rectangle, named after the block that uses the model. A different texture with the same layout (a retexture mod, a new
version of the atlas) is cut by the same rectangles with --texture. --auto finds panels from the colors instead, for a
texture no model uses.

--layers also writes each sign's palette layers: every pixel is classed to its nearest palette color (the atlases use a
few flat colors: black and white text, yellow, green, blue and red panels, black icons), one mask image per color.

Needs Pillow (with DDS support), numpy and scipy.

usage:
  split_sign_atlas.py --content <SpaceEngineers/Content> --atlas WarningSigns_cm --out <folder>
  split_sign_atlas.py --content <...> --atlas WarningSigns_cm --texture my_retexture.dds --out <folder> --layers
  split_sign_atlas.py --texture some_atlas.dds --auto --out <folder>
"""
import argparse
import glob
import json
import os
import re
import struct
import sys

import numpy as np
from PIL import Image
from scipy import ndimage

PALETTE = {
    'white': (240, 240, 240),
    'yellow': (245, 185, 20),
    'black': (18, 18, 18),
    'green': (20, 140, 80),
    'blue': (30, 85, 150),
    'red': (160, 30, 30),
}

INDEXED_TAG_VERSION = 1066002


# ---- MWM reading ---------------------------------------------------------------------------------------------------

class Reader:
    def __init__(self, data, position=0):
        self.data = data
        self.position = position

    def int32(self):
        value = struct.unpack_from('<i', self.data, self.position)[0]
        self.position += 4
        return value

    def uint32(self):
        value = struct.unpack_from('<I', self.data, self.position)[0]
        self.position += 4
        return value

    def boolean(self):
        value = self.data[self.position] != 0
        self.position += 1
        return value

    def string(self):
        length = shift = 0
        while True:
            byte = self.data[self.position]
            self.position += 1
            length |= (byte & 0x7F) << shift
            shift += 7
            if not byte & 0x80:
                break
        value = self.data[self.position:self.position + length].decode('utf-8', 'replace')
        self.position += length
        return value


def half(value):
    return struct.unpack('<e', struct.pack('<H', value))[0]


def read_model(path):
    """The model's UVs and its mesh parts as (material textures, triangle indices); None when unreadable."""
    data = open(path, 'rb').read()
    reader = Reader(data)
    if reader.string() != 'Debug':
        return None
    version = 0
    for _ in range(reader.int32()):
        line = reader.string()
        if line.startswith('Version:'):
            version = int(line[8:])
    if version < INDEXED_TAG_VERSION:
        return None
    tags = {}
    for _ in range(reader.int32()):
        name = reader.string()
        tags[name] = reader.int32()
    if 'TexCoords0' not in tags or 'MeshParts' not in tags:
        return None

    reader = Reader(data, tags['TexCoords0'])
    if reader.string() != 'TexCoords0':
        return None
    uvs = []
    for _ in range(reader.int32()):
        packed = reader.uint32()
        uvs.append((half(packed & 0xFFFF), half(packed >> 16)))

    reader = Reader(data, tags['MeshParts'])
    if reader.string() != 'MeshParts':
        return None
    parts = []
    for _ in range(reader.int32()):
        reader.int32()
        if version < 1052001:
            reader.int32()
        indices = [reader.int32() for _ in range(reader.int32())]
        textures = {}
        if reader.boolean():
            reader.string()  # material name
            if version < 1052002:
                reader.string()
                reader.string()
            else:
                for _ in range(reader.int32()):
                    key = reader.string()
                    textures[key] = reader.string()
            if version >= 1068001:
                for _ in range(reader.int32()):
                    reader.string()
                    reader.string()
            if version < 1157001:
                reader.position += 7 * 4
            technique = str(reader.int32()) if version < 1052001 else reader.string()
            if technique == 'GLASS':
                if version >= 1043001:
                    reader.string()
                    reader.string()
                    reader.boolean()
                else:
                    reader.position += 16
        parts.append((textures, indices))
    return uvs, parts


def texture_stem(path):
    return os.path.splitext(os.path.basename(path.replace('\\', '/')))[0].lower()


# ---- Layout from the game's models ----------------------------------------------------------------------------------

def block_names(content):
    """Model path (lowercase, '/' separated, relative to Content) -> block subtypes that use it."""
    names = {}
    for sbc in glob.glob(os.path.join(content, 'Data', '**', '*.sbc'), recursive=True):
        try:
            text = open(sbc, encoding='utf-8-sig', errors='replace').read()
        except OSError:
            continue
        for block in re.findall(r'<Definition\b.*?</Definition>', text, re.S):
            model = re.search(r'<Model>([^<]+)</Model>', block)
            subtype = re.search(r'<SubtypeId>([^<]*)</SubtypeId>', block)
            if model and subtype and subtype.group(1):
                key = model.group(1).strip().replace('\\', '/').lower()
                names.setdefault(key, []).append(subtype.group(1))
    return names


def overlap(a, b):
    """Intersection over union of two rectangles."""
    ix = max(0, min(a[2], b[2]) - max(a[0], b[0]))
    iy = max(0, min(a[3], b[3]) - max(a[1], b[1]))
    inter = ix * iy
    union = (a[2] - a[0]) * (a[3] - a[1]) + (b[2] - b[0]) * (b[3] - b[1]) - inter
    return inter / float(union) if union else 0.0


def layout_from_models(content, atlas, size, min_side):
    """Rectangles (x0, y0, x1, y1 in pixels of a texture of this size) the models sample, with their blocks."""
    stem = atlas.lower()
    blocks = block_names(content)
    found = {}
    models_root = os.path.join(content, 'Models')
    for path in glob.glob(os.path.join(models_root, '**', '*.mwm'), recursive=True):
        # Coarser LODs repeat LOD0's UVs. A model with LODs often keeps its mesh in _LOD0 and only the LOD list in
        # the base file, so LOD0 is read and credited to the base model's blocks.
        if re.search(r'_LOD[1-9]\d*\.mwm$', path, re.I):
            continue
        try:
            model = read_model(path)
        except (struct.error, IndexError, UnicodeDecodeError):
            continue
        if model is None:
            continue
        uvs, parts = model
        relative = re.sub(r'_lod0\.mwm$', '.mwm', os.path.relpath(path, content).replace('\\', '/').lower())
        for textures, indices in parts:
            if not any(texture_stem(value) == stem for value in textures.values()):
                continue
            rect = face_rect(uvs, indices, size)
            if rect is None or rect[2] - rect[0] < min_side or rect[3] - rect[1] < min_side:
                continue
            match = None
            for known in found:
                if overlap(known, rect) >= MERGE_OVERLAP:
                    match = known
                    break
            if match is None:
                match = rect
                found[match] = {'models': [], 'blocks': []}
            entry = found[match]
            entry['models'].append(relative)
            for name in blocks.get(relative, []):
                if name not in entry['blocks']:
                    entry['blocks'].append(name)
    signs = []
    for rect, entry in found.items():
        name = entry['blocks'][0] if entry['blocks'] else texture_stem(entry['models'][0])
        signs.append({'name': name, 'rect': list(rect), 'blocks': entry['blocks'], 'models': entry['models']})
    signs.sort(key=lambda sign: (sign['rect'][1] // 64, sign['rect'][0]))
    return signs


# Large and small variants of a sign sample the same panel, give or take its border.
MERGE_OVERLAP = 0.85


def face_rect(uvs, indices, size):
    """The pixel rectangle of the largest UV island: the sign's face, not the frame or back mapped elsewhere."""
    parent = {}

    def find(v):
        while parent[v] != v:
            parent[v] = parent[parent[v]]
            v = parent[v]
        return v

    for i in range(0, len(indices) - 2, 3):
        a, b, c = indices[i], indices[i + 1], indices[i + 2]
        for v in (a, b, c):
            parent.setdefault(v, v)
        ra, rb, rc = find(a), find(b), find(c)
        parent[rb] = ra
        parent[find(rc)] = ra
    islands = {}
    for v in parent:
        islands.setdefault(find(v), []).append(v)
    width, height = size
    best, best_area = None, 0.0
    for vertices in islands.values():
        us = [uvs[v][0] for v in vertices]
        vs = [uvs[v][1] for v in vertices]
        area = (max(us) - min(us)) * (max(vs) - min(vs))
        if area > best_area:
            best_area = area
            best = (max(0, int(round(min(us) * width))), max(0, int(round(min(vs) * height))),
                    min(width, int(round(max(us) * width))), min(height, int(round(max(vs) * height))))
    if best is None or best[2] - best[0] < 4 or best[3] - best[1] < 4:
        return None
    return best


# ---- Layout from colors ---------------------------------------------------------------------------------------------

def classify(rgb):
    """Index of the nearest palette color per pixel."""
    palette = np.array(list(PALETTE.values()), dtype=np.int32)
    distance = ((rgb[:, :, None, :].astype(np.int32) - palette[None, None, :, :]) ** 2).sum(-1)
    return distance.argmin(-1)


def layout_from_colors(rgb, min_side):
    """Panels: blocks of pixels separated by the gutter, the color most common along the texture's border."""
    classes = classify(rgb)
    border = np.concatenate([classes[0], classes[-1], classes[:, 0], classes[:, -1]])
    gutter = np.bincount(border).argmax()
    # A little erosion splits panels that touch the gutter only at their rounded corners.
    panels = ndimage.binary_erosion(classes != gutter, iterations=2)
    labels, _ = ndimage.label(panels)
    signs = []
    for index, region in enumerate(ndimage.find_objects(labels)):
        y0, y1 = region[0].start - 2, region[0].stop + 2
        x0, x1 = region[1].start - 2, region[1].stop + 2
        if x1 - x0 < min_side or y1 - y0 < min_side:
            continue
        signs.append({'name': 'sign_%02d' % index, 'rect': [max(0, x0), max(0, y0), x1, y1], 'blocks': [], 'models': []})
    signs.sort(key=lambda sign: (sign['rect'][1] // 64, sign['rect'][0]))
    for index, sign in enumerate(signs):
        sign['name'] = 'sign_%02d' % index
    return signs


# ---- Output ---------------------------------------------------------------------------------------------------------

def safe(name):
    return re.sub(r'[^A-Za-z0-9_.-]+', '_', name)


def write_layers(rgb, sign, folder):
    x0, y0, x1, y1 = sign['rect']
    classes = classify(rgb[y0:y1, x0:x1])
    layers = {}
    for index, color in enumerate(PALETTE):
        mask = classes == index
        share = float(mask.mean())
        if share < 0.002:
            continue
        Image.fromarray((mask * 255).astype('uint8')).save(os.path.join(folder, color + '.png'))
        layers[color] = round(share, 4)
    return layers


def main():
    parser = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    parser.add_argument('--content', help='the game\'s Content folder (for the layout from models)')
    parser.add_argument('--atlas', help='the atlas texture name the models sample, e.g. WarningSigns_cm')
    parser.add_argument('--texture', help='the texture to cut (default: the atlas from Content)')
    parser.add_argument('--out', required=True, help='output folder')
    parser.add_argument('--auto', action='store_true', help='find panels from colors instead of models')
    parser.add_argument('--layers', action='store_true', help='also write each sign\'s palette layers')
    parser.add_argument('--min-side', type=int, default=96,
                        help='smallest sign side in pixels (drops small decals other models sample)')
    args = parser.parse_args()

    texture = args.texture
    if texture is None:
        if not (args.content and args.atlas):
            parser.error('give --texture, or --content and --atlas')
        candidates = [path for path in glob.glob(os.path.join(args.content, 'Textures', '**', '*'), recursive=True)
                      if texture_stem(path) == args.atlas.lower()]
        if not candidates:
            parser.error('no texture named %s under %s/Textures' % (args.atlas, args.content))
        texture = candidates[0]

    image = Image.open(texture)
    rgb = np.asarray(image.convert('RGB'))
    size = image.size

    if args.auto:
        signs = layout_from_colors(rgb, args.min_side)
    else:
        if not (args.content and args.atlas):
            parser.error('the layout from models needs --content and --atlas (or use --auto)')
        signs = layout_from_models(args.content, args.atlas, size, args.min_side)
        if not signs:
            sys.exit('no model samples %s; try --auto' % args.atlas)

    os.makedirs(args.out, exist_ok=True)
    rgba = image.convert('RGBA')
    used = set()
    for sign in signs:
        name = safe(sign['name'])
        while name in used:
            name += '_'
        used.add(name)
        sign['file'] = name + '.png'
        x0, y0, x1, y1 = sign['rect']
        # Color textures keep metalness in alpha: the images are written opaque.
        crop = rgba.crop((x0, y0, x1, y1))
        crop.putalpha(255)
        crop.save(os.path.join(args.out, sign['file']))
        if args.layers:
            folder = os.path.join(args.out, name + '_layers')
            os.makedirs(folder, exist_ok=True)
            sign['layers'] = write_layers(rgb, sign, folder)
        print('%-32s %4d,%4d - %4d,%4d  %s' % (name, x0, y0, x1, y1, ', '.join(sign['blocks'][:3])))

    json.dump({'texture': texture, 'size': list(size), 'signs': signs},
              open(os.path.join(args.out, 'map.json'), 'w'), indent=1)
    print('%d signs written to %s' % (len(signs), args.out))


if __name__ == '__main__':
    main()
