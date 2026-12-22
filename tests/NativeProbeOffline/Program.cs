using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using LiKanhaiTools.Native.Records.Capture.Probes;

using var workspace = new RecordFixtureDirectory("record-probe");
string directory = workspace.Root;
string exe = Path.Combine(directory, "fixture-game.exe");
byte[] fixture = BuildPeFixture();
File.WriteAllBytes(exe, fixture);
string hash = Convert.ToHexString(SHA256.HashData(fixture));
ProbePlan plan = ProbePlanner.Create(exe, 0x140000000);
Check(plan.ExeSha256 == hash, "EXE hash retained for diagnostics without external allowlist");
Check(plan.Capture.Rva == 0x1088 && plan.Capture.Original == 0xE8, "capture signature");
Check(plan.DuelStart.Rva == 0x1300 && plan.DuelResult.Rva == 0x1478, "duel signature");
Check(plan.Defeat == null, "无击破特征的旧版本继续采集抓捕和单挑");
var supported = BuildPeFixture();
BinaryPrimitives.WriteUInt32LittleEndian(supported.AsSpan(0x80 + 24 + 0xF0 + 12), 0x16A800);
BinaryPrimitives.WriteUInt32LittleEndian(supported.AsSpan(0xA00), 0x16A800);
BinaryPrimitives.WriteUInt32LittleEndian(supported.AsSpan(0xA04), 0x16AE00);
Convert.FromHexString("4585ED0F8410020000448B8C24C0000000448B8424B8000000E9E8010000").CopyTo(supported, 0x956);
File.WriteAllBytes(exe, supported);
Check(ProbePlanner.Create(exe, 0x140000000).Defeat is { Rva: 0x16AD5F, Original: 0x44 },
    "合成镜像中的部队击破成功分支");
supported[0x956] ^= 1;
File.WriteAllBytes(exe, supported);
Check(ProbePlanner.Create(exe, 0x140000000).Defeat == null, "相邻签名变化时拒绝击破采集");
fixture[0x400 + 0x300] = 0x49;
File.WriteAllBytes(exe, fixture);
CheckThrows(() => ProbePlanner.Create(exe, 0x140000000), "modified executable signature");

const int pid = 1234;
const ulong unitFirst = 0x10000000;
string capture = """
{"event_type":"capture","observed_at":"2026-11-07T01:02:03Z","pid":1234,"victim_id":55,"unit_leader_id":66,"person_pointer":"0x20000000","unit_pointer":"0x10000200"}
""";
var parsed = (CaptureProbeEvent)ProbeEventParser.Parse(capture, pid, unitFirst)!;
Check(parsed.UnitSlot == 1 && parsed.VictimId == 55 && parsed.UnitLeaderId == 66,
    "capture event and unit slot");
Check(parsed.RawJson == capture && parsed.SourceKey.Contains("10000200"), "raw evidence retained");
CheckThrows(() => ProbeEventParser.Parse(capture, pid + 1, unitFirst), "PID mismatch");
CheckThrows(() => ProbeEventParser.Parse(capture.Replace("10000200", "10000201"), pid, unitFirst),
    "unaligned unit slot");

string duel = """
{"event_type":"duel_resolved","observed_at":"2026-11-07T01:02:04Z","pid":1234,"first_id":11,"second_id":22,"winner_id":11,"loser_id":22,"first_result":0,"second_result":1,"first_hp":60,"second_hp":20}
""";
var resolved = (DuelResolvedProbeEvent)ProbeEventParser.Parse(duel, pid, unitFirst)!;
Check(resolved.WinnerId == 11 && resolved.LoserId == 22, "duel flags and HP");
CheckThrows(() => ProbeEventParser.Parse(duel.Replace("\"winner_id\":11", "\"winner_id\":22"), pid, unitFirst),
    "false duel winner rejected");

string jsonl = Path.Combine(directory, "probe-fixture.jsonl");
File.WriteAllText(jsonl, capture, Encoding.UTF8);
var reader = new ProbeEventReader(jsonl, pid, unitFirst);
Check(reader.ReadPending().Count == 0, "incomplete JSONL line held");
File.AppendAllText(jsonl, "\n" + duel + "\n{" + "bad json" + "}\n", Encoding.UTF8);
Check(reader.ReadPending().Select(e => e.RawJson).SequenceEqual(new[] { capture, duel }),
    "complete JSONL lines parsed in order");
Check(reader.ReadPending().Count == 0 && reader.Errors.Count == 1, "offset and malformed line handling");
File.WriteAllText(jsonl, "\r\n{\"event_type\":\"city_watch\"}\r\n" + capture + "\r\n", Encoding.UTF8);
Check(reader.ReadPending().Single().RawJson == capture && reader.Errors.Count == 1,
    "truncation resets offset, ignoring empty and calibration lines");
CheckThrows(() => ProbeEventParser.Parse(duel.Replace("2026-", "2019-"), pid, unitFirst), "invalid year");
CheckThrows(() => ProbeEventParser.Parse(duel.Replace(":60", ":101"), pid, unitFirst), "invalid HP");
string tied = duel.Replace("\"winner_id\":11,\"loser_id\":22,", "").Replace(":60", ":20");
Check(ProbeEventParser.Parse(tied, pid, unitFirst) is DuelResolvedProbeEvent { WinnerId: null, LoserId: null },
    "equal HP does not attribute victory");
Console.WriteLine("PASS: runtime EXE signatures without hash whitelist, typed probe events, duel evidence, JSONL boundary.");
if (args.Length == 1)
{
    string candidate = Path.GetFullPath(args[0]);
    string candidateHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(candidate)));
    ProbePlan candidatePlan = ProbePlanner.Create(candidate, 0x140000000);
    Console.WriteLine($"STATIC ONLY: {Path.GetFileName(candidate)} SHA-256={candidateHash} " +
        $"capture=0x{candidatePlan.Capture.Rva:X} duel=0x{candidatePlan.DuelStart.Rva:X}/0x{candidatePlan.DuelResult.Rva:X}");
}

static void Check(bool condition, string label)
{
    if (!condition) throw new Exception("FAIL: " + label);
}

static void CheckThrows(Action action, string label)
{
    try { action(); }
    catch (Exception error) when (error is InvalidDataException or InvalidOperationException)
    { return; }
    throw new Exception("FAIL: " + label);
}

static byte[] BuildPeFixture()
{
    byte[] file = new byte[0xB00];
    file[0] = (byte)'M'; file[1] = (byte)'Z';
    BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0x3C, 4), 0x80);
    file[0x80] = (byte)'P'; file[0x81] = (byte)'E';
    BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(0x86, 2), 2);
    BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(0x94, 2), 0xF0);
    int sections = 0x80 + 24 + 0xF0;
    WriteSection(sections, ".text", 0x1000, 0x600, 0x400, 0x600);
    WriteSection(sections + 40, ".pdata", 0x2000, 0x100, 0xA00, 0x100);
    byte[] prefix = [0xBA, 0x06, 0, 0, 0, 0x48, 0x8B, 0xCD];
    prefix.CopyTo(file, 0x400 + 0x80);
    file[0x400 + 0x88] = 0xE8;
    BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x400 + 0x89, 4), 0x1200 - 0x108D);
    byte[] setter = [0x85, 0xD2, 0x79, 0x08, 0xC6, 0x81, 0x1E, 0x01, 0x00, 0x00, 0x00, 0xC3];
    setter.CopyTo(file, 0x400 + 0x200);
    byte[] duelStart = Convert.FromHexString("488BC4574881EC5001000048C7442430FEFFFFFF");
    duelStart.CopyTo(file, 0x400 + 0x300);
    byte[] state = Convert.FromHexString("C781AC04000001000000");
    state.CopyTo(file, 0x400 + 0x330);
    file[0x400 + 0x478] = 0xE8;
    BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0xA00, 4), 0x1000);
    BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0xA04, 4), 0x1600);
    return file;

    void WriteSection(int cursor, string name, uint rva, uint virtualSize, uint raw, uint rawSize)
    {
        Encoding.ASCII.GetBytes(name).CopyTo(file, cursor);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(cursor + 8, 4), virtualSize);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(cursor + 12, 4), rva);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(cursor + 16, 4), rawSize);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(cursor + 20, 4), raw);
    }
}
