using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Brushes = System.Windows.Media.Brushes;
using LiKanhaiTools.Native.Game;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using ListBox = System.Windows.Controls.ListBox;
using TabControl = System.Windows.Controls.TabControl;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using Choice = LiKanhaiTools.RosterPage.Choice;

namespace LiKanhaiTools;

internal sealed partial class LiveOfficerPage : UserControl
{
    private sealed record GameOption(int Id, string Name) { public string Label => $"{Name} · PID {Id}"; }
    private sealed record CityOption(int Id, string Name) { public string Label => $"{Id:D2}  {Name}"; }
    private readonly ComboBox processes = new() { MinWidth = 200, DisplayMemberPath = nameof(GameOption.Label) };
    private readonly ComboBox states = new() { MinWidth = 105, SelectedIndex = 0, ItemsSource = new[] { "全部", "已登场", "未登场", "未发现", "死亡" } };
    private readonly TextBox search = new() { MinWidth = 105 };
    private readonly ListBox people = new();
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock officerTitle = new() { FontSize = 27, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
    private readonly WrapPanel officerMeta = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock officerCount = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly TabControl tabs = new();
    private readonly ComboBox returnCity = new() { MinWidth = 140, DisplayMemberPath = nameof(CityOption.Label) };
    private readonly ComboBox returnForce = new() { MinWidth = 145, DisplayMemberPath = nameof(Choice.Label) };
    private readonly WrapPanel returnActions = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock placementHint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button apply;
    private readonly Button reread;
    private readonly Button placement;
    private readonly ContentControl workspace = new()
    {
        HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private readonly Grid officerWorkspace;
    private LiveRecordsPage? recordsPage;
    private readonly Dictionary<NativeGameReader.LiveField, TextBox> inputs = [];
    private readonly Dictionary<int, CheckBox> formations = [];
    private NativeGameReader.LiveOfficerCatalog? catalog;
    private NativeGameReader.LiveOfficerSnapshot? snapshot;
    private Choice[] personalityChoices = [];
    private IReadOnlyDictionary<int, TraitStyle> personalityStyles = new Dictionary<int, TraitStyle>();
    private Choice[] tacticChoices = [];
    private Choice[] policyChoices = [];
    private string? executable;
    private bool loadingSelection;
    private int selectedTab;

    private readonly ILiveSession<LiKanhaiTools.Native.Game.NativeGameReader> _session;

    private readonly LiveCommands<NativeGameReader> commands;
    private readonly Func<(int Id, string Name)[]> list;

    public LiveOfficerPage() : this(DesktopServices.CreateLive()) { }

    internal LiveOfficerPage(ILiveSession<NativeGameReader> session)
        : this(session, () => NativeGameReader.ListGameProcesses().ToArray()) { }

    internal LiveOfficerPage(ILiveSession<NativeGameReader> session, Func<(int Id, string Name)[]> list)
    {
        _session = session;
        this.list = list;
        ThemeBrush.Bind(this, ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(officerTitle, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(officerCount, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        ThemeBrush.Bind(placementHint, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        commands = new(session, busy => IsEnabled = !busy, message => status.Text = message);
        IsVisibleChanged += (_, _) => { if (!IsVisible) commands.Invalidate(); };
        Unloaded += (_, _) => commands.Invalidate();
        var layout = new DockPanel { LastChildFill = true };
        AddToolbar(layout);
        var columns = CreateRosterColumns();
        var editor = new DockPanel { LastChildFill = true };
        var head = new StackPanel();
        head.Children.Add(officerTitle);
        head.Children.Add(officerMeta);
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        apply = MakeButton("应用到当前战局", SaveOfficer, primary: true);
        reread = MakeButton("重新读取武将", ReadSelection);
        actions.Children.Add(apply);
        actions.Children.Add(reread);
        returnActions.Children.Add(new TextBlock { Text = "目标势力", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) });
        returnActions.Children.Add(returnForce);
        returnActions.Children.Add(new TextBlock { Text = "所在城市", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) });
        returnActions.Children.Add(returnCity);
        placement = MakeButton("安排登场／归属", ReturnOfficer);
        returnActions.Children.Add(placement);
        returnForce.SelectionChanged += (_, _) => FilterPlacementCities();
        returnCity.SelectionChanged += (_, _) => UpdatePlacementAction();
        CompleteEditor(columns, editor, head, actions);
        officerWorkspace = columns;
        workspace.Content = officerWorkspace;
        layout.Children.Add(workspace);
        var pageFrame = new Border { Padding = new Thickness(12), CornerRadius = new CornerRadius(12), Child = layout };
        ThemeBrush.Bind(pageFrame, Border.BackgroundProperty, "KanhaiCanvasBrush");
        Content = pageFrame;

        people.SelectionChanged += async (_, _) =>
        {
            if (loadingSelection) return;
            commands.Invalidate();
            ShowOfficer(null, null);
            await Run(ReadSelection);
        };
        processes.SelectionChanged += (_, _) => ClearBattle();
        search.TextChanged += (_, _) => { commands.Invalidate(); Filter(); };
        states.SelectionChanged += (_, _) => { commands.Invalidate(); Filter(); };
        RefreshProcesses();
    }

    private void AddToolbar(DockPanel layout)
    {
        var tools = new WrapPanel();
        tools.Children.Add(processes);
        tools.Children.Add(RosterPage.CreateButton("刷新进程", RefreshProcesses));
        tools.Children.Add(MakeButton("读取战局", LoadBattle, primary: true));
        tools.Children.Add(RosterPage.CreateButton("武将", ShowOfficers));
        tools.Children.Add(RosterPage.CreateButton("战局数据表", ShowDataTables));
        var toolbar = Card(tools);
        toolbar.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(toolbar, Dock.Top);
        layout.Children.Add(toolbar);
        ThemeBrush.Bind(status, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        DockPanel.SetDock(status, Dock.Bottom);
        layout.Children.Add(status);
    }

    private Grid CreateRosterColumns()
    {
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(184) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        var listPanel = new DockPanel();
        var filters = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        filters.Children.Add(Heading("战局武将"));
        filters.Children.Add(officerCount);
        var searchHint = new TextBlock { Text = "姓名、编号或城市", Margin = new Thickness(0, 0, 0, 4) };
        ThemeBrush.Bind(searchHint, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        filters.Children.Add(searchHint);
        filters.Children.Add(search);
        states.Margin = new Thickness(0, 6, 0, 0);
        filters.Children.Add(states);
        search.ToolTip = "按姓名、编号或城市搜索";
        System.Windows.Automation.AutomationProperties.SetName(search, "搜索战局武将");
        DockPanel.SetDock(filters, Dock.Top);
        listPanel.Children.Add(filters);
        VirtualizingPanel.SetIsVirtualizing(people, true);
        VirtualizingPanel.SetVirtualizationMode(people, VirtualizationMode.Recycling);
        people.BorderThickness = new Thickness(0);
        people.ItemTemplate = OfficerListTemplate();
        listPanel.Children.Add(people);
        var rosterCard = Card(listPanel);
        rosterCard.Margin = new Thickness(0, 0, 12, 0);
        columns.Children.Add(rosterCard);
        return columns;
    }

    private void CompleteEditor(Grid columns, DockPanel editor, StackPanel head, WrapPanel actions)
    {
        head.Children.Add(returnActions);
        head.Children.Add(placementHint);
        var header = Card(head);
        ThemeBrush.Bind(header, Border.BackgroundProperty, "KanhaiCardActiveBrush");
        ThemeBrush.Bind(header, Border.BorderBrushProperty, "KanhaiBorderActiveBrush");
        header.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(header, Dock.Top);
        editor.Children.Add(header);
        DockPanel.SetDock(actions, Dock.Bottom);
        editor.Children.Add(actions);
        editor.Children.Add(tabs);
        Grid.SetColumn(editor, 1);
        columns.Children.Add(editor);
    }

    private Button MakeButton(string label, Func<Task> callback, bool primary = false)
    {
        var button = new Button
        {
            Content = label, MinHeight = 32, Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(5, 0, 2, 3)
        };
        ThemeBrush.ApplyStyle(button, primary ? "KanhaiPrimaryButton" : "KanhaiSecondaryButton");
        button.Click += async (_, _) => await Run(callback);
        return button;
    }

    private async Task Run(Func<Task> callback)
    {
        if (commands.IsBusy || !IsEnabled) return;
        try { await callback(); }
        catch (Exception error) { status.Text = error.Message; }
    }

    private void RefreshProcesses()
    {
        int? id = (processes.SelectedItem as GameOption)?.Id;
        ClearBattle();
        processes.ItemsSource = null;
        try
        {
            var games = list().Select(game => new GameOption(game.Id, game.Name)).ToArray();
            processes.ItemsSource = games;
            int? target = LiveOptions.Target(id, games.Select(game => game.Id));
            processes.SelectedItem = games.FirstOrDefault(game => game.Id == target);
            status.Text = "载入存档并停在战局地图，再选择进程并读取战局。";
        }
        catch (Exception error) { status.Text = error.Message; }
    }

    private void ClearBattle()
    {
        commands.Invalidate();
        catalog = null;
        executable = null;
        recordsPage?.Activate(false);
        recordsPage = null;
        workspace.Content = officerWorkspace;
        status.Text = "";
        people.ItemsSource = null;
        officerCount.Text = "等待读取战局";
        ShowOfficer(null, null);
    }

    private void ShowOfficers()
    {
        if (workspace.Content == officerWorkspace) return;
        commands.Invalidate();
        recordsPage?.Activate(false);
        workspace.Content = officerWorkspace;
    }

    private void ShowDataTables()
    {
        if (catalog is not { } data) { status.Text = "请先读取当前战局。"; return; }
        commands.Invalidate();
        recordsPage ??= new LiveRecordsPage(data.Battle, OpenRegisteredOfficer, _session);
        recordsPage.Activate(true);
        workspace.Content = recordsPage;
        status.Text = "";
    }

    private async Task OpenRegisteredOfficer(ushort id)
    {
        if (commands.IsBusy || recordsPage is null || workspace.Content != recordsPage) return;
        ShowOfficers();
        states.SelectedIndex = 0;
        search.Clear();
        loadingSelection = true;
        people.SelectedItem = catalog?.Officers.FirstOrDefault(row => row.Id == id);
        loadingSelection = false;
        await Run(ReadSelection);
    }

    private async Task LoadBattle()
    {
        if (processes.SelectedItem is not GameOption game) throw new InvalidOperationException("请选择已进入战局的游戏进程。");
        ClearBattle();
        var published = await commands.ReadAsync(game.Id,
            reader => (Catalog: reader.LoadLiveOfficers(), Names: DesktopServices.ReadLiveChoices(
                reader.ExecutablePath, StyleFromFixedType, TraitStyle.Custom), reader.ExecutablePath),
            () => ReferenceEquals(processes.SelectedItem, game) && workspace.Content == officerWorkspace, loaded =>
            {
                LiveRules.RequireProcess(game.Id, loaded.Catalog.Battle.ProcessId);
                catalog = loaded.Catalog;
                (personalityChoices, tacticChoices, policyChoices, personalityStyles) = loaded.Names;
                executable = loaded.ExecutablePath;
                Filter();
                status.Text = $"已读取 {catalog.Battle.Year} 年战局，共 {catalog.Officers.Length} 名武将。";
                if (people.Items.Count == 0) return;
                loadingSelection = true;
                try { people.SelectedIndex = 0; }
                finally { loadingSelection = false; }
            });
        if (published && people.SelectedItem is not null) await ReadSelection();
    }

    private readonly LiveListViewModel<NativeGameReader.LiveOfficerRow> _query = new(row => row.Id);

    private void Filter()
    {
        if (catalog is not { } data) return;
        var selected = (people.SelectedItem as NativeGameReader.LiveOfficerRow)?.Id;
        _query.Officers(data.Officers, search.Text, states.SelectedIndex, selected,
            row => (row.Status, row.Name, row.City));
        loadingSelection = true;
        try
        {
            people.ItemsSource = _query.Rows;
            officerCount.Text = $"显示 {_query.Rows.Count} / {data.Officers.Length} 人";
            people.SelectedItem = _query.Selected;
        }
        finally { loadingSelection = false; }
        if (people.SelectedItem is null) ShowOfficer(null, null);
    }

    private static OfficerTarget<NativeGameReader.LiveBattle> Target(NativeGameReader.LiveOfficerSnapshot value) =>
        new(value.Id, value.Battle);

    private bool Owns(NativeGameReader.LiveOfficerRow row) =>
        catalog is { } data && LiveRules.CanReadOfficer(workspace.Content == officerWorkspace,
            (processes.SelectedItem as GameOption)?.Id, data.Battle.ProcessId, ReferenceEquals(people.SelectedItem, row),
            data.Officers.Any(person => ReferenceEquals(person, row)));

    private bool Editing(NativeGameReader.LiveOfficerRow row, NativeGameReader.LiveOfficerSnapshot before) =>
        catalog is { } data && LiveRules.CanEditOfficer(Owns(row), ReferenceEquals(snapshot, before),
            new OfficerTarget<NativeGameReader.LiveBattle>(row.Id, data.Battle), Target(before));

    private async Task ReadSelection()
    {
        ShowOfficer(null, null);
        if (catalog is not { } data || people.SelectedItem is not NativeGameReader.LiveOfficerRow row) return;
        await commands.ReadAsync(data.Battle.ProcessId, reader => reader.LoadLiveOfficer(data.Battle, row.Id),
            () => ReferenceEquals(catalog, data) && Owns(row), loaded =>
            {
                if (!ReferenceEquals(catalog, data) || !Owns(row)) return;
                LiveRules.RequireOfficer(new OfficerTarget<NativeGameReader.LiveBattle>(row.Id, data.Battle), Target(loaded));
                ShowOfficer(row, loaded);
                status.Text = "修改表单后点「应用到当前战局」。";
            });
    }

    private void ShowOfficer(NativeGameReader.LiveOfficerRow? selected, NativeGameReader.LiveOfficerSnapshot? loaded)
    {
        snapshot = loaded;
        if (tabs.SelectedIndex >= 0) selectedTab = tabs.SelectedIndex;
        tabs.Items.Clear();
        inputs.Clear();
        formations.Clear();
        returnActions.Visibility = Visibility.Collapsed;
        placementHint.Visibility = Visibility.Collapsed;
        reread.IsEnabled = people.SelectedItem is not null;
        apply.IsEnabled = loaded is not null;
        officerTitle.Text = selected?.Name ?? "选择一名武将";
        officerMeta.Children.Clear();
        if (selected is not null)
        {
            officerMeta.Children.Add(Chip($"武将 {selected.Id:D4}", TraitStyle.Unknown));
            officerMeta.Children.Add(Chip($"{selected.Status:D2} {selected.State}", selected.Status == 9 ? TraitStyle.Red : TraitStyle.Gold));
            officerMeta.Children.Add(Chip($"{selected.CityId:D2} {selected.City}", TraitStyle.Unknown));
            string forceName = catalog?.Forces.FirstOrDefault(force => force.Id == selected.ForceId)?.Name ??
                (selected.ForceId == 0 ? "无所属" : "势力未识别");
            officerMeta.Children.Add(Chip($"{selected.ForceId:D2} {forceName}", TraitStyle.Unknown));
        }
        if (loaded is null || selected is null) return;
        AddOfficerTabs(loaded);
        ShowPlacement(selected, loaded);
    }

    private void AddOfficerTabs(NativeGameReader.LiveOfficerSnapshot loaded)
    {
        foreach (var group in NativeGameReader.LiveFields.GroupBy(field => field.Group).OrderBy(group => group.Key != "能力与配备"))
        {
            var panel = new StackPanel { Margin = new Thickness(8, 10, 10, 0) };
            foreach (var section in group.GroupBy(FieldSection))
            {
                var content = AddSection(panel, section.Key);
                if (section.Key == "五维能力")
                {
                    AddAbilities(content, section.ToArray(), loaded.Bytes);
                    continue;
                }
                if (section.Key == "个性")
                    content.Children.Add(TraitLegend());
                if (section.Key == "内心倾向" && NativeGameReader.MissingCustomHeart(loaded))
                {
                    var heartNote = new TextBlock
                    {
                        Text = "12 项均为中立。安排登场时会自动补齐。",
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5)
                    };
                    ThemeBrush.Bind(heartNote, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
                    content.Children.Add(heartNote);
                    var restore = RosterPage.CreateButton("载入／生成内心", () => PopulateHeart(loaded));
                    restore.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
                    content.Children.Add(restore);
                }
                foreach (var field in section)
                    AddField(content, field, loaded.Bytes);
            }
            if (group.Key == "能力与配备") AddFormations(AddSection(panel, "可用阵型"), loaded.Bytes);
            tabs.Items.Add(new TabItem { Header = group.Key, Content = new ScrollViewer
                { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        }
        tabs.SelectedIndex = Math.Min(selectedTab, tabs.Items.Count - 1);
    }

    private void PopulateHeart(NativeGameReader.LiveOfficerSnapshot officer)
    {
        try
        {
            if (commands.IsBusy || executable is not { } path ||
                people.SelectedItem is not NativeGameReader.LiveOfficerRow row || !Editing(row, officer)) return;
            var values = LiveResources.Heart(officer, path);
            if (values is null || !Editing(row, officer)) return;
            foreach (var (field, value) in values)
                if (inputs.TryGetValue(field, out var input)) input.Text = value;
            status.Text = "已从固定内心记录载入，或按武将编号生成默认内心。点「应用到当前战局」写入。";
        }
        catch (Exception error) { status.Text = error.Message; }
    }

    private OfficerForm<NativeGameReader.LiveField> CaptureForm(byte[] bytes) =>
        new(NativeGameReader.LiveFields.Select(field => new OfficerInput<NativeGameReader.LiveField>(
                field, field.Name, NativeGameReader.FormatLiveField(bytes, field), field.Text, field.Count, field.Min, field.Max)),
            inputs.ToDictionary(pair => pair.Key, pair => pair.Value.Text),
            formations.Where(pair => pair.Value.IsChecked == true).Select(pair => pair.Key),
            NativeGameReader.LiveFormations(bytes), formations.Keys);

    private async Task SaveOfficer()
    {
        if (snapshot is not { } before || people.SelectedItem is not NativeGameReader.LiveOfficerRow row ||
            !Editing(row, before)) return;
        var expected = before with { Bytes = (byte[])before.Bytes.Clone() };
        var form = CaptureForm(expected.Bytes);
        if (form.Error is { } message) { status.Text = message; return; }
        await commands.WriteVerifiedAsync(expected.Battle.ProcessId,
            reader => reader.SaveLiveOfficer(expected, form.Values, form.Formations),
            () => Editing(row, before),
            Target(expected), Target,
            after =>
            {
                var updated = row with { Name = NativeGameReader.FormatLiveField(after.Bytes, NativeGameReader.LiveFields[0]) +
                    NativeGameReader.FormatLiveField(after.Bytes, NativeGameReader.LiveFields[1]) };
                RefreshRow(updated, after);
                status.Text = "已写入并回读确认。重新打开游戏内名单可刷新显示，保存进度可保留修改。";
            });
    }

    private async Task ReturnOfficer()
    {
        if (snapshot is not { } before || people.SelectedItem is not NativeGameReader.LiveOfficerRow row ||
            !Editing(row, before) || catalog is not { } data) return;
        var city = returnCity.SelectedItem as CityOption;
        var force = returnForce.SelectedItem as Choice;
        var expected = before with { Bytes = (byte[])before.Bytes.Clone() };
        var form = CaptureForm(expected.Bytes);
        if (form.Error is { } message) { status.Text = message; return; }
        var (unavailable, error) = CheckPlacement(row, expected, data, city, force, form);
        if (error is not null || city is null || force is null)
        {
            status.Text = unavailable ?? error;
            return;
        }
        await commands.WriteVerifiedAsync(expected.Battle.ProcessId,
            reader => reader.SaveLiveOfficer(expected, new Dictionary<NativeGameReader.LiveField, string>(), null, city.Id, force.Id),
            () => StillPlacing(row, before, city, force),
            Target(expected), Target,
            after =>
            {
                states.SelectedIndex = 0;
                RefreshRow(row with { Status = LiveOptions.PlacedStatus(force.Id), CityId = city.Id, City = city.Name, ForceId = force.Id }, after);
                status.Text = $"已将武将 {row.Id:D4} {row.Name} 安排至 {city.Label}，归属 {force.Label}，并核对游戏名册。"
                    + (force.Id == 0 ? "在野武将须登庸后才能接任务。" : "请从目标城市重新打开任务选将名单。");
            });
    }

    private (string? Unavailable, string? Error) CheckPlacement(NativeGameReader.LiveOfficerRow row,
        NativeGameReader.LiveOfficerSnapshot expected, NativeGameReader.LiveOfficerCatalog data,
        CityOption? city, Choice? force, OfficerForm<NativeGameReader.LiveField> form)
    {
        string? unavailable = LiveOptions.Serving(row.Status) ? NativeGameReader.LiveTransferUnavailable(expected.Bytes, data.Cities) : null;
        var error = LiveRules.ValidatePlacement(row.Status, unavailable is null && returnActions.Visibility == Visibility.Visible,
            city?.Id, force?.Id, form.Dirty, data.Forces.Select(item => item.Id),
            data.Cities.Select(item => (item.Id, item.ForceId)));
        return (unavailable, error);
    }

    private bool StillPlacing(NativeGameReader.LiveOfficerRow row, NativeGameReader.LiveOfficerSnapshot before,
        CityOption city, Choice force) =>
        Editing(row, before) && ReferenceEquals(returnCity.SelectedItem, city) && ReferenceEquals(returnForce.SelectedItem, force);

    private void RefreshRow(NativeGameReader.LiveOfficerRow row, NativeGameReader.LiveOfficerSnapshot loaded)
    {
        if (catalog is not { } data) return;
        catalog = data with { Officers = data.Officers.Select(person => person.Id == row.Id ? row : person).ToArray() };
        Filter();
        loadingSelection = true;
        people.SelectedItem = row;
        loadingSelection = false;
        if (people.SelectedItem is not null) ShowOfficer(row, loaded);
    }
}
