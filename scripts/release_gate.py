"""Read-only through-010 checks. No installation, updater invocation or external game path."""
import argparse
from contextlib import closing
from functools import wraps
import hashlib
import json
import os
from pathlib import Path
import re
import sqlite3
import stat
import subprocess
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
RUN = Path("specs/010-acceptance/runs/through-010")
HASH = re.compile("[0-9a-fA-F]{64}")
PREFIX = "栗子看海工具/"
HOST = "🌰看海工具.exe"
REQUIRED = {HOST, "gate-assets/", "version-dll-assets/version.dll"}
RESOURCES = {"version-dll-assets/speed-battle.dll", "map-editor/python/python.exe", "map-editor/map-3d-editor/editor.py",
             "map-editor/map-3d-editor/static/field-scene.js", "map-editor/native/WebView2Loader.dll",
             "fonts/FOT-KsoTouryu大字.otf", "fonts/FOT-KsoTouryu小字.otf", "fonts/STXINGKA.TTF"}


def checked(fn):
    @wraps(fn)
    def check(*args, **kwargs):
        try:
            fn(*args, **kwargs)
            return []
        except Exception as error:
            return [f"{fn.__name__}: {error}"]
    return check


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def regular(path):
    for item in (path, *path.parents):
        info = item.lstat()
        require(not item.is_symlink() and not getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT,
                f"link: {item.name}")
    require(path.is_file() and path.stat().st_nlink == 1 and path.stat().st_size > 0, path.name)
    return path


def digest(stream):
    value = hashlib.sha256()
    for chunk in iter(lambda: stream.read(1024*1024), b""):
        value.update(chunk)
    return value.hexdigest()


def sha(path):
    with regular(path).open("rb") as stream:
        return digest(stream)


def document(path):
    return json.loads(regular(path).read_text(encoding="utf-8-sig"))


def records(path):
    for ext in ("-wal", "-shm", "-journal"):
        require(not Path(str(path)+ext).exists(), "sidecar present")
    uri = regular(path).resolve().as_uri()+"?mode=ro&immutable=1"
    with closing(sqlite3.connect(uri, uri=True)) as db:
        db.execute("PRAGMA trusted_schema=OFF")
        require(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)], "integrity")
        require(not db.execute("PRAGMA foreign_key_check").fetchall(), "references")
        result = {}
        for name, sql in db.execute("select name, sql from sqlite_master where type='table'"):
            if name.startswith("sqlite_"):
                continue
            require("VIRTUAL TABLE" not in sql.upper(), "unsupported virtual table")
            table = '"' + name.replace('"', '""') + '"'
            result[name] = sorted(repr(row) for row in db.execute("SELECT * FROM "+table))
        require(any(result.values()), "empty history")
        return result


@checked
def legacy(directory):
    before, after = (document(directory/f"config.{tag}.json") for tag in ("before", "after"))
    require(isinstance(before["user"], dict) and before["user"], "unknown field fixture")
    require(all(k in after and json.dumps(after[k], sort_keys=True) == json.dumps(v, sort_keys=True)
                for k,v in before.items()), "configuration changed")
    require(records(directory/"records.before.sqlite") == records(directory/"records.after.sqlite"),
            "history mismatch")


@checked
def rollback(directory):
    def files(folder):
        require(folder.is_dir(), folder.name)
        files = {}
        for path in folder.rglob("*"):
            require(not path.is_symlink() and not getattr(path.lstat(), "st_file_attributes", 0)
                    & stat.FILE_ATTRIBUTE_REPARSE_POINT, "link")
            if path.is_file():
                files[path.relative_to(folder).as_posix()] = sha(path)
        require(any(name.lower().endswith(".exe") for name in files), "missing executable")
        return files
    require(files(directory/"before") == files(directory/"after"), "restore mismatch")


def relative(name):
    return (isinstance(name, str) and name and "\\" not in name and ":" not in name and
            all(part and not part.endswith((".", " ")) and not re.fullmatch(
                r"(CON|NUL|AUX|PRN|COM[1-9]|LPT[1-9])(\..*)?", part, re.I)
                for part in name.removesuffix("/").split("/")))


@checked
def package(path, version, digest_expected, strict=False):
    require(HASH.fullmatch(digest_expected) and sha(path) == digest_expected.lower(), "package hash")
    with zipfile.ZipFile(path) as archive:
        prefix = PREFIX if strict else ""
        names, actual = set(), {}
        for item in archive.infolist():
            require(item.filename.startswith(prefix), "wrong package root")
            name = item.filename[len(prefix):]
            require(not name.casefold().endswith(".pdb"), "debug symbols")
            key = name.removesuffix("/").casefold()
            require(relative(name) and key not in names and not stat.S_ISLNK(item.external_attr >> 16), "unsafe member")
            require(not key.startswith(("logs/", "features/records/data/")) and key not in {
                "kanhai-config.json", "update-settings.json", "features/bili/settings.json",
                "policy-capacity-defaults.json", "kanhai-policy.json", "battle-phase.ini",
                "main_app_config.json", "kanhai-layout.json", "features/records/capture-probe-verified.sha256",
                "features/records/_internal/main_app_config.json",
                "features/records/config.json", "features/records/main_app_config.json"}, "user data")
            names.add(key)
            if not item.is_dir():
                actual[name] = item.file_size
        if strict:
            require(actual.get("覆盖更新.ps1"), "missing update script")
        manifest = json.loads(archive.read(prefix+"package-manifest.json").decode("utf-8-sig"))
        require(manifest["version"] == version and type(manifest["revision"]) is int and manifest["revision"] > 0
                and manifest["layout"] in ("native","bridge"), "version/layout")
        expected = REQUIRED | (RESOURCES if strict else set())
        entries = manifest["requiredFiles"]
        require(isinstance(entries,list) and expected.issubset(entries), "required manifest entries")
        for name in entries:
            require(relative(name) and (any(n.startswith(name) and size for n,size in actual.items())
                    if name.endswith("/") else actual.get(name)), "missing "+name)
        if strict or "packageFiles" in manifest:
            listed = {}
            for row in manifest["packageFiles"]:
                name = row["path"]
                require(name not in listed and name in actual, "member list")
                require(type(row["size"]) is int and row["size"] >= 0, "member size")
                listed[name] = row["size"]
                with archive.open(prefix+name) as stream:
                    require(digest(stream) == row["sha256"].lower(), "member hash")
            del actual["package-manifest.json"]
            require(actual == listed, "incomplete member list")
        else:
            require(archive.testzip() is None, "CRC")


@checked
def release_manifest(archive, version, digest_expected):
    # The detached signature is a separate evidence gate. Link the inner and outer manifests here.
    manifest = document(archive.parent/"manifest.json")
    require(HASH.fullmatch(digest_expected) and manifest["sha256"].lower() == digest_expected.lower(),
            "release hash")
    require(type(manifest["size"]) is int and manifest["size"] == regular(archive).stat().st_size,
            "release size")
    with zipfile.ZipFile(archive) as package_zip:
        inner = json.loads(package_zip.read(PREFIX+"package-manifest.json").decode("utf-8-sig"))
    require(manifest["version"] == version and type(manifest["revision"]) is int and manifest["revision"] > 0,
            "release version")
    # PowerShell unwraps an empty array in the outer native release object to null.
    bridge = manifest["bridgeCompatFiles"]
    if bridge is None and manifest["layout"] == "native":
        bridge = []
    require(bridge == inner["bridgeCompatFiles"], "release bridge list")
    for key in ("version", "revision", "layout", "requiredFiles"):
        require(manifest[key] == inner[key], "release "+key)


def verify_files(root, files):
    for path, expected in files.items():
        require(relative(path) and sha(root/path) == expected.lower(), f"digest {path}")


@checked
def drill(root, revision, name):
    folder = root/RUN/"drills"/name
    data = document(folder/"evidence.json")
    require(HASH.fullmatch(revision) and data["revision"].lower() == revision.lower(), f"{name} revision")
    require(data["id"] == name and data["review"] == data["result"] == "PASS", f"{name} outcome")
    count = data["assertions"]
    require(type(count) is int and count > 0, "assertions")
    log = folder/"run.log"
    require(sha(log) == data["log_sha256"].lower() and
            log.read_text(encoding="utf-8-sig").strip().splitlines()[-1] == f"PASS {name} {count}", name+" log")
    base = Path("tests/AcceptanceDrills")
    required = {(base/f).as_posix() for f in ("Program.cs", "AcceptanceDrills.csproj")}
    sources = {p.relative_to(root).as_posix() for p in (root/base/name).glob("*.cs")}
    if name == "roster":
        required.add("src/Modules/Shared/Rules/SearchTerms.cs")
    require(sources and (required | sources).issubset(data["files"]), "scope "+name)
    verify_files(root, data["files"])


def drills(root, revision):
    return [error for name in ("ai", "roster", "version") for error in drill(root, revision, name)]


@checked
def inputs(root, revision):
    listing = root/RUN/"inputs.sha256"
    require(HASH.fullmatch(revision) and sha(listing) == revision.lower(), "revision")
    files = {}
    for line in listing.read_text(encoding="utf-8-sig").splitlines():
        checksum, path = line.split("  ", 1)
        require(path not in files, path)
        files[path] = checksum
    require("src/LiKanhaiTools.csproj" in files, "project missing")
    verify_files(root, files)


@checked
def stage(folder, name, revision, package_hash):
    data = document(folder/(name+".json"))
    require(data["revision"].lower() == revision.lower() and data["stage"] == name, name+" identity")
    require(data["status"] == data["review"] == "PASS" and data["violations"] == [], name+" findings")
    require(type(data["assertions"]) is int and data["assertions"] > 0
            and type(data["skipped"]) is int and data["skipped"] == 0, name+" tests")
    if name in ("window", "game", "broadcast", "install", "upgrade", "signature", "startup"):
        require(data["mode"] == "real" and data["package"].lower() == package_hash.lower(), name+" package")
    require(data["files"], "no supporting files")
    verify_files(folder, data["files"])


@checked
def quality_check(info):
    from behavior_coverage import owners
    from source_quality import LIMITS, analyze
    require(info["violations"] == [] and 0 <= info["duplicates"] < LIMITS["duplicates"], "quality findings")
    sources = {os.path.relpath(p, ROOT).replace(chr(92), "/"): p for p in owners()}
    require(set(info["files"]) == set(sources), "quality inventory")
    for path, file in info["files"].items():
        require(0 < file["lines"] <= LIMITS["lines"], "file length "+path)
        for method in file["methods"]:
            require(0 < method["length"] <= LIMITS["length"] and 0 < method["complexity"] <= LIMITS["complexity"]
                    and 0 <= method["nesting"] <= LIMITS["nesting"], "method limits "+path)
    live = analyze({name: path.read_text(encoding="utf-8-sig") for name,path in sources.items()})
    require(live == info, "quality data mismatch")


@checked
def coverage_check(info, revision):
    from behavior_coverage import validate
    require(info["violations"] == [], "coverage findings")
    gaps, actual = validate(info, revision)
    require(not gaps and info["coverage"] == actual, "coverage data mismatch")


@checked
def metrics(folder, revision):
    import performance
    for name, report in (("007", "quality.json"), ("008", "coverage.json"), ("009", "performance.json")):
        data = document(folder/(name+".json"))
        require(data["files"][report].lower() == sha(folder/report), report+" digest")
        info = document(folder/report)
        require(info["violations"] == [], report+" violations")
        if name == "007":
            require(not quality_check(info), "quality")
        elif name == "008":
            require(not coverage_check(info, revision), "coverage")
        else:
            require(not performance.assess(info["evidence"], revision), "performance")


def gate(root, revision):
    version = ET.parse(root/"src/LiKanhaiTools.csproj").findtext("./PropertyGroup/Version")
    require(re.fullmatch(r"\d+(\.\d+){1,3}", version), "version")
    workspace = root.parents[1] if root.parts[-2:] == ("tools", "kanhai") else root
    dev = workspace/"outputs/dev/栗子看海工具"/version
    folder = dev/"checks/fixtures/through-010-acceptance"
    zip_path = dev/f"kanhai-suite-{version}.zip"
    gaps = inputs(root, revision) + drills(root, revision)
    try:
        subprocess.run(["pwsh", "-NoProfile", "-File", str(root/"scripts/Test-Architecture.ps1"),
                        "-IncludePrivate"], cwd=root, check=True)
    except (OSError, subprocess.CalledProcessError):
        gaps.append("private architecture checks unavailable or failed")
    if version != "2.0.1":
        gaps.append(f"version {version} != 2.0.1")
    gaps += metrics(folder, revision)
    gaps += legacy(folder/"legacy") + rollback(folder/"rollback")
    try:
        checksum, filename = regular(Path(str(zip_path)+".sha256")).read_text(encoding="utf-8-sig").split()
        require(filename == zip_path.name, "checksum filename")
    except (OSError, ValueError, IndexError):
        checksum = ""
    gaps += package(zip_path, version, checksum, strict=True)
    gaps += release_manifest(zip_path, version, checksum)
    for item in ("005", "006", "007", "008", "009", "quality", "window", "game", "broadcast", "install",
                 "upgrade", "signature", "startup"):
        gaps += stage(folder, item, revision, checksum)
    return gaps


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("output", type=Path)
    parser.add_argument("--revision", required=True)
    parser.add_argument("--drills", action="store_true")
    args = parser.parse_args()
    gaps = (drills if args.drills else gate)(ROOT, args.revision)
    args.output.write_text(json.dumps(dict(revision=args.revision, violations=gaps, authorized=False,
        scope="drills" if args.drills else "gate"), ensure_ascii=False, indent=2), encoding="utf8")
    print(f"{len(gaps)} gaps: {args.output}")
    raise SystemExit(int(bool(gaps)))
