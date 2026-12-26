using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MessageBox = System.Windows.MessageBox;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools;

internal static class PolicyWeightsWindow
{
    public static Dictionary<int, int>? Edit(Window owner, IReadOnlyDictionary<int, int> current, bool mufu = false)
    {
        var window = CreateWindow(owner);
        var root = CreateLayout();
        var sections = new StackPanel { Margin = new Thickness(0, 0, 6, 12) };
        var textBoxes = new Dictionary<int, TextBox>();
        var effects = SettingsGuard.WeightRows(mufu, VersionDllService.DefaultWeights);
        AddWeightGroups(sections, textBoxes, effects, current);
        var scroll = new ScrollViewer { Content = sections, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };
        var reset = new Button { Content = "恢复默认", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        var ok = new Button { Content = "确定", Padding = new Thickness(16, 5, 16, 5), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = "取消", Padding = new Thickness(16, 5, 16, 5), IsCancel = true };
        ThemeBrush.ApplyStyle(reset, "KanhaiSecondaryButton");
        ThemeBrush.ApplyStyle(ok, "KanhaiPrimaryButton");
        ThemeBrush.ApplyStyle(cancel, "KanhaiSecondaryButton");
        reset.Click += (_, _) =>
        {
            foreach (var effect in effects)
                textBoxes[effect.Id].Text = effect.Default.ToString(CultureInfo.InvariantCulture);
        };
        Dictionary<int, int>? result = null;
        ok.Click += (_, _) =>
        {
            var inputs = textBoxes.ToDictionary(item => item.Key, item => item.Value.Text);
            if (!SettingsGuard.TryWeights(current, inputs, out var parsed, out int invalidId))
            {
                var name = effects.First(effect => effect.Id == invalidId).Name;
                MessageBox.Show(window, $"E{invalidId} {name} 必须是 0–100 的整数。", "权重无效",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                textBoxes[invalidId].Focus();
                textBoxes[invalidId].SelectAll();
                return;
            }
            result = parsed;
            window.DialogResult = true;
        };
        buttons.Children.Add(reset);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);
        window.Content = root;
        return window.ShowDialog() == true ? result : null;
    }

    private static Window CreateWindow(Window owner)
    {
        var window = new Window
        {
            Title = "施政效果权重（0–100）",
            Owner = owner,
            Width = 920,
            Height = 820,
            MinWidth = 650,
            MinHeight = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.CanResize
        };
        ThemeBrush.ThemeWindow(window);
        return window;
    }

    private static Grid CreateLayout()
    {
        var root = new Grid { Margin = new Thickness(18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var title = new TextBlock
        {
            Text = "权重越高，AI 越看重该效果的新增收益；0 不等于禁用政策。舟车创制的额外 +1000 独立于此处普通权重。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        ThemeBrush.Bind(title, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        root.Children.Add(title);
        return root;
    }

    private static void AddWeightGroups(StackPanel sections, Dictionary<int, TextBox> textBoxes,
        (string Group, int Id, string Name, int Default)[] effects, IReadOnlyDictionary<int, int> current)
    {
        foreach (var group in effects.GroupBy(effect => effect.Group))
        {
            sections.Children.Add(new TextBlock
            {
                Text = group.Key, FontSize = 15, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(4, 8, 0, 4)
            });
            var grid = new Grid();
            for (var columnIndex = 0; columnIndex < 5; columnIndex++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            var entries = group.ToArray();
            for (var i = 0; i < entries.Length; i++)
            {
                var effect = entries[i];
                var row = i / 5;
                var column = i % 5;
                if (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var panel = new StackPanel { Margin = new Thickness(4) };
                var effectLabel = new TextBlock
                {
                    Text = $"E{effect.Id} {effect.Name}",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13,
                };
                ThemeBrush.Bind(effectLabel, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
                panel.Children.Add(effectLabel);
                var box = new TextBox
                {
                    Text = current.TryGetValue(effect.Id, out var value) ? value.ToString(CultureInfo.InvariantCulture) : "0",
                    Margin = new Thickness(0, 3, 0, 0),
                    Padding = new Thickness(6, 3, 6, 3)
                };
                textBoxes[effect.Id] = box;
                panel.Children.Add(box);
                Grid.SetRow(panel, row);
                Grid.SetColumn(panel, column);
                grid.Children.Add(panel);
            }
            sections.Children.Add(grid);
        }
    }
}
