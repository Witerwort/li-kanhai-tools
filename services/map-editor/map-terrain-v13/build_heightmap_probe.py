"""Build a reversible one-tile KHM visual probe for the Puyang riverbank.

The input game directory is read-only. Output is a standalone FieldEditor4
replacement in a release directory. The probe does not edit Map.bin.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import shutil
import struct
import zlib
from pathlib import Path

import numpy as np

from inspect_rdb_scene import entries, extract


TARGET_ORDINALS = (596, 926)
GRID_WIDTH = 2049
CENTER = (1367, 661)  # locally registered pixel for tile (142, 65)
OUTER_RADIUS = 6
INNER_RADIUS = 3
WATER_LEVEL = int(0.018 * 0xFFFFFFFF) & ~0xFF
CHUNK_SIZE = 16384


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as src:
        for chunk in iter(lambda: src.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def entry_offsets(index: bytes):
    pos = struct.unpack_from("<I", index, 8)[0]
    count = struct.unpack_from("<I", index, 0x10)[0]
    for ordinal in range(count):
        pos = (pos + 3) & ~3
        size = struct.unpack_from("<Q", index, pos + 8)[0]
        yield ordinal, pos
        pos += size


def lower_small_patch(payload: bytes) -> tuple[bytes, int]:
    if payload[:8] != b"_MHK0100":
        raise ValueError("Unexpected KHM signature")
    width, height = struct.unpack_from("<HH", payload, 0x10)
    if (width + 1, height + 1) != (GRID_WIDTH, GRID_WIDTH):
        raise ValueError("Unexpected KHM dimensions")
    out = bytearray(payload)
    grid = np.frombuffer(out, dtype="<u4", offset=32).reshape(GRID_WIDTH, GRID_WIDTH)
    cx, cy = CENTER
    x0, x1 = cx - OUTER_RADIUS, cx + OUTER_RADIUS + 1
    y0, y1 = cy - OUTER_RADIUS, cy + OUTER_RADIUS + 1
    yy, xx = np.mgrid[y0:y1, x0:x1]
    distance = np.hypot(xx - cx, yy - cy)
    weight = np.clip((OUTER_RADIUS - distance) / (OUTER_RADIUS - INNER_RADIUS), 0, 1)
    weight = weight * weight * (3 - 2 * weight)
    current = grid[y0:y1, x0:x1].astype(np.float64)
    lowered = np.minimum(current, np.rint(current * (1 - weight) + WATER_LEVEL * weight))
    lowered = (lowered.astype("<u4") & np.uint32(0xFFFFFF00))
    changed = int(np.count_nonzero(grid[y0:y1, x0:x1] != lowered))
    grid[y0:y1, x0:x1] = lowered
    return bytes(out), changed


def compress_rdb_block(old_block_header: bytes, payload: bytes) -> bytes:
    if old_block_header[:4] != b"IDRK":
        raise ValueError("Invalid RDB block")
    uncompressed_size = struct.unpack_from("<Q", old_block_header, 0x18)[0]
    if uncompressed_size != len(payload):
        raise ValueError("Payload size changed")
    compressed = bytearray()
    for i in range(0, len(payload), CHUNK_SIZE):
        chunk = zlib.compress(payload[i:i + CHUNK_SIZE], level=9)
        compressed += struct.pack("<I", len(chunk)) + chunk
    # The game's RDB block format terminates compressed chunk streams with
    # a zero-length chunk. The first probe omitted this and crashed at menu.
    compressed += struct.pack("<I", 0)
    header = bytearray(old_block_header)
    struct.pack_into("<Q", header, 8, len(header) + len(compressed))
    struct.pack_into("<I", header, 0x10, len(compressed))
    return bytes(header) + compressed


def validate_block(path: Path, address: str, expected_size: int) -> None:
    match = re.fullmatch(r"([0-9a-f]+)@([0-9a-f]+)(?:#[0-9a-f]+)?(?:&[0-9a-f]+)?", address)
    if not match:
        raise ValueError("Invalid RDB address")
    offset, block_size = (int(match.group(i), 16) for i in (1, 2))
    with path.open("rb") as src:
        src.seek(offset)
        block = src.read(block_size)
    if len(block) != block_size or block[:4] != b"IDRK":
        raise ValueError("Incomplete RDB block")
    entry_size = struct.unpack_from("<Q", block, 8)[0]
    comp_size = struct.unpack_from("<I", block, 0x10)[0]
    file_size = struct.unpack_from("<Q", block, 0x18)[0]
    pos = entry_size - comp_size
    if entry_size != block_size or file_size != expected_size:
        raise ValueError("RDB size fields disagree")
    decoded = 0
    while True:
        chunk_size = struct.unpack_from("<I", block, pos)[0]
        pos += 4
        if chunk_size == 0:
            break
        decoded += len(zlib.decompress(block[pos:pos + chunk_size]))
        pos += chunk_size
    if pos != block_size or decoded != expected_size:
        raise ValueError("RDB chunk stream or zero terminator invalid")


def main():
    global CENTER, OUTER_RADIUS, INNER_RADIUS
    ap = argparse.ArgumentParser()
    ap.add_argument("source_index", type=Path)
    ap.add_argument("output_dir", type=Path)
    ap.add_argument("--center-x", type=int, default=CENTER[0])
    ap.add_argument("--center-y", type=int, default=CENTER[1])
    ap.add_argument("--outer-radius", type=int, default=OUTER_RADIUS)
    ap.add_argument("--inner-radius", type=int, default=INNER_RADIUS)
    ap.add_argument("--tile-x", type=int, default=142)
    ap.add_argument("--tile-y", type=int, default=65)
    args = ap.parse_args()
    CENTER = (args.center_x, args.center_y)
    OUTER_RADIUS, INNER_RADIUS = args.outer_radius, args.inner_radius
    if not (0 < INNER_RADIUS < OUTER_RADIUS < min(CENTER[0], CENTER[1], GRID_WIDTH - CENTER[0], GRID_WIDTH - CENTER[1])):
        raise ValueError("Probe radii or center outside KHM grid")
    args.output_dir.mkdir(parents=True, exist_ok=True)
    source_items = list(entries(args.source_index))
    output_index = args.output_dir / args.source_index.name
    index = bytearray(args.source_index.read_bytes())
    positions = dict(entry_offsets(index))
    output_bins: dict[str, Path] = {}
    report = {"probe_tile": [args.tile_x, args.tile_y], "khm_pixel": list(CENTER), "radius": OUTER_RADIUS, "assets": []}

    for ordinal in TARGET_ORDINALS:
        item = source_items[ordinal]
        original = extract(args.source_index, item)
        edited, count = lower_small_patch(original)
        if count == 0:
            raise ValueError("No height samples changed")
        match = re.fullmatch(r"([0-9a-f]+)@([0-9a-f]+)(?:#([0-9a-f]+))?(?:&([0-9a-f]+))?", item[5])
        if not match:
            raise ValueError(f"Unrecognized address {item[5]}")
        old_offset = int(match.group(1), 16)
        suffix = ".bin" + (str(int(match.group(3), 16)) if match.group(3) else "")
        if match.group(4):
            suffix += "_" + str(int(match.group(4), 16))
        source_bin = args.source_index.with_name(args.source_index.name + suffix)
        output_bin = output_bins.get(suffix)
        if output_bin is None:
            output_bin = args.output_dir / source_bin.name
            shutil.copyfile(source_bin, output_bin)
            output_bins[suffix] = output_bin
        with source_bin.open("rb") as src:
            src.seek(old_offset)
            prefix = src.read(0x30)
            header_len = struct.unpack_from("<Q", prefix, 8)[0] - struct.unpack_from("<I", prefix, 0x10)[0]
            src.seek(old_offset)
            old_header = src.read(header_len)
        block = compress_rdb_block(old_header, edited)
        with output_bin.open("ab") as dst:
            pad = (-dst.tell()) % 16
            dst.write(b"\0" * pad)
            new_offset = dst.tell()
            dst.write(block)
        new_address = f"{new_offset:x}@{len(block):x}"
        if match.group(3):
            new_address += f"#{match.group(3)}"
        if match.group(4):
            new_address += f"&{match.group(4)}"
        entry_pos = positions[ordinal]
        entry_len = struct.unpack_from("<Q", index, entry_pos + 8)[0]
        old_c_size = struct.unpack_from("<I", index, entry_pos + 0x10)[0]
        if len(new_address) + 1 != old_c_size:
            raise ValueError(f"Index address length changed: {item[5]} -> {new_address}")
        start = entry_pos + entry_len - old_c_size
        index[start:start + old_c_size] = new_address.encode("ascii") + b"\0"
        report["assets"].append({"ordinal": ordinal, "file_id": f"{item[1]:08x}", "bin": output_bin.name,
                                 "changed_pixels": count, "old_address": item[5], "new_address": new_address})

    output_index.write_bytes(index)
    output_items = list(entries(output_index))
    for ordinal in TARGET_ORDINALS:
        address = output_items[ordinal][5]
        suffix = ".bin" + (str(int(address.split("#", 1)[1].split("&", 1)[0], 16)) if "#" in address else "")
        if "&" in address:
            suffix += "_" + str(int(address.split("&", 1)[1], 16))
        validate_block(output_index.with_name(output_index.name + suffix), address, output_items[ordinal][4])
        if extract(output_index, output_items[ordinal]) != lower_small_patch(extract(args.source_index, source_items[ordinal]))[0]:
            raise ValueError(f"Roundtrip verification failed for {ordinal}")
    report["source_sha256"] = {args.source_index.name: sha256(args.source_index)}
    report["output_sha256"] = {p.name: sha256(p) for p in [output_index, *output_bins.values()]}
    (args.output_dir.parent / "修改记录.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(report, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
