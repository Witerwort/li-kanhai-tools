"""Terrain control and original material arrays from the installed field scene."""

from dataclasses import dataclass, replace
import io
from struct import iter_unpack

import numpy as np
from PIL import Image

from inspect_rdb_scene import entries, extract
from list_g1t_textures import textures
from native_scene import name_hash, objects
from preview_g1t_bc3 import dds_bc3


PALETTE_LABELS = ("疏草地", "暗色砂砾", "浅土路", "灰土坡", "深绿林地", "暗色岩土",
                  "裸岩", "浅湿地", "深湿地", "河床岩土", "绿色农田", "斑驳草地",
                  "深色泥滩", "砂砾地", "浅岩土", "褐色农田", "深色泥沼", "苔草地")
TERRAIN_PALETTE = {1: 0, 2: 2, 3: 1, 4: 7, 5: 4, 6: 17, 7: 8, 8: 5, 9: 14,
                   10: 6, 11: 3, 12: 9, 13: 9, 14: 9, 19: 6, 20: 6, 21: 9, 24: 9}


@dataclass(frozen=True)
class GroundMaterials:
    control: bytes
    palette: list
    channels: tuple
    size: int
    layer_count: int
    mip_count: int
    extra_albedo: bytes
    extra_size: int
    extra_levels: int
    blend_offset: float
    blend_range: float
    colors: tuple

    def mip(self, channel: int, level: int) -> bytes:
        # The field G1T texture arrays store all slices of a mip together.
        lengths = [max(1, (self.size >> i) // 4) ** 2 * 16
                   for i in range(self.mip_count)]
        offset = self.layer_count * sum(lengths[:level])
        size = self.layer_count * lengths[level]
        return self.channels[channel][offset:offset + size].tobytes()


def _fields(data):
    return {record.name: record.numeric_fields() for record in objects(data)}


def _find(records, field):
    key = name_hash(field)
    return next(fields for fields in records.values() if key in fields)


def _get(fields, key):
    return fields[name_hash(key)]


def read_ground(index, field_items, ground_ordinal: int, ground: bytes) -> GroundMaterials:
    field_by_id = {item[1]: item for item in field_items}
    kids_path = index.with_name("KIDSSystemResource.rdb")
    by_id = {item[1]: item for item in entries(kids_path)}
    # Both installed field scenes register independent composition/palette
    # databases. Locate the configuration belonging to the same ground G1T.
    ground_resource = field_items[ground_ordinal][1]
    texture_resource = name_hash("KTGLTexContextResourceHash")
    for composition_id, palette_id in ((0xf029fe04, 0x3215c4d1),
                                        (0x9d2ae2c1, 0xb6dcc68e)):
        if composition_id not in by_id or palette_id not in by_id:
            continue
        records = _fields(extract(kids_path, by_id[composition_id]))
        if not any(ground_resource in row.get(texture_resource, ()) for row in records.values()):
            continue
        composition = _find(records, "DetailTextureArrayInfoObjectNameHash")
        palette = _fields(extract(kids_path, by_id[palette_id]))[
            _get(composition, "PaletteObjectNameHash")[0]]
        break
    else:
        raise ValueError("未找到对应场景的原版地表调色表")

    detail_names = _get(records[_get(composition, "DetailTextureArrayInfoObjectNameHash")[0]], "Textures")
    palette_names = _get(palette, "MaterialNameHashArray")
    scales_u = _get(palette, "TexScaleUArray")
    scales_v = _get(palette, "TexScaleVArray")
    if not len(palette_names) == len(scales_u) == len(scales_v) == _get(palette, "PaletteNum")[0]:
        raise ValueError("原版地表调色表长度不符")
    lookup = [(detail_names.index(name), u, v)
              for name, u, v in zip(palette_names, scales_u, scales_v)]

    state = records[_get(composition, "DetailTexturesRenderStateObjectHash")[0]]
    table_id = _get(state, "TextureBindTableCSVFileResourceHash")[0]
    bindings = dict(iter_unpack("<II", extract(index, field_by_id[table_id])))
    if set(bindings) != {0, 1, 2}:
        raise ValueError("原版地表材质绑定不完整")
    channels = []
    containers = {}
    for slot in range(3):
        record = records[bindings[slot]]
        resource = record[texture_resource][0]
        if resource not in containers:
            containers[resource] = extract(index, field_by_id[resource])
        source = containers[resource]
        layer = list(textures(source))[record[0x00200571][0]]
        _, offset, length, start, size, height, fmt, mip_mode, _ = layer
        mip_count = mip_mode >> 4
        slice_count = len(detail_names)
        expected = slice_count * sum(max(1, (size >> i) // 4) ** 2 * 16
                                     for i in range(mip_count))
        if (fmt != 0x5b or size != height or mip_mode & 15 != 3
                or offset + length - start != expected):
            raise ValueError("原版地表材质数组格式异常")
        channels.append(memoryview(source)[start:offset + length])

    terrain = records[_get(composition, "ElementObjectArray")[0]]
    extra_state = records[_get(terrain, "ExAlbedoTexturesRenderStateObjectHash")[0]]
    extra_table = field_by_id[_get(extra_state, "TextureBindTableCSVFileResourceHash")[0]]
    extra_bindings = dict(iter_unpack("<II", extract(index, extra_table)))
    extra_record = records[extra_bindings[0]]
    extra_container = extract(index, field_by_id[extra_record[texture_resource][0]])
    extra_layer = list(textures(extra_container))[extra_record[0x00200571][0]]
    _, offset, length, start, extra_size, height, fmt, modes, _ = extra_layer
    extra_levels = modes >> 4
    extra_length = sum(max(1, (extra_size >> i) // 4) ** 2 * 8
                       for i in range(extra_levels))
    if fmt != 0x59 or extra_size != height or extra_length != offset + length - start:
        raise ValueError("原版地表额外颜色图格式异常")
    extra = extra_container[start:offset + length]

    _, _, _, start, width, height, fmt, _, _ = list(textures(ground))[1]
    if (width, height, fmt) != (2049, 2049, 1):
        raise ValueError("原版地表控制图格式异常")
    # Red is the primary index. Green uses 255 for no secondary, and blue
    # carries the blend strength on the samples with a secondary index.
    bgra = np.frombuffer(ground, dtype="u1", count=width * height * 4, offset=start)
    rgb = bgra.reshape(-1, 4)[:, 2::-1]
    primary, secondary = rgb[:, 0], rgb[:, 1]
    if primary.max() >= len(lookup) or np.any((secondary != 255) & (secondary >= len(lookup))):
        raise ValueError("地表控制图引用了未载入的材质")
    control = rgb.tobytes()
    material_set = GroundMaterials(control, lookup, tuple(channels), size, slice_count, mip_count,
                                   extra, extra_size, extra_levels,
                                   _get(composition, "NearFarBlendingOffset")[0],
                                   _get(composition, "NearFarBlendingRange")[0], ())
    mip = min(6, mip_count - 1)
    side = size >> mip
    span = side * side
    color_mip = material_set.mip(0, mip)
    colors = []
    for layer, _, _ in lookup:
        img = Image.open(io.BytesIO(dds_bc3(side, side, color_mip[layer * span:(layer + 1) * span])))
        rgb = img.convert("RGB").resize((1, 1), Image.Resampling.BOX).getpixel((0, 0))
        colors.append((*rgb, 255))
    return replace(material_set, colors=tuple(colors))
