# Skyscraper office sandbox location

A stylised high-rise office floor for the 3D-printing factory sandbox, set into
an area-zoned megapolis with an HDR sky.

![Unity axial view](office_tower_unity_axial.png)

## What is in the scene

- Interior footprint **40 × 16 m**, clear ceiling height **5.8 m** (5:2 ratio).
- Long window wall on the **-X** side, with:
  - **0.45 m** lower spandrel/sill.
  - Glass from **0.45 m to 4.6 m** — 79% of the wall height.
  - A **10 m** solid centre pier (25% of the 40 m window row), splitting the glazing into two 15 m runs.
  - Slim metal mullions every 1.875 m (8 panes per run), metal sill/head reveals and corner pilasters.
- **8 exposed graphite steel columns** in two rows of four, with base plates, cap plates and knee braces.
- Solid back wall on **+X** with two **1.2 × 2.4 m** timber doors and metal frames.
- Exposed ceiling services now run **wall to wall** (±19.84 m inner wall faces). Round ducts, conduits and sprinkler parts are smooth-shaded; rectangular trays, diffusers and junction boxes remain hard-edged.
- The interior sills are a **continuous 0.45 m deep ledge**, aligned with the spandrel and centre pier, with a **MeshCollider** and `ItemSurfaceDataHolder` on the **floor layer (12)**. Market items can be placed on them like on the floor or shelves.
- The floor is **140 m above the city ground**, so the room reads as a mid-level office. Most of the city is 4–12 storeys; only a handful of downtown towers reach 30–60 storeys.
- Outside: a **3 km area-zoned city** with grouped grid districts, road arterials, 1–2 storey suburb sectors and industrial pockets. Zones are assigned by area rather than by distance from the window.
- There is **no ocean and no horizon backdrop**: the city continues into a dense **2–3 km fog**, with the generated HDR sky beyond. All blocks are filled; larger blocks contain several smaller buildings rather than one oversized tower.
- No furniture or interior infill.

The scene's default directional sun comes from the **-X** side, so the window wall faces the daylight and the city. The HDR sky contains **no sun disk**; Unity's directional light is the only sun and drives direct lighting and shadows.

## Asset paths

| Asset | Path |
|---|---|
| Blender generator | `Tools/Art/office_tower/build_office_tower.py` |
| HDR sky generator | `Tools/Art/office_tower/generate_sky.py` |
| Editable Blender scene | `Tools/Art/office_tower/office_tower.blend` |
| FBX source | `Assets/Art/3D/Sources/Other/OfficeTower/office_tower.fbx` |
| HDR sky | `Assets/Art/3D/Sources/Other/OfficeTower/Textures/Sky/office_sky_2k.exr` |
| Sky material | `Assets/Art/3D/Sources/Other/OfficeTower/Materials/mat_office_sky.mat` |
| Custom office shader | `Assets/Art/3D/Sources/Other/OfficeTower/Shaders/shader_office_surface.shader` |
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
2. Or drop `office_tower_textured.prefab` into another scene at the origin.
3. Market-spawned objects are dynamic, so they use the baked **Light Probe Group**
   for diffuse interior lighting and the realtime sun for direct light and shadows.
4. The sills are ordinary placement surfaces: put an item over the sill and the
   placement detector should accept the sill collider just like the floor.

## Materials

### Textured PBR (playable scene)

`office_tower_textured.prefab` swaps the floor, walls and metal to URP Lit
materials using a generated 1K PBR set:

- `*_albedo.png` (sRGB)
- `*_normal.png` (normal map)
- `*_mask.png` (R = metallic, A = smoothness)

The textures are tileable and use box-projected UVs in metres.

### Procedural comparison

The original floor/wall/metal look uses `OfficeTower/Surface`. It is still used
for the clean preview renders, but it does **not** sample lightmaps. Do not bake
the procedural prefab into a scene and expect its floor/walls to receive the
lightmap; use the textured prefab, or add lightmap support to that shader first.

## Lighting and baking

The playable scene is a hybrid setup:

- The **10 practical point lights** (8 fixtures + 2 broad fills) are **Baked**
  with soft shadows. The prefab itself keeps them Realtime so temporary preview
  scenes still work; `OfficeTowerScene` overrides them to Baked.
- The **sun** stays **Realtime** with soft 60 m cascaded shadows. Its
  `useViewFrustumForShadowCasterCull` option is **disabled**, so the ceiling is
  not dropped from the shadow map when the player looks at the back wall.
- The office shell (floor, walls, ceiling, columns, frames, sills, ducts, pipes,
  housings, doors, skirting) is marked **Contribute GI**. The city, glazing,
  emissive lamp panels, and all placed/spawned items are excluded.
- The FBX importer generates lightmap UVs automatically.
- A **200-probe Light Probe Group** covers the room; a baked **Reflection Probe**
  covers the metal/glass.
- The HDR sky is an equirectangular 2048×1024 EXR with **no visible sun disk**. It
  supplies the skybox and ambient probe; the directional light supplies the sun
  and shadows.
- Aerial perspective is a **linear fog** from **2000 m to 3000 m**. The city and
  land continue to 3 km; there is no backdrop plane.

Baking produced three 2048 lightmaps, 200 probe samples and reflection probes.
On the current Linux CPU lightmapper this took about **29 minutes**. The result
lives in `Assets/Scenes/OfficeTowerScene/`.

To rebake in the editor: **Tools → Office Tower → Bake Playable Scene Lighting**.
From the command line:

```bash
~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity \
  -batchmode -quit -projectPath "$(pwd)" \
  -executeMethod Coursework_Master_Degree.Editor.OfficeTowerSetup.BakePlayableSceneFromCommandLine
```

## Budget

- **172,968 triangles**, 30 meshes in the FBX.
- The city contributes about **166,900** triangles; it is merged by material,
  unlit, has no colliders and casts no shadows.
- 21 material assets total, including the sky and city road.
- Textured variant: 9 × 1K PNGs (~6 MB on disk, compressed by Unity).
- HDR sky: 2048×1024 EXR (~22 MB on disk, compressed on import).
- Baked lighting: 3 × 2048 compressed lightmaps plus probe/reflection data.
- Camera near/far clip: **0.1 / 3500 m**; the city extends to ~3 km.
- URP PC asset: 60 m shadow distance, 4 cascades, 2048 main shadowmap, 1.0
  depth/normal bias, SMAA High on the player camera.
- Fog: 2000 → 3000 m linear.

## Regenerating

```bash
# 1. Generate the HDR sky
python3 Tools/Art/office_tower/generate_sky.py

# 2. Build the meshes, FBX and Blender previews
blender --background --python Tools/Art/office_tower/build_office_tower.py -- --samples 40

# 3. Regenerate the optional 1K PBR maps
python3 Tools/Art/office_tower/generate_textures.py

# 4. Rebuild the Unity prefabs, materials and playable scene
~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity \
  -batchmode -quit -projectPath "$(pwd)" \
  -executeMethod Coursework_Master_Degree.Editor.OfficeTowerSetup.RebuildPlayableFromCommandLine

# 5. Bake the new playable scene
~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity \
  -batchmode -quit -projectPath "$(pwd)" \
  -executeMethod Coursework_Master_Degree.Editor.OfficeTowerSetup.BakePlayableSceneFromCommandLine
```

In the editor, the same operations are under **Tools → Office Tower**.
Rebuilding the playable scene overwrites `OfficeTowerScene.unity` **and
invalidates the baked lightmaps/probes**, so bake again afterwards. Rebuilding
only the prefab assets (`Rebuild Asset Only`) preserves the baked scene, but
changing office shell geometry can invalidate the lightmap UVs; the safe full
sequence is rebuild then bake.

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
- `office_tower_baked_sill.png`
- `office_tower_baked_backwall.png`
- `office_tower_baked_ceiling.png`

The clean Unity previews use realtime preview lights; the baked views come from
the actual playable scene.

## Known limitations

- The megapolis is a stylised backdrop, not a traversable city: unlit materials,
  no colliders, no LODs. It is outside the realtime shadow range by design.
- There is no ocean or horizon backdrop; the city simply fades into fog and sky.
- Doors are static. Their leaf pivots are at the hinge edge; wiring them to
  `Door` is a follow-up.
- Dynamic objects receive baked practical light through light probes (diffuse),
  not realtime lamp shadows or highlight specular from every fixture. The sun
  remains the dynamic direct-shadow source. Keep one or two lights realtime/mixed
  if a specific item needs stronger specular.
- The procedural surface shader is not lightmap-compatible; the playable scene
  uses the textured URP Lit prefab for that reason.
