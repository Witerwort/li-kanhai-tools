using System.Windows;
using System.Windows.Controls;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using Color = System.Windows.Media.Color;
using LiKanhaiTools.Native.Game;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using ListBox = System.Windows.Controls.ListBox;
using TextBox = System.Windows.Controls.TextBox;
using Module = LiKanhaiTools.LiveCatalog.Module;
using Category = LiKanhaiTools.Native.Game.NativeGameReader.LiveCategory;

namespace LiKanhaiTools;

internal sealed class LiveRecordsPage : System.Windows.Controls.UserControl
{
    private readonly NativeGameReader.LiveBattle battle;
    private readonly Module[] modules;
    private Module activeModule;
    private readonly WrapPanel groupBar = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly WrapPanel moduleBar = new() { Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock tableTitle = new() { FontSize = 23, FontWeight = FontWeights.Bold };
    private readonly TextBlock tableSummary = new() { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly Border banner;
    private readonly TextBox search = new() { MinWidth = 170, ToolTip = "按编号或名称搜索" };
    private readonly ListBox records = new() { DisplayMemberPath = nameof(NativeGameReader.LiveRecordRow.Label),
        BorderThickness = new Thickness(0), HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch };
    private readonly StackPanel fields = new() { Margin = new Thickness(10, 0, 0, 0) };
    private readonly TextBlock status = new() { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly Button save = new() { Content = "应用到当前战局", IsEnabled = false, Margin = new Thickness(5, 0, 0, 0) };
    private readonly Button openOfficer = new() { Content = "打开武将完整编辑", Visibility = Visibility.Collapsed, Margin = new Thickness(5, 0, 0, 0) };
    private readonly Dictionary<string, Func<string>> inputs = [];
    private NativeGameReader.LiveRecordRow[] rows = [];
    private bool hasLoaded;
    private HashSet<byte> protectedEffects = [];

    private readonly LiveCommands<NativeGameReader> commands;
    private bool active = true;
    private bool binding;

    internal void Activate(bool value)
    {
        active = value;
        if (!active) commands.Invalidate();
    }

    public LiveRecordsPage(NativeGameReader.LiveBattle battle, Func<ushort, Task> openRegisteredOfficer) : this(battle, openRegisteredOfficer, DesktopServices.CreateLive()) { }

    internal LiveRecordsPage(NativeGameReader.LiveBattle battle, Func<ushort, Task> openRegisteredOfficer, ILiveSession<LiKanhaiTools.Native.Game.NativeGameReader> session)
    {
        this.battle = battle;
        var panel = new DockPanel();
        DockPanel.SetDock(groupBar, Dock.Top);
        panel.Children.Add(groupBar);
        DockPanel.SetDock(moduleBar, Dock.Top);
        panel.Children.Add(moduleBar);
        var bannerText = new StackPanel();
        bannerText.Children.Add(tableTitle);
        bannerText.Children.Add(tableSummary);
        banner = new Border { Child = bannerText, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 9, 14, 10),
            Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(banner, Dock.Top);
        panel.Children.Add(banner);
        var refresh = AddActions(panel);
        AddRecordsGrid(panel);
        Content = panel;
        commands = new(session, busy => panel.IsEnabled = !busy, message => status.Text = message);
        IsVisibleChanged += (_, _) => { if (!IsVisible) commands.Invalidate(); };
        Unloaded += (_, _) => commands.Invalidate();

        modules = LiveCatalog.Create();
        activeModule = modules[0];
        foreach (var group in modules.GroupBy(module => module.Group))
        {
            var groupModules = group.ToArray();
            groupBar.Children.Add(NavigationButton(group.Key, () => SelectModule(groupModules[0])));
        }
        UpdateNavigation();
        Loaded += async (_, _) =>
        {
            if (hasLoaded) return;
            hasLoaded = true;
            await Run(Reload);
        };
        refresh.Click += async (_, _) => await Run(Reload);
        save.Click += async (_, _) => await Run(Save);
        openOfficer.Click += async (_, _) =>
        {
            if (!active || commands.IsBusy || records.SelectedItem is not NativeGameReader.LiveRecordRow
                { Category: Category.RegisteredOfficer } row || !Owns(row) || row.Id is < 0 or > ushort.MaxValue) return;
            await openRegisteredOfficer(checked((ushort)row.Id));
        };
        search.TextChanged += (_, _) => { commands.Invalidate(); Filter(); };
        records.SelectionChanged += (_, _) => { if (!binding) commands.Invalidate(); Render(); };
    }

    private Button AddActions(DockPanel panel)
    {
        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var refresh = new Button { Content = "重新读取", Margin = new Thickness(6, 0, 6, 0) };
        top.Children.Add(refresh);
        top.Children.Add(search);
        top.Children.Add(save);
        top.Children.Add(openOfficer);
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);
        DockPanel.SetDock(status, Dock.Bottom);
        panel.Children.Add(status);
        return refresh;
    }

    private void AddRecordsGrid(DockPanel panel)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(176), MinWidth = 110 });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(records);
        var details = new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetColumn(details, 1);
        grid.Children.Add(details);
        panel.Children.Add(grid);
    }

    private Task SelectModule(Module module) => Run(async () =>
    {
        if (module == activeModule) return;
        activeModule = module;
        search.Clear();
        UpdateNavigation();
        await Reload();
    });

    private static Button NavigationButton(string text, Func<Task> pick)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(9, 4, 9, 4) };
        button.Click += async (_, _) => await pick();
        return button;
    }

    private SolidColorBrush accent = new(Color.FromRgb(64, 81, 117));
    private void UpdateNavigation()
    {
        var active = activeModule;
        var rgb = AccentColor(active.Category);
        accent = new(Color.FromRgb((byte)rgb.Item1, (byte)rgb.Item2, (byte)rgb.Item3));
        foreach (Button button in groupBar.Children)
        {
            bool isGroup = Equals(button.Content, active.Group);
            button.FontWeight = isGroup ? FontWeights.Bold : FontWeights.Normal;
            ThemeBrush.ApplyStyle(button, isGroup ? "KanhaiPrimaryButton" : "KanhaiSecondaryButton");
        }
        moduleBar.Children.Clear();
        foreach (var item in modules.Where(item => item.Group == active.Group))
        {
            var button = NavigationButton(item.Name, () => SelectModule(item));
            ThemeBrush.ApplyStyle(button, item == active ? "KanhaiPrimaryButton" : "KanhaiSecondaryButton");
            if (item == active)
            {
                button.FontWeight = FontWeights.Bold;
            }
            moduleBar.Children.Add(button);
        }
        ThemeBrush.Bind(banner, Border.BackgroundProperty, "KanhaiCardElevatedBrush");
        ThemeBrush.Bind(banner, Border.BorderBrushProperty, "KanhaiBorderBrush");
        banner.BorderThickness = new Thickness(1);
        tableTitle.Text = active.Name.Split('·')[^1].Trim();
        ThemeBrush.Bind(tableTitle, TextBlock.ForegroundProperty, "KanhaiAccentBrush");
        ThemeBrush.Bind(tableSummary, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        tableSummary.Text = Summary(active.Category);
        tableSummary.Visibility = tableSummary.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static (int, int, int) AccentColor(Category category) => category switch
    {
        Category.Force => (54, 83, 135), Category.Corps => (63, 102, 145),
        Category.Diplomacy => (82, 77, 141),
        Category.Foreign or Category.ForeignTrade => (69, 84, 139),
        Category.City => (46, 109, 80), Category.Gate => (63, 107, 57),
        Category.Region => (30, 114, 108), Category.Building => (92, 110, 57),
        _ => OtherAccentColor(category)
    };

    private static (int, int, int) OtherAccentColor(Category category) => category switch
    {
        Category.Army => (147, 70, 45), Category.Treasure => (143, 96, 30),
        Category.TacticBook or Category.TacticBookDefinition => (142, 76, 86),
        Category.RegisteredOfficer => (118, 70, 128), Category.RegisteredTrait => (146, 63, 118),
        _ => (53, 103, 112)
    };

    private static string Summary(Category category) => category switch
    {
        Category.Force => "君主、爵位、国号、军师与势力发展。可从本势力不同城市、军团选择继任者。",
        Category.Diplomacy => "双方的心证分别修改。同盟期限会同步到两方，填 0 可解除同盟。",
        Category.Corps => "军团长、军团序号和辖区。独立军团可连同辖区移交其他势力。",
        Category.City => "太守、驻军、士气与城防。选择目标势力或军团，可同时移交城市和辖区。",
        Category.Gate => "守将、驻军、士气与关防。关隘可改到同一势力的其他城市。",
        Category.Region => "调整附属城市、开发、产出和治安。改属时会解除原负责人的任命。",
        _ => OtherSummary(category)
    };

    private static string OtherSummary(Category category) => category switch
    {
        Category.Army => "主将、部队状态与配置",
        Category.Building => "独立设施可切换种类或移动到空地图格。城市和关隘的地形布局由地图编辑器调整。",
        Category.Treasure => "宝物属性、持有人与所在",
        Category.TacticBook or Category.TacticBookDefinition => "战法书与对应战法",
        Category.Foreign or Category.ForeignTrade => "外国资料、友好度与技术",
        Category.RegisteredOfficer => "这里可直接改五维。个性、战法、阵型、关系和内心在「打开武将完整编辑」里修改。",
        Category.RegisteredTrait or Category.Trait => "个性条件、效果及数值",
        _ => ""
    };

    private async Task Run(Func<Task> action)
    {
        if (!active || commands.IsBusy || !IsEnabled) return;
        try { await action(); }
        catch (Exception error) { status.Text = error.Message; }
    }

    private async Task Reload()
    {
        var module = activeModule;
        rows = [];
        Filter();
        status.Text = "";
        protectedEffects = [];
        HashSet<byte> blocked = [];
        await commands.ReadAsync(battle.ProcessId, reader =>
            {
                var loaded = reader.LoadLiveRecords(battle, module.Category);
                if (module.Category is Category.Trait or Category.RegisteredTrait)
                    blocked = PersonalityEffectReferences.ProtectedLiveSlots(reader.ExecutablePath);
                return loaded;
            },
            () => active && activeModule == module, loaded =>
            {
                LiveRules.RequireCategory(module.Category, loaded.Select(row => row.Category));
                protectedEffects = blocked;
                rows = loaded;
                Filter();
                status.Text = rows.Any(row => row.Fields.Any(field => field.Editable))
                    ? $"已读取 {rows.Length} 条{module.Name}记录。修改后可应用到当前战局。"
                    : $"已读取 {rows.Length} 条{module.Name}记录。当前表供查看。";
            });
    }

    private readonly LiveListViewModel<NativeGameReader.LiveRecordRow> _query = new(row => row.Id);

    private void Filter(int? selected = null)
    {
        selected ??= (records.SelectedItem as NativeGameReader.LiveRecordRow)?.Id;
        _query.Records(rows, search.Text, selected, row => row.Label);
        binding = true;
        try
        {
            records.ItemsSource = _query.Rows;
            records.SelectedItem = _query.Selected;
        }
        finally { binding = false; }
    }

    private void Render()
    {
        inputs.Clear();
        fields.Children.Clear();
        save.IsEnabled = false;
        openOfficer.Visibility = Visibility.Collapsed;
        if (records.SelectedItem is not NativeGameReader.LiveRecordRow row) return;
        if (row.Category == Category.RegisteredOfficer) openOfficer.Visibility = Visibility.Visible;
        fields.Children.Add(new TextBlock { Text = row.Label, Foreground = accent, FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 8) });
        AddHighlights(row);
        foreach (var group in row.Fields.GroupBy(field => Section(row.Category, field.Name)))
        {
            fields.Children.Add(new Border { Background = banner.Background, CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 10, 0, 3),
                Child = new TextBlock { Text = group.Key, Foreground = accent, FontWeight = FontWeights.Bold } });
            var sectionFields = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            fields.Children.Add(sectionFields);
            foreach (var field in group)
                AddRecordField(sectionFields, field);
        }
    }

    private void AddHighlights(NativeGameReader.LiveRecordRow row)
    {
        var keyFields = row.Fields.Where(field => field.Name is "兵力" or "耐久" or "势力" or "士气" or "人口" or "持有人" or "君主").Take(4).ToArray();
        if (keyFields.Length > 0)
        {
            var highlights = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            foreach (var field in keyFields)
                highlights.Children.Add(new Border { Background = banner.Background, CornerRadius = new CornerRadius(6),
                    Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(8, 4, 8, 4),
                    Child = new TextBlock { Foreground = accent, Text = $"{field.Name}  {field.Caption}", FontWeight = FontWeights.SemiBold } });
            fields.Children.Add(highlights);
        }
    }

    private void AddRecordField(System.Windows.Controls.Panel sectionFields, NativeGameReader.LiveRecordField field)
    {
        var cell = new StackPanel { Margin = new Thickness(4, 3, 8, 5) };
        sectionFields.Children.Add(cell);
        cell.Children.Add(new TextBlock { Text = field.Name, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 1, 0, 3), Opacity = 0.83 });
        if (field.Editable && field.Choices is { } choices)
        {
            // 仅凭磁盘设置无法确认正在运行的会话已重启并加载了同一份绑定。
            if (field.Name is "效果 1" or "效果 2")
            {
                choices = choices.Where(c => c.Id > 255 ||
                    !ProtectedEffect((byte)c.Id)).ToArray();
                cell.ToolTip = "当前会话的扩展效果未确认，仅保留已有原值。";
            }
            var current = choices.FirstOrDefault(choice => choice.Id.ToString() == field.Value);
            var picker = new ComboBox { DisplayMemberPath = nameof(NativeGameReader.LiveRecordOption.Label),
                IsTextSearchEnabled = true, MaxDropDownHeight = 330 };
            if (current is null && uint.TryParse(field.Value, out uint id))
            {
                current = new(id, "当前原值");
                picker.ItemsSource = new[] { current }.Concat(choices).ToArray();
            }
            else picker.ItemsSource = choices;
            picker.SelectedItem = current;
            System.Windows.Automation.AutomationProperties.SetName(picker, field.Name);
            cell.Children.Add(picker);
            inputs.Add(field.Name, () => picker.SelectedItem is NativeGameReader.LiveRecordOption selected
                ? selected.Id.ToString() : field.Value);
            save.IsEnabled = true;
        }
        else if (field.Editable)
        {
            string hint = field.Text ? $"最多 {field.Max} 字" : field.SignedWord
                ? $"范围 {short.MinValue}–{short.MaxValue}" : $"范围 {field.Min}–{field.Max}";
            var input = new TextBox { Text = field.Value, ToolTip = hint };
            System.Windows.Automation.AutomationProperties.SetName(input, field.Name);
            cell.Children.Add(input);
            inputs.Add(field.Name, () => input.Text);
            save.IsEnabled = true;
        }
        else cell.Children.Add(new TextBlock { Text = field.Caption, TextWrapping = TextWrapping.Wrap, ToolTip = field.ReadOnlyReason });
    }

    private static string Section(Category category, string name) => name switch
    {
        "资金" or "军粮" or "人口" or "治安" => "资源与民政",
        "驻军" or "兵力" or "伤兵" or "士气" or "耐久" or "最大耐久" => "兵力与城防",
        "所属势力" or "势力" or "太守" or "守将" or "军团" or "附属城市" or "所在城市" or "持有人" or "所在区域" => "归属与位置",
        "陆上阵型" or "水上阵型" or "战法" => "阵型与战法",
        "混乱" or "止步" or "动摇" or "挑衅" => "异常状态",
        "爵位" or "国号" or "势力色" or "君主" or "军师" => "势力资料",
        _ => CategorySection(category, name)
    };

    private static string CategorySection(Category category, string name) => category switch
    {
        Category.Diplomacy when name.Contains("心证") => "双向心证",
        Category.Diplomacy when name.Contains("期限") => "同盟",
        Category.Corps when name.StartsWith("允许", StringComparison.Ordinal) => "委任权限",
        Category.Corps when name.EndsWith("用途", StringComparison.Ordinal) => "资源分配",
        _ => AdditionalSection(category, name)
    };

    private static string AdditionalSection(Category category, string name) => category switch
    {
        _ when name.StartsWith("lp", StringComparison.Ordinal) => "扩展字段",
        Category.TacticBook => "势力库存",
        Category.ForeignTrade => "贸易进度",
        _ when name.StartsWith("战法 ", StringComparison.Ordinal) => "阵型与战法",
        _ when name.Contains("效果") || name.Contains("条件") => "触发与效果",
        _ => "基本资料"
    };

    private static RecordTarget<Category> Target(NativeGameReader.LiveRecordRow row) =>
        new(row.Id, row.Category, row.Identity);

    private bool Owns(NativeGameReader.LiveRecordRow row) =>
        LiveRules.CanEditRecord(active, activeModule.Category, Target(row), ReferenceEquals(records.SelectedItem, row),
            rows.Any(item => ReferenceEquals(item, row)));

    private bool ProtectedEffect(byte id) =>
        protectedEffects.Contains(id) || PersonalityEffectDefinitions.FindDefault(id) != null;

    private bool UnconfirmedEffectChanged(NativeGameReader.LiveRecordRow row, Dictionary<string, string> values)
    {
        foreach (var field in row.Fields.Where(f => f.Name is "效果 1" or "效果 2"))
        {
            if (!values.TryGetValue(field.Name, out string? selected)) continue;
            bool Extension(string value) => byte.TryParse(value, out var id)
                && ProtectedEffect(id);
            if (field.Value != selected && Extension(selected)) return true;
            if (!Extension(field.Value) || field.Value != selected) continue;
            string number = field.Name + " 数值";
            if (values.TryGetValue(number, out var input) && row.Fields.Any(f => f.Name == number && f.Value != input))
                return true;
        }
        return false;
    }

    private async Task Save()
    {
        if (records.SelectedItem is not NativeGameReader.LiveRecordRow row ||
            !LiveRules.CanSaveRecord(Owns(row), inputs.Count)) return;
        var expected = row with
        {
            Fields = row.Fields.Select(field => field with { Choices = field.Choices?.ToArray() }).ToArray()
        };
        var values = inputs.ToDictionary(pair => pair.Key, pair => pair.Value());
        if (UnconfirmedEffectChanged(expected, values))
        {
            status.Text = "无法确认当前会话的扩展效果，请保留对应的原值和数值。";
            return;
        }
        var form = new RecordForm(expected.Fields.Select(field => new RecordInput(field.Name, field.Value,
            field.Editable, field.Text, field.SignedWord, field.Min, field.Max, field.Choices?.Select(choice => choice.Id))),
            values);
        if (form.Error is { } message)
        {
            status.Text = message;
            return;
        }
        await commands.WriteVerifiedAsync(battle.ProcessId, reader => reader.SaveLiveRecord(battle, expected, form.Values),
            () => Owns(row),
            Target(expected), Target,
            updated =>
            {
                rows = rows.Select(item => ReferenceEquals(item, row) ? updated : item).ToArray();
                Filter(updated.Id);
                status.Text = $"已写入并回读 {updated.Label}，回游戏保存可保留修改。";
            });
    }
}
