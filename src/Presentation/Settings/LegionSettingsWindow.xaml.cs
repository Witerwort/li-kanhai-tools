using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools;

internal partial class LegionSettingsWindow : Window
{
    private readonly TextBox[] _numbers;
    internal LegionOptions? Result { get; private set; }

    internal LegionSettingsWindow(LegionOptions options)
    {
        InitializeComponent();
        _numbers = new TextBox[LegionOptions.Fields.Length];
        for (int i = 0; i < _numbers.Length; i++)
        {
            var field = LegionOptions.Fields[i];
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3), ToolTip = field.Explanation };
            var box = new TextBox
            {
                Width = 72, MinHeight = 30, Padding = new Thickness(4),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Right
            };
            AutomationProperties.SetName(box, field.Label);
            AutomationProperties.SetAutomationId(box, "LegionOption" + i.ToString(CultureInfo.InvariantCulture));
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
            var range = new TextBlock
            {
                Text = $"{field.Min} 到 {field.Max} {field.Unit}", Width = 125,
                VerticalAlignment = System.Windows.VerticalAlignment.Center, TextAlignment = TextAlignment.Right,
                Margin = new Thickness(0, 0, 8, 0)
            };
            DockPanel.SetDock(range, Dock.Right);
            row.Children.Add(range);
            row.Children.Add(new TextBlock { Text = field.Label, VerticalAlignment = System.Windows.VerticalAlignment.Center });
            FieldsPanel.Children.Add(row);
            _numbers[i] = box;
        }
        ShowValues(options);
    }

    private void ShowValues(LegionOptions options)
    {
        var values = options.Numbers();
        for (int i = 0; i < _numbers.Length; i++)
            _numbers[i].Text = values[i].ToString(CultureInfo.InvariantCulture);
        LegionAllowPlayerBox.IsChecked = options.AllowPlayer;
        LegionRelationsBox.IsChecked = options.Relations;
        ErrorText.Text = "";
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => ShowValues(new());

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var values = new int[_numbers.Length];
        for (int i = 0; i < values.Length; i++)
        {
            var field = LegionOptions.Fields[i];
            if (int.TryParse(_numbers[i].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]) &&
                values[i] >= field.Min && values[i] <= field.Max)
                continue;
            ErrorText.Text = $"{field.Label}需为 {field.Min} 至 {field.Max} 的整数。";
            _numbers[i].Focus();
            return;
        }
        Result = new(values[0], values[1], values[2], values[3], values[4], values[5],
            LegionAllowPlayerBox.IsChecked == true, LegionRelationsBox.IsChecked == true);
        DialogResult = true;
    }
}
