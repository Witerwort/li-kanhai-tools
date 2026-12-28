"""Pure v92 scenario table acceptance using synthetic section layouts and round-trip codec IO."""

import struct
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from editor_contracts import FIXTURES, editor
import site_layout


HEADER_LENGTH = 0x2F2
MAP_POINT = [11, 12]


def sample_scenario(district, occupied=False):
    header = bytearray(HEADER_LENGTH)
    struct.pack_into("<I", header, 0, 92)
    header[4:20] = b"SN14SCEXVER0001\0"
    title = "合成剧本".encode("utf-16le")
    header[0x1A6:0x1A6 + len(title)] = title
    body = bytearray(0x9D0FD)
    for offset, count in ((0x55C6, 501), (0x6576, 3001)):
        struct.pack_into("<I", body, offset, count)
    struct.pack_into("<HBBH", body, 0x657A + 6, 220 + 1, 1, district, 1000)
    body[0xD12 + 23 + 2] = 7
    body[0xD12 + 23 + 19] = 0
    body[0xD12 + 46 + 19] = 1
    body[0xD12 + 23 + 20:0xD12 + 23 + 23] = b"\x12\x34\x56"
    body[0x55CA + 8:0x55CA + 12] = b"\x10\x20\x30\x40"
    if occupied:
        struct.pack_into("<HBBH", body, 0x657A + 12, 15 * 220 + 16, 1, 8, 1700)
        body[0xD12 + 46 + 2] = 8
        body[0xD12 + 46 + 19] = 0
    return bytes(header) + b"PACK" + bytes(body)


def synthetic_codec(_executable, _workspace, mode, payload):
    if mode == "pack":
        return b"PACK" + bytes(payload)
    if mode != "unpack" or not payload.startswith(b"PACK"):
        raise AssertionError("Unexpected scenario codec request")
    return payload[4:]


class ScenarioContracts(unittest.TestCase):
    def setUp(self):
        self.assertTrue(FIXTURES.is_dir())
        self.assertFalse(any(path.is_junction() or path.is_symlink() for path in (FIXTURES, *FIXTURES.parents)))
        self.folder = Path(self.enterContext(tempfile.TemporaryDirectory(prefix="f07-scenarios-", dir=FIXTURES)))
        self.enterContext(patch.object(site_layout, "run_scenario_codec", side_effect=synthetic_codec))
        self.base = dict(id=1, city=1, name="起点城", kind=16, slot=1, center=[1, 1])
        self.new = dict(id=2, city=2, name="新城", kind=16, slot=2, center=MAP_POINT,
                        initial=dict(owners={"2": 0}, durability=4567))
        self.shared = bytearray(0x13DE + 220 * 220 * 3)
        struct.pack_into("<H", self.shared, 0x13DF + (MAP_POINT[1] * 220 + MAP_POINT[0]) * 3, 1)

    def write_scenario(self, scenario, district, occupied=False):
        source = self.folder / f"scedaex{scenario:02}.s14"
        raw = sample_scenario(district, occupied)
        source.write_bytes(raw)
        return source, raw

    def modify(self, source, scenario):
        return site_layout.edit_scenario_sites(Path("synthetic-codec-stub"), source, self.shared,
                                               {1: self.base}, {2: self.new}, [(2, 1)],
                                               [self.base, self.new], self.folder, scenario)

    def test_same_added_city_readbacks_differ_by_actual_scenario_owner(self):
        for scenario, district, expected_owner in ((1, 3, 7), (2, 6, 0)):
            with self.subTest(scenario=scenario):
                source, before = self.write_scenario(scenario, district)
                packed = self.modify(source, scenario)
                self.assertEqual(source.read_bytes(), before)
                self.assertEqual(packed[:HEADER_LENGTH], before[:HEADER_LENGTH])
                original = before[HEADER_LENGTH + 4:]
                binary = packed[HEADER_LENGTH + 4:]
                expected = bytearray(original)
                target = 0x657A + 12
                dynamic = 0xD12 + 46
                area = 0x55CA + 16
                expected_district = district if expected_owner else 0
                struct.pack_into("<HBBH", expected, target, MAP_POINT[1] * 220 + MAP_POINT[0],
                                 1, expected_district, 4567)
                expected[dynamic + 2] = expected_owner
                expected[dynamic + 19] = 0
                struct.pack_into("<H", expected, dynamic + 16, 4567)
                expected[dynamic + 20:dynamic + 23] = b"\x12\x34\x56"
                expected[area:area + 4] = bytes((0x10, 0x20, 0x30, expected_district))
                self.assertEqual(binary, expected)

    def test_second_scenario_may_already_occupy_the_fixed_slot(self):
        first, _ = self.write_scenario(1, 3)
        output = self.modify(first, 1)
        self.assertTrue(output.startswith(first.read_bytes()[:HEADER_LENGTH]))
        second, before = self.write_scenario(2, 6, occupied=True)
        with self.assertRaises(ValueError):
            self.modify(second, 2)
        self.assertEqual(second.read_bytes(), before)


if __name__ == "__main__":
    unittest.main()

