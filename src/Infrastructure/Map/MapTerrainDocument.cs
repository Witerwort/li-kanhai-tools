using System.Buffers.Binary;

namespace LiKanhaiTools;

internal sealed class MapTerrainDocument
{
    public const int Size = 220;
    private const int TileCount = Size * Size;
    private const int SharedOffset = RegionIncomeService.MapOffset;
    private static readonly string[] Paths = ["0000/Map.bin", "0000/MapEx.bin", "0010_SC/fixdataex.s14"];
    private readonly byte[][] _source;
    private readonly Dictionary<int, byte> _edits = [];
    private readonly Stack<List<(int Tile, byte? Previous)>> _undo = [];

    public string Root { get; }
    public int ChangedCount => _edits.Count;
    public bool CanUndo => _undo.Count > 0;

    private MapTerrainDocument(string root, byte[][] source) => (Root, _source) = (root, source);

    public static MapTerrainDocument Load(string root)
    {
        var files = Paths.Select(path => File.ReadAllBytes(Path.Combine(root, path))).ToArray();
        Validate(files);
        return new MapTerrainDocument(root, files);
    }

    private static void Validate(byte[][] files)
    {
        TacticDataService.ValidateFile(files[2]);
        if (files[2].Length < SharedOffset + TileCount * 3
            || BinaryPrimitives.ReadInt32LittleEndian(files[2].AsSpan(SharedOffset - 4)) != TileCount)
            throw new InvalidDataException("共享剧本的格子表不是支持的 220×220 格式。");
        foreach (byte[] map in files.Take(2))
        {
            if (map.Length != 4 + 16 * TileCount || BinaryPrimitives.ReadInt32LittleEndian(map) != TileCount)
                throw new InvalidDataException("地图文件不是支持的 220×220 格式。");
            for (int i = 0; i < TileCount; i++)
                if (BinaryPrimitives.ReadInt32LittleEndian(map.AsSpan(4 + i * 16)) != i
                    || ReadMapTerrain(map, i) is < 1 or > 24)
                    throw new InvalidDataException($"地图第 {i} 格编号或地形不符合支持格式。");
        }
    }

    private static ushort ReadMapTerrain(byte[] map, int tile) =>
        BinaryPrimitives.ReadUInt16LittleEndian(map.AsSpan(8 + tile * 16));

    public byte Terrain(int tile) => _edits.TryGetValue(tile, out byte value)
        ? value : (byte)ReadMapTerrain(_source[1], tile);

    public ushort Region(int tile) => BinaryPrimitives.ReadUInt16LittleEndian(_source[1].AsSpan(10 + tile * 16));

    public (int BaseMap, int ExpandedMap, int Shared) OriginalTerrain(int tile) =>
        (ReadMapTerrain(_source[0], tile), ReadMapTerrain(_source[1], tile), _source[2][SharedOffset + tile * 3]);

    public bool IsProtected(int tile) => ReadMapTerrain(_source[0], tile) is >= 15 and <= 18
        || ReadMapTerrain(_source[1], tile) is >= 15 and <= 18
        || _source[2][SharedOffset + tile * 3] is >= 15 and <= 18;

    public bool IsChanged(int tile) => _edits.ContainsKey(tile);

    public (int Changed, int Protected) Paint(int tile, int radius, byte terrain)
    {
        if (terrain is < 1 or > 24 or >= 15 and <= 18 || tile is < 0 or >= TileCount || radius is < 0 or > 6)
            throw new ArgumentOutOfRangeException();
        var changes = new List<(int Tile, byte? Previous)>();
        int protectedCount = 0;
        foreach (int i in BrushTiles(tile, radius))
        {
            if (IsProtected(i)) protectedCount++;
            else PaintTile(i, terrain, changes);
        }
        if (changes.Count > 0) _undo.Push(changes);
        return (changes.Count, protectedCount);
    }

    private void PaintTile(int i, byte terrain, List<(int Tile, byte? Previous)> changes)
    {
        byte? previous = _edits.TryGetValue(i, out byte prior) ? prior : null;
        bool matchesSource = ReadMapTerrain(_source[0], i) == terrain
            && ReadMapTerrain(_source[1], i) == terrain && _source[2][SharedOffset + i * 3] == terrain;
        byte? next = matchesSource ? null : terrain;
        if (previous != next)
        {
            changes.Add((i, previous));
            if (next.HasValue) _edits[i] = next.Value;
            else _edits.Remove(i);
        }
    }

    private static IEnumerable<int> BrushTiles(int tile, int radius)
    {
        var visited = new HashSet<int> { tile };
        var pending = new Queue<(int Tile, int Distance)>();
        pending.Enqueue((tile, 0));
        while (pending.TryDequeue(out var item))
        {
            int i = item.Tile;
            yield return i;
            if (item.Distance == radius) continue;
            int x = i % Size, y = i / Size;
            int diagonal = y + (x % 2 == 0 ? 1 : -1);
            foreach (var (nx, ny) in new[] { (x, y - 1), (x, y + 1), (x - 1, y), (x + 1, y), (x - 1, diagonal), (x + 1, diagonal) })
                if (nx is >= 0 and < Size && ny is >= 0 and < Size && visited.Add(ny * Size + nx))
                    pending.Enqueue((ny * Size + nx, item.Distance + 1));
        }
    }

    public void Undo()
    {
        if (!_undo.TryPop(out var changes)) return;
        foreach (var (tile, previous) in changes)
            if (previous.HasValue) _edits[tile] = previous.Value;
            else _edits.Remove(tile);
    }

    public string Export(string parent)
    {
        if (_edits.Count == 0) throw new InvalidOperationException("请先修改地图。");
        for (int i = 0; i < Paths.Length; i++)
            if (!File.ReadAllBytes(Path.Combine(Root, Paths[i])).AsSpan().SequenceEqual(_source[i]))
                throw new IOException("游戏源文件已变化。请重新载入后再编辑。");
        var files = _source.Select(bytes => (byte[])bytes.Clone()).ToArray();
        foreach (var (tile, terrain) in _edits)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(files[0].AsSpan(8 + tile * 16), terrain);
            BinaryPrimitives.WriteUInt16LittleEndian(files[1].AsSpan(8 + tile * 16), terrain);
            files[2][SharedOffset + tile * 3] = terrain;
        }
        TacticDataService.WriteChecksum(files[2]);
        Validate(files);
        string name = $"地图规则-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        string pending = Path.Combine(parent, $".{name}-写入中");
        string output = Path.Combine(parent, name);
        Directory.CreateDirectory(pending);
        for (int i = 0; i < Paths.Length; i++)
        {
            string path = Path.Combine(pending, Paths[i]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, files[i]);
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(files[i]))
                throw new IOException($"导出回读失败：{Paths[i]}");
        }
        File.WriteAllText(Path.Combine(pending, "说明.txt"),
            $"地形规则导出，共修改 {_edits.Count} 格。{Environment.NewLine}"
            + "这三份文件配套使用。导出仅含地形规则，游戏三维高度与贴图需另行制作。"
            + Environment.NewLine + $"源目录：{Root}");
        Directory.Move(pending, output);
        return output;
    }
}
