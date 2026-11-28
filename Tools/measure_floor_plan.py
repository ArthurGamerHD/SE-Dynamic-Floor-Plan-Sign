#!/usr/bin/env python3
"""Measures the floor plan sign template (FloorPlanMaintenance_LOD0.mwm) for the unified sign format.

The floor plan face is drawn from the vanilla WarningSignsEaster atlas, as warning signs are. This reads the template's
WarningSignsEaster part and prints, in that atlas's pixels:
  - the plate (the part without the vanilla label letters and marker, its largest plane): its texture rectangle and
    the map from model metres to atlas pixels;
  - the marker pieces' texture rectangles (the chevron quad and the two brackets), to cut them into the sign atlas.

The marker and letter ranges are RuntimeMwmBuilder's (MARKER_* and TEMPLATE_GLYPH_COUNT).

usage: python3 -I Tools/measure_floor_plan.py <SpaceEngineers/Content> [--json out.json]
"""
import argparse
import json
import os
import struct
import sys

TEMPLATE = os.path.join('Models', 'Cubes', 'large', 'FloorPlanMaintenance_LOD0.mwm')
ATLAS_SIZE = 2048
SIGN_MATERIAL = 'WarningSignsEaster'
TEMPLATE_GLYPH_COUNT = 11
MARKER_QUAD = range(2493, 2497)
MARKER_BRACKETS = range(2517, 2557)


class Reader:
    def __init__(self, data):
        self.data = data
        self.pos = 0

    def u8(self):
        v = self.data[self.pos]
        self.pos += 1
        return v

    def i32(self):
        v = struct.unpack_from('<i', self.data, self.pos)[0]
        self.pos += 4
        return v

    def u32(self):
        v = struct.unpack_from('<I', self.data, self.pos)[0]
        self.pos += 4
        return v

    def u64(self):
        v = struct.unpack_from('<Q', self.data, self.pos)[0]
        self.pos += 8
        return v

    def string(self):
        # .NET BinaryWriter: 7-bit encoded length, UTF-8.
        length, shift = 0, 0
        while True:
            b = self.u8()
            length |= (b & 0x7F) << shift
            if not b & 0x80:
                break
            shift += 7
        s = self.data[self.pos:self.pos + length].decode('utf-8')
        self.pos += length
        return s


def half(h):
    return struct.unpack('<e', struct.pack('<H', h))[0]


def read_container(data):
    r = Reader(data)
    assert r.string() == 'Debug'
    version = 0
    for _ in range(r.i32()):
        line = r.string()
        if line.startswith('Version:'):
            version = int(line[len('Version:'):])
    tags = []
    for _ in range(r.i32()):
        tags.append((r.string(), r.i32()))
    offsets = sorted(o for _, o in tags)
    chunks = {}
    for name, off in tags:
        nxt = [o for o in offsets if o > off]
        chunks[name] = data[off:nxt[0] if nxt else len(data)]
    return version, chunks


def skip_dictionary(r):
    for _ in range(r.i32()):
        r.string()
        r.string()


def read_parts(chunk, version):
    r = Reader(chunk)
    assert r.string() == 'MeshParts'
    parts = []
    for _ in range(r.i32()):
        r.i32()
        if version < 1052001:
            r.i32()
        indices = [r.i32() for _ in range(r.i32())]
        name = None
        if r.u8():
            name = r.string()
            if version < 1052002:
                r.string()
                r.string()
            else:
                skip_dictionary(r)
            if version >= 1068001:
                skip_dictionary(r)
            if version < 1157001:
                r.pos += 7 * 4
            technique = str(r.i32()) if version < 1052001 else r.string()
            if technique == 'GLASS':
                if version >= 1043001:
                    r.string()
                    r.string()
                    r.u8()
                else:
                    r.pos += 16
        parts.append((name, indices))
    return parts


def stream(chunk, tag, reader):
    r = Reader(chunk)
    assert r.string() == tag
    return [reader(r) for _ in range(r.i32())]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('content')
    ap.add_argument('--json')
    args = ap.parse_args()
    with open(os.path.join(args.content, TEMPLATE), 'rb') as f:
        data = f.read()
    version, chunks = read_container(data)
    positions = [(half(v & 0xFFFF), half((v >> 16) & 0xFFFF), half((v >> 32) & 0xFFFF))
                 for v in stream(chunks['Vertices'], 'Vertices', Reader.u64)]
    uvs = [(half(v & 0xFFFF), half(v >> 16)) for v in stream(chunks['TexCoords0'], 'TexCoords0', Reader.u32)]
    parts = read_parts(chunks['MeshParts'], version)
    sign = [ix for name, ix in parts if name == SIGN_MATERIAL]
    if not sign:
        sys.exit('no %s part' % SIGN_MATERIAL)
    indices = sign[0]
    marker = set(MARKER_QUAD) | set(MARKER_BRACKETS)
    tail = len(indices) - TEMPLATE_GLYPH_COUNT * 2 * 3
    plate = []
    for t in range(0, tail, 3):
        tri = indices[t:t + 3]
        if all(i in marker for i in tri):
            continue
        plate.append(tri)

    # The plate's largest plane (normals to 0.05, distances to a millimetre), as RuntimeMwmBuilder.GetWarningFace.
    def plane(tri):
        a, b, c = (positions[i] for i in tri)
        e1 = [b[k] - a[k] for k in range(3)]
        e2 = [c[k] - a[k] for k in range(3)]
        n = [e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0]]
        area = (n[0] ** 2 + n[1] ** 2 + n[2] ** 2) ** 0.5 * 0.5
        if area < 1e-8:
            return None, 0
        n = [x / (area * 2) for x in n]
        d = sum(n[k] * a[k] for k in range(3))
        return (round(n[0] * 20), round(n[1] * 20), round(n[2] * 20), round(d * 1000)), area

    areas, members = {}, {}
    for tri in plate:
        key, area = plane(tri)
        if key is None:
            continue
        areas[key] = areas.get(key, 0) + area
        members.setdefault(key, []).append(tri)
    best = max(areas, key=areas.get)
    face = members[best]
    verts = sorted({i for tri in face for i in tri})
    us = [uvs[i][0] * ATLAS_SIZE for i in verts]
    vs = [uvs[i][1] * ATLAS_SIZE for i in verts]
    xs = [positions[i][0] for i in verts]
    ys = [positions[i][1] for i in verts]
    # Least squares u = ax*x + bx, v = ay*y + by (the face is axis aligned: x right, y up, v down).
    def fit(src, dst):
        n = len(src)
        mx, my = sum(src) / n, sum(dst) / n
        sxx = sum((s - mx) ** 2 for s in src)
        sxy = sum((s - mx) * (d - my) for s, d in zip(src, dst))
        a = sxy / sxx
        return a, my - a * mx
    ax, bx = fit(xs, us)
    ay, by = fit(ys, vs)
    residual = max(max(abs(ax * x + bx - u) for x, u in zip(xs, us)), max(abs(ay * y + by - v) for y, v in zip(ys, vs)))

    def rect(indices_):
        pu = [uvs[i][0] * ATLAS_SIZE for i in indices_]
        pv = [uvs[i][1] * ATLAS_SIZE for i in indices_]
        return [min(pu), min(pv), max(pu), max(pv)]

    def bounds(indices_):
        px = [positions[i][0] for i in indices_]
        py = [positions[i][1] for i in indices_]
        return [min(px), min(py), max(px), max(py)]

    result = {
        'plate_triangles': len(face),
        'plate_uv_rect': [min(us), min(vs), max(us), max(vs)],
        'plate_metres': [min(xs), min(ys), max(xs), max(ys)],
        'u_per_x': [ax, bx], 'v_per_y': [ay, by], 'fit_residual_px': residual,
        'marker_quad_uv_rect': rect(MARKER_QUAD), 'marker_quad_metres': bounds(MARKER_QUAD),
        'brackets_uv_rect': rect(MARKER_BRACKETS), 'brackets_metres': bounds(MARKER_BRACKETS),
        'face_z': positions[verts[0]][2],
    }
    text = json.dumps(result, indent=2)
    print(text)
    if args.json:
        with open(args.json, 'w') as f:
            f.write(text)


if __name__ == '__main__':
    main()
