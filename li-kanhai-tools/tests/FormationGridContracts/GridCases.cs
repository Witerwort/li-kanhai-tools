using System.Windows;
using System.Windows.Media;

internal static class GridCases
{
    private static int passed;

    [STAThread]
    private static void Main(string[] args)
    {
        var app = new Application();
        app.Resources["Ink"] = Brushes.Black;
        int checks = GridPage.CommitChecks();
        if (args is ["--commit"])
        {
            Console.WriteLine($"PASS F04 commit {checks}");
            return;
        }
        Grid();
        Id();
        Name();
        Role();
        Cost();
        RangedColumn();
        RangedClick();
        Capture3();
        Capture5();
        Mobility();
        ArmyAttack();
        SiegeTroops();
        SiegeDurability();
        Defense();
        if (passed != 14 || app.Windows.Count != 0) throw new Exception("Incomplete grid checks");
    }

    internal static void Grid() => Verify("F04-008", "Formations", p => p.Table());
    internal static void Id() => Verify("F04-009", "ID", p => p.ReadOnly(0, "Id", "37"));
    internal static void Name() => Verify("F04-010", "阵型", p => p.ReadOnly(1, "Name", "甲阵"));
    internal static void Role() => Verify("F04-011", "职责", p => p.ReadOnly(2, "Role", "前排"));
    internal static void Cost() => Verify("F04-012", "费用", p => p.Edit(3, "cost", "765", "65535", "0", "65536", "-1", ""));
    internal static void RangedColumn() => Verify("F04-013", "远距离", p => p.SortRanged());
    internal static void RangedClick() => Verify("F04-014", "Ranged_Click", p => p.Toggle());
    internal static void Capture3() => Verify("F04-015", "占领幅度3", p => p.Edit(5, "capture3", "", "25500", "", "25600", "-100", "101"));
    internal static void Capture5() => Verify("F04-016", "占领幅度5", p => p.Edit(6, "capture5", "600", "", "25500", "25600", "-100", "99"));
    internal static void Mobility() => Verify("F04-017", "机动", p => p.Edit(7, "mobility", "1", "30", "1", "31", "0", ""));
    internal static void ArmyAttack() => Verify("F04-018", "攻军", p => p.Edit(8, "armyAttack", "71", "255", "0", "256", "-1", ""));
    internal static void SiegeTroops() => Verify("F04-019", "攻城", p => p.Edit(9, "siegeTroops", "72", "255", "0", "256", "-1", ""));
    internal static void SiegeDurability() => Verify("F04-020", "破城", p => p.Edit(10, "siegeDurability", "73", "255", "0", "256", "-1", ""));
    internal static void Defense() => Verify("F04-021", "防御", p => p.Edit(11, "defense", "74", "255", "0", "256", "-1", ""));

    private static void Verify(string id, string label, Action<GridPage> exercise,
        [System.Runtime.CompilerServices.CallerMemberName] string method = "")
    {
        if (id != $"F04-{8 + passed:D3}") throw new Exception(id);
        var page = new GridPage(id, label);
        exercise(page);
        page.CheckIsolation();
        Console.WriteLine($"PASS\t{id}\t{method}\t{page.Assertions}\t{label}");
        passed++;
    }
}
