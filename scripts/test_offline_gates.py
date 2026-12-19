"""Probe dispatch and rejection only. No ACL edits, real history, or UI."""
import contextlib
import io
import sqlite3
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

import offline_gates as gates


class GateTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.root = Path(work.name).resolve()
        self.base = self.root / "fixtures"
        self.base.mkdir()
        self.original = self.root / "original"
        self.original.write_bytes(b"control")
        self.name = "region-permission-" + "a" * 32
        self.copy = self.base / self.name / "deny-new-files/fixdataex.s14"
        self.copy.parent.mkdir(parents=True)
        self.copy.write_bytes(self.original.read_bytes())
        self.enterContext(patch.multiple(gates, WORKSPACE=self.root, FIXTURES=self.base,
                                        CHECKS=self.root, OLD=self.root / "missing",
                                        ORIGINAL=self.original))
        self.enterContext(contextlib.redirect_stdout(io.StringIO()))

    def call(self, *args):
        with patch.object(sys, "argv", ["offline_gates.py", *args]):
            return gates.main()

    def test_no_fixture_or_escaped_path_never_starts(self):
        with patch.object(gates.subprocess, "run") as launch:
            self.assertEqual(self.call("region", "--run"), 3)
            self.assertEqual(self.call("records", "--run"), 3)
            with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit) as bad:
                self.call("region", "--fixture", "../outside", "--run")
            self.assertEqual(bad.exception.code, 2)
            launch.assert_not_called()

    def test_preflight_reads_acl_without_write_or_launch(self):
        with patch.object(gates, "execute") as run:
            self.assertEqual(self.call("region", "--fixture", self.name), 3)
            self.assertEqual(self.copy.read_bytes(), self.original.read_bytes())
            self.assertEqual(list(self.copy.parent.iterdir()), [self.copy])
            run.assert_not_called()

    def test_changed_region_rejected_before_acl(self):
        with patch.object(gates.subprocess, "run") as launch:
            self.copy.write_bytes(b"changed")
            self.assertEqual(self.call("region", "--fixture", self.name, "--run"), 3)
            launch.assert_not_called()

    def test_ready_does_not_execute(self):
        with patch.object(gates, "preflight", return_value=self.copy), patch.object(gates, "execute") as run:
            self.assertEqual(self.call("region", "--fixture", self.name), 0)
            run.assert_not_called()

    def test_replay_rejects_sidecar(self):
        name = "old-records-" + "b" * 32
        directory = self.base / name
        directory.mkdir()
        (directory / "src.sqlite3").touch()
        (directory / "src.sqlite3-wal").touch()
        with patch.object(gates.sqlite3, "connect") as connection:
            self.assertEqual(self.call("records", "--fixture", name), 3)
            connection.assert_not_called()

    def test_no_false_pass_on_other_console_output(self):
        for marker, status in ((b"PASS ordinary control only", 0), (b"PASS region permission", 1),
                               (b"FAIL test\nPASS region permission", 0), (b"", 0)):
            with patch.object(gates, "preflight", return_value=self.copy), \
                    patch.object(gates.subprocess, "run",
                                 return_value=subprocess.CompletedProcess([], status, stdout=marker)):
                self.assertNotEqual(gates.execute("region", self.name, self.copy), 0)

    def synthetic(self, size=2):
        folder = self.base / ("old-records-" + "b" * 32)
        folder.mkdir()
        source = folder / "src.sqlite3"
        with contextlib.closing(sqlite3.connect(source)) as db:
            db.executescript("""
                CREATE TABLE campaigns(id,name,created_at);
                CREATE TABLE battle_events(id,campaign_id,kind,observed_at,city_id,actor_id,target_id,
                                           new_force_id,evidence,source_state_event_id);
                CREATE TABLE entities(campaign_id,kind,name,entity_id);
                CREATE TABLE siege_damage_observations(campaign_id,kind);
                CREATE TABLE events(campaign_id,kind,id);
                CREATE TABLE battle_units(battle_event_id);
                CREATE TABLE battle_participants(battle_event_id);
                INSERT INTO campaigns VALUES(1,'copy','test');
            """)
            db.executemany("INSERT INTO battle_events(id,campaign_id,kind) VALUES(?,1,'capture')",
                           [(n+1,) for n in range(size)])
            db.commit()
        return source, ["records-history", "--fixture", folder.name, "--source-kind", "synthetic",
                        "--approved-sha256", gates.digest(source)]

    def test_history_identity_and_digest(self):
        source, args = self.synthetic()
        with patch.object(gates, "execute") as run:
            self.assertEqual(self.call(*args), 0)
            self.assertEqual(self.call(*args, "--reference-sha256", "0"*64), 0)
            self.assertEqual(self.call(*args, "--reference-sha256", args[-1].upper(), "--run"), 3)
            self.assertEqual(self.call(*args[:-1], "0"*64, "--run"), 3)
            self.assertEqual(self.call(*args[:3], "--run"), 3)
            Path(str(source) + "-shm").touch()
            self.assertEqual(self.call(*args, "--run"), 3)
            run.assert_not_called()

    def test_history_short_input(self):
        _, args = self.synthetic(1)
        with patch.object(gates, "execute") as run:
            self.assertEqual(self.call(*args, "--run"), 3)
            run.assert_not_called()

    def test_history_missing_table_does_not_repair_source(self):
        source, args = self.synthetic()
        with contextlib.closing(sqlite3.connect(source)) as db:
            db.execute("DROP TABLE battle_units")
            db.commit()
        args[-1] = gates.digest(source)
        with patch.object(gates, "execute") as run:
            self.assertEqual(self.call(*args, "--run"), 3)
            run.assert_not_called()
        self.assertEqual(gates.digest(source), args[-1])
        with contextlib.closing(sqlite3.connect(source.as_uri() + "?mode=ro&immutable=1", uri=True)) as db:
            self.assertIsNone(db.execute("SELECT name FROM sqlite_schema WHERE name='battle_units'").fetchone())

    def test_history_unchanged_source_required_after_success(self):
        source, args = self.synthetic()
        def changed(*_):
            source.write_bytes(b"mutated")
            return 0
        with patch.object(gates, "execute", side_effect=changed) as run:
            self.assertEqual(self.call(*args, "--run"), 3)
            run.assert_called_once()

    def test_history_invokes_only_explicit_copy(self):
        source, args = self.synthetic()
        for marker, expected in [(b"PASS records-history", 0), (b"PASS region permission", 1),
                                 (b"FAIL\nPASS records-history", 1)]:
            def simulate(command, **kwargs):
                if command[1] != "build":
                    self.assertEqual(command[-2], "--records-history")
                    copy = command[-1]
                    self.assertEqual(copy, kwargs["cwd"] / "work.sqlite3")
                    self.assertFalse(copy.samefile(source))
                    self.assertEqual(kwargs["env"]["KANHAI_HISTORY_COPY_SHA256"], gates.digest(copy))
                    self.assertEqual(gates.digest(copy), args[-1])
                    copy.write_bytes(b"modified copy")
                return subprocess.CompletedProcess(command, 0, stdout=marker)
            with patch.object(gates.subprocess, "run", side_effect=simulate) as mock:
                self.assertEqual(self.call(*args, "--run"), expected)
                self.assertEqual(mock.call_count, 2)
            self.assertEqual(gates.digest(source), args[-1])


if __name__ == "__main__":
    unittest.main()
