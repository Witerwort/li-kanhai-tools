"""F07 map profile integration, with an isolated byte fixture replacing native rendering."""

import json
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from editor_contracts import FIXTURES, editor, project_fixture
from scene_contracts import ESCAPE, fixture_archive, scene_module


MAP_FILES = (
    "0000/Map.bin", "0000/MapEx.bin", "0010_SC/fixdataex.s14",
    "0002/FieldEditor4.rdb", "0002/FieldEditor4.rdb.bin", "0002/FieldEditor4.rdb.bin14",
    "0002/FieldEditor4.rdb.bin14_0", "0010_SC/scedaex01.s14", "0010_SC/scedaex02.s14",
)

SCENE_INDEX = "0002/KIDSSystemResource.rdb"
SCENE_BIN = SCENE_INDEX + ".bin"
SCENE_BIN14 = SCENE_INDEX + ".bin14"
SCENE_FILES = (SCENE_INDEX, SCENE_BIN, SCENE_BIN14)

class ProfileContracts(unittest.TestCase):
    def setUp(self):
        self.assertTrue(FIXTURES.is_dir())
        self.assertFalse(any(p.is_junction() or p.is_symlink() for p in (FIXTURES, *FIXTURES.parents)))
        self.root = Path(self.enterContext(tempfile.TemporaryDirectory(prefix="f07-profiles-", dir=FIXTURES)))
        self.game = self.root / "synthetic-game"
        self.project = project_fixture(self.game)
        self.fixture_variant = ""
        self.original = {path: f"original {path}".encode() for path in MAP_FILES}
        self.payloads = {
            "甲图": {path: f"profile A {path}".encode() for path in MAP_FILES},
            "乙图": {path: f"profile B {path}".encode() for path in MAP_FILES},
        }
        for name, payload in self.original.items():
            path = self.game / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(payload)
            self.project.source_versions[path] = self.project.file_version(path)
        self.project.original = editor.preserve_original(self.game, self.root / "baseline")
        self.user_file = self.game / "private.s14"
        self.user_file.write_bytes(b"protected fixture")
        self.client = editor.app.test_client()
        self.enterContext(patch.object(editor, "project", self.project))
        self.enterContext(patch.object(editor, "EXPORT_ROOT", self.root / "地图导出"))
        if hasattr(editor, "PROFILE_ROOT"):
            self.enterContext(patch.object(editor, "PROFILE_ROOT", self.root / "地图方案"))
        self.enterContext(patch.object(editor, "game_running", return_value=False))
        self.enterContext(patch.object(self.project, "save", side_effect=self.generate))

    def generate(self, output, *_args, **_kwargs):
        """Stands in for native asset encoding only; profile API owns every file after export."""
        payloads = self.payloads[self.fixture_variant]
        for relative, payload in payloads.items():
            file = output / relative
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_bytes(payload)
        manifest = dict(
            source=str(self.game), target_game=str(self.game),
            output_hashes={path: editor.digest(raw) for path, raw in payloads.items()},
            source_hashes={path: editor.digest((self.game / path).read_bytes()) for path in payloads},
        )
        (output / "修改记录.json").write_text(json.dumps(manifest), encoding="utf-8")
        return dict(output=str(output), **manifest)

    def post(self, action, expected=None, **kwargs):
        response = self.client.post("/api/profile", json=dict(action=action, **kwargs))
        if expected is not None:
            self.assertEqual(response.status_code, expected, response.get_data(as_text=True))
        else:
            self.assertGreaterEqual(response.status_code, 400, response.get_data(as_text=True))
            self.assertLess(response.status_code, 500, response.get_data(as_text=True))
        return response.json

    def catalog(self):
        response = self.client.get("/api/profiles")
        self.assertEqual(response.status_code, 200, response.get_data(as_text=True))
        return response.json

    def save_profile(self, name):
        self.fixture_variant = name
        return self.post("save", expected=200, name=name, scenarios=[1, 2])

    def set_active(self, name, expected=200):
        body = dict(confirm=True, game=str(self.game))
        if name is None:
            return self.post("restore", expected=expected, **body)
        return self.post("activate", expected=expected, name=name, **body)

    def assert_files(self, expected):
        self.assertEqual({path: (self.game / path).read_bytes() for path in MAP_FILES}, expected)
        self.assertEqual(self.user_file.read_bytes(), b"protected fixture")

    def test_save_does_not_write_game_then_swap_and_restore(self):
        self.save_profile("甲图")
        self.save_profile("乙图")
        self.assert_files(self.original)
        catalog = self.catalog()
        self.assertCountEqual([p["name"] for p in catalog["profiles"]], ["甲图", "乙图"])
        self.assertIsNone(catalog["active"])
        self.post("activate", name="甲图", confirm=False, game=str(self.game))
        self.post("activate", name="甲图", confirm=True, game=str(self.root))
        self.assert_files(self.original)
        with patch.object(editor, "game_running", return_value=True):
            self.set_active("甲图", expected=None)
        self.assert_files(self.original)
        self.set_active("甲图")
        self.assert_files(self.payloads["甲图"])
        self.assertEqual(self.catalog()["active"], "甲图")
        self.set_active("乙图")
        self.assert_files(self.payloads["乙图"])
        self.assertEqual(self.catalog()["active"], "乙图")
        self.set_active(None)
        self.assert_files(self.original)
        self.assertIsNone(self.catalog()["active"])

    def test_restore_without_prior_switch_refuses_to_claim_direct_save_was_restored(self):
        self.fixture_variant = "甲图"
        result = self.client.post("/api/save-game", json=dict(confirm=True, game=str(self.game), scenarios=[1, 2]))
        self.assertEqual(result.status_code, 200, result.get_data(as_text=True))
        self.assert_files(self.payloads["甲图"])
        attempted = self.client.post("/api/profile", json=dict(action="restore", confirm=True, game=str(self.game)))
        if attempted.status_code == 200:
            self.assert_files(self.original)
        else:
            self.assertLess(attempted.status_code, 500)
            self.assertTrue(attempted.json.get("error"))
            self.assert_files(self.payloads["甲图"])

    def test_restore_rejects_legacy_untracked_map_change_without_overwriting_it(self):
        modified = dict(self.original)
        modified["0000/Map.bin"] = b"legacy editor bytes without a transaction record"
        modified["0010_SC/scedaex01.s14"] = b"untracked user scenario edit"
        for name in ("0000/Map.bin", "0010_SC/scedaex01.s14"):
            self.assertEqual((self.project.original / name).read_bytes(), self.original[name])
            current = self.game / name
            current.write_bytes(modified[name])
            self.project.source_versions[current] = self.project.file_version(current)
        marker = editor.active_path(editor.profiles_root(), self.game)
        self.assertFalse(marker.exists())

        result = self.client.post("/api/profile", json=dict(action="restore", confirm=True, game=str(self.game)))
        self.assert_files(modified)
        self.assertFalse(marker.exists(), "rejected legacy restore must not create an active marker")
        self.assertGreaterEqual(result.status_code, 400, result.get_data(as_text=True))
        self.assertLess(result.status_code, 500)
        self.assertTrue(result.json["error"])
        for name in modified:
            self.assertEqual((self.project.original / name).read_bytes(), self.original[name])

    def legacy_change(self, name, data):
        path = self.game / name
        path.write_bytes(data)
        self.project.source_versions[path] = self.project.file_version(path)

    def legacy_restore_preview(self):
        preview = self.post("restore-preview", expected=200, game=str(self.game))
        self.assertTrue(preview["revision"])
        return preview

    def test_legacy_restore_preview_confirms_core_and_only_selected_extra(self):
        core = "0000/Map.bin"
        selected = "0010_SC/scedaex01.s14"
        untouched = "0010_SC/scedaex02.s14"
        changes = {core: b"legacy map", selected: b"legacy scenario", untouched: b"independent edit"}
        for name, data in changes.items():
            self.legacy_change(name, data)

        preview = self.legacy_restore_preview()
        by_path = {row["path"]: row for row in preview["legacyChanges"]}
        self.assertCountEqual(by_path, changes)
        for name, data in changes.items():
            self.assertEqual(by_path[name]["current"].upper(), editor.digest(data))
            self.assertEqual(by_path[name]["original"].upper(), editor.digest(self.original[name]))
        self.assert_files({**self.original, **changes})

        restored = self.post("restore", expected=200, game=str(self.game), confirm=True,
                             revision=preview["revision"], restoreExtras=[selected])
        self.assertCountEqual([Path(name).as_posix() for name in restored["files"]], [core, selected])
        self.assertEqual(restored["retained"], [untouched])
        self.assertFalse(editor.active_path(editor.profiles_root(), self.game).exists())
        self.assert_files({**self.original, untouched: changes[untouched]})
        self.assertIsNone(self.catalog()["active"])
        for name in changes:
            self.assertEqual((self.project.original / name).read_bytes(), self.original[name])

    def test_legacy_restore_rejects_stale_preview_without_overwriting_any_file(self):
        core = "0000/Map.bin"
        extra = "0010_SC/scedaex01.s14"
        self.legacy_change(core, b"map when preview was built")
        self.legacy_change(extra, b"scenario when preview was built")
        preview = self.legacy_restore_preview()
        newer = b"scenario changed by another editor after preview"
        self.legacy_change(extra, newer)

        self.post("restore", game=str(self.game), confirm=True,
                  revision=preview["revision"], restoreExtras=[extra])
        self.assert_files({**self.original, core: b"map when preview was built", extra: newer})
        self.assertIsNone(self.catalog()["active"])
        refreshed = self.legacy_restore_preview()
        self.assertNotEqual(refreshed["revision"], preview["revision"])

    def test_direct_save_rejects_scenario_absent_from_original_baseline(self):
        added = "0010_SC/scedaex03.s14"
        new_scenario = self.game / added
        before = b"scenario introduced after the original snapshot"
        new_scenario.write_bytes(before)
        self.project.source_versions[new_scenario] = self.project.file_version(new_scenario)
        self.assertFalse((self.project.original / added).exists())
        self.payloads["甲图"][added] = b"edited scenario missing a baseline backup"
        self.fixture_variant = "甲图"
        marker = editor.active_path(editor.profiles_root(), self.game)
        self.assertFalse(marker.exists())

        result = self.client.post("/api/save-game", json=dict(confirm=True, game=str(self.game), scenarios=[1, 2, 3]))
        with self.subTest("HTTP rejection"):
            self.assertGreaterEqual(result.status_code, 400, result.get_data(as_text=True))
            self.assertLess(result.status_code, 500)
            self.assertTrue(result.json["error"])
            self.assertEqual(result.json["code"], "missing-baseline")
            self.assertEqual(result.json["missingBaseline"], [added])
        with self.subTest("existing game files"):
            self.assert_files(self.original)
        with self.subTest("added scenario"):
            self.assertEqual(new_scenario.read_bytes(), before)
            self.assertFalse((self.project.original / added).exists())
        with self.subTest("active marker"):
            self.assertFalse(marker.exists(), "save must not register a transaction it cannot restore")

    def test_legacy_restore_rechecks_backup_bytes_before_writing_anything(self):
        core = "0000/Map.bin"
        extra = "0010_SC/scedaex01.s14"
        changes = {core: b"legacy map", extra: b"legacy scenario"}
        for name, data in changes.items():
            self.legacy_change(name, data)
        preview = self.legacy_restore_preview()
        (self.project.original / extra).write_bytes(b"corrupted old snapshot")
        self.post("restore", game=str(self.game), confirm=True,
                  revision=preview["revision"], restoreExtras=[extra])
        self.assert_files({**self.original, **changes})
        self.assertFalse(editor.active_path(editor.profiles_root(), self.game).exists())

    def test_baseline_supplement_requires_confirmation_and_preserves_old_snapshot(self):
        added = "0010_SC/scedaex03.s14"
        source = b"untouched new scenario"
        self.legacy_change(added, source)
        baseline_file = self.project.original / added
        manifest_file = self.project.original / "原始地图.json"
        original_records = json.loads(manifest_file.read_bytes())
        request = dict(game=str(self.game), paths=[added])
        preview = self.post("baseline-preview", expected=200, **request)
        self.assertEqual(preview["missingBaseline"], [{"path": added, "current": editor.digest(source)}])
        self.assertFalse(baseline_file.exists(), "preview must not write the baseline")
        self.post("baseline-add", confirm=False, revision=preview["revision"], **request)
        self.assertFalse(baseline_file.exists())

        # Another process can create a file not yet indexed by the snapshot manifest.
        # Even explicit consent must not replace those unknown bytes.
        baseline_file.write_bytes(b"someone else's backup file")
        self.post("baseline-add", confirm=True, revision=preview["revision"], **request)
        self.assertEqual(baseline_file.read_bytes(), b"someone else's backup file")
        self.assertEqual(json.loads(manifest_file.read_bytes()), original_records)
        baseline_file.unlink()

        self.legacy_change(added, b"newer untouched scenario")
        self.post("baseline-add", confirm=True, revision=preview["revision"], **request)
        self.assertFalse(baseline_file.exists(), "stale revision cannot supplement the snapshot")
        preview = self.post("baseline-preview", expected=200, **request)
        completed = self.post("baseline-add", expected=200, confirm=True, revision=preview["revision"], **request)
        self.assertEqual(completed["files"], [added])
        self.assertIsNone(completed["active"])
        self.assertEqual(baseline_file.read_bytes(), b"newer untouched scenario")
        new_records = json.loads(manifest_file.read_bytes())
        self.assertEqual(new_records["source"], original_records["source"])
        self.assertEqual({p: h for p, h in new_records["sha256"].items() if p != added}, original_records["sha256"])
        self.assertEqual(new_records["sha256"][added].upper(), editor.digest(b"newer untouched scenario"))
        for name, raw in self.original.items():
            self.assertEqual((self.project.original / name).read_bytes(), raw)
        self.assert_files(self.original)
        self.post("baseline-preview", game=str(self.game), paths=["0000/Map.bin"])
        self.assertEqual(json.loads(manifest_file.read_bytes()), new_records)

        self.payloads["甲图"][added] = b"can now save the new scenario"
        self.fixture_variant = "甲图"
        saved = self.client.post("/api/save-game", json=dict(confirm=True, game=str(self.game), scenarios=[1, 2, 3]))
        self.assertEqual(saved.status_code, 200, saved.get_data(as_text=True))
        self.assertEqual((self.game / added).read_bytes(), self.payloads["甲图"][added])
        self.set_active(None)
        self.assert_files(self.original)
        self.assertEqual((self.game / added).read_bytes(), b"newer untouched scenario")
        self.assertEqual(json.loads(manifest_file.read_bytes()), new_records)

    def seed_scene_archive(self, snapshot_members=SCENE_FILES):
        archive_root = self.game / "0002"
        scene, index, _, original = fixture_archive(archive_root)
        (self.game / SCENE_BIN14).write_bytes(b"additional archive volume remains unchanged")
        self.project.original = editor.preserve_original(self.game, self.root / ("scene-baseline-" + str(len(snapshot_members))))
        manifest = self.project.original / "原始地图.json"
        metadata = json.loads(manifest.read_bytes())
        for name in SCENE_FILES:
            target = self.game / name
            self.project.source_versions[target] = self.project.file_version(target)
            if name not in snapshot_members:
                metadata["sha256"].pop(name)
                (self.project.original / name).unlink()
        manifest.write_text(json.dumps(metadata), encoding="utf-8")
        pristine = {name: (self.game / name).read_bytes() for name in SCENE_FILES}

        new_payload = b"current index points to this appended compressed resource"
        writer = scene_module.ArchiveWriter(index, self.root / "append")
        writer.append(scene.resources[ESCAPE][1], new_payload)
        writer.finish()
        edited = dict(pristine)
        for name in (SCENE_INDEX, SCENE_BIN):
            edited[name] = (self.root / "append" / name).read_bytes()
            self.assertNotEqual(edited[name], pristine[name])
        return pristine, edited, original[ESCAPE], new_payload

    def assert_scene_archive(self, files, resource):
        for name, data in files.items():
            self.assertEqual((self.game / name).read_bytes(), data, name)
        index = self.game / SCENE_INDEX
        entry = next(row for row in scene_module.entries(index) if row[1] == ESCAPE)
        self.assertEqual(scene_module.extract(index, entry), resource)

    def test_legacy_scene_archive_requires_atomic_selection_and_readback(self):
        pristine, edited, previous, current = self.seed_scene_archive()
        scenario = "0010_SC/scedaex02.s14"
        independent = b"independent scenario edit must be retained"
        for name, data in {**edited, scenario: independent}.items():
            self.legacy_change(name, data)
        self.assert_scene_archive(edited, current)
        review = self.legacy_restore_preview()

        # Selecting the volume without the corresponding index would discard
        # the compressed append block to which the live index still points.
        response = self.client.post("/api/profile", json=dict(action="restore", game=str(self.game),
                                    confirm=True, revision=review["revision"], restoreExtras=[SCENE_BIN]))
        with self.subTest("partial archive is refused"):
            self.assertGreaterEqual(response.status_code, 400, response.get_data(as_text=True))
            self.assertLess(response.status_code, 500)
        with self.subTest("the current index can still read its appended block"):
            index = self.game / SCENE_INDEX
            entry = next(row for row in scene_module.entries(index) if row[1] == ESCAPE)
            self.assertEqual(scene_module.extract(index, entry), current)
        with self.subTest("the family remains byte-for-byte unchanged"):
            for name, data in edited.items():
                self.assertEqual((self.game / name).read_bytes(), data, name)
        self.assertEqual((self.game / scenario).read_bytes(), independent)
        if response.status_code == 200:
            return  # The red case already proved partial mutation; do not mask its evidence with a stale preview.

        self.assertCountEqual(review["sceneArchive"], SCENE_FILES)
        self.post("restore", game=str(self.game), confirm=True,
                  revision=review["revision"], restoreExtras=[SCENE_INDEX])
        self.assert_scene_archive(edited, current)
        restored = self.post("restore", expected=200, game=str(self.game), confirm=True,
                             revision=review["revision"], restoreExtras=[SCENE_INDEX, SCENE_BIN])
        self.assertCountEqual([Path(name).as_posix() for name in restored["files"]], [SCENE_INDEX, SCENE_BIN])
        self.assert_scene_archive(pristine, previous)
        self.assertEqual((self.game / scenario).read_bytes(), independent)
        self.assertFalse(editor.active_path(editor.profiles_root(), self.game).exists())

    def test_legacy_scene_restore_rejects_missing_unchanged_volume_baseline(self):
        _, edited, _, current = self.seed_scene_archive(snapshot_members=(SCENE_INDEX, SCENE_BIN))
        for name in (SCENE_INDEX, SCENE_BIN):
            self.legacy_change(name, edited[name])
        review = self.legacy_restore_preview()
        self.post("restore", game=str(self.game), confirm=True,
                  revision=review["revision"], restoreExtras=[SCENE_INDEX, SCENE_BIN])
        self.assert_scene_archive(edited, current)
        self.assertFalse((self.project.original / SCENE_BIN14).exists())

    def test_baseline_scene_supplement_rejects_partial_group_and_mixed_versions(self):
        pristine, _, previous, _ = self.seed_scene_archive(snapshot_members=())
        request = dict(game=str(self.game))
        manifest = self.project.original / "原始地图.json"
        old = manifest.read_bytes()
        self.post("baseline-preview", **request, paths=[SCENE_BIN])
        self.assertEqual(manifest.read_bytes(), old)
        self.assert_scene_archive(pristine, previous)

        preview = self.post("baseline-preview", expected=200, **request, paths=list(SCENE_FILES))
        self.assertCountEqual([row["path"] for row in preview["missingBaseline"]], SCENE_FILES)
        saved = self.post("baseline-add", expected=200, **request, paths=list(SCENE_FILES),
                          confirm=True, revision=preview["revision"])
        self.assertCountEqual(saved["files"], SCENE_FILES)
        for name, data in pristine.items():
            self.assertEqual((self.project.original / name).read_bytes(), data)
        baseline_item = next(row for row in scene_module.entries(self.project.original / SCENE_INDEX) if row[1] == ESCAPE)
        self.assertEqual(scene_module.extract(self.project.original / SCENE_INDEX, baseline_item), previous)

        pristine, edited, _, current = self.seed_scene_archive(snapshot_members=(SCENE_INDEX, SCENE_BIN))
        self.legacy_change(SCENE_INDEX, edited[SCENE_INDEX])
        self.legacy_change(SCENE_BIN, edited[SCENE_BIN])
        manifest = self.project.original / "原始地图.json"
        original = manifest.read_bytes()
        self.post("baseline-preview", **request, paths=[SCENE_BIN14])
        self.assertEqual(manifest.read_bytes(), original)
        self.assertFalse((self.project.original / SCENE_BIN14).exists())
        self.assertEqual((self.project.original / SCENE_INDEX).read_bytes(), pristine[SCENE_INDEX])
        self.assertEqual((self.project.original / SCENE_BIN).read_bytes(), pristine[SCENE_BIN])
        self.assert_scene_archive(edited, current)

    def test_abrupt_process_loss_cannot_reopen_mixed_profile_for_editing(self):
        self.save_profile("甲图")
        self.save_profile("乙图")
        self.set_active("甲图")
        process = subprocess.run([sys.executable, "-X", "utf8", "-B", __file__, "--crash-worker", str(self.root),
                                  str(self.project.original)], timeout=15, check=False)
        self.assertEqual(process.returncode, 109, "fixture did not crash during the second replacement")
        first, second = "0000/Map.bin", "0000/MapEx.bin"
        self.assertEqual((self.game / first).read_bytes(), self.payloads["乙图"][first])
        self.assertEqual((self.game / second).read_bytes(), self.payloads["甲图"][second])
        def reopen(path, *args, **kwargs):
            self.assertEqual(path, self.game)
            return self.project
        with patch.object(editor, "Project", side_effect=reopen):
            result = self.client.post("/api/open", json=dict(game=str(self.game)))
        if result.status_code == 200:
            # A successful open must first return to a fully coherent state.
            active = self.catalog()["active"]
            expected = self.payloads[active] if active else self.original
            self.assert_files(expected)
        else:
            self.assertLess(result.status_code, 500)
            self.assertTrue(result.json.get("error"))
            self.assertTrue(any(path.is_file() for path in self.root.rglob("rollback-*")),
                            "unrecovered transaction must retain its recovery bytes")

    def test_tampered_payload_and_interrupted_activation_leave_old_profile(self):
        self.save_profile("甲图")
        self.save_profile("乙图")
        self.set_active("甲图")
        target2 = self.game / "0000/MapEx.bin"
        replace = editor.os.replace
        triggered = False

        def interrupt(source, target):
            nonlocal triggered
            if Path(target) == target2 and not triggered:
                triggered = True
                raise OSError("simulated second map file failure")
            return replace(source, target)

        with patch.object(editor.os, "replace", side_effect=interrupt):
            self.set_active("乙图", expected=None)
        self.assertTrue(triggered, "fault must interrupt a real replacement")
        self.assert_files(self.payloads["甲图"])
        self.assertEqual(self.catalog()["active"], "甲图")

        copies = [item for item in self.root.rglob("MapEx.bin") if "乙图" in item.parts]
        self.assertEqual(len(copies), 1, copies)
        copies[0].write_bytes(b"corrupt profile")
        self.set_active("乙图", expected=None)
        self.assert_files(self.payloads["甲图"])
        self.assertEqual(self.catalog()["active"], "甲图")


def crash_worker(root, original):
    assert root.parent == FIXTURES and root.name.startswith("f07-profiles-") and root.resolve() == root
    assert original.is_relative_to(root) and original.resolve() == original
    assert not any(path.is_symlink() or path.is_junction() for path in (root, *root.parents))
    game = root / "synthetic-game"
    candidate = project_fixture(game)
    candidate.original = original
    candidate.source_versions = {game / rel: candidate.file_version(game / rel) for rel in MAP_FILES}
    saved_replace = editor.os.replace
    target1 = game / "0000/Map.bin"
    target2 = game / "0000/MapEx.bin"

    def crash_after_one(source, target):
        if Path(target) == target2 and target1.read_bytes().startswith(b"profile B"):
            os._exit(109)
        return saved_replace(source, target)

    with patch.object(editor, "project", candidate), \
         patch.object(editor, "EXPORT_ROOT", root / "地图导出"), \
         patch.object(editor, "PROFILE_ROOT", root / "地图方案"), \
         patch.object(editor, "game_running", return_value=False), \
         patch.object(editor.os, "replace", side_effect=crash_after_one):
        response = editor.app.test_client().post(
            "/api/profile", json=dict(action="activate", name="乙图", game=str(game), confirm=True))
    raise AssertionError(response.get_data(as_text=True))


if __name__ == "__main__":
    if len(sys.argv) == 4 and sys.argv[1] == "--crash-worker":
        crash_worker(Path(sys.argv[2]), Path(sys.argv[3]))
    else:
        unittest.main()






