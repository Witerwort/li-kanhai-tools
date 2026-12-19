using System.Windows.Controls;

internal sealed partial class RegionPageCase
{
    internal static void HistoryCases(bool report)
    {
        foreach (var action in new[] { "100%", "same", "rounded", "restore" })
        foreach (int times in new[] { 1, 128 })
        {
            var test = new RegionPageCase(action);
            test.NoChange(action, times);
            test.Isolation();
            if (report) Console.WriteLine($"PASS {action} x{times} {test.Assertions}");
        }
        var mixed = new RegionPageCase("mixed");
        mixed.Mixed();
        mixed.Isolation();
        if (report) Console.WriteLine($"PASS mixed {mixed.Assertions}");
        var full = new RegionPageCase("capacity");
        full.Capacity();
        full.Isolation();
        if (report) Console.WriteLine($"PASS capacity {full.Assertions}");
    }

    private void Capacity()
    {
        for (int i = 1; i <= 129; i++) Box(0).Text = (100 + i).ToString();
        for (int i = 0; i < 128; i++) Click("撤销");
        Check(Row(1).Gold == 101 && !Get<Button>("UndoButton").IsEnabled, "128 real changes retained");
    }

    private void NoChange(string action, int times)
    {
        Box(0).Text = "11";
        if (action == "restore") List.SelectedIndex = 1;
        Query.Text = action == "restore" ? "" : "1";
        Modes.SelectedIndex = action == "same" ? 0 : 1;
        Batch(0).Text = action switch { "rounded" => "99", "same" => "11", _ => "100" };
        for (int i = 0; i < times; i++)
        {
            if (action == "restore") Click("恢复此府");
            else RunBatch();
        }
        Check(Row(1).Gold == 11, "before undo");
        Click("撤销");
        Check(!Get<Button>("UndoButton").IsEnabled && Row(1).Gold == 5, "no phantom snapshot");
        Check(!page.HasPendingChanges, "clean");
    }

    private void Mixed()
    {
        Box(0).Text = "bad";
        Click("恢复此府");
        Check(Box(0).Text == "5" && !page.HasPendingChanges, "invalid recovered");
        Check(!Get<Button>("UndoButton").IsEnabled, "no phantom recovery");
        Query.Text = "洛阳";
        Batch(0).Text = "5";
        RunBatch();
        Check(Status.Text.Contains("已暂存1府") && Doc.ChangedCount == 1, "only changes counted");
        Check(Row(11).Gold == 5 && Row(1).Gold == 5, "mixed result");
        RunBatch();
        Check(Status.Text.Contains("没有变化"), "same result");
        Click("撤销");
        Check(!page.HasPendingChanges && !Get<Button>("UndoButton").IsEnabled, "mixed undo");
    }
}
