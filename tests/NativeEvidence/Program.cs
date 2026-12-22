using System.Buffers.Binary;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Engine;

const ulong root = 0x10000000, persons = 0x20000000, cities = 0x30000000;
const ulong corps = 0x40000000, forces = 0x50000000, units = 0x60000000;
const ulong moduleBase = 0x70000000, vtableRva = 0x10000;
var memory = new FakeMemory();
var rootBytes = memory.Add(root, 0x80000);
var personBytes = memory.Add(persons + 0x200, 0x200);
var cityBytes = memory.Add(cities, 52 * 0x168);
var gateBytes = memory.Add(cities + 0xD410, 10 * 0xC0);
var corpsBytes = memory.Add(corps, 52 * 0x28);
var forceBytes = memory.Add(forces, 52 * 0x1D0);
var unitBytes = memory.Add(units, 501 * 0x200);
var durability = memory.Add(cities + 0x231FA4, 61 * 0x20);
var ring = memory.Add(moduleBase + 0x2060000, 8 + 1024 * 16);
Put64(rootBytes, 0x148, persons);
Put64(rootBytes, 0xDAA8, cities);
Put64(rootBytes, 0xDE40, corps);
Put64(rootBytes, 0xDCA0, forces);
for (int slot = 0; slot < 501; slot++)
{
    Put64(rootBytes, 0x7DF60 + slot * 8, units + (ulong)(slot * 0x200));
    Put64(unitBytes, slot * 0x200, moduleBase + vtableRva);
}
corpsBytes[0x28 + 0x10] = 1;
for (int id = 1; id <= 51; id++)
{
    int offset = id * 0x168;
    Put16(cityBytes, offset + 0x4E, id);
    Put16(cityBytes, offset + 0x30, 1);
    Put16(cityBytes, offset + 0x2E, 1);
    Put32(cityBytes, offset + 0x3C, 1000);
    PutName(cityBytes, offset + 0x12, "安阳");
    Put16(durability, (id - 1) * 0x20, 500);
}
for (int index = 0; index < 10; index++)
{
    int offset = index * 0xC0;
    Put16(gateBytes, offset + 0x4E, index + 52);
    Put16(gateBytes, offset + 0x30, 1);
    Put16(gateBytes, offset + 0x2E, 1);
    Put16(gateBytes, offset + 0x3C, 300);
    Put16(durability, (index + 51) * 0x20, 200);
}
Put16(personBytes, 0x10, 1);
PutName(personBytes, 0x12, "曹");
PutName(personBytes, 0x24, "操");
Put16(forceBytes, 0x1D0 + 0x10, 1);
forceBytes[0x1D0 + 0x49] = 2;
for (int slot = 1; slot <= 2; slot++)
{
    int offset = slot * 0x200;
    unitBytes[offset + 0x10] = 1;
    Put16(unitBytes, offset + 0x12, slot);
    Put16(unitBytes, offset + 0x38, 5);
    Put16(unitBytes, offset + 0x3A, 1);
}
var reader = new LiveCaptureEvidence(memory, root, moduleBase, "missing.exe",
    new RecorderMemoryLayout(), vtableRva, extendedLayoutVerified: true);
var baseline = reader.ReadFrame(DateTimeOffset.UtcNow);
Assert(baseline.FootholdsValid && baseline.UnitsValid && baseline.DamageValid, "validated segments");
Assert(baseline.RawFootholds.Count == 61 && baseline.RawUnits.Count == 2, "raw records");
Assert(baseline.RawFootholds.Single(x => x.CityId == 52).GovernorPersonId == 1, "gate governor");
Assert(baseline.CityNames[1] == "安阳" && baseline.CityNames.ContainsKey(52), "city names");
Assert(baseline.ForceRoster.Single().RulerName == "曹操" &&
       baseline.ForceRoster.Single().Color == 0xCA0032, "force roster/color");
Assert(baseline.RawUnits[0].TargetKind == "city" && baseline.RawUnits[0].TargetId == 1,
    "unit target and raw data");

Put64(ring, 0, 3);
Put16(ring, 8 + 16, 1);
Put16(ring, 8 + 16 + 4, 123);
Put16(ring, 8 + 16 + 6, (int)((units + 2 * 0x200UL) & 0xFFFF));
Put16(ring, 8 + 32, 1);
Put16(ring, 8 + 32 + 4, 88);
Put16(ring, 8 + 32 + 6, (int)((cities + 0xD410UL) & 0xFFFF));
var changed = reader.ReadFrame(DateTimeOffset.UtcNow);
Assert(changed.RawDamageEvents.Count == 2, "damage ring count");
Assert(changed.RawDamageEvents[0].Counter == 1 && changed.RawDamageEvents[0].AttackerId == 2,
    "unit source resolution");
Assert(changed.RawDamageEvents[1].AttackerCityId == 52 && changed.GateHits.Count == 1,
    "gate hit resolution");
Assert(reader.ReadFrame(DateTimeOffset.UtcNow).RawDamageEvents.Count == 0, "damage ring dedupe");
Put64(ring, 0, 4);
BinaryPrimitives.WriteInt32LittleEndian(ring.AsSpan(8 + 3 * 16), -50);
Put16(ring, 8 + 3 * 16 + 4, (int)((cities + 0x168UL) & 0xFFFF));
var cityHit = reader.ReadFrame(DateTimeOffset.UtcNow).RawDamageEvents.Single();
Assert(cityHit.Counter == 3 && cityHit.CityId == 1 && cityHit.Damage == 50 &&
    cityHit.Kind == "soldier", "city damage from pointer-low ring entry");

var unverified = new LiveCaptureEvidence(memory, root, moduleBase, "missing.exe",
    new RecorderMemoryLayout(), vtableRva, extendedLayoutVerified: false);
var unverifiedFrame = unverified.ReadFrame(DateTimeOffset.UtcNow);
Assert(!unverifiedFrame.DamageValid && unverifiedFrame.ForceRoster.Count == 0 &&
    unverifiedFrame.UnitsValid, "unverified extended layout degrades without losing vtable-verified units");

var debug = new LiveCaptureEvidence(memory, root, moduleBase, "missing.exe",
    new RecorderMemoryLayout(), vtableRva, extendedLayoutVerified: true, fullSnapshots: true);
var debugBaseline = debug.ReadFrame(DateTimeOffset.UtcNow);
Assert(debugBaseline.FootholdsValid && debugBaseline.RawFootholds.Count == 61 &&
    debugBaseline.RawUnits.All(x => x.RecordData.Length == 0x200) &&
    baseline.RawUnits.All(x => x.RecordData.Length == 0), "raw unit bytes only in debug mode");
var lean = new LiveCaptureEvidence(memory, root, moduleBase, "missing.exe",
    new RecorderMemoryLayout(), vtableRva, extendedLayoutVerified: true);
Assert(lean.ReadFrame(DateTimeOffset.UtcNow).FootholdsValid, "lean starts with a validated location map");
memory.Remove(cities + 0xD410);
Put64(ring, 0, 5);
Put16(ring, 8 + 4 * 16, 1);
Put16(ring, 8 + 4 * 16 + 4, 77);
Put16(ring, 8 + 4 * 16 + 6, (int)((units + 2 * 0x200UL) & 0xFFFF));
var skipped = lean.ReadFrame(DateTimeOffset.UtcNow);
Assert(!skipped.FootholdsValid && skipped.UnitsValid && skipped.DamageValid &&
    skipped.RawDamageEvents is [{ Counter: 4, Damage: 77, AttackerId: 2 }],
    "lean skips noncritical location reads without delaying damage or units");
var noGate = debug.ReadFrame(DateTimeOffset.UtcNow);
Assert(noGate.FootholdsValid && noGate.RawFootholds.Count == 51,
    "gate read failure preserves validated city observations");

Put64(unitBytes, 0, 0xDEAD);
var invalidUnits = debug.ReadFrame(DateTimeOffset.UtcNow);
Assert(!invalidUnits.UnitsValid && invalidUnits.FootholdsValid && invalidUnits.RawUnits.Count == 0,
    "failed unit read cannot masquerade as empty valid array");
var retry = lean.ReadFrame(DateTimeOffset.UtcNow);
Assert(!retry.UnitsValid && retry.RawUnits.Count == 0 && retry.RawDamageEvents.Count == 0,
    "lean immediately isolates invalid unit data and does not replay damage");
long deadline = Environment.TickCount64 + 2000;
while (!retry.FootholdsValid && Environment.TickCount64 < deadline)
{
    Thread.Sleep(25);
    retry = lean.ReadFrame(DateTimeOffset.UtcNow);
}
Assert(retry.FootholdsValid && retry.RawFootholds.Count == 51 && !retry.UnitsValid,
    "lean refreshes valid cities on schedule despite missing gates and invalid units");
Console.WriteLine("PASS: 原生证据帧/城市名册/部队目标/势力颜色/关隘太守/伤害环/失败隔离");

static void Assert(bool condition, string label)
{
    if (!condition) throw new Exception(label);
}
static void Put16(byte[] buffer, int offset, int value) =>
    BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset), checked((ushort)value));
static void Put32(byte[] buffer, int offset, int value) =>
    BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset), checked((uint)value));
static void Put64(byte[] buffer, int offset, ulong value) =>
    BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(offset), value);
static void PutName(byte[] buffer, int offset, string name) =>
    System.Text.Encoding.Unicode.GetBytes(name).CopyTo(buffer, offset);

internal sealed class FakeMemory : IGameMemorySource
{
    private readonly Dictionary<ulong, byte[]> _regions = [];
    public byte[] Add(ulong address, int length)
    {
        var data = new byte[length];
        _regions[address] = data;
        return data;
    }
    public void Remove(ulong address) => _regions.Remove(address);
    public byte[] Read(ulong address, int length)
    {
        foreach (var (start, data) in _regions)
            if (address >= start && address - start <= (ulong)data.Length &&
                (ulong)length <= (ulong)data.Length - (address - start))
                return data.AsSpan(checked((int)(address - start)), length).ToArray();
        throw new IOException($"unmapped {address:X}+{length:X}");
    }
}
