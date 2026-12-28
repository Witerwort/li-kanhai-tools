"""F07 contracts exercised through Flask with byte-level synthetic game tables."""

import json
import struct
import sys
import tempfile
import threading
import unittest
from pathlib import Path
from unittest.mock import patch

import numpy as np

ROOT = Path(__file__).resolve().parents[4]
CHECKS = ROOT / "outputs/dev/栗子看海工具/2.0.5/checks"
FIXTURES = CHECKS / "fixtures"
EDITOR = Path(__file__).resolve().parents[2] / "services/map-editor/map-3d-editor"
sys.path.insert(0, str(EDITOR))
import editor


def project_fixture(game):
    """Exercise production methods without loading any installed-game asset."""
    tile_count = 220 * 220
    terrain = {(8, 8): (4, 3), (9, 8): (4, 3), (15, 15): (4, 3),
               (7, 8): (16, 1), (25, 25): (17, 2), (26, 25): (17, 2),
               (30, 30): (18, 4), (40, 40): (16, 5)}
    map_data = bytearray(4 + tile_count * 16)
    shared = bytearray(editor.REGION_BASE + 500 * editor.REGION_SIZE)
    struct.pack_into("<I", map_data, 0, tile_count)
    for i in range(tile_count):
        kind, area = terrain.get((i % 220, i // 220), (1, 3))
        struct.pack_into("<IHH", map_data, 4 + i * 16, i, kind, area)
        struct.pack_into("<BH", shared, 0x13DE + 3 * i, kind, area)
    project = editor.Project.__new__(editor.Project)
    project.__dict__.update(
        source_game=game, original=game, game=game, restore_original=False,
        map=bytes(map_data), mapex=bytes(map_data), shared=bytes(shared), source_versions={},
        field_grid=None, default_field_grid=None, legacy_field_grid=None, index_path=game / "0002/FieldEditor4.rdb", items=[], g1t=b"", native_scene=None, native_ground=None,
        height=np.full((2049, 2049), 300, dtype=np.float32), height_limit=1200,
        regions=[
            dict(id=1, income=[40, 50, 60], name="甲城", city=1, kind=16, center=[7, 8], slot=1),
            dict(id=2, income=[40, 50, 60], name="乙关", city=1, kind=17, center=[25, 25], slot=1),
            dict(id=3, income=[40, 50, 60], name="丙府", city=1, kind=15, center=[8, 8]),
            dict(id=4, income=[40, 50, 60], name="丁港", city=1, kind=18, center=[30, 30]),
            dict(id=5, income=[40, 50, 60], name="戊城", city=2, kind=16, center=[40, 40], slot=2),
        ],
        city_links={1: [], 2: []}, lock=threading.RLock(), layout_only=False,
        **{key: {} for key in ("edits", "site_edits", "site_tiles", "city_edits", "link_edits")},
        **{key: [] for key in ("height_strokes", "site_history", "site_redo", "history", "redo")},
    )
    return project


class EditorContracts(unittest.TestCase):
    def setUp(self):
        self.project = project_fixture(FIXTURES / "f07-map-workbench-fixture" / "game")
        self.client = editor.app.test_client()
        self.enterContext(patch.object(editor, "project", self.project))
        self.enterContext(patch.object(editor, "EXPORT_ROOT", self.project.source_game.parent / "empty"))

    def post(self, route, expected=200, **body):
        response = self.client.post("/api/" + route, json=body)
        self.assertEqual(response.status_code, expected, response.get_data(as_text=True))
        return response.json

    def state(self):
        return self.client.get("/api/state").json

    def stroke(self, points, value, **extra):
        return self.post("paint", points=points, kind="terrain", value=value, **extra)

    def test_catalog_is_available_at_the_list_endpoint(self):
        response = self.client.get("/api/drafts")
        self.assertEqual(response.status_code, 200, response.get_data(as_text=True))
        self.assertIsInstance(response.json["drafts"], list)

    def test_linked_stroke_and_independent_site_change_share_one_history(self):
        baseline = self.state()
        self.stroke([[11, 11], [12, 11]], 13, linkedHeight=True, waterLevel=250)
        water = self.state()
        self.assertEqual({(edit["x"], edit["y"]) for edit in water["edits"]}, {(11, 11), (12, 11)})
        self.assertTrue(water["heightStrokes"] or all(edit.get("heightDelta", 0) < 0 for edit in water["edits"]))
        self.post("site", action="rename", id=1, name="新城")
        renamed = self.state()
        self.assertEqual(renamed["regions"][0]["name"], "新城")
        self.post("history", action="undo")
        self.assertEqual(self.state()["regions"], water["regions"])
        self.assertCountEqual(self.state()["edits"], water["edits"])
        self.post("history", action="undo")
        self.assertEqual(self.state()["edits"], baseline["edits"])
        self.assertEqual(self.state()["heightStrokes"], baseline["heightStrokes"])
        self.post("history", action="redo")
        self.assertCountEqual(self.state()["edits"], water["edits"])
        self.assertEqual(self.state()["heightStrokes"], water["heightStrokes"])
        self.post("history", action="redo")
        self.assertEqual(self.state()["regions"], renamed["regions"])

    def test_new_mutation_discards_redo_and_rejected_mutation_does_not(self):
        self.stroke([[11, 11]], 4)
        self.post("history", action="undo")
        self.stroke([[220, 1]], 4, expected=400)
        self.post("history", action="redo")
        self.assertEqual(self.state()["edits"][0]["terrain"], 4)
        self.post("history", action="undo")
        self.stroke([[12, 11]], 5)
        self.assertEqual(self.state()["history"]["redoCount"], 0)
        self.assertEqual([(e["x"], e["terrain"]) for e in self.state()["edits"]], [(12, 5)])

    def test_fill_connectivity_protection_and_budget(self):
        self.stroke([[8, 8]], 5, fill=True, limit=1, expected=400)
        self.assertEqual(self.state()["edits"], [])
        result = self.stroke([[8, 8]], 23, fill=True, limit=2)
        self.assertEqual({(e["x"], e["y"], e["terrain"]) for e in result["edits"]},
                         {(8, 8, 23), (9, 8, 23)})
        self.post("history", action="undo")
        self.assertEqual(self.state()["edits"], [])

    def test_flatten_and_ramp_change_actual_height_samples(self):
        self.post("height-stroke", points=[[100, 100]], radius=8, operation="flatten", amount=1, target=500)
        self.post("height-stroke", points=[[100, 130], [120, 130]], radius=8, operation="ramp",
                  amount=1, startHeight=100, endHeight=500)
        strokes = self.state()["heightStrokes"]
        height = self.project.height.copy()
        for stroke in strokes:
            editor.apply_height_stroke(height, stroke, self.project.height_limit)
        self.assertAlmostEqual(float(height[100, 100]), 500, delta=1)
        self.assertAlmostEqual(float(height[130, 100]), 100, delta=1)
        self.assertAlmostEqual(float(height[130, 110]), 300, delta=1)
        self.assertAlmostEqual(float(height[130, 120]), 500, delta=1)
        self.assertEqual(float(height[160, 160]), 300)

    def use_draft_directory(self):
        self.assertTrue(FIXTURES.is_dir())
        self.assertFalse(any(p.is_junction() or p.is_symlink() for p in (FIXTURES, *FIXTURES.parents)))
        folder = Path(self.enterContext(tempfile.TemporaryDirectory(prefix="f07-drafts-", dir=FIXTURES)))
        self.enterContext(patch.object(editor, "EXPORT_ROOT", folder))
        if hasattr(editor, "PROFILE_ROOT"):
            self.enterContext(patch.object(editor, "PROFILE_ROOT", folder / "profiles"))
        return folder

    def test_load_replaces_the_current_projects_protected_locations(self):
        self.use_draft_directory()
        point = [11, 11]
        self.stroke([point], 4)
        edit = self.state()["edits"]
        self.post("draft", action="save", name="工程甲", scenarios=[2, 9])
        self.post("reset")
        self.post("site", action="add", kind=15, city=1, name="工程乙府", point=point)
        self.assertTrue(any(row["center"] == point and row["kind"] == 15 for row in self.state()["regions"]))
        restored = self.post("draft", action="load", name="工程甲")
        self.assertEqual(restored["edits"], edit)
        self.assertEqual(restored["scenarios"], [2, 9])
        self.assertFalse(any(row["center"] == point for row in restored["regions"]))

    def test_draft_overwrite_recovery_and_legacy_v1(self):
        self.use_draft_directory()
        self.stroke([[11, 11]], 4)
        draft = Path(self.post("draft", action="save", name="甲", alignment=[3, -2], scenarios=[1, 4])["path"])
        original = draft.read_bytes()
        self.assertEqual(json.loads(original)["version"], 2)
        self.stroke([[12, 11]], 5)
        self.post("draft", expected=400, action="save", name="甲")
        self.assertEqual(draft.read_bytes(), original)
        self.post("draft", action="save", name="甲", overwrite=True)
        self.assertNotEqual(draft.read_bytes(), original)
        self.assertCountEqual(self.post("draft", action="load", name="甲")["edits"], self.state()["edits"])
        self.stroke([[13, 11]], 8)
        recovered = self.state()["edits"]
        self.post("draft", action="autosave", name="甲")
        self.post("reset")
        self.assertIsNotNone(self.client.get("/api/drafts").json["autosave"])
        self.assertCountEqual(self.post("draft", action="restore")["edits"], recovered)
        self.post("draft", action="discard")
        self.assertIsNone(self.client.get("/api/drafts").json["autosave"])

        v1 = json.loads(original)
        v1["version"] = 1
        v1.pop("name")
        v1.pop("scenarios")
        draft.write_text(json.dumps(v1), encoding="utf-8")
        legacy = self.post("draft", action="load", name="甲")
        self.assertEqual(legacy["scenarios"], [1])
        self.assertEqual(legacy["alignment"], [3, -2])
        self.assertEqual(legacy["edits"], [{"x": 11, "y": 11, "terrain": 4}])

        v1["source"]["map"] = "different"
        draft.write_text(json.dumps(v1), encoding="utf-8")
        self.post("draft", expected=400, action="load", name="甲")
        self.assertEqual(self.state()["edits"], legacy["edits"])
        draft.write_text("{", encoding="utf-8")
        self.post("draft", expected=400, action="load", name="甲")
        self.assertEqual(self.state()["edits"], legacy["edits"])

    def test_saved_projection_survives_readback_and_reset_selects_current_default(self):
        self.use_draft_directory()
        native = editor.FIELD_GRID
        self.project.field_grid = self.project.default_field_grid = native
        self.project.legacy_field_grid = None
        self.stroke([[11, 11]], 4)
        path = Path(self.post("draft", action="save", name="配准", alignment=[3, -2])["path"])
        saved = json.loads(path.read_bytes())
        self.assertEqual(saved["projection"], "native-full")
        self.assertEqual(self.post("draft", action="load", name="配准")["fieldGrid"], list(native))

        for legacy_version in (1, 2):
            with self.subTest(legacy_version=legacy_version):
                classic = {key: value for key, value in saved.items() if key != "projection"}
                classic["version"] = legacy_version
                path.write_text(json.dumps(classic), encoding="utf-8")
                state = self.post("draft", action="load", name="配准")
                self.assertIsNone(state["fieldGrid"])
                self.assertTrue(state["legacyAlignment"])
                self.assertEqual(state["alignment"], [3, -2])
                self.assertEqual(state["edits"], [{"x": 11, "y": 11, "terrain": 4}])
                current = Path(self.post("draft", action="save", name=f"另存{legacy_version}")["path"])
                self.assertEqual(json.loads(current.read_bytes())["projection"], "legacy-affine")

        path.write_text(json.dumps({**saved, "projection": "unknown-projection"}), encoding="utf-8")
        self.post("draft", expected=400, action="load", name="配准")
        self.assertTrue(self.state()["legacyAlignment"])
        self.assertEqual(self.state()["edits"], [{"x": 11, "y": 11, "terrain": 4}])
        self.post("reset")
        self.assertEqual(self.state()["fieldGrid"], list(native))
        self.assertFalse(self.state()["legacyAlignment"])
        self.assertEqual(self.state()["edits"], [])

    def test_installed_projection_requires_matching_active_map_identity(self):
        folder = self.use_draft_directory()
        self.project.source_game = folder / "game"
        self.project.index_path = self.project.source_game / "0002/FieldEditor4.rdb"
        self.project.index_path.parent.mkdir(parents=True)
        self.project.index_path.write_bytes(b"synthetic resource index")
        paths = dict.fromkeys(editor.CORE_MAP_FILES, "0" * 64)
        paths["0000/MapEx.bin"] = editor.digest(self.project.mapex)
        paths["0010_SC/fixdataex.s14"] = editor.digest(self.project.shared)
        paths["0002/FieldEditor4.rdb"] = editor.file_hash(self.project.index_path)
        marker = editor.active_path(editor.profiles_root(), self.project.source_game)
        marker.parent.mkdir(parents=True)
        metadata = dict(version=1, name="正式工程", game=str(self.project.source_game),
                        sha256=paths, projection="legacy-affine")
        marker.write_text(json.dumps(metadata), encoding="utf-8")
        self.assertEqual(self.project.applied_projection(), "legacy-affine")

        for name in ("0000/MapEx.bin", "0010_SC/fixdataex.s14", "0002/FieldEditor4.rdb"):
            with self.subTest(mismatching=name):
                marker.write_text(json.dumps({**metadata, "sha256": {**paths, name: "b" * 64}}), encoding="utf-8")
                self.assertIsNone(self.project.applied_projection())
        marker.write_text(json.dumps(metadata), encoding="utf-8")
        self.project.restore_original = True
        self.assertIsNone(self.project.applied_projection())
        self.project.restore_original = False
        metadata.pop("projection")
        marker.write_text(json.dumps(metadata), encoding="utf-8")
        self.assertIsNone(self.project.applied_projection())

    def test_design_export_contains_staged_edits_and_refuses_overwrite(self):
        folder = self.use_draft_directory()
        self.stroke([[11, 11]], 4)
        self.post("site", action="rename", id=1, name="新城")
        response = self.post("export", name="设计", design=True, shiftX=3, shiftY=-2)
        design = Path(response["output"])
        self.assertTrue(design.is_relative_to(folder))
        original = design.read_bytes()
        result = json.loads(original)
        self.assertEqual(result["edits"], self.state()["edits"])
        self.assertEqual(result["regions"][0]["name"], "新城")
        self.assertEqual(result["alignment"], [3, -2])
        self.post("export", expected=400, name="设计", design=True)
        self.assertEqual(design.read_bytes(), original)
        self.assertFalse(self.project.source_game.exists())

    def test_preview_stale_commit_and_atomic_undo(self):
        original = self.state()
        payload = dict(action="reassign", ids=[3], city=2)
        preview = self.post("layout", **payload)
        self.assertEqual(self.state()["regions"], original["regions"])
        self.assertEqual(self.state()["history"]["undoCount"], 0)
        self.stroke([[12, 12]], 4)
        self.post("layout", expected=400, **payload, revision=preview["revision"])
        self.assertEqual(self.state()["regions"], original["regions"])
        refreshed = self.post("layout", **payload)
        self.post("layout", **payload, revision=refreshed["revision"])
        self.assertEqual(next(r["city"] for r in self.state()["regions"] if r["id"] == 3), 2)
        self.assertEqual(self.state()["history"]["undoCount"], 2)
        self.post("history", action="undo")
        self.assertEqual(self.state()["regions"], original["regions"])
        self.assertEqual(self.state()["edits"], [{"x": 12, "y": 12, "terrain": 4}])

    def test_city_pair_updates_both_ends_and_overflow_rolls_back(self):
        self.post("site", action="link", city=1, other=2, enabled=True)
        links = self.state()["cityLinks"]
        self.assertEqual(links["1"], [2])
        self.assertEqual(links["2"], [1])
        self.post("history", action="undo")
        self.assertEqual(self.state()["cityLinks"], {"1": [], "2": []})
        self.project.city_links[2] = list(range(3, 14))
        before = self.state()
        self.post("site", expected=400, action="link", city=1, other=2, enabled=True)
        self.assertEqual(self.state()["cityLinks"], before["cityLinks"])
        self.assertEqual(self.state()["history"], before["history"])

    def test_history_retains_last_one_hundred_actions(self):
        for x in range(40, 141):
            self.stroke([[x, 60]], 4)
        self.assertEqual(self.state()["history"]["undoCount"], 100)
        for _ in range(100):
            self.post("history", action="undo")
        history = self.state()["history"]
        self.assertEqual((history["undoCount"], history["redoCount"]), (0, 100))
        self.assertEqual(self.state()["edits"], [{"x": 40, "y": 60, "terrain": 4}])

    def test_port_remains_inspectable_but_cannot_be_written(self):
        initial = self.state()
        self.assertTrue(any(row["name"] == "丁港" for row in initial["regions"]))
        self.post("site", expected=400, action="rename", id=4, name="新港")
        self.post("site", expected=400, action="move", id=4, point=[32, 32])
        self.post("site", expected=400, action="delete", id=4, replacement=3)
        self.stroke([[30, 30]], 4)
        final = self.state()
        self.assertEqual(final["regions"], initial["regions"])
        self.assertEqual(final["edits"], [])
        self.assertEqual(final["history"], initial["history"])

    def test_unconfirmed_save_does_not_generate_or_overwrite_game_data(self):
        with patch.object(self.project, "save", side_effect=AssertionError("unconfirmed save called exporter")):
            self.post("save-game", expected=400, confirm=False, game=str(self.project.source_game))
            self.post("save-game", expected=400, confirm=True, game=str(self.project.source_game.parent))
        self.assertFalse(self.project.source_game.exists())

    def test_existing_save_transaction_restores_first_file_after_second_fails(self):
        folder = self.use_draft_directory()
        self.project.source_game = folder / "synthetic-game"
        staging = folder / "synthetic-map"
        first, second = "0000/Map.bin", "0000/MapEx.bin"
        originals = {}
        replacements = {}
        shared_assets = ("0010_SC/fixdataex.s14", "0002/FieldEditor4.rdb", "0002/FieldEditor4.rdb.bin",
                         "0002/FieldEditor4.rdb.bin14", "0002/FieldEditor4.rdb.bin14_0")
        for relative in (first, second, *shared_assets):
            target = self.project.source_game / relative
            source = staging / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            source.parent.mkdir(parents=True, exist_ok=True)
            originals[relative] = f"original {relative}".encode()
            replacements[relative] = f"edit {relative}".encode() if relative in (first, second) else originals[relative]
            target.write_bytes(originals[relative])
            source.write_bytes(replacements[relative])
            self.project.source_versions[target] = self.project.file_version(target)
        manifest = dict(output_hashes={path: editor.digest(data) for path, data in replacements.items()})
        (staging / "修改记录.json").write_text(json.dumps(manifest), encoding="utf-8")
        replace = editor.os.replace
        target2 = self.project.source_game / second
        target1 = self.project.source_game / first

        def fail_second(source, destination):
            if Path(destination) == target2:
                self.assertEqual(target1.read_bytes(), replacements[first])
                raise OSError("fixture committed one file then failed")
            return replace(source, destination)

        with patch.object(editor.os, "replace", side_effect=fail_second):
            with self.assertRaisesRegex(OSError, "fixture committed one file then failed"):
                editor.overwrite_game_files(self.project, staging)
        for relative, raw in originals.items():
            self.assertEqual((self.project.source_game / relative).read_bytes(), raw)
        self.assertFalse(list(folder.rglob(".replace-*")))
        self.assertFalse(list(folder.rglob("write-journal.json")))
        applied = editor.overwrite_game_files(self.project, staging)
        self.assertEqual({Path(path).as_posix() for path in applied}, {first, second})
        for relative, raw in replacements.items():
            self.assertEqual((self.project.source_game / relative).read_bytes(), raw)

    def test_diagnostics_locate_enclave_and_isolated_cities(self):
        self.stroke([[26, 32]], 23, radius=1)
        self.stroke([[26, 32]], 1)
        reply = self.client.get("/api/checks")
        self.assertEqual(reply.status_code, 200, reply.get_data(as_text=True))
        result = reply.json
        isolated = [warning["region"] for warning in result["warnings"] if warning["code"] == "isolated"]
        self.assertCountEqual(isolated, [1, 5])
        self.assertTrue(any(w["code"] == "enclave" and w["region"] == 3 and w["point"] == [26, 32]
                            for w in result["warnings"]))
        self.assertGreater(result["stats"]["3"]["land"], 300)
        self.post("site", action="link", city=1, other=2, enabled=True)
        refreshed = self.client.get("/api/checks").json
        self.assertFalse(any(w["code"] == "isolated" for w in refreshed["warnings"]))

    def test_site_validation_and_gate_wall_roundtrip(self):
        self.post("site", expected=400, action="rename", id=1, name="甲城长名")
        self.post("site", expected=400, action="rename", id=1, name="甲😀乙")
        self.post("site", expected=400, action="wall", id=2, point=[7, 8], enabled=True)
        self.assertEqual(self.state()["edits"], [])
        self.post("site", action="wall", id=2, point=[26, 26], enabled=True)
        wall = self.state()["edits"]
        self.assertTrue(any(e["terrain"] == 17 and e["area"] == 2 for e in wall))
        self.post("history", action="undo")
        self.assertEqual(self.state()["edits"], [])
        self.post("history", action="redo")
        self.assertEqual(self.state()["edits"], wall)


if __name__ == "__main__":
    unittest.main()













