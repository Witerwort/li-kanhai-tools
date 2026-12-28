using System.ComponentModel;
using System.Windows;
using LiKanhaiTools.Native;

namespace LiKanhaiTools;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    public static string ToolVersion => typeof(MainWindow).Assembly.GetName().Version!.ToString(3);

    private readonly IShellSettings _settings;
    private readonly ShellViewModel _model = new();
    private readonly DesktopServices _services;
    private string _root = "", _exe = "";
    private RosterSource? _rosterSource;
    private bool _allowClose;
    private bool _closingPrograms;
    private bool _saving;
    private readonly Func<Task<ShellUpdate?>> _check;
    private readonly Func<string, ShellUpdateChoice> _prompt;
    private readonly Func<bool> _gameRunning;
    private readonly Action<string> _handoff;
    private readonly Action<string> _updateFailed;

    public MainWindow() : this(DesktopServices.Create(AppContext.BaseDirectory)) { }

    internal MainWindow(DesktopServices services) : this(services, true) { }

    internal MainWindow(string directory, Func<Task<(string? Version, bool Ignored)>> check,
        Func<string, int> prompt, Action<string> ignore, Func<bool> gameRunning,
        Func<string, IProgress<int>, CancellationToken, Task<string>> prepare,
        Action<string> handoff, Action<string> fail)
        : this(DesktopServices.Create(directory), false)
    {
        _check = async () =>
        {
            var result = await check();
            if (result.Version is not { } version) return null;
            return new ShellUpdate(version, result.Ignored, () => ignore(version),
                (progress, token) => prepare(version, progress, token));
        };
        _prompt = version => (ShellUpdateChoice)prompt(version);
        _gameRunning = gameRunning;
        _handoff = handoff;
        _updateFailed = fail;
    }

    private MainWindow(DesktopServices services, bool initializeDesktop)
    {
        _check = DesktopServices.CheckForUpdateAsync;
        _prompt = version => UpdatePrompt.ShowVersion(this, version) switch
        {
            UpdateChoice.Ignore => ShellUpdateChoice.Ignore,
            UpdateChoice.Install => ShellUpdateChoice.Install,
            _ => ShellUpdateChoice.Later
        };
        _gameRunning = DesktopServices.GameRunning;
        _handoff = DesktopServices.StartUpdateHelper;
        _updateFailed = message => System.Windows.MessageBox.Show(this, message, "更新失败");
        _services = services;
        _settings = services.Settings;
        DataContext = _model;
        if (App.SafeGraphics)
        {
            WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType.None;
        }
        InitializeComponent();
        CityShuffleHost.Content = _cityShuffleFeature = new CityShuffleFeature(() => _exe);
        _cityShuffleFeature.Warning += SetNotice;
        _cityShuffleFeature.DraftChanged += () => SetNotice("有未保存的修改；退出游戏后点『保存并应用』。");
        _routes = CreateRoutes();
        if (initializeDesktop)
        {
            ThemeManager.Initialize(_settings.ReadThemeMode());
            _exe = _settings.ReadExe();
            _root = string.IsNullOrWhiteSpace(_exe) ? "" : Path.GetDirectoryName(_exe) ?? "";
            ExeBox.Text = _exe;
            _rosterSource = new RosterSource(() => DataPath, () => _exe);
            _ = _rosterSource.PreloadScenarios();
            UpdateRootHint();
            Loaded += ReadOnStartup;
            WatchAlliance();
            Loaded += CheckOnStartup;
        }
        UpdateThemeToggleVisual();
        ThemeManager.ThemeChanged += OnThemeChanged;
        Navigate(0);
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            _settingsVersion.Invalidate();
            (PersonalityHost.Content as RosterPage)?.Close();
            (OfficerHost.Content as RosterPage)?.Close();
            (MapTerrainHost.Content as MapTerrainPage)?.StopEditor();
            (ModelConnectionsHost.Content as ModelConnectionsPage)?.Close();
            (CommentaryHost.Content as CommentaryPage)?.Close();
            (Helper106Host.Content as Helper106Page)?.Close();
        };
    }

    private void OnThemeChanged(EffectiveTheme _) => UpdateThemeToggleVisual();

    private void UpdateThemeToggleVisual()
    {
        var mode = ThemeManager.CurrentMode;
        ThemeToggleLabel.Text = "主题：" + ThemePreference.Label(mode);
        ThemeToggleIcon.Symbol = mode switch
        {
            ThemeMode.Dark => Wpf.Ui.Controls.SymbolRegular.WeatherMoon20,
            ThemeMode.Light => Wpf.Ui.Controls.SymbolRegular.WeatherSunny20,
            _ => Wpf.Ui.Controls.SymbolRegular.Desktop20
        };
    }

    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        var next = ThemePreference.Next(ThemeManager.CurrentMode);
        try
        {
            _settings.SaveThemeMode(next);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            SetNotice("主题偏好保存失败（配置文件可能损坏，已保留原文件）：" + ex.Message);
        }

        ThemeManager.Apply(next);
        UpdateThemeToggleVisual();
    }

    private void UpdateRootHint() => _model.SetDirectory(_root);
    internal void SetNotice(string message) => _model.Notice = message;

    private bool ConfirmRosterDiscard()
    {
        if (PersonalityHost.Content is not RosterPage { HasUnsavedEdit: true } &&
            OfficerHost.Content is not RosterPage { HasUnsavedEdit: true }) return true;
        return System.Windows.MessageBox.Show("个性或武将表单有未保存的修改。要放弃并关闭吗？",
            "关闭看海工具", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    private CloseState ReadCloseState()
    {
        var map = MapTerrainHost.Content as MapTerrainPage;
        return new CloseState(Saving: _saving,
            EditorBusy: EntertainmentHost.Content is EntertainmentPage { KarmaBusy: true } or EntertainmentPage { RebirthBusy: true } ||
                FormationSlot.Content is FormationEditorPage { IsBusy: true } ||
                TacticSlot.Content is TacticMakerPage { IsBusy: true } ||
                PersonalityHost.Content is RosterPage { IsBusy: true } ||
                OfficerHost.Content is RosterPage { IsBusy: true } ||
                ModelConnectionsHost.Content is ModelConnectionsPage { IsBusy: true },
            RegionBusy: RegionIncomeSlot.Content is RegionIncomePage { IsBusy: true },
            MapBusy: map?.IsBusy == true || map?.IsSaving == true);
    }

    private bool _confirmingClose;

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        if (_closingPrograms || _confirmingClose) return;
        _confirmingClose = true;
        bool confirmed;
        try
        {
            confirmed = _model.CanStartClose(ReadCloseState(),
                ConfirmSettingsDiscard,
            () => (FormationSlot.Content as FormationEditorPage)?.ConfirmDiscard() ?? true,
            () => (TacticSlot.Content as TacticMakerPage)?.ConfirmDiscard() ?? true,
            ConfirmRosterDiscard,
            () => (RegionIncomeSlot.Content as RegionIncomePage)?.ConfirmDiscard() ?? true,
            () => (ModelConnectionsHost.Content as ModelConnectionsPage)?.ConfirmDiscard() ?? true);
        }
        finally { _confirmingClose = false; }
        if (!confirmed)
        {
            BindUpdateControls();
            return;
        }

        bool navigationEnabled = NavigationArea.IsEnabled;
        bool pageEnabled = PageArea.IsEnabled;
        MapTerrainPage? blockedMap = null;
        void BlockMapSaves(bool block)
        {
            if (block) blockedMap = MapTerrainHost.Content as MapTerrainPage;
            blockedMap?.BlockNewSaves(block);
        }

        void ReleaseMap()
        {
            if (blockedMap is null) return;
            blockedMap.StopForClose();
            MapTerrainHost.Content = null;
        }

        _closingPrograms = true;
        try
        {
            (ModelConnectionsHost.Content as ModelConnectionsPage)?.Deactivate();
            (CommentaryHost.Content as CommentaryPage)?.Deactivate();
            NavigationArea.SetCurrentValue(IsEnabledProperty, false);
            PageArea.SetCurrentValue(IsEnabledProperty, false);
            _allowClose = await _model.CloseWhenReadyAsync(ReadCloseState, CleanupProgramsAsync, _handoff,
                BlockMapSaves, ReleaseMap, () => blockedMap?.ConfirmCloseAsync() ?? Task.FromResult(true));
        }
        finally
        {
            if (!_allowClose)
            {
                _closingPrograms = false;
                _cityShuffleFeature.ResumeAfterCanceledClose();
                NavigationArea.SetCurrentValue(IsEnabledProperty, navigationEnabled);
                PageArea.SetCurrentValue(IsEnabledProperty, pageEnabled);
                BindUpdateControls();
                if ((RecordPage.Visibility == Visibility.Visible && NativeRecordSlot.Content is null) ||
                    (MapTerrainHost.Visibility == Visibility.Visible && MapTerrainHost.Content is null) ||
                    (BiliPage.Visibility == Visibility.Visible && NativeBiliSlot.Content is null))
                    Navigate(0);
            }
        }
        if (!_allowClose) return;
        // Re-enter Close only once this Closing event has unwound.
        _ = System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            try { Close(); }
            catch (InvalidOperationException) { System.Windows.Application.Current.Shutdown(0); }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private async Task CleanupProgramsAsync()
    {
        await _cityShuffleFeature.CloseCityShuffleAsync();
        if (EntertainmentHost.Content is EntertainmentPage entertainment)
            await entertainment.CloseRebirthAsync();
        await ShellViewModel.CleanupProgramsAsync(
            () => NativeRecordSlot.Content is NativeRecordPreview records ? records.CloseAsync : null,
            () => NativeBiliSlot.Content is NativeBiliPreview bili ? bili.CloseAsync : null,
            SetNotice, () => NativeRecordSlot.Content = null, () => NativeBiliSlot.Content = null);
    }
}
