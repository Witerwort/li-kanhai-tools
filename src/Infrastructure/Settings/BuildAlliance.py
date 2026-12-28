"""Build the twelve supported SAN14PK conquest handlers. Never opens a game executable."""
from pathlib import Path
from tempfile import TemporaryDirectory
from subprocess import run
import hashlib, os, textwrap, pefile, re
here=Path(__file__).resolve().parent
checks=here.parents[4]/'outputs/dev/栗子看海工具/2.0.5/checks/obj'
if not checks.is_dir() or any(p.is_symlink() or getattr(p, 'is_junction', lambda:False)() for p in (checks,*checks.parents)):
    raise RuntimeError(checks)
compiler=Path(os.environ['ProgramFiles'])/'Microsoft Visual Studio/2022/Community/VC/Tools/MSVC/14.44.35207/bin/Hostx64/x64'
points=('QueueEnd','PostOrders','PostUnits','BusyEnd','LoadWorld','NewWorld')
locations={}
move_symbols = {
    'forceOf': 'MoveForceOf', 'actualTown': 'MoveActualTown', 'reigning': 'MoveReigning',
    'distanceMap': 'MoveDistanceMap', 'mapped': 'MoveMapped', 'notAssigned': 'MoveNotAssigned', 'PostOrders': 'MovePostOrders'
}

def symbol(table, name):
    return int(re.search(r'0001:([0-9A-Fa-f]+)\s+'+name+r'\s',table).group(1),16)

def build(work,advanced,chronicle=False,breakout=False,settlement=False,home=False,relocated=False,recognized=False,companions=False,news=False,story=False,frontier=False,convoy=False,leader_ratio=False,party_size=False,dispersal=False):
    env=dict(os.environ,TMP=work,TEMP=work)
    run([compiler/'cl.exe','/nologo','/c','/TC','/utf-8','/std:c17','/O1','/Zl','/GS-','/W4','/WX',
         *(['/DALLIANCE_ADVANCED'] if advanced else []),
         *(['/DALLIANCE_CHRONICLE'] if chronicle else []),
         *(['/DALLIANCE_BREAKOUT'] if breakout else []),
         *(['/DALLIANCE_SETTLEMENT'] if settlement else []),
         *(['/DALLIANCE_HOME'] if home else []),
         *(['/DALLIANCE_RELOCATED'] if relocated else []),
         *(['/DALLIANCE_RECOGNIZED'] if recognized else []),
         *(['/DALLIANCE_COMPANIONS'] if companions else []),
         *(['/DALLIANCE_NEWS'] if news else []),
         *(['/DALLIANCE_STORY'] if story else []),
         *(['/DALLIANCE_FRONTIER','/Ob0'] if frontier else []),
         *(['/DALLIANCE_CONVOY'] if convoy else []),
         *(['/DALLIANCE_LEADER_RATIO'] if leader_ratio else []),
         *(['/DALLIANCE_PARTY_SIZE'] if party_size else []),
         *(['/DALLIANCE_DISPERSAL'] if dispersal else []), here/'AllianceNativeRules.c'],cwd=work,env=env,check=True)
    run([compiler/'link.exe','/nologo','/dll','/noentry','/nodefaultlib','/fixed','/map',
         '/include:AllianceConquest', *(['/include:'+name for name in points] if settlement else []), '/out:alliance.dll','AllianceNativeRules.obj'],cwd=work,env=env,check=True)
    directory=Path(work)
    image=pefile.PE(data=(directory/'alliance.dll').read_bytes(),fast_load=True)
    section=image.sections[0]
    data=section.get_data()[:section.Misc_VirtualSize]
    entry=next(line.split()[0] for line in (directory/'alliance.map').read_text(encoding='ascii',errors='ignore').splitlines()
               if ' AllianceConquest ' in line)
    if (not section.Name.startswith(b'.text') or section.VirtualAddress!=0x1000 or entry!='0001:00000000'
            or len(data)>(0x5FD6 if dispersal else 0x4FD8 if party_size else 0x4FDC if leader_ratio else 0x5000 if convoy else 0x4000 if frontier else 0x3F80 if settlement else 0x1F80) or any(image.OPTIONAL_HEADER.DATA_DIRECTORY[i].Size for i in (1,5,12))
            or any(s.Name.rstrip(b'\0') not in [b'.text',b'.pdata',b'.rdata'] for s in image.sections)):
        raise RuntimeError(f'Unexpected native layout {len(data)}')
    if settlement:
        table=(directory/'alliance.map').read_text(encoding='ascii',errors='ignore')
        for name in points:
            pos=symbol(table,name)
            if not 0<pos<len(data): raise RuntimeError(name)
            locations[('Dispersal' if dispersal else 'PartySize' if party_size else 'LeaderRatio' if leader_ratio else 'Convoy' if convoy else 'Frontier' if frontier else 'Story' if story else 'AwardNews' if news else 'Companions' if companions else 'Recognized' if recognized else 'Relocated' if relocated else 'Home' if home else '')+name]=(0x21BA400 if relocated else 0x21BA000)+pos
        if frontier:
            for name, option in move_symbols.items():
                locations[option] = 0x21BA400 + symbol(table,name)
    digest=hashlib.sha256(data).hexdigest()
    print(entry,len(data),digest)
    literal=' +\n'.join('        "'+line+'"' for line in textwrap.wrap(data.hex().upper(),100))
    return digest,literal


def build_move(work, prefix="Frontier"):
    env=dict(os.environ,TMP=work,TEMP=work)
    run([compiler/'cl.exe','/nologo','/c','/TC','/utf-8','/std:c17','/O1','/Ob0','/Zl','/GS-','/W4','/WX',
         *[f'/D{option}=0x{locations[option]:X}' for option in move_symbols.values()],
         here/'AllianceFrontierMove.c'],cwd=work,env=env,check=True)
    run([compiler/'link.exe','/nologo','/dll','/noentry','/nodefaultlib','/fixed','/map',
         '/include:FrontierSort','/include:FrontierSubmit','/include:FrontierPostMoves','/include:FrontierComplete','/out:frontier.dll','AllianceFrontierMove.obj'],cwd=work,env=env,check=True)
    directory=Path(work)
    image=pefile.PE(data=(directory/'frontier.dll').read_bytes(),fast_load=True)
    section=image.sections[0]
    data=section.get_data()[:section.Misc_VirtualSize]
    table=(directory/'frontier.map').read_text(encoding='ascii',errors='ignore')
    for name in ('FrontierSort', 'FrontierSubmit', 'FrontierPostMoves', 'FrontierComplete'):
        locations[name.replace("Frontier",prefix)]=0x21DE000+symbol(table,name)
    if (not section.Name.startswith(b'.text') or section.VirtualAddress!=0x1000 or len(data)>0xFB0 or
            any(image.OPTIONAL_HEADER.DATA_DIRECTORY[i].Size for i in (1,5,12)) or
            any(s.Name.rstrip(b'\0') not in [b'.text',b'.pdata',b'.rdata'] for s in image.sections)):
        raise RuntimeError(f'Unexpected frontier move layout {len(data)}')
    digest=hashlib.sha256(data).hexdigest()
    print('Frontier transfer',len(data),digest)
    return digest,' +\n'.join('        "'+line+'"' for line in textwrap.wrap(data.hex().upper(),100))

def build_combat(work, prefix="Frontier"):
    env=dict(os.environ,TMP=work,TEMP=work)
    exports=('FrontierPrefer','FrontierDefend','FrontierAttack8','FrontierAttack9',
             'FrontierAttack10','FrontierAttack11','FrontierAttack22')
    run([compiler/'cl.exe','/nologo','/c','/TC','/utf-8','/std:c17','/O1','/Zl','/GS-','/W4','/WX',
         *[f'/D{option}=0x{locations[option]:X}' for option in move_symbols.values()],
         here/'AllianceFrontierCombat.c'],cwd=work,env=env,check=True)
    run([compiler/'ml64.exe','/nologo','/c','/FoFrontierCombatEntry.obj',here/'AllianceFrontierCombat.asm'],
        cwd=work,env=env,check=True)
    run([compiler/'link.exe','/nologo','/dll','/noentry','/nodefaultlib','/fixed','/map',
         *['/include:'+name for name in exports],'/out:combat.dll','AllianceFrontierCombat.obj',
         'FrontierCombatEntry.obj'],cwd=work,env=env,check=True)
    directory=Path(work)
    image=pefile.PE(data=(directory/'combat.dll').read_bytes(),fast_load=True)
    section=image.sections[0]
    data=section.get_data()[:section.Misc_VirtualSize]
    if (not section.Name.startswith(b'.text') or section.VirtualAddress!=0x1000 or len(data)>0x1000 or
            any(image.OPTIONAL_HEADER.DATA_DIRECTORY[i].Size for i in (1,5,12)) or
            any(s.Name.rstrip(b'\0') not in [b'.text',b'.pdata',b'.rdata'] for s in image.sections)):
        raise RuntimeError(f'Unexpected frontier combat layout {len(data)}')
    table=(directory/'combat.map').read_text(encoding='ascii',errors='ignore')
    for name in exports:
        locations[name.replace("Frontier",prefix)]=0x21DC000+symbol(table,name)
    digest=hashlib.sha256(data).hexdigest()
    print('Frontier combat',len(data),digest)
    return digest,' +\n'.join('        "'+line+'"' for line in textwrap.wrap(data.hex().upper(),100))


with TemporaryDirectory(dir=checks,prefix='alliance-native-') as work:
    digest,literal=build(work,False)
    if digest!='ec493e3632a00b96cad2475b6fc82fd28309cf7d67a0f2dbacfebc41797ec82b':
        raise RuntimeError('Legacy rules must remain byte-identical')
    custom,custom_literal=build(work,True)
    if custom!='174d17abc2d6bc6e293e9e111d20ae736e2a9e95cc0777c364356f36df10909c':
        raise RuntimeError('Advanced rules must remain byte-identical')
    chronicle,chronicle_literal=build(work,True,True)
    if chronicle!='59ba924a35e7f540210770d716c1edc679f1f968acaeb3798d246fea18680cc1':
        raise RuntimeError('Chronicle rules must remain byte-identical')
    breakout,breakout_literal=build(work,True,True,True)
    if breakout!='6747a42e875f1dcf224fa7ea0a87efa6525b8e07fe3cd4f3e3e9320f426baa0e':
        raise RuntimeError('Breakout rules must remain byte-identical')
    settled,settled_literal=build(work,True,True,True,True)
    if settled!='f4818b46b0498a951203a28cf45607bd8c9853cab2d5e9cfa77369a0a86938c4':
        raise RuntimeError('Settlement rules must remain byte-identical')
    home,home_literal=build(work,True,True,True,True,True)
    if home!='6efd2de22086697f2b86aaf39119676c0f4bd214e56fcf81d35b6de6bff4c367':
        raise RuntimeError('Homecoming rules must remain byte-identical')
    relocated,relocated_literal=build(work,True,True,True,True,True,True)
    if relocated!='937de7939a513b319f136600b96c5b8afacb95a449d6c77053e02d15e14b1230':
        raise RuntimeError('Relocated rules must remain byte-identical')
    recognized,recognized_literal=build(work,True,True,True,True,True,True,True)
    if recognized!='5015e0fcbcf60a097e7bca7414b8968c2af37686bd9edf6df488558b0fdde292':
        raise RuntimeError('Recognized rules must remain byte-identical')
    companions,companions_literal=build(work,True,True,True,True,True,True,True,True)
    if companions!='17869a1376c67ecf50f1302102cb1829b509016eb872cc5ebfba4bd489e33727':
        raise RuntimeError('Companions rules must remain byte-identical')
    news,news_literal=build(work,True,True,True,True,True,True,True,True,True)
    if news!='fa2b8c6e04ec548de19e543510d2e8790b1e45b318a9ecafbfcda2b2ae64ab98':
        raise RuntimeError('AwardNews rules must remain byte-identical')
    story,story_literal=build(work,True,True,True,True,True,True,True,True,True,True)
    if story!='20dc196a097d8a5eed2f671cea5aa01f2b88229ec2750014a7b51fe2e13ef25b':
        raise RuntimeError('Story rules must remain byte-identical')
    frontier,frontier_literal=build(work,True,True,True,True,True,True,True,True,True,True,True)
    move,move_literal=build_move(work)
    combat,combat_literal=build_combat(work)
    legacy_locations=dict(locations)
    convoy,convoy_literal=build(work,True,True,True,True,True,True,True,True,True,True,True,True)
    convoy_move,convoy_move_literal=build_move(work,"Convoy")
    convoy_combat,convoy_combat_literal=build_combat(work,"Convoy")
    ratio,ratio_literal=build(work,True,True,True,True,True,True,True,True,True,True,True,True,leader_ratio=True)
    ratio_move,ratio_move_literal=build_move(work,"LeaderRatio")
    ratio_combat,ratio_combat_literal=build_combat(work,"LeaderRatio")
    party,party_literal=build(work,True,True,True,True,True,True,True,True,True,True,True,True,leader_ratio=True,party_size=True)
    party_move,party_move_literal=build_move(work,"PartySize")
    party_combat,party_combat_literal=build_combat(work,"PartySize")
    historical = (
        (convoy, "54e4f2c49d58c823753a5016089bd65989c8b90b4ba875c0bc190b717bc3824e"),
        (convoy_move, "d3e25df5ac52953840f6b638bd19ffe17418c42a08334718c6db41a19bb4ccef"),
        (convoy_combat, "9a358144822a59f5cb5fcd6c6dbd306c7b0bb7f09115ec42975b5c1e681514dc"),
        (ratio, "b2e1817a0da78097496de66e2e60a7dd82198b95ca54195eb3488514bb6dac6b"),
        (ratio_move, "b271dd6c4cc7af02429ab1c4dde95a3948ce73fba5b222cf32c27156e350c58e"),
        (ratio_combat, "828a031ee74bf7bb5cf1fa631dca271bc737714ec8a26ce1ce1be4be0d3eb932"),
        (party, "6f5f61fbeccf95efcfe9a2635cd4c257a0874399a63ee0ad8f9ee2f961a0c756"),
        (party_move, "aff37e772f3273407331ed3e3506f99d168933a70097c8506408336563107929"),
        (party_combat, "6f70a6f4de8b858d3d5ce2b6c4801cb413396461e1b79b300a3a42a0e29feef6"),
    )
    if any(actual != expected for actual, expected in historical):
        raise RuntimeError("Historical convoy, leader ratio and party size templates must remain byte-identical")
    spread,spread_literal=build(work,True,True,True,True,True,True,True,True,True,True,True,True,leader_ratio=True,party_size=True,dispersal=True)
    spread_move,spread_move_literal=build_move(work,"Dispersal")
    spread_combat,spread_combat_literal=build_combat(work,"Dispersal")
    locations.update(legacy_locations)
    constants=''.join(f'    public const int {k} = 0x{v:X};\n' for k,v in locations.items())
    source=('// Generated by BuildAlliance.py from AllianceNativeRules.c · SHA256 '+digest+'\n'
            'namespace LiKanhaiTools;\n\ninternal static class AllianceNativeCode\n{\n'
            '    internal static readonly byte[] Payload = Convert.FromHexString(\n'+literal+');\n'
            '    // Advanced template · SHA256 '+custom+'\n'
            '    internal static readonly byte[] Advanced = Convert.FromHexString(\n'+custom_literal+');\n'
            '    // Chronicle template · SHA256 '+chronicle+'\n'
            '    internal static readonly byte[] Chronicle = Convert.FromHexString(\n'+chronicle_literal+');\n'
            '    // Breakout template · SHA256 '+breakout+'\n'
            '    internal static readonly byte[] Breakout = Convert.FromHexString(\n'+breakout_literal+');\n'
            '    // Settlement template · SHA256 '+settled+'\n'+constants+
            '    internal static readonly byte[] Settlement = Convert.FromHexString(\n'+settled_literal+');\n'
            '    // Homecoming template · SHA256 '+home+'\n'
            '    internal static readonly byte[] Homecoming = Convert.FromHexString(\n'+home_literal+');\n'
            '    // Relocated template · SHA256 '+relocated+'\n'
            '    internal static readonly byte[] Relocated = Convert.FromHexString(\n'+relocated_literal+');\n'
            '    // Recognized template · SHA256 '+recognized+'\n'
            '    internal static readonly byte[] Recognized = Convert.FromHexString(\n'+recognized_literal+');\n'
            '    // Companions template · SHA256 '+companions+'\n'
            '    internal static readonly byte[] Companions = Convert.FromHexString(\n'+companions_literal+');\n'
            '    // AwardNews template · SHA256 '+news+'\n'
            '    internal static readonly byte[] AwardNews = Convert.FromHexString(\n'+news_literal+');\n'
            '    // Story template · SHA256 '+story+'\n'
            '    internal static readonly byte[] Story = Convert.FromHexString(\n'+story_literal+');\n'
            '    // Frontier template · SHA256 '+frontier+'\n'
            '    internal static readonly byte[] Frontier = Convert.FromHexString(\n'+frontier_literal+');\n'
            '    // Frontier transfer · SHA256 '+move+'\n'
            '    internal static readonly byte[] FrontierMove = Convert.FromHexString(\n'+move_literal+');\n'
            '    // Frontier combat · SHA256 '+combat+'\n'
            '    internal static readonly byte[] FrontierCombat = Convert.FromHexString(\n'+combat_literal+');\n'
            '    internal static readonly byte[] Convoy = Convert.FromHexString(\n'+convoy_literal+');\n'
            '    internal static readonly byte[] ConvoyMove = Convert.FromHexString(\n'+convoy_move_literal+');\n'
            '    internal static readonly byte[] ConvoyCombat = Convert.FromHexString(\n'+convoy_combat_literal+');\n'
            '    // Leader ratio template · SHA256 '+ratio+'\n'
            '    internal static readonly byte[] LeaderRatio = Convert.FromHexString(\n'+ratio_literal+');\n'
            '    // Leader ratio transfer · SHA256 '+ratio_move+'\n'
            '    internal static readonly byte[] LeaderRatioMove = Convert.FromHexString(\n'+ratio_move_literal+');\n'
            '    // Leader ratio combat · SHA256 '+ratio_combat+'\n'
            '    internal static readonly byte[] LeaderRatioCombat = Convert.FromHexString(\n'+ratio_combat_literal+');\n'
            '    // Party size template · SHA256 '+party+'\n'
            '    internal static readonly byte[] PartySize = Convert.FromHexString(\n'+party_literal+');\n'
            '    // Party size transfer · SHA256 '+party_move+'\n'
            '    internal static readonly byte[] PartySizeMove = Convert.FromHexString(\n'+party_move_literal+');\n'
            '    // Party size combat · SHA256 '+party_combat+'\n'
            '    internal static readonly byte[] PartySizeCombat = Convert.FromHexString(\n'+party_combat_literal+');\n'
            '    // Dispersal template · SHA256 '+spread+'\n'
            '    internal static readonly byte[] Dispersal = Convert.FromHexString(\n'+spread_literal+');\n'
            '    // Dispersal transfer · SHA256 '+spread_move+'\n'
            '    internal static readonly byte[] DispersalMove = Convert.FromHexString(\n'+spread_move_literal+');\n'
            '    // Dispersal combat · SHA256 '+spread_combat+'\n'
            '    internal static readonly byte[] DispersalCombat = Convert.FromHexString(\n'+spread_combat_literal+');\n}\n')
    (here/'AllianceNativeCode.cs').write_bytes(source.encode('utf-8'))
