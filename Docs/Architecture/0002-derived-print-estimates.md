# ADR 0002 — Derive new-object estimates from the full bunny reference

- **Status:** Accepted
- **Date:** 2026-11-28
- **Supersedes/extends:** [ADR 0001](0001-baked-print-estimates.md)
- **Related:** [Print estimate architecture](../Manufacturing/print_estimate_architecture.md)

## Context

The full measured matrix is expensive: 864 PrusaSlicer cells per object per
printer. That is acceptable once for the Stanford bunny, which is the release
reference, but too slow for every newly imported model. Models are added
before a release build, so the pipeline may still use PrusaSlicer; it just
must not reslice the whole matrix for every object.

The runtime data contract is already right: one matrix per printer, indexed by
material, settings and scale. The problem is only how the producer fills that
matrix for a new object.

## Decision

Keep the bunny full matrix as the **reference response surface**.

For each new object, run a small calibration set and derive the remaining
matrix from the bunny:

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
5. Merge the derived object into the existing printer profile. Preserve the
   bunny and any other existing objects; replace only selected new objects.
6. Mark the object `"source": "calibrated"` and record the reference id and
   anchors. Full bakes remain `"source": "full"`.

Default calibration cost is 11 anchors per measured material, or 44 cells for
four materials at four scale points. This is roughly 20× fewer slices than the
full matrix.

## Consequences

### Positive

- New objects can be added in seconds/minutes instead of tens of minutes.
- The bunny remains an exact, fully measured release reference.
- Runtime lookup, console, validator, quality and wear do not change.
- Derived objects keep the same matrix contract and can be promoted to a full
  bake later without runtime changes.
- Provenance is visible in the JSON and imported profile.

### Negative

- Derived estimates are approximations of the object's response surface.
  Interaction-heavy shapes can differ from a full bake, especially at small
  scales where cooling and minimum layer time dominate.
- Materials that are not measured are transferred from the measured base
  material using bunny ratios.
- The reference profile must exist and remain valid.

### Mitigations

- Mark derived objects and optionally promote important objects to a full
  baked matrix.
- A cube stress test (very different geometry from the bunny) produced about
  20% mean time error and 9% mean filament error with the default anchors.
  The worst cells were small-scale Fine/None combinations where cooling and
  minimum layer time dominate. Add anchors or promote those objects to a full
  bake when accuracy matters.
- Allow extra calibration anchors via `calibrationAnchors` when a model shows
  high error.
- Use the full bunny matrix to validate the derivation method; add a second
  full object when calibrating the model itself.
- Show derived provenance in editor diagnostics, not in the player console.

## Alternatives considered

| Alternative | Why rejected |
|---|---|
| Full matrix for every imported model | 864 slices per object is unnecessary for models imported shortly before release. |
| Bunny absolute times only | Ignores object geometry and reintroduces the old analytic approximation. |
| One slice per object | Too little information to correct layer/infill/support/scale responses. |
| Runtime PrusaSlicer | Not shippable and not available in the build. |
| ML surrogate | Overkill, opaque and harder to validate than a transparent response surface. |
