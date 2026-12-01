# Skyscraper office sandbox location

A stylised, low-poly high-rise office floor for the 3D-printing factory sandbox.

![Unity axial view](office_tower_unity_axial.png)

## What is in the scene

- Interior footprint **40 × 16 m**, clear ceiling height **5.8 m** (5:2 ratio).
- Long window wall on the **-X** side, with:
  - **0.45 m** lower spandrel/sill.
  - Glass from **0.45 m to 4.6 m** — 79% of the wall height.
  - A **10 m** solid centre pier (25% of the 40 m window row), splitting the glazing into two 15 m runs.
  - Slim metal mullions every 1.875 m (8 panes per run), metal sill/head reveals and corner pilasters.
- **8 exposed graphite steel columns** in two rows of four, with base plates, cap plates and knee braces.
- Solid back wall on **+X** with two **1.2 × 2.4 m** timber doors and metal frames. The doors are closed and static; the leaf pivots are already at the hinge edge so they can be wired to the existing `Door` component later.
- Exposed ceiling: steel I-beams, purlins, lateral bracing rods, two spiral ducts, red sprinkler main, dark electrical conduit, cable tray and eight suspended linear fixtures.
- Outside: a simplified coastal megapolis with near/mid/far tower bands, rooftop plant, a water bay, low-rise sprawl and a gradient horizon backdrop. No colliders and no texture cost in the procedural variant.
- No furniture or interior infill.

The scene's default sun comes from the **-X** side, so the window wall faces the daylight and the city. If you move or rotate the prefab, rotate it around Y to keep that relationship (or adjust the scene's directional light).

## Asset paths

| Asset | Path |
|---|---|
| Blender generator | `Tools/Art/office_tower/build_office_tower.py` |
| Editable Blender scene | `Tools/Art/office_tower/office_tower.blend` |
| FBX source | `Assets/Art/3D/Sources/Other/OfficeTower/office_tower.fbx` |
| Custom shaders | `Assets/Art/3D/Sources/Other/OfficeTower/Shaders/` |
| Procedural materials | `Assets/Art/3D/Sources/Other/OfficeTower/Materials/` |
| Textured PBR 1K maps | `Assets/Art/3D/Sources/Other/OfficeTower/Textures/Textured/` |
| Procedural prefab | `Assets/Art/3D/Prefabs/Other/OfficeTower/office_tower.prefab` |
| Textured prefab | `Assets/Art/3D/Prefabs/Other/OfficeTower/office_tower_textured.prefab` |
| Playable scene copy | `Assets/Scenes/OfficeTowerScene.unity` |

The playable scene is a generated copy of `MainScene` with the hangar removed, the office prefab inserted at the origin, and the existing test objects migrated to the new floor surface. `MainScene` is not modified.

## Using it

1. Open `Assets/Scenes/OfficeTowerScene.unity` and press Play. The player spawns at the origin inside the office; the old test printers/racks remain around the centre.
2. Or drop `office_tower.prefab` into another scene at the origin. The prefab root is at identity; keep the imported geometry child's rotation intact.
3. To try the textured look, replace the `office_tower` instance with `office_tower_textured.prefab`, or assign the materials from `Materials/Textured/` to the procedural prefab.

The floor is on layer **12 (`floor`)** and has an `ItemSurfaceDataHolder` (`itemType: 50`) plus a `MeshCollider`. That is what makes player grounding and item placement work the same way as on the hangar floor.

## Materials

### Procedural (default)

Three custom URP surface shaders, driven by `OfficeTower/Surface`:

- **Floor** — mottled warm concrete, 1.2 m tile grid, subtle aggregate speckles.
- **Walls** — warm micro-cement panels with fine seams and a base darkening.
- **Metal** — graphite steel with brushed streaks and a faint Fresnel reflection so it reads without a baked reflection probe.

The floor/walls/metal materials expose colours, tile/panel sizes, seam width, smoothness and noise scale. All other surfaces (glass, ceiling, ducts, pipes, lights, city, water, backdrop) use simple URP Lit/Unlit/Gradient materials. There are **no textures** in this variant.

### Textured PBR variant

`office_tower_textured.prefab` swaps the floor, walls and metal to URP Lit materials using a generated 1K PBR set:

- `*_albedo.png` (sRGB)
- `*_normal.png` (normal map)
- `*_mask.png` (R = metallic, A = smoothness)

The textures are tileable and use box-projected UVs in metres. This is a straightforward PBR comparison to the procedural look; the rest of the materials stay shared. It is intentionally URP Lit rather than a Shader Graph asset so it can be swapped without graph maintenance. If you want the same maps inside a Shader Graph, they are ready to sample.

Open `Docs/Art/office_tower/office_tower_textures.png` for the texture contact sheet.

## Budget

- **24,578 triangles**, 30 meshes in the FBX (about 293 KB).
- 21 material assets total: 18 procedural/simple + 3 textured.
- Procedural variant: 0 textures.
- Textured variant: 9 × 1K PNGs (~6 MB on disk, compressed by Unity).
- The city contributes about 18.5k of the 24.6k triangles; it is merged by material, unlit, has no colliders and casts no shadows, and is built as five meshes rather than per-building GameObjects.
- Camera far clip should stay at **≥ 1000 m** so the bay/backdrop at ~980 m remains visible. The generated scene uses 1000.

## Regenerating

```bash
# 1. Build the meshes, FBX and Blender previews
blender --background --python Tools/Art/office_tower/build_office_tower.py -- --samples 40

# 2. Regenerate the optional 1K PBR maps
python3 Tools/Art/office_tower/generate_textures.py

# 3. Rebuild the Unity prefabs, materials and playable scene
~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity \
  -batchmode -quit -projectPath "$(pwd)" \
  -executeMethod Coursework_Master_Degree.Editor.OfficeTowerSetup.RebuildFromCommandLine
```

In the editor, the same operations are under **Tools → Office Tower → Rebuild Everything / Rebuild Asset Only / Create Playable Scene Copy**. Rebuilding the playable scene overwrites `OfficeTowerScene.unity`; keep manual scene edits in a separate scene.

## Previews

Blender (Cycles) previews:

- `office_tower_interior_wide.png`
- `office_tower_along_hall.png`
- `office_tower_window_city.png`
- `office_tower_ceiling.png`

Unity renders (generated from the real prefabs through the project URP pipeline):

- `office_tower_unity_hero.png`
- `office_tower_unity_axial.png`
- `office_tower_unity_city.png`
- `office_tower_unity_textured.png`

The Unity renders are deliberately from a clean temporary scene, so they show the environment without the game UI or the test objects.

## Known limitations

- The megapolis is a stylised backdrop, not a traversable city: unlit materials, no colliders, no LODs.
- Doors are static. Their leaf pivots are at the hinge edge; wiring them to `Door` is a follow-up (and would need a small vestibule behind the wall).
- The sun/daylight look depends on the scene lighting. The copied scene uses the project's directional light at intensity 2.5; the office prefab adds its own warm point lights.
- The textured variant intentionally does not replace glass/ceiling/pipes; it is a comparison for floor, walls and metal.
