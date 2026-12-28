using System.Buffers.Binary;
using System.IO;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal sealed record CityShuffleScene(long Strategy, long Game, long Layout, long Hud);
    internal sealed record CityShuffleSkipped(int Id, string Name, string Reason);
    internal sealed record CityShuffleCity(LiveCity City, long Address);
    internal sealed record CityShufflePerson(LiveOfficerRow Officer, long Address)
    {
        internal int Position { get; init; }
        internal int Corps { get; init; }
        internal ushort Home { get; init; }
        internal bool IsBusy { get; init; }
    }
    internal sealed record CityShuffleSource(
        LiveBattle Battle, ushort Turn, CityShuffleScene Scene, IReadOnlyList<CityShuffleCity> Cities,
        IReadOnlyList<LiveForce> Factions, IReadOnlyList<CityShufflePerson> Wanderers,
        IReadOnlyList<CityShuffleSkipped> SkippedFactions, IReadOnlyList<CityShuffleSkipped> SkippedWanderers)
    {
        internal IReadOnlyList<CityShuffleForceSite> ForceSites { get; init; } = [];
        internal CityShuffleMapCell[] MapCells { get; init; } = [];
        internal IReadOnlyDictionary<int, byte> MapColors { get; init; } = new Dictionary<int, byte>();
        internal IReadOnlyDictionary<int, int> MapCityAnchors { get; init; } = new Dictionary<int, int>();
        internal IReadOnlyList<int> EmptyCityIds { get; init; } = [];
        internal IReadOnlyList<CityShuffleCorpsTarget> CorpsTargets { get; init; } = [];
        internal IReadOnlyList<CityShufflePerson> GateResidents { get; init; } = [];
        internal IReadOnlyList<CityShuffleUnit> Units { get; init; } = [];
        internal IReadOnlyList<LiveOfficerRow> Prisoners { get; init; } = [];
        internal IReadOnlyList<LiveOfficerRow> ActivePeople { get; init; } = [];
        internal IReadOnlySet<uint> Assigned { get; init; } = new HashSet<uint>();
        internal CityShuffleLand? Land { get; init; }
        internal CityShuffleCityGraph? CityGraph { get; init; }
        internal string? CityGraphIssue { get; init; }
        internal string? FactionBlockReason { get; init; }
        internal CityShuffleFaction[] FactionDraftRows() => Factions.Select(force => new CityShuffleFaction(force.Id,
            Cities.Where(city => city.City.ForceId == force.Id).Select(city => city.City.Id).ToArray())).ToArray();
        internal CityShuffleDraft CreateDraft() => new(FactionDraftRows(),
            Wanderers.Select(person => new CityShuffleWanderer(person.Officer.Id, person.Officer.CityId)),
            Cities.Select(city => city.City.Id), EmptyCityIds, CityGraph);
    }

    internal CityShuffleSource LoadCityShuffleSource()
    {
        RequireLiveBytes(0x3F1820, "4883EC28E827DCC1FF488BC8488D1595");
        RequireLiveBytes(0x509340, "40534883EC20488BD9E80261B0FF4883");
        RequireLiveBytes(0x783C50, "40534883EC208B4140488BD983E0033C");
        var scene = ReadCityShuffleScene();
        var battle = CurrentLiveBattle();
        ushort turn = ReadUInt16(battle.Calendar + CalendarYearOffset + 2);
        var roster = LoadLiveOfficers();
        var cities = roster.Cities.Where(city => city.Id <= 46)
            .Select(city => new CityShuffleCity(city, CityRecord(city.Id))).ToArray();
        var cityIds = cities.Select(city => city.City.Id).ToHashSet();
        var forces = roster.Forces.Where(force => force.Id is > 0 and < 46).ToArray();
        var skippedFactions = new List<CityShuffleSkipped>();
        var wanderers = new List<CityShufflePerson>();
        var skippedWanderers = new List<CityShuffleSkipped>();
        var assigned = LiveAssignedOfficerIds().ToHashSet();
        var members = LiveRosterMembers().ToHashSet();
        CityShuffleForceSite[] sites = [];
        CityShuffleUnit[] units = [];
        CityShufflePerson[] gateResidents = [];
        CityShuffleCorpsTarget[] corpsTargets = [];
        CityShuffleLand? land = null;
        CityShuffleCityGraph? graph = null;
        string? graphIssue = null;
        string? factionBlockReason = null;
        try
        {
            if (roster.Cities.Any(city => city.Id > 46 && forces.Any(force => force.Id == city.ForceId)))
                throw new IOException("有正常势力占据特殊城市，暂不能安全重排全部势力。");
            units = ReadCityShuffleUnits(roster);
            land = ReadCityShuffleLand(cities, forces, roster, units);
            sites = ReadCityShuffleForceSites(roster, cities, forces, land, members);
            corpsTargets = ReadCityShuffleCorpsTargets(roster.Forces);
            gateResidents = ReadCityShuffleGateResidents(roster, land, members);
        }
        catch (Exception error) when (error is IOException or NotSupportedException)
        {
            factionBlockReason = error.Message;
        }
        try { graph = ReadCityShuffleGraph(cities); }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            graphIssue = $"无法核对本局城市邻接。{error.Message}";
            factionBlockReason ??= graphIssue;
        }
        var areaCities = land?.Regions.ToDictionary(area => area.Id, area => area.CityId) ?? new();
        foreach (var person in roster.Officers.Where(row => row.Status is 5 or 8))
        {
            long address = LiveOfficerAddress(person.Id);
            byte[] record = Read(address, PersonStride);
            ushort home = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerHomeOffset));
            ushort position = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerPositionOffset));
            if (person.ForceId == 0 && record[PersonStatusOffset] == person.Status && members.Contains(address) &&
                !assigned.Contains(person.Id) && TryCityShuffleUnaffiliatedLocation(person.Status,
                    record[LiveOfficerCorpsOffset], (record[0x196] & 1) != 0, home, position, cityIds, areaCities, out int city))
                wanderers.Add(new(person with { CityId = city }, address) { Home = home, Position = position });
            else
                skippedWanderers.Add(new(person.Id, person.Name, "身份、实际位置或任务状态未通过核对。"));
        }

        if (roster.Battle != battle)
            throw new IOException("读取随机换城名单期间战局已变化。");
        CheckCityShuffleSource(battle, turn, scene);
        return new(battle, turn, scene, Array.AsReadOnly(cities), Array.AsReadOnly(forces),
            wanderers.AsReadOnly(), skippedFactions.AsReadOnly(), skippedWanderers.AsReadOnly())
        {
            ForceSites = Array.AsReadOnly(sites),
            FactionBlockReason = factionBlockReason,
            EmptyCityIds = sites.Where(site => site.Force.Id == 0).Select(site => site.City.City.Id).ToArray(),
            MapCells = land?.Cells ?? [],
            MapColors = land?.Colors ?? new Dictionary<int, byte>(),
            MapCityAnchors = land?.Anchors ?? new Dictionary<int, int>(),
            Land = land,
            CityGraph = graph,
            CityGraphIssue = graphIssue,
            GateResidents = gateResidents,
            Units = units,
            CorpsTargets = corpsTargets,
            Prisoners = roster.Officers.Where(person => person.Status == 6).ToArray(),
            Assigned = assigned,
            ActivePeople = roster.Officers.Where(person => person.Status is >= 1 and <= 4).ToArray()
        };
    }

    internal CityShuffleCityGraph ReadCityShuffleGraph(IReadOnlyList<CityShuffleCity> cities)
    {
        var ids = cities.Select(city => city.City.Id).ToHashSet();
        var table = TryRead(_cities + CityStride, CityCount * CityStride, projectCityShuffle: false) ??
            throw new IOException("城市邻接数据尚未完整加载。");
        var links = new Dictionary<int, int[]>(cities.Count);
        for (int slot = 0; slot < CityCount; slot++)
        {
            var row = table.AsSpan(slot * CityStride, CityStride);
            int id = BinaryPrimitives.ReadUInt16LittleEndian(row[0x4E..]);
            if (ids.Contains(id) && !links.TryAdd(id, ReadCityShuffleNeighbors(row, id)))
                throw new InvalidDataException($"城市 {id} 的邻接记录重复。");
        }
        if (links.Count != ids.Count)
            throw new InvalidDataException("城市邻接数据尚未完整加载。");
        return BuildCityShuffleGraph(links);
    }

    // The live city object has ten slots. The on-disk database is a different structure.
    internal static int[] ReadCityShuffleNeighbors(ReadOnlySpan<byte> row, int expectedId)
    {
        if (row.Length < 0x62 || BinaryPrimitives.ReadUInt16LittleEndian(row[0x4E..]) != expectedId)
            throw new InvalidDataException($"城市 {expectedId} 的邻接记录不匹配。");
        var result = row.Slice(0x58, 10).ToArray().Where(value => value != 0).Select(value => (int)value).ToArray();
        if (result.Any(value => value is < 1 or > 61 || value == expectedId) ||
            result.Distinct().Count() != result.Length)
            throw new InvalidDataException($"城市 {expectedId} 的邻接编号无效。");
        return result;
    }

    internal static CityShuffleCityGraph BuildCityShuffleGraph(IReadOnlyDictionary<int, int[]> links)
    {
        var cityIds = links.Keys.Where(id => id is > 0 and <= CityCount).ToArray();
        return new(cityIds, cityIds.SelectMany(id => links[id]
            .Where(next => next > id && next <= CityCount && links.TryGetValue(next, out var back) && back.Contains(id))
            .Select(next => (id, next))));
    }

    private CityShufflePerson[] ReadCityShuffleGateResidents(LiveOfficerCatalog roster, CityShuffleLand land, IReadOnlySet<long> members)
    {
        var gateIds = land.Gates.Select(gate => gate.Id).ToHashSet();
        return roster.Officers.Where(person => person.Status is >= 1 and <= 4 && gateIds.Contains(person.CityId))
            .Select(person =>
            {
                long address = LiveOfficerAddress(person.Id);
                byte[] record = Read(address, PersonStride);
                if (!members.Contains(address) || record[PersonStatusOffset] != person.Status ||
                    LiveForceForCorps(record[LiveOfficerCorpsOffset]) != person.ForceId ||
                    BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerHomeOffset)) != person.CityId)
                    throw new IOException($"{person.Name}的关隘驻守身份无法核对。");
                return new CityShufflePerson(person, address) {
                    Position = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerPositionOffset)),
                    Corps = record[LiveOfficerCorpsOffset],
                    IsBusy = (record[0x196] & 1) != 0
                };
            }).ToArray();
    }

    internal readonly record struct LiveWriteRecord(long Address, byte[] Before, byte[] After,
        IReadOnlyList<long>? IdentityAddresses = null);

    // The native host keeps the map paused while its confirmation is active. Its second guard
    // checks campaign identity alone so loss of the interaction cannot block a safe restoration.
    internal void ConfirmCityShuffle(CityShuffleSource source, CityShuffleDraft draft,
        Action requireNativeAction, Action requireSameCampaign, Action? recoverUnchanged = null)
    {
        ArgumentNullException.ThrowIfNull(requireNativeAction);
        ArgumentNullException.ThrowIfNull(requireSameCampaign);
        if (!_writable)
            throw new InvalidOperationException("游戏进程未以写入权限打开。");
        draft.Confirm(preview => ApplyPreviewWithRecoverySignal(source, preview, requireNativeAction,
            requireSameCampaign, recoverUnchanged));
    }

    internal IReadOnlyList<LiveWriteRecord> ApplyCityShuffleLivePreview(CityShuffleSource source,
        CityShufflePreview preview, Action requireNativeAction, Action requireSameCampaign, Action? recoverUnchanged = null)
    {
        ArgumentNullException.ThrowIfNull(requireNativeAction);
        ArgumentNullException.ThrowIfNull(requireSameCampaign);
        if (!_writable)
            throw new InvalidOperationException("游戏进程未以写入权限打开。");
        return ApplyPreviewWithRecoverySignal(source, preview, requireNativeAction, requireSameCampaign, recoverUnchanged);
    }

    internal IReadOnlyList<LiveWriteRecord> ReplaceCityShuffleLivePreview(CityShuffleSource source,
        CityShufflePreview preview, IReadOnlyList<LiveWriteRecord> previous, Action requireNativeAction,
        Action requireSameCampaign)
    {
        try
        {
            requireNativeAction();
            CheckCityShuffleSource(source.Battle, source.Turn, source.Scene);
            if (!_writable || _cityShuffleOriginalView is not null)
                throw new InvalidOperationException("换城预览无法在当前读取状态下替换。");

            // Normalize only the ledger. A full raw comparison happens in the
            // transaction before any new bytes are written.
            var current = ComposeCityShuffleWrites([], previous).Ledger;
            try { VerifyCityShuffleWriteBytes(current, true, requireNativeAction, Read); }
            catch (CityShufflePreflightException error)
            {
                throw new CityShufflePreviewMutationUncertainException(error);
            }

            CityShuffleWritePlan plan;
            _cityShuffleOriginalView = new(current);
            try { plan = PlanCityShufflePreview(source, preview); }
            finally { _cityShuffleOriginalView = null; }

            var transition = ComposeCityShuffleWrites(current, plan.Writes);
            var citiesByCorpsAddress = source.Cities.ToDictionary(city => city.Address + 0x30);
            var affected = new Dictionary<CityShuffleCity, (byte Current, byte Target)>();
            foreach (var edit in transition.Comparisons)
                for (int i = 0; i < edit.Before.Length; i++)
                    if (citiesByCorpsAddress.TryGetValue(edit.Address + i, out var city))
                        affected.Add(city, (edit.Before[i], edit.After[i]));
            foreach (var city in plan.Affected)
                affected.TryAdd(city, ((byte)city.City.CorpsId, (byte)city.City.CorpsId));

            var people = CityShufflePeopleByField(source);

            int checks = 0;
            ExecuteCityShuffleTransition(transition, () =>
            {
                requireNativeAction();
                if ((checks++ & 127) == 0)
                    CheckIdentities();
            }, () =>
            {
                requireSameCampaign();
                CheckLiveBattle(source.Battle);
                CheckTableRoots();
            }, Read, WriteLiveField, CheckIdentities, CheckPersonAddress, () =>
            {
                requireSameCampaign();
                CheckLiveBattle(source.Battle);
                CheckTableRoots();
                foreach (long address in current.SelectMany(edit => edit.IdentityAddresses ?? [edit.Address]).Distinct())
                    CheckPersonAddress(address);
                VerifyCityShuffleWriteBytes(current, true, requireSameCampaign, Read);
            });
            return transition.Ledger;

            void CheckPersonAddress(long address)
            {
                if (people.TryGetValue(address, out var person))
                    CheckCityShufflePersonIdentity(person);
            }

            void CheckTableRoots()
            {
                CheckCityShuffleTableRoots(source);
                plan.CheckMap();
            }

            void CheckIdentities()
            {
                CheckCityShuffleSource(source.Battle, source.Turn, source.Scene);
                CheckTableRoots();
                if (affected.Count == 0)
                    return;
                var records = Read(_cities + CityStride, CityCount * CityStride);
                foreach (var (city, (before, after)) in affected)
                {
                    int offset = checked((int)(city.Address - _cities - CityStride));
                    var row = records.AsSpan(offset, CityStride);
                    if (BinaryPrimitives.ReadUInt16LittleEndian(row[0x4E..]) != city.City.Id ||
                        row[0x69] != 0 || row[0x30] != before && row[0x30] != after ||
                        LiveForceForCorps(city.City.CorpsId) != city.City.ForceId)
                        throw new IOException("目标城市或归属已变化，请重新读取。");
                }
            }
        }
        catch (Exception error) when (error is (IOException or InvalidDataException or InvalidOperationException or
                                      System.ComponentModel.Win32Exception or UnauthorizedAccessException or
                                      NotSupportedException or RecordCaptureException) and
                                      not CityShufflePreviewMutationUncertainException and not CityShufflePreflightException)
        {
            throw new CityShufflePreflightException($"{error.Message} 本次换城保留原预览。");
        }
    }

    private IReadOnlyList<LiveWriteRecord> ApplyPreviewWithRecoverySignal(CityShuffleSource source,
        CityShufflePreview preview, Action requireNativeAction, Action requireSameCampaign, Action? recoverUnchanged)
    {
        bool wrote = false;
        try
        {
            return ApplyCityShufflePreview(source, preview, requireNativeAction, requireSameCampaign,
                () => wrote = true, recoverUnchanged);
        }
        catch
        {
            if (!wrote)
                recoverUnchanged?.Invoke();
            throw;
        }
    }

    internal void RestoreCityShuffleLivePreview(IReadOnlyList<LiveWriteRecord> writes, Action requireSameCampaign,
        CityShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(writes);
        ArgumentNullException.ThrowIfNull(requireSameCampaign);
        if (writes.Count == 0)
            return;
        if (!_writable)
            throw new InvalidOperationException("游戏进程未以写入权限打开。");
        int checks = 0;
        RestoreCityShuffleWrites(writes, () =>
        {
            requireSameCampaign();
            if ((checks++ & 127) == 0)
            {
                CheckLiveBattle(source.Battle);
                CheckCityShuffleTableRoots(source);
            }
        }, Read, WriteLiveField, CityShuffleIdentityGuard(source));
    }

    internal void VerifyCityShuffleLivePreview(CityShuffleSource source, IReadOnlyList<LiveWriteRecord> writes,
        Action requireSameCampaign)
    {
        requireSameCampaign();
        CheckCityShuffleSource(source.Battle, source.Turn, source.Scene);
        CheckCityShuffleTableRoots(source);
        VerifyCityShuffleAppliedWrites(writes, requireSameCampaign, Read, CityShuffleIdentityGuard(source));
        requireSameCampaign();
        CheckCityShuffleSource(source.Battle, source.Turn, source.Scene);
        CheckCityShuffleTableRoots(source);
    }

    internal static void VerifyCityShuffleAppliedWrites(IReadOnlyList<LiveWriteRecord> writes,
        Action requireSameCampaign, Func<long, int, byte[]> read, Action<long> verifyIdentity)
    {
        requireSameCampaign();
        foreach (long address in writes.SelectMany(entry => entry.IdentityAddresses ?? [entry.Address]).Distinct())
        {
            requireSameCampaign();
            verifyIdentity(address);
        }
        VerifyCityShuffleWriteBytes(writes, true, requireSameCampaign, read);
    }

    private Action<long> CityShuffleIdentityGuard(CityShuffleSource source)
    {
        var people = CityShufflePeopleByField(source);
        var cities = source.Cities.ToDictionary(city => city.Address);
        return address =>
        {
            if (people.TryGetValue(address, out var person))
                CheckCityShufflePersonIdentity(person);
            long cityBase = address >= _cities + CityStride
                ? _cities + (address - _cities) / CityStride * CityStride : 0;
            if (cities.TryGetValue(cityBase, out var city) &&
                (ReadUInt16(city.Address + 0x4E) != city.City.Id || Read(city.Address + 0x69, 1)[0] != 0))
                throw new IOException("城市记录已变化，无法安全处理预览。");
        };
    }

    internal static void RestoreCityShuffleWrites(IReadOnlyList<LiveWriteRecord> writes, Action requireSameCampaign,
        Func<long, int, byte[]> read, Action<long, byte[]> write, Action<long>? verifyIdentity = null)
    {
        requireSameCampaign();
        var edits = new List<LiveOfficerWrite>();
        for (int index = writes.Count - 1; index >= 0; --index)
        {
            if ((index & 127) == 0)
                requireSameCampaign();
            var edit = writes[index];
            VerifyIdentity(edit);
            var current = read(edit.Address, edit.After.Length);
            if (current.AsSpan().SequenceEqual(edit.Before))
                continue;
            if (!current.AsSpan().SequenceEqual(edit.After))
                throw new IOException("预览期间战局数据已变化，无法安全回退。请重新读档。");
            edits.Add(new(index, edit.After, edit.Before));
        }
        ApplyLiveWrites(edits, requireSameCampaign,
            edit =>
            {
                var entry = writes[edit.Offset];
                VerifyIdentity(entry);
                return read(entry.Address, edit.Before.Length);
            },
            (edit, bytes) => write(writes[edit.Offset].Address, bytes));

        void VerifyIdentity(LiveWriteRecord entry)
        {
            if (verifyIdentity is not null)
                foreach (long address in entry.IdentityAddresses ?? [entry.Address])
                    verifyIdentity(address);
        }
    }

    private CityShuffleOriginalView? _cityShuffleOriginalView;

    private sealed record CityShuffleWritePlan(IReadOnlyList<LiveWriteRecord> Writes,
        IReadOnlyDictionary<long, CityShufflePerson> People, IReadOnlyDictionary<int, int> NewCorps,
        IReadOnlyList<CityShuffleCity> Affected, Action CheckMap);

    private CityShuffleWritePlan PlanCityShufflePreview(CityShuffleSource source, CityShufflePreview preview)
    {
        var current = LoadCityShuffleSource();
        if (current.Battle != source.Battle || current.Turn != source.Turn || current.Scene != source.Scene ||
            !current.Cities.SequenceEqual(source.Cities) ||
            !current.Factions.SequenceEqual(source.Factions) ||
            current.ForceSites.Count != source.ForceSites.Count ||
            current.ForceSites.Zip(source.ForceSites).Any(pair => !SameForceSite(pair.First, pair.Second)) ||
            !current.Wanderers.SequenceEqual(source.Wanderers) ||
            !current.MapCells.AsSpan().SequenceEqual(source.MapCells) ||
            !current.Assigned.SetEquals(source.Assigned) || !current.Units.SequenceEqual(source.Units) ||
            !current.CorpsTargets.SequenceEqual(source.CorpsTargets) ||
            !current.GateResidents.SequenceEqual(source.GateResidents) ||
            !current.Prisoners.SequenceEqual(source.Prisoners) ||
            !(current.Land?.Gates ?? []).SequenceEqual(source.Land?.Gates ?? []))
            throw new IOException("战局、城市归属或在野名单已变化，请重新读取。");
        var factionMoves = CityShuffleDraft.PlanFactionMoves(preview, source.FactionDraftRows(),
            current.EmptyCityIds, current.CityGraph);
        if (factionMoves.Length != 0)
        {
            if (current.FactionBlockReason is { } block)
                throw new CityShufflePreflightException(block);
            if (source.CityGraph?.SameAs(current.CityGraph) != true)
                throw new CityShufflePreflightException("城市邻接与预览时不同，请关闭后重新读取。");
        }
        var cities = source.Cities.ToDictionary(city => city.City.Id);
        var wanderers = source.Wanderers.ToDictionary(person => (int)person.Officer.Id);
        var moves = CityShuffleDraft.PlanWandererMoves(preview,
            source.Wanderers.Select(person => new CityShuffleWanderer(person.Officer.Id, person.Officer.CityId)).ToArray(),
            cities.Keys, factionMovesValidated: true);
        var changes = moves.Select(move =>
            (Person: wanderers[move.Id], From: cities[move.OriginalCityId], To: cities[move.TargetCityId])).ToArray();
        var writes = new List<LiveWriteRecord>();
        var guardedPeople = changes.Select(change => change.Person)
            .Concat(source.ForceSites.Where(site => factionMoves.Any(move => move.OriginalCityId == site.City.City.Id))
                .SelectMany(site => site.Residents)).Concat(source.GateResidents).ToArray();
        var peopleByAddress = guardedPeople.SelectMany(person => new[] {
            (Address: person.Address + LiveOfficerHomeOffset, Person: person),
            (Address: person.Address + LiveOfficerPositionOffset, Person: person),
            (Address: person.Address + PersonStatusOffset, Person: person)
        }).ToDictionary(entry => entry.Address, entry => entry.Person);
        foreach (var change in changes)
        {
            var person = change.Person;
            ushort target = checked((ushort)change.To.City.Id);
            int targetArea = 0;
            if (person.Position >= 0x232)
            {
                var land = source.Land ?? throw new CityShufflePreflightException("无法确认未发现武将的目标地区。");
                var area = land.Regions.FirstOrDefault(region => region.CityId == target &&
                    region.Center == land.Anchors.GetValueOrDefault(target, -1))
                    ?? throw new CityShufflePreflightException($"{change.To.City.Name}的中心地区无法核对。");
                targetArea = area.Id;
            }
            Queue(person.Address + LiveOfficerHomeOffset, UnaffiliatedLocationBytes(person.Home, (ushort)person.Position),
                PlanCityShuffleUnaffiliatedDestination(person.Home, (ushort)person.Position, target, targetArea));
        }
        Action checkMap = PlanCityShuffleForceMoves(source, factionMoves, Queue);

        void Queue(long address, byte[] before, byte[] after)
        {
            writes.Add(new(address, before, after));
        }

        var newCorpsByCity = factionMoves.ToDictionary(move => move.TargetCityId,
            move => cities[move.OriginalCityId].City.CorpsId);
        foreach (var move in factionMoves)
            newCorpsByCity.TryAdd(move.OriginalCityId, 0);
        var affected = changes.SelectMany(change => new[] { change.From, change.To })
            .Concat(newCorpsByCity.Keys.Select(id => cities[id])).Distinct().ToArray();
        return new(writes, peopleByAddress, newCorpsByCity, affected, checkMap);
    }

    private void CheckCityShufflePersonIdentity(CityShufflePerson person)
    {
        byte[] record = Read(person.Address, PersonStride);
        if (LiveOfficerAddress(person.Officer.Id) != person.Address ||
            (record[PersonStatusOffset] != person.Officer.Status &&
             !(person.Officer.CityId is >= 52 and <= 61 && person.Officer.Status == 3 && record[PersonStatusOffset] == 4)) ||
            LiveForceForCorps(record[LiveOfficerCorpsOffset]) != person.Officer.ForceId)
            throw new IOException("武将资料已变化，请重新读取。");
    }

    private static Dictionary<long, CityShufflePerson> CityShufflePeopleByField(CityShuffleSource source) =>
        source.Wanderers.Concat(source.ForceSites.SelectMany(site => site.Residents)).Concat(source.GateResidents)
            .DistinctBy(person => person.Address).SelectMany(person => new[]
            {
                (Address: person.Address + LiveOfficerHomeOffset, Person: person),
                (Address: person.Address + LiveOfficerHomeOffset + 1, Person: person),
                (Address: person.Address + LiveOfficerPositionOffset, Person: person),
                (Address: person.Address + LiveOfficerPositionOffset + 1, Person: person),
                (Address: person.Address + PersonStatusOffset, Person: person)
            }).ToDictionary(entry => entry.Address, entry => entry.Person);

    private void CheckCityShuffleTableRoots(CityShuffleSource source)
    {
        if (TryUInt64(_root + 0xDAA8) != _cities || TryUInt64(_root + 0xDE40) != _corps ||
            source.Land is { } land && (TryUInt64(_root + 0xDFE0) != land.Map ||
                TryUInt64(_root + LiveAreaTable) != land.Areas ||
                TryUInt64(_root + LiveBuildingTable) != land.BuildingRoot))
            throw new IOException("地图、城市或军团记录已变化，无法安全处理预览。");
    }

    private IReadOnlyList<LiveWriteRecord> ApplyCityShufflePreview(CityShuffleSource source, CityShufflePreview preview,
        Action requireNativeAction, Action requireSameCampaign, Action startingWrite, Action? rollbackCompleted)
    {
        requireNativeAction();
        var plan = PlanCityShufflePreview(source, preview);
        if (plan.Writes.Count == 0)
            return [];
        var edits = plan.Writes.Select((write, index) => new LiveOfficerWrite(index, write.Before, write.After)).ToArray();

        long Address(LiveOfficerWrite change)
        {
            long address = plan.Writes[change.Offset].Address;
            if (plan.People.TryGetValue(address, out var person))
                CheckCityShufflePersonIdentity(person);
            return address;
        }

        int checkedWrites = 0;
        void Check()
        {
            requireNativeAction();
            if ((checkedWrites++ & 127) == 0)
                CheckAllIdentities();
        }
        void CheckAllIdentities()
        {
            CheckCityShuffleSource(source.Battle, source.Turn, source.Scene);
            if (TryUInt64(_root + 0xDAA8) != _cities || TryUInt64(_root + 0xDE40) != _corps ||
                plan.Affected.Any(city => !CityMatches(city)))
                throw new IOException("目标城市或归属已变化，请重新读取。");
            plan.CheckMap();
        }
        bool CityMatches(CityShuffleCity city)
        {
            int corps = Read(city.Address + 0x30, 1)[0];
            return ReadUInt16(city.Address + 0x4E) == city.City.Id &&
                Read(city.Address + 0x69, 1)[0] == 0 && LiveForceForCorps(city.City.CorpsId) == city.City.ForceId &&
                (corps == city.City.CorpsId || plan.NewCorps.TryGetValue(city.City.Id, out int expected) && corps == expected);
        }
        ApplyLiveWrites(edits, Check, edit => Read(Address(edit), edit.Before.Length),
            (edit, bytes) =>
            {
                long address = Address(edit);
                startingWrite();
                WriteLiveField(address, bytes);
            }, () =>
            {
                CheckAllIdentities();
                if (edits.Any(edit => !Read(Address(edit), edit.After.Length).AsSpan().SequenceEqual(edit.After)))
                    throw new IOException("换国写入结果与最新预览不符。");
            }, () =>
            {
                requireSameCampaign();
                CheckLiveBattle(source.Battle);
                if (TryUInt64(_root + 0xDAA8) != _cities || TryUInt64(_root + 0xDE40) != _corps)
                    throw new IOException("城市或军团记录已变化，无法安全回退。");
                plan.CheckMap();
            }, rollbackCompleted);
        return plan.Writes;
    }

    private void CheckCityShuffleSource(LiveBattle battle, ushort turn, CityShuffleScene scene)
    {
        CheckLiveBattle(battle);
        if (ReadUInt16(battle.Calendar + CalendarYearOffset + 2) != turn || ReadCityShuffleScene() != scene)
            throw new IOException("战局已过旬或地图界面发生变化，请重新读取随机换城名单。");
    }

    private CityShuffleScene ReadCityShuffleScene()
    {
        // The same stack head is used by the active-state predicate at 0x509340.
        long manager = _moduleBase + 0x19E6320;
        long depth = TryUInt64(manager + 0x10);
        long stack = TryUInt64(manager + 0x20);
        if (depth is < 2 or > 128 || stack < 0x10000)
            throw InactiveCityShuffleMap();
        long strategy = TryUInt64(stack + (depth - 1) * sizeof(long));
        if (strategy < 0x10000 || TryUInt64(strategy) != _moduleBase + 0x12CC478 ||
            Dword(strategy + 0x470) != 2 || Dword(strategy + 0x6E8) != 0)
            throw InactiveCityShuffleMap();

        long game = 0;
        for (int index = checked((int)depth) - 2; index >= 0; index--)
        {
            long entry = TryUInt64(stack + index * sizeof(long));
            if (entry < 0x10000 || TryUInt64(entry) != _moduleBase + 0x12CC988)
                continue;
            game = entry;
            break;
        }
        if (game == 0 || Dword(game + 0x47C) != 0)
            throw InactiveCityShuffleMap();

        long layout = TryUInt64(game + 0x480);
        if (layout < 0x10000 || TryUInt64(layout) != _moduleBase + 0x12CC130 ||
            Dword(layout + 0x1B0) == 1 || (Dword(layout + 0x40) & 3) != 3)
            throw InactiveCityShuffleMap();
        long hud = TryUInt64(layout + 0x170);
        if (hud < 0x10000 || TryUInt64(hud) != _moduleBase + 0x13568E0 ||
            TryUInt64(hud + 8) != layout || (Dword(hud + 0x40) & 3) != 3 ||
            TryUInt64(manager + 0x10) != depth || TryUInt64(manager + 0x20) != stack ||
            TryUInt64(stack + (depth - 1) * sizeof(long)) != strategy)
            throw InactiveCityShuffleMap();
        return new(strategy, game, layout, hud);

        uint Dword(long address) => BinaryPrimitives.ReadUInt32LittleEndian(Read(address, sizeof(uint)));
    }

    private static IOException InactiveCityShuffleMap() =>
        new("当前未处于可操作的玩家策略地图，请关闭其他界面并等到可下达命令时重试。");

    internal static bool TryCityShuffleUnaffiliatedLocation(int status, int corps, bool busy,
        ushort home, ushort position, IReadOnlySet<int> cities, IReadOnlyDictionary<int, int> areaCities, out int city)
    {
        city = 0;
        if (status is not (5 or 8) || corps != 0 || busy)
            return false;

        int actual = position is >= 0x232 and <= 0x425 && status == 8
            ? areaCities.GetValueOrDefault(position - 0x231)
            : position;
        if (!cities.Contains(actual) || (home != actual && !(status == 8 && home == 0)))
            return false;
        city = actual;
        return true;
    }

    internal static byte[] PlanCityShuffleUnaffiliatedDestination(ushort home, ushort position, ushort targetCity, int targetArea)
    {
        if (targetCity is 0 or > 46 || (position >= 0x232 && targetArea is < 1 or > 500))
            throw new CityShufflePreflightException("未发现武将的目标城市或地区无法核对。");
        var targetPosition = position >= 0x232 ? checked((ushort)(0x231 + targetArea)) : targetCity;
        return UnaffiliatedLocationBytes(home == 0 ? (ushort)0 : targetCity, targetPosition);
    }

    private static byte[] UnaffiliatedLocationBytes(ushort home, ushort position)
    {
        var fields = new byte[sizeof(ushort) * 2];
        BinaryPrimitives.WriteUInt16LittleEndian(fields, home);
        BinaryPrimitives.WriteUInt16LittleEndian(fields.AsSpan(sizeof(ushort)), position);
        return fields;
    }
}
