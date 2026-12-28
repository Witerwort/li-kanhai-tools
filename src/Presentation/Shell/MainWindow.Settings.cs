using System.Windows;
using LiKanhaiTools.Native.Game;
using System.Windows.Controls;
using LinkState = CityAdjacencyLauncher.LinkState;

namespace LiKanhaiTools;

public partial class MainWindow
{
    private readonly AllianceDiagnostics _allianceDiagnostics = new();
    private bool _readingAlliance;

    private void WatchAlliance()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += async (_, _) =>
        {
            if (!_saving && !_closingPrograms && _exeState.Alliance && !_exeState.AllianceUpgrade &&
                AllianceSwitch.IsEnabled && !_readingAlliance) await CollectAllianceAsync(false);
        };
        Closed += (_, _) => timer.Stop();
        timer.Start();
    }

    private async void AllianceDiagnostics_Click(object sender, RoutedEventArgs args) => await CollectAllianceAsync(true);

    private async Task CollectAllianceAsync(bool open)
    {
        if (_readingAlliance) return;
        _readingAlliance = true;
        string exe = _exe;
        try
        {
            var path = await _allianceDiagnostics.ArchiveAsync(exe);
            if (!IsLoaded || _exe != exe) return;
            if (open)
            {
                if (string.IsNullOrEmpty(path))
                    SetNotice(path == null ? "请在游戏运行时读取诊断，已有记录保存在工具目录的 logs 文件夹。" :
                        "已识别两阶段结算，本次游戏尚无攻城记录。");
                else
                {
                    SetNotice("败军归途诊断已保存到 " + path);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"))
                        { UseShellExecute = false, ArgumentList = { path } })?.Dispose();
                }
            }
            AllianceDiagnosticsButton.ToolTip = string.IsNullOrEmpty(path)
                ? "请在游戏退出前读取本次战局的败军归途诊断。" : path;
        }
        catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException or
            UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException or
            InvalidOperationException or NotSupportedException)
        {
            if (open) SetNotice("无法获取败军归途诊断。" + error.Message);
            AllianceDiagnosticsButton.ToolTip = error.Message;
        }
        finally { _readingAlliance = false; }
    }

    private AllianceOptions _allianceOptions = new();
    internal Action<AllianceAdvancedWindow>? AllianceAdvancedPreview { get; set; }

    private void AllianceAdvanced_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _closingPrograms || _model.IsDownloading || !AllianceAdvancedButton.IsEnabled) return;
        var dialog = new AllianceAdvancedWindow(_allianceOptions, AllianceSwitch.IsChecked == true,
            _exeState.AllianceUpgrade, _exeState.AllianceRelocation, _exeState.AllianceFrontierUpgrade, _exeState.AllianceLeaderRatioUpgrade);
        if (AllianceAdvancedPreview is { } preview) preview(dialog);
        else
        {
            dialog.Owner = this;
            dialog.ShowDialog();
        }
        if (dialog.Result is not { } options) return;
        _allianceOptions = options;
        AllianceSwitch.IsChecked = true;
        SetNotice("败军归途设置已确认，请点『保存并应用』后重启游戏。");
    }

    internal Action<AlliancePlayWindow>? AlliancePlayPreview { get; set; }

    private void AlliancePlay_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _closingPrograms || _model.IsDownloading) return;
        var dialog = new AlliancePlayWindow(_allianceOptions);
        if (AlliancePlayPreview is { } preview) preview(dialog);
        else
        {
            dialog.Owner = this;
            dialog.ShowDialog();
        }
    }

    private Dictionary<int, int> _policyWeights = VersionDllService.DefaultWeights
        .ToDictionary(pair => pair.Key, pair => pair.Value);
    private PatchService.FeatureState _exeState = new(false, false, false, false, false, "");
    private GateState _gateState = GateState.Unknown;
    private LinkState? _adjacencyState;
    private string? _sharedDataIssue;
    private string? _readFailure;
    private int[] _fakeNewsPoints = SettingsGuard.CurveDefaults(VersionDllService.DefaultFakeNewsPoints);
    private TradePriorityService.State _tradePriorityState = new(false, false, "未检测");
    private readonly Dictionary<Wpf.Ui.Controls.ToggleSwitch, TextBlock> _featureWarnings = new();
    private string? _battleFeatureIssue;
    private bool _suppressSwitch;
    private readonly CityShuffleFeature _cityShuffleFeature;
    private bool _cityShuffleSaved;
    private bool _cityShuffleNeedsUpgrade;
    private bool _cityShuffleSupported;
    private readonly SettingsEditor _editor = new();
    private readonly SettingsSource _source = new();
    private readonly Func<string?>? _pickExe;
    private readonly Func<bool>? _canChangeRoot;
    private readonly Action<string, string>? _savePath;
    private readonly LatestRequest _settingsVersion = new();
    private readonly Func<string, bool> _exeExists = File.Exists;
    private readonly Func<object, Task<string>>? _applyInput;
    private readonly Func<bool>? _editingFixed;
    private readonly Func<bool>? _fixedDirty;
    private readonly Action? _refreshTraits;
    private readonly Action? _refreshSettings;

    internal MainWindow(string directory, Func<string, bool> exists, Func<object, Task<string>> apply,
        Func<bool> editing, Func<bool> dirty, Action refreshTraits, Action refresh)
        : this(DesktopServices.Create(directory), false)
    {
        _root = directory;
        _exe = Path.Combine(directory, "SAN14PK_SC.exe");
        ExeBox.Text = _exe;
        _exeState = _exeState with { SupportsEffects = true };
        _exeExists = exists;
        _applyInput = apply;
        _editingFixed = editing;
        _fixedDirty = dirty;
        _refreshTraits = refreshTraits;
        _refreshSettings = refresh;
        _source = new SettingsSource(ready: true);
    }

    internal MainWindow(string directory, Func<string, bool> exists, Func<string?> pick,
        Func<bool> canChange, Action<string, string> save, Action refresh,
        Func<bool> confirm, Func<string, string> backup, Func<object, Task<string>> apply)
        : this(directory, exists, apply, () => false, () => false, () => { }, refresh)
    {
        _pickExe = pick;
        _canChangeRoot = canChange;
        _savePath = save;
    }

    private string? PickExecutable()
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Filter = "游戏主程序 (*.exe)|*.exe", InitialDirectory = Directory.Exists(_root) ? _root : AppContext.BaseDirectory };
        return picker.ShowDialog(this) == true ? picker.FileName : null;
    }

    private string DataPath => Path.Combine(_root, "0010_SC", "fixdataex.s14");
    private async void ReadOnStartup(object sender, RoutedEventArgs e)
    {
        Loaded -= ReadOnStartup;
        await RunSourceAsync((current, reload, _) => _source.RefreshAsync(current, reload));
    }

    private bool ConfirmSettingsDiscard() =>
        _source.CanDiscard(SnapshotSettings(), () => System.Windows.MessageBox.Show(this,
            "功能设置有未应用的修改。要放弃这些修改并继续吗？", "功能设置",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await RunSourceAsync((current, reload, _) => _source.RefreshAsync(current, reload, ConfirmSettingsDiscard));

    private async void ChooseExe_Click(object sender, RoutedEventArgs e) =>
        await RunSourceAsync((current, reload, changed) => _source.ChooseAsync(_pickExe ?? PickExecutable, current,
            _canChangeRoot ?? (() => _rosterSource?.CanChangeConfiguredRoot() != false),
            _exeExists, _savePath ?? _settings.Save, changed, reload, ConfirmSettingsDiscard));

    private void BindPath(string root, string exe)
    {
        if (!string.Equals(_exe, exe, StringComparison.OrdinalIgnoreCase))
        {
            _cityShuffleSaved = _cityShuffleNeedsUpgrade = _cityShuffleSupported = false;
            _ = _cityShuffleFeature.InvalidateCityShuffleTargetAsync();
        }
        _source.Invalidate();
        SetCustomTraits28(null, false);
        BindObserverSave(false, false);
        BindAlliance(false, false);
        BindLegion(null);
        _root = root;
        _exe = exe;
        ExeBox.Text = exe;
        UpdateRootHint();
        ClearAppliedEffects();
        _rosterSource?.ConfiguredRootChanged();
    }

    private void SetSettingsBusy(bool busy)
    {
        _saving = busy;
        GamePage.IsEnabled = !busy && !_model.IsDownloading;
        PersonalityHost.IsEnabled = OfficerHost.IsEnabled = !busy;
        PersonalityNav.IsEnabled = OfficerNav.IsEnabled = !busy;
    }

    private async Task RunSourceAsync(Func<Func<bool>, Func<Task>, Action<string, string>, Task<string?>> run)
    {
        if (_saving || _closingPrograms || _model.IsDownloading) return;
        string root = _root, exe = _exe;
        long version = _settingsVersion.Begin();
        bool Current() => _settingsVersion.Current(version) && !_closingPrograms &&
            !_model.IsDownloading && _root == root && _exe == exe;
        void Changed(string selectedRoot, string selectedExe)
        {
            root = selectedRoot;
            exe = selectedExe;
            BindPath(root, exe);
        }
        SetSettingsBusy(true);
        try
        {
            bool reading = false;
            async Task Reload()
            {
                reading = true;
                await ReloadSettingsAsync(Current);
                reading = false;
                if (!Current()) return;
                if (_readFailure != null && _model.Notice == _readFailure) SetNotice("");
                _readFailure = null;
            }
            string? message = await run(Current, Reload, Changed);
            if (Current() && message is not null)
            {
                if (reading) _readFailure = message;
                SetNotice(message);
            }
        }
        finally { SetSettingsBusy(false); }
    }

    private Task ReloadSettingsAsync(Func<bool> current) =>
        _source.ReloadAsync(current, () => ReadSettingsAsync(current));

    private async Task ReadSettingsAsync(Func<bool> current)
    {
        SetCustomTraits28(null, false);
        BindObserverSave(false, false);
        BindAlliance(false, false);
        BindLegion(null);
        if (_refreshSettings is not null)
        {
            _refreshSettings();
            if (current()) _source.Remember(SnapshotSettings());
            return;
        }
        ClearAppliedEffects();
        UpdateRootHint();
        string root = _root, exe = _exe, data = DataPath;
        var game = _services.Game;
        await SettingsSource.ReadAsync(() => game.Read(root, exe, data), current, snapshot =>
        {
            var availability = DesktopServices.DescribeSettings(snapshot);
            _suppressSwitch = true;
            try
            {
                BindSettings(snapshot, availability);
                if (current()) _source.Remember(SnapshotSettings());
            }
            finally { _suppressSwitch = false; }
        });
    }

    private void BindSettings(SettingsInspection snapshot, SettingsAvailability availability)
    {
        _adjacencyState = snapshot.Adjacency;
        _sharedDataIssue = snapshot.Executable.OfflineLayout
            ? snapshot.Executable.Detail : availability.SharedDataIssue;
        AdjacencySwitch.ToolTip = snapshot.AdjacencyDetail;
        _exeState = snapshot.Executable;
        BindCustomTraits28(_exeState.CustomTraits28);
        _gateState = snapshot.Gates;
        bool hasExe = snapshot.HasExe;
        _tradePriorityState = snapshot.Trade;
        TradePrioritySwitch.ToolTip = _tradePriorityState.Message;
        CustomSuccessionSwitch.IsChecked = snapshot.IsCustomSuccessionEnabled;
        MufuSwitch.IsChecked = snapshot.IsMufuEnabled;
        MufuSwitch.ToolTip = snapshot.MufuStatus;
        bool dllFakeNews = snapshot.IsFakeNewsEnabled;
        _fakeNewsPoints = snapshot.Curve.ToArray();
        FakeNewsSwitch.ToolTip = dllFakeNews ? "已启用；" + string.Join(" / ", _fakeNewsPoints.Select(x => x + "%")) + "（重启游戏生效）" : "未启用；可拖动六个节点调整基础成功率";
        _policyWeights = SettingsEditor.WeightsForPath(snapshot.Weights, VersionDllService.DefaultWeights);
        GateSwitch.ToolTip = _exeState.CustomTraits28.HasValue && availability.CanSetGate && !availability.GateEnabled
            ? availability.GateData ? "未启用。地图已地区化，勾选并保存后启用当前主程序的关隘功能。"
                : "未启用（保留原始关隘）"
            : availability.GateHint;
        HookSwitch.ToolTip = availability.HookHint;
        YangpingSwitch.ToolTip = availability.YangpingHint;
        HeartSwitch.ToolTip = availability.HeartHint;
        PolicySwitch.ToolTip = availability.PolicyHint;
        TooltipSwitch.ToolTip = availability.TooltipHint;

        AdjacencySwitch.IsChecked = _adjacencyState == LinkState.Enabled;
        HookSwitch.IsChecked = availability.HookChecked;
        YangpingSwitch.IsChecked = availability.YangpingChecked;
        HeartSwitch.IsChecked = availability.HeartChecked;
        PolicySwitch.IsChecked = availability.PolicyChecked;
        GateSwitch.IsChecked = availability.GateEnabled;
        FakeNewsSwitch.IsChecked = dllFakeNews;
        bool speedFour = snapshot.IsSpeedFourEnabled;
        bool damageRepair = snapshot.IsDamageRepairEnabled;
        _battleFeatureIssue = snapshot.BattleFeatureIssue;
        SpeedFourSwitch.IsChecked = speedFour;
        DamageRepairSwitch.IsChecked = damageRepair;
        TradePrioritySwitch.IsChecked = _tradePriorityState.Enabled;
        TooltipSwitch.IsChecked = _exeState.Tooltip;
        BindObserverSave(_exeState.SupportsObserverSave, _exeState.ObserverSave);
        BindAlliance(_exeState.SupportsAlliance, _exeState.Alliance, _exeState.AllianceIssue);
        BindLegion(_exeState);
        BindCityShuffleState(snapshot.SupportsCityShuffle, snapshot.IsCityShuffleEnabled, snapshot.CityShuffleNeedsUpgrade);
        BindPersonalityEffects(availability);
        BindSettingsAvailability(snapshot, availability, hasExe);
    }

    internal void BindCityShuffleState(bool supported, bool enabled, bool needsUpgrade)
    {
        _cityShuffleSupported = supported;
        _cityShuffleSaved = enabled;
        _cityShuffleNeedsUpgrade = needsUpgrade;
        _ = _cityShuffleFeature.BindAsync(_exe, supported, enabled, needsUpgrade);
    }

    private LegionSettings _legionDraft = new();

    private void BindLegion(PatchService.FeatureState? state)
    {
        bool previous = _suppressSwitch;
        _suppressSwitch = true;
        try
        {
            _legionDraft = state?.Legion ?? new();
            LegionSwitch.IsChecked = _legionDraft.Enabled;
            LegionSwitch.IsEnabled = state?.SupportsLegion == true;
            LegionSwitch.ToolTip = state?.LegionIssue;
        }
        finally { _suppressSwitch = previous; }
    }

    private void LegionSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSwitch || LegionSwitch is null) return;
        _legionDraft = _legionDraft.Toggle(LegionSwitch.IsChecked == true);
        SetNotice("军团叛乱设置已修改，保存并应用后生效。");
    }

    private void BindAlliance(bool supported, bool enabled, string? issue = null)
    {
        bool previous = _suppressSwitch;
        _suppressSwitch = true;
        try
        {
            _allianceOptions = enabled ? _exeState.AllianceOptions : new();
            AllianceAdvancedButton.IsEnabled = supported;
            AllianceDescription.Text = issue ?? (!enabled ? "就近投奔，亲友相随" :
                _exeState.AllianceFrontierUpgrade ? "旧臣赴边可升级战场选将" :
                _exeState.AllianceLeaderRatioUpgrade ? "旧版，可升级分散投奔" :
                _exeState.AllianceRelocation ? "旧版需升级，保留五项设置" :
                _exeState.AllianceUpgrade ? "旧版，保存并应用升级" : "亲友相随已开启");
            AllianceDescription.ToolTip = issue ?? (enabled && _exeState.AllianceFrontierUpgrade
                ? "退出游戏后保存升级，保留已有归途设置。可在高级设置调整旧臣战场选将。"
                : enabled && _exeState.AllianceLeaderRatioUpgrade
                ? "退出游戏后保存升级，保留原有归途设置。新版按个人抽取目的地，可在高级设置调整突围基础率和修正强度。"
                : enabled && _exeState.AllianceRelocation
                ? "退出游戏后保存升级，保留五项已有设置。高级设置可调整赴边倾向、突围、关系与带兵分档。"
                : enabled && _exeState.AllianceUpgrade
                ? "旧版升级仅继承名将评分，距离、比例、士兵与伤兵采用新默认值。可先在高级设置中核对。" : "就近投奔，亲友相随");
            AllianceSwitch.IsEnabled = supported;
            AllianceSwitch.IsChecked = enabled;
            AllianceSwitch.ToolTip = supported
                ? "在游戏里自动结算。关闭并保存会恢复默认参数，已加入的武将和兵力保留。"
                : issue ?? "请选择曲海 2.7 或 2.8 简中主程序。";
        }
        finally { _suppressSwitch = previous; }
    }

    private void BindObserverSave(bool supported, bool enabled)
    {
        bool previous = _suppressSwitch;
        _suppressSwitch = true;
        try
        {
            ObserverSaveSwitch.IsEnabled = supported;
            ObserverSaveSwitch.IsChecked = enabled;
            ObserverSaveSwitch.ToolTip = supported
                ? "自动操控时可在游戏设置中手动保存。读档后由你接管城市最多的势力，同数取编号较小者。"
                : "需使用兼容的曲海 2.7 或 2.8 简中主程序及匹配的备份。";
        }
        finally { _suppressSwitch = previous; }
    }

    private Action<string>? _customTraitsPrompt = null;
    private bool _customTraitsBaseline;

    private void BindCustomTraits28(bool? enabled) =>
        SetCustomTraits28(enabled, enabled ?? _settings.ReadCustomTraitsPreference(_exe));

    private void SetCustomTraits28(bool? enabled, bool selected)
    {
        bool previous = _suppressSwitch;
        _suppressSwitch = true;
        try
        {
            _exeState = _exeState with { CustomTraits28 = enabled };
            _customTraitsBaseline = selected;
            CustomTraits28Switch.IsChecked = selected;
            CustomTraits28Switch.IsEnabled = _exeState.CustomTraitsIssue is null;
            CustomTraits28Switch.ToolTip = _exeState.CustomTraitsIssue;
        }
        finally { _suppressSwitch = previous; }
    }

    private void BindSettingsAvailability(SettingsInspection snapshot, SettingsAvailability availability, bool hasExe)
    {
        TradePrioritySwitch.IsEnabled = availability.CanSetTrade;
        // 伪报曲线、战绩、随机内心、施政、梓潼都走 DLL / 配置，不依赖主程序补丁状态
        FakeNewsSwitch.IsEnabled = hasExe;
        HookSwitch.IsEnabled = hasExe;
        YangpingSwitch.IsEnabled = hasExe;
        HeartSwitch.IsEnabled = hasExe;
        PolicySwitch.IsEnabled = hasExe;
        CustomSuccessionSwitch.IsEnabled = hasExe;
        var battlefieldIssue = snapshot.BattlefieldIssue;
        BattlefieldSwitch.IsChecked = availability.BattlefieldChecked;
        BattlefieldSwitch.IsEnabled = availability.CanSetBattlefield;
        BattlefieldSwitch.ToolTip = battlefieldIssue ?? "退出游戏后保存并应用，重启游戏生效。";
        GateGarrisonSwitch.IsEnabled = hasExe;
        GateGarrisonSwitch.IsChecked = hasExe && snapshot.IsGateGarrisonEnabled;
        MufuSwitch.IsEnabled = hasExe;
        GateSwitch.IsEnabled = availability.CanSetGate;
        AdjacencySwitch.IsEnabled = snapshot.Adjacency.HasValue;
        TooltipSwitch.IsEnabled = !availability.Unknown;
        SetFeatureWarning(AdjacencySwitch, availability.AdjacencyWarning);
        SetFeatureWarning(TradePrioritySwitch, availability.TradeWarning);
        SetFeatureWarning(GateSwitch, snapshot.Executable.GateRepairWarning ?? availability.GateWarning);
        SetFeatureWarning(TooltipSwitch, availability.TooltipWarning);
        SetFeatureWarning(MufuSwitch, availability.MufuWarning);
        RefreshBattleWarnings();
    }

    private void RefreshBattleWarnings()
    {
        var issue = _battleFeatureIssue;
        foreach (var feature in new[] { SpeedFourSwitch, DamageRepairSwitch })
        {
            feature.IsEnabled = SettingsGuard.CanDisableExisting(issue, feature.IsChecked == true);
            feature.ToolTip = issue ?? "保存后重启游戏生效。";
            SetFeatureWarning(feature, issue);
        }
    }


    private void SetFeatureWarning(Wpf.Ui.Controls.ToggleSwitch feature, string? issue)
    {
        if (!_featureWarnings.TryGetValue(feature, out var warning))
        {
            if (issue is null || feature.Parent is not Grid card) return;
            int row = Math.Max(card.RowDefinitions.Count, card.Children.Cast<UIElement>().Max(Grid.GetRow) + 1);
            while (card.RowDefinitions.Count <= row)
                card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            warning = new TextBlock { Style = (Style)FindResource("FeatureWarning") };
            Grid.SetRow(warning, row);
            Grid.SetColumnSpan(warning, 2);
            card.Children.Add(warning);
            _featureWarnings.Add(feature, warning);
        }
        warning.Text = issue is null ? "" : "⚠ " + issue;
        warning.Visibility = issue is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void FeatureGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        int columns = e.NewSize.Width >= 900 ? 4 : e.NewSize.Width >= 650 ? 3 : 2;
        FeatureGrid.Columns = columns;
        FeatureGridPolicy.Columns = columns;
        FeatureGridMap.Columns = columns;
        FeatureGridSystem.Columns = columns;
    }

    private void Switch_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSwitch) return;
        if (sender == AllianceSwitch && AllianceSwitch.IsChecked != true)
        {
            SetNotice("关闭败军归途并保存会恢复默认参数，已投奔的武将和兵力保留。");
            return;
        }
        if (sender == CustomTraits28Switch && CustomTraits28Switch.IsChecked == true)
        {
            const string reminder = "曲海 2.8 需要开启自建个性";
            if (_customTraitsPrompt != null) _customTraitsPrompt(reminder);
            else System.Windows.MessageBox.Show(this, reminder, "自建个性", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        if (SpeedFourSwitch is not null && DamageRepairSwitch is not null &&
            (sender == GateSwitch || sender == TooltipSwitch || sender == SpeedFourSwitch || sender == DamageRepairSwitch))
            RefreshBattleWarnings();
        SetNotice("有未保存的修改；点『保存并应用』后才会写入文件。");
    }

    private void PolicyCapacity_Click(object sender, RoutedEventArgs e)
    {
        if (CapacityViewModel.ConfigPath(_root) is not { } config) { SetNotice("请先选择游戏主程序。"); return; }
        try
        {
            if (PolicyCapacityDialog.Edit(this, config) is not null)
                SetNotice("格子配置已保存；点保存并应用更新DLL，重启游戏生效。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Text.Json.JsonException)
        {
            SetNotice("无法读取施政格子配置：" + error.Message);
        }
    }

    private void PolicyWeights_Click(object sender, RoutedEventArgs e)
    {
        var edited = PolicyWeightsWindow.Edit(this, _policyWeights, MufuSwitch.IsChecked == true);
        if (edited is null) return;
        _policyWeights = edited;
        SetNotice("权重已修改；点『保存并应用』后写入游戏目录 kanhai-policy.json。");
    }

    private void FakeNewsCurve_Click(object sender, RoutedEventArgs e)
    {
        var edited = FakeNewsCurveWindow.Edit(this, _fakeNewsPoints);
        if (edited is null) return;
        _fakeNewsPoints = edited;
        FakeNewsSwitch.ToolTip = "待保存：" + string.Join(" / ", edited.Select(x => x + "%"));
        SetNotice("曲线已修改；点『保存并应用』后写入配置，重启游戏生效。");
    }

    private SettingsDraft SnapshotSettings() => new()
    {
        Root = _root,
        Exe = _exe,
        Weights = _policyWeights,
        Curve = _fakeNewsPoints,
        SupportsEffects = _exeState.SupportsEffects,
        Previous040 = _exeState.Bindings.UsesHistorical040,
        TradeSupported = _tradePriorityState.Supported,
        TradePriority = TradePrioritySwitch.IsChecked == true,
        SharedDataIssue = _sharedDataIssue,
        Adjacency = AdjacencySwitch.IsChecked == true,
        Hook = HookSwitch.IsChecked == true,
        Yangping = YangpingSwitch.IsChecked == true,
        Heart = HeartSwitch.IsChecked == true,
        Policy = PolicySwitch.IsChecked == true,
        Gate = GateSwitch.IsChecked == true,
        FakeNews = FakeNewsSwitch.IsChecked == true,
        SpeedFour = SpeedFourSwitch.IsChecked == true,
        DamageRepair = DamageRepairSwitch.IsChecked == true,
        CustomSuccession = CustomSuccessionSwitch.IsChecked == true,
        BattlefieldAI = BattlefieldSwitch.IsChecked == true,
        GateGarrison = GateGarrisonSwitch.IsChecked == true,
        CityShuffle = _cityShuffleFeature.IsChecked,
        Mufu = MufuSwitch.IsChecked == true,
        Tooltip = TooltipSwitch.IsChecked == true,
        ObserverSave = ObserverSaveSwitch.IsChecked == true,
        Legion = _legionDraft.Canonical(),
        Alliance = AllianceSwitch.IsChecked == true,
        AllianceOptions = AllianceSwitch.IsChecked == true ? _allianceOptions : new(),
        Bindings = _effectDraft,
        EditingBinding = EffectForm.Visibility == Visibility.Visible,
        CustomTraits28 = CustomTraits28Switch.IsChecked == true,
        OfficerSelection = CustomOfficerSelectionSwitch.IsChecked == true
    };

    private async Task SaveExecutableOnlyAsync(SettingsDraft draft, bool? traits = null, bool observer = false)
    {
        long version = _settingsVersion.Begin();
        bool Current() => _settingsVersion.Current(version) && _exe == draft.Exe && _root == draft.Root;
        SetSettingsBusy(true);
        bool committed = false;
        try
        {
            SetNotice(traits.HasValue || observer ? "正在保存功能设置…" : "正在核对关隘布局和已知修改点…");
            string result = observer
                ? await (_applyInput?.Invoke(draft) ?? DesktopServices.SaveObserverAsync(draft, _exeState))
                : traits is bool enabled
                ? await (_applyInput?.Invoke(draft) ?? _services.SaveCustomTraits28Async(draft, _exeState, _gateState, enabled))
                : await DesktopServices.RepairGateAsync(draft.Exe, _exeState);
            committed = true;
            if (!Current()) return;
            _source.Remember(draft);
            await ReloadSettingsAsync(Current);
            if (Current()) SetNotice(result);
        }
        catch (Exception error)
        {
            if (Current())
            {
                _source.Invalidate();
                string prefix = traits.HasValue || observer
                    ? committed ? "功能设置已保存，但刷新失败：" : "功能设置保存未完成："
                    : committed ? "关隘已修复，但刷新失败：" : "关隘修复未完成：";
                SetNotice(prefix + error.Message);
            }
        }
        finally { SetSettingsBusy(false); }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _closingPrograms || _model.IsDownloading) return;
        if (!_source.Ready)
        {
            SetNotice("请先重新读取功能设置。");
            return;
        }
        var draft = SnapshotSettings();
        bool cityShufflePending = draft.CityShuffle != _cityShuffleSaved || draft.CityShuffle && _cityShuffleNeedsUpgrade;
        bool upgradeLegion = _exeState.LegionNeedsMigration && !_source.HasChanges(draft);
        bool upgradeText = _exeState.TraitTextUpgrade && !_exeState.NeedsGateRepair && !_source.HasChanges(draft);
        bool upgrade = !upgradeLegion && !upgradeText && _exeState.AllianceUpgrade && draft.Alliance && !_source.HasChanges(draft);
        if (upgrade) draft = draft with { AllianceOptions = draft.AllianceOptions.AsHomecoming() };
        if (!cityShufflePending && (_source.OnlyObserverChanged(draft) || _source.OnlyAllianceChanged(draft) ||
            _source.OnlyLegionChanged(draft) || upgradeLegion || upgrade))
        {
            if (!_exeExists(draft.Exe)) SetNotice("请先选择游戏主程序。");
            else await SaveExecutableOnlyAsync(draft, observer: true);
            return;
        }
        bool preferenceChanged = !_exeState.IsVersion28 && draft.CustomTraits28 != _customTraitsBaseline;
        if (!cityShufflePending && draft.CustomTraits28 is bool enabled && (_exeState.CustomTraits28.HasValue
            ? _source.OnlyCombinationChanged(draft)
            : preferenceChanged && !_source.HasChanges(draft with { CustomTraits28 = _customTraitsBaseline })))
        {
            if (!_exeExists(draft.Exe)) SetNotice("请先选择游戏主程序。");
            else await SaveExecutableOnlyAsync(draft, enabled);
            return;
        }
        if (_applyInput == null && !cityShufflePending && !upgradeText && !_source.HasChanges(draft))
        {
            if (_exeState.NeedsGateRepair) await SaveExecutableOnlyAsync(draft);
            else SetNotice("没有待应用的设置更改。");
            return;
        }
        var sources = _effectSources;
        if (_applyInput is null && !ConfirmEffectChanges(draft)) return;
        bool onlyEffects = !cityShufflePending && (upgradeText || _source.OnlyEffectsChanged(draft));
        if (onlyEffects) draft = draft with { SharedDataIssue = null };
        var previous = _exeState;
        var gate = _gateState;
        var adjacency = _adjacencyState;
        string dataPath = DataPath;
        var personality = PersonalityHost.Content as RosterPage;
        long version = _settingsVersion.Begin();
        bool Current() => _settingsVersion.Current(version) && _exe == draft.Exe && _root == draft.Root;
        async Task<string> ApplyAsync(SettingsDraft input)
        {
            string message;
            try
            {
                message = await (_applyInput is not null ? _applyInput(input)
                    : onlyEffects ? DesktopServices.ApplyEffectsOnlyAsync(input, previous, sources)
                    : _services.ApplyGameSettings(input, adjacency, previous, gate, sources, preferenceChanged,
                        cityShufflePending ? input.CityShuffle : null));
            }
            catch when (_applyInput == null && _appliedEffects != draft.Bindings && Current())
            {
                _source.Invalidate();
                ClearAppliedEffects();
                throw;
            }
            if (Current())
            {
                if (cityShufflePending)
                    BindCityShuffleState(_cityShuffleSupported, input.CityShuffle, false);
                _source.Remember(draft);
            }
            _source.Applied(Current);
            if (Current() && _applyInput == null && _appliedEffects != draft.Bindings) ClearAppliedEffects();
            return message;
        }
        SetSettingsBusy(true);
        try
        {
            SetNotice("正在校验并保存…");
            string message = await _editor.SaveAndReloadAsync(draft, _exeExists,
                _editingFixed ?? (() => personality?.IsEditingFixedFile(dataPath) == true),
                _fixedDirty ?? (() => personality?.BlocksFixedUpdate == true),
                ApplyAsync, Current,
                _refreshTraits ?? (() => (PersonalityHost.Content as RosterPage)?.RefreshFixedFile(dataPath)),
                () => ReloadSettingsAsync(Current));
            if (Current()) SetNotice(message);
        }
        finally
        {
            SetSettingsBusy(false);
        }
    }

    private void StartGame_Click(object sender, RoutedEventArgs e) =>
        SetNotice(ShellViewModel.StartGame(_root, _exe, File.Exists, DesktopServices.LaunchGame));
}
