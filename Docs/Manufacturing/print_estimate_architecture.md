# Print estimate architecture

- **Status:** Accepted; implemented
- **Date:** 2026-11-28
- **Audience:** humans and coding agents working on printing, the device
  console, print jobs, wear or printable content
- **Decision record:** [ADR 0001](../Architecture/0001-baked-print-estimates.md)

This document is the implementation-level source of truth for how print time
and filament estimates are produced, stored and consumed.

## Quick facts for agents

- PrusaSlicer is **authoring-time only**. The game never runs it.
- Every estimate is a matrix cell: measured by PrusaSlicer or derived from
  a full reference object (default: the Stanford bunny) for new objects.
- Matrix axes: printer, object, material, layer, speed, infill, supports,
  scale samples.
- Material is **categorical**. Do not interpolate between materials and do not
  apply a runtime material time multiplier.
- Speed presets are **three complete PrusaSlicer print profiles**, not
  runtime speed multipliers. Console `SPEED` selects the profile; console
  `SIM SPEED` is a separate time multiplier.
- Scale is the only continuous axis; runtime uses log-log interpolation
  between baked scale samples.
- Every cell stores `seconds`, `filamentMeters` and `toolpathMeters`.
  `toolpathMeters / seconds` is the baked average print-space head speed used
  by the visual path.
- The console job estimate adds preheat, cooling and the real-time park move
  around the baked print phase, then applies SIM SPEED to the simulated
  phases. The baked `seconds` value itself stays print-only for wear/economy.
- `ObjectToPrintMetaSO` must not contain print calibration fields.
- One generated `PrinterPrintProfileSO` exists per printer model. The printer
  prefab references it through `PrinterPrintProfileHolder`.
- The Stanford bunny full matrix is the default reference surface. New
  objects use **calibrated mode**: a few anchors are measured, the rest is
  derived from a chosen fully baked base object, and the result is merged
  into the existing printer profile.
- If a spool, material or matrix cell is missing, show `—` and a warning.
  Never fall back to invented coefficients.
- The editor tool scans/exports/launches/imports. It must not contain slicing
  logic.
- The external CLI is the source of truth and must remain runnable without
  the editor window.
- Generated `.printprofile` data is read-only. Never hand-edit it; change the
  bake config or PrusaSlicer profiles and re-bake.

## Goals

- Give the console exact-ish time and filament numbers for every combination
  the player can choose.
- Account for printer hardware, material and object geometry without exposing
  hidden slicer settings to players.
- Keep runtime fast and deterministic.
- Keep content authoring data-driven: adding an object, printer or material
  should not require new gameplay code.
- Make the preview, validation, simulation, wear and visuals agree.
- Keep generated data reviewable in version control.

## Non-goals

- Running PrusaSlicer or shipping it with the game.
- Simulating real toolpaths.
- Deriving quality from slicer output. Quality stays a separate game model.
- Supporting unbaked printers, materials or objects with guessed numbers.
- Automatic material interpolation.
- Per-object calibration fields in content ScriptableObjects.

## Player-facing model

The console exposes:

| Option | Values |
|---|---|
| Layer | Draft, Normal, Fine |
| Speed | Slow, Normal, Fast |
| Infill | None, Grid, Gyroid |
| Supports | None, Auto |

Scale comes from the placement of the object on the bed, not from the console.
Material comes from the selected spool slot and installed spool.

Players never see layer millimetres, speed factors, infill percentages or
slicer settings. Those live in the bake config and PrusaSlicer profiles.

## Matrix shape

```text
Printer model
└─ Object
   ├─ SupportsRequired
   └─ Material: PLA / PETG / ABS / TPU
      └─ 54 permutations:
         ├─ Layer:    Draft / Normal / Fine
         ├─ Speed:    Slow / Normal / Fast
         ├─ Infill:   None / Grid / Gyroid
         └─ Supports: None / Auto
            └─ Scale samples: 0.25 / 0.5 / 1.0 / 2.0 (configurable)
               ├─ seconds
               ├─ filamentMetres
               └─ toolpathMetres
```

With four scale samples the full matrix is:

```text
4 materials × 3 layers × 3 speeds × 3 infills × 2 supports × 4 scales
= 864 measured cells per object per printer
```

## Indexing and enum stability

Runtime indexing assumes the enum declaration order. Freeze the numeric
values when adding the structs:

```csharp
public enum LayerHeightPreset { Draft = 0, Normal = 1, Fine = 2 }
public enum PrintSpeedPreset { Slow = 0, Normal = 1, Fast = 2 }
public enum InfillPattern { None = 0, Grid = 1, Gyroid = 2 }
public enum SupportsMode { None = 0, Auto = 1 }
```

The permutation index is:

```csharp
public int Index =>
    ((int)Layer * 3 + (int)Speed) * 6 +
    (int)Infill * 2 +
    (int)Supports;   // 0..53
```

The flattened array index is:

```text
permutationIndex * scaleCount + scaleIndex
```

Material is selected before the permutation index because it is a separate
categorical axis, not part of `PrintSettings`.

## Runtime API

```csharp
[Serializable]
public struct PrintSettings
{
    public LayerHeightPreset Layer;
    public PrintSpeedPreset Speed;
    public InfillPattern Infill;
    public SupportsMode Supports;

    public int Index => /* see above */;
}

public readonly struct PrintEstimate
{
    public readonly float Seconds;
    public readonly float FilamentMeters;
    public readonly float ToolpathMeters;
    public readonly bool SupportsRequired;

    public float AverageHeadSpeedMetersPerSecond =>
        Seconds > 0.0001f ? ToolpathMeters / Seconds : 0.0f;
}
```

```csharp
public sealed class PrinterPrintProfileSO : ScriptableObject
{
    public bool TryEvaluate(
        ObjectToPrintMetaSO obj,
        ItemType material,
        in PrintSettings settings,
        float uniformScale,
        out PrintEstimate estimate);

    public float LayerHeightMillimeters(LayerHeightPreset preset);
}
```

The profile stores:

```csharp
[Serializable]
public sealed class ObjectPrintEstimate
{
    public ObjectToPrintMetaSO Object;
    public string ObjectId;              // diagnostics
    public bool SupportsRequired;
    public MaterialPrintEstimate[] Materials;
}

[Serializable]
public sealed class MaterialPrintEstimate
{
    public ItemType Material;
    public float[] Seconds;              // 54 × scaleCount
    public float[] FilamentMeters;       // 54 × scaleCount
    public float[] ToolpathMeters;       // 54 × scaleCount
}
```

Build a `Dictionary<ObjectToPrintMetaSO, ObjectPrintEstimate>` once when the
profile loads. Use a small material lookup inside each object entry. Do not
allocate per console refresh.

## Scale interpolation

Scale is the only continuous axis. Bake a configurable set of scale points,
starting with:

```text
0.25, 0.5, 1.0, 2.0
```

At runtime, interpolate in log-log space between adjacent samples:

```text
value(s) = exp(lerp(log(v0), log(v1), log(s / s0) / log(s1 / s0)))
```

Rules:

- Require `1.0` to be present; it is the reference point.
- Require strictly increasing, positive scale points.
- Require positive values.
- Extrapolate below the first and above the last point using the end segment.
- Clamp the scale to a positive minimum before sampling.
- Use the same interpolation for seconds, filament metres and toolpath metres.

Do not replace this with an analytic `s²`/`s³` shell rule. Scale changes the
layer count, support volume and per-layer cost in ways a single exponent does
not capture.

## SupportsRequired

`SupportsRequired` is an object-level fact derived at bake time from the mesh:

- Compute overhang area using the configured angle (default 45°) and area
  threshold (default 5%).
- Store the boolean per object in the generated profile.
- Do not duplicate it per material; overhang geometry is material-independent
  for gameplay purposes.
- Use it for the console warning and the quality cap.
- It is not a runtime multiplier and is not derived from PrusaSlicer's time
  delta.

## Data formats

### Bake config (repository, outside `Assets`)

Location:

```text
Tools/Manufacturing/print-bake/
  bake.py
  generate_profiles.py
  prusa-slicer-docker.sh
  printers/
    prusa_mk4s.json
  profiles/
    prusa_mk4s/
      pla_slow.ini
      pla_normal.ini
      pla_fast.ini
      petg_slow.ini
      petg_normal.ini
      petg_fast.ini
      abs_slow.ini
      abs_normal.ini
      abs_fast.ini
      tpu_slow.ini
      tpu_normal.ini
      tpu_fast.ini
```

Each INI is a complete combined PrusaSlicer printer + print + filament
profile. `generate_profiles.py` selects the vendor profiles from PrusaSlicer
and applies the explicit game speed/material overrides; the generated INIs are
committed. This keeps the speed preset as a real slicer profile, not a runtime
multiplier.

Printer config:

```json
{
  "id": "prusa_mk4s",
  "displayName": "Prusa MK4S",
  "output": "Assets/SOs/Printing/Printers/Prusa_MK4S/Prusa_MK4S.printprofile",
  "referenceObjectId": "object_to_print_stanford_bunny",
  "supportsOverhangThresholdPercent": 5.0,
  "layerHeightsMm": [0.28, 0.20, 0.12],
  "infill": [
    { "preset": "none",   "pattern": "grid",   "densityPercent": 0 },
    { "preset": "grid",   "pattern": "grid",   "densityPercent": 15 },
    { "preset": "gyroid", "pattern": "gyroid", "densityPercent": 15 }
  ],
  "scalePoints": [0.25, 0.5, 1.0, 2.0],
  "profiles": [
    { "material": "PLA",  "speed": "slow",   "ini": "profiles/prusa_mk4s/pla_slow.ini" },
    { "material": "PLA",  "speed": "normal", "ini": "profiles/prusa_mk4s/pla_normal.ini" },
    { "material": "PLA",  "speed": "fast",   "ini": "profiles/prusa_mk4s/pla_fast.ini" },
    { "material": "PETG", "speed": "slow",   "ini": "profiles/prusa_mk4s/petg_slow.ini" },
    { "material": "PETG", "speed": "normal", "ini": "profiles/prusa_mk4s/petg_normal.ini" },
    { "material": "PETG", "speed": "fast",   "ini": "profiles/prusa_mk4s/petg_fast.ini" },
    { "material": "ABS",  "speed": "slow",   "ini": "profiles/prusa_mk4s/abs_slow.ini" },
    { "material": "ABS",  "speed": "normal", "ini": "profiles/prusa_mk4s/abs_normal.ini" },
    { "material": "ABS",  "speed": "fast",   "ini": "profiles/prusa_mk4s/abs_fast.ini" },
    { "material": "TPU",  "speed": "slow",   "ini": "profiles/prusa_mk4s/tpu_slow.ini" },
    { "material": "TPU",  "speed": "normal", "ini": "profiles/prusa_mk4s/tpu_normal.ini" },
    { "material": "TPU",  "speed": "fast",   "ini": "profiles/prusa_mk4s/tpu_fast.ini" }
  ]
}
```

`calibrationAnchors` is optional. When omitted, `derive.py` generates the
one-factor anchors and base scale anchors from the profile scale points.
Override it only for a deliberate calibration experiment, and keep the base
setting at every scale point.

Every hidden slicer value not listed here comes from the generated PrusaSlicer
profiles. Do not re-author nozzle, acceleration, flow, cooling or firmware
limits in gameplay assets.

### Generated `.printprofile` JSON

The Python CLI writes one file per printer:

```json
{
  "schemaVersion": 2,
  "printerId": "prusa_mk4s",
  "generatedAtUtc": "2026-11-28T12:00:00Z",
  "prusaSlicerVersion": "2.9.x",
  "layerHeightsMm": [0.28, 0.20, 0.12],
  "scalePoints": [0.25, 0.5, 1.0, 2.0],
  "materials": ["PLA", "PETG", "ABS", "TPU"],
  "objects": [
    {
      "objectId": "object_to_print_stanford_bunny",
      "modelHash": "sha256:...",
      "supportsRequired": true,
      "source": "full",
      "materials": [
        {
          "material": "PLA",
          "entries": [
            {
              "layer": "Draft",
              "speed": "Slow",
              "infill": "None",
              "supports": "None",
              "seconds": [0.0, 0.0, 0.0, 0.0],
              "filamentMeters": [0.0, 0.0, 0.0, 0.0],
              "toolpathMeters": [0.0, 0.0, 0.0, 0.0]
            }
          ]
        }
      ]
    }
  ]
}
```

Requirements:

- Exactly 54 entries per material.
- Exactly `len(scalePoints)` values for `seconds`, `filamentMeters` and
  `toolpathMeters`.
- All enum names valid.
- All values positive; `toolpathMeters` must cover the actual object moves.
- `1.0` present in `scalePoints`.
- No duplicate object IDs, materials or permutations.
- Record hashes/versions for stale detection.
- `source` is `full` for fully measured objects and `calibrated` for derived
  objects. Calibrated objects also carry `referenceObjectId` and `anchors`.
  The importer rejects unknown sources and calibrated objects that reference
  a missing or non-`full` object.

### ScriptedImporter

Location:

```text
Assets/Scripts/Coursework_Master_Degree/Editor/Manufacturing/PrintProfileImporter.cs
```

`[ScriptedImporter(3, "printprofile")]` reads the JSON, resolves `objectId` to
`ObjectToPrintMetaSO` via `AssetDatabase.FindAssets("t:ObjectToPrintMetaSO")`,
maps material strings to `ItemType`, builds `PrinterPrintProfileSO`, validates
coverage and sets it as the main object. Validation rejects duplicate object
IDs, duplicate materials/permutations, missing permutation slots, invalid
enum values and calibrated objects whose `referenceObjectId` is missing or
not marked `full`. Log a clear error and produce an invalid profile rather
than silently dropping cells.

## Runtime flow

1. `DeviceJobPanel` asks `PrintJobValidator.Validate(...)`.
2. The validator resolves the selected spool slot and installed spool.
3. If the spool is absent or its material is unknown:
   - `HasEstimate = false`
   - add a warning/error
   - leave time/filament empty
   - the panel renders `—`
4. Otherwise the validator calls
   `printer.PrintProfile.TryEvaluate(meta, material, settings, scale, out estimate)`.
5. If the cell is missing, the validator adds a hard error and the panel
   renders `—`.
6. The validator computes quality from `estimate.SupportsRequired` and the
   existing game quality rules.
7. `DeviceJobPanel` displays the validator result. It does not call a separate
   estimator.
8. `PrintJobRequest` stores `PrintSettings`, the resolved layer height, the
   material, the estimates, the phase timing and Auto-support overhead, the
   quality bases and the baked visual head speed.
9. `Printer` builds a `WearContext` from the estimates and `WearTuningSO`. It
   does not read print profiles during wear.
10. `PrintedObjectPresenter` uses the request's resolved layer height and the
    printer's visual head speed for the chosen SPEED preset.

The console reads the current validation result only while no job is present.
Once Start print queues a request, the panel renders the same estimate rows
from that request until the printed object is removed from the bed. This keeps
the pre-print scale, phase breakdown and Auto-support overhead visible through
preheat, printing, pausing, cooling and the finished/partial states; SIM SPEED
still rescales the displayed phases live.

## Head motion and simulation speed

The visible head path is a presentation layer, not a second print estimate.

- `SPEED` (`PrintSpeedPreset`) selects the baked matrix cell and therefore
  the job duration. `SIM SPEED` (`SimulationSpeedPreset`) is a time
  multiplier: 1x, 4x, 64x, 120x or 240x.
- `Printer.SimulationSpeedMultiplier` stores the SIM SPEED value. It is not a
  second print-profile speed.
- The head path is generated in **print space** (relative to the bed), not as
  a world-space nozzle-only animation. `PrinterMotionBase` maps print-space
  X/Z onto the concrete axes. On a bed-slinger such as the MK4S, print-space
  Z moves the bed; the printed object is parented to the bed anchor, so the
  nozzle and bed already work in tandem.
- The visible speed is the print-space vector speed, not the sum of axis
  speeds. Individual axes move at the components of that vector. A diagonal
  move can therefore move the nozzle and bed at less than the print speed
  while their relative speed is correct.
- Each baked entry stores `toolpathMeters`, the XYZ distance travelled by the
  object print moves. The runtime average head speed is
  `toolpathMeters / seconds`; it is per material, settings and scale.
- Per-layer XZ bounds are the union of the object mesh triangles and the
  generated Auto support columns that occupy that layer. A support under an
  overhang therefore extends the visible head area even when the current
  object layer has no geometry there. Supports remain a presentation of the
  same baked `Supports.Auto` cell; they never add a second time estimate.
- `PrinterMotionSimulator` builds a per-layer raster whose path length is
  `averageHeadSpeed × layerTime`. At 1x the head covers that path at the baked
  average speed; at Nx progress advances Nx faster, so the head and bed also
  move Nx faster. The baked `EstimatedSeconds` remains the job clock, so wear,
  economy and estimates do not change. For the reference PLA cell (Normal
  layer, Grid, no supports, scale 1) the baked averages are about 75.4 /
  107.4 / 117.8 mm/s for Slow / Normal / Fast, not the profile's peak 80 /
  250 / 300 mm/s.
- `Printer.Slow/Normal/FastPrintHeadSpeedMetersPerSecond` are fallback values
  for a profile that has no toolpath speed. They are not the primary source;
  the baked average takes precedence. The fallback defaults are
  0.08 / 0.25 / 0.30 m/s.
- The visual speed never changes `EstimatedSeconds`. If a baked cell is not
  meaningfully faster, the head reflects that real average; fix the bake
  profile rather than hiding the discrepancy in the visual layer.
- At 64x and above a real nozzle would cross the bed in about one frame. The
  head path state is still exact Nx, but the render aliases; treat those
  presets as fast-forward presentation and hide, cap or trail the head if the
  alias becomes distracting.
- Calibration uses the SIM SPEED clock: its travel moves and point dwell are
  multiplied by the active preset, and one frame can consume several phases.
  Home/park moves deliberately stay on real frame time so the head does not
  teleport after a fast print.
- The console job estimate is the whole job, not just the baked print phase:
  preheat + `EstimatedSeconds` + cooling are divided by SIM SPEED, then the
  real-time park move is added. The parenthesis keeps the print-only baked
  value; wear/economy still use `EstimatedSeconds`.
- The console shows a real-time phase breakdown for the current SIM SPEED and,
  when `Supports.Auto` is selected, the extra print time and filament against
  the same cell with `Supports.None`. The extra values are informational: the
  selected baked Auto cell is already the source of the job estimate.
- The estimate card is driven by the job request after Start print, not by the
  draft placement, so the scale-specific numbers and breakdown do not fall
  back to a scale-1 preview. The rows stay visible until the printed object is
  removed from the bed.

## Bake pipeline

### Components

```text
Assets/Scripts/Coursework_Master_Degree/Editor/Manufacturing/
  PrintEstimateBakerWindow.cs   editor UI
  PrintModelExporter.cs         prefab → STL + manifest
  PrintBakeCli.cs               command construction, executable resolution
  PrintProfileImporter.cs       .printprofile → PrinterPrintProfileSO
  PrintBakeBatch.cs             headless export/validation entry points

Tools/Manufacturing/print-bake/
  bake.py                       CLI/pipeline
  derive.py                     calibrated derivation math
  evaluate_calibration.py       chapter 4 evaluation
  generate_profiles.py          combined SLIC3R profile generator
  prusa-slicer-docker.sh        optional Docker wrapper
  tests/                        standard-library unit tests
  printers/<id>.json            configs
  profiles/<id>/*.ini           PrusaSlicer profiles
  README.md                     human setup and command reference
```

### Bake modes

`bake.py` has two modes:

| Mode | When | Cells |
|---|---|---|
| `full` | The reference base, or a deliberate full re-bake | 864 |
| `calibrated` | New imported models | `anchors × measured materials` (default 11 per material) |

Full base matrices are intentionally left untouched after their initial bake.
Calibrated runs preserve them and only add/replace the selected new objects.
Schema-2 calibrated derivation requires the reference profile to contain
`toolpathMeters`; re-bake the reference after switching from schema 1.

Calibrated mode requires an existing profile containing a full reference
object (`referenceObjectId`, or `--reference-object` to override it). The
editor window lists only objects already marked `"source": "full"` in the
selected printer profile(s). It measures one-factor anchors at scale 1 plus
the base setting at every scale point:

```text
base:          Normal / Normal / Grid / None / scale 1
layer:         Draft / Normal / Grid / None / scale 1
               Fine  / Normal / Grid / None / scale 1
speed:         Normal / Slow / Grid / None / scale 1
               Normal / Fast / Grid / None / scale 1
infill:        Normal / Normal / None / None / scale 1
               Normal / Normal / Gyroid / None / scale 1
supports:      Normal / Normal / Grid / Auto / scale 1
scale:         base setting at 0.25, 0.5, 2.0 (and any other profile scales)
```

For four scale points that is 11 anchors per material. If only a subset of
header materials is selected, only those materials are measured; unmeasured
header materials are derived by transferring a measured material's response
through the reference material ratios. The remaining cells are derived from
the reference ratio surface:

```text
object(setting, scale)
  = object_base(1)
  × reference(setting, scale) / reference(base, 1)
  × object_layer/speed/infill/supports corrections
  × object_base_scale_correction
```

A small residual pass uses any extra measured anchors (for example cross
combinations) to correct interactions. The derived object is marked
`"source": "calibrated"`; existing full base objects remain `"source": "full"`.

Calibrated and full bakes **merge** into the existing printer profile:
existing objects are preserved, selected objects are replaced or appended.
Calibrated runs skip the selected reference and any object that already has a
full matrix. This is what lets a new model be added without re-baking a full
base object.

### Step 1 — Export models from Unity

The exporter:

- Loads each prefab with `PrefabUtility.LoadPrefabContents`.
- Collects active, enabled `MeshFilter`/`MeshRenderer` pairs.
- Reads meshes with `MeshUtility.AcquireReadOnlyMeshData` (editor-only; works
  without Read/Write enabled), skipping non-triangle submeshes.
- Applies `root.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix`.
- Converts Unity Y-up metres to slicer Z-up millimetres: `(x, -z, y) * 1000`.
- Flips triangle winding for negative-determinant transforms and uses the
  signed volume to classify overhang normals correctly even for closed meshes
  with inverted winding.
- Writes one binary STL per object named
  `<sanitized-object-id>_<hash-suffix>.stl` so sanitized IDs cannot collide.
- Writes `manifest.json` with object ID, STL path, mesh hash, bounds, volume
  and overhang percentage.
- Uses a unique temp work dir, default
  `Path.GetTempPath()/DiplomaPrintBake/<timestamp>_<guid>`. `PrintBakeCli`
  generates `run.sh` and `validate.sh` in that directory; the exporter only
  writes STLs and the manifest.

Do not parse FBX in Python. Unity already resolves import scale, transforms
and mesh splits; a second FBX pipeline would drift from the game mesh.

### Step 2 — Slice every cell

The CLI must be a headless PrusaSlicer. Prefer a native
`prusa-slicer-console`/`prusa-slicer` executable on `PATH`; if it is
unavailable or fails headlessly, use
`Tools/Manufacturing/print-bake/prusa-slicer-docker.sh` (community CLI-only
Docker image, requires a running Docker daemon) as the executable. The wrapper
honors `PRUSA_SLICER_DOCKER_IMAGE` (default
`ghcr.io/raykholo/prusaslicer:latest`). The editor checks executable permission
bits, not just file existence.

For each selected object × printer × material × settings permutation × scale:

```bash
prusa-slicer \
  --export-gcode \
  --load profiles/prusa_mk4s/<material>_<speed>.ini \
  --layer-height <mm> \
  --fill-pattern <grid|gyroid> \
  --fill-density <percent>% \
  --support-material=<0|1> \
  --support-material-auto=<0|1> \
  --scale <scale> \
  --loglevel 2 \
  -o <temp>.gcode \
  <object>.stl
```

The speed dimension is a complete combined print profile, not a multiplier.
The layer, infill, supports and scale values are explicit overrides. The
material is already part of the combined profile.

The generated profiles use `autoemit_temperature_commands = 0` and a minimal
start/end G-code. The game simulates preheat, cooling and printer startup
separately, so the baked time must represent the object print phase only.
Do not restore the vendor start G-code (mesh bed leveling, heater waits) in
the estimate profiles.

The estimate profiles also disable arc fitting (so toolpath length is a
simple G1 sum), remove the vendor per-layer `M201` acceleration schedule, and
raise the Fast machine acceleration limits to match the profile's 6000 mm/s².
ABS uses estimate-only cooling thresholds so its Slow/Normal/Fast cells do not
collapse to the same cooling-limited time. These are estimate-profile rules;
do not apply them blindly to a physical printer profile.

Parse the G-code summary using non-overlapping head (first 1200 lines) and
tail (remaining lines up to 1600) windows; short files are read exactly once
so duplicated header lines cannot double-count filament:

- `; estimated printing time (normal mode) = ...`
- `; filament used [mm] = ...`

Convert time to seconds and filament to metres. Sum the XYZ distance of the
G0/G1/G2/G3 moves after the first `;LAYER_CHANGE` for `toolpathMeters`.
Estimate profiles disable arc fitting so the normal form is G1; G2/G3 I/J is
handled defensively. Delete the G-code after parsing.

### Step 3 — Validate and write

- Validate manifest STL hashes, object/reference `modelHash` staleness,
  existing scale locks, header material coverage and positivity.
- Warn when merging into a profile baked with a different PrusaSlicer version.
- Warn on suspicious monotonicity (finer slower, fast faster, supports not
  cheaper, etc.). The Unity-side `PrintBakeBatch.ValidateSpeedOrdering`
  check reports Slow/Fast ordering anomalies after import.
- Write pretty JSON with rounded values.
- Write `status.json` and `bake.log` for tooling and diagnostics. Early
  validation failures replace any stale status with a fresh `error` entry,
  and post-processing failures transition `status.json` to `error` instead
  of leaving it `running`/`done`.
- Record `prusaSlicerVersion`, config hashes and mesh hashes.
- `PrintBakeBatch` validation entry points throw on failure so Unity
  batchmode exits non-zero.

### Caching

Cache key:

```text
(cache version, PrusaSlicer version/identity, object mesh hash, profile INI
 hash, layer height, fill pattern, fill density, supports mode, scale)
```

When the Docker wrapper is used, the PrusaSlicer identity also includes the
wrapper script hash, configured image reference and local Docker image ID, so
a mutable `:latest` image cannot silently reuse stale cells after a repull.
Cache files are per printer (`.cache/<printerId>.json`); obsolete key formats
are pruned on load. Re-run only changed cells. `--force` bypasses the cache.
Changing the cache version or the PrusaSlicer version invalidates old entries
automatically. Multi-printer results are keyed by printer ID as well as
object/settings/scale so one printer cannot overwrite another. A `cancel`
marker stops queued jobs and kills active worker process groups. `--check`
validates the full plan without slicing.

## Editor tool

Menu:

```text
Tools/Manufacturing/Print Estimate Baker
```

The tool is a thin launcher and exporter:

- **Rescan objects:** all `ObjectToPrintMetaSO` assets. Show duplicate IDs and
  missing prefabs.
- **Select printers and materials:** read from bake configs. Material
  checkboxes are per-printer, so printers with different material sets can be
  baked together through per-printer CLI maps. Show missing profiles through
  the CLI/log.
- **Select scales:** default from printer config; editable for quick bakes
  when no selected printer has an existing profile. Existing profiles lock
  each printer's scale points and show them read-only; mixed locked scales
  across selected printers are allowed and passed per printer.
- **Select bake mode:** `Full matrix` for a base/reference or a deliberate
  full re-bake; `Calibrated` for new imported models. In calibrated mode,
  pick a **Calibration base** from fully baked objects in the selected
  profile(s); the default is the printer config's `referenceObjectId`.
- **Prerequisites:** resolve Python/PrusaSlicer executables in the
  background, choose the PrusaSlicer executable from the dropdown (native
  CLI, Docker wrapper, or a custom path), probe them on demand with **Check
  tools**, show whether `bake.py` and the printer config folder exist, and,
  when the Docker wrapper is selected, report Docker daemon status with a
  `systemctl` start/stop hint (Docker is optional and only needed for the
  wrapper; probe errors are distinguished from a stopped daemon).
- **Coverage badges:** each object shows whether it is full, calibrated or
  missing in the selected printer profiles.
- **Prepare:** export STLs to a unique timestamp+GUID temp directory, write
  `manifest.json`, generate `run.sh` with per-printer selections, and show
  the exact planned job count (honouring calibrated skips and existing scale
  locks) and command. Changing selection, tool paths, execution options or
  observed profile files clears the prepared command until **Prepare** is
  pressed again.
- **Validate:** run `bake.py --check` on the prepared plan asynchronously
  without slicing; results are discarded if the selection changed meanwhile.
- **Run in Editor:** start the CLI, stream logs and cancel. Cancel writes a
  `cancel` marker so the CLI stops queued jobs and active PrusaSlicer process
  groups, with a process-tree kill fallback if the runner does not exit
  promptly; a rerun clears the old marker.
- **Open Terminal:** launch `run.sh` in the system terminal.
- **Refresh Profiles:** refresh Unity assets and the window's profile summary
  after an external terminal run. The window also watches profile write times
  and refreshes automatically on focus or within a second of an external
  update.
- **Reload:** reload printer configs, objects and existing profile data
  without reopening the window.
- **Copy Command / Open Work Folder:** copy the `run.sh` invocation or reveal
  the prepared work directory.
- **Profile import:** Unity's `ScriptedImporter` imports the generated
  `.printprofile` automatically after `AssetDatabase.Refresh()`; importer
  validation appears in the console.
- **Quick bake:** toggle per-printer materials or use fewer scale points
  during iteration when no selected profile locks them.

The tool must not generate permutations, call PrusaSlicer directly or parse
G-code. Those belong to `bake.py`.

## Material and spool behavior

- Material comes from `ItemFFFSpoolDataHolder.MaterialType`.
- The matrix uses `ItemType.PLA/PETG/ABS/TPU`.
- No spool → no material → no estimate. Show `—` and a warning.
- Spool with an unbaked material → no estimate. Show `—` and a warning.
- Spool with insufficient filament → estimate may still show, but validation
  blocks the job as today.
- Do not add a material time multiplier. If a material is missing, bake it.

## Quality and wear

- Quality remains a game model in `PrintQualityEstimator`.
- It consumes `SupportsRequired` from the baked estimate.
- Layer/speed quality deltas, support marks, hardware penalty, enclosure bonus
  and pause penalty stay as authored game rules.
- Wear uses the baked estimate directly for its reference print. Part assets
  author `ExpectedLifetime` in reference prints; `WearTuningSO` holds the
  reference job and `WearWorkInfluence`. See
  [`wear_architecture.md`](wear_architecture.md).
- The old `ScaleWorkRatio`/`WearWorkloadExponent` pipeline was removed: one
  filament ratio could not serve time, filament, distance, fan/fume and use
  drivers that scale differently.

## Adding content

### New printable object

1. Create the prefab/meta/ghosts and add the meta to a catalog.
2. Run `Tools/Manufacturing/Print Estimate Baker` in **Calibrated** mode.
3. Select the new object and the materials to measure (all materials by
   default). Pick a fully baked calibration base (the printer config's
   `referenceObjectId` is the default; the shipping MK4S config defaults to
   the Stanford bunny).
4. Prepare and run. The tool measures the anchors and derives the rest.
5. Verify the importer reports 54 permutations × scales for every material and
   the object is marked `calibrated`.
6. Promote the object to a full matrix only if it becomes important enough to
   justify the 864-slice bake.

No per-object runtime code and no calibration fields on the meta.

### New printer model

1. Generate or author combined printer + print + material INIs for
   Slow/Normal/Fast, for example with `generate_profiles.py`.
2. Add `Tools/Manufacturing/print-bake/printers/<id>.json` with a
   `referenceObjectId`.
3. Bake the reference object in **full** mode, then other objects in
   **calibrated** mode.
4. Assign the generated `.printprofile` to the printer prefab's
   `PrinterPrintProfileHolder.Profile`.
5. Verify build volume and console estimates.

### New material

1. Generate or author three combined profiles for Slow/Normal/Fast with that
   material.
2. Add the three entries to every relevant printer config.
3. Bake the material for all objects.
4. Verify spools of that `ItemType` show estimates; unknown ones show `—`.

## File map

Runtime:

```text
Assets/Scripts/Coursework_Master_Degree/Items/FFF/Printer/Jobs/
  PrintSettings.cs              enums, PrintSettings, labels/quality deltas
  PrintEstimate.cs              estimate + scale sampling
  PrinterPrintProfileSO.cs      generated profile + lookup
  PrinterPrintProfileHolder.cs  prefab reference component
  PrintJobRequest.cs            settings, material, estimate snapshot, placement
  PrintJobValidationResult.cs   HasEstimate, estimates, quality
  PrintJobValidator.cs          single preview/start source
```

Editor:

```text
Assets/Scripts/Coursework_Master_Degree/Editor/Manufacturing/
  PrintEstimateBakerWindow.cs
  PrintModelExporter.cs
  PrintBakeCli.cs
  PrintProfileImporter.cs
  PrintBakeBatch.cs             headless export/validate entry points
```

External:

```text
Tools/Manufacturing/print-bake/bake.py
Tools/Manufacturing/print-bake/derive.py
Tools/Manufacturing/print-bake/evaluate_calibration.py
Tools/Manufacturing/print-bake/generate_profiles.py
Tools/Manufacturing/print-bake/prusa-slicer-docker.sh
Tools/Manufacturing/print-bake/tests/...
Tools/Manufacturing/print-bake/printers/...
Tools/Manufacturing/print-bake/profiles/...
Tools/Manufacturing/print-bake/README.md
```

Generated:

```text
Assets/SOs/Printing/Printers/<printer>/<printer>.printprofile
```

## Rules and anti-patterns

- Do not run PrusaSlicer at runtime.
- Do not reintroduce `ObjectToPrintPrintProfile` or `ObjectToPrintRequirements`.
- Do not add analytic time/filament coefficients to runtime code.
- Do not add a material time or filament multiplier.
- Do not interpolate between materials.
- Do not expose slicer numbers in the console.
- Do not hand-edit generated `.printprofile` data.
- Do not parse FBX in Python.
- Do not duplicate slicing logic in the editor window.
- Do not fall back to guessed estimates when a spool/material/cell is missing.
- Do not overwrite a full calibration base with calibrated data;
  calibrated mode skips existing full objects.
- Mark derived objects with `"source": "calibrated"` and keep the reference id.
- Do not block the Unity editor for the entire bake; stream logs or use a
  terminal.
- Do not add per-model conditionals for printers; use the profile and data.

## Implementation status

The pipeline, editor tool, importer and runtime profile are implemented end
to end. The Python pipeline has unit tests under
`Tools/Manufacturing/print-bake/tests/`; use the checklist below for
integration verification in Unity.

## Verification checklist

- [ ] `ObjectToPrintMetaSO` has no print calibration fields.
- [ ] Old editor windows and orphaned wear calibration data are removed.
- [ ] Every object/material has 54 entries and the configured scale count.
- [ ] Scale 1.0 returns the baked reference exactly.
- [ ] Scale interpolation is monotonic and handles extrapolation.
- [ ] Console preview and queued job use the same estimate.
- [ ] No spool or unknown material shows `—` and a warning.
- [ ] Missing matrix cell shows `—` and blocks start.
- [ ] `SupportsRequired` drives the warning and quality cap.
- [ ] Auto supports extend the per-layer head area and are included in the
      selected baked estimate and console filament total.
- [ ] The console phase breakdown and support overhead use the active SIM
      SPEED without changing the baked job clock.
- [ ] Wear calibration uses the reference print and tool described in
      [`wear_architecture.md`](wear_architecture.md).
- [ ] Editor tool exports non-readable FBX meshes correctly.
- [ ] Generated profiles import and validate.
- [ ] Every cell has positive `toolpathMeters`; schema is 2.
- [ ] `PrintBakeBatch.ValidateSpeedOrdering` reports no meaningful
      Slow/Fast anomalies.
- [ ] Bake cache skips unchanged cells.
- [ ] No runtime PrusaSlicer, Python or external process dependency.
