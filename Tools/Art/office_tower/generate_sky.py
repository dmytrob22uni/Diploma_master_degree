#!/usr/bin/env python3
"""Generate the office tower's equirectangular HDR sky.

The sky deliberately contains no sun disk.  The Unity directional light is
the only sun, so direct lighting and shadows stay controlled in-engine while
this image feeds the skybox and ambient probe.

Run:
  python3 Tools/Art/office_tower/generate_sky.py
"""

from __future__ import annotations

import math
import os

import numpy as np
import OpenEXR
from PIL import Image, ImageFilter

WIDTH = 2048
HEIGHT = 1024
OUT = "Assets/Art/3D/Sources/Other/OfficeTower/Textures/Sky/office_sky_2k.exr"


def smoothstep(a: float, b: float, x: np.ndarray) -> np.ndarray:
    t = np.clip((x - a) / max(b - a, 1e-6), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def make_clouds() -> np.ndarray:
    rng = np.random.default_rng(20261204)
    # Build a low-frequency cloud field, blur it, then upsample.  It is wide
    # enough to read as layered haze rather than a repeating wallpaper.
    small_w, small_h = 256, 128
    noise = rng.random((small_h, small_w)).astype(np.float32)
    image = Image.fromarray(np.clip(noise * 255.0, 0, 255).astype(np.uint8), mode="L")
    image = image.resize((WIDTH, HEIGHT), Image.Resampling.BICUBIC)
    image = image.filter(ImageFilter.GaussianBlur(radius=9))
    cloud = np.asarray(image, dtype=np.float32) / 255.0
    cloud = smoothstep(0.42, 0.78, cloud)
    return cloud


def main() -> None:
    u = (np.arange(WIDTH, dtype=np.float32) + 0.5) / WIDTH
    v = (np.arange(HEIGHT, dtype=np.float32) + 0.5) / HEIGHT
    uu, vv = np.meshgrid(u, v)

    horizon = np.array([0.56, 0.72, 0.88], dtype=np.float32)
    zenith = np.array([0.075, 0.17, 0.38], dtype=np.float32)
    ground = np.array([0.20, 0.24, 0.27], dtype=np.float32)

    above = np.clip(vv / 0.5, 0.0, 1.0)
    above = above * above * (3.0 - 2.0 * above)
    sky = horizon[None, None, :] * (1.0 - above[..., None]) + zenith[None, None, :] * above[..., None]
    below = smoothstep(0.5, 0.62, vv)
    sky = sky * (1.0 - below[..., None]) + ground[None, None, :] * below[..., None]

    # Soft, high clouds; fade them out below the horizon.
    clouds = make_clouds()
    cloud_band = smoothstep(0.10, 0.24, vv) * (1.0 - smoothstep(0.46, 0.51, vv))
    cloud_amount = np.clip(clouds * cloud_band * 0.62, 0.0, 0.7)
    cloud_color = np.array([0.78, 0.84, 0.90], dtype=np.float32)
    sky = sky * (1.0 - cloud_amount[..., None]) + cloud_color[None, None, :] * cloud_amount[..., None]

    # Very gentle horizon bloom, still without a visible sun disk.
    horizon_glow = np.exp(-((vv - 0.5) / 0.035) ** 2) * 0.22
    sky += horizon_glow[..., None] * np.array([1.0, 0.91, 0.78], dtype=np.float32)[None, None, :]

    # Slight dithering avoids banding in the large sky gradients.
    rng = np.random.default_rng(7)
    sky += (rng.random(sky.shape, dtype=np.float32) - 0.5) * (1.0 / 1024.0)

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    header = {
        "compression": OpenEXR.ZIP_COMPRESSION,
        "type": OpenEXR.scanlineimage,
    }
    channels = {
        "R": np.ascontiguousarray(sky[..., 0], dtype=np.float32),
        "G": np.ascontiguousarray(sky[..., 1], dtype=np.float32),
        "B": np.ascontiguousarray(sky[..., 2], dtype=np.float32),
    }
    OpenEXR.File(header, channels).write(OUT)
    print(f"[sky] wrote {OUT} ({WIDTH}x{HEIGHT})")


if __name__ == "__main__":
    main()
