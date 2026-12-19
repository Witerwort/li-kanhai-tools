"""Inspect native Katana object databases without guessing object bindings."""

from __future__ import annotations

from dataclasses import dataclass
import struct


def name_hash(name: str) -> int:
    """Game-side resource/property name hash (as opposed to a typed filename wrapper)."""
    value = 0
    for byte in reversed(name.encode("utf-8")):
        value = (value + (byte if byte < 128 else byte - 256)) * 31 & 0xFFFFFFFF
    return value


@dataclass(frozen=True)
class SceneObject:
    name: int
    kind: int
    parent: int | None
    properties: tuple[tuple[int, int, int], ...]
    values: memoryview

    def numeric_fields(self, selected=None) -> dict[int, tuple[int | float, ...]]:
        # IDOK/RDOK group declarations before values. Byte arrays are packed.
        formats = {1: "B", 4: "I", 5: "I", 8: "f"}
        result = {}
        start = 0
        for encoding, count, key in self.properties:
            if count == 0:
                continue
            if encoding not in formats:
                raise ValueError(f"Unsupported object property encoding {encoding}")
            fmt = f"<{count}{formats[encoding]}"
            size = struct.calcsize(fmt)
            if start + size > len(self.values):
                raise ValueError("Object property exceeds its record")
            if selected is None or key in selected:
                result[key] = struct.unpack_from(fmt, self.values, start)
                if selected is not None and selected <= result.keys():
                    return result
            start += size
        if start != len(self.values):
            raise ValueError("Object property length mismatch")
        return result


def objects(data: bytes):
    if len(data) < 28 or data[:8] != b"_DOK0000":
        raise ValueError("Unsupported object database header")
    cursor, version, count, _, size = struct.unpack_from("<5I", data, 8)
    if cursor != 28 or version != 10 or size != len(data):
        raise ValueError("Invalid object database size or version")
    view = memoryview(data)
    for _ in range(count):
        if cursor + 24 > size:
            raise ValueError("Truncated object header")
        tag = data[cursor:cursor + 8]
        length, name, kind, parent_or_count = struct.unpack_from("<4I", data, cursor + 8)
        start = cursor + 24
        end = cursor + length
        parent = None
        fields = parent_or_count
        if tag == b"RDOK0000":
            if start + 4 > end:
                raise ValueError("Truncated derived object header")
            parent = parent_or_count
            fields = struct.unpack_from("<I", data, start)[0]
            start += 4
        elif tag != b"IDOK0000":
            raise ValueError("Unknown object record tag")
        values = start + 12 * fields
        if values > end or end > size:
            raise ValueError("Object record extends past its container")
        properties = tuple(struct.iter_unpack("<3I", view[start:values]))
        yield SceneObject(name, kind, parent, properties, view[values:end])
        cursor = (end + 3) & ~3
    if cursor != size:
        raise ValueError("Unexpected trailing bytes in object database")


def model_texture_bindings(database: bytes, binding_table) -> dict[int, dict[int, tuple[int, int]]]:
    """Resolve model resource IDs to texture slot -> (G1T resource ID, layer)."""
    registry = {record.name: record.numeric_fields() for record in objects(database)}
    model_field = name_hash("KTGLModelDataResourceHash")
    state_field = name_hash("TexturesRenderStateObjectHash")
    table_field = name_hash("TextureBindTableCSVFileResourceHash")
    resource_field = name_hash("KTGLTexContextResourceHash")
    results = {}
    for fields in registry.values():
        if model_field not in fields or state_field not in fields:
            continue
        model = fields[model_field][0]
        state = registry[fields[state_field][0]]
        table = state[table_field][0]
        slots = {}
        for slot, texture_object in struct.iter_unpack("<II", binding_table(table)):
            entry = registry[texture_object]
            resource = entry[resource_field][0]
            if slot in slots:
                raise ValueError("Repeated texture slot")
            slots[slot] = (resource, entry[0x00200571][0])
        if model in results and results[model] != slots:
            raise ValueError("Conflicting materials for the same model")
        results[model] = slots
    return results
