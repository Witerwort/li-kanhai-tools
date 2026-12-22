using LiKanhaiTools.Native.Records.Interaction;

internal static partial class QueryFilterContracts
{
    public static void Run(RecordTable forces, RecordTable officers, RecordTable battles,
        RecordTable detail, RecordTable siege, RecordTable cities, RecordTable harm)
    {
        // Each pair names the expected index in the visible row and an independent lookup value.
        Probe("F03-066", forces, (0,"曹操军"), (1,"曹操"), (2,"丞相"), (3,1), (4,2), (5,"存续"), (6,"曹丕"));
        Probe("F03-067", officers, (1,"赵云"), (2,"刘备军"), (3,"牙门将军"), (4,1), (5,"在仕"));
        Probe("F03-068", battles, (1,"赵云"), (2,30), (3,30), (4,1), (4,"张飞"), (6,1), (6,"吕布"),
            (7,2), (7,"关羽"), (8,1), (9,1), (10,1), (11,1));
        Probe("F03-069", detail, (1,"单挑"), (2,"洛阳"), (3,"赵云"), (4,"张飞"));
        Probe("F03-070", siege, (1,"洛阳"), (2,"赵云"), (3,"张飞"), (4,"曹操军"), (5,"刘备军"), (6,"吕布"));
        Probe("F03-071", cities, (0,"洛阳"), (1,"刘备军"), (2,1), (3,"曹操军"));
        Probe("F03-072", harm, (0,"壶关"), (1,50), (2,20), (3,10), (4,2));
        var state = new RecordFilterState();
        if (detail.Filters[0].Choices is not { } options ||
            !options.SequenceEqual(BattleEventContracts.Types)) throw new Exception("F03-069 choices");
        foreach (var (name, count) in new[] { ("单挑",2), ("抓捕",4), ("攻城",2), ("死亡",2), ("全部",10) })
        {
            state.SetChoice(0, name);
            if (RecordTableModel.Filter(detail, state).Count != count) throw new Exception("F03-069 " + name);
        }
        state.SetChoice(0, "单挑");
        state.SetText(2, "赵云");
        state.SetText(3, "张飞");
        var found = RecordTableModel.Filter(detail, state);
        if (found.Count != 1 || detail.Rows[found[0]].Texts[0].Length == 0 ||
            !detail.Rows[found[0]].Texts[5].Contains("赵云 胜 张飞")) throw new Exception("F03-069 combined");
        Console.WriteLine("PASS F03-069 choices, combined result and details");
    }

    private static void Probe(string id, RecordTable table, params (int Column, object Value)[] samples)
    {
        int expectedFilters = id switch { "F03-068" => 26, "F03-069" => 5, _ => samples.Length };
        if (table.Filters.Count != expectedFilters || RecordTableModel.Filter(table, new()).Count != table.Rows.Count)
            throw new Exception(id + " empty filters");
        for (int i = 0; i < samples.Length; i++)
        {
            var (column, value) = samples[i];
            var spec = table.Filters[i];
            var state = new RecordFilterState();
            if (spec.Column != column) throw new Exception($"{id} column {i}");
            if (value is int number)
            {
                state.SetLow(i, number.ToString());
                state.SetHigh(i, number.ToString());
            }
            else if (spec.Kind == RecordFilterKind.Choice) state.SetChoice(i, (string)value);
            else state.SetText(i, (string)value);
            var hits = RecordTableModel.Filter(table, state);
            if (hits.Count == 0) throw new Exception($"{id} filter {i}");
            if (value is string text && hits.Any(hit => !table.Rows[hit].Texts[column].Contains(text)))
                throw new Exception($"{id} wrong text match {i}");
            if (value is int expected)
            {
                foreach (var hit in hits)
                {
                    var row = table.Rows[hit];
                    object actual = row.Numbers.ElementAtOrDefault(column) ?? row.Texts[column];
                    if (Convert.ToInt64(actual) != expected) throw new Exception($"{id} wrong numeric match {i}");
                }
                state.SetLow(i, "9999999");
                state.SetHigh(i, "9999999");
            }
            else if (spec.Kind == RecordFilterKind.Choice) state.SetChoice(i, "不存在");
            else state.SetText(i, "不存在");
            if (RecordTableModel.Filter(table, state).Count != 0) throw new Exception($"{id} stale filter {i}");
        }
        Console.WriteLine($"PASS {id} {samples.Length} filters");
    }
}
