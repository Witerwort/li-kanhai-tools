using System.Globalization;
using System.Windows;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools;

internal partial class AllianceAdvancedWindow : Window
{
    private readonly TextBox[] _inputs;
    internal AllianceOptions? Result { get; private set; }

    internal AllianceAdvancedWindow(AllianceOptions draft, bool enabled, bool upgrade = false)
    {
        InitializeComponent();
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 28);
        _inputs = [StarScoreBox, MaxHopsBox, QuotaPercentBox, SoldiersBox, WoundedBox];
        if (upgrade) PresetHint.Text = "旧版升级只继承名将评分，其余四项采用下列新默认值。可在保存前修改。";
        if (!enabled) ConfirmButton.Content = "启用并确认";
        for (int i = 0; i < _inputs.Length; i++)
        {
            var (_, min, max) = AllianceOptions.HomeFields[i];
            _inputs[i].Tag = $"{min}–{max}";
        }
        Fill(draft);
    }

    private void Fill(AllianceOptions draft)
    {
        ErrorText.Text = "";
        var values = draft.HomeValues();
        for (int i = 0; i < _inputs.Length; i++)
            _inputs[i].Text = values[i].ToString(CultureInfo.InvariantCulture);
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => Fill(new());

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Span<int> values = stackalloc int[_inputs.Length];
        for (int i = 0; i < _inputs.Length; i++)
        {
            var input = _inputs[i];
            var (label, min, max) = AllianceOptions.HomeFields[i];
            if (int.TryParse(input.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out values[i]) &&
                values[i] >= min && values[i] <= max) continue;
            ErrorText.Text = $"{label}需为 {min}–{max} 的整数。";
            input.BringIntoView();
            input.Focus();
            input.SelectAll();
            return;
        }
        Result = AllianceOptions.Homecoming(values);
        Close();
    }
}
