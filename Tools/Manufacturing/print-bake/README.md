# Print estimate bake

Offline PrusaSlicer pipeline for the game's print-time and filament matrix.
The Unity editor is only the exporter/launcher; this directory owns the
slicing logic.

See [`Docs/Manufacturing/print_estimate_architecture.md`](../../../Docs/Manufacturing/print_estimate_architecture.md)
for the full design.

## What it produces

For each printer model, one diffable JSON file:

```text
Assets/SOs/Printing/Printers/<printer>/<printer>.printprofile
```

Unity imports it through `PrintProfileImporter` into a generated
`PrinterPrintProfileSO`.

Matrix per object per printer:

```text
4 materials × 3 layers × 3 speeds × 3 infills × 2 supports × scale samples
```

At four scale points that is 864 measured cells per object.

## Prerequisites

- Python 3.9+ (standard library only).
- PrusaSlicer with a working **headless** CLI.
- Unity only for the mesh export and profile import.

Prefer a native `prusa-slicer-console` or `prusa-slicer` executable on
`PATH`; current packages support headless `--export-gcode` slicing. If the
native CLI is unavailable or fails, use the provided Docker wrapper (it
requires a running Docker daemon):

```bash
docker pull ghcr.io/raykholo/prusaslicer:latest
```

Then pass:

```text
--prusa-slicer Tools/Manufacturing/print-bake/prusa-slicer-docker.sh
```

The editor tool defaults to the native CLI when found, and otherwise falls
back to the Docker wrapper if it exists. Choose the executable from the
**PrusaSlicer** dropdown in Prerequisites (native CLI, Docker wrapper, or a
custom path). When the Docker wrapper is selected, the Prerequisites section
displays Docker daemon status (refreshed by **Check tools**) with a start/stop
`systemctl` hint.

## Workflow

### From Unity

1. Open `Tools/Manufacturing/Print Estimate Baker`.
2. Select objects, printers and materials. Material checkboxes are
   per-printer; scale points are locked to each selected printer's existing
   profile when one exists, so printers with different locked scales can be
   baked together (the command passes per-printer selections).
3. Choose **Full matrix** for a base/reference or a deliberate re-bake, or
   **Calibrated** for new imported models. In calibrated mode, choose the
   **Calibration base** from the objects that already have a full matrix in
   the selected printer profile(s); the default is the printer config's
   `referenceObjectId` (the Stanford bunny).
4. Press **Prepare**. This exports prefabs to STL, writes `manifest.json` and
   generates `run.sh` with the exact command. Selection, tool-path or profile
   changes clear the prepared command until **Prepare** is pressed again.
5. Optionally press **Validate** to run `bake.py --check` against the exact
   plan without slicing.
6. Press **Run in Editor**, **Open Terminal**, or **Copy Command**.
7. Unity refreshes the generated `.printprofile` when the in-editor runner
   finishes. After an external terminal run, press **Refresh Profiles** in
   the Printers box (or let Unity regain focus and refresh assets) before
   using the updated profile data in the window.

Calibrated mode requires the chosen base object (the config reference or the
window override) to have a full matrix in the output `.printprofile`; the
window only offers fully baked objects and validates the selection before
preparing. It measures the configured anchors per selected material at the
profile's scale points (11 anchors with the shipped four scale points) and
derives the remaining cells, including unmeasured materials in the existing
header, from the selected base. Existing objects are preserved; only selected
new objects are replaced or appended. Calibrated mode cannot add a material
that is absent from the existing profile header; use a full bake covering
every existing object instead.

### Headless export / validation

`PrintBakeBatch` provides no-window entry points for CI and scripted bakes:

```bash
PRINT_BAKE_WORK_DIR=/tmp/print-bake \
~/Unity/Hub/Editor/<version>/Editor/Unity \
  -batchmode -quit -projectPath "$PWD" \
  -executeMethod Coursework_Master_Degree.Editor.Manufacturing.PrintBakeBatch.Export
```

Validation methods:

```text
PrintBakeBatch.ExportReferenceObject   # one printer-config reference object
PrintBakeBatch.ValidateProfiles
PrintBakeBatch.SmokeTestConfig
PrintBakeBatch.SmokeTest
PrintBakeBatch.SmokeTestPrinter
PrintBakeBatch.ValidateSpeedOrdering
PrintBakeBatch.SmokeTestAll
```

Validation methods throw on missing/invalid assets or failed smoke-test
cells so Unity batchmode exits non-zero. `SmokeTestAll` checks configs, every
baked cell, every prefab with a `Printer` component, and Slow/Normal/Fast
ordering (ordering anomalies are logged as warnings; zero checked cells is a
failure). `ValidateSpeedOrdering` likewise warns on ordering anomalies but
throws when no valid profile cells exist. `ExportReferenceObject` reads
`PRINT_BAKE_OBJECT_ID` to choose an explicit object, or falls back to the
matching printer config's `referenceObjectId` (select that printer with
`PRINT_BAKE_PRINTER`). `PRINT_BAKE_WORK_DIR` chooses the output directory.

### From the terminal

The editor window writes a self-contained `run.sh` under a temp work folder:

```bash
bash /tmp/DiplomaPrintBake/<timestamp>_<guid>/run.sh
```

The equivalent direct command (native PrusaSlicer) is:

```bash
python3 Tools/Manufacturing/print-bake/bake.py \
  --manifest /tmp/DiplomaPrintBake/<timestamp>/manifest.json \
  --mode calibrated \
  --printers prusa_mk4s \
  --materials PLA,PETG,ABS,TPU \
  --scales 0.25,0.5,1,2 \
  --jobs 4 \
  --prusa-slicer prusa-slicer
```

Use `--prusa-slicer Tools/Manufacturing/print-bake/prusa-slicer-docker.sh`
only when the native CLI is unavailable; the wrapper honors
`PRUSA_SLICER_DOCKER_IMAGE` (default
`ghcr.io/raykholo/prusaslicer:latest`). The editor passes per-printer maps
instead of one global selection (the legacy `--materials`/`--scales` flags
remain supported):

```bash
--printer-materials 'prusa_mk4s=PLA,PETG'
--printer-scales 'prusa_mk4s=0.25,0.5,1,2'
```

Map entries are `printer=value1,value2` separated by `;`; a per-printer map
overrides the legacy global `--materials`/`--scales` flags. Use `--mode full`
for a base/reference or a deliberate full re-bake. Use
`--reference-object <objectId>` in calibrated mode to override the printer
config's default reference (the editor window passes this when a calibration
base is selected). Use `--force` to ignore the cache. Use `--check` to
validate configs, INIs, the manifest (including STL hashes), object/reference
`modelHash` staleness, existing scale locks, material coverage and the planned
cell count without slicing. Merging into a profile recorded with a different
PrusaSlicer version prints a warning.

## Profiles

`generate_profiles.py` creates the combined printer + print + filament INIs
from the installed PrusaSlicer vendor profiles:

```bash
python3 Tools/Manufacturing/print-bake/generate_profiles.py --force
```

The generated files live in `profiles/prusa_mk4s/` and are committed. They
define the actual Slow/Normal/Fast profiles, the TPU overrides and the
estimate-only ABS cooling/acceleration overrides. Each baked cell stores
seconds, filament metres and toolpath metres; the runtime derives the visual
head's average speed from the last two. Do not reintroduce runtime speed
multipliers; change the INIs and regenerate if the game balance needs
different speeds.

The generator also sets `autoemit_temperature_commands = 0`, a minimal
start/end G-code, disables arc fitting for deterministic toolpath length, and
removes the vendor per-layer `M201` schedule. Fast raises the machine
acceleration limits to match its 6000 mm/s² profile. ABS uses estimate-only
cooling thresholds so Slow/Normal/Fast do not collapse to the same print time.
The game simulates preheat and cooling separately; the estimate must cover the
object print phase, not the vendor startup sequence.

The existing fully baked objects are the available calibration bases; the
printer config's `referenceObjectId` is the default (the Stanford bunny in the
shipped MK4S config). Do not regenerate a full base matrix when only new
objects are being calibrated; calibrated mode preserves existing full objects.

## Calibrated derivation

`derive.py` uses the selected fully baked base profile (by default the printer
config's `referenceObjectId`, or `--reference-object`) as a response surface.
For each new object it measures:

- base setting at every scale point,
- Draft/Fine layer at scale 1,
- Slow/Fast speed at scale 1,
- None/Gyroid infill at scale 1,
- Auto supports at scale 1.

It derives the remaining cells with the base ratio surface, scene/base
corrections and a residual pass over any extra anchors. Objects are marked
`"source": "calibrated"`; full base objects stay `"source": "full"`. To
improve a model, add `calibrationAnchors` to the printer config or promote it
to a full bake.

## Cache

Results are cached in `.cache/<printer>.json` (gitignored). The key includes:

- cache format version
- PrusaSlicer version (plus wrapper script hash, image reference and local
  Docker image ID when the Docker wrapper is used)
- object mesh hash
- profile INI hash
- layer height
- fill pattern and density
- supports mode
- scale

An unchanged cell is not re-sliced. Obsolete key formats are pruned when the
cache is loaded. Bumping the cache version, upgrading PrusaSlicer, changing
the Docker wrapper/image configuration or repulling the image invalidates old
keys automatically. A `cancel` marker in the work directory stops queued jobs
and terminates active PrusaSlicer process groups; post-processing failures
also transition `status.json` to `error`.

## Tests

The pipeline has standard-library unit tests for plan validation, per-printer
selections, stale manifest/reference hashes, multi-printer isolation,
selectable calibration bases, derivation invariants, G-code summary parsing
(including short/multi-line files), cancellation, status error transitions,
merge invariants, cache pruning/identity and cache keys:

```bash
python3 -m unittest discover -s Tools/Manufacturing/print-bake/tests -v
```

## Adding a printer or material

1. Add selected profiles to `printers/<printer>.json`.
2. Generate or author the combined INIs under `profiles/`.
3. Run the editor bake for all objects and materials.
4. Wire the generated `.printprofile` to the printer prefab's
   `Printer.PrintProfile` field.

Do not hand-edit the generated `.printprofile`; re-bake instead.
