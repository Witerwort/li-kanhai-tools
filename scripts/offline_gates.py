"""Preflight specific missing 005 fixtures. Only --run executes a console test."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import shutil
import sqlite3
import stat
import subprocess
import tempfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
WORKSPACE = ROOT.parents[1] if ROOT.parts[-2:] == ("tools", "kanhai") else ROOT
VERSION = ET.parse(ROOT / "src/LiKanhaiTools.csproj").findtext("PropertyGroup/Version")
CHECKS = WORKSPACE / "outputs/dev/栗子看海工具" / VERSION / "checks"
FIXTURES = CHECKS / "fixtures"
ORIGINAL = ROOT / "src/gate-assets/original/0010_SC/fixdataex.s14"
OLD = FIXTURES / "war-record-monitor/.cmp-new/src.sqlite3"


def verify_path(path, file=True):
    current = WORKSPACE
    for part in path.relative_to(WORKSPACE).parts:
        if part == "..":
            raise ValueError("outside workspace")
        current /= part
        info = current.lstat()
        if getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT or stat.S_ISLNK(info.st_mode):
            raise ValueError("links are not accepted")
    if file and (not stat.S_ISREG(info.st_mode) or info.st_nlink != 1):
        raise ValueError("expected an independent file")


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def preflight(gate, fixture):
    prefix = "region-permission" if gate == "region" else "old-records"
    if fixture is not None and not re.fullmatch(prefix + r"-[0-9a-fA-F]{32}", fixture):
        raise ValueError(f"expected {prefix}-<32 hex digits>")
    if gate == "region":
        if not fixture:
            raise ValueError("provide --fixture region-permission-<32 hex digits>")
        file = FIXTURES / fixture / "deny-new-files/fixdataex.s14"
        verify_path(file)
        verify_path(ORIGINAL)
        if digest(file) != digest(ORIGINAL) or list(file.parent.iterdir()) != [file]:
            raise ValueError("expected a fresh, unmodified, isolated region fixture")
        # No permission changes or write probes during preflight.
        acl = """
        $ErrorActionPreference='Stop'
        $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User
        $rules=(Get-Acl -LiteralPath $env:KANHAI_CHECK_DIR).GetAccessRules($true,$false,$sid.GetType())
        foreach ($rule in $rules) {
            if ($rule.IdentityReference -eq $sid -and $rule.AccessControlType -eq 'Deny' -and
                $rule.PropagationFlags -eq 'None' -and $rule.FileSystemRights.HasFlag(
                    [Security.AccessControl.FileSystemRights]::CreateFiles)) {exit 0}
        }
        exit 3
        """
        result = subprocess.run(["pwsh", "-NoProfile", "-NonInteractive", "-Command", acl],
                                env=dict(os.environ, KANHAI_CHECK_DIR=str(file.parent)), capture_output=True)
        if result.returncode:
            raise ValueError("missing or unverifiable explicit Deny CreateFiles")
    else:
        file = FIXTURES / fixture / "src.sqlite3" if fixture else OLD
        verify_path(file)
        if any(Path(str(file) + suffix).exists() for suffix in ("-wal", "-journal", "-shm")):
            raise ValueError("expected a standalone historical snapshot")
        db = sqlite3.connect(file.as_uri() + "?mode=ro&immutable=1", uri=True)
        try:
            counts = db.execute("""SELECT
              (SELECT count(*) FROM game_logs WHERE campaign_id=1),
              (SELECT count(*) FROM events WHERE campaign_id=1 AND kind='city_owner_changed'),
              (SELECT count(*) FROM battle_events WHERE kind='city_fall')""").fetchone()
            if counts[0] <= 100 or counts[1:] != (5, 5):
                raise ValueError("historical replay input does not match the original scale")
        finally:
            db.close()
    return file


def verify_history_source(file, approved):
    verify_path(file)
    if any(os.path.lexists(str(file) + suffix) for suffix in ("-wal", "-journal", "-shm")):
        raise ValueError("expected a standalone history fixture")
    info = file.stat()
    if digest(file) != approved:
        raise ValueError("history source does not match the approved digest")
    return info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns


def history_profile(file):
    db = sqlite3.connect(file.as_uri() + "?mode=ro&immutable=1", uri=True)
    try:
        db.execute("PRAGMA trusted_schema=OFF")
        if db.execute("PRAGMA quick_check").fetchall() != [("ok",)]:
            raise ValueError("history failed quick_check")
        tables = {row[0] for row in db.execute("SELECT name FROM sqlite_schema WHERE type='table'")}
        required = {"campaigns", "battle_events", "entities", "events", "siege_damage_observations",
                    "battle_units", "battle_participants"}
        if not required <= tables:
            raise ValueError("history missing tables: " + ", ".join(sorted(required - tables)))
        db.execute("SELECT id,name,created_at FROM campaigns LIMIT 0")
        db.execute("""SELECT id,campaign_id,kind,observed_at,city_id,actor_id,target_id,new_force_id,
                      evidence,source_state_event_id FROM battle_events LIMIT 0""")
        db.execute("SELECT campaign_id,kind,name,entity_id FROM entities LIMIT 0")
        db.execute("SELECT campaign_id FROM events LIMIT 0")
        db.execute("SELECT campaign_id,kind FROM siege_damage_observations LIMIT 0")
        db.execute("SELECT battle_event_id FROM battle_units LIMIT 0")
        db.execute("SELECT battle_event_id FROM battle_participants LIMIT 0")
        if not db.execute("""SELECT c.id FROM campaigns c JOIN battle_events b ON b.campaign_id=c.id
                              GROUP BY c.id HAVING count(*) >= 2 LIMIT 1""").fetchone():
            raise ValueError("need one campaign with at least two battle events for replay")
        # The legacy counts identify a replay profile, not the supported schema.
        if not {"game_logs", "events"} <= tables:
            return "not-comparable"
        try:
            counts = db.execute("""SELECT
              (SELECT count(*) FROM game_logs WHERE campaign_id=1),
              (SELECT count(*) FROM events WHERE campaign_id=1 AND kind='city_owner_changed'),
              (SELECT count(*) FROM battle_events WHERE kind='city_fall')""").fetchone()
        except sqlite3.OperationalError:
            return "not-comparable"
        if counts[0] <= 100 or counts[1:] != (5, 5):
            return "differs"
        try:
            known = db.execute("""SELECT count(DISTINCT id) FROM events
                WHERE campaign_id=1 AND kind='city_owner_changed' AND id IN (780, 2145)""").fetchone()[0]
        except sqlite3.OperationalError:
            return "not-comparable"
        return "matches-selected-features" if known == 2 else "differs"
    finally:
        db.close()


def history_gate(args):
    if not args.fixture or not args.source_kind or not args.approved_sha256:
        raise ValueError("history requires fixture, source kind and approved digest")
    file = FIXTURES / args.fixture / "src.sqlite3"
    approved = args.approved_sha256.lower()
    reference = (args.reference_sha256 or "").lower()
    original = verify_history_source(file, approved)
    try:
        profile = history_profile(file)
        identity = "unknown" if not reference else ("same" if reference == approved else "different")
        print(f"source_kind={args.source_kind} sha256={approved} reference_sha256={reference or 'unknown'} "
              f"identity={identity} legacy_profile={profile} provenance=requires-independent-review")
        if identity == "same":
            raise ValueError("identical to the supplied reference")
        if not args.run:
            print("READY (not executed)", file.relative_to(WORKSPACE), "attempt only; compatibility unverified")
            return 0
        result = execute(args.gate, args.fixture, file, approved)
    finally:
        if verify_history_source(file, approved) != original:
            raise ValueError("history source replaced or modified")
        print("Source rechecked:", approved)
    if result == 0:
        print("PASS isolated replay only; historical acceptance requires independent evidence")
    return result


def execute(gate, fixture, file, approved=None):
    verify_path(FIXTURES, file=False)
    work = Path(tempfile.mkdtemp(prefix="gate-", dir=FIXTURES))
    print("Logs:", work)
    project = {"region": "RegionPermission", "records": "NativeCaptureDerive",
               "records-history": "NativeRecordInteractive"}[gate]
    cache = os.getenv("NUGET_PACKAGES") or str(Path.home() / ".nuget/packages")
    env = dict(os.environ, DOTNET_CLI_HOME=str(CHECKS / "dotnet"), DOTNET_CLI_TELEMETRY_OPTOUT="1",
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1", NUGET_PACKAGES=cache,
               KANHAI_DERIVE_TMP=str(work), HTTP_PROXY="http://127.0.0.1:0",
               HTTPS_PROXY="http://127.0.0.1:0", ALL_PROXY="http://127.0.0.1:0", NO_PROXY="")
    env.pop("KANHAI_OLD_DB", None)
    project_path = ROOT / "tests" / project / (project + ".csproj")
    with (work / "build.log").open("wb") as log:
        subprocess.run(["dotnet", "build", project_path, "-m:1", "--artifacts-path", CHECKS, "-v:q",
                        "-p:UseSharedCompilation=false", "-p:NuGetAudit=false", "-p:RestoreSources=" + cache],
                       check=True, cwd=work, env=env, stdout=log, stderr=subprocess.STDOUT)
    if gate == "records-history":
        verify_history_source(file, approved)
    else:
        preflight(gate, fixture)
    cmd = ["dotnet", CHECKS / "bin" / project / "debug" / (project + ".dll")]
    if gate == "records-history":
        copy = work / "work.sqlite3"
        with file.open("rb") as source, copy.open("xb") as target:
            shutil.copyfileobj(source, target)
        verify_history_source(copy, approved)
        verify_history_source(file, approved)
        env["KANHAI_HISTORY_COPY_SHA256"] = approved
        cmd.extend(["--records-history", copy])
    elif gate == "records":
        before = digest(file)
        copy = work / "src.sqlite3"
        shutil.copyfile(file, copy)
        if digest(copy) != before:
            raise ValueError("snapshot changed while copying")
        env["KANHAI_OLD_DB"] = str(copy)
    else:
        cmd.append(file)
    result = subprocess.run(cmd, cwd=work, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    (work / "run.log").write_bytes(result.stdout)
    if gate == "records" and (digest(file) != before or digest(copy) != before):
        raise ValueError("replay changed input")
    lines = result.stdout.decode("utf-8", "replace").rstrip().splitlines()
    last = lines[-1] if lines else ""
    success = last == "PASS region permission" if gate == "region" else (
        last.startswith("PASS: ") and last.endswith("旧库回放/临时库落库 全部通过"))
    if gate == "records-history":
        success = last == "PASS records-history"
    if result.returncode or not success or b"FAIL" in result.stdout:
        print("FAIL", project, "exit", result.returncode)
        return result.returncode or 1
    if gate != "records-history":
        print("PASS", project)
    return 0


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("gate", choices=("region", "records", "records-history"))
    parser.add_argument("--fixture", help="approved test copy in checks/fixtures, directory name only")
    parser.add_argument("--run", action="store_true")
    parser.add_argument("--source-kind", choices=("historical", "synthetic"))
    parser.add_argument("--approved-sha256")
    parser.add_argument("--reference-sha256")
    args = parser.parse_args()
    if args.gate != "records-history" and any(x is not None for x in
            (args.source_kind, args.approved_sha256, args.reference_sha256)):
        parser.error("history options require records-history")
    for value in (args.approved_sha256, args.reference_sha256):
        if value is not None and not re.fullmatch("[0-9a-fA-F]{64}", value):
            parser.error("expected SHA-256 in hex")
    prefix = "region-permission" if args.gate == "region" else "old-records"
    if args.fixture is not None and not re.fullmatch(prefix + r"-[0-9a-fA-F]{32}", args.fixture):
        parser.error(f"expected {prefix}-<32 hex digits>")
    try:
        if args.gate == "records-history":
            return history_gate(args)
        file = preflight(args.gate, args.fixture)
        if not args.run:
            print("READY (not executed)", file.relative_to(WORKSPACE))
            return 0
        return execute(args.gate, args.fixture, file)
    except (OSError, ValueError, sqlite3.Error, subprocess.CalledProcessError) as error:
        print("BLOCKED", args.gate, error if isinstance(error, ValueError) else type(error).__name__)
        return 3


if __name__ == "__main__":
    raise SystemExit(main())
