# ADR 0002 — Derive new-object estimates from a full reference object

- **Status:** Accepted; amended 2026-12-22 to allow any fully baked object as the calibration base
- **Date:** 2026-11-28
- **Supersedes/extends:** [ADR 0001](0001-baked-print-estimates.md)
- **Related:** [Print estimate architecture](../Manufacturing/print_estimate_architecture.md)

## Context

The full measured matrix is expensive: 864 PrusaSlicer cells per object per
printer. That is acceptable for a small set of fully measured reference
objects (the Stanford bunny was the initial release reference), but too slow
for every newly imported model. Models are added before a release build, so
the pipeline may still use PrusaSlicer; it just must not reslice the whole
matrix for every object.

The runtime data contract is already right: one matrix per printer, indexed by
material, settings and scale. The problem is only how the producer fills that
matrix for a new object.

## Decision

Use any existing object marked `"source": "full"` as the **reference response
surface**. The printer config's `referenceObjectId` chooses the default base
(the Stanford bunny in the shipped MK4S config), and calibrated bakes accept
`--reference-object` or the editor's **Calibration base** selector to choose
another fully baked object.

For each new object, run a small calibration set and derive the remaining
matrix from that base:

1. Measure one-factor anchors at scale 1:
   - base (Normal/Normal/Grid/None)
   - Draft and Fine layer
   - Slow and Fast speed
   - None and Gyroid infill
   - Auto supports
2. Measure the base setting at every profile scale point.
3. Derive every other cell:

```text
object(setting, scale)
  = object_base(1)
  × reference(setting, scale) / reference(base, 1)
  × object_layer/speed/infill/supports correction
  × object_base_scale correction
```

4. Apply a residual correction from any extra measured anchors (for example
   cross combinations) using log-space inverse-distance weighting.
5. Merge the derived object into the existing printer profile. Preserve
   full base objects and any other existing objects; calibrated mode skips
   existing full objects and replaces only calibrated/new targets.
6. Mark the object `"source": "calibrated"` and record the reference id and
   anchors. Full bakes remain `"source": "full"`.

Default calibration cost is 11 anchors per measured material, or 44 cells for
four materials at four scale points. This is roughly 20× fewer slices than the
full matrix.

## Consequences

### Positive

- New objects can be added in seconds/minutes instead of tens of minutes.
- Full base objects remain exact, fully measured reference matrices.
- Runtime lookup, console, validator, quality and wear do not change.
- Derived objects keep the same matrix contract and can be promoted to a full
  bake later without runtime changes.
- Provenance is visible in the JSON and imported profile.

### Negative

- Derived estimates are approximations of the object's response surface.
  Interaction-heavy shapes can differ from a full bake, especially at small
  scales where cooling and minimum layer time dominate.
- Materials that are not measured are transferred from the measured base
  material using reference-object ratios.
- The selected base object must exist in the printer profile and have a
  full matrix.

### Mitigations

- Mark derived objects and optionally promote important objects to a full
  baked matrix.
- A cube stress test (very different geometry from the reference) produced about
  20% mean time error and 9% mean filament error with the default anchors.
  The worst cells were small-scale Fine/None combinations where cooling and
  minimum layer time dominate. Add anchors or promote those objects to a full
  bake when accuracy matters.
- Allow extra calibration anchors via `calibrationAnchors` when a model shows
  high error.
- Use the selected full matrix to validate the derivation method; add another
  full object when calibrating or comparing models.
- Show derived provenance in editor diagnostics, not in the player console.

## Alternatives considered

| Alternative | Why rejected |
|---|---|
| Full matrix for every imported model | 864 slices per object is unnecessary for models imported shortly before release. |
| Reference absolute times only | Ignores object geometry and reintroduces the old analytic approximation. |
| Hard-coded bunny-only reference | Blocks using another fully measured object when it is a better shape match. |
| One slice per object | Too little information to correct layer/infill/support/scale responses. |
| Runtime PrusaSlicer | Not shippable and not available in the build. |
| ML surrogate | Overkill, opaque and harder to validate than a transparent response surface. |
