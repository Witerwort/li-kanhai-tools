"""Nearest-rank P95 in milliseconds. Never treat an offline workload as a UI measurement."""
import argparse
import json
import math
from pathlib import Path
import re
from time import perf_counter_ns

LIMITS = {"cold": (30, 3000), "page": (100, 200), "search": (100, 100), "sort": (100, 100)}
FAULTS = ("disconnect", "exit", "locked", "map")


def measure(action, count):
    """Adapter must return only after the required result/frame is observable."""
    times = []
    for n in range(count):
        start = perf_counter_ns()
        action(n)
        times.append((perf_counter_ns() - start) / 1e6)
    return times


def summary(samples):
    result = {}
    for key, values in samples.items():
        if not isinstance(values, list) or not values or not all(
                type(n) in (int, float) and math.isfinite(n) and n > 0 for n in values):
            continue
        ordered = sorted(values)
        result[key] = {"count": len(values), "p95": ordered[math.ceil(len(values)*.95)-1], "max": ordered[-1]}
    return result


def assess(report, revision):
    gaps = []
    if not re.fullmatch("[0-9A-Fa-f]{64}", revision or "") or str(report.get("revision")).lower() != revision.lower():
        gaps.append("revision")
    for key, value in dict(configuration="Release", arch="x64", mode="ui", rows=10000).items():
        if report.get(key) != value:
            gaps.append(key)
    for key in ("device", "cache"):
        if not isinstance(report.get(key), str) or not report[key].strip():
            gaps.append(key)
    if type(report.get("dpi")) is not int or report["dpi"] <= 0:
        gaps.append("dpi")
    stats = summary(report.get("samples", {}))
    for key, (count, limit) in LIMITS.items():
        if key not in stats or stats[key]["count"] != count or stats[key]["p95"] > limit:
            gaps.append(key)
    for key in FAULTS:
        fault = report.get("faults", {}).get(key, {})
        if fault.get("recovered") is not True or any(type(fault.get(k)) is not int or fault[k] != 0
                for k in ("subscriptions", "handles", "children", "stale")):
            gaps.append(key)
    return gaps


if __name__ == "__main__":
    cli = argparse.ArgumentParser()
    cli.add_argument("input", type=Path)
    cli.add_argument("output", type=Path)
    cli.add_argument("--revision", required=True)
    args = cli.parse_args()
    report = json.loads(args.input.read_text(encoding="utf-8-sig"))
    gaps = assess(report, args.revision)
    result = dict(revision=report.get("revision"), mode=report.get("mode"), violations=gaps,
                  metrics=summary(report.get("samples", {})), evidence=report)
    args.output.write_text(json.dumps(result, indent=2, ensure_ascii=False), encoding="utf8")
    print(f"{result['mode']}, {len(gaps)} gaps: {args.output}")
    raise SystemExit(int(bool(gaps)))
