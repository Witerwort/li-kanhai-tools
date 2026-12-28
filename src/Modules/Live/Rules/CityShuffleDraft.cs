using System.IO;

namespace LiKanhaiTools;

internal sealed class CityShufflePreflightException(string message) : IOException(message);

internal sealed record CityShuffleFaction(int Id, IReadOnlyList<int> CityIds);
internal sealed record CityShuffleWanderer(int Id, int CityId);
internal sealed record CityShuffleWandererMove(int Id, int OriginalCityId, int TargetCityId);
internal sealed record CityShuffleFactionMove(int Id, int OriginalCityId, int TargetCityId);
internal sealed record CityShuffleFactionRow(
    int Id, IReadOnlyList<int> OriginalCityIds, IReadOnlyList<int> TargetCityIds, bool IsLocked);
internal sealed record CityShuffleWandererRow(int Id, int OriginalCityId, int TargetCityId, bool IsLocked);
internal sealed record CityShufflePreview(
    IReadOnlyList<CityShuffleFactionRow> Factions, IReadOnlyList<CityShuffleWandererRow> Wanderers);

/// <summary>Maintains a single-use preview from a caller-validated snapshot.</summary>
internal sealed partial class CityShuffleDraft
{
    private readonly object _gate = new();
    private readonly int[] _destinationCityIds;
    private readonly int[] _emptyCityIds;
    private readonly CityShuffleCityGraph? _cityGraph;
    private CityShuffleFactionRow[] _factions;
    private CityShuffleWandererRow[] _wanderers;
    private bool _closed;
    private bool _cancelled;

    internal CityShuffleDraft(IEnumerable<CityShuffleFaction> factions,
        IEnumerable<CityShuffleWanderer> wanderers, IEnumerable<int> destinationCityIds,
        IReadOnlyList<int>? emptyCityIds = null, CityShuffleCityGraph? cityGraph = null)
    {
        _destinationCityIds = destinationCityIds.Distinct().Order().ToArray();
        var validCities = _destinationCityIds.ToHashSet();
        _emptyCityIds = emptyCityIds?.Distinct().Order().ToArray() ?? [];
        _cityGraph = cityGraph;
        _factions = factions.Select(faction =>
        {
            var cities = Array.AsReadOnly(faction.CityIds.ToArray());
            return new CityShuffleFactionRow(faction.Id, cities, cities, false);
        }).OrderBy(row => row.Id).ToArray();
        _wanderers = wanderers.Select(officer =>
            new CityShuffleWandererRow(officer.Id, officer.CityId, officer.CityId, false))
            .OrderBy(row => row.Id).ToArray();

        var ownedCities = _factions.SelectMany(row => row.OriginalCityIds).ToArray();
        if (_destinationCityIds.Any(id => id <= 0) ||
            _factions.Any(row => row.Id <= 0) ||
            _wanderers.Any(row => row.Id <= 0 || row.OriginalCityId <= 0) ||
            _factions.Select(row => row.Id).Distinct().Count() != _factions.Length ||
            _wanderers.Select(row => row.Id).Distinct().Count() != _wanderers.Length ||
            ownedCities.Distinct().Count() != ownedCities.Length ||
            _emptyCityIds.Any(id => !validCities.Contains(id) || ownedCities.Contains(id)) ||
            ownedCities.Any(city => !validCities.Contains(city)))
            throw new InvalidDataException("随机换城名单中有无效或重复编号，请重新读取。");
    }

    internal void SetFactionLocked(int id, bool locked)
    {
        lock (_gate)
        {
            RequireOpen();
            int index = Array.FindIndex(_factions, row => row.Id == id);
            if (index < 0)
                throw new InvalidDataException("随机换城名单中没有该势力，请重新读取。");
            _factions[index] = _factions[index] with { IsLocked = locked };
        }
    }

    internal void SetWandererLocked(int id, bool locked)
    {
        lock (_gate)
        {
            RequireOpen();
            int index = Array.FindIndex(_wanderers, row => row.Id == id);
            if (index < 0)
                throw new InvalidDataException("随机换城名单中没有该在野武将，请重新读取。");
            _wanderers[index] = _wanderers[index] with { IsLocked = locked };
        }
    }

    internal void DrawFactions(Random random, bool includeEmpty = false, bool avoidOriginal = true)
    {
        lock (_gate)
        {
            RequireOpen();
            _factions = RollFactions(random, includeEmpty, avoidOriginal);
        }
    }

    internal void DrawWanderers(Random random)
    {
        lock (_gate)
        {
            RequireOpen();
            _wanderers = RollWanderers(random);
        }
    }

    internal void DrawAll(Random random, bool includeEmpty = false, bool avoidOriginal = true)
    {
        lock (_gate)
        {
            RequireOpen();
            var factions = RollFactions(random, includeEmpty, avoidOriginal);
            var wanderers = RollWanderers(random);
            _factions = factions;
            _wanderers = wanderers;
        }
    }

    internal CityShufflePreview Snapshot()
    {
        lock (_gate)
            return CopyPreview();
    }

    internal void RestoreRejectedDraw(CityShufflePreview preview)
    {
        lock (_gate)
        {
            RequireOpen();
            _factions = preview.Factions.ToArray();
            _wanderers = preview.Wanderers.ToArray();
        }
    }

    internal void Cancel()
    {
        lock (_gate)
            _closed = _cancelled = true;
    }

    internal void Confirm(Action<CityShufflePreview> apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        CityShufflePreview preview;
        lock (_gate)
        {
            RequireOpen();
            preview = CopyPreview();
            _closed = true;
        }
        try { apply(preview); }
        catch (CityShufflePreflightException)
        {
            lock (_gate)
                if (!_cancelled)
                    _closed = false; // No world writes occurred before a preflight refusal.
            throw;
        }
    }

    private void RequireOpen()
    {
        if (_closed)
            throw new InvalidOperationException("本次随机换城预览已关闭，请重新打开。");
    }

    private CityShufflePreview CopyPreview() =>
        new(Array.AsReadOnly((CityShuffleFactionRow[])_factions.Clone()),
            Array.AsReadOnly((CityShuffleWandererRow[])_wanderers.Clone()));

    internal static CityShuffleWandererMove[] PlanWandererMoves(CityShufflePreview preview,
        IReadOnlyList<CityShuffleWanderer> original, IReadOnlyCollection<int> destinations,
        bool factionMovesValidated = false)
    {
        if (!factionMovesValidated && preview.Factions.Any(row => !row.OriginalCityIds.SequenceEqual(row.TargetCityIds)))
            throw new NotSupportedException("当前无法确认势力换城的原生提交和地图刷新，本次预览尚未写入。");
        if (!preview.Wanderers.Select(row => (row.Id, row.OriginalCityId)).SequenceEqual(
                original.Select(person => (person.Id, person.CityId))))
            throw new InvalidDataException("在野预览与当前名单不符，请重新读取。");
        var destinationIds = destinations.ToHashSet();
        if (preview.Wanderers.Any(row => row.TargetCityId != row.OriginalCityId &&
                                       !destinationIds.Contains(row.TargetCityId)))
            throw new InvalidDataException("在野预览包含无效目标城市，请重新读取。");

        return preview.Wanderers.Where(row => row.TargetCityId != row.OriginalCityId)
            .Select(row => new CityShuffleWandererMove(row.Id, row.OriginalCityId, row.TargetCityId)).ToArray();
    }

    internal static CityShuffleFactionMove[] PlanSingleCityFactionMoves(CityShufflePreview preview,
        IReadOnlyList<CityShuffleFaction> original)
    {
        if (preview.Factions.Count != original.Count ||
            preview.Factions.Zip(original).Any(pair => pair.First.Id != pair.Second.Id ||
                pair.Second.CityIds.Count != 1 || pair.First.TargetCityIds.Count != 1 ||
                !pair.First.OriginalCityIds.SequenceEqual(pair.Second.CityIds)) ||
            !preview.Factions.SelectMany(row => row.TargetCityIds).Order().SequenceEqual(
                original.SelectMany(row => row.CityIds).Order()))
            throw new InvalidDataException("势力预览与可互换的单城名单不符，请重新读取。");
        return preview.Factions.Where(row => row.OriginalCityIds[0] != row.TargetCityIds[0])
            .Select(row => new CityShuffleFactionMove(row.Id, row.OriginalCityIds[0], row.TargetCityIds[0])).ToArray();
    }

    internal static CityShuffleFactionMove[] PlanFactionMoves(CityShufflePreview preview,
        IReadOnlyList<CityShuffleFaction> original, IReadOnlyList<int> allowedEmptyCityIds,
        CityShuffleCityGraph? cityGraph = null)
    {
        var originalById = original.ToDictionary(row => row.Id);
        var occupied = original.SelectMany(row => row.CityIds).ToArray();
        var targets = preview.Factions.SelectMany(row => row.TargetCityIds).ToArray();
        var empties = allowedEmptyCityIds.ToHashSet();
        if (preview.Factions.Count != original.Count ||
            preview.Factions.Select(row => row.Id).Distinct().Count() != original.Count ||
            occupied.Distinct().Count() != occupied.Length || occupied.Any(empties.Contains) ||
            targets.Distinct().Count() != targets.Length ||
            targets.Any(id => id <= 0 || !occupied.Contains(id) && !empties.Contains(id)) ||
            preview.Factions.Any(row => !originalById.TryGetValue(row.Id, out var origin) ||
                !row.OriginalCityIds.SequenceEqual(origin.CityIds) ||
                row.TargetCityIds.Count != origin.CityIds.Count))
            throw new InvalidDataException("势力预览的城市或数量与战局快照不符，请重新读取。");

        var moves = preview.Factions.SelectMany(row => row.OriginalCityIds.Except(row.TargetCityIds).Order()
            .Zip(row.TargetCityIds.Except(row.OriginalCityIds).Order(),
                (from, to) => new CityShuffleFactionMove(row.Id, from, to))).ToArray();
        if (moves.Length != 0)
            ValidateFactionConnectivity(preview, cityGraph);
        return moves;
    }

    internal static void ValidateFactionConnectivity(CityShufflePreview preview, CityShuffleCityGraph? cityGraph)
    {
        if (cityGraph is null)
            return;
        foreach (var row in preview.Factions)
            if (!cityGraph.IsConnected(row.TargetCityIds))
                throw new CityShufflePreflightException(row.IsLocked
                    ? $"势力 {row.Id} 锁定的城市不相连，请先解锁该势力后重抽。"
                    : $"势力 {row.Id} 的目标城市不相连，请重新抽取势力。");
    }

    private CityShuffleFactionRow[] RollFactions(Random random, bool includeEmpty, bool avoidOriginal)
    {
        if (_cityGraph is not null)
            return RollConnectedFactions(random, includeEmpty, avoidOriginal, _cityGraph);
        var originalOwners = _factions.SelectMany(row => row.OriginalCityIds.Select(city => (city, row.Id)))
            .ToDictionary(pair => pair.city, pair => pair.Id);
        var reserved = _factions.Where(row => row.IsLocked).SelectMany(row => row.TargetCityIds).ToHashSet();
        var candidates = originalOwners.Keys.Concat(includeEmpty ? _emptyCityIds : [])
            .Where(city => !reserved.Contains(city)).ToArray();
        var slots = _factions.Where(row => !row.IsLocked)
            .SelectMany(row => Enumerable.Repeat(row.Id, row.OriginalCityIds.Count)).ToArray();
        if (slots.Length == 0)
            return (CityShuffleFactionRow[])_factions.Clone();

        random.Shuffle(candidates);
        random.Shuffle(slots);
        var assignment = avoidOriginal ? AssignCitySlots(slots, candidates, originalOwners) :
            Enumerable.Range(0, slots.Length).ToArray();
        var byForce = slots.Select((force, index) => (force, city: candidates[assignment[index]]))
            .ToLookup(pair => pair.force, pair => pair.city);
        return _factions.Select(row => row.IsLocked ? row :
            row with { TargetCityIds = Array.AsReadOnly(byForce[row.Id].Order().ToArray()) }).ToArray();
    }

    // Rectangular minimum-cost assignment. An original owner keeping its city is the only
    // nonzero cost. Random input order breaks ties without accepting a worse assignment.
    private static int[] AssignCitySlots(int[] slots, int[] cities, IReadOnlyDictionary<int, int> originalOwners) =>
        AssignMinimumCost(slots.Length, cities.Length,
            (row, city) => slots[row] == originalOwners.GetValueOrDefault(cities[city]) ? 1 : 0);

    private static int[] AssignMinimumCost(int rows, int columns, Func<int, int, int> costAt)
    {
        if (rows > columns)
            throw new InvalidDataException("锁定后可用城市不足，无法保留各势力城数。");
        var rowBias = new int[rows + 1];
        var cityBias = new int[columns + 1];
        var rowAtCity = new int[columns + 1];
        var predecessor = new int[columns + 1];

        for (int row = 1; row <= rows; row++)
        {
            rowAtCity[0] = row;
            var minimum = Enumerable.Repeat(int.MaxValue, columns + 1).ToArray();
            var visited = new bool[columns + 1];
            int column = 0;
            do
            {
                visited[column] = true;
                int assignedRow = rowAtCity[column];
                int nextColumn = 0;
                int distance = int.MaxValue;
                for (int candidate = 1; candidate <= columns; candidate++)
                {
                    if (visited[candidate])
                        continue;
                    int cost = costAt(assignedRow - 1, candidate - 1);
                    int reduced = cost - rowBias[assignedRow] - cityBias[candidate];
                    if (reduced < minimum[candidate])
                    {
                        minimum[candidate] = reduced;
                        predecessor[candidate] = column;
                    }
                    if (minimum[candidate] < distance)
                    {
                        distance = minimum[candidate];
                        nextColumn = candidate;
                    }
                }

                for (int candidate = 0; candidate <= columns; candidate++)
                {
                    if (visited[candidate])
                    {
                        rowBias[rowAtCity[candidate]] += distance;
                        cityBias[candidate] -= distance;
                    }
                    else
                        minimum[candidate] -= distance;
                }
                column = nextColumn;
            } while (rowAtCity[column] != 0);

            do
            {
                int previous = predecessor[column];
                rowAtCity[column] = rowAtCity[previous];
                column = previous;
            } while (column != 0);
        }

        var assignment = new int[rows];
        for (int city = 1; city < rowAtCity.Length; city++)
            if (rowAtCity[city] != 0)
                assignment[rowAtCity[city] - 1] = city - 1;
        return assignment;
    }

    private CityShuffleWandererRow[] RollWanderers(Random random)
    {
        if (_destinationCityIds.Length == 0 && _wanderers.Any(row => !row.IsLocked))
            throw new InvalidDataException("没有可供在野武将前往的普通城市。");

        return _wanderers.Select(row => row.IsLocked ? row :
            row with { TargetCityId = _destinationCityIds[random.Next(_destinationCityIds.Length)] }).ToArray();
    }
}
