"""Read-only preview of the three 4K BC3 layers in the large map G1T."""

from __future__ import annotations

import argparse
import io
import struct
from pathlib import Path

from PIL import Image

from inspect_rdb_scene import entries, extract
from list_g1t_textures import textures


def dds_bc3(width: int, height: int, pixels: bytes) -> bytes:
    top_size = width * height
    header = bytearray(128)
    header[:4] = b"DDS "
    struct.pack_into("<I", header, 4, 124)
    struct.pack_into("<I", header, 8, 0x00081007)
    struct.pack_into("<III", header, 12, height, width, top_size)
    struct.pack_into("<I", header, 76, 32)
    struct.pack_into("<I", header, 80, 4)
    header[84:88] = b"DXT5"
    struct.pack_into("<I", header, 108, 0x1000)
    return bytes(header) + pixels[:top_size]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("index", type=Path)
    ap.add_argument("output_dir", type=Path)
    args = ap.parse_args()
    table = list(entries(args.index))
    data = extract(args.index, table[184])
    args.output_dir.mkdir(parents=True, exist_ok=True)
    for tex in list(textures(data))[2:]:
        i, _, _, start, width, height, fmt, _, _ = tex
        if fmt != 0x5B:
            continue
        source = io.BytesIO(dds_bc3(width, height, data[start:]))
        img = Image.open(source)
        img.thumbnail((768, 768))
        out = args.output_dir / f"g1t-184-{i}.png"
        img.save(out)
        print(out, img.mode, img.size)


if __name__ == "__main__":
    main()
