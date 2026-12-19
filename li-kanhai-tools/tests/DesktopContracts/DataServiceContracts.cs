using System.Buffers.Binary;
using System.Text;
using LiKanhaiTools;
using LiKanhaiTools.Native.Records.Capture;

internal static class DataServiceContracts
{
    public static async Task Run(Action<bool, string> check)
    {
        string root = Path.Combine(AppContext.BaseDirectory, "fixtures", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string path = CreateMap(root);
        CheckMap(root, check);
        CheckRegions(path, check);
        CheckRoster(root, check);
        string database = Path.Combine(root, "records.sqlite3");
        using (var db = new RecordDatabase(database))
            db.EnsureCampaign("合成");
        var tables = await new RecordWorkspace().TablesAsync(database, "合成");
        check(string.Join(",", tables.Queries.Keys) == "势力概况,武将势力,武将战绩,战绩明细,下城记录,城市概况,城市关隘伤害", "F03 query order");
        check(string.Join(",", tables.Battles.Keys) == "单挑,抓捕,攻城,攻城伤害,武将战绩", "F03 battle order");
    }

    private static string CreateMap(string root)
    {
        const int count = 220 * 220;
        byte[] map = new byte[4 + 16 * count];
        byte[] shared = new byte[TacticDataService.TableEnd];
        Encoding.ASCII.GetBytes(TacticDataService.HeaderMagic).CopyTo(shared, 4);
        BinaryPrimitives.WriteInt32LittleEndian(map, count);
        BinaryPrimitives.WriteInt32LittleEndian(shared.AsSpan(RegionIncomeService.MapOffset - 4), count);
        for (int i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(map.AsSpan(4 + 16 * i), i);
            map[8 + 16 * i] = 1;
            map[10 + 16 * i] = 2;
            shared[RegionIncomeService.MapOffset + 3 * i] = i == 1 ? (byte)15 : (byte)1;
        }
        for (int i = 0; i < RegionIncomeService.RegionCount; i++)
        {
            int at = RegionIncomeService.TableOffset + i * RegionIncomeService.RecordSize;
            shared[at] = 65;
            shared[at + 36] = 1;
        }
        TacticDataService.WriteChecksum(shared);
        string maps = Directory.CreateDirectory(Path.Combine(root, "0000")).FullName;
        string scenario = Directory.CreateDirectory(Path.Combine(root, "0010_SC")).FullName;
        File.WriteAllBytes(Path.Combine(maps, "Map.bin"), map);
        File.WriteAllBytes(Path.Combine(maps, "MapEx.bin"), map);
        string path = Path.Combine(scenario, "fixdataex.s14");
        File.WriteAllBytes(path, shared);
        return path;
    }

    private static void CheckMap(string root, Action<bool, string> check)
    {
        var map = MapTerrainDocument.Load(root);
        check(map.Paint(0, 1, 2) == (3, 1) && map.IsChanged(221) && !map.IsChanged(1), "F07 corner protected");
        check(map.Paint(0, 1, 2) == (0, 1), "F07 unchanged stroke");
        map.Undo();
        check(!map.CanUndo && map.ChangedCount == 0, "F07 one undo");
        check(map.Paint(220 * 100 + 101, 6, 24) == (127, 0), "F07 maximum radius");
        Reject<ArgumentOutOfRangeException>(() => map.Paint(0, 7, 2), check, "F07 invalid radius");
    }

    private static void CheckRegions(string path, Action<bool, string> check)
    {
        var first = RegionIncomeService.Load(path);
        var second = RegionIncomeService.Load(path);
        first.Regions[0].Gold = 65535;
        var saved = RegionIncomeService.Save(first, path, false);
        check(saved.TileRegions[1] == 2 && saved.Terrain[1] == 1 && saved.MapSource == first.MapSource,
            "F06 map override retained");
        second.Regions[0].Food = 123;
        var merged = RegionIncomeService.Save(second, path, false);
        check(merged.Regions[0].Gold == 65535 && merged.Regions[0].Food == 123, "F06 unrelated edits merged");
        byte[] before = File.ReadAllBytes(path);
        second.Regions[0].Gold = 10;
        Reject<IOException>(() => RegionIncomeService.Save(second, path, false), check, "F06 conflicting change");
        check(File.ReadAllBytes(path).SequenceEqual(before), "F06 conflict preserves file");
    }

    private static void CheckRoster(string root, Action<bool, string> check)
    {
        byte[] record = new byte[63];
        record[47] = record[48] = 9;
        record[55] = 3;
        check(CustomPersonalityText.Describe(record) == "条件　3 格内友军\n效果　无", "deduplicate conditions");
        record[47] = 1;
        record[48] = 37;
        check(CustomPersonalityText.Describe(record).Contains("阵型为射手"), "formation parameter");
        string path = Path.Combine(root, "officers.bin");
        var doc = new RosterDocument(path, RosterKind.CustomOfficer);
        int[] values = [-20, 10, 0, 20, 0, 0, 0, 0, 0, 0, 0, 20];
        doc.Save(doc.WriteCustomHeart(doc.Data, 3150, values));
        var read = new RosterDocument(path, RosterKind.CustomOfficer, requireExisting: true);
        check(read.ReadCustomHeart(3150)!.SequenceEqual(values), "last officer heart roundtrip");
        read.Data[^1] ^= 1;
        File.WriteAllBytes(path, read.Data);
        Reject<InvalidDataException>(() => new RosterDocument(path, RosterKind.CustomOfficer), check, "footer CRC");
    }

    private static void Reject<T>(Action action, Action<bool, string> check, string name) where T : Exception
    {
        try { action(); }
        catch (T) { check(true, name); return; }
        check(false, name);
    }
}
