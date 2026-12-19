namespace LiKanhaiTools;

public sealed class RegionIncomeDocument
{
    public required string Path { get; init; }
    internal byte[] Bytes { get; init; } = [];
    public required IReadOnlyList<RegionIncome> Regions { get; init; }
    public required byte[] Terrain { get; init; }
    public required ushort[] TileRegions { get; init; }
    public string MapSource { get; internal set; } = "共享剧本内置底图";
    public int ChangedCount => Regions.Count(r => r.IsChanged);
}

