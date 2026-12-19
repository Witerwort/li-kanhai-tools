using System.IO;

namespace LiKanhaiTools;

internal sealed class RosterSource(Func<string> configuredShared)
{
    private string? root;
    private string? sharedOverride;
    private string? profileOverride;
    private string? catalogDirectory;
    private Task<RosterScenarioChoice[]>? catalogTask;
    public event Action? Changed;
    public event Action? PersonalitiesSaved;
    public event Func<bool>? CanChange;

    public long Version { get; private set; }

    // 冻结 UI 提供的路径，不把窗口回调和订阅交给工作线程。
    public RosterSource Snapshot()
    {
        string shared = Shared;
        return new RosterSource(() => shared) { root = root, sharedOverride = shared, profileOverride = profileOverride };
    }

    public static T? ReadPortrait<T>(string path, Func<Stream, T> decode) where T : class
    {
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        return decode(stream);
    }

    public void NotifyPersonalitiesSaved() => PersonalitiesSaved?.Invoke();

    private bool AllowChange() => CanChange?.GetInvocationList().Cast<Func<bool>>().All(check => check()) ?? true;

    public bool CanChangeConfiguredRoot() => root is not null || sharedOverride is not null || AllowChange();

    public void ConfiguredRootChanged()
    {
        if (root is not null || sharedOverride is not null) return;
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

    public string Profile(string filename)
    {
        if (profileOverride is not null) return profileOverride;
        string message = $"无法在 Profile 下唯一确定含 {filename} 的普通账号存档目录。请点「手动配置」选择账号 Saves 文件夹。";
        try
        {
            if (Root is { } gameRoot && FindSaves(gameRoot, filename) is { } saves) return saves;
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
