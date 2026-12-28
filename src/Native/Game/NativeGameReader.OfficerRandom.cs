using System.Buffers.Binary;
using System.IO;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal static LiveOfficerWrite[] PlanOfficerRandom(byte[] record, OfficerRandomOptions options,
        OfficerRandomPool pool, Random random, ushort year)
    {
        options.Validate();
        if (record.Length != PersonStride) throw new InvalidDataException("武将记录长度不符。");
        var fields = new Dictionary<LiveField, string>();
        void Set(int offset, string value) => fields.Add(LiveFields.Single(field => field.Offset == offset), value);
        var abilities = options.GetAbilityRanges();
        for (int i = 0; i < abilities.Length; i++)
        {
            int offset = 0x124 + i;
            if (abilities[i].Range is { } range)
                Set(offset, range.Draw(random, record[offset]).ToString());
        }
        if (options.Policy)
            Set(0x185, OfficerRandomRules.Draw(random, "政策", pool.Policies.Where(id => id is >= 1 and <= 120),
                1, null)[0].ToString());
        if (options.Doctrine) Set(0x184, random.Next(1, 7).ToString());
        if (options.PolicyLevel is { } level) Set(0x1BA, level.Draw(random).ToString());
        if (options.Traits != null)
        {
            var slots = Enumerable.Range(0, 5).Select(i =>
                (int)BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(0x150 + 2 * i))).ToArray();
            Set(0x150, string.Join(",", OfficerRandomRules.DrawTraits(random, options, pool, slots)));
        }
        if (options.Tactics)
        {
            int count = record.AsSpan(0x168, 10).Count((byte)0);
            Set(0x168, string.Join(",", OfficerRandomRules.Draw(random, "战法",
                pool.Tactics.Where(id => id is > 0 and < TacticDataService.RecordCount),
                10 - count, options.TacticCount)));
        }
        int[]? formations = options.Formations
            ? OfficerRandomRules.Draw(random, "阵型", Enumerable.Range(1, 10), LiveFormations(record).Length,
                options.FormationCount) : null;
        int preferred = options.Supplies ? random.Next(3, 6) : -1;
        for (int i = 0; i < 12; i++)
        {
            int offset = 0x1A2 + 2 * i;
            if (i is >= 3 and <= 5)
            {
                if (options.Supplies) Set(offset, preferred == i ? "5" : "3");
            }
            else if (options.Heart is { } heart)
            {
                int raw = BinaryPrimitives.ReadInt16LittleEndian(record.AsSpan(offset));
                if (heart.Relative && raw is not (-20 or -10 or 0 or 10 or 20))
                    throw new InvalidDataException("无法确认原内心档位，请核对战局数据。");
                Set(offset, heart.Draw(random, raw / 10 + 3, 1, 5).ToString());
            }
        }
        // Only selected fields are supplied. Compare encoded bytes even if a noncanonical heart value
        // happens to display as the requested level in the free-form officer editor.
        return PlanLivePlacement(record, fields, formations, year, null, 0, null, preserveDisplayValues: false);
    }

    internal static (ushort Id, LiveOfficerWrite Edit)[] PlanOfficerRandomBatch(LiveBattle battle,
        IReadOnlyList<LiveOfficerSnapshot> people, OfficerRandomOptions options, OfficerRandomPool pool, Random random)
    {
        options.Validate();
        if (people.Count == 0) throw new InvalidDataException("当前战局没有可随机的武将。");
        var ids = new HashSet<ushort>();
        bool participating = false;
        var edits = new List<(ushort, LiveOfficerWrite)>();
        foreach (var person in people)
        {
            if (person.Battle != battle || PersonIndex(person.Id) < 1 || !ids.Add(person.Id) ||
                person.Bytes.Length != PersonStride ||
                BinaryPrimitives.ReadUInt16LittleEndian(person.Bytes.AsSpan(PersonIdOffset)) != person.Id ||
                !OfficerRandomRules.Eligible(person.Bytes[PersonStatusOffset], 0,
                    BinaryPrimitives.ReadUInt16LittleEndian(person.Bytes.AsSpan(0x11A))))
                throw new InvalidDataException($"战局或武将 {person.Id} 身份不符，请重新读取。");
            if (!OfficerRandomRules.Included(person.Id, options)) continue;
            participating = true;
            var changes = PlanOfficerRandom(person.Bytes, options, pool, random, battle.Year);
            edits.AddRange(changes.Select(edit => (person.Id, edit)));
        }
        if (!participating) throw new InvalidDataException("当前范围没有可随机的武将。");
        return edits.ToArray();
    }

    internal static void ApplyOfficerRandomBatch((ushort Id, LiveOfficerWrite Edit)[] edits, Action check,
        Func<ushort, LiveOfficerWrite, byte[]> read, Action<ushort, LiveOfficerWrite, byte[]> write)
    {
        check();
        var owners = new Dictionary<LiveOfficerWrite, ushort>(ReferenceEqualityComparer.Instance);
        foreach (var (id, edit) in edits)
        {
            owners.Add(edit, id);
            if (!read(id, edit).AsSpan().SequenceEqual(edit.Before))
                throw new IOException($"武将 {id} 的待改字段已变化，请重新读取。");
        }
        ApplyLiveWrites(edits.Select(item => item.Edit), check, edit => read(owners[edit], edit),
            (edit, bytes) => write(owners[edit], edit, bytes), () =>
            {
                foreach (var (id, edit) in edits)
                    if (!read(id, edit).AsSpan().SequenceEqual(edit.After))
                        throw new IOException($"武将 {id} 的随机结果复核不符。");
                check();
            });
    }

    private OfficerRandomPool ReadRandomPool(OfficerRandomOptions options)
    {
        // Use the loaded battle, including its resolved fixed/custom slots, not a second disk roster.
        var traits = new Dictionary<int, byte>();
        if (options.Traits != null)
        {
            RequireLiveBytes(0x217649, "488D97B6000000");
            var schema = AdditionalTables[LiveCategory.Trait];
            var table = ReadLivePointers(schema.Offset, schema.Count, schema.Type);
            for (int id = 1; id < table.Rows.Length; id++)
            {
                long address = table.Rows[id];
                if (TryUInt64(address) != table.Vtable) throw new IOException($"个性 {id} 类型校验失败。");
                byte color = Read(address + 0xBE, 1)[0];
                string name = DecodeName(Read(address + 0x10, schema.NameBytes));
                if (OfficerRandomRules.ValidTrait(id, color, name)) traits.Add(id, color);
            }
        }
        static bool Named(string name) => !string.IsNullOrWhiteSpace(name) && name is not ("无效" or "无")
            && !name.Any(char.IsControl);
        int[] Choices(LiveCategory category, Func<long, bool>? include = null)
        {
            CheckLiveDefinitionLayout(category);
            return LiveRecordOptions(category, include).Where(row => row.Id > 0 && Named(row.Name))
                .Select(row => (int)row.Id).ToArray();
        }
        bool HasPolicyEffect(long address)
        {
            // The native policy effect list starts at +0x98 and terminates at ID 0.
            byte firstEffect = Read(address + 0x98, 1)[0];
            return firstEffect > 0 && firstEffect < AdditionalTables[LiveCategory.PolicyEffect].Count;
        }
        // CTacticsData deserializes the category at +0x40; 0 is the native invalid category.
        bool HasTacticCategory(long address) => Read(address + 0x40, 1)[0] is >= 1 and <= 9;
        if (options.Tactics) RequireLiveBytes(0x21BC80, "498D5740488BCE");
        return new(traits, options.Tactics ? Choices(LiveCategory.Tactic, HasTacticCategory) : [],
            options.Policy ? Choices(LiveCategory.Policy, HasPolicyEffect) : []);
    }

    internal static LiveOfficerRow[] RandomRoster(LiveOfficerCatalog catalog)
    {
        var rows = catalog.Officers.Where(r => OfficerRandomRules.SupportedId(r.Id) &&
            !string.IsNullOrWhiteSpace(r.Name) && OfficerRandomRules.Eligible(r.Status, r.ForceId, r.CityId))
            .OrderBy(r => r.Id).ToArray();
        if (rows.Select(r => r.Id).Distinct().Count() != rows.Length)
            throw new InvalidDataException("武将编号重复，请重新读取。");
        return rows;
    }

    internal static void RequireRandomRoster(LiveOfficerCatalog expected, LiveOfficerCatalog current)
    {
        if (expected.Battle != current.Battle || !RandomRoster(expected).SequenceEqual(RandomRoster(current)))
            throw new IOException("战局或武将名单已变化，请重新读取排除名单。");
    }

    internal static LiveOfficerRow[] SelectTargets(LiveOfficerCatalog catalog, OfficerRandomOptions options)
    {
        options.ValidateScope();
        var rows = RandomRoster(catalog);
        if (options.ExcludedIds.Except(rows.Select(r => r.Id)).Any())
            throw new InvalidDataException("排除名单与当前战局不符，请重新读取。");
        var selected = rows.Where(r => OfficerRandomRules.Included(r.Id, options)).ToArray();
        if (selected.Length == 0) throw new InvalidDataException("当前范围没有可随机的武将。");
        return selected;
    }

    internal sealed class OfficerRandomPlan(LiveBattle battle, OfficerRandomOptions options, OfficerRandomPool pool,
        Dictionary<ushort, LiveOfficerSnapshot> people, (ushort Id, LiveOfficerWrite Edit)[] edits)
    {
        internal LiveOfficerCatalog? Catalog { get; init; }
        internal LiveBattle Battle { get; } = battle;
        internal OfficerRandomOptions Options { get; } = options;
        internal OfficerRandomPool Pool { get; } = pool;
        internal Dictionary<ushort, LiveOfficerSnapshot> People { get; } = people;
        internal (ushort Id, LiveOfficerWrite Edit)[] Edits { get; } = edits;
        internal int Changed { get; } = edits.Select(item => item.Id).Distinct().Count();
        private int _used;
        internal void Claim()
        {
            if (Interlocked.Exchange(ref _used, 1) != 0) throw new InvalidOperationException("本次随机已提交。");
        }
    }

    internal OfficerRandomPlan PrepareOfficerRandom(OfficerRandomOptions options, LiveOfficerCatalog? expected = null)
    {
        options.Validate();
        options = options with { ExcludedIds = options.ExcludedIds.ToArray() };
        var catalog = LoadLiveOfficers();
        if (expected != null) RequireRandomRoster(expected, catalog);
        var selected = SelectTargets(catalog, options);
        var pool = ReadRandomPool(options);
        var people = new List<LiveOfficerSnapshot>();
        foreach (var row in selected)
        {
            var bytes = Read(LiveOfficerAddress(row.Id), PersonStride);
            if (bytes[PersonStatusOffset] != row.Status || LiveForceForCorps(bytes[0x118]) != row.ForceId ||
                BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(0x11A)) != row.CityId)
                throw new IOException("武将状态已变化，请重新读取。");
            people.Add(new(catalog.Battle, row.Id, bytes));
        }
        var edits = PlanOfficerRandomBatch(catalog.Battle, people, options, pool, Random.Shared);
        CheckLiveBattle(catalog.Battle);
        return new(catalog.Battle, options, pool, people.ToDictionary(person => person.Id), edits) { Catalog = catalog };
    }

    internal int CommitOfficerRandom(OfficerRandomPlan plan)
    {
        if (!_writable) throw new InvalidOperationException("游戏进程未以写入权限打开。");
        plan.Claim();
        if (CurrentLiveBattle() != plan.Battle) throw new IOException("游戏或战局已变化，请重新读取。");
        var current = LoadLiveOfficers();
        RequireRandomRoster(plan.Catalog ?? throw new IOException("缺少随机名单。"), current);
        if (!plan.People.Keys.SequenceEqual(SelectTargets(current, plan.Options).Select(row => row.Id)))
            throw new IOException("参与名单已变化，请重新读取。");
        var pool = ReadRandomPool(plan.Options);
        if (!pool.Traits.SequenceEqual(plan.Pool.Traits) || !pool.Policies.SequenceEqual(plan.Pool.Policies) ||
            !pool.Tactics.SequenceEqual(plan.Pool.Tactics))
            throw new IOException("战局的随机候选已经变化，请重新读取。");
        foreach (var (id, person) in plan.People)
            if (!Read(LiveOfficerAddress(id), PersonStride).AsSpan().SequenceEqual(person.Bytes))
                throw new IOException($"武将 {id} 数据已变化，请重新读取。");

        long Address(ushort id, LiveOfficerWrite edit)
        {
            long address = LiveOfficerAddress(id);
            var identity = Read(address + 0x118, 7);
            if (!identity.AsSpan().SequenceEqual(plan.People[id].Bytes.AsSpan(0x118, 7)) ||
                !OfficerRandomRules.Eligible(identity[6], LiveForceForCorps(identity[0]),
                    BinaryPrimitives.ReadUInt16LittleEndian(identity.AsSpan(2))))
                throw new IOException($"武将 {id} 的状态或归属已变化。");
            return address + edit.Offset;
        }
        ApplyOfficerRandomBatch(plan.Edits, () => CheckLiveBattle(plan.Battle),
            (id, edit) => Read(Address(id, edit), edit.Before.Length),
            (id, edit, bytes) => WriteLiveField(Address(id, edit), bytes));
        return plan.Changed;
    }
}
