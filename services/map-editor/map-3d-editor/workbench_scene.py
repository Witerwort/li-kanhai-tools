"""Append and verify scene resources while retaining untouched RDB entries."""

import hashlib
import re
import shutil
import struct
import zlib

import numpy as np

from build_heightmap_probe import compress_rdb_block, entry_offsets, validate_block
from check_local_alignment import WARP
from field_scene import POSITION, SCALE, numeric
from inspect_rdb_scene import entries, extract
from native_scene import name_hash, objects

PLANTS = 0xb43fcef2
ROCKS = 0x6dbf662e
DECALS = 0xcb5e7e4f
REMOVE_PLANTS = {1,2,12,13,14,21,22,23,24}
MOUNTAINS = {8,9,10,11,19,20}


def source_bin(index, address):
    match = re.fullmatch(r"([0-9a-f]+)@([0-9a-f]+)(?:#([0-9a-f]+))?(?:&([0-9a-f]+))?",address)
    if not match:
        raise ValueError(f"未知资源地址：{address}")
    suffix = ".bin" + (str(int(match[3],16)) if match[3] else "")
    if match[4]:
        suffix += "_" + str(int(match[4],16))
    tail = ("#"+match[3] if match[3] else "")+("&"+match[4] if match[4] else "")
    return index.with_name(index.name+suffix), int(match[1],16), tail


def verify_scene_archive(game):
    """Verify the known scene resources against the three managed archive files."""
    index = game.resolve() / "0002" / "KIDSSystemResource.rdb"
    known = {PLANTS, ROCKS, DECALS}
    verified = set()
    try:
        table = list(entries(index))
    except (OSError,ValueError,struct.error) as exc:
        raise ValueError(f"场景索引无法读取：{exc}") from exc
    for item in table:
        _, resource, kind, flags, length, address = item
        if resource not in known:
            continue
        part,position,_ = source_bin(index,address)
        if (resource in verified or flags & 0x20000 == 0 or
                part.name not in (index.name+".bin",index.name+".bin14") or part.resolve() != part):
            raise ValueError(f"清理资源 {resource:08x} 不在已核实的场景分卷中")
        try:
            with part.open("rb") as stream:
                stream.seek(position)
                header = stream.read(0x30)
            if len(header) < 0x30 or struct.unpack_from("<II",header,0x24) != (resource,kind):
                raise ValueError("KIDS 索引指向了不同的资源块")
            validate_block(part,address,length)
            extract(index,item)
        except (OSError,ValueError,struct.error,zlib.error) as exc:
            raise ValueError(f"场景资源 {resource:08x} 与对应分卷不一致：{exc}") from exc
        verified.add(resource)
    if verified != known:
        raise ValueError("场景索引缺少已核实的植被、山石或道路资源")


class ArchiveWriter:
    def __init__(self, index, output):
        self.index = index
        self.output = output / "0002"
        self.output.mkdir(parents=True,exist_ok=True)
        self.index_bytes = index.read_bytes()
        self.original_entries = list(entries(index))
        self.updated = {}
        self.files = set()

    def append(self,item,payload):
        ordinal,resource,kind,flags,_,old_address = item
        if flags & 0x20000 == 0 or self.original_entries[ordinal] != item:
            raise ValueError(f"不支持修改索引中的资源 {resource:08x}")
        source, position, suffix = source_bin(self.index,old_address)
        target = self.output/source.name
        if target not in self.files:
            shutil.copyfile(source,target)
            self.files.add(target)
        with source.open("rb") as stream:
            stream.seek(position)
            header=stream.read(0x30)
            if struct.unpack_from("<II",header,0x24)!=(resource,kind):
                raise ValueError("RDB 数据块和索引身份不同")
            size=struct.unpack_from("<Q",header,8)[0]-struct.unpack_from("<I",header,0x10)[0]
            if not 48<=size<=65536:
                raise ValueError("RDB 数据块头长度异常")
            stream.seek(position)
            old_header=bytearray(stream.read(size))
        struct.pack_into("<Q",old_header,0x18,len(payload))
        block=compress_rdb_block(old_header,payload)
        with target.open("ab") as stream:
            stream.write(bytes((-stream.tell())%16))
            offset=stream.tell()
            stream.write(block)
        self.updated[ordinal]=(f"{offset:x}@{len(block):x}{suffix}",len(payload),hashlib.sha256(payload).digest())

    def finish(self):
        original=self.index_bytes
        offsets=list(entry_offsets(original))
        if not offsets or original[:8]!=b"_DRK0000":
            raise ValueError("RDB 索引头异常")
        buffer=bytearray(original[:offsets[0][1]])
        end=0
        for ordinal,position in offsets:
            size=struct.unpack_from("<Q",original,position+8)[0]
            end=position+size
            raw=original[position:end]
            if ordinal in self.updated:
                address,payload_size,_=self.updated[ordinal]
                address=address.encode("ascii")+b"\0"
                previous=struct.unpack_from("<I",raw,0x10)[0]
                raw=bytearray(raw[:-previous])+address
                struct.pack_into("<Q",raw,8,len(raw))
                struct.pack_into("<I",raw,0x10,len(address))
                struct.pack_into("<Q",raw,0x18,payload_size)
            buffer.extend(bytes((-len(buffer))%4))
            buffer.extend(raw)
        if end!=len(original):
            raise ValueError("RDB 索引有未识别的尾部")
        target=self.output/self.index.name
        target.write_bytes(buffer)
        self.files.add(target)
        table=list(entries(target))
        if len(table)!=len(self.original_entries):
            raise ValueError("RDB 资源索引条目数量改变")
        for original_item,item in zip(self.original_entries,table):
            ordinal=item[0]
            if ordinal not in self.updated:
                if item!=original_item:
                    raise ValueError(f"未修改的 RDB 资源 {ordinal} 发生变化")
                continue
            address,length,expected=self.updated[ordinal]
            source,_,_=source_bin(target,address)
            if item[:4]!=original_item[:4] or item[4:]!=(length,address):
                raise ValueError(f"修改的 RDB 资源 {ordinal} 索引信息不一致")
            validate_block(source,address,length)
            if hashlib.sha256(extract(target,item)).digest()!=expected:
                raise ValueError(f"修改的 RDB 资源 {ordinal} 回读内容不一致")
        return sorted(self.files)


def filter_objects(blob, remove):
    """Keep complete native records and alter only count and payload size."""
    result=bytearray(blob[:28])
    count=0
    position=28
    for record in objects(blob):
        length=struct.unpack_from("<I",blob,position+8)[0]
        following=(position+length+3)&~3
        if not remove(record):
            result.extend(blob[position:following])
            count+=1
        position=following
    struct.pack_into("<I",result,16,count)
    struct.pack_into("<I",result,24,len(result))
    if sum(1 for _ in objects(result))!=count:
        raise ValueError("场景对象数据库写入后的计数不一致")
    return bytes(result), struct.unpack_from("<I",blob,16)[0]-count


def field_cells(x,z,field_grid,shift):
    x=np.asarray(x)-shift[0]
    z=np.asarray(z)-shift[1]
    if field_grid is None:
        a,b,c,d,e,f=WARP.ravel()
        u=(a*x/4+b*z/4+c)*220/512-.5
        v=(d*x/4+e*z/4+f)*220/512-.5
    else:
        a,b,dx,dz=field_grid
        u,v=(x-a)/dx,(z-b)/dz
    col=np.floor(u).astype(np.int32)
    best=np.full_like(u,np.inf,dtype=np.float64)
    xx,yy=col.copy(),col.copy()
    for nx in (col,col+1):
        stagger=np.where(nx%2==0,.25,-.25)
        ny=np.floor(v-stagger+.5).astype(np.int32)
        distance=.75*(u-nx)**2+(v-ny-stagger)**2
        xx,yy,best=np.where(distance<best,nx,xx),np.where(distance<best,ny,yy),np.minimum(best,distance)
    return xx,yy


def edited_area(grid,x,z,field_grid,shift):
    xx,yy=field_cells(x,z,field_grid,shift)
    in_map=(xx>=0)&(xx<220)&(yy>=0)&(yy<220)
    return np.where(in_map,grid[np.clip(yy,0,219),np.clip(xx,0,219)],False)


def plant_payload(blob, grid, field_grid, shift):
    key=name_hash("DensityMap")
    result=bytearray(blob)
    cursor=28
    changed=None
    for record in objects(blob):
        length=struct.unpack_from("<I",blob,cursor+8)[0]
        if any(field==key for _,_,field in record.properties):
            if changed is not None:
                raise ValueError("原版植被有多张密度图")
            fields=numeric(record,name_hash("NumCells"),name_hash("FieldSize"),name_hash("FieldOffset"))
            cols,rows=fields[name_hash("NumCells")]
            width,height=fields[name_hash("FieldSize")]
            x,z=fields[name_hash("FieldOffset")]
            if not cols or not rows or cols*rows>4_194_304 or not np.isfinite([width,height,x,z]).all() or width<=0 or height<=0:
                raise ValueError("原版植被密度图范围无效")
            start=cursor+length-len(record.values)
            for encoding,count,field in record.properties:
                if field==key:
                    if encoding!=8 or count!=cols*rows:
                        raise ValueError("原版植被密度图字段不符")
                    break
                start+=count*{1:1,4:4,5:4,8:4}[encoding]
            densities=np.frombuffer(result,dtype="<f4",count=rows*cols,offset=start).reshape(rows,cols)
            # Keep edge cells that straddle an unedited neighboring hex.
            gx,gz=np.meshgrid(np.arange(cols),np.arange(rows))
            mask=np.ones((rows,cols),dtype=np.bool_)
            for sx,sz in ((.5,.5),(.02,.02),(.02,.98),(.98,.02),(.98,.98)):
                mask &= edited_area(grid,(x+(gx+sx)*width/cols)/100,(z+(gz+sz)*height/rows)/100,field_grid,shift)
            changed=int(np.count_nonzero(mask & (densities!=0)))
            densities[mask]=0
        cursor=(cursor+length+3)&~3
    if changed is None:
        raise ValueError("未找到原版植被密度图")
    return bytes(result),changed


def cleanup_scene(scene, output, changed, field_grid, shift, enabled):
    """Apply actual terrain changes to the three verified Katana resources."""
    changes = np.zeros((220,220),dtype=np.uint8)
    for (x,y),terrain in changed.items():
        changes[y,x]=terrain
    writers, stats = {}, {}
    def append(key,payload,count):
        if count:
            index,item=scene.resources[key]
            if index.name!="KIDSSystemResource.rdb":
                raise ValueError("场景清理资源位于未支持的数据包")
            if index not in writers:
                writers[index]=ArchiveWriter(index,output)
            writers[index].append(item,payload)
        stats[f"{key:08x}"]=count

    if enabled.get("plants"):
        append(PLANTS,*plant_payload(scene.read(PLANTS),np.isin(changes,list(REMOVE_PLANTS)),field_grid,shift))
    if enabled.get("rocks"):
        grid=(changes!=0)&~np.isin(changes,list(MOUNTAINS))
        templates=scene.templates[0x03d03eb5]
        def remove_rock(record):
            if not re.match(r"obj-(cliff|mt)",templates[record.parent].name):
                return False
            x,_,z=numeric(record,POSITION)[POSITION]
            return bool(edited_area(grid,x/100,z/100,field_grid,shift))
        append(ROCKS,*filter_objects(scene.read(ROCKS),remove_rock))
    if enabled.get("decals"):
        grid=changes!=0
        templates={r.name:numeric(r,POSITION,SCALE) for r in objects(scene.read(0xbcd69596))}
        def remove_decal(record):
            values=templates[record.parent] | numeric(record,POSITION,SCALE)
            x,_,z=values[POSITION]
            sx,sy,sz=values[SCALE]
            radius=np.hypot(np.hypot(sx,sy),sz)/2
            # A decal is removed only if its whole footprint lies in edited territory.
            steps=max(1,int(np.ceil(2*radius/250)))
            if steps>128:
                return False
            xx,zz=np.meshgrid(np.linspace(x-radius,x+radius,steps+1),np.linspace(z-radius,z+radius,steps+1))
            return bool(np.all(edited_area(grid,xx/100,zz/100,field_grid,shift)))
        append(DECALS,*filter_objects(scene.read(DECALS),remove_decal))
    return [path for writer in writers.values() for path in writer.finish()],stats
