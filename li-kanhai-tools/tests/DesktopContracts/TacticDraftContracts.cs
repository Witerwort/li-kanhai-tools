using LiKanhaiTools;

internal static class TacticDraftContracts
{
    public static async Task Run(Action<bool,string> check)
    {
        var initial = TacticViewModel.InitialFields();
        check(initial is { Category: 5, Ability: 2, Effect1Id: 17, Effect2Id: 23,
            Effect1Range: 1, Effect2Range: 1 }, "T1 initial editor");
        var empty = TacticViewModel.BuildDraft(new());
        check(empty is { SlotId: 0, BaseTacticId: 0, Name: "", Pinyin: "", Category: 5, Ability: 2,
            CanTargetBase: false }, "T1 missing fields");
        check(empty is { Effect1Id: 0, Effect2Id: 0, Effect1Value: 32, Effect2Value: 16,
            Effect1Range: 0, Effect2Range: 0, Effect1Duration: 0, Effect2Duration: 0 }, "T1 empty effects");
        var fields = new TacticFields(185, 49, "  首 次测试名  ", "  Ab c  ", 0, 0, true,
            new(5, 9.5, 63.5, 1), new(6, 16.49, 8.5, 2));
        var draft = TacticViewModel.BuildDraft(fields);
        check(draft is { SlotId: 185, BaseTacticId: 49, Name: "首 次测试名", Pinyin: "Ab c", Category: 0,
            Ability: 0, CanTargetBase: true }, "T2 trim only; explicit zeros");
        check(draft is { Effect1Id: 5, Effect1Value: 10, Effect1Duration: 64, Effect1Range: 1,
            Effect2Id: 6, Effect2Value: 16, Effect2Duration: 9, Effect2Range: 2 }, "T3 independent effects");
        check(fields.First.Summary.Contains("63天") && !fields.First.Summary.Contains("64天") &&
            default(TacticEffectInput).Summary == "无", "T2 summary cap");
        foreach (var (value, first, second, days) in new (double?,int,int,int)[]
        {
            (null, 32, 16, 0), (double.NaN, 32, 16, 0), (-100, 0, 0, 0), (0, 0, 0, 0),
            (0.5, 1, 1, 1), (254.5, 255, 255, 255), (255, 255, 255, 255), (256, 255, 255, 255)
        })
        {
            var effect = new TacticEffectInput(5, value, value, 2);
            var pair = TacticViewModel.BuildDraft(fields with { First = effect, Second = effect });
            check(pair.Effect1Value == first && pair.Effect2Value == second &&
                pair.Effect1Duration == days && pair.Effect2Duration == days, $"T2 amounts/days {value}");
        }

        // Only use the model's in-memory editor. No data or output adapter is called.
        var model = new TacticViewModel(new TacticStore());
        check(!model.EditAppearance(false, false, false) && model.EditAppearance(false, false, true) &&
            model.EditAppearance(true, false, false), "T4 no file and explicit rename");
        var snapshot = model.Snapshot(draft, true, false, 1, 2);
        model.Begin(snapshot);
        draft.Name = "changed";
        draft.Effect2Duration = 1;
        check(snapshot.Draft is { Name: "首 次测试名", Effect2Duration: 9 } && snapshot.Keep && !snapshot.Title,
            "T3 draft snapshot");
        var imported = model.EditTitle(snapshot, [7, 8, 9]);
        check(model.EditAppearance(true, true, false) && model.ImportedTitle!.SequenceEqual(new byte[] { 7, 8, 9 }),
            "T4 rename retains image");
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = model.History.SaveAsync(async content => { await blocked.Task; return content; });
        try
        {
            check(model.IsBusy && !model.EditAppearance(false, true, false) && model.HasImportedTitle &&
                model.History.Current == imported, "T5 busy blocks palette mutation");
        }
        finally { blocked.SetResult(); await save; }
        check(model.EditAppearance(false, true, false) && !model.HasImportedTitle, "T4 style clears source");
        foreach (bool fail in new[] { true, false })
        {
            var render = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = model.GenerateAsync(() => Task.CompletedTask, () => render.Task, out long generation);
            model.EditAppearance(true, true, true);
            if (fail) render.SetException(new IOException("obsolete"));
            else render.SetResult("obsolete");
            check(await pending is null && !model.IsPreviewCurrent(generation), $"T5 stale preview, failure {fail}");
        }
        var file = new TacticFile { Path = "offline", Bytes = [], BaseTactics = [], AllRecords = [], Slots = [] };
        var selected = new TacticSelection(file, 185, new TacticDraft { Category = 0 }, initial);
        check(selected.ApplyTexture && !(selected with { Original = initial }).ApplyTexture,
            "T6 original category decides texture when loading");
        Console.WriteLine("PASS T1-T6 isolated tactic drafts");
    }
}
