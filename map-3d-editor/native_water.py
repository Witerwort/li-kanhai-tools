"""Resolve the original river ripple normal frames through the game binding table."""

from dataclasses import dataclass
import csv
import io

from list_g1t_textures import textures
from native_scene import name_hash, objects


@dataclass(frozen=True)
class WaterFrames:
    size: int
    count: int
    mips: tuple


def read_water(read):
    records = {record.name: record for record in objects(read(0xdab638b2))}
    state = records[0xf2532380].numeric_fields()
    bindings = read(state[name_hash("TextureBindTableCSVFileResourceHash")][0])
    lines = csv.reader(io.StringIO(bindings.decode("utf-8-sig")))
    keys = [(int(row[0]), name_hash(row[1])) for row in lines if row and not row[0].startswith(";")]
    if sorted(i for i, _ in keys) != list(range(len(keys))):
        raise ValueError("原版水波纹理帧序号不连续")
    containers = {}
    levels = []
    for _, key in sorted(keys):
        refs = records[key].numeric_fields()
        resource = refs[name_hash("KTGLTexContextResourceHash")][0]
        if resource not in containers:
            blob = read(resource)
            containers[resource] = blob, list(textures(blob))
        blob, layers = containers[resource]
        _, offset, length, start, size, height, fmt, modes, _ = layers[refs[0x200571][0]]
        mip_count = modes >> 4
        if fmt not in (8, 0x5b) or size != height or (levels and len(levels) != mip_count):
            raise ValueError("原版水波纹理帧格式不匹配")
        if not levels:
            levels = [bytearray() for _ in range(mip_count)]
            frame_size = size
        if size != frame_size:
            raise ValueError("原版水波纹理帧尺寸不匹配")
        for i, group in enumerate(levels):
            span = max(1, (size >> i) // 4) ** 2 * 16
            group.extend(blob[start:start + span])
            start += span
        if start != offset + length:
            raise ValueError("原版水波纹理帧长度不匹配")
    return WaterFrames(frame_size, len(keys), tuple(levels))
