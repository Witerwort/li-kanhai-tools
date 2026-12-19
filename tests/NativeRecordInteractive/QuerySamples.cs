using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Interaction;

internal static class QuerySamples
{
    internal static RecordTable[] Build()
    {
        var forces = new Dictionary<long, string> { [1] = "青军", [2] = "白军", [3] = "赤军" };
        return
        [
            RecordQueryTableBuilder.Build("势力概况", new ForceQueryRow[]
            {
                new(0, "无主", null, "", 0, 0, false, []),
                new(1, "青军", "刘备", "丞相", 2, 5, true, ["刘备", "刘禅"]),
                new(2, "白军", "曹操", "魏王", 3, 6, false, ["曹操"]),
                new(3, "赤军", "周瑜", "将军", 2, 5, false, ["周瑜"])
            }),
            RecordQueryTableBuilder.Build("武将势力", Officers(), forces),
            RecordQueryTableBuilder.Build("武将战绩", Battles()),
            RecordQueryTableBuilder.Build("战绩明细", new BattleDetailRow[]
            {
                new(1, "", "death", null, null, null, ""),
                new(2, "", "duel", "洛阳", "赵云", "吕布", "赵云 胜 吕布"),
                new(3, "", "capture", "成都", "张飞", "曹操", "捕获"),
                new(4, "", "city_fall", "江陵", "周瑜", "关羽", "攻城")
            }),
            RecordQueryTableBuilder.Build("下城记录", Sieges(), forces),
            RecordQueryTableBuilder.Build("城市概况", Cities(), forces),
            RecordQueryTableBuilder.Build("城市关隘伤害", new CityHarmQueryRow[]
            {
                new(0, "空城", 0, 0, 0, 0),
                new(1, "壶关", 200, 400, 700, 9),
                new(2, "成都", 201, 401, 701, 10),
                new(3, "江陵", 200, 400, 700, 9)
            })
        ];
    }

    private static OfficerQueryRow[] Officers() =>
    [
        new(1, "无人", null, "-", "未登场", null, [], 0,0,0,0,0,0,0,0,0,0),
        new(2, "赵云", 1, "青军", "在仕", "牙门将军", [new(0,1)], 0,0,0,0,0,0,0,0,0,0),
        new(3, "张飞", 2, "白军", "在野", "魏王", [new(2,3), new(3,2)], 0,0,0,0,0,0,0,0,0,0),
        new(4, "周瑜", 3, "赤军", "死亡", "都督", [new(0,3)], 0,0,0,0,0,0,0,0,0,0)
    ];

    private static BattlePerformanceRow[] Battles() =>
    [
        new(1, "无人", 0, 0, [], [], [], 0, 0, 0, 0),
        new(2, "赵云", 100, 80, [new(1,"吕布",1,2), new(2,"马超",2,0)],
            [new(4,"孙权",3), new(5,"刘备",4)], [new(6,"黄忠",2), new(7,"吕蒙",1)], 2, 4, 6, 8),
        new(3, "张飞", 101, 81, [new(3,"曹操",6,0)], [new(3,"曹操",8)], [new(3,"曹操",4)], 3, 5, 7, 9),
        new(4, "周瑜", 100, 80, [new(8,"关羽",0,5)], [new(8,"关羽",7)], [new(8,"关羽",3)], 2, 4, 6, 8)
    ];

    private static CityFallDetail[] Sieges() =>
    [
        new(1, "", 101, null, null, [], 0, null, "", [], 88),
        new(2, "", 102, "洛阳", "赵云", ["马超","黄忠"], 1, 2, "", ["关羽","刘备"]),
        new(3, "", 103, "成都", "张飞", ["曹操"], 2, 3, "", ["孙权"]),
        new(4, "", 104, "江陵", "周瑜", [], 3, 1, "", [])
    ];

    private static CityQueryRow[] Cities() =>
    [
        new(1, "空城", 99, "unused", []),
        new(2, "洛阳", 1, "unused", [new(2,1)]),
        new(3, "成都", 2, "unused", [new(0,3),new(3,2)]),
        new(4, "江陵", 3, "unused", [new(3,99)])
    ];
}
