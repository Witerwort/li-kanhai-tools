using LiKanhaiTools;
using QuhaiSharedEditor;

internal sealed class GridStore(string path = "synthetic") : IFormationStore, IFormationDocument
{
    public string InputPath => path;
    public int ByteCount => 10;
    public int Loads { get; private set; }
    public int Writes { get; private set; }

    public IReadOnlyList<FormationData> Formations { get; } =
    [
        Row(12, 2, "乙阵", "后排", 1),
        Row(91, 3, "丙阵", "侧翼", 0),
        Row(37, 1, "甲阵", "前排", 0)
    ];

    private static FormationData Row(int id, int index, string name, string role, int ranged) =>
        new(id, name, "py", index, role, new Dictionary<string, int>
        {
            ["cost"] = 764 + index, ["capture3"] = 0, ["capture5"] = 600,
            ["mobility"] = index == 1 ? 0 : 31, ["armyAttack"] = 71, ["siegeTroops"] = 72,
            ["siegeDurability"] = 73, ["defense"] = 74, ["ranged"] = ranged
        });

    public IFormationDocument Load(string path)
    {
        Loads++;
        if (path == "replacement") return new GridStore(path);
        if (path != InputPath) throw new Exception(path);
        return this;
    }

    public int Save(IFormationDocument source, Dictionary<int, IReadOnlyDictionary<string, int>> changes)
    {
        Writes++;
        throw new Exception("No writes allowed");
    }

    public string Label(string field) => field;
    public bool Valid(string field, int value) => SharedScenarioCodec.IsFieldValueValid(field, value);
}
