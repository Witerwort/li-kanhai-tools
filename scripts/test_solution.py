"""Guard VS configuration mappings for the five desktop production projects."""
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SOLUTION = ROOT / "LiKanhaiTools.sln"
HOST = "src/LiKanhaiTools.csproj"
PROJECTS = {
    HOST,
    "src/Modules/Domain/Kanhai.Domain.csproj",
    "src/Contracts/Kanhai.Contracts.csproj",
    "src/Modules/Kanhai.Application.csproj",
    "src/Infrastructure/Kanhai.Infrastructure.csproj",
}
PROJECT = re.compile(
    r'^Project\("[^"]+"\)\s*=\s*"[^"]+",\s*"([^"]+\.csproj)",\s*"(\{[0-9A-Fa-f-]+\})"',
    re.MULTILINE,
)


def configuration_errors(text):
    projects = [(p.replace(chr(92), "/"), guid) for p, guid in PROJECT.findall(text)]
    if (len(projects) != len(PROJECTS) or {p for p, _ in projects} != PROJECTS or
            len({guid.upper() for _, guid in projects}) != len(PROJECTS)):
        return ["Expected exactly five production projects with distinct IDs"]
    errors = []
    if projects[0][0] != HOST:
        errors.append("The desktop host must be first")
    for name, _ in projects:
        if not (ROOT / name).is_file():
            errors.append(f"Missing project {name}")

    def section(name):
        match = re.search(rf"GlobalSection\({name}\).*?\n(.*?)EndGlobalSection", text, re.DOTALL)
        return [s.strip() for s in match[1].splitlines()] if match else []

    solution = section("SolutionConfigurationPlatforms")
    matrix = section("ProjectConfigurationPlatforms")
    for mode in ("Release", "Debug"):
        key = mode + "|Any CPU"
        if solution.count(f"{key} = {key}") != 1:
            errors.append(f"Missing solution configuration {key}")
        for name, guid in projects:
            for kind in ("ActiveCfg", "Build.0"):
                entry = f"{guid}.{key}.{kind} = "
                if [s for s in matrix if s.startswith(entry)] != [entry + key]:
                    errors.append(f"{name}: missing, duplicate or mismatched {key} {kind}")
    return errors


class SolutionTests(unittest.TestCase):
    def setUp(self):
        self.assertTrue(SOLUTION.is_file(), f"Missing {SOLUTION.name}")
        self.text = SOLUTION.read_text(encoding="utf-8-sig")

    def test_five_production_projects_and_both_modes(self):
        self.assertEqual(configuration_errors(self.text), [])

    def test_mixed_release_and_debug_rejected(self):
        old = "Release|Any CPU.ActiveCfg = Release|Any CPU"
        self.assertIn(old, self.text)
        mixed = self.text.replace(old, "Release|Any CPU.ActiveCfg = Debug|Any CPU", 1)
        self.assertTrue(any("ActiveCfg" in s for s in configuration_errors(mixed)))

    def test_disabled_dependency_rejected(self):
        old = "Debug|Any CPU.Build.0 = Debug|Any CPU"
        self.assertIn(old, self.text)
        damaged = self.text.replace(old, "Debug|Any CPU.Disabled = Debug|Any CPU")
        self.assertEqual(sum("Build.0" in s for s in configuration_errors(damaged)), 5)


if __name__ == "__main__":
    unittest.main()
