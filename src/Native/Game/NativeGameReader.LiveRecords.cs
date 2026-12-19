using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal enum LiveCategory
    {
        Global, Force, Corps, City, Gate, Region, Army, Building, Treasure, TacticBook, Foreign, ForeignTrade, RegisteredOfficer,
        RegisteredTrait, GeographicRegion, State, Terrain, Facility, Formation, Tactic, Kingdom, Rank, Post, Doctrine,
        Policy, Trait, PolicyEffect, Advantage, ForeignTechnology, TacticBookDefinition, Diplomacy
    }
    internal sealed record LiveRecordOption(uint Id, string Name)
    {
        public string? Display { get; init; }
        public string Label => Display ?? $"{Id:D3} {Name}";
    }
    internal sealed record LiveRecordField(string Name, string Value, long Address = 0, int Width = 0, uint Min = 0, uint Max = 0, bool Text = false)
    {
        public bool Editable => Address > 0;
        public string? ReadOnlyReason { get; init; }
        public LiveRecordOption[]? Choices { get; init; }
        public byte Mask { get; init; }
        public bool SignedWord { get; init; }
        public long MirrorAddress { get; init; }
        public byte MirrorRaw { get; init; }
        public string Caption => Choices is null ? Value :
            Choices.FirstOrDefault(choice => choice.Id.ToString() == Value)?.Label ?? $"{Value} 未识别";
    }
    internal sealed record LiveRecordRow(LiveCategory Category, int Id, string Name, long Identity, ushort Owner, LiveRecordField[] Fields)
    {
        public string Label => $"{Id:D3}  {Name}";
        public ushort OtherOwner { get; init; }
    }
    private const int LiveUnitTable = 0x7DF60, LiveUnitCount = 501;
    private const int LiveGateBase = 0xD410, LiveGateStride = 0xC0;
    private const int LiveAreaTable = 0x6C860, LiveAreaCount = 501, LiveAreaStride = 0x98;

    private long LiveRecordVtable(long address, string type)
    {
        long table = TryUInt64(address);
        long locator = TryUInt64(table - sizeof(long));
        if (table < _moduleBase || locator < _moduleBase)
            throw new IOException($"战局记录类型未通过校验（{type}）。");
        uint rva = BinaryPrimitives.ReadUInt32LittleEndian(Read(locator + 12, 4));
        byte[] name = Encoding.ASCII.GetBytes($".?AV{type}@@\0");
        if (!Read(_moduleBase + rva + 16, name.Length).AsSpan().SequenceEqual(name))
            throw new IOException($"战局记录类型未通过校验（{type}）。");
        return table;
    }

    internal LiveRecordRow[] LoadLiveRecords(LiveBattle expected, LiveCategory category)
    {
        var roster = LoadLiveOfficers();
        if (roster.Battle != expected) throw new IOException("战局已变化，请重新读取。");
        var output = new List<LiveRecordRow>();
        if (category == LiveCategory.Global)
            output.Add(new(category, 0, "当前战局", expected.Root, 0,
                [new("当前年份", $"{expected.Year} 年"), new("武将", $"{roster.Officers.Length} 人"),
                 new("有效城市", $"{roster.Cities.Length} 座"), new("现存势力", $"{roster.Forces.Length} 个")]));
        else if (category == LiveCategory.Force)
            AddLiveForceRows(roster, category, output);
        else if (category == LiveCategory.Diplomacy)
            output.AddRange(LoadLiveDiplomacy(roster));
        else if (category == LiveCategory.Corps)
            AddLiveCorpsRows(roster, category, output);
        else if (category == LiveCategory.City)
            AddLiveCityRows(roster, category, output);
        else if (category == LiveCategory.Gate)
            AddLiveGateRows(roster, category, output);
        else if (category == LiveCategory.Region)
            AddLiveRegionRows(roster, category, output);
        else if (category == LiveCategory.Army)
            AddLiveArmyRows(roster, category, output);
        else
            output.AddRange(LoadAdditionalLiveRecords(roster, category));
        CheckLiveBattle(expected);
        return output.ToArray();
    }

    private static string LiveRecordPerson(LiveOfficerCatalog roster, ushort id) =>
        id == 0 ? "000 无" : $"{id:D4} {roster.Officers.FirstOrDefault(row => row.Id == id)?.Name ?? "姓名未识别"}";

    private static string LiveRecordForce(LiveOfficerCatalog roster, int id) =>
        id == 0 ? "000 无所属" : $"{id:D3} {roster.Forces.FirstOrDefault(row => row.Id == id)?.Name ?? "势力未识别"}";

    private void AddLiveForceRows(LiveOfficerCatalog roster, LiveCategory category, List<LiveRecordRow> output)
    {
        RequireLiveBytes(0x2149AF, "488D5747");
        RequireLiveBytes(0x214B35, "488D975E010000");
        var titles = LiveRecordOptions(LiveCategory.Rank);
        var names = LiveRecordOptions(LiveCategory.Kingdom);
        var formations = LiveRecordOptions(LiveCategory.Formation);
        foreach (var force in roster.Forces)
        {
            long address = _forces + force.Id * ForceStride;
            ushort ruler = ReadUInt16(address + 0x10);
            output.Add(new(category, force.Id, force.Name, address, ruler,
                [LiveRulerField(roster, force.Id, address, ruler, LiveRecordPerson(roster, ruler)), Number("爵位", address + 0x47, 1, 12) with { Choices = titles },
                 Number("国号", address + 0x48, 1, 100) with { Choices = names },
                 Number("势力色", address + 0x49, 1, 59), Number("军师", address + 0x52, 2, MaxPersonId) with
                 { Choices = [new(0, "无"), .. roster.Officers.Where(officer => officer.ForceId == force.Id && officer.Status == 4)
                     .Select(officer => new LiveRecordOption(officer.Id, officer.Name))] },
                 Number("水上阵型", address + 0x15E, 1, 20) with { Choices = formations },
                 Number("主义经验", address + 0x164, 4, 9999999),
                 Number("lp4A", address + 0x4A, 1, byte.MaxValue), Number("lp4B", address + 0x4B, 1, byte.MaxValue),
                 Number("lp15F", address + 0x15F, 1, byte.MaxValue), Number("lp160", address + 0x160, 1, byte.MaxValue),
                 Number("lp161", address + 0x161, 1, byte.MaxValue), Number("lp162", address + 0x162, 2, ushort.MaxValue),
                 Number("lp168", address + 0x168, 1, byte.MaxValue), Number("lp16A", address + 0x16A, 2, ushort.MaxValue),
                 Number("lp16C", address + 0x16C, 2, ushort.MaxValue), Number("lp170", address + 0x170, 4, uint.MaxValue),
                 Number("lp174", address + 0x174, 2, ushort.MaxValue), Number("lp176", address + 0x176, 2, ushort.MaxValue),
                 Number("lp178", address + 0x178, 2, ushort.MaxValue),
                 new("城市数量", roster.Cities.Count(city => city.ForceId == force.Id).ToString()) { ReadOnlyReason = "按当前城市归属统计。" },
                 new("势力武将", roster.Officers.Count(person => person.ForceId == force.Id).ToString()) { ReadOnlyReason = "按当前武将归属统计。" }]));
        }
    }

    private void AddLiveCorpsRows(LiveOfficerCatalog roster, LiveCategory category, List<LiveRecordRow> output)
    {
        RequireLiveBytes(0x2141EE, "488D5711");
        RequireLiveBytes(0x214421, "488D5714");
        RequireLiveBytes(0x214483, "488D5720");
        RequireLiveBytes(0x214543, "488D5717");
        RequireLiveBytes(0x21454F, "488D5718");
        RequireLiveBytes(0x21455B, "488D5719");
        var delegationTargets = new List<LiveRecordOption> { new(0, "无") };
        delegationTargets.AddRange(roster.Cities.Select(city =>
            new LiveRecordOption((uint)(0x200 | city.Id), city.Name) { Display = $"{city.Id:D3} 城市 · {city.Name}" }));
        delegationTargets.AddRange(roster.Forces.Select(force =>
            new LiveRecordOption((uint)(0x700 | force.Id), force.Name) { Display = $"{force.Id:D3} 势力 · {force.Name}" }));
        delegationTargets.AddRange(Enumerable.Range(1, CorpsCount - 1)
            .Where(id => roster.Forces.Any(force => force.Id == LiveForceForCorps(id)))
            .Select(id => new LiveRecordOption((uint)(0x800 | id), LiveRecordPerson(roster, ReadUInt16(_corps + id * CorpsStride + 0x12)))
                { Display = $"{id:D3} 军团 · {LiveRecordPerson(roster, ReadUInt16(_corps + id * CorpsStride + 0x12))}" }));
        var knownTargets = delegationTargets.ToArray();
        var forceChoices = roster.Forces.Where(force => force.Id < 46)
            .Select(force => new LiveRecordOption((uint)force.Id, force.Name)).ToArray();
        for (int id = 1; id < CorpsCount; id++)
        {
            int owner = LiveForceForCorps(id);
            if (!roster.Forces.Any(force => force.Id == owner)) continue;
            long address = _corps + id * CorpsStride;
            ushort commander = ReadUInt16(address + 0x12);
            string name = roster.Officers.FirstOrDefault(officer => officer.Id == commander)?.Name ?? LiveRecordForce(roster, owner);
            bool primary = Read(address + 0x11, 1)[0] == 1;
            var commanderOptions = roster.Officers.Where(officer => officer.ForceId == owner &&
                (primary ? officer.Status is >= 2 and <= 4 :
                    officer.Status is 3 or 4 && roster.Cities.Any(city => city.Id == officer.CityId && city.CorpsId == id)))
                .Select(officer => new LiveRecordOption(officer.Id, officer.Name)).Prepend(new(commander, name))
                .DistinctBy(option => option.Id).ToArray();
            ushort target = ReadUInt16(address + 0x18);
            LiveRecordOption[] options = knownTargets.Any(option => option.Id == target) ? knownTargets
                : [new LiveRecordOption(target, "当前目标") { Display = (target >> 8) is 0 or 255 ? "000 无" : $"{target & 0xFF:D3} 当前类型 {target >> 8}" }, .. knownTargets];
            output.Add(new(category, id, name, address, (ushort)owner,
                [!primary && owner < 46 ? Number("所属势力", address + 0x10, 1, 45, 1) with { Choices = forceChoices }
                     : new("所属势力", LiveRecordForce(roster, owner)) { ReadOnlyReason = "第一军团由所属势力的君主管理。" },
                 Number("都督／主将", address + 0x12, 2, MaxPersonId, 1) with { Choices = commanderOptions },
                 Number("序号", address + 0x11, 1, byte.MaxValue, 1),
                 Number("剩余命令书", address + 0x14, 1, byte.MaxValue),
                 Number("方针编号", address + 0x17, 1, byte.MaxValue),
                 Number("委任目标", address + 0x18, 2, ushort.MaxValue) with { Choices = options },
                 Number("重视", address + 0x1A, 1, 4),
                 Flag("允许登用", address + 0x1B, 4), Flag("允许攻击", address + 0x1B, 8),
                 Flag("允许运输", address + 0x1B, 16), Flag("允许募兵", address + 0x1B, 32),
                 Flag("允许交易", address + 0x1B, 64), Flag("允许拆除", address + 0x1B, 128),
                 Number("资金用途", address + 0x20, 1, 2), Number("军粮用途", address + 0x21, 1, 2),
                 Number("兵力用途", address + 0x22, 1, 2),
                 new("所属城市", string.Join("、", roster.Cities.Where(city => city.CorpsId == id).Select(city => $"{city.Id:D2} {city.Name}")))
                     { ReadOnlyReason = "按各城市的军团归属生成。在「城市」表调整军团。" }]));
        }
    }

    private void AddLiveCityRows(LiveOfficerCatalog roster, LiveCategory category, List<LiveRecordRow> output)
    {
        RequireLiveBytes(0x213B99, "488D97B8000000");
        var tactics = LiveRecordOptions(LiveCategory.Tactic);
        var forceChoices = roster.Forces.Where(force => force.Id < 46)
            .Select(force => new LiveRecordOption((uint)force.Id, force.Name)).ToArray();
        foreach (var city in roster.Cities)
        {
            long address = CityRecord(city.Id);
            output.Add(new(category, city.Id, city.Name, address, Read(address + 0x30, 1)[0],
                [city.Id <= 46 && city.ForceId is > 0 and < 46
                     ? new LiveRecordField("势力", city.ForceId.ToString(), address + 0x30, 1, 1, 45) { Choices = forceChoices }
                     : new("势力", LiveRecordForce(roster, city.ForceId)),
                 LiveCityDistrictField(city, address, id => LiveRecordPerson(roster, id), id => LiveRecordForce(roster, id)),
                 LiveGovernorField(roster, city, address),
                 Number("资金", address + 0x34, 4, 9999999), Number("军粮", address + 0x38, 4, 9999999),
                 Number("兵力", address + 0x3C, 4, 300000), .. LiveBaseFields(address, city.Id, tactics),
                 Number("规模", address + 0xB8, 1, 4, 1), Number("行情", address + 0xC8, 1, byte.MaxValue, 1)]));
        }
    }

    private void AddLiveGateRows(LiveOfficerCatalog roster, LiveCategory category, List<LiveRecordRow> output)
    {
        var territories = ReadGateTerritories();
        for (int index = 0; index < 10; index++)
        {
            long address = _cities + LiveGateBase + index * LiveGateStride;
            int id = ReadUInt16(address + 0x4E);
            if (id != index + 52) continue;
            if (!territories.TryGetValue(id, out var gate)) continue;
            int corps = roster.Cities.FirstOrDefault(city => city.Id == gate.City && city.ForceId == gate.Force)?.CorpsId ?? 0;
            output.Add(new(category, id, _cityNames[id], address, (ushort)corps,
                [new("势力", LiveRecordForce(roster, gate.Force)), new("军团", $"{corps:D3} {(corps is > 0 and < CorpsCount ? LiveRecordPerson(roster, ReadUInt16(_corps + corps * CorpsStride + 0x12)) : "无")}"),
                 LiveGateCityField(roster, gate),
                 LiveGovernorField(roster, new(id, _cityNames[id], corps, gate.Force), address), Number("驻军", address + 0x3C, 4, 300000),
                 .. LiveBaseFields(address, id, null)]));
        }
    }

    private void AddLiveRegionRows(LiveOfficerCatalog roster, LiveCategory category, List<LiveRecordRow> output)
    {
        RequireLiveBytes(0x21254E, "488D5754");
        RequireLiveBytes(0x212638, "488D5736");
        RequireLiveBytes(0x212832, "488D5735");
        byte[] table = Read(_root + LiveAreaTable, LiveAreaCount * sizeof(long));
        long first = BinaryPrimitives.ReadInt64LittleEndian(table);
        long vtable = LiveRecordVtable(first, "CAreaData");
        byte[] regions = Read(first, LiveAreaCount * LiveAreaStride);
        var officialsByCity = roster.Officers.Where(person => person.Status is >= 1 and <= 4)
            .ToLookup(person => person.CityId, person => new LiveRecordOption(person.Id, person.Name));
        var cityOptions = roster.Cities.Select(city => new LiveRecordOption((uint)city.Id, city.Name)).ToArray();
        for (int id = 1; id < LiveAreaCount; id++)
        {
            long address = first + id * LiveAreaStride;
            var row = regions.AsSpan(id * LiveAreaStride, LiveAreaStride);
            if (BinaryPrimitives.ReadInt64LittleEndian(table.AsSpan(id * 8)) != address ||
                BinaryPrimitives.ReadInt64LittleEndian(row) != vtable)
                throw new IOException("当前区域数组未通过校验。");
            string name = DecodeName(row.Slice(0x10, 36));
            ushort city = row[0x34];
            if (name.Length == 0 || city == 0 || city > CityCount) continue;
            output.Add(new(category, id, name, address, city,
                [Number("所属都市圈", address + LiveAreaAffiliatedCity, 1, CityCount, 1) with { Choices = cityOptions },
                 Number("商业开发", address + 0x3C, 2, 1000), Number("农业开发", address + 0x3E, 2, 1000),
                 Number("兵营开发", address + 0x40, 2, 1000),
                 Number("金钱基础产出", address + 0x44, 2, ushort.MaxValue), Number("军粮基础产出", address + 0x46, 2, ushort.MaxValue),
                 Number("募兵基础产出", address + 0x48, 2, ushort.MaxValue), Number("人口", address + 0x52, 2, ushort.MaxValue),
                 Number("治安", address + 0x54, 1, 100),
                 Number("负责", address + 0x36, 2, MaxPersonId) with { Choices = [new(0, "无"), .. officialsByCity[row[0x35]]] }]));
        }
    }

    private void AddLiveArmyRows(LiveOfficerCatalog roster, LiveCategory category, List<LiveRecordRow> output)
    {
        RequireLiveBytes(0x212B00, "488D561D");
        byte[] table = Read(_root + LiveUnitTable, LiveUnitCount * sizeof(long));
        long first = BinaryPrimitives.ReadInt64LittleEndian(table);
        if (first < 0x10000) throw new IOException("部队数组还未加载。");
        var rows = Read(first, LiveUnitCount * PersonStride);
        long vtable = LiveRecordVtable(first, "CArmyUnitData");
        var formations = LiveRecordOptions(LiveCategory.Formation);
        var tactics = LiveRecordOptions(LiveCategory.Tactic);
        for (int slot = 0; slot < LiveUnitCount; slot++)
        {
            long address = first + slot * PersonStride;
            var row = rows.AsSpan(slot * PersonStride, PersonStride);
            if (BinaryPrimitives.ReadInt64LittleEndian(table.AsSpan(slot * 8)) != address ||
                BinaryPrimitives.ReadInt64LittleEndian(row) != vtable)
                throw new IOException("当前部队数组未通过校验。");
            if (row[0x10] == 0) continue;
            ushort leader = BinaryPrimitives.ReadUInt16LittleEndian(row[0x12..]);
            if (!roster.Officers.Any(person => person.Id == leader)) continue;
            output.Add(new(category, slot, LiveRecordPerson(roster, leader) + " 部队", address, leader,
                [new("主将", LiveRecordPerson(roster, leader)), Number("兵力", address + 0x16, 2, ushort.MaxValue, 1),
                 Number("伤兵", address + 0x18, 2, ushort.MaxValue), Number("士气", address + 0x1A, 1, byte.MaxValue),
                 Number("陆上阵型", address + 0x1B, 1, 20) with { Choices = formations },
                 Number("水上阵型", address + 0x1C, 1, 20) with { Choices = formations },
                 .. Enumerable.Range(0, 3).Select(index =>
                     Number($"战法 {index + 1}", address + 0x1D + index, 1, 200) with { Choices = tactics }),
                 Number("混乱", address + 0x23, 1, byte.MaxValue),
                 Number("止步", address + 0x24, 1, byte.MaxValue),
                 new("挑衅", Read(address + 0x25, 1)[0].ToString()),
                 Number("资金", address + 0x5C, 4, 9999999), Number("军粮", address + 0x60, 4, 9999999),
                 .. Enumerable.Range(0, 3).Select(index => Number($"lp{0x20 + index:X}", address + 0x20 + index, 1, byte.MaxValue))]));
        }
    }

    internal LiveRecordRow SaveLiveRecord(LiveBattle battle, LiveRecordRow expected, IReadOnlyDictionary<string, string> input)
    {
        if (!_writable) throw new InvalidOperationException("游戏进程未以写入权限打开。");
        var actual = LoadLiveRecords(battle, expected.Category).SingleOrDefault(row => row.Id == expected.Id);
        if (actual is null || actual.Identity != expected.Identity || actual.Owner != expected.Owner || actual.OtherOwner != expected.OtherOwner)
            throw new IOException("当前数据对象已变化，请重新读取战局。");
        if (expected.Category == LiveCategory.Building &&
            !actual.Fields.Where(field => !field.Editable).SequenceEqual(expected.Fields.Where(field => !field.Editable)))
            throw new IOException("建筑类型或归属已变化，请重新读取。");
        if (expected.Category == LiveCategory.Treasure && actual.Fields.Single(field => field.Name == "状态").Value !=
            expected.Fields.Single(field => field.Name == "状态").Value)
            throw new IOException("宝物状态已变化，请重新读取。");
        var changes = new LiveRecordChanges();
        PlanLiveFields(battle, expected, actual, input, changes);
        var edits = changes.Edits;
        var addresses = changes.Addresses;
        ApplyLiveWrites(edits, () => VerifyLiveRecord(battle, expected, actual, changes),
            edit => Read(addresses[edit.Offset], edit.Before.Length), (edit, bytes) =>
        {
            if (!WriteProcessMemory(_handle, new IntPtr(addresses[edit.Offset]), bytes, (nuint)bytes.Length, out nuint written) ||
                written != (nuint)bytes.Length)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "写入战局记录失败。");
        });
        return LoadLiveRecords(battle, expected.Category).Single(row => row.Id == expected.Id);
    }

    private sealed class LiveRecordChanges
    {
        internal readonly List<LiveOfficerWrite> Edits = new();
        internal readonly List<long> Addresses = new();
        internal readonly Dictionary<long, int> EditByAddress = new();
        internal readonly List<Action> VerifyLinkedFields = new();
        internal ushort? RulerAfter;
        internal int? DistrictAfter;
        internal uint? ForceAfter, TileAfter, TypeAfter;
        internal ushort? HolderAfter;

        internal void Queue(long address, byte[] before, byte[] after)
        {
            if (!EditByAddress.TryAdd(address, Addresses.Count)) throw new InvalidDataException("所选改动会同时写入同一游戏字段，请分别应用。");
            Edits.Add(new(Addresses.Count, before, after));
            Addresses.Add(address);
        }
    }

    private void PlanLiveFields(LiveBattle battle, LiveRecordRow expected, LiveRecordRow actual,
        IReadOnlyDictionary<string, string> input, LiveRecordChanges changes)
    {
        foreach (var field in expected.Fields.Where(field => field.Editable))
        {
            if (!input.TryGetValue(field.Name, out var text) || text == field.Value) continue;
            var current = actual.Fields.SingleOrDefault(item => item.Name == field.Name);
            if (current is null || current with { Choices = null } != field with { Choices = null })
                throw new IOException($"{field.Name}已变化，请重新读取。");
            byte[] before;
            var after = new byte[field.Width];
            if (field.Text)
            {
                if (LiveRecordRules.TextError(field.Name, text, field.Min, field.Max) is { } issue)
                    throw new InvalidDataException(issue);
                before = Read(field.Address, field.Width);
                if (DecodeName(before) != field.Value) throw new IOException($"{field.Name}已变化，请重新读取。");
                new UnicodeEncoding(false, false, true).GetBytes(text, after);
            }
            else if (field.SignedWord)
            {
                if (LiveRecordRules.SignedWordError(field.Name, text, out short number) is { } issue)
                    throw new InvalidDataException(issue);
                before = new byte[sizeof(short)];
                BinaryPrimitives.WriteInt16LittleEndian(before, short.Parse(field.Value));
                BinaryPrimitives.WriteInt16LittleEndian(after, number);
            }
            else
            {
                if (LiveRecordRules.NumberError(field.Name, text, field.Min, field.Max,
                    () => current.Choices?.Select(option => option.Id), out uint number) is { } issue)
                    throw new InvalidDataException(issue);
                if (TryPlanLiveLeadership(battle, actual, field, number, input, changes)) continue;
                if (TryPlanLiveAffiliation(actual, field, number, input, changes)) continue;
                PlanLiveNumber(actual, field, number, after, changes);
                continue;
            }
            changes.Queue(field.Address, before, after);
        }
    }

    private bool TryPlanLiveLeadership(LiveBattle battle, LiveRecordRow actual, LiveRecordField field,
        uint number, IReadOnlyDictionary<string, string> input, LiveRecordChanges changes)
    {
        if (field.Name is "太守" or "守将" or "君主")
        {
            ushort next = checked((ushort)number);
            if (field.Name == "君主")
            {
                if (actual.Fields.SingleOrDefault(f => f.Name == "军师") is { } advisor)
                    LiveRecordRules.RequireSeparateAdvisor(input, advisor.Value);
                changes.RulerAfter = next;
            }
            changes.VerifyLinkedFields.Add(PlanLiveAppointment(actual, field, next, changes.Queue));
            return true;
        }
        if (actual.Category == LiveCategory.Corps && field.Name == "都督／主将")
        {
            changes.VerifyLinkedFields.Add(PlanLiveCorpsCommander(battle, actual, field, (ushort)number, changes.Queue));
            return true;
        }
        return false;
    }

    private bool TryPlanLiveAffiliation(LiveRecordRow actual, LiveRecordField field, uint number,
        IReadOnlyDictionary<string, string> input, LiveRecordChanges changes)
    {
        if (actual.Category == LiveCategory.City && field.Name is "军团" or "势力" ||
            actual.Category == LiveCategory.Gate && field.Name == "附属城市")
        {
            string appointment = actual.Category == LiveCategory.City ? "太守" : "守将";
            LiveRecordRules.RequireSeparateGovernor(input, appointment,
                () => actual.Fields.Single(f => f.Name == appointment).Value);
            var district = actual.Category == LiveCategory.City ? actual.Fields.Single(f => f.Name == "军团") : field;
            LiveRecordRules.RequireSeparateDistrict(input, field.Name, district.Name, district.Value);
            int destination = field.Name == "势力" ? LivePrimaryDistrict((int)number) : (int)number;
            changes.VerifyLinkedFields.Add(PlanLiveBaseDistrict(actual, district, destination, changes.Queue));
            if (actual.Category == LiveCategory.City) changes.DistrictAfter = destination;
            return true;
        }
        if (actual.Category == LiveCategory.Corps && field.Name == "所属势力")
        {
            changes.VerifyLinkedFields.Add(PlanLiveCorpsTransfer(actual, (int)number, changes.Queue));
            changes.ForceAfter = number;
            return true;
        }
        if (actual.Category == LiveCategory.Region && field.Name == "所属都市圈")
        {
            changes.VerifyLinkedFields.Add(PlanLiveAreaAffiliation(actual, field, (int)number, changes.Queue));
            return true;
        }
        if (actual.Category == LiveCategory.Building && field.Name == "地图格编号")
        {
            changes.VerifyLinkedFields.Add(PlanLiveFacilityMove(actual, (int)number, changes.Queue));
            changes.TileAfter = number;
            return true;
        }
        return false;
    }

    private void PlanLiveNumber(LiveRecordRow actual, LiveRecordField field, uint number,
        byte[] after, LiveRecordChanges changes)
    {
        if (actual.Category == LiveCategory.Building && field.Name == "建筑种类") changes.TypeAfter = number;
        if (actual.Category == LiveCategory.Treasure && field.Address == actual.Identity + 0x4A)
            changes.HolderAfter = checked((ushort)number);
        var before = new byte[field.Width];
        if (field.Mask != 0)
        {
            before = Read(field.Address, 1);
            if (ExtractPackedByte(before[0], field.Mask).ToString() != field.Value)
                throw new IOException($"{field.Name}已变化，请重新读取。");
            if (changes.EditByAddress.TryGetValue(field.Address, out int existing))
            {
                if (!before.AsSpan().SequenceEqual(changes.Edits[existing].Before))
                    throw new IOException($"{field.Name}已变化，请重新读取。");
                changes.Edits[existing].After[0] = SetPackedByte(changes.Edits[existing].After[0], field.Mask, (byte)number);
                return;
            }
            after[0] = SetPackedByte(before[0], field.Mask, (byte)number);
            if (field.MirrorAddress != 0)
            {
                var mirrorBefore = Read(field.MirrorAddress, 1);
                if (mirrorBefore[0] != field.MirrorRaw)
                    throw new IOException("对方的同盟期限已变化，请重新读取。");
                if (number > 0 && (field.Value == "0" || ExtractPackedByte(mirrorBefore[0], field.Mask) == 0))
                    CheckLiveAllianceObjectives(actual);
                changes.Queue(field.MirrorAddress, mirrorBefore, [SetPackedByte(mirrorBefore[0], field.Mask, (byte)number)]);
            }
        }
        else
        {
            WriteRecordNumber(before, uint.Parse(field.Value));
            WriteRecordNumber(after, number);
        }
        changes.Queue(field.Address, before, after);
    }

    private void VerifyLiveRecord(LiveBattle battle, LiveRecordRow expected, LiveRecordRow actual,
        LiveRecordChanges changes)
    {
        CheckLiveBattle(battle);
        bool same = expected.Category switch
        {
            LiveCategory.City or LiveCategory.Gate => LiveBaseStillMatches(actual, changes.DistrictAfter),
            LiveCategory.Force => LiveForceStillMatches(actual, changes.RulerAfter),
            LiveCategory.Diplomacy => LiveDiplomacyStillMatches(actual),
            LiveCategory.Corps => LiveCorpsStillMatches(actual, changes.ForceAfter),
            LiveCategory.Army => LiveArmyStillMatches(actual),
            LiveCategory.Region => LiveRegionStillMatches(actual),
            _ => AdditionalLiveRecordStillMatches(actual, changes.HolderAfter, changes.TileAfter, changes.TypeAfter)
        };
        if (!same) throw new IOException("当前记录已变化。");
        foreach (var verify in changes.VerifyLinkedFields) verify();
    }

    private bool LiveBaseStillMatches(LiveRecordRow actual, int? districtAfter) =>
        TryUInt64(_root + 0xDAA8) == _cities &&
            ReadUInt16(actual.Identity + 0x4E) == actual.Id &&
            (actual.Category == LiveCategory.Gate || Read(actual.Identity + 0x69, 1)[0] == 0 &&
                Read(actual.Identity + 0x30, 1)[0] is byte district && (district == actual.Owner || district == districtAfter)) &&
            (actual.Fields.FirstOrDefault(field => field.Name == "耐久") is not { } durability ||
                LiveBaseObject(actual.Id) + 0x14 == durability.Address);

    private bool LiveForceStillMatches(LiveRecordRow actual, ushort? rulerAfter) =>
        TryUInt64(_root + 0xDCA0) == _forces &&
            ReadUInt16(actual.Identity + 0x10) is ushort ruler && (ruler == actual.Owner || ruler == rulerAfter);

    private bool LiveCorpsStillMatches(LiveRecordRow actual, uint? forceAfter) =>
        TryUInt64(_root + 0xDE40) == _corps &&
            LiveForceForCorps(actual.Id) is int owner && (owner == actual.Owner || owner == forceAfter);

    private bool LiveArmyStillMatches(LiveRecordRow actual) =>
        TryUInt64(_root + LiveUnitTable + actual.Id * 8) == actual.Identity &&
            Read(actual.Identity + 0x10, 1)[0] != 0 && ReadUInt16(actual.Identity + 0x12) == actual.Owner;

    private bool LiveRegionStillMatches(LiveRecordRow actual) =>
        TryUInt64(_root + LiveAreaTable + actual.Id * 8) == actual.Identity &&
            Read(actual.Identity + 0x34, 1)[0] == actual.Owner &&
            DecodeName(Read(actual.Identity + 0x10, 36)) == actual.Name;

    private IEnumerable<LiveRecordField> LiveBaseFields(long address, int id, LiveRecordOption[]? tactics)
    {
        yield return Number("伤兵", address + 0x40, 4, 300000);
        yield return Number("士气", address + 0x44, 1, byte.MaxValue);
        yield return Number("最大耐久", address + 0x46, 2, ushort.MaxValue);
        yield return Number("耐久", LiveBaseObject(id) + 0x14, 2, ushort.MaxValue, 1);
        if (tactics is not null)
            yield return Number("战法", address + 0x48, 1, 200) with { Choices = tactics };
        yield return Number("混乱", address + 0x49, 1, byte.MaxValue);
        yield return Number("动摇", address + 0x4A, 1, byte.MaxValue);
        yield return Number("挑衅", address + 0x4B, 1, byte.MaxValue);
    }

    private long LiveBaseObject(int id)
    {
        long address = TryUInt64(_root + LiveBuildingTable + id * 8L);
        if (LiveRecordVtable(address, "CObjectData") == 0 || Read(address + 0x12, 1)[0] != (id < 52 ? 1 : 2))
            throw new IOException($"据点 {id:D2} 的建筑记录未通过校验。");
        return address;
    }

    private LiveRecordField Number(string label, long address, int width, uint limit, uint minimum = 0)
    {
        uint value = width switch
        {
            1 => Read(address, 1)[0],
            2 => ReadUInt16(address),
            4 => BinaryPrimitives.ReadUInt32LittleEndian(Read(address, 4)),
            _ => throw new ArgumentOutOfRangeException(nameof(width))
        };
        return new(label, value.ToString(), address, width, minimum, limit);
    }

    private LiveRecordField Flag(string label, long address, byte mask) =>
        new(label, (Read(address, 1)[0] & mask) != 0 ? "1" : "0", address, 1, 0, 1)
        { Mask = mask, Choices = [new(0, "×"), new(1, "√")] };

    internal static int ExtractPackedByte(byte original, byte mask) =>
        (original & mask) >> System.Numerics.BitOperations.TrailingZeroCount((uint)mask);

    internal static byte SetPackedByte(byte original, byte mask, byte value) =>
        (byte)((original & ~mask) | ((value << System.Numerics.BitOperations.TrailingZeroCount((uint)mask)) & mask));

    private LiveRecordField SignedNumber(string label, long address) =>
        new(label, unchecked((short)ReadUInt16(address)).ToString(), address, sizeof(short)) { SignedWord = true };

    private static void WriteRecordNumber(Span<byte> bytes, uint value)
    {
        if (bytes.Length == 1) bytes[0] = (byte)value;
        else if (bytes.Length == 2) BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)value);
        else BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
    }
}
