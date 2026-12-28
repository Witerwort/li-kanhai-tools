using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal sealed class RebirthTransientFrameException(string message) : IOException(message);
    internal sealed record RebirthPerson(ushort Id, string Name, string Fingerprint, byte Status, byte[] Record);
    internal sealed record RebirthFrame(LiveBattle Battle, RebirthMonth Month, int Turn,
        Dictionary<int, RebirthPerson> People, int[] Cities);

    internal RebirthFrame ReadRebirthFrame(RecordCaptureHost.LiveFeed feed)
    {
        if (feed.Pid != ProcessId || feed.Root != (ulong)_root ||
            !string.Equals(feed.Exe, ExecutablePath, StringComparison.OrdinalIgnoreCase))
            throw new IOException("战绩监控与当前游戏进程不匹配。");
        var catalog = LoadLiveOfficers();
        int turn = KarmaTurn(catalog.Battle);
        var date = new RebirthMonth(catalog.Battle.Year, turn / 3 % 12 + 1);
        var rows = Read(_persons, (PersonCount + 1) * PersonStride);
        var people = catalog.Officers.Where(person => RebirthId(person.Id)).ToDictionary(person => (int)person.Id, person =>
        {
            var row = rows.AsSpan(PersonIndex(person.Id) * PersonStride, PersonStride).ToArray();
            if (BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(PersonIdOffset)) != person.Id || row[PersonStatusOffset] != person.Status ||
                HelperName(row) != person.Name)
                throw new RebirthTransientFrameException("战局武将身份正在变化，等待下次读取。");
            return new RebirthPerson(person.Id, person.Name, RebirthFingerprint(row), person.Status, row);
        });
        CheckHelperBattle(catalog.Battle);
        if (KarmaTurn(catalog.Battle) != turn) throw new RebirthTransientFrameException("战局日期正在切换，等待下次读取。");
        return new(catalog.Battle, date, turn, people,
            catalog.Cities.Where(city => city.Id is >= 1 and <= 46).Select(city => city.Id).Distinct().Order().ToArray());
    }

    internal static string RebirthFingerprint(byte[] row)
    {
        // Use stable identity fields. Status, rank and assignment are intentionally excluded.
        Span<byte> identity = stackalloc byte[0x100];
        row.AsSpan(0x10, 0x5A).CopyTo(identity);
        row.AsSpan(0xDE, 4).CopyTo(identity[0x5A..]);
        row.AsSpan(0xE4, 2).CopyTo(identity[0x5E..]);
        return Convert.ToHexString(SHA256.HashData(identity[..0x60]));
    }

    internal static byte[]? RebirthCaptureRecord(byte[]? rows, int id)
    {
        int slot = PersonIndex(id);
        if (rows == null || !RebirthId(id) || slot <= 0 || (slot + 1) * PersonStride > rows.Length) return null;
        var row = rows.AsSpan(slot * PersonStride, PersonStride);
        return BinaryPrimitives.ReadUInt16LittleEndian(row[PersonIdOffset..]) == id ? row.ToArray() : null;
    }

    private static bool RebirthId(int id) => PersonIndex(id) > 0 && id is not (>= 4001 and <= 4200);

    internal static LiveOfficerWrite[] PlanRebirthOfficer(byte[] record, byte[] origin, ushort year, ushort city,
        OfficerRandomOptions options, OfficerRandomPool pool, Random random, byte[]? afterDeath = null)
    {
        options.Validate(allowEmpty: true);
        if (record.Length != PersonStride || origin.Length != PersonStride || record[PersonStatusOffset] != 9 ||
            !RebirthId(BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(PersonIdOffset))) || (record[0x196] & 1) != 0 ||
            RebirthFingerprint(record) != RebirthFingerprint(origin) || city is < 1 or > 46 || year is < 1 or > 349 ||
            afterDeath is { } dead && (dead.Length != PersonStride || dead[PersonStatusOffset] != 9 ||
                RebirthFingerprint(dead) != RebirthFingerprint(record)))
            throw new InvalidDataException("死亡武将身份、记录或目标城市已变化。");
        ushort birth = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(0xE4));
        ushort death = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(0xE6));
        if (birth == 0 || birth > year - 15 || death <= year || death > 350)
            throw new InvalidOperationException("无法确认该武将仍有可用寿命或成年年龄，保留队列等待处理。");

        var edits = new List<LiveOfficerWrite>();
        if (options.HasChanges)
        {
            if (options.Traits.HasValue && (record.AsSpan(0x15A, 8).IndexOfAnyExcept((byte)0) >= 0 ||
                origin.AsSpan(0x15A, 8).IndexOfAnyExcept((byte)0) >= 0))
                throw new InvalidOperationException("武将有扩展个性槽，不能安全重抽个性。");
            byte[] expected = afterDeath ?? origin;
            byte[] outcome = origin.ToArray();
            foreach (var edit in PlanOfficerRandom(origin, options, pool, random, year)) edit.After.CopyTo(outcome, edit.Offset);
            // Keep the current flags outside the formation mask, even when those flags changed with the death itself.
            uint currentBits = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(LiveFormationOffset));
            uint drawnBits = BinaryPrimitives.ReadUInt32LittleEndian(outcome.AsSpan(LiveFormationOffset));
            BinaryPrimitives.WriteUInt32LittleEndian(outcome.AsSpan(LiveFormationOffset),
                (currentBits & ~LiveFormationMask) | (drawnBits & LiveFormationMask));

            var abilities = options.GetAbilityRanges();
            for (int i = 0; i < abilities.Length; i++) AddSelected(abilities[i].Range != null, 0x124 + i, 1);
            AddSelected(options.Policy, 0x185, 1);
            AddSelected(options.Doctrine, 0x184, 1);
            AddSelected(options.PolicyLevel != null, 0x1BA, 1);
            AddSelected(options.Traits != null, 0x150, 10);
            AddSelected(options.Tactics, 0x168, 10);
            AddSelected(options.Formations, LiveFormationOffset, 4);
            AddSelected(options.Heart != null, 0x1A2, 6);
            AddSelected(options.Supplies, 0x1A8, 6);
            AddSelected(options.Heart != null, 0x1AE, 12);

            void AddSelected(bool selected, int offset, int length)
            {
                if (!selected) return;
                if (!record.AsSpan(offset, length).SequenceEqual(expected.AsSpan(offset, length)))
                    throw new IOException("阵亡后的武将属性已修改，该项重抽无法安全应用。");
                Add(offset, outcome.AsSpan(offset, length).ToArray());
            }
        }

        ushort debut = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(0xE2));
        if (debut == 0 || debut > year) Add(0xE2, BitConverter.GetBytes(year));
        Add(LiveOfficerCorpsOffset, [0]);
        Add(LiveOfficerHomeOffset, BitConverter.GetBytes(city));
        Add(LiveOfficerPositionOffset, BitConverter.GetBytes(city));
        Add(LiveOfficerPostOffset, [0]);
        Add(0x120, [0]);
        Add(0x19E, [0, 0]);
        Add(PersonStatusOffset, [5]);
        return edits.ToArray();

        void Add(int offset, byte[] after)
        {
            var before = record.AsSpan(offset, after.Length);
            if (!before.SequenceEqual(after)) edits.Add(new(offset, before.ToArray(), after));
        }

    }

    internal int CommitRebirth(RecordCaptureHost.LiveFeed feed, RebirthFrame frame, RebirthEntry item, Action verifyFeed)
    {
        if (!_writable || item.State != RebirthState.Applying || !RebirthRules.Eligible(item.Death) || item.City is not int city ||
            frame.Month.Index < item.Due.Index || !frame.Cities.Contains(city))
            throw new InvalidOperationException("重生结算尚未到期或未获写入权限。");
        Check();
        if (CurrentLiveBattle() != frame.Battle) throw new IOException("重生目标游戏进程或战局已经切换。");
        ushort id = checked((ushort)item.Death.OfficerId);
        long address = LiveOfficerAddress(id);
        var record = Read(address, PersonStride);
        if (record[PersonStatusOffset] != 9 || RebirthFingerprint(record) != item.Death.Fingerprint)
            throw new IOException("该武将已重新登场或身份变化。");
        long location = CityRecord(city);
        RequireCity();
        EnsureOfficerUnassigned(id);
        RequireRebirthVacancies(id);
        var pool = item.Options.HasChanges ? ReadRandomPool(item.Options) : new OfficerRandomPool(new Dictionary<int, byte>(), [], []);
        var edits = PlanRebirthOfficer(record, item.Origin, frame.Battle.Year, (ushort)city, item.Options, pool,
            new Random(item.Seed), item.AfterDeath);
        using var registration = LiveRosterContains(address) ? null : OpenLiveRosterRegistration();
        ApplyRebirthWrites(edits, () =>
        {
            Check();
            if (LiveOfficerAddress(id) != address || RebirthFingerprint(Read(address, PersonStride)) != item.Death.Fingerprint)
                throw new IOException("重生期间武将身份已变化。");
        }, edit => Read(address + edit.Offset, edit.Before.Length), (edit, bytes) => WriteLiveField(address + edit.Offset, bytes),
            RequireCity, () =>
            {
                EnsureOfficerUnassigned(id);
                RequireRebirthVacancies(id);
                if (registration != null) RegisterLiveOfficer(registration, address);
            });
        return city;

        void Check()
        {
            verifyFeed();
            if (feed.Pid != ProcessId || feed.Root != (ulong)_root ||
                !string.Equals(feed.Exe, ExecutablePath, StringComparison.OrdinalIgnoreCase))
                throw new IOException("重生目标进程已经切换。");
            CheckHelperBattle(frame.Battle);
            if (KarmaTurn(frame.Battle) != frame.Turn) throw new IOException("战局日期已变化，将在重新核实后继续。");
        }

        void RequireCity()
        {
            if (ReadUInt16(location + 0x4E) != city || Read(location + 0x69, 1)[0] != 0)
                throw new IOException("目标普通城市已变化。");
        }

    }

    internal static void ApplyRebirthWrites(LiveOfficerWrite[] edits, Action check,
        Func<LiveOfficerWrite, byte[]> read, Action<LiveOfficerWrite, byte[]> write, Action verifyCity, Action? register)
    {
        ApplyLiveWrites(edits, check, read, (edit, bytes) =>
        {
            if (ReferenceEquals(bytes, edit.After)) verifyCity();
            write(edit, bytes);
        }, () =>
        {
            verifyCity();
            foreach (var edit in edits)
                if (!read(edit).AsSpan().SequenceEqual(edit.After))
                    throw new IOException("重生后读回与请求不一致。");
            register?.Invoke();
        });
    }

    private void RequireRebirthVacancies(ushort id)
    {
        if (ReadHelperGovernance(historicalPool: true).Appointments.Contains(id))
            throw new InvalidOperationException("原武将仍关联军团、据点或地域，重生已挂起。");
        var forces = Read(_forces, ForceCount * ForceStride);
        for (int force = 1; force < ForceCount; force++)
        {
            var row = forces.AsSpan(force * ForceStride, ForceStride);
            if (BinaryPrimitives.ReadUInt16LittleEndian(row[0x10..]) == id ||
                BinaryPrimitives.ReadUInt16LittleEndian(row[0x52..]) == id)
                throw new InvalidOperationException("原武将仍关联君主或军师任命，重生已挂起。");
        }
    }
}
