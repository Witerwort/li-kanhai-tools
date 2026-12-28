"""Fixed-slot geography and staged changes to the map's sites."""

import struct
import subprocess
import tempfile
from pathlib import Path

import numpy as np

REGION_BASE = 0x24B57
REGION_SIZE = 65
REGION_SLOTS = 500
CITY_BASE = 0x70F
CITY_SIZE = 53
SITE_TYPES = {15, 16, 17, 18}


def read_regions(shared, map_tiles):
    rows = []
    for index in range(REGION_SLOTS):
        offset = REGION_BASE + index * REGION_SIZE
        record = shared[offset:offset + REGION_SIZE]
        city, center = struct.unpack_from("<BH", record, 36)
        if city == 0 and center == 0:
            continue
        name = record[:36].decode("utf-16le").split("\0", 1)[0]
        if not name or not (1 <= city <= 51) or center >= 220 * 220:
            raise ValueError(f"地区记录 {index + 1} 无效")
        x, y = center % 220, center // 220
        kind = struct.unpack_from("<H", map_tiles, 4 + 16 * center + 4)[0]
        slot = city if kind == 16 else None
        if kind == 17:
            gates = [shared[0x11CE + i*40:0x11CE + i*40 + 8]
                     .decode("utf-16le").split("\0", 1)[0] for i in range(10)]
            slot = gates.index(name)+1 if name in gates else None
        rows.append(dict(id=index + 1, name=name, city=city, center=[x, y],
                         kind=kind if kind in SITE_TYPES else 15, slot=slot,
                         income=list(struct.unpack_from("<3H", record, 41))))
    return rows


def read_city_links(shared):
    return {city: list(filter(None, shared[CITY_BASE + (city - 1) * CITY_SIZE + 28:
                                           CITY_BASE + (city - 1) * CITY_SIZE + 39]))
            for city in range(1, 52)}


def read_region_links(shared, ids):
    return {region: [other for other in struct.unpack_from(
        "<8H", shared, REGION_BASE + (region - 1) * REGION_SIZE + 47) if other]
        for region in ids}


def write_region(shared, region_id, row):
    offset = REGION_BASE + (region_id - 1) * REGION_SIZE
    if row is None:
        shared[offset + 36:offset + 39] = bytes(3)
        shared[offset + 41:offset + 63] = bytes(22)
        return
    name = row["name"].encode("utf-16le")
    shared[offset:offset + 36] = name.ljust(36, b"\0")
    x, y = row["center"]
    struct.pack_into("<BH", shared, offset + 36, row["city"], y * 220 + x)


def write_city_links(shared, changes):
    for city, links in changes.items():
        offset = CITY_BASE + (city - 1) * CITY_SIZE + 28
        if shared[offset + 11] != city or len(links) > 11:
            raise ValueError(f"都市 {city} 的连接记录格式或容量不符")
        shared[offset:offset + 11] = bytes(links).ljust(11, b"\0")


def write_site_slots(shared, originals, changes, effective, link_edits):
    """Retain record identities while updating the active fixed city/gate slots."""
    slots = {}
    for region, row in changes.items():
        old = originals.get(region)
        if old and old["kind"] in (16,17):
            slots[(old["kind"],old["slot"])] = None
    for row in changes.values():
        if row and row["kind"] in (16,17):
            slots[(row["kind"],row["slot"])] = row
    for (kind, slot), row in slots.items():
        if slot is None:
            raise ValueError("据点缺少有效的固定槽编号")
        base, stride = (CITY_BASE,CITY_SIZE) if kind == 16 else (0x11CE,40)
        offset = base+(slot-1)*stride
        name = row["name"] if row else ""
        shared[offset:offset+8] = name.encode("utf-16le").ljust(8,b"\0")
        if row is None or row["id"] not in originals:
            shared[offset+28:offset+39] = bytes(11)
        if row is not None and row["id"] not in originals:
            shared[offset+8:offset+28] = bytes(20)
    write_city_links(shared, link_edits)
    if all(region in originals and row is not None for region, row in changes.items()):
        return
    active = {row["city"] if row["kind"]==16 else row["slot"]+51
              for row in effective.values() if row["kind"] in (16,17) and row["slot"] is not None}
    connections = {}
    for node in sorted(active):
        offset = CITY_BASE+(node-1)*CITY_SIZE if node<=51 else 0x11CE+(node-52)*40
        connections[node] = [item for item in shared[offset+28:offset+39] if item in active]
    for region,row in changes.items():
        if row and region not in originals and row["kind"]==17:
            node,city=row["slot"]+51,row["city"]
            connections[node]=[city]
            if node not in connections[city]:
                connections[city].append(node)
    for node, links in connections.items():
        if len(links)>11:
            raise ValueError(f"据点 {node} 的连接超过原版的 11 个记录槽")
        offset = CITY_BASE+(node-1)*CITY_SIZE if node<=51 else 0x11CE+(node-52)*40
        shared[offset+28:offset+39] = bytes(links).ljust(11,b"\0")


class RegionLinkCapacityError(ValueError):
    def __init__(self, conflicts, regions):
        self.conflicts = conflicts
        label = lambda key: regions[key]["name"]
        details = [
            f"{label(region)}（地区 {region}）有 {len(neighbors)} 条陆路邻接，最多 8 条。"
            f"相邻地区：{'、'.join(map(label, neighbors))}。"
            for region, neighbors in list(conflicts.items())[:3]
        ]
        if len(conflicts) > 3:
            details.append(f"另有 {len(conflicts) - 3} 个地区超限。")
        super().__init__("\n".join(details))


def region_link_changes(shared, before_map, after_map, active):
    """Update the land contacts changed by this edit, retaining other links."""
    def contacts(raw):
        tiles = np.frombuffer(raw, dtype="<u2", offset=4).reshape(220, 220, 8)
        area = tiles[:, :, 3]
        land = np.isin(tiles[:, :, 2], (1, 2, 3, 4, 5, 6, 8, 9, 11, 12, 15, 16, 17, 18))
        pairs = set()

        def collect(first, second):
            a, b = area[first], area[second]
            usable = land[first] & land[second] & (a != b) & (a != 0) & (b != 0)
            pairs.update((min(int(i), int(j)), max(int(i), int(j))) for i, j in zip(a[usable],b[usable]))

        collect(np.s_[:-1, :], np.s_[1:, :])
        collect(np.s_[:, :-1], np.s_[:, 1:])
        collect(np.s_[:-1, :-1:2], np.s_[1:, 1::2])
        collect(np.s_[1:, 1:-1:2], np.s_[:-1, 2::2])
        return pairs

    before, after = contacts(before_map), contacts(after_map)
    touched = {region for pair in before ^ after for region in pair}
    links = {}
    for region in active:
        start = REGION_BASE + (region-1)*REGION_SIZE + 47
        stored = [item for item in struct.unpack_from("<8H", shared, start) if item != 0]
        links[region] = [item for item in stored if item in active]
        if any(item not in active for item in stored):
            touched.add(region)
    for a,b in before-after:
        if a in links and b in links[a]:
            links[a].remove(b)
        if b in links and a in links[b]:
            links[b].remove(a)
    for a,b in sorted(after-before):
        if a not in links or b not in links:
            raise ValueError("府域边界引用无效的据点")
        if b not in links[a]:
            links[a].append(b)
        if a not in links[b]:
            links[b].append(a)
    return links, sorted(touched & links.keys())


def update_region_links(shared, before_map, after_map, active):
    links, affected = region_link_changes(shared, before_map, after_map, active)
    conflicts = {region: links[region] for region in affected if len(links[region]) > 8}
    if conflicts:
        raise RegionLinkCapacityError(conflicts, active)
    for region in affected:
        neighbors = links[region]
        offset = REGION_BASE + (region-1)*REGION_SIZE + 47
        struct.pack_into("<8H", shared, offset, *neighbors, *([0]*(8-len(neighbors))))


def region_link_preview(shared, before, after, active):
    working = bytearray(shared)
    update_region_links(working, before, after, active)
    return read_region_links(working, active)


def scenario_header(source):
    with source.open("rb") as stream:
        return parse_scenario_header(stream.read(0x2F2))


def parse_scenario_header(raw):
    if len(raw) < 0x2F2 or struct.unpack_from("<I", raw)[0] != 92 or raw[4:20] != b"SN14SCEXVER0001\0":
        raise ValueError("该剧本不符合已验证的 v92 文件格式")
    title = raw[0x1A6:0x1B8].decode("utf-16le").split("\0", 1)[0].strip()
    if not title:
        raise ValueError("剧本标题为空")
    return title


def run_scenario_codec(executable, workspace, mode, payload):
    input_path = workspace / "input"
    output_path = workspace / "output"
    input_path.write_bytes(payload)
    output_path.unlink(missing_ok=True)
    result = subprocess.run([str(executable), "--map-scenario-codec", mode,
                             str(input_path), str(output_path)], timeout=45,
                            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    if result.returncode or not output_path.exists():
        raise ValueError(f"剧本{mode}失败，请确认使用最新单文件工具")
    return output_path.read_bytes()


def scenario_forces(body):
    # §4 force records, §5 external-ID mapping, and §11 officers. Match
    # each link in both directions before presenting an assignable force.
    expected = {0x12A6:52,0x54E2:4,0x54E6:52,0x55BA:5,0xABE4:1651,0x9D0F9:11}
    if len(body) < 0x9D0FD or any(struct.unpack_from("<I",body,offset)[0] != value
                                 for offset,value in expected.items()):
        raise ValueError("剧本势力、军团或武将段不符合已验证格式")
    rulers = {}
    for person in range(1,1651):
        offset = 0xABE8 + person * 363
        if body[offset+0xD9] == 1:
            officer = struct.unpack_from("<H",body,offset+0xCE)[0]
            surname = body[offset:offset+18].decode("utf-16le").split("\0",1)[0]
            given = body[offset+18:offset+36].decode("utf-16le").split("\0",1)[0]
            rulers[officer] = (body[offset+0xD4], surname+given)
    forces = []
    for force in range(1,52):
        slot, valid, officer = struct.unpack_from("<BBH",body,0x54EA+force*4)
        if slot >= 52 or valid != 1 or not officer or officer not in rulers:
            continue
        current, name = rulers[officer]
        if current == force and name and struct.unpack_from("<H",body,0x12AA+slot*326)[0] == officer:
            forces.append(dict(id=force, name=name))
    return forces


def read_scenario_forces(executable, source, scratch):
    raw = source.read_bytes()
    parse_scenario_header(raw)
    with tempfile.TemporaryDirectory(prefix="scenario-", dir=scratch) as folder:
        return scenario_forces(run_scenario_codec(executable, Path(folder), "unpack", raw[0x2F2:]))


def edit_scenario_sites(executable, source, shared, originals, changes, prefectures, effective, scratch, scenario=None):
    """Update matching v92 objects and prefecture state for the chosen scenario."""
    header_size = 0x2F2
    raw = source.read_bytes()
    parse_scenario_header(raw)
    with tempfile.TemporaryDirectory(prefix="scenario-", dir=scratch) as folder:
        workspace = Path(folder)
        def codec(mode, payload):
            return run_scenario_codec(executable, workspace, mode, payload)

        body = bytearray(codec("unpack", raw[header_size:]))
        if len(body) < 0xABE4 or struct.unpack_from("<I", body, 0x6576)[0] != 3001:
            raise ValueError("剧本据点对象段与预期格式不同")
        if struct.unpack_from("<I", body, 0x55C6)[0] != 501:
            raise ValueError("剧本府域动态数据段与预期格式不同")
        original_body = bytes(body)
        for region, new in changes.items():
            old = originals.get(region)
            if (not old or old["kind"] not in (16,17) or
                    new is not None and new["center"] == old["center"]):
                continue
            slot = old["slot"]
            if slot is None:
                raise ValueError(f"无法定位 {old['name']} 的固定据点槽")
            object_id = slot if old["kind"]==16 else slot+51
            offset = 0x657A + object_id*6
            ox, oy = old["center"]
            current, current_kind = struct.unpack_from("<HB", body, offset)
            expected_kind = 1 if old["kind"]==16 else 2
            if current_kind != expected_kind or current != oy*220+ox:
                raise ValueError(f"所选剧本中的 {old['name']} 原位置与当前地图不一致")
            if new is None:
                body[offset:offset+6] = bytes(6)
                base, stride = (0xD12,23) if old["kind"]==16 else (0x11C6,20)
                dynamic = base+slot*stride
                body[dynamic:dynamic+18] = bytes(18)
                body[dynamic+19] = 1
        for region, row in changes.items():
            if row is None or row["kind"] not in (16,17):
                continue
            slot = row["slot"]
            object_id = slot if row["kind"]==16 else slot+51
            offset = 0x657A+object_id*6
            x,y = row["center"]
            if region in originals:
                if row["center"] != originals[region]["center"]:
                    struct.pack_into("<H",body,offset,y*220+x)
            else:
                occupied = struct.unpack_from("<HB",body,offset)
                if occupied[1] or occupied[0]:
                    raise ValueError(f"所选剧本的新增据点槽 {object_id} 已占用")
                source_region = struct.unpack_from("<H",shared,0x13DF+(y*220+x)*3)[0]
                source_city = next((item["city"] for item in originals.values() if item["id"]==source_region),0)
                if row["kind"] == 17:
                    source_city = row["city"]
                if not source_city:
                    raise ValueError("新增据点须位于已有都市圈内")
                origin = 0xD12+source_city*23
                source_owner = body[origin+2] if row["kind"]==17 else original_body[origin+2]
                district = body[0x657A+source_city*6+3] if row["kind"]==17 else original_body[0x657A+source_city*6+3]
                initial = row.get("initial", {})
                owner = initial.get("owners", {}).get(str(scenario))
                if owner is not None:
                    if owner == 0:
                        source_owner = district = 0
                    else:
                        if owner not in {force["id"] for force in scenario_forces(original_body)}:
                            raise ValueError(f"剧本中不存在开局势力 {owner}")
                        district = next((original_body[0x657A+city*6+3] for city in range(1,52)
                                         if original_body[0xD12+city*23+2] == owner
                                         and original_body[0xD12+city*23+19] == 0
                                         and original_body[0x657A+city*6+2] == 1
                                         and original_body[0x657A+city*6+3] != 0), None)
                        if district is None:
                            raise ValueError("指定势力在该剧本没有可沿用的现存军团")
                        source_owner = owner
                durability = initial.get("durability", 3000)
                base, stride = (0xD12,23) if row["kind"]==16 else (0x11C6,20)
                dynamic = base+slot*stride
                body[dynamic:dynamic+18] = bytes(18)
                body[dynamic+2] = source_owner
                body[dynamic+19] = 0
                struct.pack_into("<H",body,dynamic+16,durability)
                if row["kind"]==16:
                    body[dynamic+20:dynamic+23] = original_body[origin+20:origin+23]
                    body[dynamic+15] = original_body[origin+15]
                struct.pack_into("<HBBH",body,offset,y*220+x,
                                 1 if row["kind"]==16 else 2,district,durability)
        # Move the officer location references away from removed base slots.
        for region, row in changes.items():
            old = originals.get(region)
            if row is not None or not old or old["kind"] not in (16,17):
                continue
            target = next((-template for changed,template in prefectures if changed==region),0)
            target_city = next((area["city"] for area in effective if area["id"]==target),0)
            if not target_city or old["kind"]==16 and target_city==old["city"]:
                raise ValueError("删除都市需要有效的接收都市")
            if struct.unpack_from("<I",body,0xABE4)[0]!=1651:
                raise ValueError("剧本武将记录段与预期格式不同")
            for person in range(1,1651):
                offset = 0xABE8+person*363
                for field in (0xD5,0xD7):
                    old_base = old["slot"] if old["kind"]==16 else old["slot"]+51
                    if struct.unpack_from("<H",body,offset+field)[0]==old_base:
                        struct.pack_into("<H",body,offset+field,target_city)
        for region, template in prefectures:
            offset = 0x55CA + region*8
            if template>0:
                # New slots use the previous land area's starting public order
                # and owner while keeping the reserved tail of the target slot.
                original = 0x55CA + template*8
                body[offset:offset+4] = body[original:original+4]
            else:
                body[offset:offset+4] = bytes(4)
        for region, row in changes.items():
            if row is not None and region not in originals and row["kind"] in (16,17):
                object_id = row["slot"]+(51 if row["kind"]==17 else 0)
                body[0x55CA+region*8+3] = body[0x657A+object_id*6+3]
        packed = codec("pack", body)
        if codec("unpack", packed) != body:
            raise ValueError("修改后的剧本回读不一致")
        return raw[:header_size] + packed
