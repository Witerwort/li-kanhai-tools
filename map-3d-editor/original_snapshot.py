"""Persist the first opened map resources and verify them before reuse."""

import hashlib
import json
import shutil
import tempfile
from pathlib import Path


def file_hash(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024*1024), b""):
            digest.update(block)
    return digest.hexdigest()


def preserve_original(game, cache):
    game, cache = game.resolve(), cache.resolve()
    key = hashlib.sha256(str(game).casefold().encode("utf-8")).hexdigest()[:20]
    destination = cache / key
    cache.mkdir(parents=True, exist_ok=True)
    manifest = destination / "原始地图.json"
    if not manifest.exists():
        files = [game / rel for rel in ("0000/Map.bin", "0000/MapEx.bin", "0010_SC/fixdataex.s14")]
        files += sorted((game / "0002").glob("FieldEditor4.rdb*"))
        files += sorted((game / "0002").glob("KIDSSystemResource.rdb*"))
        files += sorted((game / "0010_SC").glob("scedaex*.s14"))
        with tempfile.TemporaryDirectory(prefix="original-", dir=cache) as folder:
            staged = Path(folder) / "map"
            staged.mkdir()
            hashes = {}
            for source in files:
                relative = source.relative_to(game)
                target = staged / relative
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(source, target)
                hashes[relative.as_posix()] = file_hash(target)
            (staged / manifest.name).write_text(
                json.dumps({"source": str(game), "sha256": hashes}, ensure_ascii=False, indent=2),
                encoding="utf-8")
            try:
                staged.rename(destination)
            except FileExistsError:
                if not manifest.exists():
                    raise
    metadata = json.loads(manifest.read_text(encoding="utf-8"))
    for relative, expected in metadata["sha256"].items():
        if file_hash(destination / relative) != expected:
            raise ValueError(f"原始地图副本校验失败，请检查 {relative}")
    return destination
