namespace LiKanhaiTools;

// A record query has no process target. Only a verified game result may mark a write.
internal sealed record BiliAction(bool Record, string Target, Func<int?, Task<(string Text, bool Written)>> Execute);

internal sealed class BiliDecisions(BiliSession session)
{
    public long SettingsVersion { get; private set; }
    public bool IsChecking { get; private set; }

    public void ChangeSettings() => ++SettingsVersion;

    public bool CanApply(long version) => !session.Closed && SettingsVersion == version;

    public T Persist<T>(bool enabled, bool reset, Func<IReadOnlyDictionary<string, double>> export,
        Func<IReadOnlyDictionary<string, double>, T> prepare, Action<T> write)
    {
        var deadlines = !reset && enabled ? export() : new Dictionary<string, double>();
        var updated = BiliInput.Commit(prepare(deadlines), write);
        ChangeSettings();
        return updated;
    }

    public async Task DispatchAsync(IEnumerable<BiliAction> actions, int? pid, Action saveCooldown,
        Action<string, bool> publish, Action<string> result, Action<string> status, Action<string, string, bool> log)
    {
        long source = session.Version, target = session.TargetVersion, settings = SettingsVersion;
        bool Current() => CanApply(settings) && source == session.Version;
        bool GameCurrent() => Current() && target == session.TargetVersion;

        foreach (var action in actions)
        {
            bool Valid() => action.Record ? Current() : GameCurrent();
            if (!Current()) return;
            if (!Valid()) continue;
            if (!action.Record && pid is null)
            {
                result("收到查询指令，但游戏尚未连接。");
                log("游戏查询", $"收到“{action.Target}”指令，但未选择游戏进程。", false);
                continue;
            }
            try
            {
                var state = await session.RunAsync(action.Record, Valid,
                    () => ExecuteCommand(action, pid, GameCurrent),
                    outcome =>
                    {
                        if (!action.Record && outcome.Written) CommitCooldown(saveCooldown, GameCurrent, status, log);
                    },
                    outcome => publish(outcome.Text, action.Record));
                if (Valid() && state == CommandQueue.Outcome.Full)
                {
                    result("战绩查询排队已满，请稍后再试");
                    log("战绩查询队列", "待处理请求已满（64条），本条请求未入队。", true);
                }
            }
            catch (Exception error)
            {
                if (!Valid()) continue;
                ReportFailure(action, error, result, log);
            }
        }
    }

    private Task<(string Text, bool Written)> ExecuteCommand(BiliAction action, int? pid, Func<bool> gameCurrent)
    {
        if (action.Record) return action.Execute(null);
        if (pid is not > 0) throw new InvalidOperationException("游戏进程编号无效，请重新选择。");
        if (string.IsNullOrWhiteSpace(action.Target)) throw new InvalidOperationException("游戏指令缺少目标。");
        using var access = GameAccess.For(GameCapability.Broadcast,
            () => new SessionKey(pid.Value, $"{session.Version}/{session.TargetVersion}/{SettingsVersion}", action.Target),
            () => gameCurrent() ? null : "直播目标或设置已变化。");
        return access.Submit(access.Begin(GameCapability.Broadcast), () => action.Execute(pid));
    }

    private static void CommitCooldown(Action saveCooldown, Func<bool> gameCurrent, Action<string> status,
        Action<string, string, bool> log)
    {
        // Finish the original write even if the selected target changed while awaiting it.
        try { saveCooldown(); }
        catch (Exception error)
        {
            if (gameCurrent()) status("资源已写入并回读，但冷却设置保存失败：" + error.Message);
            log("个人设置保存", error.ToString(), true);
        }
    }

    private static void ReportFailure(BiliAction action, Exception error, Action<string> result,
        Action<string, string, bool> log)
    {
        string operation = action.Record ? "战绩查询" : "游戏查询";
        result(error is BiliPublicationException ? error.Message : operation + "失败：" + error.Message);
        log(operation, error.ToString(), true);
    }

    public Func<bool> CaptureCheck()
    {
        long source = session.Version, target = session.TargetVersion, settings = SettingsVersion;
        return () => CanApply(settings) && source == session.Version && target == session.TargetVersion;
    }

    public async Task CheckAsync<T>(Func<Task<T>> run, Action<T> publish, Action<Exception> fail)
    {
        if (IsChecking || session.Closed) return;
        IsChecking = true;
        var current = CaptureCheck();
        try
        {
            T output = await run();
            if (current()) publish(output);
        }
        catch (Exception error)
        {
            if (current()) fail(error);
        }
        finally { IsChecking = false; }
    }
}

// UI-thread state. A connection and its later responses have different overlay defaults.
internal sealed class BiliTargets
{
    private readonly Dictionary<(string Feature, string Detail), DateTimeOffset> _errors = [];
    private bool _openedForResult;
    public long OverlayVersion { get; private set; }

    public static int? Target(int? current, IEnumerable<int> ids)
    {
        var available = ids.ToArray();
        return current is int id && available.Contains(id) ? id :
            available.Length == 0 ? null : available[0];
    }

    public static bool Feature(IReadOnlyDictionary<string, bool> features, string key, bool connecting = false) =>
        features.GetValueOrDefault(key, !connecting);

    public static bool OpenOnConnect(IReadOnlyDictionary<string, bool> features, bool realClient, bool open) =>
        realClient && !open && Feature(features, "record", connecting: true);

    public static bool OpenForSwitch(string key, bool enabled, bool running, bool open) =>
        key == "record" && enabled && running && !open;

    public void CloseOverlay() => ++OverlayVersion;
    public void BeginConnection() => _openedForResult = false;

    public bool OpenForResult(bool record, bool connectedToClient, long version, bool open)
    {
        if (record || !connectedToClient || version != OverlayVersion || open || _openedForResult) return false;
        _openedForResult = true;
        return true;
    }

    public static (int CityId, string Resource, int Minutes)[] Active(
        IReadOnlyDictionary<(string Resource, int CityId), double> values, double now) =>
        ActiveSeconds(values, now).Select(item => (item.CityId, item.Resource, (item.Seconds + 59) / 60)).ToArray();

    public static (int CityId, string Resource, int Seconds)[] ActiveSeconds(
        IReadOnlyDictionary<(string Resource, int CityId), double> values, double now) =>
        values.Where(pair => pair.Value > now)
            .OrderBy(pair => pair.Key.CityId)
            .ThenBy(pair => pair.Key.Resource, StringComparer.Ordinal)
            .Select(pair => (pair.Key.CityId, pair.Key.Resource, (int)Math.Ceiling(pair.Value - now)))
            .ToArray();

    public static bool Reset(Func<bool> persist, Action clear)
    {
        if (!persist()) return false;
        clear();
        return true;
    }

    public bool AllowLog(string feature, string detail, bool error, DateTimeOffset now)
    {
        if (!error) return true;
        var key = (feature, detail);
        if (_errors.TryGetValue(key, out var last) && now - last < TimeSpan.FromSeconds(30)) return false;
        if (_errors.Count >= 500 && !_errors.ContainsKey(key))
            _errors.Remove(_errors.MinBy(item => item.Value).Key);
        _errors[key] = now;
        return true;
    }
}
