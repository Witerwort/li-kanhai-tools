using System.Windows;

internal static class RegionCases
{
    private static readonly HashSet<string> Passed = [];

    [STAThread]
    private static void Main(string[] args)
    {
        var app = new Application();
        if (args is ["--comparison"])
        {
            ComparisonContracts.Run();
            Console.WriteLine("PASS offline city comparison");
            return;
        }
        bool report = args is ["--history"];
        RegionPageCase.HistoryCases(report);
        if (report) return;
        Page();
        Directory();
        Reload();
        Save();
        Search();
        Cities();
        SelectRow();
        Metric();
        CityColor();
        GoldColor();
        FoodColor();
        TroopsColor();
        TopDown();
        Motion();
        ZoomIn();
        ZoomOut();
        Fit();
        Gold();
        Food();
        Troops();
        Focus();
        Reset();
        BatchPanel();
        Mode();
        Fixed();
        Percent();
        BatchGold();
        BatchFood();
        BatchTroops();
        Apply();
        Undo();
        SearchGroup();
        EditGroup();
        BatchGroup();
        if (Passed.Count != 34 || app.Windows.Count != 0) throw new Exception("Unexpected region coverage");
    }

    internal static void Page() => Run("F06-023", "RegionIncomePage", p => p.Initial());
    internal static void Directory() => Run("F06-024", "DirectoryToggle", p => p.Directory());
    internal static void Reload() => Run("F06-026", "重新载入", p => p.Reload());
    internal static void Save() => Run("F06-028", "SaveButton", p => p.Save());
    internal static void Search() => Run("F06-029", "SearchBox", p => p.Search());
    internal static void Cities() => Run("F06-030", "CityFilter", p => p.Cities());
    internal static void SelectRow() => Run("F06-031", "RegionList", p => p.SelectRow());
    internal static void Metric() => Run("F06-032", "MetricBox", p => p.Metrics());
    internal static void CityColor() => Run("F06-033", "都市圈", p => p.ColorCase(0,86,135));
    internal static void GoldColor() => Run("F06-034", "金钱", p => p.ColorCase(1,143,138));
    internal static void FoodColor() => Run("F06-035", "粮食", p => p.ColorCase(2,90,112));
    internal static void TroopsColor() => Run("F06-036", "募兵", p => p.ColorCase(3,248,190));
    internal static void TopDown() => Run("F06-037", "TopDownBox", p => p.TopDown());
    internal static void Motion() => Run("F06-038", "MotionBox", p => p.Motion());
    internal static void ZoomIn() => Run("F06-039", "+", p => p.Zoom("+",.8));
    internal static void ZoomOut() => Run("F06-040", "−", p => p.Zoom("−",1.25));
    internal static void Fit() => Run("F06-041", "全图", p => p.Fit());
    internal static void Gold() => Run("F06-042", "GoldBox", p => p.Edit(0));
    internal static void Food() => Run("F06-043", "FoodBox", p => p.Edit(1));
    internal static void Troops() => Run("F06-044", "TroopsBox", p => p.Edit(2));
    internal static void Focus() => Run("F06-045", "定位此府", p => p.Focus());
    internal static void Reset() => Run("F06-046", "恢复此府", p => p.Reset());
    internal static void BatchPanel() => Run("F06-047", "批量调整筛选结果", p => p.Panel());
    internal static void Mode() => Run("F06-048", "BatchMode", p => p.Mode());
    internal static void Fixed() => Run("F06-049", "设置为固定数值", p => p.Fixed());
    internal static void Percent() => Run("F06-050", "按百分比缩放（100 = 不变）", p => p.Percent());
    internal static void BatchGold() => Run("F06-051", "BatchGold", p => p.BatchField(0));
    internal static void BatchFood() => Run("F06-052", "BatchFood", p => p.BatchField(1));
    internal static void BatchTroops() => Run("F06-053", "BatchTroops", p => p.BatchField(2));
    internal static void Apply() => Run("F06-054", "BatchButton", p => p.Apply());
    internal static void Undo() => Run("F06-055", "UndoButton", p => p.Undo());
    internal static void SearchGroup() => Run("F06-058", "查找与联动", p => p.SearchGroup());
    internal static void EditGroup() => Run("F06-060", "单府修改", p => p.EditGroup());
    internal static void BatchGroup() => Run("F06-061", "批量修改", p => p.BatchGroup());

    private static void Run(string id, string label, Action<RegionPageCase> run,
        [System.Runtime.CompilerServices.CallerMemberName] string method = "")
    {
        if (!Passed.Add(id)) throw new Exception(id);
        var test = new RegionPageCase(id);
        run(test);
        test.Isolation();
        Console.WriteLine($"PASS\t{id}\t{method}\t{test.Assertions}\t{label}");
    }
}
