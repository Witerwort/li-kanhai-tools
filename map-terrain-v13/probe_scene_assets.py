"""Read-only inventory of FieldEditor4 models and terrain-sized assets."""

from __future__ import annotations

import argparse
import collections
import struct
from pathlib import Path

from inspect_rdb_scene import entries, extract


def chunks(data: bytes):
    if data[:4] != b"_M1G":
        raise ValueError("Not a G1M")
    offset = struct.unpack_from("<I", data, 0xC)[0]
    count = struct.unpack_from("<I", data, 0x14)[0]
    for _ in range(count):
        name = data[offset:offset + 8]
        size = struct.unpack_from("<I", data, offset + 8)[0]
        if size < 12 or offset + size > len(data):
            raise ValueError(f"Invalid chunk at {offset:x}")
        yield name, offset, size
        offset += size


def model_bbox(data: bytes):
    for name, offset, _ in chunks(data):
        if name[:4] == b"GM1G":
            return struct.unpack_from("<6f", data, offset + 20)
    return None


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("index", type=Path)
    parser.add_argument("--details", type=int)
    args = parser.parse_args()
    if args.details is not None:
        table = list(entries(args.index))
        item = table[args.details]
        data = extract(args.index, item)
        print("entry", item)
        for name, offset, size in chunks(data):
            print("chunk", name, hex(offset), size)
            if name[:4] == b"GM1G":
                start = offset + 12 + 4 + 4 + 24
                count = struct.unpack_from("<I", data, start)[0]
                print("subchunks", count)
                pos = start + 4
                for _ in range(count):
                    type_id, length = struct.unpack_from("<II", data, pos)
                    print("  ", hex(type_id), hex(pos), length, data[pos:pos + min(48, length)].hex(" "))
                    if type_id == 0x10004:
                        nbuf = struct.unpack_from("<I", data, pos + 8)[0]
                        bpos = pos + 12
                        for bi in range(nbuf):
                            unknown, stride, number, extra = struct.unpack_from("<4I", data, bpos)
                            payload = bpos + 16
                            print("     buffer", bi, "offset", hex(payload), "stride", stride, "count", number,
                                  "unknown", unknown, "extra", extra)
                            bpos = payload + stride * number
                        if bpos != pos + length:
                            print("     buffer end mismatch", hex(bpos), hex(pos + length))
                    pos += length
        return
    models = []
    layouts = collections.Counter()
    for item in entries(args.index):
        if item[2] != 0x563BDEF1:
            continue
        data = extract(args.index, item)
        layout = tuple(name[:4].decode("ascii", "replace") for name, _, _ in chunks(data))
        layouts[layout] += 1
        bbox = model_bbox(data)
        if bbox is None:
            continue
        xmin, ymin, zmin, xmax, ymax, zmax = bbox
        models.append((item[0], item[1], len(data), xmax - xmin, ymax - ymin, zmax - zmin, bbox, layout))
    print("layouts", layouts)
    print("models", len(models))
    for model in sorted(models, key=lambda m: m[3] * m[5], reverse=True)[:35]:
        print(model)
    for model in sorted(models, key=lambda m: m[3] * m[5])[:10]:
        print("small", model)


if __name__ == "__main__":
    main()
