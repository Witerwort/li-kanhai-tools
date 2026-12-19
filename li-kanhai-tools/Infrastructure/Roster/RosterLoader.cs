namespace LiKanhaiTools;

internal static class RosterLoader
{
    public static RosterDocument FixedTraits(string path) => new(path, RosterKind.FixedPersonality);

    public static RosterDocument CustomTraits(RosterSource source, int fixedCount) =>
        new(ProfileFile(source, "editpersonalitySC.s14"), RosterKind.CustomPersonality, fixedCount);

    public static RosterDocument Officers(string path, bool scenario) =>
        new(path, scenario ? RosterKind.ScenarioOfficer : RosterKind.CustomOfficer);

    private static string ProfileFile(RosterSource source, string name) => Path.Combine(source.Profile(name), name);

    public static (RosterDocument Fixed, RosterDocument Current) Load(
        RosterSource files, string shared, bool officers, bool custom, Func<string> scenario)
    {
        if (!File.Exists(shared))
            throw new FileNotFoundException("找不到 0010_SC/fixdataex.s14。请选择游戏根目录，或在「手动配置」指定共享剧本。");
        var traits = FixedTraits(shared);
        var current = (officers, custom) switch
        {
            (false, false) => traits,
            (false, true) => CustomTraits(files, traits.FixedPersonalityCount),
            (true, false) => Officers(scenario(), scenario: true),
            _ => Officers(ProfileFile(files, "editdataexSC.s14"), scenario: false)
        };
        return (traits, current);
    }

    internal sealed record Snapshot(RosterDocument Fixed, RosterDocument Current, RosterEntry[] Entries,
        Dictionary<int, string> Names, RosterEntry[] Personalities, string? Warning);

    public static Snapshot Read(RosterSource source, bool officers, bool custom, string scenario)
    {
        var (traits, document) = Load(source, source.Shared, officers, custom, () => scenario);
        var entries = document.Entries().Where(e => !string.IsNullOrWhiteSpace(e.Name)).ToArray();
        if (!officers) return new(traits, document, entries, [], [], null);

        var names = new Dictionary<int, string>();
        try
        {
            string other = custom ? scenario : ProfileFile(source, "editdataexSC.s14");
            foreach (var entry in Officers(other, custom).Entries())
                if (entry.Name.Length > 0) names.TryAdd(entry.Id, entry.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // 另一来源只补充关系名称，不可用时仍按当前来源显示，缺失的编号由视图显示。
        }
        foreach (var entry in entries) names[entry.Id] = entry.Name;
        var (choices, warning) = Personalities(source, traits);
        return new(traits, document, entries, names, choices, warning);
    }

    public static (RosterEntry[] Choices, string? Warning) Personalities(RosterSource source, RosterDocument traits)
    {
        var choices = traits.Entries().Where(e => e.Id != 0 && e.Name.Length != 0).ToList();
        try
        {
            var custom = CustomTraits(source, traits.FixedPersonalityCount);
            choices.AddRange(custom.Entries().Where(e => e.Name.Length != 0));
            return (choices.ToArray(), null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            return (choices.ToArray(), $"未载入账号自建个性。{ex.Message}");
        }
    }
}
