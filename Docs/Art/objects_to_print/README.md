# Objects to print - source models

Single-mesh test models for the 3D-printing sandbox. The active FBX assets are
`Stanford_bunny`, `Rubber_duck` and `Spot_the_cow` under
`Assets/Art/3D/Sources/Items/Objects_to_print`.

## Import conventions

Each active folder contains an editable `.blend` source next to its FBX
(`<name>.blend`). The `.blend` scenes contain the same single mesh at the same
scale/orientation. `Rubber_duck` and `Spot_the_cow` are flat-shaded; the
original `Stanford_bunny` keeps its existing smooth shading and FBX unchanged.

All FBX files follow the `Stanford_bunny.fbx` convention so the existing
prefab/rotation setup can be reused:

- one mesh object, no materials, UVs or vertex colours;
- Z-up, facing local `+X`, base at `z = 0`, centred on the XY bounding box;
- largest dimension scaled to `0.10 m` (10 cm);
- binary FBX with the same axis/unit settings as the bunny
  (`UpAxis = Z`, `FrontAxis = -Y`, `UnitScaleFactor = 100`);
- Unity import settings are copied from `stanford_bunny.fbx.meta`.

`Rubber_duck` and `Spot_the_cow` were remeshed manually in Blender to low-poly
flat-shaded meshes. They are visual game assets, not guaranteed watertight
slicer-ready meshes.

## Active models

| Directory | File | Source | Licence | Final tris | Size (m) |
| --- | --- | --- | --- | ---: | --- |
| `Stanford_bunny` | `stanford_bunny.fbx` | [Stanford 3D Scanning Repository](https://graphics.stanford.edu/data/3Dscanrep/) | Stanford scan data, free for research and educational use | 292 | 0.100 x 0.080 x 0.099 |
| `Rubber_duck` | `rubber_duck.fbx` | [Khronos glTF Sample Assets - Duck](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/Duck) | SCEA Shared Source License 1.0, (c) 2006 Sony Computer Entertainment Inc. (see `SCEA-Shared-Source-License-1.0.txt`) | 376 | 0.100 x 0.069 x 0.095 |
| `Spot_the_cow` | `spot_the_cow.fbx` | [Keenan Crane - Spot](https://www.cs.cmu.edu/~kmcrane/Projects/ModelRepository/) (`spot_triangulated.obj`) | Public domain (released by the author) | 544 | 0.100 x 0.053 x 0.099 |

## Removed FBX assets

The following models had their FBX files removed from the project. Their
editable `.blend` sources remain alongside:

- `3DBenchy` - CC0 1.0, [CreativeTools/3DBenchy](https://github.com/CreativeTools/3DBenchy)
- `Utah_teapot` - public domain / CC0, classic Utah teapot by Martin Newell
- `Stanford_dragon` - Stanford 3D Scanning Repository, free for research and
  educational use

## Runtime prefabs and catalog

`Rubber_duck` and `Spot_the_cow` now have the same runtime setup as the bunny:

- root prefabs under `Assets/Art/3D/Prefabs/ObjectsToPrint/Animal/<model>/`
  with `ObjectToPrintDataHolder`, kinematic `Rigidbody`, mesh collider and
  four footprint corners;
- five ghost prefabs per model (`placement`, `printer_bed_placement`,
  `quality`, `selling`, `printing`), each registered in the model's
  `ObjectToPrintGhostMetaSO`;
- `ObjectToPrintMetaSO` assets in each model's `SOs` folder, with generated
  128 px icons from `Tools/Asset/Prefab Icon Generator`;
- both metas added to
  `Assets/SOs/ObjectsToPrint/object_to_print_metas_list_SO.asset`;
- full independent PrusaSlicer calibration (every material, layer, speed,
  infill, supports and scale cell) merged into
  `Assets/SOs/Printing/Printers/Prusa_MK4S/Prusa_MK4S.printprofile` with
  `source: full`.
