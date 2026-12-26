"""Exercise the real CLI, Spec Kit and incremental planner in a private project."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
WORKSPACE = ROOT.parents[1] if ROOT.parts[-2:] == ("tools", "kanhai") else ROOT
WORK = WORKSPACE / "outputs/dev/栗子看海工具/2.0.4/checks/fixtures/feature-harness-te"
RECORD = "src/Modules/Records/RecordPages.cs"
PAGE = "src/Presentation/Records/ScoreOverviewPage.cs"

# Audit the actual subprocess calls. Never execute the incremental test runner.
DRIVER = """
import os, runpy, sys
from pathlib import Path
def audit(event, args):
    if event != "subprocess.Popen":
        return
    executable, command, _, env = args
    cmd = str(command)
    if "check-prerequisites.ps1" in cmd:
        env = os.environ if env is None else env
        directory = Path(env.get("SPECIFY_FEATURE_DIRECTORY", "")).resolve()
        expected = Path("specs/features", sys.argv[2]).resolve()
        if env.get("SPECIFY_FEATURE_NO_PERSIST") not in ("1", "true") or directory != expected:
            raise RuntimeError("unsafe Spec Kit target or persistence")
        print("AUDIT spec-kit isolated", file=sys.stderr)
    elif "incremental.py" in cmd and "--plan" in cmd:
        print("AUDIT preview only", file=sys.stderr)
    else:
        raise RuntimeError("unexpected child: " + cmd)
sys.addaudithook(audit)
sys.path.insert(0, str(Path("scripts").resolve()))
runpy.run_path("scripts/feature_flow.py", run_name="__main__")
"""


def snapshot(root):
    return {p.relative_to(root): (p.read_bytes(), p.stat().st_mtime_ns)
            for p in root.rglob("*") if p.is_file()}


class FeatureFlowTests(unittest.TestCase):
    def setUp(self):
        WORK.mkdir(parents=True, exist_ok=True)
        self.assertEqual(WORK.resolve(), WORK)
        tmp = tempfile.TemporaryDirectory(dir=WORK)
        self.addCleanup(tmp.cleanup)
        self.project = Path(tmp.name)
        for name in ("scripts/feature_flow.py", "scripts/incremental.py",
                     ".specify/scripts/powershell/common.ps1",
                     ".specify/scripts/powershell/check-prerequisites.ps1"):
            dest = self.project / name
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / name, dest)
        self.old = self.project / "specs/005-mvvm"
        self.old.mkdir(parents=True)
        self.pointer = self.project / ".specify/feature.json"
        self.pointer.write_text('{"feature_directory":"specs/005-mvvm"}', encoding="utf8")
        for name in ("spec.md", "plan.md", "tasks.md"):
            (self.old / name).write_text("原有计划不得改写", encoding="utf8")
        for path in (RECORD, PAGE):
            target = self.project / path
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_text("// synthetic", encoding="utf8")
        self.slug = "query-sample"
        self.features = self.project / "specs/features"

    def cli(self, *args, ok=True):
        before = snapshot(self.project)
        env = dict(os.environ, PYTHONUTF8="1", SPECIFY_INIT_DIR=str(self.project),
                   SPECIFY_FEATURE_DIRECTORY=str(self.old), SPECIFY_FEATURE_NO_PERSIST="0")
        proc = subprocess.run([sys.executable, "-B", "-c", DRIVER, *args], env=env,
                              cwd=self.project, capture_output=True, text=True, encoding="utf8", timeout=30)
        output = proc.stdout + proc.stderr
        self.assertNotIn("Traceback", output)
        self.assertEqual(proc.returncode == 0, ok, (args, output))
        after = snapshot(self.project)
        if args[0] == "new" and ok:
            after = {p: value for p, value in after.items()
                     if not p.is_relative_to(Path("specs/features") / args[1])}
        self.assertEqual(before, after)
        return output

    def create(self, slug="query-sample", feature="F03", kind="enhance", ok=True):
        self.cli("new", slug, "--feature", feature, "--kind", kind, "--title", "按名称查找战绩", ok=ok)
        return self.features / slug

    def fill(self, root, path=RECORD):
        for name in ("spec.md", "plan.md", "tasks.md", "analysis.md"):
            file = root / name
            text = file.read_text(encoding="utf8")
            file.write_text(text.replace("【待填路径】", path).replace("【待填】", "输入名称后只显示同名记录"),
                            encoding="utf8")

    def test_draft_never_authorizes(self):
        root = self.create()
        for name in ("spec.md", "plan.md", "tasks.md", "analysis.md", "verification.md"):
            self.assertTrue((root / name).is_file())
        documents = " ".join(p.read_text(encoding="utf8") for p in root.glob("*.md"))
        for required in ("FR-F03-001", "TC-F03-001", "T001", "按名称查找战绩"):
            self.assertIn(required, documents)
        status = self.cli("status", self.slug)
        self.assertIn("待填", status)
        self.assertIn("下一步", status)
        for action in ("check", "preview"):
            self.assertNotIn("AUDIT preview", self.cli(action, self.slug, ok=False))
        self.create(ok=False)

    def test_isolated_small_change(self):
        root = self.create(kind="fix")
        self.fill(root)
        self.assertIn("AUDIT spec-kit isolated", self.cli("check", self.slug))
        preview = self.cli("preview", self.slug)
        for expected in ("AUDIT preview only", "PLAN", "DesktopContracts", "NativeRecordInteractive"):
            self.assertIn(expected, preview)

    def test_new_page(self):
        root = self.create("new-page", "F13", "module")
        self.assertIn("FR-F13-001", (root / "spec.md").read_text(encoding="utf8"))
        self.fill(root, PAGE)
        self.assertIn("AUDIT spec-kit isolated", self.cli("check", "new-page"))
        preview = self.cli("preview", "new-page")
        for expected in ("AUDIT preview only", "NativeUiLayout", "PENDING UI"):
            self.assertIn(expected, preview)

    def test_invalid_names(self):
        for slug in ("../outside", "../005-mvvm", "name/child", "wrong--name", "a" * 65, "con", "aux", "x:y"):
            with self.subTest(slug=slug):
                self.create(slug, ok=False)
        for feature in ("F00", "F3", "F100"):
            self.create(feature=feature, ok=False)
        for action in ("status", "check", "preview"):
            self.cli(action, "../005-mvvm", ok=False)

    def test_verification_roles_required(self):
        root = self.create()
        self.fill(root)
        file = root / "verification.md"
        original = file.read_text(encoding="utf8")
        for prefix in ("- CR 独立审查", "- TE 独立验收"):
            with self.subTest(prefix=prefix):
                edited = "".join(line for line in original.splitlines(True) if not line.startswith(prefix))
                self.assertNotEqual(edited, original)
                file.write_text(edited, encoding="utf8")
                self.assertNotIn("AUDIT spec-kit", self.cli("check", self.slug, ok=False))

        for line in original.splitlines():
            if not line.startswith("- "):
                continue
            key, sep, value = line.partition("：")
            self.assertTrue(sep and value.strip())
            for replacement in (key + "：  ", line + "\n" + line):
                with self.subTest(replacement=replacement):
                    file.write_text(original.replace(line, replacement), encoding="utf8")
                    self.assertNotIn("AUDIT spec-kit", self.cli("check", self.slug, ok=False))

    def test_list_ignores_non_directories(self):
        self.fill(self.create())
        self.create("draft-page", "F13", "module")
        for name in ("README.md", "other-feature"):
            (self.features / name).write_text("ordinary file", encoding="utf8")
        (self.features / "broken-spec").mkdir()
        (self.features / "BAD_NAME").mkdir()
        status = self.cli("status")
        for required in (self.slug, "draft-page", "待填", "T001"):
            self.assertIn(required, status)
        self.assertNotIn("README.md", status)
        self.assertNotIn("other-feature", status)

    def test_mismatched_trace(self):
        root = self.create()
        self.fill(root)
        for token in ("FR-F03-001", "TC-F03-001", "T001"):
            file = next(p for p in (root / n for n in ("tasks.md", "analysis.md", "spec.md"))
                        if token in p.read_text(encoding="utf8"))
            original = file.read_text(encoding="utf8")
            file.write_text(original.replace(token, token.replace("001", "998")), encoding="utf8")
            self.cli("check", self.slug, ok=False)
            file.write_text(original, encoding="utf8")

    def test_noncanonical_extra_lines_are_not_ignored(self):
        root = self.create()
        self.fill(root)
        self.cli("check", self.slug)
        examples = (
            ("spec.md", "FR-F03-999：额外需求"),
            ("spec.md", "TC-F03-999 FR-F03-001：额外验收"),
            ("tasks.md", "[ ] T999 FR-F03-999 TC-F03-999 额外任务：缺关联"),
            ("plan.md", "路径：../outside.cs"),
        )
        for prefix in ("  - ", "* "):
            for name, line in examples:
                with self.subTest(prefix=prefix, line=line):
                    path = root / name
                    saved = path.read_text(encoding="utf8")
                    path.write_text(saved + "\n" + prefix + line + "\n", encoding="utf8")
                    try:
                        self.assertNotIn("AUDIT spec-kit", self.cli("check", self.slug, ok=False))
                        self.assertNotIn("AUDIT preview", self.cli("preview", self.slug, ok=False))
                    finally:
                        path.write_text(saved, encoding="utf8")

    def test_unsafe_or_missing_target(self):
        root = self.create()
        self.fill(root)
        plan = root / "plan.md"
        original = plan.read_text(encoding="utf8")
        self.assertIn(RECORD, original)
        for path in ("../outside.cs", "src/../scripts/feature_flow.py", str(self.old / "plan.md")):
            plan.write_text(original.replace(RECORD, path), encoding="utf8")
            self.cli("check", self.slug, ok=False)
        plan.write_text(original.replace(RECORD, "src/Modules/Records/Planned.cs"), encoding="utf8")
        self.cli("preview", self.slug, ok=False)


if __name__ == "__main__":
    unittest.main()
