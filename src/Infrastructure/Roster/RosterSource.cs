using System.IO;
using System.Security.Cryptography;

namespace LiKanhaiTools;

internal sealed class RosterSource(Func<string> configuredShared, Func<string>? configuredExe)
{
    public RosterSource(Func<string> configuredShared) : this(configuredShared, null) { }

    internal string? Executable => configuredExe?.Invoke();
    private string? root;
    private string? sharedOverride;
    private string? profileOverride;
    private string? catalogDirectory;
    private Task<RosterScenarioChoice[]>? catalogTask;
    public event Action? Changed;
    public event Action? PersonalitiesSaved;
    public event Func<bool>? CanChange;

    private string? manualScenario;
    private string? scenarioShared;
    public event Func<int?, bool>? OfficerBusy;
    public bool OfficerBlocked(int? pendingId) => OfficerBusy?.GetInvocationList().Cast<Func<int?, bool>>().Any(check => check(pendingId)) == true;
    public long OfficerRevision { get; private set; }

    public void OfficersChanged(string? scenario)
    {
        OfficerRevision++;
        if (scenario is null) return;
        manualScenario = scenario;
        scenarioShared = Shared;
    }

    public long Version { get; private set; }

    // 冻结 UI 提供的路径，不把窗口回调和订阅交给工作线程。
    public RosterSource Snapshot()
    {
        string shared = Shared;
        string? exe = Executable;
        return new RosterSource(() => shared, exe == null ? null : () => exe)
        {
            root = root, sharedOverride = shared, profileOverride = profileOverride,
            manualScenario = manualScenario, scenarioShared = scenarioShared
        };
    }

    public void CheckTraitRemoval(RosterDocument document, IEnumerable<int> ids)
    {
        var targets = ids.ToHashSet();
        if (targets.Count == 0) return;
        if (targets.Any(id => id < document.FixedPersonalityCount || id > 355))
            throw new InvalidDataException("个性编号与共享剧本不匹配，请重新载入。");
        foreach (var source in RelatedOfficers(document)) source.RequireUnreferenced(targets);
    }

    public Dictionary<int, string> ReferencedTraits(RosterDocument document)
    {
        var references = new Dictionary<int, string>();
        foreach (var source in RelatedOfficers(document))
            foreach (var item in source.TraitReferences())
                if (!references.ContainsKey(item.Trait))
                    references.Add(item.Trait, $"{source.Path} {RosterDocument.DescribeReference(item)}");
        return references;
    }

    private IEnumerable<RosterDocument> RelatedOfficers(RosterDocument document)
    {
        const string name = "editpersonalitySC.s14";
        var saves = Profile(name);
        if (document.Kind != RosterKind.CustomPersonality ||
            !Path.GetFullPath(document.Path).Equals(Path.GetFullPath(Path.Combine(saves, name)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("自建个性来源已变，请重新载入。");
        RequireOrdinary(saves);
        if (FilePresent(document.Path) == document.WasNew ||
            !document.WasNew && !File.ReadAllBytes(document.Path).AsSpan().SequenceEqual(document.Data))
            throw new InvalidDataException("自建个性文件已变化，请重新载入。");
        RequireOrdinary(Shared);
        if (document.Source27 is { } source)
            source.RequireCurrent(Shared, Executable, document.Path);
        else if (RosterLoader.FixedTraits(Shared).FixedPersonalityCount != document.FixedPersonalityCount)
            throw new InvalidDataException("个性编号与共享剧本不匹配，请重新载入。");

        var officer = Path.Combine(saves, "editdataexSC.s14");
        if (FilePresent(officer))
            yield return new RosterDocument(officer, RosterKind.CustomOfficer, requireExisting: true);

        var common = Path.Combine(saves, RosterDocument.CommonFile);
        if (FilePresent(common)) yield return new RosterDocument(common, RosterKind.CommonOfficer, requireExisting: true);
        foreach (var scenario in AssociatedScenarios()) yield return scenario;
    }

    public void CheckOfficerRemoval(RosterDocument document, int id)
    {
        const string file = "editdataexSC.s14";
        var saves = Profile(file);
        if (document.Kind != RosterKind.CustomOfficer || !document.Entries().Any(row => row.Id == id) ||
            !Path.GetFullPath(document.Path).Equals(Path.GetFullPath(Path.Combine(saves, file)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("自建武将来源或记录已变化，请重新载入。");
        RequireOrdinary(saves);
        RequireOrdinary(document.Path);
        RequireOrdinary(Shared);
        document.RequireOfficerUnreferenced(id);
        var common = Path.Combine(saves, RosterDocument.CommonFile);
        if (FilePresent(common))
            new RosterDocument(common, RosterKind.CommonOfficer, requireExisting: true).RequireOfficerUnreferenced(id);
        foreach (var scenario in AssociatedScenarios()) scenario.RequireOfficerUnreferenced(id);
        if (!File.ReadAllBytes(document.Path).AsSpan().SequenceEqual(document.Data))
            throw new InvalidDataException("自建武将文件已变化，请重新载入。");
    }

    private IEnumerable<RosterDocument> AssociatedScenarios()
    {
        var directory = Path.GetDirectoryName(Shared)!;
        RequireOrdinary(directory);
        var scenarios = RosterScenarioCatalog.Paths(directory).Select(item => item.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (manualScenario != null && scenarioShared == Shared) scenarios.Add(manualScenario);
        foreach (var scenario in scenarios)
        {
            RequireOrdinary(scenario);
            yield return new RosterDocument(scenario, RosterKind.ScenarioOfficer, requireExisting: true);
        }
    }

    private static bool FilePresent(string path)
    {
        try { RequireOrdinary(path); return true; }
        catch (FileNotFoundException) { return false; }
    }

    private static void RequireOrdinary(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException($"无法核对链接来源：{path}");
    }

    public static T? ReadPortrait<T>(string path, Func<Stream, T> decode) where T : class
    {
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        return decode(stream);
    }

    public void NotifyPersonalitiesSaved() => PersonalitiesSaved?.Invoke();

    private bool AllowChange() => CanChange?.GetInvocationList().Cast<Func<bool>>().All(check => check()) ?? true;

    // 手选了共享表的页面仍依赖所选主程序判定账号编号。
    private bool IndependentSource => configuredExe is null && (root is not null || sharedOverride is not null);
    public bool CanChangeConfiguredRoot() => IndependentSource || AllowChange();

    public void ConfiguredRootChanged()
    {
        if (IndependentSource) return;
        _ = PreloadScenarios();
        Version++;
        Changed?.Invoke();
    }

    public Task<RosterScenarioChoice[]> PreloadScenarios(bool refresh = false)
    {
        string? directory = Path.GetDirectoryName(Shared);
        if (refresh || catalogTask is null || !string.Equals(directory, catalogDirectory, StringComparison.OrdinalIgnoreCase))
        {
            catalogDirectory = directory;
            catalogTask = Task.Run(() => RosterScenarioCatalog.ReadDirectory(directory));
        }
        return catalogTask;
    }

    public string Shared => sharedOverride ?? (root is null
        ? configuredShared() : Path.Combine(root, "0010_SC", "fixdataex.s14"));
    public string? Root => root ?? Path.GetDirectoryName(Path.GetDirectoryName(Shared));

    public void ChooseRoot(string directory)
    {
        if (!AllowChange()) return;
        root = directory;
        sharedOverride = null;
        profileOverride = null;
        _ = PreloadScenarios(refresh: true);
        Version++;
        Changed?.Invoke();
    }

    public bool ConfigureFiles(string? shared, string? profile)
    {
        if (!AllowChange()) return false;
        if (shared is not null) sharedOverride = shared;
        if (profile is not null) profileOverride = profile;
        if (shared is not null) _ = PreloadScenarios(refresh: true);
        Version++;
        Changed?.Invoke();
        return true;
    }

    public bool MatchesGame(string shared) =>
        string.Equals(Path.GetFullPath(shared), Path.GetFullPath(Shared), StringComparison.OrdinalIgnoreCase) &&
        (profileOverride == null || IsLocalProfile(shared, profileOverride));

    // 预览要求两个来源一致；写保护只取决于当前文档本身的归属。
    public static bool BelongsToGame(string shared, string file, RosterKind kind)
    {
        var actual = Path.GetFullPath(file);
        var expected = Path.GetFullPath(shared);
        return kind switch
        {
            RosterKind.FixedPersonality => string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
            RosterKind.CustomPersonality =>
                string.Equals(Path.GetFileName(actual), "editpersonalitySC.s14", StringComparison.OrdinalIgnoreCase)
                && IsLocalProfile(expected, Path.GetDirectoryName(actual)!),
            _ => false
        };
    }

    internal static bool IsLocalProfile(string shared, string saves)
    {
        var directory = new DirectoryInfo(saves);
        var profile = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(shared))!, "Profile");
        return directory.Name.Equals("Saves", StringComparison.OrdinalIgnoreCase)
            && string.Equals(directory.Parent?.Parent?.FullName, Path.GetFullPath(profile), StringComparison.OrdinalIgnoreCase);
    }

    // 2.7 共享表可能带有 2.8 移植条目。只对同源账号采用已核对的主程序编号范围。
    internal sealed record TraitSource27(string Shared, string Exe, string SharedHash, string ExeHash)
    {
        internal static TraitSource27? Identify(RosterDocument traits, string? exe, string custom)
        {
            if (traits.FixedPersonalityCount != 259 || string.IsNullOrWhiteSpace(exe) ||
                !File.Exists(exe) || !BelongsToGame(traits.Path, custom, RosterKind.CustomPersonality)) return null;
            var program = Path.GetFullPath(exe);
            string shared = Path.Combine(Path.GetDirectoryName(program)!, "0010_SC", "fixdataex.s14");
            if (!BelongsToGame(shared, traits.Path, RosterKind.FixedPersonality)) return null;
            try
            {
                CheckFiles(shared, program, custom);
                byte[] image = File.ReadAllBytes(program);
                if (!HasLegacySlots(PatchService.RecoverLocalBase27(image))) return null;
                return new(shared, program, Convert.ToHexString(SHA256.HashData(traits.Data)),
                    Convert.ToHexString(SHA256.HashData(image)));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
                or ArgumentException or BadImageFormatException or OverflowException)
            {
                // 无法确认主程序时保留共享表的严格编号边界。
                return null;
            }
        }

        private static string Digest(Stream stream) => Convert.ToHexString(SHA256.HashData(stream));

        private static bool HasLegacySlots(byte[] image)
        {
            (int Offset, string Bytes)[] signatures =
            [
                (0x1EA893, "83EC208D8200FFFFFF488BF983"),
                (0x1EA89C, "488BF983F863772C8D8200FFFF"),
                (0x1EBEAD, "CCCCCC8D8200FFFFFF83F86377"),
                (0x1FA29D, "0077EE8D8200FFFFFF48895C24"),
                (0x203B5C, "4803D08D8200FFFFFF83F86376"),
                (0x20911E, "4803D081EA0001000083FA6377"),
                (0x465A95, "89742430BF40DC07006690488B")
            ];
            foreach (var (offset, bytes) in signatures)
            {
                byte[] expected = Convert.FromHexString(bytes);
                if (image.Length < offset + expected.Length ||
                    !image.AsSpan(offset, expected.Length).SequenceEqual(expected)) return false;
            }
            return true;
        }

        private static void CheckFiles(string shared, string exe, string custom)
        {
            PersonalityEffectReferences.Check(shared);
            PersonalityEffectReferences.Check(exe);
            PersonalityEffectReferences.Check(File.Exists(custom) ? custom : Path.GetDirectoryName(custom)!);
        }

        internal void RequireCurrent(string shared, string? exe, string custom)
        {
            CheckFiles(Shared, Exe, custom);
            using var fixedFile = File.OpenRead(Shared);
            using var program = File.OpenRead(Exe);
            if (!string.Equals(Path.GetFullPath(shared), Shared, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(exe) || !string.Equals(Path.GetFullPath(exe), Exe, StringComparison.OrdinalIgnoreCase) ||
                Digest(fixedFile) != SharedHash || Digest(program) != ExeHash)
                throw new InvalidDataException("自建个性对应的主程序或共享剧本已变化，请重新载入。");
        }
    }

    public string Profile(string filename)
    {
        if (profileOverride is not null) return profileOverride;
        string message = $"无法在 Profile 下唯一确定含 {filename} 的普通账号存档目录。请点「手动配置」选择账号 Saves 文件夹。";
        try
        {
            if (Root is { Length: > 0 } gameRoot && FindSaves(gameRoot, filename) is { } saves) return saves;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new FileNotFoundException(message, ex);
        }
        throw new FileNotFoundException(message);
    }

    private static string? FindSaves(string gameRoot, string filename)
    {
        static bool Ordinary(FileSystemInfo item) => item.Exists && !item.Attributes.HasFlag(FileAttributes.ReparsePoint);

        var profile = new DirectoryInfo(Path.Combine(gameRoot, "Profile"));
        if (!Ordinary(profile)) return null;
        // 先判定账号唯一，再找文件，避免依据某个文件是否存在误选另一个账号。
        var accounts = profile.EnumerateDirectories().Take(2).ToArray();
        if (accounts.Length != 1 || !Ordinary(accounts[0])) return null;
        var saves = new DirectoryInfo(Path.Combine(accounts[0].FullName, "Saves"));
        if (!Ordinary(saves)) return null;
        return Ordinary(new FileInfo(Path.Combine(saves.FullName, filename))) ? saves.FullName : null;
    }
}
