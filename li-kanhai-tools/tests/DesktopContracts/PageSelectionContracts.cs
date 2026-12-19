using LiKanhaiTools;
using LiKanhaiTools.Native.Records;

internal static class PageSelectionContracts
{
    public static async Task Run(Action<bool, string> check)
    {
        var campaign = new RecordCampaign(1, "A", null);
        check(RecordViewModel.SelectedCampaignName(campaign, " B ") == "A" &&
            RecordViewModel.SelectedCampaignName(null, " B ") == "B", "F03 campaign precedence");
        var vm = new RecordReadFixture().Vm;
        var first = vm.Requests.Begin("fake");
        check(!vm.EditCampaignText(true, null, "B") && !vm.EditCampaignText(false, campaign, "A") &&
            vm.Requests.Current(first), "F03 binding and echo preserve request");
        foreach (string text in new[] { "a", "A ", "B" })
        {
            var request = vm.Requests.Begin("fake");
            check(vm.EditCampaignText(false, campaign, text) && !vm.Requests.Current(request),
                "F03 actual edit invalidates " + text);
        }
        check(vm.EditCampaignText(false, null, "A"), "F03 typed text without selection");
        await vm.CloseAsync(() => { }, () => Task.CompletedTask);
        check(!vm.EditCampaignText(false, campaign, "B"), "F03 closed ignores edit");
        foreach (string valid in new[] { "[0,0,0]", "[-0,0.0,0E3]" })
            check(!MapViewModel.RequiresConfirmation(valid), "F07 clean " + valid);
        foreach (string? invalid in new string?[] { null, "", "null", "false", "0", "{}", "[0,0]", "[0,0,0,0]",
            "[0,0,]", "[false,0,0]", "[0,\"0\",0]", "[0,0,null]", "[1,0,0]", "[0,-1,0]", "[0,0,1e-400]" })
            check(MapViewModel.RequiresConfirmation(invalid), "F07 confirm " + invalid);
        Trait(check);
        Export(check);
        Console.WriteLine("PASS F02 F03 F07 F08 page selection");
    }

    private sealed class Row(int id, string name)
    {
        public int Id => id;
        public string Name { get; set; } = name;
    }

    private static void Trait(Action<bool, string> check)
    {
        var list = new RosterListViewModel<Row>(row => row.Id, row => row.Name);
        var edits = new RosterEdits();
        var draft = new TraitDraft();
        byte[] original = new byte[63];
        draft.Reset(original);
        var rows = new List<Row> { new(42, "已有") };
        var pending = list.StageTrait(() => RosterEdits.CreateTrait(draft, true,
            () => new Row(256, ""), entry => (0, entry.Id)), rows.Add);
        rows.Reverse();
        var again = list.StageTrait(() => throw new Exception("duplicate"), rows.Add);
        check(ReferenceEquals(again, pending) && ReferenceEquals(rows[0], pending) && rows.Count == 2,
            "F08 reuse pending row after internal reorder");
        int writes = 0;
        string? Commit() => edits.CommitTrait(draft, original, list.PendingTrait?.Id, list.PendingTrait?.Name,
            () => { }, _ => writes++, () => null, () => { });
        check(Commit() == "请给新建个性填写名称。" && writes == 0 && draft.Changed(original),
            "F08 blank name cannot borrow last name");
        pending.Name = "新建";
        check(Commit()?.Contains("0256「新建」") == true && writes == 1, "F08 pending name and id stay together");
        list.ClearPendingTrait();
        check(list.PendingTrait is null, "F08 reset pending row");
    }

    private static void Export(Action<bool, string> check)
    {
        var feed = new BiliViewModel();
        check(!feed.CanExport, "F02 empty feed");
        feed.Add(new("1", "甲", "旧"));
        feed.Filter("新增");
        check(feed.CanExport && feed.Visible.Count == 0, "F02 hidden messages remain exportable");
        feed.Add(new("2", "乙", "新增"));
        int calls = 0;
        int count = feed.ExportCsv("fake", (path, rows) =>
        {
            calls++;
            check(path == "fake" && rows.SequenceEqual([("1", "甲", "旧"), ("2", "乙", "新增")]),
                "F02 export all after selection");
        });
        check(calls == 1 && count == 2, "F02 export count");
    }
}
