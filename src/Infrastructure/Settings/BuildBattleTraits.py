"""Rebuild the x64 battle rules. No game, save, or account files are opened."""
from pathlib import Path
from tempfile import TemporaryDirectory
from subprocess import run
import os, re, hashlib, pefile, textwrap

here = Path(__file__).resolve().parent
checks = here.parents[4] / 'outputs/dev/栗子看海工具/2.0.0/checks/obj'
if not checks.is_dir() or any(p.is_symlink() or getattr(p, 'is_junction', lambda:False)() for p in (checks,*checks.parents)):
    raise RuntimeError(checks)
tools = Path(os.environ['ProgramFiles'])/'Microsoft Visual Studio/2022/Community/VC/Tools/MSVC/14.44.35207/bin/Hostx64/x64'
exports = 'BattleRule BattleStart BattleRound BattleLoad BattleReset BattleAttack BattleNormal BattleDirect BattlePower BattleCast BattleTactic BattleSegment BattleDefeat BattleInjury BattleCollect BattleAggregate'.split()
with TemporaryDirectory(dir=checks,prefix='battle-rules-') as work:
    env = dict(os.environ, TMP=work, TEMP=work)
    run([tools/'cl.exe','/nologo','/c','/TC','/utf-8','/std:c17','/O1','/Zl','/GS-','/W4','/WX',
         here/'BattleTraitRules.c'],cwd=work,env=env,check=True)
    run([tools/'link.exe','/nologo','/dll','/noentry','/nodefaultlib','/fixed','/map',
         '/merge:.rdata=.text',*['/include:'+name for name in exports],'/out:battle.dll','BattleTraitRules.obj'],
         cwd=work,env=env,check=True)
    directory=Path(work)
    image=pefile.PE(data=(directory/'battle.dll').read_bytes(),fast_load=True)
    section=image.sections[0]
    data=section.get_data()[:section.Misc_VirtualSize]
    if (not section.Name.startswith(b'.text') or section.VirtualAddress!=0x1000 or len(data)>0x7d00
            or any(image.OPTIONAL_HEADER.DATA_DIRECTORY[i].Size for i in (1,5,12))
            or any(s.Name.rstrip(b'\0') not in [b'.text',b'.pdata'] for s in image.sections)):
        raise RuntimeError('unexpected executable layout')
    table=(directory/'battle.map').read_text(encoding='ascii', errors='ignore')
    digest=hashlib.sha256(data).hexdigest()
    code=['// BuildBattleTraits.py · BattleTraitRules.c SHA256 payload '+digest,
          'namespace LiKanhaiTools;', '', 'internal static class BattleTraitCode','{']
    for name in exports:
        pos=int(re.search(r'0001:([0-9A-Fa-f]+)\s+'+name+r'\s',table).group(1),16)
        if not 0<=pos<len(data): raise RuntimeError(name)
        code.append(f'    internal const int {name} = 0x{pos+0x100:X};')
    code.append('    internal static readonly byte[] Payload = Convert.FromHexString(')
    code.append(' +\n'.join('        "'+line+'"' for line in textwrap.wrap(data.hex().upper(),100))+');')
    code.append('}')
    (here/'BattleTraitCode.cs').write_bytes(('\n'.join(code)+'\n').encode('utf-8'))
    print(len(data), digest)
