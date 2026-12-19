using LiKanhaiTools;
using LiKanhaiTools.Native.Records.Capture;

internal static class RecordCommandContracts
{
    private static async Task CaptureTransitions(Action<bool, string> check)
    {
        var input = new RecordCaptureInput("offline.exe", "fake.db", "测试局", false);
        foreach (var state in Enum.GetValues<RecordCaptureState>())
        {
            var vm = new RecordReadFixture().Vm;
            bool running = state == RecordCaptureState.Running, waiting = state == RecordCaptureState.WaitingForGame;
            bool start = state is RecordCaptureState.Stopped or RecordCaptureState.Faulted;
            int starts = 0, stops = 0;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task Start(bool active, bool pending) => vm.StartCaptureAsync(input,
                _ => { starts++; return gate.Task; }, error => throw new Exception(error), active, pending);
            Task Stop(bool active, bool pending) => vm.StopCaptureAsync(active, pending,
                () => { stops++; return gate.Task; });

            check(vm.CaptureAvailability(running, waiting) == (start, !start), $"F03-062 available {state}");
            var denied = start ? Stop(running, waiting) : Start(running, waiting);
            check(denied.IsCompletedSuccessfully && starts == 0 && stops == 0, $"F03-062 denied {state}");
            var command = start ? Start(running, waiting) : Stop(running, waiting);
            check(!command.IsCompleted && vm.CaptureAvailability(running, waiting) == (false, false), $"F03-062 busy {state}");
            // Both commands must remain blocked even if the reported state changes before completion.
            var restart = Start(false, false);
            var restop = Stop(true, false);
            check(restart.IsCompletedSuccessfully && restop.IsCompletedSuccessfully &&
                (starts, stops) == (start ? (1, 0) : (0, 1)), $"F03-062 no reentry {state}");
            gate.SetResult();
            await command;
            check(vm.CaptureAvailability(running, waiting) == (start, !start), $"F03-062 released {state}");
        }
        Console.WriteLine("PASS F03-062 CaptureTransitions 4 states x 5 assertions");
    }

    public static async Task Run(Action<bool, string> check)
    {
        await CaptureTransitions(check);
        static RecordViewModel Create() => new(new FakeSummary(), (_, _) => throw new NotSupportedException());
        var model = Create();
        string database = "a.db", campaign = "测试局";
        int choices = 0, writes = 0, opens = 0;
        string status = "";
        void Read() => model.Requests.Complete(model.Requests.Begin(database), campaign);
        Task Submit(Action? duringPicker = null, Func<Task>? write = null, bool cancel = false) =>
            model.ExportAsync(() => (database, campaign), name =>
            {
                choices++;
                if (name != "战报-测试局.xlsx") throw new Exception("F03 default export name");
                duringPicker?.Invoke();
                return cancel ? null : "out.xlsx";
            }, (db, selected, path) =>
            {
                writes++;
                if ((db, selected, path) != ("a.db", "测试局", "out.xlsx"))
                    throw new Exception("F03 wrong export target");
                return write?.Invoke() ?? Task.CompletedTask;
            }, message => status = message, path =>
            {
                if (path != "out.xlsx") throw new Exception("F03 open wrong target");
                opens++;
            });

        await Submit();
        check(choices == 0 && writes == 0, "F03 unread");
        Read();
        await Submit(cancel: true);
        check(choices == 1 && writes == 0 && model.Requests.CanModify(database, campaign), "F03 picker cancel");
        await Submit(() => database = "b.db");
        check(writes == 0, "F03 different database");
        database = "a.db";
        await Submit(() => campaign = "另一局");
        check(writes == 0 && choices == 3, "F03 different campaign");
        campaign = "测试局";
        await Submit(Read);
        check(writes == 0 && choices == 4, "F03 re-read same identity");
        await Submit(write: () => Task.FromException(new IOException("synthetic-error")));
        check(writes == 1 && opens == 0 && status.Contains("synthetic-error") &&
            model.Requests.CanModify(database, campaign), "F03 release after export failure");
        await Submit();
        check(writes == 2 && opens == 1, "F03 retry");
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = Submit(write: () => pending.Task);
        await Submit();
        check(choices == 7 && writes == 3 && !model.Requests.ShouldPoll(true, true), "F03 no re-entry or poll");
        model.Requests.Invalidate();
        status = "new-source";
        pending.SetResult();
        await active;
        check(opens == 1 && status == "new-source", "F03 stale write cannot prompt");

        Read();
        var wait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        active = Submit(write: () => wait.Task);
        int detached = 0, disposed = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task Close() => model.CloseAsync(() => detached++, () => { disposed++; return release.Task; });
        var closing = Close();
        var sameClose = Close();
        check(!closing.IsCompleted && !sameClose.IsCompleted && model.IsClosingOrClosed && detached == 1 &&
            !model.Requests.CanModify(database, campaign), "F03 close invalidates before waiting");
        status = "closing";
        wait.SetResult();
        await active;
        release.SetResult();
        await Task.WhenAll(closing, sameClose).WaitAsync(TimeSpan.FromSeconds(5));
        await Close();
        check(detached == 1 && disposed == 1 && opens == 1 && status == "closing",
            "F03 one close and suppress late completion");
        await Submit();
        check(writes == 4 && choices == 8, "F03 closed commands rejected");

        model = Create();
        int captureStarts = 0;
        bool finished = false, released = false;
        var live = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = model.ChangeCaptureAsync(async () => { captureStarts++; await live.Task; finished = true; });
        await model.ChangeCaptureAsync(() => { captureStarts++; return Task.CompletedTask; });
        var closeCapture = model.CloseAsync(() => { }, () =>
        {
            if (!finished) throw new Exception("F03 release raced capture");
            released = true;
            return Task.CompletedTask;
        });
        check(!released && !closeCapture.IsCompleted && captureStarts == 1, "F03 close waits on capture");
        live.SetResult();
        await Task.WhenAll(start, closeCapture).WaitAsync(TimeSpan.FromSeconds(5));
        await model.ChangeCaptureAsync(() => { captureStarts++; return Task.CompletedTask; });
        check(captureStarts == 1 && released, "F03 capture not restarted after close");

        model = Create();
        Read();
        await model.ExportAsync(() => (database, campaign), _ => "./a.db",
            (_, _, _) => throw new Exception("overwrote source"), msg => status = msg, _ => opens++);
        check(status.Contains("不能覆盖"), "F03 protect source database");
        await model.ExportAsync(() => (database, campaign), _ => "out.xlsx",
            (_, _, _) => Task.CompletedTask, msg => status = msg, _ => opens++, _ =>
            {
                model.CampaignEdited();
                return true;
            });
        check(opens == 1 && status.Contains("已导出"), "F03 prompt invalidated before opening");
        await model.ExportAsync(() => (database, campaign), _ => "out.xlsx",
            (_, _, _) => Task.CompletedTask, msg => status = msg, _ => throw new IOException("open failure"));
        check(status.Contains("已导出") && status.Contains("open failure"), "F03 distinguish open failure");

        model = Create();
        detached = disposed = 0;
        Task Retry() => model.CloseAsync(() => detached++, () => ++disposed == 1
            ? Task.FromException(new IOException("busy")) : Task.CompletedTask);
        try { await Retry(); throw new Exception("F03 lost dispose failure"); }
        catch (IOException) { check(model.IsClosingOrClosed, "F03 no restart while disposal failed"); }
        await Retry();
        await Retry();
        check(detached == 1 && disposed == 2, "F03 retry only outstanding disposal");
    }
}
