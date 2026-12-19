using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiKanhaiTools;

internal sealed class PolicyCapacity
{
    public int[] Initial { get; set; } = [3,3,2,3,3,5,4,1,2,2,4,1,3,1,5,4,1,4,3,2,1,2,5,4,2,2,4,1,4,3];
    public int[] Maximum { get; set; } = [6,6,4,6,6,7,7,4,2,6,7,3,6,3,7,7,4,7,5,3,4,4,7,6,5,4,7,2,7,6];
    public bool Valid() => CapacityRules.Valid(Initial, Maximum);
    public static PolicyCapacity Load(string path) => ReadSection(JsonObjectFile.Read(path));

    private static PolicyCapacity ReadSection(JsonObject config)
    {
        if (!config.TryGetPropertyValue("policyCapacity", out var node)) return new();
        if (node is not JsonObject section || section[nameof(Initial)] is not JsonArray ||
            section[nameof(Maximum)] is not JsonArray)
            throw new InvalidDataException("施政格子配置无效，已保留原文件。");
        var value = section.Deserialize<PolicyCapacity>();
        return value?.Valid() == true ? value : throw new InvalidDataException("施政格子配置无效，已保留原文件。");
    }

    public static void Save(string path, PolicyCapacity value)
    {
        if (!value.Valid()) throw new ArgumentException("每栏须满足 0 ≤ 初始 ≤ 最终 ≤ 7");
        var config = JsonObjectFile.Read(path);
        // The file may have changed while the editor was open.
        _ = ReadSection(config);
        var section = config["policyCapacity"] as JsonObject ?? new JsonObject();
        section["Initial"] = JsonSerializer.SerializeToNode(value.Initial);
        section["Maximum"] = JsonSerializer.SerializeToNode(value.Maximum);
        if (section.Parent is null) config["policyCapacity"] = section;
        JsonObjectFile.Save(path, config);
    }
}
