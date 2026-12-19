using System.Windows.Controls;
using LiKanhaiTools;

internal sealed partial class RegionPageCase
{
    private TextBox Box(int i) => Get<TextBox>(new[] { "GoldBox", "FoodBox", "TroopsBox" }[i]);
    private int[] Values(int key)
    {
        var row = Row(key);
        return [row.Gold, row.Food, row.Troops];
    }

    private void Scope(params int[] expected)
    {
        Check(List.Items.Cast<RegionIncome>().Select(r => r.Id).SequenceEqual(expected), "visible rows");
        Check(Field<HashSet<int>>("_filtered").SetEquals(expected), "map filter");
        Check(Get<TextBlock>("CountLabel").Text == $"{expected.Length} / 4 府", "count");
        Check(Get<TextBlock>("BatchScope").Text.StartsWith($"当前筛选：{expected.Length}府"), "batch scope");
    }

    internal void Search()
    {
        Query.Text = " 南 ";
        Scope(1,21);
        Query.Text = "成都";
        Scope(21,31);
        Query.Text = "01";
        Scope();
        Query.Text = "1";
        Scope(1);
        Query.Text = "";
        Scope(1,11,21,31);
    }

    internal void Cities()
    {
        Check(Filter.Items.Cast<object>().Select(x => x.ToString()).SequenceEqual(["全部都市圈","洛阳","成都"]), "cities");
        Filter.SelectedIndex = 2;
        Scope(21,31);
        Query.Text = "南";
        Scope(21);
        Filter.SelectedIndex = 0;
        Scope(1,21);
    }

    internal void SelectRow()
    {
        List.SelectedIndex = 1;
        Check(Atlas.SelectedId == 11 && Get<TextBlock>("RegionTitle").Text == "北府", "list to card");
        Check(Box(0).Text == "10000" && Box(1).Text == "25" && Box(2).Text == "900", "row inputs");
        page.SelectRegion(21);
        Check(List.SelectedItem == Row(21) && Atlas.SelectedId == 21, "map selection");
        Box(1).Text = "";
        List.SelectedIndex = 0;
        Check(List.SelectedItem == Row(21) && Atlas.SelectedId == 21, "invalid selection blocked");
    }

    internal void SearchGroup()
    {
        Search();
        Cities();
        Query.Text = "北";
        Check(List.SelectedItem == null && Atlas.SelectedId == 1 && Box(0).Text == "5", "retain filtered card");
        Batch(0).Text = "17";
        Click("应用到筛选结果");
        Check(Doc.ChangedCount == 1 && Row(11).Gold == 17, "actual query targets");
        Box(0).Text = "x";
        List.SelectedIndex = 0;
        Check(List.SelectedItem == null && Atlas.SelectedId == 1, "invalid row rejected");
        CheckBlocked();
        Click("恢复此府");
        List.SelectedIndex = 0;
        Check(Atlas.SelectedId == 11 && Box(0).Text == "17", "recovered");
    }

    private void CheckBlocked()
    {
        foreach (string key in new[] { "SaveButton", "BatchButton", "CompareButton" })
            Check(!Get<Button>(key).IsEnabled, "invalid disabled " + key);
    }

    internal void Edit(int i)
    {
        var expected = Values(1);
        var box = Box(i);
        foreach (string bad in new[] { "", "-1", "65536", "1.5", "x" })
        {
            box.Text = bad;
            CheckBlocked();
            Check(Values(1).SequenceEqual(expected) && Get<TextBlock>("ValidationLabel").Text.Length > 0, "rejected " + bad);
        }
        foreach (int valid in new[] { 0, 65535 })
        {
            expected[i] = valid;
            box.Text = valid.ToString();
            Check(Values(1).SequenceEqual(expected) && Doc.ChangedCount == 1, "only selected field");
            Check(Row(1).ChangeMark == "●" && Get<Button>("SaveButton").IsEnabled, "dirty");
            Check(Get<TextBlock>("ValidationLabel").Text == "", "cleared error");
        }
    }

    internal void EditGroup()
    {
        for (int i = 0; i < 3; i++) Edit(i);
        Check(Values(1).SequenceEqual([65535,65535,65535]), "three fields");
        Check(Row(1).OriginalGold == 5 && Row(1).OriginalFood == 7 && Row(1).OriginalTroops == 9, "original");
    }

    internal void Reset()
    {
        Box(0).Text = "42";
        List.SelectedIndex = 1;
        Box(1).Text = "33";
        Click("恢复此府");
        Check(Box(1).Text == "25" && Row(1).Gold == 42 && Doc.ChangedCount == 1, "single reset");
        Click("撤销");
        Check(Box(1).Text == "33" && Doc.ChangedCount == 2, "undo reset");
    }

    internal void Undo()
    {
        Box(0).Text = "99";
        Box(1).Text = "200";
        Click("撤销");
        Check(Box(0).Text == "99" && Box(1).Text == "7", "latest edit");
        Click("撤销");
        Check(!page.HasPendingChanges && !Get<Button>("UndoButton").IsEnabled, "undo baseline");
    }
}
