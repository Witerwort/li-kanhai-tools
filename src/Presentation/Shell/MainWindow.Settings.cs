using System.Windows;
using System.Windows.Controls;
using LinkState = CityAdjacencyLauncher.LinkState;

namespace LiKanhaiTools;

public partial class MainWindow
{
    private Dictionary<int, int> _policyWeights = VersionDllService.DefaultWeights
        .ToDictionary(pair => pair.Key, pair => pair.Value);
    private PatchService.FeatureState _exeState = new(false, false, false, false, false, "");
    private GateState _gateState = GateState.Unknown;
    private LinkState? _adjacencyState;
    private string? _sharedDataIssue;
    private int[] _fakeNewsPoints = SettingsGuard.CurveDefaults(VersionDllService.DefaultFakeNewsPoints);
    private TradePriorityService.State _tradePriorityState = new(false, false, "未检测");
    private readonly Dictionary<Wpf.Ui.Controls.ToggleSwitch, TextBlock> _featureWarnings = new();
    private string? _battleFeatureIssue;
    private bool _suppressSwitch;
    private readonly SettingsEditor _editor = new();
    private readonly SettingsSource _source = new();
    private readonly Func<string?>? _pickExe;
    private readonly Func<bool>? _canChangeRoot;
    private readonly Action<string, string>? _savePath;
    private readonly Func<bool>? _confirmBackup;
    private readonly Func<string, string>? _rebuildBackup;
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
        _confirmBackup = confirm;
        _rebuildBackup = backup;
    }

    private string? PickExecutable()
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Filter = "游戏主程序 (*.exe)|*.exe", InitialDirectory = Directory.Exists(_root) ? _root : AppContext.BaseDirectory };
        return picker.ShowDialog(this) == true ? picker.FileName : null;
    }

    private bool ConfirmBackup() =>
        System.Windows.MessageBox.Show(this,
            "仅在用曲海启动器等外部工具更新过主程序、且当前主程序没有本工具补丁时使用。" + Environment.NewLine +
            "将用当前主程序重建 .siege-backup，旧备份会改名保留，然后即可重新开关各项功能。" + Environment.NewLine + Environment.NewLine +
            "继续吗？", "重建原版备份", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;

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

    private async void Rebaseline_Click(object sender, RoutedEventArgs e) =>
        await RunSourceAsync((current, reload, _) => _source.RebaselineAsync(_exe, current,
            _exeExists, _confirmBackup ?? ConfirmBackup, _rebuildBackup ?? DesktopServices.RebuildBackup, reload, ConfirmSettingsDiscard));

    private async void ChooseExe_Click(object sender, RoutedEventArgs e) =>
        await RunSourceAsync((current, reload, changed) => _source.ChooseAsync(_pickExe ?? PickExecutable, current,
            _canChangeRoot ?? (() => _rosterSource?.CanChangeConfiguredRoot() != false),
            _exeExists, _savePath ?? _settings.Save, changed, reload, ConfirmSettingsDiscard));

    private void BindPath(string root, string exe)
    {
        _source.Invalidate();
        _root = root;
        _exe = exe;
        ExeBox.Text = exe;
        UpdateRootHint();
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
            string? message = await run(Current, () => ReloadSettingsAsync(Current), Changed);
            if (Current() && message is not null) SetNotice(message);
        }
        finally { SetSettingsBusy(false); }
    }

    private Task ReloadSettingsAsync(Func<bool> current) =>
        _source.ReloadAsync(current, () => ReadSettingsAsync(current));

    private async Task ReadSettingsAsync(Func<bool> current)
    {
        if (_refreshSettings is not null)
        {
            _refreshSettings();
            if (current()) _source.Remember(SnapshotSettings());
            return;
        }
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
        _sharedDataIssue = availability.SharedDataIssue;
        AdjacencySwitch.ToolTip = snapshot.AdjacencyDetail;
        _exeState = snapshot.Executable;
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
        GateSwitch.ToolTip = availability.GateHint;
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
        BindPersonalityEffects(availability);
        BindSettingsAvailability(snapshot, availability, hasExe);
    }

    private void BindPersonalityEffects(SettingsAvailability availability)
    {
        PercentDamageReductionSwitch.IsChecked = _exeState.Effects.HasFlag(PersonalityEffects.PercentDamageReduction);
        TacticDamageReductionSwitch.IsChecked = _exeState.Effects.HasFlag(PersonalityEffects.TacticDamageReduction);
        ConfusionOnNormalHitSwitch.IsChecked = _exeState.Effects.HasFlag(PersonalityEffects.ConfusionOnNormalHit);
        MoraleOnHitSwitch.IsChecked = _exeState.Effects.HasFlag(PersonalityEffects.MoraleOnHit);
        PersonalityRangeSwitch.IsChecked = _exeState.Effects.HasFlag(PersonalityEffects.Range);
        CustomOfficerSelectionSwitch.IsChecked = _exeState.Effects.HasFlag(PersonalityEffects.CustomOfficerSelection);
        foreach (var effectSwitch in new[] { PercentDamageReductionSwitch, TacticDamageReductionSwitch,
                     ConfusionOnNormalHitSwitch, MoraleOnHitSwitch, PersonalityRangeSwitch, CustomOfficerSelectionSwitch })
        {
            effectSwitch.IsEnabled = availability.CanSetEffects;
            effectSwitch.ToolTip = availability.EffectsHint;
        }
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
        SetFeatureWarning(GateSwitch, availability.GateWarning);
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
        FeatureGrid.Columns = e.NewSize.Width >= 900 ? 4 : e.NewSize.Width >= 650 ? 3 : 2;
    }

    private void Switch_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSwitch) return;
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
        Previous040 = _exeState.Effects.HasFlag(PersonalityEffects.PercentDamageReduction),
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
        Mufu = MufuSwitch.IsChecked == true,
        Tooltip = TooltipSwitch.IsChecked == true,
        Percent040 = PercentDamageReductionSwitch.IsChecked == true,
        TacticReduction = TacticDamageReductionSwitch.IsChecked == true,
        Confusion = ConfusionOnNormalHitSwitch.IsChecked == true,
        Morale = MoraleOnHitSwitch.IsChecked == true,
        Range = PersonalityRangeSwitch.IsChecked == true,
        OfficerSelection = CustomOfficerSelectionSwitch.IsChecked == true
    };

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _closingPrograms || _model.IsDownloading) return;
        if (!_source.Ready)
        {
            SetNotice("请先重新读取功能设置。");
            return;
        }
        var draft = SnapshotSettings();
        var previous = _exeState;
        var gate = _gateState;
        var adjacency = _adjacencyState;
        string dataPath = DataPath;
        var personality = PersonalityHost.Content as RosterPage;
        long version = _settingsVersion.Begin();
        bool Current() => _settingsVersion.Current(version) && _exe == draft.Exe && _root == draft.Root;
        async Task<string> ApplyAsync(SettingsDraft input)
        {
            string message = await (_applyInput is null
                ? _services.ApplyGameSettings(input, adjacency, previous, gate)
                : _applyInput(input));
            if (Current()) _source.Remember(draft);
            _source.Applied(Current);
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
