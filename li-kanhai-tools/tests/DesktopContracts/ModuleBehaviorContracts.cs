using LiKanhaiTools;
using LiKanhaiTools.Native.Game;

internal static class ModuleBehaviorContracts
{
    private sealed record Entry(int Id, int Status, string Name, string City);

    public static void Run(Action<bool,string> check)
    {
        Traits(check);
        Forms(check);
        Filters(check);
    }

    private static void Traits(Action<bool,string> check)
    {
        byte[] data = [0x99, 0xAA, 0xFE, 0xED, 0x28, 0x86];
        void Set(object value, int size = 1, int bit = -1, bool hex = false, bool choice = false) =>
            RosterEdits.SetTrait(data, 1, size, "名称", bit, hex, choice, value,
                (copy, _, _, _) => { copy[0] = 0; throw new InvalidDataException("encoding"); });
        void Reject(Action write, string error)
        {
            var before = data.ToArray();
            try { write(); throw new Exception("accepted " + error); }
            catch (InvalidDataException ex) { check(ex.Message == error && data.SequenceEqual(before), "F08 " + error); }
        }
        Set(1, bit: 0);
        check(data[1] == 0xAB, "F08 set bit in mask");
        Set(0, bit: 7);
        check(data[1] == 0x2B, "F08 clear only high bit");
        Reject(() => Set(2, bit: 0), "标志只能为 0 或 1。");
        foreach (var value in new[] { " 0XF ", "F", "0f" })
        {
            Set(value, hex: true);
            check(data[1] == 15, "F08 hex " + value);
        }
        Reject(() => Set("100", hex: true), "适用标志须为两位十六进制数。");
        Set(255, choice: true);
        check(data[1] == 255, "F08 byte choice");
        Set("-32768", 2);
        check(data[1] == 0 && data[2] == 128, "F08 signed short");
        Reject(() => Set("32768", 2), "请输入 -32768 到 32767 的整数。");
        Set("2147483647", 4);
        check(BitConverter.ToInt32(data, 1) == int.MaxValue && data[0] == 0x99 && data[5] == 0x86, "F08 int and guard");
        Reject(() => Set("-2147483649", 4), "请输入 32 位有符号整数。");
        Reject(() => Set("  ", 3), "名称不能为空。");
        Reject(() => Set("汉", 3), "encoding");
    }

    private static void Forms(Action<bool,string> check)
    {
        foreach (var name in new[] { "父亲", "母亲", "配偶", "亲爱", "厌恶", "家族组", "结义组" })
            check(LiveOptions.ChoiceKind(name, "关系与内心", 1) == LiveChoiceKind.Officer, "F11 " + name);
        check(LiveOptions.ChoiceKind("性别", "关系与内心", 1) == LiveChoiceKind.Gender &&
            LiveOptions.ChoiceKind("未知", "关系与内心", 1) == LiveChoiceKind.Heart &&
            LiveOptions.ChoiceKind("未知", "关系与内心", 0) == LiveChoiceKind.None &&
            LiveOptions.ChoiceKind("未知", "其他", 1) == LiveChoiceKind.None, "F11 selector priority");
        var field = new OfficerInput<int>(1, "统率", "1", false, 1, 0, 255);
        var values = new Dictionary<int,string> { [1] = "1", [2] = "2" };
        check(new OfficerForm<int>([field, field], values, [], []).Error == "武将字段不完整，请重新读取武将。",
            "F11 duplicate field error");
        check(LiveRules.RecordError("名字", " ", true, false, 0, 2, null) == null &&
            LiveRules.RecordError("名字", " ", true, false, 1, 2, null) == "名字须填写 1–2 个字。", "F11 optional whitespace");
    }

    private static void Filters(Action<bool,string> check)
    {
        Entry[] rows = [new(9,6,"关羽","江陵"), new(8,7,"关平","成都"), new(7,8,"诸葛亮","成都"), new(6,9,"张飞","涪")];
        var list = new LiveListViewModel<Entry>(row => row.Id);
        void Match(string term, int category, int? selected, params int[] ids)
        {
            list.Officers(rows, term, category, 9, row => (row.Status, row.Name, row.City));
            check(list.Rows.Select(r => r.Id).SequenceEqual(ids) && list.Selected?.Id == selected &&
                rows.Length == 4, $"F11-043 {term} category {category}");
        }
        Match("", 0, 9, 9, 8, 7, 6);
        Match(" 关 ", 1, 9, 9);
        Match("0008", 2, null, 8);
        Match("成都", 3, null, 7);
        Match("张", 4, null, 6);
        Match("江陵", 4, null);
        var relation = new NativeGameReader.RelationshipReportRow(22,"赵云","洛阳","在仕",1,"刘备",1,"曹操");
        foreach (string key in new[] { "22", "赵", "洛阳", "刘备", " 曹操 ", "" })
            check(RelationshipReport.Matches(relation.SearchText, key), "F10-006 " + key);
        check(!RelationshipReport.Matches(relation.SearchText, "关羽"), "F10-006 no hit");
    }
}
