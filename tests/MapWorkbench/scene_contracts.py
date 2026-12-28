"""F07 scene cleaning: native-shaped synthetic archive plus read-only real resource scan."""

import struct
import sys
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

import numpy as np

from editor_contracts import FIXTURES, editor
from field_scene import FieldScene
from native_scene import name_hash, objects
import workbench_scene as scene_module

GRID = (0, 0, 10, 10)
SHIFT = (0, 0)
TILE = (1, 2)
PLANT = scene_module.PLANTS
ROCK = scene_module.ROCKS
DECAL = scene_module.DECALS
TEMPLATE = 0xbcd69596
ESCAPE = 0x2244
POSITION, SCALE = scene_module.POSITION, scene_module.SCALE
CLIFF = 101
OTHER = 102
ROAD = 103


def record(name, properties, parent=None):
    tags = b"RDOK0000" if parent is not None else b"IDOK0000"
    types = {4: "I", 8: "f"}
    declarations = b"".join(struct.pack("<III", encoding, len(values), key)
                            for key, encoding, values in properties)
    payload = b"".join(struct.pack(f"<{len(values)}{types[encoding]}", *values)
                       for _, encoding, values in properties)
    header_size = 28 if parent is not None else 24
    result = tags + struct.pack("<IIII", header_size + len(declarations) + len(payload),
                                name, 0, parent if parent is not None else len(properties))
    if parent is not None:
        result += struct.pack("<I", len(properties))
    return result + declarations + payload


def database(*records):
    return b"_DOK0000" + struct.pack("<5I", 28, 10, len(records), 0, 28 + sum(map(len, records))) + b"".join(records)


def header(resource, payload_length):
    data = bytearray(48)
    data[:4] = b"IDRK"
    struct.pack_into("<Q", data, 0x18, payload_length)
    struct.pack_into("<III", data, 0x24, resource, 0xA001, 0x20000)
    return data


def fixture_archive(folder):
    index = folder / "KIDSSystemResource.rdb"
    payloads = {
        PLANT: database(record(1, ((name_hash("NumCells"), 4, (1, 2)),
                                   (name_hash("FieldSize"), 8, (100, 2000)),
                                   (name_hash("FieldOffset"), 8, (950, 1250)),
                                   (name_hash("DensityMap"), 8, (.5, .875))))),
        ROCK: database(record(1, ((POSITION, 8, (1000, 0, 1750)),), CLIFF),
                       record(2, ((POSITION, 8, (1000, 0, 2750)),), CLIFF),
                       record(3, ((POSITION, 8, (1000, 0, 1750)),), OTHER)),
        DECAL: database(record(1, ((POSITION, 8, (1000, 0, 1750)),), ROAD),
                        record(2, ((POSITION, 8, (1000, 0, 2750)),), ROAD),
                        record(3, ((POSITION, 8, (1000, 0, 1750)),
                                   (SCALE, 8, (1200, 40, 40))), ROAD)),
        TEMPLATE: database(record(ROAD, ((SCALE, 8, (40, 40, 40)),))),
        ESCAPE: b"an unrelated resource left byte-for-byte intact",
    }
    index_bytes = bytearray(32)
    index_bytes[:8] = b"_DRK0000"
    struct.pack_into("<I", index_bytes, 8, len(index_bytes))
    struct.pack_into("<I", index_bytes, 0x10, len(payloads))
    bin_data = bytearray()
    for resource, payload in payloads.items():
        block = scene_module.compress_rdb_block(header(resource, len(payload)), payload)
        address = f"{len(bin_data):x}@{len(block):x}\0".encode()
        bin_data.extend(block)
        entry = header(resource, len(payload))
        struct.pack_into("<Q", entry, 8, len(entry) + len(address))
        struct.pack_into("<I", entry, 0x10, len(address))
        index_bytes.extend(bytes((-len(index_bytes)) % 4))
        index_bytes.extend(entry + address)
    index.write_bytes(index_bytes)
    source = index.with_name(index.name + ".bin")
    source.write_bytes(bin_data)
    entries = {item[1]: item for item in scene_module.entries(index)}
    scene = SimpleNamespace(resources={key: (index, item) for key, item in entries.items()},
                            templates={0x03d03eb5: {CLIFF: SimpleNamespace(name="obj-cliff-fixture"),
                                                   OTHER: SimpleNamespace(name="obj-facility-fixture")}},
                            read=lambda key: scene_module.extract(index, entries[key]))
    return scene, index, source, payloads


class SceneContracts(unittest.TestCase):
    def setUp(self):
        self.assertTrue(FIXTURES.is_dir())
        self.assertFalse(any(p.is_junction() or p.is_symlink() for p in (FIXTURES, *FIXTURES.parents)))
        fixture = Path(self.enterContext(tempfile.TemporaryDirectory(prefix="f07-scene-", dir=FIXTURES)))
        self.scene, self.source, self.source_bin, self.payloads = fixture_archive(fixture)
        self.output = fixture / "export"

    def change_and_check(self, enabled, expected_keys):
        before_table = self.source.read_bytes()
        before_bin = self.source_bin.read_bytes()
        paths, stats = scene_module.cleanup_scene(self.scene, self.output, {TILE: 13}, GRID, SHIFT, enabled)
        self.assertEqual(stats, {f"{key:08x}": 1 for key in expected_keys})
        self.assertEqual(self.source.read_bytes(), before_table)
        self.assertEqual(self.source_bin.read_bytes(), before_bin)
        if not expected_keys:
            self.assertEqual(paths, [])
            self.assertFalse(self.output.exists())
            return
        after = self.output / "0002" / self.source.name
        after_bin = after.with_name(after.name + ".bin")
        self.assertCountEqual(paths, [after, after_bin])
        self.assertEqual(after_bin.read_bytes()[:len(before_bin)], before_bin)
        old = {item[1]: item for item in scene_module.entries(self.source)}
        new = {item[1]: item for item in scene_module.entries(after)}
        self.assertEqual(old.keys(), new.keys())
        for key, item in new.items():
            content = scene_module.extract(after, item)
            if key not in expected_keys:
                self.assertEqual(item, old[key])
                self.assertEqual(content, self.payloads[key])
            else:
                offset = int(item[5].split("@")[0], 16)
                self.assertGreaterEqual(offset, len(before_bin))
                self.assertEqual(offset % 16, 0)
                scene_module.validate_block(after_bin, item[5], len(content))
                if key == PLANT:
                    self.assertEqual(list(objects(content))[0].numeric_fields()[name_hash("DensityMap")], (0, .875))
                else:
                    remaining = list(objects(content))
                    self.assertEqual([row.name for row in remaining], [2, 3])
                    source = list(objects(self.payloads[key]))
                    self.assertEqual([(r.name, r.parent, r.properties, bytes(r.values)) for r in remaining],
                                     [(r.name, r.parent, r.properties, bytes(r.values)) for r in source[1:]])

    def test_disabled_has_no_output(self):
        self.change_and_check(dict(plants=False, rocks=False, decals=False), set())

    def test_plant_switch_changes_only_density_map(self):
        self.change_and_check(dict(plants=True, rocks=False, decals=False), {PLANT})

    def test_rock_switch_preserves_neighbor_and_non_rock_models(self):
        self.change_and_check(dict(plants=False, rocks=True, decals=False), {ROCK})

    def test_road_switch_preserves_neighbor_and_boundary_spanning_decals(self):
        self.change_and_check(dict(plants=False, rocks=False, decals=True), {DECAL})

    def test_all_switches_share_archive_and_preserve_unrelated_entries(self):
        self.change_and_check(dict(plants=True, rocks=True, decals=True), {PLANT, ROCK, DECAL})


def read_only_real_scene():
    game = Path("D:/Entertainment/314曲海V2.7")
    field = game / "0002/FieldEditor4.rdb"
    scene = FieldScene(field, list(scene_module.entries(field)), game / "0002")
    for key in (PLANT, ROCK, DECAL):
        index, item = scene.resources[key]
        assert index.name == "KIDSSystemResource.rdb"
        raw = scene.read(key)
        assert len(raw) == item[4] and len(list(objects(raw))) > 0
    plant = scene.read(PLANT)
    plant_record = next(row for row in objects(plant)
                        if any(field == name_hash("DensityMap") for _, _, field in row.properties))
    fields = plant_record.numeric_fields({name_hash(k) for k in ("NumCells", "FieldSize", "FieldOffset", "DensityMap")})
    cols, rows = fields[name_hash("NumCells")]
    width, height = fields[name_hash("FieldSize")]
    start_x, start_z = fields[name_hash("FieldOffset")]
    densities = np.asarray(fields[name_hash("DensityMap")]).reshape(rows, cols)
    ys, xs = np.nonzero(densities)
    cell_x, cell_y = scene_module.field_cells((start_x + (xs+.5)*width/cols)/100,
                                               (start_z + (ys+.5)*height/rows)/100,
                                               editor.FIELD_GRID, SHIFT)
    viable = np.nonzero((cell_x > 4) & (cell_x < 215) & (cell_y > 4) & (cell_y < 215))[0]
    assert len(viable), "No real populated density candidate"
    vi = viable[len(viable)//2]
    plant_point = (int(cell_x[vi]), int(cell_y[vi]))

    def mapped(position):
        x, _, z = position
        cell = scene_module.field_cells(x/100, z/100, editor.FIELD_GRID, SHIFT)
        return tuple(map(int, cell))

    def usable(point):
        return all(4 < axis < 215 for axis in point)

    rock_templates = scene.templates[0x03d03eb5]
    rock_candidates = [mapped(scene_module.numeric(row, POSITION)[POSITION])
                       for row in objects(scene.read(ROCK))
                       if rock_templates[row.parent].name.startswith(("obj-cliff", "obj-mt"))]
    rock_point = next(point for point in rock_candidates if usable(point))
    decal_templates = {row.name: scene_module.numeric(row, POSITION, SCALE)
                       for row in objects(scene.read(TEMPLATE))}
    decal_point = None
    for row in objects(scene.read(DECAL)):
        values = decal_templates[row.parent] | scene_module.numeric(row, POSITION, SCALE)
        point = mapped(values[POSITION])
        if usable(point) and np.linalg.norm(values[SCALE]) < 1400:
            decal_point = point
            break
    assert decal_point is not None, "No real in-bounds decal with a compact footprint"
    points = [plant_point, rock_point, decal_point]
    changes = {(x, y): 13 for cx, cy in points for y in range(cy-2, cy+3) for x in range(cx-2, cx+3)}
    captured = {}

    class MemoryWriter:
        def __init__(self, index, output):
            assert index.parent == game / "0002"
        def append(self, item, payload):
            captured[item[1]] = payload
        def finish(self):
            return []

    with patch.object(scene_module, "ArchiveWriter", MemoryWriter):
        paths, stats = scene_module.cleanup_scene(
            scene, FIXTURES, changes, editor.FIELD_GRID, SHIFT, dict(plants=True, rocks=True, decals=True))
    assert not paths
    assert all(stats[f"{key:08x}"] > 0 for key in (PLANT, ROCK, DECAL)), stats
    after = next(row for row in objects(captured[PLANT])
                 if any(field == name_hash("DensityMap") for _, _, field in row.properties))
    modified = after.numeric_fields({name_hash("DensityMap")})[name_hash("DensityMap")]
    removed = np.asarray(modified).reshape(rows, cols)
    changed = removed != densities
    assert np.count_nonzero(changed) == stats[f"{PLANT:08x}"]
    assert np.all(removed[changed] == 0) and np.any(removed[~changed] != 0)
    for key in (ROCK, DECAL):
        original = list(objects(scene.read(key)))
        filtered = list(objects(captured[key]))
        assert len(original) - len(filtered) == stats[f"{key:08x}"]
        assert len(filtered) > 0
        identify = lambda obj: (obj.name, obj.parent, obj.properties, bytes(obj.values))
        expected = iter(map(identify, original))
        assert all(any(record == identify(obj) for record in expected) for obj in filtered)
    print(f"Real 2.7 read-only map points {points}, in-memory stats {stats}; no files written")


if __name__ == "__main__":
    if sys.argv[1:] == ["--read-only-quhai27"]:
        read_only_real_scene()
    else:
        unittest.main()


