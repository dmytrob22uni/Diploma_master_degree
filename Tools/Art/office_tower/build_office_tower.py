#!/usr/bin/env python3
"""Build the skyscraper office sandbox location.

The script is intentionally parametric: all major dimensions, structural
spacing and city density are exposed near the top. It creates:

  * Tools/Art/office_tower/office_tower.blend
  * Assets/Art/3D/Sources/Other/OfficeTower/office_tower.fbx
  * Docs/Art/office_tower/*.png previews

Run with:
  blender --background --python Tools/Art/office_tower/build_office_tower.py
"""

from __future__ import annotations

import argparse
import math
import os
import random
import sys
from dataclasses import dataclass, field
from typing import Iterable, Sequence

import bpy
import bmesh
from mathutils import Matrix, Vector

# ---------------------------------------------------------------------------
# Configuration
# ---------------------------------------------------------------------------

# Interior (metres). Long axis is Y in Blender -> Z in Unity.
WIDTH = 16.0          # X
LENGTH = 40.0         # Y
HEIGHT = 5.8          # Z

SILL = 0.45           # window sill / lower spandrel
HEAD = 4.6            # window head (79.3 % of wall height)
PIER_WIDTH = 10.0     # centre wall on window side (25 % of length)
DOOR_WIDTH = 1.2
DOOR_HEIGHT = 2.4
DOOR_Y = (-10.0, 10.0)

COLUMN_X = 4.5
COLUMN_Y = (-15.0, -5.0, 5.0, 15.0)

# Window wall is on -X. City is beyond it.  The office floor sits at Z=0,
# so a ground at -140 m puts the room roughly at mid-height of the skyline
# rather than above almost every nearby roof.
WINDOW_X = -WIDTH / 2.0
BACK_X = WIDTH / 2.0
CITY_GROUND_Z = -140.0
CITY_GROUND_TOP = CITY_GROUND_Z
CITY_MIN_X = -24.0
CITY_MAX_X = -930.0
CITY_Y = 1200.0

# Colours are authored in sRGB and converted for Blender's linear inputs.
PALETTE = {
    "floor": (0.62, 0.58, 0.52),
    "floor_accent": (0.47, 0.44, 0.39),
    "wall": (0.78, 0.76, 0.72),
    "wall_accent": (0.69, 0.67, 0.63),
    "metal": (0.22, 0.23, 0.24),
    "metal_accent": (0.13, 0.14, 0.15),
    "door_wood": (0.47, 0.32, 0.19),
    "glass": (0.62, 0.79, 0.82),
    "ceiling": (0.14, 0.145, 0.15),
    "duct": (0.54, 0.56, 0.57),
    "pipe_red": (0.52, 0.10, 0.075),
    "pipe_dark": (0.115, 0.115, 0.12),
    "light": (1.0, 0.90, 0.72),
    "city_near": (0.72, 0.70, 0.66),
    "city_mid": (0.80, 0.81, 0.80),
    "city_far": (0.88, 0.90, 0.91),
    "city_window_cool": (0.18, 0.30, 0.34),
    "city_window_warm": (0.88, 0.58, 0.30),
    "city_land": (0.055, 0.065, 0.060),
    "city_road": (0.145, 0.155, 0.165),
    "city_ocean": (0.09, 0.24, 0.30),
    "backdrop_bottom": (0.08, 0.19, 0.24),
    "backdrop_horizon": (0.82, 0.85, 0.83),
    "backdrop_top": (0.62, 0.78, 0.92),
}


def srgb_to_linear(value: float) -> float:
    if value <= 0.04045:
        return value / 12.92
    return ((value + 0.055) / 1.055) ** 2.4


def linear_rgba(rgb: Sequence[float], alpha: float = 1.0) -> tuple[float, float, float, float]:
    return (
        srgb_to_linear(rgb[0]),
        srgb_to_linear(rgb[1]),
        srgb_to_linear(rgb[2]),
        alpha,
    )


def reset_scene() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0
    scene.render.resolution_x = 1440
    scene.render.resolution_y = 810
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.film_transparent = False
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = True
    scene.cycles.device = "CPU"
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.view_settings.exposure = 0.7
    scene.render.film_transparent = False


# ---------------------------------------------------------------------------
# Materials
# ---------------------------------------------------------------------------


def make_principled(
    name: str,
    color: Sequence[float],
    metallic: float = 0.0,
    roughness: float = 0.5,
    alpha: float = 1.0,
    emission: Sequence[float] | None = None,
    emission_strength: float = 0.0,
) -> bpy.types.Material:
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.diffuse_color = linear_rgba(color, alpha)
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()

    output = nodes.new("ShaderNodeOutputMaterial")
    output.location = (320, 0)
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (0, 0)
    links.new(bsdf.outputs["BSDF"], output.inputs["Surface"])

    bsdf.inputs["Base Color"].default_value = linear_rgba(color, alpha)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if "Alpha" in bsdf.inputs:
        bsdf.inputs["Alpha"].default_value = alpha
    if alpha < 1.0:
        mat.surface_render_method = "DITHERED"
        mat.use_transparent_shadow = True
    if emission is not None:
        if "Emission Color" in bsdf.inputs:
            bsdf.inputs["Emission Color"].default_value = linear_rgba(emission)
        if "Emission Strength" in bsdf.inputs:
            bsdf.inputs["Emission Strength"].default_value = emission_strength
    return mat


def make_emission(
    name: str,
    color: Sequence[float],
    strength: float = 1.0,
) -> bpy.types.Material:
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.diffuse_color = linear_rgba(color)
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()

    output = nodes.new("ShaderNodeOutputMaterial")
    output.location = (260, 0)
    emission = nodes.new("ShaderNodeEmission")
    emission.location = (0, 0)
    emission.inputs["Color"].default_value = linear_rgba(color)
    emission.inputs["Strength"].default_value = strength
    links.new(emission.outputs["Emission"], output.inputs["Surface"])
    return mat


def make_glass(name: str) -> bpy.types.Material:
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.diffuse_color = linear_rgba(PALETTE["glass"], 0.2)
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()

    output = nodes.new("ShaderNodeOutputMaterial")
    output.location = (320, 0)
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (0, 0)
    links.new(bsdf.outputs["BSDF"], output.inputs["Surface"])
    bsdf.inputs["Base Color"].default_value = linear_rgba(PALETTE["glass"])
    bsdf.inputs["Roughness"].default_value = 0.025
    bsdf.inputs["IOR"].default_value = 1.06
    if "Transmission Weight" in bsdf.inputs:
        bsdf.inputs["Transmission Weight"].default_value = 1.0
    elif "Transmission" in bsdf.inputs:
        bsdf.inputs["Transmission"].default_value = 1.0
    return mat


def make_floor_material() -> bpy.types.Material:
    mat = bpy.data.materials.new("office_floor")
    mat.use_nodes = True
    mat.diffuse_color = linear_rgba(PALETTE["floor"])
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()

    output = nodes.new("ShaderNodeOutputMaterial")
    output.location = (520, 0)
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (220, 0)
    links.new(bsdf.outputs["BSDF"], output.inputs["Surface"])

    texcoord = nodes.new("ShaderNodeTexCoord")
    texcoord.location = (-620, 0)
    noise = nodes.new("ShaderNodeTexNoise")
    noise.location = (-420, 0)
    noise.inputs["Scale"].default_value = 0.35
    noise.inputs["Detail"].default_value = 5.0
    noise.inputs["Roughness"].default_value = 0.65
    links.new(texcoord.outputs["Object"], noise.inputs["Vector"])

    brick = nodes.new("ShaderNodeTexBrick")
    brick.location = (-140, 0)
    brick.inputs["Color1"].default_value = linear_rgba(PALETTE["floor"])
    brick.inputs["Color2"].default_value = linear_rgba(PALETTE["floor_accent"])
    brick.inputs["Mortar"].default_value = linear_rgba((0.31, 0.30, 0.28))
    brick.inputs["Scale"].default_value = 1.0
    brick.inputs["Mortar Size"].default_value = 0.012
    brick.inputs["Mortar Smooth"].default_value = 0.2
    brick.inputs["Bias"].default_value = 0.0
    brick.inputs["Brick Width"].default_value = 1.2
    brick.inputs["Row Height"].default_value = 1.2
    brick.offset = 0.0
    links.new(texcoord.outputs["Object"], brick.inputs["Vector"])
    links.new(brick.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.38
    bsdf.inputs["Metallic"].default_value = 0.0
    return mat


def make_wall_material() -> bpy.types.Material:
    mat = bpy.data.materials.new("office_wall")
    mat.use_nodes = True
    mat.diffuse_color = linear_rgba(PALETTE["wall"])
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()

    output = nodes.new("ShaderNodeOutputMaterial")
    output.location = (520, 0)
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (220, 0)
    links.new(bsdf.outputs["BSDF"], output.inputs["Surface"])

    texcoord = nodes.new("ShaderNodeTexCoord")
    texcoord.location = (-620, 0)
    noise = nodes.new("ShaderNodeTexNoise")
    noise.location = (-420, 0)
    noise.inputs["Scale"].default_value = 0.6
    noise.inputs["Detail"].default_value = 3.0
    noise.inputs["Roughness"].default_value = 0.55
    links.new(texcoord.outputs["Object"], noise.inputs["Vector"])

    ramp = nodes.new("ShaderNodeValToRGB")
    ramp.location = (-140, 0)
    ramp.color_ramp.elements[0].position = 0.15
    ramp.color_ramp.elements[0].color = linear_rgba(PALETTE["wall_accent"])
    ramp.color_ramp.elements[1].position = 0.85
    ramp.color_ramp.elements[1].color = linear_rgba(PALETTE["wall"])
    links.new(noise.outputs["Fac"], ramp.inputs["Fac"])
    links.new(ramp.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.62
    return mat


def make_metal_material() -> bpy.types.Material:
    mat = bpy.data.materials.new("office_metal")
    mat.use_nodes = True
    mat.diffuse_color = linear_rgba(PALETTE["metal"])
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()

    output = nodes.new("ShaderNodeOutputMaterial")
    output.location = (520, 0)
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (220, 0)
    links.new(bsdf.outputs["BSDF"], output.inputs["Surface"])

    texcoord = nodes.new("ShaderNodeTexCoord")
    texcoord.location = (-620, 0)
    noise = nodes.new("ShaderNodeTexNoise")
    noise.location = (-420, 0)
    noise.inputs["Scale"].default_value = 3.0
    noise.inputs["Detail"].default_value = 2.0
    noise.inputs["Roughness"].default_value = 0.4
    links.new(texcoord.outputs["Object"], noise.inputs["Vector"])

    ramp = nodes.new("ShaderNodeValToRGB")
    ramp.location = (-140, 0)
    ramp.color_ramp.elements[0].position = 0.2
    ramp.color_ramp.elements[0].color = linear_rgba(PALETTE["metal_accent"])
    ramp.color_ramp.elements[1].position = 0.8
    ramp.color_ramp.elements[1].color = linear_rgba(PALETTE["metal"])
    links.new(noise.outputs["Fac"], ramp.inputs["Fac"])
    links.new(ramp.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Metallic"].default_value = 1.0
    bsdf.inputs["Roughness"].default_value = 0.27
    return mat


def make_backdrop_material() -> bpy.types.Material:
    mat = bpy.data.materials.new("city_backdrop")
    mat.use_nodes = True
    mat.diffuse_color = linear_rgba(PALETTE["backdrop_horizon"])
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()

    output = nodes.new("ShaderNodeOutputMaterial")
    output.location = (520, 0)
    emission = nodes.new("ShaderNodeEmission")
    emission.location = (220, 0)
    emission.inputs["Strength"].default_value = 1.0
    links.new(emission.outputs["Emission"], output.inputs["Surface"])

    texcoord = nodes.new("ShaderNodeTexCoord")
    texcoord.location = (-620, 0)
    sep = nodes.new("ShaderNodeSeparateXYZ")
    sep.location = (-420, 0)
    links.new(texcoord.outputs["Generated"], sep.inputs["Vector"])

    ramp = nodes.new("ShaderNodeValToRGB")
    ramp.location = (-140, 0)
    ramp.color_ramp.interpolation = "EASE"
    els = ramp.color_ramp.elements
    els[0].position = 0.0
    els[0].color = linear_rgba(PALETTE["backdrop_bottom"])
    els[1].position = 0.18
    els[1].color = linear_rgba(PALETTE["backdrop_horizon"])
    mid = ramp.color_ramp.elements.new(0.55)
    mid.color = linear_rgba(PALETTE["backdrop_top"])
    top = ramp.color_ramp.elements.new(1.0)
    top.color = linear_rgba(PALETTE["backdrop_top"])
    links.new(sep.outputs["Z"], ramp.inputs["Fac"])
    links.new(ramp.outputs["Color"], emission.inputs["Color"])
    return mat


# ---------------------------------------------------------------------------
# Geometry helpers
# ---------------------------------------------------------------------------


def link_object(obj: bpy.types.Object, collection: bpy.types.Collection, parent: bpy.types.Object | None):
    collection.objects.link(obj)
    if parent is not None:
        obj.parent = parent
    return obj


def add_empty(
    name: str,
    collection: bpy.types.Collection,
    parent: bpy.types.Object | None = None,
    location: Sequence[float] = (0, 0, 0),
) -> bpy.types.Object:
    obj = bpy.data.objects.new(name, None)
    obj.empty_display_type = "PLAIN_AXES"
    obj.empty_display_size = 0.4
    obj.location = location
    link_object(obj, collection, parent)
    return obj


def assign_box_uv(mesh: bpy.types.Mesh, scale: float = 1.0) -> None:
    """Planar UVs in metres, chosen per face by its dominant normal."""
    if not mesh.uv_layers:
        mesh.uv_layers.new(name="UVMap")
    uv = mesh.uv_layers[0].data
    for poly in mesh.polygons:
        n = poly.normal
        ax = max(range(3), key=lambda i: abs(n[i]))
        for li in poly.loop_indices:
            co = mesh.vertices[mesh.loops[li].vertex_index].co
            if ax == 0:
                u, v = co.y, co.z
            elif ax == 1:
                u, v = co.x, co.z
            else:
                u, v = co.x, co.y
            uv[li].uv = (u * scale, v * scale)


def mesh_object(
    name: str,
    verts: Sequence[Sequence[float]],
    faces: Sequence[Sequence[int]],
    material: bpy.types.Material,
    collection: bpy.types.Collection,
    parent: bpy.types.Object | None,
    uv: bool = True,
    uv_scale: float = 1.0,
) -> bpy.types.Object:
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([tuple(v) for v in verts], [], [tuple(f) for f in faces])
    mesh.update()
    if uv:
        assign_box_uv(mesh, uv_scale)
    for poly in mesh.polygons:
        poly.use_smooth = False
    mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    link_object(obj, collection, parent)
    return obj


def box_verts(center: Sequence[float], size: Sequence[float]) -> list[tuple[float, float, float]]:
    cx, cy, cz = center
    sx, sy, sz = (s * 0.5 for s in size)
    return [
        (cx - sx, cy - sy, cz - sz),
        (cx + sx, cy - sy, cz - sz),
        (cx + sx, cy + sy, cz - sz),
        (cx - sx, cy + sy, cz - sz),
        (cx - sx, cy - sy, cz + sz),
        (cx + sx, cy - sy, cz + sz),
        (cx + sx, cy + sy, cz + sz),
        (cx - sx, cy + sy, cz + sz),
    ]


BOX_FACES = (
    (0, 3, 2, 1),
    (4, 5, 6, 7),
    (0, 1, 5, 4),
    (1, 2, 6, 5),
    (2, 3, 7, 6),
    (3, 0, 4, 7),
)


def add_box(
    name: str,
    center: Sequence[float],
    size: Sequence[float],
    material: bpy.types.Material,
    collection: bpy.types.Collection,
    parent: bpy.types.Object | None,
    uv: bool = True,
    uv_scale: float = 1.0,
) -> bpy.types.Object:
    return mesh_object(
        name,
        box_verts(center, size),
        BOX_FACES,
        material,
        collection,
        parent,
        uv=uv,
        uv_scale=uv_scale,
    )


def cylinder_between(
    name: str,
    p1: Sequence[float],
    p2: Sequence[float],
    radius: float,
    material: bpy.types.Material,
    collection: bpy.types.Collection,
    parent: bpy.types.Object | None,
    segments: int = 12,
) -> bpy.types.Object:
    a = Vector(p1)
    b = Vector(p2)
    direction = b - a
    length = direction.length
    if length < 1e-6:
        raise ValueError("cylinder_between called with zero length")
    mid = (a + b) * 0.5
    verts = []
    faces = []
    for i in range(segments):
        angle = 2.0 * math.pi * i / segments
        x = math.cos(angle) * radius
        y = math.sin(angle) * radius
        verts.append((x, y, -length * 0.5))
        verts.append((x, y, length * 0.5))
    for i in range(segments):
        n = (i + 1) % segments
        i0 = i * 2
        i1 = i * 2 + 1
        n0 = n * 2
        n1 = n * 2 + 1
        faces.append((i0, n0, n1, i1))
    faces.append(tuple(i * 2 for i in reversed(range(segments))))
    faces.append(tuple(i * 2 + 1 for i in range(segments)))

    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    if not mesh.uv_layers:
        mesh.uv_layers.new(name="UVMap")
    uv = mesh.uv_layers[0].data
    for poly in mesh.polygons:
        for li in poly.loop_indices:
            vi = mesh.loops[li].vertex_index
            ring = vi // 2
            side = vi % 2
            uv[li].uv = (ring / segments * 3.0, side * length)
    for poly in mesh.polygons:
        poly.use_smooth = False
    mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    link_object(obj, collection, parent)

    rotation = direction.to_track_quat("Z", "Y").to_euler()
    obj.location = mid
    obj.rotation_euler = rotation
    return obj


def add_i_beam_along_x(
    name: str,
    y: float,
    z_bottom: float,
    length_x: float,
    depth: float,
    flange_width: float,
    flange_thickness: float,
    web_thickness: float,
    material: bpy.types.Material,
    collection: bpy.types.Collection,
    parent: bpy.types.Object | None,
    x_center: float = 0.0,
) -> list[bpy.types.Object]:
    z_top = z_bottom + depth
    parts = [
        add_box(
            name + "_bottom_flange",
            (x_center, y, z_bottom + flange_thickness * 0.5),
            (length_x, flange_width, flange_thickness),
            material, collection, parent,
        ),
        add_box(
            name + "_top_flange",
            (x_center, y, z_top - flange_thickness * 0.5),
            (length_x, flange_width, flange_thickness),
            material, collection, parent,
        ),
        add_box(
            name + "_web",
            (x_center, y, z_bottom + depth * 0.5),
            (length_x, web_thickness, depth - flange_thickness * 2.0),
            material, collection, parent,
        ),
    ]
    return parts


def add_i_column(
    name: str,
    x: float,
    y: float,
    z_bottom: float,
    height: float,
    material: bpy.types.Material,
    collection: bpy.types.Collection,
    parent: bpy.types.Object | None,
    depth: float = 0.30,
    width: float = 0.30,
    flange: float = 0.028,
    web: float = 0.018,
) -> list[bpy.types.Object]:
    z_top = z_bottom + height
    parts = [
        add_box(
            name + "_flange_in",
            (x, y + depth * 0.5 - flange * 0.5, z_bottom + height * 0.5),
            (width, flange, height),
            material, collection, parent,
        ),
        add_box(
            name + "_flange_out",
            (x, y - depth * 0.5 + flange * 0.5, z_bottom + height * 0.5),
            (width, flange, height),
            material, collection, parent,
        ),
        add_box(
            name + "_web",
            (x, y, z_bottom + height * 0.5),
            (web, depth - flange * 2.0, height),
            material, collection, parent,
        ),
    ]
    return parts


def join_objects(objects: Sequence[bpy.types.Object], name: str, active: bpy.types.Object | None = None) -> bpy.types.Object:
    if not objects:
        raise ValueError(f"join_objects called empty for {name}")
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        obj.select_set(True)
    if active is None:
        active = objects[0]
    bpy.context.view_layer.objects.active = active
    bpy.ops.object.join()
    active.name = name
    active.data.name = name
    return active


def join_and_parent(
    objects: Sequence[bpy.types.Object],
    name: str,
    parent: bpy.types.Object,
) -> bpy.types.Object:
    obj = join_objects(objects, name)
    obj.parent = parent
    return obj


# ---------------------------------------------------------------------------
# Interior construction
# ---------------------------------------------------------------------------


@dataclass
class OfficeMaterials:
    floor: bpy.types.Material
    wall: bpy.types.Material
    metal: bpy.types.Material
    door_wood: bpy.types.Material
    glass: bpy.types.Material
    ceiling: bpy.types.Material
    duct: bpy.types.Material
    pipe_red: bpy.types.Material
    pipe_dark: bpy.types.Material
    light: bpy.types.Material
    city_near: bpy.types.Material
    city_mid: bpy.types.Material
    city_far: bpy.types.Material
    city_window_cool: bpy.types.Material
    city_window_warm: bpy.types.Material
    city_land: bpy.types.Material
    city_road: bpy.types.Material
    city_ocean: bpy.types.Material
    backdrop: bpy.types.Material


def build_materials() -> OfficeMaterials:
    return OfficeMaterials(
        floor=make_floor_material(),
        wall=make_wall_material(),
        metal=make_metal_material(),
        door_wood=make_principled("office_door_wood", PALETTE["door_wood"], roughness=0.52),
        glass=make_glass("office_glass"),
        ceiling=make_principled("office_ceiling", PALETTE["ceiling"], roughness=0.75),
        duct=make_principled("office_duct", PALETTE["duct"], metallic=0.75, roughness=0.34),
        pipe_red=make_principled("office_pipe_red", PALETTE["pipe_red"], roughness=0.42),
        pipe_dark=make_principled("office_pipe_dark", PALETTE["pipe_dark"], roughness=0.45),
        light=make_emission("office_light", PALETTE["light"], strength=6.0),
        city_near=make_emission("city_wall_near", PALETTE["city_near"], strength=1.0),
        city_mid=make_emission("city_wall_mid", PALETTE["city_mid"], strength=1.0),
        city_far=make_emission("city_wall_far", PALETTE["city_far"], strength=1.0),
        city_window_cool=make_emission("city_window_cool", PALETTE["city_window_cool"], strength=1.25),
        city_window_warm=make_emission("city_window_warm", PALETTE["city_window_warm"], strength=1.35),
        city_land=make_principled("city_land", PALETTE["city_land"], roughness=1.0),
        city_road=make_emission("city_road", PALETTE["city_road"], strength=1.0),
        city_ocean=make_principled("city_ocean", PALETTE["city_ocean"], roughness=0.18, metallic=0.0),
        backdrop=make_backdrop_material(),
    )


def build_floor(root: bpy.types.Object, collection: bpy.types.Collection, mats: OfficeMaterials) -> None:
    add_box(
        "office_floor",
        (0, 0, -0.075),
        (WIDTH, LENGTH, 0.15),
        mats.floor,
        collection,
        root,
    )


def add_wall_segment(
    name: str,
    center: Sequence[float],
    size: Sequence[float],
    mats: OfficeMaterials,
    collection: bpy.types.Collection,
    parent: bpy.types.Object,
) -> bpy.types.Object:
    return add_box(name, center, size, mats.wall, collection, parent)


def build_walls(root: bpy.types.Object, collection: bpy.types.Collection, mats: OfficeMaterials) -> dict[str, bpy.types.Object]:
    wall_parts: list[bpy.types.Object] = []

    # Back wall (x = +8) with two door openings.
    wall_t = 0.32
    door_left = DOOR_Y[0] - DOOR_WIDTH * 0.5  # -10.6
    door_right = DOOR_Y[0] + DOOR_WIDTH * 0.5  # -9.4
    door_left_2 = DOOR_Y[1] - DOOR_WIDTH * 0.5
    door_right_2 = DOOR_Y[1] + DOOR_WIDTH * 0.5
    z_mid = HEIGHT * 0.5
    segments = [
        (-LENGTH * 0.5, door_left),
        (door_right, door_left_2),
        (door_right_2, LENGTH * 0.5),
    ]
    for i, (a, b) in enumerate(segments):
        wall_parts.append(add_wall_segment(
            f"office_wall_back_{i}",
            (BACK_X, (a + b) * 0.5, z_mid),
            (wall_t, b - a, HEIGHT),
            mats, collection, root,
        ))
    # Lintels over the door openings.
    for i, y in enumerate(DOOR_Y):
        wall_parts.append(add_wall_segment(
            f"office_wall_back_lintel_{i}",
            (BACK_X, y, (DOOR_HEIGHT + HEIGHT) * 0.5),
            (wall_t, DOOR_WIDTH, HEIGHT - DOOR_HEIGHT),
            mats, collection, root,
        ))

    # Short walls.
    for sign in (-1, 1):
        y = sign * LENGTH * 0.5
        wall_parts.append(add_wall_segment(
            f"office_wall_short_{'south' if sign < 0 else 'north'}",
            (0, y, z_mid),
            (WIDTH, wall_t, HEIGHT),
            mats, collection, root,
        ))

    # Central solid wall on the window side.
    wall_parts.append(add_wall_segment(
        "office_pier_center",
        (WINDOW_X, 0, z_mid),
        (0.42, PIER_WIDTH, HEIGHT),
        mats, collection, root,
    ))

    # Baseboard on the solid walls (thin dark strip).
    trim_t = 0.035
    for i, (a, b) in enumerate(segments):
        if b - a > 0.05:
            add_box(
                f"office_skirting_back_{i}",
                (BACK_X - wall_t * 0.5 - trim_t * 0.5, (a + b) * 0.5, 0.045),
                (trim_t, b - a, 0.09),
                mats.metal, collection, root, uv=False,
            )
    for sign in (-1, 1):
        add_box(
            f"office_skirting_short_{'south' if sign < 0 else 'north'}",
            (0, sign * (LENGTH * 0.5 - wall_t * 0.5 - trim_t * 0.5), 0.045),
            (WIDTH - 0.2, trim_t, 0.09),
            mats.metal, collection, root, uv=False,
        )
    add_box(
        "office_skirting_pier",
        (WINDOW_X + 0.42 * 0.5 + trim_t * 0.5, 0, 0.045),
        (trim_t, PIER_WIDTH, 0.09),
        mats.metal, collection, root, uv=False,
    )

    joined = join_and_parent(wall_parts, "office_walls", root)
    return {"walls": joined}


def build_windows(root: bpy.types.Object, collection: bpy.types.Collection, mats: OfficeMaterials) -> dict[str, bpy.types.Object]:
    frame_parts: list[bpy.types.Object] = []
    glass_parts: list[bpy.types.Object] = []

    starts_ends = [
        (-LENGTH * 0.5, -PIER_WIDTH * 0.5),
        (PIER_WIDTH * 0.5, LENGTH * 0.5),
    ]
    frame_depth = 0.30
    mullion_w = 0.075
    for run_i, (y0, y1) in enumerate(starts_ends):
        run_len = y1 - y0
        mid_y = (y0 + y1) * 0.5

        # Sill / spandrel below the glass.
        frame_parts.append(add_box(
            f"office_window_spandrel_{run_i}",
            (WINDOW_X, mid_y, SILL * 0.5),
            (0.38, run_len, SILL),
            mats.metal, collection, root,
        ))
        # Header above the glass.
        frame_parts.append(add_box(
            f"office_window_header_{run_i}",
            (WINDOW_X, mid_y, (HEAD + HEIGHT) * 0.5),
            (0.40, run_len, HEIGHT - HEAD),
            mats.metal, collection, root,
        ))
        # Interior and exterior sill ledges.
        frame_parts.append(add_box(
            f"office_window_sill_in_{run_i}",
            (WINDOW_X + 0.38 * 0.5 + 0.07, mid_y, SILL + 0.04),
            (0.14, run_len, 0.08),
            mats.metal, collection, root,
        ))
        frame_parts.append(add_box(
            f"office_window_sill_out_{run_i}",
            (WINDOW_X - 0.40, mid_y, SILL - 0.02),
            (0.24, run_len, 0.12),
            mats.metal, collection, root,
        ))
        # Glass: a single thin volume per run.
        glass_parts.append(add_box(
            f"office_glazing_{run_i}",
            (WINDOW_X - 0.02, mid_y, (SILL + HEAD) * 0.5),
            (0.025, run_len, HEAD - SILL),
            mats.glass, collection, root, uv=False,
        ))
        # Vertical mullions. 8 panes per 15 m run.
        panes = 8
        for i in range(panes + 1):
            y = y0 + run_len * i / panes
            # The end mullions sit against the pier / short wall; make them
            # slightly heavier.
            is_end = i in (0, panes)
            w = 0.14 if is_end else mullion_w
            frame_parts.append(add_box(
                f"office_mullion_{run_i}_{i}",
                (WINDOW_X + 0.01, y, (SILL + HEAD) * 0.5),
                (0.16, w, HEAD - SILL),
                mats.metal, collection, root,
            ))
        # Horizontal frame lines at sill and head.
        for z, h in ((SILL, 0.09), (HEAD, 0.10)):
            frame_parts.append(add_box(
                f"office_window_frame_{run_i}_{'sill' if z == SILL else 'head'}",
                (WINDOW_X + 0.03, mid_y, z),
                (0.20, run_len, h),
                mats.metal, collection, root,
            ))

    # Slim metal reveals across the big central pier.
    for y in (-2.5, 0.0, 2.5):
        frame_parts.append(add_box(
            f"office_pier_reveal_{y:+.1f}",
            (WINDOW_X + 0.42 * 0.5 + 0.018, y, HEIGHT * 0.5),
            (0.036, 0.035, HEIGHT - 0.02),
            mats.metal, collection, root,
        ))
    frame_parts.append(add_box(
        "office_pier_reveal_horizontal",
        (WINDOW_X + 0.42 * 0.5 + 0.018, 0, 2.92),
        (0.036, PIER_WIDTH - 0.04, 0.035),
        mats.metal, collection, root,
    ))

    # Heavy metal pilasters on the edges of the central pier.
    for y in (-PIER_WIDTH * 0.5, PIER_WIDTH * 0.5):
        frame_parts.append(add_box(
            f"office_pier_pilaster_{'south' if y < 0 else 'north'}",
            (WINDOW_X + 0.05, y, HEIGHT * 0.5),
            (0.55, 0.18, HEIGHT),
            mats.metal, collection, root,
        ))
    # Corner pilasters at the short walls.
    for y in (-LENGTH * 0.5, LENGTH * 0.5):
        frame_parts.append(add_box(
            f"office_corner_pilaster_{'south' if y < 0 else 'north'}",
            (WINDOW_X + 0.04, y, HEIGHT * 0.5),
            (0.48, 0.16, HEIGHT),
            mats.metal, collection, root,
        ))

    frames = join_and_parent(frame_parts, "office_window_frames", root)
    glass = join_and_parent(glass_parts, "office_glazing", root)
    return {"frames": frames, "glass": glass}


def build_doors(root: bpy.types.Object, collection: bpy.types.Collection, mats: OfficeMaterials) -> list[bpy.types.Object]:
    frame_parts: list[bpy.types.Object] = []
    leaf_objects: list[bpy.types.Object] = []
    wall_t = 0.32

    for i, y in enumerate(DOOR_Y):
        # Frame jambs, header and threshold.
        for side in (-1, 1):
            frame_parts.append(add_box(
                f"office_door_frame_{i}_{'left' if side < 0 else 'right'}",
                (BACK_X - wall_t * 0.5 - 0.02, y + side * (DOOR_WIDTH * 0.5 + 0.035), DOOR_HEIGHT * 0.5),
                (0.10, 0.07, DOOR_HEIGHT),
                mats.metal, collection, root,
            ))
        frame_parts.append(add_box(
            f"office_door_frame_{i}_head",
            (BACK_X - wall_t * 0.5 - 0.02, y, DOOR_HEIGHT + 0.035),
            (0.10, DOOR_WIDTH + 0.14, 0.07),
            mats.metal, collection, root,
        ))
        frame_parts.append(add_box(
            f"office_door_threshold_{i}",
            (BACK_X - wall_t * 0.5 - 0.02, y, 0.012),
            (0.12, DOOR_WIDTH + 0.14, 0.024),
            mats.metal, collection, root,
        ))

        # Door leaf. It is built in world space, then its origin is moved to
        # the hinge so it can be animated later without geometry edits.
        hinge_y = y + (DOOR_WIDTH * 0.5 if i == 0 else -DOOR_WIDTH * 0.5)
        leaf_x = BACK_X - wall_t * 0.5 - 0.075
        leaf_w = DOOR_WIDTH - 0.04
        leaf_h = DOOR_HEIGHT - 0.06
        leaf_parts: list[bpy.types.Object] = []
        leaf_parts.append(add_box(
            f"office_door_leaf_{i}",
            (leaf_x, y, leaf_h * 0.5 + 0.03),
            (0.055, leaf_w, leaf_h),
            mats.door_wood, collection, root,
        ))
        # Vertical frosted glass slit.
        slit_w = 0.14
        slit_h = 1.85
        slit_center_y = y + (0.20 if i == 0 else -0.20)
        leaf_parts.append(add_box(
            f"office_door_leaf_glass_{i}",
            (leaf_x - 0.035, slit_center_y, 1.18),
            (0.012, slit_w, slit_h),
            mats.glass, collection, root, uv=False,
        ))
        # Lever handle on the room side.
        handle_y = y + (0.42 if i == 0 else -0.42)
        leaf_parts.append(add_box(
            f"office_door_handle_base_{i}",
            (leaf_x - 0.07, handle_y, 1.05),
            (0.035, 0.05, 0.10),
            mats.metal, collection, root, uv=False,
        ))
        leaf_parts.append(add_box(
            f"office_door_handle_{i}",
            (leaf_x - 0.11, handle_y, 1.05),
            (0.05, 0.20, 0.025),
            mats.metal, collection, root, uv=False,
        ))
        leaf = join_objects(leaf_parts, f"office_door_leaf_{i}")
        leaf.parent = root
        # Move the origin to the hinge edge.
        bpy.context.view_layer.objects.active = leaf
        bpy.ops.object.select_all(action="DESELECT")
        leaf.select_set(True)
        bpy.context.scene.cursor.location = (leaf_x, hinge_y, 0.0)
        bpy.ops.object.origin_set(type="ORIGIN_CURSOR")
        leaf.name = f"office_door_leaf_{i}"
        leaf.data.name = leaf.name
        leaf_objects.append(leaf)

    frames = join_and_parent(frame_parts, "office_door_frames", root)
    return [frames, *leaf_objects]


def build_columns(root: bpy.types.Object, collection: bpy.types.Collection, mats: OfficeMaterials) -> bpy.types.Object:
    parts: list[bpy.types.Object] = []
    z_top = 5.20
    for iy, y in enumerate(COLUMN_Y):
        for ix, x in enumerate((-COLUMN_X, COLUMN_X)):
            name = f"office_column_{ix}_{iy}"
            parts.extend(add_i_column(name, x, y, 0.0, z_top, mats.metal, collection, root))
            # Base plate + bolts.
            parts.append(add_box(
                name + "_base",
                (x, y, 0.018),
                (0.52, 0.52, 0.036),
                mats.metal, collection, root,
            ))
            for bx in (-0.19, 0.19):
                for by in (-0.19, 0.19):
                    parts.append(cylinder_between(
                        name + f"_bolt_{bx}_{by}",
                        (x + bx, y + by, 0.036),
                        (x + bx, y + by, 0.058),
                        0.018, mats.metal, collection, root, segments=6,
                    ))
            # Top cap.
            parts.append(add_box(
                name + "_cap",
                (x, y, z_top - 0.018),
                (0.40, 0.40, 0.036),
                mats.metal, collection, root,
            ))
            # Knee brace toward the centre of the room.
            sx = 1.0 if x < 0 else -1.0
            brace_w = 0.72
            x0 = x
            x1 = x + sx * brace_w
            z0 = z_top
            z1 = z_top + 0.34
            verts = [
                (x0, y - 0.022, z0), (x1, y - 0.022, z0), (x0, y - 0.022, z1),
                (x0, y + 0.022, z0), (x1, y + 0.022, z0), (x0, y + 0.022, z1),
            ]
            faces = [(0, 1, 2), (3, 5, 4), (0, 3, 4, 1), (1, 4, 5, 2), (2, 5, 3, 0)]
            parts.append(mesh_object(
                name + "_haunch", verts, faces, mats.metal, collection, root,
            ))
    return join_and_parent(parts, "office_columns", root)


def build_ceiling(root: bpy.types.Object, collection: bpy.types.Collection, mats: OfficeMaterials) -> dict[str, bpy.types.Object]:
    deck = add_box(
        "office_ceiling_deck",
        (0, 0, HEIGHT + 0.075),
        (WIDTH, LENGTH, 0.15),
        mats.ceiling, collection, root,
    )
    metal_parts: list[bpy.types.Object] = []

    # Primary frames at the column lines.
    for y in COLUMN_Y:
        metal_parts.extend(add_i_beam_along_x(
            f"office_primary_beam_{y:+.0f}",
            y, 5.20, WIDTH, 0.36, 0.20, 0.030, 0.020,
            mats.metal, collection, root,
        ))
    # Secondary beams.
    for y in (-10.0, 0.0, 10.0):
        metal_parts.extend(add_i_beam_along_x(
            f"office_secondary_beam_{y:+.0f}",
            y, 5.32, WIDTH, 0.24, 0.14, 0.024, 0.016,
            mats.metal, collection, root,
        ))
    # Purlins along the length.
    for x in (-6.0, -2.0, 2.0, 6.0):
        metal_parts.append(add_box(
            f"office_purlin_{x:+.0f}",
            (x, 0, 5.68),
            (0.12, LENGTH, 0.12),
            mats.metal, collection, root,
        ))
    # Lateral bracing rods between the window-side and back-side column lines.
    for x_pair in ((-7.45, -COLUMN_X), (COLUMN_X, 7.45)):
        for y0, y1 in ((-15.0, -5.0), (-5.0, 5.0), (5.0, 15.0)):
            for flip in (False, True):
                a = (x_pair[0], y0 if not flip else y1, 5.42)
                b = (x_pair[1], y1 if not flip else y0, 5.42)
                metal_parts.append(cylinder_between(
                    f"office_brace_{x_pair[0]}_{y0}_{flip}", a, b,
                    0.017, mats.metal, collection, root, segments=6,
                ))

    beams = join_and_parent(metal_parts, "office_ceiling_structure", root)
    return {"deck": deck, "structure": beams}


def build_services(root: bpy.types.Object, collection: bpy.types.Collection, mats: OfficeMaterials) -> dict[str, bpy.types.Object]:
    duct_parts: list[bpy.types.Object] = []
    red_parts: list[bpy.types.Object] = []
    dark_parts: list[bpy.types.Object] = []
    tray_parts: list[bpy.types.Object] = []
    light_housings: list[bpy.types.Object] = []
    light_panels: list[bpy.types.Object] = []

    duct_x = (-3.2, 3.2)
    for i, x in enumerate(duct_x):
        y0, y1 = -19.15, 19.15
        duct_parts.append(cylinder_between(
            f"office_duct_{i}", (x, y0, 4.94), (x, y1, 4.94),
            0.225, mats.duct, collection, root, segments=16,
        ))
        # Spiral seam bands.
        for j in range(-6, 7):
            y = j * 3.0
            if y0 < y < y1:
                duct_parts.append(cylinder_between(
                    f"office_duct_band_{i}_{j}", (x, y - 0.02, 4.94), (x, y + 0.02, 4.94),
                    0.237, mats.duct, collection, root, segments=16,
                ))
        # Diffuser drops.
        for j, y in enumerate((-12.0, 0.0, 12.0)):
            duct_parts.append(cylinder_between(
                f"office_duct_drop_{i}_{j}", (x, y, 4.94), (x, y, 4.60),
                0.11, mats.duct, collection, root, segments=10,
            ))
            duct_parts.append(add_box(
                f"office_duct_diffuser_{i}_{j}",
                (x, y, 4.575),
                (0.42, 0.32, 0.05),
                mats.duct, collection, root,
            ))
        # Hangers.
        for y in (-16.0, -8.0, 0.0, 8.0, 16.0):
            for side in (-0.18, 0.18):
                duct_parts.append(cylinder_between(
                    f"office_duct_hanger_{i}_{y}_{side}",
                    (x + side, y, 4.94), (x + side, y, 5.72),
                    0.012, mats.pipe_dark, collection, root, segments=5,
                ))

    # Red sprinkler main.
    red_parts.append(cylinder_between(
        "office_sprinkler_main", (5.7, -19.2, 5.06), (5.7, 19.2, 5.06),
        0.038, mats.pipe_red, collection, root, segments=10,
    ))
    for y in (-18.0, -13.5, -9.0, -4.5, 0.0, 4.5, 9.0, 13.5, 18.0):
        red_parts.append(cylinder_between(
            f"office_sprinkler_drop_{y}", (5.7, y, 5.06), (5.7, y, 4.86),
            0.017, mats.pipe_red, collection, root, segments=6,
        ))
        red_parts.append(cylinder_between(
            f"office_sprinkler_head_{y}", (5.7, y, 4.86), (5.7, y, 4.82),
            0.035, mats.pipe_red, collection, root, segments=8,
        ))

    # Dark electrical conduit.
    dark_parts.append(cylinder_between(
        "office_conduit", (6.6, -19.2, 5.03), (6.6, 19.2, 5.03),
        0.026, mats.pipe_dark, collection, root, segments=8,
    ))
    for y in (-14.0, -4.0, 6.0, 16.0):
        dark_parts.append(add_box(
            f"office_junction_box_{y}",
            (6.6, y, 5.03),
            (0.14, 0.18, 0.10),
            mats.metal, collection, root,
        ))

    # Cable tray near the window side.
    tx = -6.35
    tray_parts.append(add_box(
        "office_cable_tray_bottom", (tx, 0, 4.95), (0.38, 38.4, 0.025),
        mats.metal, collection, root,
    ))
    for sx in (-0.18, 0.18):
        tray_parts.append(add_box(
            f"office_cable_tray_side_{sx}", (tx + sx, 0, 5.01),
            (0.025, 38.4, 0.12), mats.metal, collection, root,
        ))
    for i, sx in enumerate((-0.09, 0.02, 0.11)):
        dark_parts.append(cylinder_between(
            f"office_tray_cable_{i}", (tx + sx, -18.8, 4.985), (tx + sx, 18.8, 4.985),
            0.012, mats.pipe_dark, collection, root, segments=5,
        ))
    for y in (-14.0, 0.0, 14.0):
        tray_parts.append(cylinder_between(
            f"office_tray_hanger_{y}", (tx, y, 5.10), (tx, y, 5.72),
            0.012, mats.metal, collection, root, segments=5,
        ))

    # Linear light fixtures: 2 rows x 4.
    for ix, x in enumerate((-1.65, 1.65)):
        for iy, y in enumerate((-12.0, -4.0, 4.0, 12.0)):
            light_housings.append(add_box(
                f"office_light_housing_{ix}_{iy}",
                (x, y, 4.68),
                (1.40, 0.14, 0.075),
                mats.metal, collection, root,
            ))
            light_panels.append(add_box(
                f"office_light_panel_{ix}_{iy}",
                (x, y, 4.636),
                (1.28, 0.10, 0.012),
                mats.light, collection, root, uv=False,
            ))
            for side in (-0.58, 0.58):
                light_housings.append(cylinder_between(
                    f"office_light_rod_{ix}_{iy}_{side}",
                    (x + side, y, 4.72), (x + side, y, 5.20),
                    0.011, mats.metal, collection, root, segments=5,
                ))

    ducts = join_and_parent(duct_parts, "office_ducts", root)
    red = join_and_parent(red_parts, "office_pipes_red", root)
    dark = join_and_parent(dark_parts, "office_pipes_dark", root)
    tray = join_and_parent(tray_parts, "office_cable_tray", root)
    housings = join_and_parent(light_housings, "office_light_housings", root)
    panels = join_and_parent(light_panels, "office_lights", root)
    return {
        "ducts": ducts, "pipes_red": red, "pipes_dark": dark,
        "cable_tray": tray, "light_housings": housings, "lights": panels,
    }


# ---------------------------------------------------------------------------
# Exterior city
# ---------------------------------------------------------------------------


class MeshAccumulator:
    def __init__(self):
        self.verts: list[tuple[float, float, float]] = []
        self.faces: list[tuple[int, ...]] = []

    def add_box(self, center: Sequence[float], size: Sequence[float]) -> None:
        base = len(self.verts)
        self.verts.extend(box_verts(center, size))
        for f in BOX_FACES:
            self.faces.append(tuple(base + i for i in f))

    def add_quad(self, verts: Sequence[Sequence[float]]) -> None:
        base = len(self.verts)
        self.verts.extend(tuple(v) for v in verts)
        self.faces.append((base, base + 1, base + 2, base + 3))

    def object(self, name: str, mat: bpy.types.Material, collection: bpy.types.Collection, parent: bpy.types.Object) -> bpy.types.Object:
        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata(self.verts, [], self.faces)
        mesh.update()
        for poly in mesh.polygons:
            poly.use_smooth = False
        mesh.materials.append(mat)
        obj = bpy.data.objects.new(name, mesh)
        link_object(obj, collection, parent)
        return obj


@dataclass
class TowerSpec:
    x: float
    y: float
    width: float
    depth: float
    height: float
    bands: int
    tone: str
    seed: int = 0


def add_tower(acc: dict[str, MeshAccumulator], spec: TowerSpec, ground_z: float) -> None:
    rng = random.Random(spec.seed)
    tone = spec.tone
    wall_acc = acc[tone]
    top = ground_z + spec.height

    # Bottom / top solid bands and alternating window bands.  The band
    # target is deliberately much smaller than the old 15-20 m "stripes":
    # these read as floors at a distance instead of coloured barcode bands.
    bottom_h = max(3.0, spec.height * 0.075)
    top_h = max(2.5, spec.height * 0.045)
    gap = 1.15
    target_window = {
        "city_wall_near": 4.0,
        "city_wall_mid": 5.2,
        "city_wall_far": 7.0,
    }[tone]
    # Taller downtown towers need more floor bands to keep the window
    # rhythm readable from the 140 m-high office window.
    max_bands = {"city_wall_near": 46, "city_wall_mid": 34, "city_wall_far": 20}[tone]
    n = int(round((spec.height - bottom_h - top_h + gap) / (target_window + gap)))
    n = max(1, min(max_bands, n))
    spec.bands = n
    window_h = max(1.2, (spec.height - bottom_h - top_h - gap * (n - 1)) / n)

    z = ground_z
    wall_acc.add_box((spec.x, spec.y, z + bottom_h * 0.5), (spec.width, spec.depth, bottom_h))
    z += bottom_h
    for band in range(spec.bands):
        warm = (band + spec.seed) % 7 == 0
        window_key = "city_window_warm" if warm else "city_window_cool"
        w = max(2.0, spec.width - 0.18)
        d = max(2.0, spec.depth - 0.18)
        acc[window_key].add_box((spec.x, spec.y, z + window_h * 0.5), (w, d, window_h))
        z += window_h
        if band < spec.bands - 1:
            wall_acc.add_box((spec.x, spec.y, z + gap * 0.5), (spec.width, spec.depth, gap))
            z += gap
    if z < top:
        wall_acc.add_box((spec.x, spec.y, (z + top) * 0.5), (spec.width, spec.depth, top - z))

    # Rooftop equipment for some buildings.
    if spec.height > 35 and rng.random() < 0.7:
        pw = spec.width * rng.uniform(0.25, 0.45)
        pd = spec.depth * rng.uniform(0.25, 0.45)
        ph = rng.uniform(1.5, 4.0)
        ox = spec.x + rng.uniform(-0.2, 0.2) * (spec.width - pw)
        oy = spec.y + rng.uniform(-0.2, 0.2) * (spec.depth - pd)
        wall_acc.add_box((ox, oy, top + ph * 0.5), (pw, pd, ph))
    if spec.height > 70 and rng.random() < 0.55:
        ah = rng.uniform(5.0, 14.0)
        wall_acc.add_box((spec.x, spec.y, top + ah * 0.5), (0.18, 0.18, ah))


@dataclass
class District:
    x0: float
    x1: float
    y0: float
    y1: float
    block_w: float
    block_d: float
    street: float
    kind: str
    seed: int


# Block sizes are intentionally grouped: neighbouring districts often repeat
# one of these footprints, then the grid changes to a wider/deeper parcel.
BLOCK_GROUPS = {
    "near": [
        (58.0, 58.0, 12.0),
        (68.0, 68.0, 14.0),
        (78.0, 78.0, 14.0),
        (64.0, 94.0, 14.0),
        (94.0, 64.0, 14.0),
        (84.0, 84.0, 15.0),
    ],
    "mid": [
        (76.0, 76.0, 16.0),
        (92.0, 92.0, 18.0),
        (72.0, 116.0, 16.0),
        (116.0, 72.0, 16.0),
        (104.0, 104.0, 18.0),
    ],
    "far": [
        (84.0, 84.0, 18.0),
        (104.0, 104.0, 20.0),
        (88.0, 132.0, 18.0),
        (132.0, 88.0, 18.0),
        (96.0, 96.0, 18.0),
    ],
    "suburb": [
        (58.0, 58.0, 12.0),
        (70.0, 70.0, 14.0),
        (64.0, 86.0, 12.0),
        (86.0, 64.0, 12.0),
        (78.0, 78.0, 14.0),
    ],
}

DEPTH_BANDS = (
    (CITY_MIN_X, -170.0, "near", 12.0),
    (-170.0, -370.0, "mid", 16.0),
    (-370.0, -620.0, "far", 18.0),
    (-620.0, CITY_MAX_X, "suburb", 12.0),
)


def rotated_rect(cx: float, cy: float, width: float, depth: float, angle_deg: float) -> list[tuple[float, float]]:
    angle = math.radians(angle_deg)
    ca, sa = math.cos(angle), math.sin(angle)
    hw, hd = width * 0.5, depth * 0.5
    local = [(-hw, -hd), (hw, -hd), (hw, hd), (-hw, hd)]
    return [(cx + x * ca - y * sa, cy + x * sa + y * ca) for x, y in local]


def point_in_polygon(x: float, y: float, poly: Sequence[tuple[float, float]]) -> bool:
    inside = False
    j = len(poly) - 1
    for i in range(len(poly)):
        xi, yi = poly[i]
        xj, yj = poly[j]
        if ((yi > y) != (yj > y)) and (x < (xj - xi) * (y - yi) / (yj - yi) + xi):
            inside = not inside
        j = i
    return inside


def expand_polygon(poly: Sequence[tuple[float, float]], margin: float) -> list[tuple[float, float]]:
    cx = sum(p[0] for p in poly) / len(poly)
    cy = sum(p[1] for p in poly) / len(poly)
    out = []
    for x, y in poly:
        dx, dy = x - cx, y - cy
        length = max(1e-6, math.hypot(dx, dy))
        out.append((x + dx / length * margin, y + dy / length * margin))
    return out


def build_city(root: bpy.types.Object, collection: bpy.types.Collection, mats: OfficeMaterials) -> dict[str, bpy.types.Object]:
    rng = random.Random(20261202)
    acc = {
        "city_wall_near": MeshAccumulator(),
        "city_wall_mid": MeshAccumulator(),
        "city_wall_far": MeshAccumulator(),
        "city_window_cool": MeshAccumulator(),
        "city_window_warm": MeshAccumulator(),
    }
    road_acc = MeshAccumulator()

    # A diagonal bay on the right side of the window view.  It is deliberately
    # not perpendicular to the facade and starts beyond the dense near/mid
    # districts, so it reads as an arm of the sea rather than a fountain.
    bay = rotated_rect(-1050.0, 500.0, 700.0, 250.0, -22.0)
    bay_keepout = expand_polygon(bay, 14.0)

    def in_bay(x: float, y: float, margin_poly: Sequence[tuple[float, float]] = bay_keepout) -> bool:
        return point_in_polygon(x, y, margin_poly)

    def in_bay_view_corridor(x: float, y: float) -> bool:
        # A diagonal sightline from the office window to the bay.  Keeping it
        # free of towers makes the water readable from the room while the
        # districts still close around it on both sides.
        if x < -700.0:
            return False
        target_y = -0.48 * x   # the bay is on the right of the window view
        half_width = max(85.0, 0.24 * (-x))
        return abs(y - target_y) < half_width

    districts: list[District] = []
    for band_index, (x0, x1, kind, band_street) in enumerate(DEPTH_BANDS):
        y = -CITY_Y
        segment = 0
        while y < CITY_Y - 1.0:
            width = (180.0, 220.0, 260.0, 300.0, 340.0)[(segment + band_index * 2) % 5]
            if y + width > CITY_Y:
                width = CITY_Y - y
            if width < 80.0:
                break
            groups = BLOCK_GROUPS[kind]
            block_w, block_d, street = groups[(segment // 2 + band_index) % len(groups)]
            x_lo, x_hi = min(x0, x1), max(x0, x1)
            districts.append(District(
                x_lo, x_hi, y, y + width,
                block_w=max(block_w, 40.0), block_d=max(block_d, 40.0),
                street=max(street, band_street * 0.75),
                kind=kind, seed=band_index * 10000 + segment,
            ))
            y += width
            segment += 1

    def cell_layout(d: District) -> tuple[int, int, float, float, float]:
        margin = d.street * 0.5
        usable_w = max(20.0, (d.y1 - d.y0) - 2.0 * margin)
        usable_d = max(20.0, (d.x1 - d.x0) - 2.0 * margin)
        nx = max(1, int(round((usable_w + d.street) / (d.block_w + d.street))))
        nz = max(1, int(round((usable_d + d.street) / (d.block_d + d.street))))
        bw = max(18.0, (usable_w - (nx - 1) * d.street) / nx)
        bd = max(18.0, (usable_d - (nz - 1) * d.street) / nz)
        return nx, nz, bw, bd, margin

    def add_roads(d: District) -> None:
        nx, nz, bw, bd, margin = cell_layout(d)
        for i in range(nx + 1):
            yy = d.y0 + margin + i * (bw + d.street) - d.street * 0.5
            if yy < d.y0 - 1.0 or yy > d.y1 + 1.0:
                continue
            if not in_bay((d.x0 + d.x1) * 0.5, yy):
                road_acc.add_box(
                    ((d.x0 + d.x1) * 0.5, yy, CITY_GROUND_TOP + 0.07),
                    (d.x1 - d.x0 + 1.0, d.street, 0.10),
                )
        for j in range(nz + 1):
            xx = d.x0 + margin + j * (bd + d.street) - d.street * 0.5
            if xx < d.x0 - 1.0 or xx > d.x1 + 1.0:
                continue
            if not in_bay(xx, (d.y0 + d.y1) * 0.5):
                road_acc.add_box(
                    (xx, (d.y0 + d.y1) * 0.5, CITY_GROUND_TOP + 0.07),
                    (d.street, d.y1 - d.y0 + 1.0, 0.10),
                )

    def urban_height(kind: str, cx: float, cy: float) -> float:
        if kind == "near":
            # The office floor is 140 m above the street.  The nearest band is
            # a low/mid-rise roofscape, so the player looks over it; only a few
            # side towers break the 140 m line.
            height = rng.uniform(28.0, 122.0)
            if abs(cy) > 130.0 and rng.random() < 0.09:
                height = rng.uniform(145.0, 215.0)
        elif kind == "mid":
            height = rng.uniform(48.0, 185.0)
            # Supertalls stay in the deeper half of the mid-band, not in the
            # first row of towers looking straight out of the window.
            if cx < -300.0 and abs(cy) > 140.0 and rng.random() < 0.13:
                height = rng.uniform(235.0, 365.0)
        else:
            height = rng.uniform(40.0, 175.0)
            if cx < -500.0 and rng.random() < 0.11:
                height = rng.uniform(210.0, 330.0)
        # Keep the immediate centre-of-view skyline layered instead of putting
        # a single supertall wall in front of the window.
        if abs(cy) < 105.0 and cx > -260.0 and height > 200.0:
            height = rng.uniform(120.0, 200.0)
        return height

    def add_urban_block(cx: float, cy: float, bw: float, bd: float, kind: str) -> None:
        if rng.random() < 0.07:
            return
        # bw is the lot extent along Y; bd is the extent along X.
        tower_x = bd * rng.uniform(0.52, 0.78)
        tower_y = bw * rng.uniform(0.52, 0.78)
        tone = "city_wall_near" if cx > -210.0 else ("city_wall_mid" if cx > -470.0 else "city_wall_far")
        height = urban_height(kind, cx, cy)

        # A low, wider base gives blocks the mass of a real downtown parcel.
        base_h = rng.uniform(5.0, 13.0)
        acc[tone].add_box((cx, cy, CITY_GROUND_TOP + base_h * 0.5), (bd * 0.90, bw * 0.90, base_h))
        ox = rng.uniform(-0.18, 0.18) * max(1.0, bd - tower_x)
        oy = rng.uniform(-0.18, 0.18) * max(1.0, bw - tower_y)
        add_tower(acc, TowerSpec(cx + ox, cy + oy, tower_x, tower_y, height, 0, tone, rng.randrange(1_000_000)), CITY_GROUND_TOP)

        # A smaller annex on some wide parcels keeps the roofscape varied.
        if bw > 80.0 and bd > 80.0 and rng.random() < 0.30:
            aw = bd * rng.uniform(0.20, 0.34)
            ad = bw * rng.uniform(0.20, 0.34)
            ah = rng.uniform(18.0, 58.0)
            ax = cx + rng.choice((-1.0, 1.0)) * (bd * 0.30)
            ay = cy + rng.choice((-1.0, 1.0)) * (bw * 0.30)
            acc[tone].add_box((ax, ay, CITY_GROUND_TOP + ah * 0.5), (aw, ad, ah))

    def add_suburb_block(cx: float, cy: float, bw: float, bd: float) -> None:
        if rng.random() < 0.10:
            return
        count = rng.randint(1, 3)
        for _ in range(count):
            house_x = bd * rng.uniform(0.22, 0.42)
            house_y = bw * rng.uniform(0.22, 0.42)
            height = rng.uniform(6.0, 22.0)
            ox = rng.uniform(-0.30, 0.30) * max(1.0, bd - house_x)
            oy = rng.uniform(-0.30, 0.30) * max(1.0, bw - house_y)
            acc["city_wall_far"].add_box(
                (cx + ox, cy + oy, CITY_GROUND_TOP + height * 0.5),
                (house_x, house_y, height),
            )

    for district in districts:
        add_roads(district)
        nx, nz, bw, bd, margin = cell_layout(district)
        for i in range(nx):
            for j in range(nz):
                cx = district.x0 + margin + j * (bd + district.street) + bd * 0.5
                cy = district.y0 + margin + i * (bw + district.street) + bw * 0.5
                if in_bay(cx, cy) or in_bay_view_corridor(cx, cy):
                    continue
                if district.kind == "suburb":
                    add_suburb_block(cx, cy, bw, bd)
                else:
                    add_urban_block(cx, cy, bw, bd, district.kind)

    # Wide arterials break the grid into readable districts and continue the
    # road network into the far suburbs.
    for xx in (-150.0, -330.0, -560.0, -760.0):
        if not in_bay(xx, -470.0):
            road_acc.add_box((xx, 0.0, CITY_GROUND_TOP + 0.065), (26.0, 2380.0, 0.10))
    for yy in (0.0, -360.0, 360.0, -760.0, 760.0):
        if in_bay(-475.0, yy):
            continue
        road_acc.add_box((-475.0, yy, CITY_GROUND_TOP + 0.065), (900.0, 24.0, 0.10))

    # A far bank of towers beyond the bay reinforces the megapolis and gives
    # the water a lit skyline on its far shore.
    for i in range(20):
        y = -1250.0 + i * 130.0
        x = -1500.0 + rng.uniform(-20.0, 20.0)
        if in_bay(x, y):
            continue
        height = rng.uniform(90.0, 300.0)
        if rng.random() < 0.12:
            height = rng.uniform(300.0, 390.0)
        add_tower(
            acc,
            TowerSpec(x, y, rng.uniform(20.0, 38.0), rng.uniform(20.0, 38.0),
                      height, 0, "city_wall_far", 700 + i),
            CITY_GROUND_TOP,
        )

    objects = {}
    material_for = {
        "city_wall_near": mats.city_near,
        "city_wall_mid": mats.city_mid,
        "city_wall_far": mats.city_far,
        "city_window_cool": mats.city_window_cool,
        "city_window_warm": mats.city_window_warm,
    }
    for key, a in acc.items():
        objects[key] = a.object(key, material_for[key], collection, root)
    objects["city_roads"] = road_acc.object("city_roads", mats.city_road, collection, root)

    # Land and water.  The land extends under every district and under the
    # office; the water is a single flat, rotated quad above it.
    land = add_box(
        "city_land",
        (-830.0, 0.0, CITY_GROUND_Z - 0.6),
        (1650.0, 2500.0, 1.2),
        mats.city_land, collection, root, uv=False,
    )
    ocean_acc = MeshAccumulator()
    ocean_acc.add_quad([(x, y, CITY_GROUND_TOP + 0.12) for x, y in bay])
    ocean = ocean_acc.object("city_ocean", mats.city_ocean, collection, root)

    # Distant gradient backdrop.  It is far enough behind the last tower
    # bank to read as atmospheric horizon rather than a city wall.
    bd = MeshAccumulator()
    bd.add_quad([
        (-1700.0, -2200.0, -260.0),
        (-1700.0, 2200.0, -260.0),
        (-1700.0, 2200.0, 460.0),
        (-1700.0, -2200.0, 460.0),
    ])
    backdrop = bd.object("city_backdrop", mats.backdrop, collection, root)

    objects.update({"land": land, "ocean": ocean, "backdrop": backdrop})
    return objects


# ---------------------------------------------------------------------------
# Preview scene
# ---------------------------------------------------------------------------


def look_at(obj: bpy.types.Object, target: Sequence[float]) -> None:
    direction = Vector(target) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def add_camera(name: str, location: Sequence[float], target: Sequence[float], lens: float = 24.0) -> bpy.types.Object:
    cam_data = bpy.data.cameras.new(name)
    cam_data.lens = lens
    cam_data.sensor_width = 36.0
    cam_data.clip_start = 0.05
    cam_data.clip_end = 2200.0
    cam = bpy.data.objects.new(name, cam_data)
    bpy.context.scene.collection.objects.link(cam)
    cam.location = location
    look_at(cam, target)
    return cam


def add_area_light(name: str, location: Sequence[float], target: Sequence[float], size: float, power: float, color: Sequence[float]) -> bpy.types.Object:
    data = bpy.data.lights.new(name, "AREA")
    data.energy = power
    data.shape = "SQUARE"
    data.size = size
    data.color = (srgb_to_linear(color[0]), srgb_to_linear(color[1]), srgb_to_linear(color[2]))
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = location
    look_at(obj, target)
    return obj


def setup_preview(mats: OfficeMaterials) -> dict[str, bpy.types.Object]:
    scene = bpy.context.scene
    scene.world = bpy.data.worlds.new("OfficeWorld")
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.30, 0.42, 0.55, 1.0)
        bg.inputs["Strength"].default_value = 0.60

    # Sun direction matches the project's default directional light:
    # rays travel +X, +Y, -Z in Blender (so light comes from -X, -Y, above).
    sun_data = bpy.data.lights.new("Sun", "SUN")
    sun_data.energy = 4.5
    sun_data.angle = math.radians(0.8)
    sun_data.color = (1.0, 0.96, 0.88)
    sun = bpy.data.objects.new("Sun", sun_data)
    bpy.context.scene.collection.objects.link(sun)
    sun_vec = Vector((-0.413, -0.492, 0.766)).normalized()
    sun.rotation_euler = sun_vec.to_track_quat("Z", "Y").to_euler()

    # Big cool window fill, outside the glass. Hide the emitter from camera.
    wf = add_area_light(
        "WindowFill", (-12.5, 0.0, 3.4), (-4.0, 0.0, 2.8),
        10.0, 2200.0, (0.74, 0.86, 1.0),
    )
    wf.visible_camera = False
    # Narrow visible sun "wall" of light through the glass.
    wf2 = add_area_light(
        "WindowFillLow", (-10.0, 0.0, 1.3), (-4.0, 0.0, 1.2),
        7.0, 800.0, (0.80, 0.90, 1.0),
    )
    wf2.visible_camera = False
    # Warm practical fills below the ceiling structure.
    for i, (x, y) in enumerate(((-3.2, -11.0), (3.2, -4.0), (-3.2, 4.0), (3.2, 11.0))):
        pl = bpy.data.lights.new(f"HallFill{i}", "POINT")
        pl.energy = 420.0
        pl.shadow_soft_size = 1.6
        pl.color = (1.0, 0.78, 0.54)
        po = bpy.data.objects.new(f"HallFill{i}", pl)
        bpy.context.scene.collection.objects.link(po)
        po.location = (x, y, 4.35)
        po.visible_camera = False

    cameras = {
        "interior_wide": add_camera(
            "cam_interior_wide", (-3.2, -18.7, 1.72), (-3.2, 18.7, 2.55), 24.0,
        ),
        "window_city": add_camera(
            "cam_window_city", (-3.0, -12.4, 1.72), (-700.0, 0.0, -1.0), 27.0,
        ),
        "along_hall": add_camera(
            "cam_along_hall", (0.0, -19.0, 1.72), (0.0, 19.0, 2.5), 24.0,
        ),
        "ceiling": add_camera(
            "cam_ceiling", (4.2, 11.5, 1.72), (-5.0, -3.0, 5.25), 27.0,
        ),
    }
    return cameras


# ---------------------------------------------------------------------------
# Export / render
# ---------------------------------------------------------------------------


def select_export_objects(root: bpy.types.Object) -> None:
    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    for obj in root.children_recursive:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = root


def export_fbx(root: bpy.types.Object, path: str) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    select_export_objects(root)
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={"EMPTY", "MESH"},
        axis_forward="-Z",
        axis_up="Y",
        apply_scale_options="FBX_SCALE_ALL",
        use_mesh_modifiers=True,
        mesh_smooth_type="OFF",
        bake_anim=False,
        add_leaf_bones=False,
        path_mode="AUTO",
    )


def render_previews(cameras: dict[str, bpy.types.Object], outdir: str, samples: int, quick: bool) -> None:
    os.makedirs(outdir, exist_ok=True)
    scene = bpy.context.scene
    if quick:
        scene.render.engine = "BLENDER_WORKBENCH"
        scene.display.shading.light = "STUDIO"
        scene.display.shading.color_type = "MATERIAL"
        scene.display.shading.show_shadows = True
        scene.display.shading.show_cavity = True
    else:
        scene.render.engine = "CYCLES"
        scene.cycles.samples = samples
        scene.cycles.use_denoising = True
        scene.cycles.device = "CPU"
    for key, cam in cameras.items():
        scene.camera = cam
        scene.render.filepath = os.path.join(outdir, f"office_tower_{key}.png")
        print(f"[office_tower] rendering {key} -> {scene.render.filepath}")
        bpy.ops.render.render(write_still=True)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--outdir", default="Assets/Art/3D/Sources/Other/OfficeTower")
    parser.add_argument("--blenddir", default="Tools/Art/office_tower")
    parser.add_argument("--previewdir", default="Docs/Art/office_tower")
    parser.add_argument("--samples", type=int, default=48)
    parser.add_argument("--quick", action="store_true")
    parser.add_argument("--no-render", action="store_true")
    parser.add_argument("--only", default="", help="comma-separated preview view keys")
    argv = sys.argv
    if "--" in argv:
        argv = argv[argv.index("--") + 1:]
    else:
        argv = []
    args = parser.parse_args(argv)

    reset_scene()
    mats = build_materials()
    collection = bpy.context.scene.collection
    root = add_empty("office_tower", collection)
    interior = add_empty("interior", collection, root)
    ceiling = add_empty("ceiling_services", collection, root)
    doors = add_empty("doors", collection, root)
    exterior = add_empty("exterior_city", collection, root)

    # Build in a sensible order.
    build_floor(interior, collection, mats)
    build_walls(interior, collection, mats)
    build_windows(interior, collection, mats)
    build_doors(doors, collection, mats)
    build_columns(interior, collection, mats)
    build_ceiling(ceiling, collection, mats)
    build_services(ceiling, collection, mats)
    build_city(exterior, collection, mats)

    # Hide city from shadow maps in Cycles previews; it is a backdrop and
    # should not block the sun entering the office.
    for obj in exterior.children_recursive:
        obj.visible_shadow = False
    for obj in bpy.data.objects:
        if obj.type == "MESH" and obj.name.startswith("office_glazing"):
            obj.visible_shadow = False

    os.makedirs(args.outdir, exist_ok=True)
    os.makedirs(args.blenddir, exist_ok=True)
    blend_path = os.path.join(args.blenddir, "office_tower.blend")
    fbx_path = os.path.join(args.outdir, "office_tower.fbx")

    export_fbx(root, fbx_path)
    print(f"[office_tower] exported {fbx_path}")

    cameras = setup_preview(mats)
    bpy.context.scene.camera = cameras["interior_wide"]
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(blend_path))
    print(f"[office_tower] saved {blend_path}")

    if not args.no_render:
        if args.only:
            keys = [k.strip() for k in args.only.split(",") if k.strip()]
            cameras = {k: cameras[k] for k in keys}
        render_previews(cameras, args.previewdir, args.samples, args.quick)

    # Print a small report that can be kept in the terminal.
    verts = sum(len(o.data.vertices) for o in bpy.data.objects if o.type == "MESH")
    tris = 0
    for o in bpy.data.objects:
        if o.type == "MESH":
            o.data.calc_loop_triangles()
            tris += len(o.data.loop_triangles)
    print(f"[office_tower] meshes={sum(1 for o in bpy.data.objects if o.type == 'MESH')} verts={verts} tris={tris}")


if __name__ == "__main__":
    main()
