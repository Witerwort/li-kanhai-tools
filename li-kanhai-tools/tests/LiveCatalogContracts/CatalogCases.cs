using System.Windows;
using Category = LiKanhaiTools.Native.Game.NativeGameReader.LiveCategory;

internal static class CatalogCases
{
    private static readonly HashSet<string> Passed = [];
    private static readonly HashSet<Category> Categories = [];

    [STAThread]
    private static void Main()
    {
        var app = new Application();
        Global();
        Force();
        Diplomacy();
        Corps();
        City();
        Gate();
        Region();
        Building();
        Treasure();
        Army();
        TacticBook();
        TacticBookDefinition();
        Foreign();
        ForeignTrade();
        RegisteredOfficer();
        RegisteredTrait();
        GeographicRegion();
        State();
        Terrain();
        Facility();
        Formation();
        Tactic();
        Kingdom();
        Rank();
        Post();
        Doctrine();
        Policy();
        Trait();
        PolicyEffect();
        Advantage();
        ForeignTechnology();
        if (Passed.Count != 31 || Categories.Count != 31 || app.Windows.Count != 0)
            throw new InvalidOperationException("Incomplete catalog or unexpected window.");
    }

    internal static void Global() => Verify("F11-001", Category.Global, "全局信息", "势力与外交");
    internal static void Force() => Verify("F11-002", Category.Force, "势力", "势力与外交");
    internal static void Diplomacy() => Verify("F11-003", Category.Diplomacy, "势力外交", "势力与外交");
    internal static void Corps() => Verify("F11-004", Category.Corps, "军团", "势力与外交");
    internal static void City() => Verify("F11-005", Category.City, "城市", "城池与地图");
    internal static void Gate() => Verify("F11-006", Category.Gate, "关隘", "城池与地图");
    internal static void Region() => Verify("F11-007", Category.Region, "区域", "城池与地图");
    internal static void Building() => Verify("F11-008", Category.Building, "建筑", "城池与地图");
    internal static void Treasure() => Verify("F11-009", Category.Treasure, "宝物", "军事与物品");
    internal static void Army() => Verify("F11-010", Category.Army, "部队", "军事与物品");
    internal static void TacticBook() => Verify("F11-011", Category.TacticBook, "战法书库存", "军事与物品");
    internal static void TacticBookDefinition() => Verify("F11-012", Category.TacticBookDefinition, "战法书目录", "军事与物品");
    internal static void Foreign() => Verify("F11-013", Category.Foreign, "外国", "势力与外交");
    internal static void ForeignTrade() => Verify("F11-014", Category.ForeignTrade, "外国 · 势力交易进度", "势力与外交");
    internal static void RegisteredOfficer() => Verify("F11-015", Category.RegisteredOfficer, "登陆数据 · 自建武将", "登陆数据");
    internal static void RegisteredTrait() => Verify("F11-016", Category.RegisteredTrait, "登陆数据 · 自建个性", "登陆数据");
    internal static void GeographicRegion() => Verify("F11-017", Category.GeographicRegion, "其它 · 地区", "游戏规则");
    internal static void State() => Verify("F11-018", Category.State, "其它 · 州", "游戏规则");
    internal static void Terrain() => Verify("F11-019", Category.Terrain, "其它 · 地形", "游戏规则");
    internal static void Facility() => Verify("F11-020", Category.Facility, "其它 · 建筑定义", "游戏规则");
    internal static void Formation() => Verify("F11-021", Category.Formation, "其它 · 阵型", "游戏规则");
    internal static void Tactic() => Verify("F11-022", Category.Tactic, "其它 · 战法", "游戏规则");
    internal static void Kingdom() => Verify("F11-023", Category.Kingdom, "其它 · 国号", "游戏规则");
    internal static void Rank() => Verify("F11-024", Category.Rank, "其它 · 官爵", "游戏规则");
    internal static void Post() => Verify("F11-025", Category.Post, "其它 · 官职", "游戏规则");
    internal static void Doctrine() => Verify("F11-026", Category.Doctrine, "其它 · 主义", "游戏规则");
    internal static void Policy() => Verify("F11-027", Category.Policy, "其它 · 政策", "游戏规则");
    internal static void Trait() => Verify("F11-028", Category.Trait, "其它 · 固定个性", "游戏规则");
    internal static void PolicyEffect() => Verify("F11-029", Category.PolicyEffect, "其它 · 政策效果", "游戏规则");
    internal static void Advantage() => Verify("F11-030", Category.Advantage, "其它 · 地利", "游戏规则");
    internal static void ForeignTechnology() => Verify("F11-031", Category.ForeignTechnology, "其它 · 外国技术", "游戏规则");

    private static void Verify(string id, Category category, string name, string group,
        [System.Runtime.CompilerServices.CallerMemberName] string method = "")
    {
        int ordinal = Passed.Count + 1;
        if (id != $"F11-{ordinal:D3}" || method != category.ToString() || !Categories.Add(category))
            throw new InvalidOperationException($"Unexpected case {id} {method}");
        int assertions = new CatalogPageCase(id, ordinal, category, name, group).Run();
        Passed.Add(id);
        Console.WriteLine($"PASS\t{id}\t{method}\t{assertions}\t{name}");
    }
}
