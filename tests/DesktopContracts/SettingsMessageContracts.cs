using System.Buffers.Binary;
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
        VerifyEffects(check);
        VerifyPreviews(check);
    }

    private static void VerifyEffects(Action<bool, string> check)
    {
        (PersonalityEffectKey Key, byte Id, string Hint)[] expected =
        [
            (PersonalityEffectKey.PercentDamageReduction, 40, "原值 1 自动改为 25"),
            (PersonalityEffectKey.TacticDamageReduction, 41, "数值 30 表示战法兵力伤害减少 30%"),
            (PersonalityEffectKey.ConfusionOnNormalHit, 42, "306 表示 30% 概率、6 日"),
            (PersonalityEffectKey.MoraleOnHit, 89, "60% 概率扣 3 点士气"),
            (PersonalityEffectKey.Range, 105, "数值 1 为增加 1 格")
        ];
        var all = PersonalityEffectDefinitions.All;
        check(all.Count(x => x.DefaultId.HasValue) == expected.Length, "F01 five independent defaults");
        check(all.Count == 15 && all.Count(x => x.DefaultId is null) == 10,
            "F01 ten separately bindable effects have no default slot");
        for (int i = 0; i < expected.Length; i++)
        {
            var (key, id, hint) = expected[i];
            check((int)key == i + 1, $"F01 stable behavior key {key}");
            var item = all.Single(x => x.Key == key);
            check(PersonalityEffectDefinitions.DefaultId(key) == id &&
                  PersonalityEffectDefinitions.FindDefault(id)?.Key == key, $"F01 mapping {key}");
            check(item.Name == Effects[i].Text[4..] && item.ValueHint.Contains(hint), $"F01 effect text {key}");
            check(item.Label(id) == Effects[i].Text && item.Label(7) == "007 " + item.Name,
                $"F01 label independent of original number {key}");
            check(item.Preview(0) is null && item.Preview(-1) is null, $"F08 nonpositive value {key}");
        }
        foreach (int id in Enumerable.Range(0, 256).Except(expected.Select(x => (int)x.Id)))
            check(PersonalityEffectDefinitions.FindDefault((byte)id) is null, $"F01 no behavior at {id}");
        try
        {
            PersonalityEffectDefinitions.DefaultId((PersonalityEffectKey)255);
            throw new Exception("F01 accepted unknown behavior");
        }
        catch (ArgumentOutOfRangeException) { }
    }

    private static void VerifyPreviews(Action<bool, string> check)
    {
        (byte Id, short Value, string Text)[] cases =
        [
            (40, 25, "所受伤害减少（数值 25）"),
            (41, 101, "所受战法伤害减少 100%（需启用扩展效果）"),
            (42, 306, "遭普攻时以 30% 概率使攻击者混乱，基础 6 日（需启用扩展效果）"),
            (89, 360, "普攻命中时以 60% 概率使目标士气减少 3 点（需启用扩展效果）"),
            (105, 1, "射程增加 1 格（需启用扩展效果）"),
            (105, 0, "射程增加（数值 0）"),
            (89, -1, "普攻命中概率扣士气（数值 -1）")
        ];
        const string unknown = "未知效果 255（数值 -32768）";
        foreach (var (id, value, text) in cases)
        {
            check(PersonalityEffectDefinitions.FindDefault(id)!.Preview(value) ==
                  (id == 40 || value <= 0 ? null : text), $"F08 behavior preview {id}/{value}");
            foreach (int position in new[] { 49, 52 })
            {
                byte[] row = new byte[63];
                int other = position == 49 ? 52 : 49;
                row[position] = id;
                row[other] = 255;
                BinaryPrimitives.WriteInt16LittleEndian(row.AsSpan(position + 1), value);
                BinaryPrimitives.WriteInt16LittleEndian(row.AsSpan(other + 1), short.MinValue);
                var before = row.ToArray();
                var pair = position == 49 ? text + "；" + unknown : unknown + "；" + text;
                check(CustomPersonalityText.Describe(row) == "条件　无\n效果　" + pair &&
                      row.SequenceEqual(before), $"F08 non-destructive preview {id}/{position}");
            }
        }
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
