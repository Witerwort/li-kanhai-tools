"""Check physical source ownership using evaluated MSBuild items."""
import argparse
import json
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[1]
PROJECTS = ("Contracts/Kanhai.Contracts.csproj", "LiKanhaiTools.csproj", "Modules/Kanhai.Application.csproj",
            "Infrastructure/Kanhai.Infrastructure.csproj", "Modules/Domain/Kanhai.Domain.csproj")


def inventory(candidate=False):
    """Keep the historical candidate keyword for callers. All evaluations use the default build."""
    owners = {}
    combined = {"Compile": [], "Content": [], "Page": []}
    for project in PROJECTS:
        raw = subprocess.check_output(
            ["dotnet", "msbuild", project, "-nologo", "-getItem:Compile,Content,Page"],
            cwd=ROOT).decode("utf-8-sig")
        items = json.loads(raw[raw.index("{"):])["Items"]
        for kind, group in items.items():
            for item in group:
                item["OwningProject"] = project
                combined[kind].append(item)
                if kind != "Compile":
                    continue
                path = Path(item["FullPath"]).resolve(strict=True)
                if path.is_relative_to(ROOT/"specs") or path.suffix.lower() != ".cs":
                    raise ValueError(f"Non-production compile input in {project}: {path}")
                if path in owners:
                    raise ValueError(f"{path} compiled in both {owners[path]} and {project}")
                owners[path] = project
        print(f"{project}  {len(items['Compile'])} C#")
    local = {f.resolve() for f in ROOT.rglob("*.cs")
             if not {"obj", "bin", "tests", "outputs", ".agents", ".specify"}.intersection(f.relative_to(ROOT).parts)}
    if local - owners.keys():
        raise ValueError(f"Source missing from build {local - owners.keys()}")
    external = [p for p in owners if not p.is_relative_to(ROOT)]
    if len(external) != 5:
        raise ValueError(f"Review linked sources {external}")
    print(f"PASS {len(owners)} unique sources, {len(external)} linked")
    return {"Items": combined}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--json", type=Path)
    args = parser.parse_args()
    result = inventory()
    if args.json:
        args.json.write_text(json.dumps(result, ensure_ascii=False), encoding="utf-8")
