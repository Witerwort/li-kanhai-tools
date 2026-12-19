"""Offline Roslyn syntax metrics. No NuGet dependencies or checked-in assemblies."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile
from functools import lru_cache

ROOT = Path(__file__).resolve().parents[1]
# Shared by the generated Roslyn analyzer and the independent release report checks.
LIMITS = {"lines": 600, "length": 75, "complexity": 15, "nesting": 4, "duplicates": 3}
SDK = """<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <OutputType>Exe</OutputType><TargetFramework>net{major}.0</TargetFramework>
  <ImplicitUsings>enable</ImplicitUsings><NuGetAudit>false</NuGetAudit>
</PropertyGroup>
<ItemGroup>
  <Reference Include="Microsoft.CodeAnalysis" HintPath="$(MSBuildSDKsPath)/../Roslyn/bincore/Microsoft.CodeAnalysis.dll" />
  <Reference Include="Microsoft.CodeAnalysis.CSharp" HintPath="$(MSBuildSDKsPath)/../Roslyn/bincore/Microsoft.CodeAnalysis.CSharp.dll" />
</ItemGroup>
</Project>"""
_TEMP = []


@lru_cache(maxsize=1)
def analyzer():
    tmp = tempfile.TemporaryDirectory()
    _TEMP.append(tmp)
    folder = Path(tmp.name)
    env = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1",
               DOTNET_NOLOGO="1", DOTNET_CLI_HOME=tmp.name)
    version = subprocess.check_output(["dotnet", "--version"], cwd=folder, env=env).decode().splitlines()[-1]
    (folder/"Quality.csproj").write_text(SDK.format(major=int(version.split(".")[0])), encoding="utf8")
    source = Path(__file__).with_name("SourceQuality.cs.in").read_text(encoding="utf8")
    for metric, limit in LIMITS.items():
        source = source.replace(f"@{metric}@", str(limit))
    (folder/"Program.cs").write_text(source, encoding="utf8")
    build = subprocess.run(["dotnet", "build", "-o", "out", "-p:RestoreSources="+tmp.name,
                            "-p:UseSharedCompilation=false", "-v:q"], cwd=folder, env=env, stdout=subprocess.PIPE)
    if build.returncode:
        raise RuntimeError(build.stdout.decode(errors="replace"))
    return folder/"out"/"Quality.dll"


def analyze(files):
    raw = subprocess.check_output(["dotnet", str(analyzer())], input=json.dumps(files).encode())
    return json.loads(raw)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("report", type=Path)
    args = parser.parse_args()
    from check_sources import inventory
    paths = [Path(item["FullPath"]).resolve() for item in inventory()["Items"]["Compile"]]
    result = analyze({os.path.relpath(p, ROOT).replace(chr(92), "/"): p.read_text("utf-8-sig") for p in paths})
    args.report.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf8")
    print(f"{len(paths)} files, {result['duplicates']:.3f}% duplicates, {len(result['violations'])} findings: {args.report}")
    raise SystemExit(int(bool(result["violations"])))
