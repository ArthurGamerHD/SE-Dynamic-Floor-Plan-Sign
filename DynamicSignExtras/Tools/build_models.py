"""Builds the demo's models from the vanilla warning sign that needs no DLC (WarningSignEaster2) in the Mod SDK.

The sign is not scaled: every vertex moves outward with its own corner, so the corner brackets, the frame's thickness
and the screws keep their vanilla size and only the straight runs between the corners get longer.
The diamond is such a square, turned; the octagon, the circle and the triangle have no vanilla corners to keep, so the vanilla frame's cross-section runs around them instead.

usage: blender -b --factory-startup -P build_models.py -- [--no-mwm] [--only <sign key>]
Signs do not depend on each other: build.sh runs one process per sign.
MWMHOST: the MwmHost.exe that runs the SDK's MwmBuilder and writes the collision (default: the StableElevatorMod
checkout beside this repository).
"""
import math
import os
import re
import subprocess
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from signs import MARGIN, SIGNS, SMALL_SIGNS, TRIANGLE_RADIUS, triangle_corners  # noqa: E402

PROJECT = os.path.dirname(HERE)
BUILD = os.path.join(HERE, "build")
# MwmBuilder names LODs and geometry after the source's path from "Content" on.
SOURCES = os.path.join(BUILD, "Content", "Models", "DynamicSigns")
OUTPUT = os.path.join(PROJECT, "Content", "Models", "DynamicSigns")
MODEL_FOLDER = "Models\\DynamicSigns\\"
SDK = os.path.expanduser("~/.local/share/Steam/steamapps/common/SpaceEngineersModSDK")
SOURCE = os.path.join(SDK, "OriginalContent", "Models", "Cubes", "large")
MWMBUILDER = os.path.join(SDK, "Tools", "VRageEditor", "Plugins", "ModelBuilder")
MWMHOST = os.environ.get("MWMHOST", os.path.normpath(os.path.join(
    PROJECT, "..", "..", "StableElevatorMod", "StableElevatorMod", "tools", "blockout", "MwmHost", "bin",
    "MwmHost.exe")))

FACE_MATERIAL = "WarningSignsEaster"
# Suffix, vanilla source, distance the LOD starts at (farther than vanilla's 8/25/45: these signs are larger).
LODS = [("", "WarningSignEaster2", 0), ("_LOD1", "WarningSignEaster2_LOD1", 20), ("_LOD2", "WarningSignEaster2_LOD2", 60),
        ("_LOD3", "WarningSignEaster2_LOD3", 110)]
CONSTRUCTION = ("_Construction", "WarningSign3Construction_1")
# WarningSignEaster2, metres in Blender's axes (x right, z up, the front towards -y).
CENTER = Vector((0.0, 0.0, 0.13652))
HALF_WIDTH, HALF_HEIGHT = 0.49981, 0.72156
BACK, FRONT = 1.25, 1.2069

# How far the corners cut into the frame's outline: the largest |x| + |z| is HALF_WIDTH + HALF_HEIGHT - CORNER_CUT.
CORNER_CUT = 0.07726
# The vanilla cross-section of each LOD, back to front: (distance in from the edge, depth). A LOD3 plate is flat.
FRAME_PROFILES = {
    "": [(0.005, 1.25), (0.0013, 1.2496), (0.0, 1.2486), (0.0, 1.2284), (0.0013, 1.2273), (0.005, 1.227),
         (0.0408, 1.227), (0.0446, 1.2272), (0.0458, 1.2278), (0.0458, 1.2359), (0.0471, 1.2365), (0.0508, 1.2367)],
    "_LOD1": [(0.0, 1.25), (0.0, 1.227), (0.0458, 1.227), (0.0458, 1.2367)],
    "_LOD2": [(0.0, 1.25), (0.0, 1.227), (0.0458, 1.227), (0.0458, 1.2367)],
    "_LOD3": [(0.0, 1.25), (0.0, 1.2367)],
}
FACE_PROFILES = {
    "": [(0.0563, 1.2448), (0.0563, 1.232), (0.0576, 1.2282), (0.0613, 1.227)],
    "_LOD1": [(0.0563, 1.2448), (0.0563, 1.227)],
    "_LOD2": [(0.0563, 1.227)],
    "_LOD3": [(0.0491, 1.227)],
}
# Per corner of the triangle.
ARC_STEPS = {"": 10, "_LOD1": 6, "_LOD2": 5, "_LOD3": 5}
CIRCLE_SIDES = {"": 64, "_LOD1": 32, "_LOD2": 24, "_LOD3": 16}
SCREW_INSET = 0.11

MATERIALS = {
    "Chrome": ("MESH", "Chrome", None, None),
    "PaintedMetal_Colorable": ("MESH", "PaintedMetalColorable", "PaintedMetalColorable", None),
    "Decals": ("DECAL_CUTOUT", "Decals_Atlas_A_01", "Decals_Atlas_A_02", "Decals_Atlas_A_01"),
}


def base_name(material):
    return re.sub(r"\.\d{3}$", "", material.name)


def import_vanilla(name):
    """The source's meshes as (mesh, matrix to Blender world space)."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(SOURCE, name + ".fbx"))
    bpy.context.view_layer.update()
    result = []
    for obj in set(bpy.data.objects) - before:
        if obj.type != "MESH":
            continue
        matrix = obj.matrix_world.copy()
        # The FBX pivots of the screw decals come in as an offset their vertices already include.
        matrix.translation = (0, 0, 0)
        result.append((obj.data, matrix))
    return result


def frame_shift(co, dx, dz):
    return Vector((dx if co.x > 0 else -dx, 0.0, dz if co.z > 0 else -dz))


def keep_texel_density(polygon, uv, old, new):
    """Carries the face's texture over the length it gained instead of stretching it."""
    ids = list(polygon.vertices)
    loops = list(polygon.loop_indices)
    origin = old[ids[0]]
    best = None
    for i in range(1, len(ids) - 1):
        a, b = old[ids[i]] - origin, old[ids[i + 1]] - origin
        area = a.cross(b).length
        if best is None or area > best[0]:
            best = (area, i, a, b)
    if best is None or best[0] < 1e-10:
        return
    _, i, a, b = best
    uv0 = uv[loops[0]].uv.copy()
    ua, ub = uv[loops[i]].uv - uv0, uv[loops[i + 1]].uv - uv0
    aa, ab, bb = a.dot(a), a.dot(b), b.dot(b)
    det = aa * bb - ab * ab
    for vertex, loop in zip(ids, loops):
        d = new[vertex] - old[vertex]
        da, db = d.dot(a), d.dot(b)
        s, t = (da * bb - db * ab) / det, (db * aa - da * ab) / det
        uv[loop].uv = uv[loop].uv + ua * s + ub * t


def stretch(mesh, matrix, sign):
    mesh.transform(matrix)
    old = [v.co - CENTER for v in mesh.vertices]
    half_width, half_height = sign.width / 2 - MARGIN, sign.height / 2 - MARGIN
    if sign.shape == "diamond":
        half_width = half_height = (half_width * math.sqrt(2) + CORNER_CUT) / 2
    dx, dz = half_width - HALF_WIDTH, half_height - HALF_HEIGHT
    new = [co + frame_shift(co, dx, dz) for co in old]
    uv = mesh.uv_layers[0]
    uv.name = "UVMap"
    for polygon in mesh.polygons:
        name = base_name(mesh.materials[polygon.material_index])
        if name not in (FACE_MATERIAL, "Decals"):
            keep_texel_density(polygon, uv.data, old, new)
    for vertex, co in zip(mesh.vertices, new):
        vertex.co = co
    if sign.shape == "diamond":
        mesh.transform(Matrix.Rotation(math.radians(45), 4, "Y"))


def texel_density(meshes, material):
    """Texture units per metre of the vanilla frame."""
    area = uv_area = 0.0
    for mesh in meshes:
        uv = mesh.uv_layers[0].data
        for p in mesh.polygons:
            if base_name(mesh.materials[p.material_index]) != material:
                continue
            area += p.area
            c = [uv[l].uv for l in p.loop_indices]
            uv_area += abs(sum(a.x * b.y - b.x * a.y for a, b in zip(c, c[1:] + c[:1]))) / 2
    return math.sqrt(uv_area / area)


def regular_outline(sides, half):
    """Outline of a regular polygon standing on a side, by the distance in from its edge."""
    turn = math.pi / sides

    def outline(inset):
        radius = (half - inset) / math.cos(turn)
        return [(radius * math.sin(turn * (2 * i + 1)), -radius * math.cos(turn * (2 * i + 1))) for i in range(sides)]
    return outline


def triangle_outline(sign, steps):
    def outline(inset):
        radius, points = TRIANGLE_RADIUS - inset, []
        for corner, (x, y) in enumerate(triangle_corners(sign)):
            for i in range(steps + 1):
                angle = math.radians(120 * (corner + i / steps))
                points.append((x + radius * math.sin(angle), y - radius * math.cos(angle)))
        return points
    return outline


def sweep(profile, outline, material, density, back):
    """The profile run around the outline; closed in front, and behind when back is set."""
    vertices, faces, uvs = [], [], []
    for inset, depth in profile:
        vertices += [(x, depth, z) for x, z in outline(inset)]
    edge = outline(0.0)
    sides = len(edge)
    around = [0.0]
    for i in range(sides):
        around.append(around[-1] + math.dist(edge[i], edge[(i + 1) % sides]))
    along = 0.0
    for k in range(len(profile) - 1):
        step = math.dist(profile[k], profile[k + 1])
        for i in range(sides):
            j = (i + 1) % sides
            faces.append((k * sides + i, k * sides + j, (k + 1) * sides + j, (k + 1) * sides + i))
            uvs.append([(around[u] * density, v * density) for u, v in
                        ((i, along), (i + 1, along), (i + 1, along + step), (i, along + step))])
        along += step
    caps = [[(len(profile) - 1) * sides + i for i in range(sides)]]
    if back:
        caps.append(list(reversed(range(sides))))
    for cap in caps:
        faces.append(cap)
        uvs.append([(vertices[v][0] * density, vertices[v][2] * density) for v in cap])
    mesh = bpy.data.meshes.new("sweep")
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(material)
    layer = mesh.uv_layers.new(name="UVMap")
    for polygon, corners in zip(mesh.polygons, uvs):
        for loop, corner in zip(polygon.loop_indices, corners):
            layer.data[loop].uv = corner
    mesh.polygons.foreach_set("use_smooth", [True] * len(mesh.polygons))
    # A circle's sides blend; an octagon's corners, and the frame's steps, do not.
    mesh.set_sharp_from_angle(angle=math.radians(30))
    # The bevel around a cap is flatter than that: blended with it, the whole plate shades like a dome.
    sharp = {key for polygon in list(mesh.polygons)[-len(caps):] for key in polygon.edge_keys}
    for edge in mesh.edges:
        if edge.key in sharp:
            edge.use_edge_sharp = True
    return mesh


def move_screws(mesh, sign):
    """The vanilla screws, whole, onto the diagonals or the triangle's corners; the corner brackets' bolts have no corner to go to."""
    screws = [p for p in mesh.polygons if p.center.y > 1.22]
    if len(screws) != len(mesh.polygons):
        return None
    corner = (HALF_WIDTH - 0.1118, HALF_HEIGHT - 0.1096)
    if sign.shape == "triangle":
        spots = dict(zip(((True, False), (True, True), (False, False)), triangle_corners(sign)))
        edit = bmesh.new()
        edit.from_mesh(mesh)
        spare = [f for f in edit.faces if (f.calc_center_median().x > 0, f.calc_center_median().z > 0) not in spots]
        bmesh.ops.delete(edit, geom=spare, context="FACES")
        for vertex in edit.verts:
            right, top = vertex.co.x > 0, vertex.co.z > 0
            x, z = spots[right, top]
            vertex.co.x += x - (corner[0] if right else -corner[0])
            vertex.co.z += z - (corner[1] if top else -corner[1])
        edit.to_mesh(mesh)
        edit.free()
        mesh.uv_layers[0].name = "UVMap"
        return mesh
    reach = (sign.width / 2 - MARGIN - SCREW_INSET) * math.sqrt(0.5)
    for vertex in mesh.vertices:
        for k, at in ((0, corner[0]), (2, corner[1])):
            vertex.co[k] += math.copysign(reach - at, vertex.co[k])
    mesh.uv_layers[0].name = "UVMap"
    return mesh


def round_parts(parts, suffix, sign):
    for mesh, matrix in parts:
        mesh.transform(Matrix.Translation(-CENTER) @ matrix)
    meshes = [mesh for mesh, _ in parts]
    materials = {base_name(m): m for mesh in meshes for m in mesh.materials}
    half = sign.width / 2 - MARGIN
    lod = suffix if suffix in FRAME_PROFILES else ""
    if sign.shape == "triangle":
        outline = triangle_outline(sign, ARC_STEPS[lod])
    else:
        outline = regular_outline(8 if sign.shape == "octagon" else CIRCLE_SIDES[lod], half)
    metal = "Construction" if suffix == CONSTRUCTION[0] else "PaintedMetal_Colorable"
    result = [sweep(FRAME_PROFILES[lod], outline, materials[metal], texel_density(meshes, metal), True)]
    if metal != "Construction":
        result.append(sweep(FACE_PROFILES[lod], outline, materials[FACE_MATERIAL], 1.0, False))
    for mesh in meshes:
        if {base_name(mesh.materials[p.material_index]) for p in mesh.polygons} == {"Decals"} and move_screws(mesh, sign):
            result.append(mesh)
    return [(mesh, None) for mesh in result]


def map_face(meshes, sign):
    """The sign's own texture, once over the whole plate."""
    corners = [(mesh, mesh.loops[l].vertex_index, l) for mesh in meshes for p in mesh.polygons
               if base_name(mesh.materials[p.material_index]) == FACE_MATERIAL for l in p.loop_indices]
    if not corners:
        return
    xs = [mesh.vertices[v].co.x for mesh, v, _ in corners]
    zs = [mesh.vertices[v].co.z for mesh, v, _ in corners]
    x0, x1, z0, z1 = min(xs), max(xs), min(zs), max(zs)
    for mesh, v, loop in corners:
        co = mesh.vertices[v].co
        mesh.uv_layers[0].data[loop].uv = ((co.x - x0) / (x1 - x0), (co.z - z0) / (z1 - z0))


def build(name, source, sign, suffix):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    parts = import_vanilla(source)
    if sign.shape in ("octagon", "circle", "triangle"):
        parts = round_parts(parts, suffix, sign)
    else:
        for mesh, matrix in parts:
            stretch(mesh, matrix, sign)
    map_face([mesh for mesh, _ in parts], sign)
    for mesh, _ in parts:
        mesh.transform(Matrix.Translation((0, -sign.inward, 0)))
    objects = []
    for mesh, _ in parts:
        for i, material in enumerate(mesh.materials):
            wanted = base_name(material)
            wanted = sign.material if wanted == FACE_MATERIAL else wanted
            mesh.materials[i] = bpy.data.materials.get("SE:" + wanted) or bpy.data.materials.new("SE:" + wanted)
        obj = bpy.data.objects.new(name if not objects else name + "_part", mesh)
        bpy.context.scene.collection.objects.link(obj)
        objects.append(obj)
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    if len(objects) > 1:
        bpy.ops.object.join()
    obj = objects[0]
    bpy.ops.object.material_slot_remove_unused()
    for other in list(bpy.data.objects):
        if other != obj:
            bpy.data.objects.remove(other)
    bpy.data.orphans_purge(do_recursive=True)
    for material in obj.data.materials:
        material.name = material.name[len("SE:"):]
    triangulate = obj.modifiers.new("Triangulate", "TRIANGULATE")
    triangulate.keep_custom_normals = True

    co = [v.co for v in obj.data.vertices]
    bounds = [(round(min(c[k] for c in co), 4), round(max(c[k] for c in co), 4)) for k in range(3)]
    print("BUILT", name, len(co), "vertices", bounds, [m.name for m in obj.data.materials])
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD, name + ".blend"))
    bpy.ops.export_scene.fbx(filepath=os.path.join(SOURCES, name + ".fbx"), use_selection=False, object_types={"MESH"},
                             axis_forward="-Z", axis_up="Y", apply_unit_scale=True,
                             apply_scale_options="FBX_SCALE_NONE", mesh_smooth_type="FACE", use_mesh_modifiers=True,
                             use_tspace=True)
    return [m.name for m in obj.data.materials]


def write_xml(name, materials, sign, lods):
    lines = ['<?xml version="1.0"?>', '<Model Name="Default">',
             '  <Parameter Name="RescaleFactor">0.01</Parameter>', '  <Parameter Name="Centered">false</Parameter>']

    def texture(kind, path):
        lines.append('    <Parameter Name="%s">%s</Parameter>' % (kind, path))

    for material in materials:
        lines.append('  <Material Name="%s">' % material)
        if material == sign.material:
            texture("Technique", "MESH")
            texture("ColorMetalTexture", "Textures\\DynamicSigns\\%s_cm.dds" % sign.material)
            texture("NormalGlossTexture", "Textures\\DynamicSigns\\DynamicSign_ng.dds")
        elif material == "Construction":
            texture("Technique", "MESH")
            for kind, suffix in (("ColorMetalTexture", "cm"), ("NormalGlossTexture", "ng")):
                texture(kind, "Textures\\Models\\Cubes\\Chrome_%s.dds" % suffix)
        else:
            technique, color, add, mask = MATERIALS[material]
            root = "Textures\\Models\\Cubes\\"
            texture("Technique", technique)
            texture("ColorMetalTexture", root + color + "_cm.dds")
            texture("NormalGlossTexture", root + color + "_ng.dds")
            if add:
                texture("AddMapsTexture", root + add + "_add.dds")
            if mask:
                texture("AlphamaskTexture", root + mask + "_alphamask.dds")
        lines.append('  </Material>')
    for lod, distance in lods:
        lines += ['  <LOD Distance="%d">' % distance, '    <Model>%s</Model>' % (MODEL_FOLDER + lod), '  </LOD>']
    lines.append('</Model>')
    with open(os.path.join(SOURCES, name + ".xml"), "w") as f:
        f.write("\n".join(lines) + "\n")


def wine_path(path):
    return "Z:" + path.replace("/", "\\")


def host(*args):
    subprocess.run(["wine", MWMHOST, wine_path(MWMBUILDER)] + list(args), cwd=BUILD, check=True,
                   env=dict(os.environ, WINEDEBUG="-all"))


def outline_half_width(sign, z):
    """Half the sign's width at a height above its centre."""
    half = sign.width / 2 - MARGIN
    if sign.shape == "diamond":
        return min(half, half + CORNER_CUT / math.sqrt(2) - abs(z))
    if sign.shape == "octagon":
        return min(half, half * math.sqrt(2) - abs(z))
    if sign.shape == "circle":
        return math.sqrt(max(0.0, half * half - z * z))
    if sign.shape == "triangle":
        points = triangle_outline(sign, ARC_STEPS[""])(0.0)
        return max(x0 + (x1 - x0) * (z - z0) / (z1 - z0) for (x0, z0), (x1, z1) in zip(points, points[1:])
                   if min(z0, z1) <= z <= max(z0, z1) and z0 != z1)
    return half


def write_collision(name, sign):
    h = sign.height / 2 - MARGIN
    bands = 1 if sign.shape == "rect" else 10
    boxes = os.path.join(BUILD, name + "_collision.txt")
    with open(boxes, "w") as f:
        # Block space: x right, y up, the back on the cell's front side (-z).
        for i in range(bands):
            y0, y1 = -h + 2 * h * i / bands, -h + 2 * h * (i + 1) / bands
            w = outline_half_width(sign, (y0 + y1) / 2)
            f.write("%.5f %.5f %.5f %.5f %.5f %.5f\n" % (-w, y0, sign.inward - BACK, w, y1, sign.inward - FRONT))
    host("--hkt", wine_path(os.path.join(SOURCES, name + ".hkt")), wine_path(boxes))


def main(args):
    os.makedirs(SOURCES, exist_ok=True)
    os.makedirs(OUTPUT, exist_ok=True)
    tools = "--no-mwm" not in args
    only = args[args.index("--only") + 1] if "--only" in args else None
    names = []
    for sign in SIGNS + SMALL_SIGNS:
        if only is not None and sign.key != only:
            continue
        lods = [(sign.model + suffix, distance) for suffix, _, distance in LODS[1:]]
        for suffix, source in [(s, v) for s, v, _ in LODS] + [CONSTRUCTION]:
            name = sign.model + suffix
            materials = build(name, source, sign, suffix)
            write_xml(name, materials, sign, lods if suffix == "" else [])
            if tools and suffix in ("", CONSTRUCTION[0]):
                write_collision(name, sign)
            names.append(name)
    if tools:
        for name in names:
            out = os.path.join(OUTPUT, name + ".mwm")
            if os.path.exists(out):
                os.remove(out)
            host("/s:" + wine_path(os.path.join(SOURCES, name + ".fbx")), "/o:" + wine_path(OUTPUT),
                 "/l:" + wine_path(os.path.join(BUILD, name + ".log")), "/pbrMaterial", "/f", "/g")
            if not os.path.isfile(out):
                raise SystemExit("MwmBuilder wrote no " + out)
    print("DONE", len(names), "models")


if __name__ == "__main__":
    main(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
