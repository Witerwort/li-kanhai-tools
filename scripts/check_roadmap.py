"""Validate planning links and IDs only. Never certify product behavior."""
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
STAGES = "004-ports 005-mvvm 006-game-adapters 007-maintenance 008-coverage 009-resilience 010-acceptance".split()


def check(overrides=None):
    errors = []
    overrides = overrides or {}

    def read(path):
        if path in overrides:
            return overrides[path]
        file = ROOT / path
        if not file.is_file():
            errors.append("missing " + path)
            return ""
        value = file.read_text(encoding="utf-8-sig")
        for target in re.findall(r"\]\(([^)#]+)\)", value):
            if "://" not in target and not (file.parent / target).exists():
                errors.append(f"{path} -> {target}")
        return value

    roadmap = read("docs/roadmap-2.0.md")
    memory = read(".specify/memory/roadmap.md")
    for path in ("Rules/harness.md", "docs/mcp-2.0.md",
                 ".agents/skills/kanhai-slice/SKILL.md",
                 ".agents/skills/kanhai-review/SKILL.md"):
        if not read(path).strip():
            errors.append("empty " + path)
    pointer = read(".specify/feature.json")
    active = json.loads(pointer).get("feature_directory") if pointer else None
    if active not in ["specs/" + s for s in STAGES] or "当前阶段 " + active[6:] not in memory:
        errors.append("active stage mismatch")
    stage_paths = ["specs/" + name for name in STAGES]
    current = stage_paths.index(active) if active in stage_paths else -1
    pages = read("specs/005-mvvm/pages.md")
    for index in range(1, 13):
        if f"|F{index:02}|" not in pages:
            errors.append(f"missing page group F{index:02}")
    sources = [*ROOT.glob("src/Presentation/**/*.cs"), *ROOT.glob("src/Presentation/**/*.xaml"),
               ROOT / "src/Native/Overlay/NativeOverlayWindow.cs"]
    for file in sources:
        path = file.relative_to(ROOT).as_posix()
        if f"](../../{path})" not in pages:
            errors.append("unlisted view " + path)
    for position, stage in enumerate(STAGES):
        prefix = "specs/" + stage + "/"
        number = stage[:3]
        spec, plan, tasks, evidence = [
            read(prefix + name + ".md") for name in ("spec", "plan", "tasks", "verification")
        ]
        if position < current:
            if re.search(r"^- \[ \] T", tasks, re.M):
                errors.append("unfinished previous stage " + stage)
            for index in range(1, 4):
                if f"|TC-{number}-{index:02}|通过|" not in evidence:
                    errors.append(f"unverified previous case TC-{number}-{index:02}")
        if prefix not in roadmap:
            errors.append("unlisted " + stage)
        for i in range(1, 4):
            suffix = f"{number}-{i:02}"
            fr, tc = "FR-" + suffix, "TC-" + suffix
            if spec.count(fr) != 1 or plan.count(f"|{fr}|{tc}") != 1:
                errors.append(fr)
            if tc not in tasks or evidence.count(f"|{tc}|") != 1:
                errors.append(tc)
        ids = re.findall(r"^- \[[ xX]\] (T\d+)", tasks, re.M)
        if ids != [f"T{i:03}" for i in range(1, 8)]:
            errors.append("task sequence " + stage)
    return errors


if __name__ == "__main__":
    problems = check()
    if problems:
        raise SystemExit("\n".join(problems))
    print("OK: 7 stages, 21 mappings, 49 task IDs (structure only)")
