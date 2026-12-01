#!/usr/bin/env python3
"""Generate the optional 1K PBR texture set for the office tower.

The primary office materials are fully procedural and texture-free.  This
script makes a self-contained 1K alternative for floor, walls and metal so the
textured prefab variant can be compared against the procedural one.

Run with:
  python3 Tools/Art/office_tower/generate_textures.py
"""

from __future__ import annotations

import os
import random
from dataclasses import dataclass

import numpy as np
from PIL import Image, ImageDraw, ImageFont

OUT_DIR = "Assets/Art/3D/Sources/Other/OfficeTower/Textures/Textured"
PREVIEW_DIR = "Docs/Art/office_tower"
SIZE = 1024
RNG = np.random.default_rng(20261201)


def periodic_noise(size: int, fy: int, fx: int | None = None) -> np.ndarray:
    """Tileable value noise with independent X/Y frequencies."""
    if fx is None:
        fx = fy
    fy = max(1, int(fy))
    fx = max(1, int(fx))
    grid = RNG.random((fy, fx)).astype(np.float32)

    y = np.arange(size, dtype=np.float32) * (fy / size)
    x = np.arange(size, dtype=np.float32) * (fx / size)
    y0 = np.floor(y).astype(np.int32)
    x0 = np.floor(x).astype(np.int32)
    ty = y - y0
    tx = x - x0
    ty = ty * ty * (3.0 - 2.0 * ty)
    tx = tx * tx * (3.0 - 2.0 * tx)
    y0 %= fy
    x0 %= fx
    y1 = (y0 + 1) % fy
    x1 = (x0 + 1) % fx

    a = grid[np.ix_(y0, x0)]
    b = grid[np.ix_(y0, x1)]
    c = grid[np.ix_(y1, x0)]
    d = grid[np.ix_(y1, x1)]
    top = a * (1.0 - tx)[None, :] + b * tx[None, :]
    bottom = c * (1.0 - tx)[None, :] + d * tx[None, :]
    return top * (1.0 - ty)[:, None] + bottom * ty[:, None]


def fbm(size: int, base_freq: int, octaves: int = 5, anisotropy: tuple[int, int] | None = None) -> np.ndarray:
    total = np.zeros((size, size), dtype=np.float32)
    amplitude = 1.0
    weight = 0.0
    fy = base_freq
    fx = base_freq
    if anisotropy is not None:
        fy, fx = anisotropy
    for _ in range(octaves):
        total += amplitude * periodic_noise(size, max(1, fy), max(1, fx))
        weight += amplitude
        amplitude *= 0.5
        fy *= 2
        fx *= 2
    return total / max(weight, 1e-6)


def normals_from_height(height: np.ndarray, strength: float) -> np.ndarray:
    gx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5
    gy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5
    nx = -gx * strength
    ny = -gy * strength
    nz = np.ones_like(nx)
    length = np.sqrt(nx * nx + ny * ny + nz * nz)
    nx /= length
    ny /= length
    nz /= length
    out = np.stack(((nx * 0.5 + 0.5), (ny * 0.5 + 0.5), (nz * 0.5 + 0.5)), axis=-1)
    return np.clip(out * 255.0 + 0.5, 0, 255).astype(np.uint8)


def save_rgb(path: str, rgb: np.ndarray) -> None:
    img = Image.fromarray(np.clip(rgb * 255.0 + 0.5, 0, 255).astype(np.uint8), "RGB")
    img.save(path, optimize=True)


def save_rgba(path: str, rgba: np.ndarray) -> None:
    img = Image.fromarray(np.clip(rgba * 255.0 + 0.5, 0, 255).astype(np.uint8), "RGBA")
    img.save(path, optimize=True)


def make_floor() -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    low = fbm(SIZE, 3, 6)
    mid = fbm(SIZE, 12, 4)
    fine = fbm(SIZE, 48, 3)
    grain = RNG.random((SIZE, SIZE)).astype(np.float32)
    base = np.array([0.58, 0.54, 0.49], dtype=np.float32)
    tint = np.array([0.52, 0.49, 0.45], dtype=np.float32)
    mottling = (0.55 * low + 0.45 * mid)[..., None]
    albedo = (base[None, None, :] * (0.80 + 0.32 * mottling)
              + tint[None, None, :] * (0.20 * (1.0 - mottling)))
    specks = (fine > 0.76) & (grain > 0.82)
    albedo[specks] *= 0.62
    light_specks = (fine < 0.18) & (grain > 0.90)
    albedo[light_specks] = np.clip(albedo[light_specks] * 1.35 + 0.06, 0, 1)
    albedo *= (0.90 + 0.12 * grain)[..., None]
    albedo = np.clip(albedo, 0, 1)

    height = 0.55 * mid + 0.35 * fine + 0.10 * grain
    normal = normals_from_height(height, 4.5)

    rough = 0.42 + 0.18 * mid + 0.08 * fine
    smoothness = np.clip(1.0 - rough, 0.0, 1.0)
    mask = np.zeros((SIZE, SIZE, 4), dtype=np.float32)
    mask[..., 3] = smoothness
    return albedo, normal, mask, low


def make_wall() -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    low = fbm(SIZE, 2, 5)
    mid = fbm(SIZE, 10, 4)
    fine = fbm(SIZE, 64, 3)
    grain = RNG.random((SIZE, SIZE)).astype(np.float32)
    base = np.array([0.82, 0.80, 0.76], dtype=np.float32)
    shade = np.array([0.74, 0.72, 0.68], dtype=np.float32)
    mottling = (0.65 * low + 0.35 * mid)[..., None]
    albedo = base[None, None, :] * (0.91 + 0.13 * mottling) + shade[None, None, :] * 0.05
    albedo *= (0.97 + 0.04 * fine + 0.02 * grain)[..., None]
    albedo = np.clip(albedo, 0, 1)

    height = 0.35 * low + 0.35 * mid + 0.30 * fine
    normal = normals_from_height(height, 1.6)

    rough = 0.58 + 0.12 * mid + 0.06 * fine
    smoothness = np.clip(1.0 - rough, 0.0, 1.0)
    mask = np.zeros((SIZE, SIZE, 4), dtype=np.float32)
    mask[..., 3] = smoothness
    return albedo, normal, mask, low


def make_metal() -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    streak = fbm(SIZE, 2, 6, anisotropy=(256, 3))
    streak2 = fbm(SIZE, 4, 4, anisotropy=(128, 2))
    fine = fbm(SIZE, 64, 3)
    grain = RNG.random((SIZE, SIZE)).astype(np.float32)
    base = np.array([0.21, 0.22, 0.23], dtype=np.float32)
    dark = np.array([0.11, 0.12, 0.13], dtype=np.float32)
    brushed = (0.65 * streak + 0.35 * streak2)[..., None]
    albedo = base[None, None, :] * (0.78 + 0.30 * brushed) + dark[None, None, :] * 0.18
    albedo *= (0.97 + 0.05 * fine)[..., None]
    albedo = np.clip(albedo, 0, 1)

    height = 0.55 * streak + 0.25 * streak2 + 0.20 * fine
    normal = normals_from_height(height, 1.2)

    smoothness = np.clip(0.62 + 0.18 * streak - 0.08 * fine, 0, 1)
    mask = np.zeros((SIZE, SIZE, 4), dtype=np.float32)
    mask[..., 0] = 1.0
    mask[..., 3] = smoothness
    return albedo, normal, mask, streak


def write_surface(prefix: str, albedo: np.ndarray, normal: np.ndarray, mask: np.ndarray) -> None:
    save_rgb(os.path.join(OUT_DIR, f"{prefix}_albedo.png"), albedo)
    save_rgb(os.path.join(OUT_DIR, f"{prefix}_normal.png"), normal.astype(np.float32) / 255.0)
    save_rgba(os.path.join(OUT_DIR, f"{prefix}_mask.png"), mask)


def make_contact_sheet(items: list[tuple[str, Image.Image]]) -> None:
    thumb = 384
    cols = 3
    rows = (len(items) + cols - 1) // cols
    pad = 18
    label_h = 26
    sheet = Image.new("RGB", (cols * (thumb + pad) + pad, rows * (thumb + pad + label_h) + pad), (24, 25, 27))
    draw = ImageDraw.Draw(sheet)
    try:
        font = ImageFont.truetype("DejaVuSansMono.ttf", 15)
    except Exception:
        font = ImageFont.load_default()
    for i, (name, img) in enumerate(items):
        col = i % cols
        row = i // cols
        x = pad + col * (thumb + pad)
        y = pad + row * (thumb + pad + label_h)
        thumb_img = img.copy()
        thumb_img.thumbnail((thumb, thumb), Image.LANCZOS)
        sheet.paste(thumb_img, (x, y))
        draw.text((x, y + thumb + 4), name, fill=(225, 225, 225), font=font)
    sheet.save(os.path.join(PREVIEW_DIR, "office_tower_textures.png"), optimize=True)


def main() -> None:
    os.makedirs(OUT_DIR, exist_ok=True)
    os.makedirs(PREVIEW_DIR, exist_ok=True)
    surfaces = []
    for prefix, factory in (
        ("office_floor", make_floor),
        ("office_wall", make_wall),
        ("office_metal", make_metal),
    ):
        print(f"[textures] {prefix}")
        albedo, normal, mask, _ = factory()
        write_surface(prefix, albedo, normal, mask)
        surfaces.append((prefix, albedo, normal, mask))

    # Small visual contact sheet: albedo + normal + mask for each surface.
    items = []
    for prefix, albedo, normal, mask in surfaces:
        items.append((prefix + " albedo", Image.fromarray((np.clip(albedo, 0, 1) * 255).astype(np.uint8))))
        items.append((prefix + " normal", Image.fromarray(np.clip(normal, 0, 255).astype(np.uint8))))
        mask_rgb = np.repeat((np.clip(mask[..., 3:4], 0, 1) * 255).astype(np.uint8), 3, axis=2)
        items.append((prefix + " smoothness", Image.fromarray(mask_rgb)))
    make_contact_sheet(items)
    print("[textures] done")


if __name__ == "__main__":
    main()
