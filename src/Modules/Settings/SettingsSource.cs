namespace LiKanhaiTools;

// Commands are serialized on the caller's UI context. Only file operations run on workers.
internal sealed class SettingsSource
{
    private SettingsDraft? _loaded;

    public void Remember(SettingsDraft draft) =>
        _loaded = draft with { Weights = new(draft.Weights), Curve = draft.Curve.ToArray() };

    public bool HasChanges(SettingsDraft draft)
    {
        if (_loaded is not { } saved) return false;
        // 路径已保存但刷新失败时，旧界面的路径差异不代表编辑了开关。
        var switches = draft with
        {
            Root = saved.Root, Exe = saved.Exe, Weights = saved.Weights, Curve = saved.Curve
        };
        return switches != saved || !draft.Curve.SequenceEqual(saved.Curve) ||
            draft.Weights.Count != saved.Weights.Count ||
            draft.Weights.Any(pair => !saved.Weights.TryGetValue(pair.Key, out int weight) || weight != pair.Value);
    }

    public bool CanDiscard(SettingsDraft draft, Func<bool> confirm) => !HasChanges(draft) || confirm();

    public bool Ready { get; private set; }
    public void Invalidate() => Ready = false;

    public void Applied(Func<bool> current)
    {
        if (current()) Invalidate();
    }

    public async Task ReloadAsync(Func<bool> current, Func<Task> reload)
    {
        Invalidate();
        await reload();
        Ready = current();
    }

    public SettingsSource() { }
    internal SettingsSource(bool ready) => Ready = ready;

    public bool IsBusy { get; private set; }

    public static async Task ReadAsync<T>(Func<T> read, Func<bool> current, Action<T> bind)
    {
        if (!current()) return;
        var result = await Task.Run(read);
        if (current()) bind(result);
    }

    private static bool IsExecutablePath(string path) =>
        Path.IsPathFullyQualified(path) && !path.Contains('\0') &&
        string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);

    private static ((string Root, string Exe)? Target, string? Issue) ChooseTarget(Func<string?> pick, Func<bool> current,
        Func<bool> canChange, Func<string, bool> exists)
    {
        var selected = pick();
        if (selected is null || !current()) return default;
        const string invalid = "请选择有效的游戏主程序（.exe）。";
        if (!IsExecutablePath(selected)) return (null, invalid);
        var exe = Path.GetFullPath(selected);
        if (Path.GetDirectoryName(exe) is not { } root || !exists(exe)) return (null, invalid);
        if (!canChange()) return (null, current() ? "请先保存或还原武将/个性编辑中的改动。" : null);
        if (!current()) return default;
        return ((root, exe), null);
    }

    public async Task<string?> ChooseAsync(Func<string?> pick, Func<bool> current,
        Func<bool> canChange, Func<string, bool> exists, Action<string, string> save,
        Action<string, string> changed, Func<Task> reload, Func<bool>? canDiscard = null)
    {
        if (IsBusy || !current()) return null;
        IsBusy = true;
        try
        {
            var (target, issue) = ChooseTarget(pick, current, canChange, exists);
            if (target is not { } selected) return issue;
            if (canDiscard is not null && (!canDiscard() || !current())) return null;
            var (root, exe) = selected;
            await Task.Run(() => save(root, exe));
            if (!current()) return null;
            try
            {
                changed(root, exe);
                if (current()) await reload();
                return null;
            }
            catch (Exception error)
            {
                return current() ? "路径已保存，但刷新失败：" + error.Message : null;
            }
        }
        catch (Exception error)
        {
            return current() ? "路径保存失败：" + error.Message : null;
        }
        finally { IsBusy = false; }
    }

    private static (bool Approved, string? Issue) ConfirmBackup(string exe, Func<bool> current,
        Func<string, bool> exists, Func<bool> confirm)
    {
        const string missing = "请先选择游戏主程序。";
        if (string.IsNullOrWhiteSpace(exe) || !IsExecutablePath(exe) || !exists(exe)) return (false, missing);
        if (!confirm() || !current()) return default;
        if (!exists(exe)) return (false, missing);
        return (current(), null);
    }

    public async Task<string?> RebaselineAsync(string exe, Func<bool> current,
        Func<string, bool> exists, Func<bool> confirm, Func<string, string> backup, Func<Task> reload,
        Func<bool>? canDiscard = null)
    {
        if (IsBusy || !current()) return null;
        IsBusy = true;
        try
        {
            var (approved, issue) = ConfirmBackup(exe, current, exists, confirm);
            if (!approved) return issue;
            if (canDiscard is not null && (!canDiscard() || !current())) return null;
            string message = await Task.Run(() => backup(exe));
            if (!current()) return null;
            try
            {
                await reload();
                return current() ? message : null;
            }
            catch (Exception error)
            {
                return current() ? "备份已重建，但刷新失败：" + error.Message : null;
            }
        }
        catch (Exception error)
        {
            return current() ? "重建备份失败：" + error.Message : null;
        }
        finally { IsBusy = false; }
    }

    public async Task<string?> RefreshAsync(Func<bool> current, Func<Task> reload, Func<bool>? canDiscard = null)
    {
        if (IsBusy || !current()) return null;
        IsBusy = true;
        try
        {
            if (canDiscard is not null && (!canDiscard() || !current())) return null;
            await reload();
            return null;
        }
        catch (Exception error)
        {
            return current() ? "读取功能设置失败：" + error.Message : null;
        }
        finally { IsBusy = false; }
    }
}
