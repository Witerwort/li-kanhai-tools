"""Offline selection and fail-closed checks for the incremental runner."""
import contextlib
import importlib.util
import io
import re
import tempfile
from unittest.mock import patch
from pathlib import Path
import subprocess
import sys
import unittest

spec = importlib.util.spec_from_file_location("kanhai_incremental", Path(__file__).with_name("incremental.py"))
runner = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = runner
spec.loader.exec_module(runner)
passed, plan = runner.passed, runner.plan

ROOT = Path(__file__).resolve().parents[1]
ROSTER = "src/Modules/Roster/RosterCommands.cs"
RECORD = "src/Modules/Records/RecordPages.cs"
BILI = "src/Modules/Bili/BiliDecisions.cs"


class IncrementalTests(unittest.TestCase):
    def test_document(self):
        self.assertEqual(plan(["docs/features.md"]), ["Roadmap"])

    def test_single_and_module(self):
        self.assertEqual(plan([ROSTER]), ["DesktopContracts"])
        self.assertEqual(plan([ROSTER], module=True), ["DesktopContracts", "ModuleContracts"])

    def test_mixed_deduplicated_on_windows(self):
        self.assertEqual(plan([RECORD, BILI.replace("/", "\\"), RECORD]),
                         ["DesktopContracts", "NativeBili", "NativeRecordInteractive"])

    def test_no_silent_skip(self):
        for paths in ([], [""], ["unknown.cs"], [ROSTER, "unknown.cs"], ["../outside.cs"]):
            with self.subTest(paths=paths), self.assertRaises(ValueError):
                plan(paths)

    def test_linked_source_requires_review(self):
        with self.assertRaises(ValueError):
            plan(["src/Native/Records/Interaction/RecordTableModel.cs"])

    def test_ui_fixture(self):
        self.assertEqual(plan(["tests/NativeUiLayout/PolicyEditorCases.cs"]), ["NativeUiLayout"])

    def test_model_connections_paths(self):
        contracts = "src/Contracts/ModelConnections/ModelConnectionContracts.cs"
        presentation = "src/Presentation/ModelConnections/ModelConnectionsPage.xaml"
        self.assertEqual(plan([contracts]), ["ModelConnectionsContracts"])
        self.assertEqual(plan([presentation]), ["ModelConnectionsContracts", "NativeUiLayout"])

    def test_quhai_quiz_paths(self):
        self.assertEqual(plan(["tests/QuhaiQuizContracts/Program.cs",
                               "tests/NativeUiLayout/QuizCases.cs"]), ["NativeUiLayout", "QuhaiQuizContracts"])
        self.assertEqual(plan(["src/Modules/Bili/QuizCatalog.cs"]),
                         ["DesktopContracts", "NativeBili", "QuhaiQuizContracts"])
        self.assertEqual(plan(["src/Presentation/Bili/NativeBiliPreview.Quiz.cs"], module=True),
                         ["DesktopContracts", "ModuleContracts", "NativeBili", "NativeUiLayout", "QuhaiQuizContracts"])
        self.assertTrue(runner.single_case_passed(0, "PASS B-E2E-01-quhai-quiz verified", 1, "quhai-quiz"))
        self.assertFalse(runner.single_case_passed(0, "PASS B-E2E-01-model-connections", 1, "quhai-quiz"))

    def test_unmapped_cli(self):
        result = subprocess.run([sys.executable, "-B", "scripts/incremental.py", "--plan",
                                 ROSTER, "unknown.cs"], cwd=ROOT, capture_output=True)
        self.assertEqual(result.returncode, 2, result.stderr)

    def test_exit_status_and_real_assertions(self):
        self.assertTrue(passed(0, "PASS 735 desktop contracts"))
        self.assertTrue(passed(0, "PASS: validated selection"))
        self.assertFalse(passed(1, "PASS 735 desktop contracts"))
        for output in ("", "BUILD OK", "PASS", "no PASS here", "PASS 0 assertions"):
            with self.subTest(output=output):
                self.assertFalse(passed(0, output))

    def test_stage_entry_retained(self):
        original = (ROOT / "scripts/Test-Modules.ps1").read_text(encoding="utf-8-sig")
        for marker in ("$Offline", "$IncludeUI", "NativeUiLayout", "CapacityUi", "Test-Architecture.ps1"):
            self.assertIn(marker, original)




class QuietUiTests(unittest.TestCase):
    def simulate(self, checks, group=None, number=None, output=""):
        commands = []

        def fake(cmd, stdout, **kwargs):
            commands.append(cmd)
            if cmd[1] != "build":
                stdout.write(output.encode())
            return subprocess.CompletedProcess(cmd, 0)

        with tempfile.TemporaryDirectory() as directory, \
                patch.object(runner.tempfile, "mkdtemp", return_value=directory), \
                patch.object(runner.subprocess, "run", side_effect=fake), \
                contextlib.redirect_stdout(io.StringIO()) as summary:
            code = runner.run(checks, group, number)
        return code, commands, summary.getvalue()

    def test_default_never_launches_windows(self):
        projects = list(runner.WINDOW_PROJECTS)
        self.assertTrue({"NativeUiLayout", "RosterUi", "CapacityUi", "Updater"} <= set(projects))
        code, calls, summary = self.simulate(projects)
        self.assertEqual(code, 3)
        self.assertEqual([cmd[1] for cmd in calls], ["build"] * len(projects))
        self.assertEqual(summary.count("PENDING UI"), len(projects))

    def test_mixed_only_runs_console(self):
        code, calls, summary = self.simulate(["DesktopContracts", "NativeUiLayout"],
                                             output="PASS 763 desktop contracts")
        self.assertEqual(code, 0)
        self.assertEqual([Path(c[1]).name for c in calls if c[1] != "build"], ["DesktopContracts.dll"])
        self.assertIn("PENDING UI NativeUiLayout", summary)

    def test_reject_partial_and_invalid_cli_without_dispatch(self):
        for flags in ("--case 1", "--ui effects", "--ui effects --case 0", "--ui effects --case -1",
                      "--ui effects --case 8", "--ui effects --case xxx", "--ui missing --case 1"):
            argv = ["incremental.py", "tests/NativeUiLayout/Program.cs", *flags.split()]
            with self.subTest(flags=flags), patch.object(sys, "argv", argv), patch.object(runner, "run") as run, \
                    contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit) as result:
                runner.main()
            self.assertEqual(result.exception.code, 2)
            run.assert_not_called()

    def test_one_explicit_case_and_no_other_groups(self):
        code, calls, _ = self.simulate(["NativeUiLayout", "RosterUi"], "live-decisions", 16,
                                       "PASS isolated WPF startup\nPASS B-E2E-L16-record-id")
        self.assertEqual(code, 0)
        launched = [cmd for cmd in calls if cmd[1] != "build"]
        self.assertEqual(len(launched), 1)
        self.assertEqual(launched[0][2], "--live-decisions")
        self.assertEqual(launched[0][-2:], ["--case", "16"])

    def test_wrong_extra_and_missing_results(self):
        good = "PASS B-E2E-R01-empty"
        self.assertTrue(runner.single_case_passed(0, good, 1, "record-read"))
        self.assertTrue(runner.single_case_passed(0, "PASS B-E2E-01: OK", 1, "effects"))
        for output in ("PASS isolated WPF startup", good + "\n" + good, "PASS B-E2E-R02-other",
                       "PASS B-E2E-L01-wrong", "PASS B-E2E-R010", "FAIL fixture\n" + good):
            self.assertFalse(runner.single_case_passed(0, output, 1, "record-read"))
        self.assertFalse(runner.single_case_passed(1, good, 1, "record-read"))

    def test_group_limits_agree_with_real_case_arrays(self):
        root = ROOT / "tests/NativeUiLayout"
        program = (root / "Program.cs").read_text(encoding="utf-8-sig")
        groups = re.findall(r'if \(args is \["--([\w-]+)", var \w+\]\)\s*\{[^{}]*?'
                            r'(\w+Cases)\.(Run\w*)\(\w+, selectedCase\);', program)
        self.assertEqual(len(groups), 18)
        # Single-case routes require case 1 and use no case array.
        singles = {"alliance-play": ("AlliancePlayCase", "Run"), "alliance-advanced": ("AlliancePlayCase", "Advanced"),
                   "model-connections": ("ModelConnectionCases", "Run"), "quhai-quiz": ("QuizCases", "Run"),
                   "bili-open-live": ("OpenLiveCases", "Run")}
        for group, (cls, method) in singles.items():
            entry = (root / (cls + ".cs")).read_text(encoding="utf-8-sig")
            branch = re.findall(r'if \(args is \["--' + re.escape(group) +
                                r'", var (\w+)\]\)\s*\{([^{}]*)\}', program)
            self.assertEqual(len(branch), 1, group)
            folder, body = branch[0]
            self.assertRegex(body, r'^\s*if \(selectedCase != 1\) return 2;', group)
            self.assertRegex(body, rf'{cls}\.{method}\({folder}\);\s*return 0;\s*$', group)
            self.assertRegex(entry, rf'(?:public|internal) static void {method}\(string \w+\)', group)
            self.assertEqual(runner.UI[group], 1, group)
        legion = re.findall(r'if \(args is \["--legion-settings", _\] && selectedCase == 1\)\s*\{([^{}]*)\}', program)
        self.assertEqual(len(legion), 1)
        self.assertRegex(legion[0], r'LegionSettingsCase\.Run\(\);\s*return 0;\s*$')
        self.assertEqual(runner.UI["legion-settings"], 1)
        self.assertEqual({group for group, _, _ in groups} | set(singles) | {"legion-settings"}, set(runner.UI))
        for group, cls, method in groups:
            file = {"RunOutputs": "OutputCases", "RunDraft": "TacticDraftCases",
                    "RunSave": "TacticSaveCases"}.get(method, cls)
            text = (root / (file + ".cs")).read_text(encoding="utf-8-sig")
            names = re.search(r'string\[\] (?:names|cases)\s*=\s*\[([^\]]+)\]', text, re.S)
            self.assertIsNotNone(names, group)
            self.assertEqual(names[1].count('"') // 2, runner.UI[group], group)
            self.assertEqual(text.count("CaseSelection.Numbers("), 1, group)

if __name__ == "__main__":
    unittest.main()

