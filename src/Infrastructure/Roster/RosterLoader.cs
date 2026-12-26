namespace LiKanhaiTools;

internal static class RosterLoader
{
    internal const string CustomOfficerFile = "editdataexSC.s14";

    public static RosterDocument FixedTraits(string path) => new(path, RosterKind.FixedPersonality);

    public static RosterDocument CustomTraits(RosterSource source, int fixedCount) =>
        new(ProfileFile(source, "editpersonalitySC.s14"), RosterKind.CustomPersonality, fixedCount);

    internal static RosterDocument CustomTraits(RosterDocument traits, string? exe, string path, bool requireExisting)
    {
        var source = RosterSource.TraitSource27.Identify(traits, exe, path);
        return new(path, RosterKind.CustomPersonality, source == null ? traits.FixedPersonalityCount : 256,
            requireExisting) { Source27 = source };
    }

    private static RosterDocument CustomTraits(RosterSource source, RosterDocument traits) =>
        CustomTraits(traits, source.Executable, ProfileFile(source, "editpersonalitySC.s14"), requireExisting: false);

    public static RosterDocument Officers(string path, bool scenario) =>
        new(path, scenario ? RosterKind.ScenarioOfficer : RosterKind.CustomOfficer);

    internal static string CustomOfficerPath(RosterSource source) => ProfileFile(source, CustomOfficerFile);

    internal static RosterDocument ReadCustomOfficers(string path)
    {
        if (!string.Equals(Path.GetFileName(path), CustomOfficerFile, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"请选择自建武将文件 {CustomOfficerFile}。");
        return new(Path.GetFullPath(path), RosterKind.CustomOfficer, requireExisting: true);
    }

    internal static RosterDocument CommonOfficers(string path, string scenario)
    {
        var document = new RosterDocument(path, RosterKind.CommonOfficer, requireExisting: true);
        document.AttachScenario(new RosterDocument(scenario, RosterKind.ScenarioOfficer, requireExisting: true));
        return document;
    }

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
            (false, true) => CustomTraits(files, traits),
            (true, false) => Officers(scenario(), scenario: true),
            _ => Officers(CustomOfficerPath(files), scenario: false)
        };
        return (traits, current);
    }

    internal sealed record Snapshot(RosterDocument Fixed, RosterDocument Current, RosterEntry[] Entries,
        Dictionary<int, string> Names, RosterEntry[] Personalities, string? Warning);

    public static Snapshot Read(RosterSource source, bool officers, bool custom, string scenario, bool common = false)
    {
        if (common && (!officers || custom || !RosterSource.IsLocalProfile(source.Shared, source.Profile(RosterDocument.CommonFile)) ||
            !string.Equals(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(scenario)),
                System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(source.Shared)), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("通用武将须使用同一游戏目录内的参考剧本和账号。");
        var (traits, document) = common
            ? (FixedTraits(source.Shared), CommonOfficers(ProfileFile(source, RosterDocument.CommonFile), scenario))
            : Load(source, source.Shared, officers, custom, () => scenario);
        var entries = document.Entries().Where(e => document.Kind is RosterKind.CustomPersonality or RosterKind.CustomOfficer || !string.IsNullOrWhiteSpace(e.Name)).ToArray();
        if (!officers) return new(traits, document, entries, [], [], null);

        var names = new Dictionary<int, string>();
        try
        {
            string other = custom ? scenario : CustomOfficerPath(source);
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
            var custom = CustomTraits(source, traits);
            choices.RemoveAll(entry => entry.Id >= custom.FixedPersonalityCount);
            choices.AddRange(custom.Entries().Where(e => e.Name.Length != 0));
            return (choices.ToArray(), null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            return (choices.ToArray(), $"未载入账号自建个性。{ex.Message}");
        }
    }
}
