"""Execute the compiled x64 payload and production PE mapping in memory only."""
from base64 import b64decode
from hashlib import sha256
import os
from pathlib import Path
import re
import struct
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
PROJECT = ROOT.parents[1]
sys.path.insert(0, str(PROJECT / '.tmp/slot-emulator'))
from unicorn import Uc, UC_ARCH_X86, UC_MODE_64
from unicorn.x86_const import (
    UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9, UC_X86_REG_RAX,
    UC_X86_REG_RSP, UC_X86_REG_RIP,
)

CHECKS = PROJECT / 'outputs/dev/栗子看海工具/2.0.1/checks'
FIXTURES = {
    'gate-launch-te/fixture.dat.siege-backup':
        '1A72E1D0509AD7C5E05A6F1287CCB4A7D0C13F4D2EF2726D8331BEEBF2C0E88B',
    'custom-traits-28-te/second.dat':
        'B8669E68D7803D4BAA9C54AF24BD4F8B4B6E5C27164B01C12D2DC3E7E5774801',
}


def game_executable(variable):
    root = Path(os.environ.get(variable, ''))
    if not root.is_absolute() or '..' in root.parts:
        raise RuntimeError(f'{variable} must be an approved absolute game directory')
    return root / 'SAN14PK_SC曲海金戈简中版.exe'


def linked_payload(dll, image, backup=None):
    args = '--battle-trait-pair' if backup else '--battle-trait-image'
    source = struct.pack('<I', len(image))+image+backup if backup else image
    result = subprocess.run(['dotnet', str(dll), args],
                            input=source, stdout=subprocess.PIPE, check=True)
    parts = result.stdout.decode('utf-8').splitlines()
    digest = sha256(image).hexdigest().upper()
    if f'INPUT {digest}' not in parts or not parts[-1].startswith('PASS battle-trait image '):
        raise RuntimeError('PE roundtrip evidence missing')
    print(parts[-1], digest)
    print(next(x for x in parts if x.startswith('STATE ')))
    if backup:
        expected = f'BACKUP {sha256(backup).hexdigest().upper()} F10=True remap=True'
        if expected not in parts:
            raise RuntimeError('Joint F10 roundtrip evidence missing')
        print(expected)
    line, = [x for x in parts if x.startswith('PAYLOAD ')]
    _, section, encoded = line.split()
    payload = b64decode(encoded, validate=True)
    if payload[:4] != b'KHB1' or sha256(payload[:224]).digest() != payload[224:256]:
        raise RuntimeError('Invalid linked code header')
    return int(section, 16), payload


def execute(section, payload):
    code = (ROOT / 'src/Infrastructure/Settings/BattleTraitCode.cs').read_text(encoding='utf-8-sig')
    rule_offset = int(re.search(r'\bBattleRule\s*=\s*(0x[0-9a-fA-F]+|\d+)', code)[1], 0)
    origin = 0x140000000 + section
    machine = Uc(UC_ARCH_X86, UC_MODE_64)
    machine.mem_map(origin, (len(payload) + 4095) & ~4095)
    machine.mem_write(origin, payload)
    stack, ret = 0x10017FF8, 0x1001F000
    machine.mem_map(0x10000000, 0x20000)
    count = 0

    def check(key, param, first, second, expected):
        nonlocal count
        for reg, value in zip((UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9),
                              (key, param, first, second)):
            machine.reg_write(reg, value & 0xFFFFFFFF)
        machine.reg_write(UC_X86_REG_RSP, stack)
        machine.mem_write(stack, struct.pack('<Q', ret))
        machine.emu_start(origin + rule_offset, ret, count=4096)
        actual = machine.reg_read(UC_X86_REG_RAX) & 0xFFFFFFFF
        if machine.reg_read(UC_X86_REG_RIP) != ret or actual != expected:
            raise AssertionError((key, param, first, second, expected, actual))
        count += 1

    for case in [
        (6, 25, 800, 0, 200), (6, 40, 800, 0, 320), (6, 25, 3, 0, 0),
        (7, 8, 10000, 1500, 800), (7, 8, 10000, 300, 300),
        (8, 6, 10000, 7001, 12), (8, 6, 10000, 7000, 18),
        (8, 6, 10000, 2000, 48), (8, 6, 10000, 11000, 0),
        (9, 15, 2, 0, 30), (9, 15, 5, 0, 60), (9, 15, 0, 0, 0),
        (10, 12, 20, 50, 16), (10, 12, -40, 50, 6),
        (10, 12, 60, 50, 18), (10, 12, 60, 3, 2), (10, 12, 20, 0, 0),
        (11, 25, 24, 0, 1), (11, 25, 25, 0, 0), (11, 100, 99, 0, 1),
        (12, 30, 1000, 800, 300), (12, 30, 1000, 120, 120), (12, 30, 1000, 0, 0),
        (13, 3, 2, 0, 6), (13, 3, 11, 0, 30), (13, 3, 0, 0, 0),
        (14, 20, 1000, 2, 2), (14, 20, 1000, 80, 4), (14, 20, 249, 80, 0),
        (14, 20, 250, 80, 1), (14, 20, 5000, 80, 8), (14, 20, 5000, 0, 0),
        (15, 33, 0, 0, 3), (15, 33, 1, 0, 3), (15, 52, 0, 0, 5), (15, 52, 1, 0, 2)
    ]:
        check(*case)
    for n in range(1, 101):
        check(6, n, 999, 0, 999*n//100)
        check(7, n, 10000, 10000, 100*n)
        check(8, n, 10000, 9000, n)
        check(9, n, 1, 0, n)
        check(11, n, n-1, 0, 1)
        check(12, n, 1000, 1000, 10*n)
        check(13, n, 1, 0, n)
        check(14, n, 10000, 100, min(8, n*2))
    for radius in range(1, 10):
        for days in range(1, 10):
            check(15, radius*10+days, 0, 0, radius)
            check(15, radius*10+days, 1, 0, days)
    print('PASS native arithmetic', count, 'checks, section', hex(section))
    from battle_sim import run_battle
    run_battle(section, payload, code)


def main():
    current = [game_executable(name) for name in ('KANHAI_GAME_ROOT_27', 'KANHAI_GAME_ROOT_28')]
    if current[0] == current[1]:
        raise RuntimeError('Expected two distinct game directories')
    dll = Path(sys.argv[1]).resolve(strict=True)
    if dll.name != 'DesktopContracts.dll' or not dll.is_relative_to(CHECKS.resolve()):
        raise RuntimeError('Expected shared checks build of DesktopContracts')
    for name, digest in FIXTURES.items():
        path = (CHECKS / 'fixtures' / name).resolve(strict=True)
        if not path.is_relative_to(CHECKS.resolve()):
            raise RuntimeError('Fixture outside checks')
        image = path.read_bytes()
        if sha256(image).hexdigest().upper() != digest:
            raise RuntimeError('Unexpected offline fixture')
        execute(*linked_payload(dll, image))
    for path, suffix, expected in zip(current, ['.siege-backup', '.custom-traits-28-backup'], [
        FIXTURES['gate-launch-te/fixture.dat.siege-backup'],
        '93BF5FC686B96577157249F310BEB0224058042CCDDFF2C94B1FA6AAB6A36AC9',
    ]):
        paired = Path(str(path) + suffix)
        if path.resolve(strict=True) != path or paired.resolve(strict=True) != paired:
            raise RuntimeError('Unexpected game file path')
        image = path.read_bytes()
        backup = paired.read_bytes()
        if sha256(backup).hexdigest().upper() != expected:
            raise RuntimeError('Unexpected original backup')
        before = sha256(image).digest()
        try:
            execute(*linked_payload(dll, image, backup))
        finally:
            if sha256(path.read_bytes()).digest() != before or sha256(paired.read_bytes()).hexdigest().upper() != expected:
                raise RuntimeError('Game input changed')
            print('Unchanged', suffix, before.hex())


if __name__ == '__main__':
    main()
