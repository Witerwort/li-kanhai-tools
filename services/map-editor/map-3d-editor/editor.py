"""Local SAN14 3D terrain editor."""

from __future__ import annotations

import argparse
import hashlib
import heapq
import io
import json
import os
import re
import shutil
import struct
import sys
import tempfile
import threading
import webbrowser
from pathlib import Path

import cv2
import numpy as np
from flask import Flask, jsonify, request, send_file
from werkzeug.serving import make_server
from PIL import Image

EDITOR_DIR = Path(__file__).resolve().parent
TERRAIN_TOOLS = EDITOR_DIR.parent / "map-terrain-v13"
sys.path[:0] = [str(EDITOR_DIR), str(TERRAIN_TOOLS)]
from native_assets import G1M_TYPE, simple_mesh  # noqa: E402
from build_heightmap_probe import compress_rdb_block, entry_offsets, validate_block  # noqa: E402
from build_river_pilot import checksum_valid  # noqa: E402
from check_local_alignment import pixel  # noqa: E402
from field_scene import FieldScene  # noqa: E402
from inspect_rdb_scene import entries, extract  # noqa: E402
from list_g1t_textures import textures  # noqa: E402
from native_ground import PALETTE_LABELS, TERRAIN_PALETTE, read_ground  # noqa: E402
from patch_bc3_layers import patch_bc3_mips  # noqa: E402
from preview_g1t_bc3 import dds_bc3  # noqa: E402
from site_layout import (REGION_BASE, REGION_SIZE, RegionLinkCapacityError, edit_scenario_sites, read_city_links,
                         read_region_links, read_regions, region_link_preview, update_region_links,
                         write_city_links, write_region, write_site_slots)
from original_snapshot import file_hash, preserve_original

ROOT = Path(__file__).resolve().parents[2]
EXPORT_ROOT = ROOT / "outputs" / "3D地图编辑器输出"
SCENARIO_CODEC = None
BASELINE_ROOT = None
GRID = 2049
TILES = 220 * 220
G1T_KHM = {184: 596, 1393: 926}
# Fit the full-size scene against native river beds. Custom two-city maps
# retain their existing map-to-resource projection.
FIELD_GRID = (375.76, 134.94, 7.024, 8.112)
SPECIAL = {15, 16, 17, 18}
COLORS = {
    1: (150, 139, 103, 255), 2: (169, 150, 107, 255),
    3: (186, 169, 124, 255), 4: (91, 103, 83, 255),
    5: (82, 113, 58, 255), 6: (56, 88, 49, 255), 7: (71, 60, 81, 255),
    8: (117, 104, 87, 255), 9: (103, 93, 80, 255),
    10: (89, 87, 79, 255), 11: (143, 133, 108, 255),
    12: (71, 100, 108, 255), 13: (58, 92, 106, 255),
    14: (42, 85, 112, 255), 19: (105, 94, 84, 255), 20: (97, 85, 76, 255),
    21: (47, 82, 98, 255),
    24: (41, 82, 105, 255),
}


def digest(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest().upper()


def map_record(data: bytes, x: int, y: int) -> tuple[int, int]:
    offset = 4 + (y * 220 + x) * 16
    return struct.unpack_from("<HH", data, offset + 4)


def valid_map(data: bytes) -> None:
    if len(data) != 4 + TILES * 16 or struct.unpack_from("<I", data)[0] != TILES:
        raise ValueError("地图大小或格数不正确")
    for i in range(TILES):
        if struct.unpack_from("<I", data, 4 + i * 16)[0] != i:
            raise ValueError(f"地图格索引错误: {i}")


def source_bin(index: Path, address: str) -> tuple[Path, str]:
    match = re.fullmatch(r"([0-9a-f]+)@([0-9a-f]+)(?:#([0-9a-f]+))?(?:&([0-9a-f]+))?", address)
    if not match:
        raise ValueError(f"未知资源地址: {address}")
    suffix = ".bin" + (str(int(match.group(3), 16)) if match.group(3) else "")
    if match.group(4):
        suffix += "_" + str(int(match.group(4), 16))
    return index.with_name(index.name + suffix), suffix


def apply_height_stroke(height: np.ndarray, stroke: dict, limit: float) -> None:
    radius = float(stroke["radius"])
    amount = float(stroke["amount"])
    for px, py in stroke["points"]:
        x0, x1 = max(0, int(px - radius - 2)), min(GRID, int(px + radius + 3))
        y0, y1 = max(0, int(py - radius - 2)), min(GRID, int(py + radius + 3))
        yy, xx = np.mgrid[y0:y1, x0:x1]
        t = np.clip(1 - np.hypot(xx - px, yy - py) / radius, 0, 1)
        weight = t * t * (3 - 2 * t)
        patch = height[y0:y1, x0:x1]
        if stroke["operation"] == "smooth":
            sigma = max(1.0, radius / 4)
            blurred = cv2.GaussianBlur(patch.copy(), (0, 0), sigma)
            patch[:] = np.clip(patch + (blurred - patch) * weight * amount, 0, limit)
        else:
            patch[:] = np.clip(patch.astype(np.float64) + weight * amount, 0, limit)


def hex_disk(x: int, y: int, radius: int):
    seen = {(x, y)}
    frontier = {(x, y)}
    for _ in range(radius):
        following = set()
        for cx, cy in frontier:
            dy = (0, 1) if cx % 2 == 0 else (-1, 0)
            for nx, ny in ((cx, cy - 1), (cx, cy + 1),
                           (cx - 1, cy + dy[0]), (cx - 1, cy + dy[1]),
                           (cx + 1, cy + dy[0]), (cx + 1, cy + dy[1])):
                if 0 <= nx < 220 and 0 <= ny < 220 and (nx, ny) not in seen:
                    following.add((nx, ny))
        seen.update(following)
        frontier = following
    return seen


def partition_land(terrain, cells, seeds):
    costs = {1: 3, 2: 1, 3: 4, 4: 5, 5: 4, 6: 5, 8: 5, 9: 7, 11: 5, 12: 6,
             15: 2, 16: 2, 17: 2, 18: 2}
    best = {}
    heap = []
    for (x, y), region in seeds.items():
        best[x, y] = (0, region)
        heapq.heappush(heap, (0, region, x, y))
    while heap:
        distance, region, x, y = heapq.heappop(heap)
        if best[x, y] != (distance, region):
            continue
        for nx, ny in hex_disk(x, y, 1):
            if (nx, ny) not in cells or (nx, ny) in seeds:
                continue
            cost = costs.get(int(terrain[ny, nx]))
            if cost is None:
                continue
            candidate = (distance + cost, region)
            if candidate < best.get((nx, ny), (float("inf"), 0)):
                best[nx, ny] = candidate
                heapq.heappush(heap, (*candidate, nx, ny))
    return {point: best[point][1] for point in cells if point in best}


class Project:
    def __init__(self, game: Path, restore_original=False):
        self.source_game = game.resolve()
        self.original = preserve_original(game, BASELINE_ROOT) if BASELINE_ROOT is not None else self.source_game
        self.game = self.original if restore_original else self.source_game
        self.restore_original = restore_original and self.game != self.source_game
        paths = [self.source_game / rel for rel in ("0000/Map.bin", "0000/MapEx.bin", "0010_SC/fixdataex.s14")]
        paths += list((self.source_game / "0002").glob("FieldEditor4.rdb*"))
        paths += list((self.source_game / "0010_SC").glob("scedaex*.s14"))
        self.source_versions = {path: self.file_version(path) for path in paths}
        self.map_path = self.game / "0000" / "Map.bin"
        self.mapex_path = self.game / "0000" / "MapEx.bin"
        self.shared_path = self.game / "0010_SC" / "fixdataex.s14"
        self.index_path = self.game / "0002" / "FieldEditor4.rdb"
        self.map = self.map_path.read_bytes()
        self.mapex = self.mapex_path.read_bytes()
        self.shared = self.shared_path.read_bytes()
        valid_map(self.map)
        valid_map(self.mapex)
        if not checksum_valid(self.shared) or len(self.shared) < 0x13DE + TILES * 3:
            raise ValueError("共享剧本校验或地形表不正确")
        self.items = list(entries(self.index_path))
        self.g1t = extract(self.index_path, self.items[184])
        self.g1t_layers = list(textures(self.g1t))
        if self.g1t_layers[0][4:7] != (GRID, GRID, 2):
            raise ValueError("G1T 高度层格式不符")
        self.height = np.frombuffer(self.g1t, dtype="<f4", count=GRID * GRID,
                                    offset=self.g1t_layers[0][3]).reshape(GRID, GRID).copy()
        layer = self.g1t_layers[2]
        if layer[4:7] != (4096, 4096, 0x5B):
            raise ValueError("G1T 地表层格式不符")
        texture = Image.open(io.BytesIO(dds_bc3(4096, 4096,
                            self.g1t[layer[3]:layer[3] + 4096 * 4096]))).convert("RGB")
        buf = io.BytesIO()
        texture.save(buf, format="PNG")
        self.texture_png = buf.getvalue()
        normal_layer = self.g1t_layers[3]
        if normal_layer[4:7] != (4096, 4096, 0x5B):
            raise ValueError("G1T 法线层格式不符")
        normal = Image.open(io.BytesIO(dds_bc3(4096, 4096,
                            self.g1t[normal_layer[3]:normal_layer[3] + 4096 * 4096]))).convert("RGB")
        buf = io.BytesIO()
        normal.save(buf, format="PNG")
        self.normal_png = buf.getvalue()
        # A repeatable native grass material. Keep it in memory; the editor
        # package does not redistribute assets from the installed game.
        detail = extract(self.index_path, self.items[470])
        detail_layer = list(textures(detail))[0]
        if detail_layer[4:7] != (1024, 1024, 0x5B):
            raise ValueError("G1T 草地材质格式不符")
        grass = Image.open(io.BytesIO(dds_bc3(1024, 1024,
                           detail[detail_layer[3]:detail_layer[3] + 1024 * 1024]))).convert("RGB")
        buf = io.BytesIO()
        grass.save(buf, format="PNG")
        self.grass_png = buf.getvalue()
        self.native_ground = None
        self.height_limit = struct.unpack_from("<f", extract(self.index_path, self.items[596]), 0x1C)[0]
        self.native_scene = None
        self.edits: dict[tuple[int, int], dict] = {}
        self.city_edits: dict[int, int] = {}
        self.height_strokes: list[dict] = []
        self.regions = read_regions(self.shared, self.mapex)
        baseline_regions = self.regions if self.game == self.original else read_regions(
            (self.original / "0010_SC/fixdataex.s14").read_bytes(),
            (self.original / "0000/MapEx.bin").read_bytes())
        self.field_grid = FIELD_GRID if len(baseline_regions) == 363 else None
        self.site_edits: dict[int, dict | None] = {}
        self.site_tiles: dict[tuple[int, int], dict] = {}
        self.layout_only = False
        self.city_links = read_city_links(self.shared)
        self.link_edits: dict[int, list[int]] = {}
        self.site_history: list[tuple] = []
        self.site_redo: list[tuple] = []
        self.lock = threading.RLock()
        self.save_status = None

    def current_regions(self):
        rows = {row["id"]: row for row in self.regions}
        rows.update(self.site_edits)
        return [{**row, "originalCity": row["city"],
                 "city": self.city_edits.get(site_id, row["city"])}
                for site_id, row in sorted(rows.items()) if row is not None]

    def current_edits(self):
        tiles = dict(self.edits)
        for key, item in self.site_tiles.items():
            tiles[key] = {**tiles.get(key, {}), **item}
        return tiles

    def layout_state(self):
        return dict(regions=self.current_regions(), edits=list(self.current_edits().values()),
                    cityLinks={**self.city_links, **self.link_edits},
                    siteChanges=len(self.site_edits)+len(self.link_edits)+len(self.city_edits),
                    layoutOnly=self.layout_only)

    def reset(self):
        for stack in (self.edits, self.city_edits, self.height_strokes, self.site_edits,
                      self.site_tiles, self.link_edits, self.site_history, self.site_redo):
            stack.clear()
        self.layout_only = False

    @staticmethod
    def file_version(path):
        stat = path.stat()
        return stat.st_size, stat.st_mtime_ns

    def preview_map(self):
        preview = bytearray(self.mapex)
        for edit in self.current_edits().values():
            offset = 4 + (edit["y"] * 220 + edit["x"]) * 16
            for field, position in (("terrain", 4), ("area", 6)):
                if field in edit:
                    struct.pack_into("<H", preview, offset + position, edit[field])
        return preview

    def preview_region_links(self):
        active = {row["id"]: row for row in self.current_regions()}
        return region_link_preview(self.shared, self.mapex, self.preview_map(), active)

    def site_snapshot(self):
        return (self.site_edits.copy(), self.site_tiles.copy(), self.link_edits.copy(),
                self.city_edits.copy(), self.layout_only)

    def restore_sites(self, snapshot):
        (self.site_edits, self.site_tiles, self.link_edits,
         self.city_edits, self.layout_only) = snapshot

    def change_layout(self, body):
        """Apply a batch against its final set of surviving regions."""
        rows = {row["id"]: row for row in self.current_regions()}
        ids = {int(item) for item in body["ids"]}
        if not ids or ids - rows.keys():
            raise ValueError("请选择有效据点")
        action = body["action"]
        if action == "income":
            supplied = body["income"]
            if not isinstance(supplied, list) or len(supplied) != 3 or all(value is None for value in supplied):
                raise ValueError("至少填写一项基础值")
            if any(value is not None and (type(value) is not int or not 0 <= value <= 65535) for value in supplied):
                raise ValueError("基础值须为 0 至 65535 的整数")
            for region in ids:
                row = rows[region]
                if row["kind"] not in (15, 16):
                    raise ValueError("基础值批量调整只支持府和都市中心区域")
                values = [old if value is None else value for old, value in zip(row["income"], supplied)]
                self.site_edits[region] = {**row, "income": values, "incomeChanged": True}
            return
        if action == "fill-prefectures":
            if len(ids) != 1 or rows[next(iter(ids))]["kind"] != 16:
                raise ValueError("请选择一座都市")
            city = rows[next(iter(ids))]["city"]
            goal = int(body["count"])
            prefectures = [row for row in rows.values() if row["kind"] == 15 and row["city"] == city]
            if goal <= len(prefectures) or goal > 100:
                raise ValueError(f"当前有 {len(prefectures)} 个府。请填写更大的数量，或通过批量删除减员。")
            circle = [row for row in rows.values() if row["city"] == city]
            tiles = np.frombuffer(self.preview_map(), dtype="<u2", offset=4).reshape(220, 220, 8)
            land = np.isin(tiles[:, :, 2], [1, 2, 3, 4, 5, 6, 8, 9, 11])
            candidates = {(int(x), int(y)) for y,x in np.argwhere(
                land & np.isin(tiles[:, :, 3], [row["id"] for row in circle]))}
            centers = {tuple(row["center"]) for row in circle}
            reachable = partition_land(tiles[:, :, 2], candidates,
                                       {point: 1 for point in centers})
            candidates.intersection_update(reachable)
            candidates = {point for point in candidates if all(
                self.tile(*point)[field] not in SPECIAL
                for field in ("terrain", "mapexTerrain", "sharedTerrain"))}
            def separation(point):
                x, y = point
                return min((x-a)**2 + (y-b)**2 for a,b in centers)
            for number in range(len(prefectures)+1, goal+1):
                if not candidates:
                    raise ValueError("都市圈内可用的陆格不足")
                point = min(candidates, key=lambda item: (-separation(item), item))
                candidates.remove(point)
                centers.add(point)
                self.change_site(dict(action="add", kind=15, city=city, point=point, name=f"新府{number}"))
            ids = [row["id"] for row in self.current_regions() if row["city"] == city and row["kind"] in (15,16)]
            self.change_layout(dict(action="partition", ids=ids))
            return
        if action == "partition":
            if len(ids) < 2 or any(rows[region]["kind"] not in (15, 16) for region in ids):
                raise ValueError("请选择至少两个府或都市作为重划起点")
            tiles = np.frombuffer(self.preview_map(), dtype="<u2", offset=4).reshape(220, 220, 8)
            areas, terrain = tiles[:, :, 3], tiles[:, :, 2]
            cells = {(int(x), int(y)) for y, x in np.argwhere(
                np.isin(areas, list(ids)) & ~np.isin(terrain, list(SPECIAL)))}
            seeds = {tuple(rows[region]["center"]): region for region in ids}
            for (x, y), region in partition_land(terrain, cells, seeds).items():
                if areas[y, x] != region:
                    self.site_tiles[x, y] = {**self.site_tiles.get((x,y), {}), "x": x, "y": y, "area": region}
            return
        if action == "reassign":
            city = int(body["city"])
            if not any(row["kind"] == 16 and row["city"] == city for row in rows.values()):
                raise ValueError("请选择有效的接收都市圈")
            if any(rows[region]["kind"] != 15 for region in ids):
                raise ValueError("批量改挂仅适用于府")
            self.city_edits.update({region: city for region in ids})
            return
        if action != "delete":
            raise ValueError("无效的批量操作")
        if body.get("includePrefectures"):
            cities = {rows[region]["city"] for region in ids if rows[region]["kind"] == 16}
            if not cities:
                raise ValueError("选择都市后才能连同下属府删除")
            ids.update(region for region, row in rows.items() if row["kind"] == 15 and row["city"] in cities)
        if any(rows[region]["kind"] == 18 for region in ids):
            raise ValueError("当前版本不支持保存港口删除")
        recipient = rows.get(int(body["replacement"]))
        deleted_cities = {rows[region]["city"] for region in ids if rows[region]["kind"] == 16}
        if not recipient or recipient["id"] in ids:
            raise ValueError("请选择待删除都市圈之外、且仍保留的接收府域")
        recipient_city = int(body.get("recipientCity") or recipient["city"])
        if deleted_cities and (recipient_city in deleted_cities or not any(
                row["kind"] == 16 and row["city"] == recipient_city for row in rows.values())):
            raise ValueError("请选择仍保留的接收都市圈")
        if deleted_cities and recipient["city"] != recipient_city and recipient["city"] not in deleted_cities:
            raise ValueError("接收府域须属于所选接收都市圈")
        original_tiles = np.frombuffer(self.preview_map(), dtype="<u2", offset=4).reshape(220, 220, 8)
        for region in sorted(ids, key=lambda key: (rows[key]["kind"] == 16, key)):
            self.change_site(dict(action="delete", id=region, replacement=recipient["id"],
                                  recipientCity=recipient_city))
        if body.get("split"):
            # City and gate centers record where their scenario references go.
            cells = {(int(x), int(y)) for y, x in np.argwhere(
                np.isin(original_tiles[:, :, 3], list(ids)) & ~np.isin(original_tiles[:, :, 2], list(SPECIAL)))}
            cells.difference_update(tuple(rows[region]["center"]) for region in ids)
            cells.update(tuple(rows[region]["center"]) for region in ids if rows[region]["kind"] == 15)
            seeds = {}
            for x, y in cells:
                for nx, ny in hex_disk(x, y, 1):
                    owner = int(original_tiles[ny, nx, 3])
                    if owner in rows and owner not in ids and original_tiles[ny, nx, 2] in (
                            1, 2, 3, 4, 5, 6, 8, 9, 11, 12, 15, 16, 17, 18):
                        seeds[nx, ny] = owner
            for (x, y), region in partition_land(original_tiles[:, :, 2], cells, seeds).items():
                self.site_tiles[x, y] = {**self.site_tiles[x, y], "area": region}

    def change_site(self, body):
        action = body["action"]
        rows = {r["id"]: r for r in self.current_regions()}
        cities = {r["city"]: r for r in rows.values() if r["kind"] == 16}
        prior = self.site_snapshot()
        if action == "link":
            city, other = int(body["city"]), int(body["other"])
            if city == other or city not in cities or other not in cities:
                raise ValueError("请选择两座不同的有效都市")
            links = {c: list(self.link_edits.get(c, self.city_links.get(c, []))) for c in (city, other)}
            for source, target in ((city, other), (other, city)):
                links[source] = [item for item in links[source] if item != target]
                if body.get("enabled"):
                    links[source].append(target)
                if len(links[source]) > 11:
                    raise ValueError("一个都市最多有 11 个连接槽")
            self.link_edits.update(links)
        else:
            region = int(body.get("id", 0))
            old = rows.get(region)
            assignments = {}
            filled = self.current_edits()
            used = {tuple(row["center"]) for row in rows.values()}
            if old and action=="move":
                used.discard(tuple(old["center"]))
                if list(map(int,body["point"]))==old["center"]:
                    return self.layout_state()
            if action == "add":
                kind = int(body["kind"])
                city = int(body["city"])
                if kind not in (15, 16, 17):
                    raise ValueError("请选择府、都市或关隘")
                if kind == 16:
                    city = next((key for key in range(1, 52) if key not in cities), 0)
                    if not city:
                        raise ValueError("游戏的 51 个都市槽均已启用。先删除一座都市可释放槽位。")
                elif city not in cities:
                    raise ValueError("请选择所属都市")
                slot = city if kind == 16 else None
                if kind == 17:
                    used_slots = {item.get("slot") for item in rows.values() if item["kind"] == 17}
                    slot = next((key for key in range(1,11) if key not in used_slots), None)
                    if slot is None:
                        raise ValueError("游戏的 10 个关隘槽均已启用。先删除一处关隘可释放槽位。")
                original_ids = {item["id"] for item in self.regions}
                region = next((key for key in range(1, 501) if key not in rows and key not in original_ids), 0)
                if not region:
                    raise ValueError("500 个地区槽均已占用")
                name = body["name"].strip()
                if not name or "\0" in name or len(name.encode("utf-16le")) > 34:
                    raise ValueError("据点名称须使用 1 至 17 个 UTF-16 字符")
                if kind in (16,17) and len(name.encode("utf-16le")) > 6:
                    raise ValueError("都市和关隘名称限三个 UTF-16 字符，与原版名称槽一致")
                row = dict(id=region, name=name, city=city, center=[], kind=kind,slot=slot)
            elif action in ("move", "delete") and old:
                row = dict(old)
            else:
                raise ValueError("请选择待修改据点")
            if action != "delete":
                x, y = map(int, body["point"])
                if not (0 <= x < 220 and 0 <= y < 220) or (x, y) in used:
                    raise ValueError("目标格越界或已有据点")
                tile = self.tile(x, y)
                if action == "add":
                    template = tile["mapexArea"]
                    row["income"] = list(struct.unpack_from(
                        "<3H", self.shared, REGION_BASE + (template - 1) * REGION_SIZE + 41
                    )) if 1 <= template <= 500 else [0,0,0]
                target = filled.get((x, y), {})
                own_wall = old and old["kind"]==17 and target.get("terrain",tile["mapexTerrain"])==17 and target.get("area",tile["mapexArea"])==region
                if not own_wall and target.get("terrain", tile["mapexTerrain"]) not in (1, 2, 3, 4, 5, 6, 8, 9, 11):
                    raise ValueError("目标格须为可通行的普通陆地")
                if not own_wall and (x, y) not in self.site_tiles and any(tile[k] in SPECIAL
                        for k in ("terrain", "mapexTerrain", "sharedTerrain")):
                    raise ValueError("目标格在其他地图数据中含设施")
                row["center"] = [x, y]
                assignments[(x, y)] = dict(x=x, y=y, terrain=row["kind"], area=region)
            if old and action in ("move", "delete"):
                x, y = old["center"]
                assignments[(x, y)] = dict(x=x, y=y, terrain=1, area=region)
                if old["kind"] == 17:
                    # Move all of the wall's cells, retaining their relative hex positions.
                    wall=set()
                    for buffer in (self.map,self.mapex):
                        base=np.frombuffer(buffer,dtype="<u2",offset=4).reshape(220,220,8)
                        wall.update((int(gx),int(gy)) for gy,gx in np.argwhere(
                            (base[:,:,2]==17)&(base[:,:,3]==region)))
                    shared_kinds=np.ndarray((220,220),dtype="u1",buffer=self.shared,
                                            offset=0x13DE,strides=(220*3,3))
                    shared_areas=np.ndarray((220,220),dtype="<u2",buffer=self.shared,
                                            offset=0x13DF,strides=(220*3,3))
                    wall.update((int(gx),int(gy)) for gy,gx in np.argwhere(
                        (shared_kinds==17)&(shared_areas==region)))
                    for point, value in filled.items():
                        if value.get("terrain") == 17 and value.get("area") == region:
                            wall.add(point)
                        elif "terrain" in value or "area" in value:
                            wall.discard(point)
                    wall.discard((x, y))
                    for gx, gy in wall:
                        assignments[(gx, gy)] = dict(x=gx, y=gy, terrain=1, area=region)
                    if action == "move":
                        nx, ny = row["center"]
                        for gx, gy in wall:
                            tx = nx + gx - x
                            ty = ny + gy - y + (((gx+1)%2)-((x+1)%2)-((tx+1)%2)+((nx+1)%2))//2
                            if not (0 <= tx < 220 and 0 <= ty < 220) or (tx,ty) in used:
                                raise ValueError("移动后的关墙超出地图或与其他据点重叠")
                            info = self.tile(tx, ty)
                            own_wall = info["area"]==region and info["mapexArea"]==region and all(
                                info[key] not in SPECIAL or info[key]==17
                                for key in ("terrain","mapexTerrain","sharedTerrain"))
                            if not own_wall and any(info[key] in SPECIAL for key in ("terrain","mapexTerrain","sharedTerrain")):
                                raise ValueError("移动后的关墙与其他设施重叠")
                            if info["mapexTerrain"] not in (1,2,3,4,5,6,8,9,10,11,19,20) and not own_wall:
                                raise ValueError("移动后的关墙须位于陆地")
                            assignments[(tx,ty)] = dict(x=tx,y=ty,terrain=17,area=region)
                if action=="move":
                    nx,ny=row["center"]
                    assignments[(nx,ny)]=dict(x=nx,y=ny,terrain=row["kind"],area=region)
            if action == "delete":
                replacement = int(body.get("replacement", 0))
                if replacement == region or replacement not in rows:
                    raise ValueError("请为原府域选择接收地区")
                if old["kind"] == 16:
                    other = int(body.get("recipientCity", rows[replacement]["city"]))
                    if other == old["city"] or other not in cities:
                        raise ValueError("删除都市时须选择另一都市圈中的接收地区")
                    for row_id, area in rows.items():
                        if row_id != region and area["city"] == old["city"]:
                            self.city_edits[row_id] = other
                    for city, links in {**self.city_links, **self.link_edits}.items():
                        if city == old["city"] or old["city"] in links:
                            self.link_edits[city] = [] if city == old["city"] else [i for i in links if i != old["city"]]
                source = [np.frombuffer(buffer, dtype="<u2", offset=4).reshape(220,220,8)[:, :, 3]
                          for buffer in (self.map, self.mapex)]
                shared_areas = np.ndarray((220,220), dtype="<u2", buffer=self.shared,
                                          offset=0x13DF, strides=(220*3,3))
                owned = {(int(x), int(y)) for y, x in np.argwhere(
                    (source[0] == region) | (source[1] == region) | (shared_areas == region))}
                for key, tile in filled.items():
                    if "area" in tile:
                        if tile["area"] == region:
                            owned.add(key)
                        else:
                            owned.discard(key)
                for x, y in owned | {tuple(old["center"])}:
                    assignments[(x, y)] = {**assignments.get((x, y), {}), "x": x, "y": y, "area": replacement}
            self.site_edits[region] = None if action == "delete" else row
            for point, item in assignments.items():
                self.site_tiles[point] = {**self.site_tiles.get(point, {}), **item}
            if row["kind"] == 18:
                self.layout_only = True
        self.site_history.append(prior)
        return self.layout_state()

    def undo_site(self):
        if self.site_history:
            self.site_redo.append(self.site_snapshot())
            self.restore_sites(self.site_history.pop())
        return self.layout_state()

    def redo_site(self):
        if self.site_redo:
            self.site_history.append(self.site_snapshot())
            self.restore_sites(self.site_redo.pop())
        return self.layout_state()

    def ground_materials(self):
        with self.lock:
            if self.native_ground is None:
                self.native_ground = read_ground(self.index_path, self.items, 184, self.g1t)
            return self.native_ground

    def field_scene(self):
        with self.lock:
            if self.native_scene is None:
                self.native_scene = FieldScene(self.index_path, self.items, self.source_game / "0002")
            return self.native_scene

    def tile(self, x: int, y: int) -> dict:
        terrain, area = map_record(self.map, x, y)
        extra, extra_area = map_record(self.mapex, x, y)
        return {"x": x, "y": y, "terrain": terrain, "area": area,
                "mapexTerrain": extra, "mapexArea": extra_area,
                "sharedTerrain": self.shared[0x13DE + (y * 220 + x) * 3],
                "sharedArea": struct.unpack_from("<H", self.shared, 0x13DE + (y * 220 + x) * 3 + 1)[0],
                "edit": self.edits.get((x, y))}

    def state(self) -> dict:
        map_grid = np.frombuffer(self.mapex, dtype="<u2", offset=4).reshape(220, 220, 8)
        return {"game": str(self.source_game), "originalSnapshot":str(self.original), "terrain": map_grid[:, :, 2].tolist(),
                "area": map_grid[:, :, 3].tolist(), **self.layout_state(),
                "heightStrokes": self.height_strokes,
                "heightLimit": self.height_limit,
                "alignment": [0, 0],
                "fieldGrid": self.field_grid,
                "heightMin": float(np.min(self.height)), "heightMax": float(np.max(self.height))}

    def save(self, output: Path, shift_x: float, shift_y: float, scenario_id: int = 1,
             progress=lambda _: None) -> dict:
        if self.layout_only:
            raise ValueError("方案包含据点增删等结构改动。请导出地图设计，游戏包需要同步剧本势力和事件引用。")
        if not self.restore_original and not (self.edits or self.height_strokes or self.city_edits
                                              or self.site_edits or self.link_edits):
            raise ValueError("没有待导出的修改")
        from river_visual_mask import make_hex_mask  # imported after path setup

        output = output.resolve()
        if output in (self.game,self.source_game) or self.game in output.parents or self.source_game in output.parents:
            raise ValueError("输出位置不能在游戏目录内")
        if output.exists() and any(output.iterdir()):
            raise ValueError("输出目录必须为空")
        progress("正在生成地图规则和剧本")
        originals = {row["id"]: row for row in self.regions}
        moves = [(originals[region], row) for region, row in self.site_edits.items()
                 if region in originals and row is not None and row["kind"] in (16, 17)
                 and row["center"] != originals[region]["center"]]
        prefectures = []
        for region, row in self.site_edits.items():
            if row is None and region in originals:
                x,y=originals[region]["center"]
                target=self.site_tiles.get((x,y),{}).get("area",0)
                prefectures.append((region, -target))
            elif row is not None and region not in originals:
                template = self.tile(*row["center"])["mapexArea"]
                if not 1 <= template <= 500:
                    raise ValueError("新增府需要放在有原府域归属的陆格上")
                prefectures.append((region, template))
        scenario = None
        if moves or prefectures:
            if SCENARIO_CODEC is None or not 0 <= scenario_id < 199:
                raise ValueError("修改剧本据点需要通过单文件工具选择有效剧本编号")
            source = self.game / "0010_SC" / f"scedaex{scenario_id:02d}.s14"
            output.parent.mkdir(parents=True, exist_ok=True)
            scenario = edit_scenario_sites(SCENARIO_CODEC, source, self.shared, originals,
                                           self.site_edits, prefectures, self.current_regions(), output.parent)
        output.mkdir(parents=True, exist_ok=True)
        edits = list(self.current_edits().values())
        rule_map = bytearray(self.map)
        rule_ex = bytearray(self.mapex)
        shared = bytearray(self.shared)
        effective = {r["id"]: r for r in self.current_regions()}
        for region in set(self.site_edits) | set(self.city_edits):
            write_region(shared, region, effective.get(region))
        for region, template in prefectures:
            if template>0:
                offset = REGION_BASE + (region-1)*REGION_SIZE
                previous = REGION_BASE + (template-1)*REGION_SIZE
                shared[offset+41:offset+47] = self.shared[previous+41:previous+47]
        for region, row in self.site_edits.items():
            if row and row.get("incomeChanged"):
                struct.pack_into("<3H", shared, REGION_BASE + (region-1)*REGION_SIZE + 41, *row["income"])
        if self.site_edits:
            write_site_slots(shared, originals, self.site_edits, effective, self.link_edits)
        else:
            write_city_links(shared, self.link_edits)
        visual_groups: dict[tuple[int | None, float, int | None], list[dict]] = {}
        for edit in edits:
            x, y = edit["x"], edit["y"]
            offset = 4 + (y * 220 + x) * 16
            shared_offset = 0x13DE + (y * 220 + x) * 3
            if "terrain" in edit:
                terrain = edit["terrain"]
                for buffer in (rule_map, rule_ex):
                    struct.pack_into("<H", buffer, offset + 4, terrain)
                shared[shared_offset] = terrain
            if "terrain" in edit or "material" in edit or "palette" in edit or edit.get("heightDelta"):
                material = edit.get("material", edit.get("terrain"))
                palette = edit.get("palette", TERRAIN_PALETTE.get(material))
                visual_groups.setdefault((material, edit.get("heightDelta", 0), palette), []).append(edit)
            if "area" in edit:
                for buffer in (rule_map, rule_ex):
                    struct.pack_into("<H", buffer, offset + 6, edit["area"])
                struct.pack_into("<H", shared, shared_offset + 1, edit["area"])
        if any("area" in edit or "terrain" in edit for edit in edits):
            update_region_links(shared, self.mapex, rule_ex, effective)
        checksum = sum(shared[0x2F2:]) & 0xFFFF
        struct.pack_into("<I", shared, 0x1CF, pow(checksum, 0xAA4D601, 0x3FDE03A3))
        if not checksum_valid(shared):
            raise ValueError("输出剧本校验失败")
        for rel, data in (("0000/Map.bin", rule_map), ("0000/MapEx.bin", rule_ex),
                          ("0010_SC/fixdataex.s14", shared)):
            dst = output / rel
            dst.parent.mkdir(parents=True, exist_ok=True)
            dst.write_bytes(data)
        valid_map((output / "0000" / "Map.bin").read_bytes())
        valid_map((output / "0000" / "MapEx.bin").read_bytes())
        if not checksum_valid((output / "0010_SC" / "fixdataex.s14").read_bytes()):
            raise ValueError("写入后剧本校验失败")
        if scenario is not None:
            (output / "0010_SC" / source.name).write_bytes(scenario)
        elif self.restore_original:
            source = self.game / "0010_SC" / f"scedaex{scenario_id:02d}.s14"
            if not source.is_file():
                raise ValueError("原始副本中没有该剧本")
            scenario = source.read_bytes()
            (output / "0010_SC" / source.name).write_bytes(scenario)

        # Build a separate mask for every material/height combination. The
        # same masks and numeric height targets are applied to both G1T and KHM.
        progress("正在计算地表修改区域")
        groups = []
        native_masks = []
        for (terrain, delta, palette), cells in visual_groups.items():
            if delta == 0 and terrain not in COLORS and palette is None:
                continue
            mask, _ = make_hex_mask(cells, shift_x, shift_y, include_puyang_tie=False,
                                    affine_hexes=True,
                                    field_grid=self.field_grid)
            if not np.any(mask > 0.01):
                raise ValueError("视觉掩膜为空")
            if palette is None:
                groups.append((terrain, delta, mask))
            else:
                native_masks.append((palette, mask))
                if delta:
                    groups.append((None, delta, mask))
        has_visual_edits = bool(groups or native_masks or self.height_strokes)
        if has_visual_edits:
            self._write_visual(output, groups, self.height_strokes, native_masks=native_masks, progress=progress)
        else:
            progress("正在整理游戏地图资源")
            for suffix in ("", ".bin", ".bin14", ".bin14_0"):
                src = self.index_path.with_name(self.index_path.name + suffix)
                dst = output / "0002" / src.name
                dst.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(src, dst)
        progress("正在校验生成的地图文件")
        manifest = {"source": str(self.game), "target_game": str(self.source_game),
                    "source_hashes": {}, "output_hashes": {},
                    "region_city_edits": self.city_edits,
                    "site_edits": self.site_edits, "city_links": self.link_edits,
                    "scenario_for_site_moves": scenario_id if scenario is not None else None,
                    "edits": edits, "height_strokes": self.height_strokes,
                    "alignment_shift": [shift_x, shift_y],
                    "static_checks": {"map_records": TILES, "scenario_checksum": True,
                                      "g1t_khm_height_agreement": has_visual_edits},
                    "in_game_verified": False}
        for rel in ("0000/Map.bin", "0000/MapEx.bin", "0010_SC/fixdataex.s14",
                    "0002/FieldEditor4.rdb", "0002/FieldEditor4.rdb.bin",
                    "0002/FieldEditor4.rdb.bin14", "0002/FieldEditor4.rdb.bin14_0"):
            manifest["source_hashes"][rel] = file_hash(self.game / rel).upper()
            manifest["output_hashes"][rel] = file_hash(output / rel).upper()
        if scenario is not None:
            relative="0010_SC/"+source.name
            manifest["source_hashes"][relative]=digest(source.read_bytes())
            manifest["output_hashes"][relative]=digest(scenario)
        (output / "修改记录.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
        return {"output": str(output), "tiles": len(edits), "regions": len(self.city_edits),
                "visual_groups": len(visual_groups)}

    def _write_visual(self, output: Path, groups: list[tuple[int | None, float, np.ndarray]],
                      strokes: list[dict],
                      replacement: tuple[np.ndarray, np.ndarray] | None = None,
                      native_masks=(), progress=lambda _: None) -> None:
        index = bytearray(self.index_path.read_bytes())
        positions = dict(entry_offsets(index))
        output_bins: dict[str, Path] = {}
        expected_payloads: dict[int, str] = {}
        for pair_index, (g1t_id, khm_id) in enumerate(G1T_KHM.items(), 1):
            progress(f"正在重建三维地表，第 {pair_index}/{len(G1T_KHM)} 组")
            g1t_old = extract(self.index_path, self.items[g1t_id])
            khm_old = extract(self.index_path, self.items[khm_id])
            g1t = bytearray(g1t_old)
            khm = bytearray(khm_old)
            layers = list(textures(g1t))
            if layers[0][4:7] != (GRID, GRID, 2) or khm[:8] != b"_MHK0100":
                raise ValueError("视觉高度资源格式不匹配")
            gh = np.frombuffer(g1t, dtype="<f4", count=GRID * GRID,
                               offset=layers[0][3]).reshape(GRID, GRID)
            kh = np.frombuffer(khm, dtype="<u4", count=GRID * GRID,
                               offset=32).reshape(GRID, GRID)
            limit = struct.unpack_from("<f", khm, 0x1C)[0]
            if replacement is not None:
                surface, weight = replacement
                gh[:] = np.clip(gh * (1 - weight) + surface * weight, 0, limit)
            for terrain, delta, mask in groups:
                if delta:
                    # Blur only the height transition, not the material mask.
                    feather = cv2.GaussianBlur(mask, (0, 0), 3.0)
                    gh[:] = np.clip(gh.astype(np.float64) + delta * feather, 0, limit)
                if terrain in COLORS:
                    # A replacement surface paints albedo only. Its colors
                    # are not valid vectors for the scene's normal map.
                    for layer_id in (2,):
                        _, _, _, start, width, height, fmt, _, _ = layers[layer_id]
                        if (width, height, fmt) != (4096, 4096, 0x5B):
                            raise ValueError("地表材质层格式不匹配")
                        patch_bc3_mips(g1t, start, width, mask, COLORS[terrain])
            if native_masks:
                material_set = (self.ground_materials() if g1t_id == 184 else
                                read_ground(self.index_path, self.items, g1t_id, g1t_old))
                if layers[1][4:7] != (GRID, GRID, 1) or layers[2][4:7] != (4096, 4096, 0x5B):
                    raise ValueError("原版地表控制图或远景颜色格式不匹配")
                control = np.frombuffer(g1t, dtype="u1", count=GRID * GRID * 4,
                                        offset=layers[1][3]).reshape(GRID, GRID, 4)
                for palette, mask in native_masks:
                    control[:, :, :3][mask >= .5] = (0, 255, palette)
                    patch_bc3_mips(g1t, layers[2][3], 4096, mask, material_set.colors[palette])
            for stroke in strokes:
                apply_height_stroke(gh, stroke, limit)
            affected = np.zeros((GRID, GRID), dtype=bool)
            if replacement is not None:
                affected |= replacement[1] > 0
            for _, delta, mask in groups:
                if delta:
                    affected |= cv2.GaussianBlur(mask, (0, 0), 3.0) > 1e-5
            for stroke in strokes:
                for x, y in stroke["points"]:
                    r = stroke["radius"] + 3
                    affected[max(0, int(y-r)):min(GRID, int(y+r+1)),
                             max(0, int(x-r)):min(GRID, int(x+r+1))] = True
            if np.any(affected):
                kh[affected] = np.rint(gh[affected].astype(np.float64) / limit * 0xFFFFFFFF).astype("<u4")
            diff = np.max(np.abs(gh.astype(np.float64) - kh.astype(np.float64) / 0xFFFFFFFF * limit))
            if diff > 0.01:
                raise ValueError(f"G1T/KHM 高度不同步: {diff}")
            for ordinal, payload in ((g1t_id, bytes(g1t)), (khm_id, bytes(khm))):
                progress(f"正在压缩{'地表贴图' if ordinal == g1t_id else '地形高度'}，第 {pair_index}/{len(G1T_KHM)} 组")
                expected_payloads[ordinal] = digest(payload)
                item = self.items[ordinal]
                source, suffix = source_bin(self.index_path, item[5])
                dest = output_bins.get(suffix)
                if dest is None:
                    dest = output / "0002" / source.name
                    dest.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copyfile(source, dest)
                    output_bins[suffix] = dest
                match = re.match(r"([0-9a-f]+)@", item[5])
                with source.open("rb") as f:
                    f.seek(int(match.group(1), 16))
                    header = f.read(0x30)
                    header_size = struct.unpack_from("<Q", header, 8)[0] - struct.unpack_from("<I", header, 0x10)[0]
                    f.seek(int(match.group(1), 16))
                    old_header = f.read(header_size)
                block = compress_rdb_block(old_header, payload)
                with dest.open("ab") as f:
                    f.write(bytes((-f.tell()) % 16))
                    offset = f.tell()
                    f.write(block)
                old_address = item[5]
                tail = old_address[old_address.index("@") + 1:]
                tail = tail[tail.find("#"):] if "#" in tail else tail[tail.find("&"):] if "&" in tail else ""
                address = f"{offset:x}@{len(block):x}{tail}"
                pos = positions[ordinal]
                size = struct.unpack_from("<Q", index, pos + 8)[0]
                address_size = struct.unpack_from("<I", index, pos + 0x10)[0]
                if len(address) + 1 != address_size:
                    raise ValueError("资源地址长度改变，停止导出")
                index[pos + size - address_size:pos + size] = address.encode() + b"\0"
        index_path = output / "0002" / "FieldEditor4.rdb"
        index_path.write_bytes(index)
        progress("正在回读校验三维地表")
        table = list(entries(index_path))
        for ordinal in (184, 596, 926, 1393):
            item = table[ordinal]
            source, _ = source_bin(index_path, item[5])
            validate_block(source, item[5], item[4])
            if digest(extract(index_path, item)) != expected_payloads[ordinal]:
                raise ValueError(f"资源 {ordinal} 回读内容与写入内容不同")
        for suffix in (".bin", ".bin14", ".bin14_0"):
            dst = index_path.with_name(index_path.name + suffix)
            if not dst.exists():
                shutil.copyfile(self.index_path.with_name(self.index_path.name + suffix), dst)


app = Flask(__name__, static_folder="static")
project: Project | None = None


@app.before_request
def local_requests_only():
    if request.host.split(":", 1)[0] not in ("127.0.0.1", "localhost"):
        return jsonify({"error": "仅可从本机地址访问"}), 403
    origin = request.headers.get("Origin")
    if request.method == "POST" and origin and origin != f"http://{request.host}":
        return jsonify({"error": "请在本机编辑器页面内操作"}), 403


@app.get("/")
def home():
    return app.send_static_file("index.html")


@app.get("/models")
def model_viewer():
    return app.send_static_file("models.html")


@app.get("/api/native-models")
def native_models():
    loaded = project
    if loaded is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    try:
        scene = loaded.field_scene()
        names = {template.mesh: template.name for catalog in scene.templates.values()
                 for template in catalog.values()}
        return jsonify([{"ordinal": item[0], "name": names.get(item[0]), "bytes": item[4]}
                        for item in loaded.items if item[2] == G1M_TYPE])
    except (KeyError, ValueError, OSError, struct.error) as exc:
        return jsonify({"error": f"原版模型列表读取失败 ({exc})"}), 422


@app.get("/api/native-model/<int:ordinal>")
def native_model(ordinal: int):
    if project is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    if ordinal >= len(project.items) or project.items[ordinal][2] != G1M_TYPE:
        return jsonify({"error": "不是 G1M 模型"}), 404
    try:
        mesh = simple_mesh(extract(project.index_path, project.items[ordinal]))
        return jsonify(mesh)
    except (ValueError, OSError, struct.error) as exc:
        return jsonify({"error": str(exc)}), 422


@app.get("/api/state")
def state():
    if project is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    return jsonify(project.state())


@app.post("/api/open")
def open_game():
    global project
    body = request.get_json(force=True)
    try:
        game = body.get("game", "")
        if not isinstance(game, str) or not game.strip():
            raise ValueError("请输入游戏目录")
        loaded = Project(Path(game.strip()))
        project = loaded
        return jsonify({"ok": True, "game": str(loaded.game)})
    except (ValueError, OSError) as exc:
        return jsonify({"error": str(exc)}), 400


@app.get("/api/texture.png")
def texture():
    if project is None:
        return "尚未打开游戏资源", 409
    return send_file(io.BytesIO(project.texture_png), mimetype="image/png")


@app.get("/api/normal.png")
def normal_texture():
    if project is None:
        return "尚未打开游戏资源", 409
    return send_file(io.BytesIO(project.normal_png), mimetype="image/png")


@app.get("/api/grass.png")
def grass_texture():
    if project is None:
        return "尚未打开游戏资源", 409
    return send_file(io.BytesIO(project.grass_png), mimetype="image/png")


@app.get("/api/ground-materials")
def ground_material_info():
    if project is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    try:
        ground = project.ground_materials()
        return jsonify(palette=ground.palette, size=ground.size,
                       layers=ground.layer_count, levels=ground.mip_count,
                       materialLabels=PALETTE_LABELS, terrainPalette=TERRAIN_PALETTE,
                       materialColors=ground.colors,
                       extraSize=ground.extra_size, extraLevels=ground.extra_levels,
                       blendOffset=ground.blend_offset / 100,
                       blendRange=ground.blend_range / 100)
    except (KeyError, ValueError, StopIteration, OSError, struct.error) as exc:
        return jsonify({"error": f"原版地表材质读取失败 ({exc})"}), 422


@app.get("/api/ground-materials/control")
def ground_material_control():
    loaded = project
    if loaded is None or loaded.native_ground is None:
        return "", 404
    return send_file(io.BytesIO(loaded.native_ground.control),
                     mimetype="application/octet-stream")


@app.get("/api/ground-materials/extra")
def ground_material_extra():
    loaded = project
    if loaded is None or loaded.native_ground is None:
        return "", 404
    return send_file(io.BytesIO(loaded.native_ground.extra_albedo),
                     mimetype="application/octet-stream")


@app.get("/api/ground-materials/<int:channel>/<int:level>")
def ground_material_mip(channel, level):
    loaded = project
    if loaded is None or loaded.native_ground is None:
        return "", 404
    ground = loaded.native_ground
    if channel not in range(3) or level not in range(ground.mip_count):
        return "", 404
    return send_file(io.BytesIO(ground.mip(channel, level)),
                     mimetype="application/octet-stream")


@app.get("/api/field-scene")
def field_scene_info():
    loaded = project
    if loaded is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    try:
        scene = loaded.field_scene()
        water = scene.water
        return jsonify(static=scene.static, plants=scene.plants, models=scene.named_models(), decals=scene.decals,
                       water={"size": water.size, "frames": water.count, "levels": len(water.mips)})
    except (KeyError, ValueError, StopIteration, OSError, struct.error) as exc:
        return jsonify({"error": f"原版场景读取失败 ({exc})"}), 422


@app.get("/api/field-scene/mesh/<int:ordinal>")
def field_scene_mesh(ordinal):
    loaded = project
    if loaded is None or loaded.native_scene is None or ordinal not in loaded.native_scene.model_ids:
        return "", 404
    try:
        header, mesh = loaded.native_scene.mesh(ordinal)
        meta = json.dumps(header, separators=(",", ":")).encode("ascii")
        padding = (-len(meta)) % 4
        data = struct.pack("<I", len(meta) + padding) + meta + b" " * padding + mesh
        return send_file(io.BytesIO(data), mimetype="application/octet-stream")
    except (KeyError, ValueError, OSError, struct.error) as exc:
        return jsonify({"error": f"原版网格读取失败 ({exc})"}), 422


@app.get("/api/field-scene/texture/<int:resource>/<int:layer>")
def field_scene_texture(resource, layer):
    loaded = project
    if loaded is None or loaded.native_scene is None:
        return "", 404
    if (resource, layer) not in loaded.native_scene.texture_keys:
        return "", 404
    try:
        data = loaded.native_scene.image(resource, layer)
        return send_file(io.BytesIO(data), mimetype="image/png", max_age=3600)
    except (KeyError, ValueError, OSError, struct.error) as exc:
        return jsonify({"error": f"原版模型贴图读取失败 ({exc})"}), 422


@app.get("/api/field-scene/water/<int:level>")
def field_scene_water(level):
    loaded = project
    if loaded is None or loaded.native_scene is None:
        return "", 404
    water = loaded.native_scene.water
    if level not in range(len(water.mips)):
        return "", 404
    return send_file(io.BytesIO(water.mips[level]), mimetype="application/octet-stream")


@app.get("/api/field-scene/decal/<int:channel>/<int:layer>")
def field_scene_decal(channel, layer):
    loaded = project
    if (loaded is None or loaded.native_scene is None or
            channel not in range(4) or layer not in range(3)):
        return "", 404
    try:
        return send_file(io.BytesIO(loaded.native_scene.decal_texture(channel, layer)), mimetype="image/png")
    except (KeyError, ValueError, OSError, struct.error) as exc:
        return jsonify({"error": f"原版道路贴花读取失败 ({exc})"}), 422


@app.get("/api/height.bin")
def height():
    if project is None:
        return "尚未打开游戏资源", 409
    return send_file(io.BytesIO(project.height.tobytes()), mimetype="application/octet-stream")


@app.get("/api/tile/<int:x>/<int:y>")
def tile(x: int, y: int):
    if project is None or not (0 <= x < 220 and 0 <= y < 220):
        return jsonify({"error": "格子不存在"}), 404
    return jsonify(project.tile(x, y))


@app.post("/api/edit")
def edit():
    if project is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    body = request.get_json(force=True)
    x, y = int(body["x"]), int(body["y"])
    if not (0 <= x < 220 and 0 <= y < 220):
        return jsonify({"error": "坐标无效"}), 400
    terrain = int(body.get("terrain", project.tile(x, y)["terrain"]))
    area = int(body.get("area", project.tile(x, y)["area"]))
    delta = float(body.get("heightDelta", 0))
    if terrain not in COLORS or (area and not any(r["id"] == area for r in project.regions)):
        return jsonify({"error": "地形或地区编号无效"}), 400
    if not np.isfinite(delta) or abs(delta) > 500:
        return jsonify({"error": "单格高度改变量须在 -500 至 500 之间"}), 400
    current = project.tile(x, y)
    if current["terrain"] in SPECIAL or current["mapexTerrain"] in SPECIAL or current["sharedTerrain"] in SPECIAL:
        return jsonify({"error": "都市、府、关隘和港口中心格禁止覆盖"}), 400
    item = {"x": x, "y": y, "terrain": terrain, "area": area, "heightDelta": delta}
    with project.lock:
        project.edits[(x, y)] = item
    return jsonify({"ok": True, "edit": item, "count": len(project.edits)})


@app.post("/api/paint")
def paint():
    if project is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    try:
        body = request.get_json(force=True)
        points = body["points"]
        radius = int(body.get("radius", 0))
        kind = body["kind"]
        value = int(body["value"])
        batch_limit = TILES if kind == "area" and body.get("batch") is True and radius == 0 else 1000
        if not isinstance(points, list) or not (1 <= len(points) <= batch_limit) or not (0 <= radius <= 8):
            raise ValueError("画笔路径或半径无效")
        if kind in ("terrain", "material") and value not in COLORS:
            raise ValueError("暂不支持该地形")
        if kind == "palette" and value not in range(len(PALETTE_LABELS)):
            raise ValueError("原版地表材质编号无效")
        if kind == "area" and value != 0 and not any(r["id"] == value for r in project.current_regions()):
            raise ValueError("地区编号无效")
        if kind not in ("terrain", "material", "palette", "area"):
            raise ValueError("画笔类型无效")
        touched = set()
        for point in points:
            if not isinstance(point, list) or len(point) != 2:
                raise ValueError("画笔坐标无效")
            x, y = map(int, point)
            if not (0 <= x < 220 and 0 <= y < 220):
                raise ValueError("画笔坐标越界")
            touched.update(hex_disk(x, y, radius))
        if len(touched) > max(1500, batch_limit):
            raise ValueError("一次画笔最多修改 1500 格")
        changes = []
        with project.lock:
            for x, y in sorted(touched):
                tile_info = project.tile(x, y)
                structural = project.site_tiles.get((x, y), {})
                terrain = structural.get("terrain")
                if terrain in SPECIAL or terrain is None and any(tile_info[k] in SPECIAL
                        for k in ("terrain", "mapexTerrain", "sharedTerrain")):
                    continue
                item = {**project.edits.get((x, y), {"x": x, "y": y}), **structural}
                if kind in ("terrain", "material"):
                    item.pop("palette", None)
                if kind == "terrain":
                    item.pop("material", None)
                item[kind] = value
                if structural:
                    project.site_tiles[(x, y)] = item
                else:
                    project.edits[(x, y)] = item
                changes.append(item)
        return jsonify({"ok": True, "edits": changes, "count": len(project.edits),
                        "skipped_special": len(touched) - len(changes)})
    except (ValueError, TypeError, KeyError) as exc:
        return jsonify({"error": str(exc)}), 400


@app.post("/api/region-city")
def region_city():
    loaded = project
    if loaded is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    try:
        body = request.get_json(force=True)
        region_id, city = int(body["region"]), int(body["city"])
        regions = {row["id"]: row for row in loaded.current_regions()}
        row = regions[region_id]
        if row["kind"] == 16:
            raise ValueError("都市中心所属地区不可改挂")
        city_ids = {r["city"] for r in regions.values() if r["kind"] == 16}
        if city not in city_ids:
            raise ValueError("目标都市不存在于当前地图")
        with loaded.lock:
            if city == row["originalCity"]:
                loaded.city_edits.pop(region_id, None)
            else:
                loaded.city_edits[region_id] = city
        return jsonify(region=region_id, city=city, originalCity=row["originalCity"])
    except (ValueError, TypeError, KeyError) as exc:
        return jsonify({"error": f"都市圈归属无效 ({exc})"}), 400


@app.post("/api/height-stroke")
def height_stroke():
    if project is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    try:
        body = request.get_json(force=True)
        points = body["points"]
        radius = float(body["radius"])
        amount = float(body["amount"])
        operation = body.get("operation", "height")
        if operation not in ("height", "smooth") or not (3 <= radius <= 150):
            raise ValueError("高度画笔类型或半径无效")
        if not np.isfinite(amount) or (operation == "height" and abs(amount) > 500) or (operation == "smooth" and not 0 <= amount <= 1):
            raise ValueError("高度画笔强度无效")
        if not isinstance(points, list) or not (1 <= len(points) <= 10000):
            raise ValueError("高度画笔路径无效")
        normalized = []
        for point in points:
            if not isinstance(point, list) or len(point) != 2:
                raise ValueError("高度画笔坐标无效")
            x, y = map(float, point)
            if not (0 <= x <= 2048 and 0 <= y <= 2048):
                raise ValueError("高度画笔坐标越界")
            normalized.append([x, y])
        stroke = {"points": normalized, "radius": radius, "amount": amount,
                  "operation": operation}
        with project.lock:
            project.height_strokes.append(stroke)
        return jsonify({"ok": True, "stroke": stroke, "count": len(project.height_strokes)})
    except (ValueError, TypeError, KeyError) as exc:
        return jsonify({"error": str(exc)}), 400


@app.post("/api/undo-stroke")
def undo_stroke():
    if project is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    with project.lock:
        if project.height_strokes:
            project.height_strokes.pop()
    return jsonify({"ok": True, "count": len(project.height_strokes)})


@app.post("/api/undo")
def undo():
    if project is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    body = request.get_json(force=True)
    x, y = int(body["x"]), int(body["y"])
    with project.lock:
        project.edits.pop((x, y), None)
    return jsonify({"ok": True, "count": len(project.edits)})


@app.post("/api/export")
def export():
    if project is None:
        return jsonify({"error": "尚未打开游戏资源"}), 409
    body = request.get_json(force=True)
    try:
        name = body["name"]
        if not isinstance(name, str) or not re.fullmatch(r"[\w\-\u4e00-\u9fff]{1,64}", name):
            raise ValueError("包名称仅可使用汉字、字母、数字、下划线和短横线")
        with project.lock:
            output = EXPORT_ROOT / name
            shift = [float(body.get("shiftX", 0)), float(body.get("shiftY", 0))]
            if body.get("original"):
                output = output.with_name(output.name + "-原始地图")
                output.mkdir(parents=True, exist_ok=False)
                for rel in ("0000/Map.bin", "0000/MapEx.bin", "0010_SC/fixdataex.s14"):
                    dst = output / rel
                    dst.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copyfile(project.original / rel, dst)
                (output / "0002").mkdir()
                for suffix in ("", ".bin", ".bin14", ".bin14_0"):
                    src = project.original / "0002" / ("FieldEditor4.rdb" + suffix)
                    shutil.copyfile(src, output / "0002" / src.name)
                result = {"output": str(output)}
            elif body.get("design"):
                output = output.with_suffix(".json")
                output.parent.mkdir(parents=True, exist_ok=True)
                payload = {"source": str(project.game), "alignment": shift,
                           "heightStrokes": project.height_strokes, **project.layout_state()}
                with output.open("x", encoding="utf-8") as stream:
                    json.dump(payload, stream, ensure_ascii=False, indent=2)
                result = {"output": str(output)}
            else:
                output.parent.mkdir(parents=True, exist_ok=True)
                if output.exists():
                    raise ValueError("已存在同名测试包，请换一个名称")
                with tempfile.TemporaryDirectory(prefix=".map-export-", dir=output.parent) as temp:
                    staging = Path(temp) / output.name
                    result = project.save(staging, *shift, int(body.get("scenario", 1)))
                    staging.rename(output)
                    result["output"] = str(output)
        return jsonify(result)
    except (ValueError, OSError, TypeError) as exc:
        return jsonify({"error": str(exc)}), 400


@app.post("/api/site")
def edit_site():
    loaded = project
    if loaded is None:
        return jsonify(error="尚未打开游戏资源"), 409
    try:
        with loaded.lock:
            body = request.get_json(force=True)
            previous = (loaded.site_edits.copy(), loaded.site_tiles.copy(), loaded.link_edits.copy(),
                        loaded.city_edits.copy(), loaded.layout_only, loaded.site_history.copy())
            try:
                if body["action"] == "undo":
                    return jsonify(loaded.undo_site())
                if body["action"] == "redo":
                    return jsonify(loaded.redo_site())
                result = loaded.change_site(body)
                if body["action"]=="delete":
                    loaded.preview_region_links()
                loaded.site_redo.clear()
                return jsonify(result)
            except (ValueError, KeyError, TypeError):
                (loaded.site_edits, loaded.site_tiles, loaded.link_edits,
                 loaded.city_edits, loaded.layout_only, loaded.site_history) = previous
                raise
    except (ValueError, KeyError, TypeError) as exc:
        return jsonify(error=str(exc)), 400


@app.get("/api/region-links/<int:region>")
def region_links(region):
    loaded = project
    if loaded is None:
        return jsonify(error="尚未打开游戏资源"), 409
    with loaded.lock:
        try:
            return jsonify(links=loaded.preview_region_links().get(region, []))
        except ValueError as exc:
            return jsonify(error=str(exc)), 400


@app.post("/api/layout")
def change_layout():
    loaded = project
    if loaded is None:
        return jsonify(error="尚未打开游戏资源"), 409
    try:
        body = request.get_json(force=True)
        with loaded.lock:
            before = loaded.site_snapshot()
            history = list(loaded.site_history)
            current = loaded.layout_state()
            revision = digest(json.dumps(current, sort_keys=True).encode())
            preview = body.get("revision") is None
            if not preview and body["revision"] != revision:
                raise ValueError("地图已变化，请重新预览")
            committed = False
            try:
                before_links = loaded.preview_region_links()
                loaded.change_layout(body)
                after_links = loaded.preview_region_links()
                updated = loaded.layout_state()
                if not preview:
                    loaded.site_history = [*history, before]
                    loaded.site_redo.clear()
                    committed = True
                    return jsonify(updated)
                rows = {row["id"]: row for row in current["regions"]}
                kept = {row["id"]: row for row in updated["regions"]}
                edges = lambda links: {(min(a,b), max(a,b)) for a, adjacent in links.items() for b in adjacent}
                old_edges, new_edges = edges(before_links), edges(after_links)
                names = lambda pairs, index: [[index[a]["name"], index[b]["name"]]
                                              for a, b in sorted(pairs) if a in index and b in index]
                old_edits = {(edit["x"], edit["y"]):edit for edit in current["edits"]}
                changed = [[edit["x"],edit["y"]] for edit in updated["edits"]
                           if edit != old_edits.get((edit["x"],edit["y"]))]
                return jsonify(revision=revision,
                               removed=[row["name"] for key, row in rows.items() if key not in kept],
                               added=[row["name"] for key, row in kept.items() if key not in rows],
                               reassigned=[row["name"] for key, row in kept.items() if key in rows and row["city"] != rows[key]["city"]],
                               incomes=[dict(name=row["name"], before=rows[key]["income"], after=row["income"])
                                        for key, row in kept.items() if key in rows and row["income"] != rows[key]["income"]],
                               modifiedTiles=len(changed), changed=changed,
                               newLinks=names(new_edges-old_edges, kept), removedLinks=names(old_edges-new_edges, rows),
                               removedCityLinks=sorted(edges(current["cityLinks"])-edges(updated["cityLinks"])))
            finally:
                if not committed:
                    loaded.restore_sites(before)
                    loaded.site_history = history
    except RegionLinkCapacityError as exc:
        return jsonify(error=str(exc), code="region-link-limit", conflicts=exc.conflicts), 400
    except (ValueError, KeyError, TypeError) as exc:
        return jsonify(error=str(exc)), 400


def overwrite_game_files(loaded, staging, progress=lambda _: None):
    """Prepare replacements and keep rollback data in temporary files until commit."""
    manifest = json.loads((staging / "修改记录.json").read_text(encoding="utf-8"))
    replacements = {}
    progress("正在核对游戏目录中的原文件")
    for rel, expected in manifest["output_hashes"].items():
        target = loaded.source_game / rel
        if not target.is_file() or not target.resolve().is_relative_to(loaded.source_game):
            raise ValueError(f"游戏目录缺少可覆盖的文件 {rel}")
        if loaded.file_version(target) != loaded.source_versions.get(target):
            raise ValueError(f"文件已在编辑器外修改，请重新读取地图后再保存。{rel}")
        if file_hash(target).upper() != expected.upper():
            replacements[target] = staging / rel
    transaction = Path(tempfile.mkdtemp(prefix=".replace-", dir=staging.parent))
    prepared = {}
    originals = {}
    committed = []
    rollback_failed = False
    try:
        for index, (target, source) in enumerate(replacements.items(), 1):
            progress(f"正在读取原文件 {index}/{len(replacements)}：{target.name}")
            previous = transaction / f"rollback-{index}"
            shutil.copyfile(target, previous)
            originals[target] = previous
            progress(f"正在准备替换文件 {index}/{len(replacements)}：{target.name}")
            if transaction.stat().st_dev == target.parent.stat().st_dev:
                pending = transaction / f"replace-{index}"
            else:
                pending = target.parent / f".kanhai-map-{transaction.name}-{index}"
            with pending.open("xb") as stream:
                prepared[target] = pending
                with source.open("rb") as src:
                    shutil.copyfileobj(src, stream)
        for target in replacements:
            if loaded.file_version(target) != loaded.source_versions[target]:
                raise ValueError(f"保存期间文件发生变化，已中止覆盖。{target.name}")
        for index, (target, pending) in enumerate(prepared.items(), 1):
            progress(f"正在替换文件 {index}/{len(prepared)}：{target.name}")
            os.replace(pending, target)
            committed.append(target)
    except (OSError, ValueError) as exc:
        progress("覆盖中断，正在恢复已写入的文件")
        failed = []
        for target in reversed(committed):
            try:
                pending = prepared[target]
                try:
                    with pending.open("xb") as stream, originals[target].open("rb") as previous:
                        shutil.copyfileobj(previous, stream)
                    os.replace(pending, target)
                finally:
                    pending.unlink(missing_ok=True)
                loaded.source_versions[target] = loaded.file_version(target)
            except OSError:
                failed.append(str(target))
        if failed:
            rollback_failed = True
            raise OSError("保存失败，以下文件未能恢复：" + "、".join(failed)
                          + f"。临时恢复文件目录：{transaction}") from exc
        raise
    finally:
        for pending in prepared.values():
            pending.unlink(missing_ok=True)
        if not rollback_failed:
            shutil.rmtree(transaction, ignore_errors=True)
    for target in committed:
        loaded.source_versions[target] = loaded.file_version(target)
    return [str(path.relative_to(loaded.source_game)) for path in committed]


def validate_recovery(loaded, staging):
    manifest = json.loads((staging / "修改记录.json").read_text(encoding="utf-8"))
    if Path(manifest.get("target_game", manifest["source"])).resolve() != loaded.source_game:
        raise ValueError("生成结果对应的是其他游戏目录")
    paths = {"0000/Map.bin", "0000/MapEx.bin", "0010_SC/fixdataex.s14"}
    paths.update("0002/FieldEditor4.rdb" + suffix for suffix in ("", ".bin", ".bin14", ".bin14_0"))
    hashes = manifest["output_hashes"]
    scripts = set(hashes) - paths
    if paths - hashes.keys() or len(scripts) > 1 or any(
            not re.fullmatch(r"0010_SC/scedaex\d{2,3}\.s14", path) for path in scripts):
        raise ValueError("生成结果的文件清单无效")
    for rel, expected in hashes.items():
        candidate = staging / rel
        target = loaded.source_game / rel
        if not candidate.resolve().is_relative_to(staging) or not target.resolve().is_relative_to(loaded.source_game):
            raise ValueError(f"恢复路径无效：{rel}")
        if file_hash(candidate).upper() != expected.upper():
            raise ValueError(f"生成结果校验失败：{rel}")
        if file_hash(target).upper() not in (expected.upper(), manifest["source_hashes"][rel].upper()):
            raise ValueError(f"游戏文件已另行修改，无法续写旧的生成结果：{rel}")


@app.post("/api/save-game")
def save_game():
    loaded = project
    if loaded is None:
        return jsonify(error="尚未打开游戏资源"), 409
    staging = None
    built = False
    installed = False
    own_staging = False
    try:
        body = request.get_json(force=True)
        if body.get("confirm") is not True or body.get("game") != str(loaded.source_game):
            raise ValueError("请确认覆盖当前游戏目录")
        with loaded.lock:
            scenario = int(body.get("scenario", 1))
            if not 0 <= scenario < 199:
                raise ValueError("请选择有效的目标剧本编号")
            def progress(message):
                loaded.save_status = message
            progress("正在准备保存")
            try:
                if body.get("recovery"):
                    progress("正在核对已生成的地图及目标游戏")
                    staging = Path(body["recovery"]).resolve()
                    validate_recovery(loaded, staging)
                else:
                    EXPORT_ROOT.mkdir(parents=True, exist_ok=True)
                    staging = Path(tempfile.mkdtemp(prefix=".map-save-", dir=EXPORT_ROOT)) / "map"
                    own_staging = True
                    loaded.save(staging, float(body.get("shiftX", 0)), float(body.get("shiftY", 0)), scenario, progress)
                built = True
                files = overwrite_game_files(loaded, staging, progress)
                installed = True
            finally:
                loaded.save_status = None
        return jsonify(output=str(loaded.source_game), files=files)
    except (ValueError, OSError, TypeError, KeyError) as exc:
        return jsonify(error=str(exc), recovery=str(staging) if built else None), 400
    finally:
        if own_staging and (not built or installed):
            shutil.rmtree(staging.parent, ignore_errors=True)


@app.get("/api/save-progress")
def save_progress():
    loaded = project
    return jsonify(stage=loaded.save_status if loaded else None)


@app.post("/api/draft")
def edit_draft():
    loaded = project
    if loaded is None:
        return jsonify(error="尚未打开游戏资源"), 409
    try:
        body = request.get_json(force=True)
        name = body["name"]
        if not isinstance(name, str) or not re.fullmatch(r"[\w\-\u4e00-\u9fff]{1,64}", name):
            raise ValueError("工程名称只能包含汉字、字母、数字、下划线和短横线")
        directory = EXPORT_ROOT / "地图工程"
        path = directory / f"{name}.kanhai-map.json"
        with loaded.lock:
            source = dict(game=str(loaded.source_game), original=loaded.restore_original,
                          map=digest(loaded.map + loaded.mapex + loaded.shared))
            if body.get("action") == "save":
                directory.mkdir(parents=True, exist_ok=True)
                payload = dict(version=1, source=source, edits=list(loaded.edits.values()),
                               siteTiles=list(loaded.site_tiles.values()), sites=loaded.site_edits,
                               cities=loaded.city_edits, links=loaded.link_edits, layoutOnly=loaded.layout_only,
                               heightStrokes=loaded.height_strokes, alignment=body["alignment"],
                               scenario=int(body["scenario"]))
                with path.open("x", encoding="utf-8") as stream:
                    json.dump(payload, stream, ensure_ascii=False)
                return jsonify(path=str(path))
            if body.get("action") != "load":
                raise ValueError("无效的工程操作")
            payload = json.loads(path.read_text(encoding="utf-8"))
            if payload.get("version") != 1 or payload.get("source") != source:
                raise ValueError("工程对应的地图基线不同，请先打开原游戏目录及相同地图版本")
            keyed = lambda items: {int(key): value for key, value in items.items()}
            by_cell = lambda items: {(int(item["x"]), int(item["y"])): item for item in items}
            draft_edits = by_cell(payload["edits"])
            draft_strokes = list(payload["heightStrokes"])
            sites = (keyed(payload["sites"]), by_cell(payload["siteTiles"]), keyed(payload["links"]),
                     keyed(payload["cities"]), bool(payload["layoutOnly"]))
            alignment = [float(amount) for amount in payload["alignment"]]
            if len(alignment) != 2 or not all(np.isfinite(alignment)):
                raise ValueError("工程对齐参数无效")
            scenario = int(payload["scenario"])
            if not 0 <= scenario < 199:
                raise ValueError("工程剧本编号无效")
            if any(not (0 <= x < 220 and 0 <= y < 220) for x, y in draft_edits.keys() | sites[1].keys()):
                raise ValueError("工程格子坐标越界")
            loaded.edits, loaded.height_strokes = draft_edits, draft_strokes
            loaded.restore_sites(sites)
            loaded.site_history.clear()
            loaded.site_redo.clear()
            return jsonify(**loaded.layout_state(), heightStrokes=draft_strokes, scenario=scenario, alignment=alignment)
    except (ValueError, OSError, KeyError, TypeError) as exc:
        return jsonify(error=str(exc)), 400


@app.post("/api/reset")
def reset():
    global project
    loaded = project
    if loaded is None:
        return jsonify(error="尚未打开游戏资源"), 409
    with loaded.lock:
        if loaded.original != loaded.game:
            try:
                project = Project(loaded.source_game, restore_original=True)
                return jsonify(reload=True)
            except (ValueError, OSError) as exc:
                return jsonify(error=str(exc)), 400
        loaded.reset()
        return jsonify(loaded.layout_state())


def main():
    global project, EXPORT_ROOT, SCENARIO_CODEC, BASELINE_ROOT
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, required=True, help="游戏根目录")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--export-root", type=Path, default=EXPORT_ROOT)
    parser.add_argument("--scenario-codec", type=Path)
    parser.add_argument("--baseline-root", type=Path)
    parser.add_argument("--open-browser", action="store_true", help="启动后打开默认浏览器")
    args = parser.parse_args()
    EXPORT_ROOT = args.export_root.resolve()
    SCENARIO_CODEC = args.scenario_codec
    BASELINE_ROOT = args.baseline_root
    project = Project(args.game)
    server = make_server("127.0.0.1", args.port, app, threaded=True)
    url = f"http://127.0.0.1:{server.server_port}/"
    print(f"EDITOR_READY {url}", flush=True)
    if args.open_browser:
        threading.Timer(0.1, webbrowser.open, args=(url,)).start()
    server.serve_forever()


if __name__ == "__main__":
    main()
