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
        self.linked = payload[:4] in (b'KHB1', b'KHB2', b'KHB3', b'KHB4')
        self.slots = payload[32:42] if self.linked else SLOTS
        self.state = BASE + section + 0x8000
        end = len(payload) - {b'KHB2': 0x600, b'KHB3': 0x600, b'KHB4': 0x800}.get(payload[:4], 0)
        for k, at in zip(['Init', 'Panel', 'Branch', 'Clear', 'Sum1', 'Sum2', 'Combine'],
                         [0x40, 0x68, 0x90, 0xb8, end-512, end-416, end-320]):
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
        self.synchronous = self.prevent_loss = False
        self.rout_clears = False
        self.retire = None
        self.morale_limit = 100
        self.defeat_hp = []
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
                table[self.slots[k-6] if 6 <= k <= 15 else k] = n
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
            self.defeat_hp.append(self.read(self.person(a)+0x129, 1))
            if self.retire == a:
                self.write(a+0x10, 0, 1)
                self.write(a+0x12, 0)
                return
            if self.native_injury is not None:
                self.write(self.person(a)+0x198, self.native_injury, 1)
            if not self.protected:
                # The native defeat routine reaches the injury code only after its protection checks.
                u.reg_write(UC_X86_REG_RCX, self.person(a))
                u.reg_write(UC_X86_REG_RIP, self.exports['BattleInjury'])
        elif rva == 0x166110:
            self.finished.append((a, b, c, d))
            if self.synchronous:
                self.finish_now(ARMY+b*512, ARMY+d*512)
        elif rva == 0x67390:
            value = a
        elif rva == 0x249180:
            delta = struct.unpack('<i', struct.pack('<I', b & 0xffffffff))[0]
            if not self.immune:
                self.write(a + 0x1a, max(0, self.read(a + 0x1a, 1)+max(delta, -self.morale_limit)), 1)
                if self.rout_clears and not self.read(a+0x1a, 1):
                    self.write(a+0x16, 0)
                    if self.synchronous:
                        self.finish_now(a, ARMY+self.read(LEFT)*512)
        elif rva == 0x166590:
            dst = ARMY + self.read(PAIR + 8)*512
            loss = self.read(INFO+0x20)+self.read(INFO+0x22)
            if not self.prevent_loss:
                self.write(dst+0x16, max(0, self.read(dst+0x16)-loss))
            if self.synchronous and not self.read(dst+0x16):
                self.finish_now(dst, ARMY+self.read(LEFT)*512)
        elif rva == 0x16a750:
            dst = ARMY + b*512
            self.strikes.append((dst, c))
            self.write(dst+0x16, max(0, self.read(dst+0x16)-c))
        elif rva == 0x15f260:
            value = (1000, 600)[self.power_cursor % 2]
            self.power_cursor += 1
        u.reg_write(UC_X86_REG_RAX, value)

    def finish_now(self, dst, src):
        # Tail-call the production defeat handler before the original damage service returns.
        for reg, arg in zip(REGS, (dst, src, 0, 1)):
            self.emu.reg_write(reg, arg)
        self.emu.reg_write(UC_X86_REG_RIP, self.exports['BattleDefeat'])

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

    def normal(self, attacker, defender, amount, special=0):
        for address, unit in [(LEFT, attacker), (PAIR+8, defender)]:
            self.write(address, (unit-ARMY)//512)
            self.write(address+4, 27, 4)
        self.write(INFO + 0x20, amount)
        self.write(INFO + 0x22, special)
        before = self.read(defender+0x16)
        self.call('Normal', 0, PAIR, INFO)
        return before-self.read(defender+0x16)

    def attack(self, defender):
        rate = self.effects.get(defender, {}).get(9, 0)
        if self.linked:
            u = self.emu
            u.reg_write(UC_X86_REG_RDI, defender)
            u.reg_write(UC_X86_REG_R14, 1)
            self.write(STACK+0x38+4*self.slots[3], rate, 4)
            for reg, value in [(UC_X86_REG_XMM6, 0x42480000), (UC_X86_REG_XMM3, 0x40000000),
                               (UC_X86_REG_XMM2, 0x3f800000)]:
                u.reg_write(reg, value)
            self.call('Panel')
            return struct.unpack('<f', struct.pack('<I', u.reg_read(UC_X86_REG_XMM6) & 0xffffffff))[0]
        self.write(INFO+0x100+4*self.slots[3], rate, 4)
        self.emu.reg_write(UC_X86_REG_XMM1, 0x42c80000)
        self.call('Attack', defender, 0, 1, INFO+0x100)
        return struct.unpack('<f', struct.pack('<I', self.emu.reg_read(UC_X86_REG_XMM0) & 0xffffffff))[0]

    def check(self, what, value, expected):
        if value != expected:
            raise AssertionError((what, value, expected))
        self.checks += 1

    def fight(self):
        a, b = self.army(1, 1, strength=100), self.army(2, 2)
        self.effects[a], self.effects[b] = {6: 25, 10: 600}, {6: 25, 7: 8, 9: 15}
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
        self.check('cut first hit', self.read(self.person(b)+0x129, 1), 93)
        self.check('small hit', self.normal(a, b, 300), 300)
        self.check('second attack same day', self.read(self.person(b)+0x129, 1), 86)
        self.check('same attacker twice', self.attack(b), 130)
        for _ in range(3):
            self.normal(a, b, 50)
        self.check('four stacks', self.attack(b), 160)
        self.write(CAL+0x37, 2, 1)
        self.check('next day retains four stacks', self.attack(b), 160)
        self.normal(a, b, 50)
        self.check('next day cut', self.read(self.person(b)+0x129, 1), 58)
        c = self.army(3, 1, strength=100)
        self.effects[c] = {10: 600}
        self.normal(c, b, 50)
        self.check('cut multiple attackers', self.read(self.person(b)+0x129, 1), 51)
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
        self.check('reset sortie stacks', self.attack(b), 100)

    def accuracy(self):
        # TC-F01-016/017. Same pair on the same day, another target, multiple attackers.
        self.call('Reset')
        a, b = self.army(1, 1, strength=100), self.army(2, 2, strength=80)
        c, d = self.army(3, 1, strength=80), self.army(4, 2, strength=120)
        self.lucky = True
        self.effects[a], self.effects[c] = {10: 2}, {10: 1400}
        self.effects[b] = {9: 30}
        for source, target, hp in [(a, b, 97), (a, b, 94), (a, d, 99), (c, b, 80), (c, d, 87)]:
            self.normal(source, target, 25)
            self.check('repeat cut with strength adjustment', self.read(self.person(target)+0x129, 1), hp)
        self.check('three troop losses today', self.attack(b), 190)
        self.write(CAL+0x37, 3, 1)
        self.effects[a] = {10: 2, 14: 100}
        self.check('full morale conversion', self.normal(a, b, 50), 0)
        self.check('no extra stack without lost troops', self.attack(b), 190)
        self.check('no cut on full conversion', self.read(self.person(b)+0x129, 1), 80)
        self.check('morale fractional remainder', self.normal(a, b, 99), 49)
        self.check('actual loss after conversion', self.read(self.person(b)+0x129, 1), 77)
        self.check('per-settlement morale cap', self.normal(a, b, 900), 500)
        self.check('three conversions cost 1+1+8', self.read(b+0x1a, 1), 70)

    def ten_day_period(self):
        # TC-F01-019/020. The panel may run before the day is processed by BattleRound.
        self.call('Reset')
        self.write(CAL+0x34, 0x010100c8, 4)
        a, b, c = self.army(1, 1), self.army(2, 2), self.army(3, 1)
        self.effects[a], self.effects[b], self.effects[c] = {10: 200}, {9: 15}, {10: 4000}

        def panel(label, expected):
            state = bytes(self.emu.mem_read(self.state, 0x20000))
            for _ in range(2):
                self.check(label, self.attack(b), expected)
            self.check('panel is read-only', bytes(self.emu.mem_read(self.state, 0x20000)) == state, True)

        hp = 100
        for day, before, after in [(1, 100, 115), (2, 115, 130), (10, 130, 145),
                                   (11, 100, 115), (20, 115, 130), (21, 100, 115), (30, 115, 130)]:
            self.write(CAL+0x37, day, 1)
            panel('before day '+str(day), before)
            if day in (2, 10, 21):
                self.call('Round', 0)
                panel('after day update '+str(day), before)
            self.normal(a, b, 50)
            hp -= 2
            self.check('each hit applies stamina', self.read(self.person(b)+0x129, 1), hp)
            panel('after hit '+str(day), after)
        self.normal(a, b, 50)
        self.check('same day repeat', self.read(self.person(b)+0x129, 1), hp-2)
        self.normal(c, b, 50)
        self.check('no 30-point ceiling', self.read(self.person(b)+0x129, 1), hp-42)
        panel('four hits across two days', 160)
        # Month/year comparisons must also distinguish dates in the same third of a month.
        for year, month, day in [(200, 2, 1), (200, 3, 1), (200, 12, 30), (201, 1, 1), (202, 1, 1)]:
            self.write(CAL+0x34, (day << 24) | (month << 16) | year, 4)
            panel('month or year changed', 100)
            self.normal(a, b, 50)
            panel('new month starts at one stack', 115)
        self.normal(c, b, 50)
        self.check('other attackers retain 1 hp', self.read(self.person(b)+0x129, 1), 1)
        self.write(CAL+0x37, 2, 1)
        self.normal(c, b, 50)
        self.check('new day retaining one HP', self.read(self.person(b)+0x129, 1), 1)
        panel('new day in same period', 145)
        self.write(CAL+0x37, 11, 1)
        self.call('Round', 0)
        self.write(CAL+0x37, 19, 1)
        panel('idle at beginning of period', 100)
        self.normal(a, b, 50)
        panel('first hit after idle', 115)
        self.call('Start', b)
        panel('new sortie', 100)
        self.normal(a, b, 50)
        self.normal(a, b, 50)
        panel('sortie active', 130)
        self.write(b+0x12, self.read(c+0x12))
        panel('leader replaced', 100)
        self.normal(a, b, 50)
        panel('replacement first hit', 115)
        self.call('Load', 0, 0, 0)
        panel('load resets all stacks', 100)
        self.normal(a, b, 50)
        panel('first hit after load', 115)
        self.write(self.person(b)+0x129, 100, 1)
        self.write(CAL+0x37, 22, 1)
        self.normal(c, b, 50)
        self.normal(c, b, 50)
        self.check('two guaranteed 40-point cuts', self.read(self.person(b)+0x129, 1), 20)
        self.write(CAL+0x37, 23, 1)
        self.normal(c, b, 50)
        self.check('day two hp floor', self.read(self.person(b)+0x129, 1), 1)
        panel('period stacks independent of hp floor', 145)
        self.write(CAL+0x34, 0x030200ca, 4)  # Year 202, February 3, actual 269 value.
        self.effects[b] = {9: 30}
        self.normal(a, b, 50)
        panel('day 3 +30 percent', 130)
        self.write(CAL+0x37, 4, 1)
        self.normal(a, b, 50)
        panel('day 4 +60 percent', 160)
        self.write(CAL+0x37, 10, 1)
        panel('day 10 still +60 percent', 160)
        self.write(CAL+0x37, 11, 1)
        panel('day 11 no bonus before first hit', 100)
        self.normal(a, b, 50)
        panel('day 11 +30 percent', 130)

    def stamina(self):
        # TC-F01-022. Real linked x64, deterministic random service and explicit settlements.
        def setup(value=2, health=100, troops=10000, difference=0):
            self.call('Reset')
            a = self.army(1, 1, strength=80+difference)
            b = self.army(2, 2, troops=troops)
            self.write(self.person(b)+0x129, health, 1)
            self.effects[a] = {10: value}
            self.lucky, self.immune, self.prevent_loss, self.synchronous = True, False, False, False
            self.protected, self.native_injury, self.morale_limit = False, None, 100
            self.rout_clears, self.retire = False, None
            self.chances.clear()
            self.defeat_hp.clear()
            return a, b

        def hp(unit):
            return self.read(self.person(unit)+0x129, 1)

        a, b = setup()
        for lucky, expected in [(False, 100), (True, 98), (True, 96), (False, 96)]:
            self.lucky = lucky
            self.normal(a, b, 50)
            self.check('independent old value rolls', hp(b), expected)
        self.check('one 50 percent draw per ordinary hit', self.chances, [50]*4)
        for value, expected, draws in [(1,99,[50]), (2,98,[50]), (99,1,[50]), (100,99,[]), (101,99,[1]),
                                       (130,99,[30]), (150,99,[50]), (250,98,[50]), (299,98,[99]),
                                       (350,97,[50]), (480,96,[80]), (500,95,[]), (4000,60,[]),
                                       (9900,1,[]), (9999,1,[99]), (0,100,[]), (10000,100,[])]:
            a, b = setup(value)
            self.normal(a, b, 50)
            self.check('stamina amount '+str(value), hp(b), expected)
            self.check('stamina chance '+str(value), self.chances, draws)
        for diff, adjustment in [(-60,-2),(-30,-2),(-29,-1),(-15,-1),(-14,0),(0,0),
                                 (14,0),(15,1),(29,1),(30,2),(60,2)]:
            a, b = setup(500, difference=diff)
            self.normal(a, b, 50)
            self.check('strength difference '+str(diff), hp(b), 95-adjustment)
        a, b = setup(4000)
        for remaining in [60, 20, 1, 1]:
            self.normal(a, b, 25)
            self.check('no 30-point cap, floor one', hp(b), remaining)
        self.check('guaranteed consumes no random draw', self.chances, [])

        a, b = setup(250)
        self.effects[b] = {6: 50, 10: 250}
        self.normal(a, b, 0, 100)
        self.normal(a, b, 0)
        self.prevent_loss = True
        self.normal(a, b, 50)
        self.check('special-only, zero and cancelled normal', (hp(a),hp(b),self.chances), (100,100,[]))
        self.prevent_loss = False
        self.normal(a, b, 50, 100)
        self.check('combined damage only one draw, no reflected stamina', (hp(a),hp(b),self.chances), (100,98,[50]))
        self.normal(a, self.army(3, 1), 50)
        self.check('friendly does not roll', self.chances, [50])
        for normal, special, limit, paid, expected in [(50,0,100,0,100), (50,50,100,0,100),
                (50,0,0,50,98), (0,50,0,50,100), (100,0,1,50,98), (51,0,100,1,98)]:
            a, b = setup(250)
            self.effects[a][14] = 100
            self.morale_limit = limit
            self.check('loss net of morale', self.normal(a, b, normal, special), paid)
            self.check('stamina only on actual ordinary loss', (hp(b),self.chances), (expected, [50] if expected<100 else []))

        for synchronous in (False, True):
            a, b = setup(250, health=31)
            self.effects[a][14] = 100
            self.write(b+0x1a, 1, 1)
            self.synchronous, self.rout_clears = synchronous, True
            self.normal(a, b, 50)
            self.check('morale rout can clear all troops', (self.read(b+0x16), self.read(b+0x1a,1)), (0,0))
            self.check('rout cleanup is not an ordinary loss', (hp(b),self.chances), (31,[]))
        a, b = setup(250)
        self.effects[a][14] = self.effects[b][6] = 100
        self.write(a+0x16, 50)
        self.synchronous, self.immune, self.retire = True, True, a
        self.check('immunity recovery loss', self.normal(a, b, 50), 50)
        self.check('reflection retires attacking unit', self.read(a+0x10,1), 0)
        self.check('ordinary loss is counted before caster retirement', (hp(b),self.chances), (98,[50]))
        for converted in (False, True):
            for succeeds in (False, True):
                a, b = setup(250, health=31, troops=50)
                self.synchronous, self.lucky = True, succeeds
                if converted:
                    self.effects[a][14], self.immune = 100, True
                self.normal(a, b, 50)
                expected = 29 if succeeds else 31
                self.check('immediate defeat sees adjusted stamina exactly once', (hp(b),self.defeat_hp), (expected,[expected]))
                self.check('injury uses post-cut 30 threshold', self.chances, [50,50] if succeeds else [50])
                self.check('only success marked', self.read(self.person(b)+0x198,1), int(succeeds))
        a, b = setup(250, health=1)
        self.normal(a, b, 50)
        self.write(b+0x16, 0)
        self.call('Defeat', b, a, 0, 1, 0)
        self.check('no injury mark at one hp', (hp(b),self.read(self.person(b)+0x198,1)), (1,0))
        a, b = setup(250, health=31)
        self.normal(a, b, 50)
        self.write(b+0x16, 0)
        self.call('Defeat', b, a, 0, 1, 0)
        self.check('delayed defeat reads earlier cut without reroll', (self.chances,hp(b)), ([50,50],29))

    def independent_morale(self, packet):
        # 2.7 custom 088 is a separate native hit path. Drive both in order with opposite outcomes.
        assert self.slots[4] == 60 and len(packet) == 8+0x121
        u = self.emu
        u.mem_write(BASE+0x16abd1, packet[:8])
        u.mem_write(BASE+0x21dd400, packet[8:])
        for service in (0x160620, 0x337000):
            u.mem_write(BASE+service, b'\xc3')
        for stamina, morale in [(True,False), (False,True), (True,True), (False,False)]:
            self.call('Reset')
            self.chances.clear()
            a, b = self.army(1, 1), self.army(2, 2)
            self.effects[a] = {10:2, 88:450}
            self.lucky = stamina
            self.normal(a, b, 50)
            self.lucky = morale
            u.reg_write(UC_X86_REG_R15, a)
            u.reg_write(UC_X86_REG_RSI, b)
            u.reg_write(UC_X86_REG_RSP, STACK-8)
            u.emu_start(BASE+0x16abd1, BASE+0x16abd9, count=4096)
            self.check('088 hook returned', u.reg_read(UC_X86_REG_RIP), BASE+0x16abd9)
            self.check('two independent draws', self.chances, [50,50])
            self.check('060 independent', self.read(self.person(b)+0x129, 1), 98 if stamina else 100)
            self.check('088 independent', self.read(b+0x1a, 1), 76 if morale else 80)

    def safeguards(self):
        self.call('Reset')
        a, b = self.army(1, 1, strength=100), self.army(2, 2)
        self.effects[a], self.effects[b] = {10: 1500}, {7: 5, 9: 15}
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

    def collect_values(self, packet):
        # Execute the stock signed-word clamps and patched entry calls for both columns and loops.
        assert len(packet) == 0x7e
        u = self.emu
        u.mem_write(BASE+0x243ed2, packet[:0x3f])
        u.mem_write(BASE+0x2441c2, packet[0x3f:])
        v, record = INFO+0x400, CTX+0x500
        for loop, ptr, counter, bound, starts, stop in [
                (1, UC_X86_REG_RBX, UC_X86_REG_RAX, UC_X86_REG_R14, [0x243ee6,0x243ed2], 0x243f11),
                (2, UC_X86_REG_RSI, UC_X86_REG_RDX, UC_X86_REG_R15, [0x2441d6,0x2441c2], 0x244201)]:
            for index, start in enumerate(starts,1):
                cases = [(self.slots[4],n,n if 1<=n<=9999 else 0)
                         for n in (-32768, 0, 2, 100, 250, 1999, 2000, 2001, 4800, 9900, 9999, 10000, 32767)]
                for slot, original, expected in cases + [(87,9999,2000),(87,-32768,-100),(self.slots[3],9999,0)]:
                    self.write(v+4*slot,0,4)
                    self.write(record+0xb8, 555)
                    self.write(record+0xbc, 777)
                    self.write(record+0xb4+4*index, original & 0xffff)
                    self.write(record+0xb2+4*index, slot, 1)
                    before = bytes(u.mem_read(record,0x100))
                    for reg, n in [(ptr,record),(counter,index),(bound,2000),(UC_X86_REG_R12,v),
                                   (UC_X86_REG_RDI,slot),(UC_X86_REG_RSP,STACK-8)]:
                        u.reg_write(reg,n)
                    u.emu_start(BASE+start, BASE+stop, count=4096)
                    self.check('collection return and index', (u.reg_read(UC_X86_REG_RIP),u.reg_read(counter),
                               u.reg_read(UC_X86_REG_RSP)), (BASE+stop,index,STACK-8))
                    self.check(f'collection {loop} column {index} slot {slot} raw {original}',
                               self.read(v+4*slot,4), expected & 0xffffffff)
                    self.check('input record preserved', bytes(u.mem_read(record,0x100)) == before, True)

    def bridge(self):
        u = self.emu
        v = INFO+0x400
        for slot, first, second, expected in [(52, 25, 40, 40), (58, 12, 8, 8), (90, 52, 70, 52),
                                              (42, 100, 200, 300), (61, 2, 101, 2), (61, 101, 2, 2),
                                              (61, 2, 201, 2), (61, 250, 200, 200), (61, 200, 299, 200),
                                              (61, 290, 301, 301), (61, 4000, 10000, 4000)]:
            self.write(v+4*slot, 0, 4)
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
        self.effects[a] = {11: 25, 10: 250}
        self.effects[b] = {12: 30, 9: 15, 10: 250}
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
        self.check('no stamina from tactic, echo or transfer', [self.read(self.person(x)+0x129, 1) for x in (a,b,c,d)], [100]*4)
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
    test.accuracy()
    test.ten_day_period()
    test.stamina()
    print('PASS battle synthetic-service checks', test.checks)
