"""Exercise the actual x64 tooltip composer with emulated resource and printf services."""
from base64 import b64decode
import re
import struct

import pefile
from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import (
    UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9,
    UC_X86_REG_RSP, UC_X86_REG_RIP, UC_X86_REG_RBX, UC_X86_REG_RBP, UC_X86_REG_RSI,
    UC_X86_REG_RDI, UC_X86_REG_R12, UC_X86_REG_R13, UC_X86_REG_R14, UC_X86_REG_R15,
)

BASE = 0x150000000  # Deliberately not the image's preferred base.
HEAP = 0x60000000
OBJ, STACK, RET = HEAP + 0x1000, HEAP + 0x3eff8, HEAP + 0x3f000
SAVED = (UC_X86_REG_RBX, UC_X86_REG_RBP, UC_X86_REG_RSI, UC_X86_REG_RDI,
         UC_X86_REG_R12, UC_X86_REG_R13, UC_X86_REG_R14, UC_X86_REG_R15)
SLOTS = bytes([78, 73, 69, 61, 60, 59, 58, 52, 42, 41])
TEXT = [
    '受普攻或战法时向攻击者反弹实际兵损的%d％，自身照扣',
    '所受普攻和战法每段兵损上限为出征兵力的%d％',
    '兵力比出征时每少一成增伤%d％，最多8档',
    '本旬每次受击损兵攻军增%d％，限4层，同次战法只计1次，换旬清零',
    '每次普攻使敌军损兵，%d％概率扣敌主将体力，基础%d点，武力差最多调2点，至少留1点',
    '每次伤害战法有%d％概率追加半威力伤害，不重复施加异常',
    '将所受战法兵损的%d％转给2格内另一敌军，施法者除外',
    '出征后己方每击破一队增伤%d％，最多10层',
    '将造成的兵损按%d％转为敌军士气损失，每50兵扣1点，每次限8点',
    '兵尽或士气溃败被击破时，使%d格内敌军混乱%d日',
]


def rendered(index, value):
    if index == 4:
        base, chance = (value, 50) if value < 100 else divmod(value, 100)
        return TEXT[index] % (chance or 100, base)
    return TEXT[index] % (value if index != 9 else divmod(value, 10))


class Composer:
    def __init__(self, mapped, section, packet):
        self.uc = u = Uc(UC_ARCH_X86, UC_MODE_64)
        u.mem_map(BASE, 0x2500000)
        u.mem_write(BASE, mapped)
        u.mem_map(HEAP, 0x40000)
        for address, length in ((0x466f89, 8), (0x46735b, 8), (0x467495, 8), (0x21dd700, 0x780)):
            u.mem_write(BASE + address, packet[:length])
            packet = packet[length:]
        assert packet[:4] == b'KHB4'
        self.slots = packet[32:42]
        formats = [t for t, id_ in zip(TEXT, self.slots, strict=True) if id_] + ['参数%d无效']
        encoded = ''.join(t+'\0' for t in formats).encode('utf-16le')
        assert len(encoded) <= 0x3c0 and packet[-0x3c0:] == encoded.ljust(0x3c0, b'\0')
        u.mem_write(BASE + section, packet)
        for offset in (0x3a6540, 0x1c0860, 0x20b2f0, 0x2d5ce0, 0x2d67b0, 0x187750, 0x1884f0,
                       0x25a470, 0x25a590, 0x9c5060, 0xef98f0):
            u.mem_write(BASE + offset, b'\xc3')
            u.hook_add(UC_HOOK_CODE, self.native, None, BASE + offset, BASE + offset)
        self.count = 0

    def read(self, at):
        data = bytes(self.uc.mem_read(at, 512))
        end = next(i for i in range(0, 512, 2) if data[i:i+2] == b'\0\0')
        return data[:end].decode('utf-16le')

    def string(self, text):
        self.at += 0x1000
        assert self.at < HEAP + 0x30000
        self.uc.mem_write(self.at, (text + '\0').encode('utf-16le'))
        return self.at

    def native(self, u, pc, size, _):
        where = pc - BASE
        a, b, c, d, sp = (u.reg_read(r) for r in (
            UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9, UC_X86_REG_RSP))
        assert sp % 16 == 8, (hex(where), hex(sp))
        out = 1
        if where == 0xef98f0:
            return  # The security-cookie check preserves the function's return value.
        if where == 0x20b2f0:
            out = 269
        elif where == 0x1c0860:
            out = self.string('')
        elif where == 0x2d5ce0:
            # No stock localized name for any of the custom slots.
            self.lookups.append(a)
            out = self.string({0x14fc + 20: '在指定兵数以下', 0x14fc + 1: '[条件001]',
                               0x1485 + 5: '攻军'}.get(a, ''))
        elif where == 0x2d67b0:
            out = self.string({0x815: '%s%s', 0x81b: '使自部队', 0x698: '、',
                               0x353: '', 0x816: ''}.get(a, ''))
        elif where == 0x1884f0:
            assert c == 0x1000
            fmt = self.read(d)
            args = []
            for i, kind in enumerate(re.findall('%([ds])', fmt)):
                addr = sp + 40 + 8*i
                args.append(self.read(int.from_bytes(u.mem_read(addr, 8), 'little')) if kind == 's'
                            else int.from_bytes(u.mem_read(addr, 4), 'little', signed=True))
            text = fmt % tuple(args)
            output = (text + '\0').encode('utf-16le')
            assert HEAP < b < HEAP + 0x30000 and len(output) <= c and len(text) < 100
            u.mem_write(b, output)
            self.fragments.append((fmt, text))
        elif where == 0x9c5060:
            out = len(self.read(a))
        elif where in (0x25a470, 0x25a590):
            # Only reached for an unbound stock effect.
            self.stock = True
            out = int(bool(self.read(b)))
        u.reg_write(UC_X86_REG_RAX, out)

    def run(self, first, v1, second=0, v2=0, lines=0, stock=False, conditions=(20, 1)):
        u = self.uc
        self.fragments, self.lookups, self.stock = [], [], False
        self.at = HEAP + 0x2000
        u.mem_write(OBJ+0xa4, bytes([conditions[0]]))
        u.mem_write(OBJ+0xac, bytes([conditions[1]]))
        u.mem_write(OBJ+0xb6, struct.pack('<Bx h Bx h', first, v1, second, v2))
        record = bytes(u.mem_read(OBJ, 0x100))
        u.mem_write(STACK, struct.pack('<Q', RET))
        for n, reg in enumerate(SAVED):
            u.reg_write(reg, HEAP + 0x800 + n)
        u.reg_write(UC_X86_REG_RSP, STACK)
        u.reg_write(UC_X86_REG_RCX, OBJ)
        u.reg_write(UC_X86_REG_RDX, lines)
        u.emu_start(BASE+0x467190, RET, count=4096)
        assert u.reg_read(UC_X86_REG_RIP) == RET and u.reg_read(UC_X86_REG_RSP) == STACK + 8
        assert all(u.reg_read(r) == HEAP + 0x800 + n for n, r in enumerate(SAVED))
        assert u.mem_read(OBJ, 0x100) == record
        assert self.stock == stock, (self.stock, first, second)
        assert self.lookups == [0x14fc+conditions[0], 0x1485+first] + ([0x1485+second] if second else [])
        result = self.read(u.reg_read(UC_X86_REG_RAX))
        self.count += 1
        return result

    def check(self, first, v1, text, second=0, v2=0, extra='', lines=0, conditions=(20, 1)):
        actual = self.run(first, v1, second, v2, lines, conditions=conditions)
        expected = ('在指定兵数以下使自部队' if conditions == (20, 1) else '[条件001]使自部队')
        expected += ('\n' if lines else '') + text
        if extra:
            expected += ('\n' if lines else '、 ') + extra
        assert actual == expected, (first, v1, second, v2, actual, expected)
        assert [t for f, t in self.fragments if f == '%s'] == [text] + ([extra] if extra else [])


def verify(image, rows):
    if not __debug__:
        raise RuntimeError('Assertions required')
    pe = pefile.PE(data=image, fast_load=True)
    mapped = pe.get_memory_mapped_image()
    old = any(s.Name.rstrip(b'\0') == b'.khbt' and s.get_data()[:4] in (b'KHB1', b'KHB2', b'KHB3') for s in pe.sections)
    names = [row.split()[1] for row in rows]
    assert sorted(names) == sorted(['mixed', 'remap', 'single'] + (['upgraded'] if old else [])
                                   + (['legacy28', 'khb2-28', 'khb3-28'] if 'legacy28' in names else ['plain', 'khb1-27', 'khb3-27']))
    for row in rows:
        _, mode, rva, bits = row.split()
        app = Composer(mapped, int(rva, 16), b64decode(bits, validate=True))
        if mode in ('legacy28', 'khb2-28', 'khb1-27', 'khb3-28', 'khb3-27'):
            assert app.slots == SLOTS
            app.check(69, 20, TEXT[2] % 20, 61, 30, TEXT[3] % 30)
            app.check(73, 5, TEXT[1] % 5, 78, 50, TEXT[0] % 50, 1, (1, 37))
            app.check(60, 2, rendered(4, 2), 42, 100, TEXT[8] % 100)
        elif mode == 'plain':
            assert app.slots == SLOTS
            app.check(88, 450, '普攻命中时 50％ 概率使目标士气减少 4 点', 60, 2, rendered(4, 2))
            app.check(60, 2, rendered(4, 2), 88, 450, '普攻命中时 50％ 概率使目标士气减少 4 点', 1)
        elif mode in ('mixed', 'upgraded'):
            assert app.slots == SLOTS
            for i, slot in enumerate(SLOTS):
                values = {4: (1, 2, 37, 99, 100, 101, 130, 150, 200, 250, 299, 350, 480, 500, 9900, 9999), 9: (11, 33, 52, 99)}
                for n in values.get(i, (1, 37, 100)):
                    t = rendered(i, n)
                    app.check(slot, n, t)
                    app.check(91, 504, '遭普攻时 50％ 概率使攻击者混乱（基础 4 日）', slot, n, t, 1)
                invalid = {4: (0, -1, 10000, 32767, -32768), 9: (0, -1, 10, 20, 30, 90, 100, 101)}
                for bad in invalid.get(i, (0, -1, 101)):
                    app.check(slot, bad, f'参数{bad}无效', 78, 25, TEXT[0] % 25)
                    app.check(78, 25, TEXT[0] % 25, slot, bad, f'参数{bad}无效', 1)
            for lines in (0, 1):
                app.check(60, 9900, rendered(4, 9900), 60, 9900, rendered(4, 9900), lines)
                app.check(60, 701, rendered(4, 701), 60, 325, rendered(4, 325), lines)
                app.check(69, 20, TEXT[2] % 20, 61, 30, TEXT[3] % 30, lines)
                app.check(73, 5, TEXT[1] % 5, 78, 50, TEXT[0] % 50, lines, (1, 37))
                if mode == 'upgraded':
                    app.check(60, 2, rendered(4, 2), 88, 450, '普攻命中时 50％ 概率使目标士气减少 4 点', lines, (1, 37))
                    app.check(90, 2, '射程增加 2 格', 60, 2, rendered(4, 2), lines, (1, 37))
                prefix = '在指定兵数以下使自部队' + ('\n' if lines else '')
                sep = '\n' if lines else '、 '
                assert app.run(5, 2, 78, 40, lines, True) == prefix + '攻军 2' + sep + TEXT[0] % 40
                assert app.run(78, 40, 5, 2, lines, True) == prefix + TEXT[0] % 40 + sep + '攻军 2'
            for idx, slot in enumerate(SLOTS[:-1]):
                app.check(slot, 24, rendered(idx, 24), slot, 48, rendered(idx, 48))
        elif mode == 'single':
            assert app.slots == bytes(9) + b'\x76'
            app.check(118, 52, TEXT[-1] % (5, 2))
            assert app.run(0, 0, 118, 52, 1, True).endswith('\n' + TEXT[-1] % (5, 2))
            app.run(41, 33, stock=True)
        else:
            assert app.slots == bytes([91, 58, 59, 60, 61, 69, 73, 78, 88, 90])
            app.check(91, 100, TEXT[0] % 100, 90, 52, TEXT[9] % (5, 2))
            app.check(60, 30, TEXT[3] % 30, 61, 2, rendered(4, 2))
            app.run(52, 25, stock=True)
        print('PASS native tooltip', mode, app.count, 'cases')
