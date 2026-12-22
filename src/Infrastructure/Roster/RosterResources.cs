using QuhaiPersonalityEditor;
using QuhaiSharedEditor;

namespace LiKanhaiTools;

internal static class RosterResources
{
    public static RosterScenarioChoice Scenario(string currentFile)
    {
        var stem = Path.GetFileNameWithoutExtension(currentFile);
        int.TryParse(stem.StartsWith("scedaex", StringComparison.OrdinalIgnoreCase) ? stem.AsSpan(7) : default, out int id);
        return RosterScenarioCatalog.Read(currentFile, id);
    }

    public static int TraitDataOffset => PersonalityCodec.DataOffset;
    public static IReadOnlyList<string> Conditions => PersonalityCatalog.Conditions;
    public static IEnumerable<(int Id, string Name)> Effects() =>
        PersonalityCatalog.Effects.Select((_, id) => (id, PersonalityEffectsCatalog.EffectName((byte)id)));

    public static IEnumerable<(int Id, string Name)> Effects(EffectBindings applied)
    {
        foreach (var (id, name) in Effects())
        {
            if (applied.Definition((byte)id) is { } item) yield return (id, item.Name);
            else if (PersonalityEffectDefinitions.FindDefault((byte)id) == null) yield return (id, name);
        }
    }

    public static IEnumerable<(int Id, string Name)> Tactics(byte[] shared) =>
        Enumerable.Range(1, TacticDataService.RecordCount - 1)
            .Select(id => TacticDataService.ReadRecord(shared, id)).Where(t => t.Name.Length != 0)
            .Select(t => ((int)t.Id, t.Name));

    public static string? Tactic(byte[] shared, int id) => id is > 0 and < TacticDataService.RecordCount
        ? TacticDataService.ReadRecord(shared, id).Name : null;

    public static IEnumerable<(int Index, int Id, string Name)> Formations() =>
        SharedScenarioCodec.FormationDefinitions.Select(item => (item.PhysicalIndex, item.Id, item.Name));

    public static IEnumerable<(int Id, string Name)> Policies(byte[] shared)
    {
        const int start = 0x3AAC2, size = 0x94, count = 121;
        if (shared.Length < start + size * count + 4 ||
            BitConverter.ToUInt32(shared, start - 4) != count || BitConverter.ToUInt32(shared, start + size * count) != 19)
            return Enumerable.Range(0, count).Select(id => (id, id == 0 ? "无" : $"政策 {id}"));
        return Enumerable.Range(0, count).Select(id =>
        {
            string name = TacticDataService.DecodeText(shared, start + size * id, 12);
            return (id, string.IsNullOrEmpty(name) ? $"政策 {id}" : name);
        });
    }

    public static string? TraitPreview(byte[] data, int at, EffectBindings applied) =>
        at >= 0 && at <= data.Length - 63 ? CustomPersonalityText.Describe(data.AsSpan(at, 63), applied) : null;

    public static string? TraitPreview(byte[] data, int at) =>
        at >= 0 && at <= data.Length - 63 ? CustomPersonalityText.Describe(data.AsSpan(at, 63)) : null;
}
