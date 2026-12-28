using System.Windows;
using LiKanhaiTools.Native.Game;
using ListView = System.Windows.Controls.ListView;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools;

internal sealed partial class EntertainmentPage
{
    private const string RandomTip = MapTip + "\n按所选项目随机本局武将，含未登场和未发现，跳过死亡及异族。\n先核对人数和设置，确认后才会写入。";
    private readonly StackPanel _randomControls = new();
    private readonly TextBlock _feedback = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private bool _randomizing;

    private static TextBlock Caption(string text) => new()
    {
        Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 5, 0)
    };

    private static CheckBox Choice(string title, string tip, bool selected = true) =>
        Hint(new CheckBox
        {
            Content = title, IsChecked = selected, VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = 24, FontSize = 13, Margin = new Thickness(0, 0, 8, 0)
        }, tip);

    private sealed class RandomRangeFields
    {
        private readonly TextBox _min, _max, _delta, _lower, _upper;
        private readonly StackPanel _range = new() { Orientation = Orientation.Horizontal };
        private readonly StackPanel _variation = new() { Orientation = Orientation.Horizontal };
        internal WrapPanel Panel { get; } = new();
        internal bool SupportsVariation { get; }

        internal RandomRangeFields(string title, string tip, int min, int max,
            (int Radius, int Lower, int Upper)? variation)
        {
            TextBox Entry(string label, int value)
            {
                var box = new TextBox { Width = 65, Text = value.ToString(), FontSize = 13, MaxLength = 3 };
                AutomationProperties.SetName(box, title + label);
                return Hint(box, label + "，请输入整数。\n" + tip);
            }
            _min = Entry("下限", min);
            _max = Entry("上限", max);
            _delta = Entry("浮动幅度", variation?.Radius ?? 0);
            _lower = Entry("浮动下限", variation?.Lower ?? min);
            _upper = Entry("浮动上限", variation?.Upper ?? max);
            SupportsVariation = variation.HasValue;
            if (SupportsVariation)
            {
                _variation.Children.Add(Caption("±"));
                _variation.Children.Add(_delta);
                _variation.Children.Add(Caption("下限"));
                _variation.Children.Add(_lower);
                _variation.Children.Add(Caption("上限"));
                _variation.Children.Add(_upper);
                Panel.Children.Add(_variation);
            }
            _range.Children.Add(Caption("下限"));
            _range.Children.Add(_min);
            _range.Children.Add(Caption("上限"));
            _range.Children.Add(_max);
            Panel.Children.Add(_range);
        }

        internal void Update(bool relative, bool showRange)
        {
            _variation.Visibility = relative ? Visibility.Visible : Visibility.Collapsed;
            _range.Visibility = showRange ? Visibility.Visible : Visibility.Collapsed;
            Panel.Visibility = relative || showRange ? Visibility.Visible : Visibility.Collapsed;
        }

        internal string Describe(bool relative) => relative
            ? $"±{_delta.Text} · {_lower.Text}–{_upper.Text}" : $"{_min.Text} – {_max.Text}";

        internal RandomRange ReadRange(bool relative)
        {
            int Read(TextBox box) => int.TryParse(box.Text, out int n) ? n :
                throw new InvalidDataException($"{AutomationProperties.GetName(box)}须填写整数。");
            return relative ? new(0, Read(_delta), true, Read(_lower), Read(_upper)) : new(Read(_min), Read(_max));
        }

        internal void Fill(RandomRange? range)
        {
            if (range == null) return;
            if (range.Relative)
            {
                _delta.Text = range.Max.ToString();
                if (range.Lower is int lower) _lower.Text = lower.ToString();
                if (range.Upper is int upper) _upper.Text = upper.ToString();
            }
            else
            {
                _min.Text = range.Min.ToString();
                _max.Text = range.Max.ToString();
            }
        }
    }

    private sealed class RandomOption
    {
        internal CheckBox Check { get; }
        internal bool Selected => Check.IsChecked == true;
        internal Border Tile { get; }
        internal WrapPanel Details { get; } = new() { Margin = new Thickness(8, 5, 8, 5) };
        internal Button Advanced { get; }
        private readonly TextBlock _summary = new()
        {
            FontSize = 12, Opacity = .75, Margin = new Thickness(26, 0, 0, 0), TextWrapping = TextWrapping.Wrap
        };
        private readonly ComboBox _mode = new() { MinWidth = 110, FontSize = 13, Margin = new Thickness(4, 0, 8, 0) };
        private readonly RandomRangeFields? _fields;
        private readonly string[] _modes;
        internal int Mode => _mode.SelectedIndex;
        internal string Description => $"{Check.Content}　{_summary.Text}";
        internal Func<string>? Summary { get; set; }
        internal Action? UpdateDetails { get; set; }
        private bool Relative => Mode == 0 && _fields?.SupportsVariation == true;
        internal Func<bool>? ShowLevel { get; set; }
        private bool ShowRange => ShowLevel?.Invoke() ?? Mode == _modes.Length - 1;

        internal RandomOption(string title, string tip, string[] modes, int min = 0, int max = 0,
            (int Radius, int Lower, int Upper)? variation = null, bool showOwnFields = true)
        {
            _modes = modes;
            Check = Choice(title, tip);
            Check.FontWeight = FontWeights.SemiBold;
            Advanced = Hint(new Button
            {
                Content = "高级", FontSize = 12, MinHeight = 25, Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center
            }, tip + "\n点击展开或收起高级选项。");
            AutomationProperties.SetName(Advanced, title + "高级选项");
            var stack = new StackPanel();
            stack.Children.Add(Check);
            stack.Children.Add(_summary);
            var tile = new DockPanel();
            DockPanel.SetDock(Advanced, Dock.Right);
            tile.Children.Add(Advanced);
            tile.Children.Add(stack);
            Tile = Hint(new Border { Child = tile, Padding = new Thickness(11, 6, 11, 7) }, tip);
            Tile.SetResourceReference(StyleProperty, "FeatureCard");
            Details.Children.Add(new TextBlock
            {
                Text = title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            });
            if (modes.Length > 0)
            {
                _mode.ItemsSource = modes;
                _mode.SelectedIndex = 0;
                AutomationProperties.SetName(_mode, title + "随机方式");
                Details.Children.Add(Hint(_mode, tip));
            }
            if (showOwnFields)
            {
                _fields = new(title, tip, min, max, variation);
                Details.Children.Add(_fields.Panel);
            }
            _mode.SelectionChanged += (_, _) => Update();
            Check.Checked += (_, _) => Update();
            Check.Unchecked += (_, _) => Update();
            Details.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => Update()));
            Details.AddHandler(CheckBox.CheckedEvent, new RoutedEventHandler((_, _) => Update()));
            Details.AddHandler(CheckBox.UncheckedEvent, new RoutedEventHandler((_, _) => Update()));
            Update();
        }

        internal void Update()
        {
            _fields?.Update(Relative, ShowRange);
            UpdateDetails?.Invoke();
            _summary.Text = !Selected ? "不更改" : Summary?.Invoke() ?? RangeDescription;
        }

        internal string RangeDescription => _fields != null && (Relative || ShowRange)
            ? _fields.Describe(Relative) : _modes[Mode];

        internal RandomRange? Range() =>
            Selected && (Relative || ShowRange) ? _fields?.ReadRange(Relative) : null;

        internal void Fill(bool selected, int mode, RandomRange? range)
        {
            if (_modes.Length > 0) _mode.SelectedIndex = mode;
            _fields?.Fill(range);
            Check.IsChecked = selected;
            Update();
        }
    }

    private readonly CheckBox _historical = Choice("历史武将", "编号 1–1000，包含未登场和未发现武将。");
    private readonly CheckBox _custom = Choice("自建武将", "编号 3001–3150，仅包含当前战局中的自建武将。");
    private readonly HashSet<ushort> _excludedIds = [];
    private readonly TextBox _excludeSearch = new() { Width = 172, Margin = new Thickness(5, 0, 12, 0) };
    private readonly TextBlock _scopeCount = Caption("");
    private readonly TextBlock _matches = Caption("");
    private readonly StackPanel _picker = new() { Visibility = Visibility.Collapsed };
    private sealed record ExclusionRow(ushort Id, string Name, string State, string City)
    {
        public string Category => OfficerRandomRules.Custom(Id) ? "自建" : "历史";
    }

    private readonly ListView _excludeList = new()
    {
        SelectionMode = System.Windows.Controls.SelectionMode.Multiple, MaxHeight = 270,
        HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
        Margin = new Thickness(0, 6, 0, 0), FontSize = 13
    };
    private NativeGameReader.LiveOfficerCatalog? _roster;
    private NativeGameReader.LiveOfficerRow[] _rows = [];
    private bool _updating, _paintValue;
    private int _paintIndex = -1;

    private OfficerRandomOptions Scope() => new()
    {
        IncludeHistorical = _historical.IsChecked == true, IncludeCustom = _custom.IsChecked == true,
        ExcludedIds = _excludedIds.Order().ToArray()
    };

    private void UpdateScopeCount()
    {
        var scope = Scope();
        int total = _rows.Count(r => OfficerRandomRules.InCategory(r.Id, scope));
        int excluded = _excludedIds.Count(id => OfficerRandomRules.InCategory(id, scope));
        _scopeCount.Text = _roster == null ? "" : $"参与 {total - excluded} 人  ·  排除 {excluded} 人";
        _matches.Text = $"匹配 {_excludeList.Items.Count} 人";
    }

    private void EndPaint()
    {
        _paintIndex = -1;
        if (_excludeList.IsMouseCaptured) _excludeList.ReleaseMouseCapture();
    }

    private void FilterRoster()
    {
        EndPaint();
        var scope = Scope();
        string query = _excludeSearch.Text.Trim();
        _updating = true;
        try
        {
            // WPF retains equal records across ItemsSource replacement. Restore only the ID snapshot.
            _excludeList.UnselectAll();
            _excludeList.ItemsSource = _rows.Where(r => OfficerRandomRules.InCategory(r.Id, scope) &&
                (r.Id.ToString("D4").Contains(query) || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .Select(r => new ExclusionRow(r.Id, r.Name, r.State, r.City)).ToArray();
            foreach (ExclusionRow row in _excludeList.Items)
                if (_excludedIds.Contains(row.Id)) _excludeList.SelectedItems.Add(row);
        }
        finally { _updating = false; }
        UpdateScopeCount();
    }

    private void BindRandomRoster(NativeGameReader.LiveOfficerCatalog catalog)
    {
        var rows = NativeGameReader.RandomRoster(catalog);
        if (_roster != null && (_roster.Battle != catalog.Battle || !_rows.SequenceEqual(rows)))
        {
            _excludedIds.Clear();
            _excludeSearch.Clear();
            _feedback.Text = "战局或名单已变化，已清空排除，请重新选择。";
        }
        _roster = catalog;
        _rows = rows;
        FilterRoster();
        _picker.Visibility = Visibility.Visible;
    }

    private void PaintExclusions(int from, int to, bool exclude)
    {
        if (Math.Min(from, to) < 0 || Math.Max(from, to) >= _excludeList.Items.Count) return;
        _updating = true;
        try
        {
            for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++)
            {
                var row = (ExclusionRow)_excludeList.Items[i];
                if (exclude && _excludedIds.Add(row.Id)) _excludeList.SelectedItems.Add(row);
                if (!exclude && _excludedIds.Remove(row.Id)) _excludeList.SelectedItems.Remove(row);
            }
        }
        finally { _updating = false; }
        UpdateScopeCount();
    }

    private void ConfigureExclusions()
    {
        var list = _excludeList;
        AutomationProperties.SetName(list, "排除武将名单");
        var columns = new System.Windows.Controls.GridView { AllowsColumnReorder = false };
        var marker = new FrameworkElementFactory(typeof(CheckBox));
        marker.SetValue(IsHitTestVisibleProperty, false);
        marker.SetValue(FocusableProperty, false);
        marker.SetBinding(CheckBox.IsCheckedProperty, new System.Windows.Data.Binding("IsSelected")
        {
            Mode = System.Windows.Data.BindingMode.OneWay,
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,
                typeof(ListBoxItem), 1)
        });
        columns.Columns.Add(new GridViewColumn
        {
            Header = "排除", Width = 62, CellTemplate = new DataTemplate { VisualTree = marker }
        });
        void Column(string title, string property, int width, string? format = null) =>
            columns.Columns.Add(new GridViewColumn
            {
                Header = new GridViewColumnHeader
                {
                    Content = title, FontWeight = FontWeights.SemiBold,
                    HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
                    Padding = new Thickness(6, 3, 0, 3)
                },
                Width = width,
                DisplayMemberBinding = new System.Windows.Data.Binding(property) { StringFormat = format }
            });
        Column("编号", "Id", 75, "{0:D4}");
        Column("姓名", "Name", 145);
        Column("类别", "Category", 80);
        Column("状态", "State", 90);
        Column("所在位置", "City", 115);
        list.SetResourceReference(ForegroundProperty, "Ink");
        list.View = columns;
        var proportions = columns.Columns.Skip(1).Select(column => column.Width).ToArray();
        list.SizeChanged += (_, e) =>
        {
            double unit = Math.Max(1, (e.NewSize.Width - 62 - 24) / proportions.Sum());
            for (int i = 1; i < columns.Columns.Count; i++)
                columns.Columns[i].Width = Math.Floor(unit * proportions[i - 1]);
        };
        list.SelectionChanged += (_, e) =>
        {
            if (_updating) return;
            foreach (ExclusionRow row in e.AddedItems) _excludedIds.Add(row.Id);
            foreach (ExclusionRow row in e.RemovedItems) _excludedIds.Remove(row.Id);
            UpdateScopeCount();
        };
        int Hit(System.Windows.Point point)
        {
            if (list.InputHitTest(point) is not DependencyObject source ||
                ItemsControl.ContainerFromElement(list, source) is not ListBoxItem item) return -1;
            return list.ItemContainerGenerator.IndexFromContainer(item);
        }
        list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            int index = Hit(e.GetPosition(list));
            if (index < 0 || !list.CaptureMouse()) return;
            e.Handled = true;
            _paintIndex = index;
            _paintValue = !_excludedIds.Contains(((ExclusionRow)list.Items[index]).Id);
            PaintExclusions(index, index, _paintValue);
        };
        void Extend(System.Windows.Point point)
        {
            int next = Hit(point);
            if (next < 0 || next == _paintIndex) return;
            PaintExclusions(_paintIndex, next, _paintValue);
            _paintIndex = next;
        }
        list.PreviewMouseMove += (_, e) =>
        {
            if (_paintIndex < 0) return;
            if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) { EndPaint(); return; }
            Extend(e.GetPosition(list));
            e.Handled = true;
        };
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (_paintIndex < 0) return;
            Extend(e.GetPosition(list));
            EndPaint();
            e.Handled = true;
        };
        list.LostMouseCapture += (_, _) => _paintIndex = -1;
    }

    private Border CreateScope()
    {
        var body = new StackPanel();
        var bar = new WrapPanel();
        var heading = Caption("参与范围");
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(0, 0, 18, 0);
        bar.Children.Add(heading);
        foreach (var box in new[] { _historical, _custom })
        {
            bar.Children.Add(box);
            box.Checked += (_, _) => FilterRoster();
            box.Unchecked += (_, _) => FilterRoster();
        }
        var open = Hint(new Button { Content = "排除武将", FontSize = 13 }, "读取本局有效名单。再次点击可收起，已选项保留。");
        var reload = new Button { Content = "重新读取", FontSize = 13 };
        var clear = new Button { Content = "清空排除", FontSize = 13, Margin = new Thickness(6, 0, 6, 0) };
        async Task Load()
        {
            _randomizing = true;
            try { await commands.ReadScopeAsync(configuredGameExe, game => game.LoadLiveOfficers(), BindRandomRoster); }
            finally { _randomizing = false; }
        }
        open.Click += async (_, _) =>
        {
            if (_picker.IsVisible) _picker.Visibility = Visibility.Collapsed;
            else await Load();
        };
        reload.Click += async (_, _) => await Load();
        clear.Click += (_, _) => { _excludedIds.Clear(); FilterRoster(); };
        bar.Children.Add(open);
        bar.Children.Add(_scopeCount);
        body.Children.Add(bar);
        body.Children.Add(_picker);
        var filters = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
        filters.Children.Add(Caption("编号或姓名"));
        AutomationProperties.SetName(_excludeSearch, "按编号或姓名搜索排除名单");
        _excludeSearch.TextChanged += (_, _) => FilterRoster();
        filters.Children.Add(_excludeSearch);
        filters.Children.Add(reload);
        filters.Children.Add(clear);
        filters.Children.Add(_matches);
        filters.Children.Add(Caption("按住左键上下滑选或取消"));
        _picker.Children.Add(filters);
        ConfigureExclusions();
        _picker.Children.Add(Hint(_excludeList, "勾选即排除。按住鼠标左键上下划过可连续选择或取消。搜索只筛选显示，清空排除会清除所有类别。"));
        var card = new Border { Child = body, Padding = new Thickness(12, 8, 12, 8) };
        card.SetResourceReference(StyleProperty, "FeatureCard");
        return card;
    }

    private sealed record RandomControls(Func<(OfficerRandomOptions Options, string Summary)> Read, Action<OfficerRandomOptions> Fill);

    private static RandomControls CreateSharedRandomControls(Panel host, Func<OfficerRandomOptions> scope, bool allowEmpty)
    {
        const string abilityTip = "勾选要随机的能力，每项单独设置范围，结果为 0–120 的整数。\n"
            + "原值浮动区间与所设范围不重合时取最近边界。";
        string[] abilityModes = ["原值浮动", "全随机"];
        var ability = new RandomOption("能力", abilityTip, abilityModes, showOwnFields: false);
        var abilityRows = new StackPanel();
        var abilityControls = new OfficerAbilityRanges().Entries().Select(entry =>
        {
            var check = Choice(entry.Name, abilityTip);
            AutomationProperties.SetName(check, entry.Name);
            var fields = new RandomRangeFields(entry.Name, abilityTip, 1, 100, (10, 0, 120));
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(check);
            row.Children.Add(fields.Panel);
            abilityRows.Children.Add(row);
            return (Check: check, Fields: fields);
        }).ToArray();
        ability.Details.Orientation = Orientation.Vertical;
        ability.Details.Children.Add(abilityRows);
        ability.UpdateDetails = () =>
        {
            foreach (var (check, fields) in abilityControls)
            {
                fields.Update(ability.Mode == 0, ability.Mode == 1);
                fields.Panel.IsEnabled = ability.Selected && check.IsChecked == true;
            }
        };
        ability.Summary = () =>
        {
            string names = string.Join(" · ", abilityControls
                .Where(item => item.Check.IsChecked == true).Select(item => item.Check.Content));
            return names.Length == 0 ? "不更改" : names;
        };
        RandomRange? AbilityRange(int index) => ability.Selected && abilityControls[index].Check.IsChecked == true
            ? abilityControls[index].Fields.ReadRange(ability.Mode == 0) : null;
        string AbilityConfirmation() => $"能力　{abilityModes[ability.Mode]}\n" + string.Join("\n", abilityControls
            .Where(item => item.Check.IsChecked == true)
            .Select(item => $"　{item.Check.Content}　{item.Fields.Describe(ability.Mode == 0)}"));
        var policy = new RandomOption("政策与主义", "分别选择要随机的项目。政策从本局有效名单中抽取，主义有 6 种，施政等级为 1–6。", [], 1, 6);
        var traits = new RandomOption("个性", "保持颜色时保留原有自建和未分类个性，按原数量重抽金、蓝、红个性。\n保持数量或自定 0–5 项时，混合抽取本局有效个性，包括自建。\n每人抽取的个性不重复，按金、自建、蓝、红排列，未分类和空位放在最后。", ["保持颜色", "保持数量", "自定数量"], 1, 5);
        var tactics = new RandomOption("战法", "从当前战局的有效战法中抽取，排除空战法，不重复。保留原数量或自定 0–10 项。", ["保持数量", "自定数量"], 1, 5);
        var formations = new RandomOption("阵型", "可保留原有阵型数量，或自定 1–10 项。不重复抽取。", ["保持数量", "自定数量"], 1, 5);
        var heart = new RandomOption("内心", "九项倾向各自按 1–5 整数档随机。原值可浮动 0–4 档，并设置结果上下限。\n浮动范围与所设范围不相交时取最近的边界。物资偏好单独选择。", ["原值浮动", "全随机"], 1, 5, (1, 1, 5));
        var drawPolicy = Choice("政策", "从本局有效政策中抽取。");
        var doctrine = Choice("主义", "在六种主义中随机选择。");
        var level = Choice("施政等级", "在 1–6 级内随机，可将上下限设为同一级。", false);
        policy.Details.Children.Insert(1, drawPolicy);
        policy.Details.Children.Insert(2, doctrine);
        policy.Details.Children.Insert(3, level);
        policy.Summary = () => string.Join(" · ", new[] { drawPolicy, doctrine, level }
            .Where(c => c.IsChecked == true).Select(c => c == level ? policy.RangeDescription + " 级" : c.Content));
        policy.ShowLevel = () => level.IsChecked == true;
        var supplies = Choice("物资偏好", "随机侧重资金、军粮或士兵之一，另两项恢复中立。");
        var heartGrades = Choice("九项倾向", "单独选择是否重抽九项内心倾向。", true);
        if (allowEmpty) heart.Details.Children.Add(heartGrades);
        heart.Details.Children.Add(supplies);
        heart.Summary = () => heart.RangeDescription + " 档" + (supplies.IsChecked == true ? " · 物资" : "");
        RandomOption[] options = [ability, policy, traits, tactics, formations, heart];
        var grid = new UniformGrid { Columns = 3 };
        grid.SizeChanged += (_, e) => grid.Columns = e.NewSize.Width >= 780 ? 3 : e.NewSize.Width >= 510 ? 2 : 1;
        var detail = new Border { Visibility = Visibility.Collapsed };
        detail.SetResourceReference(StyleProperty, "FeatureCard");
        foreach (var option in options)
        {
            option.Update();
            grid.Children.Add(option.Tile);
            option.Advanced.Click += (_, _) =>
            {
                bool opening = detail.Child != option.Details;
                foreach (var item in options)
                {
                    bool active = opening && item == option;
                    item.Tile.Tag = active;
                    item.Advanced.SetResourceReference(ForegroundProperty, active ? "Orange" : "Ink");
                }
                detail.Child = opening ? option.Details : null;
                detail.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
            };
        }
        host.Children.Add(grid);
        host.Children.Add(detail);
        return new(Read, Fill);

        (OfficerRandomOptions Options, string Summary) Read()
        {
            if (policy.Selected && drawPolicy.IsChecked != true && doctrine.IsChecked != true && level.IsChecked != true)
                throw new InvalidDataException("请在政策与主义的高级选项中至少选择一项。");
            var settings = scope() with
            {
                AbilityRanges = new(Leadership: AbilityRange(0), Strength: AbilityRange(1),
                    Intelligence: AbilityRange(2), Politics: AbilityRange(3), Charisma: AbilityRange(4)),
                Policy = policy.Selected && drawPolicy.IsChecked == true,
                Doctrine = policy.Selected && doctrine.IsChecked == true,
                PolicyLevel = level.IsChecked == true ? policy.Range() : null,
                Traits = traits.Selected ? (TraitDraw)traits.Mode : null, TraitCount = traits.Range(),
                Tactics = tactics.Selected, TacticCount = tactics.Range(),
                Formations = formations.Selected, FormationCount = formations.Range(),
                Heart = !allowEmpty || heartGrades.IsChecked == true ? heart.Range() : null,
                Supplies = heart.Selected && supplies.IsChecked == true
            };
            settings.Validate(allowEmpty);
            bool hasAbilities = settings.GetAbilityRanges().Any(item => item.Range != null);
            string summary = string.Join("\n", options.Where(option => option.Selected && (option != ability || hasAbilities))
                .Select(option => option == ability ? AbilityConfirmation() : option.Description));
            return (settings, summary);
        }

        void Fill(OfficerRandomOptions settings)
        {
            var ranges = settings.GetAbilityRanges();
            for (int i = 0; i < ranges.Length; i++)
            {
                abilityControls[i].Check.IsChecked = ranges[i].Range != null;
                abilityControls[i].Fields.Fill(ranges[i].Range);
            }
            bool hasAbility = ranges.Any(entry => entry.Range != null);
            ability.Fill(hasAbility, ranges.Any(entry => entry.Range?.Relative == false) ? 1 : 0, null);
            drawPolicy.IsChecked = settings.Policy;
            doctrine.IsChecked = settings.Doctrine;
            level.IsChecked = settings.PolicyLevel != null;
            policy.Fill(settings.Policy || settings.Doctrine || settings.PolicyLevel != null, 0, settings.PolicyLevel);
            traits.Fill(settings.Traits != null, (int)(settings.Traits ?? TraitDraw.SameColor), settings.TraitCount);
            tactics.Fill(settings.Tactics, settings.TacticCount == null ? 0 : 1, settings.TacticCount);
            formations.Fill(settings.Formations, settings.FormationCount == null ? 0 : 1, settings.FormationCount);
            supplies.IsChecked = settings.Supplies;
            heartGrades.IsChecked = settings.Heart != null;
            heart.Fill(settings.Heart != null || settings.Supplies, settings.Heart?.Relative == false ? 1 : 0, settings.Heart);
        }
    }

    private StackPanel CreateRandomControls()
    {
        var fields = CreateSharedRandomControls(_randomControls, Scope, allowEmpty: false);
        _randomControls.Children.Add(CreateScope());
        var run = Hint(new Button { Content = "开始随机", FontSize = 13, Margin = new Thickness(3, 0, 12, 0) }, RandomTip);
        ThemeBrush.ApplyStyle(run, "KanhaiPrimaryButton");
        run.Padding = new Thickness(24, 5, 24, 5);
        var actions = new DockPanel { Margin = new Thickness(0, 9, 0, 3) };
        actions.Children.Add(run);
        actions.Children.Add(_feedback);
        _randomControls.Children.Add(actions);
        featureButtons.Add(run);
        run.Click += async (_, _) =>
        {
            if (commands.IsBusy) return;
            try
            {
                var (settings, summary) = fields.Read();
                await RandomizeAsync(settings, summary);
            }
            catch (InvalidDataException error) { _feedback.Text = error.Message; }
        };
        return _randomControls;
    }

    private async Task RandomizeAsync(OfficerRandomOptions settings, string summary)
    {
        _randomizing = true;
        try
        {
            var expected = _roster;
            await commands.RandomizeAsync(configuredGameExe, game => game.PrepareOfficerRandom(settings, expected), plan =>
            {
                if (plan.Changed == 0) { _feedback.Text = "本次随机没有产生改动。"; return false; }
                int custom = plan.People.Keys.Count(OfficerRandomRules.Custom);
                int excluded = settings.ExcludedIds.Count(id => OfficerRandomRules.InCategory(id, settings));
                string question = $"{plan.Battle.Year} 年战局，参与 {plan.People.Count} 人，将更新 {plan.Changed} 人。\n历史武将 {plan.People.Count - custom} 人，自建武将 {custom} 人，排除 {excluded} 人。\n\n{summary}\n\n确认写入当前战局？";
                return System.Windows.MessageBox.Show(Window.GetWindow(this), question, "人物全随机",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;
            }, (game, plan) => game.CommitOfficerRandom(plan),
                count => _feedback.Text = $"已更新 {count} 名武将。",
                plan => new SessionKey(plan.Battle.ProcessId, plan.Battle.ToString(), "人物全随机"));
        }
        finally { _randomizing = false; }
    }
}
