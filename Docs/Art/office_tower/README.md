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
- The floor is **140 m above the city ground**, so the room reads as a mid-level office. Most of the city is 4–12 storeys, with a substantial 17–30 storey band and only a handful of 35–60 storey downtown towers.
- Outside: a **circular 3 km area-zoned city** centred on the office. Grouped grid districts, road grids, 1–2 storey suburb sectors and industrial pockets are assigned by area rather than by distance from the window; every block inside the disk is filled, and larger blocks contain several smaller buildings.
- There is **no ocean and no horizon backdrop**. A light but distance-graded fog starts close to the room and thickens into the 3 km city edge, with the HDR sky beyond.
- No furniture or interior infill.

The scene's default directional sun comes from the **-X** side, so the window wall faces the daylight and the city. The HDR sky's baked sun is rotated behind the office/back wall; from the room, Unity's directional light is the only visible sun and drives direct lighting and shadows.

## Asset paths

| Asset | Path |
|---|---|
| Blender generator | `Tools/Art/office_tower/build_office_tower.py` |
| Editable Blender scene | `Tools/Art/office_tower/office_tower.blend` |
| FBX source | `Assets/Art/3D/Sources/Other/OfficeTower/office_tower.fbx` |
| HDR sky (Poly Haven, CC0) | `Assets/Art/3D/Sources/Other/OfficeTower/Textures/Sky/office_sky_4k.exr` |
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
objects migrated to the new floor surface. `MainScene` keeps its gameplay
objects and gains a realtime reflection probe for the hangar; the generator
removes that probe from the office copy so it cannot compete with the baked
office probe.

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
- The **sun** stays **Realtime** with soft 60 m cascaded shadows. It is pitched
  **40°** and yawed **30°** so daylight enters the window wall and lands as a
  window-shaped patch on the floor. Its `useViewFrustumForShadowCasterCull`
  option is **disabled**, so the ceiling is not dropped from the shadow map when
  the player looks at the back wall.
- The office shell (floor, walls, ceiling, columns, frames, sills, ducts, pipes,
  housings, doors, skirting) is marked **Contribute GI** and **Reflection Probe
  Static**. The city and emissive lamp panels are also **Reflection Probe
  Static** but do not contribute GI. Glazing and all placed/spawned items are
  excluded from the bake.
- The bake command runs a scope pass first: it keeps the **21 shell objects**
  and the reflection-only city/lamp objects static, and clears static flags from
  every other object. Test prefabs, player objects and spawned items therefore
  cannot contribute to the lightmaps.
- Baked reflection probes only capture objects marked **Reflection Probe
  Static**. Without that flag the room is invisible to the probe and the
  cubemap contains only the skybox, which makes every indoor metal surface
  look like it is standing outside in the HDRI.
- The FBX importer generates lightmap UVs automatically.
- A **200-probe Light Probe Group** covers the room. A baked **Reflection Probe**
  covers the full interior (not just the middle of the room) and captures the
  lit shell, the lamp panels, the window view and the city through the glass.
- The reflection probe box is deliberately larger than the inner room and uses
  a **0.05 m blend distance**. URP blends any remaining probe weight into the
  default skybox near the box edge; a tight box made floor-level sills, window
  frames and shelves reflect the HDRI again.
- The HDR sky is a real **4096×2048 equirectangular EXR** prepared from Poly
  Haven's CC0 *Kloofendal 48d Partly Cloudy (Pure Sky)*. The skybox material
  uses **Latitude-Longitude** mapping (`_Mapping = 1`), not the 6-frames
  layout, so the panorama is seamless instead of showing cube faces. Its baked
  sun disk is rotated behind the office/back wall, so the room sees only clouds
  while the Unity directional light supplies the visible sun and shadows.
- Floor and wall materials have **specular highlights and environment
  reflections disabled**; the old round sun spot is gone. The broad bright area
  that remains is the direct sun patch through the window, with window-frame
  shadows.
- Aerial perspective is a **linear fog** from **60 m to 3200 m**. It is subtle
  close to the room and becomes dense toward the 3 km city edge.

The room-only bake produced three 2048 lightmaps, 200 probe samples and
reflection probes. On the current Linux CPU lightmapper this took about
**24 minutes**. The result lives in `Assets/Scenes/OfficeTowerScene/`.

To rebake in the editor: **Tools → Office Tower → Bake Playable Scene Lighting**.
After changing the room shell, lamp panels or city, the probe cubemaps can be
refreshed without redoing GI through **Tools → Office Tower → Bake Reflection
Probes Only**.

From the command line, the full GI bake is:

```bash
~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity \
  -batchmode -quit -projectPath "$(pwd)" \
  -executeMethod Coursework_Master_Degree.Editor.OfficeTowerSetup.BakePlayableSceneFromCommandLine
```

For a probe-only refresh:

```bash
~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity \
  -batchmode -quit -projectPath "$(pwd)" \
  -executeMethod Coursework_Master_Degree.Editor.OfficeTowerSetup.BakeReflectionProbesFromCommandLine
```

## Budget

- **269,040 triangles**, 30 meshes in the FBX.
- The city contributes about **263,000** triangles; it is merged by material,
  unlit, has no colliders and casts no shadows.
- 21 material assets total, including the sky and city road.
- Textured variant: 9 × 1K PNGs (~6 MB on disk, compressed by Unity).
- HDR sky: 4096×2048 EXR (~73 MB on disk, compressed on import).
- Baked lighting: 3 × 2048 compressed lightmaps plus probe/reflection data.
- Camera near/far clip: **0.1 / 3500 m**; the city is a 3 km-radius disk.
- URP PC asset: 60 m shadow distance, 4 cascades, 2048 main shadowmap, 1.0
  depth/normal bias, SMAA High on the player camera.
- Fog: 60 → 3200 m linear.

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

The HDR sky is a committed asset. The source is Poly Haven's CC0
[Kloofendal 48d Partly Cloudy (Pure Sky)](https://polyhaven.com/a/kloofendal_48d_partly_cloudy_puresky),
prepared as a 4K equirectangular EXR and rotated 180° so its baked sun sits
behind the office.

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
- The old round sun spot on the floor and back wall was a real-time specular
  highlight, not a ceiling leak. Floor and wall materials now disable specular
  highlights and environment reflections; the remaining high-contrast patch is
  the window-shaped direct sun and its frame shadows. The ceiling
  shadow-caster culling fix is still in place.
- Doors are static. Their leaf pivots are at the hinge edge; wiring them to
  `Door` is a follow-up.
- Dynamic objects receive baked practical light through light probes (diffuse),
  and their indirect specular comes from the room reflection probe. The baked
  probe does not include other dynamic items, and it does not produce sharp
  realtime lamp highlights. The sun remains the dynamic direct-shadow source;
  keep one or two lights realtime/mixed if a specific item needs stronger
  per-light specular.
- The hangar in `MainScene` uses a realtime reflection probe that captures once
  on awake. It sees the room, items and sky at load time; market-spawned objects
  added later are not inserted into that cubemap.
- The procedural surface shader is not lightmap-compatible; the playable scene
  uses the textured URP Lit prefab for that reason.
