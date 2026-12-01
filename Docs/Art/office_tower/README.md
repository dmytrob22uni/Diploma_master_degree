# Skyscraper office sandbox location

A stylised high-rise office floor for the 3D-printing factory sandbox, set into a
procedural coastal megapolis.

![Unity axial view](office_tower_unity_axial.png)

## What is in the scene

- Interior footprint **40 × 16 m**, clear ceiling height **5.8 m** (5:2 ratio).
- Long window wall on the **-X** side, with:
  - **0.45 m** lower spandrel/sill.
  - Glass from **0.45 m to 4.6 m** — 79% of the wall height.
  - A **10 m** solid centre pier (25% of the 40 m window row), splitting the glazing into two 15 m runs.
  - Slim metal mullions every 1.875 m (8 panes per run), metal sill/head reveals and corner pilasters.
- **8 exposed graphite steel columns** in two rows of four, with base plates, cap plates and knee braces.
- Solid back wall on **+X** with two **1.2 × 2.4 m** timber doors and metal frames. The doors are closed and static; the leaf pivots are at the hinge edge so they can be wired to the existing `Door` component later.
- Exposed ceiling: steel I-beams, purlins, lateral bracing rods, two spiral ducts, red sprinkler main, dark electrical conduit, cable tray and eight suspended linear fixtures.
- The floor is **140 m above the city ground**, so the room reads as a mid-level office rather than a rooftop. The nearest district is a low/mid-rise roofscape; the middle and far bands carry skyscrapers up to roughly **365–390 m**, well above the window.
- Outside: a dense, grouped grid of American-style districts, low-rise suburbs on the far edge, a diagonal bay on the right of the window view, and a simple road network. A gradient horizon plane and linear aerial haze close the view at ~1.7 km.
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
| Playable scene | `Assets/Scenes/OfficeTowerScene.unity` |
| Lighting settings | `Assets/Settings/OfficeTowerLightingSettings.asset` |
| Baked lightmaps/probes | `Assets/Scenes/OfficeTowerScene/` |

The playable scene is a generated copy of `MainScene` with the hangar removed,
the **textured** office prefab inserted at the origin, and the existing test
objects migrated to the new floor surface. `MainScene` is not modified.

## Using it

1. Open `Assets/Scenes/OfficeTowerScene.unity` and press Play. The player spawns
   at the origin inside the office; the old test printers/racks remain around the
   centre and are lit through the baked light-probe group.
2. Or drop `office_tower_textured.prefab` into another scene at the origin. The
   prefab root is at identity; keep the imported geometry child's rotation intact.
3. New market-spawned objects are dynamic, so they use the baked **Light Probe
   Group** for diffuse interior lighting and the realtime sun for direct light
   and shadows. They are deliberately not baked into the lightmaps.

The floor is on layer **12 (`floor`)** and has an `ItemSurfaceDataHolder`
(`itemType: 50`) plus a `MeshCollider`. That is what makes player grounding and
item placement work the same way as on the hangar floor.

## Materials

### Textured PBR (playable scene)

`office_tower_textured.prefab` is the playable environment. It swaps the floor,
walls and metal to URP Lit materials using a generated 1K PBR set:

- `*_albedo.png` (sRGB)
- `*_normal.png` (normal map)
- `*_mask.png` (R = metallic, A = smoothness)

The textures are tileable and use box-projected UVs in metres. The rest of the
materials stay shared. This variant is URP Lit rather than a Shader Graph asset
so it remains bake-friendly and easy to swap.

### Procedural comparison

The original floor/wall/metal look uses `OfficeTower/Surface`. It is still used
for the clean preview renders, but it does **not** sample lightmaps: it has no
`LIGHTMAP_ON` path and uses ambient probe SH for indirect light. Do not bake the
procedural prefab into a scene and expect its floor/walls to receive the
lightmap; use the textured prefab, or add lightmap support to that shader first.

## Lighting and baking

The playable scene is a hybrid setup:

- The **10 practical point lights** (8 fixtures + 2 broad fills) are **Baked**
  with soft shadows. The prefab itself keeps them Realtime so temporary preview
  scenes and other scenes still work; `OfficeTowerScene` overrides them to Baked.
- The **sun** stays **Realtime** with soft 60 m cascaded shadows for dynamic
  objects and crisp window-frame shadows.
- The office shell (floor, walls, ceiling, columns, frames, ducts, pipes,
  housings, doors, skirting) is marked **Contribute GI**. The city, glazing,
  emissive lamp panels, and all placed/spawned items are excluded.
- The FBX importer generates lightmap UVs automatically.
- A **200-probe Light Probe Group** covers the room at 3.2 m × 4 m × 1.3 m
  spacing; a baked **Reflection Probe** covers the metal/glass.
- Aerial perspective is a **linear fog** at 150 → 3500 m with a cool haze colour;
  the office is under 40 m, so it stays clear.

Baking produced three 2048 lightmaps, 200 probe samples and two reflection
probes. On the current Linux CPU lightmapper this took about 23 minutes. The
result lives in `Assets/Scenes/OfficeTowerScene/` (`LightingData.asset`,
`Lightmap-*.exr`, `ReflectionProbe-*.exr`).

To rebake in the editor: **Tools → Office Tower → Bake Playable Scene Lighting**.
From the command line:

```bash
~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity \
  -batchmode -quit -projectPath "$(pwd)" \
  -executeMethod Coursework_Master_Degree.Editor.OfficeTowerSetup.BakePlayableSceneFromCommandLine
```

## Budget

- **68,308 triangles**, 31 meshes in the FBX.
- The city contributes about **62,300** triangles; it is merged by material,
  unlit, has no colliders and casts no shadows.
- 22 material assets total (city road + city bands + textured PBR set).
- Textured variant: 9 × 1K PNGs (~6 MB on disk, compressed by Unity).
- Baked lighting: 3 × 2048 compressed lightmaps plus probe/reflection data.
- Camera near/far clip: **0.1 / 2200 m**; the horizon backdrop is at ~1.7 km.
- URP PC asset: 60 m shadow distance, 4 cascades, 2048 main shadowmap, 1.0
  depth/normal bias, SMAA High on the player camera.

## Regenerating

```bash
# 1. Build the meshes, FBX and Blender previews
blender --background --python Tools/Art/office_tower/build_office_tower.py -- --samples 40

# 2. Regenerate the optional 1K PBR maps
python3 Tools/Art/office_tower/generate_textures.py

# 3. Rebuild the Unity prefabs, materials and playable scene
~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity \
  -batchmode -quit -projectPath "$(pwd)" \
  -executeMethod Coursework_Master_Degree.Editor.OfficeTowerSetup.RebuildPlayableFromCommandLine

# 4. Bake the new playable scene
~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity \
  -batchmode -quit -projectPath "$(pwd)" \
  -executeMethod Coursework_Master_Degree.Editor.OfficeTowerSetup.BakePlayableSceneFromCommandLine
```

In the editor, the same operations are under **Tools → Office Tower**. Rebuilding
the playable scene overwrites `OfficeTowerScene.unity` **and invalidates the baked
lightmaps/probes**, so bake again afterwards. Rebuilding only the prefab assets
(`Rebuild Asset Only`) preserves the baked scene, but changing the office shell
geometry can invalidate the lightmap UVs; the safe full sequence is rebuild then
bake.

## Previews

Blender (Cycles) previews:

- `office_tower_interior_wide.png`
- `office_tower_along_hall.png`
- `office_tower_window_city.png`
- `office_tower_ceiling.png`

Unity previews from clean temporary scenes:

- `office_tower_unity_hero.png`
- `office_tower_unity_axial.png`
- `office_tower_unity_city.png`
- `office_tower_unity_textured.png`

Baked in-scene views:

- `office_tower_baked_interior.png`
- `office_tower_baked_city.png`

The clean Unity previews use realtime preview lights; the baked views come from
the actual playable scene and include the test objects or not depending on the
camera.

## Known limitations

- The megapolis is a stylised backdrop, not a traversable city: unlit materials,
  no colliders, no LODs. It is outside the realtime shadow range by design.
- The water is a flat unlit surface with a bright bay colour; it is not a
  simulated ocean.
- Doors are static. Their leaf pivots are at the hinge edge; wiring them to
  `Door` is a follow-up (and would need a small vestibule behind the wall).
- Dynamic objects receive baked practical light through light probes (diffuse),
  not realtime lamp shadows or highlight specular from every fixture. The sun
  remains the dynamic direct-shadow source. Keep one or two lights realtime/mixed
  if a specific item needs stronger specular.
- The procedural surface shader is not lightmap-compatible; the playable scene
  uses the textured URP Lit prefab for that reason.
