using LiKanhaiTools;

internal static class SettingsMessageContracts
{
    private static readonly string[] Switches =
        ["战绩监控", "梓潼屯兵修复", "随机内心", "施政优化", "关隘地区化", "战法提示保护"];

    private static readonly (int Mask, string Text)[] Effects =
    [
        (1, "040 百分比减伤"), (8, "041 战法减伤"), (16, "042 受普攻使攻击者混乱"),
        (2, "089 普攻削士气"), (4, "105 射程增加"), (32, "新武将自建个性选择")
    ];

    public static void Run(Action<bool, string> check)
    {
        for (int mask = 0; mask < 64; mask++)
        {
            var enabled = Enumerable.Range(0, 6).Select(i => (mask & (1 << i)) != 0).ToArray();
            var names = Switches.Where((_, i) => enabled[i]).ToArray();
            VerifyDescription(check, enabled, names);
            for (int bits = 0; bits < 64; bits++)
                VerifySave(check, enabled, names, bits);
        }
        Console.WriteLine("PASS F01 128 descriptions and 12288 save messages");
    }

    private static void VerifyDescription(Action<bool, string> check, bool[] on, string[] names)
    {
        foreach (bool unitOnly in new[] { false, true })
        {
            var label = unitOnly ? "部队钩子（缺少城市钩子）" : "战绩监控（部队+城市钩子）";
            var text = string.Join(" + ", names).Replace("战绩监控", label);
            var expected = names.Length == 0 ? "未启用" : "已启用：" + text;
            var actual = SettingsMessages.Describe(on[0], on[1], on[2], on[3], on[4], unitOnly, on[5]);
            check(actual == expected, "F01 status " + expected);
        }
    }

    private static void VerifySave(Action<bool, string> check, bool[] on, string[] names, int bits)
    {
        var effects = Effects.Where(pair => (bits & pair.Mask) != 0).Select(pair => pair.Text);
        var body = string.Join(" + ", names.Concat(effects));
        if (body.Length == 0) body = "所有开关关闭，EXE 已恢复原版";
        foreach (int extra in new[] { 0, 64, int.MinValue })
        {
            string prefix = extra == 0 ? "" : "提示 + ";
            const string backup = "模拟目录/甲 乙";
            var expected = prefix + "已保存：" + body + "；原版备份：" + backup;
            var actual = SettingsMessages.SaveMessage(on[0], on[1], on[2], on[3], on[4], on[5],
                (PersonalityEffects)(bits | extra), prefix, backup);
            check(actual == expected, $"F01 flags {bits | extra} {expected}");
        }
    }
}
