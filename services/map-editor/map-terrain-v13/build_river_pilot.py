"""Build a reversible river-network pilot for both maps and the shared scenario."""

from __future__ import annotations

import hashlib
import json
import struct
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "release/曲海简中修改版V1.3.0-AI协同进攻测试版"
OUTPUT = ROOT / "release/V1.3.4-河流支流测试包"
MAP_SIZE = 220
TILE_COUNT = MAP_SIZE * MAP_SIZE
TERRAIN_OFFSET = 0x13DE
CHECKSUM_OFFSET = 0x1CF
BODY_OFFSET = 0x2F2
MODULUS = 0x3FDE03A3
VERIFY_EXPONENT = 0x220F799
WRITE_EXPONENT = 0xAA4D601

# Add two tributaries to existing great rivers. The third short join closes
# the western channel around the central district, creating an alternate
# water approach. All three maps currently agree on these tile records.
ROUTES = {
    "中部南向支流": [(131, 64), *[(130, y) for y in range(64, 70)]],
    "东部支流河口": [(x, 55) for x in range(163, 168)],
    "中部西侧河口": [(122, 67)],
}
WATER = {12, 13, 14, 21, 24}
PROTECTED = {15, 16, 17, 18}


def tile_id(x: int, y: int) -> int:
    if not (0 <= x < MAP_SIZE and 0 <= y < MAP_SIZE):
        raise ValueError(f"Out-of-bounds tile: {(x, y)}")
    return y * MAP_SIZE + x


def neighbors(x: int, y: int):
    yield (x, y - 1)
    yield (x, y + 1)
    for nx in (x - 1, x + 1):
        for ny in ((y, y + 1) if x % 2 == 0 else (y - 1, y)):
            if 0 <= nx < MAP_SIZE and 0 <= ny < MAP_SIZE:
                yield (nx, ny)


def terrain(map_data: bytes, x: int, y: int) -> int:
    return struct.unpack_from("<H", map_data, 4 + tile_id(x, y) * 16 + 4)[0]


def area(map_data: bytes, x: int, y: int) -> int:
    return struct.unpack_from("<H", map_data, 4 + tile_id(x, y) * 16 + 6)[0]


def checksum_valid(data: bytes) -> bool:
    stored = struct.unpack_from("<I", data, CHECKSUM_OFFSET)[0]
    return pow(stored, VERIFY_EXPONENT, MODULUS) == sum(data[BODY_OFFSET:]) & 0xFFFF


def main() -> None:
    coordinates = [p for route in ROUTES.values() for p in route]
    if len(set(coordinates)) != len(coordinates):
        raise ValueError("Duplicate edit coordinate")
    maps = {}
    for name in ("Map.bin", "MapEx.bin"):
        original = (SOURCE / "0000" / name).read_bytes()
        if len(original) != 4 + TILE_COUNT * 16 or struct.unpack_from("<I", original)[0] != TILE_COUNT:
            raise ValueError(f"Unexpected map format: {name}")
        maps[name] = original
    shared = (SOURCE / "0010_SC/fixdataex.s14").read_bytes()
    if not checksum_valid(shared) or shared[4:20] != b"SN14SCEXVER0001\0":
        raise ValueError("Unexpected or invalid shared scenario")
    if struct.unpack_from("<I", shared, 0x13DA)[0] != TILE_COUNT:
        raise ValueError("Unexpected shared terrain count")

    changes = []
    for x, y in coordinates:
        old = [terrain(m, x, y) for m in maps.values()]
        areas = [area(m, x, y) for m in maps.values()]
        offset = TERRAIN_OFFSET + tile_id(x, y) * 3
        shared_old = shared[offset]
        shared_area = struct.unpack_from("<H", shared, offset + 1)[0]
        if old[0] != old[1] or old[0] != shared_old or areas != [shared_area] * 2:
            raise ValueError(f"Map/shared mismatch at {(x, y)}: {old}, {areas}, {shared_old}, {shared_area}")
        if old[0] in WATER | PROTECTED or old[0] not in (1, 2, 3, 4, 5):
            raise ValueError(f"Unsafe terrain at {(x, y)}: {old[0]}")
        for map_name, data in maps.items():
            if struct.unpack_from("<I", data, 4 + tile_id(x, y) * 16)[0] != tile_id(x, y):
                raise ValueError(f"Tile index mismatch in {map_name} at {(x, y)}")
        changes.append({"x": x, "y": y, "tile_id": tile_id(x, y), "area": shared_area,
                        "old_terrain": shared_old, "new_terrain": 13})

    # Check every route has a continuous hex path and existing water at both ends.
    for name, route in ROUTES.items():
        for a, b in zip(route, route[1:]):
            if b not in set(neighbors(*a)):
                raise ValueError(f"Non-adjacent route in {name}: {a} -> {b}")
        for endpoint in (route[0], route[-1]):
            if not any(terrain(maps["MapEx.bin"], *p) in WATER
                       for p in neighbors(*endpoint)):
                raise ValueError(f"Unconnected route endpoint in {name}: {endpoint}")

    output_maps = {}
    for name, original in maps.items():
        edited = bytearray(original)
        for x, y in coordinates:
            struct.pack_into("<H", edited, 4 + tile_id(x, y) * 16 + 4, 13)
        allowed = {4 + tile_id(x, y) * 16 + 4 for x, y in coordinates}
        actual = {i for i, (before, after) in enumerate(zip(original, edited)) if before != after}
        if actual != allowed:
            raise ValueError(f"Unexpected map byte differences in {name}")
        target = OUTPUT / "0000" / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(edited)
        output_maps[name] = bytes(edited)

    edited_shared = bytearray(shared)
    for x, y in coordinates:
        edited_shared[TERRAIN_OFFSET + tile_id(x, y) * 3] = 13
    body_sum = sum(edited_shared[BODY_OFFSET:]) & 0xFFFF
    struct.pack_into("<I", edited_shared, CHECKSUM_OFFSET,
                     pow(body_sum, WRITE_EXPONENT, MODULUS))
    allowed = {TERRAIN_OFFSET + tile_id(x, y) * 3 for x, y in coordinates}
    allowed.update(range(CHECKSUM_OFFSET, CHECKSUM_OFFSET + 4))
    actual = {i for i, (before, after) in enumerate(zip(shared, edited_shared)) if before != after}
    if not checksum_valid(edited_shared) or not actual <= allowed:
        raise ValueError("Shared scenario checksum or byte diff invalid")
    target = OUTPUT / "0010_SC/fixdataex.s14"
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(edited_shared)

    hashes = {name: hashlib.sha256(data).hexdigest() for name, data in output_maps.items()}
    hashes["fixdataex.s14"] = hashlib.sha256(edited_shared).hexdigest()
    (OUTPUT / "修改记录.json").write_text(json.dumps({
        "source": str(SOURCE), "routes": ROUTES, "tile_changes": changes,
        "shared_checksum_valid": True, "sha256": hashes,
    }, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"Built {OUTPUT}: {len(changes)} terrain tiles; shared checksum valid")


if __name__ == "__main__":
    main()
