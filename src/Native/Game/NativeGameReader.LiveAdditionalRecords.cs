using System.Buffers.Binary;
using System.IO;
using QuhaiPersonalityEditor;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    private const int LiveBuildingTable = 0x6D808;
    private const int LiveTraitTable = 0x7D440;
    private const int LiveGemTable = 0x78840;
    private const int LiveForceBookOffset = 0x120;
    private const int LiveForceFriendshipOffset = 0x184;
    private const int LiveForceTechnologyOffset = 0x18E;
    private sealed record LiveNamedTable(int Offset, int Count, string Type, int NameBytes, bool CanRename = false);

    // CurHai 2.7 database initialization at RVA 2EB540 binds these pointer tables to their RTTI types.
    private static readonly IReadOnlyDictionary<LiveCategory, LiveNamedTable> AdditionalTables =
        new Dictionary<LiveCategory, LiveNamedTable>
        {
            [LiveCategory.Treasure] = new(0x77248, 201, "CItemData", 14, CanRename: true),
            [LiveCategory.Foreign] = new(0x850B8, 5, "CForeignData", 8, CanRename: true),
            [LiveCategory.TacticBookDefinition] = new(LiveGemTable, 31, "CGemData", 14, CanRename: true),
            [LiveCategory.RegisteredTrait] = new(LiveTraitTable, 356, "CPersonalityData", 12),
            [LiveCategory.GeographicRegion] = new(0xD990, 12, "CRegionData", 6, CanRename: true),
            [LiveCategory.State] = new(0xD9F0, 23, "CStateData", 10, CanRename: true),
            [LiveCategory.Terrain] = new(0x735D0, 31, "CTerrainData", 8, CanRename: true),
            [LiveCategory.Facility] = new(0x736C8, 31, "CFacilityData", 10, CanRename: true),
            [LiveCategory.Formation] = new(0x76B58, 21, "CFormationData", 6, CanRename: true),
            [LiveCategory.Tactic] = new(0x76C00, 201, "CTacticsData", 10, CanRename: true),
            [LiveCategory.Kingdom] = new(0x77890, 101, "CKingdomData", 8, CanRename: true),
            [LiveCategory.Rank] = new(0x77BB8, 13, "CRankData", 14),
            [LiveCategory.Post] = new(0x77C20, 256, "CPostData", 10, CanRename: true),
            [LiveCategory.Doctrine] = new(0x78420, 11, "CDoctrineData", 8, CanRename: true),
            [LiveCategory.Policy] = new(0x78478, 121, "CPolicyData", 12, CanRename: true),
            [LiveCategory.Trait] = new(LiveTraitTable, 356, "CPersonalityData", 12),
            [LiveCategory.PolicyEffect] = new(0x7FFA8, 101, "CPolicyEffectData", 14),
            [LiveCategory.Advantage] = new(0x85028, 18, "CAdvantageData", 14),
            [LiveCategory.ForeignTechnology] = new(0x850E0, 9, "CForeignTechnologyData", 14, CanRename: true)
        };

    private IEnumerable<LiveRecordRow> LoadAdditionalLiveRecords(LiveOfficerCatalog roster, LiveCategory category) =>
        category switch
        {
            LiveCategory.TacticBook or LiveCategory.TacticBookDefinition => LoadLiveBookRows(roster, category),
            LiveCategory.ForeignTrade => LoadLiveForeignTradeRows(roster, category),
            LiveCategory.RegisteredOfficer => LoadLiveRegisteredOfficerRows(roster, category),
            LiveCategory.Building => LoadLiveBuildingRows(roster, category),
            _ => LoadLiveNamedRows(roster, category)
        };

    private IEnumerable<LiveRecordRow> LoadLiveBookRows(LiveOfficerCatalog roster, LiveCategory category)
    {
        // The 2.7 inventory accessor indexes Gem 1–30 and caps additions at 100.
        RequireLiveBytes(0x1CA4F1, "440FB7944120010000");
        RequireLiveBytes(0x21A6F0, "488D5652");
        var gems = ReadLivePointers(LiveGemTable, 31, "CGemData");
        var tactics = ReadLivePointers(AdditionalTables[LiveCategory.Tactic].Offset, 201, "CTacticsData");
        var tacticOptions = category == LiveCategory.TacticBookDefinition ? LiveRecordOptions(LiveCategory.Tactic) : [];
        var bookLabels = new List<(int Slot, string Label)>();
        for (int id = 1; id < gems.Rows.Length; id++)
        {
            long address = gems.Rows[id];
            if (TryUInt64(address) != gems.Vtable) throw new IOException("战法书定义未通过类型校验。");
            string name = DecodeName(Read(address + 0x10, 14));
            if (name.Length == 0 || name == "无效") continue;
            int tactic = Read(address + 0x52, 1)[0];
            string label = $"{id:D3} {name}";
            string tacticLabel = tactic == 0 ? "000 无" : $"{tactic:D3} 名称未识别";
            if (tactic > 0 && tactic < tactics.Rows.Length && TryUInt64(tactics.Rows[tactic]) == tactics.Vtable)
            {
                string tacticName = DecodeName(Read(tactics.Rows[tactic] + 0x10, 10));
                if (tacticName.Length > 0) tacticLabel = $"{tactic:D3} {tacticName}";
            }
            if (category == LiveCategory.TacticBookDefinition)
                yield return new(category, id, name, address, 0,
                    [new("名称", name, address + 0x10, 14, 1, 6, Text: true),
                     Number("对应战法", address + 0x52, 1, 200) with { Choices = tacticOptions },
                     Number("lp53", address + 0x53, 1, byte.MaxValue)]);
            else
                bookLabels.Add((id, $"{label} · 战法 {tacticLabel}"));
        }
        if (category == LiveCategory.TacticBookDefinition) yield break;
        foreach (var force in roster.Forces)
        {
            long address = _forces + force.Id * ForceStride;
            yield return new(category, force.Id, force.Name, address, ReadUInt16(address + 0x10),
                bookLabels.Select(book => Number(book.Label, address + LiveForceBookOffset + book.Slot * 2, 2, 100)).ToArray());
        }
    }

    private IEnumerable<LiveRecordRow> LoadLiveForeignTradeRows(LiveOfficerCatalog roster, LiveCategory category)
    {
        RequireLiveBytes(0x1C76B2, "410FB78C4784010000");
        RequireLiveBytes(0x1C7C0C, "420FB69C388E01000083FB04");
        var foreignSchema = AdditionalTables[LiveCategory.Foreign];
        var table = ReadLivePointers(foreignSchema.Offset, foreignSchema.Count, foreignSchema.Type);
        var countries = new List<(int Id, string Name)>();
        // Foreign receiver 0 is the native placeholder.
        for (int id = 1; id < table.Rows.Length; id++)
        {
            if (TryUInt64(table.Rows[id]) != table.Vtable)
                throw new IOException("外国资料未通过类型校验。");
            string name = DecodeName(Read(table.Rows[id] + 0x10, foreignSchema.NameBytes));
            if (name.Length > 0 && name != "无效") countries.Add((id, name));
        }
        foreach (var force in roster.Forces)
        {
            long address = _forces + force.Id * ForceStride;
            var fields = new List<LiveRecordField>();
            foreach (var (id, name) in countries)
            {
                fields.Add(Number($"{id:D2} {name} · 友好度", address + LiveForceFriendshipOffset + id * 2, 2, 1000));
                fields.Add(Number($"{id:D2} {name} · 已获技术等级", address + LiveForceTechnologyOffset + id, 1, 4));
            }
            yield return new(category, force.Id, force.Name, address, ReadUInt16(address + 0x10), fields.ToArray());
        }
    }

    private IEnumerable<LiveRecordRow> LoadLiveRegisteredOfficerRows(LiveOfficerCatalog roster, LiveCategory category)
    {
        foreach (var officer in roster.Officers.Where(officer => officer.Id is >= 3001 and <= 3150))
        {
            long address = LiveOfficerAddress(officer.Id);
            yield return new(category, officer.Id, officer.Name, address, officer.Status,
                [new("身份", $"{officer.Status:D2} {officer.State}"), new("所在城市", $"{officer.CityId:D2} {officer.City}"),
                 .. LiveFields.Where(field => field.Offset is >= 0x124 and <= 0x128)
                     .Select(field => Number(field.Name, address + field.Offset, 1, 255))]);
        }
    }

    private static string LiveBuildingForceName(LiveOfficerCatalog roster, int forceId) =>
        roster.Forces.FirstOrDefault(force => force.Id == forceId)?.Name ?? (forceId == 0 ? "无所属" : "未识别势力");

    private IEnumerable<LiveRecordRow> LoadLiveBuildingRows(LiveOfficerCatalog roster, LiveCategory category)
    {
        var table = ReadLivePointers(LiveBuildingTable, 3001, "CObjectData");
        var facilities = AdditionalTables[LiveCategory.Facility];
        var definitions = ReadLivePointers(facilities.Offset, facilities.Count, facilities.Type);
        var labels = definitions.Rows.Select(address => TryUInt64(address) == definitions.Vtable
            ? DecodeName(Read(address + 0x10, facilities.NameBytes))
            : throw new IOException("建筑种类表未通过类型校验。")).ToArray();
        LiveRecordOption[] kinds = labels.Select((name, id) => new LiveRecordOption((uint)id, name))
            .Where(option => option.Id > 2 && option.Name.Length != 0).ToArray();
        long first = table.Rows[0];
        byte[] records = Read(first, table.Rows.Length * 0x20);
        for (int id = 1; id < table.Rows.Length; id++)
        {
            long address = table.Rows[id];
            int start = id * 0x20;
            if (address != first + start || BinaryPrimitives.ReadInt64LittleEndian(records.AsSpan(start)) != table.Vtable)
                throw new IOException("建筑表未通过校验。");
            ushort tile = BinaryPrimitives.ReadUInt16LittleEndian(records.AsSpan(start + 0x10));
            byte type = records[start + 0x12];
            if (type == 0 || tile >= 48400) continue;
            string kind = type < labels.Length && labels[type].Length > 0 ? labels[type] : "建筑";
            string name = type is 1 or 2 && id < _cityNames.Length && !string.IsNullOrEmpty(_cityNames[id])
                ? _cityNames[id] : kind;
            int forceId = records[start + 0x13];
            string forceName = LiveBuildingForceName(roster, forceId);
            bool facility = id > 61 && type > 2;
            yield return new LiveRecordRow(category, id, name, address, tile,
                [facility ? Number("建筑种类", address + 0x12, 1, 30, 3) with { Choices = kinds } : new("建筑种类", $"{type:D3} {kind}"),
                 facility ? Number("地图格编号", address + 0x10, 2, 48399) : new("地图格编号", tile.ToString()),
                 new("所属势力", $"{forceId:D3} {forceName}"),
                 Number("耐久", address + 0x14, 2, ushort.MaxValue, 1),
                 Number("lp16", address + 0x16, 1, byte.MaxValue),
                 Number("lp17", address + 0x17, 1, byte.MaxValue)]) { OtherOwner = type };
        }
    }

    private IEnumerable<LiveRecordRow> LoadLiveNamedRows(LiveOfficerCatalog roster, LiveCategory category)
    {
        var schema = AdditionalTables[category];
        var source = ReadLivePointers(schema.Offset, schema.Count, schema.Type);
        CheckLiveDefinitionLayout(category);
        LiveRecordOption[] itemHolders = [], itemLocations = [];
        if (category == LiveCategory.Treasure)
        {
            RequireLiveBytes(0x2153A8, "488D5750");
            itemHolders = roster.Officers.Where(officer => officer.Status is >= 1 and <= 5)
                .Select(officer => new LiveRecordOption(officer.Id, officer.Name)).ToArray();
            var areas = ReadLivePointers(LiveAreaTable, LiveAreaCount, "CAreaData");
            itemLocations = areas.Rows.Select((location, id) =>
            {
                if (TryUInt64(location) != areas.Vtable) throw new IOException("宝物所在区域未通过类型校验。");
                var bytes = Read(location + 0x10, 0x25);
                return new LiveRecordOption((uint)id, bytes[0x24] != 0 ? DecodeName(bytes.AsSpan(0, 36)) : "");
            }).Where(location => location.Id > 0 && location.Name.Length > 0).ToArray();
        }
        int firstId = category == LiveCategory.RegisteredTrait ? RegisteredTraitStart() : 1;
        int count = category == LiveCategory.Trait ? RegisteredTraitStart() : schema.Count;
        bool trait = category is LiveCategory.RegisteredTrait or LiveCategory.Trait;
        LiveRecordOption[] conditions = [], effects = [];
        if (trait)
        {
            RequireLiveBytes(0x217649, "488D97B6000000");
            conditions = PersonalityCatalog.Conditions.Select((name, id) => new LiveRecordOption((uint)id, name))
                .Where(option => !option.Name.StartsWith("未知", StringComparison.Ordinal)).ToArray();
            effects = Enumerable.Range(0, PersonalityCatalog.Effects.Length)
                .Select(id => new LiveRecordOption((uint)id, PersonalityEffectsCatalog.EffectName((byte)id)))
                .Where(option => !option.Name.StartsWith("未知", StringComparison.Ordinal)).ToArray();
        }
        for (int id = firstId; id < count; id++)
        {
            long address = source.Rows[id];
            if (TryUInt64(address) != source.Vtable)
                throw new IOException($"{schema.Type} 编号 {id} 的记录未通过类型校验。");
            string name = DecodeName(Read(address + 0x10, schema.NameBytes));
            if (name.Length == 0 || name.Any(char.IsControl)) continue;
            var title = schema.CanRename ? DefinitionText("名称", address + 0x10, schema.NameBytes, 1) : new("名称", name);
            if (category == LiveCategory.Treasure)
                yield return LiveTreasureRow(roster, category, id, name, address, title, itemHolders, itemLocations);
            else if (trait)
            {
                yield return new(category, id, name, address, 0,
                    [title, Number("条件 1", address + 0xA4, 1, byte.MaxValue) with { Choices = conditions },
                     Number("条件 2", address + 0xAC, 1, byte.MaxValue) with { Choices = conditions },
                     SignedNumber("条件参数", address + 0xB4),
                     Number("效果 1", address + 0xB6, 1, byte.MaxValue) with { Choices = effects },
                     SignedNumber("效果 1 数值", address + 0xB8),
                     Number("效果 2", address + 0xBA, 1, byte.MaxValue) with { Choices = effects },
                     SignedNumber("效果 2 数值", address + 0xBC)]);
            }
            else if (category == LiveCategory.Foreign)
            {
                RequireLiveBytes(0x21988C, "488D5729");
                yield return new(category, id, name, address, 0, [title,
                    .. Enumerable.Range(1, 4).Select(level => Number($"获得物 Lv{level} 编号", address + 0x28 + level, 1, byte.MaxValue))]);
            }
            else if (category == LiveCategory.ForeignTechnology)
            {
                yield return new(category, id, name, address, 0, [title,
                    new("说明", DecodeName(Read(address + 0x1E, 38)), address + 0x1E, 38, 0, 18, Text: true),
                    Number("技术数值", address + 0x44, 1, byte.MaxValue)]);
            }
            else yield return new(category, id, name, address, 0, [title, .. LiveDefinitionFields(category, address)]);
        }
    }

    private LiveRecordRow LiveTreasureRow(LiveOfficerCatalog roster, LiveCategory category, int id, string name,
        long address, LiveRecordField title, LiveRecordOption[] itemHolders, LiveRecordOption[] itemLocations)
    {
        ushort holder = ReadUInt16(address + 0x4A);
        ushort location = ReadUInt16(address + 0x4C);
        byte status = Read(address + 0x50, 1)[0];
        string holderName = roster.Officers.FirstOrDefault(officer => officer.Id == holder)?.Name ??
            (holder == 0 ? "无持有人" : "未识别武将");
        string locationName = itemLocations.FirstOrDefault(option => option.Id == location)?.Name ??
            (location == 0 ? "无所在区域" : "未识别区域");
        LiveRecordField holderField = status == 1 ? Number("持有人", address + 0x4A, 2, MaxPersonId, 1) with { Choices = itemHolders }
            : new("持有人", $"{holder:D4} {holderName}");
        LiveRecordField locationField = status == 2 ? Number("所在区域", address + 0x4C, 2, LiveAreaCount - 1, 1) with { Choices = itemLocations }
            : new("所在区域", $"{location:D3} {locationName}");
        var reading = DecodeName(Read(address + 0x1E, 38));
        return new(category, id, name, address, holder,
            [title, new("读音", reading, address + 0x1E, 38, 0, 18, Text: true),
             Number("CG", address + 0x44, 1, byte.MaxValue), Number("种类", address + 0x45, 1, byte.MaxValue),
             Number("上升值", address + 0x46, 1, byte.MaxValue),
             Number("效果编号", address + 0x47, 1, byte.MaxValue), Number("效果参数", address + 0x48, 1, byte.MaxValue),
             Number("价值", address + 0x49, 1, byte.MaxValue),
             holderField, locationField, new("状态", status.ToString()), Flag("转让", address + 0x4F, 1)]);
    }

    private void CheckLiveDefinitionLayout(LiveCategory category)
    {
        var signature = category switch
        {
            LiveCategory.GeographicRegion => (0x21BB30, "488D5110488BCF"),
            LiveCategory.State => (0x21BB81, "488D561A"),
            LiveCategory.Kingdom => (0x21ABFC, "488D5318"),
            LiveCategory.Post => (0x21B5FA, "498D561A"),
            LiveCategory.Doctrine => (0x218911, "488D5718"),
            LiveCategory.Policy => (0x21B2C1, "488D561C"),
            LiveCategory.Facility => (0x218C7E, "498D54242E"),
            LiveCategory.Terrain => (0x21C79C, "488D572A"),
            LiveCategory.Formation => (0x219A8B, "488D5616"),
            LiveCategory.Tactic => (0x21BC65, "498D571A"),
            _ => (0, "")
        };
        if (signature.Item1 != 0) RequireLiveBytes(signature.Item1, signature.Item2);
    }

    private LiveRecordField DefinitionText(string name, long address, int width, uint min = 0) =>
        new(name, DecodeName(Read(address, width)), address, width, min, (uint)width / 2 - 1, Text: true);

    private LiveRecordField[] LiveDefinitionFields(LiveCategory category, long address) => category switch
    {
        LiveCategory.GeographicRegion => [DefinitionText("附加文字", address + 0x16, 14)],
        LiveCategory.State => [DefinitionText("附加文字", address + 0x1A, 14), DefinitionText("短文字", address + 0x28, 6)],
        LiveCategory.Kingdom => [DefinitionText("附加文字", address + 0x18, 14)],
        LiveCategory.Doctrine => [DefinitionText("附加文字", address + 0x18, 20)],
        LiveCategory.Policy => [DefinitionText("读音", address + 0x1C, 32), DefinitionText("说明", address + 0x3C, 92)],
        LiveCategory.Formation =>
        [
            DefinitionText("读音", address + 0x16, 14),
            DefinitionText("职责", address + 0x24, 8),
            DefinitionText("说明", address + 0x2C, 82)
        ],
        LiveCategory.Tactic => [DefinitionText("读音", address + 0x1A, 38)],
        LiveCategory.Terrain =>
        [
            DefinitionText("显示文字", address + 0x18, 18),
            Number("区域面积参数", address + 0x2A, 2, ushort.MaxValue),
            Number("lp2C", address + 0x2C, 1, byte.MaxValue),
            DefinitionText("附加文字", address + 0x2E, 18),
            Number("士气消耗参数", address + 0x40, 1, byte.MaxValue),
            Number("燃烧等级", address + 0x41, 1, 3)
        ],
        LiveCategory.Facility =>
        [
            DefinitionText("说明文字", address + 0x1A, 18),
            Number("lp2E", address + 0x2E, 2, ushort.MaxValue),
            Number("lp30", address + 0x30, 2, ushort.MaxValue),
            Number("lp32", address + 0x32, 2, ushort.MaxValue)
        ],
        _ => []
    };

    private LiveRecordOption[] LiveRecordOptions(LiveCategory category, Func<long, bool>? include = null)
    {
        var schema = AdditionalTables[category];
        var table = ReadLivePointers(schema.Offset, schema.Count, schema.Type);
        var choices = new List<LiveRecordOption> { new(0, "无") };
        for (uint id = 1; id < table.Rows.Length; id++)
        {
            long address = table.Rows[id];
            if (TryUInt64(address) != table.Vtable) throw new IOException($"编号 {id} 的 {schema.Type} 资料未通过校验。");
            string name = DecodeName(Read(address + 0x10, schema.NameBytes));
            if (name.Length > 0 && name != "无效" && !name.Any(char.IsControl) && (include?.Invoke(address) ?? true))
                choices.Add(new(id, name));
        }
        return choices.ToArray();
    }

    private int RegisteredTraitStart()
    {
        var source = new RosterSource(() => Path.Combine(Path.GetDirectoryName(ExecutablePath)!, "0010_SC", "fixdataex.s14"));
        return new RosterDocument(source.Shared, RosterKind.FixedPersonality, requireExisting: true).FixedPersonalityCount;
    }

    private (long[] Rows, long Vtable) ReadLivePointers(int offset, int count, string type)
    {
        byte[] table = Read(_root + offset, count * sizeof(long));
        var rows = new long[count];
        for (int id = 0; id < count; id++)
        {
            rows[id] = BinaryPrimitives.ReadInt64LittleEndian(table.AsSpan(id * sizeof(long)));
            if (rows[id] < 0x10000) throw new IOException($"{type} 数据表还未加载。");
        }
        return (rows, LiveRecordVtable(rows[0], type));
    }

    private bool AdditionalLiveRecordStillMatches(LiveRecordRow row, ushort? holderAfter, uint? tileAfter, uint? typeAfter) => row.Category switch
    {
        LiveCategory.RegisteredOfficer => LiveOfficerAddress((ushort)row.Id) == row.Identity &&
            Read(row.Identity + PersonStatusOffset, 1)[0] == row.Owner,
        LiveCategory.TacticBook or LiveCategory.ForeignTrade => TryUInt64(_root + 0xDCA0) == _forces &&
            _forces + row.Id * ForceStride == row.Identity && ReadUInt16(row.Identity + 0x10) == row.Owner,
        LiveCategory.Building => LiveBuildingStillMatches(row, tileAfter, typeAfter),
        LiveCategory.Treasure => LiveTreasureStillMatches(row, holderAfter),
        _ => CheckLiveNamedRecord(row)
    };

    private bool LiveBuildingStillMatches(LiveRecordRow row, uint? tileAfter, uint? typeAfter) =>
        TryUInt64(_root + LiveBuildingTable + row.Id * 8L) == row.Identity &&
        ReadUInt16(row.Identity + 0x10) is ushort tile && (tile == row.Owner || tile == tileAfter) &&
        Read(row.Identity + 0x12, 1)[0] is byte type && (type == row.OtherOwner || type == typeAfter) &&
        row.Fields[2].Value.StartsWith(Read(row.Identity + 0x13, 1)[0].ToString("D3") + " ", StringComparison.Ordinal);

    private bool LiveTreasureStillMatches(LiveRecordRow row, ushort? holderAfter) =>
        CheckLiveNamedRecord(row) && ReadUInt16(row.Identity + 0x4A) is ushort holder &&
        (holder == row.Owner || holder == holderAfter) &&
        Read(row.Identity + 0x50, 1)[0].ToString() == row.Fields.Single(field => field.Name == "状态").Value;

    private bool CheckLiveNamedRecord(LiveRecordRow row) =>
        AdditionalTables.TryGetValue(row.Category, out var table) &&
        TryUInt64(_root + table.Offset + row.Id * 8L) == row.Identity &&
        LiveRecordVtable(row.Identity, table.Type) != 0 &&
        (table.CanRename || DecodeName(Read(row.Identity + 0x10, table.NameBytes)) == row.Name);
}
