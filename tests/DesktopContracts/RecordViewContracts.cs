using LiKanhaiTools;
using LiKanhaiTools.Native.Records.Interaction;

internal static class RecordViewContracts
{
    public static void Run(Action<bool,string> check)
    {
        var view = new RecordTableViewModel(true);
        RecordFilterSpec[] fields = [new(0, RecordFilterKind.Text, "姓名"), new(1, RecordFilterKind.NumberRange, "攻城")];
        RecordTable Page(int count) => new(["姓名","攻城"], fields, Enumerable.Range(0, count)
            .Select(i => new RecordRow { Texts = [$"R{i:D3}", i.ToString()], Numbers = [null, i] }).ToArray());
        view.Load(Page(201), false);
        check(view.Rows().Count == 201 && view.ShowPager && view.Pages.PageSize == 0, "F03-063 all");
        foreach (var size in new[] { 50,100,200 })
        {
            view.Pages.PageSize = size;
            check(view.Rows().Count == size && view.Pages.HasNext, "F03-063 page size");
            view.Pages.Move(1);
            check(view.Rows(false)[0].Texts[0] == $"R{size:D3}" && view.Pages.HasPrevious, "F03-063 next");
            view.Pages.Move(-1);
            check(view.Rows(false)[0].Texts[0] == "R000", "F03-063 previous");
        }
        view.Pages.Move(1);
        view.Sort(1);
        check(view.Rows().Count == 200 && view.Pages.Page == 0, "F03-063 sorted");
        view.Pages.Move(1);
        view.Filters.SetText(0,"R");
        check(view.Rows().Count == 200 && view.Pages.Page == 0, "F03-063 filtered");
        view.Pages.Move(1);
        check(view.Load(Page(7),true) && view.Rows(false).Count == 7 && view.Pages.Page == 0 && view.ShowPager,
            "F03-063 clamp");
        view.Pages.PageSize = 0;
        check(view.Rows().Count == 7 && !view.ShowPager, "F03-063 no pages");

        RecordRow Row(string name, string value, long? number) => new() { Texts = [name,value], Numbers = [null,number] };
        RecordRow[] rows = [Row("赵云", "2", 2), Row("关羽", "0", 0), Row("Ab", "10", 10),
            Row("甲","-",null), Row("乙","—",null), Row("丙","",null)];
        var table = new RecordTable(["武将","攻城"], fields, rows);
        view.Load(table, false);
        check(view.Active.SequenceEqual([0]), "F03-075 first field");
        foreach (var query in new[] { "赵云,关羽", "赵云，关羽", "赵云 关羽" })
        {
            view.Filters.SetText(0,query);
            check(view.Rows().SequenceEqual(rows.Take(2)), "F03-073 terms");
        }
        view.AddFilter(1);
        view.Filters.SetLow(1,"1");
        check(view.Active.SequenceEqual([0,1]) && view.Rows().Single() == rows[0], "F03-075 combined");
        view.RemoveFilter(1);
        check(view.Active.SequenceEqual([0]) && view.Rows().Count == 2, "F03-075 remove");
        view.Filters.SetText(0,"ab");
        check(view.Rows().Count == 0, "F03-073 case");
        view.AddFilter(1);
        view.ResetFilters();
        check(view.Active.SequenceEqual([0]) && view.Rows().Count == 6, "F03-075 reset");
        view.AddFilter(1);
        view.Filters.SetLow(1,"2");
        check(view.Rows().SequenceEqual([rows[0],rows[2]]), "F03-074 minimum");
        view.Filters.SetHigh(1,"2");
        check(view.Rows().Single() == rows[0], "F03-074 inclusive");
        view.Filters.SetLow(1,"bad");
        check(view.Rows().SequenceEqual(rows.Take(2)), "F03-074 upper and invalid lower");
        view.Filters.SetHigh(1,"?");
        check(view.Rows().Count == 6, "F03-074 invalid upper");
        var choices = new RecordTable(["武将","攻城"], [new(0, RecordFilterKind.Choice,"武将",["全部","赵云"])], rows);
        var state = new RecordFilterState();
        state.SetChoice(0,"赵云");
        check(RecordTableModel.Filter(choices,state).SequenceEqual([0]), "F03-074 choice");
        state.SetChoice(0,"全部");
        check(RecordTableModel.Filter(choices,state).Count == 6, "F03-074 first choice");

        view.ResetFilters();
        view.Sort(1);
        check(!view.Descending && view.Rows().Take(3).SequenceEqual([rows[1],rows[0],rows[2]]), "F03-076 ascending");
        view.Sort(1);
        check(view.Descending && view.Rows().Take(3).SequenceEqual([rows[2],rows[0],rows[1]]), "F03-076 descending");
        check(view.Load(table,true) && view.Descending, "F03-076 preserve");
        view.Sort(0);
        check(!view.Descending, "F03-076 new column");
        view.Sort(0);
        check(!view.Load(new RecordTable(["改名","攻城"],fields,rows),true) && !view.Descending, "F03-076 columns");
        view.Sort(0);
        view.Sort(0);
        check(!view.Load(table,true), "F03-076 restore original columns");
        view.Sort(0);
        view.Sort(0);
        check(!view.Load(choices,true) && !view.Descending, "F03-076 filters");
        view.Filters.SetChoice(0, "赵云");
        view.Sort(0);
        view.Sort(0);
        check(view.Load(choices, true) && view.Rows().Single() == rows[0] && view.Descending,
            "F03 selection and order survive same schema");
        view.Clear();
        check(view.Active.Count == 0 && !view.Descending && view.Pages.Total == 0 && view.Rows().Count == 0,
            "F03 clear removes visible state");
        check(!view.Load(choices, true) && view.Filters.Choice(0) == "全部" && view.Rows().Count == rows.Length,
            "F03 reload after clear starts from first choice");
        var expanded = new RecordTableViewModel(false);
        expanded.Load(table, false);
        expanded.Filters.SetText(0, "赵云");
        expanded.Filters.SetLow(1, "2");
        expanded.Filters.SetHigh(1, "2");
        check(expanded.Rows().Single() == rows[0], "F03 expanded filters intersect");
        expanded.ResetFilters();
        check(expanded.Rows().SequenceEqual(rows) && expanded.Filters.Text(0) == "" &&
            expanded.Filters.Low(1) == "" && expanded.Filters.High(1) == "", "F03 expanded reset");
        Console.WriteLine("PASS F03-063 F03-073 F03-074 F03-075 F03-076 record views");
    }
}
