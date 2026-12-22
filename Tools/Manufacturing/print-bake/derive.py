#!/usr/bin/env python3
"""Derive a full print matrix from a measured reference object and a small
calibration set for a new object.

The reference is any fully baked PrusaSlicer matrix selected as the
calibration base. For a new object we measure one-factor-at-a-time anchors
plus the base setting at every scale point, then apply the reference's
setting/scale response and the object's measured corrections. This keeps the
runtime matrix contract unchanged while reducing new-object calibration from
864 slices to 8 + scales per material.
"""

from __future__ import annotations

import copy
import math
from typing import Any, Iterable

LAYER_NAMES = ("Draft", "Normal", "Fine")
SPEED_NAMES = ("Slow", "Normal", "Fast")
INFILL_NAMES = ("None", "Grid", "Gyroid")
SUPPORTS_NAMES = ("None", "Auto")

BASE_KEY = ("Normal", "Normal", "Grid", "None")

# One-factor-at-a-time anchors at scale 1. The base is added separately.
AXIS_ANCHORS = (
    ("Draft", "Normal", "Grid", "None"),
    ("Fine", "Normal", "Grid", "None"),
    ("Normal", "Slow", "Grid", "None"),
    ("Normal", "Fast", "Grid", "None"),
    ("Normal", "Normal", "None", "None"),
    ("Normal", "Normal", "Gyroid", "None"),
    ("Normal", "Normal", "Grid", "Auto"),
)

SettingKey = tuple[str, str, str, str]
AnchorKey = tuple[str, str, str, str, float]
ScaleValue = tuple[float, float, float]
ScaleValues = list[ScaleValue]
MaterialValues = dict[SettingKey, ScaleValues]


class DeriveError(RuntimeError):
    pass


def anchor_key(
    layer: str,
    speed: str,
    infill: str,
    supports: str,
    scale: float,
) -> AnchorKey:
    return (
        _enum(layer, LAYER_NAMES, "layer"),
        _enum(speed, SPEED_NAMES, "speed"),
        _enum(infill, INFILL_NAMES, "infill"),
        _enum(supports, SUPPORTS_NAMES, "supports"),
        round(float(scale), 6),
    )


def default_anchors(
    scale_points: Iterable[float],
) -> list[dict[str, Any]]:
    scales = [round(float(value), 6) for value in scale_points]
    anchors: list[dict[str, Any]] = []

    for key in (BASE_KEY,) + AXIS_ANCHORS:
        anchors.append(
            {
                "layer": key[0],
                "speed": key[1],
                "infill": key[2],
                "supports": key[3],
                "scale": 1.0,
            }
        )

    for scale in scales:
        if abs(scale - 1.0) <= 1e-6:
            continue
        anchors.append(
            {
                "layer": BASE_KEY[0],
                "speed": BASE_KEY[1],
                "infill": BASE_KEY[2],
                "supports": BASE_KEY[3],
                "scale": scale,
            }
        )

    unique: dict[AnchorKey, dict[str, Any]] = {}

    for anchor in anchors:
        key = anchor_key(
            anchor["layer"],
            anchor["speed"],
            anchor["infill"],
            anchor["supports"],
            anchor["scale"],
        )
        unique[key] = anchor

    return [unique[key] for key in sorted(unique)]


def normalize_anchors(
    value: Any,
    scale_points: Iterable[float],
) -> list[dict[str, Any]]:
    if value is None:
        return default_anchors(scale_points)

    if not isinstance(value, list) or not value:
        raise DeriveError("calibrationAnchors must be a non-empty list.")

    anchors: list[dict[str, Any]] = []

    for index, anchor in enumerate(value):
        if not isinstance(anchor, dict):
            raise DeriveError(f"calibrationAnchors[{index}] must be an object.")

        key = anchor_key(
            str(anchor.get("layer", "")),
            str(anchor.get("speed", "")),
            str(anchor.get("infill", "")),
            str(anchor.get("supports", "")),
            float(anchor.get("scale", 1.0)),
        )
        anchors.append(
            {
                "layer": key[0],
                "speed": key[1],
                "infill": key[2],
                "supports": key[3],
                "scale": key[4],
            }
        )

    return anchors


def index_object(
    object_entry: dict[str, Any],
) -> dict[str, dict[SettingKey, dict[str, Any]]]:
    result: dict[str, dict[SettingKey, dict[str, Any]]] = {}

    for material in object_entry.get("materials", []):
        name = str(material.get("material", "")).upper()
        entries: dict[SettingKey, dict[str, Any]] = {}

        for entry in material.get("entries", []):
            key = (
                _enum(str(entry.get("layer", "")), LAYER_NAMES, "layer"),
                _enum(str(entry.get("speed", "")), SPEED_NAMES, "speed"),
                _enum(str(entry.get("infill", "")), INFILL_NAMES, "infill"),
                _enum(str(entry.get("supports", "")), SUPPORTS_NAMES, "supports"),
            )
            entries[key] = entry

        result[name] = entries

    return result


def scale_index(scale_points: list[float], scale: float) -> int:
    for index, candidate in enumerate(scale_points):
        if abs(float(candidate) - float(scale)) <= 1e-6:
            return index
    raise DeriveError(
        f"Scale {scale} is not one of the profile scale points "
        f"{scale_points}."
    )


def value_at(
    indexed: dict[str, dict[SettingKey, dict[str, Any]]],
    material: str,
    key: SettingKey,
    scale_points: list[float],
    scale: float,
) -> tuple[float, float, float]:
    entries = indexed.get(material)
    if entries is None:
        raise DeriveError(f"Reference is missing material {material}.")

    entry = entries.get(key)
    if entry is None:
        raise DeriveError(
            f"Reference is missing {material}/" + "/".join(key) + "."
        )

    index = scale_index(scale_points, scale)
    seconds = entry.get("seconds")
    meters = entry.get("filamentMeters")
    toolpath_meters = entry.get("toolpathMeters")

    if (
        not isinstance(seconds, list)
        or not isinstance(meters, list)
        or not isinstance(toolpath_meters, list)
        or index >= len(seconds)
        or index >= len(meters)
        or index >= len(toolpath_meters)
    ):
        raise DeriveError(
            f"Reference scale array is incomplete for {material}/" +
            "/".join(key) + ". Re-bake the reference profile with " +
            "toolpathMeters."
        )

    return (
        float(seconds[index]),
        float(meters[index]),
        float(toolpath_meters[index]),
    )


def scale_values_at(
    indexed: dict[str, dict[SettingKey, dict[str, Any]]],
    material: str,
    key: SettingKey,
    scale_points: list[float],
) -> ScaleValues:
    return [
        value_at(indexed, material, key, scale_points, scale)
        for scale in scale_points
    ]


def feature_vector(
    key: SettingKey,
    scale: float,
) -> list[float]:
    return [
        LAYER_NAMES.index(key[0]) / 2.0,
        SPEED_NAMES.index(key[1]) / 2.0,
        INFILL_NAMES.index(key[2]) / 2.0,
        1.0 if key[3] == "Auto" else 0.0,
        abs(math.log(max(float(scale), 1e-6))) / math.log(2.0),
    ]


def feature_distance(
    a_key: SettingKey,
    a_scale: float,
    b_key: SettingKey,
    b_scale: float,
) -> float:
    a = feature_vector(a_key, a_scale)
    b = feature_vector(b_key, b_scale)
    return math.sqrt(sum((x - y) ** 2 for x, y in zip(a, b)))


def derive_object(
    reference_object: dict[str, Any],
    target_object: dict[str, Any],
    materials: list[str],
    measured: dict[str, dict[AnchorKey, tuple[float, float, float]]],
    scale_points: list[float],
    anchors: list[dict[str, Any]],
    reference_object_id: str,
) -> dict[str, Any]:
    """Build one derived object entry in the profile JSON shape."""

    reference_index = index_object(reference_object)
    measured_materials = [
        material for material in materials
        if measured.get(material)
    ]

    if not measured_materials:
        raise DeriveError("No calibration material measurements were supplied.")

    base_material = "PLA" if "PLA" in measured_materials else measured_materials[0]
    derived: dict[str, list[dict[str, Any]]] = {}
    base_values: MaterialValues | None = None

    for material in materials:
        if material in measured:
            values = derive_material(
                reference_index,
                material,
                measured[material],
                scale_points,
            )
            derived[material] = material_entries(values, scale_points)

            if material == base_material:
                base_values = values
            continue

        if base_values is None:
            base_values = derive_material(
                reference_index,
                base_material,
                measured[base_material],
                scale_points,
            )

        values = transfer_material(
            reference_index,
            base_material,
            material,
            base_values,
            scale_points,
        )
        derived[material] = material_entries(values, scale_points)

    result = copy.deepcopy(target_object)
    result["source"] = "calibrated"
    result["referenceObjectId"] = reference_object_id
    result["anchors"] = anchors
    result["materials"] = [
        {
            "material": material,
            "entries": derived[material],
        }
        for material in materials
    ]
    return result


def derive_material(
    reference_index: dict[str, dict[SettingKey, dict[str, Any]]],
    material: str,
    anchors: dict[AnchorKey, tuple[float, float, float]],
    scale_points: list[float],
) -> MaterialValues:
    base_anchor = anchor_key(*BASE_KEY, 1.0)

    if base_anchor not in anchors:
        raise DeriveError(
            f"{material}: missing base calibration anchor " +
            f"{BASE_KEY} at scale 1."
        )

    base_object = anchors[base_anchor]
    base_reference = value_at(
        reference_index,
        material,
        BASE_KEY,
        scale_points,
        1.0,
    )

    if (
        base_object[0] <= 0.0
        or base_object[1] <= 0.0
        or base_object[2] <= 0.0
    ):
        raise DeriveError(f"{material}: base anchor is not positive.")

    axis_names = ("layer", "speed", "infill", "supports")
    axis_corrections: dict[int, dict[str, tuple[float, float, float]]] = {}

    for axis_index, _ in enumerate(axis_names):
        values: dict[str, tuple[float, float, float]] = {}

        for anchor, object_value in anchors.items():
            if abs(anchor[4] - 1.0) > 1e-6:
                continue
            if anchor[:4] == BASE_KEY:
                continue
            if any(
                anchor[i] != BASE_KEY[i]
                for i in range(4)
                if i != axis_index
            ):
                continue

            reference_value = value_at(
                reference_index,
                material,
                anchor[:4],
                scale_points,
                1.0,
            )
            values[anchor[axis_index]] = (
                (object_value[0] / base_object[0]) /
                (reference_value[0] / base_reference[0]),
                (object_value[1] / base_object[1]) /
                (reference_value[1] / base_reference[1]),
                (object_value[2] / base_object[2]) /
                (reference_value[2] / base_reference[2]),
            )

        axis_corrections[axis_index] = values

    scale_corrections: dict[float, tuple[float, float, float]] = {}

    for scale in scale_points:
        object_value = anchors.get(anchor_key(*BASE_KEY, scale))
        if object_value is None:
            raise DeriveError(
                f"{material}: missing base anchor at scale {scale}."
            )
        reference_value = value_at(
            reference_index,
            material,
            BASE_KEY,
            scale_points,
            scale,
        )
        scale_corrections[round(float(scale), 6)] = (
            (object_value[0] / base_object[0]) /
            (reference_value[0] / base_reference[0]),
            (object_value[1] / base_object[1]) /
            (reference_value[1] / base_reference[1]),
            (object_value[2] / base_object[2]) /
            (reference_value[2] / base_reference[2]),
        )

    result: MaterialValues = {}
    base_tuple = list(BASE_KEY)

    for layer in LAYER_NAMES:
        for speed in SPEED_NAMES:
            for infill in INFILL_NAMES:
                for supports in SUPPORTS_NAMES:
                    target = (layer, speed, infill, supports)
                    reference_target = value_at(
                        reference_index,
                        material,
                        target,
                        scale_points,
                        1.0,
                    )
                    seconds = base_object[0] * reference_target[0] / base_reference[0]
                    meters = base_object[1] * reference_target[1] / base_reference[1]
                    toolpath_meters = (
                        base_object[2] *
                        reference_target[2] /
                        base_reference[2]
                    )

                    for axis_index, axis_value in enumerate(target):
                        if axis_value == base_tuple[axis_index]:
                            continue
                        correction = axis_corrections[axis_index].get(axis_value)
                        if correction is None:
                            continue
                        seconds *= correction[0]
                        meters *= correction[1]
                        toolpath_meters *= correction[2]

                    reference_scale = scale_values_at(
                        reference_index,
                        material,
                        target,
                        scale_points,
                    )
                    reference_at_one = value_at(
                        reference_index,
                        material,
                        target,
                        scale_points,
                        1.0,
                    )
                    serialized: ScaleValues = []

                    for index, scale in enumerate(scale_points):
                        scale_correction = scale_corrections[
                            round(float(scale), 6)
                        ]
                        serialized.append(
                            (
                                seconds *
                                (reference_scale[index][0] /
                                 reference_at_one[0]) *
                                scale_correction[0],
                                meters *
                                (reference_scale[index][1] /
                                 reference_at_one[1]) *
                                scale_correction[1],
                                toolpath_meters *
                                (reference_scale[index][2] /
                                 reference_at_one[2]) *
                                scale_correction[2],
                            )
                        )

                    result[target] = serialized

    residuals: list[
        tuple[SettingKey, float, float, float, float]
    ] = []

    for anchor, actual in anchors.items():
        key = anchor[:4]
        scale = anchor[4]
        try:
            raw = result[key][scale_index(scale_points, scale)]
        except (KeyError, DeriveError):
            continue

        if (
            actual[0] <= 0.0
            or actual[1] <= 0.0
            or actual[2] <= 0.0
            or raw[0] <= 0.0
            or raw[1] <= 0.0
            or raw[2] <= 0.0
        ):
            continue

        residuals.append(
            (
                key,
                scale,
                math.log(actual[0] / raw[0]),
                math.log(actual[1] / raw[1]),
                math.log(actual[2] / raw[2]),
            )
        )

    if not residuals:
        return result

    final: MaterialValues = {}

    for target, values in result.items():
        corrected: ScaleValues = []

        for index, scale in enumerate(scale_points):
            exact = None
            weighted_time = 0.0
            weighted_meters = 0.0
            weighted_toolpath = 0.0
            total_weight = 0.0

            for (
                key,
                anchor_scale,
                residual_time,
                residual_meters,
                residual_toolpath,
            ) in residuals:
                distance = feature_distance(
                    target,
                    scale,
                    key,
                    anchor_scale,
                )

                if distance <= 1e-9:
                    exact = (
                        residual_time,
                        residual_meters,
                        residual_toolpath,
                    )
                    break

                weight = 1.0 / (distance * distance + 0.05)
                weighted_time += weight * residual_time
                weighted_meters += weight * residual_meters
                weighted_toolpath += weight * residual_toolpath
                total_weight += weight

            if exact is not None:
                residual_time, residual_meters, residual_toolpath = exact
            elif total_weight > 0.0:
                residual_time = weighted_time / total_weight
                residual_meters = weighted_meters / total_weight
                residual_toolpath = weighted_toolpath / total_weight
            else:
                residual_time = 0.0
                residual_meters = 0.0
                residual_toolpath = 0.0

            corrected.append(
                (
                    values[index][0] * math.exp(residual_time),
                    values[index][1] * math.exp(residual_meters),
                    values[index][2] * math.exp(residual_toolpath),
                )
            )

        final[target] = corrected

    return final


def transfer_material(
    reference_index: dict[str, dict[SettingKey, dict[str, Any]]],
    base_material: str,
    material: str,
    base_values: MaterialValues,
    scale_points: list[float],
) -> MaterialValues:
    result: MaterialValues = {}

    for target, base_values_by_scale in base_values.items():
        reference_base = scale_values_at(
            reference_index,
            base_material,
            target,
            scale_points,
        )
        reference_target = scale_values_at(
            reference_index,
            material,
            target,
            scale_points,
        )
        serialized: ScaleValues = []

        for index, (
            base_seconds,
            base_meters,
            base_toolpath,
        ) in enumerate(base_values_by_scale):
            serialized.append(
                (
                    base_seconds *
                    reference_target[index][0] /
                    reference_base[index][0],
                    base_meters *
                    reference_target[index][1] /
                    reference_base[index][1],
                    base_toolpath *
                    reference_target[index][2] /
                    reference_base[index][2],
                )
            )

        result[target] = serialized

    return result


def material_entries(
    values: MaterialValues,
    scale_points: list[float],
) -> list[dict[str, Any]]:
    entries: list[dict[str, Any]] = []

    for layer in LAYER_NAMES:
        for speed in SPEED_NAMES:
            for infill in INFILL_NAMES:
                for supports in SUPPORTS_NAMES:
                    key = (layer, speed, infill, supports)
                    values_by_scale = values[key]
                    entries.append(
                        {
                            "layer": layer,
                            "speed": speed,
                            "infill": infill,
                            "supports": supports,
                            "seconds": [
                                round(value[0], 3)
                                for value in values_by_scale
                            ],
                            "filamentMeters": [
                                round(value[1], 6)
                                for value in values_by_scale
                            ],
                            "toolpathMeters": [
                                round(value[2], 6)
                                for value in values_by_scale
                            ],
                        }
                    )

    return entries


def _enum(value: str, allowed: Iterable[str], label: str) -> str:
    for candidate in allowed:
        if candidate.lower() == str(value).lower():
            return candidate
    raise DeriveError(f"Invalid {label} '{value}'.")
