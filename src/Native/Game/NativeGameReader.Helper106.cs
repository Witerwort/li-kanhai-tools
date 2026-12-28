using System.Buffers.Binary;
using System.IO;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal sealed record HelperPerson(HelperOfficer Officer, string Heart, byte[] Record)
    {
        public int Model => Record[0xDC];
        public int Loyalty => Record[0x120];
        public int Intelligence => Record[0x126];
        public int Politics => Record[0x127];
        public int Charisma => Record[0x128];
        public string Doctrine => Record[0x184] switch
        {
            1 => "王道", 2 => "霸道", 3 => "我道", 4 => "割据", 5 => "名利", 6 => "礼教", _ => "—"
        };
        public string State { get; init; } = "";
        public string Location { get; init; } = "";
        public string Force { get; init; } = "";
        public string[] Hearts { get; init; } = [];
        internal bool ReadyForHistoricalSuccession => Helper106Rules.IsHistoricalCandidate(Officer) &&
            Record[LiveOfficerPostOffset] == 0 && AtHelperHome(Record);
    }
    internal sealed record HelperForce(int Id, string Name, ushort Ruler, ushort Advisor, int Cities)
    {
        public string Label => $"{Id:D2} · {Name}";
    }

    internal sealed record HelperSnapshot(LiveBattle Battle, HelperPerson[] People, HelperForce[] Forces)
    {
        internal ushort? Turn { get; init; }
    }

    internal static bool SameHelperTrackingBattle(LiveBattle previous, LiveBattle current,
        ushort? previousDate = null, ushort? currentDate = null) =>
        previous with { Year = current.Year } == current && (current.Year > previous.Year ||
            (current.Year == previous.Year && (previousDate is not ushort before || currentDate is not ushort now ||
                DayOrdinal(now) >= DayOrdinal(before))));

    private static int DayOrdinal(ushort date) => (date & 0xFF) * 32 + (date >> 8);

    private static LiveField[] ReadHelperHearts() => LiveFields
        .Where(field => field.Offset is >= 0x1A2 and < 0x1BA).OrderBy(field => field.Offset).ToArray();

    internal HelperSnapshot LoadHelper106()
    {
        var catalog = LoadLiveOfficers();
        ushort turn = HelperTurn(catalog.Battle);
        var data = Read(_persons, (PersonCount + 1) * PersonStride);
        var corps = Read(_corps, CorpsCount * CorpsStride);
        var people = new List<HelperPerson>();
        var hearts = ReadHelperHearts();
        var forceNames = catalog.Forces.ToDictionary(force => force.Id, force => force.Name);
        foreach (var row in catalog.Officers)
        {
            int slot = PersonIndex(row.Id);
            var record = data.AsSpan(slot * PersonStride, PersonStride).ToArray();
            int corpsId = record[LiveOfficerCorpsOffset];
            int force = corpsId is > 0 and < CorpsCount ? corps[corpsId * CorpsStride + 0x10] : 0;
            if (BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(PersonIdOffset)) != row.Id ||
                record[PersonStatusOffset] != row.Status || force != row.ForceId || HelperName(record) != row.Name)
                throw new IOException("读取期间武将名册已变化，请重试。");
            var heartLevels = hearts.Select(field => FormatLiveField(record, field)).ToArray();
            int place = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerPositionOffset));
            people.Add(new(new(slot, row.Id, row.Name, row.Status, force, corpsId, record[0x124], record[0x125]),
                string.Join(" / ", heartLevels), record)
            {
                Hearts = heartLevels,
                State = row.State,
                Location = place is > 0 && place < _cityNames.Length ? _cityNames[place] : "—",
                Force = forceNames.TryGetValue(force, out var name) ? name : force == 0 ? "无所属" : $"势力 {force:D2}"
            });
        }
        var roster = people.ToDictionary(person => person.Officer.Id, person => person.Officer);
        var forces = catalog.Forces.Select(force =>
        {
            long address = _forces + force.Id * ForceStride;
            ushort ruler = ReadUInt16(address + 0x10);
            if (!roster.TryGetValue(ruler, out var officer) || officer.ForceId != force.Id || officer.Status != 1)
                throw new IOException("读取期间势力君主已变化，请重试。");
            return new HelperForce(force.Id, force.Name, ruler, ReadUInt16(address + 0x52),
                catalog.Cities.Count(city => city.ForceId == force.Id));
        }).ToArray();
        CheckHelperBattle(catalog.Battle, turn);
        return new(catalog.Battle, people.OrderBy(person => person.Officer.Slot).ToArray(), forces) { Turn = turn };
    }

    internal int ApplyHelperHeart(HelperSnapshot expected, IReadOnlyCollection<int> selectedSlots, int[] levels,
        int preferredSupply)
    {
        if (!_writable) throw new InvalidOperationException("游戏进程未以写入权限打开。");
        if (levels.Length != 9 || levels.Any(level => level is < 0 or > 5) || preferredSupply is < -1 or > 3 ||
            (levels.All(level => level == 0) && preferredSupply == -1))
            throw new InvalidDataException("请至少选择一项内心修改，内心档位须为 1–5。");
        var selected = expected.People.Where(person => selectedSlots.Contains(person.Officer.Slot)).ToArray();
        if (selected.Length == 0 || selected.Length != selectedSlots.Count)
            throw new InvalidDataException("请选择当前战局中的武将槽号。");
        RequireHelperBattle(expected.Battle, expected.Turn);
        var edits = new List<(ushort Id, LiveOfficerWrite Edit)>();
        var people = selected.ToDictionary(person => checked((ushort)person.Officer.Id));
        var addresses = people.ToDictionary(pair => pair.Key, pair => RequireHelperPerson(pair.Value));
        int levelIndex = 0;
        var fields = new Dictionary<LiveField, string>();
        var hearts = ReadHelperHearts();
        for (int i = 0; i < hearts.Length; i++)
        {
            int level = i is >= 3 and <= 5 ? (preferredSupply < 0 ? 0 : preferredSupply == i - 2 ? 5 : 3) : levels[levelIndex++];
            if (level != 0) fields.Add(hearts[i], level.ToString());
        }
        var guards = new List<(ushort Id, LiveOfficerWrite Edit)>();
        foreach (var (id, person) in people)
        {
            var planned = PlanLivePlacement(person.Record, fields, null, expected.Battle.Year, null, 0, null,
                preserveDisplayValues: false);
            edits.AddRange(planned.Select(edit => (id, edit)));
            var changing = planned.Select(edit => edit.Offset).ToHashSet();
            foreach (var field in fields.Keys.Where(field => !changing.Contains(field.Offset)))
            {
                var before = person.Record.AsSpan(field.Offset, field.Width).ToArray();
                guards.Add((id, new(field.Offset, before, before)));
            }
        }
        long Address(ushort id, LiveOfficerWrite edit)
        {
            if (RequireHelperPerson(people[id]) != addresses[id]) throw new IOException("武将记录地址已变化。");
            return addresses[id] + edit.Offset;
        }
        // Include unchanged but explicitly selected fields in the batch preflight and final readback.
        // A no-op field is never written or rolled back.
        ApplyOfficerRandomBatch([.. guards, .. edits], () => CheckHelperBattle(expected.Battle, expected.Turn),
            (id, edit) => Read(Address(id, edit), edit.Before.Length), (id, edit, bytes) =>
            {
                if (!ReferenceEquals(edit.Before, edit.After)) WriteLiveField(Address(id, edit), bytes);
            });
        return edits.Select(entry => entry.Id).Distinct().Count();
    }

    internal void ApplyHelperModel(LiveBattle battle, HelperPerson person, int model, ushort? turn = null)
    {
        if (!_writable) throw new InvalidOperationException("游戏进程未以写入权限打开。");
        RequireHelper108();
        if (model is < 0 or > 24) throw new InvalidDataException("请选择 0–24 的模型编号。");
        RequireHelperBattle(battle, turn);
        long address = RequireHelperPerson(person);
        int offset = 0xDC;
        ApplyLiveWrites([new(offset, [(byte)person.Model], [(byte)model])], () =>
        {
            CheckHelperBattle(battle, turn);
            if (RequireHelperPerson(person) != address) throw new IOException("武将记录地址已变化。");
        }, edit => Read(address + edit.Offset, 1), (edit, bytes) => WriteLiveField(address + edit.Offset, bytes));
    }

    internal int ApplyHelperSuccession(HelperSnapshot expected, IReadOnlyDictionary<int, int> selections,
        HelperFormerRulerPolicy policy, bool historicalPool = false, IReadOnlyCollection<int>? expectedTransfers = null)
    {
        if (!_writable) throw new InvalidOperationException("游戏进程未以写入权限打开。");
        if (selections.Count == 0 || selections.Values.Distinct().Count() != selections.Count || !Enum.IsDefined(policy) ||
            historicalPool != (policy != HelperFormerRulerPolicy.Succession))
            throw new InvalidDataException("请选择势力、继任武将及原君主处理方式。");
        RequireHelperBattle(expected.Battle, expected.Turn);
        RequireLiveBytes(0x214228, "488D5712");
        var governance = ReadHelperGovernance(historicalPool);
        var people = expected.People.ToDictionary(item => item.Officer.Id);
        var changes = new LiveRecordChanges();
        var guards = new List<(HelperPerson Person, long Address)>();
        var homes = new List<(long Address, int City, int Corps)>();
        var transfers = new List<int>();
        foreach (var (forceId, successorId) in selections.OrderBy(pair => pair.Key))
        {
            var force = expected.Forces.SingleOrDefault(row => row.Id == forceId)
                ?? throw new InvalidDataException("无法识别所选势力。");
            if (!people.TryGetValue(force.Ruler, out var former) || !people.TryGetValue(successorId, out var successor))
                throw new InvalidDataException("无法识别现任君主或继任者。");
            if (!historicalPool) Helper106Rules.RequireSuccession(former.Officer, successor.Officer);
            else if (!successor.ReadyForHistoricalSuccession ||
                expected.Forces.Any(row => row.Advisor == successorId || row.Ruler == successorId))
                throw new InvalidOperationException("随机继任者须为未担任君主、军师的合格历史武将。");
            long oldAddress = RequireAvailable(former);
            long newAddress = RequireAvailable(successor);
            var (forceAddress, corpsAddress) = RequireHelperLeadership(force, former);

            QueueWord(forceAddress + 0x10, force.Ruler, checked((ushort)successorId));
            QueueWord(corpsAddress + 0x12, force.Ruler, checked((ushort)successorId));
            QueueByte(newAddress, successor, PersonStatusOffset, 1);
            QueueByte(newAddress, successor, LiveOfficerPostOffset, 73);
            long home = 0;
            if (historicalPool)
            {
                if (!governance.Registered.Contains(newAddress) || governance.Appointments.Contains(successorId))
                    throw new InvalidOperationException($"{successor.Officer.Name}未登记到本局名册或仍在管理据点，请重新抽取。");
                ushort residence = BinaryPrimitives.ReadUInt16LittleEndian(former.Record.AsSpan(LiveOfficerHomeOffset));
                home = RequireHelperCity(former);
                homes.Add((home, residence, former.Officer.CorpsId));
                QueueByte(newAddress, successor, LiveOfficerCorpsOffset, (byte)former.Officer.CorpsId);
                QueueByte(newAddress, successor, 0x120, 100);
                QueuePersonWord(newAddress, successor, LiveOfficerHomeOffset, residence);
                QueuePersonWord(newAddress, successor, LiveOfficerPositionOffset, residence);
                QueuePersonWord(newAddress, successor, 0x19E, expected.Battle.Year);
            }
            if (policy == HelperFormerRulerPolicy.Independent)
            {
                long transfer = RequireHelperRelease(governance, former, home);
                if (transfer != 0)
                {
                    QueueWord(transfer, force.Ruler, checked((ushort)successorId));
                    transfers.Add(forceId);
                }
                MakeIndependent(former, oldAddress, 0);
            }
            else
            {
                bool governs = governance.Appointments[former.Officer.Id].Any(post => post.City > 0);
                QueueByte(oldAddress, former, PersonStatusOffset, governs ? (byte)3 : (byte)4);
                QueueByte(oldAddress, former, LiveOfficerPostOffset, 0);
                if (policy == HelperFormerRulerPolicy.Loyal)
                    QueueByte(oldAddress, former, 0x120, 120);
            }

            if (force.Advisor == successorId || (policy != HelperFormerRulerPolicy.Succession && force.Advisor != 0))
                QueueWord(forceAddress + 0x52, force.Advisor, 0);
            if (force.Advisor != 0 && force.Advisor != successorId && force.Advisor != force.Ruler &&
                policy != HelperFormerRulerPolicy.Succession)
            {
                var advisor = RequireHelperAdvisor(people, force);
                long advisorAddress = RequireAvailable(advisor);
                if (policy == HelperFormerRulerPolicy.Independent)
                {
                    RequireHelperRelease(governance, advisor, 0);
                    MakeIndependent(advisor, advisorAddress, 100);
                }
                else QueueByte(advisorAddress, advisor, 0x120, 120);
            }
        }

        if (expectedTransfers != null && !transfers.SequenceEqual(expectedTransfers.Order()))
            throw new IOException("太守交接与预览不符，请重新抽选。");

        foreach (var edit in changes.Edits)
            if (!Read(changes.Addresses[edit.Offset], edit.Before.Length).AsSpan().SequenceEqual(edit.Before))
                throw new IOException("待交接字段已变化，请重新读取。");
        var currentGovernance = ReadHelperGovernance(historicalPool);
        foreach (var (person, address) in guards)
        {
            if (RequireHelperAvailableAddress(person, currentGovernance.Assigned) != address ||
                !currentGovernance.Appointments[person.Officer.Id].SequenceEqual(governance.Appointments[person.Officer.Id]) ||
                currentGovernance.Registered.Contains(address) != governance.Registered.Contains(address))
                throw new IOException("武将的位置、任职或任务已变化，请重新读取。");
        }

        var guardByAddress = guards.ToDictionary(guard => guard.Address, guard => guard.Person);
        long Address(LiveOfficerWrite edit)
        {
            long address = changes.Addresses[edit.Offset];
            long delta = address - _persons;
            long personAddress = delta > 0 ? _persons + delta / PersonStride * PersonStride : 0;
            if (guardByAddress.TryGetValue(personAddress, out var person) &&
                (LiveOfficerAddress((ushort)person.Officer.Id) != personAddress ||
                 HelperName(Read(personAddress, 0x48)) != person.Officer.Name))
                throw new IOException("参与交接的武将槽位已变化。");
            return address;
        }

        ApplyLiveWrites(changes.Edits, () => CheckHelperBattle(expected.Battle, expected.Turn),
            edit => Read(Address(edit), edit.Before.Length),
            (edit, bytes) =>
            {
                if (ReferenceEquals(bytes, edit.After)) RequireHomes();
                WriteLiveField(Address(edit), bytes);
            }, () =>
            {
                RequireHomes();
                foreach (var edit in changes.Edits)
                    if (!Read(Address(edit), edit.After.Length).AsSpan().SequenceEqual(edit.After))
                        throw new IOException("君主交接的最终复核不符。");
            });
        return selections.Count;

        void RequireHomes()
        {
            if (homes.Any(home => Read(home.Address + 0x30, 1)[0] != home.Corps ||
                ReadUInt16(home.Address + 0x4E) != home.City || Read(home.Address + 0x69, 1)[0] != 0))
                throw new IOException("交接期间目标城市归属已变化。");
        }

        long RequireAvailable(HelperPerson person)
        {
            long address = RequireHelperAvailableAddress(person, governance.Assigned);
            guards.Add((person, address));
            return address;
        }

        void MakeIndependent(HelperPerson person, long address, byte loyalty)
        {
            QueueByte(address, person, PersonStatusOffset, 5);
            QueueByte(address, person, LiveOfficerCorpsOffset, 0);
            QueueByte(address, person, LiveOfficerPostOffset, 0);
            QueueByte(address, person, 0x120, loyalty);
            QueuePersonWord(address, person, 0x19E, 0);
        }

        void QueueWord(long address, ushort before, ushort after) =>
            changes.Queue(address, BitConverter.GetBytes(before), BitConverter.GetBytes(after));

        void QueueByte(long address, HelperPerson person, int offset, byte after)
        {
            byte before = person.Record[offset];
            if (before != after) changes.Queue(address + offset, [before], [after]);
        }

        void QueuePersonWord(long address, HelperPerson person, int offset, ushort after)
        {
            ushort before = BinaryPrimitives.ReadUInt16LittleEndian(person.Record.AsSpan(offset));
            if (before != after) QueueWord(address + offset, before, after);
        }
    }

    private static bool AtHelperHome(byte[] record)
    {
        int home = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerHomeOffset));
        int position = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerPositionOffset));
        return LiveGovernanceRules.ValidHome(home) && home == position && (record[0x196] & 1) == 0;
    }

    private ushort HelperTurn(LiveBattle battle) => ReadUInt16(battle.Calendar + CalendarYearOffset + 2);

    private void RequireHelperBattle(LiveBattle expected, ushort? turn = null)
    {
        if (CurrentLiveBattle() != expected) throw new IOException("游戏或战局已变化，请重新读取看海助手。");
        CheckHelperBattle(expected, turn);
    }

    private void CheckHelperBattle(LiveBattle expected, ushort? turn = null)
    {
        CheckLiveBattle(expected);
        if (turn is ushort observed && HelperTurn(expected) != observed)
            throw new IOException("战局日期已变化，请暂停推进后重新读取。");
        if (TryUInt64(_root + 0xDE40) != _corps || TryUInt64(_root + 0xDAA8) != _cities ||
            TryUInt64(_root + 0xDCA0) != _forces)
            throw new IOException("当前战局的军团、势力或城市表已变化，请重新读取。");
    }

    private long RequireHelperPerson(HelperPerson expected)
    {
        var officer = expected.Officer;
        long address = LiveOfficerAddress(checked((ushort)officer.Id));
        var record = Read(address, PersonStride);
        if (record[PersonStatusOffset] != officer.Status || record[LiveOfficerCorpsOffset] != officer.CorpsId ||
            LiveForceForCorps(officer.CorpsId) != officer.ForceId || HelperName(record) != officer.Name)
            throw new IOException($"武将 {officer.Slot} 的身份或归属已变化，请重新读取。");
        return address;
    }

    private static string HelperName(ReadOnlySpan<byte> record) => DecodeName(record.Slice(0x12, 18)) + DecodeName(record.Slice(0x24, 18));
}
