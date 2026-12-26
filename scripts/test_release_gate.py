"""Isolated TC-010 gate checks. Test files are never candidates or release evidence."""
import hashlib
import json
import msvcrt
from pathlib import Path
import shutil
import sqlite3
import tempfile
import unittest
from unittest.mock import patch
import zipfile
import xml.etree.ElementTree as ET
from contextlib import closing

import release_gate as gate


class DeliveryTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()

    def test_version_and_shell(self):
        src = Path(__file__).resolve().parents[1] / "src"
        project = ET.parse(src / "LiKanhaiTools.csproj")
        for field in ("Version", "InformationalVersion", "FileVersion", "AssemblyVersion"):
            expected = "2.0.4.0" if field in ("FileVersion", "AssemblyVersion") else "2.0.4"
            with self.subTest(field=field):
                self.assertEqual(project.findtext("PropertyGroup/" + field), expected)
        shell = ET.parse(src / "Presentation/Shell/MainWindow.xaml")
        values = [value for el in shell.iter() for value in el.attrib.values()]
        self.assertEqual(sum("x:Static" in val and "MainWindow.ToolVersion" in val for val in values), 1)
        self.assertFalse(any("v1.2.7" in val for val in values))
        self.assertTrue(any("三国志 14 · v{0}" in val and "MainWindow.ToolVersion" in val for val in values))
        updater = (src / "Infrastructure/Updates/UpdateService.cs").read_text(encoding="utf-8-sig")
        branches = updater.split("#if LEGACY_UPDATER", 1)[1].split("#endif", 1)[0].split("#else")
        self.assertEqual(len(branches), 2)
        self.assertIn("CurrentRevision = 0;", branches[0])
        self.assertIn("CurrentRevision = 202612260907;", branches[1])

    def test_legacy(self):
        config = {"user": {"future": [True, 1, None, "keep"]}, "schema": 1}
        for suffix in ("before", "after"):
            (self.root / f"config.{suffix}.json").write_text(json.dumps(config), encoding="utf8")
        old = self.root / "records.before.sqlite"
        new = self.root / "records.after.sqlite"
        with closing(sqlite3.connect(old)) as db:
            db.executescript("CREATE TABLE records(id INTEGER PRIMARY KEY, txt TEXT); INSERT INTO records VALUES(1, 'first');")
        shutil.copyfile(old, new)
        with closing(sqlite3.connect(new)) as db:
            db.execute("BEGIN")
            db.execute("DELETE FROM records")
            db.rollback()
        self.assertEqual(gate.legacy(self.root), [])
        after = self.root / "config.after.json"
        after.write_text('{"schema": 2}', encoding="utf8")
        self.assertTrue(gate.legacy(self.root))
        after.write_text(json.dumps(config), encoding="utf8")
        with closing(sqlite3.connect(new)) as db:
            db.execute("UPDATE records SET txt='changed'")
            db.commit()
        self.assertTrue(gate.legacy(self.root), "same row count must not conceal changed values")

    def test_rollback(self):
        for name in ("before", "after"):
            directory = self.root / name
            directory.mkdir()
            (directory / "sample.exe").write_bytes(b"old synthetic executable")
            (directory / "settings.json").write_bytes(b'{"v":1}')
        self.assertEqual(gate.rollback(self.root), [])
        restored = self.root / "after/settings.json"
        with restored.open("r+b") as held:
            msvcrt.locking(held.fileno(), msvcrt.LK_NBLCK, 1)
            try:
                self.assertTrue(gate.rollback(self.root))
            finally:
                msvcrt.locking(held.fileno(), msvcrt.LK_UNLCK, 1)
        self.assertEqual(gate.rollback(self.root), [])
        restored.write_bytes(b'{"v":2}')
        self.assertTrue(gate.rollback(self.root))
        restored.unlink()
        self.assertTrue(gate.rollback(self.root))
        shutil.copyfile(self.root / "before/settings.json", restored)
        (self.root / "after/extra").touch()
        self.assertTrue(gate.rollback(self.root))

    def test_archive(self):
        archive = self.root / "candidate.zip"
        version = "2.0.4"
        required = ["🌰看海工具.exe", "gate-assets/", "version-dll-assets/version.dll"]

        def build(files, proposed=version):
            header = dict(version=proposed, layout="native", revision=1, requiredFiles=required)
            with zipfile.ZipFile(archive, "w") as target:
                target.writestr("package-manifest.json", json.dumps(header))
                for name in files:
                    target.writestr(name, b"fixture")
            return hashlib.sha256(archive.read_bytes()).hexdigest()

        files = [required[0], "gate-assets/item", required[-1]]
        self.assertEqual(gate.package(archive, version, build(files)), [])
        self.assertTrue(gate.package(archive, version, build(files), strict=True))
        self.assertTrue(gate.package(archive, version, "0" * 64))
        self.assertTrue(gate.package(archive, version, build(files, "1.1.0")))
        self.assertTrue(gate.package(archive, version, build(files, "1.2.7")))
        for invalid in (files[1:], files[::2], files[:-1], [*files, "../bad"], [*files, "features/records/data/real.db"]):
            self.assertTrue(gate.package(archive, version, build(invalid)), invalid)
        archive.write_bytes(b"not a zip")
        self.assertTrue(gate.package(archive, version, hashlib.sha256(archive.read_bytes()).hexdigest()))

    def test_no_drills(self):
        self.assertEqual(len(gate.drills(self.root, "a" * 64)), 3)

    def test_strict_archive(self):
        archive = self.root / "strict.zip"
        speed = "version-dll-assets/speed-battle.dll"
        version = "2.0.4"
        required = {"🌰看海工具.exe", "gate-assets/", "version-dll-assets/version.dll", speed, *gate.RESOURCES}

        def check(files, entries, prefix="栗子看海工具/", mixed=False):
            content = b"isolated test bytes"
            digest = hashlib.sha256(content).hexdigest()
            header = dict(version=version, layout="native", revision=1, requiredFiles=sorted(entries),
                          packageFiles=[dict(path=name, size=len(content), sha256=digest) for name in sorted(files)])
            with zipfile.ZipFile(archive, "w") as target:
                target.writestr(prefix + "package-manifest.json", json.dumps(header))
                for name in sorted(files):
                    target.writestr(prefix + name, content)
                if mixed:
                    target.writestr("outside.dll", content)
            return gate.package(archive, version, hashlib.sha256(archive.read_bytes()).hexdigest(), strict=True)

        files = (required - {"gate-assets/"}) | {"gate-assets/item", "覆盖更新.ps1"}
        self.assertEqual(check(files, required), [])
        self.assertTrue(check(files, required, prefix=""))
        self.assertTrue(check(files, required, prefix="other/"))
        self.assertTrue(check(files, required, mixed=True))
        self.assertTrue(check(files - {"覆盖更新.ps1"}, required))
        self.assertTrue(check(files | {"symbols.PDB"}, required))
        self.assertTrue(check(files - {speed}, required - {speed}))
        self.assertTrue(check(files | {"kanhai-layout.json"}, required))

    def test_quality_limits(self):
        source = self.root / "Sample.cs"
        source.write_text("class Sample {}", encoding="utf8")
        with patch.object(gate, "ROOT", self.root), patch("behavior_coverage.owners", return_value=[source]), \
                patch("source_quality.analyze") as analyze:
            for key, value, error in [
                ("lines", 600, ""), ("lines", 601, "file length"),
                ("length", 76, "method limits"), ("complexity", 16, "method limits"),
                ("nesting", 5, "method limits"), ("duplicates", 3, "quality findings"),
            ]:
                with self.subTest(key=key, value=value):
                    method = dict(name="F", line=1, length=75, complexity=15, nesting=4)
                    file = dict(lines=600, methods=[method])
                    info = dict(files={"Sample.cs": file}, duplicates=2.999, repeated=[], violations=[])
                    target = info if key == "duplicates" else file if key == "lines" else method
                    target[key] = value
                    analyze.reset_mock()
                    analyze.return_value = info
                    result = gate.quality_check(info)
                    if error:
                        self.assertIn(error, str(result))
                        analyze.assert_not_called()
                    else:
                        self.assertEqual(result, [])
                        analyze.assert_called_once_with({"Sample.cs": "class Sample {}"})

    def test_incomplete_metrics(self):
        self.assertTrue(gate.quality_check(dict(violations=[], files={"only.cs": {"methods": []}}, duplicates=0)))
        self.assertTrue(gate.coverage_check(dict(violations=[], mappings=[], results=[],
                            coverage=dict(original=1, violations=[], lines=dict(Domain=100, Application=100, overall=100))),
                            "a" * 64))

    def test_linked_manifests(self):
        archive = self.root / "manifests.zip"
        inner = dict(version="2.0.4", revision=17, layout="native", requiredFiles=["host.exe"], bridgeCompatFiles=[])
        with zipfile.ZipFile(archive, "w") as data:
            data.writestr("栗子看海工具/package-manifest.json", json.dumps(inner))
        digest = hashlib.sha256(archive.read_bytes()).hexdigest()
        outer = dict(inner, bridgeCompatFiles=None, size=archive.stat().st_size, sha256=digest.upper())

        def compare(fields):
            (self.root / "manifest.json").write_text(json.dumps(fields), encoding="utf8")
            return gate.release_manifest(archive, "2.0.4", digest)

        self.assertEqual(compare(outer), [])
        self.assertTrue(compare({**outer, "version": "1.2.7"}))
        for key, value in dict(size=0, sha256="0" * 64, revision=18, requiredFiles=[],
                               version="1.1.0", layout="bridge", bridgeCompatFiles=["extra"]).items():
            self.assertTrue(compare({**outer, key: value}), key)

    def test_missing_or_offline_evidence(self):
        rev = "a" * 64
        digest = "b" * 64
        self.assertTrue(gate.stage(self.root, "window", rev, digest))
        log = self.root / "offline.txt"
        log.write_bytes(b"offline only")
        data = dict(revision=rev, stage="window", status="PASS", review="PASS", violations=[],
                    assertions=1, skipped=0, mode="offline", package=digest,
                    files={log.name: hashlib.sha256(log.read_bytes()).hexdigest()})
        (self.root / "window.json").write_text(json.dumps(data), encoding="utf8")
        self.assertTrue(gate.stage(self.root, "window", rev, digest))


if __name__ == "__main__":
    unittest.main()
