"""Patch only the blocks touched by a small map overlay in a BC3 G1T layer."""

from __future__ import annotations

import io

import cv2
import numpy as np
from PIL import Image

from preview_g1t_bc3 import dds_bc3


def rgb565(rgb: np.ndarray) -> int:
    r, g, b = (int(v) for v in rgb)
    return ((r * 31 + 127) // 255 << 11) | ((g * 63 + 127) // 255 << 5) | ((b * 31 + 127) // 255)


def unpack565(value: int) -> np.ndarray:
    return np.array([((value >> 11) & 31) * 255 // 31,
                     ((value >> 5) & 63) * 255 // 63,
                     (value & 31) * 255 // 31], dtype=np.int16)


def encode_bc3(block: np.ndarray) -> bytes:
    rgba = np.asarray(block, dtype=np.uint8).reshape(16, 4)
    alpha = rgba[:, 3].astype(np.int16)
    a0, a1 = int(alpha.max()), int(alpha.min())
    if a0 == a1:
        a1 = max(0, a0 - 1)
        a0 = min(255, a1 + 1)
    ap = np.array([a0, a1] + [((7 - i) * a0 + i * a1 + 3) // 7 for i in range(1, 7)], dtype=np.int16)
    ai = np.argmin(np.abs(alpha[:, None] - ap[None, :]), axis=1)
    abits = sum(int(ai[i]) << (3 * i) for i in range(16))

    rgb = rgba[:, :3].astype(np.int16)
    brightness = rgb.sum(axis=1)
    c0 = rgb565(rgb[int(brightness.argmax())])
    c1 = rgb565(rgb[int(brightness.argmin())])
    if c0 < c1:
        c0, c1 = c1, c0
    if c0 == c1:
        c0 = min(0xFFFF, c0 + 1)
        c1 = max(0, c0 - 1)
    p0, p1 = unpack565(c0), unpack565(c1)
    palette = np.stack([p0, p1, (2 * p0 + p1) // 3, (p0 + 2 * p1) // 3])
    delta = rgb[:, None, :].astype(np.int32) - palette[None, :, :].astype(np.int32)
    ci = np.argmin(np.sum(delta ** 2, axis=2), axis=1)
    cbits = sum(int(ci[i]) << (2 * i) for i in range(16))
    return bytes((a0, a1)) + abits.to_bytes(6, "little") + c0.to_bytes(2, "little") + c1.to_bytes(2, "little") + cbits.to_bytes(4, "little")


def patch_bc3_mips(data: bytearray, start: int, width: int, mask: np.ndarray,
                   target: tuple[int, int, int, int], levels: int = 11) -> list[dict]:
    reports = []
    offset = 0
    for level in range(levels):
        size = width >> level
        if size < 4:
            break
        byte_count = size * size
        original = bytes(data[start + offset:start + offset + byte_count])
        if len(original) != byte_count:
            raise ValueError("Incomplete BC3 mip level")
        level_mask = cv2.resize(mask, (size, size), interpolation=cv2.INTER_AREA)
        points = np.argwhere(level_mask > 0.01)
        changed = 0
        if len(points):
            img = np.array(Image.open(io.BytesIO(dds_bc3(size, size, original))).convert("RGBA"))
            target_rgba = np.array(target, dtype=np.float32)
            ymin, xmin = points.min(axis=0)
            ymax, xmax = points.max(axis=0)
            for by in range(ymin // 4, ymax // 4 + 1):
                for bx in range(xmin // 4, xmax // 4 + 1):
                    sy, sx = by * 4, bx * 4
                    weight = level_mask[sy:sy + 4, sx:sx + 4, None]
                    if not np.any(weight > 0.01):
                        continue
                    raw = img[sy:sy + 4, sx:sx + 4].astype(np.float32)
                    edited = np.rint(raw * (1 - weight) + target_rgba * weight).astype(np.uint8)
                    block_start = start + offset + (by * (size // 4) + bx) * 16
                    data[block_start:block_start + 16] = encode_bc3(edited)
                    changed += 1
        reports.append({"mip": level, "size": size, "changed_blocks": changed})
        offset += byte_count
    return reports
