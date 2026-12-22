"""Synthetic game-side services. Only the actual linked battle payload runs under Unicorn."""
import re
import struct
from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import (
    UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9,
    UC_X86_REG_RSP, UC_X86_REG_RIP, UC_X86_REG_XMM0, UC_X86_REG_XMM1,
    UC_X86_REG_RDI, UC_X86_REG_RSI, UC_X86_REG_RBX, UC_X86_REG_R12, UC_X86_REG_R13,
    UC_X86_REG_R14, UC_X86_REG_R15, UC_X86_REG_XMM2, UC_X86_REG_XMM3,
    UC_X86_REG_XMM6, UC_X86_REG_EFLAGS,
)

BASE = 0x140000000
ROOT, CAL, ARMY, PEOPLE = 0x60000000, 0x60100000, 0x60200000, 0x60300000
PAIR, LEFT, INFO, CTX = 0x60400000, 0x60401000, 0x60402000, 0x60403000
STACK, RET = 0x6087fff8, 0x60890000
REGS = UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9
SLOTS = [52, 58, 59, 60, 61, 69, 73, 78, 88, 90]


class Battle:
    def __init__(self, section, payload, code):
        self.exports = {k: BASE + section + int(v, 16)
                        for k, v in re.findall(r'const int (Battle\w+) = 0x([0-9A-Fa-f]+)', code)}
        self.linked = payload[:4] == b'KHB1'
        for k, at in zip(['Init', 'Panel', 'Branch', 'Clear', 'Sum1', 'Sum2', 'Combine'],
                         [0x40, 0x68, 0x90, 0xb8, len(payload)-512, len(payload)-416, len(payload)-320]):
            self.exports['Battle'+k] = BASE + section + at
        self.emu = u = Uc(UC_ARCH_X86, UC_MODE_64)
        u.mem_map(BASE, 0x2500000)
        u.mem_map(ROOT, 0x900000)
        u.mem_write(BASE + section, payload)
        self.write(BASE + 0x1fc91c0, ROOT, 8)
        self.write(ROOT + 0x85130, CAL, 8)
        self.write(ROOT + 0x7df60, ARMY, 8)
        self.write(CAL + 0x34, 0x010100c8, 4)
        self.write(PAIR, LEFT, 8)
        self.effects, self.side, self.power = {}, {}, {}
        self.statuses, self.finished, self.chances, self.strikes = [], [], [], []
        self.native_injury, self.immune, self.lucky, self.protected = None, False, True, False
        self.power_cursor = 0
        self.checks = 0
        for rva in (0x20a2d0, 0x299a40, 0x2107c0, 0x2f21f0, 0x243de0, 0x20ce70, 0x27c620,
                    0x2bbc40, 0x3a9e40, 0x234150, 0x166110, 0x67390, 0x249180, 0x166590,
                    0x16a750, 0x15f260, 0x161de0, 0x3a8c90, 0x20fcd0, 0x16a280):
            u.mem_write(BASE + rva, b'\xc3')
            u.hook_add(UC_HOOK_CODE, self.native, None, BASE + rva, BASE + rva)

    def write(self, address, value, size=2):
        self.emu.mem_write(address, value.to_bytes(size, 'little'))

    def read(self, address, size=2):
        return int.from_bytes(self.emu.mem_read(address, size), 'little')

    def native(self, u, pc, size, _):
        rva = pc - BASE
        a, b, c, d = (u.reg_read(reg) for reg in REGS)
        value = 1
        if rva == 0x20a2d0:
            value = self.side[a]
        elif rva == 0x299a40:
            value = int(a != b and {a, b} != {2, 3})
        elif rva == 0x2107c0:
            value = 0
        elif rva == 0x243de0:
            table = [0]*119
            for k, n in self.effects.get(a, {}).items():
                table[SLOTS[k-6] if 6 <= k <= 15 else k] = n
            u.mem_write(c, struct.pack('<119i', *table))
        elif rva == 0x20ce70:
            value = self.power[a]
        elif rva == 0x27c620:
            value = abs(a-b)
        elif rva == 0x2bbc40:
            self.check('confusion status id', c, 0)
            self.statuses.append((a, d))
        elif rva == 0x3a9e40:
            self.chances.append(a)
            value = int(self.lucky)
        elif rva == 0x234150:
            if self.native_injury is not None:
                self.write(self.person(a)+0x198, self.native_injury, 1)
            if not self.protected:
                # The native defeat routine reaches the injury code only after its protection checks.
                u.reg_write(UC_X86_REG_RCX, self.person(a))
                u.reg_write(UC_X86_REG_RIP, self.exports['BattleInjury'])
        elif rva == 0x166110:
            self.finished.append((a, b, c, d))
        elif rva == 0x67390:
            value = a
        elif rva == 0x249180:
            delta = struct.unpack('<i', struct.pack('<I', b & 0xffffffff))[0]
            if not self.immune:
                self.write(a + 0x1a, max(0, self.read(a + 0x1a, 1)+delta), 1)
        elif rva == 0x166590:
            dst = ARMY + self.read(PAIR + 8)*512
            loss = self.read(INFO+0x20)+self.read(INFO+0x22)
            self.write(dst+0x16, max(0, self.read(dst+0x16)-loss))
        elif rva == 0x16a750:
            dst = ARMY + b*512
            self.strikes.append((dst, c))
            self.write(dst+0x16, max(0, self.read(dst+0x16)-c))
        elif rva == 0x15f260:
            value = (1000, 600)[self.power_cursor % 2]
            self.power_cursor += 1
        u.reg_write(UC_X86_REG_RAX, value)

    def call(self, name, *args):
        u = self.emu
        for reg, arg in zip(REGS, args):
            u.reg_write(reg, arg)
        u.reg_write(UC_X86_REG_RSP, STACK)
        self.write(STACK, RET, 8)
        for i, arg in enumerate(args[4:]):
            self.write(STACK+40+i*8, arg, 8)
        u.emu_start(self.exports['Battle'+name], RET, count=2000000)
        if u.reg_read(UC_X86_REG_RIP) != RET:
            raise AssertionError(f'{name} did not return')
        return u.reg_read(UC_X86_REG_RAX) & 0xffffffff

    def person(self, u):
        return PEOPLE + self.read(u+0x12)*0x400

    def army(self, slot, side, tile=20, troops=10000, strength=80):
        u = ARMY + slot*512
        self.write(ROOT + 0x7df60 + slot*8, u, 8)
        self.write(u, BASE + 0x123e288, 8)
        self.write(u+0x10, 1, 1)
        self.write(u+0x12, slot+100)
        self.write(u+0x16, troops)
        self.write(u+0x1a, 80, 1)
        self.write(u+0x2a, tile)
        p = self.person(u)
        self.write(ROOT + 0x148 + 8*(slot+100), p, 8)
        self.write(p+0x10, slot+100)
        self.write(p+0x129, 100, 1)
        self.write(p+0x198, 0, 1)
        self.power[p], self.side[u], self.effects[u] = strength, side, {}
        self.call('Start', u)
        return u

    def normal(self, attacker, defender, amount):
        for address, unit in [(LEFT, attacker), (PAIR+8, defender)]:
            self.write(address, (unit-ARMY)//512)
            self.write(address+4, 27, 4)
        self.write(INFO + 0x20, amount)
        self.write(INFO + 0x22, 0)
        before = self.read(defender+0x16)
        self.call('Normal', 0, PAIR, INFO)
        return before-self.read(defender+0x16)

    def attack(self, defender):
        rate = self.effects.get(defender, {}).get(9, 0)
        if self.linked:
            u = self.emu
            u.reg_write(UC_X86_REG_RDI, defender)
            u.reg_write(UC_X86_REG_R14, 1)
            self.write(STACK+0x38+4*SLOTS[3], rate, 4)
            for reg, value in [(UC_X86_REG_XMM6, 0x42480000), (UC_X86_REG_XMM3, 0x40000000),
                               (UC_X86_REG_XMM2, 0x3f800000)]:
                u.reg_write(reg, value)
            self.call('Panel')
            return struct.unpack('<f', struct.pack('<I', u.reg_read(UC_X86_REG_XMM6) & 0xffffffff))[0]
        self.write(INFO+0x100+4*SLOTS[3], rate, 4)
        self.emu.reg_write(UC_X86_REG_XMM1, 0x42c80000)
        self.call('Attack', defender, 0, 1, INFO+0x100)
        return struct.unpack('<f', struct.pack('<I', self.emu.reg_read(UC_X86_REG_XMM0) & 0xffffffff))[0]

    def check(self, what, value, expected):
        if value != expected:
            raise AssertionError((what, value, expected))
        self.checks += 1

    def fight(self):
        a, b = self.army(1, 1, strength=100), self.army(2, 2)
        self.effects[a], self.effects[b] = {6: 25, 10: 12}, {6: 25, 7: 8, 9: 15}
        if self.linked:
            self.emu.reg_write(UC_X86_REG_RSI, b)
            self.emu.reg_write(UC_X86_REG_R13, INFO)
            self.emu.reg_write(UC_X86_REG_RAX, 10000)
            self.write(b+0x16, 0)
            self.write(INFO+8, 42, 4)
            self.call('Init')
            self.check('initial troop stub', self.read(b+0x16), 10000)
            self.check('initial replay edi', self.emu.reg_read(UC_X86_REG_RDI), 42)
        self.check('wall', self.normal(a, b, 1500), 800)
        self.check('single reflection', self.read(a+0x16), 9800)
        self.check('cut first hit', self.read(self.person(b)+0x129, 1), 84)
        self.check('small hit', self.normal(a, b, 300), 300)
        self.check('not twice', self.read(self.person(b)+0x129, 1), 84)
        self.check('same attacker twice', self.attack(b), 130)
        for _ in range(3):
            self.normal(a, b, 50)
        self.check('four stacks', self.attack(b), 160)
        self.write(CAL+0x37, 2, 1)
        self.check('next day', self.attack(b), 100)
        self.normal(a, b, 50)
        self.check('next day cut', self.read(self.person(b)+0x129, 1), 68)
        c = self.army(3, 1, strength=100)
        self.effects[c] = {10: 12}
        self.normal(c, b, 50)
        self.check('cut daily cap', self.read(self.person(b)+0x129, 1), 54)
        self.effects[b], self.effects[a] = {}, {8: 6}
        self.write(a+0x16, 7001)
        self.check('blood pre-threshold', self.normal(a, b, 100), 112)
        self.write(a+0x16, 7000)
        self.check('blood threshold', self.normal(a, b, 100), 118)
        self.effects[a] = {14: 20}
        self.check('morale reduction', self.normal(a, b, 1000), 800)
        self.check('morale paid', self.read(b+0x1a, 1), 76)
        self.immune = True
        self.check('immune troop conservation', self.normal(a, b, 1000), 1000)
        self.immune = False
        self.effects[b] = {15: 33}
        self.effects[c] = {13: 3}
        self.write(c+0x2a, 23)
        d = self.army(4, 1, 24)
        e = self.army(5, 3, 20)
        self.write(b+0x16, 0)
        self.call('Defeat', b, a, 0, 1, 0)
        self.check('last plan radius and duration', sorted(self.statuses), [(a, 12), (c, 12)])
        self.check('last plan does not change morale', self.read(a+0x1a, 1), 80)
        self.check('injury odds', self.chances, [25])
        self.check('injury applied once', self.read(self.person(b)+0x198, 1), 1)
        self.call('Defeat', b, a, 0, 1, 0)
        self.check('no duplicate defeat', len(self.statuses), 2)
        self.check('one victory elsewhere', self.normal(c, e, 100), 103)
        self.call('Start', c)
        self.check('fresh sortie', self.normal(c, e, 100), 100)
        self.check('friendly combat unchanged', self.normal(c, d, 100), 100)
        self.call('Load', 0, 0, 0)
        self.check('reset daily stacks', self.attack(b), 100)

    def safeguards(self):
        self.call('Reset')
        a, b = self.army(1, 1, strength=100), self.army(2, 2)
        self.effects[a], self.effects[b] = {10: 12}, {7: 5, 9: 15}
        for at, size, invalid in [(0x10, 1, 2), (0, 8, BASE), (0x10, 1, 0)]:
            before = self.read(b+at, size)
            self.write(b+at, invalid, size)
            self.check('skip noncombat unit', self.normal(a, b, 1000), 1000)
            self.write(b+at, before, size)
            self.check('skip noncombat officer', self.read(self.person(b)+0x129, 1), 100)
            self.check('skip noncombat stack', self.attack(b), 100)
        self.chances.clear()
        for protected, injury, immunity, hp, expected, chance in [
            (True, None, False, 50, 0, []), (False, 1, False, 50, 1, []),
            (False, None, True, 50, 0, []), (False, None, False, 50, 1, [25]),
            (False, None, False, 40, 1, [50]), (False, None, False, 10, 1, [75]),
        ]:
            b = self.army(2, 2)
            self.write(self.person(b)+0x129, hp, 1)
            self.protected, self.native_injury = protected, injury
            self.effects[b] = {53: int(immunity)}
            self.normal(a, b, 100)
            self.check('cut actual hp', self.read(self.person(b)+0x129, 1), max(1, hp-16))
            self.write(b+0x16, 0)
            self.call('Defeat', b, a, 0, 1, 0)
            self.check('native protections', self.read(self.person(b)+0x198, 1), expected)
            self.check('injury chance', self.chances, chance)
            self.chances.clear()
        self.call('Reset')
        b = self.army(2, 2)
        self.effects[b] = {15: 52}
        self.statuses.clear()
        self.write(b+0x16, 0)
        self.call('Defeat', b, a, 0, 0, 0)
        self.check('disbanding', self.statuses, [])
        self.write(a+0x2a, 25)
        for i in (3, 4, 5):
            self.write(ARMY+i*512+0x16, 0)
        self.call('Defeat', b, a, 0, 1, 0)
        self.check('configured 52', self.statuses, [(a, 8)])
        self.call('Reset')
        b = self.army(2, 2)
        self.effects[a] = {14: 20}
        self.write(b+0x1a, 2, 1)
        self.check('limited morale', self.normal(a, b, 1000), 900)
        self.check('limited morale paid', self.read(b+0x1a, 1), 0)

    def bridge(self):
        u = self.emu
        v = INFO+0x400
        for slot, first, second, expected in [(52, 25, 40, 40), (58, 12, 8, 8), (90, 52, 70, 52),
                                              (42, 100, 200, 300)]:
            u.reg_write(UC_X86_REG_R12, v)
            u.reg_write(UC_X86_REG_RDI, slot)
            self.call('Sum1', 0, first)
            self.call('Sum2', second, 0)
            self.check('two effect slots', self.read(v+4*slot, 4), expected)
        u.reg_write(UC_X86_REG_RBX, CTX)
        self.write(CTX+0x24, 1, 4)
        self.call('Clear')
        self.check('new game replay', self.read(CTX+0x24, 4), 0)
        for flag in (0, 1):
            self.write(CTX+0x30, flag, 4)
            self.write(STACK+0x40, ARMY+1024, 8)
            u.reg_write(UC_X86_REG_R12, 27)
            u.reg_write(UC_X86_REG_R14, 741)
            u.reg_write(UC_X86_REG_R15, CTX)
            self.call('Branch')
            self.check('segment no tactic', u.reg_read(UC_X86_REG_R14), 741)
            self.check('segment ZF replay', (u.reg_read(UC_X86_REG_EFLAGS) >> 6) & 1, 1-flag)

    def tactics(self):
        # The synthetic tactic visits two targets. Each segment and troop commit runs through
        # the linked native payload, with fixed base power and no random variation.
        a, b = self.army(1, 1, 20), self.army(2, 2, 20)
        c, d = self.army(3, 2, 21), self.army(4, 1, 22, 120)
        self.effects[a] = {11: 25}
        self.effects[b] = {12: 30, 9: 15}
        self.write(CTX+0x10, a, 8)
        self.write(CTX+0x30, 1, 4)
        pc = BASE + 0x168690
        thunk = bytearray.fromhex('4883ec38')

        def invoke(name):
            disp = self.exports['Battle'+name] - (pc+len(thunk)+5)
            thunk.extend(b'\xe8'+struct.pack('<i', disp))

        for index, unit in [(2, b), (3, c)]:
            thunk.extend(bytes.fromhex('31c931d2'))
            invoke('Power')
            thunk.extend(bytes.fromhex('4189c0') + b'\xb9' + struct.pack('<I', CTX))
            thunk.extend(b'\xba'+struct.pack('<I', unit)+bytes.fromhex('41b91b000000'))
            invoke('Segment')
            thunk.extend(bytes.fromhex('4189c0b91b000000ba') + struct.pack('<I', index))
            thunk.extend(bytes.fromhex('41b91b000000c744242001000000'))
            invoke('Direct')
        thunk.extend(bytes.fromhex('4883c438c3'))
        self.emu.mem_write(pc, bytes(thunk))
        self.chances.clear()
        self.call('Cast', 0, 0, CTX)
        self.call('Tactic', CTX, 0, 0, 0, 0)
        self.check('one random draw for two targets', self.chances, [25])
        self.check('half power echo and transfer capacity', self.strikes,
                   [(b, 880), (c, 600), (b, 500), (c, 300)])
        self.check('other enemy extinguished', self.read(d+0x16), 0)
        self.check('redirect credited to victim', self.finished, [(27, 4, 27, 2)])
        self.check('caster excluded', self.read(a+0x16), 10000)
        self.check('avoid echo wrapping', self.call('Aggregate', 65000, 800), 65535)
        if self.linked:
            self.emu.reg_write(UC_X86_REG_RBX, INFO)
            self.emu.reg_write(UC_X86_REG_RSI, 60000)
            self.emu.reg_write(UC_X86_REG_R14, 10000)
            self.call('Combine')
            self.check('aggregate stub +28h saturated', self.read(INFO+0x28, 4), 65535)
        self.check('one hit including echo', self.attack(b), 115)
        self.strikes.clear()
        self.call('Tactic', CTX, 1, 0, 0, 0)
        self.check('same cast second damage effect rolls once', self.chances, [25])
        self.check('second damage effect', self.strikes, [(b, 1000), (c, 600), (b, 500), (c, 300)])
        self.check('one hit including second slot', self.attack(b), 115)
        self.strikes.clear()
        self.lucky = False
        self.call('Cast', 0, 0, CTX)
        self.call('Tactic', CTX, 0, 0, 0, 0)
        self.check('no repeat or remaining recipient', self.strikes, [(b, 1000), (c, 600)])
        self.check('new cast rolls again', self.chances, [25, 25])
        self.check('new cast adds another stack', self.attack(b), 130)


def run_battle(section, payload, code):
    test = Battle(section, payload, code)
    if test.linked:
        test.bridge()
    test.fight()
    test.safeguards()
    test.tactics()
    print('PASS battle synthetic-service checks', test.checks)
