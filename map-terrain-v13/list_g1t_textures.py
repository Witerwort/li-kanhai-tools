"""Read-only listing of G1T texture dimensions and storage formats."""

from __future__ import annotations

import argparse
import struct
from pathlib import Path

from inspect_rdb_scene import entries, extract


def textures(data: bytes):
    if data[:4] != b"GT1G":
        raise ValueError("Not a G1T")
    table_offset, count, platform = struct.unpack_from("<3I", data, 12)
    offsets = struct.unpack_from(f"<{count}I", data, table_offset)
    for i, rel in enumerate(offsets):
        pos = table_offset + rel
        mipsys, fmt, dxdy, _, _, _, _, extra_version = struct.unpack_from("<8B", data, pos)
        width, height = 1 << (dxdy & 0xF), 1 << (dxdy >> 4)
        header_size = 8
        if extra_version:
            extra_size = struct.unpack_from("<I", data, pos + 8)[0]
            header_size += extra_size
            if extra_size >= 16:
                width = struct.unpack_from("<I", data, pos + 20)[0]
            if extra_size >= 20:
                height = struct.unpack_from("<I", data, pos + 24)[0]
        end = table_offset + offsets[i + 1] if i + 1 < count else len(data)
        yield i, pos, end - pos, pos + header_size, width, height, fmt, mipsys, platform


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("index", type=Path)
    args = ap.parse_args()
    for item in entries(args.index):
        if item[2] != 0xAFBEC60C:
            continue
        data = extract(args.index, item)
        if data[:4] != b"GT1G":
            continue
        print("asset", item[0], hex(item[1]), len(data))
        for tex in textures(data):
            print("   ", tex[:3], tex[4:])


if __name__ == "__main__":
    main()
