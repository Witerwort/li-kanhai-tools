"""Read-only inventory and geometry validation for SAN14 FieldEditor4 assets.

The game archive remains the source of truth. This module records resource
metadata and decodes G1M vertex/index buffers without copying game assets into
the editor distribution.
"""

from __future__ import annotations

import argparse
import json
import struct
import sys
from collections import Counter
from pathlib import Path

TERRAIN_TOOLS = Path(__file__).resolve().parents[1] / "map-terrain-v13"
sys.path.insert(0, str(TERRAIN_TOOLS))
from inspect_rdb_scene import entries, extract  # noqa: E402
from list_g1t_textures import textures  # noqa: E402
from probe_scene_assets import chunks, model_bbox  # noqa: E402

G1M_TYPE = 0x563BDEF1
G1T_TYPE = 0xAFBEC60C
KHM_TYPE = 0xD7F47FB1
ASRS_TYPE = 0xBBD39F2D


def geometry_buffers(data: bytes) -> tuple[list[tuple[int, int, int]], list[tuple[int, int, int]]]:
    """Return (vertex start/stride/count, index start/width/count) per G1M stream."""
    vertices: list[tuple[int, int, int]] = []
    indices: list[tuple[int, int, int]] = []
    for name, offset, _ in chunks(data):
        if name[:4] != b"GM1G":
            continue
        pos = offset + 44
        section_count = struct.unpack_from("<I", data, pos)[0]
        pos += 4
        for _ in range(section_count):
            section_type, length = struct.unpack_from("<II", data, pos)
            end = pos + length
            if section_type == 0x10004:
                count = struct.unpack_from("<I", data, pos + 8)[0]
                cursor = pos + 12
                for _ in range(count):
                    _, stride, number, _ = struct.unpack_from("<4I", data, cursor)
                    cursor += 16
                    if stride < 12 or cursor + stride * number > end:
                        raise ValueError("G1M vertex buffer exceeds section")
                    vertices.append((cursor, stride, number))
                    cursor += stride * number
                if cursor != end:
                    raise ValueError("G1M vertex section length mismatch")
            elif section_type == 0x10007:
                count = struct.unpack_from("<I", data, pos + 8)[0]
                cursor = pos + 12
                for _ in range(count):
                    number, bits, _ = struct.unpack_from("<3I", data, cursor)
                    cursor += 12
                    if bits not in (16, 32) or cursor + number * (bits // 8) > end:
                        raise ValueError("G1M index buffer exceeds section")
                    indices.append((cursor, bits, number))
                    cursor = (cursor + number * (bits // 8) + 3) & ~3
                if cursor != end:
                    raise ValueError("G1M index section length mismatch")
            pos = end
    paired = len(vertices) == len(indices)
    for index, (start, bits, number) in enumerate(indices):
        if number % 3:
            raise ValueError("G1M index count is not triangles")
        format_char = "H" if bits == 16 else "I"
        vertex_limit = vertices[index][2] if paired else max(stream[2] for stream in vertices)
        if number and max(struct.unpack_from(f"<{number}{format_char}", data, start)) >= vertex_limit:
            raise ValueError("G1M index references missing vertex")
    return vertices, indices


def _draw_sections(data: bytes) -> tuple[list[dict], list[tuple[int, ...]], list[list[tuple[int, ...]]]]:
    # G1MG vertex declarations and submesh records, cross-checked against
    # https://github.com/Joschuka/fmt_g1m/blob/master/Noesis/plugins/python/fmt_g1m.py
    layouts = []
    draws = []
    materials = []
    for tag, offset, length in chunks(data):
        if tag[:4] != b"GM1G":
            continue
        section_count = struct.unpack_from("<I", data, offset + 44)[0]
        cursor = offset + 48
        for _ in range(section_count):
            kind, size, count = struct.unpack_from("<III", data, cursor)
            end = cursor + size
            if size < 12 or end > offset + length:
                raise ValueError("G1M draw section exceeds its chunk")
            start = cursor + 12
            if kind == 0x10002:
                for _ in range(count):
                    if start + 16 > end:
                        raise ValueError("Truncated G1M material")
                    texture_count = struct.unpack_from("<I", data, start + 4)[0]
                    start += 16
                    stop = start + texture_count * 12
                    if stop > end:
                        raise ValueError("G1M material texture slots exceed their section")
                    materials.append(list(struct.iter_unpack("<6H", data[start:stop])))
                    start = stop
                if start != end:
                    raise ValueError("G1M material section size mismatch")
            elif kind == 0x10005:
                for _ in range(count):
                    stream_count = struct.unpack_from("<I", data, start)[0]
                    start += 4
                    if start + stream_count * 4 + 4 > end:
                        raise ValueError("G1M vertex stream list exceeds its declaration")
                    streams = struct.unpack_from(f"<{stream_count}I", data, start)
                    start += stream_count * 4
                    attribute_count = struct.unpack_from("<I", data, start)[0]
                    start += 4
                    if start + attribute_count * 8 > end:
                        raise ValueError("G1M vertex attributes exceed their declaration")
                    attributes = {}
                    for _ in range(attribute_count):
                        stream, field, fmt, semantic, layer = struct.unpack_from("<HHHBB", data, start)
                        if stream >= len(streams):
                            raise ValueError("G1M vertex attribute references an undeclared stream")
                        attributes[semantic, layer] = (streams[stream], field, fmt)
                        start += 8
                    layouts.append(attributes)
                if start != end:
                    raise ValueError("G1M vertex declaration size mismatch")
            elif kind == 0x10008:
                if start + count * 56 != end:
                    raise ValueError("Unsupported G1M submesh record size")
                draws.extend(struct.iter_unpack("<14I", data[start:end]))
            cursor = end
    return layouts, draws, materials


def simple_mesh(data: bytes) -> dict:
    """Decode FieldEditor4 submeshes using explicit stream and draw ranges."""
    vertices, indices = geometry_buffers(data)
    layouts, draws, materials = _draw_sections(data)
    if not layouts or not draws:
        raise ValueError("G1M 缺少顶点声明或子网格")
    positions: list[float] = []
    triangles: list[int] = []
    normals: list[float] = []
    uv: list[float] = []
    submeshes: list[dict] = []
    vertex_formats = {(0, 2): "<3f", (3, 11): "<3e", (5, 1): "<2f", (5, 10): "<2e"}
    for draw in draws:
        layout_id, index_id, primitive, vertex_first, vertex_count, index_first, index_count = (
            draw[1], draw[7], *draw[9:14]
        )
        if index_count == 0:
            continue
        if primitive != 3 or index_count % 3 or layout_id >= len(layouts) or index_id >= len(indices):
            raise ValueError("G1M 子网格的绘制类型或索引无效")
        for semantic, destination in ((0, positions), (3, normals), (5, uv)):
            attr = layouts[layout_id].get((semantic, 0))
            if attr is None:
                raise ValueError(f"G1M 缺少顶点属性 {semantic}")
            stream, field, fmt = attr
            encoding = vertex_formats.get((semantic, fmt))
            if encoding is None or stream >= len(vertices):
                raise ValueError(f"G1M 使用不支持的顶点属性 {semantic}/{fmt}")
            start, stride, count = vertices[stream]
            if field + struct.calcsize(encoding) > stride or vertex_first + vertex_count > count:
                raise ValueError("G1M 顶点范围超出数据流")
            for i in range(vertex_first, vertex_first + vertex_count):
                destination.extend(struct.unpack_from(encoding, data, start + i * stride + field))

        start, bits, count = indices[index_id]
        if index_first + index_count > count:
            raise ValueError("G1M 三角索引范围超出数据流")
        encoding = "H" if bits == 16 else "I"
        values = struct.unpack_from(f"<{index_count}{encoding}", data, start + index_first * (bits // 8))
        if min(values) < vertex_first or max(values) >= vertex_first + vertex_count:
            raise ValueError("G1M 三角索引超出子网格顶点范围")
        base = len(positions) // 3 - vertex_count
        submeshes.append({"indexStart": len(triangles), "indexCount": index_count,
                          "shaderSlot": draw[5], "materialSlot": draw[6]})
        triangles.extend(base + value - vertex_first for value in values)
    if not triangles:
        raise ValueError("G1M 没有可绘制的三角形")
    return {"positions": positions, "indices": triangles, "normals": normals, "uv": uv,
            "submeshes": submeshes, "materials": materials, "bbox": model_bbox(data)}


def inventory(index_path: Path) -> dict:
    table = list(entries(index_path))
    model_records = []
    texture_records = []
    failures = []
    for item in table:
        ordinal, file_id, type_id, _, file_size, _ = item
        if type_id not in (G1M_TYPE, G1T_TYPE):
            continue
        try:
            payload = extract(index_path, item)
            if type_id == G1M_TYPE:
                streams, faces = geometry_buffers(payload)
                model_records.append({
                    "ordinal": ordinal, "fileId": f"{file_id:08x}",
                    "bytes": file_size, "bbox": model_bbox(payload),
                    "vertexStreams": len(streams), "indexStreams": len(faces),
                    "streamsPaired": len(streams) == len(faces),
                    "vertices": sum(s[2] for s in streams),
                    "triangles": sum(s[2] // 3 for s in faces),
                })
            else:
                texture_records.append({
                    "ordinal": ordinal, "fileId": f"{file_id:08x}",
                    "bytes": file_size,
                    "layers": [{"index": t[0], "width": t[4], "height": t[5],
                                "format": t[6]} for t in textures(payload)],
                })
        except (ValueError, OSError, struct.error) as exc:
            failures.append({"ordinal": ordinal, "error": str(exc)})
    return {
        "source": str(index_path.resolve()), "entries": len(table),
        "types": {f"{key:08x}": value for key, value in Counter(item[2] for item in table).items()},
        "models": model_records, "textures": texture_records,
        "khmOrdinals": [item[0] for item in table if item[2] == KHM_TYPE],
        "asrsOrdinals": [item[0] for item in table if item[2] == ASRS_TYPE],
        "failures": failures,
    }


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("index", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    result = inventory(args.index)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"{len(result['models'])} models, {len(result['textures'])} textures, "
          f"{len(result['failures'])} failures → {args.output}")


if __name__ == "__main__":
    main()
