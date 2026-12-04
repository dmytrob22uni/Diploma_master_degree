# Wear architecture

The wear model answers one question per part:

> How many reference prints should this part survive?

Everything else is either a response to the current job or a global balance
knob. The old raw rates (`WearPerHour`, `WearPerFilamentLength`, etc.) are
gone; they made the final lifetime impossible to read from the inspector.

## Reference print

`WearTuningSO.Reference` defines the baseline. The accepted calibration is:

| Field | Value |
|---|---:|
| Object | Stanford bunny, scale 2 |
| Material | PLA |
| Settings | Fine / Slow / Gyroid / Auto supports |
| Print time | 109,554 s (30.43 h) |
| Heat/cool allowance | 470 s |
| Filament | 155.71 m |
| Axis travel | 16.43 km |
| Nozzle / bed / chamber | 215 / 60 / 25 °C |
| Hardness / abrasiveness | 0.75 / 0.15 |
| Fan / fumes | 3000 RPM / 1.0 |

The calibration window captures these values from
`Assets/SOs/Printing/Printers/Prusa_MK4S/Prusa_MK4S.printprofile`. Do not
hand-enter print time or filament if the profile is available.

## Part contract

Each `ItemWearLogicSO` derivative owns one mechanism:

| Derivative | Group | Key input | Response |
|---|---|---|---|
| `ItemWearLogicTimeSO` | Thermal | hot seconds | — |
| `ItemWearLogicTimeTemperatureSO` | Thermal | hot seconds | temperature |
| `ItemWearLogicFilamentTemperatureAbrasivenessSO` | Abrasion | filament metres | abrasiveness, temperature |
| `ItemWearLogicDistanceTemperatureSO` | Motion | axis kilometres | chamber temperature |
| `ItemWearLogicTimeRpmSO` | Airflow | printing seconds | fan RPM |
| `ItemWearLogicTimeFumesSO` | Airflow | printing seconds | fumes density |
| `ItemWearLogicUsesSO` | Use | completed uses | — |
| `ItemWearLogicUsesHardnessSO` | Use | completed uses | material hardness |
| `ItemWearLogicFilamentSO` | Consumable | filament metres | spool length (physical) |

The base asset stores `ExpectedLifetime`:

* time/filament/distance/airflow parts: reference prints;
* use-based parts: uses;
* spool filament: hidden, because condition is remaining filament.

At the reference print, a part loses exactly `100 / ExpectedLifetime`
condition points.

Response curves are **relative**:

```text
response(t) = 1 + max(0, (t - partReference) / range) * effect
ratio       = response(actual) / response(referenceActual)
```

At the reference print every response ratio is 1. A `ReferenceTemperature` of
50 on the filament bearing therefore no longer bakes a hidden 3.75× into the
base rate; it only makes hotter jobs wear faster than the reference.

## Job compression

`WearTuningSO.WearWorkInfluence` (0…1) controls how much bigger/longer jobs
consume:

```text
conditionLoss = 100 / ExpectedLifetime
              × (jobAmount / referenceAmount)^WearWorkInfluence
              × responseRatio
```

* `0` = every print consumes the same lifetime fraction.
* `1` = physical proportionality.
* `0.15` = calibrated game feel.

The runtime precomputes `jobScale = jobRatio^(influence - 1)` when a job
starts. Each batch multiplies its own normalized amount by that scale, so the
sum is `jobRatio^influence`. The job ratio is driver-specific: hot seconds for
thermal, filament for nozzle, printing seconds for fans/fumes, kilometres for
motion, and filament for use-based parts.

With the accepted reference and influence 0.15:

| Driver | Fine x2 | Normal x2 | Fine x1.5 |
|---|---:|---:|---:|
| Filament/use | 4.0 | 4.1 | 4.5 |
| Thermal/motion/airflow | 3.5 | 4.2 | 3.9 |

## Multipliers

`WearTuningSO` owns:

* `MasterMultiplier` — one global playtest offset.
* `WearWorkInfluence` — size/settings compression.
* `Thermal`, `Abrasion`, `Motion`, `Airflow`, `Use`, `Tool` multipliers —
  advanced category balance only; keep at 1 unless a whole family is off.
* hard-stop condition loss and `HardStopMultiplier`.

Spool filament is physical: it uses `WearContext.Unscaled` and is never
scaled by the master multiplier.

Evaluation thresholds and the quality penalty live in `WearCondition`
(`20` low, `40` critical part, `70` sell block, `20` max quality penalty) so
the validator, hover UI and sell rules cannot drift apart.

## Runtime flow

```text
Printer job start
  → WearTuningSO.CreateContext(estimatedSeconds, estimatedFilament, axisSpeed)

Printer batch
  → WearSample { delta time, printing seconds, filament, km, temps,
                 hardness, abrasiveness, RPM, fumes }
  → PrinterWearIntegrator loops targets
      → ItemWearState.ApplyWear(sample, context)
          → ItemWearLogicSO.CalculateWear(...)
              → condition loss
```

The integrator has no `is` chains and allocates no `WearDelta` objects.
Targets under an enclosure receive `IsEnclosurePart = true`; the sample
resolves `EnclosureAware` temperature from that flag instead of
`GetComponentInParent<PrinterEnclosure>`.

## Post-process tools

Sanding paper, the sanding tool and the support cutting tool use their
existing `ItemWearLogicUsesHardnessSO` assets. A post-process **use** means
one complete cleanup of one print:

* all sanding points removed, or
* all supports cut.

Work is applied only when a sanding point or support is actually removed.
Entering post-processing or moving the cursor over already-cleaned surfaces
does not consume condition. Partial cleanup consumes the matching fraction of
a use, and hardness is read from the filament captured on the printed object,
so PLA/PETG/ABS/TPU wear the tools at different rates.

| Tool | `ExpectedLifetime` | Estimated active lifetime |
|---|---:|---:|
| Sanding paper | 25 full cleanups | ≈ 8–17 min at 20–40 s per object |
| Sanding tool | 60 full cleanups | ≈ 20–40 min at 20–40 s per object |
| Support cutting tool | 90 full cleanups | ≈ 15–38 min at 10–25 s per object |

These are game-feel budgets rather than tool-life simulations: the cheap
paper is the consumable, the steel sanding tool lasts about twice as long,
and the dedicated cutter lasts longest while still reaching zero during a
long play session.

## Authoring

Open `Tools/Manufacturing/Wear Calibration`.

1. Assign/create `Assets/SOs/Items/Wear/wear_tuning_SO.asset`.
2. Select the print profile, bunny reference object, material and settings.
3. Press **Capture reference from print profile**.
4. Press **Scan prefabs and wear assets**.
5. Set target lifetimes and press **Apply checked lifetimes**.
6. Use **Preview lifetime matrix** to check x0.5 / x1 / x1.5 / x2.

`Tools/Manufacturing/Validate Wear Setup` logs the reference and Normal/x2
preview for every part in the console. It is also callable in batch mode:

```bash
Unity -batchmode -quit -nographics -projectPath "$PWD" \
  -executeMethod Coursework_Master_Degree.Editor.Manufacturing.WearCalibrationValidation.Validate
```

The scanner reports orphan wear assets, missing logic, and prefabs with more
than one `ItemWearState`.
