using LiKanhaiTools;

internal static class RosterPolicyContracts
{
    private sealed record Item(int Id, string Name);

    private sealed record QueryRow(int Id, string? Name);

    // The shared query supports paging. The officer page itself displays one continuous list.
    private static void CheckQuery(Action<bool, string> check)
    {
        QueryRow[] rows = [new(8, "甲"), new(4, null), new(2, "甲"), new(6, null), new(7, "甲")];
        var query = new ListQuery<QueryRow> { PageSize = 2 };
        IReadOnlyList<QueryRow> Read(QueryRow[] data) =>
            query.Apply(data, sort: items => items.OrderBy(row => row.Name, StringComparer.Ordinal));
        check(Read(rows).SequenceEqual([rows[1], rows[3]]) && query.Total == 5 && query.Pages == 3 &&
            !query.HasPrevious && query.HasNext, "shared query nullable keys preserve input order");
        query.Move(1);
        check(Read(rows).SequenceEqual([rows[0], rows[2]]) && query.Page == 1,
            "shared query ties in source order");
        query.Move(1);
        int restore = Read(rows).Single().Id;
        check(restore == 7 && query.HasPrevious && !query.HasNext, "shared query last partial page");
        QueryRow[] changed = [new(7, "甲"), new(2, "甲")];
        var list = new RosterListViewModel<QueryRow>(row => row.Id, row => row.Name ?? "");
        list.Officers(Read(changed), null, restore);
        check(query.Page == 0 && query.Pages == 1 && ReferenceEquals(list.Selected, changed[0]),
            "shared query clamps page and roster restores by ID");
        list.Officers(Read([]), null, restore);
        check(query.Pages == 0 && query.Page == 0 && list.Selected is null && list.Rows.Count == 0,
            "shared query and roster clear stale selection");
    }
    private static void CheckLists(Action<bool, string> check)
    {
        Item[] entries = [new(30, "甲"), new(2, "乙"), new(9, "甲")];
        var list = new RosterListViewModel<Item>(r => r.Id, r => $"{r.Id:D4}  {r.Name}");
        list.Officers(entries, " 甲 ", null);
        check(list.Rows.SequenceEqual([entries[0], entries[2]]) && list.Selected == entries[0],
            "F09 filtered source order");
        list.Officers(entries, "0002", 30);
        check(list.Rows.Single() == entries[1] && list.Selected is null, "F09 hidden restore ID");
        var reloaded = entries.Reverse().Select(r => r with { Name = r.Name + "新" }).ToArray();
        list.Officers(reloaded, "", 30);
        check(ReferenceEquals(list.Selected, reloaded[2]), "F09 restore by ID after reorder");
        list.Traits(entries, "甲", 9, 2, null);
        check(list.Rows.SequenceEqual(entries) && list.Selected == entries[2], "F08 keep selected and draft");
        list.Traits(entries, "0009", 30, null, null);
        check(list.Rows.Single() == entries[2] && list.Selected == entries[2], "F08 first visible");
        list.Traits(entries, "0009", 9, null, 2);
        check(list.Selected is null, "F08 do not substitute hidden restored row");
        var selected = new RelationSelection([0, 30, 2, 30], 2, false);
        check(selected.Snapshot().SequenceEqual([30, 2]) && !selected.Matches(0, "无", "") &&
            selected.Matches(2, "乙", "0002") && selected.Matches(30, "甲", "甲"), "F09 relation search");
        check(selected.TrySet(2, true) && !selected.TrySet(9, true) && selected.TrySet(30, false) &&
            selected.TrySet(9, true) && selected.Snapshot().SequenceEqual([2, 9]), "F09 relation capacity and order");
        bool Match(int id, string term) => selected.Matches(id, entries.Single(row => row.Id == id).Name, term);
        check(Match(9, "甲") && !Match(2, "甲") && selected.Contains(2) &&
            !Match(9, "0002") && Match(2, "0002") && selected.Snapshot().SequenceEqual([2, 9]),
            "F09 relation search preserves hidden choices and order");
        var zero = new RelationSelection([], 1, true);
        check(zero.Matches(0, "无", "0000") && zero.TrySet(0, true) && !zero.TrySet(2, true),
            "F09 explicit zero counts toward limit");
    }

    public static Task Run(Action<bool, string> check)
    {
        CheckQuery(check);
        CheckLists(check);
        static bool Reject(Action apply)
        {
            try { apply(); }
            catch (InvalidDataException) { return true; }
            return false;
        }
        var old = new TraitLayout(false, 256, 0x94);
        var modern = new TraitLayout(false, 259, 0x94);
        var custom = new TraitLayout(true, 259, 0x94);
        check(!old.AllowsCondition(50) && modern.AllowsCondition(50) && !custom.AllowsCondition(50) &&
            !modern.AllowsCondition(-1) && !modern.AllowsCondition(51), "R1 condition versions");
        check(old["名称"].Offset == 0 && old["条件 1 扩展"].Offset == 0xa0 && old.Has("适用标志") &&
            old["效果 1"].Offset == 0x98 && old["条件参数"].Size == 2, "R1 fixed layout");
        check(custom["名称"].Offset == 3 && custom["条件 1 扩展"].Offset == 55 && !custom.Has("适用标志") &&
            custom["条件 2 扩展（只读）"].ReadOnlyReason != null && custom["条件 2 扩展（只读）"].Offset == 59,
            "R1 custom layout");
        byte[] traitData = new byte[200];
        bool Set(int id, int value) => old.Set(traitData, 0, id, old["触发条件 1"],
            value, (int)traitData[0x94], [1, 50, 255], (_, _, _, _) => throw new InvalidOperationException());
        check(!Set(0, 1) && Reject(() => Set(1, 50)) && Reject(() => Set(1, 255)) &&
            traitData[0x94] == 0, "R1 protected zero and unsupported choices");
        traitData[0x94] = 50;
        check(!Set(1, 50) && traitData[0x94] == 50 && Set(1, 1) && traitData[0x94] == 1,
            "R1 retained old value until valid change");
        var officer = new OfficerLayout(true, 12, true);
        var existing = new OfficerLayout(true, 12, false);
        var scenario = new OfficerLayout(false, 12, false);
        check(officer["记录格式版本"] is {DefaultValue:4, ReadOnly:true, Offset:14} && officer["姓"].Required &&
            officer["生年"].DefaultValue == 170 && officer["卒年"].DefaultValue == 239 &&
            !existing["姓"].Required && existing["生年"].DefaultValue == null, "R3 defaults");
        check(!officer.Has("登场年") && scenario.Has("登场年") && !scenario.Has("列传") &&
            scenario["相性"].Max == 149 && scenario["施政等级"].Max == 6 && scenario["身份码"].Max == 9,
            "R3 source-specific limits");
        check(officer["个性"].Count == 9 && officer["个性"].Slot(8) == 12 + 0x73 + 16 &&
            scenario["战法"].Count == 10 && scenario["战法"].Slot(9) == 12 + 0xfe + 9 &&
            officer["亲爱武将"].Count == 8 && scenario["厌恶武将"].Count == 8, "R4 slot counts");
        var roster = new byte[20];
        RosterEdits.Relations(2, [], [1,2,3,4,5,6,7,8], 8)(roster);
        var previous = roster.ToArray();
        check(roster[2] == 1 && roster[16] == 8 && Reject(() => RosterEdits.Relations(2, [], [1,2,3,4,5,6,7,8,9], 8)(roster))
            && previous.SequenceEqual(roster), "R4 ninth relation rejected without mutation");
        foreach (int id in new[]{ 0, 3000, 3151 })
            check(Reject(() => RosterEdits.NewOfficer(2, id)(roster)) && previous.SequenceEqual(roster),
                "R4 invalid new ID " + id);
        foreach (int id in new[]{ 3001, 3150 })
        {
            RosterEdits.NewOfficer(2, id)(roster);
            check(BitConverter.ToUInt16(roster, 2) == id && BitConverter.ToUInt16(roster, 4) == 4,
                "R4 valid ID " + id);
        }
        const uint originalBits = 0x80000001;
        check(RosterEdits.InitialFormations(originalBits, true) == 2 &&
            RosterEdits.InitialFormations(originalBits, false) == 0, "R4 new default");
        RosterEdits.Formations(0, originalBits, RosterEdits.FormationBit(9))(roster);
        check(BitConverter.ToUInt32(roster) == originalBits + 1024 &&
            Reject(() => RosterEdits.FormationBit(-1)) && Reject(() => RosterEdits.FormationBit(10)), "R4 hidden flags");
        check(Enumerable.Range(1, 5).Select(i => RosterEdits.HeartValue(i, 100)).SequenceEqual([-20,-10,0,10,20]) &&
            RosterEdits.HeartValue(null, -99) == -99 && Reject(() => RosterEdits.HeartValue(0, 0)) &&
            Reject(() => RosterEdits.HeartValue(6, 0)), "R5 unknown grades");
        var heart = RosterEdits.HeartDefaults();
        int[]? recorded = null;
        byte[] Store(byte[] bytes, int id, int[] levels) { recorded = levels; return bytes; }
        check(Reject(() => RosterEdits.Heart(true, 0, null, heart, 0, Store)(roster)) &&
            Reject(() => RosterEdits.Heart(true, 3, null, heart, 3001, Store)(roster)) && recorded == null,
            "R5 invalid heart");
        RosterEdits.Heart(true, 2, null, heart, 3001, Store)(roster);
        check(recorded != null && recorded[3..6].SequenceEqual([0,0,20]) && heart[3..6].SequenceEqual([20,0,0]),
            "R5 exclusive material");
        string shared = Path.Combine("A", "fixdataex.s14");
        string other = Path.Combine("B", "fixdataex.s14");
        check(RosterCommands.ScenarioPath(shared, null, null) == Path.Combine("A","scedaex01.s14") &&
            RosterCommands.ScenarioPath(shared, shared, "chosen") == "chosen" &&
            RosterCommands.ScenarioPath(other, shared, "chosen") == Path.Combine("B","scedaex01.s14"), "R5 source path");
        var fallback = RosterResources.Policies([1,2]).ToArray();
        check(fallback.Length == 121 && fallback[0] == (0,"无") && fallback[120] == (120,"政策 120") &&
            RosterResources.Tactic([], -1) == null && RosterResources.Tactic([], 999) == null,
            "R5 invalid resource fallback");

        var draft = new TraitDraft();
        byte[] original = new byte[63];
        draft.Reset(original);
        draft.Create(0, 256);
        var edits = new RosterEdits();
        int writes = 0, reads = 0, notifications = 0;
        string? Commit(bool fail) => edits.CommitTrait(draft, original, 256, "新建", () => {}, _ =>
        {
            if (fail) throw new IOException("写失败");
            writes++;
        }, () => { reads++; return "读失败"; }, () => notifications++);
        check(Commit(true) == "写失败" && draft.Changed(original) && writes + reads + notifications == 0 && !edits.IsBusy,
            "R2 failure preserves draft");
        check(Commit(false)?.Contains("已保存") == true && writes == 1 && reads == 1 && notifications == 1,
            "R2 committed read failure");
        draft.Buffer[0] = 12;
        Commit(false);
        check(writes == 1 && reads == 1 && notifications == 1, "R6 no replay");
        var save = new RosterEdits();
        string? Save(bool fail) => save.CommitOfficer(roster, [bytes => bytes[1] = 88], null, () => {}, bytes =>
        {
            if (fail) throw new IOException("写失败");
            writes++;
        }, () => throw new IOException("刷新中断"));
        check(Save(true) == "写失败" && writes == 1 && roster[1] != 88 && !save.IsBusy, "R6 officer draft retained");
        check(Save(false)?.Contains("已保存") == true && Save(false)?.Contains("已保存") == true &&
            writes == 2 && roster[1] != 88, "R6 no duplicate officer write");
        return Task.CompletedTask;
    }
}

