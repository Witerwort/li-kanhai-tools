using System.Numerics;

namespace LiKanhaiTools;

internal sealed class CityShuffleCityGraph
{
    private readonly ulong[] _neighbors = new ulong[64];
    private readonly ulong _cities;

    internal CityShuffleCityGraph(IEnumerable<int> cityIds, IEnumerable<(int First, int Second)> edges)
    {
        _cities = Mask(cityIds);
        foreach (var (first, second) in edges)
        {
            if (first == second || (Mask([first, second]) & ~_cities) != 0)
                throw new InvalidDataException("城市邻接含未知城市或自连。");
            _neighbors[first] |= Bit(second);
            _neighbors[second] |= Bit(first);
        }
    }

    internal bool IsConnected(IEnumerable<int> cities) => IsConnected(Mask(cities));

    internal bool IsConnected(ulong cities)
    {
        if ((cities & ~_cities) != 0)
            return false;
        if (cities == 0)
            return true;
        return Component(cities, cities & (0UL - cities)) == cities;
    }

    internal ulong Component(ulong cities, ulong start)
    {
        ulong seen = 0;
        ulong frontier = start;
        while (frontier != 0)
        {
            seen |= frontier;
            frontier = Neighbors(frontier) & cities & ~seen;
        }
        return seen;
    }

    internal bool SameAs(CityShuffleCityGraph? other) =>
        other is not null && _cities == other._cities && _neighbors.AsSpan().SequenceEqual(other._neighbors);

    internal ulong Neighbors(ulong cities)
    {
        ulong adjacent = 0;
        while (cities != 0)
        {
            int city = BitOperations.TrailingZeroCount(cities);
            adjacent |= _neighbors[city];
            cities &= cities - 1;
        }
        return adjacent;
    }

    internal static ulong Bit(int city) => city is > 0 and < 64 ? 1UL << city :
        throw new InvalidDataException("城市编号超出邻接表范围。");

    internal static ulong Mask(IEnumerable<int> cities)
    {
        ulong mask = 0;
        foreach (int city in cities)
            mask |= Bit(city);
        return mask;
    }

    internal static IEnumerable<int> Cities(ulong mask)
    {
        while (mask != 0)
        {
            yield return BitOperations.TrailingZeroCount(mask);
            mask &= mask - 1;
        }
    }
}

internal sealed partial class CityShuffleDraft
{
    private CityShuffleFactionRow[] RollConnectedFactions(Random random, bool includeEmpty, bool avoidOriginal,
        CityShuffleCityGraph graph)
    {
        foreach (var row in _factions)
            if (row.IsLocked && !graph.IsConnected(row.TargetCityIds))
                throw new CityShufflePreflightException($"势力 {row.Id} 锁定的城市不相连，请先解锁该势力后重抽。");

        var open = _factions.Where(row => !row.IsLocked && row.OriginalCityIds.Count > 0).ToArray();
        if (open.Length == 0)
            return (CityShuffleFactionRow[])_factions.Clone();

        ulong reserved = CityShuffleCityGraph.Mask(_factions.Where(row => row.IsLocked)
            .SelectMany(row => row.TargetCityIds));
        ulong pool = CityShuffleCityGraph.Mask(_factions.SelectMany(row => row.OriginalCityIds)
            .Concat(includeEmpty ? _emptyCityIds : [])) & ~reserved;
        var groups = open.GroupBy(row => row.OriginalCityIds.Count).ToDictionary(group => group.Key, group => group.ToArray());
        int seats = open.Sum(row => row.OriginalCityIds.Count);
        if (seats > BitOperations.PopCount(pool))
            throw new CityShufflePreflightException("锁定后可用城市不足，无法保持原有城数。");

        Dictionary<int, ulong>? best = null;
        int bestCost = int.MaxValue;
        bool searchedBest = false;
        bool Evaluate(IReadOnlyList<ulong> clusters, bool fromSearch)
        {
            var result = new Dictionary<int, ulong>(open.Length);
            int score = 0;
            ulong occupied = 0;
            foreach (ulong cluster in clusters)
                occupied |= cluster;
            foreach (var (size, rows) in groups)
            {
                ulong[] choices = size == 1
                    ? CityShuffleCityGraph.Cities(pool & ~occupied).Select(CityShuffleCityGraph.Bit).ToArray()
                    : clusters.Where(mask => BitOperations.PopCount(mask) == size).ToArray();
                random.Shuffle(choices);
                ulong[] original = rows.Select(row => CityShuffleCityGraph.Mask(row.OriginalCityIds)).ToArray();
                int Cost(int row, int choice) => BitOperations.PopCount(original[row] & choices[choice]);
                int[] assignment = avoidOriginal ? AssignMinimumCost(rows.Length, choices.Length, Cost) :
                    Enumerable.Range(0, rows.Length).ToArray();
                for (int i = 0; i < rows.Length; i++)
                {
                    result.Add(rows[i].Id, choices[assignment[i]]);
                    score += avoidOriginal ? Cost(i, assignment[i]) : 0;
                }
            }
            if (score < bestCost || (score == bestCost && fromSearch && !searchedBest))
            {
                best = result;
                bestCost = score;
                searchedBest = fromSearch;
            }
            return fromSearch && score == 0;
        }

        // A still-eligible connected preview remains a valid incumbent while searching new shapes.
        var prior = open.Where(row => row.OriginalCityIds.Count > 1)
            .Select(row => CityShuffleCityGraph.Mask(row.TargetCityIds)).ToArray();
        if (prior.All(mask => (mask & ~pool) == 0 && graph.IsConnected(mask)))
            Evaluate(prior, fromSearch: false);

        var solver = new ConnectedPartition(graph, pool, groups.Where(group => group.Key > 1)
            .ToDictionary(group => group.Key, group => group.Value.Length), random);
        solver.Find(clusters => Evaluate(clusters, fromSearch: true));
        if (best is null)
            throw new CityShufflePreflightException(solver.LimitReached
                ? "暂未在计算限额内找到连片方案。可解锁势力或允许空城后重抽。"
                : "当前锁定和空城条件下无法使各势力城市相连。可解锁势力或允许空城后重抽。");
        return _factions.Select(row => best.TryGetValue(row.Id, out var mask)
            ? row with { TargetCityIds = Array.AsReadOnly(CityShuffleCityGraph.Cities(mask).ToArray()) }
            : row).ToArray();
    }

    private sealed class ConnectedPartition(CityShuffleCityGraph graph, ulong pool,
        Dictionary<int, int> quota, Random random)
    {
        private const int WorkLimit = 1_500_000;
        private const int LayoutLimit = 24;
        private const int GrowthAttempts = 32;
        private readonly List<(ulong Cities, int Size)>[] _atCity =
            Enumerable.Range(0, 64).Select(_ => new List<(ulong, int)>()).ToArray();
        private readonly List<ulong> _chosen = [];
        private int _work;
        private int _layouts;
        private int _largeRemainder;
        internal bool LimitReached => _work >= WorkLimit;

        internal void Find(Func<IReadOnlyList<ulong>, bool> accept)
        {
            int multiSeats = quota.Sum(group => group.Key * group.Value);
            if (multiSeats == 0)
            {
                accept(_chosen);
                return;
            }

            // Multiple large groups make exhaustive shape enumeration uneconomical.
            // Try mixed-size connected partitions first, preserving the unassigned
            // remainder of each component during each growth step.
            if (quota.Where(group => group.Key > 5).Sum(group => group.Value) > 1 &&
                (FindGrownLayouts(accept) || LimitReached))
                return;

            int largest = quota.Keys.Max();
            // A single large faction can be grown in the remaining component. This
            // avoids enumerating all of its shapes before placing smaller factions.
            if (largest > 5 && quota[largest] == 1)
            {
                _largeRemainder = largest;
                quota.Remove(largest);
                largest = quota.Keys.DefaultIfEmpty().Max();
            }
            // Grow each connected set by one neighboring city. Deduplication makes sets
            // independent from the order in which their cities were reached.
            var layer = CityShuffleCityGraph.Cities(pool).Select(CityShuffleCityGraph.Bit).ToHashSet();
            for (int size = 2; size <= largest; size++)
            {
                var next = new HashSet<ulong>();
                foreach (ulong part in layer)
                    foreach (int neighbor in CityShuffleCityGraph.Cities(graph.Neighbors(part) & pool & ~part))
                    {
                        if (!Spend())
                            return;
                        next.Add(part | CityShuffleCityGraph.Bit(neighbor));
                    }
                if (next.Count == 0)
                    return;
                layer = next;
                if (!quota.ContainsKey(size))
                    continue;
                ulong[] order = layer.ToArray();
                random.Shuffle(order);
                foreach (ulong mask in order)
                    foreach (int city in CityShuffleCityGraph.Cities(mask))
                    {
                        if (!Spend())
                            return;
                        _atCity[city].Add((mask, size));
                    }
            }
            int placedSeats = multiSeats - _largeRemainder;
            Search(pool, placedSeats, BitOperations.PopCount(pool) - placedSeats, accept);
        }

        private bool Spend() => ++_work < WorkLimit;

        private bool FindGrownLayouts(Func<IReadOnlyList<ulong>, bool> accept)
        {
            int[] sizes = quota.SelectMany(group => Enumerable.Repeat(group.Key, group.Value)).ToArray();
            for (int attempt = 0; attempt < GrowthAttempts && !LimitReached; attempt++)
            {
                random.Shuffle(sizes);
                ulong free = pool;
                var layout = new List<ulong>(sizes.Length);
                foreach (int size in sizes)
                {
                    ulong group = Carve(free, size);
                    if (group == 0)
                        break;
                    free ^= group;
                    layout.Add(group);
                }
                if (layout.Count == sizes.Length && (accept(layout) || ++_layouts >= LayoutLimit))
                    return true;
            }
            return false;
        }

        private ulong Carve(ulong free, int size)
        {
            int[] roots = CityShuffleCityGraph.Cities(free).ToArray();
            random.Shuffle(roots);
            foreach (int root in roots.Take(8))
            {
                if (!Spend())
                    return 0;
                ulong group = CityShuffleCityGraph.Bit(root);
                ulong component = graph.Component(free, group);
                if (BitOperations.PopCount(component) < size || !graph.IsConnected(component ^ group))
                    continue;
                for (int count = 1; count < size; count++)
                {
                    int[] fringe = CityShuffleCityGraph.Cities(graph.Neighbors(group) & component & ~group).ToArray();
                    random.Shuffle(fringe);
                    ulong addition = 0;
                    foreach (int city in fringe)
                    {
                        if (!Spend())
                            return 0;
                        ulong bit = CityShuffleCityGraph.Bit(city);
                        if (graph.IsConnected(component & ~(group | bit)))
                        {
                            addition = bit;
                            break;
                        }
                    }
                    if (addition == 0)
                        break;
                    group |= addition;
                }
                if (BitOperations.PopCount(group) == size)
                    return group;
            }
            return 0;
        }

        private bool Search(ulong free, int multiSeats, int spare, Func<IReadOnlyList<ulong>, bool> accept)
        {
            if (multiSeats == 0)
            {
                if (_largeRemainder == 0)
                    return accept(_chosen) || ++_layouts >= LayoutLimit;
                ulong occupied = 0;
                foreach (ulong group in _chosen)
                    occupied |= group;
                ulong remainder = GrowRemainder(pool & ~occupied);
                if (remainder == 0)
                    return false;
                _chosen.Add(remainder);
                bool done = accept(_chosen) || ++_layouts >= LayoutLimit;
                _chosen.RemoveAt(_chosen.Count - 1);
                return done;
            }

            // Skipping a city reserves it from these enumerated groups. It can still
            // go to the large remainder or a single-city faction, or stay vacant.
            int pivot = 0;
            int bestCount = int.MaxValue;
            foreach (int city in CityShuffleCityGraph.Cities(free))
            {
                int count = 0;
                foreach (var option in _atCity[city])
                {
                    if (!Spend())
                        return true;
                    if (quota[option.Size] > 0 && (option.Cities & free) == option.Cities && ++count >= bestCount)
                        break;
                }
                if (count >= bestCount)
                    continue;
                (pivot, bestCount) = (city, count);
                if (count == 0)
                    break;
            }

            foreach (var (mask, size) in _atCity[pivot])
            {
                if (!Spend())
                    return true;
                if (quota[size] == 0 || (mask & free) != mask)
                    continue;
                quota[size]--;
                _chosen.Add(mask);
                bool done = Search(free ^ mask, multiSeats - size, spare, accept);
                _chosen.RemoveAt(_chosen.Count - 1);
                quota[size]++;
                if (done)
                    return true;
            }
            return spare > 0 && Search(free ^ CityShuffleCityGraph.Bit(pivot), multiSeats, spare - 1, accept);
        }

        private ulong GrowRemainder(ulong free)
        {
            int[] roots = CityShuffleCityGraph.Cities(free).ToArray();
            random.Shuffle(roots);
            foreach (int root in roots)
            {
                ulong group = CityShuffleCityGraph.Bit(root);
                if ((free & group) == 0)
                    continue;
                for (int size = 1; size < _largeRemainder; size++)
                {
                    int[] adjacent = CityShuffleCityGraph.Cities(graph.Neighbors(group) & free & ~group).ToArray();
                    if (adjacent.Length == 0)
                        break;
                    group |= CityShuffleCityGraph.Bit(adjacent[random.Next(adjacent.Length)]);
                }
                if (BitOperations.PopCount(group) == _largeRemainder)
                    return group;
                // Failed growth exhausted this component, regardless of start vertex.
                free &= ~group;
                if (BitOperations.PopCount(free) < _largeRemainder)
                    return 0;
            }
            return 0;
        }
    }
}
