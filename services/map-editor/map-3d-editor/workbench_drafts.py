"""Versioned workbench project storage. Validate a document before replacing live state."""

import hashlib
import json
import math
import os
import re
import tempfile
from datetime import datetime, timezone


SUFFIX = ".kanhai-map.json"


def project_source(project):
    return dict(game=str(project.source_game), original=project.restore_original,
                map=hashlib.sha256(project.map + project.mapex + project.shared).hexdigest().upper())


def saved_path(directory, name):
    if not isinstance(name, str) or not re.fullmatch(r"[\w\-]{1,64}", name):
        raise ValueError("工程名称只能包含汉字、字母、数字、下划线和短横线")
    if re.fullmatch(r"CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9]", name, re.IGNORECASE):
        raise ValueError("工程名称是系统保留名称")
    return directory / f"{name}{SUFFIX}"


def autosave_path(directory, project):
    key = hashlib.sha256(str(project.source_game).casefold().encode("utf-8")).hexdigest()[:20]
    source=project_source(project)
    baseline=("original-" if source["original"] else "installed-")+source["map"][:20]
    return directory / ".recovery" / key / baseline / f".autosave{SUFFIX}"


def read_json(path):
    if path.is_symlink() or path.resolve().parent != path.parent.resolve():
        raise ValueError("工程文件路径无效")
    return json.loads(path.read_text(encoding="utf-8"))


def write_json(path, data, overwrite):
    path.parent.mkdir(parents=True, exist_ok=True)
    if path.is_symlink():
        raise ValueError("工程文件不能指向其他位置")
    with tempfile.NamedTemporaryFile("w", encoding="utf-8", dir=path.parent, delete=False) as stream:
        temporary = type(path)(stream.name)
        try:
            json.dump(data, stream, ensure_ascii=False, allow_nan=False)
            stream.flush()
            os.fsync(stream.fileno())
            stream.close()
            if overwrite:
                os.replace(temporary, path)
            else:
                try:
                    os.link(temporary, path)
                except FileExistsError as exc:
                    raise ValueError("同名工程已存在，请打开后覆盖或另选名称") from exc
        finally:
            stream.close()
            temporary.unlink(missing_ok=True)


def integer(value, lower, upper):
    if type(value) is not int or not lower <= value <= upper:
        raise ValueError(f"工程包含超出范围 {lower} 至 {upper} 的整数")
    return value


def number(value, lower, upper):
    if type(value) not in (int, float) or not math.isfinite(value) or not lower <= value <= upper:
        raise ValueError(f"工程包含超出范围 {lower} 至 {upper} 的数值")
    return value


def scenario_ids(value):
    if not isinstance(value, list) or len(value) > 199:
        raise ValueError("剧本列表无效")
    return sorted({integer(item, 0, 198) for item in value})


def settings(payload):
    alignment = payload.get("alignment", [0, 0])
    if not isinstance(alignment, list) or len(alignment) != 2:
        raise ValueError("工程对齐参数无效")
    scenarios = scenario_ids(payload.get("scenarios", [payload.get("scenario", 1)]))
    return dict(alignment=[number(value, -80, 80) for value in alignment],
                scenario=scenarios[0] if scenarios else 1, scenarios=scenarios)


def draft_payload(project, body, name):
    return dict(version=2, source=project_source(project), name=name,
                projection="native-full" if project.field_grid is not None else "legacy-affine",
                edits=list(project.edits.values()), siteTiles=list(project.site_tiles.values()),
                sites=project.site_edits, cities=project.city_edits, links=project.link_edits,
                layoutOnly=project.layout_only, heightStrokes=project.height_strokes, **settings(body))


def validate_draft(payload, project):
    if payload.get("version") not in (1, 2) or payload.get("source") != project_source(project):
        raise ValueError("工程对应的地图基线不同，请先打开原游戏目录及相同地图版本")
    options = settings(payload)
    if "projection" in payload:
        if payload["projection"] not in ("native-full","legacy-affine"):
            raise ValueError("工程使用未知的地图对齐方式")
        options["projection"] = payload["projection"]
    states = {}
    for name, key in (("site_tiles", "siteTiles"), ("edits", "edits")):
        cells = {}
        for cell in payload[key]:
            x, y = integer(cell["x"], 0, 219), integer(cell["y"], 0, 219)
            if (x, y) in cells or not set(cell) <= {"x", "y", "terrain", "area", "material", "palette", "heightDelta"}:
                raise ValueError("工程包含重复格点或未知的地图字段")
            for field, maximum in (("terrain", 24), ("area", 500), ("material", 24), ("palette", 255)):
                if field in cell:
                    integer(cell[field], 0, maximum)
            if "heightDelta" in cell:
                number(cell["heightDelta"], -500, 500)
            if name == "edits":
                special = (15, 16, 17, 18)
                tile = project.tile(x, y)
                base_protected = any(tile[field] in special for field in ("terrain", "mapexTerrain", "sharedTerrain"))
                structural = states["site_tiles"].get((x, y), {})
                # An older brush can remain underneath a newer facility.
                # Only the loaded project's structural edits may mask it.
                if cell.get("terrain") in special or (base_protected and "terrain" not in structural):
                    raise ValueError("工程普通画笔覆盖了受保护的设施")
            cells[x, y] = cell
        states[name] = cells

    for name, key, maximum in (("site_edits", "sites", 500), ("city_edits", "cities", 500),
                               ("link_edits", "links", 51)):
        mapping = {}
        for raw_key, value in payload[key].items():
            item = integer(int(raw_key), 1, maximum)
            if item in mapping:
                raise ValueError("工程含重复据点编号")
            if name == "city_edits":
                integer(value, 1, 51)
            elif name == "link_edits":
                if not isinstance(value, list) or len(value) > 11 or len(set(value)) != len(value):
                    raise ValueError("工程的城市对连接超限或重复")
                for peer in value:
                    integer(peer, 1, 61)
            elif value is not None:
                if integer(value["id"], 1, 500) != item or value["kind"] not in (15, 16, 17, 18):
                    raise ValueError("工程据点编号或类型无效")
                limit = 3 if value["kind"] in (16, 17) else 17
                if not isinstance(value["name"], str) or not value["name"] or "\0" in value["name"] or len(value["name"].encode("utf-16le")) > 2 * limit:
                    raise ValueError("工程据点名称无效")
                integer(value["city"], 1, 51)
                if len(value["center"]) != 2 or len(value["income"]) != 3:
                    raise ValueError("工程据点的坐标或基础值无效")
                for coordinate in value["center"]:
                    integer(coordinate, 0, 219)
                for income in value["income"]:
                    integer(income, 0, 65535)
                if value["kind"] in (16, 17):
                    integer(value["slot"], 1, 51 if value["kind"] == 16 else 10)
                if "initial" in value:
                    initial = value["initial"]
                    for scenario, owner in initial.get("owners", {}).items():
                        integer(int(scenario), 0, 198)
                        integer(owner, 0, 51)
                    integer(initial["durability"], 1, 65535)
            mapping[item] = value
        states[name] = mapping

    strokes = payload["heightStrokes"]
    if not isinstance(strokes, list):
        raise ValueError("工程笔触数据无效")
    for stroke in strokes:
        operation = stroke["operation"]
        if operation not in ("height", "smooth", "flatten", "minimum", "ramp"):
            raise ValueError("工程含未知高度工具")
        number(stroke["radius"], 3, 150)
        number(stroke["amount"], -500 if operation == "height" else 0, 500 if operation == "height" else 1)
        points = stroke["points"]
        if not isinstance(points, list) or not 1 <= len(points) <= 48400:
            raise ValueError("工程笔触坐标数量无效")
        if operation == "ramp" and (len(points) != 2 or points[0] == points[1]):
            raise ValueError("工程坡道起终点无效")
        for x, y in points:
            number(x, 0, 2048)
            number(y, 0, 2048)
        for field in {"flatten": ("target",), "minimum": ("target",),
                      "ramp": ("startHeight", "endHeight")}.get(operation, ()):
            number(stroke[field], 0, project.height_limit)
    if type(payload["layoutOnly"]) is not bool:
        raise ValueError("工程的设计模式标志无效")
    return (states, strokes, payload["layoutOnly"]), options


def draft_info(path, project):
    name = path.name.removesuffix(SUFFIX)
    try:
        payload = read_json(path)
        return dict(name=name, projectName=payload.get("name"), modified=datetime.fromtimestamp(
            path.stat().st_mtime, timezone.utc).isoformat(), tiles=len(payload["edits"]),
            sites=len(payload["sites"]), matches=payload.get("source") == project_source(project))
    except (ValueError, OSError, KeyError, TypeError, AttributeError) as exc:
        return dict(name=name, matches=False, error=str(exc))
