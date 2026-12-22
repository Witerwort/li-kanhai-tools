namespace LiKanhaiTools;

internal sealed class LiveListViewModel<T>(Func<T, int> id) where T : class
{
    private readonly ListQuery<T> _query = new();
    public IReadOnlyList<T> Rows { get; private set; } = [];
    public T? Selected { get; private set; }

    public void Officers(IEnumerable<T> rows, string text, int category, int? selected,
        Func<T, (int Status, string Name, string City)> describe)
    {
        var term = text.Trim();
        Rows = _query.Apply(rows, row =>
        {
            var item = describe(row);
            return SearchTerms.Officer(item.Status, category, id(row), item.Name, item.City, term);
        });
        Selected = Rows.FirstOrDefault(row => id(row) == selected);
    }

    public void Records(IEnumerable<T> rows, string text, int? selected, Func<T, string> label)
    {
        var term = text.Trim();
        Rows = _query.Apply(rows, row => SearchTerms.Contains(label(row), term));
        Selected = Rows.FirstOrDefault(row => id(row) == selected) ?? Rows.FirstOrDefault();
    }
}

internal static class RelationshipReport
{
    public static bool Matches(string text, string query) => SearchTerms.Contains(text, query.Trim());
    public static int? Distance(double value) => value >= 51 ? null : (int)value;
}

// UI-thread command. Invalidation discards the response, never retries a submitted write.
internal sealed class LiveCommand
{
    private long generation;
    public bool IsBusy { get; private set; }
    public long Generation => generation;
    private long active;
    public bool Current => IsBusy && active == generation;
    public void Invalidate() => generation++;

    public async Task<bool> RunAsync<T>(bool allowed, Func<Task<T>> execute, Func<bool> current,
        Action<T> publish, Action<string> error)
    {
        if (!allowed || IsBusy) return false;
        IsBusy = true;
        var ticket = generation;
        active = ticket;
        bool Valid()
        {
            if (ticket != generation) return false;
            try { return current() && ticket == generation; }
            catch (Exception ex)
            {
                if (ticket == generation) error(ex.Message);
                return false;
            }
        }
        try
        {
            if (!Valid()) return false;
            var result = await execute();
            if (!Valid()) return false;
            publish(result);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            if (Valid()) error(ex.Message);
            return false;
        }
        finally { IsBusy = false; }
    }
}

internal sealed class LiveCommands<TReader>(ILiveSession<TReader> session, Action<bool> busy, Action<string> error)
{
    private readonly LiveCommand command = new();
    public bool IsBusy => command.IsBusy;
    public void Invalidate() => command.Invalidate();

    private async Task<bool> Run<T>(Func<Task<T>> execute, Func<bool> current, Action<T> publish,
        GameCapability capability, Func<SessionKey> key)
    {
        if (IsBusy) return false;
        try
        {
            return await command.RunAsync(true, () =>
            {
                using var access = GameAccess.For(capability, key,
                    () => command.Current ? null : "实时会话已失效。");
                var ticket = access.Begin(capability);
                busy(true);
                if (!current() || !command.Current) throw new OperationCanceledException();
                return access.Submit(ticket, execute);
            }, current, publish, error);
        }
        finally { busy(false); }
    }

    private SessionKey OfficerKey(int pid, string operation) =>
        pid > 0 ? new SessionKey(pid, command.Generation.ToString(), operation)
                : throw new InvalidOperationException("游戏进程编号无效，请重新选择。");

    public Task<bool> ReadAsync<T>(int pid, Func<TReader, T> read, Func<bool> current, Action<T> publish) =>
        Run(() => session.ReadAsync(pid, read), current, publish, GameCapability.Officer,
            () => OfficerKey(pid, "Read"));

    public Task<bool> WriteAsync<T>(int pid, Func<TReader, T> write, Func<bool> current, Action<T> publish) =>
        Run(() => session.WriteAsync(pid, write), current, publish, GameCapability.Officer,
            () => OfficerKey(pid, "Write"));

    public Task<bool> WriteVerifiedAsync<T, TBattle>(int pid, Func<TReader, T> write, Func<bool> current,
        OfficerTarget<TBattle> expected, Func<T, OfficerTarget<TBattle>> identify, Action<T> publish) =>
        WriteAndCheckAsync(pid, write, current, expected, identify, publish);

    public Task<bool> WriteVerifiedAsync<T, TCategory>(int pid, Func<TReader, T> write, Func<bool> current,
        RecordTarget<TCategory> expected, Func<T, RecordTarget<TCategory>> identify, Action<T> publish) =>
        WriteAndCheckAsync(pid, write, current, expected, identify, publish);

    private Task<bool> WriteAndCheckAsync<T, TTarget>(int pid, Func<TReader, T> write, Func<bool> current,
        TTarget expected, Func<T, TTarget> identify, Action<T> publish) where TTarget : struct, IEquatable<TTarget> =>
        WriteAsync(pid, write, current, result =>
        {
            if (!expected.Equals(identify(result)))
                throw new InvalidDataException("写入已提交，但回读身份不符，请重新读取当前战局。");
            // 回读识别也可能触发离页或目标切换，过期的提交只丢弃响应。
            if (!command.Current || !current() || !command.Current) throw new OperationCanceledException();
            publish(result);
        });

    // The read-only catalog supplies the process and battle identity. A write ticket can only
    // be created later, after RandomizeAsync has prepared and verified that identity.
    public async Task<bool> ReadScopeAsync<T>(Func<string> source, Func<TReader, T> read, Action<T> publish)
    {
        if (IsBusy) return false;
        string path = source();
        bool Current() => string.Equals(source(), path, StringComparison.OrdinalIgnoreCase);
        try
        {
            return await command.RunAsync(true, () =>
            {
                if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("请先选择游戏主程序。");
                busy(true);
                if (!Current() || !command.Current) throw new OperationCanceledException();
                return session.ForGameAsync(path, false, read);
            }, Current, publish, error);
        }
        finally { busy(false); }
    }

    public async Task<bool> RandomizeAsync<TPlan, T>(Func<string> source, Func<TReader, TPlan> prepare,
        Func<TPlan, bool> confirm, Func<TReader, TPlan, T> apply, Action<T> publish, Func<TPlan, SessionKey> key)
    {
        if (IsBusy) return false;
        string? target = null;
        bool Current() => target is null || string.Equals(source(), target, StringComparison.OrdinalIgnoreCase);
        try
        {
            return await command.RunAsync(true, async () =>
            {
                string path = source();
                if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("请先选择游戏主程序。");
                target = path;
                busy(true);
                if (!Current() || !command.Current) throw new OperationCanceledException();
                var plan = await session.ForGameAsync(path, false, prepare);
                if (!Current() || !command.Current) throw new OperationCanceledException();
                using var access = GameAccess.For(GameCapability.Officer, () => key(plan),
                    () => Current() && command.Current ? null : "实时会话已失效。");
                var ticket = access.Begin(GameCapability.Officer);
                if (!ticket.Check.Supported) throw new InvalidOperationException(ticket.Check.Reason);
                if (!confirm(plan) || !Current() || !command.Current) throw new OperationCanceledException();
                return await access.Submit(ticket, () => session.ForGameAsync(path, true, reader => apply(reader, plan)));
            }, Current, publish, error);
        }
        finally { busy(false); }
    }

    public Task<bool> RelationshipsAsync<T>(Func<string> source, bool writable, double distance,
        Func<TReader, int?, T> apply, Action<T> publish)
    {
        string? target = null;
        bool captured = false;
        var hops = RelationshipReport.Distance(distance);
        return Run(() => session.ForGameAsync(target!, writable, reader => apply(reader, hops)),
            () =>
            {
                string path = source();
                if (!captured)
                {
                    target = path;
                    captured = true;
                }
                return string.Equals(target, path, StringComparison.OrdinalIgnoreCase);
            }, publish, GameCapability.Relationships,
            // 空配置仍由适配器选择唯一候选，票据标签不作为主程序路径传入。
            () => new SessionKey(0, command.Generation.ToString(),
                string.IsNullOrWhiteSpace(target) ? "自动选择" : "指定路径:" + target));
    }
}

internal readonly record struct OfficerTarget<TBattle>(int Id, TBattle Battle);
internal readonly record struct RecordTarget<TCategory>(int Id, TCategory Category, long Identity);

internal static class LiveRules
{
    public static bool SameProcess(int? processId, int battleProcessId) => processId == battleProcessId;

    public static void RequireProcess(int expected, int actual)
    {
        if (!SameProcess(expected, actual))
            throw new InvalidDataException("读取的战局与所选游戏进程不符，请重新读取当前战局。");
    }

    public static void RequireOfficer<TBattle>(OfficerTarget<TBattle> expected, OfficerTarget<TBattle> actual)
    {
        if (expected != actual)
            throw new InvalidDataException("读取的战局或武将不符，请重新读取当前战局。");
    }

    public static void RequireCategory<TCategory>(TCategory selected, IEnumerable<TCategory> categories)
    {
        if (!CategoryMatches(selected, categories))
            throw new InvalidDataException("读取的战局数据表类别不符，请重新读取当前表。");
    }

    public static bool CanReadOfficer(bool active, int? processId, int battleProcessId, bool selected, bool listed) =>
        active && SameProcess(processId, battleProcessId) && selected && listed;

    public static bool CanEditOfficer<TBattle>(bool ownsRow, bool sameSnapshot,
        OfficerTarget<TBattle> selected, OfficerTarget<TBattle> snapshot) =>
        ownsRow && sameSnapshot && selected == snapshot;

    public static bool CanEditRecord<TCategory>(bool active, TCategory category, RecordTarget<TCategory> row,
        bool selected, bool listed) =>
        active && selected && listed && EqualityComparer<TCategory>.Default.Equals(category, row.Category);

    public static bool CategoryMatches<TCategory>(TCategory category, IEnumerable<TCategory> rows) =>
        rows.All(value => EqualityComparer<TCategory>.Default.Equals(category, value));


    public static string SharedPath(string executable) =>
        Path.Combine(Path.GetDirectoryName(executable)!, "0010_SC", "fixdataex.s14");

    public static bool CanSaveRecord(bool ownsRow, int editableCount) => ownsRow && editableCount > 0;
    public static bool CanPlace(int status) => status is 4 or 5 or 7 or 9;
    public static bool AllowsForce(int status, int force) => force is > 0 and < 46 || force == 0 && status != 4;
    public static bool AllowsCity(int city, int owner, int force) => city is >= 1 and <= 46 && (force == 0 || owner == force);

    public const int FormationCount = 10;

    public static bool HasAllFormations(IEnumerable<int> keys) =>
        keys.Order().SequenceEqual(Enumerable.Range(1, FormationCount));

    public static string? ValidatePlacement(int status, bool available, int? city, int? force, bool dirty,
        IEnumerable<int> forces, IEnumerable<(int Id, int Owner)> cities)
    {
        if (!CanPlace(status) || !available) return "当前武将不能安排登场或调动。";
        if (PlacementError(city, force, dirty) is { } reason) return reason;
        if (force is not int owner || !AllowsForce(status, owner) || (owner != 0 && !forces.Contains(owner)))
            return "请选择当前战局中的有效势力。";
        return cities.Any(item => item.Id == city && AllowsCity(item.Id, item.Owner, owner))
            ? null : "请选择符合归属条件的城市。";
    }

    public static string? PlacementError(int? city, int? force, bool dirty) =>
        city is null ? "请选择登场城市。" :
        force is null ? "请选择势力或在野。" :
        dirty ? "请先应用表单里的改动，再安排登场或调动。" : null;

    public static bool Changed<T>(IEnumerable<KeyValuePair<T, string>> fields, Func<T, string> original,
        IEnumerable<int> formations, IEnumerable<int> previous) =>
        fields.Any(pair => pair.Value != original(pair.Key)) || !formations.SequenceEqual(previous);

    public static string? RecordError(string name, string value, bool text, bool signedWord, uint min, uint max,
        IEnumerable<uint>? choices)
    {
        if (text) return LiveRecordRules.TextError(name, value, min, max);
        if (signedWord) return LiveRecordRules.SignedWordError(name, value, out _);
        return LiveRecordRules.NumberError(name, value, min, max, () => choices, out _);
    }

    internal static string[] OfficerTokens(string value, bool trim = false) =>
        value.Split([',', '，', '、', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries |
            (trim ? StringSplitOptions.TrimEntries : StringSplitOptions.None));

    internal static (int[] Current, int[] Additional, bool IncludeZero) OfficerChoices(
        string value, int min, int count, IEnumerable<int> options)
    {
        var available = options.ToHashSet();
        var current = OfficerTokens(value).Select(text => int.TryParse(text, out int id) ? id : -1)
            .Where(id => id >= min).ToArray();
        return (current, current.Except(available).ToArray(), count == 1 && available.Contains(0));
    }

    internal static string OfficerSelection(string original, int count, int min, int[] selected)
    {
        if (count != 1) return string.Join(", ", selected);
        if (selected is [int id]) return id.ToString();
        return min == 0 ? "0" : original;
    }

    public static string? OfficerError(string name, string value, bool text, int count, int min, int max)
    {
        if (text) return value.Length > max || value.Any(char.IsControl) ? $"{name}须为不超过 {max} 个字的文本。" : null;
        var items = OfficerTokens(value, trim: true);
        if (items.Length > count || (count == 1 && items.Length != 1)) return $"{name}最多可填 {count} 项。";
        return items.Any(item => !int.TryParse(item, out int number) || number < min || number > max)
            ? $"{name}须填写 {min}–{max} 的整数。" : null;
    }
}
