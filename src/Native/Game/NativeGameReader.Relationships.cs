using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    private const int LikeOffset = 0xF8;
    private const int RelationSlots = 8;
    private const int RelationBytes = RelationSlots * 2 * sizeof(ushort);
    private const int PersonIdOffset = 0x10;
    private const int PersonDebutYearOffset = 0xE2;
    private const int PersonStatusOffset = 0x11E;
    private const int CalendarPointerOffset = 0x85130;
    private const int CalendarYearOffset = 0x34;
    private const int MaxPersonId = 6000;

    internal sealed record RelationshipOfficer(ushort Id, long Address, byte Status, ushort DebutYear, byte[] Relations,
        string Name = "", int CityId = 0, bool IsForeign = false);
    internal sealed record RelationshipFillResult(int Officers, int Changed, int Likes, int Dislikes, int Empty, int Hidden)
    {
        public IReadOnlyList<RelationshipReportRow> Rows { get; init; } = [];
    }
    internal sealed record RelationshipEdit(ushort Id, long Address, byte[] Before, byte[] After, int Offset = LikeOffset);

    public RelationshipFillResult FillOfficerRelationships(int? maxCityHops = null) => ProcessRelationships(maxCityHops, true);

    public RelationshipFillResult ReadOfficerRelationships() => ProcessRelationships(null, false);

    private RelationshipFillResult ProcessRelationships(int? maxCityHops, bool fill)
    {
        if (fill && !_writable) throw new InvalidOperationException("游戏进程未以写入权限打开。");
        if (maxCityHops is < 0 or > 50) throw new ArgumentOutOfRangeException(nameof(maxCityHops));

        // Check both loaded relationship readers in the supported simplified-Chinese build.
        // Each reader takes eight words and resolves them against the same live person manager.
        long rootPointer = VerifyRelationshipReader(0x20B709, LikeOffset);
        if (rootPointer != VerifyRelationshipReader(0x2092E9, LikeOffset + RelationBytes / 2))
            throw new NotSupportedException("无法确认当前游戏的两组人物关系布局。");

        // The biography UI reads the calendar year and compares it with the target's debut year.
        var biographyYearCheck = Convert.FromHexString("488B05E5CB7B01488B90305108004883C234488D4DA7E8315AADFF0FB78FE20000000FBF45A73BC17C39");
        if (!Read(_moduleBase + 0x80C5D4, biographyYearCheck.Length).AsSpan().SequenceEqual(biographyYearCheck))
            throw new NotSupportedException("无法确认此游戏版本的列传关系显示规则。");
        long calendar = TryUInt64(_root + CalendarPointerOffset);
        if (calendar < 0x10000)
            throw new InvalidOperationException("请先进入目标存档，等游戏地图加载完毕后再试。");
        int year = BinaryPrimitives.ReadInt16LittleEndian(Read(calendar + CalendarYearOffset, 2));
        RequireRelationshipYear(year);

        void CheckBattle()
        {
            if (TryUInt64(rootPointer) != _root || TryUInt64(_root + 0x148) != _persons ||
                TryUInt64(_root + CalendarPointerOffset) != calendar || ReadUInt16(calendar + CalendarYearOffset) != year)
                throw new IOException("当前战局已切换。请载入目标存档后重试。");
        }

        CheckBattle();
        var pointers = Read(_root + 0x148, (MaxPersonId + 1) * sizeof(long));
        var rows = Read(_persons, (PersonCount + 1) * PersonStride);
        var corps = Read(_corps, CorpsCount * CorpsStride);
        var people = new List<RelationshipOfficer>();
        var ids = new HashSet<ushort>();
        bool hasRuler = false;
        for (int slot = 1; slot <= PersonCount; slot++)
        {
            var row = rows.AsSpan(slot * PersonStride, PersonStride);
            byte state = row[PersonStatusOffset];
            if (state == 0) continue; // Slot unused in this scenario.
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(PersonIdOffset, 2));
            long address = _persons + slot * PersonStride;
            if (!TryRegisterRelationshipOfficer(state, id, slot, ids) ||
                BinaryPrimitives.ReadInt64LittleEndian(pointers.AsSpan(id * sizeof(long), sizeof(long))) != address)
                throw new IOException($"无法确认当前战局的武将编号和位置（槽位 {slot}）。");
            ushort debutYear = BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(PersonDebutYearOffset, 2));
            int cityId = BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(0x11A, 2));
            int corpsId = row[0x118];
            int forceId = corpsId > 0 && corpsId < CorpsCount ? corps[corpsId * CorpsStride + 0x10] : 0;
            string name = DecodeName(row.Slice(0x12, 18)) + DecodeName(row.Slice(0x24, 18));
            people.Add(new RelationshipOfficer(id, address, state, debutYear, row.Slice(LikeOffset, RelationBytes).ToArray(),
                name, cityId, LiveOfficerRules.IsForeign(forceId, cityId)));
            hasRuler |= state == 1;
        }
        RequireRelationshipRuler(hasRuler);

        if (!fill) return ReadOnlyRelationshipReport(people, CheckBattle, _cityNames);
        var distances = maxCityHops.HasValue ? ReadCityDistances() : null;
        var (edits, result) = PlanRelationshipFill(people, year, Random.Shared, maxCityHops, distances);
        ApplyRelationshipEdits(edits, CheckBattle, readCurrent: edit =>
        {
            if (ReadUInt16(edit.Address + PersonIdOffset) != edit.Id ||
                TryUInt64(_root + 0x148 + edit.Id * sizeof(long)) != edit.Address)
                throw new IOException($"武将 {edit.Id} 已变化，请在战局地图停稳后重试。");
            return Read(edit.Address + LikeOffset, RelationBytes);
        }, write: (edit, bytes) =>
        {
            if (!WriteProcessMemory(_handle, new IntPtr(edit.Address + LikeOffset), bytes,
                    (nuint)bytes.Length, out nuint written) || written != (nuint)bytes.Length)
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"写入武将 {edit.Id} 的人物关系失败。");
        });
        return FilledRelationshipReport(people, edits, result, _cityNames);
    }

    private static void RequireRelationshipYear(int year)
    {
        if (year < 0)
            throw new IOException("无法确认当前战局年份。");
    }

    private static void RequireRelationshipRuler(bool hasRuler)
    {
        if (!hasRuler)
            throw new InvalidOperationException("请先进入目标存档，等游戏地图加载完毕后再试。");
    }

    private static bool TryRegisterRelationshipOfficer(byte state, ushort id, int slot, HashSet<ushort> ids) =>
        state <= 9 && id != 0 && id <= MaxPersonId && PersonIndex(id) == slot && ids.Add(id);

    private static RelationshipFillResult ReadOnlyRelationshipReport(IReadOnlyList<RelationshipOfficer> people,
        Action checkBattle, IReadOnlyList<string> cityNames)
    {
        checkBattle();
        return new RelationshipFillResult(people.Count, 0, 0, 0, 0, 0)
        {
            Rows = BuildRelationshipReport(people, cityNames)
        };
    }

    private static RelationshipFillResult FilledRelationshipReport(IReadOnlyList<RelationshipOfficer> people,
        IReadOnlyList<RelationshipEdit> edits, RelationshipFillResult result, IReadOnlyList<string> cityNames)
    {
        // Report the verified snapshot actually written by this operation.
        var changes = edits.ToDictionary(edit => edit.Id);
        var updated = people.Select(person => changes.TryGetValue(person.Id, out var edit)
            ? person with { Relations = edit.After } : person).ToArray();
        return result with { Rows = BuildRelationshipReport(updated, cityNames) };
    }

    private long VerifyRelationshipReader(int rva, int offset)
    {
        var expected = Convert.FromHexString("4881C700000000BE08000000BD00400100660F1F440000440FB707488B0D");
        BinaryPrimitives.WriteInt32LittleEndian(expected.AsSpan(3, 4), offset);
        int instructionEnd = expected.Length + sizeof(int);
        var suffix = Convert.FromHexString("4181F870170000770A4A8B9CC148010000");
        var actual = Read(_moduleBase + rva, instructionEnd + suffix.Length);
        if (!actual.AsSpan(0, expected.Length).SequenceEqual(expected) ||
            !actual.AsSpan(instructionEnd).SequenceEqual(suffix))
            throw new NotSupportedException("此功能暂支持已核对人物关系布局的简中曲海游戏主程序。");
        return _moduleBase + rva + instructionEnd + BinaryPrimitives.ReadInt32LittleEndian(actual.AsSpan(expected.Length));
    }

    internal static (List<RelationshipEdit> Edits, RelationshipFillResult Result) PlanRelationshipFill(
        IReadOnlyList<RelationshipOfficer> people, int year, Random random, int? maxCityHops = null, int[,]? distances = null)
    {
        var edits = new List<RelationshipEdit>();
        if (maxCityHops.HasValue && distances is null) throw new ArgumentException("缺少城市距离表。");
        var candidates = people.Where(person => LiveOfficerRules.RelationshipCandidate(
            person.IsForeign, person.Status, person.DebutYear, year)).ToArray();
        var roster = candidates.Select(person => person.Id).ToHashSet();
        var localCandidates = GroupLocalCandidates(people, candidates, maxCityHops, distances);
        ushort[] allCandidates = candidates.Select(candidate => candidate.Id).ToArray();
        int officers = 0, likes = 0, dislikes = 0, empty = 0, hidden = 0;
        foreach (var person in people.Where(person => LiveOfficerRules.RelationshipSubject(person.IsForeign, person.Status)))
        {
            officers++;
            var before = person.Relations;
            var (blocked, vacancies) = ScanRelationSlots(person.Id, before, roster, ref hidden);
            if (vacancies.Count == 0) continue;

            var pool = maxCityHops.HasValue ? localCandidates[person.CityId] : allCandidates;
            var eligible = pool.Where(id => !blocked.Contains(id)).ToArray();
            int fill = Math.Min(vacancies.Count, eligible.Length);
            empty += vacancies.Count - fill;
            if (fill == 0) continue;
            var after = (byte[])before.Clone();
            for (int i = 0; i < fill; i++)
            {
                int pick = random.Next(i, eligible.Length);
                (eligible[i], eligible[pick]) = (eligible[pick], eligible[i]);
                int at = vacancies[i];
                BinaryPrimitives.WriteUInt16LittleEndian(after.AsSpan(at, 2), eligible[i]);
                if (at < RelationBytes / 2) likes++;
                else dislikes++;
            }
            edits.Add(new RelationshipEdit(person.Id, person.Address, before, after));
        }
        return (edits, new RelationshipFillResult(officers, edits.Count, likes, dislikes, empty, hidden));
    }

    private static Dictionary<int, ushort[]> GroupLocalCandidates(IReadOnlyList<RelationshipOfficer> people,
        RelationshipOfficer[] candidates, int? maxCityHops, int[,]? distances)
    {
        // Cache one candidate bucket per location; officers in the same city share the graph query.
        var localCandidates = new Dictionary<int, ushort[]>();
        if (maxCityHops.HasValue)
            foreach (int city in people.Select(person => person.CityId).Distinct())
                localCandidates[city] = candidates.Where(candidate => WithinCityDistance(city, candidate.CityId, maxCityHops.Value, distances!))
                    .Select(candidate => candidate.Id).ToArray();
        return localCandidates;
    }

    private static (HashSet<ushort> Blocked, List<int> Vacancies) ScanRelationSlots(
        ushort personId, byte[] before, HashSet<ushort> roster, ref int hidden)
    {
        var blocked = new HashSet<ushort> { personId };
        var vacancies = new List<int>();
        for (int at = 0; at < RelationBytes; at += sizeof(ushort))
        {
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(before.AsSpan(at, 2));
            if (id == 0) vacancies.Add(at);
            else
            {
                blocked.Add(id);
                if (!roster.Contains(id)) hidden++;
            }
        }
        return (blocked, vacancies);
    }

    internal static void ApplyRelationshipEdits(IEnumerable<RelationshipEdit> edits, Action checkBattle,
        Func<RelationshipEdit, byte[]> readCurrent, Action<RelationshipEdit, byte[]> write, Action? commit = null, Action? checkRecovery = null)
    {
        var attempted = new Stack<RelationshipEdit>();
        try
        {
            foreach (var edit in edits)
            {
                checkBattle();
                if (!readCurrent(edit).AsSpan().SequenceEqual(edit.Before))
                    throw new IOException($"武将 {edit.Id} 的关系已发生变化，请在战局地图停稳后重试。");
                attempted.Push(edit);
                write(edit, edit.After);
                if (!readCurrent(edit).AsSpan().SequenceEqual(edit.After))
                    throw new IOException($"武将 {edit.Id} 的关系写入后校验失败。");
            }
            checkBattle();
            if (commit != null)
            {
                foreach (var edit in attempted)
                    if (!readCurrent(edit).AsSpan().SequenceEqual(edit.After))
                        throw new IOException($"武将 {edit.Id} 的关系在提交前发生变化。");
                checkBattle();
                commit();
            }
        }
        catch (Exception error) when (attempted.Count > 0)
        {
            bool restored = true;
            foreach (var edit in attempted)
            {
                try
                {
                    (checkRecovery ?? checkBattle)();
                    var current = readCurrent(edit);
                    if (current.AsSpan().SequenceEqual(edit.Before)) continue;
                    if (!MatchesAttemptedChange(current, edit))
                    {
                        restored = false;
                        continue;
                    }
                    write(edit, edit.Before);
                    restored &= readCurrent(edit).AsSpan().SequenceEqual(edit.Before);
                }
                catch (Exception) { restored = false; }
            }
            throw new IOException(restored ? $"操作中止，已恢复本次改动。{error.Message}"
                : $"操作中止，部分武将的关系无法确认已恢复。请重新读档。{error.Message}", error);
        }
    }

    private static bool MatchesAttemptedChange(byte[] current, RelationshipEdit edit)
    {
        // A short OS write can leave a prefix of After and the remainder of Before.
        if (current.Length != edit.Before.Length || current.Length != edit.After.Length) return false;
        int firstDifference = 0;
        while (firstDifference < current.Length && current[firstDifference] == edit.After[firstDifference])
            firstDifference++;
        return current.AsSpan(firstDifference).SequenceEqual(edit.Before.AsSpan(firstDifference));
    }
}
