"""Map the fifteen verified Puyang water hexes into the visual terrain grids."""

from __future__ import annotations

import json
from pathlib import Path

import cv2
import numpy as np
from PIL import Image

from check_local_alignment import pixel


WIDTH = 2049
SHIFT_X = -24
SHIFT_Y = 9
INNER_RADIUS = 4.0
OUTER_RADIUS = 7.0


def make_mask(changes_file: Path) -> tuple[np.ndarray, list[dict]]:
    changes = json.loads(changes_file.read_text(encoding="utf-8"))["new_changes"]
    # These existing water hexes tie the new estuary to the rendered old river.
    changes = [{"x": x, "y": y} for x, y in ((138, 60), (139, 60), (140, 60),
                                              (138, 61), (139, 61), (140, 61))] + changes
    mask = np.zeros((WIDTH, WIDTH), dtype=np.float32)
    points = []
    for change in changes:
        cx, cy = pixel(change["x"], change["y"], SHIFT_X, SHIFT_Y)
        points.append({"tile": [change["x"], change["y"]], "khm": [round(cx, 2), round(cy, 2)]})
        x0, x1 = max(0, int(cx - OUTER_RADIUS - 1)), min(WIDTH, int(cx + OUTER_RADIUS + 2))
        y0, y1 = max(0, int(cy - OUTER_RADIUS - 1)), min(WIDTH, int(cy + OUTER_RADIUS + 2))
        yy, xx = np.mgrid[y0:y1, x0:x1]
        distance = np.hypot(xx - cx, yy - cy)
        weight = np.clip((OUTER_RADIUS - distance) / (OUTER_RADIUS - INNER_RADIUS), 0, 1)
        weight = weight * weight * (3 - 2 * weight)
        np.maximum(mask[y0:y1, x0:x1], weight, out=mask[y0:y1, x0:x1])
    return mask, points


def make_hex_mask(changes_file: Path | list[dict], shift_x: float = SHIFT_X,
                  shift_y: float = SHIFT_Y,
                  include_puyang_tie: bool = True, *,
                  affine_hexes: bool = False,
                  field_grid: tuple[float, float, float, float] | None = None
                  ) -> tuple[np.ndarray, list[dict]]:
    """Paint the union of navigable hexes, with a short shore inside its edge.

    Map.bin uses even-column vertical offsets.  The old round brush ignored
    those offsets and left circular cuts across neighboring land hexes.
    """
    changes = (changes_file if isinstance(changes_file, list)
               else json.loads(changes_file.read_text(encoding="utf-8"))["new_changes"])
    if include_puyang_tie:
        changes = [{"x": x, "y": y} for x, y in ((138, 60), (139, 60), (140, 60),
                                                  (138, 61), (139, 61), (140, 61))] + changes
    dx = pixel(141, 63, 0, 0)[0] - pixel(140, 63, 0, 0)[0]
    dy = pixel(140, 64, 0, 0)[1] - pixel(140, 63, 0, 0)[1]
    half_width = 2 * dx / 3
    half_height = dy / 2
    scale = 8
    points = []
    polygons = []
    def project(x, y):
        if field_grid is None:
            return pixel(x, y, shift_x, shift_y)
        origin_x, origin_y, spacing_x, spacing_y = field_grid
        return origin_x + x * spacing_x + shift_x, origin_y + y * spacing_y + shift_y

    for change in changes:
        x, y = change["x"], change["y"]
        if affine_hexes:
            row = y + (.25 if x % 2 == 0 else -.25)
            cx, cy = project(x, row)
            points.append({"tile": [x, y], "khm": [round(cx, 2), round(cy, 2)]})
            offsets = [(2/3, 0), (1/3, .5), (-1/3, .5),
                       (-2/3, 0), (-1/3, -.5), (1/3, -.5)]
            polygons.append([project(x + dx, row + dy)
                             for dx, dy in offsets])
            continue
        cx, cy = pixel(x, y, shift_x, shift_y)
        cy += half_height / 2 if x % 2 == 0 else -half_height / 2
        points.append({"tile": [x, y], "khm": [round(cx, 2), round(cy, 2)]})
        polygons.append([(cx + half_width, cy), (cx + half_width / 2, cy + half_height),
                         (cx - half_width / 2, cy + half_height), (cx - half_width, cy),
                         (cx - half_width / 2, cy - half_height),
                         (cx + half_width / 2, cy - half_height)])
    x0 = max(0, int(min(v[0] for p in polygons for v in p)) - 4)
    x1 = min(WIDTH, int(max(v[0] for p in polygons for v in p)) + 5)
    y0 = max(0, int(min(v[1] for p in polygons for v in p)) - 4)
    y1 = min(WIDTH, int(max(v[1] for p in polygons for v in p)) + 5)
    high = np.zeros(((y1 - y0) * scale, (x1 - x0) * scale), dtype=np.uint8)
    vertices = [np.rint((np.array(p) - (x0, y0)) * scale).astype(np.int32) for p in polygons]
    cv2.fillPoly(high, vertices, 255)
    coverage = cv2.resize(high, (x1 - x0, y1 - y0), interpolation=cv2.INTER_AREA)
    # Union first, then soften only the exposed banks. Shared edges between
    # water cells remain fully submerged, avoiding seams down the river.
    interior = cv2.distanceTransform((coverage > 127).astype(np.uint8), cv2.DIST_L2, 5)
    # Keep the rendered shore inside the water hex union. The old mask reached
    # the polygon edge, so water shading spilled into adjacent land hexes.
    local = np.clip((interior - 2.0) / 1.35, 0, 1)
    local = local * local * (3 - 2 * local)
    local *= coverage.astype(np.float32) / 255
    mask = np.zeros((WIDTH, WIDTH), dtype=np.float32)
    mask[y0:y1, x0:x1] = local
    return mask, points


def terrain_water_mask(map_file: Path, shift_x: float, shift_y: float) -> np.ndarray:
    """Protect existing water hexes when grading land beside the new channel."""
    tiles = np.frombuffer(map_file.read_bytes(), dtype="<u2", offset=4).reshape(220, 220, 8)
    dx = pixel(141, 63, 0, 0)[0] - pixel(140, 63, 0, 0)[0]
    dy = pixel(140, 64, 0, 0)[1] - pixel(140, 63, 0, 0)[1]
    half_width, half_height = 2 * dx / 3, dy / 2
    result = np.zeros((WIDTH, WIDTH), dtype=np.uint8)
    for y in range(53, 72):
        for x in range(128, 154):
            if tiles[y, x, 2] not in (14, 21, 24):
                continue
            cx, cy = pixel(x, y, shift_x, shift_y)
            cy += half_height / 2 if x % 2 == 0 else -half_height / 2
            polygon = np.rint([(cx + half_width, cy), (cx + half_width / 2, cy + half_height),
                                (cx - half_width / 2, cy + half_height), (cx - half_width, cy),
                                (cx - half_width / 2, cy - half_height),
                                (cx + half_width / 2, cy - half_height)]).astype(np.int32)
            cv2.fillConvexPoly(result, polygon, 1)
    return result


def preview(mask: np.ndarray, height: np.ndarray, output: Path) -> None:
    gray = np.clip(height / 2500 * 255, 0, 255).astype("uint8")
    rgb = np.repeat(gray[:, :, None], 3, axis=2)
    rgb[:, :, 0] = np.clip(rgb[:, :, 0].astype(float) * (1 - mask), 0, 255).astype("uint8")
    rgb[:, :, 1] = np.clip(rgb[:, :, 1].astype(float) + 200 * mask, 0, 255).astype("uint8")
    rgb[:, :, 2] = np.clip(rgb[:, :, 2].astype(float) + 230 * mask, 0, 255).astype("uint8")
    img = Image.fromarray(rgb, "RGB")
    img.thumbnail((1024, 1024))
    output.parent.mkdir(parents=True, exist_ok=True)
    img.save(output)
