"""Read-only check of hex terrain IDs against the G1T height layer."""

from __future__ import annotations

import argparse
from pathlib import Path

import cv2
import numpy as np

from inspect_rdb_scene import entries, extract
from list_g1t_textures import textures


WARP = np.array([[1.2768251, 0.019778417, -115.52029],
                 [-0.00081229955, 1.1286794, -31.394957]], dtype=np.float32)


def pixel(x: int, y: int, x_shift: float = 0, y_shift: float = 0):
    inv = cv2.invertAffineTransform(WARP)
    xy = inv @ np.array([(x + 0.5) * 512 / 220, (y + 0.5) * 512 / 220, 1.0])
    return xy[0] * 4 + x_shift, xy[1] * 4 + y_shift


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("index", type=Path)
    ap.add_argument("map", type=Path)
    ap.add_argument("--shift-x", type=float, default=0)
    ap.add_argument("--shift-y", type=float, default=0)
    args = ap.parse_args()
    table = list(entries(args.index))
    g1t = extract(args.index, table[184])
    tex = list(textures(g1t))[0]
    h = np.frombuffer(g1t, dtype="<f4", count=2049 * 2049, offset=tex[3]).reshape(2049, 2049)
    raw = np.frombuffer(args.map.read_bytes(), dtype="<u2", offset=4).reshape(220, 220, 8)
    for y in range(56, 69):
        row = []
        for x in range(132, 148):
            px, py = pixel(x, y, args.shift_x, args.shift_y)
            val = h[round(py), round(px)]
            terrain = raw[y, x, 2]
            row.append(f"{terrain:02d}:{val:03.0f}")
        print(y, " ".join(row))
    points = [(x, y, raw[y, x, 2]) for y in range(48, 75) for x in range(123, 159)]
    coords = np.array([pixel(x, y) for x, y, _ in points])
    is_water = np.array([terrain in (14, 21, 24) for _, _, terrain in points])
    best = []
    for dy in range(-25, 26):
        for dx in range(-25, 26):
            px = np.rint(coords[:, 0] + dx).astype(int)
            py = np.rint(coords[:, 1] + dy).astype(int)
            values = h[py, px]
            water, land = values[is_water], values[~is_water]
            score = np.median(land) - np.median(water)
            best.append((score, dx, dy, np.median(water), np.median(land)))
    print("best offsets", sorted(best, reverse=True)[:12])


if __name__ == "__main__":
    main()
