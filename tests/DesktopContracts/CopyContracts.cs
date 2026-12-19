using LiKanhaiTools;

internal static class CopyContracts
{
    public static async Task Run(Action<bool, string> check)
    {
        var store = new FakeFormations();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor = new FormationViewModel(store, input =>
        {
            entered.TrySetResult();
            if (!release.Task.Wait(TimeSpan.FromSeconds(8))) throw new TimeoutException("F04 fixture");
            return new FormationCopyPlan([1], _ => "{}");
        });
        await editor.LoadAsync("one");
        editor.Rows[0].IsRanged = true;
        editor.Capture();
        var draft = editor.History.Current;
        var running = editor.CopyAsync(() => "source.bin", _ => null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var shell = new ShellViewModel();
        try
        {
            check(editor.IsBusy && !shell.CanStartClose(new CloseState(EditorBusy: editor.IsBusy),
                () => throw new Exception("F04 discard prompt during copy")) && shell.Notice.Contains("编辑器"),
                "F04 shell refuses close before asking to discard");
            foreach (var request in new Func<Task>[] {
                () => editor.LoadAsync("two"), () => editor.SaveAsync(),
                () => editor.CopyAsync(() => throw new Exception("F04 second picker opened"), _ => null) })
            {
                try { await request(); throw new Exception("F04 busy mutation allowed"); }
                catch (InvalidOperationException) { check(editor.IsBusy && editor.Path == "one", "F04 copy gate"); }
            }
            editor.Undo();
            check(editor.History.Current == draft && editor.Rows[0].IsRanged && store.Writes == 0,
                "F04 copy protects draft");
        }
        finally { release.SetResult(); }
        check(await running is null && !editor.IsBusy && editor.History.CanUndo && editor.History.IsDirty,
            "F04 cancel after validation releases busy state");
        bool asked = false;
        check(!shell.CanStartClose(new CloseState(EditorBusy: editor.IsBusy), () => { asked = true; return false; }) &&
            asked && !editor.IsBusy, "F04 close can be cancelled after copy");
        editor.Undo();
        check(!editor.History.IsDirty && !editor.Rows[0].IsRanged, "F04 undo restored after copy");
    }
}
