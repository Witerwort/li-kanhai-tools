using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace LiKanhaiTools;

public static class RegionIncomeService
{
    public const int TableOffset = 0x24B57, RecordSize = 65, RegionCount = 363;
    public const int MapOffset = 0x13DE, GridSize = 220;

    public static RegionIncomeDocument Load(string path, string? mapOverride = null)
    {
        var document = Parse(System.IO.Path.GetFullPath(path), File.ReadAllBytes(path));
        string? game = Directory.GetParent(System.IO.Path.GetDirectoryName(document.Path)!)?.FullName;
        string? map = mapOverride;
        if (string.IsNullOrEmpty(map) || !File.Exists(map))
        {
            string candidate = System.IO.Path.Combine(game ?? "", "0000", "MapEx.bin");
            if (File.Exists(candidate)) map = candidate;
        }
        if (!string.IsNullOrEmpty(map) && File.Exists(map))
            LoadMap(document, map);
        return document;
    }

    private static void LoadMap(RegionIncomeDocument document, string map)
    {
        byte[] bytes = File.ReadAllBytes(map);
        if (bytes.Length != 4 + GridSize * GridSize * 16) throw new InvalidDataException("MapEx.bin长度与220×220地图不一致。");
        for (int i = 0; i < GridSize * GridSize; i++)
        {
            int at = 4 + i * 16;
            ushort terrain = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 4));
            ushort region = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 6));
            if (terrain > 255 || region > RegionCount) throw new InvalidDataException("MapEx.bin地形或府编号不符合支持格式。");
            document.Terrain[i] = (byte)terrain;
            document.TileRegions[i] = region;
        }
        document.MapSource = System.IO.Path.GetFullPath(map);
    }

    public static RegionIncomeDocument Parse(string path, byte[] source)
    {
        TacticDataService.ValidateFile(source, path);
        if (source.Length < TableOffset + RegionCount * RecordSize) throw new InvalidDataException("府记录表不完整。");
        var rows = new List<RegionIncome>();
        int Word(int at) => BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(at, 2));
        for (int i = 0; i < RegionCount; i++)
        {
            int at = TableOffset + i * RecordSize;
            string name = Encoding.Unicode.GetString(source, at, 36).Split('\0')[0];
            int city = source[at + 36], center = Word(at + 37);
            if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) || city is < 1 or > 51 || center >= GridSize * GridSize)
                throw new InvalidDataException($"第{i + 1}府的名称、都市圈或坐标不符合支持的曲海展开版格式。");
            int gold = Word(at + 41), food = Word(at + 43), troops = Word(at + 45);
            rows.Add(new RegionIncome { Id = i + 1, Name = name, CityId = city, Center = center,
                OriginalGold = gold, OriginalFood = food, OriginalTroops = troops, Gold = gold, Food = food, Troops = troops });
        }
        // The first region of each default city circle is its capital in the supported shared scenario.
        var cities = rows.GroupBy(r => r.CityId).ToDictionary(g => g.Key, g => g.First().Name);
        foreach (var row in rows) row.CityName = cities[row.CityId];
        var terrain = new byte[GridSize * GridSize];
        var regions = new ushort[terrain.Length];
        for (int i = 0; i < terrain.Length; i++)
        {
            terrain[i] = source[MapOffset + i * 3];
            regions[i] = (ushort)Word(MapOffset + i * 3 + 1);
            if (regions[i] > RegionCount) throw new InvalidDataException($"地图第{i}格府编号超出范围，不支持此文件布局。");
        }
        return new RegionIncomeDocument { Path = path, Bytes = (byte[])source.Clone(), Regions = rows, Terrain = terrain, TileRegions = regions };
    }

    public static byte[] Build(RegionIncomeDocument document)
    {
        if (document.Regions.Count != RegionCount || document.Regions.Select(r => r.Id).Distinct().Count() != RegionCount)
            throw new InvalidDataException("府记录缺失或重复。");
        var output = (byte[])document.Bytes.Clone();
        foreach (var r in document.Regions)
        {
            if (r.Id is < 1 or > RegionCount) throw new InvalidDataException("府编号无效。");
            int at = TableOffset + (r.Id - 1) * RecordSize;
            foreach (var (offset, value) in new[] { (41, r.Gold), (43, r.Food), (45, r.Troops) })
            {
                if (value is < 0 or > ushort.MaxValue) throw new InvalidDataException("基础值超出0–65535。");
                BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at + offset, 2), (ushort)value);
            }
        }
        if (!output.AsSpan().SequenceEqual(document.Bytes)) TacticDataService.WriteChecksum(output);
        TacticDataService.ValidateFile(output, document.Path);
        return output;
    }

    public static RegionIncomeDocument Save(RegionIncomeDocument document, string destination, bool checkGame = true)
    {
        if (checkGame && Process.GetProcesses().Any(p => p.ProcessName.StartsWith("SAN14PK_SC", StringComparison.OrdinalIgnoreCase)
            || p.ProcessName.StartsWith("SAN14PK_TC", StringComparison.OrdinalIgnoreCase)))
            throw new IOException("请退出游戏后再保存共享剧本。");
        string path = System.IO.Path.GetFullPath(destination);
        if (!string.Equals(path, System.IO.Path.GetFullPath(document.Path), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("府域编辑直接保存当前剧本，不创建副本。");
        byte[] desired = Build(document);
        // Open the existing file itself. No backup/temp/rename operations or directory-create permission are needed.
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        if (file.Length > int.MaxValue) throw new InvalidDataException("共享剧本长度异常。");
        byte[] before = new byte[(int)file.Length];
        file.ReadExactly(before);
        TacticDataService.ValidateFile(before, path);
        var (next, offsets) = MergeChanges(document, desired, before);
        // Parse and validate before any writes, so a format error cannot be reported after a successful write.
        var saved = Parse(path, next);
        if (offsets.Count > 0)
            WriteAndVerify(file, before, next, offsets);
        Array.Copy(document.Terrain, saved.Terrain, document.Terrain.Length);
        Array.Copy(document.TileRegions, saved.TileRegions, document.TileRegions.Length);
        saved.MapSource = document.MapSource;
        return saved;
    }

    private static (byte[] Next, List<(int Offset, int Length)> Offsets) MergeChanges(
        RegionIncomeDocument document, byte[] desired, byte[] before)
    {
        byte[] next = (byte[])before.Clone();
        var offsets = new List<(int Offset, int Length)>();
        foreach (var region in document.Regions)
        {
            int at = TableOffset + (region.Id - 1) * RecordSize;
            foreach (int relative in new[] { 41, 43, 45 })
            {
                int offset = at + relative;
                if (desired.AsSpan(offset, 2).SequenceEqual(document.Bytes.AsSpan(offset, 2))) continue;
                if (!before.AsSpan(at, 41).SequenceEqual(document.Bytes.AsSpan(at, 41)))
                    throw new IOException($"{region.Name}的府记录结构已变化，请重新载入。");
                if (!before.AsSpan(offset, 2).SequenceEqual(document.Bytes.AsSpan(offset, 2)) &&
                    !before.AsSpan(offset, 2).SequenceEqual(desired.AsSpan(offset, 2)))
                    throw new IOException($"{region.Name}的同一项数值已被其他程序修改，请重新载入；本页修改仍保留。");
                desired.AsSpan(offset, 2).CopyTo(next.AsSpan(offset, 2));
                offsets.Add((offset, 2));
            }
        }
        if (offsets.Count > 0)
        {
            TacticDataService.WriteChecksum(next);
            offsets.Add((0x1CF, 4));
        }
        return (next, offsets);
    }

    private static void WriteAndVerify(FileStream file, byte[] before, byte[] next,
        List<(int Offset, int Length)> offsets)
    {
        try
        {
            WriteRanges(file, next, offsets);
            VerifyContents(file, next, "写入后回读不一致。");
        }
        catch (Exception writeError)
        {
            try
            {
                WriteRanges(file, before, offsets);
                VerifyContents(file, before, "回退后回读不一致。");
            }
            catch (Exception rollbackError)
            {
                throw new AggregateException("写入中断且内存回退未完成，请检查文件。", writeError, rollbackError);
            }
            throw new IOException("写入未完成，原值已从内存回退；本页修改仍保留。", writeError);
        }
    }

    private static void VerifyContents(FileStream file, byte[] expected, string mismatch)
    {
        if (file.Length != expected.Length) throw new IOException(mismatch);
        byte[] actual = new byte[expected.Length];
        file.Position = 0;
        file.ReadExactly(actual);
        if (!actual.AsSpan().SequenceEqual(expected)) throw new IOException(mismatch);
    }

    private static void WriteRanges(FileStream file, byte[] bytes, List<(int Offset, int Length)> offsets)
    {
        foreach (var range in offsets)
        {
            file.Position = range.Offset;
            file.Write(bytes, range.Offset, range.Length);
        }
        file.Flush(true);
    }
}
