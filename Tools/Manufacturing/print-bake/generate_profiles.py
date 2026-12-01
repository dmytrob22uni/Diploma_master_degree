#!/usr/bin/env python3
"""Regenerate the MK4S PrusaSlicer profile INIs used by the bake.

PrusaSlicer profiles are the source of truth for all hidden slicer values.
This helper selects vendor profiles and applies the game's explicit speed,
material, and estimate-only overrides. Estimate profiles disable arc fitting,
remove the vendor per-layer M201 schedule, and use explicit Fast machine
limits so the baked time follows the selected speed. The generated INIs are
committed; run this again only when intentionally changing the printer, speed
or material profile definitions.
"""

from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
from pathlib import Path

PRINTER_PROFILE = "Original Prusa MK4S HF0.4 nozzle"

SPEED_PROFILES = {
    "slow": "0.20mm STRUCTURAL @MK4S 0.4",
    "normal": "0.20mm SPEED @MK4S HF0.4",
    "fast": "0.20mm SPEED @MK4S HF0.4",
}

MATERIAL_PROFILES = {
    "PLA": "Prusa PLA @MK4S HF0.4",
    "PETG": "Prusa PETG @MK4S HF0.4",
    "ABS": "Prusa ABS @MK4S HF0.4",
    # PrusaSlicer's MK4S TPU presets are not compatible with the HF0.4
    # printer profile, so the TPU files start from PETG and get explicit
    # flexible-filament overrides below.
    "TPU": "Prusa PETG @MK4S HF0.4",
}

FAST_OVERRIDES = {
    "perimeter_speed": "300",
    "external_perimeter_speed": "250",
    "small_perimeter_speed": "220",
    "infill_speed": "300",
    "solid_infill_speed": "300",
    "max_print_speed": "350",
    "default_acceleration": "6000",
    "perimeter_acceleration": "6000",
    "external_perimeter_acceleration": "6000",
    "infill_acceleration": "6000",
    "first_layer_acceleration": "1000",
    "travel_acceleration": "6000",
    # The vendor machine limits still cap the emitted M201/M204 at 4000
    # even when the print profile asks for 6000. Raise them for the Fast
    # estimate so the baked time reflects the profile, not the vendor cap.
    "machine_max_acceleration_extruding": "6000,6000",
    "machine_max_acceleration_travel": "6000,6000",
    "machine_max_acceleration_x": "6000,6000",
    "machine_max_acceleration_y": "6000,6000",
}

TPU_OVERRIDES = {
    "filament_type": "FLEX",
    "temperature": "230",
    "first_layer_temperature": "230",
    "bed_temperature": "50",
    "first_layer_bed_temperature": "50",
    "filament_density": "1.2",
    "filament_cost": "50",
    "extrusion_multiplier": "1.08",
    "cooling": "1",
    "fan_always_on": "1",
    "disable_fan_first_layers": "3",
    "min_fan_speed": "30",
    "max_fan_speed": "50",
    "bridge_fan_speed": "70",
    "slowdown_below_layer_time": "10",
}

ABS_OVERRIDES = {
    # The vendor ABS cooling profile slows every thin layer to 20 s and
    # turns the fan on below 30 s, which collapses Slow/Normal/Fast into
    # nearly the same print time. These estimate-only values keep the ABS
    # speed presets meaningful; the game's quality model owns the tradeoff.
    "slowdown_below_layer_time": "6",
    "fan_below_layer_time": "10",
}

TPU_MVS = {
    "slow": "1.5",
    "normal": "2.5",
    "fast": "3.5",
}

MATERIAL_MVS = {
    "PLA": "30",
    "PETG": "28",
    # Fast ABS must not be slower than Normal ABS. The vendor limit is 25;
    # 26 lets the high-speed profile use the extra travel without becoming a
    # flow-limited downgrade.
    "ABS": "26",
}

MATERIALS = ("PLA", "PETG", "ABS", "TPU")
SPEEDS = ("slow", "normal", "fast")

# The game simulates preheat, cooling and printer startup separately. Bake
# only the object's print phase, so remove the vendor start/end G-code that
# heats the nozzle/bed and runs mesh bed leveling.
ESTIMATE_START_GCODE = (
    r"G90 ; use absolute coordinates\n"
    r"M83 ; extruder relative mode\n"
    r"G28 ; home all axes\n"
    r"G1 Z5 F3000\n"
    r"G1 X10 Y10 Z0.2 F3000\n"
    r"G92 E0\n"
    r"G1 E5 F300\n"
    r"G92 E0"
)
ESTIMATE_END_GCODE = r"M104 S0\nM140 S0\nM84"


def append_overrides(path: Path, overrides: dict[str, str]) -> None:
    lines = path.read_text(encoding="utf-8").splitlines()
    keys = {line.split("=", 1)[0].strip() for line in lines if "=" in line}
    additions: list[str] = []

    for key, value in overrides.items():
        if key in keys:
            lines = [
                f"{key} = {value}" if line.startswith(f"{key} =") else line
                for line in lines
            ]
        else:
            additions.append(f"{key} = {value}")

    if additions:
        lines.extend(additions)

    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def generate(slicer: str, output: Path, force: bool) -> int:
    executable = shutil.which(slicer)

    if executable is None:
        print(f"PrusaSlicer not found: {slicer}", file=sys.stderr)
        return 1

    output.mkdir(parents=True, exist_ok=True)
    failures = 0

    for material in MATERIALS:
        for speed in SPEEDS:
            name = f"{material.lower()}_{speed}.ini"
            target = output / name

            if target.exists() and not force:
                print(f"keep {target}")
                continue

            print_profile = SPEED_PROFILES[speed]

            if material == "TPU":
                # Keep one TPU speed baseline and let the filament flow limit
                # define Slow/Normal/Fast. Mixing structural and speed bases
                # makes the TPU layer-height ordering noisy.
                print_profile = SPEED_PROFILES["normal"]

            command = [
                executable,
                "--printer-profile",
                PRINTER_PROFILE,
                "--print-profile",
                print_profile,
                "--material-profile",
                MATERIAL_PROFILES[material],
                "--save",
                str(target),
            ]

            print(f"generate {target}")
            result = subprocess.run(
                command,
                capture_output=True,
                text=True,
                check=False,
            )

            if result.returncode != 0 or not target.is_file():
                failures += 1
                print(
                    f"  failed: {result.stderr.strip() or result.stdout.strip()}",
                    file=sys.stderr,
                )
                continue

            append_overrides(
                target,
                {
                    "binary_gcode": "0",
                    "gcode_comments": "1",
                    "arc_fitting": "disabled",
                    "before_layer_gcode": (
                        r";BEFORE_LAYER_CHANGE\nG92 E0.0\n;[layer_z]"
                    ),
                    "start_gcode": ESTIMATE_START_GCODE,
                    "end_gcode": ESTIMATE_END_GCODE,
                    "autoemit_temperature_commands": "0",
                },
            )

            if speed == "fast":
                overrides = dict(FAST_OVERRIDES)
                if material in MATERIAL_MVS:
                    overrides["filament_max_volumetric_speed"] = (
                        MATERIAL_MVS[material]
                    )
                append_overrides(target, overrides)

            if material == "TPU":
                overrides = dict(TPU_OVERRIDES)
                overrides["filament_max_volumetric_speed"] = TPU_MVS[speed]
                append_overrides(target, overrides)

            if material == "ABS":
                append_overrides(target, ABS_OVERRIDES)

    return 1 if failures else 0


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Generate PrusaSlicer profile INIs for the print bake."
    )
    parser.add_argument(
        "--slicer",
        default="prusa-slicer",
        help="PrusaSlicer executable.",
    )
    parser.add_argument(
        "--output",
        default=str(Path(__file__).resolve().parent
                    / "profiles" / "prusa_mk4s"),
        help="Output directory for generated INIs.",
    )
    parser.add_argument(
        "--force",
        action="store_true",
        help="Overwrite existing INIs.",
    )
    args = parser.parse_args()
    return generate(
        args.slicer,
        Path(args.output).resolve(),
        args.force,
    )


if __name__ == "__main__":
    raise SystemExit(main())
