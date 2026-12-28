"""Trace UI and non-UI evidence. Linked runs cannot mask missing production hits."""
from collections import Counter, defaultdict
from functools import lru_cache
from hashlib import sha256
from pathlib import Path
import argparse
import csv
import json
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
FEATURES = {f"F{i:02}" for i in range(1, 14)}
CORE = {"validation", "session", "recovery", "update", "authorization"}
ASSEMBLIES = {"Kanhai.Domain", "Kanhai.Application", "Kanhai.Infrastructure", "Kanhai.Contracts", "🌰看海工具"}


def valid(n):
    return type(n) is int and n > 0


def current(row, revision):
    return (re.fullmatch("[0-9A-Fa-f]{64}", revision or "") and str(row.get("revision")).lower() == revision.lower()
            and valid(row.get("assertions")) and row.get("status") == "PASS")


def declared(case, suite):
    file, _, name = case.partition("#")
    symbol = re.fullmatch(r"(\w+)\.(\w+)", name)
    path = (ROOT/file).resolve()
    if (not symbol or not re.fullmatch(r"[\w.-]+", suite) or not path.is_file()
            or not path.is_relative_to(ROOT/"tests"/suite) or path.suffix != ".cs"
            or not (ROOT/"tests"/suite/(suite+".csproj")).is_file()):
        return False
    source = path.read_text(encoding="utf-8-sig")
    source = re.sub(r'//[^\n]*|/\*.*?\*/|"""[\s\S]*?"""|@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"', "", source, flags=re.S)
    cls, method = map(re.escape, symbol.groups())
    match = re.search(rf"\bclass\s+{cls}\b[^{{]*{{", source)
    if not match:
        return False
    depth = 1
    for line in source[match.end():].splitlines():
        if depth == 1 and re.match(rf"\s*(public|internal|private|protected)\s+[\w\s<>,?]+\s+{method}\s*\(", line):
            return True
        depth += line.count("{") - line.count("}")
        if depth <= 0:
            break
    return False


def trace(rows, results, revision, registry=None):
    approved = catalog() if registry is None else registry
    expected = {row["id"]: row for row in approved}
    gaps = ledger_gaps(approved) if registry is None else []
    matched, missing = {}, FEATURES.copy()
    if len(expected) != len(approved) or "" in expected:
        gaps.append("unregistered/duplicate catalog entries")
    bindings = ("case", "suite", "mode")
    for item in rows:
        key = item.get("id", "")
        feature = item.get("feature")
        path = (ROOT / item.get("source", "")).resolve()
        registered = expected.pop(key, {})
        if (feature not in FEATURES or not re.fullmatch(str(feature)+r"-[0-9]{3}", key)
                or not path.is_file() or not path.is_relative_to(ROOT)
                or path.suffix not in (".cs", ".xaml", ".html", ".in", ".py")
                or item.get("status") != "mapped" or item.get("mode") not in ("real", "offline")
                or item.get("risk") not in ("low", "normal", "high")
                or any(item.get(k) != registered.get(k) for k in (*bindings, "status", "feature", "source", "risk"))
                or not declared(item.get("case", ""), item.get("suite", ""))):
            gaps.append("invalid/duplicate mapping "+str(key))
        matched[key] = item
        missing.discard(feature)
    for result in results:
        key = result.get("id")
        item = matched.pop(key, None)
        if not item or not current(result, revision) or any(item.get(k) != result.get(k) for k in bindings):
            gaps.append("invalid result "+str(key))
    return gaps + sorted(missing) + sorted(matched) + sorted(expected)


@lru_cache(maxsize=1)
def owners():
    from check_sources import inventory
    return {Path(item["FullPath"]).resolve(): ("🌰看海工具" if item["OwningProject"] == "src/LiKanhaiTools.csproj"
            else Path(item["OwningProject"]).stem) for item in inventory()["Items"]["Compile"]}


def merge(reports, revision):
    gaps, suites = [], set()
    original, linked = {}, {}
    for report in reports:
        suite = report.get("suite")
        if not current(report, revision) or not suite or suite in suites or not report.get("points"):
            gaps.append(f"missing, stale or duplicate report {suite}")
            continue
        suites.add(suite)
        for point in report["points"]:
            path = (ROOT / point.get("path", "")).resolve()
            owner = owners().get(path)
            coords = tuple(point.get(k) for k in ("line", "column", "end_line", "end_column"))
            count, assembly = point.get("hits"), point.get("assembly")
            branch, core = point.get("branch", ""), point.get("core", "")
            if (not owner or not assembly or not all(map(valid, coords)) or coords[2:] <= coords[:2]
                    or type(count) is not int or count < 0 or not isinstance(branch, str)
                    or (core and (core not in CORE or not branch))):
                gaps.append(f"invalid point {suite} {path}")
                continue
            key = (owner, os.path.relpath(path, ROOT), coords, branch)
            table = original if owner == assembly else linked
            if key in table and table[key][1] != core:
                gaps.append(f"conflicting core classification {key}")
            table[key] = (count > 0 or table.get(key, (False,))[0], core)

    lines, branches = defaultdict(dict), defaultdict(dict)
    untested = []
    for (assembly, path, span, branch), (hit, core) in original.items():
        if branch:
            if core:
                branches[core][path, span, branch] = hit
            if not hit:
                untested.append([path, list(span), branch])
        else:
            for name in (assembly, "overall"):
                lines[name][path, span[0]] = hit or lines[name].get((path, span[0]), False)
    gaps.extend(sorted(ASSEMBLIES - set(lines)))

    def rate(values, name, minimum):
        hits = list(values.values())
        pct = 100 * sum(hits) / len(hits) if hits else None
        if pct is None or pct < minimum:
            gaps.append(f"{name}: {pct} < {minimum}")
        return pct

    return dict(violations=gaps, linked=len(linked), original=len(original),
                linked_hits=sum(hit for hit, _ in linked.values()), untested=untested,
                lines={k: rate(lines[a], k, n) for k, a, n in [
                    ("Domain", "Kanhai.Domain", 95), ("Application", "Kanhai.Application", 90),
                    ("overall", "overall", 85)]},
                branches={k: rate(branches[k], k, 90) for k in sorted(CORE)})


LEDGER = ROOT / "specs/010-acceptance/runs/through-010/behaviors.tsv"
TESTS = ("Settings", "BiliDecision", "RecordRead", "Output", "TacticSave", "RegionMap",
         "RegionMap", "RosterPolicy", "RosterSource", "LiveDecision", "LivePage", "ShellUpdate", "ModelConnections")


def read_ledger():
    history = {}
    if LEDGER.exists():
        with LEDGER.open(encoding="utf8", newline="") as file:
            for row in csv.DictReader(file, delimiter="\t"):
                if row["fingerprint"] in history:
                    raise ValueError("duplicate ledger fingerprint")
                history[row["fingerprint"]] = row
    return history


def ledger_gaps(rows):
    # catalog() refreshes descriptions and proposed cases in memory. Check disk separately.
    stored = list(read_ledger().values())
    actual = {r["id"]: r for r in stored}
    expected = {r["id"]: r for r in rows}
    gaps = []
    if len(actual) != len(stored) or len(expected) != len(rows) or "" in expected:
        gaps.append("unregistered/duplicate ledger entries")
    for key in sorted(actual.keys() ^ expected.keys()):
        gaps.append(f"unmatched ledger {key}")
    for key in sorted(actual.keys() & expected.keys()):
        for field, value in expected[key].items():
            if actual[key].get(field) != value:
                gaps.append(f"stale ledger {key} {field}")
    return gaps


def catalog(register=False):
    history = read_ledger()
    last = {f: max([int(row["id"][4:]) for row in history.values() if row["feature"]==f] or [0]) for f in FEATURES}
    controls = (ROOT/"docs/controls.md").read_text(encoding="utf-8-sig")
    features = (ROOT/"docs/features.md").read_text(encoding="utf-8-sig")
    rows, counts = [], Counter()
    manual_sources = ["src/Modules/Settings/SettingsUseCase.cs", "src/Modules/Bili/BiliDecisions.cs",
        "src/Modules/Records/RecordViewModel.cs", "src/Presentation/Formations/FormationEditorPage.xaml.cs",
        "src/Presentation/Tactics/TacticMakerPage.xaml.cs", "src/Presentation/Regions/RegionIncomePage.xaml.cs",
        "src/Modules/Map/MapViewModel.cs", "src/Presentation/Roster/RosterPersonalityGrid.cs",
        "src/Presentation/Roster/RosterPage.cs", "src/Presentation/Live/EntertainmentPage.cs",
        "src/Modules/Live/LiveListViewModel.cs", "src/Presentation/Shell/MainWindow.xaml.cs",
        "src/Modules/ModelConnections/ModelConnectionService.cs"]

    def add(kind, feature, path, text, quiz=False):
        normalized = re.sub(r"第\s*\d+\s*行", "", text)
        digest = sha256(f"{kind}|{path}|{normalized}".encode()).hexdigest()[:16]
        counts[digest] += 1
        fingerprint = f"{feature}-{digest}-{counts[digest]}"
        if fingerprint not in history:
            last[feature] += 1
            identifier = f"{feature}-{last[feature]:03}" if register else ""
            suite = TESTS[int(feature[1:])-1]
            history[fingerprint] = dict(id=identifier, feature=feature, fingerprint=fingerprint,
                kind=kind, source=path, case=f"tests/DesktopContracts/{suite}Contracts.cs",
                risk="high" if feature in {"F01","F02","F03","F07","F10","F11","F12","F13"} else "normal",
                status="needs-case-review", description=text)
        row = history[fingerprint]
        if quiz and kind == "manual" and row["source"] in ("docs/features.md", "src/Modules/Bili/BiliDecisions.cs"):
            row["source"] = "src/Presentation/Bili/NativeBiliPreview.Quiz.cs"
        if kind == "manual" and row["source"] == "docs/features.md":
            row["source"] = manual_sources[int(feature[1:])-1]
        if row["feature"] != feature or (kind == "control" and row["source"] != path):
            raise ValueError("registry mismatch")
        suite = TESTS[int(feature[1:])-1]
        if feature == "F01" and re.search("保存|应用|重建", text):
            suite = "SettingsCommand"
        elif feature == "F01" and re.search("格子|权重", text):
            suite = "PolicyEditor"
        elif feature == "F02" and re.search("窗口|弹幕|直播间", text):
            suite = "BiliPage"
        elif feature == "F03" and re.search("删除|清除|修复", text):
            suite = "RecordMutation"
        elif feature == "F03" and re.search("捕获|采集|开始|停止", text):
            suite = "RecordCommand"
        elif feature == "F05" and re.search("字体|预览|标题", text):
            suite = "Title"
        elif feature == "F09" and re.search("个性|筛选|列表", text):
            suite = "RosterPolicy"
        elif feature == "F11" and re.search("写入|应用|保存", text):
            suite = "LiveDecision"
        if row["status"] == "needs-case-review":
            if quiz and (kind == "control" or "字幕与主持" in text):
                row["case"] = "tests/NativeUiLayout/QuizCases.cs#QuizCases.Run"
                row["suite"] = "NativeUiLayout"
                row["mode"] = "window"
            elif quiz:
                row["case"] = "tests/QuhaiQuizContracts/Program.cs#Program.Main"
                row["suite"] = "QuhaiQuizContracts"
            elif feature == "F13" and kind == "control":
                row["case"] = "tests/NativeUiLayout/ModelConnectionCases.cs#ModelConnectionCases.Run"
                row["suite"] = "NativeUiLayout"
            elif feature == "F13":
                row["case"] = "tests/ModelConnectionsContracts/Program.cs#Program.Main"
                row["suite"] = "ModelConnectionsContracts"
            else:
                row["case"] = f"tests/DesktopContracts/{suite}Contracts.cs#{suite}Contracts.Run"
        row.setdefault("suite", "DesktopContracts")
        row.setdefault("mode", "offline")
        row["description"] = text
        rows.append(row)

    sources = {"Formations":"04", "Map":"07", "Regions":"06", "Roster":"09", "Shell":"01",
               "Tactics":"05", "Records":"03", "Bili":"02", "Settings":"01", "Live":"11", "ModelConnections":"13"}
    for section in controls.split("\n## ")[1:]:
        path, _, rest = section.partition("\n")
        path = {"F07 · map-3d-editor/static/index.html":"services/map-editor/map-3d-editor/static/index.html",
                "F07 · 地图帮助窗口":"src/Presentation/Map/MapManualWindow.cs", "F11 · LiveCatalog.cs":"src/Presentation/Live/LiveCatalog.cs"}.get(path, path)
        for text in rest.splitlines()[3:]:
            if not text.startswith("|"):
                continue
            f = sources.get(path.removeprefix("src/").split("/")[1], "07")
            if "Entertainment" in path:
                f = "10"
            if "Personality" in path:
                f = "08"
            if "UpdatePrompt" in path or "MainWindow" in path and re.search("Update|Nav|FluentWindow", text):
                f = "12"
            if "MainWindow" in path and "ModelConnectionsNav" in text:
                f = "13"
            add("control", "F"+f, path, text, quiz=path == "src/Presentation/Bili/NativeBiliPreview.Quiz.cs")
    for section in features.split("\n## ")[1:]:
        feature = section[:3]
        if feature not in FEATURES:
            continue
        quiz = False
        for text in section.splitlines()[1:]:
            if text.startswith("###"):
                quiz = feature == "F02" and text == "### 曲海问答与事件转盘"
            if text.strip() and not text.startswith(("###", "|---")):
                add("manual", feature, "docs/features.md", text, quiz=quiz)
    if register:
        with LEDGER.open("w", newline="", encoding="utf8") as out:
            writer = csv.DictWriter(out, fieldnames=list(rows[0]), delimiter="\t", lineterminator="\n")
            writer.writeheader()
            writer.writerows(sorted(history.values(), key=lambda x: x["id"]))
    return rows


def dotnet_xml(path):
    """Import dotnet-coverage XML ranges. Branch probes need independent instrumentation."""
    points = []
    for module in ET.parse(path).iter("module"):
        files = {s.attrib["id"]: Path(s.attrib["path"]).resolve() for s in module.iter("source_file")}
        for item in module.iter("range"):
            a = item.attrib
            file = files[a["source_id"]]
            if file not in owners():
                continue
            if a["covered"] not in ("yes", "no", "partial"):
                raise ValueError(a["covered"])
            points.append(dict(path=os.path.relpath(file, ROOT), assembly=Path(module.attrib["name"]).stem,
                               line=int(a["start_line"]), end_line=int(a["end_line"]), column=int(a["start_column"]),
                               end_column=int(a["end_column"]), hits=int(a["covered"] == "yes")))
    return points


def validate(data, revision):
    gaps = trace(data["mappings"], data["results"], revision)
    stats = merge(data["reports"], revision)
    gaps.extend(stats["violations"])
    sources = {(ROOT/p["path"]).resolve() for s in data["reports"] for p in s["points"]
               if p["assembly"] == owners().get((ROOT/p["path"]).resolve()) and not p.get("branch")}
    gaps.extend("unmeasured "+str(p) for p in sorted(set(owners())-sources))
    return gaps, stats


def main():
    cli = argparse.ArgumentParser()
    cli.add_argument("output", type=Path, nargs="?")
    cli.add_argument("--input", type=Path)
    cli.add_argument("--revision")
    cli.add_argument("--register", action="store_true")
    cli.add_argument("--check-ledger", action="store_true")
    args = cli.parse_args()
    if args.check_ledger:
        if args.output or args.input or args.register or args.revision is not None:
            cli.error("--check-ledger must be used alone")
    elif not args.output:
        cli.error("output is required")
    subprocess.run([sys.executable, str(ROOT/"scripts/build_control_index.py"), "--check"], check=True)
    rows = catalog(args.register)
    if args.check_ledger:
        gaps = ledger_gaps(rows)
        for issue in gaps:
            print(issue)
        print(f"{len(rows)} entries, {len(gaps)} ledger gaps")
        return int(bool(gaps))
    gaps = ["No evidence", *ledger_gaps(rows)]
    report = {"catalog": rows}
    if args.input:
        data = json.loads(args.input.read_text(encoding="utf-8-sig"))
        for suite in data["reports"]:
            if "xml" in suite:
                suite.setdefault("points", []).extend(dotnet_xml(args.input.parent/suite["xml"]))
        gaps, stats = validate(data, args.revision)
        report.update(coverage=stats, mappings=data["mappings"], results=data["results"], reports=data["reports"])
    report["violations"] = gaps
    args.output.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf8")
    print(f"{len(rows)} entries, {len(gaps)} gaps: {args.output}")
    return int(bool(gaps))


if __name__ == "__main__":
    raise SystemExit(main())
