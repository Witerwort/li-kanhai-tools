using System.Windows;
using LiKanhaiTools.Native.Bili;
using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Compatibility;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records;
using MessageBox = System.Windows.MessageBox;

namespace LiKanhaiTools.Native;

internal sealed partial class NativeBiliPreview
{
    private void AddMessage(BiliDanmakuMessage message)
    {
        var viewer = new Viewer(IsDouyin ? "douyin" : "bili", message.UserId ?? "", message.UserName);
        if (message.IdentityOnly)
        {
            if (!IsDouyin || message.FromPage || message.SentAt is not null || message.GiftId is not null ||
                string.IsNullOrEmpty(message.MessageId) || !viewer.Identified) return;
            if (_pointRules.Enabled) ObservePoints(viewer, message);
            if (!message.LateIdentity && !message.HistoryAlreadyDisplayed && PointService.IsQuery(message.Text))
                ShowMessage(message);
            return;
        }
        var features = AudienceFeatures(message, viewer.Identified);
        if (_pointRules.Enabled) ObservePoints(viewer, message);
        if (TryQuizMessage(message, viewer)) return;
        if (message.GiftId != null && !_pointRules.Enabled) return;
        if (message.LateIdentity)
        {
            if (!_pointRules.Enabled) return;
            // The DOM already handled free commands. Retry only a previously unidentified payment or balance query.
            features = new(false, false, features.Troops && _pointRules.Troops > 0,
                features.Gold && _pointRules.Gold > 0, features.Food && _pointRules.Food > 0);
        }
        if (message.HistoryAlreadyDisplayed)
        {
            // Keep the live row visible for any write. The initial display already
            // handled read-only queries, so do not send those a second time.
            features = features with { Officer = false, Record = false };
            if (DanmakuDispatcher.Dispatch(message.Text, features).Count == 0) return;
        }
        if (!message.LateIdentity) ShowMessage(message);
        if (message.GiftId == null) _ = DispatchCommandAsync(message.Text, features, viewer);
    }

    private void ShowMessage(BiliDanmakuMessage message)
    {
        var row = new DisplayMessage(
            message.ReceivedAt.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss"),
            string.IsNullOrWhiteSpace(message.UserName) ? "匿名用户" : message.UserName, message.Text);
        if (_feed.Add(row)) ScrollToLatest(row);
    }

    private void ScrollToLatest(DisplayMessage row)
    {
        try { _table.ScrollIntoView(row); }
        catch (InvalidOperationException) { /* Not laid out yet. */ }
    }

    private void FeatureChanged(string key, bool enabled)
    {
        if (_updatingFeatures || _disposed) return;
        var features = new Dictionary<string, bool>(_settings.Features, StringComparer.Ordinal)
        {
            [key] = enabled,
        };
        if (!PersistSettings(_settings with { Features = features }))
        {
            _updatingFeatures = true;
            try
            {
                if (_featureBoxes.TryGetValue(key, out var box))
                    box.IsChecked = BiliTargets.Feature(_settings.Features, key);
            }
            finally { _updatingFeatures = false; }
            return;
        }
        UpdateOverlayHeader();
        if (BiliTargets.OpenForSwitch(key, enabled, _douyin is not null || _biliWeb?.IsReceiving == true,
            _overlay is not null)) ToggleOverlay();
        AppendLog("功能开关", $"{FeatureName(key)} → {(enabled ? "开" : "关")}");
    }

    private static string FeatureName(string key) => key switch
    {
        "officer" => "武将查询", "record" => "战绩查询",
        "troops" => "弹幕加兵", "gold" => "弹幕加钱", "food" => "弹幕加粮",
        _ => key,
    };

    private bool PersistSettings(LegacySettingsReader.BiliSettings candidate, bool reset = false)
    {
        try
        {
            _settings = _decisions.Persist(candidate.CooldownEnabled, reset,
                () => _cooldown.Export(Now()), deadlines => candidate with { CityCooldowns = deadlines }, value =>
            {
                if (_save is not null) _save();
                else LegacySettingsWriter.SaveBiliSettings(_installDirectory, value);
            });
            InvalidatePendingResources();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or System.Text.Json.JsonException)
        {
            _status.Text = "设置保存失败：" + error.Message;
            AppendLog("个人设置保存", error.ToString(), "【错误】");
            return false;
        }
    }

    private DanmakuFeatures CurrentFeatures() => new(
        BiliTargets.Feature(_settings.Features, "officer"),
        BiliTargets.Feature(_settings.Features, "record"),
        BiliTargets.Feature(_settings.Features, "troops"),
        BiliTargets.Feature(_settings.Features, "gold"),
        BiliTargets.Feature(_settings.Features, "food"));

    // A delayed page observation must not move to a new target or use changed amounts.
    private void InvalidatePendingResources()
    {
        _resourceContextSince = DateTimeOffset.Now;
        InvalidateQuizResource();
    }

    private DanmakuFeatures AudienceFeatures(BiliDanmakuMessage? message = null, bool identified = false)
    {
        var features = CurrentFeatures();
        if (message is not { } row) return features;
        return BiliInput.CurrentResources(IsDouyin, _resourceContextSince, row.ReceivedAt, row.FromPage, row.UnconfirmedHistory) &&
            (!IsWebLogin || _start is not null || BiliInput.CurrentWebResources(identified, _resourceContextSince, row.SentAt))
            ? features : features with { Troops = false, Food = false, Gold = false };
    }

    private void UpdateOverlayHeader() => _overlay?.SetHeader(BiliOverlayText.BuildHeader(AudienceFeatures()));

    private void RefreshGames()
    {
        if (_start is not null || _disposed) return;
        RefreshGamesFrom(NativeGameReader.ListGameProcesses);
    }

    private void RefreshGamesFrom(Func<IReadOnlyList<(int Id, string Name)>> scan)
    {
        if (_disposed) return;
        try
        {
            var current = (_games.SelectedItem as GameProcess)?.Id;
            var games = scan()
                .Select(item => new GameProcess(item.Id, item.Name)).ToArray();
            _games.ItemsSource = games;
            _games.DisplayMemberPath = nameof(GameProcess.Label);
            int? target = BiliTargets.Target(current, games.Select(game => game.Id));
            _games.SelectedItem = games.FirstOrDefault(game => game.Id == target);
            UpdateGameStatus();
        }
        catch (Exception error)
        {
            _session.ChangeTarget();
            InvalidatePendingResources();
            _games.SelectedItem = null;
            _games.ItemsSource = null;
            _gameStatus.Text = "游戏连接：未连接（进程扫描失败），请刷新后重新选择游戏进程。";
            _queryResult.Text = "读取游戏进程失败：" + error.Message;
            AppendLog("游戏进程扫描", error.ToString(), "【错误】");
        }
    }

    private void UpdateGameStatus()
    {
        _session.ChangeTarget();
        InvalidatePendingResources();
        if (_games.SelectedItem is GameProcess game)
        {
            _gameStatus.Text = $"游戏连接：已连接 {game.Name} (PID {game.Id})；武将/五维/关系网/今日牢房/资源指令读取该进程，自检不写入。";
            return;
        }
        _gameStatus.Text = "游戏连接：未连接（未找到 SAN14PK_SC 进程）；武将查询、五维、关系网、今日牢房与城市资源指令不可用，请先运行游戏并进入剧本后刷新。";
    }

    private sealed record GameProcess(int Id, string Name)
    {
        public string Label => $"{Name} (PID {Id})";
    }

    private Task HandleCommandAsync(string text) => DispatchCommandAsync(text, CurrentFeatures());

    private Task DispatchCommandAsync(string text, DanmakuFeatures features, Viewer? audience = null)
    {
        if (_disposed || (_start is not null && (_query is null || _execute is null || _saveCooldown is null)))
            return Task.CompletedTask;
        long overlay = _targets.OverlayVersion;
        var snapshot = _settings;
        var valid = _decisions.CaptureCheck();
        int? pid = (_games.SelectedItem as GameProcess)?.Id;

        Task<string> QueryAsync(RecordCommand command) => _query is null
            ? _commands.QueryAsync(command, snapshot) : _query(command.Target);

        async Task<CommandExecution> ExecuteAsync(int processId, DanmakuAction action)
        {
            if (action.Kind != DanmakuActionKind.Resource || audience is null)
                return await ExecuteCoreAsync(processId, action);
            await _pointReady;
            if (_pointBlocked || !valid()) return new CommandExecution("积分设置不可用或已变化，未执行。", false);
            if (!_pointRules.Enabled) return await ExecuteCoreAsync(processId, action);

            // Gifts and adjustments admitted before this command must settle first.
            await _pointQueue.RunAsync(valid, () => Task.CompletedTask);
            var outcome = await _pointService.SpendAsync(audience, action.Resource!, async () =>
            {
                var execution = await ExecuteCoreAsync(processId, action);
                return (execution.Text, execution.ResourceWritten);
            }, valid);
            return new(outcome.Text, outcome.Written);
        }

        async Task<CommandExecution> ExecuteCoreAsync(int processId, DanmakuAction action)
        {
            if (_execute is null) return await _commands.ExecuteAsync(processId, action, snapshot);
            var outcome = await _execute(processId, action.Target);
            return new CommandExecution(outcome.Text, outcome.Written);
        }

        void Publish(string response, bool record)
        {
            _queryResult.Text = response;
            AddOverlayResult(response, snapshot.Overlay.DurationSeconds);
            if (_targets.OpenForResult(record, _start is null, overlay, _overlay is not null))
                ToggleOverlay();
        }

        var actions = DesktopServices.BiliActions(text, features, QueryAsync, ExecuteAsync);
        return _decisions.DispatchAsync(actions, pid,
            _saveCooldown ?? (() => LegacySettingsWriter.SaveBiliCooldowns(_installDirectory, _cooldown.Export(Now()))),
            Publish, message => _queryResult.Text = message, message => _status.Text = message,
            (feature, detail, failed) => AppendLog(feature, detail, failed ? "【错误】" : "【提示】"));
    }

    private void AddOverlayResult(string text, double seconds)
    {
        try
        {
            _overlayResults.Add(text.Replace("\r\n", "\n").Replace('\r', '\n'),
                TimeSpan.FromSeconds(seconds));
            SyncOverlayResults();
        }
        catch (Exception error)
        {
            AppendLog("悬浮字幕", "结果加入失败：" + error.Message, "【错误】");
        }
    }

    private void SyncOverlayResults() => _overlay?.ShowResults(_overlayResults.Snapshot());

    private void ExportCsv()
    {
        if (!_feed.CanExport)
        {
            _status.Text = "当前没有可导出的弹幕。";
            return;
        }
        var picker = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV 文件 (*.csv)|*.csv",
            DefaultExt = ".csv",
            FileName = $"danmaku_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
        };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            int count = _feed.ExportCsv(picker.FileName, _commands.Export);
            _status.Text = $"已导出 {count} 条弹幕。";
            AppendLog("弹幕导出", picker.FileName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _status.Text = "导出失败：" + error.Message;
            AppendLog("弹幕导出", error.ToString(), "【错误】");
        }
    }

    private void ClearMessages()
    {
        _feed.Clear();
        _overlayResults.Clear();
        SyncOverlayResults();
        AppendLog("弹幕列表", "已清空弹幕与字幕结果。");
    }

    private void RefreshFiltered()
    {
        _feed.Filter(_filter.Text);
        if (_feed.Visible.Count > 0) ScrollToLatest(_feed.Visible[^1]);
    }

    private void ShowCooldowns()
    {
        double now = Now();
        var active = BiliTargets.Active(_cooldown.Snapshot(), now)
            .Select(item => $"{NativeGameReader.DefaultCityName(item.CityId)}"
                + $"{ResourceLabel(item.Resource)}：剩余 {item.Minutes} 分钟")
            .ToArray();
        string message = active.Length == 0 ? "当前没有城市处于冷却中。" : string.Join(Environment.NewLine, active);
        AppendLog("城市冷却", message.Replace(Environment.NewLine, "；"));
        MessageBox.Show(message, "城市冷却", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ResetCooldowns()
    {
        if (_disposed || !BiliTargets.Reset(() => PersistSettings(_settings, reset: true), _cooldown.Clear)) return;
        _status.Text = "全部城市冷却已重置";
        AppendLog("城市冷却", "已重置全部城市冷却。");
    }

    private static string ResourceLabel(string resource) => resource switch
    {
        "troops" => "兵力", "gold" => "金钱", "food" => "粮草", _ => resource,
    };

    private Task RunSelfChecksAsync()
    {
        if (_disposed || (_start is not null && _check is null)) return Task.CompletedTask;
        int? pid = (_games.SelectedItem as GameProcess)?.Id;
        var snapshot = _settings;
        var directory = _installDirectory;
        async Task<IReadOnlyList<BiliCheck>> RunAsync()
        {
            AppendLog("启动自检", $"弹幕助手（原生 1.2 预览）；日志={BiliLog.Path ?? "不可写"}；检查在后台执行，继续使用外部记录器。");
            if (_check is not null) return [new BiliCheck(true, "启动自检", await _check())];
            return await Task.Run(() => BiliSelfCheck.Run(directory, snapshot, pid));
        }
        void Publish(IReadOnlyList<BiliCheck> checks)
        {
            var current = _decisions.CaptureCheck();
            foreach (var check in checks)
            {
                if (!current()) return;
                string prefix = check.Ok == true ? "【自检通过】"
                    : check.Ok == false ? "【错误】" : "【提示】";
                AppendLog(check.Feature, check.Detail, prefix);
            }
        }
        return _decisions.CheckAsync(RunAsync, Publish,
            error => AppendLog("启动自检", "自检异常：" + error, "【错误】"));
    }
}
