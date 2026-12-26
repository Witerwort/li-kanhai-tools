using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Interaction;
using Microsoft.Win32;
using Binding = System.Windows.Data.Binding;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Control = System.Windows.Controls.Control;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using DataGrid = System.Windows.Controls.DataGrid;
using FontFamily = System.Windows.Media.FontFamily;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Orientation = System.Windows.Controls.Orientation;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using TabControl = System.Windows.Controls.TabControl;
using TabItem = System.Windows.Controls.TabItem;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using WrapPanel = System.Windows.Controls.WrapPanel;

namespace LiKanhaiTools.Native;

/// <summary>
/// Native recorder page: seven legacy query pages with per-column filters, null-last sorting,
/// the five 战绩查看 tables, safe delete/repair/audit, capture settings and read-only diagnostics.
/// The page never fakes capture: without an IRecordCaptureHost implementation it reports
/// "未连接采集宿主" and only the read-only features are usable.
/// </summary>
internal sealed partial class NativeRecordPreview : UserControl
{
    private readonly TextBox _database = new() { MinWidth = 0, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox _campaigns = new() { Width = 188, IsEditable = true, Margin = new Thickness(0, 0, 8, 6) };
    private readonly TextBox _gamePath = new() { MinWidth = 0, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly CheckBox _captureHook = new()
    {
        Content = "启用抓捕探针（capture_hook）", VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(12, 0, 0, 0),
    };
    private readonly CheckBox _fullSnapshots = new()
    {
        Content = "调试模式（保存完整快照，占用更多空间）",
        ToolTip = "默认精简，仅保留战绩与必要证据。模式在下次开始记录时生效。",
        Margin = new Thickness(0, 0, 0, 8),
    };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MaxHeight = 42 };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, MaxHeight = 42 };
    private readonly TextBlock _captureState = new()
    {
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(8, 0, 8, 0),
    };
    private readonly TabControl _tabs = new();
    private readonly TabControl _queryTabs = new();
    private readonly TabControl _battleTabs = new();
    private readonly Dictionary<string, RecordPage> _queryPages = [];
    private readonly Dictionary<string, RecordPage> _battlePages = [];
    private readonly WrapPanel _lights = new();
    private readonly TextBlock _diagnosticConclusion = new()
    {
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4),
    };
    private readonly TextBox _diagnostics = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontFamily = new FontFamily("Consolas"), MinHeight = 180,
    };
    private readonly Button _refresh = new() { Content = "↻ 读取战绩", MinWidth = 104, Margin = new Thickness(0, 0, 8, 6) };
    private readonly Button _export = new() { Content = "↓ 导出 Excel", MinWidth = 112, Margin = new Thickness(0, 0, 8, 6) };
    private readonly Button _saveSettings = new() { Content = "保存采集设置", Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _startCapture = new() { Content = "开始记录", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _stopCapture = new() { Content = "停止记录", MinWidth = 90, IsEnabled = false };
    private readonly DispatcherTimer _liveRefresh = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly RecordCaptureController _capture;
    private readonly string _installDirectory;
    private RecordFeatureSettings _settings;
    private readonly IRecordActions _actions;
    private readonly RecordViewModel _model;
    private RecordRefresh _reads => _model.Requests;
    private readonly Func<string, string?> _chooseOutput;
    private readonly Action<string> _open;
    private readonly Func<string, bool>? _confirmOpen;
    private readonly Func<string, string, string, Task> _writeReport;
    private readonly LatestRequest _visibility = new();
    private long _captureVisibility;
    private readonly Func<string, string, bool> _confirm;
    private readonly Action<string, string> _showAudit;
    private readonly DependencyPropertyDescriptor _campaignText =
        DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty, typeof(ComboBox));
    private bool _bindingCampaign;
    private bool _showingAudit;

    public NativeRecordPreview(string installDirectory, string? gamePath)
        : this(installDirectory, gamePath, DesktopServices.CreateRecords(), DesktopServices.CreateActions()) { }

    internal NativeRecordPreview(string installDirectory, string? gamePath, Func<string, string?> chooseOutput,
        Action<string> open, Func<string, string, string, Task> export)
        : this(installDirectory, gamePath, DesktopServices.CreateRecords(), DesktopServices.CreateActions(),
            chooseOutput, open, export) { }

    internal NativeRecordPreview(string installDirectory, string? gamePath, RecordViewModel model, IRecordActions actions)
        : this(installDirectory, gamePath, model, actions, null, null, null) { }

    internal NativeRecordPreview(string installDirectory, string? gamePath, RecordViewModel model, IRecordActions actions,
        Func<string, string, bool> confirm, Action<string, string> show)
        : this(installDirectory, gamePath, model, actions, null, null, null)
    {
        _confirm = confirm;
        _showAudit = show;
        Loaded -= PageLoaded;
    }

    private NativeRecordPreview(string installDirectory, string? gamePath, RecordViewModel model, IRecordActions actions,
        Func<string, string?>? chooseOutput, Action<string>? open, Func<string, string, string, Task>? export)
    {
        _confirm = (title, message) => MessageBox.Show(Window.GetWindow(this), message, title,
            MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        _showAudit = (report, conclusion) =>
        {
            _diagnostics.Text = report;
            _diagnosticConclusion.Text = conclusion;
            _status.Text = conclusion;
            _showingAudit = true;
            try { _tabs.SelectedIndex = 3; }
            finally { _showingAudit = false; }
        };
        _campaignText.AddValueChanged(_campaigns, CampaignTextChanged);
        _chooseOutput = chooseOutput ?? ChooseExportPath;
        _open = open ?? OpenExport;
        if (open is null) _confirmOpen = ConfirmOpen;
        _writeReport = export ?? actions.ExportAsync;
        _actions = actions;
        _model = model;
        _summary.SetBinding(TextBlock.TextProperty, new Binding(nameof(RecordViewModel.Summary)) { Source = model });
        _installDirectory = installDirectory;
        _settings = RecordSettingsStore.Read(installDirectory, gamePath);
        _database.Text = _settings.DatabasePath;
        _database.TextChanged += (_, _) =>
        {
            if (_model.IsClosingOrClosed) return;
            _model.InvalidateCampaign();
            _refresh.IsEnabled = true;
            ClearResults();
            _campaigns.ItemsSource = null;
            _campaigns.Text = "";
            _status.Text = "数据库路径已更改，请重新读取战绩。";
        };
        _gamePath.Text = _settings.GamePath;
        _captureHook.IsChecked = _settings.CaptureHook;
        _fullSnapshots.IsChecked = _settings.FullSnapshots;
        _fullSnapshots.Checked += (_, _) => _model.CaptureTargetChanged();
        _fullSnapshots.Unchecked += (_, _) => _model.CaptureTargetChanged();
        _gamePath.TextChanged += (_, _) => _model.CaptureTargetChanged();
        _captureHook.Checked += (_, _) => _model.CaptureTargetChanged();
        _captureHook.Unchecked += (_, _) => _model.CaptureTargetChanged();
        _capture = new RecordCaptureController(installDirectory);
        _capture.Changed += UpdateCaptureState;
        UpdateCaptureState();
        _liveRefresh.Tick += LiveRefreshTick;

        BuildLayout();
        if (_model.UsesPages)
            foreach (var tabs in new[] { _tabs, _queryTabs, _battleTabs }) tabs.SelectionChanged += PageChanged;
        Loaded += PageLoaded;
        Unloaded += PageUnloaded;
        IsVisibleChanged += VisibilityChanged;
    }

    private async void PageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender) || !IsLoaded || _model.IsClosingOrClosed) return;
        _reads.Invalidate();
        _refresh.IsEnabled = true;
        if (_tabs.SelectedIndex == 3)
        {
            if (!_showingAudit) await RefreshDiagnosticsAsync();
            return;
        }
        _model.InvalidateReports();
        if (_tabs.SelectedIndex is 0 or 1)
        {
            if (_campaigns.SelectedItem is RecordCampaign) await RefreshAsync(false, preserveView: true);
            else if (_campaigns.ItemsSource is null && _database.Text.Trim().Length > 0) await RefreshAsync();
        }
    }

    private async void LiveRefreshTick(object? sender, EventArgs e)
    {
        if (!_model.IsClosingOrClosed && _tabs.SelectedIndex is 0 or 1 && _reads.ShouldPoll(IsVisible, _capture.State == RecordCaptureState.Running))
            await RefreshAsync(reloadCampaigns: false, preserveView: true);
    }

    private async void PageLoaded(object sender, RoutedEventArgs e)
    {
        if (_model.IsClosingOrClosed) return;
        long version = _visibility.Begin();
        if (_tabs.SelectedIndex == 3) await RefreshDiagnosticsAsync();
        if (!_visibility.Current(version)) return;
        await RefreshAsync();
        if (_visibility.Current(version)) _liveRefresh.Start();
    }

    private void PageUnloaded(object sender, RoutedEventArgs e) => StopPolling();

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        Interlocked.Increment(ref _captureVisibility);
        _model.CaptureTargetChanged();
        if (!IsVisible) _model.InvalidateCaptureRefresh();
    }

    private void StopPolling()
    {
        _visibility.Invalidate();
        _model.CaptureTargetChanged();
        _model.StopPolling();
        _liveRefresh.Stop();
    }

    internal Task CloseAsync() => _model.CloseAsync(Detach, () => _capture.DisposeAsync().AsTask());

    private void Detach()
    {
        IsEnabled = false;
        StopPolling();
        _liveRefresh.Tick -= LiveRefreshTick;
        foreach (var tabs in new[] { _tabs, _queryTabs, _battleTabs }) tabs.SelectionChanged -= PageChanged;
        _capture.Changed -= UpdateCaptureState;
        _campaignText.RemoveValueChanged(_campaigns, CampaignTextChanged);
        _campaigns.SelectionChanged -= CampaignSelectionChanged;
        Loaded -= PageLoaded;
        Unloaded -= PageUnloaded;
        IsVisibleChanged -= VisibilityChanged;
    }

    private void BrowseDatabase()
    {
        var picker = new OpenFileDialog
        {
            Filter = "SQLite 数据库 (*.sqlite3)|*.sqlite3|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            FileName = _database.Text,
        };
        if (picker.ShowDialog(Window.GetWindow(this)) == true) _database.Text = picker.FileName;
    }

    private void BrowseGameExe()
    {
        var picker = new OpenFileDialog
        {
            Filter = "游戏主程序 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            FileName = _gamePath.Text,
        };
        if (picker.ShowDialog(Window.GetWindow(this)) == true) _gamePath.Text = picker.FileName;
    }

    private string SelectedCampaignName =>
        RecordViewModel.SelectedCampaignName(_campaigns.SelectedItem as RecordCampaign, _campaigns.Text);

    private void ClearTables()
    {
        foreach (var page in _queryPages.Values.Concat(_battlePages.Values)) page.Clear();
    }

    private void ClearResults()
    {
        _model.Clear();
        ClearTables();
    }

    private void CampaignTextChanged(object? sender, EventArgs e)
    {
        if (!_model.EditCampaignText(_bindingCampaign, _campaigns.SelectedItem as RecordCampaign, _campaigns.Text)) return;
        ClearResults();
        _refresh.IsEnabled = true;
        _status.Text = "存档名称已更改，请重新读取战绩。";
    }

    /// <summary>战绩页刷新按钮、存档切换和自动轮询共用的刷新入口。</summary>
    internal Task RefreshAsync(bool reloadCampaigns = true, bool preserveView = false) =>
        RefreshCoreAsync(reloadCampaigns, preserveView);

    private Task<bool> RefreshCoreAsync(bool reloadCampaigns, bool preserveView = false)
    {
        bool battlePage = _tabs.SelectedIndex == 1;
        string? page = _tabs.SelectedIndex > 1 ? null :
            ((battlePage ? _battleTabs : _queryTabs).SelectedItem as TabItem)?.Header as string
            ?? (battlePage ? RecordPages.Battles : RecordPages.Queries)[0];
        return _model.RefreshAsync(Selection, reloadCampaigns, BindCampaigns,
            (battle, name, table) => BindTable(battle, name, table, preserveView),
            busy => _refresh.IsEnabled = !busy, message => _status.Text = message, ClearTables,
            battlePage, page, automatic: preserveView);
    }

    private void BindCampaigns(SummarySnapshot result)
    {
        if (result.Campaigns is null) return;
        _campaigns.SelectionChanged -= CampaignSelectionChanged;
        _bindingCampaign = true;
        try
        {
            _campaigns.ItemsSource = result.Campaigns;
            _campaigns.DisplayMemberPath = nameof(RecordCampaign.Name);
            _campaigns.SelectedItem = result.Campaigns.FirstOrDefault(c => c.Id == result.Summary.Campaign.Id);
        }
        finally
        {
            _bindingCampaign = false;
            _campaigns.SelectionChanged += CampaignSelectionChanged;
        }
    }

    private void BindTable(bool battle, string name, RecordTable table, bool preserveView)
    {
        var page = (battle ? _battlePages : _queryPages)[name];
        bool VisiblePage() => !_model.UsesPages || (_tabs.SelectedIndex == (battle ? 1 : 0) &&
            ((battle ? _battleTabs : _queryTabs).SelectedItem as TabItem)?.Header as string == name);
        Task Delete(RecordRow row) => VisiblePage() && RecordPages.Deletion(battle, name, row.Tag) is { } change
            ? MutateAsync(change, () => VisiblePage() && page.IsSelected(row))
            : Task.CompletedTask;
        page.Load(table, RecordPages.CanDelete(battle, name) ? Delete : null, preserveView);
    }

    private (string Database, string Campaign) Selection() => (_database.Text.Trim(), SelectedCampaignName);

    private Task MutateAsync(RecordMutation change, Func<bool>? selected = null) =>
        _model.MutateAsync(change, _actions, Selection,
            (title, message) => _confirm(title, message) && (selected?.Invoke() ?? true),
            reload => RefreshCoreAsync(reload), message => _status.Text = message,
            () => _capture.Snapshot is { Starting: false, State: null or RecordCaptureState.Stopped });

    private async Task ShowBackupsAsync(MenuItem item)
    {
        var target = Selection();
        long generation = _reads.Revision;
        bool Current() => !_model.IsClosingOrClosed && generation == _reads.Revision && Selection() == target;
        item.Items.Clear();
        try
        {
            var files = await _actions.BackupsAsync(target.Database);
            if (!Current()) return;
            if (files.Count == 0)
                item.Items.Add(new MenuItem { Header = "未找到本库备份", IsEnabled = false });
            foreach (var file in files)
            {
                var entry = new MenuItem
                {
                    Header = $"{file.Created:yyyy-MM-dd HH:mm:ss}　{file.Bytes / 1048576d:N2} MB　" +
                        (file.Managed ? "删除精简备份…" : "自动备份（只读）"),
                    ToolTip = file.Path,
                    IsEnabled = file.Managed,
                };
                ToolTipService.SetShowOnDisabled(entry, true);
                entry.Click += async (_, _) =>
                {
                    if (Current()) await MutateAsync(new(RecordChange.DeleteBackup, Backup: file.Path));
                    else _status.Text = "战绩来源已变化，请重新打开备份列表。";
                };
                item.Items.Add(entry);
            }
        }
        catch (Exception error)
        {
            if (Current()) _status.Text = "无法列出备份：" + error.Message;
        }
    }

    private async void CampaignSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_bindingCampaign || _model.IsClosingOrClosed) return;
        _model.InvalidateCampaign();
        ClearResults();
        _refresh.IsEnabled = true;
        if (IsLoaded && _campaigns.SelectedItem is RecordCampaign) await RefreshAsync(reloadCampaigns: false);
    }

    private async Task DeleteCampaignAsync()
    {
        _startCapture.IsEnabled = false;
        try { await MutateAsync(new(RecordChange.Campaign)); }
        finally
        {
            if (!_model.IsClosingOrClosed) UpdateCaptureButtons(_capture.Snapshot);
        }
    }

    private Task RepairAsync() => MutateAsync(new(RecordChange.Repair));

    private async Task ExportAsync()
    {
        if (_model.IsClosingOrClosed || !_export.IsEnabled) return;
        _export.IsEnabled = false;
        try
        {
            await _model.ExportAsync(() => (_database.Text.Trim(), SelectedCampaignName),
                _chooseOutput, _writeReport, message => _status.Text = message, _open, _confirmOpen);
        }
        finally
        {
            if (!_model.IsClosingOrClosed) _export.IsEnabled = true;
        }
    }


    private string? ChooseExportPath(string filename)
    {
        var picker = new SaveFileDialog
        {
            Filter = "Excel 工作簿 (*.xlsx)|*.xlsx",
            AddExtension = true,
            DefaultExt = ".xlsx",
            FileName = filename,
            InitialDirectory = Directory.Exists(_installDirectory) ? _installDirectory : AppContext.BaseDirectory,
        };
        return picker.ShowDialog(Window.GetWindow(this)) == true ? picker.FileName : null;
    }

    private bool ConfirmOpen(string output) => MessageBox.Show(Window.GetWindow(this),
        $"已导出：\n{output}\n\n现在打开吗？", "导出完成", MessageBoxButton.YesNo,
        MessageBoxImage.Information) == MessageBoxResult.Yes;

    private static void OpenExport(string output) =>
        Process.Start(new ProcessStartInfo(output) { UseShellExecute = true });

    private RecordCaptureInput CaptureInput() =>
        new(_gamePath.Text, _database.Text, _campaigns.Text, _captureHook.IsChecked == true, _fullSnapshots.IsChecked == true);

    private static RecordFeatureSettings Settings(RecordCaptureInput input) =>
        new(input.GamePath, input.Database, input.Campaign, input.Hook, input.FullSnapshots);

    private Task SaveSettingsAsync() => _model.SaveSettingsAsync(CaptureInput(), _settings.Campaign,
        input => Task.Run(() => RecordSettingsStore.Save(_installDirectory, Settings(input))),
        input => _settings = Settings(input), message => _status.Text = message);

    private async Task StartCaptureAsync()
    {
        var snapshot = _capture.Snapshot;
        _startCapture.IsEnabled = false;
        try
        {
            await _model.StartCaptureCheckedAsync(CaptureInput(),
                (input, current) => _capture.StartAsync(
                    new RecordCaptureOptions(input.Database, input.Campaign, input.Hook, input.GamePath,
                        FullSnapshots: input.FullSnapshots),
                    () => current() && CaptureInput().Normalize() == input),
                message => _status.Text = message, snapshot.Running, snapshot.Waiting);
        }
        finally { UpdateCaptureState(); }
    }

    private async Task StopCaptureAsync()
    {
        var snapshot = _capture.Snapshot;
        _stopCapture.IsEnabled = false;
        try
        {
            await _model.StopCaptureAsync(snapshot.Running,
                snapshot.Waiting, _capture.StopAsync, snapshot.State == RecordCaptureState.Faulted);
        }
        finally { UpdateCaptureState(); }
    }

    private void UpdateCaptureState()
    {
        // 先记下本次事件的状态。排队期间宿主可能已停止并重新运行。
        long visibility = Interlocked.Read(ref _captureVisibility);
        var snapshot = _capture.Snapshot;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => BindCaptureState(snapshot, visibility)));
            return;
        }
        BindCaptureState(snapshot, visibility);
    }

    private void BindCaptureState(RecordCaptureSnapshot snapshot, long visibility)
    {
        if (_model.IsClosingOrClosed || !_capture.IsCurrent(snapshot)) return;
        _captureState.Text = snapshot.StatusText;
        ThemeBrush.Bind(_captureState, TextBlock.ForegroundProperty, snapshot.State switch
        {
            RecordCaptureState.Running => "KanhaiSuccessBrush",
            RecordCaptureState.WaitingForGame => "KanhaiAccentBrush",
            RecordCaptureState.Faulted => "KanhaiDangerBrush",
            RecordCaptureState.Stopped => "KanhaiTextSecondaryBrush",
            _ => "KanhaiAccentBrush",
        });
        UpdateCaptureButtons(snapshot);
        bool CurrentPage() => visibility == Interlocked.Read(ref _captureVisibility) && IsLoaded && IsVisible;
        if (visibility != Interlocked.Read(ref _captureVisibility)) return;
        _ = _model.CaptureSnapshotChangedAsync(snapshot.RunVersion, snapshot.Running, CurrentPage(), () => Task.Delay(1500),
            () => CurrentPage() && _capture.Snapshot is { Running: true } current && current.RunVersion == snapshot.RunVersion,
            () => RefreshAsync(reloadCampaigns: false));
    }

    private void UpdateCaptureButtons(RecordCaptureSnapshot snapshot)
    {
        var actions = _model.CaptureAvailability(snapshot.Running, snapshot.Waiting,
            snapshot.State == RecordCaptureState.Faulted);
        _startCapture.IsEnabled = actions.Start;
        _stopCapture.IsEnabled = actions.Stop;
    }

    private Task RefreshDiagnosticsAsync() => _model.DiagnoseAsync(
        new RecordDiagnosticInput(_database.Text, _capture.StatusText, _capture.Connected),
        input => Task.Run(() => RecordDiagnosticsService.Inspect(input.Database, input.HostStatus, input.Connected)),
        result =>
        {
            _diagnostics.Text = result.Report;
            _diagnosticConclusion.Text = result.Conclusion;
            _lights.Children.Clear();
            foreach (var light in result.Lights)
            {
                string key = light.Ok ? "KanhaiSuccessBrush" : "KanhaiDangerBrush";
                var label = new TextBlock
                {
                    Text = (light.Ok ? "● " : "○ ") + light.Name,
                    FontSize = 12,
                };
                ThemeBrush.Bind(label, TextBlock.ForegroundProperty, key);
                var chip = new Border
                {
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 6, 4),
                    Child = label,
                };
                ThemeBrush.Bind(chip, Border.BorderBrushProperty, key);
                _lights.Children.Add(chip);
            }
            _status.Text = "诊断已刷新（只读）：" + result.Conclusion;
        }, message => _status.Text = message);

    private Task AuditAsync() => _model.AuditAsync(_actions, Selection, _showAudit, message => _status.Text = message);
}
