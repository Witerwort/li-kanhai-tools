using System.Collections.Immutable;

namespace LiKanhaiTools;

internal static class AllianceExamples
{
    private static readonly string[] Names = ["文丑", "颜良", "审配", "田丰", "逢纪", "高览", "沮鹄",
        "张郃", "辛毗", "沮授", "荀谌", "郭图", "许攸", "淳于琼", "袁谭", "袁尚", "麴义", "崔琰", "陈琳", "辛评"];
    private static readonly string[] Rulers = ["黄祖", "孔融", "刘繇", "王朗", "严白虎", "公孙度",
        "陶谦", "马腾", "张鲁", "赵范", "士燮", "韩遂", "刘璋", "刘表", "孙策", "刘备", "吕布", "曹操"];
    private static readonly string[] Towns = ["江夏", "北海", "建业", "会稽", "吴", "襄平", "下邳", "武威",
        "汉中", "桂阳", "交趾", "天水", "成都", "襄阳", "柴桑", "小沛", "濮阳", "许昌"];

    internal static (AllianceWorld World, AllianceConquest Battle) Create(int scenario)
    {
        var old = Enumerable.Range(1, 85).Select(Officer).ToImmutableArray();
        var loser = new AllianceForce(new(19, 1), "袁绍", 85, [new(50, "邺", 0, 30000)], old);
        var fates = old.ToImmutableDictionary(p => p.Key, p => p.Key.Id switch
        {
            <= 7 => AllianceFate.Free, <= 9 => AllianceFate.Surrendered,
            <= 20 when scenario != 3 => AllianceFate.Captured, _ => AllianceFate.Other
        });
        var forces = ImmutableArray.CreateBuilder<AllianceForce>();
        for (int i = 0; i < 18; i++)
        {
            if (scenario == 2 && i is >= 3 and < 17) continue;
            int troops = 5000 + i * 2000;
            int distance = i switch { 0 => 5, 1 => 2, 2 => 8, _ => 4 };
            var city = new AllianceCity(i + 1, Towns[i], troops, i == 0 ? troops + 600 : 60000, distance) { Capital = true };
            var towns = ImmutableArray.Create(city);
            if (scenario == 1 && i < 17) towns = towns.Add(new(19 + i, i == 0 ? "长沙" : $"属城{i}", 3000, 18000, 6));
            if (i == 17)
            {
                towns = towns.Add(new(50, "邺", 5000, 30000));
                for (int k = 0; k < 12; k++) towns = towns.Add(new(36 + k, $"曹军属城{k + 1}", 10000, 30000));
            }
            int id = 200 + i;
            var roster = ImmutableArray.Create(new AllianceOfficer(new(id, 1), Rulers[i], [72, 76, 74, 72, 78]));
            if (i == 17) roster = roster.AddRange(old.Where(p => fates[p.Key] == AllianceFate.Surrendered));
            forces.Add(new(new(i + 1, 1), Rulers[i], id, towns, roster));
        }
        return (new(forces.ToImmutable(), 50), new(new Guid("0bfedf47-1eee-40c3-918d-b2644eec30f0"),
            loser, new(18, 1), fates) { Confirmed = true });
    }

    private static AllianceOfficer Officer(int id)
    {
        string name = id switch { <= 20 => Names[id - 1], 85 => "袁绍", _ => $"旧部{id}" };
        ImmutableArray<int> stats = id switch
        {
            2 => [92, 99, 90, 88, 90], 4 => [73, 65, 97, 94, 85], 6 => [84, 93, 81, 79, 86],
            <= 20 => [86, 88, 85, 83, 80], 85 => [92, 85, 90, 90, 96], _ => [64, 71, 51, 60, 65]
        };
        return new(new(id, 1), name, stats);
    }
}
