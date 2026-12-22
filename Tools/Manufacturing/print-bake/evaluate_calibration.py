#!/usr/bin/env python3
"""Reproduce the chapter 4 evaluation of calibrated print estimates.

The script reads the shipped ``.printprofile`` and uses the same
``derive.py`` implementation as the bake pipeline.  It does not modify the
profile and does not call PrusaSlicer: the full profile is the ground truth.

Series:
  A. Calibrated derivation accuracy for non-reference full objects.
  B. Scale interpolation accuracy (leave-one-scale-out).
  C. Calibration cost and profile statistics.
  D. Anchor ablation.

Usage:
  python3 Tools/Manufacturing/print-bake/evaluate_calibration.py \
      --profile Assets/SOs/Printing/Printers/Prusa_MK4S/Prusa_MK4S.printprofile \
      --out Pictures/ch4-results

The reference is taken from ``--reference``, the profile's calibration
metadata, or the matching printer config's ``referenceObjectId``.
"""

from __future__ import annotations

import argparse
import csv
import json
import math
import statistics
import sys
from pathlib import Path
from typing import Any

import bake
import derive

METRIC_FIELDS = ("seconds", "filamentMeters", "toolpathMeters")
METRIC_NAMES = {
    "seconds": "time",
    "filamentMeters": "filament",
    "toolpathMeters": "toolpath",
}


def percentile(values: list[float], q: float) -> float:
    """Linear-interpolated percentile, q in [0, 1]."""

    if not values:
        return 0.0

    ordered = sorted(values)
    position = q * (len(ordered) - 1)
    lower = int(math.floor(position))
    upper = int(math.ceil(position))

    if lower == upper:
        return ordered[lower]

    weight = position - lower
    return ordered[lower] * (1.0 - weight) + ordered[upper] * weight


def describe(rows: list[dict[str, Any]], metric: str) -> dict[str, float]:
    selected = [row for row in rows if row["metric"] == metric]

    if not selected:
        return {
            "n": 0,
            "mape": 0.0,
            "median": 0.0,
            "mae": 0.0,
            "p95": 0.0,
            "max": 0.0,
            "bias": 0.0,
            "stdev": 0.0,
        }

    apes = [row["ape"] for row in selected]
    signed = [row["signed"] for row in selected]
    absolute = [row["abs"] for row in selected]

    return {
        "n": len(selected),
        "mape": statistics.mean(apes),
        "median": statistics.median(apes),
        "mae": statistics.mean(absolute),
        "p95": percentile(apes, 0.95),
        "max": max(apes),
        "bias": statistics.mean(signed),
        "stdev": statistics.pstdev(apes),
    }


def compare(
    actual: dict[str, Any],
    derived: dict[str, Any],
    materials: list[str],
    scales: list[float],
) -> list[dict[str, Any]]:
    actual_index = derive.index_object(actual)
    derived_index = derive.index_object(derived)
    rows: list[dict[str, Any]] = []

    for material in materials:
        for key, actual_entry in actual_index[material].items():
            for scale_index, scale in enumerate(scales):
                for field in METRIC_FIELDS:
                    actual_value = float(actual_entry[field][scale_index])
                    derived_value = float(derived_index[material][key][field][scale_index])
                    rows.append(
                        {
                            "objectId": actual.get("objectId", ""),
                            "material": material,
                            "layer": key[0],
                            "speed": key[1],
                            "infill": key[2],
                            "supports": key[3],
                            "scale": scale,
                            "metric": METRIC_NAMES[field],
                            "actual": actual_value,
                            "derived": derived_value,
                            "abs": abs(derived_value - actual_value),
                            "ape": abs(derived_value - actual_value)
                            / actual_value
                            * 100.0,
                            "signed": (derived_value - actual_value)
                            / actual_value
                            * 100.0,
                        }
                    )

    return rows


def measured_from_full(
    target: dict[str, Any],
    anchors: list[dict[str, Any]],
    materials: list[str],
    scales: list[float],
) -> dict[str, dict[tuple[str, str, str, str, float], tuple[float, float, float]]]:
    index = derive.index_object(target)
    measured: dict[
        str,
        dict[tuple[str, str, str, str, float], tuple[float, float, float]],
    ] = {}

    for material in materials:
        material_values: dict[
            tuple[str, str, str, str, float],
            tuple[float, float, float],
        ] = {}

        for anchor in anchors:
            key = (
                anchor["layer"],
                anchor["speed"],
                anchor["infill"],
                anchor["supports"],
            )
            entry = index[material][key]
            scale_index = derive.scale_index(scales, anchor["scale"])
            material_values[
                derive.anchor_key(*key, anchor["scale"])
            ] = (
                float(entry["seconds"][scale_index]),
                float(entry["filamentMeters"][scale_index]),
                float(entry["toolpathMeters"][scale_index]),
            )

        measured[material] = material_values

    return measured


def grouped(
    rows: list[dict[str, Any]],
    key: str,
    materials: list[str],
    scales: list[float],
) -> dict[str, dict[str, dict[str, float]]]:
    values = sorted({row[key] for row in rows})
    result: dict[str, dict[str, dict[str, float]]] = {}

    for value in values:
        subset = [row for row in rows if row[key] == value]
        result[str(value)] = {
            metric: describe(subset, metric)
            for metric in ("time", "filament", "toolpath")
        }

    return result


def bracket(points: list[tuple[float, float]], scale: float) -> tuple[
    tuple[float, float],
    tuple[float, float],
]:
    ordered = sorted(points)

    if scale <= ordered[0][0]:
        return ordered[0], ordered[1]

    if scale >= ordered[-1][0]:
        return ordered[-2], ordered[-1]

    for index in range(len(ordered) - 1):
        if ordered[index][0] <= scale <= ordered[index + 1][0]:
            return ordered[index], ordered[index + 1]

    return ordered[-2], ordered[-1]


def loglog_predict(points: list[tuple[float, float]], scale: float) -> float:
    (s0, v0), (s1, v1) = bracket(points, scale)
    slope = math.log(v1 / v0) / math.log(s1 / s0)
    return v0 * math.exp(slope * math.log(scale / s0))


def linear_predict(points: list[tuple[float, float]], scale: float) -> float:
    (s0, v0), (s1, v1) = bracket(points, scale)
    return v0 + (v1 - v0) * (scale - s0) / (s1 - s0)


def power_predict(points: list[tuple[float, float]], scale: float) -> float:
    xs = [math.log(s) for s, _ in points]
    ys = [math.log(v) for _, v in points]
    count = len(xs)
    mean_x = sum(xs) / count
    mean_y = sum(ys) / count
    denominator = sum((x - mean_x) ** 2 for x in xs)

    if denominator <= 0.0:
        return points[0][1]

    slope = sum(
        (x - mean_x) * (y - mean_y) for x, y in zip(xs, ys)
    ) / denominator
    intercept = mean_y - slope * mean_x
    return math.exp(intercept + slope * math.log(scale))


def scale_series(
    profile: dict[str, Any],
    materials: list[str],
    scales: list[float],
) -> dict[str, Any]:
    methods = {
        "loglog": loglog_predict,
        "linear": linear_predict,
        "power": power_predict,
    }
    objects: dict[str, Any] = {}

    for obj in profile["objects"]:
        object_id = obj["objectId"]
        index = derive.index_object(obj)
        rows: list[dict[str, Any]] = []

        for material in materials:
            for key, entry in index[material].items():
                for field in METRIC_FIELDS:
                    values = entry[field]
                    for held_index, held_scale in enumerate(scales):
                        remaining = [
                            (scales[i], float(values[i]))
                            for i in range(len(scales))
                            if i != held_index
                        ]

                        for method_name, method in methods.items():
                            predicted = method(remaining, held_scale)
                            actual = float(values[held_index])
                            rows.append(
                                {
                                    "material": material,
                                    "layer": key[0],
                                    "speed": key[1],
                                    "infill": key[2],
                                    "supports": key[3],
                                    "metric": METRIC_NAMES[field],
                                    "scale": held_scale,
                                    "method": method_name,
                                    "actual": actual,
                                    "predicted": predicted,
                                    "ape": abs(predicted - actual) / actual * 100.0,
                                }
                            )

        by_scale: dict[str, Any] = {}

        for scale in scales:
            scale_rows = [row for row in rows if row["scale"] == scale]
            by_scale[str(scale)] = {
                method: {
                    metric: describe(
                        [
                            {
                                "metric": row["metric"],
                                "ape": row["ape"],
                                "signed": 0.0,
                                "abs": abs(row["predicted"] - row["actual"]),
                            }
                            for row in scale_rows
                            if row["method"] == method
                        ],
                        metric,
                    )
                    for metric in ("time", "filament", "toolpath")
                }
                for method in methods
            }

        by_method: dict[str, Any] = {}

        for method in methods:
            method_rows = [row for row in rows if row["method"] == method]
            by_method[method] = {
                metric: describe(
                    [
                        {
                            "metric": row["metric"],
                            "ape": row["ape"],
                            "signed": 0.0,
                            "abs": abs(row["predicted"] - row["actual"]),
                        }
                        for row in method_rows
                    ],
                    metric,
                )
                for metric in ("time", "filament", "toolpath")
            }

        objects[object_id] = {
            "byScale": by_scale,
            "byMethod": by_method,
        }

    return objects


def summarize_ablation(
    objects: dict[str, Any],
    full: dict[str, Any],
    anchors: list[dict[str, Any]],
    materials: list[str],
    scales: list[float],
    target_ids: list[str],
    reference_id: str,
) -> dict[str, Any]:
    base_key = derive.BASE_KEY
    axis_anchors = [
        anchor
        for anchor in anchors
        if abs(anchor["scale"] - 1.0) <= 1e-9
        and (anchor["layer"], anchor["speed"], anchor["infill"], anchor["supports"])
        != base_key
    ]
    result: dict[str, Any] = {}

    for target in objects["objects"]:
        object_id = target["objectId"]

        if object_id not in target_ids:
            continue

        variants: list[dict[str, Any]] = []
        full_stats = full["objects"][object_id]["overall"]
        variants.append(
            {
                "variant": "all anchors",
                "removed": "",
                "timeMape": full_stats["time"]["mape"],
                "filamentMape": full_stats["filament"]["mape"],
                "toolpathMape": full_stats["toolpath"]["mape"],
                "timeMax": full_stats["time"]["max"],
            }
        )

        for removed in axis_anchors:
            kept = [anchor for anchor in anchors if anchor != removed]
            measured = measured_from_full(target, kept, materials, scales)
            derived = derive.derive_object(
                objects["reference"],
                target,
                materials,
                measured,
                scales,
                kept,
                reference_id,
            )
            rows = compare(target, derived, materials, scales)
            variant = {
                "variant": (
                    f"{removed['layer']}/{removed['speed']}/"
                    f"{removed['infill']}/{removed['supports']}"
                ),
                "removed": (
                    f"{removed['layer']}/{removed['speed']}/"
                    f"{removed['infill']}/{removed['supports']}"
                ),
            }
            for metric in ("time", "filament", "toolpath"):
                variant[f"{metric}Mape"] = describe(rows, metric)["mape"]
            variant["timeMax"] = describe(rows, "time")["max"]
            variants.append(variant)

        result[object_id] = variants

    return result


def require_full_reference(
    objects: dict[str, Any],
    object_id: str,
) -> str:
    obj = objects[object_id]
    source = str(obj.get("source", "full")).strip().lower()

    if source != "full":
        raise SystemExit(
            f"Reference object {object_id} is not a full matrix "
            f"(source={source or 'unknown'})."
        )

    return object_id


def resolve_reference_id(
    profile: dict[str, Any],
    objects: dict[str, Any],
    explicit: str | None,
) -> str:
    if explicit:
        if explicit not in objects:
            raise SystemExit(f"Reference object {explicit} is missing.")
        return require_full_reference(objects, explicit)

    calibration = profile.get("calibration") or {}
    configured = calibration.get("referenceObjectId")

    if configured and str(configured) in objects:
        return require_full_reference(objects, str(configured))

    errors: list[str] = []
    configs = bake.load_printers([], errors)
    printer_id = str(profile.get("printerId", ""))

    for config in configs:
        if str(config.get("id", "")) != printer_id:
            continue
        candidate = str(config.get("referenceObjectId", ""))
        if candidate and candidate in objects:
            return require_full_reference(objects, candidate)

    raise SystemExit(
        "Could not determine the reference object from the profile or " +
        "printer config; pass --reference <objectId>."
    )


def resolve_target_ids(
    objects: dict[str, Any],
    reference_id: str,
    explicit: str | None,
) -> list[str]:
    if explicit:
        target_ids = [
            part.strip()
            for part in explicit.split(",")
            if part.strip()
        ]
        for object_id in target_ids:
            if object_id not in objects:
                raise SystemExit(f"Target object {object_id} is missing.")
            if object_id == reference_id:
                raise SystemExit(
                    f"Target object {object_id} is the reference."
                )
        if not target_ids:
            raise SystemExit("--targets did not name any objects.")
        return target_ids

    target_ids = [
        object_id
        for object_id, obj in objects.items()
        if object_id != reference_id
        and str(obj.get("source", "full")).lower() == "full"
    ]
    if not target_ids:
        raise SystemExit(
            "No full non-reference target objects were found; pass " +
            "--targets <objectId,...>."
        )
    return target_ids


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--profile",
        type=Path,
        default=(
            bake.repo_root()
            / "Assets/SOs/Printing/Printers/Prusa_MK4S/"
            "Prusa_MK4S.printprofile"
        ),
        help="Path to the full .printprofile used as ground truth.",
    )
    parser.add_argument(
        "--out",
        type=Path,
        default=bake.repo_root() / "Pictures/ch4-results",
        help="Directory for JSON/CSV outputs.",
    )
    parser.add_argument(
        "--reference",
        help="Full object id used as the calibration reference.",
    )
    parser.add_argument(
        "--targets",
        help="Comma-separated full object ids to evaluate; defaults to all " +
        "non-reference full objects.",
    )
    parser.add_argument(
        "--cache",
        type=Path,
        help="Optional bake cache JSON path for series C statistics.",
    )
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)

    profile = json.loads(args.profile.read_text(encoding="utf-8"))
    scales = [float(value) for value in profile["scalePoints"]]
    materials = [str(value).upper() for value in profile["materials"]]
    objects = {
        obj["objectId"]: obj for obj in profile["objects"]
    }
    reference_id = resolve_reference_id(profile, objects, args.reference)
    target_ids = resolve_target_ids(objects, reference_id, args.targets)
    reference = objects[reference_id]
    anchors = derive.default_anchors(scales)
    results: dict[str, Any] = {
        "profile": {
            "path": str(args.profile),
            "schemaVersion": profile.get("schemaVersion"),
            "printerId": profile.get("printerId"),
            "generatedAtUtc": profile.get("generatedAtUtc"),
            "prusaSlicerVersion": profile.get("prusaSlicerVersion"),
            "scalePoints": scales,
            "materials": materials,
            "objectCount": len(objects),
            "objects": list(objects),
            "cells": len(objects) * len(materials) * 54 * len(scales),
        },
        "anchors": anchors,
        "seriesA": {"objects": {}},
        "seriesB": {},
        "seriesD": {},
    }

    for object_id in target_ids:
        target = objects[object_id]
        measured = measured_from_full(target, anchors, materials, scales)
        derived = derive.derive_object(
            reference,
            target,
            materials,
            measured,
            scales,
            anchors,
            reference_id,
        )
        rows = compare(target, derived, materials, scales)
        full_stats = {
            metric: describe(rows, metric)
            for metric in ("time", "filament", "toolpath")
        }
        results["seriesA"]["objects"][object_id] = {
            "overall": full_stats,
            "byMaterial": grouped(rows, "material", materials, scales),
            "byScale": grouped(rows, "scale", materials, scales),
            "byLayer": grouped(rows, "layer", materials, scales),
            "bySpeed": grouped(rows, "speed", materials, scales),
            "byInfill": grouped(rows, "infill", materials, scales),
            "bySupports": grouped(rows, "supports", materials, scales),
        }

        with (args.out / f"ch4-cells-{object_id}.csv").open(
            "w",
            newline="",
            encoding="utf-8",
        ) as handle:
            writer = csv.DictWriter(handle, fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)

    # Baselines: reference matrix as-is, and a base-cell-only calibration.
    base_anchors = [
        anchor
        for anchor in anchors
        if abs(anchor["scale"] - 1.0) > 1e-9
        or (
            anchor["layer"],
            anchor["speed"],
            anchor["infill"],
            anchor["supports"],
        )
        == derive.BASE_KEY
    ]
    results["baselines"] = {}

    for object_id in target_ids:
        target = objects[object_id]
        reference_rows = compare(target, reference, materials, scales)
        base_measured = measured_from_full(
            target,
            base_anchors,
            materials,
            scales,
        )
        base_derived = derive.derive_object(
            reference,
            target,
            materials,
            base_measured,
            scales,
            base_anchors,
            reference_id,
        )
        base_rows = compare(target, base_derived, materials, scales)
        results["baselines"][object_id] = {
            "referenceOnly": {
                metric: describe(reference_rows, metric)
                for metric in ("time", "filament", "toolpath")
            },
            "baseOnly": {
                metric: describe(base_rows, metric)
                for metric in ("time", "filament", "toolpath")
            },
            "fullAnchors": results["seriesA"]["objects"][object_id]["overall"],
        }

    results["seriesB"] = scale_series(profile, materials, scales)
    results["seriesD"] = summarize_ablation(
        {"objects": list(objects.values()), "reference": reference},
        {
            "objects": {
                object_id: results["seriesA"]["objects"][object_id]
                for object_id in target_ids
            }
        },
        anchors,
        materials,
        scales,
        target_ids,
        reference_id,
    )

    # Series C: nominal cost and profile size.  The cache is optional and
    # environment-specific, so only count current-format entries if present.
    profile_bytes = args.profile.stat().st_size
    printer_id = str(profile.get("printerId", ""))
    cache_path = (
        args.cache
        if args.cache is not None
        else bake.pipeline_dir() / ".cache" / f"{printer_id}.json"
    )
    layer_heights = [
        float(value) for value in profile.get("layerHeightsMm", [])
    ]
    cache_entries = None

    if cache_path.is_file():
        try:
            cache = json.loads(cache_path.read_text(encoding="utf-8"))
            cache_entries = sum(
                1
                for key in cache
                if bake.is_current_cache_key(
                    str(key),
                    layer_heights,
                    scales,
                )
            )
        except (ValueError, OSError):
            cache_entries = None

    results["seriesC"] = {
        "cellsPerObject": len(materials) * 54 * len(scales),
        "anchorsPerMaterial": len(anchors),
        "anchorsPerObject": len(anchors) * len(materials),
        "nominalReduction": (
            len(materials) * 54 * len(scales)
            / (len(anchors) * len(materials))
        ),
        "fullSlicesAllObjects": (
            len(objects) * len(materials) * 54 * len(scales)
        ),
        "calibratedSlicesTargetObjects": (
            len(target_ids) * len(anchors) * len(materials)
        ),
        "profileBytes": profile_bytes,
        "cacheCurrentFormatEntries": cache_entries,
        "runtimeLookups": (
            "dictionary lookup by ObjectToPrintMetaSO and ItemType; "
            "three log-log samples over the scale array"
        ),
    }

    args.out.mkdir(parents=True, exist_ok=True)
    (args.out / "ch4-results.json").write_text(
        json.dumps(results, indent=2, ensure_ascii=False),
        encoding="utf-8",
    )

    print(f"Profile: {args.profile}")
    print(f"Cells: {results['profile']['cells']}")
    print(f"Anchors per object: {results['seriesC']['anchorsPerObject']}")
    print(f"Nominal reduction: {results['seriesC']['nominalReduction']:.2f}x")
    print(f"Profile bytes: {profile_bytes}")
    print(f"Cache entries (current format): {cache_entries}")

    for object_id in target_ids:
        stats = results["seriesA"]["objects"][object_id]["overall"]
        print(
            f"{object_id}: time MAPE {stats['time']['mape']:.2f}%, "
            f"filament MAPE {stats['filament']['mape']:.2f}%, "
            f"toolpath MAPE {stats['toolpath']['mape']:.2f}%"
        )

    return 0


if __name__ == "__main__":
    sys.exit(main())
