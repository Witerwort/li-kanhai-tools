using System.Windows.Controls;

internal sealed partial class RegionPageCase
{
    private ComboBox Modes => Get<ComboBox>("BatchMode");
    private TextBox Batch(int i) => Get<TextBox>(new[] { "BatchGold", "BatchFood", "BatchTroops" }[i]);
    private void RunBatch() => Click("应用到筛选结果");

    internal void Panel()
    {
        var panel = Descendants<Expander>(page).Single();
        Check(Equals(panel.Header, "批量调整筛选结果") && !panel.IsExpanded, "initial panel");
        panel.IsExpanded = true;
        SizePage(1200);
        Check(panel.IsExpanded && Batch(0).ActualWidth > 0, "open");
        Batch(0).Text = "56";
        panel.IsExpanded = false;
        panel.IsExpanded = true;
        Check(Batch(0).Text == "56" && !page.HasPendingChanges, "retain unsubmitted");
    }

    internal void Mode()
    {
        Check(Modes.Items.Cast<ComboBoxItem>().Select(i => i.Content)
            .SequenceEqual(new[] { "设置为固定数值", "按百分比缩放（100 = 不变）" }), "mode order");
        Check(Modes.SelectedIndex == 0, "default mode");
        Fixed();
        Click("撤销");
        Percent();
    }

    internal void Fixed()
    {
        Modes.SelectedIndex = 0;
        Query.Text = "南";
        Batch(0).Text = "50";
        RunBatch();
        Check(Row(1).Gold == 50 && Row(21).Gold == 50 && Doc.ChangedCount == 2, "fixed");
        Check(Row(1).Food == 7 && Row(21).Troops == 30, "unchanged blanks");
    }

    internal void Percent()
    {
        Modes.SelectedIndex = 1;
        Query.Text = "南";
        Batch(0).Text = "50";
        RunBatch();
        Check(Row(1).Gold == 3 && Row(21).Gold == 20000 && Doc.ChangedCount == 2, "rounded half");
        Check(Row(11).Gold == 10000 && Row(31).Gold == 11, "outside filter");
    }

    internal void BatchField(int index)
    {
        Query.Text = "南";
        var box = Batch(index);
        box.Text = "65536";
        RunBatch();
        Check(Doc.ChangedCount == 0 && Status.Text.Contains("65535"), "invalid batch");
        box.Text = "0";
        RunBatch();
        foreach (int key in new[] { 1, 21 })
        {
            var row = Row(key);
            int[] expected = [row.OriginalGold, row.OriginalFood, row.OriginalTroops];
            expected[index] = 0;
            Check(Values(key).SequenceEqual(expected), "explicit zero");
        }
        Check(Doc.ChangedCount == 2 && !Row(11).IsChanged && !Row(31).IsChanged, "scope");
        Click("撤销");
        Check(!page.HasPendingChanges, "undo batch");
    }

    internal void Apply()
    {
        Query.Text = "缺失";
        Check(!Get<Button>("BatchButton").IsEnabled, "empty matches");
        Query.Text = "";
        RunBatch();
        Check(Status.Text.Contains("至少") && !Get<Button>("UndoButton").IsEnabled, "no inputs");
        Modes.SelectedIndex = 1;
        Batch(0).Text = "200";
        Batch(1).Text = "50";
        RunBatch();
        Check(Status.Text.Contains("超出") && !page.HasPendingChanges, "atomic overflow");
        Check(!Get<Button>("UndoButton").IsEnabled, "no overflow undo");
        Query.Text = "洛阳";
        RunBatch();
        Check(Values(1).SequenceEqual([10,4,9]) && Values(11).SequenceEqual([20000,13,900]), "two fields");
        Check(Doc.ChangedCount == 2, "two targets");
        Click("撤销");
        Check(Doc.ChangedCount == 0, "undo together");
    }

    internal void BatchGroup()
    {
        Apply();
        Query.Text = "";
        Batch(1).Text = "";
        Batch(0).Text = "100";
        RunBatch();
        Check(Doc.ChangedCount == 0 && !Get<Button>("UndoButton").IsEnabled, "100 percent");
        Modes.SelectedIndex = 0;
        Mixed();
        BatchField(0);
        Batch(0).Text = "";
        Modes.SelectedIndex = 1;
        Percent();
    }
}
