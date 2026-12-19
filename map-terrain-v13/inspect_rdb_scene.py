"""Read only: inspect likely scene resources in SAN14's FieldEditor4 archive."""

from __future__ import annotations

import argparse
import re
import struct
import zlib
from pathlib import Path


def entries(index_path: Path):
    data = index_path.read_bytes()
    count = struct.unpack_from("<I", data, 0x10)[0]
    pos = struct.unpack_from("<I", data, 8)[0]
    for ordinal in range(count):
        pos = (pos + 3) & ~3
        if data[pos : pos + 4] != b"IDRK":
            raise ValueError(f"Invalid entry at {pos:x}")
        entry_size = struct.unpack_from("<Q", data, pos + 8)[0]
        c_size = struct.unpack_from("<I", data, pos + 0x10)[0]
        file_size = struct.unpack_from("<Q", data, pos + 0x18)[0]
        file_id, type_id, flags = struct.unpack_from("<III", data, pos + 0x24)
        address = data[pos + entry_size - c_size : pos + entry_size].split(b"\0", 1)[0].decode("ascii") if c_size else ""
        yield ordinal, file_id, type_id, flags, file_size, address
        pos += entry_size


def extract(index_path: Path, item):
    ordinal, file_id, type_id, flags, file_size, address = item
    m = re.fullmatch(r"([0-9a-f]+)@([0-9a-f]+)(?:#([0-9a-f]+))?(?:&([0-9a-f]+))?", address)
    if not m:
        raise ValueError(f"External/unknown address for {ordinal}: {address}")
    offset, stored_size = (int(m.group(i), 16) for i in (1, 2))
    suffix = ".bin" + (str(int(m.group(3), 16)) if m.group(3) else "")
    if m.group(4):
        suffix += "_" + str(int(m.group(4), 16))
    with (index_path.parent / (index_path.name + suffix)).open("rb") as src:
        src.seek(offset)
        header = src.read(0x30)
        if header[:4] != b"IDRK":
            raise ValueError(f"Invalid payload header for {ordinal}")
        entry_size = struct.unpack_from("<Q", header, 8)[0]
        internal_size = struct.unpack_from("<Q", header, 0x18)[0]
        internal_c_size = struct.unpack_from("<I", header, 0x10)[0]
        src.seek(offset + entry_size - internal_c_size)
        if flags & 0x20000:
            chunks = []
            total = 0
            while total < internal_size:
                chunk_len = struct.unpack("<I", src.read(4))[0]
                chunk = zlib.decompress(src.read(chunk_len))
                chunks.append(chunk)
                total += len(chunk)
            payload = b"".join(chunks)
        else:
            payload = src.read(internal_size)
    if len(payload) != file_size:
        raise ValueError(f"Size mismatch for {ordinal}: {len(payload)} != {file_size}")
    return payload


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("index", type=Path)
    ap.add_argument("--min-size", type=int, default=10_000_000)
    args = ap.parse_args()
    for item in entries(args.index):
        ordinal, file_id, type_id, flags, file_size, address = item
        if file_size < args.min_size or not address:
            continue
        payload = extract(args.index, item)
        ascii_runs = re.findall(rb"[ -~]{6,}", payload[:min(len(payload), 1_000_000)])
        print(f"{ordinal} id={file_id:08x} type={type_id:08x} size={file_size} sig={payload[:24].hex(' ')}")
        print(" strings:", [s[:100].decode("ascii", "replace") for s in ascii_runs[:12]])


if __name__ == "__main__":
    main()
