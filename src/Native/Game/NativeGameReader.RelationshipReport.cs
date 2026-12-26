using System.Buffers.Binary;
using System.IO;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal sealed record RelationshipReportRow(int Id, string Name, string City, string State,
        int LikedCount, string LikedBy, int DislikedCount, string DislikedBy)
    {
        public string SearchText => $"{Id} {Name} {City} {State} {LikedBy} {DislikedBy}";
    }

    internal sealed record OfficerRelationProfile(ushort Id, string Name, ushort SpouseId, ushort SwornGroupId,
        IReadOnlyList<ushort> Likes, IReadOnlyList<ushort> Dislikes);

    public string FindOfficerRelations(string name)
    {
        var (record, error) = FindOfficerRecord(name);
        if (error is not null) return error;
        ushort targetId = ReadUInt16(record + PersonIdOffset);
        var rows = Read(_persons, (PersonCount + 1) * PersonStride);
        var people = new List<OfficerRelationProfile>();
        for (int slot = 1; slot <= PersonCount; slot++)
        {
            var row = rows.AsSpan(slot * PersonStride, PersonStride);
            if (row[PersonStatusOffset] == 0) continue;
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(PersonIdOffset, 2));
            if (id == 0) continue;
            string personName = DecodeName(row.Slice(0x12, 18)) + DecodeName(row.Slice(0x24, 18));
            if (personName.Length == 0) continue;
            ushort spouseId = BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(0xF2, 2));
            ushort swornGroupId = BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(0xF4, 2));
            var likes = new ushort[RelationSlots];
            var dislikes = new ushort[RelationSlots];
            for (int i = 0; i < RelationSlots; i++)
            {
                likes[i] = BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(LikeOffset + i * 2, 2));
                dislikes[i] = BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(LikeOffset + RelationSlots * 2 + i * 2, 2));
            }
            people.Add(new OfficerRelationProfile(id, personName, spouseId, swornGroupId, likes, dislikes));
        }
        return FormatOfficerRelations(targetId, people);
    }

    internal static string FormatOfficerRelations(ushort targetId, IReadOnlyList<OfficerRelationProfile> people)
    {
        var byId = new Dictionary<ushort, OfficerRelationProfile>();
        foreach (var person in people)
            if (person.Id != 0 && person.Name.Length > 0)
                byId.TryAdd(person.Id, person);
        if (!byId.TryGetValue(targetId, out var target))
            return "暂无关系记录";

        string JoinById(IEnumerable<ushort> ids) => string.Join("、", ids
            .Where(id => id != 0 && id != targetId && byId.ContainsKey(id))
            .Distinct()
            .OrderBy(id => id)
            .Select(id => byId[id].Name));

        var sections = new List<string>();
        if (target.SpouseId != 0 && target.SpouseId != targetId && byId.TryGetValue(target.SpouseId, out var spouse))
            sections.Add($"配偶：{spouse.Name}");
        if (target.SwornGroupId != 0)
        {
            string sworn = JoinById(people
                .Where(person => person.Id != targetId && person.SwornGroupId == target.SwornGroupId)
                .Select(person => person.Id));
            if (sworn.Length > 0) sections.Add($"义兄弟：{sworn}");
        }
        string likes = JoinById(target.Likes);
        if (likes.Length > 0) sections.Add($"亲爱：{likes}");
        string dislikes = JoinById(target.Dislikes);
        if (dislikes.Length > 0) sections.Add($"厌恶：{dislikes}");
        string likedBy = JoinById(people
            .Where(person => person.Id != targetId && person.Likes.Contains(targetId))
            .Select(person => person.Id));
        if (likedBy.Length > 0) sections.Add($"被亲爱：{likedBy}");
        string dislikedBy = JoinById(people
            .Where(person => person.Id != targetId && person.Dislikes.Contains(targetId))
            .Select(person => person.Id));
        if (dislikedBy.Length > 0) sections.Add($"被厌恶：{dislikedBy}");

        return sections.Count == 0
            ? $"{target.Name}关系网：暂无关系记录"
            : $"{target.Name}关系网：{string.Join("；", sections)}";
    }

    private int[,] ReadCityDistances()
    {
        var links = new Dictionary<int, int[]>();
        for (int id = 1; id <= 61; id++)
        {
            long address = id <= CityCount ? _cities + id * CityStride : TryUInt64(_root + 0xDC50 + (id - 52) * 8);
            if (address < 0x10000) continue;
            var row = Read(address, 0x70);
            if (BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(0x4E, 2)) != id)
                throw new IOException($"据点 {id} 的邻接记录不匹配。");
            var neighbors = row.AsSpan(0x58, 10).ToArray().Where(value => value != 0).Select(value => (int)value).ToArray();
            if (neighbors.Any(value => value is < 1 or > 61))
                throw new IOException($"据点 {id} 的邻接编号超出范围。");
            links.Add(id, neighbors);
        }
        if (links.Count < CityCount) throw new IOException("城市邻接数据尚未完整加载。");
        return BuildCityDistances(links);
    }

    // Collapse connected gate nodes onto their neighboring cities, then breadth-first search
    // the city graph once per city. Distances count city-to-city transitions, independent of terrain.
    internal static int[,] BuildCityDistances(IReadOnlyDictionary<int, int[]> links)
    {
        var graph = BuildLocationGraph(links);
        var anchors = FindCityAnchors(graph);
        var cityGraph = Enumerable.Range(1, CityCount).ToDictionary(id => id, _ => new HashSet<int>());
        foreach (int city in cityGraph.Keys)
            foreach (int next in graph[city]) cityGraph[city].UnionWith(anchors[next]);

        var cityDistances = ComputeCityHops(cityGraph);
        var result = new int[62, 62];
        for (int a = 0; a <= 61; a++)
            for (int b = 0; b <= 61; b++)
            {
                result[a, b] = int.MaxValue;
                if (a == 0 || b == 0) continue;
                foreach (int ca in anchors[a])
                    foreach (int cb in anchors[b]) result[a, b] = Math.Min(result[a, b], cityDistances[ca, cb]);
            }
        return result;
    }

    private static Dictionary<int, HashSet<int>> BuildLocationGraph(IReadOnlyDictionary<int, int[]> links)
    {
        var graph = Enumerable.Range(1, 61).ToDictionary(id => id, _ => new HashSet<int>());
        foreach (var (id, neighbors) in links)
        {
            if (id is < 1 or > 61) throw new ArgumentException("非法据点编号。");
            foreach (int next in neighbors)
            {
                if (next is < 1 or > 61) throw new ArgumentException("非法邻接编号。");
                if (!links.ContainsKey(next)) continue;
                graph[id].Add(next);
                graph[next].Add(id);
            }
        }
        return graph;
    }

    private static Dictionary<int, HashSet<int>> FindCityAnchors(Dictionary<int, HashSet<int>> graph)
    {
        var anchors = new Dictionary<int, HashSet<int>>();
        foreach (int id in graph.Keys)
        {
            var cities = new HashSet<int>();
            var seen = new HashSet<int> { id };
            var queue = new Queue<int>();
            queue.Enqueue(id);
            while (queue.TryDequeue(out int current))
            {
                if (current <= CityCount) { cities.Add(current); continue; }
                foreach (int next in graph[current]) if (seen.Add(next)) queue.Enqueue(next);
            }
            anchors[id] = cities;
        }
        return anchors;
    }

    private static int[,] ComputeCityHops(Dictionary<int, HashSet<int>> cityGraph)
    {
        var cityDistances = new int[52, 52];
        for (int start = 1; start <= CityCount; start++)
        {
            for (int target = 0; target <= CityCount; target++) cityDistances[start, target] = int.MaxValue;
            cityDistances[start, start] = 0;
            var queue = new Queue<int>();
            queue.Enqueue(start);
            while (queue.TryDequeue(out int current))
                foreach (int next in cityGraph[current])
                    if (cityDistances[start, next] == int.MaxValue)
                    {
                        cityDistances[start, next] = cityDistances[start, current] + 1;
                        queue.Enqueue(next);
                    }
        }
        return cityDistances;
    }

    private static bool WithinCityDistance(int from, int to, int maxHops, int[,] distances) =>
        from is >= 1 and <= 61 && to is >= 1 and <= 61 && distances[from, to] <= maxHops;

    internal static IReadOnlyList<RelationshipReportRow> BuildRelationshipReport(
        IReadOnlyList<RelationshipOfficer> people, IReadOnlyList<string> cityNames)
    {
        var likes = people.ToDictionary(person => person.Id, _ => new List<RelationshipOfficer>());
        var dislikes = people.ToDictionary(person => person.Id, _ => new List<RelationshipOfficer>());
        foreach (var person in people)
        {
            var seenLikes = new HashSet<ushort>();
            var seenDislikes = new HashSet<ushort>();
            for (int at = 0; at < RelationBytes; at += 2)
            {
                ushort target = BinaryPrimitives.ReadUInt16LittleEndian(person.Relations.AsSpan(at, 2));
                bool like = at < RelationBytes / 2;
                var seen = like ? seenLikes : seenDislikes;
                var targetLists = like ? likes : dislikes;
                if (target != 0 && seen.Add(target) && targetLists.TryGetValue(target, out var list)) list.Add(person);
            }
        }
        string Names(List<RelationshipOfficer> list) => string.Join("、", list.OrderBy(person => person.Id)
            .Select(person => $"{person.Id:D4} {person.Name}"));
        return people.OrderBy(person => person.Id).Select(person => new RelationshipReportRow(
            person.Id, person.Name, person.CityId > 0 && person.CityId < cityNames.Count ? cityNames[person.CityId] : "位置未知",
            person.IsForeign ? "异族" : person.Status switch { 7 => "未登场", 9 => "死亡", 8 => "未发现", _ => "在世" },
            likes[person.Id].Count, Names(likes[person.Id]), dislikes[person.Id].Count, Names(dislikes[person.Id]))).ToArray();
    }
}
