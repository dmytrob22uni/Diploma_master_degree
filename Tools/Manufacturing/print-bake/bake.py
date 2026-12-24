#!/usr/bin/env python3
"""Bake PrusaSlicer print estimates into a per-printer JSON profile.

The Unity editor tool exports prefabs to STL and writes manifest.json. This
script runs PrusaSlicer for every requested material / layer / speed / infill /
support / scale cell, parses the G-code header, and writes a diffable JSON
profile that the Unity ScriptedImporter turns into a runtime asset.

Standard library only. PrusaSlicer is an authoring-time dependency.
"""

from __future__ import annotations

import argparse
import collections
import concurrent.futures
import hashlib
import json
import math
import os
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import threading
import time
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

import derive

SCHEMA_VERSION = 2
CACHE_VERSION = 3
PERMUTATION_COUNT = 54

ResultKey = tuple[str, str, str, str, str, str, str, int]

LAYER_NAMES = ("Draft", "Normal", "Fine")
LAYER_KEYS = ("draft", "normal", "fine")
SPEED_NAMES = ("Slow", "Normal", "Fast")
SPEED_KEYS = ("slow", "normal", "fast")
INFILL_NAMES = ("None", "Grid", "Gyroid")
INFILL_KEYS = ("none", "grid", "gyroid")
SUPPORTS_NAMES = ("None", "Auto")

TIME_RE = re.compile(
    r"^;\s*estimated printing time \(normal mode\)\s*=\s*(.+)$",
    re.MULTILINE,
)
FILAMENT_MM_RE = re.compile(
    r"^;\s*filament used \[mm\]\s*=\s*(.+)$",
    re.MULTILINE,
)
TIME_PART_RE = re.compile(r"(\d+(?:\.\d+)?)\s*([dhms])")


class BakeError(RuntimeError):
    pass


@dataclass(frozen=True)
class Job:
    object_id: str
    object_hash: str
    stl_path: Path
    slicer_version: str
    material: str
    speed: str
    profile_path: Path
    profile_hash: str
    layer_name: str
    layer_mm: float
    infill_name: str
    pattern: str
    density_percent: float
    supports_name: str
    supports_enabled: bool
    scale: float
    scale_index: int

    @property
    def cache_key(self) -> str:
        return "|".join(
            [
                f"v{CACHE_VERSION}",
                self.slicer_version,
                self.object_hash,
                self.profile_hash,
                f"{self.layer_mm:.6f}",
                self.pattern,
                f"{self.density_percent:.4f}",
                self.supports_name,
                f"{self.scale:.6f}",
            ]
        )


def is_current_cache_key(
    key: str,
    layer_heights: list[float] | None = None,
    scales: list[float] | None = None,
) -> bool:
    """Return whether a cache key matches the current format and optional axes."""

    parts = str(key).split("|")

    if len(parts) != 9 or parts[0] != f"v{CACHE_VERSION}":
        return False

    try:
        layer = float(parts[4])
        scale = float(parts[8])
    except ValueError:
        return False

    if layer_heights is not None and not any(
        abs(layer - float(value)) <= 1e-6 for value in layer_heights
    ):
        return False

    if scales is not None and not any(
        abs(scale - float(value)) <= 1e-6 for value in scales
    ):
        return False

    return True


def repo_root() -> Path:
    return Path(__file__).resolve().parents[3]


def pipeline_dir() -> Path:
    return Path(__file__).resolve().parent


def parse_csv(value: str | None) -> list[str]:
    if not value:
        return []
    return [part.strip() for part in value.split(",") if part.strip()]


def parse_scales(value: str | None, fallback: list[float]) -> list[float]:
    if not value:
        scales = list(fallback)
    else:
        scales = []
        for part in parse_csv(value):
            try:
                scales.append(float(part))
            except ValueError as exc:
                raise BakeError(f"Invalid scale value: {part!r}") from exc

    if not scales:
        raise BakeError("At least one scale point is required.")

    if not any(abs(scale - 1.0) <= 1e-6 for scale in scales):
        scales.append(1.0)

    for scale in scales:
        if scale <= 0.0:
            raise BakeError("Scale points must be positive.")

    unique = sorted({round(scale, 6) for scale in scales})
    if len(unique) < 2:
        raise BakeError("At least two distinct scale points are required.")
    return unique


def parse_printer_value_map(
    value: str | None,
    option: str,
) -> dict[str, str]:
    """Parse ``printer=value;printer2=value`` CLI override maps."""

    result: dict[str, str] = {}
    if not value:
        return result

    for entry in str(value).split(";"):
        entry = entry.strip()
        if not entry:
            continue
        if "=" not in entry:
            raise BakeError(
                f"Invalid {option} entry {entry!r}; expected printer=value."
            )
        printer_id, raw_value = entry.split("=", 1)
        printer_id = printer_id.strip()
        if not printer_id:
            raise BakeError(
                f"Invalid {option} entry {entry!r}; missing printer id."
            )
        if printer_id in result:
            raise BakeError(
                f"Duplicate printer '{printer_id}' in {option}."
            )
        result[printer_id] = raw_value.strip()
    return result


def parse_printer_material_map(
    value: str | None,
) -> dict[str, list[str]]:
    raw_map = parse_printer_value_map(value, "--printer-materials")
    return {
        printer_id: parse_csv(raw)
        for printer_id, raw in raw_map.items()
    }


def parse_printer_scale_map(
    value: str | None,
) -> dict[str, str]:
    result = parse_printer_value_map(value, "--printer-scales")
    for printer_id, raw_value in result.items():
        if not raw_value.strip():
            raise BakeError(
                f"Invalid --printer-scales entry for '{printer_id}'; "
                "expected a non-empty comma-separated scale list."
            )
    return result


def load_json(path: Path) -> Any:
    try:
        return json.loads(path.read_text(encoding="utf-8-sig"))
    except FileNotFoundError as exc:
        raise BakeError(f"Missing file: {path}") from exc
    except json.JSONDecodeError as exc:
        raise BakeError(f"Invalid JSON in {path}: {exc}") from exc


def write_json(path: Path, value: Any) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".tmp")
    temporary.write_text(
        json.dumps(value, indent=2) + "\n",
        encoding="utf-8",
    )
    os.replace(temporary, path)


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def resolve_slicer(value: str | None) -> Path:
    candidate = value or os.environ.get("PRUSA_SLICER") or "prusa-slicer"
    path = shutil.which(candidate)
    if path is None:
        raise BakeError(
            f"PrusaSlicer executable not found: {candidate}. "
            "Install it or pass --prusa-slicer."
        )
    return Path(path)


def slicer_version(executable: Path) -> str:
    try:
        result = subprocess.run(
            [str(executable), "--help"],
            capture_output=True,
            text=True,
            check=False,
        )
    except OSError as exc:
        raise BakeError(
            f"Could not run PrusaSlicer executable {executable}: {exc}"
        ) from exc
    text = (
        (result.stdout or "") + "\n" + (result.stderr or "")
    ).strip()
    for line in text.splitlines():
        match = re.search(r"PrusaSlicer-([^\s]+)", line)
        if match:
            return match.group(1)
    if result.returncode != 0:
        detail = (
            text.splitlines()[0]
            if text
            else f"exit code {result.returncode}"
        )
        raise BakeError(
            f"PrusaSlicer failed to run ({executable} --help): {detail}. "
            "Install a working headless PrusaSlicer or pass --prusa-slicer."
        )
    return text.splitlines()[0] if text else "unknown"


def slicer_cache_identity(executable: Path, version: str) -> str:
    """Return the cache-key identity for the resolved slicer executable.

    The reported PrusaSlicer version is enough for a native install. The
    optional Docker wrapper, however, can point at a mutable image tag; include
    the wrapper script hash and configured image reference so changing either
    invalidates cached cells.
    """

    try:
        resolved = executable.resolve()
    except OSError:
        resolved = executable

    if resolved.name == "prusa-slicer-docker.sh":
        wrapper_hash = (
            sha256_file(resolved)[:12] if resolved.is_file() else "missing"
        )
        image = os.environ.get(
            "PRUSA_SLICER_DOCKER_IMAGE",
            "ghcr.io/raykholo/prusaslicer:latest",
        )
        image_hash = hashlib.sha256(image.encode("utf-8")).hexdigest()[:12]
        local_image_id = docker_image_id(image)
        image_identity = (
            hashlib.sha256(local_image_id.encode("utf-8")).hexdigest()[:12]
            if local_image_id
            else "no-local-id"
        )
        return (
            f"{version}+docker-{wrapper_hash}-{image_hash}-"
            f"{image_identity}"
        )

    return version


def docker_image_id(image: str) -> str:
    """Return the local Docker image ID for cache invalidation, if known."""

    try:
        result = subprocess.run(
            ["docker", "image", "inspect", "--format", "{{.Id}}", image],
            capture_output=True,
            text=True,
            check=False,
            timeout=5,
        )
    except (OSError, subprocess.SubprocessError):
        return ""
    if result.returncode != 0:
        return ""
    return (result.stdout or "").strip()


def load_printers(
    selected: list[str],
    errors: list[str],
) -> list[dict[str, Any]]:
    directory = pipeline_dir() / "printers"
    if not directory.is_dir():
        errors.append(f"Missing printer config directory: {directory}")
        return []

    configs: list[dict[str, Any]] = []
    for path in sorted(directory.glob("*.json")):
        try:
            config = load_json(path)
        except BakeError as exc:
            errors.append(str(exc))
            continue

        printer_id = config.get("id")
        if not printer_id:
            errors.append(f"Printer config has no id: {path}")
            continue

        if selected and printer_id not in selected:
            continue

        configs.append(config)

    if selected:
        found = {config["id"] for config in configs}
        for printer_id in selected:
            if printer_id not in found:
                errors.append(f"Unknown printer config: {printer_id}")

    if not configs:
        errors.append("No printer configs selected.")
    return configs


def validate_config(
    config: dict[str, Any],
    errors: list[str],
) -> None:
    printer_id = config.get("id", "?")

    layer_heights = config.get("layerHeightsMm")
    if (
        not isinstance(layer_heights, list)
        or len(layer_heights) != 3
        or any(float(value) <= 0.0 for value in layer_heights)
    ):
        errors.append(
            f"{printer_id}: layerHeightsMm must contain three positive "
            "values (Draft, Normal, Fine)."
        )

    scales = config.get("scalePoints")
    if (
        not isinstance(scales, list)
        or len(scales) < 2
        or any(float(value) <= 0.0 for value in scales)
        or not any(abs(float(value) - 1.0) <= 1e-6 for value in scales)
    ):
        errors.append(
            f"{printer_id}: scalePoints must contain at least two positive "
            "values and include 1.0."
        )

    infill = config.get("infill")
    if not isinstance(infill, list):
        errors.append(f"{printer_id}: infill must be a list.")
    else:
        by_preset = {
            str(entry.get("preset", "")): entry
            for entry in infill
            if isinstance(entry, dict)
        }
        for preset in INFILL_KEYS:
            entry = by_preset.get(preset)
            if not entry:
                errors.append(
                    f"{printer_id}: missing infill preset '{preset}'."
                )
                continue
            pattern = entry.get("pattern")
            density = entry.get("densityPercent")
            if not isinstance(pattern, str) or not pattern:
                errors.append(
                    f"{printer_id}: infill '{preset}' has no pattern."
                )
            if not isinstance(density, (int, float)) or not (
                0.0 <= float(density) <= 100.0
            ):
                errors.append(
                    f"{printer_id}: infill '{preset}' density must be 0..100."
                )

    profiles = config.get("profiles")
    if not isinstance(profiles, list) or not profiles:
        errors.append(f"{printer_id}: no profiles are configured.")
        return

    by_material: dict[str, dict[str, dict[str, Any]]] = {}
    for profile in profiles:
        if not isinstance(profile, dict):
            errors.append(f"{printer_id}: a profile entry is not an object.")
            continue
        material = str(profile.get("material", "")).upper()
        speed = str(profile.get("speed", "")).lower()
        if material not in {"PLA", "PETG", "ABS", "TPU"}:
            errors.append(
                f"{printer_id}: unsupported material '{material}'."
            )
            continue
        if speed not in SPEED_KEYS:
            errors.append(
                f"{printer_id}/{material}: unknown speed '{speed}'."
            )
            continue
        by_material.setdefault(material, {})[speed] = profile

    for material, speeds in by_material.items():
        for speed in SPEED_KEYS:
            profile = speeds.get(speed)
            if not profile:
                errors.append(
                    f"{printer_id}/{material}: missing '{speed}' profile."
                )
                continue
            ini = profile.get("ini")
            if not ini:
                errors.append(
                    f"{printer_id}/{material}/{speed}: no ini path."
                )
                continue
            path = pipeline_dir() / str(ini)
            if not path.is_file():
                errors.append(
                    f"{printer_id}/{material}/{speed}: missing {path}."
                )

    output = config.get("output")
    if not output:
        errors.append(f"{printer_id}: no output path.")
    elif not str(output).endswith(".printprofile"):
        errors.append(
            f"{printer_id}: output must end with .printprofile."
        )


def parse_time(text: str) -> float:
    total = 0.0
    for value, unit in TIME_PART_RE.findall(text):
        amount = float(value)
        if unit == "d":
            total += amount * 86400.0
        elif unit == "h":
            total += amount * 3600.0
        elif unit == "m":
            total += amount * 60.0
        else:
            total += amount
    return total


def parse_filament_mm(text: str) -> float:
    total = 0.0
    for part in text.split(","):
        part = part.strip()
        if part:
            total += float(part)
    return total


def parse_toolpath_meters(path: Path) -> float:
    """Return the XYZ distance travelled by the object print moves.

    The estimate profiles disable arc fitting, but G2/G3 with I/J is still
    handled so a profile change cannot silently produce a wrong visual speed.
    The pre-print start G-code is excluded; it is a fixed startup cost and its
    home position is not encoded as a normal move.
    """
    current: tuple[float, float, float] | None = None
    absolute = True
    in_print = False
    distance = 0.0
    argument_re = re.compile(r"([A-Za-z])([-+]?(?:\d+(?:\.\d*)?|\.\d+))")

    with path.open("r", encoding="utf-8", errors="replace") as stream:
        for raw_line in stream:
            line = raw_line.split(";", 1)[0].strip()

            if not line:
                if raw_line.strip().upper() == ";LAYER_CHANGE":
                    in_print = True
                continue

            words = argument_re.findall(line)
            if not words:
                continue

            command = words[0][0].upper() + words[0][1]
            args = {
                key.upper(): float(value)
                for key, value in words[1:]
            }

            if command == "G90":
                absolute = True
                continue
            if command == "G91":
                absolute = False
                continue
            if command == "G92":
                if current is not None and any(
                    axis in args for axis in ("X", "Y", "Z")
                ):
                    x, y, z = current
                    current = (
                        args.get("X", x),
                        args.get("Y", y),
                        args.get("Z", z),
                    )
                continue
            if command == "G28":
                current = None
                continue
            if command not in ("G0", "G1", "G2", "G3"):
                continue
            if not in_print:
                continue

            if current is None:
                # The first print move establishes the local origin. Do not
                # count the jump from the machine home into the toolpath.
                if any(axis in args for axis in ("X", "Y", "Z")):
                    current = (
                        args.get("X", 0.0),
                        args.get("Y", 0.0),
                        args.get("Z", 0.0),
                    )
                continue

            x, y, z = current
            target_x = args.get("X", x)
            target_y = args.get("Y", y)
            target_z = args.get("Z", z)

            if not absolute:
                target_x += x
                target_y += y
                target_z += z

            if command in ("G0", "G1"):
                distance += math.dist(
                    (x, y, z),
                    (target_x, target_y, target_z),
                )
            else:
                # G2/G3. Prefer the I/J centre form; fall back to the chord
                # if R or a degenerate arc is used.
                arc = 0.0
                i = args.get("I", 0.0)
                j = args.get("J", 0.0)

                if i != 0.0 or j != 0.0:
                    cx = x + i
                    cy = y + j
                    radius = math.hypot(x - cx, y - cy)
                    end_radius = math.hypot(target_x - cx, target_y - cy)

                    if (
                        radius > 1e-6
                        and abs(radius - end_radius) <= max(0.05, radius * 0.05)
                    ):
                        start_angle = math.atan2(y - cy, x - cx)
                        end_angle = math.atan2(
                            target_y - cy,
                            target_x - cx,
                        )
                        if command == "G2":
                            sweep = (start_angle - end_angle) % (
                                2.0 * math.pi
                            )
                        else:
                            sweep = (end_angle - start_angle) % (
                                2.0 * math.pi
                            )

                        if sweep <= 1e-9:
                            sweep = 2.0 * math.pi
                        arc = radius * sweep

                if arc <= 0.0:
                    arc = math.dist(
                        (x, y),
                        (target_x, target_y),
                    )

                distance += math.hypot(arc, target_z - z)

            current = (target_x, target_y, target_z)

    return distance / 1000.0


def read_gcode_summary(path: Path) -> str:
    """Return the head and footer of a G-code file without overlapping lines.

    PrusaSlicer writes estimate metadata in the header and footer. For short
    files the two windows cover the whole file exactly once; summing every
    line once avoids double-counting filament when the windows overlap.
    """

    head: list[str] = []
    tail: collections.deque[str] = collections.deque(maxlen=1600)

    with path.open("r", encoding="utf-8", errors="replace") as stream:
        for index, line in enumerate(stream):
            if index < 1200:
                head.append(line)
            else:
                tail.append(line)

    return "".join(head) + "".join(tail)


def parse_gcode(path: Path) -> tuple[float, float, float]:
    header = read_gcode_summary(path)

    time_match = TIME_RE.search(header)
    if not time_match:
        raise BakeError(
            "G-code header has no 'estimated printing time (normal mode)'."
        )
    seconds = parse_time(time_match.group(1))
    if seconds <= 0.0:
        raise BakeError("G-code estimated print time is zero.")

    filament_matches = FILAMENT_MM_RE.findall(header)
    if not filament_matches:
        raise BakeError("G-code header has no 'filament used [mm]'.")

    filament_mm = sum(parse_filament_mm(value) for value in filament_matches)
    meters = filament_mm / 1000.0
    if meters <= 0.0:
        raise BakeError("G-code filament use is zero.")

    toolpath_meters = parse_toolpath_meters(path)
    if toolpath_meters <= 0.0:
        raise BakeError("G-code toolpath length is zero.")

    return seconds, meters, toolpath_meters


def _terminate_process_group(process: subprocess.Popen[str], sig: int) -> None:
    try:
        if os.name == "posix":
            os.killpg(process.pid, sig)
        elif sig == signal.SIGKILL:
            process.kill()
        else:
            process.terminate()
    except (ProcessLookupError, PermissionError):
        pass


def _run_capture(
    command: list[str],
    cancel_path: Path | None,
) -> subprocess.CompletedProcess[str]:
    if cancel_path is None:
        return subprocess.run(
            command,
            capture_output=True,
            text=True,
            check=False,
        )

    process = subprocess.Popen(
        command,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
        start_new_session=(os.name == "posix"),
    )
    try:
        while True:
            try:
                stdout, stderr = process.communicate(timeout=0.25)
                return subprocess.CompletedProcess(
                    command,
                    process.returncode,
                    stdout,
                    stderr,
                )
            except subprocess.TimeoutExpired:
                if not cancel_path.exists():
                    continue

                _terminate_process_group(process, signal.SIGTERM)
                deadline = time.monotonic() + 2.0
                while (
                    process.poll() is None
                    and time.monotonic() < deadline
                ):
                    time.sleep(0.05)
                if process.poll() is None:
                    _terminate_process_group(process, signal.SIGKILL)

                try:
                    process.communicate(timeout=5.0)
                except subprocess.TimeoutExpired:
                    _terminate_process_group(process, signal.SIGKILL)
                    process.communicate()
                raise BakeError("Bake cancelled.")
    finally:
        if process.poll() is None:
            _terminate_process_group(process, signal.SIGKILL)
            try:
                process.communicate(timeout=2.0)
            except subprocess.TimeoutExpired:
                pass


def run_job(
    job: Job,
    executable: Path,
    threads: int,
    gcode_dir: Path,
    cancel_path: Path | None = None,
) -> tuple[float, float, float]:
    if cancel_path is not None and cancel_path.exists():
        raise BakeError("Bake cancelled.")

    gcode_dir.mkdir(parents=True, exist_ok=True)
    handle, name = tempfile.mkstemp(
        prefix=f"{job.object_id}_",
        suffix=".gcode",
        dir=str(gcode_dir),
    )
    os.close(handle)
    gcode_path = Path(name)
    gcode_path.unlink(missing_ok=True)

    command = [
        str(executable),
        "--export-gcode",
        "--load",
        str(job.profile_path),
        "--layer-height",
        f"{job.layer_mm}",
        "--fill-pattern",
        job.pattern,
        "--fill-density",
        f"{job.density_percent}%",
        f"--support-material={1 if job.supports_enabled else 0}",
        f"--support-material-auto={1 if job.supports_enabled else 0}",
        "--scale",
        f"{job.scale}",
        "--loglevel",
        "2",
        "--threads",
        str(threads),
        "-o",
        str(gcode_path),
        str(job.stl_path),
    ]

    try:
        result = _run_capture(command, cancel_path)
        if result.returncode != 0:
            details = (result.stderr or result.stdout or "").strip()
            raise BakeError(
                f"PrusaSlicer failed for {job.object_id}/"
                f"{job.material}/{job.speed}/{job.layer_name}/"
                f"{job.infill_name}/{job.supports_name}/"
                f"scale {job.scale}: {details[-2000:]}"
            )
        if not gcode_path.is_file():
            raise BakeError(
                f"PrusaSlicer produced no G-code for {job.object_id}."
            )
        return parse_gcode(gcode_path)
    finally:
        gcode_path.unlink(missing_ok=True)


def _cached_result(
    cached: dict[str, Any],
) -> tuple[float, float, float] | None:
    try:
        seconds = float(cached["seconds"])
        meters = float(cached["meters"])
        toolpath_meters = float(cached["toolpathMeters"])
    except (KeyError, TypeError, ValueError):
        return None

    if seconds <= 0.0 or meters <= 0.0 or toolpath_meters <= 0.0:
        return None

    return seconds, meters, toolpath_meters


class StatusWriter:
    def __init__(self, path: Path, total: int) -> None:
        self.path = path
        self.total = total
        self.completed = 0
        self.current = ""
        self.errors: list[str] = []
        self._lock = threading.Lock()
        self._started = datetime.now(timezone.utc).isoformat()

    def update(self, current: str) -> None:
        with self._lock:
            self.current = current
            self._write_locked("running")

    def add_error(self, error: str) -> None:
        with self._lock:
            self.errors.append(error)

    def finish(self, state: str, output: str | None = None) -> None:
        with self._lock:
            self._write_locked(state, output)

    def _write_locked(self, state: str, output: str | None = None) -> None:
        write_json(
            self.path,
            {
                "state": state,
                "startedAtUtc": self._started,
                "updatedAtUtc": datetime.now(timezone.utc).isoformat(),
                "total": self.total,
                "completed": self.completed,
                "current": self.current,
                "errors": self.errors,
                "output": output,
            },
        )


def mark_status_error(path: Path, error: BaseException) -> None:
    """Best-effort transition of an existing status file to error."""

    if not path.is_file():
        return
    try:
        value = load_json(path)
        if not isinstance(value, dict):
            return
        value["state"] = "error"
        value["updatedAtUtc"] = datetime.now(timezone.utc).isoformat()
        errors = value.get("errors")
        if not isinstance(errors, list):
            errors = []
            value["errors"] = errors
        errors.append(str(error))
        write_json(path, value)
    except Exception:  # noqa: BLE001
        # Status reporting must never hide the original bake failure.
        pass


def record_status_error(path: Path, error: BaseException) -> None:
    """Record a failed bake attempt, creating status.json if needed."""

    if path.is_file():
        mark_status_error(path, error)
        return
    try:
        now = datetime.now(timezone.utc).isoformat()
        write_json(
            path,
            {
                "state": "error",
                "startedAtUtc": now,
                "updatedAtUtc": now,
                "total": 0,
                "completed": 0,
                "current": "",
                "errors": [str(error)],
                "output": None,
            },
        )
    except Exception:  # noqa: BLE001
        # Status reporting must never hide the original bake failure.
        pass


def build_jobs(
    config: dict[str, Any],
    objects: list[dict[str, Any]],
    selected_materials: set[str],
    scales: list[float],
    slicer_version: str,
    errors: list[str],
) -> tuple[list[Job], dict[str, Any]]:
    printer_id = config["id"]
    layer_heights = [float(value) for value in config["layerHeightsMm"]]
    infill_by_preset = {
        str(entry["preset"]): entry
        for entry in config["infill"]
        if isinstance(entry, dict)
    }

    profiles_by_material: dict[str, dict[str, dict[str, Any]]] = {}
    for profile in config["profiles"]:
        material = str(profile["material"]).upper()
        speed = str(profile["speed"]).lower()
        profiles_by_material.setdefault(material, {})[speed] = profile

    materials = sorted(profiles_by_material)
    if selected_materials:
        materials = [
            material for material in materials
            if material in selected_materials
        ]

    if not materials:
        errors.append(f"{printer_id}: no materials are selected.")
        return [], {}

    jobs: list[Job] = []
    profile_cache: dict[Path, tuple[str, str]] = {}
    errors_before = len(errors)

    for material in materials:
        speeds = profiles_by_material[material]
        for speed_key in SPEED_KEYS:
            profile = speeds.get(speed_key)
            if not profile:
                errors.append(
                    f"{printer_id}/{material}: missing '{speed_key}' profile."
                )
                continue
            profile_path = pipeline_dir() / str(profile["ini"])
            if not profile_path.is_file():
                errors.append(
                    f"{printer_id}/{material}/{speed_key}: missing " +
                    str(profile_path)
                )
                continue
            if profile_path not in profile_cache:
                profile_cache[profile_path] = (
                    str(profile_path),
                    sha256_file(profile_path),
                )
            _, profile_hash = profile_cache[profile_path]

            for layer_index, layer_name in enumerate(LAYER_NAMES):
                layer_mm = layer_heights[layer_index]
                for infill_key, infill_name in zip(INFILL_KEYS, INFILL_NAMES):
                    infill = infill_by_preset.get(infill_key)
                    if not infill:
                        errors.append(
                            f"{printer_id}: missing infill '{infill_key}'."
                        )
                        continue
                    pattern = str(infill["pattern"])
                    density = float(infill["densityPercent"])
                    for supports_name in SUPPORTS_NAMES:
                        supports_enabled = supports_name == "Auto"
                        for scale_index, scale in enumerate(scales):
                            for obj in objects:
                                jobs.append(
                                    Job(
                                        object_id=str(obj["objectId"]),
                                        object_hash=str(obj["hash"]),
                                        stl_path=Path(str(obj["stlPath"])),
                                        slicer_version=slicer_version,
                                        material=material,
                                        speed=speed_key,
                                        profile_path=profile_path,
                                        profile_hash=profile_hash,
                                        layer_name=layer_name,
                                        layer_mm=layer_mm,
                                        infill_name=infill_name,
                                        pattern=pattern,
                                        density_percent=density,
                                        supports_name=supports_name,
                                        supports_enabled=supports_enabled,
                                        scale=scale,
                                        scale_index=scale_index,
                                    )
                                )

    if len(errors) != errors_before:
        return [], {}

    return jobs, profiles_by_material


def find_object(
    profile: dict[str, Any] | None,
    object_id: str,
) -> dict[str, Any] | None:
    if not profile:
        return None

    for obj in profile.get("objects", []):
        if str(obj.get("objectId", "")) == object_id:
            return obj

    return None


def existing_object_source(obj: dict[str, Any]) -> str:
    return str(obj.get("source", "full")).lower()


def build_anchor_jobs(
    config: dict[str, Any],
    objects: list[dict[str, Any]],
    materials: list[str],
    anchors: list[dict[str, Any]],
    scales: list[float],
    slicer_version: str,
    errors: list[str],
) -> list[Job]:
    printer_id = config["id"]
    layer_heights = [float(value) for value in config["layerHeightsMm"]]
    infill_by_preset = {
        str(entry["preset"]).lower(): entry
        for entry in config.get("infill", [])
        if isinstance(entry, dict)
    }
    profiles: dict[str, dict[str, dict[str, Any]]] = {}

    for profile in config.get("profiles", []):
        material = str(profile.get("material", "")).upper()
        speed = str(profile.get("speed", "")).lower()
        profiles.setdefault(material, {})[speed] = profile

    jobs: list[Job] = []
    profile_cache: dict[Path, str] = {}
    errors_before = len(errors)

    for material in materials:
        speeds = profiles.get(material)
        if not speeds:
            errors.append(f"{printer_id}: no profiles for {material}.")
            continue

        for anchor in anchors:
            layer_name = str(anchor["layer"])
            speed_name = str(anchor["speed"])
            speed_key = SPEED_KEYS[SPEED_NAMES.index(speed_name)]
            profile = speeds.get(speed_key)

            if profile is None:
                errors.append(
                    f"{printer_id}/{material}: missing '{speed_key}' profile."
                )
                continue

            profile_path = pipeline_dir() / str(profile["ini"])

            if not profile_path.is_file():
                errors.append(
                    f"{printer_id}/{material}/{speed_key}: missing " +
                    str(profile_path)
                )
                continue

            if profile_path not in profile_cache:
                profile_cache[profile_path] = sha256_file(profile_path)

            infill = infill_by_preset.get(str(anchor["infill"]).lower())

            if infill is None:
                errors.append(
                    f"{printer_id}: missing infill '{anchor['infill']}'."
                )
                continue

            layer_index = LAYER_NAMES.index(layer_name)
            supports_name = str(anchor["supports"])
            scale = float(anchor["scale"])

            try:
                scale_index = derive.scale_index(scales, scale)
            except derive.DeriveError as exc:
                errors.append(str(exc))
                continue

            for obj in objects:
                jobs.append(
                    Job(
                        object_id=str(obj["objectId"]),
                        object_hash=str(obj["hash"]),
                        stl_path=Path(str(obj["stlPath"])),
                        slicer_version=slicer_version,
                        material=material,
                        speed=speed_key,
                        profile_path=profile_path,
                        profile_hash=profile_cache[profile_path],
                        layer_name=layer_name,
                        layer_mm=layer_heights[layer_index],
                        infill_name=str(anchor["infill"]),
                        pattern=str(infill["pattern"]),
                        density_percent=float(infill["densityPercent"]),
                        supports_name=supports_name,
                        supports_enabled=supports_name == "Auto",
                        scale=scale,
                        scale_index=scale_index,
                    )
                )

    if len(errors) != errors_before:
        return []

    return jobs


def load_existing_profile(path: Path) -> dict[str, Any] | None:
    if not path.is_file():
        return None
    value = load_json(path)
    if not isinstance(value, dict):
        raise BakeError(f"Existing profile is not a JSON object: {path}")
    return value


def merge_profile(
    existing: dict[str, Any] | None,
    printer_id: str,
    layer_heights: list[float],
    scales: list[float],
    materials: list[str],
    new_objects: list[dict[str, Any]],
    version: str,
    calibration: dict[str, Any],
) -> dict[str, Any]:
    if existing:
        existing_scales = [
            round(float(value), 6) for value in existing.get("scalePoints", [])
        ]
        if existing_scales != [round(float(value), 6) for value in scales]:
            raise BakeError(
                f"{printer_id}: scale points do not match the existing " +
                f"profile ({existing_scales} vs {scales})."
            )

    objects: list[dict[str, Any]] = []
    replacements = {
        str(obj.get("objectId", "")): obj for obj in new_objects
    }

    if existing:
        for obj in existing.get("objects", []):
            object_id = str(obj.get("objectId", ""))
            objects.append(replacements.pop(object_id, obj))

    for obj in new_objects:
        object_id = str(obj.get("objectId", ""))
        if object_id in {str(item.get("objectId", "")) for item in objects}:
            continue
        objects.append(obj)

    declared_materials = {str(value).upper() for value in materials}
    for obj in objects:
        object_id = str(obj.get("objectId", ""))
        present = {
            str(material.get("material", "")).upper()
            for material in obj.get("materials", [])
            if isinstance(material, dict)
        }
        missing = sorted(declared_materials - present)
        if missing:
            raise BakeError(
                f"{printer_id}: object '{object_id}' is missing header "
                f"material(s) {missing}; re-bake every object for the new "
                "material set."
            )

    return {
        "schemaVersion": SCHEMA_VERSION,
        "printerId": printer_id,
        "generatedAtUtc": datetime.now(timezone.utc).isoformat(),
        "prusaSlicerVersion": version,
        "layerHeightsMm": layer_heights,
        "scalePoints": scales,
        "materials": materials,
        "calibration": calibration,
        "objects": objects,
    }


def run_jobs(
    configs: list[dict[str, Any]],
    jobs_by_printer: dict[str, list[Job]],
    work_dir: Path,
    executable: Path,
    args: argparse.Namespace,
) -> tuple[
    dict[ResultKey, tuple[float, float, float]],
    list[str],
    StatusWriter,
]:
    all_jobs = [
        job
        for config in configs
        for job in jobs_by_printer.get(str(config["id"]), [])
    ]
    status = StatusWriter(work_dir / "status.json", len(all_jobs))
    status.update("starting")
    started = time.monotonic()
    cache_dir = pipeline_dir() / ".cache"
    cache_dir.mkdir(parents=True, exist_ok=True)
    caches: dict[str, dict[str, dict[str, float]]] = {}

    for config in configs:
        printer_id = str(config["id"])
        caches[printer_id] = load_cache(
            cache_dir / f"{printer_id}.json"
        )

    results: dict[ResultKey, tuple[float, float, float]] = {}
    cache_lock = threading.Lock()
    cancel_path = work_dir / "cancel"
    threads = max(1, (os.cpu_count() or 4) // max(1, args.jobs))

    def save_caches() -> None:
        with cache_lock:
            for cache_printer_id, cache in caches.items():
                write_json(
                    cache_dir / f"{cache_printer_id}.json",
                    cache,
                )

    def execute(job: Job, printer_id: str) -> tuple[
        ResultKey,
        tuple[float, float, float],
    ]:
        if cancel_path.exists():
            raise BakeError("Bake cancelled.")

        with cache_lock:
            cached = caches[printer_id].get(job.cache_key)

        key = (
            printer_id,
            job.object_id,
            job.material,
            job.layer_name,
            job.speed,
            job.infill_name,
            job.supports_name,
            job.scale_index,
        )

        if cached is not None and not args.force:
            cached_result = _cached_result(cached)
            if cached_result is not None:
                return key, cached_result

        seconds, meters, toolpath_meters = run_job(
            job,
            executable,
            threads,
            work_dir / "gcode",
            cancel_path,
        )

        with cache_lock:
            caches[printer_id][job.cache_key] = {
                "seconds": seconds,
                "meters": meters,
                "toolpathMeters": toolpath_meters,
            }

        return key, (seconds, meters, toolpath_meters)

    failures: list[str] = []
    completed = 0

    with concurrent.futures.ThreadPoolExecutor(
        max_workers=max(1, args.jobs)
    ) as executor:
        future_map: dict[
            concurrent.futures.Future,
            tuple[Job, str],
        ] = {}

        for config in configs:
            printer_id = str(config["id"])
            for job in jobs_by_printer.get(printer_id, []):
                future = executor.submit(execute, job, printer_id)
                future_map[future] = (job, printer_id)

        try:
            for future in concurrent.futures.as_completed(future_map):
                job, printer_id = future_map[future]
                completed += 1
                status.completed = completed
                status.update(
                    f"{printer_id}/{job.object_id}/{job.material}/"
                    f"{job.layer_name}/{job.speed}/{job.infill_name}/"
                    f"{job.supports_name}/scale {job.scale}"
                )

                try:
                    key, value = future.result()
                    results[key] = value
                except Exception as exc:  # noqa: BLE001
                    message = str(exc)
                    failures.append(message)
                    status.add_error(message)
                    print(f"ERROR: {message}", flush=True)

                if completed % 10 == 0 or completed == len(all_jobs):
                    save_caches()
                    elapsed = time.monotonic() - started
                    print(
                        f"[{completed}/{len(all_jobs)}] "
                        f"{elapsed:0.1f}s",
                        flush=True,
                    )

                if cancel_path.exists():
                    print("Cancel requested; stopping new jobs.", flush=True)
                    if "Bake cancelled." not in failures:
                        failures.append("Bake cancelled.")
                    for pending in future_map:
                        pending.cancel()
                    break
        except KeyboardInterrupt:
            print("Interrupted.", flush=True)
            for pending in future_map:
                pending.cancel()
            failures.append("Interrupted.")

    save_caches()
    return results, failures, status


def load_cache(path: Path) -> dict[str, dict[str, float]]:
    if not path.is_file():
        return {}
    try:
        value = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, json.JSONDecodeError):
        return {}
    if not isinstance(value, dict):
        return {}
    # Drop obsolete key formats instead of rewriting them on every save.
    return {
        key: cached
        for key, cached in value.items()
        if isinstance(key, str)
        and isinstance(cached, dict)
        and is_current_cache_key(key)
    }


def build_profile(
    config: dict[str, Any],
    objects: list[dict[str, Any]],
    materials: list[str],
    scales: list[float],
    results: dict[ResultKey, tuple[float, float, float]],
    slicer: Path,
    version: str,
) -> dict[str, Any]:
    printer_id = config["id"]
    layer_heights = [float(value) for value in config["layerHeightsMm"]]
    supports_threshold = float(
        config.get("supportsOverhangThresholdPercent", 5.0)
    )

    object_results: list[dict[str, Any]] = []

    for obj in objects:
        object_id = str(obj["objectId"])
        overhang = float(obj.get("overhangPercent", 0.0))
        supports_required = overhang >= supports_threshold

        material_results: list[dict[str, Any]] = []

        for material in materials:
            entries: list[dict[str, Any]] = []

            for layer_name in LAYER_NAMES:
                for speed_key, speed_name in zip(SPEED_KEYS, SPEED_NAMES):
                    for infill_name in INFILL_NAMES:
                        for supports_name in SUPPORTS_NAMES:
                            seconds: list[float] = []
                            meters: list[float] = []
                            toolpath_meters: list[float] = []
                            missing = False

                            for scale_index in range(len(scales)):
                                key = (
                                    printer_id,
                                    object_id,
                                    material,
                                    layer_name,
                                    speed_key,
                                    infill_name,
                                    supports_name,
                                    scale_index,
                                )
                                result = results.get(key)
                                if result is None:
                                    missing = True
                                    break
                                seconds.append(round(result[0], 3))
                                meters.append(round(result[1], 6))
                                toolpath_meters.append(round(result[2], 6))

                            if missing:
                                raise BakeError(
                                    f"Missing result for {object_id}/"
                                    f"{material}/{layer_name}/{speed_name}/"
                                    f"{infill_name}/{supports_name}."
                                )

                            entries.append(
                                {
                                    "layer": layer_name,
                                    "speed": speed_name,
                                    "infill": infill_name,
                                    "supports": supports_name,
                                    "seconds": seconds,
                                    "filamentMeters": meters,
                                    "toolpathMeters": toolpath_meters,
                                }
                            )

            if len(entries) != PERMUTATION_COUNT:
                raise BakeError(
                    f"{object_id}/{material}: expected "
                    f"{PERMUTATION_COUNT} permutations, got {len(entries)}."
                )

            material_results.append(
                {
                    "material": material,
                    "entries": entries,
                }
            )

        object_results.append(
            {
                "objectId": object_id,
                "modelHash": obj.get("hash", ""),
                "supportsRequired": supports_required,
                "source": "full",
                "materials": material_results,
            }
        )

    return {
        "schemaVersion": SCHEMA_VERSION,
        "printerId": printer_id,
        "generatedAtUtc": datetime.now(timezone.utc).isoformat(),
        "prusaSlicerVersion": version,
        "layerHeightsMm": layer_heights,
        "scalePoints": scales,
        "materials": materials,
        "objects": object_results,
    }


def validate_manifest_objects(
    manifest_path: Path,
    errors: list[str],
) -> list[dict[str, Any]]:
    manifest = load_json(manifest_path)
    objects = manifest.get("objects")

    if not isinstance(objects, list) or not objects:
        errors.append(f"{manifest_path}: manifest has no objects.")
        return []

    seen_ids: set[str] = set()
    for obj in objects:
        if not isinstance(obj, dict):
            errors.append(f"{manifest_path}: manifest contains a null object.")
            continue
        object_id = str(obj.get("objectId", "")).strip()
        if not object_id:
            errors.append(f"{manifest_path}: manifest object has no objectId.")
        elif object_id in seen_ids:
            errors.append(
                f"{manifest_path}: duplicate objectId '{object_id}'."
            )
        else:
            seen_ids.add(object_id)

        stl = obj.get("stlPath")
        stl_path = Path(str(stl)) if stl else None
        if stl_path is None or not stl_path.is_file():
            errors.append(
                f"{manifest_path}: missing STL for "
                f"{object_id or '?'}."
            )
        obj_hash = obj.get("hash")
        if not obj_hash:
            errors.append(
                f"{manifest_path}: missing hash for "
                f"{object_id or '?'}."
            )
        elif stl_path is not None and stl_path.is_file():
            if sha256_file(stl_path) != str(obj_hash):
                errors.append(
                    f"{manifest_path}: STL hash mismatch for "
                    f"{object_id or '?'} (manifest may be stale)."
                )

    return [obj for obj in objects if isinstance(obj, dict)]


def build_plan(
    configs: list[dict[str, Any]],
    objects: list[dict[str, Any]],
    requested_materials: set[str],
    mode: str,
    output_override: str | None,
    scales_arg: str | None,
    reference_override: str | None,
    slicer_version_value: str,
    errors: list[str],
    *,
    printer_materials: dict[str, list[str]] | None = None,
    printer_scales: dict[str, str] | None = None,
    current_slicer_version: str | None = None,
    warnings: list[str] | None = None,
) -> tuple[dict[str, list[Job]], dict[str, dict[str, Any]]]:
    """Validate the complete bake plan without running PrusaSlicer."""

    jobs_by_printer: dict[str, list[Job]] = {}
    plans: dict[str, dict[str, Any]] = {}
    mode = str(mode).lower()
    printer_materials = printer_materials or {}
    printer_scales = printer_scales or {}

    if output_override and len(configs) != 1:
        errors.append("--output can only be used with one printer.")

    if mode not in ("full", "calibrated"):
        errors.append(f"Unknown bake mode: {mode}.")
        return jobs_by_printer, plans

    config_ids = {str(config["id"]) for config in configs}
    unknown_override_printers = sorted(
        (set(printer_materials) | set(printer_scales)) - config_ids
    )
    if unknown_override_printers:
        errors.append(
            "Per-printer selection override references unselected "
            f"printer(s): {unknown_override_printers}."
        )
        return jobs_by_printer, plans

    objects_by_id = {
        str(obj.get("objectId", "")): obj
        for obj in objects
    }

    for config in configs:
        printer_id = str(config["id"])
        output_path = (
            Path(output_override).resolve()
            if output_override
            else (repo_root() / str(config["output"])).resolve()
        )
        existing = load_existing_profile(output_path)
        config_materials = sorted(
            {
                str(profile.get("material", "")).upper()
                for profile in config.get("profiles", [])
                if isinstance(profile, dict)
            }
        )

        selected_override: set[str] | None = None
        if printer_id in printer_materials:
            selected_override = {
                str(material).strip().upper()
                for material in printer_materials[printer_id]
                if str(material).strip()
            }
            if not selected_override:
                errors.append(f"{printer_id}: no materials are selected.")
                continue
        elif requested_materials:
            selected_override = {
                str(material).strip().upper()
                for material in requested_materials
                if str(material).strip()
            }

        if selected_override is not None:
            effective_materials = sorted(
                selected_override & set(config_materials)
            )
            if not effective_materials:
                errors.append(
                    f"{printer_id}: no selected materials are configured " +
                    f"(selected {sorted(selected_override)}, configured " +
                    f"{config_materials})."
                )
                continue
        else:
            effective_materials = list(config_materials)

        printer_scale_arg = printer_scales.get(printer_id, scales_arg)

        if existing:
            existing_scales = [
                round(float(value), 6)
                for value in existing.get("scalePoints", [])
            ]
            requested_scales = (
                parse_scales(printer_scale_arg, existing_scales)
                if printer_scale_arg
                else existing_scales
            )
            if requested_scales != existing_scales:
                errors.append(
                    f"{printer_id}: calibrated/full merge requires the " +
                    f"existing scale points {existing_scales}, got " +
                    f"{requested_scales}."
                )
                continue
            scales = existing_scales
            header_materials = [
                str(value).upper()
                for value in existing.get("materials", [])
            ]
            if not header_materials:
                header_materials = config_materials
            if warnings is not None and current_slicer_version:
                recorded_version = str(
                    existing.get("prusaSlicerVersion") or ""
                ).strip()
                if (
                    recorded_version
                    and recorded_version != current_slicer_version
                ):
                    warnings.append(
                        f"{printer_id}: existing profile was baked with " +
                        f"PrusaSlicer {recorded_version}, current is " +
                        f"{current_slicer_version}; merged cells may mix " +
                        "slicer versions."
                    )
        else:
            scales = parse_scales(
                printer_scale_arg,
                config["scalePoints"],
            )
            header_materials = list(effective_materials)

        layer_heights = [
            float(value) for value in config["layerHeightsMm"]
        ]

        if mode == "full":
            if existing and selected_override is not None and not set(
                header_materials
            ).issubset(set(effective_materials)):
                errors.append(
                    f"{printer_id}: full bake must cover all profile " +
                    f"materials {header_materials}; selected " +
                    f"{sorted(selected_override)}."
                )
                continue
            if existing and not set(header_materials).issubset(
                set(config_materials)
            ):
                errors.append(
                    f"{printer_id}: existing profile materials " +
                    f"{header_materials} are not all configured for this " +
                    "printer."
                )
                continue

            materials = (
                header_materials if existing else effective_materials
            )
            if existing and selected_override is not None:
                added_materials = sorted(
                    set(effective_materials) - set(header_materials)
                )
                if added_materials:
                    existing_ids = [
                        str(obj.get("objectId", ""))
                        for obj in existing.get("objects", [])
                    ]
                    missing_targets = sorted(
                        object_id
                        for object_id in existing_ids
                        if object_id not in objects_by_id
                    )
                    if missing_targets:
                        errors.append(
                            f"{printer_id}: adding material(s) " +
                            f"{added_materials} requires re-baking every " +
                            f"existing object; missing from manifest: " +
                            f"{missing_targets}."
                        )
                        continue
                    materials = sorted(
                        set(header_materials) | set(added_materials)
                    )

            jobs, _ = build_jobs(
                config,
                objects,
                set(materials),
                scales,
                slicer_version_value,
                errors,
            )
            plans[printer_id] = {
                "mode": "full",
                "existing": existing,
                "output": output_path,
                "materials": materials,
                "scales": scales,
                "layer_heights": layer_heights,
                "targets": objects,
            }
            jobs_by_printer[printer_id] = jobs
            continue

        if existing is None:
            errors.append(
                f"{printer_id}: calibrated mode requires an existing " +
                f"full reference profile at {output_path}."
            )
            continue

        if selected_override is not None:
            new_materials = sorted(
                set(effective_materials) - set(header_materials)
            )
            if new_materials:
                errors.append(
                    f"{printer_id}: calibrated mode cannot add material(s) " +
                    f"{new_materials} missing from the existing profile " +
                    f"header {header_materials}; run a full bake covering " +
                    "all existing objects and materials instead."
                )
                continue

        reference_id = str(
            reference_override
            or config.get("referenceObjectId", "")
        )
        if not reference_id:
            errors.append(
                f"{printer_id}: calibrated mode needs a referenceObjectId."
            )
            continue

        reference_object = find_object(existing, reference_id)
        if reference_object is None:
            errors.append(
                f"{printer_id}: reference object '{reference_id}' is not " +
                f"in {output_path}."
            )
            continue

        if existing_object_source(reference_object) != "full":
            errors.append(
                f"{printer_id}: reference object '{reference_id}' is not a " +
                f"full matrix. Bake it in full mode first."
            )
            continue

        manifest_reference = objects_by_id.get(reference_id)
        reference_hash = str(reference_object.get("modelHash") or "")
        manifest_reference_hash = str(
            manifest_reference.get("hash") or ""
        ) if manifest_reference else ""
        if (
            reference_hash
            and manifest_reference_hash
            and reference_hash != manifest_reference_hash
        ):
            errors.append(
                f"{printer_id}: reference object '{reference_id}' changed " +
                "since its full bake (modelHash mismatch); re-bake it in " +
                "full mode."
            )
            continue

        targets: list[dict[str, Any]] = []
        stale_full_object = False

        for obj in objects:
            object_id = str(obj.get("objectId", ""))
            if object_id == reference_id:
                continue
            existing_object = find_object(existing, object_id)
            if existing_object is not None and (
                existing_object_source(existing_object) == "full"
            ):
                existing_hash = str(
                    existing_object.get("modelHash") or ""
                )
                manifest_hash = str(obj.get("hash") or "")
                if (
                    existing_hash
                    and manifest_hash
                    and existing_hash != manifest_hash
                ):
                    errors.append(
                        f"{printer_id}: object '{object_id}' changed since " +
                        "its full bake (modelHash mismatch); re-bake it in " +
                        "full mode."
                    )
                    stale_full_object = True
                    break
                continue
            targets.append(obj)

        if stale_full_object:
            continue

        anchor_materials = [
            material
            for material in header_materials
            if material in set(effective_materials)
        ] or header_materials

        try:
            anchors = derive.normalize_anchors(
                config.get("calibrationAnchors"),
                scales,
            )
        except derive.DeriveError as exc:
            errors.append(f"{printer_id}: {exc}")
            continue

        jobs = build_anchor_jobs(
            config,
            targets,
            anchor_materials,
            anchors,
            scales,
            slicer_version_value,
            errors,
        )
        plans[printer_id] = {
            "mode": "calibrated",
            "existing": existing,
            "output": output_path,
            "materials": header_materials,
            "scales": scales,
            "layer_heights": layer_heights,
            "targets": targets,
            "reference_id": reference_id,
            "reference_object": reference_object,
            "anchors": anchors,
            "anchor_materials": anchor_materials,
        }
        jobs_by_printer[printer_id] = jobs

    return jobs_by_printer, plans


def parse_plan_overrides(
    args: argparse.Namespace,
    errors: list[str],
) -> tuple[dict[str, list[str]], dict[str, str]]:
    try:
        printer_materials = parse_printer_material_map(
            getattr(args, "printer_materials", None)
        )
        printer_scales = parse_printer_scale_map(
            getattr(args, "printer_scales", None)
        )
    except BakeError as exc:
        errors.append(str(exc))
        return {}, {}
    return printer_materials, printer_scales


def check(
    configs: list[dict[str, Any]],
    manifest_path: Path | None,
    executable: Path,
    args: argparse.Namespace,
) -> int:
    errors: list[str] = []
    for config in configs:
        validate_config(config, errors)

    objects: list[dict[str, Any]] = []
    if manifest_path is not None:
        objects = validate_manifest_objects(manifest_path, errors)

    version = slicer_version(executable)
    cache_identity = slicer_cache_identity(executable, version)
    plan_count = 0
    warnings: list[str] = []

    if manifest_path is not None and objects and not errors:
        printer_materials, printer_scales = parse_plan_overrides(args, errors)
        if not errors:
            jobs_by_printer, plans = build_plan(
                configs,
                objects,
                {
                    material.upper()
                    for material in parse_csv(args.materials)
                },
                str(args.mode).lower(),
                args.output,
                args.scales,
                args.reference_object,
                cache_identity,
                errors,
                printer_materials=printer_materials,
                printer_scales=printer_scales,
                current_slicer_version=version,
                warnings=warnings,
            )
            if not errors:
                plan_count = sum(
                    len(jobs_by_printer.get(str(config["id"]), []))
                    for config in configs
                )
                for config in configs:
                    plan = plans.get(str(config["id"]))
                    if plan is None:
                        continue
                    targets = len(plan["targets"])
                    print(
                        f"{config['id']}: {plan['mode']} plan, " +
                        f"{targets} target object(s), " +
                        f"{len(jobs_by_printer.get(str(config['id']), []))} " +
                        "cell(s), materials " +
                        f"{','.join(plan['materials'])}, scales " +
                        f"{','.join(f'{value:g}' for value in plan['scales'])}."
                    )

    for warning in warnings:
        print(f"WARNING: {warning}")

    print(f"PrusaSlicer: {version}")
    print(f"Pipeline: {pipeline_dir()}")

    if errors:
        print("Print data check failed:")
        for error in errors:
            print(f"  - {error}")
        return 1

    if manifest_path is not None:
        print(f"Planned cells: {plan_count}")
    print("Print data check passed.")
    return 0


def _bake(args: argparse.Namespace) -> int:
    errors: list[str] = []
    executable = resolve_slicer(args.prusa_slicer)
    version = slicer_version(executable)
    cache_identity = slicer_cache_identity(executable, version)

    configs = load_printers(parse_csv(args.printers), errors)
    for config in configs:
        validate_config(config, errors)

    manifest_path = Path(args.manifest).resolve()
    objects = validate_manifest_objects(manifest_path, errors)
    printer_materials, printer_scales = parse_plan_overrides(args, errors)

    if errors:
        raise BakeError("\n".join(errors))

    selected_materials = {
        material.upper() for material in parse_csv(args.materials)
    }
    mode = str(args.mode).lower()
    work_dir = manifest_path.parent
    warnings: list[str] = []
    jobs_by_printer, plans = build_plan(
        configs,
        objects,
        selected_materials,
        mode,
        args.output,
        args.scales,
        args.reference_object,
        cache_identity,
        errors,
        printer_materials=printer_materials,
        printer_scales=printer_scales,
        current_slicer_version=version,
        warnings=warnings,
    )

    if errors:
        raise BakeError("\n".join(errors))

    for warning in warnings:
        print(f"WARNING: {warning}", file=sys.stderr, flush=True)

    all_jobs = [
        job
        for config in configs
        for job in jobs_by_printer.get(str(config["id"]), [])
    ]

    if all_jobs:
        print(
            f"Baking {len(all_jobs)} cells with {args.jobs} worker(s) "
            f"in {mode} mode.",
            flush=True,
        )
    else:
        print("No new cells to bake; merging existing profile data.")

    status = None
    try:
        results, failures, status = run_jobs(
            configs,
            jobs_by_printer,
            work_dir,
            executable,
            args,
        )

        if failures:
            status.finish("error")
            print(
                f"Bake failed with {len(failures)} error(s):",
                file=sys.stderr,
            )
            for failure in failures[:20]:
                print(f"  - {failure}", file=sys.stderr)
            return 1

        outputs: list[str] = []
        for config in configs:
            printer_id = str(config["id"])
            plan = plans[printer_id]
            existing = plan["existing"]
            scales = plan["scales"]
            materials = plan["materials"]
            new_objects: list[dict[str, Any]] = []

            if plan["mode"] == "full":
                profile = build_profile(
                    config,
                    plan["targets"],
                    materials,
                    scales,
                    results,
                    executable,
                    version,
                )
                new_objects = profile.get("objects", [])
                calibration = {"mode": "full"}
            else:
                anchors = plan["anchors"]
                reference_object = plan["reference_object"]
                reference_id = plan["reference_id"]
                measured_objects: dict[str, Any] = {}

                for target in plan["targets"]:
                    object_id = str(target.get("objectId", ""))
                    measured: dict[str, dict[
                        tuple[str, str, str, str, float],
                        tuple[float, float, float],
                    ]] = {}

                    for material in plan["anchor_materials"]:
                        measured[material] = {}

                        for anchor in anchors:
                            key = derive.anchor_key(
                                anchor["layer"],
                                anchor["speed"],
                                anchor["infill"],
                                anchor["supports"],
                                anchor["scale"],
                            )
                            layer_name = key[0]
                            speed_name = key[1]
                            speed_key = SPEED_KEYS[
                                SPEED_NAMES.index(speed_name)
                            ]
                            result_key = (
                                printer_id,
                                object_id,
                                material,
                                layer_name,
                                speed_key,
                                key[2],
                                key[3],
                                derive.scale_index(scales, key[4]),
                            )
                            value = results.get(result_key)

                            if value is None:
                                raise BakeError(
                                    f"Missing calibration result for " +
                                    f"{object_id}/{material}/{key}."
                                )

                            measured[material][key] = value

                    overhang = float(target.get("overhangPercent", 0.0))
                    supports_required = overhang >= float(
                        config.get(
                            "supportsOverhangThresholdPercent",
                            5.0,
                        )
                    )
                    target_metadata = {
                        "objectId": object_id,
                        "modelHash": target.get("hash", ""),
                        "supportsRequired": supports_required,
                    }

                    try:
                        measured_objects[object_id] = derive.derive_object(
                            reference_object,
                            target_metadata,
                            materials,
                            measured,
                            scales,
                            anchors,
                            reference_id,
                        )
                    except derive.DeriveError as exc:
                        raise BakeError(str(exc)) from exc

                new_objects = list(measured_objects.values())
                calibration = {
                    "mode": "calibrated",
                    "referenceObjectId": reference_id,
                    "anchors": anchors,
                    "measuredCells": len(
                        jobs_by_printer.get(printer_id, [])
                    ),
                    "derivedCells": (
                        len(plan["targets"]) *
                        len(materials) *
                        PERMUTATION_COUNT *
                        len(scales)
                    ),
                }

            merged = merge_profile(
                existing,
                printer_id,
                plan["layer_heights"],
                scales,
                materials,
                new_objects,
                version,
                calibration,
            )
            output_path = plan["output"]
            write_json(output_path, merged)
            outputs.append(str(output_path))
            print(f"Wrote {output_path}", flush=True)

        status.finish("done", outputs[-1] if outputs else None)
        return 0
    except BaseException as exc:
        if status is not None:
            status.add_error(str(exc))
            status.finish("error")
        else:
            mark_status_error(work_dir / "status.json", exc)
        raise


def bake(args: argparse.Namespace) -> int:
    """Run a bake, ensuring status.json reflects early validation failures."""

    manifest_path = Path(args.manifest).resolve()
    status_path = manifest_path.parent / "status.json"

    # A new bake attempt supersedes the previous run's status. Removing it
    # ensures an early validation failure cannot leave a stale "done" state.
    try:
        status_path.unlink(missing_ok=True)
    except OSError:
        pass

    try:
        return _bake(args)
    except BaseException as exc:
        if not status_path.is_file():
            record_status_error(status_path, exc)
        raise


def list_printers() -> int:
    errors: list[str] = []
    configs = load_printers([], errors)
    for config in configs:
        validate_config(config, errors)

    if errors:
        for error in errors:
            print(f"ERROR: {error}", file=sys.stderr)
        return 1

    summary = []
    for config in configs:
        materials = sorted(
            {
                str(profile["material"]).upper()
                for profile in config.get("profiles", [])
                if isinstance(profile, dict)
            }
        )
        summary.append(
            {
                "id": config.get("id"),
                "displayName": config.get("displayName"),
                "output": config.get("output"),
                "materials": materials,
                "scalePoints": config.get("scalePoints", []),
                "referenceObjectId": config.get("referenceObjectId"),
            }
        )

    print(json.dumps(summary, indent=2))
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Bake PrusaSlicer print estimates."
    )
    parser.add_argument("--manifest", help="Unity export manifest path.")
    parser.add_argument("--printers", help="Comma-separated printer ids.")
    parser.add_argument("--materials", help="Comma-separated material ids.")
    parser.add_argument(
        "--printer-materials",
        help=(
            "Per-printer material selection, "
            "printer=PLA,PETG;printer2=PLA."
        ),
    )
    parser.add_argument(
        "--printer-scales",
        help=(
            "Per-printer scale points, "
            "printer=0.25,0.5,1,2;printer2=0.5,1."
        ),
    )
    parser.add_argument(
        "--mode",
        choices=("full", "calibrated"),
        default="full",
        help="full bakes every cell; calibrated measures anchors and derives.",
    )
    parser.add_argument(
        "--output",
        help="Override the printer config output path (single printer).",
    )
    parser.add_argument(
        "--reference-object",
        help="Object id used as the calibrated reference.",
    )
    parser.add_argument(
        "--scales",
        help="Comma-separated scale points; 1.0 is always included.",
    )
    parser.add_argument(
        "--jobs",
        type=int,
        default=max(1, min(4, os.cpu_count() or 4)),
        help="Concurrent PrusaSlicer processes.",
    )
    parser.add_argument(
        "--force",
        action="store_true",
        help="Ignore the cache and re-slice every cell.",
    )
    parser.add_argument(
        "--prusa-slicer",
        help="PrusaSlicer executable path or command.",
    )
    parser.add_argument(
        "--check",
        action="store_true",
        help="Validate configs and manifest without slicing.",
    )
    parser.add_argument(
        "--list-printers",
        action="store_true",
        help="Print printer summary JSON and exit.",
    )
    args = parser.parse_args()

    try:
        if args.list_printers:
            return list_printers()

        if args.check:
            executable = resolve_slicer(args.prusa_slicer)
            errors: list[str] = []
            configs = load_printers(parse_csv(args.printers), errors)
            for config in configs:
                validate_config(config, errors)

            if errors:
                raise BakeError("\n".join(errors))

            return check(
                configs,
                Path(args.manifest).resolve() if args.manifest else None,
                executable,
                args,
            )

        if not args.manifest:
            parser.error("--manifest is required unless --check or "
                         "--list-printers is used.")
        return bake(args)
    except BakeError as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
