#!/usr/bin/env python3
"""Unit tests for the offline print-profile bake pipeline.

Run from the repository root:
  python3 -m unittest discover -s Tools/Manufacturing/print-bake/tests -v
"""

from __future__ import annotations

import argparse
import contextlib
import hashlib
import io
import json
import os
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

PIPELINE_DIR = Path(__file__).resolve().parents[1]
if str(PIPELINE_DIR) not in sys.path:
    sys.path.insert(0, str(PIPELINE_DIR))

import bake  # noqa: E402
import derive  # noqa: E402


SPEEDS = ("slow", "normal", "fast")


def make_job(
    object_id: str,
    object_hash: str = "object-hash",
    *,
    printer_profile_hash: str = "profile-hash",
    slicer_version: str = "2.9.7",
    material: str = "PLA",
    layer_mm: float = 0.2,
    scale: float = 1.0,
) -> bake.Job:
    return bake.Job(
        object_id=object_id,
        object_hash=object_hash,
        stl_path=Path("/tmp/object.stl"),
        slicer_version=slicer_version,
        material=material,
        speed="normal",
        profile_path=Path("/tmp/profile.ini"),
        profile_hash=printer_profile_hash,
        layer_name="Normal",
        layer_mm=layer_mm,
        infill_name="Grid",
        pattern="grid",
        density_percent=15.0,
        supports_name="None",
        supports_enabled=False,
        scale=scale,
        scale_index=0,
    )


def add_material_profile(
    config: dict,
    printer_id: str,
    material: str,
    ini_dir: Path,
) -> None:
    for speed in SPEEDS:
        ini = ini_dir / f"{printer_id}_{material}_{speed}.ini"
        ini.write_text("[print]\n", encoding="utf-8")
        config["profiles"].append(
            {
                "material": material,
                "speed": speed,
                "ini": str(ini),
            }
        )


def make_config(
    printer_id: str,
    material: str,
    output: Path,
    ini_dir: Path,
) -> dict:
    profiles = []
    for speed in SPEEDS:
        ini = ini_dir / f"{printer_id}_{material}_{speed}.ini"
        ini.write_text("[print]\n", encoding="utf-8")
        profiles.append(
            {
                "material": material,
                "speed": speed,
                "ini": str(ini),
            }
        )
    return {
        "id": printer_id,
        "displayName": printer_id,
        "output": str(output),
        "referenceObjectId": "object_ref",
        "layerHeightsMm": [0.28, 0.2, 0.12],
        "infill": [
            {"preset": "none", "pattern": "grid", "densityPercent": 0},
            {"preset": "grid", "pattern": "grid", "densityPercent": 15},
            {"preset": "gyroid", "pattern": "gyroid", "densityPercent": 15},
        ],
        "scalePoints": [0.25, 0.5, 1.0, 2.0],
        "profiles": profiles,
    }


def make_object(object_id: str, source: str = "full") -> dict:
    return {
        "objectId": object_id,
        "modelHash": f"hash-{object_id}",
        "supportsRequired": False,
        "source": source,
    }


def synthetic_object(
    object_id: str,
    materials: list[str],
    scales: list[float],
    *,
    layer_factors: dict[str, float] | None = None,
    speed_factors: dict[str, float] | None = None,
    infill_factors: dict[str, float] | None = None,
    support_factors: dict[str, float] | None = None,
    scale_exponent: float = 2.0,
) -> dict:
    layer_factors = layer_factors or {"Draft": 0.7, "Normal": 1.0, "Fine": 1.4}
    speed_factors = speed_factors or {"Slow": 1.5, "Normal": 1.0, "Fast": 0.8}
    infill_factors = infill_factors or {"None": 0.85, "Grid": 1.0, "Gyroid": 1.15}
    support_factors = support_factors or {"None": 1.0, "Auto": 1.2}
    material_results = []

    for material_index, material in enumerate(materials):
        material_factor = 1.0 + material_index * 0.1
        entries = []

        for layer in derive.LAYER_NAMES:
            for speed in derive.SPEED_NAMES:
                for infill in derive.INFILL_NAMES:
                    for supports in derive.SUPPORTS_NAMES:
                        seconds = []
                        filament = []
                        toolpath = []

                        for scale in scales:
                            base = (
                                100.0
                                * material_factor
                                * layer_factors[layer]
                                * speed_factors[speed]
                                * infill_factors[infill]
                                * support_factors[supports]
                                * (scale ** scale_exponent)
                            )
                            seconds.append(round(base, 3))
                            filament.append(round(base / 100.0, 6))
                            toolpath.append(round(base / 10.0, 6))

                        entries.append(
                            {
                                "layer": layer,
                                "speed": speed,
                                "infill": infill,
                                "supports": supports,
                                "seconds": seconds,
                                "filamentMeters": filament,
                                "toolpathMeters": toolpath,
                            }
                        )

        material_results.append(
            {
                "material": material,
                "entries": entries,
            }
        )

    return {
        "objectId": object_id,
        "modelHash": f"hash-{object_id}",
        "supportsRequired": True,
        "source": "full",
        "materials": material_results,
    }


class BuildPlanTests(unittest.TestCase):
    def test_multi_printer_material_selection_is_per_printer(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            ini_dir = root / "inis"
            ini_dir.mkdir()
            output_a = root / "a.printprofile"
            output_b = root / "b.printprofile"
            config_a = make_config("printer_a", "PLA", output_a, ini_dir)
            config_b = make_config("printer_b", "PETG", output_b, ini_dir)
            objects = [
                {
                    "objectId": "object_ref",
                    "stlPath": str(root / "ref.stl"),
                    "hash": "hash-ref",
                }
            ]
            errors: list[str] = []
            jobs_by_printer, plans = bake.build_plan(
                [config_a, config_b],
                objects,
                set(),
                "full",
                None,
                "0.25,1,2",
                None,
                "slicer-test",
                errors,
            )

            self.assertEqual(errors, [])
            self.assertEqual(plans["printer_a"]["materials"], ["PLA"])
            self.assertEqual(plans["printer_b"]["materials"], ["PETG"])
            self.assertEqual(
                {job.material for job in jobs_by_printer["printer_a"]},
                {"PLA"},
            )
            self.assertEqual(
                {job.material for job in jobs_by_printer["printer_b"]},
                {"PETG"},
            )
            self.assertEqual(
                len(jobs_by_printer["printer_a"]),
                54 * 3,
            )
            self.assertEqual(
                len(jobs_by_printer["printer_b"]),
                54 * 3,
            )

    def test_calibrated_plan_accepts_any_full_base_and_skips_full_objects(
        self,
    ) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            ini_dir = root / "inis"
            ini_dir.mkdir()
            output = root / "calibrated.printprofile"
            existing = {
                "schemaVersion": 2,
                "printerId": "printer_a",
                "layerHeightsMm": [0.28, 0.2, 0.12],
                "scalePoints": [0.25, 1.0, 2.0],
                "materials": ["PLA"],
                "objects": [
                    make_object("object_ref"),
                    make_object("object_other_full"),
                ],
            }
            output.write_text(json.dumps(existing), encoding="utf-8")
            config = make_config("printer_a", "PLA", output, ini_dir)
            objects = [
                {
                    "objectId": "object_ref",
                    "stlPath": str(root / "ref.stl"),
                    "hash": "hash-object_ref",
                },
                {
                    "objectId": "object_other_full",
                    "stlPath": str(root / "other.stl"),
                    "hash": "hash-object_other_full",
                },
                {
                    "objectId": "object_new",
                    "stlPath": str(root / "new.stl"),
                    "hash": "hash-object_new",
                },
            ]
            errors: list[str] = []
            jobs_by_printer, plans = bake.build_plan(
                [config],
                objects,
                set(),
                "calibrated",
                None,
                None,
                "object_other_full",
                "slicer-test",
                errors,
            )

            self.assertEqual(errors, [])
            plan = plans["printer_a"]
            self.assertEqual(plan["reference_id"], "object_other_full")
            self.assertEqual(
                [target["objectId"] for target in plan["targets"]],
                ["object_new"],
            )
            self.assertEqual(len(jobs_by_printer["printer_a"]), 10)

    def test_calibrated_plan_rejects_non_full_reference(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            ini_dir = root / "inis"
            ini_dir.mkdir()
            output = root / "profile.printprofile"
            existing = {
                "schemaVersion": 2,
                "printerId": "printer_a",
                "scalePoints": [0.25, 1.0, 2.0],
                "materials": ["PLA"],
                "objects": [
                    make_object("object_ref"),
                    make_object("object_derived", source="calibrated"),
                ],
            }
            output.write_text(json.dumps(existing), encoding="utf-8")
            config = make_config("printer_a", "PLA", output, ini_dir)
            objects = [
                {
                    "objectId": "object_new",
                    "stlPath": str(root / "new.stl"),
                    "hash": "hash-new",
                }
            ]
            errors: list[str] = []
            bake.build_plan(
                [config],
                objects,
                set(),
                "calibrated",
                None,
                None,
                "object_derived",
                "slicer-test",
                errors,
            )

            self.assertTrue(
                any("not a full matrix" in error for error in errors),
                errors,
            )

    def test_existing_scale_points_are_enforced(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            ini_dir = root / "inis"
            ini_dir.mkdir()
            output = root / "profile.printprofile"
            output.write_text(
                json.dumps(
                    {
                        "schemaVersion": 2,
                        "materials": ["PLA"],
                        "scalePoints": [0.5, 1.0, 2.0],
                        "objects": [],
                    }
                ),
                encoding="utf-8",
            )
            config = make_config("printer_a", "PLA", output, ini_dir)
            errors: list[str] = []
            bake.build_plan(
                [config],
                [
                    {
                        "objectId": "object_ref",
                        "stlPath": str(root / "ref.stl"),
                        "hash": "hash-ref",
                    }
                ],
                set(),
                "full",
                None,
                "0.25,0.5,1",
                None,
                "slicer-test",
                errors,
            )

            self.assertTrue(
                any("existing scale points" in error for error in errors),
                errors,
            )

    def test_per_printer_material_and_scale_overrides(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            ini_dir = root / "inis"
            ini_dir.mkdir()
            config_a = make_config(
                "printer_a",
                "PLA",
                root / "a.printprofile",
                ini_dir,
            )
            add_material_profile(config_a, "printer_a", "PETG", ini_dir)
            config_b = make_config(
                "printer_b",
                "PETG",
                root / "b.printprofile",
                ini_dir,
            )
            add_material_profile(config_b, "printer_b", "PLA", ini_dir)
            objects = [
                {
                    "objectId": "object_ref",
                    "stlPath": str(root / "ref.stl"),
                    "hash": "hash-ref",
                }
            ]
            errors: list[str] = []
            jobs_by_printer, plans = bake.build_plan(
                [config_a, config_b],
                objects,
                set(),
                "full",
                None,
                "0.25,0.5,1,2",
                None,
                "slicer-test",
                errors,
                printer_materials={
                    "printer_a": ["PLA"],
                    "printer_b": ["PETG"],
                },
                printer_scales={
                    "printer_a": "0.5,1,2",
                    "printer_b": "0.25,1",
                },
            )

            self.assertEqual(errors, [])
            self.assertEqual(plans["printer_a"]["materials"], ["PLA"])
            self.assertEqual(plans["printer_b"]["materials"], ["PETG"])
            self.assertEqual(plans["printer_a"]["scales"], [0.5, 1.0, 2.0])
            self.assertEqual(plans["printer_b"]["scales"], [0.25, 1.0])
            self.assertEqual(
                {job.material for job in jobs_by_printer["printer_a"]},
                {"PLA"},
            )
            self.assertEqual(
                {job.material for job in jobs_by_printer["printer_b"]},
                {"PETG"},
            )
            self.assertEqual(
                len(jobs_by_printer["printer_a"]),
                54 * 3,
            )
            self.assertEqual(
                len(jobs_by_printer["printer_b"]),
                54 * 2,
            )

    def test_per_printer_override_rejects_unselected_printer(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            ini_dir = root / "inis"
            ini_dir.mkdir()
            config = make_config(
                "printer_a",
                "PLA",
                root / "a.printprofile",
                ini_dir,
            )
            errors: list[str] = []
            bake.build_plan(
                [config],
                [{"objectId": "object_ref", "hash": "hash-ref"}],
                set(),
                "full",
                None,
                None,
                None,
                "slicer-test",
                errors,
                printer_materials={"printer_b": ["PLA"]},
            )

            self.assertTrue(
                any("unselected printer" in error for error in errors),
                errors,
            )

    def test_calibrated_plan_rejects_new_material_missing_from_header(
        self,
    ) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            ini_dir = root / "inis"
            ini_dir.mkdir()
            output = root / "profile.printprofile"
            output.write_text(
                json.dumps(
                    {
                        "schemaVersion": 2,
                        "materials": ["PLA"],
                        "scalePoints": [0.25, 1.0, 2.0],
                        "objects": [make_object("object_ref")],
                    }
                ),
                encoding="utf-8",
            )
            config = make_config("printer_a", "PLA", output, ini_dir)
            add_material_profile(config, "printer_a", "PETG", ini_dir)
            errors: list[str] = []
            bake.build_plan(
                [config],
                [
                    {
                        "objectId": "object_new",
                        "stlPath": str(root / "new.stl"),
                        "hash": "hash-object_new",
                    }
                ],
                set(),
                "calibrated",
                None,
                None,
                None,
                "slicer-test",
                errors,
                printer_materials={"printer_a": ["PLA", "PETG"]},
            )

            self.assertTrue(
                any("cannot add material" in error for error in errors),
                errors,
            )

    def test_calibrated_plan_rejects_stale_reference_hash(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            ini_dir = root / "inis"
            ini_dir.mkdir()
            output = root / "profile.printprofile"
            existing = make_object("object_ref")
            existing["modelHash"] = "stale-hash"
            output.write_text(
                json.dumps(
                    {
                        "schemaVersion": 2,
                        "materials": ["PLA"],
                        "scalePoints": [0.25, 1.0, 2.0],
                        "objects": [existing],
                    }
                ),
                encoding="utf-8",
            )
            config = make_config("printer_a", "PLA", output, ini_dir)
            errors: list[str] = []
            bake.build_plan(
                [config],
                [
                    {
                        "objectId": "object_ref",
                        "stlPath": str(root / "ref.stl"),
                        "hash": "hash-object_ref",
                    },
                    {
                        "objectId": "object_new",
                        "stlPath": str(root / "new.stl"),
                        "hash": "hash-object_new",
                    },
                ],
                set(),
                "calibrated",
                None,
                None,
                None,
                "slicer-test",
                errors,
            )

            self.assertTrue(
                any("modelHash mismatch" in error for error in errors),
                errors,
            )

    def test_full_plan_adding_material_requires_every_existing_object(
        self,
    ) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            ini_dir = root / "inis"
            ini_dir.mkdir()
            output = root / "profile.printprofile"
            output.write_text(
                json.dumps(
                    {
                        "schemaVersion": 2,
                        "materials": ["PLA"],
                        "scalePoints": [0.25, 1.0, 2.0],
                        "objects": [
                            make_object("object_ref"),
                            make_object("object_old"),
                        ],
                    }
                ),
                encoding="utf-8",
            )
            config = make_config("printer_a", "PLA", output, ini_dir)
            add_material_profile(config, "printer_a", "PETG", ini_dir)
            errors: list[str] = []
            bake.build_plan(
                [config],
                [
                    {
                        "objectId": "object_ref",
                        "stlPath": str(root / "ref.stl"),
                        "hash": "hash-object_ref",
                    }
                ],
                set(),
                "full",
                None,
                None,
                None,
                "slicer-test",
                errors,
                printer_materials={"printer_a": ["PLA", "PETG"]},
            )

            self.assertTrue(
                any("missing from manifest" in error for error in errors),
                errors,
            )

    def test_full_plan_adding_material_bakes_all_objects(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            ini_dir = root / "inis"
            ini_dir.mkdir()
            output = root / "profile.printprofile"
            output.write_text(
                json.dumps(
                    {
                        "schemaVersion": 2,
                        "materials": ["PLA"],
                        "scalePoints": [0.25, 1.0, 2.0],
                        "objects": [make_object("object_ref")],
                    }
                ),
                encoding="utf-8",
            )
            config = make_config("printer_a", "PLA", output, ini_dir)
            add_material_profile(config, "printer_a", "PETG", ini_dir)
            objects = [
                {
                    "objectId": "object_ref",
                    "stlPath": str(root / "ref.stl"),
                    "hash": "hash-object_ref",
                },
                {
                    "objectId": "object_new",
                    "stlPath": str(root / "new.stl"),
                    "hash": "hash-object_new",
                },
            ]
            errors: list[str] = []
            jobs_by_printer, plans = bake.build_plan(
                [config],
                objects,
                set(),
                "full",
                None,
                None,
                None,
                "slicer-test",
                errors,
                printer_materials={"printer_a": ["PLA", "PETG"]},
            )

            self.assertEqual(errors, [])
            self.assertEqual(
                plans["printer_a"]["materials"],
                ["PETG", "PLA"],
            )
            self.assertEqual(
                {job.material for job in jobs_by_printer["printer_a"]},
                {"PLA", "PETG"},
            )
            self.assertEqual(
                len(jobs_by_printer["printer_a"]),
                2 * 2 * 54 * 3,
            )

    def test_build_profile_isolates_printer_results(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            ini_dir = root / "inis"
            ini_dir.mkdir()
            config_a = make_config(
                "printer_a",
                "PLA",
                root / "a.printprofile",
                ini_dir,
            )
            config_b = make_config(
                "printer_b",
                "PLA",
                root / "b.printprofile",
                ini_dir,
            )
            objects = [{"objectId": "object_ref", "hash": "hash-ref"}]
            scales = [0.5, 1.0]
            results = {}
            for printer_id, value in (
                ("printer_a", 10.0),
                ("printer_b", 20.0),
            ):
                for layer_name in bake.LAYER_NAMES:
                    for speed_key, _ in zip(
                        bake.SPEED_KEYS,
                        bake.SPEED_NAMES,
                    ):
                        for infill_name in bake.INFILL_NAMES:
                            for supports_name in bake.SUPPORTS_NAMES:
                                for scale_index in range(len(scales)):
                                    results[
                                        (
                                            printer_id,
                                            "object_ref",
                                            "PLA",
                                            layer_name,
                                            speed_key,
                                            infill_name,
                                            supports_name,
                                            scale_index,
                                        )
                                    ] = (value, 1.0, 2.0)

            profile_a = bake.build_profile(
                config_a,
                objects,
                ["PLA"],
                scales,
                results,
                Path("/tmp/fake-slicer"),
                "test",
            )
            profile_b = bake.build_profile(
                config_b,
                objects,
                ["PLA"],
                scales,
                results,
                Path("/tmp/fake-slicer"),
                "test",
            )

            self.assertEqual(
                profile_a["objects"][0]["materials"][0]["entries"][0][
                    "seconds"
                ],
                [10.0, 10.0],
            )
            self.assertEqual(
                profile_b["objects"][0]["materials"][0]["entries"][0][
                    "seconds"
                ],
                [20.0, 20.0],
            )


class RunJobsTests(unittest.TestCase):
    def test_results_are_isolated_by_printer(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            configs = [{"id": "printer_a"}, {"id": "printer_b"}]
            job_a = make_job(
                "object_ref",
                "hash-a",
                printer_profile_hash="profile-a",
            )
            job_b = make_job(
                "object_ref",
                "hash-b",
                printer_profile_hash="profile-b",
            )
            args = argparse.Namespace(force=True, jobs=2)

            def fake_run_job(
                job,
                executable,
                threads,
                gcode_dir,
                cancel_path=None,
            ):
                if job.object_hash == "hash-a":
                    return 10.0, 1.0, 2.0
                return 20.0, 3.0, 4.0

            with mock.patch.object(
                bake,
                "pipeline_dir",
                return_value=root / "pipeline",
            ), mock.patch.object(bake, "run_job", side_effect=fake_run_job):
                results, failures, _ = bake.run_jobs(
                    configs,
                    {"printer_a": [job_a], "printer_b": [job_b]},
                    root / "work",
                    Path("/tmp/prusa-slicer"),
                    args,
                )

            self.assertEqual(failures, [])
            self.assertEqual(len(results), 2)
            self.assertIn(
                (
                    "printer_a",
                    "object_ref",
                    "PLA",
                    "Normal",
                    "normal",
                    "Grid",
                    "None",
                    0,
                ),
                results,
            )
            self.assertIn(
                (
                    "printer_b",
                    "object_ref",
                    "PLA",
                    "Normal",
                    "normal",
                    "Grid",
                    "None",
                    0,
                ),
                results,
            )
            self.assertEqual(
                results[
                    (
                        "printer_a",
                        "object_ref",
                        "PLA",
                        "Normal",
                        "normal",
                        "Grid",
                        "None",
                        0,
                    )
                ],
                (10.0, 1.0, 2.0),
            )


class DerivationTests(unittest.TestCase):
    def test_derived_object_matches_measured_anchors(self) -> None:
        scales = [0.25, 1.0, 2.0]
        materials = ["PLA", "PETG"]
        reference = synthetic_object("reference", materials, scales)
        target = synthetic_object(
            "target",
            materials,
            scales,
            layer_factors={"Draft": 0.8, "Normal": 1.0, "Fine": 1.5},
            speed_factors={"Slow": 1.4, "Normal": 1.0, "Fast": 0.85},
            scale_exponent=1.8,
        )
        anchors = derive.default_anchors(scales)
        anchor_indexes = {
            derive.anchor_key(
                anchor["layer"],
                anchor["speed"],
                anchor["infill"],
                anchor["supports"],
                anchor["scale"],
            )
            for anchor in anchors
        }
        target_index = derive.index_object(target)
        measured = {}
        for material in materials:
            measured[material] = {}
            for key in anchor_indexes:
                entry = target_index[material][key[:4]]
                scale_idx = derive.scale_index(scales, key[4])
                measured[material][key] = (
                    float(entry["seconds"][scale_idx]),
                    float(entry["filamentMeters"][scale_idx]),
                    float(entry["toolpathMeters"][scale_idx]),
                )

        derived = derive.derive_object(
            reference,
            {
                "objectId": "target",
                "modelHash": "hash-target",
                "supportsRequired": True,
            },
            materials,
            measured,
            scales,
            anchors,
            "reference",
        )

        self.assertEqual(derived["source"], "calibrated")
        self.assertEqual(derived["referenceObjectId"], "reference")
        self.assertEqual(len(derived["materials"]), 2)
        derived_index = derive.index_object(derived)

        for material in materials:
            self.assertEqual(len(derived_index[material]), 54)
            for key in anchor_indexes:
                entry = derived_index[material][key[:4]]
                scale_idx = derive.scale_index(scales, key[4])
                actual = measured[material][key]
                self.assertAlmostEqual(
                    float(entry["seconds"][scale_idx]),
                    actual[0],
                    delta=max(0.01, actual[0] * 0.001),
                )
                self.assertAlmostEqual(
                    float(entry["filamentMeters"][scale_idx]),
                    actual[1],
                    delta=max(0.00001, actual[1] * 0.001),
                )
                self.assertAlmostEqual(
                    float(entry["toolpathMeters"][scale_idx]),
                    actual[2],
                    delta=max(0.00001, actual[2] * 0.001),
                )

            for entry in derived_index[material].values():
                for field in ("seconds", "filamentMeters", "toolpathMeters"):
                    self.assertTrue(all(value > 0 for value in entry[field]))

    def test_transfers_unmeasured_material_from_base_material(self) -> None:
        scales = [0.5, 1.0, 2.0]
        reference = synthetic_object("reference", ["PLA", "PETG"], scales)
        target = synthetic_object("target", ["PLA", "PETG"], scales)
        anchors = derive.default_anchors(scales)
        target_index = derive.index_object(target)
        measured = {"PLA": {}}

        for anchor in anchors:
            key = derive.anchor_key(
                anchor["layer"],
                anchor["speed"],
                anchor["infill"],
                anchor["supports"],
                anchor["scale"],
            )
            entry = target_index["PLA"][key[:4]]
            scale_idx = derive.scale_index(scales, key[4])
            measured["PLA"][key] = (
                float(entry["seconds"][scale_idx]),
                float(entry["filamentMeters"][scale_idx]),
                float(entry["toolpathMeters"][scale_idx]),
            )

        derived = derive.derive_object(
            reference,
            {"objectId": "target"},
            ["PLA", "PETG"],
            measured,
            scales,
            anchors,
            "reference",
        )
        index = derive.index_object(derived)
        self.assertIn("PETG", index)
        self.assertEqual(len(index["PETG"]), 54)


class ManifestValidationTests(unittest.TestCase):
    def test_manifest_rejects_duplicate_ids_and_hash_mismatch(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            stl = root / "object.stl"
            stl.write_bytes(b"solid object\nendsolid object\n")
            manifest = root / "manifest.json"
            manifest.write_text(
                json.dumps(
                    {
                        "objects": [
                            {
                                "objectId": "object_a",
                                "stlPath": str(stl),
                                "hash": "stale-hash",
                            },
                            {
                                "objectId": "object_a",
                                "stlPath": str(stl),
                                "hash": hashlib.sha256(
                                    stl.read_bytes()
                                ).hexdigest(),
                            },
                        ]
                    }
                ),
                encoding="utf-8",
            )
            errors: list[str] = []
            objects = bake.validate_manifest_objects(manifest, errors)

            self.assertEqual(len(objects), 2)
            self.assertTrue(
                any("duplicate objectId" in error for error in errors),
                errors,
            )
            self.assertTrue(
                any("STL hash mismatch" in error for error in errors),
                errors,
            )

    def test_manifest_rejects_missing_object_id_and_hash(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            manifest = root / "manifest.json"
            manifest.write_text(
                json.dumps(
                    {
                        "objects": [
                            {
                                "stlPath": str(root / "missing.stl"),
                            }
                        ]
                    }
                ),
                encoding="utf-8",
            )
            errors: list[str] = []
            bake.validate_manifest_objects(manifest, errors)

            self.assertTrue(
                any("no objectId" in error for error in errors),
                errors,
            )
            self.assertTrue(
                any("missing STL" in error for error in errors),
                errors,
            )
            self.assertTrue(
                any("missing hash" in error for error in errors),
                errors,
            )

    def test_merge_profile_rejects_object_missing_header_material(
        self,
    ) -> None:
        existing = {
            "scalePoints": [0.5, 1.0],
            "objects": [
                {
                    "objectId": "object_ref",
                    "materials": [
                        {"material": "PLA", "entries": []},
                    ],
                }
            ],
        }

        with self.assertRaisesRegex(bake.BakeError, "missing header"):
            bake.merge_profile(
                existing,
                "printer_a",
                [0.28, 0.2, 0.12],
                [0.5, 1.0],
                ["PLA", "PETG"],
                [],
                "2.9.7",
                {"mode": "full"},
            )


class GcodeSummaryTests(unittest.TestCase):
    def test_short_gcode_summary_does_not_duplicate_header(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            for line_count in (1000, 1500, 3000):
                path = root / f"{line_count}.gcode"
                lines = [
                    "; estimated printing time (normal mode) = 1h 0m 0s\n",
                    "; filament used [mm] = 120.0\n",
                    ";LAYER_CHANGE\n",
                    "G90\n",
                    "G0 X0 Y0 Z0.2\n",
                    "G1 X100 Y0 E1\n",
                ]
                while len(lines) < line_count:
                    lines.append("; padding\n")
                path.write_text("".join(lines), encoding="utf-8")

                seconds, meters, toolpath = bake.parse_gcode(path)

                self.assertEqual(seconds, 3600.0)
                self.assertAlmostEqual(meters, 0.12, places=6)
                self.assertAlmostEqual(toolpath, 0.1, places=6)

    def test_long_gcode_summary_keeps_footer_metadata(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "long.gcode"
            lines = ["; padding\n"] * 2900
            lines.extend(
                [
                    "; estimated printing time (normal mode) = 30m\n",
                    "; filament used [mm] = 250.0\n",
                    ";LAYER_CHANGE\n",
                    "G90\n",
                    "G0 X0 Y0 Z0.2\n",
                    "G1 X200 Y0 E1\n",
                ]
            )
            path.write_text("".join(lines), encoding="utf-8")

            seconds, meters, toolpath = bake.parse_gcode(path)

            self.assertEqual(seconds, 1800.0)
            self.assertAlmostEqual(meters, 0.25, places=6)
            self.assertAlmostEqual(toolpath, 0.2, places=6)


class CancellationAndStatusTests(unittest.TestCase):
    def test_run_capture_cancels_active_process(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            cancel = Path(temp) / "cancel"
            cancel.write_text("cancel", encoding="utf-8")

            with self.assertRaisesRegex(bake.BakeError, "cancelled"):
                bake._run_capture(
                    [
                        sys.executable,
                        "-c",
                        "import time; time.sleep(30)",
                    ],
                    cancel,
                )

    def test_run_job_checks_cancel_before_spawning_slicer(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            cancel = root / "cancel"
            cancel.write_text("cancel", encoding="utf-8")
            job = make_job("object")
            gcode_dir = root / "gcode"

            with self.assertRaisesRegex(bake.BakeError, "cancelled"):
                bake.run_job(
                    job,
                    root / "does-not-exist",
                    2,
                    gcode_dir,
                    cancel,
                )

            self.assertFalse(gcode_dir.exists())

    def test_mark_status_error_updates_existing_file(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            status = Path(temp) / "status.json"
            status.write_text(
                json.dumps(
                    {
                        "state": "running",
                        "errors": [],
                    }
                ),
                encoding="utf-8",
            )

            bake.mark_status_error(status, RuntimeError("post-processing"))

            value = json.loads(status.read_text(encoding="utf-8"))
            self.assertEqual(value["state"], "error")
            self.assertIn("post-processing", value["errors"][-1])

            missing = Path(temp) / "missing.json"
            bake.mark_status_error(missing, RuntimeError("ignored"))
            self.assertFalse(missing.exists())

    def test_bake_validation_failure_writes_error_status(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            manifest = root / "manifest.json"
            manifest.write_text(
                json.dumps({"objects": []}),
                encoding="utf-8",
            )
            stale = root / "status.json"
            stale.write_text(
                json.dumps({"state": "done", "errors": []}),
                encoding="utf-8",
            )
            args = argparse.Namespace(
                manifest=str(manifest),
                printers="",
                materials="",
                printer_materials=None,
                printer_scales=None,
                mode="full",
                output=None,
                reference_object=None,
                scales=None,
                jobs=1,
                force=False,
                prusa_slicer="/bin/true",
                check=False,
                list_printers=False,
            )

            with mock.patch.object(
                bake,
                "resolve_slicer",
                return_value=Path("/bin/true"),
            ), mock.patch.object(
                bake,
                "slicer_version",
                return_value="2.9.7",
            ), mock.patch.object(
                bake,
                "slicer_cache_identity",
                return_value="2.9.7",
            ), mock.patch.object(
                bake,
                "load_printers",
                return_value=[],
            ):
                with self.assertRaises(bake.BakeError):
                    bake.bake(args)

            value = json.loads(stale.read_text(encoding="utf-8"))
            self.assertEqual(value["state"], "error")
            self.assertTrue(value["errors"])
            self.assertNotIn("done", json.dumps(value))

    def test_main_early_slicer_failure_writes_error_status(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            manifest = root / "manifest.json"
            manifest.write_text(
                json.dumps({"objects": []}),
                encoding="utf-8",
            )
            status = root / "status.json"
            stderr = io.StringIO()

            with mock.patch.object(
                sys,
                "argv",
                [
                    "bake.py",
                    "--manifest",
                    str(manifest),
                    "--printers",
                    "prusa_mk4s",
                ],
            ), mock.patch.object(
                bake,
                "resolve_slicer",
                side_effect=bake.BakeError("PrusaSlicer is unavailable"),
            ), contextlib.redirect_stderr(stderr):
                self.assertEqual(bake.main(), 1)

            value = json.loads(status.read_text(encoding="utf-8"))
            self.assertEqual(value["state"], "error")
            self.assertIn(
                "PrusaSlicer is unavailable",
                value["errors"][-1],
            )
            self.assertIn("PrusaSlicer is unavailable", stderr.getvalue())


class PlanOverrideParserTests(unittest.TestCase):
    def test_parse_printer_maps(self) -> None:
        self.assertEqual(
            bake.parse_printer_material_map(
                "printer_a=PLA, PETG;printer_b=ABS"
            ),
            {
                "printer_a": ["PLA", "PETG"],
                "printer_b": ["ABS"],
            },
        )
        self.assertEqual(
            bake.parse_printer_scale_map("printer_a=0.5,1;printer_b=0.25,1"),
            {
                "printer_a": "0.5,1",
                "printer_b": "0.25,1",
            },
        )
        with self.assertRaisesRegex(bake.BakeError, "expected printer=value"):
            bake.parse_printer_value_map("printer_a", "--printer-materials")
        with self.assertRaisesRegex(bake.BakeError, "Duplicate printer"):
            bake.parse_printer_value_map(
                "printer_a=PLA;printer_a=PETG",
                "--printer-materials",
            )
        with self.assertRaisesRegex(
            bake.BakeError,
            "non-empty comma-separated scale list",
        ):
            bake.parse_printer_scale_map("printer_a=")


class SlicerProbeTests(unittest.TestCase):
    def test_slicer_version_parses_reported_version(self) -> None:
        with mock.patch.object(
            bake.subprocess,
            "run",
            return_value=mock.Mock(
                returncode=0,
                stdout="PrusaSlicer-2.9.7+arch1 on Linux\n",
                stderr="",
            ),
        ):
            self.assertEqual(
                bake.slicer_version(Path("/usr/bin/prusa-slicer")),
                "2.9.7+arch1",
            )

    def test_slicer_version_rejects_failed_help_command(self) -> None:
        with mock.patch.object(
            bake.subprocess,
            "run",
            return_value=mock.Mock(
                returncode=127,
                stdout="",
                stderr="error while loading shared libraries\n",
            ),
        ):
            with self.assertRaisesRegex(
                bake.BakeError,
                "PrusaSlicer failed to run",
            ):
                bake.slicer_version(Path("/usr/bin/prusa-slicer"))


class CacheKeyTests(unittest.TestCase):
    def test_cache_key_includes_slicer_version_and_current_format(self) -> None:
        first = make_job("object", slicer_version="2.9.7")
        second = make_job("object", slicer_version="2.10.0")

        self.assertNotEqual(first.cache_key, second.cache_key)
        self.assertTrue(first.cache_key.startswith("v3|"))
        self.assertTrue(
            bake.is_current_cache_key(
                first.cache_key,
                [0.28, 0.2, 0.12],
                [0.25, 0.5, 1.0, 2.0],
            )
        )
        self.assertFalse(
            bake.is_current_cache_key(
                first.cache_key,
                [0.3],
                [0.25, 0.5, 1.0, 2.0],
            )
        )
        self.assertFalse(
            bake.is_current_cache_key(
                "object|profile|0.200000|grid|15.0000|None|1.000000"
            )
        )

    def test_load_cache_prunes_obsolete_keys(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "cache.json"
            current = make_job("object").cache_key
            path.write_text(
                json.dumps(
                    {
                        current: {
                            "seconds": 1.0,
                            "meters": 2.0,
                            "toolpathMeters": 3.0,
                        },
                        "v2|old": {"seconds": 4.0},
                        "legacy-object-key": {
                            "seconds": 5.0,
                            "meters": 6.0,
                            "toolpathMeters": 7.0,
                        },
                        "not-a-dict": 8.0,
                    }
                ),
                encoding="utf-8",
            )

            cache = bake.load_cache(path)

            self.assertEqual(list(cache), [current])
            self.assertEqual(cache[current]["toolpathMeters"], 3.0)

    def test_docker_cache_identity_tracks_wrapper_and_image(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            wrapper = Path(temp) / "prusa-slicer-docker.sh"
            wrapper.write_text("#!/usr/bin/env bash\n", encoding="utf-8")
            native = bake.slicer_cache_identity(
                Path("/usr/bin/prusa-slicer"),
                "2.9.7",
            )
            self.assertEqual(native, "2.9.7")

            with mock.patch.object(
                bake.subprocess,
                "run",
                return_value=mock.Mock(
                    returncode=0,
                    stdout="sha256:image-id\n",
                    stderr="",
                ),
            ) as run, mock.patch.dict(
                os.environ,
                {"PRUSA_SLICER_DOCKER_IMAGE": "image:latest"},
            ):
                first = bake.slicer_cache_identity(wrapper, "2.9.7")
                self.assertIn("docker-", first)
                self.assertIn("image:latest", run.call_args.args[0])

            with mock.patch.object(
                bake.subprocess,
                "run",
                return_value=mock.Mock(returncode=0, stdout="sha256:other\n"),
            ), mock.patch.dict(
                os.environ,
                {"PRUSA_SLICER_DOCKER_IMAGE": "image:latest"},
            ):
                second = bake.slicer_cache_identity(wrapper, "2.9.7")

            self.assertNotEqual(first, second)


if __name__ == "__main__":
    unittest.main()
