using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using QuhaiPersonalityEditor;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using ListBox = System.Windows.Controls.ListBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace LiKanhaiTools;

internal sealed partial class RosterPage : UserControl
{
    private readonly RosterSource files;
    private readonly bool officers;
    private readonly ComboBox source = new() { MinWidth = 140 };
    private readonly ComboBox scenarioPicker = new()
    {
        MinWidth = 285, MaxWidth = 420, MaxDropDownHeight = 460,
        DisplayMemberPath = nameof(RosterScenarioChoice.Label), IsTextSearchEnabled = true,
        Margin = new Thickness(0, 0, 6, 6)
    };
    private bool updatingScenarioPicker;
    private readonly RosterCommands _commands = new();
    private Window? _owner;
    private long _personalityVersion;
    private readonly TextBox search = new() { MinWidth = 170 };
    private readonly ListBox list = new() { DisplayMemberPath = nameof(RosterEntry.Label) };
    private readonly TextBlock path = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock detail = new() { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 24 };
    private readonly TextBlock customTraitPreview = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 5, 8, 8) };
    private readonly System.Windows.Controls.DataGrid traits = new()
    {
        AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
        SelectionMode = DataGridSelectionMode.Single, HeadersVisibility = DataGridHeadersVisibility.Column,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, RowHeight = 27, FrozenColumnCount = 2
    };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly System.Windows.Controls.Image portrait = new() { Height = 210, Width = 148, Stretch = Stretch.Uniform };
    private readonly TextBlock portraitNote = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    private readonly TextBlock officerHeading = new() { FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
    private string? portraitDirectory;
    private readonly Button create;
    private readonly Button deleteTrait;
    private readonly Button undoDelete;
    private readonly Button? deleteOfficer;
    private readonly Button? clearHearts;
    private readonly ContentControl editorHost = new()
    {
        HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private RosterEditDialog? editor;
    private RosterEntry? editingEntry;
    private int loadedSource;
    private bool selecting;
    private string? scenario;
    private string? scenarioRoot;
    private RosterDocument? current;
    private RosterDocument? fixedPersonalities;
    private RosterEntry[] entries = [];
    private Choice[] personalityChoices = [];
    private Choice[] policies = [];
    private Dictionary<int, string> officerNames = new();

    private string Shared => files.Shared;
    private RosterEntry? Selected => officers ? list.SelectedItem as RosterEntry : (traits.SelectedItem as TraitRow)?.Entry;
    private bool Common => officers && source.SelectedIndex == 2;
    private bool Custom => source.SelectedIndex == 1;

    public RosterPage(RosterSource files, bool officers)
    {
        this.files = files;
        this.officers = officers;
        ThemeBrush.Bind(this, ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(traits, BackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(traits, ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(traits, DataGrid.RowBackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(traits, DataGrid.AlternatingRowBackgroundProperty, "KanhaiTableAltRowBrush");
        ThemeBrush.Bind(traits, DataGrid.HorizontalGridLinesBrushProperty, "KanhaiBorderBrush");
        ThemeBrush.Bind(list, BackgroundProperty, "KanhaiCardElevatedBrush");
        ThemeBrush.Bind(list, BorderBrushProperty, "KanhaiBorderBrush");
        var toolbar = CreateToolbar();
        if (officers)
        {
            clearHearts = CreateButton("清除全部固定内心", ClearCustomHearts);
            clearHearts.ToolTip = "清除当前账号自建武将档中的固定内心。";
            toolbar.Children.Add(clearHearts);

        }

        var listPanel = new DockPanel { Margin = new Thickness(0, 0, 16, 0) };
        search.ToolTip = "按名称或编号搜索";
        System.Windows.Automation.AutomationProperties.SetName(search, "按名称或编号搜索");
        DockPanel.SetDock(search, Dock.Top);
        search.Margin = new Thickness(0, 0, 0, 6);
        listPanel.Children.Add(search);
        listPanel.Children.Add(list);

        var details = new DockPanel();
        var actions = new WrapPanel();
        DockPanel.SetDock(actions, Dock.Bottom);
        create = CreateButton(officers ? "新建武将" : "新建个性", () => { if (officers) Edit(null); else RunRosterOperation(CreateTrait); });
        actions.Children.Add(create);
        deleteTrait = CreateButton("删除选中个性", () => RunRosterOperation(DeleteTrait));
        undoDelete = CreateButton("撤销删除", UndoTraitDeletion);
        deleteTrait.Visibility = undoDelete.Visibility = Visibility.Collapsed;
        if (officers)
        {
            deleteOfficer = CreateButton("删除选中武将", () => RunRosterOperation(DeleteSelectedOfficer));
            deleteOfficer.Visibility = Visibility.Collapsed;
            actions.Children.Add(deleteOfficer);
            AddOfficerDetails(listPanel, actions, details);
        }
        BuildPage(toolbar, listPanel, details, actions);

        list.SelectionChanged += (_, _) => SelectionChanged();
        traits.SelectionChanged += (_, _) => SelectionChanged();
        files.CanChange += AllowChange;
        files.Changed += SourceChanged;
        Loaded += AttachOwner;
        if (officers) files.OfficerBusy += OfficerEditsPending;
        if (officers) files.PersonalitiesSaved += RefreshPersonalityChoices;
        search.TextChanged += (_, _) => _commands.SearchChanged(
            officers ? AllowChange : CommitTraitCell, () => Filter(), RestoreSearch);
        source.SelectionChanged += (_, _) =>
        {
            if (selecting) return;
            if (!AllowChange()) RestoreSource();
            else SwitchTo(source.SelectedIndex, null);
        };
        SourceChanged();
    }

    private WrapPanel CreateToolbar()
    {
        var toolbar = new WrapPanel();
        toolbar.Children.Add(source);
        source.Margin = new Thickness(0, 0, 8, 6);
        source.Items.Add(officers ? "剧本武将" : "固定个性");
        source.Items.Add(officers ? "自建武将" : "自建个性");
        if (officers) source.Items.Add("通用武将");
        source.SelectedIndex = 0;
        toolbar.Children.Add(CreateButton("选择游戏根目录", SelectRoot));
        if (officers)
        {
            scenarioPicker.ToolTip = "选择剧本（编号、名称和文件名）";
            System.Windows.Automation.AutomationProperties.SetName(scenarioPicker, "选择武将剧本");
            ScrollViewer.SetVerticalScrollBarVisibility(scenarioPicker, ScrollBarVisibility.Visible);
            toolbar.Children.Add(scenarioPicker);
            scenarioPicker.SelectionChanged += (_, _) => ScenarioSelectionChanged();
        }
        var manual = new Button { Content = "手动配置", MinHeight = 32, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
        manual.ContextMenu = new System.Windows.Controls.ContextMenu();
        AddManualOption(manual.ContextMenu, "选择共享剧本", SelectShared);
        AddManualOption(manual.ContextMenu, "选择账号 Saves 文件夹", SelectProfile);
        if (officers) AddManualOption(manual.ContextMenu, "选择立绘图库", SelectPortraitDirectory);
        if (officers)
        {
            AddManualOption(manual.ContextMenu, "浏览其他武将剧本文件", SelectScenario);
            AddManualOption(manual.ContextMenu, "导出 V 大兼容武将副本", () => ExchangeVanOfficerFile(import: false));
            AddManualOption(manual.ContextMenu, "导入 V 大编辑后的武将副本", () => ExchangeVanOfficerFile(import: true));
        }
        manual.Click += (_, _) =>
        {
            manual.ContextMenu.PlacementTarget = manual;
            manual.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            manual.ContextMenu.IsOpen = true;
        };
        toolbar.Children.Add(manual);
        toolbar.Children.Add(CreateButton("重新载入", () => _ = ReloadAsync()));
        return toolbar;
    }

    private void AddOfficerDetails(DockPanel listPanel, WrapPanel actions, DockPanel details)
    {
        listPanel.Children.Remove(list);
        DockPanel.SetDock(actions, Dock.Bottom);
        listPanel.Children.Add(actions);
        listPanel.Children.Add(list);
        var picture = new StackPanel { Width = 135 };
        picture.Children.Add(portrait);
        picture.Children.Add(portraitNote);
        var portraitCard = new Border
        {
            Child = picture, Padding = new Thickness(10), CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 14, 8)
        };
        ThemeBrush.Bind(portraitCard, Border.BackgroundProperty, "KanhaiCardElevatedBrush");
        ThemeBrush.Bind(portraitCard, Border.BorderBrushProperty, "KanhaiBorderBrush");
        portrait.Height = 228;
        portrait.Width = 135;
        DockPanel.SetDock(officerHeading, Dock.Top);
        details.Children.Add(officerHeading);
        DockPanel.SetDock(portraitCard, Dock.Left);
        details.Children.Add(portraitCard);
        details.Children.Add(editorHost);
    }

    private void BuildPage(WrapPanel toolbar, DockPanel listPanel, DockPanel details, WrapPanel actions)
    {
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(176) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.Children.Add(listPanel);
        Grid.SetColumn(details, 1);
        columns.Children.Add(details);

        var host = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(path, Dock.Top);
        path.Margin = new Thickness(0, 4, 0, 12);
        var messages = new ScrollViewer { Content = status, MaxHeight = 132,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        DockPanel.SetDock(messages, Dock.Bottom);
        status.Margin = new Thickness(0, 10, 0, 0);
        host.Children.Add(toolbar);
        host.Children.Add(path);
        host.Children.Add(messages);
        if (officers)
        {
            host.Children.Add(columns);
        }
        else
        {
            listPanel.Children.Remove(search);
            var overview = new DockPanel();
            DockPanel.SetDock(search, Dock.Top);
            DockPanel.SetDock(actions, Dock.Bottom);
            overview.Children.Add(search);
            overview.Children.Add(actions);
            actions.Children.Add(deleteTrait);
            actions.Children.Add(undoDelete);
            actions.Children.Add(CreateButton("保存到文件", () => RunRosterOperation(SaveTraits)));
            actions.Children.Add(CreateButton("还原改动", ResetTraits));
            DockPanel.SetDock(customTraitPreview, Dock.Bottom);
            overview.Children.Add(customTraitPreview);
            overview.Children.Add(traits);
            EnableTraitCellEditing();
            host.Children.Add(overview);
        }
        var frame = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16), Child = host
        };
        ThemeBrush.Bind(frame, Border.BackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(frame, Border.BorderBrushProperty, "KanhaiBorderBrush");
        Content = frame;
    }

    private void AttachOwner(object sender, RoutedEventArgs e)
    {
        var owner = Window.GetWindow(this);
        if (_owner == owner) return;
        if (_owner is not null) _owner.Closed -= OwnerClosed;
        _owner = owner;
        if (_owner is not null) _owner.Closed += OwnerClosed;
    }

    private void OwnerClosed(object? sender, EventArgs e) => Close();

    internal void Close()
    {
        if (_commands.IsClosed) return;
        _commands.Close();
        _portraitSelection.Clear();
        Loaded -= AttachOwner;
        if (_owner is not null) _owner.Closed -= OwnerClosed;
        _owner = null;
        files.CanChange -= AllowChange;
        files.Changed -= SourceChanged;
        if (officers) files.OfficerBusy -= OfficerEditsPending;
        if (officers) files.PersonalitiesSaved -= RefreshPersonalityChoices;
    }

    private void SourceChanged()
    {
        if (_commands.IsClosed) return;
        Load();
        if (officers) RefreshScenarioCatalog();
    }

    private void SelectPortraitDirectory()
    {
        var dialog = new OpenFolderDialog { Title = "选择按武将名或头像资源编号命名的 PNG/JPG 图库" };
        if (dialog.ShowDialog() != true) return;
        portraitDirectory = dialog.FolderName;
        RenderDetail();
    }

    private bool _runningOperation;
    internal bool IsBusy => _commands.IsBusy || _runningOperation;

    private async void RunRosterOperation(Func<Task> execute)
    {
        if (IsBusy || _commands.IsClosed) return;
        _runningOperation = true;
        try { await execute(); }
        catch (Exception ex) { if (!_commands.IsClosed) status.Text = ex.Message; }
        finally { _runningOperation = false; }
    }

    private bool CurrentDocument(RosterDocument? document, long version) =>
        files.Version == version && ReferenceEquals(current, document) && !HasUnsavedEdit;

    private void ClearCustomHearts()
    {
        if (!AllowChange() || current is not { } document) return;
        long version = files.Version;
        int? selected = Selected?.Id;
        try
        {
            bool Confirm() => System.Windows.MessageBox.Show(Window.GetWindow(this),
                $"清除当前账号所有自建武将的固定内心？\n\n武将资料和已有战局里的内心会保留。\n\n{document.Path}",
                "清除全部固定内心", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
            if (_commands.TryClear(document.HasCustomHeartExtension, document.EnsureCustomGameClosed, Confirm,
                () => CurrentDocument(document, version), document.ClearCustomHearts))
                ReloadCommitted(selected, "已清除全部固定内心，武将资料已保留。");
        }
        catch (Exception ex) { if (!_commands.IsClosed) status.Text = ex.Message; }
    }

    private void ExchangeVanOfficerFile(bool import)
    {
        if (!AllowChange()) return;
        var document = current;
        long version = files.Version;
        int? selected = Selected?.Id;
        try
        {
            string? Pick()
            {
                Microsoft.Win32.FileDialog dialog = import
                    ? new OpenFileDialog { Filter = "V 大自建武将副本|editdataexSC.s14|S14 文件|*.s14" }
                    : new Microsoft.Win32.SaveFileDialog { FileName = "editdataexSC.s14",
                        Filter = "S14 文件|*.s14", Title = "在独立文件夹保存 V 大兼容副本", OverwritePrompt = false };
                return dialog.ShowDialog() == true ? dialog.FileName : null;
            }
            bool Confirm() => System.Windows.MessageBox.Show($"导入会替换此账号的武将列表，并保留仍在原槽位的固定内心。\n{document!.Path}",
                "导入 V 大副本", MessageBoxButton.OKCancel) == MessageBoxResult.OK;
            void Execute(string file)
            {
                if (import) document!.ImportVanOfficerFile(file);
                else
                {
                    document!.ExportVanOfficerFile(file);
                    status.Text = $"V 大兼容副本已保存到 {file}";
                }
            }
            if (_commands.TryExchange(document?.Kind == RosterKind.CustomOfficer, import, Pick, Confirm,
                () => CurrentDocument(document, version), Execute) && import)
                ReloadCommitted(selected, "已导入武将副本并保留原槽位的固定内心。");
        }
        catch (Exception ex) { if (!_commands.IsClosed) status.Text = ex.Message; }
    }

    private void ReloadCommitted(int? selected, string message)
    {
        Load(selected);
        status.Text = current is null ? message + "重新载入失败。" + status.Text : message;
    }

    private static void AddManualOption(System.Windows.Controls.ContextMenu menu, string title, Action action)
    {
        var item = new System.Windows.Controls.MenuItem { Header = title };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void SelectRoot()
    {
        var dialog = new OpenFolderDialog { Title = "选择包含 0010_SC 和 Profile 的曲海游戏根目录" };
        if (files.Root is { } root && Directory.Exists(root)) dialog.InitialDirectory = root;
        long version = files.Version;
        if (dialog.ShowDialog() == true && !_commands.IsClosed && files.Version == version)
            files.ChooseRoot(dialog.FolderName);
    }

    private void SelectShared()
    {
        var dialog = new OpenFileDialog { Filter = "共享剧本|fixdataex.s14", Title = "选择共享剧本" };
        long version = files.Version;
        if (dialog.ShowDialog() != true || _commands.IsClosed || files.Version != version) return;
        files.ConfigureFiles(dialog.FileName, null);
    }

    private void SelectScenario()
    {
        if (!AllowChange()) return;
        var dialog = new OpenFileDialog { Filter = "武将剧本|scedaex*.s14", Title = "选择武将所在剧本", InitialDirectory = Path.GetDirectoryName(Shared) };
        long version = files.Version;
        if (dialog.ShowDialog() != true || _commands.IsClosed || files.Version != version) return;
        SelectScenarioPath(dialog.FileName);
    }

    private string DefaultScenarioPath => RosterCommands.ScenarioPath(Shared, null, null);
    private string ActiveScenarioPath => RosterCommands.ScenarioPath(Shared, scenarioRoot, scenario);

    private void RestoreSource()
    {
        WithoutSelectionEvents(() => source.SelectedIndex = loadedSource);
        SyncScenarioPicker();
    }

    private void SelectScenarioPath(string file)
    {
        if (AllowChange()) SwitchTo(Common ? 2 : 0, file);
        else RestoreSource();
    }

    private void SwitchTo(int target, string? file)
    {
        void Apply(RosterLoader.Snapshot data)
        {
            if (file is not null)
            {
                scenario = file;
                scenarioRoot = Shared;
            }
            WithoutSelectionEvents(() => source.SelectedIndex = target);
            BindDocument(data, null);
        }
        ReadSource(true, target == 1, file, Apply, target == 2);
    }

    private void ScenarioSelectionChanged()
    {
        if (updatingScenarioPicker || scenarioPicker.SelectedItem is not RosterScenarioChoice choice) return;
        if (!AllowChange())
        {
            SyncScenarioPicker();
            return;
        }
        if (RosterCommands.SameScenario(Custom, ActiveScenarioPath, choice.Path)) return;
        SelectScenarioPath(choice.Path);
    }

    private void SyncScenarioPicker()
    {
        if (!officers) return;
        updatingScenarioPicker = true;
        try
        {
            scenarioPicker.Visibility = Custom || Common ? Visibility.Collapsed : Visibility.Visible;
            scenarioPicker.SelectedItem = RosterCommands.MatchScenario(
                scenarioPicker.Items.OfType<RosterScenarioChoice>(), item => item.Path, ActiveScenarioPath);
            var choice = RosterCommands.ExtraScenario(Custom, scenarioPicker.SelectedItem as RosterScenarioChoice,
                ActiveScenarioPath, File.Exists, RosterResources.Scenario);
            if (choice is not null)
            {
                scenarioPicker.ItemsSource = scenarioPicker.Items.OfType<RosterScenarioChoice>().Append(choice).ToArray();
                scenarioPicker.SelectedItem = choice;
            }
            if (!Custom && scenarioPicker.SelectedItem is RosterScenarioChoice active && current?.Kind == RosterKind.ScenarioOfficer)
                path.Text = $"{active.Id:D2}  {active.Title ?? "（名称读取失败）"}  ·  {current.Path}";
        }
        finally { updatingScenarioPicker = false; }
    }

    private void RefreshScenarioCatalog(bool refresh = false)
    {
        if (_commands.IsClosed) return;
        scenarioPicker.IsEnabled = false;
        scenarioPicker.ToolTip = "正在预读剧本名称…";
        _ = _commands.RefreshAsync(() => files.PreloadScenarios(refresh),
            choices => BindCatalog(choices, choices.Length == 0 ? "未发现剧本，请选择游戏根目录或手动配置。"
                : $"共 {choices.Length} 个剧本，按编号排序。可直接选择名称。"),
            error => BindCatalog(null, "剧本目录读取失败：" + error.Message));
    }

    private void BindCatalog(RosterScenarioChoice[]? choices, string hint)
    {
        updatingScenarioPicker = true;
        try { scenarioPicker.ItemsSource = choices; }
        finally { updatingScenarioPicker = false; }
        if (choices is not null) SyncScenarioPicker();
        scenarioPicker.ToolTip = hint;
        scenarioPicker.IsEnabled = true;
    }

    private void SelectProfile()
    {
        var dialog = new OpenFolderDialog { Title = "选择游戏账号的 Saves 文件夹" };
        long version = files.Version;
        if (dialog.ShowDialog() != true || _commands.IsClosed || files.Version != version) return;
        if (files.ConfigureFiles(null, dialog.FolderName) && !Common) source.SelectedIndex = 1;
    }

    internal static Button CreateButton(string title, Action action)
    {
        var button = new Button { Content = title, MinHeight = 32, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
        button.Click += (_, _) => action();
        return button;
    }

    internal sealed record Choice(int Id, string Name)
    {
        public string Label => $"{Id:D3}  {Name}";
        public override string ToString() => Label;
    }
}
