"""Verified map profiles and target manifests for the existing overwrite transaction."""

import hashlib
import json
import os
import re
import shutil
import tempfile
from datetime import datetime, timezone
from pathlib import Path

from original_snapshot import file_hash
from workbench_drafts import saved_path, write_json
from workbench_scene import verify_scene_archive

REQUIRED = {"0000/Map.bin","0000/MapEx.bin","0010_SC/fixdataex.s14"} | {
    "0002/FieldEditor4.rdb"+suffix for suffix in ("",".bin",".bin14",".bin14_0")
}
OPTIONAL_SCENE = {"0002/KIDSSystemResource.rdb"+suffix for suffix in ("",".bin",".bin14")}
SCENARIO = re.compile(r"0010_SC/scedaex\d{2,3}\.s14", re.IGNORECASE)
HASH = re.compile(r"[a-fA-F\d]{64}", re.ASCII)


class MissingBaseline(ValueError):
    def __init__(self, paths):
        self.paths = sorted(paths)
        super().__init__("下列文件缺少原始备份，请先补存当前文件：" + "、".join(self.paths))


def target_key(root):
    return hashlib.sha256(str(root).casefold().encode("utf-8")).hexdigest()[:20]


def profile_path(directory, name):
    saved_path(directory,name)
    if name.startswith("_"):
        raise ValueError("地图方案名称不能以下划线开头")
    return inside(directory, name)


def inside(directory, relative):
    root = directory.resolve()
    path = directory / relative
    if path.resolve() != root / relative or (directory.exists() and directory.is_symlink()):
        raise ValueError(f"地图文件路径出现联接或重定向：{relative}")
    return path


def validate_hashes(hashes, complete=True, scene_atomic=False):
    if (not isinstance(hashes,dict) or (complete and REQUIRED-hashes.keys()) or
            len(hashes)>len(REQUIRED)+len(OPTIONAL_SCENE)+199 or len({rel.casefold() for rel in hashes})!=len(hashes)):
        raise ValueError("地图文件清单缺项或重复")
    for rel, expected in hashes.items():
        if (rel not in REQUIRED | OPTIONAL_SCENE and not SCENARIO.fullmatch(rel)) or not isinstance(expected,str) or not HASH.fullmatch(expected):
            raise ValueError(f"地图文件清单含无效条目：{rel}")
    if scene_atomic and OPTIONAL_SCENE & hashes.keys() and OPTIONAL_SCENE - hashes.keys():
        raise ValueError("KIDS 场景索引、.bin 与 .bin14 须作为完整的一组")
    return {rel: expected.upper() for rel,expected in hashes.items()}


def verify_files(directory, hashes, label):
    for rel, expected in hashes.items():
        path = inside(directory, rel)
        if not path.is_file() or file_hash(path).upper() != expected.upper():
            raise ValueError(f"{label}哈希不一致：{rel}")


def json_object(path):
    payload = json.loads(path.read_text(encoding="utf-8"))
    if not isinstance(payload,dict):
        raise ValueError("地图方案元数据格式无效")
    return payload


def read_profile(directory, target, *, verify=True):
    profile=json_object(inside(directory,"profile.json"))
    if profile.get("version") != 1 or profile.get("game") != str(target) or profile.get("name") != directory.name:
        raise ValueError("该方案对应其他游戏目录或未支持的格式")
    if "projection" in profile:
        validate_projection(profile["projection"])
    hashes=validate_hashes(profile["sha256"],scene_atomic=True)
    if verify:
        verify_files(directory,hashes,"方案文件")
        if OPTIONAL_SCENE <= hashes.keys():
            verify_scene_archive(directory)
    return profile, hashes


def create_profile(path, name, target, scenarios, notes=""):
    manifest=json_object(inside(path,"修改记录.json"))
    hashes=validate_hashes(manifest["output_hashes"],scene_atomic=True)
    verify_files(path,hashes,"生成地图")
    if OPTIONAL_SCENE <= hashes.keys():
        verify_scene_archive(path)
    metadata=dict(version=1,name=name,game=str(target),notes=notes,scenarios=scenarios,
                  sha256=hashes,created=datetime.now(timezone.utc).isoformat())
    projection=manifest.get("projection")
    if projection is not None:
        metadata["projection"]=validate_projection(projection)
    write_json(path/"profile.json",metadata,False)


def validate_projection(projection):
    if projection not in ("native-full","legacy-affine"):
        raise ValueError("地图方案保存了未支持的坐标基准")
    return projection


def baseline_hashes(project):
    root = project.original
    if root == project.source_game:
        raise ValueError("尚未配置已验证的原始地图备份")
    manifest = json_object(inside(root,"原始地图.json"))
    if manifest.get("source") != str(project.source_game):
        raise ValueError("原始地图备份对应其他游戏目录")
    hashes = manifest["sha256"]
    selected = {rel:sha for rel,sha in hashes.items() if rel in REQUIRED | OPTIONAL_SCENE or SCENARIO.fullmatch(rel)}
    return validate_hashes(selected)


def require_baseline(project, paths):
    baseline = baseline_hashes(project)
    missing = set(paths) - baseline.keys()
    if missing:
        raise MissingBaseline(missing)
    verify_files(project.original, {rel:baseline[rel] for rel in paths}, "原始备份")
    if OPTIONAL_SCENE <= set(paths):
        verify_scene_archive(project.original)
    return baseline


def review_revision(game, action, rows):
    normalized = json.dumps([str(game),action,rows],sort_keys=True,ensure_ascii=False)
    return hashlib.sha256(normalized.encode("utf-8")).hexdigest()


def legacy_restore_review(project):
    """List actual differences without taking ownership of unrelated changes."""
    baseline = baseline_hashes(project)
    rows = []
    for path, original in sorted(baseline.items()):
        current_file = inside(project.source_game,path)
        kind = "core" if path in REQUIRED else "scenario" if SCENARIO.fullmatch(path) else "scene"
        if not current_file.is_file():
            if kind=="core":
                raise ValueError(f"当前游戏缺少原始地图所需文件：{path}")
            continue
        current = file_hash(current_file).upper()
        if current != original:
            rows.append(dict(path=path,kind=kind,current=current,original=original))
    return rows,review_revision(project.source_game,"restore",rows)


def baseline_migration_review(project, paths, active):
    if not isinstance(paths,list) or not paths or any(not isinstance(path,str) for path in paths):
        raise ValueError("请选择要补存原件的文件")
    if len(paths)!=len(set(paths)):
        raise ValueError("备份文件列表含重复项")
    validate_hashes(dict.fromkeys(paths,"0"*64),complete=False)
    baseline = baseline_hashes(project)
    active_hashes = active["sha256"] if active else {}
    if OPTIONAL_SCENE.intersection(paths):
        missing_scene = OPTIONAL_SCENE - baseline.keys()
        if not missing_scene <= set(paths):
            raise MissingBaseline(missing_scene)
        present_scene = OPTIONAL_SCENE & baseline.keys()
        expected = {rel:baseline[rel] for rel in present_scene}
        verify_files(project.original,expected,"原始场景备份")
        verify_files(project.source_game,expected,"已备份的当前场景")
        verify_scene_archive(project.source_game)
    rows = []
    for path in sorted(paths):
        if path in baseline:
            raise ValueError(f"已有原始备份，无需重复补存：{path}")
        if path in active_hashes:
            raise ValueError(f"已安装的地图方案曾覆盖此文件。需要从原始来源恢复备份，不能采用当前文件：{path}")
        current_file = inside(project.source_game,path)
        if not current_file.is_file() or project.file_version(current_file)!=project.source_versions.get(current_file):
            raise ValueError(f"游戏文件在打开后发生变化，请重新读取地图：{path}")
        current = file_hash(current_file).upper()
        rows.append(dict(path=path,current=current))
    return rows,review_revision(project.source_game,"baseline-add",rows)


def extend_baseline(project, rows):
    target_root = project.original
    manifest = inside(target_root,"原始地图.json")
    metadata = json_object(manifest)
    created = {}
    try:
        for row in rows:
            rel,expected = row["path"],row["current"]
            target = inside(target_root,rel)
            source = inside(project.source_game,rel)
            if rel in metadata["sha256"]:
                raise ValueError(f"原始备份已由其他会话补存，请重新核对：{rel}")
            target.parent.mkdir(parents=True,exist_ok=True)
            if not target.exists():
                with tempfile.NamedTemporaryFile(dir=target.parent, delete=False) as stream:
                    temporary = Path(stream.name)
                    try:
                        with source.open("rb") as content:
                            shutil.copyfileobj(content,stream)
                        stream.flush()
                        os.fsync(stream.fileno())
                        stream.close()
                        if file_hash(temporary).upper()!=expected or file_hash(source).upper()!=expected:
                            raise ValueError(f"待补存文件已发生变化：{rel}")
                        os.link(temporary,target)
                        created[target]=expected
                    finally:
                        stream.close()
                        temporary.unlink(missing_ok=True)
            if file_hash(target).upper()!=expected or file_hash(source).upper()!=expected:
                raise ValueError(f"补存备份的字节与已确认摘要不一致：{rel}")
            metadata["sha256"][rel]=expected
        if any(row["path"] in OPTIONAL_SCENE for row in rows):
            verify_files(target_root,{rel:metadata["sha256"][rel] for rel in OPTIONAL_SCENE},"补存场景")
            verify_scene_archive(target_root)
        write_json(manifest,metadata,True)
    except (ValueError,OSError,TypeError,KeyError):
        for target, expected in created.items():
            if target.is_file() and file_hash(target).upper()==expected:
                target.unlink()
        raise
    return [row["path"] for row in rows]


def active_path(directory,target):
    return inside(directory, f"_active/{target_key(target)}/profile-active.json")


def read_active(path,target):
    if not path.exists():
        return None
    active=json_object(path)
    if active.get("version") != 1 or active.get("game") != str(target) or not isinstance(active.get("name"),str):
        raise ValueError("当前地图方案记录损坏")
    active["sha256"]=validate_hashes(active["sha256"])
    if "projection" in active:
        validate_projection(active["projection"])
    return active
