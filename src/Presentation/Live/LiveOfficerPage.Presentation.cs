using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Brushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using TextBox = System.Windows.Controls.TextBox;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using CheckBox = System.Windows.Controls.CheckBox;
using Choice = LiKanhaiTools.RosterPage.Choice;

namespace LiKanhaiTools;

internal sealed partial class LiveOfficerPage
{
    private enum TraitStyle { Unknown, Gold, Blue, Red, Custom }

    private static readonly Brush Ink = ColorBrush(0x30251E), Muted = ColorBrush(0x6A5C50),
        Line = ColorBrush(0xE6DDD3), Paper = ColorBrush(0xF7F4EF), Warm = ColorBrush(0xFFF2E2),
        Accent = ColorBrush(0xA84D23);

    private static Brush ColorBrush(int rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    private static TraitStyle StyleFromFixedType(byte type) => type switch
    {
        1 => TraitStyle.Blue, 2 => TraitStyle.Red, 3 => TraitStyle.Gold, _ => TraitStyle.Unknown
    };

    private static readonly IReadOnlyDictionary<TraitStyle, (string Label, Brush Fill, Brush Text)> TraitPalette =
        new Dictionary<TraitStyle, (string, Brush, Brush)>
        {
            [TraitStyle.Gold] = ("金色 · 固有", ColorBrush(0xFFF0C7), ColorBrush(0x735000)),
            [TraitStyle.Blue] = ("蓝色 · 正面", ColorBrush(0xE2EEFC), ColorBrush(0x184B80)),
            [TraitStyle.Red] = ("红色 · 负面", ColorBrush(0xFBE4E2), ColorBrush(0x922E2C)),
            [TraitStyle.Custom] = ("紫色 · 自建", ColorBrush(0xF0E5FA), ColorBrush(0x603488)),
            [TraitStyle.Unknown] = ("未分类", Paper, Muted)
        };

    private static Border Chip(string label, TraitStyle style)
    {
        var colors = TraitPalette[style];
        return new Border
        {
            Background = colors.Fill, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 5, 4),
            Child = new TextBlock { Text = label, Foreground = colors.Text, TextWrapping = TextWrapping.Wrap }
        };
    }

    private static WrapPanel TraitLegend()
    {
        var legend = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        foreach (var style in new[] { TraitStyle.Gold, TraitStyle.Blue, TraitStyle.Red, TraitStyle.Custom })
            legend.Children.Add(Chip(TraitPalette[style].Label, style));
        return legend;
    }

    private static TextBlock Heading(string title)
    {
        var block = new TextBlock
        {
            Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        };
        ThemeBrush.Bind(block, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        return block;
    }

    private static Border Card(UIElement child)
    {
        var border = new Border
        {
            Child = child, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9), Padding = new Thickness(12, 9, 12, 9)
        };
        ThemeBrush.Bind(border, Border.BackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(border, Border.BorderBrushProperty, "KanhaiBorderBrush");
        return border;
    }

    private static DataTemplate OfficerListTemplate()
    {
        var column = new FrameworkElementFactory(typeof(StackPanel));
        column.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 2, 2, 2));
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(NativeGameReader.LiveOfficerRow.Name)));
        column.AppendChild(name);
        var details = new FrameworkElementFactory(typeof(TextBlock));
        details.SetValue(TextBlock.FontSizeProperty, 11d);
        var metadata = new System.Windows.Data.MultiBinding { StringFormat = "{0:D4} · {1}" };
        metadata.Bindings.Add(new System.Windows.Data.Binding(nameof(NativeGameReader.LiveOfficerRow.Id)));
        metadata.Bindings.Add(new System.Windows.Data.Binding(nameof(NativeGameReader.LiveOfficerRow.State)));
        details.SetBinding(TextBlock.TextProperty, metadata);
        column.AppendChild(details);
        return new DataTemplate { VisualTree = column };
    }

    private static StackPanel AddSection(StackPanel parent, string title)
    {
        var content = new StackPanel();
        content.Children.Add(Heading(title));
        var card = Card(content);
        card.Margin = new Thickness(0, 0, 0, 10);
        parent.Children.Add(card);
        return content;
    }

    private void ShowPlacement(NativeGameReader.LiveOfficerRow selected, NativeGameReader.LiveOfficerSnapshot loaded)
    {
        if (LiveRules.CanPlace(selected.Status))
        {
            bool serving = LiveOptions.Serving(selected.Status);
            if (serving && NativeGameReader.LiveTransferUnavailable(loaded.Bytes, catalog!.Cities) is { } reason)
            {
                ShowPlacementHint(reason);
                return;
            }
            var forces = catalog!.Forces;
            var plan = LiveOptions.Forces(selected.Status, selected.ForceId, forces.Select(force => force.Id));
            var choices = plan.Ids.Select(id => new Choice(id,
                id == 0 ? "在野（无所属势力）" : forces.First(force => force.Id == id).Name)).ToArray();
            returnForce.ItemsSource = choices;
            returnForce.SelectedItem = choices.FirstOrDefault(force => force.Id == plan.Selected);
            placement.Content = serving ? "调动武将" : "安排登场／归属";
            FilterPlacementCities(selected.CityId);
            returnActions.Visibility = Visibility.Visible;
        }
        else ShowPlacementHint($"当前身份为「{selected.State}」，属性可编辑。调动适用于空闲的一般武将，登场安排适用于在野、未登场或死亡武将。");
    }

    private void ShowPlacementHint(string reason)
    {
        placementHint.Text = reason;
        placementHint.Visibility = Visibility.Visible;
    }

    private static Choice[] Choices(IReadOnlyList<(int Id, string Name)> items) =>
        items.Select(item => new Choice(item.Id, item.Name)).ToArray();

    private Choice[]? ChoicesFor(NativeGameReader.LiveField field)
    {
        var kind = LiveOptions.ChoiceKind(field.Name, field.Group, field.Min);
        return kind switch
        {
            LiveChoiceKind.Trait => personalityChoices,
            LiveChoiceKind.Tactic => tacticChoices,
            LiveChoiceKind.Policy => policyChoices,
            LiveChoiceKind.Officer => catalog!.Officers.Select(row => new Choice(row.Id, row.Name)).ToArray(),
            _ => StandardChoices(kind)
        };
    }

    private static Choice[]? StandardChoices(LiveChoiceKind kind) => kind switch
    {
        LiveChoiceKind.Doctrine => Choices(LiveOptions.Doctrines),
        LiveChoiceKind.Title => GateRosterDeriver.TitleNames.Select((name, id) => new Choice(id, name)).ToArray(),
        LiveChoiceKind.Gender => Choices(LiveOptions.Gender),
        LiveChoiceKind.Level => Choices(LiveOptions.PolicyLevels),
        LiveChoiceKind.Heart => Choices(LiveOptions.Hearts),
        _ => null
    };

    internal static string DescribeNumbers(string text, Choice[] choices)
    {
        var ids = LiveRules.OfficerTokens(text);
        return ids.Length == 0 ? "000 无" : string.Join("、", ids.Select(token =>
            int.TryParse(token, out int id)
                ? $"{id:D3} {choices.FirstOrDefault(choice => choice.Id == id)?.Name ?? (id == 0 ? "无" : "名称未识别")}"
                : $"{token}（请输入编号）"));
    }

    private void FilterPlacementCities(int? selected = null)
    {
        if (catalog is null || returnForce.SelectedItem is not Choice force)
        {
            returnCity.ItemsSource = null;
            UpdatePlacementAction();
            return;
        }
        selected ??= (returnCity.SelectedItem as CityOption)?.Id;
        var plan = LiveOptions.Cities(force.Id, selected, catalog.Cities.Select(city => (city.Id, city.ForceId)));
        var choices = catalog.Cities.Where(city => plan.Ids.Contains(city.Id))
            .Select(city => new CityOption(city.Id, city.Name)).ToArray();
        returnCity.ItemsSource = choices;
        returnCity.SelectedItem = choices.FirstOrDefault(city => city.Id == plan.Selected);
        UpdatePlacementAction();
    }

    private void UpdatePlacementAction() =>
        placement.IsEnabled = snapshot is not null && returnForce.SelectedItem is Choice && returnCity.SelectedItem is CityOption;

    private void SelectChoices(NativeGameReader.LiveField field, TextBox input, Choice[] choices)
    {
        var (current, unknown, includeZero) = LiveRules.OfficerChoices(
            input.Text, field.Min, field.Count, choices.Select(choice => choice.Id));
        var additional = unknown.Select(id => new Choice(id, "当前编号"));
        var dialog = new RosterRelationsPicker($"选择{field.Name}", [.. choices, .. additional], current, field.Count, "按名称或编号搜索", "项", includeZero,
            field.Name == "个性" ? id => TraitPalette[personalityStyles.GetValueOrDefault(id)].Text : null)
            { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true)
            input.Text = LiveRules.OfficerSelection(input.Text, field.Count, field.Min, dialog.SelectedIds);
    }

    private void AddFormations(StackPanel panel, byte[] data)
    {
        var options = new WrapPanel();
        var enabled = NativeGameReader.LiveFormations(data);
        foreach (var formation in QuhaiSharedEditor.SharedScenarioCodec.FormationDefinitions.Where(f => f.PhysicalIndex < LiveRules.FormationCount).OrderBy(f => f.PhysicalIndex))
        {
            int bit = formation.PhysicalIndex + 1;
            var control = new CheckBox { Content = $"{formation.Id:D3} {formation.Name}", ToolTip = $"权限位 {bit:D2}",
                IsChecked = enabled.Contains(bit), Margin = new Thickness(0, 4, 12, 4) };
            formations.Add(bit, control);
            options.Children.Add(control);
        }
        panel.Children.Add(options);
    }

    private static string FieldSection(NativeGameReader.LiveField field) => field.Group switch
    {
        "基本" => BasicFieldSection(field),
        "能力与配备" when field.Offset is >= 0x124 and <= 0x128 => "五维能力",
        "能力与配备" when field.Name is "个性" or "战法" => field.Name,
        "能力与配备" => "主义与施政",
        _ when field.Offset >= 0x1A2 => "内心倾向",
        _ when field.Count > 1 => "亲爱与厌恶",
        _ => "亲属与结义"
    };

    private static string BasicFieldSection(NativeGameReader.LiveField field)
    {
        if (field.Text || field.Name is "性别" or "头像编号") return "人物资料";
        return field.Name.EndsWith('年') ? "生平时间" : "官职与身份";
    }

    private TextBox CreateInput(NativeGameReader.LiveField field, byte[] bytes)
    {
        var input = new TextBox
        {
            Text = NativeGameReader.FormatLiveField(bytes, field), MinWidth = 52,
            ToolTip = field.Text ? $"最多 {field.Max} 字" : field.Count == 1 ? $"{field.Min}–{field.Max}" : $"最多 {field.Count} 个编号，用逗号分开"
        };
        System.Windows.Automation.AutomationProperties.SetName(input, field.Name);
        inputs.Add(field, input);
        return input;
    }

    private void AddField(StackPanel section, NativeGameReader.LiveField field, byte[] bytes)
    {
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 4) };
        var name = new TextBlock { Text = field.Name, Width = 74, Margin = new Thickness(0, 7, 0, 0) };
        ThemeBrush.Bind(name, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        if (field.Name == "个性") name.Text = "个性编号";
        row.Children.Add(name);
        var value = new StackPanel();
        var input = CreateInput(field, bytes);
        value.Children.Add(input);
        if (ChoicesFor(field) is { } choices)
        {
            if (choices.Length != 0)
            {
                var select = RosterPage.CreateButton("选择", () => SelectChoices(field, input, choices));
                select.VerticalAlignment = VerticalAlignment.Top;
                DockPanel.SetDock(select, Dock.Right);
                row.Children.Add(select);
            }
            if (field.Name == "个性")
                AddTraitChips(value, input, choices);
            else
            {
                var caption = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 0) };
                ThemeBrush.Bind(caption, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
                void RefreshCaption() => caption.Text = DescribeNumbers(input.Text, choices);
                input.TextChanged += (_, _) => RefreshCaption();
                RefreshCaption();
                value.Children.Add(caption);
            }
        }
        row.Children.Add(value);
        section.Children.Add(row);
    }

    private void AddTraitChips(StackPanel value, TextBox input, Choice[] choices)
    {
        var chips = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
        void RefreshTraits()
        {
            chips.Children.Clear();
            var tokens = LiveRules.OfficerTokens(input.Text);
            foreach (string token in tokens)
            {
                if (int.TryParse(token, out int id))
                {
                    string label = choices.FirstOrDefault(choice => choice.Id == id)?.Name ?? (id == 0 ? "无" : "名称未识别");
                    chips.Children.Add(Chip($"{id:D3} {label}", personalityStyles.GetValueOrDefault(id)));
                }
                else chips.Children.Add(Chip(token + "（请输入编号）", TraitStyle.Unknown));
            }
            if (chips.Children.Count == 0) chips.Children.Add(Chip("无个性", TraitStyle.Unknown));
        }
        input.TextChanged += (_, _) => RefreshTraits();
        RefreshTraits();
        value.Children.Add(chips);
    }

    private void AddAbilities(StackPanel section, NativeGameReader.LiveField[] fields, byte[] bytes)
    {
        var grid = new Grid { MaxWidth = 510 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(127) });
        var chart = new AbilityRadar(fields.Select(field => field.Name).ToArray());
        System.Windows.Automation.AutomationProperties.SetName(chart, "五维能力图，满值 255");
        grid.Children.Add(chart);
        var editor = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        var abilityInputs = fields.Select(field =>
        {
            var row = new DockPanel { Margin = new Thickness(4, 2, 0, 2) };
            var fieldLabel = new TextBlock { Text = field.Name, Width = 39, VerticalAlignment = VerticalAlignment.Center };
            ThemeBrush.Bind(fieldLabel, TextBlock.ForegroundProperty, "KanhaiTextBrush");
            row.Children.Add(fieldLabel);
            var input = CreateInput(field, bytes);
            row.Children.Add(input);
            editor.Children.Add(row);
            return input;
        }).ToArray();
        void RefreshChart() => chart.SetValues(abilityInputs.Select(input =>
            int.TryParse(input.Text, out int value) && value is >= 0 and <= 255 ? (int?)value : null).ToArray());
        foreach (var input in abilityInputs) input.TextChanged += (_, _) => RefreshChart();
        RefreshChart();
        section.Children.Add(grid);
    }

    private sealed class AbilityRadar(string[] labels) : FrameworkElement
    {
        private static readonly Brush Area = ColorBrush(0xEEC19E);
        private int?[] values = [];

        public void SetValues(int?[] updated)
        {
            values = updated;
            InvalidateVisual();
        }

        protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize) => new(0, 194);

        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            if (values.Length != labels.Length || ActualWidth < 104 || ActualHeight < 120) return;
            var center = new System.Windows.Point(ActualWidth / 2, ActualHeight / 2);
            double radius = Math.Min(63, Math.Min(center.X - 35, center.Y - 30));
            System.Windows.Point At(int index, double fraction)
            {
                double angle = Math.PI * (2.0 * index / labels.Length - 0.5);
                return new(center.X + Math.Cos(angle) * radius * fraction, center.Y + Math.Sin(angle) * radius * fraction);
            }
            void Polygon(Func<int, double> fraction, Brush? fill, System.Windows.Media.Pen pen)
            {
                var geometry = new StreamGeometry();
                using (var path = geometry.Open())
                {
                    path.BeginFigure(At(0, fraction(0)), fill is not null, true);
                    for (int i = 1; i < labels.Length; i++) path.LineTo(At(i, fraction(i)), true, false);
                }
                drawing.DrawGeometry(fill, pen, geometry);
            }
            var lineBrush = TryFindResource("KanhaiBorderBrush") as Brush ?? Line;
            var accentBrush = TryFindResource("KanhaiAccentBrush") as Brush ?? Accent;
            var fillBrush = TryFindResource("KanhaiAccentSoftBrush") as Brush ?? Area;
            var labelBrush = TryFindResource("KanhaiTextSecondaryBrush") as Brush ?? Muted;
            var gridPen = new System.Windows.Media.Pen(lineBrush, 1);
            foreach (double ring in new[] { 0.25, 0.5, 0.75, 1.0 }) Polygon(_ => ring, null, gridPen);
            for (int i = 0; i < labels.Length; i++) drawing.DrawLine(gridPen, center, At(i, 1));
            if (values.All(value => value.HasValue))
            {
                Polygon(index => values[index]!.Value / 255d, fillBrush, new System.Windows.Media.Pen(accentBrush, 1.5));
                for (int i = 0; i < values.Length; i++) drawing.DrawEllipse(accentBrush, null, At(i, values[i]!.Value / 255d), 2.5, 2.5);
            }
            for (int i = 0; i < labels.Length; i++)
            {
                var position = At(i, 1 + 19 / radius);
                var label = new FormattedText(labels[i], CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
                    new Typeface("Microsoft YaHei UI"), 12, labelBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                drawing.DrawText(label, new System.Windows.Point(position.X - label.Width / 2, position.Y - label.Height / 2));
            }
        }
    }
}
