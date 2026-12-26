"""Rebuild the x64 battle rules. No game, save, or account files are opened."""
from pathlib import Path
from tempfile import TemporaryDirectory
from subprocess import run
import os, re, hashlib, pefile, textwrap

here = Path(__file__).resolve().parent
checks = here.parents[4] / 'outputs/dev/栗子看海工具/2.0.4/checks/obj'
if not checks.is_dir() or any(p.is_symlink() or getattr(p, 'is_junction', lambda:False)() for p in (checks,*checks.parents)):
    raise RuntimeError(checks)
tools = Path(os.environ['ProgramFiles'])/'Microsoft Visual Studio/2022/Community/VC/Tools/MSVC/14.44.35207/bin/Hostx64/x64'
exports = 'BattleRule BattleStart BattleRound BattleLoad BattleReset BattleAttack BattleNormal BattleDirect BattlePower BattleCast BattleTactic BattleSegment BattleDefeat BattleInjury BattleCollect BattleAggregate'.split()
legacy_digest = '772406510f0304329e476bada1a747941f474f03ccf43fd7a939c40353f0076e'
period_digest = 'eb1c39f1d0ab390ffa9222fd5da1c35c21ac405d6ed7be4fcb864de7ec8a7c39'


def build(work, version):
    env = dict(os.environ, TMP=work, TEMP=work)
    run([tools/'cl.exe','/nologo','/c','/TC','/utf-8','/std:c17','/O1','/Zl','/GS-','/W4','/WX',
         *(['/DKHB_LEGACY_DAILY'] if version<3 else []),
         *(['/DKHB_LEGACY_CUT'] if version<4 else []), here/'BattleTraitRules.c'],cwd=work,env=env,check=True)
    run([tools/'link.exe','/nologo','/dll','/noentry','/nodefaultlib','/fixed','/map',
         '/merge:.rdata=.text',*['/include:'+name for name in exports],'/out:battle.dll','BattleTraitRules.obj'],
         cwd=work,env=env,check=True)
    directory=Path(work)
    image=pefile.PE(data=(directory/'battle.dll').read_bytes())
    section=image.sections[0]
    data=section.get_data()[:section.Misc_VirtualSize]
    if (not section.Name.startswith(b'.text') or section.VirtualAddress!=0x1000 or len(data)>(0x2100 if version<4 else 0x2900)
            or any(image.OPTIONAL_HEADER.DATA_DIRECTORY[i].Size for i in (1,5,12))
            or any(s.Name.rstrip(b'\0') not in [b'.text',b'.pdata'] for s in image.sections)):
        raise RuntimeError('unexpected executable layout')
    # /merge places one COFF group debug record in the payload. Only its timestamp
    # varies between identical builds. Retain the shipped timestamp for KHB1/2.
    debug,=image.DIRECTORY_ENTRY_DEBUG
    stamp=debug.struct.get_field_absolute_offset('TimeDateStamp')-section.PointerToRawData
    if debug.struct.Type!=13 or stamp!=8 or debug.struct.TimeDateStamp!=image.FILE_HEADER.TimeDateStamp:
        raise RuntimeError('unexpected linker debug directory')
    data=data[:stamp]+(0x6B2A1F2A if version<3 else 0).to_bytes(4,'little')+data[stamp+4:]
    table=(directory/'battle.map').read_text(encoding='ascii', errors='ignore')
    digest=hashlib.sha256(data).hexdigest()
    locations={}
    for name in exports:
        pos=int(re.search(r'0001:([0-9A-Fa-f]+)\s+'+name+r'\s',table).group(1),16)
        if not 0<=pos<len(data): raise RuntimeError(name)
        locations[name]=pos+0x100
    if len(set(locations.values()))!=len(exports):
        raise RuntimeError('overlapping function offsets')
    print(len(data), digest)
    literal=' +\n'.join('        "'+line+'"' for line in textwrap.wrap(data.hex().upper(),100))
    return locations,digest,literal


with TemporaryDirectory(dir=checks,prefix='battle-rules-') as work:
    previous,checksum,legacy=build(work,2)
    if checksum!=legacy_digest:
        raise RuntimeError('KHB1/KHB2 battle rules must remain byte-identical')
    period,period_checksum,period_code=build(work,3)
    if period_checksum!=period_digest:
        raise RuntimeError('KHB3 battle rules must remain byte-identical')
    current,digest,payload=build(work,4)
    code=['// BuildBattleTraits.py · BattleTraitRules.c SHA256 payload '+digest,
          'namespace LiKanhaiTools;', '', 'internal static class BattleTraitCode','{']
    code.extend(f'    internal const int {name} = 0x{current[name]:X};' for name in exports)
    code.append('    internal static readonly byte[] Payload = Convert.FromHexString(')
    code.append(payload+');')
    code.append('    // KHB1/KHB2 · SHA256 '+checksum)
    code.append('    internal static readonly byte[] LegacyPayload = Convert.FromHexString(')
    code.append(legacy+');')
    code.append('    // KHB3 · SHA256 '+period_checksum)
    code.append('    internal static readonly byte[] PeriodPayload = Convert.FromHexString(')
    code.append(period_code+');')
    code.append('    internal static int LegacyEntry(int entry, bool period) => entry switch\n    {')
    code.extend(f'        {name} => period ? 0x{period[name]:X} : 0x{previous[name]:X},' for name in exports)
    code.append('        _ => throw new InvalidDataException("旧版战斗个性入口不匹配。")\n    };')
    code.append('}')
    (here/'BattleTraitCode.cs').write_bytes(('\n'.join(code)+'\n').encode('utf-8'))
