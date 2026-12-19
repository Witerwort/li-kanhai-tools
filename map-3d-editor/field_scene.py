"""Read original map models, their texture bindings and field placement data."""

from collections import defaultdict
from dataclasses import dataclass
from functools import lru_cache
import io
import math
import struct

import numpy as np
from PIL import Image

from inspect_rdb_scene import entries, extract
from list_g1t_textures import textures
from native_assets import G1M_TYPE, simple_mesh
from native_scene import model_texture_bindings, name_hash, objects
from native_water import read_water


def numeric(record, *keys):
    return record.numeric_fields(set(keys))


MODEL = name_hash("KTGLModelDataResourceHash")
DISPLAY = name_hash("DisplaysetObjectNameHash")
POSITION = name_hash("WorldPosition")
QUATERNION = name_hash("WorldQuaternion")
SCALE = name_hash("WorldScale")
TEMPLATE_NAME = 0xc69eb271


@dataclass(frozen=True)
class Template:
    name: str
    mesh: int
    rotation: tuple


class FieldScene:
    def __init__(self, field_index, field_items, material_folder=None):
        folder = field_index.parent
        material_folder = material_folder or folder
        kids_path = folder / "KIDSSystemResource.rdb"
        self.resources = {}
        for path, items in [(field_index, field_items),
                            (material_folder / "MaterialEditor.rdb", None),
                            (material_folder / "system.rdb", None),
                            (kids_path, None)]:
            for item in items if items is not None else entries(path):
                if item[-1]:
                    self.resources.setdefault(item[1], (path, item))
        model_ordinals = {item[1]: item[0] for item in field_items if item[2] == G1M_TYPE}
        self.model_ids = {ordinal: model for model, ordinal in model_ordinals.items()}
        self.bindings = {}
        self.templates = {}
        for binding_id in (0xcbe47931, 0xe755daee):
            table = self.read(binding_id)
            self.bindings.update(model_texture_bindings(table, self.read))
        for model_db_id, template_db_id in ((0xcbe47931, 0x03d03eb5),
                                             (0xe755daee, 0x77916472)):
            display_sets = {}
            for record in objects(self.read(model_db_id)):
                if any(key == MODEL for _, _, key in record.properties):
                    display_sets[record.name] = numeric(record, MODEL)[MODEL][0]
            templates = {}
            for record in objects(self.read(template_db_id)):
                values = numeric(record, DISPLAY, QUATERNION, TEMPLATE_NAME)
                name = bytes(values[TEMPLATE_NAME]).split(b"\0", 1)[0].decode("ascii")
                model = display_sets[values[DISPLAY][0]]
                templates[record.name] = Template(name, model_ordinals[model], values[QUATERNION])
            self.templates[template_db_id] = templates
        self.texture_keys = frozenset(key for slots in self.bindings.values() for key in slots.values())
        self.static = self.read_static(0x6dbf662e, self.templates[0x03d03eb5])
        self.plants = self.read_plants(0xb43fcef2, self.templates[0x03d03eb5])
        self.water = read_water(self.read)
        self.decals = self.read_decals()
        self.image = lru_cache(maxsize=128)(self.image)
        self.decal_texture = lru_cache(maxsize=12)(self.decal_texture)

    def read(self, resource):
        return extract(*self.resources[resource])

    def read_static(self, resource, templates):
        rows = defaultdict(list)
        for record in objects(self.read(resource)):
            values = numeric(record, POSITION, QUATERNION, SCALE)
            template = templates[record.parent]
            p, q, s = (values[POSITION], values.get(QUATERNION, template.rotation), values[SCALE])
            if not all(math.isfinite(v) for v in p + q + s):
                raise ValueError("原版摆件变换包含无效数字")
            rows[template.mesh].append([*p, *q, *s])
        return dict(rows)

    def read_plants(self, resource, templates):
        records = list(objects(self.read(resource)))
        instance_templates = {record.name: templates[record.parent].mesh for record in records
                              if record.parent in templates}
        res_key = name_hash("ResourceMap")
        fields = next(record.numeric_fields() for record in records
                      if any(key == res_key for _, _, key in record.properties))
        get = lambda name: fields[name_hash(name)]
        cols, rows = get("NumCells")
        width, height = get("FieldSize")
        offset_x, offset_z = get("FieldOffset")
        resources = np.asarray(fields[res_key], dtype=np.uint8).reshape(rows, cols)
        densities = np.asarray(get("DensityMap"), dtype=np.float32).reshape(rows, cols)
        biome_info = np.asarray(get("BiomeInfoArray"), dtype=np.uint32).reshape(-1, 5)
        elements = np.asarray(get("ElementInfoArray"), dtype=np.float32).reshape(-1, 9)
        seeds = get("ElementRandomSeedArray")
        objects_by_element = get("ElementObjectHashArray")
        component_data = iter(get("ComponentInfoArray"))
        components = []
        for count in component_data:
            components.append(tuple(next(component_data) for _ in range(count)))
            if (next(component_data), next(component_data)) != (0, 0):
                raise ValueError("原版植被组件含未识别的扩展项")
        groups = defaultdict(list)
        for biome, row in enumerate(biome_info):
            if row[0] != 1 or any(row[2:]):
                raise ValueError("原版植被环境包含多个组件")
            grid_z, grid_x = np.nonzero(resources == biome)
            density = densities[grid_z, grid_x]
            for index in components[row[1]]:
                # The source map describes density, model, scale range and
                # per-element seed. Sample a repeatable instance per cell.
                radius, scale_min, scale_max = elements[index, :3]
                rng = np.random.default_rng([seeds[index], biome])
                active = rng.random(len(density)) < density * radius
                count = np.count_nonzero(active)
                if not count:
                    continue
                x = offset_x + (grid_x[active] + rng.random(count)) * width / cols
                z = offset_z + (grid_z[active] + rng.random(count)) * height / rows
                yaw = rng.random(count) * (2 * np.pi)
                scale = rng.uniform(scale_min, scale_max, count)
                mesh = instance_templates[objects_by_element[index]]
                groups[mesh].extend(np.column_stack((x, z, yaw, scale)).round(4).tolist())
        return dict(groups)

    def named_models(self):
        return {template.name: template.mesh for template in self.templates[0x03d03eb5].values()}

    def read_decals(self):
        arrays = {record.name: numeric(record, POSITION, QUATERNION, SCALE,
                                       name_hash("AlbedoTextureArraySlice"))
                  for record in objects(self.read(0xbcd69596))}
        rows = []
        for instance in objects(self.read(0xcb5e7e4f)):
            template = arrays[instance.parent]
            values = template | numeric(instance, POSITION, QUATERNION, SCALE)
            layer = values[name_hash("AlbedoTextureArraySlice")][0]
            rows.append([*values[POSITION], *values[QUATERNION], *values[SCALE], layer])
        return rows

    def decal_texture(self, channel, layer):
        # Volume decal texture objects bound in FieldEditor4's decal database.
        handles = (0x26bd744b, 0x988cac81, 0x63520ec, 0xc406c903)
        registry = {r.name: r for r in objects(self.read(0x554936c2))}
        record = registry[handles[channel]].numeric_fields()
        blob = self.read(record[name_hash("KTGLTexContextResourceHash")][0])
        entry = list(textures(blob))[record[0x00200571][0]]
        _, _, _, start, width, height, fmt, mode, _ = entry
        if mode & 15 != 3 or fmt not in (0x5f, 0x5c):
            raise ValueError("原版道路贴花纹理格式异常")
        span = width * height // (2 if fmt == 0x5c else 1)
        return texture_png(blob, start + span * layer, width, height, fmt)

    def mesh(self, ordinal):
        resource = self.model_ids[ordinal]
        geometry = simple_mesh(self.read(resource))
        slots = self.bindings[resource]
        submeshes = []
        for draw in geometry["submeshes"]:
            material = geometry["materials"][draw["materialSlot"]]
            bindings = {semantic: slots[slot] for slot, _, semantic, *_ in material}
            submeshes.append([draw["indexStart"], draw["indexCount"], bindings])
        vertices = np.empty((len(geometry["positions"]) // 3, 8), dtype="<f4")
        vertices[:, :3] = np.reshape(geometry["positions"], (-1, 3))
        vertices[:, 3:6] = np.reshape(geometry["normals"], (-1, 3))
        vertices[:, 6:] = np.reshape(geometry["uv"], (-1, 2))
        indices = np.asarray(geometry["indices"], dtype="<u4")
        header = dict(vertices=len(vertices), indices=len(indices), submeshes=submeshes,
                      bounds=geometry["bbox"])
        return header, vertices.tobytes() + indices.tobytes()

    def image(self, resource, layer):
        if (resource, layer) not in self.texture_keys:
            raise KeyError(resource)
        blob = self.read(resource)
        _, _, _, start, width, height, fmt, _, _ = list(textures(blob))[layer]
        return texture_png(blob, start, width, height, fmt)


def texture_png(blob, start, width, height, fmt):
    if fmt in (2, 4):
        channels = 1 if fmt == 2 else 4
        pixels = np.frombuffer(blob, dtype="<f4", offset=start, count=width * height * channels)
        data = (np.clip(pixels, 0, 1) * 255 + .5).astype(np.uint8)
        if channels == 1:
            data = np.repeat(data, 4)
            data[3::4] = 255
        picture = Image.frombytes("RGBA", (width, height), data.tobytes())
    else:
        fourcc, dxgi, block = {0x59: (b"DXT1", 0, 8), 0x5b: (b"DXT5", 0, 16),
                              0x5c: (b"BC4U", 0, 8), 0x5e: (b"DX10", 95, 16),
                              0x5f: (b"DX10", 98, 16)}[fmt]
        span = ((width + 3) // 4) * ((height + 3) // 4) * block
        header = bytearray(148 if dxgi else 128)
        struct.pack_into("<4s5I", header, 0, b"DDS ", 124, 0x81007, height, width, span)
        struct.pack_into("<2I4s", header, 76, 32, 4, fourcc)
        struct.pack_into("<I", header, 108, 0x1000)
        if dxgi:
            struct.pack_into("<5I", header, 128, dxgi, 3, 0, 1, 0)
        picture = Image.open(io.BytesIO(bytes(header) + blob[start:start + span])).convert("RGBA")
    png = io.BytesIO()
    picture.save(png, format="PNG", compress_level=1)
    return png.getvalue()
