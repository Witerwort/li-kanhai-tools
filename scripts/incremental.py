"""Choose offline checks for paths relative to the desktop tool. No stage sign-off."""
import argparse
import os
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path, PurePosixPath

ROOT = Path(__file__).resolve().parents[1]
MODULES = {"bili", "formations", "live", "map", "records", "regions", "roster", "settings", "shell", "tactics"}
EXTRA = {"records": "NativeRecordInteractive", "bili": "NativeBili", "updates": "Updater"}
# Only positively identified console runners may execute unattended. Other test
# projects, including the updater's WPF-enabled executable, are compile-only.
CONSOLE = {"DesktopContracts", "ModuleContracts", "NativeRecordInteractive", "NativeBili", "ModelConnectionsContracts",
           "QuhaiQuizContracts", "CommentaryContracts"}
WINDOW_PROJECTS = {
    "NativeUiLayout": "NativeUiLayout", "Updater": "Updater", "CapacityUi": "CapacityUi",
    "RosterUi": "RosterUi", "CurveUi": "CurveUi", "MufuUi": "MufuUi", "UpdaterUi": "UpdaterUi",
    "WeightsPreview": "WeightsPreview", "CityComparisonTests": "CityComparison",
    "RegionIncomeTests": "RegionIncome", "EditorTests": "tactic-editor", "Ui": "tactic-fields-ui",
}
TESTS = {s.lower(): s for s in CONSOLE}
TESTS.update({folder.lower(): name for name, folder in WINDOW_PROJECTS.items()})
UI = {
    "alliance-play": 1,
    "legion-settings": 1,
    "alliance-advanced": 1,
    "settings": 13, "settings-commands": 14, "policy-editor": 11, "bili-pages": 12, "live-pages": 19,
    "bili-decisions": 14, "bili-open-live": 1, "live-decisions": 16, "regions": 8, "shell-updates": 13, "record-read": 14,
    "tactic-draft": 10, "tactic-save": 10, "record-mutations": 11, "outputs": 10, "record-commands": 10,
    "copies": 9, "titles": 10, "effects": 7, "model-connections": 1, "quhai-quiz": 1,
}


def select(path, module):
    p = PurePosixPath(str(path).replace("\\", "/").lower())
    parts = p.parts
    if ".." in parts or ":" in str(p) or any(x in parts for x in ("bin", "obj")):
        raise ValueError(path)
    if p.suffix == ".md" and parts[0] in {"docs", "specs"}:
        return {"Roadmap"}
    if (parts[:3] == ("src", "infrastructure", "settings") and p.name in {
            "buildlegion.py", "legionentry.asm", "legionentry.c", "legionfoundation.c", "legionfoundation.h",
            "legionmemory.c", "legionphase.c", "legionphase.h", "legionrules.c", "legionrules.h",
            "legionruntime.c", "legionsave.c", "legionsave.h", "legionsavebridge.c", "legionsavebridge.h",
            "legionsplit.c", "legionsplit.h", "legionstate.c", "legionstate.h", "legionworld.c", "legionworld.h",
            "legionnative.json", "legionidentity.c", "legionidentity.h", "legionsaveidentity.c",
            "legionsaveidentity.h", "legionloyalty.h", "legionhost.c", "legionhost.h",
            "legionscene.c", "legionscene.h", "legionsceneentry.c", "legionsceneentry.asm",
            "legiondispatch.c", "legiondispatch.h", "legionevents.c", "legionevents.h", "legionboot.c", "legionboot.h", "legionnotice.c", "legionnotice.h", "legionnativeio.c", "legionnativeio.h",
            "legiondisplay.c", "legiondisplay.h", "legionorders.c", "legionorders.h", "legiontrial.c", "legiontrial.h"}):
        return {"LegionNative", "DesktopContracts"}
    if len(parts) < 3 or p.suffix not in {".cs", ".xaml"}:
        raise ValueError(path)
    if parts[0] == "tests" and parts[1] in TESTS:
        return {TESTS[parts[1]]}
    if len(parts) < 4 or parts[0] != "src":
        raise ValueError(path)
    layer, area = parts[1:3]
    if p.name in {"recordtablemodel.cs", "personalityeffectscatalog.cs"}:
        raise ValueError(path)
    if area == "modelconnections" and layer in {"contracts", "modules", "presentation", "infrastructure"}:
        checks = {"ModelConnectionsContracts"}
        if layer == "presentation":
            checks.add("NativeUiLayout")
    elif area == "commentary" and layer in {"contracts", "modules", "presentation", "infrastructure"}:
        checks = {"CommentaryContracts"}
        if layer == "presentation":
            checks.add("NativeUiLayout")
    elif layer in {"modules", "presentation", "infrastructure"} and area in MODULES:
        checks = {"DesktopContracts"}
        if layer == "presentation":
            checks.add("NativeUiLayout")
        if module or "rules" in parts or layer == "infrastructure":
            checks.add("ModuleContracts")
        if p.name in {"regionbatch.cs", "regionincome.cs", "tacticmakermodels.cs"}:
            checks.add("ModuleContracts")
    elif (layer, area) in {("native", "records"), ("native", "bili"), ("infrastructure", "updates")}:
        checks = {"ModuleContracts"}
    else:
        raise ValueError(path)
    if area in EXTRA:
        checks.add(EXTRA[area])
    if area == "bili" and (p.name.startswith("quiz") or p.name.startswith("nativebilipreview.quiz")
                           or p.name == "pointstore.quiz.cs"):
        checks.add("QuhaiQuizContracts")
    return checks


def plan(paths, module=False):
    checks = set()
    for path in paths:
        checks.update(select(path, module))
    if not checks:
        raise ValueError("empty change set")
    return sorted(checks)


def passed(code, output):
    if code or re.search(r"(?im)^\s*FAIL\b|^\s*PASS[: ]+\s*0\b|\b0 (?:assertions|checks|desktop contracts)\b", output):
        return False
    return bool(re.search(r"(?m)^PASS[: ]+\s*\S", output))


def single_case_passed(code, output, case, ui=None):
    if ui == "legion-settings":
        return passed(code, output) and bool(re.search(r"(?m)^PASS legion-settings [1-9]\d* assertions$", output))
    reports = [line for line in output.splitlines() if line.strip().startswith("PASS B-E2E-")]
    if not passed(code, output) or len(reports) != 1:
        return False
    if ui == "quhai-quiz":
        return bool(re.match(r"PASS B-E2E-01-quhai-quiz(?=[:\s]|$)", reports[0].strip()))
    prefix = {"live-decisions": "L", "record-read": "R"}.get(ui, "" if ui else "[LR]?")
    return bool(re.match(rf"PASS B-E2E-{prefix}{case:02d}(?=[-:\s]|$)", reports[0].strip()))


def validate_selection(checks, ui, case):
    if ui is None and case is None:
        return
    if ui not in UI or type(case) is not int or not 1 <= case <= UI[ui]:
        raise ValueError("provide both --ui GROUP and --case N within the group's range")
    if "NativeUiLayout" not in checks:
        raise ValueError("--ui requires a presentation or NativeUiLayout change")


def pending(checks, ui):
    return [name for name in checks if name in WINDOW_PROJECTS and not (name == "NativeUiLayout" and ui)]


def run(checks, ui=None, case=None):
    checks = list(dict.fromkeys(checks))
    validate_selection(checks, ui, case)
    deferred = pending(checks, ui)
    for name in deferred:
        print("PENDING UI", name, "(compile only)")
    version = ET.parse(ROOT / "src/LiKanhaiTools.csproj").findtext("PropertyGroup/Version")
    workspace = ROOT.parents[1] if ROOT.parts[-2:] == ("tools", "kanhai") else ROOT
    out = workspace / "outputs" / "dev" / "鏍楀瓙鐪嬫捣宸ュ叿" / version / "checks"
    fixtures = out / "fixtures"
    fixtures.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="incremental-", dir=fixtures))
    print("Logs:", work, flush=True)
    cache = os.getenv("NUGET_PACKAGES") or str(Path.home() / ".nuget/packages")
    env = dict(os.environ, DOTNET_CLI_HOME=str(out / "dotnet"), DOTNET_CLI_TELEMETRY_OPTOUT="1",
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1", DOTNET_NOLOGO="1", NUGET_PACKAGES=cache,
               TMP=str(work), TEMP=str(work),
               HTTP_PROXY="http://127.0.0.1:0", HTTPS_PROXY="http://127.0.0.1:0",
               ALL_PROXY="http://127.0.0.1:0", NO_PROXY="")

    def invoke(label, cmd):
        with (work / (label + ".log")).open("wb") as log:
            result = subprocess.run(cmd, cwd=work, env=env, stdout=log, stderr=subprocess.STDOUT)
        return result.returncode, (work / (label + ".log")).read_text("utf-8", errors="replace")

    ran = False
    for name in checks:
        if name == "LegionNative":
            code, output = invoke(name, [sys.executable, "-B", ROOT / "src/Infrastructure/Settings/BuildLegion.py"])
            ok = not code and "Legion native image:" in output
        elif name == "Roadmap":
            code, output = invoke(name, [sys.executable, "-B", ROOT / "scripts/check_roadmap.py"])
            ok = not code and output.strip().startswith("OK:")
        else:
            if name not in CONSOLE and name not in WINDOW_PROJECTS:
                raise ValueError("unregistered test runner")
            project = ROOT / "tests" / WINDOW_PROJECTS.get(name, name) / (name + ".csproj")
            code, _ = invoke(name + "-build", ["dotnet", "build", project, "-m:1", "--artifacts-path", out,
                            "-v:q", "-p:UseSharedCompilation=false", "-p:NuGetAudit=false", "-p:RestoreSources=" + cache])
            if code:
                print("FAIL", name, "build")
                return 1
            if name in deferred:
                print("BUILT", name)
                continue
            args = [work / "records"] if name == "NativeRecordInteractive" else []
            specific = name == "NativeUiLayout" and ui
            if specific:
                args = ["--" + ui, work / ui, "--case", str(case)]
            code, output = invoke(name, ["dotnet", out / "bin" / name / "debug" / (name + ".dll"), *args])
            ok = passed(code, output)
            if name == "NativeUiLayout":
                ok = single_case_passed(code, output, case, ui)
            if name in {"DesktopContracts", "ModuleContracts", "ModelConnectionsContracts", "QuhaiQuizContracts", "CommentaryContracts"}:
                ok = ok and bool(re.search(r"(?m)^PASS [1-9]\d* (?:desktop contracts|checks)\b", output))
        ran = ran or name != "Roadmap" or not deferred
        label = f"{name} {ui} #{case}" if name == "NativeUiLayout" else name
        print("PASS" if ok else "FAIL", label)
        if not ok:
            return 1
    return 0 if ran else 3


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--module", action="store_true")
    parser.add_argument("--plan", action="store_true")
    parser.add_argument("--ui", choices=UI)
    parser.add_argument("--case", type=int, help="one-based scenario number, requires --ui")
    parser.add_argument("paths", nargs="+")
    args = parser.parse_args()
    try:
        checks = plan(args.paths, args.module)
        validate_selection(checks, args.ui, args.case)
    except ValueError as error:
        parser.error(f"manual impact review required: {error}")
    for path in args.paths:
        file = (ROOT / path).resolve()
        if not file.is_relative_to(ROOT) or not file.is_file():
            parser.error(f"missing or external path requires manual review: {path}")
    if args.plan:
        print("PLAN", *checks, f"{args.ui} #{args.case}" if args.ui else "")
        for name in pending(checks, args.ui):
            print("PENDING UI", name, "(compile only)")
        return 0
    return run(checks, args.ui, args.case)


if __name__ == "__main__":
    sys.exit(main())
