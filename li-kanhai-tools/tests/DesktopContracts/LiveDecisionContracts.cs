using LiKanhaiTools;

internal static class LiveDecisionContracts
{
    private sealed class Session : ILiveSession<int>
    {
        public int Writes;
        public TaskCompletionSource<int> Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<T> ReadAsync<T>(int processId, Func<int,T> read) => throw new NotSupportedException();
        public Task<T> ForGameAsync<T>(string path, bool writable, Func<int,T> apply) => throw new NotSupportedException();
        public async Task<T> WriteAsync<T>(int processId, Func<int,T> write)
        {
            if (processId != 101) throw new InvalidOperationException("Unexpected source");
            Writes++;
            return write(await Gate.Task);
        }
    }

    public static async Task Run(Action<bool, string> check)
    {
        var field = new OfficerInput<int>(1, "统率", "300", false, 1, 0, 255);
        var fields = new Dictionary<int,string> { [1] = "300" };
        int[] selected = [1, 10];
        OfficerForm<int> Form(params int[] bits) => new([field], fields, bits, [1, 10]);
        check(Form(selected) is {Error:null, Dirty:false}, "L2 historical outlier unchanged");
        check(Form(10) is {Error:null, Dirty:true}, "L3 formation dirty");
        check(Form(0).Error != null && Form(11).Error != null && Form(1, 1).Error != null, "L1 invalid formation bits");
        check(LiveRules.HasAllFormations(Enumerable.Range(1, 10).Reverse()) &&
            !LiveRules.HasAllFormations(Enumerable.Range(1, 9)) &&
            !LiveRules.HasAllFormations(Enumerable.Range(0, 10)), "L1 require all formation controls");
        fields[1] = "256";
        check(Form().Error?.Contains("255") == true, "L2 changed invalid");
        fields.Clear();
        check(Form().Error != null, "L1 missing");
        fields[2] = "1";
        check(Form().Error != null, "L1 substituted");
        fields.Clear();
        fields[1] = "255";
        var frozen = Form(selected);
        check(frozen is {Dirty:true, Error:null}, "L2 max");

        bool Can(int state, int? city, int? force, bool dirty = false, bool available = true) =>
            LiveRules.ValidatePlacement(state, available, city, force, dirty, [1, 2],
                [(0, 1), (1, 1), (46, 2), (47, 2), (2, 3)]) is null;
        check(Can(7, 1, 1) && Can(4, 46, 2) && Can(9, 1, 0), "L3 valid placement");
        check(!Can(4, 1, 0) && !Can(7, 1, 2) && !Can(7, 2, 3), "L3 ownership");
        check(!Can(1, 1, 1) && !Can(7, null, 1) && !Can(9, 1, null) && !Can(7, 1, 1, true) &&
            !Can(4, 1, 1, available:false), "L3 state and dirty");
        check(!Can(7, 0, 1) && !Can(7, 47, 2) && !Can(7, 3, 1), "L3 city bounds");

        var record = new RecordInput("资金", "99", true, false, false, 1, 10, [1, 10]);
        var label = new RecordInput("标签", "甲", false, true, false, 1, 2, null);
        var values = new Dictionary<string, string> { ["资金"] = "99" };
        RecordForm Entry() => new([record, label], values);
        check(Entry().Error == null, "L5 old unknown choice");
        values["资金"] = "2";
        check(Entry().Error != null, "L5 invalid choice");
        values["资金"] = "10";
        var entry = Entry();
        check(entry.Error == null, "L5 valid choice");
        values["标签"] = "乙";
        check(Entry().Error != null, "L5 read-only injection");
        values.Clear();
        check(Entry().Error != null, "L5 missing value");
        values["其他"] = "10";
        check(Entry().Error != null, "L5 unknown key");
        values.Clear();
        values["资金"] = "10";
        check(new RecordForm([record, record], values).Error != null, "L5 duplicate schema");
        check(new RecordForm([record, label with { Name = "资金" }], values).Error != null, "L5 ambiguous key");
        LiveRecordRuleContracts.Run(check);

        var session = new Session();
        var errors = new List<string>();
        var published = new List<int>();
        var commands = new LiveCommands<int>(session, _ => {}, errors.Add);
        var officer = new OfficerTarget<string>(1, "A");
        var recordTarget = new RecordTarget<string>(1, "Global", 11);
        check(LiveRules.CanReadOfficer(true, 101, 101, true, true) &&
            !LiveRules.CanReadOfficer(true, null, 101, true, true) &&
            !LiveRules.CanReadOfficer(true, 102, 101, true, true) &&
            !LiveRules.CanReadOfficer(false, 101, 101, true, true) &&
            !LiveRules.CanReadOfficer(true, 101, 101, false, true) &&
            !LiveRules.CanReadOfficer(true, 101, 101, true, false), "L1 officer source and membership");
        check(!LiveRules.CanEditOfficer(false, true, officer, officer) &&
            !LiveRules.CanEditOfficer(true, false, officer, officer), "L1 reject replaced snapshot");
        check(!LiveRules.CanEditRecord(false, "Global", recordTarget, true, true) &&
            !LiveRules.CanEditRecord(true, "Global", recordTarget, false, true) &&
            !LiveRules.CanEditRecord(true, "Global", recordTarget, true, false), "L5 inactive record");
        OfficerTarget<string>[] wrongOfficers = [officer with { Id = 2 }, officer with { Battle = "B" }];
        RecordTarget<string>[] wrongRows = [recordTarget with { Category = "City" },
            recordTarget with { Id = 2 }, recordTarget with { Identity = 12 }];
        session.Gate.SetResult(1);
        foreach (var wrong in wrongOfficers)
        {
            bool ok = await commands.WriteVerifiedAsync(101, n => n,
                () => LiveRules.CanEditOfficer(true, true, officer, wrong), officer, _ => officer, published.Add);
            check(!ok && session.Writes == 0 && published.Count == 0, "L1 reject wrong snapshot before write");
        }
        check(!await commands.WriteVerifiedAsync(101, n => n,
            () => LiveRules.CanEditRecord(true, "City", recordTarget, true, true),
            recordTarget, _ => recordTarget, published.Add) && session.Writes == 0, "L5 wrong active category");
        foreach (var wrong in wrongOfficers)
        {
            bool ok = await commands.WriteVerifiedAsync(101, n => n,
                () => LiveRules.CanEditOfficer(true, true, officer, officer), officer, _ => wrong, published.Add);
            check(!ok && published.Count == 0 && !commands.IsBusy, "L4 wrong officer identity");
        }
        foreach (var wrong in wrongRows)
        {
            bool ok = await commands.WriteVerifiedAsync(101, n => n,
                () => LiveRules.CanEditRecord(true, "Global", recordTarget, true, true),
                recordTarget, _ => wrong, published.Add);
            check(!ok && published.Count == 0 && !commands.IsBusy, "L4 wrong record identity");
        }
        check(session.Writes == 5 && errors.Count == 5 && errors.All(error => error.Contains("身份不符")),
            "L4 each mismatch reports once");
        session.Writes = 0;
        session.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        errors.Clear();
        bool captured = false;
        Task<bool> Write() => commands.WriteVerifiedAsync(101, result =>
        {
            captured = frozen.Values[1] == "255" && frozen.Formations.SequenceEqual([1, 10]) &&
                entry.Values["资金"] == "10";
            return result;
        }, () => true, officer, result => new OfficerTarget<string>(result, "A"), published.Add);
        var pending = Write();
        fields.Clear();
        selected[0] = 2;
        values.Clear();
        check(commands.IsBusy && !await Write() && session.Writes == 1, "L6 no duplicate");
        session.Gate.SetResult(2);
        check(!await pending && captured && published.Count == 0 && errors.Single().Contains("身份不符") &&
            !commands.IsBusy, "L1 L4 frozen values and mismatched identity");
        session.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pending = Write();
        commands.Invalidate();
        session.Gate.SetException(new IOException("late"));
        check(!await pending && errors.Count == 1 && published.Count == 0 && !commands.IsBusy, "L6 late failure");
        session.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Gate.SetResult(1);
        check(await Write() && captured && published.SequenceEqual([1]) && session.Writes == 3 &&
            !commands.IsBusy, "L6 recover");
    }
}

