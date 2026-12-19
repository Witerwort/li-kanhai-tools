using LiKanhaiTools;
using static RosterGridContracts.Kind;

internal static class RosterGridContracts
{
    internal enum Kind { Text, Choice, Number, Mask, Relations, VersionField, Derived, HeartField }

    public static void Run(Action<bool, string> check, bool trace)
    {
        var suite = new LayoutChecks(check, trace);
        VerifyOfficers(suite);
        VerifyTraits(suite);
        suite.Complete();
    }

    private static void VerifyOfficers(LayoutChecks suite)
    {
        Surname(suite);
        GivenName(suite);
        Courtesy(suite);
        Gender(suite);
        OfficerType(suite);
        Traits(suite);
        Doctrine(suite);
        Policy(suite);
        PolicyLevel(suite);
        Tactics(suite);
        Formation(suite);
        Portrait(suite);
        Affinity(suite);
        Birth(suite);
        Death(suite);
        Father(suite);
        Mother(suite);
        Spouse(suite);
        Likes(suite);
        Dislikes(suite);
        Oath(suite);
        Biography(suite);
        Bloodline(suite);
        ImportedAffinity(suite);
        Version(suite);
        DerivedType(suite);
        Debut(suite);
        Heart(suite);
        Family(suite);
        Status(suite);
        Force(suite);
        City(suite);
        Rank(suite);
        Loyalty(suite);
        OfficerPinyin(suite);
    }

    private static void VerifyTraits(LayoutChecks suite)
    {
        TraitName(suite);
        Condition1(suite);
        Condition2(suite);
        Parameter(suite);
        Effect1(suite);
        Value1(suite);
        Effect2(suite);
        Value2(suite);
        TraitType(suite);
        Extra1(suite);
        Extra2(suite);
        Flags(suite);
        Description(suite);
        ReadOnlyExtra(suite);
        TraitPinyin(suite);
    }

    internal static void Surname(LayoutChecks c) =>
        c.Officer("F09-053", "姓", 4, 0, 18, Text);
    internal static void GivenName(LayoutChecks c) =>
        c.Officer("F09-054", "名", 22, 18, 18, Text);
    internal static void Courtesy(LayoutChecks c) =>
        c.Officer("F09-055", "字", 40, 36, 18, Text);
    internal static void Gender(LayoutChecks c) =>
        c.Officer("F09-056", "性别", 60, 272, 1, Choice, 1);
    internal static void OfficerType(LayoutChecks c) =>
        c.Officer("F09-057", "人物类型", 150, 267, 1, Choice, 13);
    internal static void Traits(LayoutChecks c) =>
        c.Officer("F09-058", "个性", 115, 232, 2, Choice, 65535, 9);
    internal static void Doctrine(LayoutChecks c) =>
        c.Officer("F09-059", "主义", 147, 330, 1, Choice);
    internal static void Policy(LayoutChecks c) =>
        c.Officer("F09-060", "政策", 148, 264, 1, Choice);
    internal static void PolicyLevel(LayoutChecks c) =>
        c.Officer("F09-061", "施政等级", 149, 356, 1, Number, 6);
    internal static void Tactics(LayoutChecks c) =>
        c.Officer("F09-062", "战法", 137, 254, 1, Choice, 255, 10);
    internal static void Formation(LayoutChecks c) =>
        c.Officer("F09-063", "阵型", 133, 250, 4, Mask);
    internal static void Portrait(LayoutChecks c) =>
        c.Officer("F09-064", "头像资源 ID", 58, 204, 2, Number, 65535);
    internal static void Affinity(LayoutChecks c) =>
        c.Officer("F09-065", "相性", 77, 287, 1, Number, 149);
    internal static void Birth(LayoutChecks c) =>
        c.Officer("F09-066", "生年", 61, 275, 2, Number, 350, 1, 170);
    internal static void Death(LayoutChecks c) =>
        c.Officer("F09-067", "卒年", 63, 277, 2, Number, 350, 1, 239);
    internal static void Father(LayoutChecks c) =>
        c.Officer("F09-068", "父亲", 67, 282, 2, Choice, 65535);
    internal static void Mother(LayoutChecks c) =>
        c.Officer("F09-069", "母亲", 69, 284, 2, Choice, 65535);
    internal static void Spouse(LayoutChecks c) =>
        c.Officer("F09-070", "配偶", 71, 208, 2, Choice, 65535);
    internal static void Likes(LayoutChecks c) =>
        c.Officer("F09-071", "亲爱武将", 78, 288, 2, Relations, 65535, 8);
    internal static void Dislikes(LayoutChecks c) =>
        c.Officer("F09-072", "厌恶武将", 94, 304, 2, Relations, 65535, 8);
    internal static void Oath(LayoutChecks c) =>
        c.Officer("F09-073", "结义组编号", 73, 210, 2, Number, 6000);
    internal static void Biography(LayoutChecks c) =>
        c.Officer("F09-074", "列传", 151, null, 1002, Text);
    internal static void Bloodline(LayoutChecks c) =>
        c.Officer("F09-075", "家族／血缘组", 65, null, 2, Number, 65535);
    internal static void ImportedAffinity(LayoutChecks c) =>
        c.Officer("F09-076", "导入相性参考", 75, null, 2, Choice, 65535);
    internal static void Version(LayoutChecks c) =>
        c.Officer("F09-077", "记录格式版本", 2, null, 2, VersionField, 65535, 1, 4);
    internal static void DerivedType(LayoutChecks c) =>
        c.Officer("F09-078", "类型派生", null, 265, 1, Derived);
    internal static void Debut(LayoutChecks c) =>
        c.Officer("F09-079", "登场年", null, 273, 2, Number, 350);
    internal static void Heart(LayoutChecks c) =>
        c.Officer("F09-080", "内心", null, 332, 2, HeartField, 65535, 12);
    internal static void Family(LayoutChecks c) =>
        c.Officer("F09-081", "家族组", null, 280, 2, Number, 6000);
    internal static void Status(LayoutChecks c) =>
        c.Officer("F09-082", "身份码", null, 217, 1, Number, 9);
    internal static void Force(LayoutChecks c) =>
        c.Officer("F09-083", "所属势力 ID", null, 212, 1, Number);
    internal static void City(LayoutChecks c) =>
        c.Officer("F09-084", "所在城市 ID", null, 213, 2, Number, 65535);
    internal static void Rank(LayoutChecks c) =>
        c.Officer("F09-085", "官职 ID", null, 218, 1, Number);
    internal static void Loyalty(LayoutChecks c) =>
        c.Officer("F09-086", "忠诚字段", null, 219, 1, Number);
    internal static void OfficerPinyin(LayoutChecks c) =>
        c.Officer("F09-087", "拼音名", null, 54, 50, Text);
    internal static void TraitName(LayoutChecks c) =>
        c.Trait("F09-088", "名称", 3, 0, 12, 85);
    internal static void Condition1(LayoutChecks c) =>
        c.Trait("F09-089", "触发条件 1", 47, 148, 1, 180, TraitChoices.Condition);
    internal static void Condition2(LayoutChecks c) =>
        c.Trait("F09-090", "触发条件 2", 48, 149, 1, 180, TraitChoices.Condition);
    internal static void Parameter(LayoutChecks c) =>
        c.Trait("F09-091", "条件参数", null, 150, 2, 78);
    internal static void Effect1(LayoutChecks c) =>
        c.Trait("F09-092", "效果 1", 49, 152, 1, 215, TraitChoices.Effect);
    internal static void Value1(LayoutChecks c) =>
        c.Trait("F09-093", "数值 1", 50, 153, 2, 70);
    internal static void Effect2(LayoutChecks c) =>
        c.Trait("F09-094", "效果 2", 52, 155, 1, 215, TraitChoices.Effect);
    internal static void Value2(LayoutChecks c) =>
        c.Trait("F09-095", "数值 2", 53, 156, 2, 70);
    internal static void TraitType(LayoutChecks c) =>
        c.Trait("F09-096", "类型", null, 158, 1, 120, TraitChoices.Type);
    internal static void Extra1(LayoutChecks c) =>
        c.Trait("F09-097", "条件 1 扩展", 55, 160, 4, 94);
    internal static void Extra2(LayoutChecks c) =>
        c.Trait("F09-098", "条件 2 扩展", null, 164, 4, 94);
    internal static void Flags(LayoutChecks c) =>
        c.Trait("F09-099", "适用标志", null, 159, 1, 86, hex: true);
    internal static void Description(LayoutChecks c) =>
        c.Trait("F09-100", "说明", null, 44, 104, 300);
    internal static void ReadOnlyExtra(LayoutChecks c) =>
        c.Trait("F09-101", "条件 2 扩展（只读）", 59, null, 4, 145, locked: true);
    internal static void TraitPinyin(LayoutChecks c) =>
        c.Trait("F09-102", "拼音", 15, 12, 32, 160);
}
